using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DSHGuard;

/// <summary>
/// 插件依赖来源的识别与"该怎么更新它"。
///
/// 为什么需要它（2026-09-15 现场）：
///   DSH 的插件清单里既有 npm 包（能查到最新版本），也有 git 源：
///     · `github:owner/repo#&lt;40位 sha&gt;` —— 钉死在某个提交，版本查询永远查不到新版；
///     · `git+https://host/repo.git`       —— 未写版本号，同样查不到。
///   于是「更新」按钮对它们永远显示"已是最新"或完全不出现，而 dsh-market 这种
///   走另一条通道的插件却能更新。这里把来源分门别类，各自给出正确的更新方式。
/// </summary>
internal static partial class PluginSource
{
    public enum Kind
    {
        Unknown,        // 认不出来，不要动
        Registry,       // 普通 npm 包（可带 ^ / ~ / 精确版本）
        Tarball,        // http(s) 归档直链（.tgz / .tar.gz）：能装，但没有包名、也没有可查的新版本
        GitCommit,      // git 源且钉了某个提交 sha —— 必须去掉 ref 才能更新
        GitRef,         // git 源跟分支或 tag
        GitBare         // git 源未写 ref（默认分支）
    }

    /// <summary>
    /// <c>#ref</c> 的形态（纯解析，只看字符串，不查网）。
    ///
    /// 为什么与 <see cref="Kind"/> 分开（2026-09-18 现场要求）：
    ///   <see cref="Kind"/> 只回答"要不要跟远端提交比"，粒度不够 —— 用户要的是按 ref 类型分流提示：
    ///   「默认分支肯定要报；跟具名分支的另给一种提示，可选升级」。
    ///   而一条 <c>#v1.2.0</c> 与一条 <c>#main</c> 在 <see cref="Kind"/> 眼里都是 <c>GitRef</c>，
    ///   对用户却完全不是一回事：前者指向标签（不可变，默认不报），后者指向分支（跟着走，可选升级）。
    ///
    /// 注意：这里只判形态：「那个名字到底算分支还是标签」必须去问远端
    ///   （见 <see cref="FetchRefKindAsync"/>）。查不到时上层按 <see cref="RefKind.NamedRef"/>
    ///   保守处理并在文案里写明"无法确认"—— 宁可提示得保守，也不许把看不懂的东西说成"已是最新"。
    /// </summary>
    public enum RefKind
    {
        /// <summary>没写 <c>#ref</c>（或只写了一个空 <c>#</c>），即跟仓库默认分支（gitee/github 实测均为 master）。</summary>
        DefaultBranch,
        /// <summary><c>#&lt;hex&gt;</c>，即钉死在某个提交。提交不可变，即永远不报"有新提交"。</summary>
        Commit,
        /// <summary><c>#&lt;名字&gt;</c>，即跟分支或标签；究竟哪种由远端判定给出（<see cref="FetchRefKindAsync"/>）。</summary>
        NamedRef,
        /// <summary><c>#ref</c> 形态本身不合规范（含空白 / 控制字符 / 非 ASCII / 长度越界 / 路径穿越），即不判、不报。</summary>
        Invalid
    }

    /// <summary>
    /// 「仓库最新提交」这次到底查没查到 —— 判定 git 源有没有新版时必须先看它。
    ///
    /// 为什么要有这个枚举（现场：gitee 源插件永远提示更新）：
    ///   旧口径只有"远端提交与锁文件一不一样"一个判据，而 <c>SameCommit</c> 对任一侧为空
    ///   一律返回 false，即「远端查不到」与「远端确实变了」挤在同一个出口，全都报"有更新"。
    ///   网络断了、站点不支持、仓库私有 —— 这些都不是"有新版本"，只能如实说"查不到"。
    /// </summary>
    public enum CommitConfidence
    {
        /// <summary>拿不到远端提交（网络失败 / 站点不支持 / 仓库不可访问），即未知，不是"有更新"。</summary>
        NotQueryable,
        /// <summary>真去查过（HTTP 通了、也解析了响应），即拿到了就是拿到了，拿不到就是这仓库没有可读提交。</summary>
        Queried,
        /// <summary>响应读到了但里面没有能用的提交号（结构变了 / 报文不是提交列表），即未知。</summary>
        Unknown
    }

