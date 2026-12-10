// EdgeLitBlock「边缘发光体」（2026-12-10，B 方向：深空荧光）：
// 用途：墙、掩体、场地结构。设计依据 RENDER-002 / 参考 Tron Legacy：
//   主导光源是物体自发光本身，实体面沉在阴影里，只有「棱」「边」漏出光。
// 实现要点：
//   ① 完全不读任何灯光（unlit），面片只用 _BaseCol（近黑冷调）；
//   ② 棱边自发光：对世界法线做屏幕空间求导——法线突变处即几何棱边/轮廓；
//   ③ 顶面可选微亮（_TopTint）：俯视角下帮助读出体积，但保持远低于边缘亮度；
//   ④ 距离淡出：远处棱线回落到基底，避免整个画面边缘发噪。
Shader "Sword/EdgeLitBlock"
{
    Properties
    {
        _BaseCol ("面片色（近黑冷调）", Color) = (0.018, 0.026, 0.042, 1)
        _EdgeCol ("棱边光色", Color) = (0.35, 0.75, 0.95, 1)
        _EdgeIntensity ("棱边强度", Range(0.0, 4.0)) = 1.0
        _EdgeWidthPx ("棱边宽度（屏幕像素）", Range(0.5, 8.0)) = 1.5
        _TopTint ("顶面微亮（0=关闭）", Range(0.0, 1.0)) = 0.0
        _FadeStart ("距离淡出起点（米）", Float) = 30.0
        _FadeEnd ("距离淡出终点（米）", Float) = 110.0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Back
        ZWrite On

        Pass
        {
            Name "EdgeLitUnlit"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseCol;
                float4 _EdgeCol;
                float _EdgeIntensity;
                float _EdgeWidthPx;
                float _TopTint;
                float _FadeStart;
                float _FadeEnd;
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
                float3 positionOS : TEXCOORD2;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.positionOS = IN.positionOS.xyz;
                return OUT;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float3 N = normalize(i.normalWS);

                // ① 面片：近黑冷调
                float3 col = _BaseCol.rgb;

                // ② 棱边：用**对象空间**判定——单位立方体顶点在 ±0.5，
                //    同时贴近两个面平面 = 棱。这样 12 条棱都精确命中，
                //    且不依赖邻像素（方块剪影本身就是棱，导数法捕捉不到）。
                float3 p = i.positionOS;
                float3 dist = abs(abs(p) - 0.5);              // 到各面平面的距离
                float3 pxWidth = fwidth(p) * _EdgeWidthPx;    // 每轴 N 像素对应的对象空间宽度
                float3 near = 1.0 - smoothstep(0.0, max(pxWidth, 1e-5), dist);
                float edge = saturate(near.x * near.y + near.y * near.z + near.x * near.z);

                // ③ 顶面微亮（可选）：俯视角下补一点体积感
                float top = saturate(N.y) * _TopTint;

                col += _EdgeCol.rgb * (edge * _EdgeIntensity) + _BaseCol.rgb * top * 4.0;

                // ④ 距离淡出
                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                float3 baseOnly = _BaseCol.rgb;
                col = lerp(baseOnly, col, fade);

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
