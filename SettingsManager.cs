using System;
using System.IO;
using System.Text.Json;

namespace DSHGuard;

public class AppSettings
{
    public bool AutoStart { get; set; } = false;
    public bool AutoBrowseOnReady { get; set; } = false;
    /// <summary>毛玻璃背景（老机器可以关掉，换成纯色背景更流畅）。</summary>
    public bool AcrylicEnabled { get; set; } = true;
    public int Port { get; set; } = 3080;
    public int Theme { get; set; } = 0;
    /// <summary>自定义启动命令（不含 --no-open / --port，那两个由守护壳自动追加）。</summary>
    public string LaunchCommand { get; set; } = "";
    /// <summary>自定义路径（留空 = 自动探测默认值）。</summary>
    public string PathLogs { get; set; } = "";
    public string PathSnapshots { get; set; } = "";
    public string PathProfile { get; set; } = "";
    /// <summary>DSH 桌面版安装目录（留空 = 自动探测；探测不到就是未安装）。</summary>
    public string PathDesktopInstall { get; set; } = "";
    /// <summary>DSH 桌面版 profile 目录（留空 = ~/.dsh/profiles/desktop）。</summary>
    public string PathDesktopProfile { get; set; } = "";
    /// <summary>诊断包输出目录（留空 = 程序目录下的 Logs）。</summary>
    public string PathDiagnostics { get; set; } = "";
    /// <summary>是否已完成首次路径自动识别与依赖检查。</summary>
    public bool PathsInitialized { get; set; } = false;
    /// <summary>下载来源（npm 镜像源）：空 = 社区镜像，或官方源地址。</summary>
    public string Registry { get; set; } = "";
    /// <summary>自动快照保留份数（超过就删最旧的）。</summary>
    public int AutoSnapshotKeep { get; set; } = 10;
    /// <summary>
    /// 桌面版**专用**的下载来源（npm 镜像源）；空 = 跟随全局 <see cref="Registry"/>。
    /// 为什么单独一份：桌面版是官方 Electron 包，取包通道与 Web 引擎（npx）不必同源，
    /// 留空即"与全局一致"，故既有单套配置的行为一个字节都不变。
    /// </summary>
    public string RegistryDesktop { get; set; } = "";
    /// <summary>
    /// 桌面版**专用**的快照保留份数；0 或负数 = 跟随全局 <see cref="AutoSnapshotKeep"/>。
    /// 为什么默认 0（而不是再抄一份 10）：默认必须是"未单独配置"这一语义 ——
    /// 否则既有用户（磁盘上没有本字段）会在升级后突然被一套没见过的份数裁快照。
    /// </summary>
    public int AutoSnapshotKeepDesktop { get; set; } = 0;
    /// <summary>2.0.0：上次选中的管理目标（"web" / "desktop"）；缺省 = Web（历史行为）。</summary>
    public string LastTarget { get; set; } = "web";
    /// <summary>
    /// 2.3.1：GitHub 访问策略（"auto" / "mirror" / "off"），缺省 "auto"。
    /// 为什么缺省是 auto 而不是保持旧行为：旧行为（只有直连）在本机实测里 github.com 全部
    /// ECONNRESET —— 对"连不上的那部分人"，缺省开着才会真的解决他那件事；对能直连的人，
    /// auto 档的直连仍在第一位，代价只是一次不生效的尝试（<see cref="GitHubRoute"/> 类注释有实测表）。
    /// </summary>
    public string GitHubMode { get; set; } = "auto";
    /// <summary>自定义 GitHub 加速前缀（留空 = 使用内置多节点容灾镜像池）。</summary>
    public string GitHubCustomMirror { get; set; } = "";
}

public class SettingsManager
{
    /// <summary>配置文件路径：程序目录\Config\settings.json。</summary>
    private static string SettingsPath => Path.Combine(GuardPaths.ConfigDir, "settings.json");

