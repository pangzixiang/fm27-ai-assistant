---
name: fm27-mcp-use
description: Connect an Agent to Football Manager 27 MCP, verify the active save, read game data, and preview and confirm game actions. Use for first connection, errors after restarting FM27, or a request about the running save.
---

# 使用 FM27 MCP（v2.3.0）

> **维护边界（只读）**：本技能由 `fm27-ai-assistant` 发版维护，升级时直接覆盖。游玩实战偏好与战术经验请写入 `fm27-play-notes`（并保持 ≤ 8 KB，已修 bug 及时删除）。

## 1. 连接与基础规范

- **连接**：玩家在游戏机从 Steam 启动 FM27 并载入存档；同机连 `http://127.0.0.1:5728/mcp`，局域网连 `http://<游戏机IPv4>:5728/mcp`（默认监听 `0.0.0.0:5728`，防火墙用 `fm27-mcp-maintenance` 管理）。
- **每次连接先核对** `get_status` 和 `get_game_flow_state`，检查 `gameVersion`、`saveBranchKey`、`clubName`、`currentDate`、`canApplyWrites` 和当前阻塞。每条新 MCP 会话从 `assisted` 开始。按玩家授权在同一条连接调 `set_autonomy_policy`，再回读 `autonomyPolicy` 和 `autoCheckpointBeforeMatch`。切档、交接、重连后重新核对。
- **授权范围** `assisted` 允许预览和显式确认。推进、读写存档、比赛控制等直接动作需 `supervised` 或 `full_auto`，其中 `full_auto` 还会自动确认提案。列出存档可在辅助模式执行。同一会话再次设置策略时，省略赛前备份开关会保留已明确设置的值。
- **预览确认与批量**：
  - 写入前先调 `propose_*` 生成预览，确认后带原 `proposalId` + `previewVersion` 调 `confirm_proposal`（`full_auto` 下自动确认）；未提交前可 `cancel_proposal`。
  - 同一次决策的多个独立改动用 `propose_batch`（`items[{tool, arguments}]` 裸工具名，≤ 30 项，禁嵌套、禁混比赛内外）。`request_id` 只传给最外层，勿放进子项的 `arguments`。纯战术/首发/角色/对手指令批量可直接用 `propose_tactic_change(operation="batch", changes=[...])`。
  - 先核原分支、请求范围、对象与步骤，再按 `recovery.tool` 和 `arguments` 做下一次只读检查。`resubmit=false` 禁止重发。步骤内的 `nextAction` 和历史游戏提示只作线索，不能据此提交。`Busy` 的 `blockingProposalId` 或旧 `proposalId` 属于阻塞者。先查 `get_status`，再按自己的原号核对。
  - `Processing` 或 `Queued` 用 `check_proposal(timeout_seconds=25)`，原 `proposal_id` 和 `request_id` 二选一。等待到时仍在处理不证明失败。传输超时先停写，重连核实原档、授权和原号，查 `timeout_seconds=0`。无新证据勿循环，无法核实停手。审批超时、被拒或未获确认立即停止报告。
  - `receiptSource=execution` 是原调用结果，`recheck` 表示有步骤进行了实际复查。`cached`、`journal` 或 `journalReplay=true` 只提供既有记录。`canRecheck=false` 或步骤 `readbackUnsupported=true` 时不反复查同号，转查对应游戏状态。保留 `initialMessage`、`initialReadbackAfter`、`initialEvidence` 与新观测，不能用缺项覆盖原证据。
  - `PartialStopped` 停止新写入，按 `stepId`、`status`、`submittedToGame`、`firstFailedStep` 和现场逐步区分已生效、待核、明确未提交与缺回执。`alreadyConfigured=true` 仅指目标已满足。不能把缺回执当未执行。不得整批重发、自动补交余项或越过待核项。确认故障立即上报。
- **保护当前界面** 后台读取先看工具参数。对支持 `allow_navigation` 的查询传 `false`，避免切页、选中邮件或打开菜单。返回缺数据时查看 `pageReady`、`isPageOpen` 和导航提示。需要时显式调 `navigate_to_screen`。默认查询可能切页，定位球向导的预览也可能打开设置页。
- **请求号** 续接时在 `set_autonomy_policy` 带上派发给出的 `request_scope`，核对原样回执。本轮写入用递增短编号（最多 63 个 ASCII 字符）。其他连接使用全局唯一编号。相同操作保留原号。跨回合查 `check_proposal` 时使用完整 `requestId`。`RequestIdConflict` 表示不同参数占用了同一请求号，本次未提交。核对原回执和状态，不靠换号处理超时或未知结果。
- **谈话金额** 出现 `确认当前金额` 时，用 `get_active_conversation` 核对提案和金额。仅当原授权明确涵盖该条件，才可用当前 `expected_conversation_key` 和展示的选项确认。未获授权停下询问。勿重按原发言，勿为退出而改选别的承诺。
- **人员编号** 只用正整数。遇到编号为空、为 0 或 `unresolvedNames`，按全名重新查询并核对本人。球员名单 `squadTruncated=true` 时不能据此判定离队。职员先查 `search_database(entity="staff",query=全名)`，去掉岗位筛选。不得用同名人员或其他行的编号补位，不凭俱乐部空白判定自由身。
- **核对操作对象** 按下文「弹窗核验」确认当前弹窗。对话带回本题的 `expected_conversation_key`。回复必须传本题的 `option_index`，回执已有下一题时沿用新选项和键。报名提案逐次传实读赛事 `expected_competition`，职员操作尽量传 `staff_id`。指定日期推进要传真实的 `target_date`，游戏一次继续可能跨多天，核对实际日期。等待状态变化时成对传 `after_rev` 和 `state_epoch`。
- **名单与个人调整** 按 ID 去重。分页核对 `rosterKey`，遇到 `squadTruncated` 保留上次完整名单。个人临场调整同时传 `scope="player"`、`player_id` 和 `slot_index`。赛前按 `teamSubmitted` 和当前阶段判断是否真正提交。
- **事件增量** 历史回放传 `timeout_seconds=0, history_mode="incremental"`，从上次 `cursorSeq` 继续，按 `hasMore` 逐页读取。遇到 `gap`、`cursorReset`、进程或比赛变化时重建基线。长等待可回传 `lineup_key`，遇到 `lineupUnchanged` 时复用上一份阵容。

