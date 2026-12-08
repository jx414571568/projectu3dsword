// DarkLight_LabFloor「darklight 实验室地台」（2026-12-04）：
// 只为实验室服务：暗色、不投影、硬边接收主光阴影（1 tap 阈值切）。
// 不用 URP 内置 Lit——空场景里内置 Lit 会渲染成纯白，无法判断角色投影。
// 接收阴影是本 shader 唯一的存在理由：角色 → 场景的投影是 darklight 两套规格的唯一接口。
Shader "Sword/DarkLight/LabFloor"
{
    Properties
    {
        _Color ("地台色", Color) = (0.05, 0.05, 0.06, 1)
        _ShadowMultiplier ("阴影处亮度", Range(0.0, 1.0)) = 0.25
        _ShadowCut ("阴影硬切阈值", Range(0.01, 0.99)) = 0.5
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "FloorForward"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            // Lighting.hlsl 负责定义 MAIN_LIGHT_CALCULATE_SHADOWS——缺了它 MainLightRealtimeShadow 会恒返回 1
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _ShadowMultiplier;
                float _ShadowCut;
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
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                half shadow = MainLightRealtimeShadow(shadowCoord);
                // 硬切：地台上也要看到角色投影的锐利剪影，不要软过渡
                half lit = step(_ShadowCut, shadow);
                float3 col = _Color.rgb * lerp(_ShadowMultiplier, 1.0, lit);
                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
