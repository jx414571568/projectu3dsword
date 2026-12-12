// WireCube（2026-12-12 v2）：线框方块/电线——面片全透明，只有 12 条棱发光。
// 用途 v2：把整片地板换成「沿流场方向排布的细长线框导线」。
//   · 长条盒（localScale 的 X 是长度）被旋转到流场方向 → 读作一根根电缆/导线；
//   · 面片 α=0，只有对象空间棱线可见，可大量穿模、跨地块连接；
//   · 亮度整体压低（默认棱线强度低，保持在 Bloom 阈值下 → 不糊成光团）；
//   · 沿导线长度方向叠加一道**微弱电流脉动**（_Time 驱动），营造整体流场场域感。
Shader "Sword/WireCube"
{
    Properties
    {
        _EdgeCol ("棱线色", Color) = (0.30, 0.66, 0.86, 1)
        _EdgeIntensity ("棱线强度", Range(0.0, 4.0)) = 0.45
        _EdgeWidthPx ("棱线宽度（屏幕像素）", Range(0.5, 6.0)) = 1.2
        _FaceCol ("面片填充色", Color) = (0.02, 0.03, 0.045, 1)
        _FaceAlpha ("面片残余透明度（0=全透）", Range(0.0, 1.0)) = 0.0
        _FadeStart ("距离淡出起点（米）", Float) = 14.0
        _FadeEnd ("距离淡出终点（米）", Float) = 46.0
        _MinAlpha ("最远棱线保留比例", Range(0.0, 1.0)) = 0.2

        _FlowAmp ("电流脉动幅度", Range(0.0, 1.0)) = 0.45
        _FlowScale ("电流脉动空间频率", Range(0.5, 20.0)) = 6.28
        _FlowSpeed ("电流脉动速度", Float) = 1.2
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "WireCubePass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _EdgeCol;
                float _EdgeIntensity;
                float _EdgeWidthPx;
                float4 _FaceCol;
                float _FaceAlpha;
                float _FadeStart;
                float _FadeEnd;
                float _MinAlpha;
                float _FlowAmp;
                float _FlowScale;
                float _FlowSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 positionOS : TEXCOORD1;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.positionOS = IN.positionOS.xyz;
                return OUT;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                // 对象空间棱线判定：单位立方体顶点在 ±0.5，同时贴近两个面平面 = 棱
                float3 p = i.positionOS;
                float3 dist = abs(abs(p) - 0.5);
                float3 pxWidth = fwidth(p) * _EdgeWidthPx;
                float3 near = 1.0 - smoothstep(0.0, max(pxWidth, 1e-5), dist);
                float edge = saturate(near.x * near.y + near.y * near.z + near.x * near.z);

                // 距离淡出
                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                fade = lerp(_MinAlpha, 1.0, fade);

                // 电流脉动：沿对象空间 X（导线长度方向）行进的微亮，强化"导线/流场"感
                float phase = p.x * _FlowScale - _Time.y * _FlowSpeed;
                float pulse = 0.5 + 0.5 * sin(phase);
                float glow = _EdgeIntensity * (1.0 + _FlowAmp * (pulse - 0.5));

                float3 col = _EdgeCol.rgb * (glow * fade) + _FaceCol.rgb * (_FaceAlpha * fade);
                float alpha = saturate(edge * fade + _FaceAlpha * fade);
                return float4(col, alpha);
            }
            ENDHLSL
        }
    }
}
