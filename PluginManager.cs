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

/// <summary>
/// 插件清单扫描、兼容性判定、启用/禁用。
/// 数据来源：profile\package.json（dependencies）、各插件 node_modules\&lt;pkg&gt;\package.json、
/// cordis.patch.yml（disabled 行）、`dsh --dump-config` 输出（包名 -> loader id）。
/// 卸载动作由 UI 层用 RunCommandAsync 执行（本类只提供命令行）。
/// </summary>
public static partial class PluginManager
{
    /// <summary>2.0.0：Web 引擎的 profile 目录（显式命名：不带目录参数的调用点一律只指 Web）。</summary>
    public static string WebProfileDir => GuardPaths.ProfileDirFor(GuardTarget.Web);

    internal static string? PatchFileOverrideForTest;

    /// <summary>
    /// 写回桌面版 package.json 用的序列化选项（审计 L）：默认编码器会把 <c>git+https</c> 的 <c>+</c> 与中文
    /// 转成 <c>\uXXXX</c>，含义不变但会给用户的清单制造大量无意义差异。文件落盘不涉及 HTML 上下文，放宽转义是安全的。
    /// </summary>
    private static readonly JsonSerializerOptions DesktopManifestJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string PatchFile => PatchFileOverrideForTest ?? Path.Combine(WebProfileDir, "cordis.patch.yml");
    /// <summary>
    /// pnpm 的"供应链策略"覆盖参数。两个开关必须一起给，只给一个都过不去：
    ///   · <c>--trust-lockfile</c>：把已有锁文件当作已信任、跳过整份锁文件的供应链复核
    ///     （对应报错 "Lockfile failed supply-chain policy check (N entries)"）；
    ///   · <c>--config.minimumReleaseAge=0</c>：把包龄门槛降为 0（对应报错
    ///     <c>ERR_PNPM_MINIMUM_RELEASE_AGE_VIOLATION</c>，
    ///     "4 lockfile entries failed verification: … was published at …, within the minimumReleaseAge cutoff"）。
    /// 现场实测：只给 --trust-lockfile 挡不住包龄判定 —— 锁文件复核通过后，卡住安装的正是这条包龄策略；
    /// 反过来只给 --config.minimumReleaseAge=0 也挡不住锁文件复核。所以两个都保留。
    /// 两者都只作用在本程序执行的这一条命令上（命令行临时覆盖），不修改任何策略文件
    /// （pnpm-workspace.yaml / .npmrc 一律不动）。
    ///
    /// 注意：pnpm 不支持按次覆盖 minimumReleaseAge（见 pnpm#11224 / #10358），真正生效的是调用处注入的
    /// 环境变量（<see cref="SupplyChainRelaxEnv"/>，由 MainWindow 的两个运行命令方法写进
    /// <c>ProcessStartInfo.Environment</c>）。本机 pnpm 12.3.4 只读实测：<c>--config.minimumReleaseAge=0</c>
    /// 这种 camelCase 写法不被识别（kebab 的 <c>--config.minimum-release-age=0</c> 才被认），
    /// 所以这两个参数留着无害、但不要再依赖它。
    /// </summary>
    public const string PolicyOverride = "--trust-lockfile --config.minimumReleaseAge=0";

    /// <summary><see cref="PolicyOverride"/> 里的每个开关，供 <see cref="WithoutPolicyOverride"/> 逐个清除。</summary>
    private static readonly string[] PolicyFlags =
        PolicyOverride.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// 去掉策略覆盖参数的命令（供"参数不被识别时重试一次"使用）：
    /// 两个开关都要清掉 —— 不管先后顺序、不管中间多余的空格；
    /// 12.3.4 上应当支持 --config.&lt;key&gt;，但万一不支持也不能让安装/卸载彻底失败。
    /// </summary>
    public static string WithoutPolicyOverride(string args)
    {
        string s = args ?? "";
        foreach (var flag in PolicyFlags)
            s = Regex.Replace(s, @"\s*" + Regex.Escape(flag), "");   // 连同参数前面的空白一起清掉
        return Regex.Replace(s, @"\s{2,}", " ").Trim();              // 残留空档压平，去掉首尾空白
    }

    /// <summary>
    /// 真正生效的「放开 pnpm 包龄限制」手段：给这一次子进程注入的环境变量（纯函数，便于自检）。
    /// 两套前缀 × 三个键，顺序固定。
    ///
    /// 为什么是环境变量：pnpm 12.3.4 内置了一条 1440 分钟（24 小时）的包龄默认门槛，
    /// 它不落在任何配置文件里 —— 所以 <c>pnpm config get minimumReleaseAge</c> 读出来是 undefined，
    /// 而装新发布的包照样被 <c>ERR_PNPM_MINIMUM_RELEASE_AGE_VIOLATION</c> 拦下。要按次放开，
    /// 只能换"配置来源"（命令行 / 环境变量 / 配置文件），命令行那条已被证明不认（见 <see cref="PolicyOverride"/>）。
    ///
    /// 本机只读实测（pnpm 12.3.4，profile 目录内 <c>pnpm config get minimumReleaseAge</c>）：
    ///   · 不带环境变量 -> <c>undefined</c>；
    ///   · <c>npm_config_minimum_release_age=0</c> -> 仍是 <c>undefined</c>（这个版本不读 npm_ 前缀）；
    ///   · <c>pnpm_config_minimum_release_age=0</c> -> 读到 <c>0</c>（生效）。
    /// 两套前缀都注入：本机生效的是 <c>pnpm_config_</c>，留 <c>npm_config_</c> 是为了兼容只认 npm 前缀的版本。
    /// 只进 <c>ProcessStartInfo.Environment</c>，不写盘、不改任何配置文件、不影响本进程全局环境。
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> SupplyChainRelaxEnv() => new[]
    {
        // 本机 pnpm 12.3.4 实测生效的一组（pnpm 前缀 + 键名小写下划线）
        new KeyValuePair<string, string>("pnpm_config_minimum_release_age", "0"),
        new KeyValuePair<string, string>("pnpm_config_minimum_release_age_strict", "false"),
        new KeyValuePair<string, string>("pnpm_config_trust_lockfile", "true"),
        // npm 命名法的同一组（本机不读，留着兼容）
        new KeyValuePair<string, string>("npm_config_minimum_release_age", "0"),
        new KeyValuePair<string, string>("npm_config_minimum_release_age_strict", "false"),
        new KeyValuePair<string, string>("npm_config_trust_lockfile", "true"),
    };

