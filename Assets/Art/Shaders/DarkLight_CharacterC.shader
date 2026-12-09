// DarkLight_CharacterC「赛博空间三档版」（2026-12-10 按 RENDER-002 重写）：
// 与旧版（两色平涂、只吃点光）的区别：
//   ① 主光改为**方向光**（区域主光），点光完全不参与——墙面灯只做装饰（用户决定 A）
//   ② 光照分**三档**：亮 _LitColor / 灰 _MidColor / 暗 _ShadeColor，档间硬边
//   ③ **边缘光只在暗档出现**，并同时勾两条线：
//        · 暗档剪影外轮廓（fresnel 硬阈值）
//        · 暗档边界线（对暗档遮罩做屏幕空间求导，覆盖明暗交界与投影边）
//   ④ 亮档不出现任何边缘光
// 档内仍然零亮度差：不叠加贴图明暗（_TextureInfluence 默认 0）、不读额外光、不叠环境光。
Shader "Sword/DarkLight/CharacterC"
{
    Properties
    {
        _LitColor ("亮档色", Color) = (0.75, 0.85, 1.0, 1)
        _MidColor ("灰档色", Color) = (0.55, 0.57, 0.60, 1)
        _ShadeColor ("暗档色（沉黑底）", Color) = (0.04, 0.045, 0.06, 1)

        _BandHigh ("亮/灰分界 NdotL", Range(0.0, 1.0)) = 0.65
        _BandLow ("灰/暗分界 NdotL", Range(0.0, 1.0)) = 0.25
        _ShadeSoftness ("档间微过渡（0=纯硬边）", Range(0.0, 0.3)) = 0.006
        _ShadowStrength ("阴影并入暗档（1=完全）", Range(0.0, 1.0)) = 1.0

        _RimColor ("暗部边缘光色", Color) = (0.55, 0.70, 1.0, 1)
        _RimIntensity ("边缘光强度（0=关闭）", Range(0.0, 4.0)) = 0.0
        _RimWidthPx ("剪影线宽（屏幕像素）", Range(0.5, 10.0)) = 3.0
        _EdgeWidthPx ("交界线宽（屏幕像素）", Range(0.5, 10.0)) = 2.0
        _EdgeLineGain ("交界线强度", Range(0.0, 4.0)) = 1.0

        _BaseMap ("分区遮罩（可选）", 2D) = "white" {}
        _TextureInfluence ("贴图影响（0=完全同色）", Range(0.0, 1.0)) = 0.0

        _OutlineColor ("描边色", Color) = (0.02, 0.02, 0.05, 1)
        _OutlineWidth ("描边宽度（0=关闭）", Range(0.0, 0.02)) = 0.0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        // =====================================================================
        // Pass 1：前向光照——三档纯色 + 暗档边缘光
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _LitColor;
                float4 _MidColor;
                float4 _ShadeColor;
                float  _BandHigh;
                float  _BandLow;
                float  _ShadeSoftness;
                float  _ShadowStrength;
                float4 _RimColor;
                float  _RimIntensity;
                float  _RimWidthPx;
                float  _EdgeWidthPx;
                float  _EdgeLineGain;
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
                float4 shadowCoord : TEXCOORD3;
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
                OUT.shadowCoord = GetShadowCoord(posInputs);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                float3 N = normalize(IN.normalWS);
                float w = max(_ShadeSoftness, 1e-4);

                // ① 只有方向主光参与分档（点光/聚光刻意不读——墙面灯仅装饰）
                Light mainLight = GetMainLight(IN.shadowCoord);
                float ndl = saturate(dot(N, mainLight.direction));

                // ② 实时阴影并入缩放：影子处强制沉到暗档
                float shadowTerm = lerp(1.0, mainLight.shadowAttenuation, saturate(_ShadowStrength));
                float tone = ndl * shadowTerm;

                // ③ 三档量化（硬边）
                float highMask = smoothstep(_BandHigh - w, _BandHigh + w, tone);
                float lowMask  = smoothstep(_BandLow  - w, _BandLow  + w, tone);

                float3 col = _ShadeColor.rgb;
                col = lerp(col, _MidColor.rgb, lowMask);
                col = lerp(col, _LitColor.rgb, highMask);

                // ④ 边缘光：只在最暗档出现，线宽按**屏幕像素**定宽
                //    （用 fwidth 把"跨多少像素"换算成该处的数值宽度，因此不再随曲面曲率变粗变细）
                float3 V = normalize(_WorldSpaceCameraPos - IN.positionWS);
                float ndv = saturate(dot(N, V));

                // 剪影线：N·V 从 0 到 _RimWidthPx 个像素的跨度
                float silWidth = fwidth(ndv) * _RimWidthPx;
                float silhouette = 1.0 - smoothstep(0.0, max(silWidth, 1e-6), ndv);

                // 交界线：tone 跨过灰/暗分界 _BandLow 处，同样按像素定宽（同时覆盖投影边）
                float toneWidth = fwidth(tone) * _EdgeWidthPx;
                float terminator = 1.0 - smoothstep(0.0, max(toneWidth, 1e-6), abs(tone - _BandLow));

                float darkMask = 1.0 - lowMask;   // 最暗档遮罩
                float rim = max(silhouette * darkMask, terminator * saturate(_EdgeLineGain));
                col += _RimColor.rgb * (_RimIntensity * rim);

                // ⑤ 可选贴图分区：默认影响为 0（保持档内纯色）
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
        // Pass 2：阴影投射（与旧版一致）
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
                float4 _MidColor;
                float4 _ShadeColor;
                float  _BandHigh;
                float  _BandLow;
                float  _ShadeSoftness;
                float  _ShadowStrength;
                float4 _RimColor;
                float  _RimIntensity;
                float  _RimWidthPx;
                float  _EdgeWidthPx;
                float  _EdgeLineGain;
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
