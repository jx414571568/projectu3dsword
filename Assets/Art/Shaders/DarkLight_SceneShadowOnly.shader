// DarkLight_SceneShadowOnly「场景只吃阴影」（2026-12-04 用户定向）：
// 场景主体材质不再受任何光照影响，颜色恒等于 基础色 × 贴图，
// 唯一的光照响应是「接收阴影」——角色投影落上去会变暗，其余亮度保持恒定。
//
// 实现约束：
// - 阴影仍走 URP 的主光阴影贴图（需要一个方向光作为“阴影投射器”，强度可压到近 0，只出阴影不照明）；
// - 不吃 additional light（点光/聚光）的颜色与衰减，场景不会因为点光变色或产生光斑；
// - 支持 _BaseMap + _BaseColor，替换原 URP Lit 材质时保留原来的颜色/贴图观感。
Shader "Sword/DarkLight/SceneShadowOnly"
{
    Properties
    {
        _BaseMap ("基础贴图", 2D) = "white" {}
        _BaseColor ("基础色", Color) = (0.8, 0.8, 0.8, 1)
        _ShadowStrength ("阴影强度（0=不接收）", Range(0.0, 1.0)) = 1.0
        _ShadowTint ("阴影染色", Color) = (0, 0, 0, 1)
        _AmbientFloor ("最低亮度（防止全黑）", Range(0.0, 1.0)) = 0.0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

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
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float  _ShadowStrength;
                float4 _ShadowTint;
                float  _AmbientFloor;
            CBUFFER_END

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv         : TEXCOORD1;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                // 颜色只来自材质自身：不读任何光的颜色、方向、衰减
                float3 baseCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * _BaseColor.rgb;

                // 唯一响应：主光阴影贴图（角色→场景的投影）
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                half shadow = MainLightRealtimeShadow(shadowCoord);
                half shadowFactor = lerp(1.0, shadow, saturate(_ShadowStrength));

                // 阴影处可以用 _ShadowTint 压暗（默认黑）
                float3 shaded = baseCol * lerp(_ShadowTint.rgb, 1.0, shadowFactor);
                float3 col = max(shaded, baseCol * _AmbientFloor);

                return float4(col, 1.0);
            }
            ENDHLSL
        }

        // 场景也要能接收其它物体的阴影投射；自身通常不投影，但保留 Pass 以兼容需要投影的道具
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
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float  _ShadowStrength;
                float4 _ShadowTint;
                float  _AmbientFloor;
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
