// DarkLight_CharacterC「darklight 融合版 · 两色平涂」（2026-12-04）：
// 融合 A（硬二分）与 B（色阶分离）的核心诉求——角色身上**只有两个光照级别**：
//   明部 = _LitColor 纯色，暗部 = _ShadeColor 纯色；同一级别内部零亮度差。
// 因此本 shader 刻意**不参与**以下任何会产生块内明暗变化的东西：
//   ✗ 基础贴图（默认 _TextureInfluence = 0，贴图只作为可选分区遮罩）
//   ✗ 硬边高光 / 轮廓光 / 边缘光
//   ✗ 环境光漫反射（明暗两色自己就是最终色，不再叠加）
//   ✗ 额外光（点光/聚光完全不读取）
// 只保留两类判定：① 主光 N·L 过窄阈值 → 明/暗；② 主光实时阴影 → 强制落暗部。
// 描边默认宽度 0（描边是第三色，需要时再开，不属于光照分级）。
Shader "Sword/DarkLight/CharacterC"
{
    Properties
    {
        _LitColor ("明部色（纯色）", Color) = (0.94, 0.92, 0.88, 1)
        _ShadeColor ("暗部色（纯色）", Color) = (0.10, 0.10, 0.17, 1)

        _ShadeThreshold ("明暗阈值 NdotL", Range(0.0, 1.0)) = 0.35
        _ShadeSoftness ("交界宽度（0=纯硬边）", Range(0.0, 0.3)) = 0.006
        _ShadowStrength ("阴影并入暗部（1=完全）", Range(0.0, 1.0)) = 1.0
        _LightGain ("光强→亮面映射（越大越早全亮）", Range(0.1, 8.0)) = 1.0

        _BaseMap ("分区遮罩（可选）", 2D) = "white" {}
        _TextureInfluence ("贴图影响（0=完全同色）", Range(0.0, 1.0)) = 0.0

        _OutlineColor ("描边色", Color) = (0.02, 0.02, 0.05, 1)
        _OutlineWidth ("描边宽度（0=关闭）", Range(0.0, 0.02)) = 0.0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        // =====================================================================
        // Pass 1：前向光照——只输出两色之一，块内不叠加任何亮度项
        // =====================================================================
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            // darklight 角色由场景点光驱动：新增光照取自 URP 的附加光（点光/聚光），不读方向光
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS _ADDITIONAL_LIGHTS_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _LitColor;
                float4 _ShadeColor;
                float  _ShadeThreshold;
                float  _ShadeSoftness;
                float  _ShadowStrength;
                float  _LightGain;
                float4 _BaseMap_ST;
                float  _TextureInfluence;
                float4 _OutlineColor;
                float  _OutlineWidth;
            CBUFFER_END

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                float3 N = normalize(IN.normalWS);
                float w = max(_ShadeSoftness, 1e-4);

                // ① 在场景点光里找“主导光”：权重 = N·L × 距离衰减 × 光色亮度。
                //    不用方向光/环境光——角色只被场景里手工摆放的局部点光塑形。
                float bestWeight = -1.0;
                float bestNdl = 0.0;
                float bestPower = 0.0;
                float bestAtten = 0.0;
                uint bestIndex = 0;
                bool hasLight = false;

                uint lightCount = GetAdditionalLightsCount();
                for (uint li = 0u; li < lightCount; li++)
                {
                    Light l = GetAdditionalLight(li, IN.positionWS);
                    float lum = max(max(l.color.r, l.color.g), l.color.b);
                    float ndl = saturate(dot(N, l.direction));
                    float weight = ndl * l.distanceAttenuation * lum;
                    if (weight > bestWeight)
                    {
                        bestWeight = weight;
                        bestNdl = ndl;
                        bestIndex = li;
                        bestAtten = l.distanceAttenuation;
                        // 光强 → 0..1：衰减 × 色亮度 × 增益，决定亮面有多“亮”
                        bestPower = saturate(l.distanceAttenuation * lum * _LightGain);
                        hasLight = true;
                    }
                }

                // ② 二分：仍只按主导光的 N·L 过窄阈值切；
                //    没有点光照到的地方直接是暗部（不再是“全局亮”）。
                float lit = hasLight ? smoothstep(_ShadeThreshold - w, _ShadeThreshold + w, bestNdl) : 0.0;

                // ③ 点光阴影（若该光开了阴影）并入暗部
                #if defined(_ADDITIONAL_LIGHT_SHADOWS)
                if (hasLight)
                {
                    float addShadow = AdditionalLightRealtimeShadow(bestIndex, IN.positionWS);
                    lit = min(lit, lerp(1.0, addShadow, saturate(_ShadowStrength)));
                }
                #endif
                lit = smoothstep(0.5 - w, 0.5 + w, lit);

                // ④ 亮面颜色随光强线性贴近暗面：光足够强才是完整 _LitColor，
                //    光越弱越接近 _ShadeColor（贴到 0 时明暗完全消失）。
                float3 litColor = lerp(_ShadeColor.rgb, _LitColor.rgb, bestPower);
                float3 col = lerp(_ShadeColor.rgb, litColor, lit);

                // ⑤ 可选贴图分区：默认影响为 0（完全同色）
                if (_TextureInfluence > 0.0)
                {
                    float3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb;
                    col *= lerp(1.0, tex, _TextureInfluence);
                }

                return float4(col, 1.0);
            }
            ENDHLSL
        }

        // =====================================================================
        // Pass 2：阴影投射——角色向场景投影（darklight 两套规格的唯一接口）
        // =====================================================================
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            Cull Back
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            #pragma target 3.0
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            CBUFFER_START(UnityPerMaterial)
                float4 _LitColor;
                float4 _ShadeColor;
                float  _ShadeThreshold;
                float  _ShadeSoftness;
                float  _ShadowStrength;
                float  _LightGain;
                float4 _BaseMap_ST;
                float  _TextureInfluence;
                float4 _OutlineColor;
                float  _OutlineWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings VertShadow(Attributes IN)
            {
                Varyings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);

                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDir = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDir = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDir));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                OUT.positionCS = positionCS;
                return OUT;
            }

            half4 FragShadow(Varyings IN) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
