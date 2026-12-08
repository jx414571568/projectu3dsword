using UnityEngine;
using Sword.Core.Combat;

namespace Sword.Core
{
    /// <summary>
    /// 街头伏击开场演出（阶段3，street-a01；行为参考 fw SampleIntro，主栈化落地）：
    /// 真实步行入镜 → 跨过触发线接管 → 巡检车制动滑入 → 狙击手露头 → 真实首发红弹 →
    /// 弹飞至可读交接位 → 交还控制。世界冻结靠玩家交接后自然静止的流速仲裁——演出全程不写 timeScale。
    /// 时钟纪律（docs/Street-Ambush-Opening.zh-CN.md §4）：
    /// - 演出用真实时间（unscaled）推进；接管控位经 CharacterController 直驱（PlayerController.IntroControlled
    ///   关闭输入并把流速固定报移动档——世界恒流让真实首发弹自然飞行）。
    /// - 交接一次性完成：清输入缓冲 + fresh-key（仍按住的移动键重新按下才算新输入）+ 写持久旗标。
    /// - E 跳过与入口重试（旗标已在存档）落同一交接快照：车停稳、狙击已露头、补一颗与首次交接
    ///   同位的在飞首发弹——不漏弹、不复制弹、不重演进场；狙击手存活则按可读间隔再射，首发不重放。
    /// </summary>
    public class StreetAmbushIntro : MonoBehaviour
    {
        private enum Beat { Idle, Performance, Live }

        [Header("接线（生成器负责；street-a01 沙盒根下）")]
        [SerializeField] private Transform playerStop;      // 交接站位
        [SerializeField] private Transform vehicleAnchor;  // 车停靠锚（Dock）
        [SerializeField] private Transform vehicleRoot;     // 车根（演出期间整体平移；狙击手挂其下随车滑）
        [SerializeField] private NpcAgent sniper;       // 狙击手（初始隐藏，挂车外侧踏板）
        [SerializeField] private float triggerX = 2.0f;     // 触发线（世界 X）

        [Header("时序（真实秒；fw 参考定标）")]
        [SerializeField] private float revealAt = 0.43f;
        [SerializeField] private float fireAt = 0.85f;
        [SerializeField] private float endAt = 1.05f;
        [SerializeField] private float playerLerpSeconds = 0.22f;   // 接管控位插值时长
        [SerializeField] private float vehicleSlide = 10f;          // 车从锚前方滑入距离（+X）
        [SerializeField] private float vehicleOvershoot = 2.1f;    // 开火后制动尾滑

        [Header("首发弹与狙击手")]
        [SerializeField] private float firstShotSpeed = 13f;
        [SerializeField] private float firstShotDamage = 10f;
        [SerializeField] private float bulletLifetime = 7f;
        [SerializeField] private float sniperCooldown = 1.2f;
        [SerializeField] private string introFlag = "street-a01-intro";

        private Beat beat;
        private float elapsed;
        private bool fired;
        private Vector3 performanceFrom;
        private Vector3 vehicleStart;
        private PlayerController player;
        private CharacterController playerCc;

        private void Start()
        {
            player = (PlayerController)FindObjectOfType(typeof(PlayerController));
            playerCc = player != null ? player.GetComponent<CharacterController>() : null;
            vehicleStart = vehicleAnchor != null
                ? vehicleAnchor.position + Vector3.right * vehicleSlide
                : Vector3.zero;
            if (vehicleRoot != null) vehicleRoot.position = vehicleStart;

            // 重试/再入快照：旗标已在存档 → 直接落交接状态（同位补弹，不重演进场）
            var director = LevelDirector.Instance;
            if (player != null && director != null && director.HasCampaignFlag(introFlag))
                RestoreHandover();
        }

        private void Update()
        {
            if (beat == Beat.Live || player == null) return;
            var director = LevelDirector.Instance;
            if (director == null || director.State != LevelDirector.LevelState.Playing || director.IsTransitioning) return;

            if (beat == Beat.Idle)
            {
                if (player.transform.position.x >= triggerX) BeginPerformance();
                return;
            }

            // Performance：真实时间推进；E 跳过直接落交接
            if (player != null && player.Input != null && player.Input.InteractPressed) elapsed = endAt;
            float next = Mathf.Min(endAt, elapsed + Time.unscaledDeltaTime);
            Advance(next);
            if (next >= endAt) Handover();
        }

        private void BeginPerformance()
        {
            beat = Beat.Performance;
            elapsed = 0f;
            fired = false;
            performanceFrom = player.transform.position;
            // 接管：清一切输入状态（设计：演出期间的积压输入不得带进战斗）
            player.CancelCurrentAction();
            player.IntroControlled = true;
            if (sniper != null)
            {
                sniper.gameObject.SetActive(false); // 兜底：露头前不可见不可杀
                sniper.enabled = false;             // 关键：世界恒流期禁 AI，防演出中途自射
            }
        }

