/**
 * Client half of @gluztm/dsh-guard — Cross-platform DSH profile manager,
 * plugin/MCP switchboard, one-way .credentials.yaml writer, llm-pi-ai inspector,
 * and local config snapshot & diff rollback panel for DeepSeek Harness.
 *
 * Strictly zero-secret-leak: never reads, displays, or transmits plaintext secret values.
 * Uses only React.createElement, useState, useEffect, and Component for universal ModuleLoader compatibility.
 */
window.__ModuleLoader__.load({
  id: '@gluztm/dsh-guard',
  factory(require) {
    const React = require('react')
    const h = React.createElement

    const SIDE_ID = 'dsh-guard'
    const API_BASE = 'api/dsh-guard'
    const STYLE_ID = 'dsh-guard-panel-styles-v270'
    const VERSION = '2.7.0'
    const DESKTOP_VERSION = '2.4.3'
    const REPO_FALLBACK = 'https://github.com/gluztm/DSHGuard'
    const RELEASES_ALL_URL = 'https://github.com/gluztm/DSHGuard/releases'
    const RELEASE_FALLBACK = `https://github.com/gluztm/DSHGuard/releases/tag/${DESKTOP_VERSION}`
    const INSTALLER_FALLBACK = `https://github.com/gluztm/DSHGuard/releases/download/${DESKTOP_VERSION}/DSHGuard-Setup-${DESKTOP_VERSION}.exe`

    const ENV_KEY_PRESETS = [
      { id: 'deepseek', label: 'DeepSeek 官方', envKey: 'DEEPSEEK_API_KEY' },
      { id: 'openai', label: 'OpenAI / 通用中继', envKey: 'OPENAI_API_KEY' },
      { id: 'anthropic', label: 'Anthropic Claude', envKey: 'ANTHROPIC_API_KEY' },
      { id: 'gemini', label: 'Google Gemini', envKey: 'GEMINI_API_KEY' },
      { id: 'openrouter', label: 'OpenRouter', envKey: 'OPENROUTER_API_KEY' },
      { id: 'siliconflow', label: '硅基流动 SiliconFlow', envKey: 'SILICONFLOW_API_KEY' },
      { id: 'stepfun', label: '阶跃星辰 StepFun', envKey: 'STEPFUN_API_KEY' },
    ]

    const COPY = {
      zh: {
        brand: 'DSH 守护伴生',
        subtitle: '底座健康 · 路由 · 基线 · 蓝图 · 协同',
        guideDesc: '自动识别当前宿主（桌面端 / Web 端），内置依赖自愈、插件/MCP 启停与探活、无密钥模型路由健康矩阵、安全基线与脱敏蓝图迁移、上下文治理及快照回滚。',
        versionPill: `v${VERSION}`,
        refresh: '刷新',
        refreshing: '同步中',
        langSwitch: 'EN',
        healthy: '配置健康',
        unhealthy: (n) => `${n} 项待处理`,
        loading: '正在读取当前运行档案、上下文负担、MCP/模型与快照…',
        retry: '重试',
        checkedAt: (t) => `同步于 ${t}`,
        openDesktopBtn: '打开桌面端',
        launchingBtn: '正在拉起…',
        tabOverview: '总览',
        tabPlugins: '扩展',
        tabContext: '上下文',
        tabCreds: '模型',
        tabOps: '维护',
        tabSnapshots: '快照',
        kpiHealth: '配置健康',
        kpiHealthOk: '一致',
        kpiHealthWarn: (n) => `${n} 项`,
        kpiExt: '插件 / MCP',
        kpiCreds: '密钥 / 提供商',
        kpiSnaps: '配置快照',
        secProfiles: '当前运行档案',
        webTrack: 'Web 端',
        desktopTrack: '桌面端',
        present: '已就绪',
        absent: '未初始化',
        depsLabel: '总依赖',
        thirdPartyLabel: '第三方',
        mcpLabel: 'MCP 服务',
        disabledLabel: '已禁用',
        brokenLabel: '断链数',
        repairLinksBtn: '一键修复断链',
        repairingBtn: '修复中…',
        allHealthyTitle: '当前运行档案结构健康且无断裂软链接',
        allHealthySub: '当前端的插件依赖、MCP 补丁与环境配置均已对齐，可在上方切换标签管理扩展/探活、上下文与 Skills、单向写密钥或配置快照。',
        quickSnapWeb: '备份当前配置',
        quickGoPlugins: '管理扩展开关',
        quickGoContext: '查看上下文与 Skills',
        contextCardTitle: '开机上下文负担画像',
        contextTokens: (n) => `~${n} tokens 基线`,
        contextLevelLight: '轻量',
        contextLevelModerate: '适中',
        contextLevelHeavy: '较重',
        contextStatsLine: (plug, mcp, sk) => `启用第三方 ${plug} · MCP ${mcp} · 模型可见技能 ${sk}`,
        contextPromptsTitle: '常驻提示词与配置注入体积',
        contextSkillsTitle: 'Skills 可见性治理',
        contextSkillSearch: '搜索技能名称、来源或说明…',
        contextSkillsEmpty: '未匹配到技能文件。',
        skillReadOnly: '插件只读',
        skillModelVis: '模型可见',
        skillCmdVis: '命令可见',
        promptsBytes: (b, tk) => `${b} B · ~${tk} tok`,
        warningsTitle: '巡检提示',
        searchPlaceholder: '搜索插件包名、loader ID 或 MCP 服务名…',
        mcpSectionTitle: 'MCP 服务管理与探活',
        mcpEmpty: '当前档案尚未配置 MCP 服务。',
        mcpProbeBtn: '探测本地 MCP',
        mcpProbingBtn: '探测中…',
        mcpTimeoutBtn: '超时',
        mcpTimeoutSave: '保存超时',
        mcpTimeoutHint: '单次工具调用超时（5000 - 600000 ms）',
        pluginsSectionTitle: '已安装插件',
        pluginsEmpty: '未匹配到插件条目。',
        badgeCore: '核心保护',
        badgeSelf: '当前伴生',
        badgeEnabled: '已启用',
        badgeDisabled: '已禁用',
        badgeAllCount: (shown, total) => `${shown} / ${total}`,
        boundaryPluginsSummary: '能力边界说明：为什么插件全新安装/卸载与强杀锁死进程不在此完成？',
        boundaryPluginsP1: '本插件运行于当前 DSH Node 宿主进程内部：在运行时热删除或重装 node_modules 可能导致已加载模块撕裂锁死；同时为遵循插件最小权限安全红线，本插件不会从远端拉取二进制安装包或托管宿主进程生命周期。',
        boundaryPluginsP2: '在伴生插件内，你可直接安全启停第三方插件与 MCP 服务、调整 MCP 超时、执行本地只读探活并修复断裂依赖链接；完整增删插件与进程外强启停由独立原生桌面端承担。',
        boundaryCredsSummary: '能力边界说明：为什么不在此回显/导出明文密钥或提供 Windows DPAPI 加密库？',
        boundaryCredsP1: '安全合规要求持有前端请求能力的插件不得反向读取并回显真实 API 密钥。本插件采用「只核验键名 + 单向覆盖写入 .credentials.yaml」机制，所有明文仅从输入框单向落盘（0o600），响应报文绝不返回密钥字符。',
        boundaryCredsP2: '硬件绑定的 Windows DPAPI 凭据保险箱加密以及跨 CC Switch 等工具链批量迁移属于系统原生能力，仅独立的 Windows 原生桌面端具备。',
        boundarySnapsSummary: '能力边界说明：为什么配置快照仅恢复 YAML/JSON 配对文件而不覆盖整包扩展？',
        boundarySnapsP1: '伴生插件可在不干扰宿主运行的前提下，安全完成 cordis.patch.yml、cordis.yml、package.json 与 settings.yaml 的实时 SHA256 比对、备份、置顶保护与白名单一键回滚（自动排除 .credentials.yaml）。',
        boundarySnapsP2: '涵盖 node_modules 整包 ZIP 回溯与主程序崩溃后的带外拉起恢复必须脱离宿主进程执行，仅在独立原生桌面端提供。',
        desktopWinLink: `下载 Windows 原生桌面端 v${DESKTOP_VERSION} ↗`,
        desktopReleaseLink: '查看 GitHub Releases ↗',
        desktopNonWinNote: '注：原生桌面端目前仅提供 Windows 安装包；当前平台的启停开关、上下文治理、单向写密钥与配置回滚已全部内置于伴生插件。',
        providersTitle: '模型提供商 (llm-pi-ai)',
        providersEmpty: '尚未在 cordis.patch.yml 中发现 llm-pi-ai 提供商配置。',
        modelsUnit: '个模型',
        keyReady: '密钥就绪',
        keyMissing: '缺密钥',
        setKeyBtn: '设置密钥',
        updateKeyBtn: '更新密钥',
        cancelBtn: '取消',
        closeBtn: '收起',
        dismissBtn: '关闭',
        keyPlaceholder: '输入 API Key（单向写入，保存即清空，绝不回显）',
        writeKeyBtn: '保存密钥',
        writingKeyBtn: '写入中…',
        addKeyToggle: '+ 新增自定义环境变量密钥',
        presetSelectPlaceholder: '常用平台预设（可选自动填入键名）…',
        envNameLabel: '环境变量名 (如 DEEPSEEK_API_KEY)',
        credsAuditTitle: '.credentials.yaml 键名状态审计',
        credsAuditSub: '仅展示键名是否存在及保护标记（绝不读取或传输密钥字符）。',
        credProtected: '受保护 OAuth',
        credPresent: '已写入',
        credEnvOnly: '仅环境变量',
        credsEmpty: '当前尚未创建 .credentials.yaml 或 refs 下尚无键值。',
        snapCreateTargetBtn: '+ 备份当前配置',
        snapCreating: '备份中…',
        snapSourcePlugin: '插件快照',
        snapSourceDesktop: '桌面端快照',
        snapSame: '与磁盘一致',
        snapDiff: (n) => `${n} 处已变更`,
        snapFilesToggle: (n) => `查看 ${n} 个文件比对明细`,
        snapRestoreBtn: '恢复此配置快照',
        snapRestoring: '恢复中…',
        snapPinBtn: '📌 置顶',
        snapUnpinBtn: '取消置顶',
        snapPinnedBadge: '已置顶保护',
        snapNoFiles: '该快照暂无可比对配置文件',
        snapDesktopOnlyTip: '桌面端全量包产物需在桌面端还原',
        auditSectionSummary: (n) => `变更审计流水（最近 ${n} 条脱敏操作记录）`,
        auditEmpty: '暂无通过伴生插件写入的审计记录。',
        fileSame: '一致',
        fileModified: '与现行配置不同',
        fileMissing: '磁盘已删除',
        fileUnknown: '仅记录',
        snapshotsEmpty: '暂无本地配置快照',
        snapshotsEmptyDesc: '点击上方备份按钮，或在修改插件/MCP 开关时自动留存一份配置档案。',
        footerNote: `@gluztm/dsh-guard v${VERSION}`,
        footerHome: 'GitHub',
        scenesTitle: '工作流场景切换 (Loadout)',
        scenesSub: '核心组件与本伴生插件始终受保护；切换前支持 Dry-Run 预览并自动保存快照。',
        scenesSaveCurrent: '+ 保存当前为场景',
        scenesSaveBtn: '保存场景',
        scenesIdPlaceholder: '场景 ID（如 focus-dev）',
        scenesNamePlaceholder: '显示名称（如 专注开发）',
        scenesBuiltinTag: '内置',
        scenesCustomTag: '自定义',
        scenesAligned: '已对齐',
        scenesChangesCount: (n) => `待变更 ${n} 项`,
        scenesPreviewBtn: '预览差异',
        scenesApplyBtn: '应用切换',
        scenesDeleteBtn: '删除',
        scenesPreviewHeader: (name, p, m, s) => `Dry-Run 预览「${name}」：插件 ${p} · MCP ${m} · 技能 ${s}`,
        scenesConfirmApply: '确认切换（先快照）',
        opsLogsTitle: '日志异常雷达（低 Token 脱敏聚合）',
        opsLogsSub: '仅读取近窗口尾部日志并脱敏密钥与家目录路径，相同签名自动去重。',
        opsLogsScanBtn: '重新扫描',
        opsLogsEmpty: '所选时间窗口内未发现异常错误或警告信号。',
        opsLogsSummary: (files, size, err, warn, uniq) => `已扫描 ${files} 文件 (${size}) · 错误 ${err} · 警告 ${warn} · 去重 ${uniq} 类`,
        opsStorageTitle: 'DSH 存储热力与可逆回收',
        opsStorageSub: '默认跳过置顶快照与凭据/密钥备份文件；清理仅移入 guard-recycle 支持还原。',
        opsStorageDryRunBtn: 'Dry-Run 预估',
        opsStorageRecycleBtn: '移入回收站',
        opsStorageRestoreBtn: '一键还原',
        opsStorageRestoredTag: '已还原',
        opsStorageBatchesTitle: '回收站可逆批次',
        opsStorageAgeAll: '全部时间',
        opsStorageAge7: '7 天前',
        opsStorageAge30: '30 天前',
        opsSyncTitle: '按需双端配置比对与无损合并',
        opsSyncSub: '默认单端运行不打扰；仅按需检查 web <-> desktop 的模型、MCP 与权限区块并保留目标端独有条目。',
        opsSyncCompareBtn: '比对差异',
        opsSyncSwapBtn: '交换方向',
        opsSyncMergeBtn: '执行无损合并',
        opsSyncEmptyHint: '点击「比对差异」开始按需检查两端配置的指定区块。',
        opsSyncInSync: '所选区块当前已完全对齐。',
        boundaryOpsSummary: '维护边界说明：为什么全量崩溃现场抓取与运行时二进制升级不在此运行？',
        boundaryOpsP1: '清理操作严格限定在 DSH Home 标准数据分区，所有文件仅移动至 guard-recycle 并自动跳过凭据与置顶快照，绝不触发不可逆删除或触及 node_modules。',
        boundaryOpsP2: '日志雷达固定只读取文件末尾 256 KB 并实时脱敏；跨进程强制重启或 Windows 注册表/系统级深度维护仍由独立原生桌面端负责。',
        overviewPhase3Title: '模型路由与安全基线速览',
        overviewRoutingLine: (prov, act, tot, orph) => `提供商 ${prov} · 活跃模型 ${act}/${tot} · 闲置凭据 ${orph}`,
        overviewBaselineLine: (postureLabel, high, warn) => `安全态势：${postureLabel} · 高危 ${high} · 警告 ${warn}`,
        quickGoModels: '模型路由与凭据',
        quickGoOps: '基线与蓝图迁移',
        routingHealthOk: '健康',
        routingHealthWarn: '告警',
        routingHealthError: '异常',
        routingTuneBtn: '路由微调',
        routingCloseTuneBtn: '收起微调',
        routingModelsBtn: '模型列表',
        routingHideModelsBtn: '收起模型',
        routingSaveTuneBtn: '保存微调',
        routingReasoningLabel: '思考深度 (reasoning)',
        routingCacheLabel: '提示词缓存 (cacheRetention)',
        routingDefaultOption: '(沿用模型默认)',
        routingModelsEmpty: '未显式声明模型列表（沿用内置目录）。',
        routingOrphanTag: '未引用',
        routingOrphanHint: (n) => `检测到 ${n} 个当前未在配置中使用的凭据键（仅键名提醒）`,
        opsBaselineTitle: '宿主安全基线体检',
        opsBaselineSub: '只读审计权限预设、开发者开关、外连桥接与凭据文件形态（绝不读取密钥内容）。',
        opsBaselineRescanBtn: '重新审计',
        opsBaselinePassToggle: (n) => `查看 ${n} 项通过与信息项`,
        opsBlueprintTitle: '脱敏环境蓝图 (Sanitized Blueprint)',
        opsBlueprintSub: '一键导出零密钥、零本机路径的纯结构化环境配方，或引导预检与事务导入。',
        opsBlueprintExportBtn: '下载 JSON',
        opsBlueprintCopyBtn: '复制 JSON',
        opsBlueprintSaveBtn: '保存到本机蓝图库',
        opsBlueprintImportToggle: '导入蓝图',
        opsBlueprintCloseImport: '收起导入',
        opsBlueprintPastePlaceholder: '粘贴脱敏环境蓝图 JSON（或点击下方选择文件）…',
        opsBlueprintOverwrite: '覆盖同名现有条目',
        opsBlueprintPreviewBtn: '预检差异',
        opsBlueprintApplyBtn: '确认导入（先快照）',
        opsBlueprintFileBtn: '选择 JSON 文件',
        postureHardened: '严格受控',
        postureBalanced: '均衡稳健',
        posturePermissive: '偏宽松',
        postureReviewNeeded: '建议核查',
        sevHigh: '高危',
        sevWarn: '警告',
        sevInfo: '提示',
        sevPass: '通过',
        catPermissions: '权限',
        catDeveloper: '开发者',
        catNetwork: '网络',
        catCredentials: '凭据',
        secProviders: '模型路由',
        secMcp: 'MCP 工具',
        secPermissions: '权限预设',
        secSkills: '技能开关',
        safetySafe: '安全可清',
        safetyCaution: '谨慎清理',
        safetyProtected: '永久保护',
        filesUnit: (n) => `${n} 文件`,
        loadFailedTitle: '暂时未能连上伴生后端服务',
        loadFailedHint: (err) => `当前服务接口未就绪或已被拦截（${err}），请确认 DSH 宿主运行正常后点击重试。`,
        mcpProbeDone: (a, u) => `MCP 探测完成：启用 ${a} 台 · 异常 ${u} 台`,
        sceneAppliedToast: (id) => `已切换场景 ${id}（建议重启 DSH 生效）`,
        sceneSavedToast: (name) => `已保存自定义场景「${name}」`,
        sceneDeletedToast: (id) => `已删除自定义场景 ${id}`,
        bpDownloadedToast: (t) => `已下载 ${t === 'desktop' ? '桌面端' : 'Web 端'} 脱敏环境蓝图 JSON`,
        bpCopiedToast: (t) => `已复制 ${t === 'desktop' ? '桌面端' : 'Web 端'} 脱敏环境蓝图到剪贴板`,
        bpCopiedFallbackToast: (t) => `当前环境限制剪贴板写入，已将 ${t === 'desktop' ? '桌面端' : 'Web 端'} 蓝图填入下方文本框方便复制`,
        bpSavedToast: (n, sha) => `已保存脱敏蓝图（${n} 个提供商，校验 ${sha}）`,
        bpPreviewFailedToast: '蓝图格式或安全校验未通过',
        bpImportFailedToast: '蓝图导入失败',
        bpPreHeader: (targetLabel, total) => `预检完成（目标：${targetLabel}）· 预计变更 ${total} 项`,
        bpPreDetail: (pAdd, pUpd, mAdd, mUpd, permChanged, skUpd) =>
          `模型提供商：新增 ${pAdd} / 更新 ${pUpd} ｜ MCP 工具：新增 ${mAdd} / 更新 ${mUpd} ｜ 权限预设：${permChanged ? '将更新' : '不变'} ｜ 技能开关：更新 ${skUpd}`,
        bpPreMissingDeps: (list) => `需手工补充安装的第三方包：${list}`,
        bpPreMissingCreds: (list) => `需在「模型」页签补全的凭据键：${list}`,
        syncDoneToast: (src, dst, n) => `已从 ${src} 同步 ${n} 项配置到 ${dst}`,
        snapCreatedToast: (id) => `已创建快照 ${id}`,
        snapPinnedToast: (pinned) => (pinned ? '已置顶保护此快照' : '已取消快照置顶'),
        snapRestoredToast: (cnt, pre) => `已恢复 ${cnt} 个配置文件（恢复前已自动备份 ${pre}）`,
        skillModelToast: (name) => `已更新「${name}」的模型可见性`,
        skillCmdToast: (name) => `已更新「${name}」的命令可见性`,
        keyWrittenToast: (k) => `已将 ${k} 单向写入 .credentials.yaml（绝不回显）`,
        mcpTimeoutToast: (name, ms) => `已将 ${name} 超时设为 ${ms}ms（已自动备份）`,
        repairDoneToast: (prof, rep, unres) => `${prof} 断链处理完成：修复 ${rep}，未解析 ${unres}`,
        storageDryRunSummary: (cnt, size, skipped) =>
          `预检结果：预计移入回收站 ${cnt} 个文件（${size}），已跳过敏感凭据 ${skipped} 项`,
        diffSectionSummary: (s, tCnt, d) => `${s} -> ${tCnt} · 差异 ${d}`,
        snapManualReason: (prof) => `${prof} 手动备份`,
        snapQuickReason: (prof) => `${prof} 总览快捷备份`,
        snapPinDefaultLabel: '基线置顶',
        overviewContractLine: (plans, tickets) => `协同契约：待审变更单 ${plans} · 未结带外工单 ${tickets}`,
        opsContractTitle: '开放治理协同与带外工单 (Governance Contract)',
        opsContractSub: '面向主代理与原生桌面端的标准接口：同步 guard-state/health-summary.json 态势投影、审批 L1/L2 变更单，以及升级带外重型工单。',
        opsContractSyncBtn: '同步态势投影',
        opsContractSummaryLine: (ts) => (ts ? `最近投影：${ts}` : '态势投影将在读取或变更后自动同步。'),
        opsContractPlansTitle: 'L1 / L2 变更单审批队列',
        opsContractNewPlanBtn: '发起变更单',
        opsContractClosePlanBtn: '收起发起',
        opsContractPlansEmpty: '暂无待审或近期变更单。',
        opsContractPlanCreateBtn: '生成待审变更单 (Dry-Run)',
        opsContractPlanApproveBtn: '批准并执行',
        opsContractPlanCancelBtn: '取消',
        opsContractReasonPlaceholder: '变更原因或备注（可选）…',
        opsContractRollbackTag: (id) => `回滚锚点 ${id}`,
        opsContractTicketsTitle: '带外重型动作工单',
        opsContractNewTicketBtn: '新建工单',
        opsContractCloseTicketBtn: '收起工单',
        opsContractTicketsEmpty: '暂无带外升级工单。',
        opsContractSuggestHeader: '智能体检建议升级工单',
        opsContractOneClickTicketBtn: '转成工单',
        opsContractTicketTitlePlaceholder: '工单标题（严禁含密钥，如：清理被锁定的扩展目录）',
        opsContractTicketDetailPlaceholder: '补充说明或建议处置步骤（可选）…',
        opsContractTicketCreateBtn: '提交带外工单',
        opsContractTicketAckBtn: '已确认',
        opsContractTicketResolveBtn: '标记已解决',
        opsContractTicketDismissBtn: '忽略',
        opsContractHandoverBtn: '交由桌面端处理',
        contractSummarySyncedToast: (plans, tickets) => `已更新态势投影 health-summary.json（待审变更 ${plans} · 未结工单 ${tickets}）`,
        contractPlanCreatedToast: (id) => `已生成待审变更单 ${id}（尚未改写配置）`,
        contractPlanApprovedToast: (id, snap) => `已批准并执行变更单 ${id}${snap ? `（回滚快照 ${snap}）` : ''}`,
        contractPlanCancelledToast: (id) => `已取消变更单 ${id}`,
        contractTicketCreatedToast: (id, dedup) => (dedup ? `已复用未结工单 ${id}` : `已创建带外工单 ${id}`),
        contractTicketUpdatedToast: (id, st) => `已更新工单 ${id} 状态 -> ${st}`,
      },
      en: {
        brand: 'DSH Companion',
        subtitle: 'Control · Routing · Baseline · Contract',
        guideDesc: 'Auto-detects active host (Desktop / Web): symlink repair, plugin & MCP toggles/probe, keyless routing matrix, security baseline & sanitized blueprint migration, context governance, and snapshots.',
        versionPill: `v${VERSION}`,
        refresh: 'Refresh',
        refreshing: 'Syncing',
        langSwitch: '中文',
        healthy: 'Healthy',
        unhealthy: (n) => `${n} alert`,
        loading: 'Loading active profile, context load, MCP/providers, and snapshots…',
        retry: 'Retry',
        checkedAt: (t) => `Synced ${t}`,
        openDesktopBtn: 'Open Desktop',
        launchingBtn: 'Launching…',
        tabOverview: 'Overview',
        tabPlugins: 'Ext',
        tabContext: 'Context',
        tabCreds: 'Models',
        tabOps: 'Ops',
        tabSnapshots: 'Snaps',
        kpiHealth: 'Health',
        kpiHealthOk: 'Synced',
        kpiHealthWarn: (n) => `${n} alert`,
        kpiExt: 'Plugins / MCP',
        kpiCreds: 'Keys / Providers',
        kpiSnaps: 'Snapshots',
        secProfiles: 'Active Runtime Profile',
        webTrack: 'Web',
        desktopTrack: 'Desktop',
        present: 'Ready',
        absent: 'Absent',
        depsLabel: 'Deps',
        thirdPartyLabel: '3rd-party',
        mcpLabel: 'MCP',
        disabledLabel: 'Disabled',
        brokenLabel: 'Broken Links',
        repairLinksBtn: 'Repair Broken Links',
        repairingBtn: 'Repairing…',
        allHealthyTitle: 'Active profile is healthy with no broken links',
        allHealthySub: 'Dependencies, MCP entries, and Cordis patches look clean. Switch tabs above to manage extensions, context/Skills, blind-write credentials, or snapshots.',
        quickSnapWeb: 'Backup Config',
        quickGoPlugins: 'Manage Extensions',
        quickGoContext: 'Context & Skills',
        contextCardTitle: 'Startup Context Footprint',
        contextTokens: (n) => `~${n} tokens baseline`,
        contextLevelLight: 'Light',
        contextLevelModerate: 'Moderate',
        contextLevelHeavy: 'Heavy',
        contextStatsLine: (plug, mcp, sk) => `${plug} 3rd-party · ${mcp} MCP · ${sk} model-visible skills`,
        contextPromptsTitle: 'Permanent Prompt & Config Sizes',
        contextSkillsTitle: 'Skills Visibility Governance',
        contextSkillSearch: 'Filter skill name, source, or summary…',
        contextSkillsEmpty: 'No matching skills found.',
        skillReadOnly: 'Plugin (RO)',
        skillModelVis: 'Model',
        skillCmdVis: 'Command',
        promptsBytes: (b, tk) => `${b} B · ~${tk} tok`,
        warningsTitle: 'Diagnostics',
        searchPlaceholder: 'Filter package name, loader ID, or MCP server…',
        mcpSectionTitle: 'MCP Servers & Local Probe',
        mcpEmpty: 'No MCP entries configured in this profile.',
        mcpProbeBtn: 'Probe Local MCPs',
        mcpProbingBtn: 'Probing…',
        mcpTimeoutBtn: 'Timeout',
        mcpTimeoutSave: 'Save ms',
        mcpTimeoutHint: 'Tool call timeout in ms (5000 - 600000)',
        pluginsSectionTitle: 'Installed Plugins',
        pluginsEmpty: 'No matching plugins.',
        badgeCore: 'Core',
        badgeSelf: 'Self',
        badgeEnabled: 'On',
        badgeDisabled: 'Off',
        badgeAllCount: (shown, total) => `${shown} / ${total}`,
        boundaryPluginsSummary: 'Capability boundary: why fresh package install & force process control live outside this plugin',
        boundaryPluginsP1: 'This plugin shares the live DSH Node process: mutating node_modules via npm install at runtime can lock or tear active modules, and companion plugins intentionally lack remote binary execution and host watchdog rights.',
        boundaryPluginsP2: 'Safe plugin & MCP toggling, local loopback/stdio MCP probing, timeout tuning, and symlink repair work right here; full package install/uninstall and process supervision belong to the native desktop supervisor.',
        boundaryCredsSummary: 'Security boundary: why plaintext key readback & Windows DPAPI vault live outside this plugin',
        boundaryCredsP1: 'By security policy, Web UI plugins must never reverse-read and display plaintext secrets. This tab enforces strict one-way blind-write directly into .credentials.yaml refs: while showing only key presence.',
        boundaryCredsP2: 'Hardware-backed Windows DPAPI encryption vaults and CC Switch cross-tool migrations rely on native Windows security APIs unavailable inside a cross-platform DSH plugin.',
        boundarySnapsSummary: 'Runtime boundary: why snapshots restore YAML/JSON configs rather than full node_modules bundles',
        boundarySnapsP1: 'Within the running DSH process, this tab safely computes live SHA256 diffs, creates/pins snapshots, and performs whitelist rollback of cordis.patch.yml, cordis.yml, package.json, and settings.yaml (excluding secrets).',
        boundarySnapsP2: 'Full extension bundle ZIP replacement and out-of-band crash recovery require shutting down or restarting the DSH process from an external native binary.',
        desktopWinLink: `Download Windows Desktop v${DESKTOP_VERSION} ↗`,
        desktopReleaseLink: 'GitHub Releases ↗',
        desktopNonWinNote: 'Note: The native desktop shell is Windows-only; toggling, context governance, blind-write credentials, and config rollback work natively on this OS.',
        providersTitle: 'Model Providers (llm-pi-ai)',
        providersEmpty: 'No llm-pi-ai provider entries found in cordis.patch.yml.',
        modelsUnit: 'models',
        keyReady: 'Key Ready',
        keyMissing: 'Missing Key',
        setKeyBtn: 'Set Key',
        updateKeyBtn: 'Update Key',
        cancelBtn: 'Cancel',
        closeBtn: 'Close',
        dismissBtn: 'Dismiss',
        keyPlaceholder: 'Paste API key (one-way write; cleared & never echoed)',
        writeKeyBtn: 'Save Key',
        writingKeyBtn: 'Saving…',
        addKeyToggle: '+ Add custom env ref key',
        presetSelectPlaceholder: 'Common platform presets (auto-fill env key)…',
        envNameLabel: 'Env Var Name (e.g. DEEPSEEK_API_KEY)',
        credsAuditTitle: '.credentials.yaml Key Presence Audit',
        credsAuditSub: 'Verifies key readiness and protected OAuth flags without reading secret values.',
        credProtected: 'Protected OAuth',
        credPresent: 'Configured',
        credEnvOnly: 'Env Only',
        credsEmpty: 'No .credentials.yaml entries found yet.',
        snapCreateTargetBtn: '+ Create Snapshot',
        snapCreating: 'Backing up…',
        snapSourcePlugin: 'Plugin',
        snapSourceDesktop: 'Desktop',
        snapSame: 'Matches Disk',
        snapDiff: (n) => `${n} modified`,
        snapFilesToggle: (n) => `Inspect ${n} file diff(s)`,
        snapRestoreBtn: 'Restore Config Files',
        snapRestoring: 'Restoring…',
        snapPinBtn: '📌 Pin',
        snapUnpinBtn: 'Unpin',
        snapPinnedBadge: 'Pinned',
        snapNoFiles: 'No comparable config files in this snapshot',
        snapDesktopOnlyTip: 'Desktop binary archives require the native desktop app',
        auditSectionSummary: (n) => `Mutation Audit Log (latest ${n} redacted events)`,
        auditEmpty: 'No mutation events logged yet.',
        fileSame: 'Same',
        fileModified: 'Changed on disk',
        fileMissing: 'Deleted on disk',
        fileUnknown: 'Recorded',
        snapshotsEmpty: 'No configuration snapshots yet',
        snapshotsEmptyDesc: 'Create a manual backup above or toggle an extension to automatically preserve a snapshot.',
        footerNote: `@gluztm/dsh-guard v${VERSION}`,
        footerHome: 'GitHub',
        scenesTitle: 'Work Scenes (Loadout)',
        scenesSub: 'Core & guard extensions remain protected; Dry-Run preview + auto-snapshot before switch.',
        scenesSaveCurrent: '+ Save Current State',
        scenesSaveBtn: 'Save Scene',
        scenesIdPlaceholder: 'Scene ID (e.g. focus-dev)',
        scenesNamePlaceholder: 'Display name (e.g. Focus Dev)',
        scenesBuiltinTag: 'Built-in',
        scenesCustomTag: 'Custom',
        scenesAligned: 'Aligned',
        scenesChangesCount: (n) => `${n} changes`,
        scenesPreviewBtn: 'Preview',
        scenesApplyBtn: 'Apply',
        scenesDeleteBtn: 'Delete',
        scenesPreviewHeader: (name, p, m, s) => `Dry-Run "${name}": ${p} plugins · ${m} MCP · ${s} skills`,
        scenesConfirmApply: 'Confirm Switch (Snapshot First)',
        opsLogsTitle: 'Log Anomaly Radar (Low-Token)',
        opsLogsSub: 'Bounded tail reader with strict secret & home-path redaction and signature grouping.',
        opsLogsScanBtn: 'Rescan',
        opsLogsEmpty: 'No errors or warnings detected in selected window.',
        opsLogsSummary: (files, size, err, warn, uniq) => `Scanned ${files} files (${size}) · Errors ${err} · Warns ${warn} · Groups ${uniq}`,
        opsStorageTitle: 'DSH Storage Heatmap & Recycle',
        opsStorageSub: 'Skips pinned snapshots and all credential/key backups; moves files reversibly to guard-recycle.',
        opsStorageDryRunBtn: 'Dry-Run Plan',
        opsStorageRecycleBtn: 'Move to Recycle',
        opsStorageRestoreBtn: 'Restore',
        opsStorageRestoredTag: 'Restored',
        opsStorageBatchesTitle: 'Reversible Recycle Batches',
        opsStorageAgeAll: 'All Ages',
        opsStorageAge7: 'Older than 7d',
        opsStorageAge30: 'Older than 30d',
        opsSyncTitle: 'On-Demand Profile Diff & Lossless Merge',
        opsSyncSub: 'Single-track by default; inspect and merge providers, MCP, and permissions while keeping target-only entries.',
        opsSyncCompareBtn: 'Compare Diff',
        opsSyncSwapBtn: 'Swap',
        opsSyncMergeBtn: 'Merge Selected',
        opsSyncEmptyHint: 'Click "Compare Diff" to inspect differences between web and desktop on demand.',
        opsSyncInSync: 'Selected sections are currently in sync.',
        boundaryOpsSummary: 'Ops boundary: reversible cleanup & bounded log triage vs native host control',
        boundaryOpsP1: 'Cleanup strictly targets safe DSH Home buckets using reversible moves into guard-recycle while bypassing credential/secret backups and pinned snapshots.',
        boundaryOpsP2: 'Log radar reads capped tail slices with secret redaction; out-of-band binary upgrades and crash supervisor tools live in the native desktop app.',
        overviewPhase3Title: 'Model Routing & Security Baseline',
        overviewRoutingLine: (prov, act, tot, orph) => `${prov} providers · ${act}/${tot} active models · ${orph} unused keys`,
        overviewBaselineLine: (postureLabel, high, warn) => `Posture: ${postureLabel} · High ${high} · Warn ${warn}`,
        quickGoModels: 'Routing & Creds',
        quickGoOps: 'Baseline & Blueprint',
        routingHealthOk: 'Healthy',
        routingHealthWarn: 'Warn',
        routingHealthError: 'Error',
        routingTuneBtn: 'Tune',
        routingCloseTuneBtn: 'Close Tuning',
        routingModelsBtn: 'Models',
        routingHideModelsBtn: 'Hide Models',
        routingSaveTuneBtn: 'Save Tuning',
        routingReasoningLabel: 'Reasoning Level',
        routingCacheLabel: 'Cache Retention',
        routingDefaultOption: '(default / unset)',
        routingModelsEmpty: 'Uses built-in catalog models (no explicit list).',
        routingOrphanTag: 'Unused',
        routingOrphanHint: (n) => `${n} unused credential key(s) found (key names only)`,
        opsBaselineTitle: 'Host Security Baseline Audit',
        opsBaselineSub: 'Read-only audit of permission presets, developer flags, network bridges, and credential posture.',
        opsBaselineRescanBtn: 'Re-audit',
        opsBaselinePassToggle: (n) => `Inspect ${n} pass/info item(s)`,
        opsBlueprintTitle: 'Sanitized Environment Blueprint',
        opsBlueprintSub: 'Export a zero-secret, zero-path recipe JSON or run guided Dry-Run & transactional import.',
        opsBlueprintExportBtn: 'Download JSON',
        opsBlueprintCopyBtn: 'Copy JSON',
        opsBlueprintSaveBtn: 'Save to Local Library',
        opsBlueprintImportToggle: 'Import Blueprint',
        opsBlueprintCloseImport: 'Close Import',
        opsBlueprintPastePlaceholder: 'Paste sanitized blueprint JSON (or pick a .json file below)…',
        opsBlueprintOverwrite: 'Overwrite existing entries',
        opsBlueprintPreviewBtn: 'Preview Changes',
        opsBlueprintApplyBtn: 'Confirm Import (Snapshot First)',
        opsBlueprintFileBtn: 'Choose JSON File',
        postureHardened: 'Hardened',
        postureBalanced: 'Balanced',
        posturePermissive: 'Permissive',
        postureReviewNeeded: 'Review Needed',
        sevHigh: 'HIGH',
        sevWarn: 'WARN',
        sevInfo: 'INFO',
        sevPass: 'PASS',
        catPermissions: 'Permissions',
        catDeveloper: 'Developer',
        catNetwork: 'Network',
        catCredentials: 'Credentials',
        secProviders: 'Providers',
        secMcp: 'MCP Servers',
        secPermissions: 'Permissions',
        secSkills: 'Skills',
        safetySafe: 'Safe',
        safetyCaution: 'Caution',
        safetyProtected: 'Protected',
        filesUnit: (n) => `${n} files`,
        loadFailedTitle: 'Companion backend is currently unavailable',
        loadFailedHint: (err) => `Unable to reach the companion API (${err}). Make sure the DSH host is running and retry.`,
        mcpProbeDone: (a, u) => `MCP probe complete: ${a} active · ${u} unhealthy`,
        sceneAppliedToast: (id) => `Applied scene "${id}" (restart DSH to take effect)`,
        sceneSavedToast: (name) => `Saved custom scene "${name}"`,
        sceneDeletedToast: (id) => `Deleted custom scene "${id}"`,
        bpDownloadedToast: (t) => `Downloaded sanitized ${t} blueprint JSON`,
        bpCopiedToast: (t) => `Copied sanitized ${t} blueprint JSON to clipboard`,
        bpCopiedFallbackToast: (t) => `Clipboard unavailable; loaded ${t} blueprint JSON into the import box below`,
        bpSavedToast: (n, sha) => `Saved sanitized blueprint (${n} providers, SHA ${sha})`,
        bpPreviewFailedToast: 'Blueprint preview failed',
        bpImportFailedToast: 'Blueprint import failed',
        bpPreHeader: (targetLabel, total) => `Dry-Run (${targetLabel}) · ${total} planned change(s)`,
        bpPreDetail: (pAdd, pUpd, mAdd, mUpd, permChanged, skUpd) =>
          `Providers: +${pAdd} / update ${pUpd} | MCP: +${mAdd} / update ${mUpd} | Permissions: ${permChanged ? 'will update' : 'unchanged'} | Skills: update ${skUpd}`,
        bpPreMissingDeps: (list) => `Packages to install manually: ${list}`,
        bpPreMissingCreds: (list) => `Credential keys to set in Models tab: ${list}`,
        syncDoneToast: (src, dst, n) => `Synced ${n} section item(s) from ${src} to ${dst}`,
        snapCreatedToast: (id) => `Created snapshot ${id}`,
        snapPinnedToast: (pinned) => (pinned ? 'Snapshot pinned' : 'Snapshot unpinned'),
        snapRestoredToast: (cnt, pre) => `Restored ${cnt} config file(s) (auto-backup ${pre})`,
        skillModelToast: (name) => `Updated model visibility for ${name}`,
        skillCmdToast: (name) => `Updated command visibility for ${name}`,
        keyWrittenToast: (k) => `Saved ${k} one-way into .credentials.yaml (never echoed)`,
        mcpTimeoutToast: (name, ms) => `Updated ${name} timeout to ${ms}ms (auto-snapshot saved)`,
        repairDoneToast: (prof, rep, unres) => `${prof} link repair complete: ${rep} fixed, ${unres} unresolved`,
        storageDryRunSummary: (cnt, size, skipped) =>
          `Dry-Run: ${cnt} file(s) (${size}) ready to recycle · skipped ${skipped} sensitive backup(s)`,
        diffSectionSummary: (s, tCnt, d) => `${s} -> ${tCnt} · ${d} diff`,
        snapManualReason: (prof) => `${prof} manual backup`,
        snapQuickReason: (prof) => `${prof} quick backup`,
        snapPinDefaultLabel: 'Pinned baseline',
        overviewContractLine: (plans, tickets) => `Contract: ${plans} pending plan(s) · ${tickets} open ticket(s)`,
        opsContractTitle: 'Governance Contract & Escalation Tickets',
        opsContractSub: 'Standardized interface for coordinator agents & the native desktop app: sync health-summary.json, approve L1/L2 change plans, and escalate out-of-band tickets.',
        opsContractSyncBtn: 'Sync Health Summary',
        opsContractSummaryLine: (ts) => (ts ? `Last synced: ${ts}` : 'Summary projection auto-syncs on load and mutations.'),
        opsContractPlansTitle: 'L1 / L2 Change Plans',
        opsContractNewPlanBtn: 'New Change Plan',
        opsContractClosePlanBtn: 'Close Form',
        opsContractPlansEmpty: 'No pending or recent change plans.',
        opsContractPlanCreateBtn: 'Create Pending Plan (Dry-Run)',
        opsContractPlanApproveBtn: 'Approve & Execute',
        opsContractPlanCancelBtn: 'Cancel',
        opsContractReasonPlaceholder: 'Optional reason or note…',
        opsContractRollbackTag: (id) => `Rollback ${id}`,
        opsContractTicketsTitle: 'Out-of-Band Escalation Tickets',
        opsContractNewTicketBtn: 'New Ticket',
        opsContractCloseTicketBtn: 'Close Form',
        opsContractTicketsEmpty: 'No escalation tickets yet.',
        opsContractSuggestHeader: 'Suggested Out-of-Band Tickets',
        opsContractOneClickTicketBtn: 'Create Ticket',
        opsContractTicketTitlePlaceholder: 'Ticket title (zero secrets, e.g. Unlock busy folder)',
        opsContractTicketDetailPlaceholder: 'Optional detail or suggested action…',
        opsContractTicketCreateBtn: 'Submit Ticket',
        opsContractTicketAckBtn: 'Acknowledge',
        opsContractTicketResolveBtn: 'Mark Resolved',
        opsContractTicketDismissBtn: 'Dismiss',
        opsContractHandoverBtn: 'Open Desktop App',
        contractSummarySyncedToast: (plans, tickets) => `Updated health-summary.json (${plans} pending plans · ${tickets} open tickets)`,
        contractPlanCreatedToast: (id) => `Created pending change plan ${id} (no disk write yet)`,
        contractPlanApprovedToast: (id, snap) => `Approved & executed ${id}${snap ? ` (rollback ${snap})` : ''}`,
        contractPlanCancelledToast: (id) => `Cancelled change plan ${id}`,
        contractTicketCreatedToast: (id, dedup) => (dedup ? `Reused open ticket ${id}` : `Created escalation ticket ${id}`),
        contractTicketUpdatedToast: (id, st) => `Updated ticket ${id} -> ${st}`,
      },
    }

    function translateErrorMessage(raw, lang) {
      const msg = String(raw || '').trim()
      if (!msg) return ''
      const isEn = lang === 'en'
      if (msg === 'not_found' || msg === 'HTTP 404') {
        return isEn ? 'Companion endpoint not found (404)' : '未找到守护伴生后端接口（404）'
      }
      if (msg === 'unauthorized' || msg === 'HTTP 401') {
        return isEn ? 'Host session unauthorized (401) — refresh the DSH window' : '当前会话未通过宿主页鉴权（401），请刷新 DSH 窗口'
      }
      if (msg === 'forbidden' || msg === 'HTTP 403') {
        return isEn ? 'Host origin forbidden (403)' : '宿主拦截了本次请求来源（403）'
      }
      if (msg === 'invalid_json' || msg === 'invalid_json_object') {
        return isEn ? 'Input is not a valid JSON object' : '输入内容不是合法的 JSON 对象格式'
      }
      if (isEn) {
        const lastModelMatch = msg.match(/^提供商\s+(\S+)\s+至少需保留\s+1\s+个启用模型，无法停用最后一个活跃模型\s+(.+)$/)
        if (lastModelMatch) {
          return `Provider "${lastModelMatch[1]}" requires at least 1 active model; cannot disable the sole active model "${lastModelMatch[2]}".`
        }
        const secretBpMatch = msg.match(/^拒绝导入未脱敏蓝图:\s*(.+)$/)
        if (secretBpMatch) {
          const detail = secretBpMatch[1]
            .replace(/^蓝图包含敏感字段\s*/, 'Blueprint contains sensitive field ')
            .replace(/^蓝图内容命中敏感凭据模式\s*/, 'Blueprint matches secret pattern ')
          return `Rejected unsanitized blueprint: ${detail}`
        }
        const kindBpMatch = msg.match(/^无效的蓝图类型\s+kind=(.+)$/)
        if (kindBpMatch) {
          return `Invalid blueprint kind=${kindBpMatch[1]} (expected dsh-guard-sanitized-blueprint)`
        }
        if (/^变更单\s+\S+\s+当前状态为\s+/.test(msg)) {
          return msg.replace(/^变更单\s+(\S+)\s+当前状态为\s+(\S+)，无法重复审批执行$/, 'Change plan $1 is already "$2" and cannot be executed again.')
        }
        if (/^工单标题不能为空$/.test(msg)) return 'Ticket title cannot be empty.'
        if (/^未找到变更单\s+/.test(msg)) return msg.replace(/^未找到变更单\s+/, 'Change plan not found: ')
        if (/^未找到工单\s+/.test(msg)) return msg.replace(/^未找到工单\s+/, 'Ticket not found: ')
      }
      return msg
    }

    function translateIssueText(raw, lang) {
      const msg = String(raw || '').trim()
      if (lang !== 'en' || !msg) return msg
      if (/^配置中引用的凭据键缺失:\s*(.+)$/.test(msg)) {
        return msg.replace(/^配置中引用的凭据键缺失:\s*/, 'Missing credential key referenced in config: ')
      }
      if (/^(.+) 存在 (\d+) 处断裂符号链接/.test(msg)) {
        return msg.replace(/^(.+?) 存在 (\d+) 处断裂符号链接.*$/, '$1 has $2 broken module symlink(s)')
      }
      if (/^缺少包\s*/.test(msg)) {
        return msg.replace(/^缺少包\s*/, 'Missing package(s): ')
      }
      return msg
    }

    function translateContextRec(raw, lang) {
      const msg = String(raw || '').trim()
      if (lang !== 'en' || !msg) return msg
      const mcpMatch = msg.match(/^当前已启用\s+(\d+)\s+台 MCP 服务/)
      if (mcpMatch) return `${mcpMatch[1]} MCP server(s) enabled; disabling low-frequency servers reduces per-turn tool schema tokens.`
      const skMatch = msg.match(/^共有\s+(\d+)\s+个技能对模型可见/)
      if (skMatch) return `${skMatch[1]} skill(s) are currently model-visible; switch low-frequency user skills to manual / slash-command only.`
      const kbMatch = msg.match(/^全局常驻注入文件合计\s+(\d+)\s+KB/)
      if (kbMatch) return `Always-injected prompt files total ${kbMatch[1]} KB; trim prompt-inject.md or MEMORY.md to avoid context bloat.`
      const plMatch = msg.match(/^已启用\s+(\d+)\s+个第三方插件/)
      if (plMatch) return `${plMatch[1]} third-party plugins enabled; disable unused heavy extensions if startup feels slow.`
      if (/轻量健康区间/.test(msg)) return 'Always-injected prompts, MCP count, and skill visibility are within a healthy lightweight range.'
      return msg
    }

    function translatePromptLabel(label, lang) {
      const s = String(label || '')
      if (lang !== 'en') return s
      if (s === 'prompt-inject.md (全局注入)') return 'prompt-inject.md (Global Inject)'
      if (s === 'MEMORY.md (全局长期记忆)') return 'MEMORY.md (Long-Term Memory)'
      return s.replace(/\((\d+)\s*个\)/, '($1 files)')
    }

    function translateSkillSource(label, lang) {
      const s = String(label || '')
      if (lang !== 'en') return s
      return s
        .replace(/^插件\s*·\s*/, 'Plugin · ')
        .replace(/^用户输入\s*\(/, 'User (')
        .replace(/^全局\s*\(/, 'Global (')
    }

    function translateDiffSummary(text, lang) {
      const s = String(text || '')
      if (lang !== 'en' || !s) return s
      return s
        .replace(/^\[已禁用\]\s*/, '[disabled] ')
        .replace('权限策略配置', 'Permission policy')
        .replace(/\((\d+)\s*行\)/, '($1 lines)')
    }

    function translatePinLabel(label, lang) {
      const s = String(label || '').trim()
      if (lang !== 'en') return s
      if (s === '基线置顶') return 'Pinned baseline'
      return s
    }

    function translateSnapshotReason(reason, lang) {
      const s = String(reason || '').trim()
      if (lang !== 'en' || !s) return s
      return s
        .replace(/^(web|desktop)\s+手动备份$/, '$1 manual backup')
        .replace(/^(web|desktop)\s+总览快捷备份$/, '$1 quick backup')
        .replace(/^微调\s+(\S+)\s+路由参数前自动快照$/, 'Auto-snapshot before tuning $1 route')
        .replace(/^切换模型\s+(\S+)\s+前自动快照$/, 'Auto-snapshot before toggling model $1')
        .replace(/^切换场景「(.+?)」\([^)]+\)\s*前自动快照$/, 'Auto-snapshot before switching scene "$1"')
        .replace(/^导入脱敏蓝图前自动快照$/, 'Auto-snapshot before importing blueprint')
    }

    function translateContractOp(op, lang) {
      const ZH = {
        'scene-apply': '应用工作场景',
        'toggle-entry': '插件 / MCP 开关',
        'mcp-timeout': 'MCP 超时调整',
        'routing-toggle-model': '模型启停',
        'routing-tune': '路由参数微调',
        'snapshot-restore': '快照还原',
        'storage-recycle': '存储可逆回收',
        'repair-links': '修复断链',
      }
      const EN = {
        'scene-apply': 'Apply Scene',
        'toggle-entry': 'Toggle Plugin/MCP',
        'mcp-timeout': 'Tune MCP Timeout',
        'routing-toggle-model': 'Toggle Model',
        'routing-tune': 'Tune Route',
        'snapshot-restore': 'Restore Snapshot',
        'storage-recycle': 'Recycle Storage',
        'repair-links': 'Repair Symlinks',
      }
      return (lang === 'en' ? EN : ZH)[op] || op
    }

    function translateContractPlanStatus(st, lang) {
      const ZH = { pending: '待审批', executed: '已执行', cancelled: '已取消', expired: '已过期', failed: '失败' }
      const EN = { pending: 'Pending', executed: 'Executed', cancelled: 'Cancelled', expired: 'Expired', failed: 'Failed' }
      return (lang === 'en' ? EN : ZH)[st] || st
    }

    function translateTicketCategory(cat, lang) {
      const ZH = {
        'process-unlock': '解锁占用进程',
        'cold-package-op': '冷安装 / 卸载包',
        'vault-dpapi': 'DPAPI 凭据保险箱',
        'runtime-upgrade': '运行时升级',
        'host-restart': '重启宿主生效',
      }
      const EN = {
        'process-unlock': 'Unlock Busy Process',
        'cold-package-op': 'Cold Package Install',
        'vault-dpapi': 'DPAPI Credential Vault',
        'runtime-upgrade': 'Runtime Upgrade',
        'host-restart': 'Host Restart',
      }
      return (lang === 'en' ? EN : ZH)[cat] || cat
    }

    function translateTicketStatus(st, lang) {
      const ZH = { open: '待处理', acknowledged: '已确认', resolved: '已解决', dismissed: '已忽略' }
      const EN = { open: 'Open', acknowledged: 'Acknowledged', resolved: 'Resolved', dismissed: 'Dismissed' }
      return (lang === 'en' ? EN : ZH)[st] || st
    }

    function translateTicketPriority(pri, lang) {
      const ZH = { high: '高', normal: '普通', low: '低' }
      const EN = { high: 'High', normal: 'Normal', low: 'Low' }
      return (lang === 'en' ? EN : ZH)[pri] || pri
    }

    function translatePosture(posture, t) {
      if (posture === 'hardened') return t.postureHardened
      if (posture === 'permissive') return t.posturePermissive
      if (posture === 'review-needed') return t.postureReviewNeeded
      return t.postureBalanced
    }

    function translateSeverity(sev, t) {
      const s = String(sev || '').toLowerCase()
      if (s === 'error') return t.routingHealthError
      if (s === 'high') return t.sevHigh
      if (s === 'warn') return t.sevWarn
      if (s === 'pass') return t.sevPass
      return t.sevInfo
    }

    function translateCategory(cat, t) {
      const c = String(cat || '').toLowerCase()
      if (c === 'permissions') return t.catPermissions
      if (c === 'developer') return t.catDeveloper
      if (c === 'network') return t.catNetwork
      if (c === 'credentials') return t.catCredentials
      return cat
    }

    function translateSectionName(sec, t) {
      if (sec === 'llm-providers' || sec === 'providers') return t.secProviders
      if (sec === 'mcp-servers') return t.secMcp
      if (sec === 'permissions') return t.secPermissions
      if (sec === 'skills') return t.secSkills
      return sec
    }

    function translateSafetyLevel(lv, t) {
      if (lv === 'safe') return t.safetySafe
      if (lv === 'protected') return t.safetyProtected
      return t.safetyCaution
    }

    function translateBucketLabel(b, lang) {
      if (lang !== 'en') return b.label
      const EN_BUCKETS = {
        cache: 'Local Cache (cache)',
        'profile-bak': 'Profile Backups (*.bak*)',
        attachments: 'Chat Attachments (attachments)',
        'sessions-offline': 'Offline Sessions (sessions-offline)',
        sessions: 'Chat Sessions (sessions)',
        'rewind-snapshots': 'Rewind Snapshots (rewind-snapshots)',
        'undo-snapshots': 'Undo Snapshots (undo-snapshots)',
        'guard-snapshots': 'Guard Config Snapshots (guard-snapshots)',
        'dsh-runtimes': 'Managed Runtimes (dsh-runtimes)',
        'guard-recycle': 'Guard Recycle Bin (guard-recycle)',
      }
      return EN_BUCKETS[b.id] || b.label
    }

    function translateReasoningOpt(lv, lang) {
      if (lang === 'en') {
        const EN_MAP = {
          off: 'off (Disabled)',
          minimal: 'minimal (Minimal)',
          low: 'low (Light)',
          medium: 'medium (Balanced)',
          high: 'high (Deep)',
          xhigh: 'xhigh (Extra Deep)',
          max: 'max (Maximum)',
        }
        return EN_MAP[lv] || lv
      }
      const ZH_MAP = {
        off: 'off · 关闭思考',
        minimal: 'minimal · 极简思考',
        low: 'low · 轻度思考',
        medium: 'medium · 均衡思考',
        high: 'high · 深度思考',
        xhigh: 'xhigh · 超深度思考',
        max: 'max · 极限思考',
      }
      return ZH_MAP[lv] || lv
    }

    function translateCacheOpt(cv, lang) {
      if (lang === 'en') {
        const EN_MAP = { none: 'none (No Cache)', short: 'short (Short TTL)', long: 'long (Long TTL)' }
        return EN_MAP[cv] || cv
      }
      const ZH_MAP = { none: 'none · 不缓存', short: 'short · 短时缓存', long: 'long · 长时缓存' }
      return ZH_MAP[cv] || cv
    }

    function translateRoutingCheck(c, prov, lang) {
      if (lang !== 'en') {
        return `${c.message}${c.suggestion ? ` — ${c.suggestion}` : ''}`
      }
      const EN_MSG = {
        removed_fields: 'Contains removed legacy fields (provider / maxRetries / maxRetryDelayMs) — migrate to @deepseek-ai/dsh-llm-retry',
        inline_api_key: 'Inline plaintext apiKey detected — move to .credentials.yaml via Set Key and reference apiKeyEnv',
        missing_protocol: 'Custom provider is missing a wire protocol (api)',
        unknown_protocol: `Unrecognized wire protocol "${prov.api || ''}"`,
        missing_base_url: 'Custom route is missing baseURL',
        invalid_url_scheme: 'Unsupported URL scheme — use https:// or loopback http://',
        insecure_http_url: 'Remote endpoint uses unencrypted http:// — upgrade to HTTPS to protect traffic and keys',
        anthropic_v1_suffix: 'Anthropic baseURL includes trailing /v1 or /v1/messages — remove the suffix so requests do not double-prefix',
        openai_completions_suffix: 'OpenAI completions baseURL ends with /chat/completions — keep only up to /v1',
        openai_responses_suffix: 'OpenAI responses baseURL ends with /responses — keep only up to /v1',
        google_genai_openai_path: 'Gemini native protocol points to an OpenAI-compatible path — verify protocol vs endpoint',
        openai_missing_v1: 'OpenAI-compatible baseURL has no /v1 path segment — add /v1 if requests return 404',
        trailing_slash: 'baseURL has a trailing slash "/" — remove it to prevent double slashes',
        invalid_base_url: 'Invalid baseURL format — check scheme and hostname',
        missing_credential_key: `Credential key ${prov.apiKeyEnv || ''} is not configured — click Set Key below to save it one-way`,
        no_api_key_env: 'No apiKeyEnv configured (relies on ambient env or OAuth login)',
        duplicate_model_ids: 'Duplicate active model IDs found — clean up duplicate entries',
        no_active_models: 'No active models configured — keep at least 1 active model for this provider',
        invalid_reasoning: 'reasoning is outside supported enum values',
        invalid_cache_retention: 'cacheRetention is outside supported enum values',
        long_cache_disabled_in_compat: 'cacheRetention is "long" while compat.supportsLongCacheRetention is false',
      }
      return EN_MSG[c.code] || `${c.message}${c.suggestion ? ` — ${c.suggestion}` : ''}`
    }

    function translateBaselineCheck(ch, lang) {
      if (lang !== 'en') return { message: ch.message, suggestion: ch.suggestion || '' }
      const p = ch.profile || 'profile'
      const EN_BASE = {
        default_permissions: [`${p} uses default host permission presets`, ''],
        perm_full_access_never: [`${p} defaults to danger-full-access + approval: never`, 'Switch to workspace-write + approval: ask for daily protection'],
        perm_permissive: [`${p} uses a permissive preset`, 'Consider tightening to workspace-write + ask'],
        perm_confined: [`${p} uses confined workspace permissions`, ''],
        unconfined_shell_tools: [`${p} enables shell tools (bash/pwsh) without approval prompts`, 'Enable approval: ask or confine execution'],
        developer_tools_enabled: [`${p} has developerTools: true enabled`, ''],
        debug_flags_enabled: [`${p} has debug/developerMode flags active`, ''],
        experimental_bundles: [`${p} mounts experimental @deepseek-ai bundles`, ''],
        non_registry_deps: [`${p} uses local link/file/git dependencies`, 'Ensure target paths or repos exist when migrating machines'],
        webserver_bind_all: [`${p} webServer binds to 0.0.0.0 (all interfaces)`, 'Bind to 127.0.0.1 unless remote LAN access is intended'],
        non_loopback_trusted_hosts: [`${p} client-connection lists non-loopback trustedHosts`, ''],
        remote_mcp_endpoints: [`${p} enables remote HTTP/SSE MCP server(s)`, 'Verify remote MCP endpoints are trusted and encrypted'],
        external_bridges_active: [`${p} has external webhook/relay/bridge extensions active`, ''],
        inline_provider_apikey: [`${p} has inline plaintext apiKey in provider config`, 'Move secrets into .credentials.yaml and use apiKeyEnv'],
        http_provider_endpoints: [`${p} has remote provider endpoint(s) using plain http://`, 'Upgrade remote gateways to HTTPS'],
        creds_missing: ['.credentials.yaml is not initialized yet', 'Save any API key in the Models tab to initialize it'],
        creds_present: ['.credentials.yaml is initialized with protected OAuth preservation', ''],
        creds_loose_mode: ['.credentials.yaml file permissions are broader than 0600', 'Tighten file mode to 0600'],
        creds_bak_files: ['Historical .credentials.yaml.bak* backup files exist (skipped by cleanup)', 'Archive or remove old backups manually if no longer needed'],
      }
      const pair = EN_BASE[ch.code]
      if (pair) return { message: pair[0], suggestion: pair[1] }
      return { message: ch.message, suggestion: ch.suggestion || '' }
    }

    function translateLogSuggestion(s, lang) {
      if (lang !== 'en' || !s) return s
      if (/dsh\.bundle/i.test(s)) return 'Check dependency alignment in the Overview tab.'
      if (/adapter|LlmError/i.test(s) || /适配器/.test(s)) return 'Check provider routing in the Models tab or restore a healthy snapshot.'
      if (/MCP/i.test(s)) return 'Run Local MCP Probe in the Ext tab or increase the server timeout.'
      if (/断链/.test(s)) return 'Run Broken Link Repair in the Overview tab and verify workspace paths.'
      if (/密钥|401|403/.test(s)) return 'Update the API key via Set Key in the Models tab and restart DSH.'
      if (/快照/.test(s)) return 'Verify YAML syntax or restore the latest healthy snapshot in the Snaps tab.'
      if (/权限|冲突/.test(s)) return 'Check directory permissions or avoid concurrent writes.'
      return 'Switch to Safe Mode in Ext tab or check recent audit logs to isolate the cause.'
    }

    function translateSceneMeta(sc, lang) {
      if (lang !== 'en' || !sc.builtin) return { name: sc.name, description: sc.description }
      const EN_SCENES = {
        'lean-coding': ['Lean Coding', 'Keeps core runtime, essential coding MCPs, and lightweight skills for fast startup.'],
        'creative-full': ['Creative Full', 'Enables all installed third-party extensions, MCP tools, and visible skills.'],
        'safe-mode': ['Safe Mode', 'Disables non-core extensions and MCP servers for minimal troubleshooting.'],
      }
      const hit = EN_SCENES[sc.id]
      return hit ? { name: hit[0], description: hit[1] } : { name: sc.name, description: sc.description }
    }

    const CSS = `
      @keyframes dshg-spin { to { transform: rotate(360deg); } }
      @keyframes dshg-pulse { 0%, 100% { opacity: 1; } 50% { opacity: 0.4; } }

      .dshg-wrap {
        --dshg-bg: var(--dsw-alias-bg-container, transparent);
        --dshg-card: var(--dsw-alias-card-fill, var(--dsw-alias-bg-elevated, rgba(127, 127, 127, 0.06)));
        --dshg-card-hover: var(--dsw-alias-card-fill-hover, var(--dsw-alias-fill-secondary, rgba(127, 127, 127, 0.1)));
        --dshg-fill: var(--dsw-alias-fill-l1, var(--dsw-alias-fill-tertiary, rgba(127, 127, 127, 0.12)));
        --dshg-fill-subtle: var(--dsw-alias-bg-layer-2, var(--dsw-alias-fill-quaternary, rgba(127, 127, 127, 0.04)));
        --dshg-border: var(--dsw-alias-border-l1, var(--dsw-alias-border-secondary, rgba(127, 127, 127, 0.18)));
        --dshg-border-strong: var(--dsw-alias-border-l2, var(--dsw-alias-border-primary, rgba(127, 127, 127, 0.32)));
        --dshg-text: var(--dsw-alias-label-primary, var(--dsw-alias-text-primary, inherit));
        --dshg-text-2: var(--dsw-alias-label-secondary, var(--dsw-alias-text-secondary, rgba(127, 127, 127, 0.92)));
        --dshg-text-3: var(--dsw-alias-label-tertiary, var(--dsw-alias-text-tertiary, rgba(127, 127, 127, 0.7)));
        --dshg-accent: var(--dsw-alias-brand-primary, var(--dsw-alias-color-primary, #2563eb));
        --dshg-accent-soft: rgba(59, 130, 246, 0.11);
        --dshg-accent-border: rgba(59, 130, 246, 0.28);
        --dshg-ok-soft: rgba(16, 185, 129, 0.12);
        --dshg-ok-border: rgba(16, 185, 129, 0.28);
        --dshg-warn-soft: rgba(245, 158, 11, 0.12);
        --dshg-warn-border: rgba(245, 158, 11, 0.3);
        display: flex;
        flex-direction: column;
        gap: 11px;
        height: 100%;
        min-height: 0;
        padding: 12px 14px 16px;
        box-sizing: border-box;
        overflow-y: auto;
        background: var(--dshg-bg);
        color: var(--dshg-text);
        font-family: inherit;
        font-size: 13px;
        line-height: 1.45;
      }
      .dshg-wrap[data-variant="main"] {
        max-width: 960px;
        margin: 0 auto;
        padding: 22px 26px 32px;
      }
      .dshg-tab-body {
        display: flex;
        flex-direction: column;
        gap: 10px;
      }
      .dshg-header {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px 10px;
        flex-wrap: wrap;
      }
      .dshg-brand {
        display: flex;
        align-items: center;
        gap: 9px;
        min-width: 0;
        flex: 1 1 175px;
      }
      .dshg-logo {
        width: 30px;
        height: 30px;
        border-radius: 9px;
        display: flex;
        align-items: center;
        justify-content: center;
        background: linear-gradient(135deg, var(--dshg-accent), #6366f1);
        color: #ffffff;
        flex-shrink: 0;
        box-shadow: 0 2px 7px rgba(59, 130, 246, 0.24);
      }
      .dshg-title-box {
        display: flex;
        flex-direction: column;
        min-width: 0;
      }
      .dshg-title-row {
        display: flex;
        align-items: center;
        gap: 6px;
      }
      .dshg-title {
        font-size: 14px;
        font-weight: 650;
        letter-spacing: -0.01em;
        white-space: nowrap;
      }
      .dshg-ver {
        font-size: 10.5px;
        font-weight: 500;
        padding: 1px 6px;
        border-radius: 99px;
        background: var(--dshg-fill);
        color: var(--dshg-text-2);
        border: 1px solid var(--dshg-border);
      }
      .dshg-sub {
        font-size: 11px;
        color: var(--dshg-text-3);
        white-space: nowrap;
        overflow: hidden;
        text-overflow: ellipsis;
      }
      .dshg-actions {
        display: flex;
        align-items: center;
        gap: 6px;
        flex-shrink: 0;
      }
      .dshg-btn {
        appearance: none;
        display: inline-flex;
        align-items: center;
        justify-content: center;
        gap: 5px;
        height: 28px;
        padding: 0 10px;
        border-radius: 8px;
        border: 1px solid var(--dshg-border);
        background: var(--dshg-card);
        color: var(--dshg-text);
        font-family: inherit;
        font-size: 11.5px;
        font-weight: 500;
        cursor: pointer;
        transition: background 0.15s ease, border-color 0.15s ease, opacity 0.15s ease;
        text-decoration: none;
        box-sizing: border-box;
        white-space: nowrap;
      }
      .dshg-btn:hover:not(:disabled) {
        background: var(--dshg-card-hover);
        border-color: var(--dshg-border-strong);
      }
      .dshg-btn:disabled {
        opacity: 0.52;
        cursor: default;
      }
      .dshg-btn-icon {
        width: 28px;
        padding: 0;
      }
      .dshg-btn-primary {
        background: var(--dshg-accent);
        border-color: transparent;
        color: #ffffff;
        font-weight: 600;
      }
      .dshg-btn-primary:hover:not(:disabled) {
        background: var(--dshg-accent);
        border-color: transparent;
        opacity: 0.92;
      }
      .dshg-btn-sm {
        height: 24px;
        padding: 0 8px;
        font-size: 11px;
        border-radius: 6px;
      }
      .dshg-spin {
        animation: dshg-spin 0.9s linear infinite;
      }
      .dshg-badge {
        display: inline-flex;
        align-items: center;
        gap: 5px;
        padding: 2px 8px;
        border-radius: 99px;
        font-size: 11px;
        font-weight: 500;
        border: 1px solid transparent;
        width: fit-content;
        white-space: nowrap;
        flex-shrink: 0;
      }
      .dshg-dot {
        width: 6px;
        height: 6px;
        border-radius: 50%;
        background: currentColor;
        animation: dshg-pulse 2.2s ease-in-out infinite;
      }
      .dshg-badge[data-tone="ok"] {
        background: var(--dshg-ok-soft);
        border-color: var(--dshg-ok-border);
        color: #10b981;
      }
      .dshg-badge[data-tone="warn"] {
        background: var(--dshg-warn-soft);
        border-color: var(--dshg-warn-border);
        color: #d97706;
      }
      .dshg-badge[data-tone="blue"] {
        background: var(--dshg-accent-soft);
        border-color: var(--dshg-accent-border);
        color: #3b82f6;
      }
      .dshg-badge[data-tone="muted"] {
        background: var(--dshg-fill);
        border-color: var(--dshg-border);
        color: var(--dshg-text-2);
      }
      .dshg-kpi-strip {
        display: grid;
        grid-template-columns: repeat(2, minmax(0, 1fr));
        gap: 6px;
      }
      .dshg-wrap[data-variant="main"] .dshg-kpi-strip {
        grid-template-columns: repeat(4, minmax(0, 1fr));
      }
      .dshg-kpi {
        border: 1px solid var(--dshg-border);
        background: var(--dshg-card);
        border-radius: 10px;
        padding: 8px 10px;
        display: flex;
        flex-direction: column;
        gap: 2px;
        text-align: left;
        cursor: pointer;
        color: inherit;
        transition: border-color 0.15s ease, background 0.15s ease;
      }
      .dshg-kpi:hover {
        background: var(--dshg-card-hover);
        border-color: var(--dshg-border-strong);
      }
      .dshg-kpi[data-active="true"] {
        border-color: var(--dshg-accent-border);
        background: var(--dshg-accent-soft);
      }
      .dshg-kpi-label {
        font-size: 11px;
        color: var(--dshg-text-3);
      }
      .dshg-kpi-val {
        font-size: 14.5px;
        font-weight: 650;
        letter-spacing: -0.02em;
      }
      .dshg-seg {
        display: grid;
        grid-template-columns: repeat(6, minmax(0, 1fr));
        gap: 2px;
        padding: 3px;
        border-radius: 10px;
        background: var(--dshg-fill-subtle);
        border: 1px solid var(--dshg-border);
      }
      .dshg-seg-2 {
        display: inline-flex;
        flex-wrap: wrap;
        gap: 3px;
        padding: 2px;
        border-radius: 8px;
        background: var(--dshg-fill-subtle);
        border: 1px solid var(--dshg-border);
      }
      .dshg-seg-2 .dshg-seg-btn {
        padding: 4px 9px;
      }
      .dshg-select {
        height: 29px;
        border-radius: 8px;
        border: 1px solid var(--dshg-border);
        background: var(--dshg-fill-subtle);
        color: var(--dshg-text);
        font-family: inherit;
        font-size: 11.5px;
        padding: 0 8px;
        outline: none;
        cursor: pointer;
      }
      .dshg-select option {
        background: var(--dshg-bg, #1c2230);
        color: var(--dshg-text, #f3f4f6);
      }
      .dshg-seg-btn {
        appearance: none;
        border: none;
        background: transparent;
        color: var(--dshg-text-2);
        font-family: inherit;
        font-size: 11px;
        font-weight: 500;
        padding: 5px 2px;
        border-radius: 7px;
        cursor: pointer;
        white-space: nowrap;
        overflow: hidden;
        text-overflow: ellipsis;
        display: inline-flex;
        align-items: center;
        justify-content: center;
        gap: 4px;
        transition: background 0.15s ease, color 0.15s ease;
      }
      .dshg-seg-btn[data-active="true"] {
        background: var(--dshg-card-hover);
        color: var(--dshg-text);
        font-weight: 600;
      }
      .dshg-card {
        border: 1px solid var(--dshg-border);
        background: var(--dshg-card);
        border-radius: 11px;
        padding: 11px 12px;
        display: flex;
        flex-direction: column;
        gap: 9px;
      }
      .dshg-sec-head {
        display: flex;
        align-items: center;
        justify-content: space-between;
        flex-wrap: wrap;
        gap: 6px 8px;
        font-size: 12px;
        font-weight: 600;
        color: var(--dshg-text);
      }
      .dshg-sec-sub {
        font-size: 11px;
        color: var(--dshg-text-2);
        line-height: 1.45;
      }
      .dshg-profile-grid {
        display: grid;
        grid-template-columns: repeat(auto-fit, minmax(145px, 1fr));
        gap: 7px;
      }
      .dshg-subcard {
        border: 1px solid var(--dshg-border);
        border-radius: 9px;
        padding: 9px 10px;
        display: flex;
        flex-direction: column;
        gap: 5px;
        background: var(--dshg-fill-subtle);
      }
      .dshg-row {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 6px;
        font-size: 11.5px;
      }
      .dshg-toolbar {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
        flex-wrap: wrap;
      }
      .dshg-search-wrap {
        position: relative;
        flex: 1 1 160px;
        min-width: 140px;
      }
      .dshg-search-ico {
        position: absolute;
        left: 9px;
        top: 50%;
        transform: translateY(-50%);
        color: var(--dshg-text-3);
        pointer-events: none;
      }
      .dshg-input {
        width: 100%;
        height: 29px;
        box-sizing: border-box;
        border-radius: 8px;
        border: 1px solid var(--dshg-border);
        background: var(--dshg-fill-subtle);
        color: var(--dshg-text);
        font-family: inherit;
        font-size: 11.5px;
        padding: 0 9px;
        outline: none;
        transition: border-color 0.15s ease, background 0.15s ease;
      }
      .dshg-input.with-ico {
        padding-left: 28px;
      }
      .dshg-input:focus {
        border-color: var(--dshg-accent);
        background: var(--dshg-card);
      }
      .dshg-list {
        display: flex;
        flex-direction: column;
        gap: 6px;
      }
      .dshg-item {
        border: 1px solid var(--dshg-border);
        background: var(--dshg-fill-subtle);
        border-radius: 9px;
        padding: 8px 10px;
        display: flex;
        flex-direction: column;
        gap: 6px;
      }
      .dshg-item-row {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
      }
      .dshg-scene-row {
        display: flex;
        flex-direction: column;
        align-items: stretch;
        gap: 8px;
      }
      .dshg-wrap[data-variant="main"] .dshg-scene-row {
        flex-direction: row;
        align-items: center;
        justify-content: space-between;
      }
      .dshg-item-main {
        min-width: 0;
        flex: 1;
        display: flex;
        flex-direction: column;
        gap: 2px;
      }
      .dshg-item-title {
        display: flex;
        align-items: center;
        gap: 6px;
        flex-wrap: wrap;
        font-size: 12px;
        font-weight: 600;
        overflow-wrap: anywhere;
      }
      .dshg-mono {
        font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
        font-size: 11px;
        overflow-wrap: anywhere;
        word-break: normal;
        color: var(--dshg-text-2);
      }
      .dshg-nowrap {
        white-space: nowrap;
        flex-shrink: 0;
      }
      .dshg-switch {
        position: relative;
        width: 34px;
        height: 19px;
        border-radius: 99px;
        border: 1px solid var(--dshg-border-strong);
        background: var(--dshg-fill);
        cursor: pointer;
        padding: 0;
        flex-shrink: 0;
        transition: background 0.16s ease, border-color 0.16s ease;
      }
      .dshg-switch[data-on="true"] {
        background: #10b981;
        border-color: #10b981;
      }
      .dshg-switch:disabled {
        opacity: 0.45;
        cursor: default;
      }
      .dshg-switch-thumb {
        position: absolute;
        top: 2px;
        left: 2px;
        width: 13px;
        height: 13px;
        border-radius: 50%;
        background: #ffffff;
        box-shadow: 0 1px 2px rgba(0, 0, 0, 0.22);
        transition: transform 0.16s ease;
      }
      .dshg-switch[data-on="true"] .dshg-switch-thumb {
        transform: translateX(15px);
      }
      .dshg-drawer {
        border-top: 1px solid var(--dshg-border);
        padding-top: 8px;
        display: flex;
        flex-direction: column;
        gap: 6px;
      }
      .dshg-drawer-row {
        display: flex;
        flex-wrap: wrap;
        gap: 6px;
        align-items: center;
      }
      .dshg-drawer-row .dshg-input {
        flex: 1 1 180px;
        min-width: 0;
      }
      .dshg-chk-grid {
        display: flex;
        flex-wrap: wrap;
        gap: 6px 12px;
      }
      .dshg-pills {
        display: flex;
        flex-wrap: wrap;
        gap: 4px;
      }
      .dshg-pill {
        font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
        font-size: 10.5px;
        padding: 1.5px 6px;
        border-radius: 5px;
        border: 1px solid var(--dshg-border);
        background: var(--dshg-fill);
        color: var(--dshg-text-2);
        overflow-wrap: anywhere;
        word-break: normal;
      }
      .dshg-boundary {
        border: 1px solid var(--dshg-border);
        border-radius: 10px;
        background: var(--dshg-fill-subtle);
        overflow: hidden;
      }
      .dshg-boundary > summary {
        list-style: none;
        cursor: pointer;
        padding: 8px 11px;
        font-size: 11px;
        font-weight: 500;
        color: var(--dshg-text-2);
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
        user-select: none;
      }
      .dshg-boundary > summary::-webkit-details-marker {
        display: none;
      }
      .dshg-boundary[open] > summary {
        border-bottom: 1px solid var(--dshg-border);
        color: var(--dshg-text);
      }
      .dshg-boundary-body {
        padding: 9px 11px;
        display: flex;
        flex-direction: column;
        gap: 6px;
        font-size: 11px;
        line-height: 1.5;
        color: var(--dshg-text-2);
      }
      .dshg-boundary-links {
        display: flex;
        flex-wrap: wrap;
        gap: 8px;
        margin-top: 2px;
      }
      .dshg-boundary-links a {
        font-size: 11px;
        color: var(--dshg-accent);
        text-decoration: none;
        font-weight: 500;
      }
      .dshg-boundary-links a:hover {
        text-decoration: underline;
      }
      .dshg-track-dot {
        width: 7px;
        height: 7px;
        border-radius: 50%;
        flex-shrink: 0;
      }
      .dshg-bar-track {
        width: 100%;
        height: 6px;
        border-radius: 99px;
        background: var(--dshg-fill);
        overflow: hidden;
      }
      .dshg-bar-fill {
        height: 100%;
        border-radius: 99px;
        background: var(--dshg-accent);
        transition: width 0.2s ease;
      }
      .dshg-bar-fill[data-tone="safe"] {
        background: #10b981;
      }
      .dshg-bar-fill[data-tone="caution"] {
        background: #f59e0b;
      }
      .dshg-preview-box {
        border: 1px solid var(--dshg-accent-border);
        background: var(--dshg-accent-soft);
        border-radius: 9px;
        padding: 9px 10px;
        display: flex;
        flex-direction: column;
        gap: 6px;
      }
      .dshg-chk-label {
        display: inline-flex;
        align-items: center;
        gap: 5px;
        font-size: 11px;
        color: var(--dshg-text-2);
        cursor: pointer;
        user-select: none;
      }
      .dshg-empty {
        border: 1px dashed var(--dshg-border-strong);
        border-radius: 10px;
        padding: 15px 12px;
        display: flex;
        flex-direction: column;
        align-items: center;
        text-align: center;
        gap: 6px;
        color: var(--dshg-text-2);
      }
      .dshg-textarea {
        width: 100%;
        min-height: 92px;
        box-sizing: border-box;
        border-radius: 8px;
        border: 1px solid var(--dshg-border);
        background: var(--dshg-fill-subtle);
        color: var(--dshg-text);
        font-family: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
        font-size: 11px;
        padding: 7px 9px;
        resize: vertical;
        outline: none;
      }
      .dshg-textarea:focus {
        border-color: var(--dshg-accent);
        background: var(--dshg-card);
      }
      .dshg-toast-sticky {
        position: sticky;
        top: 0;
        z-index: 25;
        display: flex;
        flex-direction: column;
        align-items: stretch;
        gap: 6px;
        background: var(--dsw-alias-bg-container, Canvas);
        border-radius: 9px;
        box-shadow: 0 4px 14px rgba(0, 0, 0, 0.16);
      }
      .dshg-notice {
        padding: 8px 10px;
        border-radius: 9px;
        font-size: 11.5px;
        border: 1px solid var(--dshg-accent-border);
        background: var(--dshg-accent-soft);
        color: var(--dshg-text);
      }
      .dshg-error {
        padding: 8px 10px;
        border-radius: 9px;
        font-size: 11.5px;
        border: 1px solid rgba(239, 68, 68, 0.45);
        background: rgba(239, 68, 68, 0.14);
        color: #ef4444;
      }
      .dshg-inline-feedback {
        padding: 6px 8px;
        border-radius: 7px;
        font-size: 11px;
        line-height: 1.4;
      }
      .dshg-inline-feedback[data-tone="ok"] {
        border: 1px solid var(--dshg-ok-border);
        background: var(--dshg-ok-soft);
        color: #10b981;
      }
      .dshg-inline-feedback[data-tone="err"] {
        border: 1px solid rgba(239, 68, 68, 0.4);
        background: rgba(239, 68, 68, 0.12);
        color: #ef4444;
      }
      .dshg-footer {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
        padding: 2px 4px 4px;
        font-size: 11px;
        color: var(--dshg-text-3);
      }
      .dshg-footer a {
        color: var(--dshg-text-2);
        text-decoration: none;
      }
      .dshg-footer a:hover {
        color: var(--dshg-text);
        text-decoration: underline;
      }
    `

    function ensureStyles() {
      if (typeof document === 'undefined' || !document.head) return
      if (document.getElementById(STYLE_ID)) return
      const el = document.createElement('style')
      el.id = STYLE_ID
      el.textContent = CSS
      document.head.appendChild(el)
    }

    const store = {
      lang: 'zh',
      tab: 'overview',
      search: '',
      skillSearch: '',
      loading: false,
      busyKey: '',
      error: '',
      notice: '',
      data: null,
      checkedAt: 0,
      editProviderKey: '',
      draftSecret: '',
      showAddKey: false,
      newKeyName: '',
      newKeySecret: '',
      expandedSnaps: {},
      mcpProbes: {},
      editMcpId: '',
      draftMcpTimeout: '',
      scenesLoaded: false,
      scenesData: null,
      scenePreview: null,
      showSaveScene: false,
      draftSceneId: '',
      draftSceneName: '',
      opsLoaded: false,
      storageData: null,
      storagePlan: null,
      selectedBuckets: { cache: true, 'profile-bak': true },
      storageMinAge: 0,
      logsData: null,
      logHours: 168,
      diffData: null,
      syncSource: '',
      syncTarget: '',
      syncSections: { 'llm-providers': true, 'mcp-servers': true, permissions: true },
      routingLoaded: false,
      routingData: null,
      tuneProviderId: '',
      draftReasoning: '',
      draftCacheRetention: '',
      modelsProviderId: '',
      baselineData: null,
      showBaselineDetails: false,
      showBlueprintImport: false,
      blueprintDraftJson: '',
      blueprintOverwrite: false,
      blueprintSections: { providers: true, 'mcp-servers': true, permissions: true, skills: true },
      blueprintPlan: null,
      cardFeedback: {},
      plansData: null,
      ticketsData: null,
      contractSummaryData: null,
      showCreatePlan: false,
      planOpDraft: 'scene-apply',
      planSceneDraft: 'lean-coding',
      planReasonDraft: '',
      showCreateTicket: false,
      ticketCatDraft: 'host-restart',
      ticketPriDraft: 'normal',
      ticketTitleDraft: '',
      ticketDetailDraft: '',
    }

    const listeners = new Set()

    function notify() {
      for (const listener of listeners) {
        try {
          listener()
        } catch {
          // Ignore unmounted subscriber errors cleanly.
        }
      }
    }

    function patch(next) {
      Object.assign(store, next)
      notify()
    }

    function useStore() {
      const [, setTick] = React.useState(0)
      React.useEffect(() => {
        const listener = () => setTick((v) => v + 1)
        listeners.add(listener)
        return () => listeners.delete(listener)
      }, [])
      return store
    }

    async function readJsonResponse(res) {
      const text = await res.text()
      if (!text) return { json: null, rawText: '' }
      try {
        return { json: JSON.parse(text), rawText: text }
      } catch {
        return { json: null, rawText: text }
      }
    }

    function buildHttpErrorMessage(res, parsed) {
      if (parsed && parsed.json && (parsed.json.error || parsed.json.message)) {
        return String(parsed.json.error || parsed.json.message)
      }
      const snippet = parsed && parsed.rawText ? String(parsed.rawText).trim().slice(0, 120) : ''
      return snippet ? `HTTP ${res.status}: ${snippet}` : `HTTP ${res.status}`
    }

    function curCopy() {
      return COPY[store.lang] || COPY.zh
    }

    function setCardFeedback(scope, tone, text) {
      if (!scope) return
      const next = { ...(store.cardFeedback || {}) }
      if (!text) delete next[scope]
      else next[scope] = { tone, text }
      patch({ cardFeedback: next })
    }

    async function fetchOverview(force = false) {
      if (store.loading && !force) return
      patch({ loading: true, error: '' })
      try {
        const res = await fetch(`${API_BASE}/overview`, { credentials: 'same-origin' })
        const parsed = await readJsonResponse(res)
        const json = parsed.json
        if (!res.ok || !json || !json.ok) {
          throw new Error(buildHttpErrorMessage(res, parsed))
        }
        patch({
          loading: false,
          data: json,
          checkedAt: json.checkedAt || Date.now(),
        })
      } catch (err) {
        const rawErr = err && err.message ? String(err.message) : 'Failed to load companion state'
        patch({
          loading: false,
          error: translateErrorMessage(rawErr, store.lang),
        })
      }
    }

    async function postAction(endpoint, payload, busyId, successMsgBuilder, feedbackScope = '') {
      const nextFb = { ...(store.cardFeedback || {}) }
      if (feedbackScope) delete nextFb[feedbackScope]
      patch({ busyKey: busyId, error: '', notice: '', cardFeedback: nextFb })
      try {
        const res = await fetch(`${API_BASE}${endpoint}`, {
          method: 'POST',
          credentials: 'same-origin',
          headers: { 'content-type': 'application/json' },
          body: JSON.stringify(payload || {}),
        })
        const parsed = await readJsonResponse(res)
        const json = parsed.json
        if (!res.ok || !json || json.ok === false) {
          throw new Error(buildHttpErrorMessage(res, parsed))
        }
        const msg = typeof successMsgBuilder === 'function' ? successMsgBuilder(json, curCopy()) : ''
        const updatedFb = { ...(store.cardFeedback || {}) }
        if (feedbackScope && msg) updatedFb[feedbackScope] = { tone: 'ok', text: msg }
        patch({ busyKey: '', notice: msg || '', cardFeedback: updatedFb })
        await fetchOverview(true)
        return json
      } catch (err) {
        const rawErr = err && err.message ? String(err.message) : 'Action failed'
        const friendly = translateErrorMessage(rawErr, store.lang)
        const updatedFb = { ...(store.cardFeedback || {}) }
        if (feedbackScope) updatedFb[feedbackScope] = { tone: 'err', text: friendly }
        patch({
          busyKey: '',
          error: friendly,
          cardFeedback: updatedFb,
        })
        return null
      }
    }

    async function launchGuardDesktop() {
      await postAction('/open', {}, 'open-desktop', (json) => json.message || '')
    }

    async function probeMcpsForProfile(targetProfile) {
      patch({ busyKey: 'probe-mcp', error: '', notice: '' })
      try {
        const res = await fetch(`${API_BASE}/mcp/probe`, {
          method: 'POST',
          credentials: 'same-origin',
          headers: { 'content-type': 'application/json' },
          body: JSON.stringify(targetProfile ? { target: targetProfile } : {}),
        })
        const parsed = await readJsonResponse(res)
        const json = parsed.json
        if (!res.ok || !json || json.ok === false) {
          throw new Error(buildHttpErrorMessage(res, parsed))
        }
        const nextMap = { ...store.mcpProbes }
        for (const r of json.results || []) {
          nextMap[`${r.profile}:${r.id}`] = r
        }
        patch({
          busyKey: '',
          mcpProbes: nextMap,
          notice: curCopy().mcpProbeDone(json.activeCount || 0, json.unhealthyCount || 0),
        })
      } catch (err) {
        patch({
          busyKey: '',
          error: translateErrorMessage(err && err.message ? String(err.message) : 'MCP probe failed', store.lang),
        })
      }
    }

    async function getJson(endpoint) {
      const res = await fetch(`${API_BASE}${endpoint}`, { credentials: 'same-origin' })
      const parsed = await readJsonResponse(res)
      const json = parsed.json
      if (!res.ok || !json || json.ok === false) {
        throw new Error(buildHttpErrorMessage(res, parsed))
      }
      return json
    }

    async function postJsonRaw(endpoint, payload) {
      const res = await fetch(`${API_BASE}${endpoint}`, {
        method: 'POST',
        credentials: 'same-origin',
        headers: { 'content-type': 'application/json' },
        body: JSON.stringify(payload || {}),
      })
      const parsed = await readJsonResponse(res)
      const json = parsed.json
      if (!res.ok || !json || json.ok === false) {
        throw new Error(buildHttpErrorMessage(res, parsed))
      }
      return json
    }

    async function fetchScenes(targetProfile) {
      patch({ busyKey: 'load-scenes', scenesLoaded: true })
      try {
        const q = targetProfile ? `?target=${encodeURIComponent(targetProfile)}` : ''
        const json = await getJson(`/scenes${q}`)
        patch({ busyKey: '', scenesData: json })
      } catch (err) {
        patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Failed to load scenes', store.lang) })
      }
    }

    async function previewScene(sceneId, targetProfile) {
      patch({ busyKey: `scene-preview-${sceneId}`, error: '', notice: '' })
      try {
        const json = await postJsonRaw('/scenes/preview', { sceneId, target: targetProfile })
        patch({ busyKey: '', scenePreview: json })
      } catch (err) {
        patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Scene preview failed', store.lang) })
      }
    }

    async function applySceneAction(sceneId, targetProfile) {
      const json = await postAction(
        '/scenes/apply',
        { sceneId, target: targetProfile },
        `scene-apply-${sceneId}`,
        (r, t) => (store.lang === 'en' ? t.sceneAppliedToast(sceneId) : (r.restartHint || t.sceneAppliedToast(sceneId))),
      )
      if (json) {
        patch({ scenePreview: null, scenesLoaded: false, opsLoaded: false })
        fetchScenes(targetProfile)
      }
    }

    async function saveSceneAction(targetProfile) {
      const id = store.draftSceneId.trim()
      const name = store.draftSceneName.trim() || id
      const json = await postAction(
        '/scenes/save',
        { id, name, target: targetProfile, captureCurrent: true },
        'scene-save',
        (r, t) => t.sceneSavedToast(r.scene ? r.scene.name : id),
      )
      if (json) {
        patch({ showSaveScene: false, draftSceneId: '', draftSceneName: '', scenesLoaded: false })
        fetchScenes(targetProfile)
      }
    }

    async function deleteSceneAction(sceneId, targetProfile) {
      const json = await postAction(
        '/scenes/delete',
        { sceneId },
        `scene-del-${sceneId}`,
        (_r, t) => t.sceneDeletedToast(sceneId),
      )
      if (json) {
        patch({
          scenePreview: store.scenePreview && store.scenePreview.scene && store.scenePreview.scene.id === sceneId ? null : store.scenePreview,
          scenesLoaded: false,
        })
        fetchScenes(targetProfile)
      }
    }

    async function fetchLogRadar(hours = store.logHours || 168) {
      patch({ busyKey: 'load-logs', error: '' })
      try {
        const json = await getJson(`/logs/radar?hours=${encodeURIComponent(hours)}`)
        patch({ busyKey: '', logsData: json, logHours: hours })
      } catch (err) {
        patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Failed to scan logs', store.lang) })
      }
    }

    async function fetchRouting(targetProfile) {
      patch({ busyKey: 'load-routing', routingLoaded: true })
      try {
        const q = targetProfile ? `?target=${encodeURIComponent(targetProfile)}` : ''
        const json = await getJson(`/routing${q}`)
        patch({ busyKey: '', routingData: json })
      } catch (err) {
        patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Failed to load routing', store.lang) })
      }
    }

    async function toggleModelState(targetProfile, providerId, modelId, disabled) {
      const json = await postAction(
        '/routing/model-toggle',
        { target: targetProfile, providerId, modelId, disabled },
        `model-${providerId}-${modelId}`,
        (r) =>
          store.lang === 'en'
            ? `${disabled ? 'Disabled' : 'Enabled'} model ${providerId}/${modelId} (restart DSH to take effect)`
            : (r.restartHint || r.message || ''),
        `prov:${providerId}`,
      )
      if (json) fetchRouting(targetProfile)
    }

    async function saveProviderTuning(targetProfile, providerId) {
      const json = await postAction(
        '/routing/tune',
        {
          target: targetProfile,
          providerId,
          reasoning: store.draftReasoning || 'default',
          cacheRetention: store.draftCacheRetention || 'default',
        },
        `tune-${providerId}`,
        (r) =>
          store.lang === 'en'
            ? `Updated routing tuning for ${providerId}`
            : (r.restartHint || r.message || ''),
        `prov:${providerId}`,
      )
      if (json) {
        patch({ tuneProviderId: '' })
        fetchRouting(targetProfile)
      }
    }

    async function fetchBaseline(targetProfile) {
      patch({ busyKey: 'load-baseline', error: '' })
      try {
        const q = targetProfile ? `?target=${encodeURIComponent(targetProfile)}` : ''
        const json = await getJson(`/baseline${q}`)
        patch({ busyKey: '', baselineData: json })
      } catch (err) {
        patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Baseline audit failed', store.lang) })
      }
    }

    async function exportBlueprintAction(targetProfile, mode) {
      const t = curCopy()
      patch({ busyKey: `bp-export-${mode}`, error: '', notice: '' })
      setCardFeedback('blueprint', '', '')
      try {
        const q = `?target=${encodeURIComponent(targetProfile)}${mode === 'save' ? '&save=1' : ''}`
        const json = await getJson(`/blueprint/export${q}`)
        const bpText = JSON.stringify(json.blueprint, null, 2)
        if (mode === 'download' && typeof document !== 'undefined' && typeof Blob !== 'undefined') {
          const blob = new Blob([bpText + '\n'], { type: 'application/json' })
          const url = URL.createObjectURL(blob)
          const a = document.createElement('a')
          a.href = url
          a.download = `dsh-blueprint-${targetProfile}.json`
          document.body.appendChild(a)
          a.click()
          document.body.removeChild(a)
          setTimeout(() => URL.revokeObjectURL(url), 1000)
          const msg = t.bpDownloadedToast(targetProfile)
          patch({ busyKey: '', notice: msg })
          setCardFeedback('blueprint', 'ok', msg)
        } else if (mode === 'copy') {
          let copied = false
          if (typeof navigator !== 'undefined' && navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
            try {
              await navigator.clipboard.writeText(bpText)
              copied = true
            } catch {
              copied = false
            }
          }
          if (!copied && typeof document !== 'undefined' && document.body) {
            try {
              const ta = document.createElement('textarea')
              ta.value = bpText
              ta.setAttribute('readonly', '')
              ta.style.position = 'fixed'
              ta.style.opacity = '0'
              document.body.appendChild(ta)
              ta.select()
              copied = document.execCommand('copy')
              document.body.removeChild(ta)
            } catch {
              copied = false
            }
          }
          if (copied) {
            const msg = t.bpCopiedToast(targetProfile)
            patch({ busyKey: '', notice: msg })
            setCardFeedback('blueprint', 'ok', msg)
          } else {
            const msg = t.bpCopiedFallbackToast(targetProfile)
            patch({ busyKey: '', showBlueprintImport: true, blueprintDraftJson: bpText, blueprintPlan: null, notice: msg })
            setCardFeedback('blueprint', 'ok', msg)
          }
        } else {
          const msg = t.bpSavedToast(json.blueprint.providers.length, json.blueprint.integritySha256.slice(0, 10))
          patch({ busyKey: '', notice: msg })
          setCardFeedback('blueprint', 'ok', msg)
        }
      } catch (err) {
        const msg = translateErrorMessage(err && err.message ? String(err.message) : 'Blueprint export failed', store.lang)
        patch({ busyKey: '', error: msg })
        setCardFeedback('blueprint', 'err', msg)
      }
    }

    async function previewBlueprintAction(targetProfile) {
      const t = curCopy()
      patch({ busyKey: 'bp-preview', error: '', notice: '' })
      setCardFeedback('blueprint', '', '')
      try {
        const parsed = JSON.parse(store.blueprintDraftJson || '{}')
        const sections = Object.keys(store.blueprintSections).filter((k) => store.blueprintSections[k])
        const json = await postJsonRaw('/blueprint/preview', {
          target: targetProfile,
          blueprint: parsed,
          sections,
          overwrite: Boolean(store.blueprintOverwrite),
        })
        patch({ busyKey: '', blueprintPlan: json })
        setCardFeedback(
          'blueprint',
          'ok',
          json.totalChanges === 0
            ? t.bpPreHeader(targetProfile === 'desktop' ? t.desktopTrack : t.webTrack, 0)
            : t.bpPreHeader(targetProfile === 'desktop' ? t.desktopTrack : t.webTrack, json.totalChanges),
        )
      } catch (err) {
        const msg = translateErrorMessage(err && err.message ? String(err.message) : t.bpPreviewFailedToast, store.lang)
        patch({ busyKey: '', error: msg, blueprintPlan: null })
        setCardFeedback('blueprint', 'err', msg)
      }
    }

    async function applyBlueprintAction(targetProfile) {
      const t = curCopy()
      try {
        const parsed = JSON.parse(store.blueprintDraftJson || '{}')
        const sections = Object.keys(store.blueprintSections).filter((k) => store.blueprintSections[k])
        const json = await postAction(
          '/blueprint/import',
          {
            target: targetProfile,
            blueprint: parsed,
            sections,
            overwrite: Boolean(store.blueprintOverwrite),
          },
          'bp-import',
          (r) =>
            store.lang === 'en'
              ? `Imported blueprint into ${targetProfile} (${r.totalChanges || 0} change(s); snapshot ${r.preSnapshotId || ''})`
              : (r.restartHint || r.message || ''),
          'blueprint',
        )
        if (json) {
          patch({ blueprintPlan: json, routingLoaded: false, opsLoaded: false })
          fetchBaseline(targetProfile)
        }
      } catch (err) {
        const msg = translateErrorMessage(err && err.message ? String(err.message) : t.bpImportFailedToast, store.lang)
        patch({ busyKey: '', error: msg })
        setCardFeedback('blueprint', 'err', msg)
      }
    }

    async function fetchOpsBundle() {
      patch({ busyKey: 'load-ops', opsLoaded: true })
      const hours = store.logHours || 168
      const activeProf =
        (store.data && (store.data.activeProfile || (store.data.health && store.data.health.activeProfile))) || ''
      const [stRes, logRes, baseRes, plansRes, ticketsRes] = await Promise.allSettled([
        getJson('/storage'),
        getJson(`/logs/radar?hours=${encodeURIComponent(hours)}`),
        getJson(`/baseline${activeProf ? `?target=${encodeURIComponent(activeProf)}` : ''}`),
        getJson('/contract/plans'),
        getJson(`/contract/tickets${activeProf ? `?target=${encodeURIComponent(activeProf)}` : ''}`),
      ])
      const updates = { busyKey: '' }
      if (stRes.status === 'fulfilled') updates.storageData = stRes.value
      else updates.error = translateErrorMessage(stRes.reason ? String(stRes.reason.message || stRes.reason) : 'Storage inspect failed', store.lang)
      if (logRes.status === 'fulfilled') updates.logsData = logRes.value
      else if (!updates.error) updates.error = translateErrorMessage(logRes.reason ? String(logRes.reason.message || logRes.reason) : 'Log radar failed', store.lang)
      if (baseRes.status === 'fulfilled') updates.baselineData = baseRes.value
      if (plansRes.status === 'fulfilled') updates.plansData = plansRes.value
      if (ticketsRes.status === 'fulfilled') updates.ticketsData = ticketsRes.value
      patch(updates)
    }

    async function syncSummaryProjection(target) {
      patch({ busyKey: 'contract-summary', error: '', notice: '' })
      try {
        const res = await getJson(`/contract/summary?refresh=1&target=${encodeURIComponent(target)}`)
        const copy = curCopy()
        const plansCnt = res.summary?.contract?.pendingPlans || 0
        const tktCnt = res.summary?.contract?.openTickets || 0
        const msg = copy.contractSummarySyncedToast(plansCnt, tktCnt)
        patch({ busyKey: '', contractSummaryData: res.summary || null, notice: msg })
        setCardFeedback('contract', 'ok', msg)
      } catch (err) {
        const msg = translateErrorMessage(err && err.message ? String(err.message) : 'Summary sync failed', store.lang)
        patch({ busyKey: '', error: msg })
        setCardFeedback('contract', 'err', msg)
      }
    }

    async function createContractPlanAction(target) {
      const op = store.planOpDraft || 'scene-apply'
      const params = op === 'scene-apply' ? { sceneId: store.planSceneDraft || 'lean-coding' } : {}
      const json = await postAction(
        '/contract/plans/create',
        {
          operation: op,
          target,
          params,
          reason: store.planReasonDraft.trim(),
          requestedBy: 'companion-ui',
        },
        'contract-plan-create',
        (r, copy) => copy.contractPlanCreatedToast(r.plan?.planId || ''),
        'contract',
      )
      if (json && json.ok) {
        patch({ showCreatePlan: false, planReasonDraft: '', opsLoaded: false })
        fetchOpsBundle()
      }
    }

    async function approveContractPlanAction(planId) {
      const json = await postAction(
        '/contract/plans/approve',
        { planId, approvedBy: 'user' },
        `plan-approve-${planId}`,
        (r, copy) => copy.contractPlanApprovedToast(planId, r.rollbackSnapshotId || ''),
        'contract',
      )
      if (json && json.ok) {
        patch({ opsLoaded: false, scenesLoaded: false, routingLoaded: false })
        fetchOpsBundle()
      }
    }

    async function cancelContractPlanAction(planId) {
      const json = await postAction(
        '/contract/plans/cancel',
        { planId, cancelledBy: 'user' },
        `plan-cancel-${planId}`,
        (_r, copy) => copy.contractPlanCancelledToast(planId),
        'contract',
      )
      if (json && json.ok) {
        patch({ opsLoaded: false })
        fetchOpsBundle()
      }
    }

    async function createContractTicketAction(target, overrideInput = null) {
      const payload = overrideInput || {
        category: store.ticketCatDraft || 'host-restart',
        priority: store.ticketPriDraft || 'normal',
        target,
        title: store.ticketTitleDraft.trim(),
        detail: store.ticketDetailDraft.trim(),
      }
      const json = await postAction(
        '/contract/tickets/create',
        payload,
        'contract-ticket-create',
        (r, copy) => copy.contractTicketCreatedToast(r.ticket?.ticketId || '', Boolean(r.deduplicated)),
        'contract',
      )
      if (json && json.ok) {
        patch({ showCreateTicket: false, ticketTitleDraft: '', ticketDetailDraft: '', opsLoaded: false })
        fetchOpsBundle()
      }
    }

    async function updateContractTicketAction(ticketId, status) {
      const json = await postAction(
        '/contract/tickets/update',
        { ticketId, status },
        `ticket-${ticketId}-${status}`,
        (r, copy) => copy.contractTicketUpdatedToast(ticketId, translateTicketStatus(r.ticket?.status || status, store.lang)),
        'contract',
      )
      if (json && json.ok) {
        patch({ opsLoaded: false })
        fetchOpsBundle()
      }
    }

    async function previewStoragePlan() {
      const buckets = Object.keys(store.selectedBuckets).filter((k) => store.selectedBuckets[k])
      patch({ busyKey: 'storage-dry-run', error: '', notice: '' })
      try {
        const json = await postJsonRaw('/storage/recycle', {
          buckets,
          minAgeDays: Number(store.storageMinAge) || 0,
          dryRun: true,
        })
        patch({ busyKey: '', storagePlan: json })
      } catch (err) {
        patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Storage dry-run failed', store.lang) })
      }
    }

    async function executeRecycle() {
      const buckets = Object.keys(store.selectedBuckets).filter((k) => store.selectedBuckets[k])
      const json = await postAction(
        '/storage/recycle',
        { buckets, minAgeDays: Number(store.storageMinAge) || 0, dryRun: false },
        'storage-recycle',
        (r) =>
          store.lang === 'en'
            ? `Moved ${r.movedCount || 0} file(s) to reversible recycle bin`
            : (r.message || ''),
      )
      if (json) {
        patch({ storagePlan: null, opsLoaded: false })
        fetchOpsBundle()
      }
    }

    async function restoreRecycle(batchId) {
      const json = await postAction(
        '/storage/restore',
        { batchId },
        `storage-restore-${batchId}`,
        (r) =>
          store.lang === 'en'
            ? `Restored ${r.restoredCount || 0} file(s) from batch ${batchId}`
            : (r.message || ''),
      )
      if (json) {
        patch({ storagePlan: null, opsLoaded: false })
        fetchOpsBundle()
      }
    }

    async function fetchProfileDiff(source, target) {
      patch({ busyKey: 'load-diff', error: '', notice: '' })
      try {
        const json = await getJson(`/profile-diff?source=${encodeURIComponent(source)}&target=${encodeURIComponent(target)}`)
        patch({ busyKey: '', diffData: json })
      } catch (err) {
        patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Profile diff failed', store.lang) })
      }
    }

    async function syncDiffSections(source, target) {
      const sections = Object.keys(store.syncSections).filter((k) => store.syncSections[k])
      const json = await postAction(
        '/profile-sync',
        { source, target, sections },
        'sync-merge',
        (r, t) =>
          store.lang === 'en'
            ? t.syncDoneToast(source, target, r.changeCount || 0)
            : (r.restartHint || t.syncDoneToast(source, target, r.changeCount || 0)),
      )
      if (json) {
        patch({ routingLoaded: false, opsLoaded: false })
        fetchProfileDiff(source, target)
      }
    }

    function SvgIcon(props) {
      const size = props.size || 15
      return h(
        'svg',
        {
          width: size,
          height: size,
          viewBox: '0 0 24 24',
          fill: 'none',
          stroke: 'currentColor',
          strokeWidth: 2,
          strokeLinecap: 'round',
          strokeLinejoin: 'round',
          className: props.className || undefined,
          'aria-hidden': 'true',
        },
        props.children,
      )
    }

    function GuardIcon(props) {
      return h(
        SvgIcon,
        props,
        h('path', { d: 'M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z' }),
        h('path', { d: 'm9 12 2 2 4-4' }),
      )
    }

    function RefreshIcon(props) {
      return h(
        SvgIcon,
        props,
        h('path', { d: 'M21 12a9 9 0 0 0-9-9 9.75 9.75 0 0 0-6.74 2.74L3 8' }),
        h('path', { d: 'M3 3v5h5' }),
        h('path', { d: 'M3 12a9 9 0 0 0 9 9 9.75 9.75 0 0 0 6.74-2.74L21 16' }),
        h('path', { d: 'M16 16h5v5' }),
      )
    }

    function SearchIcon(props) {
      return h(
        SvgIcon,
        props,
        h('circle', { cx: 11, cy: 11, r: 7 }),
        h('path', { d: 'm20 20-3.5-3.5' }),
      )
    }

    function ChevronIcon(props) {
      return h(
        SvgIcon,
        { size: props.size || 13 },
        h('path', { d: 'm6 9 6 6 6-6' }),
      )
    }

    function ExternalIcon(props) {
      return h(
        SvgIcon,
        props,
        h('path', { d: 'M15 3h6v6' }),
        h('path', { d: 'M10 14 21 3' }),
        h('path', { d: 'M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6' }),
      )
    }

    function CheckCircleIcon(props) {
      return h(
        SvgIcon,
        props,
        h('circle', { cx: 12, cy: 12, r: 9 }),
        h('path', { d: 'm9 12 2 2 4-4' }),
      )
    }

    function LockIcon(props) {
      return h(
        SvgIcon,
        props,
        h('rect', { x: 4, y: 11, width: 16, height: 10, rx: 2 }),
        h('path', { d: 'M7 11V7a5 5 0 0 1 10 0v4' }),
      )
    }

    class GuardErrorBoundary extends React.Component {
      constructor(props) {
        super(props)
        this.state = { error: null }
      }
      static getDerivedStateFromError(error) {
        return { error }
      }
      render() {
        if (this.state.error) {
          return h(
            'div',
            { className: 'dshg-wrap' },
            h(
              'div',
              { className: 'dshg-error' },
              `DSH Companion Error: ${String(this.state.error.message || this.state.error)}`,
            ),
          )
        }
        return this.props.children
      }
    }

    function formatTimeShort(value) {
      if (!value) return '--'
      try {
        const d = typeof value === 'number' ? new Date(value) : new Date(String(value))
        if (Number.isNaN(d.getTime())) return String(value).slice(0, 16)
        const now = new Date()
        const sameDay =
          d.getFullYear() === now.getFullYear() &&
          d.getMonth() === now.getMonth() &&
          d.getDate() === now.getDate()
        const hh = String(d.getHours()).padStart(2, '0')
        const mm = String(d.getMinutes()).padStart(2, '0')
        if (sameDay) return `${hh}:${mm}`
        return `${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')} ${hh}:${mm}`
      } catch {
        return String(value).slice(0, 16)
      }
    }

    function BoundaryDisclosure(props) {
      const { summary, p1, p2, isWin, installerUrl, releaseUrl, t } = props
      return h(
        'details',
        { className: 'dshg-boundary' },
        h(
          'summary',
          null,
          h('span', null, summary),
          h(ChevronIcon, { size: 13 }),
        ),
        h(
          'div',
          { className: 'dshg-boundary-body' },
          h('div', null, p1),
          h('div', null, p2),
          isWin
            ? h(
                'div',
                { className: 'dshg-boundary-links' },
                h(
                  'a',
                  { href: installerUrl, target: '_blank', rel: 'noopener noreferrer' },
                  t.desktopWinLink,
                ),
                h(
                  'a',
                  { href: releaseUrl, target: '_blank', rel: 'noopener noreferrer' },
                  t.desktopReleaseLink,
                ),
              )
            : h('div', { style: { opacity: 0.85 } }, t.desktopNonWinNote),
        ),
      )
    }

    function ToggleSwitch(props) {
      const { on, disabled, busy, onToggle, title } = props
      return h(
        'button',
        {
          type: 'button',
          role: 'switch',
          'aria-checked': Boolean(on),
          'aria-label': title,
          className: 'dshg-switch',
          'data-on': Boolean(on) ? 'true' : 'false',
          disabled: Boolean(disabled || busy),
          onClick: onToggle,
        },
        h('span', { className: 'dshg-switch-thumb' }),
      )
    }

    function GuardPanelInner(props) {
      ensureStyles()
      const state = useStore()
      const t = COPY[state.lang] || COPY.zh

      React.useEffect(() => {
        if (!store.data && !store.loading) {
          fetchOverview(false)
        }
      }, [])

      React.useEffect(() => {
        if (!state.data) return
        const prof = state.data.activeProfile || (state.data.health && state.data.health.activeProfile) || 'web'
        if (state.tab === 'plugins' && !state.scenesLoaded && !state.busyKey) {
          fetchScenes(prof)
        } else if (state.tab === 'creds' && !state.routingLoaded && !state.busyKey) {
          fetchRouting(prof)
        } else if (state.tab === 'ops' && !state.opsLoaded && !state.busyKey) {
          fetchOpsBundle()
        }
      }, [state.data, state.tab, state.scenesLoaded, state.routingLoaded, state.opsLoaded])

      const data = state.data
      const health = (data && data.health) || null
      const snapshots = (data && data.snapshots) || (health && health.snapshots) || { total: 0, snapshots: [] }
      const guard = (health && health.guard) || { installed: false }
      const isWin = ((data && data.platform) || (health && health.platform) || '') === 'win32'
      const installerUrl = (data && data.installerUrl) || INSTALLER_FALLBACK
      const releaseUrl = (data && data.releaseUrl) || RELEASE_FALLBACK
      const repoUrl = (data && data.repoUrl) || REPO_FALLBACK

      const activeProfile = (data && data.activeProfile) || (health && health.activeProfile) || 'web'
      const profileLabel = (name) => (name === 'desktop' ? t.desktopTrack : t.webTrack)

      const currentProf =
        (health && health.profiles && health.profiles[activeProfile]) ||
        (health && health.profile) || {
          exists: false,
          totalDependencies: 0,
          thirdPartyCount: 0,
          mcpCount: 0,
          disabledEntryCount: 0,
          brokenLinkCount: 0,
          brokenLinks: [],
        }
      const credentials = (health && health.credentials) || { present: false, count: 0, keys: [] }
      const providers = Array.isArray(health && health.providers) ? health.providers : []
      const issues = Array.isArray(health && health.issues) ? health.issues : []
      const healthy = health ? Boolean(health.healthy) : true

      const activeExtProfile = activeProfile
      const extTrack = (health && health.extensions && health.extensions[activeProfile]) || {
        plugins: [], mcpServers: [],
      }

      const query = state.search.trim().toLowerCase()
      const filteredMcps = extTrack.mcpServers.filter((m) =>
        !query ||
        String(m.serverName || '').toLowerCase().includes(query) ||
        String(m.id || '').toLowerCase().includes(query),
      )
      const filteredPlugins = extTrack.plugins.filter((p) =>
        !query ||
        String(p.name || '').toLowerCase().includes(query) ||
        String(p.primaryId || '').toLowerCase().includes(query),
      )

      const totalExtCount = (currentProf.thirdPartyCount || 0) + (currentProf.mcpCount || 0)
      const credsSummaryVal = `${credentials.count || 0} / ${providers.length}`
      const brokenLinks = Array.isArray(currentProf.brokenLinks) ? currentProf.brokenLinks : []
      const totalBrokenLinks = currentProf.brokenLinkCount || brokenLinks.length || 0

      const contextAudit = (health && health.contextAudit) || {
        profiles: [],
        skills: { total: 0, writableCount: 0, modelVisibleCount: 0, userInvocableCount: 0, skills: [] },
        recommendations: [],
      }
      const ctxProfiles = Array.isArray(contextAudit.profiles) ? contextAudit.profiles : []
      const activeCtxProfile =
        ctxProfiles.find((p) => p.profile === activeProfile) ||
        ctxProfiles[0] || {
          profile: activeProfile,
          level: 'light',
          estimatedBaseTokens: 0,
          enabledPlugins: 0,
          totalThirdPartyPlugins: 0,
          enabledMcps: 0,
          totalMcps: 0,
          modelVisibleSkills: 0,
          prompts: { files: [], alwaysInjectedBytes: 0, alwaysInjectedTokens: 0 },
        }
      const levelLabel = (lv) =>
        lv === 'heavy' ? t.contextLevelHeavy : lv === 'moderate' ? t.contextLevelModerate : t.contextLevelLight
      const levelTone = (lv) => (lv === 'heavy' ? 'warn' : lv === 'moderate' ? 'blue' : 'ok')
      const auditLog = Array.isArray(health && health.auditLog) ? health.auditLog : []

      const skillQuery = state.skillSearch.trim().toLowerCase()
      const allSkills = Array.isArray(contextAudit.skills && contextAudit.skills.skills) ? contextAudit.skills.skills : []
      const filteredSkills = allSkills.filter((sk) =>
        !skillQuery ||
        String(sk.name || '').toLowerCase().includes(skillQuery) ||
        String(sk.sourceLabel || '').toLowerCase().includes(skillQuery) ||
        String(sk.description || '').toLowerCase().includes(skillQuery),
      )

      const renderOverviewTab = () =>
        h(
          'div',
          { className: 'dshg-tab-body' },
          totalBrokenLinks > 0
            ? h(
                'div',
                { className: 'dshg-card', style: { borderColor: 'var(--dshg-warn-border)' } },
                h(
                  'div',
                  { className: 'dshg-sec-head' },
                  h('span', null, `${t.brokenLabel} (${totalBrokenLinks})`),
                  h(
                    'div',
                    { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
                    h(
                      'button',
                      {
                        type: 'button',
                        className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                        disabled: Boolean(state.busyKey),
                        onClick: () =>
                          postAction(
                            '/repair-links',
                            { target: activeProfile },
                            `repair-${activeProfile}`,
                            (res) => (res && res.message) || `${profileLabel(activeProfile)} 断链处理完成：修复 ${res.repairedCount}，未解析 ${res.unresolvableCount}`,
                          ),
                      },
                      state.busyKey === `repair-${activeProfile}` ? t.repairingBtn : `${t.repairLinksBtn} (${profileLabel(activeProfile)})`,
                    ),
                  ),
                ),
                h(
                  'div',
                  { className: 'dshg-pills' },
                  ...brokenLinks.map((b, i) => h('span', { key: `${b.name}-${i}`, className: 'dshg-pill' }, b.name)),
                ),
              )
            : null,

          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, `${t.secProfiles} · ${profileLabel(activeProfile)}`),
              h(
                'span',
                { className: 'dshg-badge', 'data-tone': currentProf.exists ? 'ok' : 'muted' },
                currentProf.exists ? t.present : t.absent,
              ),
            ),
            h('div', { className: 'dshg-row' }, h('span', { style: { color: 'var(--dshg-text-3)' } }, t.depsLabel), h('span', { className: 'dshg-mono' }, String(currentProf.totalDependencies || 0))),
            h('div', { className: 'dshg-row' }, h('span', { style: { color: 'var(--dshg-text-3)' } }, t.thirdPartyLabel), h('span', { className: 'dshg-mono' }, String(currentProf.thirdPartyCount || 0))),
            h('div', { className: 'dshg-row' }, h('span', { style: { color: 'var(--dshg-text-3)' } }, t.mcpLabel), h('span', { className: 'dshg-mono' }, String(currentProf.mcpCount || 0))),
            h('div', { className: 'dshg-row' }, h('span', { style: { color: 'var(--dshg-text-3)' } }, t.disabledLabel), h('span', { className: 'dshg-mono' }, String(currentProf.disabledEntryCount || 0))),
          ),

          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, `${t.contextCardTitle} (${profileLabel(activeCtxProfile.profile)})`),
              h(
                'span',
                { className: 'dshg-badge', 'data-tone': levelTone(activeCtxProfile.level) },
                `${levelLabel(activeCtxProfile.level)} · ${t.contextTokens(activeCtxProfile.estimatedBaseTokens || 0)}`,
              ),
            ),
            h(
              'div',
              { className: 'dshg-sec-sub' },
              t.contextStatsLine(
                activeCtxProfile.enabledPlugins || 0,
                activeCtxProfile.enabledMcps || 0,
                activeCtxProfile.modelVisibleSkills || 0,
              ),
            ),
            h(
              'div',
              { className: 'dshg-actions' },
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm',
                  onClick: () => patch({ tab: 'context' }),
                },
                t.quickGoContext,
              ),
            ),
          ),

          data && (data.routingSummary || data.baselineSummary)
            ? h(
                'div',
                { className: 'dshg-card' },
                h(
                  'div',
                  { className: 'dshg-sec-head' },
                  h('span', null, t.overviewPhase3Title),
                  data.baselineSummary
                    ? h(
                        'span',
                        {
                          className: 'dshg-badge',
                          'data-tone':
                            data.baselineSummary.highCount > 0
                              ? 'warn'
                              : data.baselineSummary.warnCount > 0
                                ? 'blue'
                                : 'ok',
                        },
                        translatePosture(data.baselineSummary.posture, t),
                      )
                    : null,
                ),
                data.routingSummary
                  ? h(
                      'div',
                      { className: 'dshg-sec-sub' },
                      t.overviewRoutingLine(
                        data.routingSummary.providerCount || 0,
                        data.routingSummary.activeModels || 0,
                        data.routingSummary.totalModels || 0,
                        data.routingSummary.orphanCredentialCount || 0,
                      ),
                    )
                  : null,
                data.baselineSummary
                  ? h(
                      'div',
                      { className: 'dshg-sec-sub' },
                      t.overviewBaselineLine(
                        translatePosture(data.baselineSummary.posture, t),
                        data.baselineSummary.highCount || 0,
                        data.baselineSummary.warnCount || 0,
                      ),
                    )
                  : null,
                data.contractSummary
                  ? h(
                      'div',
                      { className: 'dshg-sec-sub' },
                      t.overviewContractLine(
                        data.contractSummary.pendingPlans || 0,
                        data.contractSummary.openTickets || 0,
                      ),
                    )
                  : null,
                h(
                  'div',
                  { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      onClick: () => patch({ tab: 'creds' }),
                    },
                    t.quickGoModels,
                  ),
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      onClick: () => patch({ tab: 'ops' }),
                    },
                    t.quickGoOps,
                  ),
                ),
              )
            : null,

          issues.length > 0
            ? h(
                'div',
                { className: 'dshg-card' },
                h('div', { className: 'dshg-sec-head' }, h('span', null, t.warningsTitle)),
                h(
                  'div',
                  { className: 'dshg-list' },
                  ...issues.map((msg, idx) =>
                    h('div', { key: idx, className: 'dshg-item', style: { fontSize: 11.5 } }, translateIssueText(msg, state.lang)),
                  ),
                ),
              )
            : h(
                'div',
                { className: 'dshg-card' },
                h(
                  'div',
                  { className: 'dshg-item-row' },
                  h(
                    'div',
                    { className: 'dshg-item-main' },
                    h(
                      'div',
                      { className: 'dshg-item-title' },
                      h(CheckCircleIcon, { size: 14, className: undefined }),
                      h('span', null, t.allHealthyTitle),
                    ),
                    h('div', { className: 'dshg-sec-sub' }, t.allHealthySub),
                  ),
                ),
                h(
                  'div',
                  { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                      disabled: Boolean(state.busyKey),
                      onClick: () =>
                        postAction(
                          '/snapshots/create',
                          { target: activeProfile, reason: t.snapQuickReason(activeProfile) },
                          'quick-snap',
                          (res, copy) => copy.snapCreatedToast(res.snapshot.id),
                        ),
                    },
                    state.busyKey === 'quick-snap' ? t.snapCreating : t.quickSnapWeb,
                  ),
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      onClick: () => patch({ tab: 'plugins' }),
                    },
                    t.quickGoPlugins,
                  ),
                ),
              ),
        )

      const syncSource = state.syncSource || activeProfile
      const syncTarget = state.syncTarget || (syncSource === 'desktop' ? 'web' : 'desktop')
      const scenesList = Array.isArray(state.scenesData && state.scenesData.scenes) ? state.scenesData.scenes : []

      const renderPluginsTab = () =>
        h(
          'div',
          { className: 'dshg-tab-body' },
          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, t.scenesTitle),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm',
                  onClick: () => patch({ showSaveScene: !state.showSaveScene }),
                },
                state.showSaveScene ? t.closeBtn : t.scenesSaveCurrent,
              ),
            ),
            h('div', { className: 'dshg-sec-sub' }, t.scenesSub),
            state.showSaveScene
              ? h(
                  'div',
                  { className: 'dshg-drawer' },
                  h(
                    'div',
                    { className: 'dshg-drawer-row' },
                    h('input', {
                      type: 'text',
                      className: 'dshg-input',
                      value: state.draftSceneId,
                      placeholder: t.scenesIdPlaceholder,
                      onChange: (e) => patch({ draftSceneId: e.target.value }),
                    }),
                    h('input', {
                      type: 'text',
                      className: 'dshg-input',
                      value: state.draftSceneName,
                      placeholder: t.scenesNamePlaceholder,
                      onChange: (e) => patch({ draftSceneName: e.target.value }),
                    }),
                    h(
                      'button',
                      {
                        type: 'button',
                        className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                        disabled: Boolean(state.busyKey || !state.draftSceneId.trim()),
                        onClick: () => saveSceneAction(activeExtProfile),
                      },
                      t.scenesSaveBtn,
                    ),
                  ),
                )
              : null,
            scenesList.length > 0
              ? h(
                  'div',
                  { className: 'dshg-list' },
                  ...scenesList.map((sc) => {
                    const scMeta = translateSceneMeta(sc, state.lang)
                    return h(
                      'div',
                      { key: sc.id, className: 'dshg-item' },
                      h(
                        'div',
                        { className: 'dshg-scene-row' },
                        h(
                          'div',
                          { className: 'dshg-item-main' },
                          h(
                            'div',
                            { className: 'dshg-item-title' },
                            h('span', null, scMeta.name),
                            h('span', { className: 'dshg-pill' }, sc.builtin ? t.scenesBuiltinTag : t.scenesCustomTag),
                            h(
                              'span',
                              { className: 'dshg-badge', 'data-tone': sc.alreadyAligned ? 'ok' : 'blue' },
                              sc.alreadyAligned ? t.scenesAligned : t.scenesChangesCount(sc.totalChanges),
                            ),
                          ),
                          scMeta.description ? h('div', { className: 'dshg-sec-sub' }, scMeta.description) : null,
                        ),
                        h(
                          'div',
                          { className: 'dshg-actions' },
                          h(
                            'button',
                            {
                              type: 'button',
                              className: 'dshg-btn dshg-btn-sm',
                              disabled: Boolean(state.busyKey),
                              onClick: () => previewScene(sc.id, activeExtProfile),
                            },
                            t.scenesPreviewBtn,
                          ),
                          h(
                            'button',
                            {
                              type: 'button',
                              className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                              disabled: Boolean(state.busyKey || sc.alreadyAligned),
                              onClick: () => applySceneAction(sc.id, activeExtProfile),
                            },
                            t.scenesApplyBtn,
                          ),
                          !sc.builtin
                            ? h(
                                'button',
                                {
                                  type: 'button',
                                  className: 'dshg-btn dshg-btn-sm',
                                  disabled: Boolean(state.busyKey),
                                  onClick: () => deleteSceneAction(sc.id, activeExtProfile),
                                },
                                t.scenesDeleteBtn,
                              )
                            : null,
                        ),
                      ),
                    )
                  }),
                )
              : null,
            state.scenePreview
              ? h(
                  'div',
                  { className: 'dshg-preview-box' },
                  h(
                    'div',
                    { className: 'dshg-row' },
                    h(
                      'strong',
                      { style: { fontSize: 11.5 } },
                      t.scenesPreviewHeader(
                        state.scenePreview.scene ? translateSceneMeta(state.scenePreview.scene, state.lang).name : '',
                        (state.scenePreview.pluginChanges || []).length,
                        (state.scenePreview.mcpChanges || []).length,
                        (state.scenePreview.skillChanges || []).length,
                      ),
                    ),
                    h(
                      'button',
                      {
                        type: 'button',
                        className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                        disabled: Boolean(state.busyKey || state.scenePreview.totalChanges === 0),
                        onClick: () => applySceneAction(state.scenePreview.scene.id, activeExtProfile),
                      },
                      t.scenesConfirmApply,
                    ),
                  ),
                  ...[
                    ...(state.scenePreview.pluginChanges || []).map((c) => {
                      const onTxt = state.lang === 'en' ? 'On' : '开'
                      const offTxt = state.lang === 'en' ? 'Off' : '关'
                      const label = state.lang === 'en' ? 'Plugin' : '插件'
                      return `${label} ${c.name}: ${c.currentEnabled ? onTxt : offTxt} -> ${c.targetEnabled ? onTxt : offTxt}`
                    }),
                    ...(state.scenePreview.mcpChanges || []).map((c) => {
                      const onTxt = state.lang === 'en' ? 'On' : '开'
                      const offTxt = state.lang === 'en' ? 'Off' : '关'
                      return `MCP ${c.serverName}: ${c.currentEnabled ? onTxt : offTxt} -> ${c.targetEnabled ? onTxt : offTxt}`
                    }),
                    ...(state.scenePreview.skillChanges || []).map((c) => {
                      const onTxt = state.lang === 'en' ? 'On' : '开'
                      const offTxt = state.lang === 'en' ? 'Off' : '关'
                      const label = state.lang === 'en' ? 'Skill' : '技能'
                      return `${label} ${c.name}: ${c.currentModelVisible ? onTxt : offTxt} -> ${c.targetModelVisible ? onTxt : offTxt}`
                    }),
                  ]
                    .slice(0, 12)
                    .map((line, i) => h('div', { key: `${i}-${line}`, className: 'dshg-mono' }, line)),
                )
              : null,
          ),

          h(
            'div',
            { className: 'dshg-toolbar' },
            h(
              'div',
              { className: 'dshg-search-wrap' },
              h('span', { className: 'dshg-search-ico' }, h(SearchIcon, { size: 13 })),
              h('input', {
                type: 'search',
                className: 'dshg-input with-ico',
                value: state.search,
                placeholder: t.searchPlaceholder,
                onChange: (e) => patch({ search: e.target.value }),
              }),
            ),
          ),

          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, `${t.mcpSectionTitle} (${filteredMcps.length})`),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm',
                  disabled: Boolean(state.busyKey || filteredMcps.length === 0),
                  onClick: () => probeMcpsForProfile(activeExtProfile),
                },
                state.busyKey === 'probe-mcp' ? t.mcpProbingBtn : t.mcpProbeBtn,
              ),
            ),
            filteredMcps.length > 0
              ? h(
                  'div',
                  { className: 'dshg-list' },
                  ...filteredMcps.map((m) => {
                    const probe = state.mcpProbes[`${activeExtProfile}:${m.id}`] || null
                    const probeTone = probe
                      ? probe.status === 'disabled' || probe.status === 'remote_skipped'
                        ? 'muted'
                        : probe.healthy
                          ? 'ok'
                          : 'warn'
                      : null
                    const editingTimeout = state.editMcpId === m.id

                    return h(
                      'div',
                      { key: m.id, className: 'dshg-item' },
                      h(
                        'div',
                        { className: 'dshg-item-row' },
                        h(
                          'div',
                          { className: 'dshg-item-main' },
                          h(
                            'div',
                            { className: 'dshg-item-title' },
                            h('span', null, m.serverName),
                            h('span', { className: 'dshg-pill' }, m.transport),
                            h('span', { className: 'dshg-pill' }, `${m.toolCallTimeoutMs || 60000}ms`),
                            probe
                              ? h(
                                  'span',
                                  { className: 'dshg-badge', 'data-tone': probeTone, title: probe.detail },
                                  probe.status === 'reachable'
                                    ? `${probe.latencyMs}ms OK`
                                    : probe.status,
                                )
                              : null,
                          ),
                          h('div', { className: 'dshg-mono' }, m.command || m.url || m.id),
                          probe && !probe.healthy
                            ? h('div', { style: { fontSize: 10.5, color: '#d97706' } }, probe.detail)
                            : null,
                        ),
                        h(
                          'div',
                          { className: 'dshg-actions' },
                          h(
                            'button',
                            {
                              type: 'button',
                              className: 'dshg-btn dshg-btn-sm',
                              onClick: () =>
                                patch({
                                  editMcpId: editingTimeout ? '' : m.id,
                                  draftMcpTimeout: String(m.toolCallTimeoutMs || 60000),
                                }),
                            },
                            editingTimeout ? t.closeBtn : t.mcpTimeoutBtn,
                          ),
                          h(ToggleSwitch, {
                            on: m.enabled,
                            busy: state.busyKey === `toggle-${m.id}`,
                            title: m.serverName,
                            onToggle: () =>
                              postAction(
                                '/toggle-entry',
                                { target: activeExtProfile, id: m.id, disabled: m.enabled },
                                `toggle-${m.id}`,
                                (res) => res.restartHint,
                              ),
                          }),
                        ),
                      ),
                      editingTimeout
                        ? h(
                            'div',
                            { className: 'dshg-drawer' },
                            h('div', { className: 'dshg-sec-sub' }, t.mcpTimeoutHint),
                            h(
                              'div',
                              { className: 'dshg-drawer-row' },
                              h('input', {
                                type: 'number',
                                min: 5000,
                                max: 600000,
                                step: 5000,
                                className: 'dshg-input',
                                value: state.draftMcpTimeout,
                                onChange: (e) => patch({ draftMcpTimeout: e.target.value }),
                              }),
                              h(
                                'button',
                                {
                                  type: 'button',
                                  className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                                  disabled: Boolean(state.busyKey),
                                  onClick: async () => {
                                    const ms = Number(state.draftMcpTimeout)
                                    const res = await postAction(
                                      '/mcp/timeout',
                                      { target: activeExtProfile, id: m.id, timeoutMs: ms },
                                      `timeout-${m.id}`,
                                      (r, copy) => copy.mcpTimeoutToast(m.serverName, r.toolCallTimeoutMs),
                                    )
                                    if (res && res.ok) patch({ editMcpId: '' })
                                  },
                                },
                                t.mcpTimeoutSave,
                              ),
                            ),
                          )
                        : null,
                    )
                  }),
                )
              : h('div', { className: 'dshg-sec-sub' }, t.mcpEmpty),
          ),

          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, t.pluginsSectionTitle),
              h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, t.badgeAllCount(filteredPlugins.length, extTrack.plugins.length)),
            ),
            filteredPlugins.length > 0
              ? h(
                  'div',
                  { className: 'dshg-list' },
                  ...filteredPlugins.map((p) =>
                    h(
                      'div',
                      { key: p.name, className: 'dshg-item' },
                      h(
                        'div',
                        { className: 'dshg-item-row' },
                        h(
                          'div',
                          { className: 'dshg-item-main' },
                          h(
                            'div',
                            { className: 'dshg-item-title' },
                            h('span', null, p.name),
                            p.isSelf
                              ? h('span', { className: 'dshg-badge', 'data-tone': 'blue' }, t.badgeSelf)
                              : p.isCore
                                ? h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, t.badgeCore)
                                : h('span', { className: 'dshg-badge', 'data-tone': p.enabled ? 'ok' : 'warn' }, p.enabled ? t.badgeEnabled : t.badgeDisabled),
                          ),
                          h('div', { className: 'dshg-mono' }, `${p.primaryId}${p.version ? ` · v${p.version}` : ''}`),
                        ),
                        h(ToggleSwitch, {
                          on: p.enabled,
                          disabled: !p.canToggle,
                          busy: state.busyKey === `toggle-${p.primaryId}`,
                          title: p.name,
                          onToggle: () =>
                            postAction(
                              '/toggle-entry',
                              { target: activeExtProfile, id: p.primaryId, disabled: p.enabled },
                              `toggle-${p.primaryId}`,
                              (res) => res.restartHint,
                            ),
                        }),
                      ),
                    ),
                  ),
                )
              : h('div', { className: 'dshg-sec-sub' }, t.pluginsEmpty),
          ),

          h(BoundaryDisclosure, {
            summary: t.boundaryPluginsSummary,
            p1: t.boundaryPluginsP1,
            p2: t.boundaryPluginsP2,
            isWin,
            installerUrl,
            releaseUrl,
            t,
          }),
        )

      const renderContextTab = () =>
        h(
          'div',
          { className: 'dshg-tab-body' },
          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, `${t.contextCardTitle} (${profileLabel(activeCtxProfile.profile)})`),
              h(
                'span',
                { className: 'dshg-badge', 'data-tone': levelTone(activeCtxProfile.level) },
                `${levelLabel(activeCtxProfile.level)} · ${t.contextTokens(activeCtxProfile.estimatedBaseTokens || 0)}`,
              ),
            ),
            h(
              'div',
              { className: 'dshg-sec-sub' },
              t.contextStatsLine(
                activeCtxProfile.enabledPlugins || 0,
                activeCtxProfile.enabledMcps || 0,
                activeCtxProfile.modelVisibleSkills || 0,
              ),
            ),
            h(
              'div',
              { className: 'dshg-list' },
              ...(contextAudit.recommendations || []).map((rec, idx) =>
                h('div', { key: idx, className: 'dshg-item', style: { fontSize: 11 } }, translateContextRec(rec, state.lang)),
              ),
            ),
          ),

          h(
            'div',
            { className: 'dshg-card' },
            h('div', { className: 'dshg-sec-head' }, h('span', null, t.contextPromptsTitle)),
            h(
              'div',
              { className: 'dshg-list' },
              ...((activeCtxProfile.prompts && activeCtxProfile.prompts.files) || []).map((f) =>
                h(
                  'div',
                  { key: f.id, className: 'dshg-row' },
                  h('span', { className: 'dshg-mono' }, translatePromptLabel(f.label, state.lang)),
                  h(
                    'span',
                    { className: 'dshg-badge', 'data-tone': f.exists ? 'muted' : 'ok' },
                    f.exists ? t.promptsBytes(f.bytes, f.estTokens) : t.absent,
                  ),
                ),
              ),
            ),
          ),

          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, t.contextSkillsTitle),
              h(
                'span',
                { className: 'dshg-badge', 'data-tone': 'blue' },
                t.badgeAllCount(contextAudit.skills?.modelVisibleCount || 0, contextAudit.skills?.total || 0),
              ),
            ),
            h(
              'div',
              { className: 'dshg-search-wrap' },
              h('span', { className: 'dshg-search-ico' }, h(SearchIcon, { size: 13 })),
              h('input', {
                type: 'search',
                className: 'dshg-input with-ico',
                value: state.skillSearch,
                placeholder: t.contextSkillSearch,
                onChange: (e) => patch({ skillSearch: e.target.value }),
              }),
            ),
            filteredSkills.length > 0
              ? h(
                  'div',
                  { className: 'dshg-list' },
                  ...filteredSkills.map((sk) =>
                    h(
                      'div',
                      { key: sk.id, className: 'dshg-item' },
                      h(
                        'div',
                        { className: 'dshg-item-row' },
                        h(
                          'div',
                          { className: 'dshg-item-main' },
                          h(
                            'div',
                            { className: 'dshg-item-title' },
                            h('span', null, sk.name),
                            h('span', { className: 'dshg-pill' }, translateSkillSource(sk.sourceLabel, state.lang)),
                            h('span', { className: 'dshg-pill' }, `~${sk.estTokens} tok`),
                            !sk.writable
                              ? h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, t.skillReadOnly)
                              : null,
                          ),
                          sk.description ? h('div', { className: 'dshg-sec-sub' }, sk.description) : null,
                        ),
                      ),
                      sk.writable
                        ? h(
                            'div',
                            { className: 'dshg-actions', style: { justifyContent: 'space-between', marginTop: 2 } },
                            h(
                              'div',
                              { className: 'dshg-actions' },
                              h('span', { className: 'dshg-sec-sub' }, t.skillModelVis),
                              h(ToggleSwitch, {
                                on: sk.modelVisible,
                                busy: state.busyKey === `skill-${sk.id}`,
                                title: `${sk.name} model visibility`,
                                onToggle: () =>
                                  postAction(
                                    '/skills/toggle',
                                    { skillId: sk.id, modelVisible: !sk.modelVisible, fingerprint: sk.fingerprint },
                                    `skill-${sk.id}`,
                                    (_r, copy) => copy.skillModelToast(sk.name),
                                  ),
                              }),
                            ),
                            h(
                              'div',
                              { className: 'dshg-actions' },
                              h('span', { className: 'dshg-sec-sub' }, t.skillCmdVis),
                              h(ToggleSwitch, {
                                on: sk.userInvocable,
                                busy: state.busyKey === `skill-${sk.id}`,
                                title: `${sk.name} command visibility`,
                                onToggle: () =>
                                  postAction(
                                    '/skills/toggle',
                                    { skillId: sk.id, userInvocable: !sk.userInvocable, fingerprint: sk.fingerprint },
                                    `skill-${sk.id}`,
                                    (_r, copy) => copy.skillCmdToast(sk.name),
                                  ),
                              }),
                            ),
                          )
                        : null,
                    ),
                  ),
                )
              : h('div', { className: 'dshg-sec-sub' }, t.contextSkillsEmpty),
          ),
        )

      const renderCredsTab = () => {
        const routingData = state.routingData
        const routingMap = new Map()
        if (routingData && Array.isArray(routingData.providers)) {
          for (const rp of routingData.providers) routingMap.set(rp.id, rp)
        }
        const orphanKeySet = new Set(
          routingData && Array.isArray(routingData.orphanCredentialKeys)
            ? routingData.orphanCredentialKeys.map((k) => k.key)
            : [],
        )
        const displayProviders =
          routingData && Array.isArray(routingData.providers) && routingData.providers.length > 0
            ? routingData.providers
            : providers

        return h(
          'div',
          { className: 'dshg-tab-body' },
          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, t.providersTitle),
              h(
                'div',
                { className: 'dshg-actions' },
                h('span', { className: 'dshg-badge', 'data-tone': 'blue' }, String(displayProviders.length)),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    disabled: Boolean(state.busyKey),
                    onClick: () => fetchRouting(activeProfile),
                  },
                  t.refresh,
                ),
              ),
            ),
            displayProviders.length > 0
              ? h(
                  'div',
                  { className: 'dshg-list' },
                  ...displayProviders.map((prov) => {
                    const rp = routingMap.get(prov.id) || prov
                    const editingThis = Boolean(prov.apiKeyEnv && state.editProviderKey === prov.id)
                    const tuningThis = state.tuneProviderId === prov.id
                    const modelsOpen = state.modelsProviderId === prov.id
                    const statusTone = rp.status === 'error' ? 'warn' : rp.status === 'warn' ? 'warn' : 'ok'
                    const statusText =
                      rp.status === 'error'
                        ? t.routingHealthError
                        : rp.status === 'warn'
                          ? t.routingHealthWarn
                          : t.routingHealthOk
                    const provModels = Array.isArray(rp.models) ? rp.models : []
                    const activeModelCount =
                      rp.activeModelCount !== undefined ? rp.activeModelCount : provModels.length

                    return h(
                      'div',
                      { key: prov.id, className: 'dshg-item' },
                      h(
                        'div',
                        { className: 'dshg-item-row' },
                        h(
                          'div',
                          { className: 'dshg-item-main' },
                          h(
                            'div',
                            { className: 'dshg-item-title' },
                            h('span', null, prov.displayName || prov.id),
                            rp.status
                              ? h('span', { className: 'dshg-badge', 'data-tone': statusTone }, statusText)
                              : null,
                            h('span', { className: 'dshg-pill' }, rp.effectiveApi || prov.api || 'catalog'),
                            h('span', { className: 'dshg-pill' }, `${activeModelCount}/${provModels.length} ${t.modelsUnit}`),
                          ),
                          prov.baseURL ? h('div', { className: 'dshg-mono' }, prov.baseURL) : null,
                          h(
                            'div',
                            { className: 'dshg-pills', style: { marginTop: 2 } },
                            prov.apiKeyEnv
                              ? h(
                                  'span',
                                  { className: 'dshg-badge', 'data-tone': prov.keyConfigured ? 'ok' : 'warn' },
                                  `${prov.apiKeyEnv} · ${prov.keyConfigured ? t.keyReady : t.keyMissing}`,
                                )
                              : null,
                            rp.reasoning ? h('span', { className: 'dshg-pill' }, `reasoning=${rp.reasoning}`) : null,
                            rp.cacheRetention ? h('span', { className: 'dshg-pill' }, `cache=${rp.cacheRetention}`) : null,
                          ),
                        ),
                      ),
                      Array.isArray(rp.checks) && rp.checks.filter((c) => c.severity === 'error' || c.severity === 'warn').length > 0
                        ? h(
                            'div',
                            { className: 'dshg-drawer', style: { gap: 3 } },
                            ...rp.checks
                              .filter((c) => c.severity === 'error' || c.severity === 'warn')
                              .map((c, idx) =>
                                h(
                                  'div',
                                  { key: idx, style: { fontSize: 11, color: '#d97706' } },
                                  `[${translateSeverity(c.severity, t)}] ${translateRoutingCheck(c, rp, state.lang)}`,
                                ),
                              ),
                          )
                        : null,
                      h(
                        'div',
                        { className: 'dshg-actions', style: { flexWrap: 'wrap', marginTop: 2 } },
                        prov.apiKeyEnv
                          ? h(
                              'button',
                              {
                                type: 'button',
                                className: 'dshg-btn dshg-btn-sm',
                                onClick: () =>
                                  patch({
                                    editProviderKey: editingThis ? '' : prov.id,
                                    draftSecret: '',
                                  }),
                              },
                              editingThis ? t.closeBtn : prov.keyConfigured ? t.updateKeyBtn : t.setKeyBtn,
                            )
                          : null,
                        h(
                          'button',
                          {
                            type: 'button',
                            className: 'dshg-btn dshg-btn-sm',
                            onClick: () =>
                              patch({
                                tuneProviderId: tuningThis ? '' : prov.id,
                                draftReasoning: rp.reasoning || '',
                                draftCacheRetention: rp.cacheRetention || '',
                              }),
                          },
                          tuningThis ? t.routingCloseTuneBtn : t.routingTuneBtn,
                        ),
                        h(
                          'button',
                          {
                            type: 'button',
                            className: 'dshg-btn dshg-btn-sm',
                            onClick: () => patch({ modelsProviderId: modelsOpen ? '' : prov.id }),
                          },
                          modelsOpen ? t.routingHideModelsBtn : `${t.routingModelsBtn} (${provModels.length})`,
                        ),
                      ),
                      state.cardFeedback && state.cardFeedback[`prov:${prov.id}`]
                        ? h(
                            'div',
                            {
                              className: 'dshg-inline-feedback',
                              'data-tone': state.cardFeedback[`prov:${prov.id}`].tone,
                            },
                            state.cardFeedback[`prov:${prov.id}`].text,
                          )
                        : null,
                      editingThis
                        ? h(
                            'div',
                            { className: 'dshg-drawer' },
                            h(
                              'div',
                              { className: 'dshg-drawer-row' },
                              h('input', {
                                type: 'password',
                                className: 'dshg-input',
                                autoComplete: 'new-password',
                                value: state.draftSecret,
                                placeholder: t.keyPlaceholder,
                                onChange: (e) => patch({ draftSecret: e.target.value }),
                              }),
                              h(
                                'button',
                                {
                                  type: 'button',
                                  className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                                  disabled: Boolean(state.busyKey || !state.draftSecret.trim()),
                                  onClick: async () => {
                                    const secret = state.draftSecret
                                    patch({ draftSecret: '' })
                                    const res = await postAction(
                                      '/credential-key',
                                      { key: prov.apiKeyEnv, value: secret },
                                      `write-${prov.apiKeyEnv}`,
                                      (r, copy) => copy.keyWrittenToast(r.key),
                                      `prov:${prov.id}`,
                                    )
                                    if (res && res.ok) {
                                      patch({ editProviderKey: '' })
                                      fetchRouting(activeProfile)
                                    }
                                  },
                                },
                                state.busyKey === `write-${prov.apiKeyEnv}` ? t.writingKeyBtn : t.writeKeyBtn,
                              ),
                            ),
                          )
                        : null,
                      tuningThis
                        ? h(
                            'div',
                            { className: 'dshg-drawer' },
                            h(
                              'div',
                              { className: 'dshg-row' },
                              h('span', { className: 'dshg-sec-sub' }, t.routingReasoningLabel),
                              h(
                                'select',
                                {
                                  className: 'dshg-select',
                                  value: state.draftReasoning,
                                  onChange: (e) => patch({ draftReasoning: e.target.value }),
                                },
                                h('option', { value: '' }, t.routingDefaultOption),
                                ...['off', 'minimal', 'low', 'medium', 'high', 'xhigh', 'max'].map((lv) =>
                                  h('option', { key: lv, value: lv }, translateReasoningOpt(lv, state.lang)),
                                ),
                              ),
                            ),
                            h(
                              'div',
                              { className: 'dshg-row' },
                              h('span', { className: 'dshg-sec-sub' }, t.routingCacheLabel),
                              h(
                                'select',
                                {
                                  className: 'dshg-select',
                                  value: state.draftCacheRetention,
                                  onChange: (e) => patch({ draftCacheRetention: e.target.value }),
                                },
                                h('option', { value: '' }, t.routingDefaultOption),
                                ...['none', 'short', 'long'].map((cv) =>
                                  h('option', { key: cv, value: cv }, translateCacheOpt(cv, state.lang)),
                                ),
                              ),
                            ),
                            h(
                              'div',
                              { className: 'dshg-actions', style: { justifyContent: 'flex-end' } },
                              h(
                                'button',
                                {
                                  type: 'button',
                                  className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                                  disabled: Boolean(state.busyKey),
                                  onClick: () => saveProviderTuning(activeProfile, prov.id),
                                },
                                t.routingSaveTuneBtn,
                              ),
                            ),
                          )
                        : null,
                      modelsOpen
                        ? h(
                            'div',
                            { className: 'dshg-drawer' },
                            provModels.length > 0
                              ? provModels.map((m) =>
                                  h(
                                    'div',
                                    { key: m.id, className: 'dshg-row' },
                                    h(
                                      'div',
                                      { style: { display: 'flex', flexDirection: 'column', gap: 1, minWidth: 0 } },
                                      h('span', { className: 'dshg-mono' }, m.id),
                                      m.name && m.name !== m.id ? h('span', { className: 'dshg-sec-sub' }, m.name) : null,
                                    ),
                                    h(ToggleSwitch, {
                                      on: !m.disabled,
                                      busy: state.busyKey === `model-${prov.id}-${m.id}`,
                                      title: `${prov.id}/${m.id}`,
                                      onToggle: () =>
                                        toggleModelState(activeProfile, prov.id, m.id, !m.disabled),
                                    }),
                                  ),
                                )
                              : h('div', { className: 'dshg-sec-sub' }, t.routingModelsEmpty),
                          )
                        : null,
                    )
                  }),
                )
              : h('div', { className: 'dshg-sec-sub' }, t.providersEmpty),
          ),

          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, t.credsAuditTitle),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm',
                  onClick: () => patch({ showAddKey: !state.showAddKey, newKeySecret: '' }),
                },
                state.showAddKey ? t.closeBtn : t.addKeyToggle,
              ),
            ),
            h('div', { className: 'dshg-sec-sub' }, t.credsAuditSub),
            orphanKeySet.size > 0
              ? h('div', { className: 'dshg-inline-feedback', 'data-tone': 'warn' }, t.routingOrphanHint(orphanKeySet.size))
              : null,
            state.showAddKey
              ? h(
                  'div',
                  { className: 'dshg-drawer', style: { borderTop: 'none', paddingTop: 0 } },
                  h(
                    'select',
                    {
                      className: 'dshg-select',
                      value: '',
                      onChange: (e) => {
                        const val = e.target.value
                        if (val) patch({ newKeyName: val })
                      },
                    },
                    h('option', { value: '' }, t.presetSelectPlaceholder),
                    ...ENV_KEY_PRESETS.map((pr) =>
                      h('option', { key: pr.id, value: pr.envKey }, `${pr.label} (${pr.envKey})`),
                    ),
                  ),
                  h('input', {
                    type: 'text',
                    className: 'dshg-input',
                    value: state.newKeyName,
                    placeholder: t.envNameLabel,
                    onChange: (e) => patch({ newKeyName: e.target.value }),
                  }),
                  h(
                    'div',
                    { className: 'dshg-drawer-row' },
                    h('input', {
                      type: 'password',
                      className: 'dshg-input',
                      autoComplete: 'new-password',
                      value: state.newKeySecret,
                      placeholder: t.keyPlaceholder,
                      onChange: (e) => patch({ newKeySecret: e.target.value }),
                    }),
                    h(
                      'button',
                      {
                        type: 'button',
                        className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                        disabled: Boolean(state.busyKey || !state.newKeyName.trim() || !state.newKeySecret.trim()),
                        onClick: async () => {
                          const keyName = state.newKeyName.trim()
                          const secret = state.newKeySecret
                          patch({ newKeySecret: '' })
                          const res = await postAction(
                            '/credential-key',
                            { key: keyName, value: secret },
                            'write-custom-key',
                            (r, copy) => copy.keyWrittenToast(r.key),
                          )
                          if (res && res.ok) {
                            patch({ newKeyName: '', showAddKey: false })
                            fetchRouting(activeProfile)
                          }
                        },
                      },
                      state.busyKey === 'write-custom-key' ? t.writingKeyBtn : t.writeKeyBtn,
                    ),
                  ),
                )
              : null,
            credentials.keys && credentials.keys.length > 0
              ? h(
                  'div',
                  { className: 'dshg-list' },
                  ...credentials.keys.map((k) =>
                    h(
                      'div',
                      { key: k.key, className: 'dshg-item', style: { padding: '6px 9px' } },
                      h(
                        'div',
                        { className: 'dshg-item-row' },
                        h(
                          'span',
                          {
                            className: 'dshg-mono',
                            style: {
                              color: 'var(--dshg-text)',
                              fontWeight: 500,
                              display: 'inline-flex',
                              alignItems: 'center',
                              gap: 5,
                            },
                          },
                          k.protected ? h(LockIcon, { size: 12 }) : null,
                          k.key,
                        ),
                        h(
                          'div',
                          { className: 'dshg-actions' },
                          orphanKeySet.has(k.key)
                            ? h('span', { className: 'dshg-badge', 'data-tone': 'warn' }, t.routingOrphanTag)
                            : null,
                          k.protected
                            ? h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, t.credProtected)
                            : h(
                                'span',
                                { className: 'dshg-badge', 'data-tone': k.present ? 'ok' : 'blue' },
                                k.present ? t.credPresent : t.credEnvOnly,
                              ),
                        ),
                      ),
                    ),
                  ),
                )
              : h('div', { className: 'dshg-sec-sub' }, t.credsEmpty),
          ),

          h(BoundaryDisclosure, {
            summary: t.boundaryCredsSummary,
            p1: t.boundaryCredsP1,
            p2: t.boundaryCredsP2,
            isWin,
            installerUrl,
            releaseUrl,
            t,
          }),
        )
      }

      const renderSnapshotsTab = () =>
        h(
          'div',
          { className: 'dshg-tab-body' },
          h(
            'div',
            { className: 'dshg-toolbar' },
            h(
              'button',
              {
                type: 'button',
                className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                disabled: Boolean(state.busyKey),
                onClick: () =>
                  postAction(
                    '/snapshots/create',
                    { target: activeProfile, reason: t.snapManualReason(activeProfile) },
                    'snap-create',
                    (res, copy) => copy.snapCreatedToast(res.snapshot.id),
                  ),
              },
              state.busyKey === 'snap-create' ? t.snapCreating : t.snapCreateTargetBtn,
            ),
          ),

          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, t.kpiSnaps),
              h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, String(snapshots.total || 0)),
            ),
            snapshots.snapshots && snapshots.snapshots.length > 0
              ? h(
                  'div',
                  { className: 'dshg-list' },
                  ...snapshots.snapshots.map((s) => {
                    const expanded = Boolean(state.expandedSnaps[s.id])
                    const trackColor = s.target === 'desktop' ? '#f59e0b' : s.target === 'all' ? '#10b981' : '#3b82f6'
                    const fileStatusLabel = (st) =>
                      st === 'same' ? t.fileSame : st === 'modified' ? t.fileModified : st === 'missing_now' ? t.fileMissing : t.fileUnknown
                    const fileTone = (st) =>
                      st === 'same' ? 'ok' : st === 'modified' || st === 'missing_now' ? 'warn' : 'muted'

                    return h(
                      'div',
                      { key: s.id, className: 'dshg-item' },
                      h(
                        'div',
                        { className: 'dshg-item-row' },
                        h(
                          'div',
                          { className: 'dshg-item-main' },
                          h(
                            'div',
                            { className: 'dshg-item-title' },
                            h('span', { className: 'dshg-track-dot', style: { background: trackColor } }),
                            h('span', null, translateSnapshotReason(s.reason || s.id, state.lang)),
                            h('span', { className: 'dshg-pill' }, s.source === 'desktop' ? t.snapSourceDesktop : t.snapSourcePlugin),
                            s.pinned
                              ? h('span', { className: 'dshg-badge', 'data-tone': 'blue' }, translatePinLabel(s.pinLabel, state.lang) || t.snapPinnedBadge)
                              : null,
                          ),
                          h('div', { className: 'dshg-mono' }, `${s.target} · ${formatTimeShort(s.createdAt)} · ${t.filesUnit(s.itemCount)}`),
                        ),
                        h(
                          'span',
                          { className: 'dshg-badge', 'data-tone': s.changedCount > 0 ? 'warn' : 'ok' },
                          s.changedCount > 0 ? t.snapDiff(s.changedCount) : t.snapSame,
                        ),
                      ),
                      h(
                        'div',
                        { className: 'dshg-actions', style: { justifyContent: 'space-between', marginTop: 2, flexWrap: 'wrap' } },
                        h(
                          'div',
                          { className: 'dshg-actions' },
                          h(
                            'button',
                            {
                              type: 'button',
                              className: 'dshg-btn dshg-btn-sm',
                              onClick: () =>
                                patch({
                                  expandedSnaps: { ...state.expandedSnaps, [s.id]: !expanded },
                                }),
                            },
                            t.snapFilesToggle((s.files || []).length),
                          ),
                          s.source !== 'desktop'
                            ? h(
                                'button',
                                {
                                  type: 'button',
                                  className: 'dshg-btn dshg-btn-sm',
                                  disabled: Boolean(state.busyKey),
                                  onClick: () =>
                                    postAction(
                                      '/snapshots/pin',
                                      { snapshotId: s.id, pinned: !s.pinned, pinLabel: s.pinned ? '' : t.snapPinDefaultLabel },
                                      `pin-${s.id}`,
                                      (r, copy) => copy.snapPinnedToast(r.pinned),
                                    ),
                                },
                                s.pinned ? t.snapUnpinBtn : t.snapPinBtn,
                              )
                            : null,
                        ),
                        s.restorableCount > 0
                          ? h(
                              'button',
                              {
                                type: 'button',
                                className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                                disabled: Boolean(state.busyKey),
                                onClick: () =>
                                  postAction(
                                    '/snapshots/restore-config',
                                    { snapshotId: s.id },
                                    `restore-${s.id}`,
                                    (res, copy) => copy.snapRestoredToast(res.restoredFiles.length, res.preRestoreId),
                                  ),
                              },
                              state.busyKey === `restore-${s.id}` ? t.snapRestoring : t.snapRestoreBtn,
                            )
                          : h('span', { className: 'dshg-sec-sub' }, t.snapDesktopOnlyTip),
                      ),
                      expanded
                        ? h(
                            'div',
                            { className: 'dshg-drawer' },
                            s.files && s.files.length > 0
                              ? s.files.map((f) =>
                                  h(
                                    'div',
                                    { key: f.relPath || f.name, className: 'dshg-row' },
                                    h('span', { className: 'dshg-mono' }, f.relPath || f.name),
                                    h('span', { className: 'dshg-badge', 'data-tone': fileTone(f.status) }, fileStatusLabel(f.status)),
                                  ),
                                )
                              : h('div', { className: 'dshg-sec-sub' }, t.snapNoFiles),
                          )
                        : null,
                    )
                  }),
                )
              : h(
                  'div',
                  { className: 'dshg-empty' },
                  h('div', { style: { fontWeight: 600, fontSize: 12 } }, t.snapshotsEmpty),
                  h('div', { style: { fontSize: 11, lineHeight: 1.5 } }, t.snapshotsEmptyDesc),
                ),
          ),

          h(
            'details',
            { className: 'dshg-boundary' },
            h(
              'summary',
              null,
              h('span', null, t.auditSectionSummary(auditLog.length)),
              h(ChevronIcon, { size: 13 }),
            ),
            h(
              'div',
              { className: 'dshg-boundary-body' },
              auditLog.length > 0
                ? auditLog.map((entry, idx) =>
                    h(
                      'div',
                      { key: `${entry.ts}-${idx}`, className: 'dshg-row' },
                      h('span', { className: 'dshg-mono' }, `[${formatTimeShort(entry.ts)}] ${entry.action} · ${entry.target}`),
                      h('span', { style: { fontSize: 10.5 } }, entry.summary),
                    ),
                  )
                : h('div', { className: 'dshg-sec-sub' }, t.auditEmpty),
            ),
          ),

          h(BoundaryDisclosure, {
            summary: t.boundarySnapsSummary,
            p1: t.boundarySnapsP1,
            p2: t.boundarySnapsP2,
            isWin,
            installerUrl,
            releaseUrl,
            t,
          }),
        )

      const renderOpsTab = () => {
        const logsData = state.logsData || {
          hoursWindow: state.logHours || 168,
          scannedFiles: 0,
          humanScannedSize: '0 B',
          errorCount: 0,
          warnCount: 0,
          uniqueCount: 0,
          signatures: [],
        }
        const storageData = state.storageData || {
          totalBytes: 0,
          humanTotalSize: '0 B',
          humanSafeReclaimableSize: '0 B',
          skippedSensitiveCount: 0,
          buckets: [],
          recycleBatches: [],
        }
        const maxBucketBytes = Math.max(
          1,
          ...(storageData.buckets || []).map((b) => Number(b.totalBytes) || 0),
        )
        const selectedSectionList = Object.keys(state.syncSections).filter((k) => state.syncSections[k])
        const hasDiffSyncables =
          state.diffData &&
          (state.diffData.sections || []).some(
            (s) => selectedSectionList.includes(s.section) && s.syncableCount > 0,
          )

        return h(
          'div',
          { className: 'dshg-tab-body' },

          // 1. Log Radar
          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, t.opsLogsTitle),
              h(
                'div',
                { className: 'dshg-actions' },
                ...[24, 72, 168].map((hrs) =>
                  h(
                    'button',
                    {
                      key: hrs,
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      disabled: Boolean(state.busyKey),
                      style:
                        state.logHours === hrs
                          ? { borderColor: 'var(--dshg-accent-border)', background: 'var(--dshg-accent-soft)' }
                          : undefined,
                      onClick: () => fetchLogRadar(hrs),
                    },
                    hrs === 168 ? '7d' : `${hrs}h`,
                  ),
                ),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    disabled: Boolean(state.busyKey),
                    onClick: () => fetchLogRadar(state.logHours),
                  },
                  t.opsLogsScanBtn,
                ),
              ),
            ),
            h('div', { className: 'dshg-sec-sub' }, t.opsLogsSub),
            h(
              'div',
              { className: 'dshg-pills' },
              h(
                'span',
                {
                  className: 'dshg-badge',
                  'data-tone': logsData.errorCount > 0 ? 'warn' : 'ok',
                },
                t.opsLogsSummary(
                  logsData.scannedFiles || 0,
                  logsData.humanScannedSize || '0 B',
                  logsData.errorCount || 0,
                  logsData.warnCount || 0,
                  logsData.uniqueCount || 0,
                ),
              ),
            ),
            (logsData.signatures || []).length > 0
              ? h(
                  'div',
                  { className: 'dshg-list' },
                  ...logsData.signatures.slice(0, 12).map((sig) =>
                    h(
                      'div',
                      { key: sig.signature, className: 'dshg-item' },
                      h(
                        'div',
                        { className: 'dshg-item-title' },
                        h(
                          'span',
                          { className: 'dshg-badge', 'data-tone': sig.severity === 'error' ? 'warn' : 'blue' },
                          `${translateSeverity(sig.severity, t)} ×${sig.count}`,
                        ),
                        h('span', { className: 'dshg-pill' }, sig.component || 'dsh'),
                        sig.lastSeen ? h('span', { className: 'dshg-mono' }, formatTimeShort(sig.lastSeen)) : null,
                      ),
                      h('div', { className: 'dshg-mono' }, sig.sample),
                      sig.suggestion ? h('div', { className: 'dshg-sec-sub' }, translateLogSuggestion(sig.suggestion, state.lang)) : null,
                    ),
                  ),
                )
              : h('div', { className: 'dshg-sec-sub' }, t.opsLogsEmpty),
          ),

          // 2. Storage Heatmap & Reversible Recycle
          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, `${t.opsStorageTitle} (${storageData.humanTotalSize})`),
              h(
                'span',
                { className: 'dshg-badge', 'data-tone': 'ok' },
                storageData.humanSafeReclaimableSize || '0 B',
              ),
            ),
            h('div', { className: 'dshg-sec-sub' }, t.opsStorageSub),
            (storageData.buckets || []).length > 0
              ? h(
                  'div',
                  { className: 'dshg-list' },
                  ...storageData.buckets.map((b) => {
                    const pct = b.totalBytes > 0 ? Math.max(4, Math.round((b.totalBytes / maxBucketBytes) * 100)) : 0
                    const checked = Boolean(state.selectedBuckets[b.id])
                    return h(
                      'div',
                      { key: b.id, className: 'dshg-item' },
                      h(
                        'div',
                        { className: 'dshg-row' },
                        h(
                          'label',
                          { className: 'dshg-chk-label' },
                          h('input', {
                            type: 'checkbox',
                            disabled: !b.canRecycle,
                            checked: b.canRecycle && checked,
                            onChange: (e) =>
                              patch({
                                selectedBuckets: { ...state.selectedBuckets, [b.id]: Boolean(e.target.checked) },
                                storagePlan: null,
                              }),
                          }),
                          h('span', { style: { fontWeight: 600, color: 'var(--dshg-text)' } }, translateBucketLabel(b, state.lang)),
                          h(
                            'span',
                            {
                              className: 'dshg-badge',
                              'data-tone': b.safetyLevel === 'safe' ? 'ok' : b.safetyLevel === 'protected' ? 'muted' : 'blue',
                            },
                            translateSafetyLevel(b.safetyLevel, t),
                          ),
                        ),
                        h('span', { className: 'dshg-mono dshg-nowrap' }, `${b.humanSize} (${b.fileCount})`),
                      ),
                      h(
                        'div',
                        { className: 'dshg-bar-track' },
                        h('div', {
                          className: 'dshg-bar-fill',
                          'data-tone': b.safetyLevel,
                          style: { width: `${pct}%` },
                        }),
                      ),
                    )
                  }),
                )
              : null,
            h(
              'div',
              { className: 'dshg-toolbar' },
              h(
                'select',
                {
                  className: 'dshg-select',
                  value: String(state.storageMinAge || 0),
                  onChange: (e) => patch({ storageMinAge: Number(e.target.value) || 0, storagePlan: null }),
                },
                h('option', { value: '0' }, t.opsStorageAgeAll),
                h('option', { value: '7' }, t.opsStorageAge7),
                h('option', { value: '30' }, t.opsStorageAge30),
              ),
              h(
                'div',
                { className: 'dshg-actions' },
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    disabled: Boolean(state.busyKey),
                    onClick: previewStoragePlan,
                  },
                  t.opsStorageDryRunBtn,
                ),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                    disabled: Boolean(state.busyKey),
                    onClick: executeRecycle,
                  },
                  t.opsStorageRecycleBtn,
                ),
              ),
            ),
            state.storagePlan
              ? h(
                  'div',
                  { className: 'dshg-preview-box' },
                  h(
                    'div',
                    { className: 'dshg-row' },
                    h(
                      'strong',
                      { style: { fontSize: 11.5 } },
                      t.storageDryRunSummary(
                        state.storagePlan.itemCount,
                        state.storagePlan.humanTotalSize,
                        state.storagePlan.skippedSensitiveCount,
                      ),
                    ),
                  ),
                  ...(state.storagePlan.items || []).slice(0, 6).map((it) =>
                    h('div', { key: it.relPath, className: 'dshg-mono' }, `[${it.bucket}] ${it.relPath} (${it.size} B)`),
                  ),
                )
              : null,
            (storageData.recycleBatches || []).length > 0
              ? h(
                  'div',
                  { className: 'dshg-drawer' },
                  h('div', { style: { fontSize: 11.5, fontWeight: 600 } }, t.opsStorageBatchesTitle),
                  ...storageData.recycleBatches.slice(0, 5).map((batch) =>
                    h(
                      'div',
                      { key: batch.id, className: 'dshg-row' },
                      h('span', { className: 'dshg-mono' }, `${batch.id} · ${batch.itemCount} 项`),
                      batch.restoredAt
                        ? h('span', { className: 'dshg-badge', 'data-tone': 'ok' }, t.opsStorageRestoredTag)
                        : h(
                            'button',
                            {
                              type: 'button',
                              className: 'dshg-btn dshg-btn-sm',
                              disabled: Boolean(state.busyKey),
                              onClick: () => restoreRecycle(batch.id),
                            },
                            t.opsStorageRestoreBtn,
                          ),
                    ),
                  ),
                )
              : null,
          ),

          // 3. Explicit On-Demand web <-> desktop Diff & Merge
          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, t.opsSyncTitle),
              h('span', { className: 'dshg-pill' }, `${syncSource} -> ${syncTarget}`),
            ),
            h('div', { className: 'dshg-sec-sub' }, t.opsSyncSub),
            h(
              'div',
              { className: 'dshg-toolbar' },
              h(
                'div',
                { className: 'dshg-actions' },
                ...['llm-providers', 'mcp-servers', 'permissions'].map((sec) =>
                  h(
                    'label',
                    { key: sec, className: 'dshg-chk-label' },
                    h('input', {
                      type: 'checkbox',
                      checked: Boolean(state.syncSections[sec]),
                      onChange: (e) =>
                        patch({ syncSections: { ...state.syncSections, [sec]: Boolean(e.target.checked) } }),
                    }),
                    h('span', null, translateSectionName(sec, t)),
                  ),
                ),
              ),
              h(
                'div',
                { className: 'dshg-actions' },
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    disabled: Boolean(state.busyKey),
                    onClick: () => patch({ syncSource: syncTarget, syncTarget: syncSource, diffData: null }),
                  },
                  t.opsSyncSwapBtn,
                ),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    disabled: Boolean(state.busyKey),
                    onClick: () => fetchProfileDiff(syncSource, syncTarget),
                  },
                  t.opsSyncCompareBtn,
                ),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                    disabled: Boolean(state.busyKey || !hasDiffSyncables || selectedSectionList.length === 0),
                    onClick: () => syncDiffSections(syncSource, syncTarget),
                  },
                  t.opsSyncMergeBtn,
                ),
              ),
            ),
            state.diffData
              ? state.diffData.inSync
                ? h('div', { className: 'dshg-sec-sub' }, t.opsSyncInSync)
                : h(
                    'div',
                    { className: 'dshg-list' },
                    ...(state.diffData.sections || []).map((sec) =>
                      h(
                        'div',
                        { key: sec.section, className: 'dshg-item' },
                        h(
                          'div',
                          { className: 'dshg-row' },
                          h('strong', { style: { fontSize: 11.5 } }, translateSectionName(sec.section, t)),
                          h(
                            'span',
                            { className: 'dshg-badge', 'data-tone': sec.diffCount > 0 ? 'warn' : 'ok' },
                            t.diffSectionSummary(sec.sourceCount, sec.targetCount, sec.diffCount),
                          ),
                        ),
                        ...sec.items
                          .filter((i) => i.status !== 'equal')
                          .slice(0, 6)
                          .map((i) =>
                            h(
                              'div',
                              { key: i.key, className: 'dshg-mono' },
                              `[${i.status}] ${i.key}: ${translateDiffSummary(i.sourceSummary || i.targetSummary || '', state.lang)}`,
                            ),
                          ),
                      ),
                    ),
                  )
              : h('div', { className: 'dshg-sec-sub' }, t.opsSyncEmptyHint),
          ),

          // 4. Host Security Baseline Audit
          (() => {
            const base = state.baselineData || {
              posture: 'balanced',
              counts: { high: 0, warn: 0, info: 0, pass: 0 },
              checks: [],
            }
            const alertChecks = (base.checks || []).filter((c) => c.severity === 'high' || c.severity === 'warn')
            const infoPassChecks = (base.checks || []).filter((c) => c.severity === 'pass' || c.severity === 'info')
            const postureTone =
              base.posture === 'review-needed'
                ? 'warn'
                : base.posture === 'permissive'
                  ? 'blue'
                  : 'ok'
            return h(
              'div',
              { className: 'dshg-card' },
              h(
                'div',
                { className: 'dshg-sec-head' },
                h('span', null, t.opsBaselineTitle),
                h(
                  'div',
                  { className: 'dshg-actions' },
                  h('span', { className: 'dshg-badge', 'data-tone': postureTone }, translatePosture(base.posture, t)),
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      disabled: Boolean(state.busyKey),
                      onClick: () => fetchBaseline(activeProfile),
                    },
                    t.opsBaselineRescanBtn,
                  ),
                ),
              ),
              h('div', { className: 'dshg-sec-sub' }, t.opsBaselineSub),
              h(
                'div',
                { className: 'dshg-pills' },
                h('span', { className: 'dshg-badge', 'data-tone': (base.counts?.high || 0) > 0 ? 'warn' : 'ok' }, `${t.sevHigh} ${base.counts?.high || 0}`),
                h('span', { className: 'dshg-badge', 'data-tone': (base.counts?.warn || 0) > 0 ? 'warn' : 'ok' }, `${t.sevWarn} ${base.counts?.warn || 0}`),
                h('span', { className: 'dshg-badge', 'data-tone': 'blue' }, `${t.sevInfo} ${base.counts?.info || 0}`),
                h('span', { className: 'dshg-badge', 'data-tone': 'ok' }, `${t.sevPass} ${base.counts?.pass || 0}`),
              ),
              alertChecks.length > 0
                ? h(
                    'div',
                    { className: 'dshg-list' },
                    ...alertChecks.map((ch, idx) => {
                      const bc = translateBaselineCheck(ch, state.lang)
                      return h(
                        'div',
                        { key: `${ch.code}-${idx}`, className: 'dshg-item' },
                        h(
                          'div',
                          { className: 'dshg-item-title' },
                          h('span', { className: 'dshg-badge', 'data-tone': 'warn' }, translateSeverity(ch.severity, t)),
                          h('span', { className: 'dshg-pill' }, translateCategory(ch.category, t)),
                          h('span', { style: { fontSize: 11.5 } }, bc.message),
                        ),
                        bc.suggestion ? h('div', { className: 'dshg-sec-sub' }, bc.suggestion) : null,
                      )
                    }),
                  )
                : null,
              infoPassChecks.length > 0
                ? h(
                    'details',
                    { className: 'dshg-boundary' },
                    h('summary', null, h('span', null, t.opsBaselinePassToggle(infoPassChecks.length)), h(ChevronIcon, { size: 13 })),
                    h(
                      'div',
                      { className: 'dshg-boundary-body' },
                      ...infoPassChecks.map((ch, idx) => {
                        const bc = translateBaselineCheck(ch, state.lang)
                        return h(
                          'div',
                          { key: `pass-${ch.code}-${idx}`, className: 'dshg-row' },
                          h('span', { className: 'dshg-pill' }, translateCategory(ch.category, t)),
                          h('span', { style: { fontSize: 11, flex: 1 } }, bc.message),
                        )
                      }),
                    ),
                  )
                : null,
            )
          })(),

          // 5. Sanitized Blueprint Export & Guided Import
          h(
            'div',
            { className: 'dshg-card' },
            h(
              'div',
              { className: 'dshg-sec-head' },
              h('span', null, t.opsBlueprintTitle),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm',
                  onClick: () => patch({ showBlueprintImport: !state.showBlueprintImport }),
                },
                state.showBlueprintImport ? t.opsBlueprintCloseImport : t.opsBlueprintImportToggle,
              ),
            ),
            h('div', { className: 'dshg-sec-sub' }, t.opsBlueprintSub),
            h(
              'div',
              { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                  disabled: Boolean(state.busyKey),
                  onClick: () => exportBlueprintAction(activeProfile, 'download'),
                },
                t.opsBlueprintExportBtn,
              ),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm',
                  disabled: Boolean(state.busyKey),
                  onClick: () => exportBlueprintAction(activeProfile, 'copy'),
                },
                t.opsBlueprintCopyBtn,
              ),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm',
                  disabled: Boolean(state.busyKey),
                  onClick: () => exportBlueprintAction(activeProfile, 'save'),
                },
                t.opsBlueprintSaveBtn,
              ),
            ),
            state.cardFeedback && state.cardFeedback.blueprint
              ? h(
                  'div',
                  {
                    className: 'dshg-inline-feedback',
                    'data-tone': state.cardFeedback.blueprint.tone,
                  },
                  state.cardFeedback.blueprint.text,
                )
              : null,
            state.showBlueprintImport
              ? h(
                  'div',
                  { className: 'dshg-drawer' },
                  h('textarea', {
                    className: 'dshg-textarea',
                    value: state.blueprintDraftJson,
                    placeholder: t.opsBlueprintPastePlaceholder,
                    onChange: (e) => patch({ blueprintDraftJson: e.target.value, blueprintPlan: null }),
                  }),
                  h(
                    'div',
                    { className: 'dshg-toolbar' },
                    h(
                      'div',
                      { className: 'dshg-chk-grid' },
                      ...['providers', 'mcp-servers', 'permissions', 'skills'].map((sec) =>
                        h(
                          'label',
                          { key: sec, className: 'dshg-chk-label' },
                          h('input', {
                            type: 'checkbox',
                            checked: Boolean(state.blueprintSections[sec]),
                            onChange: (e) =>
                              patch({
                                blueprintSections: { ...state.blueprintSections, [sec]: Boolean(e.target.checked) },
                                blueprintPlan: null,
                              }),
                          }),
                          h('span', null, translateSectionName(sec, t)),
                        ),
                      ),
                    ),
                    h(
                      'label',
                      { className: 'dshg-chk-label' },
                      h('input', {
                        type: 'checkbox',
                        checked: Boolean(state.blueprintOverwrite),
                        onChange: (e) => patch({ blueprintOverwrite: Boolean(e.target.checked), blueprintPlan: null }),
                      }),
                      h('span', null, t.opsBlueprintOverwrite),
                    ),
                  ),
                  h(
                    'div',
                    { className: 'dshg-actions', style: { flexWrap: 'wrap', justifyContent: 'space-between' } },
                    h(
                      'label',
                      { className: 'dshg-btn dshg-btn-sm', style: { cursor: 'pointer' } },
                      t.opsBlueprintFileBtn,
                      h('input', {
                        type: 'file',
                        accept: '.json,application/json',
                        style: { display: 'none' },
                        onChange: (e) => {
                          const file = e.target.files && e.target.files[0]
                          if (!file) return
                          const reader = new FileReader()
                          reader.onload = () => {
                            patch({ blueprintDraftJson: String(reader.result || ''), blueprintPlan: null })
                          }
                          reader.readAsText(file)
                        },
                      }),
                    ),
                    h(
                      'div',
                      { className: 'dshg-actions' },
                      h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-sm',
                          disabled: Boolean(state.busyKey || !state.blueprintDraftJson.trim()),
                          onClick: () => previewBlueprintAction(activeProfile),
                        },
                        t.opsBlueprintPreviewBtn,
                      ),
                      h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                          disabled: Boolean(
                            state.busyKey ||
                              !state.blueprintPlan ||
                              !state.blueprintPlan.ok ||
                              state.blueprintPlan.totalChanges === 0,
                          ),
                          onClick: () => applyBlueprintAction(activeProfile),
                        },
                        t.opsBlueprintApplyBtn,
                      ),
                    ),
                  ),
                  state.blueprintPlan && state.blueprintPlan.ok
                    ? h(
                        'div',
                        { className: 'dshg-preview-box' },
                        h(
                          'strong',
                          { style: { fontSize: 11.5 } },
                          t.bpPreHeader(profileLabel(state.blueprintPlan.target), state.blueprintPlan.totalChanges),
                        ),
                        h(
                          'div',
                          { className: 'dshg-sec-sub' },
                          t.bpPreDetail(
                            state.blueprintPlan.providers.add.length,
                            state.blueprintPlan.providers.update.length,
                            state.blueprintPlan.mcpServers.add.length,
                            state.blueprintPlan.mcpServers.update.length,
                            state.blueprintPlan.permissions.willChange,
                            state.blueprintPlan.skills.update.length,
                          ),
                        ),
                        state.blueprintPlan.missingDependencies.length > 0
                          ? h(
                              'div',
                              { className: 'dshg-mono' },
                              t.bpPreMissingDeps(state.blueprintPlan.missingDependencies.map((d) => d.name).join(', ')),
                            )
                          : null,
                        state.blueprintPlan.missingCredentials.length > 0
                          ? h(
                              'div',
                              { className: 'dshg-mono' },
                              t.bpPreMissingCreds(state.blueprintPlan.missingCredentials.join(', ')),
                            )
                          : null,
                      )
                    : null,
                )
              : null,
          ),

          // 6. Phase 4 Governance Contract & Escalation Tickets
          (() => {
            const plansList = Array.isArray(state.plansData && state.plansData.plans) ? state.plansData.plans : []
            const ticketsList = Array.isArray(state.ticketsData && state.ticketsData.tickets) ? state.ticketsData.tickets : []
            const ticketSuggs = Array.isArray(state.ticketsData && state.ticketsData.suggestions) ? state.ticketsData.suggestions : []
            const pendingCount = (state.plansData && state.plansData.counts && state.plansData.counts.pending) || 0
            const openCount =
              ((state.ticketsData && state.ticketsData.counts && state.ticketsData.counts.open) || 0) +
              ((state.ticketsData && state.ticketsData.counts && state.ticketsData.counts.acknowledged) || 0)
            const summaryTs =
              (state.contractSummaryData && state.contractSummaryData.generatedAt) ||
              (data && data.contractSummary && data.contractSummary.summaryUpdatedAt) ||
              ''
            return h(
              'div',
              { className: 'dshg-card' },
              h(
                'div',
                { className: 'dshg-sec-head' },
                h('span', null, t.opsContractTitle),
                h(
                  'div',
                  { className: 'dshg-actions' },
                  h(
                    'span',
                    { className: 'dshg-badge', 'data-tone': pendingCount + openCount > 0 ? 'blue' : 'ok' },
                    `${pendingCount} / ${openCount}`,
                  ),
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      disabled: Boolean(state.busyKey),
                      onClick: () => syncSummaryProjection(activeProfile),
                    },
                    t.opsContractSyncBtn,
                  ),
                ),
              ),
              h('div', { className: 'dshg-sec-sub' }, t.opsContractSub),
              h('div', { className: 'dshg-mono' }, t.opsContractSummaryLine(summaryTs ? formatTimeShort(summaryTs) : '')),
              state.cardFeedback && state.cardFeedback.contract
                ? h(
                    'div',
                    { className: 'dshg-inline-feedback', 'data-tone': state.cardFeedback.contract.tone },
                    state.cardFeedback.contract.text,
                  )
                : null,
              h(
                'div',
                { className: 'dshg-row', style: { marginTop: 4 } },
                h('strong', { style: { fontSize: 11.5 } }, t.opsContractPlansTitle),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    onClick: () => patch({ showCreatePlan: !state.showCreatePlan }),
                  },
                  state.showCreatePlan ? t.opsContractClosePlanBtn : t.opsContractNewPlanBtn,
                ),
              ),
              state.showCreatePlan
                ? h(
                    'div',
                    { className: 'dshg-drawer' },
                    h(
                      'div',
                      { className: 'dshg-drawer-row' },
                      h(
                        'select',
                        {
                          className: 'dshg-select',
                          value: state.planOpDraft,
                          onChange: (e) => patch({ planOpDraft: e.target.value }),
                        },
                        h('option', { value: 'scene-apply' }, translateContractOp('scene-apply', state.lang)),
                        h('option', { value: 'repair-links' }, translateContractOp('repair-links', state.lang)),
                      ),
                      state.planOpDraft === 'scene-apply'
                        ? h(
                            'select',
                            {
                              className: 'dshg-select',
                              value: state.planSceneDraft,
                              onChange: (e) => patch({ planSceneDraft: e.target.value }),
                            },
                            ...scenesList.map((sc) =>
                              h('option', { key: sc.id, value: sc.id }, translateSceneMeta(sc, state.lang).name),
                            ),
                            scenesList.length === 0 ? h('option', { value: 'lean-coding' }, 'lean-coding') : null,
                          )
                        : null,
                    ),
                    h(
                      'div',
                      { className: 'dshg-drawer-row' },
                      h('input', {
                        type: 'text',
                        className: 'dshg-input',
                        value: state.planReasonDraft,
                        placeholder: t.opsContractReasonPlaceholder,
                        onChange: (e) => patch({ planReasonDraft: e.target.value }),
                      }),
                      h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                          disabled: Boolean(state.busyKey),
                          onClick: () => createContractPlanAction(activeProfile),
                        },
                        t.opsContractPlanCreateBtn,
                      ),
                    ),
                  )
                : null,
              plansList.length > 0
                ? h(
                    'div',
                    { className: 'dshg-list' },
                    ...plansList.slice(0, 6).map((pl) =>
                      h(
                        'div',
                        { key: pl.planId, className: 'dshg-item' },
                        h(
                          'div',
                          { className: 'dshg-item-title' },
                          h(
                            'span',
                            {
                              className: 'dshg-badge',
                              'data-tone':
                                pl.status === 'executed' ? 'ok' : pl.status === 'pending' ? 'blue' : pl.status === 'failed' ? 'warn' : 'muted',
                            },
                            translateContractPlanStatus(pl.status, state.lang),
                          ),
                          h('span', { className: 'dshg-pill' }, `${pl.tier} · ${translateContractOp(pl.operation, state.lang)}`),
                          h('span', { className: 'dshg-mono' }, pl.planId),
                        ),
                        h('div', { className: 'dshg-sec-sub' }, pl.summary),
                        pl.rollbackSnapshotId
                          ? h('div', { className: 'dshg-mono' }, t.opsContractRollbackTag(pl.rollbackSnapshotId))
                          : null,
                        pl.status === 'pending'
                          ? h(
                              'div',
                              { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
                              h(
                                'button',
                                {
                                  type: 'button',
                                  className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                                  disabled: Boolean(state.busyKey),
                                  onClick: () => approveContractPlanAction(pl.planId),
                                },
                                t.opsContractPlanApproveBtn,
                              ),
                              h(
                                'button',
                                {
                                  type: 'button',
                                  className: 'dshg-btn dshg-btn-sm',
                                  disabled: Boolean(state.busyKey),
                                  onClick: () => cancelContractPlanAction(pl.planId),
                                },
                                t.opsContractPlanCancelBtn,
                              ),
                            )
                          : null,
                      ),
                    ),
                  )
                : h('div', { className: 'dshg-sec-sub' }, t.opsContractPlansEmpty),
              h(
                'div',
                { className: 'dshg-row', style: { marginTop: 6 } },
                h('strong', { style: { fontSize: 11.5 } }, t.opsContractTicketsTitle),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    onClick: () => patch({ showCreateTicket: !state.showCreateTicket }),
                  },
                  state.showCreateTicket ? t.opsContractCloseTicketBtn : t.opsContractNewTicketBtn,
                ),
              ),
              state.showCreateTicket
                ? h(
                    'div',
                    { className: 'dshg-drawer' },
                    h(
                      'div',
                      { className: 'dshg-drawer-row' },
                      h(
                        'select',
                        {
                          className: 'dshg-select',
                          value: state.ticketCatDraft,
                          onChange: (e) => patch({ ticketCatDraft: e.target.value }),
                        },
                        ...['host-restart', 'process-unlock', 'cold-package-op', 'vault-dpapi', 'runtime-upgrade'].map((cat) =>
                          h('option', { key: cat, value: cat }, translateTicketCategory(cat, state.lang)),
                        ),
                      ),
                      h(
                        'select',
                        {
                          className: 'dshg-select',
                          value: state.ticketPriDraft,
                          onChange: (e) => patch({ ticketPriDraft: e.target.value }),
                        },
                        ...['high', 'normal', 'low'].map((pri) =>
                          h('option', { key: pri, value: pri }, translateTicketPriority(pri, state.lang)),
                        ),
                      ),
                    ),
                    h('input', {
                      type: 'text',
                      className: 'dshg-input',
                      value: state.ticketTitleDraft,
                      placeholder: t.opsContractTicketTitlePlaceholder,
                      onChange: (e) => patch({ ticketTitleDraft: e.target.value }),
                    }),
                    h(
                      'div',
                      { className: 'dshg-drawer-row' },
                      h('input', {
                        type: 'text',
                        className: 'dshg-input',
                        value: state.ticketDetailDraft,
                        placeholder: t.opsContractTicketDetailPlaceholder,
                        onChange: (e) => patch({ ticketDetailDraft: e.target.value }),
                      }),
                      h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                          disabled: Boolean(state.busyKey || !state.ticketTitleDraft.trim()),
                          onClick: () => createContractTicketAction(activeProfile),
                        },
                        t.opsContractTicketCreateBtn,
                      ),
                    ),
                  )
                : null,
              ticketSuggs.length > 0
                ? h(
                    'div',
                    { className: 'dshg-drawer' },
                    h('strong', { style: { fontSize: 11 } }, t.opsContractSuggestHeader),
                    ...ticketSuggs.slice(0, 3).map((sg, idx) =>
                      h(
                        'div',
                        { key: idx, className: 'dshg-row' },
                        h(
                          'div',
                          { className: 'dshg-item-main' },
                          h('div', { style: { fontSize: 11 } }, `[${translateTicketCategory(sg.category, state.lang)}] ${sg.title}`),
                        ),
                        h(
                          'button',
                          {
                            type: 'button',
                            className: 'dshg-btn dshg-btn-sm',
                            disabled: Boolean(state.busyKey),
                            onClick: () => createContractTicketAction(activeProfile, sg),
                          },
                          t.opsContractOneClickTicketBtn,
                        ),
                      ),
                    ),
                  )
                : null,
              ticketsList.length > 0
                ? h(
                    'div',
                    { className: 'dshg-list' },
                    ...ticketsList.slice(0, 8).map((tk) =>
                      h(
                        'div',
                        { key: tk.ticketId, className: 'dshg-item' },
                        h(
                          'div',
                          { className: 'dshg-item-title' },
                          h(
                            'span',
                            {
                              className: 'dshg-badge',
                              'data-tone': tk.status === 'resolved' ? 'ok' : tk.status === 'open' ? 'warn' : 'muted',
                            },
                            translateTicketStatus(tk.status, state.lang),
                          ),
                          h('span', { className: 'dshg-pill' }, translateTicketCategory(tk.category, state.lang)),
                          h('span', { className: 'dshg-pill' }, translateTicketPriority(tk.priority, state.lang)),
                          h('span', { style: { fontSize: 11.5 } }, tk.title),
                        ),
                        tk.suggestedAction ? h('div', { className: 'dshg-sec-sub' }, tk.suggestedAction) : null,
                        tk.status === 'open' || tk.status === 'acknowledged'
                          ? h(
                              'div',
                              { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
                              tk.status === 'open'
                                ? h(
                                    'button',
                                    {
                                      type: 'button',
                                      className: 'dshg-btn dshg-btn-sm',
                                      disabled: Boolean(state.busyKey),
                                      onClick: () => updateContractTicketAction(tk.ticketId, 'acknowledged'),
                                    },
                                    t.opsContractTicketAckBtn,
                                  )
                                : null,
                              h(
                                'button',
                                {
                                  type: 'button',
                                  className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                                  disabled: Boolean(state.busyKey),
                                  onClick: () => updateContractTicketAction(tk.ticketId, 'resolved'),
                                },
                                t.opsContractTicketResolveBtn,
                              ),
                              h(
                                'button',
                                {
                                  type: 'button',
                                  className: 'dshg-btn dshg-btn-sm',
                                  disabled: Boolean(state.busyKey),
                                  onClick: () => updateContractTicketAction(tk.ticketId, 'dismissed'),
                                },
                                t.opsContractTicketDismissBtn,
                              ),
                              isWin && guard.installed
                                ? h(
                                    'button',
                                    {
                                      type: 'button',
                                      className: 'dshg-btn dshg-btn-sm',
                                      disabled: Boolean(state.busyKey),
                                      onClick: () => postAction('/open', {}, 'open-desktop', (r) => r.message || t.openDesktopBtn),
                                    },
                                    t.opsContractHandoverBtn,
                                  )
                                : null,
                            )
                          : null,
                      ),
                    ),
                  )
                : h('div', { className: 'dshg-sec-sub' }, t.opsContractTicketsEmpty),
            )
          })(),

          h(BoundaryDisclosure, {
            summary: t.boundaryOpsSummary,
            p1: t.boundaryOpsP1,
            p2: t.boundaryOpsP2,
            isWin,
            installerUrl,
            releaseUrl,
            t,
          }),
        )
      }

      return h(
        'div',
        { className: 'dshg-wrap', 'data-variant': (props && props.variant) || 'dock' },
        // Clean Header (zero install-nudge CTA when EXE is missing)
        h(
          'div',
          { className: 'dshg-header' },
          h(
            'div',
            { className: 'dshg-brand' },
            h('div', { className: 'dshg-logo' }, h(GuardIcon, { size: 16 })),
            h(
              'div',
              { className: 'dshg-title-box' },
              h(
                'div',
                { className: 'dshg-title-row' },
                h('span', { className: 'dshg-title' }, t.brand),
                h('span', { className: 'dshg-ver' }, t.versionPill),
              ),
              h('div', { className: 'dshg-sub' }, t.subtitle),
            ),
          ),
          h(
            'div',
            { className: 'dshg-actions' },
            guard.installed
              ? h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn',
                    disabled: Boolean(state.busyKey),
                    onClick: launchGuardDesktop,
                  },
                  h(ExternalIcon, { size: 12 }),
                  h('span', null, state.busyKey === 'open-desktop' ? t.launchingBtn : t.openDesktopBtn),
                )
              : null,
            h(
              'button',
              {
                type: 'button',
                className: 'dshg-btn dshg-btn-icon',
                title: t.refresh,
                disabled: state.loading,
                onClick: () => {
                  patch({ scenesLoaded: false, opsLoaded: false, routingLoaded: false, cardFeedback: {} })
                  fetchOverview(true)
                },
              },
              h(RefreshIcon, { size: 13, className: state.loading ? 'dshg-spin' : undefined }),
            ),
            h(
              'button',
              {
                type: 'button',
                className: 'dshg-btn',
                onClick: () => patch({ lang: state.lang === 'zh' ? 'en' : 'zh', notice: '', error: '', cardFeedback: {} }),
              },
              t.langSwitch,
            ),
          ),
        ),

        data && (state.error || state.notice)
          ? h(
              'div',
              { className: 'dshg-toast-sticky' },
              state.error
                ? h(
                    'div',
                    { className: 'dshg-error', style: { display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 } },
                    h('span', null, state.error),
                    h(
                      'button',
                      {
                        type: 'button',
                        className: 'dshg-btn dshg-btn-sm',
                        style: { padding: '1px 6px', minHeight: 0 },
                        onClick: () => patch({ error: '' }),
                      },
                      '×',
                    ),
                  )
                : null,
              state.notice
                ? h(
                    'div',
                    { className: 'dshg-notice', style: { display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 } },
                    h('span', null, state.notice),
                    h(
                      'button',
                      {
                        type: 'button',
                        className: 'dshg-btn dshg-btn-sm',
                        style: { padding: '1px 6px', minHeight: 0 },
                        onClick: () => patch({ notice: '' }),
                      },
                      '×',
                    ),
                  )
                : null,
            )
          : null,

        // Status row
        data
          ? h(
              'div',
              { className: 'dshg-row' },
              h(
                'div',
                { className: 'dshg-actions', style: { gap: 6 } },
                h(
                  'span',
                  { className: 'dshg-badge', 'data-tone': 'blue' },
                  h('span', { className: 'dshg-dot' }),
                  profileLabel(activeProfile),
                ),
                h(
                  'span',
                  { className: 'dshg-badge', 'data-tone': healthy ? 'ok' : 'warn' },
                  h('span', { className: 'dshg-dot' }),
                  healthy ? t.healthy : t.unhealthy(issues.length),
                ),
              ),
              state.checkedAt
                ? h('span', { style: { fontSize: 11, color: 'var(--dshg-text-3)' } }, t.checkedAt(formatTimeShort(state.checkedAt)))
                : null,
            )
          : null,

        // Interactive 4-KPI Strip
        data
          ? h(
              'div',
              { className: 'dshg-kpi-strip' },
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-kpi',
                  'data-active': state.tab === 'overview' ? 'true' : 'false',
                  onClick: () => patch({ tab: 'overview' }),
                },
                h('span', { className: 'dshg-kpi-label' }, t.kpiHealth),
                h('span', { className: 'dshg-kpi-val' }, healthy ? t.kpiHealthOk : t.kpiHealthWarn(issues.length)),
              ),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-kpi',
                  'data-active': state.tab === 'plugins' ? 'true' : 'false',
                  onClick: () => patch({ tab: 'plugins' }),
                },
                h('span', { className: 'dshg-kpi-label' }, t.kpiExt),
                h('span', { className: 'dshg-kpi-val' }, String(totalExtCount)),
              ),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-kpi',
                  'data-active': state.tab === 'creds' ? 'true' : 'false',
                  onClick: () => patch({ tab: 'creds' }),
                },
                h('span', { className: 'dshg-kpi-label' }, t.kpiCreds),
                h('span', { className: 'dshg-kpi-val' }, credsSummaryVal),
              ),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-kpi',
                  'data-active': state.tab === 'snapshots' ? 'true' : 'false',
                  onClick: () => patch({ tab: 'snapshots' }),
                },
                h('span', { className: 'dshg-kpi-label' }, t.kpiSnaps),
                h('span', { className: 'dshg-kpi-val' }, String(snapshots.total || 0)),
              ),
            )
          : null,

        // Segmented 6-Tab Bar
        data
          ? h(
              'div',
              { className: 'dshg-seg' },
              ...[
                ['overview', t.tabOverview],
                ['plugins', t.tabPlugins],
                ['context', t.tabContext],
                ['creds', t.tabCreds],
                ['ops', t.tabOps],
                ['snapshots', t.tabSnapshots],
              ].map(([id, label]) =>
                h(
                  'button',
                  {
                    key: id,
                    type: 'button',
                    className: 'dshg-seg-btn',
                    'data-active': state.tab === id ? 'true' : 'false',
                    onClick: () => patch({ tab: id }),
                  },
                  label,
                ),
              ),
            )
          : null,

        !data && state.loading
          ? h('div', { className: 'dshg-card', style: { fontSize: 12, color: 'var(--dshg-text-2)' } }, t.loading)
          : null,

        !data && !state.loading && state.error
          ? h(
              'div',
              { className: 'dshg-empty' },
              h('strong', { style: { fontSize: 12.5 } }, t.loadFailedTitle),
              h('div', { style: { fontSize: 11.5 } }, t.loadFailedHint(state.error)),
              h('button', { type: 'button', className: 'dshg-btn', onClick: () => fetchOverview(true) }, t.retry),
            )
          : null,

        data && state.tab === 'overview' ? renderOverviewTab() : null,
        data && state.tab === 'plugins' ? renderPluginsTab() : null,
        data && state.tab === 'context' ? renderContextTab() : null,
        data && state.tab === 'creds' ? renderCredsTab() : null,
        data && state.tab === 'ops' ? renderOpsTab() : null,
        data && state.tab === 'snapshots' ? renderSnapshotsTab() : null,

        h(
          'div',
          { className: 'dshg-footer' },
          h('span', null, t.footerNote),
          h(
            'div',
            { style: { display: 'flex', gap: 10 } },
            h('a', { href: RELEASES_ALL_URL, target: '_blank', rel: 'noopener noreferrer' }, 'Releases'),
            h('a', { href: repoUrl, target: '_blank', rel: 'noopener noreferrer' }, t.footerHome),
          ),
        ),
      )
    }

    function GuardPanel(props) {
      return h(GuardErrorBoundary, null, h(GuardPanelInner, props || {}))
    }

    function SidebarGuardTab() {
      return h(GuardPanel, { variant: 'dock' })
    }

    function MainGuardPage() {
      return h(GuardPanel, { variant: 'main' })
    }

    return {
      inject: ['slots', 'sidebarRightTabs'],
      apply(ctx) {
        if (ctx && typeof ctx.effect === 'function') {
          ctx.effect(() => {
            const tabs = typeof ctx.get === 'function' ? ctx.get('sidebarRightTabs') : ctx.sidebarRightTabs
            if (!tabs || typeof tabs.register !== 'function') return undefined
            return tabs.register({
              id: SIDE_ID,
              kind: SIDE_ID,
              priority: 'extension',
              title: () => (COPY[store.lang] || COPY.zh).brand,
              guide: [
                {
                  id: SIDE_ID,
                  order: 60,
                  title: () => (COPY[store.lang] || COPY.zh).brand,
                  description: () => (COPY[store.lang] || COPY.zh).guideDesc,
                  icon: GuardIcon,
                },
              ],
            })
          }, 'dsh-guard: right-sidebar tab')

          if (ctx.slots && typeof ctx.slots.inject === 'function' && typeof ctx.slots.register === 'function') {
            ctx.slots.inject('sidebar.right.pane.tab', () =>
              ctx.slots.register({ name: 'sidebar.right.pane.tab', key: SIDE_ID, order: 120 }, SidebarGuardTab),
            )
            ctx.slots.inject('sidebar.panellist', () =>
              ctx.slots.register(
                { name: 'sidebar.panellist', id: SIDE_ID, order: 55, label: () => (COPY[store.lang] || COPY.zh).brand },
                GuardIcon,
              ),
            )
            ctx.slots.inject('main', () =>
              ctx.slots.register({ name: 'main', key: SIDE_ID, locale: 'zh-CN' }, MainGuardPage),
            )
          }
        }
      },
    }
  },
})
