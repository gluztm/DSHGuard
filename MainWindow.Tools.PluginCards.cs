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
    /// <summary>
    /// 先按当前主题为一批新控件着色，再挂到面板上。
    /// 卡片与列表行按深色主题配色创建，而 ApplyThemeSoon 要等下一帧 Dispatcher 才执行，
    /// 直接上屏会在日间模式下先按深色显示一帧再变亮，快照页则会出现白字配白底的中间态。
    /// </summary>
    private static void SwapThemed(Panel host, IEnumerable<UIElement> items)
    {
        var staged = new List<UIElement>();
        foreach (var it in items)
        {
            if (it is DependencyObject d)
            {
                ThemeManager.Apply(d, ThemeManager.IsDark);
                ButtonFx.Wire(d);       // 动态内容在这里统一挂动效（快照/插件/市场都走这条路）
            }
            staged.Add(it);
        }
        host.Children.Clear();
        foreach (var it in staged) host.Children.Add(it);
    }

    private void RenderPlugins()
    {
        if (PluginsPanel == null) return;
        // N-2 埋点：整页重建（筛选 + 排序 + 逐张建卡 + 汇总行）全在 UI 线程上，是卡顿的头号嫌疑。
        // 埋点放在null判断之后、整个方法体之前，所以空表那条 return 也算在内；出口统一走 finally。见 UiTrace。
        UiTrace.Entry renderTrace = UiTrace.Enter("渲染插件页");
        try
        {
            string filter = (PluginSearchBox?.Text ?? "").Trim();

            var list = _plugins.Where(p =>
                    filter.Length == 0 ||
                    p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    p.Author.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // 先搜索、再排序：筛选已整体移除（它与搜索、批量勾选功能重合），这里只剩"搜索 + 排序"两件事。
            SortInstalledPlugins(list);

            if (list.Count == 0)
            {
                _installedRenderOrder = new List<string>();
                SwapThemed(PluginsPanel, new UIElement[]
                {
                    SimpleText(_plugins.Count == 0 ? "（尚未安装插件）" : "（没有匹配的插件，换个关键词或清空搜索试试）",
                        12, Color.FromRgb(0x8E, 0x8E, 0x93))
                });
                if (PluginsSummaryText != null)
                    PluginsSummaryText.Text = $"已安装 {_plugins.Count} 个插件，当前搜索下 0 个";
                return;
            }

            // 自检据此验算排序（见 InstalledRenderOrderForTest 与 InstalledSortOrderForTest）
            _installedRenderOrder = list.Select(p => p.Name).ToList();

            // 一次性替换为新卡片（先按当前主题着色，避免逐张上屏导致闪烁）
            SwapThemed(PluginsPanel, list.Select(p => (UIElement)BuildPluginCard(p)));

            int okCount = _plugins.Count(p => p.Compatibility == PluginManager.Compat.Ok);
            int partial = _plugins.Count(p => p.Compatibility == PluginManager.Compat.Partial);
            int broken = _plugins.Count(p => p.Compatibility == PluginManager.Compat.Broken);
            int unknown = _plugins.Count(p => p.Compatibility == PluginManager.Compat.Unknown);
            int dis = _plugins.Count(p => p.Disabled);
            int updatable = UpdatableCount();       // 「有新版」的唯一口径（见 UpdatableCount）

            // 查新状态里**只有**基础段没说过的那几种才追加：
            //   · 正在查新版本… / 连不上下载来源 / 没查到更新信息 —— 查新侧的新信息，基础段没有；
            //   · 全部都是最新的 —— 基础段只在"可更新 > 0"时才写一段，没写就等于"一个可更新的都没有"，
            //     这一句是**把那个沉默补成明文**，仍是新信息；
            //   · "有 N 个可以更新" —— 删掉：summaryParts 里 `{updatableNow} 个插件可更新` 已经说过这件事，
            //     同一个数字同一件事在这行末尾说第二遍，现场上屏就是
            //     「……，1 个插件可更新 · 有 1 个可以更新」。口径没变（可更新数仍由 UpdatableCount() 唯一给出，
            //     仍由基础段承载），少的只是重复。这里保持空串继续往下拼（不把 updNote 拆掉：
            //     它仍是这一行末尾唯一的状态出口，上面的"正在查新…"就靠它上屏）。
            string updNote;
            if (_updatesChecking) updNote = " · 正在查新版本…";
            else if (_pluginUpdates.Count == 0) updNote = _updatesError.Length > 0 ? $" · {_updatesError}" : "";
            else updNote = updatable > 0 ? "" : " · 全部都是最新的";

            // 底部统计按"人话、有才写"来：
            //   已安装 N 个插件，已启用 x 个插件，已禁用 x 个插件，x 个插件可更新
            // 后三项为 0 时不显示（不输出"已启用 0 个"这类无信息量的内容）。
            int enabledNow = _plugins.Count(p => !p.Disabled);
            // 底部统计与「一键更新 N 个」按钮、事件栏同一个来源：
            // 原先这里数的是 _pluginUpdates.Values（合并表本身），表里有、插件表里没有的条目会把它顶高一位
            // 因此现场表现是"底部说 5、事件说 4"。只统一口径，展示位置与文案不动。
            int updatableNow = updatable;
            var summaryParts = new List<string> { $"已安装 {_plugins.Count} 个插件" };
            if (enabledNow > 0) summaryParts.Add($"已启用 {enabledNow} 个插件");
            if (dis > 0) summaryParts.Add($"已禁用 {dis} 个插件");
            if (updatableNow > 0) summaryParts.Add($"{updatableNow} 个插件可更新");
            _pluginsSummaryBase = string.Join("，", summaryParts);
            if (!_loaderIdsLoaded) _pluginsSummaryBase += "（部分插件信息未读全，「禁用插件」暂时不能用）";
            // 查新状态（正在查 / 查到什么 / 没连上）接到这一行末尾 —— 上面那段 updNote 以前算完就没人看，
            // 于是「正在查新版本…」永远不上屏；而同页其它提示走的就是这一个控件（见 RefreshPluginsSummaryWithSelection）。
            // 排在最后：先讲"装了什么"，再讲"查新查到哪一步"。空串照样拼（不显示的空串拼上去等于没提），
            // 即检查中/查完/没连上三种状态都走同一条路，不另设显隐开关。
            _pluginsSummaryBase += updNote;
            RefreshPluginsSummaryWithSelection();   // 末尾按需带上"已选中 x 个插件"

            // 「一键更新」按钮文字：没有可更新项时按钮整颗不显示（显隐规则见 ApplyBatchToolbarVisibility）
            if (UpdateAllText != null && UpdateAllText.Parent is Border host)
            {
                host.Opacity = 1.0;
                UpdateAllText.Text = $"一键更新 {updatable} 个";
            }
            ApplyThemeSoon();   // 新卡片要补刷主题

            ApplyBatchToolbarVisibility();   // 顶部这一行谁显谁隐：唯一一份规则
            UpdateBatchBar();   // 刷新勾选计数与显隐（末尾同样会同步一次外层显隐）
        }
        catch (Exception ex) { Logger.LogError("RenderPlugins", ex); }
        finally { UiTrace.Exit(renderTrace); }
    }

    /// <summary>
    /// 插件页顶部那一行（<c>PluginToolbar</c> 的 <c>Grid.Column=2</c>）谁显谁隐全是这一份规则：
    ///
    ///   · 批量功能框（<c>BatchBarHost</c>）—— 有选中就出现，没选中就收起；
    ///   · 「一键更新」（<c>UpdateAllBtn</c>）—— 有可更新项 且没有选中 才出现（选中时让位给功能框）；
    ///   · 引擎切到「桌面版」时两颗**一律收起**（见下）。
    ///
    /// 以前这段规则在 RenderPlugins / RenderVersionView 里各写了一份（还有一份老写法会把
    /// 「一键更新」硬拉回 Visible），谁后跑谁说了算 —— 现场表现就是「选了卡片，一键更新在、
    /// 功能框不在」。现在收敛到这里；更关键的是 <c>UpdateBatchBar()</c> 末尾也会调它，
    /// 所以点卡片 / 全选 / 反选 / 清空 / 动作收尾都能立刻同步外层显隐（点卡片不再重建列表，
    /// 原来没人更新外层，即外层永远 Collapsed，即功能框永远不出现，这是本 bug 的根治点）。
    ///
    /// 只碰这两个元素的 Visibility，别的一律不动；每次都重算，重复调用无副作用。
    /// </summary>
    internal void ApplyBatchToolbarVisibility()
    {
        try
        {
            bool choosing = _batchSelected.Count > 0;

            // ★ 双轨化深化：桌面版与 Web 引擎都有完整写能力，批量工具栏不按目标收起。
            //
            // 1.5 那版这里曾是"桌面版一律收起这两颗"：当时桌面版只读，而它们跑的写命令
            //   全都硬写 `--profile web`，点了会去改另一个 profile（数字说桌面版、动作改 web 版）。
            // 现在桌面版也有完整写能力了（经 pnpm + 直接改 package.json，见 RunPnpmIn），
            //   因此不再按目标收起 —— 但**写命令必须按目标选链路**，绝不能沿用那五个 web 构造器。
            //   这个约束由各动作处理器内的 `_ctx` 分发保证（见 DisablePlugin_Click 等）。
            //
            // 注意这里只碰 Visibility，不碰 _batchSelected / 不重建内容：本方法是"每次都重算"的
            // 纯显隐规则，重复调用无副作用。

            // 批量功能框：先备好内容（紧凑下拉 + 弹层菜单，只有没有内容时才构建一次）
            if (BatchBarHost != null)
            {
                if (BatchBarHost.Content == null)
                {
                    BatchBarHost.Content = BuildBatchBar();

                    // 功能框的落脚处是个 ContentControl（Control 默认 可聚焦）：
                    // 一旦它拿到焦点，WPF 会沿外框补一圈点状焦点虚线 —— 现场看到的
                    // "批量框有的边是虚线" 就是它画的（Border / StackPanel / TextBlock
                    // 本身都不可聚焦，这颗框的可聚焦元素只有这个落脚处）。
                    // 这里连落脚处一起关掉焦点视觉：只影响这一格，别处一律不碰。
                    BatchBarHost.Focusable = false;          // 不能聚焦，即任何主题下都不会画焦点框
                    BatchBarHost.FocusVisualStyle = null;    // 双保险：显式置空焦点视觉样式

                    ApplyThemeSoon();
                }
                BatchBarHost.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
            }

            // 「一键更新」：与统计口径用同一个表达式（UpdatableCount），避免两边不一致
            if (UpdateAllBtn != null)
            {
                bool hasUpdates = UpdatableCount() > 0;
                UpdateAllBtn.Visibility = (!choosing && hasUpdates) ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        catch (Exception ex) { Logger.LogError("ApplyBatchToolbarVisibility", ex); }
    }

    /// <summary>底部统计的"基底"（不含选中数）；选中变化时只需在它后面追一句。</summary>
    private string _pluginsSummaryBase = "";

    /// <summary>
    /// 刷新底部统计：基底 + （有选中时）「已选中 x 个插件」。
    /// 选中数是实时的——点一下卡片就会变，所以批量条每次刷新都会调它。
    /// </summary>
    internal void RefreshPluginsSummaryWithSelection()
    {
        try
        {
            if (PluginsSummaryText == null) return;
            string extra = _batchSelected.Count > 0 ? $"，已选中 {_batchSelected.Count} 个插件" : "";
            PluginsSummaryText.Text = _pluginsSummaryBase + extra;
        }
        catch (Exception ex) { Logger.LogError("RefreshPluginsSummaryWithSelection", ex); }
    }
    /// <summary>兼容性四色：绿 = 完全兼容 / 橙 = 可用但非作者优先版本 / 灰 = 未声明 / 红 = 不兼容。</summary>
    private static Color CompatColor(PluginManager.Compat c) => c switch
    {
        PluginManager.Compat.Ok => Color.FromRgb(0x34, 0xC7, 0x59),
        PluginManager.Compat.Partial => Color.FromRgb(0xFF, 0x9F, 0x0A),
        PluginManager.Compat.Broken => Color.FromRgb(0xFF, 0x3B, 0x30),
        _ => Color.FromRgb(0x8E, 0x8E, 0x93)
    };

    // ══════════════ 版本号的显示口径（卡片右侧那个「v0.1.0」） ══════════════
    /// <summary>
    /// 版本查不到时数据层写的占位文本：<c>PluginManager.Scan</c> 在插件目录下找不到
    /// <c>package.json</c> 时，把 <c>Version</c> 直接写成这个字面量
    /// （PluginManager.cs 第 227 行：<c>else p.Version = "(未安装)";</c>，半角括号）。
    ///
    /// 它不是一个版本号，因此显示时不得再添加「v」前缀（否则将产生「v(未安装)」这类无意义文本）。
    /// 这里只拿它做显示层判断，不参与任何业务判定。
    /// </summary>
    private const string VersionPlaceholder = "(未安装)";

    /// <summary>占位文本在界面上的写法：去掉括号，看着像一句说明，而不是一个"版本值"。</summary>
    private const string VersionMissingLabel = "未安装";

    /// <summary>
    /// 这个版本值是不是「装过但没装成功」的占位文本。
    ///   · 判定与数据层同一个字面量（全角 / 半角括号都认，将来改了括号写法也不会漏判）；
    ///   · 空字符串也算 —— 那同样是"拿不到版本"，显示成光秃秃一个「v」没有意义；
    ///   · 「?」（package.json 在、只是未填写 version 字段，即 <c>Plugin.Version</c> 的默认值）
    ///     不算占位：插件确实装着，只是版本未知，照旧显示「v?」，不改原口径。
    /// </summary>
    private static bool IsVersionPlaceholder(string? version)
    {
        string v = (version ?? "").Trim();
        if (v.Length == 0) return true;
        return v.Replace('（', '(').Replace('）', ')') == VersionPlaceholder;
    }

    private Border BuildPluginCard(PluginManager.Plugin p)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8)
        };
        DSHGuard.Unified.DshWidgets.BindToken(card, Border.BackgroundProperty, "Brush.Surface.Card", DSHGuard.Unified.DshWidgets.CardBg);
        DSHGuard.Unified.DshWidgets.BindToken(card, Border.BorderBrushProperty, "Brush.Border.Default", DSHGuard.Unified.DshWidgets.Border);
        var sp = new StackPanel();
        card.Child = sp;
        // 卡片悬停提示：内部标识（loader id）不算用户需要的信息，留在界面会被当成插件名，
        // 故这条刻意不显示（内容仍可从日志与插件页的详情里查到）。
        card.ToolTip = null;

        // 名称单独占一行并省略超长内容，避免挤压右侧的版本号与状态；版本与状态靠右
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 标题可点性有两种来源，二者互斥、判据分明：
        //   · 有网址（仓库 / 主页 / npm 包页），即点开网页，箭头 ↗，提示"打开主页"；
        //   · 本地链接插件（link: / file: / 相对路径）本就没有网址（LinkUrl 如实给空串），
        //     但它有本地目录可打开，即同样给手型与 ↗，点击改为在文件管理器中打开它的目录。
        //     现场 dsh-imagegen 的"无法识别，不能进入超链接"就是这一档：不是识别不到包，
        //     是旧实现只认网址，即没网址就"不可点"，也没告诉用户为什么没有网址。
        string link = p.LinkUrl;
        string localDir = link.Length > 0 ? "" : p.LocalDir;
        string localTip = localDir.Length > 0 ? p.LocalSourceTip : "";
        bool clickable = link.Length > 0 || localDir.Length > 0;
        var nameText = new TextBlock
        {
            // 名称按「Name - Scope」格式显示（@scope/name 显示为 Name - Scope）；原始名放在 ToolTip
            Text = PluginMarket.MarketPlugin.FormatDisplayName(p.Name) + (clickable ? " ↗" : ""),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(clickable
                ? Color.FromRgb(0x5A, 0xC8, 0xFA) : Colors.White),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            // 命中区域只给文字本身：这一列是按星号宽度压缩的星号列，TextBlock 默认水平对齐是 Stretch
            //   因此命中框撑满整列，"名字右边的空白处"也会吃 MouseLeftButtonDown、点空白就跳链接
            //   （现场反馈的就是这个）。改成 Left 后命中框收缩到文字实际宽度；名字过长时仍被这一列
            //   夹住、照旧按 CharacterEllipsis 截断。排版 / 字号 / 颜色 / 悬停效果一律不变，只改命中区域。
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 8, 0)
        };
        // 创建时间不再占用卡片版面，改放进插件名的悬停提示：卡片本身只留作者、版本与兼容性。
        // 取不到创建时间（老报告没有这一项）时整段不出现，不写"未知"。
        string createdDate = PluginTimes.FormatCnDate(UpdateOf(p)?.Created);
        string createdTip = createdDate.Length > 0 ? "创建：" + createdDate : "";

        if (clickable)
        {
            string prefix = PluginMarket.MarketPlugin.FormatDisplayName(p.Name) == p.Name ? "" : $"原始名：{p.Name}\n";
            nameText.Cursor = Cursors.Hand;
            // 两种来源的提示不共用措辞：本地插件必须把"为什么没有网址"说出来（"本地插件：来自 …"），
            // 不能复用"打开主页：<空>"或只写"作者未声明"。
            string sourceTip = prefix + (link.Length > 0 ? "打开主页：" + link : localTip);
            nameText.ToolTip = createdTip.Length > 0 ? sourceTip + "\n" + createdTip : sourceTip;
            // Tag 沿用同一根通道（字符串），由 PluginName_Click 按"是不是本地目录"分流动作；
            // 这里再多带一个标记位，免得把外部字符串的形态当成动作判据（本地目录完全可能是 http 形状的怪名字）。
            nameText.Tag = new PluginCardTarget(link, localDir);
            nameText.MouseLeftButtonDown += PluginName_Click;
            AddLinkHover(nameText);
        }
        else if (createdTip.Length > 0)
        {
            // 不可点的卡片没有可跳转地址，拼不出"打开主页"那类提示，只给创建时间即可。
            nameText.ToolTip = createdTip;
        }
        Grid.SetColumn(nameText, 0);
        head.Children.Add(nameText);

        var rightInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        // 版本号：正常版本照旧写「v0.1.0」（风格不变）；数据层拿不到版本时给的是占位文本
        // 「(未安装)」，这种情况不加 v 前缀，直接显示「未安装」——
        // 否则卡片上会出现「v(未安装)」这类无意义文本（现场反馈）。
        bool versionMissing = IsVersionPlaceholder(p.Version);

        // git 源的版本位：只放已装版本号或短提交号（PluginManager.GitVersionLabel），
        //   绝不把「仓库最新」这种显示标签摆在版本位上 —— 那个位置是"版本"，摆标签既误导用户，
        //   又会被后来当成版本号拼进命令（现场：dsh-codearts-auth@仓库最新 被 pnpm 拒掉）。
        //   短提交号加一个「@」前缀表明它是提交而不是版本号。
        string gitSpec = PluginManager.DepSpec(p.Name, p.ProfileDir);
        bool isGitSource = PluginSource.Classify(gitSpec) is PluginSource.Kind.GitCommit
                                                           or PluginSource.Kind.GitRef
                                                           or PluginSource.Kind.GitBare;
        string versionLabel;
        string versionTip;
        if (versionMissing)
        {
            // 三态判定（半截安装修复）：目录在、package.json 缺，即是「安装损坏」而非「未安装」——
            // 旧口径把这种残留态也显示成"未安装"，用户再点安装又被 pnpm 的「目录已存在」拒绝，即死循环。
            bool broken = PluginManager.EvaluateInstallState(p.Name, p.ProfileDir) == PluginManager.InstallStateKind.Broken;
            versionLabel = broken ? "安装损坏" : VersionMissingLabel;
            versionTip = broken
                ? "目录残留，需重装修复：上次安装中断留下的残目录挡住了重装（重装时会自动清理）"
                : "清单中已登记，但本机未安装";
        }
        else if (isGitSource && !PluginManager.IsVersionComparable(p.Version))
        {
            // 版本字段为空 / 为 "?"：回退为短提交号（无法读取时如实显示「版本未知」）
            string commit = PluginManager.ReadInstalledCommit(p.Name, p.ProfileDir);
            string lbl = PluginManager.GitVersionLabel("", commit);
            versionLabel = lbl == "版本未知" ? lbl : "@" + lbl;
            versionTip = lbl == "版本未知"
                ? "git 源插件：无法读取已安装版本，也无法读取提交号"
                : $"git 源插件，当前装的是提交 {lbl}（没有可比较的版本号）";
        }
        else
        {
            versionLabel = "v" + p.Version;
            versionTip = isGitSource
                ? $"git 源插件，当前装的版本是 {p.Version}"
                : "当前安装的版本";
        }

        rightInfo.Children.Add(new TextBlock
        {
            Text = versionLabel,
            FontSize = 12,
            // 悬停提示：查不到版本时把"这是什么状态"说清楚（损坏 = 目录残留；未安装 = 清单里有、机器上没有）；
            // git 源则说明"这是提交号 / 这是版本号"，不让用户把它当成版本号看
            ToolTip = versionMissing
                ? (versionLabel == "安装损坏"
                    ? "上次安装中断留下了残目录 —— 属于「安装损坏」，需重装修复。重新安装时会自动清理残留。"
                    : "该插件已在插件清单中登记，但本机未安装 —— 属于「安装未成功」的状态。")
                : versionTip,
            Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0xC8, 0xFA)),
            VerticalAlignment = VerticalAlignment.Center
        });
        rightInfo.Children.Add(new TextBlock
        {
            Text = "   " + p.StatusText,
            FontSize = 11,
            ToolTip = p.Disabled ? "这个插件已经关掉了" : "这个插件正在使用",
            Foreground = new SolidColorBrush(p.Disabled
                ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Color.FromRgb(0x34, 0xC7, 0x59)),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(rightInfo, 1);
        head.Children.Add(rightInfo);

        // 版本选择器（2.1.0 修）：**每个插件都给**，不再只认 GitHub 的 git 源。
        //   现场问题：本机 16 个插件里 15 个是 npm 源、唯一的 git 源还在 gitee ⇒ 原判据下一个下拉都看不到。
        //   现在按来源自动分流（见 PluginManager.FetchInstallableVersionsAsync）：
        //   npm 源取 registry 的版本列表，GitHub git 源取 releases tag，gitee 等非 GitHub git 源没有
        //   公开列表接口 ⇒ 加载完如实写"该来源查不到版本列表"，而不是留一个永远转圈的空框。
        {
            var versionCombo = new ComboBox
            {
                Width = 132,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                // 2.1.0 修：**必须套 SlimCombo**。裸 ComboBox 走 WPF 系统模板 ⇒ 夜里是一块浅色底、
                //   与深色卡片格格不入（现场截图就是这么露出来的）。SlimCombo 是自绘深色模板
                //   （#1C2029 底、#30FFFFFF 边、悬停 #252B36、弹出层也是深色），ThemeManager 会把它
                //   一并纳入换色，日夜两套都正确。这里不再自己写 Background/Foreground。
                Style = (Style)FindResource("SlimCombo"),
                Tag = new VersionComboState(p),
                ToolTip = "选一个版本重新安装它（含旧版本，用于回退）"
            };
            versionCombo.Items.Add(new ComboBoxItem
            {
                Content = "选择版本…",
                IsEnabled = false,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93))
            });
            versionCombo.SelectedIndex = 0;
            // 懒加载：**展开下拉时才去查**，不作数于"每次渲染插件页都发一轮请求"。
            //   插件页一屏十几个卡片，若在构造时就把版本查出来，等于每次刷新都打十几条网络请求
            //   （npm 的版本文档还不小）—— 那会把插件页拖慢，且多数卡片用户根本不会去动。
            versionCombo.DropDownOpened += VersionCombo_DropDownOpened;
            Grid.SetColumn(versionCombo, 2);
            head.Children.Add(versionCombo);
        }
        
        sp.Children.Add(head);

        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        // 作者区：头像 + 名字是一个整体的超链接，点头像或点名字都跳作者主页。
        // 名字若是仓库归属兜底来的（包内没写 author，只有仓库地址可推），必须标明这一点。
        // 头像分两种情形，判据是"这个名字的出处站点"：
        //   · 出处是 github.com，即照旧用 https://github.com/<owner>.png。那正是该仓库归属的
        //     真实头像，不是伪造，npm 包与 GitHub 上的 git 源包都走这条（不得倒退成占位）；
        //   · 出处是 gitee / gitlab / bitbucket 等非 GitHub 站点、或仓库根本认不出来，即用本地占位。
        //     拿 gitee 的 owner 去 GitHub 取同名头像，取到的很可能是另一个人的脸 —— 那才是伪造。
        string authorUrl = AuthorProfileUrl(p);
        bool fromGithub = authorUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase);
        bool placeholderAvatar = p.AuthorFromRepo && !fromGithub;
        if (p.Author.Length > 0)
            meta.Children.Add(BuildAuthorLink(p.Author, authorUrl, 18, 11,
                p.AuthorFromRepo ? p.AuthorTip : null, placeholderAvatar));

        // 兼容标识只写版本号（绿 = 当前版本 / 橙 = 作者面向版本 / 红 = 需要的版本 / 灰 = 未声明），说明见悬停提示
        meta.Children.Add(new TextBlock
        {
            Text = "    " + p.CompatText,
            FontSize = 11,
            ToolTip = p.CompatDetail,
            Foreground = new SolidColorBrush(CompatColor(p.Compatibility))
        });

                var upd = UpdateOf(p);
        if (upd != null)
        {
            if (upd.HasUpdate)
            {
                // 卡片行：默认分支 / 旧口径，即「↑ 有新版 最新提交（日期）」；
                // 「可选升级」（具名分支 / 标签被移动），即「↑ 可选升级：…」——含「可选」二字是用户的硬要求。
                // 括注优先用「短号 · 日期 · 作者」（CommitNote，作者证明读的是参与者们的提交、不按作者过滤），
                // 没有就退回日期。
                string note = upd.CommitNote.Length > 0
                    ? upd.CommitNote
                    : (upd.Published.Length > 0 ? upd.Published : "");
                // 悬停优先讲"比的是谁、与发行版不同"（CompareNote，用户：「应该写明白」）；
                // 其次才是 dsh 版本要求那套（那是 npm 源的关注点）。
                // 2026-09-19 文案标准化：与 UpdateStatusHover 同一口径，这一项也带上字段名
                //   「比对基准：」（本处只补字段名，措辞仍只有 PluginSource.CompareBasisNote 一处实现）。
                string hover = upd.CompareNote.Length > 0
                    ? "比对基准：" + upd.CompareNote
                      // CommitNote 本身已经以「提交 xxx · 日期 · 作者 yyy」开头，故这里不再重复「提交」二字
                      + (upd.CommitNote.Length > 0 ? "\n远端最新：" + upd.CommitNote : "")
                      // 2026-09-19 文案标准化：指引句改正式表述（原「点插件名可打开仓库主页」的口语
                      //   「点」→「选中」）；指引本身不许丢 —— 用户要知道插件名能打开仓库主页。
                      + (upd.CommitUrl.Length > 0 ? "\n选中插件名可打开仓库主页" : "")
                      + (string.IsNullOrEmpty(upd.NewRequirement) ? "" : $"\n新版本要求 {upd.NewRequirement}（{upd.NewRequirementSource}）")
                    : (string.IsNullOrEmpty(upd.NewRequirement)
                        ? "新版本未声明 dsh 版本要求"
                        : $"新版本要求 {upd.NewRequirement}（{upd.NewRequirementSource}）");
                meta.Children.Add(new TextBlock
                {
                    // 可选升级：整句话已经带了 ref 名与短号（AdvisoryNote），不再重复括注（否则短号出现两次）；
                    // 默认分支 / 旧口径：照旧「↑ 有新版 最新提交（提交 9669ee4 · 2026-09-18 · 作者 Jet）」。
                    Text = "    ↑ " + (upd.AdvisoryNote.Length > 0
                        ? upd.AdvisoryNote
                        : "有新版 " + upd.TargetText + (note.Length > 0 ? $"（{note}）" : "")),
                    FontSize = 11,
                    ToolTip = hover,
                    Foreground = new SolidColorBrush(upd.Advisory
                        ? Color.FromRgb(0xFF, 0x9F, 0x0A)      // 可选升级：橙色，与"有新版"的蓝色一眼可分
                        : Color.FromRgb(0x5A, 0xC8, 0xFA))
                });
            }
            else if (upd.ErrorText.Length > 0)
            {
                meta.Children.Add(new TextBlock
                {
                    Text = "    " + upd.ErrorText,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93))
                });
            }
            else if (upd.StatusNote.Length > 0)
            {
                // "远端查不到 / 远端已无该 ref / 无法确认是分支还是标签"的如实呈现
                //   （现场：永远提示更新的就是"查不到"被说成了"有新版"）。
                //   这里既不写"有新版"（证明不了），也不写"已是最新"（同样证明不了）。
                meta.Children.Add(new TextBlock
                {
                    Text = "    " + upd.StatusNote,
                    FontSize = 11,
                    // 悬停的"为什么"只能取 StatusNote 里那句真原因（卡片正文同一句）：
                    //   以前在这里硬编码「网络不通 / 站点不支持 / 仓库不可访问」，而 StatusNote 现在有
                    //   三种来源（远端已无该 ref / 来源形态不支持安装与更新 / 未取到仓库最新提交）
                    //   因此出现正文写"来源地址的写法不支持"、悬停却说"网络不通"的自相矛盾（现场缺陷）。
                    ToolTip = UpdateStatusHover(upd),
                    Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93))
                });
            }
            else
            {
                // 没有新版时显示作者最近一次发版的时间（upd.Published），绿色表示"已是最新"。
                // 取不到该时间（老报告没有这一项）时只写「已是最新」，不留空括号、也不编日期。
                string publishedDate = PluginTimes.FormatCnDate(upd.Published);
                meta.Children.Add(new TextBlock
                {
                    Text = "    已是最新" + (publishedDate.Length > 0 ? "（" + publishedDate + "）" : ""),
                    FontSize = 11,
                    ToolTip = upd.CompareNote.Length > 0
                        ? "比对基准：" + upd.CompareNote
                        : (isGitSource ? "已跟到仓库最新提交（git 源按提交比对，不按版本号）" : null),
                    Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59))
                });
            }
        }
        sp.Children.Add(meta);

        if (!string.IsNullOrWhiteSpace(p.Description))
        {
            sp.Children.Add(new TextBlock
            {
                Text = PlainDesc(p.Description),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                ToolTip = p.Description,          // 全文（含技术细节）放悬停里
                Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xB0)),
                Margin = new Thickness(0, 6, 0, 0)
            });
        }

        // ★ 双轨化深化：桌面版插件卡片也给完整按钮组（启用/禁用/更新/卸载/重装），
        //   与 Web 端同形。差别只在动作落到哪个 profile：桌面版经 pnpm + 直接改 package.json
        //   （见 RunPnpmIn），绝不再走那五个硬写 `plugin --profile web` 的 dsh 构造器。
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };

        // 按钮统一为「绿 / 橙 / 红 + 白字」三种：
        //   绿 = 启用、安装、启动引擎
        //   橙 = 需要留意（关闭、更新、回退、查看仓库）
        //   红 = 破坏性操作（卸载、终止引擎）
        if (p.Disabled)
        {
            var enableBtn = MiniButton("启用插件", "#34C759");
            enableBtn.Tag = p;
            enableBtn.Click += EnablePlugin_Click;
            actions.Children.Add(enableBtn);
        }
        else
        {
            var disableBtn = MiniButton("禁用插件", "#FF9F0A");
            disableBtn.Tag = p;
            disableBtn.Click += DisablePlugin_Click;
            actions.Children.Add(disableBtn);
        }

        var updBtn = UpdateOf(p);
        // 入口必须在：「可选升级」（具名分支 / 标签被移动）照样给按钮 —— 它只是不进「一键更新 N 个」，
        //   并非不给升。用户原话：「提示出来，由用户决定」，即决定权在用户，入口在卡片上。
        if (updBtn != null && updBtn.HasUpdate)
        {
            var updateBtn = MiniButton(PluginManager.UpdateButtonText(gitSpec, updBtn.TargetText, updBtn.Advisory), "#4A9EFF");
            updateBtn.Margin = new Thickness(8, 0, 0, 0);
            updateBtn.Tag = p;
            updateBtn.Click += UpdatePlugin_Click;
            // 2026-09-19 文案标准化：与 UpdateStatusHover 同一口径，带上字段名「比对基准：」。
            if (updBtn.CompareNote.Length > 0) updateBtn.ToolTip = "比对基准：" + updBtn.CompareNote;
            if (IsUpdatingThis(p)) AdoptUpdateButton(updateBtn, p);
            actions.Children.Add(updateBtn);
        }

        var uninstallBtn = MiniButton("卸载", "#FF3B30");
        uninstallBtn.Margin = new Thickness(8, 0, 0, 0);
        uninstallBtn.Tag = p;
        uninstallBtn.Click += UninstallPlugin_Click;
        // 正在卸载的那一条，重建后也要保持「停止卸载」形态（对抗性复查【中 2】）：
        //   刷新/重绘会把卡片换成一颗全新的「卸载」按钮，若不在这里认出来，停止入口就又没了
        //   —— 那正是复查指出的现场（"卸载期间根本没有可用的停止入口"，与安装侧第 49 条同一类缺陷）。
        //   只改这一条的文案与提示，配色一律不动。
        if (_uninstalling && IsUninstallingThis(p)) AdoptUninstallButton(uninstallBtn, p.Name);
        AddPluginCheckbox(card, p);      // 卡片右上角勾选框（批量操作入口）
        actions.Children.Add(uninstallBtn);

        // 三态里的「损坏」态：给一颗「重新安装」按钮（先清残留目录、再按清单声明重装）——
        // 旧口径下这种残留态显示"未安装"却没有可点的修复入口，用户只能反复点更新/卸载碰运气。
        if (versionMissing && versionLabel == "安装损坏")
        {
            var reinstallBtn = MiniButton("重新安装", "#34C759");
            reinstallBtn.Margin = new Thickness(8, 0, 0, 0);
            reinstallBtn.Tag = p;
            reinstallBtn.Click += ReinstallPlugin_Click;
            actions.Children.Add(reinstallBtn);
        }

        sp.Children.Add(actions);

        return card;
    }

    /// <summary>
    /// 异步加载GitHub releases并填充到ComboBox中
    /// </summary>
    /// <summary>下拉的加载状态：一个卡片一个，避免重复查询（进程内缓存见 <see cref="VersionListCache"/>）。</summary>
    internal sealed record VersionComboState(PluginManager.Plugin Plugin)
    {
        public bool Loaded { get; set; }
    }

    /// <summary>
    /// 版本列表的进程内缓存：键 = 目标 + 包名 + 当前清单声明。
    /// 为什么要缓存：同一插件在多次刷新/切页之间会重复构建卡片；版本列表在一次会话里几乎不变，
    /// 重复联网既慢又浪费配额。清单声明进键是为了"用户手改过来源后能拿到新结果"。
    /// </summary>
    private static readonly Dictionary<string, List<(string Label, string Ref, bool Prerelease)>> VersionListCache = new();
    private static readonly object VersionListCacheGate = new();

    private static string VersionCacheKey(PluginManager.Plugin p, GuardTarget target)
        => target + "|" + p.Name + "|" + PluginManager.DepSpec(p.Name, p.ProfileDir);

    /// <summary>自检用：清掉版本列表缓存，保证用例之间不串。</summary>
    internal static void ClearVersionListCacheForTest()
    {
        lock (VersionListCacheGate) VersionListCache.Clear();
    }

    /// <summary>第一次展开下拉时才去取版本列表（取完缓存起来，再次展开直接用）。</summary>
    private void VersionCombo_DropDownOpened(object? sender, EventArgs e)
    {
        if (sender is not ComboBox combo) return;
        if (combo.Tag is not VersionComboState state || state.Loaded) return;
        state.Loaded = true;   // 先立旗：展开瞬间可能连发两次事件
        _ = LoadVersionsForComboAsync(combo, state.Plugin);
    }

    /// <summary>
    /// 填充卡片上的"版本"下拉。来源由 <see cref="PluginManager.FetchInstallableVersionsAsync"/> 统一决定
    /// （npm 源 ⇒ registry 版本列表；GitHub git 源 ⇒ releases tag）。
    /// 条目上的"(当前)/(最新)/[预发布]"是给人看的标记，真正用于安装的是 Tag 里的 Ref。
    /// </summary>
    private async Task LoadVersionsForComboAsync(ComboBox combo, PluginManager.Plugin plugin)
    {
        try
        {
            string key = VersionCacheKey(plugin, _ctx.Target);
            List<(string Label, string Ref, bool Prerelease)>? versions;
            lock (VersionListCacheGate) VersionListCache.TryGetValue(key, out versions);
            if (versions == null)
            {
                versions = await PluginManager.FetchInstallableVersionsAsync(plugin, _ctx.Target, 15);
                lock (VersionListCacheGate) VersionListCache[key] = versions;
            }

            await Dispatcher.InvokeAsync(() =>
            {
                combo.Items.Clear();

                if (versions.Count == 0)
                {
                    combo.Items.Add(new ComboBoxItem
                    {
                        Content = "该来源查不到版本",
                        IsEnabled = false,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93))
                    });
                    combo.SelectedIndex = 0;
                    combo.ToolTip = "取不到这个插件的版本列表："
                                  + "· 来源是 gitee 等非 GitHub 的 git 仓库（没有公开版本列表接口），或\n"
                                  + "· 网络/下载源不可用。\n"
                                  + "仍可用「重新安装」按清单声明装回当前版本。";
                    return;
                }

                string currentVersion = (plugin.Version ?? "").Trim();
                int selectedIndex = -1;

                for (int i = 0; i < versions.Count; i++)
                {
                    var (label, refName, prerelease) = versions[i];
                    string displayText = label;

                    bool isCurrent = currentVersion.Length > 0
                                     && (label == currentVersion
                                         || label.TrimStart('v') == currentVersion.TrimStart('v'));

                    // "最新"只标一个：列表里第一个非预发布的那条
                    bool isLatest = !prerelease && i == versions.FindIndex(v => !v.Prerelease);

                    if (isCurrent) { displayText += " (当前)"; selectedIndex = i; }
                    else if (isLatest) displayText += " (最新)";
                    if (prerelease) displayText += " [预发布]";

                    combo.Items.Add(new ComboBoxItem
                    {
                        Content = displayText,
                        Tag = new VersionChoice(plugin, refName, label),
                        Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF7)),
                        ToolTip = isCurrent
                            ? $"当前安装的就是 {label}"
                            : $"点它把 {plugin.Name} 重新安装为 {label}"
                    });
                }

                combo.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
                // 事件在填充完之后再挂：否则上面那次 SelectedIndex 赋值会立刻触发一次"切换"确认框
                combo.SelectionChanged += VersionCombo_SelectionChanged;
            });
        }
        catch (Exception ex)
        {
            Logger.LogError("LoadVersionsForComboAsync", ex);
            await Dispatcher.InvokeAsync(() =>
            {
                combo.Items.Clear();
                combo.Items.Add(new ComboBoxItem
                {
                    Content = "加载失败",
                    IsEnabled = false,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30))
                });
                combo.SelectedIndex = 0;
            });
        }
    }

    /// <summary>下拉里的一条：记住是哪个插件、装哪个 ref、界面上写的哪个版本名（强类型，不再用匿名对象 + 反射）。</summary>
    internal sealed record VersionChoice(PluginManager.Plugin Plugin, string Ref, string Label);

    /// <summary>
    /// 版本ComboBox选择变更事件处理
    /// </summary>
    /// <summary>
    /// 在下拉里选了某个版本：确认后按那个版本重新安装。
    /// 取消则把选择拨回"(当前)"那一项 —— 下拉是"动作入口"，不是"状态显示"，不拨回去会让人以为已经换了版本。
    /// </summary>
    private async void VersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo) return;
        if (combo.SelectedItem is not ComboBoxItem item) return;
        if (item.Tag is not VersionChoice choice) return;

        string currentVersion = (choice.Plugin.Version ?? "").Trim();
        bool isCurrent = currentVersion.Length > 0
                         && choice.Label.TrimStart('v') == currentVersion.TrimStart('v');
        if (isCurrent) return;   // 选的就是当前版本，什么都不做

        combo.SelectionChanged -= VersionCombo_SelectionChanged;
        try
        {
            var result = GuardDialog.Show(
                $"把插件 {choice.Plugin.Name} 重新安装为 {choice.Label} 吗？\n\n" +
                (choice.Label.Contains('-') ? "注意：这是预发布版本。\n" : "") +
                "· 会按这个版本重新安装它（可用于回退到旧版本）\n" +
                "· 安装前会自动存一份快照",
                "切换插件版本", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes) await InstallSpecificVersionAsync(choice.Plugin, choice.Ref);
            else RestoreCurrentSelection(combo);
        }
        catch (Exception ex) { Logger.LogError("VersionCombo_SelectionChanged", ex); }
        finally { combo.SelectionChanged += VersionCombo_SelectionChanged; }
    }

    /// <summary>把下拉拨回标记"(当前)"的那一项（取消后恢复显示，不改变任何安装状态）。</summary>
    private static void RestoreCurrentSelection(ComboBox combo)
    {
        for (int i = 0; i < combo.Items.Count; i++)
            if (combo.Items[i] is ComboBoxItem cbi && cbi.Content is string s && s.Contains("(当前)"))
            {
                combo.SelectedIndex = i;
                return;
            }
    }

    /// <summary>
    /// 安装指定版本的插件
    /// </summary>
    private async Task InstallSpecificVersionAsync(PluginManager.Plugin plugin, string version)
    {
        try
        {
            // 切换版本同样会重写 desktop profile；先过统一运行态闸门，避免桌面版终端进程锁文件。
            if (!await WarnIfEngineBusyAsync()) return;
            SetProgress($"正在安装 {plugin.Name} 版本 {version}...");
            
            // 构建安装命令：使用包名@版本号格式
            string source = $"{plugin.Name}@{version.TrimStart('v')}";
            var cmd = InstallCmdFor(source);
            
            if (cmd.IsEmpty)
            {
                Logger.NoteDiagnosis($"无法构建安装命令：{plugin.Name}@{version}");
                SetProgress("");
                return;
            }
            
            // 执行安装命令
            var (ok, output) = await RunPluginCmdAsync(cmd, plugin.Name, cancelable: true,
                expectedVersionAfter: version.TrimStart('v'));

            string commitDetail = "";
            if (RegistryInstallNeedsCommitProof(source, plugin.Name, cmd.ProfileDir))
            {
                bool committed = PnpmRegistryInstallLooksCommitted(plugin.Name, version.TrimStart('v'),
                    cmd.ProfileDir!, out commitDetail);
                Logger.NoteDiagnosis($"切换版本 {plugin.Name}→{version}：命令={ok}、四方提交={committed}；{commitDetail}");
                ok = committed;
            }

            if (ok)
            {
                // Logger.LogError($"已安装 {plugin.Name} 版本 {version}", TargetLabel); // 版本安装通知已省略
                GuardDialog.Show($"插件 {plugin.Name} 已成功切换到版本 {version}", "安装成功", MessageBoxButton.OK, MessageBoxImage.Information);
                
                // 刷新插件列表
                await RefreshPluginsAsync(false);
            }
            else
            {
                Logger.NoteDiagnosis($"安装 {plugin.Name} 版本 {version} 失败");
                string lockHint = PluginManager.PnpmFailureHint(output);
                GuardDialog.Show($"切换插件版本失败\n\n{output}"
                    + (commitDetail.Length > 0 ? "\n\n提交核对：" + commitDetail : "")
                    + (lockHint.Length > 0 ? "\n\n" + lockHint : ""),
                    "安装失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("InstallSpecificVersionAsync", ex);
            GuardDialog.Show($"安装过程中发生错误：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetProgress("");
        }
    }

    /// <summary>
    /// 推断本地插件的作者主页：从仓库地址（清单声明 -> 包内 repository -> homepage）
    /// 解析出「托管站 + owner」并拼成该站点的用户主页（任意站点，含 gitee）。
    /// 认不出仓库时，只有拿到的确实是包内声明的真作者才回落 GitHub 同名主页；
    /// 仓库归属兜底来的名字（<see cref="PluginManager.Plugin.AuthorFromRepo"/>）不回落到 GitHub ——
    /// 那样可能跳到 GitHub 上另一个同名的人，凭空安一个作者主页。
    /// </summary>
    private static string AuthorProfileUrl(PluginManager.Plugin p)
    {
        try
        {
            foreach (string raw in new[] { PluginManager.DepSpec(p.Name, p.ProfileDir), p.RepositoryUrl, p.Homepage })
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var (host, path) = PluginManager.ParseRepoSpec(raw);
                if (host.Length == 0) continue;
                int slash = path.IndexOf('/');
                if (slash <= 0) continue;
                return $"https://{host}/{path.Substring(0, slash)}";
            }
        }
        catch { }
        return p.AuthorFromRepo || string.IsNullOrWhiteSpace(p.Author) ||
               p.Author == PluginManager.Plugin.AuthorUnknown || p.Author == "未知"
            ? ""
            : "https://github.com/" + p.Author.Trim();
    }

    /// <summary>
    /// 作者区：头像 + 名字合成一个链接，点哪个都跳作者主页；没有主页时只展示，不变手型。
    /// </summary>
    /// <param name="tip">悬停说明；为空时用“打开作者主页”。</param>
    /// <param name="placeholderAvatar">
    /// true 时用本地占位头像（首字母色块），不联网取图。用于名字只是仓库归属、并非作者本人的情形，
    /// 避免取到同名用户的头像而误导。
    /// </param>
    private FrameworkElement BuildAuthorLink(string owner, string url, double avatarSize, double fontSize,
                                             string? tip = null, bool placeholderAvatar = false)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var avatar = placeholderAvatar ? BuildAuthorPlaceholder(owner, avatarSize) : BuildAuthorAvatar(owner, avatarSize);
        // 头像的悬停提示也不能把"仓库归属"说成作者：BuildAuthorAvatar 内部写的是「作者：xx」，
        // 这里在这一种情形下把它改掉（与名字的提示一致）。
        if (placeholderAvatar) avatar.ToolTip = "仓库归属：" + owner;
        var name = new TextBlock
        {
            Text = owner,
            FontSize = fontSize,
            MaxWidth = 220,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xB0))
        };
        row.Children.Add(avatar);
        row.Children.Add(name);

        if (!string.IsNullOrEmpty(tip)) row.ToolTip = tip;

        if (url.Length > 0)
        {
            // 手型与点击落在两个可见部件上（事件冒泡到整行），整行共用同一个提示
            avatar.Cursor = Cursors.Hand;
            avatar.ToolTip = null;
            name.Cursor = Cursors.Hand;
            row.Tag = url;
            row.ToolTip = string.IsNullOrEmpty(tip) ? "打开作者主页：" + url : tip + "\n打开作者主页：" + url;
            row.MouseLeftButtonDown += AuthorName_Click;
            AddLinkHover(name, "#A8A8B0", "#F5F5F7");
        }
        return row;
    }

    /// <summary>
    /// 本地占位头像（首字母色块，圆角=半径）：不联网、不伪造真实头像。
    /// 与 <c>BuildAuthorAvatar</c> 的"取不到图时的退形态"同一套观感（同色算法、同字号比例），
    /// 区别只是它连"去取一次图"都不做。
    /// </summary>
    private static Border BuildAuthorPlaceholder(string owner, double size)
    {
        string name = (owner ?? "").Trim();
        var circle = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = new SolidColorBrush(AvatarColor(name)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        if (name.Length == 0) { circle.Visibility = Visibility.Collapsed; return circle; }
        circle.Child = new TextBlock
        {
            Text = name.Substring(0, 1).ToUpperInvariant(),
            FontSize = size * 0.58,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        return circle;
    }

    /// <summary>
    /// 统一的链接样式：不使用下划线，以颜色、手型光标和悬停提亮表示可点击。
    ///  ① 还原颜色不能使用写死的色值：日间模式下链接已由主题映射为深色，
    ///     用深色主题原值还原会导致悬停一次后颜色永久改变。
    ///  ② 悬停色须基于当前颜色计算：夜间提亮、日间压深，写死的浅色在浅色底上不可见。
    /// </summary>
    private static void AddLinkHover(TextBlock t, string? baseColor = null, string? hoverColor = null)
    {
        Color normal = (Color)ColorConverter.ConvertFromString(baseColor ?? "#5AC8FA");
        t.Foreground = new SolidColorBrush(normal);

        Brush? saved = null;
        t.MouseEnter += (_, _) =>
        {
            saved = t.Foreground;                       // 记住"此刻真实颜色"（可能是日间映射后的）
            Color now = (t.Foreground as SolidColorBrush)?.Color ?? normal;
            t.Foreground = new SolidColorBrush(Shift(now, ThemeManager.IsDark));
        };
        t.MouseLeave += (_, _) =>
        {
            if (saved != null) t.Foreground = saved;    // 原样还回去
        };
    }

    /// <summary>悬停变色算法：夜间提亮、日间压深，基于当前颜色计算而不使用写死色值。</summary>
    private static Color Shift(Color c, bool dark) => dark
        ? Color.FromRgb(
            (byte)Math.Min(255, c.R + 0x55),
            (byte)Math.Min(255, c.G + 0x55),
            (byte)Math.Min(255, c.B + 0x55))
        : Color.FromRgb(
            (byte)(c.R * 0.55),
            (byte)(c.G * 0.55),
            (byte)(c.B * 0.55));

    /// <summary>取作者区被点击时要打开的链接：事件挂在整行（头像 + 名字）上，sender 是承载 Tag 的容器，不是 TextBlock。</summary>
    internal static string AuthorClickUrl(object? sender)
        => sender is FrameworkElement { Tag: string url } ? url : "";

    /// <summary>点作者头像或名字，打开作者主页。链接可能来自插件作者自填的字段，所以统一走 <see cref="OpenExternalLink"/> 的白名单。</summary>
    private void AuthorName_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            string url = AuthorClickUrl(sender);
            if (url.Length == 0) return;
            OpenExternalLink(url, "插件卡片作者主页");
            e.Handled = true;
        }
        catch (Exception ex) { Logger.LogError("AuthorName_Click", ex); }
    }

    /// <summary>
    /// 插件标题的点击目标（<c>TextBlock.Tag</c>）。
    /// 有网址就开网页；本地链接插件没有网址、只有本地目录，就在文件管理器里打开那个目录。
    /// 动作由 <see cref="LocalDir"/> 是否非空决定 —— 不靠 URL 的字符串形态猜
    /// （本地目录名完全可以长成 http 形状，拿形态当判据迟早判错）。
    /// </summary>
    private sealed record PluginCardTarget(string Url, string LocalDir);

    /// <summary>点击插件名：有网址打开主页；本地链接插件在文件管理器中打开其本地目录（目录已在数据层校验过）。</summary>
    private void PluginName_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            string url = "", localDir = "";
            if (sender is TextBlock t)
            {
                if (t.Tag is PluginCardTarget target) (url, localDir) = (target.Url, target.LocalDir);
                else if (t.Tag is string s) url = s;   // 兼容旧的纯字符串 Tag（市场卡片等复用本处理器）
            }

            if (localDir.Length > 0)
            {
                OpenLocalFolder(localDir);
                e.Handled = true;
                return;
            }
            if (url.Length == 0) return;

            // 本地目录已在上面分流，这里只剩网页链接，与插件市场共用同一个白名单闸门。
            // 打开成功才记日志。
            if (OpenExternalLink(url, "插件卡片主页"))
                Logger.Log($"打开插件主页: {url}");
        }
        catch (Exception ex) { Logger.LogError("PluginName_Click", ex); }
    }

    /// <summary>
    /// 把外部输入的网页链接交给系统浏览器：先过 <see cref="PluginMarket.IsAllowedLinkUrl"/> 白名单（仅放行白名单 host 的 https），
    /// 不通过则提示并记诊断。UseShellExecute=true 会把非 URL 字符串（如 UNC 路径）当文件执行，所以必须先过闸门。
    /// 本地目录走 <see cref="OpenLocalFolder"/>，不经过这里。
    /// </summary>
    /// <param name="source">诊断留痕用的来源说明（哪个打开点、什么字段），便于事后倒查。</param>
    /// <returns>真正交给系统打开了才 true；被闸门拦下或启动失败均 false（调用方据此决定是否记"已打开"）。</returns>
    private static bool OpenExternalLink(string url, string source)
    {
        try
        {
            if (!PluginMarket.IsAllowedLinkUrl(url))
            {
                Logger.NoteDiagnosis($"已拒绝打开非白名单链接（来源：{source}）：{url}");
                GuardDialog.Show("该链接不在允许打开的网站范围内，未执行打开操作。", "链接已拦截",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) { Logger.LogError($"OpenExternalLink({source})", ex); return false; }
    }

    /// <summary>
    /// 在文件管理器中打开一个本地目录。
    ///
    /// 与 <c>OpenPath_Click</c> / <c>MainWindow.Console.OpenLogFolder_Click</c> 同一套写法：
    /// 固定启动 <c>explorer.exe</c>、目录当参数传，不把路径直接交给 shell
    /// （<c>UseShellExecute=true</c> 直接吃外部字符串会连带执行 .exe/.lnk/.cmd —— 目录名来自
    /// 清单与磁盘，属外部输入，不能当可执行目标）。
    /// 目录必须在点击这一刻仍然存在：数据层校验过、到点击之间它可能已被删掉，
    /// 这里再确认一次，拿不到就给中性提示，绝不打开别的东西。
    /// </summary>
    private static void OpenLocalFolder(string dir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            if (!Directory.Exists(dir))
            {
                Logger.NoteDiagnosis($"本地插件目录已不存在，未打开：{dir}");
                GuardDialog.Show("该插件的本地目录已不存在（可能已被删除或移动），未执行打开操作。",
                    "目录已不存在", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{dir}\"",
                UseShellExecute = true
            });
            Logger.Log($"打开本地插件目录: {dir}");
        }
        catch (Exception ex) { Logger.LogError("OpenLocalFolder", ex); }
    }

    /// <summary>
    /// 小按钮，使用自绘模板：系统默认按钮模板在禁用态会绘制为白色底，
    /// 此处统一使用指定底色并在禁用时以半透明显示；模板同时绑定 Padding，
    /// 否则文字会紧贴色块边缘。
    /// </summary>
    private static Button MiniButton(string text, string bg, double padX = 11, double padY = 5,
                                     string? textColor = null, double fontSize = 11.5)
    {
        var btn = new Button
        {
            Content = text,
            FontSize = fontSize,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(textColor ?? "#FFFFFF")),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(padX, padY, padX, padY),
            MinHeight = 26,
            Cursor = Cursors.Hand,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bg))
        };

        // 统一圆角外观（模板集中在 RoundBtn，界面里所有按钮共用同一份）
        RoundBtn.Apply(btn);
        return btn;
    }

    /// <summary>启用插件：从 cordis.patch.yml 移除禁用记录（先备份），<c>RestartVerb</c> 后生效。</summary>
    private async void EnablePlugin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not PluginManager.Plugin p) return;

        string warn;
        if (p.Compatibility == PluginManager.Compat.Broken)
            warn = $"\n\n⛔ 它声明要求 {p.Requirement}，而当前 DSH 是 {CompatEngineVersion} —— 启用后很可能出问题。";
        else if (p.Compatibility == PluginManager.Compat.Partial)
            warn = $"\n\n🟡 它可用，但作者面向的是 {p.RequirementTarget}（当前为 {CompatEngineVersion}）—— 可能存在个别兼容性问题。";
        else if (string.IsNullOrEmpty(p.Requirement))
            warn = "\n\n它未声明 DSH 版本要求，兼容性只能实测；若页面无法打开，本程序会提示回退版本。";
        else
            warn = $"\n\n它声明的版本要求与当前 DSH {CompatEngineVersion} 正好对得上。";

        var r = GuardDialog.Show(
            $"启用插件「{p.Name}」？\n\n" +
            $"将从配置文件里移除这条禁用记录（修改前自动备份），{RestartEffectHint}" + warn,
            "确认启用插件", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (r != MessageBoxResult.OK) return;

        try { PluginsSummaryText.Text = $"正在启用 {p.Name}…"; } catch { }

        // 桌面版的改动落到桌面版 profile 的补丁层；Web 侧传 null ⇒ 走 PatchFile（含自检注入点，行为不变）
        string? patchDir = _ctx.IsDesktop
            ? GuardPaths.ProfileDirFor(GuardTarget.Desktop) : null;
        string msg = await Task.Run(() => PluginManager.Enable(p, force: true, patchDir, _ctx.Target));
        bool ok = msg.StartsWith("已重新启用") || msg.StartsWith("已启用");
        AddEvent(ok ? $"已启用插件 {p.Name}" : $"启用插件失败 {p.Name}", ok ? EventKind.Good : EventKind.Bad);
        if (!ok)
            GuardDialog.Show(Shorten(msg, 500), "启用失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            GuardDialog.Show(Shorten(msg, 500), "启用插件", MessageBoxButton.OK, MessageBoxImage.Information);

        await RefreshPluginsAsync(true);
    }

    // ══════════════ 已安装页的排序下拉 ══════════════
    /// <summary>
    /// 当前排序字段。默认「安装时间」：主人要的是**装得最晚的排在最上面**，所以打开插件页第一眼看到的是
    /// "最近装的那个"（筛选时代那套"全部/启用中"已整体移除，排序层取而代之）。
    /// </summary>
    private PluginSortField _pluginSort = PluginSortField.Installed;

    /// <summary>当前是否反选（正选 = 时间戳越新越靠上；反选 = 越旧越靠上）。</summary>
    private bool _pluginSortDesc = true;

    /// <summary>
    /// 排序字段。声明顺序 = 下拉菜单从上到下的顺序（安装时间 → 创建日期 → 更新日期 → 兼容性）。
    ///
    /// ⚠ 与 <c>PluginManager.Compat</c> 的声明顺序**无关**：那个枚举是 <c>Ok, Partial, Unknown, Broken</c>，
    /// 而显示优先级是"红 → 橙 → 绿 → 未声明"⇒ 必须显式映射（见 <see cref="CompatRank"/>），
    /// 不能拿枚举值大小当排序键。
    /// </summary>
    internal enum PluginSortField { Installed, Created, Updated, Compatibility }

    private void InstalledSort_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border b) return;
        var field = (b.Tag as string) switch
        {
            "created" => PluginSortField.Created,
            "updated" => PluginSortField.Updated,
            "compat" => PluginSortField.Compatibility,
            _ => PluginSortField.Installed
        };
        ApplyInstalledSort(field);
        e.Handled = true;
    }

    /// <summary>
    /// 选中一个排序字段并重排。三条规则与理由：
    ///   · 点的是**别的**字段 ⇒ 采用该字段自己的默认方向（时间类一律"新 → 旧"）。
    ///     若沿用上一个字段的方向，从「安装时间 ↓」切到「创建日期」会把方向也带过去 —— 换一项就"串味"，
    ///     用户看到的箭头跟他刚点的那一项对不上；
    ///   · 再点**当前**字段 ⇒ 翻转正反选（主人要的就是"再点击就是反选"）；
    ///   · 兼容性是**绝对优先级**（不兼容 → 基本可用 → 完全兼容 → 未声明），方向开关对它没有意义
    ///     ⇒ 不翻转，并且一律把方向复位成正选，免得按钮上挂着一个对它根本不生效的箭头。
    /// </summary>
    private void ApplyInstalledSort(PluginSortField field)
    {
        if (field == PluginSortField.Compatibility)
        {
            _pluginSort = field;
            _pluginSortDesc = true;              // 方向对它无效，复位成中性值
        }
        else if (_pluginSort == field)
        {
            _pluginSortDesc = !_pluginSortDesc;  // 再点一次 = 反选
        }
        else
        {
            _pluginSort = field;
            _pluginSortDesc = true;              // 首次点某项 = 该项默认方向（新 → 旧）
        }
        InstalledFilterPopup.IsOpen = false;
        PaintInstalledSortMenu();
        RenderPlugins();
    }

    /// <summary>点工具条上的「排序」按钮：开合下拉（下拉内容的选中态由 <see cref="PaintInstalledSortMenu"/> 刷）。</summary>
    private void InstalledSortMenu_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            InstalledFilterPopup.IsOpen = !InstalledFilterPopup.IsOpen;
            if (InstalledFilterPopup.IsOpen) PaintInstalledSortMenu();
            e.Handled = true;
        }
        catch (Exception ex) { Logger.LogError("InstalledSortMenu_Click", ex); }
    }

    // ══════════════ 排序纯函数区（只吃数据，不碰 UI，可穷举自检） ══════════════

    /// <summary>
    /// 把时间串取成可比较的"时刻"。**这个库里的时间串是两种写法混着的**，因此必须容错：
    ///   · <see cref="PluginTimes"/> 写的是 <c>yyyy-MM-dd HH:mm</c>（本机时间，不带时区）；
    ///   · <c>PluginUpdate.Created</c> 来自镜像站的 <c>time</c> 表，通常是 ISO8601。
    /// 用 <see cref="System.Globalization.DateTimeStyles.RoundtripKind"/> 而不是 None：后者会把带 <c>Z</c>
    /// 的串按 UTC 换算到本机时区，平白挪掉一天；对本模块自己写的无时区串则完全等价。
    /// 认不出来的串（含空值）返回 <c>null</c>，由调用方统一按"没有记录"处理 —— 不在这里编一个时间。
    /// </summary>
    internal static DateTime? ParseSortTime(string? raw)
    {
        string s = (raw ?? "").Trim();
        if (s.Length == 0) return null;
        return DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out DateTime t) ? t : null;
    }

    /// <summary>
    /// 兼容性档位的**显示优先级**（越小越靠前），是"绝对优先级"而不是数值大小：
    /// 红（<see cref="PluginManager.Compat.Broken"/> 不兼容）→ 橙（<c>Partial</c> 基本可用）
    /// → 绿（<c>Ok</c> 完全兼容）→ 未声明（<c>Unknown</c>）最后。
    ///
    /// ⚠ 必须显式映射：枚举声明顺序是 <c>Ok, Partial, Unknown, Broken</c>，正好**不是**显示顺序，
    /// 直接比较枚举值会把"未声明"排到"完全兼容"前面（现场就是排序看起来乱掉）。
    /// </summary>
    internal static int CompatRank(PluginManager.Compat c) => c switch
    {
        PluginManager.Compat.Broken => 0,      // 红：不兼容，最该被看见
        PluginManager.Compat.Partial => 1,     // 橙：基本可用
        PluginManager.Compat.Ok => 2,          // 绿：正好兼容
        _ => 3                                 // 未声明：放最后
    };

    /// <summary>
    /// 一次比较所需的全部数据（**值拷贝**，不含任何活对象）。
    /// 特意不直接吃 <see cref="PluginManager.Plugin"/>：排序比较跑在 UI 线程上，拿活对象比较既难自检
    /// （造不出真实插件），也容易顺手把"排序"写成"顺便刷新点东西"。这里只吃四个字段，纯函数可穷举。
    /// </summary>
    internal readonly record struct PluginSortData(
        string Name,
        DateTime? InstalledAt,
        DateTime? CreatedAt,
        DateTime? UpdatedAt,
        int CompatPriority);

    /// <summary>按包名比大小（<see cref="StringComparer.OrdinalIgnoreCase"/>，与插件表的比较器同口径）。</summary>
    private static readonly StringComparer SortNameComparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>取某字段上的排序时间；兼容性这一项没有时间，一律返回 null。</summary>
    private static DateTime? SortTimeOf(PluginSortData d, PluginSortField f) => f switch
    {
        PluginSortField.Installed => d.InstalledAt,
        PluginSortField.Created => d.CreatedAt,
        PluginSortField.Updated => d.UpdatedAt,
        _ => null
    };

    /// <summary>
    /// 比较两个插件（排序的唯一判据，界面与自检都走它）。返回负 / 零 / 正，与 <see cref="Comparer{T}"/> 同义。
    ///
    /// 三条硬规则：
    ///   ① <b>空值一律排最后，与正反选无关</b>。反选（<paramref name="desc"/> = true）只翻转"两个都有值"的相对次序；
    ///      若把 null 也丢进去一起翻转，"未知"就会因为反选浮到最前面 —— 那是把"没有记录"说成了"最新"，
    ///      而它恰恰是最该沉底的一档；
    ///   ② <b>并列必须有确定次序</b>（补"按包名"第二判据）。否则同一天装了三个插件时，
    ///      <c>List.Sort</c> 是不稳定排序，每次刷新（重新查版本、切换主题都会触发重渲染）卡片的先后都可能跳，
    ///      用户会以为"列表自己在乱动"；
    ///   ③ <b>兼容性不吃方向开关</b>：它是绝对优先级，正反选都不改变它的次序。
    /// </summary>
    internal static int ComparePlugins(PluginSortField field, bool desc, PluginSortData a, PluginSortData b)
    {
        int c;
        if (field == PluginSortField.Compatibility)
        {
            c = a.CompatPriority.CompareTo(b.CompatPriority);      // 固定：红 → 橙 → 绿 → 未声明
        }
        else
        {
            DateTime? ta = SortTimeOf(a, field);
            DateTime? tb = SortTimeOf(b, field);
            // 规则①：缺值的沉底，且**不受方向影响**（这一行必须在 desc 翻转之前返回）
            if (ta is null && tb is null) c = 0;
            else if (ta is null) return 1;                          // a 没记录 ⇒ a 靠后
            else if (tb is null) return -1;                         // b 没记录 ⇒ b 靠后
            else
            {
                c = ta.Value.CompareTo(tb.Value);
                if (desc) c = -c;                                   // 正选：新 → 旧（越大越靠前）
            }
        }
        // 规则②：并列（含"两个都没记录"）时按包名定序，保证每次渲染顺序一致
        return c != 0 ? c : SortNameComparer.Compare(a.Name ?? "", b.Name ?? "");
    }

    /// <summary>
    /// 把已装插件排好序（唯一的排序入口，<see cref="RenderPlugins"/> 调它）。
    /// 用 <see cref="List{T}.Sort(Comparison{T})"/> 而不是 <c>OrderBy</c>：比较器里已经带了"按包名"的
    /// 第二判据，次序是**全序**，不再依赖排序算法是否稳定。
    /// </summary>
    private void SortInstalledPlugins(List<PluginManager.Plugin> list)
        => list.Sort((x, y) => ComparePlugins(_pluginSort, _pluginSortDesc, SortDataOf(x), SortDataOf(y)));

    /// <summary>把插件现取成比较用的数据（时间列现查 <see cref="PluginTimes"/>，不缓存 —— 安装/更新后即刻生效）。</summary>
    private PluginSortData SortDataOf(PluginManager.Plugin p)
        => new(p.Name,
               ParseSortTime(PluginTimes.SubscribedOf(p.Name)),   // 订阅列 = 界面上的「安装时间」
               ParseSortTime(UpdateOf(p)?.Created),
               ParseSortTime(PluginTimes.UpdatedOf(p.Name)),
               CompatRank(p.Compatibility));

    // ── 自检出入口（都放在本文件；MainWindow.xaml.cs 只留 InstalledSortForTest 一个入口） ──

    /// <summary>自检用：走**真实**的点选规则选一项（含"再点一次翻转方向"与"兼容性不翻转"）。</summary>
    internal void ClickInstalledSortRowForTest(PluginSortField field) => ApplyInstalledSort(field);

    /// <summary>自检用：最近一次渲染实际写进面板的卡片顺序（包名）。</summary>
    internal string[] InstalledRenderOrderForTest() => _installedRenderOrder.ToArray();

    /// <summary>自检用：工具条「排序」按钮上的回显文字。</summary>
    internal string InstalledSortTextForTest => InstalledSortText?.Text ?? "";

    /// <summary>自检用：排序下拉里某一行的方向箭头（空串 = 该行没有箭头，即未选中）。</summary>
    internal string InstalledSortRowArrowForTest(PluginSortField f)
    {
        Border? row = f switch
        {
            PluginSortField.Created => ISRowCreated,
            PluginSortField.Updated => ISRowUpdated,
            PluginSortField.Compatibility => ISRowCompat,
            _ => ISRowSubscribed
        };
        return row?.Child is Grid g && g.Children.Count > 1 && g.Children[1] is TextBlock t ? t.Text : "";
    }

    /// <summary>自检用：某包名当前的兼容档位优先级（0 = 不兼容 … 3 = 未声明）。</summary>
    internal int InstalledCompatRankForTest(string name)
        => CompatRank(_plugins.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                      ?.Compatibility ?? PluginManager.Compat.Unknown);

    /// <summary>
    /// 自检用：**按指定字段与方向**独立算一遍排序结果，与渲染时那次排序同源（同一个 <see cref="ComparePlugins"/>）。
    /// 拿它和 <see cref="InstalledRenderOrderForTest"/> 比对，才真的验得出"排序生效了、方向也对" ——
    /// 只数卡片张数是验不出来的：排序**不改变卡片数量**，那个判据恒过。
    /// 刻意收参数（而不是读当前字段）：自检要验"再点一次会翻转"，就得能算出**另一个方向**的期望值。
    /// </summary>
    internal string[] InstalledSortOrderForTest(string[] names, PluginSortField field, bool desc)
    {
        var data = names.Select(n => new PluginSortData(n,
            ParseSortTime(PluginTimes.SubscribedOf(n)),
            ParseSortTime(UpdateOf(new PluginManager.Plugin { Name = n })?.Created),
            ParseSortTime(PluginTimes.UpdatedOf(n)),
            InstalledCompatRankForTest(n))).ToList();
        data.Sort((x, y) => ComparePlugins(field, desc, x, y));
        return data.Select(d => d.Name).ToArray();
    }

    /// <summary>
    /// 排序方向标识（普通文本箭头，不用图标）：**正选 ↑**（时间戳越新越靠上）／**反选 ↓**（越旧越靠上）。
    ///
    /// ⚠ 与市场页的箭头约定**故意不同**：市场页是 <c>_marketSortDesc ? "↓" : "↑"</c>（"降序 = ↓"），
    /// 这里按主人的口径 —— 他在例子里写明"第一次点出现 ↑、再点变 ↓"，且"正选 = 时间戳越新越在上面"，
    /// 即 **↑ 表示"往上 = 往新"**。两处取舍不同是刻意的，以主人给的交互为准。
    ///
    /// 兼容性不吃方向 ⇒ 不给箭头：它是绝对优先级，挂一个不生效的箭头只会让人以为"再点一下能翻过来"。
    /// </summary>
    private string SortArrowText()
        => _pluginSort == PluginSortField.Compatibility ? "" : (_pluginSortDesc ? "↑" : "↓");

    /// <summary>刷新排序下拉的选中态与工具条按钮文案（点选与开合都走它）。</summary>
    private void PaintInstalledSortMenu()
    {
        try
        {
            bool byInstalled = _pluginSort == PluginSortField.Installed;
            bool byCreated = _pluginSort == PluginSortField.Created;
            bool byUpdated = _pluginSort == PluginSortField.Updated;
            bool byCompat = _pluginSort == PluginSortField.Compatibility;

            // 先写两列的文字：第一列 = 名称（选中的加 "✓ "，与市场页同一套选中标记），
            // 第二列 = 方向箭头（只有当前生效的那一行有；兼容性没有箭头）。
            SetInstalledSortRow(ISRowSubscribed, "安装时间", byInstalled, byInstalled ? SortArrowText() : "");
            SetInstalledSortRow(ISRowCreated, "创建日期", byCreated, byCreated ? SortArrowText() : "");
            SetInstalledSortRow(ISRowUpdated, "更新日期", byUpdated, byUpdated ? SortArrowText() : "");
            SetInstalledSortRow(ISRowCompat, "兼容性", byCompat, "");      // 兼容性：绝对优先级，不显示箭头

            // 底色与悬停交给市场页那套公用实现（它按 row.Child is TextBlock 找文字，本页行是 Grid ⇒ 文字那步自然跳过）
            PaintMenuRow(ISRowSubscribed, byInstalled);
            PaintMenuRow(ISRowCreated, byCreated);
            PaintMenuRow(ISRowUpdated, byUpdated);
            PaintMenuRow(ISRowCompat, byCompat);

            WirePopupContent(InstalledFilterPopup);      // 弹层内容不在窗口视觉树里，动效单独挂

            // 按钮只写「排序」：箭头按主人给的例子挂在**菜单里被选中的那一行**上，
            // 两处都写会把同一个状态说两遍（主人只要求菜单项上出现箭头）。
            if (InstalledSortText != null) InstalledSortText.Text = "排序";
        }
        catch (Exception ex) { Logger.LogError("PaintInstalledSortMenu", ex); }
    }

    /// <summary>
    /// 写一行的两列：左 = 名称（选中加 "✓ " 前缀，与市场页的选中标记同一套），右 = 方向箭头。
    ///
    /// 为什么"✓ "由这里写、而不是交给 <see cref="PaintMenuRow"/>：那个方法是按 <c>row.Child is TextBlock</c>
    /// 取文字的，而本页的行为了把箭头**右对齐**改成了"两列 Grid"（左文字 / 右箭头），它取不到文字 ⇒ 钩号会丢。
    /// 又不能为本页去改它（市场页也在用）。底色的选中/悬停仍全部由它处理，这里只负责两段文字。
    /// </summary>
    private static void SetInstalledSortRow(Border? row, string baseText, bool selected, string arrow)
    {
        // 行结构：Border → Grid → [0] 名称 TextBlock，[1] 方向箭头 TextBlock
        if (row?.Child is not Grid g || g.Children.Count < 2) return;
        if (g.Children[0] is TextBlock name) name.Text = (selected ? "✓ " : "") + baseText;
        if (g.Children[1] is TextBlock arr) arr.Text = arrow;
    }

}
