#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DSHGuard.Unified;

namespace DSHGuard;

public partial class MainWindow
{
    private enum UsageSubTab { Overview, Requests, Cost, Models, Pricing }
    private enum UsageCostMetric { Cost, Requests, RealTokens, CacheHit }
    private enum UsageDistMetric { Tokens, Cost, Requests }
    private enum UsageGroupTab { Requests, Providers, Models }

    private UsageSubTab _usageSubTab = UsageSubTab.Overview;
    private string _usageRange = "all";
    private string _usageProject = "all";
    private UsageCostMetric _usageCostMetric = UsageCostMetric.Cost;
    private UsageGroupTab _usageGroupTab = UsageGroupTab.Requests;

    // Requests sub-tab state
    private UsageGroupTab _usageReqViewTab = UsageGroupTab.Requests;
    private string _usageReqStatus = "all"; // all | ok | error
    private string _usageReqProvider = "all";
    private string _usageReqSearch = "";
    private bool _usageReqCompactCols;
    private int _usageReqPage = 1;
    private const int UsageReqPageSize = 25;
    private string? _usageSelectedReqId;
    private StackPanel? _usageReqBodyHost;

    // Pricing & interactive calculator drafts
    private DshUsagePricing.PricingConfig _usagePricing = new();
    private string _usageFxDraft = "7.2";
    private string _usageMultProvDraft = "deepseek-official";
    private string _usageMultValDraft = "1.0";
    private string _usageOvKeyDraft = "";
    private string _usageOvCurDraft = "USD";
    private string _usageOvInDraft = "0";
    private string _usageOvOutDraft = "0";
    private string _usageOvCrDraft = "0";
    private string _usageOvCwDraft = "0";
    private bool _usageOvFreeDraft;

    private string _usageCalcModel = "deepseek-v4.1-flash";
    private string _usageCalcProvider = "deepseek";
    private string _usageCalcPeakMode = "auto";
    private string _usageCalcIn = "10000";
    private string _usageCalcOut = "2000";
    private string _usageCalcCr = "100000";
    private string _usageCalcCw = "0";
    private string _usageCalcMult = "1.0";
    private StackPanel? _usageCalcResultHost;

    private DshUsageStats.UsageSnapshot? _usageSnapshot;
    private bool _usageLoading;
    private string? _usageError;
    private int _usageReqSeq;
    private bool _usageUpdatingCombo;
    private bool _usageLastRenderedDark = true;
    private bool _usageRendering;
    private int _usageRenderCount;
    private UsageDistMetric _usageDistMetric = UsageDistMetric.Tokens;
    private string _usageDistGrain = "30d";
    private string _usageSelectedBarKey = "";
    private bool _usageBarDrillOpen;
    private bool _usageScopeOpen;
    private int _usageDistBarCount;
    private TextBlock? _usageDistReadoutTb;
    private StackPanel? _usageDistDetailHost;
    private StackPanel? _usageScopeMetaHost;
    private ScrollViewer? _usageListScroll;
    private FrameworkElement? _usageListContent;
    private double _usageListReservedOverhead;
    private double _usageListMinMaxHeight;
    private double _usageListMinWidth;

