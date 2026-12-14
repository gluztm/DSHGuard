using System;
using System.IO;
using System.Linq;

namespace DSHGuard;

/// <summary>
/// 2026-10-16 审计修复的断言（由 RunCore 在双轨断言之后调用）。全部是纯函数 / 临时目录，
/// 不联网、不动用户的 profile 与设置。
/// </summary>
public static partial class SelfTest
{
    /// <summary>
    /// 把「整行是注释」的行替换成空行（保留换行，行数不变），供 M2 这类**源码文本扫描**断言使用。
    /// 为什么必须剥：扫描是在原始源码字符串上做的，注释里提到的函数名同样命中 Contains。
    ///   实测（2026-11-04）：删掉真正的 <c>if (HasCmdMetachars(args))</c> 守卫、只留一句提到它的
    ///   注释，M2 仍报 guarded=1/calls=1 ⇒ PASS —— 断言被**文字**满足，它要挡的注入洞敞开。
    /// 只处理整行注释，不碰字符串字面量：仓里有 9 处原始字符串与大量 URL，剥引号会误伤。
    /// 顺带治另一个方向：注释不再占据 900 字符窗口，守卫与调用点之间写多长的解释都不会把
    ///   守卫挤出窗口造成假红（2026-11-04 小紫 实测踩过一次，当时靠压短注释绕过）。
    /// </summary>
    private static string StripWholeCommentLines(string source)
    {
        if (source.Length == 0) return source;
        // 逐行就地清空，最后用 '\n' 原样拼回：行数与偏移必须和原文一致，判据是按行回溯的。
        // （第一版写成「注释行 Append('\n')、代码行 Append(line)」，代码行之间漏了分隔符，
        //   整份文件被折叠成几十行 —— 守卫行与调用行糊成一行，回溯判据当场判错。变异跑出来的。）
        var lines = source.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var t = lines[i].TrimStart();
            if (t.StartsWith("//", StringComparison.Ordinal)
                || t.StartsWith("/*", StringComparison.Ordinal)
                || t.StartsWith("*", StringComparison.Ordinal))
                lines[i] = "";
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// 判断「调用点之前、同一代码块层、最近的那个 if」是不是元字符守卫（审计 M2 的判据）。
    /// 从调用点所在行**向上**回溯，用大括号深度找同层：
    ///   · 遇到 <c>}</c> 加一层、遇到 <c>{</c> 减一层；深度回到 0 时碰到的第一个 <c>if (</c> 行，
    ///     就是包住这段代码的最近守卫（守卫块自身被跨过：} → 块内若干行 → { → 它的 if 行）。
    ///   · 深度变负 ⇒ 已经跨出调用点所在的外层块，同层没有 if 守卫 ⇒ 判为无守卫。
    /// 为什么不用「前 900 个字符里 Contains 守卫名」（旧判据，两个方向都错）：
    ///   · 假绿：注释里提到 HasCmdMetachars 就满足 Contains。实测删掉真守卫、只在代码行尾补一句
    ///     <c>// HasCmdMetachars(args)</c>，旧判据照样 guarded=3/calls=3 ⇒ PASS（小紫 2026-11-04 抓到）。
    ///   · 假红：守卫与调用点之间塞一段长注释，会把真守卫挤出固定字符窗口（实测 588 字符就挤出过）。
    /// 本判据与注释长度**完全无关**（整行注释已在 StripWholeCommentLines 里变成空行），且只看
    ///   if 行括号内的条件文本，所以行尾注释也伪造不了：条件取 <c>if (</c> 之后到第一个 <c>)</c>。
    /// </summary>
    private static bool GuardedImmediatelyBefore(string[] codeLines, int callLineIndex)
    {
        int depth = 0;
        for (int k = callLineIndex - 1; k >= 0; k--)
        {
            var l = codeLines[k].Trim();
            if (l.Length == 0) continue;
            if (depth == 0 && l.StartsWith("if (", StringComparison.Ordinal))
            {
                int close = l.IndexOf(')');
                string cond = close > 4 ? l.Substring(4, close - 4) : l.Substring(4);
                return cond.Contains("HasCmdMetachars(", StringComparison.Ordinal);
            }
            int opens = l.Count(c => c == '{');
            int closes = l.Count(c => c == '}');
            depth += closes - opens;
            if (depth < 0) return false;   // 跨出外层块：同层没有守卫
        }
        return false;
    }

    // 审计修正（2026-10-19，假 PASS #7）：本方法此前没有 skip 通道，于是「读不到源码」只能
    //   硬塞成一个恒真/恒假的 check 条件 —— 报告上写的是「不判定」，实际判定式照跑。
    //   与 RunBatch221Checks 同一个范式：调用方传入真正的 Skip。
    // 审计修正（2026-10-19，P2）：本方法早先只收两个回调，做"市场分页"这类需要真实窗口状态的用例时
    //   拿不到 MainWindow 实例。与 RunBatch221Checks(MainWindow w, …) 对齐，第一个形参收窗口。
    internal static void RunAuditFixChecks(MainWindow w, Action<string, bool, string> check, Action<string, string>? skip = null)
    {
        // ── H1 摘要关 ──
        string good = new string('a', 64), other = new string('b', 64);
        check("审计 H1 · digest 解析：只认 sha256:<64 位十六进制>，其余一律当作没给",
            PluginSource.ParseSha256Digest("sha256:" + good.ToUpperInvariant()) == good &&
            PluginSource.ParseSha256Digest("sha1:" + good) == "" &&
            PluginSource.ParseSha256Digest("sha256:xyz") == "" &&
            PluginSource.ParseSha256Digest(null) == "",
            "");
        check("审计 H1 · 摘要判定：有摘要必须相等；无摘要时直连放行、经镜像拒绝；本地哈希算不出一律拒绝",
            PluginSource.JudgeGuardSetupDigest(good, good, viaMirror: true).Ok &&
            !PluginSource.JudgeGuardSetupDigest(good, other, viaMirror: false).Ok &&
            PluginSource.JudgeGuardSetupDigest("", good, viaMirror: false).Ok &&
            !PluginSource.JudgeGuardSetupDigest("", good, viaMirror: true).Ok &&
            !PluginSource.JudgeGuardSetupDigest(good, "", viaMirror: false).Ok,
            "");
        check("审计 H1 · 发行版报文的 digest 进入 GuardReleaseAsset.Sha256",
            PluginSource.ParseGuardSetupAsset(
                "{\"assets\":[{\"name\":\"DSHGuard-Setup-9.9.9.exe\",\"size\":10," +
                "\"browser_download_url\":\"https://github.com/gluztm/DSHGuard/releases/download/v9.9.9/DSHGuard-Setup-9.9.9.exe\"," +
                "\"digest\":\"sha256:" + good + "\"}]}")?.Sha256 == good,
            "");

        // 桌面版清单：官方源 2026-10 实测写法（折叠块 + 绝对地址）
        const string feed =
            "version: 0.2.0-rc.2\nfiles:\n  - url: >-\n      https://download.deepseek.com/dsh-desk/bin/win-x64/deepseek-harness-0.2.0-rc.2-win-x64.exe\n" +
            "    sha512: >-\n      QUJD\n    size: 3\npath: >-\n  https://download.deepseek.com/dsh-desk/bin/win-x64/deepseek-harness-0.2.0-rc.2-win-x64.exe\n" +
            "sha512: >-\n  QUJD\nreleaseDate: '2026-09-29T10:35:27.666Z'\n";
        var f = MainWindow.ParseDesktopFeed(feed);
        check("审计 H1 · 桌面版清单：折叠块写法能取到版本 / 下载地址 / 文件名 / sha512（旧解析把 path 读成 \">-\"）",
            f != null && f.Value.Version == "0.2.0-rc.2" &&
            f.Value.Url == "https://download.deepseek.com/dsh-desk/bin/win-x64/deepseek-harness-0.2.0-rc.2-win-x64.exe" &&
            f.Value.Path == "deepseek-harness-0.2.0-rc.2-win-x64.exe" && f.Value.Sha512 == "QUJD",
            f?.ToString() ?? "null");
        check("审计 H1 · 桌面版清单：外站 / http / 路径穿越一律整份作废",
            MainWindow.ParseDesktopFeed("version: 1\npath: https://evil.example/x.exe\n") == null &&
            MainWindow.ParseDesktopFeed("version: 1\npath: http://download.deepseek.com/x.exe\n") == null &&
            MainWindow.ParseDesktopFeed("version: 1\npath: ../x.exe\n") == null,
            "");

        // DSH 0.3.0 stable.yml + app-update.yml 渠道解析 + 候选直链回归
        const string feed030 =
            "version: 0.3.0-rc.1\nfiles:\n  - url: >-\n      https://download.deepseek.com/dsh-desk/bin/win-x64/stable/deepseek-harness-0.3.0-rc.1-win-x64.exe\n" +
            "    size: 311474648\n    sha512: >-\n      QUJD\npath: >-\n  https://download.deepseek.com/dsh-desk/bin/win-x64/stable/deepseek-harness-0.3.0-rc.1-win-x64.exe\n" +
            "sha512: >-\n  QUJD\n";
        var f030 = MainWindow.ParseDesktopFeed(feed030);
        check("DSH 0.3.0 · stable.yml 清单解析含 channel 子目录与文件名",
            f030 != null && f030.Value.Version == "0.3.0-rc.1" &&
            f030.Value.Url == "https://download.deepseek.com/dsh-desk/bin/win-x64/stable/deepseek-harness-0.3.0-rc.1-win-x64.exe" &&
            f030.Value.Path == "deepseek-harness-0.3.0-rc.1-win-x64.exe",
            f030?.ToString() ?? "null");

        var urls030 = MainWindow.DesktopInstallerUrlsFor("0.3.0-rc.1", "stable");
        check("DSH 0.3.0 · 桌面版候选直链优先 stable 子目录并保留历史根路径兜底",
            urls030.Count == 2 &&
            urls030[0] == "https://download.deepseek.com/dsh-desk/bin/win-x64/stable/deepseek-harness-0.3.0-rc.1-win-x64.exe" &&
            urls030[1] == "https://download.deepseek.com/dsh-desk/bin/win-x64/deepseek-harness-0.3.0-rc.1-win-x64.exe" &&
            MainWindow.DesktopInstallerUrlsFor("../bad", "stable").Count == 0,
            string.Join(" | ", urls030));

        const string feed040 =
            "version: 0.4.0-rc.1\nfiles:\n  - url: >-\n      https://download.deepseek.com/dsh-desk/bin/win-x64/stable/deepseek-harness-0.4.0-rc.1-win-x64.exe\n" +
            "    size: 313304568\n    sha512: >-\n      QUJD\npath: >-\n  https://download.deepseek.com/dsh-desk/bin/win-x64/stable/deepseek-harness-0.4.0-rc.1-win-x64.exe\n" +
            "sha512: >-\n  QUJD\n";
        var f040 = MainWindow.ParseDesktopFeed(feed040);
        var urls040 = MainWindow.DesktopInstallerUrlsFor("0.4.0-rc.1", "stable");
        check("DSH 0.4.0 · stable.yml 清单解析、候选直链与 <0.5.0-0 兼容区间匹配",
            f040 != null && f040.Value.Version == "0.4.0-rc.1" &&
            f040.Value.Url == "https://download.deepseek.com/dsh-desk/bin/win-x64/stable/deepseek-harness-0.4.0-rc.1-win-x64.exe" &&
            f040.Value.Path == "deepseek-harness-0.4.0-rc.1-win-x64.exe" &&
            urls040.Count == 2 &&
            urls040[0] == "https://download.deepseek.com/dsh-desk/bin/win-x64/stable/deepseek-harness-0.4.0-rc.1-win-x64.exe" &&
            VersionInfo.Satisfies(">=0.1.5-rc.1 <0.5.0-0", "0.4.0-rc.1") &&
            !VersionInfo.Satisfies(">=0.1.5-rc.1 <0.5.0-0", "0.5.0-rc.1"),
            $"{f040?.ToString() ?? "null"} | urls={string.Join(" | ", urls040)}");

        {
            string tmpApp = Path.Combine(Path.GetTempPath(), "dshguard-selftest-feed-" + Guid.NewGuid().ToString("N"));
            try
            {
                var defTarget = MainWindow.ResolveDesktopFeedTarget(tmpApp);
                Directory.CreateDirectory(Path.Combine(tmpApp, "resources"));
                File.WriteAllText(Path.Combine(tmpApp, "resources", "app-update.yml"),
                    "provider: generic\nurl: https://download.deepseek.com/dsh-desk/feeds/win-x64/\nchannel: nightly\n");
                var customTarget = MainWindow.ResolveDesktopFeedTarget(tmpApp);
                File.WriteAllText(Path.Combine(tmpApp, "resources", "app-update.yml"),
                    "url: https://evil.example/feeds/\nchannel: ../bad\n");
                var safeFallback = MainWindow.ResolveDesktopFeedTarget(tmpApp);
                check("DSH 0.3.0 · ResolveDesktopFeedTarget 默认 stable、可识别合法 app-update.yml 并拦截外域篡改",
                    defTarget.Channel == "stable" &&
                    customTarget.Channel == "nightly" &&
                    customTarget.FeedUrl == "https://download.deepseek.com/dsh-desk/feeds/win-x64/" &&
                    safeFallback.Channel == "stable" &&
                    safeFallback.FeedUrl == "https://download.deepseek.com/dsh-desk/feeds/win-x64/",
                    $"def={defTarget} custom={customTarget} fallback={safeFallback}");
            }
            finally { try { if (Directory.Exists(tmpApp)) Directory.Delete(tmpApp, true); } catch { } }
        }

        // ── H5 供应链策略只在被拦下时才放开 ──
        check("审计 H5 · 只有明确的策略报错才触发放开重试；网络 / 404 / 构建失败不触发",
            PluginManager.LooksLikeSupplyChainBlock("ERR_PNPM_MINIMUM_RELEASE_AGE_VIOLATION  4 lockfile entries failed verification") &&
            PluginManager.LooksLikeSupplyChainBlock("Lockfile failed supply-chain policy check (3 entries)") &&
            PluginManager.LooksLikeSupplyChainBlock("was published at …, within the minimumReleaseAge cutoff") &&
            !PluginManager.LooksLikeSupplyChainBlock("ERR_PNPM_FETCH_404  GET https://registry.npmmirror.com/x: Not Found") &&
            !PluginManager.LooksLikeSupplyChainBlock("ELIFECYCLE  Command failed with exit code 1.") &&
            !PluginManager.LooksLikeSupplyChainBlock(null),
            "");

        // ── M 原子写：整份替换 + 上一版 .bak；主文件损坏时能从 .bak 读回 ──
        {
            string dir = Path.Combine(Path.GetTempPath(), "dshguard-selftest-atomic-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                string af = Path.Combine(dir, "state.json");
                AtomicFile.WriteAllText(af, "{\"v\":1}");
                AtomicFile.WriteAllText(af, "{\"v\":2}");
                bool mainOk = File.ReadAllText(af) == "{\"v\":2}";
                bool bakOk = File.Exists(af + ".bak") && File.ReadAllText(af + ".bak") == "{\"v\":1}";
                bool noTmp = Directory.GetFiles(dir, "*.tmp").Length == 0;
                File.WriteAllText(af, "{\"v\":");   // 模拟截断
                string got = AtomicFile.ReadAllTextWithBackup(af, t => t.TrimEnd().EndsWith("}"), out bool usedBak);
                check("审计 M · AtomicFile：整份替换、保留上一版 .bak、不留临时文件；主文件截断时从 .bak 读回",
                    mainOk && bakOk && noTmp && usedBak && got == "{\"v\":1}",
                    $"主={mainOk} 备份={bakOk} 无临时={noTmp} 用备份={usedBak} 读回=«{got}»");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        // ── M 版本比较：预发布按 semver 逐段比；空格分隔的比较器组按"全部成立" ──
        {
            var ord = new[] { "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta",
                              "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0" };
            bool sorted = true;
            for (int i = 0; i < ord.Length - 1; i++) if (VersionInfo.Compare(ord[i], ord[i + 1]) != -1) sorted = false;
            check("审计 M · 预发布比较按 semver §11：规范示例序列严格递增，rc.10 > rc.9",
                sorted && VersionInfo.Compare("0.1.5-rc.10", "0.1.5-rc.9") == 1, "");
            check("审计 M · 比较器组：\">=0.1.0 <0.3.0\" 认得、\">=0.1.0 <0.2.0\" 不放过 0.2.5；^ 仍为宽松下限",
                VersionInfo.Satisfies(">=0.1.0 <0.3.0", "0.2.0-rc.2") &&
                !VersionInfo.Satisfies(">=0.1.0 <0.2.0", "0.2.5") &&
                VersionInfo.Satisfies(">= 0.1.5", "0.2.0") &&
                VersionInfo.Satisfies("^0.1.0", "0.2.0"), "");
        }

        // ── M 快照：清单条目名 / 快照目录识别 / 疑似凭据文件 ──
        check("审计 M · 快照清单条目名：只认单一文件名（绝对路径 / 分隔符 / .. 一律拒绝）",
            SnapshotManager.IsSafeEntryName("profile-package.json") &&
            SnapshotManager.IsSafeEntryName("profile-plugins-a..b.js") &&
            !SnapshotManager.IsSafeEntryName(@"C:\Windows\win.ini") &&
            !SnapshotManager.IsSafeEntryName(@"..\..\x") &&
            !SnapshotManager.IsSafeEntryName("a/b") &&
            !SnapshotManager.IsSafeEntryName(".."), "");
        check("审计 M · 疑似凭据文件不进快照：.env / .npmrc / *.pem / *token* 等",
            SnapshotManager.LooksLikeSecretFile(@"x\plugins\p\.env") &&
            SnapshotManager.LooksLikeSecretFile(@"x\.env.local") &&
            SnapshotManager.LooksLikeSecretFile(@"x\.npmrc") &&
            SnapshotManager.LooksLikeSecretFile(@"x\server.key") &&
            SnapshotManager.LooksLikeSecretFile(@"x\secrets.json") &&
            SnapshotManager.LooksLikeSecretFile(@"x\credentials.yml") &&
            SnapshotManager.LooksLikeSecretFile(@"x\gh.token") &&
            !SnapshotManager.LooksLikeSecretFile(@"x\tokenizer.js") &&
            !SnapshotManager.LooksLikeSecretFile(@"x\password-field.vue") &&
            !SnapshotManager.LooksLikeSecretFile(@"x\index.js") &&
            !SnapshotManager.LooksLikeSecretFile(@"x\package.json"), "");
        {
            string root = Path.Combine(Path.GetTempPath(), "dshguard-selftest-snapdir-" + Guid.NewGuid().ToString("N"));
            try
            {
                string own = Directory.CreateDirectory(Path.Combine(root, "20261016-120000-manual")).FullName;
                string byManifest = Directory.CreateDirectory(Path.Combine(root, "renamed-by-user")).FullName;
                File.WriteAllText(Path.Combine(byManifest, "manifest.json"), "{\"app\":\"DSHGuard\"}");
                string foreign = Directory.CreateDirectory(Path.Combine(root, "Photos")).FullName;
                File.WriteAllText(Path.Combine(foreign, "a.jpg"), "x");
                check("审计 M · 快照目录识别：时间戳命名或清单声明 app=DSHGuard 才算；别的文件夹不列出、不删除",
                    SnapshotManager.LooksLikeSnapshotDir(own) && SnapshotManager.LooksLikeSnapshotDir(byManifest) &&
                    !SnapshotManager.LooksLikeSnapshotDir(foreign) &&
                    !SnapshotManager.Delete(new SnapshotManager.Snapshot { Dir = foreign }) &&
                    File.Exists(Path.Combine(foreign, "a.jpg")), "");
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        // ── M 启用插件：条目里还有别的键时只删 disabled 那一行 ──
        {
            var plain = new System.Collections.Generic.List<string>
                { "- id: a", "  config: {}", "# DSHGuard 禁用", "- id: x", "  disabled: true", "- id: b" };
            var rich = new System.Collections.Generic.List<string>
                { "- id: a", "# DSHGuard 禁用", "- id: x", "  disabled: true", "  config:", "    k: v", "- id: b" };
            var dPlain = PluginManager.EnableDropLines(plain, 3, 4, 2);
            var dRich = PluginManager.EnableDropLines(rich, 2, 3, 1);
            check("审计 M · 启用插件：纯禁用块整块删；条目下还有 config 时只删标记注释与 disabled 行，条目保留",
                dPlain.OrderBy(i => i).SequenceEqual(new[] { 2, 3, 4 }) &&
                dRich.OrderBy(i => i).SequenceEqual(new[] { 1, 3 }),
                $"纯禁用删 [{string.Join(",", dPlain)}]；带配置删 [{string.Join(",", dRich)}]");
        }

        // ── M 标签分页：裸数组满页才翻下一页，地址只由首页模板拼 ──
        {
            string full = "[" + string.Join(",", Enumerable.Range(0, 100).Select(i => $"{{\"name\":\"v{i}\"}}")) + "]";
            string first = "https://api.github.com/repos/o/r/tags?per_page=100";
            bool fullOk = PluginSource.TryNextPageByCount(full, first, 1, out string next2);
            bool partialStop = !PluginSource.TryNextPageByCount("[{\"name\":\"v1\"}]", first, 1, out _);
            bool objStop = !PluginSource.TryNextPageByCount("{\"values\":[]}", first, 1, out _);
            check("审计 M · 标签分页：github 这类裸数组满 100 条 ⇒ page=N+1；不足一页或不是数组 ⇒ 到底",
                fullOk && next2 == first + "&page=2" && partialStop && objStop, next2);
        }

        // ── M/L 命令行安全：cmd 兜底拒绝特殊字符；引擎版本串白名单 ──
        check("审计 M · cmd 兜底：含 & | < > ^ % 的命令拒绝交给 cmd；普通插件命令与带引号的路径照常",
            ProcessManager.HasCmdMetachars("npx plugin add x@>=1.0.0") &&
            ProcessManager.HasCmdMetachars("npx a & calc") &&
            !ProcessManager.HasCmdMetachars("npx --yes @deepseek-ai/dsh@0.2.0-rc.2 plugin --profile web add dsh-mnemon@0.5.9 --registry https://registry.npmmirror.com") &&
            !ProcessManager.HasCmdMetachars("powershell -File \"C:\\Program Files\\x.ps1\""), "");
        // 审计 M2（2026-10-19）：引擎启动那条兜底此前**没有** HasCmdMetachars 守卫、也没有 ^ 转义，
        //   与插件命令那条不一致 ⇒ LaunchCommand 可被手改 settings.json 注入第二条命令。
        //   本条钉死"两条兜底必须同口径"：所有走 ApplyCmdFallback 的地方都要先查 HasCmdMetachars。
        //   源码只在开发树可得（bin\Debug → ../../..）；单文件部署时读不到，本条按 SKIP 处理而不是假 PASS。
        {
            string? srcPath = FindSourceFile("ProcessManager.cs");
            string src = srcPath != null ? File.ReadAllText(srcPath) : "";
            // 扫描前先剥掉整行注释（判据只看代码行的 if 条件，注释里的字样一律不算）。
            string[] srcCode = StripWholeCommentLines(src).Split('\n');
            int calls = 0, guarded = 0;
            for (int li = 0; li < srcCode.Length; li++)
            {
                string l = srcCode[li].Trim();
                if (!l.Contains("ApplyCmdFallback(psi", StringComparison.Ordinal)) continue;
                if (l.Contains("static void")) continue;   // 定义处不算调用点
                calls++;
                if (GuardedImmediatelyBefore(srcCode, li)) guarded++;
            }
            // 插件命令那两处（MainWindow.xaml.cs）也要同口径
            if (FindSourceFile("MainWindow.xaml.cs") is string mwPath)
            {
                string[] mwCode = StripWholeCommentLines(File.ReadAllText(mwPath)).Split('\n');
                for (int li = 0; li < mwCode.Length; li++)
                {
                    string l = mwCode[li].Trim();
                    if (!l.Contains("ApplyCmdFallback(psi", StringComparison.Ordinal)) continue;
                    if (l.Contains("static void")) continue;
                    calls++;
                    if (GuardedImmediatelyBefore(mwCode, li)) guarded++;
                }
            }
            // 审计修正（2026-10-19，名实不符 #6）：这一条原先把「读不到源码」写进失败说明里当成"不判定"，
            //   但判定式还是照跑 —— calls=0 时 guarded==calls 恒真、calls>=3 恒假 ⇒ 实际结果是 FAIL，
            //   报告上却像是"跳过"。没验就是没验：读不到源码必须走真正的 SKIP。
            if (srcPath == null)
                (skip ?? ((n, r) => check(n + "（跳过）", true, r)))(
                    "审计 M2 · 引擎启动兜底与插件命令兜底同口径", "单文件部署：读不到 ProcessManager.cs 源码 ⇒ 本条未验证");
            else
                check("审计 M2 · 引擎启动兜底与插件命令兜底同口径：每处 ApplyCmdFallback 调用前都有 HasCmdMetachars 守卫",
                    guarded == calls && calls >= 3,
                    $"调用点={calls} 有守卫={guarded}");
        }
        check("审计 M2 · 引擎启动命令的元字符判定与插件命令同口径（同一函数、同一字符集）",
            ProcessManager.HasCmdMetachars("npx --yes @deepseek-ai/dsh@latest web --no-open --port 6872") == false &&
            ProcessManager.HasCmdMetachars("npx dsh web & calc") &&
            ProcessManager.HasCmdMetachars("npx dsh web %USERPROFILE%") &&
            ProcessManager.EscapeCaretForCmd("pkg@^1.2.3") == "pkg@^^1.2.3", "");
        check("审计 L · 引擎版本串白名单：版本号 / dist-tag 放行；空格与 shell 字符拒绝",
            VersionMemory.IsSafeSpec("0.2.0-rc.2") && VersionMemory.IsSafeSpec("latest") &&
            !VersionMemory.IsSafeSpec("1.0.0 -c calc") && !VersionMemory.IsSafeSpec("1.0&x") &&
            !VersionMemory.IsSafeSpec(""), "");

        // ── L 自动备份限量：本程序命名的按类留 10 份，手工命名的不碰 ──
        {
            string dir = Path.Combine(Path.GetTempPath(), "dshguard-selftest-bak-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                string pj = Path.Combine(dir, "package.json");
                var t0 = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
                for (int i = 0; i < 13; i++)
                {
                    string bf = Path.Combine(dir, $"package.json.bak-bundle-202610011000{i:00}");
                    File.WriteAllText(bf, "x"); File.SetLastWriteTimeUtc(bf, t0.AddMinutes(i));
                }
                File.WriteAllText(Path.Combine(dir, "package.json.bak-mcp-20261010101010"), "x");
                File.WriteAllText(Path.Combine(dir, "package.json.bak-handmade"), "x");
                int removed = PluginManager.PruneOwnBackups(pj);
                int bundleLeft = Directory.GetFiles(dir, "package.json.bak-bundle-*").Length;
                bool newestKept = File.Exists(Path.Combine(dir, "package.json.bak-bundle-20261001100012"));
                bool othersKept = File.Exists(Path.Combine(dir, "package.json.bak-mcp-20261010101010"))
                               && File.Exists(Path.Combine(dir, "package.json.bak-handmade"));
                check("审计 L · 自动备份限量：同类超过 10 份删最旧的；别的标记与手工命名的备份原样保留",
                    removed == 3 && bundleLeft == 10 && newestKept && othersKept,
                    $"删除={removed} 剩余 bundle={bundleLeft} 最新保留={newestKept} 其它保留={othersKept}");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        // ── M 终止引擎只动 node 监听者 ──
        check("审计 M · 端口监听者身份：node / node.exe 认作引擎；其它程序与读不到名字的一律不杀",
            ProcessManager.LooksLikeEngineOwner(new ProcessManager.PortOwner(1234, "node")) &&
            ProcessManager.LooksLikeEngineOwner(new ProcessManager.PortOwner(1234, "NODE.EXE")) &&
            !ProcessManager.LooksLikeEngineOwner(new ProcessManager.PortOwner(1234, "python")) &&
            !ProcessManager.LooksLikeEngineOwner(new ProcessManager.PortOwner(4, "System")) &&
            !ProcessManager.LooksLikeEngineOwner(new ProcessManager.PortOwner(1234, "?")),
            "");

        // ── H6 进程树：认得子进程、不把自己算进别人的树、停止后能清掉残留 ──
        if (OperatingSystem.IsWindows())
        {
            System.Diagnostics.Process? child = null;
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(
                    Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\PING.EXE"))
                { UseShellExecute = false, CreateNoWindow = true };
                psi.ArgumentList.Add("-n"); psi.ArgumentList.Add("30"); psi.ArgumentList.Add("127.0.0.1");
                child = System.Diagnostics.Process.Start(psi);
                int cpid = child?.Id ?? 0;
                var selfTree = ProcessManager.TreeOf(Environment.ProcessId);
                var childTree = ProcessManager.TreeOf(cpid);
                var snap = ProcessManager.SnapshotTree(cpid);
                int cleaned = ProcessManager.KillLeftovers(snap);
                bool gone = child == null || child.WaitForExit(5000);
                // cleaned 可能大于 1：控制台程序（ping）自己带一个 conhost.exe 子进程，它也在树里、也该被一并清掉
                check("审计 H6 · 进程树：子进程算在本进程树里；子进程的树不含本进程；按快照清残留能杀掉它",
                    cpid > 0 && selfTree.Contains(cpid) && !childTree.Contains(Environment.ProcessId) &&
                    cleaned >= 1 && gone,
                    $"子进程={cpid} 本树含子={selfTree.Contains(cpid)} 子树含本={childTree.Contains(Environment.ProcessId)} 清理={cleaned} 已退出={gone}");
            }
            finally
            {
                try { if (child != null && !child.HasExited) child.Kill(); } catch { }
                child?.Dispose();
            }
        }

        string tmp = Path.Combine(Path.GetTempPath(), "dshguard-selftest-" + Guid.NewGuid().ToString("N") + ".exe");
        try
        {
            File.WriteAllBytes(tmp, System.Text.Encoding.ASCII.GetBytes("ABC"));
            // "ABC" 的 SHA-512 Base64
            string abc = Convert.ToBase64String(System.Security.Cryptography.SHA512.HashData(System.Text.Encoding.ASCII.GetBytes("ABC")));
            bool mismatchThrows = false;
            Func<string, FileTrust.SignatureState> unsigned = _ => FileTrust.SignatureState.NotSigned;
            Func<string, FileTrust.SignatureState> tampered = _ => FileTrust.SignatureState.Invalid;
            try { MainWindow.VerifyDesktopInstaller(tmp, "QUJD", unsigned); } catch (IOException) { mismatchThrows = true; }
            bool deleted = !File.Exists(tmp);
            File.WriteAllBytes(tmp, System.Text.Encoding.ASCII.GetBytes("ABC"));
            string okNote = "";
            try { okNote = MainWindow.VerifyDesktopInstaller(tmp, abc, unsigned); } catch (Exception ex) { okNote = "抛了：" + ex.Message; }
            // 摘要一致但签名存在却无效 ⇒ 仍然拒绝并删除；清单没给摘要又无有效签名 ⇒ 拒绝
            File.WriteAllBytes(tmp, System.Text.Encoding.ASCII.GetBytes("ABC"));
            bool badSigThrows = false;
            try { MainWindow.VerifyDesktopInstaller(tmp, abc, tampered); } catch (IOException) { badSigThrows = true; }
            bool badSigDeleted = !File.Exists(tmp);
            File.WriteAllBytes(tmp, System.Text.Encoding.ASCII.GetBytes("ABC"));
            bool noProofThrows = false;
            try { MainWindow.VerifyDesktopInstaller(tmp, "", unsigned); } catch (IOException) { noProofThrows = true; }
            check("审计 H1 · 桌面版安装包：SHA-512 不符 / 签名无效 / 既无摘要又无有效签名 ⇒ 抛错并删除；摘要一致且无签名 ⇒ 放行",
                mismatchThrows && deleted && okNote.StartsWith("SHA-512 与清单一致") &&
                badSigThrows && badSigDeleted && noProofThrows,
                $"不符抛错={mismatchThrows} 已删={deleted} 一致结论=«{okNote}» 签名无效抛错={badSigThrows} 无凭据抛错={noProofThrows}");
        }
        finally { try { File.Delete(tmp); } catch { } }

        // ── 审计 P2 · 市场分页：上限原先只增不减、重置散落 9 处 ⇒ 收口到"筛选指纹" ──
        {
            string k1 = w.MarketPageKeyForTest();
            string k2 = w.MarketPageKeyForTest();
            bool hasTargetDim = k1.Contains("Web") || k1.Contains("Desktop");
            check("审计 P2 · 市场分页指纹是纯函数且含目标维度（换目标不会沿用同一条额度）",
                k1 == k2 && k1.Length > 0 && hasTargetDim,
                $"指纹=«{k1}» 两次一致={k1 == k2} 含目标={hasTargetDim}");

            // 模拟"用户已点到上限"，再把指纹写成一个不属于当前筛选的假值 ⇒ 下一次渲染必须重置。
            w.MarketSetLimitForTest(300);
            w.MarketFakeKeyForTest("__forced__");
            w.RenderMarketForTest();
            int after = w.MarketLimitForTest();
            check("审计 P2 · 市场分页：筛选条件一变就回到第一页（重置收口在 RenderMarket，不靠 9 个调用点自觉）",
                after == 30,
                $"伪造指纹后触发渲染 ⇒ 额度 300→{after}（期望 30）");

            bool capped = true;
            for (int i = 0; i < 20; i++)
            {
                w.MarketMoreForTest();
                int lim = w.MarketLimitForTest();
                if (lim > 300 || lim < 30) { capped = false; break; }
            }
            check("审计 P2 · 市场分页：连点 20 次「加载更多」也不越过天花板 300（不会一次铺出几百张卡片）",
                capped,
                $"连点后额度={w.MarketLimitForTest()} 天花板=300");
        }

        // ── 审计 P2 · 夹具默认根：自检里 10 处 Apply(null,null,null) 的「还原」不能落到产品目录 ──
        //   这一条是 SelfTest 自己钉自己：夹具默认根没生效时，夹具段之间的落盘会打到
        //   <exe>\Logs / <exe>\Snapshots / 真实 ~\.dsh\profiles\web，而报告照样全绿。
        {
            // ⚠ 五项全收全还：只收三项再用三参 Apply 还原，会顺手把桌面版两项打回产品默认值
            //   （三参重载的既有语义就是这样），后面的用例（路径页输入框）会读到真实 ~\.dsh\profiles\desktop。
            string a2PrevLog = GuardPaths.LogDir;
            string a2PrevSnap = GuardPaths.SnapshotRoot;
            string a2PrevProf = GuardPaths.ProfileDir;
            string a2PrevDeskInst = GuardPaths.DesktopInstallDir;
            string a2PrevDeskProf = GuardPaths.DesktopProfileDir;
            try
            {
                string? a2Root = GuardPaths.FixtureDefaultRoot;
                GuardPaths.Apply(null, null, null);          // 语义：还原成「默认值」
                if (a2Root == null)
                    (skip ?? ((n, r) => check(n + "（跳过）", true, r)))("审计 P2 · 夹具默认根",
                        "非夹具运行（FixtureDefaultRoot 未设置）⇒ 本条不适用");
                else
                    check("审计 P2 · 夹具默认根：夹具运行时 Apply(null, null, null) 的「还原」只落回 %TEMP%，不碰 <exe>\\Logs / <exe>\\Snapshots / 真实 ~\\.dsh\\profiles\\web",
                        GuardPaths.LogDir.StartsWith(a2Root, StringComparison.OrdinalIgnoreCase) &&
                        GuardPaths.SnapshotRoot.StartsWith(a2Root, StringComparison.OrdinalIgnoreCase) &&
                        GuardPaths.ProfileDir.StartsWith(a2Root, StringComparison.OrdinalIgnoreCase) &&
                        !GuardPaths.SnapshotRoot.StartsWith(GuardPaths.ExeDir, StringComparison.OrdinalIgnoreCase) &&
                        !GuardPaths.ProfileDir.StartsWith(Path.Combine(GuardPaths.DshHome, "profiles"), StringComparison.OrdinalIgnoreCase),
                        "夹具根=«" + a2Root + "» 还原后 log=«" + GuardPaths.LogDir + "» snapshot=«" + GuardPaths.SnapshotRoot + "» profile=«" + GuardPaths.ProfileDir + "»");
            }
            finally
            {
                GuardPaths.Apply(a2PrevLog, a2PrevSnap, a2PrevProf, a2PrevDeskInst, a2PrevDeskProf);   // 装回本段之前的五项
            }
        }

        // 2026-11-04 F-04：归档直链（.tgz/.tar.gz）升为独立一档的回归断言。
        //   挂在自检文件里而不是调用点上 —— 归档安装要联网下载，自检不许联网。
        //   挂在这里（而不是新开一个 Run*Checks 由 RunCore 调）是为了不与他人正在改的 SelfTest.cs 冲突。
        RunTarballSourceChecks(check);
    }
}
