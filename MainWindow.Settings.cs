using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

using System.Windows.Controls;

namespace DSHGuard;

public partial class MainWindow : Window
{
    private void AutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _hydratingSettings) return;
        _settings.AutoStart = AutoStartToggle.IsChecked == true;
        _settings.Save();
        RegistryHelper.SetAutoStart(_settings.AutoStart, GetExePath());
        // 先取结果再报：设置没写进盘时，重启后这个开关会回到原样
        var autoStartOutcome = SettingsOutcome(_settings.AutoStart ? "设置：已开启开机自启" : "设置：已关闭开机自启");
        AddEvent(autoStartOutcome.Text, autoStartOutcome.Kind);
    }

    private void AutoBrowse_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _hydratingSettings) return;
        _settings.AutoBrowseOnReady = AutoBrowseToggle.IsChecked == true;
        _settings.Save();
        // 同上：没写进盘就不能只说"已开启/已关闭"
        var autoBrowseOutcome = SettingsOutcome(_settings.AutoBrowseOnReady ? "设置：引擎就绪后自动打开浏览器" : "设置：已关闭自动打开浏览器");
        AddEvent(autoBrowseOutcome.Text, autoBrowseOutcome.Kind);
    }

    /// <summary>毛玻璃开关：立刻生效（不用重启），老机器关掉更跟手。</summary>
    private void Acrylic_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _hydratingSettings) return;
        try
        {
            _settings.AcrylicEnabled = AcrylicToggle.IsChecked == true;
            _settings.Save();
            // 这一个开关的两条原有事件各自的分档（不支持毛玻璃=Warn / 关闭=Info）保持不变，
            // 写盘失败另补一条：重启后开关会回到原样，不能让上面那句话独自成立。
            bool acrylicSaved = !_settings.LastSaveFailed;

            if (_settings.AcrylicEnabled)
            {
                var t = ThemeManager.Tint;
                _acrylicOn = BlurHelper.EnableAcrylic(this, t.alpha, t.r, t.g, t.b, dark: ThemeManager.IsDark);
                ForceRecompose("开毛玻璃");
                if (_acrylicOn)
                {
                    BlurHelper.ApplyRoundedRegion(this);
                    t = ThemeManager.Tint;
                    BlurHelper.SetTint(this, t.alpha, t.r, t.g, t.b);
                }
                AddEvent(_acrylicOn ? "设置：已开启毛玻璃背景" : "设置：这台机器不支持毛玻璃，保持纯色背景", EventKind.Warn);
            }
            else
            {
                BlurHelper.DisableAcrylic(this, dark: ThemeManager.IsDark);
            ForceRecompose("关毛玻璃");
                _acrylicOn = false;
                AddEvent("设置：已关闭毛玻璃背景（纯色，更流畅）");
            }
            if (!acrylicSaved) AddEvent(SettingsFailText, EventKind.Warn);
            ApplyTheme(ThemeManager.IsDark);
        }
        catch (Exception ex) { Logger.LogError("Acrylic_Changed", ex); }
    }

    private void SettingsButton_Click(object sender, MouseButtonEventArgs e)
    {
        // 从其他页面点「设置」时回到「常规」；已在设置页时保持当前二级标签。
        if (_currentView != GuardView.Settings) _settingsTab = SettingsTab.General;
        ShowView(GuardView.Settings);
        Logger.Log("打开设置视图");
    }

    private void PortSetting_Click(object sender, MouseButtonEventArgs e)
    {
        ShowView(GuardView.Settings);
        PortInput.Focus();
        PortInput.SelectAll();
        Logger.Log("打开端口设置");
    }

    private void StatusButton_Click(object sender, MouseButtonEventArgs e) => ShowView(GuardView.Status);

    private void SnapshotButton_Click(object sender, MouseButtonEventArgs e) => ShowView(GuardView.Snapshots);

    /// <summary>生态趋势导航项。抓取不在这里发起：ShowView 的换页动作 switch 里按需惰性触发（见 MainWindow.Console.cs）。</summary>
    private void TrendsButton_Click(object sender, MouseButtonEventArgs e) => ShowView(GuardView.Trends);

    // ═══ 侧边菜单事件 ═══
    private void MenuBtn_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is Border b && !ReferenceEquals(b, _currentNavBorder))
            // 夜间用白色浮层、日间用黑色浮层；固定用白色在浅色底上没有可见反馈。
            b.Background = new SolidColorBrush(ThemeManager.IsDark
                ? Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x1E, 0x00, 0x00, 0x00));
    }

    private void MenuBtn_MouseLeave(object sender, MouseEventArgs e)
    {
        // 选中的导航项保持高亮，其余恢复透明。
        if (sender is Border b && !ReferenceEquals(b, _currentNavBorder))
            b.Background = Brushes.Transparent;
    }

    /// <summary>导航「说明」：打开应用内说明页。</summary>
    private void AboutButton_Click(object sender, MouseButtonEventArgs e) => ShowView(GuardView.About);

    private void ExitUIButton_Click(object sender, MouseButtonEventArgs e)
    {
        Logger.Log("退出UI");
        ExitGuardAsync();
    }

    // ═══ 端口设置 ═══
    private int _port = 3080;

    private void PortInput_LostFocus(object sender, RoutedEventArgs e)
    {
        ApplyPort();
    }

    private void PortInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyPort();
            e.Handled = true;
        }
    }

    private void ApplyPort()
    {
        if (int.TryParse(PortInput.Text.Trim(), out int port) && port > 0 && port <= 65535)
        {
            if (_port != port)
            {
                int old = _port;
                _settings.Port = port;
                _settings.Save();

                // 引擎在跑（或正在起）时只写进设置、不改当前观测端口：否则状态计时器会以为
                // "引擎没了"（误记一次异常退出）、「终止引擎」会打错端口变成假成功、下次启动还会
                // 在端口不一致的情况下再拉起一个引擎。新端口在下次启动时生效。
                bool busy = _isRunning || _isStarting || NetworkHelper.IsPortListening(_port);
                if (busy)
                {
                    // 端口本身是运行中改的（重启后才生效），但"写没写进设置"仍要如实说
                    var portBusyOutcome = SettingsOutcome($"设置：端口 {old} → {port}（引擎运行中，重启后生效）");
                    AddEvent(portBusyOutcome.Text, portBusyOutcome.Kind);
                    Logger.Log($"端口已写入设置 {port}（运行中，暂不改观测端口 {old}）");
                    return;
                }

                _port = port;
                Logger.Log($"端口已更改为 {port}");
                PortText.Text = $"http://127.0.0.1:{port}";
                var portOutcome = SettingsOutcome($"设置：端口 {old} → {port}");
                AddEvent(portOutcome.Text, portOutcome.Kind);
            }
        }
        else
        {
            PortInput.Text = _port.ToString();
        }
    }

    // ═══ 高级设置 ═══
    private void Registry_LostFocus(object sender, RoutedEventArgs e) => ApplyRegistry();
    private void Registry_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyRegistry(); e.Handled = true; }
    }

    private void RegistryDesktop_LostFocus(object sender, RoutedEventArgs e) => ApplyRegistryDesktop();
    private void RegistryDesktop_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyRegistryDesktop(); e.Handled = true; }
    }

    private void SnapshotKeep_LostFocus(object sender, RoutedEventArgs e) => ApplySnapshotKeep();
    private void SnapshotKeep_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplySnapshotKeep(); e.Handled = true; }
    }

    private void SnapshotKeepDesktop_LostFocus(object sender, RoutedEventArgs e) => ApplySnapshotKeepDesktop();
    private void SnapshotKeepDesktop_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplySnapshotKeepDesktop(); e.Handled = true; }
    }

    private void ApplyRegistry()
    {
        string value = (RegistryBox?.Text ?? "").Trim();
        if (_settings.Registry != value)
        {
            _settings.Registry = value;
            _settings.Save();
            var outcome = SettingsOutcome($"设置：Web 版镜像源 → {(string.IsNullOrEmpty(value) ? "社区镜像" : value)}");
            AddEvent(outcome.Text, outcome.Kind);
            Logger.Log($"Registry = {value}");
        }
    }

    private void ApplyRegistryDesktop()
    {
        string value = (RegistryDesktopBox?.Text ?? "").Trim();
        if (_settings.RegistryDesktop != value)
        {
            _settings.RegistryDesktop = value;
            _settings.Save();
            var outcome = SettingsOutcome($"设置：桌面版镜像源 → {(string.IsNullOrEmpty(value) ? "跟随 Web 版" : value)}");
            AddEvent(outcome.Text, outcome.Kind);
            Logger.Log($"RegistryDesktop = {value}");
        }
    }

    /// <summary>
    /// 2.3.1：GitHub 加速开关（开 = 连不上时自动换备用线路；关 = 只走直连）。
    ///
    /// <para>
    /// 与「开机自启 / 毛玻璃背景」同一套交互（iOS 开关），不再做成三档循环 —— 用户原话
    /// 「就做成上面两项的开关一样就行，开或者不开」。三档里那两档要他先理解"直连是什么"才选得动，
    /// 而这行真正要回答的只有一个问题：出问题时要不要绕道。
    /// </para>
    /// <para>
    /// ⚠ 写盘失败必须如实报（<c>SettingsOutcome</c> 会把它变成失败事件）：本项决定的是
    /// "本程序能不能取到 GitHub 数据"，说"已开启"却没落盘，用户重启后会发现更新又用不了了，
    /// 而界面没有任何一句提这件事。
    /// </para>
    /// <para>
    /// ⚠ <c>_hydratingSettings</c> 护栏：灌设置时给开关赋 IsChecked 会触发本回调，
    /// 若不过闸就会在启动时白写一次盘、并在事件栏里凭空多出一条「已开启」。
    /// </para>
    /// </summary>
    private void GitHubMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_hydratingSettings) return;
        try
        {
            bool on = GitHubModeToggle.IsChecked == true;
            string mode = on
                ? (string.Equals(_settings.GitHubMode, "mirror", StringComparison.OrdinalIgnoreCase)
                    ? "mirror" : GitHubRoute.ToSetting(GitHubRoute.Mode.Auto))
                : GitHubRoute.ToSetting(GitHubRoute.Mode.Off);
            if (_settings.GitHubMode != mode)
            {
                _settings.GitHubMode = mode;
                _settings.Save();
                GitHubRoute.Configure(_settings.GitHubMode, _settings.GitHubCustomMirror);
                var outcome = SettingsOutcome(on ? "已开启 GitHub 加速" : "已关闭 GitHub 加速（只走直连）");
                AddEvent(outcome.Text, outcome.Kind);
                Logger.Log($"GitHubMode = {_settings.GitHubMode}");
            }
            // 轨道重画在 RefreshGitHubModeRow 里做（唯一一处）—— 点击与"进页面/切目标"共用同一条路径，
            //   两处各写一份就是两份会漂移的判据（本项目反复栽在这上面）。
            RefreshGitHubModeRow();
        }
        catch (Exception ex) { Logger.LogError("GitHubMode_Changed", ex); }
    }

    private bool _gitHubProbing;

    private void GitHubStrategyAuto_Click(object sender, MouseButtonEventArgs e)
        => SetGitHubStrategy("auto", "已切换 GitHub 加速策略为「智能自动」");

    private void GitHubStrategyMirror_Click(object sender, MouseButtonEventArgs e)
        => SetGitHubStrategy("mirror", "已切换 GitHub 加速策略为「镜像优先」");

    private void SetGitHubStrategy(string mode, string eventMsg)
    {
        try
        {
            if (_settings.GitHubMode != mode)
            {
                _settings.GitHubMode = mode;
                _settings.Save();
                GitHubRoute.Configure(_settings.GitHubMode, _settings.GitHubCustomMirror);
                var outcome = SettingsOutcome(eventMsg);
                AddEvent(outcome.Text, outcome.Kind);
                Logger.Log($"GitHubMode = {_settings.GitHubMode}");
            }
            RefreshGitHubModeRow();
        }
        catch (Exception ex) { Logger.LogError("SetGitHubStrategy", ex); }
    }

    private void GitHubCustomMirror_LostFocus(object sender, RoutedEventArgs e) => ApplyGitHubCustomMirror();

    private void GitHubCustomMirror_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyGitHubCustomMirror(); e.Handled = true; }
    }

    private void GitHubCustomMirrorClear_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (GitHubCustomMirrorBox != null) GitHubCustomMirrorBox.Text = "";
            ApplyGitHubCustomMirror();
        }
        catch (Exception ex) { Logger.LogError("GitHubCustomMirrorClear_Click", ex); }
    }

    private void ApplyGitHubCustomMirror()
    {
        try
        {
            string raw = (GitHubCustomMirrorBox?.Text ?? "").Trim();
            string norm = GitHubRoute.NormalizeCustomMirrorPrefix(raw);
            if (raw.Length > 0 && norm.Length == 0)
            {
                AddEvent("自定义 GitHub 镜像格式无效（需为公网 https:// 地址），已保留原配置", EventKind.Warn);
                if (GitHubCustomMirrorBox != null) GitHubCustomMirrorBox.Text = _settings.GitHubCustomMirror ?? "";
                return;
            }
            if (!string.Equals(_settings.GitHubCustomMirror, norm, StringComparison.Ordinal))
            {
                _settings.GitHubCustomMirror = norm;
                _settings.Save();
                GitHubRoute.Configure(_settings.GitHubMode, _settings.GitHubCustomMirror);
                GitApiCache.Clear();
                var outcome = SettingsOutcome(norm.Length == 0
                    ? "已恢复使用内置 GitHub 多节点镜像池"
                    : $"已保存自定义 GitHub 镜像：{norm}");
                AddEvent(outcome.Text, outcome.Kind);
                Logger.Log($"GitHubCustomMirror = {norm}");
            }
            RefreshGitHubModeRow();
        }
        catch (Exception ex) { Logger.LogError("ApplyGitHubCustomMirror", ex); }
    }

    private async void GitHubProbe_Click(object sender, MouseButtonEventArgs e)
    {
        if (_gitHubProbing) return;
        _gitHubProbing = true;
        try
        {
            if (GitHubProbeBtnText != null) GitHubProbeBtnText.Text = "测速中…";
            if (GitHubProbeResultText != null)
            {
                GitHubProbeResultText.Text = "正在并发探测 GitHub 直连与活跃镜像池（约 2-5 秒）…";
                GitHubProbeResultText.Visibility = Visibility.Visible;
            }
            var results = await GitHubRoute.ProbeRoutesAsync();
            var parts = new List<string>(results.Count);
            int okCount = 0;
            foreach (var r in results)
            {
                if (r.Ok) okCount++;
                parts.Add(r.Ok ? $"✅ {r.Name} ({r.LatencyMs}ms)" : $"❌ {r.Name} ({r.Detail})");
            }
            string summary = string.Join("  ·  ", parts);
            if (GitHubProbeResultText != null)
            {
                GitHubProbeResultText.Text = $"探测完成（{okCount}/{results.Count} 可用）：{summary}";
                GitHubProbeResultText.Visibility = Visibility.Visible;
            }
            Logger.NoteDiagnosis($"GitHub 线路诊断测速（{okCount}/{results.Count} 可用）：{summary}");
            AddEvent($"GitHub 线路测速完成：{okCount}/{results.Count} 条可用",
                okCount > 0 ? EventKind.Good : EventKind.Warn);
        }
        catch (Exception ex)
        {
            Logger.LogError("GitHubProbe_Click", ex);
            if (GitHubProbeResultText != null)
            {
                GitHubProbeResultText.Text = "测速未能完成，详情请查看日志。";
                GitHubProbeResultText.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            _gitHubProbing = false;
            if (GitHubProbeBtnText != null) GitHubProbeBtnText.Text = "诊断测速";
        }
    }

    /// <summary>
    /// 把开关状态刷成设置里的值（进页面 / 切目标时调）。
    ///
    /// <para>
    /// ⚠ 这里赋 <c>IsChecked</c> 会触发 <see cref="GitHubMode_Changed"/>，必须先用
    /// <c>_hydratingSettings</c> 把闸关上 —— 否则"刷界面"反过来又写一次盘，
    /// 且事件栏会多出一条用户根本没点过的「已开启」。
    /// </para>
    /// <para>
    /// 2.3.1 起**不再挂一行随状态变的说明文字**：开关本身就是那个说明（亮=开、灭=关），
    /// 再配一行文案只会出现"绿开关 + 关闭文案"这种自相矛盾的画面。要解释的话全在悬停里。
    /// </para>
    /// </summary>
    private void RefreshGitHubModeRow()
    {
        try
        {
            var mode = GitHubRoute.FromSetting(_settings.GitHubMode);
            bool on = mode != GitHubRoute.Mode.Off;
            if (GitHubModeToggle != null)
            {
                bool prev = _hydratingSettings;
                _hydratingSettings = true;
                try { GitHubModeToggle.IsChecked = on; }
                finally { _hydratingSettings = prev; }
                PaintSwitch(GitHubModeToggle, on);
            }
            if (GitHubAccelOptionsPanel != null)
                GitHubAccelOptionsPanel.Opacity = on ? 1.0 : 0.65;
            if (GitHubStrategyAutoBtn != null && GitHubStrategyMirrorBtn != null)
            {
                bool dark = ThemeManager.IsDark;
                var inactiveBg = dark ? Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1E, 0x00, 0x00, 0x00);
                var inactiveFg = dark ? Color.FromRgb(0xF5, 0xF5, 0xF7) : Color.FromRgb(0x1C, 0x1C, 0x1E);
                bool autoSel = mode == GitHubRoute.Mode.Auto;
                bool mirrorSel = mode == GitHubRoute.Mode.Mirror;
                GitHubStrategyAutoBtn.Background = new SolidColorBrush(autoSel && on ? Color.FromRgb(0x00, 0x7A, 0xFF) : inactiveBg);
                GitHubStrategyMirrorBtn.Background = new SolidColorBrush(mirrorSel && on ? Color.FromRgb(0x00, 0x7A, 0xFF) : inactiveBg);
                if (GitHubStrategyAutoText != null)
                    GitHubStrategyAutoText.Foreground = new SolidColorBrush(autoSel && on ? Colors.White : inactiveFg);
                if (GitHubStrategyMirrorText != null)
                    GitHubStrategyMirrorText.Foreground = new SolidColorBrush(mirrorSel && on ? Colors.White : inactiveFg);
            }
            if (GitHubCustomMirrorBox != null && !GitHubCustomMirrorBox.IsKeyboardFocusWithin)
                GitHubCustomMirrorBox.Text = _settings.GitHubCustomMirror ?? "";
        }
        catch (Exception ex) { Logger.LogError("RefreshGitHubModeRow", ex); }
    }

    private void ApplySnapshotKeep()
    {
        if (int.TryParse(SnapshotKeepBox?.Text?.Trim(), out int value) && value >= 1 && value <= 100)
        {
            if (_settings.AutoSnapshotKeep != value)
            {
                _settings.AutoSnapshotKeep = value;
                _settings.Save();
                var outcome = SettingsOutcome($"设置：Web 版快照保留 → {value} 份");
                AddEvent(outcome.Text, outcome.Kind);
                Logger.Log($"AutoSnapshotKeep = {value}");
            }
        }
        else
        {
            if (SnapshotKeepBox != null) SnapshotKeepBox.Text = _settings.AutoSnapshotKeep.ToString();
        }
    }

    private void ApplySnapshotKeepDesktop()
    {
        if (int.TryParse(SnapshotKeepDesktopBox?.Text?.Trim(), out int value) && value >= 0 && value <= 100)
        {
            if (_settings.AutoSnapshotKeepDesktop != value)
            {
                _settings.AutoSnapshotKeepDesktop = value;
                _settings.Save();
                var outcome = SettingsOutcome($"设置：桌面版快照保留 → {(value == 0 ? "跟随 Web 版" : $"{value} 份")}");
                AddEvent(outcome.Text, outcome.Kind);
                Logger.Log($"AutoSnapshotKeepDesktop = {value}");
            }
        }
        else
        {
            if (SnapshotKeepDesktopBox != null) SnapshotKeepDesktopBox.Text = _settings.AutoSnapshotKeepDesktop.ToString();
        }
    }

    private void OpenBrowser_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            // 2.1.0：桌面版目标下这颗「打开桌面版」不是开浏览器，而是把桌面版唤起来
            if (_ctx.Target == GuardTarget.Desktop) { LaunchDesktopApp(); return; }
            // 引擎在跑：走完整流程（等到页面非 404 再开），不要直接下发一个可能还是 404 的地址给浏览器
            if (NetworkHelper.IsPortListening(_port))
            {
                _ = OpenEnginePageAsync();
                return;
            }
            // 引擎没在跑：只能尽力打开（历史地址或首页），失败会记日志
            string url = _readyUrl.Length > 0 ? _readyUrl : $"http://127.0.0.1:{_port}/";
            NetworkHelper.OpenBrowser(url);
        }
        catch (Exception ex) { Logger.LogError("OpenBrowser", ex); }
    }


    // ═══ 日间 / 夜间模式 ═══

    /// <summary>切换日间/夜间模式。</summary>
    private void ThemeToggle_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            ApplyTheme(!ThemeManager.IsDark, save: true, announce: true);
            e.Handled = true;
        }
        catch (Exception ex) { Logger.LogError("ThemeToggle_Click", ex); }
    }

    // ═══ 2.4.0：标题栏快捷入口 & 全局快捷键 ═══

    /// <summary>直达一级功能区「凭据中心」（Ctrl+7 或左侧导航调用；标题栏入口已按需求移除）。</summary>
    internal void OpenCredentialVault()
    {
        ShowView(GuardView.Credentials);
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        try
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;

            if (e.Key == Key.F)
            {
                if (_currentView == GuardView.Plugins && MarketSearchBox != null)
                {
                    MarketSearchBox.Focus();
                    MarketSearchBox.SelectAll();
                    e.Handled = true;
                }
                else if (_currentView == GuardView.Unified)
                {
                    FocusUnifiedSearchBox();
                    e.Handled = true;
                }
                else if (_currentView == GuardView.Credentials)
                {
                    FocusCredentialsSearchBox();
                    e.Handled = true;
                }
                return;
            }

            if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox)
                return;

            GuardView? jump = e.Key switch
            {
                Key.D1 or Key.NumPad1 => GuardView.Status,
                Key.D2 or Key.NumPad2 => GuardView.Snapshots,
                Key.D3 or Key.NumPad3 => GuardView.Trends,
                Key.D4 or Key.NumPad4 => GuardView.Usage,
                Key.D5 or Key.NumPad5 => GuardView.Plugins,
                Key.D6 or Key.NumPad6 => GuardView.Unified,
                Key.D7 or Key.NumPad7 => GuardView.Credentials,
                Key.D8 or Key.NumPad8 => GuardView.Settings,
                Key.D9 or Key.NumPad9 => GuardView.About,
                Key.D0 or Key.NumPad0 => GuardView.Usage,
                _ => null,
            };
            if (jump.HasValue)
            {
                ShowView(jump.Value);
                e.Handled = true;
            }
        }
        catch (Exception ex) { Logger.LogError("MainWindow_PreviewKeyDown", ex); }
    }

    /// <summary>
    /// 重写窗口根底色的三段渐变：毛玻璃开着用半透明（让系统材质透出来），关掉时换成不透明版本。
    /// 主题映射表只认半透明那组，所以这里每次刷主题都按当前状态重写一遍（幂等）。
    /// </summary>
    private void ApplyWindowBackdrop()
    {
        try
        {
            if (RootBorder?.Background is LinearGradientBrush lg && lg.GradientStops.Count >= 3)
            {
                var stops = ThemeManager.WindowStops(ThemeManager.IsDark, _acrylicOn);
                for (int i = 0; i < 3; i++) lg.GradientStops[i].Color = stops[i];
            }
            BlurHelper.SyncThemeChrome(this, ThemeManager.IsDark, maximized: _hasRestoreRect);
        }
        catch (Exception ex) { Logger.LogError("ApplyWindowBackdrop", ex); }
    }

    /// <summary>
    /// 开关轨道配色：只按「开 / 关 与 当前主题」给色，不参与颜色映射表。
    /// 模板里原来用颜色动画切换轨道色，动画时钟会一直挂在画刷上，而主题换色对"带动画的画刷"
    /// 是跳过的——三个开关因此在日间模式下仍是夜间深灰（现场 bug）。改成由代码直接给色。
    /// </summary>
    private void PaintSwitch(System.Windows.Controls.Primitives.ToggleButton? sw, bool? state = null)
    {
        try
        {
            if (sw == null) return;
            // 模板可能还没套用（先刷主题后布局的时序），先套上再取轨道，否则这一次设置会丢失
            if (sw.Template?.FindName("Track", sw) is not Border) sw.ApplyTemplate();
            if (sw.Template?.FindName("Track", sw) is not Border track) return;
            Color target = ThemeManager.SwitchColor(state ?? sw.IsChecked == true);
            Color from = (track.Background as SolidColorBrush)?.Color ?? target;
            var brush = new SolidColorBrush(target);
            track.Background = brush;
            if (from != target)
                // 基础色已经是目标色，过渡结束后自动回落（FillBehavior.Stop），不会把画刷钉住
                brush.BeginAnimation(SolidColorBrush.ColorProperty,
                    new ColorAnimation(from, target, TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop });
        }
        catch (Exception ex) { Logger.LogError("PaintSwitch", ex); }
    }

    /// <summary>
    /// 全部开关一起重上色（刷主题时调用）。
    ///
    /// <para>
    /// ⚠ 这份清单必须与 XAML 里所有 <c>Style="{StaticResource IosSwitch}"</c> 的控件**逐一对齐**：
    /// 开关轨道色不参与 <c>ThemeManager</c> 的映射表（模板上的颜色动画会把画刷钉住），
    /// 只靠这里逐个点名上色。漏掉一个的后果就是它停在模板初始色上 ——
    /// 现场 2026-10-30：新加的「GitHub 加速」开启时轨道是白的，旁边「毛玻璃背景」开启是绿的。
    /// 自检里有一条断言会把这份清单与 XAML 里的开关数量对比，漏一个当场红。
    /// </para>
    /// </summary>
    private void PaintAllSwitches()
    {
        PaintSwitch(AutoStartToggle);
        PaintSwitch(AutoBrowseToggle);
        PaintSwitch(AcrylicToggle);
        PaintSwitch(GitHubModeToggle);   // 2.3.1：GitHub 加速开关
    }

    private void Switch_Changed(object sender, RoutedEventArgs e) => PaintSwitch(sender as System.Windows.Controls.Primitives.ToggleButton);

    /// <summary>
    /// 自检用：<see cref="PaintAllSwitches"/> 点名上色的那些开关（按名字）。
    /// 与 XAML 里 <c>Style="{StaticResource IosSwitch}"</c> 的控件集合做对比 —— 漏一个就会有一枚开关
    /// 停在模板初始色上（现场：GitHub 加速开着却是白轨道）。
    /// </summary>
    internal List<string> PaintedSwitchNamesForTest() => new()
    {
        nameof(AutoStartToggle), nameof(AutoBrowseToggle), nameof(AcrylicToggle), nameof(GitHubModeToggle),
    };

    /// <summary>
    /// 自检用：点一下 GitHub 加速开关，回读"轨道颜色是否跟着变了"。
    ///
    /// <para>
    /// 这一条专抓一类真实缺陷（2026-10-30 现场）：IosSwitch 模板的 IsChecked 触发器**只动滑块、
    /// 不动轨道色**，轨道色全靠代码给。点击路径若没调 PaintSwitch，用户看到的就是
    /// "滑块滑过去了、轨道仍是旧色"，配上文案就成了"绿开关 + 关闭文案"的自相矛盾画面。
    /// 主题刷新路径（<see cref="PaintAllSwitches"/>）修不了它 —— 那条只在切主题/补刷时才跑。
    /// </para>
    /// <returns>翻转前颜色、翻转后颜色、翻转后是否为开。</returns>
    /// </summary>
    internal (string Before, string After, bool OnAfter) GitHubSwitchClickForTest()
    {
        var (before, beforeOn) = SwitchTrackForTest(nameof(GitHubModeToggle));

        // ⚠⚠ 必须把设置与策略原样还原，否则这条自检会**污染后面的用例**：
        //   它走的是真实点击路径 ⇒ GitHubMode_Changed 会把 GitHubMode 写进 settings.json 并把
        //   GitHubRoute.Current 切成 Off；随后同一次自检里 [803]/[804]（下载线路表）按 Off 算，
        //   线路表只剩直连一条，于是两条断言假红（现场 2026-10-30 就是这么挂的）。
        //   自检不许留下持久化副作用 —— 与"版本记忆重定向到临时目录"同一条纪律。
        string savedMode = _settings.GitHubMode;
        bool prev = _hydratingSettings;
        try
        {
            _hydratingSettings = false;            // 让 handler 真的走一遍（与用户点击同路径）
            GitHubModeToggle.IsChecked = !beforeOn;
            GitHubMode_Changed(GitHubModeToggle, new RoutedEventArgs());
            PumpDispatcherFrame(320);              // PaintSwitch 的颜色动画 180ms，泵够再回读
            var (after, on) = SwitchTrackForTest(nameof(GitHubModeToggle));
            return (before, after, on);
        }
        finally
        {
            // 还原：设置值、生效策略、开关状态、轨道色 —— 一样都不能漏
            _settings.GitHubMode = savedMode;
            _settings.Save();
            GitHubRoute.Configure(savedMode, _settings.GitHubCustomMirror);
            _hydratingSettings = true;
            try
            {
                if (GitHubModeToggle != null)
                {
                    GitHubModeToggle.IsChecked = beforeOn;
                    PaintSwitch(GitHubModeToggle, beforeOn);
                }
            }
            finally { _hydratingSettings = prev; }
        }
    }

    /// <summary>
    /// 自检用：某枚开关当前轨道的实际颜色与它的开/关状态（取不到模板时颜色为空串）。
    /// 返回状态是必须的 —— 判据要按"这枚开关自己现在是开还是关"去比，
    /// 一律拿绿色比会把**正常关闭**的开关判成"没上色"（第一版就这么写错了）。
    /// </summary>
    internal (string Color, bool Checked) SwitchTrackForTest(string name)
    {
        var sw = FindName(name) as System.Windows.Controls.Primitives.ToggleButton;
        if (sw == null) return ("", false);
        if (sw.Template?.FindName("Track", sw) is not Border) sw.ApplyTemplate();
        bool on = sw.IsChecked == true;
        return (sw.Template?.FindName("Track", sw) is Border tb && tb.Background is SolidColorBrush sb
            ? sb.Color.ToString() : "", on);
    }

    /// <summary>把界面刷成目标主题：视觉树换色 + 毛玻璃着色 + 图标 + 落盘。</summary>
    private void ApplyTheme(bool dark, bool save = false, bool announce = false)
    {
        try
        {
            ThemeManager.Apply((DependencyObject)Content, dark, _acrylicOn);
            // 打开中的非模态弹窗不在 Content 这棵树上（只设了 Owner），上面那趟从根遍历走不到它，即
            // 必须单独按新主题补刷一次，否则弹窗开着时切主题它保持旧配色（下次重开才对）。
            // 模态/伪模态窗未登记（它们开着时主窗点不动，用户点不到主题按钮），详见 GuardDialog。
            GuardDialog.ReskinNonModalOpen();
            // 同理，游离弹层（批量功能框）也不在这棵树上：它只设了 PlacementTarget、从没加进任何 Children 集合。
            // 它打开时靠 HookPopupTheme 的 Opened 钩子刷一次；开着的时候主题再变就得靠这份登记补刷
            // （弹层内容建一次长期复用，见 ThemeManager.RegisterOrphanPopup）。
            ThemeManager.ReskinOrphanPopups();
            ApplyWindowBackdrop();                      // 根底色跟着主题与毛玻璃状态一起换
            PaintAllSwitches();                         // 开关轨道色不参与映射表，单独上色
            UpdateSwitchUI(_ctx.Target);                // 2.0.0：全局切换开关的文字色按主题重取（映射表会把选中白字改灰）
            ButtonFx.Wire((DependencyObject)Content);   // 每次应用主题时一并把新出现的可点元素挂上动效（幂等）
            ApplyMascot();                              // 口头禅用自己的随机色，刷主题后重新盖上，避免被主题改灰
            ApplyGeminiNeonPalette(dark);               // 说明页 Gemini 霓虹渐变与光晕按日夜重配
            _loadingIdleBg = null;      // 底色由主题重新给，清掉上一主题记住的值
            ApplyLoadingPalette();

            // 毛玻璃着色同步切换：日间使用浅色，深色在浅色底上会发灰。
            if (_acrylicOn)
            {
                var (a, r, g, b) = ThemeManager.Tint;
                BlurHelper.SetTint(this, a, r, g, b);
        ForceRecompose("切主题");
            }
            // DWM 窗口装饰与圆角跟随日夜同步（4 种模式均需 SyncThemeChrome）
            BlurHelper.SyncThemeChrome(this, dark, maximized: _hasRestoreRect);

            // 图标：夜间显示月亮（点击切到日间），日间显示太阳。
            if (ThemeIcon != null) ThemeIcon.Text = dark ? "\uE708" : "\uE706";
            if (ThemeBtn != null)
                ThemeBtn.ToolTip = dark ? "切换日间模式" : "切换夜间模式";

            // 左上角头像随主题切换：夜间用浅色图、日间用深色图。
            // 两张图均为透明底；整块不透明底图无法与半透明窗口背景对齐，透明底可直接落在界面底色上。
            try
            {
                if (LogoImage != null)
                {
                    string file = dark ? "dsh-logo-dark.png" : "dsh-logo-light.png";
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    // 两张图都内嵌成 Resource，用 pack URI 取；不依赖部署目录里有没有 Assets 文件夹
                    bmp.UriSource = new Uri($"pack://application:,,,/Assets/{file}", UriKind.Absolute);
                    bmp.EndInit();
                    LogoImage.Source = bmp;
                }
            }
            catch (Exception ex) { Logger.LogError("ApplyTheme(logo)", ex); }

            if (save)
            {
                _settings.Theme = dark ? 0 : 1;
                _settings.Save();
                // 先取结果再报：主题没写进盘时，下次启动会回到原来的主题
                var themeOutcome = SettingsOutcome(dark ? "已切换到夜间模式" : "已切换到日间模式");
                AddEvent(themeOutcome.Text, themeOutcome.Kind);
            }
            ReRenderUsageIfThemeChanged(dark);
            _ = announce;
        }
        catch (Exception ex) { Logger.LogError("ApplyTheme", ex); }
    }

    /// <summary>动态新建的控件要补刷主题（切页/重渲染后调一次，合并到一次 Dispatcher 里）。</summary>
    private bool _themeQueued;
    internal void ApplyThemeSoon()
    {
        if (_themeQueued) return;
        _themeQueued = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _themeQueued = false;
            ApplyTheme(ThemeManager.IsDark);
        }), DispatcherPriority.Loaded);
    }

    private void ThemeBtn_MouseEnter(object sender, MouseEventArgs e)
    {
        try
        {
            if (ThemeBtn != null)
            {
                var brush = new SolidColorBrush(((SolidColorBrush)ThemeBtn.Background).Color);
                ThemeBtn.Background = brush;
                brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
                {
                    To = Color.FromRgb(0x5A, 0xC8, 0xFA), Duration = TimeSpan.FromMilliseconds(160)
                });
            }
            if (ThemeIcon != null)
            {
                ThemeIcon.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(80)));
                ThemeIcon.Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x2B, 0x3A));
                if (ThemeIcon.RenderTransform is ScaleTransform st)
                {
                    var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 };
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.25, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.25, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                }
            }
        }
        catch (Exception ex) { Logger.LogError("ThemeBtn_MouseEnter", ex); }
    }

    private void ThemeBtn_MouseLeave(object sender, MouseEventArgs e)
    {
        try
        {
            // 静息态为透明，与三个窗口键一致，悬停结束后回到透明。
            if (ThemeBtn != null)
            {
                var brush = new SolidColorBrush(((SolidColorBrush)ThemeBtn.Background).Color);
                ThemeBtn.Background = brush;
                brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
                {
                    To = Colors.Transparent, Duration = TimeSpan.FromMilliseconds(160)
                });
            }
            if (ThemeIcon != null)
            {
                ThemeIcon.Foreground = new SolidColorBrush(ThemeManager.IsDark ? Color.FromRgb(0xCF, 0xCF, 0xD6) : Color.FromRgb(0x3A, 0x3A, 0x3C));
                if (ThemeIcon.RenderTransform is ScaleTransform st)
                {
                    var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
                }
            }
        }
        catch (Exception ex) { Logger.LogError("ThemeBtn_MouseLeave", ex); }
    }

}
