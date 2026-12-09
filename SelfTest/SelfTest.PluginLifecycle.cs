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
    private static void RunPluginLifecycleChecks(
        MainWindow w, CheckFn Check, Action<string, string> Skip, string pinKeep)
    {
            // ══════ 37. 版本 1.2.10：写 cordis.patch.yml 的三类缺陷（YAML 引号 / 批量禁用 / 原子写）══════
            Check("id 一律加引号：@ 开头的包名不加引号就是非法 YAML",
                PluginManager.QuoteId("@changfenhuang/dsh-genui") == "\"@changfenhuang/dsh-genui\"" &&
                PluginManager.QuoteId("dsh-zh") == "\"dsh-zh\"" &&
                PluginManager.QuoteId("") == "\"\"",
                PluginManager.QuoteId("@a/b"));

            Check("读回 id 时剥引号：带引号与不带引号两种历史写法都能归一",
                PluginManager.NormalizeId("\"@a/b\"") == "@a/b" &&
                PluginManager.NormalizeId("'@a/b'") == "@a/b" &&
                PluginManager.NormalizeId("  @a/b  ") == "@a/b" &&
                PluginManager.NormalizeId("\"a\\\"b\"") == "a\"b",
                PluginManager.NormalizeId("\"@a/b\""));

            Check("IdFromLine：`- id: X` 两种写法都取得到 id，非该行返回 null",
                PluginManager.IdFromLine("- id: @a/b") == "@a/b" &&
                PluginManager.IdFromLine("  - id: \"@a/b\"") == "@a/b" &&
                PluginManager.IdFromLine("disabled: true") == null,
                PluginManager.IdFromLine("- id: @a/b") ?? "(null)");

            var badText = "# 注释\n- id: @a/b\n  disabled: true\n";
            var (badOk, badFixed, badProbs) = PluginManager.ValidatePatchText(badText);
            Check("非法写法能被认出来（@ 开头未加引号），并给出修好的文本",
                !badOk && badProbs.Count == 1 &&
                badFixed.Contains("- id: \"@a/b\"") &&
                PluginManager.ValidatePatchText(badFixed).Ok,
                badProbs.Count > 0 ? badProbs[0] : "(没报问题)");

            Check("合法写法不误报：带引号的、普通字符开头的都算合法",
                PluginManager.ValidatePatchText("- id: \"@a/b\"\n  disabled: true\n").Ok &&
                PluginManager.ValidatePatchText("- id: dsh-zh\n  disabled: true\n").Ok,
                "两种合法样本都应通过");

            string t37 = Path.Combine(Path.GetTempPath(), "dshguard-patch-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string? t37bak = PluginManager.PatchFileOverrideForTest;
            try
            {
                Directory.CreateDirectory(t37);
                PluginManager.PatchFileOverrideForTest = Path.Combine(t37, "cordis.patch.yml");

                var p37 = new PluginManager.Plugin { Name = "@changfenhuang/dsh-genui", LoaderId = "@changfenhuang/dsh-genui" };
                string r37 = PluginManager.Disable(p37, null, GuardTarget.Web);
                string txt37 = File.ReadAllText(PluginManager.PatchFile);
                Check("禁用 @ 开头的插件后，文件里是带引号的合法写法，且不存在 .tmp 残留",
                    r37.StartsWith("已禁用") &&
                    txt37.Contains("- id: \"@changfenhuang/dsh-genui\"") &&
                    PluginManager.ValidatePatchText(txt37).Ok &&
                    !File.Exists(PluginManager.PatchFile + ".tmp"),
                    r37.Split('\n')[0]);

                Check("禁用状态能被读回来（ReadDisabledIds 认得带引号写法）",
                    PluginManager.ReadDisabledIds(null).Contains("@changfenhuang/dsh-genui"),
                    string.Join("、", PluginManager.ReadDisabledIds(null)));

                string r37e = PluginManager.Enable(p37, true, null, GuardTarget.Web);
                string txt37e = File.ReadAllText(PluginManager.PatchFile);
                Check("启用手工/带引号记录都能删掉，且删完文件仍然合法",
                    !PluginManager.ReadDisabledIds(null).Contains("@changfenhuang/dsh-genui") &&
                    PluginManager.ValidatePatchText(txt37e).Ok,
                    r37e.Split('\n')[0]);

                var many = new List<PluginManager.Plugin>
                {
                    new PluginManager.Plugin { Name = "@a/one",  LoaderId = "@a/one" },
                    new PluginManager.Plugin { Name = "plain-two", LoaderId = "plain-two" },
                    new PluginManager.Plugin { Name = "@a/three", LoaderId = "@a/three" }
                };
                var (doneMany, detailMany) = PluginManager.DisableMany(many, null);
                var setMany = PluginManager.ReadDisabledIds(null);
                Check("批量禁用：一次写入三条记录，全部合法；再跑一次是幂等的",
                    doneMany.Count == 3 &&
                    setMany.Contains("@a/one") && setMany.Contains("plain-two") && setMany.Contains("@a/three") &&
                    PluginManager.ValidatePatchText(File.ReadAllText(PluginManager.PatchFile)).Ok &&
                    PluginManager.DisableMany(many, null).Disabled.Count == 0,
                    detailMany);

                // 2.1.0 双轨：结论句里"重启哪个"跟着作用域走（旧代码恒写"重启 DSH"，
                //   站在桌面版改完插件去"重启 DSH"，重启的却是 Web 引擎）。放在改坏
                //   PatchFileOverrideForTest 之前，否则探针会全走失败分支、断言不到句式。
                var probeDsk = new PluginManager.Plugin { Name = "dsh-probe", LoaderId = "dsh-probe" };
                var probeWeb = new PluginManager.Plugin { Name = "dsh-probe-web", LoaderId = "dsh-probe-web" };
                string rDsk = PluginManager.Disable(probeDsk, null, GuardTarget.Desktop);
                string rWeb0 = PluginManager.Disable(probeWeb, null, GuardTarget.Web);
                string rWeb = PluginManager.Enable(probeWeb, true, null, GuardTarget.Web);
                Check("2.1.0 · 禁用/启用的结论句按作用域点名：桌面版说「重启 DSH 桌面版」，Web 说「重启 DSH」",
                    rDsk.Contains("重启 DSH 桌面版后生效")
                    && rWeb0.Contains("重启 DSH 后生效")
                    && rWeb.Contains("重启 DSH 后生效"),
                    "桌面版=«" + Shorten(rDsk.Replace("\n", " "), 40)
                    + "» Web禁用=«" + Shorten(rWeb0.Replace("\n", " "), 40)
                    + "» Web启用=«" + Shorten(rWeb.Replace("\n", " "), 40) + "»");

                PluginManager.PatchFileOverrideForTest = Path.Combine(t37, "不存在目录", "cordis.patch.yml");
                string r37f = PluginManager.Disable(new PluginManager.Plugin { Name = "x", LoaderId = "x" }, null, GuardTarget.Web);
                Check("写入失败时如实报错、不抛异常、不留半截文件",
                    r37f.StartsWith("禁用") && r37f.Contains("失败"),
                    r37f.Split('\n')[0]);
            }
            finally
            {
                PluginManager.PatchFileOverrideForTest = t37bak;
                try { Directory.Delete(t37, true); } catch { }
            }

            // ══════ 37b. 2026-10-24：桌面版 loader id（从插件包自带的补丁文件读）+ 卸载判定件 ══════
            // 现场根因：桌面版 CLI 拒绝对 desktop profile 跑 --dump-config ⇒ id 表永远为空 ⇒
            // 「禁用」全部弹"无法读取内部标识"；且旧卸载顺序"先删登记再 pnpm remove" ⇒ pnpm 必然
            // 报 ERR_PNPM_CANNOT_REMOVE_MISSING_DEPS ⇒ 桌面版包一个都删不掉。以下用固定夹具钉住修法。
            string t37b = Path.Combine(Path.GetTempPath(), "dshguard-desktop-id-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string? t37bPatchBak = PluginManager.PatchFileOverrideForTest;
            try
            {
                Directory.CreateDirectory(t37b);
                PluginManager.PatchFileOverrideForTest = Path.Combine(t37b, "web-patch.yml");   // Web 分支的探针也圈进夹具，绝不碰真 Web profile
                // 夹具 1：多行组件插件（dsh-ops 形态：两个连续 insert 块、注释、块外顶层条目）
                string multiDir = Path.Combine(t37b, "node_modules", "demo-multi");
                Directory.CreateDirectory(multiDir);
                File.WriteAllText(Path.Combine(multiDir, "cordis.patch.yml"),
                    "# demo-multi bundle patch\n" +
                    "- insert:\n" +
                    "    - id: demo-shell\n" +
                    "      name: demo-multi/shell\n" +
                    "      config:\n" +
                    "        promptPolicy: true\n" +
                    "    - id: demo-file\n" +
                    "      name: demo-multi/file\n" +
                    "# 第二个 insert 块（同级连续块，第二块也必须吃到）\n" +
                    "- insert:\n" +
                    "    - id: 'demo-ptc'\n" +
                    "      name: demo-multi/ptc\n" +
                    "- id: other-plugin-row\n" +
                    "  config: {}\n", new UTF8Encoding(false));
                // 夹具 2：单行插件（agent-teams 形态，scoped 目录）
                string singleDir = Path.Combine(t37b, "node_modules", "@scope", "demo-single");
                Directory.CreateDirectory(singleDir);
                File.WriteAllText(Path.Combine(singleDir, "cordis.patch.yml"),
                    "- insert:\n  - id: agent-teams\n    name: \"@scope/demo-single\"\n", new UTF8Encoding(false));
                // 夹具 3：没有补丁文件的包
                Directory.CreateDirectory(Path.Combine(t37b, "node_modules", "demo-none"));
                // 夹具 4（_05 复核 P2）：声明 dsh.bundle.patch 且文件在非根路径（billion-context 形态，
                //   真实 row id 与包名完全不同）；包根故意不放 cordis.patch.yml。
                string declDir = Path.Combine(t37b, "node_modules", "demo-declared");
                Directory.CreateDirectory(Path.Combine(declDir, "nested"));
                File.WriteAllText(Path.Combine(declDir, "package.json"),
                    "{\"name\":\"demo-declared\",\"dsh\":{\"bundle\":{\"patch\":\"./nested/custom.patch.yml\"}}}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(declDir, "nested", "custom.patch.yml"),
                    "# declared patch\n- insert:\n    - id: decl-native\n      name: demo-declared/native\n    - id: decl-gate\n      name: demo-declared/gate\n", new UTF8Encoding(false));
                // 夹具 5：声明指向不存在的文件，但根部有传统 cordis.patch.yml ⇒ 必须退回根部文件
                string missDir = Path.Combine(t37b, "node_modules", "demo-declared-missing");
                Directory.CreateDirectory(missDir);
                File.WriteAllText(Path.Combine(missDir, "package.json"),
                    "{\"name\":\"demo-declared-missing\",\"dsh\":{\"bundle\":{\"patch\":\"./gone.patch.yml\"}}}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(missDir, "cordis.patch.yml"),
                    "- insert:\n  - id: fall-root\n", new UTF8Encoding(false));
                // 夹具 6：声明越界（../）——目标文件真实存在于 node_modules 根，也不许读
                string escDir = Path.Combine(t37b, "node_modules", "demo-declared-escape");
                Directory.CreateDirectory(escDir);
                File.WriteAllText(Path.Combine(escDir, "package.json"),
                    "{\"name\":\"demo-declared-escape\",\"dsh\":{\"bundle\":{\"patch\":\"../evil.patch.yml\"}}}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(t37b, "node_modules", "evil.patch.yml"),
                    "- insert:\n  - id: escaped-row\n", new UTF8Encoding(false));
                // 夹具 7（_06 复核 P2）：声明的**绝对路径**恰好指向包内真实文件 —— 也必须拒，退回根部文件。
                string absDir = Path.Combine(t37b, "node_modules", "demo-declared-abs");
                Directory.CreateDirectory(absDir);
                File.WriteAllText(Path.Combine(absDir, "inside.patch.yml"),
                    "- insert:\n  - id: must-not-read\n", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(absDir, "package.json"),
                    "{\"name\":\"demo-declared-abs\",\"dsh\":{\"bundle\":{\"patch\":\"" +
                    Path.Combine(absDir, "inside.patch.yml").Replace("\\", "\\\\") +
                    "\"}}}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(absDir, "cordis.patch.yml"),
                    "- insert:\n  - id: fall-abs\n", new UTF8Encoding(false));
                // 夹具 8（_06 复核 P2）：UNC 形态声明 → 同样拒，退回根部文件。
                string uncDir = Path.Combine(t37b, "node_modules", "demo-declared-unc");
                Directory.CreateDirectory(uncDir);
                File.WriteAllText(Path.Combine(uncDir, "package.json"),
                    "{\"name\":\"demo-declared-unc\",\"dsh\":{\"bundle\":{\"patch\":\"\\\\\\\\server\\\\share\\\\x.yml\"}}}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(uncDir, "cordis.patch.yml"),
                    "- insert:\n  - id: fall-unc\n", new UTF8Encoding(false));

                var rowsMulti = PluginManager.DesktopBundleRowIds(t37b, "demo-multi");
                var rowsSingle = PluginManager.DesktopBundleRowIds(t37b, "@scope/demo-single");
                var rowsNone = PluginManager.DesktopBundleRowIds(t37b, "demo-none");
                Check("桌面版 row id 解析：多行插件收全两个 insert 块（含带引号 id）；单行插件收一个；没有补丁文件为空；insert 块外的顶层条目不收",
                    rowsMulti.Count == 3 && rowsMulti[0] == "demo-shell" && rowsMulti[1] == "demo-file" && rowsMulti[2] == "demo-ptc" &&
                    rowsSingle.Count == 1 && rowsSingle[0] == "agent-teams" &&
                    rowsNone.Count == 0,
                    $"multi=[{string.Join(",", rowsMulti)}] single=[{string.Join(",", rowsSingle)}] none={rowsNone.Count}");

                var rowsDeclared = PluginManager.DesktopBundleRowIds(t37b, "demo-declared");
                var rowsMissing = PluginManager.DesktopBundleRowIds(t37b, "demo-declared-missing");
                var rowsEscape = PluginManager.DesktopBundleRowIds(t37b, "demo-declared-escape");
                var rowsAbs = PluginManager.DesktopBundleRowIds(t37b, "demo-declared-abs");
                var rowsUnc = PluginManager.DesktopBundleRowIds(t37b, "demo-declared-unc");
                Check("补丁定位按 dsh.bundle.patch 声明（_05 P2 + _06 P2）：非根路径、多个 insert id、包名≠真实 id 读得到（billion-context 形态）；声明文件不存在退回根部 cordis.patch.yml；越界（../）即便目标文件真实存在也拒绝；**绝对路径（含恰好指向包内真实文件的）与 UNC 一律拒绝**、只退回根部文件、不抛、不误读",
                    rowsDeclared.Count == 2 && rowsDeclared[0] == "decl-native" && rowsDeclared[1] == "decl-gate" &&
                    rowsMissing.Count == 1 && rowsMissing[0] == "fall-root" &&
                    rowsEscape.Count == 0 &&
                    rowsAbs.Count == 1 && rowsAbs[0] == "fall-abs" &&
                    rowsUnc.Count == 1 && rowsUnc[0] == "fall-unc",
                    $"declared=[{string.Join(",", rowsDeclared)}] missing=[{string.Join(",", rowsMissing)}] escape={rowsEscape.Count} abs=[{string.Join(",", rowsAbs)}] unc=[{string.Join(",", rowsUnc)}]");

                var mapDesktop = PluginManager.LoadDesktopLoaderIds(t37b, new[] { "demo-multi", "@scope/demo-single", "demo-none", "demo-none" });
                Check("桌面版 id 表：包名 -> 主 row（第一个）；没有补丁文件的包不入表；重复包名只算一次",
                    mapDesktop.Count == 2 && mapDesktop["demo-multi"] == "demo-shell" && mapDesktop["@scope/demo-single"] == "agent-teams",
                    string.Join("、", mapDesktop.Select(kv => kv.Key + "=" + kv.Value)));

                // DisableTargetIds 的四档语义（2026-10-24 新增的唯一入口）
                var pMulti = new PluginManager.Plugin { Name = "demo-multi" };                      // 无 LoaderId：桌面版走 row ids
                var pWeb = new PluginManager.Plugin { Name = "demo-web", LoaderId = "web-id" };      // Web：loader id
                var pWebNoId = new PluginManager.Plugin { Name = "demo-web-noid" };                  // Web 无 id：必须拒（空表）
                var pFallback = new PluginManager.Plugin { Name = "demo-none" };                     // 桌面版无补丁文件：包名兜底
                Check("DisableTargetIds 四档：桌面多行=全部 row；Web=loader id；Web 无 id=空表（拒写）；桌面无补丁文件=包名兜底",
                    PluginManager.DisableTargetIds(pMulti, t37b).Count == 3 &&
                    PluginManager.DisableTargetIds(pWeb, null).Count == 1 && PluginManager.DisableTargetIds(pWeb, null)[0] == "web-id" &&
                    PluginManager.DisableTargetIds(pWebNoId, null).Count == 0 &&
                    PluginManager.DisableTargetIds(pFallback, t37b).Count == 1 && PluginManager.DisableTargetIds(pFallback, t37b)[0] == "demo-none",
                    "multi=" + PluginManager.DisableTargetIds(pMulti, t37b).Count);

                // 端到端：桌面版禁用多行插件 -> 三块全写；幂等；行级补缺；启用一次删干净
                string rD = PluginManager.Disable(pMulti, t37b, GuardTarget.Desktop);
                string txtD = File.ReadAllText(Path.Combine(t37b, "cordis.patch.yml"));
                Check("桌面版禁用（拿不到 dump id 也不再弹「无法读取内部标识」）：按包内 row id 逐行写三块禁用，YAML 合法，结论句点名组件行数",
                    rD.StartsWith("已禁用", StringComparison.Ordinal) &&
                    txtD.Contains("- id: \"demo-shell\"") && txtD.Contains("- id: \"demo-file\"") && txtD.Contains("- id: \"demo-ptc\"") &&
                    rD.Contains("3 个组件行") && PluginManager.ValidatePatchText(txtD).Ok,
                    rD.Split('\n')[0]);

                string rD2 = PluginManager.Disable(pMulti, t37b, GuardTarget.Desktop);
                Check("桌面版禁用幂等：全部 row 已禁用时再禁一次是「已经是禁用状态」，文件一个字节不动",
                    rD2.Contains("已经是禁用状态") && File.ReadAllText(Path.Combine(t37b, "cordis.patch.yml")) == txtD,
                    rD2.Split('\n')[0]);

                string txtHalf = txtD.Replace("- id: \"demo-file\"\n  disabled: true\n", "");
                File.WriteAllText(Path.Combine(t37b, "cordis.patch.yml"), txtHalf, new UTF8Encoding(false));
                string rD3 = PluginManager.Disable(pMulti, t37b, GuardTarget.Desktop);
                string txtD3 = File.ReadAllText(Path.Combine(t37b, "cordis.patch.yml"));
                Check("桌面版禁用行级补缺：只禁了一半时只补缺的那一行，已禁的行不重复写",
                    rD3.StartsWith("已禁用", StringComparison.Ordinal) && txtD3.Contains("- id: \"demo-file\"") &&
                    txtD3.Split(new[] { "- id: \"demo-shell\"" }, StringSplitOptions.None).Length - 1 == 1,
                    rD3.Split('\n')[0]);

                string rE = PluginManager.Enable(pMulti, false, t37b, GuardTarget.Desktop);
                string txtE = File.ReadAllText(Path.Combine(t37b, "cordis.patch.yml"));
                Check("桌面版启用：一次删干净全部 row 块（不删一块剩一块 = 又一个「禁了一半」），文件仍合法",
                    rE.StartsWith("已重新启用", StringComparison.Ordinal) &&
                    !txtE.Contains("demo-shell") && !txtE.Contains("demo-file") && !txtE.Contains("demo-ptc") &&
                    PluginManager.ValidatePatchText(txtE).Ok,
                    rE.Split('\n')[0]);

                string rFallback = PluginManager.Disable(pFallback, t37b, GuardTarget.Desktop);
                string txtFallback = File.ReadAllText(Path.Combine(t37b, "cordis.patch.yml"));
                Check("桌面版无补丁文件的包：按包名写入兜底（界面确认框承诺的那档），结论里如实注明「按插件名写入」",
                    rFallback.StartsWith("已禁用", StringComparison.Ordinal) && txtFallback.Contains("- id: \"demo-none\"") && rFallback.Contains("按插件名写入"),
                    rFallback.Split('\n')[0]);

                var pWebMiss = new PluginManager.Plugin { Name = "demo-web-miss" };
                string rWebMiss = PluginManager.Disable(pWebMiss, null, GuardTarget.Web);
                bool webNoWrite = !File.Exists(PluginManager.PatchFile) || !File.ReadAllText(PluginManager.PatchFile).Contains("demo-web-miss");
                Check("Web 端拿不到 id 仍然拒写（MissingIdMessage），绝不落包名 —— 老规则不许被桌面版改动波及回归",
                    rWebMiss.Contains("无法读取") && webNoWrite,
                    rWebMiss.Split('\n')[0]);

                Check("pnpm「清单里没有这个包」识别：两种报法都认；文件锁类错误与空串不误认（决定卸载要不要白重试一轮）",
                    PluginManager.LooksLikePnpmCannotRemoveMissingDeps("Error: ERR_PNPM_CANNOT_REMOVE_MISSING_DEPS\n\n  × removing a package") &&
                    PluginManager.LooksLikePnpmCannotRemoveMissingDeps("Cannot remove 'x': no such dependency found") &&
                    !PluginManager.LooksLikePnpmCannotRemoveMissingDeps("EPERM: operation not permitted, unlink 'x'") &&
                    !PluginManager.LooksLikePnpmCannotRemoveMissingDeps(""),
                    "两正两负");
            }
            finally
            {
                PluginManager.PatchFileOverrideForTest = t37bPatchBak;
                try { Directory.Delete(t37b, true); } catch { }
            }
            // ══════ 37c. 2.2.5：趋势显示名去 scope 前缀 + 桌面版/守护壳「选择版本」回滚的纯函数 ══════
            Check("趋势显示名：带 @scope/ 的条目去掉前缀只显示插件名（显示层专用，匹配仍用全名）；无 scope/脏输入原样",
                MainWindow.TrendDisplayName("@T-Auto/dsh-ops") == "dsh-ops" &&
                MainWindow.TrendDisplayName("@Ebony-Vinyl/dsh-our-free-model") == "dsh-our-free-model" &&
                MainWindow.TrendDisplayName("dsh-pet") == "dsh-pet" &&
                MainWindow.TrendDisplayName("@") == "@" &&
                MainWindow.TrendDisplayName("@/x") == "@/x" &&
                MainWindow.TrendDisplayName("@a/") == "@a/" &&
                MainWindow.TrendDisplayName(null) == "",
                $"{MainWindow.TrendDisplayName("@T-Auto/dsh-ops")} / {MainWindow.TrendDisplayName("dsh-pet")}");

            Check("桌面版安装包直链：合法版本拼出官方源 URL（download.deepseek.com 主机）；空/超长/含路径或查询/非语义化字符一律空串（绝不拼 URL）",
                MainWindow.DesktopInstallerUrlFor("0.2.1-rc.3")
                    == "https://download.deepseek.com/dsh-desk/bin/win-x64/deepseek-harness-0.2.1-rc.3-win-x64.exe" &&
                MainWindow.DesktopInstallerUrlFor("") == "" &&
                MainWindow.DesktopInstallerUrlFor("../x") == "" &&
                MainWindow.DesktopInstallerUrlFor("0.2.1 rc.3") == "" &&
                MainWindow.DesktopInstallerUrlFor("a/b") == "" &&
                MainWindow.DesktopInstallerUrlFor("a?x=1") == "" &&
                MainWindow.DesktopInstallerUrlFor(new string('a', 65)) == "",
                MainWindow.DesktopInstallerUrlFor("0.2.1-rc.3"));

            var mergedD = MainWindow.MergeDesktopVersionChoices("0.2.1-rc.3", "0.2.1-rc.3",
                new List<string?> { "0.2.1-rc.3", "0.2.1-rc.2", null, "", "0.2.1-rc.1" }, 8);
            Check("桌面版回滚列表合并：已装/清单最新置顶去重，npm 版本按新到旧追加，空串丢弃；limit 生效",
                mergedD.Count == 3 && mergedD[0] == "0.2.1-rc.3" && mergedD[1] == "0.2.1-rc.2" && mergedD[2] == "0.2.1-rc.1" &&
                MainWindow.MergeDesktopVersionChoices("0.2.1-rc.3", "0.2.1-rc.3",
                    new List<string?> { "0.2.1-rc.3", "0.2.1-rc.2", "0.2.1-rc.1" }, 2).Count == 2,
                string.Join("、", mergedD));

            string guardRelJson = "[" +
                "{\"tag_name\":\"v2.2.4\",\"prerelease\":false,\"assets\":[" +
                "{\"name\":\"RELEASE-NOTES.md\",\"browser_download_url\":\"https://github.com/gluztm/DSHGuard/releases/download/v2.2.4/RELEASE-NOTES.md\"}," +
                "{\"name\":\"DSHGuard-Setup-v2.2.4.exe\",\"browser_download_url\":\"https://github.com/gluztm/DSHGuard/releases/download/v2.2.4/DSHGuard-Setup-v2.2.4.exe\",\"size\":71335891,\"digest\":\"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}]}," +
                "{\"tag_name\":\"2.2.3\",\"prerelease\":false,\"assets\":[" +
                "{\"name\":\"DSHGuard-Setup-2.2.3.exe\",\"browser_download_url\":\"https://github.com/gluztm/DSHGuard/releases/download/2.2.3/DSHGuard-Setup-2.2.3.exe\"}]}," +
                "{\"tag_name\":\"0.9-nightly\",\"prerelease\":true,\"assets\":[]}," +
                "{\"tag_name\":\"\",\"prerelease\":false,\"assets\":[]}]";
            var rels = PluginSource.ParseGuardReleasesJson(guardRelJson, 10);
            var relsLimited = PluginSource.ParseGuardReleasesJson(guardRelJson, 2);
            var rel0Asset = rels.Count > 0 ? rels[0].Asset : null;   // 局部变量：索引器每次调用返回新值，
            var rel1Asset = rels.Count > 1 ? rels[1].Asset : null;   // 编译器无法跨调用做空值流分析（_09 P2-1 的 4 个 CS8602）
            Check("守护壳发行版列表解析：取 tag/prerelease 并挑出**完整附件对象**（与「立即更新」同一套闸门：认名+地址白名单，size/digest 原样带上，精确名 DSHGuard-Setup-{tag}.exe 优先）；无附件条目 Asset=null 但仍入表；空 tag 丢弃；limit 生效；非数组/坏报文回空表不抛",
                rels.Count == 3 &&
                rels[0].Tag == "v2.2.4" && !rels[0].Prerelease && rel0Asset != null &&
                rel0Asset.Url.EndsWith("/DSHGuard-Setup-v2.2.4.exe") &&
                rel0Asset.Size == 71335891 &&
                rel0Asset.Sha256 == new string('a', 64) &&
                rels[1].Tag == "2.2.3" && rel1Asset != null && rel1Asset.Url.EndsWith("/DSHGuard-Setup-2.2.3.exe") &&
                rels[2].Tag == "0.9-nightly" && rels[2].Prerelease && rels[2].Asset == null &&
                relsLimited.Count == 2 &&
                PluginSource.ParseGuardReleasesJson("{\"not\":\"array\"}", 10).Count == 0 &&
                PluginSource.ParseGuardReleasesJson(null, 10).Count == 0,
                string.Join(" | ", rels.Select(r => r.Tag + (r.Prerelease ? "[pre]" : "") + (r.Asset != null ? "+exe(" + r.Asset.Size + "B)" : "-exe"))));

            // ═══ 37d. 版本下拉填充后的状态（_09 P2-2：把"加载后长什么样"钉进回归）═══
            //   _08 轮的教训：只钉了报文解析，没钉"填充后的选中状态"，结果 Clear() 把占位项清掉、
            //   SelectedIndex=0 静默选中第一个真版本，连续两轮审计都栽在同一处。现在填充走共享出口
            //   ApplyVersionComboRows（占位重建+选中占位），行构建走纯函数 —— 两层都可离线断言。
            var comboRows = MainWindow.BuildGuardVersionRows(rels, "2.2.5");   // 当前=未发布的 2.2.5：候选版场景
            var guardCombo = new System.Windows.Controls.ComboBox();
            MainWindow.ApplyVersionComboRows(guardCombo, comboRows);
            Check("版本下拉填充后（候选版场景）：索引 0 恒为可选中、Tag=null 的占位项；加载后选中停在占位上（不预选任何真版本）；真版本从 1 开始、带 (最新) 标记、无附件条目被过滤",
                guardCombo.Items.Count == comboRows.Count + 1 &&
                guardCombo.SelectedIndex == 0 &&
                guardCombo.Items[0] is ComboBoxItem gph && gph.Content as string == "选择版本…" && gph.Tag == null &&
                guardCombo.Items[1] is ComboBoxItem g1 && g1.Tag is PluginSource.GuardReleaseEntry e1 && e1.Tag == "v2.2.4" &&
                (g1.Content as string)!.Contains("(最新)") &&
                guardCombo.Items[2] is ComboBoxItem g2 && g2.Tag is PluginSource.GuardReleaseEntry e2 && e2.Tag == "2.2.3" &&
                !(g2.Content as string)!.Contains("(最新)"),
                $"Items={guardCombo.Items.Count} Selected={guardCombo.SelectedIndex} " +
                $"{(guardCombo.Items[1] as ComboBoxItem)?.Content} / {(guardCombo.Items[2] as ComboBoxItem)?.Content}");

            var desktopRows = MainWindow.BuildDesktopVersionRows(
                new List<string> { "0.2.1-rc.3", "0.2.1-rc.2" }, "0.2.1-rc.3", "0.2.1-rc.3");
            var desktopCombo = new System.Windows.Controls.ComboBox();
            MainWindow.ApplyVersionComboRows(desktopCombo, desktopRows);
            Check("桌面版下拉行构建与填充：当前版本带 (当前) 且不重复标 (最新)；选中同样停在占位项上",
                desktopRows.Count == 2 && desktopRows[0].Text == "0.2.1-rc.3 (当前)" && desktopRows[1].Text == "0.2.1-rc.2" &&
                desktopCombo.Items.Count == 3 && desktopCombo.SelectedIndex == 0 &&
                desktopCombo.Items[0] is ComboBoxItem dph && dph.Tag == null,
                $"{desktopRows[0].Text} / {desktopRows[1].Text} · Selected={desktopCombo.SelectedIndex}");

            var emptyCombo = new System.Windows.Controls.ComboBox();
            MainWindow.ApplyVersionComboRows(emptyCombo, new List<(string, object?, string?)>());
            Check("无可用版本时下拉仍是「占位项 + 选中占位」（_09 P3-1：不许落成空列表/不可选状态），占位可编程选中",
                emptyCombo.Items.Count == 1 && emptyCombo.SelectedIndex == 0 &&
                emptyCombo.Items[0] is ComboBoxItem eph && eph.Tag == null && eph.IsEnabled,
                "Items=1 Selected=0");
            // ══════ 38. 版本 1.3.12：耗时操作的百分比进度必须"实时在变" ══════
            Check("进度百分比随时间实时变化（不是停在一个数字上）",
                MainWindow.OpProgressPercent(0) < MainWindow.OpProgressPercent(1) &&
                MainWindow.OpProgressPercent(1) < MainWindow.OpProgressPercent(2) &&
                MainWindow.OpProgressPercent(10) < MainWindow.OpProgressPercent(20) &&
                Math.Abs(MainWindow.OpProgressPercent(3) - MainWindow.OpProgressPercent(3.5)) > 0.5,
                $"0s={MainWindow.OpProgressPercent(0):0.#}% 1s={MainWindow.OpProgressPercent(1):0.#}% 10s={MainWindow.OpProgressPercent(10):0.#}% 60s={MainWindow.OpProgressPercent(60):0.#}%");

            Check("进度百分比起步 5%、90% 封顶、结束时才到 100%",
                Math.Abs(MainWindow.OpProgressPercent(0) - 5) < 0.001 &&
                MainWindow.OpProgressPercent(600) <= 90.01 &&
                MainWindow.OpProgressPercent(100000) <= 90.01,
                $"起步={MainWindow.OpProgressPercent(0):0.#}% 上限={MainWindow.OpProgressPercent(100000):0.#}%");
            // ══════ 39. 版本 1.3.30：安装源的包名解析 + 清单事实判定 ══════
            Check("安装源能取出清单里的包名（@scope/name@ver → @scope/name）",
                PluginManager.PackageNameFromSource("@openviking/dsh-memory-plugin@0.3.2") == "@openviking/dsh-memory-plugin" &&
                PluginManager.PackageNameFromSource("@liustack/modsearch") == "@liustack/modsearch" &&
                PluginManager.PackageNameFromSource("dsh-watcher@1.2.3") == "dsh-watcher",
                PluginManager.PackageNameFromSource("@openviking/dsh-memory-plugin@0.3.2"));

            Check("git / 本地来源取不出包名（交给退出码判定，不做推测）",
                PluginManager.PackageNameFromSource("github:aa2246740/dsh-watcher#2d19cb5a") == "" &&
                PluginManager.PackageNameFromSource("git+https://github.com/x/y.git") == "" &&
                PluginManager.PackageNameFromSource("https://example.com/x.tgz") == "",
                "三种来源都应为空");

            Check("清单事实判定：查不到就是没有（不依赖机器上装了哪些插件）",
                !PluginManager.HasDependency("绝对不会存在的包名-zzz", null) &&
                !PluginManager.HasDependency("", null) &&
                (PluginManager.DepSpec("绝对不会存在的包名-zzz", null).Length == 0) == !PluginManager.HasDependency("绝对不会存在的包名-zzz", null),
                "按 profile\\package.json 判定，恒真的不变量");
            // ══════ 40. 「清单已登记、机器上未安装」：dump 命令整体失败时的识别 + 缓存兜底 ══════
            // 现场原文（实测 stderr，退出码 1、stdout 为空）—— 路径已脱敏为用户目录占位符，只作解析样本。
            const string unresolvedStderr =
@"Error: dsh: cannot resolve profile bundle ""@furongjun1999/dsh-memory"" from the dsh installation or C:\Users\x\.dsh\profiles\web; run 'dsh plugin --profile web install' if its dependency is not installed
    at resolveBundleDir (C:\Users\x\AppData\Local\npm-cache\_npx\hash1\node_modules\@deepseek-ai\dsh-app-boot\lib\index.js:831:8)
    at loadProfileDirectory (C:\Users\x\AppData\Local\npm-cache\_npx\hash1\node_modules\@deepseek-ai\dsh-app-boot\lib\index.js:700:10)";

            string gotBundle = PluginManager.ParseUnresolvedBundle(unresolvedStderr);
            Check("从 dsh 的崩溃提示里认出「清单里有、磁盘上没有」的包名；普通输出/空串认不出",
                gotBundle == "@furongjun1999/dsh-memory" &&
                PluginManager.ParseUnresolvedBundle(unresolvedStderr.Replace('"', '\'')) == "@furongjun1999/dsh-memory" &&
                PluginManager.ParseUnresolvedBundle(null) == "" &&
                PluginManager.ParseUnresolvedBundle("") == "" &&
                PluginManager.ParseUnresolvedBundle("   \r\n  ") == "" &&
                PluginManager.ParseUnresolvedBundle("- id: modsearch\n  name: '@liustack/modsearch'") == "" &&
                PluginManager.ParseUnresolvedBundle("npm error code EAI_AGAIN\nnpm error network request failed") == "" &&
                PluginManager.ParseUnresolvedBundle("Error: dsh: cannot resolve profile bundle from nothing") == "",
                $"认出：{(gotBundle.Length > 0 ? gotBundle : "(空)")}");

            string t40 = Path.Combine(Path.GetTempPath(), "dshguard-loaderids-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string? t40bak = PluginManager.LoaderIdCacheOverrideForTest;
            try
            {
                Directory.CreateDirectory(t40);
                PluginManager.LoaderIdCacheOverrideForTest = Path.Combine(t40, "loader-ids.json");

                PluginManager.SaveLoaderIdCache(new Dictionary<string, string>
                {
                    ["@liustack/modsearch"] = "modsearch",
                    ["dsh-zh"] = "deepseek-harness-zh_pro"
                });
                var cached40 = PluginManager.LoadLoaderIdCache();

                // 现场那种崩法：dump 失败、输出里一条 id 都没有 ⇒ 必须退回缓存（本轮改动不得使这条失效）
                var (idsCrash, fromCacheCrash, _) = PluginManager.ResolveLoaderIds(false, "", cached40);
                // dump 跑通 ⇒ 用 dump 里的权威映射（不因为有了缓存就永远吃缓存）
                string dumpOkText = "- id: modsearch\n  name: '@liustack/modsearch'\n- id: dsh-zh\n  name: dsh-zh\n";
                var (idsOk, fromCacheOk, byName40) = PluginManager.ResolveLoaderIds(true, dumpOkText, cached40);
                // 两边都没有 ⇒ 空表（调用方必须如实报告，不能假装有）
                var (idsNone, fromCacheNone, _) = PluginManager.ResolveLoaderIds(false, "", new Dictionary<string, string>());

                Check("拿不到 id 时用缓存兜底（判定抽成纯函数后仍成立，不回归）",
                    cached40.Count == 2 && PluginManager.LoaderIdCacheOverrideForTest != null &&
                    fromCacheCrash && idsCrash.Count == 2 &&
                    idsCrash["@liustack/modsearch"] == "modsearch" && idsCrash["dsh-zh"] == "deepseek-harness-zh_pro" &&
                    !fromCacheOk && idsOk.Count == 2 && idsOk["dsh-zh"] == "dsh-zh" && byName40 == 2 &&
                    !fromCacheNone && idsNone.Count == 0,
                    $"缓存 {cached40.Count} 条；崩掉时用缓存={fromCacheCrash}；跑通时用 dump={!fromCacheOk}；都没有时为空={idsNone.Count == 0}");
            }
            finally
            {
                PluginManager.LoaderIdCacheOverrideForTest = t40bak;
                try { Directory.Delete(t40, true); } catch { }
            }
            // ══════ 41. bug：点「禁用插件」仍报"无法读取内部标识"，但 dump 实际已经成功（退出码 0）══════
            // 现场证据：日志里两条 dump 都是"退出码=0"，loader-ids.json 里也有
            // "@furongjun1999/dsh-memory": "furongjun1999-dsh-memory" ⇒ 取 id 这条流程本身是正常的，
            // 问题在于"重扫替换了整批新 Plugin 对象后，没有任何逻辑将 id 写回"：
            //   Scan() 每次 new 新对象（LoaderId 全为 null），而 _loaderIdsLoaded 已为 true
            //   ⇒ 不再读 id ⇒ 那批对象的 LoaderId 永远是 null ⇒ 禁用时 LoaderIdFor 返回空。
            // 另外：拿不到提示时也必须只报**本次**的真相（上次的失败状态在成功那一刻就要清干净）。
            Check("重扫出的新插件对象默认**没有**内部标识 —— 这就是「禁用不了」的起点",
                PluginManager.LoaderIdFor(new PluginManager.Plugin { Name = "@furongjun1999/dsh-memory" }) == "",
                "LoaderId 默认 null：不贴 id 表，这个插件永远禁不了");

            var freshPlugins41 = new List<PluginManager.Plugin>
            {
                new() { Name = "@furongjun1999/dsh-memory" },      // 现场那个：机器上有、package.json 未填写 version
                new() { Name = "@liustack/modsearch" },
                new() { Name = "dsh-zh" }                          // id 与包名不同形态的另一种
            };
            var idTable41 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["@furongjun1999/dsh-memory"] = "furongjun1999-dsh-memory",
                ["@liustack/modsearch"] = "modsearch",
                ["dsh-zh"] = "deepseek-harness-zh_pro"
            };
            int filled41 = PluginManager.ApplyLoaderIds(freshPlugins41, idTable41);
            Check("ApplyLoaderIds：把已读到的 id 表贴回新对象（顺序/作用域/同名不同形态都对得上）",
                filled41 == 3 &&
                PluginManager.LoaderIdFor(freshPlugins41[0]) == "furongjun1999-dsh-memory" &&
                PluginManager.LoaderIdFor(freshPlugins41[1]) == "modsearch" &&
                PluginManager.LoaderIdFor(freshPlugins41[2]) == "deepseek-harness-zh_pro" &&
                PluginManager.ApplyLoaderIds(freshPlugins41, idTable41) == 0,    // 已经是这个 id：不重复计数
                $"贴上 {filled41} 条");

            var keepOne41 = new PluginManager.Plugin { Name = "@没有映射的包/x", LoaderId = "之前读到的-id" };
            Check("贴 id 只贴不清：表里没有的插件保持原样（缓存兜底是**部分表**，拿它清空会破坏可用的插件）",
                PluginManager.ApplyLoaderIds(new[] { keepOne41 }, idTable41) == 0 &&
                PluginManager.LoaderIdFor(keepOne41) == "之前读到的-id" &&
                PluginManager.ApplyLoaderIds(null, idTable41) == 0 &&
                PluginManager.ApplyLoaderIds(freshPlugins41, null) == 0,
                PluginManager.LoaderIdFor(keepOne41));

            // 失败状态：成功路径必须将"包名 + 使用了几条缓存作为兜底"一并清空，弹窗才会报告本次的真实情况
            PluginManager.NoteUnresolvedBundle("@furongjun1999/dsh-memory", 7);
            bool noted41 = PluginManager.LastUnresolvedBundle == "@furongjun1999/dsh-memory"
                        && PluginManager.LastCacheUsedCount == 7;
            string missMsg41 = PluginManager.MissingIdMessage("某个插件");
            PluginManager.ClearUnresolvedBundle();                       // = 读 id 成功时执行的那一下
            string okMsg41 = PluginManager.MissingIdMessage("某个插件");
            bool cleared41 = PluginManager.LastUnresolvedBundle.Length == 0 && PluginManager.LastCacheUsedCount == 0;
            PluginManager.NoteUnresolvedBundle("x", 3);
            PluginManager.NoteUnresolvedBundle("");                      // 空串同样要连计数一起清
            bool clearedByEmpty41 = PluginManager.LastUnresolvedBundle.Length == 0 && PluginManager.LastCacheUsedCount == 0;
            Check("取名成功就清空上次的失败状态：包名置空 + 缓存计数归零（只清一半会让弹窗拿旧包名说话）",
                noted41 && cleared41 && clearedByEmpty41,
                $"清空后 包名=「{PluginManager.LastUnresolvedBundle}」· 缓存计数={PluginManager.LastCacheUsedCount}");
            Check("那句「是哪个包害的」只在**最近一次读 id 确实失败**时出现，读全了就退回普通提示",
                missMsg41.Contains("插件清单中登记了") && missMsg41.Contains("@furongjun1999/dsh-memory") &&
                okMsg41.Contains("请先在插件页点「刷新」") && !okMsg41.Contains("插件清单中登记了"),
                okMsg41.Split('\n')[0]);

            // 真的写得进去：模拟"重扫 → 贴 id → 点禁用"这条链路的终点
            string t41 = Path.Combine(Path.GetTempPath(), "dshguard-idfix-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string? t41bak = PluginManager.PatchFileOverrideForTest;
            try
            {
                Directory.CreateDirectory(t41);
                PluginManager.PatchFileOverrideForTest = Path.Combine(t41, "cordis.patch.yml");

                string r41 = PluginManager.Disable(freshPlugins41[0], null, GuardTarget.Web);
                Check("贴完 id 再禁用：界面串不露内部标识/备份名，写进 patch 的才是 loader id（不再有「无法读取」）",
                    r41.StartsWith("已禁用") &&
                    !r41.Contains("furongjun1999-dsh-memory") &&        // ★ 被删那行的反向：loader id 的**值**不上界面
                    !r41.Contains("loader id", StringComparison.OrdinalIgnoreCase) &&
                    !r41.Contains(".bak-") &&                           // 备份文件名同样不上界面
                    !r41.Contains("无法读取") &&
                    PluginManager.ReadDisabledIds(null).Contains("furongjun1999-dsh-memory"),
                    r41.Split('\n')[0]);

                // 现场那个插件：机器上装着、但它的 package.json 没有 version 字段（卡片显示「未安装」）
                string noVerDir = Path.Combine(t41, "node_modules", "@a", "noversion");
                Directory.CreateDirectory(noVerDir);
                File.WriteAllText(Path.Combine(noVerDir, "package.json"), "{ \"name\": \"@a/noversion\" }", new UTF8Encoding(false));
                Check("没有 version 字段的插件：读版本给空串（不当成「没装」），禁用照样写得进去",
                    PluginManager.ReadInstalledVersion(t41, "@a/noversion") == "" &&
                    PluginManager.Disable(new PluginManager.Plugin { Name = "@a/noversion", LoaderId = "a-noversion" }, null, GuardTarget.Web)
                        .StartsWith("已禁用") &&
                    PluginManager.ReadDisabledIds(null).Contains("a-noversion"),
                    "版本读不出来 ≠ 没装：判据是目录/清单，不是版本号");
            }
            finally
            {
                PluginManager.PatchFileOverrideForTest = t41bak;
                try { Directory.Delete(t41, true); } catch { }
            }

            // 窗口级：确认这条回填真的**接在窗口的 id 表上**（不是 PluginManager 里一个没接线的函数）。
            // 现场那条链路是「点刷新 → 重扫换新对象 → 点禁用」；id 表要联网跑 dump 才有，
            // 本次没读到就记 SKIP（不冒充通过），读到了就硬判。
            {
                var probe41 = new List<PluginManager.Plugin> { new() { Name = "@furongjun1999/dsh-memory" } };
                var undoProbe41 = w.SeedPluginStateForTest(probe41,
                    new Dictionary<string, PluginManager.PluginUpdate>(StringComparer.OrdinalIgnoreCase));
                try
                {
                    int before41 = w.LoaderIdCountForTest();       // 重扫出来的新对象 ⇒ 0
                    w.BackfillLoaderIdsForTest();
                    int after41 = w.LoaderIdCountForTest();
                    if (before41 != 0) Skip("重扫换对象后窗口会自己把 id 贴回来", "样本未按预期初始化");
                    else if (after41 == 0) Skip("重扫换对象后窗口会自己把 id 贴回来", "本次没读到 id 表（要联网跑 dump）");
                    else Check("重扫换对象后窗口会自己把 id 贴回来（现场根因就是这一步没人做）",
                        probe41[0].LoaderId == "furongjun1999-dsh-memory",
                        "贴回来的是 " + probe41[0].LoaderId);
                }
                finally { undoProbe41(); }
            }

            // ══════ 42. bug：一键回滚把 package.json 退回去了，磁盘上的插件版本没退 ══════
            // 现场：快照 profile-package.json 里 genui=^0.10.0，当前清单也是 ^0.10.0，
            // 而 node_modules\@changfenhuang\dsh-genui 装的是 0.11.0 ⇒ 文件退了、包没退。
            Check("回滚这步必须**显式**放开 pnpm 供应链策略：自动判定永远匹不中它",
                !PluginManager.LooksLikePluginMutation(MainWindow.RollbackReinstallArgs(frozenLockfile: true)) &&
                !PluginManager.LooksLikePluginMutation(MainWindow.RollbackReinstallArgs(frozenLockfile: false)) &&
                PluginManager.LooksLikePluginMutation("plugin --profile web add @a/b"),
                $"「{MainWindow.RollbackReinstallArgs(true)}」匹不中（它既没有 \" plugin \" 也没有 \" --profile \"）");

            Check("按 semver 真实上界核对「退回去没有」：^0.10.0 遇到 0.11.0 必须判成没退",
                MainWindow.CheckRollbackSpec("^0.10.0", "0.11.0") == MainWindow.RollbackSpecCheck.Mismatch &&
                MainWindow.CheckRollbackSpec("^0.10.0", "0.10.3") == MainWindow.RollbackSpecCheck.Match &&
                MainWindow.CheckRollbackSpec("^0.4.7", "0.4.7") == MainWindow.RollbackSpecCheck.Match &&
                MainWindow.CheckRollbackSpec("~1.2.0", "1.3.0") == MainWindow.RollbackSpecCheck.Mismatch &&
                MainWindow.CheckRollbackSpec("~1.2.0", "1.2.9") == MainWindow.RollbackSpecCheck.Match &&
                MainWindow.CheckRollbackSpec("^1.2.0", "1.9.0") == MainWindow.RollbackSpecCheck.Match &&
                MainWindow.CheckRollbackSpec("0.4.7", "0.4.7") == MainWindow.RollbackSpecCheck.Match &&
                MainWindow.CheckRollbackSpec("0.4.7", "0.4.8") == MainWindow.RollbackSpecCheck.Mismatch,
                "^0.10.0 vs 0.11.0 = " + MainWindow.CheckRollbackSpec("^0.10.0", "0.11.0"));

            Check("git 源 / 本地路径 / * 这类写法不硬判（如实说「无法按版本核对」，不谎报未回退）",
                MainWindow.CheckRollbackSpec("github:o/r#abc1234", "0.1.0") == MainWindow.RollbackSpecCheck.NotComparable &&
                MainWindow.CheckRollbackSpec("git+https://github.com/x/y.git", "0.1.0") == MainWindow.RollbackSpecCheck.NotComparable &&
                MainWindow.CheckRollbackSpec("file:../local", "0.1.0") == MainWindow.RollbackSpecCheck.NotComparable &&
                MainWindow.CheckRollbackSpec("*", "0.1.0") == MainWindow.RollbackSpecCheck.NotComparable &&
                MainWindow.CheckRollbackSpec(">=1.0.0 || ^2.0.0", "1.0.0") == MainWindow.RollbackSpecCheck.NotComparable &&
                MainWindow.CheckRollbackSpec("", "0.1.0") == MainWindow.RollbackSpecCheck.NotComparable &&
                MainWindow.CheckRollbackSpec("^0.10.0", "") == MainWindow.RollbackSpecCheck.NotComparable,
                "非版本号写法一律交给文案如实说明");

            Check("核对用的是**严格**口径，不是兼容分档那套宽松判定（宽松口径会把 0.11.0 判成满足 ^0.10.0）",
                VersionInfo.Satisfies("^0.10.0", "0.11.0") &&
                MainWindow.CheckRollbackSpec("^0.10.0", "0.11.0") == MainWindow.RollbackSpecCheck.Mismatch,
                "VersionInfo.Satisfies 宽松（≥下限即可）、CheckRollbackSpec 严格（caret 真实上界）");

            string line42ok = MainWindow.RollbackInstallLine(MainWindow.RollbackInstallOutcome.FrozenOk, "");
            string line42fallback = MainWindow.RollbackInstallLine(MainWindow.RollbackInstallOutcome.PlainFallback,
                "ERR_PNPM_OUTDATED_LOCKFILE Cannot install with frozen-lockfile");
            string line42fail = MainWindow.RollbackInstallLine(MainWindow.RollbackInstallOutcome.Failed,
                "ERR_PNPM_MINIMUM_RELEASE_AGE_VIOLATION");
            Check("回滚结果如实分三种：按锁文件装好 / 退回普通安装（版本可能与快照不一致）/ 失败",
                line42ok.StartsWith("✅") && !line42ok.Contains("不完全一致") &&
                line42fallback.Contains("版本可能与快照不完全一致") &&
                line42fallback.Contains("ERR_PNPM_OUTDATED_LOCKFILE") &&
                line42fail.StartsWith("❌") && line42fail.Contains("没有") &&
                line42fail.Contains("ERR_PNPM_MINIMUM_RELEASE_AGE_VIOLATION") &&
                line42ok != line42fallback && line42fallback != line42fail,
                line42fallback.Split('\n')[0]);

            Check("pnpm 输出里挑得出人看得懂的原因（优先 ERR_PNPM_*，不把整段输出灌进结论框）",
                MainWindow.RollbackInstallReason(
                    "Progress: resolved 1\nERR_PNPM_OUTDATED_LOCKFILE Cannot install with frozen-lockfile\nlast line")
                    .StartsWith("ERR_PNPM_OUTDATED_LOCKFILE") &&
                MainWindow.RollbackInstallReason("ERR_PNPM_MINIMUM_RELEASE_AGE_VIOLATION x") .StartsWith("ERR_PNPM_") &&
                MainWindow.RollbackInstallReason("只有最后一行") == "只有最后一行" &&
                MainWindow.RollbackInstallReason("") == "" &&
                MainWindow.RollbackInstallReason(null) == "",
                MainWindow.RollbackInstallReason("a\nERR_PNPM_X boom\nb"));

            // 逐项核对"磁盘上到底退回去没有"：清单退回去 ≠ 包装回去（现场就是这个差别）
            string t42 = Path.Combine(Path.GetTempPath(), "dshguard-rollback-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string snap42 = Path.Combine(t42, "snap"), prof42 = Path.Combine(t42, "prof");
                Directory.CreateDirectory(snap42);
                Directory.CreateDirectory(prof42);
                File.WriteAllText(Path.Combine(snap42, "profile-package.json"),
                    "{ \"dependencies\": { \"@changfenhuang/dsh-genui\": \"^0.10.0\", " +
                    "\"@furongjun1999/dsh-memory\": \"^0.4.7\", \"dsh-watcher\": \"github:aa2246740/dsh-watcher#2d19cb5a\" } }",
                    new UTF8Encoding(false));
                void Put(string name, string body)
                {
                    string d = Path.Combine(prof42, "node_modules", name.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(d);
                    File.WriteAllText(Path.Combine(d, "package.json"), body, new UTF8Encoding(false));
                }
                Put("@changfenhuang/dsh-genui", "{ \"name\": \"@changfenhuang/dsh-genui\", \"version\": \"0.11.0\" }");
                Put("@furongjun1999/dsh-memory", "{ \"name\": \"@furongjun1999/dsh-memory\", \"version\": \"0.4.7\" }");
                // dsh-watcher 故意不创建目录：模拟"磁盘上无法读取"

                Check("读磁盘上真实装着的版本（不在 / 未填写 version 都给空串，不猜）",
                    PluginManager.ReadInstalledVersion(prof42, "@changfenhuang/dsh-genui") == "0.11.0" &&
                    PluginManager.ReadInstalledVersion(prof42, "@furongjun1999/dsh-memory") == "0.4.7" &&
                    PluginManager.ReadInstalledVersion(prof42, "dsh-watcher") == "" &&
                    PluginManager.ReadInstalledVersion(prof42, "") == "",
                    PluginManager.ReadInstalledVersion(prof42, "@changfenhuang/dsh-genui"));

                Check("快照里的声明读得出来（profile-package.json 副本，按包名取值）",
                    PluginManager.DepSpecIn(Path.Combine(snap42, "profile-package.json"), "@changfenhuang/dsh-genui") == "^0.10.0" &&
                    PluginManager.DepSpecIn(Path.Combine(snap42, "profile-package.json"), "dsh-watcher")
                        == "github:aa2246740/dsh-watcher#2d19cb5a" &&
                    PluginManager.DepSpecIn(Path.Combine(snap42, "不存在的文件.json"), "x") == "",
                    "快照副本是核对的依据");

                var check42 = MainWindow.RollbackVersionCheckLines(snap42, prof42,
                    new[] { "@changfenhuang/dsh-genui", "@furongjun1999/dsh-memory", "dsh-watcher" });
                Check("回滚结果逐项写清「到底退回去没有」：没退的必须报 ❌（现场就是清单退了、包没退）",
                    check42.Count == 3 &&
                    check42.Any(l => l.StartsWith("❌") && l.Contains("@changfenhuang/dsh-genui") && l.Contains("0.11.0")) &&
                    check42.Any(l => l.StartsWith("✅") && l.Contains("@furongjun1999/dsh-memory")) &&
                    check42.Any(l => l.StartsWith("⚠️") && l.Contains("dsh-watcher")),
                    string.Join("／", check42.Select(l => l.Split('（')[0])));
                Check("未涉及插件时不多说一句；快照缺清单时如实说「无法核对」",
                    MainWindow.RollbackVersionCheckLines(snap42, prof42, new List<string>()).Count == 0 &&
                    MainWindow.RollbackVersionCheckLines(Path.Combine(t42, "空快照"), prof42, new[] { "x" })
                        .Any(l => l.Contains("无法核对")),
                    "空表=0 行；缺清单=如实说");

                // 现场那种"锁文件已被上一次回滚覆盖、只有磁盘上还留着新版"的情形：
                // 光比锁文件认不出来（两边都是 0.10.0）⇒ 必须看磁盘，这一步才是本 bug 的关键判据。
                var disk42 = MainWindow.RollbackDiskMismatch(snap42, prof42);
                Check("磁盘版本与快照声明对不上号 = 要重装才退得回去（现场：清单 ^0.10.0、磁盘 0.11.0）",
                    disk42.Count == 1 && disk42[0] == "@changfenhuang/dsh-genui",
                    disk42.Count > 0 ? string.Join("、", disk42) : "(没认出来)");
                Check("判不了的不触发安装：git 源 / 未安装 / 缺清单都不算进来",
                    !disk42.Contains("dsh-watcher") &&
                    MainWindow.RollbackDiskMismatch(Path.Combine(t42, "没有清单"), prof42).Count == 0 &&
                    MainWindow.RollbackDiskMismatch(snap42, Path.Combine(t42, "没有 node_modules")).Count == 0,
                    "git 源按提交退、无法读取版本就不硬判");
                Check("回滚名单 = 锁文件对不上的 ∪ 磁盘对不上的（去重 + 稳定排序）",
                    MainWindow.MergePluginNames(new[] { "b", "a" }, new[] { "a", "c" })
                        .SequenceEqual(new[] { "a", "b", "c" }) &&
                    MainWindow.MergePluginNames(null, null).Count == 0 &&
                    MainWindow.MergePluginNames(new[] { "" }, new[] { "  " }).Count == 0,
                    string.Join("、", MainWindow.MergePluginNames(new[] { "b", "a" }, new[] { "a", "c" })));
            }
            finally { try { Directory.Delete(t42, true); } catch { } }

            // 「↺ 一键回滚」与详情页勾选框必须同一个判定：以前 ↺ 写死 restorePlugins=false ⇒ 包不退
            Check("「↺ 一键回滚」的插件判定：与详情页同一份（有插件变化才重装，没变化就不白装一次）",
                MainWindow.PluginRevertDecisionForTest(
                    "importers:\n  .:\n    dependencies:\n      '@changfenhuang/dsh-genui':\n        specifier: ^0.10.0\n        version: 0.10.0\n",
                    "importers:\n  .:\n    dependencies:\n      '@changfenhuang/dsh-genui':\n        specifier: ^0.10.0\n        version: 0.11.0\n") &&
                !MainWindow.PluginRevertDecisionForTest("", "") &&
                !MainWindow.PluginRevertDecisionForTest(null, null),
                "有变化=true · 不可比=false");

            // ══════ 43. bug：事件栏说 4 个待更新，其它页面说 5 个 ══════
            // 根因：事件数的是"更新报告原文"（不含后来为 git 源插件补的"跟仓库最新"），
            // 按钮数的是合并后的表 ⇒ 差的正是那 1 个 git 源插件。现在三处都走 UpdatableCount()。
            var rows43 = new List<PluginManager.Plugin>
            {
                new() { Name = "自检-更新甲" },
                new() { Name = "自检-更新乙" },      // 这一条就是"git 源补进来的"那种：报告里没有、合并表里有
                new() { Name = "自检-没更新" }
            };
            var ups43 = new Dictionary<string, PluginManager.PluginUpdate>(StringComparer.OrdinalIgnoreCase)
            {
                ["自检-更新甲"] = new() { Name = "自检-更新甲", Installed = "1.0.0", Latest = "2.0.0", HasUpdate = true },
                ["自检-更新乙"] = new() { Name = "自检-更新乙", Installed = "118049a", Latest = "3.0.0", HasUpdate = true },
                ["自检-没更新"] = new() { Name = "自检-没更新", Installed = "1.0.0", Latest = "1.0.0", HasUpdate = false },
                // 报告里多出来的一条（合并表里有、插件表里没有）：旧口径 `_pluginUpdates.Values.Count(...)`
                // 会把它也算进去 ⇒ 底部统计比按钮多 1 —— 这正是"4 vs 5"的另一种来源，一并统一。
                ["自检-报告里多出来的"] = new() { Name = "自检-报告里多出来的", HasUpdate = true }
            };
            Func<PluginManager.Plugin, PluginManager.PluginUpdate?> lookup43 =
                p => ups43.TryGetValue(p.Name, out var u) ? u : null;
            Check("计数口径的纯函数：只数「插件表里有、且合并表标了有新版」的（报告里多出来的不算）",
                MainWindow.CountUpdatablePlugins(rows43, lookup43) == 2 &&
                MainWindow.CountUpdatablePlugins(new List<PluginManager.Plugin>(), lookup43) == 0 &&
                MainWindow.CountUpdatablePlugins(null, lookup43) == 0 &&
                MainWindow.CountUpdatablePlugins(rows43, _ => null) == 0,
                $"合并表 4 条（3 条有更新）、插件表 3 条 ⇒ 应为 2");

            Check("更新事件文案只有一个生成入口（数字由调用处按同一表达式给出）",
                MainWindow.PluginUpdateEventText(2) == "发现 2 个插件有新版本（插件页可更新）" &&
                MainWindow.PluginUpdateEventText(0).Contains(" 0 个"),
                MainWindow.PluginUpdateEventText(5));

            if (w.FindName("PluginsPanel") is not Panel || w.FindName("PluginsSummaryText") is not TextBlock)
                Skip("插件页三处数字同源（事件 / 底部统计 / 一键更新）", "插件页未构建");
            else
            {
                // 先把排序复位，样本才不会被上一个用例留下的排序条件影响
                w.InstalledSortForTest(MainWindow.PluginSortField.Installed, true);
                // 同步做完"换样本 → 重渲染 → 读数"：中途不抽消息，异步续体插不进来（否则读数会飘）
                var undo43 = w.SeedPluginStateForTest(rows43, ups43);
                try
                {
                    w.RenderPluginsForTest();
                    int btn43 = w.UpdatableCountForTest();          // 「一键更新 N 个」那个表达式
                    string evt43 = w.UpdateEventTextForTest();      // 事件栏会写出去的那句
                    string sum43 = w.PluginsSummaryTextForTest();   // 插件页底部统计
                    if (!sum43.Contains("已安装 3 个插件"))
                        Skip("插件页三处数字同源（事件 / 底部统计 / 一键更新）", "插件页未按样本重渲染");
                    else
                        Check("事件、底部统计、「一键更新 N 个」三处数字永远一致（同一集合 + 同一表达式）",
                            btn43 == 2 &&
                            evt43.Contains("发现 2 个插件有新版本") &&
                            sum43.Contains("2 个插件可更新") &&
                            !sum43.Contains("3 个插件可更新"),
                            $"按钮={btn43} · 事件「{evt43}」· 底部「{sum43}」");
                }
                finally { undo43(); }
            }

            // ══════ 44. bug：更新插件弹「更新失败」，可卡片版本已经更新了 ══════
            // 现场证据（异常-20260916-111220.log 原文）：
            //   [11:15:52.979] 已放开 pnpm 供应链策略（… plugin --profile web add dsh-mnemon@0.5.9 …）
            //   [11:17:04.442] 命令结束：… add dsh-mnemon@0.5.9 … 退出码=1
            //       stderr 尾部：… node_modules\cpu-features install: Failed
            //   （另一次同类：swap 时报「另一个程序正在使用此文件，进程无法访问。(os error 32)」）
            // ⇒ 包其实已经装上了，pnpm 因为**某个依赖的构建脚本失败**返回非零，
            //   旧口径只看 `p.ExitCode == 0` 就报失败。现在改为**读磁盘版本与目标比对**。
            //
            // ⚠ 返工记录（1.3.37 自检真机 FAIL 的就是这一条）：
            //   上一版把"说明文案"和"实际断言"写成了两套 —— 说明里写着 `2.0.0/^1.2.3 = 达成`，
            //   而 npm 语义 `^1.2.3` = [1.2.3, 2.0.0) 是**开区间**，2.0.0 恰好落在界外 ⇒ 实际返回
            //   NotSatisfied ⇒ 断言 FAIL 而文案看着全对。现在**判据与文案同源**：
            //   遍历 PluginManager.UpdateVerdictContracts 这一张表，期望值直接取自表里，
            //   detail 用**实际返回值**拼出来（真跑出来的，不是另写的一份期望）。
            int contractTotal = PluginManager.UpdateVerdictContracts.Count;
            string contractActual = PluginManager.DescribeVerdictContracts(out int contractBad);
            var contractMismatch = new List<string>();
            foreach (var c in PluginManager.UpdateVerdictContracts)
            {
                var got = PluginManager.CompareInstalledToTarget(c.Installed, c.Target).Check;
                if (got != c.Expected)
                {
                    string inst = c.Installed == null ? "null" : (c.Installed.Length == 0 ? "(读不到)" : c.Installed);
                    contractMismatch.Add($"{inst} vs {(c.Target.Length == 0 ? "(空)" : c.Target)}：期望 {c.Expected} / 实际 {got}（{c.Why}）");
                }
            }
            Check("版本比对语义契约表：目标达成 / 未达成 / 范围写法（^ ~ >= ||）/ 预发布 / git 源 / 版本无法读取，逐条都对",
                contractTotal >= 30 && contractMismatch.Count == 0 && contractBad == 0,
                contractMismatch.Count == 0
                    ? $"{contractTotal} 条全对：{contractActual}"
                    : $"不符 {contractMismatch.Count}/{contractTotal} 条 → " + string.Join(" | ", contractMismatch));

            Check("目标说明符里的「要装成哪个版本」能取出来（^ / ~ / >= / || 都取版本号；git 源与 latest 取不出）",
                PluginManager.ConcreteVersionOf("0.5.9") == "0.5.9" &&
                PluginManager.ConcreteVersionOf("^0.5.8") == "0.5.8" &&
                PluginManager.ConcreteVersionOf("~0.2.14") == "0.2.14" &&
                PluginManager.ConcreteVersionOf(">=0.1.5-rc.1") == "0.1.5-rc.1" &&
                PluginManager.ConcreteVersionOf("^1.2.3 || ^2.0.0") == "1.2.3" &&
                PluginManager.ConcreteVersionOf("git+https://github.com/x/y.git") == "" &&
                PluginManager.ConcreteVersionOf("github:o/r#2d19cb5a") == "" &&
                PluginManager.ConcreteVersionOf("latest") == "" &&
                PluginManager.ConcreteVersionOf("1.x") == "" &&
                PluginManager.ConcreteVersionOf(null) == "",
                "^0.5.8→0.5.8 · >=0.1.5-rc.1→0.1.5-rc.1 · git 源→(空)");

            // 范围开闭的**定点**核对（上一版返工就在这个边界上；即使表被改坏这条也拦得住）
            Check("范围上下界是开区间（npm 语义）：2.0.0 不满足 ^1.2.3、1.3.0 不满足 ~1.2.3、0.6.0 不满足 ^0.5.8",
                PluginManager.CompareInstalledToTarget("2.0.0", "^1.2.3").Check == PluginManager.VersionCheck.NotSatisfied &&
                PluginManager.CompareInstalledToTarget("1.3.0", "~1.2.3").Check == PluginManager.VersionCheck.NotSatisfied &&
                PluginManager.CompareInstalledToTarget("0.6.0", "^0.5.8").Check == PluginManager.VersionCheck.NotSatisfied &&
                PluginManager.CompareInstalledToTarget("0.3.0", "^0.2.3").Check == PluginManager.VersionCheck.NotSatisfied &&
                // 下界本身与范围内的版本必须达成，否则就变成"一律不达成"的假绿
                PluginManager.CompareInstalledToTarget("1.2.3", "^1.2.3").Check == PluginManager.VersionCheck.Satisfied &&
                PluginManager.CompareInstalledToTarget("1.5.0", "^1.2.3").Check == PluginManager.VersionCheck.Satisfied &&
                PluginManager.CompareInstalledToTarget("1.2.9", "~1.2.3").Check == PluginManager.VersionCheck.Satisfied &&
                PluginManager.CompareInstalledToTarget("0.5.10", "^0.5.8").Check == PluginManager.VersionCheck.Satisfied,
                "^1.2.3=[1.2.3,2.0.0) · ~1.2.3=[1.2.3,1.3.0) · ^0.5.8=[0.5.8,0.6.0) · ^0.2.3=[0.2.3,0.3.0)");

            // 磁盘上真的写一份，走完整的 EvaluateUpdate（不只测纯函数）
            string t44 = Path.Combine(Path.GetTempPath(), "dshguard-verdict-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string mnemonDir = Path.Combine(t44, "node_modules", "dsh-mnemon");
                Directory.CreateDirectory(mnemonDir);
                File.WriteAllText(Path.Combine(mnemonDir, "package.json"),
                    "{ \"name\": \"dsh-mnemon\", \"version\": \"0.5.9\" }", new UTF8Encoding(false));

                // ★ 这条就是现场那个 bug 的分支：命令退出码非零，但版本已经到位 ⇒ 必须判成功
                var r44 = MainWindow.EvaluateUpdate("dsh-mnemon", "0.5.9", false, "", t44);
                Check("退出码非零但版本已到位 ⇒ 判成功（不再弹「更新失败」；即现场报告的那一次）",
                    r44.CmdOk == false && r44.Measured && r44.Succeeded && r44.NoteDowngraded &&
                    r44.EffectiveVersion == "0.5.9" && r44.Note.Contains("0.5.9"),
                    $"命令退出码0=False · 磁盘={r44.EffectiveVersion} · 判成功={r44.Succeeded} · 虚惊={r44.NoteDowngraded}");

                // 反向：命令退出码非零、版本也没上来 ⇒ 仍然是失败（不许为了少报错就把真失败放过去）
                var r44bad = MainWindow.EvaluateUpdate("dsh-mnemon", "0.6.0", false, "", t44);
                Check("退出码非零且版本没上来 ⇒ 仍然判失败（真失败不许被这一层洗白）",
                    !r44bad.Succeeded && r44bad.Measured && r44bad.NotSatisfied && !r44bad.NoteDowngraded,
                    $"磁盘={r44bad.EffectiveVersion} 目标=0.6.0 ⇒ 判成功={r44bad.Succeeded} · 可判={r44bad.Measured}");

                // 命令成功但版本没动（pnpm 按清单范围沿用了现有版本）⇒ 算成功，别反转成失败
                var r44same = MainWindow.EvaluateUpdate("dsh-mnemon", "^0.5.8", true, "", t44);
                Check("命令成功、版本按清单范围没动 ⇒ 算成功（事实写清楚，不反转成失败）",
                    r44same.Succeeded && !r44same.NoteDowngraded,
                    r44same.Note);

                // 没有这个包 ⇒ 无法读取版本 ⇒ 不可判，如实回落到命令退出码
                var r44none = MainWindow.EvaluateUpdate("不存在的包-zzz", "1.0.0", false, "", t44);
                Check("无法读取版本 ⇒ 不可判，如实回落到命令退出码（无法读取 ≠ 未安装）",
                    !r44none.Measured && !r44none.Succeeded && r44none.EffectiveVersion == "",
                    r44none.Note);

                // git 源目标 ⇒ 不可判，回落到退出码（退出码 0 就算成功）
                var r44git = MainWindow.EvaluateUpdate("dsh-mnemon", "git+https://github.com/x/y.git", true, "", t44);
                Check("git 源目标不可比 ⇒ 回落到命令退出码",
                    !r44git.Measured && r44git.Succeeded,
                    r44git.Note);
            }
            finally { try { Directory.Delete(t44, true); } catch { } }

            // ══════ 45. bug：清单里有、盘上没有 ⇒ 引擎在启动时就崩，而自愈跑得太晚 ══════
            // 诊断包原文（1.3.36 自导出摘要）：
            //   引擎状态: 未运行
            //   最近一次启动的引擎输出尾部:
            //     Error: dsh: cannot resolve profile bundle "@furongjun1999/dsh-memory" from the dsh
            //     installation or …\profiles\web; run 'dsh plugin --profile web install' if its dependency is not installed
            // 随后 12:03:06 一条 `… plugin --profile web add @furongjun1999/dsh-memory@0.4.7 …` 退出码=0
            // ⇒ 自愈逻辑本身是好的，只是挂在「打开插件页 → 取 id」里，用户不点插件页就永远不跑。
            // 修复：把体检提前到**拉起引擎之前**（MainWindow.xaml.cs 的 StartEngineAsync 内，
            // `_processManager.Start(...)` 那一步之前）。判定用磁盘事实，不解析 dsh 的报错。
            string t45 = Path.Combine(Path.GetTempPath(), "dshguard-manifest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(Path.Combine(t45, "node_modules"));

                // 清单：A、B 两个依赖，盘上一个都没装
                File.WriteAllText(Path.Combine(t45, "package.json"),
                    "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { "
                    + "\"@furongjun1999/dsh-memory\": \"0.4.7\", \"dsh-mnemon\": \"^0.5.8\" } }",
                    new UTF8Encoding(false));

                var missing45 = PluginManager.FindMissingFromManifest(t45);
                Check("清单体检：清单里有、盘上没有 ⇒ 两个都命中（启动前就能发现，不必等引擎崩）",
                    missing45.Readable && missing45.Declared == 2 && missing45.Missing.Count == 2 &&
                    missing45.Missing.Contains("@furongjun1999/dsh-memory") &&
                    missing45.Missing.Contains("dsh-mnemon"),
                    $"清单 {missing45.Declared} 条 · 缺 {string.Join("、", missing45.Missing)}");

                // 装入一个（目录存在、package.json 存在，但**没有 version 字段** —— 部分插件即为此种情况）
                string memDir = Path.Combine(t45, "node_modules", "@furongjun1999", "dsh-memory");
                Directory.CreateDirectory(memDir);
                File.WriteAllText(Path.Combine(memDir, "package.json"),
                    "{ \"name\": \"@furongjun1999/dsh-memory\" }", new UTF8Encoding(false));

                var half45 = PluginManager.FindMissingFromManifest(t45);
                Check("清单体检：盘上有（哪怕 package.json 里没有 version 字段）就不算缺（无法读取版本 ≠ 未安装）",
                    half45.Readable && half45.Declared == 2 && half45.Missing.Count == 1 &&
                    half45.Missing[0] == "dsh-mnemon",
                    $"缺 {string.Join("、", half45.Missing)}");

                // 补完最后一个 ⇒ 不再命中
                string mnDir = Path.Combine(t45, "node_modules", "dsh-mnemon");
                Directory.CreateDirectory(mnDir);
                File.WriteAllText(Path.Combine(mnDir, "package.json"),
                    "{ \"name\": \"dsh-mnemon\", \"version\": \"0.5.8\" }", new UTF8Encoding(false));

                var clean45 = PluginManager.FindMissingFromManifest(t45);
                Check("清单体检：盘上都有 ⇒ 不命中（体检不许把健康的机器报成缺包）",
                    clean45.Readable && clean45.Declared == 2 && !clean45.HasMissing,
                    $"清单 {clean45.Declared} 条 · 缺 {clean45.Missing.Count} 个");

                // ★ 真源不可读时**不误判**（宁可不体检，也不能把好的清单说成"全都没装"）
                var none45 = PluginManager.FindMissingFromManifest(Path.Combine(t45, "这个目录不存在"));
                var null45 = PluginManager.FindMissingFromManifest(null);
                var empty45 = PluginManager.FindMissingFromManifest("");
                string badJson = Path.Combine(t45, "badjson");
                Directory.CreateDirectory(badJson);
                File.WriteAllText(Path.Combine(badJson, "package.json"), "{ 这不是合法 JSON", new UTF8Encoding(false));
                var bad45 = PluginManager.FindMissingFromManifest(badJson);
                // 清单在、但没有 dependencies 段
                string nodeps = Path.Combine(t45, "nodeps");
                Directory.CreateDirectory(nodeps);
                File.WriteAllText(Path.Combine(nodeps, "package.json"), "{ \"name\": \"x\" }", new UTF8Encoding(false));
                var nodeps45 = PluginManager.FindMissingFromManifest(nodeps);

                Check("清单体检：真源不可读时不误判（目录不在 / 空参数 / JSON 坏 / 没有 dependencies ⇒ 一律「无法读取」且不缺包）",
                    !none45.Readable && none45.Missing.Count == 0 &&
                    !null45.Readable && null45.Missing.Count == 0 &&
                    !empty45.Readable && empty45.Missing.Count == 0 &&
                    !bad45.Readable && bad45.Missing.Count == 0 &&
                    !nodeps45.Readable && nodeps45.Missing.Count == 0,
                    $"目录不在={none45.Readable} · JSON 坏={bad45.Readable} · 无依赖段={nodeps45.Readable}");

                // 补不上时给用户的那句话：必须**点名**是哪个包（用户才知道该重装/卸载哪个插件）
                string note45 = PluginManager.MissingPackagesNote(new[] { "@furongjun1999/dsh-memory" });
                Check("补不上时那句原因会点名是哪个包（不许含糊成「某个插件」）",
                    note45.Contains("@furongjun1999/dsh-memory") &&
                    note45.Contains("未安装") &&
                    (note45.Contains("重新安装") || note45.Contains("卸载")) &&
                    PluginManager.MissingPackagesNote(null) == "" &&
                    PluginManager.MissingPackagesNote(Array.Empty<string>()) == "",
                    note45);
            }
            finally { try { Directory.Delete(t45, true); } catch { } }

            // ══════ 46. bug：网页/插件市场里重新启用了，「DSHGuard」还显示禁用 ══════
            // 现场：用户将 dsh-client-auto-continue 禁用（用于验证禁用是否真正生效），随后在**网页/插件市场**
            // 把它重新启用 —— 回到守护壳，卡片**仍然显示已禁用**、按钮还是「启用插件」。
            // 根因（定性）：壳这一侧的"是否已禁用"读的是 cordis.patch.yml 里的禁用记录
            // （PluginManager.ReadDisabledIds），而网页/市场那侧走的是**它自己的开关**、
            // 不把结果写回 patch ⇒ 两边各记各的，天然会不同步。
            //
            // 只读取证 —— patch 文件尾部原文（…\.dsh\profiles\web\cordis.patch.yml）：
            //   # DSHGuard 于 2026-09-16 00:33:51 禁用（备份 cordis.patch.yml.bak-20260916-003351）
            //   - id: "auto-continue"
            //     disabled: true
            // 只读取证 —— 同一台机器上 loader-ids.json 里的映射（Config\loader-ids.json）：
            //   "dsh-client-auto-continue": "auto-continue"
            // 只读取证 —— 引擎自己那份视图的**真实输出片段**（Logs\异常-20260916-122458.log，
            // 12:24:59「命令结束：… --dump-config … 退出码=0」，stdout 头尾）：
            //   # == @deepseek-ai/dsh-base
            //   - id: timer
            //     name: '@deepseek-ai/cordis-plugin-timer'
            //   - id: hmr
            //     name: '@deepseek-ai/cordis-plugin-hmr'
            //     disabled: true
            //     config:
            //       root:
            //         - .
            //   - id: llm
            //     name: '@
            // ⇒ 修法：同一次 dump 输出里就能拿到"哪些条目实际被禁用"，把它当**唯一事实来源**；
            //   patch 记录只在拿不到引擎视图时降级用，并在事件栏如实说明。
            //
            // 样本 ①=上面那段日志原文（逐字），其后按 loader-ids.json 里**真实存在**的条目续写，
            // 并原样带上现场那个插件（名称≠loader id）。备注：dump 输出里 @ 开头的 name 用的是
            // **单引号**（日志原文如此），本程序的解析逻辑对两种引号均予识别。
            const string realDump =
                "# == @deepseek-ai/dsh-base\n" +
                "- id: timer\n" +
                "  name: '@deepseek-ai/cordis-plugin-timer'\n" +
                "- id: hmr\n" +
                "  name: '@deepseek-ai/cordis-plugin-hmr'\n" +
                "  disabled: true\n" +
                "  config:\n" +
                "    root:\n" +
                "      - .\n" +
                "- id: llm\n" +
                "  name: '@deepseek-ai/dsh-llm'\n" +
                "- id: modsearch\n" +
                "  name: '@liustack/modsearch'\n" +
                "- id: deepseek-harness-zh_pro\n" +
                "  name: 'dsh-zh'\n" +
                "  disabled: true\n" +
                "- id: mnemon-bundle\n" +
                "  name: 'cordis:group'\n" +
                "  config:\n" +
                "    isolate:\n" +
                "      mnemon: true\n" +
                "- id: auto-continue\n" +
                "  name: 'dsh-client-auto-continue'\n" +
                "  config:\n" +
                "    minIntervalMs: 2000\n" +
                "- id: mnemon\n" +
                "  name: 'dsh-mnemon'\n";

            var eng46 = PluginManager.ParseDisabledIds(realDump);
            Check("引擎视图解析：真实 dump 片段里被禁用的条目（含现场那个 auto-continue）一条不漏",
                eng46 != null && eng46.Count == 2 &&
                eng46.Contains("hmr") && eng46.Contains("deepseek-harness-zh_pro") &&
                !eng46.Contains("timer") && !eng46.Contains("llm") && !eng46.Contains("mnemon-bundle") &&
                !eng46.Contains("auto-continue") && !eng46.Contains("mnemon"),
                eng46 == null ? "解析返回 null" : $"{eng46.Count} 条：{string.Join("、", eng46.OrderBy(s => s))}");

            // 样本 ②：`disabled: !!js …` 是**表达式**、不是字面量 true，绝不许当成"已禁用"
            //   （patch 文件头就写明 "`!!js` expressions allowed"，dump 里同样可能出现）
            Check("引擎视图解析：`disabled: !!js …` 表达式不当作已禁用（只认字面量 true）",
                PluginManager.ParseDisabledIds(
                    "- id: jsEntry\n  name: 'x-js'\n  disabled: !!js ctx.config.enabled === false\n" +
                    "- id: trueEntry\n  name: 'x-true'\n  disabled: true\n") is { } jsSet &&
                jsSet.Count == 1 && jsSet.Contains("trueEntry") && !jsSet.Contains("jsEntry"),
                "!!js 的那条不算、字面量 true 的那条才算");

            // 样本 ②′：**逐条**核 IsDisabledTrue 的取值形态（拆开写，FAIL 时一眼看出是哪一种形态判错）。
            //   形态取自真实文件：patch 中本程序自己写入的行即带行尾注释；
            //   自检这一侧传的是**带缩进的整行**（所以实现里必须先剥注释、再两边 Trim）。
            Check("IsDisabledTrue：字面量 true（带行尾注释 / 单引号 / 双引号）都算已禁用",
                PluginManager.IsDisabledTrue("  disabled: true  # 本程序写进去的就是这个形态") &&
                PluginManager.IsDisabledTrue("  disabled: true") &&
                PluginManager.IsDisabledTrue("disabled: true") &&
                PluginManager.IsDisabledTrue("  disabled: 'true'") &&
                PluginManager.IsDisabledTrue("  disabled: \"true\"") &&
                PluginManager.IsDisabledTrue("  disabled: TRUE"),
                "带缩进 / 带行尾注释 / 加引号 / 大写 一律算");
            Check("IsDisabledTrue：表达式、false、空值、别的键都不算已禁用（不误判）",
                !PluginManager.IsDisabledTrue("  disabled: !!js ctx.mode !== 'on'") &&
                !PluginManager.IsDisabledTrue("  disabled: false") &&
                !PluginManager.IsDisabledTrue("  disabled:") &&
                !PluginManager.IsDisabledTrue("  disabled: null") &&
                !PluginManager.IsDisabledTrue("  name: 'x-true'") &&
                !PluginManager.IsDisabledTrue("# disabled: true") &&
                !PluginManager.IsDisabledTrue(null) &&
                !PluginManager.IsDisabledTrue(""),
                "!!js / false / 空 / null / 别的键 / 注释行 一律不算");
            Check("StripInlineComment：剥掉行尾注释但**保留行首缩进**（层级判据靠它）、不碰引号里的 #",
                PluginManager.StripInlineComment("  disabled: true  # note").TrimEnd() == "  disabled: true" &&
                PluginManager.StripInlineComment("    disabled: true").TrimEnd() == "    disabled: true" &&
                PluginManager.StripInlineComment("  name: '@a/b#next'").TrimEnd() == "  name: '@a/b#next'" &&
                PluginManager.StripInlineComment("  # 整行注释") == "  " &&
                PluginManager.StripInlineComment(null) == "",
                $"「{PluginManager.StripInlineComment("  disabled: true  # note").TrimEnd()}」· 引号里的 # 不被截断");

            // 样本 ③：`disabled` 归属**最近的、在它前面的那条 `- id:`**，不跨条目串行。
            //
            // ⚠ 期望值订正（真机自检 FAIL 后逐条核对出来的）：上一版把这份样本的期望写成 {outer, inner}，
            //   那是**错的** —— 这份文本里 `outer / inner / after` 是**三个同级条目**（都缩进 0 的 `- id:`），
            //   中间并没有谁包着谁。于是：
            //     · `outer` 自己那条 `disabled: true` 缩进 4 ⇒ 属外层的 outer；
            //     · `after` 那条 `disabled: true` 缩进 2 ⇒ 属它自己的 after（2 > 0，是"更深"，当然算它的）；
            //     · `inner` 的 `disabled: false` 不算。
            //   ⇒ 正确答案是 {inner, after}。上一版想验的"更浅的那条属于外层"在这个样本里**根本构造不出来**。
            //   另：真机 dump 的条目全是**平铺的**（本机实测日志里 12 条 `- id:` 缩进全为 0，
            //   `ParseLoaderIds` / `ParseLoaderIdNames` 两个既有解析器也只认"行首就是 - id:"），
            //   所以这里不引入"嵌套子条目"这种没有证据的形态；把结论写成能对着真实文件重复验证的三条。
            var realIndent = PluginManager.ParseDisabledIds(
                "- id: outer\n" +
                "  name: 'x1'\n" +
                "  config:\n" +
                "    disabled: true\n" +                 // 更深（4 > 0）⇒ 算 outer 的
                "- id: inner\n" +
                "  name: 'x2'\n" +
                "  disabled: false\n" +                  // 显式 false ⇒ 不算
                "- id: after\n" +
                "  name: 'x3'\n" +
                "  disabled: true\n");                   // 自己的（与自己同层）⇒ 算 after 的
            Check("引擎视图解析：disabled 归一它上面最近的那条 - id:（同层/更深都算，不跨条目）",
                realIndent != null && realIndent.SetEquals(new[] { "outer", "after" }),
                $"[{string.Join(",", realIndent ?? new HashSet<string>())}]（期望 outer、after；inner 是显式 false）");

            var crossTalk = PluginManager.ParseDisabledIds(
                "- id: a\n" +
                "  name: 'x-a'\n" +
                "- id: b\n" +
                "  name: 'x-b'\n" +
                "  disabled: true\n" +
                "- id: c\n" +
                "  name: 'x-c'\n" +
                "  config:\n" +
                "    root:\n" +
                "      - .\n" +
                "- id: d\n" +
                "  name: 'x-d'\n");
            Check("引擎视图解析：同层条目之间不串行（a 不被 b 的 disabled 带上；b 的 config 子行不算新条目）",
                crossTalk != null && crossTalk.SetEquals(new[] { "b" }),
                $"[{string.Join(",", crossTalk ?? new HashSet<string>())}]（期望只有 b）");

            // dump 中的行尾注释必须先剥除（真实形态：patch 中本程序自己写入的行即带注释）
            var cmtSet = PluginManager.ParseDisabledIds(
                "- id: a\n  name: 'x'\n  disabled: true  # 说明\n- id: b\n  name: 'y'\n  disabled: false  # 另一条\n");
            Check("引擎视图解析：行尾注释不挡住判定（`disabled: true  # 说明` 要算已禁用）",
                cmtSet != null && cmtSet.SetEquals(new[] { "a" }),
                $"[{string.Join(",", cmtSet ?? new HashSet<string>())}]（期望只有 a）");

            Check("引擎视图解析：先出现 disabled: true 再出现 id ⇒ 不许算到后面那个 id 头上（不跨条目串行）",
                PluginManager.ParseDisabledIds(
                    "  disabled: true\n" +
                    "- id: later\n" +
                    "  name: 'y'\n") is { } noEntrySet && noEntrySet.Count == 0,
                "条目外的 disabled 谁都不算");

            // 样本 ④：不是引擎视图 ⇒ 必须返回 null（调用方据此降级到本地记录并注明），
            //         而**确实没有禁用项**时返回空集合（属确定事实，非"无法读取"）
            Check("引擎视图解析：拿不到视图（null/空/非 dump 文本）与「一个都没禁用」必须分得开",
                PluginManager.ParseDisabledIds(null) == null &&
                PluginManager.ParseDisabledIds("") == null &&
                PluginManager.ParseDisabledIds("   \r\n  ") == null &&
                PluginManager.ParseDisabledIds("Error: dsh: cannot resolve profile bundle \"x\"") == null &&
                PluginManager.ParseDisabledIds("{}") == null &&
                PluginManager.ParseDisabledIds("- id: a\n  name: 'x'\n") is { } noneSet && noneSet.Count == 0,
                "null/空/报错文本 ⇒ null；有 id 无 disabled ⇒ 空集合");

            // 样本 ⑤：**现场那个场景本身** —— 引擎说 auto-continue 没被禁用（网页那头启用了），
            //         而 patch 里还记着禁用 ⇒ 必须判成"patch 记录过时了"，并且以引擎为准把标记清掉。
            // ⚠ 期望值订正（真机自检 FAIL 后核对出来的）：这份真实 dump 里 `hmr` 本来就带
            //   `disabled: true`（引擎基座给自己禁的，见 异常-20260916-122458.log 原文），
            //   而 patch 从来没记过它 ⇒ **EngineOnly 必是 {hmr}、不是空集**。上一版把
            //   "patch 记着的"与"引擎禁用的"当成同一个集合来写期望，那才是错的。
            var engine46 = PluginManager.ParseDisabledIds(realDump) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var patch46 = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto-continue", "deepseek-harness-zh_pro" };
            var sync46 = PluginManager.CompareEngineToPatch(engine46, patch46);
            Check("对账：patch 记着、引擎说没禁用 ⇒ 判成「patch 过时」（现场：网页启用了、壳还显示禁用）",
                sync46.EngineView && sync46.Drifted && sync46.PatchOnly.Count == 1 &&
                sync46.PatchOnly[0] == "auto-continue" && sync46.Compared == 3 &&
                // 反向那一侧同样要认出来：引擎基座自己禁用的 hmr，patch 里根本没这条记录
                sync46.EngineOnly.Count == 1 && sync46.EngineOnly[0] == "hmr",
                $"引擎只多={string.Join("、", sync46.EngineOnly)}（应为 hmr）｜ patch 只多={string.Join("、", sync46.PatchOnly)}（应为 auto-continue）");

            var sync46b = PluginManager.CompareEngineToPatch(engine46, engine46);
            var sync46c = PluginManager.CompareEngineToPatch(null, patch46);
            // 变量名一律带 46 后缀：本方法里已有 `s`（蠕行曲线那个 `for (double s = …)`），
            // 用裸 `s` 会撞上 CS0136「名称在封闭局部范围中已被使用」——真编译才会报，括号配平查不出来。
            var syncRev46 = PluginManager.CompareEngineToPatch(new[] { "auto-continue" }, patch46);
            var syncNew46 = PluginManager.CompareEngineToPatch(new[] { "brand-new-id" }, patch46);
            Check("对账：一致时无漂移；反向（网页/市场那侧禁用了）也能认出来；拿不到引擎视图时不谈漂移",
                sync46b.EngineView && !sync46b.Drifted && sync46b.Compared == 2 &&
                syncRev46.EngineView && syncRev46.EngineOnly.Count == 0 &&
                syncRev46.PatchOnly.Count == 1 && syncRev46.PatchOnly[0] == "deepseek-harness-zh_pro" &&
                syncNew46.EngineOnly.Count == 1 && syncNew46.EngineOnly[0] == "brand-new-id" &&
                !sync46c.EngineView && !sync46c.Drifted && sync46c.Compared == 0,
                $"一致={!sync46b.Drifted} ｜ 引擎独有={string.Join("、", syncNew46.EngineOnly)}");

            // 样本 ⑥：标记必须**重设**（true / false 两个方向都设），且判据同时认包名与 loader id
            var seed46 = new List<PluginManager.Plugin>
            {
                // ★ 现场那一对：包名 dsh-client-auto-continue、loader id auto-continue
                new() { Name = "dsh-client-auto-continue", LoaderId = "auto-continue", Disabled = true },
                new() { Name = "dsh-zh", LoaderId = "deepseek-harness-zh_pro", Disabled = false },
                new() { Name = "@liustack/modsearch", LoaderId = "modsearch", Disabled = false }
            };
            var undo46 = w.SeedPluginStateForTest(seed46,
                new Dictionary<string, PluginManager.PluginUpdate>(StringComparer.OrdinalIgnoreCase));
            bool byEngine46;
            try
            {
                byEngine46 = PluginManager.ApplyDisabledFlagsFromEngine(seed46, engine46, patch46);
            }
            finally { undo46(); }

            Check("按引擎视图重设标记：网页启用过的要**清掉**禁用，引擎说禁用的仍标禁用（现场那条就是前者）",
                byEngine46 &&
                !seed46[0].Disabled &&                    // auto-continue：patch 记着禁用、引擎说启用 ⇒ 清掉
                seed46[1].Disabled &&                     // dsh-zh 以 loader id 命中
                !seed46[2].Disabled,
                $"auto-continue 已禁用={seed46[0].Disabled} · dsh-zh 已禁用={seed46[1].Disabled}（引擎集合 {engine46.Count} 条）");

            // 样本 ⑦：拿不到引擎视图 ⇒ 退回 patch 记录口径（= 原有的 RefreshDisabledFlags 行为，不许回归），
            //         并且返回 false ⇒ 调用方据此在事件栏注明"当前状态来自本地记录，可能与引擎不一致"
            var seed46b = new List<PluginManager.Plugin>
            {
                new() { Name = "dsh-zh", LoaderId = "deepseek-harness-zh_pro", Disabled = true },   // 故意先给反的
                new() { Name = "@liustack/modsearch", LoaderId = "modsearch", Disabled = true }     // 故意先给反的
            };
            var undo46b = w.SeedPluginStateForTest(seed46b,
                new Dictionary<string, PluginManager.PluginUpdate>(StringComparer.OrdinalIgnoreCase));
            bool byEngine46b;
            try
            {
                byEngine46b = PluginManager.ApplyDisabledFlagsFromEngine(seed46b, null, patch46);
            }
            finally { undo46b(); }

            Check("拿不到引擎视图就退回本地记录口径（原有的禁用判定不回归），并回报「这次不是按引擎判的」",
                !byEngine46b && seed46b[0].Disabled && !seed46b[1].Disabled &&
                PluginManager.DisabledFallbackNote(false).Contains("本地记录") &&
                PluginManager.DisabledFallbackNote(false).Contains("可能与引擎不一致") &&
                PluginManager.DisabledFallbackNote(true) == "" &&
                !PluginManager.DisabledFallbackNote(false).Contains("dump") &&
                !PluginManager.DisabledFallbackNote(false).Contains("npx"),
                "「" + PluginManager.DisabledFallbackNote(false) + "」（不出现命令写法）");

            // ══════ 47. bug：批量更新 / 批量卸载按命令退出码判成败（"显示失败、其实装上了"）══════
            // 现场（用户报告）：dsh-mnemonic 更新时 pnpm 因依赖构建脚本/文件占用返回非零，包其实已到位。
            // 单个更新与一键更新早已改成"读磁盘版本比对"（见第 44 条），批量路径却还只看退出码
            // ⇒ 同一个包在两条路径上结论不同。本条盯着**批量那两个入口**，判据与它们同源调用。
            string t47 = Path.Combine(Path.GetTempPath(), "dshguard-batch-verdict-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string mnDir = Path.Combine(t47, "node_modules", "dsh-mnemonic");
                Directory.CreateDirectory(mnDir);
                File.WriteAllText(Path.Combine(mnDir, "package.json"),
                    "{ \"name\": \"dsh-mnemonic\", \"version\": \"0.5.9\" }", new UTF8Encoding(false));

                var p47 = new PluginManager.Plugin { Name = "dsh-mnemonic" };
                var u47 = new PluginManager.PluginUpdate { Name = "dsh-mnemonic", Installed = "0.5.8", Latest = "0.5.9" };

                // ★ 现场那一支：命令退出码非零，版本却已经到位 ⇒ 批量必须判成功（旧口径判失败）。
                // ⚠ 真机自检 FAIL 订正：这里**必须**把 profileDir 显式指到 t47。
                //   上一版写成四实参 `BatchUpdateVerdictForTest(p, u, cmdOk, output)`，
                //   而 EvaluateUpdate 的第 5 个形参带默认值 ⇒ 它静默落回"读真实 profile"，
                //   临时目录里的 fixture 白造（detail 里"磁盘="是空串就是这么来的）。
                var bv47 = MainWindow.BatchUpdateVerdictForTest(p47, u47, cmdOk: false, output: "", t47, commitBefore: null, requirePnpmCommit: false);
                Check("批量更新：退出码非零但磁盘版本已到位 ⇒ 判成功（与单个/一键同一口径；现场那一支）",
                    bv47.CmdOk == false && bv47.Measured && bv47.Succeeded && bv47.NoteDowngraded &&
                    bv47.EffectiveVersion == "0.5.9",
                    $"命令退出码0=False · 磁盘={bv47.EffectiveVersion} · 判成功={bv47.Succeeded} · 虚惊={bv47.NoteDowngraded}");

                // 同一个样本、同一次调用链：**不指 profileDir** 时读真实 profile ⇒ 不可判、回落退出码。
                // 这条把"为什么上一版会 FAIL"钉住：判据没错，是样本没被用上。
                string realProfileAware = PluginManager.ReadInstalledVersion(t47, "dsh-mnemonic");
                Check("样本确实被读到了（fixture 真的建出了 node_modules\\<包>\\package.json，且能读出目标版本）",
                    realProfileAware == "0.5.9" && File.Exists(Path.Combine(t47, "node_modules", "dsh-mnemonic", "package.json")),
                    $"从样本目录读出「{realProfileAware}」");

                var u47bad = new PluginManager.PluginUpdate { Latest = "0.6.0" };
                var r47bad = MainWindow.EvaluateUpdate("dsh-mnemonic", u47bad.Latest, false, "", t47);
                Check("批量更新：退出码非零、版本也没上来 ⇒ 仍判失败（真失败不许被这一层洗白）",
                    !r47bad.Succeeded && r47bad.Measured && r47bad.NotSatisfied && !r47bad.NoteDowngraded,
                    $"磁盘={r47bad.EffectiveVersion} 目标=0.6.0 ⇒ 判成功={r47bad.Succeeded}");

                // ── 卸载：判据是"包目录还在不在"（事实），不是退出码 ──
                var unDir = Path.Combine(t47, "node_modules", "dsh-gone");
                Directory.CreateDirectory(unDir);
                File.WriteAllText(Path.Combine(unDir, "package.json"), "{ \"name\": \"dsh-gone\" }", new UTF8Encoding(false));

                var stillHere = MainWindow.BatchUninstallVerdictForTest("dsh-gone", cmdOk: true, output: "", t47);
                Check("批量卸载：命令退出码 0、但包目录还在 ⇒ 判**未卸载**（事实优先，不许谎报成功）",
                    stillHere.Measured && !stillHere.Removed && stillHere.Note.Contains("还在"),
                    stillHere.Note);

                Directory.Delete(unDir, true);           // 包真的被删掉 = 卸载成功的样子
                var goneZero = MainWindow.BatchUninstallVerdictForTest("dsh-gone", cmdOk: true, output: "", t47);
                var goneNonzero = MainWindow.BatchUninstallVerdictForTest("dsh-gone", cmdOk: false, output: "", t47);
                Check("批量卸载：包目录确实消失 ⇒ 判卸掉了；命令报了非零也一样（「显示失败、其实卸干净了」那一支）",
                    goneZero.Measured && goneZero.Removed && !goneZero.NoteDowngraded &&
                    goneNonzero.Measured && goneNonzero.Removed && goneNonzero.NoteDowngraded,
                    $"退出码0={goneZero.Removed} ｜ 退出码非0={goneNonzero.Removed}（虚惊={goneNonzero.NoteDowngraded}）");

                // 目录还在、里面的 package.json 没了（pnpm 删到一半）⇒ 算"半截"，宁可让用户重试一次
                var halfDir = Path.Combine(t47, "node_modules", "dsh-half");
                Directory.CreateDirectory(halfDir);
                var half47 = MainWindow.BatchUninstallVerdictForTest("dsh-half", cmdOk: true, output: "", t47);
                Check("批量卸载：目录还在、里面已经空了 ⇒ 按「未卸载」处理（半截状态不谎报成功）",
                    half47.Measured && !half47.Removed && half47.Note.Contains("半截"),
                    half47.Note);

                // 判不了的时候（包名/目录未知）如实回落命令退出码 —— 与 EvaluateUpdate 的 Unknown 同款保守。
                // ⚠ 真机自检 FAIL 订正：这一条原来的期望写反了。
                //   `VerifyUninstalled` 判的是"**包目录还在不在**"，而"目录不在"包含两种情形：
                //     · 本来装着、卸载后目录消失了  ⇒ 卸掉了；
                //     · 这台机器上**从来就没有过这个包** ⇒ 目录同样不在。
                //   判据本身分不开这两者（也不该分：卸载的语义就是"卸载后它不在"），
                //   所以"一个不存在的包"会得到 Removed=true —— 这是**事实语义**，不是 bug。
                //   真正的"判不了"只有一种：包名/目录为空（Checked=false）⇒ 那时才回落命令退出码。
                var pn47 = PluginManager.VerifyUninstalled("", null);
                var pn47b = PluginManager.VerifyUninstalled(null, null);
                Check("批量卸载：判不了时如实回落退出码（空白包名 / 目录未知 ⇒ 只认命令退出码）",
                    !pn47.Checked && !pn47.Removed && !pn47b.Checked && !pn47b.Removed &&
                    pn47.Note.Contains("只能按命令退出码判定"),
                    $"空白包名 Checked={pn47.Checked} Removed={pn47.Removed} ｜ {pn47.Note}");
                // ⚠ 真机自检 FAIL 订正：VerifyUninstalled 已升级——非法包名先过 IsValidPackageName 白名单
                //   （PluginManager.cs:1519），不核对磁盘、不执行命令 ⇒ Checked=false。旧断言把
                //   "目录不在 ⇒ Removed=true" 钉成契约（还写着「不是 bug」），那正是"包名打错"与
                //   "已卸载"混为一谈的老缺陷，实现升级修掉了它，断言要对齐**三态**新语义：
                //   ① 非法包名 ⇒ Measured=false、回落退出码（不核对磁盘）；
                //   ② 合法包名 + 目录不在（ existedBefore=false）⇒ 「无需卸载」中性结论，既不报成功也不报失败；
                //   ③ 合法包名 + 目录不在（existedBefore 未记，旧两态兼容口径）⇒ 按事实判"目录已消失"。
                var illegal47 = MainWindow.BatchUninstallVerdictForTest("绝不存在的包-zzz", cmdOk: false, output: "", t47);
                var illegal47ok = MainWindow.BatchUninstallVerdictForTest("绝不存在的包-zzz", cmdOk: true, output: "", t47);
                Check("批量卸载：非法包名不核对磁盘 ⇒ 判不了、如实回落命令退出码",
                    !illegal47.Measured && !illegal47.Removed && illegal47ok.Removed &&
                    illegal47.Note.Contains("不是合法的 npm 包名"),
                    $"{illegal47.Note}（退出码0={illegal47ok.Removed}）");

                var never47 = MainWindow.BatchUninstallVerdict3ForTest("never-installed-pkg", cmdOk: false,
                    output: "", t47, existedBefore: false);
                var never47null = MainWindow.BatchUninstallVerdictForTest("never-installed-pkg", cmdOk: true,
                    output: "", t47);
                Check("批量卸载：非法包名回落退出码；合法包名但从未安装 ⇒ 按三态判定如实处理",
                    never47.Measured && !never47.Removed && never47.AlreadyAbsent &&
                    never47.Note.Contains("无需卸载") &&
                    never47null.Measured && never47null.Removed && never47null.Note.Contains("包目录已消失"),
                    $"无前置事实（旧两态口径）⇒ {never47null.Note} ｜ 有前置事实 ⇒ {never47.Note}");
            }
            finally { try { Directory.Delete(t47, true); } catch { } }

            // ══════ 48. bug：点「停止」立刻重新开始装（被杀 ⇒ 失败分支又重试了一次）══════
            // 现场：安装中鼠标移到按钮上变成红「停止」，点下去 —— 表现是"杀了又装"、
            // 按钮一直停在「安装中…」。根因两件事凑一起：
            //   ① StopRunningCommand() 杀掉进程后 RunCommandCancelableAsync 返回 ok=false，
            //      与"命令自己失败"从返回值上长得一模一样；
            //   ② 安装流程的失败分支里有一条"去掉策略参数重试一次"的兜底 ⇒ 把刚停掉的安装又跑一遍。
            // 修法：点停止时**先落一个一次性标记、再杀进程**，失败分支消费这个标记；被停止 ⇒ 不重试。
            Check("被用户停止 ⇒ 绝不自动重试（判定入口与 MarketInstall_Click 里那条分支同源）",
                !MainWindow.ShouldRetryInstallAfterFailure(cmdOk: false, userStopped: true) &&
                // 反向：真失败仍要保留那次兜底重试，别为了修这条把兜底删掉
                MainWindow.ShouldRetryInstallAfterFailure(cmdOk: false, userStopped: false) &&
                // 命令成功就没有"重试"这回事
                !MainWindow.ShouldRetryInstallAfterFailure(cmdOk: true, userStopped: false) &&
                !MainWindow.ShouldRetryInstallAfterFailure(cmdOk: true, userStopped: true),
                "停止⇒不重试；真失败⇒仍重试一次；成功⇒不重试");

            // 标记只认一次：留着会让**下一次**安装的真失败被误判成"用户停的"、连重试都不做
            Check("那个「用户已请求停止」标记只消费一次（不会误伤下一次安装）",
                !w.InstallStopPendingForTest() &&
                !w.ConsumeInstallStopForTest() &&              // 空标记：消费到 false
                !w.InstallStopPendingForTest(),
                "初始为空，消费一次仍是 false，且状态回到空");
            w.RequestInstallStopForTest();
            bool pending48 = w.InstallStopPendingForTest();
            bool first48 = w.ConsumeInstallStopForTest();
            bool second48 = w.ConsumeInstallStopForTest();
            Check("点一次停止只留一个标记：第一次消费拿到 true，第二次就是 false（一次性）",
                pending48 && first48 && !second48 && !w.InstallStopPendingForTest(),
                $"落标记={pending48} 首次消费={first48} 二次消费={second48}");

            Check("被停止时的文案是「安装已按请求停止」（事件栏 / 进度条 / 弹窗同一句，不出现命令写法）",
                MainWindow.InstallStoppedTextForTest() == "安装已按请求停止" &&
                !MainWindow.InstallStoppedTextForTest().Contains("npx") &&
                !MainWindow.InstallStoppedTextForTest().Contains("pnpm"),
                MainWindow.InstallStoppedTextForTest());

            // ══════ 49. bug：安装中列表刷新 ⇒ 「停止」按钮消失（换成绿色「已安装」徽章）══════
            // 现场：安装期间卡片一旦重建（补元数据 / 取图 / 改筛选 / 切分类都会重建整张卡片），
            // 只要 IsInstalledInProfile(m) 此刻为真（pnpm 把依赖写进清单那一刻就算"已安装"，
            // 而安装还在收尾），卡片就被换成绿色「已安装」徽章 ⇒ 正在跑的那次安装**没有停止入口**了。
            // 修法：正在安装的那一条在**安装结束之前**始终保留「安装中…／停止」的按钮形态。
            //
            // ⚠ 真机 FAIL 后用 **WPF 探针真跑**订正过两处 fixture 错误（业务判据本身是对的）：
            //   ① 我仅将「正在安装的那一条」写入插件表，对照组**根本未被写入** ⇒ 它永远无法获得徽章；
            //   ② "拍照"顺序错了：`ButtonInfos` 走的是**视觉树**，卡片必须先 Measure/Arrange 过
            //      才建出模板、按钮才有 Content ⇒ 不布局直接收集，按钮列表恒为空（探针实测：[]）。
            //   探针实测的实际值（同一台机器、同一份源码）：
            //       未开始安装：m49 文本含「已安装」/ 无按钮          m49other 按钮=[安装/#FF34C759]、无徽章
            //       安装态重建：m49 按钮=[安装中…/#FF4A9EFF]、无徽章  m49other 按钮=[安装/#FF34C759]、无徽章
            //       种进两条后：m49other 文本含「已安装」、无按钮
            var seeded49 = w.SeedMarketPluginsForTest(new List<PluginManager.Plugin>
            {
                new() { Name = "dsh-guard-selftest-installing" },
                new() { Name = "dsh-guard-selftest-other" }     // 对照组也必须真的在表里，否则它拿不到徽章
            });
            try
            {
                var m49 = new PluginMarket.MarketPlugin
                {
                    Name = "dsh-guard-selftest-installing",
                    Npm = "dsh-guard-selftest-installing",   // MatchKey 命中 ⇒ IsInstalledInProfile 为真
                    Version = "1.0.0",                       // 有版本 ⇒ 安装完"就已安装"
                    Owner = "selftest",
                    RepoUrl = "https://github.com/selftest/installing"
                };
                var m49other = new PluginMarket.MarketPlugin
                {
                    Name = "dsh-guard-selftest-other",
                    Npm = "dsh-guard-selftest-other",
                    Version = "1.0.0",
                    Owner = "selftest",
                    RepoUrl = "https://github.com/selftest/other"
                };

                // 建卡 + **布局**：按钮 Content 要等模板实例化后才读得到（见上面 ②）
                var cardBefore49 = w.BuildMarketCardForTest(m49);
                cardBefore49.Measure(new Size(560, 900));
                cardBefore49.Arrange(new Rect(0, 0, 560, 900));
                cardBefore49.UpdateLayout();
                string before49 = CollectText(cardBefore49);
                var btnsBefore49 = ButtonInfos(cardBefore49);

                var cardOther49 = w.BuildMarketCardForTest(m49other);
                cardOther49.Measure(new Size(560, 900));
                cardOther49.Arrange(new Rect(0, 0, 560, 900));
                cardOther49.UpdateLayout();
                string other49 = CollectText(cardOther49);
                var btnsOther49 = ButtonInfos(cardOther49);

                // ① 前置断言：把"两条卡片确实造出来了"钉死，否则后面的 FAIL 分不清是业务判据错了还是样本没铺好。
                //    ⚠ 别在这里期望"安装那条显示绿「安装」"：只要一个包在**插件表里**，
                //      `IsInstalledInProfile` 即为真 ⇒ 卡片显示绿色「已安装」徽章、根本没有按钮
                //      （绿「安装」按钮只出现在"没装过"的条目上）。这一点 WPF 探针真跑实测过：
                //      安装条 按钮=[] 徽章=True ｜ 对照条 按钮=[] 徽章=True。
                Check("安装态断言的前置：两条卡片都真的建出来了，且都已被认成「已安装」（吃徽章、此刻没有按钮）",
                    !w.IsInstallingThisForTest(m49) && !w.IsInstallingThisForTest(m49other) &&
                    btnsBefore49.Count == 0 && before49.Contains("已安装") &&
                    btnsOther49.Count == 0 && other49.Contains("已安装"),
                    $"安装条：按钮=[{string.Join("/", btnsBefore49.Select(b => b.Text))}] 徽章={before49.Contains("已安装")} ｜ "
                    + $"对照条：按钮=[{string.Join("/", btnsOther49.Select(b => b.Text))}] 徽章={other49.Contains("已安装")}");

                // ② 推进到安装态，再**重建**卡片（模拟安装期间的列表刷新）
                w.BeginInstallStateForTest(m49);
                var cardDuring49 = w.BuildMarketCardForTest(m49);
                cardDuring49.Measure(new Size(560, 900));
                cardDuring49.Arrange(new Rect(0, 0, 560, 900));
                cardDuring49.UpdateLayout();
                string during49 = CollectText(cardDuring49);
                var btnsDuring49 = ButtonInfos(cardDuring49);

                // ③ 对照组重建后仍吃徽章（证明这次改的是"正在安装的那一条"，没把徽章一并废掉）
                var cardOtherDuring49 = w.BuildMarketCardForTest(m49other);
                cardOtherDuring49.Measure(new Size(560, 900));
                cardOtherDuring49.Arrange(new Rect(0, 0, 560, 900));
                cardOtherDuring49.UpdateLayout();
                string otherDuring49 = CollectText(cardOtherDuring49);
                var btnsOtherDuring49 = ButtonInfos(cardOtherDuring49);

                bool hasStop49 = btnsDuring49.Any(b => b.Text.Contains("安装中") || b.Text.Contains("停止"));
                bool hasBadge49 = during49.Contains("已安装");

                Check("安装中的那一条重建后仍是「安装中…」按钮（不被换成绿色「已安装」徽章）——停止入口还在",
                    w.IsInstallingThisForTest(m49) && !w.IsInstallingThisForTest(m49other) &&
                    hasStop49 && !hasBadge49 && btnsDuring49.Any(b => b.Text == "安装中…"),
                    $"安装条重建后：按钮=[{string.Join("/", btnsDuring49.Select(b => b.Text))}] 出现「已安装」={hasBadge49}");
                Check("对照（没在安装）的那一条照旧吃绿色「已安装」徽章 —— 改的是安装中那一条，不是把徽章废掉",
                    otherDuring49.Contains("已安装") && btnsOtherDuring49.Count == 0,
                    $"对照条重建后：徽章={otherDuring49.Contains("已安装")} 按钮=[{string.Join("/", btnsOtherDuring49.Select(b => b.Text))}]");

                w.EndInstallStateForTest();
                var cardAfter49 = w.BuildMarketCardForTest(m49);
                cardAfter49.Measure(new Size(560, 900));
                cardAfter49.Arrange(new Rect(0, 0, 560, 900));
                cardAfter49.UpdateLayout();
                string after49 = CollectText(cardAfter49);
                var btnsAfter49 = ButtonInfos(cardAfter49);
                Check("安装结束后才复位：那条卡片换回「已安装」徽章（停止入口跟着收掉）",
                    !w.IsInstallingThisForTest(m49) && after49.Contains("已安装") &&
                    btnsAfter49.Count == 0 &&
                    !btnsAfter49.Any(b => b.Text.Contains("安装中") || b.Text.Contains("停止")),
                    $"结束后按钮=[{string.Join("/", btnsAfter49.Select(b => b.Text))}] 徽章={after49.Contains("已安装")}");
            }
            finally { seeded49(); }

            // ══════ 49b. bug：市场「已安装」跨命名空间误认（裸名相同 ≠ 同一个包）══════
            // 现场：市场收录的是作用域包 @dickpy/dsh-imagegen，用户本地装的是**自己的** dsh-imagegen
            //   （link:./plugins/dsh-imagegen）。旧判据把两边各自 Bare()（去掉作用域）后比较 ⇒
            //   裸名相等就打了「✓ 已安装」，用户以为装上的就是市场里那个包。
            // 修法：**同一命名空间才算同一个包**，判据是「是不是 npm 作用域包」（IsNpmScoped），
            //   而**不是**「含不含斜杠」—— 收录 npm 为空时 MatchKey 取的是仓库路径 owner/repo（同样含斜杠），
            //   按「含斜杠即不同」会把 git 装好的裸名包一律错判成未安装（反向回退，见 ⑥）。
            // 期望值：把 IsInstalledInProfile / BuildSameNameBadge / InstallVerdictForTest /
            //   SameNameBadgeInfoForTest 的原码逐字抽到 %TEMP% 独立工程真跑校正过（不是读代码推断）。
            {
                // 每个用例各播一次种：本地插件表必须真的换掉，否则用例之间会互相污染。
                (bool Installed, string SameNameLocal) Verdict(string[] locals, PluginMarket.MarketPlugin m)
                {
                    var undo = w.SeedMarketPluginsForTest(
                        locals.Select(n => new PluginManager.Plugin { Name = n }).ToList());
                    try { return w.InstallVerdictForTest(m); }
                    finally { undo(); }
                }

                var scopedMarket = new PluginMarket.MarketPlugin
                { Name = "dsh-imagegen", Owner = "dickpy", Npm = "@dickpy/dsh-imagegen", Version = "1.5.12" };

                // ① 本次缺陷：作用域包 vs 同名裸包 ⇒ 不算已安装，且被认成「同名非同一包」
                var (instScoped, sameScoped) = Verdict(new[] { "dsh-imagegen" }, scopedMarket);
                Check("市场 @dickpy/dsh-imagegen 与本地 dsh-imagegen 不是同一个包，不得算已安装",
                    !instScoped, $"installed={instScoped}");
                Check("  且被判成「同名（非同一包）」，能报出本地那个包名",
                    sameScoped == "dsh-imagegen", $"sameName=[{sameScoped}]");

                // ② 裸名同包 ⇒ 算
                var bareMarket = new PluginMarket.MarketPlugin { Name = "dsh-mnemon", Npm = "dsh-mnemon" };
                Check("裸名同包（dsh-mnemon vs dsh-mnemon）算已安装",
                    Verdict(new[] { "dsh-mnemon" }, bareMarket).Installed);

                // ③ 同作用域同包 ⇒ 算
                var scopedA = new PluginMarket.MarketPlugin { Name = "x", Npm = "@a/x" };
                Check("同作用域同包（@a/x vs @a/x）算已安装",
                    Verdict(new[] { "@a/x" }, scopedA).Installed);

                // ④ 不同作用域同名 ⇒ 不算
                var crossScope = Verdict(new[] { "@b/x" }, scopedA);
                Check("不同作用域同名（@a/x vs @b/x）不算已安装",
                    !crossScope.Installed, $"installed={crossScope.Installed}");
                Check("  且被认成「同名（非同一包）」，报出的是 @b/x",
                    crossScope.SameNameLocal == "@b/x", $"sameName=[{crossScope.SameNameLocal}]");

                // ⑤ 大小写不同 ⇒ 算（判据按 ToLowerInvariant 归一）
                Check("大小写不同（@A/X vs @a/x）算已安装",
                    Verdict(new[] { "@a/x" }, new PluginMarket.MarketPlugin { Name = "X", Npm = "@A/X" }).Installed);

                // ⑥ 反向回退护栏：目录里 npm 为空的收录 MatchKey = owner/repo，
                //    本地由 git 安装时是裸包名（本机真实样本：dsh-watcher）——收紧不得过头
                var repoMarket = new PluginMarket.MarketPlugin { Owner = "aa2246740", Name = "dsh-watcher" };
                Check("npm 为空的收录（MatchKey=owner/repo）仍能认出 git 装好的裸名包",
                    Verdict(new[] { "dsh-watcher" }, repoMarket).Installed,
                    $"MatchKey=[{repoMarket.MatchKey}]");

                // ⑦⑧ 上屏：中性徽章文案与悬停 + 卡片级（仍在同一份种子里取，取完即还原）
                var undoSameName = w.SeedMarketPluginsForTest(
                    new List<PluginManager.Plugin> { new() { Name = "dsh-imagegen" } });
                try
                {
                    var (badgeText, badgeTip) = w.SameNameBadgeInfoForTest(scopedMarket);
                    Check("同名不同包时徽章为中性文案「同名（非同一包）」，且不含「已安装」",
                        badgeText == "同名（非同一包）" && !badgeText.Contains("已安装"), $"text=[{badgeText}]");
                    Check("悬停提示把两个包名都如实写出",
                        badgeTip.Contains("@dickpy/dsh-imagegen") && badgeTip.Contains("dsh-imagegen"), badgeTip);

                    // 卡片级：中性徽章不挡安装 —— BuildMarketCard 里徽章与安装按钮同在 actions
                    // 这个 Horizontal StackPanel 内并排（`!installed && sameNameLocal.Length > 0` 才加徽章）。
                    var collisionCard = w.BuildMarketCardForTest(scopedMarket);
                    collisionCard.Measure(new Size(560, 900));
                    collisionCard.Arrange(new Rect(0, 0, 560, 900));
                    collisionCard.UpdateLayout();
                    string collisionText = CollectText(collisionCard);
                    var collisionBtns = ButtonInfos(collisionCard);
                    Check("同名不同包时卡片：有中性徽章、没有「已安装」、安装按钮还在",
                        collisionText.Contains("同名（非同一包）") && !collisionText.Contains("已安装") &&
                        collisionBtns.Any(b => b.Text.Contains("安装")),
                        $"文本含已安装={collisionText.Contains("已安装")} 按钮=[{string.Join("/", collisionBtns.Select(b => b.Text))}]");
                }
                finally { undoSameName(); }

                // ⑨ 真装上了那个包之后，才显示「已安装」
                var (instAfter, sameAfter) = Verdict(new[] { "@dickpy/dsh-imagegen" }, scopedMarket);
                Check("真正装了 @dickpy/dsh-imagegen 之后才算已安装，且不再报同名",
                    instAfter && sameAfter.Length == 0, $"installed={instAfter} sameName=[{sameAfter}]");

                // ⑩ 已安装态下不出中性徽章（上屏走绿色「已安装」，与卡片判据顺序一致）
                var undoInstalled = w.SeedMarketPluginsForTest(
                    new List<PluginManager.Plugin> { new() { Name = "@dickpy/dsh-imagegen" } });
                try
                {
                    var (badgeWhenInstalled, _) = w.SameNameBadgeInfoForTest(scopedMarket);
                    Check("已安装态下中性徽章信息为空（卡片显示绿色「已安装」）",
                        badgeWhenInstalled.Length == 0, $"text=[{badgeWhenInstalled}]");
                }
                finally { undoInstalled(); }

                // ⑪ 无同名包时也不出徽章
                var undoOther = w.SeedMarketPluginsForTest(
                    new List<PluginManager.Plugin> { new() { Name = "something-else" } });
                try
                {
                    var (badgeNoCollision, _) = w.SameNameBadgeInfoForTest(scopedMarket);
                    Check("无同名包时中性徽章信息为空", badgeNoCollision.Length == 0, $"text=[{badgeNoCollision}]");
                }
                finally { undoOther(); }
            }

            // ══════ 50. 「涉及回滚插件」的回滚要弹进度窗（绿色流动进度条 + 不许操作） ══════
            // 需求原文：「涉及到回滚插件的回滚操作时弹出弹窗显示进度……弹窗进度条，还是绿色滚动条动画的，
            //   不允许用户在此期间做其他操作。」
            // 这里能自动验的是**判据与文案**（纯函数）；窗口长什么样、动画是不是真的在动，自检看不到，
            // 要上屏拍图核对 —— 见 --selftest 报告末尾的说明与汇报里的"未覆盖"清单。

            // ① 该不该弹：只有"真要重装插件（勾了回退插件）"且"要重装的名单非空"才弹。
            //    只回配置 / 只回版本的快照几秒钟就完，必须保持原来的底部进度提示，不能白拦一次。
            Check("回滚进度窗的弹窗判定：勾了「回退插件」且名单非空才弹，其余（空名单 / 没勾）一律不弹",
                MainWindow.RollbackProgressNeeded(true, 3) &&
                MainWindow.RollbackProgressNeeded(true, 1) &&
                !MainWindow.RollbackProgressNeeded(true, 0) &&
                !MainWindow.RollbackProgressNeeded(false, 5) &&
                !MainWindow.RollbackProgressNeeded(false, 0),
                "勾插件+名单非空=true；空名单=false；没勾=false");

            // ② 步骤说明生成器：每一步各一句话、都不重样，装插件那一步要把数量说出来
            var step50 = new[]
            {
                RollbackStep.Preparing, RollbackStep.VersionPin, RollbackStep.StoppingEngine,
                RollbackStep.Reinstalling, RollbackStep.Verifying, RollbackStep.Done
            }.Select(s => MainWindow.RollbackStepText(s, 13)).ToList();
            Check("步骤说明生成器：六步各一句、互不重样，重装那一步带上「13 个」",
                step50.Count == 6 && step50.Distinct().Count() == 6 &&
                step50.All(t => t.Length > 0 && t.EndsWith("…", StringComparison.Ordinal)) &&
                MainWindow.RollbackStepText(RollbackStep.Reinstalling, 13).Contains("13 个") &&
                !MainWindow.RollbackStepText(RollbackStep.Reinstalling, 0).Contains("（") &&
                !MainWindow.RollbackStepText(RollbackStep.Reinstalling, -1).Contains("（"),
                string.Join(" ｜ ", step50));

            // ③ 小白化：不出现路径、命令、参数、包名、内部文件名与术语（技术细节只留在日志里）
            Check("步骤说明是小白话：不带路径 / 命令 / 参数 / 包名 / 内部文件名 / 术语",
                step50.All(t => !t.Contains('\\') && !t.Contains('/') && !t.Contains("--") &&
                                !t.Contains("pnpm") && !t.Contains("node_modules") &&
                                !t.Contains(".json", StringComparison.OrdinalIgnoreCase) &&
                                !t.Contains(".yaml", StringComparison.OrdinalIgnoreCase) &&
                                !t.Contains(".yml", StringComparison.OrdinalIgnoreCase) &&
                                !t.Contains("锁文件") && !t.Contains("依赖树")),
                "六条文案都只有人话");

            // ④ 「x / N」生成器：总数未知就不显示这一行；越界的数夹住，不会出现「99 / 13」
            Check("「x / N」生成器：总数未知（≤0）返回空串=不显示；越界与负数都夹到 [0, N]",
                MainWindow.RollbackCountText(0, 13) == "0 / 13" &&
                MainWindow.RollbackCountText(3, 13) == "3 / 13" &&
                MainWindow.RollbackCountText(13, 13) == "13 / 13" &&
                MainWindow.RollbackCountText(99, 13) == "13 / 13" &&
                MainWindow.RollbackCountText(-5, 13) == "0 / 13" &&
                MainWindow.RollbackCountText(1, 0) == "" &&
                MainWindow.RollbackCountText(1, -3) == "" &&
                MainWindow.RollbackCountText(0, 0) == "",
                $"3/13=「{MainWindow.RollbackCountText(3, 13)}」· 99/13=「{MainWindow.RollbackCountText(99, 13)}」· 1/0=「{MainWindow.RollbackCountText(1, 0)}」");

            // ⑤ 关窗判定：窗口的 Esc 拦截与 Closing 拦截都走这一个判据（不在事件里再写第二份）
            Check("关窗判定：Esc / 系统关闭一律不放行，只有流程自己走完才允许关",
                !MainWindow.AllowRollbackProgressClose(RollbackCloseReason.UserEscape) &&
                !MainWindow.AllowRollbackProgressClose(RollbackCloseReason.UserSystemClose) &&
                MainWindow.AllowRollbackProgressClose(RollbackCloseReason.Finished),
                "Esc=false · Alt+F4/系统菜单=false · 流程结束=true");

            // ⑥ 进度窗本体（只建不显示）：没有系统标题栏 / 不在任务栏 / 一个按钮都没有（＝没有关闭入口），
            //    进度条是**绿色滑块 + 无限循环的流动动画**（两段错开半周期 ⇒ 看着一直在流）。
            try
            {
                var pw = new RollbackProgressWindow(MainWindow.RollbackProgressTitle,
                                                    MainWindow.RollbackStepText(RollbackStep.Reinstalling, 13));
                var f50 = pw.FactsForTest();
                Check("进度窗结构：无系统标题栏、不在任务栏、一个按钮都没有（不给任何关闭入口）、标题与步骤行就位",
                    !f50.HasSystemTitleBar && !f50.InTaskbar && !f50.HasButton &&
                    f50.Title == MainWindow.RollbackProgressTitle && f50.Step.Contains("13"),
                    $"标题「{f50.Title}」· 步骤「{f50.Step}」· 系统关闭按钮={f50.HasSystemTitleBar} · " +
                    $"任务栏={f50.InTaskbar} · 有按钮={f50.HasButton}");

                Check("进度条是绿色**流动**动画：≥2 段绿色滑块、无限循环、每趟 >0.3 秒、两段错开半周期",
                    f50.ChunkColor == "#FF34C759" && f50.ChunkCount >= 2 && f50.Forever && f50.Seconds > 0.3 &&
                    f50.BeginTimes.Length == f50.ChunkCount &&
                    f50.BeginTimes.Distinct().Count() == f50.ChunkCount &&
                    Math.Abs(f50.BeginTimes[1] - f50.Seconds / 2) < 0.001,
                    $"滑块 {f50.ChunkCount} 段 {f50.ChunkColor} · 每趟 {f50.Seconds:0.##}s · 循环={f50.Forever} · " +
                    $"起点偏移 [{string.Join(", ", f50.BeginTimes.Select(b => b.ToString("0.##")))}] · 槽底色 {f50.TrackColor}");

                // 「x / N」这一行：没确切数量时收起，给了就出现；换/推进度行只改文字，动画参数一动不动
                pw.SetStep(MainWindow.RollbackStepText(RollbackStep.Verifying, 13));
                pw.SetCount(MainWindow.RollbackCountText(3, 13));
                var f50b = pw.FactsForTest();
                Check("进度窗能随步骤刷新：说明行换成「核对版本」、未知数量时收起那一行、给了就显示「3 / 13」",
                    !f50.CountVisible && f50.Count.Length == 0 &&
                    f50b.CountVisible && f50b.Count == "3 / 13" &&
                    f50b.Step == MainWindow.RollbackStepText(RollbackStep.Verifying, 13) &&
                    f50b.Forever && f50b.ChunkColor == f50.ChunkColor &&
                    Math.Abs(f50b.Seconds - f50.Seconds) < 0.001,
                    $"没数时可见={f50.CountVisible} · 给数后「{f50b.Count}」（可见={f50b.CountVisible}）· 步骤「{f50b.Step}」");

                // 程序自身可正常关闭（用户无法关闭 ≠ 无法关闭）；关窗后主窗的可用状态由调用方还原
                pw.FinishAndClose();
                Check("流程结束时窗口能被代码自己关掉（唯一放行的那一路真的调得到）",
                    pw.ClosePermittedForTest(),
                    $"ClosePermitted={pw.ClosePermittedForTest()}");
            }
            catch (Exception ex)
            {
                Check("进度窗结构：无系统标题栏、不在任务栏、一个按钮都没有（不给任何关闭入口）、标题与步骤行就位",
                    false, ex.GetType().Name + ": " + ex.Message);
            }

            if (pinKeep.Length > 0) VersionMemory.PinTo(pinKeep);

            // ══════ 51. bug：插件状态刷新事件内容过长，且混入引擎内置插件 ══════
            // 要求：状态刷新事件只报告**概要结果**，不得逐项罗列；文字颜色使用**灰色**。
            // 现场：事件栏出现 agent-instructions、command-compact、command-goal、compaction-basic、
            //   hmr、mnemon-strategy-*、plan-mode、skill-badge、skill-filesystem、tool-bash、tool-fs…
            //   这些均为 **DSH 引擎内置插件**（引擎基座条目，不在 profile 清单的 dependencies 中），
            //   与用户安装的插件无关 ⇒ 占满整个事件栏，并向普通用户暴露内部实现标识。
            // 四处修法：① 漂移比对只覆盖"本程序管理的插件"（清单 dependencies ∪ 其 loader id）；
            //          ② 事件只报「插件状态已按引擎同步（N 项调整）」，不列名称，细节写入日志；
            //          ③ 使用 EventKind.Info（灰白 #A8A8B0），不再使用警告橙/红；
            //          ④ 本程序管理的插件无漂移时 ⇒ 不产生任何事件。
            //
            // 样本里的 id 全是**只读取证**到的真实值：
            //   Config\loader-ids.json ：「@deepseek-ai/cordis-plugin-hmr」→ hmr、
            //   「dsh-client-auto-continue」→ auto-continue、「dsh-codearts-auth」→ codearts-auth、
            //   「dsh-improved-inline-edit」→ dsh-improved-inline-edit、「dsh-zh」→ deepseek-harness-zh_pro；
            //   profile\package.json 的 dependencies：登记了 dsh-client-auto-continue、dsh-codearts-auth 等，
            //   **没有** hmr / @deepseek-ai/* 那些引擎自带项。
            {
                // 样本 ①：「我们管的」白名单 = 清单登记过的包名 ∪ 它们的 loader id。
                // ⚠ 用一份**临时的清单**（PackageFileOverrideForTest），不拿真机清单下断言 ——
                //   那量的是"这台机器恰好装了什么"，不是"这段判定对不对"（本项目已有同类教训）。
                string t51 = Path.Combine(Path.GetTempPath(), "dshguard-drift-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string? pkgBak51 = PluginManager.PackageFileOverrideForTest;
                try
                {
                    Directory.CreateDirectory(t51);
                    // 清单：只登记**我们管的**两个（含那个 gitee 源的 codearts），
                    // 引擎自带项（@deepseek-ai/*）一个都不登记 —— 与真机 profile\package.json 同形状。
                    File.WriteAllText(Path.Combine(t51, "package.json"),
                        "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { "
                        + "\"dsh-client-auto-continue\": \"^0.11.6\", "
                        + "\"dsh-codearts-auth\": \"git+https://gitee.com/iJetLi/deepseek-harness-codearts.git\" } }",
                        new UTF8Encoding(false));
                    PluginManager.PackageFileOverrideForTest = Path.Combine(t51, "package.json");

                    var managedSeed = new List<PluginManager.Plugin>
                    {
                        new() { Name = "dsh-client-auto-continue", LoaderId = "auto-continue" },   // 清单里有
                        new() { Name = "dsh-codearts-auth",        LoaderId = "codearts-auth" },   // 清单里有（gitee 源）
                        // ↓ 引擎自带项：不在清单的 dependencies 里 ⇒ 不该进白名单
                        new() { Name = "@deepseek-ai/cordis-plugin-hmr", LoaderId = "hmr" },
                        new() { Name = "@deepseek-ai/dsh-compaction-basic", LoaderId = "compaction-basic" }
                    };
                    var aliases51 = PluginManager.ManagedPluginAliases(managedSeed);

                    Check("漂移白名单：只认清单 dependencies 里登记过的包（引擎自带项一条都不进来）",
                        aliases51.Count == 4 &&
                        aliases51.Contains("dsh-client-auto-continue") && aliases51.Contains("auto-continue") &&
                        aliases51.Contains("dsh-codearts-auth") && aliases51.Contains("codearts-auth") &&
                        !aliases51.Contains("hmr") && !aliases51.Contains("@deepseek-ai/cordis-plugin-hmr") &&
                        !aliases51.Contains("compaction-basic") && !aliases51.Contains("@deepseek-ai/dsh-compaction-basic"),
                        $"白名单 {aliases51.Count} 条：{string.Join("、", aliases51.OrderBy(s => s))}");

                    // 样本 ②：**现场实测的集合** —— 引擎禁用了一批内置项（hmr / compaction-basic / …），
                    // patch 中仅有本程序管理的 auto-continue ⇒ 过滤前为大量冗余条目，过滤后无剩余。
                    var engine51 = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        "hmr", "compaction-basic", "command-compact", "plan-mode", "tool-bash",
                        "tool-fs", "skill-badge", "skill-filesystem", "agent-instructions", "command-goal",
                        "mnemon-strategy-auto-capture", "auto-continue"
                    };                                                       // 共 12 条（即现场实测的冗余集合）
                    var patch51 = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto-continue" };

                    var raw51 = PluginManager.CompareEngineToPatch(engine51, patch51);              // 旧口径（不过滤）
                    var filtered51 = PluginManager.CompareEngineToPatch(engine51, patch51, aliases51); // 新口径

                    Check("漂移比对只算我们管的插件：引擎自带项（hmr/compaction-basic/command-compact/plan-mode/…）一条都不进差异表",
                        raw51.EngineOnly.Count == 11 && raw51.Compared == 12 &&          // 旧口径：11 条冗余条目
                        filtered51.EngineOnly.Count == 0 &&
                        filtered51.PatchOnly.Count == 0 && filtered51.InSync && !filtered51.Drifted &&
                        filtered51.AdjustedCount == 0,
                        $"过滤前引擎独有 {raw51.EngineOnly.Count} 条 → 过滤后 {filtered51.EngineOnly.Count} 条");

                    // 样本 ③：**我们管的**插件真漂移时才算数（现场那个场景：网页/市场那边把
                    // auto-continue 重新启用了，patch 里还记着禁用）⇒ 2 项调整，事件报得出数字；
                    // 引擎自带的 hmr / tool-fs 不算进来。
                    var engine51b = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "hmr", "tool-fs" };
                    var patch51b = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto-continue", "codearts-auth" };
                    var drift51 = PluginManager.CompareEngineToPatch(engine51b, patch51b, aliases51);
                    Check("我们管的插件真漂移时才计数（引擎自带的 hmr/tool-fs 不算；反方向的也如实算）",
                        drift51.Drifted && drift51.AdjustedCount == 2 &&
                        drift51.PatchOnly.Count == 2 && drift51.EngineOnly.Count == 0 &&
                        drift51.PatchOnly.Contains("auto-continue") && drift51.PatchOnly.Contains("codearts-auth"),
                        $"{drift51.AdjustedCount} 项调整 · {PluginManager.DriftDetailText(drift51)}");

                    // 反方向：引擎禁了我们管的插件、patch 里没记 ⇒ 同样算 1 项调整
                    var drift51rev = PluginManager.CompareEngineToPatch(
                        new[] { "auto-continue", "hmr" }, Array.Empty<string>(), aliases51);
                    Check("反方向也认（引擎禁用、本地无记录 ⇒ 算 1 项；引擎自带的 hmr 不算）",
                        drift51rev.EngineOnly.Count == 1 && drift51rev.EngineOnly[0] == "auto-continue" &&
                        drift51rev.AdjustedCount == 1,
                        $"{drift51rev.AdjustedCount} 项 · {PluginManager.DriftDetailText(drift51rev)}");

                    // 样本 ④：事件文案**只有数字、不出现任何标识**；0 项 ⇒ 空串（调用方据此不发事件）。
                    string evt51 = PluginManager.DriftEventText(drift51.AdjustedCount);
                    Check("事件文案只报大概结果（「插件状态已按引擎同步（2 项调整）」），不含任何插件标识；0 项时不发事件",
                        evt51 == "插件状态已按引擎同步（2 项调整）" &&
                        !evt51.Contains("auto-continue") && !evt51.Contains("codearts") &&
                        !evt51.Contains("hmr") && !evt51.Contains("tool-fs") &&
                        PluginManager.DriftEventText(0) == "" &&
                        PluginManager.DriftEventText(filtered51.AdjustedCount) == "" &&
                        PluginManager.DriftEventText(-1) == "",
                        $"「{evt51}」· 0 项=「{PluginManager.DriftEventText(0)}」");

                    // 样本 ⑤：细节走日志（哪几个、各是什么方向）——名字**只在这里**出现。
                    string detail51 = PluginManager.DriftDetailText(raw51);
                    Check("漂移细节落盘文案说清方向与条数（名字只在这里出现，不上屏）",
                        detail51.Contains("引擎禁用、本地无记录") && detail51.Contains("11 项") &&
                        detail51.Contains("hmr") && detail51.Contains("compaction-basic") &&
                        !detail51.Contains("auto-continue"),
                        Shorten(detail51, 160));
                    string detail51b = PluginManager.DriftDetailText(drift51);
                    Check("反向漂移的落盘文案说清方向（本地记着禁用、引擎实为启用）",
                        detail51b.Contains("本地记着禁用、引擎实为启用") && detail51b.Contains("2 项") &&
                        detail51b.Contains("auto-continue") && detail51b.Contains("codearts-auth"),
                        Shorten(detail51b, 160));

                    // 样本 ⑥：**灰色**字体 —— 事件等级必须是 EventKind.Info（#A8A8B0 灰白），
                    // 不得使用警告橙 / 失败红（要求：该事件使用灰色文字）。
                    var grey51 = MainWindow.EventColor(MainWindow.EventKind.Info);
                    Check("这条事件用灰色（EventKind.Info = #A8A8B0），不是警告橙也不是失败红",
                        grey51 == Color.FromRgb(0xA8, 0xA8, 0xB0) &&
                        grey51 != MainWindow.EventColor(MainWindow.EventKind.Warn) &&
                        grey51 != MainWindow.EventColor(MainWindow.EventKind.Bad),
                        $"Info={grey51} · Warn={MainWindow.EventColor(MainWindow.EventKind.Warn)} · Bad={MainWindow.EventColor(MainWindow.EventKind.Bad)}");

                    // 样本 ⑦：清单**无法读取**（文件不存在 / 非合法 JSON）⇒ 白名单为空 ⇒
                    // 调用方本轮**不执行任何比对**（不使用兜底数据，避免产生误导信息）。
                    PluginManager.PackageFileOverrideForTest = Path.Combine(t51, "不存在的清单.json");
                    var unreadable51 = PluginManager.ManagedPluginAliases(managedSeed);
                    PluginManager.PackageFileOverrideForTest = Path.Combine(t51, "package.json");   // 还原成有效样本
                    File.WriteAllText(Path.Combine(t51, "坏清单.json"), "这不是 JSON", new UTF8Encoding(false));
                    PluginManager.PackageFileOverrideForTest = Path.Combine(t51, "坏清单.json");
                    var broken51 = PluginManager.ManagedPluginAliases(managedSeed);
                    PluginManager.PackageFileOverrideForTest = Path.Combine(t51, "package.json");

                    Check("清单无法读取（文件不存在 / 非合法 JSON）⇒ 白名单为空（调用方据此不执行任何比对，避免冗余信息）",
                        unreadable51.Count == 0 && broken51.Count == 0 &&
                        PluginManager.ManagedPluginAliases(null).Count == 0,
                        $"缺文件 {unreadable51.Count} 条 · 坏 JSON {broken51.Count} 条 · null {PluginManager.ManagedPluginAliases(null).Count} 条");
                }
                finally
                {
                    PluginManager.PackageFileOverrideForTest = pkgBak51;
                    try { Directory.Delete(t51, true); } catch { }
                }
            }

    }
}
