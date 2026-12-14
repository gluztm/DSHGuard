# DSHGuard（2.5.0）与 `@gluztm/dsh-guard`（v2.8.0）双端总计划书与后续路线图

> **定位宣言**：**DSHGuard（Windows 原生进程外守护壳）** + **`@gluztm/dsh-guard`（DSH 跨平台控制面伴生插件）** 共同构成 DeepSeek Harness (DSH) 的 **「内哨探 + 外救援 + 本地用量治理中枢」** 双保险体系。
>
> - **发版前封板基线（2026-12-28 本地就绪，待推送发版）**：
>   - 桌面端：`DSHGuard v2.5.1`（`Batch = 179`，DSH `0.3.x / 0.4.x`（已验证 `0.4.0-rc.1`）全链路兼容 + 1202 项自检 0 失败）
>   - 伴生插件：`@gluztm/dsh-guard@2.9.0`（`dsh-chief 4.0` / `dsh-chief.extension/v1` 双向联动 + DSH `0.3.x / 0.4.x` 全路由/鉴权/HMR 兼容）
> - **上一线上基线（2026-12-09 已发版）**：
>   - 桌面端：`DSHGuard v2.5.0`（Commit `88a41df06949`，GitHub Release `2.5.0`）
>   - 伴生插件：`@gluztm/dsh-guard@2.8.0`（Tag `dsh-guard-v2.8.0`，npm OIDC + SLSA Provenance 正式上线）

---

## 一、双端协同边界与能力分工（不可越界铁律）

| 能力领域 | `@gluztm/dsh-guard` 进程内伴生插件（跨平台） | `DSHGuard.exe` 独立原生桌面端（Windows） |
| :--- | :--- | :--- |
| **宿主感知与启动救援** | 自动锁定当前运行端（桌面端只管 `desktop` / Web 端只管 `web`），零跨端漂移噪音 | **进程外启动与急救**：引擎配置写坏无法启动时查看失败尾部日志、清理断链、整包/白名单回滚快照、切换固定 DSH 版本 |
| **本地用量与成本中心** | DSH 侧边栏 + 主面板共享统计（仅索引 DSH `session_projcache` 与 `.zst`，4 维 KPI、互动柱状分布图 L0–L3、请求日志/供应商/模型明细、汇率与峰谷计费） | **原生独立大屏看板（`Ctrl+4`/`Ctrl+0`）**：与插件完全同口径的纯 DSH 用量与成本中心，支持大数据集分页、随窗口拉伸/最大化自适应扩展宽高 |
| **插件、MCP 与上下文治理** | 启停插件/MCP/Skills、调整 `toolCallTimeoutMs`、本地回环/stdio 安全探活、纯 Node 断链修复 | **重型包管理**：全新安装、彻底卸载、`ProfileLockManager` 侦察与安全解除 `profile` 残留进程锁、10,700+ 插件市场大图浏览与历史版本回退 |
| **模型路由与凭据安全** | `llm-pi-ai` 协议/路径健康体检、原位注释开关与参数微调（零密钥读取）、`.credentials.yaml` 纯单向盲写 | **独立零缓存凭据中心（`Ctrl+7`）**：四协议智能后缀、7 平台带 Logo 预设、单模型 `/models` 探活、文件拖入 URL+Key 与本机 Agent 非订阅明文读取 |
| **热更新与分发网络** | 通过标准 npm / npmmirror 在 DSH 内在线升级或离线 `.tgz` 安装 | **局内免向导热更新（`DSHGuard-Portable-*.zip`）+ 5 节点智能 GitHub 选路（`GitHubRoute`）**：不中断引擎即可原地替换主程序与 `Tools/*.ps1` |
| **开放契约与多智能体协同** | 42 条鉴权 HTTP 路由、17 个 Agent 工具、`/guard` 斜杠命令、`health-summary.json`、`change-plans.json` 审批队列、带外工单升级 | 承接需进程外执行的重型工单（进程解锁、整包 ZIP 恢复、宿主重启、独立升级） |

---

## 二、已完成阶段全景图（截至 `2.5.0` / `v2.8.0`）

