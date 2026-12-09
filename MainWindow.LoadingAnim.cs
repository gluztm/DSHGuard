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
    /// 加载进度条的两态配色。日间不能沿用夜间的高饱和红与近白文字（浅底白字看不清），
    /// 故：日间 = 浅中性底 + 深色字 + 半透明填充/悬停红；夜间保持原样。
    /// </summary>
    private void ApplyLoadingPalette()
    {
        try
        {
            bool dark = ThemeManager.IsDark;
            if (LoadingButtonPanel != null && !_loadingHover)
            {
                _loadingIdleBg = new SolidColorBrush(dark
                    ? Color.FromRgb(0x3A, 0x3A, 0x3C) : Color.FromRgb(0xE3, 0xE4, 0xE9));
                LoadingButtonPanel.Background = _loadingIdleBg;
                LoadingButtonPanel.Opacity = 1.0;
            }
            if (LoadingFill != null)
                LoadingFill.Background = new SolidColorBrush(dark
                    ? Color.FromRgb(0x34, 0xC7, 0x59)                 // 夜间：实心绿
                    : Color.FromArgb(0x99, 0x34, 0xC7, 0x59));        // 日间：半透明绿，深字可读
            if (LoadingGloss != null)
                LoadingGloss.Visibility = dark ? Visibility.Visible : Visibility.Collapsed;
            if (LoadingText != null && !_loadingHover)
                LoadingText.Foreground = new SolidColorBrush(dark
                    ? Colors.White : Color.FromRgb(0x1C, 0x1C, 0x1E));
        }
        catch (Exception ex) { Logger.LogError("ApplyLoadingPalette", ex); }
    }

    private void LoadingBtn_MouseEnter(object sender, MouseEventArgs e)
    {
        // 悬停：铺红底并将填充条淡出，显示「停止加载」
        _loadingHover = true;
        bool dark = ThemeManager.IsDark;
        if (LoadingButtonPanel != null)
        {
            _loadingIdleBg ??= LoadingButtonPanel.Background;      // 记住当前主题下的静息底色
            LoadingButtonPanel.Background = new SolidColorBrush(dark
                ? Color.FromArgb(0xC0, 0xFF, 0x3B, 0x30)           // 夜间：高饱和红
                : Color.FromArgb(0x66, 0xFF, 0x3B, 0x30));         // 日间：柔和红，浅底上不刺眼
            LoadingButtonPanel.Opacity = dark ? 0.75 : 1.0;
        }
        if (LoadingFill != null) LoadingFill.Opacity = 0;
        if (LoadingText != null)
        {
            LoadingText.Text = "停止加载";
            LoadingText.Foreground = dark
                ? Brushes.White
                : new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
        }
    }

    private void LoadingBtn_MouseLeave(object sender, MouseEventArgs e)
    {
        // 离开：还原悬停前的底色（不能写死颜色：日间模式下那会让进度条变黑）
        _loadingHover = false;
        if (LoadingButtonPanel != null)
        {
            LoadingButtonPanel.Background = _loadingIdleBg ?? new SolidColorBrush(
                ThemeManager.IsDark ? Color.FromRgb(0x3A, 0x3A, 0x3C) : Color.FromRgb(0xE3, 0xE4, 0xE9));
            LoadingButtonPanel.Opacity = 1.0;
        }
        if (LoadingFill != null) LoadingFill.Opacity = 1;
        if (LoadingText != null)
        {
            LoadingText.Text = _loadingShown >= 1 ? $"正在加载... {_loadingShown:0}%" : "正在加载...";
            ApplyLoadingPalette();
        }
    }


    // ═══════════════════════════════════════════════════════════
    //  启动进度条：圆角裁剪 + 16ms 时间基准缓动 + 流光扫过
    //  · 目标值只前进不后退（阶段里程碑 / 等待时长的渐近映射，见 StartupProgress）；
    //  · 显示值按真实 dt 缓动逼近目标（τ≈100ms，单帧最多 12%，不会一帧跳到位）；
    //  · 即使引擎卡住不动，也按对数曲线慢慢爬到 99%；100% 只由完成信号给出。
    // ═══════════════════════════════════════════════════════════
    private const double LoadingEaseTauMs = 100;      // 缓动时间常数（毫秒）
    private const double LoadingMaxStepPerTick = 12;  // 单帧最大步进（%）
    private const double LoadingSnapGap = 0.4;        // 离目标这么近就直接贴上（消掉长尾）
    private DispatcherTimer? _loadingTimer;
    private readonly System.Diagnostics.Stopwatch _loadingClock = new();
    private double _loadingLastTickMs;
    private double _loadingClockOffset;   // 自检用：把时钟往未来拨，验证「卡住也在往上爬」
    private double _loadingTarget;
    private double _loadingShown;
    private bool _loadingActive;   // 正在加载（代码表运行中）
    private bool _loadingHover;    // 鼠标悬停（显示「停止加载」，进度条淡出）
    private Brush? _loadingIdleBg; // 悬停前的进度条底色（退出悬停时原样还原，避免写死颜色）

    private void LoadingButtonPanel_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyLoadingClip();

    /// <summary>把进度条与填充块裁成与容器一致的圆角，避免溢出方形边角。</summary>
    private void ApplyLoadingClip()
    {
        try
        {
            if (LoadingButtonPanel == null) return;
            double w = LoadingButtonPanel.ActualWidth, h = LoadingButtonPanel.ActualHeight;
            if (w <= 0 || h <= 0) return;

            double r = Math.Min(10, Math.Min(w, h) / 2);
            LoadingButtonPanel.Clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);

            if (LoadingFill != null)
            {
                double fw = LoadingFill.ActualWidth > 0 ? LoadingFill.ActualWidth : LoadingFill.Width;
                if (fw > 0)
                    LoadingFill.Clip = new RectangleGeometry(new Rect(0, 0, fw, h), r, r);
            }
        }
        catch (Exception ex) { Logger.LogError("ApplyLoadingClip", ex); }
    }

    private void StartLoadingAnimation()
    {
        try
        {
            bool first = !_loadingActive;
            _loadingActive = true;
            if (first)
            {
                _loadingClock.Restart();      // 时间基准只在「空闲 -> 加载」时归零，续接时不能倒回去
                _loadingLastTickMs = 0;
                _loadingClockOffset = 0;
            }
            if (_loadingTimer == null)
            {
                _loadingTimer = new DispatcherTimer(DispatcherPriority.Render)
                {
                    Interval = TimeSpan.FromMilliseconds(16)
                };
                _loadingTimer.Tick += LoadingTimer_Tick;
            }
            if (!_loadingTimer.IsEnabled) _loadingTimer.Start();
            StartGloss();
            ApplyLoadingClip();
        }
        catch (Exception ex) { Logger.LogError("StartLoadingAnimation", ex); }
    }

    private void StopLoadingAnimation(bool reset)
    {
        try
        {
            _loadingActive = false;
            _loadingTimer?.Stop();
            StopGloss();
            if (!reset) return;
            _loadingTarget = 0;
            _loadingShown = 0;
            _loadingClock.Reset();
            _loadingLastTickMs = 0;
            _loadingClockOffset = 0;
            if (LoadingFill != null) LoadingFill.Width = 0;
            ApplyLoadingClip();
        }
        catch (Exception ex) { Logger.LogError("StopLoadingAnimation", ex); }
    }

    /// <summary>加载动画的当前时刻（秒）。自检可把时钟往未来拨，验证长时间卡住时的蠕行。</summary>
    private double LoadingSeconds => _loadingClock.Elapsed.TotalSeconds + _loadingClockOffset;

    private void LoadingTimer_Tick(object? sender, EventArgs e)
    {
        try
        {
            double nowMs = LoadingSeconds * 1000.0;
            double dt = Math.Max(8, Math.Min(80, nowMs - _loadingLastTickMs));   // 夹住帧间隔：掉帧也不允许跳变
            _loadingLastTickMs = nowMs;

            // ① 时间基准缓动逼近真实目标（比按帧累加稳：计时抖动不会忽快忽慢）
            double diff = _loadingTarget - _loadingShown;
            if (diff > 0.05)
            {
                double step = diff * (1 - Math.Exp(-dt / LoadingEaseTauMs));
                if (step > LoadingMaxStepPerTick) step = LoadingMaxStepPerTick;
                _loadingShown += step;
            }
            else if (diff > -LoadingSnapGap)
            {
                _loadingShown = _loadingTarget;      // 收尾：贴上去，不留长尾
            }

            // ② 卡住也在爬：显示值不得低于对数蠕行值（上限 99%；完成信号 100% 不受此限）
            if (_loadingActive && _loadingTarget < StartupProgress.Done)
            {
                double creep = Math.Min(StartupProgress.Creep(LoadingSeconds), StartupProgress.CreepCap);
                if (creep > _loadingShown) _loadingShown = creep;
            }

            _loadingShown = Math.Max(0, Math.Min(100, _loadingShown));
            ApplyLoadingWidth();
        }
        catch (Exception ex) { Logger.LogError("LoadingTimer_Tick", ex); }
    }

    private void ApplyLoadingWidth()
    {
        if (LoadingFill == null || LoadingButtonPanel == null) return;
        double w = LoadingButtonPanel.ActualWidth > 0 ? LoadingButtonPanel.ActualWidth : 400;
        LoadingFill.Width = Math.Max(0, w * _loadingShown / 100.0);
        ApplyLoadingClip();
        if (!_loadingHover && LoadingText != null)
            LoadingText.Text = _loadingShown >= 1 ? $"正在加载... {_loadingShown:0}%" : "正在加载...";
    }

    /// <summary>自检/截图用：直接进入加载态并停在指定百分比。</summary>
    internal void ShowLoadingForTest(bool on, double percent = 42)
    {
        try
        {
            _isStarting = on;
            _loadingShown = on ? Math.Max(0, Math.Min(100, percent)) : 0;
            UpdateUI();
            if (on)
            {
                ApplyLoadingPalette();
                ApplyLoadingWidth();
            }
        }
        catch (Exception ex) { Logger.LogError("ShowLoadingForTest", ex); }
    }

    /// <summary>自检用：加载进度条当前配色（底色 / 填充 / 文字）。</summary>
    internal (string PanelBg, string FillBg, string TextFg, string GlossVis) LoadingPaletteForTest()
        => ((LoadingButtonPanel?.Background as SolidColorBrush)?.Color.ToString() ?? "",
            (LoadingFill?.Background as SolidColorBrush)?.Color.ToString() ?? "",
            (LoadingText?.Foreground as SolidColorBrush)?.Color.ToString() ?? "",
            LoadingGloss?.Visibility.ToString() ?? "");

    /// <summary>自检用：三个大按钮的高度与文字垂直对齐方式（一键启动 / 终止 / 加载）。</summary>
    internal (double IdleH, double StopH, double OpenH, VerticalAlignment IdleV, VerticalAlignment StopV, VerticalAlignment OpenV)
        MainButtonsForTest()
    {
        double H(string name) => (FindName(name) as FrameworkElement)?.ActualHeight ?? 0;
        VerticalAlignment V(string name) => (FindName(name) as FrameworkElement)?.VerticalAlignment ?? VerticalAlignment.Stretch;
        return (H("MainBtnBorder"), H("StopBtnBorder"), H("OpenEngineBorder"),
                V("MainBtnText"), V("StopBtnText"), V("OpenBtnText"));
    }

    /// <summary>等引擎打印入口地址的上限（毫秒）：插件加载器 settle 后才打印，通常 1–5 秒。</summary>
    private const int EntryUrlWaitMs = 8000;

    /// <summary>
    /// 等引擎把「带令牌的入口地址」打印出来（轮询 <paramref name="read"/>）。
    /// 引擎端口一就绪就开页面会抢在打印之前（打印挂在插件加载完成后），这正是
    /// 「每次一键启动都报『没拿到带口令的入口地址』」的根因；所以这里给它一个有界等待。
    /// 读取器可注入，自检用假数据即可覆盖。
    /// </summary>
    internal static async Task<bool> WaitForEntryUrlAsync(Func<string> read, int timeoutMs,
                                                          CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (ct.IsCancellationRequested) return false;
            if (!string.IsNullOrEmpty(read())) return true;
            await Task.Delay(50).ConfigureAwait(true);
        }
        return !string.IsNullOrEmpty(read());
    }

    /// <summary>
    /// 打开完页面后记什么事件（纯函数，便于自检）：
    /// · 拿到令牌时记普通信息；· 引擎不是本程序启动的时记普通信息（拿不到令牌是必然，并非异常）；
    /// · 本程序自己启动却始终没等到令牌时，才记橙色，且给一条可照做的动作。
    /// </summary>
    internal static (string Text, EventKind Kind) EntryNote(bool hasToken, bool external)
    {
        if (hasToken) return ("已打开首页", EventKind.Info);
        if (external)
            return ("已打开首页（此引擎不是本程序启动的，无法获取带口令的入口地址）", EventKind.Info);
        return ("已打开首页，但本次未取得带口令的入口地址；若页面提示未授权，点「终止引擎」后再点「一键启动引擎」",
                EventKind.Warn);
    }

    /// <summary>
    /// 打开引擎页面：探测始终打无令牌地址（带令牌的地址是给浏览器的一次性入场券，不能替它用掉），
    /// 且 404 一律不算就绪——webserver 在路由注册前对一切请求回 404，那正是"首开必 404"的来源。
    /// 等它注册完（干净地址回 401 / 带令牌回 2xx）再打开，用户第一次点就能直接进。
    /// 打开用带令牌的地址（会一并给浏览器写入授权 cookie），拿不到才退回首页。
    /// </summary>
    /// <param name="inStartupFlow">是否处在启动流程里：是则由调用方收尾，进度条保持满格不清空。
    /// 是否等待入口地址、事件怎么写，由 <c>_engineExternal</c>（引擎是不是本程序启动的）决定。</param>
    private async Task OpenEnginePageAsync(bool inStartupFlow = false)
    {
        try
        {
            bool external = _engineExternal;
            // 端口就绪早于「入口地址」打印，先给它一点时间（有界），否则每次都会误报未授权
            if (!external && _readyUrl.Length == 0 && _settings.AutoBrowseOnReady)
            {
                SetProgress("正在准备页面…", StartupProgress.PageReady);
                await WaitForEntryUrlAsync(() => _readyUrl, EntryUrlWaitMs, _cts?.Token ?? default);
            }

            bool hasToken = _readyUrl.Length > 0;
            string bare = NetworkHelper.ChooseProbeUrl(_readyUrl, _port);
            SetProgress("正在等待页面就绪…", StartupProgress.PageReady);
            // 探测的是干净地址，判定也必须按干净地址的口径来（404=没注册完；401=已注册可开）。
            // 曾经这里误用"带令牌"的标准（只认 2xx/3xx），于是正常抓到令牌时永远等不到就绪 ✗
            bool ok = await NetworkHelper.WaitUntilHttpReadyAsync(bare, 20000);
            SetProgress("正在打开浏览器…", StartupProgress.Done);
            if (ok) NetworkHelper.OpenBrowser(hasToken ? _readyUrl : bare);
            Logger.NoteRunOutput(hasToken
                ? "入口地址：已捕获（带口令）"
                : external ? "入口地址：外部引擎，按首页打开" : "入口地址：未捕获，按首页打开");
            if (!ok)
            {
                AddWebEvent("等待 20 秒页面仍未就绪，本次未打开浏览器——稍后点「加载引擎」重试", EventKind.Warn);
            }
            else
            {
                var note = EntryNote(hasToken, external);
                AddWebEvent(note.Text, note.Kind);
            }
            if (inStartupFlow) await Task.Delay(300);     // 启动流程：条留满格，由调用方 finally 收尾
            else { await Task.Delay(600); SetProgress(""); }
        }
        catch (Exception ex)
        {
            Logger.LogError("OpenEnginePageAsync", ex);
            SetProgress("");
        }
    }

    /// <summary>自检用：抓取地址的解析与就绪等待。</summary>
    internal static string ExtractReadyUrlForTest(string line, int port) => NetworkHelper.ExtractReadyUrl(line, port);

    internal static Task<bool> WaitHttpReadyForTest(string url, int timeoutMs)
        => NetworkHelper.WaitUntilHttpReadyAsync(url, timeoutMs);

    /// <summary>自检/截图用：把界面切到「引擎运行中」状态（不启动任何进程）。</summary>
    internal void ShowRunningForTest(bool running = true)
    {
        try
        {
            _isRunning = running;
            _engineExternal = running;
            if (running) _engineStartTime = DateTime.Now.AddSeconds(-111);
            UpdateUI();
        }
        catch (Exception ex) { Logger.LogError("ShowRunningForTest", ex); }
    }

    /// <summary>自检用：服务控制三态面板的可见性（空闲 / 运行 / 加载）。同一时刻只该有一个可见。</summary>
    internal (Visibility Idle, Visibility Running, Visibility Loading) MainPanelsForTest()
        => (IdleButtonPanel?.Visibility ?? Visibility.Collapsed,
            RunningButtonPanel?.Visibility ?? Visibility.Collapsed,
            LoadingButtonPanel?.Visibility ?? Visibility.Collapsed);

    /// <summary>自检用：右栏在**桌面版目标**下的形态（三颗按钮文案、版本卡首行、中间那页是谁、桌面版在不在跑）。</summary>
    internal (string MainBtn, string StopBtn, string OpenBtn, string VerCard, Visibility HomeCard, Visibility WebCard, bool DesktopRunning)
        DesktopPanelStateForTest()
        => (MainBtnText?.Text ?? "", StopBtnText?.Text ?? "", OpenBtnText?.Text ?? "",
            VerCardCurrent?.Text ?? "",
            DesktopHomeCard?.Visibility ?? Visibility.Collapsed,
            WebStatusCard?.Visibility ?? Visibility.Collapsed,
            DesktopAppRunning());

    /// <summary>自检用：当前页里第一个挂了手型光标、可参与动效的元素。</summary>
    internal FrameworkElement? FirstInteractiveForTest()
    {
        FrameworkElement? found = null;
        try
        {
            void Walk(DependencyObject o)
            {
                if (found != null) return;
                if (o is FrameworkElement fe && fe.Cursor == Cursors.Hand && (fe is Border or Button))
                {
                    found = fe;
                    return;
                }
                int n = VisualTreeHelper.GetChildrenCount(o);
                for (int i = 0; i < n && found == null; i++) Walk(VisualTreeHelper.GetChild(o, i));
            }
            if (VersionPanel != null) Walk(VersionPanel);
        }
        catch { }
        return found;
    }

    /// <summary>进度条里的高光带从右向左扫过（2.2s 循环）。</summary>
    private void StartGloss()
    {
        if (LoadingGloss == null || GlossShift == null) return;
        double span = (LoadingButtonPanel?.ActualWidth ?? 420) + 90;
        var anim = new DoubleAnimation
        {
            From = -90,
            To = span,
            Duration = TimeSpan.FromSeconds(2.2),
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        GlossShift.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void StopGloss()
    {
        try { GlossShift?.BeginAnimation(TranslateTransform.XProperty, null); }
        catch { }
    }

    /// <summary>
    /// 进度文案 + 目标百分比。percent 给了就按它走（阶段里程碑 / 等待时长的渐近值）；
    /// 没给则沿用「从文本里解析 NN%」的老路子（其余调用点与自检仍走这条）。
    /// 目标值只前进不后退。
    /// </summary>
    private void SetProgress(string text, double? percent = null)
    {
        Dispatcher.Invoke(() =>
        {
            if (string.IsNullOrEmpty(text))
            {
                ProgressText.Visibility = Visibility.Collapsed;
                ProgressText.Text = "";
                if (CancelRunningCmdBtn != null) CancelRunningCmdBtn.Visibility = Visibility.Collapsed;
                StopLoadingAnimation(true);
                if (LoadingText != null) LoadingText.Text = "正在加载...";
            }
            else
            {
                ProgressText.Visibility = Visibility.Visible;
                ProgressText.Text = text;
                if (CancelRunningCmdBtn != null)
                    CancelRunningCmdBtn.Visibility = HasRunningCommand ? Visibility.Visible : Visibility.Collapsed;
                int pct = percent.HasValue
                    ? (int)Math.Round(Math.Max(0, Math.Min(100, percent.Value)))
                    : ParsePercent(text);
                if (pct > 0) _loadingTarget = Math.Max(_loadingTarget, Math.Min(100, pct)); // 只前进不后退
                StartLoadingAnimation();
            }
        });
    }

    private void RefreshCancelRunningBtn()
    {
        try
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (CancelRunningCmdBtn == null) return;
                bool show = HasRunningCommand && ProgressText != null && ProgressText.Visibility == Visibility.Visible;
                CancelRunningCmdBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            });
        }
        catch { }
    }

    private void CancelRunningCmd_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        RequestStopActivePluginCommand();
    }

    /// <summary>从文案里认出「… 36%」这类百分比（老调用点用）。认不出返回 0。</summary>
    private static int ParsePercent(string text)
    {
        int pct = 0;
        var idx = text.IndexOf('%');
        if (idx > 0)
        {
            var start = idx - 1;
            while (start >= 0 && char.IsDigit(text[start])) start--;
            if (start + 1 < idx)
                int.TryParse(text.Substring(start + 1, idx - start - 1), out pct);
        }
        return pct;
    }

    /// <summary>
    /// 就绪时把绿条可见地补满到 100% 再往下走：版本记账、页面探测都可能花上几秒，
    /// 这一步之前不能把条清空（否则就是用户看到的「3% 之后一下跳满 / 条突然没了」）。
    /// 约 0.35s 补满，最多等 0.7s。
    /// </summary>
    private async Task CompleteProgressAsync(string text = "正在打开浏览器…")
    {
        SetProgress(text, StartupProgress.Done);
        ScheduleProgressHide();      // 4 秒后自动收起，别永远挂着"正在打开浏览器…"
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (_loadingShown < 99.5 && sw.ElapsedMilliseconds < 700)
            await Task.Delay(16);
    }

    /// <summary>自检用：把加载时钟往未来拨（验证长时间卡住时的蠕行，不用真等 60 秒）。</summary>
    internal void AddLoadingClockForTest(double seconds) => _loadingClockOffset += seconds;

    /// <summary>自检用：进度条当前的显示值 / 目标值。</summary>
    internal (double Shown, double Target) LoadingValuesForTest() => (_loadingShown, _loadingTarget);

    /// <summary>自检用：跑一遍「就绪时补满到 100%」的收尾动作。</summary>
    internal Task CompleteProgressForTestAsync() => CompleteProgressAsync();

}
