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

/// <summary>
/// 「正在更新」进度窗：进度窗 + 一根**细**绿条 + 一行百分比 + 一颗「取消下载」。
///
/// ══ 与「正在回滚插件」那个进度窗是什么关系 ══
/// 同一套**伪模态**做法（照抄的是思路，不是类型）：<c>Owner</c> = 主窗、主窗 <c>IsEnabled = false</c>、
/// 关闭时按原值还原、关窗判据只有一处 —— 用户要的正是"像回滚涉及插件时那样锁住整个程序"。
/// 不直接复用 <c>RollbackProgressWindow</c> 的原因有两条，都很实：
///   ① 它那根绿条是**不定量**的流动滑块（"不知道还要多久"的语义），而更新有**确切分母**
///      （68 MB 的字节数）—— 拿流动条去表达一个算得出来的百分比，等于把真进度降级成猜；
///   ② 本单只许改两个文件，改不了它所在的 <c>MainWindow.RollbackProgress.cs</c>。
///
/// ══ 与「一键启动」那条绿条的关系 ══
/// 那条（<c>MainWindow.xaml</c> 的 <c>LoadingFill</c>）高 48、铺满整个按钮，是**按钮内嵌进度**。
/// 这里要的是一条**细**的进度条，所以只借它的颜色与"按百分比填充宽度"的做法，
/// 高度取 4px（回滚进度窗的轨道是 6px，这里比它更细）。
///
/// ══ 为什么给一颗「取消下载」 ══
/// 68 MB 在慢网上要几分钟。没有取消出口的"不许操作"会变成"用户被扣在窗口里" ——
/// 本项目对"无法关闭的窗口"有过教训。取消只中断**下载**，下载器会把半截文件删掉（不留残留）。
/// 「退出并安装」那一步另有确认框，且只有用户点了确认才会走到。
/// </summary>
internal sealed class GuardUpdateProgressWindow : Window
{
    /// <summary>卡片内容宽度（进度条轨道与它同宽）。</summary>
    private const double CardWidth = 340;

    /// <summary>
    /// 进度条高度（**细**）：回滚进度窗的轨道是 6px，这里取 4px。
    /// 用户明确要求"绿条不要太粗"，故比既有那条更细一档。
    /// </summary>
    private const double TrackHeight = 4;

    /// <summary>绿色：与全壳「成功 / 可用」同一个绿（<c>#34C759</c>），日夜两套主题下都不变。</summary>
    private static readonly Color Green = Color.FromRgb(0x34, 0xC7, 0x59);

    // ── 本窗两颗按钮的四个底色（**全用项目既有色值，不新造颜色**）──
    //    为什么是实心色而不是原来的半透明：原先那颗按钮的底是 0x18 的淡白，在深色卡片上几乎与卡同色，
    //    用户反馈"看不出是按钮"。改成实心后，两颗按钮成为这个窗里唯一的高饱和元素，一眼可辨。
    /// <summary>「取消下载」常态：橙黄 <c>#FF9F0A</c>（警示/可中断）。</summary>
    private static readonly Color CancelIdleColor = Color.FromRgb(0xFF, 0x9F, 0x0A);

    /// <summary>「取消下载」悬停：红 <c>#FF3B30</c>（把"点了就中断"这层后果提前用颜色说出来）。</summary>
    private static readonly Color CancelHoverColor = Color.FromRgb(0xFF, 0x3B, 0x30);

    /// <summary>「发布页面」常态：蓝 <c>#0A84FF</c>（与全壳链接/主操作同一个蓝）。</summary>
    private static readonly Color ReleasesIdleColor = Color.FromRgb(0x0A, 0x84, 0xFF);

    /// <summary>「发布页面」悬停：绿 <c>#34C759</c>（与 <see cref="Green"/> 同值 —— 去下载 = 往"能好"的方向走）。</summary>
    private static readonly Color ReleasesHoverColor = Color.FromRgb(0x34, 0xC7, 0x59);

    /// <summary>已显示的百分比（只前进不后退；见 <see cref="SetStage"/>）。</summary>
    private double _shown;

