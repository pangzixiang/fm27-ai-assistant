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
| `SetTacticStyle` / `SetTacticMentality` | `style` / `mentality` | 非比赛态；需打开战术页 | 战术页原生下拉（`TacticalStyleDropdown` / `MentalityDropdown`） | 回读 `Human.Team.Tactic` 的风格/心态字段 |
| `ApplyPreMatchTeamInstruction` | `instructionId`, `optionId` | 非比赛态 | 免切页绑定写 `SelectedTeamInstructionOption`（虚拟 scope + `TeamInstructionID`） | 重建 scope 回读同一字段 |
| `ApplyPlayerInstruction` | `slotIndex`, `instructionId`, `optionId` | 非比赛态；角色锁定的指令拒绝 | 免切页绑定写 `SelectedPlayerInstruction`（`TeamSelectionIndex` + `PlayerInstructionGroupID` + 相位） | 同字段回读；角色锁定项不可写 |
| `SwitchTacticSlot` | `slot` (1–3) | 非比赛态；目标槽有效且非当前槽 | 战术页 `EventFmxSetTacticSlot` 按钮真实点击 | `CurrentTacticSlot` 回读 |
| `CopyTacticSlot` | `sourceSlot`, `targetSlot` | 非比赛态；目标槽为空、总槽位 < 3 | 战术页 `add-data` 复制战术子菜单 | `TacticCount` 与目标槽名称回读 |
| `ClearTacticSlot` | `slot`, `expectedCurrent` | 非比赛态；不能清空最后一个战术；槽名必须与预览一致 | 战术页 `modify-data` 第 9 行 + `deleteTacticConfirmation` 原生对话框 | `TacticCount` 减少、目标槽失效 |
| `DeleteSavedTactic` | `fileName` | 任意非只读状态 | 删除游戏 `Documents\Sports Interactive\Football Manager 27\tactics` 下的 `.fmf` | 文件不存在 |
| `ApplySetPieceRoutine` | `kind`, `operation` (`set_delivery`/`set_aim`/`set_duty`), `delivery`/`aim`/`place`/`duty`/`otherwise` | 非比赛态；需打开定位球页 | 定位球页原生 delivery/aim/duty 控件 | 重读页面 routine |
| `ClearIndividualTraining` | `target_player_id`, `part` (`focus`/`role`/`oop`/`intensity`) | 非比赛态；需打开个人训练/训练强度页 | 原生下拉选择“无/None”；强度走 `-1` 自动 | 球员训练字段回读 |
| `ManageSetPieceTakers` | `kind`, `side` (`right`/`left`), `operation` (`move`/`add`/`remove`), `player`, `fromOrder`, `toOrder`, `expectedCurrent` | 非比赛态；需定位球主罚者页 | `StreamedTable.OnMoveItemInternal` / `OnRemoveItemInternal` 与候选勾选 + `EventFmxAddSetPieceRightFooter`/`LeftFooter` | 延迟后重读左右侧主罚者列表验证顺序与成员 |
| `ManagePenalties` | `operation` (`set_rule`/`move`/`add`/`remove`), `rule`, `enabled`, `player`, `fromOrder`, `toOrder`, `expectedCurrent` | 非比赛态；需点球页 | `SICheckBox.SimulateCheckboxClick`、`StreamedTable` 移动/删除与 `EventFmxAddPenaltyTakersToArea` | 重读点球顺序与 3 条规则开关状态 |
| `ManageCaptains` | `operation` (`set_captain`/`set_vice_captain`/`quick_pick_standins`/`add_standin`/`remove_standin`/`clear_standins`), `player`, `expectedCurrent` | 非比赛态；需队长页 | `.ChangeCaptain`/`.ChangeViceCaptain` 下拉 + 确认对话框；`EventFmxCaptainQuickPick` / `EventFmxAddCandidatesToCaptainStandin` / `TableRemoveElement` | 回读 `Human.Team.Captain` / `ViceCaptain` 与 `StandInTable` |
| `SetTrainingWeekStyle` | `weekDate` (`yyyy-MM-dd`), `style` | 非比赛态；需训练概要页且目标周可编辑 | `TrainingScheduleSelectorPopup` 浮层选择风格 | 重读目标周的 `TrainingScheduleSelectorPopup` 标题 |
| `ManageCoachAssignments` | `operation` (`assign`/`unassign`/`auto_assign`/`clear_all`), `coach`, `area` | 非比赛态；需教练分配页 | 教练×9 区复选框点击、`EventFmxAssistantAssignCoaches`、`EventFmxClearCoaches` | 回读目标教练单元格、星级与工作量 |
| `ManageMentoringGroups` | `operation` (`create`/`disband`/`auto_assign`), `player1`/`player2`/`player3`, `groupName`, `expectedCurrent` | 非比赛态；需师徒指导页 | `EventFmxAddMentoringGroup` + 候选表勾选 + `EventFmxEditMentoringGroup`；`EventFmxDeleteMentoringGroup`；`SpeakToAction` | 回读 `Human.Team.MentoringGroups` 成员与分组数 |
| `ManagePlayerTrait` | `player`, `operation` (`learn`/`unlearn`/`cancel`), `trait`, `expectedCurrent` | 非比赛态；需球员训练页 | `#ActionsBar` 上下文菜单（学习/忘掉/取消习惯训练） | 重开 `#ActionsBar` 回读当前习惯训练状态 |
| `ManageOppositionInstructions` | `operation` (`apply_advice`/`set_player`/`clear`), `player`, `field` (`marking`/`pressing`/`tackling`/`foot`), `value`, `expectedCurrent` | 正式比赛赛前；需对手指令页 | `ApplyAllAdviceButton`、`EventFmxOppositionInstructionsClear`、对手球员 `tactic.oppositionplayer*` 下拉 | 回读对手球员 4 项指令状态 |
| `InitializeTacticAndLineup` / `InitializeSetPieces` | `target` 及适用向导参数 | 游戏显示需要初始化 | 原生初始化向导 | 回读阵型、名单或定位球初始化状态 |