    /// <summary>
    /// 命令输出是不是"被 pnpm 供应链策略拦下"（纯函数，便于自检）。
    /// <para>
    /// 2026-10-16 审计 H5：<see cref="SupplyChainRelaxEnv"/> 原先对**每一条**插件改动命令无条件注入，
    /// 等于永久关掉 pnpm 的 24 小时新版冷却期 —— 而这正是防"刚发布的恶意版本"的那道闸。
    /// 现在改成：先按默认策略跑；只有输出里明确出现下列策略报错时，才对**这一条命令**放开并重试一次。
    /// </para>
    /// </summary>
    public static bool LooksLikeSupplyChainBlock(string? output)
    {
        string s = output ?? "";
        return s.Contains("ERR_PNPM_MINIMUM_RELEASE_AGE", StringComparison.OrdinalIgnoreCase)
            || s.Contains("minimumReleaseAge", StringComparison.OrdinalIgnoreCase)
            || s.Contains("minimum-release-age", StringComparison.OrdinalIgnoreCase)
            || s.Contains("supply-chain policy", StringComparison.OrdinalIgnoreCase)
            || s.Contains("ERR_PNPM_TRUST", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>把 <see cref="SupplyChainRelaxEnv"/> 压成一行「键=值」（顺序固定），供日志留痕与自检。</summary>
    public static string SupplyChainRelaxEnvLog()
        => string.Join("、", SupplyChainRelaxEnv().Select(kv => $"{kv.Key}={kv.Value}"));

    /// <summary>
    /// 2.4.3 防卡死网络超时与非交互环境变量：只注入给子进程私有环境（不覆盖用户已显式设置的非空键）。
    /// 解决 git 源「最新提交」在 codeload / git ls-remote 半开连接下死等十几分钟才超时的问题。
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> NetworkFastFailEnv() => new[]
    {
        new KeyValuePair<string, string>("GIT_TERMINAL_PROMPT", "0"),
        new KeyValuePair<string, string>("GCM_INTERACTIVE", "never"),
        new KeyValuePair<string, string>("GIT_HTTP_CONNECT_TIMEOUT", "12"),
        new KeyValuePair<string, string>("GIT_HTTP_LOW_SPEED_LIMIT", "1024"),
        new KeyValuePair<string, string>("GIT_HTTP_LOW_SPEED_TIME", "15"),
        new KeyValuePair<string, string>("pnpm_config_fetch_timeout", "20000"),
        new KeyValuePair<string, string>("npm_config_fetch_timeout", "20000"),
        new KeyValuePair<string, string>("pnpm_config_fetch_retries", "1"),
        new KeyValuePair<string, string>("npm_config_fetch_retries", "1"),
        new KeyValuePair<string, string>("pnpm_config_fetch_retry_mintimeout", "1500"),
        new KeyValuePair<string, string>("pnpm_config_fetch_retry_maxtimeout", "4000"),
        new KeyValuePair<string, string>("npm_config_fetch_retry_mintimeout", "1500"),
        new KeyValuePair<string, string>("npm_config_fetch_retry_maxtimeout", "4000"),
    };

    /// <summary>
    /// 判断收到的子进程输出片段是否代表实质新进展（用于停滞看门狗喂狗）。
    /// 若最新非空行是以 <c>Progress:</c> 开头且与上一次进度行完全相同（典型如 pnpm 卡在
    /// <c>Progress: resolved 0, reused 1, downloaded 0, added 0</c> 原地空刷），返回 false，不再延长停滞窗口。
    /// </summary>
    public static bool IsMeaningfulCommandProgress(string? textChunk, ref string lastProgressSignature)
    {
        if (string.IsNullOrWhiteSpace(textChunk)) return false;
        string cleaned = Regex.Replace(textChunk, @"\x1B\[[0-9;?]*[A-Za-z]", "");
        string latest = "";
        foreach (string raw in cleaned.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string t = raw.Trim();
            if (t.Length > 0) latest = t;
        }
        if (latest.Length == 0) return false;
        if (latest.StartsWith("Progress:", StringComparison.OrdinalIgnoreCase)
            && string.Equals(latest, lastProgressSignature, StringComparison.Ordinal))
            return false;

        lastProgressSignature = latest;
        return true;
    }

    /// <summary>
    /// 这条命令行是不是「改插件清单」的 dsh 插件命令（add / remove / update / install）。
    /// 用途：给那些改不动的调用点兜底（批量更新/批量卸载走的是同一对运行命令方法），
    /// 让它们也自动带上包龄放行；dump-config、引擎启动之类一律不匹配。
    /// 判定只看 dsh 的 plugin 子命令形状（纯函数，便于自检）。
    ///
    /// <c>update</c> 是 2026-09-18 加进来的，不可删除：git 源的更新命令从
    ///   <c>add &lt;仓库地址&gt;</c> 改成了 <c>update &lt;包名&gt;</c>（见 <see cref="BuildUpdateArgs"/> 的长文），
    ///   它同样会改锁文件与 node_modules -> 必须和 add/remove/install 一视同仁地拿到包龄放行，
    ///   否则 git 源更新会卡在 pnpm 的 minimumReleaseAge 上。
    /// </summary>
    public static bool LooksLikePluginMutation(string args)
    {
        string s = " " + Regex.Replace(args ?? "", @"\s+", " ").Trim() + " ";
        if (!s.Contains(" plugin ") || !s.Contains(" --profile ")) return false;   // 必须是 dsh 的 plugin 子命令
        return s.Contains(" add ") || s.Contains(" remove ") || s.Contains(" install ") || s.Contains(" update ");
    }

    /// <summary>
    /// 插件退回"放宽一次安全检查"这条更宽松的路子时，追加给用户看的一句（不含命令行写法）。
    ///
    /// 文案口径（用户要求：界面不出现代码片段/命令行/内部标识/路径与专业术语，措辞仍要官方正式）：
    ///   只说发生了什么 + 下一步怎么办 —— 「已放宽更新来源的安全检查」是用户能懂的功能动作，
    ///   而具体实现（pnpm 的 minimumReleaseAge 包龄门槛 + 六个 <c>pnpm_config_*</c>/<c>npm_config_*</c>
    ///   环境变量、<see cref="SupplyChainRelaxEnv"/>、<c>--trust-lockfile</c>）一律不进界面。
    /// 注意：这些实现细节没有丢，落在两个地方，改文案时不可将它们删除：
    ///   ① 就在本类 <see cref="SupplyChainRelaxEnv"/> 的实测记录里（键名/取值/验法齐全，本文件不在用户可见路径上）；
    ///   ② 命令失败时由 <c>MainWindow.xaml.cs</c> 的 <c>NoteSupplyChainRelaxOnFailure</c> 经
    ///      <see cref="Logger.NoteDiagnosis"/> 落盘（形如「已放开 pnpm 供应链策略（环境变量，仅本次命令 …）：键=值…」）。
    /// 共享语义：本常量被多个调用点共用（事件栏 / 各类提示框，横跨 MainWindow.Tools / Batch / Market）
    /// -> 改这一处即全变，调用点不要再各自拼技术词。
    /// </summary>
    public const string SupplyChainRelaxNote = "已放宽更新来源的安全检查，以完成这次操作";

    /// <summary>
    /// 失败提示框里用的完整版说明（比事件流那条多给一句下一步）。
    /// 后半句按用户口径改成中性中文：原文「多半是网络或镜像源的问题」把专业名词摆到了界面上；
    /// 与完整判据/现场记录的衔接关系同 <see cref="SupplyChainRelaxNote"/>（技术细节走日志，不上界面）。
    /// </summary>
    public const string SupplyChainRelaxHint =
        "已放宽更新来源的安全检查，仍未能完成本次操作；可能是网络或更新来源方面的问题，可以稍后重试。";

    public static string PackageFile => PackageFileOverrideForTest ?? Path.Combine(WebProfileDir, "package.json");

    /// <summary>
    /// 自检用：把清单文件（package.json）指到临时目录（默认 null = 真实 profile，绝不误写）。
    ///
    /// 为什么单给清单一个口子：<see cref="ManagedPluginAliases"/>「我们管的插件」与
    /// <see cref="HasDependency"/> 都只看这一份清单，而自检不能拿真机清单下断言 ——
    /// 那量的是"这台机器上恰好装了什么插件"，不是"这段判定对不对"（本项目已有同类教训）。
    /// 与 <see cref="PatchFileOverrideForTest"/> / <see cref="LoaderIdCacheOverrideForTest"/> 同一套做法：
    /// 只影响本进程内的读路径，只读不写，用完立刻还原。
    /// </summary>
    internal static string? PackageFileOverrideForTest;


    /// <summary>
    /// 卸载参数，交给 <c>RunCommandAsync("npx", …)</c> 执行。
    /// 包名来自插件清单（外部输入），拼接前过 <see cref="IsValidPackageName"/> 白名单：
    /// 不合法（含 shell 元字符、<c>-</c> 开头 token、超长等）-> 返回空串，调用方不得执行。
    /// </summary>
    public static string BuildUninstallArgs(string packageName)
    {
        if (!IsValidPackageName(packageName))
        {
            Logger.NoteDiagnosis($"插件卸载被拒绝：包名「{packageName}」不是合法的 npm 包名（白名单拦截）");
            return "";
        }
        return $"--yes @deepseek-ai/dsh@{VersionMemory.Spec} plugin --profile web remove {packageName} --registry {Registries.Current} {PolicyOverride}";
    }

    /// <summary>
    /// 更新或安装指定版本的参数；版本说明符取自版本记忆，避免核心版本被改变。
    /// 包名与版本都来自外部输入（清单 dependencies 键 / 镜像源 dist-tags），分别过
    /// <see cref="IsValidPackageName"/> 与 <see cref="IsValidVersionSpec"/> 白名单：
    /// 任一不合法 -> 返回空串，调用方不得执行（<c>99.0.0&amp;calc</c> 这类恶意 latest 就死在这里）。
    /// </summary>
    public static string BuildAddArgs(string packageName, string version)
    {
        if (!IsValidPackageName(packageName) || !IsValidVersionSpec(version))
        {
            Logger.NoteDiagnosis($"插件安装被拒绝：包名「{packageName}」或版本「{version}」未通过白名单（npm 规则 / semver 范围）");
            return "";
        }
        return $"--yes @deepseek-ai/dsh@{VersionMemory.Spec} plugin --profile web add {packageName}@{version} --registry {Registries.Current} {PolicyOverride}";
    }

    /// <summary>
    /// 「按清单把缺的插件补齐」的参数 —— 就是 dsh 崩溃提示里让它自己跑的那条
    /// （<c>dsh plugin --profile web install</c>，不带包名 = 按 profile 的清单装齐）。
    /// 只补充本程序一贯使用的镜像源与供应链策略覆盖：在这台机器上不加这两个开关会卡在
    /// pnpm 的锁文件/包龄策略上（见 <see cref="PolicyOverride"/> 的现场记录）。
    /// </summary>
    public static string BuildInstallAllArgs() =>
        $"--yes @deepseek-ai/dsh@{VersionMemory.Spec} plugin --profile web install --registry {Registries.Current} {PolicyOverride}";

    /// <summary>
    /// 按「安装源」安装的参数（市场使用）：源可能是 <c>dsh-xxx@1.2.3</c>、<c>dsh-xxx</c> 或 <c>github:owner/repo</c>。
    /// 源中已含版本说明符时不再追加版本。
    ///
    /// 本方法是所有"按来源安装"的唯一入口，因此在此处拦截界面显示标签
    ///   （<c>仓库最新</c> / <c>最新</c> / <c>有新版（日期）</c> 这类含非 ASCII 字符或空格的整句）：
    ///   它们不是任何合法的 npm/git 来源，pnpm 只会报
    ///   <c>Failed to resolve dependency tree: "dsh-codearts-auth@仓库最新" isn't supported by any available resolver.</c>
    ///   （现场原文）。被拒绝的值返回空串，调用方不得执行 —— 由此"标签进入命令行"这一路径被完全封堵，
    ///   即使某个调用点遗漏修改亦不受影响。
    ///
    /// 放行口径刻意保持宽松（仅拦截标签，不拦截其它形式）：`dsh-xxx@1.2.3`、`@scope/name@1.2.3`、
    /// 裸包名、`github:o/r`、`git+https://…` 一律照旧可用 —— 市场的安装路径不得因本次修改而失效。
    ///
    /// 信任边界（本轮加固）：除显示标签外，来源 spec 在拼接前按形态过闭合白名单 ——
    ///   <see cref="IsValidGitSource"/>（git/URL 形态，host 限 github.com / gitee.com / gitlab.com /
    ///   bitbucket.org，拒 file:、UNC、本地路径）或 <see cref="IsValidPackageName"/> +
    ///   <see cref="IsValidVersionSpec"/>（npm 形态）。`x&amp;calc`、`--registry=https://evil.example`、
    ///   `\\attacker\share\evil.exe` 这类值在此被拒（返回空串），镜像源重定向与命令注入死于源头。
    /// </summary>
    public static string BuildAddSourceArgs(string source)
    {
        string src = ValidatedAddSource(source, null);
        if (src.Length == 0) return "";
        return $"--yes @deepseek-ai/dsh@{VersionMemory.Spec} plugin --profile web add {src} --registry {Registries.Current} {PolicyOverride}";
    }

    /// <summary>
    /// 「按来源安装」的来源校验与归一（Web 与桌面版共用的唯一判据，2.0.0 从 <see cref="BuildAddSourceArgs"/> 拆出）。
    /// 返回空串 = 被白名单拒绝，调用方不得执行。
    /// <paramref name="profileDir"/> 决定"裸包名是不是清单里登记的 git 源"读哪一份清单（空 = Web）。
    /// </summary>
    public static string ValidatedAddSource(string? source, string? profileDir)
    {
        // 剥外层引号：catalog 的 install 字段写成 add "https://…tgz"，InstallSource 取末 token
        //   会把引号带下来。在这里剥一次（不是只在 Classify 里剥），否则**判定用剥后的、执行用带引号的**
        //   —— 两处真相；而且带引号的 src 拼进 `plugin add {src}` 后，走 cmd 兜底会与整体引号嵌套冲突。
        string src = (source ?? "").Trim().Trim('"', '\'');
        if (src.Length == 0 || IsDisplayLabel(src))
        {
            if (src.Length > 0)
                Logger.NoteDiagnosis($"插件安装被拒绝：来源「{src}」是界面显示标签，不是合法安装来源");
            return "";
        }

        // 调用方传入的是"清单中登记为 git 源的包名"（不带版本、也无 git 前缀）->
        //   需补全为清单中那个来源地址。此步骤的必要性：更新 git 源插件时，
        //   若写成 `add <包名>`（旧写法，交由 pnpm 按名称解析），
        //   git 源的包在镜像源上不存在、按名称解析必然失败 —— 必须使用仓库地址本身。
        //   仅在"清单确实将其声明为 git 源"时替换，因此不影响按名称安装 npm 包的正常流程。
        if (PluginSource.Classify(src) == PluginSource.Kind.Registry && !src.Contains('@'))
        {
            string declared = DepSpec(src, profileDir);
            string git = GitSourceSpec(declared);
            // 仅当清单中声明的 spec 为地址形态时才替换；若清单中写的是裸包名
            // （理论上不会出现，git 源必定带前缀或 URL），则保持原值不变。
            if (git.Length > 0 && PluginSource.Classify(declared) != PluginSource.Kind.Registry) src = git;
        }

        // 白名单闸门，三档各走自己的判据：
        //   · 归档直链（.tgz/.tar.gz）-> PluginSource.IsArchiveSource（https + host 白名单 + 后缀）。
        //     不能走 IsValidGitSource：那条对裸 https 归档实测返回 false（scheme 分支只列了
        //     file/git/http/ssh，https 落空 ⇒ false），归档会被这道闸原样拒掉 —— 只加枚举不改闸门，
        //     F-04 等于没修。也不能走包名验：归档 URL 不是合法 npm 包名，这正是旧版误杀 801 条的路径。
        //   · git/URL 形态 -> IsValidGitSource；· npm 形态（可带 @version）-> 包名 + 版本拆开验。
        if (PluginSource.Classify(src) == PluginSource.Kind.Tarball)
        {
            if (!PluginSource.IsArchiveSource(src))
            {
                Logger.NoteDiagnosis($"插件安装被拒绝：归档直链「{src}」的主机不在归档白名单内");
                return "";
            }
        }
        else if (PluginSource.Classify(src) != PluginSource.Kind.Registry)
        {
            if (!IsValidGitSource(src))
            {
                Logger.NoteDiagnosis($"插件安装被拒绝：git/URL 来源「{src}」不在允许的主机与形态白名单内");
                return "";
            }
        }
        else
        {
            string name = src, ver = "";
            int at = LastVersionAt(src);
            if (at > 0)
            {
                name = src.Substring(0, at);
                ver = src.Substring(at + 1);
                if (!IsValidVersionSpec(ver))
                {
                    Logger.NoteDiagnosis($"插件安装被拒绝：来源「{src}」里的版本段「{ver}」未通过 semver 白名单");
                    return "";
                }
            }
            if (!IsValidPackageName(name))
            {
                Logger.NoteDiagnosis($"插件安装被拒绝：来源「{src}」里的包名段「{name}」不是合法的 npm 包名");
                return "";
            }
        }
        return src;
    }

    /// <summary>
    /// 来源 spec 里版本分隔符 @ 的位置（纯函数）：从右往左找第一个可作为版本分隔的 @。
    /// scope 包名（<c>@scope/name</c>）开头的 @ 不算；`@scope/name@1.2.3` 里第二个 @ 才算。
    /// 找不到 -> -1。供 <see cref="BuildAddSourceArgs"/> 拆包名/版本段。
    /// </summary>
    private static int LastVersionAt(string src)
    {
        for (int i = src.Length - 1; i > 0; i--)
        {
            if (src[i] != '@') continue;
            char prev = src[i - 1];
            if (prev == '/') continue;              // @scope/ 的开头（@ 在 / 之后）
            if (i == 0 || prev == '@') continue;
            return i;                               // 前一个字符是包名成分 -> 这是版本分隔符
        }
        return -1;
    }

    /// <summary>
    /// git 源在"更新 / 重装"时应使用的来源 spec（纯函数，便于自检）：即仓库地址本身。
    ///   · <c>git+https://host/repo.git</c>（未指定 ref）    -> 原样（跟随默认分支）
    ///   · <c>github:o/r</c>（跟随默认分支）                 -> 原样
    ///   · <c>github:o/r#main</c>（跟随分支/标签）           -> 原样（ref 须保留，用户即跟随该 ref）
    ///   · <c>git+https://host/repo.git#&lt;sha&gt;</c> / <c>github:o/r#&lt;sha&gt;</c>（固定提交）
    ///     -> 移除 #ref（<see cref="PluginSource.RepoWithoutRef"/>），否则将永远只能安装该旧提交。
    /// 无法识别为 git 源 -> 空串（调用方不得执行）。
    ///
    /// 注意：不复用 <c>PluginSource.RefreshSpec</c>：其对 GitBare / GitRef 两个分支返回的是包名，
    /// 而包名无法在镜像源上解析 git 源（现场即因此失败）—— 此处一律返回仓库地址。
    /// </summary>
    public static string GitSourceSpec(string? spec)
    {
        var k = PluginSource.Classify(spec);
        return k switch
        {
            PluginSource.Kind.GitCommit => PluginSource.RepoWithoutRef(spec),
            PluginSource.Kind.GitRef => (spec ?? "").Trim(),
            PluginSource.Kind.GitBare => (spec ?? "").Trim(),
            _ => ""
        };
    }

    /// <summary>
    /// 更新参数的唯一入口（按"来源类型"分流；纯函数，便于自检）。
    ///
    /// 现场 bug（异常-20260916-135514.log 原文，13:59:24->13:59:25）：
    ///   npx … plugin --profile web add dsh-codearts-auth@仓库最新 … 退出码=1
    ///   ─▶ Failed to resolve dependency tree: "dsh-codearts-auth@仓库最新" isn't supported by any available resolver.
    /// 界面上的显示文案「仓库最新」被作为版本号拼入命令（`包名@仓库最新`），pnpm 必然无法解析。
    /// 「仓库最新」仅为界面显示标签，从不是版本号，绝不得出现在命令行中。
    ///
    /// 分流规则：
    ///   · npm 源 -> <c>包名@版本号</c>（<see cref="BuildAddArgs"/>）；
    ///   · git 源（<c>git+…</c> / <c>github:o/r</c> / …）-> 清单中的来源 spec 本身
    ///     （经 <see cref="GitSourceSpec"/> 归一后走 <see cref="BuildAddSourceArgs"/>）；
    ///   · 来源无法识别（spec 为空 / 无法得出来源地址）-> 返回空串，调用方不得执行
    ///     （宁可不动，也不得用无效版本号尝试）。
    ///
    /// <paramref name="spec"/> 一律传入清单中的原始声明（<see cref="DepSpec"/>），而非显示标签。
    /// </summary>
    public static string BuildUpdateArgs(string packageName, string? spec, string? latestLabel)
    {
        string name = (packageName ?? "").Trim();
        if (name.Length == 0) return "";

        var kind = PluginSource.Classify(spec);
        if (kind == PluginSource.Kind.Registry)
        {
            string ver = (latestLabel ?? "").Trim();
            // 版本位上是"显示标签"而非版本号：就地纠正为清单中声明的那一段版本
            // （`^1.2.3` -> `1.2.3`）。仅在无法得出具体版本号时拒绝拼接命令 ——
            // 无论如何都不会将「仓库最新」这类标签写入命令行（即现场该 bug 的表现形式）。
            if (ver.Length == 0 || IsDisplayLabel(ver))
            {
                ver = ConcreteVersionOf(spec);
                if (ver.Length == 0) return "";
            }
            return BuildAddArgs(name, ver);
        }
        if (kind == PluginSource.Kind.Unknown) return "";

        // git 源：改用 `update 包名`，不再用 `add 仓库地址`（2026-09-18 现场缺陷，下面是原话级记录）。
        //
        // 现场（用户：「dsh watcher更新以后又报更新，看看？」）：
        //   本分支原先给出 `add <仓库地址>`（无 ref）：
        //     npx … plugin --profile web add github:aa2246740/dsh-watcher
        //   pnpm 对已解析过的 git 源认为锁文件里那条旧提交已满足该 spec -> 直接
        //     「Lockfile is up to date, resolution step is skipped」
        //   退出码 0、锁文件也被重写（mtime 变），但提交没动 -> 界面记成"已更新"、下次照旧报有新版。
        //   本机隔离实测（pnpm 12.3.4，%TEMP% 自建对照工程）：
        //     add <裸地址>        -> 锁 118049af 不动、磁盘 0.4.0-insights.1 不动（复现 ✗）
        //     add --force         -> 同上，仍跳过解析（✗）
        //     install --force     -> 同上（✗）
        //     add <地址>#<sha>    -> 推进 ✓ 但把 #sha 写进用户 manifest -> 从"跟分支"变"钉死提交"（✗ 见下）
        //     update 包名         -> 锁 118049af->c7a048ae、磁盘 0.4.0-insights.1->0.4.1，
        //                           且 manifest 一字未改（仍是跟分支）✓ ← 采用这一支
        //
        // 为什么不用 `add <仓库地址>#<sha>`（必须避免的陷阱）：
        //   把 `#<sha>` 写进 add 的 spec，DSH 会把它原样写进用户的 package.json -> 用户的依赖
        //   从「跟默认分支」变成「钉死提交」-> <see cref="PluginSource.Classify"/> 从此判成
        //   <c>GitCommit</c> -> 本壳按设计"钉死的提交永不报更新" -> 等于把插件永久钉死。
        //   本机实测确认会发生：manifest 由 `github:aa2246740/dsh-watcher` 变成
        //   `github:aa2246740/dsh-watcher#c7a048ae…`。`update 包名` 不改写 manifest（实测同上），
        //   故这是唯一"既真推进、又不改用户声明"的形态。
        //
        // 为什么不是 `update 仓库地址`：`update` 的参数是包名（按清单里的声明重解析）；
        //   仓库地址/文件路径会被 pnpm 当成本地路径规格（dsh 还会把相对路径锚定到调用目录），语义不对。
        //
        // 信任边界：`update` 只接受包名，故这里过 <see cref="IsValidPackageName"/>
        //   （与 BuildAddArgs / BuildUninstallArgs 同一条白名单）。非法包名（含 @版本段、含 shell
        //   元字符、超长…）-> 返回空串，调用方不得执行 —— 命令里不再出现任何仓库地址/ref，注入面反而变小。
        //
        // 注意：钉死提交（<see cref="PluginSource.Kind.GitCommit"/>）走同一支也是安全的：
        //   提交不可变，`update 包名` 只按 manifest 里那个 `#sha` 重解析 -> 原地不动（本机实测），
        //   不会把用户钉的提交解开（那属于"改用户声明"，不是本壳该做的事）。
        if (!IsValidPackageName(name))
        {
            Logger.NoteDiagnosis($"插件更新被拒绝：包名「{name}」不是合法的 npm 包名（白名单拦截，git 源更新走 update 包名）");
            return "";
        }
        return $"--yes @deepseek-ai/dsh@{VersionMemory.Spec} plugin --profile web update {name} --registry {Registries.Current} {PolicyOverride}";
    }

    // ══════════ 桌面版（Electron）的写入路径：直接改 package.json + 在 profile 目录里跑 pnpm ══════════
    //
    // 为什么另起一支：官方 dsh CLI 对 desktop profile 一律拒绝执行 ——
    //   `--profile desktop` 报 `error: profile "desktop" is managed exclusively by the Electron application`
    //   （大小写不敏感，`--profile=desktop` 与 `plugin --profile desktop install` 同样被拒）。
    // 所以桌面版不能复用上面那五个 `--profile web` 的构造器（它们保持原样、不要动），
    // 改为：先用 AddPackageEntry / RemovePackageEntry 把 package.json 改对，
    // 再用这里的参数在**该 profile 目录里**跑 pnpm（工作目录由调用方设为 profileDir）。

    /// <summary>
    /// 桌面版（Electron）安装/更新插件的 pnpm 参数 —— 官方 dsh CLI 拒绝 desktop profile，
    /// 故桌面版改走"直接改 package.json + 在 profile 目录里跑 pnpm"。
    /// 注意注册表/供应链放宽由调用方通过 RunCommandAsync(relaxSupplyChainPolicy: true) 注入环境变量，
    /// 这里不重复拼 --config 开关（pnpm 对未知 argv 形状会 exit 127）。
    /// 包名与版本同 <see cref="BuildAddArgs"/> 口径，分别过 <see cref="IsValidPackageName"/> /
    /// <see cref="IsValidVersionSpec"/>；不合法返回空串，调用方不得执行。
    /// 版本为空时退化成 <c>add 包名</c>（不带 @），即"按清单声明装"。
    /// </summary>
    public static string BuildPnpmAddArgs(string packageName, string version)
    {
        string v = (version ?? "").Trim();
        if (!IsValidPackageName(packageName) || (v.Length > 0 && !IsValidVersionSpec(v)))
        {
            Logger.NoteDiagnosis($"桌面版插件安装被拒绝：包名「{packageName}」或版本「{version}」未通过白名单（npm 规则 / semver 范围）");
            return "";
        }
        return v.Length > 0 ? $"add {packageName}@{v} --registry {Registries.Current}" : $"add {packageName} --registry {Registries.Current}";
    }

    /// <summary>
    /// 桌面版卸载插件的 pnpm 参数（同上，不走 dsh CLI）。
    /// 包名过 <see cref="IsValidPackageName"/> 白名单（与 <see cref="BuildUninstallArgs"/> 同一条）：
    /// 不合法返回空串，调用方不得执行。
    /// </summary>
    public static string BuildPnpmRemoveArgs(string packageName)
    {
        if (!IsValidPackageName(packageName))
        {
            Logger.NoteDiagnosis($"桌面版插件卸载被拒绝：包名「{packageName}」不是合法的 npm 包名（白名单拦截）");
            return "";
        }
        return $"remove {packageName}";
    }

    /// <summary>
    /// 2.0.0：桌面版**更新**一个已装插件的 pnpm 参数（纯函数，便于自检）。
    ///   · npm 源 ⇒ <c>add 包名@版本 --save-exact</c>：桌面版清单一律钉确切版本（本机实测 12 条全是确切版本），
    ///     不加 --save-exact 会被 pnpm 改写成 <c>^x.y.z</c>，下次 DSH 桌面版自己改清单时口径就乱了；
    ///   · git 源 ⇒ <c>update 包名</c>：与 Web 那支同一个理由（<see cref="BuildUpdateArgs"/> 里的长注释）——
    ///     <c>add 仓库地址</c> 会空转，<c>add 地址#sha</c> 会把用户声明钉死。
    /// 给不出可靠目标 ⇒ 空串，调用方不得执行。
    /// </summary>
    public static string BuildPnpmUpdateArgs(string packageName, string? spec, string? latestLabel, string registry)
    {
        string name = (packageName ?? "").Trim();
        if (!IsValidPackageName(name))
        {
            Logger.NoteDiagnosis($"桌面版插件更新被拒绝：包名「{packageName}」不是合法的 npm 包名");
            return "";
        }
        string reg = SafeRegistryArg(registry);
        var kind = PluginSource.Classify(spec);
        if (kind == PluginSource.Kind.Registry)
        {
            string ver = (latestLabel ?? "").Trim();
            if (ver.Length == 0 || IsDisplayLabel(ver)) ver = ConcreteVersionOf(spec);
            if (ver.Length == 0 || !IsValidVersionSpec(ver)) return "";
            return $"add {name}@{ver} --save-exact{reg}";
        }
        if (kind == PluginSource.Kind.Unknown) return "";
        return $"update {name}{reg}";
    }

    /// <summary>2.0.0：桌面版市场安装的 pnpm 参数。来源校验与 Web 同一个判据（<see cref="ValidatedAddSource"/>）。</summary>
    public static string BuildPnpmAddSourceArgs(string? source, string registry)
    {
        string src = ValidatedAddSource(source, GuardPaths.ProfileDirFor(GuardTarget.Desktop));
        if (src.Length == 0) return "";
        bool registrySrc = PluginSource.Classify(src) == PluginSource.Kind.Registry;
        return $"add {src}{(registrySrc ? " --save-exact" : "")}{SafeRegistryArg(registry)}";
    }

    /// <summary>2.0.0：桌面版按清单重装（「安装损坏」修复）。清单不动，只让 pnpm 按声明把缺的装回来。</summary>
    public static string BuildPnpmInstallArgs(string registry) => $"install{SafeRegistryArg(registry)}";

    // ══════════ 桌面版 pnpm 配置自检（2026-10-23）══════════
    //
    // 现场：dsh-purge 实际已升到 1.1.73，但 pnpm-workspace.yaml 还钉着 1.1.71 的 patch。
    // pnpm 在执行 `add dsh-cost-meter@1.9.27` 前就报 ERR_PNPM_UNUSED_PATCH，目标包根本没开始装。
    // 同一份配置里还有 allowBuilds 的占位值 `set this to true or false`；pnpm 12 会在安装完成后
    // 以 ERR_PNPM_IGNORED_BUILDS 退出码 1 收尾，于是磁盘上明明已经换成目标版本，界面仍报失败。
    //
    // 这两类都是“profile 里的历史配置已经不适合当前依赖图”，不该让用户手改 YAML。这里做两道闸：
    //   ① 写命令前预检：只删“补丁版本 != 已装版本”的明确失效项，并把占位构建选项改成 false；
    //   ② pnpm 仍报错时：按错误里点名的包/补丁键再修一次，然后再跑一遍命令。
    // 只改 pnpm-workspace.yaml；patch 文件、package.json、lockfile 均保留，且每次改动前留备份。

    /// <summary>纯函数结果：YAML 自检后的文本、改动计数与逐项说明（供自检和日志复用）。</summary>
    public sealed record PnpmWorkspaceRepairPlan(
        bool Changed,
        string Text,
        int RemovedPatchCount,
        int NormalizedBuildCount,
        int AddedBuildCount,
        IReadOnlyList<string> Actions);

    /// <summary>
    /// 规划 pnpm-workspace.yaml 的安全修复（纯函数，不碰盘）：
    ///   · patchedDependencies 中，键里的版本与 node_modules 实装版本不同的条目 -> 删除；
    ///   · 调用方从 pnpm 错误里点名的补丁键 -> 删除（pnpm 已明确说它们未被使用）；
    ///   · allowBuilds 中值为 `set this to true or false` 的占位项 -> false；
    ///   · pnpm 报 ERR_PNPM_IGNORED_BUILDS 时点名的包 -> 补成 false（只拒绝脚本，不批准执行）。
    ///
    /// 为什么只按“版本不同”预删：包没装好/版本读不出来时贸然删补丁可能破坏下一次安装；
    /// “pnpm 明确点名未使用”是更强的证据，故第二道闸允许按错误输出强制删除。
    /// </summary>
    public static PnpmWorkspaceRepairPlan PlanPnpmWorkspaceRepair(
        string? text,
        Func<string, string?> installedVersion,
        IEnumerable<string>? unusedPatchKeys = null,
        IEnumerable<string>? ignoredBuildPackages = null)
    {
        string original = text ?? "";
        var actions = new List<string>();
        if (original.Length == 0)
            return new PnpmWorkspaceRepairPlan(false, original, 0, 0, 0, actions);

        string nl = original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = original.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        var forcedPatches = new HashSet<string>(
            (unusedPatchKeys ?? Array.Empty<string>())
                .Select(NormalizeYamlKey)
                .Where(s => s.Length > 0),
            StringComparer.Ordinal);
        var ignoredBuilds = (ignoredBuildPackages ?? Array.Empty<string>())
            .Select(s => (s ?? "").Trim())
            .Where(IsValidPackageName)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        int FindBlock(string key)
        {
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].Length > 0 && !char.IsWhiteSpace(lines[i][0])
                    && lines[i].TrimEnd().Equals(key + ":", StringComparison.Ordinal))
                    return i;
            return -1;
        }

        int FindBlockEnd(int start)
        {
            for (int i = start + 1; i < lines.Count; i++)
            {
                string line = lines[i];
                if (line.Length == 0 || char.IsWhiteSpace(line[0])) continue;
                break;
            }
            int end = start + 1;
            while (end < lines.Count && (lines[end].Length == 0 || char.IsWhiteSpace(lines[end][0]))) end++;
            return end;
        }

        // ── ① patchedDependencies：只处理可明确判定的条目 ──
        int patchHeader = FindBlock("patchedDependencies");
        int removedPatches = 0;
        if (patchHeader >= 0)
        {
            int patchEnd = FindBlockEnd(patchHeader);
            var remove = new HashSet<int>();
            for (int i = patchHeader + 1; i < patchEnd; i++)
            {
                if (!TryParseYamlPatchEntry(lines[i], out string key, out string packageName, out string patchVersion))
                    continue;

                bool forced = forcedPatches.Contains(key);
                string installed = "";
                try { installed = installedVersion(packageName) ?? ""; } catch { }
                bool versionMismatch = installed.Length > 0
                    && !installed.Equals(patchVersion, StringComparison.OrdinalIgnoreCase);
                if (!forced && !versionMismatch) continue;

                remove.Add(i);
                removedPatches++;
                actions.Add(forced
                    ? $"移除 pnpm 点名未使用的补丁 {key}"
                    : $"移除失效补丁 {key}（当前已装 {installed}）");
            }

            foreach (int i in remove.OrderByDescending(i => i))
                lines.RemoveAt(i);

            // 整个块已经没有任何映射项时，把头也去掉；块里的注释保留给用户看。
            bool hasEntry = false;
            for (int i = patchHeader + 1; i < lines.Count; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                if (!char.IsWhiteSpace(line[0])) break;
                if (TryParseYamlPatchEntry(line, out _, out _, out _)) { hasEntry = true; break; }
            }
            if (!hasEntry) lines.RemoveAt(patchHeader);
        }

        // ── ② allowBuilds：先把占位值改成明确的 false，再按错误点名追加 false ──
        int normalizedBuilds = 0;
        int addedBuilds = 0;
        int buildHeader = FindBlock("allowBuilds");
        if (buildHeader >= 0)
        {
            int buildEnd = FindBlockEnd(buildHeader);
            var existing = new HashSet<string>(StringComparer.Ordinal);
            for (int i = buildHeader + 1; i < buildEnd; i++)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;
                string key = TryParseYamlMappingKey(line);
                if (key.Length > 0) existing.Add(key);
                if (TryDisableBuildPlaceholder(line, out string replacement))
                {
                    lines[i] = replacement;
                    normalizedBuilds++;
                    actions.Add($"把 allowBuilds 占位项 {key} 明确设为 false");
                }
            }

            var toAdd = ignoredBuilds.Where(p => !existing.Contains(p)).ToList();
            if (toAdd.Count > 0)
            {
                int insertAt = buildHeader + 1;
                for (int i = buildHeader + 1; i < buildEnd; i++)
                    if (!string.IsNullOrWhiteSpace(lines[i])) insertAt = i + 1;
                foreach (string pkg in toAdd)
                {
                    lines.Insert(insertAt++, $"  {QuoteYamlMappingKey(pkg)}: false");
                    addedBuilds++;
                    actions.Add($"把 pnpm 报忽略构建的 {pkg} 明确设为 false");
                }
            }
        }
        else if (ignoredBuilds.Count > 0)
        {
            int insertAt = lines.Count > 0 && lines[^1].Length == 0 ? lines.Count - 1 : lines.Count;
            lines.Insert(insertAt++, "allowBuilds:");
            foreach (string pkg in ignoredBuilds)
            {
                lines.Insert(insertAt++, $"  {QuoteYamlMappingKey(pkg)}: false");
                addedBuilds++;
                actions.Add($"把 pnpm 报忽略构建的 {pkg} 明确设为 false");
            }
        }

