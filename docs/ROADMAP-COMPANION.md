# `@gluztm/dsh-guard` 伴生插件长期演进计划书（DSH Control Plane）

> **定位宣言**：将 `@gluztm/dsh-guard` 建设成为 **DeepSeek Harness (DSH)** 的跨平台运行时底座总管与治理控制面（DSH Control Plane）。  
> **核心分工**：监督型插件/主代理专注**任务流程、上下文记忆与执行纪律**；`@gluztm/dsh-guard` 专注 **当前运行端底座健康、扩展负载、MCP/路由稳定性、存储生命周期与可逆安全护栏**。两者职责正交，通过标准化低 Token 工具与脱敏状态文件自然协同。

---

## 一、全局设计原则

1. **三阶风险分级模型（自然兼容人类审批与监督 Agent）**
   - **L0 · 只读态势层**：当前运行端自动锁定扫描、上下文负担画像、MCP 安全探活、日志浓缩故障雷达、存储热力图、按需显式配置 Diff 对比、安全基线审计。任何只读角色均可零风险调用。
   - **L1 · 可逆自愈层**：创建快照、快照置顶保护、修复断裂符号链接、导出脱敏环境蓝图、将冗余备份与旧会话移入可恢复回收区（带 Dry-Run 预览）。
   - **L2 · 底座变更层**：插件/MCP/Skills 开关、MCP 超时改写、场景套件一键切换、`web` / `desktop` 按需选择性同步、无密钥模型路由微调、快照还原。一律遵循 **`Dry-Run 预览 / Diff → 自动前序快照 → 原子写入 → 脱敏审计流水`** 四步事务。
2. **严格通用性与隐私安全红线**
   - 所有发现、扫描、预设与建议完全基于 DSH 官方标准运行端（`desktop` 与 `web`）和标准协议规范动态推导，绝不扫描无关自定义目录或依赖特定机器私有组件。
   - 严守零密钥泄密：对 `.credentials.yaml` 永不做明文读取、切片或回显，仅核验键名存在性并单向写入；严格保护 `*_ACCOUNT_*` OAuth 授权段。
   - 网络操作克制合规：本地服务探活严格限制回环地址（`127.0.0.1` / `localhost` / `::1`），消除 SSRF 风险；不引入第三方外部运行时依赖。
   - 低 Token 信息密度：工具与命令输出默认“结论先行 + 异常优先 + 可钻取”，避免向模型上下文倾倒大段原始 YAML 或全量日志；常规巡检零跨端冗余。

---

## 二、分阶段演进路线

### Phase 1（v2.4.3 · 已完成落地）：单端聚焦 · 瘦身提效 · 探活与容错自愈
聚焦“只看当前正在用的端、管住开机上下文膨胀、提前发现坏掉的 MCP”：
- **单端智能识别与零冗余界面**：启动时自动识别宿主运行端——桌面端只检视 `desktop`，Web 端只检视 `web`，不扫描无关实验性或私有目录，并移除无意义的跨端漂移冗余告警。
- **断链容错自愈**：检测并修复当前端 `node_modules` 失效符号链接 / NTFS Junction；对本地无法找到目标源的孤立断链以 HTTP 200 返回精确清单与处理建议，避免界面报 HTTP 400。
- **MCP 服务超时调优与安全本地探活**：支持对 `@deepseek-ai/dsh-mcp-client` 无损调整 `toolCallTimeoutMs`（`5000`–`600000 ms`）；提供回环端口 TCP 探活与 `stdio` 命令/入口脚本文件校验，输出紧凑绿/黄/红诊断视图。
- **上下文负担体检与 Skills 可见性治理**：
  - 汇总当前端启用扩展、启用 MCP、常驻提示词文件（`prompt-inject.md`、`MEMORY.md`、`prompts/*.md`、`system-prompt`）估算体积与开机基线 Token 负荷。
  - 统一扫描 `~/.dsh/skills`、`~/.agents/skills` 与插件内置只读 `SKILL.md`，支持对用户技能无损切换 `disable-model-invocation` 与 `user-invocable`（带 SHA256 指纹防冲突检查）。