    private readonly TextBlock _stepText;
    private readonly TextBlock _pctText;
    private readonly Border _fill;
    private readonly Border _track;
    private readonly Button _cancelBtn;
    private readonly Button _releasesBtn;

    /// <summary>只有流程自己结束才置真（关窗的唯一放行条件）。</summary>
    private bool _allowClose;

    /// <summary>「用户想关但被忽略」只记一次日志，免得狂按 Esc 刷屏。</summary>
    private bool _closeAttemptLogged;

    // ── 自检钩子（只读；不改动任何状态）──
    /// <summary>自检取本窗的两颗按钮（"取消下载"与"发布页面"），用来核对它们的悬停动效有没有挂上。</summary>
    internal (Button Cancel, Button Releases) ButtonsForTest() => (_cancelBtn, _releasesBtn);

    /// <summary>自检取本窗的最外层可视元素（<c>--dialog-shot</c> 出样张用）。</summary>
    internal FrameworkElement? ContentForShot() => Content as FrameworkElement;

    /// <summary>自检用：程序自己能不能关掉它（用户无法关闭 ≠ 无法关闭，与回滚进度窗同一判据）。</summary>
    internal bool ClosePermittedForTest() => _allowClose;

    /// <summary>解析出来的取消处理器（窗口自己不持有流程，交给 MainWindow 挂）。</summary>
    internal event Action? CancelRequested;

    /// <summary>
    /// 「发布页面」被点时的处理器（同样交给 MainWindow 挂）。
    /// <para>
    /// **为什么不在这里直接开网页**：真正开链接的闸门 <c>OpenExternalLink</c> 是 <c>MainWindow</c> 上的
    /// <c>private static</c>，本类是命名空间下的另一个类、在 MainWindow 之外，够不着它；
    /// 而且"链接能不能开"的白名单判断与诊断留痕本来就归 MainWindow 管。
    /// 所以沿用本窗既有的做法（照 <see cref="CancelRequested"/> 的样子）：窗口只**转发意图**，
    /// 由 MainWindow 在挂接处调用 <c>OpenExternalLink(PluginSource.GuardReleasesPageUrl(), …)</c>。
    /// </para>
    /// </summary>
    internal event Action? ReleasesRequested;

    /// <summary>
    /// 取一支**这支按钮自己拥有、可以动画**的实心刷：冻结的先解冻、解不开就换一支自有刷子写回去。
    ///
    /// 为什么非要有这一步（2026-09-25 现场 bug）：点「立即更新」后进度窗**一片都没有**，
    /// 异常日志只有一行 —— <c>InvalidOperationException: 无法在对象“#FFDDDDDD”上设置属性，因为它处于只读状态</c>，
    /// 栈顶是 <see cref="GuardUpdateProgressWindow.AttachHoverFill"/>。链条是：
    ///   · 代码 new 的 Button **没有设 Background** ⇒ 这次取值来自**系统默认按钮样式**；
    ///   · 那支刷子是 <see cref="SystemColors.ControlBrush"/>，**已冻结**（<c>IsFrozen = true</c>）⇒ 只读；
    ///   · 读它没问题，但改 <c>Color</c> / 挂动画当场抛 ⇒ 异常从**构造函数**里冒出去，
    ///     <c>OpenGuardUpdateProgress</c> 接住后返回 null ⇒ 进度窗没有、主窗也没锁上，用户看到的就是"按钮点不开"。
    /// 冻结与否**随系统配色与主题变化**（本机 <c>#FFF0F0F0</c>、现场那台 <c>#FFDDDDDD</c>），
    /// 所以判据只认 <c>IsFrozen</c>，绝不认色值。
    ///
    /// 处置顺序（越靠前越保守，能不动就不动）：
    ///   ① 本来就能动 ⇒ 原样用；
    ///   ② 冻结 ⇒ <c>Clone()</c>（探针实测：<c>Clone()</c> 出来的刷子 <c>IsFrozen = False</c>）并写回按钮，
    ///      颜色一字不改，观感不变；
    ///   ③ <c>Clone()</c> 都失败 ⇒ 用同一个颜色 new 一支写回去；
    ///   ④ 整条路都走不通 ⇒ 返回 null，调用方**跳过动效**而不是让异常掀掉整扇窗。
    ///
    /// 返回值有泛型参数是为了自检能点名测某一种刷子（<c>ResolveAnimatableBrush&lt;SolidColorBrush&gt;</c>）。
    /// </summary>
    internal static T? ResolveAnimatableBrush<T>(Button b) where T : Brush
    {
        try
        {
            Brush? bg = b.Background;
            if (bg is not SolidColorBrush sb) return null;      // 非实心刷（渐变等）不挂：本方法只服务实心
            if (!sb.IsFrozen) return sb as T;

            try
            {
                var copy = (SolidColorBrush)sb.Clone();
                b.Background = copy;
                return copy as T;
            }
            catch
            {
                // Clone 都不成：同一颜色自建一支。观感与原色一致，只是从此归本窗所有。
                try
                {
                    var made = new SolidColorBrush(sb.Color) { Opacity = sb.Opacity };
                    b.Background = made;
                    return made as T;
                }
                catch { return null; }
            }
        }
        catch { return null; }
    }

