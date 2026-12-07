---
name: fm27-mcp-use
description: Connect an Agent to Football Manager 27 MCP, verify the active save, read game data, and preview and confirm game actions. Use for first connection, errors after restarting FM27, or a request about the running save.
---

# 使用 FM27 MCP

> **维护边界（只读）**：本技能由 `fm27-ai-assistant` 发版维护，升级时直接覆盖。游玩实战偏好与战术经验请写入 `fm27-play-notes`（并保持 ≤ 8 KB，已修 bug 及时删除）。

## 1. 连接与基础规范

- **连接**：玩家在游戏机从 Steam 启动 FM27 并载入存档；同机连 `http://127.0.0.1:5728/mcp`，局域网连 `http://<游戏机IPv4>:5728/mcp`（默认监听 `0.0.0.0:5728`，防火墙用 `fm27-mcp-maintenance` 管理）。
- **开场核对**：先调用 `get_status` 确认 `isLoaded`、`clubName`、`currentDate`、`saveBranchKey`、`canApplyWrites`；自治策略用 `set_autonomy_policy`（`assisted` / `supervised` / `full_auto`）。
- **预览确认与批量**：
  - 写入前先 `propose_*` 生成预览，确认后带原 `proposalId` + `previewVersion` 调 `confirm_proposal`（`full_auto` 下自动确认）。
  - 同一次决策的多个独立改动用 `propose_batch`（`items[{tool, arguments}]` 裸工具名，≤ 30 项，禁嵌套、禁混比赛内外）；纯战术批量用 `propose_tactic_change(operation="batch", changes=[...])`。
  - 返回 `Processing`/`Queued` 时用同一 `proposal_id` 调 `wait_for_proposal`；`PartialStopped` 表示在失败步停止、后续步骤未执行，先回读再仅重提剩余步；断线/未知结果先按 `request_id` 查 `get_proposal_status`。
- **只读与切页**：只读 `get_*` 不静默切页；需要特定页面时显式调用 `navigate_to_screen`（返回 `navigated`/`pageReady`/`route`）。

## 2. 日常推进、弹窗、对话与收件箱

- **主循环**：`get_game_flow_state` → 主菜单 `manage_save_game(load)` → 弹窗 `respond_dialog` → 对话/发布会 `get_active_conversation` + `respond_conversation` → 必答邮件 `list_inbox_messages` + `get_inbox_message` + `respond_inbox_message` → 比赛日 `get_match_day_flow` + `control_match_flow` → 无阻塞 `advance_game`。
- **弹窗**：`respond_dialog` 若同一弹窗重弹返回 `Rejected`（`reopened=true`），需游戏内处理勿死循环；若弹出下一个不同弹窗则按 `flowState.activeDialog` 继续应答。
- **发布会与下拉题**：`PressConferencePending` 时调 `advance_game(mode="step")` 进入；`respond_conversation` 同时支持按钮与 `SpeakToAction` 下拉选择型问题（如「选择一支球队 >」），按 `option_index` 作答；`end_talk` 若弹出确认框再调 `respond_dialog`。
- **必答信 / 需回应**：下拉型邮件（如季前集训）的 `actions` 展开为 `"<菜单>: <选项>"`；遇到 `NativeResponseRequired` 或必答信无动作且 grouping=0 时，调一次 `advance_game(mode="step")` 触发原生继续并核对结果。
- **长推进回执**：`advance_game` 返回 `PendingInGame` 或 `flowStateNeedsRefresh=true` 时，用 `wait_for_state_change(until="settled", expected_save_branch=原分支)` 等结算后重读。

## 3. 战术、新建空槽与定位球

- **查与改**：`get_tactics`、`get_tactic_instructions`、`propose_tactic_change`（支持 `set_style`/`set_mentality`/`set_team_instruction`/`set_player_instruction`/`switch_slot`/`copy_slot`/`clear_slot`/`delete_file`/`batch`；删除需传 `expected_current`，最后一个战术不可删）。球队/球员指令写入后自动轮询回读确认。
- **新建战术到空槽（含三中卫等不同阵型）**：`propose_setup_wizard(target="tactics", style=..., ip_formation=..., oop_formation=..., quick_pick=true|false)` 同时支持**新档初始化**与**已有战术时向空槽位（槽 2/3）新建不同阵型战术**（3 槽全满时先 `clear_slot`）。
- **定位球与赛前**：定位球页用 `get_set_pieces`/`propose_set_piece_change`（未初始化用 `propose_setup_wizard(target="set_pieces")`）；主罚/点球/队长/教练分工/师徒/球员习惯/对手指令分别有对应 `get_*`/`propose_*`。对手情报一站式用 `get_opponent_intel`（比赛中或免切页可将 `include_report_page`/`include_inbox_reports` 设为 `false`）。

## 4. 比赛日、实时监控与精彩片段回放

