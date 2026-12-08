// GroundScarDigital「地面刀痕 · 数字乱码侵蚀」（2026-11-29 第 3 版：黑客数字空间）
// - 常驻数字质感：数据格 + 比特像素 + 随机断格 + 沿刀路扫描光带 + 色散错位（青/暖红）。
// - 消散（2026-11-29 用户 5 点反馈）：
//   ① 不再用整齐方格：侵蚀块按「行错位（砖块）+ 块内 2×2 子块不同步死亡」打散；
//   ② 前沿显示清晰的 3×5 数字位图残片（亮青），不是单纯把块挖空；
//   ③ 低概率「error 红色异质块」：进入侵蚀窗口后快速闪烁（约 2 次）再消失；
//   ④ 外围先碎：用「块范围」到边缘的距离算需求，最外侧块从 0 开始；
//   ⑤ 内外双向同步：横截面 min(边缘向内, 中心向外) 同相位推进；沿刀路（两端/2/3）稍晚。
// 参数必须声明进 UnityPerMaterial cbuffer（SRP Batcher；裸声明走 $Globals 在 Tuanjie 不填充——实测坑）。
Shader "Sword/GroundScarDigital"
{
    Properties
    {
        _ScarColor ("刀痕色 HDR", Color) = (1.05, 1.05, 1.09, 1)
        _GlitchColor ("乱码高光色 HDR", Color) = (2.0, 2.0, 2.1, 1)
        _DataColor ("数字数据色 HDR（青白）", Color) = (0.35, 1.5, 1.8, 1)
        _ErrorColor ("Error 红块 HDR", Color) = (3.2, 0.12, 0.08, 1)

        _Erode ("消散进度 0→1", Range(0.0, 1.0)) = 0.0
        _PeakU ("最粗处位置（0.66=2/3）", Range(0.2, 0.95)) = 0.66

        _CellU ("沿刀向侵蚀块数", Range(4.0, 160.0)) = 56.0
        _CellV ("横向侵蚀块数", Range(3.0, 20.0)) = 8.0
        _Jitter ("块阈值抖动", Range(0.0, 0.5)) = 0.28
        _Softness ("侵蚀软度", Range(0.01, 0.6)) = 0.08

        _GlitchAmount ("乱码强度", Range(0.0, 2.0)) = 1.0
        _GlitchShift ("前沿块错位", Range(0.0, 0.3)) = 0.1
        _DigitStrength ("数字残片强度", Range(0.0, 2.0)) = 1.0
        _CharBase ("字符带基础亮度（压暗底色）", Range(0.05, 1.0)) = 0.32
        _ErrorChance ("Error 红块概率", Range(0.0, 0.5)) = 0.10

        _DataStrength ("数字质感强度", Range(0.0, 2.0)) = 1.0
        _DataCellsV ("横向数据格数", Range(1.0, 16.0)) = 4.0
        _DataDensity ("数据格点亮密度", Range(0.0, 1.0)) = 0.38
        _ScanSpeed ("扫描光带速度", Range(0.0, 4.0)) = 0.45
        _GlitchSplit ("色散错位", Range(0.0, 0.2)) = 0.035
        _Aspect ("刀痕长宽比（长度/宽度）", Float) = 17.0

        _EdgeSoft ("截面柔化（越小亮部越接近整条带）", Range(0.02, 0.5)) = 0.04
        _Scan ("数据扫描质感", Range(0.0, 1.0)) = 0.12
        _DebugGlyph ("调试：只显示字形", Range(0.0, 1.0)) = 0.0
        _Seed ("随机种子", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
        }
        Blend One One
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            Name "GroundScarDigital"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _ScarColor;
                float4 _GlitchColor;
                float4 _DataColor;
                float4 _ErrorColor;
                float _Erode;
                float _PeakU;
                float _CellU;
                float _CellV;
                float _Jitter;
                float _Softness;
                float _GlitchAmount;
                float _GlitchShift;
                float _DigitStrength;
                float _CharBase;
                float _ErrorChance;
                float _DataStrength;
                float _DataCellsV;
                float _DataDensity;
                float _ScanSpeed;
                float _GlitchSplit;
                float _Aspect;
                float _EdgeSoft;
                float _Scan;
                float _DebugGlyph;
                float _Seed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0; // 网格 uv：x=沿刀路 0..1，y=横截面 0..1
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float Hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            // 块内 3×3 数字位图：数据格里的随机比特
            float BitGlyph(float2 lp, float seed)
            {
                float2 q = floor(saturate(lp) * 3.0);
                float idx = q.x + q.y * 3.0;
                return step(0.52, frac(seed * 91.73 + idx * 0.6180339));
            }

            // 3×5 点阵数字 0-9（每行 3 bit 打包，行序从上到下）
            uint DigitMask(int d)
            {
                if (d == 0) return 0x7B6Fu; // 111/101/101/101/111
                if (d == 1) return 0x74B2u; // 010/110/010/010/111
                if (d == 2) return 0x79CFu; // 111/001/111/100/111
                if (d == 3) return 0x73CFu; // 111/001/111/001/111
                if (d == 4) return 0x13EDu; // 101/101/111/001/001
                if (d == 5) return 0x73E7u; // 111/100/111/001/111
                if (d == 6) return 0x7BE7u; // 111/100/111/101/111
                if (d == 7) return 0x248Fu; // 111/001/010/010/010
                if (d == 8) return 0x7BEFu; // 111/101/111/101/111
                return 0x73EFu;             // 111/101/111/001/111
            }

            // 返回 1=笔画位、0=空位。lp 为该字符格内的归一化坐标（x 沿刀路、y 横跨刀痕）
            float DigitFont(float2 lp, int d)
            {
                int2 q = min(int2(floor(saturate(lp) * float2(3.0, 5.0))), int2(2, 4));
                uint mask = DigitMask(clamp(d, 0, 9));
                int row = 4 - q.y;
                return (float)((mask >> (row * 3 + q.x)) & 1u);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;

                // ---------- 常驻数字质感：方形数据格（长宽比归一）+ 比特像素 + 断格 ----------
                float2 dataSize = float2(max(8.0, _DataCellsV * max(1.0, _Aspect)), max(2.0, _DataCellsV));
                float2 dc = floor(uv * dataSize);
                float2 dl = frac(uv * dataSize);
                float dh = Hash21(dc * 1.37 + _Seed * 11.0);
                float bit = BitGlyph(dl, dh);
                float bitOn = step(1.0 - _DataDensity, dh);
                float flick = 0.55 + 0.45 * sin(_Time.y * 13.0 + dh * 41.0);
                float dataTex = bitOn * (0.3 + 0.7 * bit) * flick;
                float notch = step(0.955, dh) * step(0.5, bit); // 极少数格直接缺一块 = 数据缺损

                // ---------- 侵蚀块：行错位（砖块）+ 块范围距离（外围先碎 / 内外同步） ----------
                float2 cellSize = float2(max(6.0, _CellU), max(3.0, _CellV));
                float row = floor(uv.y * cellSize.y);
                float rowShift = (Hash11(row * 7.13 + _Seed * 3.1) - 0.5) * 1.6; // 每行横向错位，打破齐整方格
                float2 q = float2(uv.x * cellSize.x + rowShift, uv.y * cellSize.y);
                float2 cell = floor(q);
                float2 lp = frac(q);
                float h = Hash21(cell + _Seed * 37.0);

                // 块在归一化 uv 中的范围（不是中心）——最外侧块到边缘距离真的从 0 开始
                float v0 = cell.y / cellSize.y;
                float v1 = (cell.y + 1.0) / cellSize.y;
                float u0 = saturate((cell.x - rowShift) / cellSize.x);
                float u1 = saturate((cell.x + 1.0 - rowShift) / cellSize.x);

                float dEdge = min(v0, 1.0 - v1);                                             // 两侧边缘
                float dCore = (v0 <= 0.5 && v1 >= 0.5) ? 0.0 : min(abs(v0 - 0.5), abs(v1 - 0.5)); // 中心线
                float dEnds = min(u0, 1.0 - u1);                                             // 刀路两端
                float dPeak = (u0 <= _PeakU && u1 >= _PeakU) ? 0.0 : min(abs(u0 - _PeakU), abs(u1 - _PeakU)); // 2/3 最粗处

                float needEdge = dEdge * 2.0 * 0.8;    // 外围先碎（用户口径：外围框体不能太慢）
                float needCore = dCore * 2.0 + 0.05;   // 中心向外，略晚于外围 → 内外都能看见
                float needLong = min(dEnds * 2.0, dPeak / max(0.0001, max(_PeakU, 1.0 - _PeakU)));
                // 横截面：边缘向内 + 中心向外 同相位；沿刀路稍晚
                float need = min(min(needEdge, needCore), needLong + 0.15);

                float threshold = min(0.98, 0.10 + 0.9 * need + (h - 0.5) * _Jitter);
                float denom = max(0.001, _Softness * (1.0 - threshold));
                float cellCut = saturate((_Erode - threshold) / denom);

                // 块内 2×2 子块不同步死亡 → 缺口边缘不齐，不再是「刚刚好的方格」
                float2 subId = floor(lp * 2.0);
                float subH = Hash21(cell * 1.73 + subId + 9.1);
                float cut = saturate(cellCut * lerp(0.45, 1.25, subH) + smoothstep(0.9, 1.0, cellCut));

                // 前沿带：按「阈值离当前侵蚀进度有多近」判定，而不是按已消灭比例——
                // 这样即使块是硬死（_Softness 很小），数字/红块也会在前沿停留一小段可见时间
                float frontBand = 1.0 - smoothstep(0.02, 0.24, abs(_Erode - threshold));

                // 数字流：横跨整条带的 3×5 点阵数字（真实 0-9 字形，不可读但明确是「字符」）
                // 一个字约 0.75 倍长宽比（1u 宽时 ≈ 53×40px），常驻可见，前沿加强
                float2 charSize = float2(max(2.0, _Aspect * 0.75), 1.0);
                float2 cg = floor(uv * charSize);
                float2 cgp = frac(uv * charSize);
                float cgh = Hash21(cg * 2.71 + _Seed * 7.0);
                int digitId = (int)floor(cgh * 9.999);
                float charGlyph = DigitFont(cgp, digitId);
                float charAmt = lerp(0.9, 1.0, frontBand);
                float hot = frontBand * _GlitchAmount * (charGlyph * 0.9 + 0.25);

                // 低概率 error 红块：前沿窗口内快速闪烁（约两次）再消失
                float errorCell = step(1.0 - _ErrorChance, Hash21(cell * 5.7 + _Seed * 2.3));
                float errBlink = step(0.4, frac(_Time.y * 9.0 + h * 17.0));
                float err = errorCell * frontBand * errBlink;

                // ---------- 截面 ----------
                float shear = (h - 0.5) * _GlitchShift * frontBand;
                float vv = (uv.y - 0.5) + shear;
                float edge = smoothstep(0.0, _EdgeSoft, 0.5 - abs(vv));
                float core = pow(saturate(1.0 - abs(vv) * 2.0), 1.55);

                float alive = 1.0 - cut;
                float body = edge * (0.9 + 0.35 * core) * alive;
                // 常驻数据像素：亮/暗格交替（暗格透出地面）
                body *= lerp(1.0, 0.45 + 0.70 * dataTex, saturate(_DataStrength));
                body *= 1.0 - notch * 0.9 * saturate(_DataStrength);
                // 数字流：笔画位压暗（暗字形）+ 叠青，形成清晰的点阵字符
                // （只压 body 会被加色层填满，所以放到最后对整条 col 做字形压暗）
                float rim = cut * (1.0 - cut) * 3.4 * alive;
                float spine = smoothstep(0.07, 0.0, abs(vv)) * alive;

                // ---------- 沿刀路移动的数据扫描带 ----------
                float sweepPos = frac(uv.x * 2.0 - _Time.y * _ScanSpeed);
                float sweep = pow(saturate(1.0 - abs(sweepPos - 0.5) * 6.0), 4.0);

                // ---------- 色散错位 ----------
                float split = _GlitchSplit * (0.35 + frontBand);
                float vvP = (uv.y + split - 0.5) + shear;
                float vvM = (uv.y - split - 0.5) + shear;
                float edgeP = smoothstep(0.0, _EdgeSoft, 0.5 - abs(vvP));
                float edgeM = smoothstep(0.0, _EdgeSoft, 0.5 - abs(vvM));
                float fringe = edgeP - edgeM;

                float3 col = _ScarColor.rgb * body;
                col += _ScarColor.rgb * spine * 1.5;
                col += _DataColor.rgb * (dataTex * 1.2 + sweep * 0.5) * saturate(_DataStrength) * edge * alive;
                col += _GlitchColor.rgb * hot * body;
                col += _GlitchColor.rgb * rim * _GlitchAmount * 0.5;
                col += float3(1.0, 0.12, 0.2) * saturate(fringe) * 0.55;
                col += _DataColor.rgb * saturate(-fringe) * 0.55;
                col += _ScarColor.rgb * step(0.55, frac((cell.y / cellSize.y) * 13.0 - _Time.y * 1.1)) * _Scan * body;

                // 数字流：整条带压暗成「数据底」，笔画位用亮青点亮 → 字符不会被 Bloom 愈合掉
                col *= _CharBase;
                col += _DataColor.rgb * charGlyph * charAmt * _DigitStrength * edge * alive * (2.2 + frontBand * 2.2);

                // Error 块：压掉白/青、换成红色（加色叠白只会变粉，必须先把本体压暗）
                col = col * (1.0 - err * 0.85) + _ErrorColor.rgb * err * edge * alive * 1.6;

                // 调试：只看 3×5 字形是否正确映射
                if (_DebugGlyph > 0.5) return float4(charGlyph, charGlyph, charGlyph, 1.0);

                return float4(col, 1.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
