#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DSHGuard.Unified;

/// <summary>
/// 2.5+ DSH 专属用量与请求日志遥测引擎（与伴生插件 lib/usage.mjs 完全同源同口径）。
/// <para>
/// 安全与隐私铁律：
///   1. 严格仅统计本机 DSH 会话（<c>~/.dsh/sessions/</c> 共享请求索引与 <c>~/.dsh/storages/session_projcache/</c>），绝不扫描其他 AI 工具；
///   2. 排除 fork 种子重复事件与外部导入会话；只读纯数值与状态遥测，绝不读对话正文、标题或凭据；
///   3. 项目目录仅保留 basename，绝不持久化或展示本机绝对路径；缓存写入走 <see cref="AtomicFile.WriteAllText"/>。
/// </para>
/// </summary>
internal static partial class DshUsageStats
{
    internal const int IndexSchemaVersion = 4;
    internal const int RequestsIndexSchemaVersion = 1;
    internal const long XiyoujiTokensPerBook = 781_000L;
    private const long MaxProjectionBytes = 32L * 1024 * 1024;
    private const long MaxRequestsIndexBytes = 32L * 1024 * 1024;
    private const int MaxRecentStepsPerSession = 400;
    private static readonly Regex ImportedSourceRegex = new(@"(?:claude[-_ ]?code|codex|chatgpt|antigravity|cursor|windsurf|cline|external|import)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly JsonSerializerOptions CacheJsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    internal static string NormalizeRange(string? raw) => (raw ?? "").Trim().ToLowerInvariant() switch
    {
        "24h" or "1d" or "day" => "24h",
        "7d" or "7" => "7d",
        "30d" or "30" => "30d",
        _ => "all",
    };

    internal static long CalcXiyoujiBooks(long totalTokens)
        => totalTokens <= 0 ? 0 : (long)Math.Round(totalTokens / (double)XiyoujiTokensPerBook, MidpointRounding.AwayFromZero);

    internal static double EstimateModelCostUsd(string? model, long uncachedInput, long output, long cacheRead, long cacheWrite)
    {
        var cfg = new DshUsagePricing.PricingConfig { Currency = "USD", PeakPricingEnabled = false };
        var res = DshUsagePricing.Calculate(new DshUsagePricing.CostInput("", model, uncachedInput, output, cacheRead, cacheWrite), cfg);
        return res.CostUsd;
    }

    internal static string FormatCompactTokens(long value)
    {
        double v = Math.Max(0, value);
        if (v >= 1_000_000_000.0) return (v / 1_000_000_000.0).ToString("0.##", CultureInfo.InvariantCulture) + "B";
        if (v >= 1_000_000.0) return (v / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "M";
        if (v >= 1_000.0) return (v / 1_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "K";
        return ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
    }

    internal static string FormatAppSourceLabel(string? appKind) => (appKind ?? "").Trim().ToLowerInvariant() switch
    {
        "subagent" => "DSH 子代理",
        "compaction" or "summary" => "DSH 摘要",
        _ => "DSH 主会话",
    };

    private static string SanitizeProjectName(string? workDir)
    {
        string s = (workDir ?? "").Trim().TrimEnd('\\', '/');
        if (s.Length == 0) return "未分类";
        string name = Path.GetFileName(s);
        return string.IsNullOrWhiteSpace(name) ? "未分类" : name;
    }

    private static string SanitizeId(string? raw, string fallback)
    {
        string s = (raw ?? "").Trim();
        if (s.Length == 0) return fallback;
        return s.Length > 96 ? s.Substring(0, 96) : s;
    }

    private static string NormalizeSessionIdKey(string? raw)
    {
        string s = (raw ?? "").Trim();
        return s.StartsWith("session-", StringComparison.Ordinal) ? s[8..] : s;
    }

    private static string UnwrapProvider(string? rawProvider) => DshUsagePricing.NormalizeProviderKey(rawProvider);

    private static string LocalDateKey(long unixMs)
    {
        if (unixMs <= 0) return "";
        try
        {
            var dt = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
            return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch { return ""; }
    }

    private static string FormatHourKey(long unixMs)
    {
        if (unixMs <= 0) return "";
        try
        {
            var dt = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
            return dt.ToString("yyyy-MM-dd HH:00", CultureInfo.InvariantCulture);
        }
        catch { return ""; }
    }

    private static long GetLong(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number)
        {
            if (v.TryGetInt64(out long l)) return Math.Max(0, l);
            if (v.TryGetDouble(out double d) && double.IsFinite(d)) return Math.Max(0, (long)Math.Round(d));
        }
        return 0;
    }

    private static double GetDouble(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d))
            return Math.Max(0, d);
        return 0;
    }

    private static string GetString(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var v)) return "";
        return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
    }

    private static bool GetBool(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var v)) return false;
        return v.ValueKind == JsonValueKind.True;
    }

    private static JsonElement GetRowVal(JsonElement rows, string key)
    {
        if (rows.ValueKind == JsonValueKind.Object
            && rows.TryGetProperty(key, out var cell)
            && cell.ValueKind == JsonValueKind.Object
            && cell.TryGetProperty("val", out var val))
            return val;
        return default;
    }

}
