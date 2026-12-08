// CyberDigital v2「极简轮廓辉光」（2026-11-24 用户定稿：取消网格方案——网格再疏也花；
// 极简赛博感全部集中在轮廓线上，表面近乎纯黑不抢视野）：
// - 表面 = 深黑基底，无任何表面纹路；
// - 赛博感 = 菲涅尔轮廓辉光（视线掠角处泛一线微光——面板式数字物件的读法）+
//   可选单条缓慢扫描光带（默认地板 0.08 近乎不可见，墙面关闭）；
// - 可斩物 = 品红轮廓呼吸（HDR 过 Bloom 微辉——「我能被切开」的唯一信号）；
// - 结构边缘由场景描边系统（SceneOutline）承担，本 shader 不再画网格/闪烁/任何表面噪声。
// _Time 走 scaled 游戏时间——时停时轮廓呼吸与扫描随世界凝固。
// 参数必须声明进 UnityPerMaterial cbuffer（SRP Batcher；裸声明走 $Globals 在 Tuanjie 不填充——实测坑）。
Shader "Sword/CyberDigital"
{
    Properties
    {
        _BaseCol ("基底深色", Color) = (0.012, 0.016, 0.022, 1)
        _RimCol ("轮廓辉光色 HDR", Color) = (0.22, 0.42, 0.50, 1)

        _RimStrength ("轮廓强度", Range(0.0, 2.0)) = 0.45
        _RimPower ("轮廓聚度", Range(1.0, 8.0)) = 3.0

        _PulseSpeed ("轮廓呼吸速度", Range(0.0, 6.0)) = 1.4
        _PulseAmount ("轮廓呼吸幅度", Range(0.0, 1.0)) = 0.15

        _SweepStrength ("扫描带强度（0=关）", Range(0.0, 1.0)) = 0.08
        _SweepSpeed ("扫描带速度", Range(0.0, 1.0)) = 0.15
        _SweepScale ("扫描带空间周期", Range(0.005, 0.10)) = 0.02
        _SweepSharp ("扫描带锐度", Range(1.0, 16.0)) = 6.0

        _ShadowStrength ("接收阴影强度（0=不接收）", Range(0.0, 1.0)) = 1.0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Back
        ZWrite On

        Pass
        {
            Name "CyberRimUnlit"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            // 场景只吃阴影（2026-12-04 用户定向）：本 shader 仍不受光，但需要采样主光阴影贴图
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseCol;
                float4 _RimCol;
                float _RimStrength;
                float _RimPower;
                float _PulseSpeed;
                float _PulseAmount;
                float _SweepStrength;
                float _SweepSpeed;
                float _SweepScale;
                float _SweepSharp;
                float _ShadowStrength;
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
                float3 normalWS   : TEXCOORD1;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.normalWS = normalize(TransformObjectToWorldNormal(IN.normalOS));
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                return OUT;
            }

            float2 PlanarUV(float3 ws, float3 n)
            {
                float3 a = abs(n);
                if (a.y >= a.x && a.y >= a.z) return ws.xz;
                if (a.x >= a.z) return ws.zy;
                return ws.xy;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float t = _Time.y; // scaled 游戏时间：时停（0x）时轮廓呼吸与扫描随世界凝固

                // 菲涅尔轮廓：视线越掠过表面（dot→0）光越强——只在物件的侧影边缘泛光，
                // 正对视野的表面保持纯黑（不抢视野的核心机制）
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.positionWS);
                float rim = pow(1.0 - saturate(abs(dot(viewDir, normalize(i.normalWS)))), _RimPower);

                // 轮廓呼吸：低频、按世界位置去同步（近处同物件不闪不跳）
                float pulse = 1.0 + _PulseAmount
                    * (0.5 + 0.5 * sin(t * _PulseSpeed + i.positionWS.x * 0.12 + i.positionWS.z * 0.08));

                // 单条缓慢扫描光带（世界空间周期移动；默认近乎不可见）
                float2 puv = PlanarUV(i.positionWS, i.normalWS);
                float sweepPhase = frac(puv.x * _SweepScale - t * _SweepSpeed);
                float sweep = pow(saturate(1.0 - abs(sweepPhase - 0.5) * 2.0), _SweepSharp);

                float3 col = _BaseCol.rgb
                           + _RimCol.rgb * (rim * _RimStrength * pulse + sweep * _SweepStrength);

                // 唯一的光照响应：接收阴影（角色→场景投影）。不受任何点光/环境光影响。
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                half shadow = MainLightRealtimeShadow(shadowCoord);
                col *= lerp(1.0, shadow, saturate(_ShadowStrength));

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
