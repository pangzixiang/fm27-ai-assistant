---
name: fm27-mcp-use
description: Connect an Agent to Football Manager 27 MCP, verify the active save, read game data, and preview and confirm game actions. Use for first connection, errors after restarting FM27, or a request about the running save.
---

# 使用 FM27 MCP

> **维护边界（只读）**：本技能由 `fm27-ai-assistant` 外部发版维护，升级时会直接覆盖。游玩过程中发现的实战经验、避坑笔记、玩家偏好、项目布局或素材交接流程，请统一写入并更新独立技能 `fm27-play-notes`（及其 `references/`），不要直接修改 `fm27-mcp-use`。

## 首次连接

1. 请玩家在游戏电脑上从 Steam 打开 FM27 并载入职业存档。MCP 随游戏启动和退出。接口待安装时，使用完整包根目录 `INSTALL.md` 中的提示。
2. 在玩家选定的客户端项目里填入 Streamable HTTP MCP 地址。同一台 Windows 电脑使用 `http://127.0.0.1:5728/mcp`。其他电脑直接填入 `http://<游戏电脑 IPv4>:5728/mcp`；MCP 默认监听所有 IPv4 接口，不需要单独开启。使用客户端现有的项目、模型和会话管理方式。
3. 调用 `get_status`，核对 `isLoaded`、俱乐部和游戏日期。首次只读验证可以接着调用 `get_squad`。`canApplyWrites` 表示游戏当下是否可以执行写入。

## 查看和操作存档