- **开球交接**：用 `control_match_flow(pause_on_start=true)` 推进到开球；加载中连续调用 `wait_for_state_change(until="match_ready", timeout_seconds=12)`（禁止 terminal `sleep`）；`ReadyPaused` 后立即调 `wait_for_match_event(resume_first=true, auto_pause_on_event=true, until_minute=5)`。
- **比赛监控**：始终用 `wait_for_match_event`（默认 `watch_events` 含进球/红黄牌/伤病/体能/阶段切换/弹窗，`timeout_seconds` 建议 25≤45），续调必传上次 `cursorSeq` 到 `since_seq`；`reason="stage_break"` 先处理阶段动作或对话/弹窗，`reason="match_loading"` 改等 `match_ready`。回顾流水用 `get_match_events`。
- **实况与临场调整**：
  - `get_live_match_state` 返回 `stats`/`liveStats`、阵容（`lineupSource`/`visibleStarters`/`injuredPlayers`/`pendingSubstitutions`）、`mentality`/`availableMentalities`/`mentalityDropdownEnabled`、`activeTacticSlot`/`tacticSlots`。
  - 换人看 `canMakeSubstitution`、`subsRemaining` 和 `substitutionStoppagesRemaining`（停表次数）。
  - 比赛中支持 `propose_tactic_change(operation="set_mentality" | "switch_slot")`：底栏下拉不可见时会自动打开比赛内战术浮层（绝不切到 Portal 战术页）、应用、确认并关闭；失败时以 `confirm_changes=false` 恢复现场。
  - 遇到「有受伤的球员」弹窗先 `respond_dialog`，再看 `injuredPlayers(mustSubOff=true)` 换人；草稿错乱用 `control_match_flow(action="close_panel", confirm_changes=false)` 清空。
- **进球后「确认战术调整」弹窗语义（必读）**：
  - 原生弹窗「确认战术调整」/ `"Confirm Tactical Changes"`（正文「在这个进球后照常进行战术变化」，按钮 是/否）：**选 `primary`（是/Yes）= 保留并照常执行待生效换人与微调；选 `secondary`（否/No）= 取消并丢弃待生效换人与微调**。弹窗快照的 `activeDialog.actionGuidance` 与 `respond_dialog` 回执都会明确提示。
- **精彩片段回放视图（`MatchReplay`）**：
  - 从收件箱赛报点开「观看精彩片段」会进入 3D 回放视图（阻塞 Continue 与 Save）：`get_game_flow_state` 报 `stage="MatchReplay"`、`blockers=[MatchReplay]`；`get_match_day_flow` 报 `phase="MatchReplay"` 且含 `leave_match`。直接调 `control_match_flow(action="leave_match")` 点击原生「离开比赛」退出（约 1–2 秒，返回 `Applied`），再继续推进或存档。

## 5. 转会、合同续约、报名、训练与 IGE

- **续约与自由球员**：
  - `propose_contract_offer(operation="start_renewal" | "start_free_agent")` 自动确认 FM27 的「开始合同协商？」原生弹窗并轮询最长 10s 确认谈判面板打开后才返回 `Applied`；若被其他弹窗阻塞返回 `PendingInGame`，未打开返回 `Unverified`。
  - `get_contract_negotiation` 返回 `stage`（`None/Started/Terms/Promises/Submitted/AwaitingResponse`）与 `nextAction`；若有弹窗阻塞会直接标明弹窗与按钮。若经纪人当场拒绝谈判仅剩 `退出会谈`，用 `respond_conversation(action="reply", option_index=0)` 退出。
- **外部引援与报价**：`search_players` 查全局库（自由身看 `isFreeAgent=true` 且 `canBeOfferedContract=true`）；`get_player_detail` 支持 `player_id`；对有合同球员用 `propose_transfer_or_loan_bid`，对自由身改用 `start_free_agent`。收件箱报价若 `get_transfer_offers` 返回 `inboxMessageId` 用 `respond_inbox_message`，返回 `ta:p*:r*` 用 `propose_transfer_offer_response`（传 `offer_id` + `expected_player`）。
- **报名与球衣号码**：报名看 `isWindowOpen`/`canConfirm`/`additionalRules`，编辑草稿后 `confirm`；球衣号码先 `navigate_to_screen(screen="shirt_numbers")` 再 `get_shirt_numbers` → `propose_shirt_numbers(assign)` → `confirm`。预备队/青训用 `get_squad(filter="reserves"|"youth")`。
- **训练**：整周训练风格 `propose_training_week_style`（返回 `Processing`，用 `wait_for_proposal` 取最终结果）；个人训练 `ApplyIndividualTraining`/`ClearIndividualTraining` 走原生 Interop 无需切页，且支持 `target_player_ids`（1–30 人快捷批量）。
- **主帅生涯与 IGE**：失业或寻职用 `get_job_centre`（`isPageOpen=false` 时先切 `portal`）+ `propose_manager_career_action`；开启 IGE 的存档可用 `get_ige_player_hidden_profile`/`get_ige_panel_state`/`propose_ige_edit`/`propose_ige_quick_action`。

## 6. 截图、素材与排障

- **截图与素材**：`capture_game_screenshot`、`record_story_moment(take_screenshot=true)`、`report_issue(include_screenshot=true)` 直接以 MCP PNG 图片返回调用方，游戏机不存副本；分镜用 `query_story_moments(format="video_storyboard")` 导出。
- **排障与工单**：遇 bug/卡死/UI 不匹配调 `report_issue`（自动打包状态、UI 探针、MCP 审计与日志到 `%LOCALAPPDATA%\FM27AiAssistant\issues\`）；深入排查用 `get_diagnostics_bundle(include_ui_probe=true)`。
- **断线恢复**：保留原任务与 `request_id`/`proposal_id`，重连后用 `get_status` + `get_proposal_status` 核对现场再继续；检查游戏机 `bootstrap.log`、`mcp.log` 与防火墙规则 `FM27AiAssistant-MCP`。