    /// <summary>
    /// 按钮悬停底色：冻结的换一支自有刷子写回，避免"改冻结画刷当场抛"。
    /// 正常路径下只是<b>返回现有刷子</b>，不动状态；只有遇到冻结（或克隆失败）才替换。
    /// </summary>
    internal static SolidColorBrush? SafeHoverBrush(Button b) => ResolveAnimatableBrush<SolidColorBrush>(b);

    /// <summary>自检用：这颗按钮的底色是不是"能改、能动画"的（冻结 = 不能）。</summary>
    internal static bool BrushAnimatableForTest(Button b)
        => b.Background is SolidColorBrush sb && !sb.IsFrozen;

    /// <summary>
    /// 给一颗按钮挂"底色随悬停过渡"的动效：常态 <paramref name="idle"/> ⇄ 悬停 <paramref name="hover"/>。
    /// <para>
    /// **为什么每颗按钮各自一支刷子**：能动画的前提是笔刷**没有被冻结**。静态刷、系统默认样式给的刷子、
    /// 以及 XAML/资源里取出来的刷子常常已是 <c>IsFrozen = true</c>，对它 <c>BeginAnimation</c> 会直接抛
    /// <c>InvalidOperationException</c>；共用同一支刷子还会让两颗按钮的动效互相踩。
    /// 所以这里经 <see cref="SafeHoverBrush"/> 要一支**可写且归本窗所有**的刷子
    /// （冻结的会被解冻并写回，见那边的现场事故记录）。
    /// </para>
    /// <para>
    /// **⚠ 画刷还必须是"可写"的**（本方法第一件事就是找一支能动的刷子）：
    /// 现场 bug —— 点「立即更新」后进度窗**根本弹不出来**，异常日志只有一行
    /// <c>InvalidOperationException: 无法在对象"#FFDDDDDD"上设置属性，因为它处于只读状态</c>，
    /// 栈顶正是本方法。原因：代码 new 出来的 Button **没有设 Background**，于是这次的取值来自
    /// **系统主题的默认按钮样式**，那是一支**已冻结**（<c>IsFrozen = true</c>）的
    /// <see cref="SystemColors.ControlBrush"/> —— 冻结意味着只读，改 <c>Color</c>、
    /// <c>BeginAnimation</c> 都当场抛，整扇窗在构造函数里就炸了（<c>OpenGuardUpdateProgress</c> 接住异常、
    /// 返回 null ⇒ 主窗连锁都没锁、进度窗也没有，用户看到的就是"按钮点不开"）。
    /// 冻结是 WPF 的**跨机器既定行为**（本机取到 <c>#FFF0F0F0</c>、现场那台取到 <c>#FFDDDDDD</c>，
    /// 随系统配色/主题变化），所以判据只能看 <c>IsFrozen</c>，不能看具体色值。
    /// 处置见 <see cref="SafeHoverBrush"/>：优先解冻、解不开就换一支自有刷子写回去。
    /// </para>
    /// <para>
    /// **为什么用 <see cref="FillBehavior.Stop"/> + 显式把终值写回 <c>brush.Color</c>（本实现选的就是这一种）**：
    /// <c>FillBehavior.HoldEnd</c> 会把动画时钟**永久挂在**刷子上 —— 鼠标来回蹭时旧动画一直压着，后一段动画要不就是被
    /// 快照掉、要不就是和旧值打架，很容易停在半路的颜色上，而且这个窗口是要被反复开关、丢弃的。
    /// 改成 <c>Stop</c> 之后动画只是一层**临时覆盖**：跑完（或被打断）都自动退回底色，底色本身就等于终值，
    /// 于是"移入移出被打断也一定停在正确的终值"这条是**靠数据保证**的，不依赖动画时序。
    /// </para>
    /// </summary>
    private static void AttachHoverFill(Button b, Color idle, Color hover)
    {
        // ⚠ 这一行必须拿**可写**的刷子：Button 没自己设 Background 时它来自系统默认样式，是**冻结**的
        //   （现场：点「立即更新」当场抛"处于只读状态"，进度窗整扇建不出来 —— 见本方法上方那段。
        //   探针实测：SystemColors.ControlBrush.IsFrozen = True，直接改 Color / BeginAnimation 必抛）。
        if (SafeHoverBrush(b) is not { } brush) return;   // 兜底：非实心刷 / 解不开冻 ⇒ 跳过动效，绝不让异常掀掉整扇窗

        brush.Color = idle;
        b.MouseEnter += (_, _) => Transition(brush, hover, clearAfter: false);
        b.MouseLeave += (_, _) => Transition(brush, idle, clearAfter: true);

        void Transition(SolidColorBrush target, Color to, bool clearAfter)
        {
            try
            {
                // 140ms：够看出是一段"过渡"而不是硬切，又短到快速划过时不觉得拖沓
                target.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
                {
                    To = to,
                    Duration = new Duration(TimeSpan.FromMilliseconds(140)),
                    FillBehavior = FillBehavior.Stop
                });
                // 底色 = 终值。动画在跑时它被动画值盖着（所以看得见过渡），动画一停就露出它 ⇒ 终值恒正确。
                target.Color = to;

                // 不做交互的这一窗要能被安全丢弃：鼠标移出的那一段跑完后把动画时钟摘掉、并放掉底色这个局部值，
                // 让刷子回到"干净"状态（FillBehavior.Stop 下没有卡住的终值可留，摘掉即等价）。
                // 移入那一段**故意不摘**：一摘就把刚开始的过渡掐掉了。
                if (!clearAfter) return;
                target.BeginAnimation(SolidColorBrush.ColorProperty, null);
                target.ClearValue(SolidColorBrush.ColorProperty);
            }
            catch (Exception ex) { Logger.LogError("GuardUpdateProgressWindow.HoverFill", ex); }
        }
    }

    internal GuardUpdateProgressWindow()
    {
        bool dark = ThemeManager.IsDark;
        Color cardColor = dark ? Color.FromRgb(0x1C, 0x20, 0x29) : Color.FromRgb(0xF2, 0xF3, 0xF7);
        Color textColor = dark ? Color.FromRgb(0xF5, 0xF5, 0xF7) : Color.FromRgb(0x1C, 0x1C, 0x1E);
        Color subColor = dark ? Color.FromRgb(0xC7, 0xC7, 0xCC) : Color.FromRgb(0x4A, 0x4A, 0x4C);
        Color hintColor = dark ? Color.FromRgb(0x8E, 0x8E, 0x93) : Color.FromRgb(0x6B, 0x6B, 0x70);
        Color borderColor = dark ? Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x26, 0x00, 0x00, 0x00);
        Color trackColor = Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF);

        Title = "正在更新";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        var content = new StackPanel { Margin = new Thickness(22, 20, 22, 20), Width = CardWidth };

        // ── 标题行 ──
        var titleRow = new Grid();
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new TextBlock
        {
            Text = "\uE895",                     // Segoe MDL2 Assets：下载箭头
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 18,
            Foreground = new SolidColorBrush(Green),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        });
        var titleText = new TextBlock
        {
            Text = "正在更新守护壳",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(textColor),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetColumn(titleText, 1);
        titleRow.Children.Add(titleText);

        // 百分比单独摆在右上角：用户要求"写百分比就行"，放在最显眼的位置一眼能读到
        _pctText = new TextBlock
        {
            Text = "0%",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Green),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        Grid.SetColumn(_pctText, 2);
        titleRow.Children.Add(_pctText);
        content.Children.Add(titleRow);

        // ── 一行说明「现在在做什么」 ──
        _stepText = new TextBlock
        {
            Text = "正在准备…",
            FontSize = 12.5,
            LineHeight = 19,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(subColor),
            Margin = new Thickness(0, 12, 0, 0)
        };
        content.Children.Add(_stepText);

        // ── 细绿条：槽 + 按百分比撑宽的填充（宽度在 SetStage 里算） ──
        _fill = new Border
        {
            Width = 0,
            Height = TrackHeight,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(Green),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var trackInner = new Grid { Width = CardWidth, Height = TrackHeight };
        trackInner.Clip = new RectangleGeometry(new Rect(0, 0, CardWidth, TrackHeight), 2, 2);
        trackInner.Children.Add(_fill);
        _track = new Border
        {
            Child = trackInner,
            Height = TrackHeight,
            Width = CardWidth,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(trackColor),
            Margin = new Thickness(0, 14, 0, 0)
        };
        content.Children.Add(_track);

        content.Children.Add(new TextBlock
        {
            Text = "更新期间请勿操作，本程序会自动完成下载与核对。",
            FontSize = 11,
            LineHeight = 17,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(hintColor),
            Margin = new Thickness(0, 12, 0, 0)
        });

        // ── 两颗按钮：取消下载（左，原有主操作）+ 发布页面（右，网络长期不佳时的直通车） ──
        //    位置与间距的**为什么**：取消是原有主操作、用户已有肌肉记忆，所以留在左边；
        //    间距只给右边那颗留 14px 左外边距 —— 卡片宽 340，12~16px 是"居中但不显得挤"的那一档
        //    （用户原话："两个按钮水平居中，但不要过度紧凑"）。
        //    原来挂在 _cancelBtn 上的 Margin.Top = 12 一并挪到下面那个容器上，两颗按钮因此顶在同一条水平线。
        _cancelBtn = new Button
        {
            Content = "取消下载",
            FontSize = 11.5,
            // 实心橙黄底 + 白字：原来那层几乎看不见的淡白底，正是"看不出这里有一颗按钮"的根因
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(11, 5, 11, 5),
            MinHeight = 26,
            Cursor = Cursors.Hand,
            // 去掉原来写死的 HorizontalAlignment.Left：水平位置改由**容器**统一决定，两颗才会成组居中
            Margin = new Thickness(0)
        };
        RoundBtn.Apply(_cancelBtn);
        AttachHoverFill(_cancelBtn, CancelIdleColor, CancelHoverColor);      // 常态橙黄 ⇄ 悬停红
        _cancelBtn.Click += (_, _) =>
        {
            try
            {
                _cancelBtn.IsEnabled = false;
                _cancelBtn.Content = "正在取消…";
                CancelRequested?.Invoke();
            }
            catch (Exception ex) { Logger.LogError("GuardUpdateProgressWindow.Cancel", ex); }
        };

        _releasesBtn = new Button
        {
            Content = "发布页面",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(11, 5, 11, 5),
            MinHeight = 26,
            Cursor = Cursors.Hand,
            Margin = new Thickness(14, 0, 0, 0)     // 只留左边距：与左边那颗拉开 14px（见上面"间距"那条注释）
        };
        RoundBtn.Apply(_releasesBtn);
        AttachHoverFill(_releasesBtn, ReleasesIdleColor, ReleasesHoverColor);  // 常态蓝 ⇄ 悬停绿
        _releasesBtn.Click += (_, _) =>
        {
            try
            {
                // **不关**这个进度窗：用户可能只想自己先去下载，同时还想让自动那条继续跑着等
                ReleasesRequested?.Invoke();
            }
            catch (Exception ex) { Logger.LogError("GuardUpdateProgressWindow.Releases", ex); }
        };

        // 居中的**唯一**决定点：水平 StackPanel + HorizontalAlignment.Center。
        // 两颗按钮自己都不再设 HorizontalAlignment —— 各自设会变成各自定位，整组就散了。
        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 0)     // 原 _cancelBtn 的上边距挪到这里，两颗共用
        };
        btnRow.Children.Add(_cancelBtn);
        btnRow.Children.Add(_releasesBtn);
        content.Children.Add(btnRow);

        var card = new Border
        {
            Child = content,
            Background = new SolidColorBrush(cardColor),
            BorderBrush = new SolidColorBrush(borderColor),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(14),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black }
        };

        var root = new Grid { Background = Brushes.Transparent };
        root.Children.Add(card);
        card.MouseLeftButtonDown += (_, e) => { try { DragMove(); e.Handled = true; } catch { } };
        Content = root;

        // ── 关窗：与回滚进度窗同一套纪律——只有流程自己走完才放行 ──
        //    （用户仍能用窗口里那颗「取消下载」表达"不想下"，那是另一条路，不是关窗）
        PreviewKeyDown += (_, e) =>
        {
            bool escape = e.Key == Key.Escape;
            bool altF4 = e.Key == Key.System && e.SystemKey == Key.F4;
            if (!escape && !altF4) return;
            e.Handled = true;
            NoteCloseAttempt(escape ? "Esc" : "Alt+F4");
        };
        Closing += (_, e) =>
        {
            // 应用正在退出时一律放行：再拦就会造成"无法关闭的窗口"（本程序反复遭遇的问题）
            bool appExiting = Application.Current == null
                              || Application.Current.Dispatcher.HasShutdownStarted
                              || (Owner is { IsVisible: false });
            if (appExiting) return;
            if (_allowClose) return;
            e.Cancel = true;
            NoteCloseAttempt("系统关闭");
        };
    }

    /// <summary>
    /// 预览用：把卡片内容脱离窗口返回（不显示、不阻塞），由调用方渲染成 PNG ——
    /// 与 <see cref="GuardDialog.BuildForShot"/> 同一套做法，供 <c>--dialog-shot</c> 出样张人工核对外观。
    ///
    /// 为什么这张样张重要：这扇窗正是"点「立即更新」却什么都看不到"那次现场的主角 ——
    /// 它的构造函数曾经抛异常（冻结画刷，见 <see cref="SafeHoverBrush"/>），而构造函数一旦抛，
    /// 窗口连一帧都出不来。样张能出图 = 构造函数这一关过得去，配色与按钮也一并目视核对。
    /// </summary>
    internal FrameworkElement BuildForShot()
    {
        var root = (FrameworkElement)Content;
        Content = null;
        return root;
    }

    /// <summary>
    /// 推进到某一档：文案 + 百分比 + 绿条宽度一起更新（只在 UI 线程调用）。
    /// 百分比**只前进不后退**（与「一键启动」那条同一个纪律：倒着走的进度条更让人怀疑是不是坏了）。
    /// </summary>
    internal void SetStage(double percent, string stepText)
    {
        try
        {
            _stepText.Text = stepText ?? "";
            if (percent > _shown) _shown = percent;
            if (_shown < 0) _shown = 0;
            if (_shown > 100) _shown = 100;

            _pctText.Text = $"{_shown:0}%";
            double w = _track.Width > 0 ? _track.Width : CardWidth;
            _fill.Width = Math.Max(0, w * _shown / 100.0);
        }
        catch (Exception ex) { Logger.LogError("GuardUpdateProgressWindow.SetStage", ex); }
    }

    /// <summary>流程自己走完了：**唯一**允许关窗的入口（用户点不出来，代码才调得到）。</summary>
    internal void FinishAndClose()
    {
        _allowClose = true;
        try { Close(); } catch (Exception ex) { Logger.LogError("GuardUpdateProgressWindow.FinishAndClose", ex); }
    }

    /// <summary>用户尝试关闭 → 忽略并留一条证据（只记一次，狂按 Esc 不刷屏）。</summary>
    private void NoteCloseAttempt(string how)
    {
        if (_closeAttemptLogged) return;
        _closeAttemptLogged = true;
        // Logger.Log 是空实现（写入不生效），留证必须走 NoteDiagnosis
        Logger.NoteDiagnosis($"更新进度窗：收到用户的关闭请求（{how}），已忽略 —— 过程结束时会由代码关掉；"
                           + "想中止请用窗口里的「取消下载」");
    }
}
