#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DSHGuard;

public static partial class SelfTest
{
    internal static void RunHotUpdateChecks(Action<string, bool, string> check, Action<string, string> skip)
    {
        // ── 1. 热更新便携包文件名规则与优先级选取（新版本走便携包、旧发行版自动回退安装包）──
        check("局内热更新 · LooksLikeGuardPortableName 严格匹配 DSHGuard-Portable-<ver>.zip",
            PluginSource.LooksLikeGuardPortableName("DSHGuard-Portable-2.5.0.zip") &&
            PluginSource.LooksLikeGuardPortableName("  DSHGuard-Portable-v2.5.0.zip  ") &&
            !PluginSource.LooksLikeGuardPortableName("DSHGuard-Setup-2.5.0.exe") &&
            !PluginSource.LooksLikeGuardPortableName("DSHGuard-Portable-.zip") &&
            !PluginSource.LooksLikeGuardPortableName("evil.zip"),
            "合法便携包=true · 安装包/空版本/异名=false");

        const string mixedReleaseJson = """
        {
          "tag_name": "2.5.0",
          "assets": [
            {
              "name": "DSHGuard-Setup-2.5.0.exe",
              "size": 12000000,
              "digest": "sha256:1111111111111111111111111111111111111111111111111111111111111111",
              "browser_download_url": "https://github.com/gluztm/DSHGuard/releases/download/2.5.0/DSHGuard-Setup-2.5.0.exe"
            },
            {
              "name": "DSHGuard-Portable-2.5.0.zip",
              "size": 11500000,
              "digest": "sha256:2222222222222222222222222222222222222222222222222222222222222222",
              "browser_download_url": "https://github.com/gluztm/DSHGuard/releases/download/2.5.0/DSHGuard-Portable-2.5.0.zip"
            }
          ]
        }
        """;
        var hotAsset = PluginSource.ParseGuardHotUpdateAsset(mixedReleaseJson);
        check("局内热更新 · ParseGuardHotUpdateAsset 优先选取 Portable.zip 并附带 IsHotPatch=true 与 sha256",
            hotAsset != null &&
            hotAsset.IsHotPatch &&
            hotAsset.Name == "DSHGuard-Portable-2.5.0.zip" &&
            hotAsset.Sha256 == "2222222222222222222222222222222222222222222222222222222222222222",
            $"name={hotAsset?.Name} hot={hotAsset?.IsHotPatch} sha={hotAsset?.Sha256?[..8]}");

        const string legacyReleaseJson = """
        {
          "tag_name": "2.4.3",
          "assets": [
            {
              "name": "DSHGuard-Setup-2.4.3.exe",
              "size": 11000000,
              "digest": "sha256:3333333333333333333333333333333333333333333333333333333333333333",
              "browser_download_url": "https://github.com/gluztm/DSHGuard/releases/download/2.4.3/DSHGuard-Setup-2.4.3.exe"
            }
          ]
        }
        """;
        var fallbackAsset = PluginSource.ParseGuardHotUpdateAsset(legacyReleaseJson);
        check("局内热更新 · 无便携包的历史发行版自动回退 Setup.exe（IsHotPatch=false）",
            fallbackAsset != null &&
            !fallbackAsset.IsHotPatch &&
            fallbackAsset.Name == "DSHGuard-Setup-2.4.3.exe",
            $"name={fallbackAsset?.Name} hot={fallbackAsset?.IsHotPatch}");

        // ── 2. 落盘文件名防穿越 + ZIP 条目白名单防 Zip-Slip ──
        check("局内热更新 · StagedFileNameFor 放行便携包并剥除路径穿越段，异名附件回退默认安全文件名",
            PluginSource.StagedFileNameFor("DSHGuard-Portable-2.5.0.zip") == "DSHGuard-Portable-2.5.0.zip" &&
            PluginSource.StagedFileNameFor("..\\..\\DSHGuard-Portable-2.5.0.zip") == "DSHGuard-Portable-2.5.0.zip" &&
            PluginSource.StagedFileNameFor("unrelated.zip") == "DSHGuard-Setup.exe",
            "便携包名剥除目录段，无关文件名安全落回默认名");

        check("局内热更新 · IsAllowedHotPatchEntryPath 严格白名单（仅主程序/图标/Tools 脚本）",
            PluginSource.IsAllowedHotPatchEntryPath("DSHGuard.exe", out string r1) && r1 == "DSHGuard.exe" &&
            PluginSource.IsAllowedHotPatchEntryPath("whale-girl.ico", out string r2) && r2 == "whale-girl.ico" &&
            PluginSource.IsAllowedHotPatchEntryPath("Tools\\check.ps1", out string r3) && r3 == "Tools/check.ps1" &&
            !PluginSource.IsAllowedHotPatchEntryPath("../evil.exe", out _) &&
            !PluginSource.IsAllowedHotPatchEntryPath("Tools/sub/nested.ps1", out _) &&
            !PluginSource.IsAllowedHotPatchEntryPath("Tools/evil.exe", out _) &&
            !PluginSource.IsAllowedHotPatchEntryPath("C:\\evil.exe", out _) &&
            !PluginSource.IsAllowedHotPatchEntryPath("extra.dll", out _) &&
            !PluginSource.IsAllowedHotPatchEntryPath("Tools/\n.ps1", out _),
            "白名单放行 3 类、拦截穿越/多层/DLL/控制符 6 类");

        // ── 3. ZIP 文件头、伪代理错误页、安全解包与负例校验 ──
        string tmp = Path.Combine(Path.GetTempPath(), "dshguard-hotupdate-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(tmp);
            byte[] mzStub = { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00 };

            // 3a. 合法便携包 ZIP：包含 MZ 头主程序 + Tools/*.ps1 + whale-girl.ico
            string goodZip = Path.Combine(tmp, "good.zip");
            using (var z = ZipFile.Open(goodZip, ZipArchiveMode.Create))
            {
                var e1 = z.CreateEntry("DSHGuard.exe");
                using (var s = e1.Open()) s.Write(mzStub, 0, mzStub.Length);
                var e2 = z.CreateEntry("whale-girl.ico");
                using (var s = e2.Open()) s.Write(new byte[] { 0, 0, 1, 0 }, 0, 4);
                var e3 = z.CreateEntry("Tools/check.ps1");
                using (var s = e3.Open())
                {
                    byte[] b = Encoding.UTF8.GetBytes("Write-Output 'ok'\n");
                    s.Write(b, 0, b.Length);
                }
            }
            string extractGood = Path.Combine(tmp, "out-good");
            var resGood = PluginSource.ExtractAndValidateHotPatch(goodZip, extractGood);
            bool goodExists = File.Exists(Path.Combine(extractGood, "DSHGuard.exe"))
                           && File.Exists(Path.Combine(extractGood, "whale-girl.ico"))
                           && File.Exists(Path.Combine(extractGood, "Tools", "check.ps1"));

            // 3b. 含越权条目 ZIP：应整包拒绝
            string badEntryZip = Path.Combine(tmp, "bad-entry.zip");
            using (var z = ZipFile.Open(badEntryZip, ZipArchiveMode.Create))
            {
                var e1 = z.CreateEntry("DSHGuard.exe");
                using (var s = e1.Open()) s.Write(mzStub, 0, mzStub.Length);
                var eBad = z.CreateEntry("../pwn.exe");
                using (var s = eBad.Open()) s.Write(mzStub, 0, mzStub.Length);
            }
            var resBadEntry = PluginSource.ExtractAndValidateHotPatch(badEntryZip, Path.Combine(tmp, "out-bad-entry"));

            // 3c. 主程序非 MZ 头 ZIP：应拒绝
            string badMzZip = Path.Combine(tmp, "bad-mz.zip");
            using (var z = ZipFile.Open(badMzZip, ZipArchiveMode.Create))
            {
                var e1 = z.CreateEntry("DSHGuard.exe");
                using (var s = e1.Open())
                {
                    byte[] txt = Encoding.UTF8.GetBytes("not-a-pe-binary");
                    s.Write(txt, 0, txt.Length);
                }
            }
            var resBadMz = PluginSource.ExtractAndValidateHotPatch(badMzZip, Path.Combine(tmp, "out-bad-mz"));

            // 3d. 镜像返回的伪 200 HTML 页
            string htmlFile = Path.Combine(tmp, "proxy-err.html");
            File.WriteAllText(htmlFile, "<!DOCTYPE html><html><body>502 Bad Gateway</body></html>", Encoding.UTF8);
            var resHtml = PluginSource.ExtractAndValidateHotPatch(htmlFile, Path.Combine(tmp, "out-html"));

            check("局内热更新 · ZIP 解包校验与安全拦截（合法通过 / 越权拒绝 / 非MZ拒绝 / HTML代理错页识别）",
                PluginSource.LooksLikeZipArchive(goodZip) &&
                !PluginSource.LooksLikeZipArchive(htmlFile) &&
                PluginSource.LooksLikeProxyErrorPage(htmlFile) &&
                !PluginSource.LooksLikeProxyErrorPage(goodZip) &&
                resGood.Ok && goodExists &&
                !resBadEntry.Ok &&
                !resBadMz.Ok &&
                !resHtml.Ok,
                $"good={resGood.Ok}/{goodExists} badEntry={!resBadEntry.Ok} badMz={!resBadMz.Ok} html={!resHtml.Ok}");
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }

        // ── 4. 打包脚本产物契约检查 ──
        string? packScript = FindSourceFile(Path.Combine("installer", "build-installer.ps1"));
        if (packScript == null)
        {
            skip("局内热更新 · build-installer.ps1 同步产出 DSHGuard-Portable 压缩包与 SHA256SUMS",
                "单文件部署：读不到 installer/build-installer.ps1");
        }
        else
        {
            string body = File.ReadAllText(packScript);
            bool hasPortable = body.Contains("DSHGuard-Portable-", StringComparison.Ordinal);
            bool hasSums = body.Contains("SHA256SUMS-", StringComparison.Ordinal);
            check("局内热更新 · build-installer.ps1 同步产出 DSHGuard-Portable 压缩包与 SHA256SUMS",
                hasPortable && hasSums,
                $"portable={hasPortable} sums={hasSums}");
        }
    }
}
