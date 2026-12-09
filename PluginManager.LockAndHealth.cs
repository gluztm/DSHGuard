using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DSHGuard;

public static partial class PluginManager
{
    /// <summary>
    /// 读插件清单（package.json 的 dependencies）里某个包是怎么声明的：
    /// `^1.2.3`（npm 包）、`github:o/r#sha` 或 `git+https://…`（git 源）。
    /// git 源的包在 npm 上查不到版本 -> 更新按钮不出现（现场：dsh-watcher、inline-edit）。
    /// </summary>
    public static string DepSpec(string name, string? profileDir)
    {
        // profileDir 为空 = Web 默认路径：保持原样走 PackageFile（含 PackageFileOverrideForTest）。
        string? packageJson = string.IsNullOrWhiteSpace(profileDir)
            ? PackageFile
            : Path.Combine(profileDir!.Trim(), "package.json");
        return DepSpecIn(packageJson, name);
    }

    /// <summary>
    /// 同上，但读指定的那一份 package.json —— 快照目录里存着 `profile-package.json` 副本，
    /// 回滚后要拿"快照当时的声明"跟磁盘上真实装着的版本对账，就得读得动它。
    /// </summary>
    public static string DepSpecIn(string? packageJsonPath, string name)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(packageJsonPath) || !File.Exists(packageJsonPath)) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(packageJsonPath!));
            if (!doc.RootElement.TryGetProperty("dependencies", out var deps)) return "";
            foreach (var prop in deps.EnumerateObject())
                if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return prop.Value.GetString() ?? "";
            return "";
        }
        catch (Exception ex) { Logger.LogError("PluginManager.DepSpecIn", ex); return ""; }
    }

    /// <summary>
    /// 读磁盘上实际装着的版本（`&lt;profileDir&gt;\node_modules\&lt;包名&gt;\package.json` 的 version）。
    ///
    /// 回滚核对要用：清单退回 `^0.10.0` 只说明文件退回去了，磁盘上装的是不是 0.10.x 得看这里 ——
    /// 现场就是"清单退了、node_modules 里还是 0.11.0"（回滚没有真的重装）。
    /// 无法读取（目录不在 / package.json 未写 version 字段）时返回空串，由调用方如实说明"无法读取"，绝不推测。
    /// 注意：返回空串不等于"未安装" —— 部分插件存在目录存在但 version 字段缺失的情况，
    /// 因此任何"按版本判定是否跳过操作"的逻辑都不能据此认定"未安装"。
    /// </summary>
    public static string ReadInstalledVersion(string profileDir, string packageName)
    {
        try
        {
            string n = (packageName ?? "").Trim();
            if (n.Length == 0 || string.IsNullOrWhiteSpace(profileDir)) return "";
            string pkg = Path.Combine(profileDir!, "node_modules",
                n.Replace('/', Path.DirectorySeparatorChar), "package.json");
            if (!File.Exists(pkg)) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(pkg));
            return doc.RootElement.TryGetProperty("version", out var v) ? (v.GetString() ?? "").Trim() : "";
        }
        catch (Exception ex) { Logger.LogError("PluginManager.ReadInstalledVersion", ex); return ""; }
    }

    /// <summary>某个包在磁盘上的那份 package.json 路径（插件到底"在不在"就看它）。</summary>
    public static string PackageJsonFor(string profileDir, string packageName)
    {
        string n = (packageName ?? "").Trim();
        if (n.Length == 0 || string.IsNullOrWhiteSpace(profileDir)) return "";
        return Path.Combine(profileDir!, "node_modules", n.Replace('/', Path.DirectorySeparatorChar), "package.json");
    }

    /// <summary>
    /// 卸载的成败判据（事实，不看命令退出码）：卸载完成后，<c>node_modules\&lt;包名&gt;</c>
    /// 这个包目录还在不在。
    ///
    /// 为什么不能只看退出码：pnpm 在 Windows 上常因"另一个程序正在使用此文件 (os error 32)"、
    /// 或某个依赖的构建脚本失败而返回非零，包其实已经被删掉了 -> 只看退出码就会出现
    /// "显示失败、其实卸干净了"（与更新那条对称，现场已遇到过同类）。
    ///
    /// <see cref="UninstallCheck.Removed"/>=true 只在目录确实不在了时才给：
    ///   · 目录不在 -> 卸掉了（成功，哪怕命令退出码非零）；
    ///   · 目录还在、但里面的 package.json 已经没了 -> 算"半截状态"，<see cref="UninstallCheck.Removed"/>=false
    ///     （宁可多报一次失败让用户重试，也不谎报"已卸载"）；
    ///   · 目录还在 -> 未卸载。
    ///
    /// 注意：这条判据分不开"本来装着、卸掉了"与"这台机器上从来就没有过这个包"——
    ///   两者都是"目录不在"，于是都会给 <see cref="UninstallCheck.Removed"/>=true。
    ///   正因如此，只看本结构会得出错误的"卸载成功"（本单 H2 现场：对一张显示「未安装」的卡片点卸载，
    ///   命令必然失败，却仍报绿色「已卸载插件 X」）-> 调用方必须在跑命令之前先记下"它原本在不在"
    ///   （<see cref="PackageDirExists"/>），再交给 <see cref="EvaluateUninstall"/> 做三态判定。
    /// 空白包名 / 空白目录 -> 判不了（<see cref="UninstallCheck.Checked"/>=false），由调用方回落命令退出码。
    /// </summary>
    public readonly struct UninstallCheck
    {
        /// <summary>这次到底判没判成（false -> 参数不足，只能用命令退出码）。</summary>
        public bool Checked { get; }
        /// <summary>包目录还在（true -> 未卸载）。</summary>
        public bool StillThere { get; }
        /// <summary>包目录确实不在了（只有这一种算"卸掉了"）。</summary>
        public bool Removed => Checked && !StillThere;
        /// <summary>一句话说明依据（进日志与事件栏）。</summary>
        public string Note { get; }

        public UninstallCheck(bool checked_, bool stillThere, string note)
        {
            Checked = checked_; StillThere = stillThere; Note = note ?? "";
        }
    }

    /// <summary>
    /// 按"包目录还在不在"判这次卸载到底成没成（纯函数，便于自检；只读盘，不写盘）。
    ///
    /// 包名先过 <see cref="IsValidPackageName"/> 这道同一条白名单（与 <see cref="BuildUninstallArgs"/>
    /// 拼命令行前用的是同一个入口）：`..`、越界的分隔符分量、空白、超长、shell 元字符一律不核对磁盘、
    /// 也不执行命令，直接给 <see cref="UninstallCheck.Checked"/>=false。
    ///
    /// 为什么必须在这里拦：`Path.Combine(root, "node_modules", n.Replace('/', '\\'))` 不净化输入，
    /// `../../etc` 这类包名会让"包名非法"与"包已删除"产生同一个结论（目录不在 -> Removed=true -> 报成功），
    /// 把 H2 那条误报直接放大 —— 非法输入绝不能被读成"卸载成功"。
    /// </summary>
    public static UninstallCheck VerifyUninstalled(string? packageName, string? profileDir)
    {
        try
        {
            string n = (packageName ?? "").Trim();
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            if (n.Length == 0 || root.Length == 0)
                return new UninstallCheck(false, true, "包名或目录未知 ⇒ 只能按命令退出码判定");

            // 包名合法性先判：非法包名连"目录在不在"都不该问（问了只会得到一个会误导人的"已消失"）
            if (!IsValidPackageName(n))
                return new UninstallCheck(false, true,
                    $"包名「{n}」不是合法的 npm 包名（含越界分量/空白/非法字符或超长）⇒ 不核对磁盘、也不执行卸载命令");

            string dir = Path.Combine(root, "node_modules", n.Replace('/', Path.DirectorySeparatorChar));
            bool dirThere = Directory.Exists(dir);
            bool pkgThere = File.Exists(Path.Combine(dir, "package.json"));

            if (!dirThere) return new UninstallCheck(true, false, $"包目录已消失：{n}");
            // 目录在、package.json 没了：pnpm 删到一半的中间态 —— 不当成功（宁可让用户重试一次）
            return new UninstallCheck(true, true, pkgThere
                ? $"包目录还在：{n}（说明这次未卸载）"
                : $"包目录还在、里面已经空了：{n}（半截状态，按未卸载处理）");
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.VerifyUninstalled", ex);
            return new UninstallCheck(false, true, "核对卸载结果时出错 ⇒ 只能按命令退出码判定");
        }
    }

    /// <summary>
    /// 某个包的目录此刻在不在盘上 —— 供卸载流程在跑命令之前记下"它原本在不在"
    /// （<see cref="EvaluateUninstall"/> 的三态判定全靠这个前置事实）。
    ///
    /// 口径复用既有的 <see cref="EvaluateInstallState"/>：<c>Installed</c>（目录 + package.json）
    /// 与 <c>Broken</c>（目录在、package.json 缺的半截安装）都算"在" ——
    /// 半截残留同样要被卸载清掉，清掉之后也该判成功。
    /// 包名非法 / 空白 / 读盘出错 -> false（按"本来就没有"处理 -> 结论只会是「无需卸载」这个中性结果，
    /// 绝不会变成一次假的"卸载成功"）。
    /// </summary>
    public static bool PackageDirExists(string? packageName, string? profileDir)
        => EvaluateInstallState(packageName, profileDir) != InstallStateKind.NotInstalled;

    /// <summary>
    /// 「插件清单里还登记着这个包吗」——三态：<c>true</c> 还登记着 / <c>false</c> 已经没有了 /
    /// <c>null</c> **判不了**（清单缺失或读不成）。
    ///
    /// 读的是与 <see cref="HasDependency"/> / <see cref="DepSpec"/> **同一份清单、同一个字段**
    /// （<c>&lt;profileDir&gt;\package.json</c> 的 <c>dependencies</c>）—— 后者是全库公认的
    /// "是否登记"唯一事实依据，本判据不另立一套清单。
    ///
    /// ⚠ 判的是**键在不在**，而不是 `DepSpec(name).Length > 0`。理由是本单最要紧的方向问题：
    ///   <see cref="DepSpecIn"/> 在"键在、但值不是字符串"（例如被写成对象）时同样返回空串，
    ///   于是"还登记着"会被读成"没登记" ⇒ 半卸载被误判成卸干净 ——
    ///   那正是本单要堵的"把失败报成成功"。改成判键存在性，方向只会更严，绝不会更松。
    ///
    /// ⚠ 判不了（<c>null</c>）的三种来源：包名为空 / 清单文件不存在 / 清单不是合法 JSON 或
    ///   <c>dependencies</c> 不是对象。调用方**必须**把 <c>null</c> 当作"不能算卸干净"，
    ///   绝不许当成 <c>false</c>（把"读不出清单"当成"清单干净"又是一次谎报成功）。
    /// </summary>
    public static bool? ManifestDeclaresDependency(string? packageName, string? profileDir)
    {
        try
        {
            string n = (packageName ?? "").Trim();
            if (n.Length == 0) return null;
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            if (root.Length == 0) return null;

            string manifest = Path.Combine(root, "package.json");
            if (!File.Exists(manifest)) return null;      // 没有清单可读 -> 判不了，绝不当作"没登记"

            using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
            if (!doc.RootElement.TryGetProperty("dependencies", out var deps) ||
                deps.ValueKind != JsonValueKind.Object)
                return null;                              // 结构不合预期 -> 判不了（与 FindMissingFromManifest 同款）

            foreach (var d in deps.EnumerateObject())
                if (d.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.ManifestDeclaresDependency", ex);
            return null;                                  // 读不成 -> 判不了
        }
    }

    /// <summary>
    /// 一次卸载的**四态结论**（比布尔多两态：半卸载、判不了）——
    /// 供调用方给出彼此不同、且都如实的说法，而不是把三件事压成"成功/失败"。
    /// </summary>
    public enum UninstallOutcome
    {
        /// <summary>包目录没了 **且** 清单里那一条也没了 ⇒ 真卸干净了（唯一可报"已卸载"的一态）。</summary>
        Clean,
        /// <summary>
        /// 包目录没了、**但清单里还登记着** ⇒ 半卸载（本单缺陷）。
        /// 界面若显示"已卸载"，用户会以为卸干净了，实际下次任何一次安装都会按清单把它装回来。
        /// </summary>
        HalfDone,
        /// <summary>包目录还在 ⇒ 没卸掉（无论清单如何）。</summary>
        NotRemoved,
        /// <summary>包目录没了、但清单读不出来 ⇒ 判不了：不敢算卸干净。</summary>
        Undetermined
    }

    /// <summary>
    /// **本单的核心判据（纯函数，便于自检；不读盘、不抛、不写盘）**：把"包目录"与"清单"两条
    /// 事实合成一个结论。调用方先各自取好这两条事实，再由本函数合成 —— 这样判据本身可被穷举断言。
    ///
    /// 真值表（输入 → 输出）：
    ///   <c>dirGone=true</c>  + <c>stillInManifest=false</c> ⇒ <see cref="UninstallOutcome.Clean"/>
    ///   <c>dirGone=true</c>  + <c>stillInManifest=true</c>  ⇒ <see cref="UninstallOutcome.HalfDone"/>   ★ 本单缺陷
    ///   <c>dirGone=true</c>  + <c>stillInManifest=null</c>  ⇒ <see cref="UninstallOutcome.Undetermined"/>
    ///   <c>dirGone=false</c> + 任意                          ⇒ <see cref="UninstallOutcome.NotRemoved"/>
    ///
    /// ⚠ 两条方向上的硬约束（本单要钉死的）：
    ///   ① **只有 <see cref="UninstallOutcome.Clean"/> 才算"已卸载"** —— 其余三态一律不得被
    ///      调用方报成成功（见 <see cref="UninstallResult.Removed"/> 只在该态置真）；
    ///   ② **本函数只会把结论收紧、绝不放松**：相对"只看目录"的旧口径，
    ///      <c>dirGone=true</c> 这一支新增了"清单也得干净"才给 Clean ——
    ///      于是原来会被报成功的"目录没了但清单还在"现在落 HalfDone；
    ///      而旧的"报失败"情形（<c>dirGone=false</c>）一字未动。
    ///      ⇒ **不存在任何"失败变成功"的迁移**（本项目刚修过一次谎报成功，见
    ///      <c>SnapshotManager.ClassifyRestoreLine</c> 的前缀判据）。
    ///
    /// 为什么 <paramref name="stillInManifest"/> 用可空布尔："判不了"必须与"没登记"分开 ——
    /// 把"读不出清单"当成"清单干净"，就是又一次把失败报成成功。
    /// </summary>
    public static UninstallOutcome ClassifyUninstall(bool dirGone, bool? stillInManifest)
    {
        if (!dirGone) return UninstallOutcome.NotRemoved;            // 目录还在 -> 一定没卸掉（清单不参与）
        if (stillInManifest == null) return UninstallOutcome.Undetermined;
        return stillInManifest.Value ? UninstallOutcome.HalfDone : UninstallOutcome.Clean;
    }

    /// <summary>
    /// 卸载动作的唯一结论入口（与 <c>MainWindow.EvaluateUpdate</c> 对称）。
    /// 先看"操作前它原本在不在"这个前置事实，再看"现在还在不在"、"清单里还登记着吗"，
    /// 判不了才回落命令退出码。见 <see cref="EvaluateUninstall"/>。
    /// </summary>
    public readonly struct UninstallResult
    {
        /// <summary>命令退出码是不是 0。</summary>
        public bool CmdOk { get; }
        /// <summary>磁盘事实能不能判（false -> 只能用 <see cref="CmdOk"/>）。</summary>
        public bool Measured { get; }
        /// <summary>这次到底卸掉没有（只有真正卸掉了才是 true；"本来就没装"是 false）。</summary>
        public bool Removed { get; }
        /// <summary>
        /// 操作前这个包本来就没装（或包名非法 -> 根本没得卸）。
        /// 这一态既不是成功也不是失败 —— 调用方要给中性文案「无需卸载」，
        /// 绝不许报绿色的"已卸载"（本单 H2：对显示「未安装」的卡片点卸载，命令必然失败却报成功）。
        /// </summary>
        public bool AlreadyAbsent { get; }
        /// <summary>命令失败、包却确实没了 —— "虚惊一场"，日志里要留证据。</summary>
        public bool NoteDowngraded { get; }
        /// <summary>判定说明。</summary>
        public string Note { get; }

        /// <summary>
        /// 四态结论（<see cref="UninstallOutcome"/>）。<see cref="Removed"/> 只在
        /// <see cref="UninstallOutcome.Clean"/> 时为真 —— 这是"绝不把失败报成成功"的唯一闸口。
        /// </summary>
        public UninstallOutcome Outcome { get; }

        /// <summary>
        /// **半卸载**：包目录确实没了，但插件清单里**还登记着**这一个包（本单缺陷）。
        /// 这一态**绝不是成功**：下次任何一次安装都会按清单把它装回来。
        /// 调用方必须给与"已卸载"不同的文案，并告诉用户下一步。
        /// </summary>
        public bool HalfDone => Outcome == UninstallOutcome.HalfDone;

        /// <summary>
        /// 清单里此刻还登记着这个包吗：<c>true</c> 还登记 / <c>false</c> 已移除 / <c>null</c> 判不了。
        /// 与 <see cref="HalfDone"/> 的区别：本属性在"目录还在"时也可能为 <c>true</c>
        /// （没卸掉且清单还在），<see cref="HalfDone"/> 专指"目录没了、清单还在"。
        /// </summary>
        public bool? ManifestStillDeclared { get; }

        /// <summary>清单这一条事实到底判没判成（false -> 只能说"核对不了清单"，不得算卸干净）。</summary>
        public bool ManifestChecked => ManifestStillDeclared != null;

        /// <summary>是否"真卸掉了"（= <see cref="Removed"/>，语义别名，便于调用点读起来直白）。</summary>
        public bool Succeeded => Removed;

        /// <summary>中性结果：无需卸载（本来就没有），既不报成功也不报失败。</summary>
        public bool Unnecessary => AlreadyAbsent;

        public UninstallResult(bool cmdOk, bool measured, bool removed, string note,
                               bool alreadyAbsent = false,
                               UninstallOutcome outcome = UninstallOutcome.NotRemoved,
                               bool? manifestStillDeclared = null)
        {
            CmdOk = cmdOk; Measured = measured;
            // ⚠ 不变量（本单的防谎报总闸）：**判得动磁盘**时，只有 Clean 才允许 removed=true。
            //   任何调用点就算误传了 removed:true，只要 outcome 不是 Clean，这里也会把它压回 false。
            //   写死在这里而不是只靠调用点自觉 —— 判据错了不该有机会变成一次绿色"已卸载"。
            //   判不动磁盘（Measured=false）时维持原样：那时结论本来就"回落命令退出码"，
            //   由 cmdOk 决定 removed（调用点传的就是 cmdOk），与本单无关、不得改动。
            Removed = measured ? (removed && outcome == UninstallOutcome.Clean) : removed;
            AlreadyAbsent = alreadyAbsent;
            Outcome = outcome;
            ManifestStillDeclared = manifestStillDeclared;
            // "虚惊一场"只在真卸掉了时才算：本来就没有、命令又失败的情形不是虚惊（是压根没得卸）
            NoteDowngraded = Removed && !cmdOk; Note = note ?? "";
        }
    }

    /// <summary>
    /// 卸载成败判定（纯函数，便于自检；只读盘）。四态（在既有三态之上补了"半卸载"，见下）：
    ///   ① <paramref name="existedBefore"/>=false -> 「无需卸载」（中性；既不成功也不失败）
    ///      —— 这台机器上本来就没有这个包，命令失败是必然的，不能读成"卸载成功"；
    ///   ② 原本在、目录消失 **且清单里那一条也没了** -> 成功
    ///      （哪怕命令退出码非零 —— 事实优先，这是既有正确部分，保留）；
    ///   ③ 原本在、目录消失 **但清单里还登记着** -> **半卸载**（本单缺陷：绝不报成功）；
    ///   ④ 原本在、目录还在 -> 失败（哪怕命令退出码是 0 —— 事实优先）；
    ///   ⑤ 判不了（包名/目录未知或包名非法）-> 如实回落命令退出码。
    ///
    /// <paramref name="existedBefore"/> 由调用方在跑命令之前用
    /// <see cref="PackageDirExists"/> 取好；不传（null）时退回两态旧口径 —— 这条兼容只是为了不改变
    /// 既有调用点的签名语义，产品路径必须传，否则 H2 那种"本来就没装却报成功"会原样复现。
    ///
    /// 为什么必须补上"清单"这条事实（本单根因）：原来只判"包目录在不在"
    /// （<see cref="VerifyUninstalled"/>），而 pnpm 把目录删掉、清单里那一行却留着的情形完全存在
    /// （现场：`node_modules\dsh-univer-office` 已消失，`package.json` 的 `dependencies` 里
    /// 仍写着 `"dsh-univer-office": "^0.3.2"`）⇒ 界面显示「已卸载」、用户以为卸干净了，
    /// 实际下次任何一次安装都会按清单把它装回来。判据少看一条事实，就是把失败报成成功。
    ///
    /// ⚠ 方向约束（本单核心，绝不许放宽）：
    ///   · **只有"目录没了 + 清单也没了"才给 <see cref="UninstallResult.Removed"/>=true**；
    ///   · 相对旧口径，本函数**只收紧、不放松** —— 旧口径下 <c>dirGone=true</c> 一律报成功，
    ///     现在其中"清单还在"与"清单判不了"两支被降级为半卸载/判不了；
    ///     旧口径下报失败的那一支（目录还在）逻辑一字未动。
    ///   · 因此**不存在任何"原来报失败、现在报成功"的迁移**。
    ///
    /// ⚠ 新判据**只在清单文件确实存在**时生效（<paramref name="manifestPath"/> 存在）：
    ///   没有清单文件时"清单里还登记着"这条事实根本无从谈起，也就没有"半卸载"可言 ——
    ///   此时维持旧的"只看目录"口径（这是既有的正确部分，也与既有自检样本一致）。
    ///   这条限定的方向是安全的：它**只影响"清单文件不存在"这一种情形**，
    ///   而本单缺陷恰恰是"清单文件存在、里面还留着那一行"。
    /// </summary>
    public static UninstallResult EvaluateUninstall(string packageName, bool cmdOk, string? profileDir,
                                                    bool? existedBefore = null,
                                                    string? manifestPath = null)
    {
        // 包名非法：不核对磁盘、结论只能是"判不了"-> 回落命令退出码（与 VerifyUninstalled 同一条白名单）
        if (!IsValidPackageName((packageName ?? "").Trim()))
        {
            string shown = (packageName ?? "").Trim();
            return new UninstallResult(cmdOk, false, cmdOk,
                $"包名「{(shown.Length > 40 ? shown.Substring(0, 40) + "…" : shown)}」不是合法的 npm 包名 ⇒ "
                + (cmdOk ? "只能按命令退出码判成功" : "只能按命令退出码判失败"),
                outcome: cmdOk ? UninstallOutcome.Clean : UninstallOutcome.NotRemoved);
        }

        var v = VerifyUninstalled(packageName, profileDir);
        if (!v.Checked) return new UninstallResult(cmdOk, false, cmdOk,
            cmdOk ? "核对不了磁盘状态，按命令退出码判成功" : "核对不了磁盘状态，按命令退出码判失败",
            outcome: cmdOk ? UninstallOutcome.Clean : UninstallOutcome.NotRemoved);

        // ── ① 前置事实：本来就没装 -> 无需卸载（中性）──
        //    必须用操作前取到的值下这个结论：只看"现在目录不在"分不开"卸掉了"与"从来就没有过"。
        if (existedBefore == false && v.Removed)
            return new UninstallResult(cmdOk, true, false,
                $"无需卸载：{v.Note}（操作前本机就没有这个包，不是这次卸掉的）", alreadyAbsent: true,
                outcome: UninstallOutcome.NotRemoved);

        // ── ② 新增事实：清单里还登记着这个包吗 ──
        //    清单默认取 <profileDir>\package.json（与 DepSpec / HasDependency 同一份）；
        //    manifestPath 只为自检注入样本用（与 PackageFileOverrideForTest 同一套做法）。
        //    ⚠ 存在性检查与实际读取必须落在**同一份文件**上：manifestPath 给的是文件路径，
        //      而 ManifestDeclaresDependency 按目录读，所以这里先把目录算出来再统一用它 ——
        //      否则"检查了 A 文件、却读了 B 文件"，判据就会在自检样本上悄悄失真。
        string manifestDir;
        if (!string.IsNullOrWhiteSpace(manifestPath))
        {
            // 路径不合法（非法字符等）-> 判不了，按"清单判不了"处理，绝不抛给调用方
            try { manifestDir = Path.GetDirectoryName(Path.GetFullPath(manifestPath!)) ?? ""; }
            catch (Exception ex)
            {
                Logger.LogError("PluginManager.EvaluateUninstall(manifestPath)", ex);
                manifestDir = "";
            }
        }
        else
        {
            manifestDir = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
        }

        bool manifestExists = manifestDir.Length > 0
                              && File.Exists(Path.Combine(manifestDir, "package.json"));

        // 只有"清单文件确实存在"时才让清单这条事实参与判定（理由见方法说明末段）：
        // 不存在 ⇒ 退回旧的"只看目录"口径（Clean / NotRemoved 二态）——
        //   ⚠ 这里**不能**把 null 交给 ClassifyUninstall：那会得到 Undetermined（判不了），
        //     把"清单文件本来就不存在"误降级成"清单读不出来"，从而把旧的正确成功判成失败。
        //     两者的区别是本质的：前者没有"半卸载"可言，后者是"有清单却读不出、不敢算卸干净"。
        UninstallOutcome outcome;
        bool? stillDeclared;
        if (manifestExists)
        {
            stillDeclared = ManifestDeclaresDependency(packageName, manifestDir);
            outcome = ClassifyUninstall(!v.StillThere, stillDeclared);
        }
        else
        {
            stillDeclared = null;                     // 无从谈起（非"判不了"）
            outcome = v.StillThere ? UninstallOutcome.NotRemoved : UninstallOutcome.Clean;
        }

        switch (outcome)
        {
            case UninstallOutcome.Clean:
                // ⚠ 措辞必须与事实一致：没有清单文件时**不能**说"清单里已不再登记它"
                //   （那句会变成一次无根据的断言）。
                return new UninstallResult(cmdOk, true, true,
                    manifestExists ? $"{v.Note}；插件清单里也已不再登记它"
                                   : $"{v.Note}（本机没有插件清单文件，无从核对清单）",
                    outcome: outcome, manifestStillDeclared: stillDeclared);

            case UninstallOutcome.HalfDone:
                // ★ 本单缺陷现场：目录没了、清单还在 ⇒ 绝不能报成功
                return new UninstallResult(cmdOk, true, false,
                    $"包目录已消失，但插件清单里**仍登记着**「{packageName}」⇒ 只算卸掉一半，"
                    + "下次安装会按清单把它装回来（需要把清单里这一条也移除才算卸干净）",
                    outcome: outcome, manifestStillDeclared: stillDeclared);

            case UninstallOutcome.Undetermined:
                return new UninstallResult(cmdOk, true, false,
                    $"{v.Note}；但插件清单读不出来 ⇒ 无法确认清单里是否还登记着它，不敢算卸干净",
                    outcome: outcome, manifestStillDeclared: stillDeclared);

            default:
                // 目录还在 -> 没卸掉（清单这条事实不改变这个结论，仍如实带上供调用方说明）
                return new UninstallResult(cmdOk, true, false, v.Note,
                    outcome: outcome, manifestStillDeclared: stillDeclared);
        }
    }

    /// <summary>
    /// 卸载判定的**落盘取证文本**（唯一入口，纯函数）：一次卸载结论必须能在日志里查到
    /// 「哪个包 · 目录状态 · 清单状态 · 结论」四样 —— 少一样，事后就无法复盘"到底卸干净没有"。
    ///
    /// 调用方拿到后交给 <c>Logger.NoteDiagnosis</c> 落盘
    /// （⚠ <c>Logger.Log</c> 是空实现，走它等于没记）。
    ///
    /// <paramref name="label"/> 只是这条取证的前缀（单个卸载="卸载判定"、批量卸载="批量卸载判定"）：
    /// **口径四样一个字都不改** —— 前缀区分场景、口径同源，事后对账时才知道两条路径说的是同一件事。
    /// </summary>
    public static string UninstallEvidenceText(string packageName, UninstallResult r, bool userStopped = false, string label = "卸载判定")
    {
        string lbl = string.IsNullOrWhiteSpace(label) ? "卸载判定" : label.Trim();
        string n = (packageName ?? "").Trim();
        string dir = r.Measured
            ? (r.Outcome == UninstallOutcome.NotRemoved ? "包目录仍在" : "包目录已消失")
            : "包目录判不了";
        string manifest = r.ManifestStillDeclared == null
            ? "清单判不了"
            : (r.ManifestStillDeclared.Value ? "清单里仍登记着" : "清单里已移除");
        string verdict = r.Unnecessary ? "无需卸载（操作前本机就没有）"
            : r.Outcome == UninstallOutcome.Clean ? "真卸干净"
            : r.Outcome == UninstallOutcome.HalfDone ? "**半卸载：目录没了、清单还在**（下次安装会装回来）"
            : r.Outcome == UninstallOutcome.Undetermined ? "判不了（清单读不出，不敢算卸干净）"
            : "没卸掉";

        return $"{lbl}「{n}」：{dir} · {manifest} · 命令退出码0={r.CmdOk}"
             + (userStopped ? " · **用户主动停止**" : "")
             + $" · 结论={verdict}。依据：{r.Note}";
    }

    /// <summary>
    /// 半卸载时给用户的**下一步**（唯一入口，纯函数）：不含命令行、网址与内部标识，
    /// 只说明"它还会被装回来"和该怎么办。
    /// </summary>
    public static string HalfUninstallAdvice(string packageName)
        => $"「{(packageName ?? "").Trim()}」的包文件已经删掉，但插件清单里还留着它这一条记录。\n\n"
         + "现在还不算卸载完成 —— 之后任何一次安装插件，都会按这条记录把它重新装回来。\n\n"
         + "下一步：先点「刷新」看它是否仍出现在插件列表里；若仍在，请重新执行一次卸载。"
         + "若反复出现同样情况，请把日志一并反馈（日志里记着这一次的清单状态）。";

    /// <summary>
    /// 清单体检的结果。
    /// <see cref="Readable"/>=false 表示这份清单根本无法读取（文件不存在/非合法 JSON）——
    /// 那不属于"缺包"，绝不能误判为"清单中所有包均未安装"。
    /// </summary>
    public readonly struct ManifestCheck
    {
        /// <summary>清单本身读没读成（false -> <see cref="Missing"/> 一定为空，不可据此下结论）。</summary>
        public bool Readable { get; }
        /// <summary>清单的 dependencies 总条数。</summary>
        public int Declared { get; }
        /// <summary>「清单里有、盘上没有」的包名（按清单里的原始顺序）。</summary>
        public IReadOnlyList<string> Missing { get; }

        public ManifestCheck(bool readable, int declared, IReadOnlyList<string> missing)
        {
            Readable = readable; Declared = declared;
            Missing = missing ?? Array.Empty<string>();
        }

        public bool HasMissing => Missing.Count > 0;
    }

    /// <summary>
    /// 启动前的清单体检（纯函数）：读 profile\package.json 的 dependencies，
    /// 逐个看 node_modules\&lt;包&gt;\package.json 在不在；返回「清单里有、盘上没有」那些包名。
    ///
    /// 为什么要有这一步（现场诊断包的原文，1.3.36 自己导出的摘要）：
    ///   引擎状态: 未运行
    ///   Error: dsh: cannot resolve profile bundle "@furongjun1999/dsh-memory" from the dsh installation or
    ///   …\profiles\web; run 'dsh plugin --profile web install' if its dependency is not installed
    /// dsh 在加载 profile 时即会因这种缺失直接失败 -> 用户先看到"启动失败"弹窗；
    /// 而既有的自愈逻辑挂在"打开插件页 -> 取 loader id"这条流程中，需等用户点开插件页才执行（现场延迟约两分钟）。
    /// 这里将其提前到拉起引擎之前，判据不是解析 dsh 的报错，而是磁盘事实（清单 vs node_modules）。
    ///
    /// 判定只看 package.json 是否存在，不看版本 —— 部分插件存在目录存在、version 字段缺失的情况
    /// （见 <see cref="ReadInstalledVersion"/>），按版本判定会把正常插件误判为未安装。
    /// 无法读取清单时返回 Readable=false（<see cref="ManifestCheck.Missing"/> 为空），绝不误判。
    /// </summary>
    public static ManifestCheck FindMissingFromManifest(string? profileDir)
    {
        var missing = new List<string>();
        try
        {
            if (string.IsNullOrWhiteSpace(profileDir)) return new ManifestCheck(false, 0, missing);
            string manifest = Path.Combine(profileDir!, "package.json");
            if (!File.Exists(manifest)) return new ManifestCheck(false, 0, missing);

            using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
            if (!doc.RootElement.TryGetProperty("dependencies", out var deps) ||
                deps.ValueKind != JsonValueKind.Object)
                return new ManifestCheck(false, 0, missing);

            int declared = 0;
            foreach (var d in deps.EnumerateObject())
            {
                declared++;
                string pj = PackageJsonFor(profileDir!, d.Name);
                if (pj.Length > 0 && !File.Exists(pj)) missing.Add(d.Name);
            }
            return new ManifestCheck(true, declared, missing);
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.FindMissingFromManifest", ex);
            return new ManifestCheck(false, 0, missing);      // 读不成 -> 不误判
        }
    }

    /// <summary>
    /// 启动失败/体检失败时向用户展示的说明：「是哪个包未安装」。
    /// 现场要求：让人一眼知道该重装或卸载哪个插件 —— 所以包名必须点出来，且不许含糊成"某个插件"。
    /// </summary>
    public static string MissingPackagesNote(IEnumerable<string>? missing)
    {
        var list = (missing ?? Enumerable.Empty<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList();
        if (list.Count == 0) return "";
        return $"插件清单中登记了 {string.Join("、", list)}，但本机未安装（启动前的自动重新安装也未成功）"
             + " —— 请在插件页重新安装该插件，或在「本地插件」页卸载它。";
    }

    /// <summary>
    /// 启动前体检的取证文本（纯函数、唯一入口）。
    /// 形态与 UninstallEvidenceText 同一套：四样固定（清单登记 · 磁盘现状 · 命令状态）+ 结论 + 依据。
    /// 为什么要有它：启动前体检失败时，界面只点名"哪个包没装上"，日志里也只有零散几行；
    ///   复盘真正要回答的是三个问题 —— 清单当初登记了什么、盘上现在还缺什么、
    ///   那条安装命令到底跑没跑、跑成了没有。这四样必须**一次落齐、落在同一行**，
    ///   否则日志里隔着几十行、对不上号，事后只能靠猜。
    /// 口径要点（不许被"退出码 0"带偏）：
    ///   · 补装后没复核成（抛异常等）⇒ 盘上状态判不了，绝不拿补装**之前**那份缺项当"现在还缺"
    ///     （那是补装前的快照，说成现在的状态＝凭空断言）；
    ///   · 初次清单读不出 ⇒ 结论只能是"判不了"，不许说"补齐了"（读不出不等于装好了）；
    ///   · 复核那次清单读不出 ⇒ 盘上状态同样判不了（清单与盘上出自同一次核对）；
    ///   · 命令退出码 0 ≠ 补齐了 —— 磁盘复核仍缺就是没补齐（退出码只说明命令自称成功）；
    ///   · 命令没跑（缺 Git 闸门）⇒ 命令状态写"未执行"，不许写成"退出码0=否"
    ///     （那会误导成"跑过但失败"，把没做过的动作记成做过）。
    /// 调用方必须把返回值交给 Logger.NoteDiagnosis 落盘（注意：Logger.Log 是空实现，走它等于没记）。
    /// <param name="missing">初次体检那次读到的缺项（清单登记了、盘上没装）。</param>
    /// <param name="stillMissing">复核那次读到的仍缺项；补装后没复核成时它只是补装**之前**的快照。</param>
    /// <param name="manifestReadable">
    ///   初次体检那一次的清单是否可读（**不是**复核那次）—— 只决定"清单登记了什么"那一段怎么写。
    /// </param>
    /// <param name="recheckRan">补装后有没有真的复核过一次（异常路径为 false）。</param>
    /// <param name="recheckReadable">
    ///   复核那一次的清单是否可读 —— 决定"盘上现状"能不能判。
    ///   ⚠ 与 <paramref name="manifestReadable"/> 必须是两个独立事实：两个"读不出"各自指向不同的结论
    ///   （初次读不出 ⇒ 清单判不了；复核读不出 ⇒ 盘上判不了），合成一个参数就会互相顶替。
    /// </param>
    /// <param name="commandRan">那条安装命令到底跑没跑（缺 Git 闸门 ⇒ 从没跑过）。</param>
    /// <param name="commandOk">跑起来了的话退出码是不是 0（注意：0 ≠ 补齐了，以磁盘复核为准）。</param>
    /// <param name="commandNote">命令备注／失败尾部输出（会被截断到 200 字）。</param>
    /// </summary>
    public static string PreflightEvidenceText(
        IEnumerable<string>? missing,
        IEnumerable<string>? stillMissing,
        bool manifestReadable,
        bool recheckRan,
        bool recheckReadable,
        bool commandRan,
        bool commandOk,
        string? commandNote)
    {
        var miss = (missing ?? Enumerable.Empty<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList();
        var left = (stillMissing ?? Enumerable.Empty<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList();

        string n = miss.Count > 0 ? string.Join("、", miss) : "（无）";
        string manifest = !manifestReadable ? "清单判不了"
            : (miss.Count > 0 ? $"清单里登记着 {n}" : "清单读得出来、没登记缺项");
        // 盘上状态判不了有三种情形，都不许硬说：
        //   · 补装后没复核成（异常）—— left 只是补装前的快照，说成现在的状态＝凭空断言；
        //   · 复核时清单读不出 —— 清单与盘上出自同一次核对，读不出就都判不了。
        string disk = !recheckRan ? "盘上判不了（补装后没复核成）"
            : !recheckReadable ? "盘上判不了（复核清单读不出）"
            : (left.Count > 0 ? $"盘上仍缺 {string.Join("、", left)}" : "盘上已补齐");
        string cmd = !commandRan ? "安装命令未执行（退出码不适用）"
            : $"安装命令退出码0={(commandOk ? "是" : "否")}";

        string verdict = !recheckRan ? "判不了（补装后没复核成，不敢算补齐）"
            : !recheckReadable ? "判不了（复核清单读不出，不敢算补齐）"
            : left.Count == 0 ? "补齐了"
            : !commandRan ? "未补齐（没跑安装命令）"
            : !commandOk ? "未补齐（安装命令未成功执行）"
            : "未补齐（命令退出码 0，但磁盘上仍缺）";

        string note = (commandNote ?? "").Trim();
        if (note.Length > 200) note = note.Substring(0, 200) + "…";
        string basis = !recheckRan
            ? $"补装后没复核成，盘上状态判不了：{note}"
            : !commandRan
                ? $"未执行安装命令：{note}"
                : commandOk
                    ? $"安装命令退出码 0 ⇒ 以磁盘复核为准（{disk}）"
                    : $"安装命令未成功执行：{note}";

        return $"启动前体检判定「{n}」：{manifest} · {disk} · {cmd} · 结论={verdict}。依据：{basis}";
    }

    /// <summary>插件清单中是否登记了该包（判定"是否已安装"的唯一事实依据）。</summary>
    public static bool HasDependency(string name, string? profileDir) => DepSpec(name, profileDir).Length > 0;

    /// <summary>
    /// 从安装源里取出包名（清单里的键）：
    ///   `@scope/name@0.3.2` -> `@scope/name`；`@scope/name` -> 原样；
    ///   `github:o/r` / `git+https://…` / `https://…` / 本地路径 -> 空串（这类装完不一定以包名登记，判不了就交给命令退出码）。
    /// </summary>
    public static string PackageNameFromSource(string? source)
    {
        try
        {
            string s = (source ?? "").Trim().Trim('"');
            if (s.Length == 0) return "";
            if (s.StartsWith("github:", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("git+", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("git://", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith(".") || s.Contains("\\")) return "";
            int at = s.LastIndexOf('@');
            return at > 0 ? s.Substring(0, at) : s;
        }
        catch { return ""; }
    }
    /// <summary>读锁文件文本（插件真实版本与 git 提交的唯一凭据）。</summary>
    public static string LockText(string? profileDir)
    {
        try
        {
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            string p = Path.Combine(root, "pnpm-lock.yaml");
            return File.Exists(p) ? File.ReadAllText(p) : "";
        }
        catch { return ""; }
    }
    /// <summary>
    /// pnpm 安装树健康状态（只读盘，不改任何文件）。
    ///
    /// 现场两类损坏都落在这里：
    ///   · <c>node_modules</c> 在，但 pnpm 自己的 <c>.modules.yaml</c> / <c>.pnpm</c> 不在；
    ///     下一次单包更新会被 pnpm 当成整棵树缺失，退化成数百个包的重建；
    ///   · 清单里声明的包目录在、<c>package.json</c> 却缺（半截安装）。pnpm 的目录交换会固定
    ///     在它上面报 <c>os error 32</c>，后续所有写操作都“被锁”。
    /// </summary>
    public readonly struct PnpmInstallHealth
    {
        public bool ProfilePresent { get; }
        public bool LockfilePresent { get; }
        public bool NodeModulesPresent { get; }
        public bool MetadataPresent { get; }
        public IReadOnlyList<string> DeclaredPackages { get; }
        public IReadOnlyList<string> MissingPackages { get; }
        public IReadOnlyList<string> BrokenPackages { get; }
        public string Note { get; }

        public bool NeedsRepair
            => ProfilePresent
               && DeclaredPackages.Count > 0
               && (!LockfilePresent || !NodeModulesPresent || !MetadataPresent
                   || MissingPackages.Count > 0 || BrokenPackages.Count > 0);

        public PnpmInstallHealth(bool profilePresent, bool lockfilePresent, bool nodeModulesPresent,
            bool metadataPresent, IReadOnlyList<string> declaredPackages,
            IReadOnlyList<string> missingPackages, IReadOnlyList<string> brokenPackages, string note)
        {
            ProfilePresent = profilePresent;
            LockfilePresent = lockfilePresent;
            NodeModulesPresent = nodeModulesPresent;
            MetadataPresent = metadataPresent;
            DeclaredPackages = declaredPackages ?? Array.Empty<string>();
            MissingPackages = missingPackages ?? Array.Empty<string>();
            BrokenPackages = brokenPackages ?? Array.Empty<string>();
            Note = note ?? "";
        }
    }

    /// <summary>
    /// 读取 profile 清单里声明的直接依赖（只读）。包名必须通过白名单才会返回，
    /// 这样后续按名字清理残目录时不会把异常键带进文件系统操作。
    /// </summary>
    public static List<string> DeclaredDependencyNames(string? profileDir)
    {
        var names = new List<string>();
        try
        {
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            string packageJson = Path.Combine(root, "package.json");
            if (!File.Exists(packageJson)) return names;
            using var doc = JsonDocument.Parse(File.ReadAllText(packageJson));
            if (!doc.RootElement.TryGetProperty("dependencies", out var deps)) return names;
            foreach (var prop in deps.EnumerateObject())
            {
                string n = (prop.Name ?? "").Trim();
                if (IsValidPackageName(n)) names.Add(n);
            }
        }
        catch (Exception ex) { Logger.LogError("PluginManager.DeclaredDependencyNames", ex); }
        return names.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// pnpm 是否使用 hoisted 布局。hoisted 树通常没有 <c>node_modules\.pnpm</c>，
    /// 因此不能把该目录缺失单独判成安装树损坏。优先读安装时生成的 .modules.yaml，
    /// 再回退到工作区与 .npmrc 的显式配置；未配置时按 pnpm 默认的 isolated 处理。
    /// </summary>
    internal static bool PnpmUsesHoistedNodeLinker(string? profileDir)
    {
        try
        {
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            string[] candidates =
            {
                Path.Combine(root, "node_modules", ".modules.yaml"),
                Path.Combine(root, "pnpm-workspace.yaml"),
                Path.Combine(root, ".npmrc")
            };
            foreach (string file in candidates)
            {
                if (!File.Exists(file)) continue;
                foreach (string raw in File.ReadLines(file))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)
                        || line.StartsWith(";", StringComparison.Ordinal)) continue;
                    var match = Regex.Match(line,
                        @"^(?:nodeLinker|node-linker)\s*[:=]\s*['\""]?([^#;\s'\""]+)",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    if (!match.Success) continue;
                    return match.Groups[1].Value.Equals("hoisted", StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        catch (Exception ex) { Logger.LogError("PluginManager.PnpmUsesHoistedNodeLinker", ex); }
        return false;
    }

    /// <summary>修复安装树时选择安装参数：无锁文件时不能先跑注定失败的 frozen install。</summary>
    internal static string BuildPnpmRepairInstallArgs(bool lockfilePresent)
        => lockfilePresent
            ? "install --frozen-lockfile --config.confirmModulesPurge=false"
            : "install --config.confirmModulesPurge=false";
    /// <summary>
    /// 检查 pnpm 依赖树是否处于可安全写入的完整状态。判定只看可复核的磁盘事实：
    /// 清单 / 锁文件 / node_modules / <c>.modules.yaml</c> / <c>.pnpm</c>，以及每个直接依赖的包目录。
    /// </summary>
    public static PnpmInstallHealth EvaluatePnpmInstallHealth(string? profileDir)
    {
        try
        {
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            bool profile = File.Exists(Path.Combine(root, "package.json"));
            bool lockfile = File.Exists(Path.Combine(root, "pnpm-lock.yaml"));
            string nodeModulesDir = Path.Combine(root, "node_modules");
            bool nodeModules = Directory.Exists(nodeModulesDir);
            bool modulesManifest = File.Exists(Path.Combine(nodeModulesDir, ".modules.yaml"));
            bool virtualStore = Directory.Exists(Path.Combine(nodeModulesDir, ".pnpm"));
            bool metadata = modulesManifest
                && (virtualStore || PnpmUsesHoistedNodeLinker(root));

            var declared = DeclaredDependencyNames(root);
            var missing = new List<string>();
            var broken = new List<string>();
            foreach (string name in declared)
            {
                var state = EvaluateInstallState(name, root);
                if (state == InstallStateKind.NotInstalled) missing.Add(name);
                else if (state == InstallStateKind.Broken) broken.Add(name);
            }

            string note = $"profile={(profile ? "有" : "缺")}、锁文件={(lockfile ? "有" : "缺")}、"
                        + $"依赖目录={(nodeModules ? "有" : "缺")}、pnpm元数据={(metadata ? "完整" : "缺")}、"
                        + $"未安装={missing.Count}、半截安装={broken.Count}";
            return new PnpmInstallHealth(profile, lockfile, nodeModules, metadata,
                declared, missing, broken, note);
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.EvaluatePnpmInstallHealth", ex);
            return new PnpmInstallHealth(false, false, false, false,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
                "无法读取 pnpm 安装树状态");
        }
    }

    /// <summary>
    /// 从 pnpm-lock.yaml 的根 importer 读取某个依赖声明的 specifier。
    /// 这个值必须与 package.json 的声明一致，才能证明锁文件不是旧清单留下的半提交。
    /// </summary>
    public static string ReadLockedSpecifier(string? profileDir, string? packageName)
    {
        try
        {
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            string p = Path.Combine(root, "pnpm-lock.yaml");
            if (!File.Exists(p)) return "";
            return LockedImporterSpecifier(File.ReadAllText(p), packageName);
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.ReadLockedSpecifier", ex);
            return "";
        }
    }

    /// <summary>
    /// 从 pnpm-lock.yaml 的根 importer 里读取某个 npm 包实际解析到的版本。
    /// git / tarball 等没有 semver 的条目返回空串；格式认不出时也返回空串，由调用方失败关闭。
    /// </summary>
    public static string ReadLockedVersion(string? profileDir, string? packageName)
    {
        try
        {
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            string p = Path.Combine(root, "pnpm-lock.yaml");
            if (!File.Exists(p)) return "";
            return LockedImporterVersion(File.ReadAllText(p), packageName);
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.ReadLockedVersion", ex);
            return "";
        }
    }

    /// <summary>纯文本解析入口（自检可直接喂锁文件样本，不碰真实 profile）。</summary>
    internal static string LockedImporterVersion(string? lockText, string? packageName)
        => LockedImporterField(lockText, packageName, "version");

    /// <summary>纯文本解析入口：读取根 importer 中某个依赖的 specifier。</summary>
    internal static string LockedImporterSpecifier(string? lockText, string? packageName)
        => LockedImporterField(lockText, packageName, "specifier");

    private static string LockedImporterField(string? lockText, string? packageName, string fieldName)
    {
        string wanted = (packageName ?? "").Trim();
        string field = (fieldName ?? "").Trim();
        if (wanted.Length == 0 || field.Length == 0 || string.IsNullOrWhiteSpace(lockText)) return "";

        string[] lines = lockText!.Replace("\r", "").Split('\n');
        bool inImporters = false;
        bool inRootImporter = false;
        bool inDependencyBlock = false;
        int dependencyIndent = -1;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string t = line.Trim();
            if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal)) continue;
            int indent = line.Length - line.TrimStart().Length;

            if (!inImporters)
            {
                if (indent == 0 && t.Equals("importers:", StringComparison.Ordinal)) inImporters = true;
                continue;
            }

            // importers 的所有子项都缩进；回到任意顶层键（packages / snapshots / settings…）
            // 即离开该段，不能继续到后面的根级结构里碰巧匹配到同名依赖。
            if (indent == 0) break;

            // pnpm 的根包固定是 importer "."。其它 workspace importer 即使声明了同名包，
            // 也不能拿来证明当前 profile 的版本已经提交。
            if (indent == 2 && t.EndsWith(":", StringComparison.Ordinal))
            {
                inDependencyBlock = false;
                inRootImporter = TryParseYamlMappingKey(line).Equals(".", StringComparison.Ordinal);
                continue;
            }
            if (!inRootImporter) continue;

            if (inDependencyBlock && indent <= dependencyIndent)
                inDependencyBlock = false;

            if (indent > 2 && t.EndsWith(":", StringComparison.Ordinal))
            {
                string block = TryParseYamlMappingKey(line);
                if (block.Equals("dependencies", StringComparison.Ordinal)
                    || block.Equals("devDependencies", StringComparison.Ordinal)
                    || block.Equals("optionalDependencies", StringComparison.Ordinal))
                {
                    inDependencyBlock = true;
                    dependencyIndent = indent;
                    continue;
                }
            }
            if (!inDependencyBlock || indent <= dependencyIndent) continue;

            string key = TryParseYamlMappingKey(line);
            if (!key.Equals(wanted, StringComparison.OrdinalIgnoreCase)) continue;

            int entryIndent = indent;
            int colon = line.IndexOf(':');
            if (colon >= 0)
            {
                string inline = ExtractLockImporterValue(line[(colon + 1)..], field);
                if (inline.Length > 0) return inline;
            }

            for (int j = i + 1; j < lines.Length; j++)
            {
                string child = lines[j];
                string ct = child.Trim();
                if (ct.Length == 0 || ct.StartsWith("#", StringComparison.Ordinal)) continue;
                int childIndent = child.Length - child.TrimStart().Length;
                if (childIndent <= entryIndent) break;
                if (!ct.StartsWith(field + ":", StringComparison.Ordinal)) continue;
                return ExtractLockImporterValue(ct[(field.Length + 1)..], field);
            }
            return "";
        }
        return "";
    }

    private static string ExtractLockImporterValue(string? raw, string fieldName)
    {
        if (fieldName.Equals("version", StringComparison.Ordinal))
            return ExtractResolvedLockVersion(raw);

        string s = (raw ?? "").Trim();
        if (s.Length == 0) return "";
        if (s.Length >= 2 && s[0] == '\'' && s[^1] == '\'')
            return s[1..^1].Replace("''", "'", StringComparison.Ordinal);
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"')
            return s[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal);
        return s;
    }
    private static string ExtractResolvedLockVersion(string? raw)
    {
        string s = (raw ?? "").Trim().Trim('\'', '"');
        var m = Regex.Match(s, @"\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?", RegexOptions.CultureInvariant);
        return m.Success && VersionInfo.IsComparableVersion(m.Value) ? m.Value : "";
    }


    // ══════════════ 更新成败以「磁盘上的事实」为准（纯函数，便于自检） ══════════════
    //
    // 【现场 bug】用户对 dsh-mnemon 执行更新 -> 弹出「更新失败」，但卡片上的版本已是新版本。
    // 日志原文（异常-20260916-111220.log）：
    //   [11:15:52.979] 已放开 pnpm 供应链策略（… plugin --profile web add dsh-mnemon@0.5.9 …）
    //   [11:17:04.442] 命令结束：… add dsh-mnemon@0.5.9 … 退出码=1
    //       stderr 尾部：… node_modules\cpu-features install: Failed
    //                     dsh: pnpm failed in profile directory …\profiles\web
    // 包装上了、版本号确实变了，pnpm 却因为某个依赖的构建脚本失败返回非零 ->
    // 只看 `p.ExitCode == 0` 就报"失败"，与用户在卡片上看到的事实相反。
    //
    // 现在的判据：读取 node_modules\<包名>\package.json 的 version，与目标版本比较。
    // 注意"无法读取版本"≠"未安装"（部分插件存在目录存在、version 字段缺失的情况，
    // 见 ReadInstalledVersion 的注释）——因此本层仅在成功读取版本时才作出结论。

    /// <summary>更新/安装的版本比对结论。</summary>
    public enum VersionCheck
    {
        /// <summary>读到版本了，且它就是目标版本（或落在目标范围内）-> 成功。</summary>
        Satisfied,
        /// <summary>已读取版本，但它不是目标版本 -> 目标版本确实未安装，判定为失败。</summary>
        NotSatisfied,
        /// <summary>无法读取版本，或目标不是"可比较高低"的版本写法（git 源等）-> 交由命令退出码判定。</summary>
        Unknown
    }

    /// <summary>把「磁盘上的版本」与「这次要装的目标版本」比出结论 + 一句人话（UI/日志/自检共用）。</summary>
    public readonly struct VersionVerdict
    {
        public VersionCheck Check { get; }
        /// <summary>磁盘上读取到的版本（无法读取时为空串）。</summary>
        public string Installed { get; }
        /// <summary>本次命令要装的目标版本说明符（git 源可能是仓库地址）。</summary>
        public string Target { get; }
        /// <summary>一句话说明为什么这么判（直接可进弹窗/日志）。</summary>
        public string Note { get; }

        public VersionVerdict(VersionCheck check, string installed, string target, string note)
        {
            Check = check; Installed = installed ?? ""; Target = target ?? ""; Note = note ?? "";
        }

        /// <summary>只有这一种情况能算"版本确实到位了"。</summary>
        public bool Satisfied => Check == VersionCheck.Satisfied;
        /// <summary>仅此一种情况可判定为"版本确实未安装"（Unknown 不算，不得将无法读取版本报告为失败）。</summary>
        public bool NotSatisfied => Check == VersionCheck.NotSatisfied;
    }

    /// <summary>
    /// 一条「版本比对」语义样例：输入 + 期望结论 + 一句话说明。
    /// <see cref="Why"/> 是给人看的判据依据，同时也是自检断言失败时的报错文案 ——
    /// 所以它和 <see cref="Expected"/> 来自同一条记录，不可能"表里看着对、实际判错"。
    /// </summary>
    public sealed record UpdateVerdictCase(string Target, string? Installed, VersionCheck Expected, string Why);

    /// <summary>
    /// 版本比对的语义契约（唯一真源）：自检直接遍历这张表断言，界面/日志也用它解释判据。
    ///
    /// 注意：这张表存在的理由是一次真实返工：上一版自检把"说明文案"和"实际断言"写成了两套，
    /// 结果 `2.0.0` vs `^1.2.3` 被写进说明里当"达成"（npm 语义是 `>=1.2.3 &lt;2.0.0`，
    /// 2.0.0 恰好落在开区间外 -> 不达成），自检在真机上 FAIL 而文案看着全对。
    /// 现在脚本与文案同源：改表就是改判据，两边不可能再分叉。
    ///
    /// 全部按 npm 语义：
    ///   `^1.2.3` -> [1.2.3, 2.0.0)；`^0.2.3` -> [0.2.3, 0.3.0)（0.x 特例）；`~1.2.3` -> [1.2.3, 1.3.0)；
    ///   `&gt;=`/`&lt;=`/`||`/`1.x` 按常规；git 源与无法读取版本一律"不可判"（交由命令退出码）。
    /// </summary>
    public static readonly IReadOnlyList<UpdateVerdictCase> UpdateVerdictContracts = new[]
    {
        // ── ① 确切版本：相等才算达成 ──
        new UpdateVerdictCase("0.5.9",  "0.5.9",  VersionCheck.Satisfied,    "确切版本相等 ⇒ 目标达成（现场 dsh-mnemon 0.5.8→0.5.9 就是这条）"),
        new UpdateVerdictCase("0.5.8",  "0.5.8",  VersionCheck.Satisfied,    "确切版本相等 ⇒ 目标达成"),
        new UpdateVerdictCase("0.5.9",  "0.5.8",  VersionCheck.NotSatisfied, "磁盘上还是旧版本 ⇒ 未安装"),
        new UpdateVerdictCase("0.5.9",  "0.5.10", VersionCheck.NotSatisfied, "确切版本下比自己新也不算达成（要么相等、要么未安装）"),
        // ── ② `^` 范围：>=want 且 < 上限（主版本非 0 -> 下一主版本；0.x -> 下一次版本）──
        new UpdateVerdictCase("^1.2.3", "1.2.3",  VersionCheck.Satisfied,    "^1.2.3 = [1.2.3, 2.0.0)：下界本身达成"),
        new UpdateVerdictCase("^1.2.3", "1.5.0",  VersionCheck.Satisfied,    "^1.2.3 = [1.2.3, 2.0.0)：1.5.0 在范围内"),
        new UpdateVerdictCase("^1.2.3", "2.0.0",  VersionCheck.NotSatisfied, "^1.2.3 = [1.2.3, 2.0.0)：2.0.0 恰在**上界之外** ⇒ 不达成（上一版自检正是在这里写错了）"),
        new UpdateVerdictCase("^1.2.3", "1.2.2",  VersionCheck.NotSatisfied, "^1.2.3 = [1.2.3, 2.0.0)：1.2.2 低于下界"),
        new UpdateVerdictCase("^0.5.8", "0.5.10", VersionCheck.Satisfied,    "^0.5.8 = [0.5.8, 0.6.0)：0.5.10 在范围内（同一次更新的连字符版本不能算未安装）"),
        new UpdateVerdictCase("^0.5.8", "0.6.0",  VersionCheck.NotSatisfied, "^0.5.8 = [0.5.8, 0.6.0)：0.6.0 在上界之外"),
        new UpdateVerdictCase("^0.2.3", "0.2.9",  VersionCheck.Satisfied,    "^0.2.3 = [0.2.3, 0.3.0)：0.x 特例，下一次版本是上限"),
        new UpdateVerdictCase("^0.2.3", "0.3.0",  VersionCheck.NotSatisfied, "^0.2.3 = [0.2.3, 0.3.0)：0.3.0 在上界之外（0.x 特例）"),
        // ── ③ `~` 范围：>=want 且 < 下一主/次版本（want 的 major.minor 固定）──
        new UpdateVerdictCase("~1.2.3", "1.2.3",  VersionCheck.Satisfied,    "~1.2.3 = [1.2.3, 1.3.0)：下界本身达成"),
        new UpdateVerdictCase("~1.2.3", "1.2.9",  VersionCheck.Satisfied,    "~1.2.3 = [1.2.3, 1.3.0)：1.2.9 在范围内"),
        new UpdateVerdictCase("~1.2.3", "1.3.0",  VersionCheck.NotSatisfied, "~1.2.3 = [1.2.3, 1.3.0)：1.3.0 在上界之外"),
        new UpdateVerdictCase("~1.2.3", "1.5.0",  VersionCheck.NotSatisfied, "~1.2.3 = [1.2.3, 1.3.0)：1.5.0 在上界之外"),
        new UpdateVerdictCase("~0.5.8", "0.5.10", VersionCheck.Satisfied,    "~0.5.8 = [0.5.8, 0.6.0)：0.5.10 在范围内"),
        new UpdateVerdictCase("~0.5.8", "0.6.0",  VersionCheck.NotSatisfied, "~0.5.8 = [0.5.8, 0.6.0)：0.6.0 在上界之外"),
        new UpdateVerdictCase("~0.2.14","0.2.20", VersionCheck.Satisfied,    "~0.2.14 = [0.2.14, 0.3.0)：0.2.20 在范围内"),
        new UpdateVerdictCase("~0.2.14","0.3.0",  VersionCheck.NotSatisfied, "~0.2.14 = [0.2.14, 0.3.0)：0.3.0 在上界之外"),
        // ── ④ 预发布后缀（本程序引擎/插件大量使用 -rc.N）──
        // 期望值全部以本机 npm semver 7.8.5 实测为准（探针脚本 `semver.satisfies(...)`）：
        //   0.1.0-rc.6 ∈ ^0.1.0-rc.6 -> true ；0.1.9 ∈ -> true ；0.2.0 ∈ -> false ；
        //   0.1.5-rc.1 ∈ -> false（换核心号）；0.2.0-rc.1 ∈ -> false（上界是 <0.2.0-0）。
        // 后两条正是本轮真跑契约表抓出来的第二个 bug：曾把 0.2.0-rc.1 误判成落在范围内。
        new UpdateVerdictCase("0.1.5-rc.1",       "0.1.5-rc.1", VersionCheck.Satisfied,    "带 -rc.N 的确切版本相等 ⇒ 达成"),
        new UpdateVerdictCase("^0.1.0-rc.6",      "0.1.0-rc.6", VersionCheck.Satisfied,    "^0.1.0-rc.6：等于下界本身（npm 实测 true）"),
        new UpdateVerdictCase("^0.1.0-rc.6",      "0.1.5-rc.1", VersionCheck.NotSatisfied, "^0.1.0-rc.6：0.1.5-rc.1 换了核心号 ⇒ npm 实测 false"),
        new UpdateVerdictCase("^0.1.0-rc.6",      "0.2.0-rc.1", VersionCheck.NotSatisfied, "^0.1.0-rc.6：上界是 <0.2.0-0，0.2.0-rc.1 在其上 ⇒ npm 实测 false（曾误判达成）"),
        new UpdateVerdictCase("^0.1.0-rc.6",      "0.1.9",      VersionCheck.Satisfied,    "^0.1.0-rc.6：正式版 0.1.9 在范围内（npm 实测 true）"),
        new UpdateVerdictCase("^0.1.0-rc.6",      "0.2.0",      VersionCheck.NotSatisfied, "^0.1.0-rc.6：正式版 0.2.0 到上界（开区间）⇒ npm 实测 false"),
        new UpdateVerdictCase("~0.2.14",          "0.2.14",     VersionCheck.Satisfied,    "~0.2.14：恰好等于下界 ⇒ 达成（npm 实测 true）"),
        new UpdateVerdictCase("~0.2.14",          "0.2.0-rc.1", VersionCheck.NotSatisfied, "~0.2.14：0.2.0-rc.1 核心号低于下界 ⇒ npm 实测 false"),
        new UpdateVerdictCase(">=0.1.5-rc.1",     "0.1.5-rc.1", VersionCheck.Satisfied,    ">=0.1.5-rc.1：恰好等于下界 ⇒ npm 实测 true"),
        new UpdateVerdictCase(">=0.1.5-rc.1",     "0.1.4",      VersionCheck.NotSatisfied, ">=0.1.5-rc.1：低于下界 ⇒ npm 实测 false"),
        // ── ⑤ `||` 多段：取第一段（更新目标一律是单一版本，多段是历史遗留写法）──
        new UpdateVerdictCase("^1.2.3 || ^2.0.0", "1.2.3", VersionCheck.Satisfied,    "多段 `||` 的第一段命中 ⇒ 1.2.3 达成"),
        new UpdateVerdictCase("^1.2.3 || ^2.0.0", "2.5.0", VersionCheck.Satisfied,    "多段 `||` 的第二段命中 ⇒ 2.5.0 达成"),
        new UpdateVerdictCase("^1.2.3 || ^2.0.0", "3.0.0", VersionCheck.NotSatisfied, "两段范围都不含 3.0.0 ⇒ 不达成"),
        new UpdateVerdictCase("^1.2.0 || invalid", "1.5.0", VersionCheck.Unknown,      "任一段语法非法时整条范围不可静态判定，不得因前一段命中而提前放行"),
        new UpdateVerdictCase(">=2.0.0 <3.0.0", "1.2.3", VersionCheck.NotSatisfied, "比较器组明确越界 ⇒ 不得再以 Unknown rescue"),
        new UpdateVerdictCase(">=2.0.0 <3.0.0", "2.5.0", VersionCheck.Satisfied,    "比较器组内版本 ⇒ 达成"),
        new UpdateVerdictCase("1.2.3 - 2.3.4", "2.3.4", VersionCheck.Satisfied,     "hyphen range 的上界为闭区间 ⇒ 2.3.4 达成"),
        new UpdateVerdictCase("1.2.3 - 2.3.4", "2.3.5", VersionCheck.NotSatisfied,  "hyphen range 上界之外 ⇒ 不达成"),
        // ── ⑥ git 源：没有版本号可比 -> 一律不可判（交给命令退出码）──
        new UpdateVerdictCase("git+https://github.com/xiaosurongjia/dsh-improved-inline-edit.git",
                              "0.1.0", VersionCheck.Unknown, "git 源 targets 没有版本号可比 ⇒ 不可判"),
        new UpdateVerdictCase("github:aa2246740/dsh-watcher#2d19cb5a318912b87eb80603318554adeecfade2",
                              "0.4.0-insights.1", VersionCheck.Unknown, "github:o/r#sha ⇒ 不可判"),
        new UpdateVerdictCase("git://example.com/x.git", "1.0.0", VersionCheck.Unknown, "git:// ⇒ 不可判"),
        new UpdateVerdictCase("https://example.com/x.tgz", "1.0.0", VersionCheck.Unknown, "http(s) 归档直链 ⇒ 不可判"),
        new UpdateVerdictCase("file:../local-pkg", "1.0.0", VersionCheck.Unknown, "本地路径源 ⇒ 不可判"),
        // ── ⑦ 非具体版本的目标写法 -> 不可判（不属于"未安装"）──
        new UpdateVerdictCase("latest", "1.0.0", VersionCheck.Unknown, "latest 不是具体版本 ⇒ 不可判"),
        new UpdateVerdictCase("*",      "1.0.0", VersionCheck.Satisfied, "* 接受任意正式版 ⇒ 达成"),
        new UpdateVerdictCase("1.x",    "1.0.0", VersionCheck.Satisfied, "1.x 接受 [1.0.0, 2.0.0) ⇒ 达成"),
        new UpdateVerdictCase("1.x",    "0.9.9", VersionCheck.NotSatisfied, "1.x 有下界 1.0.0；0.9.9 低于下界 ⇒ 不达成"),
        new UpdateVerdictCase("1.x",    "2.0.0", VersionCheck.NotSatisfied, "2.0.0 不在 1.x 内 ⇒ 不达成"),
        new UpdateVerdictCase("1.2.3 ||", "1.2.3-beta", VersionCheck.NotSatisfied, "空 || 分支等价 *，但 npm 的 * 不接纳预发布 ⇒ 不达成"),
        new UpdateVerdictCase("1.2.x",  "1.2.0", VersionCheck.Satisfied, "1.2.x 接受 [1.2.0, 1.3.0) ⇒ 下界达成"),
        new UpdateVerdictCase("1.2.x",  "1.1.9", VersionCheck.NotSatisfied, "1.2.x 有下界 1.2.0；1.1.9 低于下界 ⇒ 不达成"),
        new UpdateVerdictCase("1.2",    "1.1.9", VersionCheck.NotSatisfied, "缺省 patch 的 1.2 等价 1.2.x，必须有下界 ⇒ 1.1.9 不达成"),
        new UpdateVerdictCase("~>1.2.3", "1.2.9", VersionCheck.Satisfied, "npm 接受 ~> 作为 ~ 的兼容写法 ⇒ 1.2.9 在 [1.2.3, 1.3.0) 内"),
        new UpdateVerdictCase("~>1.2.3", "1.3.0", VersionCheck.NotSatisfied, "~>1.2.3 的上界仍是 1.3.0（开区间）"),
        new UpdateVerdictCase("01.2.3", "1.2.3", VersionCheck.Unknown, "npm semver 拒绝前导零；不能把非法目标猜成 1.2.3"),
        new UpdateVerdictCase("next",   "1.0.0", VersionCheck.Unknown, "dist-tag 不是版本号 ⇒ 不可判"),
        new UpdateVerdictCase("",       "1.0.0", VersionCheck.Unknown, "空目标 ⇒ 不可判"),
        // ── ⑧ 无法读取版本 ≠ 未安装（部分插件存在目录存在、version 字段缺失的情况）──
        new UpdateVerdictCase("0.5.9", "",   VersionCheck.Unknown, "无法读取磁盘版本 ⇒ 不可判（绝不当成未安装）"),
        new UpdateVerdictCase("0.5.9", null, VersionCheck.Unknown, "磁盘版本为 null ⇒ 不可判"),
    };

    /// <summary>
    /// 跑一遍语义契约表，返回人类可读的实际输出（自检的 detail 文案直接用它）。
    ///
    /// 关键（上一版返工的教训）：文案里的每个结论都是真调用一次
    /// <see cref="CompareInstalledToTarget"/> 拿到的实际返回值，不是另写一份期望值 ——
    /// 所以不可能再出现"detail 看着全对、断言却判 FAIL"。
    /// <paramref name="failed"/> 只统计"实际值 ≠ 表里期望值"的条数，不含任何靠文案字面猜的规则。
    /// </summary>
    public static string DescribeVerdictContracts(out int failed)
    {
        failed = 0;
        var parts = new List<string>();
        foreach (var c in UpdateVerdictContracts)
        {
            var actual = CompareInstalledToTarget(c.Installed, c.Target).Check;
            if (actual != c.Expected) failed++;
            string inst = c.Installed == null ? "null" : (c.Installed.Length == 0 ? "(读不到)" : c.Installed);
            string tgt = c.Target.Length == 0 ? "(空)" : c.Target;
            parts.Add($"{inst} vs {tgt} → {actual}（期望 {c.Expected}）");
        }
        return string.Join(" · ", parts);
    }

    /// <summary>目标说明符是不是 git 源（没有可比的版本号，只能看命令退出码）。</summary>
    public static bool LooksLikeGitTarget(string? targetSpec)
    {
        string t = (targetSpec ?? "").Trim().Trim('"', '\'');
        return t.StartsWith("git+", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("git://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("github:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("gitlab:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("bitbucket:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || t.Contains(".git#", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 目标说明符里那个"要装成的版本号"：
    ///   `0.5.9` / `^0.5.9` / `~0.5.9` / `>=0.5.9` -> `0.5.9`；`^1.2.3 || ^2.0.0` -> `1.2.3`（第一段）；
    ///   `latest` / `*` / 空 / git 源（`git+https://…`、`github:o/r#sha`）-> 空串（无从比高低）。
    /// 纯函数，便于自检（git 源不可比这一条就是靠它落地）。
    /// </summary>
    public static string ConcreteVersionOf(string? targetSpec)
    {
        try
        {
            string t = (targetSpec ?? "").Trim().Trim('"', '\'');
            if (t.Length == 0) return "";
            if (LooksLikeGitTarget(t)) return "";
            if (t.Equals("latest", StringComparison.OrdinalIgnoreCase)) return "";
            if (t == "*" || t == "x" || t == "X") return "";

            // `a || b` 只取第一段：更新时目标一律是单一版本，多段是历史遗留写法
            int or = t.IndexOf("||", StringComparison.Ordinal);
            if (or >= 0) t = t.Substring(0, or).Trim();
            t = t.Split(' ')[0].Trim();                       // 去掉 `>=1.2.3 <2.0.0` 的第二段
            if (t.Length == 0) return "";
            if (t.Contains('*') || t.Contains('x') || t.Contains('X')) return "";   // `1.x` 这类范围式写法
            t = t.TrimStart('^', '~', '>', '<', '=', 'v', ' ');
            // 信任边界：必须整体是版本号（^ 锚定）。旧写法用未锚定的 Regex.Match，
            //   会把 `99.0.0&calc` 静默截成 `99.0.0` 参与后续拼接/比较（尾部垃圾丢失）。
            return Regex.IsMatch(t, @"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.\-]+)?$") ? t : "";
        }
        catch { return ""; }
    }

    /// <summary>
    /// 判断一个目标是否已经是可精确比较的具体版本，而不是范围或 dist-tag。
    /// 只允许可选的 v 前缀与 build metadata；^ / ~ / 比较器 / x-range / || 一律拒绝。
    /// </summary>
    internal static bool IsConcreteVersionSpec(string? targetSpec)
    {
        string t = (targetSpec ?? "").Trim().Trim('"', '\'');
        if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = t[1..];
        int plus = t.IndexOf('+');
        string core = plus >= 0 ? t[..plus] : t;
        return TryParseNpmRangeVersion(core, out var parsed)
               && parsed.Precision == 3
               && !parsed.Wildcard
               && string.Equals(parsed.Full, core, StringComparison.Ordinal);
    }

    /// <summary>
    /// 哪些 registry 声明无法只靠安装目录的版本号判真假，必须借由锁文件解析结果交叉证明。
    /// 目前只有 npm dist-tag（如 <c>latest</c> / <c>next</c>）属于这一类：标签本身不是版本范围，
    /// 真正的版本只能从这次安装写出的锁文件与目标版本取得。普通版本、通配、^ / ~、比较器组与
    /// <c>||</c> 已由 <see cref="CompareInstalledToTarget"/> 按 npm 语义算出明确 True/False，
    /// 不得再从这里以 Unknown 的名义绕过。
    /// </summary>
    internal static bool DependencySpecNeedsLockResolutionProof(string? declared)
        => IsNpmDistTagSpec(declared);

    /// <summary>
    /// 锁文件根 importer 的 specifier 是否与清单声明逐字一致。读不到（空）视为不一致：
    /// 锁文件里没有这条声明本身就是半提交，失败关闭。
    /// </summary>
    internal static bool LockSpecifierMatches(string? lockedSpecifier, string? declared)
    {
        string a = (lockedSpecifier ?? "").Trim();
        return a.Length > 0 && string.Equals(a, (declared ?? "").Trim(), StringComparison.Ordinal);
    }

    /// <summary>
    /// registry 声明是否已完整提交到清单 —— 更新与安装/重装两条判定共用的唯一谓词（判据只留一份）：
    /// 锁文件 specifier 与清单声明逐字一致，且安装目录实际版本满足清单声明。
    /// 只有 dist-tag 这种无法由版本范围直接判定的值，才允许在调用方已经用锁文件与目标版本
    /// 交叉证明后按 Unknown 放行；明确 NotSatisfied 永远不得被 rescue（P2 回归）。
    /// specifier 一致性对精确版本、^ / ~、通配与比较器范围一律生效：pnpm 每次提交都会同步写
    /// 这两处，不一致即半提交——版本号碰巧相同也失败关闭，否则下一次 install 会被旧锁拉回。
    /// </summary>
    internal static bool RegistryManifestCommitted(string? declared, string? lockedSpecifier,
        VersionCheck manifestCheck, bool rangeFactsSatisfied)
        => LockSpecifierMatches(lockedSpecifier, declared)
           && (manifestCheck == VersionCheck.Satisfied
               || (manifestCheck == VersionCheck.Unknown
                   && DependencySpecNeedsLockResolutionProof(declared)
                   && rangeFactsSatisfied));

    /// <summary>
    /// 更新/安装的真正判据：把磁盘上实际装着的版本与目标说明符比一比（纯函数，便于自检）。
    ///
    ///   · 目标可解析成具体版本 + 磁盘版本读到了：
    ///       相等 -> <see cref="VersionCheck.Satisfied"/>；
    ///       `^`/`~` 写法 -> 落在 npm 的兼容范围内也算满足（范围比较本就是"目标达成"的字面含义）；
    ///       否则 -> <see cref="VersionCheck.NotSatisfied"/>。
    ///   · 目标不可比（git 源 / latest / 空）但磁盘上存在任何可读版本 -> Unknown（交由命令退出码），
    ///     绝不因"无法比较高低"而误报失败或成功。
    ///   · 无法读取版本 -> 一律 Unknown（无法读取 ≠ 未安装，见 <see cref="ReadInstalledVersion"/> 的现场记录）。
    ///
    /// 预发布（`-rc.1` 这类）按 npm 规则把关：候选预发布只有在其 core 与同一子句中的
    /// 预发布比较器一致时才允许参与匹配。契约表已钉住 `0.2.0-rc.1` 不满足 `^0.1.0-rc.6`
    /// 这类边界；误判方向始终偏保守，只在“相等 / 确实落在范围内”时才判达成，比不出来就交回退出码。
    /// </summary>
    public static VersionVerdict CompareInstalledToTarget(string? installedVersion, string? targetSpec)
    {
        string inst = (installedVersion ?? "").Trim().Trim('"', '\'');
        string target = (targetSpec ?? "").Trim();

        if (inst.Length == 0)
            return new VersionVerdict(VersionCheck.Unknown, "", target,
                "无法读取磁盘上已安装的版本（不等于未安装）⇒ 只能按命令退出码判定");
        if (target.Length == 0)
            return new VersionVerdict(VersionCheck.Unknown, inst, target,
                "目标说明为空 ⇒ 只能按命令退出码判定");
        if (LooksLikeGitTarget(target))
            return new VersionVerdict(VersionCheck.Unknown, inst, target,
                $"git 源没有版本号可比（磁盘上是 {inst}）⇒ 只能按命令退出码判定");

        bool? satisfied = TrySatisfiesRegistryRange(inst, target);
        if (satisfied.HasValue)
        {
            return satisfied.Value
                ? new VersionVerdict(VersionCheck.Satisfied, inst, target,
                    $"磁盘版本 {inst} 落在目标范围 {target} 内")
                : new VersionVerdict(VersionCheck.NotSatisfied, inst, target,
                    $"磁盘版本 {inst} 不满足目标 {target}");
        }

        return new VersionVerdict(VersionCheck.Unknown, inst, target,
            $"目标「{target}」是 npm 标签或不是可静态判定的版本范围（磁盘上是 {inst}）⇒ 只能按命令退出码或锁文件事实判定");
    }

    /// <summary>
    /// 严格按 npm 语义判断 registry 声明是否被安装目录版本满足。
    /// 返回 <c>null</c> 只表示“声明本身不是可静态判断的版本范围”（dist-tag、垃圾值等），
    /// 合法范围的越界必须是 <c>false</c>，绝不能再以 Unknown 交给锁文件 rescue（P2）。
    ///
    /// 支持：精确版本、v/= 前缀、^、~、比较器组（空格表达 AND）、<c>||</c>、
    /// <c>*</c> / x-range、部分版本与 hyphen range。预发布沿用 npm 规则：
    /// 只有同一段范围里出现同 core 的预发布比较器时，预发布候选才允许命中。
    /// </summary>
    private static bool? TrySatisfiesRegistryRange(string installedVersion, string targetSpec)
    {
        string target = (targetSpec ?? "").Trim();
        if (target.Length == 0 || IsNpmDistTagSpec(target)) return null;
        if (!TryParseNpmRangeVersion(installedVersion, out var installed)
            || installed.Precision != 3)
            return null;

        bool anyMatched = false;
        bool anyValidClause = false;
        bool sawInvalidClause = false;
        foreach (string rawClause in target.Split("||", StringSplitOptions.None))
        {
            string clause = rawClause.Trim();
            // npm 把 `1.2.3 ||` 的空分支视作通配；空分支本身合法且命中，但不能据此跳过其它分支的语法检查。
            if (clause.Length == 0)
            {
                // npm 把空分支当 "*"：正式版都命中，但预发布仍须经过 prerelease gate，不能无条件放行。
                anyValidClause = true;
                if (!installed.HasPrerelease) anyMatched = true;
                continue;
            }

            bool? result = TrySatisfiesNpmClause(installed, clause);
            if (!result.HasValue)
            {
                sawInvalidClause = true;
                continue;
            }

            anyValidClause = true;
            if (result.Value) anyMatched = true;
        }

        // 先完整验证所有 `||` 分支：前一段命中不能掩盖后一段的非法语法，否则会把未知范围误报成达成。
        if (sawInvalidClause || !anyValidClause) return null;
        return anyMatched;
    }

    /// <summary>
    /// npm dist-tag 形态：普通标识符、非版本号。像 <c>latest</c> / <c>next</c> 这样的值
    /// 无法离线还原成版本范围，只能由本次锁文件与目标版本交叉证明。
    /// </summary>
    private static bool IsNpmDistTagSpec(string? spec)
    {
        string t = (spec ?? "").Trim().Trim('"', '\'');
        if (t.Length == 0 || t is "*" or "x" or "X") return false;
        if (VersionInfo.IsComparableVersion(t)) return false;
        return Regex.IsMatch(t, @"^[A-Za-z][0-9A-Za-z._-]*$");
    }

    /// <summary>
    /// 一个 npm 范围子句（AND 组）。true/false 是合法子句的明确结论；
    /// <c>null</c> 表示子句语法无法静态解释，调用方必须保持 Unknown 而不是猜成越界。
    /// </summary>
    private static bool? TrySatisfiesNpmClause(NpmRangeVersion installed, string clause)
    {
        var hyphen = Regex.Match(clause, @"^(?<lo>\S+)\s+-\s+(?<hi>\S+)$");
        if (hyphen.Success)
        {
            if (!TryParseNpmRangeVersion(hyphen.Groups["lo"].Value, out var lo)
                || !TryParseNpmRangeVersion(hyphen.Groups["hi"].Value, out var hi))
                return null;
            bool loOk = SatisfiesNpmComparator(installed, ">=", lo);
            bool hiOk = hi.Precision == 3
                ? SatisfiesNpmComparator(installed, "<=", hi)
                : VersionInfo.Compare(installed.Full, hi.NextPrecisionUpper) < 0;
            if (!loOk || !hiOk) return false;
            return !installed.HasPrerelease
                || HasPrereleaseCore(installed, lo)
                || HasPrereleaseCore(installed, hi);
        }

        string normalized = Regex.Replace(clause, @"(>=|<=|>|<|=|\^|~)\s+", "$1");
        string[] tokens = normalized.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return false;

        bool matchedPrereleaseCore = false;
        foreach (string token in tokens)
        {
            if (token is "*" or "x" or "X") continue;

            string op = "";
            string ver = token;
            foreach (string candidateOp in new[] { ">=", "<=", ">", "<", "=", "^", "~>", "~" })
            {
                if (!token.StartsWith(candidateOp, StringComparison.Ordinal)) continue;
                op = candidateOp;
                ver = token[candidateOp.Length..];
                break;
            }

            if (!TryParseNpmRangeVersion(ver, out var want)) return null;
            if (!SatisfiesNpmComparator(installed, op, want)) return false;
            if (HasPrereleaseCore(installed, want)) matchedPrereleaseCore = true;
        }

        return !installed.HasPrerelease || matchedPrereleaseCore;
    }

    private static bool SatisfiesNpmComparator(NpmRangeVersion installed, string op, NpmRangeVersion want)
    {
        int floor = VersionInfo.Compare(installed.Full, want.Full);
        return op switch
        {
            ">=" => floor >= 0,
            ">" => want.Precision == 3 ? floor > 0 : VersionInfo.Compare(installed.Full, want.NextPrecisionUpper) >= 0,
            "<" => floor < 0,
            "<=" => want.Precision == 3 ? floor <= 0 : VersionInfo.Compare(installed.Full, want.NextPrecisionUpper) < 0,
            "^" => floor >= 0 && VersionInfo.Compare(installed.Full, want.CaretUpper) < 0,
            "~" or "~>" => floor >= 0 && VersionInfo.Compare(installed.Full, want.TildeUpper) < 0,
            "" => want.Precision == 3 ? floor == 0 : floor >= 0 && VersionInfo.Compare(installed.Full, want.NextPrecisionUpper) < 0,
            "=" => want.Precision == 3 ? floor == 0 : floor >= 0 && VersionInfo.Compare(installed.Full, want.NextPrecisionUpper) < 0,
            _ => false
        };
    }

    private static bool HasPrereleaseCore(NpmRangeVersion installed, NpmRangeVersion want)
        => want.Pre != null
           && want.Major == installed.Major
           && want.Minor == installed.Minor
           && want.Patch == installed.Patch;

    /// <summary>
    /// 解析 npm 范围里的一枚版本操作数。缺失段按 0 补全；x / * 只允许作为尾部通配。
    /// build metadata 不参与比较，预发布后缀保留给 npm 的 prerelease gate。
    /// </summary>
    private static bool TryParseNpmRangeVersion(string? raw, out NpmRangeVersion version)
    {
        version = default;
        string s = (raw ?? "").Trim().Trim('"', '\'');
        if (s.StartsWith("=", StringComparison.Ordinal)) s = s[1..].TrimStart();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        if (s.Length == 0) return false;

        string? pre = null;
        int dash = s.IndexOf('-');
        if (dash >= 0)
        {
            pre = s[(dash + 1)..];
            s = s[..dash];
            if (pre.Length == 0 || !Regex.IsMatch(pre, "^[0-9A-Za-z.\\-]+$")) return false;
            // semver 的预发布标识不能为空；纯数字标识不得有前导零（01 非法，0 与 01a 合法）。
            if (pre.Split('.').Any(id => id.Length == 0
                || (id.Length > 1 && id[0] == '0' && id.All(char.IsAsciiDigit)))) return false;
        }

        string[] parts = s.Split('.');
        if (parts.Length is < 1 or > 3) return false;

        int major = 0, minor = 0, patch = 0, precision = 0;
        bool wildcard = false;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part is "*" or "x" or "X")
            {
                if (i == 0)
                {
                    precision = 1; // 单独的 * / x 已在子句层按 ANY 处理；这里容错成任意。
                    wildcard = true;
                    break;
                }
                if (parts.Skip(i).Any(p => p is not ("*" or "x" or "X"))) return false;
                precision = i;
                wildcard = true;
                break;
            }
            if (part.Length > 1 && part[0] == '0') return false; // npm semver 核心段不得有前导零
            if (!int.TryParse(part, out int n)) return false;
            if (i == 0) major = n;
            else if (i == 1) minor = n;
            else patch = n;
            precision = i + 1;
        }

        if (pre != null && precision != 3) return false;
        string full = $"{major}.{minor}.{patch}" + (pre != null ? "-" + pre : "");
        if (!VersionInfo.IsComparableVersion(full)) return false;
        version = new NpmRangeVersion(major, minor, patch, pre, precision, wildcard);
        return true;
    }

    private readonly record struct NpmRangeVersion(
        int Major, int Minor, int Patch, string? Pre, int Precision, bool Wildcard)
    {
        public string Full => $"{Major}.{Minor}.{Patch}" + (Pre != null ? "-" + Pre : "");
        public bool HasPrerelease => Pre != null;
        public string NextPrecisionUpper => Precision switch
        {
            1 => $"{(long)Major + 1}.0.0",
            2 => $"{Major}.{(long)Minor + 1}.0",
            _ => $"{Major}.{Minor}.{(long)Patch + 1}"
        };
        public string TildeUpper => Precision == 1
            ? $"{(long)Major + 1}.0.0"
            : $"{Major}.{(long)Minor + 1}.0";
        public string CaretUpper
        {
            get
            {
                if (Major > 0) return $"{(long)Major + 1}.0.0";
                if (Precision == 1) return "1.0.0";
                if (Minor > 0) return $"0.{(long)Minor + 1}.0";
                if (Precision == 2) return "0.1.0";
                return $"0.0.{(long)Patch + 1}";
            }
        }
    }

    // ══════════ git 源插件：「有没有新版」只认远端提交变没变 ══════════
    //
    // npm 源那套"比版本号大小"对 git 源没有意义：git 源的包在镜像源上根本不存在
    // （现场：check-plugin-updates.ps1 对它们必然报"镜像源里没有这个包"），
    // 而它们的真正版本凭据只有一个 —— pnpm-lock.yaml 里记着的那个 commit。
    // 所以这里把判据收敛成三个纯函数：远端提交、锁文件里的提交、以及这次到底查没查到
    // （<see cref="GitRemoteVerdict"/>）。少了第三项就会把"查不到"当成"有新版本"。

    /// <summary>
    /// 两端提交是不是同一个（纯函数）：只比前 7 位、忽略大小写，任一侧为空 -> <c>false</c>。
    ///
    /// 注意：这个 <c>false</c> 只表示"判不出相同"，不再等于"有新提交" —— 判有没有新版一律走
    /// <see cref="GitRemoteVerdict"/>（它会把"远端查不到"与"远端确实变了"分开）。
    /// 旧调用点直接拿这个 <c>false</c> 当"有更新"，正是现场"永远提示更新"的来源。
    ///
    /// 实现已下移到 <see cref="PluginSource.SameSha"/>（那里才是判据的唯一一份）；
    /// 本方法保留签名，老调用点与自检样本零改动。
    /// </summary>
    public static bool SameCommit(string? lockedCommit, string? remoteCommit)
        => PluginSource.SameSha(lockedCommit, remoteCommit);

    /// <summary>git 源插件「有没有新版」的三态（<see cref="GitUpdateVerdict"/> 的结果）。</summary>
    public enum GitUpdateVerdict
    {
        /// <summary>没查到远端提交 -> 未知，界面如实写"待确认"，绝不显示成"有新版"。</summary>
        Unknown,
        /// <summary>远端提交与锁文件里的同一个 -> 没有新版。</summary>
        UpToDate,
        /// <summary>远端提交与锁文件里的不一样 -> 确实有新提交。</summary>
        HasNewCommit,
        /// <summary>
        /// 确实有新提交，但该由用户决定（2026-09-18 用户要求）：
        /// 用户跟的是具名分支，或他钉的标签被移动了 —— 这两种情况都提示出来，
        /// 但不计入「一键更新 N 个」的计数（判据不在这里，见下方口径说明），
        /// 免得把用户有意钉住的 ref 一并升掉。默认分支不在此列（用户：「master 肯定要报」）。
        /// </summary>
        HasNewCommitAdvisory
    }

    // ── 本枚举上没有任何「硬更新 / 算不算硬更新」方法（2026-09-18 连删两个）──
    //
    // 这里曾有过两个同族判据，都已删除（2026-09-18），本注释刻意不写出那两个方法名，
    // 于是「该口径已不存在」是一条可以直接 grep 的硬断言：
    //   · 第一个（= HasNewCommit or HasNewCommitAdvisory，含「可选升级」）先删；
    //   · 第二个（= 只认 HasNewCommit）零调用点，却正是那个旧口径的隐患：留着，将来就有人
    //     拿它去判「有没有新版」，于是「可选升级」又被计入一键更新 —— 那正是用户明确不要的。
    //   删掉比标 [Obsolete] 干净（两处都没有调用点要迁移，可编译性不受影响）。
    //
    // 注意：口径就此固定成两处，不要再在这里加第三个判据：
    //   · 界面显示含"可选升级" —— MainWindow.Tools.cs 里内联判 decision is HardNewCommit or AdvisoryNewCommit；
    //   · 计数 / 一键更新 / 只看有新版 —— 一律 MainWindow.IsHardUpdatable（HasUpdate && !Advisory）。
    //     （插件页「更新」徽标计数、批量一键更新、自检断言都钉在它上面。）

    /// <summary>
    /// git 源插件「有没有新版」的唯一判据（纯函数）：必须要 <see cref="PluginSource.CommitConfidence"/>
    /// 一起判断，否则会把「查不到」说成「有新版」。
    ///
    /// 为什么要有它（现场：gitee 源插件永远提示更新）：
    ///   旧口径直接 <c>!SameCommit(commit, remote)</c>，而 <see cref="SameCommit"/> 对任一侧为空都返回
    ///   false -> 网络断了、站点不支持、仓库私有，全部落到"有新版"那一支 -> 用户点了更新也不会消失。
    ///   现在分两条：远端确实变了才报有更新；远端查不到只报"待确认"。
    ///
    /// 为什么 <c>Queried</c> 且拿到的是空串也归 Unknown：那种响应拿不出提交号，同样不能证明"有新版"；
    /// 反过来也不是"已是最新"（同样证明不了）。这正是原设计者用「失败关闭」想表达的意思 ——
    /// 只不过它把"说不清"错说成了"有更新"，这里改成如实说"待确认"。
    ///
    /// 注意：这个三参重载 = 2026-09-18 之前的旧口径，一字未改（默认分支语义）；
    ///   按 ref 类型分流要走下面那个五参版本（<see cref="PluginSource.RefKind"/> +
    ///   <see cref="PluginSource.RefMatchKind"/>）。保留它是因为老调用点与自检样本都钉在这儿。
    /// </summary>
    internal static GitUpdateVerdict GitRemoteVerdict(string? lockedCommit, string? remoteCommit,
                                                   PluginSource.CommitConfidence confidence)
        => GitRemoteVerdict(lockedCommit, remoteCommit, confidence,
                            PluginSource.RefKind.DefaultBranch, PluginSource.RefMatchKind.Unknown);

    /// <summary>
    /// git 源插件「有没有新版」的唯一判据（纯函数，按 ref 类型分流）。
    ///
    /// 为什么要有 ref 分流（用户两轮原话 2026-09-18）：
    ///   「master 肯定要报」「如果是分支版本的有另一种提示方法，可选升级」
    ///   「gitee 是个共同 contribute 的 git 平台，所以应该读的是参与者们的提交吧？」
    /// -> 本壳比的是仓库默认分支（或用户钉的那个 ref）的最新提交，与仓库的发行版/标签无关；
    ///   二者本来就会不一致（作者持续在 master 提交却不打新标签）—— 这不是 bug，但必须写明白。
    ///
    /// 分流表：
    ///   · <see cref="PluginSource.RefKind.DefaultBranch"/> -> 常态判"有新提交"（HARD，计入一键更新）；
    ///   · <see cref="PluginSource.RefKind.Commit"/>        -> 钉死在提交，提交不可变 -> 永不报；
    ///   · <see cref="PluginSource.RefKind.NamedRef"/> + Branch -> 可选升级（ADVISORY，不计入计数）；
    ///   · <see cref="PluginSource.RefKind.NamedRef"/> + Tag    -> 标签不可变 -> 默认不报；
    ///                                                            标签被移动（罕见）-> 可选升级；
    ///   · <see cref="PluginSource.RefKind.NamedRef"/> + Unknown/Missing -> 失败关闭：不报（说不清就不说）；
    ///   · <see cref="PluginSource.RefKind.Invalid"/>       -> ref 写法不合规范 -> 不判不报。
    ///
    /// 「失败关闭」在这里的含义是宁可不报，不可乱报：远端问不出来时，即使用户钉的分支真变了，
    /// 也只说"待确认"——因为此刻我们证明不了它变了，而报错的代价是诱导用户做一次不该做的升级。
    /// </summary>
    internal static GitUpdateVerdict GitRemoteVerdict(string? lockedCommit, string? remoteCommit,
                                                   PluginSource.CommitConfidence confidence,
                                                   PluginSource.RefKind refKind,
                                                   PluginSource.RefMatchKind match)
        => PluginSource.DecideUpdate(lockedCommit, remoteCommit, confidence, refKind, match) switch
        {
            PluginSource.UpdateDecision.HardNewCommit => GitUpdateVerdict.HasNewCommit,
            PluginSource.UpdateDecision.AdvisoryNewCommit => GitUpdateVerdict.HasNewCommitAdvisory,
            PluginSource.UpdateDecision.UpToDate => GitUpdateVerdict.UpToDate,
            // Unknown -> 未知。绝不落到"有新版"那一支（失败关闭）。
            _ => GitUpdateVerdict.Unknown
        };

    /// <summary>
    /// 「可选升级」那行的卡片文案（纯函数）：一律含「可选」二字（用户要求），并说清"跟的是谁"。
    /// 分支与"标签被移动"措辞不同 —— 前者是常态（分支本来就会往前走），后者是罕见异常，必须让用户看得出区别。
    ///
    /// 注意：可见性是 <c>internal</c>（不是 <c>public</c>）：参数是 <see cref="PluginSource"/> 的嵌套枚举，
    ///   而 <c>PluginSource</c> 是 <c>internal static class</c> -> 其成员有效可访问性是 internal。
    ///   public 方法不许接受更低的参数类型（CS0051），故与 <see cref="GitRemoteVerdict"/> /
    ///   <see cref="GitStatusUnknownText"/> 保持同一口径。实现见 <see cref="PluginSource.AdvisoryText"/>。
    /// </summary>
    internal static string GitAdvisoryText(PluginSource.RefMatchKind match, string? refName, string? shortSha)
        => PluginSource.AdvisoryText(match, refName, shortSha);

    /// <summary>
    /// 「远端已无这个分支或标签」/「无法确认是分支还是标签」这类说不清的情形，卡片上的中性文案
    /// （纯函数；能说清时返回空串 -> 老路径零改动）。与 <see cref="GitStatusUnknownText"/> 同一口径。
    /// 可见性同样是 <c>internal</c>（理由见 <see cref="GitAdvisoryText"/>）；实现见 <see cref="PluginSource.RefUnknownText"/>。
    /// </summary>
    internal static string GitRefUnknownText(PluginSource.RefKind refKind, PluginSource.RefMatchKind match)
        => PluginSource.RefUnknownText(refKind, match);

    /// <summary>
    /// 「远端查不到」时卡片状态行上的中性如实文案（纯函数；查到了返回空串 -> 老路径零改动）。
    /// 措辞只陈述"没取到"这个事实，既不说是新版、也不说是最新。
    /// </summary>
    internal static string GitStatusUnknownText(PluginSource.CommitConfidence confidence) =>
        confidence == PluginSource.CommitConfidence.Queried ? "" : "更新状态待确认（未取到仓库最新提交）";

    /// <summary>
    /// git 源插件的「界面上那个版本位」该写什么（纯函数）：已装版本号优先，
    /// 无法读取时才退回短提交号，两者均无则如实写"版本未知"。
    ///
    /// 为什么要有这一条：以前这个位置会被塞进「仓库最新」这种显示标签，
    /// 看着像版本号、又被当成版本号拼进命令（现场那条 <c>dsh-codearts-auth@仓库最新</c>）。
    /// 版本位只放真实的版本号或提交号，标签一律不进这一位。
    /// </summary>
    public static string GitVersionLabel(string? installedVersion, string? commit)
    {
        string v = (installedVersion ?? "").Trim();
        if (v.Length > 0 && !v.Equals("?", StringComparison.Ordinal) && !IsVersionPlaceholderText(v)) return v;
        string c = (commit ?? "").Trim();
        if (c.Length >= 7) return c.Substring(0, 7);
        return c.Length > 0 ? c : "版本未知";
    }

    /// <summary>版本位上的占位文本（数据层写进去的 <c>(未安装)</c>，全/半角括号都认）。</summary>
    private static bool IsVersionPlaceholderText(string v)
        => v.Replace('（', '(').Replace('）', ')').Equals("(未安装)", StringComparison.Ordinal);

    /// <summary>
    /// 「更新到 …」按钮上的目标文案（纯函数）：git 源不许出现版本号位置上的假标签，
    /// 一律写「更新到最新提交」；npm 源照旧写具体版本号。
    ///
    /// <paramref name="advisory"/> 为真（可选升级：具名分支 / 标签被移动）时写「更新到该 ref 最新提交」——
    /// 用户要求这种情况入口要在（点了能升），但文案要说清它跟的是哪个 ref、由用户自己决定。
    /// 该参数有默认值 -> 老调用点与自检样本零改动。
    /// </summary>
    public static string UpdateButtonText(string? spec, string? latestLabel, bool advisory = false)
    {
        var kind = PluginSource.Classify(spec);
        if (kind == PluginSource.Kind.Registry || kind == PluginSource.Kind.Unknown)
            return "更新到 " + (latestLabel ?? "").Trim();
        return advisory ? "更新到该分支/标签最新提交" : "更新到最新提交";
    }

    /// <summary>
    /// 版本位上的这个值能不能当"版本号"看（纯函数）：空串与 <c>?</c> 都不算
    /// （<c>?</c> = package.json 在、只是未填写 version 字段 —— 插件确实装着，只是版本未知）。
    /// </summary>
    public static bool IsVersionComparable(string? version)
    {
        string v = (version ?? "").Trim();
        return v.Length > 0 && !v.Equals("?", StringComparison.Ordinal) && !IsVersionPlaceholderText(v);
    }

    /// <summary>
    /// 磁盘上这个包解析到的 git 提交（读取 <c>pnpm-lock.yaml</c>；npm 包 / 无法读取 -> 空串）。
    /// 供 git 源插件的版本位显示"当前装的是哪个提交"，以及"远端提交变没变"的比对。
    /// </summary>
    public static string ReadInstalledCommit(string packageName, string? profileDir)
    {
        try
        {
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            string p = Path.Combine(root, "pnpm-lock.yaml");
            if (!File.Exists(p)) return "";
            return PluginSource.LockedCommit(File.ReadAllText(p), packageName);
        }
        catch (Exception ex) { Logger.LogError("PluginManager.ReadInstalledCommit", ex); return ""; }
    }

    // ══════════ 半截安装的三态判定与残留清理（现场：node_modules\@furongjun1999\dsh-memory
    //             目录在、package.json 缺 -> pnpm 报「目录已存在」拒绝安装 -> 死循环） ══════════

    /// <summary>插件包目录的三态判定结论。</summary>
    public enum InstallStateKind
    {
        /// <summary>目录不在 -> 未安装（正常，直接装即可）。</summary>
        NotInstalled,
        /// <summary>目录与 package.json 都在 -> 已安装。</summary>
        Installed,
        /// <summary>目录在、package.json 缺 -> 半截安装（安装中断残留，必须先清目录才能重装）。</summary>
        Broken
    }

    /// <summary>
    /// 三态判定（纯函数，便于自检；只读盘，不写盘）：
    ///   · 目录不在 -> <see cref="InstallStateKind.NotInstalled"/>；
    ///   · 目录在、package.json 在 -> <see cref="InstallStateKind.Installed"/>；
    ///   · 目录在、package.json 缺 -> <see cref="InstallStateKind.Broken"/>（半截安装，重装必被 pnpm 拒）。
    /// 包名/目录空白 -> NotInstalled（按"没有可用的安装"处理；不抛）。
    /// </summary>
    public static InstallStateKind EvaluateInstallState(string? packageName, string? profileDir)
    {
        try
        {
            string n = (packageName ?? "").Trim();
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            if (n.Length == 0 || root.Length == 0) return InstallStateKind.NotInstalled;

            string dir = Path.Combine(root, "node_modules", n.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(dir)) return InstallStateKind.NotInstalled;
            return File.Exists(Path.Combine(dir, "package.json"))
                ? InstallStateKind.Installed
                : InstallStateKind.Broken;
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.EvaluateInstallState", ex);
            return InstallStateKind.NotInstalled;
        }
    }

    /// <summary>残留清理的结论。</summary>
    public readonly struct BrokenInstallCleanup
    {
        /// <summary>有没有真去清理（目录在且确实损坏才为 true）。</summary>
        public bool Attempted { get; }
        /// <summary>清理是否成功（目录确实没了）。</summary>
        public bool Cleared { get; }
        /// <summary>安全拒绝（路径越界，或路径链中存在符号链接/junction/reparse point）-> Reason 说明。</summary>
        public bool Rejected { get; }
        /// <summary>一句话说明（进日志 / 提示 / 自检 detail）。</summary>
        public string Reason { get; }

        public BrokenInstallCleanup(bool attempted, bool cleared, bool rejected, string reason)
        {
            Attempted = attempted; Cleared = cleared; Rejected = rejected; Reason = reason ?? "";
        }
    }

    /// <summary>
    /// 读取单个路径项本身（不跟随链接）是否为一个已存在的 reparse point。
    /// 悬空链接的 <c>Attributes</c> 可能失败，但 <c>LinkTarget</c> 仍能证明"这里确实是个链接"；
    /// 因此两种信号都检查。除"不存在"外的读取失败一律交给调用方失败关闭。
    /// </summary>
    private static bool TryInspectPathEntry(string path, out bool present, out bool reparse, out string error)
    {
        present = false;
        reparse = false;
        error = "";
        Exception? accessError = null;
        foreach (FileSystemInfo info in new FileSystemInfo[] { new FileInfo(path), new DirectoryInfo(path) })
        {
            try
            {
                FileAttributes attrs = info.Attributes;
                // .NET 对不存在的路径可能返回 (FileAttributes)(-1)，而不是抛 FileNotFound；
                // -1 含全部位，直接判 ReparsePoint 会把每个“未安装”误报成 junction。
                if (attrs != (FileAttributes)(-1))
                {
                    present = true;
                    reparse = (attrs & FileAttributes.ReparsePoint) != 0;
                    return true;
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) { accessError ??= ex; }

            try
            {
                if (info.LinkTarget != null)
                {
                    present = true;
                    reparse = true;
                    return true;
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) { accessError ??= ex; }
        }
        if (accessError != null)
        {
            error = accessError.Message;
            return false;
        }
        return true;
    }

    /// <summary>
    /// 从 node_modules 到目标包逐段检查 reparse point。
    /// 先把"路径链安全"判完，再做"目录是否存在 / package.json 是否在"的业务分类；
    /// 否则祖先 junction、带清单的链接和悬空链接都会在分类阶段提前 return，绕过删除闸。
    /// </summary>
    private static bool TryRejectReparseChain(string nodeModules, string fullTarget, out string reason)
    {
        reason = "";
        string current = nodeModules;
        var paths = new List<string> { current };
        string relative = Path.GetRelativePath(nodeModules, fullTarget);
        foreach (string segment in relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                                                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            paths.Add(current);
        }

        foreach (string path in paths)
        {
            if (!TryInspectPathEntry(path, out bool present, out bool reparse, out string error))
            {
                reason = $"无法读取安装路径的一级目录（{error}），拒绝清理";
                return true;
            }
            if (!present) break;
            if (!reparse) continue;
            string leaf = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            reason = $"安装路径中的「{leaf}」是符号链接/junction，拒绝递归删除（以免波及链接目标），请人工确认";
            return true;
        }
        return false;
    }

    /// <summary>
    /// 清理半截安装的残留目录（安装 / 更新 / 回滚重装开始前调用；批量路径复用同一入口）。
    ///
    /// 安全边界：
    ///   · 包名必须过 <see cref="IsValidPackageName"/> 白名单（杜绝 <c>..</c> / 绝对路径 / 元字符）；
    ///   · 最终路径必须落在 profile 的 <c>node_modules\</c> 之下 —— 用 GetFullPath 归一后按
    ///     前缀比对（Path.Combine 遇到 rooted path 会丢弃前缀，只靠 Combine 拼接挡不住穿越）；
    ///     越界一律拒绝、绝不动手；
    ///   · 从 node_modules 到目标包的整条路径链只要有一级是符号链接/junction（reparse point）就拒绝——递归删除会跟着链接波及目标；
    ///   · 只删 <c>node_modules\&lt;包名&gt;</c> 一层，带重试（pnpm/引擎可能短暂占用文件）；
    ///   · 非 Broken 态什么都不做（已安装/未安装都不清 —— 那是用户数据或本就无事）。
    /// 删除失败（引擎占用等）如实返回 Cleared=false，由调用方建议先停引擎。
    /// </summary>
    public static BrokenInstallCleanup CleanBrokenInstall(string packageName, string? profileDir)
    {
        try
        {
            string n = (packageName ?? "").Trim();
            string root = string.IsNullOrWhiteSpace(profileDir) ? WebProfileDir : profileDir!.Trim();
            if (n.Length == 0 || root.Length == 0)
                return new BrokenInstallCleanup(false, false, true, "包名或 profile 目录未知，拒绝清理");

            // ① 包名白名单：`..`、绝对路径、元字符、非法形态一律拒绝
            if (!IsValidPackageName(n))
                return new BrokenInstallCleanup(false, false, true, $"包名「{n}」未通过白名单，拒绝清理（疑似路径穿越或注入）");

            // ② 最终路径必须真的落在 node_modules 之下（rooted-path 陷阱：Path.Combine 遇绝对路径会丢前缀）
            string nodeModules = Path.GetFullPath(Path.Combine(root, "node_modules"));
            string target = Path.Combine(nodeModules, n.Replace('/', Path.DirectorySeparatorChar));
            string fullTarget;
            try { fullTarget = Path.GetFullPath(target); }
            catch (Exception ex)
            {
                Logger.LogError("PluginManager.CleanBrokenInstall(GetFullPath)", ex);
                return new BrokenInstallCleanup(false, false, true, "清理路径无法归一化，拒绝清理");
            }
            if (!fullTarget.StartsWith(nodeModules + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || fullTarget.Length <= nodeModules.Length)
                return new BrokenInstallCleanup(false, false, true, $"清理路径「{fullTarget}」越出 node_modules 之外，拒绝清理");

            // ③ 先检查整条路径链是否含 reparse point。必须压在"目录是否存在 / package.json 是否在"
            //    之前：链接目标带 package.json 时前者会误判"完好"，悬空链接又会被 Directory.Exists 误判"不存在"，
            //    祖先 junction 则会让递归删除越过 node_modules。任一形态都拒绝。
            if (TryRejectReparseChain(nodeModules, fullTarget, out string reparseReason))
                return new BrokenInstallCleanup(true, false, true, reparseReason);

            // ④ 只有"目录在、package.json 缺"的半截态才动手（已安装 / 未安装都不清）
            if (!Directory.Exists(fullTarget))
                return new BrokenInstallCleanup(false, true, false, "目录不在，无需清理");
            if (File.Exists(Path.Combine(fullTarget, "package.json")))
                return new BrokenInstallCleanup(false, false, false, "目录完好（package.json 在），不是半截安装，不清");

            // ⑤ 清理：带重试（引擎/pnpm 短暂占用文件是常态），失败如实报告
            Exception? lastErr = null;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try { Directory.Delete(fullTarget, recursive: true); }
                catch (Exception ex) { lastErr = ex; }
                if (!Directory.Exists(fullTarget))
                {
                    Logger.NoteDiagnosis($"已清理半截安装残留：{fullTarget}（目录在、package.json 缺，重装前先删除）");
                    return new BrokenInstallCleanup(true, true, false, "残留目录已清理");
                }
                Thread.Sleep(400 * attempt);     // 退避重试
            }
            string err = lastErr == null ? "未知原因" : lastErr.Message;
            Logger.NoteDiagnosis($"清理半截安装残留失败：{fullTarget}（{err}）——多为引擎或其它进程占用，建议先停止引擎后重试");
            return new BrokenInstallCleanup(true, false, false, $"残留目录清理失败（{err}），建议先停止引擎后重试");
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.CleanBrokenInstall", ex);
            return new BrokenInstallCleanup(false, false, false, "清理过程出错：" + ex.Message);
        }
    }

    // ══════════ 孤儿 package.json.lock 清理 ══════════
    // 背景（真机取证）：引擎改插件清单前要抢 <profile>\package.json.lock，
    // 锁文件内容 = 一行十进制 PID + 换行（实测 `13704\n`，6 字节）。
    // 本程序点「停止」时会强杀正在跑的 npx ⇒ 它来不及释放锁 ⇒ 留下孤儿锁；
    // 而引擎的 dsh-atomic-write 故意不自动清陈旧锁 ⇒ 之后所有插件操作都超时失败（实测持续 5 小时）。
    // 这里只做一件事：**确证**锁里那个 PID 已经不存在时，把孤儿锁删掉。

    /// <summary>
    /// 锁文件路径（<c>&lt;profile&gt;\package.json.lock</c>，与引擎 <c>dsh-atomic-write</c> 的落点一致）。
    /// 复用既有的 <see cref="WebProfileDir"/>，不另拼路径。
    /// </summary>
    public static string PackageLockFile => Path.Combine(WebProfileDir, "package.json.lock");

    /// <summary>
    /// 纯函数：这份锁文件内容算不算"陈旧（孤儿）锁"。
    ///
    /// 返回 true 的条件**缺一不可**：能解析出正整数 PID **且** <paramref name="pidAlive"/>(pid) == false。
    /// 其余一律 false（解析不出 / 空 / 负数 / 0 / pidAlive 抛异常 —— 全部 false）。
    ///
    /// 推理（为什么把方向定成这样）：
    ///   · **"解析不出 ⇒ 不删"是 fail-safe**：内容不合预期时我们并不知道这把锁属于谁，
    ///     删掉就可能与一个正在写入的进程并发 —— 宁可不删（顶多维持现状），绝不误删。
    ///   · **PID 复用会让"活着"误判 ⇒ 那是安全方向**：进程号会被回收，一个早已死掉的 npx 的 PID
    ///     可能被新进程占用，于是 pidAlive 返回 true。后果只是"本来能删却没删"，**顶多不删，不会误删活锁**。
    ///   · **反向"PID 不存在但其实活着"不可能**：PID 在进程存活期间不会被回收，
    ///     所以 pidAlive == false 时，锁的持有者确定已经不在了，删除是安全的。
    ///
    /// 不碰真实进程：存活判定由调用方以 <paramref name="pidAlive"/> 注入，便于自检。
    /// </summary>
    internal static bool IsStalePackageLock(string lockText, Func<int, bool> pidAlive)
    {
        // ① 内容解析：整份文本 trim 后必须是一个十进制正整数（引擎写的就是"一行 PID + 换行"）
        if (string.IsNullOrWhiteSpace(lockText)) return false;
        string t = lockText!.Trim();
        if (!int.TryParse(t, out int pid)) return false;   // 非数字 / 带多余字符 / 超出 int 范围 -> 判不了，不删
        if (pid <= 0) return false;                        // 0 与负数都不是合法 PID -> 不删

        // ② 存活判定：回调缺失或自身出错（抛异常）一律当作"判不了" -> 不删
        if (pidAlive == null) return false;
        bool alive;
        try { alive = pidAlive(pid); }
        catch { return false; }

        // ③ 只有确证"这个 PID 已不存在"才判为陈旧
        return !alive;
    }

    /// <summary>
    /// 执行入口：清掉 <c>&lt;profile&gt;\package.json.lock</c> 里那个**已确认不存在**的孤儿锁。
    ///
    /// 口径：只有确证 PID 已不存在才删 —— **绝不按"锁文件旧了就删"**（长跑的安装锁也是旧的，
    /// 但它是活的；删了就是两个写入者并发，比现在更糟）。
    /// 文件不在 = 常态，返回 false 且不记日志；判不了 / 任何异常一律返回 false（不抛，不冒泡）。
    /// </summary>
    internal static bool TryClearStalePackageLock()
    {
        try
        {
            string path = PackageLockFile;

            // 文件不在 = 常态（本来就没有锁），不记日志
            if (!File.Exists(path)) return false;

            string text = File.ReadAllText(path);

            // 查进程。用完立刻还句柄（GetProcessById 每次都新开一个进程句柄，本项目有 using 惯例）。
            //
            // ⚠ 异常分两种，方向必须相反（这是本判据最要紧的一处）：
            //   · ArgumentException —— .NET 用它表示"查无此进程"，**这是唯一的"确证不存在"** ⇒ 返回 false（不在）；
            //   · 其它异常（无权限读受保护进程等）—— **判不了**，按"活着"处理 ⇒ 返回 true。
            //   反过来的话：锁里那个死掉的 npx 的 PID 一旦被某个受保护进程复用，
            //   就会因"读不到"被当成"不存在"而误删活锁 —— 那是本判据唯一可能出错的方向，必须堵死。
            bool stale = IsStalePackageLock(text, pid =>
            {
                try
                {
                    using var p = System.Diagnostics.Process.GetProcessById(pid);
                    return !p.HasExited;
                }
                catch (ArgumentException) { return false; }   // 确证不存在
                catch { return true; }                        // 判不了 ⇒ 按活着处理，不删
            });
            if (!stale) return false;

            // 先留证再动手：删掉之后就再也取不到证了（锁路径、锁里的 PID、判断依据）
            Logger.NoteDiagnosis(
                $"清理孤儿插件锁：{path}（锁里 PID={text.Trim()}，判定依据：该 PID 查不到活进程）");

            File.Delete(path);
            return !File.Exists(path);
        }
        catch (Exception ex)
        {
            Logger.LogError("PluginManager.TryClearStalePackageLock", ex);
            return false;
        }
    }
}
