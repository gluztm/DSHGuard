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
/// 插件列表 / 版本详情 / 说明页 / 设置页（启动命令 · 工具扫描 · 分析钩子）。
/// 与 MainWindow.xaml.cs 同属 partial class。
/// </summary>
public partial class MainWindow : Window
{
    private List<PluginManager.Plugin> _plugins = new();
    private string _currentDshVersion = "未知";
    private VersionInfo.Info? _versionInfo;

    // ── 守护壳**自身**的版本检测（与上面 _versionInfo 那条"运行中的 DSH"完全是两件事：
    //    那条查的是引擎在下载来源上的版本，这条查的是本程序自己有没有新版本）──
    private GuardUpdateVerdict _guardUpdateVerdict = GuardUpdateVerdict.Unknown;
    private string _guardRemoteVersion = "";
    private bool _guardRemoteHotPatch;     // 远端新版是否附带免向导局内热更新包
    private bool _guardUpdateChecked;      // 本次会话查过没有（没查过 ⇒ 界面写「尚未检查」，不下任何结论）
    private bool _guardUpdateBusy;         // 正在查（挡住重入：连点「检查更新」不并发发多次请求）
    private bool _guardUpdateNotified;     // 「有新版本」的事件 + 弹窗只做一次，不刷屏
    private bool _guardAutoCheckStarted;   // 「启动时自动查一次」每会话只起一次（见 GuardAutoCheckAsync）

    // ── 应用内更新（下载 → 校验 → 退出 → 交给安装器）──
    private GuardUpdateProgressWindow? _guardUpdateProgress;   // 更新进度窗（空 = 没弹）
    private bool _guardUpdateOwnerEnabled = true;              // 弹窗前主窗的可用状态，收尾按**原值**还原
    private System.Threading.CancellationTokenSource? _guardUpdateCts;   // 「取消下载」用

    /// <summary>
    /// 「检查 → 下载 → 校验 → 就绪」这整段流程的总时长上限（整程兜底）。
    ///
    /// 为什么需要它：下载循环内部那两道闸（停滞 30 秒 / 总预算 20 分钟）只在**下载循环内部**生效 ——
    ///   ① 若某条线路"每次只挤一点字节"，停滞闸永远够不到触发条件，用户只能干等满 20 分钟；
    ///   ② 「查版本」「校验」「收尾」这几步在下载循环**之外**，原本没有任何时长上限，
    ///      请求被中间设备静默挂住时整个流程会无限期挂着，进度窗既不结束也不报错。
    ///
    /// 为什么是 25 分钟：下载自身的预算是 20 分钟，再给"查版本 / 校验 / 备份 / 收尾"留 5 分钟余量。
    /// 这道上限必须**严格大于**下载预算，否则一个正常的大包慢速下载会被兜底误杀。
    /// </summary>
    private static readonly TimeSpan GuardUpdateTotalTimeout = TimeSpan.FromMinutes(25);
    private bool _guardUpdateSweepDone;        // 启动补删只跑一次
    private bool _guardUpdateHandedOff;        // 安装包已交接给外部进程（此时**不许**再删暂存文件）
    private bool _guardUpdateExitGuardOn;      // 退出兜底只挂一次

    private bool _loaderIdsLoaded;
    private Dictionary<string, string> _loaderIds = new();

    private static readonly string[] ToolScripts = { "clean-logs.ps1", "port-check.ps1", "check-plugin-updates.ps1", "install-node.ps1" };

    // ── 插件更新检查的缓存（同一次会话内不重复查询；点「刷新」强制重查）──
    private readonly Dictionary<string, PluginManager.PluginUpdate> _pluginUpdates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 最近一次 <see cref="RenderPlugins"/> 实际写进面板的卡片顺序（包名）。
    /// 「自检怎么证明排序真的生效」本来只能靠 <c>面板子项数</c>，而排序**不改变卡片数量** ⇒ 数量恒等于样本数、
    /// 恒过、证明不了任何事。这里把"渲染时真实用过的那个列表"按顺序记下来，自检再拿它对同样的数据独立算一遍
    /// <see cref="SortInstalledPlugins"/> 的结果比对 —— 两处判据同源（同一个比较键函数），能真的验出排序失效。
    /// </summary>
    private List<string> _installedRenderOrder = new();
    private DateTime _updatesCheckedAt = DateTime.MinValue;
    private GuardTarget? _updatesCheckedTarget;
    private bool _updatesChecking;
    private string _updatesError = "";
    private System.Windows.Threading.DispatcherTimer? _pluginSearchDebounce;

    // ── 管理目标：见 MainWindow.PluginOps.cs 的 _ctx（全程序唯一一份）──

    private static string ToolsDir => Path.Combine(AppContext.BaseDirectory, "Tools");

    // ═══ 导航入口 ═══
    private void PluginsButton_Click(object sender, MouseButtonEventArgs e) => ShowView(GuardView.Plugins);

    /// <summary>右栏「DSH 版本」卡片：跳转到「设置 -> 版本」二级菜单。</summary>
    private void VersionCard_Click(object sender, MouseButtonEventArgs e)
    {
        // 桌面版目标下这张卡是"桌面版更新"入口（一键查官方源、有新版就下载安装）；
        // Web 目标维持原样：点它跳到「设置 → 版本」看详情。
        if (_ctx.Target == GuardTarget.Desktop) { _ = CheckDesktopUpdateAsync(); return; }
        ShowVersionPage();
    }

    /// <summary>跳转到「设置 -> 版本」页。</summary>
    private void ShowVersionPage()
    {
        try
        {
            _settingsTab = SettingsTab.Version;
            ShowView(GuardView.Settings);
            RenderVersionView();
        }
        catch (Exception ex) { Logger.LogError("ShowVersionPage", ex); }
    }

