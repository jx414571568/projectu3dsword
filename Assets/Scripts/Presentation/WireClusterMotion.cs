using UnityEngine;

namespace Sword.Presentation
{
    /// <summary>
    /// 线框簇微动（2026-12-12 测试件）。
    /// 让子物体（一团线框小方块）各自绕基点做极缓的浮沉 + 微转，
    /// 整体读作「粒子在微颤」，破掉静止线框的僵硬感。
    ///
    /// 约束：只写 Transform，不改序列化字段；ExecuteAlways 便于在编辑期
    /// Game 视图直接看到微动。振幅刻意压得很小（默认 1.5cm），不喧宾夺主。
    /// </summary>
    [ExecuteAlways]
    public sealed class WireClusterMotion : MonoBehaviour
    {
        [Tooltip("上下浮沉振幅（米）")]
        [SerializeField] private float bobAmplitude = 0.015f;

        [Tooltip("浮沉周期（秒）")]
        [SerializeField] private float bobPeriod = 5.5f;

        [Tooltip("微转振幅（度）")]
        [SerializeField] private float spinAmplitude = 3.5f;

        [Tooltip("微转周期（秒）")]
        [SerializeField] private float spinPeriod = 9f;

        private Transform[] cubes;
        private Vector3[] basePos;
        private Vector3[] baseEuler;
        private float[] phase;

        private void OnEnable() => CacheChildren();
        private void Awake() => CacheChildren();

        private void CacheChildren()
        {
            int n = transform.childCount;
            cubes = new Transform[n];
            basePos = new Vector3[n];
            baseEuler = new Vector3[n];
            phase = new float[n];
            for (int i = 0; i < n; i++)
            {
                Transform t = transform.GetChild(i);
                cubes[i] = t;
                basePos[i] = t.localPosition;
                baseEuler[i] = t.localEulerAngles;
                // 黄金比例散列，避免所有块同相上下
                phase[i] = (i * 0.6180339887f) % 1f;
            }
        }

        private void Update()
        {
            if (cubes == null || cubes.Length == 0) return;

#if UNITY_EDITOR
            float t = Application.isPlaying ? Time.time : (float)UnityEditor.EditorApplication.timeSinceStartup;
#else
            float t = Time.time;
#endif

            float bobW = 2f * Mathf.PI / Mathf.Max(0.01f, bobPeriod);
            float spinW = 2f * Mathf.PI / Mathf.Max(0.01f, spinPeriod);

            for (int i = 0; i < cubes.Length; i++)
            {
                Transform c = cubes[i];
                if (c == null) continue;

                float ph = phase[i];
                float bob = Mathf.Sin(t * bobW + ph * Mathf.PI * 2f) * bobAmplitude;
                c.localPosition = basePos[i] + new Vector3(0f, bob, 0f);

                float spin = Mathf.Sin(t * spinW + ph * Mathf.PI * 2f) * spinAmplitude;
                c.localEulerAngles = baseEuler[i] + new Vector3(spin * 0.6f, spin, spin * 0.4f);
            }
        }
    }
}