### 界面排障优先读原生快照

遇到陌生页面、动作被拒、按钮似乎缺失或回执与预期不符，先调 `get_screen_snapshot()`。读取当前页面或已识别弹窗的文字与控件状态，再选择对应的业务工具。子页以可见标题和表头为准，`activeScreen` 有时只标出上层页面。`bounds` 使用 Unity 面板坐标。读取快照不会点击、滚动或切页。

- 找按钮用 `get_screen_snapshot(section="controls", query="继续")`。看 `enabled` 和可用时的 `selected`。识别到模态弹窗时结果聚焦弹窗。
- 球员、职员、战术、报名、赛程和其他表格，先用 `get_screen_snapshot(section="rows")` 读取整行。每行有 tableId、rowIndex 和带列 ID、表头、值的 cells。query 在可见单元格内查文字，命中后返回整行。按原生列名或列 ID 组合筛选，例如 `{"section":"rows","filters":{"现状":["自由身"],"偏好工作":["球探","招募分析师","技术总监"]}}`。不同列同时满足，列内任一值匹配。球员表可把 filters 换成实读的位置、姓名等列。
- rows 默认 25 行。先沿 nextOffset 读完当前视口，核对 tableKey 和 viewportKey。继续翻看名单时用 `scroll_screen_table(table_id=表号,table_key=原表键,direction="next")`，再用同一组筛选读取新视口，按 tableId 和 rowIndex 去除两屏交界的重复行。previous 返回上一屏，first 回到表首。读原始按钮、勾选状态和坐标仍用 `section="tables"`。
- 用 `section="text"` 读正文。按 `nextOffset` 翻页，或用 `query` 按文字、控件名、列 ID 或表头缩小结果。每次读取当前帧，页面切换后从头读取。`scanTruncated` 表示到达遍历上限。
- 游戏截图与读图已停用。字段缺失时用原生业务工具或文字快照交叉核对，仍无法读取时用 report_issue 记录缺失字段与页面。

队长任命先读 `get_set_pieces_and_roles(section="captains")` 的 `captainChoices` 或 `viceCaptainChoices`。用 `label` 看游戏原文，用每一行的 `enabled` 判断该球员能否任命。页面级 `canChangeCaptain` 只表示下拉框可用。

## 2. 日常推进、弹窗、对话与收件箱