| 阶段 | 对应版本 | 核心交付与闭环状态 |
| :--- | :--- | :--- |
| **双轨与门禁底座** | 桌面端 `2.0.0–2.3.4` | Web / 桌面双轨严格隔离；`target-hygiene`、`wiring-gate`、0 警告编译门禁、`--selftest` 门禁与可复现构建确立 |
| **高透视觉与凭据中枢** | 桌面端 `2.4.0` + 插件 `v2.4.0` | Oceanic Slate 语义色令牌（42 枚日夜对称）、`Ctrl+1`~`Ctrl+9` 快捷键、零缓存凭据中枢与 CC Switch 导入、跨平台侧边栏首发 |
| **控制面单端化与防卡死** | 桌面端 `2.4.1–2.4.3` + 插件 `v2.4.1–v2.4.3` | git 停滞看门狗与单插件停止更新、`ProfileLockManager` 锁解除、DWM 圆角对齐；插件单端自动识别、断链修复 HTTP 200、安全回环探活、上下文/Skills 治理、快照置顶、审计流水 |
| **场景・双端合并・存储雷达** | 插件 Phase 2（`v2.5.0`） | 工作场景一键切换（`lean-coding`/`creative-full`/`safe-mode`）、显式按需 `web`↔`desktop` 无损块合并、`~/.dsh` 10 分区存储可逆回收、低 Token 日志故障雷达 |
| **无密钥路由・安全基线・蓝图** | 插件 Phase 3（`v2.6.0`） | `llm-pi-ai` 协议体检与原位注释启停/微调、宿主权限/暴露基线审计、零密钥脱敏环境蓝图导出与引导导入 |
| **开放治理契约** | 插件 Phase 4（`v2.7.0`） | `health-summary.json` 态势投影、L1/L2 变更单审批流水、带外重型工单升级、16 工具 & 37 路由 |
| **DSH 用量・热更新・模块化收官** | **桌面端 `2.5.0` + 插件 `v2.8.0`（本轮）** | ① 桌面端局内热更新（`DSHGuard-Portable-2.5.0.zip` + 脱壳交换器）；<br>② `GitHubRoute` 淘汰失效代理，切至 5 节点活跃 `gh-proxy` + 测速 + 5 分钟冷却；<br>③ **仅统计 DSH** 用量/请求日志/峰谷汇率计费中心 + **互动柱状分布图（L0–L3 渐进式披露）** + 去除前端「西游记」提示；<br>④ 修复插件 Flex 宿主 `container-type: inline-size` 收缩坍塌 + 修复 WPF 列表/表格固定尺寸，窗口最大化同步扩展；<br>⑤ 移除低频「日志」页；加固跨进程 `DSHGuard-ShowWindowEvent` 托盘唤醒；<br>⑥ 双端巨石文件全面模块化拆分，1195 项自检与 `dsh-trust-check`（score=33 零红线）通过，完成 GitHub Release + npm OIDC 双源发布 |

---

## 三、下一阶段候选路线图（`2.6.x` 桌面端 + `v2.9.x` 伴生插件）

> 说明：以下为经本轮架构拆分后的下一阶段清晰可执行工作包，全部建立在当前干净主干（`88a41df06949`）之上，可按优先级逐项立项推进。

### P0 · 生态同步与真实反馈巡检（短期随手可做）
1. **社区插件目录同步检查与 `2.5.0` 上线跟踪**
   - 按 `docs/PROMOTION-推流与收录指南.md` 与既定轻量化 GitHub Data API 规范，核对/同步 `awesome-dsh-plugin` 中 `@gluztm/dsh-guard@2.8.0` 的描述与链接，确保新用户可直接搜到 `2.8.0`。
   - 收集 `2.5.0` 热更新在非首次安装机器上的实际回馈（确认从 `2.4.x` 使用安装包升到 `2.5.0` 后，从 `2.5.0` 起跨版本测试局内热更链路）。
2. **自定义 GitHub 镜像测试器小工具优化**
   - 在「设置 → 常规 → GitHub 访问」增加轻量实测状态时间戳展示，让用户一眼分辨各节点是否处于 5 分钟冷却期。

### P1 · 用量中心与成本治理深化（中周期主力方向）
1. **自定义模型单价表持久化与双端同步**
   - 当前「用量 → 计费」费率覆盖已各自落地，可增加 `~/.dsh/guard-state/pricing-overrides.json` 结构化共享单价表，使伴生插件 Web 侧与桌面守护壳更改自定义单价或 USD/CNY 汇率后**双端自动对齐口径**。
2. **消费预算软提醒与脱敏账单导出**
   - 在完全本地计算前提下增加「日/月成本预算提示阈值」与一键导出 Markdown / CSV 消费报表（严禁带出绝对路径与对话正文，仅导汇总与请求耗材维度）。
3. **热更新 SHA-256 自动核对联动**
   - 让 `MainWindow.Tools.GuardUpdate` 在下载 `DSHGuard-Portable-<ver>.zip` 时同步拉取同一发行版的 `SHA256SUMS-<ver>.txt` 做强制哈希比对，再交接脱壳替换器，将便携热更包的完整性验证与安装向导拉齐到同一安全等级。

