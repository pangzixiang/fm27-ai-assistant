# FM27 AI 助教首版验收清单

目标环境：Windows Steam 版《Football Manager 27》（AppID `4530370`，Steam Build `26797085`，版本 `27.1.1.2511875`，Unity `6000.3.18f1-custom`，语言 `schinese` / `chinese`）。

| 编号 | 验收项（PLAN.md） | 自动化测试覆盖 | FM27 实机核验状态 | 证据说明 |
| --- | --- | --- | --- | --- |
| 1 | 游戏内入口、DGX 配置与问答耗时 | `Criterion1_ConfigSaveMaskingAndOfflineGracefulFallback` + `LiveDgxIntegrationSmokeTest_WhenLocalKeyAvailable` + `LiveDgxIntegration_AgentToolCallingSmokeTest_WhenLocalKeyAvailable`（均通过） | **已实机通过** | BepInEx 6.0.0-be.791 加载插件；原生 UI Toolkit 挂载至 `UIHighlighting` / `MainUIDocument`，右侧贴边拉手与三页签（「对话」「存档记忆」「模型设置」）及 FM27 原生中文字体 `NotoSansSC-Regular SDF` 显示正常；`/agent/tools` 返回 15 项、`/agent/skills` 返回 6 项；轻量头冷读 `9.11 ms`、预热约 `0.35 ms`；实连 DGX `DeepSeek-V4.1-Flash-1017` 并行工具调用与实时工具胶囊正常 |
| 2 | 赛前设置（有球/无球职责、首发、替补、真实开球阵容） | `Criterion2_PreMatchMissingIntelAndEligibilityGuard` + `Agent_ReActLoop_ExecutesReadToolsInParallelAndAnswersGrounded`（均通过） | **已实机通过** | 在 `t t-北京国安.fm` 实机跑通 3 步战术向导与 6 步定位球向导，建成 `积极进取4-3-3 后腰 拉边 - 控制球权`（11 首发 + 9 替补）；战术页准确读回 11 首发位置与有球/无球角色、9 名替补；进入比赛日后读回 11 人真实开球阵容与 15 项原生 `availableTeamTweaks` |
| 3 | 赛中原生微调应用、待生效/已生效/无法确认区分、比分变化重生成、取消微调 | `Criterion3_LiveTweakPendingAppliedCancelAndStaleScoreGuard` + `Agent_WriteTool_StagesProposalWithoutMutatingGame`（均通过） | **已实机通过** | 分支 B 比赛第 3 分钟通过 Agent 暂存并确认启用 `PressLessAggressively`（减少压迫强度），立即回读 `PendingInGame`（`Pending=[Apply:PressLessAggressively]`），第 4 分钟生效转入 `Active=[PressLessAggressively]`；随后暂存并确认取消（`turnOff=true`），第 7 分钟停用回读 `Active=[] Pending=[]`、`/proposals/recheck` 返回 `Applied` 且不重复提交；分支 A 实测比分从 0–0 漂移到 1–0 时原提案返回 `Stale`（提交 0 步）；同步修复 `FM.UI.TacticalTweak` `byte` 枚举转换与 `TacticTweakPendingOpKind` 字段读取 |
| 4 | 一周双赛轮换、周课表冲突校验、团队与个人训练写入回读 | `Criterion4_DoubleGameweekTrainingConflictCheckAndSafeApply`（通过） | **已实机通过** | 实机读回 21 个周日历时段及恢复/休息/旅途保护槽；分支 A 将张玉宁（ID `23221070`）个人训练附加重点从「无」改为「把握机会」，返回 `Applied` 且原生训练页与回读一致；分支 B 将 `2026-02-10` 周二第 2 课次（`slotIndex=1`）从「进攻组织」改为「传球风格」，返回 `Applied` 且原生训练日历回读一致 |
| 5 | 球员角色适配、未充分球探候选区间、文字粒度职员与可追溯排序 | `Criterion5_PersonnelPreservesScoutRangesAndTextStaffGranularity`（通过） | **已实机通过** | 原档实测富川友谊赛缺少正式对手球探报告时未虚构无球阵型与逼抢细节；张玉宁深层档案（合同 `2028-12-31`、常规先发、个人训练）、俱乐部预算与三大部门职员编制缺口均准确读回；属性区间与文字粒度职员保留经核心单元测试覆盖 |
| 6 | 赛后统一时间线复盘与青训/外租/续约跨次问答带回 | `Criterion6_PostMatchUnifiedTimelineAndYouthLoanContractPersistence`（通过） | **已实机通过** | 分支 A 完赛后通过原生赛程与绑定核对富川 5–1 北京国安、6 粒进球、换人与 xG `2.17–1.46` 并保存；重启后准确回读原分支键、执教偏好标记、对话历史与历史提案 |
| 7 | 同俱乐部双存档分支隔离、DGX 离线可用、部分应用止损、禁用模组恢复 | `Criterion7_SameClubSaveBranchIsolationPartialStopAndUnverifiedIdempotency` + `Agent_UnsupportedToolsError_GracefullyFallsBackToLegacyGroundedPrompt`（均通过） | **已实机通过** | 同一俱乐部两个独立存档 `t t-北京国安-agent-A.fm` 与 `t t-北京国安-agent-B.fm` 实机切换验证：B 分支未带入 A 的偏好标记、历史、提案或已应用记录（`Marker=0 / Pending=0 / History=0 / Applied=0`），且张玉宁个人训练分别为「把握机会」与「无」；重命名 `winhttp.dll` 与 `doorstop_config.ini` 为 `.disabled` 后 `fm.exe` 纯净启动且 `127.0.0.1:5727` 关闭，恢复启用正常 |