- **直接操作** 即使没有提案号也要保留原 `requestId`。`submitted=true` 且 `Unverified` 时停止新写入。推进核对实际日期、阶段、目标与阻塞，谈话核对原题、已选选项和下一题或明确结束，邮件核对原编号、主题、真实设置或动作变化。不要为清空普通未读而反复改每月发送频率。球探委派按本人编号、俱乐部、任务或邮件核实，已有报告和评级不能单独证明本次委派完成。无法核实则写 `dispatch=pause` 并报告，禁止直接交班继续。
- **主循环**：`get_game_flow_state` → 主菜单 `manage_save_game(operation="load")` → 弹窗 `respond_dialog` → 对话/发布会 `get_active_conversation` + `respond_conversation` → 必答邮件 `get_inbox` + `respond_inbox_message` → 比赛日 `get_match_day_flow` + `control_match_flow` → 无阻塞 `advance_game`。
- **离开比赛后先查必回邮件**。`control_match_flow(action="leave_match")` 成功后先读 `get_game_flow_state`。若唯一阻塞是 `MustRespondMessage`，先查 `get_inbox(mode="list", filter="must_respond")`。列表为空时用 `get_inbox(mode="alerts")` 的 `unreadMessageItems` 找候选，再用 `get_inbox(mode="message", message_id=...)` 核实编号、标题、`mustRespond` 与可用动作。空列表不能证明邮件无动作，勿用 `advance_game` 试探。按原授权凭编号、标题和动作回复。进入发布会后读 `get_active_conversation`，逐题核对最新 `conversationKey` 并串行回答，结束后再读流程。无法核实、结果未知或状态冲突时停手报告。
- **收件箱与全局提醒**：`get_inbox(mode="list", filter="all"|"unread"|"must_respond"|"tasks")` 列表；`get_inbox(mode="message", message_id=...)` 读正文与动作；`get_inbox(mode="alerts")` 查伤病、停赛、外租、财政债务与全局提醒。下拉型邮件的 `actions` 展开为 `"<菜单>: <选项>"`；遇到 `NativeResponseRequired` 或必答信无动作且 `grouping=0` 时调一次 `advance_game(mode="step")`。
- **立即出售**。先按邮件记录原定转会日。仅在有意提前出售且有权限时，用原信数字编号、完整 `expected_subject` 和准确按钮名打开条款一次。邮件 `Applied` 只表示已开窗。单独读 `get_game_flow_state`，核对 `activeDialog` 的球员、去向、`immediateTransferFee` 和当前 `dialogKey`。确认或取消均须 `respond_dialog(action="button_label",expected_dialog_key=当前编号,expected_title=完整标题,button_label=准确按钮文字)`。按原授权和显示金额决策，无法接受该金额可取消。不得用裸 primary 或重复点击邮件。确认只送出请求，后续查收件箱、转会及球员去向，不能仅凭关窗判定成交。已有 `Unverified` 时保留原回执，不得重发。
- **核对未读**。只用数字消息编号。遇到 `Messages` 阻塞先逐封读游戏列出的编号，再查 `get_game_flow_state`。需要补查时用 `get_inbox(mode="list",filter="unread")` 和 `get_inbox(mode="alerts")`，只把 `isUnread=true` 的消息当作未读。门户列表可能保留已读项。没有必回或其他阻塞且已能继续时，按原计划推进，不为清空列表反复标读。批量标读后先核回执和游戏流程，未核实就停下复查。
- **弹窗核验** 先看最新流程的 `activeDialog`。只有 `isOpen=true`、标题、正文、目标和按钮均与本次决定一致时，才带当前 `expected_dialog_key` 和 `expected_title` 点击一次。`initialReadbackAfter` 是历史记录。无弹窗时禁止试点或用 `close_panel` 探测。遇到 `Stale`、冲突或未提交，重读 `get_game_flow_state` 和原业务结果。正文或键已变时重新判断，不沿用旧决定或换号重发。
- **弹窗**：`respond_dialog` 若同一弹窗重弹返回 `Rejected`（`reopened=true`），需游戏内处理勿死循环；若弹出下一个不同弹窗则按 `flowState.activeDialog` 继续应答。
- **结束球员对话** 仅在 `canEndTalk=true` 时使用 `end_talk`。若“结束聊天”在 `options` 中且 `isEnabled=true`，调用 `respond_conversation(action="reply", option_index=该项的index, expected_conversation_key=最新的conversationKey)`。核对 `Applied`、`result.readbackAfter="ConversationEnded"` 和 `conversation.isActive=false`。回执不明时先读 `get_active_conversation`，禁止盲目重发。
- **赛后对话自行关闭** 若 `reply` 已生效，返回的对话仍开且 `options=[]`，先单独重读 `get_active_conversation`。已关就核实流程，不再调用 `end_talk`。若变成新问题，按新快照处理。只有同一对话仍无选项且 `canEndTalk=true` 才结束一次。若结束请求明确未提交，提示 `No active conversation in FM27.` 且返回无活动对话，禁止重发。依次读 `get_game_flow_state` 和 `get_inbox(filter="must_respond")`，核对同分支、同队、同日回到可继续的 `Daily`，无活动对话、弹窗、阻塞或必回。证据不全或冲突时停手报障。
- **回答未核实** 若 `reply` 已提交且返回 `Unverified`，立即停写。不要换请求号重答、改选或结束对话。依次单独读 `get_active_conversation` 和 `get_screen_snapshot(section="text",limit=60)`。题目键相同、只见态度变化、无法确认新问题时，按原请求报障，保留现场。仍显示相同选项不能证明原回答未送达。
- **发布会追问** 若上一题已成功转到五选项，当前 `reply` 返回 `Unverified`、`submitted=true`，禁止重发。依次单独读 `get_active_conversation` 和 `get_screen_snapshot(section="text",limit=60)`。对照答前、答后及独立读回，确认仅会话编号与态度变化，五项原文不变，读回与答后完全一致。核对新闻发布会进度、肢体语言和紧随其后的完整问题。只有记者明确追问“公众希望你做出一个明确的回答。”且另一个可选答案符合执教判断，才用新请求号和最新 `expected_conversation_key` 回答追问一次。核实 `Applied` 且已切到全新选项。不要为通过核验改口。证据不足、仍要选原项或结果不明时停手报障。
- **发布会与下拉题**：`PressConferencePending` 时调 `advance_game(mode="step")` 进入；`respond_conversation` 同时支持按钮与 `SpeakToAction` 下拉选择型问题（如「选择一支球队 >」），按 `option_index` 作答；`end_talk` 若弹出确认框再调 `respond_dialog`。
- **按日期推进**用 `advance_game(mode="until_date",target_date="YYYY-MM-DD",max_days=剩余天数)`。v2.3.1 在游戏结算中请求停在日期与日数预算较早者。只有实际结算在指定日才算 `targetReached=true`。日期已过时先核对现场，禁止重发。
- **长推进回执**：`advance_game` 返回 `PendingInGame` 或 `flowStateNeedsRefresh=true` 时，用 `wait_for_state_change(until="settled", expected_save_branch=原分支)` 等结算后重读。

## 3. 战术、新建空槽、首发与定位球

- **读战术** 用 `get_tactics(section="overview")` 读默认概览。`overview` 不能传给 `scope`。查球队与单槽位指令 ID 用 `section="instructions"`，范围为 `scope="team"|"players"|"all"`。查对手针对指令用 `section="opposition"`。
- **改战术/首发/角色/对手指令**：统一用 `propose_tactic_change`：
  - 原生操作：`set_style`、`set_mentality`、`set_team_instruction`、`set_player_instruction`、`switch_slot`、`copy_slot`、`clear_slot`（需 `expected_current`，最后一个战术不可删）、`delete_file`、`batch`。
  - 赛前先读 `get_match_day_flow.lineupIssues`。首发 0–10，替补 11–25 以实际席位为准。用 `get_tactics`、`get_squad` 选未入选且健康合规的人，`propose_tactic_change(operation="set_starter", slot_index=原槽号, player_id=新球员ID, player_name=对应姓名, title=..., rationale=...)` 可单换该席。提交时如已单独移出受伤替补，先核对阵容并决定是否补选，再提交。因伤无法出场的确定键只关闭提示。勿反复确认或用快速挑选重排全队。
  - 首发与角色：`operation="set_starter"`（`slot_index`, `player_id`, `player_name`）、`operation="set_role"`（必传 `slot_index` 0–10、`player_id`、`role`，可选 `phase="ip"|"oop"`）。
  - 对手针对指令：`operation="set_opposition"`（`op_action="apply_advice"|"clear"|"set_player"`, `player`, `field`, `value`, `expected_current`）。
  - `set_starter` 包括批量排阵，逐项传同一条 `get_squad` 的姓名和编号。先核对位置，执行后读名单核对人选，不能由位置推断惯用脚。