    /// <summary>
    /// 这条依赖长什么样（纯函数，便于自检）。
    ///
    ///  · 认得的写法（来源口径只有这一份，安装/更新/查新/展示都从这里取结论）：
    ///   · <c>github:o/r[#ref]</c>（另有 <c>gitlab:</c> / <c>bitbucket:</c> / <c>gitee:</c> 简写）；
    ///   · <c>git+https://host/o/r.git</c> / <c>git://host/o/r.git</c> / <c>https://host/o/r.git</c>；
    ///   · <c>file:</c>（本地路径形态，归 git 档；界面归类另见 <c>PluginManager.ClassifySource</c>）；
    ///   · <c>git@host:o/r.git[#ref]</c>（scp 形态，见 <see cref="IsScpGitSource"/>）。
    ///   其余一律 <see cref="Kind.Registry"/>（普通 npm 包，可带 <c>^</c> / <c>~</c> / 精确版本）。
    ///
    ///  · 为什么补 scp 形态（2026-09-18 现场：同一份声明两套身份）：
    ///   展示层 <see cref="ParseGitRepo"/> 一直认 <c>git@host:o/r.git</c>（"作者主页"等链接照常给出），
    ///   而本方法旧的前缀表不含 <c>git@</c>，即同一条 spec 在展示层是 git 仓库、在这里却是 npm 包
    ///   所以 卡片会拿它去镜像源查"最新版本"（必然查不到，即显示成失败/待确认），两套解析各说各话。
    ///   本壳的安装白名单 <c>PluginManager.IsValidGitSource</c> 拒绝 scp 形态（明令不许把凭据形态
    ///   当安装来源），即判成 git 源后，查新侧那道形态闸门（<c>MainWindow.CanInstallPluginSource</c>）
    ///   自动接管，即该插件落 <see cref="Kind"/> 之外记为 <c>Unknown</c>：不报有新版、不出更新按钮，
    ///   与"装不上也升不动"这一事实一致（失败关闭），不再去 npm 侧瞎查。
    ///
    /// 注意：识别必须严（前缀表是闭合的：普通 npm 包名绝不许被误判成 git 源）：
    ///   仅凭"含 <c>@</c> + 冒号"这种通用写法是不够的 —— <c>foo@Dev:abc/def</c> 也能凑出那个形状，
    ///   那样会把包名误判成 git 源（最典型的是 <c>@scope/name</c>：必须仍是 <see cref="Kind.Registry"/>）。
    ///   故只认字面 <c>git@</c> 开头 + 站点在 <see cref="GitHosts"/> 白名单内 + 路径含 <c>/</c>，
    ///   判据与 <see cref="ParseGitRepo"/> 完全同一套（展示/更新/查新三处不再各说各话）。
    /// </summary>
    public static Kind Classify(string? spec)
    {
        // 入口剥外层引号：catalog 的 install 字段把归档 URL 写成 add "https://…tgz"，
        //   PluginMarket.InstallSource 取末 token 会把那对引号一起带下来。不剥的话
        //   StartsWith("https://") 与 EndsWith(".tgz") 双双落空 ⇒ 归档档成死代码。
        //   与 PluginManager.IsValidGitSource 的 .Trim('"', '\'') 同口径（那边早就剥了）。
        string s = (spec ?? "").Trim().Trim('"', '\'');
        if (s.Length == 0) return Kind.Unknown;

        bool gitLike = s.StartsWith("github:", StringComparison.OrdinalIgnoreCase)
                    || s.StartsWith("gitlab:", StringComparison.OrdinalIgnoreCase)
                    || s.StartsWith("bitbucket:", StringComparison.OrdinalIgnoreCase)
                    || s.StartsWith("git+", StringComparison.OrdinalIgnoreCase)
                    || s.StartsWith("git://", StringComparison.OrdinalIgnoreCase)
                    || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && s.Contains(".git", StringComparison.OrdinalIgnoreCase)
                    || s.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                    || IsScpGitSource(s);        // scp 形态：git@host:owner/repo[.git][#ref]（见下方方法）
        // 归档直链（http(s) 的 .tgz/.tar.gz）单独一档，**不进 gitLike**：它既不是仓库地址、
        //   也不是 npm 包名。旧版它落 Registry ⇒ 被 IsValidPackageName 拒（catalog 实测 801/8655 条）。
        if (!gitLike) return IsArchiveSource(s) ? Kind.Tarball : Kind.Registry;

        int hash = s.LastIndexOf('#');
        if (hash < 0) return Kind.GitBare;

        string refPart = s.Substring(hash + 1).Trim();
        if (refPart.Length == 0) return Kind.GitBare;
        return Regex.IsMatch(refPart, "^[0-9a-fA-F]{7,40}$") ? Kind.GitCommit : Kind.GitRef;
    }

