#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DSHGuard.Unified;

/// <summary>
/// 2.5+ DSH 专属金额计算引擎（与伴生插件 lib/pricing.mjs 同源同口径）：
/// <para>
/// · 共享配置文件：<c>~/.dsh/guard-state/usage-pricing.json</c>（零凭据，原子写入）；
/// · 支持 USD ($) ↔ CNY (¥) 切换、自定义汇率、国内官方 CNY 定价表、DeepSeek 峰谷 2×（含周末/节假日全谷价）、
///   长上下文阶梯价、本地推理来源 $0 守卫、供应商倍率（cost_multiplier）与单模型自定义价格覆写。
/// </para>
/// </summary>
internal static class DshUsagePricing
{
    internal const int SchemaVersion = 1;
    internal const long WeekendOffPeakEffectiveMs = 1787414400000L; // 2026-08-22T16:00:00Z

    internal static readonly string[] DefaultHolidays =
    {
        "2026-09-25", "2026-09-26", "2026-09-27",
        "2026-10-01", "2026-10-02", "2026-10-03", "2026-10-04",
        "2026-10-05", "2026-10-06", "2026-10-07",
    };

    internal sealed class ModelOverrideRule
    {
        public double Input { get; set; }
        public double Output { get; set; }
        public double CacheRead { get; set; }
        public double CacheWrite { get; set; }
        public string Currency { get; set; } = "USD";
        public double? Multiplier { get; set; }
        public bool FreeLocal { get; set; }
    }

    internal sealed class PricingConfig
    {
        public int SchemaVersion { get; set; } = DshUsagePricing.SchemaVersion;
        public string Currency { get; set; } = "USD";
        public double UsdToCnyRate { get; set; } = 7.2;
        public bool UseOfficialCny { get; set; } = true;
        public bool PeakPricingEnabled { get; set; } = true;
        public Dictionary<string, double> ProviderMultipliers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ModelOverrideRule> ModelOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Holidays { get; set; } = new(DefaultHolidays);
    }

    internal sealed record LongContextTier(long AboveInputTokens, double Input, double Output, double CacheRead, double CacheWrite);

    internal sealed record RateQuad(double Input, double Output, double CacheRead, double CacheWrite);

    internal sealed record CatalogEntry(
        string Id,
        string Provider,
        string Family,
        string BillingMode,
        RateQuad Usd,
        RateQuad? Cny = null,
        LongContextTier? LongContext = null);

    internal sealed record CostInput(
        string? Provider,
        string? Model,
        long Input,
        long Output,
        long CacheRead,
        long CacheWrite,
        long AtMs = 0,
        string PeakMode = "auto",
        double? MultiplierOverride = null,
        RateQuad? CustomRates = null,
        string? CustomCurrency = null);

    internal sealed record CostBreakdown(
        string Currency,
        string CurrencySymbol,
        double UsdToCnyRate,
        double CostUsd,
        double CostCny,
        double DisplayCost,
        double InputCost,
        double OutputCost,
        double CacheReadCost,
        double CacheWriteCost,
        double CacheSavedDisplay,
        double Multiplier,
        double PeakFactor,
        string Tier,
        string TierLabel,
        bool IsLocal,
        bool IsEstimated,
        RateQuad EffectiveRates,
        string RateSummary);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private static readonly HashSet<string> LocalProviders = new(StringComparer.OrdinalIgnoreCase)
    {
        "local", "lmstudio", "ollama", "jan", "gpt4all", "koboldcpp", "llamacpp", "llama-cpp",
        "localai", "vllm", "sglang", "tabbyapi", "lmdeploy", "oobabooga", "text-generation-webui", "llama-server",
    };

    private static readonly string[] LocalModelPrefixes =
    {
        "lmstudio:", "lmstudio/", "ollama:", "ollama/", "jan:", "jan/", "gpt4all:", "gpt4all/",
        "koboldcpp:", "koboldcpp/", "llamacpp:", "llamacpp/", "llama-cpp:", "llama-cpp/",
        "localai:", "localai/", "vllm:", "vllm/", "sglang:", "sglang/", "tabbyapi:", "tabbyapi/",
        "lmdeploy:", "lmdeploy/", "gguf:", "local:",
    };

