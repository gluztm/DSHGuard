#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace DSHGuard.Unified;

internal static partial class DshUsageStats
{
    internal static UsageSnapshot Collect(
        string? dshHome = null,
        string? cacheDir = null,
        string? range = "all",
        string? project = null,
        bool forceRefresh = false,
        int limitLogs = 200,
        long? nowMsOverride = null,
        bool syncViaNode = false,
        DshUsagePricing.PricingConfig? pricingConfigOverride = null)
    {
        string home = string.IsNullOrWhiteSpace(dshHome) ? GuardPaths.DshHome : dshHome;
        string cDir = string.IsNullOrWhiteSpace(cacheDir) ? GuardPaths.CacheDir : cacheDir;
        if (syncViaNode) TrySyncRequestIndexViaNode(home, forceRefresh);

        string sessionsDir = Path.Combine(home, "storages", "session_projcache", "sessions");
        string indexPath = Path.Combine(cDir, "usage-index.v4.json");

        var projRecords = new List<SessionTelemetry>();
        int scannedProjFiles = 0, cacheHits = 0, reparsed = 0, excludedImported = 0;

        if (Directory.Exists(sessionsDir))
        {
            CachedIndex? prevIndex = null;
            if (!forceRefresh && File.Exists(indexPath))
            {
                try
                {
                    string rawIdx = AtomicFile.ReadAllTextWithBackup(indexPath, s => s.TrimEnd().EndsWith('}'), out _);
                    if (!string.IsNullOrWhiteSpace(rawIdx))
                    {
                        var parsed = JsonSerializer.Deserialize<CachedIndex>(rawIdx, CacheJsonOpts);
                        if (parsed != null && parsed.SchemaVersion == IndexSchemaVersion)
                            prevIndex = parsed;
                    }
                }
                catch { }
            }

            var prevMap = prevIndex?.Sessions ?? new Dictionary<string, CachedEntry>(StringComparer.Ordinal);
            var nextMap = new Dictionary<string, CachedEntry>(StringComparer.Ordinal);
            bool dirty = false;

            foreach (string fullPath in Directory.EnumerateFiles(sessionsDir, "*.json", SearchOption.TopDirectoryOnly))
            {
                scannedProjFiles++;
                try
                {
                    var fi = new FileInfo(fullPath);
                    if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxProjectionBytes) continue;
                    string id = Path.GetFileNameWithoutExtension(fi.Name);
                    long ticks = fi.LastWriteTimeUtc.Ticks;

                    if (prevMap.TryGetValue(id, out var cached) && cached.MtimeTicks == ticks && cached.Size == fi.Length)
                    {
                        nextMap[id] = cached;
                        if (cached.Summary.Imported) excludedImported++;
                        else projRecords.Add(cached.Summary);
                        cacheHits++;
                        continue;
                    }

                    long mtimeMs = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                    string rawJson = File.ReadAllText(fullPath);
                    var parsedRec = ParseSessionProjectionJson(id, rawJson, mtimeMs);
                    if (parsedRec == null) continue;

                    nextMap[id] = new CachedEntry { MtimeTicks = ticks, Size = fi.Length, Summary = parsedRec };
                    if (parsedRec.Imported) excludedImported++;
                    else projRecords.Add(parsedRec);
                    reparsed++;
                    dirty = true;
                }
                catch { }
            }

            if (!dirty && prevMap.Count != nextMap.Count) dirty = true;
            if (dirty)
            {
                try
                {
                    Directory.CreateDirectory(cDir);
                    var nextIndex = new CachedIndex
                    {
                        SchemaVersion = IndexSchemaVersion,
                        UpdatedAt = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                        Sessions = nextMap,
                    };
                    AtomicFile.WriteAllText(indexPath, JsonSerializer.Serialize(nextIndex, CacheJsonOpts), new UTF8Encoding(false), keepBackup: false);
                }
                catch { }
            }
        }