## v1.0.0–v1.0.1 新增只读与导航工具

| 工具 | 关键参数 | 数据来源 | 说明 |
| --- | --- | --- | --- |
| `get_tactic_instructions` | `scope` (`team`/`players`/`all`), `slot_index?`, `phase` (`ip`/`oop`/`both`) | 免切页绑定：`data.TacticTeamInstruction` / `data.TacticPlayerInstructionGroup` 与 `Human.Team.Tactic` | 返回指令 ID、当前值、可选值 ID 与角色锁定标记；`propose_tactic_change` 使用这些 ID |
| `get_set_pieces` | `kind` (`corner`/`freekick`/`wide`/`deep`/`throw`) | 定位球页可见控件（delivery 按钮、aim 按钮/下拉、duty 下拉） | 页面未打开时返回 `navigationHint`；`propose_set_piece_change` 使用返回的 kind/place/duty |
| `get_set_piece_takers` | `kind` (`corner`/`freekick`/`wide`/`deep`/`throw`) | 定位球主罚者双侧 `StreamedTable` | 页面未打开时返回 `navigationHint` |
| `get_penalties` | 无 | 点球页 `StreamedTable` 与 3 个规则 `SICheckBox` | 页面未打开时返回 `navigationHint` |
| `get_captains` | 无 | 全局 `Human.Team.Captain`/`ViceCaptain` + 队长页下拉与顺位表 | 免切页可读正副队长，开页可读顺位替补与候选列表 |
| `get_training_week_styles` | 无 | 训练概要页各周 `TrainingScheduleSelectorPopup` | 页面未打开时返回 `navigationHint` |
| `get_coach_assignments` | 无 | 教练分配页 9 区工作量/星级与教练×9 区网格 | 页面未打开时返回 `navigationHint` |
| `get_mentoring_groups` | 无 | 全局 `Human.Team.MentoringGroups` + 师徒指导页操作状态 | 免切页可读分组与成员 |
| `get_player_traits` | `player` | 球员训练页 `#ActionsBar` 菜单 | 页面未打开时返回 `navigationHint` |
| `get_opposition_instructions` | 无 | 赛前对手指令页对手球员 4 项 `SIDropdown` | 友谊赛自动标记 `isFriendly=true`；页面未打开时返回 `navigationHint` |
| `navigate_to_screen` | `screen`, `kind?`, `player?` | 原生导航菜单、子页签与球员训练入口 | 显式切页工具（允许白名单页面；比赛中禁止切主页面）；只读 `get_*` 工具绝不静默切页 |

## v2.0.0 纯 MCP 全自动游玩、画面素材记录与自检反馈工具（76 工具总集）

