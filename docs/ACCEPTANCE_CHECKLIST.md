# FM27 AI 助教首版验收清单

目标环境：Windows Steam 版《Football Manager 27》（AppID `4530370`，Steam Build `26797085`，版本 `27.1.1.2511875`，Unity `6000.3.18f1-custom`，语言 `schinese` / `chinese`）。

| 编号 | 验收项（PLAN.md） | 自动化测试覆盖 | FM27 实机核验状态 | 证据说明 |
| --- | --- | --- | --- | --- |
| 1 | 游戏内入口、DGX 配置与问答耗时 | `Criterion1_ConfigSaveMaskingAndOfflineGracefulFallback` + `LiveDgxIntegrationSmokeTest_WhenLocalKeyAvailable` + `LiveDgxIntegration_AgentToolCallingSmokeTest_WhenLocalKeyAvailable`（均通过） | **已实机通过** | BepInEx 6.0.0-be.791 加载插件；原生 UI Toolkit 挂载至 `UIHighlighting` / `MainUIDocument`，右侧贴边拉手与四页签（「对话」「建议」「存档记忆」「模型设置」）及 FM27 原生中文字体 `NotoSansSC-Regular SDF` 显示正常；`/agent/tools` 返回 17 项、`/agent/skills` 返回 6 项；轻量头冷读 `9.11 ms`、预热约 `0.35 ms`；实连 DGX `DeepSeek-V4.1-Flash-1017` 并行工具调用与实时工具胶囊正常 |
| 2 | 赛前设置（有球/无球职责、首发、替补、真实开球阵容） | `Criterion2_PreMatchMissingIntelAndEligibilityGuard` + `Agent_ReActLoop_ExecutesReadToolsInParallelAndAnswersGrounded`（均通过） | **已实机通过** | 在 `t t-北京国安.fm` 实机跑通 3 步战术向导与 6 步定位球向导，建成 `积极进取4-3-3 后腰 拉边 - 控制球权`（11 首发 + 9 替补）；战术页准确读回 11 首发位置与有球/无球角色、9 名替补；进入比赛日后读回 11 人真实开球阵容与 15 项原生 `availableTeamTweaks` |
| 3 | 赛中原生微调应用、待生效/已生效/无法确认区分、比分变化重生成、取消微调 | `Criterion3_LiveTweakPendingAppliedCancelAndStaleScoreGuard` + `Agent_WriteTool_StagesProposalWithoutMutatingGame`（均通过） | **已实机通过** | 分支 B 比赛第 3 分钟通过 Agent 暂存并确认启用 `PressLessAggressively`（减少压迫强度），立即回读 `PendingInGame`（`Pending=[Apply:PressLessAggressively]`），第 4 分钟生效转入 `Active=[PressLessAggressively]`；随后暂存并确认取消（`turnOff=true`），第 7 分钟停用回读 `Active=[] Pending=[]`、`/proposals/recheck` 返回 `Applied` 且不重复提交；分支 A 实测比分从 0–0 漂移到 1–0 时原提案返回 `Stale`（提交 0 步）；同步修复 `FM.UI.TacticalTweak` `byte` 枚举转换与 `TacticTweakPendingOpKind` 字段读取 |
| 4 | 一周双赛轮换、周课表冲突校验、团队与个人训练写入回读 | `Criterion4_DoubleGameweekTrainingConflictCheckAndSafeApply`（通过） | **已实机通过** | 实机读回 21 个周日历时段及恢复/休息/旅途保护槽；分支 A 将张玉宁（ID `23221070`）个人训练附加重点从「无」改为「把握机会」，返回 `Applied` 且原生训练页与回读一致；分支 B 将 `2026-02-10` 周二第 2 课次（`slotIndex=1`）从「进攻组织」改为「传球风格」，返回 `Applied` 且原生训练日历回读一致 |
| 5 | 球员角色适配、未充分球探候选区间、文字粒度职员与可追溯排序 | `Criterion5_PersonnelPreservesScoutRangesAndTextStaffGranularity`（通过） | **已实机通过** | 原档实测富川友谊赛缺少正式对手球探报告时未虚构无球阵型与逼抢细节；张玉宁深层档案（合同 `2028-12-31`、常规先发、个人训练）、俱乐部预算与三大部门职员编制缺口均准确读回；属性区间与文字粒度职员保留经核心单元测试覆盖 |
| 6 | 赛后统一时间线复盘与青训/外租/续约跨次问答带回 | `Criterion6_PostMatchUnifiedTimelineAndYouthLoanContractPersistence`（通过） | **已实机通过** | 分支 A 完赛后通过原生赛程与绑定核对富川 5–1 北京国安、6 粒进球、换人与 xG `2.17–1.46` 并保存；重启后准确回读原分支键、执教偏好标记、对话历史与历史提案 |
| 7 | 同俱乐部双存档分支隔离、DGX 离线可用、部分应用止损、禁用模组恢复 | `Criterion7_SameClubSaveBranchIsolationPartialStopAndUnverifiedIdempotency` + `Agent_UnsupportedToolsError_GracefullyFallsBackToLegacyGroundedPrompt`（均通过） | **已实机通过** | 同一俱乐部两个独立存档 `t t-北京国安-agent-A.fm` 与 `t t-北京国安-agent-B.fm` 实机切换验证：B 分支未带入 A 的偏好标记、历史、提案或已应用记录（`Marker=0 / Pending=0 / History=0 / Applied=0`），且张玉宁个人训练分别为「把握机会」与「无」；重命名 `winhttp.dll` 与 `doorstop_config.ini` 为 `.disabled` 后 `fm.exe` 纯净启动且 `127.0.0.1:5727` 关闭，恢复启用正常 |

