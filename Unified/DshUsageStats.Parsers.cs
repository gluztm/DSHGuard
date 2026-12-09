#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace DSHGuard.Unified;

internal static partial class DshUsageStats
{
    internal static SessionTelemetry? ParseSessionProjectionJson(string sessionId, string json, long fallbackMs)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("record", out var rec) || rec.ValueKind != JsonValueKind.Object) return null;
            if (!rec.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Object) return null;

            var idVal = GetRowVal(rows, "identity");
            var listMetaVal = GetRowVal(rows, "sessionListMetadata");
            var importMetaVal = GetRowVal(rows, "importMeta");
            var importedVal = GetRowVal(rows, "imported");
            string idSource = GetString(idVal, "source");
            bool imported = importMetaVal.ValueKind != JsonValueKind.Undefined && importMetaVal.ValueKind != JsonValueKind.Null
                || importedVal.ValueKind == JsonValueKind.True
                || GetBool(idVal, "imported")
                || !string.IsNullOrEmpty(GetString(idVal, "importedFrom"))
                || !string.IsNullOrEmpty(GetString(listMetaVal, "importedFrom"))
                || (!string.IsNullOrEmpty(idSource) && ImportedSourceRegex.IsMatch(idSource));

            string project = SanitizeProjectName(GetRowVal(rows, "workingDirectory").ValueKind == JsonValueKind.String
                ? GetRowVal(rows, "workingDirectory").GetString()
                : "");

            var subVal = GetRowVal(rows, "subagent");
            bool isSubagent = subVal.ValueKind == JsonValueKind.Object && subVal.EnumerateObject().Any();

            long idCreated = GetLong(idVal, "createdAt");
            long lastPromptAt = GetLong(listMetaVal, "lastPromptAt");

            var modelSelVal = GetRowVal(rows, "modelSelection");
            var lastUsed = modelSelVal.ValueKind == JsonValueKind.Object && modelSelVal.TryGetProperty("lastUsed", out var lu) ? lu : default;
            string defaultProvider = UnwrapProvider(SanitizeId(GetString(lastUsed, "provider"), "unknown"));
            string defaultModel = SanitizeId(GetString(lastUsed, "model"), "unknown");

            var stats = GetRowVal(rows, "sessionStats");
            long turns = GetLong(stats, "turns");
            long steps = GetLong(stats, "steps");
            double decodeMs = GetDouble(stats, "decodeMs");
            long decodeTokens = GetLong(stats, "decodeTokens");
            double ttftMs = GetDouble(stats, "ttftMs");
            long ttftSteps = GetLong(stats, "ttftSteps");
            double tokPerSec = decodeMs > 0 && decodeTokens > 0 ? Math.Round((decodeTokens * 1000.0) / decodeMs, 1) : 0;
            double ttftSec = ttftSteps > 0 && ttftMs > 0 ? Math.Round((ttftMs / ttftSteps) / 1000.0, 2) : 0;

            var tokVal = GetRowVal(rows, "tokenUsage");
            var tokTotals = tokVal.ValueKind == JsonValueKind.Object && tokVal.TryGetProperty("totals", out var tt) ? tt : default;
            var costVal = GetRowVal(rows, "costUsage");
            var costTotals = costVal.ValueKind == JsonValueKind.Object && costVal.TryGetProperty("totals", out var ct) ? ct : default;

            long uncachedInput = GetLong(tokTotals, "uncachedInputTokens");
            if (uncachedInput == 0) uncachedInput = GetLong(costTotals, "input");
            long output = GetLong(tokTotals, "outputTokens");
            if (output == 0) output = GetLong(costTotals, "output");
            long cacheRead = GetLong(tokTotals, "cacheReadTokens");
            if (cacheRead == 0) cacheRead = GetLong(costTotals, "cacheRead");
            long cacheWrite = GetLong(tokTotals, "cacheWriteTokens");
            if (cacheWrite == 0) cacheWrite = GetLong(costTotals, "cacheWrite");

            long totalTokens = uncachedInput + output + cacheRead + cacheWrite;
            long realConsumedTokens = uncachedInput + output + cacheWrite;

            var recentSteps = new List<RecentStep>();
            long earliestRecentAt = 0;
            long latestRecentAt = 0;

            if (costVal.ValueKind == JsonValueKind.Object && costVal.TryGetProperty("recent", out var recentArr) && recentArr.ValueKind == JsonValueKind.Array)
            {
                var recentList = new List<JsonElement>();
                foreach (var item in recentArr.EnumerateArray()) recentList.Add(item);
                int start = Math.Max(0, recentList.Count - MaxRecentStepsPerSession);
                for (int i = start; i < recentList.Count; i++)
                {
                    var item = recentList[i];
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    long at = GetLong(item, "at");
                    if (!item.TryGetProperty("fp", out var fpEl)) continue;

                    JsonDocument? fpDoc = null;
                    try
                    {
                        JsonElement fpArr;
                        if (fpEl.ValueKind == JsonValueKind.String)
                        {
                            string fpStr = fpEl.GetString() ?? "";
                            if (!fpStr.StartsWith('[')) continue;
                            fpDoc = JsonDocument.Parse(fpStr);
                            fpArr = fpDoc.RootElement;
                        }
                        else if (fpEl.ValueKind == JsonValueKind.Array)
                        {
                            fpArr = fpEl;
                        }
                        else continue;

                        if (fpArr.ValueKind != JsonValueKind.Array || fpArr.GetArrayLength() < 5) continue;
                        string sProv = UnwrapProvider(SanitizeId(fpArr[0].ValueKind == JsonValueKind.String ? fpArr[0].GetString() : "", "unknown"));
                        string sModel = SanitizeId(fpArr[1].ValueKind == JsonValueKind.String ? fpArr[1].GetString() : "", "unknown");
                        long sInp = fpArr[2].TryGetInt64(out long li) ? Math.Max(0, li) : 0;
                        long sOut = fpArr[3].TryGetInt64(out long lo) ? Math.Max(0, lo) : 0;
                        long sCr = fpArr[4].TryGetInt64(out long lc) ? Math.Max(0, lc) : 0;
                        long sCw = fpArr.GetArrayLength() > 5 && fpArr[5].TryGetInt64(out long lw) ? Math.Max(0, lw) : 0;
                        double repCost = GetDouble(item, "cost");

                        recentSteps.Add(new RecentStep
                        {
                            Id = string.Create(CultureInfo.InvariantCulture, $"{sessionId}:p:{i}"),
                            At = at,
                            Provider = sProv,
                            Model = sModel,
                            AppKind = isSubagent ? "subagent" : "main",
                            StatusCode = 200,
                            StopReason = "stop",
                            Input = sInp,
                            Output = sOut,
                            CacheRead = sCr,
                            CacheWrite = sCw,
                            Cost = repCost,
                            CostEstimated = repCost <= 0,
                            TokPerSec = tokPerSec,
                            TtftSec = ttftSec,
                        });
                        if (at > 0)
                        {
                            if (earliestRecentAt == 0 || at < earliestRecentAt) earliestRecentAt = at;
                            if (at > latestRecentAt) latestRecentAt = at;
                        }
                    }
                    catch { }
                    finally { fpDoc?.Dispose(); }
                }
            }

            long lastAt = Math.Max(Math.Max(lastPromptAt, latestRecentAt), Math.Max(idCreated, fallbackMs));
            long createdAt = idCreated > 0 ? idCreated : earliestRecentAt > 0 ? earliestRecentAt : lastPromptAt > 0 ? lastPromptAt : fallbackMs;

            var byPmList = new List<ProviderModelEntry>();
            double reportedCostSum = GetDouble(costTotals, "cost");
            bool hasReportedCost = reportedCostSum > 0;

            if (costVal.ValueKind == JsonValueKind.Object && costVal.TryGetProperty("byProviderModel", out var byPmEl) && byPmEl.ValueKind == JsonValueKind.Object)
            {
                double pmReported = 0;
                foreach (var prop in byPmEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                    string key = prop.Name;
                    int colon = key.IndexOf(':', StringComparison.Ordinal);
                    string pProv = UnwrapProvider(SanitizeId(colon > 0 ? key.Substring(0, colon) : defaultProvider, "unknown"));
                    string pModel = SanitizeId(colon > 0 ? key.Substring(colon + 1) : (key.Length > 0 ? key : defaultModel), "unknown");
                    long inp = GetLong(prop.Value, "input");
                    long outp = GetLong(prop.Value, "output");
                    long cr = GetLong(prop.Value, "cacheRead");
                    long cw = GetLong(prop.Value, "cacheWrite");
                    double rc = GetDouble(prop.Value, "cost");
                    if (rc > 0) pmReported += rc;
                    byPmList.Add(new ProviderModelEntry
                    {
                        Provider = pProv,
                        Model = pModel,
                        Input = inp,
                        Output = outp,
                        CacheRead = cr,
                        CacheWrite = cw,
                        Cost = rc,
                        CostReported = rc > 0,
                    });
                }
                if (pmReported > reportedCostSum) reportedCostSum = pmReported;
                if (pmReported > 0) hasReportedCost = true;
            }
            if (byPmList.Count == 0 && (totalTokens > 0 || !string.Equals(defaultModel, "unknown", StringComparison.Ordinal)))
            {
                byPmList.Add(new ProviderModelEntry
                {
                    Provider = defaultProvider,
                    Model = defaultModel,
                    Input = uncachedInput,
                    Output = output,
                    CacheRead = cacheRead,
                    CacheWrite = cacheWrite,
                    Cost = reportedCostSum,
                    CostReported = reportedCostSum > 0,
                });
            }

            long pmInpSum = 0, pmOutSum = 0, pmCrSum = 0, pmCwSum = 0;
            foreach (var pm in byPmList)
            {
                pmInpSum += pm.Input;
                pmOutSum += pm.Output;
                pmCrSum += pm.CacheRead;
                pmCwSum += pm.CacheWrite;
            }
            long gapInp = Math.Max(0, uncachedInput - pmInpSum);
            long gapOut = Math.Max(0, output - pmOutSum);
            long gapCr = Math.Max(0, cacheRead - pmCrSum);
            long gapCw = Math.Max(0, cacheWrite - pmCwSum);
            if (gapInp + gapOut + gapCr + gapCw > 0)
            {
                var target = byPmList.FirstOrDefault(x => string.Equals(x.Provider, defaultProvider, StringComparison.Ordinal)
                                                        && string.Equals(x.Model, defaultModel, StringComparison.Ordinal))
                          ?? byPmList.FirstOrDefault();
                if (target != null)
                {
                    target.Input += gapInp;
                    target.Output += gapOut;
                    target.CacheRead += gapCr;
                    target.CacheWrite += gapCw;
                }
                else
                {
                    byPmList.Add(new ProviderModelEntry
                    {
                        Provider = defaultProvider,
                        Model = defaultModel,
                        Input = gapInp,
                        Output = gapOut,
                        CacheRead = gapCr,
                        CacheWrite = gapCw,
                    });
                }
            }

            long reqTotal = Math.Max(Math.Max(steps, recentSteps.Count), Math.Max(turns, totalTokens > 0 ? 1L : 0L));
            if (recentSteps.Count == 0 && totalTokens > 0)
            {
                recentSteps.Add(new RecentStep
                {
                    Id = sessionId + ":summary",
                    At = lastAt,
                    Provider = byPmList.Count > 0 ? byPmList[0].Provider : defaultProvider,
                    Model = byPmList.Count > 0 ? byPmList[0].Model : defaultModel,
                    AppKind = "compaction",
                    StatusCode = 200,
                    StopReason = "summary",
                    Input = uncachedInput,
                    Output = output,
                    CacheRead = cacheRead,
                    CacheWrite = cacheWrite,
                    TokPerSec = tokPerSec,
                    TtftSec = ttftSec,
                });
            }

            var daily = new Dictionary<string, DailyBucket>(StringComparer.Ordinal);
            void AddDaily(string k, long tok, long reqs, long inp, long outp, long cr, long cw)
            {
                if (string.IsNullOrEmpty(k)) return;
                if (!daily.TryGetValue(k, out var b))
                {
                    b = new DailyBucket();
                    daily[k] = b;
                }
                b.Tokens += tok;
                b.Requests += reqs;
                b.Input += inp;
                b.Output += outp;
                b.CacheRead += cr;
                b.CacheWrite += cw;
            }

            long recentInpSum = 0, recentOutSum = 0, recentCrSum = 0, recentCwSum = 0;
            foreach (var s in recentSteps)
            {
                long t = s.Input + s.Output + s.CacheRead + s.CacheWrite;
                recentInpSum += s.Input;
                recentOutSum += s.Output;
                recentCrSum += s.CacheRead;
                recentCwSum += s.CacheWrite;
                long stepReqs = string.Equals(s.StopReason, "summary", StringComparison.Ordinal) ? reqTotal : 1;
                AddDaily(LocalDateKey(s.At > 0 ? s.At : lastAt), t, stepReqs, s.Input, s.Output, s.CacheRead, s.CacheWrite);
            }

            long remTokens = Math.Max(0, totalTokens - (recentInpSum + recentOutSum + recentCrSum + recentCwSum));
            long remReqs = recentSteps.Any(r => !string.Equals(r.StopReason, "summary", StringComparison.Ordinal))
                ? Math.Max(0, reqTotal - recentSteps.Count)
                : 0;
            long remInp = Math.Max(0, uncachedInput - recentInpSum);
            long remOut = Math.Max(0, output - recentOutSum);
            long remCr = Math.Max(0, cacheRead - recentCrSum);
            long remCw = Math.Max(0, cacheWrite - recentCwSum);
            if (remTokens > 0 || remReqs > 0)
                AddDaily(LocalDateKey(lastAt), remTokens, remReqs, remInp, remOut, remCr, remCw);

            return new SessionTelemetry
            {
                Id = SanitizeId(sessionId, "session"),
                Project = project,
                IsSubagent = isSubagent,
                Imported = imported,
                CreatedAt = createdAt,
                LastAt = lastAt,
                Provider = byPmList.Count > 0 ? byPmList[0].Provider : defaultProvider,
                Model = byPmList.Count > 0 ? byPmList[0].Model : defaultModel,
                Turns = turns,
                Steps = reqTotal,
                UncachedInput = uncachedInput,
                Output = output,
                CacheRead = cacheRead,
                CacheWrite = cacheWrite,
                TotalTokens = totalTokens,
                RealConsumedTokens = realConsumedTokens,
                HasReportedCost = hasReportedCost,
                DecodeMs = decodeMs,
                DecodeTokens = decodeTokens,
                TtftMs = ttftMs,
                TtftSteps = ttftSteps,
                TokPerSec = tokPerSec,
                TtftSec = ttftSec,
                ByProviderModel = byPmList,
                RecentSteps = recentSteps,
                DailyBuckets = daily,
            };
        }
        catch
        {
            return null;
        }
    }

}
