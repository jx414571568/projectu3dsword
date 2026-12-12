// WireCube（2026-12-12 v4）：数据方块 + 4 级 LOD（+导航按到路径距离的密度）+ 电子流闪烁（受时停）。
//   · 稀疏：玩家 _DataSparseRadius(10m) 内，越近越多，但**整体是稀疏量级**（× _DataSparseStrength≈0.35）
//   · 标准：神龛附近**密集**（× _DataAttnStrength≈1.0），越近越密
//   · 导航：**按到[玩家→神龛]路径的距离**决定密度——离路径越近越密，越远越稀；_NavAlpha 控制整体显隐
//   · 稀疏/标准/导航取 max；都为 0 = 无
//   · 每块 _Rnd 作为密度阈值：可见 = smoothstep(_Rnd-0.1,_Rnd+0.1, d)
//   · 闪烁用 _DataTime（游戏时间，时停冻结）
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

            // 全局参数（DataFieldController）
            float4 _DataPlayerPos;
            float  _DataSparseRadius;
            float  _DataSparseStrength;
            float4 _DataAttnPos;
            float  _DataAttnRadius;
            float  _DataAttnStrength;
            float4 _DataNavFrom;
            float4 _DataNavTo;
            float  _DataNavRadius;
            float  _DataLodOn;
            float  _DataTime;
            float  _NavAlpha;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 positionOS : TEXCOORD1; };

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

                float phase = dot(i.positionWS.xz, float2(_FlowScale, _FlowScale * 1.37));
                float flick = 0.5 + 0.5 * sin(_DataTime * _FlowSpeed + phase);
                float glow = _EdgeIntensity * (1.0 + _FlowAmp * (flick - 0.5));

                float3 col = _EdgeCol.rgb * (glow * fade) + _FaceCol.rgb * (_FaceAlpha * fade);
                float alpha = saturate(edge * fade + _FaceAlpha * fade);

                // --- 数据分级密度 ---
                float lodV = 1.0;
                if (_LodMode < 0.5)
                {
                    // 稀疏：玩家附近，量级压低（稀疏）
                    float dp = distance(i.positionWS, _DataPlayerPos.xyz);
                    float dSparse = (1.0 - saturate(dp / max(_DataSparseRadius, 1e-3))) * _DataSparseStrength;

                    // 标准：神龛附近，密集
                    float da = distance(i.positionWS, _DataAttnPos.xyz);
                    float dStd = (1.0 - saturate(da / max(_DataAttnRadius, 1e-3))) * _DataAttnStrength;

                    // 导航：到 [玩家→神龛] 路径（XZ 线段）的距离，越近越密
                    float2 P = i.positionWS.xz;
                    float2 A = _DataNavFrom.xz;
                    float2 B = _DataNavTo.xz;
                    float2 AB = B - A;
                    float t = saturate(dot(P - A, AB) / max(dot(AB, AB), 1e-4));
                    float dPath = length(P - (A + AB * t));
                    float dNav = (1.0 - saturate(dPath / max(_DataNavRadius, 1e-3))) * saturate(_NavAlpha);

                    float d = max(max(dSparse, dStd), dNav);
                    float v = smoothstep(_Rnd - 0.10, _Rnd + 0.10, d);
                    lodV = lerp(1.0, v, saturate(_DataLodOn));
                }
                else if (_LodMode < 1.5)
                {
                    lodV = saturate(_NavAlpha);
                }

                alpha *= lodV;
                return float4(col, alpha);
            }
            ENDHLSL
        }
    }
}
