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
    // ══════════════ 说明页 ══════════════
    private void RenderAbout()
    {
        if (AboutPanel == null) return;
        try
        {
            AboutPanel.Children.Clear();

            static Border AboutCard(Thickness margin)
            {
                var b = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 12, 14, 12),
                    Margin = margin
                };
                DSHGuard.Unified.DshWidgets.BindToken(b, Border.BackgroundProperty, "Brush.Surface.Card", DSHGuard.Unified.DshWidgets.CardBg);
                DSHGuard.Unified.DshWidgets.BindToken(b, Border.BorderBrushProperty, "Brush.Border.Default", DSHGuard.Unified.DshWidgets.Border);
                return b;
            }

            Border Sec(string title, string body)
            {
                var b = AboutCard(new Thickness(0, 0, 0, 12));
                var sp = new StackPanel();
                b.Child = sp;
                sp.Children.Add(SimpleText(title, 13, Color.FromRgb(0x5A, 0xC8, 0xFA), true));
                sp.Children.Add(SimpleText(body, 12, Color.FromRgb(0xC7, 0xC7, 0xCC)));
                return b;
            }

            // 精简后的核心介绍
            AboutPanel.Children.Add(Sec("核心功能",
                "DSH 守护壳提供一键启停引擎、日志管理、快照备份、插件安装和版本管理。\n" +
                "独立运行，不绑定引擎：关掉守护壳不影响已启动的引擎。"));

            // 快捷操作区域
            var quickBox = AboutCard(new Thickness(0, 0, 0, 12));
            var quickSp = new StackPanel();
            quickBox.Child = quickSp;
            quickSp.Children.Add(SimpleText("快捷操作", 13, Color.FromRgb(0x5A, 0xC8, 0xFA), true));
            
            var linksGrid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            linksGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            linksGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            linksGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            linksGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var configBtn = CreateLinkButton("打开配置目录", "config");
            Grid.SetColumn(configBtn, 0);
            Grid.SetRow(configBtn, 0);
            linksGrid.Children.Add(configBtn);

            var profileBtn = CreateLinkButton("打开引擎目录", "profile");
            Grid.SetColumn(profileBtn, 1);
            Grid.SetRow(profileBtn, 0);
            profileBtn.Margin = new Thickness(8, 0, 0, 0);
            linksGrid.Children.Add(profileBtn);

            var logsBtn = CreateLinkButton("打开日志目录", "logs");
            Grid.SetColumn(logsBtn, 0);
            Grid.SetRow(logsBtn, 1);
            logsBtn.Margin = new Thickness(0, 8, 0, 0);
            linksGrid.Children.Add(logsBtn);

            var cacheBtn = CreateLinkButton("打开缓存目录", "cache");
            Grid.SetColumn(cacheBtn, 1);
            Grid.SetRow(cacheBtn, 1);
            cacheBtn.Margin = new Thickness(8, 8, 0, 0);
            linksGrid.Children.Add(cacheBtn);

            quickSp.Children.Add(linksGrid);
            AboutPanel.Children.Add(quickBox);

            // 精简的常见问题
            AboutPanel.Children.Add(Sec("常见问题",
                "· 引擎已在运行？守护壳不会干预，只显示状态。\n" +
                "· 日志为空？正常，只有出错才记录。\n" +
                $"· 插件未生效？{RestartVerb}即可。"));

            // 贡献者
            var contributorsBox = AboutCard(new Thickness(0, 0, 0, 12));
            contributorsBox.Name = "AboutContributors";
            var contributorsSp = new StackPanel { Name = "ContributorsPanel" };
            // 四行共用「名字」那一列的宽度（2.2.1 第一批次）：各行的「——」与说明文字落在同一条竖线上，
            //   名字长短不一也不再参差。共享范围只在这个面板内（SharedSizeGroup 不会串到别处）。
            Grid.SetIsSharedSizeScope(contributorsSp, true);
            contributorsBox.Child = contributorsSp;
            contributorsSp.Children.Add(SimpleText("项目贡献者", 13, Color.FromRgb(0x5A, 0xC8, 0xFA), true));
            // 五行贡献者：**名字本身**可点（打开对应 GitHub 主页），颜色与其余正文一字不差。
            // 用户 2026-10-04 明确要求「变成超链接但颜色不要变、后面的括号与网址去掉、DeepSeek 写大名」：
            //   · 不用 Hyperlink：它自带蓝字 + 下划线（正是"颜色变了"），且它是 FrameworkContentElement、
            //     不在 ThemeManager 那趟遍历里 ⇒ 写死的颜色两套主题一个样，日间在浅底上就糊了；
            //   · 用 TextBlock + 手型光标 + MouseLeftButtonDown ⇒ Foreground 照旧跟着主题映射走。
            var contributorText = Color.FromRgb(0xC7, 0xC7, 0xCC);
            contributorsSp.Children.Add(ContributorLine("gluztm", "https://github.com/gluztm",
                "发起者，总设计者与维护者", contributorText));
            contributorsSp.Children.Add(ContributorLine("Gemini", "https://github.com/gemini-code-assist",
                "主导全仓审计、前端重构与凭据中枢研发", contributorText, neonGemini: true));
            // 2026-10-25 用户定稿（按真实分工、不写具体版本号）：DeepSeek 奠基实现、ChatGPT 辅助
            //   审计与修 bug；Claude 多轮大修与总审计；GLM 参与修复与交叉复核。
            contributorsSp.Children.Add(ContributorLine("DeepSeek", "https://github.com/deepseek-ai",
                "奠基实现，全程参与修复", contributorText));
            contributorsSp.Children.Add(ContributorLine("Claude", "https://github.com/anthropics",
                "多轮大修与总审计", contributorText));
            contributorsSp.Children.Add(ContributorLine("ChatGPT", "https://github.com/openai",
                "辅助审计与缺陷修复", contributorText));
            contributorsSp.Children.Add(ContributorLine("GLM", "https://github.com/zai-org",
                "参与缺陷修复并主导交叉复核", contributorText));
            AboutPanel.Children.Add(contributorsBox);

            // 版本信息
            var versionBox = AboutCard(new Thickness(0, 0, 0, 10));
            var versionSp = new StackPanel();
            versionBox.Child = versionSp;
            versionSp.Children.Add(SimpleText("版本", 13, Color.FromRgb(0x5A, 0xC8, 0xFA), true));
            // 说明页只给人看版本号本身，「（批次 157）」那半段是内部记账，不在这页出现（用户明确要求去掉）。
            // 日志里仍写 GuardVersion.Display（批次留着排查用），只改这一处显示。
            versionSp.Children.Add(SimpleText(GuardVersion.Version, 12, Color.FromRgb(0xC7, 0xC7, 0xCC)));
            var mascotLine = new TextBlock
            {
                Text = Mascot.CurrentLine,
                Foreground = new SolidColorBrush(Mascot.IsEgg ? Mascot.CurrentColor : Color.FromRgb(0xC7, 0xC7, 0xCC)),
                FontSize = Mascot.IsEgg ? Mascot.CurrentFormat.Size : 12,
                FontWeight = Mascot.IsEgg ? Mascot.CurrentFormat.Weight : FontWeights.Normal,
                FontStyle = Mascot.IsEgg && Mascot.CurrentFormat.Italic ? FontStyles.Italic : FontStyles.Normal,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            };
            SetAboutMascotLine(mascotLine);
            versionSp.Children.Add(mascotLine);
            AboutPanel.Children.Add(versionBox);
            ApplyThemeSoon();
        }
        catch (Exception ex) { Logger.LogError("RenderAbout", ex); }
    }

    /// <summary>
    /// 说明页的一行贡献者：<c>· 名字 —— 参与内容</c>。
    ///
    /// **名字可点**（打开对应 GitHub 主页），但**颜色与正文一字不差** —— 用
    /// TextBlock + 手型光标 + <see cref="MouseButtonEventHandler"/>，而不是 WPF 的
    /// <c>Hyperlink</c>：Hyperlink 自带蓝字与下划线（用户明确要求"颜色不要变"），
    /// 且它是 FrameworkContentElement，不在 <c>ThemeManager</c> 那趟遍历里 ⇒ 写死的颜色
    /// 两套主题一个样，日间会在浅底上糊掉。这里 Foreground 照旧用 <see cref="SimpleText"/>
    /// 那条可被映射的灰，切主题跟着变。
    ///
    /// 打开链接一律走 <see cref="OpenExternalLink"/> 那道闸门（github.com 在白名单内），
    /// 不绕开它去直接拉浏览器。
    /// </summary>
    private TextBlock? _aboutGeminiDot;
    private TextBlock? _aboutGeminiText;
    private TextBlock? _aboutGeminiTail;

    /// <summary>
    /// 按当前主题刷新「项目贡献者」中 Gemini 整行（圆点 + 名字 + 职责说明）的连贯霓虹流光渐变字效，
    /// 并同步重启 WPF 位移循环动画；不改 ThemeManager 静态双射映射表，避免日夜刷色冲突。
    /// </summary>
    internal void ApplyGeminiNeonPalette(bool dark)
    {
        if (_aboutGeminiText == null) return;
        try
        {
            const double period = 280.0;
            GradientStop[] MakeStops() => dark
                ? new[]
                {
                    new GradientStop(Color.FromRgb(0x38, 0xBD, 0xF8), 0.00), // 霓虹冰青
                    new GradientStop(Color.FromRgb(0x60, 0xA5, 0xFA), 0.25), // 电光星蓝
                    new GradientStop(Color.FromRgb(0xC0, 0x84, 0xFC), 0.50), // 星云亮紫
                    new GradientStop(Color.FromRgb(0xF4, 0x72, 0xB6), 0.75), // 极光霓虹粉
                    new GradientStop(Color.FromRgb(0x38, 0xBD, 0xF8), 1.00), // 首尾闭环
                }
                : new[]
                {
                    new GradientStop(Color.FromRgb(0x02, 0x84, 0xC7), 0.00), // 浅底高对比深青蓝
                    new GradientStop(Color.FromRgb(0x25, 0x63, 0xEB), 0.25), // Gemini 蓝
                    new GradientStop(Color.FromRgb(0x93, 0x33, 0xEA), 0.50), // 霓虹紫
                    new GradientStop(Color.FromRgb(0xE1, 0x1D, 0x48), 0.75), // 霓虹品红
                    new GradientStop(Color.FromRgb(0x02, 0x84, 0xC7), 1.00), // 首尾闭环
                };

            LinearGradientBrush MakeSpanBrush(double phaseOffset)
            {
                var brush = new LinearGradientBrush(new GradientStopCollection(MakeStops()),
                    new Point(0, 0), new Point(period, 0))
                {
                    MappingMode = BrushMappingMode.Absolute,
                    SpreadMethod = GradientSpreadMethod.Repeat
                };
                var shift = new TranslateTransform(phaseOffset, 0);
                brush.Transform = shift;
                shift.BeginAnimation(TranslateTransform.XProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(
                        phaseOffset, phaseOffset + period, TimeSpan.FromSeconds(2.8))
                    {
                        RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
                    });
                return brush;
            }

            if (_aboutGeminiDot != null) _aboutGeminiDot.Foreground = MakeSpanBrush(0.0);
            _aboutGeminiText.Foreground = MakeSpanBrush(-10.0);
            if (_aboutGeminiTail != null) _aboutGeminiTail.Foreground = MakeSpanBrush(-76.0);
        }
        catch (Exception ex) { Logger.LogError("ApplyGeminiNeonPalette", ex); }
    }

    private Grid ContributorLine(string name, string url, string role, Color color, bool neonGemini = false)
    {
        // 两列：第 0 列「· 名字」（同组各行共用宽度，见 ContributorsPanel 的 IsSharedSizeScope），第 1 列「—— 说明」。
        //   每行仍是不换行的单行：说明文字过长会被卡片边缘截断，所以措辞要按"一行写得下"来控制长度。
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "ContributorName" });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var head = new StackPanel { Orientation = Orientation.Horizontal };   // 名字靠左、命中框只有文字那么宽
        var dot = SimpleText("· ", 12, color);
        dot.Margin = new Thickness(0);
        head.Children.Add(dot);
        var nameText = SimpleText(name, 12, color);
        nameText.Margin = new Thickness(0);
        nameText.Cursor = Cursors.Hand;
        nameText.ToolTip = url;                      // 网址只进悬停提示，界面上不出现
        nameText.MouseLeftButtonDown += (_, _) => OpenExternalLink(url, "说明页贡献者 " + name);
        var tail = SimpleText(" —— " + role, 12, color);
        tail.Margin = new Thickness(0);
        if (neonGemini)
        {
            dot.FontWeight = FontWeights.SemiBold;
            nameText.FontWeight = FontWeights.Bold;
            tail.FontWeight = FontWeights.Medium;
            head.Children.Add(nameText);
            _aboutGeminiDot = dot;
            _aboutGeminiText = nameText;
            _aboutGeminiTail = tail;
            ApplyGeminiNeonPalette(ThemeManager.IsDark);
        }
        else
        {
            head.Children.Add(nameText);
        }
        Grid.SetColumn(head, 0);
        Grid.SetColumn(tail, 1);
        row.Children.Add(head);
        row.Children.Add(tail);
        return row;
    }

    private Border CreateLinkButton(string text, string tag)
    {
        var btn = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 8),
            Cursor = Cursors.Hand,
            Tag = tag
        };
        DSHGuard.Unified.DshWidgets.BindToken(btn, Border.BorderBrushProperty, "Brush.Border.Default", DSHGuard.Unified.DshWidgets.Border);
        btn.MouseLeftButtonDown += QuickLink_Click;
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0xC8, 0xFA)),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        btn.Child = tb;
        return btn;
    }

    private void QuickLink_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border btn || btn.Tag is not string tag) return;
        try
        {
            string path = tag switch
            {
                "config" => GuardPaths.ConfigDir,
                "profile" => GuardPaths.ProfileDir,
                "logs" => GuardPaths.LogDir,
                "cache" => GuardPaths.CacheDir,
                _ => ""
            };
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true,
                    Verb = "open"
                });
            }
        }
        catch (Exception ex)
        {
            Logger.LogError($"QuickLink_Click({tag})", ex);
        }
    }

    // ══════════════ 设置页：常规（启动命令）/ 路径 ══════════════
    /// <summary>
    /// 「启动方式」一栏的用户可见口径：正文只说明"这一次按什么方式启动"，
    /// 完整命令行（<c>npx --yes …</c>）收进悬停 —— 界面上不出现命令行是本项目的既定规矩，
    /// 而技术细节本就该放悬停或日志；悬停里照旧给得出完整命令，排查能力不受影响。
    /// （「设置 → 路径」那几行路径输入框是有意保留的例外：那一页本来就是给用户看/改路径的，不走这里。）
    /// </summary>
    private void FillLaunchPreview(string? baseCommand)
    {
        LaunchPreviewText.Text = string.IsNullOrWhiteSpace(baseCommand)
            ? "实际启动：使用当前版本策略自动生成的命令"
            : "实际启动：使用你在上方填写的启动方式";
        LaunchPreviewText.ToolTip = "本次启动将执行：\n" + ProcessManager.BuildArgs(_port, baseCommand);

        LaunchPolicyText.Text = "当前版本策略：" + VersionMemory.PolicyText;
        // 「留空时的自动命令」原先直接拼在正文里（完整命令行），改为悬停给全文
        LaunchPolicyText.ToolTip = "留空时自动生成的命令：\n" + VersionMemory.LaunchCommand;
    }

    private void RefreshSettingsView()
    {
        try
        {
            LaunchCommandBox.Text = _settings.LaunchCommand ?? "";
            FillLaunchPreview(_settings.LaunchCommand);
            RefreshEnvInfo();      // 填充「路径」页
            RefreshCacheInfo();    // 填充「常规」页的缓存占用
            RefreshAdvancedSettings(); // 填充「高级」页
            ShowSettingsPage(_settingsTab); // 停在当前二级标签（常规 / 路径 / 版本 / 高级）
        }
        catch (Exception ex) { Logger.LogError("RefreshSettingsView", ex); }
    }

    private void RefreshAdvancedSettings()
    {
        try
        {
            if (RegistryBox != null) RegistryBox.Text = _settings.Registry ?? "";
            if (RegistryDesktopBox != null) RegistryDesktopBox.Text = _settings.RegistryDesktop ?? "";
            if (SnapshotKeepBox != null) SnapshotKeepBox.Text = _settings.AutoSnapshotKeep.ToString();
            if (SnapshotKeepDesktopBox != null) SnapshotKeepDesktopBox.Text = _settings.AutoSnapshotKeepDesktop.ToString();
            RefreshGitHubModeRow();     // 2.3.1：GitHub 访问策略那一行（文字 / 说明 / 悬停都跟着设置走）
        }
        catch (Exception ex) { Logger.LogError("RefreshAdvancedSettings", ex); }
    }

    // ═══ 设置页二级标签：常规 / 路径 / 版本 / 高级 ═══
    private void SettingsTab_General(object sender, MouseButtonEventArgs e) => ShowSettingsPage(SettingsTab.General);
    private void SettingsTab_Paths(object sender, MouseButtonEventArgs e) => ShowSettingsPage(SettingsTab.Paths);
    private void SettingsTab_Version(object sender, MouseButtonEventArgs e) => ShowSettingsPage(SettingsTab.Version);
    private void SettingsTab_Advanced(object sender, MouseButtonEventArgs e) => ShowSettingsPage(SettingsTab.Advanced);

    private void ShowSettingsPage(SettingsTab tab)
    {
        try
        {
            _settingsTab = tab;

            SettingsPageGeneral.Visibility = tab == SettingsTab.General ? Visibility.Visible : Visibility.Collapsed;
            SettingsPagePaths.Visibility = tab == SettingsTab.Paths ? Visibility.Visible : Visibility.Collapsed;
            SettingsPageVersion.Visibility = tab == SettingsTab.Version ? Visibility.Visible : Visibility.Collapsed;
            SettingsPageAdvanced.Visibility = tab == SettingsTab.Advanced ? Visibility.Visible : Visibility.Collapsed;

            static void StyleTab(Border b, TextBlock t, bool active)
            {
                b.Background = new SolidColorBrush(active
                    ? Color.FromRgb(0x00, 0x7A, 0xFF) : Colors.Transparent);
                t.Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
                t.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }

            StyleTab(SettingsTabGeneral, SettingsTabGeneralText, tab == SettingsTab.General);
            StyleTab(SettingsTabPaths, SettingsTabPathsText, tab == SettingsTab.Paths);
            StyleTab(SettingsTabVersion, SettingsTabVersionText, tab == SettingsTab.Version);
            StyleTab(SettingsTabAdvanced, SettingsTabAdvancedText, tab == SettingsTab.Advanced);

            if (tab == SettingsTab.Paths) RefreshEnvInfo();
            if (tab == SettingsTab.Version)
            {
                RenderVersionView();
                _ = RefreshVersionAsync();      // 首次进来顺带查一次最新版
            }
            if (tab == SettingsTab.Advanced) RefreshAdvancedSettings();
            // 页面刚由折叠变为可见时其内容可能才挂上可视化树，补刷一次主题
            ApplyThemeSoon();
        }
        catch (Exception ex) { Logger.LogError("ShowSettingsPage", ex); }
    }

    /// <summary>版本页「手动固定版本」的版本标签：点击后固定该版本，并弹出确认。</summary>
    private void PinChip_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (sender is not Border b || b.Tag is not string version) return;
            if (version == VersionMemory.Pin && VersionMemory.IsManualPin)
            {
                Logger.Log($"已是手动固定的版本 {version}，无需重复固定");
                return;
            }
            var r = GuardDialog.Show(
                $"手动固定版本设为 {version}？\n\n" +
                "· 之后守护壳启动引擎将使用该版本，不再自动切换\n" +
                "· 自动固定（运行成功即记住）不会覆盖此选择\n" +
                "· 如需变更，点「改回自动管理」或「不固定，跟随最新版」\n\n" +
                "（仅影响守护壳自身启动的引擎；从其他方式启动的引擎不受影响）",
                "手动固定版本", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;

            VersionMemory.PinTo(version);
            // 与「固定版本」按钮同一档口径：没写进去就不能说"已手动固定"
            var chipOutcome = VersionMemoryOutcome($"已手动固定 DSH 版本 {version}");
            AddEvent(chipOutcome.Text, chipOutcome.Kind);
            // 右侧卡与版本页必须同时刷新：只刷页面会出现"卡片还写着旧版本"的不同步（现场反馈）
            UpdateVersionCard();
            RenderVersionView();
        }
        catch (Exception ex) { Logger.LogError("PinChip_Click", ex); }
    }

    /// <summary>设置 -> 常规：清空 cache 目录，不改动配置。</summary>
    private void ClearCache_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            long size = GuardPaths.CacheBytes();
            if (size <= 0)
            {
                GuardDialog.Show("缓存为空，无需清理。", "清理缓存", MessageBoxButton.OK, MessageBoxImage.Information);
                RefreshCacheInfo();
                return;
            }
            var r = GuardDialog.Show(
                $"确认清理缓存？将删除以下内容（共 {GuardPaths.HumanSize(size)}）：\n\n" +
                "· 插件目录缓存（下次打开「寻找插件」时重新获取）\n" +
                "· 插件截图缓存（下次查看时重新下载）\n\n" +
                "不受影响：设置、版本固定、快照、日志。\n\n" +
                "（缓存位置可在「设置 → 路径」页查看）",
                "清理缓存", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;

            long freed = GuardPaths.ClearCache();
            ResetImageFailures();
            ResetImageMemoryCache();
            _market = null;                       // 下次进「寻找插件」重新拉目录
            AddEvent($"已清理缓存，释放 {GuardPaths.HumanSize(freed)}");
            RefreshCacheInfo();
            GuardDialog.Show($"清理完成，已释放 {GuardPaths.HumanSize(freed)}。", "清理缓存",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Logger.LogError("ClearCache_Click", ex);
            AddEvent("清理缓存失败，缓存未清理干净；" + LogPromise("详细原因已记入日志，可在「日志」页查看。"), EventKind.Bad);
            GuardDialog.Show("清理缓存出现错误，部分内容可能未能删除。请关闭占用缓存的程序后重试。\n\n"
                + LogPromise("详细原因已记入日志，可在「日志」页查看。"),
                "清理缓存", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>设置 -> 常规：刷新缓存占用显示。</summary>
    private void RefreshCacheInfo()
    {
        try
        {
            if (CacheInfoText == null) return;
            long size = GuardPaths.CacheBytes();
            CacheInfoText.Text = size > 0
                ? $"当前占用 {GuardPaths.HumanSize(size)}"
                : "当前没有缓存";
            CacheInfoText.ToolTip = "缓存位置：" + GuardPaths.CacheDir;
        }
        catch (Exception ex) { Logger.LogError("RefreshCacheInfo", ex); }
    }

    /// <summary>路径行尾「...」：在资源管理器中打开对应位置（目标由 Tag 决定）。</summary>
    private void OpenPath_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (sender is not Border b || b.Tag is not string tag) return;

            string? target = tag switch
            {
                "exe" => AppContext.BaseDirectory,
                "logs" => Logger.OpenLogFolderPath,
                "snap" => SnapshotManager.SnapshotRoot,
                "profile" => PluginManager.WebProfileDir,
                // 桌面版两项：安装目录可能未设置（空串），此时 OpenPath 直接返回、不打开任何窗口
                "desktop-install" => GuardPaths.DesktopInstallDir,
                "desktop-profile" => GuardPaths.DesktopProfileDir,
                "curlog" => string.IsNullOrEmpty(Logger.CurrentLogFile)
                    ? Logger.OpenLogFolderPath : Logger.CurrentLogFile,
                "config" => GuardPaths.ConfigDir,
                "cache" => GuardPaths.CacheDir,
                _ => null
            };
            if (string.IsNullOrEmpty(target)) return;

            bool isFile = File.Exists(target);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = isFile ? $"/select,\"{target}\"" : $"\"{target}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex) { Logger.LogError("OpenPath_Click", ex); }
    }

    private void SaveLaunch_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            _settings.LaunchCommand = SettingsManager.NormalizeLaunch(LaunchCommandBox.Text);
            _settings.Save();
            LaunchCommandBox.Text = _settings.LaunchCommand;
            FillLaunchPreview(_settings.LaunchCommand);
            // 先取结果再报：写盘失败时事件栏与弹窗都改口径，不再说"已保存"（否则下次启动用的是旧命令）
            var launchOutcome = SettingsOutcome("已保存启动命令");
            AddEvent(launchOutcome.Text, launchOutcome.Kind);
            GuardDialog.Show(launchOutcome.Kind == EventKind.Warn
                    ? SettingsFailText
                    : (_settings.LaunchCommand.Length == 0
                        ? "已保存。留空 = 使用版本策略自动生成的命令，下次启动引擎时生效。"
                        : "已保存。下次启动引擎时生效。"),
                "启动命令", MessageBoxButton.OK,
                launchOutcome.Kind == EventKind.Warn ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }
        catch (Exception ex) { Logger.LogError("SaveLaunch_Click", ex); }
    }

    private void ResetLaunch_Click(object sender, MouseButtonEventArgs e)
    {
        _settings.LaunchCommand = "";
        _settings.Save();
        LaunchCommandBox.Text = "";
        FillLaunchPreview("");
        // 与「保存」同一档口径：没写进去就不能说"已恢复默认"（本处原先没有事件栏文案，成功时照样不加）
        var resetOutcome = SettingsOutcome("已恢复默认（按版本策略自动生成命令）。");
        if (resetOutcome.Kind == EventKind.Warn) AddEvent(resetOutcome.Text, resetOutcome.Kind);
        GuardDialog.Show(resetOutcome.Text, "启动命令", MessageBoxButton.OK,
            resetOutcome.Kind == EventKind.Warn ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    // ══════════════ 路径设置（可直接编辑 / 用「...」选择文件夹） ══════════════
    private void PickPath_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (sender is not Border b || b.Tag is not string tag) return;

            string current = tag switch
            {
                "logs" => PathLogsBox.Text,
                "snap" => PathSnapBox.Text,
                "diag" => PathDiagBox.Text,
                "profile" => PathProfileBox.Text,
                "desktop-install" => PathDesktopInstallBox.Text,
                "desktop-profile" => PathDesktopProfileBox.Text,
                _ => ""
            };

            using var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "选择目录",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true
            };
            if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
                dlg.SelectedPath = current;

            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                ApplyPathChoice(tag, dlg.SelectedPath);
        }
        catch (Exception ex) { Logger.LogError("PickPath_Click", ex); }
    }

    private void PathBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb) SavePathFromBox(tb);
    }

    private void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox tb) SavePathFromBox(tb);
    }

    private void SavePathFromBox(TextBox tb)
    {
        string tag = ReferenceEquals(tb, PathLogsBox) ? "logs"
                   : ReferenceEquals(tb, PathSnapBox) ? "snap"
                   : ReferenceEquals(tb, PathDiagBox) ? "diag"
                   : ReferenceEquals(tb, PathProfileBox) ? "profile"
                   : ReferenceEquals(tb, PathDesktopInstallBox) ? "desktop-install"
                   : ReferenceEquals(tb, PathDesktopProfileBox) ? "desktop-profile" : "";
        if (tag.Length == 0) return;
        ApplyPathChoice(tag, tb.Text ?? "", showMessage: false);
    }

    /// <summary>写入路径设置并立即生效（重新 Apply 到 GuardPaths），随后刷新显示。</summary>
    private void ApplyPathChoice(string tag, string value, bool showMessage = true)
    {
        try
        {
            value = (value ?? "").Trim().Trim('"');

            switch (tag)
            {
                case "logs": _settings.PathLogs = value; break;
                case "snap": _settings.PathSnapshots = value; break;
                case "diag": _settings.PathDiagnostics = value; break;
                case "profile": _settings.PathProfile = value; break;
                case "desktop-install": _settings.PathDesktopInstall = value; break;
                case "desktop-profile": _settings.PathDesktopProfile = value; break;
                default: return;
            }
            _settings.Save();

            GuardPaths.Apply(_settings.PathLogs, _settings.PathSnapshots, _settings.PathProfile,
                             _settings.PathDesktopInstall, _settings.PathDesktopProfile);
            RefreshEnvInfo();
            // 先取结果再报：路径没写进设置时，重启后会回到旧路径，界面不能说"已更新"
            // 事件栏只写路径页上的中文标签（原先直接拼内部 tag：logs / snap / diag / profile —— 那是内部标识）
            string pathLabel = tag switch
            {
                "logs" => "记录位置",
                "snap" => "快照位置",
                "diag" => "诊断输出",
                "profile" => "引擎配置",
                "desktop-install" => "桌面版安装目录",
                "desktop-profile" => "桌面版插件目录",
                _ => "路径"
            };
            var pathOutcome = SettingsOutcome($"路径已更新（{pathLabel}）");
            AddEvent(pathOutcome.Text, pathOutcome.Kind);

            if (showMessage)
                GuardDialog.Show(pathOutcome.Kind == EventKind.Warn
                        ? SettingsFailText
                        : "已保存并立即生效。\n\n（留空 = 使用默认探测位置）", "路径设置",
                    MessageBoxButton.OK,
                    pathOutcome.Kind == EventKind.Warn ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }
        catch (Exception ex) { Logger.LogError("ApplyPathChoice", ex); }
    }

}
