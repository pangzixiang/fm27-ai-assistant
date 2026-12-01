# FM27 AI 助教：支持动作、参数、适用状态与回读契约

目标验证版本：Windows Steam 版《Football Manager 27》（AppID `4530370`，Build `26797085`，游戏版本 `27.1.1+2511875`，Unity `6000.3.18f1-custom`，语言 `schinese`）。

## 通用执行前置条件

MCP 先生成带前后对比的提案，玩家在自己的 Agent 会话里确认。客户端以提案 ID 和预览版本调用 `confirm_proposal`，再由 `ActionExecutionEngine` 校验并调用 FM27。

1. **核对预览**。用当前游戏数据重新计算预览，比较当时的目标与实际字段。比赛场景同时检查比分、阵容及界面状态。
2. **存档分支隔离核对**：验证 `live.Save.SaveBranchKey == proposal.SaveBranchKey`，切换存档或分支后拒绝执行并提示刷新。
3. **写锁与状态核对**：`game.GameProcessing == False`、`game.GameSaving == False`。
4. **部分应用止损**：多步骤提案中任一步失败或无法确认时，立即停止余项，回读当前实际状态并返回 `PartialStopped`。
5. **无法确认防重投**。重复确认返回原回执。`get_proposal_status` 对 `PendingInGame` 或 `Unverified` 提案执行只读回读。取消仅作用于待确认阶段。

## 动作清单

| 动作类型 (`AssistantActionKind`) | 关键参数 | 适用游戏状态 | 底层 FM27 写入方式 | 回读验证方式与状态 |
| --- | --- | --- | --- | --- |
| `ToggleTeamTacticalTweak` | `tweakId` (`FM.UI.TacticalTweak`), `turnOff` (`true`/`false`), `displayName` | 比赛中 (`game.IsDuringMatch == True`)；需校验比分/阵容/页面指纹未漂移，否则返回 `Stale` | `EventSubsystem.SendEvent(new FM.UI.ToggleTacticalTweakEvent { Target, Tweak, TurnOff })` | 延迟 ~450ms 后回读 `MatchTacticReference.TacticActiveTweaks` 与 `TacticPendingTweakOps`，明确区分 `Applied`（已生效/已停用）、`PendingInGame`（待生效/待取消）或 `Unverified`（无法确认） |
| `TogglePlayerTacticalTweak` | `tweakId`, `playerId`, `slotIndex`, `turnOff` | 比赛日可读实时阵容且球员仍在该槽位 | 在助教确认后发出 `FM.UI.ToggleTacticalTweakEvent`，`TargetPlayer` 使用比赛底栏的原始 `PersonReference` | 按同一球员槽位回读 `TacticActiveTweaks` 与 `TacticPendingTweakOps` 中的 `TacticTweakTargetPlayerIndex` |
| `ApplyPreMatchLineupSlot` | `slotIndex` (`0..10` 首发 / `>=11` 替补), `playerId` | 赛前非比赛态；校验球员未受伤、未停赛、具参赛资格 | 定位 `SIDropdown`（`TacticTeamSelectionDropdown*`），调用 `UpdateDropdownSelectionBinding` + `UIEventQueue.QueueEvents` | 回读 `tacticsteamselection` / `Position` 验证槽位实际球员 ID 与姓名 |
| `ApplyPreMatchRole` | `slotIndex`, `target_player_id`, `phase`, `role` | 赛前，目标球员仍在指定槽位 | 使用游戏返回的原生角色选项 | 回读 `Position.IPRole` / `OOPRole` 与球员 ID |
| `ApplyTeamTrainingSession` | `date`（`yyyy-MM-dd`）、`slotIndex`（0–2）、原生 `sessionName` | 非比赛态。只允许原生日历返回的可编辑课次 | FM27 `27.1.1.2511875` 可免切页调用日历卡片的原生编辑、选课与提交事件。训练页可走可见编辑器 | 按日期和槽位回读原生日历，核对课程名称与类型；比赛、旅途、恢复和休息时段受保护 |
| `ApplyIndividualTraining` | `target_player_id`, `additionalFocus` / `positionRoleFocus` / `intensityLevel` | 非比赛态 | 使用原生个人训练编辑器 | 回读球员训练字段确认生效 |
| `ApplyTeamTrainingIntensity` | `conditionBand`, `level` | 非比赛态 | 使用原生球队强度事件 | 按体况档回读实际强度 |
| `MakeMatchSubstitution` | `outPlayerId`, `inPlayerId` | 比赛中；校验替补健康与资格 | 比赛日换人事件（首版优先经预览核对后执行） | 回读场上阵容与替补席 |
| `InitializeTacticAndLineup` / `InitializeSetPieces` | `target` 及适用向导参数 | 游戏显示需要初始化 | 原生初始化向导 | 回读阵型、名单或定位球初始化状态 |

## 会话与诊断

- MCP 默认监听所有 IPv4 接口（`0.0.0.0:5728`）。其他电脑可直接通过 HTTP 使用同一套 MCP 工具；Windows 防火墙规则由安装脚本或维护 Skill 管理。插件通过当前用户的命名管道提供游戏接口。模型、会话和执教资料由客户端管理。
- `get_status` 的 `canApplyWrites` 显示游戏当下能否执行变更。客户端在会话中展示预览并等待玩家确认，再提交提案 ID 和预览版本。
- 提案及回执保存在当次 MCP 进程中，客户端断线重连可继续查询。同一提案只提交一次，重开游戏后需要生成新提案。
- `%LOCALAPPDATA%\FM27AiAssistant` 保存 MCP 网络设置和启动日志。游戏关闭后可用 `disable-mod.ps1` 暂停加载，用 `enable-mod.ps1` 恢复。
