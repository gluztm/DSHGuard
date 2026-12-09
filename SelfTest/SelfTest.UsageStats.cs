#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using DSHGuard.Unified;

namespace DSHGuard;

public static partial class SelfTest
{
    internal static void RunUsageStatsChecks(MainWindow w, Action<string, bool, string> check, Action<string, string> skip)
    {
        // ── 1. 纯数学换算与格式化工具 ──
        check("用量统计 · 西游记换算口径与紧凑 Token 格式化",
            DshUsageStats.CalcXiyoujiBooks(0) == 0 &&
            DshUsageStats.CalcXiyoujiBooks(781_000) == 1 &&
            DshUsageStats.CalcXiyoujiBooks(5_200_000_000L) == 6658 &&
            DshUsageStats.FormatCompactTokens(500) == "500" &&
            DshUsageStats.FormatCompactTokens(438_000) == "438K" &&
            DshUsageStats.FormatCompactTokens(207_000_000) == "207M" &&
            DshUsageStats.FormatCompactTokens(5_200_000_000L) == "5.2B",
            $"5.2B -> {DshUsageStats.CalcXiyoujiBooks(5_200_000_000L)} 本《西游记》");

        double cGem = DshUsageStats.EstimateModelCostUsd("gemini-4-hydrogen-xhigh", 1000, 500, 10000, 0);
        double cCla = DshUsageStats.EstimateModelCostUsd("claude-sonnet-4", 1000, 500, 10000, 0);
        double cDs = DshUsageStats.EstimateModelCostUsd("deepseek-reasoner", 1000, 500, 10000, 0);
        double cDef = DshUsageStats.EstimateModelCostUsd("custom-unknown-model", 1000, 500, 0, 0);
        check("用量统计 · 多家族模型成本参考单价估算为有限正数",
            double.IsFinite(cGem) && cGem > 0 &&
            double.IsFinite(cCla) && cCla > 0 &&
            double.IsFinite(cDs) && cDs > 0 &&
            double.IsFinite(cDef) && cDef > 0,
            string.Create(CultureInfo.InvariantCulture, $"gem=${cGem:0.0000} cla=${cCla:0.0000} ds=${cDs:0.0000} def=${cDef:0.0000}"));

        // ── 1b. 金额计算引擎核心校验（峰谷2× / 周末节假日全谷 / 官方CNY / 倍率 / 本地免费 / 长上下文）──
        var cfgUsd = new DshUsagePricing.PricingConfig { Currency = "USD", UsdToCnyRate = 7.2, PeakPricingEnabled = true, UseOfficialCny = true };
        var cfgCny = new DshUsagePricing.PricingConfig { Currency = "CNY", UsdToCnyRate = 7.2, PeakPricingEnabled = true, UseOfficialCny = true };
        long bjtMonPeak = DateTimeOffset.Parse("2026-10-12T10:30:00+08:00", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
        long bjtMonOff = DateTimeOffset.Parse("2026-10-12T20:30:00+08:00", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
        long bjtSunNoon = DateTimeOffset.Parse("2026-10-11T10:30:00+08:00", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
        long bjtHoliday = DateTimeOffset.Parse("2026-10-01T10:30:00+08:00", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();

        var pPeak = DshUsagePricing.Calculate(new DshUsagePricing.CostInput("deepseek-official", "deepseek-v4.1-flash", 1_000_000, 1_000_000, 0, 0, bjtMonPeak), cfgUsd);
        var pOff = DshUsagePricing.Calculate(new DshUsagePricing.CostInput("deepseek-official", "deepseek-v4.1-flash", 1_000_000, 1_000_000, 0, 0, bjtMonOff), cfgUsd);
        var pSun = DshUsagePricing.Calculate(new DshUsagePricing.CostInput("deepseek-official", "deepseek-v4.1-flash", 1_000_000, 1_000_000, 0, 0, bjtSunNoon), cfgUsd);
        var pHol = DshUsagePricing.Calculate(new DshUsagePricing.CostInput("deepseek-official", "deepseek-v4.1-flash", 1_000_000, 1_000_000, 0, 0, bjtHoliday), cfgUsd);
        var pCnyOff = DshUsagePricing.Calculate(new DshUsagePricing.CostInput("deepseek-official", "deepseek-v4.1-flash", 1_000_000, 1_000_000, 0, 0, bjtMonOff), cfgCny);
        var pLocal = DshUsagePricing.Calculate(new DshUsagePricing.CostInput("ollama", "qwen3.8-max", 1_000_000, 100_000, 0, 0, bjtMonOff), cfgUsd);
        var pLongCtx = DshUsagePricing.Calculate(new DshUsagePricing.CostInput("openai", "gpt-6-astra", 300_000, 1_000, 0, 0, bjtMonOff), cfgUsd);

        var cfgHalf = new DshUsagePricing.PricingConfig { Currency = "USD", ProviderMultipliers = new(StringComparer.OrdinalIgnoreCase) { ["deepseek-official"] = 0.5 } };
        var pHalf = DshUsagePricing.Calculate(new DshUsagePricing.CostInput("deepseek-official", "deepseek-v4.1-flash", 1_000_000, 1_000_000, 0, 0, bjtMonOff), cfgHalf);

        bool pricingOk = Math.Abs(pOff.CostUsd - 0.75) < 0.0001
            && Math.Abs(pPeak.CostUsd - 1.50) < 0.0001
            && pPeak.Tier == "peak"
            && Math.Abs(pSun.CostUsd - 0.75) < 0.0001
            && Math.Abs(pHol.CostUsd - 0.75) < 0.0001
            && Math.Abs(pCnyOff.CostCny - 5.0) < 0.0001
            && pLocal.CostUsd == 0 && pLocal.IsLocal
            && Math.Abs(pHalf.CostUsd - 0.375) < 0.0001
            && pLongCtx.Tier == "longContext" && Math.Abs(pLongCtx.CostUsd - 6.075) < 0.0001;

        check("用量计费 · DeepSeek 峰谷2×/周末假日全谷/官方CNY表/倍率/本地$0/长上下文阶梯",
            pricingOk,
            string.Create(CultureInfo.InvariantCulture,
                $"off=${pOff.CostUsd:0.###} peak=${pPeak.CostUsd:0.###} cny=¥{pCnyOff.CostCny:0.##} half=${pHalf.CostUsd:0.###} local=${pLocal.CostUsd} long=${pLongCtx.CostUsd:0.###}"));

        // ── 2. 合成两会话（主会话 + 子代理 + 外部导入排除 + 历史缺口对账）──
        long fixedNow = 1_764_850_000_000L; // 固定基准毫秒，保证 24h / 7d / 30d 确定性
        string mainSessionJson = string.Create(CultureInfo.InvariantCulture, $$"""
        {
          "record": {
            "rows": {
              "workingDirectory": { "val": "D:\\Workspaces\\ProjectAlpha" },
              "identity": { "val": { "createdAt": {{fixedNow - 3_600_000L}} } },
              "sessionListMetadata": { "val": { "lastPromptAt": {{fixedNow - 1_200_000L}} } },
              "modelSelection": { "val": { "lastUsed": { "provider": "google", "model": "gemini-4-hydrogen-xhigh" } } },
              "sessionStats": { "val": { "turns": 8, "steps": 12, "decodeMs": 2000, "decodeTokens": 240, "ttftMs": 4000, "ttftSteps": 2 } },
              "tokenUsage": { "val": { "totals": { "uncachedInputTokens": 3000, "outputTokens": 1000, "cacheReadTokens": 12000, "cacheWriteTokens": 0 } } },
              "costUsage": {
                "val": {
                  "totals": { "input": 3000, "output": 1000, "cacheRead": 12000, "cacheWrite": 0 },
                  "recent": [
                    { "at": {{fixedNow - 1_800_000L}}, "fp": ["google", "gemini-4-hydrogen-xhigh", 1000, 400, 4000, 0], "cost": 0.015 },
                    { "at": {{fixedNow - 1_200_000L}}, "fp": "[\"google\",\"gemini-4-hydrogen-xhigh\",1000,300,4000,0]", "cost": 0.012 }
                  ]
                }
              }
            }
          }
        }
        """);

        string subSessionJson = string.Create(CultureInfo.InvariantCulture, $$"""
        {
          "record": {
            "rows": {
              "workingDirectory": { "val": "/home/dev/ProjectBeta" },
              "subagent": { "val": { "parentSessionId": "sess-main" } },
              "identity": { "val": { "createdAt": {{fixedNow - 5L * 86_400_000L}} } },
              "sessionListMetadata": { "val": { "lastPromptAt": {{fixedNow - 5L * 86_400_000L}} } },
              "modelSelection": { "val": { "lastUsed": { "provider": "anthropic", "model": "claude-sonnet-4" } } },
              "sessionStats": { "val": { "turns": 4, "steps": 4, "decodeMs": 1000, "decodeTokens": 80, "ttftMs": 1500, "ttftSteps": 1 } },
              "tokenUsage": { "val": { "totals": { "uncachedInputTokens": 1000, "outputTokens": 500, "cacheReadTokens": 2500, "cacheWriteTokens": 0 } } },
              "costUsage": { "val": { "totals": { "input": 1000, "output": 500, "cacheRead": 2500, "cacheWrite": 0 } } }
            }
          }
        }
        """);

        var tMain = DshUsageStats.ParseSessionProjectionJson("sess-main", mainSessionJson, fixedNow);
        var tSub = DshUsageStats.ParseSessionProjectionJson("sess-sub", subSessionJson, fixedNow - 5L * 86_400_000L);
        bool telemetryOk = tMain != null && tSub != null
            && tMain.Project == "ProjectAlpha"
            && tSub.Project == "ProjectBeta"
            && !tMain.Project.Contains('\\', StringComparison.Ordinal)
            && !tMain.Project.Contains(':', StringComparison.Ordinal)
            && !tSub.Project.Contains('/', StringComparison.Ordinal)
            && !tMain.IsSubagent
            && tSub.IsSubagent;

        var records = (tMain != null && tSub != null)
            ? new[] { tMain, tSub }
            : Array.Empty<DshUsageStats.SessionTelemetry>();
        var snapAll = DshUsageStats.BuildSnapshot(records, scannedFiles: 2, cacheHits: 0, reparsed: 2, rawRange: "all", nowMsOverride: fixedNow);
        var snapAllExplicit = DshUsageStats.BuildSnapshot(records, scannedFiles: 2, cacheHits: 2, reparsed: 0, rawRange: "all", rawProject: "all", nowMsOverride: fixedNow);
        var snap24h = DshUsageStats.BuildSnapshot(records, scannedFiles: 2, cacheHits: 2, reparsed: 0, rawRange: "24h", nowMsOverride: fixedNow);
        var snapBeta = DshUsageStats.BuildSnapshot(records, scannedFiles: 2, cacheHits: 2, reparsed: 0, rawRange: "all", rawProject: "ProjectBeta", nowMsOverride: fixedNow);

        double modelShareSum = snapAll.Models.Sum(m => m.SharePct);
        check("用量统计 · 投影解析脱敏路径（仅留目录名）+ 主/子代理占比/热力图182格/时间与项目(含 all)过滤一致",
            telemetryOk &&
            snapAll.Sessions == 2 &&
            snapAllExplicit.Sessions == 2 &&
            snapAllExplicit.Project == "all" &&
            snapAll.MainSessions == 1 &&
            snapAll.SubagentSessions == 1 &&
            snapAll.TotalTokens == 20_000 &&
            snapAll.MainPct == 80 &&
            snapAll.SubagentPct == 20 &&
            snapAll.MainPct + snapAll.SubagentPct == 100 &&
            snapAll.Heatmap.Count == 182 &&
            snapAll.Heatmap.Sum(c => c.Tokens) == 20_000 &&
            snapAll.Heatmap.Sum(c => c.Input + c.Output + c.CacheRead + c.CacheWrite) == 20_000 &&
            snapAll.Heatmap.Sum(c => c.Cost) > 0 &&
            snapAll.HourlySeries.Count == 24 &&
            Math.Abs(modelShareSum - 100.0) <= 0.5 &&
            snap24h.Sessions == 1 &&
            snapBeta.Sessions == 1 &&
            snapBeta.TopModel == "claude-sonnet-4",
            string.Create(CultureInfo.InvariantCulture,
                $"all={snapAll.Sessions}(main={snapAll.MainPct}%/sub={snapAll.SubagentPct}%) heat={snapAll.Heatmap.Count} shareSum={modelShareSum:0.0}% 24h={snap24h.Sessions} beta={snapBeta.Sessions}"));

        // ── 3. 隔离临时目录增量索引 + 共享请求日志索引 + 排除外部导入会话 ──
        string tmpRoot = Path.Combine(Path.GetTempPath(), "dshguard-usagestats-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string dshDir = Path.Combine(tmpRoot, "dsh");
            string sessDir = Path.Combine(dshDir, "storages", "session_projcache", "sessions");
            string guardStateDir = Path.Combine(dshDir, "guard-state");
            string cacheDir = Path.Combine(tmpRoot, "cache");
            Directory.CreateDirectory(sessDir);
            Directory.CreateDirectory(guardStateDir);
            Directory.CreateDirectory(cacheDir);
            File.WriteAllText(Path.Combine(sessDir, "sess-main.json"), mainSessionJson, Encoding.UTF8);

            // 写入一份带 importMeta 的外部导入会话，断言严格被 DSH-Only 过滤排除
            string importedJson = """
            {
              "record": {
                "rows": {
                  "importMeta": { "val": { "source": "external-tool" } },
                  "identity": { "val": { "createdAt": 1764840000000 } },
                  "tokenUsage": { "val": { "totals": { "uncachedInputTokens": 999999 } } }
                }
              }
            }
            """;
            File.WriteAllText(Path.Combine(sessDir, "sess-imported.json"), importedJson, Encoding.UTF8);

            // 写入共享请求索引（含一条 200 请求和一条 429 重试）
            string reqIdxJson = string.Create(CultureInfo.InvariantCulture, $$"""
            {
              "schemaVersion": 1,
              "updatedAt": "2026-12-08T00:00:00Z",
              "files": {
                "proj/sess-log-1/session.v4.jsonl.zstd": {
                  "mtimeMs": 1764849999000.9902,
                  "size": 1024,
                  "summary": {
                    "sessionId": "sess-log-1",
                    "project": "LogProj",
                    "isSubagent": false,
                    "imported": false,
                    "createdAt": {{fixedNow - 100000}}.5,
                    "lastAt": {{fixedNow - 5000}}.9902,
                    "provider": "deepseek-official",
                    "model": "deepseek-v4.1-flash",
                    "steps": 1,
                    "retryCount": 1,
                    "uncachedInput": 5000,
                    "output": 1000,
                    "cacheRead": 20000,
                    "cacheWrite": 0,
                    "totalTokens": 26000,
                    "byProviderModel": [{ "prov": "deepseek-official", "mod": "deepseek-v4.1-flash", "reqs": 1, "in": 5000, "out": 1000, "cr": 20000, "cw": 0 }],
                    "dailyBuckets": { "2025-12-04": { "tokens": 26000, "requests": 1, "input": 5000, "output": 1000, "cacheRead": 20000, "cacheWrite": 0 } },
                    "requests": [
                      { "id": "r1", "at": {{fixedNow - 5000}}.4, "sid": "sess-log-1", "proj": "LogProj", "app": "main", "prov": "deepseek-official", "mod": "deepseek-v4.1-flash", "in": 5000, "out": 1000, "cr": 20000, "cw": 0, "st": 200, "sr": "stop", "tps": 120.5, "ttft": 0.9 },
                      { "id": "r2", "at": {{fixedNow - 8000}}.6, "sid": "sess-log-1", "proj": "LogProj", "app": "main", "prov": "deepseek-official", "mod": "deepseek-v4.1-flash", "in": 0, "out": 0, "cr": 0, "cw": 0, "st": 429, "err": "RATE_LIMIT", "sr": "retry" }
                    ]
                  }
                }
              }
            }
            """);
            File.WriteAllText(Path.Combine(guardStateDir, "dsh-requests-index.v1.json"), reqIdxJson, Encoding.UTF8);

            var cold = DshUsageStats.Collect(dshDir, cacheDir, "all", "all", forceRefresh: false, nowMsOverride: fixedNow, syncViaNode: false);
            var warm = DshUsageStats.Collect(dshDir, cacheDir, "all", "all", forceRefresh: false, nowMsOverride: fixedNow, syncViaNode: false);
            bool indexSaved = File.Exists(Path.Combine(cacheDir, "usage-index.v4.json"));
            check("用量统计 · 增量索引 usage-index.v4.json + 共享请求日志融合 + 排除外部导入会话",
                indexSaved &&
                cold.ScannedFiles == 3 &&
                cold.Sessions == 2 &&
                cold.ExcludedImportedSessions == 1 &&
                cold.IndexedLogSessions == 1 &&
                cold.RequestOkCount >= 3 &&
                cold.RequestErrorCount == 1 &&
                cold.Reparsed == 2 &&
                warm.CacheHits >= 2 &&
                warm.Reparsed == 0,
                $"index={indexSaved} sess={cold.Sessions} excl={cold.ExcludedImportedSessions} ok={cold.RequestOkCount} err={cold.RequestErrorCount} coldRep={cold.Reparsed} warmRep={warm.Reparsed}");
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }

        // ── 4. 主窗导航与用量视图渲染 / 子页签切换 / 日夜主题切换回归验证 ──
        bool wasDark = ThemeManager.IsDark;
        double origW = w.Width, origH = w.Height;
        try
        {
            var navUsage = w.FindName("NavUsage") as Border;
            bool navLeftAligned = navUsage != null
                && navUsage.Child is FrameworkElement fe
                && fe.HorizontalAlignment == HorizontalAlignment.Left
                && w.NavLabelCenteredCountForTest() == 0;

            w.ShowViewForTest("usage");
            w.PrimeUsageSnapshotForTest(snapAll);
            w.LayoutForTest(1000, 660);
            int renderBeforePump = w.UsageRenderCountForTest;
            PumpUntil(() => false, 400);
            int renderAfterPump = w.UsageRenderCountForTest;
            bool noFreezeLoop = renderAfterPump == renderBeforePump;
            bool overviewRendered = w.FindName("UsageView") is UIElement uv
                && uv.Visibility == Visibility.Visible
                && w.UsageRootChildCountForTest >= 3
                && RoundBtn.FindUnroundedForTest(w).Count == 0
                && ButtonFx.UnwiredCountForTest((DependencyObject)w.Content) == 0;

            w.SetUsageSubTabForTest("requests");
            w.ResizeWindowForTest(1000, 660);
            PumpUntil(() => false, 30);
            double reqSmallH = w.UsageListScrollMaxHeightForTest;
            double reqSmallW = w.UsageListContentWidthForTest;
            w.ResizeWindowForTest(1600, 960);
            PumpUntil(() => false, 30);
            double reqLargeH = w.UsageListScrollMaxHeightForTest;
            double reqLargeW = w.UsageListContentWidthForTest;
            w.ResizeWindowForTest(1000, 660);
            PumpUntil(() => false, 30);
            bool reqsRendered = w.UsageRootChildCountForTest >= 2
                && reqLargeH >= reqSmallH + 200
                && reqLargeW >= reqSmallW + 200
                && RoundBtn.FindUnroundedForTest(w).Count == 0
                && ButtonFx.UnwiredCountForTest((DependencyObject)w.Content) == 0;

            w.SetUsageSubTabForTest("cost");
            w.SetUsageCostMetricForTest("requests");
            w.SetUsageCostMetricForTest("realtokens");
            w.SetUsageCostMetricForTest("cachehit");
            w.SetUsageCostMetricForTest("cost");
            w.ResizeWindowForTest(1000, 660);
            PumpUntil(() => false, 30);
            double costSmallH = w.UsageListScrollMaxHeightForTest;
            double costSmallW = w.UsageListContentWidthForTest;
            w.ResizeWindowForTest(1600, 960);
            PumpUntil(() => false, 30);
            double costLargeH = w.UsageListScrollMaxHeightForTest;
            double costLargeW = w.UsageListContentWidthForTest;
            w.ResizeWindowForTest(1000, 660);
            PumpUntil(() => false, 30);
            bool costRendered = w.UsageRootChildCountForTest >= 3
                && costLargeH >= costSmallH + 200
                && costLargeW >= costSmallW + 200
                && RoundBtn.FindUnroundedForTest(w).Count == 0
                && ButtonFx.UnwiredCountForTest((DependencyObject)w.Content) == 0;

            w.SetUsageSubTabForTest("models");
            w.LayoutForTest(1000, 660);
            bool modelsRendered = w.UsageRootChildCountForTest >= 2
                && RoundBtn.FindUnroundedForTest(w).Count == 0
                && ButtonFx.UnwiredCountForTest((DependencyObject)w.Content) == 0;

            w.SetUsageSubTabForTest("pricing");
            w.LayoutForTest(1000, 660);
            bool pricingRendered = w.UsageRootChildCountForTest >= 3
                && RoundBtn.FindUnroundedForTest(w).Count == 0
                && ButtonFx.UnwiredCountForTest((DependencyObject)w.Content) == 0;

            w.SetUsageSubTabForTest("overview");
            w.SetUsageDistGrainForTest("12w");
            w.LayoutForTest(1000, 660);
            bool dist12wOk = w.UsageDistBarCountForTest == 12
                && !w.UsageDistDrawerOpenForTest
                && RoundBtn.FindUnroundedForTest(w).Count == 0
                && ButtonFx.UnwiredCountForTest((DependencyObject)w.Content) == 0;

            w.SetUsageDistGrainForTest("30d");
            w.SetUsageDistMetricForTest("cost");
            string activeBarKey = snapAll.Heatmap.LastOrDefault(c => c.Tokens > 0)?.DateKey ?? snapAll.Heatmap[^1].DateKey;
            w.SelectUsageDistBarForTest(activeBarKey);
            w.ToggleUsageDistDrillForTest(true);
            w.ToggleUsageScopeForTest(true);
            w.LayoutForTest(1000, 660);
            bool distDrawerOk = w.UsageDistBarCountForTest == 30
                && w.UsageDistDrawerOpenForTest
                && w.UsageDistDrillOpenForTest
                && w.UsageScopeOpenForTest
                && !ContainsTextInSubtree(w.FindName("UsageRoot") as DependencyObject, "西游记")
                && RoundBtn.FindUnroundedForTest(w).Count == 0
                && ButtonFx.UnwiredCountForTest((DependencyObject)w.Content) == 0;

            w.SelectUsageDistBarForTest("");
            w.ToggleUsageScopeForTest(false);
            w.SetUsageDistMetricForTest("tokens");
            w.ApplyThemeForTest(false);
            w.LayoutForTest(1000, 660);
            bool lightOk = w.UsageRootChildCountForTest >= 3
                && RoundBtn.FindUnroundedForTest(w).Count == 0
                && ButtonFx.UnwiredCountForTest((DependencyObject)w.Content) == 0;
            w.ApplyThemeForTest(true);
            w.LayoutForTest(1000, 660);
            bool darkOk = w.UsageRootChildCountForTest >= 3
                && RoundBtn.FindUnroundedForTest(w).Count == 0
                && ButtonFx.UnwiredCountForTest((DependencyObject)w.Content) == 0;

            bool logsRemovedAndDiagKept = w.FindName("NavLogs") == null
                && w.FindName("LogsView") == null
                && w.FindName("PathsOpenLogDirBtn") != null
                && w.FindName("PathsExportDiagBtn") != null;

            check("用量统计 · 无死循环重绘 + 五视图/互动柱状分布抽屉(12w/30d+L1/L2/L3)/日夜主题/零未圆角/零漏动效 + 精简日志保留路径诊断按钮",
                navLeftAligned && noFreezeLoop && overviewRendered && dist12wOk && distDrawerOk && reqsRendered && costRendered && modelsRendered && pricingRendered && lightOk && darkOk && logsRemovedAndDiagKept,
                $"nav={navLeftAligned} noLoop={noFreezeLoop}({renderBeforePump}->{renderAfterPump}) ov={overviewRendered} d12={dist12wOk} drw={distDrawerOk} req={reqsRendered}({reqSmallH:0}x{reqSmallW:0}->{reqLargeH:0}x{reqLargeW:0}) cost={costRendered}({costSmallH:0}x{costSmallW:0}->{costLargeH:0}x{costLargeW:0}) mod={modelsRendered} prc={pricingRendered} light={lightOk} dark={darkOk}");
        }
        finally
        {
            w.ResizeWindowForTest(origW, origH);
            w.ApplyThemeForTest(wasDark);
            w.ShowViewForTest("status");
        }
    }

    private static bool ContainsTextInSubtree(DependencyObject? root, string needle)
    {
        if (root == null) return false;
        if (root is TextBlock tb && tb.Text.Contains(needle, StringComparison.Ordinal)) return true;
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            if (ContainsTextInSubtree(System.Windows.Media.VisualTreeHelper.GetChild(root, i), needle))
                return true;
        }
        return false;
    }
}
