using UnityEngine;
using UnityEngine.SceneManagement;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 场景级输入注入（2026-12-02 阶段 3-5）：加载后给所有 PlayerController 绑定
    /// Unity 输入与俯视瞄准实现。Core 不引用 Presentation，也不需要场景里手工挂组件。
    /// </summary>
    public static class PlayerInputBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void BindAfterSceneLoad() => BindAll();

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => BindAll();

        private static void BindAll()
        {
            foreach (var player in Object.FindObjectsOfType<PlayerController>(true))
            {
                if (player == null || player.HasInput) continue;
                player.BindInput(new UnityPlayerInput(), new CameraAimProjector());
            }
        }
    }
}
