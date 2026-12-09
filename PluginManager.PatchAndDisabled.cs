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
    public static void RefreshDisabledFlags(IEnumerable<Plugin> plugins, string? profileDir)
    {
        var disabled = ReadDisabledIds(profileDir);
        foreach (var p in plugins)
            p.Disabled = IsDisabledNow(p, disabled, profileDir);
    }

    /// <summary>
    /// 「这个插件此刻是不是停用状态」的唯一判据 —— 读侧必须和写侧同口径。
    ///
    /// 三个 id 都认，缺一不可：
    ///   · 包名：历史记录里有用包名写过的块（桌面版「包内无补丁行」时也按包名兜底写）；
    ///   · loader id：Web 侧 dump 表口径，空目录/空串一律当没有；
    ///   · 桌面版包自带补丁里的**行 id**：<see cref="Disable"/> / <see cref="Enable"/> 写的
    ///     就是这些 id（见 <see cref="DisableTargetIds"/>）。只认前两个的话，任何「行 id ≠ 包名」
    ///     的桌面版组件都会读成「已启用」——现场实测 dsh-genui 正是如此：patch 里明明写着
    ///     `- id: "genui"` + `disabled: true`，勾选框却一直显示勾上。
    ///     这正是「点了没有任何反应」的根因：写入成功了，回读说没变，界面又把乐观更新撤回去。
    ///
    /// 行 id 用「任意一个命中即算停用」（Any），与 <see cref="Enable"/> 的匹配口径一致；
    /// 多行组件禁了一半也算停用（点一下就是把它整个打开，Enable 会把匹配的块全删掉）。
    /// </summary>
    public static bool IsDisabledNow(Plugin? p, ISet<string> disabled, string? profileDir)
    {
        try
        {
            if (p == null || disabled == null || disabled.Count == 0) return false;

            if (disabled.Contains(p.Name)) return true;
            if (!string.IsNullOrWhiteSpace(p.LoaderId) && disabled.Contains(p.LoaderId!)) return true;
            if (string.IsNullOrWhiteSpace(profileDir)) return false;

            foreach (string row in DesktopBundleRowIds(profileDir, p.Name))
                if (disabled.Contains(row)) return true;

            return false;
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.IsDisabledNow", ex);
            return false;
        }
    }

    // ══════════════ 「是否已禁用」以引擎自己的视图为准（纯函数，便于自检） ══════════════
    //
    // 【现场 bug】用户将 dsh-client-auto-continue 禁用（用于验证禁用是否真正生效），随后在网页/插件市场
    // 将其重新启用 —— 返回守护壳后，卡片仍显示已禁用、按钮仍为「启用插件」。
    //
    // 根因是"两边各记各的"：
    //   · 守护壳这一侧读的是 cordis.patch.yml 里的禁用记录（ReadDisabledIds）；
    //   · 网页/市场那一侧走的是它自己的开关，它并不把结果写回 patch 文件。
    // 于是 patch 中那条 `- id: "auto-continue" / disabled: true` 始终保留，
    // 而引擎早就把它启用了 -> 壳与引擎天然会不同步。
    // 本机 patch 文件原文（…\.dsh\profiles\web\cordis.patch.yml 尾部）：
    //   # DSHGuard 于 2026-09-16 00:33:51 禁用（备份 cordis.patch.yml.bak-20260916-003351）
    //   - id: "auto-continue"
    //     disabled: true
    //
    // 唯一的权威事实在引擎自己的视图里：守护壳为了取加载器标识本来就会跑一次
    // `--dump-config`，那份输出的每个条目都带 `name:`，被禁用的还带 `disabled: true` ——
    // 也就是说同一次输出里就能拿到"哪些插件此刻实际处于禁用状态"。
    // 本机实测输出片段（Logs\异常-20260916-122458.log，退出码=0，头尾各留了一段）：
    //   stdout 头尾：# == @deepseek-ai/dsh-base
    //   - id: timer
    //     name: '@deepseek-ai/cordis-plugin-timer'
    //   - id: hmr
    //     name: '@deepseek-ai/cordis-plugin-hmr'
    //     disabled: true
    //     config:
    //       root:
    //         - .
    //   - id: llm
    //     name: '@
    // 所以下面这一层把"引擎视图"当成唯一事实来源，patch 记录只在拿不到引擎视图时降级使用。

    /// <summary>
    /// 把 <c>disabled:</c> 这一行的值判成"确实禁用了"（纯函数）。只认字面量 true：
    ///   · <c>disabled: true</c> / <c>disabled: 'true'</c> / <c>disabled: "true"</c> -> true
    ///   · <c>disabled: true  # 说明</c> -> true（行尾注释先剥掉）
    ///   · <c>disabled: !!js …</c>          -> false（YAML 标签表达式，值不是字面量 true；
    ///                                        本程序不解析 JS，宁可不判定，也不能把它当成"已禁用"）
    ///   · <c>disabled: false</c> / 空 / 其它 -> false
    ///
    /// 两个"必须这么写"的细节（真机自检抓出来的，不是理论推测）：
    ///   ① 先 <see cref="StripInlineComment"/> 再判 —— 否则 `disabled: true  # …` 会判成 false
    ///      （本程序自己写入 patch 的行即带行尾注释，dump 中也可能带）；
    ///   ② 剥完注释后两边都要 <c>Trim()</c> —— 调用方可能传带缩进的整行（自检就是这么调的），
    ///      只按 <c>StartsWith("disabled:")</c> 判会把带缩进的整行判成 false。
    /// </summary>
    public static bool IsDisabledTrue(string? line)
    {
        string rest = StripInlineComment(line ?? "").Trim();
        if (!rest.StartsWith("disabled:", StringComparison.Ordinal)) return false;
        string v = rest.Substring("disabled:".Length).Trim().Trim('\'', '"');
        return v.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 去掉行尾的 <c># 注释</c>（纯函数）：注释起点必须是"行首或前面是空白"的 <c>#</c>，
    /// 且不在引号里 —— 否则 <c>name: '@a/b#next'</c> 这种内嵌 <c>#</c> 会被误当注释截断。
    /// 保留行首缩进：调用方要用它判 YAML 层级，缩进一丢层级就没了。
    /// </summary>
    public static string StripInlineComment(string? line)
    {
        string s = line ?? "";
        bool inSingle = false, inDouble = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\'' && !inDouble) inSingle = !inSingle;
            else if (c == '"' && !inSingle) inDouble = !inDouble;
            else if (c == '#' && !inSingle && !inDouble && (i == 0 || char.IsWhiteSpace(s[i - 1])))
                return s.Substring(0, i);      // 只砍掉注释，缩进原样留在这段里
        }
        return s;
    }

    /// <summary>
    /// 从 <c>dsh --dump-config</c> 的输出里收集引擎视图下确实被禁用的条目标识（纯函数，便于自检）：
    /// 每个 <c>- id: …</c> 条目下，与它同层或更深缩进的 <c>disabled: true</c> 才算数。
    ///
    /// 为什么必须看缩进（沿用本类解析器一贯的谨慎风格）：
    ///   · 只看"最近一个 id 之后出现 disabled: true"就会跨条目串行 ——
    ///     文件末尾/相邻条目里任何一条 <c>disabled: true</c> 都会被算到前面那个 id 头上；
    ///   · 缩进浅于本条目的 <c>disabled:</c> 属于外层（bundle / 分组 / 别的条目），不是它的。
    ///   · <c>disabled: !!js …</c> 是表达式而不是字面量 true -> 一律不算"已禁用"（见 <see cref="IsDisabledTrue"/>）。
    ///
    /// 返回值区分两件不同的事（调用方必须分开对待，不许混成一句"没有禁用项"）：
    ///   · <c>null</c>       —— 这份输出根本不是引擎视图（执行失败 / 为空 / 不含任何 <c>- id:</c> 条目）
    ///                          -> 调用方必须降级到 patch 记录并如实说明；
    ///   · 空集合            —— 是引擎视图，且此刻没有任何插件被禁用（属确定事实，不可与"无法读取"混同）。
    /// </summary>
    public static HashSet<string>? ParseDisabledIds(string? dump)
    {
        try
        {
            string text = dump ?? "";
            if (text.IndexOf("- id:", StringComparison.Ordinal) < 0) return null;   // 不是引擎视图

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool inEntry = false;
            int entryIndent = 0;
            string currentId = "";

            foreach (var raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                string body = StripInlineComment(line).TrimEnd();
                if (body.Trim().Length == 0) continue;

                int indent = body.Length - body.TrimStart().Length;
                string t = body.Trim();

                if (t.StartsWith("- id:", StringComparison.Ordinal))
                {
                    currentId = NormalizeId(t.Substring("- id:".Length).Trim());
                    entryIndent = indent;
                    inEntry = currentId.Length > 0;
                    continue;
                }

                if (!inEntry) continue;
                if (indent < entryIndent) { inEntry = false; continue; }   // 已离开这个条目（更浅的兄弟/外层）

                // 与本条目同层或更深的 disabled: true -> 这条 id 确实被引擎禁用了
                if (IsDisabledTrue(t)) set.Add(currentId);
            }
            return set;
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.ParseDisabledIds", ex);
            return null;      // 解析炸了 = 拿不到引擎视图，绝不假装"没有禁用项"
        }
    }

    /// <summary>
    /// 「引擎视图 vs 本地 patch 记录」的对账结果（纯函数，便于自检）：
    /// <see cref="EngineIds"/> 是引擎说禁用了的、<see cref="PatchIds"/> 是 patch 文件里记着的。
    /// 两边不一致时以引擎为准（见 <see cref="ApplyDisabledFlagsFromEngine"/>），这里只负责把差异说清楚。
    /// </summary>
    public readonly struct DisabledSync
    {
        public bool EngineView { get; }
        /// <summary>引擎说"禁用了"、patch 里却没记（＝网页/市场那边关的，壳必须跟着显示已禁用）。</summary>
        public IReadOnlyList<string> EngineOnly { get; }
        /// <summary>patch 里记着、引擎却说"没禁用"（＝网页/市场那边重新启用了，壳必须跟着显示启用中）。</summary>
        public IReadOnlyList<string> PatchOnly { get; }
        /// <summary>对账覆盖的条数（引擎集合 ∪ patch 集合）。</summary>
        public int Compared { get; }

        public DisabledSync(bool engineView, IReadOnlyList<string> engineOnly,
                            IReadOnlyList<string> patchOnly, int compared)
        {
            EngineView = engineView;
            EngineOnly = engineOnly ?? Array.Empty<string>();
            PatchOnly = patchOnly ?? Array.Empty<string>();
            Compared = compared;
        }

        /// <summary>引擎视图与 patch 记录完全对得上（没有漂移）。</summary>
        public bool InSync => EngineOnly.Count == 0 && PatchOnly.Count == 0;
        /// <summary>有没有漂移（有 -> 事件栏会报一条"已按引擎同步"）。</summary>
        public bool Drifted => !InSync;
        /// <summary>
        /// 这次实际调整了几项（两个方向之和）。事件栏只报这个数字、不列名字 ——
        /// 名字（哪几个、各是什么方向）走 <c>Logger.NoteDiagnosis</c> 落盘留证。
        /// </summary>
        public int AdjustedCount => EngineOnly.Count + PatchOnly.Count;
    }

    /// <summary>
    /// 把「引擎视图里的禁用标识」与「patch 文件里的禁用记录」对一次账（纯函数，不写盘）。
    /// <paramref name="engineIds"/> 为 null 表示"没拿到引擎视图" -> <c>EngineView=false</c>、
    /// 两个差异列表都为空（这时谈"漂移"没有意义，调用方该说的是"当前状态来自本地记录"）。
    /// </summary>
    public static DisabledSync CompareEngineToPatch(IEnumerable<string>? engineIds, IEnumerable<string>? patchIds)
        => CompareEngineToPatch(engineIds, patchIds, null);

    /// <summary>
    /// 同上，但只对账我们管的插件（<paramref name="managedAliases"/>，见
    /// <see cref="ManagedPluginAliases"/>）：引擎自带条目（<c>@deepseek-ai/*</c> 之类不在
    /// profile 清单里的）不参与比对、也不进差异列表。
    ///
    /// 为什么必须加这一层（现场反馈）：引擎基座自己会禁用一批内部插件（<c>hmr</c>、
    /// <c>compaction-basic</c>、<c>command-compact</c>、<c>plan-mode</c>、<c>tool-bash</c>、
    /// <c>tool-fs</c>、<c>mnemon-strategy-*</c> …），patch 里当然没有它们的记录 -> 全被算成
    /// "引擎独有"的漂移，事件栏每次刷新都占满内部标识，既产生冗余信息，又向普通用户暴露内部实现。
    /// <paramref name="managedAliases"/> 为 null -> 不做过滤（与单参数重载同行为，老自检不许回归）。
    /// </summary>
    public static DisabledSync CompareEngineToPatch(IEnumerable<string>? engineIds, IEnumerable<string>? patchIds,
                                                   ISet<string>? managedAliases)
    {
        var eng = new HashSet<string>(
            (engineIds ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
        var pat = new HashSet<string>(
            (patchIds ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);

        bool engineView = engineIds != null;
        if (!engineView) return new DisabledSync(false, Array.Empty<string>(), Array.Empty<string>(), 0);

        // 「我们管的」＝ 清单里登记的包名 ∪ 它们的 loader id。两边都认：
        // patch 记录按 loader id 写、引擎视图里也是 id，而清单里是包名。
        if (managedAliases != null)
        {
            eng.RemoveWhere(s => !managedAliases.Contains(s));
            pat.RemoveWhere(s => !managedAliases.Contains(s));
        }

        var engineOnly = eng.Except(pat, StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        var patchOnly = pat.Except(eng, StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        return new DisabledSync(true, engineOnly, patchOnly, eng.Union(pat, StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <summary>
    /// 「我们管的插件」的全部别名（包名 + loader id）——漂移比对的白名单（纯函数，便于自检）：
    /// 取自 profile 清单（<c>package.json</c> 的 <c>dependencies</c>）里登记的每个包，
    /// 加上它当前已知的 loader id（<c>cordis:group</c> 这类分组条目没有可是无所谓）。
    ///
    /// 引擎自带条目（不在清单里的 <c>@deepseek-ai/*</c>）自然不在这个集合里 -> 一律不参与比对。
    /// 读不成清单（文件不在/不是合法 JSON）-> 返回空集合，调用方据此一条比对都不做
    /// （宁可本轮不报告，也不使用兜底数据，避免产生误导信息）。
    /// </summary>
    public static ISet<string> ManagedPluginAliases(IEnumerable<Plugin>? plugins)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (plugins == null) return set;

            // 清单只读一次（每个插件各调一次 HasDependency 会把 package.json 读 N 遍）
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(PackageFile))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(PackageFile));
                    if (doc.RootElement.TryGetProperty("dependencies", out var deps) &&
                        deps.ValueKind == JsonValueKind.Object)
                        foreach (var d in deps.EnumerateObject()) declared.Add(d.Name);
                }
            }
            catch (Exception ex) { Logger.LogError("PluginManager.ManagedPluginAliases(清单)", ex); }

            // 清单读不成（文件不在 / 不是合法 JSON）-> 返回空集合，调用方据此一条比对都不做。
            if (declared.Count == 0) return set;

            foreach (var p in plugins)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Name)) continue;
                if (!declared.Contains(p.Name.Trim())) continue;      // 不在清单里 = 不是我们管的
                set.Add(p.Name.Trim());
                if (!string.IsNullOrWhiteSpace(p.LoaderId)) set.Add(p.LoaderId!.Trim());
            }
        }
        catch (Exception ex) { Logger.LogError("PluginManager.ManagedPluginAliases", ex); }
        return set;
    }

    /// <summary>
    /// 「状态刷新」事件栏那一句的唯一生成入口（纯函数，便于自检）：只报大概结果、不列名字。
    /// 本程序管理的插件无漂移 -> 返回空串 -> 调用方不产生任何事件（避免冗余信息）。
    /// 细节（哪几个、各是什么方向）不进界面，走 <c>Logger.NoteDiagnosis</c> 落盘。
    /// </summary>
    public static string DriftEventText(int adjusted)
        => adjusted > 0 ? $"插件状态已按引擎同步（{adjusted} 项调整）" : "";

    /// <summary>
    /// 漂移细节的落盘文案（上屏的那句只有数字，名字全在这里）：
    /// <c>patch 记着禁用、引擎说启用</c>（＝网页/市场那边重新开了）与反向各一段。
    /// </summary>
    public static string DriftDetailText(in DisabledSync drift)
    {
        var parts = new List<string>();
        if (drift.EngineOnly.Count > 0)
            parts.Add($"引擎禁用、本地无记录（{drift.EngineOnly.Count} 项）：{string.Join("、", drift.EngineOnly)}");
        if (drift.PatchOnly.Count > 0)
            parts.Add($"本地记着禁用、引擎实为启用（{drift.PatchOnly.Count} 项）：{string.Join("、", drift.PatchOnly)}");
        return parts.Count > 0 ? string.Join("；", parts) : "（无漂移）";
    }

    /// <summary>
    /// 设置每个插件「是否已禁用」的唯一入口（纯函数，便于自检）：按 <paramref name="engineIds"/>
    /// 把标记重设一遍（既设 true 也设回 false —— 只置位不清位，就是现场那个"网页启用了、壳还显示禁用"）。
    ///
    /// <paramref name="engineIds"/>=null（dump 失败 / 输出不是引擎视图）-> 退回
    /// <see cref="PatchDisabledIds"/>（patch 记录口径，= 原有的 <see cref="RefreshDisabledFlags"/> 行为），
    /// 由调用方在事件栏注明"当前状态来自本地记录，可能与引擎不一致"。
    /// </summary>
    /// <returns>本次是按引擎视图判的（true）还是按本地记录降级判的（false）。</returns>
    public static bool ApplyDisabledFlagsFromEngine(IEnumerable<Plugin>? plugins, ISet<string>? engineIds,
                                                   ISet<string>? patchDisabledIds = null)
    {
        try
        {
            if (plugins == null) return engineIds != null;
            var known = engineIds ?? patchDisabledIds ?? ReadDisabledIds(null);
            foreach (var p in plugins)
            {
                if (p == null) continue;
                p.Disabled = known.Contains(p.Name)
                          || (!string.IsNullOrWhiteSpace(p.LoaderId) && known.Contains(p.LoaderId!));
            }
            return engineIds != null;
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.ApplyDisabledFlagsFromEngine", ex);
            return false;
        }
    }

    /// <summary>patch 记录口径的禁用标识（<see cref="ReadDisabledIds"/> 的 ISet 视图，供上面的纯函数注入用）。</summary>
    public static ISet<string> PatchDisabledIds(string? profileDir) => ReadDisabledIds(profileDir);

    /// <summary>
    /// 拿不到引擎视图（dump 失败、走了缓存兜底）时，事件栏必须补的那句人话（纯函数，便于自检）。
    /// 措辞要求：小白看得懂、不出现任何命令行写法。
    ///
    /// 走降级口径时顺带捎上"配置文件结构异常"的告知（<see cref="PatchConfigWarning"/>）：
    /// 这两句是同一个意思 —— 都是"不可完全采信这份状态"的提醒，而且结构异常时 <see cref="ReadDisabledIds"/>
    /// 读到的禁用状态本来就不可信（引擎整份读不了）。只告知、不擅自改写用户文件。
    ///
    /// 注意：刻意只在降级分支拼接：engineView=true 时引擎给的就是权威答案、不需要这句提醒，
    ///   而且这样本函数对"engineView=true"仍然恒为空串（既有断言 `DisabledFallbackNote(true) == ""`
    ///   不会因为某台机器上 patch 文件恰好是坏的而变红 —— 自检不该依赖用户磁盘状态）。
    /// </summary>
    public static string DisabledFallbackNote(bool engineView)
    {
        if (engineView) return "";
        return "当前状态来自本地记录，可能与引擎不一致；点「刷新」可重新核对。" + PatchConfigWarning();
    }

    /// <summary>
    /// 把 id 变成 YAML 安全的双引号标量：`@scope/name` -> `"@scope/name"`。
    ///
    /// 为什么必须加：YAML 里 `@` 与 `` ` `` 是保留指示符，不能作为纯量开头。
    /// 不加引号写出去的 `- id: @a/b` 是非法 YAML，会让整份 cordis.patch.yml 解析失败
    /// （现场已发生：插件被误判为禁用、客户端侧栏与监视台异常）。
    /// </summary>
    public static string QuoteId(string? id)
    {
        string s = (id ?? "").Trim();
        return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    /// <summary>
    /// 读回 id：剥掉外层单/双引号并还原转义。比较与删除一律先过这里，
    /// 于是「历史写入的未加引号记录」与「现在写入的带引号记录」都能认、都能删。
    /// </summary>
    public static string NormalizeId(string? raw)
    {
        string s = (raw ?? "").Trim();
        if (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '\'' && s[^1] == '\'')))
            s = s.Substring(1, s.Length - 2);
        return s.Replace("\\\"", "\"").Replace("\\\\", "\\").Trim();
    }

    /// <summary>从 `- id: xxx` 这一行里取出 id（统一走 NormalizeId，兼容带/不带引号）。</summary>
    public static string? IdFromLine(string? line)
    {
        var t = (line ?? "").Trim();
        if (!t.StartsWith("- id:", StringComparison.Ordinal)) return null;
        return NormalizeId(t.Substring("- id:".Length).Trim());
    }

    /// <summary>YAML 保留指示符：以这些字符开头的纯量必须加引号。</summary>
    private const string YamlReservedStarts = "@`*&!%{[,#>|";

    /// <summary>
    /// 写模板时的引导注释（两处「文件不存在先写模板」共用，避免两处措辞再次漂移）。
    /// 故意只有注释、没有 <c>[]</c>：见 <see cref="ValidatePatchStructure"/>。
    /// 空文档既合法又无害（<c>yaml.load</c> -> null），于是"先写模板再追加"不再有脏中间态：
    /// 追加块本身就以 <c>\n</c> 开头，<c>TrimEnd() + "\n" + block</c> -> 注释与 <c>- id:</c> 仍各占一行。
    /// </summary>
    private const string PatchTemplate =
        "# Your patch layer for this dsh profile, applied after every bundle layer:\n";

    /// <summary>
    /// <c>[]</c> / <c>[ ]</c>（独立成行的空流式序列，即引擎模板里的占位符）。
    /// </summary>
    private static readonly Regex TopLevelFlowListLine = new(@"^\[\s*\]$", RegexOptions.Compiled);

    /// <summary>
    /// 结构校验（本项目零依赖、不引入 YAML 库）：拦住"把块序列追加到 <c>[]</c> 后面"这类整份文件作废的写法。
    ///
    /// 【为什么必须单独有一道】现场事故：patch 文件不存在时先写模板（末行是空流式序列 <c>[]</c>），
    /// 紧接着把块序列追加进去 ->
    /// <code>
    /// # Your patch layer for this dsh profile, applied after every bundle layer:
    /// []
    /// - id: "xxx"
    ///   disabled: true
    /// </code>
    /// 一个文档里出现两个顶层节点（空的 flow sequence + block sequence）-> 引擎用的 YAML 4 方言
    /// 直接抛「expected a single document in the stream」、整份 patch 不生效。用 profile 自带的
    /// <c>yaml@2.9.0</c> 实测：模板+单条=7 个错误、多条=14 个错误，而正文里已有条目时反而合法。
    /// 而 <see cref="ValidatePatchText"/> 只看 <c>- id:</c> 行的引号、会跳过 <c>[]</c> 这一行，
    /// 于是写后校验"通过"、界面回「已禁用」，用户却拿到一个引擎读不了的文件 —— 正是本次要堵的洞。
    ///
    /// 【判据（只看结构，不碰引号/缩进等 <see cref="ValidatePatchText"/> 的口径）】
    ///   ① 顶层（第 0 列）出现 <c>[]</c> / <c>[ ]</c> 之类的空流式序列之后，又出现顶层块序列项 <c>- …</c>；
    ///   ② 顶层出现非空流式集合起头（<c>[1, 2]</c> / <c>{a: 1}</c>）之后，又出现顶层块序列项 ——
    ///      同理属于"同一文档里两个顶层节点"。
    /// 两种都是同一个根因：追加的块序列与已存在的顶层 flow 节点并列，文档只能有一个根。
    ///
    /// 【刻意不做的判定（宁松勿误伤，见自检 47-b/c/d）】
    ///   · 只有注释、没有 <c>[]</c> -> 合法（空白源 <c>yaml.load</c> -> null，是"没有这一层"，不是错误）；
    ///   · <c># []</c> / 单引号/双引号里含 <c>[]</c> / 行尾注释 / 缩进在块里的 <c>[]</c>
    ///     （如 <c>- id: x</c> + 缩进 <c>disabled: true</c>）-> 都不算顶层流式占位符；
    ///   · <c>- config: [1, 2]</c>（值本身是流式、行首是 <c>- </c>）-> 合法；
    ///   · <c>- id: "a"</c> 之后紧跟顶层的 <c>- id: b</c>（多条目）-> 合法；
    ///   · 不要求文件"必须有条目"、不要求引号规范 —— 交给 <see cref="ValidatePatchText"/>。
    /// 命中即拒绝写入（不自动改写用户文件）：由调用方如实告知用户，而不是谎报成功。
    /// </summary>
    /// <returns>结构合法 / 中性中文原因（首条问题，给界面直接显示）。</returns>
    public static (bool Ok, string Reason) ValidatePatchStructure(string? text)
    {
        // 空/null 不崩且合法：没有这一层内容，谈不上结构错误
        string src = text ?? "";
        var lines = src.Split('\n');

        bool openedByTopLevelFlow = false;      // 顶层已出现 flow 形态（[] 或 [1,2] / {a: 1}）
        string opener = "";
        for (int i = 0; i < lines.Length; i++)
        {
            // 行尾注释去掉（引号外的 #）：`disabled: true  # [] 说明` 不该被当成流式占位符。
            // 本程序自己写入的 id 只会有 \" / \\ 两种转义，故引号成对扫描足够。
            string line = StripTrailingComment(lines[i]).TrimEnd();
            string t = line.Trim();
            if (t.Length == 0 || t.StartsWith("#")) continue;

            // 「顶层」= 第 0 列就有内容（缩进的行属于块里的值，不参与顶层节点的判定）
            bool topLevel = line.Length > 0 && line[0] != ' ' && line[0] != '\t';
            if (!topLevel) continue;

            // 顶层块序列项：`- id: x` / `- insert:` / `- config: [1, 2]`（值本身 flow 也算块项）
            if (line.StartsWith("-", StringComparison.Ordinal))
            {
                if (!openedByTopLevelFlow) continue;      // 正常的多条目写法，合法
                return (false,
                    $"第 {i + 1} 行是顶层条目「- …」，但它前面（{opener}）已是顶层值；"
                    + "一个 YAML 文档只能有一个顶层，这样写引擎会整份读不了。");
            }

            // 顶层 flow 节点：`[]` / `[ ]` / `[1, 2]` / `{a: 1}`（多行 flow 也算，首行即可判定）
            if (t[0] == '[' || t[0] == '{')
            {
                openedByTopLevelFlow = true;
                opener = TopLevelFlowListLine.IsMatch(t)
                    ? $"第 {i + 1} 行的空序列占位符「{t}」"
                    : $"第 {i + 1} 行的顶层流式值「{t}」";
            }
        }
        return (true, "");
    }

    /// <summary>
    /// 去掉行尾注释（引号之外的 <c>#</c>）。`#` 必须是行首或前面有空白才算注释起始
    /// （YAML 语义：`a#b` 里的 `#` 是普通字符）。
    /// </summary>
    private static string StripTrailingComment(string line)
    {
        bool inSingle = false, inDouble = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\'' && !inDouble) inSingle = !inSingle;
            else if (c == '"' && !inSingle) inDouble = !inDouble;
            else if (c == '#' && !inSingle && !inDouble && (i == 0 || line[i - 1] == ' ' || line[i - 1] == '\t'))
                return line.Substring(0, i);
        }
        return line;
    }

    /// <summary>
    /// patch 文件当前是否结构上就坏了（<c>[]</c> + 块序列那种，历史版本写出来的坏文件）。
    /// 只读判定，不改写磁盘：本壳只如实告知用户，修不修由用户决定
    /// （自动改写用户配置的风险大于收益 —— 见 <see cref="PatchConfigWarning"/>）。
    /// </summary>
    public static bool PatchFileLooksBroken(out string reason)
    {
        reason = "";
        try
        {
            if (!File.Exists(PatchFile)) return false;
            var (ok, why) = ValidatePatchStructure(File.ReadAllText(PatchFile));
            reason = ok ? "" : why;
            return !ok;
        }
        catch (Exception ex) { Logger.LogError("PluginManager.PatchFileLooksBroken", ex); return false; }
    }

    /// <summary>
    /// 配置文件结构异常时给用户看的一句话（结构正常 / 文件不存在时为空串，调用方可直接拼接）。
    /// 措辞是中性的：说明"引擎读不了、请自行修或重新禁用"，不出现命令行写法。
    /// </summary>
    public static string PatchConfigWarning()
        => PatchFileLooksBroken(out var why)
            ? $"检测到插件配置文件结构异常，引擎可能读不了这份配置（{why}）建议先备份后修正，或删掉该文件后重新禁用一次。"
            : "";

    /// <summary>
    /// 定点校验（本项目零依赖、不引入 YAML 库）：只检查本程序识别的 `- id:` 行——
    /// 纯量以 YAML 保留字符开头却没加引号，就是非法写法。
    /// 返回：是否全部合法 / 修好后的文本 / 问题行描述。
    /// </summary>
    public static (bool Ok, string FixedText, List<string> Problems) ValidatePatchText(string? text)
    {
        var problems = new List<string>();
        string src = text ?? "";
        var lines = src.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string t = lines[i].Trim();
            if (!t.StartsWith("- id:", StringComparison.Ordinal)) continue;

            string rest = t.Substring("- id:".Length).Trim();
            if (rest.Length == 0) continue;
            if (rest[0] == '"' || rest[0] == '\'') continue;                 // 已加引号，合法
            if (YamlReservedStarts.IndexOf(rest[0]) < 0) continue;            // 普通字符开头，合法

            // 保留原行尾的注释（若有），只把纯量换成带引号的形式
            string tail = "";
            int hash = rest.IndexOf(" #", StringComparison.Ordinal);
            if (hash > 0) { tail = rest.Substring(hash).TrimEnd(); rest = rest.Substring(0, hash).Trim(); }

            string indent = lines[i].Substring(0, lines[i].Length - lines[i].TrimStart().Length);
            lines[i] = indent + "- id: " + QuoteId(rest) + (tail.Length > 0 ? " " + tail : "");
            problems.Add($"第 {i + 1} 行：- id: {rest}（{rest[0]} 是 YAML 保留字符，必须加引号）");
        }
        return (problems.Count == 0, string.Join("\n", lines), problems);
    }

    /// <summary>
    /// 原子写 patch 文件：先写 .tmp，再用 File.Replace 顶替（保留原文件语义），
    /// 失败时删掉 .tmp 且不动原文件。避免"写到一半崩溃 -> 用户配置被截断"。
    /// </summary>
    private static bool WritePatchAtomic(string text, string? profileDir)
    {
        string patchPath = string.IsNullOrWhiteSpace(profileDir) ? PatchFile : Path.Combine(profileDir!.Trim(), "cordis.patch.yml");
        string tmp = patchPath + ".tmp";
        try
        {
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(patchPath)) File.Replace(tmp, patchPath, null);
            else File.Move(tmp, patchPath);
            return true;
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.WritePatchAtomic", ex);
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            return false;
        }
    }

    /// <summary>
    /// 写入并自检：校验不过就从备份还原，绝不留下半截/非法文件。
    ///
    /// 两道校验，各管一段：
    ///   · <see cref="ValidatePatchText"/> —— 定点修 `<c>- id:</c>` 的引号（可修，修完继续写）；
    ///   · <see cref="ValidatePatchStructure"/> —— 结构（`[]` + 块序列这种整份作废的形态）。
    ///     只校验、不自动改写：改用户的配置文件风险更大，判非法就拒绝写入并给出中性中文原因，
    ///     让界面显示"写入被拒绝"而不是谎报"已禁用"。
    /// </summary>
    private static (bool Ok, string Detail) WritePatchChecked(string text, string? profileDir)
    {
        string patchPath = string.IsNullOrWhiteSpace(profileDir) ? PatchFile : Path.Combine(profileDir!.Trim(), "cordis.patch.yml");
        var (ok, fixedText, problems) = ValidatePatchText(text);
        if (!ok)
        {
            Logger.Log($"patch 文本含 {problems.Count} 处非法写法，先就地修正：{string.Join("；", problems)}");
            text = fixedText;
        }

        // 写前结构校验：拦住"这次写入的产物就不是合法 YAML"（本次缺陷：`[]` + 块序列）
        var (stOk, stWhy) = ValidatePatchStructure(text);
        if (!stOk)
        {
            Logger.LogError("PluginManager.WritePatchChecked", new Exception("写入前结构校验未通过：" + stWhy));
            return (false, "写入被拒绝：" + stWhy);
        }

        if (!WritePatchAtomic(text, profileDir)) return (false, "写入失败（原文件未改动）");

        // 写后复核：磁盘上的真实产物必须同时满足两道校验（引号 + 结构）
        string onDisk = File.Exists(patchPath) ? File.ReadAllText(patchPath) : "";
        var after = ValidatePatchText(onDisk);
        if (!after.Ok)
        {
            Logger.LogError("PluginManager.WritePatchChecked", new Exception("写后校验仍未通过：" + string.Join("；", after.Problems)));
            return (false, "写后校验未通过");
        }
        var afterStructure = ValidatePatchStructure(onDisk);
        if (!afterStructure.Ok)
        {
            Logger.LogError("PluginManager.WritePatchChecked", new Exception("写后结构校验未通过：" + afterStructure.Reason));
            return (false, "写后结构校验未通过：" + afterStructure.Reason);
        }
        return (true, "");
    }

    /// <summary>解析 cordis.patch.yml 中所有 `- id: X` + `disabled: true` 记录的 id。</summary>
    public static HashSet<string> ReadDisabledIds(string? profileDir)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            // profileDir 为空 = Web 默认路径：必须仍走 PatchFile（含 PatchFileOverrideForTest 语义）。
            string patch = string.IsNullOrWhiteSpace(profileDir)
                ? PatchFile
                : Path.Combine(profileDir!.Trim(), "cordis.patch.yml");
            if (!File.Exists(patch)) return set;
            string? lastId = null;
            foreach (var raw in File.ReadAllLines(patch))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var idHere = IdFromLine(line);
                if (idHere != null) lastId = idHere;
                else if (line.StartsWith("disabled:") && lastId != null && line.Contains("true", StringComparison.OrdinalIgnoreCase))
                    set.Add(lastId);
            }
        }
        catch { }
        return set;
    }

    /// <summary>
    /// pnpm 报「清单里没有这个依赖，没法 remove」的识别（纯函数，便于自检）。
    /// 桌面版卸载改回「先 pnpm 后改清单」后，这用于幽灵残局（目录在、清单登记已没了）：
    /// 重试同一个 remove 只会再失败一次，白等；识别出来就不再重试。
    /// </summary>
    public static bool LooksLikePnpmCannotRemoveMissingDeps(string? output)
    {
        string s = output ?? "";
        return s.Contains("ERR_PNPM_CANNOT_REMOVE_MISSING_DEPS", StringComparison.Ordinal)
            || s.Contains("no such dependency found", StringComparison.Ordinal);
    }

    /// <summary>
    /// 修复历史遗留：早期版本用包名写过禁用记录（DSH 按 loader id 匹配 -> 那些记录全都没生效）。
    /// 现在能拿到 id 了，就把这些记录的 id 改写成 loader id（先备份；改写失败则整块移除）。
    /// 返回修了几条（0 表示没有需要修的）。
    /// </summary>
    public static int RepairPackageNameRecords(IEnumerable<Plugin> plugins)
    {
        try
        {
            // 只修"确实知道真实 id"的：包名 -> 真实 loader id
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in plugins)
            {
                string id = LoaderIdFor(p);
                if (p?.Name != null && id.Length > 0 && !id.Equals(p.Name, StringComparison.OrdinalIgnoreCase))
                    map[p.Name] = id;
                // 以及"当前记的是猜出来的 id"的情形：id 恰好等于 scope-name 形态时也纳入
                string guess = DeriveLoaderId(p?.Name);
                if (p?.Name != null && id.Length > 0 && guess.Length > 0 && !guess.Equals(id, StringComparison.OrdinalIgnoreCase))
                    map[guess] = id;
            }
            if (map.Count == 0 || !File.Exists(PatchFile)) return 0;

            var lines = File.ReadAllLines(PatchFile).ToList();
            int fixedCount = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                string? cur = IdFromLine(lines[i]);
                if (cur == null || !map.TryGetValue(cur, out var better)) continue;
                lines[i] = lines[i].Replace(QuoteId(cur), QuoteId(better)).Replace(cur, better);
                fixedCount++;
            }
            if (fixedCount == 0) return 0;

            BackupPatchFile(null);
            var (ok, _) = WritePatchChecked(string.Join("\n", lines).TrimEnd() + "\n", null);
            if (!ok) return 0;
            Logger.Log($"已把 {fixedCount} 条用包名写的禁用记录改写成 loader id（原先都不生效）");
            return fixedCount;
        }
        catch (Exception ex) { Logger.LogError("PluginManager.RepairPackageNameRecords", ex); return 0; }
    }
    /// <summary>
    /// 禁用插件：先备份 cordis.patch.yml，再追加 disabled 行（幂等）。
    /// <paramref name="profileDir"/> 为空 = Web 默认路径（走 <see cref="PatchFile"/>，含
    /// <see cref="PatchFileOverrideForTest"/> 语义）；非空 = 按该 profile 目录拼
    /// <c>cordis.patch.yml</c>（桌面版等另一份 profile 走这条，官方 dsh CLI 拒绝 desktop profile，
    /// 故桌面版的写入不走 npx/dsh 命令）。
    /// <paramref name="target"/> 只影响结论文案里「重启哪个」那半句（2.1.0 双轨）。
    /// </summary>
    public static string Disable(Plugin p, string? profileDir, GuardTarget target)
    {
        try
        {
            // profileDir 为空 = Web 默认路径：必须仍走 PatchFile（含 PatchFileOverrideForTest 语义）。
            string patchPath = string.IsNullOrWhiteSpace(profileDir) ? PatchFile : Path.Combine(profileDir!.Trim(), "cordis.patch.yml");

            // 写哪些 id（唯一入口 DisableTargetIds）：桌面版 = 包自带补丁的全部 row id（多行组件逐行禁），
            //   Web = dump 表的 loader id；Web 拿不到 id 仍拒写（包名写入不生效，现场已验证），
            //   桌面版两样都没有才按包名写（与界面确认框的承诺一致）。
            var ids = DisableTargetIds(p, profileDir);
            if (ids.Count == 0)
                return MissingIdMessage(p.Name);
            bool byName = !string.IsNullOrWhiteSpace(profileDir)
                       && DesktopBundleRowIds(profileDir, p.Name).Count == 0
                       && LoaderIdFor(p).Length == 0;
            if (byName)
                Logger.NoteDiagnosis($"桌面版禁用「{p.Name}」：包内无补丁行可读（未声明 dsh.bundle.patch 且根部无 cordis.patch.yml），按包名兜底写入；若重启后未生效，可在插件市场重装该插件再试。");

            // 注意：模板故意不带 `[]`：带上它就会出现「`[]` + 追加的块序列」这种一个文档两个顶层节点的
            //   非法 YAML（引擎整份读不了）。原来的 `…bundle layer:\n[]\n` 正是本缺陷的源头。
            if (!File.Exists(patchPath))
                File.WriteAllText(patchPath, PatchTemplate, new UTF8Encoding(false));

            string text = File.ReadAllText(patchPath);

            // 幂等检查：要写的 id **全部**已有 disabled: true 才算已禁用 ——
            //   多 row 插件禁了一半不算（缺的行照样会加载）。
            var wanted = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var alreadyDisabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var cur = IdFromLine(lines[i]);
                if (cur == null || !wanted.Contains(cur)) continue;
                if (i + 1 < lines.Length && lines[i + 1].Contains("disabled: true", StringComparison.OrdinalIgnoreCase))
                    alreadyDisabled.Add(cur);
            }
            if (wanted.All(alreadyDisabled.Contains))
                return $"「{p.Name}」已经是禁用状态，无需重复操作。";

            string bak = BackupPatchFile(profileDir);

            // id 一律加引号：@ / ` 开头的包名不加引号就是非法 YAML（现场事故）
            //   多 row 插件每个 id 一块；已禁用的行不重复写（幂等到行级）。
            var blocks = new System.Text.StringBuilder();
            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            foreach (var id in ids)
            {
                if (alreadyDisabled.Contains(id)) continue;
                blocks.Append($"\n# DSHGuard 于 {stamp} 禁用（备份 {Path.GetFileName(bak)}）\n- id: {QuoteId(id)}\n  disabled: true\n");
            }
            var (wOk, wDetail) = WritePatchChecked(text.TrimEnd() + "\n" + blocks.ToString(), profileDir);
            if (!wOk) return $"禁用「{p.Name}」失败：{wDetail}";

            Logger.Log($"已禁用插件 {p.Name}（id={string.Join("、", ids)}；备份 {Path.GetFileName(bak)}）");
            return $"已禁用「{p.Name}」。\n\n原配置文件已备份，{TargetContext.RestartVerbOf(target)}后生效。"
                 + (ids.Count > 1 ? $"\n（该插件注册了 {ids.Count} 个组件行，已全部写入禁用。）" : "")
                 + (byName ? "\n\n注意：未读到该插件的内部标识，本次按插件名写入；若重启后未生效，可在插件市场重新安装它后再试。" : "");
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.Disable", ex);
            return "禁用失败：未能改写插件配置，原因见日志。";
        }
    }

    /// <summary>
    /// 按目标 DSH 版本做升级前兼容性体检（四色分档）。
    /// 仅统计启用中的插件；橙（可用但非作者优先版本）与灰（未声明）不主动禁用，保留原状态。
    /// </summary>
    public static (List<Plugin> Ok, List<Plugin> Partial, List<Plugin> Broken, List<Plugin> Unknown) Evaluate(
        IEnumerable<Plugin> plugins, string targetVersion)
    {
        var ok = new List<Plugin>();
        var partial = new List<Plugin>();
        var broken = new List<Plugin>();
        var unknown = new List<Plugin>();

        foreach (var p in plugins)
        {
            if (p.Disabled || p.Version == "(未安装)") continue;
            switch (EvaluateBand(p.Requirement, targetVersion))
            {
                case Compat.Ok: ok.Add(p); break;
                case Compat.Partial: partial.Add(p); break;
                case Compat.Broken: broken.Add(p); break;
                default: unknown.Add(p); break;
            }
        }
        return (ok, partial, broken, unknown);
    }

    /// <summary>
    /// 备份 cordis.patch.yml（同一秒内多次操作也不会互相覆盖）。
    /// <paramref name="profileDir"/> 为空 = Web 默认路径（走 <see cref="PatchFile"/>，含
    /// <see cref="PatchFileOverrideForTest"/> 语义）；非空 = 按该 profile 目录拼 <c>cordis.patch.yml</c>
    /// —— 桌面版等另一份 profile 走这条，与启停写入的寻址口径保持同一套。
    /// </summary>
    private static string BackupPatchFile(string? profileDir)
    {
        // profileDir 为空 = Web 默认路径：必须仍走 PatchFile（含 PatchFileOverrideForTest 语义）。
        string patchPath = string.IsNullOrWhiteSpace(profileDir) ? PatchFile : Path.Combine(profileDir!.Trim(), "cordis.patch.yml");
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string bak = patchPath + ".bak-" + stamp;
        int n = 2;
        while (File.Exists(bak)) bak = $"{patchPath}.bak-{stamp}-{n++}";
        File.Copy(patchPath, bak, overwrite: true);
        PruneOwnBackups(patchPath);
        return bak;
    }

    /// <summary>每类自动备份保留的份数（按修改时间留最新的）。</summary>
    internal const int OwnBackupKeep = 10;

    /// <summary>
    /// 清理本程序自己生成的备份（审计 L：每次启停 / 装卸都新建一份 <c>*.bak-*</c>，从不清理，现场单个 profile 已攒到 13 份）。
    /// <para>
    /// 只认本程序的两种固定命名，按"同一种前缀"分组各留 <see cref="OwnBackupKeep"/> 份：
    /// <c>cordis.patch.yml.bak-yyyyMMdd-HHmmss[-n]</c>（<see cref="BackupPatchFile"/>）与
    /// <c>package.json.bak-&lt;标记&gt;-yyyyMMddHHmmss</c>（桌面版清单改写）。
    /// 用户或别的工具手工起的备份名（如 <c>.bak-compression-20261014</c>）对不上格式，一律不碰。绝不抛。
    /// </para>
    /// </summary>
    internal static int PruneOwnBackups(string file, int keep = OwnBackupKeep)
    {
        int removed = 0;
        try
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(file)) ?? "";
            string name = Path.GetFileName(file);
            if (dir.Length == 0 || !Directory.Exists(dir)) return 0;
            var patchRx = new Regex("^" + Regex.Escape(name) + @"\.bak-\d{8}-\d{6}(-\d+)?$", RegexOptions.IgnoreCase);
            var tagRx = new Regex("^" + Regex.Escape(name) + @"\.bak-(?<tag>[a-z][a-z0-9-]*?)-\d{14}$", RegexOptions.IgnoreCase);
            var groups = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (var fi in new DirectoryInfo(dir).GetFiles(name + ".bak-*"))
            {
                string key;
                if (patchRx.IsMatch(fi.Name)) key = "(stamp)";
                else if (tagRx.Match(fi.Name) is { Success: true } m) key = m.Groups["tag"].Value;
                else continue;
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<FileInfo>();
                list.Add(fi);
            }
            foreach (var list in groups.Values)
                // 按文件名里的时间戳排（同组前缀相同 ⇒ 字典序即时间序）；不能按修改时间 ——
                //   File.Copy 会保留源文件的修改时间，源文件没变过时所有备份同一时间，刚建的那份可能被删（复查修正）
                foreach (var old in list.OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(Math.Max(1, keep)))
                {
                    try { old.Delete(); removed++; } catch { }
                }
            if (removed > 0) Logger.NoteDiagnosis($"清理旧备份：{name} 的自动备份超出 {keep} 份，删除最旧的 {removed} 份（{dir}）");
        }
        catch { }
        return removed;
    }

    /// <summary>
    /// 启用时要删哪些行（纯函数，便于自检；2026-10-16 审计 M）。
    /// <para>
    /// 旧逻辑固定删 <c>- id:</c> 与 <c>disabled: true</c> 两行（外加本程序的标记注释）。条目下若还有别的键
    /// （<c>config:</c> 等），剩下的缩进行就挂到了**上一个**条目名下（或在文件开头时让整份 YAML 失效），
    /// 而 <see cref="ValidatePatchStructure"/> 只看顶层行，查不出来。
    /// 现在：条目里除了 <c>disabled</c> 还有别的键 ⇒ 只删 <c>disabled: true</c> 那一行（与标记注释），条目保留；
    /// 否则照旧删整块。
    /// </para>
    /// </summary>
    internal static List<int> EnableDropLines(List<string> lines, int idIdx, int disabledIdx, int? markerIdx)
    {
        var r = new List<int>();
        if (markerIdx is int m) r.Add(m);
        if (EntryHasOtherKeys(lines, idIdx, disabledIdx)) r.Add(disabledIdx);
        else for (int k = idIdx; k <= disabledIdx; k++) r.Add(k);
        return r;
    }

    private static int IndentOf(string line) => line.Length - line.TrimStart(' ', '\t').Length;

    /// <summary>
    /// <c>- id: X</c> 这一条目里，除 <paramref name="disabledIdx"/> 之外还有没有别的内容行
    /// （比 <c>-</c> 缩进更深的非空、非注释行都属于本条目；遇到不更深的行即条目结束）。
    /// </summary>
    private static bool EntryHasOtherKeys(List<string> lines, int idIdx, int disabledIdx)
    {
        int baseIndent = IndentOf(lines[idIdx]);
        for (int k = idIdx + 1; k < lines.Count; k++)
        {
            string t = lines[k];
            if (t.Trim().Length == 0 || t.TrimStart().StartsWith("#")) continue;
            if (IndentOf(t) <= baseIndent) break;
            if (k == disabledIdx) continue;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 启用插件：从 cordis.patch.yml 移除禁用记录，移除前先备份。
    /// 先查本程序写入的记录（带 <c># DSHGuard</c> 注释）；<paramref name="force"/> = true 时，
    /// 手工写入的 <c>- id: X</c> + <c>disabled: true</c> 也一并移除。
    /// <paramref name="profileDir"/> 为空 = Web 默认路径（走 <see cref="PatchFile"/>，含
    /// <see cref="PatchFileOverrideForTest"/> 语义）；非空 = 按该 profile 目录拼
    /// <c>cordis.patch.yml</c>（桌面版等另一份 profile 走这条）。
    /// </summary>
    public static string Enable(Plugin p, bool force, string? profileDir, GuardTarget target)
    {
        try
        {
            // profileDir 为空 = Web 默认路径：必须仍走 PatchFile（含 PatchFileOverrideForTest 语义）。
            string patchPath = string.IsNullOrWhiteSpace(profileDir) ? PatchFile : Path.Combine(profileDir!.Trim(), "cordis.patch.yml");

            string id = LoaderIdFor(p);
            // 历史记录可能是用包名写的 -> 两个都认，才能删干净；
            // 桌面版多 row 插件的禁用是每个 row 一块（见 DisableTargetIds）-> row id 也全部认。
            var rowIds = DesktopBundleRowIds(profileDir, p.Name);
            bool MatchId(string? got) =>
                got != null && (got.Equals(id, StringComparison.OrdinalIgnoreCase)
                             || got.Equals(p.Name, StringComparison.OrdinalIgnoreCase)
                             || rowIds.Any(r => r.Equals(got, StringComparison.OrdinalIgnoreCase)));
            if (!File.Exists(patchPath)) return "patch 文件不存在，无需启用。";

            var lines = File.ReadAllLines(patchPath).ToList();

            string RemoveAndSave(ICollection<int> dropIdx, string how)
            {
                string bak = BackupPatchFile(profileDir);

                var keep = new List<string>();
                for (int k = 0; k < lines.Count; k++)
                    if (!dropIdx.Contains(k)) keep.Add(lines[k]);
                var (okW, detailW) = WritePatchChecked(string.Join("\n", keep).TrimEnd() + "\n", profileDir);
                if (!okW) return $"启用「{p.Name}」失败：{detailW}";

                Logger.Log($"已启用插件 {p.Name}（id={id}，{how}；备份 {Path.GetFileName(bak)}）");
                return $"已重新启用「{p.Name}」。\n\n{how}\n原配置文件已备份，{TargetContext.RestartVerbOf(target)}后生效。";
            }

            // ① 本程序写入的块：注释行 + `- id: X` + `disabled: true`
            //   桌面版多 row 禁用一次写了多块 -> 匹配的块**全部**移除（删一块剩一块 = 又一个"禁了一半"）。
            var drop = new List<int>();
            string how = "";
            for (int i = 0; i + 2 < lines.Count; i++)
            {
                if (!lines[i].TrimStart().StartsWith("# DSHGuard", StringComparison.OrdinalIgnoreCase)) continue;
                if (!MatchId(IdFromLine(lines[i + 1]))) continue;
                if (!lines[i + 2].Contains("disabled: true", StringComparison.OrdinalIgnoreCase)) continue;
                drop.AddRange(EnableDropLines(lines, i + 1, i + 2, i));
                how = "移除了本程序写入的禁用记录";
            }

            // ② 手工写入的禁用记录（例如排查客户端崩溃时手动添加的 dsh-zh）
            if (force)
            {
                for (int i = 0; i + 1 < lines.Count; i++)
                {
                    if (!MatchId(IdFromLine(lines[i]))) continue;

                    int j = i + 1;
                    while (j < lines.Count && lines[j].TrimStart().StartsWith("#")) j++;   // 允许中间存在注释行
                    if (j >= lines.Count || !lines[j].Contains("disabled: true", StringComparison.OrdinalIgnoreCase)) continue;

                    drop.AddRange(EnableDropLines(lines, i, j, null));
                    if (how.Length == 0) how = "移除了手工写入的禁用记录（上面的说明注释保留）";
                }
            }
            if (drop.Count > 0)
                return RemoveAndSave(drop, how);

            return $"没有找到「{p.Name}」的禁用记录，未做改动。\n" +
                   "如果它仍显示已禁用，可能是被别的层（bundle / 环境变量）关掉的。";
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.Enable", ex);
            return "启用失败：未能改写插件配置，原因见日志。";
        }
    }

    /// <summary>
    /// 批量禁用：一次备份 + 一次写入（升级前禁用不兼容插件走这条，
    /// 避免"每个插件重写一次文件、连改十几次"这种既慢又危险的写法）。
    /// 返回：实际写入的插件名清单。
    /// <paramref name="profileDir"/> 为空 = Web 默认路径（走 <see cref="PatchFile"/>，含
    /// <see cref="PatchFileOverrideForTest"/> 语义）；非空 = 按该 profile 目录拼
    /// <c>cordis.patch.yml</c>（桌面版等另一份 profile 走这条）。
    /// </summary>
    public static (List<string> Disabled, string Detail) DisableMany(IEnumerable<Plugin> plugins, string? profileDir)
    {
        var done = new List<string>();
        try
        {
            // profileDir 为空 = Web 默认路径：必须仍走 PatchFile（含 PatchFileOverrideForTest 语义）。
            string patchPath = string.IsNullOrWhiteSpace(profileDir) ? PatchFile : Path.Combine(profileDir!.Trim(), "cordis.patch.yml");

            var targets = plugins.Where(p => p != null).ToList();
            if (targets.Count == 0) return (done, "没有需要禁用的插件。");

            // 注意：模板故意不带 `[]`：带上它就会出现「`[]` + 追加的块序列」这种一个文档两个顶层节点的
            //   非法 YAML（引擎整份读不了）。原来的 `…bundle layer:\n[]\n` 正是本缺陷的源头。
            if (!File.Exists(patchPath))
                File.WriteAllText(patchPath, PatchTemplate, new UTF8Encoding(false));

            string text = File.ReadAllText(patchPath);
            var already = ReadDisabledIds(profileDir);

            var blocks = new System.Text.StringBuilder();
            string bak = BackupPatchFile(profileDir);
            foreach (var p in targets)
            {
                var ids = DisableTargetIds(p, profileDir);
                if (ids.Count == 0) continue;               // Web 端拿不到 id 的不写入（写入也不生效）
                if (already.Contains(p.Name) || ids.All(already.Contains)) continue;   // 幂等（兼容历史包名记录；多 row 全禁过才算）
                if (done.Contains(p.Name)) continue;

                string stampMany = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                foreach (var id in ids)
                {
                    if (already.Contains(id)) continue;     // 行级幂等：已禁用的 row 不重复写
                    blocks.Append($"\n# DSHGuard 于 {stampMany} 禁用（备份 {Path.GetFileName(bak)}）\n- id: {QuoteId(id)}\n  disabled: true\n");
                }
                done.Add(p.Name);
            }

            if (done.Count == 0) return (done, "这些插件本来就已经禁用，未做改动。");

            var (ok, detail) = WritePatchChecked(text.TrimEnd() + "\n" + blocks.ToString(), profileDir);
            if (!ok) { done.Clear(); return (done, detail); }

            Logger.Log($"批量禁用 {done.Count} 个插件：{string.Join("、", done)}（备份 {Path.GetFileName(bak)}）");
            return (done, $"已禁用 {done.Count} 个插件。原配置文件已备份。");
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.DisableMany", ex);
            return (done, "批量禁用失败：未能改写插件配置，原因见日志。");
        }
    }

    /// <summary>
    /// 批量启用：与 <see cref="DisableMany"/> 对称 —— 一次备份 + 一次写入 + <see cref="WritePatchChecked"/> 写后校验，
    /// 避免"每个插件重写一次文件、连改十几次"这种既慢又危险的写法。
    /// 匹配口径与单个 <see cref="Enable"/> 完全一致：同时认 loader id 与包名（历史记录可能是用包名写的）。
    /// <paramref name="force"/> = true 时，手工写入的 <c>- id: X</c> + <c>disabled: true</c> 也一并移除（说明注释保留）。
    /// <paramref name="profileDir"/> 为空 = Web 默认路径（走 <see cref="PatchFile"/>，含
    /// <see cref="PatchFileOverrideForTest"/> 语义）；非空 = 按该 profile 目录拼
    /// <c>cordis.patch.yml</c>（桌面版等另一份 profile 走这条）。
    /// 返回：实际移除了禁用记录的插件名清单 / 给界面看的说明。
    /// </summary>
    public static (List<string> Enabled, string Detail) EnableMany(IEnumerable<Plugin> plugins, bool force, string? profileDir)
    {
        var done = new List<string>();
        try
        {
            // profileDir 为空 = Web 默认路径：必须仍走 PatchFile（含 PatchFileOverrideForTest 语义）。
            string patchPath = string.IsNullOrWhiteSpace(profileDir) ? PatchFile : Path.Combine(profileDir!.Trim(), "cordis.patch.yml");

            var targets = plugins.Where(p => p != null).ToList();
            if (targets.Count == 0) return (done, "没有需要启用的插件。");
            if (!File.Exists(patchPath)) return (done, "patch 文件不存在，无需启用。");

            var lines = File.ReadAllLines(patchPath).ToList();
            var drop = new bool[lines.Count];
            var claimed = new List<(int Start, int End)>();      // 已认领的行区间，不许被第二个插件重复删

            bool Overlaps(int start, int end)
            {
                foreach (var (s, e) in claimed)
                    if (start <= e && end >= s) return true;
                return false;
            }

            foreach (var p in targets)
            {
                if (done.Contains(p.Name)) continue;             // 同一个插件只处理一次

                string id = LoaderIdFor(p);
                // 历史记录可能是用包名写的 -> 两个都认，才能删干净（与 Enable 内的匹配一致）；
                // 桌面版多 row 插件的禁用是每个 row 一块（见 DisableTargetIds）-> row id 也全部认。
                var rowIds = DesktopBundleRowIds(profileDir, p.Name);
                bool MatchId(string? got) =>
                    got != null && (got.Equals(id, StringComparison.OrdinalIgnoreCase)
                                 || got.Equals(p.Name, StringComparison.OrdinalIgnoreCase)
                                 || rowIds.Any(r => r.Equals(got, StringComparison.OrdinalIgnoreCase)));

                // ① 本程序写入的块：注释行 + `- id: X` + `disabled: true`
                //   多 row 插件的块**全部**认领（不 break——删一块剩一块 = 又一个"禁了一半"）。
                bool hit = false;
                for (int i = 0; i + 2 < lines.Count; i++)
                {
                    if (!lines[i].TrimStart().StartsWith("# DSHGuard", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!MatchId(IdFromLine(lines[i + 1]))) continue;
                    if (!lines[i + 2].Contains("disabled: true", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Overlaps(i, i + 2)) continue;

                    foreach (int k in EnableDropLines(lines, i + 1, i + 2, i)) drop[k] = true;
                    claimed.Add((i, i + 2));
                    if (!done.Contains(p.Name)) done.Add(p.Name);
                    hit = true;
                }
                if (hit) continue;

                // ② 手工写入的禁用记录（例如排查客户端崩溃时手动添加的 dsh-zh）；注释行保留，同单个 Enable
                if (!force) continue;
                for (int i = 0; i + 1 < lines.Count; i++)
                {
                    if (!MatchId(IdFromLine(lines[i]))) continue;

                    int j = i + 1;
                    while (j < lines.Count && lines[j].TrimStart().StartsWith("#")) j++;   // 允许中间存在注释行
                    if (j >= lines.Count || !lines[j].Contains("disabled: true", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Overlaps(i, j)) continue;

                    foreach (int k in EnableDropLines(lines, i, j, null)) drop[k] = true;
                    claimed.Add((i, j));
                    if (!done.Contains(p.Name)) done.Add(p.Name);
                }
            }

            if (done.Count == 0)
                return (done, force
                    ? "没有找到这些插件的禁用记录，未做改动。"
                    : "没有找到本程序写入的禁用记录，未做改动。");

            string bak = BackupPatchFile(profileDir);

            var keep = new List<string>();
            for (int i = 0; i < lines.Count; i++) if (!drop[i]) keep.Add(lines[i]);
            var (okW, detailW) = WritePatchChecked(string.Join("\n", keep).TrimEnd() + "\n", profileDir);
            if (!okW) { done.Clear(); return (done, detailW); }    // 写入失败：如实报错，不谎报成功

            Logger.Log($"批量启用 {done.Count} 个插件：{string.Join("、", done)}（备份 {Path.GetFileName(bak)}）");
            return (done, $"已重新启用 {done.Count} 个插件。原配置文件已备份。");
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.EnableMany", ex);
            done.Clear();
            return (done, "批量启用失败：未能改写插件配置，原因见日志。");
        }
    }


    /// <summary>DSH 报"patch entry X not found"的那些 id（说明补丁层里有无效条目）。</summary>
    public static List<string> ParseMissingPatchEntries(string? dump)
    {
        var list = new List<string>();
        try
        {
            foreach (var raw in (dump ?? "").Split('\n'))
            {
                var m = System.Text.RegularExpressions.Regex.Match(raw, "patch: entry \"([^\"]+)\" not found");
                if (m.Success) list.Add(m.Groups[1].Value);
            }
        }
        catch { }
        return list;
    }

    /// <summary>
    /// 清理无效的禁用条目：id 既不是任何插件的 loader id、也不是任何包名的，整块移除（先备份）。
    /// 依据是 DSH 自己的 "patch: entry X not found" 提示 —— 权威且零猜测。
    /// </summary>
    public static int DropMissingEntries(IEnumerable<string> missingIds)
    {
        try
        {
            var bad = new HashSet<string>(missingIds ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            if (bad.Count == 0 || !File.Exists(PatchFile)) return 0;

            var lines = File.ReadAllLines(PatchFile).ToList();
            var keep = new List<string>();
            int dropped = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                string? id = IdFromLine(lines[i]);
                if (id != null && bad.Contains(id))
                {
                    // 连同前面的注释行一起丢掉（注释以 # DSHGuard 开头时）
                    while (keep.Count > 0 && keep[^1].TrimStart().StartsWith("# DSHGuard", StringComparison.Ordinal)) keep.RemoveAt(keep.Count - 1);
                    i++;                                        // 跳过下一行（disabled/config）
                    while (i + 1 < lines.Count && lines[i + 1].StartsWith("  ")) i++;
                    dropped++;
                    continue;
                }
                keep.Add(lines[i]);
            }
            if (dropped == 0) return 0;
            BackupPatchFile(null);
            var (ok, _) = WritePatchChecked(string.Join("\n", keep).TrimEnd() + "\n", null);
            if (!ok) return 0;
            Logger.Log($"已清理 {dropped} 条 DSH 认不出的补丁条目（entry not found）");
            return dropped;
        }
        catch (Exception ex) { Logger.LogError("PluginManager.DropMissingEntries", ex); return 0; }
    }
    /// <summary>解析 `dsh --dump-config` 输出：包名 -> loader id。</summary>
    public static Dictionary<string, string> ParseLoaderIds(string dumpConfigOutput)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? lastId = null;
        foreach (var raw in (dumpConfigOutput ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("- id:")) { lastId = NormalizeId(line.Substring(5).Trim()); }
            else if (line.StartsWith("name:") && lastId != null)
            {
                var name = line.Substring(5).Trim().Trim('\'', '"');
                if (name.Length > 0) map[name] = lastId;
                lastId = null;
            }
        }
        return map;
    }

}
