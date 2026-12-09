#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DSHGuard.Unified;

internal static partial class DshUsageStats
{
    /// <summary>
    /// 若本机安装有 Node.js 与伴生插件 CLI，且共享请求索引缺失或落后于最新 Zstd 会话日志，
    /// 静默运行一次无窗口 <c>dsh-guard usage --sync-index</c> 刷新共享索引；不可用时直接降级不报错。
    /// </summary>
    internal static void TrySyncRequestIndexViaNode(string dshHome, bool forceRefresh)
    {
        try
        {
            string indexPath = Path.Combine(dshHome, "guard-state", "dsh-requests-index.v1.json");
            string sessRoot = Path.Combine(dshHome, "sessions");
            if (!Directory.Exists(sessRoot)) return;

            if (!forceRefresh && File.Exists(indexPath))
            {
                var idxTime = File.GetLastWriteTimeUtc(indexPath);
                DateTime newestSess = DateTime.MinValue;
                foreach (string f in Directory.EnumerateFiles(sessRoot, "session*.jsonl*", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 3,
                    IgnoreInaccessible = true,
                }))
                {
                    var wt = File.GetLastWriteTimeUtc(f);
                    if (wt > newestSess) newestSess = wt;
                }
                if (newestSess == DateTime.MinValue || newestSess <= idxTime.AddSeconds(10))
                    return;
            }

            string? cliPath = FindCompanionCli(dshHome);
            string? nodePath = FindNodeExecutable();
            if (cliPath == null || nodePath == null) return;

            var psi = new ProcessStartInfo
            {
                FileName = nodePath,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add(cliPath);
            psi.ArgumentList.Add("usage");
            psi.ArgumentList.Add("--sync-index");
            if (forceRefresh) psi.ArgumentList.Add("--refresh");
            psi.ArgumentList.Add("--dsh-home");
            psi.ArgumentList.Add(dshHome);
            psi.ArgumentList.Add("--json");

            using var proc = Process.Start(psi);
            if (proc == null) return;
            if (!proc.WaitForExit(15_000))
            {
                try { proc.Kill(true); } catch { }
            }
        }
        catch
        {
            // Graceful offline fallback.
        }
    }

    private static string? FindCompanionCli(string dshHome)
    {
        foreach (string profile in new[] { "desktop", "web" })
        {
            string p = Path.Combine(dshHome, "profiles", profile, "node_modules", "@gluztm", "dsh-guard", "bin", "dsh-guard.mjs");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    private static string? FindNodeExecutable()
    {
        try
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string cand = Path.Combine(dir.Trim(), "node.exe");
                if (File.Exists(cand)) return cand;
            }
        }
        catch { }

        foreach (string cand in new[]
        {
            @"C:\Program Files\nodejs\node.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "nodejs", "node.exe"),
        })
        {
            if (File.Exists(cand)) return cand;
        }
        return null;
    }

    private static (List<SessionTelemetry> Sessions, int ScannedFiles, int ExcludedImported) LoadSharedRequestsIndex(string dshHome)
    {
        string indexPath = Path.Combine(dshHome, "guard-state", "dsh-requests-index.v1.json");
        var list = new List<SessionTelemetry>();
        int excluded = 0;
        if (!File.Exists(indexPath)) return (list, 0, 0);

        try
        {
            var fi = new FileInfo(indexPath);
            if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxRequestsIndexBytes)
                return (list, 0, 0);

            string raw = File.ReadAllText(indexPath, Encoding.UTF8);
            var doc = JsonSerializer.Deserialize<RequestsIndexDoc>(raw, CacheJsonOpts);
            if (doc == null || doc.SchemaVersion != RequestsIndexSchemaVersion || doc.Files == null)
                return (list, 0, 0);

            int count = doc.Files.Count;
            foreach (var kv in doc.Files)
            {
                var sum = kv.Value?.Summary;
                if (sum == null) continue;
                if (sum.Imported)
                {
                    excluded++;
                    continue;
                }

                var recentSteps = new List<RecentStep>(sum.Requests.Count);
                foreach (var r in sum.Requests)
                {
                    recentSteps.Add(new RecentStep
                    {
                        Id = SanitizeId(r.Id, sum.SessionId),
                        At = (long)Math.Round(r.At),
                        Provider = UnwrapProvider(SanitizeId(r.Prov, "unknown")),
                        Model = SanitizeId(r.Mod, "unknown"),
                        AppKind = string.IsNullOrEmpty(r.App) ? (sum.IsSubagent ? "subagent" : "main") : r.App,
                        StatusCode = r.St,
                        StopReason = string.IsNullOrEmpty(r.Sr) ? "stop" : r.Sr,
                        ErrorCode = SanitizeId(r.Err, ""),
                        Input = Math.Max(0, r.In),
                        Output = Math.Max(0, r.Out),
                        CacheRead = Math.Max(0, r.Cr),
                        CacheWrite = Math.Max(0, r.Cw),
                        ReasoningTokens = Math.Max(0, r.Rs),
                        TokPerSec = Math.Max(0, r.Tps),
                        TtftSec = Math.Max(0, r.Ttft),
                        DurationSec = Math.Max(0, r.Dur),
                    });
                }

                var byPm = new List<ProviderModelEntry>(sum.ByProviderModel.Count);
                foreach (var pm in sum.ByProviderModel)
                {
                    byPm.Add(new ProviderModelEntry
                    {
                        Provider = UnwrapProvider(SanitizeId(pm.Prov, "unknown")),
                        Model = SanitizeId(pm.Mod, "unknown"),
                        Requests = Math.Max(0, pm.Reqs),
                        Input = Math.Max(0, pm.In),
                        Output = Math.Max(0, pm.Out),
                        CacheRead = Math.Max(0, pm.Cr),
                        CacheWrite = Math.Max(0, pm.Cw),
                    });
                }

                list.Add(new SessionTelemetry
                {
                    Id = SanitizeId(sum.SessionId, "session"),
                    Project = string.IsNullOrEmpty(sum.Project) ? "未分类" : sum.Project,
                    IsSubagent = sum.IsSubagent,
                    FromRawLog = true,
                    CreatedAt = (long)Math.Round(sum.CreatedAt),
                    LastAt = (long)Math.Round(sum.LastAt),
                    Provider = UnwrapProvider(SanitizeId(sum.Provider, "unknown")),
                    Model = SanitizeId(sum.Model, "unknown"),
                    Turns = Math.Max(1, sum.Steps),
                    Steps = sum.Steps,
                    RetryCount = sum.RetryCount,
                    UncachedInput = Math.Max(0, sum.UncachedInput),
                    Output = Math.Max(0, sum.Output),
                    CacheRead = Math.Max(0, sum.CacheRead),
                    CacheWrite = Math.Max(0, sum.CacheWrite),
                    TotalTokens = Math.Max(0, sum.TotalTokens),
                    RealConsumedTokens = Math.Max(0, sum.UncachedInput + sum.Output + sum.CacheWrite),
                    DecodeMs = sum.DecodeMs,
                    DecodeTokens = sum.DecodeTokens,
                    TtftMs = sum.TtftMs,
                    TtftSteps = sum.TtftSteps,
                    TokPerSec = sum.TokPerSec,
                    TtftSec = sum.TtftSec,
                    ByProviderModel = byPm,
                    RecentSteps = recentSteps,
                    DailyBuckets = sum.DailyBuckets ?? new Dictionary<string, DailyBucket>(StringComparer.Ordinal),
                });
            }

            return (list, count, excluded);
        }
        catch
        {
            return (new List<SessionTelemetry>(), 0, 0);
        }
    }
}