    /// <summary>
    /// 归档直链判据（纯函数，可自检）。三条同时成立才算：
    ///   ① scheme 是 https（明文 http 拒绝：归档要下载解压，中间人可直接换包）；
    ///   ② host 在 <see cref="GitHosts"/> 白名单内；③ 路径以 .tgz / .tar.gz 结尾。
    /// 为什么 host 要过白名单：归档会真的被下载解压，放行任意 host 等于开了个远程代码投递口。
    /// 实测（catalog 2026.1104.14928，8655 条）：被旧版误杀的 801 条**全部**是 github.com 的
    ///   release 资产直链（531 条钉具体 tag、270 条走 <c>releases/latest/download</c>），
    ///   所以白名单沿用现有 4 家即可，不需要为归档新发明一份名单。
    /// 刻意**不复用** <c>PluginManager.IsValidGitSource</c>：那条是 git 安装闸（实测对裸
    ///   <c>https://…</c> 一律 false，scheme 分支只列了 file/git/http/ssh，https 落空返回 false），
    ///   而 <c>NeedsGitFor => IsValidGitSource</c> 必须继续对归档返回 false —— 装归档不该拉 git。
    /// </summary>
    public static bool IsArchiveSource(string? spec)
    {
        string s = (spec ?? "").Trim().Trim('"', '\'');
        if (s.Length == 0) return false;
        // 含 `..` 一律不算归档 —— 与安装闸同口径（PluginManager.IsValidGitSource 里那条
        //   `if (s.Contains("..")) return false`）。为什么不能只靠 Uri 规范化：实测
        //   `https://github.com/o/../a.tgz` 会被 Uri 归一成 /a.tgz，但 **编码形态不会**
        //   （`/o/..%2f..%2fa.tgz` 原样保留），不同下载器处理不一致；归档要下载并解压，
        //   这里保守拒绝。真实数据零损失：catalog 那 801 条归档 URL 含 `..` 的是 0 条。
        if (s.Contains("..", StringComparison.Ordinal)) return false;
        if (!(s.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
              || s.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))) return false;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return false;
        // 只放 https：归档会真的下载并解压，明文 http 等于允许中间人把包换掉。
        //   与安装闸同口径（PluginManager.IsValidGitSource 也拒 http://）。
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        string host = uri.Host.ToLowerInvariant();
        // host 用**精确相等**，不放宽到子域：本仓已有两种语义（PluginManager.IsValidGitSource:5044
        //   与 PluginMarket:462 是精确相等；GitHosts 的展示判据 :1100 为 bitbucket 翻页特意放宽
        //   EndsWith("."+known)）。归档是「下载并解压」的高风险路径，这里跟安装闸对齐，
        //   不再新增第三种。实测 catalog 801 条归档 URL 的 host 全是精确 github.com，放宽无收益。
        foreach (string known in GitHosts)
            if (host == known) return true;
        return false;
    }

    /// <summary>
    /// scp 形态地址的形状（闭合，比 <see cref="SplitHostPath"/> 里那条展示用正则更严）。
    ///
    /// <c>(?&lt;host&gt;[^:/@?#\s]+)</c> 里的 <c>@ ? #</c> 是刻意排除的：
    ///   · 收起 <c>@</c> -> <c>git@github.com@evil:a/b</c> 这类"两个 @"的怪写法不进 git 档；
    ///   · 收起 <c>?</c> / <c>#</c> -> host 段不许挂查询串或 <c>#ref</c>。
    /// 中间的仓库路径不许含空白 / <c>#</c> / <c>?</c> / <c>\</c>，且必须含 <c>/</c>
    /// （无 <c>/</c> 的 <c>host:path</c> 可能只是 Windows 盘符写法，不能当成 git 源）。
    ///
    /// 注意：末尾那个可选 <c>(?&lt;hash&gt;#[\x21-\x7E]*)?</c> 少不得（第一版漏了它，自检当场抓住）：
    ///   path 段把 <c>#</c> 排除在外，即没有这一组时，<c>git@host:a/b.git#main</c> 这种带 ref 的写法
    ///   整串匹配不上，即 <see cref="Classify"/> 把它当 npm 包，即本缺陷（展示层认、判据不认）原样留着。
    ///   而展示层 <see cref="ParseGitRepo"/> 是先 <c>RepoWithoutRef</c> 再解析（见其 L693） ->
    ///   本形状用的是同一口径：ref 那截只用来认出整串的形状，不参与 host / owner / repo 判定，
    ///   合规性仍由 <see cref="ClassifyRef"/> / <see cref="IsWellFormedRef"/> 一处说了算（此处不另立判据）。
    ///   字符集取 <c>[\x21-\x7E]</c>（可打印 ASCII，去空白；<c>[ -~]</c> 含 ASCII 32 空格，是坑）：
    ///   非 ASCII ref（<c>#分支</c>）与含空白的 ref（<c>#main --upload-pack=evil</c>）都不匹配
    ///   所以 保守落 <see cref="Kind.Registry"/>（归属待确认）—— 与 <see cref="IsWellFormedRef"/> 的
    ///   "ref 只许 ASCII、不许内层空白"口径一致，且不会先被算成 git 源、更不会瞎报更新
    ///   （这类写法本来就装不上也升不动）。
    /// </summary>
    private static readonly Regex ScpGitShape = new(
        @"^git@(?<host>[^:/@?#\s]+):(?<path>[^#?\s\\]*/[^#?\s\\]*)(?<hash>#[\x21-\x7E]*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// 是不是 scp 形态的 git 地址（<c>git@host:owner/repo[.git][#ref]</c>）—— <see cref="Classify"/> 的第 7 种形态。
    ///
    /// 判据三条全中才算（缺一不可，这是"别把 npm 包名误判成 git 源"的全部保障）：
    ///   ① 字面以 <c>git@</c> 开头（不是笼统的 <c>user@host:</c> —— 那形状 <c>foo@Dev:abc/def</c> 照样能凑出来）；
    ///   ② 站点（去端口）在 <see cref="GitHosts"/> 闭合白名单内 —— 与 <see cref="ParseGitRepo"/> 同一份白名单；
    ///   ③ 仓库路径能切成 <c>owner/repo</c> 两段（复用 <see cref="SplitOwnerRepo"/>，即结尾 <c>.git</c> 与第 3 段之后的路径同 <see cref="ParseGitRepo"/> 口径）。
    ///
    ///  · 为什么必须这么严（`@scope/name` 是最典型的误判候选）：
    ///   npm 的 <c>@scope/name</c> 不含冒号，即连 <see cref="ScpGitShape"/> 都匹配不上；
    ///   而 <c>foo@Dev:abc/def</c>（含 <c>@</c> 又含冒号）只是"形状像"，倒在判据 ②（host 不在白名单）。
    ///   两条合起来，即普通 npm 包名一律落回 <see cref="Kind.Registry"/>，`@scope/name` 一个都没被带走。
    /// </summary>
    private static bool IsScpGitSource(string s)
    {
        if (!s.StartsWith("git@", StringComparison.OrdinalIgnoreCase)) return false;
        var m = ScpGitShape.Match(s);
        if (!m.Success) return false;

        string host = m.Groups["host"].Value.ToLowerInvariant();
        int colon = host.IndexOf(':');
        if (colon >= 0) host = host.Substring(0, colon);          // 去端口（host:port:owner/repo）
        if (Array.IndexOf(GitHosts, host) < 0) return false;       // 白名单外，即不是 git 源

        var (owner, repo) = SplitOwnerRepo(m.Groups["path"].Value);
        return owner.Length > 0 && repo.Length > 0;
    }

    /// <summary>去掉 `#ref` 之后的仓库地址（GitCommit 更新时用它跟默认分支最新）。</summary>
    public static string RepoWithoutRef(string? spec)
    {
        string s = (spec ?? "").Trim();
        int hash = s.LastIndexOf('#');
        return hash < 0 ? s : s.Substring(0, hash);
    }

    /// <summary>`#ref` 那一截（无 `#`，即空串；`#` 后为空也，即空串）。原样返回，不去空白。</summary>
    public static string RefPart(string? spec)
    {
        string s = (spec ?? "").Trim();
        int hash = s.LastIndexOf('#');
        return hash < 0 ? "" : s.Substring(hash + 1);
    }

    // —— ② 按 ref 类型分流：默认分支 / 钉死提交 / 具名分支 / 标签 / 非法 ——
    //
    // 用户两轮原话（2026-09-18）：
    //   「master 肯定要报」「如果是分支版本的有另一种提示方法，可选升级」
    //   「gitee 是个共同 contribute 的 git 平台，所以应该读的是参与者们的提交吧？」
    // 所以 本壳比的是「仓库默认分支（或用户钉的那个 ref）的最新提交」，与仓库的发行版/标签无关；
    //   二者本来就会不一致（作者持续在 master 提交却不打新标签）—— 这不是 bug，但必须写明白。
    //
    // 分流判据表（本段是唯一实现处，UI 与自检都从这里取结论）：
    //   · 无 ref -> DefaultBranch：常态判"有新提交"，计入一键更新（用户：肯定要报）；
    //   · #<40位/7位 hex> -> Commit：钉死，永不报（提交不可变）；
    //   · #<名字> 且远端是分支，即 NamedRef + Branch：报"可选升级"，不计入一键更新；
    //   · #<名字> 且远端是标签，即 NamedRef + Tag：默认不报；标签被移动（罕见）才提示；
    //   · #<名字> 远端问不出来，即 NamedRef + Unknown：保守不报（失败关闭），文案写明"无法确认"。

    /// <summary>
    /// 远端那个 ref 名字究竟是分支还是标签（查不到就是 <see cref="Unknown"/>，即失败关闭）。
    /// </summary>
    public enum RefMatchKind
    {
        /// <summary>`/branches` 与 `/tags` 都问过（或问到其一）但都没有这个名字 —— 具名 ref 已不存在。</summary>
        Missing,
        /// <summary>没查成（网络 / 站点不支持 / 未登录），即不许据此报更新。</summary>
        Unknown,
        /// <summary>远端确认为分支，即跟分支，可选升级。</summary>
        Branch,
        /// <summary>远端确认为标签，即不可变，默认不报。</summary>
        Tag
    }

    /// <summary>
    /// 探远端 ref 这一次为什么没问成（随 <see cref="RefProbe"/> 一起向上带的失败类别）。
    ///
    /// 为什么要有它（2026-09-19 用户实测，原话：「另外如图3，你这个更新状态是啥？」）：
    ///   卡片正文是「更新状态待确认（未取到仓库最新提交）」，而悬停把三种原因混成一句
    ///   「站点不支持或没登录、仓库私有、当时网络不通，都可能是原因」——
    ///   诚实，但不告诉用户这次到底是哪一种（实测现场：gitee 接口当时回 403 限流，
    ///   用户看到的仍是一句"都可能"）。判据本来就在 <see cref="FetchRefKindAsync"/> 的分诊里算出来了
    ///   （见 <see cref="IsRefProbeNetworkNoise"/>），只是没往上传，即本枚举就是那位"没传上去的信息"。
    ///
    /// 注意：与 <see cref="IsRefProbeNetworkNoise"/> 同源（本项目反复栽在"两份会漂移的判据"上，不许再来一套）：
    ///   两者的唯一实现都是 <see cref="ClassifyRefProbeFailure"/> —— 本枚举是它的返回值，
    ///   噪音判据就是"类别 != <see cref="None"/>"，等价性在那边的注释里逐条对过。
    ///
    /// 映射（HTTP 情形，即类别，即日志级别，级别沿用既有分诊、未改一字）：
    ///   · <c>403</c> / <c>429</c> -> <see cref="RateLimited"/>（站点风控 / 匿名限流 / 配额），即 [WARN]
    ///   · <c>401</c> -> <see cref="Unauthorized"/>（未登录，私有仓库看不出存不存在），即 [WARN]
    ///   · <c>5xx</c> -> <see cref="Server"/>（远端自己故障 / 维护），即 [WARN]
    ///   · 超时 / 连不上 / TLS / <c>SocketException</c> / <c>IOException</c> -> <see cref="Network"/> -> [WARN]
    ///   · <c>200</c> 却读不出内容（提交号 / ref 列表），即 <see cref="Shape"/> -> [ERROR]，不降噪
    ///   · <c>404</c>，即不归本枚举管（远端给的答案：走既有 <see cref="RefMatchKind.Missing"/>，语义一字不动）
    ///
    /// 注意：失败关闭不因本枚举而变：任何类别都不会让界面报"有更新"（不出更新按钮、
    ///   不进「一键更新 N 个」）—— 本枚举只决定"说不清时能不能说清是哪一种说不清"，
    ///   完全不参与"有没有新版"的判定（那仍然只有 <see cref="DecideUpdate"/> 一处说了算）。
    /// </summary>
    public enum RefProbeFailure
    {
        /// <summary>
        /// 没有可指名的失败类别：查成了、远端给了答案（Missing）、压根没去查（形态不合规范），
        /// 以及 <c>404</c> / <c>400</c> 这类不归本枚举管的情形（404 有自己的答案语义，见上面的映射表）。
        /// 所以 它不等于"一切正常"，只表示"这次失败没有可指名道姓的类别"（拿不准就别说，见
        /// <see cref="RefProbeFailureHint"/> 的措辞纪律：拿不准返回空串，绝不编一个原因）。
        /// </summary>
        None,
        /// <summary><c>403</c> / <c>429</c>：站点风控 / 匿名限流 / 配额（gitee 匿名查接口实测常回 403）。</summary>
        RateLimited,
        /// <summary><c>401</c>：未登录（私有仓库：我们根本看不出它存不存在）。</summary>
        Unauthorized,
        /// <summary>本机到远端不通：超时 / 连不上 / DNS / TLS 握手失败 / 连接被重置。</summary>
        Network,
        /// <summary>远端站点自己故障或维护（<c>5xx</c>）。</summary>
        Server,
        /// <summary>
        /// 本壳这侧的问题：HTTP 通了（200）却读不出内容（提交号 / ref 列表的形状不认得），
        /// 或判据/代码自己抛了（<see cref="IsRefProbeNetworkNoise"/> 明确判 false 的那类）——
        /// 仍落 [ERROR]、不许跟着网络类一起降噪：那是本壳要修的东西，
        /// 把它写成"你的网络不好"才是真误导（见 <see cref="FetchRefKindAsync"/> 的注释②）。
        /// 注意：两条路都是这个口径（<see cref="FetchRepoLatestDetailedAsync"/> 亦然，2026-09-19 对齐）：
        ///   网络类降 [WARN]、本类别永远 [ERROR]。
        /// </summary>
        Shape
    }

    /// <summary>某个具名 ref 的远端判定结果（<see cref="FetchRefKindAsync"/> 的产物）。</summary>
    /// <param name="Kind">分支 / 标签 / 不存在 / 问不出来。</param>
    /// <param name="Sha">该 ref 当前指向的提交（查询失败为空串）。</param>
    /// <param name="Date">该提交的日期（取不到为空串）。</param>
    /// <param name="Author">该提交的作者名（取不到为空串）。</param>
    /// <param name="Failure">
    /// <see cref="RefMatchKind.Unknown"/> 时为什么问不出来（见 <see cref="RefProbeFailure"/>）；
    /// 查成了（Branch/Tag）与"远端给了答案"（Missing）一律为 <see cref="RefProbeFailure.None"/>。
    /// 注意：带默认值，即既有的 4 参构造点（<c>new RefProbe(kind, sha, date, author)</c>）逐字不用改，
    ///   这是 2026-09-19 补字段时特意留的兼容口（本文件不许因为加一位就逼着调用点全改一遍）。
    /// </param>
    public readonly record struct RefProbe(RefMatchKind Kind, string Sha, string Date, string Author,
                                           RefProbeFailure Failure = RefProbeFailure.None);

    /// <summary>
    /// <c>#ref</c> 的纯形态判定（不查网，便于自检直接断言）。
    ///
    /// 注意：与 <see cref="Classify"/> 有一处刻意的不同，务必别改回去：
    ///   写了一个 <c>#</c> 却什么都没跟（<c>…repo.git#</c>）时，<see cref="Classify"/> 把它当
    ///   <see cref="Kind.GitBare"/>（"跟默认分支"），这里却判 <see cref="RefKind.Invalid"/>。
    ///   理由是失败关闭：用户既然写了 <c>#</c> 就是要钉某个 ref，只是写漏了 —— 此时按默认分支报更新
    ///   正是"乱报"的一种；宁可不判不报（界面如实写"待确认"），也不替他猜成"跟默认分支"。
    /// </summary>
    public static RefKind ClassifyRef(string? spec)
    {
        string s = (spec ?? "").Trim();
        var k = Classify(s);
        if (k is Kind.Registry or Kind.Unknown or Kind.Tarball) return RefKind.Invalid;
        // 归档必须显式列进来：它以前落 Registry 所以被上面那条挡住了，加了 Tarball 档后若不列，
        //   它会一路穿到「没写 # ⇒ DefaultBranch」那支 —— 等于替用户宣布「这条跟默认分支走」，
        //   而归档根本没有分支可言。这正是本方法注释警告的「乱报」，SelfTest 里那条断言的口径。
        if (k == Kind.GitCommit) return RefKind.Commit;

        // 真· 没写 #，即跟默认分支（用户的"master 肯定要报"就是这一支）
        if (s.LastIndexOf('#') < 0) return RefKind.DefaultBranch;

        // 写了 # 却是空的（或只剩空白），即畸形写法，保守判 Invalid（见上面的理由）
        if (k == Kind.GitBare) return RefKind.Invalid;

        return IsWellFormedRef(RefPart(s)) ? RefKind.NamedRef : RefKind.Invalid;
    }

    /// <summary>
    /// 具名 ref 的字符白名单（闭合，仿 <c>PluginManager.IsValidGitOwnerRepo</c> 的口径）：
    ///   · 去首尾空白后长度 1..64；
    ///   · 只允许 ASCII 字母数字与 <c>. - _ /</c>；
    ///   · 不许含内层空白 / 控制字符（<c>#main --upload-pack=evil</c> 这类夹带在此被拒）；
    ///   · 不许 <c>..</c>、不许首尾 <c>/</c> 或 <c>.</c>（git 自己的 ref 规则）。
    /// 不合规范，即上层不判不报（见 <see cref="RefKind.Invalid"/>）。
    /// </summary>
    internal static bool IsWellFormedRef(string? rawRef)
    {
        string r = (rawRef ?? "").Trim();
        if (r.Length == 0 || r.Length > 64) return false;
        foreach (char c in r)
        {
            if (c > 0x7F) return false;                                        // 非 ASCII（含中文全角）
            if (char.IsWhiteSpace(c) || char.IsControl(c)) return false;       // 内层空白 / 控制字符
            if (char.IsLetterOrDigit(c)) continue;
            if (c == '.' || c == '-' || c == '_' || c == '/') continue;
            return false;
        }
        if (r.Contains("..")) return false;
        if (r.StartsWith('/') || r.EndsWith('/')) return false;
        if (r.StartsWith('.') || r.EndsWith('.')) return false;
        return true;
    }

    /// <summary>这个字符串像不像一个提交号（与 <c>PluginManager.GitRemoteVerdict</c> 同一口径）。</summary>
    public static bool LooksLikeSha(string? s) => System.Text.RegularExpressions.Regex.IsMatch((s ?? "").Trim(), "^[0-9a-fA-F]{7,40}$");

    /// <summary>
    /// 两端提交是不是同一个（纯函数）：只比前 7 位、忽略大小写，任一侧为空，即 <c>false</c>。
    /// 这是 <c>PluginManager.SameCommit</c> 的实现处（那边是转发，判据只有这一份）。
    /// 注意：这个 <c>false</c> 只表示"判不出相同"，不再等于"有新提交" —— 判有没有新版一律走
    /// <see cref="DecideUpdate"/>（它会把"远端查不到"与"远端确实变了"分开）。
    /// </summary>
    public static bool SameSha(string? lockedCommit, string? remoteCommit)
    {
        string a = (lockedCommit ?? "").Trim();
        string b = (remoteCommit ?? "").Trim();
        if (a.Length < 7 || b.Length < 7) return false;
        return string.Equals(a.Substring(0, 7), b.Substring(0, 7), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// git 源「有没有新版」的唯一判定结果（<see cref="DecideUpdate"/> 的产物）。
    /// <c>PluginManager.GitUpdateVerdict</c> 是它在界面层的镜像（那边转发到这里，判据只有这一份）。
    /// </summary>
    public enum UpdateDecision
    {
        /// <summary>说不清（远端查不到 / 响应读不出提交号 / ref 写法不合规范），即界面如实写"待确认"，不报。</summary>
        Unknown,
        /// <summary>远端提交与锁文件里的同一个，即没有新版。</summary>
        UpToDate,
        /// <summary>确实有新提交，且该自动跟（默认分支），即计入「一键更新 N 个」。</summary>
        HardNewCommit,
        /// <summary>确实有新提交，但该由用户决定（具名分支 / 标签被移动），即提示"可选升级"，不计入计数。</summary>
        AdvisoryNewCommit
    }

    /// <summary>
    /// git 源「有没有新版」的唯一判据（纯函数，按 ref 类型分流）。
    ///
    /// 为什么要有 ref 分流（用户两轮原话 2026-09-18）：
    ///   「master 肯定要报」「如果是分支版本的有另一种提示方法，可选升级」
    ///   「gitee 是个共同 contribute 的 git 平台，所以应该读的是参与者们的提交吧？」
    /// 所以 本壳比的是仓库默认分支（或用户钉的那个 ref）的最新提交，与仓库的发行版/标签无关；
    ///   二者本来就会不一致（作者持续在 master 提交却不打新标签）—— 这不是 bug，但必须写明白。
    ///
    /// 分流表：
    ///   · <see cref="RefKind.DefaultBranch"/>，即常态判"有新提交"（HARD，计入一键更新）；
    ///   · <see cref="RefKind.Commit"/>，即钉死在提交，提交不可变，即永不报；
    ///   · <see cref="RefKind.NamedRef"/> + Branch，即可选升级（ADVISORY，不计入计数）；
    ///   · <see cref="RefKind.NamedRef"/> + Tag，即标签不可变，即默认不报；
    ///                                               标签被移动（罕见），即可选升级；
    ///   · <see cref="RefKind.NamedRef"/> + Unknown/Missing，即失败关闭：不报（说不清就不说）；
    ///   · <see cref="RefKind.Invalid"/> -> ref 写法不合规范，即不判不报。
    ///
    /// 「失败关闭」在这里的含义是宁可不报，不可乱报：远端问不出来时，即使用户钉的分支真变了，
    /// 也只说"待确认"——因为此刻我们证明不了它变了，而报错的代价是诱导用户做一次不该做的升级。
    /// </summary>
    public static UpdateDecision DecideUpdate(string? lockedCommit, string? remoteCommit,
                                              CommitConfidence confidence,
                                              RefKind refKind, RefMatchKind match)
    {
        if (confidence != CommitConfidence.Queried) return UpdateDecision.Unknown;
        string remote = (remoteCommit ?? "").Trim();
        // 远端必须是像提交号的东西才敢说"变了"：站点返回一坨 HTML/message 时不是提交变化。
        if (!LooksLikeSha(remote)) return UpdateDecision.Unknown;
        string locked = (lockedCommit ?? "").Trim();
        if (LooksLikeSha(locked) && SameSha(locked, remote)) return UpdateDecision.UpToDate;

        switch (refKind)
        {
            // 钉死在某个提交：提交不可变，"远端变了"只可能是我们自己换了 ref，不是有新版。
            case RefKind.Commit:
                return UpdateDecision.UpToDate;

            // ref 写法不合规范（空白/控制字符/非 ASCII/路径穿越）：不判不报。
            case RefKind.Invalid:
                return UpdateDecision.Unknown;

            // 跟具名分支或标签：必须由远端判定背书才敢报（失败关闭）。
            case RefKind.NamedRef:
                return match switch
                {
                    // 分支跟着走，即有新提交，但可选（用户有意钉住的分支，不许顺手升）。
                    RefMatchKind.Branch => UpdateDecision.AdvisoryNewCommit,
                    // 标签本应不可变；走到这里说明它就指到了另一个提交，即标签被移动了（罕见），即可选升级。
                    RefMatchKind.Tag => UpdateDecision.AdvisoryNewCommit,
                    // Unknown（没查成）/ Missing（远端已无这个名字）：证明不了它变了，即失败关闭，只报待确认。
                    _ => UpdateDecision.Unknown
                };

            // 默认分支：用户明确要求「肯定要报」。
            default:
                return UpdateDecision.HardNewCommit;
        }
    }

    /// <summary>提交号前 7 位（不足则原样）。</summary>
    public static string ShortSha(string? sha)
    {
        string s = (sha ?? "").Trim();
        return s.Length >= 7 ? s.Substring(0, 7) : s;
    }

    /// <summary>
    /// 「跟到了哪个 ref」——写进悬停与卡片，让用户一眼看清比的是谁
    /// （用户：「插件管理页一直在报 09-17 有新提交，但发布页最新是 09-05 —— 你应该写明白」）。
    /// </summary>
    public static string RefDescription(string? spec, RefMatchKind match)
    {
        switch (ClassifyRef(spec))
        {
            case RefKind.DefaultBranch: return "仓库默认分支";
            case RefKind.Commit: return $"已钉在提交 {ShortSha(RefPart(spec))}";
            case RefKind.Invalid: return "来源里的 ref 写法无法识别";
            default:
                string name = RefPart(spec).Trim();
                return match switch
                {
                    RefMatchKind.Branch => $"远端分支 {name}",
                    RefMatchKind.Tag => $"远端标签 {name}",
                    RefMatchKind.Missing => $"远端已无 {name} 这个分支或标签",
                    _ => $"#{name}（无法确认是分支还是标签）"
                };
        }
    }

    /// <summary>
    /// 「比的是谁」那句话的完整说明（纯函数，便于自检断言）。
    /// 核心是把事实说透：本壳比的是提交，与仓库的发行版（标签）无关（用户的硬要求：
    /// 这句话必须写明白，不许删）。
    ///
    /// 注意：标准表述（2026-09-19 文案标准化）：一句一事，不串句、不解释"为什么会不一致"
    ///   （那属于过度解释 —— 用户原话：不许弱智化或过度解释）。
    ///   · 分隔符一律用「；」（不用破折号串句）；
    ///   · 判据表述一律用「与仓库的发行版（标签）无关」：口语说法「不是一回事」已按用户实测反馈
    ///     （2026-09-19：「你这些注释太口语化了，标准化！」）换成正式表述；
    ///   · 「发行版（标签）」这五个字连同括号一个都不许丢 —— 它承担"比的是提交、不是标签"这一硬要求。
    /// </summary>
    public static string CompareBasisNote(string? spec, RefMatchKind match)
    {
        string who = RefDescription(spec, match);
        // 钉死的提交不会变，即那句话要换个说法，不能写成"按…的最新提交比对"
        if (ClassifyRef(spec) == RefKind.Commit)
            return $"{who}；钉死的提交不会移动，本壳不会提示它有更新；"
                 + "与仓库的发行版（标签）无关。";
        return $"按{who}的最新提交比对；与仓库的发行版（标签）无关。";
    }

    /// <summary>
    /// 「可选升级」那行的卡片文案（纯函数，唯一实现处）：一律含「可选」二字（用户要求），
    /// 并说清"跟的是谁"。分支与"标签被移动"措辞不同 —— 前者是常态（分支本来就会往前走），
    /// 后者是罕见异常，必须让用户看得出区别。
    ///
    /// 注意：本类（以及这里的枚举）是 internal，即上面 <c>PluginManager.GitAdvisoryText</c> 的转发
    ///   也必须是 internal（public 方法不许接受更低可访问性的参数类型，CS0051）。
    /// </summary>
    public static string AdvisoryText(RefMatchKind match, string? refName, string? shortSha)
    {
        string name = (refName ?? "").Trim();
        string sha = (shortSha ?? "").Trim();
        if (match == RefMatchKind.Tag)
            return sha.Length > 0
                ? $"可选升级：标签 {name} 已被移动到 {sha}（罕见）"
                : $"可选升级：标签 {name} 已指向另一个提交（罕见）";
        return sha.Length > 0
            ? $"可选升级：远端分支 {name} 有新提交 {sha}"
            : $"可选升级：远端分支 {name} 有新提交";
    }

    /// <summary>
    /// 「远端已无这个分支或标签」/「无法确认是分支还是标签」这类说不清的情形，卡片上的中性文案
    /// （纯函数；能说清时返回空串，即老路径零改动）。措辞只陈述事实，既不说是新版、也不说是最新。
    /// </summary>
    public static string RefUnknownText(RefKind refKind, RefMatchKind match)
    {
        if (refKind != RefKind.NamedRef) return "";
        return match switch
        {
            RefMatchKind.Missing => "更新状态待确认（远端已无这个分支或标签）",
            RefMatchKind.Unknown => "更新状态待确认（无法确认是分支还是标签）",
            _ => ""
        };
    }

    /// <summary>
    /// <see cref="RefProbeFailure"/>，即悬停里那句「原因」（纯函数；文案的唯一实现处）。
    ///
    /// 存在的理由（用户 2026-09-19 实测，原话：「另外如图3，你这个更新状态是啥？」）：
    ///   卡片正文是「更新状态待确认（未取到仓库最新提交）」，而悬停把三种原因混成一句
    ///   「站点不支持或没登录、仓库私有、当时网络不通，都可能是原因」——诚实但不指名。
    ///   本壳在这次查询里已经知道是哪一种（见 <see cref="RefProbeFailure"/> 的映射表），
    ///   这里把它翻成用户能懂的一句话；上层（卡片悬停）照抄这一句即可，别再自己写一套措辞。
    ///
    /// 注意：措辞纪律（与 <c>MainWindow.UnsupportedSourceNote</c> 同一口径，2026-09-19 文案标准化收紧）：
    ///   只陈述事实，不含内部标识、不含命令行、不出现 HTTP 代号、不出现站点专名、不猜；
    ///   一句一事（一行内不串"下一步"——那由 <see cref="RefProbeFailureNextStep"/> 单独给），
    ///   不用破折号串句，不解释"为什么会这样"。
    ///   拿不准（<see cref="RefProbeFailure.None"/>），即返回空串，
    ///   调用方（<c>MainWindow.UpdateStatusHover</c>）据此如实写「暂无法确定」——
    ///   这里绝不替它编一个原因，调用方也不许编。
    /// </summary>
    public static string RefProbeFailureHint(RefProbeFailure failure) => failure switch
    {
        // 实测现场：匿名查接口被站点风控拒掉（限流），即用户看到的却是一句"都可能"。
        RefProbeFailure.RateLimited => "远端站点拒绝了本次查询（请求过于频繁，或未允许匿名访问）。",
        RefProbeFailure.Unauthorized => "远端站点要求登录，该仓库可能是私有的。",
        RefProbeFailure.Network => "本机与远端站点之间连接未通（连接超时或被中途中断）。",
        RefProbeFailure.Server => "远端站点自身故障或正在维护。",
        RefProbeFailure.Shape => "远端站点已返回内容，但本壳未能解析（属本壳自身的问题，与本机网络无关）。",
        _ => ""
    };

    /// <summary>
    /// <see cref="RefProbeFailure"/>，即悬停里那句「下一步」（纯函数；文案的唯一实现处）。
    ///
    /// 与 <see cref="RefProbeFailureHint"/> 是同一个 switch 的两半：
    ///   前者答"为什么"，本方法答"怎么办"（用户的硬要求：可操作性要保留）。
    ///   · 两半共用同一个类别参数、同一套类别，即档位对应关系，不得单独增删一档
    ///     （类别枚举 <see cref="RefProbeFailure"/> 是唯一判据，本方法不新增任何类别）。
    ///
    /// 注意：拿不准（<see cref="RefProbeFailure.None"/>），即返回空串（与 Hint 同口径）：
    ///   不知道是哪一种就不给"下一步"，绝不编一个方向让用户白跑一趟。
    /// 注意：措辞纪律与 Hint 逐字相同：一句一事、不串"原因"、不出现 HTTP 代号 / 站点专名 / 命令行。
    /// </summary>
    public static string RefProbeFailureNextStep(RefProbeFailure failure) => failure switch
    {
        RefProbeFailure.RateLimited => "请稍后重试；若仍失败，可先在浏览器中登录该站点。",
        RefProbeFailure.Unauthorized => "请在浏览器中登录该站点后重试。",
        RefProbeFailure.Network => "请检查本机网络连接后重试。",
        RefProbeFailure.Server => "请稍后重试。",
        RefProbeFailure.Shape => "请将日志反馈给作者。",
        _ => ""
    };

    /// <summary>
    /// 卡片上「有新版」那一行右侧的括注：短号 + 日期 + 作者。
    /// 摆出作者是为了证明"读的是参与者们的提交、不按作者过滤"（用户问过这一点）；
    /// 而本壳查的确实是该 ref 上的全部提交，任何人推的提交都会算数。
    /// </summary>
    public static string NewCommitNote(string? shortSha, string? date, string? author)
    {
        string sha = (shortSha ?? "").Trim();
        string d = (date ?? "").Trim();
        string a = (author ?? "").Trim();
        var parts = new System.Collections.Generic.List<string>();
        if (sha.Length > 0) parts.Add("提交 " + sha);
        if (d.Length > 0) parts.Add(d);
        if (a.Length > 0) parts.Add("作者 " + a);
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// 某个提交在托管站上的网页地址（可点开给人看；认不出站点/提交号，即空串）。
    /// 只拼 <see cref="GitHosts"/> 白名单内的站点，且必须再经
    /// <c>PluginMarket.IsAllowedLinkUrl</c> 闸门（那两家的 host 都在链接白名单里）才允许打开。
    /// 这里刻意不复刻闸门判据（判据只有一处），只用闭合白名单把 url 拼出来。
    /// </summary>
    public static string CommitUrl(string? spec, string? sha)
    {
        string s = (sha ?? "").Trim();
        if (!LooksLikeSha(s)) return "";
        string repoUrl = RepoUrl(spec);                     // 已受 ParseGitRepo 的白名单约束
        return repoUrl.Length > 0 ? $"{repoUrl}/commit/{s}" : "";
    }

}