- **新建战术到空槽（含三中卫等不同阵型）**：`propose_setup_wizard(target="tactics", style=..., ip_formation=..., oop_formation=..., quick_pick=false)` 同时支持**新档初始化**与**已有战术时向空槽位（槽 2/3）新建不同阵型战术**（3 槽全满时先 `clear_slot`）。有球和无球阵型使用不同的原生列表。遇到不支持的阵型时，根据回执标明的阶段更换对应参数，完成后用 `get_tactics` 核对两个阵型。
  - **先保护选人** 新建战术默认 `quick_pick=false`。玩家禁用快捷选人时也禁用向导的快速挑选与比赛日的 `quick_pick_lineup`。已有首发或替补时，显式要求快速挑选会在操作前被拒绝。核对原名单和空槽后用 `false` 建阵。操作后分别按球员编号核对首发和替补。若战术已建而名单未核实，勿重开向导，先核查缺失席位和原回执。
- **战术向导选项**。`style` 用「快速防反」等风格预设。「积极进取」是心态，建成后按授权另用 `propose_tactic_change(operation="set_mentality")`。有球「4-2-3-1 后腰 拉开」不保证无球同名可选。`Rejected` 且明确核实取消、未提交时，先读 `get_tactics` 核实空槽，按该阶段可选的完整名称另拟方案。取消不明、回读冲突或 `Failed` 时停手上报。
- **定位球与队长**：`get_set_pieces_and_roles(section="routines"|"takers"|"penalties"|"captains", kind=...)` 与 `propose_set_pieces_and_roles(section="routine"|"takers"|"penalties"|"captains", operation=...)`（未初始化定位球用 `propose_setup_wizard(target="set_pieces")`）。
  - 先 `navigate_to_screen(screen="set_pieces", kind="corner")`，按 `aimChoices` 的原文用 `section="routine", operation="set_aim", aim=...`。主罚名单先开 `screen="set_piece_takers"`，核对类型、左右侧和人选。`move` 后用 `check_proposal` 查原提案，再核实目标顺序。遇超时先查原请求，勿重发。
- **对手情报**：`get_opponent_intel` 一站式获取（比赛中或免切页可将 `include_report_page`/`include_inbox_reports` 设为 `false`）。

## 4. 比赛日、实时监控与精彩片段回放

- **开球交接** 提交名单、关闭「阵容选择」后先读 `get_match_day_flow`。`MatchDay` 本身不能证明可开球。
  - 加载或 `KickoffTransition` 时用 `wait_for_state_change(until="match_ready")` 带当前 `expected_save_branch` 等待再读。赛前讲话、入场仅在可用时用 `proceed_stage`，每步重读。
  - 仅当无弹窗、`phase=KickOffReady` 且 `availableFlowActions` 含 `kick_off` 时开球一次。`FirstHalf` 已开球。
  - `MatchHandover` 且 `submitted=false` 时先等分支恢复，核实同一场比赛和当前阶段再决策。`PendingInGame` 先核实原结果。勿盲目重发。
- **比赛监控与事件回放**：
  - 阻塞等待用 `wait_for_match_event`（默认 `watch_events` 含进球/红黄牌/伤病/体能/阶段切换/弹窗，`timeout_seconds` 建议 25≤45，续调必传上次 `cursorSeq` 到 `since_seq`）。
  - 非阻塞读取历史事件流水用 `wait_for_match_event(timeout_seconds=0, since_seq=0, limit=50)`。
  - `reason="stage_break"` 先处理阶段动作或对话/弹窗，`reason="match_loading"` 改等 `match_ready`。
- **实况与临场调整**：
  - `get_live_match_state` 返回 `stats`/`liveStats`、阵容（`lineupSource`/`visibleStarters`/`injuredPlayers`/`pendingSubstitutions`）、`mentality`/`availableMentalities`/`mentalityDropdownEnabled`、`activeTacticSlot`/`tacticSlots`。
  - 换人用 `propose_match_substitution`（看 `canMakeSubstitution`/`subsRemaining`/`substitutionStoppagesRemaining`）；球队/个人临场微调用 `propose_match_tweak(scope="team"|"player", tweak_id=..., slot_index=..., player_id=...)`。
  - 换入者只从最新的 `bench` 选择，排除本场已出场的 `usedSubstituteIds` 和待生效的 `pendingSubstitutions`。替补再次被换下后，加时也不能重新上场。换下在场替补仍用实时槽位和 ID。
  - 批量换人中断时逐项核对 `steps`、`submittedToGame` 和 `firstFailedStep`。有 `Unverified` 时先停止新写入，查原提案和比赛实况。前一项未核实前，不单独补交后续项，不重发整批。确认工具故障时按排障规则上报。
  - 连续换人时底栏可能重排。`pendingSubstitutions.slotIndex` 是当前行号，用 `outgoingSlotIndex`、`outgoingPlayerId`、`incomingPlayerId` 核对原提案。前一批暂时消失时先等比赛结算，按原编号复查场上人选、已用替补、名额和窗口。证据不足时停手，不按临时行号重发。
  - 个人微调传当前场上同一行的 `slot_index`（0–10）和 `player_id`。按 `targetPlayerId` 和 `tweakId` 核对待生效和已生效列表。比赛名单编号 `targetPlayerIndex` 跳过空替补席，换上场后保持不变。请用球员 ID 核对，勿按替补席槽号查人。批量回执逐项核对 `submittedToGame`，遇到 `Unverified` 停止新写入，查原提案，禁止重发。
  - 重置微调与处理助教建议卡：`control_match_flow(action="reset_tweaks", scope="team"|"individual"|"all")` 与 `control_match_flow(action="dugout_advice", dugout_action="apply"|"dismiss"|"dismiss_all", card_index=...)`。
  - 比赛中支持 `propose_tactic_change(operation="set_mentality" | "switch_slot")`：底栏下拉不可见时会自动打开比赛内战术浮层（绝不切到 Portal 战术页）、应用、确认并关闭。
  - 等待返回 `match_changed` 时先单独读 `get_game_flow_state`，核对分支、日期、场次和阶段。战术面板打开时先核对草稿、单独关闭并读回，勿用 `resume`、`proceed_stage` 或 `resume_first` 代关。
  - 强制伤退先读 `get_match_day_flow` 和 `get_live_match_state`。不足十一人时核对 `injuredPlayers` 中 `mustSubOff=true` 的球员 ID 和 `source=tactics-table` 的 `slotIndex`，别把压缩后同一行的队友换下。换人 `PendingInGame` 时先查面板，若 `InMatchTactics` 仍打开，核对草稿后用 `control_match_flow(action="close_panel", confirm_changes=true)` 确认，勿先 `resume`。仅在明确要丢弃整份调整时使用 `confirm_changes=false`。
  - 遇到强制离场事件但伤员列表为空、同一行出现其他球员或换下者被拒，先按事件编号和战术表姓名、现状、位置核查。无法确认伤员编号和原位置时停手报障，禁止改用同一行的队友试提交。确认补位后比赛可能已继续，先查暂停状态再决定是否恢复。
  - 若确认被「有受伤的球员」弹窗拒绝，先按弹窗编号和标题应答，重读伤员、阵容、`pendingSubstitutions`、`usedSubstituteIds`、剩余名额和原提案。仅凭 `Unverified` 或伤员消失无法断定草稿已取消，结果不明禁止重发。生效后核对换入者的 ID、实际槽位和换人次数。
