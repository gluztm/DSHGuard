using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Diagnostics;

namespace DSHGuard;

public partial class MainWindow : Window
{
    // ══════════════ 守护壳自身的版本检测（设置 → 版本 → 「守护壳版本」卡） ══════════════
    /// <summary>「检查更新」按钮入口（与本文件其余按钮处理器同形：<c>async void</c> + 内部全包 try）。</summary>
    private async void GuardCheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckGuardUpdateAsync();

    // ══════════════ 守护壳「选择版本」回滚下拉（2026-10-25，2.2.5） ══════════════
    /// <summary>下拉的状态旗（防 DropDownOpened 连发两次导致重复拉取）。</summary>
    private sealed class GuardVersionComboState { public bool Loaded; }

    private void GuardVersionCombo_DropDownOpened(object? sender, EventArgs e)
    {
        if (sender is not ComboBox combo) return;
        if (combo.Tag is not GuardVersionComboState state || state.Loaded) return;
        state.Loaded = true;
        _ = LoadGuardVersionsForComboAsync(combo);
    }

    /// <summary>
    /// 版本下拉的**唯一填充出口**（守护壳/桌面版两个 loader 共用，2.2.5 `_09`）：
    /// 先重加"选择版本…"占位项（Tag=null ⇒ SelectionChanged 对它 no-op），再加真实行，
    /// 最后把选中停在占位上（索引 0）。
    /// <para>
    /// ⚠ 为什么占位要在这里**重加**：两个 loader 都会先 <c>Items.Clear()</c> —— 那一步会把
    /// 建卡时加入的初始占位一起清掉；不重加，紧随的 <c>SelectedIndex = 0</c> 就会静默选中
    /// 第一个**真**版本，而 WPF 对已选中项再点一次不触发 SelectionChanged ⇒ 最常见的
    /// "从候选版回退到上一版"点不动（`_08`/`_09` 连续两轮审计都抓的这条）。
    /// </para>
    /// <para>
    /// 占位项**可选中**（不设 IsEnabled=false）：禁用项的编程选中行为不可靠，而加载后必须
    /// 把选中停在它身上。调用方在<b>本方法之后</b>才挂 SelectionChanged ⇒ 加载期间不会触发确认。
    /// </para>
    /// </summary>
    internal static void ApplyVersionComboRows(ComboBox combo,
        IReadOnlyList<(string Text, object? Tag, string? Tip)> rows)
    {
        var grey = Color.FromRgb(0x8E, 0x8E, 0x93);
        var white = Color.FromRgb(0xF5, 0xF5, 0xF7);
        combo.Items.Clear();
        combo.Items.Add(new ComboBoxItem { Content = "选择版本…", Tag = null, Foreground = new SolidColorBrush(grey) });
        foreach (var r in rows)
            combo.Items.Add(new ComboBoxItem
            {
                Content = r.Text, Tag = r.Tag, ToolTip = r.Tip,
                Foreground = new SolidColorBrush(white)
            });
        combo.SelectedIndex = 0;   // 恒为占位项
    }

    /// <summary>
    /// 守护壳下拉的真实行（纯函数，便于自检）：过滤无附件条目，标记口径与插件页一致 ——
    /// 当前版本 (当前)、首个非预发布 (最新)、预发布 [预发布]。
    /// </summary>
    internal static List<(string Text, object? Tag, string? Tip)> BuildGuardVersionRows(
        IReadOnlyList<PluginSource.GuardReleaseEntry> releases, string currentVersion)
    {
        var rows = new List<(string, object?, string?)>();
        bool latestMarked = false;
        foreach (var rel in releases)
        {
            if (rel.Asset == null) continue;   // 没有安装包的条目选了也没法装，不列
            string tag = GuardVersion.NormalizeTag(rel.Tag);
            bool isCurrent = tag.Equals(currentVersion, StringComparison.OrdinalIgnoreCase);
            bool isLatest = !latestMarked && !rel.Prerelease;
            if (isLatest) latestMarked = true;
            string text = tag + (isCurrent ? " (当前)" : "") + (isLatest && !isCurrent ? " (最新)" : "") + (rel.Prerelease ? " [预发布]" : "");
            rows.Add((text, rel,
                isCurrent ? $"本程序当前就是 {tag}"
                          : $"把守护壳安装/回退为 {tag}（安装包来自本程序的官方发行版页面）"));
        }
        return rows;
    }

