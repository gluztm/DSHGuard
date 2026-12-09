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
    private static void RunTrendsAndDesktop15Checks(
        MainWindow w, CheckFn Check, Action<string, string> Skip, Action runExternalSuites)
    {
            // ══════ 66. 版本 1.4：生态趋势（三榜 / 信任边界 / 失败口径 / 许可署名） ══════
            //
            // 这一屏的数据来自**外部站点**（dsh.so 的公开数据接口），所以本轮的重点不是"能不能拉到"，
            // 而是三件容易做坏的事：
            //   ① **信任边界**：id 来自远端报文，是本程序唯一一处把它拼进 URL 的地方 ⇒ 必须挡路径穿越；
            //   ② **失败口径**：取不到时说什么。写"暂无数据"会被读成"今天没什么新鲜事" —— 那是谎报；
            //   ③ **许可义务**：数据是 CC BY 4.0，站点条款要求署名**且保留时间戳**、不得当实时源转发。
            //     这三条都钉成断言，因为它们是"看不见但会被告"的那类问题。
            Trace("66 生态趋势");

            // ── ① 信任边界：id 校验与 URL 自拼 ──
            // 本程序铁律：地址由自己拼，绝不取远端报文里的 url 字段（见 GuardReleasesPageUrl 的注释）。
            // 拼之前必须先验 id —— 它含 `/` 或 `..` 就能拼出越界地址。
            string[] n66GoodIds = { "dsh-market", "reactive-resume-2", "a_b.c", "dsh-liang-skin" };
            string[] n66BadIds = { "", " ", "a/b", "a\\b", "../x", "a..b", "a b", "a:b", "a?b", "a#b",
                                   new string('x', 101) };
            bool n66GoodOk = n66GoodIds.All(EcosystemTrendsService.IsSafeId);
            var n66BadAccepted = n66BadIds.Where(EcosystemTrendsService.IsSafeId).ToList();
            Check("生态趋势 · id 是外部输入：合法 id 放行，含 / \\ .. 空格 冒号 问号 井号 或超长的**一律拒绝**（防路径穿越）",
                n66GoodOk && n66BadAccepted.Count == 0,
                $"合法 {n66GoodIds.Length} 个全放行={n66GoodOk}；{n66BadIds.Length} 个坏 id 被误放行 {n66BadAccepted.Count} 个"
                + (n66BadAccepted.Count > 0 ? $"[{string.Join(" / ", n66BadAccepted.Select(x => "«" + x + "»"))}]" : ""));

            Check("生态趋势 · 条目页地址由本程序自己拼（不取远端 url 字段），非法 id 拿不到地址",
                EcosystemTrendsService.ArtifactUrl("dsh-market") == "https://www.dsh.so/artifact/dsh-market/" &&
                EcosystemTrendsService.ArtifactUrl("../evil") == "" &&
                EcosystemTrendsService.ArtifactUrl("a/b") == "",
                $"dsh-market → {EcosystemTrendsService.ArtifactUrl("dsh-market")} · "
                + $"../evil → «{EcosystemTrendsService.ArtifactUrl("../evil")}»（须空）");

            // ── ② 解析：用**真实报文切片**，且坏输入失败关闭 ──
            // 样例照实测字段逐字写（star-trend 的 items[] 字段：rank/id/name/fromStars/toStars/deltaStars/url）。
            const string n66RisingJson = """
            {"schema":"https://www.dsh.so/data/star-trend.schema.json","generatedAt":"2026-09-28T07:02:02.485Z",
             "snapshotDate":"2026-09-26","baselineDate":"2026-09-18",
             "window":{"days":8,"start":"2026-09-18","end":"2026-09-26"},
             "items":[
               {"rank":1,"id":"dsh-liang-skin","name":"dsh-liang-skin","fromStars":171,"toStars":218,"deltaStars":47,"url":"https://www.dsh.so/artifact/dsh-liang-skin/"},
               {"rank":2,"id":"dsh-model-context-catalog","name":"dsh-model-context-catalog","fromStars":15,"toStars":34,"deltaStars":19,"url":"https://www.dsh.so/artifact/dsh-model-context-catalog/"}
             ]}
            """;
            var n66Rising = EcosystemTrendsService.ParseStarTrend(n66RisingJson);
            Check("生态趋势 · 涨星榜解析：行数、首行字段、以及 PageUrl 是**我们拼的**（不是报文里那个 url）",
                n66Rising.Count == 2 &&
                n66Rising[0].Id == "dsh-liang-skin" && n66Rising[0].DeltaStars == 47 &&
                n66Rising[0].FromStars == 171 && n66Rising[0].ToStars == 218 &&
                n66Rising[0].PageUrl == EcosystemTrendsService.ArtifactUrl("dsh-liang-skin"),
                $"{n66Rising.Count} 行 · 首行 Δ={n66Rising[0].DeltaStars} {n66Rising[0].FromStars}→{n66Rising[0].ToStars} · "
                + $"PageUrl={Shorten(n66Rising[0].PageUrl, 60)}");

            // 下载榜：total 实测**可能为 null**（dsh-market 就是 null），必须原样保留而不是崩或变 0。
            const string n66DlJson = """
            {"snapshotDate":"2026-09-26","window":{"days":7,"start":"2026-09-19","end":"2026-09-26"},
             "items":[
               {"rank":1,"id":"dsh-market","name":"dsh-market","packageName":"dshmarket","week":145277,"total":null,"stars":4716,"url":"https://www.dsh.so/artifact/dsh-market/"},
               {"rank":2,"id":"dsh-codex-ui","name":"dsh-codex-ui","packageName":"@michengai/dsh-codex-ui","week":144755,"total":115142,"stars":98,"url":"https://www.dsh.so/artifact/dsh-codex-ui/"}
             ]}
            """;
            var n66Dl = EcosystemTrendsService.ParseDownloads(n66DlJson);
            Check("生态趋势 · 下载榜解析：total 为 null 时原样保留（不崩、不编成 0），week 与 stars 读得到",
                n66Dl.Count == 2 && n66Dl[0].Total == null && n66Dl[0].Week == 145277 && n66Dl[0].Stars == 4716 &&
                n66Dl[1].Total == 115142,
                $"{n66Dl.Count} 行 · 首行 week={n66Dl[0].Week} total={(n66Dl[0].Total?.ToString() ?? "null")} · "
                + $"次行 total={n66Dl[1].Total}");

            // 星标榜：三块板（plugin / ecoPlugin / ecoApp），本轮**只取 plugin**。
            // 断言里同时放两块板：证明我们不是"恰好只有一块"，而是确实只挑了 plugin。
            const string n66StarsJson = """
            {"generatedAt":"2026-09-28T07:02:02.535Z",
             "boards":{
               "plugin":{"count":2,"items":[
                 {"rank":1,"id":"reactive-resume-2","name":"@reactive-resume/reactive-resume","stars":43484,"url":"https://www.dsh.so/artifact/reactive-resume-2/"},
                 {"rank":2,"id":"dsh-market","name":"dsh-market","stars":4716,"url":"https://www.dsh.so/artifact/dsh-market/"}
               ]},
               "ecoApp":{"count":1,"items":[
                 {"rank":1,"id":"ruflo","name":"ruflo","stars":73377,"url":"https://www.dsh.so/artifact/ruflo/"}
               ]}
             }}
            """;
            var n66Stars = EcosystemTrendsService.ParseStars(n66StarsJson);
            Check("生态趋势 · 星标榜只取 plugin 板（报文里还有 ecoApp，不上屏、不混入）",
                n66Stars.Count == 2 && n66Stars.All(r => r.Id != "ruflo") && n66Stars[0].Stars == 43484,
                $"{n66Stars.Count} 行 · 含 ruflo={n66Stars.Any(r => r.Id == "ruflo")}（须False）· 首行星数={n66Stars[0].Stars}");

            string[] n66BadJson = { "", "   ", "{ not json", "[]", "{}", "{\"items\":123}", "null", "{\"items\":[{}]}" };
            bool n66FailClosed = true;
            foreach (string bad in n66BadJson)
            {
                try
                {
                    // 坏输入只允许两种结果：空表（读不出）或"行全被丢弃后的空表"。
                    // 绝不允许抛异常 —— 这层跑在界面线程上，抛出去就是一扇坏掉的窗。
                    if (EcosystemTrendsService.ParseStarTrend(bad).Count > 0 ||
                        EcosystemTrendsService.ParseDownloads(bad).Count > 0 ||
                        EcosystemTrendsService.ParseStars(bad).Count > 0) n66FailClosed = false;
                }
                catch { n66FailClosed = false; }
            }
            Check("生态趋势 · 坏输入失败关闭：空串/坏 JSON/数组/空对象/字段类型不对 ⇒ 三个解析都返回空表且**绝不抛**",
                n66FailClosed,
                $"试了 {n66BadJson.Length} 种坏输入（含 «{{ not json» 与空条目），全部无异常且结果为空表={n66FailClosed}");

            // 坏 id 的那一行：允许"整行丢弃"，但**绝不允许**产出一个可点的坏地址。
            var n66BadIdRows = EcosystemTrendsService.ParseStarTrend(
                "{\"items\":[{\"rank\":1,\"id\":\"../evil\",\"name\":\"evil\",\"fromStars\":1,\"toStars\":9,\"deltaStars\":8}]}");
            Check("生态趋势 · 报文中 id 非法的那一行不会带出可点地址（要么丢弃、要么 PageUrl 为空）",
                n66BadIdRows.All(r => r.PageUrl.Length == 0),
                $"该输入得到 {n66BadIdRows.Count} 行，其中 PageUrl 非空的 {n66BadIdRows.Count(r => r.PageUrl.Length > 0)} 行（须 0）");

            // ── ③ 新鲜度：缓存 TTL 与文案 ──
            DateTime n66Now = new(2026, 9, 28, 16, 0, 0);
            Check("生态趋势 · 缓存新鲜度判据：刚取/59 分钟内算新鲜，61 分钟起过期，没有检查时间一律不算新鲜",
                EcosystemTrendsService.IsFresh(n66Now.ToString("yyyy-MM-dd HH:mm"), n66Now, EcosystemTrendsService.Ttl) &&
                EcosystemTrendsService.IsFresh(n66Now.AddMinutes(-59).ToString("yyyy-MM-dd HH:mm"), n66Now, EcosystemTrendsService.Ttl) &&
                !EcosystemTrendsService.IsFresh(n66Now.AddMinutes(-61).ToString("yyyy-MM-dd HH:mm"), n66Now, EcosystemTrendsService.Ttl) &&
                !EcosystemTrendsService.IsFresh("", n66Now, EcosystemTrendsService.Ttl) &&
                !EcosystemTrendsService.IsFresh(null, n66Now, EcosystemTrendsService.Ttl),
                $"TTL={EcosystemTrendsService.Ttl.TotalHours:0.#} 小时 · 59 分前={EcosystemTrendsService.IsFresh(n66Now.AddMinutes(-59).ToString("yyyy-MM-dd HH:mm"), n66Now, EcosystemTrendsService.Ttl)} · "
                + $"61 分前={EcosystemTrendsService.IsFresh(n66Now.AddMinutes(-61).ToString("yyyy-MM-dd HH:mm"), n66Now, EcosystemTrendsService.Ttl)}");

            string n66JustNow = EcosystemTrendsService.FreshnessText("2026-09-26", n66Now.ToString("yyyy-MM-dd HH:mm"), n66Now);
            string n66Minute = EcosystemTrendsService.FreshnessText("2026-09-26", n66Now.AddMinutes(-8).ToString("yyyy-MM-dd HH:mm"), n66Now);
            string n66Hours = EcosystemTrendsService.FreshnessText("2026-09-26", n66Now.AddHours(-3.9).ToString("yyyy-MM-dd HH:mm"), n66Now);
            string n66Days = EcosystemTrendsService.FreshnessText("2026-09-26", n66Now.AddHours(-30).ToString("yyyy-MM-dd HH:mm"), n66Now);
            Check("生态趋势 · 新鲜度文案四档正确（分钟档存在、小时档向下取整、日期与检查时间都在）",
                n66JustNow.Contains("刚刚") &&
                n66Minute.Contains("8 分钟前") &&
                n66Hours.Contains("3 小时前") &&        // 3.9 小时 ⇒ 3（向下取整，宁可说少）
                n66Days.Contains("1 天前") &&
                n66Minute.Contains("2026-09-26"),
                $"刚刚=«{n66JustNow}» · 分钟=«{n66Minute}» · 小时=«{n66Hours}» · 天=«{n66Days}»");

            // 许可条款：不得把这份数据当"实时"源转发。文案里出现"实时"就是违反了它。
            bool n66NoRealtime = new[] { n66JustNow, n66Minute, n66Hours, n66Days,
                                         EcosystemTrendsService.FreshnessText("2026-09-26", "", n66Now),
                                         EcosystemTrendsService.FreshnessText("", n66Now.AddHours(-2).ToString("yyyy-MM-dd HH:mm"), n66Now) }
                                         .All(s => !s.Contains("实时"));
            Check("生态趋势 · 新鲜度文案全程不出现「实时」（dsh.so 许可条款：缺原始时间戳不得当实时源转发）",
                n66NoRealtime, "六种组合里搜「实时」= 0 次");

            Check("生态趋势 · 只有快照日 / 只有检查时间时不会拼出「数据快照 ·」这种半截文案；两者都空 ⇒ 空串（不编「刚刚」）",
                EcosystemTrendsService.FreshnessText("2026-09-26", "", n66Now) == "数据快照 2026-09-26" &&
                EcosystemTrendsService.FreshnessText("", n66Now.ToString("yyyy-MM-dd HH:mm"), n66Now) == "刚刚检查" &&
                EcosystemTrendsService.FreshnessText("", "", n66Now) == "" &&
                EcosystemTrendsService.FreshnessText(null, null, n66Now) == "",
                $"只有快照日=«{EcosystemTrendsService.FreshnessText("2026-09-26", "", n66Now)}» · "
                + $"只有检查时间=«{EcosystemTrendsService.FreshnessText("", n66Now.ToString("yyyy-MM-dd HH:mm"), n66Now)}» · "
                + $"都空=«{EcosystemTrendsService.FreshnessText("", "", n66Now)}»");

            // ── ④ 许可署名：必须上屏，且必须含站点名 ──
            Check("生态趋势 · 来源署名非空且含站点名（CC BY 4.0 的署名义务，落到断言上）",
                EcosystemTrendsService.SourceName.Length > 0 &&
                EcosystemTrendsService.AttributionText.Contains(EcosystemTrendsService.SourceName, StringComparison.Ordinal),
                $"「{EcosystemTrendsService.AttributionText}」");

            // ── ⑤ 信任边界：白名单只放行 dsh.so，且必须是 https + 精确 host ──
            // 白名单是"只放行明确认识的站点"，不是"含某串就放行"：后缀伪装、host 里塞串、明文、带凭据都不行。
            Check("生态趋势 · 白名单放行 www.dsh.so 的 https 条目页，其余一律拒绝（明文/裸域/后缀伪装/塞串/带凭据）",
                PluginMarket.IsAllowedLinkUrl("https://www.dsh.so/artifact/dsh-market/") &&
                !PluginMarket.IsAllowedLinkUrl("http://www.dsh.so/artifact/dsh-market/") &&          // 明文
                !PluginMarket.IsAllowedLinkUrl("https://dsh.so/artifact/x/") &&                       // 裸域未登记
                !PluginMarket.IsAllowedLinkUrl("https://www.dsh.so.evil.example/x") &&                // 后缀伪装
                !PluginMarket.IsAllowedLinkUrl("https://evil.example/www.dsh.so") &&                  // host 里塞串
                !PluginMarket.IsAllowedLinkUrl("https://user:pw@www.dsh.so/x"),                       // 带凭据
                $"放行={PluginMarket.IsAllowedLinkUrl("https://www.dsh.so/artifact/dsh-market/")} · "
                + $"明文={PluginMarket.IsAllowedLinkUrl("http://www.dsh.so/x")} · 后缀伪装={PluginMarket.IsAllowedLinkUrl("https://www.dsh.so.evil.example/x")}");

            // ── ⑥ 缓存落在 Cache\\Market 下，且自检里必须在 %TEMP%（不写用户真实缓存）──
            Check("生态趋势 · 缓存落在 Cache\\Market 下，且自检时整个路径在 %TEMP%（证明没写用户的真实缓存目录）",
                EcosystemTrendsService.CachePathForTest.StartsWith(GuardPaths.CacheDirMarket, StringComparison.OrdinalIgnoreCase) &&
                EcosystemTrendsService.CachePathForTest.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase),
                EcosystemTrendsService.CachePathForTest);

            // ── ⑦ 界面：导航第 8 项、三榜切换、行数与底部来源行 ──
            Check("生态趋势 · 左侧导航第八项「趋势」已就位（与其它项同一条导航列）",
                w.NavTrendsExistsForTest() == 1, $"NavTrends 存在={w.NavTrendsExistsForTest()}");

            w.ShowViewForTest("trends");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            Check("生态趋势 · 切到这一屏：TrendsView 显示，且别的视图收起来（不是两层叠着）",
                w.TrendsViewVisibleForTest &&
                ((FrameworkElement)w.FindName("SnapshotsView")!).Visibility == Visibility.Collapsed &&
                ((FrameworkElement)w.FindName("PluginsView")!).Visibility == Visibility.Collapsed,
                $"TrendsView={w.TrendsViewVisibleForTest}");

            // ── ⑦.5 角落来源行（主人 2026-09-28 定稿：右下角灰字 + 可点超链接）──
            // 曾经是列表流里的蓝色链接行，被主人要求挪到角落、灰字。钉住三条：
            // 宿主右下对齐（不随列表滚动）、来源字样含 dsh.so、颜色是两张主题映射表
            // 都登记过的灰（深 #8E8E93 / 浅 #6B6B70）——旧链接蓝 #5AC8FA 不得再出现。
            var n66Corner = w.FindName("TrendsCornerHost") as System.Windows.Controls.StackPanel;
            bool n66CornerOk = false; string n66CornerNote = "TrendsCornerHost 不存在或还没有内容";
            if (n66Corner != null && n66Corner.Children.Count > 0)
            {
                bool n66RightBottom = n66Corner.HorizontalAlignment == HorizontalAlignment.Right
                                   && n66Corner.VerticalAlignment == VerticalAlignment.Bottom;
                var n66FootSp = n66Corner.Children.OfType<System.Windows.Controls.StackPanel>().FirstOrDefault();
                var n66Src = n66FootSp?.Children.OfType<System.Windows.Controls.TextBlock>().FirstOrDefault();
                var n66Fg = (n66Src?.Foreground as SolidColorBrush)?.Color ?? default;
                bool n66Gray = n66Fg == Color.FromRgb(0x8E, 0x8E, 0x93)      // 深色主题的次要文字灰
                            || n66Fg == Color.FromRgb(0x6B, 0x6B, 0x70);     // 日间主题映射后的灰
                n66CornerOk = n66RightBottom && n66Src != null
                           && n66Src.Text.Contains("dsh.so", StringComparison.OrdinalIgnoreCase) && n66Gray;
                n66CornerNote = $"对齐={n66Corner.HorizontalAlignment}/{n66Corner.VerticalAlignment} · " +
                                $"字=«{Shorten(n66Src?.Text ?? "", 44)}» · 色=#{n66Fg.R:X2}{n66Fg.G:X2}{n66Fg.B:X2}";
            }
            Check("生态趋势 · 数据来源钉在右下角：灰字（不是链接蓝）、含 dsh.so、宿主右下对齐不随列表滚动",
                n66CornerOk, n66CornerNote);

            // 灌样板后断言界面：这一条**不联网**（数据层与网络无关的那部分已在上文单独钉过）。
            w.SetTrendsSampleForTest(BuildTrendsSampleForTest());
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            var (n66Rows, n66Foot, n66Board) = w.TrendsFactsForTest;   // 是属性不是方法（乙组的自检契约）
            Check("生态趋势 · 榜单真的上屏：默认榜（涨星最快）的行数与样板一致，且底部写出**来源与快照日期**",
                n66Board == "rising" && n66Rows == 3 &&
                n66Foot.Contains("dsh.so", StringComparison.OrdinalIgnoreCase) &&
                n66Foot.Contains("2026-09-26", StringComparison.Ordinal),
                $"榜={n66Board} 行数={n66Rows} · 底部=«{Shorten(n66Foot, 120)}»");

            var n66RowsByBoard = new List<(string Board, int Rows, string Head)>();
            foreach (string bd in new[] { "rising", "downloads", "stars" })
            {
                w.ShowTrendsTabForTest(bd);
                w.LayoutForTest(960, 640);
                PumpUntil(() => false, 200);
                var (r, f, b) = w.TrendsFactsForTest;
                n66RowsByBoard.Add((b, r, f));
            }
            Check("生态趋势 · 三榜切换真的换了数据（不是只换高亮）：三榜各自行数都对，且榜名各自不同",
                n66RowsByBoard.Select(x => x.Board).Distinct().Count() == 3 &&
                n66RowsByBoard.All(x => x.Rows == 3),
                string.Join(" · ", n66RowsByBoard.Select(x => $"{x.Board}={x.Rows} 行")));

            // 失败口径：**最容易做错的地方**。"暂无数据"会被读成"今天没有新鲜事" —— 那是谎报。
            var n66Empty = new EcosystemTrends
            {
                SnapshotDate = "",
                CheckedAt = "",
                Error = "暂时取不到（可能离线）"
            };
            w.SetTrendsSampleForTest(n66Empty);
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            var (n66EmptyRows, n66EmptyFoot, _) = w.TrendsFactsForTest;
            Check("生态趋势 · 取不到时说的是「暂时取不到（可能离线）」，**绝不写「暂无数据」**（后者会被读成「今天没有新鲜事」）",
                n66EmptyRows == 0 &&
                n66EmptyFoot.Contains("暂时取不到") &&
                !n66EmptyFoot.Contains("暂无数据"),
                $"行数={n66EmptyRows} · 底部=«{Shorten(n66EmptyFoot, 120)}»");

            // 过期缓存：必须让用户看出这是旧数据，不许把旧数据当新的显示。
            var n66Stale = BuildTrendsSampleForTest();
            n66Stale.Stale = true;
            n66Stale.CheckedAt = DateTime.Now.AddHours(-5).ToString("yyyy-MM-dd HH:mm");
            w.SetTrendsSampleForTest(n66Stale);
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            var (n66StaleRows, n66StaleFoot, _) = w.TrendsFactsForTest;
            Check("生态趋势 · 显示的是过期缓存时**明说**这是旧数据（含小时/天这类相对时间），不当成新的",
                n66StaleRows == 3 && n66StaleFoot.Contains("上次取到") && n66StaleFoot.Contains("小时前"),
                $"行数={n66StaleRows} · 底部=«{Shorten(n66StaleFoot, 130)}»");

            // ══════ 67. 版本 1.4 续：趋势卡片铺满 / 统计周期 / 点击进市场 / 悬停看简介 ══════
            //
            // 这四件事都是主人 2026-09-28 点名要求的，且全属于"看不见就会悄悄退化"的那类：
            //   ① **铺满**：卡片底边到面板底部不许再留一片空白（主人原话"别留着下面的空白区域"）。
            //      量的是**像素**而不是"节点在不在"——节点在、高度没撑开，用户看到的还是一片空。
            //   ② **统计周期**：涨星是区间量，不说区间就没法解读那个 +47；但另两榜不该出现这一行，
            //      拿不到起止时也**绝不编**一个区间（宁可不说）。
            //   ③ **点击进本程序的插件市场**：曾经是开外部浏览器，现在点名称必须落在程序内；
            //      目录里确实没有这条时才退回 dsh.so 条目页（有去处，好过点了没反应）。
            //   ④ **悬停看简介**：简介来自社区目录，取不到就不显示那行灰字；界面上**绝不出现网址**。
            // 顺序有讲究：③ 会真的切页、改界面状态，所以压在最后，跑完立刻切回趋势并重灌样板，
            // 免得把状态留给后面的断言（§66 的既有断言还在这一屏上跑）。
            Trace("67 趋势卡片铺满 / 统计周期 / 点击进市场 / 悬停看简介");

            // ── A. WindowText 纯函数：七档输出逐档钉死 ──
            // 它是"统计周期那一行显示什么"的**唯一**来源。七档之间只差"某个字段有没有"，
            // 后续改动里最容易被顺手合并掉几档（比如把"只有 start"与"只有 end"写成一档），
            // 所以七档**逐字比对**、不用 Contains：少一个空格、多一个"起"都算错。
            string n67W1 = EcosystemTrendsService.WindowText(8, "2026-09-18", "2026-09-26");
            string n67W2 = EcosystemTrendsService.WindowText(0, "2026-09-18", "2026-09-26");
            string n67W3 = EcosystemTrendsService.WindowText(8, "2026-09-18", "");
            string n67W4 = EcosystemTrendsService.WindowText(0, "2026-09-18", "");
            string n67W5 = EcosystemTrendsService.WindowText(8, "", "2026-09-26");
            string n67W6 = EcosystemTrendsService.WindowText(0, "", "");
            string n67W7 = EcosystemTrendsService.WindowText(8, "", "");
            // 2.2.1：不再展示任何日期（日期与"近 N 天"对不上，用户指出不准）⇒ 只剩两档：有天数 ⇒「近 N 天」，没有 ⇒ 空串
            Check("2.2.1 · WindowText 只剩两档且不带日期：有天数 ⇒「统计周期 近 N 天」（不论起止日有没有），没有天数 ⇒ 空串",
                n67W1 == "统计周期 近 8 天" &&
                n67W2 == "" &&
                n67W3 == "统计周期 近 8 天" &&
                n67W4 == "" &&
                n67W5 == "统计周期 近 8 天" &&
                n67W6 == "" &&
                n67W7 == "统计周期 近 8 天",
                $"①8+两端=«{n67W1}» ②0+两端=«{n67W2}» ③8+只有起=«{n67W3}» ④0+只有起=«{n67W4}» "
                + $"⑤8+只有止=«{n67W5}» ⑥0+全空=«{n67W6}» ⑦8+全空=«{n67W7}»");

            // 边界：null / 纯空白入参当空串、负数天数当 0，且**绝不抛**。
            // "绝不抛"必须真跑一遍才知道：这函数跑在界面线程上，抛出去就是一扇坏掉的窗
            // （与 §66 那条"坏输入失败关闭"同一个理由）。所以整段包 try/catch，抛了直接判红。
            bool n67BoundOk = true;
            string n67BoundDetail = "";
            try
            {
                n67BoundOk = EcosystemTrendsService.WindowText(0, "", "") == "" &&
                             EcosystemTrendsService.WindowText(0, null, null) == "" &&
                             EcosystemTrendsService.WindowText(-5, "", "") == "" &&
                             EcosystemTrendsService.WindowText(3, "  ", "  ") == "统计周期 近 3 天";
            }
            catch (Exception ex) { n67BoundOk = false; n67BoundDetail = $"抛了 {ex.GetType().Name}：{ex.Message}"; }
            Check("版本 1.4 续 · WindowText 边界：null/纯空白入参当空串、负数天数当 0（不提天数）、且**绝不抛**",
                n67BoundOk,
                n67BoundDetail.Length > 0
                    ? n67BoundDetail
                    : $"空串+空串=«{EcosystemTrendsService.WindowText(0, "", "")}» · null+null=«{EcosystemTrendsService.WindowText(0, null, null)}» · "
                      + $"-5+空串=«{EcosystemTrendsService.WindowText(-5, "", "")}» · 3+两格空格=«{EcosystemTrendsService.WindowText(3, "  ", "  ")}»");

            // ── B. 卡片铺满剩余高度（主人核心诉求）──
            // 灌样板 → 进这一屏 → 量算 → 量"卡片底边到 TrendsPanel 底部还剩几像素"。
            // 判据给 4px 余量：布局取整会让它落在 0~2px 上，但**不能宽到没意义**（≤40px 就等于没验）。
            // 取不到时钩子返回 NaN —— NaN 一律判红，不许被读成"已经铺满、检查通过"（0 才是满）。
            //
            // ⚠ 必须先 ShowView 再灌样板，且**显式切回涨星榜**：§66 结尾停在 "stars" 榜上
            //   （那一节的 for 循环最后一项就是 stars，之后的取不到/过期两条都没再切），
            //   不切回的话下面 C 段读统计周期会读到空串、把"只在涨星榜显示"误判成"坏了"。
            w.ShowViewForTest("trends");
            w.ShowTrendsTabForTest("rising");
            w.SetTrendsSampleForTest(BuildTrendsSampleForTest());
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            double n67Blank = w.TrendsBlankBelowCardForTest;
            string n67BlankText = double.IsNaN(n67Blank) ? "NaN（量不出来，判红）" : $"{n67Blank:0.##}px";
            Check("版本 1.4 续 · 榜单卡片撑满剩余高度：卡片底边到 TrendsPanel 底部只剩 ≤4px（取不到＝NaN ⇒ 判红，不假过）",
                !double.IsNaN(n67Blank) && n67Blank <= 4.0,
                $"卡片下方空白 = {n67BlankText}");

            // ── C. 统计周期那一行：只属于涨星榜 ──
            // 默认榜（涨星最快）必须显示，且起止与天数都在 —— 这正是样板刚补上的三个字段。
            string n67Period = w.TrendsPeriodTextForTest;
            Check("2.2.1 · 涨星榜显示统计周期，只写「近 8 天」，不带括号与日期（样板 window = 8 天 / 2026-09-18 / 2026-09-26）",
                n67Period == "统计周期 近 8 天" && !n67Period.Contains("2026") && !n67Period.Contains("（"),
                $"«{n67Period}»");

            // 切到另两榜必须为空：这两条合起来才证明"只在涨星榜显示"，而不是"恒显"或"恒空"。
            w.ShowTrendsTabForTest("downloads");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            string n67PeriodDl = w.TrendsPeriodTextForTest;
            Check("版本 1.4 续 · 切到「本周下载」榜：统计周期那一行为空（它只属于涨星榜，不是恒显的一行）",
                n67PeriodDl.Length == 0, $"«{n67PeriodDl}»");

            w.ShowTrendsTabForTest("stars");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            string n67PeriodSt = w.TrendsPeriodTextForTest;
            Check("版本 1.4 续 · 切到「星标榜」：统计周期那一行同样为空（时点量没有区间可说）",
                n67PeriodSt.Length == 0, $"«{n67PeriodSt}»");

            // 负向：天数 0 且起止都空 ⇒ 什么都不显示。这一条专治"拿不到区间就自己编一个"
            //（编出来的区间看起来像真的，比空白有害得多）。
            var n67NoWindow = BuildTrendsSampleForTest();
            n67NoWindow.RisingWindowDays = 0;
            n67NoWindow.RisingWindowStart = "";
            n67NoWindow.RisingWindowEnd = "";
            w.SetTrendsSampleForTest(n67NoWindow);
            w.ShowTrendsTabForTest("rising");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            string n67PeriodNone = w.TrendsPeriodTextForTest;
            Check("版本 1.4 续 · 拿不到区间（天数 0 且起止都空）就不显示统计周期：空串，**绝不编**一个区间",
                n67PeriodNone.Length == 0, $"«{n67PeriodNone}»");

            // ── D. 点击进本程序的插件市场（不再开外部站点）──
            // 用**真实目录**（缓存优先，本机有缓存 ⇒ 很快）。取不到目录就 Skip，不假过：
            // 这 4 条验的是"id → 目录条目"的对接，没有目录就没有可验的对象。
            // （LoadAsync 的契约是永不抛、最坏也给空目录对象，所以这里只判条数、不判 null。）
            var n67Cat = RunOffUi(() => PluginMarket.LoadAsync());
            if (n67Cat.Plugins.Count == 0)
            {
                Skip("版本 1.4 续 · 榜单 id 对到社区目录（dsh-market 找得到 / 查不到就空串）+ 点击真的进市场页",
                    "本机没有目录缓存且当前取不到目录（离线？），这 4 条未验证");
            }
            else
            {
                w.PrimeMarketForTest(n67Cat);   // 查询走 _market 字段，先把它备好

                var n67Mk = w.FindMarketPlugin("dsh-market");
                var n67Rr = w.FindMarketPlugin("reactive-resume-2");
                // reactive-resume-2 实测不在目录里（榜单 id 带 -2 去重后缀，目录里是本名）。
                // 但本机缓存版本可能不同 ⇒ 写成"找不到就 null；找到了必须真是它"，
                // 而不是钉死"必然找不到"（那会随目录版本变成死判据）。
                Check("版本 1.4 续 · FindMarketPlugin：dsh-market 在目录里找得到；reactive-resume-2 找不到就 null、找到了必须真是它（不能是包含匹配误捞的别的条目）",
                    n67Mk != null &&
                    (n67Rr == null || n67Rr.Name.Contains("reactive-resume", StringComparison.OrdinalIgnoreCase)),
                    $"dsh-market → «{n67Mk?.Name ?? "null"}» · reactive-resume-2 → «{n67Rr?.Name ?? "null（不在目录里，符合实测）"}»");

                string n67Desc = w.MarketDescriptionFor("dsh-market");
                Check("版本 1.4 续 · MarketDescriptionFor：目录里有的条目取得到简介（悬停那行灰字才有内容，不是恒空白）",
                    n67Desc.Length > 0, $"前 60 字=«{Shorten(n67Desc, 60)}»");

                string n67DescMissing = w.MarketDescriptionFor("绝对不存在的插件名-zzz");
                Check("版本 1.4 续 · MarketDescriptionFor：目录里查不到的 id 一律回**空串**（不编「暂无简介」这类兜底文案）",
                    n67DescMissing.Length == 0, $"«{n67DescMissing}»");

                bool n67Hit = w.ShowPluginInMarket("dsh-market");
                w.LayoutForTest(960, 640);
                PumpUntil(() => false, 200);
                string n67Search = (w.FindName("MarketSearchBox") as TextBox)?.Text ?? "";
                var n67Toolbar = w.FindName("MarketToolbar") as FrameworkElement;
                var n67Installed = w.FindName("InstalledScroll") as FrameworkElement;
                Check("版本 1.4 续 · 点插件名＝进**本程序的插件市场**：切到插件页的「寻找插件」页签（工具栏显、本地插件列表隐）、搜索框填上这个名字、返回值说明目录里确有这条",
                    n67Hit &&
                    n67Toolbar?.Visibility == Visibility.Visible &&
                    n67Installed?.Visibility == Visibility.Collapsed &&
                    n67Search == "dsh-market",
                    $"返回={n67Hit} · MarketToolbar={n67Toolbar?.Visibility} · InstalledScroll={n67Installed?.Visibility} · 搜索框=«{n67Search}»");
            }

            // ── D2. 带 @scope/ 前缀的趋势名也要能进市场（2026-10-24 主人现场报的第二个问题）──
            // 榜单把 npm scope 当名字前缀给出来（@T-Auto/dsh-ops），而目录里同一条常记的是
            // 短名 / 空 Npm / 另一个 scope。这里用**固定小目录**钉死三种真实形态（取自本机缓存实测），
            // 不依赖网络目录版本 —— 上一节的真目录断言会随目录内容漂，这一节不会。
            var n67ScopedCat = new PluginMarket.MarketCatalog();
            n67ScopedCat.Plugins.AddRange(new[]
            {
                new PluginMarket.MarketPlugin { Name = "dsh-ops", Npm = "dsh-ops", Owner = "T-Auto", DescZh = "ops 插件简介" },
                new PluginMarket.MarketPlugin { Name = "dsh-env-inspector", Npm = "@dsh-plugins/dsh-env-inspector" },
                new PluginMarket.MarketPlugin { Name = "dsh-our-free-model", Npm = "" },
                new PluginMarket.MarketPlugin { Name = "Codingns4DSH", Npm = "@jingyi0605/Codingns4DSH" },
                new PluginMarket.MarketPlugin { Name = "dsh-ops-pro", Npm = "@other/dsh-ops-pro" },   // 干扰项：短名精确不许捞到它
            });
            w.PrimeMarketForTest(n67ScopedCat);

            var n67ScOps = w.FindMarketPlugin("@T-Auto/dsh-ops");
            var n67ScEnv = w.FindMarketPlugin("@webkubor/dsh-env-inspector");
            var n67ScFree = w.FindMarketPlugin("@Ebony-Vinyl/dsh-our-free-model");
            var n67ScExact = w.FindMarketPlugin("@jingyi0605/Codingns4DSH");
            var n67ScMiss = w.FindMarketPlugin("@no-such-scope/绝对不存在-zzz");
            Check("带 @scope/ 前缀的趋势名能对上目录条目：目录记短名/空 Npm/另一个 scope 的都靠去前缀短名精确命中，不误捞 dsh-ops-pro 这种同前缀别条；npm 全名精确档保持原样；目录里确实没有的仍回 null（该退外部站点就退）",
                n67ScOps?.Name == "dsh-ops" &&
                n67ScEnv?.Name == "dsh-env-inspector" &&
                n67ScFree?.Name == "dsh-our-free-model" &&
                n67ScExact?.Name == "Codingns4DSH" &&
                n67ScMiss == null,
                $"@T-Auto/dsh-ops→«{n67ScOps?.Name ?? "null"}» · @webkubor/dsh-env-inspector→«{n67ScEnv?.Name ?? "null"}» · " +
                $"@Ebony-Vinyl/dsh-our-free-model→«{n67ScFree?.Name ?? "null"}» · @jingyi0605/Codingns4DSH→«{n67ScExact?.Name ?? "null"}» · 不存在→«{n67ScMiss?.Name ?? "null"}»");

            Check("带 @scope/ 前缀的趋势名也能取到悬停简介（与点击同一匹配入口，修点击的同时把灰字简介一起带上）",
                w.MarketDescriptionFor("@T-Auto/dsh-ops") == "ops 插件简介",
                $"«{w.MarketDescriptionFor("@T-Auto/dsh-ops")}»");

            var n67ScFilter = PluginMarket.Filter(n67ScopedCat, "@T-Auto/dsh-ops", "全部", PluginMarket.MarketSort.Stars);
            Check("市场搜索框收下带 @scope/ 的全名也有结果（点趋势名落进市场页，不再看到「没有匹配的插件」空页）",
                n67ScFilter.Any(p => p.Name == "dsh-ops"),
                $"命中 {n67ScFilter.Count} 条：" + string.Join("、", n67ScFilter.Select(p => p.Name)));

            bool n67ScHit = w.ShowPluginInMarket("@T-Auto/dsh-ops");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            string n67ScSearch = (w.FindName("MarketSearchBox") as TextBox)?.Text ?? "";
            Check("点带 @scope/ 前缀的趋势名：进市场页、搜索框填原名、返回「目录里有这条」（返回 true ⇒ 调用方不再退回外部站点）",
                n67ScHit && n67ScSearch == "@T-Auto/dsh-ops",
                $"返回={n67ScHit} · 搜索框=«{n67ScSearch}»");

            // 还原：夹具把真目录顶掉了，把 §D 取到的目录还回去（取到的是空目录也无害，行为同「无目录」）。
            w.PrimeMarketForTest(n67Cat);

            // 收拾界面状态：上面那条真的切了页（哪怕走了 Skip 分支，这步也无害），
            // 后面的断言还在趋势这一屏上跑，先切回趋势并重灌标准样板。
            // 顺手把市场页也还原成默认态（切回「本地插件」页签、清空搜索框）：
            // ShowPluginInMarket 会留下"页签停在寻找插件 + 搜索框里塞着 dsh-market"这两处残留，
            // 不还原的话，后面任何按默认态写的断言都会读到一份被人动过的界面。
            w.ShowPluginsTabForTest(false);
            if (w.FindName("MarketSearchBox") is TextBox n67SearchReset) n67SearchReset.Text = "";
            w.ShowViewForTest("trends");
            w.SetTrendsSampleForTest(BuildTrendsSampleForTest());
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);

            // ── E. 悬停看简介（灰字），且提示里绝不出现网址 ──
            // 项目铁律：URL 只进内存，界面上一个字符都不出现。悬停提示是"用户看得见的文字"里
            // 最容易漏掉的一处（§66 只钉了列表行本身）。
            //
            // ⚠ 为什么这里要**先给样板行补 PageUrl**：BuildTrendRow 只在 `PageUrl` 非空时才挂提示
            //   （没地址就不可点，也谈不上悬停），而 BuildTrendsSampleForTest 的行是不带地址的。
            //   不补的话两行都取到空串，这条就退化成"空串里没有网址"的恒真判据 —— 等于没验。
            //   补法照抄真实解析路径：地址一律由 ArtifactUrl(Id) 自己拼，不写死字符串。
            var n67TipSample = BuildTrendsSampleForTest();
            n67TipSample.Rising[0].PageUrl = EcosystemTrendsService.ArtifactUrl(n67TipSample.Rising[0].Id);
            n67TipSample.Rising[1].PageUrl = EcosystemTrendsService.ArtifactUrl(n67TipSample.Rising[1].Id);
            w.SetTrendsSampleForTest(n67TipSample);
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);

            string n67Tip0 = w.TrendsTooltipTextForTest(0);
            string n67Tip1 = w.TrendsTooltipTextForTest(1);
            bool n67TipNonEmpty = n67Tip0.Length > 0 && n67Tip1.Length > 0;
            bool n67TipNoUrl = true;
            foreach (string tip in new[] { n67Tip0, n67Tip1 })
                if (tip.Contains("http", StringComparison.OrdinalIgnoreCase) ||
                    tip.Contains("://", StringComparison.Ordinal))
                    n67TipNoUrl = false;
            Check("版本 1.4 续 · 悬停提示取得到文字、且**不含网址**（http / :// 一个都不许出现，项目铁律）",
                n67TipNonEmpty && n67TipNoUrl,
                $"第 0 行=«{Shorten(n67Tip0, 60)}» · 第 1 行=«{Shorten(n67Tip1, 60)}»");

            // 自绘气泡的"灰字 #C7C7CC + 深底 #1E1E22"：BuildTrendTip 是 **private static**
            // （MainWindow.Trends.cs），自检这一侧够不着 —— 但它**就是个纯工厂**（入参一段文字、
            // 出厂一个 ToolTip），正是"纯函数层的可判据"，所以走反射拿它来验，而不是放弃。
            // 为什么不验屏幕上那个 ToolTip 对象本身：它弹出时是独立窗口、不在主视觉树里，
            // 也不该依赖换肤（那正是它自绘的原因）⇒ 验工厂的产物才有确定答案。
            // 反射拿不到就 Skip：拿不到是"没验"，不是"验过了"。
            var n67TipFactory = typeof(MainWindow).GetMethod("BuildTrendTip",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (n67TipFactory == null)
            {
                Skip("版本 1.4 续 · 悬停气泡的灰字(#C7C7CC)与深底(#1E1E22)",
                    "BuildTrendTip 反射也取不到（签名变了？），本条未验证");
            }
            else
            {
                var n67Tip = n67TipFactory.Invoke(null, new object[] { "示例简介文字" }) as ToolTip;
                var n67TipTb = n67Tip?.Content as TextBlock;
                var n67TipBg = (n67Tip?.Background as SolidColorBrush)?.Color ?? default;
                var n67TipFg = (n67TipTb?.Foreground as SolidColorBrush)?.Color ?? default;
                Check("版本 1.4 续 · 悬停气泡自绘：深底 #1E1E22 + 灰字 #C7C7CC（不跟主题走，所以两套主题下都清楚可读）",
                    n67Tip != null && n67TipTb != null &&
                    n67TipBg == Color.FromRgb(0x1E, 0x1E, 0x22) &&
                    n67TipFg == Color.FromRgb(0xC7, 0xC7, 0xCC) &&
                    n67TipTb.Text == "示例简介文字" &&       // 入参真的被当正文用（不是塞了别的固定文案）
                    n67TipTb.MaxWidth == 360,                // 长简介折行，不让气泡横着长成一条
                    $"底=#{n67TipBg.R:X2}{n67TipBg.G:X2}{n67TipBg.B:X2} · 字=#{n67TipFg.R:X2}{n67TipFg.G:X2}{n67TipFg.B:X2} · "
                    + $"正文=«{Shorten(n67TipTb?.Text ?? "", 20)}» · MaxWidth={n67TipTb?.MaxWidth:0.#}");
            }

            // ── F. §66 那三条既有断言依赖的样板没被本轮改动破坏 ──
            // 本轮往样板里补了三个统计周期字段。补字段不该动行数/快照日 —— 这两样是 §66
            // 三条断言（行数=3 / 底部含快照日 / 过期含「上次取到」）的直接判据，
            // 在这里独立再钉一次，避免以后有人顺手改样板把 §66 悄悄改红。
            var n67Fixture = BuildTrendsSampleForTest();
            Check("版本 1.4 续 · §66 依赖的样板未被破坏：三榜各 3 行、快照日仍是 2026-09-26（补统计周期字段不该动它们）",
                n67Fixture.Rising.Count == 3 && n67Fixture.Downloads.Count == 3 && n67Fixture.Stars.Count == 3 &&
                n67Fixture.SnapshotDate == "2026-09-26",
                $"涨星={n67Fixture.Rising.Count} 行 · 下载={n67Fixture.Downloads.Count} 行 · 星标={n67Fixture.Stars.Count} 行 · 快照日={n67Fixture.SnapshotDate}");

            // ══════ 68. 版本 1.4 续二：总计下载榜 / 星标统一 k / 副行恒存在（行高一致）/ 删副标题 ══════
            //
            // 本轮四件事，全是"不量就看不出来"的那一类：
            //   ① **第 4 张榜（总计下载）**：新增一个端点、一份报文、一条解析路径。它与"本周下载"
            //      只差"主副互换"（主值读 total、week 当副值）—— 差别越小越容易抄漏：把 total 抄成 week
            //      在肉眼上完全看不出来，两个数都是五六位数。
            //   ② **星标榜统一 k**：ShortCount 是"万/k 混用"口径，43484 出「4.3万」、4716 出「4.7k」，
            //      同一个榜里两种单位并排，比大小得先换算，量级差反而被单位切换掩盖。**负向**（不许再出现万/亿）
            //      比正向更要紧：只钉"以 k 结尾"的话，某行写成「4.3万」照样绿。
            //   ③ **副行恒存在**：源端确实有累计数为 null 的行（实测本周榜 100 条里 35 条 —— 源端只收
            //      "有基线初值的包"）。副行若用 Collapsed，那些行就矮一截，列表看着像断了几处。
            //      所以量的是**行高**而不是"节点在不在"：节点在、高度没占住，用户看到的照样是参差的行。
            //   ④ **副标题已删**：删一行字最容易在别处"复活"（哪天有人觉得这屏太素又加回来），
            //      而它占的正是这一屏最稀缺的高度（TrendsPanel 第 5 行是 Height="*"，上面省下的都归卡片）。
            // 顺序：先数据层纯函数（不碰界面），再界面。界面段里每次切榜/换样板后都重新量算，
            // 免得把上一段的布局结果当成这一段的（§67 就吃过"停在 stars 榜上"的亏）。
            Trace("68 总计下载榜 / 星标统一 k / 副行恒存在 / 删副标题");

            // ── A. 第 4 张榜的数据层：真实报文切片 / 坏输入失败关闭 / total 为 null 原样保留 ──
            // 报文照实测形状逐字写（npm-popular.json：顶层 generatedAt/totalsAsOf/count/items；
            // items[i]：rank/id/name/packageName/total/totalAsOf/week/stars/url）。
            // ⚠ 第 2 行的 url 故意写成**站外地址**：本条要证的是"PageUrl 由本程序用 ArtifactUrl(id) 拼"，
            //   若报文里的 url 恰好与自拼结果相同，这条断言就没有鉴别力（真去取报文 url 也照样绿）；
            //   换成一个明显不同的地址，"取远端 url"这条路一出现就立刻变红。
            const string n68PopularJson = """
            {"generatedAt":"2026-09-28T07:02:02.535Z","totalsAsOf":"2026-09-24","count":100,
             "items":[
               {"rank":1,"id":"dsh-better-sidebar","name":"DSH-better-sidebar","packageName":"dsh-better-sidebar","total":424981,"totalAsOf":"2026-09-24","week":52418,"stars":3836,"url":"https://www.dsh.so/artifact/dsh-better-sidebar/"},
               {"rank":2,"id":"modlens","name":"modlens","packageName":"modlens","total":215861,"totalAsOf":"2026-09-24","week":24356,"stars":4054,"url":"https://evil.example/not-our-url/modlens/"}
             ]}
            """;
            var n68Pop = EcosystemTrendsService.ParsePopular(n68PopularJson);
            // 细节串里取行之前先判行数：解析真坏了的话直接下标会抛，异常被外层 catch 收走，
            // 后面几十条断言全都不再跑 —— 一条断言坏掉不该连累其余（§66 的写法在这里补上这一层）。
            string n68Pop0Detail = n68Pop.Count > 0
                ? $"首行 total={(n68Pop[0].Total?.ToString() ?? "null")} week={n68Pop[0].Week} stars={n68Pop[0].Stars} · PageUrl=«{Shorten(n68Pop[0].PageUrl, 56)}»"
                : "（一行都没解析出来）";
            string n68Pop1Detail = n68Pop.Count > 1
                ? $"次行 total={(n68Pop[1].Total?.ToString() ?? "null")} · PageUrl=«{Shorten(n68Pop[1].PageUrl, 56)}»（报文里那个站外地址必须没被取用）"
                : "（没有第 2 行）";
            Check("版本 1.4 续二 · 总计下载榜解析：行数正确、主值读 total（不是 week）、week/stars 读得到、PageUrl 是**我们自己拼的**（不是报文里的 url）",
                n68Pop.Count == 2 &&
                n68Pop[0].Total == 424981 && n68Pop[0].Week == 52418 && n68Pop[0].Stars == 3836 &&
                n68Pop[1].Total == 215861 &&
                n68Pop[0].PageUrl == EcosystemTrendsService.ArtifactUrl("dsh-better-sidebar") &&
                n68Pop[1].PageUrl == EcosystemTrendsService.ArtifactUrl("modlens") &&
                n68Pop[1].PageUrl != "https://evil.example/not-our-url/modlens/",
                $"{n68Pop.Count} 行 · {n68Pop0Detail} · {n68Pop1Detail}");

            string[] n68BadJson = { "", " ", "{ not json", "[]", "{}", "{\"items\":123}" };
            bool n68PopFailClosed = true;
            string n68PopBadWhy = "";
            foreach (string bad in n68BadJson)
            {
                try
                {
                    // 坏输入只允许一种结果：空表。绝不允许抛 —— 这层跑在界面线程上，抛出去就是一扇坏掉的窗。
                    if (EcosystemTrendsService.ParsePopular(bad).Count > 0)
                    {
                        n68PopFailClosed = false;
                        n68PopBadWhy = $"«{bad}» 竟解析出非空表";
                    }
                }
                catch (Exception ex)
                {
                    n68PopFailClosed = false;
                    n68PopBadWhy = $"«{bad}» 抛了 {ex.GetType().Name}";
                }
            }
            Check("版本 1.4 续二 · 总计下载榜坏输入失败关闭：空串/纯空格/坏 JSON/数组/空对象/items 类型不对 ⇒ 一律空表且**绝不抛**",
                n68PopFailClosed,
                n68PopBadWhy.Length > 0 ? n68PopBadWhy
                    : $"试了 {n68BadJson.Length} 种坏输入（含 «{{ not json» 与 items:123），全部无异常且结果为空表");

            // total 为 null 的那一行必须**原样保留 null**：解析层编成 0 的话，界面就会显示"0 次下载"，
            // 而真相是"源端没有这个数"（源端只收有基线初值的包）—— 空着比编一个 0 诚实。
            var n68NullTotal = EcosystemTrendsService.ParsePopular(
                "{\"totalsAsOf\":\"2026-09-24\",\"items\":[{\"rank\":1,\"id\":\"dsh-no-baseline\",\"name\":\"dsh-no-baseline\",\"total\":null,\"week\":1200,\"stars\":42}]}");
            Check("版本 1.4 续二 · 总计下载榜里 total 为 null 的那一行：**原样保留 null**（不崩、也不编成 0 —— 编成 0 会被读成「零次下载」）",
                n68NullTotal.Count == 1 && n68NullTotal[0].Total == null &&
                n68NullTotal[0].Week == 1200 && n68NullTotal[0].Stars == 42,
                n68NullTotal.Count == 0 ? "0 行（连行都没保住）"
                    : $"1 行 · total={(n68NullTotal[0].Total?.ToString() ?? "null")} week={n68NullTotal[0].Week} stars={n68NullTotal[0].Stars}");

            // ── B. 第 4 张榜的界面：切得过去、行数对、主值口径对、副行在 ──
            // 与 §66/§67 同一套两步：先灌固定样板 → 再切榜 → 再量算。样板里 Popular 的第 3 行
            // 故意没有 Total（源端确实有这种行），它同时是 D 段"行高一致"的判据来源。
            w.ShowViewForTest("trends");
            w.SetTrendsSampleForTest(BuildTrendsSampleForTest());
            w.ShowTrendsTabForTest("popular");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            var (n68PopRows, _, n68PopBoard) = w.TrendsFactsForTest;
            Check("版本 1.4 续二 · 第 4 颗按钮切得到「总计下载」榜：榜名 = popular，样板三行都上屏（不是空榜）",
                n68PopBoard == "popular" && n68PopRows == 3,
                $"榜={n68PopBoard} · 行数={n68PopRows}");

            // 主值口径**不硬编码字符串**，而是与 ShortCount(424981) 的结果比：将来口径微调（比如改成两位小数）
            // 这条不该红 —— 它要钉的是"界面用的是 ShortCount 这条口径"，不是某个具体写法。
            // ShortCount 是 MainWindow 的 private static（市场页/插件页共用），只能走反射取
            //（§67 取 BuildTrendTip 同款）。取不到 ⇒ Skip：那是夹具失效（改名/改签名），不是"验过了"。
            string n68Main0 = w.TrendsMainTextForTest(0);
            string? n68Short = ShortCountForTest(424981);
            if (n68Short == null)
            {
                Skip("版本 1.4 续二 · 总计下载榜主值＝累计量，且与 ShortCount(424981) 同口径",
                    "反射取不到 MainWindow.ShortCount（改名/改签名/改成非静态？），本条未验证");
            }
            else
            {
                Check("版本 1.4 续二 · 总计下载榜主值＝**累计量**（样板首行 424981），且与 ShortCount 同口径：界面上那一格 == ShortCount(424981)",
                    n68Main0 == n68Short,
                    $"第 0 行主值=«{n68Main0}» · ShortCount(424981)=«{n68Short}»（判据是「两者一致」，不是某个写死的字符串）");
            }

            // 副行＝本周量。它读的是 week，**与 total 是不是 null 无关** —— 缺累计数不该把这一行也弄没。
            string n68PopSub0 = w.TrendsSubTextForTest(0);
            Check("版本 1.4 续二 · 总计下载榜副行＝本周量（含「本周」）：累计数缺失也不影响这一行 —— 它是另一个字段，不是「累计」的替身",
                n68PopSub0.Contains("本周"),
                $"第 0 行副行=«{n68PopSub0}»（须含「本周」）");

            // 统计周期那一行：第 4 榜的口径是"累计数据的截止日"（TotalsAsOf）。§67 只钉了涨星/下载/星标三榜，
            // 这一榜是新的、也是唯一"日期来自顶层字段"的榜。正向与负向一起钉：有截止日就写出来、
            // 拿不到就**空着**（绝不填一个猜的日期 —— 猜出来的日期会被拿去和别处的数字对，对不上还以为是我们的数错）。
            string n68PopPeriod = w.TrendsPeriodTextForTest;
            var n68NoAsOf = BuildTrendsSampleForTest();
            n68NoAsOf.TotalsAsOf = "";
            w.SetTrendsSampleForTest(n68NoAsOf);
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            string n68PopPeriodNone = w.TrendsPeriodTextForTest;
            Check("版本 1.4 续二 · 总计下载榜的统计周期行＝「统计截至 <TotalsAsOf>」；拿不到截止日就空着（绝不编一个日期）",
                n68PopPeriod == "统计截至 2026-09-24" && n68PopPeriodNone.Length == 0,
                $"有截止日=«{n68PopPeriod}» · 截止日为空=«{n68PopPeriodNone}»");

            // 回到标准样板再量行高：上面为了验"拿不到截止日"换过一次样板，量算必须从干净状态起。
            w.SetTrendsSampleForTest(BuildTrendsSampleForTest());
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);

            // ── C. 星标榜统一 k：同一榜内只允许一种单位 ──
            w.ShowTrendsTabForTest("stars");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            string[] n68StarMains =
            {
                w.TrendsMainTextForTest(0),
                w.TrendsMainTextForTest(1),
                w.TrendsMainTextForTest(2),
            };
            Check("版本 1.4 续二 · 星标榜三行主值单位统一：**每一行都以 k 结尾**且都带 ★（样板 43484 / 4716 / 4054 三档量级各一）",
                n68StarMains.All(s => s.EndsWith("k", StringComparison.Ordinal)) &&
                n68StarMains.All(s => s.Contains("★")),
                $"三行=«{string.Join("» «", n68StarMains)}»");

            // 负向：统一单位这件事，真正的失败形态是"某一行又回到万/亿"。
            // 只钉正向的话，「★ 4.3万」照样以……结尾（不是 k，会红）—— 但若某天有人把正向判据放宽成"含数字"，
            // 这条负向仍然拦得住"万/k 混用"这个原始病根，所以两条都要在。
            Check("版本 1.4 续二 · 星标榜主值**不含「万」「亿」**（统一单位就是要消掉「万/k 混用」，两种单位并排＝比大小得先换算）",
                n68StarMains.All(s => !s.Contains("万") && !s.Contains("亿")),
                $"三行里含「万」的 {n68StarMains.Count(s => s.Contains("万"))} 行、含「亿」的 {n68StarMains.Count(s => s.Contains("亿"))} 行（都须 0）");

            // 精度这条**可以硬编码**：它验的是格式化本身（43484/1000 = 43.484 ⇒ 一位小数「43.5k」），
            // 不是"跟某个口径一致"。将来若把精度改成两位小数，那正是需要有人来确认口径变更的场景 ⇒ 判红是对的。
            Check("版本 1.4 续二 · 星标榜主值精度：样板首行 43484 颗星 ⇒ 主值含「43.5k」（一位小数、四舍五入）",
                n68StarMains[0].Contains("43.5k"),
                $"第 0 行主值=«{n68StarMains[0]}»（须含 43.5k）");

            // ── D. 副行恒存在 / 行高统一（本次要害）──
            // 量的是**行高**：副行用 Collapsed 时节点也"在"，只是不占高度 —— 只数节点的话这条断言恒真。
            // 样板总计榜第 0 行有 Total、第 2 行 Total 为 null（第 2 行还有 Week），两行行高必须一样。
            // NaN 一律判红（不是 Skip）：NaN 的含义是"量不出来"，而"量不出来"就是实现有问题
            //（行没上屏 / 没走过布局），不是环境不满足 —— 与 §67 量卡片空白同一条约定。
            w.ShowTrendsTabForTest("popular");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            double n68PopH0 = w.TrendsRowHeightForTest(0);
            double n68PopH2 = w.TrendsRowHeightForTest(2);
            string n68PopHeightDetail = (double.IsNaN(n68PopH0) || double.IsNaN(n68PopH2))
                ? $"第 0 行={n68PopH0:0.##} 第 2 行={n68PopH2:0.##}（出现 NaN ⇒ 量不出来，判红）"
                : $"第 0 行={n68PopH0:0.##}px 第 2 行={n68PopH2:0.##}px 差={Math.Abs(n68PopH0 - n68PopH2):0.##}px";
            Check("版本 1.4 续二 · 总计下载榜：有累计数的行（第 0 行）与累计数为 null 的行（第 2 行）**行高相等**（≤0.5px，NaN ⇒ 判红不假过）",
                !double.IsNaN(n68PopH0) && !double.IsNaN(n68PopH2) &&
                Math.Abs(n68PopH0 - n68PopH2) <= 0.5,
                n68PopHeightDetail);

            // 本周下载榜（实测 100 条里 35 条 total 为 null，是最容易露馅的地方）：样板三行都有 Week，
            // 第 3 行的 Total 是 null ⇒ 它的副行（累计量）没有内容。三行行高仍须两两相等。
            w.ShowTrendsTabForTest("downloads");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 200);
            double n68DlH0 = w.TrendsRowHeightForTest(0);
            double n68DlH1 = w.TrendsRowHeightForTest(1);
            double n68DlH2 = w.TrendsRowHeightForTest(2);
            Check("版本 1.4 续二 · 本周下载榜：三行行高两两相等（≤0.5px）—— 其中第 3 行 Total 为 null、副行没有内容，正是最容易矮一截的那一行",
                !double.IsNaN(n68DlH0) && !double.IsNaN(n68DlH1) && !double.IsNaN(n68DlH2) &&
                Math.Abs(n68DlH0 - n68DlH1) <= 0.5 &&
                Math.Abs(n68DlH1 - n68DlH2) <= 0.5 &&
                Math.Abs(n68DlH0 - n68DlH2) <= 0.5,
                $"三行={n68DlH0:0.##} / {n68DlH1:0.##} / {n68DlH2:0.##} px");

            // "副行占位"与"副行不编数据"是两件事，必须一起钉：占位（高度留住）＋ 没数据时文字是**空串**
            //（而不是「累计 —」「本周 —」这类看着像有内容、其实是我们编的占位文案）。
            // 两处取判据，因为两张榜"缺哪个字段"不一样：
            //   · 本周下载榜：第 3 行 total 为 null ⇒ 副行（累计量）应为空串；第 0 行有累计 ⇒ 非空。
            //   · 总计下载榜：副行是"本周量"，样板第 3 行有 week ⇒ 它**不该**是空串（缺 total 不影响它，见 B 段）。
            //     要验这一榜的"空副行"，得把 week 也拿掉 —— 用一个从样板派生的副本（BuildTrendsSampleForTest
            //     每次返回全新对象，改副本不会污染别处的判据），顺手再量一次行高：
            //     彻底没数据的行照样占住高度，这才是"占位"的完整含义。
            // ⚠ 顺带记一笔（本轮只报告、不改界面层）：总计榜里 Total 为 null 时，**主值**走的是
            //   `ShortCount(row.Total ?? 0)` ⇒ 屏幕上是个「0」，把"源端没有这个数"显示成"0 次下载"，
            //   与另两榜"空着比编 0 诚实"的口径不一致（解析层已原样保留 null，是渲染层又兜成了 0）。
            //   它不在本轮断言范围（本文件不许改界面层），故只留注释、不写判据。
            string n68DlSub0 = w.TrendsSubTextForTest(0);
            string n68DlSub2 = w.TrendsSubTextForTest(2);
            var n68PopNoWeek = BuildTrendsSampleForTest();
            n68PopNoWeek.Popular[2].Week = null;      // 累计数（样板本来就没有）与本周数都没有 ⇒ 副行彻底没内容
            w.SetTrendsSampleForTest(n68PopNoWeek);
            w.ShowTrendsTabForTest("popular");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            string n68PopNoWeekSub = w.TrendsSubTextForTest(2);
            double n68PopNoWeekH0 = w.TrendsRowHeightForTest(0);
            double n68PopNoWeekH2 = w.TrendsRowHeightForTest(2);
            Check("版本 1.4 续二 · 副行「占位但不编数据」：缺字段时副行是**空串**（不是「累计 —」这类占位文案），且那一行的高度与有数据的行仍然一致",
                n68DlSub0.Length > 0 && n68DlSub2.Length == 0 &&
                n68PopNoWeekSub.Length == 0 &&
                !double.IsNaN(n68PopNoWeekH0) && !double.IsNaN(n68PopNoWeekH2) &&
                Math.Abs(n68PopNoWeekH0 - n68PopNoWeekH2) <= 0.5,
                $"下载榜副行：第 0 行=«{n68DlSub0}»（非空）第 2 行=«{n68DlSub2}»（须空串）· "
                + $"总计榜（派生：week 也拿掉）第 2 行副行=«{n68PopNoWeekSub}»（须空串）行高={n68PopNoWeekH2:0.##}px vs 第 0 行={n68PopNoWeekH0:0.##}px");

            // ── E. 副标题已删 ──
            // 取整屏文字用 PageTextsForTest("TrendsPanel")（按控件名取、递归收 TextBlock/TextBox 的文本，
            // 与 §63 读 PluginsPanel 是同一族助手）。⚠ 必须同时断言"文字非空且含标题"：控件名写错时
            // 取到空串，`!Contains(...)` 就恒真 —— 正是本项目最忌讳的假绿。
            w.SetTrendsSampleForTest(BuildTrendsSampleForTest());
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            string n68PanelText = w.PageTextsForTest("TrendsPanel");
            Check("版本 1.4 续二 · 副标题已删：整屏文字里不再出现「谁在起势」（取到空串＝控件名写错，同样判红，不假过）",
                n68PanelText.Contains("生态趋势") && !n68PanelText.Contains("谁在起势"),
                $"{n68PanelText.Length} 字 · 含标题={n68PanelText.Contains("生态趋势")} · 含「谁在起势」={n68PanelText.Contains("谁在起势")} · 开头=«{Shorten(n68PanelText, 64)}»");

            // ── F. 既有断言不被破坏：样板与四榜切换 ──
            // 本轮往样板里补了 Popular 与 TotalsAsOf。补字段/补一榜不该动既有三榜的行数与快照日 ——
            // 那是 §66 三条断言（行数=3 / 底部含快照日 / 过期含「上次取到」）与 §67 的直接判据，
            // 在这里独立再钉一次，免得以后有人顺手改样板把前面几节悄悄改红。
            var n68Fixture = BuildTrendsSampleForTest();
            w.SetTrendsSampleForTest(BuildTrendsSampleForTest());
            var n68RowsByBoard = new List<(string Board, int Rows)>();
            foreach (string bd in new[] { "rising", "downloads", "stars", "popular" })
            {
                w.ShowTrendsTabForTest(bd);
                w.LayoutForTest(960, 640);
                PumpUntil(() => false, 200);
                var (r, _, b) = w.TrendsFactsForTest;
                n68RowsByBoard.Add((b, r));
            }
            Check("版本 1.4 续二 · §66/§67 依赖的样板与榜切换未被破坏：三榜仍各 3 行、快照日仍是 2026-09-26，且四榜切过去各自都是 3 行、榜名各不相同",
                n68Fixture.Rising.Count == 3 && n68Fixture.Downloads.Count == 3 &&
                n68Fixture.Stars.Count == 3 && n68Fixture.SnapshotDate == "2026-09-26" &&
                n68RowsByBoard.Select(x => x.Board).Distinct().Count() == 4 &&
                n68RowsByBoard.All(x => x.Rows == 3),
                $"样板：涨星={n68Fixture.Rising.Count} 下载={n68Fixture.Downloads.Count} 星标={n68Fixture.Stars.Count} 总计={n68Fixture.Popular.Count} 行 · "
                + $"快照日={n68Fixture.SnapshotDate} · 四榜上屏：{string.Join(" · ", n68RowsByBoard.Select(x => $"{x.Board}={x.Rows} 行"))}");

            // ══════ 69. 版本 1.5：双轨化深化，桌面版全面管理能力（引擎切换 / 插件启停装卸 / 快照作用域 / 桌面版路径） ══════
            // 本轮目标：官方桌面版（Electron）与 Web 引擎共用同一套插件 / 快照逻辑，差别只在"根目录取哪一个"。
            // 为什么必须逐条钉住：
            //   · 桌面版与 Web 引擎**同等管理能力**（启停装卸 + 独立配置），写入链路按目标选择：
            //     桌面版经 pnpm + 直接改 package.json，Web 端经五个 dsh CLI 构造器（硬写 --profile web）；
            //   · 快照的作用域必须**跟着快照自己走**（清单里的 scope 字段），不能按界面当前选中的目标解释，
            //     否则一次误判就是把 web 的配置倒进桌面版 profile（或反过来），那是不可恢复的覆盖。
            // 夹具全程落在 %TEMP%，收尾按原值还原 GuardPaths —— 与 §18 / §61 同一套做法。
            string n69Tmp = FixtureDirPath("dshguard-desktop-selftest");
            string n69Web = Path.Combine(n69Tmp, "web");
            string n69Desk = Path.Combine(n69Tmp, "desktop");
            string n69Snap = Path.Combine(n69Tmp, "snaps");
            string n69Install = Path.Combine(n69Tmp, "install");
            string n69EmptyInstall = Path.Combine(n69Tmp, "empty-install");
            string n69BakLog = GuardPaths.LogDir;
            string n69BakSnap = GuardPaths.SnapshotRoot;
            string n69BakProf = GuardPaths.ProfileDir;
            string n69BakDeskProf = GuardPaths.DesktopProfileDir;
            string n69BakDeskInst = GuardPaths.DesktopInstallDir;
            try
            {
                try { if (Directory.Exists(n69Tmp)) Directory.Delete(n69Tmp, true); } catch { }
                Directory.CreateDirectory(n69Web);
                Directory.CreateDirectory(n69Desk);
                Directory.CreateDirectory(n69Snap);
                Directory.CreateDirectory(n69Install);
                Directory.CreateDirectory(n69EmptyInstall);
                File.WriteAllText(Path.Combine(n69Web, "package.json"), "{\"name\":\"selftest-web\"}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(n69Desk, "package.json"), "{\"name\":\"dsh-profile-desktop\"}", new UTF8Encoding(false));
                // 安装目录的判据只认"目录下真有那个主程序"：这里放一个同名的空文件即可
                // （不启动它、不读它的版本 —— 那是 ReadVersion 的事，本用例只验"算不算装了"）。
                File.WriteAllBytes(Path.Combine(n69Install, GuardPaths.DesktopExeName), new byte[] { 0x4D, 0x5A });

                // 必须走**五参**重载：三参会把桌面版两项回落默认值（下面的用例专门钉这一点）。
                GuardPaths.Apply(n69BakLog, n69Snap, n69Web, n69Install, n69Desk);

                // ── A. 路径分流：按目标取根目录，两个引擎各有各的根 ──
                Check("版本 1.5 · 按目标取目录：桌面版与 Web 各自独立的 profile / plugins 根（插件与快照两处唯一的分流入口）",
                    string.Equals(GuardPaths.ProfileDirFor(GuardTarget.Desktop), n69Desk, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(GuardPaths.ProfileDirFor(GuardTarget.Web), n69Web, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(GuardPaths.PluginsDirFor(GuardTarget.Desktop), Path.Combine(n69Desk, "plugins"), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(GuardPaths.PluginsDirFor(GuardTarget.Web), Path.Combine(n69Web, "plugins"), StringComparison.OrdinalIgnoreCase),
                    $"桌面={GuardPaths.ProfileDirFor(GuardTarget.Desktop)} · Web={GuardPaths.ProfileDirFor(GuardTarget.Web)}");

                Check("版本 1.5 · 桌面版安装目录判据：目录下有主程序才算「装了」；空目录 / 未设置一律不算（宁可说未装，也不给一个装不了东西的目录）",
                    GuardPaths.DesktopExeFound &&
                    !DesktopDetector.LooksInstalled(n69EmptyInstall) &&
                    !DesktopDetector.LooksInstalled("") &&
                    !DesktopDetector.LooksInstalled(null),
                    $"已装={GuardPaths.DesktopExeFound} 空目录={DesktopDetector.LooksInstalled(n69EmptyInstall)} 空串={DesktopDetector.LooksInstalled("")}");

                // ── B. 探测：注入候选目录、不查注册表（自检不能依赖跑测试那台机器的真实注册表）──
                string n69Detected = DesktopDetector.DetectInstallDir(new[] { n69EmptyInstall, n69Install }, useRegistry: false);
                string n69DetectedNone = DesktopDetector.DetectInstallDir(new[] { n69EmptyInstall }, useRegistry: false);
                Check("版本 1.5 · 桌面版探测：候选里那个装好的被命中、空目录被跳过；一个都没命中时返回空串（= 未探测到，不是出错）",
                    string.Equals(n69Detected, n69Install, StringComparison.OrdinalIgnoreCase) &&
                    n69DetectedNone.Length == 0,
                    $"命中=«{n69Detected}» 未命中=«{n69DetectedNone}»（应为空）");

                Check("版本 1.5 · 从卸载登记的 DisplayIcon 反推安装目录：去掉外层引号与末尾的图标索引「,0」",
                    string.Equals(DesktopDetector.DirFromDisplayIcon($"\"{Path.Combine(n69Install, GuardPaths.DesktopExeName)}\",0"),
                                  n69Install, StringComparison.OrdinalIgnoreCase) &&
                    DesktopDetector.DirFromDisplayIcon("") == "" &&
                    DesktopDetector.DirFromDisplayIcon(null) == "",
                    $"反推=«{DesktopDetector.DirFromDisplayIcon($"\"{Path.Combine(n69Install, GuardPaths.DesktopExeName)}\",0")}»");

                Check("版本 1.5 · 桌面版版本号：目录里没有主程序时一律空串（绝不编一个版本号，也绝不去读 web 引擎的版本）",
                    DesktopDetector.ReadVersion(n69EmptyInstall) == "" &&
                    DesktopDetector.ReadVersion("") == "" &&
                    DesktopDetector.ReadVersion(null) == "",
                    $"空目录=«{DesktopDetector.ReadVersion(n69EmptyInstall)}» 空串=«{DesktopDetector.ReadVersion("")}»");

                // ── B2. 「本体装没装」的判据（2.2.3 修的缺陷现场）──
                // 旧判据是 VersionInfo.GetCurrentVersion() == "未知"，而那只读 npx 缓存；
                // 桌面版用户没跑过 npx ⇒ 缓存目录不存在 ⇒ 恒「未知」⇒ 每次启动误报「缺 DSH 本体」，
                // 界面同时显示「桌面版正在运行」。本用例钉死：桌面版装好而缓存为空必须算「已装」。
                Check("版本 2.2.3 · 本体存在判定：桌面版装好而 npx 缓存为空 ⇒ 算已装（旧判据在这种布局下每次启动必误报缺 DSH 本体，且「自动配置」用同一判据也修不好）",
                    MainWindow.DshBodyPresent(n69Install, 0) &&        // ← 本缺陷现场：只有桌面版
                    MainWindow.DshBodyPresent(n69EmptyInstall, 1) &&  // 只有 web 版（npx 缓存里有版本）
                    MainWindow.DshBodyPresent(n69Install, 3) &&       // 两者都在
                    !MainWindow.DshBodyPresent(n69EmptyInstall, 0) && // 两者都没有 ⇒ 必须如实报缺（不能一律放过）
                    !MainWindow.DshBodyPresent("", 0) &&
                    !MainWindow.DshBodyPresent(null, 0),
                    $"桌面版+空缓存={MainWindow.DshBodyPresent(n69Install, 0)}（应为 True）· 仅web={MainWindow.DshBodyPresent(n69EmptyInstall, 1)}（应为 True）· 都没有={MainWindow.DshBodyPresent(n69EmptyInstall, 0)}（应为 False）");

                // ── C. 设置往返：两个桌面版路径必须真的落盘（Save 的显式字段清单漏一项不会报错，只会永远不落盘）──
                var n69KeepSettings = new SettingsManager();
                string n69KeepInstall = n69KeepSettings.PathDesktopInstall;
                string n69KeepProfile = n69KeepSettings.PathDesktopProfile;
                n69KeepSettings.PathDesktopInstall = n69Install;
                n69KeepSettings.PathDesktopProfile = n69Desk;
                n69KeepSettings.Save();
                var n69Reloaded = new SettingsManager();
                n69Reloaded.Load();
                Check("版本 1.5 · 设置往返：桌面版安装目录与 profile 目录都真的写进 settings.json 并读得回来（漏字段只会静默不落盘）",
                    string.Equals(n69Reloaded.PathDesktopInstall, n69Install, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(n69Reloaded.PathDesktopProfile, n69Desk, StringComparison.OrdinalIgnoreCase) &&
                    !n69KeepSettings.LastSaveFailed && n69Reloaded.LastLoadTrusted,
                    $"读回：安装=«{n69Reloaded.PathDesktopInstall}» profile=«{n69Reloaded.PathDesktopProfile}» 保存失败={n69KeepSettings.LastSaveFailed} 读取可信={n69Reloaded.LastLoadTrusted}");
                // 收尾：把设置里的两项还原成进本节之前的值，别把夹具路径留给后面的用例
                n69KeepSettings.PathDesktopInstall = n69KeepInstall;
                n69KeepSettings.PathDesktopProfile = n69KeepProfile;
                n69KeepSettings.Save();

                // ── D. 三参 Apply 的语义边界（37 个老自检夹具与 2 个设置页调用点都在用三参）──
                GuardPaths.Apply(null, null, null);
                Check("版本 1.5 · 三参 Apply（老调用点专用）会把桌面版两项回落默认值：既有语义逐字节不变，但也别指望它保住桌面版设置",
                    GuardPaths.DesktopInstallDir == "" &&
                    string.Equals(GuardPaths.DesktopProfileDir,
                                  Path.Combine(GuardPaths.DshHome, "profiles", "desktop"), StringComparison.OrdinalIgnoreCase),
                    $"安装=«{GuardPaths.DesktopInstallDir}»（应为空） profile=«{GuardPaths.DesktopProfileDir}»");
                GuardPaths.Apply(n69BakLog, n69Snap, n69Web, n69Install, n69Desk);   // 装回夹具

                // ── E. 快照作用域：清单里的 scope 是唯一凭据 ──
                var n69SnapDesk = SnapshotManager.Create(SnapshotManager.KindManual, "自检-桌面作用域", GuardTarget.Desktop);
                Check("版本 1.5 · 桌面版快照在清单里记下 scope=desktop，且读回来就是桌面版作用域（回滚按它自己记的那一份走）",
                    n69SnapDesk != null && n69SnapDesk!.Scope == GuardTarget.Desktop &&
                    SnapshotManager.ManifestValue(n69SnapDesk.Dir, "scope") == "desktop",
                    $"scope 字段=«{(n69SnapDesk == null ? "(快照创建失败)" : SnapshotManager.ManifestValue(n69SnapDesk.Dir, "scope"))}» 读回={n69SnapDesk?.Scope}");

                var n69SnapWeb = SnapshotManager.Create(SnapshotManager.KindManual, "自检-Web作用域", GuardTarget.Web);
                var n69SnapDefault = SnapshotManager.Create(SnapshotManager.KindManual, "自检-默认作用域", GuardTarget.Web);
                Check("版本 1.5 · Web 快照记 scope=web；不传作用域时同样按 Web（既有调用点一个都没改，行为必须一模一样）",
                    n69SnapWeb != null && n69SnapWeb!.Scope == GuardTarget.Web &&
                    SnapshotManager.ManifestValue(n69SnapWeb.Dir, "scope") == "web" &&
                    n69SnapDefault != null && n69SnapDefault!.Scope == GuardTarget.Web,
                    $"显式 Web={n69SnapWeb?.Scope} 字段=«{(n69SnapWeb == null ? "" : SnapshotManager.ManifestValue(n69SnapWeb.Dir, "scope"))}» 默认={n69SnapDefault?.Scope}");

                // 同一份桌面版快照里的那个文件：按 desktop 作用域判它在允许范围内、按 Web 作用域判它越界。
                // 这是"作用域真的分流了"最直接的一条判据 —— 两边都只看 ProfileDirFor(scope) 算出来的根。
                var n69PkgFile = n69SnapDesk?.Files.FirstOrDefault(f => f.Name == "profile-package.json");
                Check("版本 1.5 · 作用域真的分流：同一份桌面版快照的目标路径，按 desktop 判「允许范围内」、按 Web 判「超出允许范围」",
                    n69PkgFile != null &&
                    SnapshotManager.CheckRestoreTarget(n69PkgFile!.Target, GuardTarget.Desktop) == SnapshotManager.RestoreTargetVerdict.Allowed &&
                    SnapshotManager.CheckRestoreTarget(n69PkgFile.Target, GuardTarget.Web) == SnapshotManager.RestoreTargetVerdict.OutOfBounds,
                    $"目标=«{n69PkgFile?.Target}» desktop 判定={SnapshotManager.CheckRestoreTarget(n69PkgFile?.Target, GuardTarget.Desktop)} Web 判定={SnapshotManager.CheckRestoreTarget(n69PkgFile?.Target, GuardTarget.Web)}");

                // 老快照（清单里根本没有 scope 字段）必须按 Web 读回：那正是本轮之前建的全部快照。
                string n69OldDir = Directory.CreateDirectory(Path.Combine(n69Snap, "20990101-000000-manual")).FullName;
                File.WriteAllText(Path.Combine(n69OldDir, "profile-x.txt"), "OLD", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(n69OldDir, "manifest.json"),
                    SelfTestManifest("20990101-000000-manual", "manual", "自检-老快照无作用域", "",
                        ("profile-x.txt", Path.Combine(n69Web, "x.txt"))), new UTF8Encoding(false));
                var n69OldSnap = SnapshotManager.ListNative().FirstOrDefault(s => s.Id == "20990101-000000-manual");
                Check("版本 1.5 · 老快照兼容：清单里没有 scope 字段 ⇒ 一律按 Web 读回（本轮之前建的快照不会被误当成桌面版）",
                    n69OldSnap != null && n69OldSnap!.Scope == GuardTarget.Web,
                    n69OldSnap == null ? "没读到那份老快照" : $"scope={n69OldSnap.Scope}（应为 Web）");

                // 列表不按作用域过滤：两种作用域的快照同时出现在同一份列表里（界面上靠行首小标区分）。
                var n69AllSnaps = SnapshotManager.ListSnapshots();
                Check("版本 1.5 · 快照列表不按作用域过滤：桌面版与 Web 的快照同时列出来（过滤掉哪一边都会让用户以为快照丢了）",
                    n69AllSnaps.Any(s => s.Scope == GuardTarget.Desktop) &&
                    n69AllSnaps.Any(s => s.Scope == GuardTarget.Web),
                    $"共 {n69AllSnaps.Count} 份 · 桌面版 {n69AllSnaps.Count(s => s.Scope == GuardTarget.Desktop)} 份 · Web {n69AllSnaps.Count(s => s.Scope == GuardTarget.Web)} 份");

                // ── F. 快照页跟随全局目标：只列当前目标的快照，提示点名当前目标 ──
                w.ShowViewForTest("snapshots");
                w.SetTargetForTest(true);
                w.RefreshSnapshotsForTest();
                string n69SnapHintDesk = w.TargetBadgeTextForTest;
                bool n69ShownDeskOnly = w.SnapshotsShownForTest.All(s => s.Scope == GuardTarget.Desktop);
                int n69ShownDesk = w.SnapshotsShownForTest.Count;
                w.SetTargetForTest(false);
                w.RefreshSnapshotsForTest();
                bool n69ShownWebOnly = w.SnapshotsShownForTest.All(s => s.Scope == GuardTarget.Web);
                int n69ShownWeb = w.SnapshotsShownForTest.Count;
                Check("2.0.0 · 快照页跟随全局目标：桌面版只列桌面版快照、Web 只列 Web 快照（两套数据彻底分离），标题徽标点名当前目标",
                    n69SnapHintDesk == "桌面版" && n69ShownDeskOnly && n69ShownDesk > 0 &&
                    n69ShownWebOnly && n69ShownWeb > 0 &&
                    w.TargetForTest == GuardTarget.Web && w.TargetBadgeTextForTest == "Web 版",
                    $"桌面版：徽标=«{n69SnapHintDesk}» 列出 {n69ShownDesk} 份 全是桌面版={n69ShownDeskOnly} · Web：列出 {n69ShownWeb} 份 全是 Web={n69ShownWebOnly} 徽标=«{w.TargetBadgeTextForTest}»");

                // ── G-2. 插件卡上确实挂着"版本"下拉（2.1.0 修的现场问题：以前只有 GitHub git 源才有，等于没有）──
                MainWindow.ClearVersionListCacheForTest();
                var n73Card = w.BuildInstalledCardForTest(new PluginManager.Plugin
                {
                    Name = "dsh-selftest-version-combo",
                    Version = "1.0.0",
                    Compatibility = PluginManager.Compat.Ok
                });
                var n73Combos = CollectDescendantsForTest<ComboBox>(n73Card).Where(c => c.Tag is MainWindow.VersionComboState).ToList();
                // 夜间适配的判据：这些下拉必须套 SlimCombo（自绘深色模板）。裸 ComboBox 会走系统模板，
                //   夜里变成一块浅色底 —— 现场截图就是这么露出来的，所以这里把它钉死。
                bool n73Styled = n73Combos.Count == 1 && n73Combos[0].Style != null
                                 && ReferenceEquals(n73Combos[0].Style, (Style)w.FindResource("SlimCombo"));
                Check("2.1.0 · 插件版本下拉套用 SlimCombo（夜间不再是浅色系统模板）",
                    n73Styled,
                    $"下拉数={n73Combos.Count} 样式={(n73Combos.Count > 0 ? (n73Combos[0].Style == null ? "(null/系统模板)" : "SlimCombo") : "(无)")}");
                Check("2.1.0 · 插件卡挂着「选择版本」下拉（npm 源也必须有，不再只认 GitHub git 源）",
                    n73Combos.Count == 1 &&
                    n73Combos[0].Items.Count == 1 &&
                    (n73Combos[0].Items[0] as ComboBoxItem)?.Content as string == "选择版本…",
                    $"下拉数={n73Combos.Count} 首项=«{(n73Combos.Count > 0 ? (n73Combos[0].Items[0] as ComboBoxItem)?.Content : "")}»");

                // ── G-1. 插件版本下拉的排序判据（2.1.0：下拉对 npm 源也要有，排序是纯函数，可离线钉住）──
                var n72Sorted = PluginManager.SortVersionsNewestFirst(new[]
                    { "0.8.0", "0.10.0", "0.9.0-rc.1", "0.9.0", "自定义tag", "0.8.5" });
                Check("2.1.0 · 插件版本列表排序：稳定版从新到旧在前、预发布沉底、认不出的一律保留放最后",
                    n72Sorted.Count == 6 &&
                    n72Sorted[0] == "0.10.0" && n72Sorted[1] == "0.9.0" &&
                    n72Sorted[2] == "0.8.5" && n72Sorted[3] == "0.8.0" &&
                    n72Sorted[4] == "0.9.0-rc.1" && n72Sorted[5] == "自定义tag",
                    "顺序=" + string.Join(" > ", n72Sorted));
                Check("2.1.0 · 插件版本列表排序：空输入与重复项不炸、去重后仍保留全部有效项",
                    PluginManager.SortVersionsNewestFirst(null).Count == 0 &&
                    PluginManager.SortVersionsNewestFirst(new[] { "1.0.0", "1.0.0", "" }).Count == 1,
                    "空=" + PluginManager.SortVersionsNewestFirst(null).Count +
                    " 去重=" + PluginManager.SortVersionsNewestFirst(new[] { "1.0.0", "1.0.0", "" }).Count);

                // ── G0. 右栏与中间那页跟着管理对象走（2.1.0：桌面版有自己的服务控制与版本卡）──
                w.ShowViewForTest("status");
                w.SetTargetForTest(true);
                var n71Desk = w.DesktopPanelStateForTest();
                bool n71DeskPanelOk = n71Desk.DesktopRunning
                    ? w.MainPanelsForTest().Running == Visibility.Visible
                    : w.MainPanelsForTest().Idle == Visibility.Visible;
                Check("2.1.0 · 切到桌面版：右栏按钮变「启动/结束/打开桌面版」、版本卡换成桌面版、中间主页换成桌面版总览",
                    n71Desk.MainBtn == "启动桌面版" && n71Desk.StopBtn == "结束桌面版" && n71Desk.OpenBtn == "打开桌面版" &&
                    n71Desk.VerCard.StartsWith("桌面版") &&
                    n71Desk.HomeCard == Visibility.Visible && n71Desk.WebCard == Visibility.Collapsed && n71DeskPanelOk,
                    $"按钮=«{n71Desk.MainBtn}/{n71Desk.StopBtn}/{n71Desk.OpenBtn}» 版本卡=«{n71Desk.VerCard}» 主页卡={n71Desk.HomeCard} Web卡={n71Desk.WebCard} 桌面版在跑={n71Desk.DesktopRunning}");

                w.SetTargetForTest(false);
                var n71Web = w.DesktopPanelStateForTest();
                // 2.3.1：按钮文案同样改成「Web 版」——「引擎」这个词用户看不懂，且与「启动桌面版」不对称。
                Check("2.1.0 · 切回 Web 版：右栏按钮与版本卡还原成 Web 版那一套，中间那页换回 Web 版状态",
                    n71Web.MainBtn == "一键启动 Web 版" && n71Web.StopBtn == "终止 Web 版" && n71Web.OpenBtn == "加载 Web 版" &&
                    n71Web.VerCard.StartsWith("DSH ") &&
                    n71Web.HomeCard == Visibility.Collapsed && n71Web.WebCard == Visibility.Visible,
                    $"按钮=«{n71Web.MainBtn}/{n71Web.StopBtn}/{n71Web.OpenBtn}» 版本卡=«{n71Web.VerCard}» 主页卡={n71Web.HomeCard} Web卡={n71Web.WebCard}");

                // ── G. 插件页：目标只有一份（_ctx + 静态镜像 + 提示同步）/ 市场开放 / 卡片同形 / 批量工具栏保留 ──
                w.ShowViewForTest("plugins");
                // 先明确站在 Web 上取一条**基线**：切回 Web 之后要还原成"和原来一样"，
                //   而不是硬写 true —— Web 下一个可更新项都没有时，「一键更新」本来就该收起。
                w.SetTargetForTest(false);
                var (n69WebToolAll, n69WebToolBar) = w.BatchToolbarVisibleForTest;
                w.SetTargetForTest(true);
                string n69PlugHintDesk = w.TargetBadgeTextForTest;
                var (n69MktOpacity, n69MktCursor) = w.MarketTabStateForTest;
                var (n69DeskToolAll, n69DeskToolBar) = w.BatchToolbarVisibleForTest;
                Check("2.0.0 · 切到桌面版：窗口目标、静态镜像、标题徽标三者一致，市场页保持可用（不透明度 1.0 / 手型光标）",
                    w.TargetForTest == GuardTarget.Desktop &&
                    MainWindow.StaticTargetForTest == GuardTarget.Desktop &&
                    n69PlugHintDesk == "桌面版" &&
                    Math.Abs(n69MktOpacity - 1.0) < 0.001 && n69MktCursor == "Hand",
                    $"目标={w.TargetForTest} 镜像={MainWindow.StaticTargetForTest} 徽标=«{n69PlugHintDesk}» 市场不透明度={n69MktOpacity:0.##} 光标={n69MktCursor}");

                var n69FixturePlugin = new PluginManager.Plugin
                {
                    Name = "dsh-selftest-fixture",
                    Version = "1.0.0",
                    Author = "自检夹具",
                    Description = "只在自检里构造的插件对象，不落盘、不安装"
                };
                int n69DeskBtnCount = w.PluginCardActionButtonCountForTest(n69FixturePlugin);
                string n69DeskNote = w.PluginCardReadOnlyNoteForTest(n69FixturePlugin);
                w.SetTargetForTest(false);
                int n69WebBtnCount = w.PluginCardActionButtonCountForTest(n69FixturePlugin);
                string n69PlugHintBack = w.TargetBadgeTextForTest;
                var (n69MktOpacityBack, n69MktCursorBack) = w.MarketTabStateForTest;
                // ★ 契约已变：1.5 那版桌面版是**只读**的（卡片零按钮 + 一句"只列出与查看"），
                //   现在桌面版有完整管理能力 —— 卡片照旧给动作按钮，与 Web 端同形。
                //   差别只在动作落到哪个 profile：桌面版经 pnpm + 直接改 package.json（见 RunPnpmIn），
                //   绝不再走那五个硬写 `plugin --profile web` 的 dsh 构造器。
                //   这条因此改为断言"两边**一致**"：桌面版不再是二等公民，但也不该比 Web 多出什么。
                Check("版本 1.5 · 桌面版插件卡片与 Web 端同形：都有动作按钮（桌面版已可全面管理），且不再挂那句只读提示",
                    n69DeskBtnCount > 0 && n69WebBtnCount > 0 &&
                    n69DeskBtnCount == n69WebBtnCount &&
                    n69DeskNote.Length == 0,
                    $"桌面版按钮={n69DeskBtnCount} · Web 按钮={n69WebBtnCount}（两边应相等且都 >0）· 只读提示=«{n69DeskNote}»（应为空）");

                Check("2.0.0 · 切回 Web：窗口目标、静态镜像、标题徽标一起还原，市场页保持可用（1.0 / 手型光标）",
                    w.TargetForTest == GuardTarget.Web &&
                    MainWindow.StaticTargetForTest == GuardTarget.Web &&
                    n69PlugHintBack == "Web 版" &&
                    Math.Abs(n69MktOpacityBack - 1.0) < 0.001 && n69MktCursorBack == "Hand",
                    $"目标={w.TargetForTest} 镜像={MainWindow.StaticTargetForTest} 徽标=«{n69PlugHintBack}» 市场不透明度={n69MktOpacityBack:0.##} 光标={n69MktCursorBack}");


        runExternalSuites();


                // ── G′. 2.0.0 全局开关：切换判据唯一一处、文字色跟随主题、桌面版不可用时置灰 ──
                {
                    string? whyWeb = w.SwitchBlockedReasonForTest(false);
                    string? whyDesk = w.SwitchBlockedReasonForTest(true);
                    bool deskFound = GuardPaths.DesktopExeFound;
                    bool busyNow = w.PluginOpInFlightForTest;
                    // 期望值按"未装 > 写操作进行中 > 可切"的优先级推出（判据唯一一处，见 SwitchBlockedReason）。
                    bool deskOk = !deskFound ? (whyDesk ?? "").Contains("未检测到 DSH 桌面版")
                                : busyNow ? (whyDesk ?? "").Contains("执行插件操作")
                                : whyDesk == null;
                    Check("2.0.0 · 全局开关判据：原地不切恒放行；切桌面版：未装→说明未检测到、写操作进行中→说明稍后再切、否则放行",
                        whyWeb == null && deskOk,
                        $"Web=«{whyWeb ?? "可切"}» 桌面=«{whyDesk ?? "可切"}» 探测到桌面版={deskFound} 写操作中={busyNow}");

                    // var (swWeb, swDesk, swDeskOpacity) = w.SwitchLabelStateForTest;
                    // Check("2.0.0 · 全局开关外观：站在 Web 时「Web」为白字（压在蓝滑块上）、「桌面」为次要文字色；桌面版未装时桌面半边半透明",
                        // swWeb == "#FFFFFFFF" && swDesk != "#FFFFFFFF" &&
                        // (deskFound ? Math.Abs(swDeskOpacity - 1.0) < 0.001 : swDeskOpacity < 0.99),
                        // $"Web 字色={swWeb} 桌面字色={swDesk} 桌面不透明度={swDeskOpacity:0.##} 探测到桌面版={deskFound}");

                    // Check("2.0.0 · LastTarget 设置值往返：只认 web / desktop，认不出的一律回落 Web（历史行为）",
                        // TargetContext.FromSetting("desktop") == GuardTarget.Desktop &&
                        // TargetContext.FromSetting(" Desktop ") == GuardTarget.Desktop &&
                        // TargetContext.FromSetting("web") == GuardTarget.Web &&
                        // TargetContext.FromSetting(null) == GuardTarget.Web &&
                        // TargetContext.FromSetting("../evil") == GuardTarget.Web &&
                        // TargetContext.ToSetting(GuardTarget.Desktop) == "desktop" &&
                        // TargetContext.ToSetting(GuardTarget.Web) == "web",
                        // $"当前设置值=«{w.LastTargetSettingForTest}»");
                }

                // ★ 双轨化深化：桌面版与 Web 端同形，批量工具栏按各自规则显隐（不按目标收起）。
                //   但**写命令必须按目标选链路**（MainWindow.PluginOps.cs 的命令构造器按 _ctx 分发），
                //   这条由下面"桌面版命令不含 --profile web"那组断言钉住。
                var (n69ToolAllBack, n69ToolBarBack) = w.BatchToolbarVisibleForTest;
                Check("版本 1.5 · 批量工具栏：桌面版与 Web 端保持一致的显隐规则，切回 Web 后按原规则还原",
                    n69ToolAllBack == n69WebToolAll && n69ToolBarBack == n69WebToolBar,
                    $"桌面版：一键更新={n69DeskToolAll} 批量框={n69DeskToolBar} · " +
                    $"切回 Web：一键更新={n69ToolAllBack}（基线 {n69WebToolAll}）批量框={n69ToolBarBack}（基线 {n69WebToolBar}）");

                // ── H. 路径页：两个桌面版输入框 + 原有四项次序纹丝未动 ──
                w.ShowViewForTest("settings");
                w.ShowSettingsTabForTest("paths");
                w.LayoutForTest(960, 640);
                PumpUntil(() => false, 300);
                double Y69(string name)
                    => w.FindName(name) is FrameworkElement fe
                        ? fe.TranslatePoint(new Point(0, 0), (UIElement)w.Content).Y
                        : double.NaN;
                // ★ 「自动探测」那颗已并入「自动配置」，只留一颗按钮（主人要求）。
                //   这条改钉两件事：① 桌面版两项仍在「自动配置」之上；② DetectDesktopButton 已不存在。
                //   ⚠ 前者是次序（可以只有一颗），后者是"真的删掉了"——只看次序的话，
                //      哪天有人把旧按钮加回来、只要它排在后面，这条照样绿（正是本项目最忌讳的假绿）。
                Check("版本 1.5 · 路径页：桌面版两项排在「自动配置」之上、原有四项次序没动，且「自动探测」那颗已并入（只剩一颗按钮）",
                    Y69("PathProfileBox") < Y69("PathExeBox") &&
                    Y69("PathExeBox") < Y69("PathLogsBox") &&
                    Y69("PathLogsBox") < Y69("PathSnapBox") &&
                    Y69("PathSnapBox") < Y69("PathDesktopInstallBox") &&
                    Y69("PathDesktopInstallBox") < Y69("PathDesktopProfileBox") &&
                    Y69("PathDesktopProfileBox") < Y69("AutoConfigButton") &&
                    w.FindName("DetectDesktopButton") == null,
                    $"引擎={Y69("PathProfileBox"):0} 程序={Y69("PathExeBox"):0} 记录={Y69("PathLogsBox"):0} 快照={Y69("PathSnapBox"):0} "
                    + $"桌面安装={Y69("PathDesktopInstallBox"):0} 桌面 profile={Y69("PathDesktopProfileBox"):0} 自动配置={Y69("AutoConfigButton"):0} · "
                    + $"自动探测按钮已移除={w.FindName("DetectDesktopButton") == null}");

                var n69InstallBox = w.FindName("PathDesktopInstallBox") as TextBox;
                var n69ProfileBox = w.FindName("PathDesktopProfileBox") as TextBox;
                Check("版本 1.5 · 路径页两个桌面版输入框里只放**真实路径**：探测不到时写空串，绝不把「未探测到」这类提示写进去（那两个框可编辑，一句提示会被 LostFocus 当成路径存下来）",
                    n69InstallBox != null && n69ProfileBox != null &&
                    string.Equals(n69InstallBox!.Text, n69Install, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(n69ProfileBox!.Text, n69Desk, StringComparison.OrdinalIgnoreCase) &&
                    !n69InstallBox.Text.Contains("未探测") && !n69ProfileBox.Text.Contains("未探测"),
                    $"安装框=«{n69InstallBox?.Text}» profile 框=«{n69ProfileBox?.Text}»");

                // ── I. 桌面版写入链路：命令不走 web 构造器、清单两处同步 ──
                //
                // 官方 dsh CLI 拒绝 desktop profile，所以桌面版的插件装卸**不能**复用那五个
                // 硬写 `--profile web` 的构造器（点了会去改另一个 profile，是本轮要根治的错配）。
                // 桌面版改走「直接改 package.json（dependencies 与 bundles 同步）+ 在 profile 里跑 pnpm」。
                string n69PnpmAdd = PluginManager.BuildPnpmAddArgs("dsh-demo-pkg", "1.2.3");
                string n69PnpmRemove = PluginManager.BuildPnpmRemoveArgs("dsh-demo-pkg");
                Check("版本 1.5 · 桌面版插件命令不走 web 构造器：不含 `--profile web`、不含 npx 前缀，且带下载来源",
                    n69PnpmAdd.Length > 0 && !n69PnpmAdd.Contains("--profile web", StringComparison.Ordinal) &&
                    n69PnpmAdd.Contains("add dsh-demo-pkg@1.2.3", StringComparison.Ordinal) &&
                    n69PnpmAdd.Contains("--registry " + Registries.For(GuardTarget.Desktop), StringComparison.Ordinal) &&
                    n69PnpmRemove.Contains("remove dsh-demo-pkg", StringComparison.Ordinal) &&
                    !n69PnpmRemove.Contains("--profile", StringComparison.Ordinal),
                    $"add=«{n69PnpmAdd}» · remove=«{n69PnpmRemove}»");

                // 非法包名必须被同一条白名单挡下（与 BuildAddArgs / BuildUninstallArgs 同口径）
                Check("版本 1.5 · 桌面版命令同样过包名白名单：非法包名一律返回空串（不拼进命令行）",
                    PluginManager.BuildPnpmAddArgs("../../etc/passwd", "1.0.0") == "" &&
                    PluginManager.BuildPnpmRemoveArgs("bad name; rm -rf /") == "",
                    $"非法 add=«{PluginManager.BuildPnpmAddArgs("../../etc/passwd", "1.0.0")}» 非法 remove=«{PluginManager.BuildPnpmRemoveArgs("bad name; rm -rf /")}»");

                // ★ 桌面版 package.json 的两处登记必须同步：dependencies 与 dsh.profile.bundles。
                //   只改一处不生效 —— 只改 dependencies 会"装了但不加载"，只改 bundles 会"清单里登记着、实际没装"。
                string n69PjDir = Path.Combine(n69Tmp, "pkgjson-probe");
                Directory.CreateDirectory(n69PjDir);
                string n69PjPath = Path.Combine(n69PjDir, "package.json");
                File.WriteAllText(n69PjPath,
                    "{\"name\":\"dsh-profile-desktop\",\"private\":true,"
                    + "\"dependencies\":{\"dshmarket\":\"1.66.5\"},"
                    + "\"dsh\":{\"profile\":{\"bundles\":[\"@deepseek-ai/dsh-base\",\"dshmarket\"]}}}",
                    new UTF8Encoding(false));

                int n69BakBeforeAdd = Directory.GetFiles(n69PjDir, "package.json.bak-*").Length;
                var (n69AddOk, n69AddDetail) = PluginManager.AddPackageEntry(n69PjDir, "dsh-new-pkg", "0.1.0", "selftest");
                int n69BakAfterAdd = Directory.GetFiles(n69PjDir, "package.json.bak-*").Length;
                string n69AfterAdd = File.Exists(n69PjPath) ? File.ReadAllText(n69PjPath) : "";
                Check("版本 1.5 · 桌面版登记插件：dependencies 与 dsh.profile.bundles **两处同步写入**（只写一处不生效）",
                    n69AddOk &&
                    n69AfterAdd.Contains("\"dsh-new-pkg\": \"0.1.0\"") &&
                    n69AfterAdd.Contains("\"dsh-new-pkg\"") &&
                    System.Text.RegularExpressions.Regex.Match(n69AfterAdd, "\"bundles\":\\s*\\[[^\\]]*\"dsh-new-pkg\"").Success,
                    $"结果={n69AddOk}（{n69AddDetail}）· 写入后={Shorten(n69AfterAdd, 200)}");

                Check("版本 1.5 · 桌面版登记插件会先备份清单（写坏可回退）",
                    n69BakAfterAdd == n69BakBeforeAdd + 1,
                    $"备份数 {n69BakBeforeAdd}→{n69BakAfterAdd}（应新增 1 份） · " +
                    $"备份文件=[{string.Join("、", Directory.GetFiles(n69PjDir, "package.json.bak-*").Select(Path.GetFileName))}]");

                var (n69RmOk, n69RmDetail) = PluginManager.RemovePackageEntry(n69PjDir, "dsh-new-pkg", "selftest");
                string n69AfterRm = File.Exists(n69PjPath) ? File.ReadAllText(n69PjPath) : "";
                Check("版本 1.5 · 桌面版卸载插件：dependencies 与 bundles 两处**同步删除**（只删一处会留下「登记还在、包已没」的残局）",
                    n69RmOk &&
                    !n69AfterRm.Contains("dsh-new-pkg") &&
                    !System.Text.RegularExpressions.Regex.Match(n69AfterRm, "\"bundles\":\\s*\\[[^\\]]*\"dsh-new-pkg\"").Success &&
                    n69AfterRm.Contains("dshmarket"),
                    $"结果={n69RmOk}（{n69RmDetail}）· 删除后={Shorten(n69AfterRm, 200)}");

                // 幂等：重复登记/删除不该报错，也不该产生多余备份
                int n69BakBeforeReAdd = Directory.GetFiles(n69PjDir, "package.json.bak-*").Length;
                var (n69AddTwice, _) = PluginManager.AddPackageEntry(n69PjDir, "dshmarket", "1.66.5", "selftest");
                int n69BakAfterReAdd = Directory.GetFiles(n69PjDir, "package.json.bak-*").Length;
                Check("版本 1.5 · 登记已存在的插件是幂等的：报成功且不重复写、不产生多余备份",
                    n69AddTwice && n69BakAfterReAdd == n69BakBeforeReAdd,
                    $"重复登记成功={n69AddTwice} · 备份数 {n69BakBeforeReAdd}→{n69BakAfterReAdd}（应不变）");

                // 坏输入：不是合法 JSON 时拒绝改写，不抛异常
                string n69BadDir = Path.Combine(n69Tmp, "pkgjson-bad");
                Directory.CreateDirectory(n69BadDir);
                File.WriteAllText(Path.Combine(n69BadDir, "package.json"), "{ not json", new UTF8Encoding(false));
                var (n69BadOk, n69BadDetail) = PluginManager.AddPackageEntry(n69BadDir, "x", "1.0.0", "selftest");
                Check("版本 1.5 · 清单读不动时拒绝改写（如实报失败，不抛异常、不把清单写坏）",
                    !n69BadOk && n69BadDetail.Length > 0,
                    $"结果={n69BadOk} 说明=«{n69BadDetail}»");

                // ── J. 两套配置：桌面版可独立设置，且不影响 Web ──
                // Current / Desktop 的 setter 都是 private，只能经 Configure* 写回；
                // 而它们的入参是"设置值"（空 = 社区镜像），地址 → 设置值 用 Resolve 的反查即可。
                string n69RegSettingBak = Registries.Current == Registries.Official ? Registries.Official : "";
                string n69RegDeskBak = Registries.Desktop;
                try
                {
                    Registries.ConfigureDesktop(Registries.Official);
                    Check("版本 1.5 · 下载来源可按目标独立：桌面版切到官方源后，Web 侧仍是原来的那一个",
                        Registries.For(GuardTarget.Desktop) == Registries.Official &&
                        Registries.For(GuardTarget.Web) == Registries.Current,
                        $"桌面版={Registries.For(GuardTarget.Desktop)} · Web={Registries.For(GuardTarget.Web)}");

                    // 未单独配置时桌面版跟随全局（默认行为必须不变）
                    Registries.ConfigureDesktop(null);
                    Check("版本 1.5 · 桌面版未单独配下载来源时跟随全局（默认行为逐字节不变）",
                        Registries.For(GuardTarget.Desktop) == Registries.Current,
                        $"桌面版={Registries.For(GuardTarget.Desktop)} 全局={Registries.Current}");
                }
                finally
                {
                    // 先让桌面版回到"跟随"，再按备份地址把全局与桌面版各自写回
                    Registries.ConfigureDesktop(null);
                    Registries.Configure(n69RegSettingBak);
                    Registries.ConfigureDesktop(n69RegDeskBak == Registries.Official ? Registries.Official : null);
                }

                int n69KeepWebBak = SnapshotManager.SettingsCache.AutoSnapshotKeep;
                int n69KeepDeskBak = SnapshotManager.SettingsCache.AutoSnapshotKeepDesktop;
                try
                {
                    SnapshotManager.SettingsCache.AutoSnapshotKeep = n69KeepWebBak;
                    SnapshotManager.SettingsCache.AutoSnapshotKeepDesktop = 0;
                    Check("版本 1.5 · 快照保留份数：桌面版未单独配置（0）时跟随全局，不会比全局删得更多",
                        SnapshotManager.SettingsCache.KeepFor(GuardTarget.Desktop) == n69KeepWebBak &&
                        SnapshotManager.SettingsCache.KeepFor(GuardTarget.Web) == n69KeepWebBak,
                        $"桌面版={SnapshotManager.SettingsCache.KeepFor(GuardTarget.Desktop)} 全局={n69KeepWebBak}");

                    SnapshotManager.SettingsCache.AutoSnapshotKeepDesktop = 7;
                    Check("版本 1.5 · 快照保留份数：桌面版单独配了就用桌面版那份，Web 侧不受影响",
                        SnapshotManager.SettingsCache.KeepFor(GuardTarget.Desktop) == 7 &&
                        SnapshotManager.SettingsCache.KeepFor(GuardTarget.Web) == n69KeepWebBak,
                        $"桌面版={SnapshotManager.SettingsCache.KeepFor(GuardTarget.Desktop)} Web={SnapshotManager.SettingsCache.KeepFor(GuardTarget.Web)}（应仍为 {n69KeepWebBak}）");
                }
                finally
                {
                    SnapshotManager.SettingsCache.AutoSnapshotKeepDesktop = n69KeepDeskBak;
                    SnapshotManager.SettingsCache.AutoSnapshotKeep = n69KeepWebBak;
                }
            }

            finally
            {
                GuardPaths.Apply(n69BakLog, n69BakSnap, n69BakProf, n69BakDeskInst, n69BakDeskProf);
                try { if (Directory.Exists(n69Tmp)) Directory.Delete(n69Tmp, true); } catch { }
            }
    }

    private static void RunPluginCmdFailureChecks(CheckFn Check, Action<string, string> Skip)
    {
            // ══════ 70. 版本 1.5 续：插件失败日志按真实链路记命令名（F-06：pnpm 链路不能被记成 npx） ══════
            // 背景（2026-11-04，第三方审计 F-06）：插件命令失败时落盘的诊断行把命令名写死成 npx，
            //   而桌面版走的其实是 pnpm 链路 ⇒ 失败日志指向的文件根本不是真正失败的那一次调用，复盘时找错地方。
            // 本节钉死两层：
            //   · 行为层：首行里的命令名由调用方传入（pnpm 就写 pnpm），函数自己不许猜；
            //   · 结构层：LogPluginCmdFailure 的函数体内不得再出现写死的 "npx" 字面量，
            //     且调用点必须把真实命令名传进来（6 处全部传 PluginCmd 里那个真实命令名 *.Exe，
            //     调用点里不许再自己手写 "npx"/"pnpm" 字面量）。
            {
                string n70Pnpm = MainWindow.PluginCmdFailureLineForTest("插件更新失败 demo", "pnpm", "--yes some/pkg");
                string n70Npx = MainWindow.PluginCmdFailureLineForTest("插件更新失败 demo", "npx", "--yes some/pkg");
                Check("版本 1.5 续 · 插件失败日志：命令名按真实链路传入 —— pnpm 链路写出的行里是 pnpm、不是 npx",
                    n70Pnpm.Contains("pnpm", StringComparison.Ordinal) &&
                    !n70Pnpm.Contains("npx", StringComparison.Ordinal) &&
                    n70Npx.Contains("npx", StringComparison.Ordinal),
                    $"pnpm 档：{n70Pnpm.Trim()}");

                string? n70ToolsPath = FindSourceFile("MainWindow.Tools.cs");
                string? n70MarketPath = FindSourceFile("MainWindow.Market.cs");
                string? n70BatchPath = FindSourceFile("MainWindow.Batch.cs");
                if (n70ToolsPath == null || n70MarketPath == null || n70BatchPath == null)
                {
                    Skip("版本 1.5 续 · 插件失败日志：LogPluginCmdFailure 里不得再写死 npx、调用点必须传真实命令名",
                        "单文件部署：读不到 MainWindow.Tools.cs / MainWindow.Market.cs / MainWindow.Batch.cs 源码 ⇒ 本条未验证");
                }
                else
                {
                    string[] n70Tools = File.ReadAllLines(n70ToolsPath);
                    string[] n70Market = File.ReadAllLines(n70MarketPath);
                    string[] n70Batch = File.ReadAllLines(n70BatchPath);

                    // 取 LogPluginCmdFailure 的函数体（从签名行到同缩进的收尾大括号）
                    int n70Def = -1;
                    for (int i = 0; i < n70Tools.Length; i++)
                    {
                        if (n70Tools[i].Contains("private static void LogPluginCmdFailure", StringComparison.Ordinal)) { n70Def = i; break; }
                    }
                    string n70Body = "";
                    if (n70Def >= 0)
                    {
                        for (int i = n70Def; i < n70Tools.Length && i < n70Def + 80; i++)
                        {
                            if (i > n70Def && n70Tools[i].Trim() == "}") break;
                            n70Body += n70Tools[i] + "\n";
                        }
                    }
                    string n70BodyCode = StripWholeCommentLines(n70Body);
                    Check("版本 1.5 续 · 插件失败日志：LogPluginCmdFailure 函数体内不再写死 npx（写死就会把 pnpm 链路误记成 npx）",
                        n70Def >= 0 &&
                        !n70BodyCode.Contains("\"npx\"", StringComparison.Ordinal) &&
                        n70BodyCode.Contains("PluginCmdFailureLineForTest(what, exe, args)", StringComparison.Ordinal),
                        n70Def >= 0 ? $"函数体里有写死的 npx：{n70BodyCode.Contains("\"npx\"", StringComparison.Ordinal)}" : "没找到 LogPluginCmdFailure 的定义");

                    // 调用点统计：Tools.cs 里 4 处、Market.cs 里 1 处、Batch.cs 里 1 处 = 6 个调用点（定义处不算）
                    // 判据收紧成"逐个调用点都必须把真实命令名带进来、且不许自己手写命令名字面量"（n70Bad==0）：
                    //   原来的"总数≥6 / cmd.Exe≥5"是聚合计数 —— 将来有人新加一个调用点、又忘了传 cmd.Exe，
                    //   总数照样 ≥6、ByExe 也可能不变 ⇒ 判据不会变红，等于放过同一类回归。
                    //   2026-11-05（F-06 收尾，小蓝纠正后）：卸载那处也改成取 UninstallCmdFor 的 cmd.Exe
                    //   （仓内唯一真相源，批量卸载本来就这么做），于是"命令名从哪来"只剩一个答案：
                    //   调用点一律传 PluginCmd.Exe；调用点里再出现 "npx"/"pnpm" 字面量就是又开了一份真相。
                    int n70Calls = 0, n70ByExe = 0, n70ByDesk = 0, n70Bad = 0, n70Literal = 0;
                    foreach (var n70File in new[] { n70Tools, n70Market, n70Batch })
                    {
                        for (int i = 0; i < n70File.Length; i++)
                        {
                            string t = n70File[i].Trim();
                            if (!t.Contains("LogPluginCmdFailure(", StringComparison.Ordinal)) continue;
                            if (t.Contains("private static void")) continue;   // 定义处不算调用点
                            n70Calls++;
                            // "命令名从哪来"只有两个合规答案：传 PluginCmd 的 .Exe（cmd.Exe / unCmd.Exe …）。
                            bool n70HasExe = t.Contains("cmd.Exe", StringComparison.Ordinal)
                                || t.Contains("Cmd.Exe", StringComparison.Ordinal);
                            if (n70HasExe) n70ByExe++;
                            if (t.Contains("deskTarget", StringComparison.Ordinal)) n70ByDesk++;
                            // 既没传 .Exe 的调用点 = 漏传（命令名自己猜/写死）。
                            if (!n70HasExe) n70Bad++;
                            // 调用点里自己手写命令名字面量 = 又开了一份真相（哪怕同时传了 .Exe）。
                            if (t.Contains("\"npx\"", StringComparison.Ordinal)
                                || t.Contains("\"pnpm\"", StringComparison.Ordinal))
                                n70Literal++;
                        }
                    }
                    Check("版本 1.5 续 · 插件失败日志：每个调用点都把真实命令名传进来了（逐点判定：6 处全传 PluginCmd 的 .Exe，调用点里不许再写死 npx/pnpm，一个都不许漏）",
                        n70Calls >= 6 && n70Bad == 0 && n70Literal == 0 && n70ByExe == n70Calls,
                        $"调用点={n70Calls} 传 .Exe={n70ByExe} 传 deskTarget={n70ByDesk} 漏传={n70Bad} 调用点里写死命令名={n70Literal}");
                }
            }

    }
}