## v0.4.0 迭代记录（2026-11-29）

- **构建与自动化测试**：WSL Release 构建 0 警告、0 错误，56/56 测试通过，其中 15 项为 `V040AcceptanceTests`。
- **免切页全知球员档案（诊断实机）**：
  - `GET /diagnostics/omniscient?player=张玉宁` 返回 `playerId=23221070`、`bestRole=站桩中锋`、`bestOopRole=中锋`、`personality=相当专业`；首次绑定后约 1 秒再次读取，显性属性 `Finishing=12`、`Passing=11` 等已填充。
  - **IGE 开启实测**：返回 **47 项显性属性、13 项隐藏属性、14 项位置能力**，精确 `CA=111`、`PA=129`，`Consistency=13`、`ImportantMatches=13`、`InjuryProneness=12`；设置页显示「IGE 隐藏数据：开」。
  - **IGE 关闭实测**：通过 `POST /config` 设置 `enableIgeReads=false` 后，同一球员返回 47 项显性 + 14 项位置能力，隐藏属性 0 项、CA/PA 为空，`igeReadsEnabled=false`、`igeDataAvailable=false`；重新开启后恢复 13 项隐藏属性与 CA/PA。
  - **设置页保存实测**：从游戏内设置点按开关和「保存配置」，核对磁盘 `enableIgeReads` 先变为 `false`，再恢复原来的 `true`，两次保存均保留已配置的 API 密钥。
  - `GET /diagnostics/person-raw?player=张玉宁` 显示 `AttributeFinishing`/`Consistency` 等为 `DynamicReference`，内部字段为 `PropertyValue`/`AttributeMinValue`/`AttributeMaxValue`/`AttributeChangeValue`/`AttributeImprovementLevel`。
  - 未启用 IGE 时隐藏属性的 `PropertyValue` 仍为 `0`；当前实现将 0 视为未知并跳过，避免把隐藏属性误报为 `0/20`。
