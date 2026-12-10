// CircuitFloor「稀疏电路地板」（2026-11-26 第一关视觉定向：规则细线电路图作地板主调，
// 精工工业感；要求稀疏、低亮度、绝不抢战斗视野）：
// - 深黑基底（近纯黑，与极简三色体系一致）；
// - 4m 间距的规则正交走线，仅约 40% 被激活，且沿长度按 7.5m 断成段——读作 PCB 走线，不是网格；
// - 焊盘：12m 格点上的硬边小方块（8-bit 像素语汇，无抗锯齿）；
// - 数据脉冲：仅一条主干线上极弱的流动亮点（scaled _Time，时停凝固）；
// - 线宽按 fwidth 对齐像素（≥0.75px），避免远处摩尔纹与闪烁；
// - 距离淡出：远处走线回落到基底，保证画面边缘安静。
// 该 shader 只服务第一关地板材质 Cyber_CircuitFloor.mat，不改共享 Cyber_Digital 材质。
Shader "Sword/CircuitFloor"
{
    Properties
    {
        _BaseCol ("基底色", Color) = (0.005, 0.0065, 0.0085, 1)
        _LineCol ("走线色", Color) = (0.10, 0.21, 0.24, 1)

        _LineStrength ("走线亮度", Range(0.0, 1.0)) = 0.55
        _TraceSpacing ("走线间距（米）", Range(1.0, 12.0)) = 4.0
        _TraceWidth ("走线宽度（米）", Range(0.004, 0.12)) = 0.032
        _TraceCoverage ("走线激活率", Range(0.0, 1.0)) = 0.40
        _SegmentLength ("断段周期（米）", Range(2.0, 24.0)) = 7.5
        _SegmentDensity ("断段保留率", Range(0.0, 1.0)) = 0.62

        _PadSpacing ("焊盘格距（米）", Range(4.0, 32.0)) = 12.0
        _PadSize ("焊盘边长（米）", Range(0.04, 0.8)) = 0.22
        _PadStrength ("焊盘亮度", Range(0.0, 2.0)) = 0.75
        _PadChance ("焊盘出现率", Range(0.0, 1.0)) = 0.55

        _JitterMain ("主干错位幅度（米）", Range(0.0, 2.0)) = 1.0
        _JitterBranch ("支线错位幅度（米）", Range(0.0, 1.5)) = 0.55
        _StaggerLength ("主干阶梯周期（米）", Range(6.0, 40.0)) = 18.0

        _PulseStrength ("数据脉冲亮度", Range(0.0, 1.0)) = 0.18
        _PulseSpeed ("数据脉冲速度", Range(0.0, 2.0)) = 0.10
        _PulseLane ("脉冲主干序号", Float) = 2.0

        _FadeStart ("距离淡出起点（米）", Float) = 26.0
        _FadeEnd ("距离淡出终点（米）", Float) = 95.0

        // ---- 面板分块（2026-12-10：地面从"黑底+线"升级为"拼接板材"） ----
        _PanelSize ("面板尺寸（米）", Range(2.0, 16.0)) = 6.0
        _PanelTintVar ("面板明度扰动", Range(0.0, 0.8)) = 0.30
        _GrooveWidth ("板缝宽度（米）", Range(0.005, 0.2)) = 0.035
        _GrooveCol ("板缝色", Color) = (0.004, 0.007, 0.012, 1)
        _GrooveStrength ("板缝强度", Range(0.0, 1.0)) = 1.0
        _SeamGlowCol ("板缝边缘亮线色", Color) = (0.08, 0.22, 0.30, 1)
        _SeamGlowStrength ("板缝边缘亮线强度", Range(0.0, 1.0)) = 0.55
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Back
        ZWrite On

        Pass
        {
            Name "CircuitFloorUnlit"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseCol;
                float4 _LineCol;
                float _LineStrength;
                float _TraceSpacing;
                float _TraceWidth;
                float _TraceCoverage;
                float _SegmentLength;
                float _SegmentDensity;
                float _PadSpacing;
                float _PadSize;
                float _PadStrength;
                float _PadChance;
                float _JitterMain;
                float _JitterBranch;
                float _StaggerLength;
                float _PulseStrength;
                float _PulseSpeed;
                float _PulseLane;
                float _FadeStart;
                float _FadeEnd;
                float _PanelSize;
                float _PanelTintVar;
                float _GrooveWidth;
                float4 _GrooveCol;
                float _GrooveStrength;
                float4 _SeamGlowCol;
                float _SeamGlowStrength;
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

            float Hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.positionWS.xz;
                float px = max(fwidth(p.x), fwidth(p.y));

                // ---- 规则正交走线（带错位）：最近一条线的世界距离 ----
                float spacing = max(1.0, _TraceSpacing);
                float nx = round(p.x / spacing);
                float nz = round(p.y / spacing);

                // 主干 / 支线分层：每 3 条线一条主干（更亮更粗），其余为稀疏支线
                float mainX = 1.0 - step(0.01, abs(nx - 3.0 * round(nx / 3.0)));
                float mainZ = 1.0 - step(0.01, abs(nz - 3.0 * round(nz / 3.0)));

                // 错位：每条线有自己的横移（支线小、主干大），主干再按阶梯段跳位
                // —— 打掉「全部横平竖直刚好对上」的网格纸感，读作手工布线的电路板
                float stagger = max(6.0, _StaggerLength);
                float stagX = floor(p.y / stagger);
                float stagZ = floor(p.x / stagger);
                // 主干偏移取 4 档离散值（相邻段大概率不同 → 阶梯落差可见），支线用连续小偏移
                float mainQX = floor(Hash21(float2(nx, stagX) + 3.1) * 4.0);
                float mainQZ = floor(Hash21(float2(stagZ, nz) + 5.7) * 4.0);
                float mainOffX = (mainQX - 1.5) * 0.6667 * _JitterMain;
                float mainOffZ = (mainQZ - 1.5) * 0.6667 * _JitterMain;
                float offX = lerp((Hash11(nx * 3.7 + 1.3) * 2.0 - 1.0) * _JitterBranch, mainOffX, mainX);
                float offZ = lerp((Hash11(nz * 4.9 + 2.7) * 2.0 - 1.0) * _JitterBranch, mainOffZ, mainZ);

                float dx = abs(p.x - (nx * spacing + offX));
                float dz = abs(p.y - (nz * spacing + offZ));

                // 线宽分层：主干更粗、支线更细（同一画面里读出主次）
                float aa = max(px * 0.75, 0.0015);
                float halfWX = max(_TraceWidth * 0.5 * lerp(0.78, 1.55, mainX), px * 0.75);
                float halfWZ = max(_TraceWidth * 0.5 * lerp(0.78, 1.55, mainZ), px * 0.75);
                float lineX = 1.0 - smoothstep(halfWX, halfWX + aa, dx);
                float lineZ = 1.0 - smoothstep(halfWZ, halfWZ + aa, dz);

                // 激活率（按线索引）；主干恒激活
                float onX = lerp(step(1.0 - _TraceCoverage, Hash11(nx * 1.37 + 7.31)), 1.0, mainX);
                float onZ = lerp(step(1.0 - _TraceCoverage, Hash11(nz * 2.17 + 3.19)), 1.0, mainZ);

                float segLen = max(2.0, _SegmentLength);
                // 断段（沿线分段 hash）；主干保留 12% 缺口，避免长直贯穿线读成"跑道分道线"
                float segHashX = Hash21(float2(nx, floor(p.y / segLen)));
                float segHashZ = Hash21(float2(floor(p.x / segLen), nz));
                float cutX = lerp(step(1.0 - _SegmentDensity, segHashX),
                                  step(0.12, Hash21(float2(nx, floor(p.y / segLen)) + 7.7)), mainX);
                float cutZ = lerp(step(1.0 - _SegmentDensity, segHashZ),
                                  step(0.12, Hash21(float2(floor(p.x / segLen), nz) + 7.7)), mainZ);

                float traceX = lineX * onX * cutX;
                float traceZ = lineZ * onZ * cutZ;
                float boostX = 1.0 + 0.55 * mainX;
                float boostZ = 1.0 + 0.55 * mainZ;

                // ---- 主干阶梯连接：在阶梯边界用一段横向短线接上前后两段偏移 ----
                // 没有它，错位后的主干只是"断开的长直跑道线"；有了它才是折线电路走线。
                float boundaryX = stagX * stagger;
                float offPrevX = (floor(Hash21(float2(nx, stagX - 1.0) + 3.1) * 4.0) - 1.5) * 0.6667 * _JitterMain;
                float cMinX = min(nx * spacing + offPrevX, nx * spacing + offX);
                float cMaxX = max(nx * spacing + offPrevX, nx * spacing + offX);
                float inSpanX = step(cMinX - aa, p.x) * step(p.x, cMaxX + aa);
                float linkX = (1.0 - smoothstep(halfWX, halfWX + aa, abs(p.y - boundaryX))) * inSpanX * mainX * onX;

                float boundaryZ = stagZ * stagger;
                float offPrevZ = (floor(Hash21(float2(stagZ - 1.0, nz) + 5.7) * 4.0) - 1.5) * 0.6667 * _JitterMain;
                float cMinZ = min(nz * spacing + offPrevZ, nz * spacing + offZ);
                float cMaxZ = max(nz * spacing + offPrevZ, nz * spacing + offZ);
                float inSpanZ = step(cMinZ - aa, p.y) * step(p.y, cMaxZ + aa);
                float linkZ = (1.0 - smoothstep(halfWZ, halfWZ + aa, abs(p.x - boundaryZ))) * inSpanZ * mainZ * onZ;

                // ---- 主干短支线：每 6m 从主干伸出一根 1.6m 短枝（PCB 分支感；稀疏） ----
                float branchCellX = floor(p.y / 6.0);
                float branchOnX = step(0.55, Hash21(float2(nx, branchCellX) + 11.3));
                float branchY = branchCellX * 6.0 + 3.0;
                float branchDirX = step(0.5, Hash21(float2(nx, branchCellX) + 17.9)) * 2.0 - 1.0;
                float bx0 = nx * spacing + offX;
                float bx1 = bx0 + branchDirX * 1.6;
                float inBranchX = step(min(bx0, bx1) - aa, p.x) * step(p.x, max(bx0, bx1) + aa);
                float branchX = (1.0 - smoothstep(halfWX, halfWX + aa, abs(p.y - branchY)))
                              * inBranchX * mainX * onX * branchOnX;

                float branchCellZ = floor(p.x / 6.0);
                float branchOnZ = step(0.55, Hash21(float2(branchCellZ, nz) + 13.7));
                float branchXZ = branchCellZ * 6.0 + 3.0;
                float branchDirZ = step(0.5, Hash21(float2(branchCellZ, nz) + 19.1)) * 2.0 - 1.0;
                float bz0 = nz * spacing + offZ;
                float bz1 = bz0 + branchDirZ * 1.6;
                float inBranchZ = step(min(bz0, bz1) - aa, p.y) * step(p.y, max(bz0, bz1) + aa);
                float branchZ = (1.0 - smoothstep(halfWZ, halfWZ + aa, abs(p.x - branchXZ)))
                              * inBranchZ * mainZ * onZ * branchOnZ;

                // ---- 焊盘：8-bit 硬边方块，格点带随机偏移（不与线严格对孔） ----
                float padSpacing = max(4.0, _PadSpacing);
                float2 padCell = floor(p / padSpacing);
                float2 padCenter = (padCell + 0.5) * padSpacing
                    + (float2(Hash21(padCell + 5.3), Hash21(padCell + 9.1)) - 0.5) * padSpacing * 0.45;
                float2 padD = abs(p - padCenter);
                float pad = step(max(padD.x, padD.y), _PadSize * 0.5)
                          * step(1.0 - _PadChance, Hash21(padCell + 19.7));

                // ---- 数据脉冲：只挂在一条主干走线上，极弱 ----
                float laneMask = 1.0 - step(0.5, abs(nx - round(_PulseLane)));
                float phase = frac(p.y * 0.045 - _Time.y * _PulseSpeed);
                float pulse = laneMask * lineX * onX * cutX
                            * pow(saturate(1.0 - abs(phase - 0.5) * 2.0), 40.0) * _PulseStrength;

                // ---- 面板分块：每块板材有独立明度，板缝压暗、缝边提亮 ----
                // 目的：让地面读作「拼接的实体板材」，而不是一张贴了线的黑纸
                float panelSize = max(2.0, _PanelSize);
                float2 cellUV = p / panelSize;
                float2 cellIdx = floor(cellUV);
                float2 cellFrac = cellUV - cellIdx;
                float panelTint = lerp(1.0 - _PanelTintVar, 1.0 + _PanelTintVar,
                                       Hash21(cellIdx * 1.7 + 4.3));
                float3 panelBase = _BaseCol.rgb * panelTint;

                // 板缝（到最近边界的距离，米）
                float2 edgeDist = min(cellFrac, 1.0 - cellFrac) * panelSize;
                float nearestEdge = min(edgeDist.x, edgeDist.y);
                float gw = max(_GrooveWidth, 0.004);
                float grooveT = 1.0 - smoothstep(gw, gw + aa * 2.0, nearestEdge);
                float seamT = (1.0 - smoothstep(gw, gw + aa * 3.0, nearestEdge))
                            * smoothstep(gw * 0.2, gw * 0.9, nearestEdge);

                float3 col = lerp(panelBase, _GrooveCol.rgb, grooveT * _GrooveStrength);
                col += _SeamGlowCol.rgb * seamT * _SeamGlowStrength;
                col += _LineCol.rgb * (((traceX + linkX + branchX) * boostX
                                      + (traceZ + linkZ + branchZ) * boostZ) * _LineStrength
                                      + pad * _PadStrength + pulse);

                // ---- 距离淡出：远处回落到面板底色（不再回落到纯 _BaseCol，否则远处面板分块会消失） ----
                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                col = lerp(panelBase, col, fade);

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
