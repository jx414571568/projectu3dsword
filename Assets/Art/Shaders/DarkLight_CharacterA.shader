// DarkLight「硬光影 + 二分上色」角色风格——变体 A（CharacterA，2026-12-04 风格实验）：
//   明暗只有两级：主光 ndl 过一条极窄阈值 → 0/1 litMask；暗部是独立色 _ShadeColor 乘在 base 上
//   （不是 base * 0.5，避免所有材质暗部一起发灰）；实时阴影直接并入二分（被投影处强制落暗部），
//   环境光只走常数档（半球渐变会在二分风格里拉出脏灰过渡带），高光是硬边色块且被阴影一起压掉。
//   额外光（点光/聚光）刻意不参与二分，只按 _AdditionalLightGain 轻微补环境——这是风格约束：
//   角色体积只由「主光方向 + 阴影」塑形，不靠多光源。
// 组织方式参考同目录 FlatGlow.shader：单文件、全量 UnityPerMaterial cbuffer（SRP Batcher）、中文注释。
//
// Pass 结构：
//   ① ForwardLit  ：手写片元光照（不引 SurfaceData / Lighting 简化宏流水线，避开 14.2 API 差异）
//   ② ShadowCaster：手写阴影投射（ApplyShadowBias + 反向 Z 夹取），保证角色向场景投影
//   ③ DepthOnly   ：深度预pass（相机深度图 / SSAO / 软粒子用）
//   ④ Outline     ：反壳描边（Cull Front，裁剪空间沿法线外扩），_OutlineWidth = 0 时无副作用
Shader "Sword/DarkLight/CharacterA"
{
    Properties
    {
        _BaseMap ("基础贴图（无贴图时按白采样）", 2D) = "white" {}
        _BaseColor ("基础染色", Color) = (0.78, 0.80, 0.86, 1)

        _ShadeColor ("暗部色（乘在基础色上，默认偏冷深蓝紫）", Color) = (0.20, 0.22, 0.42, 1)
        _ShadeThreshold ("二分阈值 NdotL（默认 0.35，一上来就是硬二分）", Range(0.0, 1.0)) = 0.35
        _ShadeSoftness ("二分硬度（0 = 纯硬边）", Range(0.0, 0.3)) = 0.01
        _ShadowStrength ("实时阴影强度（1 = 投影处强制落暗部）", Range(0.0, 1.0)) = 1.0

        _AmbientColor ("环境光色", Color) = (0.16, 0.19, 0.28, 1)
        _AmbientIntensity ("环境光强度", Range(0.0, 2.0)) = 0.35
        _AdditionalLightGain ("额外光补量（刻意压低，不参与二分）", Range(0.0, 1.0)) = 0.15

        _SpecColor ("高光色", Color) = (1.0, 0.98, 0.92, 1)
        _SpecThreshold ("高光阈值 NdotH（越大越窄）", Range(0.0, 1.0)) = 0.985
        _SpecSoftness ("高光边缘硬度", Range(0.0, 0.2)) = 0.005
        _SpecIntensity ("高光强度", Range(0.0, 4.0)) = 0.6

        _RimColor ("轮廓光色", Color) = (0.55, 0.70, 1.0, 1)
        _RimThreshold ("轮廓光阈值（step 阶梯）", Range(0.0, 1.0)) = 0.65
        _RimPower ("轮廓光衰减指数", Range(0.5, 16.0)) = 4.0
        _RimIntensity ("轮廓光强度（0 = 关闭）", Range(0.0, 4.0)) = 0.0

        _OutlineColor ("描边色", Color) = (0.02, 0.02, 0.03, 1)
        _OutlineWidth ("描边宽度（裁剪空间系数，0 = 关闭）", Range(0.0, 0.05)) = 0.0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        LOD 200

        // ============================================================================
        // Pass 1：前向光照——完全手写的片元光照
        // ============================================================================
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            // 主光阴影四态：无阴影 / 单级阴影 / 级联阴影 / 屏幕空间阴影
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            // 所有材质属性集中在同一 cbuffer：四个 Pass 声明顺序必须完全一致（SRP Batcher 要求）
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _ShadeColor;
                float4 _AmbientColor;
                float _AmbientIntensity;
                float _ShadeThreshold;
                float _ShadeSoftness;
                float _ShadowStrength;
                float4 _SpecColor;
                float _SpecThreshold;
                float _SpecSoftness;
                float _SpecIntensity;
                float4 _RimColor;
                float _RimThreshold;
                float _RimPower;
                float _RimIntensity;
                float _AdditionalLightGain;
                float4 _OutlineColor;
                float _OutlineWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
                float4 shadowCoord : TEXCOORD3;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs nrmInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = nrmInputs.normalWS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);

                // 没有任何阴影关键字时不能调用 TransformWorldToShadowCoord（阴影矩阵/贴图未声明），
                // MAIN_LIGHT_CALCULATE_SHADOWS 由 Shadows.hlsl 依据关键字自动定义
                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    OUT.shadowCoord = TransformWorldToShadowCoord(posInputs.positionWS);
                #else
                    OUT.shadowCoord = float4(0.0, 0.0, 0.0, 0.0);
                #endif
                return OUT;
            }

            float4 Frag(Varyings IN) : SV_Target
            {
                float3 N = normalize(IN.normalWS);
                float3 V = normalize(_WorldSpaceCameraPos.xyz - IN.positionWS);

                // —— 基础色：无贴图时采样白，纯色也成立 ——
                float3 baseCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * _BaseColor.rgb;

                // —— 主光：GetMainLight(shadowCoord) 带实时阴影项；这里只取方向与颜色 ——
                Light mainLight = GetMainLight(IN.shadowCoord);
                float3 L = normalize(mainLight.direction);

                // —— ① 明暗二值：ndl 过窄阈值 → 0/1，无中间调 ——
                // 分母用 max(..., 1e-4) 保护 _ShadeSoftness = 0（纯硬边）时 smoothstep 的零宽退化
                float w = max(_ShadeSoftness, 1e-4);
                float ndl = dot(N, L);
                float litMask = smoothstep(_ShadeThreshold - w, _ShadeThreshold + w, ndl);

                // —— ② 实时阴影并入二分：被投影处强制落到暗部 ——
                // 显式取 MainLightRealtimeShadow（与 mainLight.shadowAttenuation 同源），
                // 不吃 GetMainLight 的距离淡出——二分风格要求近远是同一条硬边，不能有"远处阴影发灰"
                float realtimeShadow = MainLightRealtimeShadow(IN.shadowCoord);
                float shadowTerm = lerp(1.0, realtimeShadow, saturate(_ShadowStrength));
                litMask = min(litMask, shadowTerm);
                // 与阴影相乘后再二值化一次：软阴影采样的灰阶不会被带进画面（硬采样，不做额外模糊）
                litMask = smoothstep(0.5 - w, 0.5 + w, litMask);

                // —— ③ 暗部独立色：base * _ShadeColor，而不是 base * 0.5 ——
                // _ShadeColor 默认偏冷深蓝紫，色相偏移留给美术按角色调
                float3 shadeCol = baseCol * _ShadeColor.rgb;
                float3 col = lerp(shadeCol, baseCol, litMask);

                // —— ④ 环境光：常数档，只做常数增益（刻意不做半球渐变，避免脏灰过渡带）——
                float3 ambient = _AmbientColor.rgb * _AmbientIntensity;

                // 额外光（点光/聚光）刻意不参与二分：只按低增益给 ambient 补一点，
                // 最多轻微提亮，绝不改变亮暗分界。这是风格约束，不是遗漏。
                #if defined(_ADDITIONAL_LIGHTS)
                    uint addLightCount = (uint)max(GetAdditionalLightsCount(), 0);
                    float3 addLightAccum = float3(0.0, 0.0, 0.0);
                    for (uint li = 0u; li < addLightCount; li++)
                    {
                        Light addLight = GetAdditionalLight(li, IN.positionWS);
                        float addNdl = saturate(dot(N, addLight.direction));
                        addLightAccum += addLight.color * (addLight.distanceAttenuation * addNdl);
                    }
                    ambient += addLightAccum * _AdditionalLightGain;
                #endif

                col += ambient;

                // —— ⑤ 硬边高光：NdotH 过窄阈值 → 色块，只在 lit 区，且随阴影一起被压掉 ——
                float3 hv = L + V;
                float3 H = hv / max(length(hv), 1e-5);
                float sw = max(_SpecSoftness, 1e-4);
                float specMask = smoothstep(_SpecThreshold - sw, _SpecThreshold + sw, dot(N, H));
                col += _SpecColor.rgb * (_SpecIntensity * specMask * litMask);

                // —— ⑥ 阶梯轮廓光：step 硬阶，默认强度 0（关闭）——
                float rimTerm = pow(1.0 - saturate(dot(N, V)), _RimPower);
                float rimMask = step(_RimThreshold, rimTerm);
                col += _RimColor.rgb * (_RimIntensity * rimMask * litMask);

                return float4(col, 1.0);
            }
            ENDHLSL
        }

        // ============================================================================
        // Pass 2：阴影投射——手写（关键：_LightDirection / _LightPosition 由 ShadowUtils 注入）
        // ============================================================================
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

            // 点光/聚光在阴影贴图里逐顶点求光方向
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            // 团结 14.2 的 Shadows.hlsl 用到 LerpWhiteTo，但未自行 include 其定义（core/CommonMaterial.hlsl）
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            // 与 URP ShadowCasterPass.hlsl 一致：方向光用 _LightDirection，点/聚光用 _LightPosition
            float3 _LightDirection;
            float3 _LightPosition;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _ShadeColor;
                float4 _AmbientColor;
                float _AmbientIntensity;
                float _ShadeThreshold;
                float _ShadeSoftness;
                float _ShadowStrength;
                float4 _SpecColor;
                float _SpecThreshold;
                float _SpecSoftness;
                float _SpecIntensity;
                float4 _RimColor;
                float _RimThreshold;
                float _RimPower;
                float _RimIntensity;
                float _AdditionalLightGain;
                float4 _OutlineColor;
                float _OutlineWidth;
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

            float4 GetShadowPositionHClip(Attributes IN)
            {
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                // ApplyShadowBias 来自 Shadows.hlsl（法线偏移 + 沿光方向偏移，防自阴影条纹）
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));

                // 推近裁剪面，避免投射体被自身视锥裁掉
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                return positionCS;
            }

            Varyings VertShadow(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = GetShadowPositionHClip(IN);
                return OUT;
            }

            float4 FragShadow(Varyings IN) : SV_Target
            {
                // 不透明角色：不做 alpha clip，深度由光栅化写入
                return 0.0;
            }
            ENDHLSL
        }

        // ============================================================================
        // Pass 3：深度预pass（相机深度图 / 深度雾 / SSAO）
        // ============================================================================
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex VertDepth
            #pragma fragment FragDepth
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _ShadeColor;
                float4 _AmbientColor;
                float _AmbientIntensity;
                float _ShadeThreshold;
                float _ShadeSoftness;
                float _ShadowStrength;
                float4 _SpecColor;
                float _SpecThreshold;
                float _SpecSoftness;
                float _SpecIntensity;
                float4 _RimColor;
                float _RimThreshold;
                float _RimPower;
                float _RimIntensity;
                float _AdditionalLightGain;
                float4 _OutlineColor;
                float _OutlineWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings VertDepth(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            float4 FragDepth(Varyings IN) : SV_Target
            {
                return 0.0;
            }
            ENDHLSL
        }

        // ============================================================================
        // Pass 4：反壳描边（可选，默认 _OutlineWidth = 0 → 完全无副作用）
        // ============================================================================
        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Cull Front
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex VertOutline
            #pragma fragment FragOutline
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _ShadeColor;
                float4 _AmbientColor;
                float _AmbientIntensity;
                float _ShadeThreshold;
                float _ShadeSoftness;
                float _ShadowStrength;
                float4 _SpecColor;
                float _SpecThreshold;
                float _SpecSoftness;
                float _SpecIntensity;
                float4 _RimColor;
                float _RimThreshold;
                float _RimPower;
                float _RimIntensity;
                float _AdditionalLightGain;
                float4 _OutlineColor;
                float _OutlineWidth;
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

            Varyings VertOutline(Attributes IN)
            {
                Varyings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);

                // 裁剪空间外扩：把法线转到视空间取 xy（屏幕平面方向），归一化后乘 w 保持透视一致
                float3 normalVS = mul((float3x3)GetWorldToViewMatrix(), normalWS);
                float4 positionCS = TransformWorldToHClip(positionWS);

                float2 dir = normalVS.xy;
                float len = length(dir);
                dir = (len > 1e-5) ? (dir / len) : float2(0.0, 0.0);
                positionCS.xy += dir * (_OutlineWidth * positionCS.w);

                OUT.positionCS = positionCS;
                return OUT;
            }

            float4 FragOutline(Varyings IN) : SV_Target
            {
                // 宽度为 0 时直接丢弃，保证关闭状态绝对零副作用（避免反壳与本体 z 相等的闪烁）
                clip(_OutlineWidth - 1e-5);
                return _OutlineColor;
            }
            ENDHLSL
        }
    }

    // 兜底：没有 URP 时的报错提示（不打乱主 SubShader 的 SRP Batcher 声明）
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
