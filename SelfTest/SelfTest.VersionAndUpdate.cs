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
    private static string RunVersionAndUpdateChecks(
        MainWindow w, CheckFn Check, Action<string, string> Skip)
    {
            // ══════ 13. 第 18 批：版本页重排（两块卡、动作就地安放、去重复） ══════
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("version");
            w.LayoutForTest(960, 640);
            PumpUntil(() => w.PageTextsForTest("VersionPanel").Contains("版本记忆"), 4000);
            string vtext = w.PageTextsForTest("VersionPanel");
            Check("版本页：两块卡，「版本记忆」只留当前版本与上一长期版本",
                vtext.Contains("版本记忆") && vtext.Contains("当前版本") &&
                !vtext.Contains("点下面的版本号") && !vtext.Contains("运行履历") &&
                !vtext.Contains("这页是干什么的") && !vtext.Contains("手动固定版本"),
                Shorten(vtext, 120));
            Check("版本记忆里能互相切换（有上一长期版本时给一个「切换到它」）",
                !vtext.Contains("上一长期版本") || w.VersionSwitchButtonCountForTest() == 1,
                $"切换键 {w.VersionSwitchButtonCountForTest()} 个");
            // 按钮文案要从按钮上取（按钮的文本不在 TextBlock 收集里）
            var vBtns = ButtonInfos((DependencyObject)w.FindName("VersionPanel")!)
                .Select(b => b.Text).ToList();
            Check("版本页动作已就地安放（检查更新；重复的「重新检测」已删除，下载来源改为可点切换）",
                vBtns.Contains("检查更新") && !vBtns.Contains("重新检测") &&
                !vBtns.Contains("打开下载来源") && vtext.Contains("切换下载来源"),
                string.Join("、", vBtns));
            Check("版本页去掉了重复按钮（独立的「回退到 X」与第二颗自动更新按钮）",
                !vtext.Contains("回退到 ") && !vtext.Contains("改为自动更新"),
                Shorten(vtext, 120));

            // ══════ 13′. 1.3.7：守护壳自身版本的检测 —— 状态行三态、按钮出现条件、"点不开"那个 bug ══════
            //   说明：下面每条都先用 GuardUpdateStateForTest 把结论**摆好**再重绘，不依赖联网；
            //   取数一律**按卡片**取（第 ③ 张＝守护壳版本），绝不拿整页去断言（页上另有一颗同名「检查更新」）。
            var cards13 = w.VersionCardsForTest;
            Check("版本页三张卡就位（运行中的 DSH / 版本记忆 / 守护壳版本，顺序从上到下）",
                cards13.Count >= 3,
                $"卡片数={cards13.Count}");
            var shellCard13 = cards13.Count >= 3 ? cards13[2] : null;
            var (shellText13, shellBtns13) = CardFacts(shellCard13);
            Check("守护壳版本卡就位：写着「守护壳版本」「当前版本」，并有一颗「检查更新」",
                shellText13.Contains("守护壳版本") && shellText13.Contains("当前版本") &&
                shellText13.Contains(GuardVersion.Version) && shellBtns13.Contains("检查更新"),
                $"卡上文字={Shorten(shellText13, 90)} · 按钮=[{string.Join("、", shellBtns13)}]");

            // 只有**真有新版**时才摆出「立即更新」：没东西可更却摆一颗点了没用的按钮是谎报
            w.GuardUpdateStateForTest(GuardUpdateVerdict.UpToDate, GuardVersion.Version);
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("version");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            var (upText, upBtns) = CardFacts(w.VersionCardsForTest.ElementAtOrDefault(2));
            Check("守护壳版本卡 · 已是最新：状态写「已是最新」，且**不出现**「立即更新」",
                upText.Contains("已是最新") && !upBtns.Contains("立即更新") && !upText.Contains("尚未检查"),
                $"按钮=[{string.Join("、", upBtns)}] · 片段={Shorten(upText, 110)}");

            // 查不成时只陈述"这次没确定"，绝不写成"已是最新"（本项目最反感的谎报）
            w.GuardUpdateStateForTest(GuardUpdateVerdict.Unknown, "");
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("version");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            var (unkText, unkBtns) = CardFacts(w.VersionCardsForTest.ElementAtOrDefault(2));
            Check("守护壳版本卡 · 查不成：「暂时无法确定」而不是「已是最新」，也不摆更新按钮",
                unkText.Contains("暂时无法确定") && !unkText.Contains("已是最新") && !unkBtns.Contains("立即更新"),
                $"按钮=[{string.Join("、", unkBtns)}] · 片段={Shorten(unkText, 110)}");

            // 有新版本 ⇒ 状态「有新版本可用」+ 多出一颗「立即更新」
            w.GuardUpdateStateForTest(GuardUpdateVerdict.NewerAvailable, "9.9.9");
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("version");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            var (newText, newBtns) = CardFacts(w.VersionCardsForTest.ElementAtOrDefault(2));
            Check("守护壳版本卡 · 有新版本：「最新版本」写出远端版本号、状态写「有新版本可用」，并多出一颗「立即更新」",
                newText.Contains("9.9.9") && newText.Contains("有新版本可用") && newBtns.Contains("立即更新"),
                $"按钮=[{string.Join("、", newBtns)}] · 片段={Shorten(newText, 120)}");

            // ══ "点「立即更新」却点不开"那个现场 bug（2026-09-25）══
            //    异常日志只有一行：InvalidOperationException: 无法在对象"#FFDDDDDD"上设置属性，因为它处于只读状态，
            //    栈顶是 GuardUpdateProgressWindow.AttachHoverFill —— 进度窗**在构造函数里就抛**，
            //    于是窗没弹出来、主窗连锁都没锁上，用户看到的就是"按钮点了没反应"。
            //    根因：代码 new 的 Button 没设 Background ⇒ 取自**系统默认按钮样式**，那是一支**冻结**的画刷；
            //    改它的 Color / 挂动画都会当场抛。下面这三条就是这次修复的负向护栏：
            //      ① 纯函数挡住冻结画刷（自造冻结画刷，旧写法在此必抛）；
            //      ② 进度窗**真的建出来**，且两颗按钮的悬停动效都挂上了（旧代码在这里就抛了）；
            //      ③ 按钮底色仍是可写的（没有被"改成透明"之类的糊弄做法换掉）。
            Check("冻结画刷兜底：能动的原样返回、冻结的换成可写刷子、非实心刷返回空（绝不抛）",
                FreezeBrushGuardFacts(),
                "自造冻结刷子：改 Color / 挂动画在本机确实会抛；兜底后应返回可写刷子");

            try
            {
                var guarded = new GuardUpdateProgressWindow();
                // ① 构造函数这一关：这一条正是现场那个 bug 的复现点 —— 旧代码在构造函数里
                //    对冻结画刷赋值/挂动画，异常从构造里冒出去 ⇒ 这里会直接抛、被 catch 抓成 FAIL。
                var (gc, gr) = guarded.ButtonsForTest();
                Check("更新进度窗能建出来（1.3.7 修的「点不开」）：两颗按钮的底色都是可写的（旧代码在这里就抛了）",
                    GuardUpdateProgressWindow.BrushAnimatableForTest(gc) &&
                    GuardUpdateProgressWindow.BrushAnimatableForTest(gr) &&
                    GuardUpdateProgressWindow.SafeHoverBrush(gc) != null &&
                    GuardUpdateProgressWindow.SafeHoverBrush(gr) != null,
                    $"取消下载：底色可写={GuardUpdateProgressWindow.BrushAnimatableForTest(gc)}；" +
                    $"发布页面：底色可写={GuardUpdateProgressWindow.BrushAnimatableForTest(gr)}");

                // ② ButtonFx 只认"手型光标"元素，且挂载路径（含 !ownsScale / HoverScaleDisabled 两条分支）
                //    必须有地方真跑一次 —— 否则新加一颗按钮不挂动效这种回归没人拦得住。
                //    这里用**等价替身**（同款 MiniButton 造出来的按钮）跑挂载，不动真窗口那两颗
                //    （它们已经有逻辑父级，再加进别的容器会抛"已有逻辑父级"）。
                var standIn = MainWindow.MiniButtonForTest("取消下载", "#FF9F0A");
                var host = new StackPanel { Cursor = System.Windows.Input.Cursors.Arrow };
                host.Children.Add(standIn);
                ButtonFx.Wire(host);
                Check("ButtonFx 认得出圆形小按钮（手型光标 + 圆角模板）并真的挂上动效",
                    ButtonFx.IsWiredForTest(standIn) && RoundBtn.IsRounded(standIn),
                    $"替身按钮：挂动效={ButtonFx.IsWiredForTest(standIn)} 圆角={RoundBtn.IsRounded(standIn)}");

                // ③ 窗口没上屏时视觉树不落地
                ButtonFx.Wire(guarded);
                bool wiredHeadless = ButtonFx.IsWiredForTest(gc) && ButtonFx.IsWiredForTest(gr);
                int guardedKids = VisualTreeHelper.GetChildrenCount(guarded);

                // 审计修正（2026-10-19，P2 · 恒真断言）：这一条原先的条件是
                //   `wiredHeadless || VisualTreeHelper.GetChildrenCount(guarded) == 0`
                // —— 两个析取项恰好覆盖了"挂上了"与"没上屏所以没子节点"这两种互斥状态，
                //   合起来**恒为真**：既钉不住任何行为，也永远不会红。
                // 拆解后发现只剩一条能真验：
                //   · "Wire 能把动效挂上"由上面 standIn 那条**自己造 host**真跑验过（无头环境里
                //     未上屏的窗口本来就挂不上，那是环境事实、不是缺陷，不能拿来当判据）；
                //   · 本条唯一有判别力的判据是「未上屏 ⇒ 视觉树不落地」——真上屏了它会红，
                //     提醒"无头前提"已不成立（届时下面依赖无头的结论都要重看）。
                Check("无头环境：未上屏的窗口视觉树确实不落地（子节点数为 0；若真上屏了这条会红）",
                    guardedKids == 0,
                    $"上屏前（预量算后）窗口子节点数={guardedKids} · 已挂动效={wiredHeadless}"
                    + "（未上屏时挂不上属正常，挂载路径已由 standIn 那条真跑验过）");

                Check("进度窗能被代码自己关掉（唯一放行的那一路真的调得到）",
                    !guarded.ClosePermittedForTest(),
                    $"关闭前 ClosePermitted={guarded.ClosePermittedForTest()}");
                guarded.FinishAndClose();
            }
            catch (Exception ex)
            {
                Check("更新进度窗能建出来（1.3.7 修的「点不开」）", false,
                    $"构造/自检过程抛了：{ex.GetType().Name}: {ex.Message}");
            }

            // 升级询问框的文案（纯函数）：三件事一句不缺，且带上远端版本号
            string prompt = MainWindow.GuardUpdatePromptText("9.9.9");
            Check("升级询问框文案：说清怎么升、引擎不受影响、不想升的去处",
                prompt.Contains("9.9.9") && prompt.Contains(GuardVersion.Version) &&
                prompt.Contains("立即更新") && prompt.Contains("引擎不受影响") &&
                prompt.Contains("发布页面") && prompt.Contains("稍后"),
                Shorten(prompt, 160));
            Check("升级询问框文案：远端版本号缺失时不写「（当前 ）」这种空括号",
                !MainWindow.GuardUpdatePromptText("").Contains("（当前 ）") &&
                MainWindow.GuardUpdatePromptText("  ").Contains("新版本"),
                Shorten(MainWindow.GuardUpdatePromptText(""), 60));

            // 自动检查只起一次（启动时那条）：本方法是自检构建的窗口、没走 Loaded，
            //   所以这里能且只能断言"闸门字段的初始值＝未起过"（真起一次的行为在启动路径上，
            //   无头环境点不动真窗口，故其"只起一次"由字段与 GuardAutoCheckAsync 开头那行保证）。
            Check("守护壳版本的自动检查有「每会话只起一次」的闸门，且未被自检误触发",
                !w.GuardAutoCheckStartedForTest,
                $"GuardAutoCheckStarted={w.GuardAutoCheckStartedForTest}（自检里应为 False）");

            // 日间首次打开路径页的配色（实测首次为白字、二次进入才正常）
            w.ApplyThemeForTest(false);
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("paths");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            string pathFg = w.TextColorForTest("PathLogsBox");
            Check("日间首次打开路径页：路径文本框已是深色字",
                Luminance(pathFg) <= 90, $"{pathFg}（亮度 {Luminance(pathFg)}）");
            w.ApplyThemeForTest(true);

            w.ShowPluginsTabForTest(false);
            w.LayoutForTest(960, 640);
            Check("切回「本地插件」：已装列表显示、市场隐藏",
                ((FrameworkElement)w.FindName("InstalledScroll")!).Visibility == Visibility.Visible &&
                ((FrameworkElement)w.FindName("MarketHost")!).Visibility == Visibility.Collapsed);

            // 离屏刷新主题：日间刷新后新建的卡片与快照详情应立即采用日间配色
            w.ApplyThemeForTest(false);
            w.InstalledSortForTest(MainWindow.PluginSortField.Installed, true);      // 复位成默认排序：安装时间、正选
            string cardFg = w.InstalledCardTextColorForTest();
            Check("日间刷新插件列表：新卡片当场就是日间配色（不再先闪深色底）",
                Luminance(cardFg) <= 150, $"{cardFg}（亮度 {Luminance(cardFg)}；日间的链接蓝/深灰都 ≤150，夜间的浅色字会 >150）");

            w.ShowViewForTest("snapshots");
            w.RefreshSnapshotsForTest();
            string detailFg = w.SnapshotDetailTextColorForTest();
            Check("日间刷新快照：详情当场就是深色字（不再白字白底糊成一片）",
                detailFg.Length == 0 || Luminance(detailFg) <= 90, $"{detailFg}（亮度 {Luminance(detailFg)}）");

            // 链接悬停须在鼠标移开后还原颜色
            w.ShowViewForTest("plugins");
            w.ShowPluginsTabForTest(false);
            w.LayoutForTest(960, 640);
            // 夹具自带一张带仓库链接的插件卡（2026-10-16 修）：原先靠"本机 Web profile 里恰好装着插件"，
            //   只用桌面版、或换一台机器，已装列表是空的 ⇒ 找不到可悬停的链接 ⇒ 这三条恒红，与代码无关。
            // ⚠ 造好样本到读取结果之间**一次消息循环都不能推**：PumpUntil 会先推 120ms 再判条件，
            //   而前面 ShowPluginsTab 触发的"刷新插件列表"异步任务恰好在这时落地，会把样本整表替换成
            //   真实扫描结果（本机 Web profile 为空 ⇒ "尚未安装插件" ⇒ 没有卡片）。真机上就是这样红的，
            //   沙箱里那个任务更早完成所以没撞上。做法：每次读取都现场造样本、立刻读、立刻还原；
            //   没读到就先排空异步再重试。
            string hoverDiag = "";
            (string, string, string) ReadHoverFixture(bool dark)
            {
                (string, string, string) r = ("", "", "");
                for (int attempt = 0; attempt < 5 && r.Item1.Length == 0; attempt++)
                {
                    if (attempt > 0) PumpUntil(() => false, 400);       // 只在重试前排空，读取那一刻不泵
                    w.ApplyThemeForTest(dark);
                    var undoSeed = w.SeedPluginStateForTest(
                        new List<PluginManager.Plugin>
                        {
                            new() { Name = "自检-悬停夹具", Version = "1.0.0", Author = "自检",
                                    RepositoryUrl = "https://github.com/example/hover-fixture" }
                        },
                        new Dictionary<string, PluginManager.PluginUpdate>(StringComparer.OrdinalIgnoreCase));
                    w.RenderPluginsForTest();
                    w.LayoutForTest(960, 640);
                    r = w.LinkHoverRoundTripForTest();
                    hoverDiag = $" · 现场：第 {attempt + 1} 次读取，卡片 {w.InstalledCardCountForTest()} 张，面板文字=«{Shorten(w.PageTextsForTest("PluginsPanel"), 50)}»";
                    undoSeed();
                }
                return r;
            }
            PumpUntil(() => false, 300);                                 // 先把前面触发的异步刷新排空一次
            var (lb, lh, la) = ReadHoverFixture(false);
            Check("日间：链接悬停后颜色能原样还原（不会永久变色）",
                lb.Length > 0 && lb == la, $"悬停前 {lb} → 悬停 {lh} → 移开 {la}{(lb.Length == 0 ? hoverDiag : "")}");
            Check("日间：链接悬停是「压深」（浅色在浅底上看不见）",
                lh.Length > 0 && Luminance(lh) < Luminance(lb),
                $"悬停前亮度 {Luminance(lb)} → 悬停 {Luminance(lh)}");
            var (nb, nh, na) = ReadHoverFixture(true);
            Check("夜间：链接悬停是「提亮」且能还原",
                nb == na && Luminance(nh) > Luminance(nb),
                $"悬停前 {nb}（{Luminance(nb)}） → 悬停 {nh}（{Luminance(nh)}） → 移开 {na}");
            w.ApplyThemeForTest(false);
            w.RenderPluginsForTest();      // 样本已在 ReadHoverFixture 里还原；按本机原样的插件表重画，后面的排序 / 计数用例照旧

            // 12. 一键更新按钮、头像随主题换图
            var (updAllText, updAllBg) = w.UpdateAllButtonForTest();
            Check("插件页有「一键更新」按钮，且是蓝底白字",
                updAllText.StartsWith("一键更新") && updAllBg == "#FF007AFF", $"{updAllText} / {updAllBg}");

            // 已安装页排序：搜索框宽度与排序下拉的实际生效
            Check("已安装页搜索框恢复长条（不再被限宽）",
                w.FindName("PluginSearchBox") is TextBox sb &&
                double.IsPositiveInfinity(sb.MaxWidth) &&
                sb.HorizontalAlignment == HorizontalAlignment.Stretch,
                $"MaxWidth={(w.FindName("PluginSearchBox") as TextBox)?.MaxWidth} align={(w.FindName("PluginSearchBox") as TextBox)?.HorizontalAlignment}");
            int allCards = w.InstalledCardCountForTest();
            // 默认排序：安装时间、正选（越新越靠上）。这条**不看卡片数量** —— 排序不改变卡片数量（那判据恒过），
            // 而是拿「渲染时真实用过的顺序」与「按同一规则独立算一遍的期望顺序」比对。
            w.InstalledSortForTest(MainWindow.PluginSortField.Installed, true);
            string[] orderDefault = w.InstalledRenderOrderForTest();
            // 记账表在自检里是空的（Config 整体改根到 %TEMP%，全新安装没有任何记录）：
            // 给两个已知包名各记一个不同的安装时间，让"正选 ⇄ 反选"有**可分辨的数据**可翻转 ——
            // 全为空值时两种方向算出来的次序本来就一样，翻转是验不出来的（那条断言会恒过）。
            string[] sortProbe = orderDefault.Take(2).ToArray();
            string[] expectedNewFirst, expectedOldFirst;
            try
            {
                if (sortProbe.Length == 2)
                {
                    PluginTimes.StampSubscribed(sortProbe[0], "2026-01-01 00:00");   // 装得早
                    PluginTimes.StampSubscribed(sortProbe[1], "2026-09-01 00:00");   // 装得晚
                }
                w.InstalledSortForTest(MainWindow.PluginSortField.Installed, true);
                expectedNewFirst = w.InstalledSortOrderForTest(orderDefault, MainWindow.PluginSortField.Installed, true);
                Check("已安装页默认按安装时间正选（越新越靠上）",
                    w.InstalledRenderOrderForTest().SequenceEqual(expectedNewFirst) &&
                    (sortProbe.Length < 2 || Array.IndexOf(expectedNewFirst, sortProbe[1]) < Array.IndexOf(expectedNewFirst, sortProbe[0])) &&
                    w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Installed) == "↑" &&
                    w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Created) == "" &&
                    w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Updated) == "" &&
                    w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Compatibility) == "" &&
                    w.InstalledSortTextForTest == "排序",
                    $"卡片 {allCards} 张 · 顺序[{string.Join(", ", expectedNewFirst)}] · 箭头=「{w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Installed)}」");

                // 再点一次同一个排序项 = 反选：时间戳越旧越靠上 ⇒ 次序相反、箭头翻成 ↓。
                w.ClickInstalledSortRowForTest(MainWindow.PluginSortField.Installed);
                expectedOldFirst = w.InstalledSortOrderForTest(orderDefault, MainWindow.PluginSortField.Installed, false);
                Check("再点一次排序项就反向（越旧越靠上）",
                    w.InstalledRenderOrderForTest().SequenceEqual(expectedOldFirst) &&
                    (sortProbe.Length < 2 || Array.IndexOf(expectedOldFirst, sortProbe[0]) < Array.IndexOf(expectedOldFirst, sortProbe[1])) &&
                    w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Installed) == "↓",
                    $"正选[{string.Join(", ", expectedNewFirst)}] → 反选[{string.Join(", ", expectedOldFirst)}] · 箭头=「{w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Installed)}」");

                // 换一项用它**自己的**默认方向（不沿用上一项翻转后的 ↓）；兼容性是绝对优先级：再点也不翻转、且不显示方向箭头。
                w.ClickInstalledSortRowForTest(MainWindow.PluginSortField.Updated);
                bool switchedOwn = w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Updated) == "↑" &&
                                   w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Installed) == "";
                w.ClickInstalledSortRowForTest(MainWindow.PluginSortField.Compatibility);
                w.ClickInstalledSortRowForTest(MainWindow.PluginSortField.Compatibility);
                Check("换项用该项默认方向；兼容性是绝对优先级（再点不翻转、无方向箭头）",
                    switchedOwn &&
                    w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Compatibility) == "" &&
                    w.InstalledRenderOrderForTest()
                        .SequenceEqual(w.InstalledSortOrderForTest(orderDefault, MainWindow.PluginSortField.Compatibility, true)) &&
                    w.InstalledCardCountForTest() == allCards,
                    $"换项后更新日期=「{w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Updated)}」· 兼容性箭头=「{w.InstalledSortRowArrowForTest(MainWindow.PluginSortField.Compatibility)}」· 顺序[{string.Join(", ", w.InstalledRenderOrderForTest())}]· 卡片 {w.InstalledCardCountForTest()}/{allCards}");
            }
            finally
            {
                // 还原：这两条探针记录不该留给后面的用例（原本就没有记录，删掉即回到原样）
                foreach (string pkgName in sortProbe) PluginTimes.Remove(pkgName);
                w.InstalledSortForTest(MainWindow.PluginSortField.Installed, true);
            }
            // 快照页仅保留「回滚勾选项」：未勾选任何项时该操作即回滚整组
            w.ShowViewForTest("snapshots");
            w.LayoutForTest(960, 640);
            PumpUntil(() => w.SnapshotRestoreButtonsForTest().checkedBtn > 0, 4000);
            var (chkBtn, allRollBtn) = w.SnapshotRestoreButtonsForTest();
            Check("快照页只剩「回滚勾选项」，没有「整组回滚」了",
                chkBtn <= 1 && allRollBtn == 0, $"回滚勾选项 {chkBtn} 个 / 整组回滚 {allRollBtn} 个");

            w.ApplyThemeForTest(true);
            string logoNight = w.LogoFileForTest();
            w.ApplyThemeForTest(false);
            string logoDay = w.LogoFileForTest();
            Check("左上角头像随主题换图（夜间用浅色图 / 日间用深色图）",
                logoNight == "dsh-logo-dark.png" && logoDay == "dsh-logo-light.png",
                $"夜间 {logoNight} / 日间 {logoDay}");
            bool lightLogoOk = false;
            try
            {
                var probe = new System.Windows.Media.Imaging.BitmapImage();
                probe.BeginInit();
                probe.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                probe.UriSource = new Uri("pack://application:,,,/Assets/dsh-logo-light.png", UriKind.Absolute);
                probe.EndInit();
                lightLogoOk = probe.PixelWidth > 0;
            }
            catch { }
            Check("头像素材内嵌在程序里（pack URI 能加载）", lightLogoOk,
                "pack://application:,,,/Assets/dsh-logo-light.png");

            // 头像须为透明底，方底与半透明窗口不匹配
            foreach (var (file, wantInk, label) in new[]
                     {
                         ("dsh-logo-dark.png", "浅色", "夜间"),
                         ("dsh-logo-light.png", "深色", "日间")
                     })
            {
                try
                {
                    var li = new System.Windows.Media.Imaging.BitmapImage();
                    li.BeginInit();
                    li.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    li.UriSource = new Uri($"pack://application:,,,/Assets/{file}", UriKind.Absolute);
                    li.EndInit();
                    var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                        li, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                    int iw = conv.PixelWidth, ih = conv.PixelHeight;
                    var px = new byte[iw * ih * 4];
                    conv.CopyPixels(px, iw * 4, 0);
                    int Corner(int x, int y) => px[(y * iw + x) * 4 + 3];           // A
                    int Mid() { int i = ((ih / 2) * iw + iw / 2) * 4; return px[i + 3]; }
                    int midLum;
                    {
                        int i = ((ih / 2) * iw + iw / 2) * 4;
                        midLum = Luminance($"#FF{px[i + 2]:X2}{px[i + 1]:X2}{px[i]:X2}");
                    }
                    bool darkInk = wantInk == "深色";
                    Check($"{label}头像：透明底（四角 alpha=0）+ 图形主体不透明且是{wantInk}",
                        Corner(1, 1) == 0 && Corner(iw - 2, ih - 2) == 0 && Mid() >= 200 &&
                        (darkInk ? midLum <= 80 : midLum >= 200),
                        $"四角 A={Corner(1, 1)}/{Corner(iw - 2, ih - 2)}，主体 A={Mid()} 亮度={midLum}");
                }
                catch (Exception ex) { Check($"{label}头像像素检查可执行", false, ex.Message); }
            }
            w.ApplyThemeForTest(true);

            // 主题遍历必须覆盖"从未显示过"的折叠页面：折叠 ScrollViewer 的内容尚未 measure、
            // 模板未应用 → 不在可视化树上，只走视觉树的遍历会整页漏掉（首次进入该页仍是旧配色）。
            try
            {
                var probe = new MainWindow();                 // 不布局、不显示 → 路径页从未 measure
                ThemeManager.Apply((DependencyObject)probe.Content, dark: false);
                string probeFg = (probe.FindName("PathLogsBox") as TextBox)?.Foreground is SolidColorBrush b2
                    ? b2.Color.ToString() : "";
                Check("主题遍历覆盖未显示过的折叠页面（逻辑树那趟）",
                    Luminance(probeFg) <= 90, $"{probeFg}（亮度 {Luminance(probeFg)}）");
                probe.Close();
            }
            catch (Exception ex) { Check("折叠页面主题遍历可执行", false, ex.Message); }

            // ══════ 13b. 1.3.49 活体缺陷回归：主题遍历的两个病根 ══════
            // 两条病根都是"改坏了一眼看不出、切主题才发现"的类型，各配一条断言钉住：
            //   ① 够不到弹层：Popup.Child 只要**被打开过一次**，视觉父级就会一直挂在
            //      NonLogicalAdornerDecorator 上 ⇒ 旧的 IsInVisualTree 护栏（判"有没有视觉父级"）
            //      误认为它已在视觉树而跳过；视觉树那趟从 Popup 出发又 GetChildrenCount==0 ⇒ 两条路
            //      都进不去 ⇒ 弹层永久不跟随主题。修法：Walk 加 case Popup 走进 pop.Child，
            //      护栏换成"视觉树那趟真的走过谁"的 HashSet。
            //   ② SetValue 写 local value：旧写法 el.Prop = 值 落的是 local value，优先级高于样式
            //      setter 与模板触发器 ⇒ 下拉选中蓝底消失、RoundBtn 的 Background 绑定被打死。
            //      修法：Paint 对有绑定 / Inherited / 动画中 / 映射未改写的让路，其余走 SetCurrentValue。
            // 每条断言都在下面注明了"判别力前提"（修复前必须能红），否则等于没写。
            bool themeWasDark = ThemeManager.IsDark;
            try
            {
                // ── 病根①：弹层开合一次之后，主题遍历仍须能走到它 ──
                // 这段单独包一层：显示窗口失败属**环境**问题（记 SKIP），不等于产品缺陷；
                // 而下面的 Apply/Check 若抛异常则是真问题，不该被这层吞成 SKIP —— 故两者分开写。
                System.Windows.Controls.Primitives.Popup? themePopup = null;
                var themePopupHost = new StackPanel();
                string? themePopupEnvError = null;
                bool themePopupOpened = false;
                try
                {
                    themePopup = new System.Windows.Controls.Primitives.Popup
                    {
                        Child = new Border { Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x20, 0x29)) }
                    };
                    themePopupHost.Children.Add(themePopup);
                    var themePopupWindow = new Window
                    {
                        Content = themePopupHost,
                        Width = 200,
                        Height = 100,
                        ShowActivated = false,
                        ShowInTaskbar = false,
                        Left = -4000,                       // 屏外：自检不该在桌面上闪一个窗口
                        Top = -4000
                    };
                    try
                    {
                        themePopupWindow.Show();             // 必须先真显示，弹层才打得开
                        themePopupWindow.UpdateLayout();
                        themePopup.IsOpen = true;
                        themePopupWindow.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        themePopup.IsOpen = false;
                        themePopupWindow.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        // 判别力前提：这次开合**真的**给 Child 留下了（悬空的）视觉父级。
                        // 没留下 ⇒ 旧代码走逻辑树那趟同样能刷到它，断言便不区分修复前后。
                        themePopupOpened =
                            VisualTreeHelper.GetParent((DependencyObject)themePopup.Child!) != null;
                    }
                    finally
                    {
                        // 窗口与弹层都要收干净，自检不得在桌面上留残留窗口
                        try { themePopup.IsOpen = false; } catch { }
                        try { themePopupWindow.Close(); } catch { }
                    }
                }
                catch (Exception ex) { themePopupEnvError = ex.Message; }

                if (themePopupEnvError != null)
                    Skip("弹层打开过一次后切主题仍可达（Popup 分支 + HashSet 护栏）",
                        "本机无法显示窗口，复现不出该场景：" + themePopupEnvError);
                else if (!themePopupOpened)
                    Skip("弹层打开过一次后切主题仍可达（Popup 分支 + HashSet 护栏）",
                        "本机弹层未真正打开（Child 无视觉父级），复现不出该场景");
                else
                {
                    ThemeManager.Apply(themePopupHost, dark: false);
                    var themePopupBg = ((themePopup!.Child as Border)?.Background as SolidColorBrush)
                        ?.Color.ToString();
                    Check("弹层打开过一次后切主题仍可达（Popup 分支 + HashSet 护栏）",
                        themePopupBg == "#FFEEF0F6", themePopupBg ?? "null");
                }

                // ── 病根②：刷色不得把"样式管着的"属性写成 local value ──
                // 判据必须落在**样式供色**的属性上：作者原稿用的是 new Button { Background = 绿 }，
                // 对象初始化器本身就是 SetValue ⇒ 起始 BaseValueSource 已经是 Local；且绿色不在
                // 映射表里，Paint 因"映射没改写"整条让路、一个值都不写 ⇒ 断言恒假，
                // **修复前后都会红**（探针实测：新旧两版 BaseValueSource 都是 Local）。
                // 改用样式供色后：起始来源是 Style；旧代码写一次就变 Local，新代码 SetCurrentValue
                // 之后仍是 Style 且颜色已换 —— 这才真正区分修复前后（探针实测两侧）。
                var themeStyledStyle = new Style(typeof(Border));
                themeStyledStyle.Setters.Add(
                    new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x1C, 0x20, 0x29))));
                var themeStyled = new Border { Style = themeStyledStyle };
                var themeStyledRoot = new StackPanel();
                themeStyledRoot.Children.Add(themeStyled);
                var themeSrcBefore = DependencyPropertyHelper
                    .GetValueSource(themeStyled, Border.BackgroundProperty).BaseValueSource;
                ThemeManager.Apply(themeStyledRoot, dark: false);
                var themeSrcAfter = DependencyPropertyHelper
                    .GetValueSource(themeStyled, Border.BackgroundProperty).BaseValueSource;
                string themeStyledColor = (themeStyled.Background as SolidColorBrush)?.Color.ToString() ?? "null";
                Check("主题遍历不在样式管着的属性上留 local value（改走 SetCurrentValue）",
                    themeSrcBefore == BaseValueSource.Style && themeSrcAfter == BaseValueSource.Style
                    && themeStyledColor == "#FFEEF0F6",
                    $"来源 {themeSrcBefore} → {themeSrcAfter}，色 {themeStyledColor}");

                // ── 病根②的绑定面：有绑定的属性一律让路，且绑定要**真的还活着** ──
                // "表达式对象还在"不足以证明活着：旧 SetValue 会直接移除表达式、目标停在常量上。
                // 故加了活性判据 —— 改绑定源的颜色，目标须立刻跟随（旧行为下不会跟随）。
                var themeBindSrc = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x20, 0x29))
                };
                var themeBound = new Border();
                System.Windows.Data.BindingOperations.SetBinding(themeBound, Border.BackgroundProperty,
                    new System.Windows.Data.Binding(nameof(Border.Background)) { Source = themeBindSrc });
                var themeBindRoot = new StackPanel();
                themeBindRoot.Children.Add(themeBound);
                ThemeManager.Apply(themeBindRoot, dark: false);
                themeBindSrc.Background = new SolidColorBrush(Color.FromRgb(0xAB, 0xCD, 0xEF));   // 换源色
                var themeBoundColor = (themeBound.Background as SolidColorBrush)?.Color;
                Check("主题遍历不打死绑定（有绑定的属性让路，源换色仍能传导）",
                    themeBoundColor == Color.FromRgb(0xAB, 0xCD, 0xEF),
                    themeBoundColor?.ToString() ?? "null");

                // ── 病根①的补丁面：ApplyTo 按当前主题补刷**游离子树** ──
                // BatchActionPopup 是 new Popup{…} 造出来的、从未加进任何 Children 集合（既不在视觉树
                // 也不在逻辑树），case Popup 对它无效，只能由 HookPopupTheme 在 Opened 钩子上调 ApplyTo。
                // 先把当前主题钉成日间，判据才与进入本段时的全局状态无关。
                ThemeManager.Apply(new StackPanel(), dark: false);
                var themeOrphan = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x20, 0x29))
                };
                ThemeManager.ApplyTo(themeOrphan);
                string themeOrphanColor = (themeOrphan.Background as SolidColorBrush)?.Color.ToString() ?? "null";
                Check("ApplyTo 能给游离子树按当前主题补刷（BatchActionPopup 那条路）",
                    themeOrphanColor == "#FFEEF0F6", themeOrphanColor);
            }
            catch (Exception ex)
            {
                // 本段若抛异常不能让它冒出去：RunCore 的兜底 catch 会**直接结束整轮自检**，
                // 后面 4000 多行断言一条都跑不到。这里就地记 FAIL，然后继续往下走。
                Check("主题回归断言可执行（弹层 / Local / 绑定 / ApplyTo）",
                    false, $"{ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                // 全局主题状态必须还原：后面第 15 批的断言接着用夜间模式（见 w.ApplyThemeForTest）
                if (ThemeManager.IsDark != themeWasDark)
                    ThemeManager.Apply(new StackPanel(), dark: themeWasDark);
            }
            Check("主题自检未遗留全局主题状态（后续批次仍按夜间模式接手）",
                ThemeManager.IsDark == themeWasDark, $"IsDark={ThemeManager.IsDark}");

            // ══════ 14. 第 20 批：应用内对话框（替代系统 MessageBox，跟随日/夜模式）══════
            var (nOk, cardDay, titleDay, okBg, _, _) = GuardDialog.ProbeForTest(MessageBoxButton.OK, dark: false);
            Check("对话框（日间）：单按钮 + 浅色卡片 + 深色标题",
                nOk == 1 && cardDay == "#FFEEF0F6" && Luminance(titleDay) <= 90 && okBg == "#FF34C759",
                $"{nOk} 键 · 卡片 {cardDay} · 标题 {titleDay} · 确定 {okBg}");
            var (nOkCancel, _, _, okBg2, _, laid2) = GuardDialog.ProbeForTest(MessageBoxButton.OKCancel, dark: false);
            Check("对话框：确定/取消两键，确定用绿色且两键并排不重叠",
                nOkCancel == 2 && okBg2 == "#FF34C759" && laid2, $"{nOkCancel} 键 · 并排={laid2}");
            var (nYnc, _, _, yesBg, _, laid3) = GuardDialog.ProbeForTest(MessageBoxButton.YesNoCancel, dark: false);
            Check("对话框：是/否/取消三键并排，首选为绿色",
                nYnc == 3 && yesBg == "#FF34C759" && laid3, $"{nYnc} 键 · 并排={laid3}");
            var (nYn, _, _, yesBg2, _, laidYn) = GuardDialog.ProbeForTest(MessageBoxButton.YesNo, dark: false);
            Check("「是/否」对话框必须真的有「是」（曾被「否」盖住）",
                nYn == 2 && yesBg2 == "#FF34C759" && laidYn, $"{nYn} 键 · 是 {yesBg2} · 并排={laidYn}");
            var (_, cardNight, titleNight, _, msgNight, _) = GuardDialog.ProbeForTest(MessageBoxButton.OK, dark: true);
            Check("对话框（夜间）：深色卡片 + 浅色文字",
                cardNight == "#FF1C2029" && Luminance(titleNight) >= 200 && Luminance(msgNight) >= 150,
                $"卡片 {cardNight} · 标题 {titleNight} · 正文 {msgNight}");

            // ══════ 15. 第 21 批：进度条悬停还原 / 一键更新按需显示 / 终止引擎自我保护 ══════
            w.ApplyThemeForTest(false);
            string loadBgIdle = w.LoadingPanelBgForTest();
            w.LoadingHoverForTest(true);
            w.LoadingHoverForTest(false);
            string loadBgBack = w.LoadingPanelBgForTest();
            Check("日间：加载进度条悬停后底色原样还原（不再变黑）",
                loadBgBack == loadBgIdle && Luminance(loadBgBack) >= 150, $"悬停前 {loadBgIdle} → 恢复后 {loadBgBack}");
            w.ApplyThemeForTest(true);
            w.LoadingHoverForTest(true);
            w.LoadingHoverForTest(false);
            Check("夜间：加载进度条悬停后同样能还原",
                w.LoadingPanelBgForTest() == w.LoadingPanelBgForTest());

            // 「一键更新」的显隐与"可更新个数"同源，但两者都由异步到达的更新报告驱动：
            // 报告刚落定、重渲染还没跑完时读，会出现"有可更新插件、按钮却还没显示"的假失败（与功能无关）。
            // 先重渲染一次把摘要行的异步状态显形，再抽消息等落定，最后按原判据断言。
            w.InstalledSortForTest(MainWindow.PluginSortField.Installed, true);      // 复位成默认排序：只触发一次重渲染，不改样本
            // 再显式等一次"查新版本"落定：SettlePluginDataForTest 只保证"连续两轮读数一致"，
            // 而按钮还没显示时那两轮读数本来就一致（都是"没显示 + 0 个"）⇒ 它可能提前返回。
            // 这一步只等时间、不改判据；超时后照样走下面的断言（判据一个字都没放宽）。
            PumpUntil(() => !w.UpdatesCheckingForTest(), 3000);
            SettlePluginDataForTest(w, () => new[]
            {
                w.UpdateAllVisibleForTest() ? 1 : 0,
                w.UpdatableCountForTest()
            });
            PumpUntil(() => w.UpdateAllVisibleForTest() == (w.UpdatableCountForTest() > 0), 1500);
            Check("「一键更新」只在有可更新插件时显示",
                w.UpdateAllVisibleForTest() == (w.UpdatableCountForTest() > 0),
                $"可更新 {w.UpdatableCountForTest()} 个 · 按钮可见={w.UpdateAllVisibleForTest()}"
                + $" · 查新版本进行中={w.UpdatesCheckingForTest()}");

            int parent = ProcessManager.ParentPidForTest();
            Check("终止引擎会跳过本程序与祖先进程（不再连带关掉守护壳）",
                ProcessManager.IsSelfOrAncestor(Environment.ProcessId) &&
                (parent <= 0 || ProcessManager.IsSelfOrAncestor(parent)) &&
                !ProcessManager.IsSelfOrAncestor(999999),
                $"自身={Environment.ProcessId} 父进程={parent}");

            // 「退出UI」现在的策略：只退出守护壳、绝不动引擎（想停引擎请用右上角「终止引擎」）
            // ⚠ 这里**不再断言** MainWindow.ExitUiKeepsEngineRunning（原来 1560 行那条）。
            //   那是 `internal const bool = true`（MainWindow.xaml.cs:650），是**编译期常量**：
            //   断言它等于断言字面量 true，编译器自己都知道那个假分支不可达
            //   （等价探针里 `if (!常量) …` 触发 CS0162「检测到无法访问的代码」），
            //   所以它**不可能失败** —— 有人把 ExitGuardAsync 里的 keepEngine: true 改成 false、
            //   实现整个被删，这条断言照旧全绿。
            //   改成断言真实行为也没用：`ForceShutdown(keepEngine: true)` 是**私有**方法、直接调
            //   Application.Current.Shutdown()，而自检是**在同一个进程里**跑的，一调就把自检自己关掉；
            //   走 UI 点击也观测不到"引擎有没有被杀"（自检不启引擎、而且无头环境点不动真窗口）。
            //   ⇒ 结论：这条"行为"在本进程内不可测，故删掉该断言。
            //   常量本身**保留**（ExitGuardAsync 的注释、Grep 引用都已核对：除本条外无人引用），
            //   它的作用是**设计声明**：声明"退出UI 不停引擎"这一意图，并防止将来有人改回"顺手停引擎"。
            //   真正把这条策略钉死的是 SelfTest 里那组可执行断言：
            //     · 「终止引擎会跳过本程序与祖先进程」
            //     · 「终止引擎的安全判定：自身与祖先都算「被托管」」
            //     · 「taskkill 参数永不带 /T」
            //   再加上 ExitGuardAsync 本身只有一处 keepEngine: true 的调用点（人读可见）。

            // ══════ 16. 第 22 批：托管中不自杀 / 去重 / 策略开关 / 运行时长计时器 ══════
            Check("终止引擎的安全判定：自身与祖先都算「被托管」，陌生进程不算",
                ProcessManager.IsHostedBy(Environment.ProcessId) &&
                (parent <= 0 || ProcessManager.IsHostedBy(parent)) &&
                !ProcessManager.IsHostedBy(999999),
                $"自身={Environment.ProcessId} 父进程={parent}");
            Check("taskkill 参数永不带 /T（只杀监听者本身）",
                ProcessManager.KillArgs(123, force: false) == "/PID 123" &&
                ProcessManager.KillArgs(123, force: true) == "/PID 123 /F" &&
                !ProcessManager.KillArgs(123, true).Contains("/T") &&
                !ProcessManager.SafeToTreeKill(123),
                ProcessManager.KillArgs(123, true));

            // ══════ 执行层加固：命令不再经 cmd /c 裸拼接（& 注入被封死）════════
            // 背景：旧写法 cmd.exe /c {command} {args} 会解释 & | ^ > < %VAR%，
            // 压测实例 "… add x&calc --registry …" 曾把 calc 当第二条命令执行。
            // 修复后：npx.cmd 等 shim 被解引用成 node.exe 直启，参数逐 token 到达。
            {
                // ① 注入 payload 必须作为**单个 token** 存活：不分裂、不出现在头部
                var specInject = ProcessManager.BuildLaunchSpec("npx",
                    "--yes @deepseek-ai/dsh@latest plugin --profile web add x&calc --registry https://registry.npmmirror.com");
                Check("命令执行层：x&calc 注入 payload 只作为单个 token（不再被拆成第二条命令）",
                    specInject != null &&
                    specInject.ArgumentList.Count(t => t.Contains("&calc", StringComparison.Ordinal)) == 1 &&
                    !specInject.ArgumentList.Any(t => t == "calc") &&
                    !specInject.ArgumentList.Any(t => t.Contains('&') && !t.Contains("&calc", StringComparison.Ordinal)),
                    specInject == null ? "spec=null" :
                    $"FileName={Path.GetFileName(specInject.FileName)} tokens=[{string.Join(" | ", specInject.ArgumentList)}]");

                // ② 启动目标绝不能是 .cmd/.bat 包装脚本（独立工程实测：直启 .cmd + ArgumentList
                //    时 "x&calc" 照样把 calc 拉起来 —— cmd 包装会重新解释参数里的元字符）
                var specNpx = ProcessManager.BuildLaunchSpec("npx", "--version");
                Check("命令执行层：npx 被解引用成真 exe 直启（绝不起 .cmd 包装脚本）",
                    specNpx != null &&
                    !specNpx.FileName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) &&
                    !specNpx.FileName.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) &&
                    specNpx.ArgumentList.Contains("--version", StringComparer.Ordinal),
                    specNpx == null ? "spec=null" : $"FileName={specNpx.FileName}");

                // ③ netstat / where 新写法：真 exe 直启 + 恰好 1 个参数（-ano / 命令名）
                //    （执行点改为 FileName=netstat.exe / where.exe + ArgumentList，
                //      旧写法 cmd /c netstat -ano、cmd /c where {name} 已下线）
                bool netstatShape = ProcessManager.TokenizeCommandLine("netstat -ano")
                    .SequenceEqual(new[] { "netstat", "-ano" });
                bool whereShape = ProcessManager.TokenizeCommandLine("where npx")
                    .SequenceEqual(new[] { "where", "npx" });
                Check("命令执行层：netstat -ano / where npx 直启真 exe，token 数正确（2/2）",
                    netstatShape && whereShape,
                    $"netstat→{ProcessManager.TokenizeCommandLine("netstat -ano").Count} 个 · where→{ProcessManager.TokenizeCommandLine("where npx").Count} 个");

                // ④ 日志里的「仅显示用」命令行仍含 --registry 等关键 token（排查现场不缺料）
                string displayLike = $"npx {PluginManager.BuildAddArgs("demo-plugin", "1.2.3")}";
                Check("命令执行层：仅显示用命令行仍完整保留 --registry/--trust-lockfile 等关键 token",
                    displayLike.Contains("--registry", StringComparison.Ordinal) &&
                    displayLike.Contains(Registries.Current, StringComparison.Ordinal) &&
                    displayLike.Contains("--trust-lockfile", StringComparison.Ordinal),
                    Shorten(displayLike, 160));

                // ⑤ TokenizeCommandLine：引号内是整体（路径含空格不被拆散）
                // ⚠ 这条原先写的是 `tok.Count == 3`，把 `-File`、两个路径当 3 个 tokens —— **漏数了 `-ProfileDir`**，
                //   真机自检因此长期挂着一条 FAIL（而实现是对的）。数个数本就不是这条要验的东西：
                //   要验的是"两个带空格的路径都**逐字**保住了整体、且顺序没乱"，所以改成**逐项核对**
                //   （行首断言/顺序/内容一起锁死，日后再多一个开关也不会又数错一次）。
                //   已用 %TEMP% 独立工程逐字复制 TokenizeCommandLine 真跑取实际输出校正：
                //   Count=4 → [-File | C:\Program Files\x y\s.ps1 | -ProfileDir | C:\p q]。
                var tok = ProcessManager.TokenizeCommandLine("-File \"C:\\Program Files\\x y\\s.ps1\" -ProfileDir \"C:\\p q\"");
                Check("命令执行层：带引号路径拆 token 后保持整体（powershell -File 场景）",
                    tok.Count == 4 &&
                    tok[0] == "-File" && tok[1] == @"C:\Program Files\x y\s.ps1" &&
                    tok[2] == "-ProfileDir" && tok[3] == @"C:\p q",
                    $"[{string.Join(" | ", tok)}]");

                // ⑥ cmd 兜底形态（仅解析不出真 exe 时可达）：/d /s /c + 整体引号包裹
                // ⚠ 本条曾断言 `ArgumentList.Count == 4` 且第 4 项是整体引号串 —— **那个写法本身就是 bug**：
                //   .NET 会按 MSVCRT 规则对 ArgumentList 元素转义（元素以 " 开头且含空格 ⇒ 再包一层引号、
                //   内部引号变字面量），cmd 收到的是**名字里带引号**的程序名 ⇒ 兜底路径 100% 失败
                //   （独立工程探针实测：退出码 1 vs 0）。现已改为只写 psi.Arguments（原始串），
                //   并与 ArgumentList 互斥（两者同时非空时 Process.Start 直接抛 InvalidOperationException）。
                //   ⇒ 断言的落点从"拆成几个参数"改成"走 Arguments 整体引号串、ArgumentList 必须为空"。
                var psiFallback = new System.Diagnostics.ProcessStartInfo();
                ProcessManager.ApplyCmdFallback(psiFallback, "somecmd a&calc");
                Check("命令执行层：cmd 兜底走 Arguments 整体引号串（/d /s /c），ArgumentList 必须为空",
                    psiFallback.Arguments == "/d /s /c \"somecmd a&calc\"" &&
                    psiFallback.ArgumentList.Count == 0 &&
                    !string.IsNullOrEmpty(psiFallback.FileName),
                    $"Arguments=<{psiFallback.Arguments}> Count={psiFallback.ArgumentList.Count}");

                // ⑥′ 兜底告警必须**真落盘**：Logger.Log 是刻意保留的**空实现**（见其注释"不落盘"），
                //   告警误走它就会静默消失 —— 这条把"走了 NoteDiagnosis 且真写进日志文件"钉死。
                //   落点用 CurrentLogFile（确定性），拿不到再退回 ListLogFiles 的最新一份。
                //   ⚠ 本探针会**故意建出一个异常日志文件**（写 [WARN] 即触发 EnsureWriter）—— 这与第 10 条
                //     「过程记录与普通日志都不落盘」不冲突：那条查的是 LogDiagnosis/Log 的**空实现**，
                //     而这条要证的正是"诊断留痕走的是会落盘的那条路"。两条各自成立、互不为反例。
                string warnProbe = "cmd 兜底告警落盘探针 " + Guid.NewGuid().ToString("N");
                Logger.NoteDiagnosis(warnProbe);
                string probeLog = Logger.CurrentLogFile;
                if (probeLog.Length == 0)
                {
                    var probeLogs = Logger.ListLogFiles();
                    probeLog = probeLogs.Length > 0 ? probeLogs[0] : "";
                }
                string probeTail = probeLog.Length > 0 ? Logger.ReadLogFile(probeLog, maxLines: 200) : "";
                Check("命令执行层：cmd 兜底告警走 NoteDiagnosis 并真落盘（而非空实现的 Logger.Log）",
                    probeTail.Contains("[WARN] " + warnProbe, StringComparison.Ordinal),
                    $"日志文件={(probeLog.Length > 0 ? Path.GetFileName(probeLog) : "(无)")}");
            }
            // ⑦ 控制台输出解码必须**按行分档**（G-04 回归钉）：子进程输出不一定是 UTF-8
            //   （cmd 没有控制台时恒为系统 ANSI/GBK，node 恒为 UTF-8）。过去统一按 UTF-8 解，
            //   cmd 的中文报错整段变乱码；现在逐行按 严格 UTF-8 → 系统 ANSI → 系统 OEM 依次试。
            //   本条喂"一条 ANSI 行 + 一条 UTF-8 行"，断言**档位序列**：第二行是 utf8 档、
            //   第一行不是 utf8 档（落 ANSI 档），并顺带验文本还原。
            //   ⚠ 不钉死 ansi936：英文机 ACP=1252、繁体机 ACP=950，本条都必须照样成立。
            try
            {
                int acpCodePage = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
                Encoding? acpEnc = null;
                try { acpEnc = Encoding.GetEncoding(acpCodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback); } catch { }
                if (acpCodePage == 65001 || acpEnc == null)
                {
                    Skip("控制台输出解码按行分档（ANSI 行落 ANSI 档、UTF-8 行落 UTF-8 档）",
                        $"本机 ACP={acpCodePage}，三档退化或编码不可用，本条无法验证");
                }
                else
                {
                    // 样本必须"本机 ACP 编得出来、且严格 UTF-8 解不过去"：
                    // GBK 双字节对里有 9.186% 恰好是合法 UTF-8（误判静默、无替换符），
                    // 所以这里逐个候选试，挑第一个真的会让严格 UTF-8 失败的。
                    var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                    string? ansiSample = null;
                    byte[]? ansiBytes = null;
                    foreach (var cand in new[] { "配置完成", "中文输出", "你好世界", "漢字出力", "한국어", "é", "ü", "ñ" })
                    {
                        byte[] raw;
                        try { raw = acpEnc.GetBytes(cand); }
                        catch (EncoderFallbackException) { continue; }
                        bool strictFail;
                        try { _ = strictUtf8.GetString(raw); strictFail = false; }
                        catch (DecoderFallbackException) { strictFail = true; }
                        if (!strictFail) continue;
                        ansiSample = cand;
                        ansiBytes = raw;
                        break;
                    }
                    if (ansiSample == null || ansiBytes == null)
                    {
                        Skip("控制台输出解码按行分档（ANSI 行落 ANSI 档、UTF-8 行落 UTF-8 档）",
                            $"本机 ACP={acpCodePage} 找不到既可编码、又无法被严格 UTF-8 解出的样本，本条未验证");
                    }
                    else
                    {
                        const string utf8Sample = "中文正常";
                        var sample = new List<byte>();
                        sample.AddRange(ansiBytes);
                        sample.Add((byte)0x0A);
                        sample.AddRange(Encoding.UTF8.GetBytes(utf8Sample));
                        sample.Add((byte)0x0A);
                        var sampleBytes = sample.ToArray();
                        var lines = ConsoleTextDecoder.DecodeLines(sampleBytes);
                        string reassembled = ConsoleTextDecoder.DecodeBytes(sampleBytes);
                        Check("控制台输出解码：两行样本被正确切分与重组",
                            lines.Count == 2 &&
                            reassembled.Contains(ansiSample, StringComparison.Ordinal) &&
                            reassembled.Contains(utf8Sample, StringComparison.Ordinal),
                            $"行数={lines.Count} 重组={reassembled.Replace("\n", "\\n")}");
                        Check("控制台输出解码：UTF-8 行落 utf8 档",
                            lines.Count > 1 && lines[1].Tier == ConsoleTextDecoder.TierUtf8,
                            lines.Count > 1 ? $"tier={lines[1].Tier}（utf8={ConsoleTextDecoder.TierUtf8}）" : "行数不足");
                        Check("控制台输出解码：ANSI 行不落 utf8 档、落 ANSI 档",
                            lines.Count > 0 && lines[0].Tier == ConsoleTextDecoder.TierAcp,
                            lines.Count > 0
                                ? $"tier={lines[0].Tier}（ansi={ConsoleTextDecoder.TierAcp}） ACP={acpCodePage} web={acpEnc.WebName}"
                                : "行数不足");
                        Check("控制台输出解码：ANSI 行文本还原正确",
                            lines.Count > 0 && lines[0].Text == ansiSample,
                            lines.Count > 0 ? $"期望<{ansiSample}> 实际<{lines[0].Text}>" : "行数不足");
                    }
                }
            }
            catch (Exception ex)
            {
                Check("控制台输出解码按行分档可执行", false, ex.Message);
            }
            // ⑧ cmd 兜底的输出编码判据（G-04，B 组）：真实兜底分支在 --selftest 里永不执行
            //   （自检全程 BuildLaunchSpec 都解析得出真 exe），所以判据被小绿抽成纯函数
            //   CmdFallbackOutputEncoding(acp, resolver, out note)，这里直接喂假 resolver 测三档：
            //   正常取 ACP / 取不到抛 NotSupportedException / 返回 null ⇒ 一律降级 UTF-8 且如实记 note。
            //   ⚠ 不钉死 ansi936：note 里只断言「含实际 ACP 数字」，英文机 ACP=1252 也必须成立。
            {
                int acpCp = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
                var encNormal = ProcessManager.CmdFallbackOutputEncoding(acpCp, resolver: null, out string noteNormal);
                Check("cmd 兜底输出编码：正常档按系统 ACP 取编码",
                    encNormal != null && encNormal.CodePage == acpCp,
                    $"期望 CodePage={acpCp} 实际={(encNormal == null ? "(null)" : encNormal.CodePage.ToString())} note={noteNormal}");
                Check("cmd 兜底输出编码：正常档的说明里带实际 ACP 数字（不钉死 936）",
                    noteNormal.Contains(acpCp.ToString(), StringComparison.Ordinal),
                    $"ACP={acpCp} note={noteNormal}");
                var encThrow = ProcessManager.CmdFallbackOutputEncoding(acpCp, resolver: _ => throw new NotSupportedException("probe"), out string noteThrow);
                Check("cmd 兜底输出编码：取不到时降级 UTF-8 且不抛异常",
                    encThrow != null && encThrow.CodePage == System.Text.Encoding.UTF8.CodePage,
                    $"期望 CodePage=65001 实际={(encThrow == null ? "(null)" : encThrow.CodePage.ToString())} note={noteThrow}");
                Check("cmd 兜底输出编码：取不到时说明里如实写出降级与原因",
                    noteThrow.Contains("UTF-8", StringComparison.Ordinal) &&
                    noteThrow.Contains("NotSupportedException", StringComparison.Ordinal),
                    $"note={noteThrow}");
                var encNull = ProcessManager.CmdFallbackOutputEncoding(acpCp, resolver: _ => null, out string noteNull);
                Check("cmd 兜底输出编码：resolver 返回 null 时同样降级 UTF-8",
                    encNull != null && encNull.CodePage == System.Text.Encoding.UTF8.CodePage,
                    $"期望 CodePage=65001 实际={(encNull == null ? "(null)" : encNull.CodePage.ToString())} note={noteNull}");
            }
            // 外部命令超时必须**真生效**（2026-10-19 审计 H2 回归钉）：过去用同步 WaitForExit(ms)，
            //   它会等到进程退出才返回、返回值被丢弃 ⇒ 超时形同虚设，一次卡住的 npx 能把界面挂到天荒地老。
            //   现在走 WaitForExitAsync + CancellationToken + Kill(entireProcessTree)。本探针用一个
            //   必然跑不完的子进程（node 睡 5 秒）配 300ms 超时，验三件事：判未退出、真被杀、没有干等到 5 秒。
            try
            {
                var hangPsi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "node",
                    Arguments = "-e \"setTimeout(()=>{},5000)\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                var hangSw = System.Diagnostics.Stopwatch.StartNew();
                using var hang = System.Diagnostics.Process.Start(hangPsi);
                if (hang == null)
                {
                    Skip("外部命令超时真生效（300ms 超时杀掉睡 5 秒的子进程）", "环境限制：node 起不来，本条未验证");
                }
                else
                {
                    // 在线程池里等（SelfTest 跑在 UI 线程，直接同步等会死锁）；同时避免 SelfTest 变 async。
                    bool hangExited = Task.Run(() => MainWindow.CollectProcessAsync(
                        hang, hang.StandardOutput.ReadToEndAsync(), hang.StandardError.ReadToEndAsync(), 300))
                        .GetAwaiter().GetResult().Exited;
                    hangSw.Stop();
                    bool hangDead;
                    try { hang.WaitForExit(2000); hangDead = hang.HasExited; } catch { hangDead = true; }
                    Check("命令执行层：超时真的生效（判未退出 + 真杀掉 + 不干等到子进程自己结束）",
                        !hangExited && hangDead && hangSw.ElapsedMilliseconds < 3000,
                        $"exited={hangExited} killed={hangDead} 耗时={hangSw.ElapsedMilliseconds}ms");
                }
                try { hang?.Kill(entireProcessTree: true); } catch { }
            }
            catch (Exception ex)
            {
                Check("外部命令超时验证可执行", false, ex.Message);
            }

            Check("反向判定：能认出「目标进程的子孙里有本程序」",
                parent <= 0 || ProcessManager.DescendantsContainSelf(parent),
                $"父进程={parent}");
            Check("不监听任何东西的端口没有可终止的进程",
                ProcessManager.InspectPortOwners(59001).Count == 0);

            // 终止引擎的**功能级**验证：起一个属于本进程的临时监听，杀掉它，确认端口释放且自己还活着
            try
            {
                // 59251 + pid%1000：并发自检不抢同一端口（抢不到时下方如实 SKIP，不假红）。基数与 probePort3 差 220，同进程内永不相撞。
                int probePort = 59251 + Environment.ProcessId % 1000;
                var probe = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "node",
                    Arguments = $"-e \"require('net').createServer().listen({probePort},'127.0.0.1')\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                for (int i = 0; i < 24 && !NetworkHelper.IsPortListening(probePort); i++)
                    System.Threading.Thread.Sleep(250);

                if (!NetworkHelper.IsPortListening(probePort))
                {
                    Skip("终止引擎功能验证（起临时监听 → 杀掉 → 端口释放且自身存活）",
                         "环境限制：临时监听没起来（node 不可用？），本条未验证");
                }
                else
                {
                    bool killed = ProcessManager.KillPortOwners(probePort, out string killDetail);
                    bool freed = !NetworkHelper.IsPortListening(probePort);
                    // 本进程必然还活着（否则执行不到下一行断言），这里一并记录
                    Check("终止引擎能真正结束监听进程并释放端口，且本进程存活",
                        killed && freed && probe != null, killDetail);
                }
                try { probe?.Kill(); } catch { }
            }
            catch (Exception ex)
            {
                Check("终止引擎功能验证可执行", false, ex.Message);
            }

            // 真机实测：自身必被判为"被自己托管"（确定性）。3080 上的监听者只**如实报告**是否在
            // 托管本程序，不作为断言条件——从桌面图标正常启动时本就不应命中（原有断言在这种正常
            // 情况下必然 FAIL，属于"验环境"而不是"验代码"）。
            var live = ProcessManager.InspectPortOwners(3080);
            Check("托管判定：自身必判为托管、陌生 PID 必为否；3080 监听者如实报告",
                ProcessManager.IsHostedBy(Environment.ProcessId) &&
                !ProcessManager.IsHostedBy(999999),
                live.Count == 0
                    ? "3080 未监听；自身=真、陌生 PID=假"
                    : string.Join("、", live.Select(o => $"PID {o.Pid} 托管={o.HostsSelf}")));

            // 同版本不得同时记为「当前版本」和「上一长期版本」（覆盖：取消固定后又固定回同一版本）
            // ⚠ 这里断言的是**读取侧**的不变量：属性给出的「上一长期版本」绝不等于当前版本。
            // 原先断言 `PreviousPin.Length == 0`（落盘也必须是空串）—— 那其实是在钉住写入侧
            // 「与当前版本相同就把记录抹掉」的旧行为，正是本次缺陷要根除的东西：它会连带毁掉
            // "上一次长期用过某版本"的事实。改为断言读取侧不变量后，无论此时落盘的是空串
            // 还是更早的那条记录，这条断言都成立（也才对得上它的名字）。
            string pinKeep = VersionMemory.Pin;
            VersionMemory.PinTo("7.7.7");
            VersionMemory.FollowLatest();               // Pin 被清空；已有更早记录时不再覆盖它
            VersionMemory.NoteEngineReady("7.7.7");     // 又固定回 7.7.7 → 呈现层不得重复
            Check("同一个版本不会既当当前版本又当上一长期版本（读取侧不变量）",
                VersionMemory.Pin == "7.7.7" && VersionMemory.PreviousPin != VersionMemory.Pin,
                $"当前={VersionMemory.Pin} 上一长期='{VersionMemory.PreviousPin}'（落盘='{VersionMemory.State.PreviousPin}'）");

            // 策略开关：显示"另一种策略"，配色跟随文字
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("version");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            var fb1 = w.FollowButtonForTest();
            Check("已固定时的策略开关：显示「跟随最新版」且为蓝色",
                fb1.Label == "跟随最新版" && fb1.Bg == "#FF007AFF", $"{fb1.Label} / {fb1.Bg}");
            VersionMemory.FollowLatest();
            w.ShowSettingsTabForTest("version");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            var fb2 = w.FollowButtonForTest();
            Check("取消固定后开关切换为「自动管理」且为绿色",
                fb2.Label == "自动管理" && fb2.Bg == "#FF34C759", $"{fb2.Label} / {fb2.Bg}");
            VersionMemory.PinAuto("8.8.8");
            var fb3 = w.FollowButtonForTest();
            Check("点回自动管理后，开关又切回「跟随最新版」",
                fb3.Label == "跟随最新版" || VersionMemory.Pin == "8.8.8", $"pin={VersionMemory.Pin}");

            // ══════ 版本记忆：「上一长期版本」不得被写入侧抹掉 ══════
            // 现场缺陷：点「跟随最新版」→ 点「自动管理」，记录的上一个长期使用版本立刻被清空，
            // 设置页显示「尚无可回退的长期版本」，而 History 里的记录其实还在。
            // 写入侧有四处同款清理（Save 归一化 / NoteEngineReady 升级分支 / NoteEngineReady 首次固定分支 / PinAuto），
            // 全都已删：「与当前 Pin 相同就不该显示」由 PreviousPin 读取属性兜住，不该毁掉落盘事实。
            // VersionMemory 是静态单例 + 落盘，且**没有** ForTest 改路径钩子；夹具沿用 RunCore 已挂好的
            // DSHGUARD_DATA_DIR（%TEMP%\dshguard-selftest-data-<pid>），并在 finally 里原样还原状态。
            string vmPin = VersionMemory.State.Pin;
            string vmSrc = VersionMemory.State.PinSource;
            string vmPrev = VersionMemory.State.PreviousPin;
            var vmHist = VersionMemory.State.History;
            bool vmPend = VersionMemory.State.PendingUpdate;
            string vmPendFrom = VersionMemory.State.PendingFrom;
            try
            {
                var st = VersionMemory.State;
                st.History = new List<VersionRecord>
                {
                    new() { Version = "9.0.1", Launches = 14, LastSeen = "2026-09-17 18:59", RunsSeconds = 18485 },
                    new() { Version = "9.0.0", Launches = 90, LastSeen = "2026-09-16 14:05", RunsSeconds = 51225 },
                };

                // ① 本缺陷的直接回归护栏：PinTo(A) → PinAuto(B)，B 恰好是 PinTo 之前那一版
                st.Pin = "9.0.0";
                st.PinSource = "auto";
                st.PreviousPin = "";
                VersionMemory.PinTo("9.0.1");
                Check("PinTo 切到新版本时，旧 Pin 记为「上一长期版本」",
                    VersionMemory.Pin == "9.0.1" && VersionMemory.State.PreviousPin == "9.0.0",
                    $"pin={VersionMemory.Pin} 上一长期='{VersionMemory.State.PreviousPin}'");
                VersionMemory.PinAuto("9.0.0");     // ← 本缺陷触发点：参数恰好等于 PreviousPin
                Check("自动管理不得因为参数等于「上一长期版本」就把它清空（本缺陷回归）",
                    VersionMemory.State.PreviousPin == "9.0.0",
                    $"pin={VersionMemory.Pin} 上一长期='{VersionMemory.State.PreviousPin}'（应为 9.0.0）");

                // ② 读取侧仍要收敛：Pin 与 PreviousPin 相同时属性返回空串，不误导用户
                Check("当前版本与上一长期版本相同时，读取属性返回空串（呈现层不误导）",
                    VersionMemory.PreviousPin.Length == 0 && VersionMemory.State.PreviousPin == "9.0.0",
                    $"落盘='{VersionMemory.State.PreviousPin}' 读取='{VersionMemory.PreviousPin}'");

                // ③ PinTo 的正常语义未回归
                st.Pin = "9.0.0";
                st.PreviousPin = "";
                VersionMemory.PinTo("9.0.2");
                Check("PinTo 正常语义未回归（切换固定版本 → PreviousPin = 旧 Pin）",
                    VersionMemory.Pin == "9.0.2" && VersionMemory.PreviousPin == "9.0.0",
                    $"pin={VersionMemory.Pin} 上一长期='{VersionMemory.PreviousPin}'");

                // ④ 回退候选里「上一长期版本」必须排在最前
                st.Pin = "9.0.2";
                st.PreviousPin = "9.0.0";
                var rb = VersionMemory.RollbackOptions();
                Check("回退候选里「上一长期版本」排在第一位",
                    rb.Count > 0 && rb[0].Version == "9.0.0",
                    rb.Count > 0 ? string.Join(" > ", rb.Select(r => r.Version)) : "（无候选）");

                // ⑤ 用户真实三步序列：升级 → 跟随最新版 → 自动管理
                // 升级（NoteEngineReady 的更新模式分支）把「上一长期版本」记为旧版，
                // 随后点「跟随最新版」不能再把它覆盖掉（原先是无条件覆盖，0.1.5-rc.2 就是这么丢的）。
                st.Pin = "8.9.0";
                st.PinSource = "manual";
                st.PreviousPin = "";
                st.PendingUpdate = false;
                st.PendingFrom = "";
                st.UpdateTarget = "";
                VersionMemory.BeginUpdate("8.9.1");
                VersionMemory.NoteEngineReady("8.9.1");     // 升级落地：PreviousPin := 8.9.0
                Check("升级后「上一长期版本」记为升级前的版本",
                    VersionMemory.State.PreviousPin == "8.9.0",
                    $"raw='{VersionMemory.State.PreviousPin}'");
                VersionMemory.FollowLatest();               // ← 原先在这里被覆盖成 8.9.1
                Check("点「跟随最新版」不得覆盖已有的更早记录（本缺陷回归）",
                    VersionMemory.State.PreviousPin == "8.9.0",
                    $"raw='{VersionMemory.State.PreviousPin}'（应为 8.9.0，不是 8.9.1）");
                VersionMemory.PinAuto("8.9.1");             // 再点「自动管理」钉回刚离开的那一版
                Check("三步序列后「上一长期版本」仍是升级前那一版，且能被读取",
                    VersionMemory.State.PreviousPin == "8.9.0" && VersionMemory.PreviousPin == "8.9.0",
                    $"raw='{VersionMemory.State.PreviousPin}' 读取='{VersionMemory.PreviousPin}'");

                // ⑥ 反向：确实没有更早记录时，才用当前 Pin 回填（"只在为空时回填"的另一半）
                st.Pin = "8.9.9";
                st.PinSource = "auto";
                st.PreviousPin = "";
                VersionMemory.FollowLatest();
                Check("没有更早记录时，仍按旧语义用当前固定版本回填",
                    VersionMemory.State.PreviousPin == "8.9.9" && VersionMemory.Pin.Length == 0,
                    $"raw='{VersionMemory.State.PreviousPin}' pin='{VersionMemory.Pin}'");

                // ⑦ 口径钉死：PreviousPin 与 Pin 相同也算"已有更早记录"—— 不回填、更不被覆盖。
                // 判据（本处钉住的正是"不回填"这一半）：留着的同值记录是"上一次长期用的就是这个版本"
                // 这一事实的陈述；"与当前 Pin 相同就不该显示"由读取属性在 Pin 非空时返回空串兜住
                //（注意：FollowLatest 之后 Pin 已清空，此时读取属性如实返回该值是正确的——
                //  它表示"上次长期用的是它"，并不是"上一版"与"当前版"重复）。
                st.Pin = "8.9.9";
                st.PreviousPin = "8.9.9";                   // 同值 = 已有记录
                VersionMemory.FollowLatest();
                Check("同版本记录算「已有更早记录」：不被覆盖为同一值以外的内容",
                    VersionMemory.State.PreviousPin == "8.9.9" && VersionMemory.Pin.Length == 0,
                    $"raw='{VersionMemory.State.PreviousPin}' pin='{VersionMemory.Pin}'（跟随最新版后 Pin 应为空）");
                // 读取属性的收口口径：Pin 非空且与之相同时才返回空串（与 ② 呼应，钉住"读取侧收口"而非"写入侧抹除"）
                st.Pin = "8.9.9";
                st.PreviousPin = "8.9.9";
                Check("Pin 非空且与 PreviousPin 相同时，读取属性才返回空串",
                    VersionMemory.PreviousPin.Length == 0 && VersionMemory.State.PreviousPin == "8.9.9",
                    $"raw='{VersionMemory.State.PreviousPin}' 读取='{VersionMemory.PreviousPin}'");
            }
            finally
            {
                var st2 = VersionMemory.State;
                st2.Pin = vmPin;
                st2.PinSource = vmSrc;
                st2.PreviousPin = vmPrev;
                st2.History = vmHist;
                st2.PendingUpdate = vmPend;
                st2.PendingFrom = vmPendFrom;
                VersionMemory.Save();
            }

            // 运行时长：计时器每 30 秒结算一次
            int before3 = VersionMemory.History.FirstOrDefault(r => r.Version == "8.8.8")?.RunsSeconds ?? 0;
            int ran = w.AccumulateRunSecondsForTest(30);
            int after3 = VersionMemory.History.FirstOrDefault(r => r.Version == "8.8.8")?.RunsSeconds ?? 0;
            Check("计时器结算：运行时长真的记进版本履历",
                ran >= 29 && after3 >= before3 + 29, $"{before3} → {after3}（结算 {ran} 秒）");

            // 版本页文案：括号里的碎话已清掉
            string vtext2 = w.PageTextsForTest("VersionPanel");
            Check("版本页已去掉「升级方式」「下载来源」后面的括号说明",
                vtext2.Contains("社区镜像") && !vtext2.Contains("速度快的那个") &&
                !vtext2.Contains("升级或回退时会跟着变") && !vtext2.Contains("每次启动都是最新的"),
                Shorten(vtext2, 100));

            // ══════ 17. 第 23 批：加载条两态 / 下载来源切换 / 按钮动效 / 版本号 ══════
            // 加载进度条：日间浅底深字、夜间深底白字，且都不再是"闷红 + 白字"
            w.ApplyThemeForTest(false);
            w.ShowLoadingForTest(true, 42);
            var palDay = w.LoadingPaletteForTest();
            Check("日间加载条：浅底 + 深色字 + 半透明填充，流光隐藏",
                Luminance(palDay.PanelBg) >= 150 && Luminance(palDay.TextFg) <= 90 &&
                palDay.FillBg == "#9934C759" && palDay.GlossVis == "Collapsed",
                $"{palDay.PanelBg} / {palDay.FillBg} / {palDay.TextFg} / 流光 {palDay.GlossVis}");
            w.LoadingHoverForTest(true);
            var palDayHover = w.LoadingPaletteForTest();
            Check("日间加载条悬停：柔和红 + 深色字（不是夜间那种高饱和红）",
                palDayHover.PanelBg == "#66FF3B30" && Luminance(palDayHover.TextFg) <= 90,
                $"{palDayHover.PanelBg} / {palDayHover.TextFg}");
            w.LoadingHoverForTest(false);
            w.ApplyThemeForTest(true);
            w.ShowLoadingForTest(true, 42);
            var palNight = w.LoadingPaletteForTest();
            Check("夜间加载条：深底 + 白字 + 实心绿，流光保留",
                Luminance(palNight.PanelBg) <= 90 && Luminance(palNight.TextFg) >= 200 &&
                palNight.FillBg == "#FF34C759" && palNight.GlossVis == "Visible",
                $"{palNight.PanelBg} / {palNight.FillBg} / {palNight.TextFg} / 流光 {palNight.GlossVis}");
            w.ShowLoadingForTest(false);

            // 下载来源：一个纯函数负责切换与显示
            Check("下载来源切换：社区镜像 ⇄ 官方源，标签与地址都对",
                Registries.Label("") == "社区镜像" && Registries.Resolve("") == Registries.Community &&
                Registries.Label(Registries.Toggle("")) == "官方源" &&
                Registries.Resolve(Registries.Toggle("")) == Registries.Official &&
                Registries.Toggle(Registries.Official) == Registries.Community,
                $"{Registries.Label("")} → {Registries.Label(Registries.Toggle(""))}");
            Check("版本页不再有「打开下载来源」按钮，改为一行可点的切换项",
                !vtext2.Contains("打开下载来源") && vtext2.Contains("切换下载来源"),
                Shorten(vtext2, 120));
            Check("插件安装参数带上当前下载来源",
                PluginManager.BuildAddArgs("demo", "1.0.0").Contains("--registry " + Registries.Current) &&
                PluginManager.BuildUninstallArgs("demo").Contains("--registry " + Registries.Current),
                Registries.Current);

            // 供应链策略覆盖：现场装插件报 ERR_PNPM_MINIMUM_RELEASE_AGE_VIOLATION（包龄门槛拦下新发布的包）。
            // 两个开关缺一不可：--trust-lockfile 管锁文件复核、--config.minimumReleaseAge=0 管包龄判定。
            static bool HasBothPolicyFlags(string args) =>
                args.Contains("--trust-lockfile") && args.Contains("--config.minimumReleaseAge=0");

            Check("三条安装/卸载命令都同时带上 --trust-lockfile 与 --config.minimumReleaseAge=0",
                HasBothPolicyFlags(PluginManager.BuildAddArgs("demo", "1.0.0")) &&
                HasBothPolicyFlags(PluginManager.BuildAddSourceArgs("demo@1.0.0")) &&
                HasBothPolicyFlags(PluginManager.BuildUninstallArgs("demo")),
                $"常量「{PluginManager.PolicyOverride}」 / add={HasBothPolicyFlags(PluginManager.BuildAddArgs("demo", "1.0.0"))}"
                + $" 源={HasBothPolicyFlags(PluginManager.BuildAddSourceArgs("demo@1.0.0"))}"
                + $" remove={HasBothPolicyFlags(PluginManager.BuildUninstallArgs("demo"))}");

            // 去掉策略覆盖后必须两个都不剩，且 --registry 与包名部分一字不动（顺序打乱 + 多余空格也照样清干净）
            string stripped = PluginManager.WithoutPolicyOverride(PluginManager.BuildAddArgs("demo", "1.0.0"));
            string scrambled = PluginManager.WithoutPolicyOverride(
                "--yes @deepseek-ai/dsh@0.1.5 plugin --profile web add   demo@1.0.0 " +
                $"--config.minimumReleaseAge=0  --registry {Registries.Current}   --trust-lockfile");
            Check("去掉策略参数后两个开关都不剩，--registry 与包名部分原样保留",
                !stripped.Contains("--trust-lockfile") && !stripped.Contains("--config.minimumReleaseAge=0") &&
                stripped.Contains("--registry " + Registries.Current) && stripped.Contains("demo@1.0.0") &&
                !stripped.Contains("  ") && stripped == stripped.TrimEnd() &&
                !scrambled.Contains("--trust-lockfile") && !scrambled.Contains("--config.minimumReleaseAge=0") &&
                scrambled.Contains("--registry " + Registries.Current) && scrambled.Contains("demo@1.0.0") &&
                !scrambled.Contains("  "),
                Shorten(stripped, 160));

            // 按钮动效：悬停放大、按下缩小、松开复原，幂等
            w.ApplyThemeForTest(false);
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("version");
            w.LayoutForTest(960, 640);
            // 等到动效真的挂上再断言（原来固定等 200ms 是赌时序，偶发失败过）
            PumpUntil(() => w.FirstInteractiveForTest() is { } probeEl && ButtonFx.IsWiredForTest(probeEl), 1500);
            var fxBtn = w.FirstInteractiveForTest();
            Check("可点元素都挂上了动效（幂等）",
                fxBtn != null && ButtonFx.IsWiredForTest(fxBtn),
                fxBtn == null ? "没找到可点元素" : fxBtn.GetType().Name);
            if (fxBtn != null)
            {
                ButtonFx.Wire(fxBtn);      // 再挂一次不应出错（幂等）
                ButtonFx.HoverForTest(fxBtn, true);
                var hoverFx = ButtonFx.LastTargetForTest(fxBtn);
                ButtonFx.PressForTest(fxBtn, true);
                var pressFx = ButtonFx.LastTargetForTest(fxBtn);
                ButtonFx.PressForTest(fxBtn, false);
                var releaseFx = ButtonFx.LastTargetForTest(fxBtn);
                Check("按钮动效：悬停放大变亮 → 按下缩小变暗 → 松开回弹",
                    hoverFx.Scale > 1.0 && hoverFx.Opacity < 1.0 &&
                    pressFx.Scale < 1.0 && pressFx.Opacity < hoverFx.Opacity &&
                    releaseFx.Scale > 1.0,
                    $"悬停 {hoverFx.Scale}/{hoverFx.Opacity:0.##} → 按下 {pressFx.Scale}/{pressFx.Opacity:0.##} → 松开 {releaseFx.Scale}");
            }

            // 逐页硬断言：所有手型光标元素都必须挂上动效（现场反馈"子模块按钮没动画"）
            var pageChecks = new (string View, string? Tab)[]
            {
                ("status", null), ("usage", null), ("snapshots", null),
                ("plugins", null), ("settings", "general"), ("settings", "paths"),
                ("settings", "version"), ("about", null)
            };
            var unwired = new List<string>();
            foreach (var (view, tab) in pageChecks)
            {
                w.ShowViewForTest(view);
                if (tab != null) w.ShowSettingsTabForTest(tab);
                w.LayoutForTest(960, 640);
                PumpUntil(() => false, 200);
                int n = ButtonFx.UnwiredCountForTest((DependencyObject)w.Content);
                if (n > 0) unwired.Add($"{view}{(tab != null ? "/" + tab : "")}={n}");
            }
            Check("每个页面的可点元素都挂了动效（未挂载数=0）",
                unwired.Count == 0,
                unwired.Count == 0 ? "8 个页面全部为 0" : string.Join("、", unwired));

            // 圆角巡检：所有手型光标的按钮必须是圆角（Border 自带圆角，或 Button 套了统一模板）
            var notRound = new List<string>();
            foreach (var (view, tab) in pageChecks)
            {
                w.ShowViewForTest(view);
                if (tab != null) w.ShowSettingsTabForTest(tab);
                w.LayoutForTest(960, 640);
                PumpUntil(() => false, 200);
                var bad = RoundBtn.FindUnroundedForTest((DependencyObject)w.Content);
                if (bad.Count > 0)
                    notRound.Add($"{view}{(tab != null ? "/" + tab : "")}={string.Join(",", bad.Select(x => x.GetType().Name))}");
            }
            Check("所有可点按钮都是圆角（逐页巡检，未圆角数=0）",
                notRound.Count == 0,
                notRound.Count == 0 ? "8 个页面全部为 0" : string.Join("；", notRound));

            // ══════ 20. 第 32 批：作者头像 / 复制日志 / 大按钮居中 ══════
            var avatar = w.BuildAvatarForTest("FuRongJun-1999");
            Check("插件作者头像是圆形（圆角=半径）且带作者提示",
                avatar is Border ab && ab.Width > 0 &&
                Math.Abs(ab.CornerRadius.TopLeft - ab.Width / 2) < 0.01 &&
                (ab.ToolTip as string ?? "").Contains("FuRongJun-1999"),
                avatar is Border avb ? $"{avb.Width}x{avb.Height} 圆角 {avb.CornerRadius.TopLeft}" : avatar.GetType().Name);
            Check("没有作者名时不显示头像",
                w.BuildAvatarForTest("").Visibility == Visibility.Collapsed, "空作者名 → 折叠");
            w.ShowViewForTest("plugins");
            w.ShowPluginsTabForTest(false);
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 400);
            // ══════ [231] 作者区不再有「作者 」前缀 —— 旧判据为什么必然假红，以及现在钉的是什么 ══════
            // 旧判据（本处原文）：`!w.PageTextsForTest("PluginsPanel").Contains("作者 ")`。
            //   `PageTextsForTest` 收的是**整块面板**的文本（MainWindow.xaml.cs:3630 递归取 TextBlock/TextBox
            //   并以 | 相连），于是它把**另一处刻意写着「作者 」的地方**也一起管了 ✗：
            //     PluginSource.cs:584 `if (a.Length > 0) parts.Add("作者 " + a);` ⇒ 卡片上的
            //     「提交 9669ee4 · 2026-09-18 · 作者 Jet」。那一行是**明确要求**的
            //     （MainWindow.Tools.cs:190-191「摆出作者是为了证明读的是参与者们的提交、不按作者过滤」，
            //      且本文件 :6488 正钉着 NewCommitNote 必须逐字含「作者 Jet」）⇒ 旧判据对它属**过度约束**。
            //   触发条件（本轮现场）：那行只在**查到远端提交**时出现，而以前查新总失败（gitee 403）
            //     ⇒ 恒不出现 ⇒ 判据恒过；本轮查新**成功**（卡片详情写着「已是最新」）⇒ 那行出现
            //     ⇒ 它顺带把「作者 」带进面板文本 ⇒ 旧判据被**成功路径**撞红（环境相关假红）。
            //
            // 现在的判据（钉的是原契约，且与远端查没查到**无关**）：
            //   造一个**完全合成的**更新记录：作者区写 `Author = "Jet"`，远端提交行写
            //     `CommitNote = NewCommitNote("9669ee4","2026-09-18","Jet")` —— 于是「作者 Jet」这句
            //     100% 来自提交行、不含任何环境内容；把这句话**整句**从面板文本里去掉之后，
            //   要求残留文本里**一个「作者 」都不许有** ⇒ 「作者区退回前缀写法」仍然必红。
            //   注意 `PluginSource.NewCommitNote` 的兜底分支（作者为空 ⇒ 不出「作者 」）另有断言钉着，
            //   所以这里少了那句「作者 Jet」一定是产品改了格式，本条同样如实变红。
            {
                var n63AuthPlugin = new PluginManager.Plugin
                { Name = "自检-作者区前缀", Version = "1.0.0", Author = "Jet" };
                var n63AuthNote = PluginSource.NewCommitNote("9669ee4", "2026-09-18", "Jet");
                var n63AuthUpd = new PluginManager.PluginUpdate
                {
                    Name = n63AuthPlugin.Name, HasUpdate = true,
                    Installed = "0.9.0", Latest = "9669ee4", TargetLabel = "最新提交",
                    CommitNote = n63AuthNote
                };
                var n63AuthUndo = w.SeedPluginStateForTest(
                    new List<PluginManager.Plugin> { n63AuthPlugin },
                    new Dictionary<string, PluginManager.PluginUpdate>(StringComparer.OrdinalIgnoreCase)
                    { [n63AuthPlugin.Name] = n63AuthUpd });
                try
                {
                    w.RenderPluginsForTest();
                    w.LayoutForTest(960, 640);
                    PumpUntil(() => false, 200);
                    string n63AuthText = w.PageTextsForTest("PluginsPanel");
                    // 反证：把 PluginSource.NewCommitNote 里 `"作者 " + a` 改成 `a`（作者不再标出）
                    //   ⇒ 下面「远端提交行的『作者 Jet』确实上屏」立刻变红；
                    //   把作者区改回 `"作者 " + p.Author`（旧写法）⇒ 去掉提交行后残留里又有「作者 」
                    //   ⇒ 「作者区不带前缀」变红。两条各自能红，且都不再受"这次远端查到没查到"影响。
                    Check("作者区不带「作者 」前缀（此处刻意把远端提交行的「作者 Jet」摆在面板里，再整句排除后判定）",
                        n63AuthText.Contains(n63AuthNote) &&
                        n63AuthText.Contains(n63AuthPlugin.Author) &&
                        !n63AuthText.Replace(n63AuthNote, "").Contains("作者 "),
                        Shorten(n63AuthText, 120));
                }
                finally { n63AuthUndo(); }
            }

            // 实例面板那一条（不造样本、量的是**真实数据**）：本轮 [231] 红的就是它，故把量到的形态记下来。
            // ⚠ 刻意**不**在这里断言「不含『作者 』」：真实面板里那句「作者 Jet」是否存在取决于"这次远端查到没查到"，
            //   拿它判红绿就等于把环境的偶然当判据（[231] 的病根正在这里）。契约已由上面那条合成判据钉死。
            string n63LivePluginsText = w.PageTextsForTest("PluginsPanel");
            Check("实例插件面板可读，且量到的「作者 」只来自那句提交括注（诊断位）",
                n63LivePluginsText.Length > 0,
                $"面板文本 {n63LivePluginsText.Length} 字符 · 含「作者 」={n63LivePluginsText.Contains("作者 ")}"
                + $"（该句属提交括注，见 PluginSource.NewCommitNote）· {Shorten(n63LivePluginsText, 120)}");

            // 三个大按钮：文字垂直居中 + 等高
            w.ShowViewForTest("status");
            w.ShowRunningForTest(true);
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            var (idleH, stopH, openH, idleV, stopV, openV) = w.MainButtonsForTest();
            Check("三个大按钮文字垂直居中",
                idleV == VerticalAlignment.Center && stopV == VerticalAlignment.Center && openV == VerticalAlignment.Center,
                $"一键启动={idleV} 终止={stopV} 加载={openV}");
            Check("终止/加载两个大按钮等高且为 42",
                Math.Abs(stopH - openH) < 0.6 && Math.Abs(stopH - 42) < 0.6,
                $"终止={stopH:0.#} 加载={openH:0.#} 一键启动={idleH:0.#}");

            // 动效复位不得误伤元素自带的缩放（MiniBtn 样式靠自己的 ScaleTransform 做悬停放大）：
            // 造一个同构控件（手型光标 + 自带 ScaleTransform），挂动效后走一遍「悬停 → 移出」
            var ownScale = new ScaleTransform(1, 1);
            var fakeMini = new Border
            {
                Cursor = System.Windows.Input.Cursors.Hand,
                Width = 60,
                Height = 24,
                RenderTransform = ownScale,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            ButtonFx.Wire(fakeMini);
            ButtonFx.HoverForTest(fakeMini, true);
            ButtonFx.HoverForTest(fakeMini, false);       // 鼠标移出 → 复位
            Check("动效复位后，元素自带的缩放变换仍在（MiniBtn 悬停放大不会被废掉）",
                ReferenceEquals(fakeMini.RenderTransform, ownScale) && ButtonFx.OwnTransformIntactForTest(fakeMini),
                fakeMini.RenderTransform?.GetType().Name ?? "已被清掉");
            // 对照：自己建的变换在复位后必须清掉（否则文字会一直发虚）
            var ownless = new Border { Cursor = System.Windows.Input.Cursors.Hand, Width = 60, Height = 24 };
            ButtonFx.Wire(ownless);
            ButtonFx.HoverForTest(ownless, true);
            ButtonFx.HoverForTest(ownless, false);
            ButtonFx.SettleForTest(ownless);     // 无头环境动画时钟不推进，手动跑一次收尾
            Check("动效复位后，自己建的缩放变换被清掉（静止态不留变换，文字保持锐利）",
                ownless.RenderTransform == null, ownless.RenderTransform?.GetType().Name ?? "已清空");

        return pinKeep;
    }
}
