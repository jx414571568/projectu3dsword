// WireCube（2026-12-12 v3）：数据方块 + 4 级显示 LOD + 电子流闪烁（受时停）。
// 单块 = 透明面 + 12 条发光棱线。整片地板由大量小方块组成，按「数据分级」决定显隐密度：
//   · 稀疏：距玩家 < _DataSparseRadius 越近越密（远→无）
//   · 标准：注意力引导区，距 _DataAttnPos(神龛) 越近越密（远→无）
//   · 稀疏与标准取 max；无 = 两者都为 0 → 隐藏
//   · 导航(_LodMode=1)：与稀疏/标准无关，按 _NavAlpha 渐显渐隐
//   · 闪烁用 _DataTime（由 DataFieldController 传游戏时间）→ 时停时冻结
// 每块 _Rnd ∈[0,1]（MPB）作为密度阈值：可见 = smoothstep(_Rnd-0.1,_Rnd+0.1, d)。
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

        _Rnd ("每块随机数(密度阈值)", Range(0.0, 1.0)) = 0.5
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
                float _Rnd;
                float _LodMode;
            CBUFFER_END

            // 全局参数（DataFieldController 每帧 SetGlobal*），不能放进 UnityPerMaterial
            float4 _DataPlayerPos;
            float  _DataSparseRadius;
            float4 _DataAttnPos;
            float  _DataAttnRadius;
            float  _DataAttnStrength;
            float  _DataLodOn;
            float  _DataTime;
            float  _NavAlpha;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 positionOS : TEXCOORD1;
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.positionOS = IN.positionOS.xyz;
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

                // 电子流闪烁（受 _DataTime 驱动 → 时停冻结）
                float phase = dot(i.positionWS.xz, float2(_FlowScale, _FlowScale * 1.37));
                float flick = 0.5 + 0.5 * sin(_DataTime * _FlowSpeed + phase);
                float glow = _EdgeIntensity * (1.0 + _FlowAmp * (flick - 0.5));

                float3 col = _EdgeCol.rgb * (glow * fade) + _FaceCol.rgb * (_FaceAlpha * fade);
                float alpha = saturate(edge * fade + _FaceAlpha * fade);

                // --- 数据分级显隐 ---
                float lodV = 1.0;
                if (_LodMode < 0.5)      // 数据块：稀疏 ∪ 标准 取 max
                {
                    float dp = distance(i.positionWS, _DataPlayerPos.xyz);
                    float dSparse = 1.0 - saturate(dp / max(_DataSparseRadius, 1e-3));
                    float da = distance(i.positionWS, _DataAttnPos.xyz);
                    float dStd = (1.0 - saturate(da / max(_DataAttnRadius, 1e-3))) * _DataAttnStrength;
                    float d = max(dSparse, dStd);
                    float v = smoothstep(_Rnd - 0.10, _Rnd + 0.10, d);
                    lodV = lerp(1.0, v, saturate(_DataLodOn));
                }
                else if (_LodMode < 1.5) // 导航条：独立渐隐，不受稀疏/标准影响
                {
                    lodV = saturate(_NavAlpha);
                }
                // 否则 _LodMode>=2：原样（不参与分级）

                alpha *= lodV;
                return float4(col, alpha);
            }
            ENDHLSL
        }
    }
}
