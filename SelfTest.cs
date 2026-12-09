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

/// <summary>自带冒烟自检（<c>DSHGuard.exe --selftest</c>）：不显示窗口、不访问引擎、不写配置，仅以真实控件验证进度条圆角裁剪与缓动、窗口键动画、市场卡片渲染和页签结构；结果写入 stdout 与 %TEMP%\dshguard-selftest.txt，退出码 0/1。</summary>
public static partial class SelfTest
{
    private static bool _tracing;

    /// <summary>
    /// 段级夹具目录名 = 基础名 + "-&lt;pid&gt;"（2026-11-04 并发隔离）。与
    /// <see cref="App.SelfTestDataRootDirName"/> 同一个道理、同一个 pid：旧版各断言段用**固定名**
    /// 且在段开头先 <c>Directory.Delete(…, true)</c> 再建 —— 同机两个 <c>--selftest</c> 会把对方
    /// 正在数的目录清空（实测并发假红 4 条：日志保留 15 天/4 份/20 份、强杀端口探针）。
    /// 收尾清理不认这些段级名（它们自己 finally 删），所以只改本表达式即可，无跨文件耦合。
    /// </summary>
    private static string FixtureDirName(string baseName) => baseName + "-" + Environment.ProcessId;

    /// <summary>段级夹具在 %TEMP% 下的完整路径（与 <see cref="FixtureDirName"/> 同源）。</summary>
    private static string FixtureDirPath(string baseName) => Path.Combine(Path.GetTempPath(), FixtureDirName(baseName));