- **进球后「确认战术调整」弹窗语义（必读）**：
  - 原生弹窗「确认战术调整」/ `"Confirm Tactical Changes"`：**选 `primary`（是/Yes）= 保留并照常执行待生效换人与微调；选 `secondary`（否/No）= 取消并丢弃**。查看 `activeDialog.actionGuidance` 与 `respond_dialog` 回执确认。
- **精彩片段回放视图（`MatchReplay`）**：
  - 从收件箱赛报点开「观看精彩片段」会阻塞 Continue 与 Save（`stage="MatchReplay"`、`blockers=[MatchReplay]`）；直接调 `control_match_flow(action="leave_match")` 点击原生「离开比赛」退出（返回 `Applied`），再继续推进或存档。

## 5. 阵容、训练、转会续约、俱乐部与 IGE

- **导师小组**。先查 `get_training(section="mentoring")`。变更前核师徒指导页和完整成员编号。用 `propose_training_change(operation="mentoring", sub_operation="create", player_1="编号", player_2="编号", player_3="编号", title=..., rationale=...)`，三名不同的一队球员，逐组核实。解散用 `sub_operation="disband"` 加 `expected_current` 唯一原组名。保留其他组，按编号重读。取消建组后也要查空组。仅限本次新增、原成员均未变且 2.3.31 完整回读成功、`members=[]` 的唯一空组可按原组名解散，核实其余各组后再安排。不要用自动分配代替主教练选人。
- **可见球探候选**。2.3.31 起，若接口声明支持，`get_registration_and_numbers(section="scouting", allow_navigation=false)` 可查当前可见候选的排名、评级及属性范围。列表不完整，依原始筛选与球员详情复核。
- **职员职责**。先 `get_club_management(section="responsibilities")` 核完整单项与未确认改动。需要调整并获授权时，2.3.31 起用 `propose_club_management(section="responsibility", duty="完整唯一职责名", assignee="human", title=..., rationale=...)`。仅明确允许时才用 `delegate`，核本人及其他职责未受影响。

- **阵容与球员**：`get_squad`（含 `reserves`/`youth`/`loan`/`injured`/`expiring`）、`get_player_detail`（支持 `player_id`）、`get_schedule_and_standings`、`move_player_squad`。青年队、预备队默认首批 128 人。一队默认 28。以 hasMore 和 nextOffset 翻页传 offset，逐页核对 rosterKey、总数和不同编号数，变动重读。include_development=true 附租借球队等，数字编号查详情。名单中 `first_team`、`reserves` 和 `youth` 表示队籍。提拔返回 `Applied` 且 `submitted=false` 时，核对 `readbackAfter` 即可。
  - **青年队和预备队参赛**。2.3.36 起，用 `move_player_squad(operation="available_youth"|"available_reserves", player_id=...)` 先查本人菜单。省略路径时不改变参赛设置，辅助模式和故障暂停也可查。`details.inspectionOnly=true` 只列选项。两种操作共用菜单，球队以实际路径为准。根据邮件、比赛日、资格和负荷核对梯队、仅下场或持续时限及分钟数。确认需要更改时，带同一编号、新请求号和原样复制的唯一启用 `details.options[].path` 作为 `availability_path`。已选中则不点。回读同一路径的 `selected=true`，只证明可供选用。禁止以调队代替，禁止把工具找不到入口当成游戏拒绝。已提交未确认时只查不重发，仍不明则报障停手。
