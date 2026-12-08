// PixelBlock「8-bit 方块堆积」（2026-11-26 第一关视觉定向：多层级数字点位图/矢量方块做后景）：
// - Unlit 深黑体；每个方块面自带 UV0（0..1），边缘画像素宽细线 → 方块轮廓即"矢量线稿"；
// - 亮窗：面内量化点阵（默认 6×6），按 hash 稀疏点亮 → 远景楼群的数字点位图感；
// - 顶点色承载 per-block 明暗与窗口种子（r=明暗、g=图案种子；顶面更亮），堆叠出层次；
// - 可选横向数据扫描条（极弱，scaled _Time，时停凝固）；
// - 距离淡出到背景色，让远处楼群自然沉进夜色。
// 只服务第一关环境装饰层（Env_* 合并网格），不参与光照、不投影。
Shader "Sword/PixelBlock"
{
    Properties
    {
        _BaseCol ("基底色", Color) = (0.010, 0.013, 0.017, 1)
        _LineCol ("边缘线色", Color) = (0.20, 0.36, 0.40, 1)
        _LineStrength ("边缘线亮度", Range(0.0, 2.0)) = 0.42
        _LinePixels ("边缘线像素宽", Range(0.5, 4.0)) = 1.0

        _WindowCol ("亮窗色", Color) = (0.42, 0.68, 0.72, 1)
        _WindowGrid ("亮窗点阵", Range(2.0, 16.0)) = 6.0
        _WindowDensity ("亮窗密度", Range(0.0, 1.0)) = 0.10
        _WindowStrength ("亮窗亮度", Range(0.0, 2.0)) = 0.55
        _WindowInset ("亮窗内缩", Range(0.0, 0.35)) = 0.14

        _ScanStrength ("数据扫描条亮度", Range(0.0, 1.0)) = 0.0
        _ScanSpeed ("数据扫描速度", Range(0.0, 2.0)) = 0.08
        _ScanDensity ("数据扫描密度", Range(4.0, 48.0)) = 18.0

        _FadeStart ("距离淡出起点（米）", Float) = 30.0
        _FadeEnd ("距离淡出终点（米）", Float) = 92.0
        _FadeCol ("淡出色", Color) = (0.024, 0.028, 0.036, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off
        ZWrite On

        Pass
        {
            Name "PixelBlockUnlit"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseCol;
                float4 _LineCol;
                float _LineStrength;
                float _LinePixels;
                float4 _WindowCol;
                float _WindowGrid;
                float _WindowDensity;
                float _WindowStrength;
                float _WindowInset;
                float _ScanStrength;
                float _ScanSpeed;
                float _ScanDensity;
                float _FadeStart;
                float _FadeEnd;
                float4 _FadeCol;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float4 color : COLOR0;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float shade = i.color.r; // per-block 明暗（顶面 > 侧面）

                // ---- 面内边缘线（按像素对齐：fwidth 让不同尺寸方块线宽一致） ----
                float2 fw = fwidth(uv) * max(0.5, _LinePixels);
                float2 edgeD = min(uv, 1.0 - uv);
                float ex = 1.0 - smoothstep(0.0, fw.x, edgeD.x);
                float ez = 1.0 - smoothstep(0.0, fw.y, edgeD.y);
                float edge = saturate(max(ex, ez));

                // ---- 亮窗：量化点阵 + hash 稀疏点亮（少数点还带低频闪烁） ----
                float grid = max(2.0, _WindowGrid);
                float2 cell = floor(uv * grid);
                float2 local = frac(uv * grid);
                float winHash = Hash21(cell + i.color.g * 173.3);
                float winOn = step(1.0 - _WindowDensity, winHash);
                float inset = max(0.0, _WindowInset);
                float2 insetMask = step(local, 1.0 - inset) * step(inset, local);
                float flicker = 0.55 + 0.45 * sin(_Time.y * 0.9 + winHash * 31.4);
                float window = winOn * insetMask.x * insetMask.y * flicker;

                // ---- 可选横向数据扫描条（极弱；默认关闭） ----
                float scanPhase = frac(uv.y * max(4.0, _ScanDensity) * 0.25 - _Time.y * _ScanSpeed);
                float scan = smoothstep(0.94, 1.0, scanPhase) * _ScanStrength;

                float3 col = _BaseCol.rgb * (0.55 + 0.75 * shade);
                col += _LineCol.rgb * (edge * _LineStrength * shade);
                col += _WindowCol.rgb * (window * _WindowStrength * shade);
                col += _LineCol.rgb * scan;

                // ---- 距离淡出：远处沉入夜色 ----
                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                col = lerp(_FadeCol.rgb, col, fade);

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
