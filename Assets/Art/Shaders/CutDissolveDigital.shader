// CutDissolveDigital「斩切面 · 数字溶解」（2026-11-29 用户新增）
// 与地面刀痕 GroundScarDigital 同款数字语汇：方形数据格 + 3×5 点阵数字 + 扫描带 + error 红块。
// 溶解从切面（物空间到切割平面的距离 = 0）向整块推进：块的阈值 = 归一化距离 + 随机抖动，
// 所以切面先碎、本体后碎，最后整块消失。
// - 底色继承目标本色：表面沿用原着色模式（Lit 走主光 + 环境 SH，Unlit 走平涂），
//   断面（_IsCutFace=1）走无光照内芯，保持本色可读；自发光/贴图由 C# 从源材质继承。
// - 溶解色 = 刀光色（_SlashColor，HDR）：侵蚀前沿带和块边缘用刀光色发光。
// - 数字沿世界向上飘出：字形按世界 up 漂移；已被溶解的像素若是字形位则保留（keep），
//   形成「数字脱离本体、继续上飘」的残片。笔画明暗按底色亮度自适应（白物用暗笔画、
//   红敌用亮笔画），保证继承的本色与字形都能读出来。
// - 数字投影用「主轴三向投影」：切面基只对切面有效，本体侧面上会退化成一条（实测坑）。
// 参数必须声明进 UnityPerMaterial cbuffer（SRP Batcher；裸声明走 $Globals 在 Tuanjie 不填充——实测坑）。
Shader "Sword/CutDissolveDigital"
{
    Properties
    {
        [MainTexture] _BaseMap ("基础贴图（继承目标）", 2D) = "white" {}
        [MainColor] _BaseColor ("基础色（继承目标本色）", Color) = (0.92, 0.92, 0.93, 1)
        _EmissionColor ("自发光（继承目标，未启用则为黑）", Color) = (0, 0, 0, 1)

        _SlashColor ("刀光色 HDR（溶解边缘）", Color) = (2.2, 2.1, 2.05, 1)
        _DataColor ("数字数据色 HDR", Color) = (0.35, 1.5, 1.8, 1)
        _ErrorColor ("Error 红块 HDR", Color) = (3.2, 0.12, 0.08, 1)

        _Erode ("溶解进度 0→1", Range(0.0, 1.0)) = 0.0
        _CutPlaneNormal ("切面法线（物体空间）", Vector) = (1, 0, 0, 0)
        _CutPlaneSpan ("沿法线的半体跨度", Float) = 0.5
        _VoxScale ("数字网格参考尺度（物体大径）", Float) = 1.0
        _IsCutFace ("是否切面（0=表面 1=断面）", Range(0.0, 1.0)) = 0.0
        _LightingMode ("着色模式（0=Lit 1=Unlit）", Range(0.0, 1.0)) = 0.0

        _Cells ("侵蚀块密度（跨体直径的块数）", Range(2.0, 40.0)) = 10.0
        _Jitter ("块阈值抖动", Range(0.0, 0.5)) = 0.30
        _Softness ("侵蚀软度", Range(0.01, 0.6)) = 0.12
        _GlowStrength ("刀光边缘强度", Range(0.0, 3.0)) = 1.10
        _GlyphStrength ("数字强度", Range(0.0, 2.0)) = 1.0
        _GlyphDrift ("数字上飘速度", Range(0.0, 2.0)) = 0.35
        _DataStrength ("数字质感强度", Range(0.0, 2.0)) = 1.0
        _DataCells ("数据格密度", Range(1.0, 16.0)) = 5.0
        _DataDensity ("数据格点亮密度", Range(0.0, 1.0)) = 0.40
        _ScanSpeed ("扫描光带速度", Range(0.0, 4.0)) = 0.50
        _GlitchSplit ("色散错位", Range(0.0, 0.2)) = 0.03
        _ErrorChance ("Error 红块概率", Range(0.0, 0.5)) = 0.08
        _Seed ("随机种子", Float) = 0.0
        _DebugGlyph ("调试：只显示点阵字形", Range(0.0, 1.0)) = 0.0

        _OutlineOn ("启用描边（0/1）", Range(0.0, 1.0)) = 1.0
        _OutlineWidth ("描边宽度（物体空间米）", Float) = 0.015
        _OutlineCenter ("描边扩张中心（物体空间）", Vector) = (0, 0, 0, 0)
        _OutlineColor ("描边色", Color) = (0.86, 0.87, 0.90, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }
        // 双面：切面要双面可见；本体被溶解出缺口后，内壁也在，避免读成空心壳
        Cull Off
        ZWrite On

        Pass
        {
            Name "CutDissolveForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _SlashColor;
                float4 _DataColor;
                float4 _ErrorColor;
                float4 _CutPlaneNormal;
                float _Erode;
                float _CutPlaneSpan;
                float _VoxScale;
                float _IsCutFace;
                float _LightingMode;
                float _Cells;
                float _Jitter;
                float _Softness;
                float _GlowStrength;
                float _GlyphStrength;
                float _GlyphDrift;
                float _DataStrength;
                float _DataCells;
                float _DataDensity;
                float _ScanSpeed;
                float _GlitchSplit;
                float _ErrorChance;
                float _Seed;
                float _DebugGlyph;
                float _OutlineOn;
                float _OutlineWidth;
                float4 _OutlineCenter;
                float4 _OutlineColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                float3 normalOS   : TEXCOORD3;
                float2 uv         : TEXCOORD4;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionOS = IN.positionOS.xyz;
                OUT.normalOS = IN.normalOS;
                OUT.uv = IN.uv;
                return OUT;
            }

            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float Hash31(float3 p)
            {
                float4 p4 = frac(float4(p.xyzx) * float4(0.1031, 0.1030, 0.0973, 0.1099));
                float h = dot(p4.xyz, p4.yzx + 33.33) + p4.w;
                return frac(h * 0.1031);
            }

            // 侵蚀可见度（0=已被溶解，1=完好）：主通道与阴影通道共用，保证影子跟着本体一起碎
            float DissolveAlive(float3 pOS, out float threshold)
            {
                float span = max(0.0001f, _CutPlaneSpan);
                float voxScale = max(0.0001f, _VoxScale);
                float3 vox = pOS / voxScale;
                float3 n = normalize(_CutPlaneNormal.xyz);
                float tDist = saturate(abs(dot(pOS, n)) / span);
                float3 cellId = floor(vox * (_Cells * 0.5));
                float h = Hash31(cellId + _Seed * 17.0);
                float erode = saturate(_Erode * 1.12);
                threshold = saturate(0.10 + 0.82 * tDist + (h - 0.5) * _Jitter);
                float denom = max(0.001, _Softness * (1.0 - threshold * 0.6));
                return 1.0 - saturate((erode - threshold) / denom);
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
                if (d == 0) return 0x7B6Fu;
                if (d == 1) return 0x74B2u;
                if (d == 2) return 0x79CFu;
                if (d == 3) return 0x73CFu;
                if (d == 4) return 0x13EDu;
                if (d == 5) return 0x73E7u;
                if (d == 6) return 0x7BE7u;
                if (d == 7) return 0x248Fu;
                if (d == 8) return 0x7BEFu;
                return 0x73EFu;
            }

            float DigitFont(float2 lp, int d)
            {
                int2 q = min(int2(floor(saturate(lp) * float2(3.0, 5.0))), int2(2, 4));
                uint mask = DigitMask(clamp(d, 0, 9));
                int row = 4 - q.y;
                return (float)((mask >> (row * 3 + q.x)) & 1u);
            }

            float4 Frag(Varyings i, float facing : VFACE) : SV_Target
            {
                float3 pOS = i.positionOS;
                float span = max(0.0001f, _CutPlaneSpan);
                // 数字网格按「物体尺度」归一（_VoxScale），不按切面厚度——
                // 否则切薄的方向会把网格挤得极密（2026-11-30 用户反馈「有些角度特别密」）
                float voxScale = max(0.0001f, _VoxScale);
                float3 vox = pOS / voxScale;

                // ---------- 溶解：z = 到切割平面的归一化距离（0 = 切面） ----------
                float threshold;
                float alive = DissolveAlive(pOS, threshold);
                float cut = 1.0 - alive;
                float erode = saturate(_Erode * 1.12);
                float3 cellId = floor(vox * (_Cells * 0.5));
                float h = Hash31(cellId + _Seed * 17.0);

                // 前沿带：按「阈值离当前溶解进度有多近」判定（硬块也有可见的发光前沿）
                float frontBand = 1.0 - smoothstep(0.02, 0.26, abs(erode - threshold));
                float front = frontBand
                    * smoothstep(0.0, 0.06, _Erode)
                    * (1.0 - smoothstep(0.86, 1.0, _Erode));

                // ---------- 数字投影：主轴三向投影（切面基只对切面有效） ----------
                float3 an = abs(normalize(i.normalOS));
                float2 proj = (an.x >= an.y && an.x >= an.z) ? vox.zy
                            : (an.y >= an.z) ? vox.xz : vox.xy;
                float2 faceUv = proj * 0.5 + 0.5;

                // ---------- 常驻数字质感：方形数据格 + 比特像素 + 断格 ----------
                // 2026-11-30 用户口径「基于原生色底」：完好的本体上不出数字（否则暗色物体会被强调色染成青色），
                // 只有断面常驻、以及溶解前沿经过时才有数字质感。
                float digitalMask = lerp(front, 1.0, _IsCutFace);
                float dataAmt = lerp(0.0, 0.55, _IsCutFace) * _DataStrength * digitalMask;
                float2 dataSize = float2(max(3.0, _DataCells * 2.0), max(2.0, _DataCells));
                float2 dc = floor(faceUv * dataSize);
                float2 dl = frac(faceUv * dataSize);
                float dh = Hash21(dc * 1.37 + _Seed * 11.0);
                float bit = BitGlyph(dl, dh);
                float bitOn = step(1.0 - _DataDensity, dh);
                float flick = 0.60 + 0.40 * sin(_Time.y * 11.0 + dh * 37.0);
                float dataTex = bitOn * (0.35 + 0.65 * bit) * flick;
                float notch = step(0.955, dh) * step(0.5, bit);   // 极少数格直接缺一块

                // ---------- 数字流：3×5 点阵数字，沿世界向上飘 ----------
                // ty ≈ 世界 up（切面含竖直方向），本体上用 vox.y 作纵向
                float2 charSize = float2(max(2.0, _DataCells * 1.15), max(2.0, _DataCells * 0.95));
                float2 cuv = faceUv * charSize;
                cuv.y += _Time.y * _GlyphDrift * charSize.y * lerp(0.40, 1.0, front);
                float2 cg = floor(cuv);
                float2 cp = frac(cuv);
                float cgh = Hash21(cg * 2.71 + _Seed * 7.0);
                int digitId = (int)floor(cgh * 9.999);
                float glyph = DigitFont(cp, digitId);
                float glyphAmt = _GlyphStrength
                    * lerp(lerp(0.0, 0.38, _IsCutFace), 1.90, front);

                // 数字残片只在「溶解前沿正在经过」时悬浮一小段；侵蚀完的区域保持干净（否则满屏碎屑噪点）
                float keepAmt = saturate(glyphAmt) * front
                    * (1.0 - smoothstep(0.85, 1.0, _Erode));
                float keep = glyph * keepAmt;
                clip(alive + keep - 0.004);

                // ---------- 沿切面移动的扫描光带 ----------
                float sweepPos = frac(faceUv.y * 1.5 - _Time.y * _ScanSpeed);
                float sweep = pow(saturate(1.0 - abs(sweepPos - 0.5) * 5.0), 4.0);

                // ---------- 低概率 error 红块：前沿窗口内快速闪烁 ----------
                float errorCell = step(1.0 - _ErrorChance, Hash21(cellId.xy * 5.7 + _Seed * 2.3));
                float errBlink = step(0.45, frac(_Time.y * 8.0 + h * 17.0));
                float err = errorCell * front * errBlink;

                // ---------- 底色：继承本色（Lit / Unlit / 断面内芯） ----------
                float3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                float3 nWS = normalize(i.normalWS) * (facing > 0.0 ? 1.0 : -1.0);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                float ndl = saturate(dot(nWS, mainLight.direction));
                float3 litBase = albedo * (SampleSH(nWS) + mainLight.color * ndl * mainLight.shadowAttenuation)
                    + _EmissionColor.rgb;
                float3 flatBase = albedo + _EmissionColor.rgb;
                float3 baseCol = lerp(litBase, flatBase, saturate(_LightingMode));
                // 断面：无光照内芯，直接用继承来的本色（亮度可由 VFXConfig.cutFaceTint 微调）
                baseCol = lerp(baseCol, albedo + _EmissionColor.rgb * 0.55, _IsCutFace);

                // ---------- 笔画明暗按底色亮度自适应：白物暗笔画、红敌亮笔画 ----------
                float lum = dot(albedo.rgb, float3(0.299, 0.587, 0.114));
                float lightBase = smoothstep(0.30, 0.62, lum);
                float3 glyphDark = albedo.rgb * 0.16 + float3(0.008, 0.008, 0.012);
                float3 glyphLight = _DataColor.rgb * (0.60 + front * 1.0);
                float3 glyphCol = lerp(glyphLight * 0.95, glyphDark, lightBase);

                // ---------- 合成 ----------
                float3 col = baseCol * alive;

                // 数据格：只做轻微明暗起伏（不改变本色）
                col *= lerp(1.0, 0.90 + 0.10 * dataTex, saturate(dataAmt * 0.8));
                col *= 1.0 - notch * 0.25 * saturate(dataAmt);
                col += _DataColor.rgb * dataTex * 0.10 * dataAmt * alive;
                col += _DataColor.rgb * sweep * 0.10 * alive * _DataStrength * lerp(0.25, 0.55, _IsCutFace) * digitalMask;

                // 色散错位：极细的冷暖边（数据损坏感，不做大面积彩色）
                float split = _GlitchSplit * (0.35 + front);
                float edgeP = smoothstep(0.0, 0.10, 0.5 - abs((faceUv.y + split) - 0.5));
                float edgeM = smoothstep(0.0, 0.10, 0.5 - abs((faceUv.y - split) - 0.5));
                float fringe = edgeP - edgeM;
                col += float3(1.0, 0.14, 0.20) * saturate(fringe) * 0.10 * _DataStrength * alive * digitalMask;
                col += _DataColor.rgb * saturate(-fringe) * 0.10 * _DataStrength * alive * digitalMask;

                // 刀光色溶解前沿：先把本体压暗（白物上才有对比），再叠刀光色发光
                float rim = cut * (1.0 - cut) * 4.0;
                float burn = saturate(rim * 0.45 + front * 0.60) * alive;
                col *= 1.0 - burn;
                col += _SlashColor.rgb * (rim * 1.15 + front * 0.60) * _GlowStrength * lerp(0.65, 1.0, _IsCutFace);

                // 数字：本体上直接替换成笔画色（不做加色，避免白色本体把亮笔画吃掉）
                float glyphOn = saturate(glyph * glyphAmt);
                col = lerp(col, glyphCol, glyphOn * 0.75 * alive);

                // 悬浮残片：本体已被溶解，只剩笔画（亮底→暗字、暗底→亮字，背景上都能读）
                float3 floatCol = lerp(_DataColor.rgb * (0.75 + front * 0.85), glyphDark, lightBase);
                col += floatCol * keep;

                // Error 块：压掉白/青换成红（加色叠白只会变粉，先压本体）
                col = col * (1.0 - err * 0.80) + _ErrorColor.rgb * err * 1.10 * alive;

                // 调试：只显示 3×5 点阵字形（核对字形映射/密度）
                if (_DebugGlyph > 0.5) return float4(glyph, glyph, glyph, 1.0);

                return float4(col, 1.0);
            }
            ENDHLSL
        }

        // 壳描边（2026-11-30 用户反馈「切碎的描边消失」）：
        // 本项目的全屏描边只对进入 _CameraDepthTexture 的物体生效，自绘 shader（本 shader / CuttablePanel 等）
        // 拿不到描边；这里在 shader 内做一层反向壳：沿「物体中心方向」外扩、Cull Front 只留轮廓，
        // 颜色沿用全屏描边同一规则（亮物体深线 / 暗物体浅线），并随溶解一起裁掉。
        Pass
        {
            Name "CutOutline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex OutlineVert
            #pragma fragment OutlineFrag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _SlashColor;
                float4 _DataColor;
                float4 _ErrorColor;
                float4 _CutPlaneNormal;
                float _Erode;
                float _CutPlaneSpan;
                float _VoxScale;
                float _IsCutFace;
                float _LightingMode;
                float _Cells;
                float _Jitter;
                float _Softness;
                float _GlowStrength;
                float _GlyphStrength;
                float _GlyphDrift;
                float _DataStrength;
                float _DataCells;
                float _DataDensity;
                float _ScanSpeed;
                float _GlitchSplit;
                float _ErrorChance;
                float _Seed;
                float _DebugGlyph;
                float _OutlineOn;
                float _OutlineWidth;
                float4 _OutlineCenter;
                float4 _OutlineColor;
            CBUFFER_END

            float Hash31(float3 p)
            {
                float4 p4 = frac(float4(p.xyzx) * float4(0.1031, 0.1030, 0.0973, 0.1099));
                float h = dot(p4.xyz, p4.yzx + 33.33) + p4.w;
                return frac(h * 0.1031);
            }

            // 公式与主通道 DissolveAlive 同步（三处：主通道/阴影/深度/描边）
            float DissolveAliveOutline(float3 pOS)
            {
                float span = max(0.0001f, _CutPlaneSpan);
                float voxScale = max(0.0001f, _VoxScale);
                float3 vox = pOS / voxScale;
                float3 n = normalize(_CutPlaneNormal.xyz);
                float tDist = saturate(abs(dot(pOS, n)) / span);
                float3 cellId = floor(vox * (_Cells * 0.5));
                float h = Hash31(cellId + _Seed * 17.0);
                float erode = saturate(_Erode * 1.12);
                float threshold = saturate(0.10 + 0.82 * tDist + (h - 0.5) * _Jitter);
                float denom = max(0.001, _Softness * (1.0 - threshold * 0.6));
                return 1.0 - saturate((erode - threshold) / denom);
            }

            struct OutlineAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct OutlineVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
            };

            OutlineVaryings OutlineVert(OutlineAttributes IN)
            {
                OutlineVaryings OUT;
                float3 v = IN.positionOS.xyz;
                float3 dir = v - _OutlineCenter.xyz;
                if (dot(dir, dir) < 1e-6f) dir = IN.normalOS;
                float3 p = v + normalize(dir) * _OutlineWidth;
                OUT.positionCS = TransformObjectToHClip(p);
                OUT.positionOS = v;
                return OUT;
            }

            float4 OutlineFrag(OutlineVaryings i) : SV_Target
            {
                clip(_OutlineOn - 0.5);
                clip(DissolveAliveOutline(i.positionOS) - 0.004);
                return _OutlineColor;
            }
            ENDHLSL
        }

        // 深度预通道（2026-11-30 用户反馈「切碎的描边消失」）：
        // MSAA + 需要 _CameraDepthTexture 时 URP 用深度 prepass 生成深度纹理，
        // 没有 DepthOnly pass 的自绘 shader 不会进入 _CameraDepthTexture → 全屏描边/深度特效看不到切块。
        // 侵蚀裁剪与主通道保持同一套阈值，保证缺口也一起进深度。
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _SlashColor;
                float4 _DataColor;
                float4 _ErrorColor;
                float4 _CutPlaneNormal;
                float _Erode;
                float _CutPlaneSpan;
                float _VoxScale;
                float _IsCutFace;
                float _LightingMode;
                float _Cells;
                float _Jitter;
                float _Softness;
                float _GlowStrength;
                float _GlyphStrength;
                float _GlyphDrift;
                float _DataStrength;
                float _DataCells;
                float _DataDensity;
                float _ScanSpeed;
                float _GlitchSplit;
                float _ErrorChance;
                float _Seed;
                float _DebugGlyph;
                float _OutlineOn;
                float _OutlineWidth;
                float4 _OutlineCenter;
                float4 _OutlineColor;
            CBUFFER_END

            float Hash31(float3 p)
            {
                float4 p4 = frac(float4(p.xyzx) * float4(0.1031, 0.1030, 0.0973, 0.1099));
                float h = dot(p4.xyz, p4.yzx + 33.33) + p4.w;
                return frac(h * 0.1031);
            }

            // ⚠ 公式必须与主通道 DissolveAlive 保持同步（三处：主通道/阴影/深度）
            float DissolveAliveDepth(float3 pOS)
            {
                float span = max(0.0001f, _CutPlaneSpan);
                float voxScale = max(0.0001f, _VoxScale);
                float3 vox = pOS / voxScale;
                float3 n = normalize(_CutPlaneNormal.xyz);
                float tDist = saturate(abs(dot(pOS, n)) / span);
                float3 cellId = floor(vox * (_Cells * 0.5));
                float h = Hash31(cellId + _Seed * 17.0);
                float erode = saturate(_Erode * 1.12);
                float threshold = saturate(0.10 + 0.82 * tDist + (h - 0.5) * _Jitter);
                float denom = max(0.001, _Softness * (1.0 - threshold * 0.6));
                return 1.0 - saturate((erode - threshold) / denom);
            }

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
            };

            DepthVaryings DepthVert(DepthAttributes IN)
            {
                DepthVaryings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.positionOS = IN.positionOS.xyz;
                return OUT;
            }

            float4 DepthFrag(DepthVaryings i) : SV_Target
            {
                clip(DissolveAliveDepth(i.positionOS) - 0.004);
                return 0;
            }
            ENDHLSL
        }

        // 影子跟随本体一起被溶解：与主通道共用同一套侵蚀阈值（公式保持同步）
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma target 3.0
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _SlashColor;
                float4 _DataColor;
                float4 _ErrorColor;
                float4 _CutPlaneNormal;
                float _Erode;
                float _CutPlaneSpan;
                float _VoxScale;
                float _IsCutFace;
                float _LightingMode;
                float _Cells;
                float _Jitter;
                float _Softness;
                float _GlowStrength;
                float _GlyphStrength;
                float _GlyphDrift;
                float _DataStrength;
                float _DataCells;
                float _DataDensity;
                float _ScanSpeed;
                float _GlitchSplit;
                float _ErrorChance;
                float _Seed;
                float _DebugGlyph;
                float _OutlineOn;
                float _OutlineWidth;
                float4 _OutlineCenter;
                float4 _OutlineColor;
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;

            float Hash31(float3 p)
            {
                float4 p4 = frac(float4(p.xyzx) * float4(0.1031, 0.1030, 0.0973, 0.1099));
                float h = dot(p4.xyz, p4.yzx + 33.33) + p4.w;
                return frac(h * 0.1031);
            }

            float DissolveAliveShadow(float3 pOS)
            {
                float span = max(0.0001f, _CutPlaneSpan);
                float voxScale = max(0.0001f, _VoxScale);
                float3 vox = pOS / voxScale;
                float3 n = normalize(_CutPlaneNormal.xyz);
                float tDist = saturate(abs(dot(pOS, n)) / span);
                float3 cellId = floor(vox * (_Cells * 0.5));
                float h = Hash31(cellId + _Seed * 17.0);
                float erode = saturate(_Erode * 1.12);
                float threshold = saturate(0.10 + 0.82 * tDist + (h - 0.5) * _Jitter);
                float denom = max(0.001, _Softness * (1.0 - threshold * 0.6));
                return 1.0 - saturate((erode - threshold) / denom);
            }

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
            };

            ShadowVaryings ShadowVert(ShadowAttributes IN)
            {
                ShadowVaryings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                OUT.positionCS = positionCS;
                OUT.positionOS = IN.positionOS.xyz;
                return OUT;
            }

            float4 ShadowFrag(ShadowVaryings i) : SV_Target
            {
                clip(DissolveAliveShadow(i.positionOS) - 0.004);
                return 0;
            }
            ENDHLSL
        }
    }

    Fallback Off
}
