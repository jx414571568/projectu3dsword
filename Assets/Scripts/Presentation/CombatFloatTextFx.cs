using System.Collections.Generic;
using UnityEngine;
using Sword.Core;

namespace Sword.Presentation
{
    /// <summary>
    /// 战斗飘字（2026-11-29 用户要求）：玩家受击触发的「弹刀」必须以文字明确反馈。
    /// 纯表现层：订阅 NearHitBurst，屏幕空间绘制，真实时间驱动，不读写任何玩法状态。
    /// 弹刀 → 「弹 刀」青色大字 + 「斩 N」白色副字（清理的弹/敌数量）。
    /// </summary>
    public sealed class CombatFloatTextFx : MonoBehaviour
    {
        private struct Item
        {
            public Vector3 World;
            public string Text;
            public Color Color;
            public float Start;
            public float Life;
            public float Size;
        }

        [SerializeField] private float life = 1f;
        [SerializeField] private float risePixels = 72f;
        [SerializeField] private Color burstColor = new Color(0.55f, 1.55f, 1.75f, 1f);

        private readonly List<Item> items = new List<Item>(12);

        private void OnEnable() { EventBus.Subscribe<NearHitBurst>(OnNearHitBurst); }
        private void OnDisable() { EventBus.Unsubscribe<NearHitBurst>(OnNearHitBurst); }

        private void OnNearHitBurst(NearHitBurst evt)
        {
            float now = Time.unscaledTime;
            Vector3 at = evt.Position + Vector3.up * 1.35f;
            items.Add(new Item
            {
                World = at, Text = "弹 刀", Color = burstColor,
                Start = now, Life = life, Size = 42f,
            });
            int cleared = evt.ClearedEnemies + evt.ClearedBullets;
            if (cleared > 0)
                items.Add(new Item
                {
                    World = at + Vector3.up * 0.55f, Text = "斩 " + cleared,
                    Color = new Color(1.55f, 1.55f, 1.6f, 1f),
                    Start = now + 0.07f, Life = life * 0.9f, Size = 26f,
                });
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            for (int i = items.Count - 1; i >= 0; i--)
                if (now > items[i].Start + items[i].Life) items.RemoveAt(i);
        }

        private void OnGUI()
        {
            Camera cam = Camera.main;
            if (cam == null || items.Count == 0) return;
            float now = Time.unscaledTime;

            foreach (var it in items)
            {
                float t = Mathf.Clamp01((now - it.Start) / it.Life);
                if (t <= 0f) continue;
                Vector3 sp = cam.WorldToScreenPoint(it.World);
                if (sp.z <= 0f) continue;

                float x = sp.x;
                float y = Screen.height - sp.y - risePixels * (1f - (1f - t) * (1f - t));
                float alpha = 1f - t * t;
                int size = Mathf.RoundToInt(it.Size * (t < 0.16f ? Mathf.Lerp(1.4f, 1f, t / 0.16f) : 1f));

                var style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = size,
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                };
                var rect = new Rect(x - 160f, y - size, 320f, size * 2f);

                // 黑色描边（右下偏移一次即可在深色场景里保持可读）
                style.normal.textColor = new Color(0f, 0f, 0f, alpha * 0.8f);
                GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), it.Text, style);
                style.normal.textColor = new Color(it.Color.r, it.Color.g, it.Color.b, alpha);
                GUI.Label(rect, it.Text, style);
            }
        }
    }
}
