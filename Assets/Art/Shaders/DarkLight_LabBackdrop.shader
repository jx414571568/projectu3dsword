// DarkLight_LabBackdrop「darklight 实验室背景」（2026-12-04）：
// 世界空间竖向渐变的纯色背景，给角色剪影一个明确的明度底，避免死黑背景吞掉轮廓。
// 只服务 Debug/DarkLightLab，不参与正式关卡。
Shader "Sword/DarkLight/LabBackdrop"
{
    Properties
    {
        _BottomColor ("底部色", Color) = (0.03, 0.032, 0.045, 1)
        _TopColor ("顶部色", Color) = (0.10, 0.105, 0.14, 1)
        _BottomY ("渐变起点 Y", Float) = -0.5
        _TopY ("渐变终点 Y", Float) = 4.5
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "BackdropUnlit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BottomColor;
                float4 _TopColor;
                float _BottomY;
                float _TopY;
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

            half4 Frag(Varyings IN) : SV_Target
            {
                float t = saturate((IN.positionWS.y - _BottomY) / max(1e-4, _TopY - _BottomY));
                // 轻微平方，让暗部占比更大，角色轮廓更突出
                t = t * t;
                return half4(lerp(_BottomColor.rgb, _TopColor.rgb, t), 1.0);
            }
            ENDHLSL
        }
    }
}
