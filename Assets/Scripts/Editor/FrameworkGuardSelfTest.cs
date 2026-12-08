using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Sword.Editor
{
    /// <summary>
    /// 阶段 3-1/3-2 架构门禁自检（2026-12-02）：程序集边界 + 时间权威 + 编辑地图登记。
    /// 只读检查，不创建/修改任何资产、场景、Prefab。
    /// 覆盖：
    /// 1. Sword.Core.asmdef references 必须为空（Core 是叶子依赖）。
    /// 2. Sword.UI.asmdef references 只能是 Sword.Core（UI 不得直连 Presentation/Editor）。
    /// 3. Core/**/*.cs 不得出现 Sword.Presentation / Sword.UI / using UnityEditor。
    /// 4. Time.timeScale 只允许在 Core/TimeSystem.cs 写入（时间唯一权威）。
    /// 5. EditMapCatalog：title 非空且唯一、Asset 条目 assetRef 非空、关键资产已登记。
    /// </summary>
    public static class FrameworkGuardSelfTest
    {
        private const string Tag = "[SWORD 架构门禁]";

        private const string CoreAsmdefPath = "Assets/Scripts/Core/Sword.Core.asmdef";
        private const string UIAsmdefPath = "Assets/Scripts/UI/Sword.UI.asmdef";
        private const string CoreSourceDir = "Assets/Scripts/Core";
        private const string TimeScaleOwnerPath = "Assets/Scripts/Core/TimeSystem.cs";

        private const string CoreAssemblyName = "Sword.Core";
        private const string PresentationAssemblyName = "Sword.Presentation";
        private const string UIAssemblyName = "Sword.UI";
        private const string EditorAssemblyName = "Sword.Editor";

        /// <summary>
        /// 关键资产：必须能在 EditMapCatalog 中找到（按 assetRef 的实际路径匹配）。
        /// 只断言这一小批「交付必须可达」的入口，不做全量 Assets 扫描（未登记的历史资产不算失败）。
        /// </summary>
        private static readonly string[] RequiredEditMapAssets =
        {
            "Assets/Data/VFX/VFXConfig.asset",
            "Assets/Data/Characters/CharacterCatalog.asset",
            "Assets/Data/Levels/LevelCatalog.asset",
            "Assets/Data/LoadoutCatalog.asset",
            "Assets/Data/Skills/SlashHookRegistry.asset",
            "Assets/Data/Levels/Campaign_Arena_Encounter.asset",
            "Assets/Prefabs/Levels/Campaign_Arena_Layout.prefab",
            "Assets/Prefabs/Levels/Campaign_Test_Layout.prefab",
        };

        private static int pass, fail;

        [MenuItem("Tools/SWORD/架构门禁自检")]
        public static void RunMenu() => RunBatch();

        public static void RunBatchAndExit() => EditorApplication.Exit(RunBatch() ? 0 : 1);

        public static bool RunBatch()
        {
            pass = 0; fail = 0;
            try
            {
                CheckCoreAsmdef();
                CheckUIAsmdef();
                CheckCoreForbiddenReferences();
                CheckTimeScaleOwnership();
                CheckEditMap();
            }
            catch (Exception e)
            {
                fail++;
                Debug.LogError(Tag + " 异常：" + e);
            }
            Debug.Log($"{Tag} 通过 {pass} / 失败 {fail}");
            return fail == 0;
        }

        // ================================ 1/2 程序集边界 ================================

        private static void CheckCoreAsmdef()
        {
            List<string> refs = ReadAsmdefReferences(CoreAsmdefPath);
            if (refs == null)
            {
                Fail("Core asmdef 存在且 references 为空", new[] { CoreAsmdefPath + " 未找到" });
                return;
            }
            CheckWithDetails(refs.Count == 0,
                "Core asmdef references 为空",
                refs.Select(r => "不应引用：" + r).ToList());
        }

        private static void CheckUIAsmdef()
        {
            List<string> refs = ReadAsmdefReferences(UIAsmdefPath);
            if (refs == null)
            {
                Fail("UI asmdef 存在且只引用 Sword.Core", new[] { UIAsmdefPath + " 未找到" });
                return;
            }

            var details = new List<string>();
            bool hasCore = false;
            foreach (string r in refs)
            {
                if (r == CoreAssemblyName) { hasCore = true; continue; }
                if (r == PresentationAssemblyName) details.Add("不应引用 Presentation（UI 走 Core 契约）");
                else if (r == EditorAssemblyName) details.Add("不应引用 Editor（运行时程序集）");
                else details.Add("不应引用：" + r);
            }
            if (!hasCore) details.Add("缺少引用：" + CoreAssemblyName);

            CheckWithDetails(details.Count == 0 && refs.Count == 1, "UI asmdef references 仅 Sword.Core", details);
        }

        // ================================ 3 Core 依赖倒置 ================================

        private static void CheckCoreForbiddenReferences()
        {
            string dir = Abs(CoreSourceDir);
            if (!Directory.Exists(dir))
            {
                Fail("Core 源码目录存在", new[] { CoreSourceDir + " 不存在" });
                return;
            }

            string[] files = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            var offenders = new List<string>();

            foreach (string file in files)
            {
                string code = StripCommentsAndStrings(SafeRead(file));
                string rel = ToAssetPath(file);

                if (Regex.IsMatch(code, @"Sword\.Presentation")) offenders.Add(rel + " → Sword.Presentation");
                if (Regex.IsMatch(code, @"Sword\.UI(?!\w)")) offenders.Add(rel + " → Sword.UI");
                if (Regex.IsMatch(code, @"^\s*using\s+UnityEditor\s*;", RegexOptions.Multiline))
                    offenders.Add(rel + " → using UnityEditor");
            }

            CheckWithDetails(offenders.Count == 0,
                "Core 不引用 Presentation/UI/UnityEditor",
                offenders);
        }

        // ================================ 4 时间唯一权威 ================================

        private static void CheckTimeScaleOwnership()
        {
            string assetsDir = Application.dataPath;
            if (!Directory.Exists(assetsDir))
            {
                Fail("Assets 目录存在", new[] { assetsDir + " 不存在" });
                return;
            }

            string[] files = Directory.GetFiles(assetsDir, "*.cs", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            var offenders = new List<string>();

            foreach (string file in files)
            {
                string rel = ToAssetPath(file);
                if (string.Equals(rel, TimeScaleOwnerPath, StringComparison.OrdinalIgnoreCase)) continue;

                string code = StripCommentsAndStrings(SafeRead(file));
                if (Regex.IsMatch(code, @"Time\.timeScale\s*=")) offenders.Add(rel);
            }

            CheckWithDetails(offenders.Count == 0,
                "Time.timeScale 只在 " + TimeScaleOwnerPath + " 写入",
                offenders.Select(p => p + " 写了 Time.timeScale").ToList());
        }

        // ================================ 5 编辑地图登记 ================================

        private static void CheckEditMap()
        {
            EditMapCatalog catalog = AssetDatabase.LoadAssetAtPath<EditMapCatalog>(EditMapCatalog.AssetPath);
            if (catalog == null)
            {
                Fail("EditMapCatalog 可加载", new[] { EditMapCatalog.AssetPath + " 加载失败" });
                return;
            }

            var badTitles = new List<string>();
            var emptyRefs = new List<string>();
            var registeredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            int entryCount = 0;

            foreach (EditMapModule module in catalog.modules)
            {
                if (module == null) continue;
                string moduleName = string.IsNullOrEmpty(module.moduleName) ? "(未命名模块)" : module.moduleName;

                foreach (EditMapEntry entry in module.entries)
                {
                    if (entry == null) continue;
                    entryCount++;

                    string title = entry.title == null ? "" : entry.title.Trim();
                    if (title.Length == 0)
                    {
                        badTitles.Add("模块「" + moduleName + "」存在空 title");
                    }
                    else if (seen.TryGetValue(title, out string firstModule))
                    {
                        badTitles.Add("重复 title「" + title + "」（" + firstModule + " / " + moduleName + "）");
                    }
                    else
                    {
                        seen[title] = moduleName;
                    }

                    if (entry.kind != EditMapEntryKind.Asset) continue;

                    if (entry.assetRef == null)
                    {
                        emptyRefs.Add("模块「" + moduleName + "」条目「" + (title.Length == 0 ? "(空 title)" : title) + "」assetRef 为空");
                        continue;
                    }

                    string path = AssetDatabase.GetAssetPath(entry.assetRef);
                    if (!string.IsNullOrEmpty(path)) registeredPaths.Add(NormalizePath(path));
                }
            }

            CheckWithDetails(entryCount > 0 && badTitles.Count == 0,
                "EditMap title 非空且不重复",
                entryCount > 0 ? badTitles : new List<string> { "EditMapCatalog 没有任何条目" });

            CheckWithDetails(emptyRefs.Count == 0,
                "EditMap Asset 条目 assetRef 非空",
                emptyRefs);

            var notRegistered = RequiredEditMapAssets
                .Where(p => !registeredPaths.Contains(NormalizePath(p)))
                .ToList();
            CheckWithDetails(notRegistered.Count == 0,
                "关键资产已登记 EditMap",
                notRegistered.Select(p => p + " 未登记").ToList());
        }

        // ================================ 基础工具 ================================

        private static void Check(bool ok, string name)
        {
            if (ok) { pass++; return; }
            fail++;
            Debug.LogError(Tag + " 失败：" + name);
        }

        private static void CheckWithDetails(bool ok, string name, ICollection<string> details)
        {
            if (ok) { pass++; return; }
            Fail(name, details);
        }

        private static void Fail(string name, IEnumerable<string> details)
        {
            fail++;
            var sb = new StringBuilder();
            sb.Append(Tag).Append(" 失败：").Append(name);
            if (details != null)
                foreach (string d in details)
                    if (!string.IsNullOrEmpty(d)) sb.Append('\n').Append("  - ").Append(d);
            Debug.LogError(sb.ToString());
        }

        private static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        private static string Abs(string assetPath) =>
            Path.Combine(ProjectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));

        private static string NormalizePath(string path) => path == null ? "" : path.Replace('\\', '/');

        private static string ToAssetPath(string fullPath)
        {
            string p = NormalizePath(fullPath);
            string root = NormalizePath(ProjectRoot).TrimEnd('/') + "/";
            return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p.Substring(root.Length) : p;
        }

        private static string SafeRead(string path)
        {
            try { return File.ReadAllText(path); }
            catch (Exception e) { Debug.LogWarning(Tag + " 读取失败：" + path + " → " + e.Message); return string.Empty; }
        }

        /// <summary>
        /// 手写 JSON 提取 references 数组（不依赖外部库）：定位 "references" 后的第一个 [...]，
        /// 取其中所有双引号字符串。asmdef 里该数组只有字符串元素，够用。
        /// </summary>
        private static List<string> ReadAsmdefReferences(string assetPath)
        {
            string full = Abs(assetPath);
            if (!File.Exists(full)) return null;

            string json = File.ReadAllText(full);
            int key = json.IndexOf("\"references\"", StringComparison.Ordinal);
            if (key < 0) return new List<string>();

            int open = json.IndexOf('[', key);
            if (open < 0) return new List<string>();

            int close = json.IndexOf(']', open);
            if (close < 0) return new List<string>();

            string body = json.Substring(open + 1, close - open - 1);
            var refs = new List<string>();
            foreach (Match m in Regex.Matches(body, "\"([^\"]*)\""))
                refs.Add(m.Groups[1].Value);
            return refs;
        }

        /// <summary>
        /// 去掉注释与字符串字面量，避免文档注释/日志文本造成误报
        /// （例如 ShatterVisualServices 的 &lt;c&gt;Sword.Presentation.ShatterVisualFactory&lt;/c&gt; 说明）。
        /// 处理 //、/* */、普通字符串、逐字字符串 @"..."、字符字面量。
        /// </summary>
        private static string StripCommentsAndStrings(string src)
        {
            if (string.IsNullOrEmpty(src)) return string.Empty;

            var sb = new StringBuilder(src.Length);
            int i = 0, n = src.Length;

            while (i < n)
            {
                char c = src[i];
                char next = i + 1 < n ? src[i + 1] : '\0';

                if (c == '/' && next == '/')
                {
                    i += 2;
                    while (i < n && src[i] != '\n') i++;
                    continue;
                }

                if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i < n && !(src[i] == '*' && i + 1 < n && src[i + 1] == '/')) i++;
                    i = Math.Min(n, i + 2);
                    sb.Append(' ');
                    continue;
                }

                if (c == '@' && next == '"')
                {
                    i += 2;
                    while (i < n)
                    {
                        if (src[i] == '"')
                        {
                            if (i + 1 < n && src[i + 1] == '"') { i += 2; continue; }
                            i++;
                            break;
                        }
                        if (src[i] == '\n') sb.Append('\n');
                        i++;
                    }
                    sb.Append(' ');
                    continue;
                }

                if (c == '"')
                {
                    i++;
                    while (i < n)
                    {
                        if (src[i] == '\\') { i += 2; continue; }
                        if (src[i] == '"') { i++; break; }
                        if (src[i] == '\n') break;
                        i++;
                    }
                    sb.Append(' ');
                    continue;
                }

                if (c == '\'')
                {
                    i++;
                    while (i < n)
                    {
                        if (src[i] == '\\') { i += 2; continue; }
                        if (src[i] == '\'') { i++; break; }
                        if (src[i] == '\n') break;
                        i++;
                    }
                    sb.Append(' ');
                    continue;
                }

                sb.Append(c);
                i++;
            }

            return sb.ToString();
        }
    }
}