    /// <summary>自检跟踪：写入 %TEMP%\dshguard-selftest.trace，用于定位自检卡在的步骤。</summary>
    public static void Trace(string message)
    {
        if (!_tracing) return;
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "dshguard-selftest.trace"),
                $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}", new UTF8Encoding(false));
        }
        catch { }
    }

    public static int Run(string[] args)
    {
        // 先注册 CodePages（系统 ANSI/OEM 解码的前置），必须早于任何一次日志/解码。
        ConsoleTextDecoder.EnsureCodePagesRegistered();

        try { File.Delete(Path.Combine(Path.GetTempPath(), "dshguard-selftest.trace")); } catch { }
        Trace("SelfTest.Run 进入");
        int code = RunCore(args);
        Trace($"SelfTest.Run 结束，退出码 {code}");
        return code;
    }

    private static int RunCore(string[] args)
    {
        _tracing = true;
        // 版本记录重定向到临时目录：自检会真实固定版本，不得改动用户的 versions.json
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), App.SelfTestDataRootDirName);
            Directory.CreateDirectory(dir);
            Environment.SetEnvironmentVariable("DSHGUARD_DATA_DIR", dir);
            // 审计修正（2026-10-19，P2）：兜底再钉一次"默认值根"。App.OnStartup 已设，但 RunCore
            //   也可能被直接调用（不经 OnStartup）；两处都设是幂等的，而不设就会退回真实目录。
            GuardPaths.FixtureDefaultRoot = Path.Combine(Path.GetTempPath(), App.SelfTestDefaultsRootDirName);

            // 播种插件目录缓存：目录要走网络，网络一抖整片市场断言就假红。
            // 优先复用本机已有的目录缓存（部署目录或开发输出目录），都没有才走联网。
            try
            {
                string target = Path.Combine(dir, "Cache", "Market", "catalog.json");
                if (!File.Exists(target))
                {
                    // 只从"程序自己的目录"找缓存；不写死开发机路径（会编进发布 exe，
                    // 也违反"对外分发物不带个人专用路径"的要求）
                    string[] candidates =
                    {
                        Path.Combine(AppContext.BaseDirectory, "Cache", "Market", "catalog.json")
                    };
                    foreach (var src in candidates)
                    {
                        if (!File.Exists(src)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(src, target, true);
                        Trace($"已播种插件目录缓存：{src}");
                        break;
                    }
                }
            }
            catch { }
            Trace("版本记忆已重定向到临时目录：" + dir);
        }
        catch { }
        var log = new StringBuilder();
        var failures = new List<string>();
        var skips = new List<string>();
        int step = 0;

        void Check(string name, bool ok, string detail = "")
        {
            step++;
            log.AppendLine($"[{step:00}] {(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? " — " + detail : "")}");
            if (!ok) failures.Add(name);
        }

        /// <summary>
        /// 因环境不满足而**没验**的用例：记成 SKIP 而不是 PASS——不然报告会"全绿"地掩盖掉
        /// 一条从未真正跑过的功能验证。
        /// </summary>
        void Skip(string name, string reason)
        {
            step++;
            log.AppendLine($"[{step:00}] SKIP {name} — {reason}");
            skips.Add(name);
        }


        CheckFn checkFn = Check;

        MainWindow? w = null;
        try
        {
            Trace("构造 MainWindow");
            w = new MainWindow();
            Trace("MainWindow 构造完成，开始量算布局");
            w.LayoutForTest(960, 640);
            Trace("布局完成");

            var (cat, haveCatalog) = RunCoreUiChecks(w, checkFn, Skip);
            string pinKeep = RunVersionAndUpdateChecks(w, checkFn, Skip);
            RunSnapshotsChecks(w, checkFn, Skip);
            RunProcessAndStartupChecks(w, checkFn, Skip);
            RunPluginLifecycleChecks(w, checkFn, Skip, pinKeep);
            RunPluginSourcesChecks(w, checkFn, Skip);
            RunDiagnosticsAndThemeChecks(w, checkFn, Skip, cat, haveCatalog);
            RunTrendsAndDesktop15Checks(w, checkFn, Skip, () =>
            {
            // ── G″. 2.0.0 写命令按目标分发（SelfTest\SelfTest.DualTrack.cs）──
            RunDualTrackChecks(w, (n, ok, d) => Check(n, ok, d));

            // ── G‴. 2026-10-16 审计修复（SelfTest\SelfTest.AuditFixes.cs）──
            RunAuditFixChecks(w, (n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));

            // ── 2026-10-23 pnpm-workspace 失效补丁/占位构建项自检（SelfTest\SelfTest.PnpmRepair.cs）──
            RunPnpmRepairChecks((n, ok, d) => Check(n, ok, d));

            // ── 2026-11-05 P2：夹具 %TEMP 泄漏的回归断言（junction 先摘后删 / .bak / 报告编码）──
            //   skip 通道必传：其中源码扫描那条在单文件部署下读不到文件，必须真 SKIP 而不是红
            //   （§70 / 审计 M2 同口径）。上面那条 RunPnpmRepairChecks 没传 skip 是它自己的历史形态。
            RunFixtureLeakChecks((n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));

            // ── H″. 2.2.1 各批次（SelfTest\SelfTest.Batch221.cs）──
            RunBatch221Checks(w, (n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));

            // ── H‴. 2.3.0 综合管理：四域真管理（SelfTest\SelfTest.DshUnified.cs）──
            //   注意：这一组此前**从未被接进自检**，所以 CM-1~CM-16 一直是死代码；
            //   接上之后自检总数会从 988 涨到 ~1000+，属于补测而非回归。
            RunDshUnifiedSelfTests(w, (n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));

            // ── H⁗. 2.4.0 语义主题令牌 + MVVM + CC Switch 凭据收纳与导入（SelfTest\SelfTest.Frontend240.cs）──
            RunFrontend240Checks(w, (n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));

            // ── H5. 2.4.3 桌面端圆角统一、防卡死看门狗、Profile 占用解除与带 Logo 预设下拉（SelfTest\SelfTest.Desktop243.cs）──
            RunDesktop243Checks(w, (n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));

            // ── H6. 2.5+ 局内免安装热更新与本地用量成本统计（SelfTest\SelfTest.HotUpdate.cs / SelfTest.UsageStats.cs）──
            RunHotUpdateChecks((n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));
            RunUsageStatsChecks(w, (n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));
            });
        }
        catch (Exception ex)
        {
            log.AppendLine($"[XX] FAIL 自检异常 — {ex.GetType().Name}: {ex.Message}");
            log.AppendLine(ex.StackTrace);
            failures.Add("自检异常：" + ex.Message);
        }
            RunPluginCmdFailureChecks(checkFn, Skip);

            // ══════ 71. 启动前体检的取证文本（清单 · 盘上 · 命令 · 结论 一次落齐） ══════
            // 背景（2026-11-04，小蓝拍板的第三件）：启动前体检失败时，界面只点名"哪个包没装上"，
            //   日志里也只有零散几行 —— 复盘真正要回答的四件事（清单当初登记了什么、盘上现在还缺什么、
            //   那条安装命令到底跑没跑、跑成了没有）散在几十行里、对不上号，事后只能靠猜。
            // 本节钉死两件事：
            //   · 口径层：纯函数按四事实给出结论，且拒绝"退出码 0 = 补齐了"这种偷懒推断
            //     （命令没跑 ⇒ 写"未执行"，不写"退出码0=否"：那会把没做过的动作记成做过）；
            //   · 结构层：取证文本必须真的落盘（Logger.NoteDiagnosis，不是空实现的 Logger.Log），
            //     且落盘点必须在 try/catch 之后、installed 分支之前 ——
            //     放 try 之前 ⇒ 异常时事实还没定型，会把"没复核成"记成"已补齐"；
            //     放 installed 分支之后 ⇒ 补齐成功那轮不留证（"补齐了"也是结论）。
            RunPreflightEvidenceChecks(Check);
            RunPreflightEvidenceSourceChecks(Check, Skip);

            // ══════ 72. 卸载结论的取证文本（目录 · 清单 · 退出码 · 结论 一次落齐）与它的落盘接线 ══════
            // 背景（2026-11-05）：一次卸载成没成，复盘要能回答四件事 —— 哪个包、包目录还在不在、
            //   插件清单里还登记着吗、那条卸载命令跑成了没有。以前这四样散在几处各写各的：
            //   批量那条还手拼过一遍句子（口径不一致），取证文本写进了空实现的 Logger.Log（其实没落盘），
            //   "目录没了但清单里还登记着"的半卸载被写成了"卸干净了"（下次安装会照清单装回来）。
            // 本节钉死两件事：
            //   · 口径层：直接调真函数 UninstallEvidenceText，按四事实断结论；
            //     并钉住"只有 Clean 才算卸干净"这条总闸（调用点误传 removed=true 也会被压回 false）；
            //   · 结构层：两个调用点（批量 / 单个）都必须把取证文本交给会落盘的 Logger.NoteDiagnosis，
            //     而不是空实现的 Logger.Log；且落盘点必须在判定之后（事实先定型，再落证）。
            RunUninstallEvidenceChecks(Check);
            RunUninstallEvidenceSourceChecks(Check, Skip);

        log.AppendLine();
        log.AppendLine(failures.Count == 0
            ? $"===== 自检全部通过 ====={(skips.Count > 0 ? $"（{skips.Count} 项因环境未验证：{string.Join(" / ", skips)}）" : "")}"
            : $"===== 自检失败 {failures.Count} 项：{string.Join(" / ", failures)} =====");

        string text = log.ToString();
        // 审计修正（2026-10-19，报告链完整性）：原先两处写盘都是 `catch { }`，
        //   **磁盘满 / 路径无权限 / out 参数写错路径时报告一个字都没落盘，退出码却仍是 0** ——
        //   "退出码 0 = 全部通过"这条对外承诺就此失真，调用方（CI / 你手动）看到的通过没有任何证据。
        //   现在写盘失败一律并入失败清单并让退出码变 1：报告写不出来等于这次自检不可信。
        bool reportWriteFailed = false;
        string tempReport = Path.Combine(Path.GetTempPath(), "dshguard-selftest.txt");
        try
        {
            using var repMutex = new System.Threading.Mutex(false, "DSHGuard-Selftest-Report");
            bool hasRepLock = false;
            try
            {
                try { hasRepLock = repMutex.WaitOne(TimeSpan.FromSeconds(10)); }
                catch (System.Threading.AbandonedMutexException) { hasRepLock = true; }
                File.WriteAllText(tempReport, text, ReportFileEncoding);
            }
            finally
            {
                if (hasRepLock) App.ReleaseSingleInstance(repMutex, owns: true);
            }
        }
        catch (Exception ex)
        {
            reportWriteFailed = true;
            failures.Add($"报告写盘失败（{tempReport}）：{ex.GetType().Name}: {ex.Message}");
        }
        try { Console.Out.Write(text); Console.Out.Flush(); } catch { }

        // 可选：`--selftest-out <文件>` 把完整报告另存一份到指定位置。
        //   发布版是 WinExe、没有控制台，默认报告只落在 %TEMP%\dshguard-selftest.txt；
        //   需要把报告交给别人看（或放进共享目录）时用这个参数，省得去翻临时目录。
        string outPath = "";
        try
        {
            int oi = Array.FindIndex(args, a => a.Equals("--selftest-out", StringComparison.OrdinalIgnoreCase));
            if (oi >= 0 && oi + 1 < args.Length)
            {
                outPath = args[oi + 1];
                // 与默认报告 / stdout 同编码（共用 ReportFileEncoding）：三路统一无 BOM，
                //   「同一份内容两种编码」就是 BOM 计数坑（1111 vs 1112）的根因。P2 2026-11-05。
                File.WriteAllText(Path.GetFullPath(outPath), text, ReportFileEncoding);
            }
        }
        catch (Exception ex)
        {
            reportWriteFailed = true;
            failures.Add($"--selftest-out 报告写盘失败（{outPath}）：{ex.GetType().Name}: {ex.Message}");
        }

        // 写盘失败（若有）必须回填：报告内容此刻已在盘上/已进 stdout，但失败结论只能追加，
        //   否则"退出码 1 而报告末尾仍写全部通过"又是一次自相矛盾。
        if (reportWriteFailed)
        {
            string tail = $"{Environment.NewLine}===== 自检失败 {failures.Count} 项：{string.Join(" / ", failures)} =====";
            try { Console.Out.Write(tail); Console.Out.Flush(); } catch { }
            try { File.AppendAllText(tempReport, tail + Environment.NewLine, new UTF8Encoding(false)); } catch { }
        }

        return failures.Count == 0 ? 0 : 1;
    }


    internal delegate void CheckFn(string name, bool ok, string detail = "");

    /// <summary>
    /// 这份锁文件文本里有没有"可比的插件清单"（`importers:` 下的依赖段）——只在自检里用来把
    /// "确实未变化"与"根本无法比较"分开核对；正式代码里按同样规则判定的是
    /// <see cref="SnapshotManager.HasImporterDeps"/>。
    /// </summary>
    static bool LockHasDeps(string? text)
        => !string.IsNullOrWhiteSpace(text) && text!.Contains("importers:", StringComparison.Ordinal);

}
