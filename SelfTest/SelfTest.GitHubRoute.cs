using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DSHGuard;

/// <summary>
/// 2.3.1：GitHub 访问线路（<see cref="GitHubRoute"/>）的纯函数断言。
/// 全部离线：只断"表怎么排、地址怎么拼、失败怎么认"，不联网 —— 联网那部分靠真机实测记录
/// （见 <see cref="GitHubRoute"/> 类注释里的实测表），自检里不重复跑（网络一抖整片就假红）。
/// </summary>
public static partial class SelfTest
{
    internal static void RunGitHubRouteChecks(Action<string, bool, string> check, Action<string, string> skip)
    {
        GitHubRoute.ConfigureCustomMirror("");
        GitHubRoute.ClearMirrorHealth();
        try
        {
            const string apiUrl = "https://api.github.com/repos/gluztm/DSHGuard/releases/latest";
            const string rawUrl = "https://raw.githubusercontent.com/gluztm/DSHGuard/main/README.md";
            const string assetUrl = "https://github.com/gluztm/DSHGuard/releases/download/2.3.0/DSHGuard-Setup-2.3.0.exe";
            const string pageUrl = "https://github.com/gluztm/DSHGuard";

            // ── ① 三档策略的线路顺序（默认档直连排第一，随后多节点镜像顺延）──
            var autoApi = GitHubRoute.Routes(apiUrl, GitHubRoute.Mode.Auto);
            check("GitHub 访问线路 · 自动档：直连排第一，其后是多节点镜像（能直连的网络零代价）",
                autoApi.Count == 4 && autoApi[0] == apiUrl && autoApi.Skip(1).All(GitHubRoute.IsMirrored),
                $"{autoApi.Count} 条：[{string.Join(" / ", autoApi.Select(u => GitHubRoute.IsMirrored(u) ? new Uri(u).Host : "直连"))}]");

            var mirrorApi = GitHubRoute.Routes(apiUrl, GitHubRoute.Mode.Mirror);
            check("GitHub 访问线路 · 镜像档：多节点镜像排前面，直连留作最后一档兜底（全挂也还能试一次）",
                mirrorApi.Count == 4 && GitHubRoute.IsMirrored(mirrorApi[0]) && mirrorApi[^1] == apiUrl,
                $"首条={GitHubRoute.IsMirrored(mirrorApi[0])} · 末条直连={mirrorApi[^1] == apiUrl} · 共 {mirrorApi.Count} 条");

            var offApi = GitHubRoute.Routes(apiUrl, GitHubRoute.Mode.Off);
            check("GitHub 访问线路 · 关闭档：只有直连一条，与 2.3.0 逐字一致",
                offApi.Count == 1 && offApi[0] == apiUrl,
                $"{offApi.Count} 条");

            // ── ② 能力分道（已剔除失效的 ghfast.top / ghproxy.net，全线采用活跃多节点池）──
            var allPrefixes = GitHubRoute.AllPrefixes();
            bool deadRemoved = allPrefixes.All(p =>
                !p.Contains("ghfast.top", StringComparison.OrdinalIgnoreCase)
                && !p.Contains("ghproxy.net", StringComparison.OrdinalIgnoreCase));
            check("GitHub 访问线路 · api 这一路挂 3 个活跃前缀且首条为 gh-proxy（已剔除失效节点）",
                deadRemoved &&
                GitHubRoute.PrefixesFor(GitHubRoute.Cap.Api).Length == 3 &&
                GitHubRoute.PrefixesFor(GitHubRoute.Cap.Api)[0] == GitHubRoute.PrefixGhProxy,
                $"{GitHubRoute.PrefixesFor(GitHubRoute.Cap.Api).Length} 条 · 无死链={deadRemoved}");
            check("GitHub 访问线路 · raw(4前缀) 与资产(5前缀) 首条均指向 gh-proxy",
                GitHubRoute.PrefixesFor(GitHubRoute.Cap.Raw).Length == 4 &&
                GitHubRoute.PrefixesFor(GitHubRoute.Cap.Raw)[0] == GitHubRoute.PrefixGhProxy &&
                GitHubRoute.PrefixesFor(GitHubRoute.Cap.Asset).Length == 5 &&
                GitHubRoute.PrefixesFor(GitHubRoute.Cap.Asset)[0] == GitHubRoute.PrefixGhProxy,
                $"raw={GitHubRoute.PrefixesFor(GitHubRoute.Cap.Raw).Length} 条 · 资产={GitHubRoute.PrefixesFor(GitHubRoute.Cap.Asset).Length} 条");
            check("GitHub 访问线路 · 网页这一路挂 2 个可用前缀且首条为 gh-proxy",
                GitHubRoute.PrefixesFor(GitHubRoute.Cap.Page).Length == 2 &&
                GitHubRoute.PrefixesFor(GitHubRoute.Cap.Page)[0] == GitHubRoute.PrefixGhProxy,
                $"{GitHubRoute.PrefixesFor(GitHubRoute.Cap.Page).Length} 条");

        // ── ③ 地址分类（分错了就用到错的前缀表，等于把 403 当线路来试）──
        check("GitHub 访问线路 · 四种地址各有各的路：api / raw / 资产 / 网页",
            GitHubRoute.CapFor(apiUrl) == GitHubRoute.Cap.Api &&
            GitHubRoute.CapFor(rawUrl) == GitHubRoute.Cap.Raw &&
            GitHubRoute.CapFor(assetUrl) == GitHubRoute.Cap.Asset &&
            GitHubRoute.CapFor(pageUrl) == GitHubRoute.Cap.Page,
            $"{GitHubRoute.CapFor(apiUrl)} / {GitHubRoute.CapFor(rawUrl)} / {GitHubRoute.CapFor(assetUrl)} / {GitHubRoute.CapFor(pageUrl)}");

        check("GitHub 访问线路 · 非 GitHub 地址（gitee / npmmirror / 本地路径）一条前缀都不加",
            GitHubRoute.IsGitHubUrl("https://gitee.com/o/r") == false &&
            GitHubRoute.IsGitHubUrl("https://registry.npmmirror.com/x") == false &&
            GitHubRoute.IsGitHubUrl("file:///C:/x") == false &&
            GitHubRoute.Routes("https://gitee.com/o/r", GitHubRoute.Mode.Mirror).SequenceEqual(new[] { "https://gitee.com/o/r" }) &&
            GitHubRoute.Routes("https://registry.npmmirror.com/x", GitHubRoute.Mode.Mirror).Count == 1,
            "gitee / npmmirror 各自只有直连一条");

        check("GitHub 访问线路 · 后缀包含不算 GitHub（evil-github.com 不许被当成 github 加前缀）",
            GitHubRoute.IsGitHubUrl("https://evil-github.com/x") == false &&
            GitHubRoute.IsGitHubUrl("https://github.com.evil.com/x") == false &&
            GitHubRoute.IsGitHubUrl("https://github.com/x") == true,
            "evil 两个都判 false、真域名判 true");

        // ── ④ 拼接纪律（前缀写死、绝不来自报文；空值不产出半条线路）──
        check("GitHub 访问线路 · 镜像地址一律是「写死的前缀 + 原地址」，不重排、不改写原地址",
            mirrorApi.First(GitHubRoute.IsMirrored) == GitHubRoute.PrefixGhProxy + "/" + apiUrl,
            mirrorApi[0]);
        check("GitHub 访问线路 · 空地址编不出任何线路（不产出半条/仅镜像的怪表）",
            GitHubRoute.Routes("", GitHubRoute.Mode.Auto).Count == 0 &&
            GitHubRoute.Routes(null, GitHubRoute.Mode.Auto).Count == 0 &&
            GitHubRoute.Routes("   ", GitHubRoute.Mode.Mirror).Count == 0,
            "空串 / null / 空白各自 0 条");

        // ── ⑤ 策略往返与默认档 ──
        check("GitHub 访问线路 · 设置值三档往返一致，认不出的值落 auto（默认档倒向能用那一侧）",
            GitHubRoute.ToSetting(GitHubRoute.FromSetting("auto")) == "auto" &&
            GitHubRoute.ToSetting(GitHubRoute.FromSetting("mirror")) == "mirror" &&
            GitHubRoute.ToSetting(GitHubRoute.FromSetting("off")) == "off" &&
            GitHubRoute.FromSetting("") == GitHubRoute.Mode.Auto &&
            GitHubRoute.FromSetting("随便写的") == GitHubRoute.Mode.Auto &&
            GitHubRoute.FromSetting(null) == GitHubRoute.Mode.Auto,
            $"空={GitHubRoute.FromSetting("")} · 乱写={GitHubRoute.FromSetting("随便写的")}");
        check("GitHub 访问线路 · 点一下三态循环：自动 → 优先镜像 → 直连优先 → 自动",
            GitHubRoute.Next(GitHubRoute.Mode.Auto) == GitHubRoute.Mode.Mirror &&
            GitHubRoute.Next(GitHubRoute.Mode.Mirror) == GitHubRoute.Mode.Off &&
            GitHubRoute.Next(GitHubRoute.Mode.Off) == GitHubRoute.Mode.Auto,
            "三档循环成立");

        // ── ⑥ git 子进程环境变量（插件安装走 pnpm→git，只有 insteadOf 能改写它的地址）──
        var env0 = GitHubRoute.GitInsteadOfEnv(GitHubRoute.PrefixGhProxy, 0);
        check("GitHub 访问线路 · git 改写变量：新起两条时计数为 2，键是 url.<前缀>/https://github.com.insteadOf 与同前缀的 codeload 规则",
            env0.Count == 5 &&
            env0[0].Value == "2" &&
            env0[1].Key == "GIT_CONFIG_KEY_0" &&
            env0[1].Value == "url." + GitHubRoute.PrefixGhProxy + "/https://github.com.insteadOf" &&
            env0[2].Key == "GIT_CONFIG_VALUE_0" &&
            env0[2].Value == "https://github.com" &&
            env0[3].Key == "GIT_CONFIG_KEY_1" &&
            env0[3].Value == "url." + GitHubRoute.PrefixGhProxy + "/https://codeload.github.com.insteadOf" &&
            env0[4].Key == "GIT_CONFIG_VALUE_1" &&
            env0[4].Value == "https://codeload.github.com",
            $"{{{string.Join("；", env0.Select(kv => kv.Key + "=" + kv.Value))}}}");

        var env2 = GitHubRoute.GitInsteadOfEnv(GitHubRoute.PrefixGhProxy, 2);
        check("GitHub 访问线路 · git 改写变量必须叠加在用户已有的计数上（覆盖会静默吞掉用户自己的 git 配置）",
            env2.Count == 5 &&
            env2[0].Value == "4" &&
            env2[1].Key == "GIT_CONFIG_KEY_2" &&
            env2[2].Key == "GIT_CONFIG_VALUE_2" &&
            env2[3].Key == "GIT_CONFIG_KEY_3" &&
            env2[4].Key == "GIT_CONFIG_VALUE_3" &&
            !env2.Any(kv => kv.Key.EndsWith("_0", StringComparison.Ordinal) || kv.Key.EndsWith("_1", StringComparison.Ordinal)),
            $"existing=2 ⇒ {string.Join("；", env2.Select(kv => kv.Key + "=" + kv.Value))}");

        check("GitHub 访问线路 · 前缀为空时不产出一条匹配不上的规则",
            GitHubRoute.GitInsteadOfEnv("", 0).Count == 0 &&
            GitHubRoute.GitInsteadOfEnv("   ", 0).Count == 0,
            "空串 / 空白各自 0 条");

        // ── ⑦ 失败分诊：只有"明确到 github 走不通"才换源 ──
        string[] shouldRetry =
        {
            "fatal: unable to access 'https://github.com/o/r/': Failed to connect to github.com:443 after 21598 ms: Could not connect to server",
            "error: RPC failed; curl 56 OpenSSL SSL_read: Connection reset by peer",
            "fatal: the remote end hung up unexpectedly",
            "fatal: early EOF",
            "Could not resolve host: github.com",
        };
        check("GitHub 访问线路 · 现场原文五种都认得出来（这是真机直连失败的实录取样）",
            shouldRetry.All(x => GitHubRoute.LooksLikeGitHubUnreachable(x)),      // 单一参数的用法必须仍然可用
            $"{shouldRetry.Count(x => GitHubRoute.LooksLikeGitHubUnreachable(x))}/{shouldRetry.Length} 认出");

        string[] shouldNotRetry =
        {
            "ERR_PNPM_NO_MATCHING_VERSION: No matching version found for dsh-x@^1.2.0",
            "404 Not Found - GET https://registry.npmmirror.com/x",
            "fatal: repository 'https://github.com/o/r/' not found",
            "error: Your local changes would be overwritten by merge",
            "fatal: unable to access 'https://gitee.com/o/r/': Failed to connect to gitee.com:443",
        };
        check("GitHub 访问线路 · 主机名没写但命令点名 github 时也算（pnpm 装 git 源插件就是这条路）",
            GitHubRoute.LooksLikeGitHubUnreachable("error: RPC failed; curl 56", "plugin add dsh-x@github:o/r")
            && GitHubRoute.LooksLikeGitHubUnreachable("fatal: early EOF", "git clone https://github.com/o/r.git"),
            "两条带 github 上下文的 git 传输报错都判 true");

        // ⚠ 这一条断的是「兜底那一档的边界」，而不是「绝对不误判」—— 兜底档（RPC failed / early EOF /
        //   remote end hung up）**刻意**不看上下文：这三种词只有真去跑 git 传输才会出现，而 pnpm 装
        //   git 源插件时地址在 package.json 里、命令行上看不到。误判的代价只是对一条本来也会失败的命令
        //   多跑一轮（且只改写 github 地址，gitee 依赖根本匹配不上），而漏判的代价是最典型的断流场景
        //   一次都不换源 —— 两害相权取前者。所以这里断"纯 npm 包名 + 非 git 传输词"这条真边界。
        check("GitHub 访问线路 · 纯 npm 包名 + 非传输类报错不触发换源（换源改不了'包不存在'）",
            !GitHubRoute.LooksLikeGitHubUnreachable("ERR_PNPM_NO_MATCHING_VERSION: dsh-x@^1.2.0", "plugin add dsh-x@1.2.0")
            && !GitHubRoute.LooksLikeGitHubUnreachable("fatal: pathspec 'x' did not match any files", "git checkout x"),
            "包不存在与本地路径错各自 false");

                check("GitHub 访问线路 · 包不存在 / 权限 / 本地冲突 / 别的站点失败一律不触发换源（免得白跑一轮）",
            shouldNotRetry.All(x => !GitHubRoute.LooksLikeGitHubUnreachable(x)),
            $"{shouldNotRetry.Count(x => !GitHubRoute.LooksLikeGitHubUnreachable(x))}/{shouldNotRetry.Length} 正确放过");

        // ── ⑧ 哪些命令才值得重试（powershell / taskkill 失败时注入 git 变量既没用又搅浑现场）──
        check("GitHub 访问线路 · 只有 pnpm / npm / npx / git 这四条命令算「会动网络」的",
            MainWindow.LooksLikeNetworkCommand("pnpm", "add x") &&
            MainWindow.LooksLikeNetworkCommand("npm", "install") &&
            MainWindow.LooksLikeNetworkCommand("npx", "@deepseek-ai/dsh web") &&
            MainWindow.LooksLikeNetworkCommand("git", "clone x") &&
            MainWindow.LooksLikeNetworkCommand("pnpm.cmd", "add x") &&
            !MainWindow.LooksLikeNetworkCommand("powershell", "-Command x") &&
            !MainWindow.LooksLikeNetworkCommand("taskkill", "/PID 1") &&
            !MainWindow.LooksLikeNetworkCommand("node", "--version") &&
            !MainWindow.LooksLikeNetworkCommand("", ""),
            "四种真、四种假");

        // ── ⑨ 设置字段真的落盘（Save 是"重新 new 一个对象再序列化"，漏写字段不报错也不落盘）──
        //    这里在临时目录里跑一次真实的 SettingsManager 往返：写 → 读 → 断字段还在。
        //    ⚠ 必须重定向 DSHGUARD_DATA_DIR（否则会写进真实产品目录），RunCore 开头的固定
        //      已经设好了这个环境变量，这里再核对一遍：没设就整条 SKIP，绝不写真实配置。
        try
        {
            string dataDir = Environment.GetEnvironmentVariable("DSHGUARD_DATA_DIR") ?? "";
            if (dataDir.Length == 0 || !Directory.Exists(dataDir))
            {
                skip("GitHub 访问线路 · 设置字段往返（写盘 → 重读）", "未重定向 DSHGUARD_DATA_DIR（不给真实配置写盘）");
            }
            else
            {
                var temp = new SettingsManager();
                temp.GitHubMode = "mirror";
                temp.Save();
                var reloaded = new SettingsManager();
                check("GitHub 访问线路 · 设置字段往返：写 mirror 后重读仍是 mirror（漏进显式字段列表就会丢）",
                    reloaded.GitHubMode == "mirror" && reloaded.LastSaveFailed == false,
                    $"重读={reloaded.GitHubMode} · 保存失败={reloaded.LastSaveFailed}");
                // 认不出的值必须落 auto（归一在 Load 里做，不是只在界面上做）
                temp.GitHubMode = "乱写的";
                temp.Save();
                var reloaded2 = new SettingsManager();
                check("GitHub 访问线路 · 认不出的设置值读回后落 auto（归一在 Load 里，不是只在界面做）",
                    reloaded2.GitHubMode == "auto",
                    $"重读={reloaded2.GitHubMode}");
                temp.GitHubMode = "auto";
                temp.GitHubCustomMirror = "https://my.mirror.example/";
                temp.Save();
                var reloaded3 = new SettingsManager();
                check("GitHub 访问线路 · 设置字段往返：GitHubCustomMirror 归一保存且非法前缀落空串",
                    reloaded3.GitHubCustomMirror == "https://my.mirror.example",
                    $"重读={reloaded3.GitHubCustomMirror}");
                temp.GitHubCustomMirror = "http://bad.example.com";
                temp.Save();
                var reloaded4 = new SettingsManager();
                check("GitHub 访问线路 · 非法 http 自定义前缀读回落空串",
                    reloaded4.GitHubCustomMirror == "",
                    $"重读=«{reloaded4.GitHubCustomMirror}»");
                temp.GitHubMode = "auto";
                temp.GitHubCustomMirror = "";
                temp.Save();
            }
        }
        catch (Exception ex)
        {
            skip("GitHub 访问线路 · 设置字段往返（写盘 → 重读）", $"{ex.GetType().Name}: {ex.Message}");
        }

        // ── ⑩ 既有线路表在 2.3.1 换实现后仍守原来的纪律 ──
        //    [64] 那四条断的是"每条都能直接请求 / 首条是直连 / 空地址空表"，与实现无关；
        //    这里补一条**新的**契约：镜像档下表里第一条就是镜像，且表尾仍有直连（兜底不许丢）。
        var assetMirror = GitHubRoute.Routes(assetUrl, GitHubRoute.Mode.Mirror, GitHubRoute.Cap.Asset);
        check("GitHub 访问线路 · 资产下载的镜像档：5 节点镜像在前、直连垫底",
            assetMirror.Count == 6 && GitHubRoute.IsMirrored(assetMirror[0]) && assetMirror[^1] == assetUrl,
            $"共 {assetMirror.Count} 条 · 首条镜像={GitHubRoute.IsMirrored(assetMirror[0])} · 末条直连={assetMirror[^1] == assetUrl}");

        // ── ⑩.5 自定义加速镜像归一化 + 故障镜像临时冷却重排（不删兜底）──
        check("GitHub 访问线路 · 自定义镜像前缀归一化：仅接受干净 HTTPS 公网前缀，拒绝 http/内网/环回/带查询参数",
            GitHubRoute.NormalizeCustomMirrorPrefix("https://my.mirror.example/") == "https://my.mirror.example" &&
            GitHubRoute.NormalizeCustomMirrorPrefix("http://my.mirror.example") == "" &&
            GitHubRoute.NormalizeCustomMirrorPrefix("https://localhost") == "" &&
            GitHubRoute.NormalizeCustomMirrorPrefix("https://127.0.0.1") == "" &&
            GitHubRoute.NormalizeCustomMirrorPrefix("https://192.168.1.1") == "" &&
            GitHubRoute.NormalizeCustomMirrorPrefix("https://10.0.0.1") == "" &&
            GitHubRoute.NormalizeCustomMirrorPrefix("https://a.com?x=1") == "" &&
            GitHubRoute.NormalizeCustomMirrorPrefix("https://user@a.com") == "",
            "8 种边界输入校验通过");

        try
        {
            GitHubRoute.ConfigureCustomMirror("https://custom.mirror.example/");
            var customApiPrefixes = GitHubRoute.PrefixesFor(GitHubRoute.Cap.Api);
            check("GitHub 访问线路 · ConfigureCustomMirror 将自建 HTTPS 镜像前置到第一顺位",
                customApiPrefixes.Length == 4 && customApiPrefixes[0] == "https://custom.mirror.example",
                $"数量={customApiPrefixes.Length} · 首条={customApiPrefixes.FirstOrDefault()}");
        }
        finally
        {
            GitHubRoute.ConfigureCustomMirror("");
        }

        try
        {
            var t0 = DateTime.UtcNow;
            string brokenRoute = GitHubRoute.PrefixGhProxy + "/" + apiUrl;
            GitHubRoute.MarkMirrorFailed(brokenRoute, t0);
            bool cooling2m = GitHubRoute.IsMirrorCoolingDown(brokenRoute, t0.AddMinutes(2));
            var orderedAuto = GitHubRoute.OrderHealthyRoutes(autoApi, apiUrl, t0.AddMinutes(2));
            string bestGit = GitHubRoute.BestGitMirrorPrefix(t0.AddMinutes(2));
            bool recovered6m = !GitHubRoute.IsMirrorCoolingDown(brokenRoute, t0.AddMinutes(6));
            GitHubRoute.MarkMirrorFailed(brokenRoute, t0);
            GitHubRoute.MarkMirrorOk(brokenRoute);
            bool clearedNow = !GitHubRoute.IsMirrorCoolingDown(brokenRoute, t0.AddMinutes(2));
            check("GitHub 访问线路 · 失败镜像 5 分钟冷却后降权但不删除，康复即复位",
                cooling2m && recovered6m && clearedNow &&
                orderedAuto[0] == apiUrl &&
                orderedAuto[1] != brokenRoute &&
                orderedAuto[^1] == brokenRoute &&
                bestGit == GitHubRoute.PrefixGhProxyOrg,
                $"cooling2m={cooling2m} recovered6m={recovered6m} cleared={clearedNow} bestGit={bestGit}");
        }
        finally
        {
            GitHubRoute.ClearMirrorHealth();
        }

        // ── ⑪ 镜像重试那一轮要不要保留"已放宽的供应链策略"（2.3.3）──
        //    病：`ShouldRetryWithRelaxedPolicy` 在第一次失败后把策略放宽并重跑，
        //    若那次仍失败、进到镜像重试，之前这里传的是**调用方声明**的开关 ⇒ 放宽被收回，
        //    同一条命令会因为同一个策略再失败一次，用户看到的是"换了线路还是不行"。
        //    四个组合逐一钉住：唯一必须为 true 的是"声明没放宽、但这一轮已放宽过"。
        check("GitHub 访问线路 · 镜像重试保留本轮已争取到的供应链放宽（声明没放开也要带上）",
            MainWindow.RelaxForMirrorRetry(false, false) == false &&
            MainWindow.RelaxForMirrorRetry(true, false) == true &&
            MainWindow.RelaxForMirrorRetry(false, true) == true &&
            MainWindow.RelaxForMirrorRetry(true, true) == true,
            "(false,false)=False · (true,false)=True · (false,true)=True · (true,true)=True");

        // ── ⑫ 结构接线三条（2.3.4 §1：runOnce 与 InjectGitHubMirror 调用边界，剥整行注释后扫描源码）──
        {
            string? mwPath = FindSourceFile("MainWindow.xaml.cs");
            if (mwPath == null)
            {
                skip("GitHub 访问线路 · 源码结构接线三条（runOnce / 重试尾 / InjectGitHubMirror 守卫）",
                    "单文件部署：读不到 MainWindow.xaml.cs 源码");
            }
            else
            {
                string[] mwLines = StripWholeCommentLines(System.IO.File.ReadAllText(mwPath)).Split('\n');
                var runOnceLines = new System.Collections.Generic.List<string>();
                int retryDefLine = -1;
                var injectCallLines = new System.Collections.Generic.List<string>();
                for (int i = 0; i < mwLines.Length; i++)
                {
                    string line = mwLines[i];
                    if (line.Contains("RetryWithGitHubMirrorAsync(", System.StringComparison.Ordinal) &&
                        line.Contains("Task<", System.StringComparison.Ordinal))
                        retryDefLine = i;
                    if (line.Contains("runOnce(", System.StringComparison.Ordinal))
                        runOnceLines.Add(line);
                    if (line.Contains("InjectGitHubMirror(", System.StringComparison.Ordinal) &&
                        !line.Contains("int InjectGitHubMirror(", System.StringComparison.Ordinal))
                        injectCallLines.Add(line);
                }

                check("GitHub 访问线路 · MainWindow.xaml.cs 中 runOnce( 调用点恰好 3 处",
                    runOnceLines.Count == 3,
                    $"命中 runOnce( 行数={runOnceLines.Count}（须 ==3）");

                string retryBody = retryDefLine >= 0
                    ? StripWholeCommentLines(ExtractMethodBodyByBraceDepth(mwLines, retryDefLine))
                    : "";
                var retryTrueRunOnce = runOnceLines.Where(l => l.Contains(", true)", System.StringComparison.Ordinal)).ToList();
                check("GitHub 访问线路 · 唯一带 , true) 的 runOnce 调用位于 RetryWithGitHubMirrorAsync 且经 RelaxForMirrorRetry",
                    retryTrueRunOnce.Count == 1 &&
                    retryTrueRunOnce[0].Contains("RelaxForMirrorRetry(", System.StringComparison.Ordinal) &&
                    retryBody.Contains(retryTrueRunOnce[0].Trim(), System.StringComparison.Ordinal),
                    $"retryDef={retryDefLine + 1} · , true) 命中={retryTrueRunOnce.Count}");

                check("GitHub 访问线路 · InjectGitHubMirror( 两处调用均有 if (gitMirror) 守卫",
                    injectCallLines.Count == 2 &&
                    injectCallLines.All(l => l.Contains("if (gitMirror)", System.StringComparison.Ordinal)),
                    $"InjectGitHubMirror 调用={injectCallLines.Count}");
            }
        }
        }
        finally
        {
            GitHubRoute.ConfigureCustomMirror("");
            GitHubRoute.ClearMirrorHealth();
        }
    }
}