- **报名与球衣号码**：`get_registration_and_numbers(section="registration"|"shirt_numbers")` 与 `propose_registration_and_numbers(section=..., operation="register"|"unregister"|"auto_select"|"confirm"|"assign"|"auto_assign")`。
  - **每次编辑前重新核对**。先查该赛事必回、报名期限、近期参赛要求和原提案。转会关窗不等于报名截止。新援到队、离队或租借召回后，重新读取全表，按永久编号核增减。首读、答窗后与重开都用 `get_registration_and_numbers(section="registration", allow_navigation=true)` 查同赛事完整名单。编辑和确认均传实读的 `expected_competition`。
  - **尚未提交**。若首读 `hasMadeChanges` 或 `hasUnconfirmedChanges` 为真或缺失，能延期就只读并留带日期的【报名】待办，勿增补、撤销或确认。已有草稿本身不算故障。只有同赛事必回、实际报名截止或临赛确需，且没有待核提交时，核清原操作、全表和授权后才可办理。仅有空位、新援或转会截止消息都不足以动这份草稿。
  - **同份名单只提交一次**。各赛事分别办理，截止日确认原名单也一样。草稿编辑 `Applied` 只证明选择变更。确认后不换号重交。若此前提交已核实，确需增补时保留原有球员，按编号核对新增项和最终名单，分别记录两版结果。
  - **确认后连续串行回读**。`Processing` 查原号 `check_proposal`。`Unverified` 立即查 `get_game_flow_state`，比赛日再查 `get_match_day_flow`。仅在有授权且当前弹窗正文「提交这个阵容名单吗?」、标题和按钮均相符时，用 `respond_dialog(action="primary", expected_dialog_key=..., expected_title=...)` 回答一次。核对弹窗已关闭、必回已解除，立即重读完整名单，不插入其他操作。
  - **旧页仍有改动或标志缺失**。仅在无阻断的日常阶段复查一次。依次用 `navigate_to_screen(screen="portal")` → `get_game_flow_state` 核实已离页 → 按上面参数重读全表 → `get_game_flow_state` 核实已返回。分支、球队、日期和赛事须不变。两次全表按永久编号逐人核对，包括未选中球员。核对总人数、已选编号和规则与提交的草稿一致。重开后须实读 `hasMadeChanges=false` 且 `hasUnconfirmedChanges=false`。
  - **提交后仍不明立即停手**。包括任一草稿标志仍为真或缺失、名单不符或无法完成复查。保留原请求、提案、赛事、全表和回读证据，通知玩家并单独 `report_issue`，生涯写 `dispatch=pause` 和 `dispatch_reason`。仅在游戏允许时安全保存。不得用下场待办代替暂停。禁止改名单、调用 `advance_game` 或比赛。即使后来出现同赛事必回，也不得改点邮件「确定选择」。邮件必回清零、人数一致、弹窗关闭、离页重开或保存均不能单独证明报名成功。
  - **区分选中、提交和资格**。`isRegistered` 和 `registeredPlayersCount` 表示编辑器中的选择。`canUndoChanges`、`canConfirm`、按钮变灰或缺少 `isWindowOpen` 均不能独立判断结果。`allRulesMet=false` 或「所有球员 (NOT MET)」单独出现时不能判定游戏拒绝。核实际人数、青训和 `additionalRules` 中的年龄基准日，不用当前年龄直接判定豁免。按实际比赛、场上阵容和赛后记录另核出场。不得为了验证而改变选人或推进，不能由个人出场推断整队满足全部规则。
- **训练**：
  - 查：`get_training(section="overview"|"week_styles"|"coaches"|"mentoring"|"traits", player=...)`。
  - 改：`propose_training_change(operation=...)`：
    - `week_style`（整周风格，返回 `Processing`，用 `check_proposal(timeout_seconds=25)` 取最终结果）
    - `team_session`（`date`, `slot_index`, `session_name`）、`team_intensity`（`condition_band`, `level`）
    - `individual_set` / `individual_clear`（支持 `target_player_id` 或 `target_player_ids` 1–30 人快捷批量）。先按 `get_training(section="overview",include_individual=true)` 逐人核实。清除时 `part="oop"` 仅无球、`"role"` 有球、`"focus"` 额外专项、`"intensity"` 恢复自动强度。设置角色用 `phase="ip"|"oop"` 配 `position_role_focus`。个人强度 -1/0/1/2 对应自动/一半/普通/双倍，团队 0/1/2/3 对应不安排/一半/普通/双倍。回读同人四项。
    - 个人训练写入前先排除已满足项。若 `trainingTargetNotBound`，先读训练表核实编号与原值。只有第一步明确未提交且后续未执行时才可对该球员单独打开 `player_training` 核对，确认同人且就绪后重新决定是否单独调整这一个字段。完成后立即读全表比对专项、双阶段角色和强度。其他步骤逐人重新评估，禁止重放整批。遇到已提交、部分执行、身份矛盾或回执不明，按原号复核，不再次写入。
    - 若个人训练页无法绑定，改用训练表同一行的数字编号字符串导航一次。必须核对同一目标且 `navigated=true`、`pageReady=true` 才可继续。仍无编号或归属冲突时停止，保留原计划并上报，不用提案试写。球员资料可读或菜单有选项都不能证明训练页属于目标球员。
    - 个人专项和角色按该球员下拉选项原文填写，如「灵活和平衡」。`Rejected` 且未提交时检查完整列表与禁用标记。没有合适选项就保留原训练并记待办，不猜测近义项。身份不明、读取失败或回执矛盾仍按故障处理。
    - `coach` / `mentoring` / `trait`（配合 `sub_operation`：`assign|unassign|auto_assign|clear_all`、`auto_assign|create|disband`、`learn|unlearn|cancel`）。