    public bool AutoStart { get; set; } = false;
    public bool AutoBrowseOnReady { get; set; } = false;
    /// <summary>毛玻璃背景（老机器可以关掉，换成纯色背景更流畅）。</summary>
    public bool AcrylicEnabled { get; set; } = true;
    public int Port { get; set; } = 3080;
    public int Theme { get; set; } = 0;
    /// <summary>自定义启动命令（留空 = 用默认 npx 命令）。</summary>
    public string LaunchCommand { get; set; } = "";
    /// <summary>自定义日志目录（留空 = exe 同级 logs）。</summary>
    public string PathLogs { get; set; } = "";
    /// <summary>自定义快照目录（留空 = 程序目录下的 Snapshots）。</summary>
    public string PathSnapshots { get; set; } = "";
    /// <summary>自定义 profile 目录（留空 = ~/.dsh/profiles/web）。</summary>
    public string PathProfile { get; set; } = "";
    /// <summary>
    /// DSH 桌面版安装目录（留空 = 未设置，交由 <c>DesktopDetector</c> 自动探测）。
    /// 与其余路径项不同，它**没有默认值** —— 探测不到就是空串，界面据此如实显示「未探测到」。
    /// </summary>
    public string PathDesktopInstall { get; set; } = "";
    /// <summary>DSH 桌面版 profile 目录（留空 = ~/.dsh/profiles/desktop）。</summary>
    public string PathDesktopProfile { get; set; } = "";
    /// <summary>诊断包输出目录（留空 = 程序目录下的 Logs）。</summary>
    public string PathDiagnostics { get; set; } = "";
    /// <summary>首次启动的自动识别 / 依赖检查是否已完成。</summary>
    public bool PathsInitialized { get; set; } = false;
    /// <summary>下载来源（npm 镜像源）：空 = 社区镜像。</summary>
    public string Registry { get; set; } = "";
    /// <summary>自动快照保留份数（超过就删最旧的）。</summary>
    public int AutoSnapshotKeep { get; set; } = 10;
    /// <summary>
    /// 桌面版**专用**的下载来源（npm 镜像源）；空 = 跟随全局 <see cref="Registry"/>。
    /// 为什么单独一份：桌面版（官方 Electron 包）与 Web 引擎（npx）是两条独立的取包通道，
    /// 允许各自配源；留空即沿用全局，既有行为不变。
    /// </summary>
    public string RegistryDesktop { get; set; } = "";
    /// <summary>
    /// 桌面版**专用**的快照保留份数；0 或负数 = 跟随全局 <see cref="AutoSnapshotKeep"/>。
    /// 为什么默认取 0：0 的语义是"未单独配置"，升级后既有用户（磁盘上没这个字段）
    /// 不会莫名其妙被一套没见过的份数裁掉快照。
    /// </summary>
    public int AutoSnapshotKeepDesktop { get; set; } = 0;

    /// <summary>
    /// 2.0.0：上次选中的管理目标（"web" / "desktop"），启动时恢复；桌面版不可用时回落 Web。
    /// 认不出的值一律按 Web 读（见 <see cref="TargetContext.FromSetting"/>）。
    /// </summary>
    public string LastTarget { get; set; } = "web";

    /// <summary>
    /// 2.3.1：GitHub 访问策略（"auto" / "mirror" / "off"）。
    /// 读进来一律过 <see cref="GitHubRoute.FromSetting"/> 归一：认不出的值按 auto ——
    /// 与 <see cref="NormalizeKeep"/> 的失败关闭相反，这里是"往能用那一侧倒"，
    /// 因为认不出的值不可能是用户有意关掉功能的结果（关掉是显式写 "off"）。
    /// </summary>
    public string GitHubMode { get; set; } = "auto";

    /// <summary>自定义 GitHub 加速前缀（已校验并归一化；空串表示使用内置镜像池）。</summary>
    public string GitHubCustomMirror { get; set; } = "";

    /// <summary>
    /// 当前生效的 GitHub 访问策略（由 <see cref="GitHubMode"/> 归一而来）。
    /// 只给本程序内部读（<see cref="GitHubRoute.Mode"/> 是 internal 的，公开属性不能暴露它）。
    /// </summary>
    internal GitHubRoute.Mode GitHubRouteMode => GitHubRoute.FromSetting(GitHubMode);

    /// <summary>
    /// 最近一次 <see cref="Load"/> 读到的设置**是否可信**（默认不可信，直到某次 Load 证明它可信）。
    ///
    /// "不可信"的确切含义：本次内存里的值**不是**用户在 settings.json 里写的那个 —— 要么文件读取失败
    /// （字段停在类型默认值）、要么份数越界被回落。此时 <see cref="AutoSnapshotKeep"/> 只是**占位值**：
    /// 它**不许**被当作裁剪依据，否则就是"按默认份数静默删掉用户快照、且不可恢复"。
    ///
    /// 为什么默认值取 <c>false</c>：在一个"读不出来就默认删数据"的下游旁边，默认值应当倒向**不动作**那一侧。
    /// 首次 Load 一定会在读之前把它设回 true，故正常运行不会因此少裁。
    /// ⚠ 这正是给下游（裁剪那一侧）看的**只读状态**；调用点散落在别的文件里，
    ///   所以这里刻意**不改 <see cref="Save"/> / <see cref="Load"/> 的签名**，只新增状态。
    /// </summary>
    public bool LastLoadTrusted { get; private set; } = false;

