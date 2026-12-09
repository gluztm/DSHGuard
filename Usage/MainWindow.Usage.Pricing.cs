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
    // 4. 「计费」子页签（共享规则设置 + cost_multiplier 倍率 + 自定义单价 + 交互式金额计算器）
    // ════════════════════════════════════════════════════════════════════════
    private void RenderUsagePricingSection(DshUsageStats.UsageSnapshot? snap)
    {
        // 卡片 1：全局计费设置
        var ruleStack = new StackPanel();
        ruleStack.Children.Add(DshWidgets.Text("全局计费规则（与伴生插件共享 ~/.dsh/guard-state/usage-pricing.json）", 12, DshWidgets.TextPrimary, FontWeights.SemiBold));

        var ruleGrid = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        ruleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ruleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var fxPanel = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        fxPanel.Children.Add(DshWidgets.Text("USD → CNY 汇率", 10.5, DshWidgets.TextSecondary));
        var (fxHost, fxBox) = DshWidgets.Input("7.2", 160);
        fxHost.Width = double.NaN;
        fxHost.HorizontalAlignment = HorizontalAlignment.Stretch;
        fxHost.Margin = new Thickness(0, 4, 0, 0);
        fxBox.Text = _usageFxDraft;
        fxBox.TextChanged += (_, _) => _usageFxDraft = fxBox.Text ?? "7.2";
        fxPanel.Children.Add(fxHost);
        Grid.SetColumn(fxPanel, 0);
        ruleGrid.Children.Add(fxPanel);

        var curPanel = new StackPanel();
        curPanel.Children.Add(DshWidgets.Text("默认展示币种", 10.5, DshWidgets.TextSecondary));
        var curTrack = BuildCapsuleTrack();
        curTrack.Margin = new Thickness(0, 4, 0, 0);
        curTrack.HorizontalAlignment = HorizontalAlignment.Left;
        var curSeg = new StackPanel { Orientation = Orientation.Horizontal };
        curSeg.Children.Add(BuildSegmentBtn("USD ($)", string.Equals(_usagePricing.Currency, "USD", StringComparison.OrdinalIgnoreCase), () =>
        {
            _usagePricing.Currency = "USD";
            SaveUsagePricingAndRefresh(reCollectFromDisk: snap != null);
        }, compact: true));
        curSeg.Children.Add(BuildSegmentBtn("CNY (¥)", string.Equals(_usagePricing.Currency, "CNY", StringComparison.OrdinalIgnoreCase), () =>
        {
            _usagePricing.Currency = "CNY";
            SaveUsagePricingAndRefresh(reCollectFromDisk: snap != null);
        }, compact: true));
        curTrack.Child = curSeg;
        curPanel.Children.Add(curTrack);
        Grid.SetColumn(curPanel, 1);
        ruleGrid.Children.Add(curPanel);
        ruleStack.Children.Add(ruleGrid);

        var flagsRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var peakBtn = BuildSegmentBtn(
            _usagePricing.PeakPricingEnabled ? "✓ DeepSeek 峰谷 2×" : "○ DeepSeek 峰谷（关）",
            _usagePricing.PeakPricingEnabled,
            () =>
            {
                _usagePricing.PeakPricingEnabled = !_usagePricing.PeakPricingEnabled;
                SaveUsagePricingAndRefresh(reCollectFromDisk: snap != null);
            }, compact: true);
        peakBtn.ToolTip = "工作日北京时间 09:00-12:00 / 14:00-18:00 为 2× 峰价，周末及法定假日全天谷价";
        peakBtn.Margin = new Thickness(0, 0, 8, 0);
        flagsRow.Children.Add(peakBtn);

        var officialCnyBtn = BuildSegmentBtn(
            _usagePricing.UseOfficialCny ? "✓ 官方 CNY 价表优先" : "○ 按汇率折算 CNY",
            _usagePricing.UseOfficialCny,
            () =>
            {
                _usagePricing.UseOfficialCny = !_usagePricing.UseOfficialCny;
                SaveUsagePricingAndRefresh(reCollectFromDisk: snap != null);
            }, compact: true);
        officialCnyBtn.Margin = new Thickness(0, 0, 8, 0);
        flagsRow.Children.Add(officialCnyBtn);

        var saveFxBtn = DshWidgets.SmallButton("保存汇率并重算", "primary");
        saveFxBtn.Padding = new Thickness(10, 4, 10, 4);
        saveFxBtn.MinHeight = 25;
        saveFxBtn.Margin = new Thickness(0);
        saveFxBtn.Click += (_, _) =>
        {
            if (double.TryParse(_usageFxDraft, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) && r >= 0.1 && r <= 100)
                _usagePricing.UsdToCnyRate = r;
            SaveUsagePricingAndRefresh(reCollectFromDisk: snap != null);
        };
        flagsRow.Children.Add(saveFxBtn);
        ruleStack.Children.Add(flagsRow);

        UsageRoot.Children.Add(DshWidgets.Card(ruleStack, new Thickness(0, 0, 8, 8)));

        // 卡片 2：供应商倍率 (cost_multiplier) & 自定义单模型价格覆写
        var multStack = new StackPanel();
        multStack.Children.Add(DshWidgets.Text("供应商倍率 (cost_multiplier) 与单模型价格覆写", 12, DshWidgets.TextPrimary, FontWeights.SemiBold));
        multStack.Children.Add(DshWidgets.Hint("倍率例如 1.0=原价 / 0.5=五折 / 0=免费（中转站/套餐按折扣换算）", 10.5));

        var multRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        var (mpHost, mpBox) = DshWidgets.Input("供应商名（如 deepseek-official）", 175);
        mpBox.Text = _usageMultProvDraft;
        mpBox.TextChanged += (_, _) => _usageMultProvDraft = mpBox.Text ?? "";
        mpHost.Margin = new Thickness(0, 0, 6, 0);

        var (mvHost, mvBox) = DshWidgets.Input("倍率", 76);
        mvBox.Text = _usageMultValDraft;
        mvBox.TextChanged += (_, _) => _usageMultValDraft = mvBox.Text ?? "1.0";
        mvHost.Margin = new Thickness(0, 0, 6, 0);

        var addMultBtn = DshWidgets.SmallButton("应用倍率", "normal");
        addMultBtn.Padding = new Thickness(10, 4, 10, 4);
        addMultBtn.MinHeight = 26;
        addMultBtn.Margin = new Thickness(0);
        addMultBtn.Click += (_, _) =>
        {
            string k = (_usageMultProvDraft ?? "").Trim().ToLowerInvariant();
            if (k.Length == 0) return;
            double m = double.TryParse(_usageMultValDraft, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? Math.Clamp(parsed, 0, 100) : 1.0;
            _usagePricing.ProviderMultipliers[k] = m;
            SaveUsagePricingAndRefresh(reCollectFromDisk: snap != null);
        };
        multRow.Children.Add(mpHost);
        multRow.Children.Add(mvHost);
        multRow.Children.Add(addMultBtn);
        multStack.Children.Add(multRow);

        if (_usagePricing.ProviderMultipliers.Count > 0)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var kv in _usagePricing.ProviderMultipliers.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                string pk = kv.Key;
                var rmBtn = DshWidgets.SmallButton(string.Create(CultureInfo.InvariantCulture, $"{pk}: ×{kv.Value:0.##} ×"), "normal");
                rmBtn.Padding = new Thickness(8, 2, 8, 2);
                rmBtn.MinHeight = 22;
                rmBtn.FontSize = 10.5;
                rmBtn.Margin = new Thickness(0, 0, 5, 4);
                rmBtn.ToolTip = "点击移除该供应商倍率";
                rmBtn.Click += (_, _) =>
                {
                    _usagePricing.ProviderMultipliers.Remove(pk);
                    SaveUsagePricingAndRefresh(reCollectFromDisk: snap != null);
                };
                chips.Children.Add(rmBtn);
            }
            multStack.Children.Add(chips);
        }

        multStack.Children.Add(DshWidgets.Rule(1));
        var ovTitle = DshWidgets.Text("自定义单模型价格 / 本地免费覆写（每 1M Tokens）", 11, DshWidgets.TextSecondary, FontWeights.SemiBold);
        ovTitle.Margin = new Thickness(0, 6, 0, 5);
        multStack.Children.Add(ovTitle);

        var ovGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 6) };
        var (okHost, okBox) = DshWidgets.Input("如 deepseek-chat", 110);
        okHost.Width = double.NaN;
        okBox.Text = _usageOvKeyDraft;
        okBox.TextChanged += (_, _) => _usageOvKeyDraft = okBox.Text ?? "";
        ovGrid.Children.Add(BuildLabeledField("模型标识", okHost, new Thickness(0, 0, 6, 5)));

        var (oiHost, oiBox) = DshWidgets.Input("0", 110);
        oiHost.Width = double.NaN;
        oiBox.Text = _usageOvInDraft;
        oiBox.TextChanged += (_, _) => _usageOvInDraft = oiBox.Text ?? "0";
        ovGrid.Children.Add(BuildLabeledField("输入价 /1M", oiHost, new Thickness(0, 0, 6, 5)));

        var (ooHost, ooBox) = DshWidgets.Input("0", 110);
        ooHost.Width = double.NaN;
        ooBox.Text = _usageOvOutDraft;
        ooBox.TextChanged += (_, _) => _usageOvOutDraft = ooBox.Text ?? "0";
        ovGrid.Children.Add(BuildLabeledField("输出价 /1M", ooHost, new Thickness(0, 0, 0, 5)));

        var (ocrHost, ocrBox) = DshWidgets.Input("0", 110);
        ocrHost.Width = double.NaN;
        ocrBox.Text = _usageOvCrDraft;
        ocrBox.TextChanged += (_, _) => _usageOvCrDraft = ocrBox.Text ?? "0";
        ovGrid.Children.Add(BuildLabeledField("缓存读 /1M", ocrHost, new Thickness(0, 0, 6, 0)));

        var (ocwHost, ocwBox) = DshWidgets.Input("0", 110);
        ocwHost.Width = double.NaN;
        ocwBox.Text = _usageOvCwDraft;
        ocwBox.TextChanged += (_, _) => _usageOvCwDraft = ocwBox.Text ?? "0";
        ovGrid.Children.Add(BuildLabeledField("缓存写 /1M", ocwHost, new Thickness(0, 0, 6, 0)));

        bool initOvCombo = true;
        var ovCurCombo = DshWidgets.Combo("USD", "CNY");
        ovCurCombo.Height = 29;
        ovCurCombo.SelectedIndex = string.Equals(_usageOvCurDraft, "CNY", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        initOvCombo = false;
        ovCurCombo.SelectionChanged += (_, _) =>
        {
            if (initOvCombo) return;
            _usageOvCurDraft = ovCurCombo.SelectedIndex == 1 ? "CNY" : "USD";
        };
        ovGrid.Children.Add(BuildLabeledField("计价币种", ovCurCombo, new Thickness(0)));
        multStack.Children.Add(ovGrid);

        var ovActions = new StackPanel { Orientation = Orientation.Horizontal };
        var freeBtn = BuildSegmentBtn(
            _usageOvFreeDraft ? "✓ 本地/免费 ($0)" : "○ 本地/免费 ($0)",
            _usageOvFreeDraft,
            () =>
            {
                _usageOvFreeDraft = !_usageOvFreeDraft;
                RenderUsageView();
            }, compact: true);
        freeBtn.Margin = new Thickness(0, 0, 8, 0);
        ovActions.Children.Add(freeBtn);

        var saveOvBtn = DshWidgets.SmallButton("保存模型覆写", "normal");
        saveOvBtn.Padding = new Thickness(10, 4, 10, 4);
        saveOvBtn.MinHeight = 25;
        saveOvBtn.Margin = new Thickness(0);
        saveOvBtn.Click += (_, _) =>
        {
            string key = (_usageOvKeyDraft ?? "").Trim();
            if (key.Length == 0) return;
            static double ParseD(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0 ? v : 0;
            _usagePricing.ModelOverrides[key] = new DshUsagePricing.ModelOverrideRule
            {
                Input = ParseD(_usageOvInDraft),
                Output = ParseD(_usageOvOutDraft),
                CacheRead = ParseD(_usageOvCrDraft),
                CacheWrite = ParseD(_usageOvCwDraft),
                Currency = DshUsagePricing.NormalizeCurrency(_usageOvCurDraft),
                FreeLocal = _usageOvFreeDraft,
            };
            SaveUsagePricingAndRefresh(reCollectFromDisk: snap != null);
        };
        ovActions.Children.Add(saveOvBtn);
        multStack.Children.Add(ovActions);

        if (_usagePricing.ModelOverrides.Count > 0)
        {
            var ovChips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var kv in _usagePricing.ModelOverrides.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                string ok = kv.Key;
                string label = kv.Value.FreeLocal
                    ? $"{ok}: $0 本地 ×"
                    : string.Create(CultureInfo.InvariantCulture, $"{ok}: {(kv.Value.Currency == "CNY" ? "¥" : "$")}{kv.Value.Input:0.##}/{kv.Value.Output:0.##} ×");
                var rmOvBtn = DshWidgets.SmallButton(label, "normal");
                rmOvBtn.Padding = new Thickness(8, 2, 8, 2);
                rmOvBtn.MinHeight = 22;
                rmOvBtn.FontSize = 10.5;
                rmOvBtn.Margin = new Thickness(0, 0, 5, 4);
                rmOvBtn.Click += (_, _) =>
                {
                    _usagePricing.ModelOverrides.Remove(ok);
                    SaveUsagePricingAndRefresh(reCollectFromDisk: snap != null);
                };
                ovChips.Children.Add(rmOvBtn);
            }
            multStack.Children.Add(ovChips);
        }

        UsageRoot.Children.Add(DshWidgets.Card(multStack, new Thickness(0, 0, 8, 8)));

        // 卡片 3：交互式金额计算器（独立结果容器，实时重算且输入绝不失焦）
        var calcStack = new StackPanel();
        calcStack.Children.Add(DshWidgets.Text("交互式金额计算器", 12, DshWidgets.TextPrimary, FontWeights.SemiBold));

        var selRow = new Grid { Margin = new Thickness(0, 8, 0, 6) };
        selRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        selRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

        bool initCalcCombos = true;
        var modelCombo = DshWidgets.Combo();
        modelCombo.Height = 29;
        modelCombo.Margin = new Thickness(0, 0, 6, 0);
        int modSel = 0;
        for (int i = 0; i < DshUsagePricing.BuiltInCatalog.Count; i++)
        {
            var entry = DshUsagePricing.BuiltInCatalog[i];
            modelCombo.Items.Add(new ComboBoxItem { Content = $"{entry.Id} ({entry.Provider})", Tag = entry });
            if (string.Equals(entry.Id, _usageCalcModel, StringComparison.OrdinalIgnoreCase)) modSel = i;
        }
        modelCombo.SelectedIndex = modSel;

        var peakCombo = DshWidgets.Combo();
        peakCombo.Height = 29;
        var peakItems = new[] { ("当前时段（自动）", "auto"), ("强制谷时段 (1×)", "offPeak"), ("强制峰时段 (2×)", "peak") };
        int pkSel = 0;
        for (int i = 0; i < peakItems.Length; i++)
        {
            peakCombo.Items.Add(new ComboBoxItem { Content = peakItems[i].Item1, Tag = peakItems[i].Item2 });
            if (string.Equals(peakItems[i].Item2, _usageCalcPeakMode, StringComparison.Ordinal)) pkSel = i;
        }
        peakCombo.SelectedIndex = pkSel;
        initCalcCombos = false;

        modelCombo.SelectionChanged += (_, _) =>
        {
            if (initCalcCombos) return;
            if (modelCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is DshUsagePricing.CatalogEntry ce)
            {
                _usageCalcModel = ce.Id;
                _usageCalcProvider = ce.Provider;
                UpdateCalcResultHost();
            }
        };
        peakCombo.SelectionChanged += (_, _) =>
        {
            if (initCalcCombos) return;
            if (peakCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is string pm)
            {
                _usageCalcPeakMode = pm;
                UpdateCalcResultHost();
            }
        };
        Grid.SetColumn(modelCombo, 0);
        selRow.Children.Add(modelCombo);
        Grid.SetColumn(peakCombo, 1);
        selRow.Children.Add(peakCombo);
        calcStack.Children.Add(selRow);

        var numGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 6) };
        var (ciHost, ciBox) = DshWidgets.Input("0", 90);
        ciHost.Width = double.NaN;
        ciBox.Text = _usageCalcIn;
        ciBox.TextChanged += (_, _) => { _usageCalcIn = ciBox.Text ?? "0"; UpdateCalcResultHost(); };

        var (coHost, coBox) = DshWidgets.Input("0", 90);
        coHost.Width = double.NaN;
        coBox.Text = _usageCalcOut;
        coBox.TextChanged += (_, _) => { _usageCalcOut = coBox.Text ?? "0"; UpdateCalcResultHost(); };

        var (ccrHost, ccrBox) = DshWidgets.Input("0", 90);
        ccrHost.Width = double.NaN;
        ccrBox.Text = _usageCalcCr;
        ccrBox.TextChanged += (_, _) => { _usageCalcCr = ccrBox.Text ?? "0"; UpdateCalcResultHost(); };

        var (cmHost, cmBox) = DshWidgets.Input("1.0", 90);
        cmHost.Width = double.NaN;
        cmBox.Text = _usageCalcMult;
        cmBox.TextChanged += (_, _) => { _usageCalcMult = cmBox.Text ?? "1.0"; UpdateCalcResultHost(); };

        numGrid.Children.Add(BuildLabeledField("新增输入", ciHost, new Thickness(0, 0, 6, 0)));
        numGrid.Children.Add(BuildLabeledField("输出", coHost, new Thickness(0, 0, 6, 0)));
        numGrid.Children.Add(BuildLabeledField("缓存命中", ccrHost, new Thickness(0, 0, 6, 0)));
        numGrid.Children.Add(BuildLabeledField("倍率 (×)", cmHost, new Thickness(0)));
        calcStack.Children.Add(numGrid);

        var presetRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (lbl, pIn, pOut, pCr) in new[]
        {
            ("10K / 2K / 50K", "10000", "2000", "50000"),
            ("100K / 10K / 500K", "100000", "10000", "500000"),
            ("1M / 100K / 0", "1000000", "100000", "0"),
        })
        {
            string sIn = pIn, sOut = pOut, sCr = pCr;
            var pb = DshWidgets.SmallButton(lbl, "normal");
            pb.Padding = new Thickness(8, 3, 8, 3);
            pb.MinHeight = 23;
            pb.FontSize = 10.5;
            pb.Margin = new Thickness(0, 0, 6, 0);
            pb.Click += (_, _) =>
            {
                ciBox.Text = sIn;
                coBox.Text = sOut;
                ccrBox.Text = sCr;
            };
            presetRow.Children.Add(pb);
        }
        calcStack.Children.Add(presetRow);

        _usageCalcResultHost = new StackPanel();
        calcStack.Children.Add(_usageCalcResultHost);
        UpdateCalcResultHost();

        UsageRoot.Children.Add(DshWidgets.Card(calcStack, new Thickness(0, 0, 8, 8)));
    }

    private void UpdateCalcResultHost()
    {
        if (_usageCalcResultHost == null) return;
        _usageCalcResultHost.Children.Clear();

        static long ParseTok(string s) => long.TryParse((s ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? Math.Max(0, v) : 0;
        double? multOverride = double.TryParse((_usageCalcMult ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double mv) && mv >= 0 ? mv : null;

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var calc = DshUsagePricing.Calculate(
            new DshUsagePricing.CostInput(
                _usageCalcProvider,
                _usageCalcModel,
                ParseTok(_usageCalcIn),
                ParseTok(_usageCalcOut),
                ParseTok(_usageCalcCr),
                ParseTok(_usageCalcCw),
                nowMs,
                _usageCalcPeakMode,
                multOverride),
            _usagePricing);

        var outStack = new StackPanel();
        var head = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var sumTb = DshWidgets.Text(
            string.Create(CultureInfo.InvariantCulture, $"USD ${calc.CostUsd:0.0000}   /   CNY ¥{calc.CostCny:0.0000}"),
            13.5, DshWidgets.TextPrimary, FontWeights.Bold);
        Grid.SetColumn(sumTb, 0);
        head.Children.Add(sumTb);

        var tierBadge = DshWidgets.Badge(
            string.Create(CultureInfo.InvariantCulture, $"{calc.TierLabel} · ×{calc.Multiplier:0.##}"),
            DshWidgets.Accent);
        Grid.SetColumn(tierBadge, 1);
        head.Children.Add(tierBadge);
        outStack.Children.Add(head);

        outStack.Children.Add(DshWidgets.Text(
            string.Create(CultureInfo.InvariantCulture,
                $"分项({calc.CurrencySymbol}): 输入 {calc.CurrencySymbol}{calc.InputCost:0.00000} + 输出 {calc.CurrencySymbol}{calc.OutputCost:0.00000} + 缓存命中 {calc.CurrencySymbol}{calc.CacheReadCost:0.00000} · 缓存省下 {calc.CurrencySymbol}{calc.CacheSavedDisplay:0.0000}"),
            10.5, DshWidgets.TextSecondary, wrap: true));

        var panel = DshWidgets.Panel(outStack, new Thickness(0, 2, 0, 0));
        panel.Padding = new Thickness(10, 8, 10, 8);
        _usageCalcResultHost.Children.Add(panel);
    }
}
