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
    // 2. 专属「请求日志」子页签（复刻 CC Switch，严格 DSH-Only + 筛选/分页/计费明细）
    // ════════════════════════════════════════════════════════════════════════
    private void RenderUsageRequestsSection(DshUsageStats.UsageSnapshot snap)
    {
        var allRows = snap.AllRequests ?? snap.RecentRequests;
        var cardStack = new StackPanel();

        // 顶行：请求日志 N | 供应商 M | 模型 K + 右侧状态统计徽标
        var tabRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        tabs.Children.Add(BuildTableTabItem("请求日志", allRows.Count, _usageReqViewTab == UsageGroupTab.Requests, () =>
        {
            _usageReqViewTab = UsageGroupTab.Requests;
            RenderUsageView();
        }));
        tabs.Children.Add(BuildTableTabItem("供应商", snap.Providers.Count, _usageReqViewTab == UsageGroupTab.Providers, () =>
        {
            _usageReqViewTab = UsageGroupTab.Providers;
            RenderUsageView();
        }));
        tabs.Children.Add(BuildTableTabItem("模型", snap.Models.Count, _usageReqViewTab == UsageGroupTab.Models, () =>
        {
            _usageReqViewTab = UsageGroupTab.Models;
            RenderUsageView();
        }));
        Grid.SetColumn(tabs, 0);
        tabRow.Children.Add(tabs);

        var statsBadges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        statsBadges.Children.Add(DshWidgets.Badge(string.Create(CultureInfo.InvariantCulture, $"200:{snap.RequestOkCount:N0}"), DshWidgets.Ok));
        var errBadge = DshWidgets.Badge(string.Create(CultureInfo.InvariantCulture, $"重试:{snap.RequestErrorCount:N0}"), snap.RequestErrorCount > 0 ? DshWidgets.Warn : DshWidgets.TextTertiary);
        errBadge.Margin = new Thickness(5, 0, 0, 0);
        statsBadges.Children.Add(errBadge);
        Grid.SetColumn(statsBadges, 2);
        tabRow.Children.Add(statsBadges);

        cardStack.Children.Add(tabRow);
        cardStack.Children.Add(DshWidgets.Rule(1));

        if (_usageReqViewTab == UsageGroupTab.Requests)
        {
            // 筛选工具行 A：状态码下拉 + 供应商下拉 + 列显隐切换
            var filterRowA = new Grid { Margin = new Thickness(0, 8, 0, 6) };
            filterRowA.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            filterRowA.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            filterRowA.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            filterRowA.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            bool updatingFilterCombos = true;
            var statusCombo = DshWidgets.Combo();
            statusCombo.Width = 112;
            statusCombo.Height = 28;
            statusCombo.Margin = new Thickness(0, 0, 6, 0);
            var stOpts = new[] { ("全部状态", "all"), ("成功 (200)", "ok"), ("失败/重试", "error") };
            int stSel = 0;
            for (int i = 0; i < stOpts.Length; i++)
            {
                statusCombo.Items.Add(new ComboBoxItem { Content = stOpts[i].Item1, Tag = stOpts[i].Item2 });
                if (string.Equals(stOpts[i].Item2, _usageReqStatus, StringComparison.Ordinal)) stSel = i;
            }
            statusCombo.SelectedIndex = stSel;

            var provCombo = DshWidgets.Combo();
            provCombo.Width = 148;
            provCombo.Height = 28;
            provCombo.Margin = new Thickness(0, 0, 6, 0);
            provCombo.Items.Add(new ComboBoxItem { Content = "全部供应商", Tag = "all" });
            int provSel = 0;
            var provNames = allRows.Select(r => r.Provider).Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            for (int i = 0; i < provNames.Count; i++)
            {
                provCombo.Items.Add(new ComboBoxItem { Content = provNames[i], Tag = provNames[i] });
                if (string.Equals(provNames[i], _usageReqProvider, StringComparison.OrdinalIgnoreCase)) provSel = i + 1;
            }
            provCombo.SelectedIndex = provSel;
            updatingFilterCombos = false;

            statusCombo.SelectionChanged += (_, _) =>
            {
                if (updatingFilterCombos) return;
                if (statusCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is string st && !string.Equals(st, _usageReqStatus, StringComparison.Ordinal))
                {
                    _usageReqStatus = st;
                    _usageReqPage = 1;
                    _usageSelectedReqId = null;
                    UpdateReqBodyHost(snap);
                }
            };
            provCombo.SelectionChanged += (_, _) =>
            {
                if (updatingFilterCombos) return;
                if (provCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is string pv && !string.Equals(pv, _usageReqProvider, StringComparison.Ordinal))
                {
                    _usageReqProvider = pv;
                    _usageReqPage = 1;
                    _usageSelectedReqId = null;
                    UpdateReqBodyHost(snap);
                }
            };

            Grid.SetColumn(statusCombo, 0);
            filterRowA.Children.Add(statusCombo);
            Grid.SetColumn(provCombo, 1);
            filterRowA.Children.Add(provCombo);

            var colToggleBtn = BuildSegmentBtn(_usageReqCompactCols ? "完整列" : "精简列", _usageReqCompactCols, () =>
            {
                _usageReqCompactCols = !_usageReqCompactCols;
                RenderUsageView();
            }, compact: true);
            Grid.SetColumn(colToggleBtn, 3);
            filterRowA.Children.Add(colToggleBtn);
            cardStack.Children.Add(filterRowA);

            // 筛选工具行 B：SearchBox（局部更新列表容器，打字绝不失焦）+ 右侧点击提示
            var filterRowB = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            filterRowB.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            filterRowB.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var (searchHost, searchBox) = DshWidgets.SearchBox("过滤模型 / 供应商 / 项目…", 260, _usageReqSearch);
            searchBox.TextChanged += (_, _) =>
            {
                string next = searchBox.Text ?? "";
                if (string.Equals(next, _usageReqSearch, StringComparison.Ordinal)) return;
                _usageReqSearch = next;
                _usageReqPage = 1;
                _usageSelectedReqId = null;
                UpdateReqBodyHost(snap);
            };
            Grid.SetColumn(searchHost, 0);
            filterRowB.Children.Add(searchHost);

            var clickTip = DshWidgets.Text("点击行看公式明细", 10.5, DshWidgets.TextTertiary);
            clickTip.HorizontalAlignment = HorizontalAlignment.Right;
            clickTip.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(clickTip, 1);
            filterRowB.Children.Add(clickTip);
            cardStack.Children.Add(filterRowB);

            _usageReqBodyHost = new StackPanel();
            cardStack.Children.Add(_usageReqBodyHost);
            UpdateReqBodyHost(snap);
        }
        else
        {
            var groupTable = BuildGroupTable(
                _usageReqViewTab == UsageGroupTab.Providers ? snap.Providers : snap.Models,
                byProvider: _usageReqViewTab == UsageGroupTab.Providers,
                currencySymbol: snap.CurrencySymbol);
            var groupScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 6, 0, 0),
                Content = groupTable,
            };
            BindUsageListScroll(groupScroll, groupTable, reservedOverhead: 154, minMaxHeight: 260, minTableWidth: 620);
            cardStack.Children.Add(groupScroll);
        }

        var card = DshWidgets.Card(cardStack, new Thickness(0, 0, 8, 8));
        card.Padding = new Thickness(12, 10, 12, 12);
        UsageRoot.Children.Add(card);
    }

    private void UpdateReqBodyHost(DshUsageStats.UsageSnapshot snap)
    {
        if (_usageReqBodyHost == null) return;
        _usageReqBodyHost.Children.Clear();

        var source = snap.AllRequests ?? snap.RecentRequests;
        string q = (_usageReqSearch ?? "").Trim();
        var filtered = new List<DshUsageStats.RequestRow>();
        foreach (var r in source)
        {
            bool isErr = string.Equals(r.StopReason, "retry", StringComparison.Ordinal) || r.StatusCode >= 400 || r.StatusCode == 0;
            if (_usageReqStatus == "ok" && isErr) continue;
            if (_usageReqStatus == "error" && !isErr) continue;
            if (!string.Equals(_usageReqProvider, "all", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(r.Provider, _usageReqProvider, StringComparison.OrdinalIgnoreCase)) continue;
            if (q.Length > 0)
            {
                bool match = r.Model.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || r.Provider.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || r.Project.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || r.ErrorCode.Contains(q, StringComparison.OrdinalIgnoreCase);
                if (!match) continue;
            }
            filtered.Add(r);
        }

        int total = filtered.Count;
        int totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)UsageReqPageSize));
        if (_usageReqPage > totalPages) _usageReqPage = totalPages;
        if (_usageReqPage < 1) _usageReqPage = 1;
        int skip = (_usageReqPage - 1) * UsageReqPageSize;
        var pageRows = filtered.Skip(skip).Take(UsageReqPageSize).ToList();

        var cols = _usageReqCompactCols
            ? new (string Title, double Weight, bool RightAlign)[]
            {
                ("时间", 1.15, false),
                ("供应商", 1.15, false),
                ("模型", 2.2, false),
                ("状态", 0.85, true),
                ("成本", 1.0, true),
                ("输入/输出", 1.15, true),
                ("缓存命中", 1.0, true),
            }
            : new (string Title, double Weight, bool RightAlign)[]
            {
                ("时间", 1.1, false),
                ("应用", 1.05, false),
                ("供应商", 1.0, false),
                ("模型", 2.0, false),
                ("状态", 0.9, true),
                ("成本", 1.0, true),
                ("新增输入", 0.95, true),
                ("输出", 0.85, true),
                ("缓存命中", 0.95, true),
                ("速度", 1.1, true),
                ("首字", 0.85, true),
            };
        double minTableW = _usageReqCompactCols ? 540 : 740;
        var wrap = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };

        var headerRow = BuildTableRow(cols, null, isHeader: true, pixelWidths: false);
        headerRow.Margin = new Thickness(4, 7, 4, 7);
        wrap.Children.Add(headerRow);
        wrap.Children.Add(DshWidgets.Rule(1));

        bool isDayRange = string.Equals(_usageRange, "24h", StringComparison.Ordinal);
        DshUsageStats.RequestRow? selectedRow = null;

        for (int i = 0; i < pageRows.Count; i++)
        {
            var r = pageRows[i];
            string rowKey = string.IsNullOrEmpty(r.Id) ? string.Create(CultureInfo.InvariantCulture, $"{r.At}:{i}") : r.Id;
            bool isSel = string.Equals(rowKey, _usageSelectedReqId, StringComparison.Ordinal);
            if (isSel) selectedRow = r;

            bool isErr = string.Equals(r.StopReason, "retry", StringComparison.Ordinal) || r.StatusCode >= 400 || r.StatusCode == 0;
            string stText = string.Equals(r.StopReason, "retry", StringComparison.Ordinal)
                ? (string.IsNullOrEmpty(r.ErrorCode) ? "RETRY" : r.ErrorCode)
                : r.StatusCode.ToString(CultureInfo.InvariantCulture);

            string timeText = FormatLocalRowTime(r.At, isDayRange);
            string costText = string.Create(CultureInfo.InvariantCulture, $"{(r.CostEstimated ? "~" : "")}{snap.CurrencySymbol}{r.Cost:0.0000}");
            string speedText = r.TokPerSec > 0 ? string.Create(CultureInfo.InvariantCulture, $"≈{Math.Round(r.TokPerSec):0} tok/s") : "—";
            string ttftText = r.TtftSec > 0 ? string.Create(CultureInfo.InvariantCulture, $"≈{r.TtftSec:0.0}s") : "—";

            string[] values = _usageReqCompactCols
                ? new[]
                {
                    timeText,
                    r.Provider,
                    r.Model,
                    stText,
                    costText,
                    string.Create(CultureInfo.InvariantCulture, $"{DshUsageStats.FormatCompactTokens(r.Input)}/{DshUsageStats.FormatCompactTokens(r.Output)}"),
                    DshUsageStats.FormatCompactTokens(r.CacheRead),
                }
                : new[]
                {
                    timeText,
                    r.Source,
                    r.Provider,
                    r.Model,
                    stText,
                    costText,
                    r.Input.ToString("N0", CultureInfo.InvariantCulture),
                    r.Output.ToString("N0", CultureInfo.InvariantCulture),
                    DshUsageStats.FormatCompactTokens(r.CacheRead),
                    speedText,
                    ttftText,
                };

            int statusColIdx = _usageReqCompactCols ? 3 : 4;
            var rowGrid = BuildTableRow(cols, values, isHeader: false, statusColIndex: statusColIdx, statusIsError: isErr, pixelWidths: false);
            var rowBtn = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(4, 0, 4, 0),
                Cursor = Cursors.Hand,
                Child = rowGrid,
            };
            if (isSel)
                DshWidgets.BindToken(rowBtn, Border.BackgroundProperty, "Brush.Surface.Button", DshWidgets.ButtonBg);
            else
                rowBtn.Background = Brushes.Transparent;

            ButtonFx.Wire(rowBtn);
            rowBtn.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _usageSelectedReqId = isSel ? null : rowKey;
                UpdateReqBodyHost(snap);
            };
            wrap.Children.Add(rowBtn);
            if (i < pageRows.Count - 1) wrap.Children.Add(DshWidgets.Rule(1));
        }

        if (pageRows.Count == 0)
            wrap.Children.Add(DshWidgets.Text("当前筛选条件下暂无 DSH 请求日志。", 11.5, DshWidgets.TextTertiary));

        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 10, 4),
            Content = wrap,
        };
        BindUsageListScroll(scroller, wrap, reservedOverhead: selectedRow != null ? 368 : 233, minMaxHeight: 180, minTableWidth: minTableW);
        _usageReqBodyHost.Children.Add(scroller);

        // 选中行展开计费公式明细
        if (selectedRow != null)
        {
            var dStack = new StackPanel();
            var dHead = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            dHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dTitle = DshWidgets.Text(
                string.Create(CultureInfo.InvariantCulture, $"{selectedRow.Source} · {selectedRow.Provider}/{selectedRow.Model}"),
                11.5, DshWidgets.TextPrimary, FontWeights.SemiBold);
            Grid.SetColumn(dTitle, 0);
            dHead.Children.Add(dTitle);
            var dBadge = DshWidgets.Badge(
                string.Create(CultureInfo.InvariantCulture, $"{selectedRow.TierLabel} · ×{selectedRow.Multiplier:0.##}"),
                DshWidgets.Accent);
            Grid.SetColumn(dBadge, 1);
            dHead.Children.Add(dBadge);
            dStack.Children.Add(dHead);

            dStack.Children.Add(DshWidgets.Text(
                string.Create(CultureInfo.InvariantCulture,
                    $"项目: {selectedRow.Project} · 状态: {(selectedRow.StatusCode > 0 ? selectedRow.StatusCode.ToString(CultureInfo.InvariantCulture) : selectedRow.ErrorCode)} · USD ${selectedRow.CostUsd:0.000000} · CNY ¥{selectedRow.CostCny:0.000000}"),
                10.5, DshWidgets.TextSecondary, wrap: true));

            if (!string.Equals(selectedRow.StopReason, "retry", StringComparison.Ordinal))
            {
                dStack.Children.Add(DshWidgets.Text(
                    string.Create(CultureInfo.InvariantCulture,
                        $"四桶明细({snap.CurrencySymbol}): 输入 {selectedRow.Input:N0} ({snap.CurrencySymbol}{selectedRow.InputCost:0.00000}) + 输出 {selectedRow.Output:N0} ({snap.CurrencySymbol}{selectedRow.OutputCost:0.00000}) + 缓存命中 {selectedRow.CacheRead:N0} ({snap.CurrencySymbol}{selectedRow.CacheReadCost:0.00000}) + 缓存写 {selectedRow.CacheWrite:N0} ({snap.CurrencySymbol}{selectedRow.CacheWriteCost:0.00000}) · 缓存省下 {snap.CurrencySymbol}{selectedRow.CacheSaved:0.0000}"),
                    10.5, DshWidgets.TextTertiary, wrap: true));
            }
            var detailPanel = DshWidgets.Panel(dStack, new Thickness(0, 8, 0, 4));
            detailPanel.Padding = new Thickness(10, 8, 10, 8);
            _usageReqBodyHost.Children.Add(detailPanel);
        }

        // 底部分页栏
        var pager = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        pager.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pager.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pageInfo = DshWidgets.Text(
            string.Create(CultureInfo.InvariantCulture, $"第 {_usageReqPage} / {totalPages} 页 · 共 {total:N0} 条"),
            11, DshWidgets.TextTertiary);
        pageInfo.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(pageInfo, 0);
        pager.Children.Add(pageInfo);

        var pageBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var prevBtn = DshWidgets.SmallButton("上一页", "normal");
        prevBtn.Padding = new Thickness(9, 3, 9, 3);
        prevBtn.Margin = new Thickness(0, 0, 6, 0);
        prevBtn.IsEnabled = _usageReqPage > 1;
        prevBtn.Click += (_, _) =>
        {
            if (_usageReqPage <= 1) return;
            _usageReqPage--;
            UpdateReqBodyHost(snap);
        };
        var nextBtn = DshWidgets.SmallButton("下一页", "normal");
        nextBtn.Padding = new Thickness(9, 3, 9, 3);
        nextBtn.Margin = new Thickness(0);
        nextBtn.IsEnabled = _usageReqPage < totalPages;
        nextBtn.Click += (_, _) =>
        {
            if (_usageReqPage >= totalPages) return;
            _usageReqPage++;
            UpdateReqBodyHost(snap);
        };
        pageBtns.Children.Add(prevBtn);
        pageBtns.Children.Add(nextBtn);
        Grid.SetColumn(pageBtns, 1);
        pager.Children.Add(pageBtns);

        _usageReqBodyHost.Children.Add(pager);
        ButtonFx.Wire(_usageReqBodyHost);
    }
}
