using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DSHGuard;

internal static partial class PluginSource
{
    /// <summary>最新一个**已发布**的发行版接口（仓库还没发过发行版时它回 404，即退回标签列表）。</summary>
    internal static string GuardLatestReleaseApiUrl()
        => $"https://api.github.com/repos/{GuardVersion.RepoOwner}/{GuardVersion.RepoName}/releases/latest";

    /// <summary>守护壳历史发行版列表接口（「选择版本」回滚下拉的数据源）。</summary>
    internal static string GuardReleasesListApiUrl(int limit)
        => $"https://api.github.com/repos/{GuardVersion.RepoOwner}/{GuardVersion.RepoName}/releases?per_page={limit}";

    /// <summary>守护壳发行版列表里的一条：标签名 / 是否预发布 / 安装包附件（无可用附件为 null）。</summary>
    internal sealed record GuardReleaseEntry(string Tag, bool Prerelease, GuardReleaseAsset? Asset);

    /// <summary>
    /// 解析守护壳发行版列表报文（纯函数，便于自检）：每条取 <c>tag_name</c> / <c>prerelease</c>，
    /// 并在 <c>assets</c> 里挑安装包附件 —— 与「立即更新」的 <see cref="ParseGuardSetupAsset"/>
    /// **同一套判据与闸门**（<see cref="LooksLikeGuardSetupName"/> 认名、
    /// <see cref="PluginMarket.IsAllowedLinkUrl"/> 过地址白名单、size/digest 原样带上），
    /// 精确名 <c>DSHGuard-Setup-{tag}.exe</c> 优先，否则第一个能过的；都没有则该条 Asset 为 null。
    /// 读不成 / 不是数组 ⇒ 空表，绝不抛。
    /// </summary>
    internal static List<GuardReleaseEntry> ParseGuardReleasesJson(string? json, int limit)
    {
        var list = new List<GuardReleaseEntry>();
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return list;
            using var doc = System.Text.Json.JsonDocument.Parse(json!);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) return list;
            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                if (list.Count >= limit) break;
                if (rel.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                string tag = rel.TryGetProperty("tag_name", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String
                    ? (t.GetString() ?? "").Trim() : "";
                if (tag.Length == 0) continue;
                bool pre = rel.TryGetProperty("prerelease", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.True;

                GuardReleaseAsset? hotAsset = null;
                GuardReleaseAsset? setupAsset = null;
                string preferHot = "DSHGuard-Portable-" + tag + ".zip";
                string preferSetup = "DSHGuard-Setup-" + tag + ".exe";
                if (rel.TryGetProperty("assets", out var assets) && assets.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var a in assets.EnumerateArray())
                    {
                        if (a.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                        string name = AssetStr(a, "name");
                        bool isHot = LooksLikeGuardPortableName(name);
                        bool isSetup = !isHot && LooksLikeGuardSetupName(name);
                        if (!isHot && !isSetup) continue;
                        string url = AssetStr(a, "browser_download_url");
                        if (url.Length == 0 || !PluginMarket.IsAllowedLinkUrl(url)) continue;
                        var cand = new GuardReleaseAsset
                        {
                            Name = name, Url = url, Size = AssetLong(a, "size"),
                            Sha256 = ParseSha256Digest(AssetStr(a, "digest")),
                            IsHotPatch = isHot,
                        };
                        if (isHot)
                        {
                            bool isExact = name.Equals(preferHot, StringComparison.OrdinalIgnoreCase);
                            if (hotAsset == null || (isExact && !name.Equals(hotAsset.Name, StringComparison.OrdinalIgnoreCase)))
                                hotAsset = cand;
                        }
                        else
                        {
                            bool isExact = name.Equals(preferSetup, StringComparison.OrdinalIgnoreCase);
                            if (setupAsset == null || (isExact && !name.Equals(setupAsset.Name, StringComparison.OrdinalIgnoreCase)))
                                setupAsset = cand;
                        }
                    }
                }
                GuardReleaseAsset? asset = hotAsset ?? setupAsset;
                list.Add(new GuardReleaseEntry(tag, pre, asset));
            }
        }
        catch (Exception ex) { Logger.LogError("PluginSource.ParseGuardReleasesJson", ex); }
        return list;
    }

    /// <summary>
    /// 拉守护壳历史发行版列表（「选择版本」回滚下拉用）：网络失败返回空表（界面如实写"查不到"），绝不抛。
    /// </summary>
    public static async Task<List<GuardReleaseEntry>> FetchGuardReleasesAsync(int limit = 12)
    {
        try
        {
            string json = await GetJsonAsync(GuardReleasesListApiUrl(limit));
            return ParseGuardReleasesJson(json, limit);
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginSource.FetchGuardReleasesAsync", ex);
            return new List<GuardReleaseEntry>();
        }
    }

    /// <summary>标签列表接口（发行版还没发出来时的兜底；每页条数沿用四家实测上限 <see cref="RefListPageSize"/>）。</summary>
    private static string GuardTagListApiUrl()
        => $"https://api.github.com/repos/{GuardVersion.RepoOwner}/{GuardVersion.RepoName}/tags?per_page={RefListPageSize}";

    /// <summary>
    /// 守护壳的下载页地址（界面上一律不出现网址，这里只交给系统浏览器打开）。
    /// 站点与仓库坐标全是本程序自己写死的常量（<see cref="GuardVersion.RepoOwner"/> /
    /// <see cref="GuardVersion.RepoName"/>），**不取远端报文里的任何字段** —— 外部输入不参与拼地址。
    /// 打开前仍要过 <c>PluginMarket.IsAllowedLinkUrl</c> 闸门（该 host 在白名单内）。
    /// </summary>
    public static string GuardReleasesPageUrl()
        => $"https://github.com/{GuardVersion.RepoOwner}/{GuardVersion.RepoName}/releases";

    /// <summary>本程序仓库主页（点 Star 用）。与 <see cref="GuardReleasesPageUrl"/> 的区别只是路径：
    /// 那个是发行版列表、这个是仓库首页。host 在 <see cref="PluginMarket.IsAllowedLinkUrl"/> 白名单内。</summary>
    public static string GuardRepoPageUrl()
        => $"https://github.com/{GuardVersion.RepoOwner}/{GuardVersion.RepoName}";

