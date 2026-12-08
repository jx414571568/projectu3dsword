// 时停界膜 v3「电子纹路」：中心 80% 原视野原色调，边缘 20% 荧光青灰底
// + 六边形电路网格 + 向内收缩的能量涟漪环 + 放射电弧裂纹（空间斩感）。
// 三层纹路全部由 _TimeStopRealTime（unscaled）驱动：时停中世界凝固、纹路轻微流动。
// 采样走 URP 官方 Blitter 约定（_BlitTexture + _BlitScaleBias，MSAA 安全）。
Shader "Sword/TimeStopFisheye"
{
    Properties
    {
        _EdgeStart ("Edge Start", Range(0.5, 0.95)) = 0.80
        _EdgeFull ("Edge Full", Range(0.85, 1.0)) = 0.97

        _ZoomAmount ("Zoom Stretch", Range(0.0, 0.6)) = 0.26
        _BarrelAmount ("Barrel Bend", Range(0.0, 1.0)) = 0.25

        _DesatAmount ("Edge Desaturate", Range(0.0, 1.0)) = 0.95
        _DarkAmount ("Edge Darken", Range(0.0, 1.0)) = 0.70
        _BaseBlend ("Void Base Blend (0=keep scene visible, 1=void)", Range(0.0, 1.0)) = 0.0
        _BaseCol ("Void Base Color", Color) = (0.016, 0.085, 0.105, 1)
        _GhostAmount ("Scene Ghost Amount", Range(0.0, 1.0)) = 0.22
        _TintCol ("Fluorescent Tint (HDR)", Color) = (0.10, 1.30, 1.45, 1)
        _TintBlend ("Tint Blend", Range(0.0, 1.0)) = 0.50
        _GlowStrength ("Glow Add", Range(0.0, 1.0)) = 0.06

        _HexScale ("Circuit Hex Scale", Range(2.0, 20.0)) = 10.0
        _HexWidth ("Circuit Hex Line Width", Range(0.01, 0.2)) = 0.035
        _HexStrength ("Circuit Hex Strength", Range(0.0, 2.0)) = 1.0
        _HexBlinkSpeed ("Circuit Blink Speed", Range(0.0, 8.0)) = 2.0
        _HexFlowCycles ("Circuit Radial Flow Cycles (0=static)", Range(0.0, 4.0)) = 1.5

        _RippleWaves ("Ripple Count", Range(1.0, 8.0)) = 3.0
        _RippleSpeed ("Ripple Inward Speed", Range(0.0, 3.0)) = 0.9
        _RippleStrength ("Ripple Strength", Range(0.0, 2.0)) = 0.9
        _RippleSharp ("Ripple Sharpness", Range(1.0, 10.0)) = 5.0
        _RippleInward ("Ripple Direction Inward (1=in, 0=out)", Range(0.0, 1.0)) = 1.0

        _CrackCount ("Arc Crack Count", Range(8.0, 64.0)) = 26.0
        _CrackStrength ("Arc Crack Strength", Range(0.0, 2.0)) = 1.1
        _CrackJitterSpeed ("Arc Jitter Speed", Range(0.0, 8.0)) = 2.5
        _CrackInDepth ("Crack Reach Inside Membrane", Range(0.0, 0.4)) = 0.12
        _CrackOutFade ("Crack Fade Rate Outward", Range(0.5, 6.0)) = 2.5

        _RingWidth ("Membrane Ring Width", Range(0.002, 0.05)) = 0.003
        _RingStrength ("Membrane Ring Strength", Range(0.0, 3.0)) = 1.5

        _PulseSpeed ("Base Pulse Speed", Range(0.0, 8.0)) = 3.0
        _PulseAmount ("Base Pulse Amount", Range(0.0, 0.5)) = 0.10
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "TimeStopFisheye"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            Texture2D _BlitTexture;
            SamplerState sampler_BlitTexture;
            float4 _BlitScaleBias;

            // 材质参数必须声明进 UnityPerMaterial cbuffer（SRP Batcher 兼容布局）：
            // 裸 HLSL 声明走 legacy $Globals 绑定，Tuanjie 的 Blit 渲染路径下不填充（实测画面不消费材质值）
            cbuffer UnityPerMaterial
            {
                float _EdgeStart;
                float _EdgeFull;
                float _ZoomAmount;
                float _BarrelAmount;
                float _DesatAmount;
                float _DarkAmount;
                float _BaseBlend;
                float4 _BaseCol;
                float _GhostAmount;
                float _TintBlend;
                float _GlowStrength;
                float4 _TintCol;
                float _HexScale;
                float _HexWidth;
                float _HexStrength;
                float _HexBlinkSpeed;
                float _HexFlowCycles;
                float _RippleWaves;
                float _RippleSpeed;
                float _RippleStrength;
                float _RippleSharp;
                float _RippleInward;
                float _CrackCount;
                float _CrackStrength;
                float _CrackJitterSpeed;
                float _CrackInDepth;
                float _CrackOutFade;
                float _RingWidth;
                float _RingStrength;
                float _PulseSpeed;
                float _PulseAmount;
            }

            float _TimeStopIntensity;
            float _TimeStopRealTime;
            float4 _ScreenParams;

            struct Attributes { uint vertexID : SV_VertexID; };
            struct Varyings { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            // 全屏三角 + texcoord y 翻转（Tuanjie Blit 环境实测必需，VLM 红方块判向确认：
            // 无翻转版画面上下颠倒；此翻转经人眼视角终验为正确方向）
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float2 uv = float2((v.vertexID << 1) & 2, v.vertexID & 2);
                float2 texcoord = float2(uv.x, 1.0 - uv.y);
                o.uv = texcoord * _BlitScaleBias.xy + _BlitScaleBias.zw;
                o.pos = float4(uv * 2.0 - 1.0, 0.0, 1.0);
                return o;
            }

            float Hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float LumaOf(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

            // 六边形距离场（flat-top hex）：0=中心 → 0.5=边（修正版：
            // max(dot(p, normalize(1,1.73)), p.x)——旧版系数错位会画出三角拼贴带）
            float HexDist(float2 p)
            {
                p = abs(p);
                return max(p.x * 0.5 + p.y * 0.8660254, p.x);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float intensity = _TimeStopIntensity;
                float4 src = _BlitTexture.Sample(sampler_BlitTexture, i.uv);
                if (intensity <= 0.001) return src;

                float t = _TimeStopRealTime;
                float aspect = _ScreenParams.x / _ScreenParams.y;

                // —— 边缘距离场（Chebyshev，中心80%/边缘20%）——
                // 基底从界膜线外一点起：亮环线与基底之间自然形成暗隙，界膜边界感立起来
                float2 a2 = abs(i.uv - 0.5) * 2.0;
                float edgeDist = max(a2.x, a2.y);
                float edge = smoothstep(_EdgeStart + 0.012, _EdgeFull, edgeDist) * intensity;

                // —— 鱼眼凸变（径向收缩 + 曲率） ——
                float2 c = (i.uv - 0.5) * float2(aspect, 1.0);
                float rMax = 0.5 * sqrt(aspect * aspect + 1.0);
                float rNorm = saturate(length(c) / rMax);
                float shrink = _ZoomAmount * edge * (0.4 + 0.6 * rNorm);
                float2 cS = c * (1.0 - shrink);
                cS *= 1.0 + _BarrelAmount * edge * rNorm * rNorm;
                float2 uvS = 0.5 + cS / float2(aspect, 1.0);
                float3 col = _BlitTexture.Sample(sampler_BlitTexture, uvS).rgb;

                // —— 基底：异空间深青灰（时停吞没带）+ 一丝场景幽灵残影 ——
                float lum = dot(col, float3(0.2126, 0.7152, 0.0722));
                float3 ghost = (lum * _DesatAmount * (1.0 - _DarkAmount)).xxx * _TintCol.rgb * _GhostAmount;
                float3 baseCol = _BaseCol.rgb + ghost;
                baseCol *= 1.0 + _PulseAmount * sin(t * _PulseSpeed - edgeDist * 7.0);
                col = lerp(col, baseCol, edge * _BaseBlend);

                // —— 边缘带宽（0=界膜线 → 1=画面角）：涟漪 / hex 径向流动 / 纹路分布共用 ——
                float band = saturate((edgeDist - _EdgeStart) / (1.0 - _EdgeStart));

                // —— 纹路①：六边形电路网格（细线 + cell 明灭呼吸） ——
                float2 huv = i.uv * float2(aspect, 1.0) * _HexScale;
                float2 r2 = float2(1.0, 1.7320508);
                float2 h2 = r2 * 0.5;
                float2 a3 = fmod(huv, r2) - h2;
                float2 b2 = fmod(huv + h2, r2) - h2;
                float2 gv = dot(a3, a3) < dot(b2, b2) ? a3 : b2;
                float2 cellId = huv - gv;
                float hd = HexDist(gv);                       // 0=中心 → 0.5=hex 边
                float hexLine = 1.0 - smoothstep(0.0, _HexWidth * 0.35, abs(hd - 0.5)); // 边线细描
                float cellHash = Hash12(cellId);
                float blink = step(0.60, cellHash)
                            * (0.35 + 0.65 * (0.5 + 0.5 * sin(t * _HexBlinkSpeed + cellHash * 6.2831)));
                float nodeDot = 1.0 - smoothstep(0.0, _HexWidth * 0.6, length(gv));    // 顶点节点微光
                // 径向明暗波：独立于 cell 随机明灭的确定性波带，band 相位 +t → 波峰随时间向中心游走
                // （能量吸入感）；_HexFlowCycles=波数，0=全局同步呼吸；调制深度 ±33% 保证波带可辨
                float flow = 0.5 + 0.5 * sin(band * _HexFlowCycles * 6.2831 + t * _HexBlinkSpeed);
                float3 lineHex = _TintCol.rgb * (hexLine * (0.45 + 0.55 * blink) * (0.35 + 0.65 * flow)
                                               + nodeDot * blink * 0.5)
                               * _HexStrength * edge;

                // —— 角度域（涟漪与电弧共用） ——
                float angle = atan2(c.y, c.x) / 6.2831 + 0.5;
                float dAngle = abs(frac(angle * _CrackCount + 0.5) - 0.5) * 2.0; // 0=贴弧线
                float nearArc = 1.0 - saturate(dAngle * 3.0);                    // 电弧附近≈1

                // —— 纹路②：涟漪脉冲（带宽归一化相位：波峰稳定落在带内；电弧方位增强） ——
                // 方向：_RippleInward=1 波峰向内收缩（能量被吸入中心）；=0 向外扩散（旧行为）
                float rippleDir = lerp(-1.0, 1.0, _RippleInward);
                float rp = band * _RippleWaves + rippleDir * t * _RippleSpeed * 0.4;
                float ripple = pow(saturate(1.0 - abs(frac(rp) - 0.5) * 2.2), 3.0);
                ripple *= 0.55 + 0.45 * nearArc;   // 全向可见基线 + 电弧方位增强（向内运动感的主载体）
                float3 lineRipple = _TintCol.rgb * ripple * _RippleStrength * edge;

                // —— 纹路③：放射电弧裂纹（白热内芯，独立刺入 mask） ——
                float wob = (Hash12(float2(floor(angle * _CrackCount), 3.3)) - 0.5)
                           * 0.35 * sin(t * _CrackJitterSpeed * 0.8);                   // 摆动量
                float seg = (angle + wob) * _CrackCount;
                float id = floor(seg);
                float f = frac(seg);
                float jitterSeed = Hash12(float2(id, floor(t * _CrackJitterSpeed)));
                float crackLine = pow(saturate(1.0 - abs(f - 0.5) * 2.0), 22.0 + 12.0 * jitterSeed);
                float alive = step(0.42, Hash12(float2(id, 7.7)));
                // 刺入区：界膜线内侧 _CrackInDepth 处起向内渐隐，越靠界膜线越亮；
                // 出界膜线后按 _CrackOutFade 快速淡出（空间被切开的痕迹，显隐边界与透明度渐变均可调）
                float crackFade = saturate((edgeDist - (_EdgeStart - _CrackInDepth)) / max(_CrackInDepth * 0.83, 0.01))
                                * saturate(1.0 - (edgeDist - _EdgeStart) * _CrackOutFade);
                float3 lineCrack = lerp(_TintCol.rgb, float3(1.8, 1.8, 1.8), crackLine * 0.75) // 白热内芯
                                  * crackLine * alive * crackFade
                                  * _CrackStrength * (0.5 + 0.5 * jitterSeed) * intensity;

                // —— 界膜环（切口白线：呼吸 + 内侧焦黑吞没带，密封切割感） ——
                float ring = 1.0 - smoothstep(0.0, _RingWidth, abs(edgeDist - _EdgeStart));
                ring *= 1.0 - 0.45 * saturate((rNorm - 0.86) * 5.0);
                ring *= 0.85 + 0.15 * sin(t * 2.2);
                // 切口内侧焦黑带：界膜线向内 ~6% 画面宽，场景物体压暗+去饱和（密封吞没）
                float inShade01 = saturate((_EdgeStart - edgeDist) / 0.06);
                float innerShade = smoothstep(0.0, 0.12, inShade01) * (1.0 - inShade01 * inShade01 * 0.35);
                float3 sceneCol = col;
                col = lerp(col, LumaOf(col) * 0.32 * _BaseCol.rgb * 6.0, innerShade * intensity * _BaseBlend);
                float3 lineRing = lerp(_TintCol.rgb, float3(1.5, 1.5, 1.5), ring * 0.5)
                                * ring * _RingStrength * intensity;

                // —— max 聚合（防加法过曝白化），一次叠加 ——
                float3 lines = max(max(lineHex, lineRipple), max(lineCrack, lineRing));
                col += lines;
                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