- **免切页训练与全局数据（FM27 实机）**
  - 在测试副本 `v040-takeover-test.fm` 的战术页，经 `Human.TrainingCalendar.WeeksOverview` 加原生日期上下文读回 `2026-02-07` 至 `2026-02-13` 的 21 个课次。2 月 7 日和 11 日的比赛各占第 2 课次，前后旅途和赛后恢复、休息均受保护。切到训练总览后核对两个来源均返回 21 个课次，2 月 10 日三项依次为「轻度体能训练」「进攻组织」「压迫强度」。
  - 免切页读到 3 人的实际伤情与预计回归。张稀哲为病毒感染、预计 10 日，韩佳奇为十字韧带撕裂、预计 2–4 个月，何宇鹏为跖骨骨折、预计 5 周至 2 个月。
  - 4 条停赛记录均读到剩余天数（162 或 327 天）。这组记录的剩余场次是原生哨兵值 `-1`，赛事和原因字段为空。
  - 8 名外租球员读到租期和原生报告评语。例如张健智外租广西恒宸，租期 `2026-02-02` 至 `2026-12-31`，评语为「足够的上场时间令人满意」。该日全部 0 出场，未展示没有有效样本的平均评分。
  - 从非训练页观察到自然触发的伤病建议。通过原生导航进入训练总览，`/diagnostics/screen-context` 返回 `TrainingCalendar`，`/proactive/status` 出现 `OnScreenTraining`。
  - 收件箱通过测试副本的原生标记未读操作制造真实事件。战术页的全局未读计数从 0 变为 24，门户也返回 24 条，随后自然出现 `GlobalInboxImportant`。
  - 进入球员数据库、职员招募和外部球员档案后，自然触发 `OnScreenRecruitment`、`OnScreenStaff`、`OnScreenPlayerCard`。球员数据库建议使用 6 个可见候选，职员库上下文读取 8 名职员。外部球员阿尔穆兹·阿里（`16183022`）读回 13 项隐藏属性和 14 项位置能力，建议引用情绪控制 6/20。
  - `GET /diagnostics/role-options?phase=ip` 返回完整有球角色码表，供 Agent 选择角色码。
- **主动建议 UI 修复**：
  - 新增「建议」页签，所有主动建议持久保留；聊天页顶部未读横幅与拉手独立数字徽章（`1–99+`）已实现；未读只在打开「建议」页签后清零。
  - 主菜单打开并收起助教后载入测试副本，旧版从 4 条未读变为 0 条。相同流程在修复版保留 8/8 条原有建议，实际渲染 8 张卡片，未读在进入「建议」页后归零。
  - FM27 实机鼠标点击「到对话继续」，切换到对话页并在输入框带入对应建议的追问草稿。已有草稿保持原文，带提案的卡片仍可确认应用。
- **免切页直连写入**：
  - **团队训练免切页实机通过。** 在非训练页先确认 2 月 10 日第 2 课次从「进攻组织」改为「传球风格」。执行返回 `Applied`，全局原生日历和之后打开的训练总览均回读「传球风格」，同日相邻课次保持原值。重载测试副本后再次确认正向修改，并通过新提案改回「进攻组织」，两次均返回 `Applied`。
  - **比赛课次保护实机通过。** 尝试改动 2 月 11 日第 2 课次，确认返回 `Rejected`、0 步提交，原生日历仍显示「旅途中／比赛／旅途中」。
  - `ApplyPreMatchRole` 已改为原生 `PositionRole` 绑定写入，并在写入前预绑定一帧；实机将 AML 槽位 9 从 `Winger` 改为 `Inside Forward`，`/proposals/confirm` 返回 **`Applied`**（before `Winger` / after `Inside Forward`），`/snapshot` 回读首发槽位 9 为 `Inside Forward`。
  - **个人临场微调（实机通过）**：在 `v040-takeover-test.fm` 中通过 DGX 暂存林良铭（ID `23232280`、槽位 `9`）的「简单至上」。02:45 确认后原生队列返回 `Apply / 9`，03:25 回读 `Active / 9`，03:35 从助教界面确认停用后原生队列返回 `Remove / 9`，09:10 回读 `Applied`，两条列表均为空。全程未打开原生微调菜单，复查未重复写入。发送原生底栏的 `PersonReference` 修正了前一版的 `targetPlayerIndex=-1`。

## WP1–WP5 实机记录（2026-11-28 – 2026-11-29）