- **凭据预设通用化 & 快照置顶与脱敏审计流水**：
  - 凭据新增抽屉集成 7 套主流通用模型平台环境变量预设；
  - 插件原生快照支持 **📌 置顶保护**（自动清理轮转跳过置顶快照与手动快照）；
  - 全变更动作写入 `~/.dsh/guard-state/audit.jsonl`（纯结构化脱敏记录）。
- **扩展 Agent 能力与 CLI**：新增 L0 只读工具 `dsh_guard_context_audit` 与 `dsh_guard_mcp_probe`、`/guard context|mcp` 斜杠命令及 `dsh-guard context|mcp-probe|audit` CLI 命令（支持 `--target desktop|web`）。

---

### Phase 2（v2.5.0 · 已完成落地）：场景一键换装 · 显式按需双端同步 · 存储卫生与日志雷达
聚焦“根据任务随时切换 DSH 工作形态、治理长期使用产生的磁盘膨胀与隐性报错”：
1. **工作场景套件（Scene / Loadout Manager，`lib/scenes.mjs`）**
   - 内置 `lean-coding`（轻量编码）、`creative-full`（全量创作）、`safe-mode`（安全极简）3 套预设模板及 `~/.dsh/guard-state/scenes.json` 自定义场景保存/删除；依托通用扩展分类器动态识别扩展类别，支持 L0 Dry-Run 预览与 L2 事务切换（自动 `auto-scene` 快照 + 单条 `scene.apply` 聚合审计），始终保护 `@deepseek-ai/*` 核心组件与插件自身。
2. **显式按需 `web` ↔ `desktop` 配置 Diff 与无损合并（`lib/sync.mjs`）**
   - 保持常规巡检零跨端冗余；仅在显式发起 `profile-diff` / `/guard diff` / 面板比对时比较 `llm-providers`、`mcp-servers`、`permissions` 区块，无损保留 `!!js` 标签、行内注释与目标端独有条目，零明文密钥处理，合并前自动写入 `auto-sync` 快照与审计记录。
3. **`~/.dsh` 存储空间热力图与可逆回收站（`lib/hygiene.mjs`）**
   - 有界盘点 10 个标准分区（`cache`、`profiles/*/*.bak*`、`attachments`、`sessions-offline`、`sessions`、`rewind-snapshots`、`undo-snapshots`、`guard-snapshots`、`dsh-runtimes`、`guard-recycle`），强制跳过软链接、置顶快照与全部凭据/密钥备份文件（`.credentials.yaml.bak-*`）；支持 Dry-Run 预估、可逆移入 `~/.dsh/guard-recycle/<batchId>` 与一键还原。
4. **运行时低 Token 日志故障雷达（`lib/hygiene.mjs`）**
   - 有界读取 `~/.dsh/logs` 与桌面端宿主日志（单文件末尾 256 KB、最多 40 文件），严格脱敏 API Key / Bearer Token / 家目录路径，过滤分隔符噪音，按错误签名聚合去重并给出针对性处置建议；新增 `dsh_guard_scenes`、`dsh_guard_profile_diff`、`dsh_guard_storage_audit`、`dsh_guard_log_radar`（累计 10 个 Agent 工具）、22 条带鉴权 HTTP 路由、侧边栏第 6 页签「维护 / Ops」及对应 `/guard` 与 CLI 子命令。

---

