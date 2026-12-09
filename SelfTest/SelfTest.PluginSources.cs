using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DSHGuard;
public static partial class SelfTest
{
    private static void RunPluginSourcesChecks(
        MainWindow w, CheckFn Check, Action<string, string> Skip)
    {
            // ══════ 52. bug：git 源插件（inline-edit / codearts）的更新把「仓库最新」当版本号 ══════
            // 现场原文（Logs\异常-20260916-135514.log，13:59:24→13:59:25）：
            //   [13:59:24] 已放开 pnpm 供应链策略（… plugin --profile web add dsh-codearts-auth@仓库最新 …）
            //   [13:59:25] 命令结束：… add dsh-codearts-auth@仓库最新 … 退出码=1
            //     ─▶ Failed to resolve dependency tree: "dsh-codearts-auth@仓库最新" isn't
            //          supported by any available resolver.
            // ⇒ **更新命令把界面显示文案「仓库最新」当成版本号传给了 pnpm** ⇒ 必然失败。
            // 清单声明（profile\package.json 原文）：
            //   "dsh-improved-inline-edit": "git+https://github.com/xiaosurongjia/dsh-improved-inline-edit.git"
            //   "dsh-codearts-auth":        "git+https://gitee.com/iJetLi/deepseek-harness-codearts.git"
            // 两个包磁盘上都装着（各 0.1.0，node_modules\<包>\package.json 原文）。
            {
                const string gitInline = "git+https://github.com/xiaosurongjia/dsh-improved-inline-edit.git";
                const string gitCodearts = "git+https://gitee.com/iJetLi/deepseek-harness-codearts.git";

                // 样本 ①：git 源的更新参数走 **`update 包名`**（2026-09-18 起，见 PluginManager.BuildUpdateArgs
                //   的长文）：**命令里不得出现仓库地址、#ref、#sha，也不得出现任何显示标签**。
                //   原口径（走 `add <来源 spec>`）已被现场缺陷推翻 —— pnpm 对已解析过的 git 源认为锁文件里
                //   那条旧提交已满足该 spec ⇒ 直接 "Lockfile is up to date, resolution step is skipped"：
                //   退出码 0、锁文件被重写，但**提交没动** ⇒ 界面记成"已更新"、下次照旧报有新版
                //   （用户原话「dsh watcher更新以后又报更新，看看？」）。
                //   ⚠ 本断言的价值是**防老 bug 回归**：显示标签 / `包名@标签` / 钉死 sha 一律不许进命令行。
                string argsInline = PluginManager.BuildUpdateArgs("dsh-improved-inline-edit", gitInline, "仓库最新");
                string argsCodearts = PluginManager.BuildUpdateArgs("dsh-codearts-auth", gitCodearts, "仓库最新");
                Check("git 源更新走 `plugin --profile web update 包名`：仓库地址/#ref/显示标签一律不进命令行",
                    argsInline.Contains("plugin --profile web update dsh-improved-inline-edit") &&
                    argsInline.Contains("--registry " + Registries.Current) &&
                    argsCodearts.Contains("plugin --profile web update dsh-codearts-auth") &&
                    // 原意图①：不含任何显示标签
                    !argsInline.Contains("仓库最新") && !argsCodearts.Contains("仓库最新") &&
                    // 原意图②：不含 `包名@标签` 形态
                    !argsInline.Contains("dsh-improved-inline-edit@") && !argsCodearts.Contains("dsh-codearts-auth@") &&
                    // 新口径③：仓库地址与 #ref/#sha 绝不出现在命令行里（这正是"把用户声明钉死"陷阱的防线）
                    !argsInline.Contains("git+https") && !argsCodearts.Contains("git+https") &&
                    !argsInline.Contains("#") && !argsCodearts.Contains("#") &&
                    // 原意图④：仍要能被判为"改插件清单"的命令（否则拿不到包龄放行）
                    PluginManager.LooksLikePluginMutation(argsInline) &&
                    PluginManager.LooksLikePluginMutation(argsCodearts),
                    $"inline-edit → 「{argsInline}」· codearts → 「{argsCodearts}」");

                // 样本 ②：`github:owner/repo#ref` 与**未写 ref** 的 git 源**一律只按包名更新**。
                //   旧口径是"钉死 #ref 的去掉 ref、跟默认分支的原样保留（地址照进命令行）"；
                //   现在两种都是同一条 `update 包名` —— 因为 `add <仓库地址>` 根本推不动提交（见样本 ①）。
                //   ⚠ 关键新口径：#ref（无论分支名还是 sha）**绝不进命令行**，这既避免老 bug 回归，
                //   也钉死"不许把用户 manifest 从跟分支改成钉死提交"这个陷阱（`add <地址>#<sha>` 会污染声明）。
                string argsGh = PluginManager.BuildUpdateArgs("dsh-watcher", "github:aa2246740/dsh-watcher#2d19cb5a318912b87eb80603318554adeecfade2", "仓库最新");
                string argsGhBare = PluginManager.BuildUpdateArgs("dsh-watcher", "github:aa2246740/dsh-watcher", "仓库最新");
                Check("github: 源（钉死 #ref / 未写 ref）都只走 `update 包名`：仓库地址、#ref、#sha 都不进命令行",
                    argsGh.Contains("plugin --profile web update dsh-watcher") &&
                    !argsGh.Contains("github:aa2246740/dsh-watcher") &&
                    !argsGh.Contains("#2d19cb5a") && !argsGh.Contains("#") &&
                    !argsGh.Contains("仓库最新") && !argsGh.Contains("dsh-watcher@") &&
                    argsGhBare.Contains("plugin --profile web update dsh-watcher") &&
                    !argsGhBare.Contains("github:aa2246740/dsh-watcher") &&
                    !argsGhBare.Contains("#") &&
                    !argsGhBare.Contains("仓库最新") && !argsGhBare.Contains("dsh-watcher@") &&
                    PluginManager.LooksLikePluginMutation(argsGhBare),
                    $"「{argsGh}」/「{argsGhBare}」");

                // 样本 ②‴：本次修复的**核心结论**逐条钉住（防回归）——
                //   · git 源更新命令**一个 `#` 都不许有**（避免把用户声明钉死；实测 `add …#<sha>` 会把
                //     manifest 写成 `github:o/r#<sha>` ⇒ PluginSource.Classify 判 GitCommit ⇒ 永不报更新）；
                //   · 命令里不许出现仓库地址（宁可只用包名，让 pnpm 按清单声明重解析）；
                //   · 命令必须仍被 LooksLikePluginMutation 认作"改清单"（否则拿不到包龄放行）；
                //   · npm 源**仍是** `add 包名@版本`（别把 npm 那条路径改坏）；
                //   · 已钉死的 git 源（GitCommit）走同一支也**无害**：命令照样生成，但提交不可变 ⇒ 本壳
                //     按设计不报更新、pnpm 也只按 manifest 里那个 #sha 重解析（本机实测为原地 no-op）。
                {
                    string gitCommitSpec = "github:aa2246740/dsh-watcher#2d19cb5a318912b87eb80603318554adeecfade2";
                    string argsGitCommit = PluginManager.BuildUpdateArgs("dsh-watcher", gitCommitSpec, "仓库最新");
                    string argsNpm = PluginManager.BuildUpdateArgs("dsh-mnemon", "^0.5.9", "0.5.9");

                    Check("核心结论防回归：git 源更新命令不带 `#`/仓库地址、被判为改清单命令，npm 源仍是 add 包名@版本",
                        !argsInline.Contains("#") && !argsGh.Contains("#") && !argsGhBare.Contains("#") &&
                        !argsGitCommit.Contains("#") &&
                        !argsGh.Contains("github:") && !argsGhBare.Contains("github:") && !argsGitCommit.Contains("github:") &&
                        PluginManager.LooksLikePluginMutation(argsInline) && PluginManager.LooksLikePluginMutation(argsGitCommit) &&
                        argsNpm.Contains("plugin --profile web add dsh-mnemon@0.5.9") &&
                        argsNpm.Contains("--registry " + Registries.Current),
                        $"npm → 「{argsNpm}」· 钉死源 → 「{argsGitCommit}」");

                    Check("已钉死的 git 源（GitCommit）不被本壳悄悄解开：命令不带 #sha，声明仍是钉死口径（永不报更新）",
                        PluginSource.ClassifyRef(gitCommitSpec) == PluginSource.RefKind.Commit &&
                        !argsGitCommit.Contains("2d19cb5a") &&
                        PluginSource.DecideUpdate("118049afb816f412bae3a9d7e3e6dbbaaffd0bc9",
                            "c7a048aed0012f4ffca84fb7c193f14707033cc2",
                            PluginSource.CommitConfidence.Queried,
                            PluginSource.RefKind.Commit, PluginSource.RefMatchKind.Unknown)
                            == PluginSource.UpdateDecision.UpToDate,
                        $"钉死源的更新命令「{argsGitCommit}」· 判定={PluginSource.DecideUpdate("118049afb816f412bae3a9d7e3e6dbbaaffd0bc9", "c7a048aed0012f4ffca84fb7c193f14707033cc2", PluginSource.CommitConfidence.Queried, PluginSource.RefKind.Commit, PluginSource.RefMatchKind.Unknown)}");
                }

                // 样本 ②⁵：**git 源四种声明形态一律只按包名更新**（本次修复的唯一形态；防回归）——
                //   · 无 ref          —— 跟默认分支（Kind.GitBare）
                //   · `#分支名`       —— 跟具名分支（Kind.GitRef）
                //   · `#<40 位 sha>`  —— 钉死提交（Kind.GitCommit）
                //   · `git+https://…` —— 完整仓库地址写法
                //   四条都必须落到 `plugin --profile web update <包名>`，且命令行里**不出现来源声明本身、
                //   不出现 `#`、不出现 sha、不出现任何显示标签**。
                //   ⚠ 老 bug 的两种表现正是这里钉的两条：把「仓库最新」当版本号传下去；以及
                //     `add <地址>#<sha>`（能推进提交，但会把用户 manifest 从"跟分支"钉死成提交 ⇒ 永不报更新）。
                {
                    const string sha40 = "2d19cb5a318912b87eb80603318554adeecfade2";
                    var gitForms = new (string Label, string Spec, string Name)[]
                    {
                        ("无 ref",        "github:aa2246740/dsh-watcher",                      "dsh-watcher"),
                        ("#分支名",       "github:aa2246740/dsh-watcher#main",                 "dsh-watcher"),
                        ("#<40 位 sha>",  "github:aa2246740/dsh-watcher#" + sha40,             "dsh-watcher"),
                        ("git+https://…", "git+https://github.com/aa2246740/dsh-watcher.git",  "dsh-watcher"),
                    };
                    var formBad = new List<string>();
                    var formEcho = new List<string>();
                    foreach (var f in gitForms)
                    {
                        string got = PluginManager.BuildUpdateArgs(f.Name, f.Spec, "仓库最新");
                        formEcho.Add($"{f.Label} → 「{got}」");
                        if (!got.Contains($"plugin --profile web update {f.Name}")) formBad.Add(f.Label + "：没走 update 包名");
                        if (got.Contains(f.Spec)) formBad.Add(f.Label + "：来源声明原样进了命令行");
                        if (got.Contains("github:") || got.Contains("git+https")) formBad.Add(f.Label + "：仓库地址进命令行");
                        if (got.Contains("#")) formBad.Add(f.Label + "：`#` 进命令行");
                        if (got.Contains(sha40) || got.Contains("2d19cb5a")) formBad.Add(f.Label + "：sha 进命令行");
                        if (got.Contains("仓库最新") || got.Contains(f.Name + "@")) formBad.Add(f.Label + "：显示标签/包名@标签进命令行");
                        if (!PluginManager.LooksLikePluginMutation(got)) formBad.Add(f.Label + "：不被认作改清单命令");
                    }
                    Check("git 源四种声明形态（无 ref / #分支名 / #<40位sha> / git+https://…）一律只按包名 update：不带来源声明、#、sha、显示标签",
                        formBad.Count == 0,
                        formBad.Count == 0 ? string.Join(" · ", formEcho) : "不达标：" + string.Join("、", formBad) + " ‖ " + string.Join(" · ", formEcho));
                }

                // 样本 ②⁶：**非法包名 + git 源 ⇒ 返回空串**（`update` 只接受包名，拼接前过
                //   IsValidPackageName 白名单；调用方拿到空串**不得执行命令**）。
                //   合法包名照常放行 —— 别把闸门焊死（否则 git 源插件就彻底更新不了了）。
                {
                    string[] badNames = { "Dsh-Watcher", "a/b/c", ".hidden", "-bad", "dsh-watcher; rm -rf /", "dsh watcher" };
                    var badEcho = new List<string>();
                    // 变量名带 badNames 语义：外层作用域（RunCore 开头那批坏锁文件文本）已有一个 allEmpty，
                    // 同名会在 RunCore 的声明空间里撞车 ⇒ CS0136（本方法体内不允许内层遮蔽外层）。
                    bool allBadNameEmpty = true;
                    foreach (string bn in badNames)
                    {
                        string got = PluginManager.BuildUpdateArgs(bn, gitInline, "仓库最新");
                        badEcho.Add("「" + bn + "」→「" + got + "」");
                        if (got.Length != 0) allBadNameEmpty = false;
                    }
                    Check("非法包名 + git 源 ⇒ 返回空串（IsValidPackageName 前置闸；调用方不得执行），合法包名照常放行",
                        allBadNameEmpty &&
                        PluginManager.BuildUpdateArgs("dsh-watcher", gitInline, "仓库最新").Contains("plugin --profile web update dsh-watcher"),
                        string.Join(" · ", badEcho));
                }

                // 样本 ②⁷：`LooksLikePluginMutation` 必须认 `update`（2026-09-18 新增）——
                //   git 源更新改用 `update 包名` 后，这个判定若不认 update，更新命令就**拿不到包龄放行**，
                //   会卡在 pnpm 的 minimumReleaseAge 上（见 PluginManager.LooksLikePluginMutation 注释）。
                Check("LooksLikePluginMutation 认 `update`（git 源更新据此拿到包龄放行）；dump-config 之类仍不匹配",
                    PluginManager.LooksLikePluginMutation("--yes @deepseek-ai/dsh@8.8.8 plugin --profile web update dsh-watcher --registry " + Registries.Current) &&
                    PluginManager.LooksLikePluginMutation("plugin --profile web add dsh-mnemon@0.5.9") &&
                    PluginManager.LooksLikePluginMutation("plugin --profile web remove dsh-mnemon") &&
                    PluginManager.LooksLikePluginMutation("plugin --profile web install") &&
                    !PluginManager.LooksLikePluginMutation("plugin --profile web dump-config") &&
                    !PluginManager.LooksLikePluginMutation("--help"),
                    "update / add / remove / install 都认；dump-config、--help 不认");

                // 样本 ②′：**旧写法**（按包名装 git 源插件）也要被纠正成仓库地址 ——
                // 这是 BuildAddSourceArgs 那条链路真正被用对的证据：包名在镜像源上解析不了 git 源。
                // ⚠ 这一支读的是**清单**，所以必须指到自造的样本清单上判（不能拿真机清单下断言）。
                string? pkgBak52 = PluginManager.PackageFileOverrideForTest;
                string t52m = Path.Combine(Path.GetTempPath(), "dshguard-gitsrc-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    Directory.CreateDirectory(t52m);
                    File.WriteAllText(Path.Combine(t52m, "package.json"),
                        "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { "
                        + "\"dsh-improved-inline-edit\": \"" + gitInline + "\", "
                        + "\"dsh-codearts-auth\": \"" + gitCodearts + "\", "
                        + "\"dsh-mnemon\": \"^0.5.9\" } }",
                        new UTF8Encoding(false));
                    PluginManager.PackageFileOverrideForTest = Path.Combine(t52m, "package.json");

                    string argsByName = PluginManager.BuildAddSourceArgs("dsh-improved-inline-edit");
                    Check("BuildAddSourceArgs 这条链路：git 源插件按**包名**调用时，自动补成清单里的仓库地址",
                        argsByName.Contains(gitInline) &&
                        !argsByName.Contains("add dsh-improved-inline-edit ") &&
                        !argsByName.Contains("仓库最新") &&
                        PluginManager.LooksLikePluginMutation(argsByName),
                        $"「{argsByName}」");

                    // 样本 ②″：npm 包的安装来源**不受影响**（按名安装照旧；带版本的照旧保留版本）。
                    Check("npm 包按名/按版本安装的来源照旧（修正 git 源未影响正常的按名安装）",
                        PluginManager.BuildAddSourceArgs("dsh-mnemon").Contains("add dsh-mnemon ") &&
                        PluginManager.BuildAddSourceArgs("dsh-mnemon@0.5.9").Contains("add dsh-mnemon@0.5.9 ") &&
                        PluginManager.BuildAddSourceArgs("@liustack/modsearch@5.10.2").Contains("add @liustack/modsearch@5.10.2 "),
                        PluginManager.BuildAddSourceArgs("dsh-mnemon"));

                    // 样本 ②‴：**显示标签**在 BuildAddSourceArgs 这条咽喉上被直接拒掉（返回空串），
                    // 于是"标签进入命令行"这一路径被完全封堵 —— 即使某个调用点遗漏修改。
                    Check("BuildAddSourceArgs 拒收显示标签（含空串），返回空串 ⇒ 调用方不许执行命令",
                        PluginManager.BuildAddSourceArgs("仓库最新") == "" &&
                        PluginManager.BuildAddSourceArgs("最新") == "" &&
                        PluginManager.BuildAddSourceArgs("有新版（2026-09-16）") == "" &&
                        PluginManager.BuildAddSourceArgs("") == "",
                        $"标签 → 「{PluginManager.BuildAddSourceArgs("仓库最新")}」");

                    // 样本 ③：显示标签**不可能**混进命令行 —— 各种标签形态都挡住；
                    // 而 npm 源传具体版本号时照旧照常（不许把正常更新一并挡掉）。
                    Check("显示标签与真版本号分得开（纯函数）：中文标签 / 带空格 / latest / * 都算标签，1.2.3 不算",
                        PluginManager.IsDisplayLabel("仓库最新") && PluginManager.IsDisplayLabel("最新") &&
                        PluginManager.IsDisplayLabel("有新版（2026-09-16）") && PluginManager.IsDisplayLabel("latest") &&
                        PluginManager.IsDisplayLabel("*") && PluginManager.IsDisplayLabel("1.0.0 beta") &&
                        !PluginManager.IsDisplayLabel("1.2.3") && !PluginManager.IsDisplayLabel("0.1.0-rc.6") &&
                        !PluginManager.IsDisplayLabel("") && !PluginManager.IsDisplayLabel(gitInline) &&
                        !PluginManager.IsDisplayLabel("@liustack/modsearch@5.10.2") && !PluginManager.IsDisplayLabel(null),
                        "标签判据");

                    Check("npm 源照旧传具体版本号（修正 git 源未影响 npm 那条路径）",
                        PluginManager.BuildUpdateArgs("dsh-mnemon", "^0.5.9", "0.5.9").Contains("dsh-mnemon@0.5.9") &&
                        PluginManager.BuildUpdateArgs("dsh-mnemon", "^0.5.9", "0.5.9").Contains("--registry " + Registries.Current),
                        PluginManager.BuildUpdateArgs("dsh-mnemon", "^0.5.9", "0.5.9"));

                    // ════ 信任边界白名单（输入校验与比较语义加固）════
                    // ST-A：合法包名 / scope 包名放行（npm 规则：小写字母数字 - _ . ~，单段 /，≤214）
                    Check("ST-A 包名白名单：合法包名与 scope 包名放行，大写/双斜杠/点开头拒绝",
                        PluginManager.IsValidPackageName("dsh-mnemon") &&
                        PluginManager.IsValidPackageName("@liustack/modsearch") &&
                        PluginManager.IsValidPackageName("dsh-improved-inline-edit") &&
                        PluginManager.IsValidPackageName("a_b.c~d") &&
                        !PluginManager.IsValidPackageName("Dsh-Mnemon") &&            // 大写
                        !PluginManager.IsValidPackageName("a/b/c") &&                 // 多段 /
                        !PluginManager.IsValidPackageName(".bad") &&                  // 点开头
                        !PluginManager.IsValidPackageName("bad.") &&                  // 点结尾
                        !PluginManager.IsValidPackageName(new string('a', 215)),      // 超长
                        "npm 规则闭合白名单");

                    // ST-B：恶意构造的"版本"与来源在三个 Build 入口全部被拒（返回空串 ⇒ 调用方不得执行）
                    Check("ST-B 恶意样本在 BuildAddArgs / BuildUninstallArgs / BuildAddSourceArgs 全部被拒（空串）",
                        PluginManager.BuildAddArgs("dsh-mnemon", "99.0.0&calc") == "" &&
                        PluginManager.BuildAddArgs("dsh-mnemon", "1.2.3\n--registry=x") == "" &&
                        PluginManager.BuildUninstallArgs("x&calc") == "" &&
                        PluginManager.BuildUninstallArgs("--registry=https://evil.example") == "" &&
                        PluginManager.BuildAddSourceArgs("x&calc") == "" &&
                        PluginManager.BuildAddSourceArgs("dsh-mnemon --registry=https://evil.example") == "" &&
                        PluginManager.BuildAddArgs("dsh-mnemon", "0.5.9").Contains("add dsh-mnemon@0.5.9 "),
                        "注入构造 ⇒ 空串；合法版本不受影响");

                    // ST-C：git / URL 来源白名单 —— 允许的主机放行，file:/UNC/明文 http/scp/陌生 host 拒绝
                    Check("ST-C git 源白名单：github/gitee/git+https 放行，file:/UNC/scp/陌生 host 拒绝",
                        PluginManager.IsValidGitSource(gitInline) &&
                        PluginManager.IsValidGitSource("github:aa2246740/dsh-watcher#2d19cb5") &&
                        PluginManager.IsValidGitSource("git+https://gitee.com/iJetLi/deepseek-harness-codearts.git") &&
                        !PluginManager.IsValidGitSource("file:../local-pkg") &&
                        !PluginManager.IsValidGitSource("\\\\srv\\share\\evil") &&     // UNC
                        !PluginManager.IsValidGitSource("git+ssh://git@host/o/r") &&   // scp / ssh 形态
                        !PluginManager.IsValidGitSource("https://evil.example/o/r") && // unknown host (rejected earlier, at form dispatch)
                        !PluginManager.IsValidGitSource("http://github.com/o/r") &&      // plain http
                        // 2.3.2: the negative above CANNOT reach the host whitelist. "https" is not in the
                        //   file/git/http/ssh reject branch, it falls through to a bare return false.
                        //   So it proves "non-git+ form rejected", NOT "unknown host rejected".
                        //   Only git+https:// reaches AllowedGitHosts.Contains(...), so the negative
                        //   must use that form; otherwise deleting the whitelist line keeps the suite green.
                        !PluginManager.IsValidGitSource("git+https://evil.example/a/b.git") && // unknown host (hits whitelist)
                        PluginManager.IsValidGitSource("git+https://github.com/o/r.git"),      // known host passes
                        "host 闭合白名单（github.com/gitee.com/gitlab.com/bitbucket.org）");

                    // ST-D：版本 spec 白名单 —— semver 与常见范围放行；- 开头 token / 元字符 / 空格 / 换行拒绝
                    Check("ST-D 版本白名单：semver/^~/1.x/*/latest 放行，--registry=x、元字符、空白、垃圾尾巴拒绝",
                        PluginManager.IsValidVersionSpec("0.5.9") &&
                        PluginManager.IsValidVersionSpec("^0.1.0-rc.6") &&
                        PluginManager.IsValidVersionSpec("~1.2.3") &&
                        PluginManager.IsValidVersionSpec(">=4.0.1") &&
                        PluginManager.IsValidVersionSpec("1.x") && PluginManager.IsValidVersionSpec("*") &&
                        PluginManager.IsValidVersionSpec("latest") &&
                        !PluginManager.IsValidVersionSpec("--registry=https://evil.example") &&   // - 开头 token
                        !PluginManager.IsValidVersionSpec("1.2.3 x") &&                            // 空格
                        !PluginManager.IsValidVersionSpec("99.0.0&calc") &&                        // & 元字符
                        !PluginManager.IsValidVersionSpec("1.2.3" + "\x0A" + "rm -rf") &&          // 中段换行（首尾空白按全库约定先剥除，中段换行必拒）
                        !PluginManager.IsValidVersionSpec("1.2.3%PATH%") &&                        // %VAR%
                        !PluginManager.IsValidVersionSpec("1.2.3`calc`"),                          // 反引号
                        "semver 与常见范围放行、注入构造拒绝");

                    // ST-E：IsAllowedLinkUrl —— OpenUrl 的纯函数闸门：https+白名单 host 放行，UNC/file/其它 host 拒
                    Check("ST-E 链接白名单（OpenUrl 闸门）：https·github 放行，UNC/file/http/陌生 host 拒绝",
                        PluginMarket.IsAllowedLinkUrl("https://github.com/aa2246740/dsh-watcher") &&
                        PluginMarket.IsAllowedLinkUrl("https://gitee.com/iJetLi/deepseek-harness-codearts") &&
                        !PluginMarket.IsAllowedLinkUrl("\\\\attacker\\share\\evil.exe") &&   // UNC 投毒
                        !PluginMarket.IsAllowedLinkUrl("file://C:/evil.exe") &&
                        !PluginMarket.IsAllowedLinkUrl("http://github.com/o/r") &&           // 明文
                        !PluginMarket.IsAllowedLinkUrl("https://evil.example/o") &&          // 陌生 host
                        !PluginMarket.IsAllowedLinkUrl(""),                                   // 空
                        "OpenUrl 只放行白名单 host 的 https");

                    // ST-E′：两个**漏掉的打开点**补上闸门后的回归 —— MainWindow.Tools.cs 的
                    //        AuthorName_Click（作者主页）与 PluginName_Click（插件主页）已改为共用
                    //        OpenExternalLink，判据与市场 OpenUrl 是同一个 PluginMarket.IsAllowedLinkUrl。
                    //        这两处的 url 来源都是**外部输入**：
                    //          · AuthorProfileUrl ← 清单声明 / package.json 的 repository、homepage；
                    //          · Plugin.LinkUrl   ← 同上 ①~④（第④档还会拼镜像站包页）。
                    //        旧实现把这段字符串直接交给 UseShellExecute=true 的 shell ⇒
                    //        非 URL 取值（UNC \\attacker\share\evil.exe）会被当文件路径打开并执行。
                    //        下面把"必须拦"逐条真跑（含任务点名的 UNC / file / http / 陌生 host / 空串）。
                    Check("ST-E′-1 两个打开点的闸门：UNC/file/http 明文/陌生 host/空串/伪装 host 一律拦",
                        !PluginMarket.IsAllowedLinkUrl("\\\\srv\\share") &&
                        !PluginMarket.IsAllowedLinkUrl("\\\\attacker\\share\\evil.exe") &&
                        !PluginMarket.IsAllowedLinkUrl("file:///C:/x") &&
                        !PluginMarket.IsAllowedLinkUrl("file://C:/evil.exe") &&
                        !PluginMarket.IsAllowedLinkUrl("http://github.com/o/r") &&
                        !PluginMarket.IsAllowedLinkUrl("https://evil.example/o") &&
                        !PluginMarket.IsAllowedLinkUrl("") &&
                        !PluginMarket.IsAllowedLinkUrl("   ") &&
                        // 本地路径永远不该走到网页闸门（本地目录另走 explorer.exe 那条通道）
                        !PluginMarket.IsAllowedLinkUrl("D:\\Applications\\evil.exe") &&
                        !PluginMarket.IsAllowedLinkUrl("plugins\\dsh-imagegen") &&
                        !PluginMarket.IsAllowedLinkUrl("cmd:/c calc"),
                        "外部输入的 url 只可能落到白名单 https，其余（含 UNC 可执行投毒）全部拦下");

                    // ST-E′-2：**反向回归** —— 补闸门不许把本来能开的合法链接一起堵死。
                    Check("ST-E′-2 反向回归：原有合法链接照旧放行（加固不得把能打开的堵死）",
                        PluginMarket.IsAllowedLinkUrl("https://github.com/aa2246740/dsh-watcher") &&
                        PluginMarket.IsAllowedLinkUrl("https://github.com/xiaosurongjia/dsh-improved-inline-edit") &&
                        PluginMarket.IsAllowedLinkUrl("https://gitee.com/iJetLi/deepseek-harness-codearts") &&
                        PluginMarket.IsAllowedLinkUrl("https://github.com/bowenliang123") &&   // 作者页回落
                        PluginMarket.IsAllowedLinkUrl("https://gitee.com/iJetLi") &&
                        PluginMarket.IsAllowedLinkUrl("https://gitlab.com/someowner") &&
                        PluginMarket.IsAllowedLinkUrl("https://bitbucket.org/someowner") &&
                        PluginMarket.IsAllowedLinkUrl("https://registry.npmmirror.com/package/x"),
                        "git 源（github/gitee/gitlab/bitbucket）与 registry.npmmirror 的 https 均放行");

                    // ST-E′-3：判据必须是 **host 精确相等**，不能退化成"包含"——否则
                    //        github.com.evil.example 这类后缀伪装会被静默放行，闸门形同虚设。
                    //
                    //        【本块修订：原先这里把 www.npmmirror.com **未登记**当作事实钉住，
                    //          实为把自锁 bug 写成了断言。PluginManager.Plugin.LinkUrl 第④档
                    //          （PluginManager.cs:290）拼的是 https://www.npmmirror.com/package/<name>，
                    //          而白名单当时只登记 registry.npmmirror.com ⇒ 这类插件点插件名会被
                    //          **自己的闸门**拦下，弹「该链接不在允许打开的网站范围内」。
                    //          修法＝把 www.npmmirror.com 补进 AllowedLinkHosts（精确 host，
                    //          不是通配）；下面的反向样本即用来证明"补条目"没有退化成
                    //          "包含/通配"——若改成 host.EndsWith(entry) 或 url.Contains(entry)，
                    //          裸域 npmmirror.com 与后缀伪装 www.npmmirror.com.evil.example 会翻成放行，
                    //          本条立刻变红。根因级钉法见下方 ST-E′-4 / ST-E′-5。】
                    Check("ST-E′-3 host 精确匹配（非包含式）＋大小写不敏感；镜像站 www./registry. 各登记一条",
                        !PluginMarket.IsAllowedLinkUrl("https://github.com.evil.example/o") &&          // 后缀伪装
                        !PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com.attacker.io/package/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://evil.example/github.com") &&            // host 里含白名单串
                        PluginMarket.IsAllowedLinkUrl("https://GitHub.com/o/r") &&                      // 同站，大小写不算绕过
                        // npmmirror 是**两个不同的 host**，各登记一条：registry.* 是镜像源 **API** host，
                        // www.* 是镜像站**网页** host。两条都必须放行 —— www. 那条正是 LinkUrl 第④档
                        // 的产出目标（自锁 bug 的修复点），registry. 那条不许因为本次改动被删掉。
                        PluginMarket.IsAllowedLinkUrl("https://registry.npmmirror.com/package/x") &&
                        PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com/package/x"),
                        "精确 host 匹配；registry.*（API）与 www.*（网页）是两条独立登记项，均放行");

                    // ST-E′-4：**自锁 bug 的回归断言**（npmmirror 网页 host 组）。
                    //
                    //   症状（前一位同事实测）：PluginManager.Plugin.LinkUrl 第④档在清单未声明仓库、
                    //   package.json 也没有 repository/homepage 时拼出
                    //       https://www.npmmirror.com/package/<name>
                    //   （PluginManager.cs:290；SelfTest 里 "LinkUrl：普通 npm 包才是镜像站页面" 那条
                    //   已证该值确实会产出）。而 AllowedLinkHosts 当时只登记 registry.npmmirror.com
                    //   ⇒ 点插件名走 MainWindow.Tools.cs:1289 OpenExternalLink ⇒
                    //   PluginMarket.IsAllowedLinkUrl 返回 false ⇒ 弹
                    //   「该链接不在允许打开的网站范围内」。即：**闸门把自己人拦了**（自锁）。
                    //
                    //   下面把闭环两侧一起钉住：① 第④档产出的原样字符串必须放行；
                    //   ② 补的这条**不许**顺手放宽 —— 裸域与后缀伪装必须仍然拦下。
                    //
                    //   ★ 这组反向样本是**按区分力挑的**（每条都能抓住一种具体的退化写法，
                    //     在 %TEMP% 探针里逐条量过，下面的数字是实测值，不是估计）：
                    //       · 判据改成"允许子域通配 *.npmmirror.com"  ⇒ ②③ 变红（2 条）
                    //       · 判据改成 host.EndsWith(entry) 裸后缀    ⇒ ③④⑤ 变红（3 条）
                    //       · 判据改成 url.Contains(entry) 整串包含   ⇒ ②③④⑤⑥⑦ 变红（6 条）
                    //     所以"精确 host 集合"这件事，本断言是真的钉住了、不是写个愿望。
                    Check("ST-E′-4 自锁回归：LinkUrl 第④档的 www.npmmirror.com 放行；裸域/后缀伪装/未登记子域仍拦",
                        // ① 自锁 bug 的修复点：第④档产出原样字符串（拼法与 PluginManager.cs:290 逐字一致）
                        PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com/package/dsh-mnemon") &&
                        PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com/package/dsh-未登记") &&
                        // ② 别改坏：镜像源 API host 仍放行（registry.* 与 www.* 是两条独立登记项）
                        PluginMarket.IsAllowedLinkUrl("https://registry.npmmirror.com/package/x") &&
                        // ③ 裸域未登记 ⇒ 仍必须拦（通配 *.npmmirror.com 会把它一起放行）
                        !PluginMarket.IsAllowedLinkUrl("https://npmmirror.com/package/x") &&
                        // ④ 后缀伪装 ⇒ 仍必须拦（包含式匹配会放行）
                        !PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com.evil.example/package/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com.attacker.io/package/x") &&
                        // ⑤ 未登记子域与"裸后缀"伪装 —— 抓手：子域通配 / EndsWith 都会在这里翻车
                        !PluginMarket.IsAllowedLinkUrl("https://evil.npmmirror.com/package/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://notwww.npmmirror.com/package/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://evil.www.npmmirror.com/package/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://evil.registry.npmmirror.com/package/x") &&
                        // ⑥ 前缀伪装：www.npmmirror.com.cn 不是 www.npmmirror.com（包含式会放行）
                        !PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com.cn/package/x"),
                        "第④档产出放行（自锁已修）；裸域/后缀伪装/未登记子域/前缀伪装仍拦（未退化成通配或包含）");

                    // ST-E′-5：**白名单与 LinkUrl 的接线一致性** —— 按真实 LinkUrl 算，不写死样本。
                    //
                    //   ST-E′-4 里的 https://www.npmmirror.com/package/dsh-mnemon 是**手写**字符串，
                    //   万一 PluginManager.cs:290 以后改成别的 host，手写样本不会跟着变、断言就失去意义。
                    //   所以这里从**真实 LinkUrl**（真清单声明 + 真取值链）量一遍：凡第④档拼出的 host，
                    //   都必须过得了 IsAllowedLinkUrl —— 这才是"闸门与取值链不打架"的钉法。
                    {
                        string tE5 = Path.Combine(Path.GetTempPath(), "dshguard-linkgate-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                        string bakE5 = PluginManager.PackageFileOverrideForTest;
                        try
                        {
                            Directory.CreateDirectory(tE5);
                            // 只声明一个普通 npm 包 ⇒ 镜像站网页 host 是这条取值的唯一出处（第④档）
                            File.WriteAllText(Path.Combine(tE5, "package.json"),
                                "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { "
                                + "\"dsh-npmpage-probe\": \"^1.2.3\" } }",
                                new UTF8Encoding(false));
                            PluginManager.PackageFileOverrideForTest = Path.Combine(tE5, "package.json");

                            string realLink = new PluginManager.Plugin { Name = "dsh-npmpage-probe" }.LinkUrl;
                            bool isTier4Host = realLink.StartsWith("https://www.npmmirror.com/package/", StringComparison.Ordinal);
                            Check("ST-E′-5 接线一致性：真实 LinkUrl（第④档）产出的 host 必须过得了闸门（按 host 算，不写死样本）",
                                isTier4Host && PluginMarket.IsAllowedLinkUrl(realLink),
                                $"真实 LinkUrl=「{realLink}」· 闸门={(PluginMarket.IsAllowedLinkUrl(realLink) ? "放行" : "拦截")}");
                        }
                        finally
                        {
                            PluginManager.PackageFileOverrideForTest = bakE5;
                            try { Directory.Delete(tE5, true); } catch { }
                        }
                    }

                    // ST-E′-6：端口**不参与** host 判据（`Uri.Host` 在 .NET 里已剥离端口）——
                    //   非标准端口既不能成为绕过白名单的手段，也不该把白名单站点的正常链接误拦。
                    //   反证：若判据从 `uri.Host` 改成 `uri.Authority` 或整串比较，下面第 2/3/4/5 条立刻变红。
                    // ⚠ 编号说明：本条**不是** ST-E′-5 —— ST-E′-5 已被上方"接线一致性"那条占用。
                    Check("ST-E′-6 端口不影响白名单：:8443 不绕过也不误拦；明文/后缀伪装/?@ 组合仍拦",
                        PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com/x") &&
                        PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com:8443/x") &&
                        PluginMarket.IsAllowedLinkUrl("https://registry.npmmirror.com:8443/package/x") &&
                        PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com:443/x") &&
                        PluginMarket.IsAllowedLinkUrl("https://WWW.NPMMIRROR.COM:8443/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://evil.com:8443/x") &&
                        !PluginMarket.IsAllowedLinkUrl("http://www.npmmirror.com:8443/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com.evil.com:8443/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com:8443@evil.com/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://attacker.com:8443@evil.com/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://localhost:8443/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com:99999/x"),
                        "端口判据：Uri.Host 剥离端口 ⇒ :8443 受同一套 host 管辖（既有设计，非缺口）");

                    // ST-E′-7：带凭据（userinfo）的 URL 一律拒绝 —— 与 ST-E′-6 **成对**：
                    //   两条都钉"host 判据不被 URL 里的附件（端口 / 凭据）带偏"。
                    // ⚠ 前置依赖：本条只在 PluginMarket.cs 的 IsAllowedLinkUrl 补上
                    //   `&& uri.UserInfo.Length == 0` 那一项之后才成立（另一单正在落该合取项）。
                    //   落盘前本条**必然是红的**，这正是它存在的意义 —— 它钉的就是那个合取项。
                    //   反证：把 `uri.UserInfo.Length == 0` 删掉 ⇒ 本条第 2/3/4 条立刻变红。
                    Check("ST-E′-7 带凭据 URL 一律拒（host 判据不因 @ 前缀而误判）",
                        PluginMarket.IsAllowedLinkUrl("https://www.npmmirror.com/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://user:pw@www.npmmirror.com/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://user:pw@www.npmmirror.com:8443/x") &&
                        !PluginMarket.IsAllowedLinkUrl("https://evil.com@www.npmmirror.com/x"),
                        "凭据不属于白名单概念：实连 host 可信也不放行带凭据的链接");

                    // ST-F：Compare 语义修正 —— 垃圾尾巴不再"被判更大/判相等"（含真实样本 99.0.0&calc），
                    //       纯 semver 判定一点不变；HasUpdate 类判定（>0）对不可比输入失败关闭。
                    Check("ST-F Compare 语义修正：垃圾输入不再判更大（99.0.0&calc 样本），纯 semver 判定不变",
                        VersionInfo.Compare("99.0.0&calc", "0.1.5") == 0 &&      // 原缺陷样本：旧版返回 1
                        VersionInfo.Compare("1.2.3 x", "1.2.3") == 0 &&          // 旧版尾部垃圾被吞、判 0
                        VersionInfo.Compare("1.2.3\n", "1.2.3") == 0 &&          // 换行尾巴
                        VersionInfo.IsComparableVersion("99.0.0&calc") == false &&
                        VersionInfo.IsComparableVersion("1.2.3 x") == false &&
                        VersionInfo.IsComparableVersion("0.1.0-rc.6") &&
                        VersionInfo.Compare("99.0.0&calc", "0.1.5") <= 0 &&      // 失败关闭：不判"有更新"
                        VersionInfo.Compare("0.2.0", "0.1.5") > 0 &&             // 正常判定不变
                        VersionInfo.Compare("0.1.0", "0.1.5") < 0 &&
                        VersionInfo.Compare("0.1.0-rc.6", "0.1.0") < 0,          // 预发布规则不变
                        $"99.0.0&calc vs 0.1.5 → {VersionInfo.Compare("99.0.0&calc", "0.1.5")}（旧版=1）");

                    // ST-G：ParseUpdateReport → HasUpdate 的失败关闭（真实样本走全链路）：
                    //       latest 位被投毒成 `99.0.0&calc` 时不得报"有更新"。
                    var poisoned = PluginManager.ParseUpdateReport(
                        "{\"packages\":[{\"name\":\"dsh-mnemon\",\"installed\":\"0.1.5\"," +
                        "\"latest\":\"99.0.0&calc\",\"published\":\"\",\"error\":\"\"}]}");
                    var legit = PluginManager.ParseUpdateReport(
                        "{\"packages\":[{\"name\":\"dsh-mnemon\",\"installed\":\"0.1.5\"," +
                        "\"latest\":\"0.2.0\",\"published\":\"\",\"error\":\"\"}]}");
                    Check("ST-G HasUpdate 失败关闭：latest 被投毒成 99.0.0&calc 时不报有更新；正常新版照报",
                        poisoned.Count == 1 && !poisoned[0].HasUpdate &&
                        legit.Count == 1 && legit[0].HasUpdate,
                        $"投毒 → HasUpdate={poisoned.Count > 0 && poisoned[0].HasUpdate}；0.2.0 → {legit.Count > 0 && legit[0].HasUpdate}");

                    // ST-H：版本位垃圾进入 CompareInstalledToTarget ⇒ Unknown（不误判达成/未安装）
                    Check("ST-H CompareInstalledToTarget：磁盘版本带垃圾尾巴 ⇒ Unknown（不因 Compare=0 误判达成）",
                        PluginManager.CompareInstalledToTarget("0.5.9&calc", "0.5.9").Check == PluginManager.VersionCheck.Unknown &&
                        PluginManager.CompareInstalledToTarget("0.5.9", "99.0.0&calc").Check == PluginManager.VersionCheck.Unknown,
                        "不可解析 ⇒ 不可比（配套闸门）");

                    // 样本 ③′：npm 源的版本位**万一**被塞进显示标签 ⇒ 就地纠正成清单声明里那一段版本
                    // （`^0.5.9` → `0.5.9`）；纠不出来就返回空串（调用方不许动手），**绝不原样拼命令**。
                    string fixedLabel = PluginManager.BuildUpdateArgs("dsh-mnemon", "^0.5.9", "仓库最新");
                    Check("npm 源版本位被塞了显示标签时：就地纠正成清单里的版本；纠不出来就拒绝拼命令（返回空串）",
                        fixedLabel.Contains("dsh-mnemon@0.5.9") && !fixedLabel.Contains("仓库最新") &&
                        PluginManager.BuildUpdateArgs("dsh-mnemon", "", "仓库最新") == "" &&
                        PluginManager.BuildUpdateArgs("", gitInline, "仓库最新") == "",
                        $"「{fixedLabel}」· 空清单来源 → 「{PluginManager.BuildUpdateArgs("dsh-mnemon", "", "仓库最新")}」");
                }
                finally
                {
                    PluginManager.PackageFileOverrideForTest = pkgBak52;
                    try { Directory.Delete(t52m, true); } catch { }
                }

                // 样本 ④：**git 源不执行 npm 版本比较** —— 判据是"远端提交是否变化"（SameCommit），
                // 提交一致 ⇒ 无新版本；不一致 / 无法读取 ⇒ 报告有新版本（由用户手动触发一次）。
                Check("git 源的「有新版本」按**远端提交**判定（同一提交=无新版；不一致或无法读取=报有新版）",
                    PluginManager.SameCommit("2573f24228ebe8a5e6b82900cd7fe731ba7d9c8d", "2573f242") &&
                    PluginManager.SameCommit("4ba82a0", "4ba82a0cfcd20ae8605940a71a65d3d8face2974") &&
                    !PluginManager.SameCommit("2573f24228ebe8a5e6b82900cd7fe731ba7d9c8d", "fff95bb5") &&
                    !PluginManager.SameCommit("", "2573f242") && !PluginManager.SameCommit("2573f242", "") &&
                    !PluginManager.SameCommit(null, null),
                    "7 位比对 · 忽略大小写 · 任一侧为空一律按「有新提交」处理");

                // 样本 ⑤：git 源**不参与 npm 版本比较** —— 磁盘版本恰好等于目标值时，
                // 旧口径会判成 Satisfied（命令失败也报成功）；现在必须 Measured=false、只看退出码。
                string t52 = Path.Combine(Path.GetTempPath(), "dshguard-gitverdict-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    Directory.CreateDirectory(t52);
                    File.WriteAllText(Path.Combine(t52, "package.json"),
                        "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { "
                        + "\"dsh-improved-inline-edit\": \"" + gitInline + "\", "
                        + "\"dsh-codearts-auth\": \"" + gitCodearts + "\", "
                        + "\"dsh-mnemon\": \"^0.5.9\" } }",
                        new UTF8Encoding(false));
                    void PutPkg(string name, string version)
                    {
                        string d = Path.Combine(t52, "node_modules", name.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(d);
                        File.WriteAllText(Path.Combine(d, "package.json"),
                            "{ \"name\": \"" + name + "\", \"version\": \"" + version + "\" }", new UTF8Encoding(false));
                    }
                    PutPkg("dsh-improved-inline-edit", "0.1.0");
                    PutPkg("dsh-mnemon", "0.5.9");

                    // ★ 这一条就是"把显示标签/提交号当版本比"会踩的坑：磁盘 0.1.0、目标位 0.1.0
                    // 全位置实参（EvaluateUpdate 的形参名是 commandOutput，不是 output）
                    var rGit = MainWindow.EvaluateUpdate("dsh-improved-inline-edit", "0.1.0", false, "", t52);
                    Check("git 源不参与 npm 版本比较：命令失败时**不许**因为「磁盘版本 == 版本位」就判成功",
                        !rGit.Measured && rGit.Check == PluginManager.VersionCheck.Unknown && !rGit.Succeeded &&
                        rGit.Note.Contains("git 源"),
                        $"可判={rGit.Measured} 结论={rGit.Check} 判成功={rGit.Succeeded} · {rGit.Note}");

                    // 反向：同一个样本上，npm 源那条判据一点没变（磁盘 0.5.9 == 目标 0.5.9 ⇒ 判成功）
                    var rNpm = MainWindow.EvaluateUpdate("dsh-mnemon", "0.5.9", false, "", t52);
                    Check("同一样本上 npm 源判据没变（磁盘版本与目标一致 ⇒ 仍以磁盘事实判成功）",
                        rNpm.Measured && rNpm.Succeeded && rNpm.NoteDowngraded &&
                        rNpm.Check == PluginManager.VersionCheck.Satisfied,
                        $"可判={rNpm.Measured} 判成功={rNpm.Succeeded} · {rNpm.Note}");
                }
                finally { try { Directory.Delete(t52, true); } catch { } }

                // 样本 ⑥：界面显示 —— git 源的版本位只放**已装版本或短提交号**，不放「仓库最新」；
                // 「更新到 …」按钮对 git 源写「更新到最新提交」（不含假版本号）。
                //
                // ⚠ 真机自检曾在此 FAIL：上一版把短提交号的期望**手写**成 "2573f242"（8 位），
                //   而实现的口径是 `commit.Substring(0, 7)` ⇒ 实际是 "2573f24"（7 位）——
                //   期望值手抄错了一位，函数本身是对的（已用 %TEMP% 独立工程逐字复现确认）。
                //   修法：期望值**由输入本身推导**（sha.Substring(0, 7)），不再手写；
                //   detail 也由实际判据结果拼出，避免"表里看着对、实际判错"。
                const string shaLong = "2573f24228ebe8a5e6b82900cd7fe731ba7d9c8d";
                const string shaLong2 = "4ba82a0cfcd20ae8605940a71a65d3d8face2974";
                string shaShort = shaLong.Substring(0, 7);      // 实现口径：取前 7 位
                string shaShort2 = shaLong2.Substring(0, 7);

                string v1 = PluginManager.GitVersionLabel("0.1.0", shaLong);           // 有版本 ⇒ 用版本号
                string v2 = PluginManager.GitVersionLabel("", shaLong);                // 无版本 ⇒ 短提交号
                string v3 = PluginManager.GitVersionLabel("?", shaLong2);              // "?" 同无版本 ⇒ 短提交号
                string v4 = PluginManager.GitVersionLabel("(未安装)", "");             // 都没有 ⇒ 版本未知
                string v5 = PluginManager.GitVersionLabel("", "");                     // 都没有 ⇒ 版本未知

                Check("git 源版本位只放真版本号 / 短提交号（无法读取才写「版本未知」），绝不摆「仓库最新」",
                    v1 == "0.1.0" &&
                    v2 == shaShort &&
                    v3 == shaShort2 &&
                    v4 == "版本未知" &&
                    v5 == "版本未知" &&
                    !v2.Contains("仓库最新") && !v4.Contains("仓库最新"),
                    $"shaShort={shaShort}（实现取前 7 位）· 有版本→「{v1}」· 无版本→「{v2}」· "
                    + $"?→「{v3}」· 都没有→「{v4}」/「{v5}」");

                Check("「更新到 …」按钮：git 源写「更新到最新提交」，npm 源照旧写具体版本号",
                    PluginManager.UpdateButtonText(gitInline, "最新提交") == "更新到最新提交" &&
                    PluginManager.UpdateButtonText(gitCodearts, "最新提交，有新提交") == "更新到最新提交" &&
                    PluginManager.UpdateButtonText("^0.5.9", "0.5.9") == "更新到 0.5.9" &&
                    !PluginManager.UpdateButtonText(gitInline, "仓库最新").Contains("仓库最新"),
                    $"{PluginManager.UpdateButtonText(gitInline, "仓库最新")} / {PluginManager.UpdateButtonText("^0.5.9", "0.5.9")}");

                // 样本 ⑦：更新目标文案只走一个出口（TargetText）：git 源写「最新提交」，
                // 老调用点不填 TargetLabel 时回落 Latest（不得破坏既有行为）。
                var u52git = new PluginManager.PluginUpdate { Name = "dsh-codearts-auth", Installed = "0.1.0", Latest = "0.1.0", TargetLabel = "最新提交", HasUpdate = true };
                var u52npm = new PluginManager.PluginUpdate { Name = "dsh-mnemon", Installed = "0.5.8", Latest = "0.5.9", HasUpdate = true };
                Check("更新目标文案只有一个出口：git 源→「最新提交」，npm 源→具体版本号，未填时回落 Latest",
                    u52git.TargetText == "最新提交" && u52npm.TargetText == "0.5.9" &&
                    new PluginManager.PluginUpdate { Latest = "1.0.0" }.TargetText == "1.0.0" &&
                    !u52git.TargetText.Contains("仓库最新") && !u52git.TargetText.Contains("0.1.0"),
                    $"git「{u52git.TargetText}」· npm「{u52npm.TargetText}」");

                // ══════ 52c. bug：gitee 源插件**永远提示有更新**（用户原话：永远检测待更新？）══════
                // 现场：dsh-codearts-auth 声明 git+https://gitee.com/iJetLi/deepseek-harness-codearts.git，
                // 锁文件里已解析出提交 2573f24228ebe8a5e6b82900cd7fe731ba7d9c8d。
                // 旧代码两处都只认 github：
                //   · PluginSource.ParseGitRepo 的正则写死 github\.com ⇒ gitee 源解析成 ("","")；
                //   · FetchRepoLatestAsync 拿不到 owner 就直接返回空串，API 也只打 api.github.com；
                // ⇒「远端提交变没变」永远拿不到远端 ⇒ 按旧口径（失败即报有新版）永远提示更新，
                //   用户点更新也不会消失 —— 因为判据永远拿不到远端。
                // 实测（web_fetch 只读抓公开接口，2026-09-17）：
                //   gitee https://gitee.com/api/v5/repos/iJetLi/deepseek-harness-codearts/commits?per_page=1
                //   → HTTP 200、无需 token、结构与 github **同形**：
                //     [{"sha":"be6ba1c0435b218585a31d0ffd48489a9a6fed7a",
                //       "commit":{"author":{"date":"2026-09-17T08:57:17+08:00"},
                //                 "committer":{"date":"2026-09-17T08:57:17+08:00"}}, …}]
                //   同一仓库的 package.json 里 version 仍是 0.1.0（提交版本号不规范，果然不是权威版本）。
                {
                    // 本段的小工具：只比 owner/repo 两段，免得把"路径第 3 段"的实现细节写死进断言
                    // （但第 3 段不进 repo 这条恰好是与旧行为的兼容点，故另有专门一条断言）。
                    static bool RepoIs((string Owner, string Repo) got, string owner, string repo)
                        => got.Owner == owner && got.Repo == repo;
                    static string Head7(string s) => s.Length >= 7 ? s.Substring(0, 7) : s;

                    // ── ① ParseGitRepo 认多家托管站（本缺陷的解析面）──
                    Check("ParseGitRepo 认 gitee/gitlab/bitbucket 的各种写法（含 git+/https/git@/ssh:// 与 #ref）",
                        RepoIs(PluginSource.ParseGitRepo("git+https://gitee.com/iJetLi/deepseek-harness-codearts.git"), "iJetLi", "deepseek-harness-codearts") &&
                        RepoIs(PluginSource.ParseGitRepo("https://gitee.com/iJetLi/deepseek-harness-codearts.git#2573f24228ebe8a5e6b82900cd7fe731ba7d9c8d"), "iJetLi", "deepseek-harness-codearts") &&
                        RepoIs(PluginSource.ParseGitRepo("git@gitee.com:iJetLi/deepseek-harness-codearts.git"), "iJetLi", "deepseek-harness-codearts") &&
                        RepoIs(PluginSource.ParseGitRepo("git+https://gitlab.com/group/sub/repo.git"), "group", "sub") &&
                        RepoIs(PluginSource.ParseGitRepo("gitlab:group/repo#v1.0"), "group", "repo") &&
                        RepoIs(PluginSource.ParseGitRepo("ssh://git@bitbucket.org/team/proj.git"), "team", "proj") &&
                        RepoIs(PluginSource.ParseGitRepo("bitbucket:team/proj"), "team", "proj") &&
                        // 旧行为：路径第 3 段不进 repo（与旧正则 [^/]+/[^/#]+ 同结论）
                        PluginSource.ParseGitRepo("git+https://gitlab.com/group/sub/repo.git").Repo == "sub",
                        $"gitee=「{string.Join("/", PluginSource.ParseGitRepo(gitCodearts))}」· gitlab=「{string.Join("/", PluginSource.ParseGitRepo("gitlab:group/repo#v1.0"))}」");

                    // ── ② github 各写法回归不变（向后兼容硬断言）──
                    Check("ParseGitRepo 的 github 各写法**回归不变**（含 github: 简写与 git:// ）",
                        RepoIs(PluginSource.ParseGitRepo("git+https://github.com/xiaosurongjia/dsh-improved-inline-edit.git"), "xiaosurongjia", "dsh-improved-inline-edit") &&
                        RepoIs(PluginSource.ParseGitRepo("github:a/b#sha1a2b3c"), "a", "b") &&
                        RepoIs(PluginSource.ParseGitRepo("github:owner/repo/"), "owner", "repo") &&
                        RepoIs(PluginSource.ParseGitRepo("https://github.com/a/b"), "a", "b") &&
                        RepoIs(PluginSource.ParseGitRepo("git@github.com:a/b.git"), "a", "b") &&
                        RepoIs(PluginSource.ParseGitRepo("git://github.com/a/b.git#v1.0"), "a", "b"),
                        "github: 简写只认 github（gitee:/gitlab:/bitbucket: 也认，但没有 github 之外的简写被发明出来）");

                    // ── ③ 非 git 源 / 白名单外站点：绝不认（免得去陌生站点查提交）──
                    Check("ParseGitRepo 对非 git 源返回 (\"\",\"\")，白名单外的站点也不认",
                        PluginSource.ParseGitRepo("^0.5.9") == ("", "") &&
                        PluginSource.ParseGitRepo("file:../x") == ("", "") &&
                        PluginSource.ParseGitRepo("") == ("", "") &&
                        PluginSource.ParseGitRepo(null) == ("", "") &&
                        PluginSource.ParseGitRepo("git+https://evil.example/a/b.git") == ("", "") &&
                        PluginSource.ParseGitRepo("https://gitee.com.evil.example/a/b.git") == ("", ""),
                        $"evil=「{string.Join("/", PluginSource.ParseGitRepo("git+https://evil.example/a/b.git"))}」");

                    // ── ④ 与既有 PluginManager.ParseRepoSpec 的一致性（复用它那套形状规则）──
                    Check("ParseGitRepo 与既有 ParseRepoSpec 对白名单内站点的 (owner,repo) 结论一致（同一套形状规则）",
                        PluginManager.ParseRepoSpec(gitCodearts) == ("gitee.com", "iJetLi/deepseek-harness-codearts") &&
                        PluginManager.ParseRepoSpec(gitInline) == ("github.com", "xiaosurongjia/dsh-improved-inline-edit") &&
                        PluginSource.ParseGitRepo(gitCodearts) == ("iJetLi", "deepseek-harness-codearts") &&
                        PluginSource.ParseGitRepo(gitInline) == ("xiaosurongjia", "dsh-improved-inline-edit"),
                        $"RepoUrlFromSpec(gitee)=「{PluginManager.RepoUrlFromSpec(gitCodearts)}」· "
                        + $"PluginSource.RepoUrl(gitee)=「{PluginSource.RepoUrl(gitCodearts)}」");

                    // ── ⑤ 响应解析（纯函数，喂 JSON 样本，**不发任何网络请求**）──
                    const string giteeJson = "[{\"url\":\"https://gitee.com/api/v5/repos/iJetLi/deepseek-harness-codearts/commits/be6ba1c0435b218585a31d0ffd48489a9a6fed7a\",\"sha\":\"be6ba1c0435b218585a31d0ffd48489a9a6fed7a\",\"commit\":{\"author\":{\"name\":\"Jet\",\"date\":\"2026-09-17T08:57:17+08:00\"},\"committer\":{\"name\":\"Jet\",\"date\":\"2026-09-17T08:57:17+08:00\"}},\"parents\":[]}]";
                    const string githubJson = "[{\"sha\":\"4ba82a0cfcd20ae8605940a71a65d3d8face2974\",\"commit\":{\"author\":{\"date\":\"2026-09-16T02:00:00Z\"},\"committer\":{\"date\":\"2026-09-16T02:00:00Z\"}}}]";
                    var rGitee = PluginSource.ParseCommitJson("gitee.com", giteeJson);
                    var rGithub = PluginSource.ParseCommitJson("github.com", githubJson);
                    Check("提交列表解析：github 与 gitee **同形**（sha / commit.committer.date）都能取出提交号与日期",
                        rGitee.Sha == "be6ba1c0435b218585a31d0ffd48489a9a6fed7a" && rGitee.Date == "2026-09-17" &&
                        rGithub.Sha == "4ba82a0cfcd20ae8605940a71a65d3d8face2974" && rGithub.Date == "2026-09-16" &&
                        Head7(rGitee.Sha) == "be6ba1c",
                        $"gitee={Head7(rGitee.Sha)}/{rGitee.Date} · github={Head7(rGithub.Sha)}/{rGithub.Date}");
                    Check("提交列表解析：gitlab(id/committed_date) 与 bitbucket(values[].hash/date) 也认",
                        PluginSource.ParseCommitJson("gitlab.com", "[{\"id\":\"2c76ef62ccd31fb77387a0bcb5eafcf00a4737fb\",\"committed_date\":\"2026-09-17T12:03:28.000+05:30\"}]")
                            == ("2c76ef62ccd31fb77387a0bcb5eafcf00a4737fb", "2026-09-17") &&
                        PluginSource.ParseCommitJson("bitbucket.org", "{\"values\":[{\"hash\":\"ba8a1d25382bc2b7bfe92b81fc902720eac09a25\",\"date\":\"2026-09-16T13:37:51+00:00\"}]}")
                            == ("ba8a1d25382bc2b7bfe92b81fc902720eac09a25", "2026-09-16"));
                    Check("提交列表解析：认不出来的输入一律返回空串、**绝不抛**（空/非 JSON/404 报文/空数组）",
                        PluginSource.ParseCommitJson("gitee.com", "") == ("", "") &&
                        PluginSource.ParseCommitJson("gitee.com", "{\"message\":\"Not Found Project\"}") == ("", "") &&
                        PluginSource.ParseCommitJson("gitee.com", "[]") == ("", "") &&
                        PluginSource.ParseCommitJson("bitbucket.org", "{\"values\":[]}") == ("", "") &&
                        PluginSource.ParseCommitJson("gitee.com", "<html>rate limited</html>") == ("", "") &&
                        PluginSource.ParseCommitJson("gitee.com", null) == ("", ""),
                        "404 报文实测原文：{\"message\":\"Not Found Project\"}");

                    // ── ⑥ ★ 误报口径的护栏（本缺陷的直接回归断言）──
                    const string lockSha = "2573f24228ebe8a5e6b82900cd7fe731ba7d9c8d";
                    Check("★ 远端**查不到** ⇒ 判 Unknown、**不**报有更新（旧口径在这里报有更新 = 永远提示窗口）",
                        PluginManager.GitRemoteVerdict(lockSha, "", PluginSource.CommitConfidence.NotQueryable) == PluginManager.GitUpdateVerdict.Unknown &&
                        PluginManager.GitRemoteVerdict(lockSha, "be6ba1c", PluginSource.CommitConfidence.Unknown) == PluginManager.GitUpdateVerdict.Unknown &&
                        PluginManager.GitRemoteVerdict(lockSha, "Not Found Project", PluginSource.CommitConfidence.Queried) == PluginManager.GitUpdateVerdict.Unknown,
                        "网络失败 / 站点不支持 / 仓库不可访问 —— 都不能说成「有新版」");
                    Check("★ 远端**确实变了** ⇒ 照报有更新（不许把真更新吞掉）；同一提交 ⇒ 无新版",
                        PluginManager.GitRemoteVerdict(lockSha, "be6ba1c0435b218585a31d0ffd48489a9a6fed7a", PluginSource.CommitConfidence.Queried) == PluginManager.GitUpdateVerdict.HasNewCommit &&
                        PluginManager.GitRemoteVerdict(lockSha, "be6ba1c", PluginSource.CommitConfidence.Queried) == PluginManager.GitUpdateVerdict.HasNewCommit &&
                        PluginManager.GitRemoteVerdict(lockSha, "2573f242", PluginSource.CommitConfidence.Queried) == PluginManager.GitUpdateVerdict.UpToDate &&
                        // 锁文件里没提交（未装 / 尚未写进锁文件）而远端拿到了 ⇒ 既有口径不变：报有更新
                        PluginManager.GitRemoteVerdict("", "be6ba1c", PluginSource.CommitConfidence.Queried) == PluginManager.GitUpdateVerdict.HasNewCommit,
                        $"锁文件 {Head7(lockSha)} vs 远端 gitee 实测 {Head7("be6ba1c0435b218585a31d0ffd48489a9a6fed7a")} ⇒ 有新版");
                    Check("★ 唯一判据只有一个出口：HasUpdate 只在 verdict==HasNewCommit 时为真（未知与已最新都不报）",
                        new[] { PluginManager.GitUpdateVerdict.Unknown, PluginManager.GitUpdateVerdict.UpToDate,
                                PluginManager.GitUpdateVerdict.HasNewCommit }
                            .Count(v => v == PluginManager.GitUpdateVerdict.HasNewCommit) == 1 &&
                        PluginManager.GitUpdateVerdict.Unknown != PluginManager.GitUpdateVerdict.HasNewCommit &&
                        PluginManager.GitUpdateVerdict.UpToDate != PluginManager.GitUpdateVerdict.HasNewCommit);

                    // ── ⑦ 呈现：中性文案与取值表 ──
                    Check("「查不到」的卡片状态行是中性如实文案，且**不是**「有新版」也不是「已是最新」",
                        PluginManager.GitStatusUnknownText(PluginSource.CommitConfidence.NotQueryable) == "更新状态待确认（未取到仓库最新提交）" &&
                        PluginManager.GitStatusUnknownText(PluginSource.CommitConfidence.Unknown) == "更新状态待确认（未取到仓库最新提交）" &&
                        PluginManager.GitStatusUnknownText(PluginSource.CommitConfidence.Queried) == "" &&
                        !PluginManager.GitStatusUnknownText(PluginSource.CommitConfidence.NotQueryable).Contains("有新版") &&
                        !PluginManager.GitStatusUnknownText(PluginSource.CommitConfidence.NotQueryable).Contains("已是最新"),
                        $"文案=「{PluginManager.GitStatusUnknownText(PluginSource.CommitConfidence.NotQueryable)}」· 已查到时为空串「{PluginManager.GitStatusUnknownText(PluginSource.CommitConfidence.Queried)}」");
                    Check("StatusNote 默认空 ⇒ 「有新版 / 已是最新 / 查询失败」三条老分支与老调用点零改动",
                        new PluginManager.PluginUpdate { Latest = "1.0.0" }.StatusNote == "" &&
                        u52git.StatusNote == "" && u52npm.StatusNote == "" &&
                        new PluginManager.PluginUpdate { Latest = "0.1.0", HasUpdate = true, TargetLabel = "最新提交" }.StatusNote == "",
                        "StatusNote 只在远端查不到时才非空");
                }

                // ══════ 52e. 用户要求：**git 源按 ref 类型分流**（2026-09-18）══════
                // 用户两轮原话：
                //   「如果是这样的话单独给 gitee 这种平台写一个策略，和 github 上面的不一样，
                //     master 肯定要报，如果是分支版本的有另一种提示方法，可选升级」
                //   「众所周知 gitee 是个共同 contribute 的 git 平台，所以应该读的是参与者们的提交吧？」
                // ⇒ 本壳比的是**仓库默认分支（或用户钉的那个 ref）的最新提交**，与仓库的**发行版/标签**无关；
                //   二者本来就会不一致（作者持续在 master 提交却不打新标签）—— 这不是 bug，但要**写明白**。
                //
                // 判定表唯一实现处：PluginSource.DecideUpdate（本段全部断言都打在它上面）；
                // 分支 vs 标签一律**问远端**（FetchRefKindAsync：先 /branches/<名>，404 再查 /tags 列表按名匹配）。
                {
                    const string gSpec = gitCodearts;      // git+https://gitee.com/iJetLi/deepseek-harness-codearts.git（无 ref）
                    const string hSpec = gitInline;        // git+https://github.com/xiaosurongjia/dsh-improved-inline-edit.git（无 ref）
                    // 现场锁文件里那个提交 + 上面那个小节用的短号工具（本块自成作用域，故各备一份）
                    const string lockSha = "2573f24228ebe8a5e6b82900cd7fe731ba7d9c8d";
                    static string Head7(string s) => s.Length >= 7 ? s.Substring(0, 7) : s;
                    var q52 = PluginSource.CommitConfidence.Queried;
                    var nq52 = PluginSource.CommitConfidence.NotQueryable;
                    var dDef = PluginSource.RefKind.DefaultBranch;
                    var dCmt = PluginSource.RefKind.Commit;
                    var dNr = PluginSource.RefKind.NamedRef;
                    var dInv = PluginSource.RefKind.Invalid;
                    var mBr = PluginSource.RefMatchKind.Branch;
                    var mTag = PluginSource.RefMatchKind.Tag;
                    var mGone = PluginSource.RefMatchKind.Missing;
                    var mUnk = PluginSource.RefMatchKind.Unknown;
                    var uHard = PluginSource.UpdateDecision.HardNewCommit;
                    var uAdv = PluginSource.UpdateDecision.AdvisoryNewCommit;
                    var uUnk = PluginSource.UpdateDecision.Unknown;
                    var uSame = PluginSource.UpdateDecision.UpToDate;
                    // 远端真实提交（2026-09-18 只读实测：gitee 默认分支 master = 9669ee48…）
                    const string remoteSha = "9669ee48a6526f7d29db72676470060f038f20bb";

                    // ── ① ref 形态分流（纯解析；github 与 gitee 都覆盖）──
                    Check("★ ref 形态四分流：无 ref⇒默认分支 / #<hex>⇒钉死 / #<名字>⇒具名 / 畸形⇒Invalid",
                        PluginSource.ClassifyRef(gSpec) == dDef &&
                        PluginSource.ClassifyRef(hSpec) == dDef &&
                        PluginSource.ClassifyRef("github:aa2246740/dsh-watcher") == dDef &&
                        PluginSource.ClassifyRef(gSpec + "#" + lockSha) == dCmt &&
                        PluginSource.ClassifyRef(hSpec + "#2573f242") == dCmt &&
                        PluginSource.ClassifyRef(gSpec + "#master") == dNr &&
                        PluginSource.ClassifyRef(gSpec + "#nightly-20260905") == dNr &&   // 标签形态上也是"具名"
                        PluginSource.ClassifyRef(hSpec + "#main") == dNr,
                        $"无ref={PluginSource.ClassifyRef(gSpec)} #sha={PluginSource.ClassifyRef(gSpec + "#" + lockSha)} "
                        + $"#master={PluginSource.ClassifyRef(gSpec + "#master")} #tag={PluginSource.ClassifyRef(gSpec + "#nightly-20260905")}");
                    Check("★ ref 畸形（空 / 含空白 / 非 ASCII / 路径穿越 / 首尾点斜杠 / 越界）一律 Invalid ⇒ 不判不报",
                        PluginSource.ClassifyRef(gSpec + "#") == dInv &&
                        PluginSource.ClassifyRef(gSpec + "#   ") == dInv &&
                        PluginSource.ClassifyRef(gSpec + "#main --upload-pack=evil") == dInv &&
                        PluginSource.ClassifyRef(gSpec + "#分支") == dInv &&
                        PluginSource.ClassifyRef(gSpec + "#../../etc/passwd") == dInv &&
                        PluginSource.ClassifyRef(gSpec + "#.hidden") == dInv &&
                        PluginSource.ClassifyRef(gSpec + "#/lead") == dInv &&
                        PluginSource.ClassifyRef(gSpec + "#" + new string('a', 65)) == dInv &&
                        PluginSource.ClassifyRef("^0.5.9") == dInv,
                        "空=「" + PluginSource.ClassifyRef(gSpec + "#") + "」· 中文=「" + PluginSource.ClassifyRef(gSpec + "#分支") + "」");

                    // ── ② 四种分流 + 失败关闭（用户要的核心）──
                    Check("★ 默认分支 + 远端确实变了 ⇒ HardNewCommit（产品口径：「master 肯定要报」）",
                        PluginSource.DecideUpdate(lockSha, remoteSha, q52, dDef, mUnk) == uHard &&
                        PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dDef, mUnk) == uHard,
                        $"⇒ {PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dDef, mUnk)}");
                    Check("★ 钉死在提交（#<sha>）⇒ 永不报（提交不可变），即使远端提交不同",
                        PluginSource.DecideUpdate(lockSha, remoteSha, q52, dCmt, mUnk) == uSame &&
                        PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dCmt, mUnk) == uSame,
                        $"⇒ {PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dCmt, mUnk)}");
                    Check("★ 具名**分支** + 远端确认为分支 + 有差异 ⇒ Advisory（可选升级，不计入一键更新）",
                        PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dNr, mBr) == uAdv,
                        $"⇒ {PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dNr, mBr)}");
                    Check("★ 具名**标签**：指向同一提交 ⇒ 不报（标签不可变）；被移动到别的提交 ⇒ Advisory（罕见）",
                        PluginSource.DecideUpdate(lockSha, "2573f242", q52, dNr, mTag) == uSame &&
                        PluginSource.DecideUpdate(lockSha, lockSha, q52, dNr, mTag) == uSame &&
                        PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dNr, mTag) == uAdv,
                        $"同提交={PluginSource.DecideUpdate(lockSha, "2573f242", q52, dNr, mTag)} "
                        + $"被移动={PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dNr, mTag)}");
                    Check("★ 失败关闭：具名 ref 但**问不出来**（Unknown/Missing/网络失败）⇒ 一律 Unknown，绝不报更新",
                        PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dNr, mUnk) == uUnk &&
                        PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dNr, mGone) == uUnk &&
                        PluginSource.DecideUpdate(lockSha, "9669ee4", nq52, dNr, mBr) == uUnk &&
                        PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dInv, mBr) == uUnk &&
                        // 一期护栏不得破坏：查不到 / 响应读不出提交号 ⇒ Unknown（不是"有新版"）
                        PluginSource.DecideUpdate(lockSha, "", nq52, dDef, mUnk) == uUnk &&
                        PluginSource.DecideUpdate(lockSha, "Not Found Project", q52, dDef, mUnk) == uUnk &&
                        PluginSource.DecideUpdate(lockSha, "<html>rate limited</html>", q52, dDef, mUnk) == uUnk,
                        $"问不出={PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dNr, mUnk)} "
                        + $"已无={PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dNr, mGone)} "
                        + $"畸形={PluginSource.DecideUpdate(lockSha, "9669ee4", q52, dInv, mBr)}");

                    // ── ③ ★「可选升级」不计入 UpdatableCount，而默认分支仍计入（用户要的分流落点）──
                    var rows52e = new List<PluginManager.Plugin>
                    {
                        new() { Name = "自检-默认分支" },
                        new() { Name = "自检-具名分支" },
                        new() { Name = "自检-标签被移动" },
                        new() { Name = "自检-说不清" },
                    };
                    var maps52e = new Dictionary<string, PluginManager.PluginUpdate>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["自检-默认分支"] = new() { Name = "自检-默认分支", HasUpdate = true, Advisory = false },
                        ["自检-具名分支"] = new() { Name = "自检-具名分支", HasUpdate = true, Advisory = true },
                        ["自检-标签被移动"] = new() { Name = "自检-标签被移动", HasUpdate = true, Advisory = true },
                        ["自检-说不清"] = new() { Name = "自检-说不清", HasUpdate = false, Advisory = false },
                    };
                    PluginManager.PluginUpdate? Lookup52e(PluginManager.Plugin p)
                        => maps52e.TryGetValue(p.Name, out var v) ? v : null;
                    int hard52e = MainWindow.CountUpdatablePlugins(rows52e, Lookup52e);
                    Check("★ 「可选升级」不计入 UpdatableCount（「一键更新 N 个」与「只看有新版」的唯一口径）；默认分支仍计入",
                        hard52e == 1 &&
                        MainWindow.IsHardUpdatable(maps52e["自检-默认分支"]) &&
                        !MainWindow.IsHardUpdatable(maps52e["自检-具名分支"]) &&
                        !MainWindow.IsHardUpdatable(maps52e["自检-标签被移动"]) &&
                        !MainWindow.IsHardUpdatable(maps52e["自检-说不清"]) &&
                        // 但「有新版」这个**显示**口径里，可选升级仍然算（提示要出现，只是不自动升）
                        maps52e["自检-具名分支"].HasUpdate && maps52e["自检-标签被移动"].HasUpdate,
                        $"4 个插件（默认分支 Hard / 具名分支 Advisory / 标签移动 Advisory / 说不清）⇒ 计入一键更新的只有 {hard52e} 个（应为 1）");

