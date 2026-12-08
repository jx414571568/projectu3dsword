using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Skills
{
    /// <summary>
    /// 斩切槽位注册表**资产**：把 <see cref="SlashHookRegistry"/> 的 5 条内置定义落盘，
    /// 供策划查看 / 外部工具（配置表、本地化）读取。运行时真值仍以 SlashHookRegistry 静态表为准，
    /// 本资产是它的可序列化镜像（由 SkillAssetGenerator 幂等生成，勿手写 YAML）。
    /// </summary>
    [CreateAssetMenu(fileName = "SlashHookRegistry", menuName = "SWORD/斩切槽位注册表 SlashHookTable", order = 4)]
    public sealed class SlashHookTable : ScriptableObject
    {
        [Tooltip("槽位定义（按稳定 id 去重；生成器负责幂等填充与补全）")]
        public List<SlashHookInfo> hooks = new List<SlashHookInfo>();

        /// <summary>
        /// 幂等同步：删除空条目、按 id 去重、补齐缺失的内置定义，并保持枚举顺序。
        /// 返回是否发生改动（调用方据此 SetDirty）。
        /// </summary>
        public bool SyncFromRegistry()
        {
            bool changed = false;

            // 1) 去空 + 按 id 去重（保留首个出现的条目）
            var seen = new HashSet<string>();
            for (int i = hooks.Count - 1; i >= 0; i--)
            {
                SlashHookInfo info = hooks[i];
                if (info == null || string.IsNullOrEmpty(info.id))
                {
                    hooks.RemoveAt(i);
                    changed = true;
                    continue;
                }
                if (!seen.Add(info.id))
                {
                    hooks.RemoveAt(i);
                    changed = true;
                }
            }

            // 2) 补齐缺失的内置定义（按 id 判定）
            foreach (SlashHookInfo builtin in SlashHookRegistry.All)
            {
                bool exists = false;
                for (int i = 0; i < hooks.Count; i++)
                {
                    if (hooks[i] != null && hooks[i].id == builtin.id)
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    hooks.Add(builtin.Clone());
                    changed = true;
                }
            }

            // 3) 保持枚举顺序（展示稳定）
            if (changed)
                hooks.Sort((a, b) => ((int)a.hook).CompareTo((int)b.hook));

            return changed;
        }
    }
}