### Phase 3（v2.6.0 · 已完成落地）：模型路由无密钥微调 · 安全基线 · 环境蓝图
聚焦“把运行底座管成可版本化、可校验、可迁移的工程资产”：
1. **无密钥模型路由微调与通道健康矩阵（`lib/routing.mjs`）**
   - 检查所有 `llm-pi-ai` 提供商的协议与 `baseURL` 规范匹配度（后缀一致性告警、非回环明文 `http://`、遗留字段与内联明文检测、跳过 `*_ACCOUNT_*` OAuth 块的孤儿凭据键识别）。
   - 支持在不触碰任何 API Key 明文的前提下，通过原位 `# [dsh-guard:disabled]` 注释块可逆启停单个模型（保护至少保留 1 个启用模型），无损微调 `reasoning` 推理档位与 `cacheRetention` 缓存保留参数，并自动记录 `auto-routing` 快照与审计流水。
2. **宿主安全基线体检（`lib/baseline.mjs`）**
   - 只读审计各 Profile 中权限预设（`read-only` / `workspace-write` / `danger-full-access` 沙箱级别与审批策略）、开发者开关、`webServer` / 外连桥接状态与 `.credentials.yaml` 文件权限形态，产出客观态势简报。
3. **脱敏环境蓝图导出与引导导入（Sanitized Blueprint，`lib/baseline.mjs`）**
   - 一键生成零密钥、零本机路径的纯结构化环境配方文件（依赖清单、权限预设、无密钥模型路由结构、MCP 模板与可写 Skill 可见性开关态），支持 Dry-Run 预检与 `auto-blueprint` 事务引导导入，自动标出缺失第三方包与待补凭据键；累计 13 个 Agent 工具、29 条鉴权 HTTP 路由与对应 `/guard` / CLI 子命令。

---

### Phase 4（v2.7.0 · 已完成落地）：面向监督型 Agent / 参谋长的标准化治理接口契约
本阶段**不预先耦合具体外部插件的私有 API**，通过清晰边界与标准化脱敏状态文件实现天然可插拔接入（`lib/contract.mjs`，累计 16 个 Agent 工具、37 条鉴权 HTTP 路由）：
1. **标准化只读态势投影**：在 `~/.dsh/guard-state/health-summary.json` 维护最近一次脱敏体检摘要（Profile 列表、异常项、上下文负荷等级、MCP 探活状态、模型路由/基线态势、24h 日志雷达、近期审计时间戳及待审变更单/未结工单计数），零绝对路径与零密钥，任何授权插件均可零开销读取。
2. **L0–L2 能力与审批流契约（`~/.dsh/guard-state/change-plans.json`）**：
   - 上层协调者（如 `dsh-chief`）可直接调用 **L0 只读工具** 感知底座瓶颈（例如在开启高强度任务前先检查所需 MCP 是否存活、当前上下文是否过载）；
   - 需要执行 **L1/L2 底座变更**（支持 `scene-apply`、`toggle-entry`、`mcp-timeout`、`routing-toggle-model`、`routing-tune`、`snapshot-restore`、`storage-recycle`、`repair-links`）时，伴生插件先行 Dry-Run 并持久化 `{ planId, summary, diffPreview, rollbackSnapshotId }` 标准变更单（支持自动过期、防重复执行），可由人类在界面/CLI 审批确认，也可交由监督型 Agent 按契约协同编排。
3. **带外重型动作双向工单升级（`~/.dsh/guard-state/tickets.json`）**：对于必须进程外处理的动作（`process-unlock`、`cold-package-op`、`vault-dpapi`、`runtime-upgrade`、`host-restart`），伴生插件支持 L0 智能建议与脱敏去重工单建单，由用户或原生桌面端（`DSHGuard.exe`）接力闭环。

---

### Phase 5（v2.8.0 · 已完成落地）：DSH 专属本机用量与成本看板 · 模块化拆分 · npm OIDC 上线
聚焦“纯本地、零隐私泄漏地算清 DSH 每一笔 Token 与费用消耗，并把前后巨石文件拆清”：
1. **纯 DSH 本地增量用量与计费引擎（`lib/usage/*`、`lib/pricing.mjs`）**：
   - 仅增量索引 `~/.dsh/storages/session_projcache/sessions` 与 `.zst` 会话日志纯数值遥测（绝不读取正文与绝对路径），按项目与时间窗（`全部 / 30 天 / 7 天 / 24 小时`）切片，支持 USD/CNY 汇率切换、输入/输出/缓存读写分档与峰谷计费，并与桌面守护壳 `2.5.0` 保持同一口径。