- 游戏版本为 `27.1.1.2511875`。插件与核心库保持 `net6.0`，WSL 下 `dotnet build -c Release` 0 警告 0 错误，`dotnet test -c Release --no-build` 22/22 全绿（含 2 项真实 DGX 调用）。原档 `/agent/tools` 与 `/agent/skills` 分别返回 15 与 6 项；主线程轻量头首次冷读 `9.11 ms`，预热样本约 `0.35 ms`。
- 原档 `t t-北京国安.fm` 实机核对三页签、Enter 发送、流式工具胶囊与对话内联确认卡；战术页逐项列出 11 名首发槽位及有球/无球职责、9 名替补、富川友谊赛情报，以及张玉宁合同与个人训练。富川缺正式对手报告时未虚构其无球阵型或逼抢细节。
- 分支 A（`t t-北京国安-agent-A.fm`）：比分从 0–0 漂移到 1–0 后旧临场提案返回 `Stale`（0 步提交）；完赛后原生读回富川 5–1 北京国安、6 粒进球、换人与 xG `2.17–1.46`；张玉宁个人训练附加重点从「无」改为「把握机会」返回 `Applied` 并经原生页面核对一致；重启后原分支键、偏好、历史与提案均完整恢复。
- 分支 B（`t t-北京国安-agent-B.fm`）：切换后验证与分支 A 完全隔离（`Marker=0 / Pending=0 / History=0 / Applied=0`，张玉宁个人训练为「无」）；团队训练实测将 `2026-02-10` 第 2 课次（`slotIndex=1`）从「进攻组织」改为「传球风格」，返回 `Applied` 并经原生训练日历回读一致；比赛第 3 分钟启用 `PressLessAggressively` 立即返回 `PendingInGame`，第 4 分钟生效转入 `Active`，随后发送取消操作并在第 7 分钟停用、`/proposals/recheck` 返回 `Applied`（`Active=[] Pending=[]`）。
- 实机联调期间定位并修复两处 FM27 `27.1.1` 运行时细节：`FM.UI.TacticalTweak` 底层类型为 `byte`（修复 `NormalizeTweakId` 中 `Enum.IsDefined` 传入 `int` 导致 `ArgumentException` 及 `Enum.GetName` 泛型化），以及 `TacticPendingTweakOps` 动态记录中的操作类型字段名为 `TacticTweakPendingOpKind`（`0=None / 1=Apply / 2=Remove`，修复取消微调入队时被误判为 `Apply` 的问题）。

## v0.4.0 后续实机复测（2026-11-29）

| 项目 | 实机执行和回读 |
|---|---|
| 建议只在建议页 | 在 Windows FM27 27.1.1.2511875 的测试副本点击有数量标记的「建议」，显示 12 张卡。点「到对话继续」后输入框带入草稿，对话没有重复的建议卡。 |
| 球队训练强度 | 从战术页在测试副本确认体况档 3「状况好」由普通强度改为一半强度，Applied。再确认恢复普通强度，Applied。 |
| 个人训练强度 | 在原生「训练强度」页确认侯森（23027077）由自动改为一半强度，然后恢复自动。两次得到 Applied，并回读球员强度档位与自动标志。 |
| 报价提醒 | 两条原生独立租借报价（消息 1717 与 401）分别出现在建议页。 |
| 临场换人 | 富川对北京国安，Agent 按实时槽位暂存 dd765b9674。01:57 确认张玉宁换下法比奥·阿布雷乌，PendingInGame。进球后在原生提示选择继续该换人，05:22 复查返回 Applied，槽位 10 为张玉宁，剩余换人次数由 15 降至 14。复查没有重复提交。 |
| F8 | Windows FM27 比赛画面实测，按 F8 打开助教，再按 F8 收起。 |
| 青训重点观察 | 载入测试副本后留在战术上下文，由原生青训名单触发「青训重点观察 · 卢同赟」（2000533061），建议类型为 GlobalYouthWatch。 |
| 无探针构建 | Windows 运行 eea8eff 构建，Agent 从训练概况生成 345d422ba9，确认修改后 Applied，再确认恢复后 Applied。测试存档文件 SHA-256 与接手时一致。 |

## v0.3.0 迭代实机验收记录（2026-11-29）