### P2 · 多插件开放治理协同与工程质量（远期演进）
1. **与上层监督型插件（如 `dsh-chief 4.0`）只读契约实装对接（`v2.9.0` 已完成本地封板与预打包，待正式推送发版）**
   - 伴生插件端已落地 `lib/chief-bridge.mjs`（`dsh-guard.service/v1`）：通过 `ctx.provide('dshGuard', ...)` 对外提供纯脱敏快照、健康/用量/路由/安全基线摘要、变更单/工单只读查询与事件订阅，并通过 `ctx.inject(['dshChief'])` 与 `dsh-chief.extension/v1` 双向零耦合联动（注册 `dsh-guard` 卫星、注册 Pipe A `dsh-guard:status` 上下文提供者、订阅 `chiefEvents` 联动刷新与节流落盘、`invalidateExtContextCache` 同步失效）；
   - 前端已落地 `src/client/chief-slot.js`（`dshGuardUi` 总线 + `chief.settings.extensions` Child Slot 实时态势卡片，在 `dsh-chief 4.0` 中位于专家模式设置与 DIY 工坊）及 `GET /api/dsh-guard/contract/bridge`（43 条鉴权路由），并在协同契约卡片展示 `dsh-chief` 联动状态；
   - 发版至 npm 后可按交接单将 `registry/dsh-guard.json` 投稿至 `dsh-chief-hub`。
2. **DSH `0.3.x / 0.4.x`（已验证 `0.4.0-rc.1`）双端全链路兼容升级（`2.5.1` / `v2.9.0` 已完成本地封板与预打包，待正式推送发版）**
   - 伴生插件：`packages/dsh-guard/package.json` 兼容性放宽至 `dsh: >=0.1.5-rc.1 <0.5.0-0` 与 `dsh-tools: >=0.1.0-rc.6 <0.5.0`；全部 43 条路由显式声明 `kind: 'exact'`、`auth: 'required'`，并在 `isRequestAllowed` 中兼容 `peer` 注入、`connection.admit()`（DSH `0.3.x / 0.4.x`）与 `connection.requestRejection()`（旧版）三代鉴权；`src/client/entry.js` 增加 `sidebarRightTabs` HMR 重复注册幂等保护。
   - 桌面守护壳：`MainWindow.DesktopSide.cs` 将桌面更新默认渠道收敛至 `stable` 并从 `resources/app-update.yml` 校验解析通道，新增 `DesktopInstallerUrlsFor` 支持 `0.3.x / 0.4.x` `/stable/` 子目录直链与 `0.2.x` 根路径回退；`tools/install-node.ps1` 及 `installer/payload/Tools/install-node.ps1` 将 LTS 选择基线与兜底版本提升至 `>=24.22.3`（满足 `0.3.x / 0.4.x` Node 运行时要求）。
3. **桌面端 UI 自动化截图与布局回归门禁升级**
   - 将窗口 `1000×660` ↔ `1600×960` 及最大化状态下的主要页面（用量、凭据、插件、综合）尺寸契约纳入 `SelfTest.UsageStats.cs` 同级常态回归，防止未来迭代再次引入固定宽度/高度遮挡回归。

---

## 四、不可妥协的发布与质量门禁基线

每次发版前必须满足全部以下客观判据：
1. **桌面端编译与门禁**：`dotnet build -c Release` **0 警告 0 错误**（`<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`）、`tools/check-target-hygiene.ps1` `OK`、`tools/check-wiring-gate.ps1` `OK`。
2. **桌面端自检门禁**：在干净提交（`# tree clean`）下通过 `installer/build-installer.ps1` 运行 payload `--selftest`，要求 `EXIT=0 / FAIL=0 / PASS>1190`。
3. **伴生插件门禁**：
   - `node tools/build-companion-client.mjs --check` 零漂移；
   - `packages/dsh-guard` 全目录 `.mjs/.js/.json/.md` 保持 **纯 LF（无 `\r`）+ 无 UTF-8 BOM**；
   - `node packages/dsh-guard/test/smoke.mjs` 与 `smoke-http-tools.mjs` 全部 PASS；
   - `npx --yes dsh-trust-check@0.2.1 --dir packages/dsh-guard --json` 必须保持 `errors=[]`、`redLines=[]`、`secretTouches=[]`、`injections=[]`、`hasBuildScript=false`。
4. **发布双源验证**：GitHub Release 附件齐备（Setup / Portable / SHA256SUMS / `.tgz`），并通过 `.github/workflows/publish-npm.yml`（OIDC + Provenance）上传后实测 `npm pack @gluztm/dsh-guard@<ver>` 下载字节与本地产物一致，并刷新 `npmmirror`。
