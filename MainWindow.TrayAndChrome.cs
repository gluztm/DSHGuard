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
    // ═══ 托盘图标 ═══
    private void InitTrayIcon()
    {
        System.Drawing.Icon trayIcon;
        try
        {
            // 优先从 WPF Resource 经 pack URI 加载。
            var iconUri = new Uri("pack://application:,,,/Assets/whale-girl.ico", UriKind.Absolute);
            var resourceInfo = Application.GetResourceStream(iconUri);
            if (resourceInfo?.Stream != null)
            {
                trayIcon = new System.Drawing.Icon(resourceInfo.Stream);
                Logger.Log("托盘图标: 从 WPF Resource 加载");
            }
            else
            {
                // 图标是内嵌资源，正常取得到；取不到就用系统默认，不再依赖磁盘上的 Assets 目录
                trayIcon = System.Drawing.SystemIcons.Application;
                Logger.Log("托盘图标: 使用系统默认");
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("InitTrayIcon", ex);
            trayIcon = System.Drawing.SystemIcons.Application;
        }

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "DSH 守护壳 · " + GuardVersion.Version,
            Visible = false,
            Icon = trayIcon
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("显示窗口", null, (s, e) => ShowFromTray());
        menu.Items.Add("退出", null, (s, e) => { ExitGuardAsync(); });
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (s, e) => ShowFromTray();
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        ShowInTaskbar = true;
        if (_trayIcon != null) _trayIcon.Visible = false;
        Activate();
    }

    internal void RestoreFromExternalActivation()
    {
        ShowFromTray();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Topmost = true;
        Topmost = false;
        Activate();
    }

    private void MinimizeToTray()
    {
        CloseFilterPopups();          // 弹层是独立顶层窗口，不关会留在桌面上
        Hide();
        ShowInTaskbar = false;
        _trayIcon!.Visible = true;
        _trayIcon.ShowBalloonTip(1000, "DSH 守护壳", "已最小化到托盘",
            System.Windows.Forms.ToolTipIcon.Info);
    }

    // ═══ 窗口事件 ═══
    /// <summary>启动中正在把设置写入控件，避免把程序自身赋值当成用户修改设置。</summary>
    private bool _hydratingSettings = true;

    /// <summary>毛玻璃是否已启用（供自检与日志使用）。</summary>
    private bool _acrylicOn;

    /// <summary>
    /// 窗口消息：拖动/缩放开始（WM_ENTERSIZEMOVE）时把 Acrylic 退回普通模糊，结束（WM_EXITSIZEMOVE）再恢复。
    /// 这是 Windows Acrylic 的已知缺陷——移动窗口时合成滞后，表现为"发飘"。
    /// </summary>
    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_ENTERSIZEMOVE = 0x0231;
        const int WM_EXITSIZEMOVE = 0x0232;
        try
        {
            if (msg == WM_ENTERSIZEMOVE && _acrylicOn)
            {
                BlurHelper.SuspendForMove(this);
            }
            else if (msg == WM_EXITSIZEMOVE && _acrylicOn)
            {
                BlurHelper.ResumeAfterMove(this, ThemeManager.Tint);
            }
        }
        catch (Exception ex) { Logger.LogError("WindowProc", ex); }
        return IntPtr.Zero;
    }


    /// <summary>
    /// 在窗口里的“空白处”按下左键即可拖动窗口（标题栏、四周边距、侧栏空白、卡片空白都算）；
    /// 按钮、输入框、列表 / 滚动区域和带手型光标的可点元素不算。弹层（Popup）里的点击不算窗口内的点击。
    /// </summary>
    private void Window_BlankDragDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || e.ChangedButton != MouseButton.Left || e.ClickCount != 1) return;
        if (!IsDragBlank(e.OriginalSource as DependencyObject)) return;
        e.Handled = true;
        NativeDrag();
    }

    internal bool IsDragBlankForTest(DependencyObject? node) => IsDragBlank(node);

    private bool IsDragBlank(DependencyObject? node)
    {
        for (int guard = 0; node != null && guard < 300; guard++)
        {
            if (ReferenceEquals(node, this) || ReferenceEquals(node, Content)) return true;   // 窗口未显示时可视树只到内容根
            if (node is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.TextBoxBase
                or PasswordBox or System.Windows.Controls.Primitives.Selector or System.Windows.Controls.Primitives.ScrollBar
                or System.Windows.Controls.Primitives.Thumb or System.Windows.Controls.Primitives.RangeBase
                or ScrollViewer or System.Windows.Controls.Primitives.Popup or System.Windows.Documents.Hyperlink) return false;
            if (node is FrameworkElement fe && fe.Cursor != null && fe.Cursor != Cursors.Arrow) return false;   // 手型 / 文本光标 = 可交互
            // 只沿可视树往上走：Popup 里的内容经逻辑树冒泡到窗口，走可视树到不了窗口，因此被排除
            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        return false;
    }

    /// <summary>
    /// 拖窗口：优先用系统原生拖动（WM_NCLBUTTONDOWN + HTCAPTION）。
    /// 现场 bug：毛玻璃材质下偶尔拖不动、要试好几次——WPF 的 DragMove() 要求「按下瞬间按键状态没变」，
    /// 合成延迟稍大就静默失败；原生拖动走系统自己的移动循环，稳得多。失败再退回 DragMove()。
    /// </summary>
    private int _nativeDragCount;
    /// <summary>正在原生拖动：拖动期间 UI 线程被系统移动循环占着，别误记成卡顿。</summary>
    private volatile bool _dragging;
    internal int NativeDragCountForTest => _nativeDragCount;

    private void NativeDrag()
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (h != IntPtr.Zero)
            {
                NativeMethods.ReleaseCapture();
                _dragging = true;
                NativeMethods.SendMessage(h, NativeMethods.WM_NCLBUTTONDOWN, NativeMethods.HTCAPTION, IntPtr.Zero);
                _dragging = false;
                _nativeDragCount++;
                return;
            }
        }
        catch (Exception ex) { Logger.LogError("NativeDrag", ex); }
        try { DragMove(); } catch { }      // 兜底：原生调用不成再退回 WPF 的拖法
    }

    // ── 2.4.0：无边框窗口四角与四边拖拽缩放 ──
    private bool _resizing;
    private string _resizeEdgeTag = "";
    private NativeMethods.POINT _resizeStartCursorPx;
    private Rect _resizeStartRectDip;
    private double _resizeDpiX = 1.0, _resizeDpiY = 1.0;

    private void ResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _hasRestoreRect) return;
        if (sender is not FrameworkElement grip || grip.Tag is not string tag || string.IsNullOrEmpty(tag)) return;
        try
        {
            e.Handled = true;
            _resizeEdgeTag = tag;
            if (!NativeMethods.GetCursorPos(out _resizeStartCursorPx)) return;
            _resizeStartRectDip = new Rect(Left, Top, ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height);
            var dpi = VisualTreeHelper.GetDpi(this);
            _resizeDpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            _resizeDpiY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
            _resizing = true;
            if (_acrylicOn) BlurHelper.SuspendForMove(this);
            grip.CaptureMouse();
        }
        catch (Exception ex)
        {
            _resizing = false;
            Logger.LogError("ResizeGrip_MouseLeftButtonDown", ex);
        }
    }

    private void ResizeGrip_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_resizing) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            FinishWindowResize(sender as UIElement);
            return;
        }
        try
        {
            if (!NativeMethods.GetCursorPos(out var cur)) return;
            double dx = (cur.X - _resizeStartCursorPx.X) / _resizeDpiX;
            double dy = (cur.Y - _resizeStartCursorPx.Y) / _resizeDpiY;
            ApplyWindowResizeRect(_resizeStartRectDip, _resizeEdgeTag, dx, dy);
        }
        catch (Exception ex) { Logger.LogError("ResizeGrip_MouseMove", ex); }
    }

    private void ResizeGrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_resizing) return;
        e.Handled = true;
        FinishWindowResize(sender as UIElement);
    }

    private void ResizeGrip_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_resizing) FinishWindowResize(null);
    }

    private void FinishWindowResize(UIElement? grip)
    {
        _resizing = false;
        _resizeEdgeTag = "";
        try { if (grip != null && grip.IsMouseCaptured) grip.ReleaseMouseCapture(); } catch { }
        if (_acrylicOn)
        {
            BlurHelper.ResumeAfterMove(this, ThemeManager.Tint);
            BlurHelper.ApplyRoundedRegion(this);
        }
    }

    private void ApplyWindowResizeRect(Rect startRect, string edgeTag, double dx, double dy)
    {
        double minW = MinWidth > 0 ? MinWidth : 860;
        double minH = MinHeight > 0 ? MinHeight : 560;
        double left = startRect.Left;
        double top = startRect.Top;
        double right = startRect.Right;
        double bottom = startRect.Bottom;

        if (edgeTag.Contains('W'))
            left = Math.Min(right - minW, startRect.Left + dx);
        if (edgeTag.Contains('E'))
            right = Math.Max(left + minW, startRect.Right + dx);
        if (edgeTag.Contains('N'))
            top = Math.Min(bottom - minH, startRect.Top + dy);
        if (edgeTag.Contains('S'))
            bottom = Math.Max(top + minH, startRect.Bottom + dy);

        Left = left;
        Top = top;
        Width = Math.Max(minW, right - left);
        Height = Math.Max(minH, bottom - top);
    }

    /// <summary>自检用：按指定角/边方向与增量执行一次窗口缩放，并按 MinWidth/MinHeight 钳制。</summary>
    internal void ResizeWindowByDeltaForTest(string edgeTag, double dx, double dy)
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        ApplyWindowResizeRect(new Rect(Left, Top, w, h), edgeTag ?? "SE", dx, dy);
    }

    /// <summary>最小化到任务栏继续运行，不收进托盘。</summary>
    private void MinimizeButton_Click(object sender, MouseButtonEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    // 最大化用"尺寸法"（无边框 + AllowsTransparency 时 WindowState.Maximized 会盖住任务栏）。
    // _hasRestoreRect = 是否已记下"可还原的原始矩形"：处于全屏它就是 true，
    // 于是再点最大化按钮 = 还原（修复 BUG：以前点按钮回不到原始尺寸与位置）。
    private double _preMaxW, _preMaxH, _preMaxL, _preMaxT;
    private bool _hasRestoreRect;   // 是否已记录可还原矩形

    /// <summary>进入最大化前记录原始矩形，仅记录第一次。</summary>
    internal void SaveRestoreRectIfNeeded()
    {
        if (_hasRestoreRect) return;
        _preMaxW = Width; _preMaxH = Height; _preMaxL = Left; _preMaxT = Top;
        _hasRestoreRect = true;
    }

    /// <summary>还原到已记录的原始尺寸与位置。</summary>
    private void RestoreWindowRect()
    {
        if (!_hasRestoreRect) return;
        Width = _preMaxW; Height = _preMaxH;
        Left = _preMaxL; Top = _preMaxT;
        _hasRestoreRect = false;
        if (RootBorder != null) RootBorder.CornerRadius = new CornerRadius(BlurHelper.WindowCornerRadiusDip);
        BlurHelper.SyncThemeChrome(this, ThemeManager.IsDark, maximized: false);
        if (WindowResizeGrips != null) WindowResizeGrips.Visibility = Visibility.Visible;
        if (_acrylicOn) BlurHelper.ApplyRoundedRegion(this);
        MaxBtnIcon.Text = "\uE922"; // 最大化
        AddEvent("窗口已还原为默认尺寸");
    }

    private void EnterMaximizeRect()
    {
        SaveRestoreRectIfNeeded();
        var wa = NativeMethods.GetWorkAreaDip(this);
        Width = wa.Width; Height = wa.Height;
        Left = wa.Left; Top = wa.Top;
        if (RootBorder != null) RootBorder.CornerRadius = new CornerRadius(0);
        BlurHelper.SyncThemeChrome(this, ThemeManager.IsDark, maximized: true);
        if (WindowResizeGrips != null) WindowResizeGrips.Visibility = Visibility.Collapsed;
        if (_acrylicOn) BlurHelper.ApplyRoundedRegion(this);
        MaxBtnIcon.Text = "\uE923"; // 还原
        AddEvent("窗口已最大化");
    }

    internal (double MaxCorner, double RestoredCorner) MaximizeCornerRoundtripForTest()
    {
        bool wasMax = _hasRestoreRect;
        EnterMaximizeRect();
        double maxCorner = RootBorder?.CornerRadius.TopLeft ?? -1;
        if (!wasMax) RestoreWindowRect();
        double restoredCorner = RootBorder?.CornerRadius.TopLeft ?? -1;
        return (maxCorner, restoredCorner);
    }

    private void MaximizeButton_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            // 当前处于全屏时，点击为还原；否则改为全屏
            if (_hasRestoreRect)
            {
                RestoreWindowRect();
                return;
            }
            EnterMaximizeRect();
        }
        catch (Exception ex) { Logger.LogError("MaximizeButton_Click", ex); }
    }

    private void CloseButton_Click(object sender, MouseButtonEventArgs e)
    {
        // 右上角关闭键恒等于收进托盘，不弹窗也不退出；退出走左侧「退出UI」。
        Logger.Log("关闭按钮 → 收进托盘");
        MinimizeToTray();
    }

    // ═══ 右上角三个窗口键（仿 iOS 交通灯）═══
    private void TrafficBtn_MouseEnter(object sender, MouseEventArgs e) => AnimateTraffic(sender as Border, true);
    private void TrafficBtn_MouseLeave(object sender, MouseEventArgs e) => AnimateTraffic(sender as Border, false);

    /// <summary>悬停时圆点提亮、放大并淡入图标，离开时回落到静息态。</summary>
    private static void AnimateTraffic(Border? host, bool hover)
    {
        if (host?.Child is not Grid g) return;
        var dot = g.Children.OfType<Border>().FirstOrDefault();
        var glyph = g.Children.OfType<TextBlock>().FirstOrDefault();
        string tag = host.Tag as string ?? "";

        Color idle = tag switch
        {
            "close" => Color.FromRgb(0xB3, 0x3A, 0x34),
            "max" => Color.FromRgb(0x1E, 0x7B, 0x37),
            _ => Color.FromRgb(0xB3, 0x81, 0x2A),
        };
        Color vivid = tag switch
        {
            "close" => Color.FromRgb(0xFF, 0x5F, 0x57),
            "max" => Color.FromRgb(0x28, 0xC8, 0x40),
            _ => Color.FromRgb(0xFF, 0xBD, 0x2E),
        };

        if (dot != null)
        {
            // 必须替换为新建的画刷：XAML 中的 Transparent 等值取到的是已冻结的内置画刷，
            // 对其调用 BeginAnimation 会抛异常。
            var brush = new SolidColorBrush((dot.Background as SolidColorBrush)?.Color ?? idle);
            dot.Background = brush;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
            {
                To = hover ? vivid : idle,
                Duration = TimeSpan.FromMilliseconds(150),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });

            if (dot.RenderTransform is ScaleTransform st)
            {
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 };
                var dur = TimeSpan.FromMilliseconds(hover ? 190 : 130);
                double to = hover ? 1.22 : 1.0;
                st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(to, dur) { EasingFunction = ease });
                st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(to, dur) { EasingFunction = ease });
            }
        }

        if (glyph != null)
            glyph.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(hover ? 1.0 : 0.0, TimeSpan.FromMilliseconds(hover ? 120 : 90)));
    }

}