2. **渐进式披露前端与 Flex 宿主自适配（`src/client/tabs/usage*.js`、`src/client/styles/*.js`）**：
   - 落地 **4 维交互 KPI + 点击式互动柱状分布图（`Tokens / 成本 / 请求`、`24 时 / 7 天 / 30 天 / 12 周`）+ L0–L3 内联详情抽屉与分桶堆叠比例条 + 请求日志/供应商/模型明细**，去除界面中与主题无关的「西游记」提示文案。
   - 修复 DSH 宿主弹性容器下的收缩态坍塌 bug（移除破坏父级 `auto` 宽度的 `container-type: inline-size`，改为显式宽度与 `[data-variant="dock"]` / `@media` 响应式规则）。
3. **前后端全方位模块化重构与生产发布**：
   - 前端拆分为 `src/client/*` 共 32 个模块并经 `tools/build-companion-client.mjs` 一键构建校验为 `lib/client.js`；后端拆分为 `lib/usage/*`、`lib/inspector/*`、`lib/http/*`、`lib/agent/*`，累计 42 条鉴权 HTTP 路由、17 个 Agent 工具；
   - 同步更新配套桌面端下载直链到 `DSHGuard 2.5.0`，通过 `smoke.mjs`、`smoke-http-tools.mjs`、`dsh-trust-check@0.2.1`（`score=33` 零红线）与 npm OIDC + SLSA Provenance 正式发布至 `registry.npmjs.org`（`latest: 2.8.0`）及 `npmmirror`。

---

### Phase 6（v2.9.0 · 已完成本地封板与预打包，待正式推送发版）
> 完整双端下一阶段规划已沉淀至总计划书 [PLAN-DSHGuard-2.5.0-and-Next.md](PLAN-DSHGuard-2.5.0-and-Next.md)。核心落地与后续方向包括：
- **外部监督插件双向联动（`v2.9.0` 已封板）**：新增 `lib/chief-bridge.mjs`（提供 `dshGuard` / `dsh-guard.service/v1` 服务并与 `dsh-chief.extension/v1` 双向零耦合桥接：注册 `dsh-guard` 卫星、Pipe A `dsh-guard:status` 态势采集、事件联动与 `GET /api/dsh-guard/contract/bridge`）、前端 `src/client/chief-slot.js`（`dshGuardUi` + `chief.settings.extensions` Child Slot 实时态势卡片，在 `dsh-chief 4.0` 中位于专家模式设置与 DIY 工坊），并完成与真实 `dsh-chief 4.0` `createChiefExtensionBus` 的正/逆序双序联调验证；
- **DSH `0.3.x / 0.4.x` 全链路兼容升级（`v2.9.0` 已封板）**：放宽 `package.json` 兼容区间至 `<0.5.0-0` / `<0.5.0`（已验证 `0.4.0-rc.1`）、全路由声明 `kind: 'exact'` / `auth: 'required'` 并兼容 `peer` / `connection.admit()` / `requestRejection()` 三代鉴权、补充 `sidebarRightTabs` HMR 幂等注册防护，并同步完成桌面壳 `2.5.1` 的 `stable` 更新源与 `Node >=24.22.3` 安装基线适配；
- **双端费率与汇率配置协同（v2.10+ 候选）**：通过 `~/.dsh/guard-state/pricing-overrides.json` 同步伴生插件与桌面端的自定义模型费率与汇率；
- **本地预算预警与脱敏账单导出（v2.10+ 候选）**：纯本地计算日/月预算提醒与脱敏 Markdown/CSV 账单导出。
