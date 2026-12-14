# DSH 守护壳 · 历代发布说明

这一页把历代版本的发布说明并排放在一起：一行一版，从新到旧，每行一句话说清这一版改了什么。

- **逐条内容**在 [CHANGELOG.md](CHANGELOG.md)：那里的版本段落沿用旧体例（1.4、1.5 等短名），本页按发布号写全（1.4.0、1.5.0）。
- **发布说明正本**在 GitHub Release 页面：点版本号即到该版 Release。
- 本页只做一览，不重复正文；发布后新版本只往表头加一行。

| 版本 | 日期 | 这一版改了什么 |
| --- | --- | --- |
| [2.5.1](https://github.com/gluztm/DSHGuard/releases/tag/2.5.1) | 2026-12-28 | **DSH `0.3.x / 0.4.x` 双端全链路兼容 + `@gluztm/dsh-guard` v2.9.0 `dsh-chief 4.0` 双向联动**：桌面端更新默认渠道收敛为 `stable` 并校验解析 `app-update.yml`，支持 `0.3.x / 0.4.x`（已验证 `0.4.0-rc.1`）`/stable/` 候选直链并保留 `0.2.x` 回退，`install-node.ps1` 基线升至 `Node >= 24.22.3`（1202 项自检 0 失败）；伴生插件放宽兼容区间至 `<0.5.0-0` / `<0.5.0`、全路由声明 `kind: 'exact'` / `auth: 'required'` 并兼容 `peer` / `connection.admit()` / `requestRejection()` 三代鉴权、补充 `sidebarRightTabs` HMR 幂等防护，并新增 `lib/chief-bridge.mjs`（`dshGuard` 服务 + `dsh-chief.extension/v1` 卫星/Pipe A/事件联动）、`GET /api/dsh-guard/contract/bridge`（43 路由）及挂载在参谋长专家设置与 DIY 工坊 `chief.settings.extensions` 槽位的实时态势卡片。 |
| [2.5.0](https://github.com/gluztm/DSHGuard/releases/tag/2.5.0) | 2026-12-09 | **局内免安装热更新 + GitHub 选路修复 + DSH 专属用量与互动柱状图 + 模块化拆分**：桌面端新增 `DSHGuard-Portable-2.5.0.zip` 局内原地热更重启（不中断运行中的引擎）；修复 GitHub 多线智能选路（淘汰失效站点，切至 5 节点 `gh-proxy` 生态+测速排序与 5 分钟冷却）；新增「用量」中心（仅统计 DSH，4 维交互 KPI + 点击式互动柱状分布图 + L0–L3 渐进式披露 + 请求日志与模型成本 + 窗口自适应宽高缩放 + 移除西游记提示）；移除低频「日志」页并加固跨进程单实例托盘唤醒（`DSHGuard-ShowWindowEvent`）；完成桌面端与伴生插件 `@gluztm/dsh-guard@2.8.0` 巨石文件模块化拆分（1195 项自检全通过，`smoke` 与 `dsh-trust-check` 零红线全绿）。 |
| [2.4.3](https://github.com/gluztm/DSHGuard/releases/tag/2.4.3) | 2026-11-19 | **桌面端防卡死与锁解除升级 + `@gluztm/dsh-guard` 单端自适应控制面**：桌面端新增 git「最新提交」快速失败与停滞看门狗熔断 + 单插件停止更新、`ProfileLockManager` 安全侦察并解除 `profile` 残留插件进程锁、Win11 DWM 原生圆角对齐及 7 套主流平台带矢量 Logo 预设下拉列表（修复左键单击即收起并移除私人预设）；伴生插件升级单端自动识别（桌面端仅管 `desktop` / Web 端仅管 `web`，忽略 `headless` 与自定义目录、零跨端漂移冗余）、断链修复未解析项改回 HTTP 200 清单提示（修复原 HTTP 400）、本地 MCP 回环/stdio 安全探活与超时调优、开机上下文与 Skills 可见性开关、快照置顶保护、脱敏审计流水，以及 Cordis 严格 Proxy 兼容（全量自检 1183 项与 `smoke.mjs` / `dsh-trust-check` 全绿）。 |
| [2.4.2](https://github.com/gluztm/DSHGuard/releases/tag/2.4.2) | 2026-11-15 | **优化伴生插件 `@gluztm/dsh-guard` 体验并与桌面端协同联动**：全面增强 Web 侧边栏与 CLI 的内置管理能力，新增 Web/Desktop 插件与 MCP 开关（写前自动备份）、纯 Node 断链修复、`llm-pi-ai` 巡检与 `.credentials.yaml` 单向盲写（`dsh-trust-check` 零红线零秘密读取）以及本地 YAML/JSON 配置快照 + 实时 SHA256 差异对比与白名单回滚（含 `dsh_guard_backup` 与 `/guard backup`）；同时优化桌面端检测与标题栏直达联动，并在「插件 / 凭据 / 快照」页签底部折叠面板说明进程外托管、DPAPI 保险箱等桌面端专属能力分工及可选安装包入口。 |
| [2.4.1](https://github.com/gluztm/DSHGuard/releases/tag/2.4.1) | 2026-11-15 | **伴生插件 `@gluztm/dsh-guard` 视觉重构 + Windows 桌面端直链导流 + 市场画廊**：重写 `packages/dsh-guard/lib/client.js`，基于 `--dsw-alias-*` 语义色板打造日/夜自适应微扁平侧边栏（线性 SVG、顶部 3 列 KPI 条、Segmented 分段导航、进度条与状态徽章）；未安装 `DSHGuard.exe` 时在总览与凭据页高亮展示桌面端完整能力（一键启停、40+ 插件、CC Switch 凭据、自动快照回滚）并提供 `DSHGuard-Setup-2.4.1.exe` 直链下载引导，已安装时提供一键拉起桥接；新增 `screenshots.json`、伴生插件多态预览图 `241-companion-sidebar.png` 及中英安装引导，`dsh_guard_open` / `/api/dsh-guard/overview` / `/guard open` 同步附带直链元数据。 |
| [2.4.0](https://github.com/gluztm/DSHGuard/releases/tag/2.4.0) | 2026-11-14 | **前端视觉重塑 + 结构化四协议凭据中枢 + CC Switch 多源导入 + `@gluztm/dsh-guard` 跨平台伴生插件**：重构 42 枚日夜对称语义色令牌、高透磨砂毛玻璃（与纯色模式自由切换）与动态跳跃收藏星标；「凭据」升级独立零缓存中枢，支持卡片点击直展编辑、OpenAI / Anthropic / Google Gemini 等四大协议智能路径补全（`/v1` / `/v1beta`）与推理/思考特色配置、探测模型下拉选择及单模型连通性测试与能力弹窗，并保留 CC Switch 多源只读预览导入（`cc-switch.db`、`ccswitch://` 深链、剪贴板、拖入文件）；标题栏双轨切换换装清脆抛硬币音效，底部彩蛋新增极光流光动画与 DeepSeek 梗句；伴生插件升级为 `@gluztm/dsh-guard@2.4.0`，新增跨平台 **DSH Web 右侧栏**双轨体检、脱敏凭据对账与快照面板（全量自检 1175 项通过）。 |
| [2.3.4](https://github.com/gluztm/DSHGuard/releases/tag/2.3.4) | 2026-11-14 | 稳定性与体验集中收敛：长说明插件检查更新不再截断漏检、环境脚本无损写回 PATH 并严格校验端口、异常日志完整留痕内层报错；Web/桌面双轨切换检查更新与新机提示不再串轨，日间模式多处深色残留与多屏最大化偏移一次修齐，前端原版提示框全部统一，打包门禁同步守护五份随包脚本防漂移。 |
| [2.3.3](https://github.com/gluztm/DSHGuard/releases/tag/2.3.3) | 2026-11-07 | 装不上的插件能装了：压缩包发布不再被判「不合法包名」，切下载线路会真的换地址重试，git 源检查更新不再总是显示查询失败；卸载时会报出挡路的程序与启动来源，中文目录输出不再乱码，双开时日志不再互删；打包前还会自动核对关键逻辑真被调用。 |
| [2.3.2](https://github.com/gluztm/DSHGuard/releases/tag/2.3.2) | 2026-11-04 | 2.3.1 的补丁位：修复交付链的可复现性（产物带上提交短 hash、中文语言包与 SDK 钉进仓库、自检进打包门禁），并补齐一条一直没被真正验证过的自检断言。 |
| [2.3.1](https://github.com/gluztm/DSHGuard/releases/tag/2.3.1) | 2026-10-29 | 2.3.0 的补丁位：同一个 release 内的一次功能性增补，不改 2.3.0 的任何既有判据 —— GitHub 访问开关、插件市场按最近收录排序、桌面版若干界面修复。 |
| [2.3.0](https://github.com/gluztm/DSHGuard/releases/tag/2.3.0) | 2026-10-26 | 综合管理功能区落地：把 DSH 自己的资源（profile / patch / skills / prompts / sessions）收进一屏，从只读展示升级为可增删改启停的真管理。 |
| [2.2.5](https://github.com/gluztm/DSHGuard/releases/tag/2.2.5) | 2026-10-26 | 版本页可回滚 + 生态趋势条目显示精简。 |
| [2.2.4](https://github.com/gluztm/DSHGuard/releases/tag/2.2.4) | 2026-10-25 | 2.2.3 当晚现场二轮收口：桌面版卸载与禁用的三处结构性缺陷、生态趋势页跳转。 |
| [2.2.3](https://github.com/gluztm/DSHGuard/releases/tag/2.2.3) | 2026-10-24 | 桌面版用户启动、插件更新与 pnpm 安装树故障修复。 |
| [2.2.2](https://github.com/gluztm/DSHGuard/releases/tag/2.2.2) | 2026-10-19 | 提高安全性。 |
| [2.2.1](https://github.com/gluztm/DSHGuard/releases/tag/2.2.1) | 2026-10-17 | 插件页的看图和分类栏重做，界面文字精简，并修了几处显示和操作上的问题（自检 906 项全部通过）。 |
| [2.2.0](https://github.com/gluztm/DSHGuard/releases/tag/2.2.0) | 2026-10-16 | 一次大型审计之后的集中「健康行动」：以 2.1.0 的代码为对象做全量体检。 |
| [2.1.0](https://github.com/gluztm/DSHGuard/releases/tag/2.1.0) | 2026-10-04 | 设置 → 版本在桌面版下换掉 Web 引擎的两张卡，改为桌面版自己的版本 / 安装目录 / 日志目录 / 运行状态。 |
| [2.0.1](https://github.com/gluztm/DSHGuard/releases/tag/2.0.1) | 2026-10-01 | 修「检查更新」始终查不到新版本（仓库属主写错、接口 404）、下载页按钮指向不存在的网址、文件属性版本号与程序内不一致。 |
| [2.0.0](https://github.com/gluztm/DSHGuard/releases/tag/2.0.0) | 2026-09-30 | 左上角新增全局切换开关（Web / 桌面），插件页与快照页一起切，桌面版也能用「一键更新」。 |
| [1.5.0](https://github.com/gluztm/DSHGuard/tree/1.5.0) | 2026-09-29 | 本程序同时接管 DSH 桌面版：插件目录与配置和网页引擎分开，两边都能看、能存档回滚，桌面版也能全面管理插件。 |
| [1.4.1](https://github.com/gluztm/DSHGuard/releases/tag/1.4.1) | 2026-09-28 | 趋势页新增第四张榜「总计下载」（历史累计量，标注累计截止日），星标榜统一用 k 作单位，每行高度统一。 |
| [1.4.0](https://github.com/gluztm/DSHGuard/releases/tag/1.4.0) | 2026-09-28 | 左侧导航新增「趋势」一屏（涨星最快 / 本周下载 / 星标总数），数据来自 dsh.so，每小时最多取一次且切到该屏才联网。 |
| [1.3.8](https://github.com/gluztm/DSHGuard/releases/tag/1.3.8) | 2026-09-28 | 记录自己被打开的次数（第 10 次问要不要点 Star，之后每满 100 次再问），版本卡新增「发布页面」按钮，看图大图每次以整图适应窗口居中显示。 |
| [1.3.7](https://github.com/gluztm/DSHGuard/releases/tag/1.3.7) | 2026-09-25 | 守护壳自身的版本自动检查 + 查到新版本弹窗问要不要升级，并修「立即更新」点了没反应。 |
| [1.3.6](https://github.com/gluztm/DSHGuard/releases/tag/1.3.6) | 2026-09-23 | 看图界面版面调整：去滚动条、去深色底衬、铺满显示区，翻页箭头加大并加悬停提示。 |
| [1.3.5](https://github.com/gluztm/DSHGuard/releases/tag/1.3.5) | 2026-09-22 | 插件卡片创建时间移入悬停提示，修正插件兼容性判定偏宽（确切版本号按精确匹配）。 |
| [1.3.4](https://github.com/gluztm/DSHGuard/releases/tag/1.3.4) | 2026-09-22 | 更新进度窗新增「发布页面」按钮，超一分钟提示网络不佳建议手动下载，图片缓存加 256MB 上限。 |
| [1.3.3](https://github.com/gluztm/DSHGuard/releases/tag/1.3.3) | 2026-09-22 | 插件市场分类标签改一行显示（放不下收进「更多」弹可滚动下拉），分类栏随滚动自动收起。 |
| [1.3.2](https://github.com/gluztm/DSHGuard/releases/tag/1.3.2) | 2026-09-22 | 看图界面去深色底与描边，放大图以鼠标位置为锚点缩放，支持按住拖动查看局部。 |
| [1.3.1](https://github.com/gluztm/DSHGuard/releases/tag/1.3.1) | 2026-09-22 | 修应用内更新可能长时间停在某百分比不动（加总时长上限、超时如实说明并退下载页），取消信号覆盖更新全过程，进度窗不再强制置顶。 |
| [1.3.0](https://github.com/gluztm/DSHGuard/releases/tag/1.3.0) | 2026-09-21 | 看图界面支持 Ctrl + 滚轮缩放，翻页改为左右两侧热区，点图片中间打开仓库页。 |
| [1.2.3](https://github.com/gluztm/DSHGuard/releases/tag/1.2.3) | 2026-09-21 | 本地插件页「筛选」改「排序」（安装时间 / 创建日期 / 更新日期 / 兼容性），新增两项本地记账，插件卡片新增两处时间。 |
| [1.2.2](https://github.com/gluztm/DSHGuard/releases/tag/1.2.2) | 2026-09-20 | 修应用内更新线路表把显示名当请求地址（四条线路瞬间全败），下载短暂间歇不再当场失败，依次尝试多条线路，本地写入失败不再换线路重试。 |
| [1.2.1](https://github.com/gluztm/DSHGuard/releases/tag/1.2.1) | 2026-09-20 | 修下载连接中途被破坏，以及部分网络能连上却取不到数据时改为依次尝试多条线路。 |
| [1.2.0](https://github.com/gluztm/DSHGuard/releases/tag/1.2.0) | 2026-09-20 | 插件变动期间退出增加确认（说明中断后果），更新提前结束时如实说明原因。 |
| [1.1.0](https://github.com/gluztm/DSHGuard/releases/tag/1.1.0) | 2026-09-20 | 应用内更新（设置 → 版本新增「守护壳版本」卡，可查可下载可安装）+ 断电级安全冗余（保留已校验安装包 / 上一版副本 / 恢复脚本），卸载结论改四态如实报告。 |
| [1.0.0](https://github.com/gluztm/DSHGuard/releases/tag/1.0.0) | 2026-09-20 | 首个公开发布版。 |

> 1.5.0 那一版没有单独的 Release 页面，版本号链到对应的代码标签。
