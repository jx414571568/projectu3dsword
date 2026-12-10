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
        _EdgeMode ("棱线模式（0=全棱 1=只顶/底棱）", Range(0.0, 1.0)) = 1.0
        _BottomBoost ("底边加强（落地感）", Range(0.0, 3.0)) = 0.0
        _TopTint ("顶面微亮（0=关闭）", Range(0.0, 1.0)) = 0.0
        _TopFaceCol ("顶面填充色（实心感）", Color) = (0.055, 0.075, 0.100, 1)
        _TopFaceStrength ("顶面填充强度", Range(0.0, 1.0)) = 0.0
        _VerticalGradPower ("纵向渐变指数（上亮下沉）", Range(0.3, 4.0)) = 1.4
        _ContactDarken ("底部接触阴影强度", Range(0.0, 1.0)) = 0.0
        _BevelWidth ("倒角带宽度（对象空间）", Range(0.002, 0.15)) = 0.035
        _BevelStrength ("倒角带亮度", Range(0.0, 1.0)) = 0.0
        _FaceNoise ("面噪点幅度", Range(0.0, 0.3)) = 0.0
        _FaceNoiseScale ("面噪点密度", Range(1.0, 80.0)) = 24.0
        _FadeStart ("距离淡出起点（米）", Float) = 30.0
        _FadeEnd ("距离淡出终点（米）", Float) = 110.0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        // 倒角网格的三角形缠绕不保证一致（法线手工给定），关闭背面剔除更稳
        Cull Off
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
                float _EdgeMode;
                float _BottomBoost;
                float _TopTint;
                float4 _TopFaceCol;
                float _TopFaceStrength;
                float _VerticalGradPower;
                float _ContactDarken;
                float _BevelWidth;
                float _BevelStrength;
                float _FaceNoise;
                float _FaceNoiseScale;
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
                // 全棱：12 条都亮（线框感强，反射时会加倍）
                float allEdges = saturate(near.x * near.y + near.y * near.z + near.x * near.z);
                // 只顶/底棱：水平环绕的那两圈（y 贴近 ±0.5 且 x 或 z 也贴边）
                float rimEdges = saturate(near.y * max(near.x, near.z));
                float edge = lerp(allEdges, rimEdges, saturate(_EdgeMode));

                // 底边加强：贴地那一圈更亮，视觉上"压在地上"，避免读成悬空线框
                float bottomNear = 1.0 - smoothstep(0.0, max(fwidth(p.y) * 6.0, 1e-4), abs(p.y + 0.5));
                edge *= 1.0 + _BottomBoost * bottomNear;

                // ③ 顶面填充 + 纵向渐变：
                //    俯视主要看顶面，全黑会读成空心线框；
                //    侧面再叠一条"上亮下沉"的纵向渐变，暗示光从上方落下，避免整块平涂。
                float topFace = saturate(N.y);
                col = lerp(col, _TopFaceCol.rgb, topFace * _TopFaceStrength);

                float vy = saturate(p.y + 0.5);                       // 0=底 1=顶
                float grad = pow(vy, max(_VerticalGradPower, 0.3));
                float sideMask = 1.0 - topFace;                       // 侧面才走渐变
                col = lerp(col, col * lerp(0.35, 1.6, grad), sideMask);

                // 接触阴影：贴地那一段压暗，读作"压在地上"而非悬浮
                float contact = 1.0 - smoothstep(0.0, 0.35, vy);
                col *= 1.0 - _ContactDarken * contact;

                col += _BaseCol.rgb * topFace * _TopTint * 4.0;

                // ③.4 倒角带：棱边内侧一圈柔和的亮带，读作"倒角反光"，避免纯平面板
                float nearestFace = min(min(dist.x, dist.y), dist.z);
                float bevel = 1.0 - smoothstep(_BevelWidth * 0.25, _BevelWidth, nearestFace);
                col += _EdgeCol.rgb * (bevel * _BevelStrength);

                // ③.45 面噪点：打掉平涂感（低频，不闪烁）
                if (_FaceNoise > 0.0)
                {
                    float n = frac(sin(dot(floor(p * _FaceNoiseScale), float3(12.9898, 78.233, 37.719))) * 43758.5453);
                    col *= 1.0 + (n - 0.5) * _FaceNoise;
                }

                // ③.5 棱边发光（叠在最上层）
                col += _EdgeCol.rgb * (edge * _EdgeIntensity);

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
