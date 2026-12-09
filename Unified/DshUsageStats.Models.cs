#nullable enable
using System;
using System.Collections.Generic;

namespace DSHGuard.Unified;

internal static partial class DshUsageStats
{
    internal sealed class CachedIndex
    {
        public int SchemaVersion { get; set; } = IndexSchemaVersion;
        public string UpdatedAt { get; set; } = "";
        public Dictionary<string, CachedEntry> Sessions { get; set; } = new(StringComparer.Ordinal);
    }

    internal sealed class CachedEntry
    {
        public long MtimeTicks { get; set; }
        public long Size { get; set; }
        public SessionTelemetry Summary { get; set; } = new();
    }

    internal sealed class SessionTelemetry
    {
        public string Id { get; set; } = "";
        public string Project { get; set; } = "未分类";
        public bool IsSubagent { get; set; }
        public bool Imported { get; set; }
        public bool FromRawLog { get; set; }
        public long CreatedAt { get; set; }
        public long LastAt { get; set; }
        public string Provider { get; set; } = "unknown";
        public string Model { get; set; } = "unknown";
        public long Turns { get; set; }
        public long Steps { get; set; }
        public long RetryCount { get; set; }
        public long UncachedInput { get; set; }
        public long Output { get; set; }
        public long CacheRead { get; set; }
        public long CacheWrite { get; set; }
        public long TotalTokens { get; set; }
        public long RealConsumedTokens { get; set; }
        public double TotalCost { get; set; }
        public bool HasReportedCost { get; set; }
        public double DecodeMs { get; set; }
        public long DecodeTokens { get; set; }
        public double TtftMs { get; set; }
        public long TtftSteps { get; set; }
        public double TokPerSec { get; set; }
        public double TtftSec { get; set; }
        public List<ProviderModelEntry> ByProviderModel { get; set; } = new();
        public List<RecentStep> RecentSteps { get; set; } = new();
        public Dictionary<string, DailyBucket> DailyBuckets { get; set; } = new(StringComparer.Ordinal);
    }

    internal sealed class ProviderModelEntry
    {
        public string Provider { get; set; } = "unknown";
        public string Model { get; set; } = "unknown";
        public long Requests { get; set; }
        public long Input { get; set; }
        public long Output { get; set; }
        public long CacheRead { get; set; }
        public long CacheWrite { get; set; }
        public double Cost { get; set; }
        public bool CostReported { get; set; }
    }

    internal sealed class RecentStep
    {
        public string Id { get; set; } = "";
        public long At { get; set; }
        public string Provider { get; set; } = "unknown";
        public string Model { get; set; } = "unknown";
        public string AppKind { get; set; } = "main";
        public int StatusCode { get; set; } = 200;
        public string StopReason { get; set; } = "stop";
        public string ErrorCode { get; set; } = "";
        public long Input { get; set; }
        public long Output { get; set; }
        public long CacheRead { get; set; }
        public long CacheWrite { get; set; }
        public long ReasoningTokens { get; set; }
        public double Cost { get; set; }
        public bool CostEstimated { get; set; }
        public double TokPerSec { get; set; }
        public double TtftSec { get; set; }
        public double DurationSec { get; set; }
    }

    internal sealed class DailyBucket
    {
        public long Tokens { get; set; }
        public long Requests { get; set; }
        public double Cost { get; set; }
        public long Input { get; set; }
        public long Output { get; set; }
        public long CacheRead { get; set; }
        public long CacheWrite { get; set; }
    }

    // ── Shared dsh-requests-index.v1.json DTOs (populated by companion Zstd indexer) ──
    internal sealed class RequestsIndexDoc
    {
        public int SchemaVersion { get; set; }
        public string UpdatedAt { get; set; } = "";
        public Dictionary<string, RequestsIndexFileEntry> Files { get; set; } = new(StringComparer.Ordinal);
    }

    internal sealed class RequestsIndexFileEntry
    {
        public double MtimeMs { get; set; }
        public long Size { get; set; }
        public RequestsIndexSummary? Summary { get; set; }
    }

    internal sealed class RequestsIndexSummary
    {
        public string SessionId { get; set; } = "";
        public string Project { get; set; } = "未分类";
        public bool IsSubagent { get; set; }
        public bool Imported { get; set; }
        public double CreatedAt { get; set; }
        public double LastAt { get; set; }
        public string Provider { get; set; } = "unknown";
        public string Model { get; set; } = "unknown";
        public long Steps { get; set; }
        public long RetryCount { get; set; }
        public long UncachedInput { get; set; }
        public long Output { get; set; }
        public long CacheRead { get; set; }
        public long CacheWrite { get; set; }
        public long TotalTokens { get; set; }
        public double DecodeMs { get; set; }
        public long DecodeTokens { get; set; }
        public double TtftMs { get; set; }
        public long TtftSteps { get; set; }
        public double TokPerSec { get; set; }
        public double TtftSec { get; set; }
        public List<RequestsIndexPm> ByProviderModel { get; set; } = new();
        public Dictionary<string, DailyBucket> DailyBuckets { get; set; } = new(StringComparer.Ordinal);
        public List<RequestsIndexRow> Requests { get; set; } = new();
    }

