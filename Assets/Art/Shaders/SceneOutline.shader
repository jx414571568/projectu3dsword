// 全场景强描边（用户反馈 2026-11-21：所有东西都要有强描边，包括棱角）。
// 双通道屏幕空间边缘检测，只依赖 _CameraDepthTexture（URP Depth Texture）：
//   ① 线性深度差分——物体轮廓/断层（近处绝对阈值 + 远处按视深放宽，防地平线噪点）；
//   ② 平面残差——中心 4 邻域重建世界位置求切平面，邻居点到切平面的距离检测
//      法线突变（棱角），专抓"正对相机的竖直棱"这类深度通道漏网之鱼；
//      平面（地面/墙面）残差恒 0，不误触发。
// 深度→世界位置重建参数（invVP / ZBufferParams）由 SceneOutlineFeature 每帧 CPU 注入：
// Blit 全屏通道内相机矩阵不可靠（时停特效实测教训），Shader.SetGlobal 通道已验证可用。
// 采样/写回一律走 URP 官方 Blitter 约定（_BlitTexture + _BlitScaleBias，MSAA 安全）；
// 材质参数必须声明进 UnityPerMaterial cbuffer（Tuanjie Blit 路径不填充 legacy $Globals 材质值）。
Shader "Sword/SceneOutline"
{
    Properties
    {
        _OutlineColor ("Outline Color (Dark, for bright objects)", Color) = (0.02, 0.02, 0.03, 1)
        _OutlineColorLight ("Outline Color (Light, for dark objects)", Color) = (0.86, 0.87, 0.90, 1)
        _OutlineWidth ("Outline Width (texels)", Range(0.5, 4.0)) = 2.6
        _OutlineStrength ("Outline Strength", Range(0.0, 1.0)) = 1.0
        _DepthNearThresh ("Depth Edge Near Threshold (m)", Range(0.01, 0.5)) = 0.05
        _NormalThresh ("Corner Residual Threshold (m)", Range(0.02, 1.0)) = 0.10
        _FarRelax ("Far Distance Relax", Range(2.0, 60.0)) = 14.0
        _EdgeSoft ("Edge Softness (x thresh)", Range(1.2, 8.0)) = 2.4
        _OutlineDebugMode ("Debug Mode (0=off 1=linearDepth 2=rawDepth 3=edgeMask)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "SceneOutline"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            Texture2D _BlitTexture;
            SamplerState sampler_BlitTexture;
            float4 _BlitScaleBias;

            Texture2D _CameraDepthTexture;
            SamplerState sampler_PointClamp;

            // 材质参数必须进 UnityPerMaterial（Tuanjie Blit 路径实测纪律）
            cbuffer UnityPerMaterial
            {
                float4 _OutlineColor;
                float4 _OutlineColorLight;
                float _OutlineWidth;
                float _OutlineStrength;
                float _DepthNearThresh;
                float _NormalThresh;
                float _FarRelax;
                float _EdgeSoft;
                float _OutlineDebugMode;
            }

            // Feature 每帧 CPU 注入（SetGlobal 通道）
            float4 _OutlineZBufferParams;   // Reversed-Z 线性化：z = 1/n - 1/f, w = 1/f（Tuanjie URP 实测 Reversed-Z）
            float4x4 _OutlineInvVP;         // (GL.GetGPUProjectionMatrix(proj,false) * view).inverse（正向 Z 矩阵语义）

            float4 _ScreenParams;

            struct Attributes { uint vertexID : SV_VertexID; };
            struct Varyings { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            // 全屏三角 + texcoord y 翻转（Tuanjie Blit 环境实测必需）
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float2 uv = float2((v.vertexID << 1) & 2, v.vertexID & 2);
                float2 texcoord = float2(uv.x, 1.0 - uv.y);
                o.uv = texcoord * _BlitScaleBias.xy + _BlitScaleBias.zw;
                o.pos = float4(uv * 2.0 - 1.0, 0.0, 1.0);
                return o;
            }

            float RawDepth(float2 uv)
            {
                return _CameraDepthTexture.Sample(sampler_PointClamp, uv).r;
            }

            float EyeDepth(float raw)
            {
                // Reversed-Z：z_view = 1 / (raw * (1/n - 1/f) + 1/f)
                return 1.0 / (_OutlineZBufferParams.z * raw + _OutlineZBufferParams.w);
            }

            float3 WorldPos(float2 uv, float raw)
            {
                // Reversed-Z 深度纹理存的是 1 - forward_ndc_z；矩阵按正向 Z 语义，反转回去
                float4 clip = float4(uv * 2.0 - 1.0, 1.0 - raw, 1.0);
                float4 wp = mul(_OutlineInvVP, clip);
                return wp.xyz / max(wp.w, 1e-5);
            }

            float LumaOf(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

            float4 Frag(Varyings i) : SV_Target
            {
                float4 src = _BlitTexture.Sample(sampler_BlitTexture, i.uv);

                float texelX = _OutlineWidth / _ScreenParams.x;
                float texelY = _OutlineWidth / _ScreenParams.y;

                float2 uvL = i.uv - float2(texelX, 0.0);
                float2 uvR = i.uv + float2(texelX, 0.0);
                float2 uvD = i.uv - float2(0.0, texelY);
                float2 uvU = i.uv + float2(0.0, texelY);

                float dC = RawDepth(i.uv);
                float dL = RawDepth(uvL), dR = RawDepth(uvR), dD = RawDepth(uvD), dU = RawDepth(uvU);

                float zC = EyeDepth(dC);
                float zL = EyeDepth(dL), zR = EyeDepth(dR), zD = EyeDepth(dD), zU = EyeDepth(dU);

                // 距离放宽系数：远处相同阈值会拾取高频噪点，按视深放大阈值
                // 深度通道用快放宽（地面梯度噪点随距离增长快）；
                // 残差通道用缓放宽——resid 是米制曲率，远棱角物理量不变，
                // 过快放宽会把 0.1 级突出的压顶/踢脚棱线漏掉（实测教训）
                float farScale = 1.0 + zC / _FarRelax;
                float residFarScale = 1.0 + zC / (_FarRelax * 2.5f);

                // —— 通道①：深度差分（中心差分，边缘两侧各半线宽 → 线宽居中）——
                float depthDiff = max(abs(zR - zL), abs(zU - zD));
                float dThresh = _DepthNearThresh * farScale;
                float depthEdge = smoothstep(dThresh, dThresh * _EdgeSoft, depthDiff);

                // —— 通道②：平面残差（棱角检测）——
                float3 pC = WorldPos(i.uv, dC);
                float3 pL = WorldPos(uvL, dL), pR = WorldPos(uvR, dR);
                float3 pD = WorldPos(uvD, dD), pU = WorldPos(uvU, dU);
                float3 cr = cross(pR - pL, pU - pD);
                float3 nC = cr / max(length(cr), 1e-4); // NaN 防御
                float resid = max(max(abs(dot(pL - pC, nC)), abs(dot(pR - pC, nC))),
                                  max(abs(dot(pU - pC, nC)), abs(dot(pD - pC, nC))));
                float nThresh = _NormalThresh * residFarScale;
                float normalEdge = smoothstep(nThresh, nThresh * _EdgeSoft, resid);

                float edge = max(depthEdge, normalEdge) * _OutlineStrength;

                // 调试输出：1=线性深度灰阶 2=raw 深度 3=边缘 mask
                if (_OutlineDebugMode > 0.5)
                {
                    if (_OutlineDebugMode < 1.5) return float4(saturate(zC / 60.0).xxx, 1.0);
                    if (_OutlineDebugMode < 2.5) return float4(dC.xxx, 1.0);
                    return float4(edge.xxx, 1.0);
                }

                // 线色按"边缘两侧最高亮度"判定（而非只看 src）：
                // 任一侧亮 → 深线（亮侧衬出）；两侧都暗 → 浅线（唯一可见选择）。
                // 解决"中灰家具贴深墙深线隐没 / 暗物贴暗物无解"两类盲区
                float3 cL = _BlitTexture.Sample(sampler_BlitTexture, uvL).rgb;
                float3 cR = _BlitTexture.Sample(sampler_BlitTexture, uvR).rgb;
                float3 cD = _BlitTexture.Sample(sampler_BlitTexture, uvD).rgb;
                float3 cU = _BlitTexture.Sample(sampler_BlitTexture, uvU).rgb;
                float bgLum = max(max(LumaOf(cL), LumaOf(cR)), max(LumaOf(cD), LumaOf(cU)));
                float maxLum = max(LumaOf(src.rgb), bgLum);
                float darkTake = saturate((maxLum - 0.30) / 0.18);
                float3 lineCol = lerp(_OutlineColorLight.rgb, _OutlineColor.rgb, darkTake);
                float3 col = lerp(src.rgb, lineCol, edge);
                return float4(col, src.a);
            }
            ENDHLSL
        }
    }
}