- **时间推进、阻塞诊断与弹窗**：`get_game_flow_state`（支持主菜单无存档调用）、`advance_game`（原生 `ContinueGameEvent` / `continue-button` 推进并在阻塞点停下）、`respond_dialog`（`FMDialogHandler` 主/次/取消及面板按钮应答）。
- **收件箱与对话**：`list_inbox_messages`、`get_inbox_message`、`respond_inbox_message`（`SpeakToAction` / `EventFmxMarkAllHumanMessagesAsRead`）；`get_active_conversation`、`respond_conversation`（新闻发布会、更衣室喊话、球员与董事会谈话）。
- **比赛日完整生命周期与关闭动画**：`get_match_day_flow`、`control_match_flow`（`quick_pick_lineup`、`submit_team`、`kick_off`、`pause`、`resume`、`proceed_stage`、`skip_replay`、`leave_match`、`set_playback`——支持 `highlight_mode="commentary_only"` 关闭比赛动画、`replays="off"` 关闭回放、调节比赛倍速；**不开放 `instant_result` 与 `go_on_holiday`**）、`handle_dugout_advice`、`reset_match_tweaks`。
- **赛事报名、号码与存档**：`get_squad_registration`、`propose_squad_registration`、`get_shirt_numbers`、`propose_shirt_numbers`、`manage_save_game`（`list`/`save`/`save_as`/`load`/`continue_last`，支持主菜单读档与赛前 Checkpoint 另存为）。
- **转会、合同、检索与俱乐部治理**：`search_players`、`search_staff`、`get_transfer_offers`、`propose_transfer_offer_response`、`propose_transfer_or_loan_bid`、`propose_player_transfer_status`、`get_contract_negotiation`、`propose_contract_offer`、`get_staff_responsibilities`、`propose_staff_responsibility`、`propose_staff_action`、`get_board_and_vision`、`propose_board_request`。
- **自治策略**：`set_autonomy_policy`（`assisted` / `supervised` / `full_auto`，`full_auto` 下自动确认提案并在赛前自动执行 `save_as` Checkpoint）。
- **画面截取与故事/短视频素材记录**：`capture_game_screenshot`（Unity 原生 `ScreenCapture` 直出 PNG，作为 MCP 图片返回调用方，游戏机不留副本）、`record_story_moment`（写入 `%LOCALAPPDATA%\FM27AiAssistant\chronicle\<saveBranchKey>\moments.jsonl` 并自动附带比赛/日期元数据，截图随响应返回）、`query_story_moments`（按标签/球员/重要度筛选或导出 `video_storyboard` 分镜脚本 Markdown）。
- **AI 自检与 Bug/需求反馈**：`report_issue`（自动打包游戏流状态、可见 UI 控件探测、最近 25 条 MCP 调用审计与日志尾部至 `%LOCALAPPDATA%\FM27AiAssistant\issues\` + `INDEX.jsonl`，截图作为 MCP 图片返回调用方、不写入工单包）、`get_diagnostics_bundle`。

`get_tactics` 同时新增 `tacticCount` 与 `slots: [{slot, name, valid, active}]`，供切换、复制和删除前核对。

## 比赛中实时统计、心态与战术槽（`get_live_match_state` / `propose_tactic_change`）

### 读取

| 返回字段 | 数据来源 | 说明 |
| --- | --- | --- |
| `stats` | `LiveMatchStatsRules.BuildSummaryStatsDictionary` | `"{主} - {客}"` 汇总行（`Possession` 带 `%`、`xG` 两位小数），仅在双方都有该数据时出现，风格与赛后 `PostMatchReportSnapshot.DataHubSummary` 一致 |
| `liveStats` | 根绑定 `"Match"` → 稳定临时路径 `fm27ai.livestats.home` / `fm27ai.livestats.away`（`TryCopyNode($"{at}.Match", "Match")` + `TrySetIntNode($"{at}.isHomeTeam", 1/0)`）→ `{at}.Match.Stats.<Prop>` | 两侧类型化字段（控球、射门、射正、xG、角球、犯规、越位、黄/红牌、传球完成/尝试、传球成功率、抢断成功、绝佳机会、半机会、扑救）+ `raw`（其他非空原始键值）；`source` 为 `match.stats` 或 `none`，`capturedMinute` 为读取分钟 |
| `mentality` / `availableMentalities` / `mentalityDropdownEnabled` | 可见下拉（绑定路径以 `match.tactic.mentalitydropdown` 或 `MentalityDropdown` 结尾）→ `MatchTacticReference.MentalityString` → `tactic.Mentality` | 当前心态、下拉可选项（`m_choices`）、下拉是否可编辑（`enabledInHierarchy`；`false` 为喊话/刚调整后的冷却期） |
| `activeTacticSlot` / `tacticSlots` | `tactic.ActiveSlot + 1`、`MatchTacticReference.CurrentTacticSlot + 1`、`tactic.TacticSlots` | 1-based 当前槽与三个槽的 `slot`/`name`/`valid`/`active` |
| `opponentShapeNote` / `opponentLineup` | 非我方 `MatchTacticReference`（`FormationName` / `OOPFormationName`）、`Match.PlayerMatchStats`（`isHomeTeam=0`） | 尽力而为：读不到时 `opponentLineup` 为空列表、阵型为空，捕获所有异常，绝不影响主流程 |
| `injuredPlayers` / `pendingSubstitutions` / `lineup[...].injured` | 绑定树 `MatchInjuryType` / `IsInjured`（主动绑定）+ `MatchFrame.CommentaryEvents`（`EventPlayerInjuredForcedOff` 等）+ 首发槽待确认替补（`IsSub && !MatchWasSubbedOn`） | 明确标出场上重伤必换球员（`mustSubOff=true`）和战术面板中的待确认换人草稿；`get_match_day_flow` 同步填充 `injuryStopPlayer`，且 `close_panel(confirm_changes=false)` 严格点击「取消」不再误触「确认改变」 |

首次铺设统计路径后数据可能下一帧才就绪，因此 `Fm27GameGateway.CaptureSnapshotAsync` 在 `IsDuringMatch` 且首次绑定后统计为空时，会在非主线程等待约 250ms 并重读（最多 2 次），保证单次 `get_live_match_state` 即可稳定读回；绝不阻塞主线程。

### 比赛中可执行的动作

| 动作 | 适用状态 | 执行方式 | 回读 |
| --- | --- | --- | --- |
| `propose_tactic_change(set_mentality)` | 比赛中（`RequiresDuringMatch=true`），赛前/赛后仍走 Portal 战术页 | 比赛底栏可见心态下拉 `OnSelectionChangedInternal(index)`；底栏不可用时回退 `{matchTacticPath}.MentalityDropdown` 绑定；**绝不调用 `EnsureTacticsPageOpen()`**；下拉被禁用时直接失败并说明冷却期 | 优先比赛底栏当前标签 → `MatchTacticReference.MentalityString` → `tactic.Mentality`，按中英文别名比对，返回 `Applied` / `Unverified` |
| `propose_tactic_change(switch_slot)` | 比赛中（`RequiresDuringMatch=true`） | 必要时打开比赛内战术覆盖层（`MatchOpenTacticsEventContext` 主战术按钮，排除 Set Pieces 等子页签；否则发送 `MatchOpenTacticsEvent`），按 `EventFmxSetTacticSlot` + `ReadButtonSentNumber(b) == slot - 1` 点击，确认并关闭覆盖层；失败且覆盖层由助手打开时以 `confirm_changes=false` 恢复现场 | `tactic.ActiveSlot == slot - 1` 或 `MatchTacticReference.CurrentTacticSlot == slot - 1` → `Applied`；未立即变更但 `m_hasPendingTacticChanges` → `PendingInGame`；否则 `Unverified` |
| `set_style` / `copy_slot` / `clear_slot` / `delete_file` | 仅赛前/赛后 | 保持现有 Portal 战术页逻辑 | 不变 |

`GamePipeServer` 在比赛中会把这两个动作的步骤标志归一为 `RequiresDuringMatch=true, RequiresOutsideMatch=false`，因此不会被「仅限赛外」拦截；`ReadbackAsync` 对这两个动作走比赛内回读。

## 会话与诊断

- MCP 默认监听所有 IPv4 接口（`0.0.0.0:5728`）。其他电脑可直接通过 HTTP 使用同一套 MCP 工具；Windows 防火墙规则由安装脚本或维护 Skill 管理。插件通过当前用户的命名管道提供游戏接口。模型、会话和执教资料由客户端管理。
- `get_status` 的 `canApplyWrites` 显示游戏当下能否执行变更。客户端在会话中展示预览并等待玩家确认，再提交提案 ID 和预览版本。
- 提案及回执保存在当次 MCP 进程中，客户端断线重连可继续查询。同一提案只提交一次，重开游戏后需要生成新提案。
- `%LOCALAPPDATA%\FM27AiAssistant` 保存 MCP 网络设置和启动日志。游戏关闭后可用 `disable-mod.ps1` 暂停加载，用 `enable-mod.ps1` 恢复。
