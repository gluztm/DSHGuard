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
    // ════════════════════════════════════════════════════════════════════════
    // 3. 成本明细子页签
    // ════════════════════════════════════════════════════════════════════════
    private void RenderUsageCostSection(DshUsageStats.UsageSnapshot snap)
    {
        var topCardStack = new StackPanel();
        var selectorGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 8) };

        double dispCost = snap.DisplayTotalCost > 0 || snap.TotalCostUsd == 0 ? snap.DisplayTotalCost : snap.TotalCostUsd;
        selectorGrid.Children.Add(BuildCostMetricCard(
            "总成本",
            string.Create(CultureInfo.InvariantCulture, $"{snap.CurrencySymbol}{dispCost:0.00}"),
            null,
            UsageCostMetric.Cost));

        selectorGrid.Children.Add(BuildCostMetricCard(
            "总请求数",
            snap.TotalRequests.ToString("N0", CultureInfo.InvariantCulture),
            null,
            UsageCostMetric.Requests));

        var realDot = DshWidgets.InfoDot("真实消耗 Tokens", "真实消耗 = 新增输入 + 输出 + 缓存写入（不包含缓存读取 Token）。");
        ButtonFx.Wire(realDot);
        selectorGrid.Children.Add(BuildCostMetricCard(
            "真实消耗",
            DshUsageStats.FormatCompactTokens(snap.RealConsumedTokens),
            realDot,
            UsageCostMetric.RealTokens));

        var hitDot = DshWidgets.InfoDot("缓存命中率", "缓存读取 / (新增输入 + 缓存写入 + 缓存读取)。");
        ButtonFx.Wire(hitDot);
        selectorGrid.Children.Add(BuildCostMetricCard(
            "缓存命中",
            string.Create(CultureInfo.InvariantCulture, $"{snap.CacheHitRate:0.0}%"),
            hitDot,
            UsageCostMetric.CacheHit));

        topCardStack.Children.Add(selectorGrid);

        bool useHourly = string.Equals(_usageRange, "24h", StringComparison.Ordinal);
        var series = useHourly ? snap.HourlySeries : snap.DailySeries;
        string metricTitle = _usageCostMetric switch
        {
            UsageCostMetric.Requests => "请求数",
            UsageCostMetric.RealTokens => "真实消耗",
            UsageCostMetric.CacheHit => "缓存命中率",
            _ => "成本",
        };
        string chartTitle = metricTitle + (useHourly ? " · 按小时" : " · 按日");
        topCardStack.Children.Add(BuildCostBarChart(chartTitle, series, _usageCostMetric, snap.CurrencySymbol));

        var topCard = DshWidgets.Card(topCardStack, new Thickness(0, 0, 8, 8));
        topCard.Padding = new Thickness(12, 8, 12, 10);
        UsageRoot.Children.Add(topCard);

        UsageRoot.Children.Add(BuildCostBottomTableCard(snap));
    }

    private Border BuildCostMetricCard(string label, string value, UIElement? infoDot, UsageCostMetric metric)
    {
        bool active = _usageCostMetric == metric;
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 2, 2, 4) };
        var lbl = DshWidgets.Text(label, 11, active ? DshWidgets.TextPrimary : DshWidgets.TextSecondary);
        headRow.Children.Add(lbl);
        if (infoDot != null)
        {
            if (infoDot is FrameworkElement fe) fe.Margin = new Thickness(4, 0, 0, 0);
            headRow.Children.Add(infoDot);
        }
        Grid.SetRow(headRow, 0);
        root.Children.Add(headRow);

        var valTb = new TextBlock
        {
            Text = value,
            FontSize = 17.5,
            FontWeight = FontWeights.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = value,
            Margin = new Thickness(2, 0, 2, 8),
        };
        DshWidgets.BindToken(valTb, TextBlock.ForegroundProperty, "Brush.Text.Primary", DshWidgets.TextPrimary);
        Grid.SetRow(valTb, 1);
        root.Children.Add(valTb);

        var underline = new Border
        {
            Height = 2,
            CornerRadius = new CornerRadius(1),
            Background = active
                ? new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8))
                : Brushes.Transparent,
        };
        Grid.SetRow(underline, 2);
        root.Children.Add(underline);

        var host = new Border
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Cursor = Cursors.Hand,
            Child = root,
            Margin = new Thickness(0, 0, 6, 0),
            Padding = new Thickness(6, 4, 6, 0),
            CornerRadius = new CornerRadius(6, 6, 0, 0),
        };
        DshWidgets.BindToken(host, Border.BorderBrushProperty, "Brush.Border.Subtle", DshWidgets.Divider);
        ButtonFx.Wire(host);
        host.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (_usageCostMetric == metric) return;
            _usageCostMetric = metric;
            RenderUsageView();
        };
        return host;
    }

    private static UIElement BuildCostBarChart(
        string title,
        IReadOnlyList<DshUsageStats.ChartPoint> series,
        UsageCostMetric metric,
        string currencySymbol)
    {
        var panel = new StackPanel();
        var titleTb = DshWidgets.Text(title, 12, DshWidgets.TextPrimary, FontWeights.SemiBold);
        titleTb.Margin = new Thickness(0, 0, 0, 10);
        panel.Children.Add(titleTb);

        double maxVal = 0;
        double[] values = new double[series.Count];
        for (int i = 0; i < series.Count; i++)
        {
            double v = metric switch
            {
                UsageCostMetric.Requests => series[i].Requests,
                UsageCostMetric.RealTokens => series[i].RealConsumedTokens,
                UsageCostMetric.CacheHit => series[i].CacheHitRate,
                _ => series[i].Cost,
            };
            values[i] = v;
            if (v > maxVal) maxVal = v;
        }
        if (metric == UsageCostMetric.CacheHit) maxVal = Math.Max(100, maxVal);
        if (maxVal <= 0) maxVal = 1;

        var chartGrid = new Grid { Height = 142 };
        chartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        chartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        chartGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(112) });
        chartGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });

        var yCol = new Grid();
        yCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        yCol.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        yCol.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var yTop = DshWidgets.Text(FormatChartAxisValue(maxVal, metric, currencySymbol), 10, DshWidgets.TextTertiary);
        yTop.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(yTop, 0);
        yCol.Children.Add(yTop);

        var yMid = DshWidgets.Text(FormatChartAxisValue(maxVal * 0.5, metric, currencySymbol), 10, DshWidgets.TextTertiary);
        yMid.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(yMid, 1);
        yCol.Children.Add(yMid);

        var yBot = DshWidgets.Text(FormatChartAxisValue(0, metric, currencySymbol), 10, DshWidgets.TextTertiary);
        yBot.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRow(yBot, 2);
        yCol.Children.Add(yBot);

        Grid.SetColumn(yCol, 0);
        Grid.SetRow(yCol, 0);
        chartGrid.Children.Add(yCol);

        var plotArea = new Grid();
        var refGrid = new Grid();
        refGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        refGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        for (int r = 0; r < 2; r++)
        {
            var line = DshWidgets.Rule(1);
            line.Opacity = 0.45;
            line.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetRow(line, r);
            refGrid.Children.Add(line);
        }
        plotArea.Children.Add(refGrid);

        int count = Math.Max(1, series.Count);
        var barsGrid = new UniformGrid { Rows = 1, Columns = count };
        Color barColor = Color.FromRgb(0x13, 0xB5, 0xEA);
        Color barHover = Color.FromRgb(0x38, 0xBD, 0xF8);

        for (int i = 0; i < series.Count; i++)
        {
            var pt = series[i];
            double v = values[i];
            double h = v <= 0 ? 0 : Math.Max(3.0, Math.Round(104.0 * (v / maxVal)));
            var slot = new Grid { Margin = new Thickness(1.5, 0, 1.5, 0), Background = Brushes.Transparent };
            var bar = new Border
            {
                Height = h,
                VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                Background = v > 0 ? new SolidColorBrush(barColor) : Brushes.Transparent,
                MaxWidth = 26,
                ToolTip = string.Create(CultureInfo.InvariantCulture,
                    $"{pt.Label}\n{MetricTitleForTip(metric)}: {FormatChartAxisValue(v, metric, currencySymbol)}\n成本: {currencySymbol}{pt.Cost:0.00} · 请求: {pt.Requests:N0}"),
            };
            slot.MouseEnter += (_, _) =>
            {
                if (v > 0) bar.Background = new SolidColorBrush(barHover);
            };
            slot.MouseLeave += (_, _) =>
            {
                if (v > 0) bar.Background = new SolidColorBrush(barColor);
            };
            slot.Children.Add(bar);
            barsGrid.Children.Add(slot);
        }
        plotArea.Children.Add(barsGrid);
        Grid.SetColumn(plotArea, 1);
        Grid.SetRow(plotArea, 0);
        chartGrid.Children.Add(plotArea);

        int tickCount = Math.Min(6, series.Count);
        var xGrid = new UniformGrid { Rows = 1, Columns = Math.Max(1, tickCount), Margin = new Thickness(0, 5, 0, 0) };
        if (tickCount == 0)
        {
            xGrid.Children.Add(DshWidgets.Text("", 10, DshWidgets.TextTertiary));
        }
        else
        {
            for (int t = 0; t < tickCount; t++)
            {
                int idx = tickCount == 1 ? 0 : (int)Math.Round(t * (series.Count - 1.0) / (tickCount - 1.0));
                var tb = new TextBlock
                {
                    Text = series[idx].Label,
                    FontSize = 10,
                    TextTrimming = TextTrimming.None,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = t == 0
                        ? HorizontalAlignment.Left
                        : (t == tickCount - 1 ? HorizontalAlignment.Right : HorizontalAlignment.Center),
                };
                DshWidgets.BindToken(tb, TextBlock.ForegroundProperty, "Brush.Text.Tertiary", DshWidgets.TextTertiary);
                xGrid.Children.Add(tb);
            }
        }
        Grid.SetColumn(xGrid, 1);
        Grid.SetRow(xGrid, 1);
        chartGrid.Children.Add(xGrid);

        panel.Children.Add(chartGrid);
        return panel;

        static string MetricTitleForTip(UsageCostMetric m) => m switch
        {
            UsageCostMetric.Requests => "请求数",
            UsageCostMetric.RealTokens => "真实消耗",
            UsageCostMetric.CacheHit => "缓存命中率",
            _ => "成本",
        };
    }

    private static string FormatChartAxisValue(double val, UsageCostMetric metric, string currencySymbol) => metric switch
    {
        UsageCostMetric.Requests => Math.Round(val).ToString("N0", CultureInfo.InvariantCulture),
        UsageCostMetric.RealTokens => DshUsageStats.FormatCompactTokens((long)Math.Round(val)),
        UsageCostMetric.CacheHit => string.Create(CultureInfo.InvariantCulture, $"{val:0}%"),
        _ => val >= 10
            ? string.Create(CultureInfo.InvariantCulture, $"{currencySymbol}{Math.Round(val):0}")
            : val > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{currencySymbol}{val:0.0}")
                : currencySymbol + "0",
    };

    private Border BuildCostBottomTableCard(DshUsageStats.UsageSnapshot snap)
    {
        var stack = new StackPanel();

        var tabRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        tabs.Children.Add(BuildTableTabItem("请求日志", snap.AllRequests?.Count ?? snap.RecentRequests.Count, _usageGroupTab == UsageGroupTab.Requests, () =>
        {
            _usageGroupTab = UsageGroupTab.Requests;
            RenderUsageView();
        }));
        tabs.Children.Add(BuildTableTabItem("供应商", snap.Providers.Count, _usageGroupTab == UsageGroupTab.Providers, () =>
        {
            _usageGroupTab = UsageGroupTab.Providers;
            RenderUsageView();
        }));
        tabs.Children.Add(BuildTableTabItem("模型", snap.Models.Count, _usageGroupTab == UsageGroupTab.Models, () =>
        {
            _usageGroupTab = UsageGroupTab.Models;
            RenderUsageView();
        }));
        Grid.SetColumn(tabs, 0);
        tabRow.Children.Add(tabs);

        var note = DshWidgets.Text(
            snap.PeakPricingEnabled ? "左右滑动看全列 · 含峰谷计算" : "左右滑动看全列 · 平价计算",
            10.5, DshWidgets.TextTertiary);
        note.HorizontalAlignment = HorizontalAlignment.Right;
        note.VerticalAlignment = VerticalAlignment.Center;
        note.ToolTip = "点击顶部「请求日志」可筛选/分页并展开四桶计算公式";
        Grid.SetColumn(note, 1);
        tabRow.Children.Add(note);

        stack.Children.Add(tabRow);
        stack.Children.Add(DshWidgets.Rule(1));

        FrameworkElement tableBody = _usageGroupTab == UsageGroupTab.Requests
            ? BuildRequestsTable(snap)
            : BuildGroupTable(_usageGroupTab == UsageGroupTab.Providers ? snap.Providers : snap.Models,
                byProvider: _usageGroupTab == UsageGroupTab.Providers,
                currencySymbol: snap.CurrencySymbol);

        var tableScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 10, 4),
            Content = tableBody,
        };
        BindUsageListScroll(tableScroll, tableBody, reservedOverhead: 396, minMaxHeight: 130, minTableWidth: _usageGroupTab == UsageGroupTab.Requests ? 740 : 620);
        stack.Children.Add(tableScroll);

        var card = DshWidgets.Card(stack, new Thickness(0, 0, 8, 8));
        card.Padding = new Thickness(12, 10, 12, 12);
        return card;
    }

    private static UIElement BuildTableTabItem(string label, int count, bool active, Action onClick)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var txt = DshWidgets.Text(label, 12, active ? DshWidgets.TextPrimary : DshWidgets.TextSecondary,
            active ? FontWeights.SemiBold : FontWeights.Normal);
        txt.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(txt);

        var badge = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(5, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DshWidgets.BindToken(badge, Border.BackgroundProperty, "Brush.Surface.Button", DshWidgets.ButtonBg);
        badge.Child = DshWidgets.Text(count.ToString("N0", CultureInfo.InvariantCulture), 10, DshWidgets.TextSecondary);
        panel.Children.Add(badge);

        var underline = new Border
        {
            Height = 2,
            Margin = new Thickness(0, 6, 0, 0),
            Background = Brushes.Transparent,
        };
        if (active)
            DshWidgets.BindToken(underline, Border.BackgroundProperty, "Brush.Text.Primary", DshWidgets.TextPrimary);

        var inner = new StackPanel();
        inner.Children.Add(panel);
        inner.Children.Add(underline);

        var hitWrap = new Border
        {
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(6, 6, 0, 0),
            Padding = new Thickness(4, 2, 4, 0),
            Margin = new Thickness(0, 0, 10, 0),
            Cursor = Cursors.Hand,
            Child = inner,
        };
        ButtonFx.Wire(hitWrap);
        hitWrap.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return hitWrap;
    }

    private FrameworkElement BuildRequestsTable(DshUsageStats.UsageSnapshot snap)
    {
        var wrap = new StackPanel { MinWidth = 700, HorizontalAlignment = HorizontalAlignment.Left };
        var cols = new (string Title, double Weight, bool RightAlign)[]
        {
            ("时间", 1.05, false),
            ("应用", 0.95, false),
            ("供应商", 0.95, false),
            ("模型", 1.8, false),
            ("成本", 0.95, true),
            ("新增输入", 0.95, true),
            ("输出", 0.85, true),
            ("缓存命中", 0.95, true),
            ("速度", 1.1, true),
            ("首字", 0.85, true),
        };
        wrap.Children.Add(BuildTableRow(cols, null, isHeader: true));
        wrap.Children.Add(DshWidgets.Rule(1));

        bool isDayRange = string.Equals(_usageRange, "24h", StringComparison.Ordinal);
        int showCount = Math.Min(60, snap.RecentRequests.Count);
        for (int i = 0; i < showCount; i++)
        {
            var r = snap.RecentRequests[i];
            string timeText = FormatLocalRowTime(r.At, isDayRange);
            string costText = string.Create(CultureInfo.InvariantCulture, $"{(r.CostEstimated ? "~" : "")}{snap.CurrencySymbol}{r.Cost:0.0000}");
            string speedText = r.TokPerSec > 0
                ? string.Create(CultureInfo.InvariantCulture, $"≈{Math.Round(r.TokPerSec):0} tok/s")
                : "—";
            string ttftText = r.TtftSec > 0
                ? string.Create(CultureInfo.InvariantCulture, $"≈{r.TtftSec:0.0}s")
                : "—";

            var values = new[]
            {
                timeText,
                r.Source,
                r.Provider,
                r.Model,
                costText,
                r.Input.ToString("N0", CultureInfo.InvariantCulture),
                r.Output.ToString("N0", CultureInfo.InvariantCulture),
                DshUsageStats.FormatCompactTokens(r.CacheRead),
                speedText,
                ttftText,
            };
            wrap.Children.Add(BuildTableRow(cols, values, isHeader: false));
            if (i < showCount - 1) wrap.Children.Add(DshWidgets.Rule(1));
        }

        if (showCount == 0)
            wrap.Children.Add(DshWidgets.Text("当前筛选条件下暂无 DSH 请求记录。", 11.5, DshWidgets.TextTertiary));
        else if (snap.RecentRequests.Count > showCount)
        {
            var moreHint = DshWidgets.Text(
                string.Create(CultureInfo.InvariantCulture, $"已展示最近 {showCount} 条（共 {(snap.AllRequests?.Count ?? snap.RecentRequests.Count):N0} 条，可点顶部「请求日志」筛选翻页）。"),
                10.5, DshWidgets.TextTertiary);
            moreHint.Margin = new Thickness(0, 8, 0, 0);
            wrap.Children.Add(moreHint);
        }

        return wrap;
    }

    private static FrameworkElement BuildGroupTable(IReadOnlyList<DshUsageStats.GroupRow> rows, bool byProvider, string currencySymbol)
    {
        var wrap = new StackPanel { MinWidth = 580, HorizontalAlignment = HorizontalAlignment.Left };
        var cols = new (string Title, double Weight, bool RightAlign)[]
        {
            (byProvider ? "供应商" : "模型", 2.3, false),
            ("请求数", 0.9, true),
            ("占比", 0.8, true),
            ("成本", 0.95, true),
            ("新增输入", 0.95, true),
            ("输出", 0.95, true),
            ("缓存命中", 0.95, true),
            ("均速", 1.0, true),
            ("首字", 0.8, true),
        };
        wrap.Children.Add(BuildTableRow(cols, null, isHeader: true));
        wrap.Children.Add(DshWidgets.Rule(1));

        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            string name = byProvider ? r.Provider : r.Model;
            var values = new[]
            {
                name,
                r.Requests.ToString("N0", CultureInfo.InvariantCulture),
                string.Create(CultureInfo.InvariantCulture, $"{r.SharePct:0.0}%"),
                string.Create(CultureInfo.InvariantCulture, $"{currencySymbol}{r.Cost:0.00}"),
                DshUsageStats.FormatCompactTokens(r.Input),
                DshUsageStats.FormatCompactTokens(r.Output),
                DshUsageStats.FormatCompactTokens(r.CacheRead),
                r.AvgTokPerSec > 0 ? string.Create(CultureInfo.InvariantCulture, $"≈{Math.Round(r.AvgTokPerSec):0} tok/s") : "—",
                r.AvgTtftSec > 0 ? string.Create(CultureInfo.InvariantCulture, $"≈{r.AvgTtftSec:0.0}s") : "—",
            };
            wrap.Children.Add(BuildTableRow(cols, values, isHeader: false));
            if (i < rows.Count - 1) wrap.Children.Add(DshWidgets.Rule(1));
        }

        if (rows.Count == 0)
            wrap.Children.Add(DshWidgets.Text("当前筛选条件下暂无汇总数据。", 11.5, DshWidgets.TextTertiary));

        return wrap;
    }

    private static Grid BuildTableRow(
        (string Title, double Weight, bool RightAlign)[] cols,
        string[]? values,
        bool isHeader,
        int statusColIndex = -1,
        bool statusIsError = false,
        bool pixelWidths = false)
    {
        var g = new Grid { Margin = new Thickness(0, isHeader ? 7 : 6, 0, isHeader ? 7 : 6) };
        for (int i = 0; i < cols.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(cols[i].Weight, pixelWidths ? GridUnitType.Pixel : GridUnitType.Star)
            });
            string txt = isHeader ? cols[i].Title : (values != null && i < values.Length ? values[i] : "");
            var tb = new TextBlock
            {
                Text = txt,
                FontSize = isHeader ? 11 : 11.5,
                FontWeight = (!isHeader && (i == statusColIndex || cols[i].Title == "成本")) ? FontWeights.SemiBold : FontWeights.Normal,
                HorizontalAlignment = cols[i].RightAlign ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0),
                ToolTip = txt,
            };
            if (!isHeader && i == statusColIndex)
            {
                Color sc = statusIsError ? DshWidgets.Warn : DshWidgets.Ok;
                string sk = statusIsError ? "Brush.Semantic.Warn" : "Brush.Semantic.Ok";
                DshWidgets.BindToken(tb, TextBlock.ForegroundProperty, sk, sc);
            }
            else
            {
                Color tokenColor = isHeader ? DshWidgets.TextTertiary : DshWidgets.TextPrimary;
                string tokenName = isHeader ? "Brush.Text.Tertiary" : "Brush.Text.Primary";
                DshWidgets.BindToken(tb, TextBlock.ForegroundProperty, tokenName, tokenColor);
            }
            Grid.SetColumn(tb, i);
            g.Children.Add(tb);
        }
        return g;
    }
}