    private static readonly Regex RegexNamespace = new(@"^(?:models/)+|^[a-z0-9_-]+[/:]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RegexSuffix = new(@"[-_./:@](?:\d{4}-\d{2}-\d{2}|\d{8}|latest)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RegexSep = new(@"[\s._\-]+", RegexOptions.Compiled);
    private static readonly Regex RegexDateKey = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled);
    private static readonly Regex RegexPeakDsModel = new(@"deepseek[-_ ]?(?:v4\.1[-_ ]?flash|flash|v4[-_ ]?pro)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly (Regex Pattern, RateQuad Rates, bool PeakMode)[] FallbackRules =
    {
        (new Regex(@"gemini[-_ ]?4|hydrogen|neon", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(1.25, 10.0, 0.125, 1.56), false),
        (new Regex(@"gemini[-_ ]?3|gemini[-_ ]?2\.5[-_ ]?pro", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(1.25, 10.0, 0.31, 1.56), false),
        (new Regex(@"gemini[-_ ]?2\.5[-_ ]?flash", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(0.30, 2.50, 0.075, 0.38), false),
        (new Regex(@"claude[-_ ]?(?:opus|fable)", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(5.0, 25.0, 0.50, 6.25), false),
        (new Regex(@"claude[-_ ]?(?:sonnet|4|3\.7|3\.5)", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(3.0, 15.0, 0.30, 3.75), false),
        (new Regex(@"claude[-_ ]?haiku", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(1.0, 5.0, 0.10, 1.25), false),
        (new Regex(@"deepseek[-_ ]?v4\.1[-_ ]?flash|deepseek[-_ ]?flash", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(0.15, 0.60, 0.003, 0.003), true),
        (new Regex(@"deepseek[-_ ]?v4[-_ ]?pro", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(0.66, 1.98, 0.022, 0.022), true),
        (new Regex(@"deepseek[-_ ]?(?:reasoner|r1|chat|v3|v4)", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(0.27, 1.10, 0.07, 0.07), false),
        (new Regex(@"minimax", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(0.30, 1.20, 0.06, 0.06), false),
        (new Regex(@"gpt[-_ ]?6|gpt[-_ ]?5\.[56]", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(5.0, 30.0, 0.50, 6.25), false),
        (new Regex(@"gpt[-_ ]?5|o3|o4", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(1.75, 14.0, 0.175, 2.19), false),
        (new Regex(@"gpt[-_ ]?4o|gpt[-_ ]?4\.1", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(2.50, 10.0, 1.25, 3.12), false),
        (new Regex(@"qwen|glm|kimi|step|swe-", RegexOptions.IgnoreCase | RegexOptions.Compiled), new(0.50, 2.00, 0.05, 0.50), false),
    };

    private static readonly RateQuad DefaultFallbackRate = new(1.0, 4.0, 0.10, 1.25);

    internal static readonly IReadOnlyList<CatalogEntry> BuiltInCatalog = new CatalogEntry[]
    {
        // DeepSeek
        new("deepseek-v4.1-flash", "deepseek", "DeepSeek V4.1", "deepseek-peak", new(0.15, 0.60, 0.003, 0.003), new(1.0, 4.0, 0.02, 0.02)),
        new("deepseek-flash", "deepseek", "DeepSeek V4.1", "deepseek-peak", new(0.15, 0.60, 0.003, 0.003), new(1.0, 4.0, 0.02, 0.02)),
        new("deepseek-v4-flash", "deepseek", "DeepSeek V4", "deepseek-peak", new(0.15, 0.60, 0.003, 0.003), new(1.0, 4.0, 0.02, 0.02)),
        new("deepseek-v4-flash-vision-exp", "deepseek", "DeepSeek V4", "deepseek-peak", new(0.15, 0.60, 0.003, 0.003), new(1.0, 4.0, 0.02, 0.02)),
        new("deepseek-v4-pro", "deepseek", "DeepSeek V4", "deepseek-peak", new(0.66, 1.98, 0.022, 0.022), new(4.5, 13.5, 0.15, 0.15)),
        new("deepseek-chat", "deepseek", "DeepSeek Legacy", "flat", new(0.27, 1.10, 0.07, 0.07)),
        new("deepseek-v3", "deepseek", "DeepSeek Legacy", "flat", new(0.27, 1.10, 0.07, 0.07)),
        new("deepseek-reasoner", "deepseek", "DeepSeek Legacy", "flat", new(0.55, 2.19, 0.14, 0.14)),
        new("deepseek-r1", "deepseek", "DeepSeek Legacy", "flat", new(0.55, 2.19, 0.14, 0.14)),

        // OpenAI
        new("gpt-6-astra", "openai", "GPT-6", "flat", new(10, 50, 1, 12.5), null, new(272000, 20, 75, 2, 25)),
        new("gpt-5.6-sol", "openai", "GPT-5.6", "flat", new(5, 30, 0.5, 6.25), null, new(272000, 10, 45, 1, 12.5)),
        new("gpt-5.6-terra", "openai", "GPT-5.6", "flat", new(2, 12, 0.2, 2.5)),
        new("gpt-5.6-luna", "openai", "GPT-5.6", "flat", new(0.2, 1.2, 0.02, 0.25)),
        new("gpt-5.5", "openai", "GPT-5.5", "flat", new(5, 30, 0.5, 6.25)),
        new("gpt-5.5-pro", "openai", "GPT-5.5", "flat", new(30, 180, 3, 30)),
        new("gpt-5.4", "openai", "GPT-5.4", "flat", new(2.5, 15, 0.25, 3.125)),
        new("gpt-5.4-mini", "openai", "GPT-5.4", "flat", new(0.75, 4.5, 0.075, 0.94)),
        new("gpt-5.4-nano", "openai", "GPT-5.4", "flat", new(0.2, 1.25, 0.02, 0.25)),
        new("gpt-5.3-codex", "openai", "GPT-5.3", "flat", new(1.75, 14, 0.175, 2.19)),
        new("gpt-5.2", "openai", "GPT-5.2", "flat", new(1.75, 14, 0.175, 2.19)),
        new("gpt-5.1", "openai", "GPT-5.1", "flat", new(1.07, 8.5, 0.107, 1.34)),
        new("gpt-5", "openai", "GPT-5", "flat", new(1.07, 8.5, 0.107, 1.34)),
        new("gpt-5-nano", "openai", "GPT-5", "flat", new(0.05, 0.4, 0.005, 0.06)),
        new("gpt-4.1", "openai", "GPT-4.1", "flat", new(2, 8, 0.5, 2.5)),
        new("gpt-4.1-mini", "openai", "GPT-4.1", "flat", new(0.4, 1.6, 0.1, 0.5)),
        new("gpt-4o", "openai", "GPT-4o", "flat", new(2.5, 10, 1.25, 3.125)),
        new("o3", "openai", "o-series", "flat", new(2, 8, 0.5, 2.5)),
        new("o4-mini", "openai", "o-series", "flat", new(1.1, 4.4, 0.275, 1.375)),

        // Anthropic
        new("claude-fable-5", "anthropic", "Claude 5", "flat", new(10, 50, 1, 12.5)),
        new("claude-opus-5", "anthropic", "Claude 5", "flat", new(5, 25, 0.5, 6.25)),
        new("claude-opus-4-8", "anthropic", "Claude 4.8", "flat", new(5, 25, 0.5, 6.25)),
        new("claude-opus-4-7", "anthropic", "Claude 4.7", "flat", new(5, 25, 0.5, 6.25)),
        new("claude-opus-4-6", "anthropic", "Claude 4.6", "flat", new(5, 25, 0.5, 6.25)),
        new("claude-opus-4-5", "anthropic", "Claude 4.5", "flat", new(5, 25, 0.5, 6.25)),
        new("claude-opus-4", "anthropic", "Claude 4", "flat", new(15, 75, 1.5, 18.75)),
        new("claude-sonnet-5", "anthropic", "Claude 5", "flat", new(3, 15, 0.3, 3.75)),
        new("claude-sonnet-4-6", "anthropic", "Claude 4.6", "flat", new(3, 15, 0.3, 3.75)),
        new("claude-sonnet-4-5", "anthropic", "Claude 4.5", "flat", new(3, 15, 0.3, 3.75)),
        new("claude-sonnet-4", "anthropic", "Claude 4", "flat", new(3, 15, 0.3, 3.75)),
        new("claude-haiku-4-5", "anthropic", "Claude 4.5", "flat", new(1, 5, 0.1, 1.25)),

        // Google
        new("gemini-4-argon", "google", "Gemini 4", "flat", new(4, 20, 0.2, 4)),
        new("gemini-4-hydrogen", "google", "Gemini 4", "flat", new(1.25, 10, 0.125, 1.56)),
        new("gemini-4-hydrogen-xhigh", "google", "Gemini 4", "flat", new(1.25, 10, 0.125, 1.56)),
        new("gemini-4-neon", "google", "Gemini 4", "flat", new(1.25, 10, 0.125, 1.56)),
        new("gemini-4-neon-xhigh", "google", "Gemini 4", "flat", new(1.25, 10, 0.125, 1.56)),
        new("gemini-3.8-flash", "google", "Gemini 3.8", "flat", new(0.75, 3.75, 0.075, 0.042)),
        new("gemini-3.7-flash", "google", "Gemini 3.7", "flat", new(0.75, 3.75, 0.075, 0.075)),
        new("gemini-3.6-flash", "google", "Gemini 3.6", "flat", new(1.5, 7.5, 0.15, 0.15)),
        new("gemini-3.5-flash", "google", "Gemini 3.5", "flat", new(1.5, 7.5, 0.15, 0.15)),
        new("gemini-3.1-pro", "google", "Gemini 3.1", "flat", new(2, 12, 0.2, 2)),
        new("gemini-3-flash", "google", "Gemini 3", "flat", new(0.5, 3, 0.05, 0.5)),
        new("gemini-2.5-pro", "google", "Gemini 2.5", "flat", new(1.25, 10, 0.125, 1.56)),
        new("gemini-2.5-flash", "google", "Gemini 2.5", "flat", new(0.3, 2.5, 0.03, 0.38)),
        new("gemini-2.5-flash-lite", "google", "Gemini 2.5", "flat", new(0.1, 0.4, 0.01, 0.1)),

        // Qwen
        new("qwen3.8-max", "alibaba", "Qwen 3.8", "flat", new(2, 6, 0.25, 2.5)),
        new("qwen3.8-flash", "alibaba", "Qwen 3.8", "flat", new(0.15, 0.47, 0.016, 0.2)),
        new("qwen3.7-max", "alibaba", "Qwen 3.7", "flat", new(2.5, 7.5, 0.5, 3.125)),
        new("qwen3.7-plus", "alibaba", "Qwen 3.7", "flat", new(0.4, 1.6, 0.04, 0.5)),
        new("qwen3.6-plus", "alibaba", "Qwen 3.6", "flat", new(0.5, 3, 0.05, 0.625)),
        new("qwen3.5-plus", "alibaba", "Qwen 3.5", "flat", new(0.2, 1.2, 0.02, 0.25)),
        new("qwen4-max", "qwen", "Qwen 4", "flat", new(1.2, 4.8, 0.12, 1.2)),
        new("qwen4-plus", "qwen", "Qwen 4", "flat", new(0.4, 1.6, 0.04, 0.4)),

        // MiniMax
        new("minimax-m4", "minimax", "MiniMax M4", "flat", new(0.8, 3.1, 0.05, 0.05), new(5, 20, 0.3, 0.3)),
        new("minimax-m3", "minimax", "MiniMax M3", "flat", new(0.3, 1.2, 0.06, 0.06), new(2.1, 8.4, 0.42, 0.42), new(512000, 0.6, 2.4, 0.12, 0.12)),
        new("minimax-m2.7", "minimax", "MiniMax M2", "flat", new(0.3, 1.2, 0.06, 0.06)),
        new("minimax-m2.5", "minimax", "MiniMax M2", "flat", new(0.3, 1.2, 0.06, 0.06)),

        // GLM
        new("glm-5.4", "z-ai", "GLM-5", "flat", new(1.4, 4.4, 0.26, 0.26), new(8, 28, 2, 2)),
        new("glm-5.3", "z-ai", "GLM-5", "flat", new(1.4, 4.4, 0.26, 0.26), new(8, 28, 2, 2)),
        new("glm-5.3-flash", "z-ai", "GLM-5 Flash", "flat", new(0.15, 0.5, 0.03, 0.03)),
        new("glm-5.2", "z-ai", "GLM-5", "flat", new(1.4, 4.4, 0.26, 0.26)),
        new("glm-5.1", "z-ai", "GLM-5", "flat", new(1.4, 4.4, 0.26, 0.26)),

        // Kimi
        new("kimi-k3", "moonshot", "Kimi K3", "flat", new(3, 15, 0.3, 0.3), new(20, 100, 2, 2)),
        new("kimi-k2.7-code", "moonshot", "Kimi K2", "flat", new(0.95, 4, 0.19, 0.19)),
        new("kimi-k2.6", "moonshot", "Kimi K2", "flat", new(0.95, 4, 0.16, 0.16)),
        new("kimi-k2.5", "moonshot", "Kimi K2", "flat", new(0.6, 3, 0.1, 0.1)),

        // StepFun
        new("step-5", "stepfun", "Step-5", "flat", new(1, 2.7, 0.1, 0.1), new(7, 20, 0.7, 0.7)),
        new("step-3.7-flash", "stepfun", "Step-3", "flat", new(0.2, 1.15, 0.04, 0.04), new(1.35, 8.1, 0.27, 0.27)),
        new("step-3.5-flash", "stepfun", "Step-3", "flat", new(0.1, 0.3, 0.02, 0.02), new(0.7, 2.1, 0.14, 0.14)),

        // Grok / MiMo / Devin SWE
        new("grok-4.6", "xai", "Grok 4", "flat", new(2, 6, 0.5, 0.5)),
        new("grok-4.5", "xai", "Grok 4", "flat", new(2, 6, 0.3, 0.3)),
        new("grok-4.3", "xai", "Grok 4", "flat", new(1.25, 2.5, 0.125, 0.125)),
        new("mimo-v2.6-pro", "xiaomi", "MiMo V2.6", "flat", new(0.435, 0.87, 0.0036, 0.0036), new(3, 6, 0.025, 0.025)),
        new("mimo-v2.6-flash", "xiaomi", "MiMo V2.6", "flat", new(0.14, 0.28, 0.0028, 0.0028), new(1, 2, 0.02, 0.02)),
        new("swe-2-1", "devin", "SWE-2", "flat", new(0.5, 2, 0.05, 0.5)),
        new("swe-2", "devin", "SWE-2", "flat", new(0.5, 2, 0.05, 0.5)),
    };

    private static readonly Dictionary<string, CatalogEntry> ExactMap;
    private static readonly Dictionary<string, CatalogEntry> CanonMap;

    static DshUsagePricing()
    {
        ExactMap = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);
        CanonMap = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in BuiltInCatalog)
        {
            ExactMap[item.Id] = item;
            string canon = CanonModelId(item.Id);
            if (!string.IsNullOrEmpty(canon) && !CanonMap.ContainsKey(canon))
                CanonMap[canon] = item;
        }
    }

    internal static string ConfigPath(string? dshHome = null)
    {
        string home = string.IsNullOrWhiteSpace(dshHome) ? GuardPaths.DshHome : dshHome;
        return Path.Combine(home, "guard-state", "usage-pricing.json");
    }

    internal static string NormalizeCurrency(string? raw)
        => string.Equals((raw ?? "").Trim(), "CNY", StringComparison.OrdinalIgnoreCase) ? "CNY" : "USD";

    internal static string NormalizeProviderKey(string? rawProvider)
    {
        string s = (rawProvider ?? "").Trim().ToLowerInvariant();
        if (s.StartsWith("llm-", StringComparison.Ordinal)) s = s[4..];
        if (s.StartsWith("modlens-", StringComparison.Ordinal)) s = s[8..];
        else if (s == "deepseek-modlens") s = "deepseek-official";
        return string.IsNullOrEmpty(s) ? "unknown" : s;
    }

    internal static bool IsLocalOrigin(string? provider, string? modelId)
    {
        string p = NormalizeProviderKey(provider);
        if (LocalProviders.Contains(p)) return true;
        string m = (modelId ?? "").Trim().ToLowerInvariant();
        foreach (string prefix in LocalModelPrefixes)
        {
            if (m.StartsWith(prefix, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static string CanonModelId(string? id)
    {
        string s = (id ?? "").Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        s = RegexNamespace.Replace(s, "");
        s = RegexSuffix.Replace(s, "");
        s = RegexSep.Replace(s, "");
        return s.Trim();
    }

    internal static PricingConfig Sanitize(PricingConfig? raw)
    {
        var cfg = new PricingConfig();
        if (raw == null) return cfg;

        cfg.Currency = NormalizeCurrency(raw.Currency);
        cfg.UsdToCnyRate = double.IsFinite(raw.UsdToCnyRate) && raw.UsdToCnyRate >= 0.1 && raw.UsdToCnyRate <= 100.0
            ? Math.Round(raw.UsdToCnyRate, 4)
            : 7.2;
        cfg.UseOfficialCny = raw.UseOfficialCny;
        cfg.PeakPricingEnabled = raw.PeakPricingEnabled;

        if (raw.ProviderMultipliers != null)
        {
            foreach (var kv in raw.ProviderMultipliers)
            {
                string k = (kv.Key ?? "").Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(k) || k.Length > 80) continue;
                if (double.IsFinite(kv.Value) && kv.Value >= 0 && kv.Value <= 100.0)
                    cfg.ProviderMultipliers[k] = Math.Round(kv.Value, 4);
            }
        }

        if (raw.ModelOverrides != null)
        {
            foreach (var kv in raw.ModelOverrides)
            {
                string k = (kv.Key ?? "").Trim();
                if (string.IsNullOrEmpty(k) || k.Length > 128 || kv.Value == null) continue;
                bool freeLocal = kv.Value.FreeLocal;
                double ClampRate(double v) => freeLocal ? 0 : (double.IsFinite(v) && v >= 0 && v <= 100_000.0 ? v : 0);
                double? mult = kv.Value.Multiplier is double m && double.IsFinite(m) && m >= 0 && m <= 100.0
                    ? Math.Round(m, 4)
                    : null;
                cfg.ModelOverrides[k] = new ModelOverrideRule
                {
                    Input = ClampRate(kv.Value.Input),
                    Output = ClampRate(kv.Value.Output),
                    CacheRead = ClampRate(kv.Value.CacheRead),
                    CacheWrite = ClampRate(kv.Value.CacheWrite),
                    Currency = NormalizeCurrency(kv.Value.Currency),
                    Multiplier = mult,
                    FreeLocal = freeLocal,
                };
            }
        }

        if (raw.Holidays != null && raw.Holidays.Count > 0)
        {
            var clean = raw.Holidays
                .Select(x => (x ?? "").Trim())
                .Where(x => RegexDateKey.IsMatch(x))
                .Take(64)
                .ToList();
            if (clean.Count > 0) cfg.Holidays = clean;
        }
        return cfg;
    }

    internal static PricingConfig Load(string? dshHome = null)
    {
        string path = ConfigPath(dshHome);
        try
        {
            if (File.Exists(path))
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                var parsed = JsonSerializer.Deserialize<PricingConfig>(raw, JsonOpts);
                return Sanitize(parsed);
            }
        }
        catch
        {
            // Fallback cleanly on missing/malformed file.
        }
        return new PricingConfig();
    }

    internal static PricingConfig Save(PricingConfig config, string? dshHome = null)
    {
        var clean = Sanitize(config);
        string path = ConfigPath(dshHome);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(clean, JsonOpts), new UTF8Encoding(false), keepBackup: false);
        return clean;
    }

    internal static bool IsDeepSeekPeakAt(long atMs, IReadOnlyCollection<string>? holidays = null)
    {
        if (atMs <= 0) return false;
        if (atMs >= WeekendOffPeakEffectiveMs)
        {
            var bjtDate = DateTimeOffset.FromUnixTimeMilliseconds(atMs + 8L * 3600_000L).UtcDateTime;
            if (bjtDate.DayOfWeek == DayOfWeek.Saturday || bjtDate.DayOfWeek == DayOfWeek.Sunday)
                return false;
            string dateKey = bjtDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var hList = holidays ?? DefaultHolidays;
            foreach (string h in hList)
            {
                if (string.Equals(h, dateKey, StringComparison.Ordinal)) return false;
            }
        }
        int utcHour = DateTimeOffset.FromUnixTimeMilliseconds(atMs).UtcDateTime.Hour;
        return (utcHour >= 1 && utcHour < 4) || (utcHour >= 6 && utcHour < 10);
    }

    internal static string FormatMoney(double amount, string? currency, int decimals = 2)
    {
        string sym = string.Equals(currency, "CNY", StringComparison.OrdinalIgnoreCase) ? "¥" : "$";
        double safe = double.IsFinite(amount) && amount >= 0 ? amount : 0;
        return sym + safe.ToString("F" + Math.Clamp(decimals, 0, 6), CultureInfo.InvariantCulture);
    }

    internal static CostBreakdown Calculate(CostInput input, PricingConfig? rawConfig = null)
    {
        var config = Sanitize(rawConfig);
        double fx = config.UsdToCnyRate;
        string normProv = NormalizeProviderKey(input.Provider);
        string modelName = (input.Model ?? "").Trim();

        long tokIn = Math.Max(0, input.Input);
        long tokOut = Math.Max(0, input.Output);
        long tokCr = Math.Max(0, input.CacheRead);
        long tokCw = Math.Max(0, input.CacheWrite);

        double provMult = config.ProviderMultipliers.TryGetValue(normProv, out double pm) ? pm : 1.0;

        string source = "catalog";
        string billingMode = "flat";
        bool isLocal = false;
        bool isEstimated = false;
        double baseMult = provMult;
        RateQuad usdRate;
        RateQuad? cnyRate = null;
        LongContextTier? longTier = null;

        if (input.CustomRates != null)
        {
            source = "calculator-custom";
            string customCur = NormalizeCurrency(input.CustomCurrency ?? config.Currency);
            if (customCur == "CNY")
            {
                cnyRate = input.CustomRates;
                usdRate = new(input.CustomRates.Input / fx, input.CustomRates.Output / fx, input.CustomRates.CacheRead / fx, input.CustomRates.CacheWrite / fx);
            }
            else
            {
                usdRate = input.CustomRates;
            }
        }
        else if (TryFindOverride(normProv, modelName, config.ModelOverrides, out var ovRule))
        {
            baseMult = ovRule.Multiplier ?? provMult;
            if (ovRule.FreeLocal)
            {
                source = "override-local";
                isLocal = true;
                usdRate = new(0, 0, 0, 0);
                cnyRate = new(0, 0, 0, 0);
            }
            else
            {
                source = "override";
                var r = new RateQuad(ovRule.Input, ovRule.Output, ovRule.CacheRead, ovRule.CacheWrite);
                if (ovRule.Currency == "CNY")
                {
                    cnyRate = r;
                    usdRate = new(r.Input / fx, r.Output / fx, r.CacheRead / fx, r.CacheWrite / fx);
                }
                else
                {
                    usdRate = r;
                }
            }
        }
        else if (IsLocalOrigin(normProv, modelName))
        {
            source = "local";
            isLocal = true;
            usdRate = new(0, 0, 0, 0);
            cnyRate = new(0, 0, 0, 0);
        }
        else if (TryLookupCatalog(modelName, out var cat))
        {
            billingMode = cat.BillingMode;
            usdRate = cat.Usd;
            cnyRate = cat.Cny;
            longTier = cat.LongContext;
        }
        else
        {
            source = "estimated";
            isEstimated = true;
            usdRate = DefaultFallbackRate;
            foreach (var rule in FallbackRules)
            {
                if (rule.Pattern.IsMatch(modelName))
                {
                    usdRate = rule.Rates;
                    if (rule.PeakMode && RegexPeakDsModel.IsMatch(modelName))
                        billingMode = "deepseek-peak";
                    break;
                }
            }
        }

        double multiplier = input.MultiplierOverride is double mo && double.IsFinite(mo) && mo >= 0 ? mo : baseMult;
        string tier = isLocal ? "local" : source == "override" ? "custom" : isEstimated ? "estimated" : "flat";
        double peakFactor = 1.0;

        if (!isLocal && longTier != null && tokIn + tokCr + tokCw > longTier.AboveInputTokens)
        {
            tier = "longContext";
            usdRate = new(longTier.Input, longTier.Output, longTier.CacheRead, longTier.CacheWrite);
            cnyRate = null;
        }
        else if (!isLocal && billingMode == "deepseek-peak")
        {
            if (!config.PeakPricingEnabled)
            {
                tier = "offPeak";
            }
            else if (string.Equals(input.PeakMode, "peak", StringComparison.OrdinalIgnoreCase))
            {
                peakFactor = 2.0;
                tier = "peak";
            }
            else if (string.Equals(input.PeakMode, "offPeak", StringComparison.OrdinalIgnoreCase))
            {
                tier = "offPeak";
            }
            else if (input.AtMs > 0 && IsDeepSeekPeakAt(input.AtMs, config.Holidays))
            {
                peakFactor = 2.0;
                tier = "peak";
            }
            else
            {
                tier = "offPeak";
            }
        }

        var effUsd = new RateQuad(
            usdRate.Input * peakFactor * multiplier,
            usdRate.Output * peakFactor * multiplier,
            usdRate.CacheRead * peakFactor * multiplier,
            usdRate.CacheWrite * peakFactor * multiplier);

        bool useOfficialCny = cnyRate != null && (config.UseOfficialCny || source == "override" || source == "calculator-custom");
        var effCny = useOfficialCny
            ? new RateQuad(
                cnyRate!.Input * peakFactor * multiplier,
                cnyRate.Output * peakFactor * multiplier,
                cnyRate.CacheRead * peakFactor * multiplier,
                cnyRate.CacheWrite * peakFactor * multiplier)
            : new RateQuad(effUsd.Input * fx, effUsd.Output * fx, effUsd.CacheRead * fx, effUsd.CacheWrite * fx);

        double usdIn = (tokIn * effUsd.Input) / 1_000_000.0;
        double usdOut = (tokOut * effUsd.Output) / 1_000_000.0;
        double usdCr = (tokCr * effUsd.CacheRead) / 1_000_000.0;
        double usdCw = (tokCw * effUsd.CacheWrite) / 1_000_000.0;
        double costUsd = ClampFinite(usdIn + usdOut + usdCr + usdCw);

        double cnyIn = (tokIn * effCny.Input) / 1_000_000.0;
        double cnyOut = (tokOut * effCny.Output) / 1_000_000.0;
        double cnyCr = (tokCr * effCny.CacheRead) / 1_000_000.0;
        double cnyCw = (tokCw * effCny.CacheWrite) / 1_000_000.0;
        double costCny = ClampFinite(cnyIn + cnyOut + cnyCr + cnyCw);

        bool isCny = config.Currency == "CNY";
        string curSym = isCny ? "¥" : "$";
        var dispRates = isCny ? effCny : effUsd;
        double inCost = isCny ? cnyIn : usdIn;
        double outCost = isCny ? cnyOut : usdOut;
        double crCost = isCny ? cnyCr : usdCr;
        double cwCost = isCny ? cnyCw : usdCw;
        double dispCost = isCny ? costCny : costUsd;

        double cacheSaved = Math.Max(0, ((tokCr * dispRates.Input) / 1_000_000.0) - crCost);

        string tierLabel = tier switch
        {
            "local" => "本地免费",
            "custom" => "自定义单价",
            "peak" => "峰时段 2×",
            "offPeak" => "谷时段",
            "longContext" => "长上下文阶梯",
            "estimated" => "参考估算",
            _ => "标准单价",
        };

        string rateSummary = string.Create(CultureInfo.InvariantCulture,
            $"{curSym}{dispRates.Input:0.####}/{dispRates.Output:0.####} (hit {dispRates.CacheRead:0.####})");

        return new CostBreakdown(
            config.Currency,
            curSym,
            fx,
            costUsd,
            costCny,
            dispCost,
            ClampFinite(inCost),
            ClampFinite(outCost),
            ClampFinite(crCost),
            ClampFinite(cwCost),
            ClampFinite(cacheSaved),
            multiplier,
            peakFactor,
            tier,
            tierLabel,
            isLocal,
            isEstimated,
            dispRates,
            rateSummary);
    }

    private static double ClampFinite(double v) => double.IsFinite(v) && v > 0 ? v : 0;

    private static bool TryFindOverride(string normProv, string modelName, Dictionary<string, ModelOverrideRule> overrides, out ModelOverrideRule rule)
    {
        rule = null!;
        if (overrides.Count == 0) return false;
        string fullKey = normProv + ":" + modelName;
        if (overrides.TryGetValue(fullKey, out var r1)) { rule = r1; return true; }
        if (!string.IsNullOrEmpty(modelName) && overrides.TryGetValue(modelName, out var r2)) { rule = r2; return true; }
        return false;
    }

    private static bool TryLookupCatalog(string modelName, out CatalogEntry entry)
    {
        entry = null!;
        if (string.IsNullOrEmpty(modelName)) return false;
        if (ExactMap.TryGetValue(modelName, out var e1)) { entry = e1; return true; }
        string canon = CanonModelId(modelName);
        if (!string.IsNullOrEmpty(canon) && CanonMap.TryGetValue(canon, out var e2)) { entry = e2; return true; }
        return false;
    }
}
