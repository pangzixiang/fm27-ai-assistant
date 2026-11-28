# FM27 AI 助教首版验收清单

目标环境：Windows Steam 版《Football Manager 27》（AppID `4530370`，Steam Build `26797085`，版本 `27.1.1.2511875`，Unity `6000.3.18f1-custom`，语言 `schinese` / `chinese`）。

| 编号 | 验收项（PLAN.md） | 自动化测试覆盖 | FM27 实机核验状态 | 证据说明 |
| --- | --- | --- | --- | --- |
| 1 | 游戏内入口、DGX 配置与问答耗时 | `Criterion1_ConfigSaveMaskingAndOfflineGracefulFallback` + `LiveDgxIntegrationSmokeTest_WhenLocalKeyAvailable`（均通过） | **已实机通过（主菜单态）；待载入存档复核** | BepInEx 6.0.0-be.791 加载 `FM27 AI Assistant 0.1.0`；原生 UI Toolkit 挂载至 `MainUIDocument`（`button=(662,12 129x31)`、`drawer=(541,48 470x880)`、`fontApplied=True`）；游戏进程内 `/llm/test` `26 ms`（`DeepSeek-V4.1-Flash-1017`），`/chat` 端到端耗时 `2769 ms`，模型准确回读实机版本与语言；因当前 `games/` 无 `.fm` 测试存档，载入存档/比赛态上下文读回待创建测试存档后复核 |
| 2 | 赛前设置（有球/无球职责、首发、替补、真实开球阵容） | `Criterion2_PreMatchMissingIntelAndEligibilityGuard`（通过） | 待测试存档实测 | 代码已实现赛前战术/阵型/职责/选人读取、健康与资格校验、`SIDropdown` 选人与回读；需在单机测试存档进入战术页实测 |
| 3 | 赛中原生微调应用、待生效/已生效/无法确认区分、比分变化重生成、取消微调 | `Criterion3_LiveTweakPendingAppliedCancelAndStaleScoreGuard`（通过） | 待测试存档实测 | 代码已实现 `data.TacticalTweakTeamOptions`、`MatchTacticReference.TacticActiveTweaks`/`TacticPendingTweakOps`、`FM.UI.ToggleTacticalTweakEvent` 启停与防漂移/防重投；需在单机测试存档进入比赛日画面实测 |
| 4 | 一周双赛轮换、周课表冲突校验、团队与个人训练写入回读 | `Criterion4_DoubleGameweekTrainingConflictCheckAndSafeApply`（通过） | 待测试存档实测 | 代码已实现双赛周比赛/恢复/锁定时段冲突拦截、职员委托拦截及写入回读；需在单机测试存档双赛周训练页实测 |
| 5 | 球员角色适配、未充分球探候选区间、文字粒度职员与可追溯排序 | `Criterion5_PersonnelPreservesScoutRangesAndTextStaffGranularity`（通过） | 待测试存档实测 | 代码已实现有球/无球对比、球探区间保留、缺失项列举、文字粒度职员与可追溯评分；需在单机测试存档球探/职员页核对字段绑定 |
| 6 | 赛后统一时间线复盘与青训/外租/续约跨次问答带回 | `Criterion6_PostMatchUnifiedTimelineAndYouthLoanContractPersistence`（通过） | 待测试存档实测 | 代码已实现已应用微调与赛后事件并发标记时间线及青训/外租/到期合同自动写入分存档记忆；需实机赛后复核 |
| 7 | 同俱乐部双存档分支隔离、DGX 离线可用、部分应用止损、禁用模组恢复 | `Criterion7_SameClubSaveBranchIsolationPartialStopAndUnverifiedIdempotency`（通过） | **禁用模组恢复已实机通过**；双分支存档隔离待测试存档实测 | 实测重命名 `winhttp.dll` 与 `doorstop_config.ini` 为 `.disabled` 后，`fm.exe`（PID `35100`）纯净启动正常且 `127.0.0.1:5727` 关闭，重新启用后恢复；同俱乐部双存档分支隔离需创建分支 `.fm` 存档后实测 |