- **构建与自动化测试**：WSL 下 `dotnet build Fm27AiAssistant.slnx -c Release` **0 警告 0 错误**，`dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release --no-build` **41/41 通过**（含 `GlobalPreferencesStoreTests` 9 项 + `V030AcceptanceTests` 10 项，含真实 DGX 主动建议生成）。
- **WP1 双层偏好（全局 `AGENTS.md` + 本档优先覆盖 + 双分支隔离 + 手动编辑生效）**：
  - 主菜单未加载存档时对话写入两条全局偏好（`战术风格偏好`、`青训使用偏好`），并行调用 `update_save_memory(scope="global")` 成功落盘至 `C:\Users\pangzixiang\AppData\Local\FM27AiAssistant\AGENTS.md`（耗时 `8809 ms`）；
  - 载入 `v030-acceptance-A.fm`（`v030-acceptance-a-fm-9e2e6acf6af7`）写入本档偏好 `战术风格偏好 = 低位稳守反击，不打高位逼抢`，实测问答与比赛主动建议均按 **本档优先覆盖全局**、未覆盖项沿用全局执行；
  - 切换至 `v030-acceptance-B.fm`（`v030-acceptance-b-fm-8dbfd1e03ad0`）核验本档偏好为 `[]`（分支 A 零泄漏）、全局规则自动生效；直接在磁盘向 `AGENTS.md` 追加 `## House Rules`（友谊赛体能红线 75%）后无需重启即刻在新对话中被准确读取并引用（`4634 ms`）。
- **WP2 第 2 页签（「存档记忆」）与第 3 页签（「模型设置」）**：
  - 在 `540px` 标准宽度、主菜单态与已加载存档态下实机截屏核验：顶部作用域切换、`偏好项` / `内容 + 保存` 行、`编辑全局原文` 按钮及深色 5 卡片（含逐条 `编辑` / `×` 按钮与原文预览）零挤压、零重叠、零空白（实机修复了加载存档后 `_prefKeyField` `flexGrow` 纵向压扁问题）；
  - 设置页确认默认 `主动推送 · 全阶段`、`浮条提醒：开`、`主动思考模式：关闭`。
- **WP3 主动建议推送与一键确认应用**：
  - 抽屉关闭状态下进入对阵富川的比赛，引擎自动捕捉 `MatchDugoutHint`（0'）并与诊断触发的 `MatchFatigueDrop` 一并推送（`generatedByRuleFallback: false`）；截屏确认右侧拉手亮起琥珀徽章 `●2` 并弹出 `340px` 半透明浮条（含 `✓ 确认并应用 / 打开对话 / 忽略`）；
  - 确认应用主动提案 `PressLessAggressively` 返回 **`PendingInGame`**（`Pending=[Apply:PressLessAggressively]`），随后取消微调返回 **`Applied`**（`Pending=[]`）；
  - 过时指纹触发 **`Stale`**（0 步提交）；设置切换 `proactiveAdviceMode = "off"` 后未读数与浮条立即归零静音（`unread: 0, toastVisible: false`）。
- **WP4 实机读回与动作边界**：
  - 比赛日底部球员条实机回读 `hasLiveLineupReadback: true`、`subsRemaining: 15`、11 名首发真实实时体能 `99`、`MatchFrame.CommentaryEvents` 红黄牌，且 `ActivePlayerTweaks` / `PendingPlayerTweaks` 与团队微调彻底拆分不互相污染；
  - 招募页实机回读球员数据库 14 名可见候选（真实 ID、年龄、身价区间、周薪区间与未侦察项）与职员数据库 23 名可见候选，并修复 `.nonplayertable` 误匹配 `.playertable`、数字 `ScoutedBestPosition` 位掩码解码及 `MultiColumnListView` 同行 Y 坐标文字单元格采集；
  - 严格遵守「未 100% 实机回读验证通过的写入不向 Agent 开放」红线：`TogglePlayerTacticalTweak`（实机入队但 `TargetPlayer` 原生槽位映射仍返回 `-1`）、`MakeMatchSubstitution`（需专用菜单行派发器）暂未开放至 `AgentToolRegistry`；`ApplyPreMatchRole` 保留严格安全门控（无精确绑定上下文时拒绝提交，不误改游戏）。

## v1.0.0 战术/定位球/训练可修改与删除