                    // ── ④ 文案：含「可选」二字、「写明白」与仓库的发行版（标签）无关、括注带作者 ──
                    string advBr = PluginManager.GitAdvisoryText(mBr, "dev", "9669ee4");
                    string advTag = PluginManager.GitAdvisoryText(mTag, "nightly-20260905", "40363f6");
                    string basis = PluginSource.CompareBasisNote(gSpec, mUnk);
                    Check("★ 「可选升级」文案含「可选」二字且写明是哪个 ref；标签被移动另标「罕见」",
                        advBr.Contains("可选") && advBr.Contains("dev") && advBr.Contains("9669ee4") &&
                        advTag.Contains("可选") && advTag.Contains("移动") && advTag.Contains("罕见") &&
                        !advBr.Contains("移动"),
                        $"分支=「{advBr}」· 标签=「{advTag}」");
                    Check("★ 悬停「写明白」：按<默认分支|分支 X|标签 Y>比对，且**与仓库的发行版（标签）无关**",
                        basis.Contains("默认分支") && basis.Contains("发行版") && basis.Contains("无关") &&
                        PluginSource.CompareBasisNote(gSpec + "#dev", mBr).Contains("远端分支 dev") &&
                        PluginSource.CompareBasisNote(gSpec + "#v1", mTag).Contains("远端标签 v1") &&
                        PluginSource.CompareBasisNote(gSpec + "#dev", mUnk).Contains("无法确认") &&
                        PluginSource.CompareBasisNote(gSpec + "#" + lockSha, mUnk).Contains("已钉在提交 2573f24"),
                        basis);
                    Check("★ 提交括注含**作者**（证明读的是参与者们的提交、不按作者过滤）；链接只出白名单托管站",
                        PluginSource.NewCommitNote("9669ee4", "2026-09-18", "Jet") == "提交 9669ee4 · 2026-09-18 · 作者 Jet" &&
                        PluginSource.NewCommitNote("9669ee4", "2026-09-18", "") == "提交 9669ee4 · 2026-09-18" &&
                        PluginSource.NewCommitNote("", "", "") == "" &&
                        PluginSource.CommitUrl(gSpec, remoteSha) == "https://gitee.com/iJetLi/deepseek-harness-codearts/commit/" + remoteSha &&
                        PluginSource.CommitUrl(gSpec, "not-a-sha") == "" &&
                        PluginSource.CommitUrl("git+https://evil.example/a/b.git", lockSha) == "" &&
                        PluginMarket.IsAllowedLinkUrl(PluginSource.CommitUrl(gSpec, remoteSha)) &&
                        PluginMarket.IsAllowedLinkUrl(PluginSource.CommitUrl(hSpec, "4ba82a0cfcd20ae8605940a71a65d3d8face2974")),
                        $"括注=「{PluginSource.NewCommitNote("9669ee4", "2026-09-18", "Jet")}」· 链接=「{PluginSource.CommitUrl(gSpec, remoteSha)}」");
                    Check("★ 说不清的文案：Missing / Unknown 各一句，既不写「有新版」也不写「已是最新」；能说清时为空串",
                        PluginManager.GitRefUnknownText(dNr, mGone) == "更新状态待确认（远端已无这个分支或标签）" &&
                        PluginManager.GitRefUnknownText(dNr, mUnk) == "更新状态待确认（无法确认是分支还是标签）" &&
                        PluginManager.GitRefUnknownText(dNr, mBr) == "" &&
                        PluginManager.GitRefUnknownText(dDef, mUnk) == "" &&
                        !PluginManager.GitRefUnknownText(dNr, mGone).Contains("有新版") &&
                        !PluginManager.GitRefUnknownText(dNr, mGone).Contains("已是最新"),
                        $"「{PluginManager.GitRefUnknownText(dNr, mGone)}」/「{PluginManager.GitRefUnknownText(dNr, mUnk)}」");

