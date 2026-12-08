using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sword.Presentation
{
    /// <summary>
    /// 全场景强描边的 URP 挂载点：把 SceneOutline 材质注入渲染管线。
    /// 注入点 BeforeRenderingPostProcessing，且必须排在 TimeStopFisheye 之前
    /// （先描边、后鱼眼畸变——描边线随场景一起被界膜拉伸，空间感一致）。
    /// 采样/写回一律走 URP 官方 Blitter API（MSAA 安全，时停特效已验证的通道）。
    /// 深度→世界位置重建参数由本类每帧 CPU 注入：Blit 全屏通道内相机矩阵不可靠，
    /// Shader.SetGlobal* 是引擎级全局常量绑定，在任何 pass 中都有效。
    /// </summary>
    public class SceneOutlineFeature : ScriptableRendererFeature
    {
        [SerializeField] private Material material;

        private Pass pass;

        public override void Create()
        {
            pass?.Release(); // Create 可在 Inspector/渲染器重建时重复调用
            pass = new Pass();
            name = "Scene Outline";
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) pass?.Release();
            pass = null;
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (material == null) return;
            // 本作 UI 全部走 OnGUI、场景仅有主相机；预览/反射相机一律跳过
            if (renderingData.cameraData.cameraType != CameraType.Game) return;
            pass.material = material;
            renderer.EnqueuePass(pass);
        }

        private class Pass : ScriptableRenderPass
        {
            internal Material material;
            private RTHandle tempHandle;

            public Pass()
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            }

            public void Release()
            {
                tempHandle?.Release();
                tempHandle = null;
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                if (material == null) return;

                var cam = renderingData.cameraData.camera;

                // 深度重建参数（shader 内不依赖引擎 per-camera 绑定，杜绝 Blit 路径矩阵陷阱）。
                // Tuanjie URP 实测为 Reversed-Z（深度纹理 0=远 1=近，实测 dump 验证）：
                // 线性化 z_view = 1 / (raw * (1/n - 1/f) + 1/f)，注入到 zw 分量。
                float n = cam.nearClipPlane;
                float f = cam.farClipPlane;
                var zBufferParams = new Vector4(0f, 0f, 1f / n - 1f / f, 1f / f);
                var vp = GL.GetGPUProjectionMatrix(cam.projectionMatrix, false) * cam.worldToCameraMatrix;

                var cmd = CommandBufferPool.Get("SceneOutline");
                cmd.SetGlobalMatrix("_OutlineInvVP", vp.inverse);
                cmd.SetGlobalVector("_OutlineZBufferParams", zBufferParams);

                // 临时 RT 与相机颜色同尺寸，无深度无 MSAA（纯颜色整形；MSAA 源由 Blitter 处理）
                var desc = renderingData.cameraData.cameraTargetDescriptor;
                desc.depthBufferBits = 0;
                desc.msaaSamples = 1;
                RenderingUtils.ReAllocateIfNeeded(ref tempHandle, desc, FilterMode.Bilinear,
                    TextureWrapMode.Clamp, name: "_OutlineTempRT");

                var color = renderingData.cameraData.renderer.cameraColorTargetHandle;
                // 相机色 → 描边 → 写回（官方 Blitter：处理 MSAA resolve 与平台翻转）
                Blitter.BlitCameraTexture(cmd, color, tempHandle, material, 0);
                Blitter.BlitCameraTexture(cmd, tempHandle, color, 0f, true);

                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }
        }
    }
}
