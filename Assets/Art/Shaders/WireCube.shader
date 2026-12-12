// WireCube（2026-12-12）：线框方块——面片全透明，只有 12 条棱发光。
// 用途：把一个「实心地块」打散成 40~50 个互相穿模的线框小方块，
//   靠每块的线宽/亮度差异 + 距离淡出形成深度层次，破掉俯视时的「平板片感」。
// 实现要点：
//   ① 面片 alpha 默认 0（中间透明），只有对象空间棱线可见；
//   ② 棱线判定沿用 EdgeLitBlock 的「同时贴近两个面平面 = 棱」，不依赖邻像素；
//   ③ _EdgeWidthPx / _EdgeIntensity 由每块的 MaterialPropertyBlock 单独给，
//      近处/大块用粗亮线、远处/小块用细暗线，形成深度隔离；
//   ④ 距离淡出把远端棱线压向背景，避免整团糊成一片。
Shader "Sword/WireCube"
{
    Properties
    {
        _EdgeCol ("棱线色", Color) = (0.36, 0.82, 1.0, 1)
        _EdgeIntensity ("棱线强度", Range(0.0, 4.0)) = 1.0
        _EdgeWidthPx ("棱线宽度（屏幕像素）", Range(0.5, 6.0)) = 1.6
        _FaceCol ("面片填充色", Color) = (0.02, 0.03, 0.045, 1)
        _FaceAlpha ("面片残余透明度（0=全透）", Range(0.0, 1.0)) = 0.0
        _FadeStart ("距离淡出起点（米）", Float) = 12.0
        _FadeEnd ("距离淡出终点（米）", Float) = 45.0
        _MinAlpha ("最远棱线保留比例", Range(0.0, 1.0)) = 0.15
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        // 倒角/线框的三角形缠绕不保证一致，关掉背面剔除更稳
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
                // 对象空间棱线判定：单位立方体顶点在 ±0.5，
                // 同时贴近两个面平面 = 棱（12 条）。
                float3 p = i.positionOS;
                float3 dist = abs(abs(p) - 0.5);
                float3 pxWidth = fwidth(p) * _EdgeWidthPx;
                float3 near = 1.0 - smoothstep(0.0, max(pxWidth, 1e-5), dist);
                float edge = saturate(near.x * near.y + near.y * near.z + near.x * near.z);

                // 距离淡出：远端棱线压暗压细，形成整团的纵深
                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                fade = lerp(_MinAlpha, 1.0, fade);

                // 棱线发光 + 可选的面片残填
                float3 col = _EdgeCol.rgb * (_EdgeIntensity * fade) + _FaceCol.rgb * (_FaceAlpha * fade);
                float alpha = saturate(edge * fade + _FaceAlpha * fade);

                return float4(col, alpha);
            }
            ENDHLSL
        }
    }
}