        var (logSessions, scannedIdxFiles, excludedIdx) = LoadSharedRequestsIndex(home);
        excludedImported += excludedIdx;

        // Merge raw Zstd log sessions + archived projcache sessions cleanly (no double-counting).
        var projById = new Dictionary<string, SessionTelemetry>(StringComparer.Ordinal);
        foreach (var p in projRecords)
        {
            string normId = NormalizeSessionIdKey(p.Id);
            if (!projById.ContainsKey(normId)) projById[normId] = p;
        }

        var merged = new List<SessionTelemetry>();
        var coveredIds = new HashSet<string>(StringComparer.Ordinal);
        int indexedLogSessions = 0;
        foreach (var ls in logSessions)
        {
            if (ls.TotalTokens <= 0 && ls.RecentSteps.Count == 0) continue;
            string normId = NormalizeSessionIdKey(ls.Id);
            coveredIds.Add(normId);
            indexedLogSessions++;
            if (projById.TryGetValue(normId, out var pm))
            {
                if (ls.Project == "未分类" && !string.IsNullOrEmpty(pm.Project) && pm.Project != "未分类")
                    ls.Project = pm.Project;
                if (pm.IsSubagent) ls.IsSubagent = true;
            }
            foreach (var r in ls.RecentSteps)
            {
                if (!string.Equals(r.AppKind, "compaction", StringComparison.Ordinal))
                    r.AppKind = ls.IsSubagent ? "subagent" : "main";
            }
            merged.Add(ls);
        }

        foreach (var p in projRecords)
        {
            string normId = NormalizeSessionIdKey(p.Id);
            if (!coveredIds.Contains(normId)) merged.Add(p);
        }