        private void Advance(float time)
        {
            // 玩家接管控位（前 playerLerpSeconds 插值到 stop；跨过终点的那一步精确落位）
            if (time <= playerLerpSeconds + 0.0001f)
            {
                float k = Mathf.Clamp01(time / Mathf.Max(0.001f, playerLerpSeconds));
                Vector3 to = Vector3.Lerp(performanceFrom, playerStop.position, k);
                if (playerCc != null) playerCc.Move(to - player.transform.position);
            }
            else if (elapsed < playerLerpSeconds + 0.0001f && time > elapsed)
            {
                if (playerCc != null) playerCc.Move(playerStop.position - player.transform.position);
            }

            // 车：fireAt 前匀速滑入，开火后二次方减速尾滑（fw 同款曲线）
            if (vehicleRoot != null && vehicleAnchor != null)
            {
                Vector3 anchor = vehicleAnchor.position;
                if (time < fireAt)
                    vehicleRoot.position = Vector3.Lerp(vehicleStart, anchor, time / Mathf.Max(0.001f, fireAt));
                else
                    vehicleRoot.position = anchor + Vector3.right * vehicleOvershoot
                        * Mathf.Pow(1f - (time - fireAt) / Mathf.Max(0.001f, endAt - fireAt), 2f);
            }

            // 狙击手露头 + 面向玩家（AI 仍禁用，纯朝向）
            if (time >= revealAt && sniper != null && sniper.gameObject.activeSelf)
            {
                Vector3 facing = playerStop.position - sniper.transform.position;
                facing.y = 0f;
                if (facing.sqrMagnitude > 0.001f) sniper.transform.rotation = Quaternion.LookRotation(facing.normalized);
            }
            if (time >= revealAt && sniper != null && !sniper.gameObject.activeSelf)
                sniper.gameObject.SetActive(true);

            // 真实首发：与普通敌弹同一伤害/退役规则；世界恒流让它自然飞；首发不重放
            if (!fired && time >= fireAt && sniper != null && sniper.gameObject.activeSelf)
            {
                fired = true;
                Vector3 dir = (playerStop.position + Vector3.up * 0.9f - sniper.transform.position).normalized;
                Vector3 muzzle = sniper.transform.position + dir * 0.85f;
                EnemyBullet.Spawn(muzzle, dir, firstShotSpeed, firstShotDamage, bulletLifetime);
                EventBus.Publish(new BulletFired(muzzle, dir));
            }

            elapsed = time;
        }

        private void Handover()
        {
            if (vehicleRoot != null && vehicleAnchor != null) vehicleRoot.position = vehicleAnchor.position;
            if (sniper != null)
            {
                sniper.gameObject.SetActive(true);
                sniper.enabled = true;
                sniper.SetShootCooldown(sniperCooldown); // 存活则按可读间隔再射（设计 §1.5）
            }

            // 一次性交接：归还控制 + 清缓冲 + fresh-key + 持久旗标（重试快照落同一位）
            player.IntroControlled = false;
            player.CancelBufferedAction();
            player.SuppressHeldMovementUntilRelease();
            LevelDirector.Instance?.SetCampaignFlag(introFlag);
            beat = Beat.Live;
            enabled = false;
        }

        /// <summary>重试/再入快照：直接落交接状态（玩家就位、车停稳、狙击露头、同位补弹）。</summary>
        private void RestoreHandover()
        {
            if (playerCc != null) playerCc.enabled = false;
            player.transform.SetPositionAndRotation(playerStop.position, playerStop.rotation);
            if (playerCc != null) playerCc.enabled = true;
            Physics.SyncTransforms();

            if (vehicleRoot != null && vehicleAnchor != null) vehicleRoot.position = vehicleAnchor.position;
            if (sniper != null)
            {
                sniper.gameObject.SetActive(true);
                sniper.enabled = true;
                sniper.SetShootCooldown(sniperCooldown);
                // 同位补弹：与首次交接时同一飞行位置（弹仍在飞，世界由玩家静止自然冻结）
                Vector3 dir = (playerStop.position + Vector3.up * 0.9f - sniper.transform.position).normalized;
                Vector3 muzzle = sniper.transform.position + dir * 0.85f;
                Vector3 midFlight = muzzle + dir * (firstShotSpeed * (endAt - fireAt));
                EnemyBullet.Spawn(midFlight, dir, firstShotSpeed, firstShotDamage, bulletLifetime);
            }

            player.IntroControlled = false;
            player.SuppressHeldMovementUntilRelease();
            beat = Beat.Live;
            enabled = false;
            Debug.Log("[SWORD 街头伏击] 检测到已完成演出旗标——直接落交接快照（同位补弹，不重演进场）");
        }
    }
}