    private void UsageButton_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ShowView(GuardView.Usage);
    }

    private void UsageRefreshBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _ = RefreshUsageAsync(forceRefresh: true);
    }

    /// <summary>主题切换后若正在看「用量」页且主题极性确实改变，按新主题重画热力图与图表底色（只画一次，绝不循环触发 ApplyTheme）。</summary>
    internal void ReRenderUsageIfThemeChanged(bool dark)
    {
        if (_currentView == GuardView.Usage && _usageSnapshot != null && dark != _usageLastRenderedDark)
            RenderUsageView();
    }

    private async Task RefreshUsageAsync(bool forceRefresh)
    {
        int seq = Interlocked.Increment(ref _usageReqSeq);
        _usageLoading = true;
        _usageError = null;
        string range = _usageRange;
        string project = _usageProject;
        if (_usageSnapshot == null) RenderUsageView();

        try
        {
            var cfg = DshUsagePricing.Load(GuardPaths.DshHome);
            var snap = await Task.Run(() =>
                DshUsageStats.Collect(
                    dshHome: GuardPaths.DshHome,
                    cacheDir: GuardPaths.CacheDir,
                    range: range,
                    project: project,
                    forceRefresh: forceRefresh,
                    limitLogs: 200,
                    syncViaNode: true,
                    pricingConfigOverride: cfg)).ConfigureAwait(false);

            await Dispatcher.InvokeAsync(() =>
            {
                if (seq != Volatile.Read(ref _usageReqSeq)) return;
                _usagePricing = cfg;
                _usageFxDraft = cfg.UsdToCnyRate.ToString("0.####", CultureInfo.InvariantCulture);
                _usageSnapshot = snap;
                _usageProject = string.IsNullOrEmpty(snap.Project) ? "all" : snap.Project;
                _usageLoading = false;
                _usageError = null;
                RenderUsageView();
            });
        }
        catch (Exception ex)
        {
            Logger.LogError("RefreshUsageAsync", ex);
            await Dispatcher.InvokeAsync(() =>
            {
                if (seq != Volatile.Read(ref _usageReqSeq)) return;
                _usageLoading = false;
                _usageError = ex.Message;
                RenderUsageView();
            });
        }
    }

    private void SaveUsagePricingAndRefresh(bool reCollectFromDisk = true)
    {
        _usagePricing = DshUsagePricing.Save(_usagePricing, GuardPaths.DshHome);
        _usageFxDraft = _usagePricing.UsdToCnyRate.ToString("0.####", CultureInfo.InvariantCulture);
        if (reCollectFromDisk)
            _ = RefreshUsageAsync(forceRefresh: false);
        else
            RenderUsageView();
    }

    internal void RenderUsageView()
    {
        if (UsageRoot == null || _usageRendering) return;
        _usageRendering = true;
        try
        {
            _usageLastRenderedDark = ThemeManager.IsDark;
            _usageRenderCount++;
            UsageRoot.Children.Clear();
            _usageReqBodyHost = null;
            _usageCalcResultHost = null;
            _usageDistReadoutTb = null;
            _usageDistDetailHost = null;
            _usageScopeMetaHost = null;
            _usageListScroll = null;
            _usageListContent = null;
            _usageDistBarCount = 0;

            var snap = _usageSnapshot;
            if (UsageHeaderSummary != null)
            {
                if (_usageLoading && snap == null)
                    UsageHeaderSummary.Text = "正在扫描本机 DSH 会话遥测与请求日志...";
                else if (snap != null)
                {
                    int reqTot = snap.AllRequests?.Count ?? snap.RecentRequests.Count;
                    UsageHeaderSummary.Text = string.Create(CultureInfo.InvariantCulture,
                        $"仅统计 DSH · {snap.Sessions:N0} 会话 · {reqTot:N0} 条日志 · 汇率 {snap.UsdToCnyRate:0.##}");
                }
                else if (!string.IsNullOrEmpty(_usageError))
                    UsageHeaderSummary.Text = "读取本机 DSH 用量统计失败";
            }

            UsageRoot.Children.Add(BuildUsageFilterBar(snap));

            if (!string.IsNullOrEmpty(_usageError) && snap == null)
            {
                var retry = DshWidgets.SmallButton("重新扫描", "primary");
                retry.Click += (_, _) => _ = RefreshUsageAsync(forceRefresh: true);
                UsageRoot.Children.Add(DshWidgets.EmptyState("读取本机 DSH 用量失败", _usageError!, retry));
                return;
            }

            if (snap == null && _usageSubTab != UsageSubTab.Pricing)
            {
                UsageRoot.Children.Add(DshWidgets.Card(
                    DshWidgets.Text("正在汇总 ~/.dsh 本机 DSH 会话 Token、请求日志与成本统计...", 12.5, DshWidgets.TextSecondary)));
                return;
            }

            if (snap != null && snap.ScannedFiles == 0 && snap.Sessions == 0 && _usageSubTab != UsageSubTab.Pricing)
            {
                var emptyBtn = DshWidgets.SmallButton("刷新统计", "normal");
                emptyBtn.Click += (_, _) => _ = RefreshUsageAsync(forceRefresh: true);
                UsageRoot.Children.Add(DshWidgets.EmptyState(
                    "暂无本机 DSH 会话用量记录",
                    "请先在 DSH 中进行一次对话并等待会话落盘后再查看。",
                    emptyBtn));
                return;
            }

            switch (_usageSubTab)
            {
                case UsageSubTab.Requests:
                    RenderUsageRequestsSection(snap!);
                    break;
                case UsageSubTab.Cost:
                    RenderUsageCostSection(snap!);
                    break;
                case UsageSubTab.Models:
                    RenderUsageModelsSection(snap!);
                    break;
                case UsageSubTab.Pricing:
                    RenderUsagePricingSection(snap);
                    break;
                default:
                    RenderUsageOverviewSection(snap!);
                    break;
            }
            ButtonFx.Wire(UsageRoot);
        }
        catch (Exception ex)
        {
            Logger.LogError("RenderUsageView", ex);
        }
        finally
        {
            _usageRendering = false;
        }
    }

    private UIElement BuildUsageFilterBar(DshUsageStats.UsageSnapshot? snap)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 0, 8, 10) };

        // 第一行：左 4 胶囊子页签（概览 | 请求日志 | 成本 | 计费），右 时间范围（全部 | 30天 | 7天 | 24h）
        var row1 = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var subTrack = BuildCapsuleTrack();
        var subPanel = new StackPanel { Orientation = Orientation.Horizontal };
        subPanel.Children.Add(BuildSegmentBtn("概览", _usageSubTab == UsageSubTab.Overview, () =>
        {
            _usageSubTab = UsageSubTab.Overview;
            RenderUsageView();
        }, compact: true));
        subPanel.Children.Add(BuildSegmentBtn("请求日志", _usageSubTab == UsageSubTab.Requests, () =>
        {
            _usageSubTab = UsageSubTab.Requests;
            RenderUsageView();
        }, compact: true));
        subPanel.Children.Add(BuildSegmentBtn("成本", _usageSubTab == UsageSubTab.Cost || _usageSubTab == UsageSubTab.Models, () =>
        {
            _usageSubTab = UsageSubTab.Cost;
            RenderUsageView();
        }, compact: true));
        subPanel.Children.Add(BuildSegmentBtn("计费", _usageSubTab == UsageSubTab.Pricing, () =>
        {
            _usageSubTab = UsageSubTab.Pricing;
            RenderUsageView();
        }, compact: true));
        subTrack.Child = subPanel;
        Grid.SetColumn(subTrack, 0);
        row1.Children.Add(subTrack);

        var rangeTrack = BuildCapsuleTrack();
        var rangePanel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, key) in new[]
        {
            ("全部", "all"),
            ("30天", "30d"),
            ("7天", "7d"),
            ("24h", "24h"),
        })
        {
            string k = key;
            rangePanel.Children.Add(BuildSegmentBtn(label, string.Equals(_usageRange, k, StringComparison.Ordinal), () =>
            {
                if (string.Equals(_usageRange, k, StringComparison.Ordinal)) return;
                _usageRange = k;
                _usageReqPage = 1;
                _usageSelectedBarKey = "";
                _usageBarDrillOpen = false;
                _usageDistGrain = k switch
                {
                    "24h" => "24h",
                    "7d" => "7d",
                    "30d" => "30d",
                    _ => string.Equals(_usageDistGrain, "12w", StringComparison.Ordinal) ? "12w" : "30d",
                };
                _ = RefreshUsageAsync(forceRefresh: false);
            }, compact: true));
        }
        rangeTrack.Child = rangePanel;
        Grid.SetColumn(rangeTrack, 2);
        row1.Children.Add(rangeTrack);
        outer.Children.Add(row1);

        // 第二行：左 项目下拉 + 右 快捷币种胶囊 ($ USD | ¥ CNY) & 仅 DSH 标注
        var row2 = new Grid();
        row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var projLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var projLbl = DshWidgets.Text("项目", 11.5, DshWidgets.TextSecondary);
        projLbl.VerticalAlignment = VerticalAlignment.Center;
        projLbl.Margin = new Thickness(2, 0, 7, 0);
        projLeft.Children.Add(projLbl);

        var items = new List<(string Label, string Key)>
        {
            (snap != null && snap.Projects.Count > 0
                ? string.Create(CultureInfo.InvariantCulture, $"全部项目 ({snap.Projects.Count})")
                : "全部项目", "all")
        };
        if (snap != null)
        {
            foreach (var p in snap.Projects)
                items.Add((string.Create(CultureInfo.InvariantCulture, $"{p.Name} ({p.Count})"), p.Name));
        }

        _usageUpdatingCombo = true;
        var combo = DshWidgets.Combo();
        combo.Width = 190;
        combo.Height = 29;
        int selectedIdx = 0;
        for (int i = 0; i < items.Count; i++)
        {
            combo.Items.Add(new ComboBoxItem { Content = items[i].Label, Tag = items[i].Key });
            if (string.Equals(items[i].Key, _usageProject, StringComparison.Ordinal))
                selectedIdx = i;
        }
        combo.SelectedIndex = selectedIdx;
        _usageUpdatingCombo = false;
        combo.SelectionChanged += (_, _) =>
        {
            if (_usageUpdatingCombo) return;
            if (combo.SelectedItem is ComboBoxItem cbi && cbi.Tag is string key &&
                !string.Equals(key, _usageProject, StringComparison.Ordinal))
            {
                _usageProject = key;
                _usageReqPage = 1;
                _usageSelectedBarKey = "";
                _usageBarDrillOpen = false;
                _ = RefreshUsageAsync(forceRefresh: false);
            }
        };
        projLeft.Children.Add(combo);
        Grid.SetColumn(projLeft, 0);
        row2.Children.Add(projLeft);

        var rightBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var scopeHint = DshWidgets.Text("仅 DSH 本机", 10.5, DshWidgets.TextTertiary);
        scopeHint.VerticalAlignment = VerticalAlignment.Center;
        scopeHint.Margin = new Thickness(0, 0, 8, 0);
        scopeHint.ToolTip = "严格只统计本机 DSH 会话（不含其他 AI 工具及云端）";
        rightBar.Children.Add(scopeHint);

        string curCurrency = snap?.Currency ?? _usagePricing.Currency;
        var curTrack = BuildCapsuleTrack();
        var curPanel = new StackPanel { Orientation = Orientation.Horizontal };
        curPanel.Children.Add(BuildSegmentBtn("$", string.Equals(curCurrency, "USD", StringComparison.OrdinalIgnoreCase), () =>
        {
            if (string.Equals(_usagePricing.Currency, "USD", StringComparison.OrdinalIgnoreCase)) return;
            _usagePricing.Currency = "USD";
            SaveUsagePricingAndRefresh(reCollectFromDisk: _usageSnapshot != null);
        }, compact: true));
        curPanel.Children.Add(BuildSegmentBtn("¥", string.Equals(curCurrency, "CNY", StringComparison.OrdinalIgnoreCase), () =>
        {
            if (string.Equals(_usagePricing.Currency, "CNY", StringComparison.OrdinalIgnoreCase)) return;
            _usagePricing.Currency = "CNY";
            SaveUsagePricingAndRefresh(reCollectFromDisk: _usageSnapshot != null);
        }, compact: true));
        curTrack.Child = curPanel;
        rightBar.Children.Add(curTrack);

        Grid.SetColumn(rightBar, 2);
        row2.Children.Add(rightBar);

        outer.Children.Add(row2);
        return outer;
    }

    private static Border BuildCapsuleTrack()
    {
        var track = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(2.5),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DshWidgets.BindToken(track, Border.BackgroundProperty, "Brush.Surface.Track", Color.FromArgb(0x28, 0x18, 0x1A, 0x22));
        DshWidgets.BindToken(track, Border.BorderBrushProperty, "Brush.Border.Subtle", DshWidgets.Divider);
        return track;
    }

    private static Button BuildSegmentBtn(string label, bool active, Action onClick, bool compact = false)
    {
        var btn = new Button
        {
            Content = label,
            FontSize = compact ? 11 : 11.5,
            FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
            Padding = compact ? new Thickness(7, 3.5, 7, 3.5) : new Thickness(9, 4, 9, 4),
            MinHeight = 23,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            FocusVisualStyle = null,
            Margin = new Thickness(1, 0, 1, 0),
        };
        if (active)
        {
            DshWidgets.BindToken(btn, Control.BackgroundProperty, "Brush.Surface.Button", DshWidgets.ButtonBg);
            DshWidgets.BindToken(btn, Control.ForegroundProperty, "Brush.Text.Primary", DshWidgets.TextPrimary);
        }
        else
        {
            btn.Background = Brushes.Transparent;
            DshWidgets.BindToken(btn, Control.ForegroundProperty, "Brush.Text.Secondary", DshWidgets.TextSecondary);
        }
        RoundBtn.Apply(btn);
        ButtonFx.Wire(btn);
        btn.Click += (_, _) => onClick();
        return btn;
    }


    private static string FormatLocalRowTime(long unixMs, bool timeOnly)
    {
        if (unixMs <= 0) return "—";
        try
        {
            var dt = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
            return dt.ToString(timeOnly ? "HH:mm:ss" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        catch
        {
            return "—";
        }
    }

    private static StackPanel BuildLabeledField(string label, FrameworkElement control, Thickness margin)
    {
        var box = new StackPanel { Margin = margin };
        var lbl = DshWidgets.Text(label, 10, DshWidgets.TextTertiary);
        lbl.Margin = new Thickness(2, 0, 0, 3);
        lbl.TextTrimming = TextTrimming.CharacterEllipsis;
        box.Children.Add(lbl);
        box.Children.Add(control);
        return box;
    }

    // ── 自检钩子（SelfTest.UsageStats.cs / SelfTest.Shots.cs 调用）──
    internal void PrimeUsageSnapshotForTest(DshUsageStats.UsageSnapshot snap)
    {
        Interlocked.Increment(ref _usageReqSeq);
        _usageSnapshot = snap;
        _usageProject = string.IsNullOrEmpty(snap.Project) ? "all" : snap.Project;
        _usageLoading = false;
        _usageError = null;
        RenderUsageView();
    }

    internal void PrimeUsageFromDiskForTest(string range = "all")
    {
        _usageRange = DshUsageStats.NormalizeRange(range);
        _usageProject = "all";
        _usagePricing = DshUsagePricing.Load(GuardPaths.DshHome);
        _usageFxDraft = _usagePricing.UsdToCnyRate.ToString("0.####", CultureInfo.InvariantCulture);
        var snap = DshUsageStats.Collect(GuardPaths.DshHome, GuardPaths.CacheDir, _usageRange, _usageProject, forceRefresh: false, limitLogs: 200, pricingConfigOverride: _usagePricing);
        PrimeUsageSnapshotForTest(snap);
    }

    internal void SetUsageSubTabForTest(string tab)
    {
        _usageSubTab = (tab ?? "").ToLowerInvariant() switch
        {
            "requests" => UsageSubTab.Requests,
            "cost" => UsageSubTab.Cost,
            "models" => UsageSubTab.Models,
            "pricing" => UsageSubTab.Pricing,
            _ => UsageSubTab.Overview,
        };
        RenderUsageView();
    }

    internal void SetUsageCostMetricForTest(string metric)
    {
        _usageCostMetric = (metric ?? "").ToLowerInvariant() switch
        {
            "requests" => UsageCostMetric.Requests,
            "realtokens" => UsageCostMetric.RealTokens,
            "cachehit" => UsageCostMetric.CacheHit,
            _ => UsageCostMetric.Cost,
        };
        RenderUsageView();
    }

    internal void SetUsageDistMetricForTest(string metric)
    {
        _usageDistMetric = (metric ?? "").ToLowerInvariant() switch
        {
            "cost" => UsageDistMetric.Cost,
            "requests" => UsageDistMetric.Requests,
            _ => UsageDistMetric.Tokens,
        };
        RenderUsageView();
    }

    internal void SetUsageDistGrainForTest(string grain)
    {
        _usageDistGrain = (grain ?? "").ToLowerInvariant() switch
        {
            "24h" => "24h",
            "7d" => "7d",
            "12w" => "12w",
            _ => "30d",
        };
        _usageSelectedBarKey = "";
        _usageBarDrillOpen = false;
        RenderUsageView();
    }

    internal void SelectUsageDistBarForTest(string? key)
    {
        _usageSelectedBarKey = key ?? "";
        RenderUsageView();
    }

    internal void ToggleUsageDistDrillForTest(bool? open = null)
    {
        _usageBarDrillOpen = open ?? !_usageBarDrillOpen;
        RenderUsageView();
    }

    internal void ToggleUsageScopeForTest(bool? open = null)
    {
        _usageScopeOpen = open ?? !_usageScopeOpen;
        RenderUsageView();
    }

    internal int UsageDistBarCountForTest => _usageDistBarCount;
    internal bool UsageDistDrawerOpenForTest =>
        _usageDistDetailHost != null && !string.IsNullOrEmpty(_usageSelectedBarKey) && Equals(_usageDistDetailHost.Tag, "open");
    internal bool UsageDistDrillOpenForTest => _usageBarDrillOpen && UsageDistDrawerOpenForTest;
    internal bool UsageScopeOpenForTest => _usageScopeOpen;

    private void UsageScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > 0.5 ||
            Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5)
        {
            UpdateUsageListScrollBounds(e.NewSize.Width, e.NewSize.Height);
        }
    }

    private void BindUsageListScroll(ScrollViewer scroll, FrameworkElement content, double reservedOverhead, double minMaxHeight, double minTableWidth)
    {
        _usageListScroll = scroll;
        _usageListContent = content;
        _usageListReservedOverhead = reservedOverhead;
        _usageListMinMaxHeight = minMaxHeight;
        _usageListMinWidth = minTableWidth;
        scroll.SizeChanged += (_, _) =>
        {
            if (ReferenceEquals(_usageListScroll, scroll))
                UpdateUsageListScrollBounds();
        };
        UpdateUsageListScrollBounds();
    }

    private void UpdateUsageListScrollBounds(double? viewportWidthOverride = null, double? viewportHeightOverride = null)
    {
        if (_usageListScroll == null) return;
        double availH = viewportHeightOverride is > 0
            ? viewportHeightOverride.Value
            : (UsageScrollViewer != null && UsageScrollViewer.ActualHeight > 0
                ? UsageScrollViewer.ActualHeight
                : Math.Max(360, (ActualHeight > 0 ? ActualHeight : Height) - 160));
        double targetH = Math.Max(_usageListMinMaxHeight, Math.Floor(availH - _usageListReservedOverhead));
        if (double.IsNaN(_usageListScroll.MaxHeight) || double.IsInfinity(_usageListScroll.MaxHeight) || Math.Abs(_usageListScroll.MaxHeight - targetH) > 1.0)
            _usageListScroll.MaxHeight = targetH;

        if (_usageListContent != null && _usageListMinWidth > 0)
        {
            double outerW = viewportWidthOverride is > 0
                ? viewportWidthOverride.Value
                : (UsageScrollViewer != null && UsageScrollViewer.ActualWidth > 0
                    ? UsageScrollViewer.ActualWidth
                    : Math.Max(520, (ActualWidth > 0 ? ActualWidth : Width) - 440));
            double scrollInteriorW = _usageListScroll.ViewportWidth > 0
                ? _usageListScroll.ViewportWidth - _usageListScroll.Padding.Left - _usageListScroll.Padding.Right - 4
                : outerW - 68;
            double targetW = Math.Max(_usageListMinWidth, Math.Floor(scrollInteriorW));
            if (double.IsNaN(_usageListContent.Width) || Math.Abs(_usageListContent.Width - targetW) > 1.5)
                _usageListContent.Width = targetW;
        }
    }

    internal double UsageListScrollMaxHeightForTest => _usageListScroll?.MaxHeight ?? 0;
    internal double UsageListContentWidthForTest => _usageListContent?.Width ?? 0;

    internal void ResizeWindowForTest(double width, double height)
    {
        Width = width;
        Height = height;
        Measure(new Size(width, height));
        Arrange(new Rect(0, 0, width, height));
        UpdateLayout();
    }

    internal int UsageRootChildCountForTest => UsageRoot?.Children.Count ?? 0;
    internal int UsageRenderCountForTest => _usageRenderCount;
}