    /// <summary>配置不可信时的人话原因（可信时为空串）。给日志/界面用，不参与判定。</summary>
    public string LastLoadError { get; private set; } = "";

    /// <summary>
    /// 最近一次 <see cref="Save"/> 是否**落盘失败**（默认 false = 没失败过）。
    ///
    /// 为什么需要它：<see cref="Save"/> 原先末尾是空 <c>catch { }</c>，写盘失败时**一个字都不留**，
    /// 而调用点紧接着就弹「已保存并立即生效」⇒ 界面在**谎报成功**，用户重启后设置全部回退。
    /// <see cref="Save"/> 的调用点全在别的文件（本类不许碰），故这里**不改签名**，
    /// 改为把真相放在这个只读状态上，由转派补丁让调用点在弹窗前查一次（见报告"转派补丁"）。
    /// </summary>
    public bool LastSaveFailed { get; private set; } = false;

    /// <summary>最近一次保存失败的人话原因（成功时为空串）。</summary>
    public string LastSaveError { get; private set; } = "";

    public SettingsManager()
    {
        Load();
    }

    /// <summary>启动命令归一化：旧版本写入的默认命令视为未自定义，否则会覆盖版本记忆固定的版本而始终拉取 @latest。</summary>
    public static string NormalizeLaunch(string? raw)
    {
        string s = (raw ?? "").Trim();
        if (s.Equals(ProcessManager.LegacyLaunchCommand, StringComparison.OrdinalIgnoreCase)) return "";
        if (s.Equals("npx --yes @deepseek-ai/dsh@latest web --no-open", StringComparison.OrdinalIgnoreCase)) return "";
        return s;
    }

