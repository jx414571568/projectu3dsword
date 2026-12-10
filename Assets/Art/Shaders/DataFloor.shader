// DataFloor（2026-12-10 参考 Tron Grid 设计语言重写）
// 依据参考的核心原则：
//   ① 纯黑虚空为底，不铺大面积灰蓝色（否则读作污渍/雾）
//   ② 线条是主角：饱和青色、窄辉光（轴心最亮，数个像素内落黑）
//   ③ 只有硬边，没有大范围渐变
//   ④ 网格是"坐标系统本身"，不是装饰
// 三种模式：
//   0 = 2m 主网格 + 2m 细分淡线 + 交叉节点
//   1 = 4m 粗网格 + 中央跑道双光带
//   2 = 1m 细网格 + 4m 粗网格（双层层次）
Shader "Sword/DataFloor"
{
    Properties
    {
        _BaseCol ("虚空底色", Color) = (0.004, 0.006, 0.010, 1)
        _LineCol ("网格线色", Color) = (0.20, 0.75, 1.00, 1)
        _LineIntensity ("网格线强度", Range(0.0, 4.0)) = 1.6
        _LineWidth ("线宽（米）", Range(0.004, 0.10)) = 0.026
        _HaloWidth ("辉光宽度（米）", Range(0.005, 0.30)) = 0.055

        _CellSize ("主网格尺寸（米）", Range(0.5, 12.0)) = 2.0
        _SubDiv ("细分倍数（1=关闭）", Range(1.0, 8.0)) = 2.0
        _SubIntensity ("细分线强度", Range(0.0, 1.0)) = 0.25

        _NodeCol ("交叉节点色", Color) = (0.55, 0.95, 1.30, 1)
        _NodeSize ("节点半径（米）", Range(0.01, 0.30)) = 0.075
        _NodeStrength ("节点强度", Range(0.0, 3.0)) = 0.0
        _NodeSpacing ("节点间距（米）", Range(1.0, 16.0)) = 4.0

        _LaneCol ("跑道光带色", Color) = (0.30, 0.85, 1.20, 1)
        _LaneStrength ("跑道强度", Range(0.0, 3.0)) = 0.0
        _LaneSpacing ("跑道间距（米）", Range(0.5, 6.0)) = 1.6

        _PulseSpeed ("扫描速度", Range(0.0, 2.0)) = 0.06
        _PulseStrength ("扫描强度", Range(0.0, 1.0)) = 0.12

        _Mode ("模式（0/1/2）", Float) = 0
        _FadeStart ("距离淡出起点（米）", Float) = 45.0
        _FadeEnd ("距离淡出终点（米）", Float) = 150.0

        // ---- 平面镜反射（2026-12-10）：参考 Ghostrunner Cybervoid，地面靠倒影读作"虚拟镜面" ----
        _ReflectionTex ("反射贴图（运行时注入）", 2D) = "black" {}
        _ReflectionStrength ("反射强度", Range(0.0, 1.5)) = 0.85
        _ReflectionTint ("反射染色", Color) = (0.55, 0.85, 1.0, 1)
        _ReflectionBlur ("反射柔化（UV 偏移）", Range(0.0, 0.02)) = 0.004
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Back
        ZWrite On

        Pass
        {
            Name "DataFloorPass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseCol;
                float4 _LineCol;
                float _LineIntensity;
                float _LineWidth;
                float _HaloWidth;
                float _CellSize;
                float _SubDiv;
                float _SubIntensity;
                float4 _NodeCol;
                float _NodeSize;
                float _NodeStrength;
                float _NodeSpacing;
                float4 _LaneCol;
                float _LaneStrength;
                float _LaneSpacing;
                float _PulseSpeed;
                float _PulseStrength;
                float _Mode;
                float _FadeStart;
                float _FadeEnd;
                float4 _ReflectionTint;
                float _ReflectionStrength;
                float _ReflectionBlur;
            CBUFFER_END

            TEXTURE2D(_ReflectionTex);
            SAMPLER(sampler_ReflectionTex);

            // 全局矩阵：镜像相机的视图投影（由 PlanarReflectionMirror 通过 Shader.SetGlobalMatrix 注入）
            float4x4 _MirrorVP;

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

            // 到最近网格线的距离（米）
            float GridDist(float2 p, float cell)
            {
                float2 f = abs(frac(p / cell + 0.5) - 0.5) * cell;
                return min(f.x, f.y);
            }

            // 一条线 + 窄辉光：轴心 1，_HaloWidth 之外落 0
            float LineMask(float dist, float core, float halo)
            {
                float c = 1.0 - smoothstep(core, core + 1e-4, dist);
                float h = 1.0 - smoothstep(core, halo, dist);
                return c + h * 0.55;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.positionWS.xz;
                float3 col = _BaseCol.rgb;

                // 主网格
                float cell = max(0.5, _CellSize);
                float dMain = GridDist(p, cell);
                float mainLine = LineMask(dMain, _LineWidth, _HaloWidth);

                // 细分网格（更淡）
                float subLine = 0.0;
                if (_SubDiv > 1.5)
                {
                    float dSub = GridDist(p, cell / _SubDiv);
                    subLine = (1.0 - smoothstep(_LineWidth * 0.6, _HaloWidth * 0.8, dSub)) * _SubIntensity;
                }

                float lines = max(mainLine, subLine);
                col += _LineCol.rgb * (_LineIntensity * lines);

                // 交叉节点：只在主网格交点
                if (_NodeStrength > 0.0)
                {
                    float2 cellIdx = round(p / cell);
                    float2 nodePos = cellIdx * cell;
                    float nodeDist = length(p - nodePos);
                    float node = 1.0 - smoothstep(_NodeSize * 0.5, _NodeSize, nodeDist);
                    // 稀疏：每 NodeSpacing/cell 个交点才亮
                    float sp = max(cell, _NodeSpacing) / cell;
                    float2 q = abs(fmod(cellIdx, sp));
                    float pick = step(sp - 0.5, max(q.x, q.y) + min(q.x, q.y));
                    col += _NodeCol.rgb * (node * _NodeStrength * pick);
                }

                // 跑道双光带（模式 1）：沿 X 的等距长条
                if (_LaneStrength > 0.0)
                {
                    float laneD = abs(frac(p.y / max(0.5, _LaneSpacing) + 0.5) - 0.5) * _LaneSpacing;
                    float lane = 1.0 - smoothstep(_LineWidth * 1.2, _HaloWidth * 2.2, laneD);
                    // 虚线：沿 X 每 3m 断一次
                    float dash = step(0.35, frac(p.x / 3.0));
                    col += _LaneCol.rgb * (lane * _LaneStrength * dash);
                }

                // 扫描：一条沿 Y 缓慢移动的极弱亮带
                if (_PulseStrength > 0.0)
                {
                    float scan = frac(p.y * 0.02 - _Time.y * _PulseSpeed);
                    float band = pow(saturate(1.0 - abs(scan - 0.5) * 2.0), 30.0);
                    col += _LineCol.rgb * (band * _PulseStrength);
                }

                // 距离淡出：远处回到虚空
                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                col = lerp(_BaseCol.rgb, col, fade);

                // ---- 平面镜反射：按屏幕 UV 采样镜像相机的结果 ----
                // 水平镜面且镜像相机投影与主相机一致时，倒影落在同一屏幕位置。
                // ---- 平面镜反射：用镜像相机的视图投影矩阵投影世界坐标 ----
                // 比"屏幕 UV"稳：不受渲染缩放、截图分辨率、相机 targetTexture 影响。
                float4 clip = mul(_MirrorVP, float4(i.positionWS, 1.0));
                float2 ruv = clip.xy / max(clip.w, 1e-5);
                ruv = ruv * 0.5 + 0.5;
                float3 refl = 0;
                if (ruv.x > 0 && ruv.x < 1 && ruv.y > 0 && ruv.y < 1)
                {
                    // 三tap 竖向模糊：镜面不该像玻璃一样锐利，柔化后线条不会"加倍"
                    float2 o = float2(0.0, _ReflectionBlur);
                    refl = SAMPLE_TEXTURE2D(_ReflectionTex, sampler_ReflectionTex, ruv).rgb * 0.5
                         + SAMPLE_TEXTURE2D(_ReflectionTex, sampler_ReflectionTex, ruv + o).rgb * 0.25
                         + SAMPLE_TEXTURE2D(_ReflectionTex, sampler_ReflectionTex, ruv - o).rgb * 0.25;
                }
                // 用 max 混合：只让"更亮的部分"（发光体、角色边缘）叠上来，
                // 避免整片暗色墙体把地面染成蓝洗。
                float3 reflLit = refl * _ReflectionTint.rgb * _ReflectionStrength;
                col = max(col, reflLit * fade);

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
