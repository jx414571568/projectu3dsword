// GlowDecal（2026-12-10）：地面光晕 / 墙面光溢出的通用发光贴片
// 模式 0 = 径向渐变（地面光池），模式 1 = 纵向渐变（墙面漏光 / 光轴）
// 加法混合，不写深度，不参与剔除——纯粹叠光。
Shader "Sword/GlowDecal"
{
    Properties
    {
        _Color ("光色", Color) = (0.30, 0.80, 1.00, 1)
        _Intensity ("强度", Range(0.0, 4.0)) = 1.0
        _Falloff ("衰减指数", Range(0.5, 8.0)) = 2.5
        _Mode ("模式（0=径向 1=纵向）", Float) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Blend One One
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            Name "GlowDecalPass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Intensity;
                float _Falloff;
                float _Mode;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.positionOS = IN.positionOS.xyz;
                OUT.positionWS = p.positionWS;
                return OUT;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 q = i.positionOS.xz * 2.0;
                float d = length(q);
                float radial = pow(saturate(1.0 - d), _Falloff);

                float vy = saturate(i.positionOS.y + 0.5);
                float vert = pow(vy, _Falloff);

                float a = lerp(radial, vert, saturate(_Mode));
                return float4(_Color.rgb * (_Intensity * a), 1.0);
            }
            ENDHLSL
        }
    }
}
