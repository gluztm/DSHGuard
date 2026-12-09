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
    // ══════════════════════════════════════════════════════════════════
    //  来源声明 -> 网页仓库地址（纯函数，便于自检）
    // ══════════════════════════════════════════════════════════════════
    //  为什么解析放在这里而不是 PluginSource：PluginSource.ParseGitRepo 只认 github.com，
    //  而现场两个 git 源插件里有一个在 gitee（git+https://gitee.com/iJetLi/…），
    //  只认 github 就解析不出仓库 -> 界面回落到镜像站包页面 -> 那个包在镜像站上不存在，
    //  点开必然 404（现场：dsh-codearts-auth 显示「未查询到」）。这里按任意托管站解析。

    /// <summary>
    /// 从清单里声明的依赖来源解析出网页仓库地址（去 <c>#ref</c>、去结尾 <c>.git</c>）。
    /// npm 的几种 git 写法都认：<c>git+https://host/o/r.git</c>、<c>https://host/o/r</c>、
    /// <c>git://host/o/r</c>、<c>ssh://git@host/o/r.git</c>、<c>git@host:o/r.git</c>、
    /// <c>github:o/r#ref</c>（gitee / gitlab / bitbucket 同理）。
    /// 认不出来（npm 版本范围、本地路径、其它协议）返回空串，绝不猜（纯函数）。
    /// </summary>
    public static string RepoUrlFromSpec(string? spec)
    {
        var (host, path) = ParseRepoSpec(spec);
        return host.Length > 0 && path.Length > 0 ? $"https://{host}/{path}" : "";
    }

    /// <summary>
    /// 这个来源声明是不是"能在 npm 上查到的普通包"——只有它是，镜像站包页面才是有效链接。
    /// git 源（git+/github:/git@/ssh://git://）、本地路径与认不出的来源一律 false。
    /// </summary>
    public static bool AllowsNpmPage(string? spec)
    {
        string s = (spec ?? "").Trim();
        if (s.Length == 0) return true;          // 声明读不到：按 npm 包处理（旧行为，不误伤老机器）
        if (IsGitSpec(s)) return false;
        // 版本范围绝不会以 http(s):// 开头 -> 这是仓库/压缩包直链，镜像站上没有对应包页
        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
        if (Regex.IsMatch(s, @"^(file|link|portal|workspace|npm):", RegexOptions.IgnoreCase)) return false;
        // 其余（^1.2.3 / ~1.2.3 / 1.2.3 / latest / * 这类版本范围）都是能在 npm 上查到的普通包
        return true;
    }

    /// <summary>来源声明是不是 git 源（与 <see cref="PluginSource.Classify"/> 同一套形状判断）。</summary>
    public static bool IsGitSpec(string? spec)
    {
        string s = (spec ?? "").Trim();
        if (s.Length == 0) return false;
        return s.StartsWith("github:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("gitlab:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("bitbucket:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("gitee:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("git+", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("git://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(s, @"^[^@/]+@[A-Za-z0-9._-]+:", RegexOptions.IgnoreCase)   // git@host:o/r.git
            || (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
               && (s.EndsWith(".git", StringComparison.OrdinalIgnoreCase) || s.Contains(".git#", StringComparison.OrdinalIgnoreCase));
    }

    // ══════════════════════════════════════════════════════════════════
    //  来源分类：本地链接也是一类（现场：dsh-imagegen 标题不可点）
    // ══════════════════════════════════════════════════════════════════
    //
    // 【现场 bug】卡片 dsh-imagegen 的标题不可点、没有"有链接"的小箭头，用户描述为
    // "无法识别，不能进入超链接"。取证结论：不是识别不到包 ——
    //   · 清单声明 `link:./plugins/dsh-imagegen`（profile\package.json）；
    //   · node_modules\dsh-imagegen 是指向 profile\plugins\dsh-imagegen 的 Junction；
    //   · loader id 缓存里有它 -> 引擎认得它。
    // 真正的原因是没有网址可点：本地链接走不到任何仓库/镜像站，LinkUrl 如实给空串
    // （那是刻意的，不能退回死链）。但"没网址"不等于"没东西可打开" ——
    // 这类插件有本地目录可打开，界面却连"它为什么没有网址"都没告诉用户。
    //
    // 这里把"本地链接/本地路径"升为明确的一类，与 Registry / Git 平级，
    // 供界面区分「没有网址」与「是本地插件」（不清不楚地都显示成"未声明"就是这次的根因）。
    //
    // 为什么不用 PluginSource.Kind：那是 PluginSource.cs 里的枚举（管"该怎么更新它"），
    // 且把 `file:` 归到了 git 源 —— 本地插件既不该按 git 源更新、也不该按 npm 包更新。
    // 这里自带一个小枚举，不动那个共用类型（改动面越小越安全）。

    /// <summary>一条依赖来源的大类（界面据此刻画"标题该不该可点、点了做什么"）。</summary>
    public enum PluginSourceKind
    {
        Unknown,    // 认不出来（声明读不到等），不要动
        Local,      // 本地链接 / 本地路径：link: / file: / 相对或绝对路径
        Tarball,    // http(s) 归档直链（.tgz / .tar.gz）：能装，但既不是仓库也不是 npm 包
        Git,        // git 源：github:o/r、git+https://…、ssh://… 等
        Registry    // 普通 npm 包（可带 ^ / ~ / 精确版本）
    }

    /// <summary>
    /// 判来源大类（纯函数，便于自检）。判据顺序有意义：先本地、再 git、最后才是 npm 包。
    ///   · `link:./plugins/x`、`file:../x`、`./x`、`../x`、`.\x`、`..\x`、`C:\path`、`/abs/path`
    ///     -> <see cref="PluginSourceKind.Local"/>；
    ///   · 其余非 git 的一律 <see cref="PluginSourceKind.Registry"/>（版本范围 / latest / *）。
    /// 会不会把 npm 包误判成本地：不会 —— npm 包名不许以 `.` 或 `/` 开头、也不许含 `:`，
    /// 而 `link:` / `file:` 前缀、`./` `../`（含反斜杠写法）与盘符/UNC 形态都只可能是路径。
    /// 本地先判还有一层理由：共用类型 <see cref="PluginSource.Classify"/> 把 `file:` 归进了"git 源"
    /// （那边只关心"该怎么更新"），而本地插件既不该按 git 源更新、也不该按 npm 包更新 ——
    /// 所以这里不能直接照抄那套顺序，否则 `file:` 会被吞进 git 档。
    /// </summary>
    public static PluginSourceKind ClassifySource(string? spec)
    {
        string s = (spec ?? "").Trim().Trim('"', '\'');
        if (s.Length == 0) return PluginSourceKind.Unknown;
        if (IsLocalSourceSpec(s)) return PluginSourceKind.Local;
        // 归档直链单列一档：它既不是仓库（打不开 commit 页、没有 owner/repo 可跳）、也不是 npm 包
        //   （按名查新必然落空）。旧版落 Registry ⇒ 界面把一条 URL 当成 npm 包刻画（标题可点、
        //   按包名找更新），这是「显示语义」上的错，与安装闸那头（PluginSource.Kind）是两处判据。
        if (PluginSource.IsArchiveSource(s)) return PluginSourceKind.Tarball;
        return IsGitSpec(s) ? PluginSourceKind.Git : PluginSourceKind.Registry;
    }

    /// <summary>
    /// 这条声明是不是"指向本机某个目录"（`link:` / `file:` / 相对或绝对路径）。
    /// 注意与 <see cref="IsGitSpec"/> 判据独立：git 那些前缀（`git+` / `git://` / `ssh://` /
    /// `github:` / `git@host:` …）落到这里都是 false，两类互不重叠。
    /// </summary>
    public static bool IsLocalSourceSpec(string? spec)
    {
        string s = (spec ?? "").Trim();
        if (s.Length == 0) return false;
        // ① 显式协议前缀：npm/pnpm/yarn 都认 link: 与 file:（file:// / file:/// 也一并认）
        if (Regex.IsMatch(s, @"^(link|file):", RegexOptions.IgnoreCase)) return true;
        // ② 相对路径：以 ./ ../ .\ ..\ 开头（`plugins/x` 这种裸相对路径 npm 不认，不当成本地插件）
        if (Regex.IsMatch(s, @"^\.\.?[\\/]")) return true;
        // ③ 绝对路径：`C:\x`、`C:/x`、`\\server\share\x`、`/abs/x`
        try { if (Path.IsPathRooted(s)) return true; } catch { }
        return false;
    }

    /// <summary>
    /// 从声明里取出"给人看的那截路径"：去掉 `link:` / `file:` 前缀，并把 `file://` / `file:///`
    /// 还原成 Windows 形态（`file:///C:/x` -> `C:/x`；`file://server/share` -> `\\server\share`）。
    /// 取不出（不是本地类）返回空串。纯函数。
    /// </summary>
    public static string LocalSpecPath(string? spec)
    {
        string s = (spec ?? "").Trim();
        if (!IsLocalSourceSpec(s)) return "";
        s = Regex.Replace(s, @"^(link|file):", "", RegexOptions.IgnoreCase);
        if (s.StartsWith("///", StringComparison.Ordinal)) s = s.Substring(3);      // file:///C:/x -> C:/x
        else if (s.StartsWith("//", StringComparison.Ordinal))                      // file://…
        {
            string rest = s.Substring(2);
            // 盘符形态（file://C:/x）去掉那两条斜杠；其余按 UNC 还原（file://server/share -> \\server\share）
            s = Regex.IsMatch(rest, @"^[A-Za-z]:[\\/]") ? rest : @"\\" + rest;
        }
        return s.Trim();
    }

    /// <summary>
    /// 「本地插件目录」的解析结果。三个字段把"能不能打开 / 打开哪儿 / 为什么不能"一次说清，
    /// 免得上层各自拼字符串（也就不会有人漏掉越界这一档而写出一句误导的话）。
    /// </summary>
    public readonly record struct LocalDirResult(string Dir, bool Rejected, string Reason)
    {
        /// <summary>越界拒绝（路径不落在允许的根之下）—— 界面/日志据此给中性提示。</summary>
        public bool Ok => Dir.Length > 0;
    }

    /// <summary>
    /// 解析本地链接插件实际该打开的目录，并做两道安全校验；任何一道不过都返回空目录
    /// （界面据此保持不可点，绝不"退而求其次"打开一个没校验过的路径）。
    ///
    /// 取值顺序（前者拿不到才看后者）：
    ///   ① 声明里的路径，按 profile 目录解析（`link:./plugins/x` 相对的是 profile 根）；
    ///   ② 包的实际目录 <c>&lt;profile&gt;\node_modules\&lt;包名&gt;</c>
    ///      —— 现场那个 Junction 就指向真实目录，这条能兜住"声明是相对的、包却被挪走"的情形。
    ///
    /// 安全边界（两条都必须过）：
    ///   · 候选目录必须真的存在（Directory.Exists）—— 不存在就不打开，也不猜；
    ///   · 归一化（GetFullPath）后必须落在允许根之下：profile 目录，或 &lt;profile&gt;\node_modules。
    ///     按前缀比对并带上分隔符，因此 `…\web-evil` 不会被误当成 `…\web` 的子目录；
    ///     前缀比对同时消掉了 `..` 穿越与"rooted 参数吃掉前缀"的陷阱 ——
    ///     `Path.Combine(profile, "D:\\other")` 会把 profile 整个丢掉，只靠 Combine 拼接挡不住穿越，
    ///     所以一律以归一化后的绝对路径作判据，而不是以拼接过程作判据。
    /// 两条都被拒时 <see cref="LocalDirResult.Rejected"/> 为 true（与"目录不在"区分开，提示口径不同）。
    /// </summary>
    public static LocalDirResult ResolveLocalPluginDir(string? spec, string? packageName, string? profileDir)
    {
        try
        {
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            if (root.Length == 0) return new LocalDirResult("", false, "profile 目录未知，无法定位本地插件目录");

            string profileFull;
            try { profileFull = Path.GetFullPath(root); }
            catch { return new LocalDirResult("", false, "profile 目录无法归一化，拒绝打开"); }

            string nodeModulesFull;
            try { nodeModulesFull = Path.GetFullPath(Path.Combine(profileFull, "node_modules")); }
            catch { return new LocalDirResult("", false, "node_modules 路径无法归一化，拒绝打开"); }

            bool anyRejected = false;
            string firstReason = "";

            // ① 声明里的路径，按 profile 目录解析
            string rel = LocalSpecPath(spec);
            if (rel.Length > 0)
            {
                string cand = TryUnderRoots(rel, profileFull, nodeModulesFull, ref anyRejected, ref firstReason);
                if (cand.Length > 0) return new LocalDirResult(cand, false, "");
            }

            // ② 退回"包实际所在的目录"：<profile>\node_modules\<包名>
            string n = (packageName ?? "").Trim();
            if (n.Length > 0 && IsValidPackageName(n))
            {
                string pkgRel = Path.Combine("node_modules", n.Replace('/', Path.DirectorySeparatorChar));
                string cand = TryUnderRoots(pkgRel, profileFull, nodeModulesFull, ref anyRejected, ref firstReason);
                if (cand.Length > 0) return new LocalDirResult(cand, false, "");
            }

            return anyRejected
                ? new LocalDirResult("", true, firstReason.Length > 0
                    ? firstReason : "本地插件目录越出插件目录范围，已拒绝打开")
                : new LocalDirResult("", false, "本机没有该插件的目录（未安装或已被移动）");
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.ResolveLocalPluginDir", ex);
            return new LocalDirResult("", false, "解析本地插件目录时出错，未打开任何目录");
        }
    }

    /// <summary>
    /// 把一段（常见的相对）路径按 <paramref name="root"/> 解析成一个已校验的绝对目录：
    /// 归一化 -> 必须落在允许根之下且目录存在 -> 返回它；否则返回空串。
    /// 越界时置 <paramref name="rejected"/> 并记下首条理由（供上层区分"目录不在"与"越界拒绝"）。
    /// </summary>
    private static string TryUnderRoots(string relative, string root, string nodeModulesRoot,
                                        ref bool rejected, ref string firstReason)
    {
        string full;
        try
        {
            // root 已归一化（绝对、无尾分隔符）-> Combine 在此只做拼接；
            // 万一 relative 是 rooted（`D:\other`），Combine 会丢掉 root —— 那正是下面的前缀校验要挡的。
            full = Path.GetFullPath(Path.Combine(root, relative));
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.TryUnderRoots(GetFullPath)", ex);
            rejected = true;
            if (firstReason.Length == 0) firstReason = "本地插件目录无法归一化，拒绝打开";
            return "";
        }

        // 归一化之后再比前缀（拿 absolute 当判据，不拿拼接过程当判据）：
        // 剥掉一层引号是为了 `link:"…"` 这类写法不留下一对引号把自己判成越界。
        string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                             .Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        bool underProfile = trimmed.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        bool underNodeModules = trimmed.StartsWith(nodeModulesRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                             || trimmed.Equals(nodeModulesRoot, StringComparison.OrdinalIgnoreCase);

        if (!underProfile && !underNodeModules)
        {
            rejected = true;
            if (firstReason.Length == 0)
                firstReason = "该目录不在允许打开的插件目录范围之内，已拒绝打开";
            return "";
        }

        return Directory.Exists(full) ? full : "";
    }

    /// <summary>
    /// 把一份来源声明拆成（站点, 仓库路径）：路径已去掉结尾 <c>.git</c> 与 <c>#ref</c>。
    /// 认不出来返回 ("","")。纯函数，便于自检。
    /// </summary>
    public static (string Host, string Path) ParseRepoSpec(string? spec)
    {
        try
        {
            string s = PluginSource.RepoWithoutRef((spec ?? "").Trim());   // 先去掉 #ref
            if (s.Length == 0) return ("", "");

            // 非 git 协议（本地路径 / 工作区 / npm 别名）：不给任何网页链接
            if (Regex.IsMatch(s, @"^(file|link|portal|workspace|npm):", RegexOptions.IgnoreCase)) return ("", "");

            if (s.StartsWith("git+", StringComparison.OrdinalIgnoreCase)) s = s.Substring(4);

            // 短写：github:o/r（gitee / gitlab / bitbucket 同理）
            var shortForm = Regex.Match(s, @"^(github|gitlab|bitbucket|gitee):(.+)$", RegexOptions.IgnoreCase);
            if (shortForm.Success)
                return NormalizeHostPath(HostAlias(shortForm.Groups[1].Value), shortForm.Groups[2].Value);

            // ssh://git@host[:port]/o/r.git
            var ssh = Regex.Match(s, @"^ssh://(?:[^@/]+@)?([^/:]+)(?::\d+)?/(.+)$", RegexOptions.IgnoreCase);
            if (ssh.Success) return NormalizeHostPath(ssh.Groups[1].Value, ssh.Groups[2].Value);

            // git@host:o/r.git（scp 写法）。两条约束缺一不可：
            //   · `(?!//)`：否则 `https://github.com/o/r.git` 会被这里的 host 正则抢成 host="https"；
            //   · host 必须带点（真实域名）：否则 Windows 盘符路径 `D:/foo/bar` 会被当成 host="D"，
            //     拼出一个 https://d/foo/bar 这样的假链接。
            var scp = Regex.Match(s, @"^(?:[^@/]+@)?([A-Za-z0-9._-]*\.[A-Za-z0-9._-]+):(?!//)(.+)$");
            if (scp.Success) return NormalizeHostPath(scp.Groups[1].Value, scp.Groups[2].Value);

            // http(s):// / git://host[:port]/o/r(.git)
            var url = Regex.Match(s, @"^(?:https?|git)://(?:[^@/]+@)?([^/:]+)(?::\d+)?/(.+)$", RegexOptions.IgnoreCase);
            if (url.Success) return NormalizeHostPath(url.Groups[1].Value, url.Groups[2].Value);

            return ("", "");
        }
        catch { return ("", ""); }
    }

    /// <summary>短写前缀 -> 真实站点；认不出来的原样返回（交给后面统一小写）。</summary>
    private static string HostAlias(string shortName) => (shortName ?? "").Trim().ToLowerInvariant() switch
    {
        "github" => "github.com",
        "gitlab" => "gitlab.com",
        "bitbucket" => "bitbucket.org",
        "gitee" => "gitee.com",
        _ => (shortName ?? "").Trim().ToLowerInvariant()
    };

    /// <summary>站点名小写；路径去首尾斜杠、去结尾 .git；不足 owner/repo 两段就不认。</summary>
    private static (string Host, string Path) NormalizeHostPath(string host, string path)
    {
        host = (host ?? "").Trim().ToLowerInvariant();
        path = (path ?? "").Trim().Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path.Substring(0, path.Length - 4);
        path = path.TrimEnd('/');
        if (host.Length == 0 || path.Length == 0) return ("", "");
        return path.Contains('/') ? (host, path) : ("", "");
    }

    /// <summary>
    /// 仓库归属（站点路径的第一段：owner / 组织名）。仅供"包内没写 author"时的兜底显示，
    /// 它不是作者本人，界面必须标明「来自仓库地址」。认不出来返回空串。
    /// </summary>
    public static string RepoOwnerFromSpec(string? spec)
    {
        var (host, path) = ParseRepoSpec(spec);
        if (host.Length == 0) return "";
        int i = path.IndexOf('/');
        return i > 0 ? path.Substring(0, i) : "";
    }

    /// <summary>扫描 profile 依赖，附带版本 / 作者 / 兼容性 / 启用状态。</summary>
    public static List<Plugin> Scan(string currentDshVersion, GuardTarget target)
    {
        var list = new List<Plugin>();
        try
        {
            string root = GuardPaths.ProfileDirFor(target);
            if (!File.Exists(Path.Combine(root, "package.json"))) return list;
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "package.json")));
            if (!doc.RootElement.TryGetProperty("dependencies", out var deps)) return list;

            var disabled = ReadDisabledIds(root);

            foreach (var d in deps.EnumerateObject())
            {
                string name = d.Name;
                // 声明值一律安全读取：GetString() 对非字符串（数字 / 对象）会抛，
                // 而这里在 foreach 体内、抛出去会让整轮扫描中断（原实现靠 DepSpec 容错）。
                string declaredSpec = d.Value.ValueKind == JsonValueKind.String ? (d.Value.GetString() ?? "") : "";
                var p = new Plugin { Name = name, CheckedAgainst = currentDshVersion, ProfileDir = target == GuardTarget.Desktop ? root : null };
                string modDir = Path.Combine(root, "node_modules", name.Replace('/', Path.DirectorySeparatorChar));
                p.Dir = modDir;
                string authorField = "";

                string mp = Path.Combine(modDir, "package.json");
                if (File.Exists(mp))
                {
                    try
                    {
                        using var mdoc = JsonDocument.Parse(File.ReadAllText(mp));
                        var m = mdoc.RootElement;
                        if (m.TryGetProperty("version", out var v)) p.Version = v.GetString() ?? "?";
                        if (m.TryGetProperty("description", out var de)) p.Description = de.GetString() ?? "";
                        authorField = ExtractAuthor(m);
                        (p.Requirement, p.RequirementSource) = ExtractRequirement(m);
                        p.Compatibility = EvaluateBand(p.Requirement, currentDshVersion);
                        p.RepositoryUrl = ExtractRepoUrl(m);
                        p.Homepage = GetStringProp(m, "homepage");
                    }
                    catch { }
                }
                else p.Version = "(未安装)";

                // 作者兜底：现场两个 git 源包的 package.json 里连 author / repository 都没有
                // （只有 name / version / description），于是界面只能显示「—」——
                // 而清单里的声明本身就是仓库地址，owner 是现成的、有信息量的线索。
                // 只在"包内没写 author"时兜底，且必须标明这是仓库归属（AuthorFromRepo=true，
                // 悬停另写说明），不能让它冒充作者本人。
                //   · git 源：先看清单声明里的仓库（它磁盘上多半没有 repository 字段），
                //     再看包内 repository；
                //   · npm 包：只认包内 repository（npm 版本范围不是仓库地址，不能拿去解析）。
                // 两条路都拿不到 owner 时给占位「—」，绝不编一个名字出来 —— 这是既有行为，未改。
                bool gitDeclared = IsGitSpec(declaredSpec);
                var (author, fromRepo) = ResolveAuthor(
                    authorField,
                    gitDeclared ? declaredSpec : "",
                    p.RepositoryUrl);
                p.Author = author.Length > 0 ? author : Plugin.AuthorUnknown;
                p.AuthorFromRepo = fromRepo;

                p.Disabled = IsDisabledNow(p, disabled, root);
                list.Add(p);
            }
        }
        catch (Exception ex) { Logger.LogError("PluginManager.Scan", ex); }
        return list.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// 拿到 loader id 之后重算「已禁用」标记：部分插件以 loader id 禁用
    /// （例如 dsh-zh 对应 deepseek-harness-zh_pro），Scan 阶段尚不知晓 id，必须补算一次。
    /// </summary>

    /// <summary>
    /// 包内 <c>author</c> 字段（字符串或对象的 <c>name</c>）。不做任何兜底：
    /// 取不到就返回空串，由 <see cref="ResolveAuthor"/> 决定怎么兜底、以及要不要标明来源。
    /// </summary>
    private static string ExtractAuthor(JsonElement m)
    {
        try
        {
            if (m.TryGetProperty("author", out var a))
            {
                if (a.ValueKind == JsonValueKind.String)
                {
                    var s = a.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) return s!.Trim();
                }
                else if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("name", out var n))
                {
                    var s = n.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) return s!.Trim();
                }
            }
        }
        catch { }
        return "";
    }

    /// <summary>
    /// 最终的作者显示值与"它是不是仓库归属"的判定（纯函数，便于自检）：
    ///   ① 包内写了 author -> 原样用，<c>FromRepo=false</c>（这是真的作者信息）；
    ///   ② 没写 author、但能认出仓库归属 -> 用站点路径的第一段做兜底，
    ///      此时 <c>FromRepo=true</c>，界面必须标明「来自仓库地址」，不得冒充作者本人；
    ///   ③ 两者都没有 -> 返回空串（界面显示占位），绝不编一个名字出来。
    ///
    /// 兜底顺序：清单声明里的仓库（git 源包磁盘上多半没有 repository 字段）-> 包内 repository。
    /// </summary>
    public static (string Author, bool FromRepo) ResolveAuthor(string? authorField, string? declaredSpec, string? repoUrl)
    {
        string author = (authorField ?? "").Trim();
        if (author.Length > 0) return (author, false);

        string owner = RepoOwnerFromSpec(declaredSpec);
        if (owner.Length == 0) owner = RepoOwnerFromSpec(repoUrl);
        return owner.Length > 0 ? (owner, true) : ("", false);
    }

    /// <summary>仓库地址：由 repository.url（字符串或对象）规整为可打开的 https。</summary>
    private static string ExtractRepoUrl(JsonElement m)
    {
        try
        {
            if (m.TryGetProperty("repository", out var r))
            {
                string? url = r.ValueKind == JsonValueKind.String ? r.GetString()
                    : r.TryGetProperty("url", out var u) ? u.GetString() : null;
                string norm = NormalizeRepoUrl(url);
                if (norm.Length > 0) return norm;
            }
        }
        catch { }
        return "";
    }

    /// <summary>
    /// 将 package.json 中的仓库地址规整为可打开的 https：
    /// git+https://github.com/x/y.git -> https://github.com/x/y；
    /// ssh://git@github.com/x/y.git、git@github.com:x/y.git、git://… 同样处理。
    /// 非 http 家族的地址无法识别，返回空串。
    /// </summary>
    public static string NormalizeRepoUrl(string? url)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url)) return "";
            string u = url!.Trim();
            if (u.StartsWith("git+", StringComparison.OrdinalIgnoreCase)) u = u.Substring(4);
            if (u.StartsWith("ssh://git@", StringComparison.OrdinalIgnoreCase)) u = "https://" + u.Substring("ssh://git@".Length);
            else if (u.StartsWith("git@", StringComparison.OrdinalIgnoreCase)) u = "https://" + u.Substring(4).Replace(":", "/");
            else if (u.StartsWith("git://", StringComparison.OrdinalIgnoreCase)) u = "https://" + u.Substring(6);
            if (u.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) u = u.Substring(0, u.Length - 4);
            if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return "";
            return u;
        }
        catch { return ""; }
    }

    private static string GetStringProp(JsonElement m, string prop)
    {
        try
        {
            if (m.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
                return (v.GetString() ?? "").Trim();
        }
        catch { }
        return "";
    }

    /// <summary>
    /// 兼容性要求：转调 <see cref="VersionInfo.ExtractDshRequirement"/> —— 判据只留那一份，
    /// 本地列表与插件市场因此对同一份 package.json 必然得出同一个 (requirement, source)。
    ///
    /// 字段优先级（① dsh.compatibility.dsh -> ② dsh.engines.dsh -> ③ peerDependencies 取最高候选）
    /// 与"③ 的初值必须可比、不能用空串"的根因说明，全部见该方法的注释 —— 这里不再保留任何判据副本。
    ///
    /// 旧实现曾经在这里有过缺陷：peer 分支初值写成 <c>bestVer = ""</c>，空串过不了 TrySplit ->
    /// <c>Compare(任意版本, "")</c> 恒返回 0 -> <c>0 &gt; 0</c> 恒为假 -> best 永远赋不上值 ->
    /// 整个 peerDependencies 分支静默失效（本地全显示「未声明」），而市场那支初值恰是 "0.0.0" 所以正常。
    /// </summary>
    private static (string req, string src) ExtractRequirement(JsonElement m)
        => VersionInfo.ExtractDshRequirement(m);

    /// <summary>
    /// 最近一次读取 id 时发现的"清单已登记、机器上未安装"的包名（无则空串），
    /// 以及该次是否使用了缓存作为兜底数据源（<see cref="LastCacheUsedCount"/>）。
    /// 用途：用户点击「禁用」却无法取得 id 时，弹窗必须指明是哪个包导致 ——
    /// 仅输出"无法读取内部标识"不构成有效信息（现场即卡在此处）。
    /// </summary>
    public static string LastUnresolvedBundle { get; private set; } = "";

    /// <summary>上一次兜底实际提供的映射条数（0 = 连缓存都不存在，不能向用户声称"已使用兜底数据"）。</summary>
    public static int LastCacheUsedCount { get; private set; }

    /// <summary>记下"清单里有、磁盘上没有"的包名（空串 = 清掉，例如 dump 又能读全了）。</summary>
    public static void NoteUnresolvedBundle(string? packageName, int cacheUsed = 0)
    {
        LastUnresolvedBundle = (packageName ?? "").Trim();
        LastCacheUsedCount = LastUnresolvedBundle.Length == 0 ? 0 : Math.Max(0, cacheUsed);
    }

    /// <summary>
    /// 取 id 成功时的唯一清空入口：包名置空、缓存计数归零（两项必须一起清）。
    ///
    /// 为什么单独给一个方法：这两个字段是"上一次读 id 的失败现场"，只对那一次有效。
    /// 一旦这次读全了（dump 跑通、或缓存里确实有），上次那条提示就必须作废 ——
    /// 否则界面会拿"上一次失败时记住的包名"说话（现场：dump 退出码 0 已经读全了，
    /// 点禁用还在弹上次那条缺包提示）。成功后不清、或只清一半，都会让弹窗撒谎。
    /// </summary>
    public static void ClearUnresolvedBundle()
    {
        LastUnresolvedBundle = "";
        LastCacheUsedCount = 0;
    }

    /// <summary>
    /// 拿不到 loader id 时的弹窗文案（纯函数，便于自检）。
    /// 已知是"清单已登记、机器上未安装"造成的，则写出具体包名并给出两条处理路径
    /// （重装它 / 卸载它）；否则退回原来的"点刷新再试"。全程不露命令行。
    /// </summary>
    public static string MissingIdMessage(string pluginName)
    {
        string name = (pluginName ?? "").Trim();
        string miss = LastUnresolvedBundle;
        if (miss.Length == 0)
            return $"无法读取「{name}」的内部标识，暂时无法禁用该插件。\n请先在插件页点「刷新」重新读取，再试一次。";

        string backed = LastCacheUsedCount > 0
            ? $"已沿用上次缓存的 {LastCacheUsedCount} 条映射记录。"
            : "上次缓存的映射记录中也没有该插件。";
        return $"无法读取「{name}」的内部标识，暂时无法禁用该插件。\n" +
               $"插件清单中登记了 {miss}，但本机未安装；{backed}\n" +
               $"可在「寻找插件」中重新安装 {miss}，或在「本地插件」中卸载它；\n" +
               $"处理后回到插件页点「刷新」，即可正常禁用插件。";
    }

    /// <summary>
    /// 把"包名 -> loader id"贴到每个插件对象上（纯函数，便于自检）：返回新贴上的条数。
    ///
    /// 为什么必须是一个可复用的入口：`Plugin.Scan` 每次都 new 一批新对象（`LoaderId` 为 null），
    /// 而 id 表是异步单独读回来的。只要"重扫"与"贴 id"不是绑在一起做，就会漏贴 ——
    /// 现场表现：dump 退出码为 0、缓存中也确实存在该包，点击「禁用」仍提示"无法读取内部标识"。
    /// 所以凡是 `_plugins` 被整体换掉的地方，换完都要过一遍这里。
    ///
    /// 只贴不清：id 表可能是"缓存兜底"这种部分表（dump 失败时的降级），
    /// 用它去清空已有 id 会把本来能禁用的插件变成无法禁用。表里没有的名字一律保持原样。
    /// </summary>
    public static int ApplyLoaderIds(IEnumerable<Plugin>? plugins, IDictionary<string, string>? ids)
    {
        try
        {
            if (plugins == null || ids == null || ids.Count == 0) return 0;
            int n = 0;
            foreach (var p in plugins)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Name)) continue;
                if (!ids.TryGetValue(p.Name, out var id) || string.IsNullOrWhiteSpace(id)) continue;
                if (string.Equals(p.LoaderId, id, StringComparison.Ordinal)) continue;   // 已经是这个 id，不重复计数
                p.LoaderId = id.Trim();
                n++;
            }
            return n;
        }
        catch (Exception ex) { Logger.LogError("PluginManager.ApplyLoaderIds", ex); return 0; }
    }

    /// <summary>
    /// 拿这个插件的 loader id（DSH 补丁层按它匹配，用包名写入不产生任何效果 —— 现场已验证）。
    /// 优先用 dsh --dump-config 给出的真实 id；拿不到就按现场验证过的规律推导：
    ///   `@scope/name` -> `scope-name`（已验证存在此命名形态的实际案例）。
    /// 都拿不到返回空串：调用方必须拒绝写入，而不是退回包名。
    /// </summary>
    public static string LoaderIdFor(Plugin p)
    {
        try
        {
            if (p == null) return "";
            if (!string.IsNullOrWhiteSpace(p.LoaderId)) return p.LoaderId!.Trim();
            // 不再按 `@scope/name -> scope-name` 推导：现场证明那是错的
            //（`@liustack/modsearch` 的真实 id 是 `modsearch`）-> 拿不到就返回空，由调用方拒绝写入。
            return "";
        }
        catch { return ""; }
    }

    /// <summary>按 `@scope/name -> scope-name` 推导 loader id（纯函数，便于自检）。</summary>
    public static string DeriveLoaderId(string? packageName)
    {
        string n = (packageName ?? "").Trim();
        if (n.Length == 0) return "";
        if (n[0] != '@') return n;                  // 无作用域的包名本身就是 id 形态
        int slash = n.IndexOf('/');
        if (slash <= 0 || slash == n.Length - 1) return n;
        string scope = n.Substring(1, slash - 1);   // 去掉 @
        string name = n.Substring(slash + 1);
        return scope + "-" + name;
    }

}
