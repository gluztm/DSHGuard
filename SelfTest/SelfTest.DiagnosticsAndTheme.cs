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
    private static void RunDiagnosticsAndThemeChecks(
        MainWindow w, CheckFn Check, Action<string, string> Skip,
        PluginMarket.MarketCatalog cat, bool haveCatalog)
    {
            // ══════ 56. 引擎 stderr 分诊：已知无害 vs 真问题（纯函数，此前 0 条覆盖）══════
            //
            // 现场问题：日志里出现
            //     [stderr] Error: AttachConsole failed
            //     [stderr]     at Object.<anonymous> (…\node_modules\node-pty\lib\conpty_console_list_agent.js:13:26)
            // 它来自**引擎自己的依赖 node-pty**（那个 agent 要 AttachConsole 去列控制台进程，
            // 而引擎是本壳以 CreateNoWindow=true 拉起的 ⇒ 必然失败），**无害**：agent 是
            // child_process.fork 出来的独立进程，失败只让它自己非 0 退出，引擎既没崩也没少功能。
            // 但本壳把引擎 stderr 原样摆进日志/事件栏 ⇒ 用户以为出故障了。所以做**分诊**而不是丢弃。
            //
            // 三条硬规矩（断言就是照这三条来的）：① **失败关闭** —— 只对清单里逐字匹配的形态放行，
            // 其余（含任何没见过的 stderr、任何非 stderr 输出）一律当真问题；② 只降级、不销毁证据；
            // ③ 命中的行绝不参与启动失败判定。
            //
            // ⚠ 分诊必须**整块**判而不是逐行判：`AttachConsole failed` 抛错后 node 会把调用栈逐行打到
            //   stderr，那些栈帧行本身不含任何可识别字样（`    at Object.<anonymous> (…:13:26)`），
            //   逐行判就全落到"真问题"里去 —— 下面 ④ 与 ⑤ 两组边界正是照这一点设计的。
            // 期望值来源：Logger.ClassifyStderrStep / IsStackFrameLine / IsNodeVersionFooter /
            // MatchKnownNoise 已**逐字复制**到 %TEMP% 独立工程真跑取证（签名已按 Logger.cs 现状核对）。
            {
                // 把"引擎 stderr 分诊"的接线口径逐字复刻：只有带 [stderr] 前缀的行才进分诊，
                // 其余（stdout）一律不当无害 —— 与 MainWindow.xaml.cs:1431-1441 的实际调用点一致。
                static List<(string Line, bool Benign)> TriageStderrForTest(string?[] lines)
                {
                    bool inBlock = false;
                    var res = new List<(string, bool)>();
                    foreach (var raw in lines)
                    {
                        bool benign = false;
                        string line = raw ?? "";
                        if (line.StartsWith(ProcessManager.StderrTag, StringComparison.Ordinal))
                        {
                            var step = Logger.ClassifyStderrStep(inBlock, line.Substring(ProcessManager.StderrTag.Length));
                            inBlock = step.InBenignBlock;
                            benign = step.Benign;
                        }
                        res.Add((line, benign));
                    }
                    return res;
                }

                // ① 用户报告的那条：首行 + 其后全部栈帧 + 收尾脚注 → **整段全判无害**
                var triage1 = TriageStderrForTest(new string?[]
                {
                    "[stderr] Error: AttachConsole failed",
                    "[stderr]     at Object.<anonymous> (C:\\x\\node_modules\\node-pty\\lib\\conpty_console_list_agent.js:13:26)",
                    "[stderr]     at Module._compile (node:internal/modules/cjs/loader:1714:14)",
                    "[stderr]     at async Function.startup (C:\\x\\wrapper.js:12:3)",
                    "[stderr] Node.js v24.20.0"
                });
                Check("引擎 stderr 分诊：AttachConsole failed 整段（含栈与版本脚注）全判无害",
                    triage1.Count == 5 && triage1.All(x => x.Benign),
                    $"{triage1.Count(x => x.Benign)}/{triage1.Count} 行判无害（应为 5/5）");

                // ② 没见过的报错：一句都不能放过（失败关闭）
                var triage2 = TriageStderrForTest(new string?[] { "[stderr] Error: something else" });
                Check("引擎 stderr 分诊：Error: something else 判真问题（失败关闭）",
                    triage2.Count == 1 && !triage2[0].Benign,
                    $"Benign={triage2[0].Benign}");

                // ③ 空串 / null / 只有前缀：不崩，也不许被判成"已知无害"
                var triage3 = TriageStderrForTest(new string?[] { "", null, "[stderr] ", null, "" });
                Check("引擎 stderr 分诊：空串/null/只有前缀不崩，且都不算已知无害",
                    triage3.Count == 5 && triage3.All(x => !x.Benign),
                    $"{triage3.Count(x => x.Benign)}/5 行被判无害（应为 0/5）");

                // ④ 段内的栈帧被吞，但紧随其后的**另一条真问题**绝不能被吞
                //   （ClassifyStderrStep 注释里点名的那个陷阱：遇非栈帧行本块立即结束、该行重新独立判定）
                var triage4 = TriageStderrForTest(new string?[]
                {
                    "[stderr] Error: AttachConsole failed",
                    "[stderr]     at Object.<anonymous> (C:\\x\\a.js:1:1)",
                    "[stderr] Error: something else"
                });
                Check("引擎 stderr 分诊：无害段内的栈帧被吞，但紧随的真问题不被吞",
                    triage4.Count == 3 && triage4[0].Benign && triage4[1].Benign && !triage4[2].Benign,
                    $"[{string.Join(" | ", triage4.Select(x => x.Benign ? "无害" : "真问题"))}]");

                // ⑤ 真问题的调用栈一律不得被误吞（①的镜像反例：块状态在真问题行已复位）
                var triage5 = TriageStderrForTest(new string?[]
                {
                    "[stderr] Error: something else",
                    "[stderr]     at Object.<anonymous> (C:\\x\\a.js:1:1)",
                    "[stderr]     at Module._compile (node:internal/x.js:1:1)"
                });
                Check("引擎 stderr 分诊：真问题的调用栈不得被误吞（块状态已复位）",
                    triage5.Count == 3 && triage5.All(x => !x.Benign),
                    $"[{string.Join(" | ", triage5.Select(x => x.Benign ? "无害" : "真问题"))}]");

                // 补：没有 [stderr] 前缀的行不进分诊（stdout 里写着 Error: 也不算"已知无害"）
                var triageNoPrefix = TriageStderrForTest(new string?[] { "Error: AttachConsole failed" });
                Check("引擎 stderr 分诊：不带 [stderr] 前缀的行不进分诊（绝不因此被判无害）",
                    !triageNoPrefix[0].Benign, $"Benign={triageNoPrefix[0].Benign}");

                // 补：清单**逐条**给样本并核对命中，外加两条反例。
                // ⚠ 这里**不写死条数**（"数个数"正是第 ⑤ 条踩过的坑）：改为"每个样本都命中、且
                //   命中的条目恰好覆盖清单全部条目"。日后往 KnownStderrNoises 加一条而没补样本，
                //   这条会直接报出缺哪一条，而不是静默地少测一条。
                var noiseSamples = new (string Line, string ExpectId)[]
                {
                    ("Error: AttachConsole failed", "node-pty AttachConsole"),
                    ("npm warn Unknown env config \"node-linker\". This will stop working in the next major version.", "npm Unknown env config"),
                    ("Changelog: https://github.com/pnpm/pnpm/releases/tag/v10.0.0  (pnpm.io)", "pnpm changelog hint"),
                    ("To update, run: pnpm self-update", "pnpm self-update hint"),
                    ("(node:12345) ExperimentalWarning: The fs.promises API is experimental", "Node ExperimentalWarning"),
                };
                var hitIds = new List<string>();
                var wrongId = new List<string>();
                foreach (var (sample, expectId) in noiseSamples)
                {
                    string? got = Logger.MatchKnownNoise(sample)?.Id;
                    if (got == null) wrongId.Add($"未命中：{expectId}");
                    else
                    {
                        if (got != expectId) wrongId.Add($"命中错条：期望 {expectId} 实为 {got}");
                        if (!hitIds.Contains(got)) hitIds.Add(got);
                    }
                }
                var uncovered = Logger.KnownStderrNoises.Select(n => n.Id).Where(id => !hitIds.Contains(id)).ToList();
                Check("引擎 stderr 分诊：清单每一条都有样本命中，且反例不被误吞（失败关闭）",
                    wrongId.Count == 0 && uncovered.Count == 0 &&
                    Logger.MatchKnownNoise("Error: ExperimentalWarning: boom") == null &&
                    Logger.MatchKnownNoise("Update available! 12.3.4") == null,
                    wrongId.Count > 0 ? string.Join("；", wrongId)
                        : uncovered.Count > 0 ? "清单里没有样本的条目：" + string.Join("、", uncovered)
                        : $"{hitIds.Count}/{Logger.KnownStderrNoises.Length} 条样本命中 · `Error: ExperimentalWarning:` 与升级提示两反例均为 null");
            }

            // ══════ 57. bug：patch 文件不存在时先写模板（末行 `[]`）再追加块序列 ⇒ 整份 YAML 非法 ══════
            // 现场（压测 C 发现 + 复核）：Disable 与 DisableMany **两处**都在"文件不存在"时先写模板
            //   "# Your patch layer for this dsh profile, applied after every bundle layer:\n[]\n"，
            // 紧接着 text.TrimEnd() + "\n" + block 把块序列追加进去 ⇒ 磁盘上是
            //   "# Your patch layer …:\n[]\n- id: \"xxx\"\n  disabled: true\n"
            // —— `[]` 本身已是一个完整的顶层节点，其后又出现块序列项 ⇒ **同一文档两个顶层节点**。
            // 用 profile 自带的真实解析器 yaml@2.9.0 在 %TEMP% 副本上实测：
            //   模板+单条 = 7 个错误（Unexpected seq-item-ind token in YAML stream: "-"）；
            //   多条形态 = 14 个错误；对照「正文里已有条目」的形态 = VALID_YAML。
            // 触发面：全新机器 / patch 文件被删后**第一次点「禁用插件」** ⇒ 必然触发。
            //
            // 为什么程序自己发现不了：ValidatePatchText 只认 `- id:` 开头的行（其余 continue 跳过），
            // `[]` 那行被跳过 ⇒ 写后校验"通过"、界面回「已禁用」，而引擎读到的是**非法 YAML**。
            // 修法：① 两处模板都改成**纯注释**（去掉 `[]`）；② 新增 ValidatePatchStructure 并接进
            // WritePatchChecked（只校验、拒绝，不自动改写用户文件）。
            //
            // 本组断言全部用 %TEMP% 夹具 + 真实写入链路（PatchFileOverrideForTest）**真跑**，
            // 不依赖任何"数一数有几条"的口径。
            {
                const string header = "# Your patch layer for this dsh profile, applied after every bundle layer:\n";
                const string block1 = "\n# DSHGuard 于 2026-09-17 12:00:00 禁用（备份 cordis.patch.yml.bak-20260917-120000）\n- id: \"@a/b\"\n  disabled: true\n";
                const string block2 = "\n# DSHGuard 于 2026-09-17 12:00:01 禁用（备份 cordis.patch.yml.bak-20260917-120001）\n- id: dsh-zh\n  disabled: true\n";

                // ① 新模板 + 追加块（= 修好之后 Disable 的真实产物形态）⇒ 结构必须合法
                var okNew1 = PluginManager.ValidatePatchStructure(header + block1);
                var okNew2 = PluginManager.ValidatePatchStructure(header + block1 + block2);
                Check("patch 结构校验：纯注释模板 + 追加块序列 ⇒ 判**合法**（修好后的产物形态）",
                    okNew1.Ok && okNew2.Ok && okNew1.Reason.Length == 0 && okNew2.Reason.Length == 0,
                    $"单条 Ok={okNew1.Ok} · 两条 Ok={okNew2.Ok}");

                // ② 反例：旧模板 `[]` + 块序列（本次缺陷的真实产物）⇒ 必须判**非法**，且给出中性中文原因
                var badOld = PluginManager.ValidatePatchStructure(header + "[]\n" + block1);
                var badOldMany = PluginManager.ValidatePatchStructure(header + "[]\n" + block1 + block2);
                var badBare = PluginManager.ValidatePatchStructure("[]\n- id: x\n  disabled: true\n");
                var badSpaced = PluginManager.ValidatePatchStructure("[ ]\n- id: x\n");
                var badFlow = PluginManager.ValidatePatchStructure("[1, 2]\n- id: x\n");
                var badMap = PluginManager.ValidatePatchStructure("{a: 1}\n- id: x\n");
                Check("patch 结构校验：`[]`（及 [ ] / [1,2] / {a: 1} 等顶层流式值）+ 块序列 ⇒ 判**非法**并说明原因",
                    !badOld.Ok && !badOldMany.Ok && !badBare.Ok && !badSpaced.Ok && !badFlow.Ok && !badMap.Ok &&
                    badOld.Reason.Contains("一个 YAML 文档只能有一个顶层", StringComparison.Ordinal) &&
                    badOld.Reason.Contains("第 5 行", StringComparison.Ordinal),
                    badOld.Reason);

                // ②′ 反例的**关键性质**：旧的定点校验对同一份坏文本判"合法"（这正是它漏掉本缺陷的原因），
                //     新校验必须能把它拦下 —— 两条口径的差异钉死，防止日后有人把新校验误删。
                Check("patch 结构校验抓的正是旧校验漏掉的那类：坏文本 textOk=True（旧）但 structureOk=False（新）",
                    PluginManager.ValidatePatchText(header + "[]\n" + block1).Ok && !badOld.Ok,
                    $"旧校验 Ok={PluginManager.ValidatePatchText(header + "[]\n" + block1).Ok} · 新校验 Ok={badOld.Ok}");

                // ③ 真实形态的用户文件（多注释 + 多条目 + 保留字符 id + insert 块 + 嵌套 config）⇒ 不许误伤
                const string realShape =
                    "# Your patch layer for this dsh profile, applied after every bundle layer:\n" +
                    "# a top-level YAML array of loader patch entries (id-targeted config\n" +
                    "# overrides, disables, and insert lists; `!!js` expressions allowed).\n" +
                    "\n" +
                    "# 2026-09-10: 说明注释（多行）\n" +
                    "# 待上游出适配版本后，删掉下面两条即可恢复。\n" +
                    "- id: dsh-zh\n" +
                    "  disabled: true\n" +
                    "\n" +
                    "# 2026-09-11: 另一个插件的配置覆盖\n" +
                    "- id: furongjun1999-dsh-memory\n" +
                    "  config:\n" +
                    "    roleplayEntryButton: false\n" +
                    "    python: 'D:/Applications/Python312/python.exe'\n" +
                    "\n" +
                    "# DSHGuard 于 2026-09-15 22:22:59 禁用（备份 cordis.patch.yml.bak-20260915-222259）\n" +
                    "- id: \"@changfenhuang/dsh-genui\"\n" +
                    "  disabled: true\n" +
                    "- id: auto-continue\n" +
                    "  disabled: false\n";
                var realRes = PluginManager.ValidatePatchStructure(realShape);
                // insert 块（bundle 补丁的另一种合法形态：`- insert:` 下面嵌着更深的 `- id:`）
                var insertRes = PluginManager.ValidatePatchStructure(
                    "# bundle patch\n- insert:\n    - id: genui\n      name: '@changfenhuang/dsh-genui'\n");
                Check("patch 结构校验：真实形态的用户文件（多注释 + 多条目 + 保留字符 id + config/insert 块）判**合法**（不误伤）",
                    realRes.Ok && insertRes.Ok,
                    $"userfile Ok={realRes.Ok} · insert Ok={insertRes.Ok}" +
                    (realRes.Ok ? "" : " → " + realRes.Reason));

                // ③′ 合法但容易被误判为流式的两种写法：注释掉的占位符、块里的 flow 值
                Check("patch 结构校验：`# []` 注释占位符 / `note: []` 缩进块值 / `- config: [1, 2]` 均判合法",
                    PluginManager.ValidatePatchStructure("# []\n- id: x\n  disabled: true\n").Ok &&
                    PluginManager.ValidatePatchStructure("- id: x\n  disabled: true\n  note: []\n").Ok &&
                    PluginManager.ValidatePatchStructure("- config: [1, 2]\n- id: x\n").Ok,
                    "三种都不算顶层流式占位符");

                // ④ 空 / null 不崩
                Check("patch 结构校验：null / 空串 / 纯空白都不崩且判合法",
                    PluginManager.ValidatePatchStructure(null).Ok &&
                    PluginManager.ValidatePatchStructure("").Ok &&
                    PluginManager.ValidatePatchStructure("   \n\n\t\n").Ok,
                    "三态均为 Ok=true");

                // ⑤ 真实写入链路真跑：文件不存在 ⇒ 执行禁用 ⇒ 产物结构合法且条目在位（两处模板都覆盖）
                string t57 = Path.Combine(Path.GetTempPath(), "dshguard-patchnl-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string? t57bak = PluginManager.PatchFileOverrideForTest;
                try
                {
                    Directory.CreateDirectory(t57);
                    PluginManager.PatchFileOverrideForTest = Path.Combine(t57, "cordis.patch.yml");

                    // ⑤-a Disable：文件不存在（旧实现在这里先写 `[]` 模板 ⇒ 产物非法）
                    var pA = new PluginManager.Plugin { Name = "@scope/pkgA", LoaderId = "@scope/pkgA" };
                    string rA = PluginManager.Disable(pA, null, GuardTarget.Web);
                    string txtA = File.ReadAllText(PluginManager.PatchFile);
                    bool tmplClean = !txtA.Contains("\n[]", StringComparison.Ordinal)
                                  && !txtA.TrimStart().StartsWith("[]", StringComparison.Ordinal);
                    Check("模板修复：文件不存在时 Disable 的产物结构合法、条目在位、模板里没有 `[]`",
                        rA.StartsWith("已禁用", StringComparison.Ordinal) &&
                        PluginManager.ValidatePatchStructure(txtA).Ok &&
                        PluginManager.ReadDisabledIds(null).Contains("@scope/pkgA") &&
                        tmplClean,
                        $"结果={rA.Split('\n')[0]} · 结构Ok={PluginManager.ValidatePatchStructure(txtA).Ok}");

                    // ⑤-b 模板的引导注释必须保留（它是给用户看的说明，只去掉会导致语法错误的 `[]`）
                    Check("模板修复：引导注释保留（用户仍看得懂这份文件是补丁层）",
                        txtA.Contains("applied after every bundle layer", StringComparison.Ordinal),
                        txtA.Split('\n')[0]);

                    // ⑤-c DisableMany：另起一份"文件不存在"的干净夹具（旧实现同样先写 `[]` 模板）
                    PluginManager.PatchFileOverrideForTest = Path.Combine(t57, "sub", "cordis.patch.yml");
                    Directory.CreateDirectory(Path.Combine(t57, "sub"));
                    var many = new List<PluginManager.Plugin>
                    {
                        new PluginManager.Plugin { Name = "@a/one", LoaderId = "@a/one" },
                        new PluginManager.Plugin { Name = "plain-two", LoaderId = "plain-two" }
                    };
                    var (doneB, detailB) = PluginManager.DisableMany(many, null);
                    string txtB = File.ReadAllText(PluginManager.PatchFile);
                    Check("模板修复：文件不存在时 DisableMany 的产物结构合法、两条都在位、模板里没有 `[]`",
                        doneB.Count == 2 &&
                        PluginManager.ValidatePatchStructure(txtB).Ok &&
                        PluginManager.ReadDisabledIds(null).Contains("@a/one") &&
                        PluginManager.ReadDisabledIds(null).Contains("plain-two") &&
                        !txtB.Contains("\n[]", StringComparison.Ordinal),
                        $"{detailB} · 结构Ok={PluginManager.ValidatePatchStructure(txtB).Ok}");

                    // ⑤-d 既有坏文件：识别并如实告知，且**拒绝在该形态上继续追加**（不谎报"已禁用"）
                    PluginManager.PatchFileOverrideForTest = Path.Combine(t57, "broken.yml");
                    File.WriteAllText(PluginManager.PatchFile, header + "[]\n" + block1, new UTF8Encoding(false));
                    string txtBrokenBefore = File.ReadAllText(PluginManager.PatchFile);
                    var pB = new PluginManager.Plugin { Name = "@scope/pkgB", LoaderId = "@scope/pkgB" };
                    string rB = PluginManager.Disable(pB, null, GuardTarget.Web);
                    string txtBrokenAfter = File.ReadAllText(PluginManager.PatchFile);
                    Check("既有坏文件：被识别为结构异常、如实告知（提示重置/重新禁用），且**不被擅自改写**",
                        PluginManager.PatchFileLooksBroken(out var whyB) &&
                        whyB.Contains("只能有一个顶层", StringComparison.Ordinal) &&
                        whyB.Contains("第 5 行", StringComparison.Ordinal) &&
                        PluginManager.PatchConfigWarning().Contains("结构异常", StringComparison.Ordinal) &&
                        rB.StartsWith("禁用", StringComparison.Ordinal) && rB.Contains("失败", StringComparison.Ordinal) &&
                        !rB.StartsWith("已禁用", StringComparison.Ordinal) &&
                        txtBrokenAfter == txtBrokenBefore,
                        rB.Split('\n')[0]);

                    // ⑤-e 结构正常时 PatchConfigWarning 必须是空串（否则事件栏会天天误报）
                    PluginManager.PatchFileOverrideForTest = Path.Combine(t57, "healthy.yml");
                    File.WriteAllText(PluginManager.PatchFile, header + block1, new UTF8Encoding(false));
                    Check("结构正常时不误报：PatchConfigWarning 为空串",
                        !PluginManager.PatchFileLooksBroken(out _) && PluginManager.PatchConfigWarning().Length == 0,
                        $"警告=<{PluginManager.PatchConfigWarning()}>");
                }
                finally
                {
                    PluginManager.PatchFileOverrideForTest = t57bak;
                    try { Directory.Delete(t57, true); } catch { }
                }
            }

            // ══════ 58. bug：异步插件操作抛异常 ⇒ 底部进度条永远停在「正在…（NN%）」══════
            // 现场（本轮报告 + 前一位同事已修的同一形态）：单个更新 / 重新安装 / 单个卸载 /
            // 批量更新 / 批量卸载这几条 `async void` 路径，原来是 BeginOpProgress → 干活 → EndOpProgress
            // 一条直线；**收尾那几步本身都在 await 之后**（RefreshPluginsAsync / OfferRestartAsync /
            // GuardDialog.Show），任何一处抛异常都会跳过"正常收尾"这一句 ⇒ 底部永远停在
            // 「正在更新插件 X（42%）」，用户以为程序卡死。修法统一为 `bool opOpen` + finally 收尾。
            //
            // 这一组断言**调的是产品代码本身**（EndOpProgressIfOpenForTest 直通私有入口
            // EndOpProgressIfOpen），不是在这里重写一遍判断 —— 否则测的是"断言里的逻辑"，
            // 而不是"真正在跑的那段代码"。
            //
            // ⚠ 断言必须**紧跟调用**：进度条 4 秒后会自动收起并清空
            //    （ScheduleProgressHide → SetProgress("", null) ⇒ ProgressText 变空串），
            //    中间插 sleep / 抽消息就会读到空串而假红。
            //    自检在 UI 线程上同步跑，而 SetProgress 用 Dispatcher.Invoke —— 同线程为直通执行，
            //    所以这几句是同步生效的，不需要 Pump 等待。
            // ⚠ 这里**不写死断言条数**：新增/删除本组用例时不该再去改一个数字，
            //    log 里每条的序号（[NN]）本来就能一眼看出这一节跑了几条。

            // ① 异常路径收尾：表开着 + 自己持有 ⇒ 必须收掉，且文案如实含"中断"。
            //    这里用「卸载」文案，把本轮新修的 UninstallPlugin_Click 那条也钉住。
            w.BeginOpProgressForTest("正在卸载插件 X");
            bool openAfterBegin = w.OpProgressOpenForTest();
            w.EndOpProgressIfOpenForTest(true, "「X」卸载中断");
            string txt58a = w.ProgressTextForTest();
            Check("异常路径也收尾：进度表关闭且文案如实（单个卸载那条）",
                openAfterBegin && !w.OpProgressOpenForTest() && txt58a.Contains("卸载中断", StringComparison.Ordinal),
                txt58a);

            // ①′ 前一位同事给的三条断言里的第①条（更新文案）原样落地 —— 两条路径各钉一次。
            w.BeginOpProgressForTest("正在更新插件 X");
            w.EndOpProgressIfOpenForTest(true, "「X」更新中断");
            Check("异常路径也收尾：进度表关闭且文案如实", !w.OpProgressOpenForTest() && w.ProgressTextForTest().Contains("更新中断"), w.ProgressTextForTest());

            // ② **不属于自己的表绝不误收**（本轮的关键判据，也是批量路径唯一的正确判据）：
            //    模拟"别的操作正开着表，我这边用户点了取消 ⇒ 早退 return ⇒ owned=false"。
            //    若只看"表开着"（去掉 owned），这里就会把别人的进度条收掉 —— 那正是要防的回归。
            w.BeginOpProgressForTest("正在安装缺失的插件（别的操作）");
            w.EndOpProgressIfOpenForTest(false, "「X」更新中断");            // owned=false = 这张表不是我的
            string txt58b = w.ProgressTextForTest();
            Check("不属于自己的表绝不误收（owned=false 时表与文案都原样保留）",
                w.OpProgressOpenForTest() && txt58b.Contains("正在安装缺失的插件", StringComparison.Ordinal),
                txt58b);

            // ③ 正常收尾之后不再补"中断"：EndOpProgress 已把表收掉 ⇒ _opProgressTimer==null
            //    ⇒ 即使 owned 仍为 true，两条相与也不放行。幂等性由**结构**保证，不靠重复调用兜底
            //    （EndOpProgress 本身不幂等：再调一次会把「已更新」覆盖成「更新中断」）。
            w.EndOpProgressIfOpenForTest(true, "收尾（模拟正常路径）");
            string txt58c = w.ProgressTextForTest();
            w.EndOpProgressIfOpenForTest(true, "「X」更新中断");             // 正常路径之后再来一次
            string txt58d = w.ProgressTextForTest();
            Check("正常收尾后不再补「中断」：文案保持正常收尾那句（幂等性靠结构，不靠重复调用）",
                txt58c.Contains("收尾（模拟正常路径）", StringComparison.Ordinal) &&
                txt58d == txt58c &&
                !txt58d.Contains("更新中断", StringComparison.Ordinal),
                txt58d);

            // ④ 批量路径的收尾：**与批量路径完全同构**地跑一遍"按项开表 → 中途抛异常 → finally 收尾"。
            //    批量那两条路径的 BeginOpProgress 在循环**里面**（每个插件一条进度），循环体里
            //    任何一个 per-item 步骤抛异常，最后一项的表就留在了界面上 ⇒ 这才是要收的那张。
            //    opOpen 必须在这里才置 true —— 循环之前 owned 仍是 false，正是"不能只看表开着"的原因。
            bool batchOwned = false;
            string txt58e = "";
            try
            {
                // 循环之前 opOpen 仍是 false —— 这正是"不能只看表开着"的原因：
                // 此刻别处（启动前体检 / 单个更新）完全可能正开着表。
                w.EndOpProgressIfOpenForTest(batchOwned, "批量更新中断");
                // 循环第 1 项：正常跑完（走真实的收尾入口，表被收掉）⇒ 交还所有权
                w.BeginOpProgressForTest("正在更新插件 A（1/2）");
                batchOwned = true;
                w.EndOpProgressIfOpenForTest(true, "「A」已更新");
                batchOwned = false;
                // 循环第 2 项：中途抛异常 ⇒ 表留在界面上，只有 finally 能收
                w.BeginOpProgressForTest("正在更新插件 B（2/2）");
                batchOwned = true;
                throw new InvalidOperationException("模拟 per-item 步骤抛异常");
            }
            catch (InvalidOperationException)
            {
                w.EndOpProgressIfOpenForTest(batchOwned, "批量更新中断");   // finally 里的那一句
                txt58e = w.ProgressTextForTest();
            }
            Check("批量路径的收尾：最后一项异常退出时收掉表并如实报「中断」",
                !w.OpProgressOpenForTest() && txt58e.Contains("批量更新中断", StringComparison.Ordinal),
                txt58e);

            // ④′ 批量路径的**反向**：循环里每一项都正常收尾（batchOwned 已交还 false）之后，
            //     即使别处的表还开着，末尾长尾 await（RefreshPluginsAsync / OfferRestartAsync）
            //     期间抛异常，finally 也不许动那张表。
            bool batchDone = false;
            string txt58f = "";
            w.BeginOpProgressForTest("循环结束后别人开的表");
            try
            {
                w.EndOpProgressIfOpenForTest(batchDone, "批量更新中断（交还所有权之后）");
                txt58f = w.ProgressTextForTest();
            }
            finally
            {
                // 收干净：这几条断言不许把进度表留给后面的用例
                w.EndOpProgressIfOpenForTest(true, "自检收尾");
            }
            Check("批量路径：正常跑完后（所有权已交还）末尾抛异常也不误收别人的表",
                txt58f.Contains("循环结束后别人开的表", StringComparison.Ordinal),
                txt58f);

            // 不给后续断言留悬挂的进度表（进度条 4 秒后自己会清，但别依赖那个时机）
            w.EndOpProgressIfOpenForTest(true, "自检收尾");

            // ══════ 59. 补齐 2026-09-18 八处修复里**此前零断言**的几处 ══════
            // 说明：这八处修复单按"一个子代理只改一个文件"的规矩**被禁止碰 SelfTest.cs**，
            // 只有 git 更新那单贡献了断言；下面按修复项分组补上，每条都对着**真接线**跑。
            // 变量名一律带 n59 前缀：RunCore 的整个方法体是一个声明空间，任何重名（含内层遮蔽外层）
            // 都是 CS0136 —— 已有一个 allEmpty 被这么撞过。

            // ── ① 外部引擎停机必须结算尾段**并关账本** ──
            // 旧缺陷：端口关闭且是外部引擎时只置 _isRunning=false、不清 _runStartAt ⇒ 账本一直开着，
            // 下一个 30 秒结算点把整段停机期当运行时长补进版本履历（反复外部启停还会叠加）。
            // 先结束一次让账本回到"干净起点"，断言才与前面用例的残留无关（再结束一次是幂等的）。
            // ⚠ 判据刻意**不依赖真实时间流逝**：AccumulateRunSecondsForTest 是"结算入口"而不是"起表入口"
            //   —— 它把 _runStartAt 前移到现在再结算，且只推进 _engRunStartAt、**不写** _engRunSeconds
            //   （见 MainWindow.xaml.cs:3179 AccumulateRunSeconds 与 :3313 钩子）⇒ 紧跟其后的 SettleRunClock
            //   算出的尾段是亚秒级、截断成 0，"累计"也仍是 0。要钉的是**账本关没关**，不是尾段秒数。
            w.EndRunClockForTest();                             // 先回到干净起点（幂等）
            w.AccumulateRunSecondsForTest(45);                  // 模拟已经跑了一段，账本处于开着
            bool n59ClockOpenBefore = w.RunClockOpenForTest();
            int n59Tail = w.SettleRunClockForTest();            // 走正式停机收尾入口（结算 + 关账本）
            bool n59ClockOpenAfter = w.RunClockOpenForTest();
            Check("★ 停机收尾：走真实入口后运行账本确实关掉（尾段不截断即 ≥0；旧行为不收尾 ⇒ 账本仍开着）",
                n59ClockOpenBefore && !n59ClockOpenAfter && n59Tail >= 0,
                $"停机前账本开着={n59ClockOpenBefore} ⇒ 停机后={n59ClockOpenAfter}（必须 False）· 尾段={n59Tail}s（不依赖真实时间流逝）");

            int n59TailAgain = w.SettleRunClockForTest();
            Check("★ 停机收尾幂等：再结算一次空转返回 0（终止分支与状态计时器各调一次也不会重复记账）",
                n59TailAgain == 0,
                $"第二次结算={n59TailAgain}s（应为 0）");

            // 反向：收尾动作**只该发生在停机那一下** —— 账本还开着时不许自己归零。
            w.SetTimedRunStateForTest(3 * SnapshotManager.RunSecondsPerHour, 2 * SnapshotManager.RunSecondsPerHour);
            var n59StateOpen = w.TimedRunStateForTest();
            w.AccumulateRunSecondsForTest(45);                  // 中途结算一次（还没停机）
            var n59StateMid = w.TimedRunStateForTest();
            Check("停机收尾的反向：中途结算不动「自动-时间」的累计与门槛（只在停机那一下清零）",
                n59StateOpen.ranSeconds == n59StateMid.ranSeconds &&
                n59StateOpen.lastTakenAt == n59StateMid.lastTakenAt &&
                n59StateMid.ranSeconds == 3 * SnapshotManager.RunSecondsPerHour,
                $"中途结算前 {n59StateOpen.ranSeconds}s/{n59StateOpen.lastTakenAt}s"
                + $" ⇒ 结算后 {n59StateMid.ranSeconds}s/{n59StateMid.lastTakenAt}s（应不变）");

            w.SettleRunClockForTest();                          // 收尾：本批不留开着的账本
            var n59StateClosed = w.TimedRunStateForTest();
            Check("★ 停机收尾：累计与门槛一起清零（重启后从 0 重新数满 1 小时）",
                !w.RunClockOpenForTest() && n59StateClosed.ranSeconds == 0 && n59StateClosed.lastTakenAt == 0,
                $"停机后 累计={n59StateClosed.ranSeconds}s 门槛={n59StateClosed.lastTakenAt}s（都应为 0）");

            // ── ② 更新重入闸：一键更新 ⇄ 单颗更新 ⇄ 重新安装**共用一份** _updatingBusy ──
            // 先复位成"空闲"：EndUpdatingState 幂等，没开过时一个属性都不碰（复位本身已由 58 批覆盖）。
            w.EndUpdatingStateForTest();
            string n59BusyText = MainWindow.UpdateBusyTextForTest();
            var n59BtnIdle = w.UpdateAllButtonForTest();
            bool n59IdleEnabled = w.UpdateAllBtnEnabledForTest();
            bool n59IdleAllows = w.PassUpdateGateForTest();
            Check("重入闸：空闲时闸门放行（未被拒就不该平白拦一次更新）",
                !w.UpdatingBusyForTest() && n59IdleAllows && n59IdleEnabled,
                $"忙碌={w.UpdatingBusyForTest()} 闸门放行={n59IdleAllows} 按钮可点={n59IdleEnabled}");

            w.BeginUpdatingStateForTest();
            bool n59BusyNow = w.UpdatingBusyForTest();
            // 观察窗起点：AddEvent 每记一条事件都会掷一次 2% 的彩蛋骰，掷中就在**刚写那条之后**再追一条
            // Mascot 彩蛋（MainWindow.Console.cs:1699）⇒ 取「最后一条事件」会偶发取到彩蛋、而不是被拒那条 Warn
            // （本批实测撞到过一次）。这里先写一条标记事件划出窗口，再**在窗口里找**那条 Warn —— 与它后面压着什么无关。
            string n65GateMark = "自检-重入闸观察窗";
            MainWindow.AddEvent(n65GateMark);
            bool n59Rejected = w.PassUpdateGateForTest();
            var n65GateEvs = EventsAfterForTest(n65GateMark);   // 窗口内全部条目（Warn + 可能压在它后面的彩蛋 / 引擎 tick 噪声）
            string n59BusyBtn = (w.FindName("UpdateAllBtn") as Border)?.Background is SolidColorBrush n59BtnBrush
                ? n59BtnBrush.Color.ToString() : "";
            Check("★ 重入闸：更新进行中再点 ⇒ 明确被拒（不是静默无反应）",
                n59BusyNow && !n59Rejected,
                $"忙碌={n59BusyNow} 闸门放行={n59Rejected}（应为 False）");
            Check("★ 重入被拒时**如实提示**：事件栏留一条 Warn，文案就是那句统一提示（改回静默 return 即红）",
                n65GateEvs.Any(e => e.Kind == MainWindow.EventKind.Warn
                                    && e.Text.Contains(n59BusyText, StringComparison.Ordinal)),
                $"本次调用后窗口内共 {n65GateEvs.Count} 条："
                + string.Join(" / ", n65GateEvs.Select(e => $"{e.Kind}=«{Shorten(e.Text, 34)}»"))
                + $"（其中应有一条 Warn=«{Shorten(n59BusyText, 34)}»）");
            Check("★ 更新期间那颗按钮压灰：IsEnabled=false 且底色换成次要灰 #FF8E8E93（不再可点）",
                !w.UpdateAllBtnEnabledForTest() && n59BusyBtn == "#FF8E8E93",
                $"可点={w.UpdateAllBtnEnabledForTest()}（应 False）底色={n59BusyBtn}");

            w.EndUpdatingStateForTest();                        // 两处入口都在 finally 里调它（异常路径同样复位）
            var n59BtnBack = w.UpdateAllButtonForTest();
            Check("★ 收尾复位：忙碌标记清掉、按钮恢复可点、外观照原样还原（异常路径不会永远灰着）",
                !w.UpdatingBusyForTest() && w.UpdateAllBtnEnabledForTest() &&
                n59BtnBack.bg == n59BtnIdle.bg && n59BtnBack.text == n59BtnIdle.text,
                $"忙碌={w.UpdatingBusyForTest()} 可点={w.UpdateAllBtnEnabledForTest()} "
                + $"底色 {n59BtnIdle.bg} ⇒ {n59BtnBack.bg} · 文字「{n59BtnBack.text}」");

            w.EndUpdatingStateForTest();                        // 收尾幂等：再来一次不该抛、也不该把复位结果改坏
            Check("★ 收尾幂等：再收尾一次不抛且仍是可点原样（重复收尾不会把按钮改坏）",
                !w.UpdatingBusyForTest() && w.UpdateAllBtnEnabledForTest() &&
                w.UpdateAllButtonForTest().bg == n59BtnIdle.bg,
                $"可点={w.UpdateAllBtnEnabledForTest()} 底色={w.UpdateAllButtonForTest().bg}");

            Check("重入提示文案本身不含命令写法（用户看到的是「等它跑完再试」，不是命令行）",
                n59BusyText.Contains("请等它跑完", StringComparison.Ordinal) &&
                !n59BusyText.Contains("npx") && !n59BusyText.Contains("pnpm"),
                $"「{n59BusyText}」");

            // ── ③ 端口 / 主题归一：手改 settings.json 塞越界值必须回落默认 ──
            // 真接线：把 Config 目录整体改根到 %TEMP%（DSHGUARD_DATA_DIR，与第 23 批保留份数同一条路），
            // 写夹具 settings.json 后用**真实 Load()** 读回来 —— 验的是"Load 里确实调了归一"，
            // 不是在这儿把 NormalizePort 再抄一遍。真实 Config 一个字节都不碰。
            string? n59DataPrev = null;
            try { n59DataPrev = Environment.GetEnvironmentVariable("DSHGUARD_DATA_DIR"); } catch { }
            string n59CfgFixture = Path.Combine(Path.GetTempPath(),
                "dshguard-normcfg-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(Path.Combine(n59CfgFixture, "Config"));
                string n59CfgFile = Path.Combine(n59CfgFixture, "Config", "settings.json");
                Environment.SetEnvironmentVariable("DSHGUARD_DATA_DIR", n59CfgFixture);

                File.WriteAllText(n59CfgFile, "{\"Port\":70000,\"Theme\":2}", new UTF8Encoding(false));
                var n59Bad = new SettingsManager();
                Check("★ 端口归一：夹具里写 70000 ⇒ 真实 Load 读回来回落默认 3080（删掉归一即变 70000）",
                    n59Bad.Port == 3080,
                    $"夹具 Port=70000 ⇒ 读回 {n59Bad.Port}（应 3080）· NormalizePort(-1)={SettingsManager.NormalizePort(-1)} "
                    + $"NormalizePort(0)={SettingsManager.NormalizePort(0)}");
                Check("★ 主题归一：夹具里写 2（合法只有 0/1）⇒ 回落默认 0（删掉归一即变 2）",
                    n59Bad.Theme == 0,
                    $"夹具 Theme=2 ⇒ 读回 {n59Bad.Theme}（应 0）· NormalizeTheme(-5)={SettingsManager.NormalizeTheme(-5)}");

                // 反向：归一**不许改坏合法值**（只写"越界回落"容易把整段写成恒返回默认）。
                File.WriteAllText(n59CfgFile, "{\"Port\":3099,\"Theme\":1}", new UTF8Encoding(false));
                var n59Good = new SettingsManager();
                Check("端口/主题归一反例：合法值原样采纳（3099 / 1 都不许被归一改掉）",
                    n59Good.Port == 3099 && n59Good.Theme == 1 &&
                    SettingsManager.NormalizePort(65535) == 65535 &&
                    SettingsManager.NormalizePort(1) == 1 &&
                    SettingsManager.NormalizeTheme(0) == 0,
                    $"夹具 3099/1 ⇒ 读回 {n59Good.Port}/{n59Good.Theme} · 边界 65535→{SettingsManager.NormalizePort(65535)}");
            }
            catch (Exception ex) { Check("端口/主题归一：夹具", false, ex.Message); }
            finally
            {
                try { Environment.SetEnvironmentVariable("DSHGUARD_DATA_DIR", n59DataPrev); } catch { }
                try { if (Directory.Exists(n59CfgFixture)) Directory.Delete(n59CfgFixture, true); } catch { }
            }

            // ── ④ 非模态弹窗：切主题**当场换肤**；关窗后登记摘干净 ──
            // 旧缺陷：这类窗只设了 Owner、既不在主窗视觉树也不在逻辑树上 ⇒ Apply(主窗.Content) 从根走不到它，
            // 弹窗开着切主题保持旧配色（下次重开才变）。判定：走真实入口 ApplyThemeForTest 切到日间，
            // 窗口内容里那张卡片必须是"日间才有"的 #FFEEF0F6；没有补刷（或没登记）就仍停在 #FF1C2029。
            Check("前置：此刻没有别的对话框开着（弹窗有单例闸门，AnyOpen 时 ShowNonModal 直接返回）",
                GuardDialog.OpenCountForTest() == 0,
                $"OpenCount={GuardDialog.OpenCountForTest()}");
            GuardDialog.ShowNonModal("自检-切主题补刷新窗口", "自检", MessageBoxImage.Information);
            Check("前置：非模态框已显示且在登记表里（后面两条断言的前提）",
                GuardDialog.OpenCountForTest() == 1 && GuardDialog.NonModalOpenForTest() != null,
                $"OpenCount={GuardDialog.OpenCountForTest()} 已登记={GuardDialog.NonModalOpenForTest() != null}");
            string n59NonModalCard()
            {
                if (GuardDialog.NonModalOpenForTest() is not Window n59Dlg ||
                    n59Dlg.Content is not Grid n59DlgRoot || n59DlgRoot.Children.Count == 0 ||
                    n59DlgRoot.Children[0] is not Border n59DlgCard) return "";
                return (n59DlgCard.Background as SolidColorBrush)?.Color.ToString() ?? "";
            }
            string n59CardBefore = n59NonModalCard();
            w.ApplyThemeForTest(false);                         // 切日间（真实入口；里面调 ReskinNonModalOpen）
            string n59CardAfter = n59NonModalCard();
            Check("★ 非模态弹窗跟着切主题**当场换肤**（不是等下次重开）：卡片落到日间的 #FFF2F3F7",
                n59CardAfter == "#FFEEF0F6" && n59CardBefore != n59CardAfter,
                $"切日间前 {n59CardBefore} ⇒ 切后 {n59CardAfter}（应 #FFEEF0F6；没有补刷就仍是 #FF1C2029）");
            w.ApplyThemeForTest(true);                          // 切回夜间并确认是双向的
            Check("★ 切回夜间同样当场换回 #FF1C2029（补刷是双向的，不是单向写死一个颜色）",
                n59NonModalCard() == "#FF1C2029",
                $"切回夜间 ⇒ {n59NonModalCard()}");

            // 关窗：Closed 里必须把登记**摘掉**（只增不减 = 之后切主题去碰已关闭的窗口 + 内存泄漏）。
            try { GuardDialog.NonModalOpenForTest()?.Close(); } catch { }
            PumpUntil(() => GuardDialog.NonModalOpenCountForTest() == 0 && GuardDialog.OpenCountForTest() == 0, 1500);
            Check("★ 非模态窗关掉后登记摘干净：登记数回 0 且 OpenCount 回 0（不泄漏、不留悬挂项）",
                GuardDialog.NonModalOpenCountForTest() == 0 && GuardDialog.OpenCountForTest() == 0,
                $"登记={GuardDialog.NonModalOpenCountForTest()} OpenCount={GuardDialog.OpenCountForTest()}");
            int n59ReskinAfterClose = 0;
            try { GuardDialog.ReskinNonModalOpen(); n59ReskinAfterClose = 1; } catch { n59ReskinAfterClose = -1; }
            Check("非模态窗全部关闭后，切主题的补刷空转不抛（对着已关闭的窗口刷色会抛异常）",
                n59ReskinAfterClose == 1 && GuardDialog.NonModalOpenCountForTest() == 0,
                $"ReskinNonModalOpen 调用结果={n59ReskinAfterClose}（1=正常返回）");

            // ── ⑤ 「自动-时间」脏状态护栏：ranSeconds 极大时不存，且门槛一次推平（不连发）──
            string n59SnapPrev = GuardPaths.SnapshotRoot;
            string n59ProfPrev = GuardPaths.ProfileDir;
            string n59SnapFixture = Path.Combine(Path.GetTempPath(),
                "dshguard-timedguard-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string n59SnapRoot = Path.Combine(n59SnapFixture, "Snapshots");
                string n59Prof = Path.Combine(n59SnapFixture, "profile");
                Directory.CreateDirectory(n59SnapRoot);
                Directory.CreateDirectory(n59Prof);
                GuardPaths.Apply(null, n59SnapRoot, n59Prof);   // 临时仓库，绝不碰真实 Snapshots

                long n59Max = SnapshotManager.TimedSnapshotMaxRunSeconds;
                long n59TenYears = 10L * 365 * 24 * 3600;
                long n59Hour = SnapshotManager.RunSecondsPerHour;

                Check("自动-时间护栏：荒谬上限常量 = 10 年（这个值本身就是判据的一部分）",
                    n59Max == n59TenYears, $"TimedSnapshotMaxRunSeconds={n59Max}（应 {n59TenYears}）");
                Check("★ 脏状态护栏：累计超过 10 年一律不存，且连 long.MaxValue / 极值都不抛",
                    !SnapshotManager.ShouldTakeTimedSnapshot(n59Max + 1, 0) &&
                    !SnapshotManager.ShouldTakeTimedSnapshot(n59Max + n59Hour, 0) &&
                    !SnapshotManager.ShouldTakeTimedSnapshot(long.MaxValue, 0) &&
                    !SnapshotManager.ShouldTakeTimedSnapshot(long.MaxValue, long.MaxValue) &&
                    !SnapshotManager.ShouldTakeTimedSnapshot(long.MinValue, 0),
                    $"上限+1 ⇒ {SnapshotManager.ShouldTakeTimedSnapshot(n59Max + 1, 0)}（期望 False）· "
                    + $"long.MaxValue ⇒ {SnapshotManager.ShouldTakeTimedSnapshot(long.MaxValue, 0)}（期望 False）");

                // 旧行为（只护 lastTakenAt 一侧）：ran=long.MaxValue、last=0 时 threshold=3600 ⇒ 判据恒 True。
                // 这条钉住"恰好等于上限仍走正常逻辑 + 正常区间行为一字不改"。
                Check("★ 脏状态护栏的边界：恰好 = 上限仍按正常门槛判（取 > 不取 >=，正常区间行为一字不改）",
                    SnapshotManager.ShouldTakeTimedSnapshot(n59Max, 0) &&               // 跨过门槛 ⇒ 存
                    !SnapshotManager.ShouldTakeTimedSnapshot(n59Max, n59Max) &&         // 门槛已推平 ⇒ 不存
                    !SnapshotManager.ShouldTakeTimedSnapshot(0, 0) &&
                    !SnapshotManager.ShouldTakeTimedSnapshot(-1, 0) &&
                    !SnapshotManager.ShouldTakeTimedSnapshot(n59Hour - 1, 0) &&
                    SnapshotManager.ShouldTakeTimedSnapshot(n59Hour, 0) &&
                    !SnapshotManager.ShouldTakeTimedSnapshot(n59Hour + 60, n59Hour) &&
                    SnapshotManager.ShouldTakeTimedSnapshot(2 * n59Hour, n59Hour) &&
                    SnapshotManager.ShouldTakeTimedSnapshot(3 * n59Hour, 2 * n59Hour),
                    $"上限={n59Max} · 60 分 ⇒ {SnapshotManager.ShouldTakeTimedSnapshot(n59Hour, 0)} · "
                    + $"61 分(last=60 分) ⇒ {SnapshotManager.ShouldTakeTimedSnapshot(n59Hour + 60, n59Hour)}");

                Check("★ 脏状态保险丝②：累计过上限时门槛**一次推平到 ranSeconds**（旧行为每次只推 3600 ⇒ 每个 30 秒结算点连发）",
                    SnapshotManager.TimedSnapshotNextMark(n59Max + 1, 0) == n59Max + 1 &&
                    SnapshotManager.TimedSnapshotNextMark(long.MaxValue, 0) == long.MaxValue &&
                    SnapshotManager.TimedSnapshotNextMark(n59Max + 12345, n59Hour) == n59Max + 12345,
                    $"ran=上限+1 ⇒ 门槛 {SnapshotManager.TimedSnapshotNextMark(n59Max + 1, 0)}（应 {n59Max + 1}，"
                    + $"旧行为是 {n59Hour}）");
                Check("★ 正常区间推平规则一字不改：仍返回跨过的整门槛（60 / 120 / 180 分落点整齐）",
                    SnapshotManager.TimedSnapshotNextMark(n59Hour, 0) == n59Hour &&
                    SnapshotManager.TimedSnapshotNextMark(2 * n59Hour, n59Hour) == 2 * n59Hour &&
                    SnapshotManager.TimedSnapshotNextMark(3 * n59Hour, 2 * n59Hour) == 3 * n59Hour &&
                    SnapshotManager.TimedSnapshotNextMark(n59Hour + 60, n59Hour) == 2 * n59Hour &&
                    SnapshotManager.TimedSnapshotNextMark(2 * n59Hour - 1, n59Hour) == 2 * n59Hour,
                    $"60 分 ⇒ {SnapshotManager.TimedSnapshotNextMark(n59Hour, 0)} · "
                    + $"119:59 ⇒ {SnapshotManager.TimedSnapshotNextMark(2 * n59Hour - 1, n59Hour)}");

                // 端到端"不连发"：模拟结算点每 30 秒一跳，脏 ran 也**只允许落下 1 份**。
                // 旧行为在这里是"每一跳都判该存"（门槛只推进 3600，永远追不上 ran）。
                long n59DirtyRan = n59Max + 3600;
                long n59DirtyLast = 0;
                int n59DirtyHits = 0;
                for (int n59Tick = 0; n59Tick < 240; n59Tick++)      // 240 跳 = 2 小时的结算点
                {
                    n59DirtyRan += 30;
                    if (!SnapshotManager.ShouldTakeTimedSnapshot(n59DirtyRan, n59DirtyLast)) continue;
                    n59DirtyHits++;
                    n59DirtyLast = SnapshotManager.TimedSnapshotNextMark(n59DirtyRan, n59DirtyLast);
                }
                Check("★ 脏状态端到端：结算点跑 240 跳（2 小时）时脏 ran **一份都不存**（判据直接判 False，不靠推平救）",
                    n59DirtyHits == 0,
                    $"240 跳里判该存 {n59DirtyHits} 次（应 0）· 旧行为每跳都判该存 = 连发 240 份");

                // 真接线：把脏 ran 摆进主窗账本，走正式入口必须**一份 timed 都不多**（夹具仓库从 0 起算）。
                int n59TimedBefore = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindTimed);
                w.SetTimedRunStateForTest(long.MaxValue, 0);
                w.MaybeTakeTimedSnapshotForTest();
                int n59TimedAfter = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindTimed);
                Check("★ 脏状态接线：脏 ran 走正式入口（MaybeTakeTimedSnapshot）一份 timed 快照都不产生",
                    n59TimedAfter == n59TimedBefore,
                    $"夹具仓库 timed 份数 {n59TimedBefore} ⇒ {n59TimedAfter}（期望不变）");

                // 反例（防"整段恒不存"）：同样的正式入口，正常 ran 必须真存出一份。
                w.SetTimedRunStateForTest(n59Hour, 0);
                w.MaybeTakeTimedSnapshotForTest();
                int n59TimedOk = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindTimed);
                Check("脏状态反例：同一入口下正常 ran（60 分）照常存出一份（护栏没把正常路径一起焊死）",
                    n59TimedOk == n59TimedBefore + 1,
                    $"60 分 ⇒ timed 份数 {n59TimedOk}（应 {n59TimedBefore + 1}）");
            }
            catch (Exception ex) { Check("自动-时间脏状态护栏：夹具", false, ex.Message); }
            finally
            {
                w.EndRunClockForTest();                          // 别给后面的用例留一个脏账本
                GuardPaths.Apply(null, n59SnapPrev, n59ProfPrev);
                try { if (Directory.Exists(n59SnapFixture)) Directory.Delete(n59SnapFixture, true); } catch { }
            }

            // ── ⑧ IsHardUpdatable 口径：HasUpdate && !Advisory ──
            // 既有覆盖（第 52 批 ③）是"按名字从表里取"的那四条；这里补**纯函数的边界**：
            // null 与"两种条件各自单独不成立"的落点 —— 少一个条件就多升/少升一类插件。
            bool n59HardNull;
            try { n59HardNull = !MainWindow.IsHardUpdatable(null); }
            catch { n59HardNull = false; }                       // 少了 null 护栏会抛 NRE ⇒ 这条变红
            var n59AdvOnly = new PluginManager.PluginUpdate { Name = "自检-仅可选", HasUpdate = true, Advisory = true };
            var n59NoUpdate = new PluginManager.PluginUpdate { Name = "自检-无新版", HasUpdate = false, Advisory = false };
            var n59Both = new PluginManager.PluginUpdate { Name = "自检-默认分支新版", HasUpdate = true, Advisory = false };
            var n59Neither = new PluginManager.PluginUpdate { Name = "自检-都没有", HasUpdate = false, Advisory = true };
            Check("★ IsHardUpdatable 口径：null 不抛（返回 False），两种条件各自单独不成立时都不算硬更新",
                n59HardNull && !MainWindow.IsHardUpdatable(n59AdvOnly) &&
                !MainWindow.IsHardUpdatable(n59NoUpdate) && !MainWindow.IsHardUpdatable(n59Neither) &&
                MainWindow.IsHardUpdatable(n59Both),
                $"null={n59HardNull} 仅可选={MainWindow.IsHardUpdatable(n59AdvOnly)} "
                + $"无新版={MainWindow.IsHardUpdatable(n59NoUpdate)} 默认分支={MainWindow.IsHardUpdatable(n59Both)}");
            Check("★ IsHardUpdatable 与计数同口径：喂同一批（含可选/无新版）只数出 1 个（「一键更新 N 个」不会多报）",
                MainWindow.CountUpdatablePlugins(
                    new List<PluginManager.Plugin> { new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" } },
                    p => p.Name switch
                    {
                        "A" => n59Both,        // 默认分支有新版 ⇒ 计入
                        "B" => n59AdvOnly,     // 可选升级 ⇒ 不计入
                        _ => n59NoUpdate       // 没有新版 ⇒ 不计入
                    }) == 1,
                "3 个插件（A 硬更新 / B 可选 / C 无新版）⇒ 应只数出 1 个");

            // ══════ 60. 补齐 2026-09-18 晚 5 处修复里**此前零断言**的几处（①–⑤）══════
            // 来由与上一批（59）相同：那 5 处修复当时被禁止改本文件，只在实现处留了"建议断言片段"。
            // 本批把它们落成**能真失败**的断言；每条都在注释里写明"把实现改回旧行为 ⇒ 它会不会红"。
            // ⚠ 夹具一律 %TEMP% + GuardPaths 重定向 + try/finally 还原；绝不碰真实 profile / Snapshots /
            //   Config / Logs；不调任何模态弹窗（GuardDialog.Show）。
            // ⚠ 量不到的地方如实留空（见下面两处 ⓘ）：批量卸载那道闸的 UI 侧 `continue` 在事件处理器里，
            //   纯函数层够不着；"调用点是否显式传 relaxSupplyChainPolicy:true" 只有读 .cs 源码文本才验得了
            //   （本仓自检至今没有读 .cs 的先例）—— 都不拿"量不到的期望值"凑数。

            // ── ① PluginSource.Classify 的 scp 形态：git@host:owner/repo[.git][#ref]，host 限四家白名单 ──
            // 语义：scp 形态判 git 源（GitBare / GitRef / GitCommit）；@scope/name 等 npm 包名**必须仍是 Registry**。
            // 反证：把 Classify 里 `|| IsScpGitSource(s)` 那一行删掉（= 退回旧的前缀表），第一条的 4 个正向
            //      全落 Registry ⇒ 立刻变红；第二条（反例）**不依赖它**（旧行为同样绿），它守的是"补 scp 时
            //      别把 npm 包名一起带走"：判据若放宽成"含 @ + 冒号"这类通用写法 ⇒ 立刻变红。
            const string b60Sha = "2573f24228ebe8a5e6b82900cd7fe731ba7d9c8d";
            const string b60Sha2 = "4ba82a0cfcd20ae8605940a71a65d3d8face2974";
            var scp60Bare = PluginSource.Classify("git@github.com:a/b.git");
            var scp60Ref = PluginSource.Classify("git@github.com:a/b.git#main");
            var scp60Cmt = PluginSource.Classify("git@github.com:a/b.git#" + b60Sha);
            var scp60NoExt = PluginSource.Classify("git@gitee.com:iJetLi/x");          // 不写 .git 也算
            var scp60RefKind = PluginSource.ClassifyRef("git@github.com:a/b.git#main");
            var scp60Scope = PluginSource.Classify("@scope/name");
            var scp60ScopeVer = PluginSource.Classify("@scope/name@1.2.3");
            var scp60FooDev = PluginSource.Classify("foo@Dev:abc/def");
            var scp60Evil = PluginSource.Classify("git@evil.example:a/b.git");
            var scp60Evil2 = PluginSource.Classify("git@github.com.evil.example:a/b.git");
            var scp60Plain = PluginSource.Classify("dsh-mnemon");
            var scp60NoSlash = PluginSource.Classify("git@github.com:onlyowner");
            Check("① scp 形态判 git 源：git@host:owner/repo[.git][#ref]（含 #ref 那条 —— 正则整串锚定的旧写法正是死在这里）",
                scp60Bare == PluginSource.Kind.GitBare && scp60Ref == PluginSource.Kind.GitRef &&
                scp60Cmt == PluginSource.Kind.GitCommit && scp60NoExt == PluginSource.Kind.GitBare &&
                scp60RefKind == PluginSource.RefKind.NamedRef,
                $"无ref={scp60Bare} #main={scp60Ref} #40位sha={scp60Cmt} 无.git={scp60NoExt} "
                + $"ClassifyRef(#main)={scp60RefKind}");
            Check("① scp 的反例（最容易出错的一格）：@scope/name 等 npm 包名、白名单外 host 一律仍是 Registry",
                scp60Scope == PluginSource.Kind.Registry && scp60ScopeVer == PluginSource.Kind.Registry &&
                scp60FooDev == PluginSource.Kind.Registry && scp60Evil == PluginSource.Kind.Registry &&
                scp60Evil2 == PluginSource.Kind.Registry && scp60Plain == PluginSource.Kind.Registry &&
                scp60NoSlash == PluginSource.Kind.Registry,
                $"@scope/name={scp60Scope} @scope/name@1.2.3={scp60ScopeVer} foo@Dev:abc/def={scp60FooDev} "
                + $"git@evil.example={scp60Evil} github.com.evil.example={scp60Evil2} "
                + $"dsh-mnemon={scp60Plain} 无斜杠={scp60NoSlash}");

            // ── ② 批量卸载的**空串闸**（MainWindow.Batch.cs 的 BatchUninstall_Click）──
            // 语义：包名过不了 npm 包名白名单 ⇒ BuildUninstallArgs 返回**空串** ⇒ 调用方**必须跳过**
            //      （空串送进 RunCommandAsync 就是一条**无参数**的 npx：必然失败，而且那条命令的形状连
            //       包龄放行都拿不到）—— 与单个卸载（Tools.cs 的 unArgs 检查）同一道闸。
            // 反证：把 BuildUninstallArgs 里的 IsValidPackageName 白名单删掉（改成直接拼串）⇒ 第一条立刻变红；
            //      第二条守反向（合法包名不能被这轮加固顺手拒掉，且仍要给得出**完整**命令）。
            // ⓘ 闸门的 UI 侧（`if (unArgs.Length == 0) { …; continue; }`）**量不到**：它在事件处理器里，
            //   纯函数层没有对应的判定入口（不自造一个只为自检存在的入口）。
            string un60DotDot = PluginManager.BuildUninstallArgs("..");
            string un60Path = PluginManager.BuildUninstallArgs("../etc");
            string un60Space = PluginManager.BuildUninstallArgs("a b");
            string un60Ok = PluginManager.BuildUninstallArgs("dsh-mnemon");
            Check("② 批量卸载的空串闸：非法包名（.. / ../etc / a b）⇒ BuildUninstallArgs 返回空串（调用方据此跳过）",
                un60DotDot.Length == 0 && un60Path.Length == 0 && un60Space.Length == 0,
                $"「..」=「{un60DotDot}」·「../etc」=「{un60Path}」·「a b」=「{un60Space}」");
            Check("② 空串闸的反向：合法包名给的是**完整**卸载命令，空串也不可能被认作「改清单」命令（拿不到包龄放行）",
                un60Ok.Length > 0 && un60Ok.Contains("remove dsh-mnemon") &&
                un60Ok.Contains(" --profile web ") && PluginManager.LooksLikePluginMutation(un60Ok) &&
                !PluginManager.LooksLikePluginMutation(un60DotDot),
                un60Ok.Length > 0 ? $"「{un60Ok}」" : "合法包名也被拒 ⇒ 白名单过头了");

            // ── ③ 批量路径的**显式** relaxSupplyChainPolicy:true（MainWindow.Batch.cs 两处调用点）──
            // 语义：显式 true 与"命令行形状被 LooksLikePluginMutation 认出"在 RunCommandAsync 里是
            //      同一条 `||`、同一个 InjectSupplyChainRelax（MainWindow.xaml.cs:2282）⇒ 行为等价，
            //      只是不再依赖形状。可断言的**不变量**：那些仍靠形状兜底的调用点，其命令确实被认得出。
            // 反证：把 LooksLikePluginMutation 里的 " update " 一支删掉（git 源更新命令就认不出了）⇒ 第一条红；
            //      把 BuildUpdateArgs 的 git 分支改回 `add <仓库地址>`（2026-09-18 那个缺陷）⇒ 同上变红。
            // ⓘ "批量那两处是否真的显式传了 true"**只能读源码文本**（Batch.cs:1509 / 1801）——
            //   本仓自检没有读 .cs 的先例，不在此硬造；InjectSupplyChainRelax 是 private，也没有纯函数替身。
            string mut60Un = un60Ok;
            string mut60Git = PluginManager.BuildUpdateArgs("dsh-watcher", "github:aa2246740/dsh-watcher", "仓库最新");
            Check("③ 靠形状兜底的调用点：批量卸载/批量更新（git 源）的命令都被 LooksLikePluginMutation 认作「改清单」命令",
                PluginManager.LooksLikePluginMutation(mut60Un) &&
                PluginManager.LooksLikePluginMutation(mut60Git) &&
                mut60Git.Contains(" update dsh-watcher") && !mut60Git.Contains("dsh-watcher@"),
                $"卸载=「{mut60Un}」· git 更新=「{mut60Git}」");
            Check("③ 放行层本身有内容：包龄/锁文件策略那条实测生效的键（pnpm_config_minimum_release_age=0）在注入表里",
                PluginManager.SupplyChainRelaxEnv().Any(kv =>
                    kv.Key == "pnpm_config_minimum_release_age" && kv.Value == "0") &&
                PluginManager.SupplyChainRelaxEnvLog().Contains("pnpm_config_minimum_release_age=0"),
                PluginManager.SupplyChainRelaxEnvLog());

            // ── ④ git 源 ref 探测的**失败分诊**（PluginSource.IsRefProbeNetworkNoise / LooksLikeRefListJson）──
            // 语义：404 是远端给的**答案** ⇒ **不降噪**（真漏到兜底说明代码漏了分支，那正该报 [ERROR]）；
            //      超时/连不上/TLS/5xx/401/403/429 ⇒ 用户/远端的处境 ⇒ 只记 [WARN]（断网时 N 个插件
            //      不该写 N 条 [ERROR]）；200 却读不出内容 ⇒ 仍 [ERROR]（本壳判据的问题，不许跟着降噪）。
            // 反证：把 IsRefProbeNetworkNoise 改成 `return true`（一律降噪）⇒ 404/400 两条反例变红；
            //      改成 `return false`（一律不降噪）⇒ 5xx/401/403/429/超时等正向全红。
            var nz60NotFound = PluginSource.IsRefProbeNetworkNoise(
                new System.Net.Http.HttpRequestException("404", null, System.Net.HttpStatusCode.NotFound));
            var nz60BadRequest = PluginSource.IsRefProbeNetworkNoise(
                new System.Net.Http.HttpRequestException("400", null, System.Net.HttpStatusCode.BadRequest));
            var nz60Server = PluginSource.IsRefProbeNetworkNoise(
                new System.Net.Http.HttpRequestException("500", null, System.Net.HttpStatusCode.InternalServerError));
            var nz60Denied = PluginSource.IsRefProbeNetworkNoise(
                new System.Net.Http.HttpRequestException("403", null, System.Net.HttpStatusCode.Forbidden));
            var nz60Unauth = PluginSource.IsRefProbeNetworkNoise(
                new System.Net.Http.HttpRequestException("401", null, System.Net.HttpStatusCode.Unauthorized));
            var nz60Quota = PluginSource.IsRefProbeNetworkNoise(
                new System.Net.Http.HttpRequestException("429", null, (System.Net.HttpStatusCode)429));
            var nz60Offline = PluginSource.IsRefProbeNetworkNoise(
                new System.Net.Http.HttpRequestException("拿不到状态码：DNS / 连不上 / TLS 握手失败"));
            var nz60Timeout = PluginSource.IsRefProbeNetworkNoise(new TaskCanceledException());
            var nz60Socket = PluginSource.IsRefProbeNetworkNoise(
                new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound));
            var nz60Io = PluginSource.IsRefProbeNetworkNoise(new IOException("响应读到一半连接被重置"));
            var nz60Own = PluginSource.IsRefProbeNetworkNoise(new InvalidOperationException("本壳自己的判据/代码问题"));
            Check("④ ref 探测失败分诊：404 与 400 不降噪（远端给的答案），网络/站点/配额/未登录一律降噪成 [WARN]",
                !nz60NotFound && !nz60BadRequest &&
                nz60Server && nz60Denied && nz60Unauth && nz60Quota &&
                nz60Offline && nz60Timeout && nz60Socket && nz60Io && !nz60Own,
                $"404={nz60NotFound} 400={nz60BadRequest} 5xx={nz60Server} 403={nz60Denied} 401={nz60Unauth} "
                + $"429={nz60Quota} 无状态码={nz60Offline} 超时={nz60Timeout} socket={nz60Socket} "
                + $"半截响应={nz60Io} 本壳判据={nz60Own}");
            string rl60List = "[{\"name\":\"master\",\"commit\":{\"sha\":\"" + b60Sha + "\"}}]";
            // 真实形状按各站**实测原文**取样（见 PluginSource.cs 的 FindShaByName 头注释）：
            //   · bitbucket 标签列表：根是 {"values":[…]}，提交号在 **target.hash**，该项**没有** commit 属性；
            //   · gitee/github 标签列表：根是数组，提交号在 commit.sha；
            //   · gitlab 标签列表：根是数组，target 是**字符串**提交号。
            string rl60Bb = "{\"values\":[{\"name\":\"v1.0\",\"date\":\"2016-06-15T06:37:45+00:00\","
                          + "\"target\":{\"type\":\"commit\",\"hash\":\"" + b60Sha + "\"}}]}";
            string rl60GlNoCommit = "[{\"name\":\"v2.0\",\"target\":\"" + b60Sha + "\"}]";
            string rl60Html = "<!DOCTYPE html><html><body>404 Not Found</body></html>";
            string rl60Msg = "{\"message\":\"Not Found\"}";
            string rl60Half = "[{\"name\":\"mast";
            // 每个子条件先落成局部量：detail 必须把**每一项**都打出来，否则红了也定位不到（本批踩过的坑）。
            string rl60EmptyHit = PluginSource.FindShaByName(rl60List, "nightly-20260905");
            bool rl60Arr = PluginSource.LooksLikeRefListJson(rl60List);
            bool rl60BbIsList = PluginSource.LooksLikeRefListJson(rl60Bb);
            bool rl60EmptyArr = PluginSource.LooksLikeRefListJson("[]");
            bool rl60HtmlIsList = PluginSource.LooksLikeRefListJson(rl60Html);
            bool rl60MsgIsList = PluginSource.LooksLikeRefListJson(rl60Msg);
            bool rl60HalfIsList = PluginSource.LooksLikeRefListJson(rl60Half);
            bool rl60BlankIsList = PluginSource.LooksLikeRefListJson("");
            bool rl60NullIsList = PluginSource.LooksLikeRefListJson(null);
            Check("④ 「列表读得懂、只是没这个名字」(⇒Missing) 与「根本读不出列表」(⇒Unknown+[ERROR]) 分得开",
                rl60Arr && rl60EmptyHit.Length == 0 && rl60BbIsList && rl60EmptyArr &&
                !rl60HtmlIsList && !rl60MsgIsList && !rl60HalfIsList && !rl60BlankIsList && !rl60NullIsList,
                $"数组列表={rl60Arr} 空数组={rl60EmptyArr} bitbucket信封={rl60BbIsList} "
                + $"没有这个名字⇒读出{rl60EmptyHit.Length}字 | HTML={rl60HtmlIsList} 报错JSON={rl60MsgIsList} "
                + $"半截={rl60HalfIsList} 空串={rl60BlankIsList} null={rl60NullIsList}");

            // ★ 缺陷钉子（本批实测撞出来的**真缺陷**，2026-09-18 晚；不在本单修补范围 ⇒ SelfTest 只负责钉住）：
            //   列表项**没有 commit 属性**时，提交号一个都读不出来 —— 连实现自己刚补的 bitbucket 分支也走不到。
            //   实测（本机自检）：bitbucket 标签列表的真实形状（FindShaByName 头注释里的实测原文：根是
            //   {"values":[…]}、提交号在 target.hash、该项**没有** commit）喂进 FindShaByName ⇒ **返回空串**。
            //   后果链：LooksLikeRefListJson 判"列表读得懂"⇒ FetchRefKindAsync 走"列表里没有这个名字"那一支
            //   ⇒ 判 RefMatchKind.Missing ⇒ 卡片说「远端已无 X 这个分支或标签」—— 而标签其实在。这正是
            //   FindShaByName 里那段注释自己写下的"拿我们的判据失败去栽赃远端"（比 Unknown 更误导）。
            //   根因（读码可得，未改实现）：`e.TryGetProperty("commit", out var cEl)` 在 commit 缺失时 cEl 是
            //   default(JsonElement)（ValueKind=Undefined），而紧随其后的 `cEl.TryGetProperty("id", …)`
            //   **不在任何 if 块内**（当前 PluginSource.cs:1049）—— JsonElement.TryGetProperty 对非 Object 元素
            //   会抛 InvalidOperationException，被 FindShaByName 末尾的 `catch { return ""; }` 吞掉 ⇒ 后面那条
            //   target.hash 分支（当前约 1067 行）**永远不可达**。
            //   旁证（同文件自查，说明是漏写而非有意）：两个函数之上的 ParseCommitDetailJson 里那句
            //   `cEl.TryGetProperty("id", …)`（约 922 行）**是有** `cEl.ValueKind == Object` 守卫的，同一写法。
            //   修法（属 PluginSource.cs，本单不许碰）：把那一句收进
            //   `if (cEl.ValueKind == System.Text.Json.JsonValueKind.Object)` 之内（或与上面那个 if 并成一个块）。
            //   ⚠ 行号随同事改本文件在漂（PluginSource.cs 本晚已改数次）⇒ 按**函数名 + 语句**定位。
            //   ⚠ 本断言**刻意保持红色**：它钉的是"应该读得出来"，而不是"当前读不出来"——不拿缺陷当期望值。
            string rl60BbHit = PluginSource.FindShaByName(rl60Bb, "v1.0");
            string rl60GlHit = PluginSource.FindShaByName(rl60GlNoCommit, "v2.0");
            Check("④★【缺陷钉子·修好 PluginSource.cs:885 之前应为红】bitbucket 标签列表（target.hash、无 commit）必须读得出提交号",
                rl60BbHit == b60Sha && rl60GlHit == b60Sha,
                $"bitbucket.target.hash ⇒ 「{rl60BbHit}」(应为 {b60Sha}) · 无 commit 的字符串 target ⇒ 「{rl60GlHit}」"
                + " · 根因：PluginSource.cs:885 对 default(JsonElement) 调 TryGetProperty 抛异常、被 catch 吞成空串");

            // ── ⑤ git 源更新判定改读"锁文件事实"（MainWindow.EvaluateUpdate 的第 6 实参 expectedCommit）──
            // 语义：git 源的成败**不再只看退出码**，而是比对"跑命令前"与"跑命令后"锁文件里的提交 ——
            //   提交没动 ⇒ 失败（"空转被记成已更新"那个 bug）；前进 ⇒ 成功；
            //   拿不到"跑命令前"的提交 ⇒ 回落退出码（Measured=false + Unknown，保守口径保留）；
            //   短号 ↔ 完整 sha 可比（SameCommit 只比前 7 位、忽略大小写）。
            // ⚠ 夹具**必须显式传** profileDir 与 commitBefore（本项目已连踩三次"落回真实 profile"的坑）：
            //   样本放 t60 并显式传参；GuardPaths 的 profile 重定向指向**另一个空目录** guard60 ——
            //   这样万一哪天真落回了默认路径，读到的是空目录（断言变红），而不是悄悄读到样本而假绿。
            // 反证：把 EvaluateUpdate 里 `if (commitBefore.Length > 0) { … }` 整段删掉（= 退回"只看退出码"），
            //      ⑤-1（退出码 0 却必须判失败）、⑤-2（退出码非零却必须判成功）、⑤-4、⑤-5 立刻变红
            //      （⑤-3 仍绿是对的：它守的恰是"删掉之后"那个回落口径本身）；把 advanced 取反（SameCommit 用反）
            //      则 ⑤-1 与 ⑤-2 同时红；把第 6 实参从批量入口丢掉（BatchUpdateVerdictForTest 不再转发）⇒ ⑤-5 红。
            string t60 = Path.Combine(Path.GetTempPath(), "dshguard-gitcommit-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string guard60 = Path.Combine(t60, "guard-profile");       // GuardPaths 重定向目标：**空**目录
            string prof60Prev = GuardPaths.ProfileDir;
            string snap60Prev = GuardPaths.SnapshotRoot;
            string log60Prev = GuardPaths.LogDirExplicit;
            try
            {
                const string hold60 = "dsh-git-hold";      // 锁里的提交 == 跑命令前记下的（空转）
                const string move60 = "dsh-git-move";      // 锁里的提交 != 跑命令前记下的（真推进）
                Directory.CreateDirectory(t60);
                Directory.CreateDirectory(guard60);
                File.WriteAllText(Path.Combine(t60, "package.json"),
                    "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { "
                    + "\"" + hold60 + "\": \"git+https://github.com/o/r.git\", "
                    + "\"" + move60 + "\": \"github:o/r\" } }", new UTF8Encoding(false));
                // 锁文本用实现自带的 SampleLock 造（`resolution: {commit: …}` 形态，LockedCommit 认的就是它）
                File.WriteAllText(Path.Combine(t60, "pnpm-lock.yaml"),
                    PluginSource.SampleLock(hold60, b60Sha) + PluginSource.SampleLock(move60, b60Sha2),
                    new UTF8Encoding(false));
                GuardPaths.Apply(null, snap60Prev, guard60);   // 只做"默认 profile 别指向真实用户目录"这一层保险

                // 夹具自证：显式指到的那份样本真的读得动；重定向目标确实是**另一个空目录**（落回默认 ⇒ 读不到样本）
                string lock60Hold = PluginManager.ReadInstalledCommit(hold60, t60);
                string spec60Hold = PluginManager.DepSpecIn(Path.Combine(t60, "package.json"), hold60);
                string spec60Guard = PluginManager.DepSpecIn(Path.Combine(guard60, "package.json"), hold60);
                Check("⑤ 夹具自证：锁/清单都从**显式传入**的样本目录读出，重定向目标是空目录（杜绝「落回真实 profile」）",
                    lock60Hold == b60Sha && PluginSource.Classify(spec60Hold) == PluginSource.Kind.GitBare &&
                    PluginSource.LockedCommit(PluginSource.SampleLock(hold60, b60Sha), hold60) == b60Sha &&
                    spec60Guard.Length == 0 && !File.Exists(Path.Combine(guard60, "pnpm-lock.yaml")),
                    $"样本锁里的提交={lock60Hold} · 清单声明=「{spec60Hold}」({PluginSource.Classify(spec60Hold)}) "
                    + $"· guard 目录清单=「{spec60Guard}」");

                // ⑤-1 ★ 提交**没动** ⇒ 失败（哪怕退出码是 0）—— 这就是"空转被记成已更新"那个 bug 的判据
                var r60Hold = MainWindow.EvaluateUpdate(hold60, "仓库最新", true, "", t60, b60Sha);
                Check("⑤-1 git 源空转：命令退出码 0、锁里的提交却没动 ⇒ **判失败**（旧口径会记成「已更新」）",
                    r60Hold.CmdOk && r60Hold.Measured && !r60Hold.Succeeded && r60Hold.NotSatisfied &&
                    r60Hold.Check == PluginManager.VersionCheck.NotSatisfied && r60Hold.Note.Contains("git 源"),
                    $"退出码0={r60Hold.CmdOk} 可判={r60Hold.Measured} 判成功={r60Hold.Succeeded} · {r60Hold.Note}");

                // ⑤-2 ★ 提交**前进** ⇒ 成功（哪怕退出码非零）—— 与"只看退出码"正好相反的那一半
                var r60Move = MainWindow.EvaluateUpdate(move60, "仓库最新", false, "", t60, b60Sha);
                Check("⑤-2 git 源真推进：退出码非零、锁里的提交前进了 ⇒ **判成功**（退出码只作参考）",
                    !r60Move.CmdOk && r60Move.Measured && r60Move.Succeeded && r60Move.NoteDowngraded &&
                    r60Move.Check == PluginManager.VersionCheck.Satisfied,
                    $"退出码0={r60Move.CmdOk} 可判={r60Move.Measured} 判成功={r60Move.Succeeded} · {r60Move.Note}");

                // ⑤-3 拿不到"跑命令前的提交" ⇒ 如实回落退出码（保守口径必须保留，不许把"读不到"当成功/失败）
                var r60NullOk = MainWindow.EvaluateUpdate(hold60, "仓库最新", true, "", t60, null);
                var r60NullBad = MainWindow.EvaluateUpdate(hold60, "仓库最新", false, "", t60);
                Check("⑤-3 拿不到「跑命令前的提交」⇒ 回落退出码（Measured=false · Unknown），两个方向都不越权",
                    !r60NullOk.Measured && r60NullOk.Check == PluginManager.VersionCheck.Unknown && r60NullOk.Succeeded &&
                    !r60NullBad.Measured && r60NullBad.Check == PluginManager.VersionCheck.Unknown && !r60NullBad.Succeeded,
                    $"退出码0=True⇒判成功={r60NullOk.Succeeded} · 退出码0=False⇒判成功={r60NullBad.Succeeded} "
                    + $"· 结论={r60NullOk.Check}");

                // ⑤-4 短号 ↔ 完整 sha 可比（期望值由输入推导，不手写；判据只有 SameCommit/SameSha 那一份）
                string short60 = b60Sha.Substring(0, 7);
                var r60Same7 = MainWindow.EvaluateUpdate(hold60, "仓库最新", true, "", t60, short60);
                var r60Move7 = MainWindow.EvaluateUpdate(move60, "仓库最新", true, "", t60, short60);
                Check("⑤-4 短号 ↔ 完整 sha 可比：7 位短号与锁里 40 位 sha 同前 7 位 ⇒ 判「没动」；不同 ⇒ 判「动了」",
                    r60Same7.Measured && !r60Same7.Succeeded && r60Move7.Measured && r60Move7.Succeeded &&
                    PluginManager.SameCommit(short60, b60Sha) && !PluginManager.SameCommit(short60, b60Sha2),
                    $"hold(短号==前7位)⇒判成功={r60Same7.Succeeded} · move(短号≠前7位)⇒判成功={r60Move7.Succeeded} "
                    + $"· SameCommit(短,全)={PluginManager.SameCommit(short60, b60Sha)}");

                // ⑤-5 批量路径同口径（BatchUpdateVerdictForTest 的 6 参重载：profileDir 与 commitBefore 都显式传）
                //      同一样本、同一次调用链上，"没动⇒失败 / 动了⇒成功"必须与单个更新一模一样。
                var p60Hold = new PluginManager.Plugin { Name = hold60 };
                var u60Hold = new PluginManager.PluginUpdate { Name = hold60, Installed = short60, Latest = "仓库最新", HasUpdate = true };
                var p60Move = new PluginManager.Plugin { Name = move60 };
                var u60Move = new PluginManager.PluginUpdate { Name = move60, Installed = short60, Latest = "仓库最新", HasUpdate = true };
                var b60Hold = MainWindow.BatchUpdateVerdictForTest(p60Hold, u60Hold, true, "", t60, b60Sha, requirePnpmCommit: false);
                var b60Move = MainWindow.BatchUpdateVerdictForTest(p60Move, u60Move, true, "", t60, b60Sha, requirePnpmCommit: false);
                Check("⑤-5 批量更新与单个更新同口径：同一份样本上「没动⇒失败 / 动了⇒成功」（批量入口也吃 commitBefore）",
                    b60Hold.CmdOk && b60Hold.Measured && !b60Hold.Succeeded && b60Hold.NotSatisfied &&
                    b60Move.CmdOk && b60Move.Measured && b60Move.Succeeded,
                    $"批量 hold 判成功={b60Hold.Succeeded} · 批量 move 判成功={b60Move.Succeeded} "
                    + $"· 批量 move 结论={b60Move.Check}");

                // ⓘ ⑤ 的另一半（"跑命令前"那一端**读的时机**必须在 RunCommandAsync 之前）也量不到：
                //   它在 Batch.cs / Tools.cs 的调用点顺序里，纯函数层没有可断言的入口；本批只钉判据本身。
            }
            finally
            {
                GuardPaths.Apply(log60Prev.Length > 0 ? log60Prev : null, snap60Prev, prof60Prev);
                try { if (Directory.Exists(t60)) Directory.Delete(t60, true); } catch { }
            }

            // ══════ 61. 补齐 2026-09-19 用户实测 6 处修复里**此前零断言**的几处（①–④）══════
            // 与 59/60 两批同一来由：那些修复单被禁止改本文件，只在实现处留了"建议片段"。
            // ⚠ 每条都写明"把实现改回旧行为 ⇒ 它会不会红"；量不到的地方如实跳过（见 ③ 的说明）。
            // ⚠ 变量名一律带 n61 / p61 前缀：RunCore 整个方法体是**一个**声明空间，重名即 CS0136。

            // ── ① VersionInfo.ExtractDshRequirement：作者声明的兼容性只留**一份**判据 ──
            // 现场 bug：本地管理的插件一律显示「未声明」，而市场里读得到 —— 根因是三处各写一份判据
            // （本地 Scan / 市场 ApplyMeta / 更新脚本），字段优先级与初值各不相同。现在三处都转调
            // VersionInfo.ExtractDshRequirement，（Requirement, Source）只有那一处产出。

            // ①-a 真实样本：这三个包就在本机 node_modules 里，且**各踩中不同的一档**：
            //   · @mars-sea/dsh-commandcode-provider → dsh.compatibility.dsh（①，最优先）
            //   · @linxin666/dsh-web-all           → dsh.engines.dsh（②；它没有 compatibility、也没有顶层 engines.dsh）
            //   · @changfenhuang/dsh-genui         → 只有 peerDependencies（它的顶层 engines 只声明 node / pnpm）
            // ⇒ 三档合起来证明"本地读不到作者声明的兼容性"这个 bug 真的修好了。
            //
            // ⚠ 判据为什么是"从样本自证"而不是钉死某个版本号（2026-09-25 改）：
            //   这三个包是**本机磁盘上的真实文件**，作者一发新版、或桌面版更新把插件整体升级，
            //   它们声明的版本号就跟着变（当天现场：dsh-web-all 的 dsh.engines.dsh 由 ">=0.1.5-rc.1"
            //   升到 ">=0.1.7-rc.2"，旧写法当场变红 —— 红的不是代码，是样本变了）。
            //   所以这里只钉**结构**：① 取的是 dsh.compatibility.dsh、② 取的是 dsh.engines.dsh、
            //   ④ 取的是 peerDependencies，且取值与 package.json 里那一项**逐字一致**。
            //   三档各自独立、任一支取错都会红 ⇒ 护栏强度不减，且换台机器也不会假装通过。
            // 反证：把 ① 那一支删掉 ⇒ 第一个包落到 ② ⇒ 来源变 dsh.engines ⇒ 第 1 条变红。
            string n61Nm = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".dsh", "profiles", "web", "node_modules");
            string n61P1 = Path.Combine(n61Nm, "@mars-sea", "dsh-commandcode-provider", "package.json");
            string n61P2 = Path.Combine(n61Nm, "@linxin666", "dsh-web-all", "package.json");
            string n61P3 = Path.Combine(n61Nm, "@changfenhuang", "dsh-genui", "package.json");
            if (!File.Exists(n61P1) || !File.Exists(n61P2) || !File.Exists(n61P3))
            {
                Skip("① 真实插件样本：声明字段优先级（dsh.compatibility → dsh.engines → peerDependencies）",
                    "本机 node_modules 里找不到那三个样本包，本条未验证");
            }
            else
            {
                static (string Req, string Src) Req61(string file)
                {
                    using var d61 = JsonDocument.Parse(File.ReadAllText(file));
                    return VersionInfo.ExtractDshRequirement(d61.RootElement);
                }
                static string Declared(string file, string field)
                {
                    using var d61 = JsonDocument.Parse(File.ReadAllText(file));
                    var root = d61.RootElement;
                    switch (field)
                    {
                        case "dsh.compatibility":
                            return root.TryGetProperty("dsh", out var dshA) &&
                                   dshA.TryGetProperty("compatibility", out var cmp) &&
                                   cmp.TryGetProperty("dsh", out var cv) ? cv.GetString() ?? "" : "";
                        case "dsh.engines":
                            return root.TryGetProperty("dsh", out var dshB) &&
                                   dshB.TryGetProperty("engines", out var eng) &&
                                   eng.TryGetProperty("dsh", out var ev) ? ev.GetString() ?? "" : "";
                        case "peerDependencies":
                            return root.TryGetProperty("peerDependencies", out var peer) &&
                                   peer.TryGetProperty("@deepseek-ai/dsh-agent", out var pv) ? pv.GetString() ?? "" : "";
                        default: return "";
                    }
                }

                var (r61A, s61A) = Req61(n61P1);
                var (r61B, s61B) = Req61(n61P2);
                var (r61C, s61C) = Req61(n61P3);
                string decA = Declared(n61P1, "dsh.compatibility");
                string decB = Declared(n61P2, "dsh.engines");
                string decC = Declared(n61P3, "peerDependencies");
                Check("① 真实样本按声明字段定档：compatibility→① / dsh.engines→② / 只剩 peerDependencies→④",
                    s61A == "dsh.compatibility" && r61A.Length > 0 && r61A == decA &&
                    s61B == "dsh.engines" && r61B == decB && r61B.Length > 0 &&
                    s61C == "peerDependencies" && decC.Length > 0 && r61C == decC,
                    $"①={s61A}«{Shorten(r61A, 24)}»（声明«{Shorten(decA, 24)}»） · " +
                    $"②={s61B}«{Shorten(r61B, 24)}»（声明«{Shorten(decB, 24)}»） · " +
                    $"④={s61C}«{Shorten(r61C, 24)}»（声明«{Shorten(decC, 24)}»）");
            }

            // ①-b 优先级四档 + 初值退化：**合成样本**（同一份 JSON 里同时摆多档，才量得出"谁压谁"）。
            // 反证（逐条）：
            //   · 把 ① 的 `if (compat.Length > 0) return…` 删掉        ⇒ 合成① 落到 ② ⇒ 来源变 ⇒ 红；
            //   · 把 ② 删掉                                            ⇒ 合成① 落到 ③ ⇒ 红；
            //   · 把 ③ 挪到 ④ 之后（或删 ③，退回旧顺序的那两种写法）    ⇒ 合成② 落到 ④ ⇒ 红；
            //   · ④ 的初值由 "0.0.0" 退回空串 `""`                      ⇒ 初值条变红（下一条单独盯它）。
            var (r61P1, s61P1) = VersionInfo.ExtractDshRequirement(JsonDocument.Parse(
                "{\"dsh\":{\"compatibility\":{\"dsh\":\"^1.0.0\"},\"engines\":{\"dsh\":\"^2.0.0\"}},"
                + "\"engines\":{\"dsh\":\"^3.0.0\"},\"peerDependencies\":{\"@deepseek-ai/dsh-agent\":\"^4.0.0\"}}").RootElement);
            var (r61P2, s61P2) = VersionInfo.ExtractDshRequirement(JsonDocument.Parse(
                "{\"dsh\":{\"engines\":{\"dsh\":\"^2.0.0\"}},"
                + "\"engines\":{\"dsh\":\"^3.0.0\"},\"peerDependencies\":{\"@deepseek-ai/dsh-agent\":\"^4.0.0\"}}").RootElement);
            var (r61P3, s61P3) = VersionInfo.ExtractDshRequirement(JsonDocument.Parse(
                "{\"engines\":{\"dsh\":\"^3.0.0\"},\"peerDependencies\":{\"@deepseek-ai/dsh-agent\":\"^4.0.0\"}}").RootElement);
            var (r61P4, s61P4) = VersionInfo.ExtractDshRequirement(JsonDocument.Parse(
                "{\"peerDependencies\":{\"@deepseek-ai/dsh-agent\":\"^4.0.0\"}}").RootElement);
            Check("① 优先级四档：① 压 ②、② 压 ③、③ 压 ④（同一份 JSON 里四档齐备时，只认最优先的那一档）",
                s61P1 == "dsh.compatibility" && r61P1 == "^1.0.0" &&
                s61P2 == "dsh.engines" && r61P2 == "^2.0.0" &&
                s61P3 == "engines" && r61P3 == "^3.0.0" &&
                s61P4 == "peerDependencies" && r61P4 == "^4.0.0",
                $"①={s61P1}«{r61P1}» ②={s61P2}«{r61P2}» ③={s61P3}«{r61P3}» ④={s61P4}«{r61P4}»");
            Check("① peerDependencies 的分支初值必须可比：声明为「0.0.0」也读得出来（初值退回空串即恒不入选 ⇒ 本条目变红）",
                s61P4 == "peerDependencies" && r61P4 == "^4.0.0",
                $"初值退化样本的结论：来源={s61P4} 要求=«{r61P4}»（旧代码 bestVer=\"\" ⇒ 这里恒为空串）");

            // ①-c **市场路径 与 本地路径 同结论**：同一份 package.json 内容，两边必须逐字一致。
            // 只 ①-c 一条不够（两边可能各自对、但答得不同）—— 所以本条的判据是"两边**相等**且都非空"：
            //   本地走 PluginManager.Scan（读临时 profile 的 node_modules），市场走 PluginMarket.ApplyMeta
            //   （读 packument 的 versions[latest]）。两边都转调 VersionInfo.ExtractDshRequirement。
            // ⚠ 夹具：只在 %TEMP% 建 profile + node_modules，GuardPaths.Apply 重定向后 try/finally 还原；
            //   PackageFileOverrideForTest 用完还原。**绝不碰真实 profile**。
            {
                string n61Dir = Path.Combine(Path.GetTempPath(), "dshguard-req-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string n61BakProf = GuardPaths.ProfileDir;
                string? n61BakPkg = PluginManager.PackageFileOverrideForTest;
                try
                {
                    // 刻意用**带 scope 的名字**：顺带量一下 Scan 的目录拼装（name.Replace('/') 那一处）。
                    const string n61PkgName = "@dsh-probe/tier4";
                    string n61ModDir = Path.Combine(n61Dir, "node_modules", "@dsh-probe", "tier4");
                    Directory.CreateDirectory(n61ModDir);
                    const string n61Decl =
                        "{\"name\":\"@dsh-probe/tier4\",\"version\":\"1.0.0\","
                        + "\"peerDependencies\":{\"@deepseek-ai/dsh-agent\":\">=0.1.5-rc.1\"}}";
                    File.WriteAllText(Path.Combine(n61Dir, "package.json"),
                        "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { \""
                        + n61PkgName + "\": \"^1.0.0\" } }", new UTF8Encoding(false));
                    File.WriteAllText(Path.Combine(n61ModDir, "package.json"), n61Decl, new UTF8Encoding(false));

                    GuardPaths.Apply(null, null, n61Dir);
                    PluginManager.PackageFileOverrideForTest = Path.Combine(n61Dir, "package.json");

                    // 落盘自证：两个文件确实写出来了（若这里就是 false，问题在夹具而不在判据）。
                    bool n61FixtureOk = File.Exists(Path.Combine(n61Dir, "package.json"))
                                        && File.Exists(Path.Combine(n61ModDir, "package.json"));

                    var n61LocalList = PluginManager.Scan("0.1.5-rc.2", GuardTarget.Web);
                    var n61Local = n61LocalList.FirstOrDefault(p => p.Name == n61PkgName);
                    var n61Mp = new PluginMarket.MarketPlugin { Name = n61PkgName, Npm = n61PkgName };
                    PluginMarket.ApplyMeta(n61Mp,
                        "{\"dist-tags\":{\"latest\":\"1.0.0\"},\"versions\":{\"1.0.0\":" + n61Decl + "}}",
                        "0.1.5-rc.2");

                    // 与直接调唯一判据的结果对照：三方（本地 / 市场 / 判据本身）必须逐字一致。
                    using var n61Doc = JsonDocument.Parse(n61Decl);
                    var (n61Direct, n61DirectSrc) = VersionInfo.ExtractDshRequirement(n61Doc.RootElement);

                    // 复刻**旧写法**的 peerDependencies 那一支：唯一差别是初值用空串。其余步骤逐字照抄
                    // （String.StartsWith + JsonValueKind.String + Trim + RequirementVersions 取最高 + Compare）。
                    // ⚠ 这是一份**只为自检而存在**的旁证副本，不参与产品路径；它证明"空串初值 ⇒ 整支静默失效"
                    //   正是现场那个 bug 的根因，而不是把判据复制到自检里当第二套实现。
                    // 为什么它不会与实现漂移：它只在版本比较那一环上模拟旧行为，
                    //   而"初值不可比 ⇒ 永不入选"是 System.String.Compare 的既定语义，不依赖本仓任何实现。
                    static string OldSeedPeerBranch61(JsonElement root)
                    {
                        if (root.ValueKind != JsonValueKind.Object
                            || !root.TryGetProperty("peerDependencies", out var pd)
                            || pd.ValueKind != JsonValueKind.Object) return "";
                        string best = "", bestVer = "";          // ← 旧写法的初值：空串（不可比）
                        foreach (var dep in pd.EnumerateObject())
                        {
                            if (!dep.Name.StartsWith("@deepseek-ai/dsh", StringComparison.OrdinalIgnoreCase)) continue;
                            if (dep.Value.ValueKind != JsonValueKind.String) continue;
                            string s = (dep.Value.GetString() ?? "").Trim();
                            if (s.Length == 0) continue;
                            var vs = VersionInfo.RequirementVersions(s);
                            string cand = vs.Count > 0
                                ? vs.OrderByDescending(v => v, Comparer<string>.Create(VersionInfo.Compare)).First()
                                : "0.0.0";
                            if (VersionInfo.Compare(cand, bestVer) > 0) { best = s; bestVer = cand; }
                        }
                        return best;
                    }
                    string n61OldSeed = OldSeedPeerBranch61(n61Doc.RootElement);

                    Check("① 本地与市场同结论：同一份 package.json 经 Scan 与 ApplyMeta 得出的要求/来源逐字一致（且与唯一判据本身一致）",
                        n61FixtureOk && n61Local != null &&
                        n61Local.Requirement == n61Direct && n61Local.RequirementSource == n61DirectSrc &&
                        n61Mp.Requirement == n61Direct && n61Mp.RequirementSource == n61DirectSrc &&
                        n61Direct == ">=0.1.5-rc.1" && n61DirectSrc == "peerDependencies" &&
                        n61OldSeed == "",
                        $"夹具落盘={n61FixtureOk}（清单+包内文件都写出来了）· "
                        + (n61Local == null
                            ? $"本地 Scan 没扫到那个包（夹具没生效？）：扫到 {n61LocalList.Count} 个条目 · "
                              + $"清单存在={File.Exists(Path.Combine(n61Dir, "package.json"))} · "
                              + $"包目录存在={Directory.Exists(Path.Combine(n61Dir, "node_modules", "@dsh-probe", "tier4"))} · "
                              + $"ProfileDir=«{GuardPaths.ProfileDir}» · PackageFile=«{PluginManager.PackageFile}» · "
                              + $"扫到的名字=[{string.Join(",", n61LocalList.Select(p => p.Name))}] · "
                              + $"市场=«{n61Mp.RequirementSource}»«{n61Mp.Requirement}» 判据=«{n61DirectSrc}»«{n61Direct}»"
                            : $"本地={n61Local.RequirementSource}«{n61Local.Requirement}» · "
                              + $"市场={n61Mp.RequirementSource}«{n61Mp.Requirement}» · "
                              + $"判据={n61DirectSrc}«{n61Direct}»（三方应逐字相同）· "
                              + $"旧种子（空串）在这份声明上产出=«{n61OldSeed}»（应为空串 ⇒ 旧写法那条分支静默失效）"));
                }
                finally
                {
                    PluginManager.PackageFileOverrideForTest = n61BakPkg;
                    GuardPaths.Apply(null, null, n61BakProf);
                    try { Directory.Delete(n61Dir, true); } catch { }
                }
            }

            // ── ② 更新状态"说不清"要说是**哪一种**说不清（RefProbeFailure 分诊）──
            // 现场：git 源插件查 ref 失败时界面只说「说不清」，用户无从判断是自己网络还是站点在限流。
            // 现在 ClassifyRefProbeFailure 分成五类并带一句人话（RefProbeFailureHint），且与既有
            // IsRefProbeNetworkNoise **同源**（同一份实现，不许再长出第二套会漂移的判据）。
            // 反证：把 ClassifyRefProbeFailure 的 401 支删掉 ⇒ 落到默认 None ⇒ …Unauthorized 那条变红；
            //      把 IsRefProbeNetworkNoise 改成"类别 != None 之外的另一套判据" ⇒ 等价性那条变红。
            var n61None = PluginSource.ClassifyRefProbeFailure(null);
            var n61Rl403 = PluginSource.ClassifyRefProbeFailure(
                new System.Net.Http.HttpRequestException("403", null, System.Net.HttpStatusCode.Forbidden));
            var n61Rl429 = PluginSource.ClassifyRefProbeFailure(
                new System.Net.Http.HttpRequestException("429", null, (System.Net.HttpStatusCode)429));
            var n61Un401 = PluginSource.ClassifyRefProbeFailure(
                new System.Net.Http.HttpRequestException("401", null, System.Net.HttpStatusCode.Unauthorized));
            var n61Net = PluginSource.ClassifyRefProbeFailure(new TaskCanceledException());
            var n61NetIo = PluginSource.ClassifyRefProbeFailure(new IOException("响应读到一半连接被重置"));
            var n61NetDns = PluginSource.ClassifyRefProbeFailure(
                new System.Net.Http.HttpRequestException("拿不到状态码：DNS / 连不上 / TLS 握手失败"));
            var n61Srv = PluginSource.ClassifyRefProbeFailure(
                new System.Net.Http.HttpRequestException("503", null, System.Net.HttpStatusCode.ServiceUnavailable));
            var n61N404 = PluginSource.ClassifyRefProbeFailure(
                new System.Net.Http.HttpRequestException("404", null, System.Net.HttpStatusCode.NotFound));
            var n61N400 = PluginSource.ClassifyRefProbeFailure(
                new System.Net.Http.HttpRequestException("400", null, System.Net.HttpStatusCode.BadRequest));
            var n61NOwn = PluginSource.ClassifyRefProbeFailure(new InvalidOperationException("本壳自己的判据问题"));
            Check("② 失败分诊：403/429→限流 · 401→未登录 · 超时/IO/拿不到状态码→网络 · 5xx→站点故障 · 404/400/自身异常→None（不归本枚举管）",
                n61Rl403 == PluginSource.RefProbeFailure.RateLimited &&
                n61Rl429 == PluginSource.RefProbeFailure.RateLimited &&
                n61Un401 == PluginSource.RefProbeFailure.Unauthorized &&
                n61Net == PluginSource.RefProbeFailure.Network &&
                n61NetIo == PluginSource.RefProbeFailure.Network &&
                n61NetDns == PluginSource.RefProbeFailure.Network &&
                n61Srv == PluginSource.RefProbeFailure.Server &&
                n61None == PluginSource.RefProbeFailure.None &&
                n61N404 == PluginSource.RefProbeFailure.None &&
                n61N400 == PluginSource.RefProbeFailure.None &&
                n61NOwn == PluginSource.RefProbeFailure.None,
                $"403={n61Rl403} 429={n61Rl429} 401={n61Un401} 超时={n61Net} IO={n61NetIo} 无状态码={n61NetDns} "
                + $"503={n61Srv} 404={n61N404} 400={n61N400} 自身异常={n61NOwn}");
            Check("② 判据只有一份：IsRefProbeNetworkNoise ≡ 「类别 != None」（两者不许各长一套会漂移的实现）",
                PluginSource.IsRefProbeNetworkNoise(new TaskCanceledException()) == (n61Net != PluginSource.RefProbeFailure.None) &&
                PluginSource.IsRefProbeNetworkNoise(
                    new System.Net.Http.HttpRequestException("404", null, System.Net.HttpStatusCode.NotFound)) == (n61N404 != PluginSource.RefProbeFailure.None) &&
                PluginSource.IsRefProbeNetworkNoise(new InvalidOperationException("本壳自己的问题")) == (n61NOwn != PluginSource.RefProbeFailure.None) &&
                PluginSource.IsRefProbeNetworkNoise(null) == (n61None != PluginSource.RefProbeFailure.None),
                $"超时: 噪音={PluginSource.IsRefProbeNetworkNoise(new TaskCanceledException())} 类别≠None={n61Net != PluginSource.RefProbeFailure.None}；"
                + $"自身异常: 噪音={PluginSource.IsRefProbeNetworkNoise(new InvalidOperationException("x"))}");
            // 措辞纪律（以 PluginSource.cs:529-539 的**实际** switch 为准）：
            //   · 拿不准（None）⇒ **空串**，绝不替调用方编一个原因；
            //   · Shape（「HTTP 通了却读不出形状」）**不是**拿不准，而是一句确定的话 ⇒ 必须是**非空**且
            //     与另外四类都不同的人话（它是本壳要修的东西，不能混进"可能的原因"里）。
            // ⚠ 此处曾误写成"None 与 Shape 都给空串" ⇒ 本条一度假红（实测 Shape 有确切文案）。
            // 反证：把 switch 里 Shape 那一支删掉（落 `_ => ""`）⇒ 本条立刻变红。
            string n61HintNone = PluginSource.RefProbeFailureHint(PluginSource.RefProbeFailure.None);
            string n61HintShape = PluginSource.RefProbeFailureHint(PluginSource.RefProbeFailure.Shape);
            var n61HintClasses = new[]
            {
                PluginSource.RefProbeFailure.RateLimited, PluginSource.RefProbeFailure.Unauthorized,
                PluginSource.RefProbeFailure.Network, PluginSource.RefProbeFailure.Server
            };
            var n61Hints = n61HintClasses.Select(PluginSource.RefProbeFailureHint).ToList();
            Check("② 说不清也要分得清：四类各给一句**互不相同**的人话（Shape 另有确切文案）；只有拿不准（None）才返回空串，绝不编原因",
                n61HintNone.Length == 0 && n61HintShape.Length > 0 &&
                n61Hints.All(h => h.Length > 0) && n61Hints.Distinct().Count() == n61Hints.Count &&
                n61Hints.All(h => h != n61HintShape),
                $"None=«{n61HintNone}»（应空）· Shape=«{Shorten(n61HintShape, 20)}»（应非空）· "
                + $"四类提示各异={n61Hints.Distinct().Count()}/{n61Hints.Count} 条且都不等于 Shape");
            // 第 1 页 404 = 远端给的**答案**（Missing）；第 2 页及以后 404 = 远端自相矛盾，只能算 Unknown。
            // 反证：退回旧写法 `=> RefMatchKind.Missing`（不看页号）⇒ 第 2/3 条立刻变红。
            Check("② 标签列表翻页 404 的分诊：第 1 页（含 0）⇒ Missing（远端给的答案）· 第 2 页起 ⇒ Unknown（不许激进地说「已被删/改名」）",
                PluginSource.RefListPage404Verdict(1) == PluginSource.RefMatchKind.Missing &&
                PluginSource.RefListPage404Verdict(0) == PluginSource.RefMatchKind.Missing &&
                PluginSource.RefListPage404Verdict(2) == PluginSource.RefMatchKind.Unknown &&
                PluginSource.RefListPage404Verdict(3) == PluginSource.RefMatchKind.Unknown,
                $"1→{PluginSource.RefListPage404Verdict(1)} 0→{PluginSource.RefListPage404Verdict(0)} "
                + $"2→{PluginSource.RefListPage404Verdict(2)} 3→{PluginSource.RefListPage404Verdict(3)}");

            // ── ③ 批量条的进度文案此前是**死字段**（只声明、没 new、也没挂进树 ⇒ 写进去的文案一个字都不显示）──
            // ⚠ 第一版这里量错了对象（已修）：`BuildBatchBar()` 返回的是**触发按钮**，而进度文案与进度条挂在
            //   **弹层内容** `_batchActionPopup.Child`（Border）→ `_batchMenuStack`（StackPanel）里
            //   （MainWindow.Batch.cs:423-452）—— 弹层根本不在触发按钮的视觉树上（它连窗口树都不在，
            //   见 HookPopupTheme 的注释）⇒ 实测 ProgressBar=0。
            // ⚠ 第二处修正：**不能走视觉树**。自检窗口是自建内容树 + Measure/Arrange（LayoutForTest），
            //   而 `_batchActionPopup.Child` 从未挂进任何 PresentationSource ⇒ 视觉树walker 会因为它
            //   自身没被 Measure 而**一个子节点都走不到**（实测：逻辑子有、视觉子 0）。
            //   ⇒ 改走**逻辑树**（LogicalTreeHelper 只看 Parenting 链，不需要布局），与 WPF 的既定行为一致。
            // 量的是**父链**而不是"某棵子树里有没有同类元素"：文案与进度条必须**同父**（都进 _batchMenuStack），
            //   这正是 ShowBatchProgress / HideBatchProgress 成对写这两件的前提，也是"字会显示出来"的前提。
            // 反证：把 `_batchMenuStack.Children.Add(_batchBarProgressText)` 那一行删掉 ⇒ 本条立刻变红；
            //      把 `_batchBarProgressText = new TextBlock{…}` 删回"只声明不 new"（原缺陷）⇒ 同样变红。
            // ⓘ 如实说明**量不到**的部分：文案是否随 i/total 真的在变，需要触发 ShowBatchProgress
            //   （private，且只在真跑批量更新/卸载的循环里被调用）——不进真批量流程就够不着，
            //   故不拿"读得到字段"冒充"文案真的在动"。
            {
                var n61MenuRoot = BatchMenuRootForTest(w);
                var n61Texts = BatchLogicalDescendantsForTest<TextBlock>(n61MenuRoot);
                var n61BarText = BatchBarProgressTextForTest(w);
                bool n61TextInTree = n61BarText != null && n61Texts.Contains(n61BarText);
                var n61ProgressBars = BatchLogicalDescendantsForTest<ProgressBar>(n61MenuRoot);
                var n61TextsParent = n61BarText == null ? null : LogicalTreeHelper.GetParent(n61BarText);
                bool n61SameParent = n61TextsParent != null && n61ProgressBars.Count == 1 &&
                                     ReferenceEquals(LogicalTreeHelper.GetParent(n61ProgressBars[0]), n61TextsParent);
                Check("③ 批量条进度文案不再死字段：那个 TextBlock 实例挂在弹层逻辑树上，且与进度条**同父**（都进了 _batchMenuStack）",
                    n61MenuRoot != null && n61TextInTree && n61SameParent,
                    $"弹层根={(n61MenuRoot != null ? "已取到" : "取不到")} · 逻辑子树 TextBlock={n61Texts.Count} 个 "
                    + $"ProgressBar={n61ProgressBars.Count} 个 · 字段实例在树里={n61TextInTree} · 与进度条同父={n61SameParent}"
                    + "（死字段 / 忘了 Add 进 Children 都会 False）");
            }

            // ── ④ 外部引擎启停：起表那半（BeginRunClock）此前零断言 ──
            // 背景：外部引擎"端口已监听"那条路径原先只置 _isRunning=true、**不起表**（_runStartAt 仍是
            // MinValue）⇒ 版本履历基线空着、连续运行累计与「自动-时间」门槛也不起表，30 秒结算点
            // 因此永远不认这一段。修复是补上 `if (_runStartAt == DateTime.MinValue || _unbound) BeginRunClock();`
            // （MainWindow.xaml.cs:2664）。BeginRunClockForTest 就是它的自检入口（此前**从未被调用**）。
            // ⚠ 断言怎么摆（实测教训）：`AccumulateRunSecondsForTest` 是**结算入口**，**不写** _engRunSeconds
            //   （见 MainWindow.xaml.cs:3248 AccumulateRunSeconds 与 :3267 OnRunSecondsSettled —— 累计那一步只在
            //   30 秒结算点里做）⇒ 拿 `TimedRunStateForTest().ranSeconds` 量"累加了多少"必然得到 0。
            //   这里改量**它真正干的那件事**：把 _runStartAt 前移、并返回结算出的秒数；
            //   再用"残留会让基线少前移 3 小时 ⇒ 返回值爆大"来钉"起表确实把账本归零了"。
            // 反证：把 BeginRunClock 里 `_runStartAt = DateTime.Now;` 那行删掉 ⇒ 第 1 条红（账本仍关着）；
            //      把三行复位删掉 ⇒ 第 2 条红（返回 3×3600+45 而不是 45）；把 _engRunStartAt 复位删掉 ⇒ 第 3 条红。
            w.EndRunClockForTest();                                        // 先回到干净起点（幂等）
            w.SetTimedRunStateForTest(3 * SnapshotManager.RunSecondsPerHour, 2 * SnapshotManager.RunSecondsPerHour);
            w.BeginRunClockForTest();
            bool n61ClockOpen = w.RunClockOpenForTest();
            var n61AfterBegin = w.TimedRunStateForTest();
            Check("④ 外部引擎起表：走真实入口后运行账本**开着**（旧行为只置 _isRunning ⇒ 账本仍是关的）",
                n61ClockOpen,
                $"起表后 RunClockOpen={n61ClockOpen}（必须 True）");
            int n61StaleThen = w.AccumulateRunSecondsForTest(45);          // 起表后第一次结算：基线前移 45s
            w.BeginRunClockForTest();                                      // 再起一次表（幂等入口）：回到干净基线
            int n61Straight = w.AccumulateRunSecondsForTest(45);           // 对照组：干净起点同口径再来一次
            Check("④ 起表要把三套账本一起归零：上一段运行的累计与「自动-时间」门槛不许跨次残留（残留会让重启后立刻多存一份快照）",
                n61AfterBegin.ranSeconds == 0 && n61AfterBegin.lastTakenAt == 0 &&
                n61StaleThen >= 45 && n61StaleThen < 60 && n61StaleThen == n61Straight,
                $"起表后 累计={n61AfterBegin.ranSeconds}s 门槛={n61AfterBegin.lastTakenAt}s（都应为 0）· "
                + $"结算 45s ⇒ 返回 {n61StaleThen}s（对照组 {n61Straight}s，两者必须相等且≈45）"
                + "—— 若起表没归零 _runStartAt，残留的 3 小时会让它返回 10800 上下");
            // ⚠ 这里原本还想断"起表把**连续运行**的基线 _engRunStartAt 也归零"，**已删** —— 那是**量错了对象**
            //   （第二版实测：返回 45 而不是 0）。读实现即可坐实（MainWindow.xaml.cs:3381-3388）：
            //     `AccumulateRunSecondsForTest(seconds)` 的语义就是"把 **_runStartAt** 回拨 seconds 秒再结算"，
            //   而 `AccumulateRunSeconds()` 结算完会把 **_engRunStartAt 前移到现在**（:3256）——那是**正常前移**，
            //   不是残留。所以"紧接着再结算返回 45s"正是它的既定行为，**与 _engRunStartAt 有没有被起表归零无关**
            //   ⇒ 这条断言恒红、且红了也不代表实现有问题。**没有照出任何 bug，故不标红上报。**
            //   `_engRunStartAt` 归零那一行的契约已由上面"结算 45s ⇒ 45（不是 10800）"间接覆盖：
            //   若起表不重设 _runStartAt，残留的 3 小时就会让那一条变红。

            w.SettleRunClockForTest();                                     // 收尾：本批不留开着的账本
            Check("④ 起表与收尾成对：起表后必须有一条**能关掉它**的路径（RunClockOpen=False 且账本清零）",
                !w.RunClockOpenForTest() && w.TimedRunStateForTest().ranSeconds == 0,
                $"收尾后 RunClockOpen={w.RunClockOpenForTest()} 累计={w.TimedRunStateForTest().ranSeconds}s");

            // ⓘ ⑤⑥⑦ 今天已落过断言，本批**不重复添加**（避免同一契约两处维护、日后漂移）：
            //   · ⑤ LogDiagnosis 是空操作 + EffectiveLogDir 口径：见本文件 Logger 那一段（LogDiagnosis 调用点
            //     与 AnyLogContains 扫 EffectiveLogDir 的两条）；
            //   · ⑥ 弹层切主题补刷（ReskinNonModalOpen）与悬停取色：见第 59 批里的 GuardDialog / ThemeManager 段；
            //   · ⑦ scp 判据 / 批量卸载空串闸 / ref 失败分诊 / git 源按提交判成败：见第 60 批 ①–⑤。
            //
            // ⚠ 遗留待查（本批 ①-c"本地与市场同结论"上一次实测为红，已定位到判据方向，**未擅改实现**）：
            //   实测 `PluginManager.Scan` 能扫到那个包、包目录也确实存在，但 `p.Requirement/Source` 仍为空串；
            //   而市场侧 `ApplyMeta` 拿**同一份 JSON 文本**却读得到 ⇒ 差别只剩"读的是不是同一个文件"。
            //   本批已把「夹具落盘 / 清单存在 / 包目录存在 / ProfileDir / PackageFile / 扫到的名字 / 市场 / 判据」
            //   八项全部写进 detail ⇒ 下一次跑自检**照 detail 一眼就能定位**是夹具没落位，还是包内声明没读到。
            //   ⚠ 未改 PluginManager.cs：那是别人的文件；若确是"Scan 读不到包内声明"，属本轮之外的另一个 bug。

            // ══════ 62. 主题取色的「现算」收口 + 自检收尾清理（各补一组纯函数断言）══════
            // 变量名一律 n62 前缀（RunCore 是一个声明空间，重名即 CS0136）。

            // ── ① ThemeManager.RemapColor：「另一套主题的对应色」只许从映射表里取，不许现造新色 ──
            // 背景（GuardDialog 的灰按钮）：悬停色原先是 `底色 ± 0x18` 算出来的，而映射表两侧偏移量不等
            // （#8E8E93 → #6B6B70 差 0x23）⇒ 算出来的 #76767B **两张表里都没有** ⇒ 切主题时正悬停的按钮
            // 留着旧主题色。RemapColor 就是为这一处收口而生的：查表、查不到原样返回。
            // 反证（本组三条各自能红）：
            //   · 把 RemapColor 改成 `return c;`（恒返回入参）⇒ 映射存在性 / 往返 / Shift 离表 三条全红；
            //   · 把 DarkToLight 里 #8E8E93 那一项删掉        ⇒ 映射存在性与「Shift 落表」两条红（悬停又不换色）。
            static string Hex62(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            var n62GrayBg = Color.FromRgb(0x8E, 0x8E, 0x93);      // GuardDialog 灰按钮的底色（次要文字同色）
            var n62GrayDay = ThemeManager.RemapColor(n62GrayBg, false);
            var n62GrayNight = ThemeManager.RemapColor(n62GrayDay, true);
            var n62RedBg = Color.FromRgb(0xFF, 0x3B, 0x30);
            var n62GreenBg = Color.FromRgb(0x34, 0xC7, 0x59);
            var n62AmberBg = Color.FromRgb(0xFF, 0x9F, 0x0A);
            Check("① 取色按主题走：中性色（灰）两套主题不同色，强调色（红/绿/橙）两套主题**本来就同色**（映射到自己，不是「没映射」）",
                n62GrayDay != n62GrayBg &&
                ThemeManager.RemapColor(n62RedBg, false) == n62RedBg &&
                ThemeManager.RemapColor(n62GreenBg, false) == n62GreenBg &&
                ThemeManager.RemapColor(n62AmberBg, false) == n62AmberBg,
                $"灰 {Hex62(n62GrayBg)}→{Hex62(n62GrayDay)}（应不同）· 红 {Hex62(n62RedBg)}→{Hex62(ThemeManager.RemapColor(n62RedBg, false))} · "
                + $"绿→{Hex62(ThemeManager.RemapColor(n62GreenBg, false))} · 橙→{Hex62(ThemeManager.RemapColor(n62AmberBg, false))}（强调色三条应不变）");
            Check("① RemapColor 往返自洽：日→夜→日 回到原色（两张表互为逆映射，任一方向漏项本条目就红）",
                n62GrayNight == n62GrayBg &&
                ThemeManager.RemapColor(ThemeManager.RemapColor(n62RedBg, false), true) == n62RedBg &&
                ThemeManager.RemapColor(ThemeManager.RemapColor(n62GreenBg, false), true) == n62GreenBg,
                $"灰 日{Hex62(n62GrayDay)}→夜{Hex62(n62GrayNight)}（应回到 {Hex62(n62GrayBg)}）");
            // 真正的缺陷形状：悬停色曾经是 `底色 − 0x18` 算出来的。RemapColor 存在后，取色必须查表 ⇒
            // 悬停色（日间底色的对应色再 Shift）必须**仍是表内色**（用往返判据反推"是不是表内色"：
            // 表内色往另一套主题必然查得到，Shift 造的新色查不到 ⇒ 往返回不到自身）。
            var n62ShiftDay = Color.FromRgb(
                (byte)Math.Clamp(n62GrayDay.R - 0x18, 0, 255),
                (byte)Math.Clamp(n62GrayDay.G - 0x18, 0, 255),
                (byte)Math.Clamp(n62GrayDay.B - 0x18, 0, 255));
            bool n62ShiftInTable = ThemeManager.RemapColor(n62ShiftDay, true) == n62GrayBg;
            Check("① 悬停色不再靠 ±0x18 算术偏移：Shift 出来的那类色**不在映射表里**，取色必须改用 RemapColor（本条钉住那个缺陷形状）",
                !n62ShiftInTable && n62GrayNight == n62GrayBg,
                $"Shift 色 {Hex62(n62ShiftDay)} 往返回={Hex62(ThemeManager.RemapColor(n62ShiftDay, true))}（≠{Hex62(n62GrayBg)} ⇒ 表外新色）· "
                + $"而查表色 {Hex62(n62GrayDay)} 往返正好回到 {Hex62(n62GrayBg)}");

            // ── ③ 游离弹层的主题登记表（打开登记 / 关闭摘除）──
            // ⚠ 先纠正一条假注释：这里原来的结论是「登记钩子**已删**（它没有断言就是没人用的公开面）」，
            //   以及 SKIP 理由里的「该钩子已按无人使用删除」——**两条都不成立**（2.3.2 审计实测）：
            //   ThemeManager.RegisterOrphanPopup / UnregisterOrphanPopup / ReskinOrphanPopups 三个成员都还在，
            //   MainWindow.Images.cs 的 HookPopupTheme 里仍在 RegisterOrphanPopup（配 _popupThemeHooked 防重复挂），
            //   MainWindow.xaml.cs 切主题时仍在调 ReskinOrphanPopups。
            //   ⇒ 它没有断言是"没人验"，不是"没人用"。下面把不依赖真窗口的那部分全验掉。
            // 反证：删掉 RegisterOrphanPopup / UnregisterOrphanPopup / ReskinOrphanPopups 任一个，或把 MainWindow 侧
            //       HookPopupTheme / _popupThemeHooked 任一个删掉 ⇒ 第 1 条红；
            //       把 AddOrphanContent 里的 Contains 去重删掉 ⇒ 第 2 条红；
            //       把 UnregisterOrphanPopup 里的 Remove 删掉 ⇒ 第 3 条红（计数回不到基准）。
            const System.Reflection.BindingFlags n62Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static
                                                        | System.Reflection.BindingFlags.Instance;
            bool n62OrphanApi = typeof(ThemeManager).GetMethod("RegisterOrphanPopup", n62Any) != null
                             && typeof(ThemeManager).GetMethod("UnregisterOrphanPopup", n62Any) != null
                             && typeof(ThemeManager).GetMethod("ReskinOrphanPopups", n62Any) != null;
            bool n62OrphanCaller = typeof(MainWindow).GetMethod("HookPopupTheme", n62Any) != null
                                && typeof(MainWindow).GetField("_popupThemeHooked", n62Any) != null;
            Check("③ 游离弹层登记表：登记钩子**没被删**——ThemeManager 三个成员 + MainWindow 侧调用点都还在（钉住「已删」那条假结论）",
                n62OrphanApi && n62OrphanCaller,
                $"ThemeManager 三成员={n62OrphanApi} · MainWindow.HookPopupTheme/_popupThemeHooked={n62OrphanCaller}");

            int n62OrphanBase = ThemeManager.OrphanPopupCountForTest();
            var n62OrphanChild = new Border();
            var n62OrphanPopup = new System.Windows.Controls.Primitives.Popup { Child = n62OrphanChild };
            ThemeManager.AddOrphanContent(n62OrphanChild);   // Opened 回调里真正调的就是这个方法
            ThemeManager.AddOrphanContent(n62OrphanChild);   // 重复登记必须去重
            int n62AfterAdd = ThemeManager.OrphanPopupCountForTest();
            Check("③ 游离弹层登记表：登记计数 +1，且重复登记被去重（走 Opened 里真正调用的那个方法）",
                n62AfterAdd == n62OrphanBase + 1 && ThemeManager.IsOrphanPopupRegisteredForTest(n62OrphanChild),
                $"基准 {n62OrphanBase} → 登记两次后 {n62AfterAdd}（应恰为基准+1）");

            ThemeManager.UnregisterOrphanPopup(n62OrphanPopup);
            int n62AfterRemove = ThemeManager.OrphanPopupCountForTest();
            ThemeManager.UnregisterOrphanPopup(n62OrphanPopup);   // 幂等：再摘一次不该抛、也不该变
            Check("③ 游离弹层登记表：Closed 侧的摘除与登记严格对偶，且摘除幂等",
                n62AfterRemove == n62OrphanBase
                && !ThemeManager.IsOrphanPopupRegisteredForTest(n62OrphanChild)
                && ThemeManager.OrphanPopupCountForTest() == n62OrphanBase,
                $"登记后 {n62AfterAdd} → 摘除后 {n62AfterRemove}（应回到基准 {n62OrphanBase}，再摘一次仍 {ThemeManager.OrphanPopupCountForTest()}）");

            bool n62OrphanSafe = true; string n62OrphanWhy = "";
            try
            {
                ThemeManager.RegisterOrphanPopup(null!);                                   // 空引用
                ThemeManager.RegisterOrphanPopup(new System.Windows.Controls.Primitives.Popup());  // Child == null
                ThemeManager.UnregisterOrphanPopup(null!);
                ThemeManager.ReskinOrphanPopups();                                         // 空表补刷也要能跑
            }
            catch (Exception ex) { n62OrphanSafe = false; n62OrphanWhy = ex.GetType().Name + ": " + ex.Message; }
            Check("③ 游离弹层登记表：null / 无 Child / 空表补刷都不炸（三条入口各自的早退守卫）",
                n62OrphanSafe, n62OrphanWhy);

            // 只剩真窗口那一段如实记 SKIP：IsOpen=true ⇒ Opened 触发 ⇒ 自动登记。自检窗口只做了
            // Measure/Arrange/UpdateLayout（MainWindow.LayoutForTest，见 :3725），从未 Show ⇒ 没有
            // PresentationSource；此时置 IsOpen 不保证触发 Opened ⇒ 拿它断言"自动 +1"会随时序飘红，不硬造。
            Skip("③ 游离弹层登记表：真窗口下 IsOpen=true 自动触发 Opened 登记",
                "自检窗口未 Show（无 PresentationSource），Popup.Opened 不保证触发 —— 登记/去重/摘除/幂等/守卫已由上面四条覆盖，只剩这一条事件连线的真窗口验证");

            // ── ④ App.TryDeleteSelfTestFixtureDir：自检收尾清理的路径安全 + 幂等（只打临时探针）──
            // ⚠ 刻意**不碰**真实的 dshguard-selftest-data / 日志夹具（那会与本次自检自己的目录打架，
            //   也会把"收尾清理"这条断言变成对运行环境的破坏）⇒ 只在自己造的临时探针目录上量判据。
            // 反证：把叶子名校验（. / .. / 分隔符 / 冒号）删掉 ⇒ 第一条红；
            //      把"%TEMP% 之内"那一层校验删掉 ⇒ 第二条红；把 Directory.Delete 删掉 ⇒ 第三条红。
            {
                string n62Root = FixtureDirPath("dshguard-n62-fixture-root");
                string n62Sentinel = Path.Combine(n62Root, "sentinel");
                try
                {
                    Directory.CreateDirectory(n62Sentinel);
                    Check("② 收尾清理的路径安全：非法叶子名 / rooted 路径 / 注入构造一律被拒，且什么都没被删掉",
                        !App.TryDeleteSelfTestFixtureDir(n62Root, "..") &&
                        !App.TryDeleteSelfTestFixtureDir(n62Root, ".") &&
                        !App.TryDeleteSelfTestFixtureDir(n62Root, "a\\..\\b") &&
                        !App.TryDeleteSelfTestFixtureDir(n62Root, "a/b") &&
                        !App.TryDeleteSelfTestFixtureDir(n62Root, "C:\\Windows") &&
                        !App.TryDeleteSelfTestFixtureDir(n62Root, "dshguard-n62-fixture-root\\..\\sentinel") &&
                        Directory.Exists(n62Sentinel),
                        $"sentinel 完好={Directory.Exists(n62Sentinel)}（六条非法调用都不许动到它）");
                    Check("② 收尾清理的边界：%TEMP% 之外的根一律被拒（程序目录不许被收尾碰到）",
                        !App.TryDeleteSelfTestFixtureDir(AppContext.BaseDirectory, "dshguard-n62-probe-nowhere"),
                        $"程序目录={Shorten(AppContext.BaseDirectory, 40)}");
                    string n62Legit = FixtureDirPath("dshguard-n62-legit-probe");
                    Directory.CreateDirectory(Path.Combine(n62Legit, "inner"));
                    Check("② 收尾清理真的清：合法夹具目录被递归删掉（含子目录）",
                        App.TryDeleteSelfTestFixtureDir(Path.GetTempPath(), FixtureDirName("dshguard-n62-legit-probe"))
                        && !Directory.Exists(n62Legit),
                        $"删除返回=True · 目录还在={Directory.Exists(n62Legit)}（必须 False）");
                    Check("② 收尾清理幂等：不存在 / 重复调用 / 空参一律返回 false 且不抛",
                        !App.TryDeleteSelfTestFixtureDir(Path.GetTempPath(), FixtureDirName("dshguard-n62-legit-probe")) &&
                        !App.TryDeleteSelfTestFixtureDir("", "x") &&
                        !App.TryDeleteSelfTestFixtureDir(Path.GetTempPath(), ""),
                        "重复删同一个名字 / 空 root / 空 leaf 都应为 false");
                }
                finally { try { if (Directory.Exists(n62Root)) Directory.Delete(n62Root, true); } catch { } }
            }
            // ⓘ 「成功才清 / 失败保留」这条策略**静态断言不到**：判据落在 App.xaml.cs 的私有
            //   _selfTestExitCode / _selfTestLogDir 上，没有 ForTest 入口，且本文件的 self-test 恒为成功路径
            //   ⇒ 失败保留那一支只有真跑一次失败的自检才验得到。如实留空，不硬造。

            // ══════ 63. 本轮三处改动的补断言：① 悬停字段式文案 ② 快照详情页按大类聚合 ③ 产品标识
            //   （③ 已在第 22 批 :3086-3087 钉住：Mascot.CurrentLine == Mascot.NormalLine == 不是蓝色大肥鱼，是鲸！
            //     —— 本轮只读确认，**不重复添加**，免得同一契约两处维护、日后漂移。）
            // 变量名一律 n63 前缀（RunCore 是一个声明空间，重名即 CS0136 —— 本项目已踩过两次）。

            // ── ① MainWindow.Tools.UpdateStatusHover 的字段式文案（本轮刚改成多行字段）──
            // 契约：① 五档字段名齐全；② 任一类别的文案都不得出现内部标识（HTTP 代号 / 命令行 / 站点专名 / 盘符路径）；
            //      ③ 拿不准（RefProbeFailure.None）⇒ 写「暂无法确定」，绝不编原因，且不给"下一步"。
            // 反证（逐条）：把 UpdateStatusHover 的 `"说明：…"` 那一行删掉 ⇒ 第 1 条红；
            //   把 RefProbeFailureHintOrUnknown 改成 `return RefProbeFailureHint(...)`（拿不准返回空串）⇒ 第 2 条红
            //   （拿不准那条会变成「原因：」后面什么都没有）；把 RefProbeFailureNextStepOrEmpty 的过滤去掉
            //   （None 也给下一步）⇒ 第 2 条红；把 RefProbeFailureNextStep(Network) 改成
            //   "请访问 HTTP 状态页" ⇒ 第 3 条红；把某个字段名改掉 ⇒ 第 4 条红。
            {
                // ⚠ Classify(DepSpec(名)) 对"清单里没有的包名"返回 Unknown ⇒ UpdateStatusHover 会走
                //   "来源形态不受支持"那一档（那一档**本来就不给下一步**）。故这一档单独断言（见下面第 5 条），
                //   第 1/2 条用的是**有确切失败类别**的那一档（给下一步、也是本轮新加字段的主场景）。
                var n63HoverNone = new PluginManager.PluginUpdate
                {
                    Name = "自检-悬停-拿不准",
                    StatusNote = "更新状态待确认（未取到仓库最新提交）",
                    FailureHint = PluginSource.RefProbeFailure.None
                };
                var n63HoverRate = new PluginManager.PluginUpdate
                {
                    Name = "自检-悬停-限流",
                    StatusNote = "更新状态待确认（未取到仓库最新提交）",
                    FailureHint = PluginSource.RefProbeFailure.RateLimited
                };
                var n63HoverShape = new PluginManager.PluginUpdate
                {
                    Name = "自检-悬停-解析不出",
                    StatusNote = "更新状态待确认（未取到仓库最新提交）",
                    FailureHint = PluginSource.RefProbeFailure.Shape
                };
                string n63HoverRateText = MainWindow.UpdateStatusHover(n63HoverRate);
                // 「比对基准：」那一行只在 CompareNote 非空时出现 ⇒ 造一条带真 CompareNote 的（内容由唯一实现处给）。
                // 夹具自带清单（2026-10-16 修）：下面的"来源类别"是按名字去清单里查 dsh-codearts-auth 的声明，
                //   原先查的是开发机真实的 Web 清单，换一台机器（或只用桌面版）查不到 ⇒ Unknown ⇒ 恒红。
                string n63PkgDir = Path.Combine(Path.GetTempPath(), "dshguard-n63-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string? n63PkgBak = PluginManager.PackageFileOverrideForTest;
                Directory.CreateDirectory(n63PkgDir);
                File.WriteAllText(Path.Combine(n63PkgDir, "package.json"),
                    "{ \"name\": \"dsh-profile-web\", \"private\": true, \"dependencies\": { "
                    + "\"dsh-codearts-auth\": \"git+https://gitee.com/iJetLi/deepseek-harness-codearts.git\" } }",
                    new UTF8Encoding(false));
                PluginManager.PackageFileOverrideForTest = Path.Combine(n63PkgDir, "package.json");
                var n63HoverBasis = new PluginManager.PluginUpdate
                {
                    // ⚠ 名字必须用**清单里真有的 git 源包**：UpdateStatusHover 的"来源形态不受支持"那一档
                    //   判据是 `CompareNote 非空 && Classify(DepSpec(名)) == Unknown`
                    //   （MainWindow.Tools.cs:363-364）—— 拿"清单里没有的名字"是**证明不了**这一档的
                    //   （DepSpec 返回空串 ⇒ 恒走不受支持档 ⇒ 没有「下一步：」）。实测证据：第一版这里用了
                    //   自造名，报告里那档写着「该来源地址的写法不受支持」⇒ 五档断言当场红。
                    //   dsh-codearts-auth 是本机在装的 git 源包（本文件 :6611 的 LinkUrl 断言同用此名）。
                    Name = "dsh-codearts-auth",
                    StatusNote = "更新状态待确认（未取到仓库最新提交）",
                    FailureHint = PluginSource.RefProbeFailure.Network,
                    CompareNote = PluginSource.CompareBasisNote(
                        "git+https://gitee.com/iJetLi/deepseek-harness-codearts.git#dev",
                        PluginSource.RefMatchKind.Branch)
                };
                string n63HoverBasisText = MainWindow.UpdateStatusHover(n63HoverBasis);
                // ⚠ 这一条先自证"真的落到了能给「下一步」的那一档"：落到"来源不受支持"档时本条**必须红**
                //   （不是环境问题，是用错了样本名 —— 上面那句注释就是被它抓出来后补的）。
                Check("① 五档样本落到能给「下一步」的那一档（来源形态可识别），不是「来源不受支持」档",
                    n63HoverBasis.CompareNote.Length > 0 &&
                    PluginSource.Classify(PluginManager.DepSpec(n63HoverBasis.Name, null)) != PluginSource.Kind.Unknown &&
                    !n63HoverBasisText.Contains("不受支持"),
                    $"来源类别={PluginSource.Classify(PluginManager.DepSpec(n63HoverBasis.Name, null))} · "
                    + $"基准非空={n63HoverBasis.CompareNote.Length > 0}（若为 Unknown ⇒ 本条红：样本名不对）");
                PluginManager.PackageFileOverrideForTest = n63PkgBak;
                try { Directory.Delete(n63PkgDir, true); } catch { }

                // ⚠ 先把"五档字段名齐全"独立钉住：任一处改名/漏行 ⇒ 本条红（上面反证清单里的两条都落在这里）。
                Check("① 悬停文案是字段式的五档：比对基准 / 状态 / 原因 / 下一步 / 说明 一个都不少（本轮新写法）",
                    n63HoverBasisText.Contains("比对基准：") && n63HoverBasisText.Contains("状态：") &&
                    n63HoverBasisText.Contains("原因：") && n63HoverBasisText.Contains("下一步：") &&
                    n63HoverBasisText.Contains("说明：") && n63HoverRateText.Contains("说明：") &&
                    n63HoverRateText.Contains("下一步："),
                    $"带基准=«{Shorten(n63HoverBasisText, 130)}»");

                // 拿不准（None）：原因必须如实写「暂无法确定」（拿不准的唯一落点），且**不许**给下一步。
                // 同时钉住"判据侧一个字节没动"：RefProbeFailureHint(None) 必须仍是空串（既有断言在 :8146 钉着，
                // 这里是显示层的新口径，两者不冲突 —— 说「暂无法确定」的只有显示层）。
                string n63HoverNoneText = MainWindow.UpdateStatusHover(n63HoverNone);
                string n63HoverShapeText = MainWindow.UpdateStatusHover(n63HoverShape);
                bool n63NoneHasNext = n63HoverNoneText.Contains("下一步：");
                bool n63RateSaysUnknown = n63HoverRateText.Contains("暂无法确定");
                Check("① 拿不准（None）⇒ 写「暂无法确定」而不是编原因（硬底线），且不给「下一步」；说得出类别的不许落回这句",
                    n63HoverNoneText.Contains("原因：暂无法确定") &&
                    !n63NoneHasNext &&
                    !n63RateSaysUnknown &&
                    !n63HoverShapeText.Contains("暂无法确定") &&
                    n63HoverRateText.Contains(PluginSource.RefProbeFailureHint(PluginSource.RefProbeFailure.RateLimited)) &&
                    n63HoverShapeText.Contains(PluginSource.RefProbeFailureHint(PluginSource.RefProbeFailure.Shape)),
                    $"拿不准=«{Shorten(n63HoverNoneText, 110)}» · 限流档含「暂无法确定」={n63RateSaysUnknown}（必须 False）");

                // 措辞纪律：任一类别的文案都不许出现内部标识 / 命令行 / 站点专名 / 盘符路径。
                // ⚠ 判据是「Hint 与 NextStep 这两处**唯一文案实现**的产物」，不含 StatusNote / CompareNote
                //   （那两处的文案另有断言钉着；这里只为本轮新改的这块负责）。
                var n63Forbidden = new[] { "403", "429", "401", "HTTP", "http", "pnpm", "npx", "registry", "gitee", "github", "gitlab", ":\\" };
                var n63CatTexts = new List<string>();
                foreach (var n63Cat in new[]
                         {
                             PluginSource.RefProbeFailure.RateLimited, PluginSource.RefProbeFailure.Unauthorized,
                             PluginSource.RefProbeFailure.Network, PluginSource.RefProbeFailure.Server,
                             PluginSource.RefProbeFailure.Shape
                         })
                {
                    n63CatTexts.Add(PluginSource.RefProbeFailureHint(n63Cat));
                    n63CatTexts.Add(PluginSource.RefProbeFailureNextStep(n63Cat));
                }
                var n63Dirty = n63CatTexts.Where(t => n63Forbidden.Any(t.Contains)).ToList();
                Check("① 措辞纪律：任一类别的文案都不含禁用词（HTTP 代号 / 命令行 / 站点专名 / 盘符路径）",
                    n63Dirty.Count == 0,
                    n63Dirty.Count == 0
                        ? $"五类 ×（原因 + 下一步）共 {n63CatTexts.Count} 句扫描通过"
                        : string.Join("；", n63Dirty.Select(t => Shorten(t, 40))));

                // 每一行都必须是已知的字段名开头（挡住"某一行被漏掉换行/串句"这类改坏法）。
                // ⚠ 两处按实际实现如实处理（都由 UpdateStatusHover 的返回式决定，不是我猜的形状）：
                //   ① `who` 那一行自带 "\n"，而"下一步"整行为空时（不受支持档 / 拿不准档）会留下**空行**
                //      —— 空行不是"串句"，跳过；
                //   ② 「说明：」按设计**直接接在上一行之后**（MainWindow.Tools.cs:391 `… + "\n" + next + "说明：…"`）
                //      ⇒ 没有下一步时它落在"原因"那一行里，允许"内容里含「说明：」"。
                //   有下一步时它就是自己一行的开头 —— 两种情况都要求「说明：」**确实出现**，否则本条红。
                var n63Known = new[] { "比对基准：", "状态：", "原因：", "下一步：", "说明：" };
                var n63BadLines = n63HoverBasisText.Split('\n')
                    .Where(l => l.Trim().Length > 0)
                    .Where(l => !n63Known.Any(l.StartsWith) && !l.Contains("说明："))
                    .ToList();
                Check("① 悬停的每一行都是已知字段名开头（防止漏换行 / 两档串进一行）",
                    n63BadLines.Count == 0 && n63HoverBasisText.StartsWith("比对基准：") &&
                    n63HoverBasisText.Contains("说明：") && n63HoverRateText.Contains("说明："),
                    n63BadLines.Count == 0
                        ? $"非空行全部以字段名开头（共 {n63HoverBasisText.Split('\n').Length} 行，含空行）"
                        : string.Join("；", n63BadLines.Select(l => Shorten(l, 40))));

                // 来源形态不受支持那一档：本轮明确"没有用户可执行的下一步" ⇒ 整行不出现（不写"请稍后重试"这类空话）。
                // ⚠ 用"清单里没有的包名"是刻意的：DepSpec 返回空串 ⇒ Classify = Unknown ⇒ 必然走这一档，
                //   判据不依赖本机装没装某个插件（环境无关）。
                var n63HoverUnsup = new PluginManager.PluginUpdate
                {
                    Name = "自检-悬停-来源不支持",
                    StatusNote = "更新状态待确认（来源形态不支持安装与更新）",
                    CompareNote = PluginSource.CompareBasisNote("dsh-selftest-unsupported-source", PluginSource.RefMatchKind.Unknown)
                };
                string n63HoverUnsupText = MainWindow.UpdateStatusHover(n63HoverUnsup);
                Check("① 来源形态不受支持那一档：不给「下一步」（无可执行动作就不写空话），但「说明」仍如实写着",
                    n63HoverUnsupText.Contains("状态：") && n63HoverUnsupText.Contains("原因：") &&
                    !n63HoverUnsupText.Contains("下一步：") && n63HoverUnsupText.Contains("说明："),
                    Shorten(n63HoverUnsupText, 120));

                // 既有两条契约**只读复核**（本轮改的是同一块代码，顺带证明没被改坏；原文断言在 :6482 与 :8153）。
                Check("① 本轮改动没碰既有两条契约：CompareBasisNote 仍含「发行版 / 无关」· RefProbeFailureHint(None) 仍是空串",
                    n63HoverBasis.CompareNote.Contains("发行版") && n63HoverBasis.CompareNote.Contains("无关") &&
                    PluginSource.RefProbeFailureHint(PluginSource.RefProbeFailure.None).Length == 0,
                    $"基准=«{Shorten(n63HoverBasis.CompareNote, 70)}» · Hint(None)=«{PluginSource.RefProbeFailureHint(PluginSource.RefProbeFailure.None)}»（应空）");
            }

            // ── ② 快照详情页按大类聚合（本轮新加；纯函数，零夹具、零落盘）──
            // 契约（与 SnapshotManager.BuildDisplayRows 的注释一一对应）：
            //   ① 分类：profile-plugins-* 全归「插件文件」，7 个固定采集名各自归位；
            //   ② 同一插件的多个文件收成 1 行（行数 < 文件数）；
            //   ③ 阈值是 GroupMinFiles（**现取常量**，不许写死 3）：等于它要聚合、少于它不聚合；
            //   ④ 不可回滚项仍单独可见，不被吞进聚合行；
            //   ⑤ 聚合行的可回滚文件集合 == 逐文件集合（勾一行与逐个勾完全等价）。
            // 反证（逐条）：把 CategoryOf 里 profile-plugins- 那一支删掉 ⇒ 第 1 条红；
            //   把 `if (restorable.Count >= GroupMinFiles)` 改成不聚合（永远走 else）⇒ 第 2/3 条红；
            //   把 skipped 那一段 `foreach … rows.Add(MakeFileRow)` 删掉 ⇒ 第 4 条红；
            //   把 MakeGroupRow 的 AddToRow 换成只装第一个文件 ⇒ 第 5 条红；
            //   把 GroupMinFiles 写死成 3（改成 `>= 3`）⇒ 第 3 条红。
            {
                static SnapshotManager.SnapshotFile n63File(string name, long size, bool restorable)
                    => new() { Name = name, Size = size, Target = restorable ? "C:\\自检\\" + name : "", SkipReason = restorable ? "" : "不可回滚" };

                // ① 分类：7 个固定名各自归位（profile-pnpm-* 是易错点：它既像"工作区"又带 profile- 前缀）
                Check("② 快照分类：7 个固定采集名各自归位（profile-plugins-* 归「插件文件」，pnpm 两件归「工作区与锁文件」）",
                    SnapshotManager.CategoryOf("profile-package.json") == SnapshotManager.SnapshotCategory.PluginManifest &&
                    SnapshotManager.CategoryOf("profile-cordis.patch.yml") == SnapshotManager.SnapshotCategory.PatchLayer &&
                    SnapshotManager.CategoryOf("profile-cordis.yml") == SnapshotManager.SnapshotCategory.ConfigRoot &&
                    SnapshotManager.CategoryOf("profile-pnpm-workspace.yaml") == SnapshotManager.SnapshotCategory.WorkspaceLock &&
                    SnapshotManager.CategoryOf("profile-pnpm-lock.yaml") == SnapshotManager.SnapshotCategory.WorkspaceLock &&
                    SnapshotManager.CategoryOf("home-settings.yaml") == SnapshotManager.SnapshotCategory.GlobalSettings &&
                    SnapshotManager.CategoryOf("profile-plugins-dsh-imagegen-index.js") == SnapshotManager.SnapshotCategory.PluginFiles &&
                    SnapshotManager.CategoryOf("profile-plugins-a-b-c-d.js") == SnapshotManager.SnapshotCategory.PluginFiles &&
                    SnapshotManager.CategoryOf("home-其它.yaml") == SnapshotManager.SnapshotCategory.Other,
                    "7 个固定名 + 两个 plugins 采集名 + 一个其它");

                // ② 同一插件的 6 个文件 ⇒ 1 行（行数必须小于文件数）
                var n63SixFiles = Enumerable.Range(0, 6)
                    .Select(i => n63File("profile-plugins-dsh-imagegen-f" + i + ".js", 10 * (i + 1), true)).ToList();
                var n63SixRows = SnapshotManager.BuildDisplayRows(n63SixFiles);
                Check("② 同一插件的 6 个文件聚合成 1 行（行数 < 文件数）",
                    n63SixRows.Count < n63SixFiles.Count &&
                    n63SixRows.Count(r => r.Kind == SnapshotManager.DisplayRowKind.Group &&
                                          r.Category == SnapshotManager.SnapshotCategory.PluginFiles) == 1 &&
                    n63SixRows.Single(r => r.Kind == SnapshotManager.DisplayRowKind.Group).RestorableCount == 6,
                    $"{n63SixFiles.Count} 个文件 ⇒ {n63SixRows.Count} 行（阈值 GroupMinFiles={SnapshotManager.GroupMinFiles}）");

                // ③ 阈值**现取常量**：等于它要聚合（2 件也聚合）、少于它不聚合（1 件仍逐行）
                var n63TwoFiles = new List<SnapshotManager.SnapshotFile>
                {
                    n63File("profile-plugins-dsh-a-aa.js", 10, true),
                    n63File("profile-plugins-dsh-a-bb.js", 20, true)
                };
                var n63TwoRows = SnapshotManager.BuildDisplayRows(n63TwoFiles);
                var n63OneFiles = new List<SnapshotManager.SnapshotFile> { n63File("profile-plugins-dsh-b-cc.js", 30, true) };
                var n63OneRows = SnapshotManager.BuildDisplayRows(n63OneFiles);
                Check("② 聚合阈值就是 GroupMinFiles（现取常量，不写死 3）：恰好等于阈值 ⇒ 聚合，少于阈值 ⇒ 逐文件行",
                    SnapshotManager.GroupMinFiles == 2 &&
                    n63TwoRows.Count < n63TwoFiles.Count &&
                    n63TwoRows.Count(r => r.Kind == SnapshotManager.DisplayRowKind.Group) == 1 &&
                    n63TwoRows.Single(r => r.Kind == SnapshotManager.DisplayRowKind.Group).RestorableCount == 2 &&
                    n63OneRows.Count == 1 && n63OneRows[0].Kind == SnapshotManager.DisplayRowKind.File &&
                    n63OneRows[0].File != null && n63OneRows[0].File!.Name == "profile-plugins-dsh-b-cc.js",
                    $"{n63TwoFiles.Count} 件 ⇒ {n63TwoRows.Count} 行（应聚合）· {n63OneFiles.Count} 件 ⇒ {n63OneRows.Count} 行（应逐行）"
                    + $" · GroupMinFiles={SnapshotManager.GroupMinFiles}");

                // ④ 不可回滚项不被吞进聚合行：桶里 2 件可回滚 + 1 件不可回滚
                //   ⇒ 聚合行只装那 2 件可回滚的（RestorableCount=2、Files 里没有跳过件），
                //     而那 1 件跳过件**照样自己占一行**（File 行、Restorable=false）。
                // ⚠ 如实记下一处实测（第一版在这里误判过，报告里 DIAG 抓出来的）：
                //   聚合行的 `SkippedCount` **是 1 不是 0** —— MakeGroupRow 把 `skipped.Count` 传给了
                //   `SkippedCount` 属性（SnapshotManager.cs:1105），它表示"本类里有几件不可回滚"，
                //   用于聚合行悬停那句「其中 N 件不可回滚」（GroupToolTip :1151）；跳过件**不是**它的成员
                //   （Files 里只有那 2 件，见下面 Files 那半个条件）。
                //   所以"可见性优先"要钉的是**它自己有一行**，不是"聚合行的计数为 0"。
                var n63MixedFiles = new List<SnapshotManager.SnapshotFile>
                {
                    n63File("profile-plugins-dsh-c-dd.js", 10, true),
                    n63File("profile-plugins-dsh-c-ee.js", 20, true),
                    n63File("profile-plugins-dsh-c-ff.js", 0, false)
                };
                var n63MixedRows = SnapshotManager.BuildDisplayRows(n63MixedFiles);
                var n63MixedGroup = n63MixedRows.Where(r => r.Kind == SnapshotManager.DisplayRowKind.Group).ToList();
                var n63MixedFileRows = n63MixedRows.Where(r => r.Kind == SnapshotManager.DisplayRowKind.File).ToList();
                Check("② 不可回滚（跳过）项仍单独可见：聚合行只装可回滚件，跳过件自己占一行",
                    n63MixedGroup.Count == 1 && n63MixedGroup[0].RestorableCount == 2 &&
                    n63MixedGroup[0].Files.Count == 2 &&
                    n63MixedGroup[0].Files.All(x => x.Restorable) &&
                    n63MixedGroup[0].SkippedCount == 1 &&
                    n63MixedFileRows.Count == 1 && n63MixedFileRows[0].File != null &&
                    !n63MixedFileRows[0].File!.Restorable &&
                    n63MixedFileRows[0].File!.Name == "profile-plugins-dsh-c-ff.js",
                    $"3 件（2 可回滚 + 1 跳过）⇒ {n63MixedRows.Count} 行：聚合行装 {n63MixedGroup[0].Files.Count} 件可回滚"
                    + $"（本类跳过 {n63MixedGroup[0].SkippedCount} 件，只进悬停文案）· 跳过件单列一行={n63MixedFileRows.Count == 1}");

                // ⑤ 聚合行的可回滚集合 == 逐文件集合（勾一行与逐个勾完全等价）
                static List<string> n63RestorableNames(List<SnapshotManager.SnapshotDisplayRow> rows)
                    => rows.SelectMany(r => r.RestorableFiles).Select(x => x.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
                var n63AggNames = n63RestorableNames(n63MixedRows);
                var n63FlatNames = n63MixedFiles.Where(x => x.Restorable).Select(x => x.Name)
                    .OrderBy(n => n, StringComparer.Ordinal).ToList();
                Check("② 聚合行勾选与逐文件勾选完全等价：聚合行的可回滚文件集合 == 逐文件集合",
                    n63AggNames.SequenceEqual(n63FlatNames, StringComparer.Ordinal) && n63AggNames.Count == 2,
                    $"聚合行集合=[{string.Join(", ", n63AggNames)}] · 逐文件集合=[{string.Join(", ", n63FlatNames)}]（应逐字相等）");

                // ══════ 64. 应用内更新的下载线路表（真机事故回归） ══════
                // 事故：BuildGuardSetupRoutes 曾把 RouteLabel(...) 的**显示名**当 URL 存进线路表
                // （存进去的是「直连」两个汉字与「gh-proxy.com」这种裸域名），于是每一次请求都在
                // 构造 Uri 时就抛 InvalidOperationException —— 四条线路瞬间全灭、一个网络包都没发出去。
                // 判据：线路表里**每一条都必须是能直接请求的绝对 URL**，一个都不许是显示名。
                string n64Direct = "https://github.com/o/r/releases/download/1.0/DSHGuard-Setup-1.0.exe";
                var n64Routes = PluginSource.BuildGuardSetupRoutes(n64Direct);
                var n64Bad = n64Routes.Where(u =>
                {
                    try { var x = new Uri(u); return !x.IsAbsoluteUri || x.Scheme != Uri.UriSchemeHttps; }
                    catch { return true; }
                }).ToList();
                Check("① 下载线路表里每一条都是可请求的绝对网址（不许混进「直连」这类显示名）",
                    n64Routes.Count >= 2 && n64Bad.Count == 0,
                    $"{n64Routes.Count} 条，不合格 {n64Bad.Count} 条[{string.Join(" / ", n64Bad)}]");
                Check("② 线路表首条是原始直链本身，其余是「镜像前缀 + 直链」",
                    n64Routes.Count > 0 && n64Routes[0] == n64Direct &&
                    PluginSource.GuardSetupMirrorPrefixes().All(pf => n64Routes.Contains(pf.TrimEnd('/') + "/" + n64Direct)),
                    $"首条={(n64Routes.Count > 0 ? n64Routes[0] : "(空)")} · 共 {n64Routes.Count} 条");
                Check("③ 原始直链为空 ⇒ 编不出任何线路（返回空表，而不是只剩镜像）",
                    PluginSource.BuildGuardSetupRoutes("").Count == 0 &&
                    PluginSource.BuildGuardSetupRoutes(null).Count == 0 &&
                    PluginSource.BuildGuardSetupRoutes("   ").Count == 0,
                    $"空串={PluginSource.BuildGuardSetupRoutes("").Count} · null={PluginSource.BuildGuardSetupRoutes(null).Count}");
                Check("④ 线路显示名与请求地址分得开：直连→「直连」，镜像→域名（只进日志）",
                    PluginSource.RouteLabel(n64Direct, n64Direct) == "直连" &&
                    PluginSource.RouteLabel(n64Direct, "https://gh-proxy.com/" + n64Direct) == "gh-proxy.com" &&
                    PluginSource.RouteLabel(n64Direct, "") == "未知线路",
                    $"{PluginSource.RouteLabel(n64Direct, n64Direct)} / {PluginSource.RouteLabel(n64Direct, "https://gh-proxy.com/" + n64Direct)}");

                // ── 64b. 2.3.1 GitHub 访问线路（SelfTest\SelfTest.GitHubRoute.cs）──
                RunGitHubRouteChecks((n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));

                // ── 64c. 2.3.2 GitApiCache 直连负缓存（SelfTest\SelfTest.GitApiCache.cs）──
                RunGitApiCacheChecks((n, ok, d) => Check(n, ok, d), (n, r) => Skip(n, r));
            }

            // ══════ 65. 版本 1.3.8：刷新变绿 / 看图适应窗口 / 启动计数与 Star 提示 / 发布页面按钮 ══════
            //  本轮四处新代码逐处钉住，按 A / B / C / D 分组：
            //    A 日志页与快照页的「刷新」改成**实心绿** —— 它们与同排的「打开目录 / 导出诊断 / 复制日志」
            //      长得一模一样，只有底色分得出哪一颗是这一页的主操作。这三颗是 **Border**（走 MiniBtn 样式），
            //      不在 ButtonInfos 的收集范围里（那只收 Button），所以按 x:Name 直接取 Border。
            //    B 看图层的初始视图必须是"整图适应窗口居中"：此前 LightboxScroll 两向都是 Hidden ⇒ 内容按
            //      **无限**约束量算，Stretch=Uniform 的 Image 拿到无限宽高后直接按图片原始像素渲染，
            //      于是"倍数 1.0 = 适应窗口"这句注释从来没成立过，一打开看到的是左上角那一块
            //      （下面 1 条纯函数 + 1 条实测断言就是钉这个：Extent 是否超出视口 = 有没有被裁掉）。
            //    C 启动计数：判据边界（第 10 次 / 此后每满 100）· 真落盘 · 坏账目失败关闭（不计数、也绝不覆盖）。
            //    D 版本卡多一行「启动次数」，且三颗按钮谁也不盖住谁（用户明确提过"不要被立即更新盖住"）。

            // ── A. 快照页的「刷新」「打开目录」按钮（原日志独立页已精简移除） ──
            Trace("65-A 快照页两颗按钮");
            w.ShowViewForTest("snapshots");
            w.RefreshSnapshotsForTest();
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            {
                var (foundSnap, textSnap, bgSnap) = BorderBtnFacts(w, "SnapRefreshBtn");
                var (foundOpen, textOpen, bgOpen) = BorderBtnFacts(w, "SnapOpenDirBtn");
                Check("快照页「刷新」变绿：文案=刷新，底色=实心绿 #FF34C759",
                    foundSnap && textSnap == "刷新" &&
                    string.Equals(bgSnap, Color.FromRgb(0x34, 0xC7, 0x59).ToString(), StringComparison.OrdinalIgnoreCase),
                    foundSnap ? $"文案=«{textSnap}» · 底色={bgSnap}" : "取不到 SnapRefreshBtn（应当是 Border）");
                // 「打开目录」是**陪跑**的那一颗：用户只要求「刷新」变绿，它跟着绿就把主次又抹平了。
                // 2026-10-04 再往前一步：用户嫌它"发黑"（默认半透明底 → 日间是灰底深字，实测 (198,199,200)），
                // 要求"改个有颜色的" ⇒ 现在钉住它就是品牌蓝 #007AFF，既不是绿、也不是原来那颗半透明底。
                Check("快照页「打开目录」是品牌蓝实底 #FF007AFF（不再是发黑的默认半透明底，也没跟着「刷新」变绿）",
                    foundOpen && textOpen == "打开目录" &&
                    string.Equals(bgOpen, Color.FromRgb(0x00, 0x7A, 0xFF).ToString(), StringComparison.OrdinalIgnoreCase),
                    foundOpen ? $"文案=«{textOpen}» · 底色={bgOpen}（应为 #FF007AFF）"
                              : "取不到 SnapOpenDirBtn（应当是 Border）");
            }

            // ── B. 看图初始＝适应窗口居中 ──
            Trace("65-B FitBox 纯函数");
            {
                var fbZero = MainWindow.FitBox(0, 100);
                var fbNeg = MainWindow.FitBox(-1, 100);
                var fbNan = MainWindow.FitBox(double.NaN, 100);
                var fbInf = MainWindow.FitBox(double.PositiveInfinity, 600);
                var fbOk = MainWindow.FitBox(800, 600);
                // 为什么要这条：(0,0) 是"尺寸还没拿到"的哨兵，调用方据此跳过设置 ——
                // 若这里放过 0 或 NaN，盒子会被写成一个 0 尺寸（图被压没）或 NaN（布局直接崩）。
                Check("看图适应窗口盒子 FitBox：任一入参 ≤0 或非有限值 ⇒ (0,0)（尺寸没拿到就不写盒子），正常尺寸原样返回",
                    fbZero == (0.0, 0.0) && fbNeg == (0.0, 0.0) && fbNan == (0.0, 0.0) && fbInf == (0.0, 0.0) &&
                    fbOk == (800.0, 600.0),
                    $"FitBox(0,100)=({fbZero.W:0.#},{fbZero.H:0.#}) · (-1,100)=({fbNeg.W:0.#},{fbNeg.H:0.#}) · "
                    + $"(NaN,100)=({fbNan.W:0.#},{fbNan.H:0.#}) · (+∞,600)=({fbInf.W:0.#},{fbInf.H:0.#}) · "
                    + $"(800,600)=({fbOk.W:0.#},{fbOk.H:0.#})");
            }

            Trace("65-B 看图层初始视图（真联网取图）");
            // 复用 Section 3 那条真联网路径的同一张样本图（目录已在本轮拉过，不再重复拉目录）：
            //   · 这里用 LoadImageForTestAsync 先把图**取进缓存**，再 ShowLightboxForTest；
            //     否则放大层要等自己那次异步取图，自检只能靠"睡一会儿"去赌它落没落定。
            var lbShot = haveCatalog ? cat.Plugins.FirstOrDefault(p => p.Screenshots.Count > 0) : null;
            string? lbUrl = lbShot != null && lbShot.Screenshots.Count > 0 ? lbShot.Screenshots[0] : null;
            System.Windows.Media.Imaging.BitmapSource? lbBmp = null;
            if (lbUrl != null)
                lbBmp = RunOffUi(() => w.LoadImageForTestAsync(lbUrl!, full: true));
            if (lbBmp == null)
            {
                // 环境取不到图 ⇒ 记 SKIP，绝不让这条断言"假过"（它断的正是图片落位后的量算结果）。
                Skip("看图层初始＝整图适应窗口居中（倍数 1.0 / 偏移归零 / 整图不被裁掉）",
                    lbShot == null ? "本次没取到目录，拿不到样本图" : "联网取图失败（离线或图床不可达），本条未验证");
            }
            else
            {
                w.ShowLightboxForTest(lbShot!, 0);
                PumpUntil(() => false, 1500);     // 等异步取图落定（图刚取过，这里应当走内存/磁盘缓存）
                w.LayoutForTest(960, 640);        // ① 层可见之后才量算得出图片区尺寸 ⇒ FitImageBox 才拿得到盒子
                PumpUntil(() => false, 400);
                w.LayoutForTest(960, 640);        // ② 盒子写进 Image.Width/Height 后再量一遍，Extent 才跟上（见 ShowLightboxIndexAsync 的注释）
                PumpUntil(() => false, 400);
                var lbv = w.LightboxViewForTest();
                Check("看图层初始视图＝整图适应窗口居中：倍数=1.0、偏移归零、内容不超出视口（整图可见、没被裁掉）",
                    Math.Abs(lbv.zoom - 1.0) < 0.0001 &&
                    lbv.fitW > 0 && lbv.fitH > 0 &&
                    lbv.offX == 0 && lbv.offY == 0 &&
                    lbv.extW <= lbv.vpW + 1.0 && lbv.extH <= lbv.vpH + 1.0,
                    $"zoom={lbv.zoom:0.###}（须 1.0）· offX={lbv.offX:0.##} offY={lbv.offY:0.##}（须 0）· "
                    + $"ext={lbv.extW:0.#}×{lbv.extH:0.#} · vp={lbv.vpW:0.#}×{lbv.vpH:0.#}（ext 不得大于 vp，否则图被裁）· "
                    + $"fit={lbv.fitW:0.#}×{lbv.fitH:0.#}（盒子须 >0，否则 FitImageBox 根本没量到）· 图 {lbBmp.PixelWidth}×{lbBmp.PixelHeight}");
                w.CloseLightboxForTest();
            }

            // ── C. 启动计数（LaunchCounter）：判据边界 / 真落盘 / 坏账目失败关闭 ──
            Trace("65-C Star 提醒门槛");
            {
                // 门槛是 50~100 的随机数；到达（>=）才提醒，门槛或次数无效（<=0）一律不提醒。
                var rng = new Random(12345);
                var rolls = Enumerable.Range(0, 400).Select(_ => LaunchCounter.RollNext(30, rng) - 30).ToList();
                bool rollOk = rolls.All(g => g >= LaunchCounter.MinGap && g <= LaunchCounter.MaxGap)
                              && rolls.Min() == LaunchCounter.MinGap && rolls.Max() == LaunchCounter.MaxGap;
                bool edge = !LaunchCounter.ShouldPromptStar(49, 50) && LaunchCounter.ShouldPromptStar(50, 50)
                            && LaunchCounter.ShouldPromptStar(51, 50) && !LaunchCounter.ShouldPromptStar(0, 50)
                            && !LaunchCounter.ShouldPromptStar(60, 0) && !LaunchCounter.ShouldPromptStar(-1, -1);
                Check("Star 提醒门槛：随机间隔落在 50~100（两端都取得到）；累计次数到达门槛才提醒，无效值一律不提醒",
                    rollOk && edge,
                    $"间隔范围 {rolls.Min()}~{rolls.Max()}（须 50~100）· 边界判定={(edge ? "正确" : "有误")}");
            }

            // 真落盘：自己造 %TEMP% 下的一次性路径 —— 绝不碰用户真实的 Config\launch-count.json
            //（自检整体改根 DSHGUARD_DATA_DIR，但这条断言连那个根都不碰，跑完就地删掉）
            Trace("65-C Bump 真落盘");
            string lcTmp = Path.Combine(Path.GetTempPath(), "dshguard-launchcount-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                int lcFirst = LaunchCounter.Bump(lcTmp);      // 新文件（不存在 = 全新安装）⇒ 从 1 开始
                int lcSecond = LaunchCounter.Bump(lcTmp);
                var (lcBack, lcOk) = LaunchCounter.Read(lcTmp);
                Check("启动计数真落盘：在一个全新的临时文件上连记两次 ⇒ 返回 1、2，读回来是 (2, 可安全写回)",
                    lcFirst == 1 && lcSecond == 2 && lcBack == 2 && lcOk,
                    $"Bump 第 1 次={lcFirst} · 第 2 次={lcSecond}（须 1、2）· Read=({lcBack}, {lcOk}) · 文件={Shorten(lcTmp, 70)}");
            }
            finally
            {
                // Bump 走 AtomicFile 原子写：File.Replace(tmp, full, full + ".bak") 会留下同名 .bak
                //   （AtomicFile.cs:39 钉死的拼法）。旧写法只删主文件 ⇒ %TEMP 里每跑一轮自检
                //   必留一个 dshguard-launchcount-<guid>.json.bak（2026-11-05 P2 实测线性 +1/进程）。
                try { File.Delete(lcTmp); } catch { }
                try { File.Delete(lcTmp + ".bak"); } catch { }
            }

            Trace("65-C 坏账目失败关闭");
            string lcBad = Path.Combine(Path.GetTempPath(), "dshguard-launchcount-bad-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(lcBad, "{ not json", new UTF8Encoding(false));
                // 变量名带 lc 前缀：本方法是个超长作用域，badOk / badBack 这类泛名在上文已被占用
                //（L4360 的 ValidatePatchText 用例就用了 badOk）⇒ 重名会直接编译失败 CS0136。
                var (lcBadBack, lcBadOk) = LaunchCounter.Read(lcBad);
                int lcBadBump = LaunchCounter.Bump(lcBad);
                var (lcBadBack2, lcBadOk2) = LaunchCounter.Read(lcBad);
                string badNow = "";
                try { badNow = File.ReadAllText(lcBad).Trim(); } catch { }
                // 失败关闭的**要害**在最后半条：Bump 不许把读不出来的账目"当作 0 再写 1"，
                // 那会把用户盘上真实的 57 次变成 1 次，此后的提醒时机全乱。故必须验盘上那份坏文本一字未动。
                Check("坏账目失败关闭：读坏 JSON ⇒ 读失败；此时 Bump 既不计数（返回 0）也不覆盖盘上内容（文件仍是那段坏 JSON）",
                    !lcBadOk && lcBadBack == 0 && lcBadBump == 0 && !lcBadOk2 && badNow == "{ not json",
                    $"Read=({lcBadBack}, {lcBadOk})（须 Ok=False）· Bump={lcBadBump}（须 0，不是 1）· "
                    + $"再 Read=({lcBadBack2}, {lcBadOk2}) · 盘上现在=«{Shorten(badNow, 40)}»（须仍是原文，没被改成 {{\"count\":1}}）");
            }
            finally { try { File.Delete(lcBad); } catch { } }

            Check("启动计数的落盘路径：取自 GuardPaths.ConfigDir（可在设置里改、可随时删除重建），且自检里落在临时目录（绝不写用户盘上真实的计数）",
                LaunchCounter.DefaultPath.EndsWith("launch-count.json", StringComparison.OrdinalIgnoreCase) &&
                LaunchCounter.DefaultPath.StartsWith(GuardPaths.ConfigDir, StringComparison.OrdinalIgnoreCase) &&
                LaunchCounter.DefaultPath.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase),
                $"{LaunchCounter.DefaultPath} · ConfigDir={GuardPaths.ConfigDir} · 临时根={Path.GetTempPath()}"
                + "（末条为红说明自检的 DSHGUARD_DATA_DIR 隔离没生效 —— 那时自检会去动用户真实的 Config）");

            // ── D. 版本卡：不显示启动次数 + 三颗按钮谁也不盖住谁 ──
            //  先摆结论再布局，卡片才会按新状态重建；SetSessionCountForTest 只赋值不重绘，
            //  所以借 ShowSettingsTabForTest("version") 触发一次重新渲染。
            Trace("65-D 版本卡");
            int lcBefore = LaunchCounter.SessionCount;
            LaunchCounter.SetSessionCountForTest(12);
            w.GuardUpdateStateForTest(GuardUpdateVerdict.NewerAvailable, "9.9.9");
            w.ShowViewForTest("settings");
            w.ShowSettingsTabForTest("version");
            w.LayoutForTest(960, 640);
            PumpUntil(() => false, 300);
            {
                var cardShell = w.VersionCardsForTest.ElementAtOrDefault(2);
                var (textShell, btnsShell) = CardFacts(cardShell);
                Check("版本卡不显示启动次数（计数只在后台决定何时提醒 Star）",
                    !textShell.Contains("启动次数") && !textShell.Contains("12 次"),
                    Shorten(textShell, 160));
                Check("版本卡三颗按钮齐在：检查更新 → 发布页面 →（只在真有新版时）立即更新",
                    btnsShell.Contains("检查更新") && btnsShell.Contains("发布页面") && btnsShell.Contains("立即更新"),
                    $"按钮=[{string.Join("、", btnsShell)}]（顺序即声明顺序，写在同一只 WrapPanel 里）");

                // 不重叠：三颗的矩形一律换算到**同一参照物**（它们所在的卡片）再比。
                // 为什么按"矩形相交"而不是只比横坐标：WrapPanel 窄到摆不下时会把溢出的那颗**整颗换行**，
                // 那时两者横坐标必然重叠、纵坐标不重叠 —— 只看横坐标会把正常的换行误判成"叠压"。
                var btnCheck = cardShell == null ? null : FindButtonByText(cardShell, "检查更新");
                var btnRel = cardShell == null ? null : FindButtonByText(cardShell, "发布页面");
                var btnNow = cardShell == null ? null : FindButtonByText(cardShell, "立即更新");
                if (cardShell == null || btnCheck == null || btnRel == null || btnNow == null)
                {
                    Skip("版本卡三颗按钮互不叠压、且都完整落在卡片内",
                        $"取不到卡片或按钮（卡片={cardShell != null} 检查更新={btnCheck != null} 发布页面={btnRel != null} 立即更新={btnNow != null}）");
                }
                else if (btnCheck.ActualWidth <= 0 || btnRel.ActualWidth <= 0 || btnNow.ActualWidth <= 0 ||
                         cardShell.ActualWidth <= 0 || cardShell.ActualHeight <= 0)
                {
                    Skip("版本卡三颗按钮互不叠压、且都完整落在卡片内",
                        $"按钮或卡片矩形为 0（这一帧没量算到）：卡片={cardShell.ActualWidth:0.#}×{cardShell.ActualHeight:0.#} · "
                        + $"检查更新={btnCheck.ActualWidth:0.#}×{btnCheck.ActualHeight:0.#} · "
                        + $"发布页面={btnRel.ActualWidth:0.#}×{btnRel.ActualHeight:0.#} · 立即更新={btnNow.ActualWidth:0.#}×{btnNow.ActualHeight:0.#}");
                }
                else
                {
                    var rCheck = RectInForTest(btnCheck, cardShell);
                    var rRel = RectInForTest(btnRel, cardShell);
                    var rNow = RectInForTest(btnNow, cardShell);
                    // 同上：卡片宽高也用带前缀的名（cardH 在上文 L3781 的弹窗用例里已被占用）
                    double n65CardW = cardShell.ActualWidth, n65CardH = cardShell.ActualHeight;
                    bool overlapped = RectsOverlapForTest(rCheck, rRel) ||
                                      RectsOverlapForTest(rCheck, rNow) ||
                                      RectsOverlapForTest(rRel, rNow);
                    // 完整落在卡内：一个像素的余量给布局取整；负号那侧留 0.5 给亚像素。
                    bool inside = rCheck.X >= -0.5 && rCheck.Y >= -0.5 &&
                                  rCheck.X + rCheck.Width <= n65CardW + 1.0 && rCheck.Y + rCheck.Height <= n65CardH + 1.0 &&
                                  rRel.X >= -0.5 && rRel.Y >= -0.5 &&
                                  rRel.X + rRel.Width <= n65CardW + 1.0 && rRel.Y + rRel.Height <= n65CardH + 1.0 &&
                                  rNow.X >= -0.5 && rNow.Y >= -0.5 &&
                                  rNow.X + rNow.Width <= n65CardW + 1.0 && rNow.Y + rNow.Height <= n65CardH + 1.0;
                    static string RectFmt(Rect r) => $"x={r.X:0.#} y={r.Y:0.#} {r.Width:0.#}×{r.Height:0.#}";
                    Check("版本卡三颗按钮互不叠压（两轴都有交集才算相交），且每颗都完整落在卡片范围内",
                        !overlapped && inside,
                        $"卡片 {n65CardW:0.#}×{n65CardH:0.#} · 检查更新[{RectFmt(rCheck)}] · 发布页面[{RectFmt(rRel)}] · "
                        + $"立即更新[{RectFmt(rNow)}] · 相交={overlapped}（相交面积 >0.5px² 才算）· 三颗都在卡内={inside}");
                }
            }
            // 还原：这一段只是借这个字段渲染一次，别把状态留给后面的断言。
            LaunchCounter.SetSessionCountForTest(lcBefore);

    }
}