        var pricingCfg = pricingConfigOverride ?? DshUsagePricing.Load(home);
        return BuildSnapshot(
            merged,
            scannedFiles: scannedProjFiles + scannedIdxFiles,
            cacheHits: cacheHits + scannedIdxFiles,
            reparsed: reparsed,
            rawRange: range,
            rawProject: project,
            limitLogs: limitLogs,
            nowMsOverride: nowMsOverride,
            pricingConfig: pricingCfg,
            excludedImportedSessions: excludedImported,
            indexedLogSessions: indexedLogSessions);
    }

    internal static UsageSnapshot BuildSnapshot(
        IReadOnlyList<SessionTelemetry> records,
        int scannedFiles = 0,
        int cacheHits = 0,
        int reparsed = 0,
        string? rawRange = "all",
        string? rawProject = null,
        int limitLogs = 200,
        long? nowMsOverride = null,
        DshUsagePricing.PricingConfig? pricingConfig = null,
        int excludedImportedSessions = 0,
        int indexedLogSessions = 0)
    {
        var cfg = DshUsagePricing.Sanitize(pricingConfig);
        string range = NormalizeRange(rawRange);
        string rawProjTrim = (rawProject ?? "").Trim();
        string projectFilter = (rawProjTrim.Length == 0
            || rawProjTrim.Equals("all", StringComparison.OrdinalIgnoreCase)
            || rawProjTrim == "*"
            || rawProjTrim == "全部"
            || rawProjTrim == "全部项目")
            ? ""
            : rawProjTrim;
        long nowMs = nowMsOverride ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int clampedLimit = Math.Clamp(limitLogs, 10, 500);

        var activeRecords = records.Where(r => !r.Imported).ToList();

        var projCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in activeRecords)
        {
            projCounts.TryGetValue(r.Project, out int c);
            projCounts[r.Project] = c + 1;
        }
        var projects = projCounts
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new ProjectOption(kv.Key, kv.Value))
            .ToList();

        var projectRecords = projectFilter.Length > 0
            ? activeRecords.Where(r => string.Equals(r.Project, projectFilter, StringComparison.Ordinal)).ToList()
            : activeRecords;

        long cutoffMs = range switch
        {
            "24h" => nowMs - 24L * 3_600_000L,
            "7d" => nowMs - 7L * 86_400_000L,
            "30d" => nowMs - 30L * 86_400_000L,
            _ => 0L,
        };
        string cutoffDayKey = cutoffMs > 0 ? LocalDateKey(cutoffMs) : "";

        var filtered = cutoffMs > 0
            ? projectRecords.Where(r => r.LastAt >= cutoffMs).ToList()
            : projectRecords;

        int sessions = 0, mainSessions = 0, subagentSessions = 0;
        long messages = 0, totalRequests = 0, totalTokens = 0, mainTokens = 0, subagentTokens = 0;
        long uncachedInput = 0, outputTokens = 0, cacheReadTokens = 0, cacheWriteTokens = 0, realConsumed = 0;
        double totalCostUsd = 0, totalCostCny = 0, displayTotalCost = 0;
        int requestOkCount = 0, requestErrorCount = 0;

        var activeDays = new HashSet<string>(StringComparer.Ordinal);
        var heatmapDaily = new Dictionary<string, DailyBucket>(StringComparer.Ordinal);
        var dailyFiltered = new Dictionary<string, ChartAccum>(StringComparer.Ordinal);
        var providerAgg = new Dictionary<string, GroupAccum>(StringComparer.Ordinal);
        var modelAgg = new Dictionary<string, GroupAccum>(StringComparer.Ordinal);
        var allRequests = new List<RequestRow>();

        var heatmapSrc = string.Equals(range, "all", StringComparison.Ordinal) ? projectRecords : filtered;
        foreach (var s in heatmapSrc)
        {
            foreach (var kv in s.DailyBuckets)
            {
                if (cutoffDayKey.Length > 0 && string.CompareOrdinal(kv.Key, cutoffDayKey) < 0) continue;
                if (!heatmapDaily.TryGetValue(kv.Key, out var b))
                {
                    b = new DailyBucket();
                    heatmapDaily[kv.Key] = b;
                }
                b.Tokens += kv.Value.Tokens;
                b.Requests += kv.Value.Requests;
                b.Input += kv.Value.Input;
                b.Output += kv.Value.Output;
                b.CacheRead += kv.Value.CacheRead;
                b.CacheWrite += kv.Value.CacheWrite;
            }
        }

        // End hour bounds for 24h series
        var nowLocalOffset = DateTimeOffset.FromUnixTimeMilliseconds(nowMs).ToLocalTime();
        var endHour = new DateTimeOffset(nowLocalOffset.Year, nowLocalOffset.Month, nowLocalOffset.Day, nowLocalOffset.Hour, 0, 0, nowLocalOffset.Offset);
        long endHourMs = endHour.ToUnixTimeMilliseconds();
        long startHourMs = endHourMs - 23L * 3_600_000L;
        var hourlyOrder = new List<ChartAccum>(24);
        var hourlyMap = new Dictionary<string, ChartAccum>(24, StringComparer.Ordinal);
        for (int i = 0; i < 24; i++)
        {
            long hMs = startHourMs + i * 3_600_000L;
            var hDt = DateTimeOffset.FromUnixTimeMilliseconds(hMs).ToLocalTime();
            string k = hDt.ToString("yyyy-MM-dd HH:00", CultureInfo.InvariantCulture);
            var ca = new ChartAccum { Key = k, Label = hDt.ToString("HH:00", CultureInfo.InvariantCulture) };
            hourlyOrder.Add(ca);
            hourlyMap[k] = ca;
        }
        long effHourStart = Math.Max(startHourMs, cutoffMs);

        foreach (var s in filtered)
        {
            sessions++;
            if (s.IsSubagent) subagentSessions++;
            else mainSessions++;

            long stCount = s.Steps > 0 ? s.Steps : s.Turns;
            messages += stCount;
            totalRequests += stCount;
            totalTokens += s.TotalTokens;
            if (s.IsSubagent) subagentTokens += s.TotalTokens;
            else mainTokens += s.TotalTokens;

            uncachedInput += s.UncachedInput;
            outputTokens += s.Output;
            cacheReadTokens += s.CacheRead;
            cacheWriteTokens += s.CacheWrite;
            realConsumed += s.RealConsumedTokens;

            // Price per step under current PricingConfig
            var reqByPm = new Dictionary<string, (string Prov, string Mod, long Reqs, long In, long Out, long Cr, long Cw, double Usd, double Cny, double Disp)>(StringComparer.Ordinal);
            var reqDayCost = new Dictionary<string, double>(StringComparer.Ordinal);
            long coveredReqTokens = 0;
            double sessionReqUsd = 0, sessionReqCny = 0, sessionReqDisp = 0;

            foreach (var st in s.RecentSteps)
            {
                long stAt = st.At > 0 ? st.At : s.LastAt;
                bool isErr = string.Equals(st.StopReason, "retry", StringComparison.Ordinal) || st.StatusCode >= 400 || st.StatusCode == 0;
                if (string.Equals(st.StopReason, "retry", StringComparison.Ordinal))
                {
                    if (cutoffMs <= 0 || stAt >= cutoffMs)
                    {
                        requestErrorCount++;
                        string retryLabel = st.StatusCode > 0
                            ? string.Create(CultureInfo.InvariantCulture, $"HTTP {st.StatusCode}")
                            : (!string.IsNullOrEmpty(st.ErrorCode) ? $"重试 ({st.ErrorCode})" : "重试");
                        allRequests.Add(new RequestRow(
                            At: stAt,
                            Source: FormatAppSourceLabel(st.AppKind),
                            Provider: st.Provider,
                            Model: st.Model,
                            Cost: 0,
                            CostEstimated: false,
                            Input: 0,
                            Output: 0,
                            CacheRead: 0,
                            TokPerSec: 0,
                            TtftSec: 0,
                            Id: st.Id,
                            SessionId: s.Id,
                            Project: s.Project,
                            AppKind: st.AppKind,
                            StatusCode: st.StatusCode,
                            StopReason: st.StopReason,
                            ErrorCode: st.ErrorCode,
                            Tier: "retry",
                            TierLabel: retryLabel,
                            Multiplier: 1.0,
                            RateSummary: "重试/未计费",
                            DurationSec: st.DurationSec));
                    }
                    continue;
                }

                var calc = DshUsagePricing.Calculate(
                    new DshUsagePricing.CostInput(st.Provider, st.Model, st.Input, st.Output, st.CacheRead, st.CacheWrite, stAt),
                    cfg);

                sessionReqUsd += calc.CostUsd;
                sessionReqCny += calc.CostCny;
                sessionReqDisp += calc.DisplayCost;
                coveredReqTokens += st.Input + st.Output + st.CacheRead + st.CacheWrite;

                string dk = LocalDateKey(stAt);
                if (!string.IsNullOrEmpty(dk))
                {
                    reqDayCost.TryGetValue(dk, out double prevDc);
                    reqDayCost[dk] = prevDc + calc.DisplayCost;
                }

                string pmKey = st.Provider + "\0" + st.Model;
                reqByPm.TryGetValue(pmKey, out var curPm);
                reqByPm[pmKey] = (st.Provider, st.Model, curPm.Reqs + 1, curPm.In + st.Input, curPm.Out + st.Output, curPm.Cr + st.CacheRead, curPm.Cw + st.CacheWrite, curPm.Usd + calc.CostUsd, curPm.Cny + calc.CostCny, curPm.Disp + calc.DisplayCost);

                if (stAt >= effHourStart && stAt <= nowMs + 60_000L && hourlyMap.TryGetValue(FormatHourKey(stAt), out var hb))
                {
                    hb.Cost += calc.DisplayCost;
                    hb.Requests += string.Equals(st.StopReason, "summary", StringComparison.Ordinal) ? Math.Max(1, s.Steps) : 1;
                    hb.Tokens += st.Input + st.Output + st.CacheRead + st.CacheWrite;
                    hb.RealConsumedTokens += st.Input + st.Output + st.CacheWrite;
                    hb.UncachedInput += st.Input;
                    hb.Output += st.Output;
                    hb.CacheRead += st.CacheRead;
                    hb.CacheWrite += st.CacheWrite;
                }

                if (cutoffMs <= 0 || stAt >= cutoffMs)
                {
                    if (isErr) requestErrorCount++;
                    else requestOkCount++;
                    allRequests.Add(new RequestRow(
                        At: stAt,
                        Source: FormatAppSourceLabel(st.AppKind),
                        Provider: st.Provider,
                        Model: st.Model,
                        Cost: Math.Round(calc.DisplayCost, 4),
                        CostEstimated: calc.IsEstimated,
                        Input: st.Input,
                        Output: st.Output,
                        CacheRead: st.CacheRead,
                        TokPerSec: st.TokPerSec,
                        TtftSec: st.TtftSec,
                        Id: st.Id,
                        SessionId: s.Id,
                        Project: s.Project,
                        AppKind: st.AppKind,
                        StatusCode: st.StatusCode,
                        StopReason: st.StopReason,
                        ErrorCode: st.ErrorCode,
                        CacheWrite: st.CacheWrite,
                        ReasoningTokens: st.ReasoningTokens,
                        CostUsd: Math.Round(calc.CostUsd, 6),
                        CostCny: Math.Round(calc.CostCny, 6),
                        Tier: calc.Tier,
                        TierLabel: calc.TierLabel,
                        Multiplier: calc.Multiplier,
                        RateSummary: calc.RateSummary,
                        InputCost: calc.InputCost,
                        OutputCost: calc.OutputCost,
                        CacheReadCost: calc.CacheReadCost,
                        CacheWriteCost: calc.CacheWriteCost,
                        CacheSaved: calc.CacheSavedDisplay,
                        DurationSec: st.DurationSec));
                }
            }

            // Session-level cost aggregation (prefer exact per-request sum when full steps present; else ByProviderModel)
            double sessionUsd = 0, sessionCny = 0, sessionDisp = 0;
            var pmRowsForSession = new List<(string Prov, string Mod, long Reqs, long In, long Out, long Cr, long Cw, double Usd, double Cny, double Disp)>();
            if (s.FromRawLog && reqByPm.Count > 0 && s.TotalTokens <= coveredReqTokens)
            {
                sessionUsd = sessionReqUsd;
                sessionCny = sessionReqCny;
                sessionDisp = sessionReqDisp;
                pmRowsForSession.AddRange(reqByPm.Values);
            }
            else
            {
                long sessionPmTok = 0;
                foreach (var pm in s.ByProviderModel) sessionPmTok += pm.Input + pm.Output + pm.CacheRead + pm.CacheWrite;
                foreach (var pm in s.ByProviderModel)
                {
                    var calc = DshUsagePricing.Calculate(
                        new DshUsagePricing.CostInput(pm.Provider, pm.Model, pm.Input, pm.Output, pm.CacheRead, pm.CacheWrite, s.LastAt),
                        cfg);
                    long pmTok = pm.Input + pm.Output + pm.CacheRead + pm.CacheWrite;
                    double ratio = sessionPmTok > 0 ? (double)pmTok / sessionPmTok : 1.0;
                    long pmReqs = pm.Requests > 0 ? pm.Requests : Math.Max(1, (long)Math.Round(Math.Max(1, s.Steps) * ratio));
                    sessionUsd += calc.CostUsd;
                    sessionCny += calc.CostCny;
                    sessionDisp += calc.DisplayCost;
                    pmRowsForSession.Add((pm.Provider, pm.Model, pmReqs, pm.Input, pm.Output, pm.CacheRead, pm.CacheWrite, calc.CostUsd, calc.CostCny, calc.DisplayCost));
                }
                if (s.RecentSteps.Count == 0 && s.LastAt >= effHourStart && s.TotalTokens > 0 && hourlyMap.TryGetValue(FormatHourKey(s.LastAt), out var hb))
                {
                    hb.Cost += sessionDisp;
                    hb.Requests += s.Steps;
                    hb.Tokens += s.TotalTokens;
                    hb.RealConsumedTokens += s.RealConsumedTokens;
                    hb.UncachedInput += s.UncachedInput;
                    hb.Output += s.Output;
                    hb.CacheRead += s.CacheRead;
                    hb.CacheWrite += s.CacheWrite;
                }
            }

            totalCostUsd += sessionUsd;
            totalCostCny += sessionCny;
            displayTotalCost += sessionDisp;

            long totalBucketTok = 0;
            foreach (var dv in s.DailyBuckets.Values) totalBucketTok += dv.Tokens;
            foreach (var kv in s.DailyBuckets)
            {
                if (cutoffDayKey.Length > 0 && string.CompareOrdinal(kv.Key, cutoffDayKey) < 0) continue;
                if (kv.Value.Tokens > 0 || kv.Value.Requests > 0)
                {
                    activeDays.Add(kv.Key);
                    if (!dailyFiltered.TryGetValue(kv.Key, out var ca))
                    {
                        ca = new ChartAccum { Key = kv.Key, Label = kv.Key.Length >= 10 ? kv.Key.Substring(5) : kv.Key };
                        dailyFiltered[kv.Key] = ca;
                    }
                    double dayCost = reqDayCost.TryGetValue(kv.Key, out double exactDc) && exactDc > 0
                        ? exactDc
                        : (totalBucketTok > 0 ? sessionDisp * (kv.Value.Tokens / (double)totalBucketTok) : sessionDisp);
                    ca.Cost += dayCost;
                    ca.Requests += kv.Value.Requests;
                    ca.Tokens += kv.Value.Tokens;
                    ca.UncachedInput += kv.Value.Input;
                    ca.Output += kv.Value.Output;
                    ca.CacheRead += kv.Value.CacheRead;
                    ca.CacheWrite += kv.Value.CacheWrite;
                    ca.RealConsumedTokens += kv.Value.Input + kv.Value.Output + kv.Value.CacheWrite;
                }
            }

            long pmTotalTok = 0;
            foreach (var pm in pmRowsForSession) pmTotalTok += pm.In + pm.Out + pm.Cr + pm.Cw;
            foreach (var pm in pmRowsForSession)
            {
                long pmTok = pm.In + pm.Out + pm.Cr + pm.Cw;
                double ratio = pmTotalTok > 0 ? (double)pmTok / pmTotalTok : 1.0;

                if (!providerAgg.TryGetValue(pm.Prov, out var pAcc))
                {
                    pAcc = new GroupAccum { Provider = pm.Prov };
                    providerAgg[pm.Prov] = pAcc;
                }
                pAcc.Requests += pm.Reqs;
                pAcc.Input += pm.In;
                pAcc.Output += pm.Out;
                pAcc.CacheRead += pm.Cr;
                pAcc.CacheWrite += pm.Cw;
                pAcc.TotalTokens += pmTok;
                pAcc.RealConsumedTokens += pm.In + pm.Out + pm.Cw;
                pAcc.Cost += pm.Disp;
                pAcc.CostUsd += pm.Usd;
                pAcc.CostCny += pm.Cny;
                pAcc.DecodeMs += s.DecodeMs * ratio;
                pAcc.DecodeTokens += (long)Math.Round(s.DecodeTokens * ratio);
                pAcc.TtftMs += s.TtftMs * ratio;
                pAcc.TtftSteps += s.TtftSteps * ratio;

                if (!modelAgg.TryGetValue(pm.Mod, out var mAcc))
                {
                    mAcc = new GroupAccum { Model = pm.Mod, Provider = pm.Prov };
                    modelAgg[pm.Mod] = mAcc;
                }
                mAcc.Requests += pm.Reqs;
                mAcc.Input += pm.In;
                mAcc.Output += pm.Out;
                mAcc.CacheRead += pm.Cr;
                mAcc.CacheWrite += pm.Cw;
                mAcc.TotalTokens += pmTok;
                mAcc.RealConsumedTokens += pm.In + pm.Out + pm.Cw;
                mAcc.Cost += pm.Disp;
                mAcc.CostUsd += pm.Usd;
                mAcc.CostCny += pm.Cny;
                mAcc.DecodeMs += s.DecodeMs * ratio;
                mAcc.DecodeTokens += (long)Math.Round(s.DecodeTokens * ratio);
                mAcc.TtftMs += s.TtftMs * ratio;
                mAcc.TtftSteps += s.TtftSteps * ratio;
            }
        }

        allRequests.Sort((a, b) => b.At.CompareTo(a.At));
        var recentRequests = allRequests.Count > clampedLimit ? allRequests.Take(clampedLimit).ToList() : allRequests.ToList();
        var retainedAllRequests = allRequests.Count > 5000 ? allRequests.Take(5000).ToList() : allRequests;

        List<GroupRow> FinalizeGroups(IEnumerable<GroupAccum> accs, bool includeModel) =>
            accs.Select(g =>
            {
                long denom = g.Input + g.CacheRead;
                double hit = denom > 0 ? Math.Round((g.CacheRead / (double)denom) * 100.0, 1) : 0;
                double share = totalTokens > 0 ? Math.Round((g.TotalTokens / (double)totalTokens) * 100.0, 1) : 0;
                double spd = g.DecodeMs > 0 && g.DecodeTokens > 0 ? Math.Round((g.DecodeTokens * 1000.0) / g.DecodeMs, 1) : 0;
                double ttft = g.TtftSteps > 0 && g.TtftMs > 0 ? Math.Round((g.TtftMs / g.TtftSteps) / 1000.0, 2) : 0;
                double mult = cfg.ProviderMultipliers.TryGetValue(DshUsagePricing.NormalizeProviderKey(g.Provider), out double pm) ? pm : 1.0;
                return new GroupRow(g.Provider, includeModel ? g.Model : "", g.Requests, g.Input, g.Output, g.CacheRead, g.CacheWrite, g.TotalTokens, g.RealConsumedTokens, share, Math.Round(g.Cost, 4), hit, spd, ttft, Math.Round(g.CostUsd, 4), Math.Round(g.CostCny, 4), mult);
            })
            .OrderByDescending(g => g.TotalTokens)
            .ThenByDescending(g => g.Requests)
            .ToList();

        var providers = FinalizeGroups(providerAgg.Values, false);
        var models = FinalizeGroups(modelAgg.Values, true);
        string topModel = models.Count > 0 ? models[0].Model : "—";

        long totalDenom = uncachedInput + cacheReadTokens;
        double cacheHitRate = totalDenom > 0 ? Math.Round((cacheReadTokens / (double)totalDenom) * 100.0, 1) : 0;
        int mainPct = totalTokens > 0 ? (int)Math.Round((mainTokens / (double)totalTokens) * 100.0) : 100;
        int subPct = totalTokens > 0 ? Math.Max(0, 100 - mainPct) : 0;
        string costMode = cfg.PeakPricingEnabled ? "peak-aware" : "flat";

        var todayLocal = DateTimeOffset.FromUnixTimeMilliseconds(nowMs).ToLocalTime().Date;
        var heatmap = new List<HeatmapCell>(182);
        long maxHm = 0;
        var rawHm = new List<(string Key, int M, int D, long Tok, long Req, double Cost, long In, long Out, long Cr, long Cw)>(182);
        for (int i = 181; i >= 0; i--)
        {
            var dt = todayLocal.AddDays(-i);
            string k = dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            heatmapDaily.TryGetValue(k, out var b);
            dailyFiltered.TryGetValue(k, out var df);
            long tok = b?.Tokens ?? 0;
            long req = b?.Requests ?? 0;
            double cost = Math.Round(df?.Cost ?? 0, 4);
            long inp = b?.Input ?? df?.UncachedInput ?? 0;
            long outp = b?.Output ?? df?.Output ?? 0;
            long cr = b?.CacheRead ?? df?.CacheRead ?? 0;
            long cw = b?.CacheWrite ?? df?.CacheWrite ?? 0;
            if (tok > maxHm) maxHm = tok;
            rawHm.Add((k, dt.Month, dt.Day, tok, req, cost, inp, outp, cr, cw));
        }
        foreach (var item in rawHm)
        {
            int level = 0;
            if (item.Tok > 0 && maxHm > 0)
            {
                double ratio = item.Tok / (double)maxHm;
                level = ratio >= 0.72 ? 4 : ratio >= 0.42 ? 3 : ratio >= 0.16 ? 2 : 1;
            }
            heatmap.Add(new HeatmapCell(item.Key, item.M, item.D, $"{item.M}月{item.D}日", item.Tok, item.Req, level, item.Cost, item.In, item.Out, item.Cr, item.Cw));
        }

        var hourlySeries = hourlyOrder.Select(b =>
        {
            long d = b.UncachedInput + b.CacheRead;
            return new ChartPoint(b.Key, b.Label, Math.Round(b.Cost, 4), b.Requests, b.Tokens, b.RealConsumedTokens, d > 0 ? Math.Round((b.CacheRead / (double)d) * 100.0, 1) : 0, b.UncachedInput, b.Output, b.CacheRead, b.CacheWrite);
        }).ToList();

        var dailySeries = dailyFiltered.Values
            .OrderBy(d => d.Key, StringComparer.Ordinal)
            .TakeLast(30)
            .Select(d =>
            {
                long dm = d.UncachedInput + d.CacheRead;
                return new ChartPoint(d.Key, d.Label, Math.Round(d.Cost, 4), d.Requests, d.Tokens, d.RealConsumedTokens, dm > 0 ? Math.Round((d.CacheRead / (double)dm) * 100.0, 1) : 0, d.UncachedInput, d.Output, d.CacheRead, d.CacheWrite);
            })
            .ToList();

        return new UsageSnapshot(
            Range: range,
            Project: projectFilter.Length == 0 ? "all" : projectFilter,
            Projects: projects,
            ScannedFiles: scannedFiles,
            CacheHits: cacheHits,
            Reparsed: reparsed,
            Sessions: sessions,
            MainSessions: mainSessions,
            SubagentSessions: subagentSessions,
            Messages: messages,
            TotalTokens: totalTokens,
            MainPct: mainPct,
            SubagentPct: subPct,
            ActiveDays: activeDays.Count,
            CacheHitRate: cacheHitRate,
            TopModel: topModel,
            XiyoujiBooks: CalcXiyoujiBooks(totalTokens),
            TotalCostUsd: Math.Round(totalCostUsd, 4),
            CostMode: costMode,
            TotalRequests: totalRequests,
            RealConsumedTokens: realConsumed,
            Heatmap: heatmap,
            HourlySeries: hourlySeries,
            DailySeries: dailySeries,
            RecentRequests: recentRequests,
            Providers: providers,
            Models: models,
            Currency: cfg.Currency,
            CurrencySymbol: cfg.Currency == "CNY" ? "¥" : "$",
            UsdToCnyRate: cfg.UsdToCnyRate,
            PeakPricingEnabled: cfg.PeakPricingEnabled,
            DisplayTotalCost: Math.Round(displayTotalCost, 4),
            TotalCostCny: Math.Round(totalCostCny, 4),
            RequestOkCount: requestOkCount,
            RequestErrorCount: requestErrorCount,
            ExcludedImportedSessions: excludedImportedSessions,
            IndexedLogSessions: indexedLogSessions,
            AllRequests: retainedAllRequests);
    }
}