        bool changed = removedPatches + normalizedBuilds + addedBuilds > 0;
        string repaired = changed ? string.Join(nl, lines) : original;
        return new PnpmWorkspaceRepairPlan(changed, repaired, removedPatches, normalizedBuilds, addedBuilds, actions);
    }

    /// <summary>
    /// 对指定 profile 执行 <see cref="PlanPnpmWorkspaceRepair"/> 并原子写回。
    /// 未改动返回 <c>Ok=true, Detail=""</c>；改动时先留 `.bak-pnpmrepair-*`，写后逐字复核。
    /// </summary>
    public static (bool Ok, string Detail) RepairDesktopPnpmWorkspace(
        string? profileDir,
        IEnumerable<string>? unusedPatchKeys = null,
        IEnumerable<string>? ignoredBuildPackages = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(profileDir)) return (false, "未提供桌面版 profile 目录，未检查 pnpm 配置。");
            string path = Path.Combine(profileDir!.Trim(), "pnpm-workspace.yaml");
            if (!File.Exists(path)) return (true, "");

            string before = File.ReadAllText(path);
            var plan = PlanPnpmWorkspaceRepair(
                before,
                pkg => ReadInstalledVersion(profileDir!, pkg),
                unusedPatchKeys,
                ignoredBuildPackages);
            if (!plan.Changed) return (true, "");

            string backup = path + ".bak-pnpmrepair-" + DateTime.Now.ToString("yyyyMMddHHmmssfff");
            File.Copy(path, backup, overwrite: false);
            AtomicFile.WriteAllText(path, plan.Text, keepBackup: false);

            string after = File.ReadAllText(path);
            if (!after.Equals(plan.Text, StringComparison.Ordinal))
                return (false, "pnpm 配置写后复核失败，已保留修复前备份。");

            string detail = "pnpm 配置自检：" + string.Join("；", plan.Actions)
                + $"（备份 {Path.GetFileName(backup)}）";
            Logger.NoteDiagnosis(detail);
            return (true, detail);
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.RepairDesktopPnpmWorkspace", ex);
            return (false, "检查/修复 pnpm 配置失败，原因见日志。");
        }
    }

    /// <summary>pnpm 错误是否属于可由 <see cref="RepairDesktopPnpmWorkspace"/> 处理的两类配置问题。</summary>
    public static bool LooksLikePnpmWorkspaceRepairError(string? output)
    {
        string s = output ?? "";
        return s.Contains("ERR_PNPM_UNUSED_PATCH", StringComparison.OrdinalIgnoreCase)
            || s.Contains("ERR_PNPM_IGNORED_BUILDS", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// pnpm 输出是否明确是 Windows 文件占用/锁错误（用于给出“先停 DSH”的可操作提示）。
    /// 覆盖 Rust 侧的 <c>os error 32</c>（共享冲突）与 <c>os error 5</c>（拒绝访问，含中文「拒绝访问」）、
    /// Node 侧的 <c>EPERM</c> / <c>EBUSY</c>，以及各自的中英文现场文案。
    /// <c>os error 5</c> 必须带词边界匹配：不带边界会把 <c>os error 53</c>（网络路径不存在）
    /// 这类网络错误也吃进来，误报成文件锁。
    /// </summary>
    public static bool LooksLikePnpmFileLock(string? output)
    {
        string s = output ?? "";
        return s.Contains("os error 32", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(s, @"os error 5\b", RegexOptions.IgnoreCase)
            || s.Contains("EPERM", StringComparison.OrdinalIgnoreCase)
            || s.Contains("EBUSY", StringComparison.OrdinalIgnoreCase)
            || s.Contains("另一个程序正在使用此文件", StringComparison.OrdinalIgnoreCase)
            || s.Contains("拒绝访问", StringComparison.OrdinalIgnoreCase)
            || s.Contains("being used by another process", StringComparison.OrdinalIgnoreCase)
            || s.Contains("resource busy or locked", StringComparison.OrdinalIgnoreCase)
            || s.Contains("ERR_PNPM_EBUSY", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 最终 pnpm 写命令失败时给用户看的唯一锁提示。
    /// 预检失败和真正的 add/update/install 失败必须共用这句话，避免用户只看到泛化的网络提示。
    /// </summary>
    public const string PnpmFileLockRetryHint =
        "pnpm 报告 profile 文件正被占用。请先完全退出 DSH 后重试。";

    /// <summary>从最终命令输出里提取锁提示；非文件锁返回空串，调用方据此不额外打扰用户。</summary>
    public static string PnpmFailureHint(string? output)
        => LooksLikePnpmFileLock(output) ? PnpmFileLockRetryHint : "";

    /// <summary>从 pnpm 的 “The following patches were not used” 报错里提取补丁键。</summary>
    public static IReadOnlyList<string> ParseUnusedPatchKeys(string? output)
        => ParsePackageVersionsAfter(output, "The following patches were not used:")
            .Select(p => p.Name + "@" + p.Version)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>从 pnpm 的 ERR_PNPM_IGNORED_BUILDS 报错里提取包名（丢掉版本号）。</summary>
    public static IReadOnlyList<string> ParseIgnoredBuildPackages(string? output)
        => ParsePackageVersionsAfter(output, "Ignored build scripts:")
            .Select(p => p.Name)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static IReadOnlyList<(string Name, string Version)> ParsePackageVersionsAfter(string? output, string marker)
    {
        string s = output ?? "";
        int at = s.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return Array.Empty<(string, string)>();
        string tail = s[(at + marker.Length)..];
        int help = tail.IndexOf("help:", StringComparison.OrdinalIgnoreCase);
        if (help >= 0) tail = tail[..help];

        // npm 包名可带一个 scope；版本从数字开头，兼容 -rc / +build 后缀。
        var matches = Regex.Matches(
            tail,
            @"(?<![A-Za-z0-9._-])(?:@[A-Za-z0-9][A-Za-z0-9._-]*/)?[A-Za-z0-9][A-Za-z0-9._-]*@[0-9][0-9A-Za-z.+~-]*",
            RegexOptions.CultureInvariant);
        var result = new List<(string Name, string Version)>();
        foreach (Match m in matches)
        {
            string token = m.Value;
            int versionAt = token.LastIndexOf('@');
            if (versionAt <= 0 || versionAt == token.Length - 1) continue;
            string name = token[..versionAt];
            if (!IsValidPackageName(name)) continue;
            result.Add((name, token[(versionAt + 1)..]));
        }
        return result;
    }

    /// <summary>写 YAML 映射键时统一加单引号：@scope/pkg 等不能作为 plain key 的写法必须是字符串。</summary>
    private static string QuoteYamlMappingKey(string key) => "'" + (key ?? "").Replace("'", "''") + "'";
    private static string NormalizeYamlKey(string? key)
        => (key ?? "").Trim().Trim('\'', '"');

    private static bool TryParseYamlPatchEntry(string line, out string key, out string packageName, out string version)
    {
        key = packageName = version = "";
        string t = (line ?? "").TrimStart();
        if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal) || t.StartsWith("-", StringComparison.Ordinal))
            return false;
        int colon = t.IndexOf(':');
        if (colon <= 0) return false;
        string rawKey = NormalizeYamlKey(t[..colon]);
        int at = rawKey.LastIndexOf('@');
        if (at <= 0 || at == rawKey.Length - 1) return false;
        string name = rawKey[..at];
        string patchVersion = rawKey[(at + 1)..];
        if (!IsValidPackageName(name) || patchVersion.Length == 0) return false;
        key = rawKey;
        packageName = name;
        version = patchVersion;
        return true;
    }

    private static string TryParseYamlMappingKey(string line)
    {
        string t = (line ?? "").TrimStart();
        if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal)) return "";
        int colon = t.IndexOf(':');
        return colon <= 0 ? "" : NormalizeYamlKey(t[..colon]);
    }

    private static bool TryDisableBuildPlaceholder(string line, out string replacement)
    {
        replacement = line;
        int colon = line.IndexOf(':');
        if (colon < 0) return false;
        string value = line[(colon + 1)..];
        string trimmed = value.TrimStart();
        const string placeholder = "set this to true or false";
        if (!trimmed.StartsWith(placeholder, StringComparison.Ordinal)) return false;
        string suffix = trimmed[placeholder.Length..];
        if (suffix.Length > 0 && !suffix.TrimStart().StartsWith("#", StringComparison.Ordinal)) return false;
        int indentAfterColon = value.Length - trimmed.Length;
        replacement = line[..(colon + 1)] + new string(' ', Math.Max(1, indentAfterColon)) + "false" + suffix;
        return true;
    }

    /// <summary>registry 参数只放行 http(s) 地址；不合法就干脆不带（让 pnpm 用自己的配置），绝不拼进奇怪的值。</summary>
    private static string SafeRegistryArg(string? registry)
    {
        string r = (registry ?? "").Trim();
        if (r.Length == 0) return "";
        if (!Uri.TryCreate(r, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) return "";
        if (r.IndexOfAny(new[] { ' ', '"', '&', '|', ';', '<', '>', '^', '%' }) >= 0) return "";
        return $" --registry {r}";
    }

    /// <summary>
    /// 2.0.0：只往 <c>dsh.profile.bundles</c> 补登一个包（dependencies 一字不碰 —— 那一份由 pnpm 自己写，
    /// 里面可能是 git 源 / 确切版本，改了就是篡改用户声明）。已登记则视为成功、不备份。
    /// 为什么要单独一支：pnpm add 只写 dependencies，桌面版引擎却只加载 bundles 里列出的包 ——
    /// 只装不登记 = 装了也不生效。
    /// </summary>
    public static (bool Ok, string Detail) EnsureBundleEntry(string profileDir, string name)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(profileDir) || !IsValidPackageName(name)) return (false, "参数不合法，未做改动。");
            string path = Path.Combine(profileDir.Trim(), "package.json");
            var probe = ProbePackageEntry(path, name);
            if (!probe.Ok) return (false, probe.Detail);
            if (probe.InBundles) return (true, "已登记。");

            var obj = (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;
            if (obj["dsh"] is not JsonObject dsh) { if (obj["dsh"] != null) return (false, "dsh 字段不是对象"); dsh = new JsonObject(); obj["dsh"] = dsh; }
            if (dsh["profile"] is not JsonObject prof) { if (dsh["profile"] != null) return (false, "dsh.profile 字段不是对象"); prof = new JsonObject(); dsh["profile"] = prof; }
            if (prof["bundles"] is not JsonArray arr) { if (prof["bundles"] != null) return (false, "bundles 字段不是数组"); arr = new JsonArray(); prof["bundles"] = arr; }
            arr.Add(JsonValue.Create(name));

            string bak = path + ".bak-bundle-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            File.Copy(path, bak, overwrite: true);
            PruneOwnBackups(path);
            AtomicFile.WriteAllText(path, obj.ToJsonString(DesktopManifestJsonOptions), keepBackup: false);   // 审计 M：原子写（改前已留 .bak-*）
            var after = ProbePackageEntry(path, name);
            return after.InBundles ? (true, $"已补登 bundles（备份 {Path.GetFileName(bak)}）") : (false, "写后校验未通过");
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.EnsureBundleEntry", ex);
            return (false, "补登 bundles 失败，原因见日志。");
        }
    }

    /// <summary>
    /// 读指定 profile 的 <c>package.json</c>，报告某个插件在 <c>dependencies</c> 与
    /// <c>dsh.profile.bundles</c> 两处的登记情况（纯读取、不动盘）。
    ///
    /// 为什么两处都要看：桌面版 profile 把插件登记在**两个地方** —— 只有 dependencies 不会被引擎加载，
    /// 只有 bundles 则 pnpm 装不出来，只改一处**不会生效**。因此增删与写后复核共用这一个判据，
    /// 避免 Add / Remove 各写一遍遍历逻辑而判成两套口径。
    /// </summary>
    private static (bool Ok, string Detail, bool InDeps, bool InBundles) ProbePackageEntry(string path, string name)
    {
        try
        {
            if (!File.Exists(path)) return (false, $"插件清单不存在（{path}），未做改动。", false, false);
            JsonNode? root;
            try { root = JsonNode.Parse(File.ReadAllText(path)); }
            catch (Exception ex) { Logger.LogError("PluginManager.ProbePackageEntry", ex); return (false, "插件清单不是合法的 JSON，未做改动。", false, false); }
            if (root is not JsonObject obj) return (false, "插件清单的顶层不是 JSON 对象，未做改动。", false, false);

            bool inDeps = obj["dependencies"] is JsonObject deps && deps.ContainsKey(name);

            bool inBundles = false;
            if (obj["dsh"] is JsonObject dsh && dsh["profile"] is JsonObject prof && prof["bundles"] is JsonArray arr)
            {
                // bundles 用**区分大小写**比较：npm 包名本身大小写敏感，忽略大小写会把
                // 同名不同写法的包当成两个、或把该删的漏掉。
                foreach (var node in arr)
                    if (node is JsonValue jv && jv.TryGetValue<string>(out var s) && string.Equals(s, name, StringComparison.Ordinal))
                    { inBundles = true; break; }
            }
            return (true, "", inDeps, inBundles);
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.ProbePackageEntry", ex);
            return (false, "读取插件清单失败，原因见日志。", false, false);
        }
    }

    /// <summary>
    /// 往指定 profile 的 package.json 里登记一个插件：<c>dependencies</c> 与 <c>dsh.profile.bundles</c> 同步写入。
    /// 写前先备份（沿用 <c>package.json.bak-&lt;tag&gt;-&lt;yyyyMMddHHmmss&gt;</c> 命名），写后重读校验两处都到位。
    /// 两处缺一不可：只写 dependencies 引擎不加载，只写 bundles pnpm 装不出来 —— 只改一处不会生效。
    /// 失败一律返回人话原因且**不抛**，由调用方决定怎么提示。
    /// </summary>
    public static (bool Ok, string Detail) AddPackageEntry(string profileDir, string name, string version, string tag)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(profileDir)) return (false, "未提供 profile 目录，未做改动。");
            if (!IsValidPackageName(name)) return (false, $"包名「{name}」不是合法的 npm 包名，未做改动。");

            string path = Path.Combine(profileDir!.Trim(), "package.json");
            var probe = ProbePackageEntry(path, name);
            if (!probe.Ok) return (false, probe.Detail);
            if (probe.InDeps && probe.InBundles) return (true, $"「{name}」已登记在插件清单里，未重复写入。");

            var obj = (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;

            // 逐级取对象节点；**字段存在但类型不对**时必须拒绝改写（不能悄悄覆盖用户的清单），
            // 缺失则创建。写成"先判存在、再取类型"，避免 as 转换带来的可空性噪声。
            static bool TryGetObject(JsonObject parent, string key, out JsonObject node, out bool wrongType)
            {
                node = new JsonObject();
                wrongType = false;
                if (!parent.TryGetPropertyValue(key, out JsonNode? raw) || raw is null)
                    return false;                                  // 缺失 ⇒ 由调用方创建
                if (raw is not JsonObject o) { wrongType = true; return false; }
                node = o;
                return true;
            }

            if (!TryGetObject(obj, "dependencies", out JsonObject deps, out bool depsBad))
            {
                if (depsBad) return (false, "插件清单的 dependencies 字段不是对象，未做改动。");
                deps = new JsonObject();
                obj["dependencies"] = deps;
            }
            // 版本为空时写 `*`：让 pnpm 按 registry 解析，好过写一个空串把清单变成装不出来的形状。
            deps[name] = string.IsNullOrWhiteSpace(version) ? "*" : version!.Trim();

            // dsh -> profile -> bundles 整条路径逐级创建：实测的桌面版 profile 里
            // 这三个节点可能任意一个缺失（新 profile 尤其如此），不能假设已存在。
            if (!TryGetObject(obj, "dsh", out JsonObject dsh, out bool dshBad))
            {
                if (dshBad) return (false, "插件清单的 dsh 字段不是对象，未做改动。");
                dsh = new JsonObject();
                obj["dsh"] = dsh;
            }
            if (!TryGetObject(dsh, "profile", out JsonObject prof, out bool profBad))
            {
                if (profBad) return (false, "插件清单的 dsh.profile 字段不是对象，未做改动。");
                prof = new JsonObject();
                dsh["profile"] = prof;
            }
            JsonArray bundles;
            if (prof.TryGetPropertyValue("bundles", out JsonNode? rawB) && rawB is not null)
            {
                if (rawB is not JsonArray arr)
                    return (false, "插件清单的 dsh.profile.bundles 字段不是数组，未做改动。");
                bundles = arr;
            }
            else
            {
                bundles = new JsonArray();
                prof["bundles"] = bundles;
            }
            bool has = false;
            foreach (var node in bundles)
                if (node is JsonValue jv && jv.TryGetValue<string>(out var s) && string.Equals(s, name, StringComparison.Ordinal))
                { has = true; break; }
            if (!has) bundles.Add(JsonValue.Create(name));

            string bak = path + ".bak-" + tag + "-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            File.Copy(path, bak, overwrite: true);
            PruneOwnBackups(path);
            AtomicFile.WriteAllText(path, obj.ToJsonString(DesktopManifestJsonOptions), keepBackup: false);   // 审计 M：原子写（改前已留 .bak-*）

            var after = ProbePackageEntry(path, name);
            if (!after.Ok) return (false, after.Detail);
            if (!after.InDeps || !after.InBundles)
                return (false, "写后校验未通过：插件清单里 dependencies 与 bundles 未能同时登记，原因见日志。");

            Logger.Log($"已把「{name}」登记进 {path}（备份 {Path.GetFileName(bak)}）");
            return (true, $"已把「{name}」写进插件清单。\n\n原文件已备份（{Path.GetFileName(bak)}）。");
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.AddPackageEntry", ex);
            return (false, "写入插件清单失败，原因见日志。");
        }
    }

    /// <summary>
    /// 同上，移除一个插件（<c>dependencies</c> 与 <c>dsh.profile.bundles</c> 两处同步删）。
    /// 写前先备份，写后重读校验两处都**不含**该包名；本来就没登记则视为成功且不备份（无改动可备份）。
    /// </summary>
    public static (bool Ok, string Detail) RemovePackageEntry(string profileDir, string name, string tag)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(profileDir)) return (false, "未提供 profile 目录，未做改动。");
            if (!IsValidPackageName(name)) return (false, $"包名「{name}」不是合法的 npm 包名，未做改动。");

            string path = Path.Combine(profileDir!.Trim(), "package.json");
            var probe = ProbePackageEntry(path, name);
            if (!probe.Ok) return (false, probe.Detail);
            if (!probe.InDeps && !probe.InBundles) return (true, $"「{name}」不在插件清单里，未做改动。");

            var obj = (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;

            if (obj["dependencies"] is JsonObject deps) deps.Remove(name);

            if (obj["dsh"] is JsonObject dsh && dsh["profile"] is JsonObject prof && prof["bundles"] is JsonArray bundles)
            {
                // 倒着删：正序遍历时删元素会让后面的下标失效；同名重复项也一并清干净。
                for (int i = bundles.Count - 1; i >= 0; i--)
                    if (bundles[i] is JsonValue jv && jv.TryGetValue<string>(out var s)
                        && string.Equals(s, name, StringComparison.Ordinal))
                        bundles.RemoveAt(i);
            }

            string bak = path + ".bak-" + tag + "-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            File.Copy(path, bak, overwrite: true);
            PruneOwnBackups(path);
            AtomicFile.WriteAllText(path, obj.ToJsonString(DesktopManifestJsonOptions), keepBackup: false);   // 审计 M：原子写（改前已留 .bak-*）

            var after = ProbePackageEntry(path, name);
            if (!after.Ok) return (false, after.Detail);
            if (after.InDeps || after.InBundles)
                return (false, "写后校验未通过：插件清单里仍有该包的登记（dependencies 或 bundles），原因见日志。");

            Logger.Log($"已从 {path} 移除「{name}」（备份 {Path.GetFileName(bak)}）");
            return (true, $"已把「{name}」从插件清单里移除。\n\n原文件已备份（{Path.GetFileName(bak)}）。");
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.RemovePackageEntry", ex);
            return (false, "移除插件清单条目失败，原因见日志。");
        }
    }

    // ══════════ 外部输入白名单（信任边界的唯一源头） ══════════
    //
    // 包名 / 版本 / git 源都会被拼进 `npx dsh …` 命令行（BuildAddArgs / BuildUninstallArgs /
    // BuildAddSourceArgs / BuildUpdateArgs），而这些值的来源全是外部输入：
    // 插件清单 dependencies 的键（Scan :476）、镜像源 dist-tags、市场远程目录 JSON。
    // 防线口径与 Registries 一样是闭合白名单：只放行明确认识的形态，一律只拒绝、不清洗
    // —— 被拒的值返回空串（既有约定），调用方必须给中性提示且不得执行命令。
    //
    // 注意：未来新增任何 `Build*Args` 入口，必须在拼接前调用这里的校验函数；
    //   命令行里凡是来自外部的 token 都不得绕过本区直拼。

    /// <summary>npm 包名允许的字符（闭合白名单）：小写字母、数字、连字符、下划线、点、波浪线。</summary>
    private static bool IsPackageNameChar(char c) =>
        (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.' || c == '~';

    /// <summary>
    /// npm 包名白名单（纯函数）：支持 scope（`@scope/name`），单段内只允许小写字母数字与
    /// <c>- _ . ~</c>，恰好一段 <c>/</c>，整串长度 ≤214（npm 规则）。
    /// 拒绝：空、大写、空白、<c>&amp; | ^ &gt; &lt; % $ ; ' " ` ( )</c> 等一切 shell/命令行元字符、
    /// 非 ASCII、以 <c>-</c> 或 <c>.</c> 开头的 token、连续点、点结尾。
    /// </summary>
    public static bool IsValidPackageName(string? name)
    {
        string s = (name ?? "").Trim();
        if (s.Length == 0 || s.Length > 214) return false;
        if (s.StartsWith('-') || s.StartsWith('.')) return false;

        string[] segs = s.Split('/');
        if (segs.Length > 2) return false;                                  // 最多一段 /
        if (segs.Length == 2)
        {
            // scope 段：必须以 @ 开头，且去掉 @ 后非空、同样走字符白名单
            if (segs[0].Length < 2 || segs[0][0] != '@') return false;
            string scope = segs[0].Substring(1);
            if (scope[0] == '.' || scope[scope.Length - 1] == '.') return false;
            foreach (char c in scope) if (!IsPackageNameChar(c)) return false;
            if (segs[1].Length == 0 || segs[1][0] == '.' || segs[1][segs[1].Length - 1] == '.') return false;
            foreach (char c in segs[1]) if (!IsPackageNameChar(c)) return false;
            return true;
        }

        if (s[0] == '.' || s[s.Length - 1] == '.') return false;
        foreach (char c in s) if (!IsPackageNameChar(c)) return false;
        return true;
    }

    /// <summary>
    /// 版本/版本范围白名单（纯函数）：semver 核心号（可带预发布后缀）与常见范围写法
    /// （<c>^ ~ &gt;= &lt;= &gt; &lt; = 1.x 1.2.x * latest</c>，可带 <c>v</c> 前缀）。
    /// 闭合字符集：数字、字母、<c>. - _ ~ ^ &gt; &lt; = v V</c>（后者只在开头做前缀），其余一律拒绝。
    /// 额外拒绝：空、空白（含换行）、<c>-</c> 开头 token（<c>--registry=…</c> 这类参数注入）、
    /// <c>..</c>、非 ASCII、超长（&gt;64）、前缀符号出现在中后部。
    /// </summary>
    public static bool IsValidVersionSpec(string? version)
    {
        string s = (version ?? "").Trim();
        if (s.Length == 0 || s.Length > 64) return false;
        if (s.StartsWith('-')) return false;                                // 显式拒绝 - 开头 token
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c)) return false;                         // 空格 / 换行 / 制表
            if (c > 0x7F) return false;                                     // 非 ASCII
            if (c == '*') return s.Length == 1;                             // 仅孤立 * 放行
            // 闭合字符集（^ < > = 只能当范围前缀，见下：主体里不再出现）
            if (!(char.IsLetterOrDigit(c) && c <= 0x7F) && c != '.' && c != '-' &&
                c != '_' && c != '~' && c != '^' && c != '>' && c != '<' && c != '=') return false;
        }
        if (s.Contains("..")) return false;

        string t = s;
        if (t.Equals("latest", StringComparison.OrdinalIgnoreCase)) return true;
        if (t.Equals("x", StringComparison.OrdinalIgnoreCase) || t.Equals("X", StringComparison.Ordinal)) return true;

        // 剥范围/版本前缀（可叠一层：如 ^v1.2.3、>=v1.2.3）
        t = t.TrimStart('^', '~', 'v', 'V');
        if (t.StartsWith(">=")) t = t.Substring(2);
        else if (t.StartsWith("<=")) t = t.Substring(2);
        else if (t.StartsWith('>') || t.StartsWith('<') || t.StartsWith('=')) t = t.Substring(1);
        t = t.TrimStart('^', '~', 'v', 'V');
        if (t.Length == 0) return false;

        // 前缀符号只许出现在开头：主体里再出现 ^ > < = 即拒绝（防 "1.2.3^x" 这类夹带）
        foreach (char c in t)
            if (c == '^' || c == '>' || c == '<' || c == '=') return false;

        // 1.x / 1.2.x 形态（x 大小写均可）
        if (Regex.IsMatch(t, @"^\d+(\.\d+)?\.x$", RegexOptions.IgnoreCase)) return true;

        // semver 核心 + 可选预发布后缀（后缀只允许字母数字与 . -）
        return Regex.IsMatch(t, @"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.\-]+)?$");
    }

    /// <summary>安装来源允许的 git 托管主机（闭合白名单；与任务口径一致）。</summary>
    private static readonly string[] AllowedGitHosts =
        { "github.com", "gitee.com", "gitlab.com", "bitbucket.org" };

    /// <summary>
    /// git / URL 安装来源白名单（纯函数）：
    ///   · <c>github:owner/repo[#ref]</c>、<c>gitlab:o/r</c>、<c>bitbucket:o/r</c> 简写；
    ///   · <c>https://host/…</c> 或 <c>git+https://host/…</c>，host 必须在 <see cref="AllowedGitHosts"/>；
    ///   · 带 <c>#ref</c> 时 ref 只允许提交/分支/标签常用字符（字母数字 . - _ /）。
    /// 拒绝：<c>file:</c>、<c>git://</c>、本地路径、UNC（<c>\\srv\share</c>）、含空白、
    /// 非 ASCII、<c>user@host:</c> 的 scp 形态、白名单之外的任何 host。
    /// </summary>
    public static bool IsValidGitSource(string? source)
    {
        string s = (source ?? "").Trim().Trim('"', '\'');
        if (s.Length == 0 || s.Length > 300) return false;
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c) || c > 0x7F) return false;
            if ("&|<>%\"'`();$".IndexOf(c) >= 0) return false;              // `#`、`@`、`:`、`/`、`=`、`?` 是合法成分
        }
        if (s.Contains("..")) return false;

        // 简写形态：github: / gitlab: / bitbucket: + owner/repo（可选 #ref）
        int colon = s.IndexOf(':');
        if (colon > 0 && !s.StartsWith("git+", StringComparison.OrdinalIgnoreCase))
        {
            string scheme = s.Substring(0, colon).ToLowerInvariant();
            if (scheme is "github" or "gitlab" or "bitbucket")
            {
                string rest = s.Substring(colon + 1);
                if (rest.StartsWith("//")) return false;                    // 防 github://host/… 变体
                return IsValidGitOwnerRepo(rest);
            }
            if (scheme is "file" or "git" or "http" or "ssh") return false; // file:/git:///http://(明文)/scp 形态
            return false;
        }

        // git+https://host/… 或 https://host/…（https 明确允许；git+ 前缀剥掉）
        string u = s.StartsWith("git+", StringComparison.OrdinalIgnoreCase) ? s.Substring(4) : s;
        if (!u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var uri = new Uri(u);
            if (uri.Scheme != Uri.UriSchemeHttps) return false;
            if (!AllowedGitHosts.Contains(uri.Host.ToLowerInvariant())) return false;
        }
        catch { return false; }
        return true;
    }

    /// <summary><c>owner/repo</c> 段白名单（可带 <c>#ref</c>）：两段非空、字符闭合、ref 字符闭合。</summary>
    private static bool IsValidGitOwnerRepo(string ownerRepo)
    {
        int hash = ownerRepo.IndexOf('#');
        string repoPart = hash >= 0 ? ownerRepo.Substring(0, hash) : ownerRepo;
        string? refPart = hash >= 0 ? ownerRepo.Substring(hash + 1) : null;

        var segs = repoPart.Split('/');
        if (segs.Length != 2 || segs[0].Length == 0 || segs[1].Length == 0) return false;
        foreach (string seg in segs)
            foreach (char c in seg)
                if (!(char.IsLetterOrDigit(c) && c <= 0x7F) && c != '-' && c != '_' && c != '.') return false;

        if (refPart == null) return true;
        if (refPart.Length == 0 || refPart.Length > 64) return false;       // 40 位 sha 也够
        foreach (char c in refPart)
            if (!(char.IsLetterOrDigit(c) && c <= 0x7F) && c != '.' && c != '-' && c != '_' && c != '/') return false;
        return true;
    }

    // ══════════ git 源插件的安装前提：这次要不要调起系统的 git ══════════
    //
    // 背景（本机实测）：npm / pnpm 装 git 源（`git+https://…`、`github:o/r`…）时必须调起系统的 git，
    //   本机 PATH 里没有 git 时它们只抛一句英文 —— 本机把 git 从 PATH 摘掉后实测：
    //     npm view git+https://github.com/octocat/Hello-World.git version
    //     ⇒ npm error code ENOENT / npm error syscall spawn git
    //   用户看不出缺什么、也不知道下一步做什么，故界面上必须换成中文并点名 Git。
    // 判定分两层，判据各只有一份：
    //   ① 这条来源要不要 git -> 本区的 NeedsGitFor / AnyNeedsGit（纯函数，便于自检直接断言）；
    //   ② 本机 PATH 里有没有 git -> MainWindow.GitOnPath（只扫 PATH，且探测出异常一律按"有"处理）。
    // 本区只回答"要不要"，不查盘、不查 PATH、不产生任何界面文案。

    /// <summary>
    /// 这条来源声明在安装 / 更新时会不会调起系统的 git（纯函数，不查盘、不查 PATH）。
    /// 判据刻意只有一个：它是不是安装侧白名单认下的 git 来源（<see cref="IsValidGitSource"/>）
    /// —— 不另写第二套 scheme / 站点判断，白名单将来增删形态这里自动跟上。
    ///
    /// 为什么可以拿"清单里的来源声明"当判据（而不是看命令里有没有仓库地址）：
    ///   本壳对 git 源的更新命令是 <c>update 包名</c>（见 <see cref="BuildUpdateArgs"/>），命令里确实
    ///   一个仓库地址都没有，但 pnpm 是**按清单里那条声明**重新解析的 —— 声明是 <c>git+…</c>，它就得起 git。
    ///   故"这条声明是不是 git 源"与"这次要不要 git"是同一件事。
    ///
    /// 白名单外的 git 形态（<c>git://…</c>、scp 形态…）一律 false：它们本来就被安装侧拒绝、
    ///   调用方拿到的是空串、根本不会执行命令 —— 即这里 false 不会放跑任何一条真会跑的命令。
    /// </summary>
    public static bool NeedsGitFor(string? spec) => IsValidGitSource(spec);

    /// <summary>
    /// 上面那条的合集版（纯函数）：这些声明里只要有一条是 git 源即 true。
    /// 用途：按清单整份安装（<c>plugin --profile web install</c>）的那两条自愈路径没有单一来源，
    ///   判据只能落在"清单里这几条声明"上；传 null / 空表一律 false（拿不准就不拦）。
    /// </summary>
    public static bool AnyNeedsGit(IEnumerable<string?>? specs)
        => specs != null && specs.Any(s => NeedsGitFor(s));

    /// <summary>
    /// 这个字符串是不是"界面上给人看的标签"而不是版本号 / 来源 spec（纯函数）。
    ///   · 含中文（「仓库最新」「最新」「有新版（2026-09-16）」…）-> 是标签；
    ///   · 就是 <c>latest</c> / <c>*</c> / <c>newest</c> 这类词 -> 是标签；
    ///   · 含空白的整句也当标签。
    /// 用途：<see cref="BuildUpdateArgs"/> 在 npm 分支上把这类值挡在命令行之外
    /// （现场原文就是 <c>dsh-codearts-auth@仓库最新</c>）。
    /// </summary>
    public static bool IsDisplayLabel(string? s)
    {
        string t = (s ?? "").Trim();
        if (t.Length == 0) return false;
        foreach (char c in t)
            if (c > 0x7F) return true;                                   // 任何非 ASCII（含中文全角括号）
        if (t.IndexOf(' ') >= 0) return true;                            // 带空白的整句
        return t.Equals("latest", StringComparison.OrdinalIgnoreCase)
            || t.Equals("newest", StringComparison.OrdinalIgnoreCase)
            || t.Equals("*", StringComparison.Ordinal);
    }

}