    public void Load()
    {
        // 乐观起手：除非下面命中"根本没读到配置"或"份数回落"，本次读到的一切都可信。
        // 两个状态都必须在这里复位 —— 否则一次失败留下的 false 会把后面每一次成功读取永久拖住。
        LastLoadTrusted = true;
        LastLoadError = "";
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings != null)
                {
                    AutoStart = settings.AutoStart;
                    AutoBrowseOnReady = settings.AutoBrowseOnReady;
                    AcrylicEnabled = settings.AcrylicEnabled;
                    LaunchCommand = NormalizeLaunch(settings.LaunchCommand);
                    PathLogs = settings.PathLogs ?? "";
                    PathSnapshots = settings.PathSnapshots ?? "";
                    PathProfile = settings.PathProfile ?? "";
                    PathDesktopInstall = settings.PathDesktopInstall ?? "";
                    PathDesktopProfile = settings.PathDesktopProfile ?? "";
                    PathDiagnostics = settings.PathDiagnostics ?? "";
                    PathsInitialized = settings.PathsInitialized;
                    Registry = settings.Registry ?? "";
                    // 桌面版专用源：留空 = 跟随全局 Registry（缺省语义，无需回落留痕）。
                    RegistryDesktop = settings.RegistryDesktop ?? "";
                    // 份数归一：1..500 原样采纳，越界回落 10（回落粒度见 NormalizeKeep）。
                    // ⚠ 回落也**不可信**：磁盘上的值是 30、只因越界或读残而变成 10，两者在内存里长得一样。
                    //   下游裁剪**只看这个数** —— 一旦拿 10 去裁用户配的 30，多删的 20 份不可恢复。
                    //   所以回落的**同一分支**里就必须把"本次不可信"记下来（下游裁剪会整轮跳过，见 SnapshotManager）。
                    AutoSnapshotKeep = NormalizeKeep(settings.AutoSnapshotKeep);
                    // 桌面版专用份数：0 / 负数 = 跟随全局 AutoSnapshotKeep —— 这是"未单独配置"的语义，**不是**越界，
                    // 故**不**走 NormalizeKeep、也**不**因此判定本次读取不可信（全局那份自身已受
                    // NormalizeKeep / LastLoadTrusted 保护）。正数越界（如 99999）同样刻意不夹：
                    // KeepFor 原样采纳 ⇒ 结果是"多留不删"，倒向"绝不比用户写的份数删得更多"那一侧。
                    // 写法说明：int 是不可空值类型、反序列化缺省即 0，故这里无需（也不能）写 `?? 0`。
                    AutoSnapshotKeepDesktop = settings.AutoSnapshotKeepDesktop;
                    LastTarget = TargetContext.ToSetting(TargetContext.FromSetting(settings.LastTarget));
                    // 2.3.1：GitHub 访问策略，归一后存回（认不出的值一律落 auto，见 GitHubMode 的注释）。
                    GitHubMode = GitHubRoute.ToSetting(GitHubRoute.FromSetting(settings.GitHubMode));
                    GitHubCustomMirror = GitHubRoute.NormalizeCustomMirrorPrefix(settings.GitHubCustomMirror);
                    // 端口与主题同样必须归一：手改 settings.json 塞进来的越界值会一路传成 _port /
                    // 主题状态（IsPortListening(0)、ProcessManager.Start(0, …) 全是非法值）。
                    Port = NormalizePort(settings.Port);
                    Theme = NormalizeTheme(settings.Theme);
                    if (Port != settings.Port)
                        Logger.NoteDiagnosis($"配置文件里的端口 {settings.Port} 越界（合法区间 1..65535），已回落默认 {Port}");
                    if (Theme != settings.Theme)
                        Logger.NoteDiagnosis($"配置文件里的主题取值 {settings.Theme} 非法（合法取值 0 夜间 / 1 日间），已回落默认 {Theme}");
                    if (AutoSnapshotKeep != settings.AutoSnapshotKeep)
                    {
                        // 与上面端口 / 主题**同款**的回落留痕 —— 原先唯独这一处没有，于是"份数被降配"在日志里一个字都没有，
                        // 而它的下游是**真删用户快照**（TrimAll → TrimKind → Delete），代价比端口写错大得多。
                        Logger.NoteDiagnosis($"配置文件里的自动快照保留份数 {settings.AutoSnapshotKeep} 越界（合法区间 1..500），"
                                           + $"已回落默认 {AutoSnapshotKeep}；为避免按回落值误删用户快照，本次启动不执行快照裁剪");
                        // 失败关闭：本次的份数**不是用户写的那个数**，绝不能拿去当裁剪依据。
                        LastLoadTrusted = false;
                        LastLoadError = $"AutoSnapshotKeep={settings.AutoSnapshotKeep} 越界，已回落 {AutoSnapshotKeep}（份数不可信）";
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // 容错行为不变：仍然吞掉异常、回落默认值。只是不再**静默**——补一条诊断痕迹
            // （Logger.Log 是空实现，真落盘必须走 NoteDiagnosis；它自身 try/catch 包裹，不会外抛）。
            Logger.NoteDiagnosis($"配置文件读取失败，已回落默认设置：{ex.GetType().Name} {ex.Message}");
            // 失败关闭：连文件都没读成，字段全是类型默认值 —— 尤其 AutoSnapshotKeep 会停在 10。
            // 这个 10 **不是**用户的配置意图，绝不许拿它去裁用户快照（下游会整轮跳过裁剪）。
            LastLoadTrusted = false;
            LastLoadError = $"配置文件读取失败（{ex.GetType().Name}: {ex.Message}），已回落默认设置（份数不可信）";
        }
    }

    /// <summary>
    /// 快照保留份数归一：可选值 1..500 一律**原样采纳**（含 20）；越界（0 / 负数 / 极大值）回落默认 10。
    ///
    /// 为什么不再把 20 当"没设置过"：旧默认值确实是 20，但**用户显式配的也是 20**，二者无法区分；
    /// 一律回落 10 的后果是"用户配 20、实际留 10"—— 与本次修掉的"配 30 被裁到 10"是同一类静默降配。
    /// 宁可少数从旧默认 20 升上来的用户多留 10 份快照（可手动删），也不静默删用户快照。
    /// </summary>
    public static int NormalizeKeep(int v) => v is > 0 and <= 500 ? v : 10;

    /// <summary>
    /// 端口归一：合法区间 <c>1..65535</c> —— 与设置页输入侧的校验边界**刻意保持一致**
    /// （见 <c>MainWindow.ApplyPort</c> 的 <c>port &gt; 0 &amp;&amp; port &lt;= 65535</c>），
    /// 免得"手改配置文件允许 0、界面输入不允许 0"这种两条入口口径不一。
    /// 越界（0 / 负数 / 70000）回落默认 3080。纯函数，便于自检直接断言。
    /// </summary>
    public static int NormalizePort(int v) => v is > 0 and <= 65535 ? v : 3080;