- 根据问题按需取数。阵容与赛前战术用 `get_squad` 和 `get_tactics`，球员档案用 `get_player_detail`，比赛中用 `get_live_match_state`，训练用 `get_training_overview`。使用游戏返回的球员 ID、槽位和选项。
- 修改现有战术用 `get_tactic_instructions` 取球队/球员指令 ID，再用 `propose_tactic_change`；风格/心态、槽切换/复制/清空使用同一工具。删除战术必须带 `expected_current`，最后一个战术不可删除。
- 修改定位球先打开 FM27 的定位球页，用 `get_set_pieces` 读取现有 routine，再用 `propose_set_piece_change`。页面未打开时可显式调用 `navigate_to_screen` 切到目标页面，或按 `navigationHint` 请玩家打开；只读 `get_*` 工具绝不静默切页。若新俱乐部尚未初始化定位球（`get_set_pieces` 返回 `needsSetup: true`、`blockers` 出现 `SetPieceWizard`，或收件箱「定位球说明」点击操作未变更状态），直接调用 `propose_setup_wizard(target="set_pieces")` 自动走完原生定位球向导。
- 定位球/点球主罚者顺序与规则用 `get_set_piece_takers` / `propose_set_piece_takers_change` 与 `get_penalties` / `propose_penalties_change`；队长/副队长/顺位替补用 `get_captains` / `propose_captains_change`；整周训练风格用 `get_training_week_styles` / `propose_training_week_style`；9 区教练分工用 `get_coach_assignments` / `propose_coach_assignments_change`；师徒小组用 `get_mentoring_groups` / `propose_mentoring_change`；球员习惯训练用 `get_player_traits` / `propose_player_trait_change`；正式比赛赛前对手指令用 `get_opposition_instructions` / `propose_opposition_instructions_change`。
- **对手情报一站式读取**：`get_opponent_intel` 走独立快读通道，默认一次性聚合对手基础信息、已解码的近况（W/D/L）、最近 5 场赛果（`recentMatches`）、对手主力与伤停名单（`keyPlayers`/`injuredOrSuspendedPlayers`）、原生「对手报告」页（`squadNews`/`previousMeetings`/`analystTiles`，也可显式 `navigate_to_screen(screen="opponent_report")`）及收件箱对手/球探/赛前报告（`inboxReports`）；对手指令页已打开时自动附带，比赛日可传 `include_opposition_instructions=true` 主动切页读取。若只需免切页快读（或比赛中），可将 `include_report_page`、`include_inbox_reports` 设为 `false`。
- 清除个人训练重点/角色用 `propose_squad_or_training_action` 的 `ClearIndividualTraining`；恢复强度自动把 `part` 设为 `intensity`。
- **v2.1.41 续约自动确认「开始合同协商？」弹窗**：`propose_contract_offer(operation="start_renewal")` 现在会自动按下 FM27 原生确认弹窗「开始合同协商？」（EN: "Enter Contract Negotiations?"，正文「你即将在未和球员经纪人沟通的情况下开始与球员进行合同协商…」，按钮 是/否）的 primary 按钮，并轮询最多 10 秒直到合同谈判面板真正打开后才返回 `Applied`（带 `stage`）；谈判面板已打开时直接幂等返回 `Applied`；若被其它弹窗拦住则返回 `PendingInGame` 并提示先 `respond_dialog`，10 秒内既没有面板也没有弹窗则返回 `Unverified`（`readbackAfter="NoNegotiationPanel"`）。`get_contract_negotiation` 在 `isActive=false` 时会在 `nextAction` 和 `note` 里说明当前挡路的模态弹窗及按钮。`submit_offer`/`set_promises`/`finalize`/`walk_away` 失败时会明确指出是有弹窗待应答，还是根本没有谈判面板（先 `start_renewal` 再读 `get_contract_negotiation`）。
- **v2.1.37 战术批量不再卡在第 1 步、get_proposal_status 不再超时**：球队/球员指令写入后会轮询回读（350ms 起，最多再 7 次 × 250ms），确认即继续执行后续步骤；回读不一致时显示的是实际值而不是目标值。`get_proposal_status` 只回读真正提交过且仍未确认的步骤，自带回读的动作改用轻量头部快照，不再每次等待完整快照；已确认 N/M 项、其余未执行时返回 `PartialStopped`。
- **v2.1.36 外部球员转会/租借报价不再被拒**：`propose_transfer_or_loan_bid` 之前对任何非本队球员都返回 `Rejected: No context menu was bound to the requested record.`（Hermes `c394419b2c`），因为球员解析只查本队阵容。现在 `search_players` 固定的行、已打开的档案和候选名单行都能解析到球员，右键菜单按 档案动作菜单 > 表格行 排序，并匹配 `PersonMakeOfferForPlayer` 与「提出报价/转会报价/租借报价/Make Offer」。自由球员仍请用 `propose_contract_offer(operation=start_free_agent)`。
- **v2.1.35 `propose_training_week_style` 不再超时**：该提案现在返回 `Processing` 回执（`proposalId` + `nextAction="wait_for_proposal"`），不会卡在客户端 60 秒超时；用 `wait_for_proposal` 取最终 `Applied` 结果。训练类别扫描与回读也更快更稳（冷绑定只多等 200ms，提交后最多轮询 3 次）。`navigate_to_screen(screen="player_training", player=<姓名>)` 的姓名匹配现在忽略中点（`·`/`•`/`・`）与多余空格，并在冷绑定时重试一次。
- **v2.1.34 个人训练写入不再依赖当前页面**：`ApplyIndividualTraining` 与 `ClearIndividualTraining` 的 `focus` / `role`(`position`) / `oop` / `intensity` 四个部分都走原生 `PlayerTraining` Interop（页面上的下拉框扫描仅作兜底），因此不必为每位球员重新打开个人训练页；多名球员的设置或清除可以用 `propose_batch` 合成一份提案一次确认。目标部分已经是「无 / None」时清除会直接回读确认并返回成功。`navigate_to_screen(screen="player_training", target=<球员名或 ID>)` 现在能可靠地在球员之间切换（会等待旧球员的 `#ActionsBar` 卸载后再判定页面就绪）。
- **多名球员的个人训练快捷批量**：`propose_squad_or_training_action` 的 `ApplyIndividualTraining` / `ClearIndividualTraining` 除单个 `target_player_id` 外，还接受 `target_player_ids`（1–30 个球员 ID 的数组），一次调用按球员展开成多步骤提案、只需一次确认；每一步都按该球员自己的实时训练计划读取变更前值。两者不能同时传，球员 ID 不能重复，也不适用于其他 `action_kind`；`propose_batch` 的 item 里同样可以使用 `target_player_ids`（整批拍平后仍最多 30 步）。
- 玩家要改游戏时，先调用相应的 `propose_*`，展示变更前后、目标和提醒。等玩家明确确认这份预览后，用返回的 `proposalId` 和 `previewVersion` 调用 `confirm_proposal`。
- **一次提案多项改动**：多个属于同一次玩家决策的独立改动，用 `propose_batch` 合成一份提案（`items[{tool, arguments}]`，最多 30 项，只接受 `propose_*` 工具，不能嵌套 `propose_batch`，不能混合比赛内外动作，冲突的场上换人会被拒绝）；纯战术批量用 `propose_tactic_change(operation="batch")`（`changes` 有序数组 1..30 项，每项为非 batch 操作）。批量整批只确认一次；未写 `title`/`rationale` 的项继承批次标题（带 `… [n]` 序号）与批次理由。
- **v2.0.0 纯 MCP 全自动游玩（零模拟点击、零截图）**：
  - 使用 `set_autonomy_policy` 切换自治策略：`assisted`（默认，全部提案待人类确认）、`supervised`（高频流程推进直连 + 业务变更待确认）、`full_auto`（自动确认提案，并默认在赛前提交/开球前自动执行 `save_as` Checkpoint 另存为，不覆盖主档）。
  - 标准全自动主循环：`get_game_flow_state`（主菜单也可用）→ 主菜单用 `manage_save_game` 读档 → 有弹窗调用 `respond_dialog` → 有发布会/更衣室喊话/谈话调用 `get_active_conversation` + `respond_conversation` → 有必答邮件调用 `list_inbox_messages` + `get_inbox_message` + `respond_inbox_message`（含下拉选择型邮件如「季前集训时间待定」「季前集训营」，`actions` 会展开为 `"<菜单>: <选项>"`，直接传对应 `actionId` 即可）→ 比赛日调用 `get_match_day_flow` + `control_match_flow`（支持 `set_playback` 将 `highlight_mode` 设为 `commentary_only` 关闭 3D/2D 比赛动画、`replays: "off"` 关闭回放、调节倍速；以及 `quick_pick_lineup`、`submit_team`、`kick_off`、`pause`/`resume`、`proceed_stage`、`skip_replay`、`leave_match`；不含 `instant_result` 与度假）+ `handle_dugout_advice` + `reset_match_tweaks` → 无阻塞时调用 `advance_game` 推进日期。若从收件箱比赛报告点开「观看精彩片段」打开了 3D 精彩片段/回放查看器，`get_game_flow_state` 会返回 `stage=MatchReplay` 与 `blockers[].kind=MatchReplay`（`canContinue=false`、`game.CanSave=false`），`get_match_day_flow` 会返回 `phase=MatchReplay` 且 `availableFlowActions` 含 `leave_match`：此时不要按 Continue，直接调用 `control_match_flow(action="leave_match")`（点击原生「离开比赛」按钮，退出约需 1–2 秒），确认回执为 `Applied` 后再继续 `advance_game` 或 `manage_save_game(save)`。
  - **开球交接**：自动比赛用 `control_match_flow(pause_on_start=true)`，先提交阵容并按原生弹窗或谈话推进。开球加载时连续调用 `wait_for_state_change(until="match_ready", timeout_seconds=12)`。`ReadyPaused` 表示插件已暂停开场，立即调用 `wait_for_match_event(resume_first=true, auto_pause_on_event=true, until_minute=5)` 接管。禁止用 terminal sleep 等比赛。
  - **比赛实时事件监控（替代 `sleep` 轮询，消除战术滞后）**：开球后不要用 `sleep` 盲等再查 `get_live_match_state`。改为调用 `wait_for_match_event`（推荐保持默认 `watch_events` 不要手动删掉 `yellow_card`/`fatigue`，配合 `resume_first: true, auto_pause_on_event: true, minute_interval: 15` 或 `until_minute: 60`，`timeout_seconds` 保持默认 `25` 且不要超过 `45`）：插件在游戏内 ~250ms 级监测进球/失球、红牌、黄牌、场上伤病、体能下降、半场/终场/阶段切换、弹窗/战术面板弹出及意外暂停（默认不含教练席建议，需要时可在 `watch_events` 显式加入 `dugout_advice`），命中瞬间**自动暂停比赛**并附带最新阵容/体能/微调快照返回；思考并应用战术/换人后，**务必将上一次返回的 `cursorSeq` 传入 `since_seq`** 再调 `wait_for_match_event(resume_first: true, since_seq: cursorSeq)`，避免漏掉思考期内刚发生的事件；若返回 `reason: "match_loading"`，或读取到 `readiness=Loading/KickoffTransition`，先用 `wait_for_state_change(until="match_ready")` 等待游戏。若返回 `reason: "stage_break"` 说明处于开球前/半场/终场/谈话或弹窗暂停，先处理对应阶段动作（`proceed_stage`/`respond_conversation`/`respond_dialog`）再继续等待；若单次超时（`reason: "timeout"`）直接带最新 `cursorSeq` 续调即可。随时回顾本场事件流水用 `get_match_events`。
  - 赛季必答与俱乐部经营：赛事报名 `get_squad_registration`/`propose_squad_registration`，球衣号码 `get_shirt_numbers`/`propose_shirt_numbers`，球员/职员检索 `search_players`/`search_staff`，转会与合同 `get_transfer_offers`/`propose_transfer_offer_response`/`propose_transfer_or_loan_bid`/`propose_player_transfer_status`/`get_contract_negotiation`/`propose_contract_offer`，职员职责与董事会 `get_staff_responsibilities`/`propose_staff_responsibility`/`propose_staff_action`/`get_board_and_vision`/`propose_board_request`，球员互动/候选名单/梯队升降 `propose_player_interaction`/`manage_shortlist_and_scouting`/`move_player_squad`。
  - **长推进回执**：若 `advance_game` 返回 `PendingInGame` 或 `flowStateNeedsRefresh=true`，回执日期是最近一次确认值。用 `wait_for_state_change(until="settled", expected_save_branch=原分支)` 等结算，再核对日期、俱乐部和阻塞。继续原目标时使用本次新推进的 `request_id`。
  - **必答信没有可用选项**：若 FM27 显示「继续」、grouping 为 0，且唯一必答信读不到可用动作，用 `advance_game(mode="step")` 让插件核对并点击一次原生「继续」。在返回状态检查弹窗、谈话、俱乐部和新的必答事项。
  - **需回应但没有待答邮件**：遇到 `NativeResponseRequired` 时，用 `advance_game(mode="step")` 触发一次原生「需回应」。若回读给出邮件 ID，直接调用 `get_inbox_message` 和 `respond_inbox_message` 处理该项。如果仍返回 `Unverified` 且阻塞未变化，检查当前游戏画面并停止重复推进。
  - **待出席新闻发布会（`PressConferencePending`）与发布会下拉框题**：当 `continueState=PressConference`（「出席新闻发布会」）但发布会面板尚未打开时，调用 `advance_game(mode="step")` 点一次原生「出席新闻发布会」。若回读进入对话面板则用 `get_active_conversation` + `respond_conversation`（同时支持普通按钮与 `SpeakToAction` 下拉选择型问题如「选择一支球队 >」，均展开在 `options` 中按 `option_index` 回复；`end_talk` 若弹出确认框会在回执 `flowState.activeDialog` 中返回，紧接着调 `respond_dialog` 即可）；若回读打开了发布会邀请邮件（给出 `message_id` 与可用动作如「出席新闻发布会」/「谢绝」），直接用 `get_inbox_message` + `respond_inbox_message` 处理。
  - **转会报价邮件与转会活动队列**：`get_transfer_offers` 返回 `inboxMessageId` 时，先用该 ID 读 `get_inbox_message`，读取实际选项并用 `respond_inbox_message` 处理；若返回 `ta:p<playerIndex>:r<rowIndex>`（来自「转会活动」左侧球员队列），用 `propose_transfer_offer_response` 并同时传 `offer_id` 与 `expected_player`（`operation` 仅选该行 `availableActions` 中列出的动作）。遇到 `TransferOffer`（`评估转会报价`）阻塞且 `mustRespondCount=0` 时，直接调用 `get_transfer_offers` 会自动跳转或遍历全部待处理球员。
  - **被解雇 / 失业找工作与主帅生涯**：`get_game_flow_state` 返回 `isUnemployed=true` 时，调用 `get_job_centre`（自动切入 `生涯 > 经理岗位空缺`）浏览空缺与帅位不稳岗位；用 `propose_manager_career_action` 执行 `apply_job`、`apply_all_jobs`、`declare_interest`、`withdraw_application` 或 `resign_club`/`resign_nation`（辞职必须传 `expected_current`）；随后用 `advance_game` 推进并用 `get_active_conversation`/`respond_conversation` 参加面试、`get_contract_negotiation`/`propose_contract_offer` 签约新俱乐部。
  - **官方核武（IGE，仅限已购买并在当前存档开启 IGE 的玩家，不影响普通玩家）**：常规 `get_player_detail` 仅返回显式属性与星级；精确 CA/PA 与 13 项隐藏属性统一使用 `get_ige_player_hidden_profile`；打开并枚举官方核武面板（主教练/俱乐部/球员/职员）使用 `get_ige_panel_state`，修改字段/动作/关闭面板使用 `propose_ige_edit`，一键治愈/清禁赛/最大化战术理解力与士气/改财政与设施/不可解雇/转会移动使用 `propose_ige_quick_action`。未购买或未开启核武的存档自动返回 `isIgeAvailable: false` 而不影响任何普通功能。
  - **预备队和青训**：用 `get_squad(filter="reserves")` 或 `get_squad(filter="youth")` 获取原生名单和球员 ID。提升后先回读一线队，再从 `get_squad_registration` 核对该球员是否出现在当前赛事的可报名名单。
  - **赛事报名**：先看 `isWindowOpen`、`canConfirm` 和原生规则。`register`、`unregister` 与 `auto_select` 只编辑报名草稿，`hasUnconfirmedChanges=true` 时 `isRegistered` 反映草稿选择。确认开放且游戏允许确认后，用 `confirm` 提交。窗口关闭时，读取 `additionalRules` 中当前赛事原生的免注册条款，按条款规定的截止日年龄和培养条件核对球员资料，再以游戏接受名单为准。`additionalRules` 为空表示无可读条款，`isEligible` 仅描述报名勾选控件可操作。
  - **招募球员搜索**：用 `search_players` 查询球员数据库，`query` 使用 FM27 的全局姓名搜索。以 `nativeFilters` 和 `unverifiedFilters` 判断筛选范围，`totalMatches` 缺失时以可读取结果为准。用 `isFreeAgent=true` 确认自由身，优先选择 `canBeOfferedContract=true` 且未退役的球员。自由身原生数量含合同已到期的退役记录。`club` 优先读取合同所属俱乐部。
  - **自由球员签约**：用 `propose_contract_offer(operation="start_free_agent", player_id=…, player_name=…)` 打开对应球员的合同谈判。合同条款由后续提案独立确认。转会和合同提案返回 `Processing` 时按原 ID 调用 `wait_for_proposal`。
  - **IGE 治疗回执**：用球员 ID 指定目标。返回 `Processing` 时用同一提案 ID 查询 `get_proposal_status`，再用 `get_player_detail` 核对伤病。
  - **素材截图与短视频分镜**：`capture_game_screenshot`、`record_story_moment`（`take_screenshot=true`）和 `report_issue`（`include_screenshot=true`）都把当前画面作为 MCP 图片（PNG）直接返回给调用方，游戏机不保留任何截图副本。远程使用时取返回的图片块，Hermes 可使用响应中的 `MEDIA:` 媒体缓存路径；响应不再含 `filePath`，`suggestedFileName` 只是调用端保存时的建议文件名；`record_story_moment` 与 `report_issue` 的响应里另有 `screenshot.delivered` 表示图片是否送达，`capture_game_screenshot` 没有该字段，看 `ok`/`error` 或响应里有没有图片块即可。`record_story_moment` 仍把文字素材写入游戏机的 `moments.jsonl`，阶段结束后用 `query_story_moments(format="video_storyboard")` 导出分镜脚本（分镜不再含截图文件）。
  - **赛前选人和战术回执**：返回 `Processing` 或 `Queued` 时，用同一 `proposal_id` 调 `wait_for_proposal`，有需要就带原 ID 接着等。收到 `Busy` 时等回执给出的正在运行提案。只有在已确认预览需要排队时才用 `confirm_proposal(queue_if_busy=true)`，排到时会再次核对预览状态。
  - **比赛换人限制**：按 `canMakeSubstitution` 判断原生当前是否可提交，结合 `subsRemaining`（人数）和 `substitutionStoppagesRemaining`（停表机会）解释原因。替补名单仅用于核对可选球员。
  - **赛后查询职位中心**：如果 `get_job_centre` 返回 `isPageOpen=false`，先用 `navigate_to_screen(screen="portal")` 回到经理中心，再查询一次。只有 `isPageOpen=true` 时才能据空列表判断当前筛选无结果。
  - **Bug/卡死自检反馈**：遇到异常、卡住或功能缺口时调用 `report_issue` 自动打包游戏状态、可见 UI 控件探测、最近 MCP 调用审计与日志尾部到 `%LOCALAPPDATA%\FM27AiAssistant\issues\`，截图作为 MCP 图片随响应返回、不写入工单包；排查上下文可用 `get_diagnostics_bundle`。
- 写入前为本次操作生成唯一 `request_id`（建议 UUID），记录在当前任务上下文。断线或超时后按原 `request_id` 查 `get_proposal_status`；只有确认该调用未被接收时，才使用原参数和原键重发。若返回 `UnknownOutcome`，先回读对应游戏对象和阶段，再决定后续操作。使用 `wait_for_state_change` 检查重连前的存档分支和 `stateEpoch`。
- `Applied` 表示已核对生效。`PendingInGame` 或 `Unverified` 用 `get_proposal_status` 回读。`Stale` 时重新取数、生成预览并等待新的确认。断线时先查询原提案的结果。

## v2.1.22 行为变化

- **弹窗**：`respond_dialog` 按标题、正文与按钮识别弹窗。同一弹窗在应答后重新弹出时返回 `Rejected`（`readbackAfter` 含 `reopened=true reopenCount=N`），表示需要游戏内操作，不要反复重试；出现下一个不同弹窗时返回 `Applied`，并在 `flowState.activeDialog` 给出新弹窗，按提示继续 `respond_dialog`。
- **比赛内战术面板与伤病弹窗**：`get_match_day_flow` 返回 `isPanelOpen`、`panelKind`、`panelCloseAvailable` 与 `injuryStopPlayer`（场上伤员名单，重伤必换优先）；面板打开时 `availableFlowActions` 含 `close_panel`，弹窗打开时含 `respond_dialog`（弹窗正文读真实 UI 描述，不再只返回内部键 `injuredplayer`）。遇到「有受伤的球员」弹窗时，先 `respond_dialog` 关掉弹窗，再看 `get_live_match_state` 的 `injuredPlayers`（`mustSubOff=true`）与 `pendingSubstitutions`，把真正重伤的球员换下；若面板里已堆了错误草稿换人，用 `control_match_flow(action="close_panel", confirm_changes=false)` 放弃草稿再重换。`resume`/`proceed_stage` 会先关面板再执行并复检；若被弹窗拦住且面板未关，报错会明确说明面板仍开着并点出伤员。
- **实时阵容**：`get_live_match_state` 返回 `lineupSource`（`binding`/`visible-bar`/`none`）、`hasBindingLineupReadback`、`visibleStarters`、`visibleBench`、`sentOff`、`injuryHints`、`injuredPlayers`（含 `playerId`/`name`/`slotIndex`/`severity`/`mustSubOff`）与 `pendingSubstitutions`（战术面板里尚未确认的待上场替补草稿）；`lineup`/`bench` 的 `playerFields` 含 `injured` 布尔位。红牌或面板遮挡导致绑定底栏缺失时，仍可按 `visibleStarters` 判断换人。
- **球员档案**：`get_player_detail` 支持 `player_id`，可直接读取 `search_players` 返回的候选；结果带 `source`（`profile`/`recruitment_row`）与 `profileOpened`。`search_players` 的 `unreadableRows` 列出读不到的行。
- **合同谈判**：`get_contract_negotiation` 的 `stage` 为 `None/Started/Terms/Promises/Submitted/AwaitingResponse`，并带 `isActive`、`lastProposalId`、`submittedToGame`、`pendingInboxMessageId`、`nextAction`、`playerMismatch`。已提交报价、等待球员回复时 `isActive=true`。
- **导航**：`navigate_to_screen` 返回 `navigated`、`pageReady`、`route`、`availableEntries`；页面已开但控件未就绪不算失败。
- **回执**：球衣号码确认会等待原生确认弹窗，超时前返回 `Processing`/`PendingInGame`；`respond_inbox_message` 的 `readbackAfter` 区分 `applied`、`appliedButUnconfirmed`、`notApplied`。提案回执写入请求日志，重启后 `get_proposal_status` 仍能按 `request_id` 取回。
- **定位球**：定位球页已配置时 `propose_setup_wizard(target="set_pieces")` 返回 `Applied` 并带 `alreadyConfigured=true`，不再报缺少向导。
- **自由球员**：`manage_shortlist_and_scouting(operation="scout_player")` 可打开自由球员档案；对自由球员发转会报价会提前 `Rejected` 并提示改用 `propose_contract_offer(operation="start_free_agent")`。

## v2.1.23 行为变化

- **球衣号码读取**：`get_shirt_numbers` 现在返回 `players`（`playerId`、`name`、`position`、`currentNumber`、`needsNumber`）和 `availableNumbers`，数据来自球衣号码页自身的号码下拉；页面未打开时先 `navigate_to_screen(screen="shirt_numbers")`。`note` 说明来源与未解析数量。号码超出页面下拉提供的范围时，该球员会被标为 `needsNumber`。
- **球衣号码分配**：`propose_shirt_numbers(operation="assign", player_id=…, number=…)` 已实现。先预览再用 `confirm_proposal` 执行；目标行不在首屏时会滚动表格查找，执行后读回号码；页面没有显示该号码时会把下拉恢复为原值，不留半应用草稿。先用 `get_shirt_numbers` 取 `availableNumbers`，不要选已被占用的号码。
- **球衣号码确认**：`propose_shirt_numbers(operation="confirm")` 提交页面改动并确认原生弹窗；页面没有待确认改动时会返回明确错误，不要重复提交。
- **转会活动页**：`get_game_flow_state.activeScreen` 在转会活动页打开时返回 `Transfers`。

## v2.1.24 行为变化

- **UI 探针**：`get_diagnostics_bundle(include_ui_probe=true)` 的 `uiProbe` 新增 `visibleButtonsTotal`、`visibleDropdownsTotal`、`visibleButtonsTruncated`、`visibleDropdownsTruncated`；按钮上限从 60 提高到 400、下拉上限从 25 提高到 200，被截断时标记里会写明，不再静默丢弃控件。
- **工单包**：`report_issue` 生成的 `issue.md` 在 Visible Buttons / Visible Dropdowns 行写明总数与是否截断，并列出探针已捕获的全部控件。

## v2.1.25 行为变化

- **UI 探针**：`get_diagnostics_bundle(include_ui_probe=true)` 现在收录已显示但未启用的按钮与下拉，条目前缀为 `[DISABLED]`，并计入 `visibleButtonsTotal`/`visibleDropdownsTotal` 与截断标记；球衣号码页的号码下拉因此会出现在探针与工单里。弹窗按钮仍优先收集，400/200 上限不变。

## v2.1.26 行为变化

- **截图只交给调用方**：`capture_game_screenshot`、`record_story_moment(take_screenshot=true)`、`report_issue(include_screenshot=true)` 都在同一次响应里返回 PNG 图片块，游戏机不再保存任何截图副本。响应不再含 `filePath`，`record_story_moment` 的 `moment.screenshotPath` 与 `report_issue` 的 `screenshotPath` 均为空，改用 `suggestedFileName` 作为调用端保存时的建议文件名；`record_story_moment` 与 `report_issue` 的 `screenshot.delivered` 表示图片是否成功送达，`capture_game_screenshot` 的响应没有该字段（看 `ok`/`error` 或有没有图片块）。
- **工单包与分镜**：工单包只保留诊断文本，不再含 `issue-screenshot.png`；分镜脚本不再列游戏机截图路径（旧记录里已有的路径保持原样）。

## 比赛中实时统计、心态与战术槽切换

- **实时技术统计**：`get_live_match_state` 现在返回 `stats`（`"{主} - {客}"` 汇总行，如 `Possession: "54% - 46%"`、`Shots: "8 - 5"`、`ShotsOnTarget`、`xG`、`Corners`、`Fouls`、`Offsides`、`PassCompletion`、`ClearCutChances` 等，与赛后 Data Hub 风格一致；仅在双方都有该数据时出现）和 `liveStats`（`home`/`away` 两侧的类型化字段 + `raw` 扩展键、`source` 为 `match.stats` 或 `none`、`capturedMinute`）。首次绑定统计路径后插件会在非主线程轻等并重读，因此单次调用即可读到；`source="none"` 表示 FM27 当前未暴露可读统计。
- **心态与战术槽状态**：同一响应带 `mentality`（当前心态）、`availableMentalities`（比赛底栏下拉可选项）、`mentalityDropdownEnabled`（`false` 表示处于喊话/刚调整后的冷却期，暂时不能改心态）、`activeTacticSlot`（1-3）与 `tacticSlots`（三个槽的 `slot`/`name`/`valid`/`active`）。`opponentLineup` 与 `opponentShapeNote` 为尽力而为的对手球员与阵型（读不到时为空，不影响主流程）。
- **比赛中改心态**：`propose_tactic_change(operation="set_mentality", mentality=...)` 在比赛中可用，助教从比赛底栏心态下拉直接写值，**绝不切到 Portal 战术页**；`mentality` 支持中英文（`Very Defensive`/`全力防守`、`Defensive`/`防守`、`Cautious`/`谨慎`、`Balanced`/`平衡`、`Positive`/`积极进取`、`Attacking`/`进攻`、`Very Attacking`/`全力进攻`）与唯一前缀。冷却期会直接失败并说明原因；回执为 `Applied`（已回读确认）或 `Unverified`（已选但回读不一致）。若比赛底栏心态下拉当前不可见/未挂载，助手会**自动打开比赛内战术面板**（绝不切到 Portal 战术页）→ 等待下拉出现 → 写入心态 → 确认并干净关闭面板；未提交成功时会以 `confirm_changes=false` 关闭面板恢复现场。回读会在 `SettleDelayMs` 后轮询最多 3×300ms，未匹配但 FM27 仍有待生效战术变化时回执为 `PendingInGame`。
- **比赛中切战术槽**：`propose_tactic_change(operation="switch_slot", slot=1..3)` 在比赛中可用，助手按需打开比赛内战术覆盖层、点击目标槽位、确认并保证覆盖层关闭（失败时以 `confirm_changes=false` 恢复现场）。回执为 `Applied`、`PendingInGame`（等待下一次死球生效）或 `Unverified`。
- **仍然只在赛前/赛后可用**：`set_style`、`copy_slot`、`clear_slot`、`delete_file`。比赛中提交会被拒绝，先用 `get_live_match_state` 读回当前值再提上述两项。

## v2.1.33 行为变化

- **通用批量提案 `propose_batch`**：`title`、`rationale`、`items`（`{tool, arguments}`）三项必填，最多 30 项。工具必须是 `propose_*`，不能嵌套 `propose_batch`，不能把比赛内外动作混在一批，冲突的场上换人会被拒绝。批量拍平成一份多步骤提案，整批只生成一个 `proposalId`/预览版本，玩家只确认一次。
- **战术批量 `propose_tactic_change(operation="batch")`**：`changes` 为 1..30 项的有序数组，每项是一个非 batch 的战术操作（`set_style`/`set_mentality`/`set_team_instruction`/`set_player_instruction`/`switch_slot`/`copy_slot`/`clear_slot`/`delete_file`），数组顺序即执行顺序，不可再嵌套 `batch`。跨工具的批量请用 `propose_batch`。
- **多步骤回执**：多步骤提案确认后可能先返回 `Processing`，此时用同一 `proposal_id` 调 `wait_for_proposal` 取最终回执（超时用同一 ID 接着等，不要重复 `confirm_proposal`）。回执带 `totalSteps`（总步数）、`completedSteps`（已完成步数）和逐步骤 `steps`（`status`/`message`/回读值）。
- **`PartialStopped`**：执行在某个失败步骤处已停止，后续步骤**没有被应用**（不是「已应用但未确认」）。先回读当前实际状态、修正失败原因（槽位被占用、指令 ID 失效、弹窗遮挡等），再只把**未完成的剩余步骤**重新提案一次，不要重发整批。
- **何时批量**：几项互相独立但属于同一次玩家决策的改动（如同一名球员同时改角色定位与球员指令、同一场比赛的赛前阵容与心态）。**何时不要批量**：互不相关的决策（转会报价与训练强度、签两名不同球员）分别提案；比赛内外动作必须拆成两批；需要中途人工判断的环节不要塞进同一批。

## 连不上时

- Hermes 显示 `transport is down` 或 FM27 工具暂时从搜索中消失时，保留当前任务和原提案 ID。Hermes 会尝试重连，连接恢复后用 `get_status`、比赛阶段和原提案回执核对现场，再继续原流程。
- 端口未响应时，先确认 FM27 仍在运行，再查游戏电脑的 `%LOCALAPPDATA%\FM27AiAssistant\bootstrap.log` 和 `mcp.log`。重开游戏后重连，再用 `get_status` 核对存档。当次游戏的提案随游戏会话结束。
- 连接被拒绝或超时时，确认 FM27 正在运行、游戏电脑的 MCP 监听在 `0.0.0.0:5728`，并检查 Windows 防火墙规则 `FM27AiAssistant-MCP`。

管理防火墙规则、更新和卸载使用 `fm27-mcp-maintenance`。

## v2.1.39 进球后「确认战术调整」弹窗语义（必读）

- 进球后 FM27 会弹出原生模态框「确认战术调整」/「Confirm Tactical Changes」，正文为「在这个进球后照常进行战术变化」/ "Make tactical changes after this goal"，按钮为 是/否 或 Yes/No。
- **选 `primary`（是 / Yes）= 保留并照常执行此前已提交的待生效换人与战术微调**，它们会在下一次死球生效。
- **选 `secondary`（否 / No）= 取消并丢弃此前已提交的待生效换人与战术微调**。不要把「否」误读成「保留我的调整」——已排队换人（含把受伤球员换下）会被直接丢弃，需要重新提交。
- 弹窗快照的 `activeDialog.actionGuidance` 会给出同样的语义提示；`respond_dialog` 的回执在弹窗关闭或被替换时会追加明确结果说明（已保留 / 已取消并丢弃）。
- 比赛中 `propose_tactic_change(operation="set_mentality")` 在底栏心态下拉不可用时会自动打开比赛内战术面板、应用、确认并干净关闭。
