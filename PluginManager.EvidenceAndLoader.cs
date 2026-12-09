using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DSHGuard;

public static partial class PluginManager
{
    // ══════════ 加载器标识的落盘缓存 ══════════
    // 取 id 要靠 `dsh --dump-config`（子进程），它会因为工作目录/网络/超时而失败；
    // 失败时若没有兜底，界面就会变成"所有插件都禁用不了"（现场已发生）。
    // 因此每次成功都落盘一份缓存，失败时用上次的映射顶着，并在界面注明。
    /// <summary>自检用：把加载器标识缓存指到临时目录（默认 null = 真实 Config 目录，绝不误写；经 GuardPaths.ConfigDir 走，随 DSHGUARD_DATA_DIR 改根）。</summary>
    internal static string? LoaderIdCacheOverrideForTest;

    private static string LoaderIdCacheFile =>
        LoaderIdCacheOverrideForTest ?? Path.Combine(GuardPaths.ConfigDir, "loader-ids.json");

    /// <summary>自检用：读取默认缓存文件路径（验证它落点在 GuardPaths.ConfigDir，随 DSHGUARD_DATA_DIR 改根）。</summary>
    internal static string LoaderIdCacheFileForTest() => LoaderIdCacheFile;

    /// <summary>把"包名 -> 真实 loader id"写入缓存（失败不抛）。</summary>
    public static void SaveLoaderIdCache(IDictionary<string, string> map)
    {
        try
        {
            if (map == null || map.Count == 0) return;
            string dir = Path.GetDirectoryName(LoaderIdCacheFile)!;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var json = System.Text.Json.JsonSerializer.Serialize(
                new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase),
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            AtomicFile.WriteAllText(LoaderIdCacheFile, json, keepBackup: false);
            Logger.Log($"已缓存 {map.Count} 个加载器标识（供下次读取失败时兜底）");
        }
        catch (Exception ex) { Logger.LogError("PluginManager.SaveLoaderIdCache", ex); }
    }

    /// <summary>读缓存（没有或损坏返回空表）。</summary>
    public static Dictionary<string, string> LoadLoaderIdCache()
    {
        try
        {
            if (!File.Exists(LoaderIdCacheFile)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var got = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(LoaderIdCacheFile));
            return got != null ? new Dictionary<string, string>(got, StringComparer.OrdinalIgnoreCase)
                               : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) { Logger.LogError("PluginManager.LoadLoaderIdCache", ex); return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
    }

    /// <summary>
    /// 取 id 的来源判定（纯函数，便于自检）：dump 跑通且输出里确实有 `- id:` -> 用 dump 里的权威映射；
    /// 否则退回上次落盘的缓存（<c>FromCache=true</c>）；两边都没有 -> 空表（调用方必须如实报告，不能假装有）。
    ///
    /// 这条兜底为什么必须在：当清单已登记但本地未安装时，dump 命令会整体失败
    /// （退出码 1、stdout 为空、stderr 输出 cannot resolve profile bundle "包名"），
    /// 此时无法读取任何 id -> 若没有缓存作为兜底数据源，界面将退化为"所有插件都无法禁用"（现场已发生）。
    /// </summary>
    public static (Dictionary<string, string> Ids, bool FromCache, int ByNameCount) ResolveLoaderIds(
        bool dumpOk, string? dumpOutput, IDictionary<string, string>? cached)
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (dumpOk && (dumpOutput ?? "").IndexOf("- id:", StringComparison.Ordinal) >= 0)
        {
            var ids = ParseLoaderIds(dumpOutput!);
            // 权威映射：dump 里 `- id: X` 紧跟的 `name: '包名'` 才是"包名->真实 id"
            byName = ParseLoaderIdNames(dumpOutput);
            foreach (var kv in byName) ids[kv.Key] = kv.Value;
            if (ids.Count > 0) return (ids, false, byName.Count);
            // dump 跑通却一条都解析不出 -> 与"拿不到"等价，继续往下走缓存
        }

        var fallback = cached == null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(cached, StringComparer.OrdinalIgnoreCase);
        return (fallback, fallback.Count > 0, byName.Count);
    }