- **引援、转会与合同续约**：
  - 检索与球探：`search_database(entity="players"|"staff", ...)`（自由身看 `isFreeAgent=true` & `canBeOfferedContract=true`）、`manage_shortlist_and_scouting`。
  - **复查球探报告** 保留原搜索条件、页码（`offset`、`limit`）、球员全名、永久编号及俱乐部。跨日、切页或重启后先用原条件重找并核对该行。同页先读 `get_player_detail`，确认本人后再读 `manage_shortlist_and_scouting(operation="get_scout_report")`，均传同一 `player_id` 和 `player_name`。禁止并发切页或拆分姓名、编号试错。身份未核实而 `Rejected` 且未提交时，按原筛选纠正后再查。无评分或占位提示不能证明没有考察任务，核对原回执和邮件，不重复提交 `scout_player`。身份仍有冲突就停手，实际故障立即 `report_issue`。
  - 查报价与谈判：`get_transfers_and_contracts(section="offers"|"contract_negotiation", player=...)`。
  - **多笔转会报价** 逐笔回复。每批最多一笔 `respond_offer`。每次确认结果后重读 `get_transfers_and_contracts(section="offers")`，按全名、对方俱乐部、方向、类型、金额和可用动作核对下一笔，使用最新 `offer_id`。不同球员也可能重排，不能沿用行号或靠倒序处理。旧批次若中止，先核清全部步骤。故障和未知结果未解除前不能另行处理余项。
  - **邮件与报价** 先核对当前报价来源。仅有 `ta:p…:r…` 时按最新转会行和完整球员名回复，邮件用于查俱乐部和条款。行号会变，同一球员可能有多份报价。回复邮件前重读原编号、完整主题和可用动作。未找到或 `Stale` 时先核对原回执，切勿只换请求号重发。结果不明先停手。
  - **本队解约** 先从完整名单核实球员编号和全名。`propose_transfer_action(section="player_status", operation="release_free"|"mutual_termination", ...)` 的 `player_name` 和 `expected_current` 都用同一球员全名。插件可能已自动确认。遇 `PendingInGame` 时先读 `get_game_flow_state`，即使旧回执指向报价页也不要按旧标题找弹窗。按原号查 `check_proposal`，核实同一编号已经离队且为自由球员。未核实时保留待办，名单人数减少、合同列「无」、弹窗消失均不能单独证明解约成功。不要重复申请。
  - **本队出售与挂牌** 用 `propose_transfer_action(section="player_status", operation="transfer_list", player_id=编号, player_name="同一行的全名", ...)`。撤牌用 `unlist`，挂牌外租用 `loan_list`，推荐用 `offer_to_clubs`，只有推荐可选填 `asking_price`。这些操作不传 `bid_type` 或 `fee`。买入或租入才用 `section="bid"`，不带 `operation`。只查报价用 `get_transfers_and_contracts(section="offers")`。若挂牌时看到买入报价表错误，先核对分区和原提案每步回执，不能据此判断挂牌菜单为空或关窗。结果不明不重发。
  - 转会操作：`propose_transfer_action(section="bid"|"respond_offer"|"player_status", ...)`（若报价带 `inboxMessageId` 用 `respond_inbox_message`，带 `ta:p*:r*` 用 `section="respond_offer"` 传 `offer_id` + `expected_player`）。
  - **工作证进度** `WorkPermit` 表示工作证阶段，继续核对邮件与转会进度。回复 `ta:p…:r…` 时按最新行的 `playerName` 原样传完整的 `expected_player`。若姓名缺失、显示进度词或返回 `Stale`，先刷新并核对原生球员卡、对方俱乐部、金额和可用动作。
  - **挂牌和来价** 本人菜单置灰且 `Rejected`、`submittedToGame=false` 时先核对转会状态、当前报价和邮件。不要重复挂牌或推荐。可回应的来价按同一行的俱乐部和按钮处理，`reject` 拒绝来价，`withdraw` 撤回己方报价。`ContractOffered` 仍待球员决定。主动报价用 `section="bid"` 并省略 `operation`。
  - 转会与租借报价应由原生报价页提交。工资分担与附加条款需原生报价编辑器，当前工具不能提交这些字段，不得省略授权要求的条件。遇到 TransferOffer 时不要用普通谈话代为开价。先查原提案的 submittedToGame 和转会活动，再用 get_screen_snapshot 核对当前表单、可用按钮和限制全文。send available: False 仅说明未找到可用按钮，不能推断主转会窗关闭。原因不明按故障规则上报。未确认前不得重报。
  - **合同谈判提示与空列表** 当 `NeedAction` 显示「合同谈判」但必回为空，先无球员过滤读 `get_transfers_and_contracts(section="contract_negotiation",allow_navigation=false)`。确认没有在谈面板、弹窗、对话或待核操作，才用 `navigate_to_screen(screen="inbox")`。核实 `pageReady=true`，重查必回和全部来信，按编号读详情。不要用推进试探，列表为零不证明没有新信。
  - **建议约定** 这是承诺协商。用 `set_promises`，勿走 `respond_conversation`。提交建议后重读本人和经纪人要求。仍为 `Promises` 时须重新决定，不能当作已同意。未读到实际工资和年限时不传猜测的数值，不用 `submit_offer` 试探。只有 `ReadyToFinalize` 且逐项核实完整条款才可 `finalize`，之后仍须等球员答复。
  - **转会合同** 报价获接受后先查 `get_transfers_and_contracts(section="contract_negotiation",allow_navigation=false)`。确认尚未开始才从原邮件核对主题和「开始合同协商」。会谈期间不要导航到收件箱或转会页。核对 `playerId` 和全名，保留编号，按完整选项设置上场时间。确认承诺后单独审阅条款。面板消失先查弹窗、原提案与原邮件，不重报、不改用续约、不用退出谈判排错。
  - 合同续约/自由身签约：`propose_contract_offer(operation="start_renewal"|"start_free_agent"|"ask_agent"|"set_promises"|"submit_offer"|"finalize"|"walk_away")`；`start_renewal`/`start_free_agent` 自动确认「开始合同协商？」原生弹窗并轮询最长 10s 确认面板打开后才返回 `Applied`。若经纪人当场拒绝且只剩「退出会谈」，核对当前题键和启用选项的真实编号后按授权退出。
  - **球员续约** 先读 `contract_negotiation` 核对编号、全名和阶段。出现 `Terms` 和「推荐条款」时，用 `submit_offer` 核对约定的周薪和年限。`Applied` 表示推荐动作成功，经纪人可能还价。复查回复及实际条款，仅在 `ReadyToFinalize` 且全部符合授权时另行 `finalize`。未核实草稿时保留面板，先查原回执，勿重发或跳步。
  - 续约时按当前球员的 `availableLengthYears` 选择 `length_years`，每次还价后重读。空列表表示无法核实可选年限。若回执明确为年限不可选、草稿未改且未提交，先核对原草稿，再按授权决定是否另报或退出。不要自动延长年限或直接确认协议。
  - 无面板时只能回显本进程最近一份合同操作。换人或重启后 `stage=None`、`isActive=false`、原合同未更新均不能证明报价失效。保留每人的已提交回执，查收件箱及合同。未有明确拒绝、撤回或失效证据时等待回复，勿重开或重发。
  - **职员聘用与续约** 先用 `search_database(entity="staff",query=姓名)` 核对全名和编号。`propose_club_management(section="staff",operation="hire" 或 "renew",staff_name=全名,staff_id=编号,role=岗位)` 的 `Applied` 仅表示会谈已打开。遇弹窗核对 `activeDialog` 和键，处理后查原 `check_proposal`，不要重复接洽。
  - 保持会谈打开，查 `get_transfers_and_contracts(section="contract_negotiation",allow_navigation=false)`。先核对 `staffId`、`staffName`、`staffRole`、工资、年限及反馈。按授权用 `propose_contract_offer`，传 `staff_id`、`staff_name`、`role`。对象、岗位或条款不符时停下。`Terms` 先 `submit_offer`，已是 `ReadyToFinalize` 且条款符合授权可直接另行 `finalize`，不重复提交。`BrokenDown` 可用 `walk_away` 退出。
  - `Submitted` 仅确认已报价。此时仅有「退出会谈」可用时，传职员编号和全名用 `walk_away` 关闭会谈。后续遇「确认转会」先用 `advance_game(mode="step")` 打开，再查 `get_inbox(mode="list",filter="must_respond")`。用数字消息 ID 读全文，按原授权核对人选、岗位、费用和可用操作，需确认时用 `respond_inbox_message` 带 `expected_subject` 单独处理。随后查 `get_club_management(section="finances_and_staff")`，按 `staffIds` 同下标核对 `staff` 中的本人及岗位。`staffComplete=false` 或邮件待确认时，不凭缺行判断失败。