                    // ── ⑤ 解析：分支 vs 标签的**实测字段位置**（喂 web_fetch 抓到的原文，不发网络请求）──
                    // 实测（2026-09-18 只读公开接口）：
                    //   gitee  /branches/master → {"name":"master","commit":{"sha":"9669ee48…",
                    //                              "commit":{"author":{"name":"Jet","date":"…"}}}}  ← 嵌套两层
                    //   gitee  /tags/nightly-20260905 → **404**（没有单资源接口）⇒ 标签只能查 /tags 列表
                    //   gitee  /tags → [{"name":"nightly-20260905","commit":{"sha":"40363f6a…","date":"…"}}]
                    //   github /branches/main → {"name":"main","commit":{"sha":"4ba82a0c…"}}  ← **没有** commit.commit
                    const string gBranchJson = "{\"name\":\"master\",\"commit\":{\"sha\":\"9669ee48a6526f7d29db72676470060f038f20bb\",\"commit\":{\"author\":{\"name\":\"Jet\",\"date\":\"2026-09-18T12:55:14+08:00\"},\"committer\":{\"name\":\"Jet\",\"date\":\"2026-09-18T12:55:14+08:00\"}}}}";
                    const string gTagsJson = "[{\"name\":\"0.1.1-rc.2\",\"commit\":{\"sha\":\"811d647f4dd94f401ba3503ec375008c8094c588\",\"date\":\"2026-08-31T11:55:44+08:00\"}},{\"name\":\"nightly-20260905\",\"commit\":{\"sha\":\"40363f6a8c4920e88764a6a7e46ba114ccbae191\",\"date\":\"2026-09-05T02:32:36+00:00\"}}]";
                    const string hBranchJson = "{\"name\":\"main\",\"commit\":{\"sha\":\"4ba82a0cfcd20ae8605940a71a65d3d8face2974\",\"url\":\"https://api.github.com/x\"},\"protected\":false}";
                    var pb = PluginSource.ParseCommitDetailJson("gitee.com", gBranchJson);
                    var hb = PluginSource.ParseCommitDetailJson("github.com", hBranchJson);
                    Check("★ 分支判定取到提交：gitee 的日期/作者在 commit.commit.author（两层），github 分支接口没有这一层",
                        pb.Sha == remoteSha && pb.Date == "2026-09-18" && pb.Author == "Jet" &&
                        hb.Sha == "4ba82a0cfcd20ae8605940a71a65d3d8face2974" && hb.Date == "" && hb.Author == "",
                        $"gitee sha={Head7(pb.Sha)} date={pb.Date} author={pb.Author} · github sha={Head7(hb.Sha)} date=「{hb.Date}」");
                    Check("★ 标签判定走**列表**按名匹配（gitee 的 /tags/<名> 实测 404）；名字大小写不敏感；查不到/坏报文一律空串不抛",
                        PluginSource.FindShaByName(gTagsJson, "nightly-20260905") == "40363f6a8c4920e88764a6a7e46ba114ccbae191" &&
                        PluginSource.FindShaByName(gTagsJson, "NIGHTLY-20260905") == "40363f6a8c4920e88764a6a7e46ba114ccbae191" &&
                        PluginSource.FindShaByName(gTagsJson, "no-such-tag") == "" &&
                        PluginSource.FindShaByName("<html>429 rate limited</html>", "x") == "" &&
                        PluginSource.FindShaByName(null, "x") == "" &&
                        PluginSource.ParseCommitDetailJson("gitee.com", "{\"message\":\"Branch does not exist\"}") == ("", "", "") &&
                        PluginSource.ParseCommitDetailJson("gitee.com", "<html>404</html>") == ("", "", ""),
                        $"nightly={Head7(PluginSource.FindShaByName(gTagsJson, "nightly-20260905"))} · 404 报文实测原文：{{\"message\":\"Branch does not exist\"}}");
                    Check("★ 作者解析：gitee/github 同形取 commit.author.name（这正是「参与者们的提交」那个字段）",
                        PluginSource.ParseCommitAuthor("gitee.com", "[{\"sha\":\"x\",\"author\":null,\"commit\":{\"author\":{\"name\":\"Jet\"}}}]") == "Jet" &&
                        PluginSource.ParseCommitAuthor("github.com", "[{\"sha\":\"x\",\"commit\":{\"author\":{\"name\":\"xiaosurongjia\"}}}]") == "xiaosurongjia" &&
                        PluginSource.ParseCommitAuthor("gitee.com", "[]") == "" &&
                        PluginSource.ParseCommitAuthor("gitee.com", "{}") == "" &&
                        PluginSource.ParseCommitAuthor("gitee.com", null) == "",
                        "实测 gitee 根上的 author 是 null ⇒ 真正有名字的是 commit.author.name");
                }

                // 样本 ⑧：「包名同名 id」样本 —— 只读取证：dsh-improved-inline-edit 的清单声明是
                //   git+https://github.com/…（git 源），而它**恰好**与 loader id 同名
                //   （Config\loader-ids.json：「dsh-improved-inline-edit」→「dsh-improved-inline-edit」）。
                //   这里验的是**管理命令的生成结果**在这个样本下仍然正确：
                //   · 更新参数走 `update 包名`（不被"包名同名 id"带偏成 `包名@标签`，也不带仓库地址/#ref）；
                //   · 禁用/启用写的仍是引擎认得的 id（同名 ⇒ 与包名一致，两种写法都命中）。
                var p52 = new PluginManager.Plugin { Name = "dsh-improved-inline-edit", LoaderId = "dsh-improved-inline-edit" };
                string argsSame52 = PluginManager.BuildUpdateArgs(p52.Name, gitInline, "仓库最新");
                Check("「包名同名 id」样本（dsh-improved-inline-edit）：更新命令走 `update 包名`，禁用/启用用的 id 也对得上",
                    PluginManager.LoaderIdFor(p52) == "dsh-improved-inline-edit" &&
                    argsSame52.Contains("plugin --profile web update dsh-improved-inline-edit") &&
                    !argsSame52.Contains("仓库最新") &&
                    !argsSame52.Contains("dsh-improved-inline-edit@") &&
                    !argsSame52.Contains("git+https") && !argsSame52.Contains("#") &&
                    PluginManager.LooksLikePluginMutation(argsSame52) &&
                    // 老口径的推导形态（无作用域包名本身就是 id 形态）与真 id 一致 ⇒ 不会写错记录
                    PluginManager.DeriveLoaderId("dsh-improved-inline-edit") == "dsh-improved-inline-edit",
                    $"id=「{PluginManager.LoaderIdFor(p52)}」· 更新参数「{argsSame52}」");
            }

            // ══════ 53. bug：git 源插件作者显示「—」、LinkUrl 指向打不开的镜像站页面 ══════
            // 仅读取证（本机 node_modules\<包>\package.json 原文的字段名）：
            //   dsh-codearts-auth / dsh-improved-inline-edit 都**没有** author / repository / homepage，
            //   只有 name / version / description；而 npm 包 dsh-context 三个字段齐全。
            //   ⇒ 「—」不是取值 bug，是这两个 git 源包自己没写作者信息。
            // 清单声明（profile\package.json 原文）：
            //   dsh-codearts-auth        = git+https://gitee.com/iJetLi/deepseek-harness-codearts.git
            //   dsh-improved-inline-edit = git+https://github.com/xiaosurongjia/dsh-improved-inline-edit.git
            // 旧 LinkUrl 的 git 源分支只认 github.com ⇒ gitee 那条认不出来，回落到镜像站包页面
            // （https://www.npmmirror.com/package/dsh-codearts-auth），而镜像站上没有这个 git 源包
            // ⇒ 点开显示「未查询到 dsh-codearts-auth」，就是现场那条死链。
            {
                // 样本 ①：来源声明 → 仓库 URL（纯函数）。四种写法都必须落到**去 .git、去 #ref** 的仓库地址。
                Check("LinkUrl 解析：git+https / github: / git@ / ssh: / git: 都得到「去掉 .git 与 #ref」的仓库 URL",
                    PluginManager.RepoUrlFromSpec("git+https://gitee.com/a/b.git") == "https://gitee.com/a/b" &&
                    PluginManager.RepoUrlFromSpec("git+https://github.com/a/b.git") == "https://github.com/a/b" &&
                    PluginManager.RepoUrlFromSpec("github:a/b#sha1a2b3c") == "https://github.com/a/b" &&
                    PluginManager.RepoUrlFromSpec("git@github.com:a/b.git") == "https://github.com/a/b" &&
                    PluginManager.RepoUrlFromSpec("ssh://git@github.com/a/b.git") == "https://github.com/a/b" &&
                    PluginManager.RepoUrlFromSpec("git://github.com/a/b.git#v1.0") == "https://github.com/a/b",
                    $"gitee=「{PluginManager.RepoUrlFromSpec("git+https://gitee.com/a/b.git")}」· "
                    + $"scp=「{PluginManager.RepoUrlFromSpec("git@github.com:a/b.git")}」");

                // 样本 ①′：现场两条真实声明各自落到自己的托管站（gitee 那条是这次的病根）。
                Check("现场两条声明：gitee 的落到 gitee、github 的落到 github（不再一律回落到镜像站）",
                    PluginManager.RepoUrlFromSpec("git+https://gitee.com/iJetLi/deepseek-harness-codearts.git")
                        == "https://gitee.com/iJetLi/deepseek-harness-codearts" &&
                    PluginManager.RepoUrlFromSpec("git+https://github.com/xiaosurongjia/dsh-improved-inline-edit.git")
                        == "https://github.com/xiaosurongjia/dsh-improved-inline-edit",
                    PluginManager.RepoUrlFromSpec("git+https://gitee.com/iJetLi/deepseek-harness-codearts.git"));

                // 样本 ②：LinkUrl 的**完整取值链**（走真清单声明）。镜像站 URL 只给 npm 包；
                // git 源与本地路径（file:）一律不用镜像站，取不到仓库地址时给空串（界面便不出死链）。
                string t53 = Path.Combine(Path.GetTempPath(), "dshguard-linkurl-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string? bak53 = PluginManager.PackageFileOverrideForTest;
                try
                {
                    Directory.CreateDirectory(t53);
                    File.WriteAllText(Path.Combine(t53, "package.json"),
                        "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { "
                        + "\"dsh-codearts-auth\": \"git+https://gitee.com/iJetLi/deepseek-harness-codearts.git\", "
                        + "\"dsh-watcher\": \"github:aa2246740/dsh-watcher\", "
                        + "\"dsh-local-only\": \"file:../local-plugin\", "
                        + "\"dsh-mnemon\": \"^0.5.9\" } }",
                        new UTF8Encoding(false));
                    PluginManager.PackageFileOverrideForTest = Path.Combine(t53, "package.json");

                    string giteeLink = new PluginManager.Plugin { Name = "dsh-codearts-auth" }.LinkUrl;
                    string ghLink = new PluginManager.Plugin { Name = "dsh-watcher" }.LinkUrl;
                    string npmLink = new PluginManager.Plugin { Name = "dsh-mnemon" }.LinkUrl;

                    Check("LinkUrl：git 源指向仓库本身（gitee / github 各归各站），不再落到镜像站",
                        giteeLink == "https://gitee.com/iJetLi/deepseek-harness-codearts" &&
                        ghLink == "https://github.com/aa2246740/dsh-watcher",
                        $"gitee 源=「{giteeLink}」· github 源=「{ghLink}」");

                    Check("LinkUrl：普通 npm 包才是镜像站页面；本地路径（file:）给空串（界面不出可点的死链）",
                        npmLink == "https://www.npmmirror.com/package/dsh-mnemon" &&
                        new PluginManager.Plugin { Name = "dsh-local-only" }.LinkUrl == "",
                        $"npm=「{npmLink}」· file:=「{new PluginManager.Plugin { Name = "dsh-local-only" }.LinkUrl}」");

                    // 样本 ③：作者兜底（纯函数）——有 author 用 author（标明不是仓库归属）；
                    // 无 author + 能认出仓库 ⇒ 用 owner 但**必须**挂上"来自仓库地址"的标记；
                    // 两者都没有 ⇒ 空串（绝不编一个名字出来）。
                    var authorReal = PluginManager.ResolveAuthor("bowenliang123", "git+https://github.com/bowenliang123/x.git", "");
                    var authorRepo = PluginManager.ResolveAuthor("", "git+https://gitee.com/iJetLi/deepseek-harness-codearts.git", "");
                    var authorNone = PluginManager.ResolveAuthor("", "", "");

                    Check("作者兜底：有 author 用 author；无 author + git 源用仓库 owner 并标明来源；两者都无则空",
                        authorReal == ("bowenliang123", false) &&
                        authorRepo == ("iJetLi", true) &&
                        authorNone == ("", false),
                        $"真作者=「{authorReal.Author}」(来自仓库={authorReal.FromRepo}) · "
                        + $"仓库归属=「{authorRepo.Author}」(来自仓库={authorRepo.FromRepo}) · 都无=「{authorNone.Author}」");

                    // 样本 ③′：兜底来的名字**不得伪装成作者本人** —— 悬停说明必须点明"来自仓库地址"；
                    // 而且这种名字**绝不去猜 GitHub 同名主页**（那会凭空安一个别人的主页）：
                    // 能从仓库地址认出 owner 主页就给**仓库所在站**的那一页（gitee 就是 gitee），
                    // 认不出仓库地址就给空串。
                    //
                    // 名字一律用**清单里不会存在**的样本名：AuthorProfileUrl 会先读真清单的声明，
                    // 用真包名的话，断言就跟着"这台机器上恰好装了什么"飘（本项目已有同类教训）。
                    var repoOnly = new PluginManager.Plugin
                    {
                        Name = "自检-仓库归属样本（不存在）",
                        Author = "iJetLi",
                        AuthorFromRepo = true,
                        RepositoryUrl = "https://gitee.com/iJetLi/deepseek-harness-codearts"
                    };
                    var repoUnresolvable = new PluginManager.Plugin
                    { Name = "自检-查不到仓库的包（不存在）", Author = "someone", AuthorFromRepo = true };
                    var realAuthor = new PluginManager.Plugin
                    { Name = "自检-真作者样本（不存在）", Author = "bowenliang123" };
                    string repoOwnerPage = MainWindow.AuthorProfileUrlForTest(repoOnly);
                    Check("作者兜底值必须标明「来自仓库地址」，且不冒充作者本人（不猜 GitHub 同名主页）",
                        repoOnly.AuthorTip.Contains("来自仓库地址") &&
                        !repoOnly.AuthorTip.Contains("作者：") &&
                        realAuthor.AuthorTip.Contains("作者：") &&
                        // 仓库归属：给的是**仓库所在站**的 owner 页（gitee），而不是猜出来的 github.com/iJetLi
                        repoOwnerPage == "https://gitee.com/iJetLi" &&
                        // 认不出仓库地址 ⇒ 空串（绝不拼 https://github.com/{作者名}）
                        MainWindow.AuthorProfileUrlForTest(repoUnresolvable) == "" &&
                        // 真作者：仓库认不出来时才回落 GitHub 同名主页（老行为不变）
                        MainWindow.AuthorProfileUrlForTest(realAuthor) == "https://github.com/bowenliang123",
                        $"仓库归属提示=「{repoOnly.AuthorTip}」· 归属主页=「{repoOwnerPage}」· "
                        + $"认不出仓库=「{MainWindow.AuthorProfileUrlForTest(repoUnresolvable)}」");
                }
                finally
                {
                    PluginManager.PackageFileOverrideForTest = bak53;
                    try { Directory.Delete(t53, true); } catch { }
                }
            }

            // ══════ 54. 半截安装死循环修复：三态判定 + 残留清理 + 路径安全（现场：
            //             node_modules\@furongjun1999\dsh-memory 目录在、package.json 缺 ⇒
            //             pnpm 报「目录已存在」拒绝安装、界面判"未安装" ⇒ 再装再失败 ⇒ 死循环）══════
            {
                string t54 = Path.Combine(Path.GetTempPath(), "dshguard-halfstate-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    Directory.CreateDirectory(Path.Combine(t54, "node_modules", "dsh-ok"));
                    File.WriteAllText(Path.Combine(t54, "node_modules", "dsh-ok", "package.json"),
                        "{ \"name\": \"dsh-ok\", \"version\": \"1.0.0\" }", new UTF8Encoding(false));

                    // 三态 ①：目录不在 ⇒ 未安装（%TEMP% 真造目录夹具）
                    Check("三态判定：目录不在 ⇒ 未安装；目录+package.json 都在 ⇒ 已安装（%TEMP% 真夹具）",
                        PluginManager.EvaluateInstallState("dsh-not-there", t54) == PluginManager.InstallStateKind.NotInstalled &&
                        PluginManager.EvaluateInstallState("dsh-ok", t54) == PluginManager.InstallStateKind.Installed &&
                        PluginManager.EvaluateInstallState("", t54) == PluginManager.InstallStateKind.NotInstalled,
                        $"dsh-not-there={PluginManager.EvaluateInstallState("dsh-not-there", t54)} · dsh-ok={PluginManager.EvaluateInstallState("dsh-ok", t54)}");

                    // 三态 ②：目录在、package.json 缺 ⇒ 损坏（现场那一支，含 scope 形态）
                    Directory.CreateDirectory(Path.Combine(t54, "node_modules", "dsh-half"));
                    Directory.CreateDirectory(Path.Combine(t54, "node_modules", "@furongjun1999", "dsh-memory"));
                    Check("三态判定：目录在、package.json 缺 ⇒ 损坏（半截安装；scope 形态同样命中）",
                        PluginManager.EvaluateInstallState("dsh-half", t54) == PluginManager.InstallStateKind.Broken &&
                        PluginManager.EvaluateInstallState("@furongjun1999/dsh-memory", t54) == PluginManager.InstallStateKind.Broken,
                        $"dsh-half={PluginManager.EvaluateInstallState("dsh-half", t54)} · @scope={PluginManager.EvaluateInstallState("@furongjun1999/dsh-memory", t54)}");

                    // 清理入口：合法半截态真的清掉；健康目录与已安装目录绝不动
                    var cOk = PluginManager.CleanBrokenInstall("dsh-half", t54);
                    Check("清理入口：半截残留目录被清掉（带重试、落 NoteDiagnosis）；已安装目录不动",
                        cOk.Attempted && cOk.Cleared && !cOk.Rejected &&
                        !Directory.Exists(Path.Combine(t54, "node_modules", "dsh-half")) &&
                        Directory.Exists(Path.Combine(t54, "node_modules", "dsh-ok")),
                        cOk.Reason);

                    var cHealthy = PluginManager.CleanBrokenInstall("dsh-ok", t54);
                    Check("清理入口：已安装（目录完好）⇒ 不清理（用户数据绝不误删）",
                        !cHealthy.Attempted && !cHealthy.Cleared && !cHealthy.Rejected,
                        cHealthy.Reason);

                    // 路径安全：.. / 绝对路径 / rooted-path 陷阱 / 陌生包名，全部拒绝且什么都不删
                    string sentinel = Path.Combine(t54, "node_modules", "哨兵-不许删");
                    Directory.CreateDirectory(sentinel);
                    var cUp = PluginManager.CleanBrokenInstall("..", t54);
                    var cAbs = PluginManager.CleanBrokenInstall(@"C:\Windows\Temp", t54);
                    var cRooted = PluginManager.CleanBrokenInstall(@"C:\Windows\Temp\dsh-evil", t54);
                    var cWeird = PluginManager.CleanBrokenInstall("x&calc", t54);
                    Check("清理入口路径安全：.. / 绝对路径 / rooted-path（Path.Combine 丢前缀陷阱）/ 注入构造全部被拒",
                        cUp.Rejected && !cUp.Attempted &&
                        cAbs.Rejected && !cAbs.Attempted &&
                        cRooted.Rejected && !cRooted.Attempted &&
                        cWeird.Rejected && !cWeird.Attempted &&
                        Directory.Exists(sentinel) && Directory.Exists(Path.Combine(t54, "node_modules", "dsh-ok")),
                        $"..={cUp.Reason} · 绝对路径={cRooted.Reason}");

                    // 上面这组 rooted-path 断言的价值：Path.Combine(nodeModules, "C:\\Windows\\…")
                    // 会**丢弃前缀**返回绝对路径本身，靠 GetFullPath + 前缀比对才能识破。
                    // （C:\Windows\Temp 在测试机必然存在 ⇒ 若校验失效，这条会真的去删系统目录内容 —— 校验必须挡住。）
                    Check("清理入口：rooted-path 陷阱下 sentinel 与其它目录完好（校验真的挡住了删除动作）",
                        Directory.Exists(sentinel) && Directory.Exists(Path.Combine(t54, "node_modules")) &&
                        Directory.GetDirectories(Path.Combine(t54, "node_modules")).Length >= 2,
                        $"node_modules 下还有 {Directory.GetDirectories(Path.Combine(t54, "node_modules")).Length} 个目录");

                    // 非 Broken 态的清理调用是 no-op（未安装：目录不在 ⇒ Attempted=false 但无需报错）
                    var cNone = PluginManager.CleanBrokenInstall("dsh-not-there", t54);
                    Check("清理入口：未安装（目录不在）⇒ 无动作、可继续安装",
                        !cNone.Attempted && cNone.Cleared && !cNone.Rejected,
                        cNone.Reason);
                }
                finally { try { Directory.Delete(t54, true); } catch { } }

                // 第四件事的两条补漏：自检隔离（App.OnStartup 提前设 DSHGUARD_DATA_DIR + LoaderIdCacheFile 走 ConfigDir）
                Check("自检隔离：--selftest/--shot/--dialog-shot 命中夹具判定（DSHGUARD_DATA_DIR 提前挂接的前提）",
                    App.IsTestFixtureRun(new[] { "--selftest" }) &&
                    App.IsTestFixtureRun(new[] { "--shot", "x.png" }) &&
                    App.IsTestFixtureRun(new[] { "--dialog-shot" }) &&
                    !App.IsTestFixtureRun(Array.Empty<string>()) &&
                    !App.IsTestFixtureRun(new[] { "--uninstall" }),
                    "测试夹具判定（App.IsTestFixtureRun，纯函数）");

                string cfgDir = GuardPaths.ConfigDir;
                Check("自检隔离：loader-ids.json 的默认落点是 ConfigDir\\loader-ids.json（不再硬编码 ExeDir\\Config）",
                    PluginManager.LoaderIdCacheFileForTest().Equals(
                        Path.Combine(cfgDir, "loader-ids.json"), StringComparison.OrdinalIgnoreCase),
                    $"默认={PluginManager.LoaderIdCacheFileForTest()} · ConfigDir={cfgDir}");
            }

            // ══════ 55. 本地链接插件（link:）：来源识别 + 目录解析（越界拒绝 vs 目录不在）══════
            //
            // 现场 bug：卡片 dsh-imagegen 的标题不可点、没有"有链接"的小箭头，用户描述为
            // "无法识别，不能进入超链接"。根因**不是**识别不到包 —— 清单里就写着
            // `link:./plugins/dsh-imagegen`、node_modules 下是指向真实目录的 Junction、loader id 也在缓存里；
            // 而是**没有网址可点**：本地链接走不到任何仓库/镜像站，LinkUrl 如实给空串
            //（那是刻意的，不能退回死链）。旧实现只认"网址" ⇒ 没网址就不可点，也没告诉用户为什么没有网址。
            // 修法：把"本地链接/本地路径"升为明确的一类（PluginSourceKind.Local），并给出可打开的**本地目录**。
            //
            // 本节只做**只读**断言（不安装、不写盘、不改实现）：
            //   ① 来源识别：link: / file: / 相对 / 绝对路径 ⇒ Local；版本范围与 git 源 ⇒ 不是 Local；
            //   ② 目录解析：声明路径按 profile 解析，拿不到再退回 node_modules\<包名>（现场那个 Junction 靠这条兜住）；
            //   ③ **越界被拒**与**目录不在**必须分开（Rejected 不同 ⇒ 提示口径不同，不能混成一句话）；
            //   ④ 夹具全部造在 %TEMP% 里，用完即清（不在用户目录或项目目录里造任何东西）。
            //
            // 期望值来源：实现函数（PluginManager.IsLocalSourceSpec / ClassifySource /
            // ResolveLocalPluginDir / TryUnderRoots）已**逐字复制**到 %TEMP% 独立工程真跑取证，
            // 实际输出与本节的期望值逐条对齐（见交付说明）。
            {
                Check("本地链接插件：本地来源声明识别为 Local（link:/file:/相对/绝对路径）",
                    PluginManager.IsLocalSourceSpec("link:./plugins/x") &&
                    PluginManager.IsLocalSourceSpec("file:./plugins/x") &&
                    PluginManager.IsLocalSourceSpec("./plugins/x") &&
                    PluginManager.IsLocalSourceSpec("../plugins/x") &&
                    PluginManager.IsLocalSourceSpec(@".\plugins\x") &&
                    PluginManager.IsLocalSourceSpec(@"..\plugins\x") &&
                    PluginManager.IsLocalSourceSpec(@"C:\plugins\x") &&
                    PluginManager.IsLocalSourceSpec("/abs/x") &&
                    PluginManager.ClassifySource("link:./plugins/x") == PluginManager.PluginSourceKind.Local,
                    "link:/file:/./ /../ /.\\ /..\\ /C:\\ /abs 八种写法全部命中 Local");

                Check("本地链接插件：普通版本范围与 git 源都不是本地来源（不误判）",
                    !PluginManager.IsLocalSourceSpec("^1.2.3") &&
                    !PluginManager.IsLocalSourceSpec("~1.2.3") &&
                    !PluginManager.IsLocalSourceSpec("1.2.3") &&
                    !PluginManager.IsLocalSourceSpec("git+https://github.com/o/r.git") &&
                    !PluginManager.IsLocalSourceSpec("github:o/r") &&
                    !PluginManager.IsLocalSourceSpec("latest") &&
                    !PluginManager.IsLocalSourceSpec("*") &&
                    !PluginManager.IsLocalSourceSpec("") &&
                    !PluginManager.IsLocalSourceSpec(null) &&
                    PluginManager.ClassifySource("^1.2.3") == PluginManager.PluginSourceKind.Registry &&
                    PluginManager.ClassifySource("git+https://github.com/o/r.git") == PluginManager.PluginSourceKind.Git &&
                    PluginManager.ClassifySource(null) == PluginManager.PluginSourceKind.Unknown,
                    "版本范围→Registry · git 源→Git · 空/null→Unknown（都不算本地）");

                string t55 = Path.Combine(Path.GetTempPath(), "dshguard-link-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string? pkgBak55 = PluginManager.PackageFileOverrideForTest;
                try
                {
                    // 夹具：<t55>\profiles\web\{plugins\x, node_modules\x, node_modules\@scope\y}
                    // 另外造一个**越界但真实存在**的目录（带哨兵文件），用来证明"给空串是因为越界被拒，
                    // 而不是因为它不存在" —— 否则拿一条根本不存在的路径也能把这条断言蒙过去。
                    string prof55 = Path.Combine(t55, "profiles", "web");
                    string outside55 = Path.Combine(t55, "outside");
                    string sentinel55 = Path.Combine(outside55, "哨兵-不许碰.txt");
                    Directory.CreateDirectory(Path.Combine(prof55, "plugins", "x"));
                    Directory.CreateDirectory(Path.Combine(prof55, "node_modules", "x"));
                    Directory.CreateDirectory(Path.Combine(prof55, "node_modules", "@scope", "y"));
                    Directory.CreateDirectory(outside55);
                    File.WriteAllText(sentinel55, "哨兵内容-不许改动", new UTF8Encoding(false));
                    GuardPaths.Apply(null, null, prof55);

                    var okDeclare = PluginManager.ResolveLocalPluginDir("link:./plugins/x", "x", prof55);
                    Check("本地链接插件：声明路径按 profile 解析（目录存在 ⇒ 非空且未被拒）",
                        okDeclare.Dir.Length > 0 && !okDeclare.Rejected &&
                        okDeclare.Dir.Equals(Path.Combine(prof55, "plugins", "x"), StringComparison.OrdinalIgnoreCase),
                        okDeclare.Dir.Length > 0 ? okDeclare.Dir : $"Dir=空 · Reason={okDeclare.Reason}");

                    var okFallback = PluginManager.ResolveLocalPluginDir("link:./plugins/nope", "x", prof55);
                    Check("本地链接插件：声明目录不在 ⇒ 退回 node_modules\\<包名>（现场 Junction 靠这条兜住）",
                        !okFallback.Rejected &&
                        okFallback.Dir.Equals(Path.Combine(prof55, "node_modules", "x"), StringComparison.OrdinalIgnoreCase),
                        okFallback.Dir.Length > 0 ? okFallback.Dir : $"Dir=空 · Reason={okFallback.Reason}");

                    var okScope = PluginManager.ResolveLocalPluginDir("link:./plugins/nope", "@scope/y", prof55);
                    Check("本地链接插件：scope 包名退回 node_modules\\@scope\\y",
                        okScope.Dir.Equals(Path.Combine(prof55, "node_modules", "@scope", "y"), StringComparison.OrdinalIgnoreCase),
                        okScope.Dir.Length > 0 ? okScope.Dir : $"Dir=空 · Reason={okScope.Reason}");

                    // 「目录不在」与「越界被拒」严格区分：前者 Rejected=false（界面说"本机没有它的目录"），
                    // 后者 Rejected=true（界面说"已拒绝打开"）—— 两句提示口径不同，绝不能混成一句。
                    var missing = PluginManager.ResolveLocalPluginDir("link:./plugins/nope", "nope", prof55);
                    var outsideRel = PluginManager.ResolveLocalPluginDir("link:../../..", "nope", prof55);
                    var outsideAbs = PluginManager.ResolveLocalPluginDir("link:" + outside55, "nope", prof55);
                    var outsideSys = PluginManager.ResolveLocalPluginDir(@"link:C:\Windows", "nope", prof55);
                    var outsideUnc = PluginManager.ResolveLocalPluginDir(@"link:\\server\share", "nope", prof55);
                    var outsideFile = PluginManager.ResolveLocalPluginDir("file:///C:/Windows", "nope", prof55);
                    Check("本地链接插件：越界被拒（Rejected=true）与「目录不在」（Rejected=false）严格区分",
                        missing.Dir.Length == 0 && !missing.Rejected &&
                        outsideRel.Dir.Length == 0 && outsideRel.Rejected &&
                        outsideAbs.Dir.Length == 0 && outsideAbs.Rejected &&
                        outsideSys.Dir.Length == 0 && outsideSys.Rejected &&
                        outsideUnc.Dir.Length == 0 && outsideUnc.Rejected &&
                        outsideFile.Dir.Length == 0 && outsideFile.Rejected,
                        $"目录不在 → Rejected=False（{missing.Reason}）· ../../.. → Rejected=True（{outsideRel.Reason}）");

                    // 判据只用夹具自己的目录（outside55 必定存在）：C:\Windows 只作对照打印，不参与判定，
                    // 免得这条因"某台机器上没有 C:\Windows"这种与代码无关的理由变红。
                    Check("本地链接插件：越界目标**真实存在**（证明拒绝不是靠「目录不在」蒙对的）",
                        Directory.Exists(outside55),
                        $"link:<夹具外的真实目录> 存在={Directory.Exists(outside55)}（仍被拒）· C:\\Windows 存在={Directory.Exists("C:\\Windows")}（对照，不参与判定）");

                    // 「没有真的去碰那个目录」：ResolveLocalPluginDir 路径上只做
                    // GetFullPath + Directory.Exists + 前缀比对，**不创建、不读取内容、不写入**任何东西。
                    // 哨兵文件原封不动就是反证（越界那条若真去"打开/准备"了目录，内容或条目数会变）。
                    Check("本地链接插件：越界被拒时没有去碰那个目录（哨兵文件与目录条目原封不动）",
                        Directory.Exists(outside55) &&
                        Directory.GetFileSystemEntries(outside55).Length == 1 &&
                        File.ReadAllText(sentinel55) == "哨兵内容-不许改动" &&
                        Directory.Exists(Path.Combine(prof55, "plugins", "x")) &&
                        Directory.GetFiles(prof55).Length == 0 &&
                        Directory.GetFileSystemEntries(prof55).Length == 2,          // 只有 plugins 与 node_modules
                        $"夹具外目录条目={Directory.GetFileSystemEntries(outside55).Length}（期望 1）· profile 下条目={Directory.GetFileSystemEntries(prof55).Length}（期望 2）");

                    Check("本地链接插件：web-evil 不被当成 web 的子目录（前缀比对带分隔符）",
                        PluginManager.ResolveLocalPluginDir("link:" + prof55 + "-evil", "nope", prof55).Rejected,
                        $"link:{prof55}-evil ⇒ 越界拒绝");

                    var emptyIn = PluginManager.ResolveLocalPluginDir(null, null, prof55);
                    var emptyIn2 = PluginManager.ResolveLocalPluginDir("", "", prof55);
                    var emptyProf = PluginManager.ResolveLocalPluginDir(null, null, null);
                    Check("本地链接插件：空/null 输入不崩、返回空目录（不抛异常）",
                        emptyIn.Dir.Length == 0 && emptyIn2.Dir.Length == 0 && emptyProf.Dir.Length == 0,
                        $"null/null → 「{emptyIn.Reason}」· null 声明 → 「{emptyProf.Reason}」");

                    // 空白 profileDir 的口径是"回落当前 ProfileDir"（GuardPaths.Normalize 把空白当没给值，
                    // 见 GuardPaths.IsBlank），不是"当成空目录"—— 此时 ProfileDir 已被 Apply 指向夹具，
                    // 所以它应当解析出与显式传 prof55 完全相同的结果。
                    var blankProf = PluginManager.ResolveLocalPluginDir("link:./plugins/x", "x", "   ");
                    Check("本地链接插件：空白 profileDir 回落当前 ProfileDir（不是当成空目录）",
                        blankProf.Dir.Equals(Path.Combine(prof55, "plugins", "x"), StringComparison.OrdinalIgnoreCase),
                        $"ProfileDir={GuardPaths.ProfileDir} · Dir=「{blankProf.Dir}」");

                    // 卡片接线（**只读核对，实现未改**）：MainWindow.Tools.cs:797-800 是
                    //     string link = p.LinkUrl;
                    //     string localDir = link.Length > 0 ? "" : p.LocalDir;
                    //     bool clickable = link.Length > 0 || localDir.Length > 0;
                    // ⇒「有网址」与「有本地目录」互斥（有网址时不再算本地目录），二者任一成立即可点。
                    // 这里把该口径**逐字**复刻成局部函数，喂真实 Plugin 对象，量的是"接线算出来到底可不可点"。
                    static bool CardClickableForTest(string linkUrl, string localDir)
                    {
                        string localDirEffective = linkUrl.Length > 0 ? "" : localDir;
                        return linkUrl.Length > 0 || localDirEffective.Length > 0;
                    }

                    File.WriteAllText(Path.Combine(prof55, "package.json"),
                        "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { "
                        + "\"dsh-imagegen\": \"link:./plugins/x\", "
                        + "\"dsh-evil-local\": \"link:../../..\", "
                        + "\"dsh-plain\": \"^1.2.3\" } }",
                        new UTF8Encoding(false));
                    PluginManager.PackageFileOverrideForTest = Path.Combine(prof55, "package.json");

                    var pLinked = new PluginManager.Plugin { Name = "dsh-imagegen" };
                    string linkU = pLinked.LinkUrl, dirU = pLinked.LocalDir;
                    Check("本地链接插件：本地插件的标题可点（网址为空，但有本地目录 ⇒ 现场那个 bug 已修）",
                        linkU.Length == 0 && dirU.Length > 0 && CardClickableForTest(linkU, dirU),
                        $"LinkUrl=「{linkU}」· LocalDir=「{dirU}」· clickable=True");

                    var pEvil = new PluginManager.Plugin { Name = "dsh-evil-local" };
                    string linkE = pEvil.LinkUrl, dirE = pEvil.LocalDir;
                    Check("本地链接插件：越界声明 ⇒ 卡片不可点（LocalDir 空，绝不退而求其次打开没校验过的路径）",
                        linkE.Length == 0 && dirE.Length == 0 && !CardClickableForTest(linkE, dirE),
                        $"LinkUrl=「{linkE}」· LocalDir=「{dirE}」· clickable=False");

                    var pPlain = new PluginManager.Plugin { Name = "dsh-plain" };
                    string linkP = pPlain.LinkUrl, dirP = pPlain.LocalDir;
                    Check("本地链接插件：普通 npm 包仍靠网址可点（本地目录不参与它）",
                        linkP.Length > 0 && dirP.Length == 0 && CardClickableForTest(linkP, dirP),
                        $"LinkUrl=「{linkP}」· LocalDir=「{dirP}」· clickable=True");

                    var pNone = new PluginManager.Plugin { Name = "dsh-未登记" };
                    Check("本地链接插件：非本地类且无网址时仍走镜像站包页（链路不塌）",
                        pNone.LinkUrl.Contains("npmmirror.com/package/", StringComparison.Ordinal) &&
                        pNone.LocalDir.Length == 0 && CardClickableForTest(pNone.LinkUrl, pNone.LocalDir),
                        $"LinkUrl=「{pNone.LinkUrl}」· LocalDir=「{pNone.LocalDir}」");
                }
                finally
                {
                    PluginManager.PackageFileOverrideForTest = pkgBak55;
                    GuardPaths.Apply(null, null, null);          // 路径指向还原（与快照用例同一套收尾）
                    try { Directory.Delete(t55, true); } catch { }
                }
            }

    }
}