    /// <summary>自检用：把 patch 文件指到临时目录（默认 null = 真实 profile，绝不误写）。</summary>

    // ══════════════ 桌面版 loader id：从插件包自带的补丁文件里读 ══════════════
    //
    // 【现场背景 2026-10-24】桌面版 CLI 拒绝对 desktop profile 跑 --dump-config，
    // 于是桌面版永远拿不到 loader id，「禁用」全部失败（弹"无法读取内部标识"，
    // 建议点刷新也没用——刷新同样不读）。而桌面版的 bundle 层是**每个插件包自己
    // 带一份 cordis.patch.yml**（profile 根的 cordis.yml 是空列表，由各包的补丁
    // 合成），里面的 `- insert:` 条目就写着这个包挂载的每一行 row id：
    //   dsh-ops 包        -> dsh-ops-shell / dsh-ops-file / …（多行组件）
    //   @nanmicoder/…包   -> agent-teams（单行）
    // 这份文件按包自己的声明定位（package.json 的 dsh.bundle.patch；无声明再退回包根
    // cordis.patch.yml），纯磁盘可读 —— 不用求 CLI。

    /// <summary>
    /// 读插件包补丁文件里 <c>- insert:</c> 块内的全部 row id（纯磁盘，不联网、不抛）。
    /// 补丁文件定位（<see cref="ResolveBundlePatchFile"/>）：优先包自己 <c>package.json</c> 声明的
    /// <c>dsh.bundle.patch</c>（现场实测：billion-context 声明 <c>./dsh.bundle.patch.yml</c>、
    /// cc-safety-net 声明 <c>./dist/deepseek-harness/cordis.patch.yml</c>，真实 row id 都在里面，
    /// 只看根部文件读不到）；无声明/声明不可用再退回根部 <c>cordis.patch.yml</c>（传统布局，
    /// dsh-ops 等既如此）。文件不存在 / 读不了 / 没有 insert 块 ⇒ 空表。只收 insert 块内的 id：
    /// 包自己的补丁也可能给别的组件写顶层覆盖，那些 id 不属于这个包，收进来会把禁用面扩大。
    /// </summary>
    public static List<string> DesktopBundleRowIds(string? profileDir, string? packageName)
    {
        var ids = new List<string>();
        try
        {
            string root = (profileDir ?? "").Trim();
            string pkg = (packageName ?? "").Trim();
            if (root.Length == 0 || !IsValidPackageName(pkg)) return ids;
            string file = ResolveBundlePatchFile(Path.Combine(root, "node_modules", pkg.Replace('/', Path.DirectorySeparatorChar)));
            if (file.Length == 0) return ids;

            // 行级解析（项目零依赖、不引 YAML 库，与 IdFromLine 同一套约定）：
            //   `- insert:` 行（任意缩进）开启一个块，记下它的缩进；
            //   块内收集缩进更深的 `- id: X` 行；遇到缩进不深于块头的非空行即块结束
            //   （下一行若是新的 insert 会重新开块，同级连续多个 insert 块都能吃到）。
            var lines = File.ReadAllLines(file);
            int insertIndent = -1;
            foreach (var raw in lines)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                int indent = raw.Length - raw.TrimStart().Length;
                string t = raw.TrimStart();
                if (t.StartsWith("- insert:", StringComparison.Ordinal))
                {
                    insertIndent = indent;
                    continue;
                }
                if (insertIndent < 0) continue;
                if (indent <= insertIndent)
                {
                    insertIndent = -1;              // 块结束了，回到“块外”状态
                    continue;
                }
                var id = IdFromLine(raw);
                if (id != null && id.Length > 0 && !ids.Contains(id)) ids.Add(id);
            }
            return ids;
        }
        catch (Exception ex) { Logger.LogError("PluginManager.DesktopBundleRowIds", ex); return ids; }
    }

    /// <summary>
    /// 定位插件包的补丁文件（唯一入口，自检可注入包目录直接验）：
    /// ① 包 <c>package.json</c> 的 <c>dsh → bundle → patch</c> 声明（字符串，包内相对路径）——
    ///    规范化后必须仍落在包目录里且文件存在，越界（<c>../</c>、绝对路径、盘符）一律拒；
    /// ② 无声明 / 声明越界 / 声明的文件不存在 ⇒ 退回根部 <c>cordis.patch.yml</c>（存在才算）。
    /// 两样都没有 ⇒ 空串。声明是包自带的，但按外部输入对待：只拒绝、不清洗。
    /// </summary>
    internal static string ResolveBundlePatchFile(string pkgDir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(pkgDir)) return "";
            string rootFull = Path.GetFullPath(pkgDir.Trim());

            string declared = "";
            try
            {
                string manifest = Path.Combine(rootFull, "package.json");
                if (File.Exists(manifest))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
                    if (doc.RootElement.TryGetProperty("dsh", out var dsh) && dsh.ValueKind == JsonValueKind.Object &&
                        dsh.TryGetProperty("bundle", out var bundle) && bundle.ValueKind == JsonValueKind.Object &&
                        bundle.TryGetProperty("patch", out var patch) && patch.ValueKind == JsonValueKind.String)
                        declared = (patch.GetString() ?? "").Trim();
                }
            }
            catch (Exception ex) { Logger.LogError("PluginManager.ResolveBundlePatchFile(manifest)", ex); }
            // 包内 package.json 读不出/解析失败按“无声明”处理，走传统根部文件，不让一个脏包挡住禁用。

            if (declared.Length > 0)
            {
                // 声明必须是**包内相对路径**（_06 复核 P2）：绝对路径（盘符 / UNC / 前导分隔符）
                // 一律拒 —— 哪怕它恰好指向包目录里面的真实文件。只靠“归一化后仍在包内”的包含
                // 检查拦不住这种写法，与“绝对路径一律拒”的口径不一致。拒了就走下面的传统根部文件。
                string normalized = declared.Replace('/', Path.DirectorySeparatorChar);
                if (Path.IsPathRooted(normalized))
                {
                    Logger.NoteDiagnosis($"插件包补丁声明是绝对路径，已拒绝并退回包根 cordis.patch.yml：{declared}");
                }
                else
                {
                    string combined = Path.GetFullPath(Path.Combine(rootFull, normalized));
                    if (combined.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(combined))
                        return combined;
                }
            }

            string legacy = Path.Combine(rootFull, "cordis.patch.yml");
            return File.Exists(legacy) ? legacy : "";
        }
        catch (Exception ex) { Logger.LogError("PluginManager.ResolveBundlePatchFile", ex); return ""; }
    }

    /// <summary>
    /// 批量版：包名 -> 该包第一个 row id（供 <c>_loaderIds</c> 贴回卡片用；没有补丁文件的包不入表）。
    /// 第一个 id 即主 row：单 row 插件（绝大多数第三方包）就是它唯一的 id；
    /// 多 row 插件（如 dsh-ops）禁用时会由 <see cref="DisableTargetIds"/> 补齐全部 row。
    /// </summary>
    public static Dictionary<string, string> LoadDesktopLoaderIds(string? profileDir, IEnumerable<string?> packageNames)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var name in packageNames)
            {
                string n = (name ?? "").Trim();
                if (n.Length == 0 || map.ContainsKey(n)) continue;
                string first = DesktopBundleRowIds(profileDir, n).FirstOrDefault() ?? "";
                if (first.Length > 0) map[n] = first;
            }
        }
        catch (Exception ex) { Logger.LogError("PluginManager.LoadDesktopLoaderIds", ex); }
        return map;
    }

    /// <summary>
    /// 「禁用这个插件」该往补丁层写哪些 id（唯一入口，单个/批量共用）：
    /// <list type="number">
    /// <item>桌面版：包自带补丁文件里的全部 row id（多 row 插件逐行写，禁得干净）；</item>
    /// <item>已有 loader id（dump 表 / 桌面版已贴回的主 row）：单 id；</item>
    /// <item>桌面版两样都拿不到：按包名写（界面确认框就是这么承诺的；桌面引擎支持
    ///   name 限定的覆盖匹配，若个别包不生效，结果文案里如实说明）；</item>
    /// <item>Web 端拿不到 id：空表 —— Web 按 id 匹配、包名写入不生效（现场已验证），必须拒写。</item>
    /// </list>
    /// </summary>
    public static List<string> DisableTargetIds(Plugin? p, string? profileDir)
    {
        var ids = new List<string>();
        try
        {
            bool desktop = !string.IsNullOrWhiteSpace(profileDir);
            if (desktop && p != null)
            {
                foreach (var row in DesktopBundleRowIds(profileDir, p.Name))
                    if (!ids.Contains(row)) ids.Add(row);
            }
            string primary = p == null ? "" : LoaderIdFor(p);
            if (primary.Length > 0 && !ids.Any(x => x.Equals(primary, StringComparison.OrdinalIgnoreCase)))
                ids.Insert(0, primary);
            if (ids.Count == 0 && desktop && p != null && p.Name.Trim().Length > 0)
                ids.Add(p.Name.Trim());
            return ids;
        }
        catch (Exception ex) { Logger.LogError("PluginManager.DisableTargetIds", ex); return ids; }
    }


    /// <summary>
    /// 从 `dsh --dump-config` 输出里解析权威的"包名 -> loader id"映射。
    /// 输出形如：
    ///     - id: modsearch
    ///       name: '@liustack/modsearch'
    /// 必须用这里的 name 行来对号入座 —— 现场证明 id 无法从包名推导
    /// （`@liustack/modsearch` 的真实 id 就是 `modsearch`，按 scope-name 猜会得到 `liustack-modsearch` -> DSH 报 entry not found）。
    /// </summary>
    public static Dictionary<string, string> ParseLoaderIdNames(string? dump)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string? lastId = null;
            foreach (var raw in (dump ?? "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("- id:", StringComparison.Ordinal))
                {
                    lastId = NormalizeId(line.Substring("- id:".Length).Trim());
                    continue;
                }
                if (lastId != null && line.StartsWith("name:", StringComparison.Ordinal))
                {
                    string nm = line.Substring("name:".Length).Trim().Trim('\'', '"');
                    if (nm.Length > 0 && lastId.Length > 0) map[nm] = lastId;
                    lastId = null;
                }
            }
        }
        catch (Exception ex) { Logger.LogError("PluginManager.ParseLoaderIdNames", ex); }
        return map;
    }

    /// <summary>
    /// 从 dsh 的 stderr 中识别"插件清单已登记、机器上却未安装"的那个包名。
    ///
    /// 现场原文（本机实测：`npx --yes @deepseek-ai/dsh@0.1.5-rc.2 --profile web --dump-config`
    /// 直接崩、退出码 1、stdout 为空）：
    ///   Error: dsh: cannot resolve profile bundle "@furongjun1999/dsh-memory" from the dsh installation or
    ///   &lt;profileDir&gt;; run 'dsh plugin --profile web install' if its dependency is not installed
    /// 这句来自 dsh-app-boot 的 resolveBundleDir（包名经 JSON.stringify -> 一定是双引号；
    /// 单引号一并识别，以防后续版本改为手写引号）。dump 一旦如此失败，整份配置都无法读取 ->
    /// 所有插件均无法取得 id -> 界面出现"全部无法禁用"（现场根因）。
    /// 识别包名的用途：① 依照 dsh 自身的提示补装一次；② 补装失败时将是哪个包写入界面与弹窗。
    ///
    /// 只认"包名被引号包着"这一种形态：dsh 各版本的模板都带引号，放宽成"短语后随便取一个词"
    /// 会把 "cannot resolve profile bundle from …" 里的 from 当成包名（假阳性）。
    /// 认不出返回空串（纯函数，便于自检）。
    /// </summary>
    public static string ParseUnresolvedBundle(string? stderrText)
    {
        try
        {
            string s = stderrText ?? "";
            if (s.Length == 0) return "";

            var m = Regex.Match(s, @"cannot\s+resolve\s+profile\s+bundle\s*[""']([^""'\r\n]{1,214})[""']");
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }
        catch (Exception ex) { Logger.LogError("PluginManager.ParseUnresolvedBundle", ex); return ""; }
    }

}
