// WireCube（2026-12-12 v7）：数据方块 + 4 级 LOD + 生死循环 + 震荡 + 电子流闪烁（全部受时停缩放）。
//   · 选中=近乎二值（完整显示，不做半透明边界）；d 由稀疏/标准/导航取 max 决定
//   · 生死循环：每块按自身周期淡入/停留/淡出；周期 ~2.5~4s、淡变 ~0.35s → 约每秒 30% 衰亡+新生（淡隐淡出）
//   · 震荡：每块以自身 5% 大小做位移，周期 0.5~2s（object space 偏移，随缩放=按自身大小）
//   · 全部用 _DataTime（游戏时间）→ 时停冻结、慢放变慢
//   · 每块 _Rnd（MPB，由 DataFieldController 每次加载重刷）同时派生出各块的相位/周期
Shader "Sword/WireCube"
{
    Properties
    {
        _EdgeCol ("棱线色", Color) = (0.40, 0.80, 1.04, 1)
        _EdgeIntensity ("棱线强度", Range(0.0, 4.0)) = 0.62
        _EdgeWidthPx ("棱线宽度（屏幕像素）", Range(0.5, 6.0)) = 1.6
        _FaceCol ("面片填充色", Color) = (0.02, 0.03, 0.045, 1)
        _FaceAlpha ("面片残余透明度（0=全透）", Range(0.0, 1.0)) = 0.0
        _FadeStart ("距离淡出起点（米）", Float) = 14.0
        _FadeEnd ("距离淡出终点（米）", Float) = 46.0
        _MinAlpha ("最远棱线保留比例", Range(0.0, 1.0)) = 0.25

        _FlowAmp ("电子流闪烁幅度", Range(0.0, 1.0)) = 0.55
        _FlowScale ("闪烁空间频率", Range(0.5, 20.0)) = 2.4
        _FlowSpeed ("闪烁速度", Float) = 3.0

        _ChurnFade ("生死淡变时长（秒）", Range(0.05, 1.0)) = 0.35
        _ChurnMinPeriod ("生死周期下限（秒）", Float) = 2.5
        _ChurnMaxPeriod ("生死周期上限（秒）", Float) = 4.0
        _ShakeAmp ("震荡幅度（占自身比例）", Range(0.0, 0.15)) = 0.05
        _ShakeMinPeriod ("震荡周期下限（秒）", Float) = 0.5
        _ShakeMaxPeriod ("震荡周期上限（秒）", Float) = 2.0

        _Rnd ("每块随机数", Range(0.0, 1.0)) = 0.5
        _LodMode ("LOD模式(0=数据,1=导航,2=原样)", Float) = 0.0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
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
                float _FlowAmp;
                float _FlowScale;
                float _FlowSpeed;
                float _ChurnFade;
                float _ChurnMinPeriod;
                float _ChurnMaxPeriod;
                float _ShakeAmp;
                float _ShakeMinPeriod;
                float _ShakeMaxPeriod;
                float _Rnd;
                float _LodMode;
            CBUFFER_END

            // 全局（DataFieldController）
            float4 _DataPlayerPos;
            float  _DataSparseRadius;
            float  _DataSparseStrength;
            float4 _DataAttnPos;
            float  _DataAttnRadius;
            float  _DataAttnStrength;
            float4 _DataNavFrom;
            float4 _DataNavTo;
            float  _DataNavRadius;
            float  _DataNavStrength;
            float  _DataLodOn;
            float  _DataTime;
            float  _NavAlpha;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 positionOS : TEXCOORD1; };

            Varyings Vert(Attributes IN)
            {
                float3 os = IN.positionOS.xyz;
                // 震荡：按自身大小 5% 做周期位移（object space 偏移，随 transform 缩放 → 5% of size）
                float rC = frac(_Rnd * 37.719);
                float rD = frac(_Rnd * 5.123);
                float shakePeriod = lerp(_ShakeMinPeriod, _ShakeMaxPeriod, rC);
                float w = 6.2831853 / max(shakePeriod, 0.01);
                float ph = rD * 6.2831853;
                float3 shakeOff = float3(
                    0.62 * sin(_DataTime * w + ph),
                    sin(_DataTime * w + ph + 1.3),
                    0.62 * cos(_DataTime * w + ph * 1.7));
                float3 movedOS = os + shakeOff * _ShakeAmp;

                VertexPositionInputs p = GetVertexPositionInputs(movedOS);
                Varyings OUT;
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.positionOS = os; // 棱线判定用原始对象坐标（不含震荡）
                return OUT;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float3 p = i.positionOS;
                float3 dist = abs(abs(p) - 0.5);
                float3 pxWidth = fwidth(p) * _EdgeWidthPx;
                float3 near = 1.0 - smoothstep(0.0, max(pxWidth, 1e-5), dist);
                float edge = saturate(near.x * near.y + near.y * near.z + near.x * near.z);

                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = 1.0 - saturate((camDist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                fade = lerp(_MinAlpha, 1.0, fade);

                float phase = dot(i.positionWS.xz, float2(_FlowScale, _FlowScale * 1.37));
                float flick = 0.5 + 0.5 * sin(_DataTime * _FlowSpeed + phase);
                float glow = _EdgeIntensity * (1.0 + _FlowAmp * (flick - 0.5));

                // 生死循环（每秒约 30% 衰亡/新生；淡隐淡出）
                float rA = frac(_Rnd * 12.9898);
                float rB = frac(_Rnd * 78.233);
                float churnPeriod = lerp(_ChurnMinPeriod, _ChurnMaxPeriod, rA);
                float u = frac(_DataTime / max(churnPeriod, 0.01) + rB);
                float fadeFrac = saturate(_ChurnFade / max(churnPeriod, 0.01));
                float lifeAlpha = 1.0;
                if (u < fadeFrac) lifeAlpha = u / max(fadeFrac, 1e-4);
                else if (u > 1.0 - fadeFrac) lifeAlpha = (1.0 - u) / max(fadeFrac, 1e-4);
                lifeAlpha = saturate(lifeAlpha);

                float3 col = _EdgeCol.rgb * (glow * fade) + _FaceCol.rgb * (_FaceAlpha * fade);
                float alpha = saturate(edge * fade + _FaceAlpha * fade);

                // 数据分级（选中=近乎二值完整显示）
                float lodV = 1.0;
                if (_LodMode < 0.5)
                {
                    float dp = distance(i.positionWS, _DataPlayerPos.xyz);
                    float dSparse = (1.0 - saturate(dp / max(_DataSparseRadius, 1e-3))) * _DataSparseStrength;
                    float da = distance(i.positionWS, _DataAttnPos.xyz);
                    float dStd = (1.0 - saturate(da / max(_DataAttnRadius, 1e-3))) * _DataAttnStrength;
                    float2 P = i.positionWS.xz;
                    float2 A = _DataNavFrom.xz;
                    float2 B = _DataNavTo.xz;
                    float2 AB = B - A;
                    float t = saturate(dot(P - A, AB) / max(dot(AB, AB), 1e-4));
                    float dPath = length(P - (A + AB * t));
                    float dNav = (1.0 - saturate(dPath / max(_DataNavRadius, 1e-3))) * saturate(_NavAlpha) * _DataNavStrength;
                    float d = max(max(dSparse, dStd), dNav);
                    float v = smoothstep(_Rnd - 0.03, _Rnd + 0.03, d); // 近乎二值
                    lodV = lerp(1.0, v, saturate(_DataLodOn));
                }
                else if (_LodMode < 1.5)
                {
                    lodV = saturate(_NavAlpha);
                }

                float m = lodV * lifeAlpha;
                return float4(col * m, alpha * m);
            }
            ENDHLSL
        }
    }
}