    internal sealed class RequestsIndexPm
    {
        public string Prov { get; set; } = "unknown";
        public string Mod { get; set; } = "unknown";
        public long Reqs { get; set; }
        public long In { get; set; }
        public long Out { get; set; }
        public long Cr { get; set; }
        public long Cw { get; set; }
    }

    internal sealed class RequestsIndexRow
    {
        public string Id { get; set; } = "";
        public double At { get; set; }
        public string Sid { get; set; } = "";
        public string Proj { get; set; } = "";
        public string App { get; set; } = "main";
        public string Prov { get; set; } = "unknown";
        public string Mod { get; set; } = "unknown";
        public long In { get; set; }
        public long Out { get; set; }
        public long Cr { get; set; }
        public long Cw { get; set; }
        public long Rs { get; set; }
        public int St { get; set; } = 200;
        public string Err { get; set; } = "";
        public string Sr { get; set; } = "stop";
        public double Tps { get; set; }
        public double Ttft { get; set; }
        public double Dur { get; set; }
    }

    internal sealed record ProjectOption(string Name, int Count);

    internal sealed record HeatmapCell(
        string DateKey,
        int Month,
        int Day,
        string Label,
        long Tokens,
        long Requests,
        int Level,
        double Cost = 0,
        long Input = 0,
        long Output = 0,
        long CacheRead = 0,
        long CacheWrite = 0);

    internal sealed record ChartPoint(
        string Key,
        string Label,
        double Cost,
        long Requests,
        long Tokens,
        long RealConsumedTokens,
        double CacheHitRate,
        long Input = 0,
        long Output = 0,
        long CacheRead = 0,
        long CacheWrite = 0);

    internal sealed record RequestRow(
        long At,
        string Source,
        string Provider,
        string Model,
        double Cost,
        bool CostEstimated,
        long Input,
        long Output,
        long CacheRead,
        double TokPerSec,
        double TtftSec,
        string Id = "",
        string SessionId = "",
        string Project = "",
        string AppKind = "main",
        int StatusCode = 200,
        string StopReason = "stop",
        string ErrorCode = "",
        long CacheWrite = 0,
        long ReasoningTokens = 0,
        double CostUsd = 0,
        double CostCny = 0,
        string Tier = "flat",
        string TierLabel = "标准单价",
        double Multiplier = 1.0,
        string RateSummary = "",
        double InputCost = 0,
        double OutputCost = 0,
        double CacheReadCost = 0,
        double CacheWriteCost = 0,
        double CacheSaved = 0,
        double DurationSec = 0);

    internal sealed record GroupRow(string Provider, string Model, long Requests, long Input, long Output, long CacheRead, long CacheWrite, long TotalTokens, long RealConsumedTokens, double SharePct, double Cost, double CacheHitRate, double AvgTokPerSec, double AvgTtftSec, double CostUsd = 0, double CostCny = 0, double Multiplier = 1.0);

    internal sealed record UsageSnapshot(
        string Range,
        string Project,
        IReadOnlyList<ProjectOption> Projects,
        int ScannedFiles,
        int CacheHits,
        int Reparsed,
        int Sessions,
        int MainSessions,
        int SubagentSessions,
        long Messages,
        long TotalTokens,
        int MainPct,
        int SubagentPct,
        int ActiveDays,
        double CacheHitRate,
        string TopModel,
        long XiyoujiBooks,
        double TotalCostUsd,
        string CostMode,
        long TotalRequests,
        long RealConsumedTokens,
        IReadOnlyList<HeatmapCell> Heatmap,
        IReadOnlyList<ChartPoint> HourlySeries,
        IReadOnlyList<ChartPoint> DailySeries,
        IReadOnlyList<RequestRow> RecentRequests,
        IReadOnlyList<GroupRow> Providers,
        IReadOnlyList<GroupRow> Models,
        string Currency = "USD",
        string CurrencySymbol = "$",
        double UsdToCnyRate = 7.2,
        bool PeakPricingEnabled = true,
        double DisplayTotalCost = 0,
        double TotalCostCny = 0,
        int RequestOkCount = 0,
        int RequestErrorCount = 0,
        int ExcludedImportedSessions = 0,
        int IndexedLogSessions = 0,
        IReadOnlyList<RequestRow>? AllRequests = null);


    private sealed class GroupAccum
    {
        public string Provider = "";
        public string Model = "";
        public long Requests;
        public long Input;
        public long Output;
        public long CacheRead;
        public long CacheWrite;
        public long TotalTokens;
        public long RealConsumedTokens;
        public double Cost;
        public double CostUsd;
        public double CostCny;
        public double DecodeMs;
        public long DecodeTokens;
        public double TtftMs;
        public double TtftSteps;
    }

    private sealed class ChartAccum
    {
        public string Key = "";
        public string Label = "";
        public double Cost;
        public long Requests;
        public long Tokens;
        public long RealConsumedTokens;
        public long UncachedInput;
        public long Output;
        public long CacheRead;
        public long CacheWrite;
    }
}
