// DarkLight_CharacterB「暗光角色 · 色阶分离 B 版」（darklight 风格实验变体 B，2026-12-04）：
// - 与 A 版（DarkLight_CharacterA，平滑/硬切分档）不同，B 版把主光 N·L 直接量化成 2~4 个硬色阶，
//   阶与阶之间零插值，画面是可见的「海报化」硬色带（posterize / stepped ramp）；
// - 三个阶梯色是彼此独立的颜色（自带明度与色相偏移），不是 base 乘系数，方便调出暗调高对比；
// - 实时阴影与色阶联动：被主光阴影覆盖的像素强制压到最低阶，再乘 _ShadowStrength（阴影项硬采样）；
// - 环境光是固定一档纯色（不做半球渐变），硬边高光只出现在最高两阶，轮廓光可选；
// - 额外光（点光/聚光）不参与色阶判定——只用窄阈值产生硬边高光，避免在角色身上出现连续渐变。
// 结构：ForwardLit（全手写片元光照，不走 SurfaceData）/ ShadowCaster（手写，角色能向地台投影）/ DepthOnly。
// 材质属性必须写进 UnityPerMaterial cbuffer（SRP Batcher；裸声明在 Tuanjie 下会走 $Globals 不被填充——实测坑）。
Shader "Sword/DarkLight/CharacterB"
{
    Properties
    {
        _BaseMap ("基础贴图", 2D) = "white" {}
        // 基础贴图：会乘在阶梯色上，整体调色请用基础染色
        _BaseColor ("基础染色", Color) = (1, 1, 1, 1)
        // 基础染色：默认白色，乘在阶梯色上不改动三阶色各自的控制

        [IntRange]
        _StepCount ("色阶数量 2-4", Range(2, 4)) = 3
        // 色阶数量：2 到 4 阶，默认 3 阶即暗 / 中 / 亮三段硬色带
        _StepEdge ("阶界抗锯齿宽度", Range(0.0, 0.1)) = 0.0
        // 阶界抗锯齿宽度：0 表示完全零插值的硬边；只允许极窄过渡，不要用来做宽渐变
        _Level0Color ("阶1 暗部色", Color) = (0.09, 0.07, 0.20, 1)
        // 第 1 阶 暗部色：默认深蓝紫，最暗一档
        _Level1Color ("阶2 中间色", Color) = (0.52, 0.13, 0.34, 1)
        // 第 2 阶 中间色：默认紫红，明暗之间的一档
        _Level2Color ("阶3 亮部色", Color) = (0.95, 0.86, 0.80, 1)
        // 第 3 阶 亮部色：默认米白偏肤色，最亮一档
        _Level3Color ("阶4 高亮色 StepCount=4 生效", Color) = (1.0, 0.97, 0.93, 1)
        // 第 4 阶 高亮色：仅在色阶数量设为 4 时生效

        _ShadowStepOverride ("阴影强制落最低阶", Range(0.0, 1.0)) = 1.0
        // 1 为开启：被主光投影覆盖的像素强制落到最低阶；0 为关闭，阴影不改变色阶
        _ShadowStrength ("阴影压暗强度", Range(0.0, 1.0)) = 1.0
        // 阴影档压暗系数：默认 1 表示只换阶不额外压暗，小于 1 时阴影处更暗

        _AmbientColor ("环境光色", Color) = (0.10, 0.12, 0.22, 1)
        // 环境光固定一档纯色，不做半球渐变：默认冷蓝，给暗调补一点底色
        _AmbientIntensity ("环境光强度", Range(0.0, 1.0)) = 0.2
        // 环境光强度：默认 0.2，调高会把硬色阶洗平

        _SpecColor ("高光色", Color) = (1.0, 0.95, 0.92, 1)
        // 高光色：一片色块而不是连续高光，只在最高两阶出现
        _SpecThreshold ("高光阈值", Range(0.0, 1.0)) = 0.985
        // 高光阈值：dot 半角向量 超过该值才出现色块，越接近 1 色块越窄
        _SpecIntensity ("高光强度", Range(0.0, 4.0)) = 1.0
        // 高光强度：默认 1

        _RimColor ("轮廓光色", Color) = (0.55, 0.45, 0.95, 1)
        // 轮廓光色：可选装饰，强度为 0 时完全关闭
        _RimThreshold ("轮廓阈值", Range(0.0, 1.0)) = 0.72
        // 轮廓阈值：菲涅尔项超过该值才起亮，把轮廓压成一条细亮边
        _RimPower ("轮廓聚度", Range(1.0, 8.0)) = 3.0
        // 轮廓聚度：越大轮廓越细
        _RimIntensity ("轮廓强度", Range(0.0, 2.0)) = 0.6
        // 轮廓强度：0 表示关闭轮廓光

        _OutlineColor ("描边色", Color) = (0.02, 0.02, 0.05, 1)
        // 描边色：反壳描边颜色，默认近黑
        _OutlineWidth ("描边宽度（0=关闭）", Range(0.0, 0.02)) = 0.0
        // 描边宽度：裁剪空间外扩量，0 时 Outline Pass 直接丢弃
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        // =====================================================================
        // Pass 1：前向光照（全手写片元光照，不走 URP Lit 的 SurfaceData 流水线）
        // =====================================================================
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            // 主光阴影：与 URP Lit 一致的四路关键字（屏幕空间分支由 TransformWorldToShadowCoord 内部处理）
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            // 软阴影：阴影贴图采样走 URP 的滤波；本 shader 对 shadow factor 只取 0.5 硬阈值，风格上仍是硬过渡
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            // 额外光：仅用于硬边高光，不参与色阶判定（风格约束）
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            // 团结 14.2 的 Shadows.hlsl 用到 LerpWhiteTo，但未自行 include 其定义（core/CommonMaterial.hlsl）
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            // 所有材质属性（每个 Pass 的 UnityPerMaterial 布局必须完全一致，否则 SRP Batcher 失效）
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _Level0Color;
                float4 _Level1Color;
                float4 _Level2Color;
                float4 _Level3Color;
                float4 _AmbientColor;
                float4 _SpecColor;
                float4 _RimColor;
                float  _StepCount;
                float  _StepEdge;
                float  _ShadowStepOverride;
                float  _ShadowStrength;
                float  _AmbientIntensity;
                float  _SpecThreshold;
                float  _SpecIntensity;
                float  _RimThreshold;
                float  _RimPower;
                float  _RimIntensity;
                float4 _OutlineColor;
                float  _OutlineWidth;
            CBUFFER_END

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            // 按阶索引取色：全部用 step 组合，阶与阶之间零插值（不写 if / smoothstep，避免出现渐变）
            float3 PickLevelColor(float k)
            {
                float3 c = _Level0Color.rgb;
                c = lerp(c, _Level1Color.rgb, step(0.5, k)); // k >= 1
                c = lerp(c, _Level2Color.rgb, step(1.5, k)); // k >= 2
                c = lerp(c, _Level3Color.rgb, step(2.5, k)); // k >= 3（仅 StepCount = 4 时出现）
                return c;
            }

            Varyings Vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                float3 N = normalize(IN.normalWS);
                float3 V = normalize(_WorldSpaceCameraPos.xyz - IN.positionWS);

                // ---------- 主光与实时阴影 ----------
                // URP 14 的 TransformWorldToShadowCoord 内部已处理 _MAIN_LIGHT_SHADOWS_SCREEN 分支，可直接在片元调用
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);     // 内部即 MainLightRealtimeShadow(shadowCoord)
                half shadowAtten = mainLight.shadowAttenuation;  // 1 = 全亮，0 = 全影

                // 硬采样：只在 0.5 切一刀，不要阴影的连续软过渡（_SHADOWS_SOFT 只影响贴图滤波）
                float inShadow = 1.0 - step(0.5, shadowAtten);
                float shadowOverride = step(0.5, _ShadowStepOverride) * inShadow; // 0 或 1

                // ---------- 色阶分离核心 ----------
                float3 L = mainLight.direction;                          // GetMainLight 已给出单位向量
                float stepCount = clamp(floor(_StepCount + 0.5), 2.0, 4.0); // 量化阶数 2~4
                float ndl = saturate(dot(N, L));

                float scaled = ndl * stepCount;
                float bandF = floor(scaled);        // 原始阶索引 0 .. stepCount-1
                float fracInBand = scaled - bandF;  // 带内位置，只给阶界抗锯齿用

                // 阴影联动：被投影覆盖的像素把阶索引直接拉到 0（最低阶），乘 _ShadowStepOverride 开关
                float idxF = clamp(lerp(bandF, 0.0, shadowOverride), 0.0, stepCount - 1.0);

                // 阶界抗锯齿：只在每阶末端 _StepEdge 宽的极窄区间线性过渡；
                // _StepEdge = 0 时 step 项为 0，做到严格零插值（可见硬色阶带）
                float aaWidth = max(_StepEdge, 1e-4);
                float edgeBlend = step(1e-5, _StepEdge)
                                * saturate((fracInBand - (1.0 - aaWidth)) / aaWidth)
                                * (1.0 - shadowOverride);

                float3 stepCol = lerp(PickLevelColor(idxF),
                                      PickLevelColor(min(idxF + 1.0, stepCount - 1.0)),
                                      edgeBlend);

                // ---------- 基础贴图（乘在阶梯色上，三阶色仍各自独立控制明度/色相） ----------
                float4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                float3 albedo = baseTex.rgb * _BaseColor.rgb;

                float3 diffuse = stepCol * albedo;
                diffuse *= lerp(1.0, _ShadowStrength, shadowOverride); // 默认 1 = 只换阶，不额外压暗

                // ---------- 环境光：固定一档纯色，不做半球渐变 ----------
                float3 ambient = _AmbientColor.rgb * _AmbientIntensity;

                // ---------- 硬边高光：窄阈值色块，仅最高两阶出现（阴影强制到最低阶时自动消失） ----------
                float3 H = normalize(L + V);
                float specMask = step(_SpecThreshold, saturate(dot(N, H)));
                float highTier = step(stepCount - 2.0, idxF); // 最高两阶：StepCount=3 时 idx>=1
                float3 specCol = _SpecColor.rgb * (_SpecIntensity * specMask * highTier);

                // ---------- 额外光：不参与色阶判定（风格约束），只贡献同样的硬边高光 ----------
                float3 extraSpec = float3(0.0, 0.0, 0.0);
                #if defined(_ADDITIONAL_LIGHTS)
                int addCount = GetAdditionalLightsCount();
                for (int li = 0; li < addCount; ++li)
                {
                    Light addLight = GetAdditionalLight((uint)li, IN.positionWS);
                    float3 addH = normalize(addLight.direction + V);
                    float addMask = step(_SpecThreshold, saturate(dot(N, addH)));
                    extraSpec += _SpecColor.rgb * _SpecIntensity * addMask
                               * addLight.distanceAttenuation * addLight.shadowAttenuation
                               * addLight.color;
                }
                #endif

                // ---------- 轮廓光：可选，_RimIntensity 为 0 即关闭 ----------
                float fresnel = pow(1.0 - saturate(dot(N, V)), _RimPower);
                float3 rimCol = _RimColor.rgb * (step(_RimThreshold, fresnel) * _RimIntensity);

                float3 col = diffuse + ambient + specCol + extraSpec + rimCol;
                return float4(col, 1.0);
            }
            ENDHLSL
        }

        // =====================================================================
        // Pass 2：阴影投射（手写，与 URP ShadowCasterPass 的 normal bias / 深度 clamp 一致）
        // 角色靠这个 Pass 向场景地台投影；ForwardLit 里的 MainLightRealtimeShadow 读到的就是这里写的图
        // =====================================================================
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma target 3.0
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            // 阴影投射光的方向/位置由 ShadowUtils.SetupShadowCasterConstantBuffer 每帧写全局，
            // 因此必须裸声明在 cbuffer 外（和 URP 官方 ShadowCasterPass 保持一致）
            float3 _LightDirection;
            float3 _LightPosition;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _Level0Color;
                float4 _Level1Color;
                float4 _Level2Color;
                float4 _Level3Color;
                float4 _AmbientColor;
                float4 _SpecColor;
                float4 _RimColor;
                float  _StepCount;
                float  _StepEdge;
                float  _ShadowStepOverride;
                float  _ShadowStrength;
                float  _AmbientIntensity;
                float  _SpecThreshold;
                float  _SpecIntensity;
                float  _RimThreshold;
                float  _RimPower;
                float  _RimIntensity;
                float4 _OutlineColor;
                float  _OutlineWidth;
            CBUFFER_END

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 DarkLightShadowPositionHClip(ShadowAttributes IN)
            {
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);

                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                // normal bias（ApplyShadowBias 来自 Shadows.hlsl）
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));

                // 近裁剪面 clamp，避免阴影图里出现翻面/漏光
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                return positionCS;
            }

            ShadowVaryings ShadowVert(ShadowAttributes IN)
            {
                ShadowVaryings OUT = (ShadowVaryings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionCS = DarkLightShadowPositionHClip(IN);
                return OUT;
            }

            half4 ShadowFrag(ShadowVaryings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                return 0;
            }
            ENDHLSL
        }

        // =====================================================================
        // Pass 3：深度（供深度预pass / SSAO 等需要 depth texture 的功能使用）
        // =====================================================================
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _Level0Color;
                float4 _Level1Color;
                float4 _Level2Color;
                float4 _Level3Color;
                float4 _AmbientColor;
                float4 _SpecColor;
                float4 _RimColor;
                float  _StepCount;
                float  _StepEdge;
                float  _ShadowStepOverride;
                float  _ShadowStrength;
                float  _AmbientIntensity;
                float  _SpecThreshold;
                float  _SpecIntensity;
                float  _RimThreshold;
                float  _RimPower;
                float  _RimIntensity;
                float4 _OutlineColor;
                float  _OutlineWidth;
            CBUFFER_END

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            DepthVaryings DepthVert(DepthAttributes IN)
            {
                DepthVaryings OUT = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 DepthFrag(DepthVaryings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                return 0;
            }
            ENDHLSL
        }

        // =====================================================================
        // Pass 4：反壳描边（可选，_OutlineWidth = 0 时丢弃，零副作用）
        // =====================================================================
        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Cull Front
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex VertOutline
            #pragma fragment FragOutline
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float4 _Level0Color;
                float4 _Level1Color;
                float4 _Level2Color;
                float4 _Level3Color;
                float4 _AmbientColor;
                float4 _SpecColor;
                float4 _RimColor;
                float  _StepCount;
                float  _StepEdge;
                float  _ShadowStepOverride;
                float  _ShadowStrength;
                float  _AmbientIntensity;
                float  _SpecThreshold;
                float  _SpecIntensity;
                float  _RimThreshold;
                float  _RimPower;
                float  _RimIntensity;
                float4 _OutlineColor;
                float  _OutlineWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings VertOutline(Attributes IN)
            {
                Varyings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);

                // 视空间法线 xy 即屏幕平面方向；乘 w 保证不同距离下描边粗细一致
                float3 normalVS = mul((float3x3)GetWorldToViewMatrix(), normalWS);
                float4 positionCS = TransformWorldToHClip(positionWS);

                float2 dir = normalVS.xy;
                float len = length(dir);
                dir = (len > 1e-5) ? (dir / len) : float2(0.0, 0.0);
                positionCS.xy += dir * (_OutlineWidth * positionCS.w);
                OUT.positionCS = positionCS;
                return OUT;
            }

            float4 FragOutline(Varyings IN) : SV_Target
            {
                clip(_OutlineWidth - 1e-5);
                return _OutlineColor;
            }
            ENDHLSL
        }
    }
}
