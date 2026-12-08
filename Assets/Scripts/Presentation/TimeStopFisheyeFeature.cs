using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sword.Presentation
{
    /// <summary>
    /// 时停鱼眼全屏效果的 URP 挂载点：把 TimeStopFisheye 材质注入渲染管线。
    /// 注入点 BeforeRenderingPostProcessing——荧光边缘先叠加、再进 Bloom 成辉光。
    /// 采样/写回一律走 URP 官方 Blitter API：
    /// Tuanjie 实测 cmd.Blit 用普通 Sample() 读 MSAA 相机颜色目标属未定义行为，
    /// 会丢场景物体层（只剩地面）；Blitter 是 URP 自身 MSAA 链路的官方通道。
    /// 强度由 FlowFilterController 经全局 shader 参数驱动，本类只负责渲染。
    /// </summary>
    public class TimeStopFisheyeFeature : ScriptableRendererFeature
    {
        [SerializeField] private Material material;

        private Pass pass;

        public override void Create()
        {
            pass?.Release(); // Create 可在 Inspector/渲染器重建时重复调用
            pass = new Pass();
            name = "TimeStop Fisheye";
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

                var cmd = CommandBufferPool.Get("TimeStopFisheye");

                // 临时 RT 与相机颜色同尺寸，无深度无 MSAA（纯颜色整形；MSAA 源由 Blitter 处理）
                var desc = renderingData.cameraData.cameraTargetDescriptor;
                desc.depthBufferBits = 0;
                desc.msaaSamples = 1;
                RenderingUtils.ReAllocateIfNeeded(ref tempHandle, desc, FilterMode.Bilinear,
                    TextureWrapMode.Clamp, name: "_TimeStopTempRT");

                var color = renderingData.cameraData.renderer.cameraColorTargetHandle;
                // 相机色 → 畸变染色 → 写回（官方 Blitter：处理 MSAA resolve 与平台翻转）
                Blitter.BlitCameraTexture(cmd, color, tempHandle, material, 0);
                Blitter.BlitCameraTexture(cmd, tempHandle, color, 0f, true);

                context.ExecuteCommandBuffer(cmd);
                CommandBufferPool.Release(cmd);
            }
        }
    }
}
