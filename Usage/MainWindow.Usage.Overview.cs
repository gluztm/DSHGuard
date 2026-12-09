#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DSHGuard.Unified;

namespace DSHGuard;

public partial class MainWindow
{
    // ════════════════════════════════════════════════════════════════════════
    // 2. 概览子页签（4 互动 KPI 卡 + 点击式柱状分布图 + 渐进式披露 L0-L3）
    // ════════════════════════════════════════════════════════════════════════
    private sealed record DistBucket(
        string Key,
        string Label,
        string Title,
        string MatchMode,
        string StartDate,
        string EndDate,
        long Tokens,
        double Cost,
        long Requests,
        long Input,
        long Output,
        long CacheRead,
        long CacheWrite);

    private void RenderUsageOverviewSection(DshUsageStats.UsageSnapshot snap)
    {
        // L0 Top: 4 张紧凑互动 KPI 卡（前 3 张点选联动下方分布图指标）
        double dispCost = snap.DisplayTotalCost > 0 || snap.TotalCostUsd == 0 ? snap.DisplayTotalCost : snap.TotalCostUsd;
        var kpiGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 8, 8) };
        kpiGrid.Children.Add(BuildInteractiveKpiCard(
            "Token 总量",
            DshUsageStats.FormatCompactTokens(snap.TotalTokens),
            $"主会话 {snap.MainPct}% · 子代理 {snap.SubagentPct}%",
            UsageDistMetric.Tokens,
            "点击切换分布图为按 Tokens 查看"));
        kpiGrid.Children.Add(BuildInteractiveKpiCard(
            "总成本",
            DshUsagePricing.FormatMoney(dispCost, snap.Currency, 2),
            snap.PeakPricingEnabled ? "含峰谷计价 · DSH 本机" : "平价计算 · DSH 本机",
            UsageDistMetric.Cost,
            "点击切换分布图为按成本查看"));
        kpiGrid.Children.Add(BuildInteractiveKpiCard(
            "总请求数",
            snap.Messages.ToString("N0", CultureInfo.InvariantCulture),
            $"会话 {snap.Sessions:N0} · 活跃 {snap.ActiveDays} 天",
            UsageDistMetric.Requests,
            "点击切换分布图为按请求数查看"));
        kpiGrid.Children.Add(BuildPassiveOverviewKpiCard(
            "缓存命中率",
            string.Create(CultureInfo.InvariantCulture, $"{snap.CacheHitRate:0.0}%"),
            $"最常用: {(string.IsNullOrWhiteSpace(snap.TopModel) ? "—" : snap.TopModel)}",
            snap.TopModel));
        UsageRoot.Children.Add(kpiGrid);

        // L0-L2 Mid: 互动柱状分布图卡片 + 内嵌渐进式详情抽屉
        UsageRoot.Children.Add(BuildDistributionChartCard(snap));

        // L3 Footer: 统计口径披露
        var footerStack = new StackPanel { Margin = new Thickness(2, 2, 8, 4) };
        var footerTop = new Grid();
        footerTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var scopeSummaryTb = DshWidgets.Text(
            "仅统计本机 DSH 会话（不含其他 AI 工具及云端）",
            11,
            DshWidgets.TextTertiary);
        scopeSummaryTb.VerticalAlignment = VerticalAlignment.Center;
        scopeSummaryTb.TextWrapping = TextWrapping.Wrap;
        Grid.SetColumn(scopeSummaryTb, 0);
        footerTop.Children.Add(scopeSummaryTb);

        var scopeBtn = BuildSegmentBtn(
            _usageScopeOpen ? "统计口径 ▴" : "统计口径 ▾",
            _usageScopeOpen,
            () => ToggleScopeDrawerInPlace(snap),
            compact: true);
        Grid.SetColumn(scopeBtn, 1);
        footerTop.Children.Add(scopeBtn);
        footerStack.Children.Add(footerTop);

        _usageScopeMetaHost = new StackPanel
        {
            Margin = new Thickness(0, 6, 0, 0),
            Visibility = _usageScopeOpen ? Visibility.Visible : Visibility.Collapsed,
        };
        var scopePanel = DshWidgets.Panel(
            DshWidgets.Text(
                string.Create(CultureInfo.InvariantCulture,
                    $"仅统计本机 DSH 会话（不含其他 AI 工具及云端；已排除 {snap.ExcludedImportedSessions} 个外部导入会话）。扫描 {snap.ScannedFiles} 文件，命中索引缓存 {snap.CacheHits}。"),
                11,
                DshWidgets.TextTertiary,
                wrap: true),
            new Thickness(0));
        scopePanel.Padding = new Thickness(9, 6, 9, 6);
        _usageScopeMetaHost.Children.Add(scopePanel);
        footerStack.Children.Add(_usageScopeMetaHost);

        UsageRoot.Children.Add(footerStack);
    }

    private void ToggleScopeDrawerInPlace(DshUsageStats.UsageSnapshot snap)
    {
        _usageScopeOpen = !_usageScopeOpen;
        RenderUsageView();
    }

    private Border BuildInteractiveKpiCard(
        string label,
        string value,
        string sub,
        UsageDistMetric targetMetric,
        string tooltip)
    {
        bool active = _usageDistMetric == targetMetric;
        var stack = new StackPanel();
        var lbl = DshWidgets.Text(label, 11, active ? DshWidgets.TextPrimary : DshWidgets.TextSecondary);
        lbl.Margin = new Thickness(0, 0, 0, 4);
        stack.Children.Add(lbl);

        var valTb = new TextBlock
        {
            Text = value,
            FontSize = 18.5,
            FontWeight = FontWeights.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = value,
        };
        DshWidgets.BindToken(valTb, TextBlock.ForegroundProperty, "Brush.Text.Primary", DshWidgets.TextPrimary);
        stack.Children.Add(valTb);

        var subTb = DshWidgets.Text(sub, 10.5, DshWidgets.TextTertiary);
        subTb.TextTrimming = TextTrimming.CharacterEllipsis;
        subTb.Margin = new Thickness(0, 4, 0, 6);
        subTb.ToolTip = tooltip;
        stack.Children.Add(subTb);

        var underline = new Border
        {
            Height = 2,
            CornerRadius = new CornerRadius(1),
            Background = active ? new SolidColorBrush(DistMetricAccentColor(targetMetric)) : Brushes.Transparent,
        };
        stack.Children.Add(underline);

        var card = DshWidgets.Card(stack, new Thickness(0, 0, 7, 0));
        card.Padding = new Thickness(11, 9, 11, 7);
        card.Cursor = Cursors.Hand;
        card.ToolTip = tooltip;
        if (active)
            card.BorderBrush = new SolidColorBrush(DistMetricAccentColor(targetMetric));
        ButtonFx.Wire(card);
        card.MouseLeftButtonUp += (_, _) =>
        {
            if (_usageDistMetric == targetMetric) return;
            _usageDistMetric = targetMetric;
            RenderUsageView();
        };
        return card;
    }

    private static Border BuildPassiveOverviewKpiCard(string label, string value, string sub, string? valTooltip)
    {
        var stack = new StackPanel();
        var lbl = DshWidgets.Text(label, 11, DshWidgets.TextSecondary);
        lbl.Margin = new Thickness(0, 0, 0, 4);
        stack.Children.Add(lbl);

        var valTb = new TextBlock
        {
            Text = value,
            FontSize = 18.5,
            FontWeight = FontWeights.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = valTooltip ?? value,
        };
        DshWidgets.BindToken(valTb, TextBlock.ForegroundProperty, "Brush.Text.Primary", DshWidgets.TextPrimary);
        stack.Children.Add(valTb);

        var subTb = DshWidgets.Text(sub, 10.5, DshWidgets.TextTertiary);
        subTb.TextTrimming = TextTrimming.CharacterEllipsis;
        subTb.Margin = new Thickness(0, 4, 0, 8);
        if (!string.IsNullOrWhiteSpace(valTooltip)) subTb.ToolTip = valTooltip;
        stack.Children.Add(subTb);

        var card = DshWidgets.Card(stack, new Thickness(0));
        card.Padding = new Thickness(11, 9, 11, 7);
        return card;
    }

    private Border BuildDistributionChartCard(DshUsageStats.UsageSnapshot snap)
    {
        var buckets = BuildDistBuckets(_usageDistGrain, snap);
        _usageDistBarCount = buckets.Count;

        double maxVal = 0;
        double sumVisible = 0;
        foreach (var b in buckets)
        {
            double v = GetDistBucketVal(b, _usageDistMetric);
            if (v > maxVal) maxVal = v;
            sumVisible += v;
        }
        int selIdx = string.IsNullOrEmpty(_usageSelectedBarKey)
            ? -1
            : buckets.FindIndex(b => string.Equals(b.Key, _usageSelectedBarKey, StringComparison.Ordinal));
        DistBucket? selectedBucket = selIdx >= 0 ? buckets[selIdx] : null;

        var outer = new StackPanel();

        // Title + live hover/selection pill
        var headerRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleTb = DshWidgets.Text("用量分布趋势", 12.5, DshWidgets.TextPrimary, FontWeights.SemiBold);
        titleTb.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(titleTb, 0);
        headerRow.Children.Add(titleTb);

        string initialReadout = selectedBucket != null
            ? FormatBucketReadout(selectedBucket, _usageDistMetric, snap.Currency)
            : "悬停预览 · 点击柱条展开明细";
        _usageDistReadoutTb = new TextBlock
        {
            Text = initialReadout,
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 460,
        };
        DshWidgets.BindToken(_usageDistReadoutTb, TextBlock.ForegroundProperty, "Brush.Text.Secondary", DshWidgets.TextSecondary);
        var hintBadge = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 3, 9, 3),
            BorderThickness = new Thickness(1),
            Child = _usageDistReadoutTb,
        };
        DshWidgets.BindToken(hintBadge, Border.BackgroundProperty, "Brush.Surface.Panel", DshWidgets.PanelBg);
        DshWidgets.BindToken(hintBadge, Border.BorderBrushProperty, "Brush.Border.Subtle", DshWidgets.Divider);
        Grid.SetColumn(hintBadge, 2);
        headerRow.Children.Add(hintBadge);
        outer.Children.Add(headerRow);

        // Controls row: Metric switcher (left) + Granularity switcher (right)
        var ctrlRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        ctrlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ctrlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ctrlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var metricTrack = BuildCapsuleTrack();
        var metricPanel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (mLabel, mVal) in new[]
        {
            ("Tokens", UsageDistMetric.Tokens),
            ("成本", UsageDistMetric.Cost),
            ("请求", UsageDistMetric.Requests),
        })
        {
            var mv = mVal;
            metricPanel.Children.Add(BuildSegmentBtn(mLabel, _usageDistMetric == mv, () =>
            {
                if (_usageDistMetric == mv) return;
                _usageDistMetric = mv;
                RenderUsageView();
            }, compact: true));
        }
        metricTrack.Child = metricPanel;
        Grid.SetColumn(metricTrack, 0);
        ctrlRow.Children.Add(metricTrack);

        var grainTrack = BuildCapsuleTrack();
        var grainPanel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (gLabel, gKey) in new[]
        {
            ("24时", "24h"),
            ("7天", "7d"),
            ("30天", "30d"),
            ("12周", "12w"),
        })
        {
            string gk = gKey;
            grainPanel.Children.Add(BuildSegmentBtn(gLabel, string.Equals(_usageDistGrain, gk, StringComparison.Ordinal), () =>
            {
                if (string.Equals(_usageDistGrain, gk, StringComparison.Ordinal)) return;
                _usageDistGrain = gk;
                _usageSelectedBarKey = "";
                _usageBarDrillOpen = false;
                RenderUsageView();
            }, compact: true));
        }
        grainTrack.Child = grainPanel;
        Grid.SetColumn(grainTrack, 2);
        ctrlRow.Children.Add(grainTrack);
        outer.Children.Add(ctrlRow);

        // Plot Area (Y-axis + clickable bars)
        const double chartHeight = 128;
        var plotGrid = new Grid { Height = chartHeight + 12, Margin = new Thickness(0, 2, 0, 0) };
        plotGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        plotGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var yAxis = new Grid { Height = chartHeight, VerticalAlignment = VerticalAlignment.Bottom };
        yAxis.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        yAxis.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        yAxis.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var yTop = DshWidgets.Text(FormatDistAxisVal(maxVal, _usageDistMetric, snap.Currency), 10, DshWidgets.TextTertiary);
        yTop.TextAlignment = TextAlignment.Right;
        yTop.Margin = new Thickness(0, 0, 6, 0);
        var yMid = DshWidgets.Text(FormatDistAxisVal(maxVal * 0.5, _usageDistMetric, snap.Currency), 10, DshWidgets.TextTertiary);
        yMid.TextAlignment = TextAlignment.Right;
        yMid.Margin = new Thickness(0, 0, 6, 0);
        yMid.VerticalAlignment = VerticalAlignment.Center;
        var yZero = DshWidgets.Text(FormatDistAxisVal(0, _usageDistMetric, snap.Currency), 10, DshWidgets.TextTertiary);
        yZero.TextAlignment = TextAlignment.Right;
        yZero.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetRow(yTop, 0);
        Grid.SetRow(yMid, 1);
        Grid.SetRow(yZero, 2);
        yAxis.Children.Add(yTop);
        yAxis.Children.Add(yMid);
        yAxis.Children.Add(yZero);
        Grid.SetColumn(yAxis, 0);
        plotGrid.Children.Add(yAxis);

        var barsBorder = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Height = chartHeight,
            VerticalAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(0, 0, 0, 2),
        };
        DshWidgets.BindToken(barsBorder, Border.BorderBrushProperty, "Brush.Border.Subtle", DshWidgets.Divider);

        var barsGrid = new Grid();
        Color accent = DistMetricAccentColor(_usageDistMetric);
        bool isDark = ThemeManager.IsDark;
        Color emptyFill = isDark ? Color.FromArgb(0x32, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x28, 0x10, 0x18, 0x28);
        var barFills = new List<(Border Fill, bool Empty, string Key)>(buckets.Count);

        void ApplyBarVisualState(string? activeHoverKey)
        {
            string? focusKey = !string.IsNullOrEmpty(activeHoverKey)
                ? activeHoverKey
                : (string.IsNullOrEmpty(_usageSelectedBarKey) ? null : _usageSelectedBarKey);
            bool hasFocus = !string.IsNullOrEmpty(focusKey);
            foreach (var item in barFills)
            {
                bool isSel = !string.IsNullOrEmpty(_usageSelectedBarKey) && string.Equals(item.Key, _usageSelectedBarKey, StringComparison.Ordinal);
                bool isFocused = hasFocus && string.Equals(item.Key, focusKey, StringComparison.Ordinal);
                if (item.Empty)
                {
                    item.Fill.Opacity = isFocused || isSel ? 0.72 : 0.35;
                }
                else
                {
                    item.Fill.Opacity = hasFocus && !isFocused && !isSel ? 0.36 : 1.0;
                }
                item.Fill.BorderThickness = new Thickness(isSel || isFocused ? 1.5 : 0);
                item.Fill.BorderBrush = isSel || isFocused
                    ? new SolidColorBrush(isDark ? Colors.White : Color.FromRgb(0x0F, 0x17, 0x2A))
                    : Brushes.Transparent;
            }
        }

        for (int idx = 0; idx < buckets.Count; idx++)
        {
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var b = buckets[idx];
            int capturedIdx = idx;
            double v = GetDistBucketVal(b, _usageDistMetric);
            bool isEmpty = v <= 0 || maxVal <= 0;
            double barH = isEmpty ? 3.0 : Math.Max(6.0, (v / maxVal) * (chartHeight - 6.0));
            string readout = FormatBucketReadout(b, _usageDistMetric, snap.Currency);

            var colHost = new Grid
            {
                Background = Brushes.Transparent,
                Margin = new Thickness(buckets.Count > 20 ? 1 : 2, 0, buckets.Count > 20 ? 1 : 2, 0),
                VerticalAlignment = VerticalAlignment.Stretch,
                Cursor = Cursors.Hand,
                ToolTip = readout,
            };

            var barFill = new Border
            {
                Height = barH,
                MaxWidth = 26,
                CornerRadius = new CornerRadius(3.5, 3.5, 1, 1),
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new SolidColorBrush(isEmpty ? emptyFill : accent),
            };
            barFills.Add((barFill, isEmpty, b.Key));
            colHost.Children.Add(barFill);
            ButtonFx.Wire(colHost);

            colHost.MouseEnter += (_, _) =>
            {
                if (_usageDistReadoutTb != null) _usageDistReadoutTb.Text = readout;
                ApplyBarVisualState(b.Key);
            };
            colHost.MouseLeave += (_, _) =>
            {
                if (_usageDistReadoutTb != null)
                {
                    var curSel = string.IsNullOrEmpty(_usageSelectedBarKey)
                        ? null
                        : buckets.FirstOrDefault(x => string.Equals(x.Key, _usageSelectedBarKey, StringComparison.Ordinal));
                    _usageDistReadoutTb.Text = curSel != null
                        ? FormatBucketReadout(curSel, _usageDistMetric, snap.Currency)
                        : "悬停预览 · 点击柱条展开明细";
                }
                ApplyBarVisualState(null);
            };
            colHost.MouseLeftButtonUp += (_, _) =>
            {
                bool same = string.Equals(_usageSelectedBarKey, b.Key, StringComparison.Ordinal);
                _usageSelectedBarKey = same ? "" : b.Key;
                if (same) _usageBarDrillOpen = false;
                ApplyBarVisualState(null);
                int nextIdx = same ? -1 : capturedIdx;
                if (_usageDistReadoutTb != null)
                {
                    _usageDistReadoutTb.Text = same
                        ? "悬停预览 · 点击柱条展开明细"
                        : readout;
                }
                PopulateDistDetailDrawer(buckets, nextIdx, sumVisible, snap);
            };

            Grid.SetColumn(colHost, idx);
            barsGrid.Children.Add(colHost);
        }
        ApplyBarVisualState(null);

        barsBorder.Child = barsGrid;
        Grid.SetColumn(barsBorder, 1);
        plotGrid.Children.Add(barsBorder);
        outer.Children.Add(plotGrid);

        // X-axis sparse labels
        var xGrid = new Grid { Margin = new Thickness(54, 4, 0, 2) };
        xGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        xGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        xGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (buckets.Count > 0)
        {
            var xLeft = DshWidgets.Text(buckets[0].Label, 10, DshWidgets.TextTertiary);
            Grid.SetColumn(xLeft, 0);
            xGrid.Children.Add(xLeft);
            if (buckets.Count > 2)
            {
                var xMid = DshWidgets.Text(buckets[buckets.Count / 2].Label, 10, DshWidgets.TextTertiary);
                xMid.TextAlignment = TextAlignment.Center;
                Grid.SetColumn(xMid, 1);
                xGrid.Children.Add(xMid);
            }
            if (buckets.Count > 1)
            {
                var xRight = DshWidgets.Text(buckets[buckets.Count - 1].Label, 10, DshWidgets.TextTertiary);
                xRight.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(xRight, 2);
                xGrid.Children.Add(xRight);
            }
        }
        outer.Children.Add(xGrid);

        // Dynamic L1 / L2 Drawer Host
        _usageDistDetailHost = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        PopulateDistDetailDrawer(buckets, selIdx, sumVisible, snap);
        outer.Children.Add(_usageDistDetailHost);

        var card = DshWidgets.Card(outer, new Thickness(0, 0, 8, 8));
        card.Padding = new Thickness(12, 10, 12, 10);
        return card;
    }

    private void PopulateDistDetailDrawer(
        List<DistBucket> buckets,
        int selIdx,
        double sumVisible,
        DshUsageStats.UsageSnapshot snap)
    {
        if (_usageDistDetailHost == null) return;
        _usageDistDetailHost.Children.Clear();

        if (selIdx < 0 || selIdx >= buckets.Count)
        {
            _usageDistDetailHost.Tag = "hint";
            var hintTb = DshWidgets.Text("提示：点击任意柱条查看时段明细、构成拆分与相关请求", 11, DshWidgets.TextTertiary);
            _usageDistDetailHost.Children.Add(hintTb);
            return;
        }

        _usageDistDetailHost.Tag = "open";
        var b = buckets[selIdx];
        double bVal = GetDistBucketVal(b, _usageDistMetric);
        double sharePct = sumVisible > 0 ? (bVal / sumVisible) * 100.0 : 0.0;
        long denom = b.Input + b.CacheRead;
        double cacheHitPct = denom > 0 ? (b.CacheRead / (double)denom) * 100.0 : 0.0;

        var drawerStack = new StackPanel();

        // L1 Header + Steppers + Close
        var hd = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        hd.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hd.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hd.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var periodTb = DshWidgets.Text(b.Title, 12.5, DshWidgets.TextPrimary, FontWeights.SemiBold);
        periodTb.VerticalAlignment = VerticalAlignment.Center;
        leftTitle.Children.Add(periodTb);
        var shareBadge = DshWidgets.Badge(
            string.Create(CultureInfo.InvariantCulture, $"占当前分布 {sharePct:0.0}%"),
            DistMetricAccentColor(_usageDistMetric));
        shareBadge.Margin = new Thickness(8, 0, 0, 0);
        leftTitle.Children.Add(shareBadge);
        Grid.SetColumn(leftTitle, 0);
        hd.Children.Add(leftTitle);

        var navPanel = new StackPanel { Orientation = Orientation.Horizontal };
        var prevBtn = BuildSegmentBtn("←", false, () =>
        {
            if (selIdx > 0)
            {
                _usageSelectedBarKey = buckets[selIdx - 1].Key;
                RenderUsageView();
            }
        }, compact: true);
        prevBtn.IsEnabled = selIdx > 0;
        prevBtn.Opacity = selIdx > 0 ? 1.0 : 0.4;
        prevBtn.ToolTip = "前一时段";

        var nextBtn = BuildSegmentBtn("→", false, () =>
        {
            if (selIdx < buckets.Count - 1)
            {
                _usageSelectedBarKey = buckets[selIdx + 1].Key;
                RenderUsageView();
            }
        }, compact: true);
        nextBtn.IsEnabled = selIdx < buckets.Count - 1;
        nextBtn.Opacity = selIdx < buckets.Count - 1 ? 1.0 : 0.4;
        nextBtn.ToolTip = "后一时段";

        var closeBtn = BuildSegmentBtn("× 收起", false, () =>
        {
            _usageSelectedBarKey = "";
            _usageBarDrillOpen = false;
            RenderUsageView();
        }, compact: true);
        closeBtn.Margin = new Thickness(4, 0, 0, 0);
        navPanel.Children.Add(prevBtn);
        navPanel.Children.Add(nextBtn);
        navPanel.Children.Add(closeBtn);
        Grid.SetColumn(navPanel, 2);
        hd.Children.Add(navPanel);
        drawerStack.Children.Add(hd);

        // L1 4 Mini Metrics
        var miniGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 8) };
        miniGrid.Children.Add(BuildMiniMetricBox("时段总 Token", DshUsageStats.FormatCompactTokens(b.Tokens)));
        miniGrid.Children.Add(BuildMiniMetricBox("估算成本", DshUsagePricing.FormatMoney(b.Cost, snap.Currency, 4)));
        miniGrid.Children.Add(BuildMiniMetricBox("请求数", b.Requests.ToString("N0", CultureInfo.InvariantCulture)));
        miniGrid.Children.Add(BuildMiniMetricBox("缓存命中率", string.Create(CultureInfo.InvariantCulture, $"{cacheHitPct:0.0}%"), last: true));
        drawerStack.Children.Add(miniGrid);

        // L1 4-Bucket Stacked Breakdown Bar
        var stackHdr = DshWidgets.Text("Token 构成拆分", 11, DshWidgets.TextSecondary, FontWeights.Medium);
        stackHdr.Margin = new Thickness(0, 0, 0, 4);
        drawerStack.Children.Add(stackHdr);

        long partSum = b.Input + b.Output + b.CacheRead + b.CacheWrite;
        var parts = new (string Name, long Val, Color Color)[]
        {
            ("新增输入", b.Input, Color.FromRgb(0x38, 0xBD, 0xF8)),
            ("输出", b.Output, Color.FromRgb(0x81, 0x8C, 0xF8)),
            ("缓存命中", b.CacheRead, Color.FromRgb(0x34, 0xD3, 0x99)),
            ("缓存写入", b.CacheWrite, Color.FromRgb(0xFB, 0xBF, 0x24)),
        };

        var trackClip = new Border
        {
            Height = 9,
            CornerRadius = new CornerRadius(4.5),
            Margin = new Thickness(0, 0, 0, 6),
        };
        DshWidgets.BindToken(trackClip, Border.BackgroundProperty, "Brush.Surface.Track", DshWidgets.PanelBg);

        if (partSum > 0)
        {
            var barSegGrid = new Grid();
            int nonZeroCount = parts.Count(x => x.Val > 0);
            int col = 0;
            foreach (var p in parts)
            {
                if (p.Val <= 0) continue;
                barSegGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(p.Val, GridUnitType.Star) });
                var seg = new Border
                {
                    Background = new SolidColorBrush(p.Color),
                    CornerRadius = nonZeroCount == 1
                        ? new CornerRadius(4.5)
                        : col == 0
                            ? new CornerRadius(4.5, 0, 0, 4.5)
                            : col == nonZeroCount - 1
                                ? new CornerRadius(0, 4.5, 4.5, 0)
                                : new CornerRadius(0),
                    ToolTip = string.Create(CultureInfo.InvariantCulture, $"{p.Name}: {p.Val:N0} ({(p.Val / (double)partSum) * 100.0:0.1}%)"),
                };
                Grid.SetColumn(seg, col++);
                barSegGrid.Children.Add(seg);
            }
            trackClip.Child = barSegGrid;
        }
        drawerStack.Children.Add(trackClip);

        var legendWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var p in parts)
        {
            double pct = partSum > 0 ? (p.Val / (double)partSum) * 100.0 : 0.0;
            var itemSp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 3) };
            var dot = new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(p.Color),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0),
            };
            itemSp.Children.Add(dot);
            var itemTb = DshWidgets.Text(
                string.Create(CultureInfo.InvariantCulture, $"{p.Name} {DshUsageStats.FormatCompactTokens(p.Val)} ({pct:0.1}%)"),
                10.5,
                DshWidgets.TextSecondary);
            itemSp.Children.Add(itemTb);
            legendWrap.Children.Add(itemSp);
        }
        drawerStack.Children.Add(legendWrap);

        // L2 Drill-down Toggle Button
        var drillBtn = DshWidgets.SmallButton(
            _usageBarDrillOpen ? "▴ 收起构成模型与请求样本" : "▾ 展开构成模型与请求样本",
            "normal");
        drillBtn.HorizontalAlignment = HorizontalAlignment.Left;
        drillBtn.Margin = new Thickness(0, 0, 0, _usageBarDrillOpen ? 8 : 0);
        drillBtn.Click += (_, _) =>
        {
            _usageBarDrillOpen = !_usageBarDrillOpen;
            PopulateDistDetailDrawer(buckets, selIdx, sumVisible, snap);
        };
        drawerStack.Children.Add(drillBtn);

        if (_usageBarDrillOpen)
        {
            var srcRequests = snap.AllRequests ?? snap.RecentRequests;
            var matchingReqs = FilterRequestsForBucket(b, srcRequests);

            var drillGrid = new Grid { Margin = new Thickness(0, 2, 0, 6) };
            drillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            drillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            drillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left: Top 4 Models
            var leftStack = new StackPanel();
            bool isPeriodExact = matchingReqs.Count > 0;
            var modelEntries = DeriveTopModelsForBucket(matchingReqs, snap.Models);
            leftStack.Children.Add(DshWidgets.Text(
                isPeriodExact ? "高占比模型（该时段）" : "高占比模型（当前周期）",
                11,
                DshWidgets.TextSecondary,
                FontWeights.SemiBold));
            if (modelEntries.Count == 0)
            {
                var noMod = DshWidgets.Text("暂无模型分布记录", 11, DshWidgets.TextTertiary);
                noMod.Margin = new Thickness(0, 4, 0, 0);
                leftStack.Children.Add(noMod);
            }
            else
            {
                foreach (var m in modelEntries)
                {
                    var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var nameTb = DshWidgets.Text(m.Model, 11, DshWidgets.TextPrimary);
                    nameTb.TextTrimming = TextTrimming.CharacterEllipsis;
                    Grid.SetColumn(nameTb, 0);
                    var valTb = DshWidgets.Text(
                        string.Create(CultureInfo.InvariantCulture,
                            $"{DshUsageStats.FormatCompactTokens(m.TotalTokens)} · {DshUsagePricing.FormatMoney(m.Cost, snap.Currency, 3)}"),
                        11,
                        DshWidgets.TextSecondary);
                    valTb.Margin = new Thickness(8, 0, 0, 0);
                    Grid.SetColumn(valTb, 1);
                    row.Children.Add(nameTb);
                    row.Children.Add(valTb);
                    leftStack.Children.Add(row);
                }
            }
            var leftPane = DshWidgets.Panel(leftStack, new Thickness(0));
            leftPane.Padding = new Thickness(9, 7, 9, 7);
            Grid.SetColumn(leftPane, 0);
            drillGrid.Children.Add(leftPane);

            // Right: Latest 5 matching requests
            var rightStack = new StackPanel();
            rightStack.Children.Add(DshWidgets.Text(
                string.Create(CultureInfo.InvariantCulture, $"该时段请求样本 ({matchingReqs.Count})"),
                11,
                DshWidgets.TextSecondary,
                FontWeights.SemiBold));
            if (matchingReqs.Count == 0)
            {
                var noReq = DshWidgets.Text("该较早时段无逐条请求样本（保留汇总统计）", 11, DshWidgets.TextTertiary, wrap: true);
                noReq.Margin = new Thickness(0, 4, 0, 0);
                rightStack.Children.Add(noReq);
            }
            else
            {
                foreach (var r in matchingReqs.Take(5))
                {
                    var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var reqLbl = DshWidgets.Text(
                        string.Create(CultureInfo.InvariantCulture, $"{FormatLocalRowTime(r.At, timeOnly: false)} · {r.Model}"),
                        11,
                        DshWidgets.TextPrimary);
                    reqLbl.TextTrimming = TextTrimming.CharacterEllipsis;
                    Grid.SetColumn(reqLbl, 0);
                    var costLbl = DshWidgets.Text(
                        DshUsagePricing.FormatMoney(r.Cost, snap.Currency, 4),
                        11,
                        DshWidgets.TextSecondary);
                    costLbl.Margin = new Thickness(8, 0, 0, 0);
                    Grid.SetColumn(costLbl, 1);
                    row.Children.Add(reqLbl);
                    row.Children.Add(costLbl);
                    rightStack.Children.Add(row);
                }
            }
            var rightPane = DshWidgets.Panel(rightStack, new Thickness(0));
            rightPane.Padding = new Thickness(9, 7, 9, 7);
            Grid.SetColumn(rightPane, 2);
            drillGrid.Children.Add(rightPane);
            drawerStack.Children.Add(drillGrid);

            var viewAllBtn = DshWidgets.SmallButton("在请求日志中查看全部 →", "normal");
            viewAllBtn.HorizontalAlignment = HorizontalAlignment.Right;
            viewAllBtn.Margin = new Thickness(0);
            viewAllBtn.Click += (_, _) =>
            {
                _usageSubTab = UsageSubTab.Requests;
                _usageReqViewTab = UsageGroupTab.Requests;
                _usageReqPage = 1;
                RenderUsageView();
            };
            drawerStack.Children.Add(viewAllBtn);
        }

        var drawerPanel = DshWidgets.Panel(drawerStack, new Thickness(0));
        drawerPanel.Padding = new Thickness(11, 9, 11, 9);
        drawerPanel.BorderBrush = new SolidColorBrush(DistMetricAccentColor(_usageDistMetric));
        _usageDistDetailHost.Children.Add(drawerPanel);

        // 动效 + 圆角防御：动态填入子控件后重新挂载 ButtonFx
        ButtonFx.Wire(_usageDistDetailHost);
    }

    private static Border BuildMiniMetricBox(string label, string value, bool last = false)
    {
        var sp = new StackPanel();
        var lbl = DshWidgets.Text(label, 10.5, DshWidgets.TextTertiary);
        var val = DshWidgets.Text(value, 13, DshWidgets.TextPrimary, FontWeights.Bold);
        val.Margin = new Thickness(0, 2, 0, 0);
        val.TextTrimming = TextTrimming.CharacterEllipsis;
        sp.Children.Add(lbl);
        sp.Children.Add(val);
        var box = DshWidgets.Card(sp, new Thickness(0, 0, last ? 0 : 6, 0));
        box.Padding = new Thickness(8, 6, 8, 6);
        return box;
    }

    private static List<DistBucket> BuildDistBuckets(string grain, DshUsageStats.UsageSnapshot snap)
    {
        if (string.Equals(grain, "24h", StringComparison.Ordinal))
        {
            return snap.HourlySeries
                .TakeLast(24)
                .Select(pt => new DistBucket(
                    pt.Key,
                    pt.Label,
                    pt.Key,
                    "hour",
                    "",
                    "",
                    pt.Tokens,
                    pt.Cost,
                    pt.Requests,
                    pt.Input,
                    pt.Output,
                    pt.CacheRead,
                    pt.CacheWrite))
                .ToList();
        }

        if (string.Equals(grain, "7d", StringComparison.Ordinal) || string.Equals(grain, "30d", StringComparison.Ordinal))
        {
            int takeN = string.Equals(grain, "7d", StringComparison.Ordinal) ? 7 : 30;
            return snap.Heatmap
                .TakeLast(takeN)
                .Select(c => new DistBucket(
                    c.DateKey,
                    c.DateKey.Length >= 10 ? c.DateKey[5..] : c.Label,
                    c.Label,
                    "day",
                    c.DateKey,
                    c.DateKey,
                    c.Tokens,
                    c.Cost,
                    c.Requests,
                    c.Input,
                    c.Output,
                    c.CacheRead,
                    c.CacheWrite))
                .ToList();
        }

        // 12w: group trailing 84 days in 7-day windows so final bar lands on today
        var recent84 = snap.Heatmap.TakeLast(84).ToList();
        var weeks = new List<DistBucket>(12);
        for (int end = recent84.Count; end > 0; end -= 7)
        {
            int start = Math.Max(0, end - 7);
            var chunk = recent84.GetRange(start, end - start);
            if (chunk.Count == 0) continue;
            var first = chunk[0];
            var last = chunk[^1];
            long tok = 0, req = 0, inp = 0, outp = 0, cr = 0, cw = 0;
            double cost = 0;
            foreach (var c in chunk)
            {
                tok += c.Tokens;
                req += c.Requests;
                cost += c.Cost;
                inp += c.Input;
                outp += c.Output;
                cr += c.CacheRead;
                cw += c.CacheWrite;
            }
            string lbl = first.DateKey.Length >= 10 ? first.DateKey[5..] : first.Label;
            string title = string.Equals(first.DateKey, last.DateKey, StringComparison.Ordinal)
                ? first.Label
                : $"{first.Label} ~ {last.Label}";
            weeks.Add(new DistBucket(
                $"{first.DateKey}..{last.DateKey}",
                lbl,
                title,
                "week",
                first.DateKey,
                last.DateKey,
                tok,
                Math.Round(cost, 4),
                req,
                inp,
                outp,
                cr,
                cw));
        }
        weeks.Reverse();
        return weeks;
    }

    private static double GetDistBucketVal(DistBucket b, UsageDistMetric metric) => metric switch
    {
        UsageDistMetric.Cost => b.Cost,
        UsageDistMetric.Requests => b.Requests,
        _ => b.Tokens,
    };

    private static Color DistMetricAccentColor(UsageDistMetric metric) => metric switch
    {
        UsageDistMetric.Cost => Color.FromRgb(0x34, 0xD3, 0x99),
        UsageDistMetric.Requests => Color.FromRgb(0x81, 0x8C, 0xF8),
        _ => Color.FromRgb(0x38, 0xBD, 0xF8),
    };

    private static string FormatDistAxisVal(double v, UsageDistMetric metric, string currency) => metric switch
    {
        UsageDistMetric.Cost => DshUsagePricing.FormatMoney(v, currency, v > 0 && v < 0.01 ? 4 : 2),
        UsageDistMetric.Requests => ((long)Math.Round(v)).ToString("N0", CultureInfo.InvariantCulture),
        _ => DshUsageStats.FormatCompactTokens((long)Math.Round(v)),
    };

    private static string FormatBucketReadout(DistBucket b, UsageDistMetric metric, string currency)
    {
        string primary = metric switch
        {
            UsageDistMetric.Cost => DshUsagePricing.FormatMoney(b.Cost, currency, 4),
            UsageDistMetric.Requests => string.Create(CultureInfo.InvariantCulture, $"{b.Requests:N0} 请求"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{DshUsageStats.FormatCompactTokens(b.Tokens)} Token"),
        };
        string secondary = metric switch
        {
            UsageDistMetric.Cost => string.Create(CultureInfo.InvariantCulture,
                $"{DshUsageStats.FormatCompactTokens(b.Tokens)} Token · {b.Requests:N0} 请求"),
            _ => string.Create(CultureInfo.InvariantCulture,
                $"{DshUsagePricing.FormatMoney(b.Cost, currency, 4)} · {b.Requests:N0} 请求"),
        };
        return $"{b.Title} — {primary} ({secondary})";
    }

    private static List<DshUsageStats.RequestRow> FilterRequestsForBucket(DistBucket b, IReadOnlyList<DshUsageStats.RequestRow> rows)
    {
        var list = new List<DshUsageStats.RequestRow>();
        if (rows == null || rows.Count == 0) return list;
        foreach (var r in rows)
        {
            if (r.At <= 0) continue;
            var dt = DateTimeOffset.FromUnixTimeMilliseconds(r.At).ToLocalTime();
            bool match = b.MatchMode switch
            {
                "hour" => string.Equals(dt.ToString("yyyy-MM-dd HH:00", CultureInfo.InvariantCulture), b.Key, StringComparison.Ordinal),
                "day" => string.Equals(dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), b.Key, StringComparison.Ordinal),
                "week" => string.CompareOrdinal(dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), b.StartDate) >= 0
                       && string.CompareOrdinal(dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), b.EndDate) <= 0,
                _ => false,
            };
            if (match) list.Add(r);
        }
        return list;
    }

    private static List<(string Model, long TotalTokens, double Cost, long Requests)> DeriveTopModelsForBucket(
        List<DshUsageStats.RequestRow> matchingReqs,
        IReadOnlyList<DshUsageStats.GroupRow> fallbackModels)
    {
        if (matchingReqs.Count > 0)
        {
            var map = new Dictionary<string, (long Tok, double Cost, long Reqs)>(StringComparer.Ordinal);
            foreach (var r in matchingReqs)
            {
                string m = string.IsNullOrWhiteSpace(r.Model) ? "unknown" : r.Model;
                map.TryGetValue(m, out var prev);
                map[m] = (prev.Tok + r.Input + r.Output + r.CacheRead + r.CacheWrite, prev.Cost + r.Cost, prev.Reqs + 1);
            }
            return map
                .Select(kv => (Model: kv.Key, TotalTokens: kv.Value.Tok, Cost: kv.Value.Cost, Requests: kv.Value.Reqs))
                .OrderByDescending(x => x.TotalTokens)
                .ThenByDescending(x => x.Requests)
                .Take(4)
                .ToList();
        }
        return fallbackModels
            .Take(4)
            .Select(m => (m.Model, m.TotalTokens, m.Cost, m.Requests))
            .ToList();
    }
}
