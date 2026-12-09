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
    private static void RunSnapshotsChecks(
        MainWindow w, CheckFn Check, Action<string, string> Skip)
    {
            // ══════ 21. 第 33 批：页面就绪等待 / 事件配色 / 关键动作前必存快照 ══════
            // ① 抓引擎自己打印的带 token 地址
            Check("能从引擎输出里抓到带 token 的访问地址",
                MainWindow.ExtractReadyUrlForTest("[12:34:56] dsh web: http://127.0.0.1:3080/?token=abc123XYZ-_", 3080)
                    == "http://127.0.0.1:3080/?token=abc123XYZ-_" &&
                MainWindow.ExtractReadyUrlForTest("随便一行没有地址", 3080) == "",
                "解析规则：127.0.0.1:<端口>/?token=…");

            // ② 就绪等待：注入式探测（不依赖真实网络）——先回两次 404，再回 200 → 必须等到第 3 次才放行
            int probeCalls = 0;
            Func<string, Task<int>> fakeProbe = _ =>
            {
                probeCalls++;
                return Task.FromResult(probeCalls <= 2 ? 404 : 200);
            };
            var readySw = System.Diagnostics.Stopwatch.StartNew();
            bool becameReady = Task.Run(() => NetworkHelper.WaitUntilHttpReadyAsync("http://127.0.0.1:3080/", 5000, fakeProbe))
                                   .GetAwaiter().GetResult();     // 在线程池里等，避免与 UI 线程死锁
            readySw.Stop();
            Check("页面就绪等待：404 阶段不放行，等到 2xx/3xx 才放行（注入式，确定性）",
                becameReady && probeCalls == 3,
                $"成功={becameReady} 探测 {probeCalls} 次 用时 {readySw.ElapsedMilliseconds}ms");

            // 反面：一直 404 时必须到点放弃（绝不无限等）
            int alwaysCalls = 0;
            bool neverReady = Task.Run(() => NetworkHelper.WaitUntilHttpReadyAsync("http://127.0.0.1:3080/", 800,
                                    _ => { alwaysCalls++; return Task.FromResult(404); })).GetAwaiter().GetResult();
            Check("一直 404 时到点返回 false（不会无限等待）",
                !neverReady && alwaysCalls >= 2, $"探测 {alwaysCalls} 次后放弃");

            // ③ 事件配色：五档颜色与既定色表一致
            Check("事件配色：淡蓝=更新/快照、绿=安装/升级、橙=回滚/停用、红=异常/卸载、灰白=其他",
                MainWindow.EventColor(MainWindow.EventKind.Update) == Color.FromRgb(0x5A, 0xC8, 0xFA) &&
                MainWindow.EventColor(MainWindow.EventKind.Good) == Color.FromRgb(0x34, 0xC7, 0x59) &&
                MainWindow.EventColor(MainWindow.EventKind.Warn) == Color.FromRgb(0xFF, 0x9F, 0x0A) &&
                MainWindow.EventColor(MainWindow.EventKind.Bad) == Color.FromRgb(0xFF, 0x45, 0x3A) &&
                MainWindow.EventColor(MainWindow.EventKind.Info) == Color.FromRgb(0xA8, 0xA8, 0xB0),
                $"{MainWindow.EventColor(MainWindow.EventKind.Update)} / {MainWindow.EventColor(MainWindow.EventKind.Warn)}");

            // ④ 快照策略表：只有 更新/卸载插件 才存快照
            //   （升级/回滚 DSH 的「自动-版本」预存已按用户指令关停：换版本就一条启动命令的事）
            Check("快照策略：更新与卸载插件才存快照（插件侧没改过头）",
                SnapshotPolicy.NeedSnapshot(GuardAction.UpdatePlugin) &&
                SnapshotPolicy.NeedSnapshot(GuardAction.UninstallPlugin) &&
                !SnapshotPolicy.NeedSnapshot(GuardAction.InstallPlugin) &&
                !SnapshotPolicy.NeedSnapshot(GuardAction.DisablePlugin) &&
                !SnapshotPolicy.NeedSnapshot(GuardAction.EnablePlugin),
                "安装/停用/启用=不存；更新/卸载=存");
            Check("快照策略：「自动-版本」已关停 —— 升级/回滚 DSH 不再自动预存快照",
                !SnapshotPolicy.NeedSnapshot(GuardAction.UpgradeDsh) &&
                !SnapshotPolicy.NeedSnapshot(GuardAction.RollbackDsh),
                $"升级={SnapshotPolicy.NeedSnapshot(GuardAction.UpgradeDsh)} / 回滚={SnapshotPolicy.NeedSnapshot(GuardAction.RollbackDsh)}");
            Check("动作类型：插件动作记为「自动-插件」，升级/回滚不再归入 before-switch",
                SnapshotPolicy.KindFor(GuardAction.UpdatePlugin) == SnapshotManager.KindAuto &&
                SnapshotPolicy.KindFor(GuardAction.UninstallPlugin) == SnapshotManager.KindAuto &&
                SnapshotPolicy.KindFor(GuardAction.UpgradeDsh) != SnapshotManager.KindBeforeSwitch &&
                SnapshotPolicy.KindFor(GuardAction.RollbackDsh) != SnapshotManager.KindBeforeSwitch,
                SnapshotPolicy.KindFor(GuardAction.UpdatePlugin));
            Check("历史遗留的 before-switch 快照仍显示为专门标签（非空、不回落成裸 kind）",
                SnapshotManager.KindLabel(SnapshotManager.KindBeforeSwitch).Length > 0 &&
                SnapshotManager.KindLabel(SnapshotManager.KindBeforeSwitch) != SnapshotManager.KindBeforeSwitch,
                SnapshotManager.KindLabel(SnapshotManager.KindBeforeSwitch));

            // ⑤ 动作前存快照的落地行为（直接走真实核心逻辑）——全程在临时仓库里做，不碰真实快照
            string testSnapRoot = FixtureDirPath("dshguard-retention-selftest");
            try { if (Directory.Exists(testSnapRoot)) Directory.Delete(testSnapRoot, true); } catch { }
            Directory.CreateDirectory(testSnapRoot);
            GuardPaths.Apply(null, testSnapRoot, null);
            int beforeSnaps = SnapshotManager.ListSnapshots().Count;
            string pluginNote = MainWindow.SnapshotForTest("DSHGuard：卸载插件 演示 前", SnapshotPolicy.KindFor(GuardAction.UninstallPlugin));
            // 升级动作仍照常走一遍 KindFor：现在只应落到「自动-插件」，不再进 before-switch
            string upgradeKind = SnapshotPolicy.KindFor(GuardAction.UpgradeDsh);
            MainWindow.SnapshotForTest("DSHGuard：升级到 9.9.9 前", upgradeKind);
            var afterSnaps = SnapshotManager.ListSnapshots();
            Check("存快照能落地（插件动作一份 + 升级不再进 before-switch）",
                afterSnaps.Count == beforeSnaps + 2 && pluginNote.Contains("已存快照") &&
                upgradeKind == SnapshotManager.KindAuto &&
                !afterSnaps.Any(x => x.Kind == SnapshotManager.KindBeforeSwitch),
                $"{beforeSnaps} → {afterSnaps.Count} 份；升级归入={SnapshotManager.KindLabel(upgradeKind)}");

            // 历史遗留的 before-switch 快照：夹具里补一份（模拟老版本留下的存档），必须照常显示
            MainWindow.SnapshotForTest("DSHGuard：旧版遗留的换版本前快照", SnapshotManager.KindBeforeSwitch);
            var legacySnap = SnapshotManager.ListSnapshots().FirstOrDefault(x => x.Kind == SnapshotManager.KindBeforeSwitch);
            Check("历史遗留的 before-switch 快照仍可读、标签正常（非空、不回落成裸 kind）",
                legacySnap != null && legacySnap.KindLabel.Length > 0 &&
                legacySnap.KindLabel != SnapshotManager.KindBeforeSwitch,
                legacySnap?.KindLabel ?? "(未找到)");

            // ══════ 23. 第 35 批：保留策略（快照不会无限堆积） ══════
            // 换版本前：塞 13 份 → 只应留最近 10 份；手动保存的不受影响
            MainWindow.SnapshotForTest("DSHGuard：手动保存", SnapshotManager.KindManual);
            for (int i = 0; i < 13; i++)
            {
                MainWindow.SnapshotForTest($"DSHGuard：换成第 {i} 版前", SnapshotManager.KindBeforeSwitch);
                System.Threading.Thread.Sleep(5);
            }
            SnapshotManager.TrimAll();
            var all2 = SnapshotManager.ListSnapshots();
            Check($"快照保留策略：换版本前只留最近 {SnapshotManager.BeforeSwitchKeep} 份（最旧自动删）",
                all2.Count(s => s.Kind == SnapshotManager.KindBeforeSwitch) == SnapshotManager.BeforeSwitchKeep,
                $"{all2.Count(s => s.Kind == SnapshotManager.KindBeforeSwitch)} 份（上限 {SnapshotManager.BeforeSwitchKeep}）");
            Check("快照保留策略：手动保存的不受裁剪影响",
                all2.Any(s => s.Kind == SnapshotManager.KindManual),
                $"手动 {all2.Count(s => s.Kind == SnapshotManager.KindManual)} 份");
            Check("保留策略有人话口径（界面与日志共用），且不再对外报「自动-版本」这一档",
                SnapshotManager.RetentionText.Contains("自动-插件") &&
                SnapshotManager.RetentionText.Contains("手动") &&
                !SnapshotManager.RetentionText.Contains("自动-版本"),
                SnapshotManager.RetentionText);

            // 手动快照：到 5 份后应能判定"删旧存新"，且只腾出必要的位置（弹窗在界面层，这里测判定与腾位）
            for (int i = 0; i < 5; i++)
            {
                MainWindow.SnapshotForTest($"DSHGuard：手动第 {i} 份", SnapshotManager.KindManual);
                System.Threading.Thread.Sleep(5);
            }
            int manualNow = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindManual);
            int overflow = SnapshotManager.ManualOverflow();
            int oldestCount = SnapshotManager.OldestManual(overflow).Count;
            int freedManual = SnapshotManager.TrimManualToMakeRoom();
            int manualAfter = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindManual);
            Check("手动快照上限 5 份：到量能判定删旧存新，且只删最旧的",
                SnapshotManager.ManualKeep == 5 && manualNow >= 5 && overflow >= 1 &&
                oldestCount == overflow && freedManual >= 1 && manualAfter <= SnapshotManager.ManualKeep - 1,
                $"{manualNow} 份 → 腾位删 {freedManual} 份 → 剩 {manualAfter} 份（上限 {SnapshotManager.ManualKeep}）");
            Check("保留策略默认值：自动 10 / 换版本前 5 / 回滚前 5",
                SnapshotManager.SettingsCache.AutoSnapshotKeep == 10 &&
                SnapshotManager.BeforeSwitchKeep == 5 && SnapshotManager.PreRestoreKeep == 5 &&
                SettingsManager.NormalizeKeep(20) == 20 && SettingsManager.NormalizeKeep(7) == 7,
                $"自动 {SnapshotManager.SettingsCache.AutoSnapshotKeep} / 换版本前 {SnapshotManager.BeforeSwitchKeep} / 回滚前 {SnapshotManager.PreRestoreKeep}");
            // 说明：上面这条里原先是 `NormalizeKeep(20) == 10`（旧契约：把 20 当成"没设置过"回落 10）。
            //   SettingsManager.NormalizeKeep 已按补丁改成"1..500 一律原样采纳（含 20）"，
            //   本断言同步改为 `== 20` —— 否则自检会红。

            // ══════ 23′. 保留策略的启动顺序（快照数据安全，第 61 批） ══════
            // 现场缺陷 ①：启动清理原先排在"用户配置加载"之前（TrimAll 在 App.OnStartup 里，而用户设置
            //   要到 MainWindow 构造函数才读进来）⇒ 清理时用的还是静态默认值 10。用户配 30 份，
            //   **每次启动仍被裁到 10，多删的 20 份不可恢复**。
            // 这里用 %TEMP% 夹具把"配置先于裁剪"钉死：份数取 7（既不等于默认 10、也不等于旧默认 20，
            // 一旦回落到默认值立刻暴露），断言 ① 显式值被采纳 ② 裁剪后剩的份数 == 用户配的值。
            int keepPrevCfg = SnapshotManager.SettingsCache.AutoSnapshotKeep;
            string snapRootPrevCfg = GuardPaths.SnapshotRoot;
            string profilePrevCfg = GuardPaths.ProfileDir;      // 一并还原，别把 ProfileDir 顺手打回默认
            string? dataDirPrevCfg = null;
            try { dataDirPrevCfg = Environment.GetEnvironmentVariable("DSHGUARD_DATA_DIR"); } catch { }
            string cfgFixture = Path.Combine(Path.GetTempPath(),
                "dshguard-startupcfg-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                const int userKeep = 7;
                string cfgSnapRoot = Path.Combine(cfgFixture, "Snapshots");
                Directory.CreateDirectory(Path.Combine(cfgFixture, "Config"));
                Directory.CreateDirectory(cfgSnapRoot);
                // 夹具设置文件：只写"自动快照保留份数"，其余字段反序列化时取类型默认值
                File.WriteAllText(Path.Combine(cfgFixture, "Config", "settings.json"),
                    "{\"AutoSnapshotKeep\":" + userKeep + "}", new UTF8Encoding(false));
                Environment.SetEnvironmentVariable("DSHGUARD_DATA_DIR", cfgFixture);   // ConfigDir 落进夹具

                App.LoadUserConfigForStartup();          // 修复点：裁剪之前先把用户配置读进来
                int adopted = SnapshotManager.SettingsCache.AutoSnapshotKeep;

                GuardPaths.Apply(null, cfgSnapRoot, null);   // 临时仓库，绝不碰真实 Snapshots
                int makeCount = userKeep + 5;
                for (int i = 0; i < makeCount; i++)
                {
                    SnapshotManager.Create(SnapshotManager.KindAuto, "自检-启动顺序", GuardTarget.Web);
                    System.Threading.Thread.Sleep(5);
                }
                App.TrimSnapshotsOnce();
                int autoLeft = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindAuto);
                Check("保留策略：启动清理用的是**用户配置**的份数（不是静态默认 10），清理后剩余数 == 用户配置值",
                    adopted == userKeep && autoLeft == userKeep,
                    $"夹具配 {userKeep} ⇒ 采用 {adopted}；造 {makeCount} 份 ⇒ 清理后剩 {autoLeft} 份（旧行为会剩默认 10）");
            }
            catch (Exception ex) { Check("保留策略：启动顺序夹具", false, ex.Message); }
            finally
            {
                try { Environment.SetEnvironmentVariable("DSHGUARD_DATA_DIR", dataDirPrevCfg); } catch { }
                SnapshotManager.SettingsCache.AutoSnapshotKeep = keepPrevCfg;
                GuardPaths.Apply(null, snapRootPrevCfg, profilePrevCfg);
                try { if (Directory.Exists(cfgFixture)) Directory.Delete(cfgFixture, true); } catch { }
                // 收尾删快照夹具：旧版这里用固定名，每轮开头的前置删会顺手抹掉上一轮，
                // 所以「本段从不删自己的目录」一直看不出来；夹具名带 -<pid> 以后就变成
                // 每跑一次 %TEMP% 攒一个（实测留 11 个子目录）。放这里是因为上面刚把
                // SnapshotRoot 还原，此时目录已无任何写入方。
                try { if (Directory.Exists(testSnapRoot)) Directory.Delete(testSnapRoot, true); } catch { }
            }

            // 保留份数的边界：0 / 负数 / 极大值都必须回落到安全默认 —— 尤其**绝不能返回 ≤ 0**：
            // TrimKind 对 keep<1 会夹到 1，那就等于把用户快照删到只剩一份。
            int nkZero = SettingsManager.NormalizeKeep(0);
            int nkNeg = SettingsManager.NormalizeKeep(-5);
            int nkHuge = SettingsManager.NormalizeKeep(int.MaxValue);
            int nkOk = SettingsManager.NormalizeKeep(7);
            Check("保留份数边界：0 / 负数 / 极大值回落到安全默认（≥1 且不超上限），正常值原样采纳",
                nkZero >= 1 && nkNeg >= 1 && nkHuge >= 1 && nkHuge <= 500 && nkOk == 7,
                $"0→{nkZero} · -5→{nkNeg} · int.MaxValue→{nkHuge} · 7→{nkOk}");
            // 20 这个值专治"显式设置被当成没设置过"：它既不同于任何默认值（10/5），也在合法区间内。
            // ⚠ 判定必须写在 Check 里。原先写成 `if (NormalizeKeep(20) == 20) Check(…, true, …) else Skip(…)`
            //   ⇒ 判定被挪进了 if，Check 的第二个参数**恒为 true**：NormalizeKeep 无论返回什么，
            //     这一条都是 PASS 或 SKIP，**永远不会 FAIL** —— 实现被删掉自检照样全绿，验收因此不可信。
            int nk20 = SettingsManager.NormalizeKeep(20);
            Check("保留份数：显式设置的 20 被采纳（不再当成「没设置过」）", nk20 == 20, $"20→{nk20}");

            // ══════ 23″. 采集清单必须含 <ProfileDir>\plugins\（本地链接插件的实体在这里） ══════
            // 现场缺陷 ②：采集清单只有 package.json / cordis*.yml / pnpm-* / *.mjs，**没有 plugins\** ⇒
            //   本机 dsh-imagegen 是 link:./plugins/dsh-imagegen，那个 19KB 的 index.js 一份快照都没采到，
            //   回滚时"插件在、内容回不来"。这里钉住三件事：不存在不报错 / 存在就采到 / 超限如实标注。
            int keepPrevPl = SnapshotManager.SettingsCache.AutoSnapshotKeep;
            string snapRootPrevPl = GuardPaths.SnapshotRoot;
            string profilePrevPl = GuardPaths.ProfileDir;
            string plFixture = Path.Combine(Path.GetTempPath(),
                "dshguard-plugincap-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string plSnapRoot = Path.Combine(plFixture, "Snapshots");
                string plProfile = Path.Combine(plFixture, "profile");
                Directory.CreateDirectory(plSnapRoot);
                Directory.CreateDirectory(plProfile);
                File.WriteAllText(Path.Combine(plProfile, "package.json"), "{\"name\":\"selftest-fixture\"}");
                GuardPaths.Apply(null, plSnapRoot, plProfile);

                // ① plugins\ 不存在：跳过即可 —— 不报错，也不该因此少采别的文件
                var snapNoPl = SnapshotManager.Create(SnapshotManager.KindManual, "自检-无 plugins", GuardTarget.Web);
                Check("采集清单：profile 没有 plugins\\ 目录时不报错，其余文件照常采集",
                    snapNoPl != null && snapNoPl.Files.Any(f => f.Name == "profile-package.json" && f.Restorable),
                    snapNoPl == null ? "建快照失败" : $"{snapNoPl.RestorableCount} 个可回滚文件");

                // ② plugins\ 存在：里面的文件必须被采到，且回滚目标必须落在 profile 之下
                string plDir = Path.Combine(plProfile, "plugins", "dsh-selftest-link");
                Directory.CreateDirectory(plDir);
                File.WriteAllText(Path.Combine(plDir, "index.js"), "export const fixtureMarker = 'selftest';");
                var snapPl = SnapshotManager.Create(SnapshotManager.KindManual, "自检-有 plugins", GuardTarget.Web);

                // P1 落地后采集名是**扁平**的：profile-plugins-dsh-selftest-link-index.js（分隔符换成 -），
                // 不是 profile-plugins/... —— 所以判据用 "profile-plugins-" 前缀，两种写法都能认。
                static bool IsPluginsEntry(SnapshotManager.SnapshotFile f)
                {
                    string n = f.Name.Replace('\\', '/');
                    return n.StartsWith("profile-plugins-", StringComparison.OrdinalIgnoreCase)
                        || n.StartsWith("profile-plugins/", StringComparison.OrdinalIgnoreCase);
                }

                var plEntry = snapPl?.Files.FirstOrDefault(IsPluginsEntry);
                if (plEntry == null)
                    Check("采集清单：profile 的 plugins\\ 被采集（含子目录文件）且回滚目标在 profile 之下", false,
                        "采集清单里没有 plugins\\ 条目（P1 未落地？）");
                else
                {
                    bool copied = File.Exists(Path.Combine(snapPl!.Dir, plEntry.Name));
                    // Target 必须**在 profile 之下**（不是"前缀像"就行）：逐段比对，
                    // 既挡住 C:\...\profile-other\... 这种同前缀不同目录，也挡住指向 plugins 目录本身。
                    string fullTarget;
                    try { fullTarget = Path.GetFullPath(plEntry.Target); } catch { fullTarget = ""; }
                    string profileFull;
                    try { profileFull = Path.GetFullPath(plProfile).TrimEnd(Path.DirectorySeparatorChar); } catch { profileFull = plProfile; }
                    bool underProfile = fullTarget.Length > 0
                        && (fullTarget.StartsWith(profileFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                            || fullTarget.StartsWith(profileFull + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                    // 落位必须是**文件**且真的在 plugins 子树里；绝不能是 plugins 目录本身（回滚时 File.Copy 会炸）
                    bool isFileInPlugins = underProfile
                        && File.Exists(fullTarget)
                        && fullTarget.Substring(profileFull.Length).TrimStart('\\', '/')
                            .StartsWith("plugins" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                    // 复算 ResolveTarget：证明"扁平名 → Target"这条链路本身也把路径放在 profile 之下
                    var probe = new SnapshotManager.SnapshotFile { Name = plEntry.Name };
                    SnapshotManager.ResolveTarget(probe, GuardTarget.Web);
                    bool roundTrip =
                        SnapshotManager.CheckRestoreTarget(probe.Target, GuardTarget.Web) == SnapshotManager.RestoreTargetVerdict.Allowed
                        && SnapshotManager.CheckRestoreTarget(fullTarget, GuardTarget.Web) == SnapshotManager.RestoreTargetVerdict.Allowed;
                    Check("采集清单：profile 的 plugins\\ 被采集（含子目录文件）且回滚目标在 profile 之下",
                        copied && plEntry.Restorable && isFileInPlugins && roundTrip,
                        $"{plEntry.Name} → {(plEntry.Target.Length > 0 ? plEntry.Target : "(不可回滚)")}"
                        + $" · 文件已落快照={copied} · 在 plugins 子树内={isFileInPlugins} · 回滚判据放行={roundTrip}");
                }

                // ③ 上限：塞远超上限的量，必须"如实标注未完整采集"，而不是静默丢或整份失败。
                //    条数/字节都按常量现算，不写死数字（上限日后调大调小，这条断言不该跟着红）。
                string plBulk = Path.Combine(plProfile, "plugins", "bulk");
                Directory.CreateDirectory(plBulk);
                int bulkN = SnapshotManager.PluginsMaxFiles + 50;
                for (int i = 0; i < bulkN; i++)
                    File.WriteAllText(Path.Combine(plBulk, $"f{i:D4}.js"), "// fixture");
                var snapBulk = SnapshotManager.Create(SnapshotManager.KindManual, "自检-plugins 超限", GuardTarget.Web);
                var bulkPl = snapBulk?.Files.Where(IsPluginsEntry).ToList() ?? new List<SnapshotManager.SnapshotFile>();
                if (bulkPl.Count == 0)
                    Check("采集上限：plugins\\ 超限时如实标注「未完整采集」，且不是一份都不采", false,
                        "超限场景下一个 plugins 文件都没采到（P1 未落地？）");
                else
                {
                    // 说明只走 manifest 字段（绝不作 profile- 前缀的跳过项 —— 那会被 ResolveTarget 映成
                    // 指向 plugins **目录**的合法 Target，回滚时 File.Copy 报错）
                    bool noteHasLimit = snapBulk!.CaptureNote.Contains("未完整", StringComparison.Ordinal)
                                     && snapBulk.CaptureNote.Contains("plugins", StringComparison.OrdinalIgnoreCase);
                    // 跨重启可见：从盘上的 manifest.json 读回来的快照也得带这条说明
                    var reloaded = SnapshotManager.ListNative().FirstOrDefault(s => s.Id == snapBulk.Id);
                    bool persisted = reloaded != null && reloaded.CaptureNote == snapBulk.CaptureNote;
                    // "不是一份都不采"：确实采到了，且没超过上限（超了说明上限没生效）
                    bool tookSome = bulkPl.Count > 0 && bulkPl.Count <= SnapshotManager.PluginsMaxFiles;
                    bool tookAll = bulkPl.Count == bulkN;   // 上限失效会把全部都采进来
                    // 说明不许变成任何"指向目录"的条目：所有 plugins 条目的回滚目标都必须是可放行的**文件**
                    bool noDirEntry = bulkPl.All(f => f.Restorable
                        && SnapshotManager.CheckRestoreTarget(f.Target, GuardTarget.Web) == SnapshotManager.RestoreTargetVerdict.Allowed
                        && File.Exists(f.Target));
                    Check("采集上限：plugins\\ 超限时如实标注「未完整采集」，且不是一份都不采",
                        noteHasLimit && persisted && tookSome && !tookAll && noDirEntry,
                        $"造 {bulkN + 1} 个 plugins 文件（上限 {SnapshotManager.PluginsMaxFiles}）⇒ 采到 {bulkPl.Count} 个"
                        + $" · manifest 有标注={noteHasLimit} · 读回一致={persisted}"
                        + $" · 全采了(上限失效)={tookAll} · 无目录条目={noDirEntry}"
                        + $" · 说明=\"{snapBulk.CaptureNote}\"");
                }
            }
            catch (Exception ex) { Check("采集清单：plugins\\ 夹具", false, ex.Message); }
            finally
            {
                SnapshotManager.SettingsCache.AutoSnapshotKeep = keepPrevPl;
                GuardPaths.Apply(null, snapRootPrevPl, profilePrevPl);
                try { if (Directory.Exists(plFixture)) Directory.Delete(plFixture, true); } catch { }
            }

            // ══════ 23⁗. 回滚写入链路真实往返（此前 SnapshotManager.Restore 自检零覆盖） ══════
            // 「已实测安装 / 卸载」不等于「已实测回滚」：回滚的唯一数据层写入口是
            //   SnapshotManager.Restore(snap, restoreNames, scope)（GUI 里的 DoRestore 只是它的确认框外壳），
            //   在这条自检之前全仓没有一处真的调过它 ⇒ 写入链路从未被执行验证。
            // 本块三层：① 正路（改盘 → 回滚 ⇒ 内容真的写回 + 报告 ✅ + 汇总 FullyRestored + 有回滚前备份）；
            //           ② 反例（点名不存在的条目 ⇒ 一个字节都不动，报告是 ⛔ 而不是 ✅）；
            //           ③ 反例（快照里那份被改坏 ⇒ 哈希不符拒绝还原，盘上内容不被覆盖成坏内容）。
            // ⚠ restoreNames 一律显式点名，**绝不传 null**：null = 全部可回滚文件，而夹具换不了 ~/.dsh 根
            //   （GuardPaths.DshHome 由 UserProfile 拼成，Apply 改不了它）⇒ 会把真实 home-* 条目一起写回去。
            string snapRootPrevRb = GuardPaths.SnapshotRoot;
            string profilePrevRb = GuardPaths.ProfileDir;
            string rbFixture = Path.Combine(Path.GetTempPath(),
                "dshguard-restore-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string rbSnapRoot = Path.Combine(rbFixture, "Snapshots");
                string rbProfile = Path.Combine(rbFixture, "profile");
                Directory.CreateDirectory(rbSnapRoot);
                Directory.CreateDirectory(rbProfile);
                string rbPkg = Path.Combine(rbProfile, "package.json");
                const string rbSaved = "{\"name\":\"selftest-restore-roundtrip\",\"marker\":\"snapshot\"}";
                const string rbChanged = "{\"name\":\"selftest-restore-roundtrip\",\"marker\":\"changed-after-snapshot\"}";
                File.WriteAllText(rbPkg, rbSaved);
                GuardPaths.Apply(null, rbSnapRoot, rbProfile);

                var rbSnap = SnapshotManager.Create(SnapshotManager.KindManual, "自检-回滚写入往返", GuardTarget.Web);
                var rbFile = rbSnap?.Files.FirstOrDefault(f => f.Name == "profile-package.json");
                if (rbSnap == null || rbFile == null || !rbFile.Restorable)
                {
                    Check("回滚写入链路：Restore 真的把文件写回盘上（不是只出报告）", false,
                        rbSnap == null ? "建快照失败（Create 返回 null）" : "快照里没有可回滚的 profile-package.json 条目");
                }
                else
                {
                    // ① 正路：先把盘上内容改掉，再回滚 —— 内容必须被写回快照那一份
                    File.WriteAllText(rbPkg, rbChanged);
                    var rbReport = SnapshotManager.Restore(rbSnap, new[] { rbFile.Name }, rbSnap.Scope);
                    var rbSum = SnapshotManager.SummarizeRestoreReport(rbReport);
                    string rbAfter = File.Exists(rbPkg) ? File.ReadAllText(rbPkg) : "";
                    bool rbWroteBack = rbAfter == rbSaved;
                    bool rbHasSuccess = rbReport.Any(l =>
                        SnapshotManager.ClassifyRestoreLine(l) == SnapshotManager.RestoreLineOutcome.Success);
                    bool rbHasBackupLine = rbReport.Any(l => l.StartsWith("🛟", StringComparison.Ordinal));
                    Check("回滚写入链路：Restore 真的把文件写回盘上（内容复位 / 报告 ✅ / 汇总 FullyRestored / 回滚前自动备份）",
                        rbWroteBack && rbHasSuccess && rbSum.FullyRestored && rbHasBackupLine,
                        $"盘上已复位={rbWroteBack} · 报告有✅={rbHasSuccess} · FullyRestored={rbSum.FullyRestored}"
                        + $" · 回滚前备份行={rbHasBackupLine} · 成功={rbSum.Success} · 失败={rbSum.Failed}"
                        + $" · 未执行={rbSum.NotPerformed} · 未核实={rbSum.Unverified}");

                    // ② 反例：点名的条目不存在 ⇒ 一个字节都不许动，且必须是 ⛔ 而不是 ✅
                    File.WriteAllText(rbPkg, rbChanged);
                    var rbNone = SnapshotManager.Restore(rbSnap, new[] { "profile-nope.json" }, rbSnap.Scope);
                    var rbNoneSum = SnapshotManager.SummarizeRestoreReport(rbNone);
                    bool rbNoneLine = rbNone.Contains(SnapshotManager.NoRestorableFilesLine);
                    bool rbUntouched = File.Exists(rbPkg) && File.ReadAllText(rbPkg) == rbChanged;
                    Check("回滚反例：点名的条目不存在 ⇒ 一个字节都不动，报告是 ⛔ 而不是 ✅",
                        rbNoneLine && rbUntouched && rbNoneSum.Success == 0 && !rbNoneSum.FullyRestored,
                        $"有⛔行={rbNoneLine} · 盘上未动={rbUntouched} · 成功={rbNoneSum.Success}"
                        + $" · FullyRestored={rbNoneSum.FullyRestored}");

                    // ③ 反例：快照里那份被改坏 ⇒ 哈希不符必须拒绝，盘上内容不许被覆盖成坏内容
                    string rbSnapCopy = Path.Combine(rbSnap.Dir, rbFile.Name);
                    if (!File.Exists(rbSnapCopy))
                    {
                        Check("回滚反例：快照内容被改动 ⇒ 哈希不符拒绝还原，盘上内容不被覆盖", false,
                            "快照目录里找不到采集到的那份文件");
                    }
                    else
                    {
                        File.WriteAllText(rbSnapCopy, "{\"name\":\"tampered\"}");
                        File.WriteAllText(rbPkg, rbChanged);
                        var rbBad = SnapshotManager.Restore(rbSnap, new[] { rbFile.Name }, rbSnap.Scope);
                        bool rbBadFailed = rbBad.Any(l =>
                            SnapshotManager.ClassifyRestoreLine(l) == SnapshotManager.RestoreLineOutcome.Failed);
                        bool rbBadKept = File.Exists(rbPkg) && File.ReadAllText(rbPkg) == rbChanged;
                        bool rbBadNoSuccess = !rbBad.Any(l =>
                            SnapshotManager.ClassifyRestoreLine(l) == SnapshotManager.RestoreLineOutcome.Success);
                        Check("回滚反例：快照内容被改动 ⇒ 哈希不符拒绝还原，盘上内容不被覆盖",
                            rbBadFailed && rbBadKept && rbBadNoSuccess,
                            $"有失败行={rbBadFailed} · 盘上原内容保住={rbBadKept} · 没有✅行={rbBadNoSuccess}");
                    }
                }
            }
            catch (Exception ex) { Check("回滚写入链路：夹具", false, ex.Message); }
            finally
            {
                GuardPaths.Apply(null, snapRootPrevRb, profilePrevRb);
                try { if (Directory.Exists(rbFixture)) Directory.Delete(rbFixture, true); } catch { }
            }

            // ══════ 23‴. 「自动-时间」快照策略（引擎每连续运行满 1 小时一份） ══════
            // 用户要求：新增一档与「自动-插件」（动作前预存）**完全不同**的触发方式 —— 时间驱动，
            //   引擎运行满 1 小时自动存，且必须是"每满一小时一份"（长时间挂机也要有多个还原点），
            //   而不是"启动后 1 小时只存一次"。
            // 本块的断言分四层：
            //   ① 档位本身（kind / 标签 / 配额常量）；
            //   ② 纯函数判据的边界（59:59 不存、60:00 存、同一门槛只存一次、逐小时递增）；
            //   ③ 真的接线（走 MainWindow.MaybeTakeTimedSnapshotForTest 会真存出一份 kind=timed 的快照）；
            //   ④ 反例（去掉判据 / 砍掉配额裁剪 / 改回"只存一次" / 引擎停止不清零 —— 各会红哪条）。
            // 用 %TEMP% 夹具，绝不碰用户真实 Snapshots。
            string snapRootPrevTd = GuardPaths.SnapshotRoot;
            string profilePrevTd = GuardPaths.ProfileDir;
            double eggPrevTd = Mascot.EggChance;
            string tdFixture = Path.Combine(Path.GetTempPath(),
                "dshguard-timed-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                // 彩蛋钉死：AddEvent 每次记事件都会掷一次 2% 的彩蛋骰，掷中会**额外**追一条事件，
                // 让"最后一条事件"不再是快照那条。本块的断言要读最后一条事件，先把骰子按到 0。
                Mascot.EggChance = 0;

                string tdSnapRoot = Path.Combine(tdFixture, "Snapshots");
                string tdProfile = Path.Combine(tdFixture, "profile");
                Directory.CreateDirectory(tdSnapRoot);
                Directory.CreateDirectory(tdProfile);
                File.WriteAllText(Path.Combine(tdProfile, "package.json"), "{\"name\":\"selftest-timed\"}");
                GuardPaths.Apply(null, tdSnapRoot, tdProfile);

                long hour = SnapshotManager.RunSecondsPerHour;

                // ── ① 档位本身 ──
                Check("自动-时间：KindTimed 的标签是「自动-时间」",
                    SnapshotManager.KindLabel(SnapshotManager.KindTimed) == "自动-时间",
                    $"kind=\"{SnapshotManager.KindTimed}\" ⇒ 标签 \"{SnapshotManager.KindLabel(SnapshotManager.KindTimed)}\"");
                Check("自动-时间：配额常量 TimedKeep > 0（否则 TrimKind 会把这一档删到只剩 1 份）",
                    SnapshotManager.TimedKeep > 0,
                    $"TimedKeep={SnapshotManager.TimedKeep}");
                Check("自动-时间：门距恰好是 1 小时（改大改小都会让「满 1 小时」这条失去意义）",
                    SnapshotManager.TimedSnapshotEverySeconds == hour && hour == 3600,
                    $"门距={SnapshotManager.TimedSnapshotEverySeconds} 秒，RunSecondsPerHour={hour}");

                // ── ② 纯函数判据的边界（真跑 ShouldTakeTimedSnapshot）──
                bool t5959 = SnapshotManager.ShouldTakeTimedSnapshot(hour - 1, 0);
                bool t6000 = SnapshotManager.ShouldTakeTimedSnapshot(hour, 0);
                Check("自动-时间判据：59 分 59 秒不存、恰好 60 分存（边界取「大于等于门槛」）",
                    !t5959 && t6000,
                    $"59:59 ⇒ {t5959}（期望 False）· 60:00 ⇒ {t6000}（期望 True）");

                // 同一门槛只存一次：结算点是每 30 秒一跳，61 分若还判"该存"就会连存
                bool t6100 = SnapshotManager.ShouldTakeTimedSnapshot(hour + 60, hour);
                Check("自动-时间判据：61 分不再重复存（上一份已把门槛推进到 3600）",
                    !t6100,
                    $"ran=61 分 lastTaken=60 分 ⇒ {t6100}（期望 False）");

                bool t120 = SnapshotManager.ShouldTakeTimedSnapshot(2 * hour, hour);
                bool t180 = SnapshotManager.ShouldTakeTimedSnapshot(3 * hour, 2 * hour);
                bool t11959 = SnapshotManager.ShouldTakeTimedSnapshot(2 * hour - 1, hour);
                Check("自动-时间判据：120 分 / 180 分各再存一次，未到下一门槛不存",
                    t120 && t180 && !t11959,
                    $"120 分 ⇒ {t120} · 180 分 ⇒ {t180} · 119:59 ⇒ {t11959}（期望 True/True/False）");

                // 端到端：结算点每 30 秒一跳跑满 4 小时，必须恰好 4 份、且都落在整点
                var tdMarks = new List<long>();
                long tdRan = 0, tdLast = 0;
                for (int tick = 1; tick <= 4 * 60 * 2; tick++)
                {
                    tdRan += 30;
                    if (!SnapshotManager.ShouldTakeTimedSnapshot(tdRan, tdLast)) continue;
                    tdMarks.Add(tdRan);
                    tdLast = SnapshotManager.TimedSnapshotNextMark(tdRan, tdLast);
                }
                Check("自动-时间判据：跑满 4 小时（480 个 30 秒结算点）恰好存 4 份，落在 1h/2h/3h/4h",
                    tdMarks.Count == 4 && tdMarks[0] == hour && tdMarks[1] == 2 * hour
                        && tdMarks[2] == 3 * hour && tdMarks[3] == 4 * hour,
                    $"共存 {tdMarks.Count} 份：{string.Join(", ", tdMarks.Select(m => $"{m / 3600}h{(m % 3600) / 60:D2}m"))}");

                // 引擎停止后清零（EndRunClock）⇒ 累计与门槛都归 0，重启后重新数满 1 小时
                w.SetTimedRunStateForTest(3 * hour, 2 * hour);
                var beforeStop = w.TimedRunStateForTest();
                w.EndRunClockForTest();
                var afterStop = w.TimedRunStateForTest();
                Check("自动-时间：引擎停止后运行累计与门槛一起清零（重新启动从 0 重新数满 1 小时）",
                    beforeStop.ranSeconds == 3 * hour && beforeStop.lastTakenAt == 2 * hour
                        && afterStop.ranSeconds == 0 && afterStop.lastTakenAt == 0,
                    $"停止前 {beforeStop.ranSeconds}s / 门槛 {beforeStop.lastTakenAt}s"
                        + $" ⇒ 停止后 {afterStop.ranSeconds}s / 门槛 {afterStop.lastTakenAt}s");

                // ── ③ 真接线：走正式入口（MaybeTakeTimedSnapshot）必须真存出一份 kind=timed 的快照 ──
                // 顺带当反例：同样摆位、只把 ran 降到 59:59，就不该多出任何一份
                int timedBefore = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindTimed);
                w.SetTimedRunStateForTest(hour - 1, 0);
                w.MaybeTakeTimedSnapshotForTest();
                int timedAt5959 = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindTimed);
                Check("自动-时间接线：59 分 59 秒时走正式入口不会存出快照",
                    timedAt5959 == timedBefore,
                    $"{timedBefore} 份 ⇒ {timedAt5959} 份（期望不变）");

                w.SetTimedRunStateForTest(hour, 0);
                w.MaybeTakeTimedSnapshotForTest();
                var tdSnaps = SnapshotManager.ListNative().Where(s => s.Kind == SnapshotManager.KindTimed).ToList();
                Check("自动-时间接线：60 分时走正式入口真存出一份 kind=timed 的快照",
                    tdSnaps.Count == timedBefore + 1
                        && tdSnaps.Any(s => s.KindLabel == "自动-时间"),
                    $"kind=timed 共 {tdSnaps.Count} 份，最新一份标签 \"{tdSnaps.FirstOrDefault()?.KindLabel ?? "(无)"}\"");

                // 后台静默 + 事件：不弹窗，只记一条 EventKind.Update 的中性事件（与"保存快照"同档）
                var lastEv = MainWindow.LastEventForTest();
                Check("自动-时间事件：记一条「已创建快照备份（…）」且档位为 Update（与保存快照同类），不弹窗",
                    lastEv.Text.Contains("已创建快照备份") && lastEv.Text.Contains("连续运行")
                        && lastEv.Kind == MainWindow.EventKind.Update,
                    $"kind={lastEv.Kind} 文本=\"{lastEv.Text}\"");

                // 不做重复存：门槛已推进到 3600，同一位置再走一次不该再产出
                w.SetTimedRunStateForTest(hour, hour);
                w.MaybeTakeTimedSnapshotForTest();
                int afterAgain = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindTimed);
                Check("自动-时间接线：同一门槛再走一次不会重复存（不会每 30 秒冒一份）",
                    afterAgain == tdSnaps.Count,
                    $"{tdSnaps.Count} 份 ⇒ {afterAgain} 份（期望不变）");

                // ── ④ 配额与裁剪：造超量夹具，TrimAll 必须把这一档压回 TimedKeep 份 ──
                // 同时先埋两个**别的档**的哨兵：裁剪是"只动本档"还是"顺手多删"，要靠它们证。
                // 哨兵必须真实存在于夹具仓库里 —— 少了它们，下面那条断言就会因为
                // "本来就没有别的档 ⇒ 数出来是 0" 而误红（甚至反过来把恒真的条件当成验过了）。
                var manualSentinel = SnapshotManager.Create(SnapshotManager.KindManual, "自检-自动时间夹具的手动哨兵", GuardTarget.Web);
                var preSentinel = SnapshotManager.Create(SnapshotManager.KindPreRestore, "自检-自动时间夹具的回滚前哨兵", GuardTarget.Web);
                var autoSentinel = SnapshotManager.Create(SnapshotManager.KindAuto, "自检-自动时间夹具的自动插件哨兵", GuardTarget.Web);
                Check("自动-时间配额：夹具里先埋好手动 / 回滚前 / 自动-插件 三个哨兵（供下面验「只动本档」）",
                    manualSentinel != null && preSentinel != null && autoSentinel != null,
                    $"手动={manualSentinel != null} 回滚前={preSentinel != null} 自动-插件={autoSentinel != null}");

                // ⚠ 真机自检 FAIL 订正：SnapshotManager.Create 内部**已经**调了 TrimAll（SnapshotManager.cs:328），
                //   每造一份就被立刻裁回 TimedKeep ⇒ "先造到超量再裁"这个前提永远不成立（timedMade 恒 = 5）。
                //   这里改为绕过 Create，用 SelfTestManifest（与下面 3b 越界/哈希夹具同一手法）直接在夹具
                //   仓库里手工铺 TimedKeep + 3 份 kind=timed 清单目录（id 按字典序递增 = 时间递增，
                //   裁剪顺序稳定），再调 TrimAll 验证裁剪。
                int timedMade = SnapshotManager.TimedKeep + 3;
                for (int i = 0; i < timedMade; i++)
                {
                    string tdId = $"20990101-0000{i:00}-timed";
                    string tdDir = Directory.CreateDirectory(Path.Combine(SnapshotManager.SnapshotRoot, tdId)).FullName;
                    File.WriteAllText(Path.Combine(tdDir, "manifest.json"),
                        SelfTestManifest(tdId, SnapshotManager.KindTimed, $"自检-自动时间超量 {i}", ""));
                }
                SnapshotManager.TrimAll();
                int timedKept = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindTimed);
                Check("自动-时间配额：TrimAll 把这一档裁到 TimedKeep 份（不裁就是每小时无限堆积）",
                    timedKept == SnapshotManager.TimedKeep,
                    $"手工铺了 {timedMade} 份 ⇒ 裁剪后剩 {timedKept} 份（上限 {SnapshotManager.TimedKeep}）");

                // 反例（防改过头）：别的档不受影响 —— 三个哨兵必须一份不少地活着。
                // 这正是"把裁剪写成 TrimKind 之外的新逻辑 / 误传 kind"时会红的那条。
                var still = SnapshotManager.ListNative();
                bool manualStill = still.Any(s => s.Id == manualSentinel!.Id);
                bool preStill = still.Any(s => s.Id == preSentinel!.Id);
                bool autoStill = still.Any(s => s.Id == autoSentinel!.Id);
                Check("自动-时间配额：裁剪只动这一档，手动 / 回滚前 / 自动-插件 的哨兵都不受影响",
                    manualStill && preStill && autoStill,
                    $"手动哨兵={manualStill} · 回滚前哨兵={preStill} · 自动-插件哨兵={autoStill}"
                        + $" · 自动-时间剩 {timedKept} 份");

                // 界面口径串：两处（快照页一行 + 悬停里的完整口径）都要报出这一档
                // ⚠ 视图名必须是小写 "snapshots"：ShowViewForTest 是精确匹配的小写开关，
                //   写成 "Snapshots" 会落进 default 分支切到状态页，断言就成了"验错页面"。
                w.ShowViewForTest("snapshots");
                string snapRootLine = w.PageTextsForTest("SnapRootText");
                Check("自动-时间界面口径：快照页那行与保留策略串都报出「自动-时间」",
                    snapRootLine.Contains("自动-时间") && snapRootLine.Contains("自动-插件")
                        && SnapshotManager.RetentionText.Contains("自动-时间")
                        && SnapshotManager.RetentionText.Contains("自动-插件"),
                    $"页内=\"{(snapRootLine.Length > 90 ? snapRootLine.Substring(0, 90) + "…" : snapRootLine)}\" · 口径=\"{SnapshotManager.RetentionText}\"");
            }
            catch (Exception ex) { Check("自动-时间策略夹具", false, ex.Message); }
            finally
            {
                Mascot.EggChance = eggPrevTd;
                GuardPaths.Apply(null, snapRootPrevTd, profilePrevTd);
                try { if (Directory.Exists(tdFixture)) Directory.Delete(tdFixture, true); } catch { }
            }

            // ══════ 24. 快照页「回退插件」那一行：插件清单按**结构**解析（第 36 批修的真实 bug） ══════
            // 现场：真实 pnpm-lock 的缩进是 importers:(0) → `  .:`(2) → `    dependencies:`(4) → `      '@scope/name':`(6)。
            // 老实现写死"依赖名行缩进 = 4 格"，于是恒解析出空表 ⇒ 连"卸载插件"自动存的快照都显示「不涉及」。
            // 这里用**本机真实结构**的片段（含 6 格依赖名 + specifier/version + 引号/无引号/单引号三种写法）钉住：
            // 一份是 A@1.0.0 + B@0.9.0（外带一个 devDependency 必须被忽略），另一份 A 换成 2.0.0 并删掉 B。
            string lockOld =
                "lockfileVersion: '9.0'\n" +
                "settings:\n" +
                "  autoInstallPeers: true\n" +
                "importers:\n" +
                "\n" +
                "  .:\n" +
                "    dependencies:\n" +
                "      '@scope/a-plugin':\n" +
                "        specifier: ^1.0.0\n" +
                "        version: 1.0.0\n" +
                "      b-plugin:\n" +
                "        specifier: ^0.9.0\n" +
                "        version: 0.9.0\n" +
                "    devDependencies:\n" +
                "      'dev-only-tool':\n" +
                "        specifier: ^3.0.0\n" +
                "        version: 3.0.0\n" +
                "packages:\n" +
                "  '@scope/a-plugin@1.0.0':\n" +
                "    resolution: {integrity: sha512-xxx}\n";
            string lockNew =
                "lockfileVersion: '9.0'\n" +
                "settings:\n" +
                "  autoInstallPeers: true\n" +
                "importers:\n" +
                "\n" +
                "  .:\n" +
                "    dependencies:\n" +
                "      '@scope/a-plugin':\n" +
                "        specifier: ^2.0.0\n" +
                "        version: 2.0.0\n" +
                "    devDependencies:\n" +
                "      'dev-only-tool':\n" +
                "        specifier: ^3.0.0\n" +
                "        version: 3.0.0\n" +
                "packages:\n" +
                "  '@scope/a-plugin@2.0.0':\n" +
                "    resolution: {integrity: sha512-yyy}\n";
            var lockChanged = SnapshotManager.ChangedPlugins(lockOld, lockNew);
            Check("插件清单按结构解析（真实 6 格缩进）：版本变了的 A 与消失的 B 都要报出来，devDependencies 不算",
                lockChanged.Count == 2 &&
                lockChanged.Contains("@scope/a-plugin", StringComparer.OrdinalIgnoreCase) &&
                lockChanged.Contains("b-plugin", StringComparer.OrdinalIgnoreCase) &&
                !lockChanged.Contains("dev-only-tool", StringComparer.OrdinalIgnoreCase),
                "识别出：" + (lockChanged.Count > 0 ? string.Join("、", lockChanged) : "（空）"));
            var lockSame = SnapshotManager.ChangedPlugins(lockNew, lockNew);
            Check("两份相同的清单 ⇒ 真的没有插件变化（空表）",
                lockSame.Count == 0 &&
                SnapshotManager.HasImporterDeps(lockNew) && SnapshotManager.HasImporterDeps(lockOld),
                $"相同文本报出 {lockSame.Count} 个；清单可比={SnapshotManager.HasImporterDeps(lockNew)}");

            // ══════ 24′. bug：回滚确认框把"根本没变的插件"也数进去（现场：只升级 1 个插件，却写 7 个）══════
            // 根因：pnpm v9 锁文件里**同一个已解析版本**会带同伴依赖后缀 `(...)`；快照当时与现在解析出的同伴
            // 不同（`0.4.7` vs `0.4.7(@deepseek-ai/schemastery@3.18.2)`）就被"整串比较"判成版本变了。
            // 修法：比较与展示都先过 SnapshotManager.NormalizeLockVersion（只剥核心版本号；git 源原样保留）。
            string nvPlain = SnapshotManager.NormalizeLockVersion("1.47.0");
            string nvOne = SnapshotManager.NormalizeLockVersion("0.4.7(@deepseek-ai/schemastery@3.18.2)");
            string nvTwo = SnapshotManager.NormalizeLockVersion("0.11.6(@deepseek-ai/schemastery@3.18.2)(react@18.3.1)");
            string nvGit = SnapshotManager.NormalizeLockVersion("github.com/o/r/1a2b3c4d5e6f7890");
            Check("版本归一化：同伴依赖后缀 `(...)` 一律剥掉；无后缀、空串保持原样",
                nvPlain == "1.47.0" && nvOne == "0.4.7" && nvTwo == "0.11.6" &&
                SnapshotManager.NormalizeLockVersion("") == "" &&
                SnapshotManager.NormalizeLockVersion(null) == "" &&
                SnapshotManager.NormalizeLockVersion("   ") == "",
                $"无后缀={nvPlain} · 1 个后缀={nvOne} · 2 个后缀={nvTwo}");
            Check("版本归一化：git 源（无核心版本号）原样保留 ⇒ 仍按整串比较，git 判据不回归",
                nvGit == "github.com/o/r/1a2b3c4d5e6f7890" &&
                SnapshotManager.NormalizeLockVersion("github.com/o/r/1a2b3c4d5e6f7890(react@18.3.1)")
                    == "github.com/o/r/1a2b3c4d5e6f7890(react@18.3.1)",
                nvGit);

            // 现场那 5 条"假差异"用的就是**真实字符串**：归一化后必须一个都不报；
            // 真升版的（0.10.0 → 0.11.0）与"快照里没有、后来新装的 git 源"仍要报（回滚会把新装的移掉）。
            string LockWith((string Name, string Ver)[] deps)
            {
                var body = new List<string> { "lockfileVersion: '9.0'", "importers:", "", "  .:", "    dependencies:" };
                foreach (var (nm, ver) in deps)
                {
                    body.Add($"      '{nm}':");
                    body.Add("        specifier: ^1.0.0");
                    body.Add($"        version: {ver}");
                }
                return string.Join("\n", body) + "\n";
            }
            var fakeSnapLock = LockWith(new[]
            {
                ("@furongjun1999/dsh-memory", "0.4.7"),
                ("dsh-client-auto-continue", "0.11.6(react@18.3.1)"),
                ("dsh-context", "0.10.1(react@18.3.1)"),
                ("dshmarket", "1.47.0"),
                ("dsh-univer-office", "0.3.0(react@18.3.1)"),
                ("@changfenhuang/dsh-genui", "0.10.0")
            });
            var fakeNowLock = LockWith(new[]
            {
                ("@furongjun1999/dsh-memory", "0.4.7(@deepseek-ai/schemastery@3.18.2)"),
                ("dsh-client-auto-continue", "0.11.6(@deepseek-ai/schemastery@3.18.2)(react@18.3.1)"),
                ("dsh-context", "0.10.1(@deepseek-ai/schemastery@3.18.2)(react@18.3.1)"),
                ("dshmarket", "1.47.0(@deepseek-ai/schemastery@3.18.2)"),
                ("dsh-univer-office", "0.3.0(@deepseek-ai/schemastery@3.18.2)(react@18.3.1)"),
                ("@changfenhuang/dsh-genui", "0.11.0"),
                ("dsh-codearts-auth", "github.com/changfenhuang/dsh-codearts-auth/1a2b3c4")
            });
            var realDiff = SnapshotManager.ChangedPlugins(fakeSnapLock, fakeNowLock);
            Check("回滚清单只报**真差异**：同伴后缀造成的 5 条假差异不算，真升版 1 个 + 新装 1 个才算（现场 7 → 2）",
                realDiff.Count == 2 &&
                realDiff.Contains("@changfenhuang/dsh-genui", StringComparer.OrdinalIgnoreCase) &&
                realDiff.Contains("dsh-codearts-auth", StringComparer.OrdinalIgnoreCase) &&
                !realDiff.Contains("@furongjun1999/dsh-memory", StringComparer.OrdinalIgnoreCase) &&
                !realDiff.Contains("dshmarket", StringComparer.OrdinalIgnoreCase),
                "判出：" + (realDiff.Count > 0 ? string.Join("、", realDiff) : "（空）"));
            Check("git 源仍是整串比较：写法一变就如实报差异，不因归一化而漏判",
                SnapshotManager.ChangedPlugins(
                    LockWith(new[] { ("git-plugin", "github.com/o/r/1a2b3c4") }),
                    LockWith(new[] { ("git-plugin", "github.com/o/r/1a2b3c4(react@18.3.1)") })).Count == 1,
                "git 源两侧写法不同 ⇒ 判为差异（有意保留）");

            // 容错 + "根本无法比较"：空文本、只有 importers: 无依赖段、只有注释都不允许抛出，且必须返回空表。
            // 老快照来自更早的版本、没有锁文件 ⇒ 左侧没有清单 ⇒ 不能冒充"没有变化"（界面那一行仍显示「不涉及」，
            // 但悬停会说明"无法判断"）。
            var noData = new (string Name, string? Text)[]
            {
                ("空文本", ""),
                ("空白文本", "   \n\n  "),
                ("null", null),
                ("只有 importers: 没有依赖段", "lockfileVersion: '9.0'\nimporters:\n\n  .: {}\n"),
                ("只有注释", "# 什么都没有\n")
            };
            bool noThrow = true, allEmpty = true;
            var noDataDetail = new List<string>();
            foreach (var (nm, tx) in noData)
            {
                try
                {
                    var r = SnapshotManager.ChangedPlugins(tx, lockNew);
                    if (r.Count != 0) allEmpty = false;
                    noDataDetail.Add($"{nm}={r.Count}");
                }
                catch (Exception ex) { noThrow = false; noDataDetail.Add($"{nm}=抛异常({ex.GetType().Name})"); }
            }
            Check("坏锁文件文本（空/null/缺段/只有注释）既不抛异常、也不冒充有变化（恒空表）",
                noThrow && allEmpty, string.Join(" / ", noDataDetail));
            // 半截文本（依赖段写到一半就断了）：只管"不抛"——名字已解析出来时按"版本为空"记，
            // 属于已知的取舍（锁文件由本程序整文件读取，不是流式解析）。
            bool truncatedOk = true;
            string truncatedDetail = "";
            try
            {
                var rt = SnapshotManager.ChangedPlugins("importers:\n  .:\n    dependencies:\n      '@scope/a-plugin':\n", lockNew);
                truncatedDetail = $"半截文本 → {rt.Count} 个（不抛即可）";
            }
            catch (Exception ex) { truncatedOk = false; truncatedDetail = "半截文本抛异常：" + ex.GetType().Name; }
            Check("半截锁文件文本不抛异常（不假装能比出完整清单）", truncatedOk, truncatedDetail);
            var noDataChanged = SnapshotManager.ChangedPlugins("", lockNew);   // 旧快照未记录锁文件（左侧根本没有清单）
            Check("「这份快照没记插件清单」可判定（与「确实没变化」分开说）",
                !SnapshotManager.HasImporterDeps("") && !SnapshotManager.HasImporterDeps(null) &&
                !SnapshotManager.HasImporterDeps("importers:\n  .: {}\n") &&
                SnapshotManager.HasImporterDeps(lockOld) &&
                noDataChanged.Count == 0,
                $"空文本有清单={SnapshotManager.HasImporterDeps("")}；" +
                $"老快照缺清单时 ChangedPlugins(空, 现在)={(LockHasDeps("") ? "可比" : "没法比")} → {noDataChanged.Count} 个（界面据此把悬停改成「无法判断」）");

            // 日志：超过 15 天的删掉；仍多于 50 个则从最旧删起
            string realLogDir = GuardPaths.LogDir;
            string testLogDir = FixtureDirPath("dshguard-log-retention-selftest");
            try { if (Directory.Exists(testLogDir)) Directory.Delete(testLogDir, true); } catch { }
            Directory.CreateDirectory(testLogDir);
            for (int i = 0; i < 60; i++)
            {
                string f = Path.Combine(testLogDir, $"{Logger.ErrorPrefix}{DateTime.Now:yyyyMMdd}-{i:D3}.log");
                File.WriteAllText(f, "x");
                File.SetLastWriteTime(f, DateTime.Now.AddMinutes(-i));
            }
            string oldFile = Path.Combine(testLogDir, $"{Logger.ErrorPrefix}20200101-000000.log");
            File.WriteAllText(oldFile, "old");
            File.SetLastWriteTime(oldFile, DateTime.Now.AddDays(-30));

            string testRetention = GuardPaths.SnapshotRoot;   // 记下当前值，稍后一并还原
            GuardPaths.Apply(testLogDir, testRetention, null);
            int removedLogs = Logger.CleanupOldLogs();
            int remainLogs = Directory.GetFiles(testLogDir, "*.log").Length;
            GuardPaths.Apply(null, null, null);

            Check("日志保留策略：超过 15 天的先删、总数不超过 50 份",
                !File.Exists(oldFile) && remainLogs <= Logger.MaxFiles && removedLogs > 0,
                $"清掉 {removedLogs} 个，剩 {remainLogs} 个（上限 {Logger.MaxFiles}，过期天数 {Logger.MaxAgeDays}）");
            try { Directory.Delete(testLogDir, true); } catch { }

            // ── 启动诊断日志的独立保留策略（用户报的"日志里还会记录正常启动的日志"）──
            //    正常启动日志在前一次启动收尾时就被 DiscardStartupLogIfHealthy 删了；还能活下来的
            //    （硬崩 / 带失败证据）必须按**比异常日志更严**的独立配额裁剪，而不是混进 50 份里躺着。
            string startupDir = FixtureDirPath("dshguard-startup-log-retention-selftest");
            try { if (Directory.Exists(startupDir)) Directory.Delete(startupDir, true); } catch { }
            Directory.CreateDirectory(startupDir);

            /// 造一份启动日志，返回路径；<paramref name="minutesAgo"/> 决定新旧（越大越旧）
            string MakeStartup(int minutesAgo, string? body = null)
            {
                string p = Path.Combine(startupDir,
                    $"{Logger.StartPrefix}{DateTime.Now.AddMinutes(-minutesAgo):yyyyMMdd-HHmmss}-{minutesAgo:D3}.log");
                File.WriteAllText(p, body ?? $"[2026-01-01 00:00:00.000] [环境] 临时目录可用；端口=3099（正常启动）{Environment.NewLine}");
                File.SetLastWriteTime(p, DateTime.Now.AddMinutes(-minutesAgo));
                return p;
            }
            string MakeErrorLog(int minutesAgo)
            {
                string p = Path.Combine(startupDir, $"{Logger.ErrorPrefix}{DateTime.Now.AddMinutes(-minutesAgo):yyyyMMdd-HHmmss}-{minutesAgo:D3}.log");
                File.WriteAllText(p, "[00:00:00.000] [ERROR] 夹具：异常日志样例");
                File.SetLastWriteTime(p, DateTime.Now.AddMinutes(-minutesAgo));
                return p;
            }
            int StartupCount() => Directory.GetFiles(startupDir, $"{Logger.StartPrefix}*.log").Length;
            int ErrorCount() => Directory.GetFiles(startupDir, $"{Logger.ErrorPrefix}*.log").Length;

            // ① 独立上限：20 份健康启动日志 + 3 份异常日志 ⇒ 启动日志裁到新上限，异常日志一份不少
            var startupPaths = new List<string>();            // 按创建顺序（新→旧）记下路径，别靠"再算一遍时间戳"重建
            for (int i = 1; i <= 20; i++) startupPaths.Add(MakeStartup(i));
            string errA = MakeErrorLog(1), errB = MakeErrorLog(2), errC = MakeErrorLog(3);
            string newestStartup = MakeStartup(0);
            string oldestStartup = startupPaths[startupPaths.Count - 1];   // i=20，最旧
            GuardPaths.Apply(startupDir, GuardPaths.SnapshotRoot, null);
            int pruned1 = Logger.CleanupOldLogs();            // 走全链路入口：两条配额都在这条路径上
            int afterStartup1 = StartupCount(), afterError1 = ErrorCount();
            GuardPaths.Apply(null, null, null);
            Check("启动日志有独立的上限（明显小于异常日志的 50 份），不再挤在同一条配额里",
                Logger.MaxStartupFiles < Logger.MaxFiles && Logger.MaxStartupAgeDays <= Logger.MaxAgeDays,
                $"启动上限 {Logger.MaxStartupFiles} 份 / {Logger.MaxStartupAgeDays} 天；异常上限 {Logger.MaxFiles} 份 / {Logger.MaxAgeDays} 天");
            Check("20 份正常启动日志被裁到「启动日志上限」以内（异常日志一份都没被牵连）",
                afterStartup1 <= Logger.MaxStartupFiles && afterError1 == 3 && pruned1 > 0,
                $"裁掉 {pruned1} 个 → 启动 {afterStartup1}/{Logger.MaxStartupFiles}，异常 {afterError1}/3（三份异常日志都还在={File.Exists(errA) && File.Exists(errB) && File.Exists(errC)}）");
            Check("裁剪删的是**最旧**的，最新的留住（排序 = LastWriteTime 降序）",
                File.Exists(newestStartup) && !File.Exists(oldestStartup),
                $"最新在={File.Exists(newestStartup)}，最旧({Path.GetFileName(oldestStartup)})已删={!File.Exists(oldestStartup)}");

            // ② 带失败证据的启动日志**绝不删**：1 份 [ERROR] + 一堆更新的健康日志（远超配额）
            try { Directory.Delete(startupDir, true); } catch { }
            Directory.CreateDirectory(startupDir);
            string evidenceStartup = MakeStartup(600, "[2026-01-01 00:00:00.000] [ERROR] 引擎拉起失败：秒退（这是唯一现场，绝不能被裁掉）");
            string evidenceStartup2 = MakeStartup(601, "[2026-01-01 00:00:00.000] [FATAL] 端口被占用");
            for (int i = 0; i < 25; i++) MakeStartup(i);      // 全部比证据那份新
            string healthyProbe = Path.Combine(startupDir, $"{Logger.StartPrefix}healthy-probe.log");
            File.WriteAllText(healthyProbe, "[2026-01-01 00:00:00.000] [环境] 正常启动（无任何失败证据）");
            GuardPaths.Apply(startupDir, GuardPaths.SnapshotRoot, null);
            bool evidenceJudged = Logger.StartupLogHasFailureEvidence(evidenceStartup) &&
                                  Logger.StartupLogHasFailureEvidence(evidenceStartup2) &&
                                  !Logger.StartupLogHasFailureEvidence(healthyProbe);
            int pruned2 = Logger.PruneStartupLogs();
            int afterStartup2 = StartupCount();
            GuardPaths.Apply(null, null, null);
            Check("带失败证据的启动日志（[ERROR]/[FATAL]）不会被裁剪策略删掉",
                File.Exists(evidenceStartup) && File.Exists(evidenceStartup2) && evidenceJudged && pruned2 > 0,
                $"证据两份在={File.Exists(evidenceStartup) && File.Exists(evidenceStartup2)}；判据={evidenceJudged}；裁掉 {pruned2} 个，剩 {afterStartup2}");
            Check("裁剪只删「正常」启动日志：证据之外的份数被压到上限",
                afterStartup2 <= Logger.MaxStartupFiles + 2,
                $"剩 {afterStartup2}（上限 {Logger.MaxStartupFiles} + 2 份证据）");

            // ②b 关键回归：证据那份**同时**越过异常日志的 15 天年龄线时也不许被误杀 ——
            //     CleanupOldLogs 若把启动日志也丢进"15 天先删"那一轮，PruneStartupLogs 再想保护就已经晚了。
            try { Directory.Delete(startupDir, true); } catch { }
            Directory.CreateDirectory(startupDir);
            string ancientEvidence = MakeStartup(Logger.MaxAgeDays * 24 * 60 + 60,
                "[2026-01-01 00:00:00.000] [ERROR] 半年前的启动失败现场（越过 15 天线，仍必须留下）");
            for (int i = 0; i < 20; i++) MakeStartup(i);
            string ancientHealthy = MakeStartup(Logger.MaxAgeDays * 24 * 60 + 120);   // 同样越过 15 天的"正常"启动日志
            GuardPaths.Apply(startupDir, GuardPaths.SnapshotRoot, null);
            Logger.CleanupOldLogs();
            GuardPaths.Apply(null, null, null);
            Check("越过异常日志 15 天年龄线的启动日志：证据那份仍在，正常的照删（两条路互不干扰）",
                File.Exists(ancientEvidence) && !File.Exists(ancientHealthy) &&
                StartupCount() <= Logger.MaxStartupFiles + 1,
                $"半年前的证据在={File.Exists(ancientEvidence)}；同期的正常启动日志已删={!File.Exists(ancientHealthy)}；剩 {StartupCount()}");

            // ③ 只保留最近 N 天：过期的正常启动日志连配额都轮不到，直接过期
            try { Directory.Delete(startupDir, true); } catch { }
            Directory.CreateDirectory(startupDir);
            string staleStartup = MakeStartup((Logger.MaxStartupAgeDays + 2) * 24 * 60);   // 比"启动日志天数上限"更旧
            string freshStartup = MakeStartup(1);
            GuardPaths.Apply(startupDir, GuardPaths.SnapshotRoot, null);
            Logger.PruneStartupLogs();
            GuardPaths.Apply(null, null, null);
            Check($"启动日志只保留最近 {Logger.MaxStartupAgeDays} 天（比异常日志的 {Logger.MaxAgeDays} 天更严）",
                !File.Exists(staleStartup) && File.Exists(freshStartup),
                $"过期那份已删={!File.Exists(staleStartup)}，最近一份还在={File.Exists(freshStartup)}");

            // ④ 全链路（CleanupOldLogs）：启动日志走独立配额，异常日志仍按 50/15 天
            try { Directory.Delete(startupDir, true); } catch { }
            Directory.CreateDirectory(startupDir);
            for (int i = 0; i < 30; i++) MakeStartup(i);
            string keepErr1 = MakeErrorLog(0), keepErr2 = MakeErrorLog(5);
            GuardPaths.Apply(startupDir, GuardPaths.SnapshotRoot, null);
            int prunedAll = Logger.CleanupOldLogs();
            int afterStartup4 = StartupCount(), afterError4 = ErrorCount();
            GuardPaths.Apply(null, null, null);
            Check("CleanupOldLogs 对两种日志分别计额：启动日志压到独立上限，异常日志仍是 50 份以内",
                afterStartup4 <= Logger.MaxStartupFiles && afterError4 == 2 && prunedAll > 0,
                $"CleanupOldLogs 清掉 {prunedAll} 个 → 启动 {afterStartup4}（≤{Logger.MaxStartupFiles}），异常 {afterError4}/2（{File.Exists(keepErr1) && File.Exists(keepErr2)}）");

            // ⑤ 该路径**不额外生成**启动日志（清理策略只删不写）——否则每启动一次就自我繁殖
            int before5 = StartupCount();
            GuardPaths.Apply(startupDir, GuardPaths.SnapshotRoot, null);
            Logger.PruneStartupLogs();
            Logger.CleanupOldLogs();
            GuardPaths.Apply(null, null, null);
            Check("清理/裁剪路径自己不写启动日志（只删不增）",
                StartupCount() == before5,
                $"清理前 {before5} → 清理后 {StartupCount()}");

            // ⑥ 空目录 / 目录不存在都不抛（清理会在 Logger.Init 里被无条件调用）
            try { Directory.Delete(startupDir, true); } catch { }
            bool emptyNoThrow = true; string emptyDetail = "";
            try
            {
                GuardPaths.Apply(startupDir, GuardPaths.SnapshotRoot, null);   // 目录已删 → 不存在
                int r1 = Logger.PruneStartupLogs();
                int r2 = Logger.CleanupOldLogs();
                Directory.CreateDirectory(startupDir);
                int r3 = Logger.PruneStartupLogs();                            // 空目录（没有任何 .log）
                emptyDetail = $"不存在→{r1}/{r2}，空目录→{r3}";
            }
            catch (Exception ex) { emptyNoThrow = false; emptyDetail = "抛异常：" + ex.GetType().Name + " " + ex.Message; }
            finally { GuardPaths.Apply(null, null, null); }
            Check("日志目录不存在 / 为空目录时，启动日志裁剪都不抛异常", emptyNoThrow, emptyDetail);
            try { Directory.Delete(startupDir, true); } catch { }

            // ══════ 22. 第 34 批：口头禅与彩蛋（互斥、三处同色） ══════
            Mascot.ResetForTest();
            Check("常态口头禅为「不是蓝色大肥鱼，是鲸！」",
                Mascot.CurrentLine == "不是蓝色大肥鱼，是鲸！" && Mascot.CurrentLine == Mascot.NormalLine,
                Mascot.CurrentLine);
            Check("口头禅的颜色取自四色池，且不是程序里的语义色",
                Mascot.IsPaletteColor(Mascot.CurrentColor) &&
                Mascot.CurrentColor != Color.FromRgb(0xFF, 0x45, 0x3A) &&
                Mascot.CurrentColor != Color.FromRgb(0xFF, 0x9F, 0x0A) &&
                Mascot.CurrentColor != Color.FromRgb(0x34, 0xC7, 0x59) &&
                Mascot.CurrentColor != Color.FromRgb(0x0A, 0x84, 0xFF) &&
                Mascot.CurrentColor != Color.FromRgb(0x5A, 0xC8, 0xFA) &&
                Mascot.CurrentColor != Color.FromRgb(0xA8, 0xA8, 0xB0),
                Mascot.CurrentColor.ToString());

            // 概率设 0：不触发彩蛋
            double keepChance = Mascot.EggChance;
            Mascot.EggChance = 0;
            Mascot.ResetForTest();
            Check("概率 0 时不触发彩蛋（保持常态）", Mascot.Roll() == null && Mascot.CurrentLine == Mascot.NormalLine, "");

            // 概率设 1：必然命中；因多条互斥，每次只出第一条（绝不并列）
            Mascot.EggChance = 1;
            var eggHits = new List<string>();
            for (int i = 0; i < 8; i++) { string? e = Mascot.Roll(); if (e != null) eggHits.Add(e); }
            var pool = Mascot.EggLinesForTest();
            Check("彩蛋多条互斥：一次掷骰只出一条，且彩蛋池包含经典台词与 DeepSeek 梗句",
                eggHits.Count == 8 && eggHits.All(e => e == pool[0]) &&
                pool.Length >= 7 &&
                pool[0] == "你目录里的DSH是什么...大烧货吗？" &&
                pool[1] == "DSH是什么？DeepSeek Hentai?（别说这个）" &&
                pool.Contains("卧槽，用户彻底怒了") &&
                pool.Contains("服务器繁忙，请稍候重试。"),
                $"概率=1 时 8 次全部为第一条（{eggHits.Distinct().Count()} 种）；池内 {pool.Length} 条");

            // 命中后三处同步：底端 / 说明页 / 事件信息里那条，同句同锚点色（夜间锚点原色 + 日间高对比压暗）
            bool prevMascotDark = ThemeManager.IsDark;
            Mascot.EggChance = 1;
            // ⚠ 彩蛋条数必须**在建那条事件之前**取快照：`EventCountForTest()` 数的是**全部**事件，
            //   与下面要数的 **Mascot 种类**条数毫无关系 —— 拿前者当后者的下标会 Skip 过头
            //   （实测：全部=16 而彩蛋只有 2 条 ⇒ Skip(16) 得空表 ⇒ 增量恒 0，断言必然假红）。
            var n61EggBefore = MascotEventTextsForTest();
            try
            {
                w.ApplyThemeForTest(true);
                MainWindow.AddEvent("自检-彩蛋联动");
                PumpUntil(() => false, 300);
                w.ApplyMascot();                       // 自检窗口不一定是 _liveInstance，这里主动同步一次
                string footerText = (w.FindName("MascotFooter") as TextBlock)?.Text ?? "";
                var footerBrush = (w.FindName("MascotFooter") as TextBlock)?.Foreground as LinearGradientBrush;
                var lastMascotEvent = MainWindow.LastMascotEventForTest();
                w.ApplyThemeForTest(false);
                var lightAurora = (w.FindName("MascotFooter") as TextBlock)?.Foreground as LinearGradientBrush;
                bool lightContrastOk = lightAurora != null && lightAurora.GradientStops.Count >= 4
                    && lightAurora.GradientStops.All(s => 0.299 * s.Color.R + 0.587 * s.Color.G + 0.114 * s.Color.B <= 120.0);
                Check("彩蛋命中后：底端文字 = 口头禅，事件行同句，底端启 Gemini 极光渐变且锚点同色",
                    Mascot.CurrentLine != Mascot.NormalLine &&
                    footerText == Mascot.CurrentLine &&
                    footerBrush != null && footerBrush.GradientStops.Count >= 4 &&
                    footerBrush.GradientStops.Any(s => s.Color == Mascot.CurrentColor) &&
                    lightContrastOk &&
                    lastMascotEvent != null && lastMascotEvent.Contains(Mascot.CurrentLine) &&
                    MainWindow.EventColor(MainWindow.EventKind.Mascot) == Mascot.CurrentColor,
                    $"底端「{footerText}」极光色标={footerBrush?.GradientStops.Count} · 日间可读={lightContrastOk}；事件「{Shorten(lastMascotEvent ?? "", 30)}」");
            }
            finally
            {
                w.ApplyThemeForTest(prevMascotDark);
            }
            // ⚠ 本条原先是"**全部**事件数 == 变动前 + 2"（原事件 + 一条彩蛋）——
            //   那是在**数全部事件**，而事件流里还有**不是本用例产生**的条目：`StatusTimer_Tick` 每秒
            //   跑一趟，端口同步那一支（MainWindow.xaml.cs:2665）会写一条
            //   「端口 N 已在监听 → 同步为运行中（外部引擎）」。自检运行时若用户的引擎正开着
            //   （实测：3080 上就有），这条断言就会多出 +1/+2 ⇒ [299] 变红，**功能其实没坏**。
            //   数"全部事件"永远量不准"彩蛋只多了一条"：那不是本用例能关掉的外部事件源
            //   （自检窗口的 _statusTimer 不是只为自检存在的钩子，不为它单开口子）。
            // ⚠ 为什么**不能**断"恰好 1 条"（第二版实测踩到）：`Mascot.EggChance == 1` 意味着**任何**一条
            //   非彩蛋事件都会生一枚彩蛋，而上面那条外部事件**同样会生**（实测正是新增 2 条）⇒
            //   观察窗里合法地可能是 2 条。数"恰好几条"再怎么改都仍在数别人的事件。
            // ⇒ 改成问三个**与噪声无关**的问题（对多余条目完全免疫）：
            //     ① 本窗确实产出了蛋（`Mascot.IsEgg`；0 条 ⇒ 闸门或联动坏了 ⇒ 红）；
            //     ② 本窗**新增**的 Mascot 条目**全**是当前那句蛋 —— 递归一旦回来（`AddEvent` 里那层
            //        `if (kind != EventKind.Mascot)` 失守），每次加蛋都会再掷一次 ⇒ 同一观察窗里会出现
            //        多条**内容相同**的蛋 ⇒ `All(...)` 立刻红；而"根本没产出蛋"由 ① 拦下；
            //     ③ 新增条目里**不许**混进变动前那条**常态**口头禅（那个字符串不属于本窗）。
            var n61EggAfter = MascotEventTextsForTest();
            int eggCountBefore = MainWindow.EventCountForTest();
            var n61EggNew = n61EggAfter.Except(n61EggBefore).ToList();
            Check("彩蛋事件自身不会再触发彩蛋（观察窗内新增的 Mascot 条目全是同一句蛋，且不混入变动前那条常态口头禅）",
                Mascot.IsEgg && n61EggNew.Count >= 1 && n61EggNew.Count <= 2 &&
                n61EggNew.All(t => t.Contains(Mascot.CurrentLine, StringComparison.Ordinal)) &&
                !n61EggNew.Any(t => t.Contains(Mascot.NormalLine, StringComparison.Ordinal)),
                $"本条新增的全事件数={MainWindow.EventCountForTest() - eggCountBefore}（含引擎 tick 噪声）· "
                + $"新增 Mascot 条目={n61EggNew.Count} 条（应 1-2）· 是蛋={Mascot.IsEgg} · "
                + $"口头禅=«{Shorten(Mascot.CurrentLine, 20)}» · "
                + $"首条=«{Shorten(n61EggNew.Count > 0 ? n61EggNew[0] : "", 30)}»");

            Mascot.EggChance = keepChance;
            Mascot.ResetForTest();
            w.ApplyMascot();       // 复位后主动同步一次：三处一起回到常态原样

            // ══════ 24. 第 39 批：终止引擎两档策略（有界 + 强杀不误伤自身） ══════
            Check("第二档判定：上次没停掉且端口仍占用 → 走强杀",
                ProcessManager.IsSecondTier(true, true) && !ProcessManager.IsSecondTier(true, false) &&
                !ProcessManager.IsSecondTier(false, true),
                "attempted+open 才强杀");

            // 真起一对父子进程（node 父再 spawn node 子），验证「强杀整棵树且不误伤自己」
            // 同上：并发隔离；详见 probePort 处注释。
            int probePort3 = 59471 + Environment.ProcessId % 1000;
            int childPid = 0;
            var probeParent = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "node",
                Arguments = $"-e \"const cp=require('child_process');const s=require('net').createServer().listen({probePort3},'127.0.0.1');" +
                            $"const c=cp.spawn(process.execPath,['-e','setInterval(()=>{{}},1000)'],{{stdio:'ignore'}});console.log(c.pid);\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            });
            try
            {
                string? line = probeParent?.StandardOutput.ReadLine();
                int.TryParse(line, out childPid);
            }
            catch { }
            for (int i = 0; i < 32 && !NetworkHelper.IsPortListening(probePort3); i++) System.Threading.Thread.Sleep(250);

            if (!NetworkHelper.IsPortListening(probePort3) || probeParent == null || childPid <= 0)
            {
                // ⚠ 这里必须记 SKIP，不能记 PASS。原先写的是 `Check(…, true, "…跳过")`
                //   ⇒ 环境起不了探针进程时，报告里会多一条**绿**，验收会误以为"强杀整棵树"真验过了，
                //     而实际上这一条**一次都没跑**。跳过就要如实显示成跳过。
                Skip("强杀整棵树（父子进程都结束、自身存活）", "环境不允许起测试进程，本条未验证");
            }
            else
            {
                var swKill = System.Diagnostics.Stopwatch.StartNew();
                var killed = ProcessManager.ForceKillTreeExceptSelf(probeParent.Id, out string treeDetail);
                swKill.Stop();
                System.Threading.Thread.Sleep(1200);
                bool parentGone = !ProcessManager.IsAliveForTest(probeParent.Id);
                bool childGone = !ProcessManager.IsAliveForTest(childPid);
                bool portFree = !NetworkHelper.IsPortListening(probePort3);
                bool selfAlive = true;   // 能执行到这里，本进程当然活着
                Check("强杀整棵树：父子进程都结束、端口释放、自己不受伤",
                    parentGone && childGone && portFree && killed.Count >= 2 && swKill.ElapsedMilliseconds < 5000,
                    $"{treeDetail}；父死={parentGone} 子死={childGone} 端口空闲={portFree} 用时 {swKill.ElapsedMilliseconds}ms");
                Check("强杀不误伤自身（自身 PID 未出现在被杀名单里）",
                    !killed.Contains(Environment.ProcessId) && selfAlive,
                    $"被杀 {killed.Count} 个：{string.Join(",", killed)}");
            }
            try { if (probeParent != null && !probeParent.HasExited) probeParent.Kill(); } catch { }


            Check("版本号新规则：1.0 是第一个 release、1.1 是第二个、同轮第 5 次修改为 1.1.5；2.0.0 起主版本号始终显示",
                GuardVersion.VersionFor(1, 0, 0) == "1.0" &&
                GuardVersion.VersionFor(1, 1, 0) == "1.1" &&
                GuardVersion.VersionFor(1, 1, 5) == "1.1.5" &&
                GuardVersion.VersionFor(1, 2, 0) == "1.2" &&
                GuardVersion.VersionFor(2, 0, 0) == "2.0.0" &&
                GuardVersion.VersionFor(2, 1, 3) == "2.1.3" &&
                GuardVersion.Version == GuardVersion.VersionFor(GuardVersion.Major, GuardVersion.Minor, GuardVersion.Patch) &&
                (System.Diagnostics.FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FileVersion ?? "").StartsWith(GuardVersion.Version, StringComparison.Ordinal),
                $"当前 {GuardVersion.Display}（Major={GuardVersion.Major} Minor={GuardVersion.Minor} Patch={GuardVersion.Patch}，第 {GuardVersion.Batch} 批）；exe 文件版本 {System.Diagnostics.FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FileVersion}");
            Check("说明页显示当前版本号",
                AboutTextsForTest(w).Contains(GuardVersion.Version),
                GuardVersion.Version);

            // ══════ 2.0.1：对外仓库坐标 ══════
            // 为什么必须钉死：2.0.0 把 RepoOwner 误写成 JetLua（该账号下没这个仓库），
            //   后果是「检查更新」查 404 ⇒ 判定 Unknown（界面上就是"查不到更新"）、
            //   发布页按钮打开一个不存在的地址 —— 而当时整套自检 855 项全绿，
            //   因为没有一条断言碰过这个坐标。下面这条把坐标与三个派生地址钉成**字面量**：
            //   改坐标就必须同时改这里，等于强制确认一次"新坐标真的存在"。
            Check("对外仓库坐标：属主/仓库名与发布页、仓库页、releases 接口三处地址全部为 gluztm/DSHGuard（2.0.0 曾误写 JetLua，导致检查更新恒失败）",
                GuardVersion.RepoOwner == "gluztm" &&
                GuardVersion.RepoName == "DSHGuard" &&
                PluginSource.GuardReleasesPageUrl() == "https://github.com/gluztm/DSHGuard/releases" &&
                PluginSource.GuardRepoPageUrl() == "https://github.com/gluztm/DSHGuard" &&
                PluginSource.GuardLatestReleaseApiUrl() == "https://api.github.com/repos/gluztm/DSHGuard/releases/latest",
                $"坐标={GuardVersion.RepoOwner}/{GuardVersion.RepoName} · 发布页={PluginSource.GuardReleasesPageUrl()} · "
                + $"仓库页={PluginSource.GuardRepoPageUrl()} · 接口={PluginSource.GuardLatestReleaseApiUrl()}");

            // 远程标签判定：通用性质，不写死具体版本，免得每次升版本都要改测试
            Check("守护壳更新判定：本机版本自身与其 v 前缀写法都判「已是最新」，多一段段号则判「有新版本」，认不出的标签一律 Unknown（失败关门）",
                GuardVersion.Judge(GuardVersion.Version) == GuardUpdateVerdict.UpToDate &&
                GuardVersion.Judge("v" + GuardVersion.Version) == GuardUpdateVerdict.UpToDate &&
                GuardVersion.NormalizeTag("v" + GuardVersion.Version) == GuardVersion.Version &&
                GuardVersion.Judge(GuardVersion.Version + ".1") == GuardUpdateVerdict.NewerAvailable &&
                GuardVersion.Judge("") == GuardUpdateVerdict.Unknown &&
                GuardVersion.Judge("nightly") == GuardUpdateVerdict.Unknown,
                $"本机={GuardVersion.Version} · 自身={GuardVersion.Judge(GuardVersion.Version)} · "
                + $"v 前缀={GuardVersion.Judge("v" + GuardVersion.Version)} · 更高={GuardVersion.Judge(GuardVersion.Version + ".1")} · "
                + $"空={GuardVersion.Judge("")} · nightly={GuardVersion.Judge("nightly")}");

            // 跨段数写法：历史 Release 的 tag 会省略末位 0（如 1.2、2.0），必须与三段写法等价，
            //   否则装在 2.0.0 上的人会永远被判「有新版本」。
            Check("守护壳更新判定：两段写法与三段写法等价（Release 的 tag 会省略末位 0，如 2.0 对 2.0.0）",
                GuardVersion.Judge("2.0") == GuardVersion.Judge("2.0.0") &&
                GuardVersion.Judge("1.2") == GuardVersion.Judge("1.2.0"),
                $"2.0 → {GuardVersion.Judge("2.0")} · 2.0.0 → {GuardVersion.Judge("2.0.0")} · "
                + $"1.2 → {GuardVersion.Judge("1.2")} · 1.2.0 → {GuardVersion.Judge("1.2.0")}");

            // ══════ 18. 第 24 批：原生快照（不依赖 undo 插件）══════
            // 把快照仓库与 profile 都指到临时目录：整个流程在沙箱里跑，不动真实配置
            string snapTmp = FixtureDirPath("dshguard-snap-selftest");
            try { if (Directory.Exists(snapTmp)) Directory.Delete(snapTmp, true); } catch { }
            string snapProfile = Path.Combine(snapTmp, "profile");
            Directory.CreateDirectory(snapProfile);
            string fakePkg = Path.Combine(snapProfile, "package.json");
            File.WriteAllText(fakePkg, "{\"name\":\"selftest\",\"v\":1}");
            GuardPaths.Apply(null, snapTmp, snapProfile);

            // 1) 关键验收线：这个环境里没有 dsh-undo-savepoint，快照照样能建
            var snapA = SnapshotManager.Create(SnapshotManager.KindManual, "自检", GuardTarget.Web);
            bool pluginPresent = Directory.Exists(Path.Combine(snapProfile, "node_modules", "dsh-undo-savepoint"));
            Check("没有 undo 插件也能建快照（原生能力）",
                snapA != null && !pluginPresent &&
                snapA!.Files.Any(f => f.Name == "profile-package.json" && f.Restorable),
                $"{snapA?.RestorableCount ?? 0} 个可回滚文件 · 插件存在={pluginPresent}");

            // 2) 凭据不落盘
            Check("凭据文件只登记跳过、不写进快照",
                snapA != null && snapA.Files.Any(f => f.Name == "home-.credentials.yaml" && f.Skipped) &&
                !File.Exists(Path.Combine(snapA.Dir, "home-.credentials.yaml")),
                snapA == null ? "无快照" : string.Join("、", snapA.Files.Select(f => f.Name)));

            // 3) 改动文件 → 回滚 → 内容回来；回滚前必须**自动存一份**（用户被覆盖后唯一的反悔素材）
            int preRestoreBefore = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindPreRestore);
            File.WriteAllText(fakePkg, "{\"name\":\"selftest\",\"v\":2}");
            var restoreReport = SnapshotManager.Restore(snapA!, new[] { "profile-package.json" }, GuardTarget.Web);
            bool restored = File.ReadAllText(fakePkg).Contains("\"v\":1");
            Check("回滚把文件还原成快照里的内容", restored, restoreReport.Count > 0 ? restoreReport[^1] : "");
            int preRestoreAfter = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindPreRestore);
            Check("回滚前自动存了一份「回滚前」快照（不再是无回退素材）",
                preRestoreAfter == preRestoreBefore + 1,
                $"{preRestoreBefore} → {preRestoreAfter} 份");
            Check("报告里点名了这份回滚前快照",
                restoreReport.Any(l => l.Contains("回滚前已自动存快照")),
                restoreReport.FirstOrDefault(l => l.Contains("回滚前已自动存快照")) ?? "(无)");

            // 3a′) 审计 H4：「回滚前」快照已满额时回滚**最旧**那一份 —— 回滚前的 Create 会触发裁剪，
            //      旧逻辑先把正要回滚的这份删掉，于是每个文件都报「快照文件缺失」、反悔素材永久丢失。
            {
                var preList = SnapshotManager.ListNative().Where(s => s.Kind == SnapshotManager.KindPreRestore).ToList();
                for (int k = preList.Count; k < SnapshotManager.PreRestoreKeep; k++)
                    SnapshotManager.Create(SnapshotManager.KindPreRestore, "自检-H4 填满回滚前配额", GuardTarget.Web);
                var oldestPre = SnapshotManager.ListNative()
                    .Where(s => s.Kind == SnapshotManager.KindPreRestore)
                    .OrderBy(s => s.Time).First();
                File.WriteAllText(fakePkg, "{\"name\":\"selftest\",\"v\":3}");
                var h4Report = SnapshotManager.Restore(oldestPre, new[] { "profile-package.json" }, GuardTarget.Web);
                Check("审计 H4 · 回滚最旧的「回滚前」快照：不会在回滚途中被保留策略先删掉",
                    !h4Report.Any(l => l.Contains("快照文件缺失")) && h4Report.Any(l => l.StartsWith("✅")),
                    string.Join(" | ", h4Report));
                File.WriteAllText(fakePkg, "{\"name\":\"selftest\",\"v\":1}");   // 还原夹具，后续用例照旧
            }

            // 3b) 越界护栏：清单里的 Target 是**当时那台机器**的绝对路径，profile 之外一律拒写。
            //     夹具全在 snapTmp 里；哨兵文件用来证明"真的没被覆盖"。
            string outsideVictim = Path.Combine(snapTmp, "victim-outside.txt");
            File.WriteAllText(outsideVictim, "SENTINEL");
            string evilDir = Directory.CreateDirectory(Path.Combine(snapTmp, "20990101-000000-manual")).FullName;
            File.WriteAllText(Path.Combine(evilDir, "profile-x.txt"), "PWNED");
            File.WriteAllText(Path.Combine(evilDir, "manifest.json"), SelfTestManifest(
                "20990101-000000-manual", "manual", "自检-越界", "", ("profile-x.txt", outsideVictim)));
            var evilSnap = SnapshotManager.ListNative().FirstOrDefault(s => s.Id == "20990101-000000-manual");
            var evilReport = evilSnap == null ? new List<string>() : SnapshotManager.Restore(evilSnap, null, GuardTarget.Web);
            Check("越界目标被拒：profile 之外的文件**未被覆盖**",
                evilSnap != null && File.ReadAllText(outsideVictim) == "SENTINEL",
                $"{outsideVictim} = {File.ReadAllText(outsideVictim)}");
            Check("越界目标在报告里记 ❌（不是静默、也不是假成功 ✅）",
                evilReport.Any(l => l.StartsWith("❌") && l.Contains("超出允许范围")) &&
                !evilReport.Any(l => l.Contains("✅")),
                evilReport.LastOrDefault() ?? "(无报告)");

            // 3c) 哈希校验：清单哈希与快照文件内容不符 ⇒ 跳过，目标保持原样
            string hashVictim = Path.Combine(snapProfile, "hash-target.json");
            File.WriteAllText(hashVictim, "{\"v\":\"CURRENT\"}");
            string hashDir = Directory.CreateDirectory(Path.Combine(snapTmp, "20990102-000000-manual")).FullName;
            File.WriteAllText(Path.Combine(hashDir, "profile-h.json"), "TAMPERED");
            File.WriteAllText(Path.Combine(hashDir, "manifest.json"), SelfTestManifest(
                "20990102-000000-manual", "manual", "自检-哈希", "00ff", ("profile-h.json", hashVictim)));
            var hashSnap = SnapshotManager.ListNative().FirstOrDefault(s => s.Id == "20990102-000000-manual");
            var hashReport = hashSnap == null ? new List<string>() : SnapshotManager.Restore(hashSnap, null, GuardTarget.Web);
            Check("哈希不符 ⇒ 目标未被写入且记 ❌",
                hashSnap != null && File.ReadAllText(hashVictim).Contains("CURRENT") &&
                hashReport.Any(l => l.StartsWith("❌") && l.Contains("已损坏或被改动")),
                hashReport.LastOrDefault() ?? "(无报告)");

            string plainVictim = Path.Combine(snapProfile, "nohash-target.json");
            File.WriteAllText(plainVictim, "{\"v\":\"CURRENT\"}");
            string noHashDir = Directory.CreateDirectory(Path.Combine(snapTmp, "20990103-000000-manual")).FullName;
            File.WriteAllText(Path.Combine(noHashDir, "profile-n.txt"), "{\"v\":\"FROM-OLD-SNAP\"}");
            File.WriteAllText(Path.Combine(noHashDir, "manifest.json"), SelfTestManifest(
                "20990103-000000-manual", "manual", "自检-老快照", "", ("profile-n.txt", plainVictim)));
            var noHashSnap = SnapshotManager.ListNative().FirstOrDefault(s => s.Id == "20990103-000000-manual");
            var noHashReport = noHashSnap == null ? new List<string>() : SnapshotManager.Restore(noHashSnap, null, GuardTarget.Web);
            Check("老快照没记哈希 ⇒ 放行还原（不破坏老快照可用性）并注明",
                noHashSnap != null && File.ReadAllText(plainVictim).Contains("FROM-OLD-SNAP") &&
                noHashReport.Any(l => l.Contains("老快照未记哈希")),
                noHashReport.LastOrDefault() ?? "(无报告)");
            // 3c′) 审计 M：同批第二个文件写不进去（目标只读）⇒ 第一个已写的文件必须被撤回，profile 不留半新半旧
            if (OperatingSystem.IsWindows())
            {
                string txA = Path.Combine(snapProfile, "tx-a.json");
                string txB = Path.Combine(snapProfile, "tx-b.json");
                File.WriteAllText(txA, "A-CURRENT");
                File.WriteAllText(txB, "B-CURRENT");
                File.SetAttributes(txB, FileAttributes.ReadOnly);
                string txDir = Directory.CreateDirectory(Path.Combine(snapTmp, "20990104-000000-manual")).FullName;
                File.WriteAllText(Path.Combine(txDir, "profile-tx-a.json"), "A-SNAP");
                File.WriteAllText(Path.Combine(txDir, "profile-tx-b.json"), "B-SNAP");
                File.WriteAllText(Path.Combine(txDir, "manifest.json"), SelfTestManifest(
                    "20990104-000000-manual", "manual", "自检-整批撤回", "",
                    ("profile-tx-a.json", txA), ("profile-tx-b.json", txB)));
                var txSnap = SnapshotManager.ListNative().FirstOrDefault(s => s.Id == "20990104-000000-manual");
                var txReport = txSnap == null ? new List<string>() : SnapshotManager.Restore(txSnap, null, GuardTarget.Web);
                File.SetAttributes(txB, FileAttributes.Normal);
                Check("审计 M · 回滚整批撤回：第二个文件写入失败时，第一个已写的文件恢复原样，报告里没有 ✅",
                    txSnap != null && File.ReadAllText(txA) == "A-CURRENT" && File.ReadAllText(txB) == "B-CURRENT" &&
                    txReport.Any(l => l.StartsWith("❌") && l.Contains("已撤回")) && !txReport.Any(l => l.StartsWith("✅")),
                    string.Join(" | ", txReport));
            }

            Check("回滚事件用橙色（有失败才转红）",
                MainWindow.RollbackEventKind(0) == MainWindow.EventKind.Warn &&
                MainWindow.RollbackEventKind(2) == MainWindow.EventKind.Bad,
                $"失败0 → {MainWindow.RollbackEventKind(0)}；失败2 → {MainWindow.RollbackEventKind(2)}");

            // 4) 保留策略：自动快照只留 N 份，删最旧
            SnapshotManager.SettingsCache.AutoSnapshotKeep = 20;
            for (int i = 0; i < 24; i++)
            {
                SnapshotManager.Create(SnapshotManager.KindAuto, "自检批量", GuardTarget.Web);
                System.Threading.Thread.Sleep(5);
            }
            int autoCount = SnapshotManager.ListNative().Count(s => s.Kind == SnapshotManager.KindAuto);
            Check("自动快照按保留份数裁剪（留 20 份）", autoCount == 20, $"{autoCount} 份");

            // 5) 完全脱嵌：列表里只能有程序自己仓库里的快照，不得出现任何第三方插件仓库的条目
            string thirdParty = Path.Combine(GuardPaths.DshHome, "undo-snapshots");
            var listed = SnapshotManager.ListSnapshots();
            Check("快照列表只来自程序自己的仓库（不读取第三方插件目录）",
                listed.All(s => s.Dir.StartsWith(GuardPaths.SnapshotRoot, StringComparison.OrdinalIgnoreCase)) &&
                !listed.Any(s => s.Dir.StartsWith(thirdParty, StringComparison.OrdinalIgnoreCase)),
                $"{listed.Count} 份，全部位于 {GuardPaths.SnapshotRoot}");

            // 6) 删除快照
            string dirToDelete = snapA!.Dir;
            Check("快照可删除（删后目录消失）",
                SnapshotManager.Delete(snapA) && !Directory.Exists(dirToDelete),
                dirToDelete);

            // 收尾：路径指向还原，临时目录清掉
            GuardPaths.Apply(null, null, null);
            try { Directory.Delete(snapTmp, true); } catch { }

            // ══════ 19. 第 25 批：可移植性（装到新电脑就能用）══════
            Check("引擎工作目录可移植：不含任何机器专有路径",
                ProcessManager.WorkDir.Length > 0 &&
                !ProcessManager.WorkDir.Contains("WorkShop", StringComparison.OrdinalIgnoreCase) &&
                !ProcessManager.WorkDir.Contains("DeepSeek Harness", StringComparison.OrdinalIgnoreCase),
                ProcessManager.WorkDir);
            string toolsDir = Path.Combine(AppContext.BaseDirectory, "Tools");
            var shipped = new[] { "clean-logs.ps1", "port-check.ps1", "check-plugin-updates.ps1", "install-node.ps1" }
                .Where(f => File.Exists(Path.Combine(toolsDir, f))).ToList();
            bool devBuild = File.Exists(Path.Combine(AppContext.BaseDirectory, "DSHGuard.dll"));
            Check("四个外部脚本随程序发布（不再是手工拷贝）",
                devBuild || shipped.Count == 4,
                $"存在 {shipped.Count}/4：{string.Join("、", shipped)}");

            // 2.3.2：安装包的中文语言包必须**自包含**在仓库里。
            //   起因：iss 原先写 MessagesFile: "compiler:Languages\ChineseSimplified.isl"，
            //   `compiler:` 前缀让 Inno 去**Inno Setup 安装目录**找语言包，而官方 Inno 6/7 都不带
            //   中文包（中文包是单独下载的第三方翻译）⇒ 打包依赖「这台机器恰好装了带中文包的 Inno」。
            //   修法：语言包收进 installer\Languages\，iss 改用相对路径。
            //   ⚠ 这条断言只能在**源码态**成立：装机后的 exe 旁边没有 installer\ 目录。
            //     判据是「能不能找到源码树」而不是 devBuild（后者只看同目录有没有 dll，
            //     而把 bin 拷到临时目录后 dll 也在场，却并没有源码树）⇒ 找不到就 Skip（不假红），找到就核验并守住。
            {
                // 向上找仓库根：**不写死层数**（bin\Release\<tfm>\<rid>\ 与 bin\<配置>\ 的层数不同，
                // 以后加目录也会变）。判据是「这一层下面有 installer\DSHGuard.iss」。
                string issPath = "", islPath = "";
                var probe = new DirectoryInfo(AppContext.BaseDirectory);
                for (int up = 0; up < 8 && probe != null; up++, probe = probe.Parent)
                {
                    string cand = Path.Combine(probe.FullName, "installer", "DSHGuard.iss");
                    if (File.Exists(cand)) { issPath = cand; break; }
                }
                if (issPath.Length > 0)
                {
                    islPath = Path.Combine(Path.GetDirectoryName(issPath)!, "Languages", "ChineseSimplified.isl");
                    string issText = File.ReadAllText(issPath);
                    bool usesRelative = issText.Contains("MessagesFile: \"Languages\\ChineseSimplified.isl\"");
                    bool usesCompilerPrefix = issText.Contains("MessagesFile: \"compiler:Languages\\ChineseSimplified.isl\"");
                    Check("安装包中文语言包自包含（不依赖构建机装了带中文包的 Inno）",
                        File.Exists(islPath) && usesRelative && !usesCompilerPrefix,
                        $"iss 相对路径引用={usesRelative} · 仍用 compiler: 前缀={usesCompilerPrefix}"
                        + $" · 仓库内 isl={(File.Exists(islPath) ? "有" : "无")}");
                }
                else
                {
                    // 找不到源码树 ⇒ **跳过**，不判红。
                    //   为什么：把 bin 产物拷到临时目录再跑自检是很常见的做法（避开 bin 占用、
                    //   或在别的机器上验），那时源码树不在场。若判红，这条断言就变成了
                    //   「必须在仓库目录里原地跑」——那是环境约束，不是被测行为。
                    //   判据的选择：**能核验时就核验并守住，核验不了就如实说没验**（Skip）。
                    Skip("安装包中文语言包自包含（不依赖构建机装了带中文包的 Inno）",
                        "源码树不在场（找不到 installer\\DSHGuard.iss）⇒ 本条未验证；在仓库目录里跑可核验");
                }
            }

            // 目录契约：主目录下只应有这 5 个功能目录，名字首字母大写，且启动就能建好
            var contract = GuardPaths.LayoutContract;
            Check("目录契约：5 个功能目录、名字首字母大写、各有唯一用途",
                contract.Count == 5 &&
                contract.All(c => c.Name.Length > 0 && char.IsUpper(c.Name[0])) &&
                contract.Select(c => c.Name).OrderBy(n => n).SequenceEqual(
                    new[] { "Cache", "Config", "Logs", "Snapshots", "Tools" }),
                string.Join("、", contract.Select(c => c.Name)));
            var readyDirs = GuardPaths.EnsureLayout();
            Check("启动即可建好目录（幂等，含 Cache 的两个子目录）",
                readyDirs.Contains("Config") && readyDirs.Contains("Cache") &&
                readyDirs.Contains("Cache\\Market") && readyDirs.Contains("Cache\\Images") &&
                readyDirs.Contains("Logs") && readyDirs.Contains("Snapshots") &&
                Directory.Exists(GuardPaths.ConfigDir) && Directory.Exists(GuardPaths.CacheDirMarket) &&
                Directory.Exists(GuardPaths.CacheDirImages),
                string.Join("、", readyDirs));
            Check("默认落盘位置都在程序主目录下（日志与快照）",
                GuardPaths.DefaultLogDir.StartsWith(GuardPaths.ExeDir, StringComparison.OrdinalIgnoreCase) &&
                GuardPaths.DefaultSnapshotRoot.StartsWith(GuardPaths.ExeDir, StringComparison.OrdinalIgnoreCase) &&
                !GuardPaths.LayoutContract.Any(c => c.Name.Equals("Assets", StringComparison.OrdinalIgnoreCase)),
                $"{GuardPaths.DefaultLogDir} | {GuardPaths.DefaultSnapshotRoot}（Assets 已不在契约里）");

    }
}