    // ══════════════ 插件列表 ══════════════
    // 用户亲手点「刷新」= 明确要最新结果：清掉代码托管站接口的缓存（自动刷新仍走缓存，见 GitApiCache）
    private void RefreshPlugins_Click(object sender, MouseButtonEventArgs e) { GitApiCache.Clear(); _ = RefreshPluginsAsync(true); }
    private void PluginSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Array.Exists(Environment.GetCommandLineArgs(), a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrEmpty(PluginSearchBox?.Text))
        {
            _pluginSearchDebounce?.Stop();
            RenderPlugins();
            return;
        }
        if (_pluginSearchDebounce == null)
        {
            _pluginSearchDebounce = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(150)
            };
            _pluginSearchDebounce.Tick += (_, _) =>
            {
                _pluginSearchDebounce?.Stop();
                RenderPlugins();
            };
        }
        _pluginSearchDebounce.Stop();
        _pluginSearchDebounce.Start();
    }

    /// <summary>
    /// 目标相关的界面外观：**唯一一份规则**，<see cref="SetTarget"/> 与启动时各调一次。
    ///
    /// 页内分段器已删除（2.0.0 重构）：切换入口只剩左上角全局开关，
    /// 这里只负责开关外观、快照页"新建快照存谁"提示、市场页签与批量工具栏。
    /// 两个目标管理能力相同，差别只在写入链路（见 MainWindow.PluginOps.cs 的命令构造器）。
    /// </summary>
    internal void ApplyTargetChrome()
    {
        try
        {
            UpdateSwitchUI(_ctx.Target);

            // 2.1.0：当前管理对象的唯一标识改到标题栏那颗徽标上（页内两处标识已按要求删除）。
            //   Web = 蓝、桌面版 = 绿，文字直接写出来 —— 每页重复一遍反而更乱，也说不出"现在管的是谁"。
            if (TargetBadgeText != null)
                TargetBadgeText.Text = _ctx.Label;
            if (TargetBadge != null)
                TargetBadge.Background = new SolidColorBrush(_ctx.Target == GuardTarget.Desktop
                    ? Color.FromRgb(0x34, 0xC7, 0x59)     // 桌面版：绿
                    : Color.FromRgb(0x00, 0x7A, 0xFF));   // Web 引擎：蓝

            if (MarketTabBtn != null)
            {
                MarketTabBtn.Opacity = 1.0;
                MarketTabBtn.Cursor = Cursors.Hand;
                MarketTabBtn.ToolTip = "从 Oh My DSH 社区收录里找插件，可一键安装（带兼容检查与快照）";
            }
            ApplyBatchToolbarVisibility();
            // 右栏（服务控制 + DSH 版本卡）跟着目标走：桌面版显示桌面版自己的信息
            ApplyRightPanelForTarget();
            // 设置页里只对 Web 引擎有意义的那几行跟着目标走（2.3.1，用户要求）
            ApplySettingsRowsForTarget();
        }
        catch (Exception ex) { Logger.LogError("ApplyTargetChrome", ex); }
    }

    /// <summary>
    /// 「常规」设置页里只有 Web 引擎才用得上的两行，按当前管理目标收起 / 放开（2.3.1）。
    ///
    /// <para>
    /// 用户原话：「把桌面版里的就绪弹窗和端口删掉，桌面端不需要这些设置，这是给 web 端的」。
    /// </para>
    /// <para>
    /// 为什么是**隐藏**而不是删除这两个控件：它们各自的取值（<c>AutoBrowseOnReady</c> / <c>Port</c>）
    /// 仍属于 Web 引擎的配置，切回 Web 目标时那两个开关与输入框必须还在、还带着原来的值 ——
    /// 真删掉控件就等于把 Web 侧那两行功能一起砍了。
    /// </para>
    /// <para>
    /// 分隔线必须跟着一起藏：只藏内容不藏线，桌面版那一页会留下两条悬空的横线
    /// （视觉上像是"这里本来有东西、加载失败了"）。
    /// </para>
    /// </summary>
    private void ApplySettingsRowsForTarget()
    {
        try
        {
            var vis = _ctx.Target == GuardTarget.Desktop ? Visibility.Collapsed : Visibility.Visible;
            if (AutoBrowseRow != null) AutoBrowseRow.Visibility = vis;
            if (AutoBrowseRowSep != null) AutoBrowseRowSep.Visibility = vis;
            if (PortRow != null) PortRow.Visibility = vis;
            if (PortRowSep != null) PortRowSep.Visibility = vis;
            if (LaunchModeCard != null) LaunchModeCard.Visibility = vis;
        }
        catch (Exception ex) { Logger.LogError("ApplySettingsRowsForTarget", ex); }
    }

    private async Task RefreshPluginsAsync(bool forceReload = false)
    {
        try
        {
            PluginsSummaryText.Text = "正在扫描插件…";
            // 扫描期间用户可能已切到另一个目标：结果回来时目标变了就整批丢弃，
            //   不能把 Web 的插件表贴到桌面版的页面上（反之亦然）。
            var scanTarget = _ctx.Target;

            if (scanTarget == GuardTarget.Desktop)
            {
                // 桌面版引擎版本来自主程序 exe（用户可能刚升级了桌面版 ⇒ 强制刷新时重读一次）。
                if (forceReload) ReloadTargetContext();
                string deskVer = CompatEngineVersion;

                if (forceReload || _plugins.Count == 0)
                {
                    var scanned = await Task.Run(() => PluginManager.Scan(deskVer, GuardTarget.Desktop));
                    if (_ctx.Target != scanTarget) return;
                    _plugins = scanned;
                }

                // 桌面版 loader id 不走 dump 命令（CLI 拒绝 desktop profile），改从**每个插件包
                // 自带的 cordis.patch.yml** 里读 insert row id（纯磁盘，见 DesktopBundleRowIds）。
                // 拿到 id 之后「禁用」才真的写得进补丁层 —— 没有这张表时桌面版永远弹
                // "无法读取内部标识"（2026-10-24 现场：禁用全军覆没；提示点刷新也没用，
                // 因为这条路根本不读 id）。没有补丁文件的包（官方内置 bundle 等）不入表，
                // 它们的禁用由 DisableTargetIds 走包名兜底。
                _loaderIds = PluginManager.LoadDesktopLoaderIds(
                    GuardPaths.ProfileDirFor(GuardTarget.Desktop), _plugins.Select(x => x.Name));
                BackfillLoaderIds();
                _loaderIdsLoaded = true;

                RenderPlugins();
                _ = CheckPluginUpdatesAsync(forceReload);
                return;
            }

            if (forceReload || _currentDshVersion == "未知")
                _currentDshVersion = VersionInfo.GetCurrentVersion();

            if (forceReload || _plugins.Count == 0)
            {
                string webVer = _currentDshVersion;
                var scanned = await Task.Run(() => PluginManager.Scan(webVer, GuardTarget.Web));
                if (_ctx.Target != scanTarget) return;
                _plugins = scanned;
                // 重扫会替换整批新对象（LoaderId 全为 null），而 id 表为另外异步读取。
                // 若不在此处补一次，将出现"dump 退出码为 0、缓存中也存在该包，
                // 点击「禁用」仍提示无法读取内部标识"（现场根因：_loaderIdsLoaded 已为 true，即不再读取 id，
                // 因而无人将 id 写回新对象）。对象被替换即必须重新写入，与"是否读取过"无关。
                BackfillLoaderIds();
            }

            if (!_loaderIdsLoaded)
                await LoadLoaderIdsAsync();

            RenderPlugins();
            _ = CheckPluginUpdatesAsync(forceReload);   // 顺带查新版本（后台，不阻塞渲染）
        }
        catch (Exception ex)
        {
            Logger.LogError("RefreshPluginsAsync", ex);
            PluginsSummaryText.Text = "扫描失败：" + LogPromise("详细原因已记入日志，可在「日志」页查看。");
        }
    }

    // ══════════════ 插件更新检查（tools\check-plugin-updates.ps1） ══════════════
    /// <summary>
    /// 每次刷新插件列表时顺带检查新版本：执行脚本 -> 解析 JSON -> 回填到卡片。
    /// 结果缓存 10 分钟；force=true（点「刷新」）时忽略缓存。失败只提示，不打断列表。
    /// </summary>
    private async Task CheckPluginUpdatesAsync(bool force = false)
    {
        if (_updatesChecking) return;
        if (!force && _updatesCheckedTarget == _ctx.Target && _pluginUpdates.Count > 0 && (DateTime.Now - _updatesCheckedAt) < TimeSpan.FromMinutes(10)) return;

        _updatesChecking = true;
        var checkTarget = _ctx.Target;   // 查新是后台任务：快照发起时的目标与列表，防止中途切换目标污染另一边
        string checkProfileDir = _ctx.ProfileDir;
        var checkPlugins = _plugins.ToList();
        try
        {
            string script = Path.Combine(ToolsDir, "check-plugin-updates.ps1");
            if (!File.Exists(script))
            {
                if (_ctx.Target == checkTarget) _updatesError = "查新版本的小工具不在，暂时查不了更新";
                return;
            }

            var (ok, output) = await RunCommandAsync("powershell",
                $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -ProfileDir \"{checkProfileDir}\"",
                timeoutMs: 180000);
            // （执行层：上面这条已由 RunCommandAsync 走 ArgumentList —— 引号由 token 拆分剥掉，
            //  路径里的空格/元字符都在单个 token 内，不会被 cmd 重新解释。）

            var list = PluginManager.ParseUpdateReport(output);
            if (list.Count == 0)
            {
                // 口径统一：全项目只说「下载来源」（版本页的切换项与提示都这么写，自检按字面钉着）；
                // 「软件源」是本页自造的第二种叫法，同一件事两个名字。只改叫法，判据（ok）与赋值语义不动。
                if (_ctx.Target == checkTarget)
                    _updatesError = ok ? "未查到更新信息" : "无法连接下载来源（可能断网）";
                Logger.Log($"插件更新查询失败: ok={ok} out={Shorten(output, 200)}");
            }
            else
            {
                var nextUpdates = new Dictionary<string, PluginManager.PluginUpdate>(StringComparer.OrdinalIgnoreCase);
                foreach (var u in list) nextUpdates[u.Name] = u;
                // git 源的插件（github:o/r#sha、git+https://…）永远查不到 npm 版本，即更新按钮不出现。
                // 这里按"跟到仓库最新"补一条可更新记录，命令改走仓库地址本身（现场：dsh-watcher、inline-edit）。
                string lockText = PluginManager.LockText(checkProfileDir);
                foreach (var p in checkPlugins)
                {
                    // 注意：更新报告里已经有这个包（标注"镜像源里没有/已是最新"），
                    // 那是按 npm 版本查的结论，对 git 源必然错，即这里要覆盖它，不能跳过。
                    string spec = PluginManager.DepSpec(p.Name, checkProfileDir);
                    var kind = PluginSource.Classify(spec);
                    if (kind == PluginSource.Kind.Registry || kind == PluginSource.Kind.Unknown) continue;
                    // npm 已给出"确实有新版本"的结论时不要覆盖（那种更新走版本号，比跟仓库更准）；
                    // 但显示标签不能当判据 —— 版本位现在只放真版本号/短提交号，所以判据改成
                    // "它不是我们给 git 源算出来的那种值"，即：只在 npm 侧拿得出具体版本号时才让位。
                    if (nextUpdates.TryGetValue(p.Name, out var prev) && prev.HasUpdate
                        && PluginManager.ConcreteVersionOf(prev.Latest).Length > 0) continue;

                    // 形态闸门（失败关闭，贯穿到查新侧）：白名单不接受的 git 来源形态（如 `git://…`
                    //   明文协议、scp 形态…）安装侧一律拒绝执行（`PluginManager.IsValidGitSource`
                    //   返回 false，即 `BuildAddSourceArgs` / `BuildUpdateArgs` 给不出目标）。
                    //   既然这份声明装不上也升不动，查新侧就不该拿它去跟远端比、更不该报"有新版"
                    //   —— 否则卡片永远显示「更新到最新提交」、用户一点却没有任何命令执行，即「按钮坏了」。
                    //   故这里先问一句安装侧的白名单（本方法是"调用侧"，两层都能调；`PluginSource`
                    //   是被依赖的下层，不能反向调 `PluginManager`，会成环）：
                    //   不可安装，即如实写「待确认」，不报更新、不出按钮。注意：判据只有这一份，
                    //   刻意不在 `PluginSource` 里镜像复制 —— 白名单将来加了 scheme，这里自动跟上。
                    if (!CanInstallPluginSource(spec))
                    {
                        nextUpdates[p.Name] = UnknownSourceUpdate(p.Name, spec);
                        continue;
                    }

                    string commit = PluginSource.LockedCommit(lockText, p.Name);
                    // 按 ref 类型分流（用户口径 2026-09-18）：
                    //   「master 肯定要报」「如果是分支版本的有另一种提示方法，可选升级」
                    //   「gitee 是个共同 contribute 的 git 平台，所以应该读的是参与者们的提交吧？」
                    //   本壳比的是默认分支（或用户钉的那个 ref）的最新提交，与仓库的发行版/标签无关；
                    //   二者本来就会不一致（作者持续在 master 提交却不打新标签）—— 这不是 bug，但必须写明白。
                    //   四个分支由 PluginSource.DecideUpdate 一处判定（无 ref 则用 Hard；#sha 则用不报；
                    //   #分支 则用 Advisory；#标签 则用默认不报、被移动才报；问不出来则用失败关闭 Unknown）。
                    //   必须把锁文件里那个提交（commit）一起传进去：它是"远端变没变"的另一端，
                    //     漏传，即 DecideUpdate 判不了"相同"，即永远提示有新提交（本函数第一版即因漏传而出过缺陷）。
                    // 2026-09-19：改调 Detailed 版（多解构末位 refFailure）—— 多出来的这一位就是
                    //   「这次到底为什么没问出来」的类别，下面原样带进卡片记录（FailureHint），
                    //   悬停再照抄 PluginSource.RefProbeFailureHint 的措辞，即不再把三种原因混成一句。
                    //   判定完全没动：Detailed 版与老签名是同一套 DecideUpdate，类别只是诊断位
                    //     （见 PluginSource.FetchRefAwareLatestDetailedAsync 的说明：任何类别都不会让
                    //     Decision 变成"有新版"），即失败关闭不变。
                    var (refKind, refMatch, repoVer, repoDate, repoShort, repoAuthor, repoConf, decision, refFailure) =
                        await PluginSource.FetchRefAwareLatestDetailedAsync(spec, commit);
                    // 版本位只放真实的版本号或短提交号（PluginManager.GitVersionLabel），
                    //   绝不放「仓库最新」这种显示标签 —— 那个标签以前既误导用户、
                    //   又被当成版本号拼进命令（现场：dsh-codearts-auth@仓库最新 被 pnpm 拒掉）。
                    string target = repoVer.Length > 0 ? repoVer : repoShort;

                    // 「有新版」的显示口径：Hard（默认分支，计入一键更新）与 Advisory（可选升级，不计入）
                    // 都算"看得到的新版"；两者靠 TargetLabel / StatusNote 的文案区分，靠 HasUpdate 分开计数。
                    bool hasNewCommit = decision is PluginSource.UpdateDecision.HardNewCommit
                                                   or PluginSource.UpdateDecision.AdvisoryNewCommit;
                    bool advisory = decision == PluginSource.UpdateDecision.AdvisoryNewCommit;
                    string sameVerNote = repoVer.Length > 0 && string.Equals(repoVer, p.Version ?? "", StringComparison.OrdinalIgnoreCase)
                        ? "，有新提交" : "";
                    // 远端当前提交的「短号 · 日期 · 作者」——摆出作者是为了证明读的是参与者们的提交、
                    // 不按作者过滤（用户问过这一点）。与发行版/标签无关，见 CompareBasisNote。
                    string commitNote = PluginSource.NewCommitNote(repoShort, repoDate, repoAuthor);
                    // 状态行的优先级：可选升级（另起一行整句说明，这里留空）-> 说不清
                    //   （远端查不到 / 远端已无该 ref / 无法确认是分支还是标签）-> 空串（走"已是最新"）。
                    //   前者是"确实有新提交但由用户决定"，后者是"根本无法证明"，两种措辞绝不混用。
                    string refUnknown = PluginManager.GitRefUnknownText(refKind, refMatch);
                    string statusNote = advisory
                        ? ""
                        : (refUnknown.Length > 0 ? refUnknown : PluginManager.GitStatusUnknownText(repoConf));
                    nextUpdates[p.Name] = new PluginManager.PluginUpdate
                    {
                        Name = p.Name,
                        // 「从哪个版本更新」：已安装版本号优先，无法读取时才回退为短提交号
                        // （git 源尚未安装时锁文件中没有记录，此处按卡片同一口径显示「未安装」）。
                        // 只是显示值，不参与判定（判定见上面的 decision）。
                        Installed = PluginManager.GitVersionLabel(
                            IsVersionPlaceholder(p.Version) ? "" : p.Version,
                            commit.Length >= 7 ? commit : ""),
                        // 版本位同样只放真版本号 / 短提交号；取不到就如实写「版本未知」。
                        Latest = PluginManager.GitVersionLabel(target.Length > 0 ? target : "", commit.Length >= 7 ? commit : "")
                               + (hasNewCommit ? sameVerNote : ""),
                        // 按钮 / 确认框 / 汇总行都显示这一位：git 源写「最新提交」，不放假版本号；
                        // 保留"更新到<这一位>？"能顺读（可选升级时仍是「最新提交（该分支/标签）」）。
                        TargetLabel = advisory ? "最新提交（该分支/标签）" : "最新提交",
                        // 「可选升级」的整句标题（含「可选」二字，用户的硬要求）：
                        // 例「可选升级：远端分支 dev 有新提交 9669ee4」。非可选时为空串（老显示逻辑零改动）。
                        AdvisoryNote = advisory
                            ? PluginManager.GitAdvisoryText(refMatch, PluginSource.RefPart(spec), repoShort)
                            : "",
                        // 优先级见上面 statusNote 的说明（可选升级留空 / 说不清如实写 / 其余空串）。
                        StatusNote = statusNote,
                        // 这次"说不清"的类别（只喂显示层的悬停；判定一个字节都不参与）。
                        //   None 有两种正常来源（查成了 / 查不成但无可指名类别），即悬停回落到原来那句可能式措辞。
                        FailureHint = refFailure,
                        // 只有 Hard / Advisory 才 HasUpdate=true；Unknown 与 UpToDate 都不报（失败关闭）。
                        //   计入「一键更新 N 个」的只有 Hard（见 UpdatableCount：advisory 不算）。
                        HasUpdate = hasNewCommit,
                        Advisory = advisory,
                        Published = repoDate,
                        NewRequirement = "",
                        NewRequirementSource = "",
                        // 「比的是谁」那句话：卡片的悬停与确认框都从这里取，用户一眼看清
                        // 按<默认分支|分支 X|标签 Y>的提交比对，与仓库的发行版（标签）不同
                        // （用户：「我认为应该写明白」）。
                        CompareNote = PluginSource.CompareBasisNote(spec, refMatch),
                        // 远端提交的「短号 · 日期 · 作者」（作者证明读的是参与者们的提交、不按作者过滤）。
                        CommitNote = commitNote,
                        // 可点开的提交链接（站点已受白名单约束；打开前仍会过既有链接闸门）。
                        CommitUrl = PluginSource.CommitUrl(spec, repoShort.Length > 0 ? repoShort : "")
                    };
                }

                // 仅当目标尚未切换时写回界面缓存，防止慢查完成后覆盖新目标的更新表
                if (_ctx.Target == checkTarget)
                {
                    _pluginUpdates.Clear();
                    foreach (var kv in nextUpdates) _pluginUpdates[kv.Key] = kv.Value;
                    _updatesCheckedAt = DateTime.Now;
                    _updatesCheckedTarget = checkTarget;
                    _updatesError = "";
                }

                // N-2 埋点：从取数到两条事件全部发完算一段。卡顿发生时看门狗能区分
                // 「卡在合并/计数」还是「卡在前面的取数」——这两处的修法完全不同。见 UiTrace。
                UiTrace.Entry checkTrace = UiTrace.Enter("更新检查合并+计数");
                try
                {
                    // 计数必须与「一键更新 N 个」按钮同源：上面的 list 只是"更新报告原文"，
                    // 后来给 git 源插件补的那条"跟仓库最新"不在里面 —— 现场就是事件说 4、按钮说 5。
                    int n = CountUpdatablePlugins(checkPlugins, p => nextUpdates.TryGetValue(p.Name, out var u) ? u : null);
                    Logger.Log($"插件更新检查：报告原文 {list.Count} 个包（其中 {list.Count(u => u.HasUpdate)} 个有更新），"
                             + $"并入 git 源后合并表里有更新 {n} 个");
                    if (n > 0) AddEvent(PluginUpdateEventText(n), EventKind.Update, checkTarget);
                    // 失败条数合并 npm 与 git 源探测失败；保留 PluginManager.IsQueryFailure(u) 与 PluginUpdateFailEventText(failed) 口径
                    int failed = nextUpdates.Values.Count(u => PluginManager.IsQueryFailure(u) || u.FailureHint != PluginSource.RefProbeFailure.None);
                    if (failed > 0) AddEvent(PluginUpdateFailEventText(failed), EventKind.Warn, checkTarget);
                }
                finally
                {
                    UiTrace.Exit(checkTrace);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("CheckPluginUpdatesAsync", ex);
            if (_ctx.Target == checkTarget) _updatesError = "查新版本时出了点问题";
        }
        finally
        {
            // 先结束检查状态再渲染：否则渲染时 _updatesChecking 仍为 true，摘要行会一直停在「正在查新版本…」
            _updatesChecking = false;
            if (_ctx.Target == checkTarget) RenderPlugins();
        }
    }

    /// <summary>
    /// 这条插件来源形态能不能被安装侧接受（纯函数，便于自检直接断言；不查网）。
    ///
    /// 存在的唯一理由：查新侧与安装侧必须同一个口径（失败关闭原则贯穿到查新侧）。
    ///   · 安装侧：<see cref="PluginManager.IsValidGitSource"/> 是 git/URL 来源的闭合白名单，
    ///     只有简写形态（<c>github:</c> / <c>gitlab:</c> / <c>bitbucket:</c> + owner/repo）与
    ///     <c>https://</c> / <c>git+https://</c>（host 限白名单站点）放行；
    ///     <c>git://</c>（明文协议）、<c>file:</c>、<c>http://</c>、scp 形态（<c>git@host:o/r</c>）
    ///     一律拒绝，即 <c>BuildAddSourceArgs</c> / <c>BuildUpdateArgs</c> 返回空串、调用方不得执行。
    ///   · 查新侧：<see cref="PluginSource.Classify"/> 却把 <c>git://…</c> 也算 <c>gitLike</c>，即会去查远端、
    ///     有差异就报「有新版」，即卡片给按钮、点了却什么都不执行（现场缺陷）。
    ///
    /// 这里不复刻那份白名单，而是直接调用它 —— 判据只有一份，将来白名单增删 scheme，
    ///   查新侧自动跟上，两份口径不可能漂移。反之（把白名单抄进 <see cref="PluginSource"/>）会有两份
    ///   会漂移的判据；且 <see cref="PluginSource"/> 是下层，反向调 <c>PluginManager</c> 会成环。
    ///
    /// 非 git 形态（npm 包名）不归本闸门管：<c>IsValidGitSource</c> 对包名必为 false，
    /// 故先由 <see cref="PluginSource.Classify"/> 确认"这确实是一条 git 来源"，再问白名单。
    /// </summary>
    internal static bool CanInstallPluginSource(string? spec)
        => PluginSource.Classify(spec) == PluginSource.Kind.Registry
           || PluginManager.IsValidGitSource(spec);

    /// <summary>
    /// 「这个 git 来源形态装不上也升不动」时卡片上的那条如实记录（纯函数，便于自检）：
    /// <c>HasUpdate = false</c>，即不报更新、不出更新按钮、不计入「一键更新 N 个」；
    /// <c>StatusNote</c> 走"待确认"那一支，措辞只陈述事实（既不说新版、也不说已是最新）。
    /// </summary>
    internal static PluginManager.PluginUpdate UnknownSourceUpdate(string? name, string? spec)
        => new()
        {
            Name = (name ?? "").Trim(),
            // 判定根本没走「跟仓库比提交」这条路，即这里没有能摆出来的提交/版本事实，一律留空
            // （显示回落为既有的「版本未知」口径）。
            Installed = "",
            Latest = "",
            // 中性、无命令行、无内部标识：这是一句"来源形态不受支持"的如实说明。
            StatusNote = UnsupportedSourceNote,
            HasUpdate = false,
            Advisory = false,
            // 「比的是谁」这一栏在本档必须改口：本壳**根本没去问远端**，也就不存在"比对基准"——
            //   照旧调 CompareBasisNote 会把 `file:` / scp / `git://` 这类形态说成「按仓库默认分支的
            //   最新提交比对」（ClassifyRef 对"没写 #ref"的它们一律返回 DefaultBranch），
            //   与同一张卡片正文的 UnsupportedSourceNote（"该来源地址的写法目前不支持安装与更新"）
            //   正面矛盾 —— 正文说根本不支持、悬停却说要按仓库默认分支比对（本单缺陷）。
            //   故本档改用下面那条中性说明（文案仍只有一处实现），不再复用"比对基准"那套措辞。
            CompareNote = UnsupportedSourceCompareNote
        };

    /// <summary>
    /// 上面那条 <c>StatusNote</c> 的唯一文案实现处（纯函数，便于自检断言措辞与"不含内部标识"）。
    /// 刻意与「远端查不到」（<c>PluginManager.GitStatusUnknownText</c>：「未取到仓库最新提交」）区分开：
    /// 本情形不是取不到，而是"这个来源形态安装侧本就不接受"，两句话不能混用。
    ///
    /// 标准表述（2026-09-19 文案标准化）：只陈述事实，不出现内部标识 / 命令行 / 站点专名；
    ///   实测现场的那条路径根本没去问远端（见 <see cref="CanInstallPluginSource"/> 的形态闸门），
    ///   故措辞不得暗示网络原因和站点专名。
    /// </summary>
    internal const string UnsupportedSourceNote = "更新状态待确认（该来源地址的写法目前不支持安装与更新）";

    /// <summary>
    /// 「来源形态不受支持」那一档摆进悬停「比对基准：」那一行的说明（唯一文案实现处）。
    ///
    /// 为什么本档不能沿用 <see cref="PluginSource.CompareBasisNote"/>（2026-09-19 正面矛盾缺陷）：
    ///   那些装不上的来源形态（<c>file:</c> / scp 形态 / <c>git://</c>）在
    ///   <see cref="PluginSource.ClassifyRef"/> 眼里都是"没写 <c>#ref</c>"（它们压根没有 <c>#</c>），
    ///   一律返回 <see cref="PluginSource.RefKind.DefaultBranch"/> ⇒ <c>CompareBasisNote</c> 便写成
    ///   「按仓库默认分支的最新提交比对；与仓库的发行版（标签）无关。」。
    ///   可本壳在这条路径上**从未向远端发起过查询**（形态闸门 <see cref="CanInstallPluginSource"/>
    ///   在查新之前就把它拦下了，见 <see cref="UnknownSourceUpdate"/>），
    ///   "按仓库默认分支比对"是一句没发生过的事 —— 它还与同一张卡片正文的
    ///   <see cref="UnsupportedSourceNote"/>（"该来源地址的写法目前不支持安装与更新"）正面打架。
    ///
    /// 标准表述（与 <see cref="UnsupportedSourceNote"/> 同一口径）：只陈述事实，一句一事；
    ///   不出现内部标识 / 命令行 / 站点专名；不暗示网络原因（本条根本没查网）。
    ///   刻意保留「比对基准：」这个字段名（悬停的五段式结构不变），只是把它后面的内容改成实话：
    ///   本档"比的是谁"这个问题的正确答案就是——不适用（压根没有比对）。
    ///   括注里的"该来源地址的写法不受支持"与「状态：」那一行逐字同形（同一件事不换两种叫法），
    ///   "未向远端发起查询"则与「原因：」那一行同形。
    /// </summary>
    internal const string UnsupportedSourceCompareNote = "不适用（该来源地址的写法不受支持，本壳未向远端发起查询）。";

    /// <summary>
    /// 卡片状态行的悬停文案（纯函数，便于自检直接断言；只读不查网）。
    ///
    /// 标准表述（2026-09-19 文案标准化）：一行一项、带字段名，扫一眼就懂 ——
    ///   <c>比对基准：</c>比的是谁（<c>CompareNote</c>，用户的硬要求：这句话必须写明白，不许删）
    ///   <c>状态：</c>是什么情形　<c>原因：</c>为什么　<c>下一步：</c>怎么办（可操作性，用户的硬要求）
    ///   <c>说明：</c>有什么影响。
    ///
    /// 本方法存在的唯一理由：<c>StatusNote</c> 有多种来源（未取到仓库最新提交 / 远端已无这个分支或标签 /
    ///   无法确认是分支还是标签 / 该来源地址的写法目前不支持安装与更新），所以"是什么情形"只能照抄正文那句。
    ///   以前悬停把原因硬编码成「网络不通、站点不支持或仓库不可访问」，即正文说"来源不支持"、悬停却说"网络不通"，
    ///   两处自相矛盾（现场缺陷）。任何"猜测式"的原因说明都不许再写回这里。
    ///
    /// 硬底线（拿不准时）：类别为 <see cref="PluginSource.RefProbeFailure.None"/> 且没有别的确凿事实时，
    ///   「原因」那一行只许写「暂无法确定」—— 绝不编原因，也绝不回落到"都可能是原因"这种可能式措辞。
    ///
    /// 签名只有一个入参 <c>upd</c>：分档要用到 <c>StatusNote</c> 之外的 <c>CompareNote</c> / 来源形态，
    ///   故整条记录传进来（不要再拆出"只收 string"的重载 —— 那种拆法在本项目已造成过 CS1503）。
    /// </summary>
    internal static string UpdateStatusHover(PluginManager.PluginUpdate upd)
    {
        // StatusNote 在赋值处一律取真实文案；?? "" 只为将来若被写成 null 兜底（字段声明是非空 string）。
        string reason = upd.StatusNote ?? "";
        // 空，即不显示悬停（与老行为一致；与渲染处 `upd.StatusNote.Length > 0` 的分支条件同口径）。
        if (reason.Length == 0) return "";

        // ── 第①项：比对基准（CompareNote）必须保留：用户明确要求过"应该写明白"
        //    （硬要求，短号/日期对不上时的解释全在这里）。CompareNote 本身已是一句完整说明，
        //    这里只补字段名 —— 措辞只有两处实现，且都按"本壳这次到底比没比"如实给：
        //      ① 真去比过的那些档 -> PluginSource.CompareBasisNote（"按…的最新提交比对"）；
        //      ② 压根没去问远端的"来源形态不受支持"档 -> 本类的 UnsupportedSourceCompareNote
        //         （"没有可用的比对基准"，与正文 UnsupportedSourceNote 同口径）。本处不另写。
        string who = string.IsNullOrEmpty(upd.CompareNote)
            ? ""
            : "比对基准：" + upd.CompareNote + "\n";

        // ── 分档判据（三档互斥、按"最具体优先"排；判据全是实例数据：正文那句的真实文案 ＋ 来源形态
        //    ＋ 本壳这次查到的失败类别；不动任何赋值处）：
        //  1. UnsupportedSourceNote：这条来源形态装不上也升不动，查新侧根本没去问远端
        //     因此这里既不说网络、也不给"重试/登录"这类下一步（这正是本单要修的那种不符）：有 CompareNote 的
        //     "待确认"记录必然出自 UnknownSourceUpdate。
        // ⚠ 判据是"**这份声明装不装得上**"，不是"Kind 是不是 Unknown"（2026-09-19 正面矛盾缺陷）：
        //   旧写法 `Classify(DepSpec(名)) == Kind.Unknown` 把两件事混成一件 —— 而 `file:` / scp 形态 /
        //   `git://` 的 `Classify` 都是 **GitBare**（不是 Unknown，见 PluginSource.Classify 的前缀表），
        //   于是"装不上"的那些来源全部漏判 ⇒ 悬停给出「尚未获取到最新提交 / 暂无法确定」⇒ 与正文
        //   「该来源地址的写法目前不支持安装与更新」正面矛盾（正文说压根没支持、悬停说只是还没查到）。
        //   现在直接问安装侧那道唯一的形态闸门（本类自己的 CanInstallPluginSource，它内部复用
        //   PluginManager.IsValidGitSource）—— 判据只有一份，将来白名单增删 scheme 这里自动跟上。
        //   前置的"CompareNote 非空"必须留着：没有比对新版记录的样本（CompareNote 为空）不该被本档吞掉。
        //  2. 「远端已无这个分支或标签」：问了远端、答案明确 —— 是这个 ref 不在了（改过名、被删掉、
        //     或这个标签在远端本来就查不到），与网络无关，即同样不提网络、不给网络式下一步。
        //  3. 其余（「未取到仓库最新提交」/「无法确认是分支还是标签」）：真的没问到，即先看
        //     upd.FailureHint 那一档是否说得出是哪一种（2026-09-19 起：说得出就写清那一种，不再一律混成一句）；
        //     说得出/说不出都由 PluginSource.RefProbeFailureHint / RefProbeFailureNextStep 一处说了算，
        //     本方法只照抄，绝不另写一套措辞。
        //  4. 类别也说不出（None）：如实写「暂无法确定」，不替它编原因（硬底线），下一步同为空。
        bool unsupportedSource = !string.IsNullOrEmpty(upd.CompareNote)
                                 && !CanInstallPluginSource(PluginManager.DepSpec(upd.Name, CurrentProfileDirOrNull));
        bool remoteMissing = reason.Contains("远端已无");

        // 「状态」那一行：不照抄正文（正文那句是给卡片行的紧凑括注），只按同一档位改述，
        // 信息量与正文等价（三档都能从正文原句推出来，未新增任何事实）。
        // 分隔符用「：」不用破折号 —— 状态行一句一事，不串句（文案标准化）。
        string status = unsupportedSource
            ? "状态：待确认（该来源地址的写法不受支持）\n"
            : remoteMissing
                ? "状态：待确认（远端已不存在所指定的分支或标签）\n"
                : "状态：待确认（尚未获取到最新提交）\n";

        // 「原因」那一行：说得出就写清是哪一种，说不出就如实写「暂无法确定」（不编）。
        string why = unsupportedSource
            ? "原因：本壳不支持该来源地址的写法，未向远端发起查询\n"
            : remoteMissing
                ? "原因：远端已不存在所指定的分支或标签，无法读取其提交\n"
                : "原因：" + RefProbeFailureHintOrUnknown(upd);

        // 「下一步」那一行：可操作性（用户硬要求）。只在真有可做的事时出现 ——
        //   "远端已无这个 ref" / "来源形态不支持"两档没有用户可执行的下一步，那一行就不出现，
        //   不写"请稍后重试"之类的空话（不唠叨、不给假方向）。
        string next = unsupportedSource || remoteMissing
            ? ""
            : RefProbeFailureNextStepOrEmpty(upd);

        // 「说明」那一行：影响说明（用户硬要求：不动内容/不影响现有功能）；不解释技术成因。
        return who + status + why + "\n"
             + next
             + "说明：本次查询结果不影响插件内容与现有功能。";
    }

    /// <summary>
    /// 悬停「原因」行的取值（纯函数，便于自检直接断言）：照抄
    /// <see cref="PluginSource.RefProbeFailureHint"/>（文案唯一实现处），
    /// 说不出类别（<see cref="PluginSource.RefProbeFailure.None"/>）时如实写「暂无法确定」——
    /// 这里是"拿不准"的唯一落点，绝不编原因（用户硬底线）。
    ///
    /// 刻意让 <c>RefProbeFailureHint(None)</c> 继续返回空串（既有的自检契约与措辞纪律都钉着这一点），
    ///   "暂无法确定"只在本层（显示层）出现，即判据侧一个字节不动。
    /// </summary>
    internal static string RefProbeFailureHintOrUnknown(PluginManager.PluginUpdate upd)
    {
        string hint = PluginSource.RefProbeFailureHint(upd.FailureHint);
        return hint.Length > 0 ? hint : "暂无法确定";
    }

    /// <summary>
    /// 悬停「下一步」行的取值（纯函数，便于自检直接断言）：照抄
    /// <see cref="PluginSource.RefProbeFailureNextStep"/>；说不出类别时返回空串
    /// （调用方整行不出现），与"拿不准就什么都不说"同口径。
    /// </summary>
    internal static string RefProbeFailureNextStepOrEmpty(PluginManager.PluginUpdate upd)
    {
        string step = PluginSource.RefProbeFailureNextStep(upd.FailureHint);
        return step.Length > 0 ? "下一步：" + step + "\n" : "";
    }

    private PluginManager.PluginUpdate? UpdateOf(PluginManager.Plugin p)
        => _pluginUpdates.TryGetValue(p.Name, out var u) ? u : null;

    /// <summary>
    /// 一条插件更新的命令参数（三条更新路径共用的唯一入口，见 <see cref="PluginManager.BuildUpdateArgs"/>）：
    /// npm 源则用 <c>包名@版本号</c>；git 源则用清单里的来源 spec（<c>git+…</c> / <c>github:o/r</c>）；
    /// 给不出可靠目标（来源认不出 / 目标位上是显示标签又纠不出真版本），即空串，调用方不许动手。
    ///
    /// 现场 bug：git 源插件的更新被拼成 <c>dsh-codearts-auth@仓库最新</c>（把界面标签当版本号），即
    ///   pnpm 必报 <c>Failed to resolve dependency tree: "dsh-codearts-auth@仓库最新" isn't supported…</c>。
    ///   这条链路（含 <c>BuildAddSourceArgs</c>）现在只有一个出口，不可能再各写各的。
    /// </summary>
    private static string UpdateArgsFor(PluginManager.Plugin p, PluginManager.PluginUpdate u)
    {
        string spec = PluginManager.DepSpec(p.Name, null);
        string args = PluginManager.BuildUpdateArgs(p.Name, spec, u.Latest);
        if (args.Length == 0)
            Logger.NoteDiagnosis($"更新 {p.Name}：给不出可靠的目标（来源「{spec}」、目标位「{u.Latest}」）⇒ 未执行命令");
        return args;
    }

    /// <summary>
    /// 安装 / 更新 / 回滚重装开始前的半截安装自愈（第三件事：单一入口，批量路径也走这里）。
    /// 目标包是「目录在、package.json 缺」的半截态，即 pnpm 会报「目录已存在」拒绝安装、
    /// 界面又按 package.json 判"未安装"，即用户反复点安装反复失败（死循环）。
    /// 这里先清掉残留目录再放行安装；越界 / 白名单拒绝，即返回 false，调用方中止并如实提示。
    /// </summary>
    /// <returns>true = 可以继续安装（未发现残留，或已清理成功）；false = 必须中止（越界或清理失败）。</returns>
    private static bool EnsureNotBrokenInstall(string packageName, out string userNote, GuardTarget scope)
    {
        userNote = "";
        var state = PluginManager.EvaluateInstallState(packageName, CurrentProfileDirOrNull);
        if (state != PluginManager.InstallStateKind.Broken) return true;

        var clean = PluginManager.CleanBrokenInstall(packageName, CurrentProfileDirOrNull);
        if (clean.Rejected)
        {
            userNote = "无法确定安全的清理范围，本次未执行安装。请把日志发给作者。";
            Logger.NoteDiagnosis($"半截安装清理被拒绝（{packageName}）：{clean.Reason}");
            return false;
        }
        if (clean.Attempted && clean.Cleared)
        {
            // 中性提示：检测到残留、已清理后继续（不出现任何命令写法）
            userNote = "检测到上次安装残留，已清理后重新安装";
            AddEventStatic(userNote + "：" + packageName, DSHGuard.MainWindow.EventKind.Warn);
            return true;
        }
        if (clean.Attempted && !clean.Cleared)
        {
            userNote = $"检测到上次安装的残留文件无法清理（可能被占用）。建议先{StopAdviceVerbFor(scope)}，再重试安装。";
            return false;
        }
        // 目录不在 / 不是半截态，即照常继续
        return true;
    }

    /// <summary>静态转发 AddEvent（PluginManager 无 UI 上下文；MainWindow 的实例方法不可达）。</summary>
    private static void AddEventStatic(string text, DSHGuard.MainWindow.EventKind kind)
        => DSHGuard.MainWindow.AddEvent(text, kind);

    // ══════════════ 写盘失败 / 日志不可用的用户可见口径（接线用） ══════════════
    // 背景：底层已把三类"其实没写成功"暴露成只读状态 ——
    //   VersionMemory.LastSaveFailed（含 StateUnreliable 导致的主动拒写）、
    //   SettingsManager.LastSaveFailed、Logger.UnavailableReason；
    //   而本程序里 Logger.Log / LogDiagnosis 是空实现，所以在接线前，界面会在写盘失败时
    //   照报「已固定 DSH X」「已保存并立即生效」「详细输出已记入日志」——用户重启后才发现没生效、
    //   或者去「日志」页什么都找不到。
    //
    // 口径纪律（与全项目一致）：界面上只说中性结论与后果，**不拼底层原因原文** ——
    //   那些原因里可能带盘符路径（IO / 权限异常的 Message 就带路径）与异常类型名等内部标识；
    //   完整原因由底层各自的 NoteDiagnosis / LogError 落盘，排查时看日志与诊断包即可。
    //   因此下面三处都只读"失败 / 不可用"这个事实本身，从不引用 *Reason / *Error / UnavailableReason 的文本。

    /// <summary>设置写盘失败时的用户可见口径（中性、不含路径与内部标识）。</summary>
    private const string SettingsFailText = "保存失败：这次改动没有写入配置文件，重启后会回到原来的设置。";

    /// <summary>
    /// 版本记忆写入结果的用户可见口径。<paramref name="okText"/> 是**成功时的原话**，
    /// 成功路径一字不改地返回（等级仍是 <see cref="EventKind.Info"/>）。
    /// </summary>
    private static (string Text, EventKind Kind) VersionMemoryOutcome(string okText)
    {
        if (!VersionMemory.LastSaveFailed) return (okText, EventKind.Info);
        return VersionMemory.StateUnreliable
            // 读盘失败 ⇒ 底层主动拒写（避免用空状态覆盖掉用户的固定版本与履历），如实说明这一档
            ? ("未能写入版本记录：本次读不出已有的记录，为避免清空你固定的版本与履历，已跳过写入；重启后这里的选择不会保留。",
               EventKind.Warn)
            : ("未能写入版本记录：这次没有存上，重启后这里的选择不会保留。", EventKind.Warn);
    }

    /// <summary>
    /// 设置保存结果的用户可见口径。<paramref name="okText"/> 是**成功时的原话**，
    /// 成功路径一字不改地返回（等级仍是 <see cref="EventKind.Info"/>）。
    /// </summary>
    private (string Text, EventKind Kind) SettingsOutcome(string okText)
        => _settings.LastSaveFailed ? (SettingsFailText, EventKind.Warn) : (okText, EventKind.Info);

    /// <summary>
    /// 「详细输出 / 原因已记入日志，可在「日志」页查看。」的可兑现版本：
    /// 日志目录不可写时（<see cref="Logger.UnavailableReason"/> 非空）在后面追加一句实话，
    /// 免得用户翻遍「日志」页什么都找不到。可用时返回原话，一字不改。
    /// </summary>
    private static string LogPromise(string promise)
        => Logger.UnavailableReason.Length == 0
            ? promise
            : promise + "（日志目录当前不可写，这次没能记入日志）";


    /// <summary>
    /// 「有新版」的唯一计数来源（与「一键更新 N 个」按钮同一个集合、同一个表达式）。
    ///
    /// 现场：事件栏说 4 个待更新、按钮与底部统计说 5 个 —— 差的正是那个 git 源插件
    /// （git 源在更新报告里查不到 npm 版本，是后来按"跟仓库最新"补进合并表的）。
    /// 只要有一处去数"更新报告原文"，数字就必然对不上；所以计数一律走这里。
    ///
    /// 2026-09-18 起排除「可选升级」（<see cref="PluginManager.PluginUpdate.Advisory"/>）：
    ///   用户要求「如果是分支版本的有另一种提示方法，可选升级」—— 跟具名分支/被移动标签的插件
    ///   仍然会在卡片上提示出来（文案含「可选」），但不进这个计数，
    ///   因此也不会被「一键更新」或「只看有新版」一并升掉；默认分支（master）照旧计入（用户：「肯定要报」）。
    /// </summary>
    private int UpdatableCount() => CountUpdatablePlugins(_plugins, UpdateOf);

    /// <summary>
    /// 单个插件是否"有新版"（不含可选升级）——「一键更新」与「只看有新版」用它。
    /// 与 <see cref="UpdatableCount"/> 同一判定（同一表达式），三处口径永远一致。
    /// </summary>
    private bool IsUpdatable(PluginManager.Plugin p) => IsHardUpdatable(UpdateOf(p));

    /// <summary>
    /// 上式的纯函数形态（便于自检：同一集合 + 同一表达式）。
    /// 「可选升级」不计入 —— 见 <see cref="IsHardUpdatable"/>。
    /// </summary>
    internal static int CountUpdatablePlugins(
        IEnumerable<PluginManager.Plugin>? plugins,
        Func<PluginManager.Plugin, PluginManager.PluginUpdate?> updateOf)
        => (plugins ?? Enumerable.Empty<PluginManager.Plugin>())
           .Count(p => IsHardUpdatable(updateOf(p)));

    /// <summary>
    /// 这条更新记录算不算硬更新（要计入「一键更新 N 个」、要进「只看有新版」筛选）。
    ///
    /// 判据只有一条：<c>HasUpdate</c> 为真且不是 <see cref="PluginManager.PluginUpdate.Advisory"/>。
    /// 可选升级（具名分支 / 标签被移动）由用户自己决定，绝不被批量动作一并升掉；
    /// 但卡片上仍有「更新到最新提交」按钮，想升随时能升（入口在，只是不替他做主）。
    /// </summary>
    internal static bool IsHardUpdatable(PluginManager.PluginUpdate? u)
        => u != null && u.HasUpdate && !u.Advisory;

    /// <summary>更新事件文案（纯函数，便于自检）：数字必须来自 <see cref="UpdatableCount"/>，不许另算一份。</summary>
    internal static string PluginUpdateEventText(int count) => $"发现 {count} 个插件有新版本（插件页可更新）";

    /// <summary>更新查询失败事件文案（纯函数，便于自检）：数字必须来自 <see cref="PluginManager.IsQueryFailure"/> 的计数 —— 「没查到」不等于「已是最新」，不许混用。</summary>
    internal static string PluginUpdateFailEventText(int failed) => $"有 {failed} 个插件的更新没查到（不代表已是最新，详情见异常日志）";

    /// <summary>
    /// 把已经读到的"包名 → loader id"贴回当前这批插件对象上（唯一入口），并**重算「是否已禁用」**。
    ///
    /// <c>PluginManager.Scan</c> 每次都 new 一批新对象（<c>LoaderId</c> 为 null），而 id 表为另外
    /// 异步读取，即凡 <c>_plugins</c> 被整体替换之处，替换后均必须执行本方法一次。
    /// 遗漏一处，该批插件将全部"没有内部标识"，点击禁用只会提示"无法读取内部标识"。
    /// 只写入不清除（id 表可能是 dump 失败时的缓存兜底数据，用它清空会破坏仍可用的数据）。
    ///
    /// ★ 贴完 id 还必须重算「是否已禁用」（见方法体最后一行）。理由：<c>Scan</c> 算 <c>Disabled</c>
    /// 的那一刻手里只有包名（<c>LoaderId</c> 还是 null），而禁用记录是按 **loader id** 写的
    /// —— 本机现场：包 <c>dsh-univer-office</c> 的记录是 <c>- id: "univer"</c>（包名与 id 不同）。
    /// 只按包名匹配永远匹不中，重扫出来的整批对象 <c>Disabled</c> 就全是 false，界面于是显示
    /// 「禁用插件」+「已启用 16 个插件」——数据其实已经写进配置文件了（现场缺陷：批量禁用后界面不更新，
    /// 只有重启才被 <see cref="LoadLoaderIdsAsync"/> 里的引擎视图纠正）。
    /// 这里用的口径与 <c>Scan</c> 完全一致（都只认 patch 记录），差别只是此刻 id 已知，按 id 写的记录认得出来；
    /// 拿到引擎视图的那一次（本方法之外的 <c>LoadLoaderIdsAsync</c>）照旧以引擎为准、覆盖这里的结果。
    /// </summary>
    private int BackfillLoaderIds()
    {
        int attached = PluginManager.ApplyLoaderIds(_plugins, _loaderIds);
        // id 到手后立刻按 patch 记录（id 与包名都认）重算一次禁用标记：这是本方法存在的第二个理由。
        try { PluginManager.RefreshDisabledFlags(_plugins, TargetProfileDirOrNull); }
        catch (Exception ex) { Logger.LogError("RefreshDisabledFlags", ex); }
        return attached;
    }

    /// <summary>自检用：按真实链路把 id 表贴到当前插件表上（验证"重扫后仍能禁用"）。</summary>
    internal int BackfillLoaderIdsForTest() => BackfillLoaderIds();
    internal FrameworkElement BuildAuthorLinkForTest(string owner, string url) => BuildAuthorLink(owner, url, 16, 11, placeholderAvatar: true);

    /// <summary>自检用：当前插件表里有多少个已经拿到内部标识。</summary>
    internal int LoaderIdCountForTest() => _plugins.Count(p => !string.IsNullOrWhiteSpace(p.LoaderId));

    /// <summary>自检用：把插件表与更新表换成本次断言用的样本，返回还原用的收尾动作。</summary>
    internal Action SeedPluginStateForTest(List<PluginManager.Plugin> plugins,
                                           Dictionary<string, PluginManager.PluginUpdate> updates)
    {
        var oldPlugins = _plugins;
        var oldUpdates = new Dictionary<string, PluginManager.PluginUpdate>(_pluginUpdates, StringComparer.OrdinalIgnoreCase);
        _plugins = plugins;
        _pluginUpdates.Clear();
        foreach (var kv in updates) _pluginUpdates[kv.Key] = kv.Value;
        return () =>
        {
            _plugins = oldPlugins;
            _pluginUpdates.Clear();
            foreach (var kv in oldUpdates) _pluginUpdates[kv.Key] = kv.Value;
        };
    }

    /// <summary>自检用：重渲染插件页（摘要行 / 一键更新按钮文字都在这条链上）。</summary>
    internal void RenderPluginsForTest() => RenderPlugins();

    /// <summary>自检用：作者主页的推断结果（纯函数，不起窗口）。</summary>
    internal static string AuthorProfileUrlForTest(PluginManager.Plugin p) => AuthorProfileUrl(p);

    /// <summary>自检用：插件页底部统计那一行的原文。</summary>
    internal string PluginsSummaryTextForTest() => PluginsSummaryText?.Text ?? "";

    /// <summary>自检用：真正会写进「事件信息」的那句话（数字与 <see cref="UpdatableCount"/> 同源）。</summary>
    internal string UpdateEventTextForTest() => PluginUpdateEventText(UpdatableCount());

    /// <summary>
    /// 自检用：「查新版本」这一轮异步检查是不是还在跑。
    ///
    /// 为什么要暴露它：摘要行「正在查新版本…」与「一键更新」按钮的显隐都由这同一个标志驱动
    /// （见 <c>RenderPlugins</c>：`bool hasUpdates = UpdatableCount() &gt; 0;` 与 <c>_updatesChecking</c>），
    /// 而检查结果是异步到达的 —— 报告刚落定、重渲染还没跑完时去读按钮显隐，就会读到上一帧的旧值，
    /// 断言于是偶发变红（自检里那条「一键更新只在有可更新插件时显示」就是这么飘的，与功能无关）。
    /// 有了它，断言前就能真的等到落定，而不是靠 sleep 猜时间。
    /// </summary>
    internal bool UpdatesCheckingForTest() => _updatesChecking;

    /// <summary>获取包名到 loader id 的映射（写入 disabled 时需要 id）。</summary>
    private async Task LoadLoaderIdsAsync()
    {
        // 2.0.0：loader id 只能经 dsh CLI 的 --dump-config 读，而 CLI 拒绝 desktop profile ⇒ 只在 Web 下跑。
        //   结果写进 _loaderIds 贴到 _plugins 上，桌面版目标下 _plugins 是桌面版的表，不能贴 Web 的 id。
        if (_ctx.IsDesktop) { _loaderIdsLoaded = true; return; }
        try
        {
            // 取 id 必须用当前版本（不是 @latest），并且要显式指定工作目录与超时：
            // 本机实测在主目录下执行可用（741 行、映射齐全），换目录就可能失败，即失败即静默失效（现场根因）。
            string spec = VersionMemory.Spec;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string dumpArgs = $"--yes @deepseek-ai/dsh@{spec} --profile web --dump-config";

            var (ok, output) = await RunCommandAsync("npx", dumpArgs, home, timeoutMs: 180000);
            bool haveIds = HasLoaderIds(ok, output);

            // ① 识别「清单已登记、机器上未安装」这一残局：它会导致 dump 命令整体失败
            //    （退出码 1、stdout 为空、stderr 输出 cannot resolve profile bundle "包名"），
            //    此时无法读取任何 id，即界面退化为"所有插件都无法禁用"（现场根因）。
            string unresolved = "";
            if (!haveIds)
            {
                LogDumpFailure("读取插件标识失败", spec, home, output);
                unresolved = ParseUnresolvedBundleFrom(output);
            }

            if (unresolved.Length > 0)
            {
                // ② 自愈一次（顺序固定、只试一次）：按 dsh 自己的提示把清单里的插件补齐。
                //    超时给足 15 分钟：这一步是真的在装包，可能很慢。
                // ★ 缺 Git 闸门（唯一入口）：这条自愈是**按清单整份 install**，而这个缺的包在清单里
                //   声明的正是 git 来源 ⇒ 本机没有 git 时就必然要调系统的 git（现场表现是一句英文
                //   spawn git）。拦下即不跑命令、如实说明缺什么；下面的第 ③ 步照旧执行 ——
                //   补不上就照旧降级到缓存兜底并如实提示，绝不假装已经修好。
                if (BlockedForMissingGit(unresolved, PluginManager.DepSpec(unresolved, null), "自动补装"))
                {
                    AddWebEvent(GitMissingEventText(unresolved), EventKind.Bad);
                }
                else
                {
                    AddWebEvent($"插件清单中登记了 {unresolved}，但本机未安装；正在自动重新安装…", EventKind.Warn);
                    var (okInstall, outInstall) = await RunCommandAsync("npx",
                        PluginManager.BuildInstallAllArgs(), home, timeoutMs: 900000, relaxSupplyChainPolicy: true);
                    LogDumpFailure(okInstall ? "自动补装已完成（输出留痕）" : "自动补装失败", spec, home, outInstall);
                }

                // ③ 重跑一次 dump：成功则回到正常流程（记一条 Good 事件）；失败则不再重试，走缓存兜底
                var (okAgain, outAgain) = await RunCommandAsync("npx", dumpArgs, home, timeoutMs: 180000);
                haveIds = HasLoaderIds(okAgain, outAgain);
                if (haveIds)
                {
                    ok = true;
                    output = outAgain;
                    AddWebEvent($"重新安装后已能读取插件标识（{unresolved} 已安装）", EventKind.Good);
                }
                else
                {
                    LogDumpFailure("补装后重读插件标识仍失败", spec, home, outAgain);
                    // 若补装后仍缺少其它包（清单中缺失的不止一个），按最新识别出的包名向用户报告
                    string againMiss = ParseUnresolvedBundleFrom(outAgain);
                    if (againMiss.Length > 0) unresolved = againMiss;
                    AddWebEvent($"仍无法读取插件标识（清单中的 {unresolved}）；本次不再重试", EventKind.Warn);
                }
            }
            else if (!haveIds)
            {
                // 不是"清单里有、磁盘上没有"那种崩法，即保留原有的一次 @latest 回退
                // （现场有过版本说明符失灵的情形；与本条自愈互不干扰）
                var (ok2, output2) = await RunCommandAsync("npx",
                    "--yes @deepseek-ai/dsh@latest --profile web --dump-config", home, timeoutMs: 180000);
                if (HasLoaderIds(ok2, output2)) { ok = true; output = output2; spec += "（回退 latest）"; }
                else LogDumpFailure("回退 latest 仍失败", "latest", home, output2);
            }

            // ④ 用 dump 还是用缓存：判定抽成纯函数（自检盯着这条，不许回归）
            var (ids, fromCache, byNameCount) = PluginManager.ResolveLoaderIds(ok, output, PluginManager.LoadLoaderIdCache());

            // ④′ 「哪些插件此刻真的被禁用」也在同一次 dump 输出里（每个条目带 name:，
            //     被禁用的带 disabled: true），即一次解析出两个集合，不必再跑第二条命令。
            //     haveIds=false（dump 跑失败 / 输出不是引擎视图），即返回 null，即降级到 patch 记录。
            //     这一步是本轮修的那个 bug 的关键：网页/插件市场那侧用的是它自己的开关、
            //     不写 cordis.patch.yml，所以只看 patch 就会出现"网页已启用、壳里还显示禁用"。
            var engineDisabled = PluginManager.ParseDisabledIds(haveIds ? output : null);
            bool engineView = engineDisabled != null;
            var patchDisabled = PluginManager.PatchDisabledIds(null);

            if (fromCache)
            {
                // 都失败，即用上次成功时的缓存顶着（并在界面说明），绝不静默变成"全都禁用不了"
                _loaderIds = ids;
                BackfillLoaderIds();
                _loaderIdsLoaded = true;
                PluginManager.NoteUnresolvedBundle(unresolved, ids.Count);   // 让「禁用」的弹窗能说出是哪个包
                // 拿不到引擎视图，即保留原有的 patch 记录口径（降级），并在事件栏如实注明可能与引擎不一致
                PluginManager.ApplyDisabledFlagsFromEngine(_plugins, engineDisabled, patchDisabled);
                RenderPlugins();
                AddWebEvent((unresolved.Length > 0
                    ? $"插件清单中登记了 {unresolved}，但本机未安装；已沿用上次缓存的 {ids.Count} 条映射记录"
                    : $"读取插件标识失败；已沿用上次缓存的 {ids.Count} 条映射记录（禁用/启用仍可用）")
                    + "；" + PluginManager.DisabledFallbackNote(engineView),
                    EventKind.Warn);
                return;
            }

            if (ids.Count == 0)
            {
                PluginManager.NoteUnresolvedBundle(unresolved);
                AddWebEvent(unresolved.Length > 0
                    ? $"插件清单中登记了 {unresolved}，但本机未安装；暂时无法读取插件标识，无法禁用该插件（可在「寻找插件」中重新安装后再试）"
                    : "读取插件标识失败，暂时无法禁用/启用插件：请点「刷新」重试（详情见日志）",
                    EventKind.Bad);
                return;
            }

            _loaderIds = ids;
            // 读取完整，即上一次的缺包提示作废（包名与"使用了几条缓存作为兜底"两个字段一并清空）。
            // 只清一半会让下一次的禁用弹窗拿旧包名说话（现场：dump 退出码 0 已读全，弹窗还在报缺包）。
            PluginManager.ClearUnresolvedBundle();
            Logger.Log($"加载器标识：{ids.Count} 个（其中按 name 权威映射 {byNameCount} 个）");
            PluginManager.SaveLoaderIdCache(ids);
            Logger.Log($"已读取 {ids.Count} 个加载器标识（版本 {spec}）");
            _loaderIdsLoaded = true;

            // 顺序很重要：① 先把真实 loader id 贴到每个插件上 ② 再修历史坏记录
            // ③ 最后按修好的配置重算「是否已禁用」—— 徽章必须以引擎的实际状态为准，不是按钮点一下就算数。
            BackfillLoaderIds();

            // 对账要在"修历史坏记录"之前取：RepairPackageNameRecords 会把用包名写的记录改写成
            // loader id（内容没变、写法变了），拿改写后的 patch 去比会把这次改写误报成"引擎与本地不一致"。
            //
            // 只对账我们管的插件（profile 清单 dependencies 里登记的那些，见
            //   PluginManager.ManagedPluginAliases）：引擎基座自己禁用的内部条目
            //   （hmr / compaction-basic / command-compact / plan-mode / tool-bash / tool-fs /
            //    mnemon-strategy-* …）此前均被计为"引擎独有"漂移，即事件栏每次刷新都占满内部标识。
            //   清单无法读取，即白名单为空集，即本轮不执行任何比对（不使用兜底数据，避免产生误导信息）。
            var managed = PluginManager.ManagedPluginAliases(_plugins);
            var drift = managed.Count > 0
                ? PluginManager.CompareEngineToPatch(engineDisabled, patchDisabled, managed)
                : PluginManager.CompareEngineToPatch(null, null);

            int repaired = await Task.Run(() => PluginManager.RepairPackageNameRecords(_plugins));
            if (repaired > 0)
                AddWebEvent($"已修正 {repaired} 条无效的禁用记录（原以包名书写，引擎无法识别）", EventKind.Warn);

            // DSH 自己会说"哪个条目认不出"（patch: entry X not found），即直接把无效条目清掉，零猜测
            int dropped = await Task.Run(() => PluginManager.DropMissingEntries(PluginManager.ParseMissingPatchEntries(output)));
            if (dropped > 0)
                AddWebEvent($"已清理 {dropped} 条引擎无法识别的补丁条目（此前已写入但未生效）", EventKind.Warn);

            // ③′ 「是否已禁用」以引擎自己的视图为唯一事实来源（拿不到才退回 patch 记录）；
            //     会把标记重设一遍 —— 既设 true 也设回 false，这正是修掉"网页启用了、壳还显示禁用"的那一下。
            bool byEngine = PluginManager.ApplyDisabledFlagsFromEngine(_plugins, engineDisabled, patchDisabled);
            RenderPlugins();
            if (!byEngine)
                AddWebEvent(PluginManager.DisabledFallbackNote(false), EventKind.Warn);
            else if (drift.Drifted)
            {
                // 事件栏只报大概结果（灰色 Info 档：普通提示，不用警告黄/红），不列名字；
                // 哪几个、各是什么方向走日志落盘留证（Logger.Log 是空实现，必须走 NoteDiagnosis）。
                Logger.NoteDiagnosis($"插件状态漂移已按引擎同步（{drift.AdjustedCount} 项）："
                    + PluginManager.DriftDetailText(drift));
                string driftNote = PluginManager.DriftEventText(drift.AdjustedCount);
                if (driftNote.Length > 0) AddWebEvent(driftNote, EventKind.Info);
            }
        }
        catch (Exception ex) { Logger.LogError("LoadLoaderIdsAsync", ex); }
    }

    /// <summary>这次 dump 算不算"读到了标识"（跑通 + 输出里确实有 id 行）。</summary>
    private static bool HasLoaderIds(bool ok, string? output)
        => ok && (output ?? "").IndexOf("- id:", StringComparison.Ordinal) >= 0;

    /// <summary>
    /// 从命令返回文本里认出"清单里有、磁盘上没有"的包名：先只看 stderr 那段（原因就在那儿），
    /// 分不出两段时（例如超时）再整段找一次。
    /// </summary>
    private static string ParseUnresolvedBundleFrom(string? combined)
    {
        var (so, se, split) = SplitCommandStreams(combined);
        string hit = PluginManager.ParseUnresolvedBundle(split ? se : so);
        return hit.Length > 0 ? hit : PluginManager.ParseUnresolvedBundle(combined);
    }

    /// <summary>
    /// 把 RunCommandAsync 的返回文本切成 stdout / stderr 两段。
    /// 失败时它给的是合并流：stdout + 「错误输出：」+ stderr + 退出码（见 RunCommandAsync）；
    /// 超时那条没有分隔标记，即 Split=false，调用方按"整段"记，绝不假装 stderr 是空的。
    /// </summary>
    private static (string Stdout, string Stderr, bool Split) SplitCommandStreams(string? combined)
    {
        string s = combined ?? "";
        const string marker = "\n\n错误输出：\n";
        int at = s.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) return (s, "", false);

        string head = s.Substring(0, at);
        string tail = s.Substring(at + marker.Length);
        int code = tail.LastIndexOf("\n\n（退出码", StringComparison.Ordinal);   // 去掉尾部那行退出码
        if (code >= 0) tail = tail.Substring(0, code);
        return (head, tail, true);
    }

    /// <summary>
    /// 取文本尾部（日志只留最后一段，不把整份 dump 灌进去）。
    /// 注：<c>LogDumpFailure</c> 已不再用它（改用 <c>Logger.TruncateCommandOutput</c> 的头尾限量，
    /// 那里只保尾、无行数上限）；下列调用点仍在用，故保留本方法不删。
    /// </summary>
    private static string Tail(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Trim();
        return s.Length > max ? "…" + s.Substring(s.Length - max) : s;
    }

    /// <summary>
    /// 把"读插件标识失败"的现场证据落下来：命令行 + 工作目录 + stdout 与 stderr 各自的尾部。
    /// 必须走 NoteDiagnosis（诊断留痕，写进异常日志、不弹窗、不当异常）——
    /// Logger.Log 按现行日志策略是空实现，只写它等于把失败原因丢掉（这正是这次要修的第 3 件事）。
    /// 只记包名/路径这类排查必需信息，不打印任何凭据。
    /// </summary>
    private static void LogDumpFailure(string what, string spec, string workDir, string? combined)
    {
        // 成功路径不留日志：「补装已完成」这类收尾同样会把整段 npx 输出抄进日志，
        // 那正是用户报告的「内容特别多」。真失败仍必须留证（自检引用的失败现场靠它）。
        if (!DumpFailureShouldPersist(what)) return;

        var (so, se, split) = SplitCommandStreams(combined);
        // 换用 Logger 的统一限量（每流 60 行 / 4000 字符，头尾各留一段）：
        // 原先的 Tail(…, 300) 只保尾、且无行数上限，dump 的几百行会整段进日志。
        string soTail = Logger.TruncateCommandOutput(so);
        string seTail = Logger.TruncateCommandOutput(se);
        string detail = split
            ? $"stdout 头尾：{(soTail.Length > 0 ? soTail : "(空)")}\n  stderr 头尾：{(seTail.Length > 0 ? seTail : "(空)")}"
            : $"输出头尾（stdout/stderr 未拆分）：{(soTail.Length > 0 ? soTail : "(空)")}";
        // Logger.Log 是空实现（写入不生效），留证只能走 NoteDiagnosis
        Logger.NoteDiagnosis($"{what}（{spec}，工作目录 {workDir}）\n  {detail}");
    }

    /// <summary>
    /// 「读插件标识」这条链路上，哪些 <paramref name="what"/> 算失败、需要落盘：
    /// 只有真失败才留证据；「自动补装已完成」「启动前补装已完成」是成功收尾，不落盘。
    /// 纯函数，便于自检直接断言。
    /// </summary>
    internal static bool DumpFailureShouldPersist(string what)
        => what is not ("自动补装已完成（输出留痕）" or "启动前补装已完成（输出留痕）");


    // ══════════ 更新的重入闸（「一键更新」⇄ 卡片上单颗「更新到 X」共用一个） ══════════
    /// <summary>
    /// 「更新」这条流水线正在跑（一键更新 / 卡片上单颗「更新到 X」共用一个闸）。
    ///
    /// <para><b>为什么两条路径必须共用一个标志</b>：它们跑的是同一条 <c>npx</c> 命令、动的是同一份
    /// <c>node_modules</c> / <c>pnpm-lock.yaml</c>。各管各的只能保证"我这一类不重入"，
    /// 挡不住"一键更新还在跑、用户又点了一张卡片上的更新"——两条 npx 并发改同一个包目录，
    /// 轻则 pnpm store 锁冲突 + 两份快照，重则插件清单被写坏。共用一个才真正互斥。</para>
    ///
    /// <para><b>为什么开头那个模态确认框挡不住</b>：它只在进入流程时挡一次；循环里每项
    /// <c>await RunCommandAsync("npx", …, 600000)</c> 最长 10 分钟，这期间 UI 完全可交互
    /// （GuardDialog 的闸门只防"弹窗叠弹窗"，不防流程重入）。</para>
    ///
    /// <para><b>为什么不复用 <c>_batchBusy</c></b>：它管的是禁用 / 启用 / 更新 / 卸载四种批量动作，
    /// 其中禁用 / 启用只写插件配置、根本不跑 pnpm——拿它当闸会把"批量禁用期间点一键更新"也一并拒掉，
    /// 属于无谓误伤。卸载有自己的 <c>_uninstalling</c>（那是"可中止"的流程，语义不同），也不合并。
    /// <b>（本轮补充）</b>批量里那两种真跑命令的动作（批量更新 / 批量卸载）改由
    /// <see cref="_pluginWriteBusy"/> 占闸，两个入口互查，即三条更新路径与那两种批量动作真正互斥，
    /// 而批量禁用 / 启用照旧不占闸、不会被误拒。</para>
    /// </summary>
    private bool _updatingBusy;

    /// <summary>
    /// <b>「插件正在变动中」的判据，全项目只此一份</b>（纯函数：不读字段、不碰 UI、无副作用，自检可直接断言）。
    ///
    /// <para>四个入参就是本项目里全部<b>会跑命令、会改依赖图</b>的忙标志，由调用方在 UI 线程上现读现传：
    /// <c>pluginWrite</c> = <see cref="_pluginWriteBusy"/>（批量更新 / 批量卸载 / 市场安装 / 单颗卸载 / 回滚重装）、
    /// <c>updating</c> = <see cref="_updatingBusy"/>（一键更新 / 单颗更新 / 重新安装）、
    /// <c>marketBusy</c> / <c>installing</c>（市场安装）。</para>
    ///
    /// <para><b>为什么不做成无参实例方法直接读字段</b>：那样它就不再是纯函数，无法在自检里拿四个布尔量
    /// 穷举断言（真值表 16 种）；而"退出要不要拦一下"这种事恰恰是最不能猜的——判据写成纯函数，
    /// 才谈得上"必须能自检"。</para>
    ///
    /// <para><b>为什么是"或"而不是"与"</b>：这四个标志任意一个为真，就意味着有一轮插件操作正跑在半路，
    /// 此刻退出都会留下一半没做完的现场。所以任一个为真即算"变动中"。</para>
    ///
    /// <para><b>⚠️ 为什么 <c>_batchBusy</c> 不在判据里</b>（2026-09-20 复核）：它<b>一个标志盖住批量四种动作</b>
    /// （禁用 / 启用 / 更新 / 卸载），其中 <b>批量禁用 / 批量启用只写一次插件配置、一条命令都不跑</b>
    /// ——那种时刻退出不存在"跑了一半"的中间态，用 <c>_batchBusy</c> 当判据会让"禁用两个插件时点退出"
    /// 也弹"可能只完成了一半"，<b>文案说的不是事实</b>。而真会留半截的两条批量动作
    /// （更新 / 卸载）本身在入口处<b>成对占着 <see cref="_pluginWriteBusy"/></b>
    /// （<c>MainWindow.Batch.cs</c>：<c>_batchBusy = true;</c> 紧接着 <c>BeginPluginWriteState();</c>，
    /// 收尾为 <c>_batchBusy = false;</c> + <c>EndPluginWriteState();</c>）⇒ <b>去掉 batchBusy 不漏任何一条路径</b>。
    /// 这与写闸 <see cref="PassPluginWriteGate"/> 的口径本来就是同一个判断："只写配置的批量动作不算变动中"
    /// （见 <see cref="_pluginWriteBusy"/> 的注释：禁用 / 启用一个字节都不碰写闸）。</para>
    ///
    /// <para>⚠️ 它只回答"此刻忙不忙"，<b>不决定要不要拦死</b>：调用方（退出拦截）拿到 true 只弹一个确认框，
    /// 用户点「确定」照样退得出去——本程序刚因为"锁窗"被批评过，判据绝不能顺手变成闸门。</para>
    /// </summary>
    internal static bool PluginWorkInProgressFor(
        bool pluginWrite, bool updating, bool marketBusy, bool installing)
        => pluginWrite || updating || marketBusy || installing;

    /// <summary>
    /// <b>「会改插件依赖图」这件事的写闸</b>：批量更新 / 批量卸载整轮占着它
    /// （与 <see cref="_updatingBusy"/> 并列，语义分开、互不替代）。
    ///
    /// <para><b>为什么必须再开一个</b>：批量更新与批量卸载和「一键更新 / 单颗更新 / 重新安装」跑的
    /// 是同一类命令、动的是同一份 <c>node_modules</c> / <c>pnpm-lock.yaml</c>，原先却各管各的
    /// （那三条看 <see cref="_updatingBusy"/>、批量看 <c>_batchBusy</c>）-> 批量更新跑着的时候
    /// 还能点「一键更新」，两条命令并发改同一个包目录。</para>
    ///
    /// <para><b>为什么不直接把 <c>_batchBusy</c> 拿来当闸</b>：它管四种批量动作，其中
    /// <b>批量禁用 / 批量启用根本不跑命令</b>（只写插件配置）—— 拿它当闸会把"批量禁用期间点一键更新"
    /// 也一并拒掉，属于无谓误伤。所以这里只让<b>跑命令</b>的批量动作（更新 / 卸载）占闸，
    /// 禁用 / 启用一个字节都不碰它。</para>
    ///
    /// <para><b>为什么不干脆把它和 <see cref="_updatingBusy"/> 合成一个</b>：两者都还要当"重入闸"
    /// 单独用（更新那条流水线要单独判、批量那四种要共用 <c>_batchBusy</c>），合并会让
    /// "谁占着闸"这件事从标志上读不出来。这里走的是<b>两个标志、入口互查</b>：
    /// 本闸的入口看 <c>_updatingBusy</c>，更新的入口看本闸（见 <see cref="PassPluginWriteGate"/>
    /// 与 <see cref="PassUpdateGate"/>）。</para>
    ///
    /// <para>它与 <c>_batchBusy</c> 的<b>生命周期刻意不完全重合</b>：<c>_batchBusy</c> 从确认框之后
    /// 一直压到整轮收尾（连收尾的弹窗、刷新都算在内），本闸则在确认框之前就查、之后立刻落
    /// —— 查与落之间没有任何 <c>await</c>，中间那几条同步语句插不进第二个动作
    /// （按钮事件都在 UI 线程上排队）。</para>
    /// </summary>
    private bool _pluginWriteBusy;

    /// <summary>重入被拒时的统一提示（两个入口同一句；不出现命令写法）。</summary>
    private const string UpdateBusyMessage = "已经有一轮插件更新在进行中，请等它跑完再试。";

    /// <summary>
    /// 批量更新 / 批量卸载被拒时的提示（同样不出现命令写法）。
    /// 与 <see cref="UpdateBusyMessage"/> 分开一句：这两条路径动的是<b>一批</b>插件、还会动插件清单，
    /// 说成"有一轮插件更新在进行中"不准确（批量卸载时尤其）。
    /// </summary>
    private const string PluginWriteBusyMessage = "已经有一批插件改动在进行中，请等它跑完再试。";
    /// <summary>更新期间被压灰的那颗「一键更新」按钮（收尾恢复；只记不写死）。</summary>
    private Border? _updateAllBtn;
    /// <summary>那颗按钮的原样：底色、提示、标签文字色（收尾照原样还原）。</summary>
    private Brush? _updateAllBtnFace;
    private object? _updateAllBtnTip;
    private Brush? _updateAllBtnTextFace;

    // ══════════ 2.4.3 单插件更新与一键更新的「停止更新 / 取消」控制 ══════════
    private PluginManager.Plugin? _updatingSinglePlugin;
    private Button? _updateBtn;
    private Brush? _updateBtnFace;
    private string _updateBtnLabel = "";
    private object? _updateBtnTip;
    private volatile bool _updateStopRequested;
    private bool _updatingAll;
    private volatile bool _updateAllStopRequested;

    private bool IsUpdatingThis(PluginManager.Plugin p)
        => _updatingSinglePlugin != null && ReferenceEquals(_updatingSinglePlugin, p);

    private bool ConsumeUpdateStopRequest()
    {
        bool v = _updateStopRequested;
        _updateStopRequested = false;
        return v;
    }

    private void AdoptUpdateButton(Button btn, PluginManager.Plugin p)
    {
        bool alreadyAdopted = ReferenceEquals(_updateBtn, btn);
        _updatingSinglePlugin = p;
        _updateBtn = btn;
        try
        {
            if (!alreadyAdopted)
            {
                _updateBtnFace = btn.Background;
                _updateBtnLabel = btn.Content?.ToString() ?? "更新";
                _updateBtnTip = btn.ToolTip;
            }
            btn.Content = "停止更新";
            btn.ToolTip = $"正在更新「{p.Name}」。点这里可立即中止本次更新。";
            ApplyStopFace(btn);
        }
        catch (Exception ex) { Logger.LogError("AdoptUpdateButton", ex); }
    }

    private void EndUpdateButtonState()
    {
        _updatingSinglePlugin = null;
        _updateStopRequested = false;
        var btn = _updateBtn;
        _updateBtn = null;
        var face = _updateBtnFace;
        _updateBtnFace = null;
        string label = _updateBtnLabel;
        _updateBtnLabel = "";
        object? tip = _updateBtnTip;
        _updateBtnTip = null;
        try
        {
            if (btn != null)
            {
                if (label.Length > 0) btn.Content = label;
                btn.ToolTip = tip;
                if (face != null) ApplyButtonFace(btn, face);
            }
        }
        catch (Exception ex) { Logger.LogError("EndUpdateButtonState", ex); }
    }

    /// <summary>页脚「取消」按钮统一停掉当前正在执行的可中止插件命令。</summary>
    internal bool RequestStopActivePluginCommand()
    {
        if (_uninstalling) _uninstallStopRequested = true;
        if (_updatingSinglePlugin != null) _updateStopRequested = true;
        if (_updatingAll) _updateAllStopRequested = true;
        if (_installing) _installStopRequested = true;
        bool stopped = StopRunningCommand();
        if (stopped)
            AddEvent("已按你的要求中止当前插件命令", EventKind.Warn);
        return stopped;
    }

    internal void AdoptUpdateButtonForTest(Button btn, PluginManager.Plugin p) => AdoptUpdateButton(btn, p);
    internal void EndUpdateButtonStateForTest() => EndUpdateButtonState();
    internal bool IsUpdatingSinglePluginForTest(PluginManager.Plugin p) => IsUpdatingThis(p);

    /// <summary>
    /// 重入闸的唯一入口：已经有更新在跑，即如实说一句"正在更新中"并返回 false（绝不静默无反应）。
    /// 三个入口（一键更新 / 卡片上单颗「更新到 X」/ 重新安装）都先过这里——判断只有这一份，
    /// 自检也断言这一段。
    ///
    /// <para><b>（本轮补）它现在是两道事实的合取</b>：① <see cref="_updatingBusy"/> —— 更新流水线
    /// 自己重入（原有行为，一字不改）；② <see cref="_pluginWriteBusy"/> —— 批量更新 / 批量卸载
    /// 正占着写闸。少了②，"批量更新跑着的时候点一键更新"就是两条命令并发改同一个包目录
    /// （跨流程的那半个缺口就是它）。两处命中的都是同一句既有文案
    /// <see cref="UpdateBusyMessage"/>：站在用户角度这两件事就是一句话。</para>
    ///
    /// <para>注意它只查不开：闸门由 <see cref="BeginUpdatingState"/> 在用户点了确认之后才落下
    /// （确认框本身是模态的、那一段不需要闸；三处都放在第一条 await 之前）。</para>
    /// </summary>
    private bool PassUpdateGate()
    {
        if (!_updatingBusy && !_pluginWriteBusy) return true;
        AddEvent(UpdateBusyMessage, EventKind.Warn);
        return false;
    }

    /// <summary>
    /// 插件写闸的唯一入口：已经有"会改依赖图"的动作在跑，即如实说一句并返回 false。
    /// 占闸的有五条：一键更新 / 单颗更新 / 重新安装（<see cref="_updatingBusy"/>）与
    /// 批量更新 / 批量卸载（<see cref="_pluginWriteBusy"/>）。
    /// 批量禁用 / 批量启用不在此列——它们只写插件配置，跟这里的任何一条都不冲突。
    /// <para>与 <see cref="PassUpdateGate"/> 一样只查不开：闸门由
    /// <see cref="BeginPluginWriteState"/> 落在批量路径"立刻要跑第一条命令"那一句。</para>
    /// </summary>
    private bool PassPluginWriteGate()
    {
        // 动依赖图之前先清一次孤儿锁：无锁与活锁都是安全 no-op，只有确证 PID 已不存在才删。
        // 位置选在这里，是因为本方法覆盖了全部"会改依赖图"的路径（单颗卸载 / 批量更新 /
        // 批量卸载 / 市场安装 / 回滚重装 / 本类的更新入口），一处即可全覆盖；且此刻本程序自己
        // 没有在跑插件命令，锁若在只可能是孤儿锁或由别处进程持有。
        PluginManager.TryClearStalePackageLock();
        if (!_pluginWriteBusy && !_updatingBusy) return true;
        AddEvent(PluginWriteBusyMessage, EventKind.Warn);
        return false;
    }

    /// <summary>
    /// 批量更新 / 批量卸载：落入"改依赖图中"（占写闸）+ 把批量弹层里那四颗动作按钮压灰。
    ///
    /// <para>照抄 <see cref="BeginUpdatingState"/> 那套的一半：只落标志、只改"看得出灰"，
    /// 收尾在 <see cref="EndPluginWriteState"/> 里照原样还原。按钮置灰复用既有的
    /// <c>UpdateBatchBar</c>（它按忙闲统一设四颗按钮的 <c>IsEnabled</c>），
    /// 所以这里不另写一套按钮外观还原——那正是重复两份状态、早晚写岔。</para>
    ///
    /// <para>与 <c>_batchBusy</c> 同一条 <c>finally</c> 收尾，即异常路径也一定复位。</para>
    /// </summary>
    private void BeginPluginWriteState()
    {
        _pluginWriteBusy = true;
        try { UpdateBatchBar(); }
        catch (Exception ex) { Logger.LogError("BeginPluginWriteState", ex); }
    }

    /// <summary>
    /// 插件写闸收尾：复位闸门 + 刷新批量条的按钮忙闲（灰的还原）。幂等。
    /// <para>批量那两条路径都把它放在原有的 finally里（与 <c>_batchBusy = false</c> 同一处）
    /// 因此循环里任何一处抛异常、或提前 return，闸门都不会永远关着。</para>
    /// </summary>
    private void EndPluginWriteState()
    {
        _pluginWriteBusy = false;
        try { UpdateBatchBar(); }
        catch (Exception ex) { Logger.LogError("EndPluginWriteState", ex); }
    }

    /// <summary>
    /// 进入「更新中」：落下重入闸 + 把「一键更新」按钮压灰（挡误点）。
    ///
    /// <para>照抄同文件「卸载」那套（<see cref="AdoptUninstallButton"/> / <see cref="EndUninstallState"/>）：
    /// 只在入口改这颗按钮的外观与提示，收尾照原样还原，别的一律不碰。</para>
    ///
    /// <para><c>MiniBtn</c> 样式没有 <c>IsEnabled</c> 触发器、底色又是写死在这一颗上的，
    /// 所以 <c>IsEnabled=false</c> 只负责"点不动"（WPF 里被禁用的元素不参与命中测试、
    /// <c>MouseLeftButtonDown</c> 自然不再触发），"看得出灰"要另外把底色换成次要灰
    /// #8E8E93（映射表里登记过，日间自动转 #6B6B70）。</para>
    ///
    /// <para>标签文字色也一并记下来还原：主题刷新那趟按"最近的不透明底色是不是强调色"决定白字留不留，
    /// 灰底期间它会把这颗的白字改成深色；收尾把底色还原成蓝之后必须连文字色一起还原，
    /// 否则会留下"蓝底深字"。</para>
    /// </summary>
    private void BeginUpdatingState()
    {
        _updatingBusy = true;
        try
        {
            var btn = UpdateAllBtn;
            if (btn == null) return;
            _updateAllBtn = btn;
            _updateAllBtnFace = btn.Background;
            _updateAllBtnTip = btn.ToolTip;
            btn.IsEnabled = false;
            btn.Background = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
            btn.ToolTip = "正在更新中，请等这一轮跑完…";
            var label = UpdateAllText;
            if (label != null) _updateAllBtnTextFace = label.Foreground;   // 只记不写
        }
        catch (Exception ex) { Logger.LogError("BeginUpdatingState", ex); }
    }

    /// <summary>
    /// 更新收尾：还原「一键更新」按钮外观 + 复位重入闸。幂等。
    /// <para>两个入口都在 <c>finally</c> 里调它，即循环里任何一处抛异常、或提前 return，
    /// 按钮都不会永远灰着、闸门也不会永远关着（异常路径同样复位）。</para>
    /// <para>没开过（用户点了「取消」/ 入口早退）时 <see cref="_updateAllBtn"/> 为空：
    /// 这时一个属性都不碰——否则会把 XAML 上的提示语清掉。</para>
    /// </summary>
    private void EndUpdatingState()
    {
        _updatingBusy = false;
        var btn = _updateAllBtn;
        _updateAllBtn = null;
        if (btn == null) return;
        try
        {
            if (_updateAllBtnFace != null) btn.Background = _updateAllBtnFace;
            btn.ToolTip = _updateAllBtnTip;
            btn.IsEnabled = true;
            var label = UpdateAllText;
            if (label != null && _updateAllBtnTextFace != null) label.Foreground = _updateAllBtnTextFace;
        }
        catch (Exception ex) { Logger.LogError("EndUpdatingState", ex); }
        finally { _updateAllBtnFace = null; _updateAllBtnTip = null; _updateAllBtnTextFace = null; }
    }

    // ── 自检钩子（只给 SelfTest 用，正常运行路径不受影响）──
    /// <summary>自检用：此刻算不算"更新进行中"（决定重入是否被拒）。</summary>
    internal bool UpdatingBusyForTest() => _updatingBusy;
    /// <summary>自检用：走真实的"进入更新中"入口——断言的是真正在跑的那段代码，不是在这里重写一遍。</summary>
    internal void BeginUpdatingStateForTest() => BeginUpdatingState();
    /// <summary>自检用：走真实的重入闸（断言"重入被拒 + 如实提示"时调它；它只查不开，不会动状态）。</summary>
    internal bool PassUpdateGateForTest() => PassUpdateGate();
    /// <summary>自检用：走真实的"更新收尾"入口（断言"异常路径也复位"时调它）。</summary>
    internal void EndUpdatingStateForTest() => EndUpdatingState();
    /// <summary>自检用：那颗「一键更新」按钮此刻可不可点（置灰 / 恢复的判据）。</summary>
    internal bool UpdateAllBtnEnabledForTest() => UpdateAllBtn?.IsEnabled ?? false;
    /// <summary>重入被拒时的统一提示（防止以后有人把它改回静默 return）。</summary>
    internal static string UpdateBusyTextForTest() => UpdateBusyMessage;

    /// <summary>自检用：此刻插件写闸算不算被占（批量更新 / 批量卸载正在改依赖图）。</summary>
    internal bool PluginWriteBusyForTest() => _pluginWriteBusy;
    /// <summary>自检用：走真实的"占住写闸"入口（断言的是真正在跑的那段代码）。</summary>
    internal void BeginPluginWriteStateForTest() => BeginPluginWriteState();
    /// <summary>自检用：走真实的写闸（只查不开，不会动状态）。</summary>
    internal bool PassPluginWriteGateForTest() => PassPluginWriteGate();
    /// <summary>自检用：走真实的写闸收尾（断言"异常路径也复位"时调它）。</summary>
    internal void EndPluginWriteStateForTest() => EndPluginWriteState();
    /// <summary>写闸被拒时的提示（同样防止被改回静默 return）。</summary>
    internal static string PluginWriteBusyTextForTest() => PluginWriteBusyMessage;

    // ══════════════ 一键更新：把所有有新版本的插件一次更新完 ══════════════
    private async void UpdateAllPlugins_Click(object sender, MouseButtonEventArgs e) => await UpdateAllPluginsAsync();

    private async Task UpdateAllPluginsAsync()
    {
        // 2.0.0：一键更新在两个目标下都可用，命令一律经 UpdateCmdFor（按 _ctx 选 npx / pnpm 链路）。
        //   开跑时把目标钉住：循环期间全局开关已被写闸挡住（见 SwitchTarget），这里再记一份做断言。
        var runTarget = _ctx.Target;

        // 重入闸（本轮修）：循环里每项最长等 10 分钟，这期间按钮与卡片都还能点——
        // 再点一次就是两条 npx 并发改同一个 node_modules / pnpm-lock.yaml。
        // 闸门只有一份（PassUpdateGate），被拒时它自己会说一句"正在更新中"，绝不静默无反应。
        if (!PassUpdateGate()) return;

        bool opOpen = false;
        try
        {
            // 「一键更新」的目标集 = 「一键更新 N 个」那个计数同一个判据（IsHardUpdatable）。
            // 刻意排除「可选升级」（具名分支 / 标签被移动）：用户要求那种情况"提示出来、由用户决定"，
            //   批量动作不得替他做主；那些插件卡片上仍有单颗「更新到最新提交」按钮，想升随时能升。
            //   （原先这里写的是裸 `HasUpdate == true`，与 UpdatableCount 只是碰巧一致；
            //     加了 Advisory 之后若不同步改，就会出现"按钮说 3 个、实际升 4 个"的错位。）
            var targets = _plugins.Where(p => IsHardUpdatable(UpdateOf(p))).ToList();
            if (targets.Count == 0)
            {
                GuardDialog.Show(
                    _updatesChecking ? "正在检查新版本，请稍后重试。" : "当前没有需要更新的插件。",
                    "一键更新", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 兼容性体检汇总：单独列出不兼容项，一键更新仍会执行（有快照兜底）
            //   2.0.0：版本按目标取（桌面版读 exe 版本，不再拿 Web 的 npx 版本评桌面版插件）。
            string current = CompatEngineVersion;
            var warn = new List<string>();
            var lines = new List<string>();
            foreach (var p in targets)
            {
                var u = UpdateOf(p)!;
                var band = PluginManager.EvaluateBand(u.NewRequirement, current);
                string mark = band switch
                {
                    PluginManager.Compat.Ok => "✅",
                    PluginManager.Compat.Partial => "🟡",
                    PluginManager.Compat.Broken => "⛔",
                    _ => "❔"
                };
                lines.Add($"  {mark} {p.Name}  {u.Installed} → {u.TargetText}");
                if (band == PluginManager.Compat.Broken) warn.Add(p.Name);
            }

            // ★ 引擎忙碌警告（状态③才弹）：压在确认框之前、闸门之后 —— 免得用户白点一次确认。
            if (!await WarnIfEngineBusyAsync()) return;
            var r = GuardDialog.Show(
                $"{_ctx.Label}：以下 {targets.Count} 个插件有新版本，一次性更新？\n\n" +
                string.Join("\n", lines) + "\n\n" +
                "✅ 完全兼容　🟡 能用但非作者优先版本　⛔ 不兼容　❔ 作者未声明\n\n" +
                (warn.Count > 0
                    ? $"注意：{string.Join("、", warn)} 声明不支持当前引擎版本，更新后可能报错（可在「快照」页回滚）。\n\n"
                    : "") +
                (_ctx.IsDesktop ? "桌面版逐个执行 pnpm，耗时较长，请耐心等待。\n" : "") +
                $"将在更新前自动保存快照；全部更新完成后需{RestartVerb}才会生效。",
                (warn.Count > 0 ? "一键更新 · 注意不兼容" : "一键更新") + " · " + _ctx.Label,
                MessageBoxButton.OKCancel,
                warn.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;

            // 用户已确认，即从这里起进入"更新中"：落下重入闸 + 把「一键更新」按钮压灰。
            //   必须在下面第一条 await（快照）之前——此后 UI 仍可交互，全靠这道闸兜住。
            BeginUpdatingState();
            _updatingAll = true;
            _updateAllStopRequested = false;

            // ① 统一创建一次快照兜底
            PluginsSummaryText.Text = $"正在给这 {targets.Count} 个插件保存快照…";
            string snapNote = await Task.Run(() => SnapshotBeforePluginBatch(targets.Count));

            // ② 逐个更新（顺序执行，进度写在汇总行 + 事件流）
            BeginOpProgress($"正在一键更新 {targets.Count} 个插件（{TargetLabel}）");
            opOpen = true;
            int okCount = 0;
            // ★ 真跑过命令、且失败的项数（本轮修）：尾注那两句（"已放宽安全检查…可能是网络…" /
            //   "详细输出已记入日志"）只对**命令真的跑过**的失败成立。缺 Git / 清理未通过 /
            //   定不出更新目标这三种都是"根本没执行命令"，拿它们去说网络或日志都是不实描述。
            int cmdFailCount = 0;
            int nonLockCmdFailCount = 0;
            var failed = new List<string>();
            bool pnpmLockSeen = false;
            bool userStoppedAll = false;
            for (int i = 0; i < targets.Count; i++)
            {
                if (_updateAllStopRequested)
                {
                    userStoppedAll = true;
                    break;
                }
                var p = targets[i];
                var u = UpdateOf(p)!;
                PluginsSummaryText.Text = $"正在更新（{i + 1}/{targets.Count}）：{p.Name} → {u.TargetText}…";
                // ★ 缺 Git 闸门（唯一入口）：这条来源要调系统的 git、而本机 PATH 里确实没有 ⇒ 不跑命令。
                //   位置压在"半截安装自愈"之前：拦下就不该再动磁盘（那一步会把残留目录清掉，清完却装不上）。
                //   与下面"定不出更新目标"那一支同款：记明原因、继续下一项，不中止整批。
                if (BlockedForMissingGit(p.Name, PluginManager.DepSpec(p.Name, TargetProfileDirOrNull), "一键更新"))
                {
                    failed.Add(GitMissingItemText(p.Name));
                    continue;
                }
                // 半截安装自愈（与单个更新同一入口）：残留态先清目录，越界/清理失败则记失败、继续下一项
                if (!EnsureNotBrokenInstall(p.Name, out string batchBrokenNote, _ctx.Target))
                {
                    failed.Add($"{p.Name}（{batchBrokenNote}）");
                    Logger.NoteDiagnosis($"一键更新 {p.Name}：半截安装清理未通过 ⇒ 跳过这一项");
                    continue;
                }
                // 2.0.0：命令一律经 UpdateCmdFor（唯一入口，按目标选 npx / pnpm 链路）：
                //   npm 则用版本号、git 源则用来源 spec，显示标签「仓库最新」这类值不可能再被拼进命令。
                if (_ctx.Target != runTarget)
                {
                    failed.Add($"{p.Name}（管理对象在更新途中被切换，已停止）");
                    break;
                }
                var cmd = UpdateCmdFor(p, u);
                if (cmd.IsEmpty)
                {
                    Logger.NoteDiagnosis($"一键更新 {p.Name}：给不出可靠的目标 ⇒ 跳过这一项");
                    failed.Add($"{p.Name}（无法确定更新目标，已跳过）");
                    continue;
                }
                string batchArgs = cmd.Args;
                // 跑命令前记下这条 git 依赖当时的提交（理由与单个更新那一处逐字相同，见 UpdatePlugin_Click）：
                //   放到判定那行去读就成了"拿跑完的锁文件跟自己比"，永远相等，即空转仍会被记成成功。
                string gitCommitBefore = PluginManager.ReadInstalledCommit(p.Name, cmd.ProfileDir);
                var (cmdOk, output) = await RunPluginCmdAsync(cmd, ensureBundle: p.Name, cancelable: true, timeoutMs: 180000,
                    expectedVersionAfter: u.Latest, stallTimeoutMs: 45000);

                if (_updateAllStopRequested && !cmdOk)
                {
                    userStoppedAll = true;
                    AddEvent($"已按你的要求停止一键更新（已中止「{p.Name}」）", EventKind.Warn);
                    break;
                }

                // 与单个更新、批量更新同一口径：成败以磁盘上的事实为准，退出码只作参考
                //   （判定纯函数见 EvaluateUpdate；git 源另按"提交有没有真的变"判，见上面 gitCommitBefore 的说明）。
                // 2.2.3 复审收口：这里原先绕过 BatchUpdateVerdict 直调 EvaluateUpdate、又漏传
                //   requirePnpmCommit ⇒ 桌面版「一键更新」仍走 Web 的宽松判据，半截提交（包已换、
                //   清单/锁文件没提交）也会被记成成功——正是本批要修的"更新后版本不变"。
                //   现在改走与批量更新同一个判定入口：桌面版四方提交判据与判定落盘日志（NoteDiagnosis）一并补齐。
                var verdict = BatchUpdateVerdict(p, u, cmdOk, output, cmd.ProfileDir, gitCommitBefore,
                    requirePnpmCommit: cmd.ProfileDir != null);
                bool ok = verdict.Succeeded;
                // 记账：只在**这一档**（ok 为真）盖"更新时间"章 —— 判据就是上面这个 ok（= verdict.Succeeded），
                //   不另立一套"成没成"的判法（本项目要求判据只留一份）。
                //   为什么是这一档：ok 已按磁盘事实合成完毕，包含"命令退出码非零、但磁盘上版本（或 git 源的提交）
                //   已经到位"那一档（即 verdict.NoteDowngraded 的虚惊一场，下面 LogUpdateFalseAlarm 记的就是它）；
                //   其余各档 ok 均为假：磁盘上确实没到目标版本（NotSatisfied）、以及版本不可比时如实回落命令退出码
                //   得到的失败。若改用 cmdOk 另判一次，那批"命令非零、其实已更新"的项就会被漏记。
                //   包名取 p.Name（= PluginManager.Scan 读清单 dependencies 时那个键，见 PluginManager.cs:759/763），
                //   与本地插件页读记账用的键（SortDataOf 传的也是 p.Name）**同一个**，不是任何显示名。
                //   时间格式照 VersionMemory.Now()（yyyy-MM-dd HH:mm）的写法直接给出：它就是记账模块写入的格式，
                //   而那个方法是 private，不去改 VersionMemory。
                if (ok)
                    PluginTimes.StampUpdated(p.Name, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                AddEvent(ok ? $"插件已更新：{p.Name} → {u.TargetText}"
                            : $"插件更新失败：{p.Name} · " +
                              (PluginManager.LooksLikePnpmFileLock(output)
                                  ? PluginManager.PnpmFileLockRetryHint
                                  : PluginManager.SupplyChainRelaxNote),
                    ok ? EventKind.Good : EventKind.Bad);
                Logger.Log($"一键更新 {p.Name} {u.Installed}→{u.Latest}: 命令={cmdOk} "
                         + $"磁盘判定={verdict.Check} 判成功={ok}（{verdict.Note}）\n{output}");
                // 这里不返回命令文本（RunCommandAsync 只回合并后的一段），但拆不出 stderr 也要留一条证据
                if (ok && !cmdOk) LogUpdateFalseAlarm(p.Name, u.Latest, output, verdict.Note);
                if (ok) { okCount++; _pluginUpdates.Remove(p.Name); }
                else
                {
                    // 失败项的**原始命令输出不上界面**（弹窗里只列包名，尾注一句"详细输出已记入日志"）：
                    //   常规失败（退出码非零）由命令层 NoteCommandResult 落盘（MainWindow.xaml.cs），
                    //   这里补一条同款诊断，兜住"命令超时 / 退出码 0 但磁盘上没变动"这类命令层不落盘的失败。
                    LogPluginCmdFailure($"一键更新失败 {p.Name}", cmd.Exe, batchArgs, output);
                    failed.Add(p.Name);
                    if (PluginManager.LooksLikePnpmFileLock(output)) pnpmLockSeen = true;
                    else nonLockCmdFailCount++;
                    cmdFailCount++;      // 这一项**确实跑过命令**（尾注那两句只对这类失败成立）
                }
            }

            EndOpProgress(userStoppedAll ? "一键更新已按请求停止" : (failed.Count == 0 ? "一键更新完成" : "一键更新结束"));
            opOpen = false;
            await RefreshPluginsAsync(true);

            // 升级后复查兼容性：新装上的版本可能声明不支持当前引擎，这时给出回滚策略
            var afterRisk = new List<string>();
            foreach (var p in targets)
            {
                try
                {
                    var band = PluginManager.EvaluateBand(p.Requirement, current);
                    if (band == PluginManager.Compat.Broken)
                        afterRisk.Add($"⛔ {p.Name}（要求 {p.Requirement}）");
                    else if (band == PluginManager.Compat.Partial)
                        afterRisk.Add($"🟡 {p.Name}（面向 {p.Requirement}）");
                }
                catch { }
            }

            string rollbackPlan = afterRisk.Count > 0
                ? "\n\n⚠ 有 " + afterRisk.Count + " 个插件与当前引擎版本（" + current + "）不完全匹配：\n" +
                  Shorten(string.Join("\n", afterRisk), 500) + "\n\n" +
                  "回滚策略：\n" +
                  $"1) 先{RestartVerb}使用一段时间，多数情况下可正常使用；\n" +
                  "2) 若出现报错，去「快照」页选中那份「一键更新 " + targets.Count + " 个插件前」的快照，点一键回滚即可全部还原；\n" +
                  "3) 只需退回个别插件时，在它卡片上点「卸载」再装回旧版本。"
                : "";

            if (userStoppedAll)
            {
                GuardDialog.Show(
                    $"已按你的要求停止一键更新。\n\n已完成 {okCount} 个，未更新的插件保持原样。\n\n" +
                    snapNote +
                    (okCount > 0 ? $"\n\n已更新的部分{NeedRestartPhrase}。" : "") +
                    rollbackPlan,
                    "一键更新已停止",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else
            {
                GuardDialog.Show(
                    (failed.Count == 0
                        ? $"✅ {okCount} 个插件全部更新完成。"
                        : $"更新完成：成功 {okCount} 个，失败 {failed.Count} 个。\n\n失败：\n" + Shorten(string.Join("\n", failed), 600)) +
                    "\n\n" + snapNote + "\n\n" +
                    (failed.Count > 0 && pnpmLockSeen ? PluginManager.PnpmFileLockRetryHint + "\n\n" : "") +
                    (failed.Count > 0 && nonLockCmdFailCount > 0 ? PluginManager.SupplyChainRelaxHint + "\n\n" : "") +
                    (okCount > 0 ? NeedRestartPhrase + "。" : "可用「快照」页回滚到更新前的状态。") +
                    (failed.Count > 0
                        ? "\n\n" + (cmdFailCount > 0
                            ? LogPromise("详细输出已记入日志，可在「日志」页查看。")
                            : LogPromise("本次失败的原因已记入日志，可在「日志」页查看。"))
                        : "") +
                    rollbackPlan,
                    afterRisk.Count > 0 ? "一键更新完成 · 建议留意" : (failed.Count == 0 ? "一键更新完成" : "一键更新（部分失败）"),
                    MessageBoxButton.OK,
                    afterRisk.Count > 0 || failed.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }

            if (afterRisk.Count > 0)
                AddEvent($"更新后 {afterRisk.Count} 个插件与当前引擎不完全匹配，可按提示回滚", EventKind.Warn);

            if (okCount > 0) await OfferRestartAsync($"更新 {okCount} 个插件");
        }
        catch (Exception ex)
        {
            Logger.LogError("UpdateAllPluginsAsync", ex);
            AddEvent("一键更新过程中出错，已中止本次更新；可查看「日志」页了解原因。"
                + $"如需恢复更新前的状态，可{RestartVerb}后重试，或在「快照」页选取更新前的那份快照回滚",
                EventKind.Bad);
            GuardDialog.Show("一键更新过程中出现错误，已中止本次更新。\n\n"
                + LogPromise("详细原因已记入日志，可在「日志」页查看。"), "一键更新",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        // 异常路径也复位（与批量动作同一个范式）：中途抛出时按钮不该永远灰着、闸门也不该永远关着
        finally
        {
            EndOpProgressIfOpen(opOpen, "一键更新中断");
            _updatingAll = false;
            _updateAllStopRequested = false;
            EndUpdatingState();
        }
    }

    /// <summary>批量更新前创建一次快照（复用单插件流程，标签注明插件数量，会出现在「快照」页）。</summary>
    private static string SnapshotBeforePluginBatch(int count)
        => SnapshotBeforePluginChange($"DSHGuard：一键更新 {count} 个插件前", SnapshotPolicy.KindFor(GuardAction.UpdatePlugin));

    // ══════════════ 耗时操作的百分比进度 ══════════════
    // 插件安装/卸载/更新可能跑几分钟（要联网拉包），没有进度会让人以为卡死（现场已反馈）。
    // 这里用时间驱动的平滑百分比：起步 5%，按时间爬到 90%，真正结束再补 100%。
    private System.Windows.Threading.DispatcherTimer? _opProgressTimer;
    private DateTime _opProgressStart;

    /// <summary>
    /// 耗时操作的百分比：起步 5%，按秒线性爬升（每秒约 +1.4%，肉眼可见地跳），90% 封顶，
    /// 真正结束时由 EndOpProgress 补到 100%。纯函数，自检可断言"确实一直在变"。
    /// </summary>
    internal static double OpProgressPercent(double seconds)
    {
        if (seconds < 0 || double.IsNaN(seconds)) seconds = 0;
        return Math.Min(90.0, 5.0 + seconds * 1.4);
    }
    private void BeginOpProgress(string label)
    {
        try
        {
            _opProgressStart = DateTime.Now;
            _opProgressTimer?.Stop();
            _opProgressTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(400)
            };
            _opProgressTimer.Tick += (_, _) =>
            {
                double sec = (DateTime.Now - _opProgressStart).TotalSeconds;
                double pct = OpProgressPercent(sec);
                SetProgress($"{label}（{pct:0}%）", pct);
            };
            _progressHideTimer?.Stop();     // 新任务开始：取消上一条的待退场
            _progressHideTimer = null;
            _opProgressTimer.Start();
            SetProgress($"{label}（5%）", 5);
        }
        catch (Exception ex) { Logger.LogError("BeginOpProgress", ex); }
    }

    /// <summary>
    /// 收尾：停表、如实报最终文案、4 秒后自动收起。
    /// <para>
    /// <b>本身不幂等</b>（重复调用不会抛异常，但会把上一次的成败文案覆盖掉），
    /// 所以"异常路径兜底"一律走 <see cref="EndOpProgressIfOpen"/> —— 它只在表还开着时收尾，
    /// 保证正常路径报过的文案不会被 <c>finally</c> 补的话盖掉。
    /// </para>
    /// </summary>
    private void EndOpProgress(string doneText)
    {
        try
        {
            _opProgressTimer?.Stop();
            _opProgressTimer = null;
            SetProgress($"{doneText}（100%）", 100);
            ScheduleProgressHide();
        }
        catch { }
    }

    /// <summary>
    /// 插件操作的异常/提前退出收尾：只有"这张表确实是我开的、而且现在还开着"才补一句如实的
    /// "中断"文案。<paramref name="owned"/> 由调用方在 <see cref="BeginOpProgress"/> 之后置为 true
    /// ——<b>不能只看表开着</b>：这些方法体里夹着确认框/早退 return，别处（启动前体检、批量更新）
    /// 的进度表可能正好开着，只看表就会把别人的进度条误收掉。
    /// <c>_opProgressTimer != null</c> 则负责"正常路径已经收过表了"这一半，即两条一与，天然只放行一次。
    /// 更新 / 重新安装两条路径共用这一个入口，自检也调它 —— 断言的是真正在跑的那段代码，不是抄一份。
    /// （市场安装那一处挂在它自己的收尾入口 <c>EndInstallState</c> 上，判断方式与这里同款。）
    /// </summary>
    private void EndOpProgressIfOpen(bool owned, string abortedText)
    {
        if (owned && _opProgressTimer != null) EndOpProgress(abortedText);
    }

    // ── 自检钩子（只给 SelfTest 用，正常运行路径不受影响）──
    /// <summary>自检用：进度表此刻是否开着（<c>BeginOpProgress</c> 之后、<c>EndOpProgress</c> 之前为 true）。</summary>
    internal bool OpProgressOpenForTest() => _opProgressTimer != null;
    /// <summary>自检用：手动开一次进度表（模拟"插件操作跑到一半"）。</summary>
    internal void BeginOpProgressForTest(string label) => BeginOpProgress(label);
    /// <summary>
    /// 自检用：走真实的异常收尾入口 <see cref="EndOpProgressIfOpen"/>。
    /// 断言"异常路径也一定收尾"时调它 —— 测的是产品代码本身，不是在这里重写一遍判断。
    /// </summary>
    internal void EndOpProgressIfOpenForTest(bool owned, string abortedText) => EndOpProgressIfOpen(owned, abortedText);
    /// <summary>自检用：底部进度文案（进度条收起时为空串）。</summary>
    internal string ProgressTextForTest() => ProgressText?.Text ?? "";

    // 做完就停着不走的进度条会一直挂在底部（现场：引擎都开半天了还写着"正在打开浏览器…"）
    // 即结束 4 秒后自动收起；新任务开始会先取消这条待退场，免得刚开新任务就被清屏。
    private System.Windows.Threading.DispatcherTimer? _progressHideTimer;

    private void ScheduleProgressHide(int delayMs = 4000)
    {
        try
        {
            _progressHideTimer?.Stop();
            _progressHideTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(delayMs)
            };
            _progressHideTimer.Tick += (_, _) =>
            {
                _progressHideTimer?.Stop();
                _progressHideTimer = null;
                SetProgress("", null);      // percent=null 则收起提示与进度条
            };
            _progressHideTimer.Start();
        }
        catch (Exception ex) { Logger.LogError("ScheduleProgressHide", ex); }
    }

    // ══════════ 启动前的「清单体检」：清单里有、盘上没有的包必须先补上再拉引擎 ══════════
    //
    // 【现场 bug】冷启动时引擎先崩、用户先看到失败弹窗，两分钟后才自愈。诊断包原文（1.3.36 自导出）：
    //   引擎状态: 未运行
    //   最近一次启动的引擎输出尾部:
    //     Error: dsh: cannot resolve profile bundle "@furongjun1999/dsh-memory" from the dsh
    //     installation or …\profiles\web; run 'dsh plugin --profile web install' if its dependency is not installed
    // 随后 12:03:06 有一条命令成功：
    //   … plugin --profile web add @furongjun1999/dsh-memory@0.4.7 …，退出码=0
    // 即自愈逻辑本身是好的，只是它挂在「打开插件页 -> 取 loader id」那条流程里（LoadLoaderIdsAsync），
    //   用户不点插件页就永远不跑。这里把它提前到拉起引擎之前。

    /// <summary>本次启动前体检发现的「清单里有、盘上没有」的包名（空 = 没发现）。供启动失败文案与自检读。</summary>
    private IReadOnlyList<string> _preflightMissing = Array.Empty<string>();

    /// <summary>自检用：体检发现的缺包名单。</summary>
    internal IReadOnlyList<string> PreflightMissingForTest() => _preflightMissing;

    /// <summary>
    /// 纯读取：清单体检（不联网、不写盘）。真源不可读时不误判成"缺包"
    /// （判定逻辑在 <see cref="PluginManager.FindMissingFromManifest"/>，那边有自检）。
    /// </summary>
    private static PluginManager.ManifestCheck CheckManifest()
        => PluginManager.FindMissingFromManifest(PluginManager.WebProfileDir);

    /// <summary>
    /// 启动前的清单体检 + 一次自愈补装（只补装，绝不删改用户的 package.json）。
    /// 返回空串 = 体检通过（或根本无法进行体检）；返回非空 = 供启动失败文案使用的一句话原因。
    ///
    /// 补装走的是 dsh 自己提示的那条命令（BuildInstallAllArgs = `plugin --profile web install`，
    /// 不带包名 = 按清单装齐），并且必须带放开 pnpm 策略的那组环境变量
    /// （relaxSupplyChainPolicy:true，即注入 minimumReleaseAge=0 / trust-lockfile，
    /// 否则包龄与锁文件策略会把它拦下来，见 PluginManager.PolicyOverride 的现场记录）。
    /// 超时给足 15 分钟，与既有的那条自愈命令同一档。
    /// </summary>
    private async Task<string> PreflightManifestAsync()
    {
        _preflightMissing = Array.Empty<string>();
        var mc = CheckManifest();
        if (!mc.Readable || !mc.HasMissing) return "";     // 读不成清单，即什么都不说（不误判）

        var missing = mc.Missing.ToList();
        _preflightMissing = missing;
        string names = string.Join("、", missing);
        Logger.NoteDiagnosis($"启动前清单体检：清单里登记了 {names}，但 node_modules 下未安装 ⇒ 先补装再拉引擎");

        // ★ 缺 Git 闸门（唯一入口）：这次补装是**按清单整份 install**，而缺的这几个包里若有声明为
        //   git 仓库的，本机没有 git 时就必然要调系统的 git（现场表现就是一句英文 spawn git）
        //   ⇒ 拦下即不执行命令、如实说明缺什么。判据落在"缺的那几条声明"上（比"清单里有没有 git 源"
        //   更窄：已经装好的 git 源插件不需要重新解析，不该因为它挡掉这次补装）。
        //   位置压在下面的半截清理之前：拦下就不该再动磁盘（清理会把残留目录删掉）。
        // ⚠ 写成 lambda 而不是方法组 `missing.Select(PluginManager.DepSpec)`：DepSpec 现在多了一个
        //   可选参数，方法组转换到 Func<string,string> 时类型推断会失败（CS0411，实测）。
        bool blockedByGit = PluginManager.AnyNeedsGit(missing.Select(n => PluginManager.DepSpec(n, null))) && !GitOnPath();
        if (blockedByGit)
        {
            Logger.NoteDiagnosis($"启动前补装：清单里缺的 {names} 属于代码仓库来源（git 源），"
                               + "但本机 PATH 里没有 git ⇒ 未执行安装命令");
            AddWebEvent(GitMissingEventText(names), EventKind.Bad);
        }

        // 半截安装自愈（复用 EnsureNotBrokenInstall 唯一入口）：清单判"缺"、但目录残留着（半截态）
        // 的包，直接补装必被 pnpm 的「目录已存在」拒绝 —— 先清残留再装，否则死循环复发。
        // ★ 但缺 Git 时**整段不跑**（与上面那道闸门同一条件、同一方向）：拦下的语义是"这次什么都不做"，
        //   而清理是**真删盘**（EnsureNotBrokenInstall 内部会走 PluginManager.CleanBrokenInstall
        //   删掉 node_modules\<包名>）。命令都不跑却把残留目录删了，正是上面那句"拦下就不该再动磁盘"要防的。
        //   为什么用整段 if 而不是循环里 continue：这一整段就是"未拦截路径"的步骤，与下面那句
        //   `if (!blockedByGit) AddEvent(...)` 同一种写法，一眼看得出"缺 Git 时这一步根本不参与"。
        //   跳过它也不会让状态更差：残留目录本来就是 pnpm 装不进去的死目录（Broken 态），
        //   命令本来就没跑，终态与"这一步没执行过"完全一样。
        if (!blockedByGit)
        {
            foreach (string mp in missing)
            {
                if (!EnsureNotBrokenInstall(mp, out string preNote, _ctx.Target))
                    Logger.NoteDiagnosis($"启动前补装 {mp}：半截安装清理未通过（{preNote}）");
            }
        }

        // 与插件页那条自愈同一个说法（同一个 AddEvent 口径），只是提前到了启动之前。
        // 缺 Git 时不报这句：上面已经说过真正的原因，这里再说"正在自动重新安装"与实际动作不符。
        if (!blockedByGit)
            AddWebEvent($"启动前体检：插件清单中登记了 {names}，但本机未安装；正在自动重新安装…", EventKind.Warn);

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var stillMissing = new List<string>(missing);
        bool installed = false;
        string cmdNote = "";      // 命令本身的失败原因（补不上时一起给人看）
        // ↓ 取证用四事实（供 PluginManager.PreflightEvidenceText 一次落齐，别在落盘处临时拼）：
        //   commandRan      —— 那条安装命令到底跑没跑（缺 Git 闸门时是 false：一条命令都没跑过，
        //                      不能记成"跑过但失败"，那会把没做过的动作记成做过）
        //   commandOk       —— 跑起来了的话退出码是不是 0（注意：退出码 0 ≠ 补齐了，看磁盘）
        //   recheckRan      —— 补装后那次磁盘复核到底做没做成（抛异常时是 false：
        //                      此时 stillMissing 还只是补装前的快照，不能当成"现在还缺"）
        //   recheckReadable —— 复核那次清单读不读得出（读不出 ⇒ 盘上状态判不了）
        bool commandRan = false;
        bool commandOk = false;
        bool recheckRan = false;
        bool recheckReadable = mc.Readable;
        // 缺 Git 拦下时一条命令都不会跑 ⇒ 文案不能说"正在安装"（只改这句话，进度表行为不动）
        BeginOpProgress(blockedByGit ? $"正在检查缺失的插件（{names}）" : $"正在安装缺失的插件（{names}）");
        try
        {
            // 缺 Git 时**不跑这条命令**（原因上面已落盘、也已如实告知）；其余流程一字不动：
            //   仍按磁盘事实复核一遍、仍按"未补齐"如实汇报 —— 绝不因为没跑命令就把结果说成已安装。
            //   cmdNote 带上同一条原因，好让启动失败文案里也点名 Git（用户在那里同样需要知道缺什么）。
            if (blockedByGit)
            {
                cmdNote = GitMissingNote + "。" + GitMissingNextStep + "。";
            }
            else
            {
                var (okInstall, outInstall) = await RunCommandAsync("npx",
                    PluginManager.BuildInstallAllArgs(), home, timeoutMs: 900000, relaxSupplyChainPolicy: true);
                LogDumpFailure(okInstall ? "启动前补装已完成（输出留痕）" : "启动前补装失败",
                    VersionMemory.Spec, home, outInstall);
                commandRan = true;      // 命令确实跑过了（不管成没成，都是"跑过"）
                commandOk = okInstall;  // 退出码 0 只说明命令自称成功，补没补齐看磁盘
                if (!okInstall)
                    cmdNote = $"安装命令未成功执行（退出码非 0）：{Tail(StripStreamMarkers(outInstall), 200)}";
            }

            // 不拿退出码当唯一判据：到底补上没有，看磁盘（与插件更新同一口径）。
            // 补装是按清单整份 install，所以这里重新完整体检一次，而不是只看原来那几个。
            var after = CheckManifest();
            stillMissing = after.Missing.ToList();
            recheckRan = true;
            recheckReadable = after.Readable;
            installed = after.Readable && stillMissing.Count == 0;
            // 连清单都无法读取，即体检结果作废，按"未能补齐"如实报告（同时说明"无法读取"这一事实）
            if (!after.Readable) installed = false;
        }
        catch (Exception ex)
        {
            Logger.LogError("PreflightManifestAsync", ex);
            cmdNote = "自动重新安装未能完成；" + LogPromise("详细原因已记入日志，可在「日志」页查看。");
        }
        finally { EndOpProgress(installed ? "缺失的插件已安装" : "缺失的插件未能安装"); }

        // 取证落盘（四样事实一次落齐，落在同一行 —— 隔几十行对不上号的日志没法复盘）。
        // 放在 try/catch 之后、installed 分支之前：补齐了也要留证（"补齐了"同样是结论），
        // 而且只有走到这里，四个事实才都已定型（异常路径下 recheckRan=false ⇒ 盘上判不了）。
        Logger.NoteDiagnosis(PluginManager.PreflightEvidenceText(
            missing, stillMissing, mc.Readable, recheckRan, recheckReadable,
            commandRan, commandOk, cmdNote));

        if (installed)
        {
            _preflightMissing = Array.Empty<string>();
            AddWebEvent($"启动前体检：{names} 已安装完成", EventKind.Good);
            return "";
        }

        // 无法补齐/超时：不阻塞启动，改为将"是哪个包未安装"写入启动失败的原因文案。
        // 点名的一定是补装之后仍然缺的那几个（可能比一开始更少），不冤枉已经补上的。
        var report = stillMissing.Count > 0 ? stillMissing : missing;
        _preflightMissing = report;
        string note = PluginManager.MissingPackagesNote(report)
                    + (cmdNote.Length > 0 ? $"\n（{cmdNote}）" : "");
        // 缺 Git 拦下时一条安装命令都没跑过 ⇒ 不能说"安装失败"（那隐含"试过了"），改说"未安装"并点名真正的原因；
        // 没拦下时是真跑过命令、真失败了，原话一字不动。
        AddWebEvent(blockedByGit
            ? $"启动前体检：{string.Join("、", report)} 未安装（{GitMissingNote}），仍继续尝试启动"
            : $"启动前体检：{string.Join("、", report)} 安装失败，仍继续尝试启动", EventKind.Bad);
        Logger.NoteDiagnosis("启动前补装未能补齐 ⇒ 启动失败文案将点名这些包：\n  " + note.Replace("\n", "\n  "));
        return note;
    }

    /// <summary>日志用：把失败命令的合并文本里的流标记去掉，只留原因那一段。</summary>
    private static string StripStreamMarkers(string? combined)
    {
        string s = (combined ?? "").Replace("\r", "");
        int at = s.IndexOf("\n\n错误输出：\n", StringComparison.Ordinal);
        if (at >= 0) s = s.Substring(at + "\n\n错误输出：\n".Length);
        int code = s.LastIndexOf("\n\n（退出码", StringComparison.Ordinal);
        if (code >= 0) s = s.Substring(0, code);
        return s.Trim();
    }

    /// <summary>
    /// 启动失败文案中「启动前体检发现哪个包未安装」的那一段。
    /// 未发现问题时返回空串（不向弹窗加入冗余内容）；有问题时以换行开头，便于直接拼接在诊断文本之后。
    /// </summary>
    private static string PreflightSection(string? preflightNote)
        => string.IsNullOrWhiteSpace(preflightNote) ? "" : $"\n\n⚠ 启动前体检：{preflightNote.Trim()}";

    // ══════════════ 更新插件（体检 -> 快照 -> 更新 -> 提示重启） ══════════════
    private async void UpdatePlugin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not PluginManager.Plugin p) return;

        // 正在更新当前这一张卡片：点「停止更新」立刻中止命令（必须在 PassUpdateGate 之前！）
        if (IsUpdatingThis(p))
        {
            _updateStopRequested = true;
            bool stopped = StopRunningCommand();
            AddEvent(stopped ? $"已按你的要求停止更新「{p.Name}」" : $"更新「{p.Name}」已经结束了", EventKind.Warn);
            return;
        }

        var upd = UpdateOf(p);
        if (upd == null || !upd.HasUpdate) return;

        // 重入闸（本轮修）：与「一键更新」共用一个闸 —— 两条路径跑的是同一条 npx 命令、
        // 动的是同一份 node_modules / pnpm-lock.yaml。闸门只有一份（PassUpdateGate）。
        // （本轮补：这个闸现在连批量更新 / 批量卸载也一并算"忙"—— 它们占 _pluginWriteBusy。）
        if (!PassUpdateGate()) return;

        string depSpec = PluginManager.DepSpec(p.Name, TargetProfileDirOrNull);
        var depKind = PluginSource.Classify(depSpec);

        // ★ 缺 Git 闸门（唯一入口）：清单里这条声明是 git 源、而本机 PATH 里确实没有 git
        //   ⇒ 不执行任何命令，当面说清缺什么。位置与上面那道写闸一致：压在**确认框之前**
        //   （免得用户点了确认、快照都打好了才被告知缺东西），压在 BeginUpdatingState 与
        //   半截安装清理之前（拦下即不动磁盘、不落闸，直接 return 不留悬挂状态）。
        if (BlockedForMissingGit(p.Name, depSpec, "更新插件"))
        {
            GuardDialog.Show(GitMissingDialogText(p.Name), "更新插件", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 只在本方法真的开了表之后才允许 finally 收尾。为什么不能只看 _opProgressTimer：
        // try 体内还夹着确认框，用户在上面点「取消」就 return —— 此刻若别处（启动前体检/批量）
        // 正好开着表，只看"表开着"就会把别人的进度条误收掉。这个局部量是"本方法开的表"的唯一事实。
        bool opOpen = false;

        try
        {
            // ① 兼容性体检：以新版本声明的 dsh 要求对照当前固定版本
            string current = CompatEngineVersion;
            var band = PluginManager.EvaluateBand(upd.NewRequirement, current);
            string bandText = band switch
            {
                PluginManager.Compat.Ok => $"✅ 完全兼容（正好是它声明指向的 {current}）",
                PluginManager.Compat.Partial => $"🟡 能用，但不是它优先适配的版本（它面向 {string.Join(" / ", VersionInfo.RequirementVersions(upd.NewRequirement))}，你当前 {current}）",
                PluginManager.Compat.Broken => $"⛔ 不兼容：新版本要求 {upd.NewRequirement}，你当前 {current}",
                _ => "❔ 新版本没有声明 dsh 版本要求，只能实测"
            };

            // ★ 引擎忙碌警告（状态③才弹）：压在确认框之前、闸门之后 —— 免得用户白点一次确认。
            if (!await WarnIfEngineBusyAsync()) return;
            var r = GuardDialog.Show(
                (depKind == PluginSource.Kind.Registry
                    ? $"把插件「{p.Name}」从 {upd.Installed} 更新到 {upd.TargetText}？" +
                      (upd.Published.Length > 0 ? $"（发布于 {upd.Published}）" : "")
                    : $"把插件「{p.Name}」更新到{upd.TargetText}？" +
                      (upd.CommitNote.Length > 0
                          ? $"（{upd.CommitNote}）"
                          : upd.Published.Length > 0 ? $"（仓库最近提交于 {upd.Published}）" : "") + "\n\n" +
                      // 「比的是谁、与发行版不同」——主动写明白，以免用户以为在乱报
                      // （用户：「插件管理页一直在报 09-17 有新提交，但发布页最新是 09-05」）。
                      // 2026-09-19 文案标准化：字段名在这里出现恰好一次（CompareNote 自身不带前缀，
                      //   前缀只由各显示点补），与 UpdateStatusHover 的「比对基准：」逐字同形。
                      (upd.CompareNote.Length > 0 ? $"比对基准：{upd.CompareNote}\n" : "") +
                      (upd.Advisory ? "这是可选升级：本壳不会把它计入「一键更新」，是否升级由你决定。\n" : "") +
                      $"当前：{upd.Installed}\n" +
                      $"来源：{PluginSource.Describe(depSpec)}\n") + "\n\n" +
                $"兼容性体检：{bandText}\n\n" +
                "更新前会自动打一份快照（可在「快照」页回滚）。\n\n" +
                $"更新后{NeedRestartPhrase}。是否继续？",
                band == PluginManager.Compat.Broken ? "更新插件 · 注意不兼容" : "更新插件",
                MessageBoxButton.OKCancel,
                band == PluginManager.Compat.Broken ? MessageBoxImage.Warning : MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;

            // 用户已确认，即落入"更新中"（闸门 + 按钮压灰），必须在下面第一条 await 之前。
            //   本方法的早退分支（半截残留 / 定不出更新目标）各自 return，闸门由 finally 统一收。
            BeginUpdatingState();
            _updateStopRequested = false;
            AdoptUpdateButton(b, p);

            // ② 快照兜底
            PluginsSummaryText.Text = $"正在给「{p.Name}」保存快照…";
            // 快照标签里用显示标签而不是 Latest：git 源的 Latest 现在是短提交号 / 版本未知这类
            // 实际值，写进快照名里会变成"更新插件 x 0.1.0→版本未知 前"这种怪句子。
            string snapTo = upd.TargetText.Length > 0 ? upd.TargetText : upd.Latest;
            string snapNote = await Task.Run(() => SnapshotBeforePluginUpdate(p.Name, upd.Installed, snapTo));

            // ③ 执行更新
            // 半截安装自愈：目标包若是「目录在、package.json 缺」的残留态，即先清目录再装（否则 pnpm 拒装、死循环）
            if (!EnsureNotBrokenInstall(p.Name, out string updBrokenNote, _ctx.Target))
            {
                // 如实报结论再弹框：原来这里传空串，进度条直接收起、一句话不留，
                //   用户只看见一个弹窗、底部却"什么都没发生过"。
                //   本处早退的真实原因由 EnsureNotBrokenInstall 给出，它**只有两条 return false 的路**
                //   （见该方法 507-534 行）：①清理越界被拒 ②清理动作没能清掉（多半被占用）。
                //   两条的共同事实是同一个：包处于「目录在、package.json 缺」的半截残留态，而这次没能清掉
                //   ⇒ 所以这里写「上次安装残留未能清理」对两条路都成立，不编第三条原因。
                //   精确原因（含"建议先停止 DSH 引擎"）由下一行的弹窗逐字给出，进度条只报一句结论。
                EndOpProgress($"「{p.Name}」未更新：上次安装残留未能清理");
                GuardDialog.Show(updBrokenNote, "更新插件", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            PluginsSummaryText.Text = $"正在更新「{p.Name}」至 {upd.TargetText}…";
            // ★ 2.0.0：按目标选链路（Web = npx 构造器，桌面版 = pnpm + bundles 维护）
            var cmd = UpdateCmdFor(p, upd);
            if (cmd.IsEmpty)
            {
                EndOpProgress($"「{p.Name}」未更新：定不出可靠的更新目标，本次未执行任何命令");
                GuardDialog.Show(
                    $"无法为「{p.Name}」确定可靠的更新目标，本次未执行任何命令。\n\n" +
                    "可以在「快照」页确认当前状态，稍后点「刷新」重试；若反复如此，请把日志发给作者。",
                    "更新插件", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            BeginOpProgress($"正在更新插件 {p.Name}（{TargetLabel}）");
            opOpen = true;
            string gitCommitBefore = PluginManager.ReadInstalledCommit(p.Name, cmd.ProfileDir);
            var (cmdOk, output) = await RunPluginCmdAsync(cmd, ensureBundle: p.Name, cancelable: true, timeoutMs: 180000,
                expectedVersionAfter: upd.Latest, stallTimeoutMs: 45000);

            bool userStopped = ConsumeUpdateStopRequest();
            if (!cmdOk && userStopped)
            {
                EndOpProgress("更新已按请求停止");
                AddEvent($"更新已按你的要求停止：{p.Name}", EventKind.Warn);
                Logger.NoteDiagnosis($"更新「{p.Name}」：用户主动停止，本次未完成。");
                _pluginUpdates.Remove(p.Name);
                await RefreshPluginsAsync(true);
                return;
            }

            // ④ 成败以磁盘上的事实为准，不看退出码脸色（现场 bug：pnpm 因某个依赖的构建脚本失败
            //    返回非零，包其实已经装上了；旧口径只看 ExitCode，即弹「更新失败」，卡片却已是新版本）。
            //    目标取 upd.Latest（npm 包的具体版本号）；git 源那一支 Latest 是短提交号或版本号，
            //    版本比对对它没有意义，即 EvaluateUpdate 改为拿锁文件里的提交与
            //    gitCommitBefore 比对（相等则判成功；不等则如实报"命令跑完但提交没变，可重试"），
            //    读不到更新前的提交时仍如实退回命令退出码。
            var verdict = UpdateVerdict(p.Name, upd.Latest, cmdOk, output, gitCommitBefore, cmd.ProfileDir);
            bool ok = verdict.Succeeded;
            // 记账：只在**这一档**（ok 为真）盖"更新时间"章 —— 判据就是上面这个 ok（= verdict.Succeeded），
            //   不另立一套"成没成"的判法（本项目要求判据只留一份）。
            //   为什么是这一档：ok 已按磁盘事实合成完毕，包含"命令退出码非零、但磁盘上版本（或 git 源的提交）
            //   已经到位"那一档（即 verdict.NoteDowngraded 的虚惊一场，下面 LogUpdateFalseAlarm 记的就是它）；
            //   其余各档 ok 均为假：磁盘上确实没到目标版本（NotSatisfied）、以及版本不可比时如实回落命令退出码
            //   得到的失败。若改用 cmdOk 另判一次，那批"命令非零、其实已更新"的项就会被漏记。
            //   包名取 p.Name（= PluginManager.Scan 读清单 dependencies 时那个键，见 PluginManager.cs:759/763），
            //   与本地插件页读记账用的键（SortDataOf 传的也是 p.Name）**同一个**，不是任何显示名。
            //   时间格式照 VersionMemory.Now()（yyyy-MM-dd HH:mm）的写法直接给出：它就是记账模块写入的格式，
            //   而那个方法是 private，不去改 VersionMemory。
            if (ok)
                PluginTimes.StampUpdated(p.Name, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            EndOpProgress(ok ? $"「{p.Name}」已更新" : $"「{p.Name}」更新失败");
            AddEvent(ok ? $"插件已更新：{p.Name} → {upd.TargetText}"
                        : $"插件更新失败：{p.Name} · " +
                          (PluginManager.LooksLikePnpmFileLock(output)
                              ? PluginManager.PnpmFileLockRetryHint
                              : PluginManager.SupplyChainRelaxNote),
                ok ? EventKind.Good : EventKind.Bad);
            Logger.Log($"插件更新 {p.Name} {upd.Installed}→{upd.Latest}: 命令={cmdOk} "
                     + $"磁盘判定={verdict.Check} 判成功={ok}（{verdict.Note}）\n{output}");
            // 命令非零、版本却已到位，即这是"虚惊一场"，必须留证据（含 stderr 尾部）。
            // Logger.Log 是空实现（写入不生效），只有 NoteDiagnosis 才真落盘。
            if (ok && !cmdOk) LogUpdateFalseAlarm(p.Name, upd.Latest, output, verdict.Note);
            else if (!ok) LogPluginCmdFailure($"插件更新失败 {p.Name}", cmd.Exe, cmd.Args, output);
            string pnpmFailureHint = ok ? "" : PluginManager.PnpmFailureHint(output);
            GuardDialog.Show(
                (ok
                    ? (verdict.NoteDowngraded
                        ? $"✅ 已更新「{p.Name}」到 {verdict.EffectiveVersion}。\n\n"
                          + $"（{verdict.Note}，一般不影响使用）"
                        : $"✅ 已更新「{p.Name}」到 {upd.TargetText}。")
                    : $"❌ 更新「{p.Name}」失败。") + "\n\n" +
                snapNote + "\n\n" +
                // 原始命令输出不上界面（此前这里直接贴了输出尾部，含包管理器原文、registry 地址与盘符路径）：
                //   失败时全文已落异常日志 —— 本方法在弹窗之前已按成败写过 LogPluginCmdFailure /
                //   LogUpdateFalseAlarm（两条都走 NoteDiagnosis、[WARN] 真落盘），命令层再记一遍原始两个流。
                (ok ? NeedRestartPhrase + "。"
                    : (pnpmFailureHint.Length > 0
                        ? pnpmFailureHint + "\n\n"
                        : PluginManager.SupplyChainRelaxHint + "\n\n")
                      + "可用「快照」页回滚到更新前的状态。\n\n"
                      + LogPromise("详细输出已记入日志，可在「日志」页查看。")),
                ok ? "更新完成" : "更新失败",
                MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);

            _pluginUpdates.Remove(p.Name);      // 让下次刷新重新查这个包
            await RefreshPluginsAsync(true);

            if (ok) await OfferRestartAsync($"更新插件 {p.Name}");
        }
        catch (Exception ex)
        {
            Logger.LogError("UpdatePlugin_Click", ex);
            // 先往事件栏落一条红色事件，再尝试弹窗（与 UpdateAllPluginsAsync 的 catch 同一个范式）：
            //   GuardDialog.Show 有单例闸门（GuardDialog.cs「已有一个对话框开着」，即直接 return Cancel）。
            //   闸门现在自己会留痕（事件栏 Warn + 异常日志 [WARN]，见 GuardDialog.NoteGateSuppressed），
            //   但那句是通用提示、说不清是哪件事被挡下了 ⇒ 这条点名本次动作的红色事件仍然必需：
            //   没有它，"单颗更新出错"就只剩一句"请先关掉那个框"，看不出更新本身失败了。
            //   点名 p.Name 是安全的：upd == null 时方法早已 return，能进这个 catch 就一定已经取到插件
            //   （与方法开头 UpdateOf(p) 同一个 p）。
            AddEvent($"更新「{p.Name}」时出错，已中止本次更新；可查看「日志」页了解原因。"
                + "如需恢复更新前的状态，可在「快照」页选取更新前的那份快照回滚",
                EventKind.Bad);
            GuardDialog.Show("更新过程出现错误，已中止本次更新。\n\n"
                + LogPromise("详细原因已记入日志，可在「日志」页查看。"), "更新插件",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        // 异常路径也要收尾（本轮修的：中途抛异常时底部会永远停在「正在更新插件 X（NN%）」，
        // 用户以为程序卡死）。上面的正常路径已经在 EndOpProgress 里报过成败文案，
        // 「早退」两处（半截残留 / 定不出更新目标）也各自报过如实的「未更新」结论了
        // 即到这里 opOpen 仍是 true 只可能意味着"异常把正常收尾跳过了"，此时补一句如实的
        // 收尾文案；正常路径的文案一个字不动。
        finally
        {
            EndOpProgressIfOpen(opOpen, $"「{p.Name}」更新中断");
            EndUpdateButtonState();
            EndUpdatingState();     // ← 本轮修：与进度表同一条 finally 收尾，异常路径也一定还原按钮、复位闸门
        }
    }

    /// <summary>
    /// 一次插件更新的结论：命令退出码 + 磁盘上版本比对的合成结果。
    /// <see cref="Measured"/>=true 表示"磁盘版本读到了、能和目标比"，即以 <see cref="Succeeded"/> 为准，
    /// 命令退出码只作参考（现场：pnpm 因依赖构建脚本失败返回非零，包其实已经装好了）。
    /// </summary>
    internal readonly struct UpdateResult
    {
        /// <summary>命令退出码是不是 0。</summary>
        public bool CmdOk { get; }
        /// <summary>磁盘版本能不能与目标比出结论（false 则只能用 <see cref="CmdOk"/>）。</summary>
        public bool Measured { get; }
        /// <summary>磁盘版本是否已达成目标（只有 <see cref="Measured"/>=true 时才有意义）。</summary>
        public bool Succeeded { get; }
        /// <summary>磁盘判定结论（Satisfied / NotSatisfied / Unknown，见 <see cref="PluginManager.VersionCheck"/>）。</summary>
        public PluginManager.VersionCheck Check { get; }
        /// <summary>磁盘上确实未安装该目标版本（仅此一种情况判定为"真失败"）。</summary>
        public bool NotSatisfied => Check == PluginManager.VersionCheck.NotSatisfied;
        /// <summary>判定为成功、但退出码非零 —— 即"显示失败、实际已更新"这类误报（文案须如实且不引起误解）。</summary>
        public bool NoteDowngraded { get; }
        /// <summary>磁盘上读取到的版本（无法读取时为空串）。</summary>
        public string EffectiveVersion { get; }
        /// <summary>判定说明（进日志与弹窗）。</summary>
        public string Note { get; }

        public UpdateResult(bool cmdOk, bool measured, bool succeeded, PluginManager.VersionCheck check,
            bool noteDowngraded, string effectiveVersion, string note)
        {
            CmdOk = cmdOk; Measured = measured; Succeeded = succeeded; Check = check;
            NoteDowngraded = noteDowngraded; EffectiveVersion = effectiveVersion ?? ""; Note = note ?? "";
        }
    }

    /// <summary>
    /// 更新的成败判定（纯函数，便于自检；文件读取之外无副作用）：
    ///   ① 读 <c>&lt;ProfileDir&gt;\node_modules\&lt;包名&gt;\package.json</c> 的 version；
    ///   ② 与目标版本严格比对（<see cref="PluginManager.CompareInstalledToTarget"/>：
    ///      `0.5.9` 相等算达成，`^0.5.8` / `~0.5.8` 落在范围内算达成，git 源不可比）；
    ///   ③ 可比较，即以磁盘事实为准；不可比较（无法读取版本 / git 源 / 上游说"查不到"），即如实退回命令退出码。
    /// 专项：命令退出码为 0 但版本不可比较（例如清单被改为 `^0.5.8`，目标 0.5.9，pnpm 沿用 0.5.8 不做变更）
    /// 时判定为成功，并在说明中写明"pnpm 沿用了现有版本"—— 此为事实，不应报告为失败。
    ///
    /// git 源分流：清单里那条依赖是 <c>git+…</c> / <c>github:o/r</c> 时，
    ///   不做任何 npm 版本比较（理由见下）；成败改看锁文件里那条依赖解析到的提交
    ///   有没有变成"更新前记下的那个提交"，变成则判成功，没变则判失败（不论命令退出码是几）。
    ///   这一个判据由三条更新路径（单个 / 一键 / 批量）共用。
    /// </summary>
    /// <param name="expectedCommit">
    /// 跑命令之前从 <c>pnpm-lock.yaml</c> 读到的、这条 git 依赖当时解析到的那个提交
    /// （<see cref="PluginManager.ReadInstalledCommit"/>）。
    ///
    /// 为什么要把这个值传进来、而不是在方法里现读：判定需要的是"这次更新有没有让提交真的动起来"
    ///   —— 只有一个端点（命令跑完后锁文件里的那个提交）比不出任何东西，必须两端都有。
    ///   这与卸载那条同款：<c>EvaluateUninstall</c> 的 <c>existedBefore</c> 也是调用方在跑命令之前记下的
    ///   （见 <see cref="PluginManager.EvaluateUninstall"/> 的说明）。
    ///
    /// 传空 / 不传（默认 <c>null</c>），即与旧口径完全一致：git 源回落命令退出码（<c>Measured=false</c>）
    ///   因此老调用点与自检样本零改动。npm 源不受本参数影响（版本比对那一套一字未改）。
    /// </param>
    internal static UpdateResult EvaluateUpdate(string packageName, string targetVersion,
        bool cmdOk, string? commandOutput, string? profileDir, string? expectedCommit = null,
        bool requirePnpmCommit = false)
    {
        string dir = profileDir ?? PluginManager.WebProfileDir;
        bool desktop = requirePnpmCommit && !string.IsNullOrWhiteSpace(profileDir);
        string installed = PluginManager.ReadInstalledVersion(dir, packageName);
        var health = desktop ? PluginManager.EvaluatePnpmInstallHealth(dir) : default;

        // git 源一律不参与 npm 版本比较（三条更新路径共用这一个判据，见下面的说明）。
        var declared = PluginManager.DepSpecIn(Path.Combine(dir, "package.json"), packageName);
        if (PluginSource.Classify(declared) is PluginSource.Kind.GitCommit
                                             or PluginSource.Kind.GitRef
                                             or PluginSource.Kind.GitBare)
        {
            if (desktop && health.NeedsRepair)
            {
                return new UpdateResult(cmdOk, true, false, PluginManager.VersionCheck.NotSatisfied,
                    false, installed,
                    $"桌面版依赖树没有完整提交：{health.Note}。本次不记为更新成功。");
            }

            string commitAfter = PluginManager.ReadInstalledCommit(packageName, dir);
            string commitBefore = (expectedCommit ?? "").Trim();
            if (commitBefore.Length > 0)
            {
                bool advanced = !PluginManager.SameCommit(commitBefore, commitAfter);
                if (advanced)
                    return new UpdateResult(cmdOk, true, true, PluginManager.VersionCheck.Satisfied,
                        !cmdOk, installed,
                        $"「{packageName}」是 git 源（{PluginSource.Describe(declared)}）⇒ 按提交判定："
                        + "该跟的提交已经落到本机");

                return new UpdateResult(cmdOk, true, false, PluginManager.VersionCheck.NotSatisfied,
                    false, installed,
                    $"「{packageName}」是 git 源（{PluginSource.Describe(declared)}）⇒ 按提交判定："
                    + "命令跑完了，但本机解析到的提交还是原来那个，本次没有真正升级，可以重试");
            }

            return new UpdateResult(cmdOk, false, cmdOk, PluginManager.VersionCheck.Unknown,
                false, installed,
                $"「{packageName}」是 git 源（{PluginSource.Describe(declared)}）⇒ 没有版本号可比，"
                + "也没读到更新前的提交，只按命令结果判定");
        }

        var v = PluginManager.CompareInstalledToTarget(installed, targetVersion);

        if (desktop)
        {
            string locked = PluginManager.ReadLockedVersion(dir, packageName);
            string lockedSpecifier = PluginManager.ReadLockedSpecifier(dir, packageName);
            var lockVerdict = PluginManager.CompareInstalledToTarget(locked, targetVersion);
            // 清单提交判据与安装/重装共用同一个谓词（判据只留一份）：
            // 锁文件 specifier 必须与清单声明逐字一致；安装目录实际版本必须按 npm 范围语义
            // 满足清单声明，不能拿声明下限冒充目标版本。普通范围必须是明确 Satisfied；
            // 只有 dist-tag 的 Unknown 可在安装目录与锁文件事实互相证明后放行，NotSatisfied 永不 rescue。
            var manifestVerdict = PluginManager.CompareInstalledToTarget(installed, declared);
            bool manifestCommitted = PluginManager.RegistryManifestCommitted(declared, lockedSpecifier,
                manifestVerdict.Check, v.Satisfied && lockVerdict.Satisfied);

            bool versionsCommitted = v.Satisfied && lockVerdict.Satisfied && manifestCommitted;
            if (health.NeedsRepair || !versionsCommitted)
            {
                string detail = $"安装目录={VersionOrUnknown(installed)}、"
                              + $"清单={VersionOrUnknown(declared)}、"
                              + $"锁文件={VersionOrUnknown(locked)}、"
                              + $"冻结声明={VersionOrUnknown(lockedSpecifier)}、目标={targetVersion}";
                string why = health.NeedsRepair
                    ? $"pnpm 依赖树不完整（{health.Note}）"
                    : "三个版本位置没有全部落到目标";
                return new UpdateResult(cmdOk, true, false, PluginManager.VersionCheck.NotSatisfied,
                    false, installed,
                    $"桌面版更新没有完整提交：{why}；{detail}。为避免下次被旧清单回退，本次不记为成功。");
            }

            string okNote = $"桌面版安装已提交：安装目录 / 清单 / 锁文件均为 {installed}，pnpm 元数据完整";
            return new UpdateResult(cmdOk, true, true, PluginManager.VersionCheck.Satisfied,
                !cmdOk, installed, okNote);
        }

        bool measured = v.Check != PluginManager.VersionCheck.Unknown;
        string note = v.Note;
        bool succeeded = measured ? v.Satisfied : cmdOk;
        if (measured && !v.Satisfied && cmdOk)
        {
            succeeded = true;      // Web 路径沿用既有口径：命令成功、清单范围已满足时不算失败
            note = $"{note}；本次安装是成功的，说明它按清单声明的版本范围沿用了现有版本";
        }
        return new UpdateResult(cmdOk, measured, succeeded, v.Check, succeeded && !cmdOk, installed, note);
    }

    private static string VersionOrUnknown(string? version)
        => string.IsNullOrWhiteSpace(version) ? "未读到" : version!.Trim();
    /// <summary>
    /// 单插件更新入口：合成结论并写一条生效证据（Logger.Log 是空实现，必须走 NoteDiagnosis）。
    ///
    /// <paramref name="expectedBefore"/> = 跑命令之前锁文件里这条 git 依赖解析到的提交
    /// （<see cref="PluginManager.ReadInstalledCommit"/>），原样转交给 <see cref="EvaluateUpdate"/>：
    /// 只有它能让 git 源的成败从"看退出码"变成"看提交有没有真的变"。
    /// 默认 <c>null</c>，即与旧口径完全一致（老调用点零改动）。
    /// </summary>
    private static UpdateResult UpdateVerdict(string packageName, string targetVersion, bool cmdOk, string? output,
                                              string? expectedBefore, string? profileDir)
    {
        // 2.0.0：profileDir 按命令所在的 profile 传（原为硬写 null ⇒ 桌面版更新被拿去比对 Web 的磁盘）。
        var r = EvaluateUpdate(packageName, targetVersion, cmdOk, output, profileDir, expectedBefore,
            requirePnpmCommit: profileDir != null);
        Logger.NoteDiagnosis(
            $"更新判定 {packageName}：命令退出码0={cmdOk} · 磁盘判定={(r.Measured ? "可判" : "不可判")}"
            + $" · 磁盘版本=「{(r.EffectiveVersion.Length > 0 ? r.EffectiveVersion : "(读不到)")}」"
            + $" · 目标={targetVersion} · 结论={(r.Succeeded ? "成功" : "失败")}\n  {r.Note}");
        return r;
    }

    /// <summary>
    /// 命令退出码非零、但版本确实已到位，即落一条"虚惊一场"的诊断（含 stderr 尾部）。
    /// 现场原文（异常-20260916-111220.log）：
    ///   … plugin --profile web add dsh-mnemon@0.5.9 … 退出码=1
    ///     stderr 尾部：… node_modules\cpu-features install: Failed
    /// 有了这条，下次再收到"显示失败、版本却更新了"的反馈，直接看日志就知道是哪一步在报错。
    /// </summary>
    private static void LogUpdateFalseAlarm(string packageName, string targetVersion, string? combined, string note)
    {
        var (so, se, split) = SplitCommandStreams(combined);
        string soTail = Tail(so, 300);
        string seTail = Tail(se, 300);
        Logger.NoteDiagnosis(
            $"更新「{packageName}」的**命令本身报了非零退出码**，但磁盘上版本已经到位（目标 {targetVersion}）"
            + $" ⇒ 判成功，不报失败。判定依据：{note}\n"
            + (split
                ? $"  命令 stderr 尾部（多半是某个依赖的构建脚本没跑成功，一般不影响使用）：\n    {(seTail.Length > 0 ? seTail : "(空)")}"
                : $"  命令输出尾部（stdout/stderr 未拆分）：\n    {(soTail.Length > 0 ? soTail : "(空)")}"));

        // 审计 M：依赖的构建脚本失败（postinstall / 原生模块编译）时，包目录在、版本也对，但插件可能半残。
        //   判成功是对的（多数情况不影响使用，而且 os error 32 那类纯占用问题也走这一档），
        //   但不能只记在日志里 —— 用户看到的只有"已更新"。这里补一条橙色事件，让人知道"若插件异常可重装"。
        if (LooksLikeLifecycleScriptFailure(combined))
            AddEvent($"插件 {packageName} 已更新，但安装过程中有依赖的构建脚本报错（多数不影响使用；若插件工作异常，可重新安装）",
                EventKind.Warn);
    }

    /// <summary>命令输出里有没有"依赖的生命周期 / 构建脚本失败"的痕迹（纯函数，便于自检）。</summary>
    internal static bool LooksLikeLifecycleScriptFailure(string? output)
    {
        string s = output ?? "";
        return s.Contains("ELIFECYCLE", StringComparison.Ordinal)
            || s.Contains("ERR_PNPM_LIFECYCLE", StringComparison.Ordinal)
            || System.Text.RegularExpressions.Regex.IsMatch(s, @"\b(postinstall|install|preinstall|prepare)\s*:\s*Failed\b");
    }

    /// <summary>
    /// 插件命令真的失败时，把 stderr 尾部落盘（<see cref="Logger.Log"/> 是空实现）。
    /// 失败原因几乎全写在 stderr（pnpm 的 os error 32 / ERR_PNPM_… 都在那儿），
    /// 而 RunCommandAsync 的合并文本把两段拼在一起、只留 800 字，即分开记才看得出原因在哪一行。
    /// </summary>
    /// <param name="exe">实际执行的命令名（npx / pnpm），由调用方按真实链路传入。
    /// 不能在这里写死 npx —— 桌面版走的是 pnpm 链路，写死会把失败日志误记成 npx，复盘时找错文件。</param>
    /// <summary>
    /// 失败日志首行（命令名由调用方按真实链路传入）。单列出来是为了让自检能直接断言这行，
    /// 把「桌面版走 pnpm 链路的失败不能被记成 npx」这条钉死：写死 npx 时日志会指向错的文件，复盘时找错地方。
    /// </summary>
    internal static string PluginCmdFailureLineForTest(string what, string exe, string args)
        => $"{what}：{exe} {args}\n";

    private static void LogPluginCmdFailure(string what, string exe, string args, string? combined)
    {
        var (so, se, split) = SplitCommandStreams(combined);
        Logger.NoteDiagnosis(
            PluginCmdFailureLineForTest(what, exe, args)
            + (split
                ? $"  stdout 尾部：{(Tail(so, 300).Length > 0 ? Tail(so, 300) : "(空)")}\n"
                  + $"  stderr 尾部：{(Tail(se, 300).Length > 0 ? Tail(se, 300) : "(空)")}"
                : $"  输出尾部（stdout/stderr 未拆分）：{(Tail(so, 300).Length > 0 ? Tail(so, 300) : "(空)")}"));
    }

    /// <summary>
    /// 更新插件前的快照：使用本程序自带的快照引擎（快照会出现在「快照」页中，可直接回滚）。
    /// 返回供界面显示的结果说明。
    /// </summary>
    private static string SnapshotBeforePluginUpdate(string name, string from, string to)
        => SnapshotBeforePluginChange($"DSHGuard：更新插件 {name} {from}→{to} 前", SnapshotPolicy.KindFor(GuardAction.UpdatePlugin));

    private static string SnapshotBeforePluginChange(string label, string? kind = null)
    {
        string note = SnapshotBeforePluginChangeCore(label, kind);
        AddEvent($"已创建快照备份（{label.Replace("DSHGuard：", "")}）", EventKind.Update);
        return note;
    }

    /// <summary>自检用：直接走一遍「动作前存快照」的核心逻辑。</summary>
    internal static string SnapshotForTest(string label, string? kind = null)
        => SnapshotBeforePluginChangeCore(label, kind);

    /// <summary>
    /// 改动配置/插件前先保存一份快照：直接调用本程序自带的快照引擎，不再依赖 undo 插件。
    /// kind 留空按「自动」记（插件动作）；换版本走「换版本前」。
    /// </summary>
    private static string SnapshotBeforePluginChangeCore(string label, string? kind = null)
    {
        try
        {
            // ★ 双轨化深化：桌面版也会自动备份插件动作快照。
            //   作用域按 _ctx.Target 决定：桌面版动作存桌面版快照，Web 动作存 Web 快照。
            var snap = SnapshotManager.Create(kind ?? SnapshotManager.KindAuto, label.Replace("DSHGuard：", ""), CurrentTarget.Target);
            if (snap == null) return "⚠ 快照保存失败（可到「日志」页查看原因）";
            return $"📸 已存快照 {snap.LocalTime}（可在「快照」页回滚）";
        }
        catch (Exception ex)
        {
            Logger.LogError("SnapshotBeforePluginChange", ex);
            return "⚠ 快照保存失败，本次未创建备份（可查看「日志」页了解原因）";
        }
    }

    private void DisablePlugin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not PluginManager.Plugin p) return;

        // 执行禁用前，先按"已读取的 id 表"补充一次：卡片若来自重扫，其 LoaderId 可能为空，
        // 而 id 表实际已在内存中 —— 不补充将异常弹出"无法读取内部标识"（现场根因）。
        PluginManager.ApplyLoaderIds(new[] { p }, _loaderIds);

        string id = PluginManager.LoaderIdFor(p);
        bool desktop = _ctx.IsDesktop;

        // 读不到内部标识：Web 端绝不放行（DSH 按内部标识匹配，写包名不生效，现场已验证）。
        //   这一档不是"确认框"，而是"这件事现在做不到"的说明：按钮不该出现「继续」，
        //   也不能再往下走——否则用户点完确认却什么都没发生，和点了没生效的假成功一样糟。
        // ★ 桌面版**例外**：它取不到 id（dsh CLI 拒绝 desktop profile ⇒ 无法 --dump-config，
        //   RefreshPluginsAsync 里已直接标记 _loaderIdsLoaded = true），若照搬这条硬规则，
        //   桌面版就永远禁用不了任何插件。故桌面版按**包名**写入，并在结果里如实说明这一点。
        if (id.Length == 0 && !desktop)
        {
            AddEvent($"禁用插件未执行：未读取到「{p.Name}」的内部标识", EventKind.Warn);
            GuardDialog.Show(
                $"暂时无法禁用「{p.Name}」。\n\n" +
                "本次未读取到该插件的内部标识，为避免写入无效记录，已取消这次操作。\n" +
                "请先点「刷新」重新读取插件信息，然后再试一次。",
                "无法禁用插件", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 桌面版的改动要落到桌面版 profile 的补丁层，不能落到 Web 那份
        string? patchDir = desktop ? GuardPaths.ProfileDirFor(GuardTarget.Desktop) : null;

        var r = GuardDialog.Show(
            $"禁用插件「{p.Name}」？\n\n" +
            "会在配置文件里写入禁用记录（修改前自动备份），" +
            RestartEffectHint +
            (id.Length == 0 ? "\n\n注意：桌面版读不到插件的内部标识，将按插件名写入；若未生效，请重启桌面版后再试。" : ""),
            "确认禁用插件", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (r != MessageBoxResult.OK) return;

        string msg = PluginManager.Disable(p, patchDir, _ctx.Target);
        // 只有真写进去了才报"已禁用"：失败时如实记红色事件，不出现"点了但没生效"的假成功
        bool done = msg.StartsWith("已禁用", StringComparison.Ordinal)
                 || msg.Contains("已经是禁用状态", StringComparison.Ordinal);
        AddEvent(done ? $"已禁用插件 {p.Name}" : $"禁用插件失败：{p.Name}",
                 done ? EventKind.Warn : EventKind.Bad);                 // 停用 = 橙色，失败 = 红色
        GuardDialog.Show(msg, done ? "禁用插件" : "禁用失败", MessageBoxButton.OK,
                 done ? MessageBoxImage.Information : MessageBoxImage.Warning);
        _ = RefreshPluginsAsync(true);
    }

    // ══════════ 卸载的「用户已请求停止」（对抗性复查【中 2】）══════════
    /// <summary>
    /// 卸载进行中（在跑那条命令、尚未收尾）。
    /// 用途有两个：① 让「卸载」按钮在运行期间变成「停止卸载」的入口；② 自检可断言状态收放。
    /// </summary>
    private bool _uninstalling;
    /// <summary>正在卸载哪一个（按对象引用比对，与安装侧 <c>_installingPlugin</c> 同一套判据）。</summary>
    private PluginManager.Plugin? _uninstallingPlugin;
    /// <summary>正在卸载的那个包名（收尾复位；与 <see cref="_uninstalling"/> 同生共死）。</summary>
    private string _uninstallingName = "";
    /// <summary>运行期间被改成「停止卸载」的那颗按钮（收尾时恢复原样）。</summary>
    private Button? _uninstallBtn;
    /// <summary>
    /// 上面那颗按钮**被接管之前**的底色（先存后还；收尾时原样还回去）。
    /// <para>
    /// 存的是"这一颗装置进来时的颜色"，不是某个写死的颜色：本地插件页那颗「卸载」是红的
    /// （<c>MiniButton("卸载", "#FF3B30")</c>），但同一个入口将来也可能被别的底色按钮借去用，
    /// 一律还原成红等于把"谁借的、还给谁"这条纪律改成"统统还成红色"。
    /// </para>
    /// </summary>
    private Brush? _uninstallBtnFace;

    /// <summary>
    /// 「停止」形态的统一橙色（**唯一常量**，两处"停止"共用）。
    /// <para>
    /// 安装侧（寻找插件页那颗「停止」，见 <c>MainWindow.Market.cs</c> 的 <c>PaintInstallBtn</c>）
    /// 与卸载侧（本文件的 <see cref="AdoptUninstallButton"/>）都是"点了就中止本次操作"，
    /// 颜色必须一致 —— 所以两边引用的是**这一个**常量，不许各写一份字面量。
    /// 取值沿用本壳既有的橙色 #FF9F0A（与「禁用插件」「取消本次升级」等同一支橙）。
    /// </para>
    /// </summary>
    internal static readonly Color StopButtonColor = Color.FromRgb(0xFF, 0x9F, 0x0A);

    /// <summary>
    /// 这张卡片是不是"正在卸载的那一条"。按对象引用比对：
    /// <c>RenderPlugins</c> 每次重绘都复用同一批 <see cref="PluginManager.Plugin"/> 实例，所以引用可靠。
    /// 用途：刷新/重绘后新造的按钮要能认出自己就是"卸载中"那颗，而不是又冒出一颗纯「卸载」按钮
    /// （那会让正在跑的那次卸载又没有停止入口）。
    /// </summary>
    private bool IsUninstallingThis(PluginManager.Plugin p)
        => _uninstalling && ReferenceEquals(_uninstallingPlugin, p);

    /// <summary>
    /// 「用户点了停止卸载」这件事的一次性标记（与安装侧的 <c>_installStopRequested</c> 同型同范式）。
    /// <para>
    /// 为什么必须有它：<see cref="StopRunningCommand"/> 是把进程杀掉，正在等它的
    /// <c>RunCommandCancelableAsync</c> 随后必然返回 <c>ok=false</c> —— 从返回值上，
    /// "被用户停止"与"命令自己失败"长得一模一样。而失败分支里有一条"去掉策略参数再试一次"的兜底，
    /// 于是点停止的现场表现是杀了又卸（与安装侧修掉的 bug ① 完全同型）。
    /// </para>
    /// <para>
    /// 为什么不能复用安装侧那个标记：安装与卸载是两条独立的流程，共用一个标记会互相误伤
    /// （卸载消费掉安装留下的真值、或反之）。安装侧的语义一个字都不动。
    /// </para>
    /// </summary>
    private bool _uninstallStopRequested;

    /// <summary>
    /// 消费一次"用户已请求停止卸载"标记：读一次就清掉。
    /// 必须消费（而不是一直留着）：否则下一次卸载的命令万一真的失败，会被这个陈旧的标记
    /// 误判成"用户停的"、连重试都不做。每次卸载只认自己那一次停止。
    /// </summary>
    private bool ConsumeUninstallStopRequest()
    {
        bool v = _uninstallStopRequested;
        _uninstallStopRequested = false;
        return v;
    }

    /// <summary>被用户停止时的统一文案（事件栏与进度条同一句；不出现命令写法）。</summary>
    private const string UninstallStoppedMessage = "卸载已按请求停止";

    /// <summary>
    /// 卸载失败之后该不该自动重试的判定（纯函数，与 <c>UninstallPlugin_Click</c> 里那条分支同源）。
    /// 判据两件事实：包目录还在（<paramref name="removed"/> 为假）且这次失败不是用户主动停止造成的。
    /// 被用户停止，即用户已明确不要这次卸载了，绝不重试。
    /// </summary>
    internal static bool ShouldRetryUninstallAfterFailure(bool cmdOk, bool removed, bool userStopped)
        => !cmdOk && !removed && !userStopped;

    /// <summary>自检用：走真实的"消费一次"入口。</summary>
    internal bool ConsumeUninstallStopForTest() => ConsumeUninstallStopRequest();
    /// <summary>自检用：把"用户已请求停止卸载"标记当成真落一次（走的就是点停止那条路）。</summary>
    internal void RequestUninstallStopForTest() => _uninstallStopRequested = true;
    /// <summary>自检用：此刻标记还在不在（消费过 = 不会误伤下一次卸载）。</summary>
    internal bool UninstallStopPendingForTest() => _uninstallStopRequested;
    /// <summary>自检用：此刻算不算"卸载进行中"（决定按钮是不是「停止卸载」入口）。</summary>
    internal bool UninstallingForTest() => _uninstalling;
    /// <summary>被用户停止时的统一文案（防止以后有人把它改回"卸载失败"）。</summary>
    internal static string UninstallStoppedTextForTest() => UninstallStoppedMessage;

    /// <summary>
    /// 卸载期间把卡片上那颗按钮变成「停止卸载」的有效入口，收尾时恢复。
    /// <para>
    /// 为什么必须给入口：复查实测卸载期间 <c>StopRunningCommand()</c> 拿不到正在跑的进程
    /// （卸载原来走 <c>RunCommandAsync</c>，它从不设置 <c>_runningCmd</c>），即用户根本停不掉。
    /// 现在卸载改走 <c>RunCommandCancelableAsync</c>（它会设置 <c>_runningCmd</c>），
    /// 但市场上那颗"悬停变停止"的按钮受 <c>_installing</c> 管辖、管不到卸载，即这里给卸载自己的入口。
    /// </para>
    /// <para>只改这一颗按钮的文案、提示与底色；文案逐字不变（「停止卸载」四个字），原色先存后还。</para>
    /// <para>
    /// ⚠ 底色改成橙色（本单）：与寻找插件页那颗「停止」同一支橙（<see cref="StopButtonColor"/>）——
    ///   两处都是"点一下就中止本次操作"，颜色不该一个红一个橙。
    ///   原底色先存进 <see cref="_uninstallBtnFace"/>，由 <see cref="EndUninstallState"/> 原样还回去
    ///   （绿色来的还绿色、红色来的还红色，绝不一律还原成某一种）。
    /// </para>
    /// </summary>
    private void AdoptUninstallButton(Button btn, string pluginName)
    {
        // ⚠ 同一颗按钮被接管第二次时**不重存原色**：那一刻它已经是橙的了，再存一次就会把橙色
        //   当成"原色"（收尾把橙还成橙，红按钮永远回不到红）。判据必须在 _uninstallBtn 被覆盖**之前**取。
        bool alreadyAdopted = ReferenceEquals(_uninstallBtn, btn);
        _uninstallBtn = btn;
        _uninstallingName = pluginName;
        try
        {
            // 先存后还：存的是这颗按钮**被接管之前**的真实底色（见 _uninstallBtnFace 的注释）。
            if (!alreadyAdopted) _uninstallBtnFace = btn.Background;
            btn.Content = "停止卸载";
            btn.ToolTip = $"正在卸载「{pluginName}」。点这里可中止本次卸载（已下载/已改动的部分不会回滚）。";
            ApplyStopFace(btn);
        }
        catch (Exception ex) { Logger.LogError("AdoptUninstallButton", ex); }
    }

    /// <summary>
    /// 把一颗按钮的底色落成指定画刷（**唯一落色处**，接管与还原都走它）。
    /// <para>
    /// ⚠ 为什么要写到**两层**上：<see cref="RoundBtn"/> 的模板把内层 <see cref="Border"/>.Background
    /// 绑到 <c>Control.Background</c>，而 <c>ThemeManager</c> 每次刷主题都会给 <c>Border.Background</c>
    /// 赋一个常量画刷 —— 那一赋就把模板里的绑定换成了常量 ⇒ 绑定失效、渲染面被钉死在当时的颜色上，
    /// 此后只改 <c>Control.Background</c> 再也画不动底色（<c>MainWindow.Market.cs</c> 的
    /// <c>ApplyInstallLook</c> 对同一现象有逐条论证）。所以这里把同一支画刷同时钉到两层上。
    /// </para>
    /// <para>
    /// ⚠⚠ **还原也必须走这里**（本单修掉的一处自伤）：接管时写了两层、还原时若只还
    /// <c>Control.Background</c>，那颗 Border 会**永远留在橙色上** —— 绑定已经断了，
    /// 谁也不会再把颜色推回去。接管与还原用同一个入口，两层就一定是同进同出的。
    /// </para>
    /// <para>
    /// 取不到 Border（模板还没实例化）时只写 <c>Control.Background</c> 也不会抛 ——
    /// 那种情况下绑定仍然有效，会自己取到正确颜色。
    /// </para>
    /// </summary>
    private static void ApplyButtonFace(Button btn, Brush brush)
    {
        btn.Background = brush;
        try
        {
            if (VisualTreeHelper.GetChild(btn, 0) is Border surface
                && !ReferenceEquals(surface.Background, brush))
                surface.Background = brush;
        }
        catch { /* 模板还没实例化等情形一律跳过：绑定仍有效，颜色照样对 */ }
    }

    /// <summary>把一颗按钮画成「停止」形态的橙色（与安装侧 <c>PaintInstallBtn</c> 同一支橙）。</summary>
    private static void ApplyStopFace(Button btn) => ApplyButtonFace(btn, new SolidColorBrush(StopButtonColor));

    /// <summary>卸载收尾：把按钮恢复成原来的「卸载」与原底色，并复位"进行中"状态。幂等。</summary>
    private void EndUninstallState()
    {
        _uninstalling = false;
        _uninstallingPlugin = null;
        _uninstallingName = "";
        // 一次性标记跟着一起清：卸载已经结束，就不该再有"用户请求过停止"悬在那里
        // （留着会让下一次卸载的真失败被误判成"用户停的"、连重试都不做）。
        _uninstallStopRequested = false;
        var btn = _uninstallBtn;
        _uninstallBtn = null;
        var face = _uninstallBtnFace;
        _uninstallBtnFace = null;
        try
        {
            // 原底色先存后还（见 _uninstallBtnFace）：红色卸载按钮仍是红色，将来别的底色借这个入口
            // 也照样还它自己的颜色。⚠ 必须走 ApplyButtonFace 把**两层**一起还回去（理由见那边的注释）；
            // 取不到原色（没接管过）就不碰底色，免得把主题色擦成透明。
            if (btn != null)
            {
                btn.Content = "卸载";
                btn.ToolTip = null;
                if (face != null) ApplyButtonFace(btn, face);
            }
        }
        catch (Exception ex) { Logger.LogError("EndUninstallState", ex); }
    }

    /// <summary>
    /// 卸载的执行层：走 <c>RunCommandCancelableAsync</c>（不是 <c>RunCommandAsync</c>），
    /// 因为只有它会设置 <c>_runningCmd</c> —— 那是 <see cref="StopRunningCommand"/> 唯一能杀的对象。
    /// 参数与超时与原来那条完全一致，成功/失败语义不变。
    /// </summary>
    /// <param name="args">命令参数（Web 侧是 npx 的那串，桌面版是 pnpm 的那串）。</param>
    /// <param name="workDir">
    /// 工作目录；<c>null</c> = 用 <see cref="ProcessManager.WorkDir"/>（Web 侧既有行为）。
    /// ⚠ 桌面版**必须**显式传桌面版 profile：默认工作目录是 Web 侧的，
    ///   不传就等于在别人的目录里跑 <c>pnpm remove</c>。
    /// </param>
    /// <param name="usePnpm">
    /// 用 pnpm 而不是 npx。桌面版必须走 pnpm —— 官方 <c>dsh</c> CLI 拒绝 desktop profile，
    ///   那串 npx 命令压根跑不通（<see cref="PluginManager.BuildPnpmRemoveArgs"/>）。
    /// </param>
    private Task<(bool Success, string Output)> RunUninstallCommandAsync(string args,
        string? workDir = null, bool usePnpm = false)
        => RunCommandCancelableAsync(usePnpm ? "pnpm" : "npx", args,
            workDir: workDir, timeoutMs: 600000, relaxSupplyChainPolicy: true);

    private async void UninstallPlugin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not PluginManager.Plugin p) return;

        // 卸载进行中，分两种情形判 —— 判据必须是"**是不是这一条**"（IsUninstallingThis 按对象引用比对），
        // 不能只看全局的 _uninstalling：
        //   ① 点的是正在卸载的那一条的按钮 ⇒ 它已被 AdoptUninstallButton 改成「停止卸载」，
        //      此刻的语义就是"我要停下来"。
        //   ② 点的是**别的卡片**的按钮 ⇒ 它看着还是「卸载」（卡片渲染只接管 IsUninstallingThis 那一颗），
        //      那就绝不能当成停止信号 —— 否则会"停掉 A、而 B 一点没卸"，即按钮文字承诺的动作
        //      与实际执行的动作相反（本单缺陷②：用户意图被替换）。这时只如实说一句，
        //      并且**绝不静默 return**（同项目所有被拒入口都是"说一句再返回"）。
        if (IsUninstallingThis(p))
        {
            // 顺序不能反：StopRunningCommand 一返回，等命令的那条 await 马上就会带着 ok=false 继续往下跑，
            // 与安装侧 MarketInstall_Click 的停止分支同一个范式。
            _uninstallStopRequested = true;
            bool stopped = StopRunningCommand();
            AddEvent(stopped ? $"已按你的要求停止卸载「{_uninstallingName}」"
                             : $"卸载「{_uninstallingName}」已经结束了", EventKind.Warn);
            return;
        }
        // 别的卡片点「卸载」：卸载同一时刻只可能有一条在跑 ⇒ 照抄同项目那句写闸统一提示（不另编第二句文案）。
        //   与下面的 PassPluginWriteGate 是**两条互斥的触发条件**：_uninstalling 为真时走本支；
        //   _uninstalling 为假、闸被批量/更新占着时走下面那一支。同一时刻只会说出其中一句。
        if (_uninstalling)
        {
            AddEvent(PluginWriteBusyMessage, EventKind.Warn);
            return;
        }

        // ★ 插件写闸（本单缺陷①）：本方法下面要跑的 npx 会改 node_modules / pnpm-lock.yaml（整棵依赖图），
        //   与「一键更新 / 单颗更新 / 重新安装」（_updatingBusy）、「批量更新 / 批量卸载」（_pluginWriteBusy）、
        //   市场安装、回滚重装是同一类命令 ⇒ 先过统一入口。原先这里既不查闸也不占闸，于是上面任意一条
        //   在跑时卡片上这颗「卸载」照旧亮着、点得动 ⇒ 两条 npx 并发改同一份依赖图（pnpm store 锁冲突、
        //   插件清单被写坏）—— 正是本项目注释里写的后果。
        //   位置与市场安装 / 回滚那两处一致：放在**确认框之前** —— 免得用户点了确认、命令都要跑了才被告知"正忙"。
        //   顺序也刻意排在"停止卸载"那一支之后：卸载进行中时，下面那句 Begin 落的正是这道闸，
        //   若把这句提到最前面，"停止卸载"就会被自己的闸挡掉、再也点不到。
        //   闸门只有一份（PassPluginWriteGate，只查不开），被拒时它自己会说那句话，这里不另编文案、绝不静默 return。
        if (!PassPluginWriteGate()) return;

        // ★ 引擎忙碌警告（状态③才弹）：压在确认框之前、写闸之后 —— 免得用户白点一次确认。
        if (!await WarnIfEngineBusyAsync()) return;
        var r = GuardDialog.Show(
            $"卸载插件「{p.Name}」？\n\n" +
            $"将把「{p.Name}」从 DSH 的插件清单中移除（改动前会自动备份配置）。\n" +
            $"若{OccupierName}正在运行，安装可能因文件被占用而失败{StopBeforeWriteAdvice}。",
            "确认卸载插件", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (r != MessageBoxResult.OK) return;

        if (SnapshotPolicy.NeedSnapshot(GuardAction.UninstallPlugin))
            SnapshotBeforePluginChange($"DSHGuard：卸载插件 {p.Name} 前", SnapshotPolicy.KindFor(GuardAction.UninstallPlugin));
        PluginsSummaryText.Text = $"正在卸载 {p.Name}…";

        // ★ 按目标选链路：桌面版**不能**用 BuildUninstallArgs —— 那五个构造器硬写
        //   `plugin --profile web`（官方 CLI 还拒绝 desktop），点了会去动另一个 profile。
        //   桌面版改走「先改 package.json 登记、再在 profile 目录里跑 pnpm remove」。
        bool deskTarget = _ctx.IsDesktop;
        // ★ 命令名与参数同源（F-06 收尾，2026-11-05）：取 UninstallCmdFor 这**一个**真相源 ——
        //   批量卸载（MainWindow.Batch.cs）本来就是这么做的，这里原先却手写了一遍
        //   deskTarget ? "pnpm" : "npx"（同一口径两份真相）：诊断行记的命令名一旦与真正跑的命令
        //   分叉，复盘就会去查一个根本没跑过的命令。UninstallCmdFor 的分派口径与这里完全一致
        //   （DesktopTarget 与 deskTarget 都读 _ctx.IsDesktop）。
        var unCmd = UninstallCmdFor(p.Name);
        string unArgs = unCmd.Args;

        // 本单 H2 的第一道闸：包名不合法就什么都不执行（含 `..`、越界分量、空白、超长、shell 元字符）。
        //   BuildUninstallArgs 对非法包名返回空串（同一条白名单），空串再去跑命令只会得到一次无意义的失败；
        //   更糟的是 VerifyUninstalled 的 Path.Combine 不净化输入，即 `../../etc` 这类包名会让
        //   "包名非法"与"包已删除"得出同一个"目录已消失"的结论，即被读成"卸载成功"（H2 的放大器）。
        //   这里如实提示、直接返回（中性：不报成功也不报失败，什么都没改）。
        if (!PluginManager.IsValidPackageName(p.Name) || unArgs.Length == 0)
        {
            AddEvent($"未卸载插件 {p.Name}：包名不合法", EventKind.Bad);
            GuardDialog.Show(
                $"无法卸载「{p.Name}」：这不是一个合法的包名"
                + "（不能含路径分隔符、空白或特殊字符，也不能指向上级目录）。\n\n"
                + "本次没有执行任何命令、也没有改动配置文件。若这个名字来自插件清单，请检查该条目是否被改坏。",
                "包名不合法", MessageBoxButton.OK, MessageBoxImage.Warning);
            _ = RefreshPluginsAsync(true);
            return;
        }

        // 本单 H2 的核心：跑命令之前先记下"这个包原本在不在"。
        //   EvaluateUninstall 事后只看"现在目录在不在"，而"不在"包含两种情形：
        //   「本来装着、卸掉了」与「这台机器上从来就没有过」—— 事后一次目录检查分不开这两者。
        //   不记这一笔，用户在插件页对一张显示「未安装」的卡片点「卸载」（那颗按钮无条件出现在每张卡片上）、
        //   命令必然失败，却仍会报绿色「已卸载插件 X」+ 摘要写"已卸载…（重启 DSH 生效）"（H2 现场）。
        bool existedBefore = PluginManager.PackageDirExists(p.Name, TargetProfileDirOrNull);

        // 开表之后全程套 try/finally：异常路径也要收尾（本轮补的同类缺陷——卸载中途抛异常时，
        // 底部会永远停在「正在卸载插件 X（NN%）」，用户以为程序卡死。收尾那几步
        // RefreshPluginsAsync / GuardDialog.Show 都在 await 之后，任何一处抛都会跳过正常收尾）。
        // 与 UpdatePlugin_Click / ReinstallPlugin_Click 同一个范式：正常路径的成败文案留在原位、
        // 一个字不动；finally 只在"本方法开的表还开着"时补一句如实的收尾话。
        bool opOpen = false;
        try
        {
            BeginOpProgress($"正在卸载插件 {p.Name}");
            opOpen = true;
            // ★ 落入"改依赖图中"（插件写闸）：到这一句为止本方法的早退已全部走过（取消 / 包名不合法
            //   各自 return、**一个字节都不落闸**）；下面第一条 await 立刻要跑 npx —— 正是该落闸的点。
            //   与市场安装 / 回滚重装同一个范式：放在 try 内 ⇒ 与进度表同一条 finally 收尾，
            //   异常路径也一定复位（否则闸门会永远关着，此后所有插件改动都被如实拒掉）。
            BeginPluginWriteState();
            // 记下"正在卸载"并把这颗按钮变成「停止卸载」——卸载期间必须有可用的停止入口（【中 2】）
            _uninstalling = true;
            _uninstallingPlugin = p;
            AdoptUninstallButton(b, p.Name);

            // ★ 桌面版：**先跑 pnpm remove，再清 package.json 登记**（2026-10-24 现场根因修正）。
            //   旧顺序（先删登记再 pnpm）必然失败：登记刚被自己删掉，pnpm remove 只能报
            //   ERR_PNPM_CANNOT_REMOVE_MISSING_DEPS（no such dependency found），
            //   包目录一个都删不掉 —— 桌面版卸载全军覆没，还会留下"目录在、登记没了"的半卸载残局。
            //   正确顺序：pnpm remove 自己会把 dependencies 里的这一条删掉（并删包目录/锁文件项），
            //   但**不会**动 dsh.profile.bundles —— 所以 pnpm 之后再调 RemovePackageEntry
            //   清 bundles 登记（它对 dependencies 是幂等的，pnpm 删过就跳过）。
            // （Web 端没有这步：官方 CLI 的卸载命令自己管登记。）
            //
            // relaxSupplyChainPolicy：卸载同样是一次 pnpm 改动，包龄/锁文件策略一视同仁地放开
            // 走可中止的 RunUninstallCommandAsync（不是 RunCommandAsync）：
            //   只有它会设置 MainWindow._runningCmd，而那是 StopRunningCommand() 唯一能杀的对象——
            //   原来的 RunCommandAsync 从不设置它，即卸载进行中点停止只会得到"没有正在跑的命令"，
            //   而卸载其实在跑（复查【中 2】实测：用户根本停不掉）。
            // ★ 桌面版必须显式指定工作目录为桌面版 profile：RunUninstallCommandAsync 默认用
            //   ProcessManager.WorkDir（Web 侧），不指定就等于在别人的目录里跑 pnpm remove。
            var (cmdOk, output) = deskTarget
                ? await RunUninstallCommandAsync(unArgs,
                    workDir: GuardPaths.ProfileDirFor(GuardTarget.Desktop), usePnpm: true)
                : await RunUninstallCommandAsync(unArgs);

            // pnpm 之后清登记，但只在「pnpm 成功」或「pnpm 说清单里本来就没有这个包」时清：
            //   · pnpm 成功 ⇒ dependencies 已被 pnpm 删掉，这里补删 bundles 登记，收尾干净；
            //   · MISSING_DEPS（幽灵残局：登记早没了、目录可能还在）⇒ 幂等空操作，
            //     目录还在不在交给下面的磁盘判定如实说话；
            //   · 其它失败（文件锁等）⇒ **不动登记** —— 否则又造出"登记没了、包还在"的半卸载，
            //     下次重试永远 MISSING_DEPS。留着登记，重试才走得通。
            //   清不动登记只如实报告（包体去留以磁盘判定为准）：残留的 bundles 登记会让桌面版
            //   把它列进 skippedBundles，重试一次卸载即可收尾。
            bool missingDeps = PluginManager.LooksLikePnpmCannotRemoveMissingDeps(output);
            if (deskTarget && (cmdOk || missingDeps))
            {
                var (entryOk, entryDetail) = PluginManager.RemovePackageEntry(
                    GuardPaths.ProfileDirFor(GuardTarget.Desktop), p.Name, "desktop-uninstall");
                if (!entryOk)
                {
                    Logger.NoteDiagnosis($"桌面版卸载 {p.Name}：卸载命令已执行，但清理插件清单登记未成功。{entryDetail}");
                    AddEvent($"插件 {p.Name} 的清单登记未能清理（包体去留以磁盘判定为准，可重试一次卸载收尾）", EventKind.Warn);
                }
            }

            // 成败判据 = 磁盘事实，不是命令退出码（与批量卸载同一口径，见 BatchUninstall_Click 顶部那段）。
            //   为什么：pnpm 在 Windows 上常因"目录不是空的 (os error 145)"/"另一个程序正在使用此文件
            //   (os error 32)"/依赖构建脚本失败而返回非零，包其实已经删掉了，即只看退出码就会弹
            //   「卸载失败」，而用户去插件页一看插件已经没了（本轮用户报告的误报，就是这个）。
            //   EvaluateUninstall 是三态：原本就没装（existedBefore=false），即「无需卸载」这个中性结论；
            //   原本装着、目录确实不在则判成功（哪怕退出码非零）；原本装着、目录还在则判失败（哪怕退出码是 0，
            //   事实优先）；判不了（包名/目录为空/包名非法）才如实回落命令退出码。
            // ★ 判定必须对着**同一个 profile**：桌面版传桌面 profile 目录 —— 传 null 会落到 Web 侧
            //   的目录与清单上，用 Web 的事实给桌面版的卸载下结论（2026-10-24 现场：桌面版包
            //   目录明明还在，判定却拿 Web 侧报"包目录已消失、清单读不出"，结论与事实互换）。
            string? verdictProfileDir = deskTarget ? GuardPaths.ProfileDirFor(GuardTarget.Desktop) : null;
            var verdict = PluginManager.EvaluateUninstall(p.Name, cmdOk, verdictProfileDir, existedBefore);

            // 「被用户停止」与「命令失败」必须分开（与安装侧同一套判据，复查【中 2】）：
            // StopRunningCommand 杀掉进程后退出码必然非零、ok 也是 false —— 只看这两个就会落进
            // 下面那条重试分支，表现成"点了停止，它反而重新卸一次"。
            // 标记由"点停止"那一处落下（先落标记、再杀进程），这里消费一次。
            bool userStopped = ConsumeUninstallStopRequest();

            // 兜底重试：命令退出码非零、包还在、且不是用户停的，即万一 pnpm 不认
            // --config.minimumReleaseAge=0，去掉它原样再试一次（环境变量仍然注入：真正生效的是它）。
            // 包已经不在了不重试 —— 那就是"命令报了非零、其实卸干净了"那一支，再跑一次纯属多余。
            // 被用户停止的也不重试 —— 他已经明确不要这次卸载了。
            // 「原本就没装」（verdict.Unnecessary）时这一支天然不重试：EvaluateUninstall 那一支给的
            //   Removed=false，而 ShouldRetryUninstallAfterFailure 要求 removed 为假才重试，即
            //   没有可卸的东西时绝不会再跑一遍、白等一个 600 秒超时（不必改那个纯函数的判据）。
            // MISSING_DEPS 时不重试：同一条命令重跑只会再报一次"清单里没有这个包"，白等一轮。
            if (ShouldRetryUninstallAfterFailure(cmdOk, verdict.Removed, userStopped) && !missingDeps)
            {
                Logger.Log($"卸载插件 {p.Name} 首次失败且包目录还在，去掉策略覆盖参数重试。输出：{Shorten(output, 300)}");
                // 重试同样要带上目录与 pnpm（桌面版）—— 否则会退回 npx 在 Web 侧目录里空跑一次。
                var (cmdOk2, output2) = deskTarget
                    ? await RunUninstallCommandAsync(PluginManager.WithoutPolicyOverride(unArgs),
                        workDir: GuardPaths.ProfileDirFor(GuardTarget.Desktop), usePnpm: true)
                    : await RunUninstallCommandAsync(PluginManager.WithoutPolicyOverride(unArgs));
                output = output2 + "\n（首次输出）" + output;
                cmdOk = cmdOk2;
                verdict = PluginManager.EvaluateUninstall(p.Name, cmdOk, verdictProfileDir, existedBefore);
            }

            bool ok = verdict.Removed;
            bool unnecessary = verdict.Unnecessary;      // 操作前本机就没有这个包 -> 中性档（本单 H2）
            // ★ 半卸载档（本单新增）：包目录确实已删掉、但插件清单里仍登记着它 —— 它不是成功，
            //   也不等于"什么都没发生"。后面每一处文案都单列这一档，旧档一字不动。
            bool halfDone = verdict.HalfDone;
            // 记账：只在**"真卸干净"这一档**（ok = verdict.Removed 为真）删掉该包的两条记录 —— 判据就是上面这个 ok，
            //   不另立一套"成没成"的判法（本项目要求判据只留一份）。
            //   为什么只有这一档能盖章：verdict 是四态结论（EvaluateUninstall），ok 只在 UninstallOutcome.Clean
            //   ——"包目录没了 **且** 清单里那一条也没了"—— 时为真；其余各档 ok 一律为假：
            //     · 半卸载（目录没了、清单里仍登记着，下次任何一次安装都会把它装回来）：不是成功，删记录等于
            //       把这次的"没卸干净"记成一次成功卸载 —— 正是本项目刚修过的"谎报成功"那类错误；
            //     · 没卸掉（目录还在）/ 判不了（清单读不出来）：都没卸干净，同上；
            //     · 「无需卸载」这个中性档（操作前本机就没有这个包）：本来就没有记录，更不该在这一档动账目；
            //     · 用户主动停止：命令没跑完，这次的结论本来就不可信（下面的三支文案也把它与成败分开），一律不删。
            //   包名取 p.Name（= PluginManager.Scan 读清单 dependencies 时那个键，见 PluginManager.cs:759/763）：
            //   与本地插件页读记账用的键（SortDataOf 传的也是 p.Name）**同一个**，不是任何显示名。
            if (!userStopped && ok)
                PluginTimes.Remove(p.Name);
            EndOpProgress(userStopped ? UninstallStoppedMessage
                                      : (ok ? $"插件 {p.Name} 已卸载"
                                            : unnecessary ? $"插件 {p.Name} 无需卸载"
                                                          : $"插件 {p.Name} 卸载失败"));

            // 留证：结论与依据都落盘（Logger.Log 是空实现，真落盘要走 NoteDiagnosis）。
            Logger.Log($"卸载插件 {p.Name}: 命令退出码0={cmdOk} 用户停止={userStopped} "
                     + $"磁盘判定={(verdict.Measured ? "可判" : "不可判")} 判成功={ok}\n{output}");
            // ★ 落盘取证改用唯一入口（本单新增）：一次给全「包名 · 目录状态 · 清单状态 · 结论」
            //   四样 —— 半卸载（目录没了、清单还在）在这条里可查，事后能复盘"到底卸干净没有"。
            //   ⚠ 原来那一块记的信息一条都没丢，逐条对照（旧块是被本行**替换入口**，不是少记信息）：
            //     · 「**用户主动停止**」      -> 传参 userStopped ⇒ 该文本带「· **用户主动停止**」
            //     · 「命令退出码0=」          -> 该文本原样带「命令退出码0=…」
            //     · 「磁盘判定=可判/不可判」  -> 「包目录判不了」/「包目录仍在」/「包目录已消失」
            //     · 「无需卸载 / 判成功 / 判失败」-> 结论=「无需卸载（操作前本机就没有）」/「真卸干净」/「没卸掉」，
            //        半卸载另给「**半卸载：目录没了、清单还在**（下次安装会装回来）」
            //     · 「依据：{verdict.Note}」  -> 该文本末尾原样带上
            //   ⇒ 旧块末支括号里那句"（用户报告的误报即此）"讲的是**修误报的历史由来**，不是本次卸载的
            //     事实或依据；"事实优先、命令非零也判成功"的说明仍留在上面 RunUninstallCommandAsync
            //     那一段注释里，此处不再重复一句。
            Logger.NoteDiagnosis(PluginManager.UninstallEvidenceText(p.Name, verdict, userStopped));
            // ⚠ 统一取证文本拿不到、而旧块确实记了的两件事，逐字补记（**不删原有信息**）：
            //   ① 被用户停止时"本次未完成、且不重试"——那是后续不会再跑命令的事实，事后排查要看得见；
            //   ② 命令退出码非零却判成功时的"不报失败"——用户报告的误报正是这一支，别让它失去痕迹。
            //   两条都只是**新增**一行日志，判据、界面文案与旧分支一概不动。
            if (userStopped)
                Logger.NoteDiagnosis($"卸载「{p.Name}」：**用户主动停止**，本次未完成（不重试）。");
            else if (ok && !cmdOk)
                Logger.NoteDiagnosis($"卸载「{p.Name}」：**命令退出码非零，但包目录已消失 ⇒ 判成功、不报失败**（用户报告的误报即此）。");

            // 摘要栏与失败弹窗都不再摆原始命令输出 ⇒ 全文必须能在日志里拿到：
            //   常规失败（退出码非零）由命令层 NoteCommandResult 落盘；
            //   这里补一条同款诊断，兜住"退出码 0、包目录却还在"与命令超时这类命令层不落盘的情形。
            //   只覆盖"真失败"这一支：用户停止 / 无需卸载各自已有中性结论文案，不再多记一份输出。
            if (!ok && !unnecessary)
                LogPluginCmdFailure($"插件卸载失败 {p.Name}", unCmd.Exe, unArgs, output);

            // 事实优先：命令报了非零、包却确实没了，即文案照实说"已卸载"（别再报"失败"，
            // 用户回插件页一看插件没了，那个弹窗就是本轮报告的误报）。
            // 真没卸掉时才说失败，且原因写磁盘事实（"包目录还在"），命令输出只作补充。
            // ★ 半卸载档（本单新增）：旧句在能判磁盘时一律说"包目录还在"，而半卸载的定义正是
            //   **包目录已经没了**（只是清单里还留着登记）⇒ 旧句与事实相反，用户看着"目录还在"
            //   却被告知失败、完全不知怎么办。只**新增**这一档：下面两行旧文案与缩进逐字节保持原样。
            string failReason = halfDone
                ? "包文件已删掉，但插件清单里仍留着它这一条记录"
                : verdict.Measured
                ? "包目录还在，未卸载成功"
                : "核对不了本机状态，按操作结果判为失败";
            // 三支：用户停止 / 卸掉了 / 没卸掉。被停止绝不报成"卸载失败" ——
            // 那是用户自己的要求，报成红色失败就是又一次"文案与事实打架"（复查【中 2】配套）。
            // 三支 + 一支中性（本单 H2）：用户停止 / 卸掉了 / 无需卸载 / 没卸掉。
            // 「无需卸载」必须单独一档：它不是成功（谎报"已卸载"正是 H2 那条缺陷），也不是失败（什么都没坏）。
            AddEvent(userStopped ? UninstallStoppedMessage
                                 : unnecessary ? $"无需卸载插件 {p.Name}（本机本来就没有安装它）"
                                               : halfDone ? $"插件 {p.Name} 未卸干净（清单里仍有登记，下次安装会装回来）"
                                               : (ok
                                                   ? (cmdOk ? $"已卸载插件 {p.Name}"
                                                            : $"已卸载插件 {p.Name}（命令报了非零，包已确认删掉）")
                                                   : $"卸载插件失败：{p.Name} · {failReason}"),
                // 卸载是破坏性动作：成功 = 橙色（与同文件上面「停用 = 橙色」同一口径），失败 = 红色。
                // 这里原来是三元两侧同为 EventKind.Bad（成功也标成失败红，等于三元白写了）。
                // 全库正则扫「三元两侧同值」时唯一命中就是这一行（对抗性复查【低 1】）。
                // 这不是恢复用户已撤回的 Destructive 档：不加新档位、不动别处颜色，只修这一处笔误。
                // 「被用户停止」也走橙色：那是用户自己的要求，不是失败（写死 Bad 会又一回"文案与事实打架"）。
                // 「无需卸载」= 灰白（Info）：什么都没发生，既不该染成橙色成功、也不该染成红色失败。
                unnecessary ? EventKind.Info
                            : ok || userStopped ? EventKind.Warn : EventKind.Bad);
            PluginsSummaryText.Text = userStopped
                ? $"{UninstallStoppedMessage}：{p.Name} 未卸载"
                : unnecessary
                    ? $"无需卸载 {p.Name}：本机本来就没有安装它（未执行任何删除）"
                    : halfDone
                        ? $"未卸干净 {p.Name}：包已删、清单里还有登记"
                        : (ok
                            ? $"已卸载 {p.Name}（{RestartVerb}生效）"
                            : $"卸载失败：{failReason}");
            if (userStopped)
                GuardDialog.Show($"{UninstallStoppedMessage}。\n\n"
                    + $"「{p.Name}」已改动的部分（若命令写到一半）不会回滚；"
                    + "插件清单与包目录保持当前状态，可点「刷新」查看。",
                    "已停止卸载", MessageBoxButton.OK, MessageBoxImage.Information);
            else if (unnecessary)
                GuardDialog.Show(
                    $"「{p.Name}」在本机没有安装，无需卸载。\n\n"
                    + "插件卡片显示「未安装」即表示本机没有它 —— 本次没有执行任何删除，也没有改动配置文件。\n"
                    + "若它本就不该出现在插件清单里，请在该清单文件中手工确认这一条。",
                    "无需卸载", MessageBoxButton.OK, MessageBoxImage.Information);
            // ★ 半卸载档（本单新增，压在"失败"那一支**之前**）：它不是"插件仍在本机、可直接重试"
            //   那种失败 —— 包其实已经删掉了，缺的是清单里那一条记录 ⇒ 必须给"下一步怎么办"，
            //   文案走唯一入口 HalfUninstallAdvice（中性、不含命令行/网址/内部标识/盘符路径）。
            else if (halfDone)
                GuardDialog.Show(PluginManager.HalfUninstallAdvice(p.Name), "卸载未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
            else if (!ok)
                GuardDialog.Show($"卸载失败：{failReason}。\n\n" +
                    $"插件仍在本机，可直接重试（若{OccupierName}正在运行，可能因文件被占用而失败：{StopAdviceVerbFor(_ctx.Target)}）。\n\n" +
                    PluginManager.SupplyChainRelaxHint + "\n\n" +
                    LogPromise("详细输出已记入日志，可在「日志」页查看。"),
                    "卸载失败", MessageBoxButton.OK, MessageBoxImage.Warning);

            await RefreshPluginsAsync(true);
        }
        // 收尾必须两条都走：进度表（异常时兜底）与卸载状态/按钮复位。
        // EndUninstallState / EndPluginWriteState 都幂等 —— 任何异常路径都不漏复位。
        finally
        {
            EndOpProgressIfOpen(opOpen, $"「{p.Name}」卸载中断");
            EndUninstallState();
            EndPluginWriteState();      // ← 写闸与上面那条同一条 finally 收尾：异常路径也一定复位
        }
    }

    /// <summary>
    /// 「重新安装」（损坏态专用）：先清理半截安装残留，再按清单声明重装。
    /// 目标一律走 <see cref="UpdateArgsFor"/> / <see cref="PluginManager.BuildAddSourceArgs"/> 的既有唯一入口
    /// （npm 源则用清单声明里的版本；git 源则用仓库地址），白名单/越界拒绝时如实提示、绝不执行命令。
    /// </summary>
    private async void ReinstallPlugin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not PluginManager.Plugin p) return;

        // 重入闸（本轮修）：本方法开头那条 npx 与「一键更新 / 卡片上单颗更新」跑的是同一条命令、
        // 动的是同一份 node_modules / pnpm-lock.yaml，即三条路径共用一个闸。
        // 闸门只有一份（PassUpdateGate），被拒时它自己会说一句"正在更新中"，绝不静默无反应。
        // 位置与另两处一致：放在确认框之前 —— 免得用户点了确认、命令都要跑了才被告知"正在更新中"。
        // 注意它只查不开；真正的闸门落在下面"立刻要跑命令"那一句（BeginUpdatingState）。
        if (!PassUpdateGate()) return;

        // ★ 缺 Git 闸门（唯一入口）：清单里这条声明是 git 源、而本机 PATH 里确实没有 git
        //   ⇒ 不执行任何命令，当面说清缺什么。位置与上面那道闸一致：压在**确认框之前**
        //   （免得用户点了确认、残留目录都清干净了才被告知缺东西），也压在半截安装清理之前
        //   —— 拦下即一个字节都不动磁盘，直接 return（此刻写闸只查未开，不留悬挂状态）。
        // 清单声明在这里取一次，下面构造安装目标时复用（不在两处各读一次盘）。
        string depSpec = PluginManager.DepSpec(p.Name, TargetProfileDirOrNull);
        if (BlockedForMissingGit(p.Name, depSpec, "重新安装插件"))
        {
            GuardDialog.Show(GitMissingDialogText(p.Name), "重新安装插件", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // ★ 引擎忙碌警告（状态③才弹）：压在确认框之前、两道闸之后 —— 免得用户白点一次确认。
        if (!await WarnIfEngineBusyAsync()) return;
        var r = GuardDialog.Show(
            $"重新安装插件「{p.Name}」？\n\n" +
            "检测到上次安装留下了一份不完整的目录 —— 将先把它清理干净，再按插件清单重新安装。\n" +
            $"若{OccupierName}正在运行，清理与安装可能因文件占用失败{StopBeforeWriteAdvice}。",
            "重新安装插件", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (r != MessageBoxResult.OK) return;

        // 半截安装自愈（唯一入口）：越界/清理失败，即中止并如实提示（建议先停引擎）
        if (!EnsureNotBrokenInstall(p.Name, out string brokenNote, _ctx.Target))
        {
            GuardDialog.Show(brokenNote, "重新安装插件", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 安装目标：清单声明是 git 源，即走来源 spec；否则按包名 + 清单里的版本段装回
        //（depSpec 已在方法开头取过一次：上面的缺 Git 闸门要用它，这里不再重复读盘）
        // ★ 2.0.0：按目标选链路
        var cmd = ReinstallCmdFor(p);
        if (cmd.IsEmpty)
        {
            GuardDialog.Show(
                $"无法为「{p.Name}」确定合法的安装来源，本次未执行任何命令。可以在「寻找插件」里手动安装。",
                "重新安装插件", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 开表之后全程套 try/finally：异常路径也要收尾（本轮修的缺陷——重装中途抛异常时，
        // 底部会永远停在「正在重新安装插件 X（NN%）」，用户以为程序卡死）。
        // 上面的正常收尾文案留在原位，一个字不动；finally 只在"本方法开的表还开着"时补一句如实的收尾话。
        bool opOpen = false;
        try
        {
            BeginOpProgress($"正在重新安装插件 {p.Name}");
            opOpen = true;
            // 落入"更新中"（重入闸 + 「一键更新」按钮压灰）：与另两处同一个范式。
            //   为什么落在这里而不是确认框正后面：本方法在 try 之前还有两处早退
            //   （半截残留清理未通过 / 定不出合法安装来源）——那里各自 return，不落闸；
            //   若把 BeginUpdatingState 提到它们前面，这两条早退就绕过了 finally，即闸门永远关着。
            //   到这里早退已全部走过，下面第一句 await 立刻要跑 npx，正是该落闸的点；
            //   放在 try 内，即与进度表同一条 finally 收，异常路径也一定复位。
            BeginUpdatingState();
            PluginsSummaryText.Text = $"正在重新安装「{p.Name}」（{TargetLabel}）…";
            bool reinstallCommitRequired = RegistryInstallNeedsCommitProof(depSpec, p.Name, cmd.ProfileDir);
            var (cmdOk, output) = await RunPluginCmdAsync(cmd, ensureBundle: p.Name, cancelable: false, timeoutMs: 180000,
                requireRegistryManifestAfter: reinstallCommitRequired, stallTimeoutMs: 45000);
            bool reinstallCommitted = false;
            string reinstallCommitDetail = "";
            if (reinstallCommitRequired)
                reinstallCommitted = PnpmRegistryManifestLooksCommitted(p.Name,
                    cmd.ProfileDir!, out reinstallCommitDetail);
            bool okFinal = reinstallCommitRequired
                ? reinstallCommitted
                : (cmdOk || PluginManager.HasDependency(p.Name, cmd.ProfileDir));
            if (reinstallCommitRequired)
                Logger.NoteDiagnosis($"重新安装 {p.Name}：命令={cmdOk}、四方提交={reinstallCommitted}；{reinstallCommitDetail}");
            // 记账：只在**这一档**（okFinal 为真）盖"订阅时间"章 —— 判据就是上面这个 okFinal，
            //   不另立一套"成没成"的判法（本项目要求判据只留一份）。
            //   桌面版 registry 重装要求四方完整提交；Web 与 git 源保留命令/清单回读口径。
            //   其余各档 okFinal 均为假：没装完整，盖了就是记账撒谎。
            //   ⚠ 刻意**不清** Updated 列（本鲸裁决）：那两列记的是两件独立的事实 —— 订阅时间 = 什么时候装的，
            //   更新时间 = 什么时候更新过；重装不改变"上次更新是什么时候"这个事实。反过来清掉它，
            //   界面会从"有更新时间"变成"从没更新过"，等于替用户抹掉一条真发生过的记录。
            //   （两列一起删只发生在**卸载**那一路：见 PluginTimes.Remove，那时旧记录整体失效。）
            //   包名取 p.Name（= PluginManager.Scan 读清单 dependencies 时那个键，见 PluginManager.cs:759/763）：
            //   与本地插件页读记账用的键（SortDataOf 传的也是 p.Name）**同一个**，不是任何显示名。
            //   时间格式照 VersionMemory.Now()（yyyy-MM-dd HH:mm）的写法直接给出：它就是记账模块写入的格式，
            //   而那个方法是 private，不去改 VersionMemory。
            if (okFinal)
                PluginTimes.StampSubscribed(p.Name, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            EndOpProgress(okFinal ? $"「{p.Name}」已重新安装" : $"「{p.Name}」重新安装失败");
            AddEvent(okFinal ? $"已重新安装插件 {p.Name}" : $"重新安装插件失败：{p.Name}",
                okFinal ? EventKind.Good : EventKind.Bad);
            Logger.Log($"重新安装 {p.Name}: 命令={cmdOk} 清单判定={okFinal}\n{output}");
            if (!okFinal)
            {
                // 弹窗不再摆原始命令输出；全文落异常日志（Logger.Log 是空实现，必须走 NoteDiagnosis）。
                // 常规失败由命令层记过，这里补一条兜住超时 / "退出码 0 但清单里没有"这类不落盘的情形。
                LogPluginCmdFailure($"重新安装失败 {p.Name}", cmd.Exe, cmd.Args, output);
                string pnpmFailureHint = PluginManager.PnpmFailureHint(output);
                GuardDialog.Show((reinstallCommitDetail.Length > 0 ? "提交核对：" + reinstallCommitDetail + "\n\n" : "")
                    + (pnpmFailureHint.Length > 0 ? pnpmFailureHint + "\n\n" : "")
                    + PluginManager.SupplyChainRelaxHint + "\n\n"
                    + LogPromise("详细输出已记入日志，可在「日志」页查看。"),
                    "重新安装失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            await RefreshPluginsAsync(true);
            if (okFinal) await OfferRestartAsync($"重新安装插件 {p.Name}");
        }
        finally
        {
            EndOpProgressIfOpen(opOpen, $"「{p.Name}」重新安装中断");
            EndUpdatingState();     // ← 本轮修：与进度表同一条 finally 收尾，异常路径也一定还原按钮、复位闸门
        }
    }


    // ══════════════ 路径：启动时应用 + 「自动配置」按需探测 ══════════════
    /// <summary>
    /// 启动时只把设置中保存的自定义路径应用到 GuardPaths。
    /// 首次启动不弹窗，路径识别改由「设置 -> 路径」页的「自动配置」按钮按需触发。
    /// </summary>
    private void ApplySavedPaths()
    {
        try
        {
            GuardPaths.Apply(_settings.PathLogs, _settings.PathSnapshots, _settings.PathProfile,
                             _settings.PathDesktopInstall, _settings.PathDesktopProfile);
            SilentDependencyHint();
        }
        catch (Exception ex) { Logger.LogError("ApplySavedPaths", ex); }
    }

    /// <summary>
    /// 启动时的静默依赖提示：缺少 node / npx / 配置文件或缓存时，
    /// 只在状态页「最近事件」留一行并指向「设置 -> 路径 -> 自动配置」，不弹出对话框。
    /// </summary>
    private void SilentDependencyHint()
    {
        var hintTarget = _ctx.Target;
        string targetProfileDir = GuardPaths.ProfileDirFor(hintTarget);
        _ = Task.Run(() =>
        {
            try
            {
                var miss = new List<string>();
                AdoptUserNodeDir();
                // 这里只用于自己人检查 miss 里缺的是哪一类（下面按 node 判定要不要装运行环境），
                // 不进任何界面文案：事件栏用的是下面那句中文，故可继续用内部分类名。
                if (!CommandExists("node")) miss.Add("node");
                if (!CommandExists("npx")) miss.Add("runtime");
                if (!File.Exists(Path.Combine(targetProfileDir, "package.json"))) miss.Add("首次初始化");
                if (hintTarget == GuardTarget.Web && !DshBodyPresentNow()) miss.Add("DSH 本体");
                if (miss.Count == 0) return;

                // 全新机器缺 package.json 属于「还没第一次启动过引擎」，不是故障：只给 Info 一条，Bad 留给真缺件
                bool hardMiss = miss.Contains("node") || miss.Contains("runtime");
                if (ProfileReset.LooksBrandNew(targetProfileDir) && !hardMiss)
                {
                    AddEvent("这台机器还没启动过引擎：首次启动会自动完成初始化并下载所需文件，无需处理", EventKind.Info, hintTarget);
                    Dispatcher.Invoke(() => RefreshStatusEvents());
                    return;
                }

                // 去重：node 与 npx 都缺时它们是同一个「运行环境」，不该在事件栏里报两遍
                AddEvent("⚠ 依赖检查未通过（缺：" + string.Join("、", miss.Select(RuntimeCheckLabel).Distinct()) + "）—— 可点「设置 → 路径 → 自动配置」查看详情",
                    EventKind.Bad, hintTarget);
                Dispatcher.Invoke(() => RefreshStatusEvents());

                // 缺的正好是运行环境，则回到 UI 线程问一句、一键装好（开包即用的关键一步）
                if (miss.Contains("node") || miss.Contains("runtime"))
                {
                    Dispatcher.Invoke(async () =>
                    {
                        if (await EnsureNodeAsync(interactive: true))
                            AddEvent("运行环境已就绪", EventKind.Good, hintTarget);
                    });
                }
            }
            catch (Exception ex) { Logger.LogError("SilentDependencyHint", ex); }
        });
    }

    /// <summary>
    /// 把「依赖检查」用的内部分类名翻成用户看得懂的说法（纯函数，便于自检）。
    /// 为什么要一层映射：缺件判断必须按内部分类名比对（<see cref="SilentDependencyHint"/> 里
    /// "缺的是不是运行环境"决定要不要弹一键安装），但事件栏是用户可见的 ——
    /// 直接把这几个名字拼上去就是把实现细节摆到台面上（node / npx 这类工具名用户并不需要）。
    /// </summary>
    internal static string RuntimeCheckLabel(string key) => key switch
    {
        "node" => "运行环境",
        "runtime" => "运行环境",
        _ => key                                   // 「DSH 配置文件」「DSH 本体」等本就是人话，原样用
    };

    /// <summary>
    /// 「DSH 本体装没装」的唯一判据：**Web 版或桌面版，任一侧存在即算装好**。
    ///
    /// ⚠ 为什么不能再用 <c>VersionInfo.GetCurrentVersion() == "未知"</c> 来判定（2.2.3 修的缺陷）：
    /// <see cref="VersionInfo.GetCurrentVersion"/> 只读 npx 缓存
    /// （<c>%LOCALAPPDATA%\npm-cache\_npx\*\node_modules\@deepseek-ai\dsh\package.json</c>），
    /// 而**桌面版用户根本没跑过 npx**，那份缓存目录压根不存在 ⇒ 恒为「未知」⇒
    /// 每次启动都在事件栏误报「依赖检查未通过（缺：DSH 本体）」，界面同时却显示「桌面版正在运行」。
    /// 更糟的是点「自动配置」也修不好 —— 那条分支用的是同一个判据。
    ///
    /// 「版本号读不到」和「本体没装」是两件不同的事，依赖检查问的是后者。
    /// 这与 <see cref="DesktopDetector.ReadVersion"/> 里早就写下的警告是同一条：
    /// npx 缓存里的 web 引擎版本与桌面版完全无关。
    ///
    /// 纯函数：两个输入都由调用方取好，自检可直接构造四种组合。
    /// </summary>
    /// <param name="desktopInstallDir">桌面版安装目录（可为空/无效，由 <see cref="DesktopDetector.LooksInstalled"/> 兜住）</param>
    /// <param name="cachedVersionCount">npx 缓存里发现的 dsh 版本数（<c>ListCachedVersions().Count</c>）</param>
    internal static bool DshBodyPresent(string? desktopInstallDir, int cachedVersionCount)
        => cachedVersionCount > 0 || DesktopDetector.LooksInstalled(desktopInstallDir);

    /// <summary>
    /// 取真实输入（设置里的桌面版目录 → 回落注册表探测；npx 缓存列表）再交给纯函数判定。
    ///
    /// 判不出来时返回 <c>true</c>（**失败放开**）：这是一条启动提示，不是启动闸门；
    /// 探测过程出 IO 异常时宁可静默放过，也不要在用户桌上凭空造一条「缺 DSH 本体」的假告警
    /// —— 假告警比漏报更伤，用户会开始无视事件栏，真正缺件时也看不见了。
    /// </summary>
    private bool DshBodyPresentNow()
    {
        try
        {
            string dir = _settings.PathDesktopInstall;
            // 留空 = 自动探测（含注册表）：本机桌面版装在 D:\Applications\ 这类自定义位置，
            // 只查固定候选目录是找不到的，必须允许走注册表。
            if (string.IsNullOrWhiteSpace(dir)) dir = DesktopDetector.DetectInstallDir();
            return DshBodyPresent(dir, VersionInfo.ListCachedVersions().Count);
        }
        catch (Exception ex) { Logger.LogError("DshBodyPresentNow", ex); return true; }
    }

    /// <summary>
    /// 「自动配置」按钮：一次点击做完两侧的事 —— Web 侧重新识别各目录并清掉失效路径、
    /// 桌面版查找安装目录与 profile 目录，最后连同依赖检查一起汇报。
    /// （原先分成「自动探测」「自动配置」两颗，各管一半、还要按两次，已合并。）
    /// </summary>
    private void AutoConfig_Click(object sender, MouseButtonEventArgs e) => RunAutoConfigure();

    /// <summary>
    /// 「自动配置」里的桌面版那一半：查安装目录 + 确认 profile 目录。
    ///
    /// 返回一句给人看的结论（空串 = 无需说明）。只改内存里的 <c>_settings</c>，
    /// 写盘由调用方统一 <c>Save()</c> —— 与 Web 侧 <c>ResetIfStale</c> 同一条收口路径。
    ///
    /// 两条刻意的克制：
    ///   · 安装目录**只填空着的框**：探测不到就如实说"未找到"，绝不覆盖用户手填的路径；
    ///   · profile 目录留空即回落默认（<c>~/.dsh/profiles/desktop</c>），不因为目录不存在就擅自清空。
    /// </summary>
    private string ConfigureDesktopPaths()
    {
        try
        {
            var parts = new List<string>();

            // ① 安装目录：已有设置就沿用，没设置才去探测
            if (!string.IsNullOrWhiteSpace(_settings.PathDesktopInstall))
            {
                parts.Add(Directory.Exists(_settings.PathDesktopInstall)
                    ? "沿用你原先设置的目录"
                    : "原设置的目录不存在了，已恢复为自动探测");
                if (!Directory.Exists(_settings.PathDesktopInstall))
                    _settings.PathDesktopInstall = "";
            }

            if (string.IsNullOrWhiteSpace(_settings.PathDesktopInstall))
            {
                string found = DesktopDetector.DetectInstallDir();
                if (found.Length > 0)
                {
                    _settings.PathDesktopInstall = found;
                    parts.Add("已找到安装目录");
                }
                else
                {
                    parts.Add("未找到桌面版（注册表与常见安装位置都没有），可手动选择安装目录");
                }
            }

            // ② profile 目录：留空即走默认，只校验已填的那个还在不在
            string deskProfile = _settings.PathDesktopProfile;
            if (string.IsNullOrWhiteSpace(deskProfile))
            {
                parts.Add("插件目录留空，使用默认位置");
            }
            else if (!Directory.Exists(deskProfile))
            {
                parts.Add("插件目录原设置的路径不存在了，已恢复为默认位置");
                _settings.PathDesktopProfile = "";
            }
            else
            {
                parts.Add("插件目录沿用你原先设置的目录");
            }

            return "· DSH 桌面版：" + string.Join("；", parts);
        }
        catch (Exception ex)
        {
            Logger.LogError("ConfigureDesktopPaths", ex);
            return "· DSH 桌面版：识别时出了问题，原因已记入日志";
        }
    }

    private void RunAutoConfigure()
    {
        try
        {
            var notes = new List<string>();

            // ① 自定义路径失效时恢复为自动（留空即每次按程序位置推算，程序移动后仍然有效）
            void ResetIfStale(string label, string path, Action clear)
            {
                if (string.IsNullOrWhiteSpace(path)) return;          // 本来就是自动
                // 只说结论，不把盘符路径抄进弹窗正文（这一处不是「设置 → 路径」页的编辑框）
                if (Directory.Exists(path)) { notes.Add($"· {label}：沿用你原先设置的目录"); return; }
                clear();
                notes.Add($"· {label}：原设置的目录不存在了，已恢复为自动探测");
            }

            ResetIfStale("日志目录", _settings.PathLogs, () => _settings.PathLogs = "");
            ResetIfStale("快照目录", _settings.PathSnapshots, () => _settings.PathSnapshots = "");
            ResetIfStale("配置文件", _settings.PathProfile, () => _settings.PathProfile = "");

            // ② 桌面版：查找安装目录 + 确认 profile 目录（与 Web 侧合并进同一次"自动配置"）
            //
            // 安装目录：查系统卸载登记 + 常见安装位置。**只填空着的框** —— 用户可能手工解压/绿色版，
            //   注册表里本来就没有，覆盖掉他手填的路径等于把已有配置弄丢（1.5 起既定的行为，不动）。
            string desktopNote = ConfigureDesktopPaths();
            if (desktopNote.Length > 0) notes.Add(desktopNote);

            _settings.Save();

            // ③ 重新应用并刷新显示
            // ⚠ 必须走**五参**重载：三参重载会把桌面版两项回落成默认值，
            //   即上一步刚探测到的安装目录会被这一行抹掉（两颗按钮并存时正是因此互相打架）。
            GuardPaths.Apply(_settings.PathLogs, _settings.PathSnapshots, _settings.PathProfile,
                             _settings.PathDesktopInstall, _settings.PathDesktopProfile);
            RefreshEnvInfo();

            // ④ 依赖检查（改为手动触发）
            var missing = new List<string>();

            if (!CommandExists("node"))
                missing.Add("· 未找到运行环境：点「一键启动引擎」会提示自动安装");
            if (!CommandExists("npx"))
                missing.Add("· 运行环境不完整：缺少运行引擎所需的基础组件，点「一键启动引擎」会重新安装");

            // 桌面版的插件管理不走 dsh CLI（官方拒绝 desktop profile），改成直接改 package.json
            //   再在 profile 目录里跑 pnpm ⇒ pnpm 是桌面版这一侧的硬依赖，缺了就明说缺什么。
            //   只在"桌面版目录确实存在"时才报：用户没装桌面版，不该被这一条打扰。
            if (Directory.Exists(GuardPaths.DesktopProfileDir) && !CommandExists("pnpm"))
                missing.Add("· 未找到 pnpm：管理桌面版插件需要它，安装或更新桌面版插件会失败");

            bool brandNew = ProfileReset.LooksBrandNew(GuardPaths.ProfileDir);
            if (!brandNew)
            {
                if (!File.Exists(Path.Combine(GuardPaths.ProfileDir, "package.json")))
                    missing.Add("· 尚未完成初始化：请先启动一次引擎，本程序会自动完成初始化");

                if (!DshBodyPresentNow())
                    missing.Add("· 尚未下载 DSH 本体\n" +
                                "  首次启动引擎会联网下载，请保持网络可用");
            }

            bool snapMissing = !Directory.Exists(GuardPaths.SnapshotRoot);
            var missingTools = ToolScripts
                .Where(t => !File.Exists(Path.Combine(ToolsDir, t)))
                .ToList();

            var lines = new List<string>
            {
                "已自动识别路径。",
                "这几项默认是「自动」：留空就每次按程序所在位置推算，只有你手填过才会固定成写死的路径。"
            };
            // 快照目录还没有时如实说明这一项的状态（原先拼在遍历出来的绝对路径后面，现改为不出现路径）
            if (snapMissing)
            {
                lines.Add("");
                lines.Add("尚无快照：在「快照」页点「保存当前快照」即可。");
            }
            if (brandNew)
            {
                lines.Add("");
                lines.Add("首次初始化：启动一次引擎即可自动完成初始化并下载所需文件，无需处理。");
            }

            if (notes.Count > 0) { lines.Add(""); lines.AddRange(notes); }

            if (missing.Count > 0)
            {
                lines.Add("");
                lines.Add("⚠ 缺少以下依赖，引擎可能无法启动：");
                lines.AddRange(missing);
            }
            if (missingTools.Count > 0)
            {
                lines.Add("");
                lines.Add("提示：以下工具脚本缺失（不影响启动，仅影响日志分析/清理/端口检测）：");
                lines.Add("  " + string.Join("、", missingTools));
            }
            if (missing.Count == 0 && missingTools.Count == 0)
            {
                lines.Add("");
                lines.Add("依赖检查通过 ✅");
            }
            lines.Add("");
            lines.Add("以上路径随时可以在下面直接编辑，或点右侧「...」选文件夹。");

            Logger.ShowInfo("自动配置", string.Join(Environment.NewLine, lines));
            // 先取结果再报：这次探测顺带清掉失效路径并写盘，没写进去就该如实说，别让用户以为已经生效
            var autoCfgOutcome = SettingsOutcome("已执行自动配置（路径 + 依赖检查）");
            AddEvent(autoCfgOutcome.Text, autoCfgOutcome.Kind);
        }
        catch (Exception ex) { Logger.LogError("RunAutoConfigure", ex); }
    }

    /// <summary>
    /// 运行环境（Node.js）就绪检查。安装包与程序共用同一份脚本完成"一键安装"。
    /// 返回 true 表示 node / npx 可用，可以启动引擎。
    /// </summary>
    private async Task<bool> EnsureNodeAsync(bool interactive)
    {
        try
        {
            // 就绪判据要把 pnpm 一起算上：老机器常见「有 node/npx、没有 pnpm」，
            // 只顾 NodeReady 就会在这里直接 return true，install-node.ps1 里的 pnpm 自举段永远跑不到，
            // 于是「安装桌面版插件」当场失败，而程序一直认为环境是好的。
            if (NodeReady() && PnpmReady()) return true;
            AdoptUserNodeDir();
            if (NodeReady() && PnpmReady()) return true;

            // 运行环境本体已在、只缺 pnpm：走轻量分支，只补 pnpm，不重下 Node（约 100 MB）。
            bool pnpmOnly = NodeReady() && !PnpmReady();

            if (!interactive) return false;

            var r = GuardDialog.Show(
                pnpmOnly
                    ? "本机缺少 pnpm，管理桌面版插件需要它。\n\n" +
                      "· 是否现在自动安装？只补 pnpm，不重新下载运行环境，安装在用户目录下，无需管理员权限\n" +
                      "· 装好后回到「安装桌面版插件」继续即可"
                    : "本机缺少运行环境，DSH 引擎需要它才能启动。\n\n" +
                      "· 是否现在自动安装？约 100 MB 下载，安装在用户目录下，无需管理员权限，不改动系统设置\n" +
                      "· 安装后点「一键启动引擎」即可使用",
                pnpmOnly ? "安装 pnpm" : "安装运行环境", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes)
            {
                AddEvent(pnpmOnly ? "未安装 pnpm，安装桌面版插件会失败" : "未安装运行环境，引擎暂时无法启动", EventKind.Bad);
                return false;
            }

            string script = Path.Combine(ToolsDir, "install-node.ps1");
            if (!File.Exists(script))
            {
                GuardDialog.Show(
                    "安装脚本缺失（Tools\\install-node.ps1）。\n也可手动安装：打开 https://nodejs.org/zh-cn 下载 LTS 版。",
                    "安装运行环境", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            SetProgress(pnpmOnly ? "正在安装 pnpm..." : "正在下载并安装运行环境...");
            var (ok, output) = await RunCommandAsync("powershell",
                pnpmOnly
                    ? $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -PnpmOnly"
                    : $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"",
                timeoutMs: pnpmOnly ? 300000 : 1800000);
            // （执行层：这条已由 RunCommandAsync 走 ArgumentList，路径含空格也不会被拆开。）
            Logger.Log($"安装运行环境 ok={ok} pnpmOnly={pnpmOnly}\n{Shorten(output, 1500)}");

            AdoptUserNodeDir();
            if (NodeReady() && PnpmReady())
            {
                AddEvent(pnpmOnly ? "pnpm 已装好，可以安装桌面版插件了" : "运行环境已装好，可以启动引擎了", EventKind.Good);
                SetProgress("");
                GuardDialog.Show(
                    pnpmOnly
                        ? "pnpm 安装完成。\n\n现在可以回到「安装桌面版插件」继续。"
                        : "运行环境安装完成。\n\n点「一键启动引擎」即可开始使用。",
                    pnpmOnly ? "安装 pnpm" : "安装运行环境", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }

            SetProgress("");
            // 弹窗不再摆安装脚本的原始输出（含下载地址与落盘路径）：结论 + 手动安装办法 + 一处去处就够；
            //   全文落异常日志（上面那条 Logger.Log 是空实现，真落盘只能用 NoteDiagnosis）。
            Logger.NoteDiagnosis(
                pnpmOnly
                    ? $"自动安装 pnpm 未成功（脚本退出码0={ok}，本机仍然找不到 pnpm）\n"
                      + Logger.TruncateCommandOutput(output)
                    : $"自动安装运行环境未成功（脚本退出码0={ok}，本机仍然找不到 node / npx）\n"
                      + Logger.TruncateCommandOutput(output));
            GuardDialog.Show(
                pnpmOnly
                    ? "pnpm 自动安装未成功，可手动安装：\n打开命令行执行 npm install -g pnpm，装好后回到「安装桌面版插件」继续。\n\n" +
                      LogPromise("详细输出已记入日志，可在「日志」页查看。")
                    : "自动安装未成功，可手动安装：\n打开 https://nodejs.org/zh-cn 下载 LTS 版，按提示完成安装即可。\n\n" +
                      LogPromise("详细输出已记入日志，可在「日志」页查看。"),
                pnpmOnly ? "安装 pnpm" : "安装运行环境", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        catch (Exception ex)
        {
            Logger.LogError("EnsureNodeAsync", ex);
            SetProgress("");
            return false;
        }
    }

    /// <summary>运行环境是否可用（node 与 npx 都在 PATH 里，严格失败关闭）。</summary>
    private static bool NodeReady() => CommandExistsStrict("node") && CommandExistsStrict("npx");

    /// <summary>
    /// pnpm 是否可用。管理桌面版插件（安装 / 更新 / 回滚）全程靠 PATH 上的 pnpm 命令，
    /// 缺了它 Node 再全也装不上插件，所以它是运行环境就绪判据的一部分（严格失败关闭）。
    /// </summary>
    internal static bool PnpmReady() => CommandExistsStrict("pnpm");

    /// <summary>
    /// 把常见安装位置与用户注册表 PATH 里存在的 Node / npm / pnpm 目录接入本进程 PATH。
    /// 安装包刚装完时，系统环境变量还没广播给已在运行的进程，这一步保证"装完立刻可用"。
    /// </summary>
    private static void AdoptUserNodeDir()
    {
        try
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(localApp))
            {
                candidates.Add(Path.Combine(localApp, "Programs", "nodejs"));
                candidates.Add(Path.Combine(localApp, "pnpm"));
            }
            if (!string.IsNullOrWhiteSpace(progFiles))
                candidates.Add(Path.Combine(progFiles, "nodejs"));
            if (!string.IsNullOrWhiteSpace(appData))
                candidates.Add(Path.Combine(appData, "npm"));

            try
            {
                using var nodeKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Node.js");
                string? installPath = nodeKey?.GetValue("InstallPath") as string;
                if (!string.IsNullOrWhiteSpace(installPath)) candidates.Add(installPath);
            }
            catch { }

            try
            {
                using var envKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Environment");
                string? regPath = envKey?.GetValue("Path", "", Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                if (!string.IsNullOrWhiteSpace(regPath))
                {
                    foreach (string raw in regPath.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string expanded = Environment.ExpandEnvironmentVariables(raw.Trim());
                        if (!string.IsNullOrWhiteSpace(expanded)) candidates.Add(expanded);
                    }
                }
            }
            catch { }

            string currentPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            var existing = new HashSet<string>(
                currentPath.Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Trim().TrimEnd('\\')),
                StringComparer.OrdinalIgnoreCase);

            var added = new List<string>();
            foreach (string rawDir in candidates)
            {
                string dir = rawDir.Trim().TrimEnd('\\');
                if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                if (existing.Add(dir)) added.Add(dir);
            }
            if (added.Count == 0) return;

            string merged = string.Join(";", added);
            if (!string.IsNullOrEmpty(currentPath)) merged += ";" + currentPath;
            Environment.SetEnvironmentVariable("PATH", merged, EnvironmentVariableTarget.Process);
            Logger.Log($"已把运行环境目录接入进程 PATH：{string.Join(";", added)}");
        }
        catch (Exception ex) { Logger.LogError("AdoptUserNodeDir", ex); }
    }

    private static bool ProbeCommandOnPath(string name, bool fallbackOnError)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            // where.exe 是真 exe；name 只作为单个 token（旧写法 cmd /c where {name} 会被 cmd 解释）
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\where.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add(name);
            using var p = System.Diagnostics.Process.Start(psi);
            if (p == null) return fallbackOnError;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(5000)) { try { p.Kill(true); } catch { } return fallbackOnError; }
            try { outTask.Wait(500); } catch { }
            try { errTask.Wait(500); } catch { }
            return p.ExitCode == 0;
        }
        catch { return fallbackOnError; }
    }

    /// <summary>检查命令是否在 PATH 中（只用于启动提示：探测不可信时按存在放行，避免假告警）。</summary>
    private static bool CommandExists(string name)
    {
        try { return ProbeCommandOnPath(name, fallbackOnError: true); }
        catch { return true; }
    }

    /// <summary>严格检查命令是否在 PATH 中（用于运行/安装包前门控：无法确认或超时一律返回 false）。</summary>
    internal static bool CommandExistsStrict(string name) => ProbeCommandOnPath(name, fallbackOnError: false);

    // ══════════════ 缺 Git 闸门（git 源插件的安装前提） ══════════════
    //
    // 背景（本机实测）：npm / pnpm 装 git 源插件时要调起系统的 git，本机没装 git 时它们只抛一句
    //   英文 `spawn git`（`npm view git+https://github.com/octocat/Hello-World.git version`
    //   ⇒ npm error code ENOENT / npm error syscall spawn git）—— 用户看不出缺什么、也不知道下一步做什么。
    //   同类设施本项目早就有：node / npx 缺了有 CommandExists + SilentDependencyHint + EnsureNodeAsync，
    //   唯独 git 一直没接进来，故在此补一道"检测 + 如实告知"。
    //
    // 本闸门只做两件事：拦住（不执行任何命令）+ 用中文说清缺什么、怎么办。
    //   · 不做"一键装 git"（那是另一个功能；本程序不代为安装 git，与 README 的口径一致）；
    //   · 不改任何既有判定：来源白名单（IsValidGitSource）、参数构造（BuildAddSourceArgs /
    //     BuildUpdateArgs 的空串契约）、更新分流一律不动 —— 本闸门只是调用方"已经确定要执行某条命令"
    //     之后，多问一句"这条命令调得动 git 吗"，答案为"调不动"时不让那条命令出去。

    /// <summary>
    /// 本机 PATH 里有没有 git（判据二；只扫 PATH，绝不去猜固定安装位置）。
    ///
    /// 为什么必须只扫 PATH：npm / pnpm 就是**在 PATH 里找 git** —— 用户明明装了 git、只是没进 PATH 时，
    ///   npm 一样失败（`spawn git`）。若这里改去猜 Git 的默认安装目录，就会出现"本壳说没问题、
    ///   npm 照样报错"的分裂。故本方法只回答"PATH 里找不找得到"，口径与 npm 看到的一致。
    ///
    /// ★ 方向：宁可漏拦，不可误拦。只有"确证找不到"才返回 false；任何异常一律返回 true（按有 git 处理）
    ///   —— 误判成"缺 git"会把本来能装的用户挡在门外，比现在那句 `spawn git` 更糟。
    ///   故本方法的实现必须 fail-open：探测过程出任何岔子，都不许变成"缺 git"。
    /// </summary>
    internal static bool GitOnPath()
    {
        try
        {
            // ① 先用既有解析器（ProcessManager.FindOnPath：自己按 PATHEXT 解析，语义即"where 的同款结果"）。
            //    刻意不复用本类的 CommandExists：它末尾是 `catch { return false; }`，
            //    "探测出岔子"与"确实没有"会落进同一个 false —— 那正是本方法绝不能有的方向（见上面 ★）。
            if (ProcessManager.FindOnPath("git") != null) return true;

            // ② 再自扫一遍 PATH 兜底：FindOnPath 不剥 PATH 条目上的引号（`"C:\Program Files\Git\cmd"`
            //    是常见写法，where 与 npm 都认），只信 ① 会把这类用户误判成"缺 git"——正是要避免的误拦。
            return GitSweepPath();
        }
        catch (Exception ex)
        {
            Logger.LogError("GitOnPath", ex);
            return true;                       // 探测出异常 ⇒ 按"有 git"处理，放行（宁可漏拦）
        }
    }

    /// <summary>
    /// 自扫 PATH 找 git（<see cref="GitOnPath"/> 的兜底；只读、不起进程、不猜固定安装位置）。
    /// 多认几个文件名只会让"有 git"更容易成立 —— 方向仍是宁可漏拦。
    /// </summary>
    private static bool GitSweepPath()
    {
        try
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string raw in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                // PATH 条目带引号是常见写法（用户手写、安装器写入都有）：去掉引号再拼，装了才找得到
                string dir = raw.Trim().Trim('"');
                if (dir.Length == 0) continue;
                try { dir = Environment.ExpandEnvironmentVariables(dir); } catch { }
                foreach (string exe in GitExeNames)
                    if (File.Exists(Path.Combine(dir, exe))) return true;
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("GitSweepPath", ex);
            return true;                       // 同上：出岔子一律按"有 git"处理
        }
        return false;
    }

    /// <summary>PATH 里可能的 git 可执行文件名（真 exe，或包装脚本 —— 后者 npm 也起得动）。</summary>
    private static readonly string[] GitExeNames = { "git.exe", "git.cmd", "git.bat" };

    /// <summary>缺 Git 时用户可见的核心事实（唯一文案实现处，便于自检断言措辞）。</summary>
    internal const string GitMissingNote = "本机没有找到 Git，无法从代码仓库安装或更新插件";

    /// <summary>缺 Git 时用户可见的下一步（唯一文案实现处）：只说"装什么、然后怎么办"，不给命令行与网址。</summary>
    internal const string GitMissingNextStep = "请先在本机安装 Git，装好后再重试";

    /// <summary>
    /// 缺 Git 时弹窗里的正文（纯函数，唯一实现处）。
    /// 三句各带一件事：这次没做什么（未执行任何命令）+ 缺什么（点名 Git）+ 怎么办（装好再重试）。
    /// 措辞纪律与全项目一致：中文、不出现命令行、不出现网址与站点专名、不摆内部标识。
    /// </summary>
    internal static string GitMissingDialogText(string pluginName)
        => $"无法为「{pluginName}」执行本次操作：{GitMissingNote}。\n\n{GitMissingNextStep}。本次未执行任何命令。";

    /// <summary>缺 Git 时列在"未成功"清单里的那一项（纯函数，唯一实现处；批量路径用）。</summary>
    internal static string GitMissingItemText(string pluginName)
        => $"{pluginName}（{GitMissingNote}）";

    /// <summary>缺 Git 时事件栏那句（纯函数，唯一实现处；按清单整份安装的自愈路径用，故多点名"装什么"）。</summary>
    internal static string GitMissingEventText(string packageNames)
        => $"{GitMissingNote}：{packageNames} 需要从代码仓库取回，本次未执行安装命令。{GitMissingNextStep}";

    /// <summary>
    /// 缺 Git 闸门的**纯判据**（便于自检直接断言：不碰 PATH、不落盘、不弹窗）：
    ///   "这条来源要不要 git" 与 "本机有没有 git" 两个已知事实的合成结果。
    /// 真正会拦住的那种调用（要落盘、要选用户可见通道）见 <see cref="BlockedForMissingGit"/>，
    ///   它走的也是本方法 —— 判据只有这一份，自检钉住它就等于钉住了线上行为。
    /// </summary>
    internal static bool BlocksForMissingGit(string? spec, bool gitOnPath)
        => PluginManager.NeedsGitFor(spec) && !gitOnPath;

    /// <summary>
    /// 缺 Git 闸门（唯一入口）：这条来源要调系统的 git，而本机 PATH 里确实没有 git
    /// ⇒ 返回 true 表示**已拦截**，调用方必须立刻 return / continue，不得再执行任何命令。
    ///
    /// 三道"放行"（逐条对着"宁可漏拦，不可误拦"）：
    ///   ① 不是 git 源（<see cref="PluginManager.NeedsGitFor"/> 为 false）⇒ 放行：npm 源一个字节都不受影响；
    ///   ② <see cref="GitOnPath"/> 为 true（有 git，或探测过程不确定）⇒ 放行：只有确证没有 git 才拦；
    ///   ③ 探测出任何异常 ⇒ <see cref="GitOnPath"/> 内部已按 true 兜底 ⇒ 同样放行。
    ///
    /// 拦住时把原文落盘（<see cref="Logger.NoteDiagnosis"/> 真写文件；Logger.Log 是空实现，不用）：
    ///   含「哪个插件 + 什么来源 + 缺 git」三件事，用户把日志发给作者时一眼看得清。
    /// 落盘之外只返回判据 —— 用户可见文案由调用方按各自的通道给（弹窗 / 事件栏 / 未成功清单），
    ///   文案本身仍是上面那几个唯一实现处，不在调用点重写。
    /// </summary>
    private static bool BlockedForMissingGit(string pluginName, string? spec, string what)
    {
        // 先单独问"要不要 git"这一半：不是 git 源就绝不探 PATH —— npm 源是高频路径
        //（一键更新 / 批量更新是逐个过闸的循环），不该为它们多扫一遍 PATH。
        if (!PluginManager.NeedsGitFor(spec)) return false;        // ① 不是 git 源：永不拦
        if (!BlocksForMissingGit(spec, GitOnPath())) return false; // ②③ 有 git（或探测不确定）：放行
        Logger.NoteDiagnosis($"{what} {pluginName}：来源「{spec}」需要系统的 git，但本机 PATH 里没有 git ⇒ 未执行命令");
        return true;
    }

    // ══════════════ 小工具 ══════════════
    private static TextBlock SimpleText(string text, double size, Color color, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 3, 0, 3),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = new SolidColorBrush(color)
    };

    private static string Shorten(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Trim();
        return s.Length > max ? s.Substring(0, max) + "…" : s;
    }

    /// <summary>
    /// 命令输出专用的截断：保头也保尾。pnpm / dsh 的报错行几乎都压在输出末尾，
    /// 只留开头会把真错因切掉（现场"错误输出里看不到原因"就是这么来的）。
    /// </summary>
    private static string ShortenForError(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Trim();
        if (s.Length <= max) return s;
        int half = Math.Max(1, max / 2);
        return s.Substring(0, half) + $"\n…（中间省略 {s.Length - half * 2} 字）…\n" + s.Substring(s.Length - half);
    }

    /// <summary>
    /// 把插件自带的长说明压缩为一句概述：去掉围栏代码块、行内反引号、图片与链接语法，
    /// 只取第一句或截断到 max 个字符；全文仍放在 ToolTip 中。
    /// </summary>
    private static string PlainDesc(string? raw, int max = 100)
    {
        string s = raw ?? "";
        s = System.Text.RegularExpressions.Regex.Replace(s, @"```[\s\S]*?```", " ");
        s = s.Replace("`", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"!\[[^\]]*\]\([^)]*\)", " ");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\[([^\]]*)\]\([^)]*\)", "$1");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        if (s.Length == 0) return "";

        // 英文说明按词边界截断，避免截断单词
        bool ascii = s.Count(c => c > 0x2E80) < s.Length / 4;
        int cut = s.IndexOf('。');
        if (cut >= 10 && cut + 1 <= max) return s.Substring(0, cut + 1);
        // 中文说明常为「一句话概括：后续细节」，只保留概括部分
        int colon = s.IndexOf('：');
        if (colon >= 6 && colon <= 60 && s.Length > colon + 30) return s.Substring(0, colon + 1);
        if (s.Length > max)
        {
            string head = ascii ? s.Substring(0, max) : s.Substring(0, max);
            if (ascii)
            {
                int space = head.LastIndexOf(' ');
                if (space > 40) head = head.Substring(0, space);
            }
            return head.TrimEnd('，', '、', '；', ' ', ',', '.') + "…";
        }
        return s;
    }

    /// <summary>按钮或文字的提示文本（技术细节放在 ToolTip 中）。</summary>
    private static TextBlock Hint(string text, Color color) => new()
    {
        Text = text,
        FontSize = 10.5,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
        Foreground = new SolidColorBrush(color)
    };
}
