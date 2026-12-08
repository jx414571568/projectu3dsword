// CyberSky 天空盒（2026-11-23 用户要求「天空盒或别的方案」——内置 Skybox/Gradient 在团结缺失，
// 自写确定性替代）：垂直渐变暗灰三段 + 极弱地平辉光线（默认克制档）。
// 零纹理全程序化；URP 路径与 CyberDigital 同纪律（cbuffer UnityPerMaterial + Core.hlsl）。
// 天空盒立方体约定：vertex.xyz 即视线方向（Unity 官方 Procedural skybox 同款）。
Shader "Sword/CyberSky"
{
    Properties
    {
        _Top ("顶色（天顶）", Color) = (0.050, 0.055, 0.065, 1)
        _Horizon ("地平色", Color) = (0.024, 0.028, 0.036, 1)
        _Bottom ("底色（地平以下）", Color) = (0.012, 0.014, 0.020, 1)
        _HorizonGlow ("地平辉光色", Color) = (0.30, 0.58, 0.68, 1)
        _GlowStrength ("辉光强度（0=关）", Range(0, 2)) = 0.35
        _GlowSharp ("辉光锐度", Range(2, 30)) = 12
        _GradientPower ("渐变陡度", Range(0.5, 4)) = 1.6
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox"
               "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "CyberSkyGradient"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Top;
                float4 _Horizon;
                float4 _Bottom;
                float4 _HorizonGlow;
                float _GlowStrength;
                float _GlowSharp;
                float _GradientPower;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 texcoord : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                o.dir = IN.texcoord; // 天空盒立方体：顶点位置即视线方向
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float3 dir = normalize(i.dir);
                float y = dir.y;

                // 垂直三段渐变（上半天/下半天各插值到地平）
                float3 col = y >= 0.0
                    ? lerp(_Horizon.rgb, _Top.rgb, saturate(pow(abs(y), _GradientPower)))
                    : lerp(_Horizon.rgb, _Bottom.rgb, saturate(pow(abs(y), _GradientPower)));

                // 地平辉光线（极弱水平带——克制档默认 0.35）
                float band = pow(saturate(1.0 - abs(y) * _GlowSharp), 2.0);
                col += _HorizonGlow.rgb * band * _GlowStrength;

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
