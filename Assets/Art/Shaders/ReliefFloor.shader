// ReliefFloor（2026-12-11）：起伏方块地板
// 参考 Cyberpunk 数据空间 / Ghostrunner 的地面——不是"贴图"，是**高低错落的方块台地**：
//   · 每块板高度不同（0 / 5 / 10 / 15 cm），块间留缝
//   · 块与块之间有**立面**（side wall），光打上去有明暗
//   · 顶点色给每块板独立的明度
//   · UV0 = 块内 0..1，用来画板缝倒角
// 反射沿用平面镜（_ReflectionTex + _MirrorVP 由 PlanarReflectionMirror 注入）
Shader "Sword/ReliefFloor"
{
    Properties
    {
        _BaseCol ("基底色", Color) = (0.10, 0.13, 0.17, 1)
        _TintStrength ("顶点色影响", Range(0.0, 1.0)) = 0.6
        _GrooveDarken ("板缝压暗", Range(0.0, 1.0)) = 0.9
        _BevelWidth ("倒角宽度（块内 UV）", Range(0.002, 0.2)) = 0.06
        _SideDarken ("立面压暗", Range(0.0, 1.0)) = 0.55
        _TopLight ("顶面提亮", Range(0.0, 2.0)) = 0.35
        _Grain ("颗粒", Range(0.0, 0.3)) = 0.05

        _ReflectionTex ("反射贴图", 2D) = "black" {}
        _ReflectionStrength ("反射强度", Range(0.0, 1.5)) = 0.6
        _ReflectionTint ("反射染色", Color) = (0.55, 0.85, 1.0, 1)
        _ReflectionBlur ("反射柔化", Range(0.0, 0.02)) = 0.004

        _FadeStart ("距离淡出起点（米）", Float) = 45.0
        _FadeEnd ("距离淡出终点（米）", Float) = 150.0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Back
        ZWrite On

        Pass
        {
            Name "ReliefFloorPass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseCol;
                float _TintStrength;
                float _GrooveDarken;
                float _BevelWidth;
                float _SideDarken;
                float _TopLight;
                float _Grain;
                float4 _ReflectionTint;
                float _ReflectionStrength;
                float _ReflectionBlur;
                float _FadeStart;
                float _FadeEnd;
            CBUFFER_END

            TEXTURE2D(_ReflectionTex);
            SAMPLER(sampler_ReflectionTex);
            float4x4 _MirrorVP;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float4 color      : TEXCOORD3;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs n = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.normalWS = n.normalWS;
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float3 N = normalize(i.normalWS);

                // 每块板的独立明度
                float tint = lerp(1.0, i.color.r, _TintStrength);
                float3 col = _BaseCol.rgb * tint;

                // 板缝倒角：块内 UV 到边界的距离
                float2 e = min(i.uv, 1.0 - i.uv);
                float nearest = min(e.x, e.y);
                float groove = 1.0 - smoothstep(_BevelWidth * 0.25, _BevelWidth, nearest);
                col *= 1.0 - groove * _GrooveDarken;

                // 立面压暗 / 顶面提亮：靠法线区分，这是"起伏"的关键
                float up = saturate(N.y);
                col *= lerp(1.0 - _SideDarken, 1.0, up);
                col *= 1.0 + _TopLight * up;

                // 颗粒
                float grain = frac(sin(dot(floor(i.positionWS.xz * 22.0), float3(12.9898, 78.233, 37.719))) * 43758.5453);
                col *= 1.0 + (grain - 0.5) * _Grain;

                // 平面镜反射
                float4 clip = mul(_MirrorVP, float4(i.positionWS, 1.0));
                float2 ruv = clip.xy / max(clip.w, 1e-5) * 0.5 + 0.5;
                float3 refl = 0;
                if (ruv.x > 0 && ruv.x < 1 && ruv.y > 0 && ruv.y < 1)
                {
                    float2 o = float2(0.0, _ReflectionBlur);
                    refl = SAMPLE_TEXTURE2D(_ReflectionTex, sampler_ReflectionTex, ruv).rgb * 0.5
                         + SAMPLE_TEXTURE2D(_ReflectionTex, sampler_ReflectionTex, ruv + o).rgb * 0.25
                         + SAMPLE_TEXTURE2D(_ReflectionTex, sampler_ReflectionTex, ruv - o).rgb * 0.25;
                }

                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                col = lerp(_BaseCol.rgb * 0.4, col, fade);
                col = max(col, refl * _ReflectionTint.rgb * _ReflectionStrength * fade);

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