## WP1–WP5 实机记录（2026-11-28 – 2026-11-29）

- 游戏版本为 `27.1.1.2511875`。插件与核心库保持 `net6.0`，WSL 下 `dotnet build -c Release` 0 警告 0 错误，`dotnet test -c Release --no-build` 22/22 全绿（含 2 项真实 DGX 调用）。原档 `/agent/tools` 与 `/agent/skills` 分别返回 15 与 6 项；主线程轻量头首次冷读 `9.11 ms`，预热样本约 `0.35 ms`。
- 原档 `t t-北京国安.fm` 实机核对三页签、Enter 发送、流式工具胶囊与对话内联确认卡；战术页逐项列出 11 名首发槽位及有球/无球职责、9 名替补、富川友谊赛情报，以及张玉宁合同与个人训练。富川缺正式对手报告时未虚构其无球阵型或逼抢细节。
- 分支 A（`t t-北京国安-agent-A.fm`）：比分从 0–0 漂移到 1–0 后旧临场提案返回 `Stale`（0 步提交）；完赛后原生读回富川 5–1 北京国安、6 粒进球、换人与 xG `2.17–1.46`；张玉宁个人训练附加重点从「无」改为「把握机会」返回 `Applied` 并经原生页面核对一致；重启后原分支键、偏好、历史与提案均完整恢复。
- 分支 B（`t t-北京国安-agent-B.fm`）：切换后验证与分支 A 完全隔离（`Marker=0 / Pending=0 / History=0 / Applied=0`，张玉宁个人训练为「无」）；团队训练实测将 `2026-02-10` 第 2 课次（`slotIndex=1`）从「进攻组织」改为「传球风格」，返回 `Applied` 并经原生训练日历回读一致；比赛第 3 分钟启用 `PressLessAggressively` 立即返回 `PendingInGame`，第 4 分钟生效转入 `Active`，随后发送取消操作并在第 7 分钟停用、`/proposals/recheck` 返回 `Applied`（`Active=[] Pending=[]`）。
- 实机联调期间定位并修复两处 FM27 `27.1.1` 运行时细节：`FM.UI.TacticalTweak` 底层类型为 `byte`（修复 `NormalizeTweakId` 中 `Enum.IsDefined` 传入 `int` 导致 `ArgumentException` 及 `Enum.GetName` 泛型化），以及 `TacticPendingTweakOps` 动态记录中的操作类型字段名为 `TacticTweakPendingOpKind`（`0=None / 1=Apply / 2=Remove`，修复取消微调入队时被误判为 `Apply` 的问题）。
