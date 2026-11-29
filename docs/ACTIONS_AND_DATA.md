# FM27 AI 助教：支持动作、参数、适用状态与回读契约

目标验证版本：Windows Steam 版《Football Manager 27》（AppID `4530370`，Build `26797085`，游戏版本 `27.1.1+2511875`，Unity `6000.3.18f1-custom`，语言 `schinese`）。

## 通用执行前置条件

所有动作均经由 `ActionExecutionEngine` 严格校验后才调用 FM27：
1. **必须经玩家在游戏内确认**：模型只生成带前后对比（`ActionDiffItem`）的 `ActionProposal`，绝不静默写入。
2. **存档分支隔离核对**：验证 `live.Save.SaveBranchKey == proposal.SaveBranchKey`，切换存档或分支后拒绝执行并提示刷新。
3. **写锁与状态核对**：`game.GameProcessing == False`、`game.GameSaving == False`。
4. **部分应用止损**：多步骤提案中任一步失败或无法确认时，立即停止余项，回读当前实际状态并返回 `PartialStopped`。
5. **无法确认防重投**：切换类动作若返回 `Unverified`，记录状态并在下一次尝试时优先执行只读回读（`ReadbackStepAsync`），避免重复翻转开关。

## 动作清单

| 动作类型 (`AssistantActionKind`) | 关键参数 | 适用游戏状态 | 底层 FM27 写入方式 | 回读验证方式与状态 |
| --- | --- | --- | --- | --- |
| `ToggleTeamTacticalTweak` | `tweakId` (`FM.UI.TacticalTweak`), `turnOff` (`true`/`false`), `displayName` | 比赛中 (`game.IsDuringMatch == True`)；需校验比分/阵容/页面指纹未漂移，否则返回 `Stale` | `EventSubsystem.SendEvent(new FM.UI.ToggleTacticalTweakEvent { Target, Tweak, TurnOff })` | 延迟 ~450ms 后回读 `MatchTacticReference.TacticActiveTweaks` 与 `TacticPendingTweakOps`，明确区分 `Applied`（已生效/已停用）、`PendingInGame`（待生效/待取消）或 `Unverified`（无法确认） |
| `TogglePlayerTacticalTweak` | `tweakId`, `playerId`, `slotIndex`, `turnOff` | 比赛日可读实时阵容且球员仍在该槽位 | 在助教确认后发出 `FM.UI.ToggleTacticalTweakEvent`，`TargetPlayer` 使用比赛底栏的原始 `PersonReference` | 按同一球员槽位回读 `TacticActiveTweaks` 与 `TacticPendingTweakOps` 中的 `TacticTweakTargetPlayerIndex` |
| `ApplyPreMatchLineupSlot` | `slotIndex` (`0..10` 首发 / `>=11` 替补), `playerId` | 赛前非比赛态；校验球员未受伤、未停赛、具参赛资格 | 定位 `SIDropdown`（`TacticTeamSelectionDropdown*`），调用 `UpdateDropdownSelectionBinding` + `UIEventQueue.QueueEvents` | 回读 `tacticsteamselection` / `Position` 验证槽位实际球员 ID 与姓名 |
| `ApplyPreMatchRole` | `bindingPath`, `slotIndex`, `value` (IP/OOP Role) | 赛前战术页 | `BindingSubsystem.Set(..., Bindings.SetFlags.UpdateHandler)` | 回读对应 `Position.IPRole` / `OOPRole` 并比对变更前后值 |
| `ApplyPreMatchTacticSlot` | `bindingPath`, `slot` (`1..3`) | 赛前战术页 | 绑定属性写回 / 原生槽位切换事件 | 回读 `Tactic.CurrentSlot` 与 `TacticSlot{1..3}Name` |
| `ApplyPreMatchTeamInstruction` | `bindingPath`, `value` | 赛前战术页 | `BindingSubsystem.Set(..., Bindings.SetFlags.UpdateHandler)` | 回读指令路径值确认生效 |
| `ApplyTeamTrainingSession` | `date`（`yyyy-MM-dd`）、`slotIndex`（0–2）、原生 `sessionName` | 非比赛态。只允许原生日历返回的可编辑课次 | FM27 `27.1.1.2511875` 可免切页调用日历卡片的原生编辑、选课与提交事件。训练页可走可见编辑器 | 按日期和槽位回读原生日历，核对课程名称与类型；比赛、旅途、恢复和休息时段受保护 |
| `ApplyIndividualTraining` | `playerId`, `additionalFocus` / `positionRoleFocus` / `intensity`, `bindingPath` | 非比赛态 | 写入球员个人训练对应绑定路径 | 回读球员训练页绑定字段确认生效 |
| `MakeMatchSubstitution` | `outPlayerId`, `inPlayerId` | 比赛中；校验替补健康与资格 | 比赛日换人事件（首版优先经预览核对后执行） | 回读场上阵容与替补席 |

## 游戏内配置与数据存储边界

- **模型配置**：`%LOCALAPPDATA%\FM27AiAssistant\config.json`（含 API Base URL、Model、API Key、超时、思考开关；界面与接口日志中密钥脱敏展示）。
- **分存档记忆**：`%LOCALAPPDATA%\FM27AiAssistant\saves\<SaveBranchKey>.json`（按俱乐部 + 存档文件名 + 创建时间戳指纹隔离）。
- **模组禁用恢复**：执行 `scripts/disable-mod.ps1` 将 `winhttp.dll` 与 `doorstop_config.ini` 改名为 `.disabled`，不触碰任何 `.fm` 存档或游戏原文件。