    /// <summary>
    /// 发行版报文里的标签名（字段 <c>tag_name</c>；读不出返回空串，绝不抛）。
    /// 只读这一个字段：其余字段（说明、附件、预发布标记）本壳不用，读它们只会多一处会过时的判据。
    /// </summary>
    internal static string ParseReleaseTagName(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return "";
            using var doc = System.Text.Json.JsonDocument.Parse(json!);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return "";
            if (!root.TryGetProperty("tag_name", out var t)
                || t.ValueKind != System.Text.Json.JsonValueKind.String) return "";
            return (t.GetString() ?? "").Trim();
        }
        catch { return ""; }
    }

    /// <summary>
    /// 标签列表报文里"最新的那个**能当版本号读**的标签名"（纯函数；自检可喂样本断言，不发真请求）。
    ///
    /// 两点刻意如此：
    ///   · 只认能读成版本号的标签（<c>nightly</c> / <c>latest</c> 这类名字不参与）——
    ///     否则一个非版本标签就会被当成"最新版"，比不报还糟；
    ///   · 比大小走 <see cref="VersionInfo.Compare"/>（项目里既有的那一份 semver 比较，判据只有一处），
    ///     它按数字段比，所以 <c>1.10</c> 大于 <c>1.9</c>（字符串比会得出相反的结论）。
    /// 认得的形状与 <see cref="LooksLikeRefListJson"/> 完全一致（根数组，或 bitbucket 那种 <c>values</c>）。
    /// 读不出列表、或列表里一个可比标签都没有，一律返回空串（失败关闭，交给调用方判 Unknown）。
    /// </summary>
    internal static string PickNewestVersionTag(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return "";
            using var doc = System.Text.Json.JsonDocument.Parse(json!);
            var root = doc.RootElement;
            System.Text.Json.JsonElement arr;
            if (root.ValueKind == System.Text.Json.JsonValueKind.Array) arr = root;
            else if (root.ValueKind == System.Text.Json.JsonValueKind.Object
                     && root.TryGetProperty("values", out var vals)
                     && vals.ValueKind == System.Text.Json.JsonValueKind.Array) arr = vals;
            else return "";

            string best = "";
            foreach (var e in arr.EnumerateArray())
            {
                if (e.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                if (!e.TryGetProperty("name", out var n) || n.ValueKind != System.Text.Json.JsonValueKind.String) continue;
                string cand = GuardVersion.NormalizeTag(n.GetString());
                if (!VersionInfo.IsComparableVersion(cand)) continue;
                if (best.Length == 0 || VersionInfo.Compare(cand, best) > 0) best = cand;
            }
            return best;
        }
        catch { return ""; }
    }

    /// <summary>
    /// 查守护壳（本程序）有没有新版本。数据源是本程序自己的发行版页，与"运行中的 DSH"那张卡
    /// （引擎的版本，走 npm 版本查询）**完全是两件事**，两条查询互不影响。
    ///
    /// 三态（失败关闭，见 <see cref="GuardUpdateVerdict"/>）：
    ///   · <see cref="GuardUpdateVerdict.NewerAvailable"/> —— 拿到远端版本，且它比本机新；
    ///   · <see cref="GuardUpdateVerdict.UpToDate"/> —— 拿到远端版本，且它不比本机新（含相同）；
    ///   · <see cref="GuardUpdateVerdict.Unknown"/> —— 没问成 / 没得比（超时、断网、站点限流、
    ///     仓库还没有发行版与版本标签、报文读不懂）。**这一档绝不许被说成"已是最新"**：
    ///     把"问不出来"报成"已是最新"就是谎报，用户会因此错过真正的更新。
    ///
    /// 查询顺序：先问最新发行版（那才是用户真能下载的东西），仓库还没发过发行版（404）时退回标签列表。
    /// 404 在发行版接口上是**远端给的答案**（"还没有已发布的发行版"），不是失败，故就地处置、不记日志。
    ///
    /// 日志口径与既有的两条查询路**逐条一致**（判据同一份，级别也就同一档）：
    ///   · 用户网络类失败（超时 / 断网 / 限流 / 未登录 / 远端 5xx），即单行
    ///     <see cref="Logger.NoteDiagnosis"/>（[WARN]），不写 [ERROR] —— 断网时不该把一次普通查询
    ///     记成"本次运行出过异常"（<see cref="Logger.HasFailureEvidence"/> 会被点亮）；
    ///   · 本壳判据类失败（HTTP 通了却读不出标签列表），即仍落 <see cref="Logger.LogError"/>，不降噪；
    ///   · 列表读得懂、只是没有可比的版本标签（仓库刚建、还没打版本号），即中性 [WARN] 一行留证。
    /// 纯网络操作，绝不抛；<paramref name="Version"/> 在拿不准时为空串。
    /// </summary>
    public static async Task<(GuardUpdateVerdict Verdict, string Version, RefProbeFailure Failure)>
        FetchGuardLatestReleaseAsync()
    {
        var detail = await FetchGuardLatestReleaseDetailedAsync();
        return (detail.Verdict, detail.Version, detail.Failure);
    }

    /// <summary>
    /// 与 <see cref="FetchGuardLatestReleaseAsync"/> **同一次查询**（同一发请求、同一份判据），
    /// 额外带回「这一版有没有可直接下载的安装包」。
    ///
    /// 为什么要合并成一次查询：查版本与找安装包读的是**同一份报文**（发行版接口的
    /// <c>tag_name</c> 与 <c>assets</c>），拆成两次调用就会变成两次请求 + 两份可能互相打架的结论
    /// —— 本项目反复栽在"两份会漂移的判据"上。旧方法（三态元组）原样保留并转调这里，
    /// 既有调用点与自检一句都不用改。
    ///
    /// <c>Asset</c> 为 null 的含义是"这次没有可自动安装的东西"，**不是错误**：
    /// 发行版没发、附件还没上传、附件名对不上安装包命名、地址没过白名单闸门 —— 一律 null，
    /// 由界面退回"打开下载页"那条老路（拿不到直链绝不许报错、更不许拦着用户）。
    /// </summary>
    public static async Task<(GuardUpdateVerdict Verdict, string Version, RefProbeFailure Failure,
                              GuardReleaseAsset? Asset)>
        FetchGuardLatestReleaseDetailedAsync()
    {
        // 站点与"问到第几步"放在 try 外：兜底的两条 catch 要说清是哪一步问不成。
        const string Host = "github.com";
        string step = "① 发行版接口";

        try
        {
            string json;
            try
            {
                json = await GetJsonAsync(GuardLatestReleaseApiUrl());
            }
            catch (System.Net.Http.HttpRequestException ex404)
                when (ex404.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // 404 = 远端明确说"还没有已发布的发行版"。这是远端给的答案（不是问不出来），
                // 也是仓库刚建、发行版还没发出来的正常情形，故不记日志、直接退回标签列表兜底。
                json = "";
            }

            string tag = ParseReleaseTagName(json);
            // 优先取局内免向导热更新包（DSHGuard-Portable-*.zip），旧发行版则回退安装包（DSHGuard-Setup-*.exe）。
            var asset = ParseGuardHotUpdateAsset(json);
            // 注意：发行版标签名读不出来（字段变了 / 报文不是发行版）与"读出来了却读不成版本号"
            //   （例如标签写成 nightly）都**不在这里下结论** —— 一律继续走标签列表兜底。
            //   少这一层，一个非版本标签就会被当成"最新版"顶到界面上（比不报还糟）。
            var releaseVerdict = GuardVersion.Judge(tag);
            if (tag.Length > 0 && releaseVerdict != GuardUpdateVerdict.Unknown)
                return (releaseVerdict, GuardVersion.NormalizeTag(tag), RefProbeFailure.None, asset);

            // —— ② 兜底：标签列表。发行版没发出来（或报文里读不出标签名）时靠它拿版本号 ——
            step = "② 标签列表接口";
            string tags = await GetJsonAsync(GuardTagListApiUrl());
            string newest = PickNewestVersionTag(tags);
            // 退回标签列表说明发行版这一版不可用（没发 / 读不出），附件自然也没有 ⇒ 回 null。
            // 这一档界面照旧"能报版本、但不能自动装"，退回打开下载页那条老路。
            if (newest.Length > 0)
                return (GuardVersion.Judge(newest), newest, RefProbeFailure.None, null);

            // HTTP 通了却拿不到能当版本号读的标签，分两种，绝不能混：
            //   · 列表读得懂、只是没有可比标签 ⇒ 远端确实还没打版本号，中性一行 [WARN] 留证（不是本壳的错）；
            //   · 这坨东西根本不是列表（HTML / 站点改版 / 半截响应）⇒ 本壳判据出问题，落 [ERROR] 不降噪。
            if (LooksLikeRefListJson(tags))
            {
                Logger.NoteDiagnosis($"查守护壳新版本没能得出结论（{step}，host={Host}，"
                                   + $"repo={GuardVersion.RepoOwner}/{GuardVersion.RepoName}）："
                                   + "远端没有可比对的版本标签或发行版 ⇒ 判 Unknown（界面写「暂时无法确定」，不报最新）");
                return (GuardUpdateVerdict.Unknown, "", RefProbeFailure.None, null);
            }
            Logger.LogError("PluginSource.FetchGuardLatestReleaseAsync",
                new InvalidDataException($"标签列表接口返回 200 但读不出标签列表"
                                       + $"（host={Host}，repo={GuardVersion.RepoOwner}/{GuardVersion.RepoName}）⇒ 判 Unknown"));
            return (GuardUpdateVerdict.Unknown, "", RefProbeFailure.Shape, null);
        }
        catch (Exception ex) when (IsRefProbeNetworkNoise(ex))
        {
            // 用户网络 / 站点不可达 / 配额 / 未登录：不是本壳的错误，即单行中性诊断（[WARN]），不写 [ERROR]。
            Logger.NoteDiagnosis($"查守护壳新版本没能问成（{step}，host={Host}，"
                               + $"repo={GuardVersion.RepoOwner}/{GuardVersion.RepoName}）："
                               + $"{ex.GetType().Name}: {ex.Message} ⇒ 判 Unknown（界面写「暂时无法确定」）");
            // 类别：403/429 -> RateLimited、401 -> Unauthorized、5xx -> Server、网络类，即 Network
            //（与 IsRefProbeNetworkNoise 同一个分类器；本 catch 是被它筛进来的，即类别必不为 None）。
            return (GuardUpdateVerdict.Unknown, "", ClassifyRefProbeFailure(ex), null);
        }
        catch (Exception ex)
        {
            // 兜底：真错误（本壳判据/代码问题）仍落 [ERROR]，不降噪。
            Logger.LogError("PluginSource.FetchGuardLatestReleaseAsync", ex);
            return (GuardUpdateVerdict.Unknown, "", RefProbeFailure.Shape, null);
        }
    }

    /// <summary>自检用：造一段假的锁文件文本。</summary>
    internal static string SampleLock(string pkg, string commit)
        => $"lockfileVersion: '9.0'\n\nimporters:\n\npackages:\n\n  {pkg}@github:o/r:\n    resolution: {{commit: {commit}}}\n";

    // ══════════════════════════════════════════════════════════════════════════
    //  守护壳自身：应用内更新（拿安装包直链 → 下载 → 校验 → 交给安装器）
    //
    //  为什么这一整块落在 PluginSource.cs：
    //    · 它本来就持有发行版接口那一发查询（同一份报文里的 assets 数组就在这里读），
    //      挪到界面文件就等于把"解析报文"与"使用报文"拆到两处，是两份会漂移的判据；
    //    · 本单只许改两个文件、不许新建 .cs，纯函数放哪边都行，
    //      那就放在**读报文的那一边**（离数据最近），界面文件只负责显示与流程。
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 发行版里挑出来的一个安装包附件。
    /// <para>
    /// <see cref="Url"/> 与 <see cref="Name"/> 都是**远端报文里的原值**，本类不拼、不改、
    /// 不转义 —— 外部输入只被"读"和"校验"，从不被用来"构造"地址。构造地址是投毒的入口，
    /// 这里连一个 <c>string.Format</c> 都不给。
    /// </para>
    /// </summary>
    internal sealed class GuardReleaseAsset
    {
        /// <summary>附件文件名（远端原值；界面上一律不出现，只用于落盘与核对）。</summary>
        public string Name { get; init; } = "";

        /// <summary>附件直链（远端原值，已过 <see cref="PluginMarket.IsAllowedLinkUrl"/> 闸门）。</summary>
        public string Url { get; init; } = "";

        /// <summary>远端申报的字节数；<c>&lt;= 0</c> 表示远端没给（这一档不拿它做判据）。</summary>
        public long Size { get; init; }

        /// <summary>
        /// 远端申报的 SHA-256（64 位小写十六进制）；空串表示发行版没给 <c>digest</c> 字段。
        /// <para>
        /// 取自 api.github.com 直连报文的 <c>assets[].digest</c>（形如 <c>sha256:&lt;hex&gt;</c>）。
        /// 报文本身**只走直连、不走镜像**，所以这个值可以拿来校验经镜像取回的字节：
        /// 镜像能换文件、改不了这里的摘要。大小与 MZ 头挡不住"同尺寸替换"，摘要才挡得住。
        /// </para>
        /// </summary>
        public string Sha256 { get; init; } = "";

        /// <summary>是否为局内热更新便携包（ZIP）；false 表示传统 Inno Setup 安装包（EXE）。</summary>
        public bool IsHotPatch { get; init; }
    }

    /// <summary>
    /// 解析 GitHub 附件的 <c>digest</c> 字段（纯函数，绝不抛）：只认 <c>sha256:</c> 前缀 + 64 位十六进制，
    /// 其余一律返回空串（= "远端没给摘要"，由调用方按"无法校验"处理，绝不当成"校验通过"）。
    /// </summary>
    internal static string ParseSha256Digest(string? digest)
    {
        string d = (digest ?? "").Trim();
        const string prefix = "sha256:";
        if (!d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return "";
        string hex = d.Substring(prefix.Length).Trim().ToLowerInvariant();
        if (hex.Length != 64) return "";
        foreach (char c in hex)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return "";
        return hex;
    }

    /// <summary>
    /// 摘要关的判定（纯函数，自检可逐格断言）。
    /// <list type="bullet">
    /// <item>本地哈希算不出 ⇒ 失败（读不了的文件不许执行）；</item>
    /// <item>远端有摘要 ⇒ 必须相等；</item>
    /// <item>远端无摘要 + 直连 ⇒ 放行（信任面 = GitHub 本身，与加镜像前一致）；</item>
    /// <item>远端无摘要 + 镜像 ⇒ 失败（镜像取回的字节无从校验）。</item>
    /// </list>
    /// </summary>
    internal static (bool Ok, string Message, string Raw) JudgeGuardSetupDigest(
        string? expectedSha256, string? actualSha256, bool viaMirror)
    {
        string exp = (expectedSha256 ?? "").Trim().ToLowerInvariant();
        string act = (actualSha256 ?? "").Trim().ToLowerInvariant();
        if (act.Length != 64)
            return (false, "安装包校验没能完成，已放弃本次更新", "本地 SHA-256 计算失败");
        if (exp.Length == 64)
        {
            return string.Equals(exp, act, StringComparison.Ordinal)
                ? (true, "", $"SHA-256 校验通过（{act.Substring(0, 12)}…，{(viaMirror ? "经镜像" : "直连")}）")
                : (false, "安装包校验失败（内容与发行版不一致），已放弃本次更新",
                   $"SHA-256 不符：期望 {exp}，实得 {act}（{(viaMirror ? "经镜像" : "直连")}）");
        }
        return viaMirror
            ? (false, "经镜像下载的安装包无法校验，已放弃本次更新，请到下载页手动下载",
               "发行版未提供 SHA-256 摘要，且本次经第三方镜像取回 ⇒ 无从校验，拒绝执行")
            : (true, "", "发行版未提供 SHA-256 摘要；本次为 GitHub 直连，按直连信任放行");
    }


    /// <summary>
    /// 安装包的文件名规则（纯函数，自检可断言）——与 <c>installer\DSHGuard.iss</c> 的
    /// <c>OutputBaseFilename</c>（<c>DSHGuard-Setup-{#AppVersion}</c>）和
    /// <c>installer\build-installer.ps1</c> 的产物名（<c>dist\DSHGuard-Setup-&lt;版本&gt;.exe</c>）
    /// 逐字对齐：<c>DSHGuard-Setup-1.1.exe</c>。
    ///
    /// 为什么按前缀 + 后缀认，而不是按版本号精确匹配：版本号的写法在远端可能带 <c>v</c> 前缀
    /// 或第三位（本壳 <see cref="GuardVersion.NormalizeTag"/> 就是为这件事存在的），
    /// 拿版本号去拼文件名等于"用本壳的猜法去认远端的文件"，猜错就白等一场。
    /// 只认"这是本程序的安装包"这一件事，版本对不对交给 <see cref="GuardVersion.Judge"/>。
    /// </summary>
    internal static bool LooksLikeGuardSetupName(string? name)
    {
        string n = (name ?? "").Trim();
        return n.StartsWith("DSHGuard-Setup-", StringComparison.OrdinalIgnoreCase)
            && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && n.Length > "DSHGuard-Setup-.exe".Length;
    }

    /// <summary>局内免向导热更新包的文件名规则（<c>DSHGuard-Portable-&lt;版本&gt;.zip</c>）。</summary>
    internal static bool LooksLikeGuardPortableName(string? name)
    {
        string n = (name ?? "").Trim();
        return n.StartsWith("DSHGuard-Portable-", StringComparison.OrdinalIgnoreCase)
            && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            && n.Length > "DSHGuard-Portable-.zip".Length;
    }

    /// <summary>
    /// 从发行版报文优先选取局内热更新便携包（<c>IsHotPatch = true</c>），若无则自动回退传统安装包。
    /// </summary>
    internal static GuardReleaseAsset? ParseGuardHotUpdateAsset(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(json!);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            if (!root.TryGetProperty("assets", out var arr)
                || arr.ValueKind != System.Text.Json.JsonValueKind.Array) return null;

            GuardReleaseAsset? bestHot = null;
            foreach (var a in arr.EnumerateArray())
            {
                if (a.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                string name = AssetStr(a, "name");
                if (!LooksLikeGuardPortableName(name)) continue;
                string url = AssetStr(a, "browser_download_url");
                if (url.Length == 0 || !PluginMarket.IsAllowedLinkUrl(url)) continue;

                var cand = new GuardReleaseAsset
                {
                    Name = name, Url = url, Size = AssetLong(a, "size"),
                    Sha256 = ParseSha256Digest(AssetStr(a, "digest")),
                    IsHotPatch = true,
                };
                if (bestHot == null
                    || (bestHot.Size <= 0 && cand.Size > 0)
                    || (bestHot.Size <= 0 && cand.Size <= 0
                        && string.CompareOrdinal(cand.Name, bestHot.Name) < 0))
                    bestHot = cand;
            }
            if (bestHot != null) return bestHot;
        }
        catch { return null; }

        return ParseGuardSetupAsset(json);
    }

    /// <summary>附件字段里的字符串（读不出返回空串；纯函数，绝不抛）。</summary>
    private static string AssetStr(System.Text.Json.JsonElement o, string key)
    {
        try
        {
            if (!o.TryGetProperty(key, out var v)) return "";
            return v.ValueKind == System.Text.Json.JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
        }
        catch { return ""; }
    }

    /// <summary>附件字段里的整数（读不出或不是数字返回 0；纯函数，绝不抛）。</summary>
    private static long AssetLong(System.Text.Json.JsonElement o, string key)
    {
        try
        {
            if (!o.TryGetProperty(key, out var v)) return 0;
            return v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetInt64(out long n) ? n : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 从发行版报文里挑出安装包附件（纯函数，可喂样本断言，不发真请求）。
    ///
    /// 三道关，缺一不可：
    ///   ① 只认 <c>assets</c> 数组里 <see cref="LooksLikeGuardSetupName"/> 认得的名字；
    ///   ② 地址必须是 https 且过 <see cref="PluginMarket.IsAllowedLinkUrl"/> 闸门
    ///      —— 与插件卡片、插件市场、下载页**同一道闸门、同一个判据**，
    ///      不为下载另开一套白名单（那样就会出现"两处放行范围不一样"的经典漂移）；
    ///   ③ 名字与地址任一为空即丢弃。
    ///
    /// 失败关闭：读不懂、没有附件、名字都不认得、闸门不放行 ⇒ **返回 null**（不是抛、也不是报错）。
    /// 调用方拿到 null 一律退回"打开下载页"，用户照旧能装上，只是多两步。
    /// </summary>
    internal static GuardReleaseAsset? ParseGuardSetupAsset(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(json!);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            if (!root.TryGetProperty("assets", out var arr)
                || arr.ValueKind != System.Text.Json.JsonValueKind.Array) return null;

            GuardReleaseAsset? best = null;
            foreach (var a in arr.EnumerateArray())
            {
                if (a.ValueKind != System.Text.Json.JsonValueKind.Object) continue;

                string name = AssetStr(a, "name");
                if (!LooksLikeGuardSetupName(name)) continue;

                string url = AssetStr(a, "browser_download_url");
                // ⚠ 闸门：地址是外部输入。认不出 / 不放行 -> 丢弃这一个附件（继续看下一个），
                //   绝不因为一个坏附件就把整次更新判失败。
                if (url.Length == 0 || !PluginMarket.IsAllowedLinkUrl(url)) continue;

                var cand = new GuardReleaseAsset
                {
                    Name = name, Url = url, Size = AssetLong(a, "size"),
                    Sha256 = ParseSha256Digest(AssetStr(a, "digest")),
                };
                // 多个都认得时取一个稳定的答案：先看谁带了可用大小（能拿它做校验），
                // 都一样就按名字定序，保证同一份报文每次挑到同一个附件。
                if (best == null
                    || (best.Size <= 0 && cand.Size > 0)
                    || (best.Size <= 0 && cand.Size <= 0
                        && string.CompareOrdinal(cand.Name, best.Name) < 0))
                    best = cand;
            }
            return best;
        }
        catch { return null; }
    }

    // ══════════════ 应用内更新的进度模型（纯函数，便于自检） ══════════════

    /// <summary>
    /// 守护壳自身更新的进度里程碑。
    ///
    /// 设计沿 <c>StartupProgress</c> 的同一套思路（**阶段百分比 = 真正走到的里程碑**，
    /// 等待时长只做渐近映射、绝不当进度用），但两处刻意不同：
    ///
    ///   · <b>下载档是真进度</b>：按"已收字节 / 总字节"算，不是按等待秒数。
    ///     本项目明确批评过"已等秒数当进度"（见 <c>StartupProgress</c> 的类注释），
    ///     68 MB 的下载更是唯一一个**有确切分母**的阶段 —— 有真数就该用真数。
    ///   · <b>100 只由完成信号给出</b>（见下面的 Done）：下载那一档即使收到全部字节，
    ///     也停在 <see cref="DownloadDone"/>（84），把后面的核对与交接如实留出来。
    ///
    /// 本模型**不需要** <c>StartupProgress.Creep</c> 那种"卡住也在爬"的蠕行值，理由是结构上的：
    ///   · 有确切分母的那一档（下载）走真字节数，凭空往上爬就是骗人；
    ///   · 其余各档（开始查 / 核对 / 就绪 / 交接）在本流程里都是**瞬时**的阶段切换，
    ///     不存在"停在这一档等很久"的情形；
    ///   · 真正可能停很久的是下载本身，而它有停滞闸兜底（连续 30 秒没有新字节即判失败），
    ///     所以"停在原地"在界面上最多持续 30 秒就会被一个如实的失败结论取代。
    /// 三档合起来的效果就是：**进度条不会在没进展的时候自己往上爬**。
    ///
    /// 各档为什么取这些数：
    ///   · Check = 4 —— 一次 12 秒上限的接口查询，是最短的一段，却不该显示 0%；
    ///   · Download = 10 → 84 —— 占绝对大头（68 MB），给足区间才看得出"在动"；
    ///   · Verify  = 88 —— 核对接收到的东西（文件名与大小）；
    ///   · Ready   = 94 —— 文件已就绪，等用户确认（这一刻还没退出程序）；
    ///   · Done    = 100 —— 唯一的完成信号，只在流程真正走完时才写。
    /// </summary>
    internal static class GuardUpdateProgress
    {
        /// <summary>正在检查有没有新版本。</summary>
        public const double Check = 4;

        /// <summary>下载起点（总大小已知、还没收到第一个字节）。</summary>
        public const double Download = 10;

        /// <summary>下载终点：占到 84%，剩下的留给核对与交接。</summary>
        public const double DownloadDone = 84;

        /// <summary>正在核对文件（大小与文件名）。</summary>
        public const double Verify = 88;

        /// <summary>文件已就绪，等用户确认退出并安装。</summary>
        public const double Ready = 94;

        /// <summary>完成。只由真正的完成信号显式给出；中止路径一律不给这个值。</summary>
        public const double Done = 100;

        /// <summary>
        /// 下载进度（纯函数）：<paramref name="total"/> 未知（≤0）时返回起点
        /// <see cref="Download"/>（**不猜分母**，宁可停在起点也不编一个假比例）；
        /// 其余按已收字节线性映射到 [Download, DownloadDone]，越界夹住。
        /// </summary>
        public static double DownloadPercent(long received, long total)
        {
            if (total <= 0) return Download;
            if (received <= 0) return Download;
            double frac = (double)received / total;
            if (frac > 1.0) frac = 1.0;
            return Download + (DownloadDone - Download) * frac;
        }
    }

    // ══════════════ 安装包的落盘位置与"不留残留" ══════════════
    //
    // 为什么下到临时目录、而不是程序目录：程序目录是**安装过的位置**，升级时安装器要整个覆盖它，
    // 往里塞一个 68 MB 的安装包既污染安装、又会在卸载后留下孤儿文件。
    //
    // 为什么还要专门开一个子目录：直接扔在临时目录根下，会混进别人的文件里，
    // "清自己那一份"就变成了"在几百个陌生文件里挑"，既不敢删、也删不干净。
    // 独占一个 <临时目录>\DSHGuard-Update\ ⇒ 清理只需对这个目录整体动手。
    //
    // 三处收尾（都在这两个文件里，不依赖任何别的模块）：
    //   ① 下载中断 / 校验失败 / 用户取消 ⇒ 当场删（见 DownloadGuardSetupAsync 的 catch 与 finally）；
    //   ② 交给安装器之前**不删**（安装器正要用它），故退出前留下；
    //   ③ 程序每次启动时补删上一轮留下的整只目录（SweepGuardUpdateStaging），
    //      这是唯一能兜住"安装器最终没跑成 / 用户中途关掉向导"的那一层 ——
    //      没有它就会留下 68 MB 的孤儿安装包（本项目刚被 *_pacquet-stage_* 那类残留坑过）。

    /// <summary>安装包的专用暂存目录：<c>&lt;用户临时目录&gt;\DSHGuard-Update</c>。</summary>
    internal static string GuardUpdateStagingDir
        => Path.Combine(ProcessEnv.UserTempDir, "DSHGuard-Update");

    /// <summary>局内热更新包的解包暂存子目录。</summary>
    internal static string GuardUpdateHotExtractDir
        => Path.Combine(GuardUpdateStagingDir, "extracted");

    /// <summary>删掉一个暂存文件（幂等、绝不抛）。返回是否确实不在磁盘上了。</summary>
    internal static bool DeleteStagedGuardSetup(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return true;
            if (File.Exists(path)) File.Delete(path);
            return !File.Exists(path);
        }
        catch { return false; }
    }

    // ── 「这一轮更新到底装成了没有」的记账（防"更新到一半"最要紧的一层）──
    //
    // 为什么必须有它：安装包交给安装器之后，本程序就退出了 —— 从那以后发生什么（用户中途关掉向导、
    // 安装器报错、装到一半断电）本程序**一无所知**。而下一次启动时，用户看到的可能是一个
    // "还是旧版本、但也不知道上次怎么了"的壳，这才是真正会让人误以为"更新坏了"的情形。
    //
    // 做法：退出之前先把"打算装到哪个版本"写进暂存目录；下次启动时读回来跟**当前真实版本**比一次，
    // 三种结果如实分开报：
    //   · 当前版本 == 目标 ⇒ 上次更新成功（中性一行，不必打扰用户）；
    //   · 当前版本 <  目标 ⇒ 上次**没装成**，界面明确说"上次更新没有完成，可以再试一次"；
    //   · 版本读不出来 ⇒ 只报"上次更新没有确认完成"，不编结论。
    // 无论哪种，读完就把记账删掉，不会年复一年地重复报同一件事。

    /// <summary>更新记账的文件名（放在暂存目录里，随该目录一起被清掉）。</summary>
    private const string PendingUpdateFileName = "pending-update.txt";

    /// <summary>断电等极端情况用的一键恢复脚本名（与安装包同放在暂存目录里）。</summary>
    private const string RecoveryCmdName = "恢复更新.cmd";

    /// <summary>当前这一版程序的备份文件名（更新前复制，见 <see cref="BackupCurrentGuardExe"/>）。</summary>
    private const string PreviousExeName = "DSHGuard-上一版.exe";

    /// <summary>
    /// 更新**之前**把当前这一版程序复制一份到暂存目录。返回是否成功（失败不阻断更新）。
    ///
    /// <b>这是"断电冗余"里最要紧的一件东西</b>：覆盖安装期间断电 / 蓝屏，最坏的结局是
    /// 安装目录里的 <c>DSHGuard.exe</c> 只被替换了一半。那一刻本程序**根本起不来** ——
    /// "下次启动时告知用户"这条兜底自然也就无从谈起，因为要告知的那个程序自己都启动不了。
    /// 磁盘上唯一还能救场的东西就是这份**更新前、确定能用**的旧版程序：
    /// 用户双击它就能回到旧版本，或者直接重跑同目录里的安装包把程序修回来。
    ///
    /// 复制的是**当前正在运行的 exe 本身**（<see cref="GuardPaths.ExeDir"/> 下的主程序），
    /// 用 <c>FileShare.ReadWrite</c> 打开源文件：Windows 允许读取正在运行的 exe，
    /// 这样可以确保拿到的是一份**完整、且本机验证过能跑**的二进制（就是此刻正在跑的这一份）。
    ///
    /// 幂等：备份已存在就不覆盖 —— 它代表的是"升级前的那一版"，被后续重试覆盖掉就失去意义了。
    /// 绝不抛；失败只是少一层冗余，绝不因此挡下更新。
    /// </summary>
    internal static bool BackupCurrentGuardExe()
    {
        try
        {
            string src = Path.Combine(GuardPaths.ExeDir, "DSHGuard.exe");
            if (!File.Exists(src))
            {
                Logger.NoteDiagnosis("更新前备份：未找到主程序文件，跳过备份（少一层断电冗余）");
                return false;
            }

            string dir = GuardUpdateStagingDir;
            Directory.CreateDirectory(dir);
            string dst = Path.Combine(dir, PreviousExeName);
            if (File.Exists(dst)) return true;      // 已经有上一版的备份，保留它

            using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None))
                input.CopyTo(output);

            Logger.NoteDiagnosis($"更新前备份：已把当前版本复制到暂存目录（断电冗余，可在最坏情况下恢复）：{dst}");
            return true;
        }
        catch (Exception ex)
        {
            Logger.NoteDiagnosis($"更新前备份未成功（{ex.GetType().Name}: {ex.Message}）—— 更新继续，但少一层断电冗余");
            return false;
        }
    }

    /// <summary>更新前除主程序外，顺带备份运行期 Tools 脚本。</summary>
    internal static void BackupCurrentGuardPayload()
    {
        BackupCurrentGuardExe();
        try
        {
            string srcTools = Path.Combine(GuardPaths.ExeDir, "Tools");
            if (!Directory.Exists(srcTools)) return;
            string dstTools = Path.Combine(GuardUpdateStagingDir, "backup", "Tools");
            Directory.CreateDirectory(dstTools);
            foreach (string file in Directory.GetFiles(srcTools, "*.ps1", SearchOption.TopDirectoryOnly))
                File.Copy(file, Path.Combine(dstTools, Path.GetFileName(file)), overwrite: true);
        }
        catch (Exception ex)
        {
            Logger.NoteDiagnosis($"更新前 Tools 备份跳过（{ex.GetType().Name}: {ex.Message}）");
        }
    }

    /// <summary>
    /// 写下"本程序即将退出、准备装到这个版本"（幂等、绝不抛；写不成也不阻断更新），
    /// 并在安装包旁边放一个**一键恢复脚本**。
    ///
    /// <b>为什么要放恢复脚本（安全冗余，用户明确要求）</b>：
    /// 覆盖安装期间断电 / 强制关机，最坏的结局是 <c>DSHGuard.exe</c> 只被替换了一半 ——
    /// 那时本程序**根本起不来**，所以"下次启动时告知"这条兜底也就无从谈起。
    /// 这种情况下唯一还能救场的东西，就是那只**仍在临时目录里的安装包**：
    /// 它是完整的、校验过的，重跑一遍安装就能把程序修回来。
    /// 恢复脚本只是让用户"双击一下"就能重跑它，不必去找路径、也不必重新下载。
    ///
    /// 脚本内容只有两行（切到自己的目录 + 启动同目录的安装包），
    /// 安装包文件名是**本方法扫描目录得出**的，不是远端给的名字 —— 脚本里不掺任何外部输入。
    /// </summary>
    internal static void WriteGuardUpdatePending(string targetVersion)
    {
        try
        {
            Directory.CreateDirectory(GuardUpdateStagingDir);
            string dir = GuardUpdateStagingDir;
            File.WriteAllText(Path.Combine(dir, PendingUpdateFileName), (targetVersion ?? "").Trim());

            // 找到那只已校验过的安装包，给它配一个一键恢复脚本
            string? setup = null;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.exe"))
                {
                    if (LooksLikeGuardSetupName(Path.GetFileName(f)) && LooksLikeWindowsExecutable(f))
                    {
                        setup = Path.GetFileName(f);
                        break;
                    }
                }
            }
            catch { }

            if (setup != null)
            {
                // 「%~dp0」= 本脚本所在目录；安装包名由本方法自己扫出来，不是远端给的名字。
                // 只启动安装程序这一样：它是**完整的、校验过的**，重跑一遍就能把程序修回来。
                // 「上一版程序」不在这里一起拉起 —— 同时冒出两个程序只会让用户更慌；
                // 它作为"安装程序也被挡住时"的最后手段，写在下面的提示行里，由用户自己决定要不要用。
                var sb = new StringBuilder();
                sb.Append("@echo off\r\n");
                // 中文提示要先切到 UTF-8 代码页，否则 cmd 会按本地代码页解释这些字节、显示成乱码。
                // 文件本身也写成**带 BOM 的 UTF-8**（见下面的 WriteAllText）：cmd.exe 认这个 BOM，
                // 这是"中文批处理不乱码"最稳的一种写法（两者缺一都可能出乱码）。
                sb.Append("chcp 65001 >nul\r\n");
                sb.Append("cd /d \"%~dp0\"\r\n");
                sb.Append("echo 正在重新运行安装程序以修复 DSH 守护壳...\r\n");
                sb.Append($"start \"\" \"%~dp0{setup}\"\r\n");

                string prev = Path.Combine(dir, PreviousExeName);
                if (File.Exists(prev))
                {
                    sb.Append("echo.\r\n");
                    sb.Append("echo 如果上面的安装程序没能启动，可以双击本目录下的这一份回到更新前的版本：\r\n");
                    sb.Append($"echo   {PreviousExeName}\r\n");
                }

                File.WriteAllText(Path.Combine(dir, RecoveryCmdName), sb.ToString(),
                                  new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            }
        }
        catch (Exception ex)
        {
            // 写不下只是"少一层冗余"，绝不因此挡下更新本身
            Logger.NoteDiagnosis($"更新记账未能写下（{ex.GetType().Name}: {ex.Message}），更新继续");
        }
    }

    /// <summary>读回"上次打算装到哪个版本"（没有记账、读不出 ⇒ 空串）。</summary>
    internal static string ReadGuardUpdatePending()
    {
        try
        {
            string f = Path.Combine(GuardUpdateStagingDir, PendingUpdateFileName);
            if (!File.Exists(f)) return "";
            return (File.ReadAllText(f) ?? "").Trim();
        }
        catch { return ""; }
    }

    /// <summary>
    /// 撤掉更新记账（幂等、绝不抛）。用于"什么都没交给安装器"的路径：
    /// 交接失败 / 用户在确认框选了稍后再说 —— 这些情况下并没有一次真正的更新在进行，
    /// 记账留着只会让下次启动谎报"上次更新没完成"。
    /// </summary>
    internal static void ClearGuardUpdatePending()
    {
        try
        {
            string f = Path.Combine(GuardUpdateStagingDir, PendingUpdateFileName);
            if (File.Exists(f)) File.Delete(f);
        }
        catch { }
    }

    /// <summary>
    /// 暂存清理的结论：释放的字节数 + 上次更新记账里写着的目标版本（空串 = 没有记账）
    /// + 这次更新的结局（见 <see cref="GuardUpdateOutcome"/>）。
    /// </summary>
    internal readonly record struct GuardStagingSweep(long Freed, string PendingTarget,
                                                      GuardUpdateOutcome Outcome);

    /// <summary>上次那次更新，从"版本号"这个**可观测事实**上看，到底是什么结果。</summary>
    internal enum GuardUpdateOutcome
    {
        /// <summary>没有记账 ⇒ 上次没有正在进行的更新，本次无事可报。</summary>
        None,
        /// <summary>当前版本已经达到（或超过）目标 ⇒ 上次装成了。</summary>
        Completed,
        /// <summary>当前版本仍低于目标 ⇒ 上次**没装成**，用户还停在旧版本上。</summary>
        NotCompleted,
        /// <summary>版本号读不成可比的形式 ⇒ 不编结论，只报"没有确认完成"。</summary>
        Unconfirmed
    }

    /// <summary>
    /// 启动时收拾上一轮的暂存目录（幂等、绝不抛），并顺带**读回上次的更新记账**。
    ///
    /// ══ 两种结局，两种收拾方式（这是"安全冗余"的核心，别改成一律删除）══
    ///   · <b>上次装成了</b>（当前版本 ≥ 目标）⇒ 暂存目录整个删掉：它已经没用了，留着就是残留；
    ///   · <b>上次没装成 / 没确认</b>⇒ **把安装包与一键恢复脚本原样留下**，
    ///     只删掉与恢复无关的东西。理由：覆盖安装期间断电 / 强制关机时，
    ///     <c>DSHGuard.exe</c> 可能只被替换了一半 —— 那时本程序根本起不来，
    ///     "下次启动时告知用户"这条兜底也一起失效，唯一还能救场的就是这只**完整且已校验过**的安装包。
    ///     删掉它，用户就只能重新下载（在程序已经打不开的前提下，这等于没救）。
    ///
    /// 判据用的是**版本号**（<see cref="VersionInfo.Compare"/>，与 <see cref="GuardVersion.Judge"/>
    /// 同一份实现），不是"文件在不在""过了多久"这类猜法。
    /// </summary>
    internal static GuardStagingSweep SweepGuardUpdateStaging()
    {
        string pending = "";
        long freed = 0;
        var outcome = GuardUpdateOutcome.None;
        try
        {
            string dir = GuardUpdateStagingDir;
            if (!Directory.Exists(dir)) return new GuardStagingSweep(0, "", GuardUpdateOutcome.None);

            // 记账要在动手**之前**读走，否则连"上次怎么了"这条线索也一起没了。
            pending = ReadGuardUpdatePending();
            outcome = pending.Length == 0 ? GuardUpdateOutcome.None : JudgeGuardUpdateOutcome(pending);

            // 装成了 / 没有记账 ⇒ 整个目录都是残留，删掉
            if (outcome == GuardUpdateOutcome.None || outcome == GuardUpdateOutcome.Completed)
            {
                freed = DirBytesSafe(dir);
                Directory.Delete(dir, true);
                Logger.NoteDiagnosis($"已清理上一轮遗留的更新暂存文件（释放 {GuardPaths.HumanSize(freed)}）");
                return new GuardStagingSweep(freed, pending, outcome);
            }

            // 没装成 / 没确认 ⇒ 保住恢复能力，只清掉与恢复无关的东西。
            //
            // ⚠ 这里**刻意把记账删掉**（而不是留着）：记账只负责"报一次"，不负责"一直报"。
            //   留着它 = 每次开机都弹同一条"上次更新没完成"，用户很快就不看了（狼来了）；
            //   删掉它之后，**下一次**启动会因为"没有记账"而走进上面那一支，把整个暂存目录收干净 ——
            //   于是磁盘上最多多留**一轮**（这一次），既能救场，也不会永远占着 68 MB。
            //   安装包与一键恢复脚本在这一轮里**原样保留**：程序此刻虽然启动得起来（所以我们才跑到这里），
            //   但用户可能正准备手工重跑一次安装，把恢复手段留着比立刻清掉更有用。
            Logger.NoteDiagnosis($"上次更新未确认完成（目标 {pending}，当前 {GuardVersion.Version}）"
                               + $"，已保留暂存目录中的安装包与一键恢复脚本供重试（下次启动会收掉）：{dir}");
            ClearGuardUpdatePending();
            return new GuardStagingSweep(0, pending, outcome);
        }
        catch (Exception ex)
        {
            // 删不掉（多因安装器仍占用）不是错误：中性留一行，下次启动再试。
            Logger.NoteDiagnosis($"更新暂存目录本次未能清理（{ex.GetType().Name}: {ex.Message}），下次启动再试");
        }
        return new GuardStagingSweep(freed, pending, outcome);
    }

    private static long DirBytesSafe(string dir)
    {
        long sum = 0;
        try
        {
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { sum += new FileInfo(f).Length; } catch { }
            }
        }
        catch { }
        return sum;
    }

    /// <summary>
    /// 记账里的目标版本 vs 当前真实版本（纯函数，自检可断言；不查网、不碰磁盘）。
    /// 读不成可比版本号 ⇒ <see cref="GuardUpdateOutcome.Unconfirmed"/>（与 <see cref="GuardVersion.Judge"/>
    /// 同一个"失败关闭"口径：比不出来就绝不说"已完成"）。
    /// </summary>
    internal static GuardUpdateOutcome JudgeGuardUpdateOutcome(string pendingTarget)
    {
        string target = (pendingTarget ?? "").Trim();
        if (target.Length == 0) return GuardUpdateOutcome.None;
        string now = GuardVersion.Version;
        if (!VersionInfo.IsComparableVersion(now) || !VersionInfo.IsComparableVersion(target))
            return GuardUpdateOutcome.Unconfirmed;
        return VersionInfo.Compare(now, target) >= 0
            ? GuardUpdateOutcome.Completed
            : GuardUpdateOutcome.NotCompleted;
    }

    /// <summary>
    /// 这个文件看起来是不是一个真正的 Windows 可执行程序（纯函数，自检可断言）。
    ///
    /// 为什么还要多这一道（大小都已经核对过了）：大小只能证明"字节数对"，
    /// 证明不了"内容是安装包" —— 代理插进来的错误页、被中间设备截断又补齐的响应，
    /// 都可能凑出正确的长度。而**把一个不是安装包的文件交给系统去执行**，比下载失败糟得多：
    /// 它可能弹一个看不懂的错误，最坏的情况下还会留下一个装了一半的程序。
    /// 判据只认 PE 文件的幻数 <c>MZ</c>（DOS 头），浏览器/代理的错误页是 HTML（<c>&lt;</c> 开头）——
    /// 这一条足以把它们拦下，且不可能误伤真正的安装包。
    /// </summary>
    internal static bool LooksLikeWindowsExecutable(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            using var fs = new FileStream(path!, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length < 2) return false;
            int b0 = fs.ReadByte(), b1 = fs.ReadByte();
            return b0 == 'M' && b1 == 'Z';
        }
        catch { return false; }
    }

    /// <summary>校验文件头是否为合法 ZIP 压缩包（PK\x03\x04）。</summary>
    internal static bool LooksLikeZipArchive(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            using var fs = new FileStream(path!, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length < 4) return false;
            return fs.ReadByte() == 'P' && fs.ReadByte() == 'K' && fs.ReadByte() == 0x03 && fs.ReadByte() == 0x04;
        }
        catch { return false; }
    }

    /// <summary>检测文件是否像代理/CDN 返回的 HTML 或 JSON 错误页。</summary>
    internal static bool LooksLikeProxyErrorPage(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            using var fs = new FileStream(path!, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] buf = new byte[Math.Min(128, (int)Math.Min(fs.Length, 128))];
            int n = fs.Read(buf, 0, buf.Length);
            if (n <= 0) return false;
            string head = Encoding.UTF8.GetString(buf, 0, n).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            return head.StartsWith("<", StringComparison.Ordinal) || head.StartsWith("{\"error", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>判断局内热更新包条目路径是否在严格白名单内（禁止路径穿越与多余可执行文件）。</summary>
    internal static bool IsAllowedHotPatchEntryPath(string rawEntryFullName, out string normalizedRel)
    {
        normalizedRel = "";
        string rel = (rawEntryFullName ?? "").Replace('\\', '/').TrimStart('/');
        if (rel.Length == 0 || rel.Contains("..", StringComparison.Ordinal) || rel.Contains(':'))
            return false;
        foreach (char c in rel)
            if (char.IsControl(c)) return false;
        if (string.Equals(rel, "DSHGuard.exe", StringComparison.OrdinalIgnoreCase))
        {
            normalizedRel = "DSHGuard.exe";
            return true;
        }
        if (string.Equals(rel, "whale-girl.ico", StringComparison.OrdinalIgnoreCase))
        {
            normalizedRel = "whale-girl.ico";
            return true;
        }
        if (rel.StartsWith("Tools/", StringComparison.OrdinalIgnoreCase))
        {
            string file = rel.Substring("Tools/".Length);
            if (file.Length > 0 && !file.Contains('/') && file.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            {
                normalizedRel = "Tools/" + file;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 安全解包并校验局内热更新 ZIP：防 Zip-Slip、白名单过滤、体积上限、PE 头与签名复检。
    /// </summary>
    internal static (bool Ok, string Message, string Raw) ExtractAndValidateHotPatch(string zipPath, string extractDir)
    {
        try
        {
            if (!LooksLikeZipArchive(zipPath))
                return (false, "更新包不是有效的压缩档案，已放弃本次更新", "缺少 PK ZIP 文件头");

            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
            Directory.CreateDirectory(extractDir);
            string fullRoot = Path.GetFullPath(extractDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                            + Path.DirectorySeparatorChar;

            const int MaxEntries = 64;
            const long MaxTotalBytes = 350L * 1024 * 1024;
            long totalExtracted = 0;
            int count = 0;

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    count++;
                    if (count > MaxEntries)
                        return (false, "更新包条目数量异常，已放弃本次更新", $"条目超过上限 {MaxEntries}");

                    string rawName = entry.FullName.Replace('\\', '/');
                    if (rawName.EndsWith("/", StringComparison.Ordinal) && entry.Length == 0) continue;

                    if (!IsAllowedHotPatchEntryPath(rawName, out string safeRel))
                        return (false, "更新包包含未授权文件，已放弃本次更新", $"拒绝非法条目：{entry.FullName}");

                    if (entry.Length < 0 || totalExtracted + entry.Length > MaxTotalBytes)
                        return (false, "更新包体积超出安全上限，已放弃本次更新", "解压总体积超限");

                    string destPath = Path.GetFullPath(Path.Combine(extractDir, safeRel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                        return (false, "更新包路径不合法，已放弃本次更新", $"越界路径：{destPath}");

                    string? parent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                    using var src = entry.Open();
                    using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
                    byte[] buffer = new byte[65536];
                    int read;
                    while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        totalExtracted += read;
                        if (totalExtracted > MaxTotalBytes)
                            return (false, "更新包体积超出安全上限，已放弃本次更新", "实际解压流超出上限");
                        dst.Write(buffer, 0, read);
                    }
                }
            }

            string exeOut = Path.Combine(extractDir, "DSHGuard.exe");
            if (!LooksLikeWindowsExecutable(exeOut))
                return (false, "热更新包缺少有效的主程序，已放弃本次更新", "解包后无 DSHGuard.exe 或缺少 MZ 头");

            var sig = FileTrust.VerifySignature(exeOut);
            if (sig == FileTrust.SignatureState.Invalid)
                return (false, "热更新包的数字签名校验失败，已放弃本次更新", "主程序 Authenticode 校验失败");

            return (true, "热更新包校验通过", $"提取 {count} 项，主程序通过校验");
        }
        catch (Exception ex)
        {
            try { if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true); } catch { }
            return (false, "热更新包解包失败，已放弃本次更新", $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// 把远端附件名规整成落盘用的纯文件名：只取文件名部分、剥掉目录成分。
    /// <para>
    /// <b>只用远端原名的"文件名段"、绝不拿它拼路径</b>：附件名是外部输入，
    /// <c>..\..\x.exe</c> 这种带目录成分的名字会把文件写到预期之外的地方。
    /// 与地址同一个纪律（外部输入只被读、只被核对，从不参与构造）。
    /// </para>
    /// </summary>
    internal static string StagedFileNameFor(string? assetName)
    {
        string raw = (assetName ?? "").Trim();
        try
        {
            raw = Path.GetFileName(raw);          // 目录成分在这里被丢掉
        }
        catch { raw = ""; }
        if (raw.Length == 0 || (!LooksLikeGuardSetupName(raw) && !LooksLikeGuardPortableName(raw)))
            return "DSHGuard-Setup.exe";
        return raw;
    }

    // ══════════════ 下载安装包（带真进度、可取消、有超时、绝不抛） ══════════════
    //
    // 超时口径（为什么与查接口那个 12 秒不同）：
    //   查接口是"问一句话"，12 秒足够；下载是搬 68 MB，10 Mbps 也要近一分钟、
    //   慢网 2 Mbps 要四五分钟 —— 拿 12 秒去卡它等于把慢网用户全判死。
    //   所以这里**不设单次总时长**（总时长会把"慢但一直在动"误杀），改成两道闸：
    //     ① 停滞闸：连续 30 秒没有收到任何新字节 ⇒ 判定卡死、放弃（慢网只要还在传就不误杀）；
    //     ② 预算闸：最长 20 分钟 ⇒ 兜住"每次都能挤出一两个字节"这种病态。
    //   两个值都算进了本方法的注释与常量里，改的时候只有这一处。
    //
    //   ⚠ 2026-09-20 加镜像兜底之后，这两道闸的口径各有一处收紧（都不是放宽）：
    //     · ① 兼作"连响应头都没等到"的上限 —— 换源会连着发好几次请求，没有这道上限，
    //       一条不响应的线路就能把界面一直挂住（SetupHttp 的 Timeout 是不限时，那是为 68 MB 的
    //       身体定的，管不了"连头都等不到"）；
    //     · ② 改成**覆盖全部线路尝试的全局预算** —— 那只秒表在进入换源循环之前起一次，
    //       换源**不重置**（见 DownloadGuardSetupAsync 里的 budget）。

    /// <summary>连续多久没有新字节就放弃（秒）。慢网只要还在传就不会触发。
    ///   <para>同一个值也用作"等响应头"的上限（见 <see cref="TryFetchGuardSetupOnceAsync"/>）：
    ///   换源后会连着发好几次请求，没有这道上限，一条不响应的线路就能把界面一直挂住。</para></summary>
    internal const int GuardSetupStallSeconds = 30;

    /// <summary>**整次下载（含全部线路尝试）**的时长预算（分钟）：兜住"一直挤牙膏"的病态连接。
    ///   <para>⚠ 这是**全局**预算，不是"每条线路各 20 分钟"：换源重试时字节从头再收，
    ///   但计时器<b>不重置</b>（见 <see cref="DownloadGuardSetupAsync"/> 里的 <c>budget</c>）。
    ///   否则一张 N 条线路的表等于把总时长放宽 N 倍 —— 那正是"无限重试"换了个写法。</para></summary>
    internal const int GuardSetupBudgetMinutes = 20;

    /// <summary>"能走但太慢"的提示阈值（秒）：只给界面一个"该建议用户手动下载"的信号。
    ///   <para><b>为什么它与上面两道闸是两回事</b>：
    ///   停滞闸（<see cref="GuardSetupStallSeconds"/> = 30 秒）管的是<b>卡死</b> —— 完全没有新字节才触发；
    ///   预算闸（<see cref="GuardSetupBudgetMinutes"/> = 20 分钟）管的是<b>总量上限</b> —— 到点就放弃。</para>
    ///   <para>这一个管的是<b>能走但太慢</b>：数据一直在传（所以停滞闸不触发），但速度低到用户会以为卡住。
    ///   <b>触发它不做任何中断</b>，仅仅是把"该提示用户手动下载"这件事告诉界面；
    ///   真正的放弃仍然只由上面两道闸决定。</para>
    ///   <para><b>取值理由</b>：60 秒 ≈ 正常网速下 68MB 早已下完（10 Mbps 约 1 分钟，更快的网几十秒）。
    ///   到 60 秒还没完，说明网络确实不理想，此时提示手动下载是合理的。</para>
    ///   <para>⚠ <b>必须严格小于预算闸（<see cref="GuardSetupBudgetMinutes"/> = 20 分钟）</b>：
    ///   否则下载总是先被预算闸放弃，这条提示永远来不及出现。改动任一侧时都要重新核对这个约束。</para></summary>
    internal const int GuardSetupSlowHintSeconds = 60;

    /// <summary>
    /// 专门用来搬安装包的客户端（懒加载，进程内只有一个）。
    ///
    /// <b>为什么没有再复用既有的那几个</b>（<c>PluginMarket.Http</c> 40 秒 / <c>MainWindow.ImgHttp</c> 20 秒 /
    /// 本文件的 <c>GetJsonAsync</c> 12 秒）：那三个的 <c>Timeout</c> 是**整个请求**的时长上限，
    /// 口径全都按"问一句话"定的。68 MB 的文件在 10 Mbps 上就要近一分钟、慢网更久 ——
    /// 挂到它们任何一个下面，慢网用户必然在超时上被判死，而"慢"根本不是失败。
    /// <c>HttpClient.Timeout</c> 一经构造就不能按次改，既有的那三个也不归本单改（只许改两个文件）。
    ///
    /// 所以这里单开一个，并把**超时责任明确收回到本文件**：<c>Timeout</c> 设为不限时，
    /// 改由 <see cref="GuardSetupStallSeconds"/>（连续 30 秒没有新字节）与
    /// <see cref="GuardSetupBudgetMinutes"/>（总预算 20 分钟）两道闸把关 ——
    /// 它们比一个拍脑袋的总秒数更贴合"下载"这件事：**慢但一直在动就不打断，真卡住才放弃**。
    /// 这不是"另造一套取数设施"（那套判据仍在 PluginMarket 里、一个字没动），
    /// 而是一个**只服务大文件**的通道，且只被 <see cref="DownloadGuardSetupAsync"/> 一个调用点使用。
    ///
    /// <para>
    /// ⚠ 不限时的前提是**每一处等待都自带上限**：停滞闸管的是"收到第一个字节之后"，
    /// 而"连响应头都等不到"由 <see cref="TryFetchGuardSetupOnceAsync"/> 自己用
    /// <see cref="GuardSetupStallSeconds"/> 兜住（换源会连发好几次请求，少了它，
    /// 一条不响应的线路就能把界面一直挂住）。
    /// </para>
    /// </summary>
    private static readonly System.Net.Http.HttpClient SetupHttp = CreateSetupClient();

    private static System.Net.Http.HttpClient CreateSetupClient()
    {
        var c = new System.Net.Http.HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("DSHGuard/1.0 (+self-update)");
        return c;
    }

    /// <summary>
    /// 一次下载的结果：<see cref="Path"/> 非空才算成功（此时文件已落盘且大小核对通过）。
    /// <see cref="Message"/> 是给界面用的中性中文短句（**不带结尾标点**，由调用方拼进句子里），
    /// <see cref="Raw"/> 是给日志的原始原因。
    /// <see cref="Cancelled"/> 单独一位：用户主动取消**不是失败**，
    /// 调用方据此决定"安静收场"而不是"弹框 + 打开下载页"。
    /// </summary>
    internal sealed record GuardSetupDownload(bool Ok, string Path, string Message, string Raw,
                                              bool Cancelled = false)
    {
        internal static GuardSetupDownload Fail(string message, string raw)
            => new(false, "", message, raw);
        internal static GuardSetupDownload Cancel()
            => new(false, "", "已取消下载", "cancelled", true);
    }

    /// <summary>
    /// 从"读流"里读满一段并汇报进度（纯逻辑，自检可喂 MemoryStream 断言三件事：
    /// 进度确实在按字节推进、收到取消信号会停、总大小未知时不猜分母）。绝不抛。
    ///
    /// <para>
    /// <paramref name="budget"/> 由调用方**在全部线路尝试之前**起一次并原样传进来：
    /// 预算闸要比的是"整次更新已经花掉多少"，换源重试**不得**让它归零。
    /// 本方法自己不再起表（起表就等于把预算变成"每条线路各一份"）。
    /// </para>
    /// <para>
    /// <paramref name="routeLabel"/> 只进日志（线路名），界面上没有任何一处会显示它。
    /// </para>
    /// </summary>
    private static async Task ReadWithStallAsync(Stream src, Stream dst, long total, IProgress<double>? progress,
                                                 System.Diagnostics.Stopwatch budget, string routeLabel,
                                                 System.Threading.CancellationToken ct)
    {
        var buf = new byte[81920];
        long received = 0;
        var lastData = DateTime.UtcNow;
        progress?.Report(GuardUpdateProgress.DownloadPercent(0, total));

        // 尚未交付的那一次底层读。等待超时**不会**取消它，所以它可能仍在进行中；
        // 下一轮必须继续等待同一个任务，不得再向同一个流发起第二次读（理由见循环内注释）。
        // 取 AsTask() 是因为 Memory 重载返回 ValueTask：ValueTask 只能被消费一次，
        // 而这里需要反复等待同一个操作，必须换成可重复等待的 Task。
        Task<int>? pendingRead = null;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            // 停滞闸：把"等待"切成 1 秒一片，读不到东西时在这里复核"多久没动了"。
            //
            // 切片只借助 WaitAsync 的**等待**超时，绝不把取消令牌传进 ReadAsync：
            // 传进去等于允许取消底层 IO，而 SslStream 的读一旦被取消，这个流就不可再用
            // （取消会拆掉承载它的连接，并让 TLS 记录层停在半个记录上）；
            // 此后任何一次读都抛 ObjectDisposedException，整次下载当场失败。
            // 触发这一切的却只是"网络安静了 1 秒"——而本闸的设计意图正是让它继续等，
            // 因此超时只能结束"这一次等待"，底层读必须原样保留（见 pendingRead）。
            if (pendingRead == null)
                pendingRead = src.ReadAsync(buf.AsMemory(0, buf.Length)).AsTask();
            Task<int> read = pendingRead;   // 本轮等待的那一次读；超时后它仍留在 pendingRead 里

            int n;
            bool sliceExpired = false;
            try
            {
                n = await read.WaitAsync(TimeSpan.FromSeconds(1), ct);
            }
            catch (TimeoutException) when (!read.IsFaulted)
            {
                // 这一片是"1 秒没等到东西"：不是用户取消，不是流末尾，也不是读本身失败。
                // 底层读仍在进行中，pendingRead 保持原值，留给下一轮继续等待。
                // ⚠ 必须与"读到流末尾（ReadAsync 返回 0）"分开：把两者混成一回事，
                //   一次**成功**的下载会在末尾被判成停滞，白等 30 秒再报失败。
                // ⚠ 那个 when 也不能省：读本身失败时等一个已失败的任务会立刻抛出，
                //   于是每一轮都不再耗时，"1 秒一片"退化成原地空转；此时应让真实原因直接传出。
                sliceExpired = true;
                n = 0;
            }
            // 用户取消由 WaitAsync 直接抛 OperationCanceledException，此处不作拦截：
            // 它必须原样传出本方法，由调用方删除半截文件并安静收场。

            if (n > 0)
            {
                pendingRead = null;        // 这次读已经交付，下一轮必须重新发起
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                received += n;
                lastData = DateTime.UtcNow;
                progress?.Report(GuardUpdateProgress.DownloadPercent(received, total));
                continue;
            }

            if (!sliceExpired) break;      // 真正的流末尾：下载结束，交给调用方核对大小

            long idle = (long)(DateTime.UtcNow - lastData).TotalSeconds;
            if (idle >= GuardSetupStallSeconds)
                throw new TimeoutException($"连续 {idle} 秒没有收到新数据（{routeLabel}，已收 {received} 字节）");
            // ⚠ 比的是**全局**预算（budget 由调用方在全部线路尝试之前起表，换源不重置）：
            //   所以这句话说的是"整次更新"花掉了多少，而不是"这条线路"跑了多久。
            if (budget.Elapsed.TotalMinutes >= GuardSetupBudgetMinutes)
                throw new TimeoutException($"本次更新累计超过 {GuardSetupBudgetMinutes} 分钟仍未完成"
                                         + $"（{routeLabel}，已收 {received} 字节）");
        }
    }

    // ══════════════ 下载线路表（直连 + 镜像兜底；纯函数，便于自检） ══════════════
    //
    // ══ 为什么必须有这一层（2026-09-20 真机实测，本机）══
    // 用户点「立即更新」下 68 MB 安装包**一直失败**。本机四条通道各只读头部 256 KB 实测：
    //   · 直连 github.com                       ⇒ HTTP 200 ✓、响应头也拿到了（长度 71088795 ✓），
    //                                             但**四次尝试的首块数据全是 0 KB**（233~5419ms）；
    //   · ghfast.top / gh-proxy.com / ghproxy.net ⇒ 200 ✓ 且首块数据 3 KB / 1 KB / 3 KB。
    // 结论：本机到 github.com **控制面通、数据面不通** ⇒ 停滞闸（连续 30 秒没有新字节）如实判失败
    // ⇒ **再加多少重试都没用**（重试的是同一条走不动数据面的路）⇒ 只有换一条**能走数据的**线路。
    // ⚠ 本机本身已经在用代理，但显然没覆盖到 github.com 的数据面 ——
    //   **程序不能假设"用户配了代理就一定生效"**，所以换源要由程序自己做。
    //
    // ══ 为什么是"前缀 + 原始直链" ══
    // 三个镜像**都是这个形式**（已实测）：把 GitHub 直链原样接在前缀后面即可。
    // ⚠ 原始直链**必须仍来自 API 报文的 browser_download_url**（见 ParseGuardSetupAsset），
    //   本层一个字都不自己拼 github.com 地址：地址由远端给出、且已过白名单闸门，
    //   在这里凭"仓库名 + 版本号"拼一个出来，等于把外部输入重新变成构造地址的原料（投毒入口）。
    //
    // ══ ⚠ 取舍：镜像地址**不过** PluginMarket.IsAllowedLinkUrl 那道白名单 ══
    // 那道闸门管的是"这个链接**能不能交给系统浏览器打开**"，不是"本程序能不能去取数"：
    //   · 它的白名单是 github.com / gitee.com / gitlab.com / ... / ohmydsh.github.io 这批
    //     **面向用户的站点**，判据是 https + host 精确相等；
    //   · 三个镜像域名都不在里面 —— 这是**预期之内**的，**不许为了本单去放宽白名单**
    //     （放宽它等于同时放宽"点插件名打开网页"那条路，收益与本单无关、代价却落在别处）。
    // 所以本层不退让地做两件事：
    //   ① **入口仍然只认过闸门的地址** —— asset.Url 本来就是 ParseGuardSetupAsset 用
    //      IsAllowedLinkUrl 筛出来的，本层只是在它前面接一个**写死的常量前缀**；
    //   ② 镜像前缀是**本文件里的常量**，不是远端来的字符串 —— 外部输入永远只被"读"和"核对"，
    //      不参与构造地址（与 GuardReleaseAsset 那条纪律同源）。
    // 换言之：白名单决定"哪个地址可以进这道门"，而镜像是**进门之后**才被拼上的常量前缀；
    // 用户可点的链接一律仍走白名单，本层产生的地址**从不**进入任何可点击列表。

    /// <summary>
    /// 资产下载这一路可用的镜像前缀（纯函数，自检可断言）。顺序按 2026-10-29 实测：
    /// gh-proxy.com（206 / 0.6 s）→ ghfast.top（206 / 0.6 s）→ ghproxy.net（206 / 7.7 s）。
    /// <para>
    /// ⚠ 2.3.1 起这张表**只在 <c>GitHubRoute</c> 里维护一份**（这里转调，不再各自复制 ——
    /// 原先 api / raw / 资产 / git 四处各有一份，改一处漏三处就会漂移）。
    /// </para>
    /// </summary>
    internal static string[] GuardSetupMirrorPrefixes() => GitHubRoute.PrefixesFor(GitHubRoute.Cap.Asset);

    /// <summary>
    /// 整张线路表（纯函数，自检可断言）：**先直连、再按实测顺序走镜像**。
    /// <para>
    /// 直连排第一不是"顺手"：本机直连虽然数据面走不动，但别处（用户网络环境不同）
    /// 直连往往是最快的一条；把镜像排在它前面等于让所有人都先绕一次远路。
    /// 直连失败是**常见**情形（本单就是为它而写），所以它只占一轮、失败即换源。
    /// </para>
    /// <para>
    /// 原始直链为空 ⇒ 返回**空表**（不是"只剩镜像"）：没有原始直链就没有可加前缀的东西，
    /// 此时编不出任何一条线路，调用方据此判"没有可用的下载线路"（见 <see cref="DownloadGuardSetupAsync"/>）。
    /// </para>
    /// </summary>
    internal static List<string> BuildGuardSetupRoutes(string? directUrl)
    {
        var routes = GitHubRoute.Routes(directUrl, GitHubRoute.Current, GitHubRoute.Cap.Asset);
        if (string.IsNullOrWhiteSpace(directUrl)) return routes;
        return GitHubRoute.OrderHealthyRoutes(routes, directUrl.Trim());
    }

    /// <summary>
    /// 一条线路的标签（纯函数）：直连记 <c>直连</c>，镜像记**域名**（只进日志）。
    /// <para>
    /// ⚠ 界面上**一个字都不出现**：<see cref="GuardSetupDownload"/> 的文案是本文件里的固定中文短句，
    /// 从不拼线路名（界面上不出现网址/域名/内部标识）。标签只被 <c>Logger.NoteDiagnosis</c> 用。
    /// </para>
    /// </summary>
    internal static string RouteLabel(string? directUrl, string? routeUrl)
    {
        string d = (directUrl ?? "").Trim();
        string r = (routeUrl ?? "").Trim();
        if (r.Length == 0) return "未知线路";
        if (r == d) return "直连";
        try { return new Uri(r).Host; }
        catch { return "镜像线路"; }        // 解析不出来也不编，更不把地址本身写进日志
    }

    /// <summary>
    /// 单个下载通道的结果（纯数据）：
    ///   · <see cref="RouteFailedKind.Content"/> —— 内容不对（大小不符 / 不是可执行程序）⇒ **不许换源**；
    ///   · <see cref="RouteFailedKind.Transport"/> —— 路没走通（连不上 / 停滞 / 断流 / 预算到）⇒ 换下一条；
    ///   · <see cref="RouteFailedKind.LocalWrite"/> —— **本机写不进安装位置**（磁盘满 / 目录不可写 / 设备出错）
    ///     ⇒ **不许换源**，当场停表；
    ///   · <see cref="RouteFailedKind.Cancelled"/> —— 用户取消 ⇒ 既不重试也不换源，安静收场。
    /// 四种情形必须分开：把它们混成一个"失败"就会去重试一个**已经拿到正确内容**的下载，
    /// 或者为一件与线路毫无关系的事（磁盘写不进去）白等满全局预算。
    ///
    /// <para>
    /// ⚠ <see cref="RouteFailedKind.LocalWrite"/> 为什么必须单独一档（2026-09-20 本单）：
    /// 换源能改变的只有"从哪条路取字节"，**改变不了"这台机器写不进这个文件"**。
    /// 磁盘满 / 安装目录不可写 / 设备出错，换一个下载前缀一件都解决不了 ——
    /// 旧口径把它算作 <see cref="RouteFailedKind.Transport"/>，于是程序会挨个镜像重试，
    /// 纯属白等（最多白等满 20 分钟的全局预算），最后照样退回下载页。
    /// </para>
    /// <para>
    /// ⚠ 判据是"**异常发生在哪一段**"，不是"异常是什么类型"：
    /// <c>IOException</c> 既可能是"网络读到一半断了"（换源有用），也可能是"本地写盘失败"（换源无用），
    /// **只看类型分不开这两者**。因此本地那一段（建文件 / 写盘 / 刷盘）抛出的异常一律换成
    /// <see cref="LocalWriteFailureException"/> 显式标记；其余异常（含所有读那侧的
    /// <c>IOException</c>）**一律归 <see cref="RouteFailedKind.Transport"/>**。
    /// </para>
    /// </summary>
    private enum RouteFailedKind { None, Transport, Content, LocalWrite, Cancelled }

    /// <summary>
    /// 从**一条**线路取回安装包（一趟：取响应头 → 读流 → 三道校验）。
    ///
    /// <para>
    /// ⚠ 本方法**不删** <paramref name="part"/>：那是 <see cref="DownloadGuardSetupAsync"/> 的收尾责任
    /// （它在换源前、以及最终失败时都要删）。本方法在任何失败路径上都**不改动暂存目录的状态**，
    /// 于是"这一趟到底留下了什么"只有一个主人，不会出现两处各删一半的局面。
    /// </para>
    /// <para>
    /// ⚠ 预算闸（<paramref name="budget"/>）在**读到第一个字节之前**先查一次：
    /// 停滞闸只在收到数据之后才生效（<c>lastData</c> 初值就是现在），
    /// 少了这一道，一条"连得很慢但一直不吐数据"的线路会把全局预算白白耗尽 ——
    /// 那时换源已经晚了，剩余时间不够再取一次。
    /// </para>
    /// </summary>
    private static async Task<RouteAttempt> TryFetchGuardSetupOnceAsync(
        string routeUrl, string routeLabel, string part, GuardReleaseAsset asset,
        IProgress<double>? progress, System.Diagnostics.Stopwatch budget,
        System.Threading.CancellationToken ct)
    {
        try
        {
            // ⚠ 这里**只等 30 秒**：SetupHttp 的 Timeout 是不限时（那是为 68 MB 的**身体**定的），
            //   换源会连发好几次请求，若某条线路连响应头都不给，没有这道上限就会把界面一直挂住。
            //   WaitAsync 只结束"这一次等待"，传 ct 是为了让用户取消能立刻穿透（与 ReadWithStallAsync 同一纪律）。
            using (var resp = await SetupHttp
                       .GetAsync(routeUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, ct)
                       .WaitAsync(TimeSpan.FromSeconds(GuardSetupStallSeconds), ct))
            {
                if (!resp.IsSuccessStatusCode)
                {
                    if (GitHubRoute.IsMirrored(routeUrl)) GitHubRoute.MarkMirrorFailed(routeUrl);
                    // 内容上早就知道这条路不行（404/403/5xx）：当场断掉，**一个字节都不写盘**。
                    Logger.NoteDiagnosis($"更新下载：线路「{routeLabel}」返回 HTTP {(int)resp.StatusCode}，本趟放弃");
                    return RouteAttempt.Failed(RouteFailedKind.Transport,
                                               "对方站点没有正常响应", $"HTTP {(int)resp.StatusCode}");
                }

                long total = asset.Size > 0 ? asset.Size : (resp.Content.Headers.ContentLength ?? 0);

                // ⚠ 先把预算查在前面（理由见方法注释）：到点了就别再开这趟，如实报预算耗尽。
                if (budget.Elapsed.TotalMinutes >= GuardSetupBudgetMinutes)
                    return RouteAttempt.Failed(RouteFailedKind.Transport,
                        "安装包没能下载完成",
                        $"全局预算已到（{budget.Elapsed.TotalMinutes:0.0} 分钟），未再尝试");

                using (var src = await resp.Content.ReadAsStreamAsync(ct))
                    await ReadIntoPartAsync(src, part, total, progress, budget, routeLabel, ct);
            }

            long got = new FileInfo(part).Length;
            if (got <= 0)
            {
                // 连上、也拿到 200，却一个字节都没有 ⇒ 与"停滞"同类：换一条线路正当地再试一次。
                return RouteAttempt.Failed(RouteFailedKind.Transport,
                                           "下载到的安装包是空的", "文件 0 字节");
            }
            if (asset.Size > 0 && got != asset.Size)
            {
                // ⚠ 内容关：**不换源**。见 DownloadGuardSetupAsync 的逐条论证。
                return RouteAttempt.Failed(RouteFailedKind.Content,
                    "下载不完整，已放弃本次更新",
                    $"大小不符：收到 {got} 字节，远端申报 {asset.Size} 字节");
            }
            // 内容关：按附件类型验魔数（ZIP 热更包验 PK 头，传统安装包验 MZ 头）
            bool headerOk = asset.IsHotPatch ? LooksLikeZipArchive(part) : LooksLikeWindowsExecutable(part);
            if (!headerOk)
            {
                if (GitHubRoute.IsMirrored(routeUrl) && LooksLikeProxyErrorPage(part))
                {
                    GitHubRoute.MarkMirrorFailed(routeUrl);
                    return RouteAttempt.Failed(RouteFailedKind.Transport,
                        "当前镜像返回了异常错误页，正在切换线路", "代理返回 HTML/JSON 错误页");
                }
                return RouteAttempt.Failed(RouteFailedKind.Content,
                    asset.IsHotPatch ? "下载到的文件不是有效的热更新包，已放弃本次更新" : "下载到的文件不是可用的安装包，已放弃本次更新",
                    asset.IsHotPatch ? "内容不是 ZIP 压缩包（缺少 PK 头）" : "内容不是可执行程序（缺少 MZ 头）");
            }

            return new RouteAttempt(RouteFailedKind.None, true, "安装包已下载完成", "");
        }
        catch (OperationCanceledException)
        {
            // 用户取消 / 程序退出：不换源、不重试，原样交给调用方安静收场。
            // ⚠ 本 catch 排在 LocalWriteFailureException 之前，但它不是 OperationCanceledException 的子类
            //   （见那个类型的定义：直接继承 Exception），即两者不会互相截胡。
            return RouteAttempt.Failed(RouteFailedKind.Cancelled, "已取消下载", "cancelled");
        }
        catch (LocalWriteFailureException lw)
        {
            // ⚠⚠ **本机写不进安装位置** ⇒ 到此为止，绝不换源。
            //   理由：换源能改变的只有"从哪条路取字节"，改变不了"这台机器写不进这个文件"；
            //   磁盘满 / 安装目录不可写 / 设备出错，换一个下载前缀一件都解决不了，
            //   挨个镜像重试只是把用户按在进度条前白等（最多白等满全局预算），最后照样退回下载页。
            //   判据来源见 LocalWriteFailureException 的注释：由**写盘那一段**显式抛出，
            //   不靠"异常是什么类型"猜 —— 所以读那侧的 IOException 绝不会走到这里（那属网络，该换源）。
            Logger.NoteDiagnosis($"更新下载：线路「{routeLabel}」取数途中**本机无法写入安装位置**"
                               + $"（{lw.InnerException?.GetType().Name ?? lw.GetType().Name}: {lw.Message}）"
                               + "⇒ 与本机磁盘有关，换源解决不了，不再重试；已清理半截文件，退回下载页");
            return RouteAttempt.Failed(RouteFailedKind.LocalWrite,
                "安装位置无法写入", $"{lw.InnerException?.GetType().Name ?? lw.GetType().Name}: {lw.Message}");
        }
        catch (Exception ex)
        {
            if (ex is TimeoutException || ex is System.Net.Http.HttpRequestException
                || ex is System.IO.IOException || ex is System.Net.Sockets.SocketException)
            {
                // 路的毛病：连不上 / 等不到响应头（TimeoutException）/ 停滞 / 断流 ⇒ 换下一条。
                Logger.NoteDiagnosis($"更新下载：线路「{routeLabel}」未走通"
                                   + $"（{ex.GetType().Name}: {ex.Message}）⇒ 准备换下一条");
                return RouteAttempt.Failed(RouteFailedKind.Transport,
                    "安装包没能下载完成", $"{ex.GetType().Name}: {ex.Message}");
            }
            // ⚠ 其余异常**一律算路的毛病**（拿不准就归网络）：换源是最保守的动作 ——
            //   它只多花一趟下载，绝不会把一个"其实还能救"的下载判死。
            //   反过来把网络类误判成本地类，会退化成"一断流就放弃"，那比现在更差。
            Logger.NoteDiagnosis($"更新下载：线路「{routeLabel}」这一趟因"
                               + $"{ex.GetType().Name} 中断（{ex.Message}）⇒ 准备换下一条");
            return RouteAttempt.Failed(RouteFailedKind.Transport,
                "安装包没能下载完成", $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// 「这一次失败出在**本机写盘那一段**」的显式标记（不是"某种异常类型"，而是"某一处的异常"）。
    ///
    /// <para>
    /// ⚠ 为什么必须显式包一层，而不是按异常类型判：<see cref="System.IO.IOException"/> 是**两种截然不同的
    /// 处境共用的类型** ——
    ///   · 读那侧抛的：网络读到一半连接被重置 ⇒ 换一条线路**有用**；
    ///   · 写那侧抛的：磁盘满 / 目录不可写 / 设备出错 ⇒ 换一条线路**一点用都没有**。
    /// 只看 <c>is IOException</c> 分不开这两者，于是要么把"还能救的断流"误判成本地类（一断流就放弃，
    /// 比不分开还差），要么把"换源永远救不了的写盘失败"当成网络类（白等）。
    /// </para>
    /// <para>
    /// ⚠ 判据因此落在"**异常发生在哪一段**"上，实现见 <see cref="ReadIntoPartAsync"/>：
    /// 只有 <c>FileStream</c> 构造、以及写口那三个动作（<c>Write</c> / <c>Flush</c> / 刷盘关文件）
    /// 抛出的异常会被包成它。**读那一段一个字都不碰** ——
    /// <see cref="ReadWithStallAsync"/> 里由 <c>src</c> 抛出的异常（含所有 <c>IOException</c>）
    /// 原样传出，仍归 <see cref="RouteFailedKind.Transport"/>（"拿不准就归网络"）。
    /// </para>
    /// <para>
    /// 那一段里的 <see cref="OperationCanceledException"/>（用户取消）**原样透传**、不包 ——
    /// 因为它是"用户不要了"，不是"盘写不进去"，必须仍走取消那一档。
    /// </para>
    /// <para>
    /// 直接继承 <see cref="Exception"/> 是刻意的：若继承 <see cref="System.IO.IOException"/>，
    /// 它会先被 <see cref="TryFetchGuardSetupOnceAsync"/> 里那条 <c>is IOException</c> 的网络分支接走，
    /// 这一档就永远走不到（自检可据此断言：它必须不是 <c>IOException</c> 的子类）。
    /// </para>
    /// </summary>
    private sealed class LocalWriteFailureException : Exception
    {
        internal LocalWriteFailureException(Exception inner) : base(inner.Message, inner) { }
    }

    /// <summary>
    /// 写侧标记流：把**写接口**（<c>Write</c> / <c>Flush</c>）抛出的异常换成
    /// <see cref="LocalWriteFailureException"/>，其余成员一律直通给里层的文件流。
    ///
    /// <para>
    /// ⚠ 为什么要有它（本单"两段分开判"的落点）：写盘与读流在 <see cref="ReadWithStallAsync"/>
    /// 的同一个循环里交替发生（读到一段 ⇒ 写一段），没法用"两个 try 包住两段代码"来分 ——
    /// 除非去改那个循环，而那个循环里的停滞闸、预算闸、<c>pendingRead</c> 正是本单**不许动**的东西。
    /// 于是把"写"这一侧从流这一层切开：给文件的是一层只做标记的壳，读那侧（<c>src</c>）原封不动。
    /// 这样两个来源在异常类型上就分得开了，而 <see cref="ReadWithStallAsync"/> 一个字都不用改。
    /// </para>
    /// <para>
    /// 会被标记的写动作只有两个：<c>Write</c> 与 <c>Flush</c>（含它们的异步重载）。
    /// **刷盘关文件那一步不在这里** —— 它发生在循环之外，由 <see cref="ReadIntoPartAsync"/> 自己包
    /// （见那边的 ③：磁盘满常常正是在关文件刷盘时才抛）。
    /// 用户取消照旧原样透传，不标记（见 <see cref="LocalWriteFailureException"/>）。
    /// </para>
    /// </summary>
    private sealed class LocalWriteMarkingStream : Stream
    {
        private readonly Stream _inner;
        internal LocalWriteMarkingStream(Stream inner) => _inner = inner;

        /// <summary>
        /// 把一个写动作包起来：取消原样透传，其余（磁盘满 / 设备出错 / 权限）标记成本地写盘失败。
        /// 这里刻意**不用**重载的泛型辅助方法：<c>() =&gt; stream.WriteAsync(...)</c> 这种
        /// "返回 Task 的表达式 lambda" 在 <c>Func&lt;Task&gt;</c> 与 <c>Action</c> 两个重载之间会二义，
        /// 逐个写开既没有这个坑，也一眼看得清哪几个动作被标记了。
        /// </summary>
        public override async Task WriteAsync(byte[]? buffer, int offset, int count,
                                              System.Threading.CancellationToken ct)
        {
            // ⚠ buffer 声明为可空（BCL 签名如此），但 WriteAsync 的非空重载不接受 null：
            //   用 ArgumentNullException.ThrowIfNull 收口，既消掉可空性警告，也把非法入参
            //   在**到达里层流之前**转成明确异常（不会被下面那句包成"本地写盘失败"）。
            ArgumentNullException.ThrowIfNull(buffer);
            try { await _inner.WriteAsync(buffer, offset, count, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw new LocalWriteFailureException(ex); }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,
                                                   System.Threading.CancellationToken ct = default)
        {
            try { await _inner.WriteAsync(buffer, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw new LocalWriteFailureException(ex); }
        }

        public override void Write(byte[]? buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            try { _inner.Write(buffer, offset, count); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw new LocalWriteFailureException(ex); }
        }

        public override void Flush()
        {
            try { _inner.Flush(); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw new LocalWriteFailureException(ex); }
        }

        public override async Task FlushAsync(System.Threading.CancellationToken ct)
        {
            try { await _inner.FlushAsync(ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw new LocalWriteFailureException(ex); }
        }

        // ── 以下一律直通：本流只被当作"写口"用，读口是另一条流（src），不从这里走 ──
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <summary>
        /// ⚠ 只被"谁造谁关"那套兜底调用，正常路径上**从不走到**（理由见类注释：释放时机是
        /// 分流判据的一部分，本壳自己不肯在这里释放）。真走到了就只关里层，不算写盘失败。
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 「读 + 写」的合成一步：把**本地写盘那一段**单独圈出来（本单的分流落点）。
    ///
    /// <para>
    /// 圈出来的是三件事，全部属"本机盘"这一侧：
    ///   ① <c>FileStream</c> 的**构造**（目录不可写 / 路径不可用）；
    ///   ② 循环里的**写盘**（经 <see cref="LocalWriteMarkingStream"/> 标记）；
    ///   ③ 读完之后的**刷盘 + 关文件**（<c>DisposeAsync</c> 会把缓冲真正写下去，
    ///      磁盘满 / 设备出错**常常正是在这一步才抛**，写在写接口上反倒不一定看得见）。
    /// </para>
    /// <para>
    /// ⚠ 读那一段（<c>src.ReadAsync</c> / <c>WaitAsync</c> / 停滞闸 / 预算闸）本方法一个字都不改，
    /// 原样交给 <see cref="ReadWithStallAsync"/>：它抛的异常不经任何包装，
    /// 于是"网络读到一半断了"仍会被 <see cref="TryFetchGuardSetupOnceAsync"/> 判成
    /// <see cref="RouteFailedKind.Transport"/>（该换源），绝不会被误判成本地写盘失败。
    /// </para>
    /// </summary>
    private static async Task ReadIntoPartAsync(Stream src, string part, long total, IProgress<double>? progress,
                                                System.Diagnostics.Stopwatch budget, string routeLabel,
                                                System.Threading.CancellationToken ct)
    {
        // ① 建文件：失败就是"这个安装位置写不进去"，与线路无关。
        FileStream file;
        try
        {
            file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
        }
        catch (Exception ex)
        {
            throw new LocalWriteFailureException(ex);
        }

        try
        {
            // ② 读 + 写：读口是原样的 src，写口套一层标记壳（只标记写接口抛出的异常）。
            await ReadWithStallAsync(src, new LocalWriteMarkingStream(file), total, progress, budget, routeLabel, ct);
        }
        catch
        {
            // 读或写失败了：先把文件关掉（尽力而为），再让**原来的**异常原样传出 ——
            // 关文件时万一又抛，不许把真正的失败原因顶掉（读侧/写侧的判定已经在那条异常上了）。
            try { await file.DisposeAsync(); } catch { }
            throw;
        }

        // ③ 读完了：刷盘 + 关文件。这一步抛 ⇒ 字节没能真正落到盘上，就是本地写盘失败。
        try
        {
            await file.DisposeAsync();
        }
        catch (Exception ex)
        {
            throw new LocalWriteFailureException(ex);
        }
    }

    /// <summary>一趟线路尝试的结果（见 <see cref="RouteFailedKind"/>）。</summary>
    private sealed record RouteAttempt(RouteFailedKind Kind, bool Ok, string Message, string Raw)
    {
        /// <summary>构造一个失败结果。参数顺序与 <see cref="GuardSetupDownload.Fail"/> 一致
        /// （<c>message</c> 在前给界面、<c>raw</c> 在后给日志），免得两处顺序相反、看串。</summary>
        internal static RouteAttempt Failed(RouteFailedKind kind, string message, string raw)
            => new(kind, false, message, raw);
    }

    /// <summary>
    /// 下载安装包到暂存目录、核对内容，**全部通过后**才把它改名为正式文件名。**绝不抛**：
    /// 任何失败都返回一个 <see cref="GuardSetupDownload"/> 说明（调用方据此退回"打开下载页"），
    /// 且**失败路径一定把半截文件删掉**（不留残留）。
    ///
    /// ══ 为什么先写 <c>.part</c> 再改名（这一步是"原子性"的唯一来源）══
    /// 正式文件名（<c>DSHGuard-Setup-x.y.exe</c>）**只在字节数、内容两道关都过了之后才出现**。
    /// 于是磁盘上永远不会存在一个"名字像正式安装包、内容却没校验过"的文件：
    ///   · 下载中途断电 ⇒ 只剩一只 <c>.part</c>，下次启动清理时一并删掉，绝不会被误当成安装包使用；
    ///   · 校验不过    ⇒ <c>.part</c> 直接删掉，正式名字根本没被创建过。
    /// 改名是同目录内的 <c>File.Move</c>，在 NTFS 上是元数据操作 —— 不会出现"改到一半"的中间态。
    ///
    /// 校验口径（本程序没有签名验证，所以这里只做能真做的三件事）：
    ///   · 名字关：落盘名必须仍是"本程序的安装包名"（见 <see cref="LooksLikeGuardSetupName"/>）；
    ///   · 大小关：远端 <c>assets[].size</c> **申报了多少就必须收到多少**，
    ///     少一个字节都算坏文件 —— 宁可不装，也绝不把一个下载了一半的安装包交给系统去执行。
    ///     远端没给 size（≤0）时这一项跳过（不猜、也不因此判失败），仍以"读到了内容"为准；
    ///   · 内容关：文件头必须是 PE 幻数（<see cref="LooksLikeWindowsExecutable"/>）——
    ///     大小对证明不了内容对，代理塞进来的错误页也可能凑出正确长度。
    ///
    /// ══ 镜像兜底（2026-09-20 加；本层只加"换一个下载地址重试"这一件事）══
    /// 直连失败 ⇒ 按 <see cref="BuildGuardSetupRoutes"/> 的表逐条换源（先直连、再三个镜像）。
    /// ⚠ 只有**路没走通**才换源（连不上 / 等不到响应头 / 停滞 / 断流 / 全局预算到）；
    ///   **校验不过（大小不符 / 不是可执行文件）绝不换源**，理由见下面那段注释。
    /// ⚠ **本机写不进安装位置**（磁盘满 / 目录不可写 / 设备出错）同样**绝不换源**，且当场停表 ——
    ///   换源改变不了"这台机器写不进这个文件"，挨个镜像重试只是白等（见 <see cref="RouteFailedKind"/>）。
    /// ⚠ 预算闸是**全局**的（<c>budget</c> 在换源循环之前起一次，换源不重置）；
    ///   表走完即停 —— 不存在"无限重试"。
    /// ⚠ 上面那三道校验、<c>.part</c> → <c>File.Move</c> 两阶段落盘、停滞闸与取消语义
    ///   全部原样保留（本层一个字都没动它们）。
    /// </summary>
    internal static async Task<GuardSetupDownload> DownloadGuardSetupAsync(
        GuardReleaseAsset asset, IProgress<double>? progress,
        System.Threading.CancellationToken ct)
    {
        string dir = GuardUpdateStagingDir;
        string part = "";          // 下载中的半成品（.part）
        string path = "";          // 校验通过后才出现的正式文件
        try
        {
            if (asset == null || asset.Url.Length == 0)
                return GuardSetupDownload.Fail("没有取到安装包的下载地址", "asset 为空");

            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, StagedFileNameFor(asset.Name));
            part = path + ".part";

            // ⚠ 预算表**在换源循环之前**起，且循环里从不重启它 ⇒ 它量的是"整次更新已经花掉多少"。
            //   若改成每条线路各起一次表，一张 4 条线路的表就等于把上限放宽到 4×20 分钟 ——
            //   那不是"有上限的重试"，而是"无限重试"换了个写法。
            var budget = System.Diagnostics.Stopwatch.StartNew();

            var routes = BuildGuardSetupRoutes(asset.Url);
            if (routes.Count == 0)
                return GuardSetupDownload.Fail("没有取到安装包的下载地址", "线路表为空（原始直链为空）");

            // 最后一条线路的失败原因，用于"全都没成"时如实回报。
            string lastMessage = "安装包没能下载完成", lastRaw = "没有可用的下载线路";
            bool succeeded = false;
            bool viaMirror = false;    // 成功那趟是否经第三方镜像（routes[0] 恒为原始直链）

            // ⚠ 表走完就停（直连 + 3 条镜像），没有任何"再来一轮"的写法。
            for (int i = 0; i < routes.Count; i++)
            {
                ct.ThrowIfCancellationRequested();

                // ⚠ 全局预算在**每一条线路之前**先查一次（i > 0 才查：第一条无论如何都该试）：
                //   预算一旦用完就当场停表，不再去问剩下那些线路 ——
                //   否则"预算已到"只挡得住读数据，仍会为每条剩余线路白等一次响应头（每条最多 30 秒），
                //   那等于让"20 分钟"变成"20 分钟 + 若干次白等"，不是硬上限。
                if (i > 0 && budget.Elapsed.TotalMinutes >= GuardSetupBudgetMinutes)
                {
                    Logger.NoteDiagnosis($"应用内更新：整次更新已用 {budget.Elapsed.TotalMinutes:0.0} 分钟，"
                                       + $"达到全局上限 {GuardSetupBudgetMinutes} 分钟"
                                       + $"⇒ 不再尝试剩余 {routes.Count - i} 条线路，退回下载页");
                    break;
                }

                // ⚠ 换源前把上一条线路留下的半截删掉：这一趟要从**头**收一份新的。
                //   FileMode.Create 虽然也会截断，但"先删再写"把意图写死 ——
                //   半截文件绝不跨线路残留（某条线路彻底失败时，磁盘上不该留着它的 30 MB）。
                DeleteStagedGuardSetup(part);

                string routeUrl = routes[i];
                string routeLabel = RouteLabel(asset.Url, routeUrl);

                // 界面：换源时进度**不重置**（SetStage 只前进不后退，且分母不变），
                // 所以进度条不会倒着走；"正在换一个下载通道重试"这件事由日志落盘留证。
                if (i > 0)
                    Logger.NoteDiagnosis($"应用内更新：前一条下载线路未走通，正在改用第 {i + 1}/{routes.Count} 条线路"
                                       + $"（{routeLabel}）重试；整次更新已用时 {budget.Elapsed.TotalMinutes:0.0} 分钟"
                                       + $"（全局上限 {GuardSetupBudgetMinutes} 分钟）");

                var attempt = await TryFetchGuardSetupOnceAsync(
                    routeUrl, routeLabel, part, asset, progress, budget, ct);

                if (attempt.Ok)
                {
                    succeeded = true;
                    viaMirror = !string.Equals(routeUrl, asset.Url, StringComparison.Ordinal);
                    if (viaMirror) GitHubRoute.MarkMirrorOk(routeUrl);
                    if (i > 0)
                        Logger.NoteDiagnosis($"应用内更新：第 {i + 1}/{routes.Count} 条线路"
                                           + $"（{routeLabel}）已把安装包取回并通过校验");
                    break;
                }
                if (attempt.Kind == RouteFailedKind.Transport && GitHubRoute.IsMirrored(routeUrl))
                    GitHubRoute.MarkMirrorFailed(routeUrl);

                if (attempt.Kind == RouteFailedKind.Cancelled)
                {
                    DeleteStagedGuardSetup(part);
                    return GuardSetupDownload.Cancel();
                }

                lastMessage = attempt.Message;
                lastRaw = $"{routeLabel}：{attempt.Raw}";

                if (attempt.Kind == RouteFailedKind.Content)
                {
                    // ⚠⚠ 校验不过 ⇒ **到此为止，绝不换源**。
                    //   理由：换源能改变的只有"从哪条路取字节"，改变不了"取回来的字节不对"。
                    //   大小不符 / 缺 MZ 头意味着这一份内容**本身**是坏的（或者远端发的就不是安装包），
                    //   换个前缀再下一遍，最可能的结局是**再花几分钟拿到同样一份坏文件** ——
                    //   而且会把用户按在进度条前白等（本单的病根就是"一直失败"，不能再靠"多试几次"糊弄）。
                    //   正确做法是当场停下、**删掉半截**、如实退回下载页让用户自己决定。
                    DeleteStagedGuardSetup(part);
                    Logger.NoteDiagnosis($"应用内更新：校验未通过（{routeLabel}，{attempt.Raw}）"
                                       + "⇒ 内容本身不对，换源也改变不了，不再重试；已清理半截文件，退回下载页");
                    return GuardSetupDownload.Fail(attempt.Message, attempt.Raw);
                }
                if (attempt.Kind == RouteFailedKind.LocalWrite)
                {
                    // ⚠⚠ 本机写不进安装位置 ⇒ **到此为止，绝不换源**（本单新增的这一档）。
                    //   理由：换源能改变的只有"从哪条路取字节"，改变不了"这台机器写不进这个文件"。
                    //   磁盘满 / 安装目录不可写 / 设备出错，换一个下载前缀一件都解决不了 ——
                    //   旧口径把它当 Transport，会让循环挨个镜像再试，纯属白等（最多白等满全局预算），
                    //   最后照样退回下载页。当场停下反而能把时间还给用户。
                    //   ⚠ 降级路径原样保留：仍然只是返回一个 Fail 说明，由调用方照旧打开下载页。
                    DeleteStagedGuardSetup(part);
                    Logger.NoteDiagnosis($"应用内更新：本机无法写入安装位置（{routeLabel}，{attempt.Raw}）"
                                       + "⇒ 与本机磁盘有关、与下载线路无关，换源解决不了，不再重试；已清理半截文件，退回下载页");
                    return GuardSetupDownload.Fail(attempt.Message, attempt.Raw);
                }
                // Transport：路没走通 ⇒ 让循环去取下一条；半截已在下一轮开头删掉。
            }

            // ⚠ 表已走完、且没有一条成功 ⇒ 全部线路都没成：**先删半截**，再如实回报最后一条的原因。
            //   判断用 succeeded 而不是"看 part 在不在"：成功那趟也会留一只 part（等下面三道关），
            //   靠文件存在与否区分不了这两种局面。
            if (!succeeded)
            {
                DeleteStagedGuardSetup(part);
                // ⚠ 退回下载页这条降级路径一个字没动：仍然只是返回一个 Fail 说明，
                //   由调用方（MainWindow.Tools.cs）照旧打开下载页。
                Logger.NoteDiagnosis($"应用内更新：全部 {routes.Count} 条下载线路都没走通"
                                   + $"（最后一条：{lastRaw}，整次更新用时 {budget.Elapsed.TotalMinutes:0.0} 分钟）"
                                   + "⇒ 已清理半截文件，退回下载页");
                return GuardSetupDownload.Fail(lastMessage, lastRaw);
            }

            // ⚠ 下面这三道关照旧**再走一遍**（名字关在 StagedFileNameFor、大小关在 got、内容关在 MZ）：
            //   成功那趟已经初检过，这里是"落盘前最后一次复核"，口径与加镜像之前完全一致。
            long got = new FileInfo(part).Length;
            if (got <= 0)
            {
                DeleteStagedGuardSetup(part);
                return GuardSetupDownload.Fail("下载到的安装包是空的", "文件 0 字节");
            }
            if (asset.Size > 0 && got != asset.Size)
            {
                DeleteStagedGuardSetup(part);
                return GuardSetupDownload.Fail(
                    "下载不完整，已放弃本次更新",
                    $"大小不符：收到 {got} 字节，远端申报 {asset.Size} 字节");
            }
            // 内容关：按类型核验文件头
            bool finalHeaderOk = asset.IsHotPatch ? LooksLikeZipArchive(part) : LooksLikeWindowsExecutable(part);
            if (!finalHeaderOk)
            {
                DeleteStagedGuardSetup(part);
                return GuardSetupDownload.Fail(
                    asset.IsHotPatch ? "下载到的文件不是有效的热更新包，已放弃本次更新" : "下载到的文件不是可用的安装包，已放弃本次更新",
                    asset.IsHotPatch ? "内容不是 ZIP 压缩包（缺少 PK 头）" : "内容不是可执行程序（缺少 MZ 头）");
            }

            string gotSha = FileTrust.Sha256Hex(part);
            var verdict = JudgeGuardSetupDigest(asset.Sha256, gotSha, viaMirror);
            if (!verdict.Ok)
            {
                DeleteStagedGuardSetup(part);
                Logger.NoteDiagnosis($"应用内更新：{verdict.Raw} ⇒ 已删除下载文件，退回下载页");
                return GuardSetupDownload.Fail(verdict.Message, verdict.Raw);
            }
            string trustSummary = verdict.Raw;
            if (!asset.IsHotPatch)
            {
                var sig = FileTrust.VerifySignature(part);
                if (sig == FileTrust.SignatureState.Invalid)
                {
                    DeleteStagedGuardSetup(part);
                    Logger.NoteDiagnosis("应用内更新：安装包带有数字签名但校验失败 ⇒ 已删除下载文件，退回下载页");
                    return GuardSetupDownload.Fail("安装包的数字签名校验失败，已放弃本次更新", "Authenticode 校验失败");
                }
                trustSummary = $"{verdict.Raw}；{FileTrust.Describe(sig)}";
            }
            Logger.NoteDiagnosis($"应用内更新：{trustSummary}");

            // 三道关全过 ⇒ 这一步才让它以正式名字出现（同目录改名，不会有"改到一半"的中间态）
            if (File.Exists(path)) DeleteStagedGuardSetup(path);
            File.Move(part, path);
            part = "";          // 已经改名成功，后面不必再删 .part
            return new GuardSetupDownload(true, path, "安装包已下载完成", "");
        }
        catch (OperationCanceledException)
        {
            DeleteStagedGuardSetup(part);      // 用户取消 / 程序退出：半截文件当场删掉
            return GuardSetupDownload.Cancel();
        }
        catch (Exception ex)
        {
            // 任何异常（停滞超时 / 断网 / 写盘失败 / 对方站点出错）一律走这里 ⇒ 删掉半截文件 + 中性说明。
            DeleteStagedGuardSetup(part);
            Logger.NoteDiagnosis($"下载守护壳安装包未成功（{ex.GetType().Name}: {ex.Message}）⇒ 已清理半截文件，界面退回下载页入口");
            return GuardSetupDownload.Fail("安装包没能下载完成", $"{ex.GetType().Name}: {ex.Message}");
        }
    }
}
