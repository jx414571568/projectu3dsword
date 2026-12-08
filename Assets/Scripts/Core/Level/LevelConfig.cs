using UnityEngine;

namespace Sword.Core
{
    /// <summary>
    /// 关卡配置（ARCH §7）：场景引用 + 相机档案 + 重力档案 + 出生点。
    /// 场景引用存 path/name 字符串（SceneAsset 是编辑器类型，运行时不可序列化引用）——
    /// 由 LevelAssetGenerator 生成时回填，运行时 SceneManager.LoadScene(scenePath) 加载。
    /// 每关场景的 LevelDirector 持有本关 config（生成器接线）。
    /// </summary>
    [CreateAssetMenu(fileName = "LevelConfig", menuName = "SWORD/关卡配置 LevelConfig", order = 12)]
    public sealed class LevelConfig : ScriptableObject
    {
        [Tooltip("关卡显示名（结算/选关用）")]
        public string displayName = "新关卡";

        [TextArea(2, 4)]
        [Tooltip("关卡说明（一句话卖点）")]
        public string description = "";

        [Tooltip("场景资产路径（Assets/Scenes/Levels/xxx.unity）；生成器回填，运行时按此加载")]
        public string scenePath = "";

        [Tooltip("场景名（LoadScene 兜底用，与场景文件同名）")]
        public string sceneName = "";

        [Tooltip("相机档案：本关视角（俯视/平视）+ 相机参数")]
        public CameraProfile cameraProfile;

        [Tooltip("重力档案：本关是否带重力（平台跳跃元素）")]
        public GravityProfile gravityProfile;

        [Tooltip("出生点（玩家胶囊中心世界坐标）")]
        public Vector3 spawnPoint = new Vector3(0f, 1f, -6f);

        [Tooltip("出生朝向（度，绕 Y）")]
        public float spawnYaw = 0f;
    }
}
