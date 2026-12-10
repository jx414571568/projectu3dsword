// MirrorFade（2026-12-10）：地面假倒影
// 把物体的镜像副本放在地面下方，用半透明色 + 随深度衰减，读作"潮湿数据地板"的倒影。
// 不参与光照、不写深度、不投射阴影。
Shader "Sword/MirrorFade"
{
    Properties
    {
        _Color ("倒影色", Color) = (0.10, 0.22, 0.30, 0.22)
        _FadeDist ("衰减距离（米）", Float) = 2.5
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            Name "MirrorFadePass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _FadeDist;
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
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                return OUT;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                // 地面下方越深越淡
                float depth = saturate(-i.positionWS.y / max(_FadeDist, 0.01));
                float a = _Color.a * (1.0 - depth);
                return float4(_Color.rgb, a);
            }
            ENDHLSL
        }
    }
}
