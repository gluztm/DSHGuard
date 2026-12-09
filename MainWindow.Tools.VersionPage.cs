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
    // ══════════════ 版本 ══════════════
    private async Task RefreshVersionAsync(bool force = false)
    {
        try
        {
            // 桌面版不需要去查 Web 引擎的版本（那张卡的判据完全不同，见 RenderDesktopVersionCard）
            if (_ctx.Target == GuardTarget.Desktop) { UpdateVersionCard(); return; }
            if (!force && _versionInfo != null) { UpdateVersionCard(); return; }
            if (VerCardCurrent == null) return;

            VerCardCurrent.Text = "检测中…";
            VerCardSub.Text = "正在查询发布时间与最新版…";
            VerCardLatest.Text = "";

            var info = await VersionInfo.QueryAsync();
            _versionInfo = info;
            _currentDshVersion = info.Current;
            // 卡片这条路的失败也要留全证：QueryAsync 内部 catch 之后是**正常返回**（它不抛异常），
            //   外层 catch 里那条 LogError 够不着；而 Logger.Log / LogDiagnosis 都是空实现，
            //   真落盘只能用 NoteDiagnosis。界面只留中性结论，原始异常全文落在这一条里。
            //   ⚠ 只在这里记一次：RenderVersionView 会被反复重渲染调用，放那里会记成 N 条噪音。
            if (info.Latest == null)
                Logger.NoteDiagnosis("版本卡片刷新：查不到最新版本（离线或下载源不可用）。原始错误："
                    + (info.Error ?? "（无）"));
            // 待更新但没记下目标版本（旧版遗留状态）则用查到的最新版补上，否则启动命令只能退回 latest
            if (info.Latest != null) VersionMemory.EnsureUpdateTarget(info.Latest);
            UpdateVersionCard(info);
            // 自动检查到新版本时追加一条事件，显示在右下角「事件信息」。
            // 基准同样取固定版本：引擎此刻在跑的版本可能是外部启动的，拿它比会漏报（现场已发生）。
            string pinBase = VersionMemory.Pin.Length > 0 ? VersionMemory.Pin : info.Current;
            if (info.Latest != null && !string.Equals(info.Latest, pinBase, StringComparison.OrdinalIgnoreCase))
                AddWebEvent($"发现 DSH 新版本 {info.Latest}" +
                         (info.Channel != null && info.Channel != "正式版" ? $"（{info.Channel}）" : "") +
                         "，去「设置 → 版本」可以升级", EventKind.Update);   // 探测到更新 = 淡蓝
            RenderVersionView();   // 详情页保持同步（也顺带在启动时把这一页渲染一次，异常会记进错误日志）
        }
        catch (Exception ex) { Logger.LogError("RefreshVersionAsync", ex); }
    }

    /// <summary>同步右栏「DSH 版本」卡片（含版本策略行与两个按钮的可用性）。</summary>
    private void UpdateVersionCard(VersionInfo.Info? info = null)
    {
        try
        {
            info ??= _versionInfo;
            if (VerCardCurrent == null) return;

            // 桌面版目标下这张卡说的是桌面版自己的事（主程序版本、安装目录、在不在跑），
            // 不再显示 Web 引擎的固定版本策略 —— 否则站在桌面版看到的却是 Web 的版本号（串轨）。
            if (_ctx.Target == GuardTarget.Desktop) { RenderDesktopVersionCard(); return; }

            // 右侧卡片四行（照定下的格式）：
            //   ① 当前版本（白色、稍大一点、最醒目）② 最新版本（灰）③ 最新版本更新时间（灰）④ 状态（绿/淡蓝）
            string pinNow = VersionMemory.Pin.Length > 0 ? VersionMemory.Pin : _currentDshVersion;
            string latestNow = info?.Latest ?? "";
            bool sameAsLatest = latestNow.Length > 0 && string.Equals(latestNow, pinNow, StringComparison.OrdinalIgnoreCase);
            var grey = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
            var green = new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59));
            var lightBlue = new SolidColorBrush(Color.FromRgb(0x5A, 0xC8, 0xFA));

            VerCardCurrent.Text = "DSH " + pinNow;
            VerCardCurrent.Foreground = new SolidColorBrush(
                ThemeManager.IsDark ? Color.FromRgb(0xF5, 0xF5, 0xF7) : Color.FromRgb(0x1C, 0x1C, 0x1E));
            VerCardCurrent.FontSize = 14;
            VerCardCurrent.FontWeight = FontWeights.SemiBold;

            VerCardSub.Text = info?.Latest == null ? "最新版本：查询失败" : "最新版本：" + latestNow;
            VerCardSub.Foreground = grey;

            // 注意：卡片里 VerCardLatest 画在第三行、VerCardPin 画在第四行（XAML 顺序如此），
            // 所以"更新时间"给上面那个、"状态"给下面那个 —— 之前写反了，现场已指出。
            VerCardLatest.Text = "更新时间：" + (info?.Published != null && info.Published.Length > 0 ? info.Published : "未知");
            VerCardLatest.Foreground = grey;

            if (VerCardPin != null)
            {
                VerCardPin.Text = info?.Latest == null
                    ? "（可能离线，稍后重试）"
                    : sameAsLatest ? "✅ 已是最新" : $"已手动固定 {pinNow} 版本";
                VerCardPin.Foreground = (info?.Latest == null)
                    ? grey : (sameAsLatest ? green : lightBlue);
            }
            // 卡片上的按钮与小字已移除：整张卡可点击，进入「设置 -> 版本」后操作
        }
        catch (Exception ex) { Logger.LogError("UpdateVersionCard", ex); }
    }

    // ═══ 检查更新 / 升级 ═══
    /// <summary>
    /// 检查更新：查最新版 -> 有新版则询问 -> 进入「更新模式」（下一次启动拉 @latest，
    /// 跑通后自动把新版本固定下来，旧版本留作回退候选）。
    /// </summary>
    private async Task CheckUpdateAsync()
    {
        try
        {
            if (VerCardLatest != null)
            {
                VerCardLatest.Text = "正在检查更新…";
                VerCardLatest.Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
            }

            var info = await VersionInfo.QueryAsync();
            _versionInfo = info;
            _currentDshVersion = info.Current;
            UpdateVersionCard(info);

            if (info.Latest == null)
            {
                // 弹窗只留结论与去处：info.Error 是 VersionInfo.cs:69 的 ex.Message（英文原始异常，
                //   形如 "No such host is known."），摆在界面上用户看不懂 —— 全文落异常日志留证。
                //   ⚠ 「查不到最新版」是 QueryAsync 内部 catch 之后的**正常返回**（它不抛异常），
                //   外层 catch 里那条 Logger.LogError 够不着它；而 Logger.Log / LogDiagnosis 都是空实现，
                //   真落盘只能用 NoteDiagnosis（[WARN]）。
                Logger.NoteDiagnosis("检查更新：查不到最新版本（离线或下载源不可用）。原始错误："
                    + (info.Error ?? "（无）"));
                GuardDialog.Show(
                    "查不到最新版本（可能离线，或下载来源暂时不可用）。\n\n"
                    + LogPromise("详细原因已记入日志，可在「日志」页查看。"),
                    "检查更新", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string latest = info.Latest;   // 上方已判非 null，即后续一律用这个非空值

            // 判断"要不要升级"必须以守护壳固定的版本为基准，而不是引擎此刻在跑的版本 ——
            // 引擎可能从命令行等外部方式启动，版本与固定版本不同，用它会得出
            // "明明固定着旧版却说已是最新"的错误结论（现场已发生）。
            string baseline = VersionMemory.Pin.Length > 0 ? VersionMemory.Pin : info.Current;
            bool needsUpgrade = info.Latest != null &&
                                !string.Equals(info.Latest, baseline, StringComparison.OrdinalIgnoreCase);
            if (!needsUpgrade)
            {
                GuardDialog.Show($"已是最新版本（当前固定的 DSH {baseline}）。",
                    "检查更新", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // ═══ 升级前先做插件兼容性体检，给出策略 ═══
            var (ok, partial, broken, unknown) = await EvaluatePluginsAsync(latest);

            string report =
                $"发现新版本 DSH {latest}（当前固定 {baseline}" +
                (info.LatestPublished != null ? $"，新版发布于 {info.LatestPublished}" : "") + "）。" +
                (info.Channel != null && info.Channel != "正式版"
                    ? $"\n注意：这是「{info.Channel}」，不是正式版，仅供尝鲜。"
                    : "") + "\n\n" +
                $"插件兼容性体检（针对 {latest}）：\n" +
                $"· 兼容（正好是作者的版本）  {ok.Count} 个\n" +
                $"· 可用（在范围内但非作者优先版本） {partial.Count} 个" +
                (partial.Count > 0 ? "：" + Shorten(string.Join("、", partial.Select(p => p.Name)), 110) : "") + "\n" +
                $"· 不兼容                  {broken.Count} 个" +
                (broken.Count > 0 ? "：" + Shorten(string.Join("、", broken.Select(p => p.Name)), 110) : "") + "\n" +
                $"· 未声明要求（无法判定）  {unknown.Count} 个\n";

            string plan;
            MessageBoxResult r;

            if (broken.Count > 0)
            {
                report +=
                    "\n不兼容的插件在新版本下大概率报错，建议随升级一并禁用。\n" +
                    "（禁用前会备份配置文件，出现问题时仍可回退）\n\n" +
                    "策略选择：\n" +
                    "　[是] 升级 + 禁用不兼容插件\n" +
                    "　[否] 只升级，不禁用（出问题再回退）\n" +
                    "　[取消] 维持现状，不升级";
                plan = "升级+禁用";
                r = GuardDialog.Show(report, "检查更新 · 兼容性体检",
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                if (r == MessageBoxResult.Cancel) { AddEvent($"检查更新：选择维持现状（{latest} 未升级）"); return; }
            }
            else
            {
                report += "\n没有「不兼容」的插件，可以直接升级。" +
                          (partial.Count > 0 ? "\n（橙色几项在新版上可用，但不是作者优先适配的版本，请留意可能的兼容性问题。）" : "") +
                          "\n\n是否升级？";
                plan = "升级";
                r = GuardDialog.Show(report, "检查更新 · 兼容性体检",
                    MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) { AddEvent($"检查更新：选择维持现状（{latest} 未升级）"); return; }
            }

            bool disableBroken = broken.Count > 0 && r == MessageBoxResult.Yes;

            if (SnapshotPolicy.NeedSnapshot(GuardAction.UpgradeDsh))
                SnapshotBeforePluginChange($"DSHGuard：升级到 {latest} 前", SnapshotPolicy.KindFor(GuardAction.UpgradeDsh));
            VersionMemory.BeginUpdate(latest);
            Logger.Log($"版本记忆：用户确认升级到 {latest}（策略 {plan}）");
            AddEvent($"已切到新版本 {latest}（{RestartVerb}后生效，策略 {plan}）", EventKind.Good);

            if (disableBroken)
            {
                // 批量改动前先把清单摆出来，用户确认后再动——避免"升级完才发现自己的插件被关了一排"。
                string list = string.Join("\n", broken.Take(12).Select(p => "  · " + p.Name))
                              + (broken.Count > 12 ? $"\n  … 其余 {broken.Count - 12} 个" : "");
                var confirm = GuardDialog.Show(
                    $"升级到 {latest} 前，需先禁用 {broken.Count} 个与它不兼容的插件：\n\n{list}\n\n" +
                    "被禁用的插件会在回退版本时提示恢复；也可先取消，自行到「插件」页处理。",
                    "升级前禁用不兼容插件", MessageBoxButton.OKCancel, MessageBoxImage.Warning);

                if (confirm != MessageBoxResult.OK)
                {
                    disableBroken = false;
                    AddEvent("检查更新：按你的选择未禁用任何插件（升级继续）", EventKind.Warn);
                }
                else
                {
                    // 一次备份 + 一次写入（以前是每个插件重写一次文件，既慢又容易写坏）
                    var (disabledList, detail) = await Task.Run(() => PluginManager.DisableMany(broken, null));
                    foreach (var p in broken) if (disabledList.Contains(p.Name)) p.Disabled = true;
                    VersionMemory.RecordDisabledForUpdate(disabledList);
                    AddEvent($"升级前已禁用 {disabledList.Count} 个不兼容插件（一次写入）", EventKind.Warn);   // 停用=橙
                    RenderPlugins();
                    GuardDialog.Show(
                        (disabledList.Count > 0 ? detail : "没有任何插件被改动。") + "\n\n回退版本时会提示恢复。",
                        "插件已处理", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }

            UpdateVersionCard(info);
            RenderVersionView();

            await OfferRestartAsync(disableBroken ? $"更新到 DSH {latest}（已禁用不兼容插件）" : $"更新到 DSH {latest}");
        }
        catch (Exception ex) { Logger.LogError("CheckUpdateAsync", ex); }
    }

    // ═══ 升级前的插件兼容性体检（兼容 / 可用 / 不兼容 / 未声明）═══
    // 体检结果仅用于「检查更新」的策略对话框，设置 -> 版本 页不再展示兼容性卡片。

    /// <summary>按目标版本评估插件兼容性（插件清单未加载时先扫描一次）。</summary>
    private async Task<(List<PluginManager.Plugin> Ok, List<PluginManager.Plugin> Partial, List<PluginManager.Plugin> Broken, List<PluginManager.Plugin> Unknown)>
        EvaluatePluginsAsync(string target)
    {
        try
        {
            // 2.0.0：换版本只针对 Web 引擎 ⇒ 体检的永远是 **Web** 的插件表。
            //   当前目标是桌面版时 _plugins 装的是桌面版插件，拿它评 Web 升级就是评错了对象。
            if (_ctx.IsDesktop)
            {
                string curW = _currentDshVersion == "未知" ? VersionInfo.GetCurrentVersion() : _currentDshVersion;
                var webList = await Task.Run(() => PluginManager.Scan(curW, GuardTarget.Web));
                var patchIds = PluginManager.PatchDisabledIds(null);
                foreach (var wp in webList) wp.Disabled = patchIds.Contains(wp.Name);
                var (wOk, wPartial, wBroken, wUnknown) = PluginManager.Evaluate(webList, target);
                Logger.Log($"兼容性体检 {target}（Web 插件表，当前目标为桌面版）：兼容 {wOk.Count} / 可用 {wPartial.Count} / 不兼容 {wBroken.Count} / 未声明 {wUnknown.Count}");
                return (wOk, wPartial, wBroken, wUnknown);
            }

            if (_plugins.Count == 0)
            {
                string cur = _currentDshVersion == "未知" ? VersionInfo.GetCurrentVersion() : _currentDshVersion;
                _plugins = await Task.Run(() => PluginManager.Scan(cur, GuardTarget.Web));
                BackfillLoaderIds();        // 换了新对象就必须重贴 id（否则这批插件全都禁用不了）
            }
            if (!_loaderIdsLoaded) await LoadLoaderIdsAsync();

            var (ok, partial, broken, unknown) = PluginManager.Evaluate(_plugins, target);
            Logger.Log($"兼容性体检 {target}：兼容 {ok.Count} / 可用 {partial.Count} / 不兼容 {broken.Count} / 未声明 {unknown.Count}");
            return (ok, partial, broken, unknown);
        }
        catch (Exception ex)
        {
            Logger.LogError("EvaluatePluginsAsync", ex);
            return (new List<PluginManager.Plugin>(), new List<PluginManager.Plugin>(),
                    new List<PluginManager.Plugin>(), new List<PluginManager.Plugin>());
        }
    }

    /// <summary>回退后恢复升级时为避开不兼容而禁用的插件（需用户确认）。</summary>
    private void OfferRestoreDisabledPlugins()
    {
        try
        {
            var names = VersionMemory.DisabledForUpdate.ToList();
            if (names.Count == 0) return;

            var r = GuardDialog.Show(
                "升级时为了规避不兼容，已禁用以下插件：\n  " + Shorten(string.Join("、", names), 200) + "\n\n" +
                "现已回退到旧版本，是否将这些插件恢复启用？（将先备份配置文件）",
                "恢复被禁用的插件", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;

            var done = new List<string>();
            foreach (var name in names)
            {
                // 换版本只针对 Web：当前目标是桌面版时 _plugins 是桌面版的表，不能拿它的对象去改 Web 的补丁层。
                var p = (_ctx.IsDesktop ? null : _plugins.FirstOrDefault(x => x.Name == name))
                        ?? new PluginManager.Plugin { Name = name };
                string res = PluginManager.Enable(p, false, null, _ctx.Target);
                if (res.StartsWith("已重新启用")) done.Add(name);
            }
            VersionMemory.ClearDisabledForUpdate();
            UiTrace.Entry restoreTrace = UiTrace.Enter("恢复插件后重扫+重绘");
            try
            {
                if (_plugins.Count > 0 && !_ctx.IsDesktop)
                {
                    _plugins = PluginManager.Scan(_currentDshVersion == "未知" ? VersionInfo.GetCurrentVersion() : _currentDshVersion, GuardTarget.Web);
                    BackfillLoaderIds();        // 重扫出的新对象同样要重贴 id
                }
                RenderPlugins();
            }
            finally { UiTrace.Exit(restoreTrace); }
            AddEvent($"已恢复 {done.Count} 个插件（{RestartVerb}后生效）", EventKind.Good);   // 启用=绿
            GuardDialog.Show($"已恢复 {done.Count} 个插件，{RestartEffectHint}",
                "恢复完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { Logger.LogError("OfferRestoreDisabledPlugins", ex); }
    }

    // ═══ 回退 ═══
    private async Task RollbackBestAsync()
    {
        try
        {
            string best = VersionMemory.BestRollbackCandidate();
            if (best.Length == 0)
            {
                ShowVersionPage();
                GuardDialog.Show(
                    "暂无可回退的版本记录。\n\n" +
                    "升级过一次（跑通过新版本）、或本机缓存里存在别的版本之后，这里就会出现回退候选。",
                    "回退版本", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            await RollbackAsync(best);
        }
        catch (Exception ex) { Logger.LogError("RollbackBestAsync", ex); }
    }

    private async Task RollbackAsync(string version)
    {
        try
        {
            string cur = VersionMemory.Pin.Length > 0 ? VersionMemory.Pin : _currentDshVersion;
            if (version == cur && !VersionMemory.PendingUpdate)
            {
                GuardDialog.Show($"当前已经固定在 DSH {version}，无需回退。",
                    "回退版本", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var r = GuardDialog.Show(
                $"回退到 DSH {version}？\n\n" +
                $"回退会把它固定为启动版本（当前 {cur}）；\n" +
                "已在运行的任务不受影响，" + RestartEffectHint,
                "回退版本", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return;

            if (SnapshotPolicy.NeedSnapshot(GuardAction.RollbackDsh))
                SnapshotBeforePluginChange($"DSHGuard：回退到 {version} 前", SnapshotPolicy.KindFor(GuardAction.RollbackDsh));
            VersionMemory.RollbackTo(version);
            Logger.Log($"版本记忆：用户回退到 {version}");
                AddEvent($"已回退到旧版本 {version}", EventKind.Warn);
            UpdateVersionCard();
            RenderVersionView();

            await OfferRestartAsync($"回退到 DSH {version}");
        }
        catch (Exception ex) { Logger.LogError("RollbackAsync", ex); }
    }

    // ═══ 卡片 / 详情页按钮 ═══
    // 版本卡片上的两个按钮已移除：整张卡可点，进入「设置 -> 版本」后操作
    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdateAsync();
    private async void RollbackRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string v && v.Length > 0) await RollbackAsync(v);
    }

    private void PinVersion_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Button b || b.Tag is not string v || v.Length == 0) return;
            VersionMemory.PinTo(v);
            // 先取结果再报：写盘失败（含读失败主动拒写）时改口径，不再照报「已固定」（重启后会"没了"）
            var pinOutcome = VersionMemoryOutcome($"已固定 DSH {v}");
            AddEvent(pinOutcome.Text, pinOutcome.Kind);
            UpdateVersionCard();
            RenderVersionView();
        }
        catch (Exception ex) { Logger.LogError("PinVersion_Click", ex); }
    }

    private async void FollowLatest_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // 双向开关：不再弹确认框（点错了再点一下就能切回来）
            VersionMemory.FollowLatest();
            var followOutcome = VersionMemoryOutcome("已改回跟随最新版");
            AddEvent(followOutcome.Text, followOutcome.Kind);
            UpdateVersionCard();
            RenderVersionView();
            await OfferRestartAsync("跟随最新版");
        }
        catch (Exception ex) { Logger.LogError("FollowLatest_Click", ex); }
    }

    private void CancelUpdate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            VersionMemory.CancelUpdate();
            var cancelOutcome = VersionMemoryOutcome("已取消更新模式");
            AddEvent(cancelOutcome.Text, cancelOutcome.Kind);
            UpdateVersionCard();
            RenderVersionView();
        }
        catch (Exception ex) { Logger.LogError("CancelUpdate_Click", ex); }
    }

    private static string FormatSpan(int seconds)
    {
        if (seconds < 60) return seconds + " 秒";
        if (seconds < 3600) return (seconds / 60) + " 分钟";
        return $"{seconds / 3600} 小时 {seconds % 3600 / 60} 分";
    }

    private void RenderVersionView()
    {
        if (VersionPanel == null) return;
        try
        {
            VersionPanel.Children.Clear();
            var info = _versionInfo;

            // 启动补删（只跑一次）：上一轮交给安装器的安装包没人认领时，在这里清掉。
            // 挂在版本页渲染这一条上是**有意的** —— 它由启动时的 RefreshVersionAsync 调到，
            // 不需要改动本单不许碰的 MainWindow.xaml.cs；而且只在要用的那一页付出这点开销，
            // 延后 3 秒执行，绝不与启动抢磁盘。
            SweepGuardUpdateStagingSoon();

            Border MakeCard(double top = 0)
            {
                var b = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 12, 14, 12),
                    Margin = new Thickness(0, top, 0, 0)
                };
                DSHGuard.Unified.DshWidgets.BindToken(b, Border.BackgroundProperty, "Brush.Surface.Card", DSHGuard.Unified.DshWidgets.CardBg);
                DSHGuard.Unified.DshWidgets.BindToken(b, Border.BorderBrushProperty, "Brush.Border.Default", DSHGuard.Unified.DshWidgets.Border);
                b.Child = new StackPanel();
                return b;
            }

            static StackPanel Body(Border b) => (StackPanel)b.Child;

            void Row(StackPanel host, string k, string v, Color? c = null, string? tip = null)
            {
                var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var kt = new TextBlock { Text = k, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)) };
                var vt = new TextBlock
                {
                    Text = v,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    ToolTip = tip,
                    Foreground = new SolidColorBrush(c ?? Color.FromRgb(0xF5, 0xF5, 0xF7))
                };
                Grid.SetColumn(vt, 1);
                g.Children.Add(kt);
                g.Children.Add(vt);
                host.Children.Add(g);
            }

            // 2.1.0：管理对象是桌面版时，下面「① 运行中的 DSH / ② 版本记忆」两张卡都不适用 ——
            //   它们讲的是 **Web 引擎**的固定版本与回退候选；桌面版有自己的版本与更新链路。
            //   所以这里换成桌面版自己的卡；后面「③ 守护壳版本」两种目标通用，照旧渲染。
            if (_ctx.Target == GuardTarget.Desktop)
            {
                VersionPanel.Children.Add(BuildDesktopVersionCard());
            }
            else
            {

            // ① 运行中的 DSH + 版本策略
            var infoCard = MakeCard();
            var isp = Body(infoCard);
            isp.Children.Add(SimpleText("运行中的 DSH", 13, Color.FromRgb(0x5A, 0xC8, 0xFA), true));
            // 当前版本放最上面并标绿 —— 这是"现在真正在跑的那个版本"，其余行都只是参考信息
            // 四行，照定的口径来：
            //   当前版本（永远绿色）-> 最新版本（一致灰、不一致蓝）-> 发布时间 -> 状态（一致绿、不一致淡蓝）
            string pinNow = VersionMemory.Pin.Length > 0 ? VersionMemory.Pin : _currentDshVersion;
            string latestNow = info?.Latest ?? "";
            bool sameAsLatest = latestNow.Length > 0 && string.Equals(latestNow, pinNow, StringComparison.OrdinalIgnoreCase);

            Row(isp, "当前版本", pinNow, Color.FromRgb(0x34, 0xC7, 0x59),
                tip: "守护壳固定使用的版本 —— 下次「一键启动引擎」用的就是它");

            // 发布时间并进这一行的括号里，不再单独占一行
            string latestText = info?.Latest ?? "查询失败";
            if (info?.Published != null && info.Published.Length > 0) latestText += $"（发布 {info.Published}）";
            Row(isp, "最新版本", latestText,
                (info?.Latest == null || sameAsLatest)
                    ? Color.FromRgb(0x8E, 0x8E, 0x93) : Color.FromRgb(0x5A, 0xC8, 0xFA),
                tip: sameAsLatest ? "下载来源上的最新版本，与你当前固定的版本一致" : "下载来源上有别的版本（不是当前固定的这个）");

            Row(isp, "状态", info?.Latest == null
                    ? "暂无法核对（可能离线）"
                    : sameAsLatest ? "✅ 已是最新" : $"已手动固定 {pinNow} 版本",
                (info?.Latest == null || sameAsLatest)
                    ? (info?.Latest == null ? Color.FromRgb(0x8E, 0x8E, 0x93) : Color.FromRgb(0x34, 0xC7, 0x59))
                    : Color.FromRgb(0x5A, 0xC8, 0xFA),
                tip: sameAsLatest
                    ? "当前固定的版本就是下载来源上的最新版"
                    : "没有跟着最新版走：引擎按固定的这个版本启动（想跟最新版可在下面改策略）");



            if (VersionMemory.PreviousPin.Length > 0)
                Row(isp, "上一长期版本", VersionMemory.PreviousPin);
            if (VersionMemory.ConsecutiveErrors > 0)
                // 正文只说次数：LastErrorReason 是引擎输出的原始英文行（英文原始异常文本），摆在界面上看不懂；
                // 技术细节按既定规矩收进悬停 —— 原文一行不失，排查能力不受影响。
                Row(isp, "连续异常", $"{VersionMemory.ConsecutiveErrors} 次",
                    Color.FromRgb(0xFF, 0x9F, 0x0A),
                    tip: "最近一次：\n" + VersionMemory.LastErrorReason);
            Row(isp, "下载来源", Registries.Label(_settings.Registry),
                tip: "点这一行可以切换下载来源。\n当前地址：" + Registries.Current);
            // 这一行只留中性结论：info.Error 是 VersionInfo 里 ex.Message 的原文（英文原始异常文本），
            //   摆在界面上用户看不懂 —— 全文由 RefreshVersionAsync 那条 NoteDiagnosis 落盘，悬停只给去处。
            //   （不再 Shorten 它上屏：同一行里塞半截英文，比不写更糟。）
            if (info?.Error != null)
                Row(isp, "查询失败", "暂时无法从下载来源获取",
                    Color.FromRgb(0xFF, 0x9F, 0x0A),
                    tip: LogPromise("详细原因已记入日志，可在「日志」页查看。"));

            // 「下载来源」做成可点的切换项：点一下在社区镜像 / 官方源之间切换（原先的「打开下载来源」按钮已撤掉）
            var sourceRow = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 8, 0, 0),
                Cursor = Cursors.Hand,
                ToolTip = "点一下切换下载来源（当前：" + Registries.Label(_settings.Registry) + "）\n地址：" + Registries.Current
            };
            DSHGuard.Unified.DshWidgets.BindToken(sourceRow, Border.BackgroundProperty, "Brush.Surface.Input", DSHGuard.Unified.DshWidgets.FieldBg);
            DSHGuard.Unified.DshWidgets.BindToken(sourceRow, Border.BorderBrushProperty, "Brush.Border.Default", DSHGuard.Unified.DshWidgets.Border);
            var sourceInner = new StackPanel { Orientation = Orientation.Horizontal };
            sourceInner.Children.Add(new TextBlock
            {
                Text = "\uE8AB",                      // MDL2：切换箭头
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0xC8, 0xFA))
            });
            sourceInner.Children.Add(new TextBlock
            {
                Text = "切换下载来源：当前 " + Registries.Label(_settings.Registry),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF7))
            });
            sourceRow.Child = sourceInner;
            sourceRow.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                try
                {
                    _settings.Registry = Registries.Toggle(_settings.Registry);
                    _settings.Save();
                    Registries.Configure(_settings.Registry);
                    // 写盘失败就不能只说"已切换"：重启后会回到原来的下载来源
                    var registryOutcome = SettingsOutcome("下载来源已切换为 " + Registries.Label(_settings.Registry));
                    AddEvent(registryOutcome.Text, registryOutcome.Kind);
                    RenderVersionView();
                    _ = RefreshVersionAsync();      // 换源后重新查一次最新版
                }
                catch (Exception ex) { Logger.LogError("ToggleRegistry", ex); }
            };
            var srcHost = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 0) };
            srcHost.Children.Add(sourceRow);
            isp.Children.Add(srcHost);

            // 与「当前版本」直接相关的操作就近放在这张卡里
            var infoBtns = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };

            var check = MiniButton("检查更新", "#34C759");
            check.ToolTip = "去下载来源看看有没有新版";
            check.Click += CheckUpdate_Click;
            infoBtns.Children.Add(check);

            if (VersionMemory.PendingUpdate)
            {
                var cancel = MiniButton("取消本次升级", "#FF9F0A");
                cancel.Margin = new Thickness(8, 0, 0, 0);
                cancel.ToolTip = "撤回刚才的「检查更新」，继续用当前版本";
                cancel.Click += CancelUpdate_Click;
                infoBtns.Children.Add(cancel);
            }
            isp.Children.Add(infoBtns);
            VersionPanel.Children.Add(infoCard);

            // ② 版本记忆：策略 + 版本筹码 + 运行履历（原「手动固定版本」「版本记忆」「操作」三块合并）
            var memCard = MakeCard(12);
            var msp = Body(memCard);
            msp.Children.Add(SimpleText("版本记忆", 13, Color.FromRgb(0x5A, 0xC8, 0xFA), true));
            // 只保留两条记录：当前版本与上一长期版本，并提供互相切换
            void VersionRow(string label, string version, bool isCurrent)
            {
                if (version.Length == 0) return;
                var rec = VersionMemory.History.FirstOrDefault(r => r.Version == version);
                var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var labelText = new TextBlock
                {
                    Text = label,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93))
                };
                g.Children.Add(labelText);

                var detail = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                detail.Children.Add(new TextBlock
                {
                    Text = "DSH " + version,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(isCurrent
                        ? Color.FromRgb(0x34, 0xC7, 0x59) : Color.FromRgb(0xF5, 0xF5, 0xF7))
                });
                string stats = rec == null
                    ? "（这次运行开始记录）"
                    : $"启动 {rec.Launches} 次 · 累计运行 {FormatSpan(rec.RunsSeconds)}";
                detail.Children.Add(new TextBlock
                {
                    Text = stats,
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93))
                });
                Grid.SetColumn(detail, 1);
                g.Children.Add(detail);

                if (isCurrent)
                {
                    var usingNow = new TextBlock
                    {
                        Text = "使用中",
                        FontSize = 11,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(10, 0, 2, 0),
                        Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59))
                    };
                    Grid.SetColumn(usingNow, 2);
                    g.Children.Add(usingNow);
                }
                else
                {
                    var swap = MiniButton("切换到它", "#FF9F0A");
                    swap.Tag = version;
                    swap.ToolTip = $"改用 DSH {version} 启动（下次启动生效）";
                    swap.Click += RollbackRow_Click;
                    Grid.SetColumn(swap, 2);
                    g.Children.Add(swap);
                }
                msp.Children.Add(g);
            }

            // 这里说的是"守护壳下次启动会用的那个版本"（版本记忆里的固定项），与上面"正在跑的版本"不同，
            // 所以换个不会混淆的名字 —— 现场就是两张卡都叫"当前版本"把人看懵的。
            VersionRow("当前版本", VersionMemory.Pin.Length > 0 ? VersionMemory.Pin : _currentDshVersion, true);
            if (VersionMemory.PreviousPin.Length > 0)
                VersionRow("上一长期版本", VersionMemory.PreviousPin, false);

            // 两种策略的双向开关：按钮显示"另一种策略"，配色跟随按钮文字
            // （跟随最新版=蓝 #007AFF、自动管理=绿 #34C759），点一下即切换并在下方即时反映
            var memBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            bool followingLatest = VersionMemory.Pin.Length == 0;
            var follow = MiniButton(followingLatest ? "自动管理" : "跟随最新版",
                followingLatest ? "#34C759" : "#007AFF");
            if (followingLatest)
            {
                follow.ToolTip = "改回自动管理：把现在跑着的这个版本固定下来，升级或回退时才自动换";
                follow.Click += (_, _) =>
                {
                    string v = _currentDshVersion.Length > 0 ? _currentDshVersion : VersionMemory.Pin;
                    VersionMemory.PinAuto(v);
                    // 同上：把成功文案交给口径助手，失败时换成"没存上"的事实
                    var autoOutcome = VersionMemoryOutcome($"已改为自动管理（固定 {VersionMemory.Pin}）");
                    AddEvent(autoOutcome.Text, autoOutcome.Kind);
                    UpdateVersionCard();
                    RenderVersionView();
                };
            }
            else
            {
                follow.ToolTip = "跟随最新版：以后每次启动都联网取最新版本（相当于不固定版本）";
                follow.Click += FollowLatest_Click;
            }
            memBtns.Children.Add(follow);
            msp.Children.Add(memBtns);
            VersionPanel.Children.Add(memCard);
            }   // ← 结束"非桌面版"分支（Web 引擎的 ①② 两张卡）

            // ③ 守护壳**自身**的版本检测
            //   位置放在最后，理由：本页前两张卡（「运行中的 DSH」「版本记忆」）说的都是**引擎**用哪个版本，
            //   而这张说的是**本程序自己**有没有新版本 —— 两件事。摆在最后并单独起一个一眼可辨的标题，
            //   才不至于被读成"引擎的又一个版本位"；也不与既有那张引擎卡混在一起（用户明确要求分开）。
            var shellCard = MakeCard(12);
            var shp = Body(shellCard);
            shp.Children.Add(SimpleText("守护壳版本", 13, Color.FromRgb(0x5A, 0xC8, 0xFA), true));

            // 三态如实分开（见 GuardUpdateVerdict 的注释）：
            //   正在查 ⇒ 「正在检查…」；没查过 ⇒ 「尚未检查」（不下任何结论）；
            //   查成了 ⇒ 远端版本号；没问成 ⇒ 「暂时无法确定」。
            //   注意：这里**绝不**把"没问成"写进「已是最新」那一档 —— 那是谎报。
            string shellLatest = _guardUpdateBusy
                ? "正在检查…"
                : !_guardUpdateChecked
                    ? "尚未检查"
                    : _guardUpdateVerdict == GuardUpdateVerdict.Unknown
                        ? "暂时无法确定"
                        : (_guardRemoteVersion.Length > 0 ? _guardRemoteVersion : "暂时无法确定");

            Row(shp, "当前版本", GuardVersion.Version, Color.FromRgb(0x34, 0xC7, 0x59),
                tip: "本程序自身的版本号。与上面「运行中的 DSH」不是同一个：那是引擎的版本。");

            Row(shp, "最新版本", shellLatest,
                _guardUpdateVerdict == GuardUpdateVerdict.NewerAvailable
                    ? Color.FromRgb(0x5A, 0xC8, 0xFA)
                    : Color.FromRgb(0x8E, 0x8E, 0x93),
                tip: !_guardUpdateChecked
                    ? "点下方「检查更新」联网核对一次"
                    : _guardUpdateVerdict == GuardUpdateVerdict.Unknown
                        ? LogPromise("这次没能从发行版页面取到版本号，详细原因已记入日志。")
                        : "从本程序的发行版页面读到的版本号");

            // 状态行：先给"尚未检查"这一档兜底，再按实际情况覆盖 ——
            // 刻意不写成 if/else 链尾接 switch 的形态（那种写法下"变量是否已赋值"要交给
            // 编译器做可达性推理，本单禁 build、验不了，不如写成一眼可证的形态）。
            string shellState = "尚未检查";
            Color shellStateColor = Color.FromRgb(0x8E, 0x8E, 0x93);
            string? shellStateTip = null;
            if (_guardUpdateBusy)
            {
                shellState = "正在检查…";
            }
            else if (_guardUpdateChecked)
            {
                if (_guardUpdateVerdict == GuardUpdateVerdict.UpToDate)
                {
                    shellState = "已是最新";
                    shellStateColor = Color.FromRgb(0x34, 0xC7, 0x59);
                }
                else if (_guardUpdateVerdict == GuardUpdateVerdict.NewerAvailable)
                {
                    shellState = "有新版本可用";
                    shellStateColor = Color.FromRgb(0x5A, 0xC8, 0xFA);
                }
                else
                {
                    // 没问成 / 没得比：只陈述"这次没能确定"，并给去处（原文落在日志里）。
                    // 绝不弹错误框、绝不写成"已是最新"。
                    shellState = "暂时无法确定";
                    shellStateColor = Color.FromRgb(0xFF, 0x9F, 0x0A);
                    shellStateTip = LogPromise("详细原因已记入日志，可在「日志」页查看。");
                }
            }
            Row(shp, "状态", shellState, shellStateColor, tip: shellStateTip);
            if (_guardUpdateVerdict == GuardUpdateVerdict.NewerAvailable && _guardRemoteHotPatch)
                Row(shp, "更新方式", "局内热更新（免向导自动重启完成）", Color.FromRgb(0x34, 0xC7, 0x59),
                    tip: "已检测到便携热更包：点「立即更新」后将在后台替换并自动重启，无需安装向导");

            // 容器刻意用 WrapPanel、每颗按钮统一 8px 左间距 —— 这正是"发布页面不会被「立即更新」盖住"的**机制**：
            //   用户明确要求过这一条。卡片窄到摆不下三颗时，WrapPanel 会把溢出的那颗**整颗换到下一行**，
            //   而不是让它们互相叠压（Grid / 固定宽度 Canvas 才会叠）；间距统一由 Margin 给，
            //   不靠"谁先加进来"决定位置，因此三颗都看得见、都点得到。
            //   顺序＝检查更新 → 发布页面 → 立即更新：「以后要更新」这一支永远紧挨着检查结果，
            //   而「立即更新」只在真有新版时出现（见下），出现时也在最右/最下一行。
            var shellBtns = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };

            var shellCheck = MiniButton("检查更新", "#34C759");
            shellCheck.ToolTip = "联网核对本程序有没有新版本";
            shellCheck.Click += GuardCheckUpdate_Click;
            shellBtns.Children.Add(shellCheck);

            // 「发布页面」：直通发行版列表，看看每一版都改了什么。
            // 常态蓝用 #0A84FF（就是本文件类尾 <c>GuardUpdateProgressWindow.ReleasesIdleColor</c> 记的那支
            // 「发布页面常态蓝」，与更新进度窗那颗同名按钮**同一个色**）——
            // 刻意**不用**下面「立即更新」的 #007AFF：两颗紧挨着摆，同色会让人分不清哪颗是"就地更新"、
            // 哪颗只是"去看看"；同名的两颗「发布页面」（版本卡 / 更新进度窗）保持同色，反而是可预期的一致性。
            // 界面上一律不出现网址 —— 地址只留在代码里，由 OpenExternalLink 过白名单后交给系统浏览器。
            var shellReleases = MiniButton("发布页面", "#0A84FF");
            shellReleases.Margin = new Thickness(8, 0, 0, 0);
            shellReleases.ToolTip = "打开发行版页面，可以看看每一版都改了什么";
            shellReleases.Click += (_, _) =>
            {
                // 界面上一律不出现网址：地址只留在代码里，由 OpenExternalLink 过白名单后交给系统浏览器。
                // 用块体（而不是表达式体）与同文件其余链接入口的写法一致，读起来也是"点了就做一件事"。
                OpenExternalLink(PluginSource.GuardReleasesPageUrl(), "守护壳版本卡发布页面入口");
            };
            shellBtns.Children.Add(shellReleases);

            // 2026-10-25（2.2.5）：「选择版本」回滚下拉 —— 与插件页"选择版本…"、桌面版版本卡同一套交互
            // （懒加载 / (当前)(最新)[预发布] 标记 / 选中确认）。数据源是本程序自己的 GitHub 发行版列表
            // （PluginSource.FetchGuardReleasesAsync），只列带安装包附件的条目。
            {
                var shellVersionCombo = new ComboBox
                {
                    Width = 132,
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Style = (Style)FindResource("SlimCombo"),
                    Tag = new GuardVersionComboState(),
                    ToolTip = "选一个版本把本程序安装/回退过去（含旧版本，用于回退）"
                };
                shellVersionCombo.Items.Add(new ComboBoxItem
                {
                    // (_08 P1) 占位项保持可选中（Tag=null ⇒ SelectionChanged no-op）：
                    //   加载后要把选中停在它身上，禁用项的编程选中行为不可靠。
                    Content = "选择版本…",
                    Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93))
                });
                shellVersionCombo.SelectedIndex = 0;
                shellVersionCombo.DropDownOpened += GuardVersionCombo_DropDownOpened;
                shellBtns.Children.Add(shellVersionCombo);
            }

            // 更新入口只在真有新版本时出现：没有可更新的东西就不摆一颗点了没用的按钮。
            // 界面上一律不出现网址 —— 地址只留在代码里。
            //
            // 语义（2026-09-20 改）：这颗按钮**不再是"去别处下载"**，而是**就地更新** ——
            // 点一下就在本程序里下好、校验、退出并交给安装程序。地址取不到或下载失败时，
            // 它自己会退回"打开下载页"那条老路（那条路是保底，绝不能丢）。
            if (_guardUpdateVerdict == GuardUpdateVerdict.NewerAvailable)
            {
                var shellGet = MiniButton("立即更新", "#007AFF");
                shellGet.Margin = new Thickness(8, 0, 0, 0);
                shellGet.ToolTip = _guardRemoteHotPatch
                    ? "在本程序内下载热更新包并原地替换重启（免安装向导，引擎不受影响）"
                    : "在本程序内下载并安装新版本（过程中会退出本程序，引擎不受影响）";
                shellGet.Click += GuardUpdateNow_Click;
                shellBtns.Children.Add(shellGet);
            }
            shp.Children.Add(shellBtns);

            VersionPanel.Children.Add(shellCard);

            ApplyThemeSoon();   // 新卡片要补刷主题

            ApplyBatchToolbarVisibility();   // 顶部这一行谁显谁隐：唯一一份规则
            UpdateBatchBar();   // 刷新勾选计数与显隐（末尾同样会同步一次外层显隐）
        }
        catch (Exception ex) { Logger.LogError("RenderVersionView", ex); }
    }
}
