// FlatGlow「纯色发光条」（2026-11-26 第一关视觉定向：地面数据总线 / 主走线 / 墙脚灯带用）：
// - 纯色 Unlit + 可选轻微呼吸；无光照、不投影；
// - 距离淡出，避免远端亮条在画面边缘跳；
// - 只服务第一关环境装饰层，不参与战斗着色。
Shader "Sword/FlatGlow"
{
    Properties
    {
        _Color ("发光色", Color) = (0.12, 0.30, 0.34, 1)
        _Intensity ("亮度", Range(0.0, 4.0)) = 1.0
        _PulseAmount ("呼吸幅度", Range(0.0, 1.0)) = 0.0
        _PulseSpeed ("呼吸速度", Range(0.0, 4.0)) = 0.6
        _FadeStart ("距离淡出起点（米）", Float) = 30.0
        _FadeEnd ("距离淡出终点（米）", Float) = 95.0
        _FadeCol ("淡出色", Color) = (0.0, 0.0, 0.0, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off
        ZWrite On

        Pass
        {
            Name "FlatGlowUnlit"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Intensity;
                float _PulseAmount;
                float _PulseSpeed;
                float _FadeStart;
                float _FadeEnd;
                float4 _FadeCol;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                return OUT;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float pulse = 1.0 + _PulseAmount * sin(_Time.y * _PulseSpeed);
                float3 col = _Color.rgb * (_Intensity * pulse);

                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                col = lerp(_FadeCol.rgb, col, fade);

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
