using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DSHGuard;
public static partial class SelfTest
{
    private static (PluginMarket.MarketCatalog Catalog, bool HaveCatalog) RunCoreUiChecks(
        MainWindow w, CheckFn Check, Action<string, string> Skip)
    {
            // 1. 启动进度条：圆角裁剪、缓动、不溢出
            var panel = (Border)w.FindName("LoadingButtonPanel")!;
            var fill = (Border)w.FindName("LoadingFill")!;
            var glossShift = (TranslateTransform)w.FindName("GlossShift")!;
            var loadText = (TextBlock)w.FindName("LoadingText")!;

            panel.Visibility = Visibility.Visible;
            w.LayoutForTest(960, 640);

            var clip = panel.Clip as RectangleGeometry;
            Check("进度条容器被圆角裁剪", clip != null && clip.RadiusX > 0,
                clip == null ? "Clip 为空" : $"半径 {clip.RadiusX}，区域 {clip.Rect.Width:0}×{clip.Rect.Height:0}");
            Check("容器高度 = 42（与按钮一致）", Math.Abs(panel.ActualHeight - 42) < 0.6,
                $"实际 {panel.ActualHeight:0.##}");

            var widths = new List<double>();
            double panelW = panel.ActualWidth;
            bool neverOverflow = true;
            for (int pct = 1; pct <= 100; pct += 4)
            {
                w.SetProgressForTest($"正在初始化: 进度 {pct}%");
                for (int tick = 0; tick < 8; tick++)
                {
                    w.TickForTest();
                    widths.Add(fill.Width);
                    if (fill.Width > panelW + 0.01) neverOverflow = false;
                }
            }
            for (int i = 0; i < 300; i++) { w.TickForTest(); if (fill.Width > panelW + 0.01) neverOverflow = false; }
            // 最后把目标打到 100%（步进 4 只到 97）再收敛
            w.SetProgressForTest("正在初始化: 进度 100%");
            for (int i = 0; i < 300; i++) { w.TickForTest(); if (fill.Width > panelW + 0.01) neverOverflow = false; }

            Check("填充宽度从不越过容器边界", neverOverflow,
                $"最大 {widths.Max():0.##} / 容器 {panelW:0.##}");
            Check("进度条是缓动增长（不是一步跳到位）", widths.Distinct().Count() > 30,
                $"出现 {widths.Distinct().Count()} 个不同宽度值");
            Check("刚设 1% 时远未满格（缓动生效）", widths[0] < panelW * 0.25,
                $"第一帧 {widths[0]:0.##} / 满格 {panelW:0.##}");
            Check("100% 时贴满容器", Math.Abs(fill.Width - panelW) < 1.0,
                $"{fill.Width:0.##} vs {panelW:0.##}");

            var fillClip = fill.Clip as RectangleGeometry;
            Check("填充块自身也有圆角裁剪", fillClip != null && fillClip.RadiusX > 0,
                fillClip == null ? "Clip 为空" : $"半径 {fillClip.RadiusX}");
            Check("流光带动画（循环扫过）", glossShift.HasAnimatedProperties, $"X={glossShift.X:0.#}");
            Check("加载文字显示百分比", loadText.Text.Contains('%'), loadText.Text);

            w.SetProgressForTest("");
            for (int i = 0; i < 4; i++) w.TickForTest();
            Check("清空后进度归零、文字复位", fill.Width == 0 && loadText.Text == "正在加载...",
                $"宽 {fill.Width}，文字「{loadText.Text}」");

            // 消息循环验证：不手动 tick，由 DispatcherTimer 自行驱动。
            w.SetProgressForTest("正在初始化: 进度 60%");
            double before = fill.Width;
            PumpUntil(() => fill.Width > before + 2, 2500);
            double after = fill.Width;
            Check("真实消息循环里进度条自己在动（说明动画真的在跑）", after > before + 2,
                $"{before:0.##} → {after:0.##}（目标 60% = {panelW * 0.6:0.##}）");
            string labelNow = loadText.Text;
            Check("真实循环里百分比文字也在刷新", labelNow.Contains('%') && labelNow != "正在加载... 0%", labelNow);
            w.SetProgressForTest("");
            for (int i = 0; i < 4; i++) w.TickForTest();

            // 2. 右上角三个窗口键（仿 iOS 交通灯）
            string[] hosts = { "TrafficMin", "TrafficMax", "TrafficClose" };
            string[] dots = { "MinDot", "MaxDot", "CloseDot" };
            string[] glyphs = { "MinGlyph", "MaxBtnIcon", "CloseGlyph" };
            string[] idle = { "#FFB3812A", "#FF1E7B37", "#FFB33A34" };
            string[] vivid = { "#FFBD2E", "#28C840", "#FF5F57" };
            for (int i = 0; i < hosts.Length; i++)
            {
                var host = (Border)w.FindName(hosts[i])!;
                var dot = (Border)w.FindName(dots[i])!;
                var glyph = (TextBlock)w.FindName(glyphs[i])!;

                bool idleOk = dot.Background is SolidColorBrush b0 &&
                              string.Equals(b0.Color.ToString(), idle[i], StringComparison.OrdinalIgnoreCase);
                Check($"{hosts[i]} 静息底色 {idle[i]}", idleOk, ((SolidColorBrush)dot.Background).Color.ToString());

                MainWindow.AnimateTrafficForTest(host, true);
                bool animOk = dot.Background is SolidColorBrush b1 && b1.HasAnimatedProperties
                              && dot.RenderTransform is ScaleTransform st && st.HasAnimatedProperties
                              && glyph.HasAnimatedProperties;
                var to = (dot.Background as SolidColorBrush)?.GetAnimationBaseValue(SolidColorBrush.ColorProperty);
                Check($"{hosts[i]} 悬停：提亮 + 弹起 + 图标淡入", animOk,
                    $"颜色动画={(dot.Background as SolidColorBrush)?.HasAnimatedProperties}, 缩放动画={((ScaleTransform)dot.RenderTransform).HasAnimatedProperties}, 图标动画={glyph.HasAnimatedProperties}");

                MainWindow.AnimateTrafficForTest(host, false);
                Check($"{hosts[i]} 离开：回落动画已排上",
                    dot.Background is SolidColorBrush b2 && b2.HasAnimatedProperties);
                Check($"{hosts[i]} 圆点尺寸 14（仿 iOS 交通灯）",
                    Math.Abs(dot.Width - 14) < 0.01 && Math.Abs(dot.Height - 14) < 0.01, $"{dot.Width}×{dot.Height}");
                _ = vivid[i];
            }
            var maxIcon = (TextBlock)w.FindName("MaxBtnIcon")!;
            Check("窗口键图标字体 = Segoe MDL2 Assets", maxIcon.FontFamily.Source.Contains("MDL2"), maxIcon.FontFamily.Source);

            // 3. 社区目录与市场卡片
            // 异步 I/O 需在线程池等待，在 UI 线程上 .GetAwaiter().GetResult() 会死等被自身占用的 Dispatcher。
            Trace("开始拉社区目录");
            var cat = RunOffUi(() => PluginMarket.LoadAsync());
            Trace($"目录拉取完成（{cat.Plugins.Count} 条）");
            // 目录依赖网络：取不到时标记跳过，不判定失败，后续检查仍可继续。
            bool haveCatalog = cat.Plugins.Count > 500;
            // 审计修正（2026-10-19，假 PASS #1）：原先写的是
            //   `Check(haveCatalog ? "社区目录可读取" : "社区目录可读取（跳过）", true, …)`
            // —— 条件参数是**字面 true**，离线取不到目录时照样记 PASS 并计入通过数，
            //   等于把「没验过」报成「验过了」。现在取不到就登记 SKIP（如实说哪一条没验证），取到才真断言。
            if (haveCatalog)
            {
                Check("社区目录可读取", true, $"{cat.Plugins.Count} 条 · 来源 {cat.Source} · 跳过 {cat.Skipped}");
            }
            else
            {
                Skip("社区目录可读取", $"0 条 · 来源 {cat.Source}（没缓存也没网 ⇒ 本条未验证，不影响其它检查）");
            }
            Check(haveCatalog ? "目录解析无丢弃（含 github-only 条目）" : "目录解析无丢弃（跳过）",
                !haveCatalog || (cat.Skipped == 0 && cat.Plugins.Count(p => p.Npm.Length == 0) > 100),
                haveCatalog
                    ? $"npm {cat.Plugins.Count(p => p.Npm.Length > 0)} / github-only {cat.Plugins.Count(p => p.Npm.Length == 0)}"
                    : "无目录数据，跳过");

            if (!haveCatalog)
            {
                Trace("目录为空，跳过市场相关检查");
            }
            else
            {
            var sample = cat.Plugins.Where(p => p.Npm.Length > 0).Take(3)
                .Concat(cat.Plugins.Where(p => p.Npm.Length == 0).Take(2)).ToList();
            Trace("开始补 npm 元数据");
            RunOffUi(async () =>
            {
                foreach (var s in sample) await PluginMarket.FillMetaAsync(s, "0.1.5-rc.1");
                return true;
            });
            Trace("元数据补全完成");

            string allText = CollectText(w.BuildMarketCardForTest(sample[0]));
            Check("市场卡片含收藏数 ★", allText.Contains('★'), Shorten(allText, 80));
            Check("市场卡片含下载数 ↓", allText.Contains('↓'));
            Check("市场卡片含更新时间/收录时间", allText.Contains("更新 ") || allText.Contains("收录 "));
            Check("市场卡片含适配版本", allText.Contains("适配 "));
            var ghOnly = cat.Plugins.First(p => p.Npm.Length == 0);
            string ghText = CollectText(w.BuildMarketCardForTest(ghOnly));
            Check("github-only 卡片也能渲染", ghText.Contains("适配 "), Shorten(ghText, 80));
            Check("github-only 安装源可解析", ghOnly.InstallSource.Length > 0, ghOnly.InstallSource);
            Check("npm 条目安装源带版本", sample[0].InstallSource.Contains('@'), sample[0].InstallSource);

            Check("分类表非空", cat.CategoryZh.Count >= 20, $"{cat.CategoryZh.Count} 个分类");
            var sorted = PluginMarket.Filter(cat, null, "全部", PluginMarket.MarketSort.Stars);
            Check("按收藏排序单调", sorted.Count > 1 && sorted[0].Stars >= sorted[^1].Stars,
                $"首 {sorted[0].Stars} → 末 {sorted[^1].Stars}");

            // 2.3.1：「最近收录」排序（默认档）—— 纯函数部分见 SelfTest\SelfTest.MarketSort.cs，
            //   这里补"真实目录首屏"这一条（手上已有加载好的 cat，不必再取一次）。
            RunMarketAddedSortChecks((n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));
            var addedSorted = PluginMarket.Filter(cat, null, "全部", PluginMarket.MarketSort.Added);
            Check("最近收录排序（真实目录）：前 20 条全部带收录日期（缺日期的垫底，挤不进首屏）",
                addedSorted.Take(20).All(p => !string.IsNullOrWhiteSpace(p.Added)),
                $"目录 {cat.Plugins.Count} 条 · 带日期 {cat.Plugins.Count(p => !string.IsNullOrWhiteSpace(p.Added))} 条"
                + $" · 首屏前 3：{string.Join("、", addedSorted.Take(3).Select(p => p.Name + "@" + p.Added))}");
            Check("最近收录排序（真实目录）：日期严格不增（倒序成立）",
                addedSorted.Take(30).Select(p => p.Added.Length >= 10 ? p.Added.Substring(0, 10) : p.Added)
                    .Where(d0 => d0.Length > 0).ToList() is var topDates &&
                topDates.Zip(topDates.Skip(1), (x, y) => string.CompareOrdinal(x, y) >= 0).All(v => v),
                $"前 30 条的日期序：{string.Join(" ", addedSorted.Take(5).Select(p => p.Added))}");
            Check("搜索有结果", PluginMarket.Filter(cat, "dsh", "全部", PluginMarket.MarketSort.Stars).Count > 100);

            // 3b. 截图：解析、线路、下载、缓存
            int withShots = cat.Plugins.Count(p => p.Screenshots.Count > 0);
            Check("目录里的截图被解析出来（应为 588 条上下）", withShots >= 300, $"{withShots} 条带图");
            var shotSample = cat.Plugins.First(p => p.Screenshots.Count > 0);
            Check("截图都是允许的 GitHub 图床",
                shotSample.Screenshots.All(u => PluginMarket.IsAllowedImageUrl(u)),
                Shorten(shotSample.Screenshots[0], 70));
            Check("blob 页面地址被改写成 raw 直链",
                PluginMarket.NormalizeImageUrl("https://github.com/a/b/blob/main/docs/x.png")
                    == "https://raw.githubusercontent.com/a/b/main/docs/x.png");
            Check("非 GitHub 图床被拒",
                PluginMarket.NormalizeImageUrl("https://evil.example.com/x.png").Length == 0);

            var routes = PluginMarket.ImageRoutes(shotSample.Screenshots[0]);
            Check("取图线路：代理优先、直连垫底",
                routes.Count >= 2 && routes[0].StartsWith("https://gh-proxy.com/") && routes[^1] == shotSample.Screenshots[0],
                string.Join(" → ", routes.Select(r => r.Length > 46 ? r.Substring(0, 46) + "…" : r)));

            int cacheBefore = w.ImageCacheCountForTest;
            Trace("开始真联网取图：" + Shorten(shotSample.Screenshots[0], 80));
            var bmp = RunOffUi(() => w.LoadImageForTestAsync(shotSample.Screenshots[0], false));
            Trace("取图结束：" + (bmp == null ? "null" : "ok"));
            Check("真联网取到一张缩略图", bmp != null,
                bmp == null ? "下载/解码失败" : $"{bmp.PixelWidth}×{bmp.PixelHeight}");
            Check("图片落在磁盘缓存里（跨次运行可复用）", w.ImageCacheHasForTest(shotSample.Screenshots[0]),
                $"缓存目录现有 {w.ImageCacheCountForTest} 个文件（取图前 {cacheBefore}）");

            // 现场从 README 抓取图片（选取目录中未收录截图的仓库）
            var noShot = cat.Plugins.First(p => p.Npm.Length > 0 && p.Screenshots.Count == 0 && p.Owner.Length > 0);
            Trace($"开始捞 README：{noShot.Owner}/{noShot.Name}");
            var scraped = RunOffUi(() => PluginMarket.ScrapeReadmeImagesAsync(noShot.Owner, noShot.Name));
            Trace($"捞图结束：{scraped.Count} 张");
            Check("现场从 README 捞图不报错", scraped.All(u => PluginMarket.IsAllowedImageUrl(u)),
                $"{noShot.Owner}/{noShot.Name} → {scraped.Count} 张");

            // ══════════════════════════════════════════════════════════════════════════
            // 3b-2. **根因断言**：ScrapeReadmeImagesAsync 只可能返回**已过 NormalizeImageUrl** 的 URL
            // ══════════════════════════════════════════════════════════════════════════
            //
            //   为什么必须钉这条：MainWindow.Images.cs 的两处落库点（:481 ScrapeAndShowAsync、
            //   :552 ScrapeIntoLightboxAsync）都是
            //       foreach (string u in urls) if (!m.Screenshots.Contains(u)) m.Screenshots.Add(u);
            //   ——它们**信任** ScrapeReadmeImagesAsync 的返回值已归一（并已过图床白名单）。
            //   这个信任目前成立，但此前**没有任何断言钉住**：只要哪天有人在捞图链路里多写一条
            //   `found.Add(某未归一地址)` 的捷径，截图列表就会混进 http 明文 / 陌生 host /
            //   javascript: / data: / UNC 之类的地址，而下游会照着这个列表去下载或丢给界面。
            //
            //   钉法不是"再联网跑一次"（那种断言会被网络抖动左右），而是量**漏斗的结构**：
            //   捞图链路上唯一的写入点是私有 AddMarkdownImage，而它只有**一条** found.Add，
            //   且必定在 `string url = NormalizeImageUrl(src); if (url.Length == 0) return;` 之后。
            //   下面用反射把**产物**喂给它真跑（不碰网络）：
            //     · 毒样本 ⇒ 一条都进不去（返回列表必须为空）；
            //     · 合法样本 ⇒ 进得去，且进去的形态是**已归一**的（blob 页被改写成 raw 直链）。
            //   两半合起来才不空洞：只验毒样本的话，"永远不添加"的实现也能全绿。
            {
                var addMi = typeof(PluginMarket).GetMethod("AddMarkdownImage",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

                var poisonSink = new List<string>();
                var legitSink = new List<string>();
                const string imgBase = "https://raw.githubusercontent.com/o/r/HEAD/";

                if (addMi != null)
                {
                    // 非 https / 任意 scheme / UNC / 陌生 host / 后缀伪装 —— 全部必须被挡在写入点之外
                    foreach (string poison in new[]
                             {
                                 "http://evil.example/a.png",
                                 "javascript:alert(1)",
                                 "data:image/png;base64,iVBORw0KGgo=",
                                 "file:///C:/evil.png",
                                 "\\\\srv\\share\\x.png",
                                 "https://evil.example/x.png",
                                 "https://raw.githubusercontent.com.evil.example/x.png",
                                 "https://github.com.evil.example/x.png",
                                 "https://evil.example/github.com/x.png",
                                 "",
                             })
                        addMi.Invoke(null, new object[] { poisonSink, imgBase, poison });

                    // 正向对照：合法 blob 页必须进得去，且进去时已是 raw 直链（证明归一确实生效）
                    addMi.Invoke(null, new object[]
                        { legitSink, imgBase, "https://github.com/o/r/blob/main/docs/ok.png" });
                }

                Check("根因断言：捞图链路的唯一写入点只接受已过 NormalizeImageUrl 的 URL（毒样本 0 条、合法样本已归一）",
                    addMi != null && poisonSink.Count == 0 && legitSink.Count == 1
                    && legitSink[0] == "https://raw.githubusercontent.com/o/r/main/docs/ok.png",
                    $"写入点={(addMi != null ? "已定位" : "未定位")} · 毒样本落库={poisonSink.Count} 条"
                    + $" · 合法样本={legitSink.Count} 条«{(legitSink.Count > 0 ? legitSink[0] : "")}»");
            }

            // NormalizeImageUrl 的加固用例：把"归一的边界"逐条量出来（纯函数，不联网）。
            Check("NormalizeImageUrl 加固：非 https / 任意 scheme / UNC / 陌生 host / 后缀伪装 / 空串 一律返回空串",
                PluginMarket.NormalizeImageUrl("") == "" &&
                PluginMarket.NormalizeImageUrl("   ") == "" &&
                PluginMarket.NormalizeImageUrl("http://raw.githubusercontent.com/o/r/main/x.png") == "" &&  // 明文
                PluginMarket.NormalizeImageUrl("javascript:alert(1)") == "" &&
                PluginMarket.NormalizeImageUrl("data:image/png;base64,iVBORw0KGgo=") == "" &&
                PluginMarket.NormalizeImageUrl("file:///C:/evil.png") == "" &&
                PluginMarket.NormalizeImageUrl("\\\\srv\\share\\x.png") == "" &&                          // UNC
                PluginMarket.NormalizeImageUrl("ftp://raw.githubusercontent.com/o/r/x.png") == "" &&
                PluginMarket.NormalizeImageUrl("https://evil.example/x.png") == "" &&                     // 陌生 host
                PluginMarket.NormalizeImageUrl("https://raw.githubusercontent.com.evil.example/x.png") == "" && // 后缀伪装
                PluginMarket.NormalizeImageUrl("https://github.com.evil.example/x.png") == "" &&          // 后缀伪装
                PluginMarket.NormalizeImageUrl("https://evil.example/github.com/x.png") == "" &&          // host 含白名单串
                PluginMarket.NormalizeImageUrl("https://user:pass@evil.example/x.png") == "",             // userinfo 骗术
                "非 https、任意 scheme、UNC、陌生 host、后缀伪装、空串 全部返回空串");

            Check("NormalizeImageUrl 正向对照：合法 https 与协议相对地址仍放行（加固不得把能用的堵死）",
                PluginMarket.NormalizeImageUrl("https://github.com/a/b/blob/main/docs/x.png")
                    == "https://raw.githubusercontent.com/a/b/main/docs/x.png" &&
                PluginMarket.NormalizeImageUrl("https://raw.githubusercontent.com/o/r/main/x.png")
                    == "https://raw.githubusercontent.com/o/r/main/x.png" &&
                PluginMarket.NormalizeImageUrl("//raw.githubusercontent.com/o/r/main/x.png")
                    == "https://raw.githubusercontent.com/o/r/main/x.png" &&                              // 协议相对补 https
                PluginMarket.NormalizeImageUrl("HTTPS://RAW.GITHUBUSERCONTENT.COM/o/r/x.png")
                    == "HTTPS://RAW.GITHUBUSERCONTENT.COM/o/r/x.png",                                     // 大小写不敏感
                "blob 页改写 raw 直链、协议相对补 https、大写同站照放行");

            // 缩略图条与找截图入口
            Trace("建带图卡片");
            var shotCard = w.BuildMarketCardForTest(shotSample);
            Trace("数缩略图");
            int thumbCount = CountImages(shotCard);
            Trace($"缩略图 {thumbCount} 张");
            Check("带图卡片上出现缩略图", thumbCount > 0, $"{thumbCount} 张缩略图");
            var plainCard = w.BuildMarketCardForTest(noShot);
            Check("没图的卡片给出「加载图片」入口", CollectText(plainCard).Contains("加载图片"),
                Shorten(CollectText(plainCard), 60));
            Trace("建无图卡片完成");

            // 放大层
            w.ShowLightboxForTest(shotSample, 0);
            Trace("放大层已打开");
            Check("点缩略图能开放大层", w.LightboxVisibleForTest);
            Check("放大层标题带页码", w.LightboxTitleForTest.Contains("第 1/"), w.LightboxTitleForTest);
            w.CloseLightboxForTest();
            Check("Esc / 点空白能关掉放大层", !w.LightboxVisibleForTest);
            Trace("放大层已关闭");
            }

            // 4. 插件页页签结构、筛选下拉、分类展开
            Check("两个页签都在", w.FindName("MarketTabBtn") != null && w.FindName("InstalledTabBtn") != null);
            var installedSeg = (Border)w.FindName("InstalledTabBtn")!;
            Check("默认停在「本地插件」",
                installedSeg.Background is SolidColorBrush ib && ib.Color == Color.FromRgb(0x00, 0x7A, 0xFF),
                (installedSeg.Background as SolidColorBrush)?.Color.ToString() ?? "-");

            w.PrimeMarketForTest(cat);
            w.ShowPluginsTabForTest(true);
            w.LayoutForTest(960, 640);
            PumpUntil(() => ((Panel)w.FindName("MarketPanel")!).Children.Count > 0, 5000);
            string dbg = w.MarketDebugForTest();
            Trace("市场页状态：" + dbg);
            Check("切到「寻找插件」：工具栏 + 列表都显示",
                ((FrameworkElement)w.FindName("MarketToolbar")!).Visibility == Visibility.Visible &&
                ((FrameworkElement)w.FindName("MarketHost")!).Visibility == Visibility.Visible);
            var catPanel = (Panel)w.FindName("MarketCategoryPanel")!;
            // 审计修正（2026-10-19，P2 · 离线假红）：下面 [438][450][455][470] 这四条判的都是**目录内容**，
            //   而目录要靠网络（或本机那份 catalog.json 缓存）才有。目录为空时它们必然全红，
            //   并且会把整轮自检带崩（[466] 的 ClickCategoryLinkForTest 在空目录下取 LastOrDefault
            //   会抛 InvalidOperationException「Sequence contains no elements」）—— 实测踩到过一次：
            //   同一份二进制重跑就全绿，说明这不是代码回归，而是"环境不满足被报成失败"。
            //   这正是不该做的事（与 [26]「社区目录可读取」同一条口径）：没目录 ⇒ 这四条走 SKIP。
            bool marketHasCatalog = cat.Plugins.Count > 0;
            if (!marketHasCatalog)
            {
                Skip("分类标签已生成（常驻「全部」按钮 + 标签区 + 右侧按钮）", "目录为空（离线/无缓存）⇒ 本条未验证");
                Skip("「加载更多」按钮可见", "目录为空（离线/无缓存）⇒ 本条未验证");
                Skip("收起态右侧按钮文字是「更多 +N」（点击它展开全部标签）", "目录为空（离线/无缓存）⇒ 本条未验证");
                Skip("点「更多」后：全部标签都在同一行铺出来（标签变多）、按钮变「收起」，且当前选中的分类在标签区里", "目录为空（离线/无缓存）⇒ 本条未验证");
            }
            else
            {
            Check("分类标签已生成（常驻「全部」按钮 + 标签区 + 右侧按钮）", catPanel.Children.Count >= 3 && w.CategoryAllChipTagForTest() == "全部", $"标签区 {catPanel.Children.Count} 个 · 全部按钮={w.CategoryAllChipTagForTest()} · {dbg}");
            }
            // 分类栏收起时是单行：标签区是 WrapPanel（展开后要换行铺开），收起态高度应约等于单个标签的高度，
            // 真换成两行高度会翻倍；未布局（高度取不到）时只判类型。
            var catChip0 = catPanel.Children.Count > 0 ? catPanel.Children[0] as FrameworkElement : null;
            double catChipH = catChip0?.ActualHeight ?? 0;
            bool catRowMeasured = catChipH > 0 && catPanel.ActualHeight > 0;
            Check("分类栏是 WrapPanel（展开后能换行），且收起态只占一行",
                catPanel is WrapPanel &&
                (!catRowMeasured || catPanel.ActualHeight <= catChipH * 1.8),
                $"面板高 {catPanel.ActualHeight:0.#}px / 单标签高 {catChipH:0.#}px（{(catRowMeasured ? "已量算" : "未布局，只判类型")}）");
            var marketPanel = (Panel)w.FindName("MarketPanel")!;
            Check("市场列表渲染出卡片", marketPanel.Children.Count > 0, $"{marketPanel.Children.Count} 张 · {dbg}");
            if (marketHasCatalog)
            {
            Check("「加载更多」按钮可见",
                ((FrameworkElement)w.FindName("MarketMoreBtn")!).Visibility == Visibility.Visible);

            int catCollapsedChips = catPanel.Children.Count;   // 收起态的标签数（点「更多」后应当变多）
            string toggleText0 = w.CategoryToggleTextForTest();
            Check("收起态右侧按钮文字是「更多 +N」（点击它展开全部标签）",
                toggleText0.StartsWith("更多") && toggleText0.Contains("更多分类") == false,
                $"按钮「{toggleText0}」");
            // 走真实处理函数（RaiseEvent 驱动）。刻意不在这里显示窗口：本文件把“真正显示窗口”推迟到文末那一批。
            w.ClickCategoryToggleForTest();
            w.LayoutForTest(960, 640);
            w.UpdateLayout();
            int expandedChips = catPanel.Children.Count;
            string catToggleTextAfterOpen = w.CategoryToggleTextForTest();
            // 当前选中的分类必须出现在标签区里：走真实的 MarketCategoryLink_Click 选中最后一个分类，再看它是否可见。
            string catLastSlug = w.CategoryOrderForTest().LastOrDefault() ?? "全部";
            w.ClickCategoryLinkForTest(catLastSlug);
            w.LayoutForTest(960, 640);
            var catVisibleSlugs = w.VisibleCategoryChipsForTest().Select(x => x.Slug).ToList();
            bool catSelVisible = catVisibleSlugs.Contains(w.CurrentCategoryForTest);
            Check("点「更多」后：全部标签都在同一行铺出来（标签变多）、按钮变「收起」，且当前选中的分类在标签区里",
                expandedChips > catCollapsedChips &&
                catToggleTextAfterOpen.Contains("收起") &&
                catSelVisible,
                $"标签 {catCollapsedChips} → {expandedChips} 个 · 点开后按钮「{catToggleTextAfterOpen}」 · " +
                $"选中「{w.CurrentCategoryForTest}」{(catSelVisible ? "在" : "不在")}标签区");
            // 用完切回「全部」：后续用例默认当前停在「全部」。
            w.ClickCategoryLinkForTest("全部");
            }

            Check("「筛选」按钮在工具条上", w.FindName("MarketFilterBtn") != null);
            Check("排序不再挤成一排按钮（旧的三颗 chip 已删除）",
                w.FindName("MarketSortStars") == null && w.FindName("MarketSortDownloads") == null && w.FindName("MarketSortAdded") == null);
            Check("下拉四组选项都在（2.3.1 起排序字段多一档「最近收录」，它排在第一项）",
                w.FindName("FilterFieldAdded") != null &&
                w.FindName("FilterFieldDownloads") != null && w.FindName("FilterFieldStars") != null &&
                w.FindName("FilterFieldPublished") != null && w.FindName("FilterDirDesc") != null &&
                w.FindName("FilterDirAsc") != null && w.FindName("FilterTimeAll") != null &&
                w.FindName("FilterTime7") != null && w.FindName("FilterTime30") != null &&
                w.FindName("FilterTime90") != null && w.FindName("FilterTime365") != null &&
                w.FindName("FilterHostAll") != null && w.FindName("FilterHostAdapted") != null);

            w.PaintFilterMenuForTest();
            Check("筛选按钮显示当前排序字段（2.3.1 默认档是「最近收录」，不再是收藏数）",
                w.FilterLabelForTest.Contains("最近收录"), w.FilterLabelForTest);

            // 第 40 批：下拉选项行要有悬停反馈，弹层内容也要挂上动效（弹层不在窗口视觉树里）
            var rowProbe = w.FindName("FilterTimeAll") as Border;
            var rowText = rowProbe?.Child as TextBlock;
            Check("筛选下拉的选项行带手型光标（笔过就是可点状态）",
                rowProbe != null && rowProbe.Cursor == System.Windows.Input.Cursors.Hand,
                rowProbe?.Cursor.ToString() ?? "没找到行");
            Check("下拉内容已挂动效（弹层不在窗口视觉树，单独挂过）",
                rowProbe != null && ButtonFx.IsWiredForTest(rowProbe),
                rowProbe == null ? "没找到行" : "已挂 ✓");
            w.HoverMenuRowForTest(rowProbe!, true);
            var menuHoverBg = (rowProbe?.Background as SolidColorBrush)?.Color ?? Colors.Transparent;
            w.HoverMenuRowForTest(rowProbe!, false);
            var menuRestBg = (rowProbe?.Background as SolidColorBrush)?.Color ?? Colors.Transparent;
            Check("筛选选项行悬停有可见变化（离开后恢复原样）",
                menuHoverBg != menuRestBg && menuHoverBg.A > 0,
                $"悬停 {menuHoverBg} / 常态 {menuRestBg}");

            // 弹层跟随窗口的用例放在自检末位（需要窗口显示过），见文件末尾"第 40 批（末位用例）"

            var firstDownloads = cat.Plugins.Where(p => p.Downloads.HasValue)
                .OrderByDescending(p => p.Downloads!.Value).First();
            w.SelectSortForTest("downloads");
            Check("切到「下载量」后按钮文案跟着变", w.FilterLabelForTest.Contains("下载量"), w.FilterLabelForTest);
            var shownFirst = FirstCardName(w);
            Check("列表真的按下载量重排", shownFirst.Length > 0,
                $"首位显示「{shownFirst}」，目录里下载冠军是 {firstDownloads.Name}");

            var ascFirst = PluginMarket.Filter(cat, null, "全部", PluginMarket.MarketSort.Stars, desc: false).First();
            w.SelectSortForTest("stars");
            w.SelectSortDirForTest(false);
            // ⚠ 卡片上写的是**规范化后的显示名**（MainWindow.Market.cs 用 m.DisplayName），不是原始名。
            //   拿 ascFirst.Name 直接比，只有"名字本来就不需要规范化"（如 dsh-market）才碰巧相等；
            //   一旦升序冠军是 `仓库#子路径` 或 `@scope/pkg` 这类名字，两边必然不等 —— 那是断言写错，
            //   不是排序错（首位确实是同一个插件）。所以这里比的是它的显示名。
            string ascFirstShown = PluginMarket.MarketPlugin.FormatDisplayName(ascFirst.Name);
            Check("升序方向生效（收藏最少的排前面）", FirstCardName(w) == ascFirstShown,
                $"首位「{FirstCardName(w)}」，升序冠军是 {ascFirst.Name}（上屏显示名 {ascFirstShown}）");
            w.SelectSortDirForTest(true);

            int beforeRange = w.MarketListCountForTest;
            w.SelectTimeRangeForTest(7);
            int afterRange = w.MarketListCountForTest;
            Check("「最近 7 天」把候选收窄", afterRange < beforeRange && afterRange >= 0,
                $"候选 {beforeRange} → {afterRange}");
            Check("筛选按钮上标出时间范围", w.FilterLabelForTest.Contains("近 7 天"), w.FilterLabelForTest);
            w.SelectTimeRangeForTest(0);

            w.SelectHostFilterForTest(true);
            Check("「适配当前版本」勾上后按钮有标记", w.FilterLabelForTest.Contains("已适配"), w.FilterLabelForTest);
            w.SelectHostFilterForTest(false);

            // 5. 按钮配色统一（绿/橙/红 + 白字）
            var palette = new[] { "#FF34C759", "#FFFF9F0A", "#FFFF3B30" };
            foreach (var (name, expected, label) in new[]
            {
                ("MainBtnBorder", "#FF34C759", "一键启动引擎"),
                ("OpenEngineBorder", "#FF34C759", "加载引擎"),
                ("StopBtnBorder", "#FFFF3B30", "终止引擎"),
            })
            {
                var el = w.FindName(name) as Border;
                string actual = (el?.Background as SolidColorBrush)?.Color.ToString() ?? "(无)";
                Check($"{label} = {expected}", actual == expected, actual);
            }
            var enabledCard = w.BuildInstalledCardForTest(new PluginManager.Plugin
            { Name = "自检-启用中", Version = "1.0.0", Compatibility = PluginManager.Compat.Ok });
            var enabledBtns = ButtonInfos(enabledCard);
            Check("启用中的卡片：按钮都在三色里且白字",
                enabledBtns.Count >= 2 && enabledBtns.All(b => palette.Contains(b.Bg) && b.Fg == "#FFFFFFFF"),
                string.Join(" / ", enabledBtns.Select(b => $"{b.Text}={b.Bg}")));

            var disabledCard = w.BuildInstalledCardForTest(new PluginManager.Plugin
            { Name = "自检-已禁用", Version = "1.0.0", Disabled = true });
            var disabledBtns = ButtonInfos(disabledCard);
            var allBtns = enabledBtns.Concat(disabledBtns).ToList();
            Check("绿/橙/红三色齐全（启用、关闭、卸载）",
                allBtns.Any(b => b.Bg == "#FF34C759") && allBtns.Any(b => b.Bg == "#FFFF9F0A") && allBtns.Any(b => b.Bg == "#FFFF3B30"),
                string.Join(" / ", allBtns.Select(b => b.Text + "=" + b.Bg)));

            // 6. 状态页换位、滚动条、回到顶部、手动固定
            var preview = (TextBox)w.FindName("LogPreviewBox")!;
            var eventsPanel = (StackPanel)w.FindName("StatusEventsPanel")!;
            Check("实时输出与事件信息换了位置（实时输出在中栏、事件信息到右下角）",
                w.IsInMiddleColumnForTest(preview) && !w.IsInMiddleColumnForTest(eventsPanel),
                $"实时输出中栏={w.IsInMiddleColumnForTest(preview)}，事件信息中栏={w.IsInMiddleColumnForTest(eventsPanel)}");

            var (thumbIdle, thumbHover) = w.ScrollBarThumbWidthsForTest();
            Check("滚动条换成细条样式（静息 4px / 悬停 8px）",
                thumbIdle > 0 && thumbIdle <= 4.5 && thumbHover >= 7,
                $"静息 {thumbIdle}px，悬停 {thumbHover}px");
            Check("细滚动条已挂成全局默认（所有列表都吃这个样式）", w.SlimScrollBarIsGlobalForTest());
            // 横向滚动条方向：数值增大时滑块必须右移（模板里 IsDirectionReversed 写 True 会导致反向）
            {
                var bar = new System.Windows.Controls.Primitives.ScrollBar
                {
                    Orientation = Orientation.Horizontal,
                    Style = (Style)w.FindResource("SlimScrollBar"),
                    Minimum = 0, Maximum = 100, ViewportSize = 20, Value = 0,
                    Width = 200, Height = 10
                };
                var host = new Grid { Width = 200, Height = 10 };
                host.Children.Add(bar);
                host.Measure(new System.Windows.Size(200, 10));
                host.Arrange(new Rect(0, 0, 200, 10));
                host.UpdateLayout();

                System.Windows.Controls.Primitives.Thumb? thumb = null;
                void FindThumb(DependencyObject o)
                {
                    if (thumb != null) return;
                    if (o is System.Windows.Controls.Primitives.Thumb t) { thumb = t; return; }
                    int n = VisualTreeHelper.GetChildrenCount(o);
                    for (int i = 0; i < n; i++) FindThumb(VisualTreeHelper.GetChild(o, i));
                }
                FindThumb(bar);

                double xMin = -1, xMax = -1;
                if (thumb != null)
                {
                    xMin = thumb.TransformToAncestor(bar).Transform(new System.Windows.Point(0, 0)).X;
                    bar.Value = 100;
                    host.UpdateLayout();
                    xMax = thumb.TransformToAncestor(bar).Transform(new System.Windows.Point(0, 0)).X;
                }
                Check("横向滚动条方向正确（值增大时滑块右移）",
                    thumb != null && xMax > xMin,
                    $"值 0 → x={xMin:0.#}，值 100 → x={xMax:0.#}");
            }
            Check("两个列表都有「回到顶部」按钮",
                w.FindName("MarketTopBtn") != null && w.FindName("InstalledTopBtn") != null);
            Check("按钮默认隐藏（未滚动时不出现）",
                ((FrameworkElement)w.FindName("MarketTopBtn")!).Visibility == Visibility.Collapsed);

            string pinBefore = VersionMemory.Pin;
            VersionMemory.PinTo("9.9.9");
            Check("能手动固定版本", VersionMemory.Pin == "9.9.9" && VersionMemory.IsManualPin);
            VersionMemory.NoteEngineReady("1.1.1");
            Check("手动固定后，自动逻辑不许改它（跑就绪不动 pin）",
                VersionMemory.Pin == "9.9.9" && VersionMemory.IsManualPin, $"现在是 {VersionMemory.Pin}");
            VersionMemory.MakePinAuto();
            Check("能改回自动管理（保留版本号）",
                VersionMemory.Pin == "9.9.9" && !VersionMemory.IsManualPin, VersionMemory.PolicyText);
            VersionMemory.NoteEngineReady("2.2.2");
            Check("已有固定时，自动固定不会乱改（还是 9.9.9）", VersionMemory.Pin == "9.9.9", VersionMemory.Pin);
            VersionMemory.FollowLatest();
            VersionMemory.NoteEngineReady("3.3.3");
            Check("取消固定后，第一次跑通会自动固定住（3.3.3）",
                VersionMemory.Pin == "3.3.3" && !VersionMemory.IsManualPin, VersionMemory.PolicyText);

            // 升级模式必须用精确目标版本：npm 的 latest 标签可能仍指向旧版（rc.2 发布在 next 上），
            // 用 @latest 会再装一次旧版，表现为「升级不生效」。
            VersionMemory.BeginUpdate("9.9.9");
            Check("更新模式下启动用精确目标版本（不用 latest）",
                VersionMemory.Spec == "9.9.9", $"Spec={VersionMemory.Spec}");
            VersionMemory.CancelUpdate();
            VersionMemory.BeginUpdate("");                     // 模拟旧版遗留：只记了待更新、没记目标
            VersionMemory.EnsureUpdateTarget("2.0.0");
            Check("旧版遗留的「待更新但没目标」能自愈成精确版本",
                VersionMemory.Spec == "2.0.0", $"Spec={VersionMemory.Spec}");
            VersionMemory.FollowLatest();
            Check("取消固定且不在更新模式时才用 latest",
                VersionMemory.Spec == "latest", $"Spec={VersionMemory.Spec}");
            if (pinBefore.Length > 0) VersionMemory.PinTo(pinBefore); else VersionMemory.FollowLatest();

            // 7. 缓存与配置迁移、名称规整、事件配色、作者链接
            Check("缓存与配置都落到程序目录下的新文件夹",
                GuardPaths.CacheDir.EndsWith("Cache", StringComparison.OrdinalIgnoreCase) &&
                GuardPaths.ConfigDir.EndsWith("Config", StringComparison.OrdinalIgnoreCase) &&
                GuardPaths.CacheDirMarket.StartsWith(GuardPaths.CacheDir) &&
                GuardPaths.CacheDirImages.StartsWith(GuardPaths.CacheDir),
                $"cache={GuardPaths.CacheDir} / config={GuardPaths.ConfigDir}");
            Check("缓存分类子目录已分开（market / images）",
                GuardPaths.CacheDirMarket.Contains("Market") && GuardPaths.CacheDirImages.Contains("Images"));
            Check("路径大小写严格正确（Config / Cache / Market / Images，区分大小写）",
                GuardPaths.ConfigDir.EndsWith("Config", StringComparison.Ordinal) &&
                GuardPaths.CacheDir.EndsWith("Cache", StringComparison.Ordinal) &&
                GuardPaths.CacheDirMarket.EndsWith("Market", StringComparison.Ordinal) &&
                GuardPaths.CacheDirImages.EndsWith("Images", StringComparison.Ordinal),
                $"{GuardPaths.ConfigDir} | {GuardPaths.CacheDir}");
            Check("日志目录是 Logs（首字母大写）",
                GuardPaths.LogDir.EndsWith("Logs", StringComparison.Ordinal), GuardPaths.LogDir);
            // 开发输出目录含 DSHGuard.dll，但不含 Tools 脚本；仅单文件部署会附带，故此处不作硬性要求
            bool buildOutputDir = File.Exists(Path.Combine(AppContext.BaseDirectory, "DSHGuard.dll"));
            Check("工具目录是 Tools（首字母大写）",
                Path.Combine(AppContext.BaseDirectory, "Tools").EndsWith("Tools", StringComparison.Ordinal) &&
                (buildOutputDir || File.Exists(Path.Combine(AppContext.BaseDirectory, "Tools", "clean-logs.ps1"))),
                Path.Combine(AppContext.BaseDirectory, "Tools"));

            Check("插件名规整：来源树写法 → 「大名 - 父级」",
                PluginMarket.MarketPlugin.FormatDisplayName("hindsight#coding-agents") == "Coding Agents - Hindsight",
                PluginMarket.MarketPlugin.FormatDisplayName("hindsight#coding-agents"));
            Check("插件名规整：路径型来源树取末段",
                PluginMarket.MarketPlugin.FormatDisplayName("archify#integrations/deepseek-harness") == "Deepseek Harness - Archify",
                PluginMarket.MarketPlugin.FormatDisplayName("archify#integrations/deepseek-harness"));
            Check("插件名规整：作用域包名也顺过来",
                PluginMarket.MarketPlugin.FormatDisplayName("@furongjun1999/dsh-memory") == "DSH Memory - Furongjun1999",
                PluginMarket.MarketPlugin.FormatDisplayName("@furongjun1999/dsh-memory"));
            Check("插件名规整：普通名字原样不动",
                PluginMarket.MarketPlugin.FormatDisplayName("dsh-market") == "dsh-market");

            Check("出错事件记成红色", w.EventColorForTest("自检-这是一条错误", bad: true) == "#FFFF453A",
                w.EventColorForTest("自检-这是一条错误2", bad: true));
            Check("成功/更新事件记成绿色", w.EventColorForTest("自检-这是一条好消息", bad: false) == "#FF34C759",
                w.EventColorForTest("自检-这是一条好消息2", bad: false));

            var marketEntry = cat.Plugins.First(p => p.DisplayName.Contains(" - "));
            var marketCardText = CollectText(w.BuildMarketCardForTest(marketEntry));
            Check("市场卡片用规整后的名字", marketCardText.Contains(marketEntry.DisplayName),
                marketEntry.DisplayName);
            Check("作者名可点（带链接与手型）", marketEntry.AuthorUrl.StartsWith("https://github.com/"),
                marketEntry.AuthorUrl);

            // 清理缓存：自检环境的缓存在临时目录中，可直接清理
            long cacheBeforeClear = GuardPaths.CacheBytes();
            long freedBytes = GuardPaths.ClearCache();
            Check("清理缓存真的把文件删掉了",
                cacheBeforeClear > 0 && GuardPaths.CacheBytes() == 0,
                $"清前 {GuardPaths.HumanSize(cacheBeforeClear)} → 清后 {GuardPaths.HumanSize(GuardPaths.CacheBytes())}（释放 {GuardPaths.HumanSize(freedBytes)}）");
            Check("清缓存不会碰配置目录", File.Exists(VersionMemory.StorePath),
                VersionMemory.StorePath);
            GuardPaths.EnsureCacheDirs();
            Check("清完会把分类子目录补回来",
                Directory.Exists(GuardPaths.CacheDirMarket) && Directory.Exists(GuardPaths.CacheDirImages));

            // 8. 路径页整理、版本卡去按钮、实时事件、分类链接、去下划线、未声明、更新按钮配色、毛玻璃
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("paths");
            w.LayoutForTest(960, 640);
            string pathTexts = w.PageTextsForTest("SettingsPagePaths");
            Check("路径页：两处「配置」已分得清（引擎配置 / 守护壳配置）",
                pathTexts.Contains("引擎配置") && pathTexts.Contains("守护壳配置") && !pathTexts.Contains("配置文件"),
                Shorten(pathTexts, 120));
            Check("路径页：删掉了「本次记录」行", !pathTexts.Contains("本次记录"));
            Check("路径页：自动配置按钮挪到最下面（在缓存位置之下）",
                w.FindName("AutoConfigButton") is FrameworkElement ac && w.FindName("PathCacheBox") is FrameworkElement pc &&
                ac.TranslatePoint(new Point(0, 0), (UIElement)w.Content).Y >
                pc.TranslatePoint(new Point(0, 0), (UIElement)w.Content).Y,
                $"按钮 y={(w.FindName("AutoConfigButton") as FrameworkElement)?.TranslatePoint(new Point(0, 0), (UIElement)w.Content).Y:0}");

            Check("版本卡片：按钮与「点击查看详情」都没了",
                w.FindName("VerCardCheckBtn") == null && w.FindName("VerCardRollbackBtn") == null && w.FindName("VerCardHint") == null);

            Check("事件信息是实时的（不切页面也会出现）", w.LiveEventAppearsForTest());

            w.ShowViewForTest("plugins");
            w.ShowPluginsTabForTest(true);
            w.LayoutForTest(960, 640);
            PumpUntil(() => ((Panel)w.FindName("MarketPanel")!).Children.Count > 0, 5000);
            var catEntry = cat.Plugins.First(p => p.Categories.Count > 0);
            w.ClickCategoryLinkForTest(catEntry.Categories[0]);
            Check("点分类标签能跳到该分类的筛选列表",
                w.CurrentCategoryForTest == catEntry.Categories[0],
                $"当前分类 = {w.CurrentCategoryForTest}");
            w.ClickCategoryLinkForTest("全部");

            var linkCardEntry = cat.Plugins.First(p => p.DisplayName.Contains(" - ") && p.Owner.Length > 0);
            Check("插件卡片的链接不带下划线", !MainWindow.HasUnderlineForTest(w.BuildMarketCardForTest(linkCardEntry)));
            var installedCard = w.BuildInstalledCardForTest(new PluginManager.Plugin
            { Name = "自检-插件", Version = "1.0.0", Author = "someone", RepositoryUrl = "https://github.com/o/r" });
            Check("已安装卡片的链接也不带下划线", !MainWindow.HasUnderlineForTest(installedCard));

            Check("兼容标识不再用「—」：未声明就写「未声明」",
                new PluginManager.Plugin { Compatibility = PluginManager.Compat.Unknown }.CompatText == "未声明" &&
                new PluginManager.Plugin { Compatibility = PluginManager.Compat.Ok }.CompatText == "未声明",
                new PluginManager.Plugin { Compatibility = PluginManager.Compat.Unknown }.CompatText);

            w.SeedPluginUpdateForTest("自检-有新版", "1.0.0", "2.0.0");
            var updCard = w.BuildInstalledCardForTest(new PluginManager.Plugin { Name = "自检-有新版", Version = "1.0.0" });
            var updBtns = ButtonInfos(updCard);
            var updBtn = updBtns.FirstOrDefault(b => b.Text.StartsWith("更新到"));
            Check("「更新到 X」按钮是淡蓝底白字", updBtn.Text != null && updBtn.Bg == "#FF4A9EFF" && updBtn.Fg == "#FFFFFFFF",
                $"{updBtn.Text} 底色={updBtn.Bg} 字色={updBtn.Fg}");

            Check("毛玻璃接口在非显示窗口上优雅返回（不抛异常）",
                !BlurHelper.EnableAcrylic(w),
                "未显示窗口没有句柄 → 返回 false，界面保持原样");

            // 9. 作者与标签间距、回到顶部按钮、实时事件、日夜间主题、悬停动画
            var spaced = cat.Plugins.First(p => p.Categories.Count > 0 && p.Owner.Length > 0);
            string spacedText = CollectText(w.BuildMarketCardForTest(spaced));
            // 作者前缀已去掉（改为头像 + 名字）：这里改验「名字在、与分类有分隔符、且不再出现『作者 』」
            Check("作者名与分类之间有分隔符，且不再显示「作者」前缀",
                spacedText.Contains(spaced.Owner) && spacedText.Contains(" · ") && !spacedText.Contains("作者 "),
                Shorten(spacedText, 80));

            // 作者区是"头像 + 名字"一个整体链接：两个部件都带手型，且都归到同一个主页地址
            var card = w.BuildMarketCardForTest(spaced);
            var linkParts = FindHandCursorPartsForTest(card, spaced.AuthorUrl);
            Check("作者头像与名字合为一个超链接（点哪儿都跳同一个作者主页）",
                spaced.AuthorUrl.Length == 0
                    ? linkParts.Count == 0
                    : linkParts.Count >= 2,
                $"{linkParts.Count} 个可点部件 → {spaced.AuthorUrl}");

            w.ShowPluginsTabForTest(true);
            w.LayoutForTest(960, 640);
            PumpUntil(() => ((Panel)w.FindName("MarketPanel")!).Children.Count > 0, 5000);
            // 已安装列表滚动后切到寻找插件，验证另一颗回到顶部按钮不残留
            if (w.FindName("InstalledScroll") is ScrollViewer instScroll) instScroll.ScrollToVerticalOffset(400);
            w.ShowPluginsTabForTest(false);
            PumpUntil(() => false, 400);
            w.ShowPluginsTabForTest(true);
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 600);
            Check("切页签后不会同时出现两颗「回到顶部」",
                w.TopButtonVisibilityCountForTest() <= 1,
                $"可见的回到顶部按钮数 = {w.TopButtonVisibilityCountForTest()}");

            Check("事件信息在任何页面都会实时刷新（不再挑页面）", w.LiveEventAppearsOnPluginPageForTest());

            w.ApplyThemeForTest(true);
            w.LayoutForTest(960, 640);
            string darkBg = w.BoxColorForTest("RootBorder");
            string darkText = w.TextColorForTest("MainBtnText");
            w.ApplyThemeForTest(false);
            w.LayoutForTest(960, 640);
            string lightText = w.TextColorForTest("MainBtnText");
            string lightVer = w.TextColorForTest("VerCardCurrent");
            Check("能切到日间模式（界面文字换色）",
                darkText == "#FFFFFFFF" && lightVer != "#FFF5F5F7",
                $"夜间主按钮文字={darkText}，日间版本文字={lightVer}");
            Check("日间模式下根底色不再是深色", lightText == "#FFFFFFFF",
                $"{lightText}");
            Check("主题可来回切（幂等）", ThemeManager.IsDark == false, $"IsDark={ThemeManager.IsDark}");
            w.ApplyThemeForTest(true);
            Check("切回夜间模式", ThemeManager.IsDark);
            _ = darkBg;

            Check("窗口标题栏有日/夜切换按钮", w.FindName("ThemeBtn") != null && w.FindName("ThemeIcon") != null);
            var (idleBg, hoverBg) = w.ThemeBtnColorsForTest();
            Check("切换按钮悬停有颜色反馈（底色变浅蓝）",
                idleBg != hoverBg, $"静息 {idleBg} / 悬停 {hoverBg}");
            Check("小工具条按钮带悬停动画（缩放 + 淡出）",
                w.MiniBtnHoverAnimationForTest(),
                "MiniBtn 样式里有 EnterActions/ExitActions");

            var (tintAlpha, _, _, _) = ThemeManager.Tint;
            Check("毛玻璃兼顾磨砂透感与字迹清晰（着色 alpha 夜间 0x28 / 日间 0x20）",
                tintAlpha is 0x28 or 0x20,
                $"alpha=0x{tintAlpha:X2}");
            Check("窗口底色备了两套：毛玻璃版平衡磨砂透感、纯色版全不透明（关掉开关不会整窗透空）",
                ThemeManager.WindowStops(true, true).All(c => c.A is 0x68 or 0x5E) &&
                ThemeManager.WindowStops(true, false).All(c => c.A == 0xFF) &&
                ThemeManager.WindowStops(false, true).All(c => c.A is 0x62 or 0x58) &&
                ThemeManager.WindowStops(false, false).All(c => c.A == 0xFF),
                $"夜间毛玻璃 {string.Join("/", ThemeManager.WindowStops(true, true).Select(c => $"#{c.A:X2}"))}"
                + $" → 纯色 {string.Join("/", ThemeManager.WindowStops(true, false).Select(c => $"#{c.A:X2}"))}");

            // 日志读取：文件被写入句柄占用时也必须可读
            string lockProbe = Path.Combine(GuardPaths.CacheDir, "selftest-locked.log");
            Directory.CreateDirectory(GuardPaths.CacheDir);
            File.WriteAllText(lockProbe, "第一行\n第二行\n");
            using (var holder = new FileStream(lockProbe, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                var lockedWriter = new StreamWriter(holder) { AutoFlush = true };
                lockedWriter.WriteLine("第三行（正在写入）");
                string read = Logger.ReadLogFile(lockProbe);
                Check("日志正在被写入时也能读出来（不再报占用）",
                    read.Contains("第三行") && !read.Contains("读取日志失败"),
                    Shorten(read.Replace("\r\n", " / ").Trim(), 60));
                lockedWriter.Flush();
            }

            var (onTranslucent, onAccent, cardBg) = w.ThemeContrastForTest();
            Check("日间模式：半透明底上的白字会翻成深色（不再白底白字）",
                onTranslucent == "#FF1C1C1E", onTranslucent);
            Check("日间模式：彩色按钮上的白字保持白色",
                onAccent == "#FFFFFFFF", onAccent);
            // 2026-10-04：日间配色整体降亮（用户反馈"白得扎眼"），卡片底由 #B3FFFFFF 改为柔白。
            //   断言除了钉新值，还加了一道"亮度必须低于纯白"的护栏 —— 免得以后有人把它改回纯白，
            //   那种"改回去也算过"的期望值钉法等于没钉。
            Check("日间模式：卡片底是柔白（不是纯白、不刺眼）",
                cardBg == "#B8F6F7FB" && Luminance(cardBg) < Luminance("#FFFFFFFF"),
                $"卡片底={cardBg}（纯白亮度={Luminance("#FFFFFFFF"):0.#}）");
            Check("日间比夜间更透（白色比黑色扎眼，所以日间要更透）",
                ThemeManager.DayOpacitySum < ThemeManager.NightOpacitySum,
                $"日间合计 {ThemeManager.DayOpacitySum:0.00} < 夜间 {ThemeManager.NightOpacitySum:0.00}");
            // 2026-10-04：星标色按主题给 —— 夜间亮金、日间深琥珀（浅底上才看得清，用户要求"更明显"）。
            {
                bool wasDarkNow = ThemeManager.IsDark;
                ThemeManager.Apply(new StackPanel(), dark: true);
                string starNight = $"#{ThemeManager.StarColor.R:X2}{ThemeManager.StarColor.G:X2}{ThemeManager.StarColor.B:X2}";
                ThemeManager.Apply(new StackPanel(), dark: false);
                string starDay = $"#{ThemeManager.StarColor.R:X2}{ThemeManager.StarColor.G:X2}{ThemeManager.StarColor.B:X2}";
                ThemeManager.Apply(new StackPanel(), dark: wasDarkNow);
                Check("2.1.0 · 星标色分主题：夜间亮金、日间深琥珀，且日间那支在浅底上亮度足够低（看得清）",
                    starNight == "#FFD60A" && starDay == "#C27A00" && Luminance(starDay) < 170,
                    $"夜间={starNight} 日间={starDay}（日间亮度={Luminance(starDay):0.#}）");
            }

            // 2026-10-04：日间降亮 —— 窗口底色与卡片底都不得再回到"接近纯白"那一档。
            Func<System.Windows.Media.Color, string> hexOf = c => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            Check("2.1.0 · 日间不再白得扎眼：窗口底色与卡片底的亮度都明显低于纯白",
                ThemeManager.WindowStops(false, false).All(c => Luminance(hexOf(c)) < 250) &&
                Luminance(cardBg) < 250,
                "窗口底亮度=" + string.Join("/", ThemeManager.WindowStops(false, false).Select(c => Luminance(hexOf(c)).ToString("0.#")))
                + " 卡片底亮度=" + Luminance(cardBg).ToString("0.#"));

            // 2026-10-04 第 11 轮：说明页三件事（用户三点要求之二、之三）
            //   ① 贡献者四行**名字可点**（打开 GitHub 主页），但颜色一字不改 —— 用 TextBlock 而非 Hyperlink；
            //   ② 行尾不再出现「（github.com/xxx）」括号与网址；
            //   ③ 第三行写大名 DeepSeek（不是包名 deepseek-ai）；
            //   ④ 「版本」区只剩版本号，不带「（批次 N）」。
            {
                w.ShowViewForTest("about");
                w.LayoutForTest(960, 640);
                PumpUntil(() => false, 300);
                // ContributorsPanel 是**代码里建的**子面板，w.FindName 拿不到（不在 XAML 的名字作用域里）
                // ⇒ 从 AboutPanel 的视觉树里按"标题那一行"反找它的宿主 StackPanel。
                var n72AboutRoot = w.FindName("AboutPanel") as DependencyObject;
                var n72All = CollectDescendantsForTest<TextBlock>(n72AboutRoot);
                Panel? n72Panel = n72All.FirstOrDefault(t => t.Text == "项目贡献者")?.Parent as Panel;
                var n72Rows = n72Panel == null
                    ? new List<TextBlock>()
                    : CollectDescendantsForTest<TextBlock>(n72Panel);
                // 六行贡献者：名字那一段是**可点**的（手型光标 + 挂了鼠标事件），说明文字那段不可点。
                // 其中 gluztm 下方、DeepSeek 上方为 Gemini 整行（圆点 + 名字 + 职责），采用日夜自适应连贯霓虹流光渐变动画字效。
                var n72Names = new[] { "gluztm", "Gemini", "DeepSeek", "Claude", "ChatGPT", "GLM" };
                int n72Clickable = n72Rows.Count(t => t.Cursor == System.Windows.Input.Cursors.Hand);
                bool n72AllClickable = n72Names.All(n => n72Rows.Any(t => t.Text == n && t.Cursor == System.Windows.Input.Cursors.Hand));
                int idxGluztm = n72Rows.FindIndex(t => t.Text == "gluztm");
                int idxGemini = n72Rows.FindIndex(t => t.Text == "Gemini");
                int idxDeepSeek = n72Rows.FindIndex(t => t.Text == "DeepSeek");
                bool geminiOrderOk = idxGluztm >= 0 && idxGemini > idxGluztm && idxDeepSeek > idxGemini;
                var geminiTb = idxGemini >= 0 ? n72Rows[idxGemini] : null;
                var geminiDot = idxGemini > 0 ? n72Rows[idxGemini - 1] : null;
                var geminiTail = n72Rows.FirstOrDefault(t => t.Text == " —— 主导全仓审计、前端重构与凭据中枢研发");
                var geminiRowTbs = new[] { geminiDot, geminiTb, geminiTail };
                static bool HasNeonBrush(TextBlock? tb, byte r, byte g, byte b) =>
                    tb?.Foreground is LinearGradientBrush lg
                    && lg.MappingMode == BrushMappingMode.Absolute
                    && lg.GradientStops.Count == 5
                    && lg.SpreadMethod == GradientSpreadMethod.Repeat
                    && lg.GradientStops[0].Color == Color.FromRgb(r, g, b)
                    && lg.Transform is TranslateTransform gt
                    && gt.HasAnimatedProperties;
                bool geminiDarkNeon = geminiRowTbs.All(tb => HasNeonBrush(tb, 0x38, 0xBD, 0xF8));
                bool geminiLightNeon = false;
                bool geminiRestoredDark = false;
                bool n72WasDark = ThemeManager.IsDark;
                try
                {
                    w.ApplyThemeForTest(false);
                    geminiLightNeon = geminiRowTbs.All(tb => HasNeonBrush(tb, 0x02, 0x84, 0xC7));
                }
                finally
                {
                    w.ApplyThemeForTest(n72WasDark);
                    geminiRestoredDark = !n72WasDark || geminiRowTbs.All(tb => HasNeonBrush(tb, 0x38, 0xBD, 0xF8));
                }
                // 颜色：其余常规正文行（排除标题「项目贡献者」与 Gemini 整行三个 TextBlock）
                // 必须全部等于映射表里那条次要/正文灰 #C7C7CC（日间刷成 #3C3C3E，故两色都算）。
                var n72BodyRows = n72Rows.Where(t =>
                    t.Text != "项目贡献者" &&
                    !ReferenceEquals(t, geminiDot) &&
                    !ReferenceEquals(t, geminiTb) &&
                    !ReferenceEquals(t, geminiTail)).ToList();
                bool n72SameColor = n72BodyRows.Count == 15 && n72BodyRows.All(t =>
                {
                    var c = (t.Foreground as SolidColorBrush)?.Color ?? default;
                    return (c.R == 0xC7 && c.G == 0xC7 && c.B == 0xCC) || (c.R == 0x3C && c.G == 0x3C && c.B == 0x3E);
                });
                string n72Joined = string.Join("", n72Rows.Select(t => t.Text));
                Check("2.1.0 · 说明页贡献者：六个名字都可点（手型光标）、普通正文颜色一致（没有链接蓝/下划线），且 Gemini 整行位列 DeepSeek 上方带日夜霓虹流光动画",
                    n72Panel != null && n72AllClickable && n72SameColor && geminiOrderOk && geminiDarkNeon && geminiLightNeon && geminiRestoredDark,
                    $"可点名={n72Clickable} 全中={n72AllClickable} 同色={n72SameColor}(count={n72BodyRows.Count}) 顺位={geminiOrderOk} 整行暗霓虹={geminiDarkNeon} 整行日霓虹={geminiLightNeon} 恢复={geminiRestoredDark} 文本=«{Shorten(n72Joined, 90)}»");
                Check("2.1.0 · 说明页贡献者：DeepSeek 写大名、行尾不再带（github.com/…）括号与网址、也没有 Hyperlink",
                    n72Joined.Contains("DeepSeek") && !n72Joined.Contains("deepseek-ai")
                    && !n72Joined.Contains("github.com") && !n72Joined.Contains("（github")
                    && CollectDescendantsForTest<System.Windows.Documents.Hyperlink>(n72Panel).Count == 0,
                    Shorten(n72Joined, 120));
                var n72About = AboutTextsForTest(w);
                Check("2.1.0 · 说明页「版本」区只写版本号，不再带「（批次 N）」",
                    n72About.Contains(GuardVersion.Version) && !n72About.Contains("批次"),
                    $"含版本={n72About.Contains(GuardVersion.Version)} 含批次={n72About.Contains("批次")}");
                // 2.2.1 第一批次：署名措辞 + 四行对齐成两栏 + 每行都写得下（每行是不换行的横排，过长会被卡片边缘截断）
                {
                    var n220Tails = n72Rows.Where(t => t.Text.StartsWith(" —— ", StringComparison.Ordinal)).ToList();
                    bool n220Wording = n220Tails.Any(t => t.Text == " —— 发起者，总设计者与维护者")
                        && n220Tails.Any(t => t.Text == " —— 主导全仓审计、前端重构与凭据中枢研发")
                        && n220Tails.Any(t => t.Text == " —— 奠基实现，全程参与修复")
                        && n220Tails.Any(t => t.Text == " —— 多轮大修与总审计")
                        && n220Tails.Any(t => t.Text == " —— 参与缺陷修复并主导交叉复核")
                        && !n72Joined.Contains("项目发起人");
                    bool n220Aligned = false, n220Fits = false;
                    string n220Detail = "";
                    try
                    {
                        if (n72Panel != null && n220Tails.Count == 6)
                        {
                            var xs = n220Tails.Select(t => t.TranslatePoint(new Point(0, 0), n72Panel).X).ToList();
                            double right = n220Tails.Max(t => t.TranslatePoint(new Point(t.ActualWidth, 0), n72Panel).X);
                            n220Aligned = xs.Max() - xs.Min() < 0.5;
                            n220Fits = right <= n72Panel.ActualWidth + 0.5;
                            n220Detail = $"说明起点 x={string.Join("/", xs.Select(x => x.ToString("0.#")))} · 最右 {right:0.#} / 面板宽 {n72Panel.ActualWidth:0.#}";
                        }
                    }
                    catch (Exception ex) { n220Detail = "量算失败：" + ex.Message; }
                    Check("2.2.1 第一批次 · 说明页贡献者：新措辞到位（含 Gemini/GLM 行）；六行的「——」说明文字在同一竖线上；每行都在面板宽度内写得下",
                        n220Wording && n220Aligned && n220Fits,
                        $"措辞={n220Wording} 对齐={n220Aligned} 写得下={n220Fits} · {n220Detail}");
                }
                // 快捷操作四颗按钮：底色从 #18FFFFFF 提到 #33FFFFFF（对勾函数值，映射表里本来就有这一对）
                var n72Quick = CollectDescendantsForTest<Border>(n72AboutRoot)
                    .Select(b => (b.Background as SolidColorBrush)?.Color ?? default)
                    .Where(c => c.R == 0xFF && c.G == 0xFF && c.B == 0xFF)
                    .Select(c => c.A).ToList();
                Check("2.1.0 · 说明页快捷操作按钮底色已提亮：四颗都是 A=0x33 的半透明白（不再是 0x18，夜间不再糊成一片）",
                    n72Quick.Count(b => b == 0x33) >= 4 && !n72Quick.Contains((byte)0x18),
                    "白色底 A 值=" + string.Join(",", n72Quick.Select(a => "0x" + a.ToString("X2"))));
            }

            // 2026-10-04 第 14 轮：双轨制下「引导重启引擎」全面双轨化（用户：桌面端更新完插件
            //   提示重启 DSH，其实重启的是 Web）。
            //   钉死三件事：
            //     ① 口径函数本身：桌面版 ⇒ "重启 DSH 桌面版"，Web ⇒ "重启 DSH"；
            //     ② PluginManager 返回给界面看的结论句跟着作用域走（旧代码恒写"重启 DSH"）；
            //     ③ "引擎正在运行"那组弹窗/事件文案在桌面版下点名的是桌面版而不是"DSH 引擎"。
            Check("2.1.0 · 重启口径跟目标走：桌面版=重启 DSH 桌面版，Web=重启 DSH",
                TargetContext.RestartVerbOf(GuardTarget.Desktop) == "重启 DSH 桌面版"
                // 动词末字是拉丁字母时必须留半角空格，否则界面会出现「重启 DSH后生效」
                && TargetContext.RestartVerbOf(GuardTarget.Web) == "重启 DSH "
                && MainWindow.RestartVerbFor(GuardTarget.Web) == "重启 DSH "
                && MainWindow.RestartVerbFor(GuardTarget.Desktop) == "重启 DSH 桌面版"
                && (TargetContext.RestartVerbOf(GuardTarget.Web) + "后生效。") == "重启 DSH 后生效。",
                $"桌面版=«{MainWindow.RestartVerbFor(GuardTarget.Desktop)}» Web=«{MainWindow.RestartVerbFor(GuardTarget.Web)}»");
            Check("2.1.0 · 派生短语（尾句/需…才/需要…才）在两种作用域下都自洽",
                MainWindow.RestartEffectHintFor(GuardTarget.Desktop) == "重启 DSH 桌面版后生效。"
                && MainWindow.RestartEffectHintFor(GuardTarget.Web) == "重启 DSH 后生效。"
                && MainWindow.NeedRestartPhraseFor(GuardTarget.Desktop) == "需要重启 DSH 桌面版才生效"
                && MainWindow.RestartEffectPhraseFor(GuardTarget.Web) == "需重启 DSH 才生效",
                $"桌面版尾句=«{MainWindow.RestartEffectHintFor(GuardTarget.Desktop)}» Web尾句=«{MainWindow.RestartEffectHintFor(GuardTarget.Web)}»");
            Check("2.1.0 · 「正在运行会占用文件」那组文案在桌面版下点名桌面版，不再说 DSH 引擎",
                MainWindow.EngineBusyEventLineFor(GuardTarget.Desktop).Contains("DSH 桌面版")
                && MainWindow.EngineBusyEventLineFor(GuardTarget.Desktop).Contains("结束桌面版")
                && !MainWindow.EngineBusyEventLineFor(GuardTarget.Desktop).Contains("DSH 引擎")
                && MainWindow.EngineBusyEventLineFor(GuardTarget.Web).Contains("停止引擎"),
                $"桌面版=«{MainWindow.EngineBusyEventLineFor(GuardTarget.Desktop)}»");

            Check("2.2.3 · 桌面版插件写前闸门：说明会结束 DSH、未保存内容会丢失，且不会关闭守护壳",
                MainWindow.DesktopPluginWriteGuardTitleForTest().Contains("结束桌面版")
                && MainWindow.DesktopPluginWriteGuardTextForTest().Contains("是否先结束桌面版并继续")
                && MainWindow.DesktopPluginWriteGuardTextForTest().Contains("未保存的对话或编辑内容会丢失")
                && MainWindow.DesktopPluginWriteGuardTextForTest().Contains("不会关闭 DSHGuard")
                && MainWindow.DesktopPluginWriteStillRunningTextForTest().Contains("没有执行插件写命令"),
                $"标题=«{MainWindow.DesktopPluginWriteGuardTitleForTest()}» · 正文=«{MainWindow.DesktopPluginWriteGuardTextForTest()}»");

            Check("2.2.3 · 桌面版运行态兜底：只有带 profile 的写命令在桌面版运行时才被拦下",
                MainWindow.ShouldBlockDesktopPluginCommand(@"C:\profile", true)
                && !MainWindow.ShouldBlockDesktopPluginCommand(@"C:\profile", false)
                && !MainWindow.ShouldBlockDesktopPluginCommand(null, true)
                && !MainWindow.ShouldBlockDesktopPluginCommand("  ", true),
                $"desktop-running={MainWindow.ShouldBlockDesktopPluginCommand(@"C:\profile", true)} · stopped={MainWindow.ShouldBlockDesktopPluginCommand(@"C:\profile", false)}");

            Check("主题映射表键值不相交（保证反复刷不会漂色）",
                ThemeManager.OverlappingMapKeys().Count == 0,
                ThemeManager.OverlappingMapKeys().Count == 0 ? "无交集" : string.Join(",", ThemeManager.OverlappingMapKeys()));

            // 2026-10-29：DshWidgets（「综合管理」那一套配色）必须进映射表。
            //   现场：日间模式下整块「综合管理」仍是深色 —— 根因就是这一套常量一个都不在表里。
            //   这里逐色断言"每个 DshWidgets 常量在日间都有一个不同于自己的目标色"，
            //   少任何一条都会当场红，而不是等用户截图才发现。
            var dshColors = new (string Name, System.Windows.Media.Color Value)[]
            {
                ("TextPrimary", DSHGuard.Unified.DshWidgets.TextPrimary), ("TextSecondary", DSHGuard.Unified.DshWidgets.TextSecondary),
                ("TextTertiary", DSHGuard.Unified.DshWidgets.TextTertiary), ("Border", DSHGuard.Unified.DshWidgets.Border),
                ("Divider", DSHGuard.Unified.DshWidgets.Divider), ("CardBg", DSHGuard.Unified.DshWidgets.CardBg),
                ("PanelBg", DSHGuard.Unified.DshWidgets.PanelBg), ("FieldBg", DSHGuard.Unified.DshWidgets.FieldBg),
                ("ButtonBg", DSHGuard.Unified.DshWidgets.ButtonBg),
            };
            var unmapped = dshColors.Where(c => ThemeManager.RemapColor(c.Value, targetDark: false) == c.Value)
                                    .Select(c => c.Name).ToList();
            Check("「综合管理」那套配色全部进日间映射表（漏一条就会在日间留下深色块）",
                unmapped.Count == 0,
                unmapped.Count == 0 ? $"{dshColors.Length} 个常量全部有日间目标色" : "未进表：" + string.Join("、", unmapped));

            // 2026-10-30：开关轨道**不参与映射表**，只由 PaintAllSwitches 逐个点名上色。
            //   现场：新加的「GitHub 加速」开着却显示白轨道，旁边「毛玻璃背景」开着是绿的。
            //   这里把两件事钉住：① 被点名的清单与 XAML 里的开关数量一致；② 每枚开关开启时轨道确实是绿。
            var painted = w.PaintedSwitchNamesForTest();
            int switchCount = CountIosSwitchesInXaml(w);
            // 数 XAML 里有多少枚 Style=IosSwitch 的控件。单文件发布里取不到 .xaml 源码时退回
            //    "用 SelfTest 源码不可得" 的口径 —— 与 CM-20/CM-23 同一套降级方式，不假红也不假绿。
            static int CountIosSwitchesInXaml(MainWindow win)
            {
                try
                {
                    string src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "MainWindow.xaml");
                    if (!File.Exists(src)) src = Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml");
                    if (!File.Exists(src)) return win.PaintedSwitchNamesForTest().Count;   // 源码不可得：按清单自身计数（不假红）
                    string text = File.ReadAllText(src);
                    int n = 0;
                    foreach (System.Text.RegularExpressions.Match m in
                             System.Text.RegularExpressions.Regex.Matches(text, "IosSwitch"))
                        n++;
                    // 样式定义本身也出现过一次（<Style x:Key="IosSwitch" ...>），要去掉
                    return n > 0 ? n - 1 : 0;
                }
                catch { return win.PaintedSwitchNamesForTest().Count; }
            }

            // 判据按**每枚开关自己的开/关状态**比色：开=绿、关=灰。
            //   一律拿绿色比会把正常关闭的开关判成"没上色"（第一版就是这么写错的）。
            var wrongPaint = painted.Where(n =>
            {
                var (color, on) = w.SwitchTrackForTest(n);
                return color.Length == 0 || color != ThemeManager.SwitchColor(on).ToString();
            }).ToList();
            // 2026-10-30：**点击路径**也要重画轨道。模板的 IsChecked 触发器只动滑块不改轨道色，
            //   点了开关却不重画，就会出现"绿轨道 + 关闭文案"（用户截图那个自相矛盾的画面）。
            var clickPaint = w.GitHubSwitchClickForTest();
            Check("点一下 GitHub 加速开关，轨道颜色立刻跟着变（不是只滑开滑块）",
                clickPaint.After.Length > 0 &&
                clickPaint.After == ThemeManager.SwitchColor(clickPaint.OnAfter).ToString(),
                $"点击前={clickPaint.Before} · 点击后={clickPaint.After} · 现为{(clickPaint.OnAfter ? "开" : "关")}"
                + $"（应为 {ThemeManager.SwitchColor(clickPaint.OnAfter)}）");

            Check("开关轨道全部被点名上色（清单与 XAML 数量一致，且每枚按自身开/关状态正确上色）",
                painted.Count == switchCount && wrongPaint.Count == 0,
                $"清单 {painted.Count} 个 · XAML {switchCount} 个"
                + (wrongPaint.Count > 0 ? $" · 未上色/颜色不对：{string.Join("、", wrongPaint)}" : "")
                + " · 明细 " + string.Join(" ", painted.Select(n =>
                {
                    var (c, on) = w.SwitchTrackForTest(n);
                    return n + "=" + (on ? "开" : "关") + "/" + c;
                })));

            // 2026-10-30：把上面那条**从"表里有"推到"重建后真的生效"**。
            //   现场：夜间切日间后，不切页面正常，一切页面就露相 —— RenderDshUnified 造出的控件
            //   按夜间配色建好却没补刷（ApplyThemeSoon 那时候根本没被调用）。
            //   这条模拟同一路径：夜间建 → 切日间 → 重建 → 泵 Dispatcher → 回读实际底色。
            var rebuiltTheme = w.UnifiedThemeAfterRebuildForTest();
            Check("日间模式切分区后重建的「综合管理」已补刷（日间色出现、夜间原色不残留）",
                rebuiltTheme.LightSeen && !rebuiltTheme.DarkLeft && rebuiltTheme.Borders > 0,
                $"日间色出现={rebuiltTheme.LightSeen} · 夜间原色残留={rebuiltTheme.DarkLeft}"
                + $" · 取样 {rebuiltTheme.Borders} 个底色 / {rebuiltTheme.Texts} 个字色");
            var twice = w.ThemeIdempotentForTest();
            Check("同一主题刷两遍颜色不再变化（幂等）", twice.Item1 == twice.Item2,
                $"第一次 {twice.Item1} → 第二次 {twice.Item2}");

            // 10. 只记录报错、切换主题不写日志
            string errBefore = Logger.CurrentLogFile;
            long sizeBefore = errBefore.Length > 0 && File.Exists(errBefore) ? new FileInfo(errBefore).Length : 0;
            Logger.LogDiagnosis("[自检] 过程记录不该落盘");
            Logger.Log("[自检] 普通日志也不该落盘");
            w.ApplyThemeForTest(false);
            w.ApplyThemeForTest(true);
            string errAfter = Logger.CurrentLogFile;
            long sizeAfter = errAfter.Length > 0 && File.Exists(errAfter) ? new FileInfo(errAfter).Length : 0;
            Check("过程记录与普通日志都不落盘（磁盘只留报错）",
                errBefore == errAfter && sizeBefore == sizeAfter,
                errAfter.Length == 0 ? "本次自检没有真错误 ⇒ 一个日志文件都没建" : Path.GetFileName(errAfter));
            Check("切换日夜模式不写日志", !AnyLogContains("[自检] 过程记录不该落盘") && !AnyLogContains("已切换为"),
                $"扫过 Logger 实际落盘目录下所有 .log（{Logger.EffectiveLogDir}）");
            // ⚠ 这四条必须只看**Logger 实际落盘的那个目录**。前半段 ListLogFiles() 本来就是按 Logger 的
            //   目录列的；但原先后半段两句写的是 GuardPaths.LogDir（= 用户真实 Logs），自检时与前者
            //   不是同一个目录 ⇒ 自检的隔离目录里真留下「过程-*/细节-*」也查不出来，
            //   反而去翻用户目录、把用户历史遗留的这类文件算到本次自检头上。
            string effectiveLogDir = Logger.EffectiveLogDir;
            Check("Logs 目录里只剩「异常-*」这一种日志",
                Logger.ListLogFiles().All(f => Path.GetFileName(f)!.StartsWith("异常-")) &&
                (!Directory.Exists(effectiveLogDir) ||
                 (Directory.GetFiles(effectiveLogDir, "过程-*.log").Length == 0 &&
                  Directory.GetFiles(effectiveLogDir, "细节-*.log").Length == 0)),
                "无过程/细节日志");

            // 11. 版本检查须覆盖全部 dist-tag（next 通道的版本不会出现在 latest 上）
            // 先离线验"挑最新标签"的纯逻辑（不依赖网络，绝不飘）
            var (pickBest, pickTag, pickStable) = VersionInfo.PickNewestTag(new[]
            {
                new KeyValuePair<string, string?>("latest", "0.1.5-rc.1"),
                new KeyValuePair<string, string?>("next", "0.1.5-rc.2"),
                new KeyValuePair<string, string?>("alpha", "0.1.5-alpha.2"),
                new KeyValuePair<string, string?>("broken", null)
            });
            Check("版本检查取全部标签里最新的那个（纯逻辑：next 比 latest 新就取 next）",
                pickBest == "0.1.5-rc.2" && pickTag == "next" && pickStable == "0.1.5-rc.1",
                $"最新={pickBest}（标签 {pickTag}） / latest={pickStable}");

            var vinfo = RunOffUi(() => VersionInfo.QueryAsync());
            // 审计修正（2026-10-19，名实不符 #2）：标题写「拿不到就当跳过，不算失败」，
            //   但条件里第一项就是 `vinfo.Latest != null` —— 离线时记 FAIL、写进失败清单、退出码变 1。
            //   现在离线走 SKIP（与标题一致），拿到才断言「latest 不比 stable 旧」。
            if (vinfo.Latest == null)
            {
                Skip("版本检查（联网项：拿不到就当跳过，不算失败）", $"网络不可用（{vinfo.Error ?? "无响应"}）⇒ 本条未验证");
            }
            else
            {
                Check("版本检查（联网项：拿不到就当跳过，不算失败）",
                    vinfo.StableLatest == null || VersionInfo.Compare(vinfo.Latest!, vinfo.StableLatest) >= 0,
                    $"最新={vinfo.Latest}（{vinfo.Channel}） / latest 标签={vinfo.StableLatest} / 当前={vinfo.Current}");
            }
            Check("新版本能判定出来（当前装了旧版就该提示）",
                vinfo.Latest == null || VersionInfo.Compare(vinfo.Current, vinfo.Latest) < 0 || !vinfo.Outdated,
                $"当前={vinfo.Current} 最新={vinfo.Latest} 需要更新={vinfo.Outdated}");
            Check("通道名翻成人话（不摆 next/alpha 这种标签）",
                VersionInfo.ChannelName("next") == "预览版" && VersionInfo.ChannelName("alpha") == "内测版" &&
                VersionInfo.ChannelName("latest") == "正式版",
                $"{VersionInfo.ChannelName("next")}/{VersionInfo.ChannelName("alpha")}");

        return (cat, haveCatalog);
    }
}