    /// <summary>
    /// 主题归一：<see cref="Theme"/> 的实际类型是 <c>int</c>，合法取值**只有两个** ——
    /// 0 = 夜间（默认）、1 = 日间；写入侧见 <c>MainWindow.ApplyTheme</c> 的 <c>dark ? 0 : 1</c>，
    /// 读取侧见 <c>ApplyTheme(_settings.Theme != 1)</c>。非法值回落默认 0。纯函数，便于自检直接断言。
    /// </summary>
    public static int NormalizeTheme(int v) => v is 0 or 1 ? v : 0;

    /// <summary>
    /// 把当前设置写盘。
    ///
    /// ⚠ **不改签名**（返回值仍是 <c>void</c>）：调用点共 11 处、全部在别的文件里，
    ///   改成 <c>bool</c> 会同时动到那些文件，超出本单"只改 SettingsManager.cs"的边界。
    ///   失败改由 <see cref="LastSaveFailed"/> / <see cref="LastSaveError"/> 暴露，调用点在弹窗前查一次即可。
    ///
    /// 成功时清状态、**失败时真落盘留证**（<c>Logger.Log</c> 是空实现，必须走 <see cref="Logger.LogError"/>）。
    /// 不再有"写失败却静默"的路径：这正是"界面说已保存、磁盘上一个字没有"的根因。
    /// </summary>
    public void Save()
    {
        // 每次保存都先复位，免得上一次的失败状态被这一次的成功继承（调用点只会在弹窗前读一次）。
        LastSaveFailed = false;
        LastSaveError = "";
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var settings = new AppSettings
            {
                AutoStart = AutoStart,
                AutoBrowseOnReady = AutoBrowseOnReady,
                AcrylicEnabled = AcrylicEnabled,
                LaunchCommand = LaunchCommand,
                PathLogs = PathLogs,
                PathSnapshots = PathSnapshots,
                PathProfile = PathProfile,
                // ⚠ 桌面版这两项**必须**出现在这段显式字段列表里：Save() 是"重新 new 一个对象再序列化"，
                //   漏掉的字段不会报错、不会警告，只会永远不落盘（保存后重启就没了）。
                PathDesktopInstall = PathDesktopInstall,
                PathDesktopProfile = PathDesktopProfile,
                PathDiagnostics = PathDiagnostics,
                PathsInitialized = PathsInitialized,
                Registry = Registry,
                // ⚠ 桌面版双套配置同样**必须**出现在这段显式字段列表里（理由同上面 Desktop 两项）：
                //   漏掉的字段不报错、不警告，只会永远不落盘 ⇒ 保存后重启就没了。
                RegistryDesktop = RegistryDesktop,
                AutoSnapshotKeep = AutoSnapshotKeep,
                AutoSnapshotKeepDesktop = AutoSnapshotKeepDesktop,
                // 2.0.0：同样必须显式列出，否则切换开关的选择重启即丢。
                LastTarget = LastTarget,
                // 2.3.1：GitHub 访问策略 —— 同样**必须**出现在这段显式字段列表里。
                //   Save() 是"重新 new 一个对象再序列化"，漏掉的字段不报错、不警告，
                //   只会永远不落盘 ⇒ 用户切了策略、重启后又回到 auto（本项目已在 Desktop 两项上栽过一次）。
                GitHubMode = GitHubMode,
                GitHubCustomMirror = GitHubCustomMirror,
                Port = Port,
                Theme = Theme
            };
            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            AtomicFile.WriteAllText(SettingsPath, json);   // 审计 M：原子写，崩溃不留半截 settings.json
        }
        catch (Exception ex)
        {
            // 原先这里是空 catch `{ }`：写盘失败连一条日志都没有，而调用点紧接着弹「已保存并立即生效」。
            // 现在①真落盘（LogError ⇒ [ERROR] + 堆栈），②把真相记进只读状态，供调用点改口径。
            LastSaveFailed = true;
            LastSaveError = $"{ex.GetType().Name}: {ex.Message}";
            Logger.LogError("SettingsManager.Save", ex);
            Logger.NoteDiagnosis($"设置保存失败（{SettingsPath}）：{LastSaveError} ⇒ 本次改动**没有写盘**，"
                               + "重启后会回退；界面不得再提示「已保存」");
        }
    }
}
