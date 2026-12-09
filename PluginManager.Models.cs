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
    /// <summary>
    /// 兼容性四档（对应界面四色语义）：
    /// Ok（绿）= 满足声明要求，且正好是作者指向的版本；
    /// Partial（橙）= 在声明范围内，但非作者优先适配的版本；
    /// Unknown（灰）= 未声明 dsh 版本要求，无法判定；
    /// Broken（红）= 不满足声明要求。
    /// </summary>
    public enum Compat { Ok, Partial, Unknown, Broken }

    /// <summary>按声明要求与被检查版本计算兼容档位。</summary>
    public static Compat EvaluateBand(string requirement, string version)
    {
        if (string.IsNullOrWhiteSpace(requirement) || string.IsNullOrWhiteSpace(version) || version == "未知")
            return Compat.Unknown;
        if (!VersionInfo.Satisfies(requirement, version)) return Compat.Broken;

        // 满足要求后，再判断是否为作者指向的版本（>=0.1.5-rc.1 指向 0.1.5-rc.1，^0.1.0-rc.6 指向 0.1.0-rc.6）
        bool isTarget = VersionInfo.RequirementVersions(requirement)
            .Any(v => VersionInfo.Compare(v, version) == 0);
        return isTarget ? Compat.Ok : Compat.Partial;
    }

    public sealed class Plugin
    {
        /// <summary>
        /// 「包内没有作者信息」时的占位文本（<see cref="Author"/> 的默认值，也是
        /// <see cref="ExtractAuthor"/> 取不到时的返回值）。集中成常量，免得两处各写一份、
        /// 其中一处被改动后判定悄悄失效。
        /// </summary>
        public const string AuthorUnknown = "—";

        public string Name { get; set; } = "";
        public string Version { get; set; } = "?";
        public string Author { get; set; } = AuthorUnknown;
        public string Requirement { get; set; } = "";
        public string RequirementSource { get; set; } = "";
        public Compat Compatibility { get; set; } = Compat.Unknown;
        public bool Disabled { get; set; }
        public string? LoaderId { get; set; }
        public string Description { get; set; } = "";
        public string Dir { get; set; } = "";
        /// <summary>兼容性计算所依据的 DSH 版本（卡片直接显示该版本号）。</summary>
        public string CheckedAgainst { get; set; } = "";
        /// <summary>规整为 https 的仓库地址，供点击插件名打开主页。</summary>
        public string RepositoryUrl { get; set; } = "";
        public string Homepage { get; set; } = "";

        /// <summary>
        /// 2.0.0：这个插件属于哪个 profile（由 <see cref="Scan"/> 按目标填写）。
        /// null = Web 默认路径（含自检的 PackageFileOverrideForTest 语义）。
        /// 卡片上的链接 / 本地目录 / 来源判定都按它取清单，桌面版插件不再去读 Web 的 package.json。
        /// </summary>
        public string? ProfileDir { get; set; }

        /// <summary>
        /// <see cref="Author"/> 是不是"仓库归属"兜底值（包内没写 author，只有仓库地址可推）。
        /// true 时界面必须标明这一点（悬停写「来自仓库地址」），不得把它当成作者本人展示。
        /// </summary>
        public bool AuthorFromRepo { get; set; }

        /// <summary>
        /// 作者区的悬停说明：兜底来的名字必须在此标明"这是仓库归属、不是作者本人"，
        /// 免得用户把它当成作者名。真作者信息与无作者两种情形各自给一句如实的话。
        /// </summary>
        public string AuthorTip => AuthorFromRepo
            ? $"来自仓库地址：{Author}（包内没写作者信息，这里显示的是仓库归属）"
            : Author == AuthorUnknown || string.IsNullOrWhiteSpace(Author)
                ? "包内没写作者信息"
                : $"作者：{Author}";

        /// <summary>
        /// 点击插件名打开的链接，优先级：清单里声明的来源（git 源唯一的可靠出处）->
        /// 包内 repository -> 包内 homepage -> 镜像站包页面。
        ///
        /// 两条硬规则：
        ///   ① git 源（`git+https://…`、`github:o/r`）必须指向仓库本身（任意托管站，含 gitee）；
        ///      镜像站上没有 git 源包，拼出来的包页面点开必然 404 —— 现场两张卡片的死链就是这么来的。
        ///   ② 镜像站 URL 只给 npm 包（能在 npm 上查到的普通包）。git 源与本地路径一律不用镜像站；
        ///      取不到仓库地址时返回空串（界面便不显示那个"有链接"的小箭头，也不再有可点的死链）。
        /// </summary>
        public string LinkUrl
        {
            get
            {
                try
                {
                    // ① 清单声明：git 源包磁盘上的 package.json 里没有 repository 字段，
                    //    来源只能从 package.json 的 dependencies spec 拿，这里就是唯一出处。
                    string spec = DepSpec(Name, ProfileDir);
                    string declared = RepoUrlFromSpec(spec);
                    if (declared.Length > 0) return declared;

                    // ② ③ 包内字段（npm 包通常齐全）：repository -> homepage
                    if (!string.IsNullOrWhiteSpace(RepositoryUrl)) return RepositoryUrl;
                    if (!string.IsNullOrWhiteSpace(Homepage)) return Homepage!;

                    // ④ 镜像站：仅限 npm 包。git 源 / 本地路径（file:）与认不出的来源在这里被排除，
                    //    宁可给空串，也不给一个点开 404 的"死链"。
                    if (!AllowsNpmPage(spec)) return "";
                    return string.IsNullOrWhiteSpace(Name) ? "" : $"https://www.npmmirror.com/package/{Name}";
                }
                catch (Exception ex) { Logger.LogError("PluginManager.Plugin.LinkUrl", ex); return ""; }
            }
        }

        /// <summary>
        /// 本插件是不是本地链接 / 本地路径来源（`link:` / `file:` / 相对或绝对路径）。
        ///
        /// 界面靠这个标记把"没有网址"与"是本地插件"分开：本地插件没有可打开的网址，
        /// 但有可打开的本地目录 —— 点击行为因此从"打开网页"换成"在文件管理器中打开目录"，
        /// 悬停提示也据此如实说明"为什么没有网址"（见 <see cref="LocalSourceTip"/>）。
        /// </summary>
        public bool IsLocalSource => ClassifySource(DepSpec(Name, ProfileDir)) == PluginSourceKind.Local;

        /// <summary>
        /// 本地链接插件实际该打开的目录；不是本地类、或解析不到时返回空串（界面便保持不可点）。
        ///
        /// 取值与校验都在 <see cref="ResolveLocalPluginDir"/> 里（声明路径按 profile 解析 ->
        /// 退回 node_modules 下的实际目录；越界与"目录不在"都给空串），这里只是把它接到卡片上。
        /// </summary>
        public string LocalDir
        {
            get
            {
                try
                {
                    string spec = DepSpec(Name, ProfileDir);
                    if (ClassifySource(spec) != PluginSourceKind.Local) return "";
                    return ResolveLocalPluginDir(spec, Name, ProfileDir).Dir;
                }
                catch (Exception ex) { Logger.LogError("PluginManager.Plugin.LocalDir", ex); return ""; }
            }
        }

        /// <summary>
        /// 本地链接插件的标题悬停说明。必须回答"为什么没有网址"，不能只说"作者未声明"：
        ///   · 目录拿得到 -> 如实写出来源（清单里那截声明路径）并说明点击会做什么；
        ///   · 目录拿不到 -> 说明是"本机没有它的目录"（未安装/已移动）还是"路径越界已拒绝"。
        /// 不是本地类时返回空串（调用方据此不挂这条提示）。
        /// </summary>
        public string LocalSourceTip
        {
            get
            {
                try
                {
                    string spec = DepSpec(Name, ProfileDir);
                    if (ClassifySource(spec) != PluginSourceKind.Local) return "";

                    var r = ResolveLocalPluginDir(spec, Name, ProfileDir);
                    if (r.Dir.Length > 0) return "本地插件：来自本机目录，点击在文件管理器中打开";
                    return r.Rejected
                        ? "本地插件：来自本机目录 —— 该目录不在插件目录范围内，已拒绝打开"
                        : "本地插件：来自本机目录 —— 本机没有它的目录（未安装或已被移动），因此没有可打开的网址";
                }
                catch (Exception ex) { Logger.LogError("PluginManager.Plugin.LocalSourceTip", ex); return ""; }
            }
        }

        public string StatusText => Disabled ? "已禁用" : "启用中";

        /// <summary>作者指向的版本，即声明中抽出的最高版本号（^0.1.0-rc.6 || ^0.1.5-rc.1 -> 0.1.5-rc.1）。</summary>
        public string RequirementTarget
        {
            get
            {
                if (string.IsNullOrEmpty(Requirement)) return "";
                var versions = VersionInfo.RequirementVersions(Requirement);
                if (versions.Count == 0) return Requirement;
                return versions.OrderByDescending(v => v, Comparer<string>.Create(VersionInfo.Compare)).First();
            }
        }

        /// <summary>
        /// 卡片的兼容标识：有版本号只显示版本号，否则显示「未声明」。
        /// 颜色由 UI 层按档位给出（灰=未声明）。
        /// </summary>
        public string CompatText => Compatibility switch
        {
            Compat.Ok => string.IsNullOrWhiteSpace(CheckedAgainst) ? "未声明" : CheckedAgainst,
            Compat.Partial => string.IsNullOrWhiteSpace(RequirementTarget) ? "未声明" : RequirementTarget,
            Compat.Broken => string.IsNullOrWhiteSpace(RequirementTarget) ? "未声明" : RequirementTarget,
            _ => "未声明"
        };

        /// <summary>ToolTip：补全只显示版本号时省略的说明。</summary>
        public string CompatDetail => Compatibility switch
        {
            Compat.Ok => $"完全兼容：正好是插件声明指向的 {CheckedAgainst}{ReqNote()}",
            Compat.Partial => $"能用，但不是作者优先适配的版本：作者面向 {RequirementTarget}，你当前 {CheckedAgainst}{ReqNote()}",
            Compat.Broken => $"不兼容：它需要 {RequirementTarget}，你当前 {CheckedAgainst}{ReqNote()}",
            _ => "未声明 dsh 版本要求，兼容性只能实测"
        };

        private string ReqNote() => string.IsNullOrEmpty(Requirement)
            ? ""
            : $"（声明 {Requirement}，来源 {RequirementSource}）";
    }



    // ── 插件更新检查（tools\check-plugin-updates.ps1 的结果） ──

    /// <summary>单条插件更新查询结果。</summary>
    public sealed class PluginUpdate
    {
        public string Name { get; set; } = "";
        public string Installed { get; set; } = "";
        public string Latest { get; set; } = "";
        /// <summary>
        /// 界面上"更新到哪"这一位该写什么（按钮 / 确认框 / 汇总行共用，避免三处各写各的）。
        /// git 源写「最新提交」这类不含假版本号的写法；npm 源就是 <see cref="Latest"/>（具体版本号）。
        /// 留空 -> 回落到 <see cref="Latest"/>（老调用点/自检样本不用改）。
        /// </summary>
        public string TargetLabel { get; set; } = "";
        /// <summary>界面上真正显示的目标文案（<see cref="TargetLabel"/> 优先）。</summary>
        public string TargetText => TargetLabel.Length > 0 ? TargetLabel : Latest;
        /// <summary>
        /// 卡片上「有新版 / 已是最新」那一行的中性补充：只有"远端查不到、说不清有没有新版"时才非空
        /// （<see cref="GitStatusUnknownText"/>）。留空 -> 显示逻辑一个字节都不变（老调用点/自检样本零改动）。
        /// </summary>
        public string StatusNote { get; set; } = "";
        public bool HasUpdate { get; set; }

        /// <summary>
        /// 这条"有新版"是可选升级（具名分支 / 标签被移动）而不是该自动跟的默认分支（2026-09-18 用户要求）。
        ///
        /// 它只用来分开口径，不改变 <see cref="HasUpdate"/>：
        ///   · 显示：卡片照旧写"有新版"，但文案含「可选」二字，并说清跟的是哪个 ref；
        ///   · 计数：<c>UpdatableCount</c>（「一键更新 N 个」与「只看有新版」的唯一口径）只数非 Advisory 的，
        ///     免得把用户有意钉住的分支/标签一并升掉；
        ///   · 入口：卡片上仍有「更新到最新提交」按钮，用户点了就能升。
        /// 留空（默认 false）-> 老调用点与自检样本零改动。
        /// </summary>
        public bool Advisory { get; set; }

        /// <summary>
        /// 「可选升级」的卡片行正文（<see cref="PluginSource.AdvisoryText"/>，一律含「可选」二字）：
        /// 例 <c>可选升级：远端分支 dev 有新提交 9669ee4</c>。仅 <see cref="Advisory"/> 为真时非空。
        /// 与 <see cref="TargetLabel"/> 分开：后者要能顺地读进「更新到 X？」这句话里，本属性是整句话的标题。
        /// </summary>
        public string AdvisoryNote { get; set; } = "";

        /// <summary>
        /// 「比的是谁、与发行版不同」的完整说明（<see cref="PluginSource.CompareBasisNote"/>），
        /// 卡片上有新版时作悬停提示用。留空 -> 显示逻辑一个字节都不变（老调用点/自检样本零改动）。
        /// </summary>
        public string CompareNote { get; set; } = "";

        /// <summary>
        /// 远端最新提交的「短号 · 日期 · 作者」（<see cref="PluginSource.NewCommitNote"/>）。
        /// 摆出作者是为了证明读的是参与者们的提交、不按作者过滤。
        /// 留空 -> 老调用点/自检样本零改动。
        /// </summary>
        public string CommitNote { get; set; } = "";

        /// <summary>
        /// 「待确认」时这一次到底为什么（分类；说得清时为 <see cref="PluginSource.RefProbeFailure.None"/>）。
        /// 文案唯一实现处：<see cref="PluginSource.RefProbeFailureHint"/>（显示层只照抄，不许另写一套）。
        /// 默认 <see cref="PluginSource.RefProbeFailure.None"/> -> 老赋值点零改动。
        ///
        /// 注意：必须 <c>internal</c>（理由与 <see cref="GitRefUnknownText"/> 逐字同类）：本类是 <c>public</c>，
        ///   而 <c>PluginSource</c> 是 <c>internal static class</c> -> 其嵌套枚举
        ///   <see cref="PluginSource.RefProbeFailure"/> 的有效可访问性只在程序集内。写成 <c>public</c>
        ///   会让"可访问性低于成员"（CS0053）—— 与 <see cref="GitRefUnknownText"/> 保持同一口径。
        ///
        /// 注意：它只是诊断位、只喂悬停文案：不参与 <see cref="HasUpdate"/> / <see cref="Advisory"/> 等任何判定
        ///   （"有没有新版"仍只有 <c>PluginSource.DecideUpdate</c> 一处说了算；失败关闭不因它而变：
        ///   任何类别都不会报"有更新"）。
        /// </summary>
        internal PluginSource.RefProbeFailure FailureHint { get; set; } = PluginSource.RefProbeFailure.None;

        /// <summary>
        /// 可点开的提交链接（<see cref="PluginSource.CommitUrl"/>）；站点已受托管站白名单约束，
        /// 打开前仍会过 <c>PluginMarket.IsAllowedLinkUrl</c> 闸门。留空 -> 不放链接。
        /// </summary>
        public string CommitUrl { get; set; } = "";

        public string Published { get; set; } = "";
        /// <summary>
        /// 作者首次发版时间（镜像站 <c>time</c> 表里最早的那个版本时间）。
        /// 之所以单列而不复用 <see cref="Published"/>：后者是"最新版发布时间"，随每次发版变动，
        /// 而本字段要回答的是"这个插件什么时候出现的"，取自同一张表的另一端、一经发布就不再变。
        /// 老报告没有 <c>created</c> 时为<b>空串</b>（不是 null、不抛），由使用方自行决定"未知"怎么排。
        /// </summary>
        public string Created { get; set; } = "";
        /// <summary>新版本声明的 dsh 版本要求（没有则空）。</summary>
        public string NewRequirement { get; set; } = "";
        /// <summary>
        /// <see cref="NewRequirement"/> 的声明位置（<c>dsh.compatibility</c> / <c>dsh.engines</c> /
        /// <c>engines</c> / <c>peerDependencies</c>，无声明时空串），与它同源同判、必须成对使用。
        /// </summary>
        public string NewRequirementSource { get; set; } = "";
        public string Error { get; set; } = "";

        /// <summary>
        /// 查询失败时的**界面**文案：一律只给中性结论，绝不把 <see cref="Error"/> 原文摆上屏
        /// （那是小工具里 <c>error</c> 字段的原样摘录，多为英文原始异常文本）。
        /// 404 通常表示私有或本地插件，故单给一句更具体的结论；其余情况只说"取不到"。
        /// 原文不丢：它在 <see cref="ParseUpdateReport"/> 里已随 <c>Logger.NoteDiagnosis</c> 落盘
        /// （<c>Logger.Log</c> 是空实现、不落盘），排查时去异常日志看，界面不出技术细节。
        /// 本属性只喂显示层，不参与任何判定。
        /// </summary>
        public string ErrorText => Error.Length == 0 ? ""
            : Error.Contains("404") ? "下载来源里没有这个包（可能是私有/本地插件）"
            : "查询失败：暂时无法从下载来源获取";
    }

    /// <summary>
    /// 解析 check-plugin-updates.ps1 输出的 JSON；容错处理：前后的无关输出与损坏条目均跳过。
    /// <c>hasUpdate</c> 由 C# 侧以 VersionInfo.Compare 重算，脚本内的简易比较仅供命令行单独使用。
    ///
    /// 注意：「新版本要求」的判据不取自脚本的结论：脚本只提供该版本声明的原文摘录
    /// （<c>newDeclarationJson</c>），这里反序列化成 package.json 根对象后转调
    /// <see cref="VersionInfo.ExtractDshRequirement"/> —— 字段优先级（① <c>dsh.compatibility.dsh</c>
    /// -> ② <c>dsh.engines.dsh</c> -> ③ 顶层 <c>engines.dsh</c> -> ④ <c>peerDependencies</c> 取最高候选）
    /// 全局只有那一份。脚本过去自己写过一份（dsh.engines -> peerDependencies）并直接输出
    /// <c>newDshRequirement</c>/<c>newRequirementSource</c>，缺 ①③ -> 同一份声明在更新卡、本地列表、
    /// 插件市场三处可能得出不同结论。这两个字段从此只给命令行肉眼参考，界面不再读它们。
    /// </summary>
    public static List<PluginUpdate> ParseUpdateReport(string json)
    {
        var list = new List<PluginUpdate>();
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return list;
            int start = json.IndexOf('{');
            int end = json.LastIndexOf('}');
            if (start < 0 || end <= start) return list;

            using var doc = JsonDocument.Parse(json.Substring(start, end - start + 1));
            if (!doc.RootElement.TryGetProperty("packages", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;

            foreach (var e in arr.EnumerateArray())
            {
                try
                {
                    var u = new PluginUpdate
                    {
                        Name = Str(e, "name"),
                        Installed = Str(e, "installed"),
                        Latest = Str(e, "latest"),
                        Published = Str(e, "published"),
                        Created = Str(e, "created"),
                        Error = Str(e, "error"),
                    };
                    if (u.Name.Length == 0) continue;

                    // 界面只留中性结论（<see cref="PluginUpdate.ErrorText"/>）：这条 error 是小工具
                    //   <c>error</c> 字段的原样摘录（多为英文原始异常文本），技术细节一律不上屏
                    //   —— 但也不能丢，故在解析处随异常日志落盘留证（[WARN] 单行、不弹窗、不当异常）。
                    //   `Logger.Log` 与 `LogDiagnosis` 都是空实现，真落盘的入口只有 `NoteDiagnosis`。
                    //   逐条记、只记一次：本方法是每份报告唯一的解析入口，且**不重复**既有的那两条
                    //   `Logger.Log`（MainWindow.Tools.cs:121 只在整份报告一条都没解析出来时记 ok/out 摘要；
                    //   同文件 :245 只记条数统计）—— 两者都不含这里的单包原文，写法也不同。
                    // Git 源插件脚本不再去问 npm（那里只有 404），带固定标记回来 —— 这是预期结论，不记日志
                    // 判据收进 IsQueryFailure（与批次计数、自检同源一份），这里只转调；git-source: 前缀仍是预期结论
                    if (IsQueryFailure(u))
                        Logger.NoteDiagnosis($"插件更新查询：「{u.Name}」这一条没查成（界面只显示中性结论，原文如下）：{u.Error}");

                    u.HasUpdate = u.Error.Length == 0 && u.Latest.Length > 0 && u.Installed.Length > 0
                                  && VersionInfo.Compare(u.Latest, u.Installed) > 0;

                    // 判据只有一份：用脚本摘录的声明原文，转调 VersionInfo.ExtractDshRequirement。
                    //   requirement 与 source 必须同源同判 —— 悬停文案把两者并列显示，
                    //   来源取自另一套顺序（脚本旧口径）会让「要求」与「来源」对不上。
                    //   缺 newDeclarationJson（老版脚本 / 手工构造的样本）-> 保持 ("","")=未声明（失败关闭）。
                    var (req, src) = ExtractDeclarationRequirement(Str(e, "newDeclarationJson"));
                    u.NewRequirement = req;
                    u.NewRequirementSource = src;

                    list.Add(u);
                }
                catch { }
            }
        }
        catch (Exception ex) { Logger.LogError("PluginManager.ParseUpdateReport", ex); }
        return list;
    }

    /// <summary>「这条更新没查到」的唯一判据：非空 error，且不是 git 源的预期标记（"git-source:" 前缀）。日志、批次计数、自检三处同源转调，免得三套口径各说各话。</summary>
    internal static bool IsQueryFailure(PluginUpdate u)
        => u != null && u.Error.Length > 0 && !u.Error.StartsWith("git-source:", StringComparison.Ordinal);

    /// <summary>
    /// 把脚本摘录的声明原文（<c>newDeclarationJson</c>）反序列化成 package.json 根对象，
    /// 再转调 <see cref="VersionInfo.ExtractDshRequirement"/>。
    /// 纯解析、不联网、不抛：不是对象 / 解析失败 / 缺失一律降级为 <c>("", "")</c>（= 未声明）。
    /// </summary>
    private static (string Requirement, string Source) ExtractDeclarationRequirement(string declarationJson)
    {
        if (string.IsNullOrWhiteSpace(declarationJson)) return ("", "");
        try
        {
            using var d = JsonDocument.Parse(declarationJson);
            return d.RootElement.ValueKind == JsonValueKind.Object
                ? VersionInfo.ExtractDshRequirement(d.RootElement)
                : ("", "");
        }
        catch (Exception ex)
        {
            // 外部输入（镜像站数据经脚本转手），坏 JSON 只影响这一条的"要求"显示，不能拖垮整轮扫描
            Logger.LogError("PluginManager.ExtractDeclarationRequirement", ex);
            return ("", "");
        }
    }

    private static string Str(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

    /// <summary>
    /// GitHub Release信息（版本号与发布日期）
    /// </summary>
    public sealed class GitHubRelease
    {
        public string TagName { get; set; } = "";
        public string Name { get; set; } = "";
        public string PublishedAt { get; set; } = "";
        public bool IsPrerelease { get; set; }
        
        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? TagName : Name;
    }

    /// <summary>
    /// 把一个版本号集合整理成"从新到旧、稳定版在前、预发布沉底"的顺序（纯函数，便于自检）。
    ///
    /// 为什么稳定版与预发布要分开排：用户点这个下拉，绝大多数时候是要"退回上一版"，
    /// 把 0.9.0-rc.1 这类塞在最前面会让他以为装错了。比不出版本号的（例如自定义 tag）按原顺序沉底，
    /// 绝不因为解析不出来就被丢掉。
    /// </summary>
    public static List<string> SortVersionsNewestFirst(IEnumerable<string>? versions)
    {
        var list = (versions ?? Enumerable.Empty<string>())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct()
            .ToList();

        // 可比的 = VersionInfo.IsComparableVersion 为真（就是能比出版本大小的那些）
        var comparable = list.Where(VersionInfo.IsComparableVersion).ToList();
        var unknown = list.Where(v => !VersionInfo.IsComparableVersion(v)).ToList();

        // 预发布按 "版本号里带 -" 认（TrySplit 的语义即如此；IsComparableVersion 不含这个维度）
        var stable = comparable.Where(v => !v.Contains('-')).ToList();
        var pre = comparable.Where(v => v.Contains('-')).ToList();
        stable.Sort((a, b) => VersionInfo.Compare(b, a));
        pre.Sort((a, b) => VersionInfo.Compare(b, a));

        var result = new List<string>(stable.Count + pre.Count + unknown.Count);
        result.AddRange(stable);
        result.AddRange(pre);
        result.AddRange(unknown);   // 认不出的一律保留，按原顺序放最后，绝不丢弃
        return result;
    }

    /// <summary>
    /// 从 npm 源取一个包的历史版本（默认最近 15 个）。
    ///
    /// 为什么必须有这条：**绝大多数插件是 npm 源**（本机 16 个里 15 个是纯版本号声明），
    /// 只做 GitHub Releases 的话，插件页的"选版本重装"在实际机器上永远不出现 ——
    /// 现场就是这个结果：下拉一个都看不到。npm 源才是主路径。
    ///
    /// 取的是 registry 的 <c>/{name}</c> 文档里的 <c>versions</c> 键（不下载 tarball）。
    /// 版本按**版本号**从新到旧排序（不是发布时间），带 <c>-</c> 的预发布排在最后。
    /// </summary>
    public static async Task<List<string>> FetchNpmVersionsAsync(string packageName, GuardTarget target, int limit = 15)
    {
        var result = new List<string>();
        try
        {
            if (!IsValidPackageName(packageName)) return result;
            string registry = Registries.For(target).TrimEnd('/');
            string url = registry + "/" + Uri.EscapeDataString(packageName).Replace("%40", "@").Replace("%2F", "/");
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DSHGuard");
            string json = await http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("versions", out var versionsEl)
                || versionsEl.ValueKind != JsonValueKind.Object) return result;

            var all = new List<string>();
            foreach (var v in versionsEl.EnumerateObject())
                if (v.Name.Length > 0) all.Add(v.Name);

            result.AddRange(SortVersionsNewestFirst(all).Take(limit));
        }
        catch (Exception ex)
        {
            Logger.NoteDiagnosis("取 npm 版本列表失败（" + packageName + "）：" + ex.Message);
        }
        return result;
    }

    /// <summary>
    /// 桌面版（或 Web）某个插件"可以装哪些版本"——统一入口，UI 只认它。
    ///
    /// 两条来源：
    ///   · npm 源（绝大多数）⇒ 走 <see cref="FetchNpmVersionsAsync"/>，拿到版本号列表；
    ///   · git 源且是 GitHub ⇒ 走 <see cref="FetchGitHubReleasesAsync"/>，拿 tag；
    ///     非 GitHub 的 git 源（gitee 等）没有公开的版本列表接口 ⇒ 返回空，界面如实说明。
    /// 返回 (显示文本, 用于安装的 ref, 是否预发布)。
    /// </summary>
    public static async Task<List<(string Label, string Ref, bool Prerelease)>> FetchInstallableVersionsAsync(
        Plugin p, GuardTarget target, int limit = 15)
    {
        var result = new List<(string, string, bool)>();
        try
        {
            string spec = DepSpec(p.Name, p.ProfileDir);
            var kind = PluginSource.Classify(spec);

            if (kind == PluginSource.Kind.Registry)
            {
                foreach (string v in await FetchNpmVersionsAsync(p.Name, target, limit))
                    result.Add((v, v, v.Contains('-')));
                return result;
            }

            var (host, _) = ParseRepoSpec(GitSourceSpec(spec));
            if (string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var rel in await FetchGitHubReleasesAsync(spec, limit))
                    result.Add((rel.TagName, rel.TagName, rel.IsPrerelease));
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.FetchInstallableVersionsAsync", ex);
        }
        return result;
    }

    /// <summary>
    /// 从GitHub API获取仓库的releases列表（最近10个）。
    /// 只支持GitHub源的插件；非GitHub源或无法解析owner/repo时返回空列表。
    /// </summary>
    public static async Task<List<GitHubRelease>> FetchGitHubReleasesAsync(string? spec, int limit = 10)
    {
        var result = new List<GitHubRelease>();
        try
        {
            var (host, path) = ParseRepoSpec(spec);
            // 只支持GitHub
            if (string.IsNullOrEmpty(host) || !host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                return result;
            
            // 解析owner/repo
            var parts = path.Split('/');
            if (parts.Length < 2) return result;
            
            string owner = parts[0];
            string repo = parts[1];
            
            string url = $"https://api.github.com/repos/{owner}/{repo}/releases?per_page={Math.Min(limit, 100)}";
            
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DSHGuard");
            
            string json = await GitApiCache.GetStringAsync(http, url);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            
            if (root.ValueKind != System.Text.Json.JsonValueKind.Array) return result;
            
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                
                var release = new GitHubRelease();
                
                if (item.TryGetProperty("tag_name", out var tagEl) && tagEl.ValueKind == System.Text.Json.JsonValueKind.String)
                    release.TagName = tagEl.GetString() ?? "";
                
                if (item.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == System.Text.Json.JsonValueKind.String)
                    release.Name = nameEl.GetString() ?? "";
                
                if (item.TryGetProperty("published_at", out var pubEl) && pubEl.ValueKind == System.Text.Json.JsonValueKind.String)
                    release.PublishedAt = pubEl.GetString() ?? "";
                
                if (item.TryGetProperty("prerelease", out var preEl) && preEl.ValueKind == System.Text.Json.JsonValueKind.True)
                    release.IsPrerelease = true;
                
                if (!string.IsNullOrEmpty(release.TagName))
                    result.Add(release);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.FetchGitHubReleasesAsync", ex);
        }
        
        return result;
    }
}