- **俱乐部管理与主帅生涯**：
  - 职位中心主动读取会翻页，先核对 `rowsComplete`、`advertisedVacancies` 和 `isVacant`。被动读取只看已加载的行，未读全就不能断定没有合适空缺。搜索保留原表 index，申请前按完整俱乐部名称和原行复核。
  - 查：`get_club_management(section="finances_and_staff"|"responsibilities"|"board_and_vision"|"job_centre", view="vacancies"|"security")`（失业寻职若 `isPageOpen=false` 先 `navigate_to_screen(screen="portal")`）。
  - 改：`propose_club_management(section="responsibility"|"staff"|"board"|"interaction"|"career", ...)`。
- **职员隐藏属性**先用职员搜索确认同一行的编号和完整姓名，再用 `get_ige(mode="hidden_profile",target_type="staff",target_id=职员编号,target_name=完整姓名)`。核对 `ok`、`isIgePanelOpen`、`targetId`、`targetTitle`、`activeTabs` 和 `fields`。目标没打开、姓名编号不符、隐藏属性标签未激活或字段为空时按读取失败处理，保留 `code`、`error` 或旧版 `note`，勿推断数值或尝试编辑。如需调整声望，按授权范围对「当前声望」「国内声望」「国际声望」分别使用 `set_field` 和 `tab="隐藏属性"`，不要写组名「声望」。重开后逐项复核。球员隐藏档案仍用球员 ID 并核对姓名。
- 编辑器使用精确字段名和对应控件类型。被动读取和 `open_panel=false` 不切页。读取 `note`，未核实目标不要提交。转会先核对球员 ID 和俱乐部全名，再逐项核对费用、日期、分成和勾选项。两步各取最新 `dialogKey`，只用对应 `respond_dialog(expected_dialog_key=...)`。条款未授权就取消。遇到 PendingInGame 或 Unverified 先回读游戏，禁止直接重发。
- **官方核武（IGE）**：`get_ige(mode="panel"|"hidden_profile")` 与 `propose_ige(mode="edit"|"quick_action")`，仅在开启 IGE 的存档生效。

## 6. 素材与排障

- 用 `story_moment(operation="record")` 记录文字高光，用 `report_issue` 记录文字与控件诊断。
- **排障与工单** 确认工具故障立即停手，在原会话写「【工具故障】工具名 具体异常」。即使能绕行也逐项 `report_issue`，传 `tool_name` 和稳定 `issue_key`，不得与游戏写入并行。有 `ok=true`、`issueId` 且仍活跃才写 `BUGS.md`，报送失败标待补报。告知玩家编号或待补报状态，写 `dispatch=pause` 并结束。保留现场，只在安全时保存。
- **自动续接中途换连接**。仅限本轮已有成功的独立授权回读。只读重连或直接操作在提交前明确被 Assisted mode 拒绝时先停写。新连接必须同时满足 `assisted`、`policyRevision=0`、空 `requestScope`。确认 `stateEpoch`、分支、球队、最新日期、流程与目标一致，无故障暂停、未决操作或授权变更，才按原范围、模式、备份重新授权。每轮最多两次，每次都要单独设置、独立回读。再次换连接需从头核实，成功后重读现场再决策。不得重放写入。首次未核准、保存被拒、原号不明、提案待核、范围冲突或次数用尽就停手报告，不再尝试保存。
- **断线恢复**：保留原 `request_id`/`proposal_id`，重连后用 `get_status` + `check_proposal(timeout_seconds=0)` 核对现场再继续；检查游戏机 `bootstrap.log`、`mcp.log` 与防火墙规则 `FM27AiAssistant-MCP`。