| 项目 | 自动化/构建证据 | FM27 实机状态 |
| --- | --- | --- |
| 战术槽读取（数量、名称、当前槽） | `V100AcceptanceTests.TacticReadIncludesSlotsAndInstructionCatalogue` 通过 | 未执行 |
| 球队/球员指令读取与前后值 | 同名测试与 `TacticProposalReadsBeforeAfterAndDispatchesTheSemanticStep` 通过 | 未执行 |
| 角色锁定指令拒绝 | `PlayerInstructionLockedByRoleIsRejected` 通过 | 未执行 |
| 清空最后战术/槽名漂移拒绝 | `ClearSlotRejectsLastTacticAndMismatchedPreview` 通过 | 未执行 |
| 当前槽/空槽切换校验 | `SwitchSlotRejectsTheActiveSlotAndAcceptsAnEmptyOneOnlyWhenValid` 通过 | 未执行 |
| 定位球 routine 读取与目标/职责校验 | `SetPieceReadAndProposalValidateAgainstTheRoutine` 通过 | 未执行 |
| 个人训练清除提案 | `ClearIndividualTrainingProposesTheNativeNoneValue` 通过 | 未执行 |

发布检查：`dotnet build Fm27AiAssistant.slnx -c Release` 通过；离线测试 72/72 通过。1.0.0 未做 FM27 实机写入验收，新增战术页/定位球页/个人训练页路径需要后续按上表逐项核对。

## v1.0.1 8 域读写与显式切页实机验收（2026-12-01）

测试环境：本机 Windows Steam FM27 `27.1.1.2511875`（Build `26797085`，中文界面），独立测试存档 `v040-takeover-test.fm`（北京国安 `2026-02-07`）与 `v040-gap-contract-test.fm`（北京国安 `2026-07-04` 推进至 `2026-07-10` 对阵武汉三镇赛前，均未保存）。

| 域 | 实机只读验证 | 实机写入与回读验证（`propose_*` → `confirm_proposal` → 回读） |
| --- | --- | --- |
| 1. 定位球主罚者 | `get_set_piece_takers("corner")` 读回右路 3 人、左路 3 人 | `move`（池忠国→#1 并还原张稀哲→#1）、`add`（林良铭）、`remove`（林良铭）全部 **`Applied`** |
| 2. 点球顺序与规则 | `get_penalties` 读回 3 名主罚者与 3 条规则开关 | `set_rule`（`allow_two_goals` 开→关）、`move`（张玉宁→#1 并还原法比奥）、`add`（李磊）、`remove`（李磊）全部 **`Applied`** |
| 3. 队长 / 副队长 / 顺位替补 | `get_captains` 全局+开页读回正副队长、顺位与候选名单 | `set_captain`（张稀哲→张玉宁）、`set_vice_captain`（法比奥→李磊）、`quick_pick_standins`、`remove_standin` 全部 **`Applied`** |
| 4. 整周训练风格 | `get_training_week_styles` 读回 4 周（含不可编辑周与 3 个可编辑周） | `propose_training_week_style` 将 `2026-02-09` 改写为「季前 - 中期」返回 **`Applied`** |
| 5. 教练分工（9 区） | `get_coach_assignments` 读回 9 区工作量/星级与全部教练×9 格 | `assign`（郝海智 `def_tact` 2.5★）、`unassign`、`clear_all`（0 项）、`auto_assign`（13 项）全部 **`Applied`** |
| 6. 师徒小组 | `get_mentoring_groups` 全局+开页读回分组及成员性格 | `create`（新建「辅导小组1：林良铭、张稀哲、张玉宁」）、`disband`（解散回读 `0 groups`）全部 **`Applied`** |
| 7. 球员习惯训练 | `get_player_traits("23221070")` 读回可忘掉与 30+ 可学习惯 | `learn`（背身拿球）、`cancel`、`unlearn`（第一时间射门）、`cancel` 全部 **`Applied`** |
| 8. 对手指令 | 友谊赛 `v040-takeover-test.fm` 正确标记 `isFriendly=true`；正式比赛（中超 vs 武汉三镇赛前）读回全部 11 名首发与 4 项指令选项 | `apply_advice`（生效 1 项）、`set_player`（郭嘉宇 `marking=从不`）、`clear`（回读 `0 active`）全部 **`Applied`** |
| 显式切页 & 控制台 | `navigate_to_screen` 成功切换全部受支持页面；`BepInEx.cfg` 关闭控制台后启动无终端弹窗 | 40 个 MCP 工具全量通过 `V101AcceptanceTests` + `McpBridgeAcceptanceTests`（78/78 离线测试通过） |