    /// <summary>
    /// 填守护壳卡的「选择版本」下拉：GitHub 发行版列表（<see cref="PluginSource.FetchGuardReleasesAsync"/>），
    /// 行构建与填充出口都走纯函数/共享方法（见 <see cref="BuildGuardVersionRows"/> / <see cref="ApplyVersionComboRows"/>）。
    /// </summary>
    private async Task LoadGuardVersionsForComboAsync(ComboBox combo)
    {
        try
        {
            var releases = await PluginSource.FetchGuardReleasesAsync(12);
            await Dispatcher.InvokeAsync(() =>
            {
                var rows = BuildGuardVersionRows(releases, GuardVersion.Version);
                // (_09 P3-1) 过滤后一条不剩（发行版都在、但全没挂安装包）也要如实说明，
                // 不许落成"选中了看不见的东西"或误入"加载失败"分支。
                combo.ToolTip = rows.Count == 0
                    ? "发行版列表里没有带安装包附件的条目（或暂时取不到：离线？）。"
                    : null;
                ApplyVersionComboRows(combo, rows);   // 占位重建 + 选中占位（加载期不触发确认）
                combo.SelectionChanged += GuardVersionCombo_SelectionChanged;
            });
        }
        catch (Exception ex)
        {
            Logger.LogError("LoadGuardVersionsForComboAsync", ex);
            await Dispatcher.InvokeAsync(() =>
            {
                combo.Items.Clear();
                combo.Items.Add(new ComboBoxItem
                {
                    Content = "加载失败",
                    IsEnabled = false,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30))
                });
                combo.SelectedIndex = 0;
            });
        }
    }

    private async void GuardVersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo) return;
        if (combo.SelectedItem is not ComboBoxItem item) return;
        if (item.Tag is not PluginSource.GuardReleaseEntry rel) return;      // 占位项 Tag=null：no-op，事件保持挂着
        if (rel.Asset == null) return;

        string current = GuardVersion.Version;
        if (GuardVersion.NormalizeTag(rel.Tag).Equals(current, StringComparison.OrdinalIgnoreCase))
        {
            // 选的就是当前版本：不做事，把下拉拨回占位项 —— 它是"动作入口"不是"状态显示"，
            // 停在真版本上会让人以为已经切过去了，且同一项再点一次不会再触发本事件。
            combo.SelectedIndex = 0;
            return;
        }

        // 真的要切版本了才摘事件：安装期间下拉不该再响；装完/取消由填充逻辑复位。
        combo.SelectionChanged -= GuardVersionCombo_SelectionChanged;
        try
        {
            string tag = GuardVersion.NormalizeTag(rel.Tag);
            bool downgrade = VersionInfo.Compare(tag, current) < 0;
            var r = GuardDialog.Show(
                $"把守护壳（DSHGuard）安装为 {tag} 吗？\n本机当前：{current}\n\n" +
                (downgrade ? "· 这是**回退到旧版本**，可用于规避新版问题\n" : "") +
                "· 先下载安装包并通过核对（大小/文件头/校验值），确认后**本程序会先退出**，\n  再由交接进程启动安装器（安装器无法覆盖正在运行的程序，顺序不能反）\n" +
                "· 安装只覆盖本程序自身，正在运行的 DSH 引擎不会受影响",
                "切换守护壳版本", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) { RenderVersionView(); return; }
            await GuardInstallSpecificVersionAsync(tag, rel.Asset);
        }
        finally
        {
            RenderVersionView();
        }
    }

    /// <summary>
    /// 下载指定版本的守护壳安装包并完成**退出交接**（回滚/指定版本共用入口）。
    ///
    /// ⚠ 本方法是既有「立即更新」链路（<see cref="GuardUpdateNowAsync"/>）的**复用者**，不是平行实现：
    ///   · 下载与校验走同一个 <see cref="PluginSource.DownloadGuardSetupAsync"/>（大小 / PE 文件头 /
    ///     SHA-256 / 半成品清理 / 换源重试全套），不用裸 HttpClient —— (_08 P2)；
    ///   · 交接走同一个 <see cref="LaunchGuardSetupAfterExit"/>：**本程序先退出，再由独立的
    ///     powershell 小进程拉起安装器**。安装器要覆盖正在运行的 DSHGuard.exe，而运行中的 exe
    ///     无法被覆盖，且安装器脚本 <c>CloseApplications=no</c> 不会替我们关 —— 顺序反了就会
    ///     卡"文件被占用"（_08 P1，实测审计判定 BLOCK 的那条）；
    ///   · 交接前同样过 <see cref="GuardSetupTargetBlocked"/> 硬闸、<see cref="PluginSource.BackupCurrentGuardExe"/>
    ///     断电冗余与 <see cref="PluginSource.WriteGuardUpdatePending"/> 记账（下次启动如实报告装没装成）。
    /// 与「立即更新」的差异只有三处：不查更新（版本由下拉给定）、文案说"安装/回退"而非"更新"、
    /// 不做"没有新版本"分支（旧版本照样装）。
    /// </summary>
    private async Task GuardInstallSpecificVersionAsync(string tag, PluginSource.GuardReleaseAsset asset)
    {
        if (_guardUpdateBusy) return;      // 与「立即更新 / 检查更新」共用同一道重入闸
        _guardUpdateBusy = true;

        GuardUpdateProgressWindow? ui = null;
        bool owned = false;
        bool handedOff = false;
        _guardUpdateCts = new System.Threading.CancellationTokenSource();
        var flowCts = _guardUpdateCts;     // 取本地引用：await 之后字段可能已被收尾清空

        try
        {
            ui = OpenGuardUpdateProgress();
            owned = ui != null;
            EnsureGuardUpdateExitGuard();
            ui?.SetStage(PluginSource.GuardUpdateProgress.Check, $"正在下载守护壳 {tag}…");

            DateTime startedAt = DateTime.Now;
            var progress = new Progress<double>(pct =>
            {
                try
                {
                    double sec = (DateTime.Now - startedAt).TotalSeconds;
                    string text = sec >= PluginSource.GuardSetupSlowHintSeconds
                        ? $"正在下载守护壳 {tag}（{pct:0}%，网络环境不佳）"
                        : $"正在下载守护壳 {tag}（{pct:0}%）";
                    ui?.SetStage(pct, text);
                }
                catch { }
            });

            var dl = await PluginSource.DownloadGuardSetupAsync(asset, progress, flowCts.Token);
            if (!dl.Ok)
            {
                if (dl.Cancelled)
                {
                    Logger.NoteDiagnosis($"守护壳 {tag}：用户取消了下载，半截文件已清理，本程序保持运行");
                    FinishGuardUpdate(ui, owned, "已取消下载。");
                    AddEvent($"已取消下载守护壳 {tag}，随时可以重试", EventKind.Warn);
                    return;
                }
                Logger.NoteDiagnosis($"守护壳 {tag} 下载未完成：{dl.Message}（{dl.Raw}）");
                FinishGuardUpdate(ui, owned, dl.Message + "。");
                GuardDialog.Show($"下载守护壳 {tag} 更新包失败：{dl.Message}。\n\n可到「发布页面」手动下载该版本。",
                    "切换守护壳版本", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            handedOff = await ConfirmAndHandoffGuardUpdateAsync(
                tag, asset, dl, ui, owned, isUpgradeFlow: false,
                setUi: (newUi, newOwned) => { ui = newUi; owned = newOwned; });
            if (handedOff) _guardUpdateHandedOff = true;
        }
        catch (OperationCanceledException)
        {
            Logger.NoteDiagnosis($"守护壳 {tag}：用户取消了流程，已安静收场，本程序保持运行");
            FinishGuardUpdate(ui, owned, "已取消下载。");
            AddEvent($"已取消下载守护壳 {tag}，随时可以重试", EventKind.Warn);
        }
        catch (Exception ex)
        {
            Logger.LogError("GuardInstallSpecificVersionAsync", ex);
            FinishGuardUpdate(ui, owned, "操作中断。");
            GuardDialog.Show("过程中出现异常，已中止。本程序不会退出，你可以在「日志」页查看详细原因。",
                "切换守护壳版本未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (!handedOff) FinishGuardUpdate(ui, owned, "操作已结束。");
            _guardUpdateCts?.Dispose();
            _guardUpdateCts = null;
            _guardUpdateBusy = false;
        }
    }

    /// <summary>
    /// 点「检查更新」：去本程序自己的发行版页面核对一次。
    /// **启动时的自动检查（<see cref="GuardAutoCheckAsync"/>）走的是同一条查询与同一份判据**，
    /// 两者给人的结果一模一样（差异只在"有没有人点按钮"）。
    ///
    /// 交互（逐步）：
    ///   ① 置忙、立即重绘 ⇒ 卡上「最新版本」「状态」两行当场显示「正在检查…」；
    ///   ② 查询（<see cref="PluginSource.FetchGuardLatestReleaseAsync"/>，超时 12 秒，
    ///      网络类失败只落 [WARN] 诊断，不弹任何错误框）；
    ///   ③ 重绘 ⇒ 三态之一：
    ///        · 有新版本 ⇒ 「最新版本」写出远端版本号、「状态」写「有新版本可用」，并多出一颗「立即更新」；
    ///        · 已是最新 ⇒ 「状态」写「已是最新」，不出下载按钮；
    ///        · 没问成 ⇒ 「最新版本」与「状态」都写「暂时无法确定」，悬停给去处（原文在日志里），
    ///          绝不写成"已是最新"，也绝不弹错误框；
    ///   ④ 真有新版本时额外弹窗问一句要不要现在升级（<see cref="NotifyGuardUpdateAsync"/>；
    ///      「点按钮查出来的」与「启动自动查出来的」共用这一个动作 —— 见那边的注释）。
    ///
    /// 为什么整段包在 try 里：本方法是 <c>async void</c> 链上的入口（由按钮点击触发），
    /// 未捕获的异常会直接掀掉进程；而查询本身已经"绝不抛"，这里兜的是重绘与状态写入。
    /// </summary>
    private async Task CheckGuardUpdateAsync()
    {
        if (_guardUpdateBusy) return;      // 挡住重入：连点不并发发多次请求
        _guardUpdateBusy = true;
        try
        {
            RenderVersionView();           // 先让「正在检查…」当场可见
            var (verdict, version, _, asset) = await PluginSource.FetchGuardLatestReleaseDetailedAsync();

            _guardUpdateVerdict = verdict;
            _guardRemoteVersion = version;
            _guardRemoteHotPatch = asset?.IsHotPatch == true;
            _guardUpdateChecked = true;
        }
        catch (Exception ex)
        {
            // 走到这里说明重绘/写状态自己抛了：如实记 [ERROR]，并把结论退回"暂时无法确定"
            //（宁可说"这次没确定"，也不许因为一次内部异常就显示"已是最新"）。
            Logger.LogError("CheckGuardUpdateAsync", ex);
            _guardUpdateVerdict = GuardUpdateVerdict.Unknown;
            _guardRemoteVersion = "";
            _guardRemoteHotPatch = false;
            _guardUpdateChecked = true;
        }
        finally
        {
            _guardUpdateBusy = false;
            RenderVersionView();           // 收尾一定重绘（异常路径同样如此），按钮不会一直停在"正在检查"
        }
    }

    /// <summary>
    /// 守护壳版本的**自动检查**：启动时在后台查一次（与 DSH 那条"启动时后台查一次"同一策略），
    /// 查到有新版就弹窗问一句要不要现在升级。
    ///
    /// 与「检查更新」按钮的关系（**同一发查询、同一份判据，不另写一套**）：
    ///   · 按钮：点一下 ⇒ 置忙 ⇒ 立即重绘（当场显示"正在检查…"）⇒ 查 ⇒ 重绘 ⇒ 有新版就弹窗；
    ///   · 自动：启动后台 ⇒ 先重绘一次（"尚未检查" ⇒ "正在检查…"）⇒ 查 ⇒ 重绘 ⇒ 有新版就弹窗。
    ///   两条路只在"有没有人点在按钮上"这一点不同，查询与结论口径完全共用 <see cref="CheckGuardUpdateAsync"/>。
    ///
    /// **整段包 try 的理由**：本方法由 <c>MainWindow_Loaded</c> 以 <c>_ = …</c> 启动（没人在 await 它），
    ///   未捕获的异常会落在没人管的 Task 上；而"启动时后台查一次版本"绝不该影响开壳本身。
    ///   查不成只留一条 [WARN]，界面写「暂时无法确定」——**绝不谎报"已是最新"**（见 GuardUpdateVerdict）。
    ///
    /// 弹窗只在**真有新版**时出现，且整个会话至多一次（<see cref="_guardUpdateNotified"/>）：
    ///   断网 / 查不成 / 已是最新这三种情况一律安安静静，不打扰用户。
    /// </summary>
    private async Task GuardAutoCheckAsync()
    {
        try
        {
            if (_guardAutoCheckStarted) return;      // 每会话只自动查一次（页签来回切、窗口重绘都不再发请求）
            _guardAutoCheckStarted = true;

            await CheckGuardUpdateAsync();           // 期间 RenderVersionView 会把「正在检查…」摆上屏
            await NotifyGuardUpdateAsync();
        }
        catch (Exception ex)
        {
            // CheckGuardUpdateAsync 自己"绝不抛"；这里兜的是它之外的部分（重绘 / 弹窗）——
            // 照样只记日志、不改结论，启动流程不受影响。
            Logger.LogError("GuardAutoCheckAsync", ex);
        }
    }

    /// <summary>
    /// 查到新版本之后**唯一**的对外告知点（按钮那条路与自动那条路都走这里）：
    ///   ① 事件栏留一条（整个会话至多一次，不刷屏）；
    ///   ② 弹窗问一句"要不要现在升级"，用户点了「立即更新」就直接接上
    ///      <see cref="GuardUpdateNowAsync"/> —— 与版本卡上那颗按钮**同一条下载安装路**，不另起一套。
    ///
    /// 弹窗的去处有三条，缺一不可：升级（主操作）、稍后（安安静静地不做，用户没点过的地方不留痕迹）、
    /// 打开发布页面（自动下载不顺利时的保底，与版本卡那条降级路径同一个入口）。
    /// 用户在弹窗里选「稍后」**不落任何持久状态**：下次启动照旧自动查、照旧问一次。
    /// </summary>
    private async Task NotifyGuardUpdateAsync()
    {
        try
        {
            if (_guardUpdateVerdict != GuardUpdateVerdict.NewerAvailable) return;   // 没新版：静默
            string version = _guardRemoteVersion;
            if (version.Length == 0) return;                                       // 版本号都没读到：不弹（不编结论）

            if (!_guardUpdateNotified)
            {
                _guardUpdateNotified = true;
                AddEvent($"发现守护壳新版本 {version}，去「设置 → 版本」可以下载", EventKind.Update);
            }

            var r = GuardDialog.ShowCustom(
                GuardUpdatePromptText(version),
                "发现守护壳新版本", MessageBoxImage.Question,
                new GuardDialog.DialogButton("立即更新", MessageBoxResult.Yes,
                    Color.FromRgb(0x34, 0xC7, 0x59), IsDefault: true),
                new GuardDialog.DialogButton("稍后", MessageBoxResult.No,
                    Color.FromRgb(0x8E, 0x8E, 0x93), IsCancel: true),
                new GuardDialog.DialogButton("打开发布页面", MessageBoxResult.OK,
                    Color.FromRgb(0x00, 0x7A, 0xFF)));

            if (r == MessageBoxResult.Yes)
            {
                Logger.NoteDiagnosis($"守护壳版本：用户在升级询问框里选了「立即更新」（{version}）");
                AddEvent($"开始更新守护壳到 {version}", EventKind.Update);
                await GuardUpdateNowAsync();     // 同一条下载 → 校验 → 退出 → 交给安装器的路
            }
            else if (r == MessageBoxResult.OK)
            {
                Logger.NoteDiagnosis($"守护壳版本：用户在升级询问框里选了「打开发布页面」（{version}）");
                FallBackToDownloadPage(version, "");       // why 为空 ⇒ 不弹提示框，只开页面
            }
            else
            {
                Logger.NoteDiagnosis($"守护壳版本：用户在升级询问框里选了「稍后」，本次不升级（{version}）");
                AddEvent($"守护壳新版本 {version} 已跳过，可在「设置 → 版本」里升级", EventKind.Warn);
            }
        }
        catch (Exception ex) { Logger.LogError("NotifyGuardUpdateAsync", ex); }
    }

    /// <summary>
    /// 启动时后台跑一次守护壳自身版本检查（由 <c>MainWindow_Loaded</c> 以 <c>_ = …</c> 调用）。
    /// 单独一个薄壳方法的理由与 <c>_ = RefreshVersionAsync()</c> 那行一致：启动流程里只留一行、
    /// 看得出"这里起了一次后台检查"，不必在启动代码里展开异常处理。
    /// </summary>
    private void StartGuardAutoCheckSoon()
    {
        // 自检 / 截图属于离线夹具：窗口可能为了弹层测试而 Show()，但联网自动检查绝不能在后台起跑。
        // 否则请求会在几十秒后才回写 _guardUpdateVerdict，覆盖 SelfTest 注入的确定性状态，令版本卡断言随网络快慢波动。
        if (App.IsTestFixtureRun(Environment.GetCommandLineArgs())) return;
        _ = GuardAutoCheckAsync();
    }

    private bool _starPromptBusy;

    /// <summary>
    /// 活跃次数到达随机门槛（见 <see cref="LaunchCounter"/>）时询问一次是否去 GitHub 点 Star。
    /// 启动时和闲置后重新唤起窗口时各调用一次，整段包在 try 里，提醒失败不影响主流程。
    /// 延时 6 秒是为了和启动时的回退建议（2.5 秒）错开：对话框同一时刻只允许一个。
    /// 点“以后再说”和点“去点 Star”一样会重新滚一个门槛；框没弹出来（已有别的对话框）则不动，下次再提醒。
    /// </summary>
    private async Task PromptStarSoonAsync()
    {
        if (_starPromptBusy) return;
        try
        {
            _starPromptBusy = true;
            await Task.Delay(6000);
            if (!LaunchCounter.IsPromptDue()) return;

            var r = GuardDialog.ShowCustom(
                "如果守护壳帮到了你，欢迎在 GitHub 上点一颗 Star，这是作者持续更新的动力。",
                "支持作者", MessageBoxImage.Question,
                new GuardDialog.DialogButton("去点 Star", MessageBoxResult.Yes,
                    Color.FromRgb(0x34, 0xC7, 0x59), IsDefault: true),
                new GuardDialog.DialogButton("以后再说", MessageBoxResult.No,
                    Color.FromRgb(0x8E, 0x8E, 0x93), IsCancel: true));

            if (GuardDialog.LastShowSuppressedByGate) return;   // 框没弹出来：不当作用户做过选择
            LaunchCounter.MarkPrompted();
            // 走 OpenExternalLink，与版本卡的“发布页面”共用同一份链接白名单。
            if (r == MessageBoxResult.Yes) OpenExternalLink(PluginSource.GuardRepoPageUrl(), "Star 提示");
        }
        catch (Exception ex) { Logger.LogError("PromptStarSoonAsync", ex); }
        finally { _starPromptBusy = false; }
    }

    private DateTime? _lastDeactivatedUtc;

    /// <summary>窗口失活（切走、最小化、隐藏到托盘）时记下时间，用来判断之后的唤起算不算“闲置很久再回来”。</summary>
    private void Window_DeactivatedForCounter(object? sender, EventArgs e) => _lastDeactivatedUtc = DateTime.UtcNow;

    /// <summary>闲置超过 <see cref="IdleReactivateMinutes"/> 分钟后再次激活窗口，记一次活跃，并检查是否到了提醒门槛。</summary>
    private void Window_ActivatedForCounter(object? sender, EventArgs e)
    {
        try
        {
            if (_lastDeactivatedUtc is not DateTime t) return;
            _lastDeactivatedUtc = null;
            if (DateTime.UtcNow - t < TimeSpan.FromMinutes(IdleReactivateMinutes)) return;
            LaunchCounter.NoteReactivation();
            if (LaunchCounter.IsPromptDue()) _ = PromptStarSoonAsync();
        }
        catch (Exception ex) { Logger.LogError("Window_ActivatedForCounter", ex); }
    }

    private const int IdleReactivateMinutes = 30;

    /// <summary>
    /// 升级询问框的正文（**纯函数**：只拼文案，不弹窗、不查网 ⇒ 自检可以直接断言）。
    ///
    /// 为什么把文案单独拎出来：弹窗那一步要 <c>ShowDialog()</c>（阻塞、要人点），自检里跑不了；
    /// 而"这段话说清楚了没有"恰恰是最该被钉住的部分。所以留给自检的是这条纯函数，
    /// 弹窗本身只在 <c>--dialog-shot</c> 里出图目视核对。
    ///
    /// 三句话分别对应三个真实疑问，缺一句用户就得猜：
    ///   ① 点「立即更新」之后会怎么走（自动下载核对，不必自己找地址）；
    ///   ② 会不会影响正在跑的引擎（本程序会退出，引擎不受影响）；
    ///   ③ 不想现在升怎么办（打开发布页面看看 / 稍后，之后随时能在设置里升）。
    /// </summary>
    internal static string GuardUpdatePromptText(string remoteVersion)
    {
        string v = string.IsNullOrWhiteSpace(remoteVersion) ? "新版本" : remoteVersion.Trim();
        return $"发现守护壳新版本 {v}（当前 {GuardVersion.Version}）。\n\n"
             + "· 「立即更新」会在本程序内自动下载安装包并核对，完成后再退出安装，不必自己找下载地址\n"
             + "· 安装过程中本程序会退出，正在运行的 DSH 引擎不受影响、也不会被中断\n"
             + "· 想先看看这一版改了什么，可以打开发布页面；点「稍后」就先不动，随时能在「设置 → 版本」里再升";
    }

    /// <summary>
    /// 自检用：把「守护壳自身版本」的检测结论**直接摆好**并重绘版本页，只为了看界面怎么反应
    /// （真实结论来自联网查询，自检不能依赖网络）。**不碰 <c>_guardUpdateBusy</c>**：
    /// 那是"正在查"的闸门，自检要能按"查完了、有新版本"这一态去断言按钮。
    /// </summary>
    internal void GuardUpdateStateForTest(GuardUpdateVerdict verdict, string remoteVersion)
    {
        _guardUpdateVerdict = verdict;
        _guardRemoteVersion = remoteVersion ?? "";
        _guardRemoteHotPatch = false;
        _guardUpdateChecked = true;
        RenderVersionView();
    }

    /// <summary>自检用：本会话是否已经跑过「启动时自动查一次」（只读）。</summary>
    internal bool GuardAutoCheckStartedForTest => _guardAutoCheckStarted;

    /// <summary>
    /// 自检用：照生产口径造一颗小按钮（<see cref="MiniButton"/> 是私有的，自检在另一个类里够不着）。
    /// 用它验"ButtonFx 认不认得出这类按钮、挂载路径跑不跑得通"，不动界面上真在用的那些按钮
    /// （它们已有逻辑父级，再加进别的容器会抛"已有逻辑父级"）。
    /// </summary>
    internal static Button MiniButtonForTest(string text, string bg) => MiniButton(text, bg);

    /// <summary>
    /// 自检用：版本页里的卡片（顺序＝页上从上到下：① 运行中的 DSH ② 版本记忆 ③ 守护壳版本）。
    ///
    /// 为什么要把卡片本身交出去，而不是只回一段文字：**"守护壳版本"这张卡是页上最后一张**，
    /// 自检要断言的是"这张卡上写了什么、摆了哪几颗按钮"，若拿整页的文字/按钮去断言，
    /// 就会把上面两张卡（以及右栏）的按钮混进来 —— 本轮自检第一版正是栽在这里：
    /// 探针把「检查更新」数出两颗、把 DSH 卡上的版本号当成了守护壳的远端版本号。
    /// </summary>
    internal IReadOnlyList<Border> VersionCardsForTest =>
        VersionPanel == null
            ? new List<Border>()
            : System.Linq.Enumerable.ToList(System.Linq.Enumerable.OfType<Border>(VersionPanel.Children));

    /// <summary>
    /// 点「立即更新」：**在本程序里**把新版本下好、校验、退出并交给安装程序。
    ///
    /// ══ 顺序（关键，反了就会失败）══
    ///   ① 查一次最新发行版，顺手拿到安装包直链（<see cref="PluginSource.FetchGuardLatestReleaseDetailedAsync"/>）；
    ///   ② 下载到临时目录的专属子目录（带真进度、可取消）；
    ///   ③ 校验（名字 + 大小，见 <see cref="PluginSource.DownloadGuardSetupAsync"/>）；
    ///   ④ **问过用户**之后才退出本程序；
    ///   ⑤ 本程序退出之后，才由外部进程把安装程序拉起来。
    ///
    /// 为什么 ④ 必须在 ⑤ 之前：安装程序要覆盖 <c>DSHGuard.exe</c>，而**正在运行的 exe 无法被覆盖**。
    ///   先拉起安装器就会卡在"文件被占用"，或者更糟 —— 装到一半失败，留下半套程序。
    ///   本项目刚在别处踩过"文件被占用"这个坑，这里不再重演。
    ///
    /// 为什么不在这里 <c>Process.Start</c> 安装器就完事：那需要本进程先退出，而本进程一退出，
    ///   它启动的子进程会**一起被带走**。所以交给一个独立的 powershell 小进程：它先睡够时间
    ///   等本程序真正退出，再去拉起安装程序并等它结束，最后把那只安装包删掉（见 ⑤ 里的脚本）。
    ///
    /// 降级路径（一条都不能丢）：拿不到直链 / 白名单不放行 / 下载失败 / 校验不过 / 用户取消
    ///   ⇒ 一律退回「打开下载页」那条老路，用户照旧装得上，只是多两步。
    /// </summary>
    private async void GuardUpdateNow_Click(object sender, RoutedEventArgs e) => await GuardUpdateNowAsync();

    private async Task GuardUpdateNowAsync()
    {
        if (_guardUpdateBusy) return;      // 与「检查更新」共用同一道重入闸：两个入口不许并发
        _guardUpdateBusy = true;

        GuardUpdateProgressWindow? ui = null;
        bool owned = false;
        bool handedOff = false;

        // 取消令牌在**流程一开始**就建好，而不是等「② 下载」那一步 —— 这是刻意的：
        //   · OpenGuardUpdateProgress() 在下面、令牌**建好之后**才被调用，所以它挂上的 CancelRequested
        //     从一开始就握着一个活令牌：「查版本 / 下载 / 校验 / 收尾」任何一步点「取消下载」都点得动；
        //   · 否则「查版本」那一段里字段还是 null（或上一轮遗留的旧令牌），按钮点了没反应。
        // 释放**不在这里**：仍由下方 finally 里既有的 `_guardUpdateCts?.Dispose(); _guardUpdateCts = null;` 收口。
        _guardUpdateCts = new System.Threading.CancellationTokenSource();
        // 本地引用取名 flowCts 而**不是** cts：下载循环体内部另有一个作用域更深的既有 cts，
        // 两者同名会触发 CS0136（局部名遮蔽外层局部名，嵌套局部函数同样适用）。
        // 故只给外层换一个不冲突的名字，内层那行**一字不改**，仍然"取本地引用"。
        var flowCts = _guardUpdateCts;     // 取本地引用：await 之后字段可能已被收尾清空

        try
        {
            ui = OpenGuardUpdateProgress();
            owned = ui != null;
            EnsureGuardUpdateExitGuard();      // 退出兜底只挂一次（进程被关时收拾半截状态）

            // ⓪ 先把进度推到"正在检查"
            ui?.SetStage(PluginSource.GuardUpdateProgress.Check, "正在检查新版本…");

            // ① 查一次（与「检查更新」同一发查询、同一份判据，不另发一次请求）
            var (verdict, version, _, asset) = await PluginSource.FetchGuardLatestReleaseDetailedAsync();
            _guardUpdateVerdict = verdict;
            _guardRemoteVersion = version;
            _guardRemoteHotPatch = asset?.IsHotPatch == true;
            _guardUpdateChecked = true;

            if (verdict != GuardUpdateVerdict.NewerAvailable)
            {
                FinishGuardUpdate(ui, owned, "没有可更新的新版本。");
                RenderVersionView();
                return;
            }

            // ②′ 没有直链（发行版没发 / 附件名对不上 / 地址没过白名单）⇒ 退回下载页那条老路。
            //    这是**正常降级**，不是错误：如实说明 + 打开老路，绝不弹错误框。
            if (asset == null)
            {
                Logger.NoteDiagnosis("应用内更新：本次没有取到可自动安装的安装包直链（或地址未通过白名单），"
                                   + "已退回打开下载页");
                FinishGuardUpdate(ui, owned, "已改为打开下载页。");
                FallBackToDownloadPage(version, "这次没能直接取得安装包");
                return;
            }

            // ② 下载（真进度：按已收字节数换算）
            // 取消令牌已在方法开头建好（见那里的注释），此处**复用、不再新建**：重建会把"查版本"
            // 期间用户点下的取消丢掉，且旧令牌无人释放。
            var cts = _guardUpdateCts;         // 取本地引用：await 之后字段可能已被收尾清空
            // ②′ 从「下载」到「就绪」这一整段收进一个**局部异步函数**：这样它能与下面的整程兜底赛跑，
            //     而函数体内的 return 语义与重构前**完全一致**（return 只结束这一路，收尾照旧交给外层 finally）。
            async Task RunGuardUpdateFlowAsync()
            {
            // ②″ 记下开始下载的时刻，供进度回调判断"这次是不是慢得不像话"。
            //      为什么用**局部变量**而不用字段：这个回调只在 DownloadGuardSetupAsync 存活期间被调用，
            //      而它正是在本方法里创建、也在本方法里 await 完的，所以 lambda 捕获局部变量在时序上绝对安全；
            //      用局部变量还免去了"给窗口加一个只有本次下载才有意义的状态字段"的污染，也不存在两次下载互相覆盖的问题
            //      （对照本文件 BeginOpProgress 的 _opProgressStart：那是字段，因为它的定时器活得比方法长，本处不一样）。
            DateTime guardDownloadStartedAt = DateTime.Now;

            var progress = new Progress<double>(pct =>
            {
                try
                {
                    // ②‴ 下载拖太久 ⇒ 在百分比后面补一句网络环境提示。
                    //      阈值取自 PluginSource.GuardSetupSlowHintSeconds（更新链路的阈值统一收在那份常量里，
                    //      这里只引用、不另抄一个 60，避免以后两处数字各改各的而漂移）。
                    double sec = (DateTime.Now - guardDownloadStartedAt).TotalSeconds;
                    string text = sec >= PluginSource.GuardSetupSlowHintSeconds
                        ? $"正在下载更新（{pct:0}%，网络环境不佳，建议手动下载）"
                        : $"正在下载更新（{pct:0}%）";
                    ui?.SetStage(pct, text);
                }
                catch { }
            });

            var dl = await PluginSource.DownloadGuardSetupAsync(asset, progress, cts.Token);

            // ③ 校验没过 / 中断 ⇒ 半截文件已由下载器删掉，这里退回下载页。
            //    用户自己点的「取消下载」另作一路：**安静收场**，不弹框、也不硬塞一个网页
            //    （用户刚说了不要，再弹一个浏览器的行为只会让人以为程序不听话）。
            if (!dl.Ok)
            {
                if (dl.Cancelled)
                {
                    Logger.NoteDiagnosis("应用内更新：用户取消了下载，半截文件已清理，本程序保持运行");
                    FinishGuardUpdate(ui, owned, "已取消下载。");
                    AddEvent("已取消下载，随时可以再点「立即更新」", EventKind.Warn);
                    RenderVersionView();
                    return;
                }
                Logger.NoteDiagnosis($"应用内更新未完成：{dl.Message}（{dl.Raw}）⇒ 退回打开下载页");
                FinishGuardUpdate(ui, owned, dl.Message + "。");
                FallBackToDownloadPage(version, dl.Message + "，已改为打开下载页");
                return;
            }

            handedOff = await ConfirmAndHandoffGuardUpdateAsync(
                version, asset, dl, ui, owned, isUpgradeFlow: true,
                setUi: (newUi, newOwned) => { ui = newUi; owned = newOwned; });
            if (handedOff) _guardUpdateHandedOff = true;
            }   // ← RunGuardUpdateFlowAsync 到此结束（本地函数体故意不缩进：整段流程一字未改，便于对照）

            // 整程兜底：把上面整段流程与一个 25 分钟的上限赛跑。
            // 为什么用 Task.WhenAny + Task.Delay(上限)，而不是 WaitAsync(上限, cts.Token)：
            //   WaitAsync 的取消令牌与「用户点取消下载」共用同一个源 —— 用户一取消就抛
            //   OperationCanceledException，超时与用户取消在异常里**无法区分**，而这两者收场方式
            //   完全不同（超时要如实报超时 + 退回下载页，取消要安静收场）。
            //   这里让超时只表现为"延迟任务先完成"，用户取消则照原样从 flowTask 里体现出来，两者天然分开。
            var flowTask = RunGuardUpdateFlowAsync();
            var timeoutTask = Task.Delay(GuardUpdateTotalTimeout, flowCts.Token);
            if (await Task.WhenAny(flowTask, timeoutTask) != flowTask)
            {
                // 走到这里只有两种可能：① 整程超时；② 用户在等待期间点了取消（Delay 跟着被取消）。
                // 所以必须再看一眼用户是否已经取消过，绝不能把用户取消也报成超时（那会平白弹一句超时、还硬塞一个网页）。
                if (cts.IsCancellationRequested)
                {
                    // 用户主动取消：走与「③ 下载」那里**同一条**安静收场路径（不弹框、不打开下载页）。
                    Logger.NoteDiagnosis("应用内更新：用户取消了更新流程，已安静收场，本程序保持运行");
                    FinishGuardUpdate(ui, owned, "已取消下载。");
                    AddEvent("已取消下载，随时可以再点「立即更新」", EventKind.Warn);
                    RenderVersionView();
                }
                else
                {
                    // 真·整程超时：先取消令牌让还在跑的下载循环立刻退出（不留下跑不完的后台任务），
                    // 再照既有失败分支的写法如实说明并退回下载页 —— 不静默挂死，也不弹错误框。
                    try { cts.Cancel(); } catch { }
                    Logger.NoteDiagnosis($"应用内更新：整程超过 {GuardUpdateTotalTimeout.TotalMinutes:0.#} 分钟上限仍未完成，"
                                       + "已中止本次更新并退回下载页");
                    FinishGuardUpdate(ui, owned, "更新超时，已中止。");   // 该调用内部会关窗，主窗可用状态随之恢复
                    FallBackToDownloadPage(version, $"更新超过 {GuardUpdateTotalTimeout.TotalMinutes:0.#} 分钟仍未完成，已改为打开下载页");
                }
                return;   // 注意：这里只结束本次更新流程（ui/owned/handedOff 由外层 finally 收口），
                          // 与上面各失败分支一样**不退程序**，主窗必须回到可用。
            }

            // 没超时 ⇒ 流程已跑完。等一下是为了看看它有没有异常：
            //   · 用户取消 ⇒ IsCanceled，下面的 catch 会安静收场（走已有的「已取消下载」措辞）；
            //   · 真异常     ⇒ 照旧由 catch 记日志并如实说明。
            await flowTask;
        }
        // 用户取消 ⇒ 安静收场，**不弹错误框**（他刚说了不要，再弹一个框只会让人以为程序不听话）：
        // 走的是与「③ 下载」那里同一条「已取消下载」路径，只不过取消发生在 await 边界上、被翻译成了异常。
        catch (OperationCanceledException)
        {
            Logger.NoteDiagnosis("应用内更新：用户取消了更新流程，已安静收场，本程序保持运行");
            FinishGuardUpdate(ui, owned, "已取消下载。");
            AddEvent("已取消下载，随时可以再点「立即更新」", EventKind.Warn);
            RenderVersionView();
        }
        catch (Exception ex)
        {
            Logger.LogError("GuardUpdateNowAsync", ex);
            FinishGuardUpdate(ui, owned, "更新中断。");
            GuardDialog.Show("更新过程中出现异常，已中止。本程序不会退出，你可以在「日志」页查看详细原因。",
                "更新未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (!handedOff) FinishGuardUpdate(ui, owned, "更新已结束。");
            _guardUpdateCts?.Dispose();
            _guardUpdateCts = null;
            _guardUpdateBusy = false;
        }
    }

    /// <summary>
    /// 退回"打开下载页"那条老路（保底）。<paramref name="why"/> 为空时不弹框（调用方自己已经说明过）。
    /// 走的是既有闸门 <c>OpenExternalLink</c>：地址由本程序自己的常量拼出，不取远端报文里的任何字段。
    /// </summary>
    private void FallBackToDownloadPage(string version, string why)
    {
        try
        {
            if (why.Length > 0)
            {
                AddEvent($"{why}，已为你打开下载页", EventKind.Warn);
                GuardDialog.Show(
                    "这次没能自动完成更新，已为你打开下载页，可以手动下载安装最新版本。\n\n"
                    + "本程序不会因此退出，当前版本可以继续正常使用。",
                    "改为手动下载", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            if (OpenExternalLink(PluginSource.GuardReleasesPageUrl(), "守护壳版本卡更新保底入口"))
                Logger.NoteDiagnosis($"守护壳版本卡：已打开发行版页面供用户手动下载（{version}）");
        }
        catch (Exception ex) { Logger.LogError("FallBackToDownloadPage", ex); }
    }

    /// <summary>
    /// 把安装包交给一个**独立于本进程**的 powershell 小进程，由它在等待本程序退出之后启动安装程序。
    ///
    /// 为什么不能在本进程里 <c>Process.Start</c>：那要求本进程先退出，而本进程一退出，
    /// 它启动的子进程会**一起被带走** —— 安装程序还没开始就被杀掉，用户落得"程序关了、什么也没装"。
    /// 所以必须交给一个不属于本进程树的独立进程。
    ///
    /// 脚本按顺序做四件事（全在这一段字符串里，没有外部脚本文件）：
    ///   ① 等本程序真正退出（按 PID 轮询，最多约 24 秒）——**这一步是"避免覆盖正在运行的文件"的关键**，
    ///      本程序没退干净就启动安装程序只会撞上文件占用；
    ///   ② 启动安装程序，并在随后的 10 秒内确认它**真的起来了**；
    ///      没起来（交接失败）就把本程序重新拉起来 —— 绝不让用户停在"没有程序可用"的状态；
    ///   ③ 等安装程序结束（最多 30 分钟）；
    ///   ④ **删掉暂存目录** —— 这是"不留更新残留"的收口：安装器只在运行时需要这只安装包，
    ///      它一结束就没人认领了。删不掉也不会留下垃圾：程序每次启动还会补删一次
    ///      （见 <see cref="PluginSource.SweepGuardUpdateStaging"/>）。
    ///
    /// 路径全部经 <c>Replace("'", "''")</c> 转义后放进**单引号**里：单引号字符串不做展开，
    /// 用户目录里的 <c>$</c> 之类不会被 powershell 当变量解释。
    /// </summary>
    /// <summary>
    /// 局内热更新与传统安装包共用的确认、写权门禁、备份、交接与优雅退出收口。
    /// </summary>
    private async Task<bool> ConfirmAndHandoffGuardUpdateAsync(
        string targetVersion,
        PluginSource.GuardReleaseAsset asset,
        PluginSource.GuardSetupDownload dl,
        GuardUpdateProgressWindow? ui,
        bool owned,
        bool isUpgradeFlow,
        Action<GuardUpdateProgressWindow?, bool> setUi)
    {
        bool hot = asset.IsHotPatch;
        if (hot)
        {
            ui?.SetStage(PluginSource.GuardUpdateProgress.Verify, "正在核对并解包局内热更新…");
            var unpacked = await Task.Run(() => PluginSource.ExtractAndValidateHotPatch(dl.Path, PluginSource.GuardUpdateHotExtractDir));
            if (!unpacked.Ok)
            {
                Logger.NoteDiagnosis($"局内热更新解包校验失败：{unpacked.Message}（{unpacked.Raw}）");
                PluginSource.DeleteStagedGuardSetup(dl.Path);
                try { if (Directory.Exists(PluginSource.GuardUpdateHotExtractDir)) Directory.Delete(PluginSource.GuardUpdateHotExtractDir, true); } catch { }
                FinishGuardUpdate(ui, owned, unpacked.Message + "。");
                setUi(null, false);
                if (isUpgradeFlow) FallBackToDownloadPage(targetVersion, unpacked.Message + "，已改为打开下载页");
                else GuardDialog.Show($"局内热更新包校验未通过：{unpacked.Message}。\n\n可到「发布页面」手动下载。", "切换守护壳版本", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }
        else
        {
            ui?.SetStage(PluginSource.GuardUpdateProgress.Verify, "正在核对更新文件…");
        }

        ui?.SetStage(PluginSource.GuardUpdateProgress.Ready, "更新已就绪，等待确认…");
        FinishGuardUpdate(ui, owned, "更新已就绪。");
        ui = null; owned = false;
        setUi(null, false);

        string msg = hot
            ? $"守护壳 {targetVersion} 的局内热更新包已下载并通过核对（免安装向导）。\n\n"
              + "· 接下来本程序会自动重启约 2 秒完成原地替换，并自动重新打开界面。\n"
              + "· 替换仅更新守护壳自身，正在运行的 DSH 引擎不会受影响、也不会被中断。"
            : $"守护壳 {targetVersion} 的安装包已下载完成并通过核对。\n\n"
              + "· 接下来本程序会退出，然后自动开始安装，请按安装向导完成。\n"
              + "· 安装完成后再重新打开本程序即可。\n"
              + "· 安装只覆盖本程序自身，正在运行的 DSH 引擎不会受影响、也不会被中断。";

        var ok = GuardDialog.ShowCustom(
            msg,
            hot ? "立即局内热更新" : (isUpgradeFlow ? "开始安装更新" : "开始安装所选版本"),
            MessageBoxImage.Question,
            new GuardDialog.DialogButton(hot ? "立即更新并重启" : "退出并安装", MessageBoxResult.Yes, Color.FromRgb(0x34, 0xC7, 0x59), IsDefault: true),
            new GuardDialog.DialogButton("稍后再说", MessageBoxResult.No, Color.FromRgb(0x8E, 0x8E, 0x93), IsCancel: true));

        if (ok != MessageBoxResult.Yes)
        {
            bool removed = PluginSource.DeleteStagedGuardSetup(dl.Path);
            try { if (Directory.Exists(PluginSource.GuardUpdateHotExtractDir)) Directory.Delete(PluginSource.GuardUpdateHotExtractDir, true); } catch { }
            Logger.NoteDiagnosis($"应用内更新：用户在确认框选择了稍后再说（暂存文件{(removed ? "已删除" : "待下次启动清理")}）");
            AddEvent(isUpgradeFlow ? "已取消本次更新，随时可以再点「立即更新」" : $"已取消安装守护壳 {targetVersion}，随时可以重试", EventKind.Warn);
            if (isUpgradeFlow) RenderVersionView();
            return false;
        }

        ui = OpenGuardUpdateProgress();
        owned = ui != null;
        setUi(ui, owned);
        ui?.SetStage(PluginSource.GuardUpdateProgress.Ready, hot ? "正在准备局内热替换…" : "正在准备安装…");

        string? blocked = GuardSetupTargetBlocked();
        if (blocked != null)
        {
            Logger.NoteDiagnosis($"应用内更新：安装目录当前不可写（{blocked}），已中止退出");
            PluginSource.DeleteStagedGuardSetup(dl.Path);
            try { if (Directory.Exists(PluginSource.GuardUpdateHotExtractDir)) Directory.Delete(PluginSource.GuardUpdateHotExtractDir, true); } catch { }
            FinishGuardUpdate(ui, owned, "安装位置当前不可写入。");
            setUi(null, false);
            if (isUpgradeFlow) FallBackToDownloadPage(targetVersion, "安装位置当前不可写入（如安装在系统保护目录），已改为打开下载页");
            else GuardDialog.Show("安装位置当前不可写入，本次未执行。可检查目录权限或到「发布页面」手动下载。", "切换守护壳版本", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        PluginSource.BackupCurrentGuardPayload();
        PluginSource.WriteGuardUpdatePending(targetVersion);

        bool launched = hot
            ? LaunchGuardHotSwapAfterExit(PluginSource.GuardUpdateHotExtractDir)
            : LaunchGuardSetupAfterExit(dl.Path);

        if (!launched)
        {
            Logger.NoteDiagnosis("应用内更新：更新程序未能交接成功，已中止退出");
            PluginSource.ClearGuardUpdatePending();
            PluginSource.DeleteStagedGuardSetup(dl.Path);
            try { if (Directory.Exists(PluginSource.GuardUpdateHotExtractDir)) Directory.Delete(PluginSource.GuardUpdateHotExtractDir, true); } catch { }
            FinishGuardUpdate(ui, owned, hot ? "局内热替换脚本启动失败。" : "安装程序启动失败。");
            setUi(null, false);
            if (isUpgradeFlow) FallBackToDownloadPage(targetVersion, "更新启动失败，已改为打开下载页");
            else GuardDialog.Show("更新启动失败，本程序保持运行。可到「发布页面」手动下载。", "切换守护壳版本", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        ui?.SetStage(PluginSource.GuardUpdateProgress.Ready, hot ? "即将重启并完成局内替换…" : "即将退出并开始安装…");
        FinishGuardUpdate(ui, owned);
        setUi(null, false);

        AddEvent(hot
            ? $"局内热更新已就绪（{targetVersion}），即将重启并自动打开（引擎不受影响）"
            : $"更新已就绪（{targetVersion}），本程序即将退出并开始安装（引擎不受影响）", EventKind.Update);
        Logger.NoteDiagnosis(hot
            ? $"局内热更新已交接，本程序即将退出并完成原地热替换后自动重启（目标 {targetVersion}）"
            : $"应用内更新：安装包已交接，本程序即将退出以完成覆盖安装（版本 {targetVersion}）");

        ExitGuardAsync(skipPluginWorkCheck: true);
        return true;
    }

    /// <summary>
    /// 局内热更新脱壳交换器：待当前进程彻底退出后原地替换 DSHGuard.exe 与 Tools/*.ps1 并自动重启，失败自动回滚。
    /// 全程走 UTF-16LE Base64 -EncodedCommand，绝不受空格/括号/特殊符号转义影响。
    /// </summary>
    private bool LaunchGuardHotSwapAfterExit(string extractedDir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(extractedDir) || !File.Exists(Path.Combine(extractedDir, "DSHGuard.exe")))
                return false;

            static string Q(string s) => "'" + (s ?? "").Replace("'", "''") + "'";
            string dir = GuardPaths.ExeDir;
            string exe = Path.Combine(dir, "DSHGuard.exe");
            string stage = PluginSource.GuardUpdateStagingDir;
            string backupExe = Path.Combine(stage, "DSHGuard-上一版.exe");
            string script =
                "$ErrorActionPreference='Stop';\n"
                + $"$pidTarget={Environment.ProcessId};\n"
                + $"$ext={Q(extractedDir)}; $dir={Q(dir)}; $exe={Q(exe)}; $bak={Q(backupExe)}; $stage={Q(stage)};\n"
                + "$old=\"$exe.hotold\";\n"
                + "for($i=0;$i -lt 80;$i++){ if(-not (Get-Process -Id $pidTarget -ErrorAction SilentlyContinue)){break}; Start-Sleep -Milliseconds 300 }\n"
                + "Start-Sleep -Milliseconds 600;\n"
                + "try {\n"
                + "  $newExe = Join-Path $ext 'DSHGuard.exe';\n"
                + "  if (-not (Test-Path -LiteralPath $newExe)) { throw 'missing extracted DSHGuard.exe' }\n"
                + "  for($r=0;$r -lt 10;$r++){\n"
                + "    try{\n"
                + "      if(Test-Path -LiteralPath $old){ Remove-Item -LiteralPath $old -Force -ErrorAction SilentlyContinue }\n"
                + "      if(Test-Path -LiteralPath $exe){ Move-Item -LiteralPath $exe -Destination $old -Force }\n"
                + "      Move-Item -LiteralPath $newExe -Destination $exe -Force;\n"
                + "      break;\n"
                + "    } catch { if($r -eq 9){throw}; Start-Sleep -Milliseconds 350 }\n"
                + "  }\n"
                + "  $newIco = Join-Path $ext 'whale-girl.ico';\n"
                + "  if(Test-Path -LiteralPath $newIco){ Copy-Item -LiteralPath $newIco -Destination (Join-Path $dir 'whale-girl.ico') -Force }\n"
                + "  $newTools = Join-Path $ext 'Tools';\n"
                + "  if(Test-Path -LiteralPath $newTools){\n"
                + "    $dstTools = Join-Path $dir 'Tools';\n"
                + "    if(-not (Test-Path -LiteralPath $dstTools)){ New-Item -ItemType Directory -Path $dstTools -Force | Out-Null }\n"
                + "    Get-ChildItem -LiteralPath $newTools -Filter '*.ps1' -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $dstTools $_.Name) -Force }\n"
                + "  }\n"
                + "  Start-Process -FilePath $exe -WorkingDirectory $dir;\n"
                + "  Remove-Item -LiteralPath $old -Force -ErrorAction SilentlyContinue;\n"
                + "  Start-Sleep -Milliseconds 1200;\n"
                + "  Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue;\n"
                + "} catch {\n"
                + "  try{\n"
                + "    if(-not (Test-Path -LiteralPath $exe)){\n"
                + "      if(Test-Path -LiteralPath $old){ Move-Item -LiteralPath $old -Destination $exe -Force }\n"
                + "      elseif(Test-Path -LiteralPath $bak){ Copy-Item -LiteralPath $bak -Destination $exe -Force }\n"
                + "    }\n"
                + "    if(Test-Path -LiteralPath $exe){ Start-Process -FilePath $exe -WorkingDirectory $dir }\n"
                + "  } catch { }\n"
                + "}\n";

            string b64 = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -WindowStyle Hidden -EncodedCommand {b64}",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            bool started = p != null;
            Logger.NoteDiagnosis(started
                ? "局内热更新：已交接脱壳替换进程（等待当前进程退出 → 原地替换 → 自动重启）"
                : "局内热更新：脱壳替换进程未能启动");
            return started;
        }
        catch (Exception ex)
        {
            Logger.LogError("LaunchGuardHotSwapAfterExit", ex);
            return false;
        }
    }

    private bool LaunchGuardSetupAfterExit(string setupPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(setupPath) || !File.Exists(setupPath)) return false;

            static string Q(string s) => "'" + (s ?? "").Replace("'", "''") + "'";

            string dir = PluginSource.GuardUpdateStagingDir;
            string exe = Path.Combine(GuardPaths.ExeDir, "DSHGuard.exe");
            string script =
                "$ErrorActionPreference='SilentlyContinue';"
                + $"$p={Q(setupPath)}; $exe={Q(exe)};"
                // ① 等本程序退出
                + $"for($i=0;$i -lt 60;$i++){{ if(-not (Get-Process -Id {Environment.ProcessId} -ErrorAction SilentlyContinue)){{break}};"
                + " Start-Sleep -Milliseconds 400 };"
                + "Start-Sleep -Milliseconds 1200;"
                // ② 启动安装程序，并确认它真的起来了；没起来就把本程序拉回来
                + "try { Start-Process -FilePath $p } catch { };"
                + "$up=$false;"
                + "for($i=0;$i -lt 25;$i++){ if(Get-Process -Name 'DSHGuard-Setup*' -ErrorAction SilentlyContinue){$up=$true;break};"
                + " Start-Sleep -Milliseconds 400 };"
                + "if(-not $up){ try { Start-Process -FilePath $exe } catch { }; exit };"
                // ③ 等安装程序结束
                + "for($i=0;$i -lt 900;$i++){ if(-not (Get-Process -Name 'DSHGuard-Setup*' -ErrorAction SilentlyContinue)){break};"
                + " Start-Sleep -Seconds 2 };"
                + "Start-Sleep -Seconds 2;"
                // ④ 清掉暂存目录
                + $"Remove-Item -LiteralPath {Q(dir)} -Recurse -Force -ErrorAction SilentlyContinue;";

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -WindowStyle Hidden -Command \"" + script.Replace("\"", "\\\"") + "\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = System.Diagnostics.Process.Start(psi);
            bool started = p != null;
            Logger.NoteDiagnosis(started
                ? "应用内更新：已交接给独立进程（等本程序退出后启动安装程序；起不来会把本程序拉回来；收尾清理暂存文件）"
                : "应用内更新：交接进程未能启动");
            return started;
        }
        catch (Exception ex)
        {
            Logger.LogError("LaunchGuardSetupAfterExit", ex);
            return false;
        }
    }

    /// <summary>
    /// 打开更新进度窗并把主窗置为不可用（**伪模态**，照 <c>MainWindow.RollbackProgress</c> 的先例）：
    ///   · 主窗 <c>IsEnabled = false</c>：WPF 中被禁用的元素不参与命中测试 ⇒ 按钮/下拉/卡片一律点不动，
    ///     与"回滚涉及插件时锁住整个程序"是同一套做法（用户明确点名要用那套）；
    ///   · 进度窗 <c>Show()</c> 非阻塞、刻意**不置顶**（靠 <c>Owner = this</c> 从属于主窗，见方法内注释）⇒ 进度条照常动、看得见，锁的是**操作**不是**显示**；
    ///   · 弹不出来也**不能**阻断更新：进度窗只是给人看的，建不出来就当没弹（仍继续更新）。
    /// 收尾一律走 <see cref="CloseGuardUpdateProgress"/>，它有 finally 兜底（见那边的注释）。
    /// </summary>
    private GuardUpdateProgressWindow? OpenGuardUpdateProgress()
    {
        try
        {
            if (_guardUpdateProgress != null) return _guardUpdateProgress;   // 幂等

            var dlg = new GuardUpdateProgressWindow();
            dlg.Owner = this;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            // 故意**不设** Topmost：置顶的进度窗用户切到别的程序也甩不掉，等于把用户**锁在**这个状态里
            // （升级包可能要下几分钟，中途去看别的窗口是极正常的操作）。
            // 不置顶也不会被埋掉：下面 Owner = this 使本窗**从属于主窗**，主窗最小化它一起最小化、
            // 主窗被激活时它随主窗回到前面；窗口中心又贴着主窗，主窗在哪儿它就在哪儿。
            // 「取消下载」：只中断下载，半截文件由下载器删掉；确认退出那一步另有确认框。
            dlg.CancelRequested += () =>
            {
                try
                {
                    _guardUpdateCts?.Cancel();
                    Logger.NoteDiagnosis("应用内更新：用户点了「取消下载」，已发出取消信号");
                }
                catch (Exception ex) { Logger.LogError("GuardUpdateProgressWindow 取消", ex); }
            };
            // 「发布页面」：直通发行版页面。走的是保底入口 FallBackToDownloadPage 用的**同一条**闸门
            // （地址由本程序自己的常量拼出，不取远端报文里的任何字段）。
            // 点了**不关**这个进度窗 —— 用户可能只是想自己先去下载，同时还想让自动那条继续等着。
            dlg.ReleasesRequested += () =>
            {
                try
                {
                    if (OpenExternalLink(PluginSource.GuardReleasesPageUrl(), "GuardUpdateProgress"))
                        Logger.NoteDiagnosis("应用内更新：用户点了「发布页面」，已打开发行版页面供手动下载");
                }
                catch (Exception ex) { Logger.LogError("GuardUpdateProgressWindow 发布页面", ex); }
            };
            dlg.Closed += (_, _) =>
            {
                // 无论窗口怎么关掉的，主窗都必须回到弹窗前的可用状态
                try { IsEnabled = _guardUpdateOwnerEnabled; } catch { }
                _guardUpdateProgress = null;
            };

            _guardUpdateOwnerEnabled = IsEnabled;
            IsEnabled = false;          // 伪模态：更新期间主窗一律点不动
            dlg.Show();
            try { dlg.Activate(); } catch { }
            // 按钮悬停放大/按下缩小由 ButtonFx 统一挂（它按"手型光标"认元素，幂等；主窗那条 Wire 走的是
            // 主窗自己的视觉树，够不到这扇独立窗口）。放在 Show() 之后：Show 一回来窗口就已可渲染，
            // 此时挂上动效才不会白挂（本轮之前这里一个都没挂 —— 进度窗的按钮原本是"死"的，只是没人报到）。
            try { ButtonFx.Wire(dlg); } catch (Exception ex) { Logger.LogError("OpenGuardUpdateProgress(ButtonFx)", ex); }
            _guardUpdateProgress = dlg;
            return dlg;
        }
        catch (Exception ex)
        {
            Logger.LogError("OpenGuardUpdateProgress", ex);
            try { IsEnabled = _guardUpdateOwnerEnabled; } catch { }   // 弹不出来也不能把主窗留在"点不动"
            _guardUpdateProgress = null;
            return null;
        }
    }

    /// <summary>
    /// 关闭更新进度窗并还原主窗可用。**幂等**；主窗还原在这里、也在窗口的 <c>Closed</c> 里各做一次
    /// （同值重写），因为"看着正常、点哪儿都没反应"是本项目反复遭遇的问题，宁可写两遍。
    ///
    /// <paramref name="stepText"/> 为空则不碰文案；<paramref name="percent"/> 默认负数 = **不推进进度条**，
    /// 只把说明那一行换成如实的收尾文案。中止 / 失败路径一律用它 ——
    /// 没装成却把进度条补满到 100%，正是本项目最反感的"谎报"。
    /// </summary>
    private void FinishGuardUpdate(GuardUpdateProgressWindow? ui, bool owned, string stepText = "",
                                   double percent = -1)
    {
        try
        {
            if (ui != null && stepText.Length > 0) ui.SetStage(percent, stepText);
        }
        catch { }
        CloseGuardUpdateProgress(owned);
    }

    /// <summary>关窗 + 还原主窗可用（幂等）。<paramref name="owned"/> 为假时一个属性都不碰。</summary>
    private void CloseGuardUpdateProgress(bool owned)
    {
        var dlg = _guardUpdateProgress;
        _guardUpdateProgress = null;
        try { dlg?.FinishAndClose(); }
        catch (Exception ex) { Logger.LogError("CloseGuardUpdateProgress", ex); }

        // 兜底二连：万一窗口因任何原因没关成（Closed 没触发），主窗也必须回到可用。
        if (owned || dlg != null)
        {
            try { IsEnabled = _guardUpdateOwnerEnabled; } catch { }
        }
    }

    /// <summary>
    /// 退出兜底（只挂一次）：本程序在**不是走完更新流程**的情况下退出时，把两样东西收拾干净 ——
    ///   ① 取消正在进行的下载（否则那只半截文件会在进程死后留在磁盘上，正是"更新残留"）；
    ///   ② 主窗的可用状态还原（伪模态锁是挂在窗口上的，进程退出时窗口没了，但状态要留住口径）。
    ///
    /// ⚠ <b>唯独不删已交接的安装包</b>：那一条路径上，安装器马上就要用它来覆盖本程序，
    ///   此刻删掉就等于把更新掐死在最后一秒（用户落得"程序关了、什么也没装"）。
    ///   判据是 <see cref="_guardUpdateHandedOff"/> —— 只有交接**成功**之后才为真。
    ///
    /// 挂 <c>Exit</c> 事件（不挂 <c>Closing</c>）：本程序正常退出与托盘退出都走
    /// <c>Application.Current.Shutdown()</c>，<c>Exit</c> 是两条路的公共收口，且不会拦下退出本身
    /// （本程序对"关不掉的窗口"有过教训，这里绝不再加一道拦截）。
    /// </summary>
    private void EnsureGuardUpdateExitGuard()
    {
        try
        {
            if (_guardUpdateExitGuardOn) return;
            _guardUpdateExitGuardOn = true;
            Application.Current.Exit += (_, _) =>
            {
                try
                {
                    if (!_guardUpdateHandedOff)
                    {
                        // 没交接 ⇒ 安装器不会来用这只文件 ⇒ 半截文件必须清掉（不留残留）
                        try { _guardUpdateCts?.Cancel(); } catch { }
                    }
                    try { IsEnabled = _guardUpdateOwnerEnabled; } catch { }
                }
                catch (Exception ex) { Logger.LogError("GuardUpdateExitGuard", ex); }
            };
        }
        catch (Exception ex) { Logger.LogError("EnsureGuardUpdateExitGuard", ex); }
    }

    /// <summary>
    /// 安装目录现在能不能被覆盖写入？返回 null = 可以；否则返回一句给**日志**的原因（不是给用户看的）。
    ///
    /// 判据只有一条、且是**真写一次**：在安装目录里建一个临时文件再删掉。
    /// 为什么不用"看文件属性只读位""看目录 ACL""看磁盘剩余空间"这些间接判据：
    /// 它们每一个都只能覆盖一部分原因（只读位管不了权限、ACL 管不了磁盘满、剩余空间管不了占用），
    /// 而真正要知道的问题只有一个 —— **"能不能写进去"**。直接写一次，答案就是答案。
    ///
    /// 探测文件建在安装目录里（不是临时目录）：要验的正是那个要被安装器覆盖的位置。
    /// 探测文件当场删掉、名字固定带 .tmp 后缀，绝不留下垃圾；万一删不掉也只是一只 0 字节文件，
    /// 而这一档本身已经意味着"这个目录写不进去"，用户看到的提示会指向真正的问题。
    /// </summary>
    private string? GuardSetupTargetBlocked()
    {
        string dir = GuardPaths.ExeDir;
        string probe = Path.Combine(dir, ".dshguard-write-probe.tmp");
        try
        {
            if (!Directory.Exists(dir)) return "安装目录不存在";
            File.WriteAllText(probe, "");
            return null;
        }
        catch (Exception ex)
        {
            return $"{ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            try { if (File.Exists(probe)) File.Delete(probe); } catch { }
        }
    }

    /// <summary>
    /// 启动时补删上一轮遗留的更新暂存目录（只跑一次），并**如实报告上一次更新到底装成了没有**。
    ///
    /// 这是"不留更新残留"的最后一层，也是"更新到一半"唯一能被发现的地方：
    /// 安装包交给安装器之后本程序就退出了，从那以后发生什么本程序一无所知 ——
    /// 若安装器最终没跑成、或用户中途关掉向导，下次启动就在这里把它说出来，
    /// 而不是让用户对着一个"还是旧版本"的壳猜。
    ///
    /// 报法四态（判据在 <see cref="ReportPendingGuardUpdate"/>，与版本号比较同一份工具）：
    ///   · 已装成 ⇒ 中性一行，不打扰；· 仍是旧版本 ⇒ 明确说"上次没完成，可以再试"；
    ///   · 版本读不出来 ⇒ 只说"没有确认完成"，不编结论；· 没有记账 ⇒ 什么都不说。
    ///
    /// 延后 3 秒再做：启动瞬间的磁盘动作已经很多，这件事不着急，也不该跟启动抢时间。
    /// </summary>
    private void SweepGuardUpdateStagingSoon()
    {
        try
        {
            if (_guardUpdateSweepDone) return;
            _guardUpdateSweepDone = true;

            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            t.Tick += (_, _) =>
            {
                try { t.Stop(); } catch { }
                try
                {
                    var swept = PluginSource.SweepGuardUpdateStaging();
                    ReportPendingGuardUpdate(swept.PendingTarget, swept.Outcome);
                }
                catch (Exception ex) { Logger.LogError("SweepGuardUpdateStaging", ex); }
            };
            t.Start();
        }
        catch (Exception ex) { Logger.LogError("SweepGuardUpdateStagingSoon", ex); }
    }

    /// <summary>
    /// 把"上次那次更新装成了没有"如实报出来。四种情形（<see cref="PluginSource.GuardUpdateOutcome"/>）
    /// 逐条对应，**判据只有一处**（版本号比对，走既有的 <see cref="VersionInfo.Compare"/>）：
    ///
    ///   · <c>None</c>          —— 没有记账：上次没有正在进行的更新 ⇒ 一个字都不说；
    ///   · <c>Completed</c>     —— 当前版本已达到目标：上次装成了（很可能是"装完但没来得及确认"）
    ///                            ⇒ 中性一行，不打扰；
    ///   · <c>NotCompleted</c>  —— 当前仍是旧版本：上次没装成 ⇒ 明确告知 + 可再试一次；
    ///   · <c>Unconfirmed</c>   —— 版本读不成可比形式：只报"没有确认完成"，绝不编结论。
    ///
    /// ⚠ 中止 / 断电发生在"下载到一半"时都不会留下记账（记账是在**校验通过、交接之前**才写的），
    ///   所以那种半截状态不会被误报成"上次更新未完成"；真正会在下次启动被认出来的，
    ///   恰好是"已经交给安装器、但结果未知"这一种 —— 也就是唯一需要用户知道的那一种。
    /// </summary>
    private void ReportPendingGuardUpdate(string pendingTarget, PluginSource.GuardUpdateOutcome outcome)
    {
        try
        {
            switch (outcome)
            {
                case PluginSource.GuardUpdateOutcome.None:
                    return;

                case PluginSource.GuardUpdateOutcome.Completed:
                    AddEvent($"守护壳已无缝更新至 {GuardVersion.Version}", EventKind.Good);
                    Logger.NoteDiagnosis($"上次更新已完成：目标 {pendingTarget}，当前 {GuardVersion.Version}");
                    return;

                case PluginSource.GuardUpdateOutcome.NotCompleted:
                    AddEvent($"上次更新没有完成（仍是 {GuardVersion.Version}），可以再点一次「立即更新」", EventKind.Warn);
                    Logger.NoteDiagnosis($"上次更新未完成：目标 {pendingTarget}，当前仍为 {GuardVersion.Version}"
                                       + "（多为安装向导被中途关闭，或安装过程中断电/强制关机）。"
                                       + "已保留上次下载的安装包与一键恢复脚本，可直接重跑安装修复。");
                    return;

                default:
                    AddEvent("上次更新的结果没有确认完成，可以再点一次「立即更新」", EventKind.Warn);
                    Logger.NoteDiagnosis($"上次更新记账：目标 {pendingTarget}、当前 {GuardVersion.Version}，"
                                       + "两边读不成可比版本号 ⇒ 只报未确认（不编结论）");
                    return;
            }
        }
        catch (Exception ex) { Logger.LogError("ReportPendingGuardUpdate", ex); }
    }

}
