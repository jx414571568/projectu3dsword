// CuttablePanel「可斩构件」（2026-11-26 用户反馈：原来的整块品红柱/板太丑）：
// - 主体近黑、只用品红细切边 + 表面接缝表达「可斩」——品红面积从整面降到线级；
// - 面 UV 像素宽切边（fwidth 自适应）+ 沿面分格的接缝条（侧面）→ 读作工业构件/服务器面板；
// - 顶面明显提亮（俯视角下先看到的是顶面，"能切"的第一读点）；
// - 低频呼吸（scaled _Time，时停凝固），与原品红脉冲语汇一致；
// - 距离淡出，远处收敛。
// 只服务第一关可斩物材质 Cyber_CuttableL01；共享 Cyber_Cuttable 不动。
Shader "Sword/CuttablePanel"
{
    Properties
    {
        _BaseCol ("基底色", Color) = (0.014, 0.009, 0.016, 1)
        _EdgeCol ("切边色 HDR", Color) = (1.0, 0.22, 0.58, 1)
        _EdgeStrength ("切边强度", Range(0.0, 2.0)) = 0.85
        _EdgePixels ("切边像素宽", Range(0.5, 4.0)) = 1.3

        _SeamCol ("接缝色", Color) = (0.40, 0.12, 0.26, 1)
        _SeamStrength ("接缝强度", Range(0.0, 1.5)) = 0.32
        _SeamCount ("接缝条数", Range(1.0, 6.0)) = 3.0

        _TopBoost ("顶面提亮", Range(0.0, 3.0)) = 1.45
        _PulseAmount ("呼吸幅度", Range(0.0, 1.0)) = 0.12
        _PulseSpeed ("呼吸速度", Range(0.0, 4.0)) = 1.4

        _FadeStart ("距离淡出起点（米）", Float) = 30.0
        _FadeEnd ("距离淡出终点（米）", Float) = 95.0
        _FadeCol ("淡出色", Color) = (0.012, 0.015, 0.020, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Back
        ZWrite On

        Pass
        {
            Name "CuttablePanelUnlit"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseCol;
                float4 _EdgeCol;
                float _EdgeStrength;
                float _EdgePixels;
                float4 _SeamCol;
                float _SeamStrength;
                float _SeamCount;
                float _TopBoost;
                float _PulseAmount;
                float _PulseSpeed;
                float _FadeStart;
                float _FadeEnd;
                float4 _FadeCol;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.normalWS = normalize(TransformObjectToWorldNormal(IN.normalOS));
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.uv = IN.uv;
                return OUT;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float top = saturate(normalize(i.normalWS).y); // 顶面 = 1
                float side = 1.0 - smoothstep(0.55, 0.9, top);

                // ---- 像素宽切边：面四周一圈细品红线（不再是整面品红） ----
                float2 fw = fwidth(uv) * max(0.5, _EdgePixels);
                float2 edgeD = min(uv, 1.0 - uv);
                float ex = 1.0 - smoothstep(0.0, fw.x, edgeD.x);
                float ez = 1.0 - smoothstep(0.0, fw.y, edgeD.y);
                float edge = saturate(max(ex, ez));

                // ---- 表面接缝：侧面沿 uv.y 等分（面板分格），顶面不画 ----
                float seamCount = max(1.0, _SeamCount);
                float seamPhase = frac(uv.y * seamCount);
                float seamD = min(seamPhase, 1.0 - seamPhase) / seamCount;
                float seam = 1.0 - smoothstep(0.006, 0.006 + fwidth(uv.y) * 1.5, seamD);
                seam *= side;

                // ---- 呼吸（scaled 时间：时停时凝固，与双时间轴纪律一致） ----
                float pulse = 1.0 + _PulseAmount * sin(_Time.y * _PulseSpeed + i.positionWS.x * 0.35 + i.positionWS.z * 0.27);

                float3 col = _BaseCol.rgb * (0.95f + 0.85f * top);
                col += _EdgeCol.rgb * edge * _EdgeStrength * pulse * (1.0 + _TopBoost * top);
                col += _SeamCol.rgb * seam * _SeamStrength;

                // ---- 距离淡出 ----
                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                col = lerp(_FadeCol.rgb, col, fade);

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
