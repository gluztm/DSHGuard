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
    private static void RunProcessAndStartupChecks(
        MainWindow w, CheckFn Check, Action<string, string> Skip)
    {
            // ══════ 25. 第 40 批（末位用例）：筛选弹层跟随窗口 ══════
            // 放在最后：这一条需要把窗口真正显示出来（Popup 要有可见的放置目标），
            // 而前面的"非显示窗口"用例依赖它没有句柄，所以顺序不能颠倒。
            w.OpenFilterPopupForTest();
            bool popupOpened = w.FilterPopupOpenForTest;
            w.CloseFilterPopupsForTest();
            Check("筛选弹层能被统一收起（最小化/托盘/换页都会调它）",
                popupOpened && !w.FilterPopupOpenForTest,
                $"打开={popupOpened} → 收起后={w.FilterPopupOpenForTest}");
            w.OpenFilterPopupForTest();
            w.WindowState = WindowState.Minimized;      // 走真实最小化路径
            PumpUntil(() => false, 200);
            Check("最小化窗口时筛选弹层跟着收起（不会留在桌面上）",
                !w.FilterPopupOpenForTest,
                $"最小化后 IsOpen={w.FilterPopupOpenForTest}");
            w.WindowState = WindowState.Normal;
            w.HideAfterTest();

            // ══════ 26. 第 41 批：启动等待判死 / 毛玻璃优化 ══════
            Check("启动等待：端口就绪或进程已死都该停止空等（不空等满 180 秒）",
                ProcessManager.ShouldStopWaiting(false, true) && ProcessManager.ShouldStopWaiting(true, false) &&
                !ProcessManager.ShouldStopWaiting(false, false),
                "就绪/进程死了 → 停；否则继续等");

            // 毛玻璃着色去重：同样的颜色不该反复下发（每次下发都会让 DWM 重新合成，是"发飘"的来源之一）
            w.EnsureShownForTest();
            BlurHelper.ResetTintCountersForTest();
            BlurHelper.SetTint(w, 0x1E, 0x12, 0x16, 0x1E);
            BlurHelper.SetTint(w, 0x1E, 0x12, 0x16, 0x1E);
            Check("毛玻璃着色同样值只下发一次（省合成、少发飘）",
                BlurHelper.TintApplies == 1 && BlurHelper.TintSkips == 1,
                $"下发 {BlurHelper.TintApplies} 次 / 跳过 {BlurHelper.TintSkips} 次");
            BlurHelper.ForgetLastTintForTest();
            BlurHelper.SetTint(w, 0x14, 0xEE, 0xEF, 0xF3);
            Check("换主题换颜色时会重新下发",
                BlurHelper.TintApplies == 2, $"累计下发 {BlurHelper.TintApplies} 次");

            // 毛玻璃开关：设置往返（老机器关掉后要能记住）
            var keepAcrylic = w.AcrylicSettingForTest;
            w.SetAcrylicSettingForTest(false);
            var reloadedSettings = new SettingsManager();
            reloadedSettings.Load();
            Check("毛玻璃开关能存能读（关掉之后仍是关的）",
                !reloadedSettings.AcrylicEnabled, $"写入 false → 读回 {reloadedSettings.AcrylicEnabled}");
            w.SetAcrylicSettingForTest(keepAcrylic);
            var reloaded2 = new SettingsManager();
            reloaded2.Load();
            Check("毛玻璃开关恢复原值",
                reloaded2.AcrylicEnabled == keepAcrylic, $"恢复为 {reloaded2.AcrylicEnabled}");
            w.HideAfterTest();

            // ══════ 27. 版本 1.2：启动失败回空闲态的三态互斥 / 配置文件死链接体检 ══════
            // 现场 bug：启动失败后「一键启动引擎」和「正在加载...」同时留在界面上。
            int VisibleCount((Visibility Idle, Visibility Running, Visibility Loading) p)
                => (p.Idle == Visibility.Visible ? 1 : 0) + (p.Running == Visibility.Visible ? 1 : 0)
                 + (p.Loading == Visibility.Visible ? 1 : 0);

            w.ShowRunningForTest(false);                  // 先归到空闲态
            var panelsIdle = w.MainPanelsForTest();
            w.ShowLoadingForTest(true, 42);               // 进入加载态
            var panelsLoading = w.MainPanelsForTest();
            w.ShowLoadingForTest(false);                  // 启动失败/超时 → 直接回空闲态
            var panelsBack = w.MainPanelsForTest();

            Check("加载态只显示加载条，另两个按钮收起来",
                panelsLoading.Loading == Visibility.Visible && panelsLoading.Idle == Visibility.Collapsed &&
                panelsLoading.Running == Visibility.Collapsed,
                $"空闲={panelsLoading.Idle} 运行={panelsLoading.Running} 加载={panelsLoading.Loading}");
            Check("启动失败回到空闲态时加载条一并收起（不会再两个按钮叠在一起）",
                panelsBack.Idle == Visibility.Visible && panelsBack.Loading == Visibility.Collapsed &&
                panelsBack.Running == Visibility.Collapsed,
                $"空闲={panelsBack.Idle} 运行={panelsBack.Running} 加载={panelsBack.Loading}");
            Check("三种状态下可见的服务按钮始终只有一个",
                VisibleCount(panelsIdle) == 1 && VisibleCount(panelsLoading) == 1 && VisibleCount(panelsBack) == 1,
                $"{VisibleCount(panelsIdle)} / {VisibleCount(panelsLoading)} / {VisibleCount(panelsBack)}");

            // 配置文件死链接体检：造一个「目标已消失」的模块联接，应能检出并接回真实位置
            string probeRoot = Path.Combine(Path.GetTempPath(), "dshguard-links-" + Guid.NewGuid().ToString("N"));
            // link 声明上提到 try 外（初值空串）：finally 的 CleanupJunctionFixture 要拿它先摘联接；
            //   不在 finally 里重拼路径 —— 两处拼法就是两份真相。空串时 helper 自动跳过摘联接那步。
            string link = "";
            try
            {
                string profilesDir = Path.Combine(probeRoot, "profiles");
                string liveTarget = Path.Combine(profilesDir, "node_modules", "demo-mod");
                string doomed = Path.Combine(probeRoot, "gone", "demo-mod");
                link = Path.Combine(profilesDir, "web", "node_modules", "demo-mod");
                Directory.CreateDirectory(liveTarget);
                Directory.CreateDirectory(doomed);
                Directory.CreateDirectory(Path.GetDirectoryName(link)!);
                bool linked = ProfileHealth.CreateJunctionForTest(link, doomed);
                Directory.Delete(Path.Combine(probeRoot, "gone"), recursive: true);   // 目标消失 → 联接变死

                var brokenLinks = ProfileHealth.FindBrokenModuleLinks(profilesDir);
                Check("能找出指向已消失位置的模块链接",
                    linked && brokenLinks.Count == 1 && brokenLinks[0].Name == "demo-mod",
                    $"联接建立={linked} 检出={brokenLinks.Count}");

                int repaired = ProfileHealth.RepairBrokenModuleLinks(profilesDir, brokenLinks, out string fixDetail);
                bool resolves = false;
                try { resolves = Directory.Exists(link); } catch { }
                var stillBroken = ProfileHealth.FindBrokenModuleLinks(profilesDir);
                Check("接回之后链接能重新解析、体检也不再报失效",
                    repaired == 1 && resolves && stillBroken.Count == 0,
                    $"{fixDetail}｜解析={resolves} 剩余={stillBroken.Count}");
            }
            finally
            {
                // 树里含一个目录联接（link → doomed），必须先摘联接再删根：
                //   裸 recursive:true 会停在骨架，留下 dshguard-links-<guid> 空壳（P2 2026-11-05，
                //   判据同 SelfTest.PnpmRepair.cs 四组阳性；语义收进 SelfTest.CleanupJunctionFixture）。
                CleanupJunctionFixture(link, probeRoot);
            }

            // ══════ 28. 版本 1.3：关掉毛玻璃后的窗口底色 / 左侧导航文字居中 ══════
            // 现场 bug：关掉「毛玻璃背景」后分层窗口整窗透空，桌面壁纸直接透进来。
            w.SetAcrylicStateForTest(false);
            string solidBg = w.RootBackdropForTest();
            w.SetAcrylicStateForTest(true);
            string glassBg = w.RootBackdropForTest();
            w.SetAcrylicStateForTest(true);

            var solidParts = solidBg.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var glassParts = glassBg.Split(',', StringSplitOptions.RemoveEmptyEntries);
            Check("关掉毛玻璃后窗口底色不透明（不再整窗透空、壁纸透进来）",
                solidParts.Length == 3 && solidParts.All(c => c.StartsWith("#FF", StringComparison.OrdinalIgnoreCase)),
                solidBg);
            Check("开着毛玻璃时窗口底色仍是半透明（系统材质能透出来）",
                glassParts.Length == 3 && glassParts.All(c => !c.StartsWith("#FF", StringComparison.OrdinalIgnoreCase)),
                glassBg);
            Check("不透明版与半透明版只有透明度不同（色相一致）",
                solidParts.Length == 3 && glassParts.Length == 3 &&
                solidParts.Select(c => c.Substring(3)).SequenceEqual(glassParts.Select(c => c.Substring(3))),
                $"{solidBg} ｜ {glassBg}");

            // 导航文字居中的版本做过一次，评审时认为不好看 → 保留左对齐；这条断言把决定钉住，防止以后再"优化"回去
            Check("左侧导航八项保持左对齐（居中版已按意见回滚；1.4 加了「趋势」这项，随之从七项变八项）",
                w.NavLabelCenteredCountForTest() == 0, $"居中 {w.NavLabelCenteredCountForTest()}/8（应为 0）");

            // 状态行：与其他行一样左对齐；运行中不再缀「（外部）」
            w.ShowRunningForTest(true);
            string runningText = w.StatusTextForTest();
            w.ShowRunningForTest(false);
            // 2.3.1：状态行文案由「引擎运行中」改成「Web 版运行中」（与「桌面版」这一侧对称）。
            Check("Web 版运行中的状态行左对齐、且不再带「（外部）」后缀",
                !w.StatusRowCenteredForTest() && runningText.StartsWith("Web 版运行中", StringComparison.Ordinal)
                && !runningText.Contains("外部", StringComparison.Ordinal),
                $"居中={w.StatusRowCenteredForTest()} ｜ 文案「{runningText}」");

            // 开关轨道色：日间关=浅灰、开=绿；夜间关=深灰、开=绿
            // （原来模板用颜色动画切轨道色，动画时钟把画刷钉住 → 映射表跳过 → 日间也是夜间深灰）
            w.ApplyThemeForTest(false);
            string dayOff = w.SwitchTrackColorForTest("AutoStartToggle", false);
            string dayOn = w.SwitchTrackColorForTest("AutoBrowseToggle", true);
            w.ApplyThemeForTest(true);
            string nightOff = w.SwitchTrackColorForTest("AutoStartToggle", false);
            string nightOn = w.SwitchTrackColorForTest("AcrylicToggle", true);
            Check("日间模式下开关轨道是浅灰（关）/ 绿（开），不再停在夜间深灰",
                dayOff == "#FFD2D3D8" && dayOn == "#FF34C759", $"关={dayOff} 开={dayOn}");
            Check("夜间模式下开关轨道是深灰（关）/ 绿（开）",
                nightOff == "#FF3A3A3C" && nightOn == "#FF34C759", $"关={nightOff} 开={nightOn}");

            // 彩蛋第二条保留括号里的心理活动（同时包含拓展 DeepSeek 梗句）
            var eggs = Mascot.EggLinesForTest();
            Check("第二条彩蛋保留括号心理活动且彩蛋池已扩容",
                eggs.Length >= 7 && eggs[1].EndsWith("（别说这个）", StringComparison.Ordinal), eggs[1]);

            // ══════ 29. 版本 1.5：弹窗不成屏霸 / 入口地址与就绪判定 / 单实例锁不再崩 ══════
            // 弹窗：即使写入数十行堆栈也不能高于屏幕，正文需可滚动、按钮必须可见（现场：无法关闭，只能使用任务管理器）
            string longMsg = string.Join("\n", Enumerable.Range(0, 120).Select(i => $"[stderr]     at frame {i}"));
            var (cardH, limit, hasScroll, buttonsVisible) = GuardDialog.LongMessageProbeForTest(longMsg, dark: true);
            Check("超长消息的对话框不出屏：高度受限 + 正文可滚动 + 按钮可见",
                cardH <= limit + 1 && hasScroll && buttonsVisible,
                $"卡片高 {cardH:0}px / 上限 {limit:0}px；可滚动={hasScroll} 按钮可见={buttonsVisible}");

            // 失败弹窗用规范短话：不含堆栈行、长度可控、给出原因与处理方式
            string dlgShort = StartupCause.DialogText(
                "Error [ERR_MODULE_NOT_FOUND]: Cannot find package '@deepseek-ai/dsh-client-ui-conversation'",
                "[stderr]     at updateError (file:///C:/...)\n[stderr]     at Entry._init (...)", 180);
            Check("失败弹窗是规范短话：不含堆栈行、长度 ≤ 200 字、有原因与处理方式",
                dlgShort.Length <= 200 && !dlgShort.Contains("    at ") &&
                dlgShort.Contains("原因：") && dlgShort.Contains("处理方式："),
                $"长度 {dlgShort.Length}");

            // 1.1.9 改口径：这类失败重试无用，翻译必须简短规范（不再劝人反复重试）
            Check("「内部组件解析不到」翻译成一句规范短语，且不劝人反复重试",
                StartupCause.Describe("Cannot find package '@deepseek-ai/dsh-client-ui-conversation'") == "引擎自带组件与当前配置文件不匹配" &&
                !StartupCause.Describe("Cannot find package '@deepseek-ai/dsh-client-ui-conversation'").Contains("再点"),
                StartupCause.Describe("Cannot find package '@deepseek-ai/dsh-client-ui-conversation'"));
            Check("端口占用 / 网络不通 / 权限问题各翻译成一句规范短语",
                StartupCause.Describe("Error: listen EADDRINUSE: address already in use :::3080") == "端口被其他程序占用" &&
                StartupCause.Describe("npm ERR! network ETIMEDOUT") == "网络未连通，或下载被拦截" &&
                StartupCause.Describe("Error: EACCES: permission denied") == "权限不足" &&
                StartupCause.Describe("") == "原因不明",
                "四种签名各一句");

            // 就绪判定（探的是干净地址）：404=还没注册完；401=已注册可开；2xx/3xx=能直接看；其余不算
            Check("就绪判定：404 未就绪 / 401 已注册 / 2xx 可以开 / 5xx 不算",
                !NetworkHelper.IsRegistered(404) && NetworkHelper.IsRegistered(401) &&
                NetworkHelper.IsRegistered(200) && NetworkHelper.IsRegistered(302) &&
                !NetworkHelper.IsRegistered(403) && !NetworkHelper.IsRegistered(500) &&
                !NetworkHelper.IsRegistered(0),
                "404/401/200/302/403/500/0 七种状态");
            Check("环回地址把 localhost 归一成 127.0.0.1（避免解析成 ::1 连不上）",
                NetworkHelper.NormalizeLoopback("http://localhost:3080/?token=x").StartsWith("http://127.0.0.1:", StringComparison.Ordinal),
                NetworkHelper.NormalizeLoopback("http://localhost:3080/?token=x"));
            Check("干净地址回 401 时立即算就绪（不再空等）",
                RunOffUi(() => NetworkHelper.WaitUntilHttpReadyAsync(
                    "http://127.0.0.1:3080/", 5000, _ => Task.FromResult(401))),
                "注入 401 探测 → 立即就绪");
            Check("一直是 404（还在注册）时不判就绪",
                !RunOffUi(() => NetworkHelper.WaitUntilHttpReadyAsync(
                    "http://127.0.0.1:3080/", 300, _ => Task.FromResult(404))),
                "注入 404 探测 + 短超时 → 判定未就绪");

            // 单实例锁：第二个实例并不持有它，释放不能抛出异常（现场：无法关闭，只能强制结束进程）
            Check("没持锁时释放单实例锁不抛异常（第二实例关窗不再崩）",
                !App.ReleaseSingleInstance(new System.Threading.Mutex(false, "DSHGuard-Selftest-Probe"), owns: false) &&
                !App.ReleaseSingleInstance(new System.Threading.Mutex(false, "DSHGuard-Selftest-Probe2"), owns: true),
                "未持有 → 直接返回；误传 owns=true → 内部捕获、不抛");
            var ownedMutex = new System.Threading.Mutex(true, "DSHGuard-Selftest-" + Guid.NewGuid().ToString("N"), out bool mutexCreated);
            Check("真正持锁时能正常释放",
                mutexCreated && App.ReleaseSingleInstance(ownedMutex, owns: true), $"created={mutexCreated}");
            ownedMutex.Dispose();

            // ══════ 30. 版本 1.1：首开不再 404 / 托管判定接线 / 卸载窗 ══════
            Check("就绪判定把 404 当作「未就绪」（webserver 注册前对一切请求回 404）",
                !NetworkHelper.IsRegistered(404) && NetworkHelper.IsRegistered(401) &&
                NetworkHelper.IsRegistered(200) && !NetworkHelper.IsRegistered(500),
                "404=否；401=是（已注册可开）；200=是；500=否");
            Check("就绪探测永远打干净地址（绝不替浏览器用掉一次性令牌）",
                NetworkHelper.ChooseProbeUrl("http://127.0.0.1:3080/?token=abc", 3080) == "http://127.0.0.1:3080/" &&
                !NetworkHelper.ChooseProbeUrl("http://127.0.0.1:3080/?token=abc", 3080).Contains("token=", StringComparison.Ordinal),
                NetworkHelper.ChooseProbeUrl("http://127.0.0.1:3080/?token=abc", 3080));

            // 终止路由：托管时必须先问，其余按档走（第 39 批漏掉这一步 → 「关引擎连带关壳」复发）
            Check("终止路由：托管 → 必先询问；不托管 → 按档走",
                ProcessManager.PlanTerminate(true, false) == ProcessManager.TerminateRoute.AskHosted &&
                ProcessManager.PlanTerminate(true, true) == ProcessManager.TerminateRoute.AskHosted &&
                ProcessManager.PlanTerminate(false, false) == ProcessManager.TerminateRoute.Tier1 &&
                ProcessManager.PlanTerminate(false, true) == ProcessManager.TerminateRoute.Tier2,
                "hosted×secondTier 四种组合");

            // 卸载窗：主程序同款界面，**三个互斥选项**（全部清空 / 删除缓存 / 只删除主程序）+ 取消
            Check("--uninstall 被识别为卸载界面模式",
                SelfTest.ShouldUninstall(new[] { "--uninstall" }) && !SelfTest.ShouldUninstall(new[] { "--selftest" }),
                "--uninstall / --selftest");
            try
            {
                var un = new UninstallWindow(engineRunning: false);
                var (keepLabel, wipeLabel, okLabel, cancelLabel) = un.LayoutForTest();
                Check("卸载窗：两个单选（保留数据 / 连文件夹全删）+ 卸载/取消",
                    keepLabel == UninstallPlan.KeepDataLabel && wipeLabel == UninstallPlan.DeleteAllLabel &&
                    okLabel == "卸载" && cancelLabel == "取消",
                    $"单选「{keepLabel}」「{wipeLabel}」；按钮 {okLabel}/{cancelLabel}");

                Check("卸载窗：默认选「保留数据」（最保守）",
                    un.SelectedForTest() == UninstallMode.AppOnly, un.SelectedForTest().ToString());

                un.CheckForTest(false);
                Check("卸载窗：选「全部删除」= 连程序文件夹一起删",
                    un.SelectedForTest() == UninstallMode.Everything, un.SelectedForTest().ToString());
                un.CheckForTest(true);
                Check("卸载窗：切回「保留数据」= 只删主程序（单选原生互斥、不挂事件 ⇒ 不会闪退）",
                    un.SelectedForTest() == UninstallMode.AppOnly, un.SelectedForTest().ToString());
                un.Close();
            }
            catch (Exception ex)
            {
                Check("卸载窗：两个单选（保留数据 / 连文件夹全删）+ 卸载/取消", false, ex.Message);
            }

            Check("卸载方案：保留数据 ⇄ 全部删除 的映射（界面只问这一件事）",
                UninstallPlan.FromKeepData(true) == UninstallMode.AppOnly &&
                UninstallPlan.FromKeepData(false) == UninstallMode.Everything &&
                UninstallPlan.DeleteDataArg(UninstallPlan.FromKeepData(true)) == "" &&
                UninstallPlan.ModeArg(UninstallPlan.FromKeepData(false)) == "all",
                UninstallPlan.KeepDataLabel);

            Check("卸载方案：保留用户文件 ⇄ 全部清空的映射（界面只问这一件事）",
                UninstallPlan.FromKeepUserFiles(true) == UninstallMode.AppOnly &&
                UninstallPlan.FromKeepUserFiles(false) == UninstallMode.Everything &&
                UninstallPlan.DeleteDataArg(UninstallPlan.FromKeepUserFiles(true)) == "" &&
                UninstallPlan.ModeArg(UninstallPlan.FromKeepUserFiles(false)) == "all",
                UninstallPlan.KeepFilesLabel);

            // 重置 DSH 配置：新机器上"回滚"是空头支票，重置才是正路（2026-09-13 现场）
            string t35 = Path.Combine(Path.GetTempPath(), "dshguard-reset-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string fake = Path.Combine(t35, "profiles", "web");
                Check("全新机器判定：目录不存在 / 没有插件清单都算「从没跑过 DSH」",
                    ProfileReset.LooksBrandNew(fake), fake);
                Directory.CreateDirectory(Path.Combine(fake, "node_modules"));
                Check("只有 node_modules、尚无配置清单，仍算全新机器",
                    ProfileReset.LooksBrandNew(fake), "空 node_modules 仍算新");
                File.WriteAllText(Path.Combine(fake, "package.json"), "{\"name\":\"dsh-profile-web\"}");
                Check("写了配置清单之后：不算新机器，且能数出插件数",
                    !ProfileReset.LooksBrandNew(fake) && ProfileReset.CountPlugins(fake) == 0,
                    $"全新={ProfileReset.LooksBrandNew(fake)} 插件={ProfileReset.CountPlugins(fake)}");

                var (ok, detail) = ProfileReset.MoveAside(fake);
                Check("重置 = 把配置目录整体搬走（不删），旧配置留成 .bak-时间戳",
                    ok && !Directory.Exists(fake) &&
                    Directory.GetDirectories(Path.GetDirectoryName(fake)!).Any(d => d.Contains(".bak-")),
                    detail);
                Check("搬走后再判：又是「全新机器」（引擎下次启动会自己重建）",
                    ProfileReset.LooksBrandNew(fake), $"全新={ProfileReset.LooksBrandNew(fake)}");
            }
            finally { try { Directory.Delete(t35, true); } catch { } }

            // 回退候选：不能给出本机根本没有的版本（现场：给 0.1.5 推荐 0.1.1-rc.2）
            Check("版本排序权重：0.1.5-rc.2 > 0.1.5-rc.1 > 0.1.1-rc.2",
                VersionMemory.VersionRank("0.1.5-rc.2") > VersionMemory.VersionRank("0.1.5-rc.1") &&
                VersionMemory.VersionRank("0.1.5-rc.1") > VersionMemory.VersionRank("0.1.1-rc.2") &&
                VersionMemory.VersionRank("0.1.5") > VersionMemory.VersionRank("0.1.5-rc.9"),
                $"{VersionMemory.VersionRank("0.1.5-rc.2"):0} / {VersionMemory.VersionRank("0.1.5-rc.1"):0} / {VersionMemory.VersionRank("0.1.1-rc.2"):0}");

            // 卸载方案（纯函数）：三种模式各自删什么、以及"绝不碰 DSH 配置文件"
            Check("卸载方案：全部清空连程序目录一起删，其余两种保留目录",
                UninstallPlan.DeletesAppFolder(UninstallMode.Everything) &&
                !UninstallPlan.DeletesAppFolder(UninstallMode.WithCache) &&
                !UninstallPlan.DeletesAppFolder(UninstallMode.AppOnly),
                "all=删目录 / cache、app=留目录");
            Check("卸载方案：删除清单正确（只删主程序=什么都不删）",
                UninstallPlan.DataDirs(UninstallMode.Everything).Length == 5 &&
                UninstallPlan.DataDirs(UninstallMode.WithCache).SequenceEqual(new[] { "Cache" }) &&
                UninstallPlan.DataDirs(UninstallMode.AppOnly).Length == 0 &&
                UninstallPlan.DeleteDataArg(UninstallMode.AppOnly) == "" &&
                UninstallPlan.ModeArg(UninstallMode.Everything) == "all",
                $"全部={string.Join("/", UninstallPlan.DataDirs(UninstallMode.Everything))} 缓存={string.Join("/", UninstallPlan.DataDirs(UninstallMode.WithCache))}");
            Check("卸载方案：任何模式都不动 DSH 的配置文件目录",
                UninstallPlan.DataDirs(UninstallMode.Everything).All(d => d is "Cache" or "Config" or "Logs" or "Snapshots" or "Tools") &&
                UninstallPlan.Hint(UninstallMode.Everything).Contains("不动 DSH 的配置文件"),
                UninstallPlan.Hint(UninstallMode.Everything));
            Check("卸载方案：命令行模式名解析（认不出按最保守的只删主程序）",
                UninstallPlan.Parse("all") == UninstallMode.Everything &&
                UninstallPlan.Parse("cache") == UninstallMode.WithCache &&
                UninstallPlan.Parse("garbage") == UninstallMode.AppOnly &&
                UninstallPlan.Parse("") == UninstallMode.AppOnly,
                "all / cache / garbage / 空");

            // ══════ 31. 版本 1.1.6/1.1.7：路径页引擎置顶 / 悬停半屏预览跟鼠标 / 文案规范化 ══════
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("paths");
            w.LayoutForTest(960, 640);
            double YOf(string name)
                => w.FindName(name) is FrameworkElement fe
                    ? fe.TranslatePoint(new Point(0, 0), (UIElement)w.Content).Y
                    : double.NaN;
            Check("路径页：引擎配置提到最上面（它在程序位置之上）",
                YOf("PathProfileBox") < YOf("PathExeBox") &&
                YOf("PathExeBox") < YOf("PathLogsBox") && YOf("PathLogsBox") < YOf("PathSnapBox"),
                $"引擎={YOf("PathProfileBox"):0} 程序={YOf("PathExeBox"):0} 记录={YOf("PathLogsBox"):0} 快照={YOf("PathSnapBox"):0}");

            // 文案规范化：右栏事件面板叫「事件信息」，旧名不再出现在界面文字里
            w.ShowViewForTest("status");
            w.LayoutForTest(960, 640);
            string windowText = CollectText((DependencyObject)w.Content);
            Check("事件面板标题是「事件信息」（旧名不再出现）",
                windowText.Contains("事件信息") && !windowText.Contains("最近事件"),
                $"含「事件信息」={windowText.Contains("事件信息")} 含旧名={windowText.Contains("最近事件")}");

            // 悬停预览：约界面一半大小、不吃鼠标、整块留在窗口内；点进去的放大层保持不变（既有断言在验）
            Border? thumbHolder = null;
            void FindHolder(DependencyObject o)
            {
                if (thumbHolder != null) return;
                if (o is Border b && Math.Abs(b.Width - 84) < 0.5 && Math.Abs(b.Height - 54) < 0.5 &&
                    b.Cursor == System.Windows.Input.Cursors.Hand)
                { thumbHolder = b; return; }
                int n = VisualTreeHelper.GetChildrenCount(o);
                for (int i = 0; i < n; i++) FindHolder(VisualTreeHelper.GetChild(o, i));
            }
            var previewPlugin = new PluginMarket.MarketPlugin
            { Name = "自检-预览", Owner = "test", RepoUrl = "https://github.com/test/repo" };
            previewPlugin.Screenshots.Add("https://example.com/preview.png");
            var previewCard = w.BuildMarketCardForTest(previewPlugin);
            FindHolder(previewCard);
            if (thumbHolder == null)
            {
                Skip("悬停半屏预览（尺寸/不吃鼠标/不出界）", "这张样本卡片里没找到缩略图，本条未验证");
            }
            else
            {
                var probeBmp = new WriteableBitmap(2, 2, 96, 96, PixelFormats.Pbgra32, null);
                w.ShowThumbPreview(probeBmp, thumbHolder);
                var (vis, pw, ph, hit, hasSrc, left, top) = w.ThumbPreviewForTest();
                Check("悬停预览：浮出、有图、且不吃鼠标（不然会把自己的 MouseLeave 吃掉）",
                    vis && hasSrc && !hit, $"可见={vis} 有图={hasSrc} 吃鼠标={hit}");
                Check("悬停预览：尺寸约界面一半（1000×660 → 500×330）",
                    Math.Abs(pw - 500) < 1 && Math.Abs(ph - 330) < 1, $"{pw:0}×{ph:0}");
                Check("悬停预览：整块留在窗口内（不出界）",
                    left >= 8 && top >= 8 && left + pw <= 960 - 7 && top + ph <= 640 - 7,
                    $"位置 {left:0},{top:0} 尺寸 {pw:0}×{ph:0}");
                // 跟鼠标：预览贴着光标走，不是钉死在缩略图旁边
                w.FollowThumbPreview(new Point(100, 80));
                var (_, _, _, _, _, fl, ft) = w.ThumbPreviewForTest();
                w.FollowThumbPreview(new Point(200, 160));
                var (_, _, _, _, _, fl2, ft2) = w.ThumbPreviewForTest();
                Check("悬停预览：跟着鼠标走（光标移 100px，预览跟着移 100px）",
                    Math.Abs(fl2 - fl - 100) < 1 && Math.Abs(ft2 - ft - 80) < 1,
                    $"({fl:0},{ft:0}) → ({fl2:0},{ft2:0})");
                w.FollowThumbPreview(new Point(955, 635));      // 光标到右下角：应翻到左上方且不越界
                var (_, _, _, _, _, el, et) = w.ThumbPreviewForTest();
                Check("悬停预览：光标贴到右下角时翻到左上方，仍不出界",
                    el >= 8 && et >= 8 && el + pw <= 960 - 7 && et + ph <= 640 - 7,
                    $"位置 {el:0},{et:0} 尺寸 {pw:0}×{ph:0}");
                Check("缩略图不再挂悬停文字提示（旧写法置空 ToolTip 会留下一个没展开的白色小方框）",
                    thumbHolder.ToolTip == null, $"气泡={thumbHolder.ToolTip ?? "(空)"}");
                w.HideThumbPreview();
                var afterHide = w.ThumbPreviewForTest();
                Check("悬停预览：移开就收起（缩略图始终不挂悬停气泡，不会留白色小方框）",
                    !afterHide.Visible && thumbHolder.ToolTip == null,
                    $"可见={afterHide.Visible} 气泡={(thumbHolder.ToolTip ?? "(空)")}");
            }

            // ══════ 32. 版本 1.1.8：入口地址（不再误报橙色）/ 进度条平滑推进 ══════

            // 入口地址说明：只有「本程序自己启动却始终未等到口令」才算异常
            Check("入口地址：拿到带口令地址时只记普通信息（不是橙色告警）",
                MainWindow.EntryNote(hasToken: true, external: false).Kind == MainWindow.EventKind.Info,
                MainWindow.EntryNote(true, false).Text);
            Check("入口地址：引擎不是本程序启动的，拿不到口令也只记普通信息（每次点启动都报橙色的根因）",
                MainWindow.EntryNote(hasToken: false, external: true).Kind == MainWindow.EventKind.Info,
                MainWindow.EntryNote(false, true).Text);
            Check("入口地址：本程序启动却一直没等到口令，才记橙色且给可照做的动作",
                MainWindow.EntryNote(hasToken: false, external: false).Kind == MainWindow.EventKind.Warn &&
                MainWindow.EntryNote(false, false).Text.Contains("终止引擎"),
                MainWindow.EntryNote(false, false).Text);
            Check("这两种说明在面板上按灰白显示（不是告警橙）",
                MainWindow.EventColor(MainWindow.EntryNote(true, false).Kind) == MainWindow.EventColor(MainWindow.EventKind.Info) &&
                MainWindow.EventColor(MainWindow.EntryNote(false, true).Kind) != MainWindow.EventColor(MainWindow.EventKind.Warn),
                $"拿到口令={MainWindow.EventColor(MainWindow.EntryNote(true, false).Kind)}，" +
                $"外部引擎={MainWindow.EventColor(MainWindow.EntryNote(false, true).Kind)}，" +
                $"告警橙={MainWindow.EventColor(MainWindow.EventKind.Warn)}");

            // 入口地址等待：值一出现立刻返回；一直不出现就按超时返回，不把启动卡死
            int reads = 0;
            bool gotEntry = RunOffUi(() => MainWindow.WaitForEntryUrlAsync(
                () => ++reads >= 3 ? "http://127.0.0.1:3080/?token=abc" : "", 2000));
            Check("入口地址等待：引擎一打印就立刻拿到（端口就绪早于打印，必须等它一下）",
                gotEntry && reads <= 6, $"读 {reads} 次，拿到={gotEntry}");
            var entrySw = System.Diagnostics.Stopwatch.StartNew();
            bool noEntry = RunOffUi(() => MainWindow.WaitForEntryUrlAsync(() => "", 300));
            Check("入口地址等待：一直没打印就按超时返回（有界，不卡住启动）",
                !noEntry && entrySw.ElapsedMilliseconds >= 250 && entrySw.ElapsedMilliseconds < 2500,
                $"超时 {entrySw.ElapsedMilliseconds}ms");

            // 启动命令始终由守护壳掌控浏览器交接
            Check("启动命令始终带 --no-open（引擎不会自己再开一个浏览器）",
                ProcessManager.BuildArgs(3080).Contains("--no-open", StringComparison.Ordinal),
                ProcessManager.BuildArgs(3080));

            // 蠕行曲线：单调递增、恒不超过 99%（100% 只留给完成信号）
            bool creepMono = true;
            double prevCreep = -1;
            for (double s = 0; s <= 300; s += 5)
            {
                double c = StartupProgress.Creep(s);
                if (c < prevCreep) creepMono = false;
                prevCreep = c;
            }
            Check("卡住时的蠕行曲线单调递增、且永远到不了 100%",
                creepMono && StartupProgress.Creep(180) > 85 && StartupProgress.Creep(1e6) <= StartupProgress.CreepCap,
                $"60s={StartupProgress.Creep(60):0.#}% 180s={StartupProgress.Creep(180):0.#}% 上限={StartupProgress.CreepCap}%");
            Check("等待端口的目标值渐近到 88%（不假装知道真实进度）",
                StartupProgress.WaitTarget(0) >= StartupProgress.Waiting - 0.01 &&
                StartupProgress.WaitTarget(600) <= 88.01 && StartupProgress.WaitTarget(600) > 85,
                $"0s={StartupProgress.WaitTarget(0):0.#}% 600s={StartupProgress.WaitTarget(600):0.#}%");

            // 卡住场景：目标停在 3%，时间走过 60 秒后绿条自己要爬到 ~66%
            w.SetProgressForTest("");                       // 归零并复位加载时钟
            w.ShowLoadingForTest(true, 0);
            double panelW2 = ((Border)w.FindName("LoadingButtonPanel")!).ActualWidth;
            if (panelW2 <= 0) panelW2 = 400;
            w.SetProgressForTest("卡住测试: 进度 3%");
            for (int i = 0; i < 3; i++) w.TickForTest();
            double stallFrom = ((Border)w.FindName("LoadingFill")!).Width;
            w.AddLoadingClockForTest(60);                   // 时钟拨到 60 秒后（模拟长时间卡住）
            for (int i = 0; i < 3; i++) w.TickForTest();
            double stallTo = ((Border)w.FindName("LoadingFill")!).Width;
            var stallVals = w.LoadingValuesForTest();
            Check("引擎卡住时绿条仍在慢慢往上爬（60 秒 ≈ 66%，且不到 99%）",
                stallTo > stallFrom + panelW2 * 0.3 &&
                stallVals.Shown > 60 && stallVals.Shown < StartupProgress.CreepCap,
                $"{stallFrom:0.#}px → {stallTo:0.#}px（{stallVals.Shown:0.#}%）");

            // 提速：模拟 0.4 秒，目标 60% 要跑到 55% 以上（旧版按帧 12% 也到不了这么快）
            w.SetProgressForTest("");
            w.ShowLoadingForTest(true, 0);
            w.SetProgressForTest("正在初始化: 进度 60%");
            for (int i = 0; i < 8; i++) { w.AddLoadingClockForTest(0.05); w.TickForTest(); }
            var speedVals = w.LoadingValuesForTest();
            Check("绿条跑得够快：0.4 秒内从 0 跑到 55% 以上（不是一步跳到位）",
                speedVals.Shown >= 55 && speedVals.Shown <= 60.5, $"0.4s 后 {speedVals.Shown:0.#}%");

            // 收尾：就绪时把条看得见地补满到 100%，并且此时仍处加载态（面板还没切走）
            var completeTask = w.CompleteProgressForTestAsync();
            PumpUntil(() => w.LoadingValuesForTest().Shown >= 99.9, 3000);
            var doneVals = w.LoadingValuesForTest();
            double doneWidth = ((Border)w.FindName("LoadingFill")!).Width;
            var panelsDone = w.MainPanelsForTest();
            Check("就绪时绿条补满到 100%（不再 3% 之后突然消失）",
                doneVals.Shown >= 99.9 && Math.Abs(doneWidth - panelW2) < 1.5,
                $"{doneVals.Shown:0.#}%（{doneWidth:0.#}px / 面板 {panelW2:0.#}px）");
            Check("补满那一刻仍在加载态（是「看得见地完成」，不是被面板切换抹掉）",
                panelsDone.Loading == Visibility.Visible,
                $"加载面板={panelsDone.Loading} 运行面板={panelsDone.Running}");
            w.ShowLoadingForTest(false);
            w.SetProgressForTest("");
            for (int i = 0; i < 3; i++) w.TickForTest();
            var resetVals = w.LoadingValuesForTest();
            Check("收尾后进度条归零（下一轮启动从头开始）",
                resetVals.Shown == 0 && resetVals.Target == 0,
                $"显示={resetVals.Shown} 目标={resetVals.Target}");

            // ══════ 33. 版本 1.1.9：失败说真话 / 取消不误判 / 弹窗不叠不卡 / 清理不伤人 ══════

            // 秒退不能说成"等了 180 秒"——现场就是 3 秒退出却报 180 秒，一眼就能看出不对
            const string unresolved = "Error [ERR_MODULE_NOT_FOUND]: Cannot find package '@deepseek-ai/dsh-settings' imported from C:\\Users\\x\\.dsh\\profiles\\web\\";
            var quit3 = new StartupFailure(FailureKind.ProcessExited, 3, unresolved, unresolved);
            Check("失败文案用规范表述「加载出错，等待时间 N 秒」（不写口语）",
                quit3.Head.StartsWith("加载出错，等待时间 3 秒", StringComparison.Ordinal) &&
                !quit3.DialogText().Contains("这次只等") &&
                !quit3.DialogText().Contains("很快就退出"),
                quit3.Head);
            Check("引擎秒退时文案写实际耗时，且绝不出现 180 秒",
                quit3.Head.Contains("3 秒") && !quit3.DialogText().Contains("180"),
                quit3.Head);

            // 真等满才允许写 180，且秒数按传入值渲染（不写死）
            var waited180 = new StartupFailure(FailureKind.Timeout, 180, "", "");
            var waited42 = new StartupFailure(FailureKind.Timeout, 42, "", "");
            Check("等待秒数按实际值渲染（180 真的等满了才写 180，42 就写 42）",
                waited180.DialogText().Contains("180 秒") && waited42.DialogText().Contains("42 秒"),
                waited180.Head + " / " + waited42.Head);

            // 取消不是故障
            var canceled = new StartupFailure(FailureKind.Canceled, 7, "", "");
            Check("用户取消不算故障：没有失败文案、不自动重试、也不算确定性失败",
                canceled.Head.Length == 0 && canceled.DialogText().Length == 0 &&
                !canceled.ShouldAutoRetry(false) && !canceled.Deterministic,
                $"文案长度={canceled.DialogText().Length} 重试={canceled.ShouldAutoRetry(false)}");

            // 确定性失败：认出来，但**先给一次重试机会**（配置半写时重试真的能成功）
            Check("模块解析不到能被认成「配置/版本对不上」这一类",
                quit3.Deterministic, $"确定性={quit3.Deterministic}");
            Check("确定性失败也先重试一次（11:47 实测：同一台机器同一版本，重试后起来了）",
                quit3.ShouldAutoRetry(false) && !quit3.ShouldAutoRetry(true) &&
                waited180.ShouldAutoRetry(false) && !waited180.ShouldAutoRetry(true) &&
                !canceled.ShouldAutoRetry(false),
                $"秒退 {quit3.ShouldAutoRetry(false)}/{quit3.ShouldAutoRetry(true)}，超时 {waited180.ShouldAutoRetry(false)}/{waited180.ShouldAutoRetry(true)}");
            Check("重试过一轮仍失败才下「换版本」的结论（首次可能只是配置文件正在写）",
                !quit3.DeterministicAfterRetry(false) && quit3.DeterministicAfterRetry(true) &&
                !waited180.DeterministicAfterRetry(true),
                $"首轮={quit3.DeterministicAfterRetry(false)} 二轮={quit3.DeterministicAfterRetry(true)}");
            Check("确定性失败的提示不再让人「再点一次」，而是指向换回能用的版本",
                quit3.DialogText().Contains("换回") && !quit3.DialogText().Contains("再点一次"),
                quit3.DialogText().Replace("\n", " "));
            Check("原因描述改掉了「等一会儿再点一次通常就好」这种误导建议",
                !StartupCause.Describe(unresolved, "").Contains("再点一次通常就好"),
                StartupCause.Describe(unresolved, ""));

            // 抖动型失败同样只给一次重试机会
            Check("重试只有一次（不会无限重试把人拖住）",
                waited180.ShouldAutoRetry(false) && !waited180.ShouldAutoRetry(true),
                $"首次={waited180.ShouldAutoRetry(false)} 二次={waited180.ShouldAutoRetry(true)}");

            // 失败框里那个默认键：重试过仍失败 + 有别的版本，才给
            Check("失败框的默认动作仅在该给的时候给（重试过仍失败 + 存在别的版本）",
                MainWindow.CanOfferVersionSwitch(quit3, "0.1.5-rc.1", "0.1.5-rc.2", alreadyRetried: true) &&
                !MainWindow.CanOfferVersionSwitch(quit3, "0.1.5-rc.1", "0.1.5-rc.2", alreadyRetried: false) &&
                !MainWindow.CanOfferVersionSwitch(waited180, "0.1.5-rc.1", "0.1.5-rc.2", true) &&
                !MainWindow.CanOfferVersionSwitch(quit3, "", "0.1.5-rc.2", true) &&
                !MainWindow.CanOfferVersionSwitch(quit3, "0.1.5-rc.2", "0.1.5-rc.2", true),
                "重试后+有候选=true，其余=false");

            // 清理归属：只强制关闭本程序自己拉起的监听者
            Func<int, int> chain = pid => pid switch { 500 => 400, 400 => 300, 300 => 0, _ => 0 };
            Check("失败清理只强关本程序自己拉起的监听者（用户自行启动的引擎绝不碰）",
                ProcessManager.ShouldForceClosePort(500, 300, chain) &&
                ProcessManager.ShouldForceClosePort(300, 300, chain) &&
                !ProcessManager.ShouldForceClosePort(600, 300, chain) &&
                !ProcessManager.ShouldForceClosePort(0, 300, chain) &&
                !ProcessManager.ShouldForceClosePort(500, 0, chain),
                "子孙/自身=true，旁系/无主/无痕=false");

            // 弹窗：非模态 + 同时只允许一个（叠框与模态阻塞即"无法关闭"的现场成因）
            int openBefore = GuardDialog.OpenCountForTest();
            GuardDialog.ShowNonModal("自检-非模态提示", "自检", MessageBoxImage.Information);
            Check("提示类弹窗是非模态的：主窗口仍可点（模态会把用户挡在外面，进而无法关闭）",
                GuardDialog.OpenCountForTest() == openBefore + 1 && GuardDialog.AnyOpen && w.IsEnabled,
                $"开着={GuardDialog.OpenCountForTest()} 主窗可点={w.IsEnabled}");
            GuardDialog.ShowNonModal("自检-第二个框", "自检", MessageBoxImage.Information);
            Check("同一时刻只允许一个对话框（关掉一个又冒一个的日子结束了）",
                GuardDialog.OpenCountForTest() == openBefore + 1,
                $"计数={GuardDialog.OpenCountForTest()}");
            foreach (Window extra in Application.Current.Windows.OfType<Window>()
                         .Where(x => !ReferenceEquals(x, w)).ToList())
            {
                try { extra.Close(); } catch { }
            }
            PumpUntil(() => GuardDialog.OpenCountForTest() == openBefore, 1500);
            Check("对话框关掉后计数复位（闸门不会把自己锁死）",
                GuardDialog.OpenCountForTest() == openBefore && !GuardDialog.AnyOpen,
                $"计数={GuardDialog.OpenCountForTest()}");

            // ══════ 34. 版本 1.1.10：首次安装拦路虎自愈 / 弹窗不再假卡死 / 卡顿留证 ══════
            string t34 = Path.Combine(Path.GetTempPath(), "dshguard-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string fakeEngine = Path.Combine(t34, "engine", "node_modules");
                string fakeProfile = Path.Combine(t34, "profile");
                Directory.CreateDirectory(Path.Combine(fakeEngine, "@deepseek-ai", "dsh-settings", "lib"));
                File.WriteAllText(Path.Combine(fakeEngine, "@deepseek-ai", "dsh-settings", "package.json"),
                    "{\"name\":\"@deepseek-ai/dsh-settings\"}");
                Directory.CreateDirectory(Path.Combine(fakeProfile, "node_modules"));

                var miss = ProfileHealth.FindMissingPackages(
                    "[stderr] Error [ERR_MODULE_NOT_FOUND]: Cannot find package '@deepseek-ai/dsh-settings' imported from C:\\x\\profiles\\web\\\n"
                    + "Error: Cannot find package '@deepseek-ai/dsh-client-ui-conversation' imported from C:\\x\\profiles\\web\\");
                Check("从报错里认出缺失的组件名（首次安装拦路虎的判据）",
                    miss.Count == 2 && miss.Contains("@deepseek-ai/dsh-settings") &&
                    miss.Contains("@deepseek-ai/dsh-client-ui-conversation") &&
                    ProfileHealth.FindMissingPackages("一切正常").Count == 0,
                    string.Join("、", miss));

                Check("从调用栈里认出「这次要跑的引擎」自己的安装目录",
                    ProfileHealth.FindEngineNodeModules(
                        "at updateError (file:///C:/Users/x/AppData/Local/npm-cache/_npx/c40503fdf38a82ea/node_modules/@deepseek-ai/cordis-plugin-loader/lib/index.js:309:9)")
                        .EndsWith("_npx\\c40503fdf38a82ea\\node_modules", StringComparison.OrdinalIgnoreCase) &&
                    ProfileHealth.FindEngineNodeModules("没有任何路径") == "",
                    ProfileHealth.FindEngineNodeModules("file:///C:/a/_npx/hash1/node_modules/@deepseek-ai/x/lib/index.js"));

                // 「往配置目录补联接」整套已下架（它是引擎起不来的元凶）：
                // 这里保留"认得出缺哪些包"的诊断断言，但**不再有任何补链动作**可断言。
                Check("缺失包名与引擎安装目录仍能认出来（仅用于诊断，不再动手补）",
                    miss.Count == 2 && ProfileHealth.FindMissingPackages("一切正常").Count == 0,
                    string.Join("、", miss));
            }
            finally { try { Directory.Delete(t34, true); } catch { } }

            Check("界面卡顿记账规则：超过 5 秒才记、30 秒内不刷屏",
                !MainWindow.ShouldReportStall(TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(5)) &&
                MainWindow.ShouldReportStall(TimeSpan.FromSeconds(6), TimeSpan.FromMinutes(5)) &&
                !MainWindow.ShouldReportStall(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(3)),
                "2s=不记 / 6s=记 / 刚记过=不记");

            int openBefore2 = GuardDialog.OpenCountForTest();
            bool picked = false;
            GuardDialog.ShowNonModalCustom("自检-带按钮的非模态提示", "自检", MessageBoxImage.Warning,
                _ => picked = true,
                new GuardDialog.DialogButton("换回 X", MessageBoxResult.Yes, Color.FromRgb(0x34, 0xC7, 0x59), IsDefault: true),
                new GuardDialog.DialogButton("先不动", MessageBoxResult.No, Color.FromRgb(0x8E, 0x8E, 0x93), IsCancel: true));
            Check("带按钮的失败提示也是非模态的（用户可以先去点别处，不会假卡死）",
                GuardDialog.OpenCountForTest() == openBefore2 + 1 && w.IsEnabled,
                $"开着={GuardDialog.OpenCountForTest()} 主窗可点={w.IsEnabled}");
            foreach (Window extra2 in Application.Current.Windows.OfType<Window>()
                         .Where(x => !ReferenceEquals(x, w)).ToList())
            {
                try { extra2.Close(); } catch { }
            }
            PumpUntil(() => picked, 1500);
            Check("提示关掉后回调照常执行（按钮真的点得动）", picked, $"回调={picked}");

            // 启动诊断日志 + 诊断摘要（内测反馈靠它们定位）
            string marker = "自检-启动诊断-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            Logger.NoteStartup(marker + " 版本策略=x 端口=3099 启动命令=y");
            string startLog = Logger.CurrentStartupLogFile;
            Check("每次启动落一条「启动-*」诊断记录（版本策略/端口/命令都在里面）",
                startLog.Length > 0 && File.Exists(startLog) && Logger.ReadLogFile(startLog).Contains(marker),
                startLog);
            Check("日志下拉能同时列出异常日志与启动诊断日志",
                Logger.ListStartupLogs().Any(f => Path.GetFileName(f)!.StartsWith("启动-", StringComparison.Ordinal)) &&
                Logger.ListAllLogs().Length >= Logger.ListLogFiles().Length,
                $"启动={Logger.ListStartupLogs().Length} 异常={Logger.ListLogFiles().Length} 全部={Logger.ListAllLogs().Length}");

            string summary = w.BuildDiagnosticsSummary();
            Check("诊断摘要含排查必需字段（版本/端口/命令/配置目录/系统/引擎输出）",
                summary.Contains("守护壳版本") && summary.Contains("启动命令") && summary.Contains("配置文件目录") &&
                summary.Contains("系统") && summary.Contains("引擎输出尾部"),
                summary.Split('\n')[0]);

            // ══════ 35. 版本 1.1.14：复查抓到的两处严重问题（配置目录取错来源）的回归护栏 ══════
            Check("重置/清理的目标目录恒为真实配置文件目录（settings 里那项默认是空串，不能直接用）",
                ProfileReset.TargetProfileDir().Length > 0 &&
                ProfileReset.TargetProfileDir() == GuardPaths.ProfileDir &&
                ProfileReset.CleanupRoots(ProfileReset.TargetProfileDir()).Count == 2,
                ProfileReset.TargetProfileDir());
            Check("清理范围只含本程序补过链的两处，绝不进 DSH 自己写联接的 profiles\\node_modules",
                ProfileReset.CleanupRoots(ProfileReset.TargetProfileDir())
                    .All(r => r.Contains(@"\profiles\web\", StringComparison.OrdinalIgnoreCase)) &&
                !ProfileReset.CleanupRoots(ProfileReset.TargetProfileDir())
                    .Any(r => r.EndsWith(@"\profiles\node_modules\@deepseek-ai", StringComparison.OrdinalIgnoreCase)),
                string.Join(" | ", ProfileReset.CleanupRoots(ProfileReset.TargetProfileDir())));
            Check("判据收紧：只有真在 npm 缓存 _npx\\ 下的目标才算本程序创建的",
                ProfileReset.IsUnderNpxCache(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                 "npm-cache", "_npx", "abc", "node_modules", "@deepseek-ai", "dsh")) &&
                !ProfileReset.IsUnderNpxCache(@"D:\somewhere\_npx\thing") &&
                !ProfileReset.IsUnderNpxCache("") && !ProfileReset.IsUnderNpxCache(null),
                "真缓存路径=true；伪造路径/空/null=false");
            int recBefore = w.RecomposeCountForTest;
            double leftBefore = w.Left, topBefore = w.Top;
            w.ForceRecompose("自检");
            Check("强制重画：计数 +1 且窗口位置复原（毛玻璃/切主题后的花屏修复，有回归保护）",
                w.RecomposeCountForTest == recBefore + 1 &&
                Math.Abs(w.Left - leftBefore) < 0.5 && Math.Abs(w.Top - topBefore) < 0.5,
                $"计数 {recBefore}→{w.RecomposeCountForTest}，位置 {w.Left:0},{w.Top:0}");
            // ══════ 36. 版本 1.1.15：安装后首次启动必失败的两条对症修复 ══════
            Check("临时目录判据：空 / 不存在 / 安装器临时目录（is-*.tmp）都算不可用",
                !ProcessEnv.IsUsableTemp(null) && !ProcessEnv.IsUsableTemp("") &&
                !ProcessEnv.IsUsableTemp(Path.Combine(Path.GetTempPath(), "definitely-not-here-" + Guid.NewGuid().ToString("N"))) &&
                !ProcessEnv.IsUsableTemp(Path.Combine(ProcessEnv.UserTempDir, "is-ABC123.tmp")) &&
                ProcessEnv.IsUsableTemp(ProcessEnv.UserTempDir),
                $"用户临时目录 = {ProcessEnv.UserTempDir}");

            Check("临时目录归一化：本进程 TEMP 一定指向存在且可写的目录",
                Directory.Exists(ProcessEnv.UserTempDir) &&
                ProcessEnv.IsUsableTemp(Environment.GetEnvironmentVariable("TEMP")),
                $"TEMP = {Environment.GetEnvironmentVariable("TEMP")}");

            Check("未固定版本秒退的兜底：从本机缓存里挑最新版本（排除空值/重复）",
                MainWindow.PickCachedFallback(new[] { "0.1.1-rc.2", "0.1.5-rc.2", "0.1.5-rc.1", "", "0.1.5-rc.2" }) == "0.1.5-rc.2" &&
                MainWindow.PickCachedFallback(Array.Empty<string>()) == "" &&
                MainWindow.PickCachedFallback(new[] { "junk" }) == "junk",
                MainWindow.PickCachedFallback(new[] { "0.1.1-rc.2", "0.1.5-rc.2", "0.1.5-rc.1" }));
    }
}
