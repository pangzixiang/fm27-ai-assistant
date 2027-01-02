# FM27 MCP 2.3.0 接入与回读

共 50 个公开工具。保留原有名称。客户端可以按 `tools/list` 探测新增参数，旧版服务端可能拒绝未知字段。

## 2.3.56 的谈话与发布会答复

在赛前比赛日界面，游戏报告的 `TunnelInterview` 阶段可能仍显示训话。只有在 `StepOntoThePitch` 看到“前往场边”和“球员通道采访”，且当前问题和答案都能与原生文字一一对应，才补入赛前采访题干。

从比赛离场后，主界面（`Portal`）上的“赛后球员通道采访”可能显示为 `PlayerChat`。当原题和历史都为空时，插件会核对“比赛反应”标题、采访面板、唯一的“肢体语言”标签后的问题行及当前所有回答选项，只有整页文字完整且匹配时才补入 `promptText`。

`respond_conversation` 返回 `submitted=true` 且 `Unverified` 时，立即停止游戏写入。即使态度、`conversationKey` 和选项序号同时变化，也禁止换号重答、改选、结束对话或推进。插件在同一进程、存档和游戏日拦截对未核实原题的重复点击。重连或重启后仍须保留原回执。

先单独读 `get_active_conversation`，等回执后再读 `get_screen_snapshot(section="text",limit=60)`。用原 `requestId`、所选答案和两次读回上报 `report_issue`，记录 `dispatch=pause` 并结束本轮。即使读到明确追问也不再回答。

同一 MCP 进程在收到游戏原生的已提交未核实答复后，暂停该存档的新操作，拒绝时返回 `reason=ConversationReview` 和 `submitted=false`。此时即使没有工单编号，`get_status` 也可显示 `gameplayPaused=true`。可以读取、查原回执、暂停比赛、普通保存和上报故障。新故障登记后沿用原有 `pauseOnFault` 策略。切换客户端、复用旧工单或提交功能建议均不能解除核查。

[旧版追问五步](../integrations/career-archive/README.md#区分补报与交班)仅供历史审计。

## 2.3.55 的发布会答复

原生对话没有题干时，插件尝试从发布会文字中定位记者当前的完整问题。题干参与对话编号。仅有态度、显示进度变化，或题干刚加载、暂时消失，均不能单独证明答复生效。

## 2.3.53 的角色与课表读回

首次读取角色菜单时，游戏可能把英文名换成本地化名称。插件保留两次名称，核对同一战术、槽位、球员、阶段和两次实际角色编号。缺少对应编号时不能用译名猜测。

课表在门户页也可核对全局日历中已设置的课程。需要修改时，当前游戏版本会打开训练总览，等待指定日期和时段的卡片加载，重新核对可编辑状态及原课程。只有全局读数、实际卡片不在当前周或编辑器已打开时，不会盲目提交变更。

## 2.3.52 的批量设置

游戏已经达到某项目标时，插件先读取游戏内的实际设置。只有当本批操作相互独立、每一步和目标都能唯一识别、本项的请求与实读完全吻合，才允许跳过点击并继续。该项记录 `Applied`、`submittedToGame=false`、`alreadyConfigured=true` 和对应的 `evidence`。检查剩余步骤时仍要逐项读取游戏，不会由本项推断后续结果。

| 同批可处理的设置 | 不能重复的目标 |
| --- | --- |
| 赛前排阵 | 槽位和球员各自唯一 |
| 赛前角色 | 槽位与有球或无球阶段的组合 |
| 个人训练的设置或清除 | 球员，即使改的训练内容不同 |
| 团队课程 | 日期与训练时段的组合 |
| 团队训练强度 | 体能档位 |
| 职员职责 | 确切的职责 |
| 出售或出租挂牌，不含要价 | 球员 |
| 定位球主罚顺序移动 | 类型与左右侧的组合 |
| 点球规则开关 | 规则 |
| 教练分工的分配或取消 | 教练与训练区域的组合 |

每批只处理表中同一行的独立设置。混合操作、目标冲突、依赖前一步的确认、待生效或读回不全的操作不能套用此规则。点球排序、队长顺位、合同及编辑器操作仍有各自的确认要求。超时后只查原提案号，已达成的步骤需要同样的原生证据。若批次已停，按 `PartialStopped` 处理，不重发。

## 2.3.51 的赛前排阵

同一批次中，每个目标槽位和球员只能指定一次。允许把首发和替补互换。比如第 2 项把替补 13 换到首发 7，游戏可能已经把原 7 号位球员放到了 13。后续要求该球员进入 13 时，插件会再次核对存档、日期、战术槽、球员编号和姓名，确认后无需再点击。

此时步骤为 `Applied`、`submittedToGame=false`、`alreadyConfigured=true`，`evidence` 提供 `slotIndex`、`requestedPlayerId`、`observedPlayerId`。只有全批都是互不冲突的赛前选人且证据完整时，才允许越过这一步继续。复查旧提案不会代为执行剩余项。自动执教遇到 `PartialStopped` 时按故障流程停写，保留原提案号和读回，不自动补交。

## 2.3.50 的报名确认

单步报名确认已经点击、回执为 `Unverified` 且取得提交前的选择证据时，MCP 在本次游戏进程内对该存档分支暂停后续写入。换连接、换请求范围和排队确认都不能绕过。被拦操作返回 `Rejected`、`reason=RegistrationReview`、`submitted=false`，`blockingProposalId` 指向原报名提案。查询旧回执不会重放操作或解除暂停。允许只读检查、导航、普通保存、暂停比赛和报障。

1. 查 `get_game_flow_state`，核实存档、日期及当前弹窗的标题、正文、按钮和键。只有本人授权的本次提交可用 `respond_dialog(action="primary",expected_title=...,expected_dialog_key=...)` 回答一次。不同名单可能出现完全相同的弹窗键。
2. 答框后用 `get_registration_and_numbers(section="registration",allow_navigation=true)` 读取同赛事全表。回执的 `before.playerIds` 和 `after.playerIds` 包括未勾选的球员。逐人核对永久编号、勾选集合、已选人数与规则。旧页数据不确定且当前日常流程允许离开时，回经理中心，查流程，重开全表，再查流程。只复查一次。
3. 工具核对同分支同日、同赛事、答框关闭、全表编号、已选集合、计数和两项明确为假的草稿标志。不能证实时，保留原回执，`report_issue` 并停手。已触发分支故障暂停的工单接管阻断。禁止再次确认、改点邮件或推进日期。通过核对仅表示这份选择已无待提交改动，球员参赛资格另核。

## 2.3.49 的合同承诺

合同面板的「建议约定」属于 `Promises`，用 `propose_contract_offer(operation="set_promises")` 处理。改变上场时间可能使原来的「确定承诺」变成「建议约定」。工具在点击前重新核对球员、选项和可用按钮，建议后回到承诺页时须重读经纪人要求，重新决定。合同面板打开时，对话类型为 `ContractNegotiation`，禁止通过普通球员对话提交或用 `advance_game` 越过。「取消合同谈判」不推进承诺。

当继续按钮显示「合同谈判」，必回列表却为空时，先不带球员过滤且禁止导航地读 `contract_negotiation`。确认没有活动面板、对话、弹窗或待核操作后再进入收件箱。确认页面已就绪并按邮件编号核对标题和可用操作。进入会谈后不要切页。承诺、工资与年限草稿、确认协议、球员接受是不同阶段。

## 2.3.48 的立即转会

用 `get_inbox(mode="message")` 核实原定转会日。对可用的「立即出售」传消息号、准确动作及完整 `expected_subject`。这一步的 `Applied` 只确认打开提前转会表单。表单可跨页面保留，`get_game_flow_state` 会显示 `stage=Dialog`、`canContinue=false`。核对 `activeDialog.body` 中的球员、去向与 `immediateTransferFee`，金额、去向变化或取消后重新打开都会使旧 `dialogKey` 失效。

用 `respond_dialog` 明确传 `action=button_label`、`expected_dialog_key`、`expected_title` 和准确的 `button_label`。只支持按显示金额提出请求，或取消。缺少条款时不能确认。确认后另外查看对方回应和实际离队时间。原请求待核时不要重发，邮件非必答、仍在队或已保存均不足以证明交易结果。

## 2.3.45 的生涯资料和收件箱

`get_club_management(section="career_profile")` 被动读取当前人类教练的游戏介绍、奖项、荣誉、里程碑和任职记录。传正整数 `player_id` 读取指定球员的游戏介绍和赛季履历。核对 `found`、分支、日期和人物编号再引用，列表有截断标记时仅表示已读部分。读取无需切换页面。

经理中心消息角标出现 `9+` 时也能识别消息页签。未读数仍取原生状态，单封邮件继续核验消息编号与正文。

## 2.3.41 的个人训练页

`navigate_to_screen(screen="player_training", player="球员编号")` 使用字符串形式的编号，也支持全名。先从 `get_training(section="overview", include_individual=true)` 确认同一人的编号、姓名和当前计划。

训练页切换球员时，旧菜单可能暂时留在界面上。插件从当前下拉菜单和事件来源读取球员引用，按存档和引用分别查询球员编号，并在实际点击前再次核对。导航结果的 `person` 是球员引用对应的编号，`card` 是卡片上可直接读取的编号，`record` 是其他类型记录提供的编号。卡片字段暂时缺失时仍可核对关联球员。编号冲突、球员不明确或找不到唯一的目标菜单时不会提交选择。

确认目标一致且 `navigated=true`、`pageReady=true` 后再调整。若姓名导航失败，可用训练表中的编号再导航一次。仍不能核实就保留原计划。球员资料返回 `source=squad`、`profileOpened=false` 只能说明资料来自名单快照，不能据此判断训练菜单的归属。变更后核对 `requestedPlayerId`、`boundPlayerId`、`observedPlayerId` 及完整训练表，避免重复写入。

## 2.3.40 的解约与弹窗

用 `propose_transfer_action(section="player_status")` 解约时，按球员编号核对姓名，`expected_current` 填完整姓名。`release_free` 和 `mutual_termination` 会在点击前复查弹窗编号及球员。操作前所见的确认文字只作历史记录。

- `primaryAttempted` 表示尝试调用按钮，`primaryInvoked` 表示调用返回成功。二者都不能证明球员已离队。
- `PendingInGame` 时先读 `get_game_flow_state`。没有 `activeDialog` 就不点，仍有弹窗时先核实对象和按钮，再使用当前的 `expected_dialog_key`。不要用旧标题、`initialReadbackAfter` 或历史编号重试。
- 用原提案号或请求号调用 `check_proposal`。球员离开名单且同一编号和姓名的球员已成为自由球员，才返回 `Applied`。证据不够时保留待核状态，不重复提交解约。
- `respond_dialog` 执行前确认为空窗，返回 `Rejected`、`submitted=false` 和 `verification=notApplied`，下一步只读游戏流程。实际调用按钮失败仍要检查故障。

## 2.3.39 的个人训练

先读 `get_training(section="overview", include_individual=true)`，用 `individualFields` 按编号定位球员。分别核对专项、控球和无球角色、强度与自动标记，跳过已满足项。清专项用 `individual_clear` 和 `part="focus"`。切换球员时，旧菜单可能还在显示，插件只对绑定目标球员与目标字段的菜单操作。

| 回执 | 处理方式 |
| --- | --- |
| `trainingTargetNotBound` | 核对球员、项目、可编辑性和菜单归属。若首步明确未提交，先按只读指引查看训练表。需要时用 `navigate_to_screen(screen="player_training",player="准确姓名")` 重新定位。不能确认同一人就停下。 |
| `trainingChoiceUnavailable` | 已核对目标菜单，但选项不存在或不可用。用原文核实可选项，其他专项需独立决定。 |
| `alreadyConfigured=true` | 当前计划已满足，不再点击。批次要检查是否有后续步骤没有执行。 |
| `Unverified`、`PartialStopped` | 先按原号查询，核对哪些步骤已经提交，再读全表。不要重新提交整批。 |

单步回执的 `evidence` 包括目标编号、字段和目标值。菜单操作核对 `boundPlayerId`，计划读回核对 `observedPlayerId`、`actualValue`。明确未提交、无需点击及菜单外的强度操作可能没有菜单编号。空白读值不能证明已清空。

## 2.3.38 的执行回执和只读复核

写入前用 `set_autonomy_policy` 设定本轮 `request_scope`。每个决定使用独立短号，保留回执上的完整 `requestId`、分支和 `proposalId`。换会话后可以用完整号取回既有结果。未登记的其他轮次编号会被拒绝。相同编号配不同参数不会发起第二次写入。遇到 `Busy`，提案号指向阻挡者，先用 `get_status` 确认空闲。

| 看到的结果 | 接下来怎么做 |
| --- | --- |
| `Processing`、`Queued` | 按 `recovery.arguments` 用 `check_proposal` 等待。提案号或请求号任选一个。超出等待预算只能说明还没有终态。 |
| `PendingInGame` | 逐步核对 `submittedToGame` 和当前游戏阶段。换人看 `evidence.stage` 的 `stagedInTactics`、`pendingInMatch`、`onPitch`。有草稿、伤停、弹窗或未核实步骤时先看 `matchPauseOutcome` 与 `matchFlowAdvice`。 |
| `Unverified`、`PartialStopped` | 暂停后续写入。按原号只读复核可查的步骤。核对 `completedSteps`、`firstFailedStep` 和每步状态，未执行的部分不会自动补交。 |
| `alreadyConfigured=true` | 当前状态已满足。检查 `submitted` 或 `submittedToGame`，不要把原有设置或旧报价记为本次新提交。 |
| `readbackUnsupported=true` 或 `canRecheck=false` | 保留原回执。若有 `recovery.tool`，按所给参数读取业务状态。缺独立证据就保持待核。 |

`receiptSource` 区分执行结果 `execution`、专门回读 `recheck`、进程缓存 `cached` 和重启后日志 `journal`。缓存与日志只提供历史证据。直接操作按原号查询也不再次点击。再次观测可保留 `initialMessage`、`initialReadbackAfter` 和 `initialEvidence`。有恢复指引时，顶层 `nextAction` 和 `recovery.tool` 保持一致，`resubmit=false`。遇到 `UnknownOutcome`、断连、身份或分支冲突，先核实原号与当前存档。

- 报名区分草稿、确认弹窗、重开后的名单与实际参赛资格。看同一赛事的球员编号集合、规则、两项待提交标记和必回变化。人数相同或有未满足规则时，不能直接判断名单或资格。球衣号码自动分配先验证页面、唯一名单和按钮，随后核对每人号码及唯一性。
- 合同确认须在当前面板看到同一对象和提交态。关闭面板、原先已提交、完成签约三者分开。球探仅用明确的俱乐部考察入口。若有多个选项，只认唯一启用的顶层“任何球探、持续一周”。已有停止入口时保留现有任务。核实 `details.selected` 和候选路径。费用弹窗先按本人和弹窗键查流程，报告是否完成另查。
- 转会报价的 `wage_percent`、`clauses` 未开放给 MCP。需要这两项时用游戏原生报价编辑器。客户端应刷新工具清单。

## 2.3.36 的梯队参赛选择

- `move_player_squad` 的 `available_youth` 和 `available_reserves` 共用球员的原生参赛菜单。先用永久球员编号查询，省略 `availability_path` 时只打开资料并列出选项。`Applied` 配合 `details.inspectionOnly=true`、`submitted=false` 表示查询完成，未改变设置。
- 2.3.36 起，不带路径的参赛查询在辅助模式或故障暂停时也可用。相同请求号仍重新读菜单。带路径的请求保留直接操作授权、故障停派和同号回执检查。工具等待本人菜单完成绑定，查询、提交和回读分别核对球员身份。
- 核对 `details.playerId` 与 `details.options`。每项含完整 `path`、`enabled` 和 `selected`。球队、有效期限和分钟数由完整路径决定。已选中就保留。需要变更时用同一球员编号、新请求号，原样传入唯一启用路径作为 `availability_path`。过期、重名或禁用的未选项不会提交。调队入口不参与匹配。
- 提交后重新打开同一人的菜单，唯一同路径带选中标记才确认。无法核对时保留 `Unverified`，只读复查并报告，禁止重发。可供梯队选用不保证赛事报名、实际入选或上场时间。

## 2.3.34 的教练分配页

- `navigate_to_screen(screen="coach_assignments")` 支持训练页直接显示的「教练分配」按钮和下拉菜单。已打开时只核对页面，切换后等待九区负荷和每名教练的九格分工。
- 长名单按游戏表格的总行数逐屏核对。读完恢复原滚动位置。`allow_navigation=false` 时只读已加载的行。人数不足、切页或前后数据冲突时返回未就绪，不能据此判断某名教练不在队内。
- 等到 `pageReady=true` 再用 `get_training(section="coaches")` 读取。按 `assigned` 判断负责区域，`enabled` 表示该格能否修改。页面已开但数据不全时先重新读取，不能把空行当作已清空分工。

## 2.3.32 的收件箱未读核对

- `get_inbox` 列表只返回有效数字消息编号。界面标题和新闻卡片可能重复展示同一封已读邮件。没有可用编号的必回信号仍计入阻塞，先核流程和全局提醒。
- 门户列表可能暂留已读项。仅在每行有不同的有效编号、读标记齐全且逐封统计与游戏未读数相符时，才从门户计数中扣除已读项。`unreadMessageItems` 也包含近期消息，按各项 `isUnread` 判断。
- `respond_inbox_message(mark_all_read=true)` 的回读同时列出核对后的 `portalUnread`、游戏计数 `humanUnread` 和原始行数 `portalRows`。已确认零未读时无需点击，返回 `Applied` 和 `submitted=false`。计数未知或仍有未读时，未提交保留 `Failed`，已点击且未核实保留 `Unverified`。不要重发或据此跳过必回。

## 2.3.31 的工具校验和结果复核

- 50 个公开工具保持原名。校验复用工具架构，参数和值仍按次读取。重复字段、跨操作参数、身份不明的写入在提交前拒绝。批次先检查全部步骤，分组有成员交叉或与自动分配、解散混用时先分开操作并回读。
- 未完成或结果不明时，回执可附 `recovery`。按 `code` 提示核对，`tool` 和 `arguments` 指向只读复查。`resubmit=false` 禁止自动重发。遇到连接中断先恢复同一分支和会话范围，再按原请求号核结果。
- 报名按当前赛事核对草稿与已选编号。`canUndoChanges` 只说明能否撤销。无法证实已提交时保留 `hasUnconfirmedChanges=true`，不据此再次提交。

## 2.3.31 的导师、职责与球探候选

- `get_training(section="mentoring")` 区分已读取的空列表和读取不全。`propose_training_change(operation="mentoring")` 创建时锁定三个一队编号，核已入组、重复与错人，确认前检查勾选结果，创建后和回查时核成员。解散要求唯一匹配的 `expected_current` 以及相符的成员。取消选人后复查小组。已核实名单为空时可见 `members=[]`，成员人数或编号未核清时读取报错。只能清理本次创建并核实为空的组。自动分配后需核成员变化。用最新读取核验结果，未决操作不能重发。
- `get_club_management(section="responsibilities")` 查职责。用 `propose_club_management(section="responsibility")` 指定唯一职责全名及 `assignee` 的 `human` 或 `delegate`。仅对无预存草稿、权限及目标已确认的单项执行，草稿和确认后还要逐一核对其他职责。不能指定某个职员姓名或整组接管。
- `get_registration_and_numbers(section="scouting",allow_navigation=false)` 新增只读视图。按当前招募行或档案列出已核实编号的可见候选，保留已显示的属性范围。返回 `complete=false`，不能据此断言全库没有候选。当前能力星级不作球探评级。

## 2.3.30 的球探报告

`manage_shortlist_and_scouting(operation="get_scout_report")` 只读取球探摘要。传入 `player_id` 和 `player_name` 时，优先匹配已绑定的球员，必要时用姓名检索并核对永久编号和全名。单独传入编号或姓名仍受支持。全局姓名搜索可能漏掉本地化名字。

1. 首次筛选时保留搜索条件、`offset`、`limit`、球员编号、全名和俱乐部。切页、跨日或重启后，先用原条件重查 `search_database`，核对同一行的身份和俱乐部。名单顺序可能变化。
2. 先用该行的编号和全名查 `get_player_detail`，匹配后再用同一对参数查报告。期间不要并发搜索、打开其他档案或提交考察。身份无法核实时返回 `Rejected`、`submitted=false`，按原筛选重新定位。未能核实本人就停下，不能改查同名球员。
3. 以 `reportAvailable` 和实际 `grade` 为准。“需要球探考察”等占位和空值返回 `Unverified`、`reportAvailable=false`、`grade=null`。报告有评级也不能证明某次具体委派已完成。通过原请求回执和邮件复核，不重复派遣。真实的工具失败和写入异常照常报障。

## 2.3.29 的报价回复

游戏可能在回复一笔报价后重排整张转会活动表，其他球员的行号也可能变化。`propose_batch` 每批最多包含一笔 `respond_offer`。若有多笔，整批在创建提案前返回 `Rejected`，没有提交任何步骤。旧工具名 `propose_transfer_offer_response` 计入同一限制。单笔回复仍可与独立改动一起提交。

1. 用 `get_transfers_and_contracts(section="offers")` 读取当前列表。核对球员全名、对方俱乐部、方向、类型、金额、条款和可用动作。
2. 对已授权的目标单独调用 `propose_transfer_action(section="respond_offer", offer_id=当前行编号, expected_player=当前行全名, operation=已确认动作, ...)`。若为 `Processing`，用原提案号查 `check_proposal`。
3. 核实结果后重新读取报价，逐笔匹配剩余目标。勿沿用旧行号、靠倒序或只凭姓名重定位。同人多份报价无法唯一匹配时停手核实。
4. 旧版批次若已返回 `PartialStopped`，先检查每一步的提交状态和最新报价。保留已生效步骤，未确认结果禁止重发。只处理明确未提交且仍待处理的目标。

## 2.3.28 的转会操作

`propose_transfer_action` 根据交易意图选择一个 `section`。下表省略各分区共用的 `title`、`rationale` 和请求编号。批量提案逐项遵守相同规则。

| 意图 | section | 参数 |
| --- | --- | --- |
| 买入或租入 | `bid` | `player_id`、`player_name`、`bid_type` 取 `transfer` 或 `loan`，可传 `fee`。不传 `operation` |
| 处理已有报价 | `respond_offer` | `offer_id` 和当前行允许的 `operation`。转会活动行用 `expected_player` 传完整姓名 |
| 本队挂牌、撤牌、挂牌外租、推荐 | `player_status` | 传 `player_id`，`operation` 按意图选择 `transfer_list`、`unlist`、`loan_list`、`offer_to_clubs`。建议传同一行的 `player_name`。不传 `bid_type` 或 `fee`。只有推荐可选传 `asking_price` |

挂牌示例为 `section="player_status", operation="transfer_list", player_id=球员编号, player_name="当前全名"`。仅查看时用 `get_transfers_and_contracts` 查询报价并核对阵容和邮件。`player_status` 是写入提案，不能省略操作名来查询。合同解约仍须显式提供 `expected_current`。

混用分区时返回 `Rejected`，不创建提案、不自动改投其他分区。旧版若返回打开报价表失败，先检查原始 `section`、每步 `submittedToGame` 和当前转会记录。买入报价表的按钮列表不能说明本队挂牌菜单是否可用。已提交或结果不明的动作禁止重发。确认未提交后，再根据当前状态和授权决定下一步。

## 2.3.27 的强制伤退补位

比赛底栏可能在伤员必须离场后缩短为十人，而战术表仍显示十一人。例如，战术表的左前腰显示为 `S. Choquet`，比赛事件用全名 `Steve Choquet`。首字母与余下姓名必须在队内唯一匹配，且强制伤退事件的球员编号必须一致。只有普通受伤标志、姓名有歧义或无法核实位置时，停止换人并保留现场。

先核对 `get_live_match_state` 的 `injuredPlayers`。使用 `source=tactics-table`、`mustSubOff=true` 对应的球员编号及 `slotIndex` 提交换人。当中锋因底栏压缩移到了同一行时，插件会拒绝将他作为该位置的换下者。可以用 `get_screen_snapshot(section="rows")` 检查战术表的球员、现状及位置。

原生菜单接受补位后，插件核对受伤球员是否离开该战术行、新人是否占据该位置，以及归位的其余十人是否一致。若 `InMatchTactics` 仍开着，核对草稿后用 `control_match_flow(action="close_panel", confirm_changes=true)` 确认。确认后比赛可能自动继续。先查暂停状态、换入者、剩余名额和窗口，再决定是否需要恢复播放。

## 2.3.26 的暂停换人

当比赛底栏在提交后短暂缺行，或待生效球员已从替补名单移走时，助教会在同场同一分钟的暂停中，用原生菜单提交时核实的球员编号和位置复核。必须读到完整的 11 个位置，所有未变动的球员、当前换人和此前仍待生效的换人都要逐个吻合。已出场、红牌、重复或位置冲突均不能用这份记录补全。游戏恢复播放、换场或读到完整的无待生效阵容后，这份记录失效。

例如，一次暂停中拟换第 8 位和第 7 位。若第一步已提交但无法核实，批量会中断。检查原提案的 `steps` 和每项的 `submittedToGame`，再查 `get_live_match_state` 的场上人选、待生效名单和已用替补。未执行的第二步仍要等第一步的结果明确后再决定。不要重发整批。待生效只代表游戏已接收，出场后还要核实球员、位置、剩余名额和窗口。

## 2.3.25 的连续换人

`get_live_match_state` 和 `wait_for_match_event` 的 `pendingSubstitutions` 同时提供底栏当前行号 `slotIndex` 和已核实的换下前位置 `outgoingSlotIndex`。用后者与提案中的 `slot_index` 核对，同时检查 `outgoingPlayerId`、`incomingPlayerId`。缺少证据时换下者和原位置留空。

例如，原第 3、4 位的换人尚未生效时，再换第 8 位，游戏可能把先前两名待换下的球员排到末尾，新替补显示在第 6 行。只有前一批待生效记录、完整十一人和其余十人的编号顺序都吻合，才按第 8 位核对新换人。先前暂时隐去的替补此时也不列入可选名单。名额和换人窗口以游戏实际回读为准。

`PendingInGame` 表示尚待生效。按原提案号复查，实际出场后核对新球员的编号与位置、离场者、`usedSubstituteIds` 和剩余名额。不要根据临时行号重发。

## 2.3.24 的球员合同年限

用 `get_transfers_and_contracts(section="contract_negotiation", allow_navigation=false)` 核对当前球员的编号、姓名、`wageText` 和 `contractLength`。谈判中的 `availableLengthYears` 来自当前报价的到期日下拉框，按原顺序列出整年选项。空列表表示读不到可靠的完整选项。每次切换球员或收到还价后重新读取。

例如，面板仅提供 4、5 年，请求 `submit_offer(wage=9000, length_years=3)` 时，两次读到同一球员、阶段、草稿和完整选项后，返回 `Rejected` 和 `submittedToGame=false`。工资与年限保持原值。先按授权决定是否另拟方案或退出。助教不会自动改选 4 年或确认协议。身份、控件、选项或提交结果无法核实时，核对原提案和面板，勿重发。

## 2.3.23 的替补席空位与个人微调

`targetPlayerIndex` 是比赛名单里的连续编号。前 11 人为原始首发，随后按替补席顺序排列入选球员，跳过空位。例如，只有第 20 号槽为空时，替补席第 21、22 号槽的球员分别对应微调编号 20、21。换上场后仍沿用这个编号。

调用 `propose_match_tweak(scope="player")` 时，从实时阵容的同一行取当前 `slot_index` 和 `player_id`。用 `targetPlayerId`、`tweakId` 和 `operation` 分别核对每名球员的生效、待启用或待取消状态。暂时无法唯一识别时，保留未核实状态，查原提案及比赛实况，不重发。

## 2.3.22 的球员姓名与工作证进度

`get_transfers_and_contracts(section="offers")` 从同一张球员卡的姓名行取 `playerName`，按选中的卡片读取对应报价。工作证阶段的 `status` 显示 `WorkPermit (工作证)` 或相应的界面文字，`feeText` 保留金额、周期和工资比例。这个阶段不代表工作证已获批或交易已完成。没有可用操作时检查后续邮件和转会活动。

对 `ta:p…:r…` 调用 `propose_transfer_action(section="respond_offer", ...)`，传入最新的 `offer_id` 和该行完整的 `playerName` 作为 `expected_player`。姓名缺失、行号变化或选中项不符时不会提交，收到 `Stale` 后重读报价。一个球员可能有多个买家，仍须核对对方俱乐部和金额。

## 2.3.21 的转会回读

`propose_transfer_action(section="player_status", ...)` 的 `transfer_list`、`unlist`、`loan_list`、`offer_to_clubs` 会在球员本人菜单上查找指定动作。明确置灰且没有尝试调用时，回执为 `Rejected`、`submittedToGame=false`，步骤的 `readbackBefore` 包含菜单路径和动作。先核对球员状态、已有报价和邮件。置灰本身无法证明已挂牌、已成交或转会窗关闭。查不到菜单或调用结果不明时检查原回执和游戏现场，勿重复提交。

`get_transfers_and_contracts(section="offers")` 优先从同一行的俱乐部列读对方名称。行内可接受、拖延或谈判时按来价处理，保留 `reject`。己方主动报价等待回复时仍可能提供 `withdraw`。这两个指令共用一个原生按钮。点击前若发现方向已变，返回 `Stale` 并要求重新读取报价。合同阶段的 `ContractOffered` 表示等待球员决定。报价操作前重读行号、球员和对方俱乐部。新报价用 `section="bid"` 并省略 `operation`。

## 2.3.20 的名单保护

`propose_setup_wizard(target="tactics", quick_pick=false, ...)` 用于建战术，默认不触发快速挑选。建备选阵前读 `get_tactics(section="overview")`，记下空槽、已有战术、首发和替补。换阵可改变球员站位。建好后回读新槽、两阶段阵型及首发、替补各自的球员编号，再按比赛需要调整站位和角色。

只有玩家允许、首发与替补均为空时才可显式传 `quick_pick=true`。实测休赛期按钮可用仍可能清空名单。已有选人时返回 `Rejected` 且未操作向导，核对原阵容后改用 `false`。新建后已有名单也不会点击快速挑选。若 `Unverified` 且已提交，先查原回执和当前槽，逐项核对人员，勿重新建阵。即使首发已另行补齐，也要独立检查替补。没有专用回读的动作在 `check_proposal` 时保留原始证据，未核实状态继续触发故障检查。

## 2.3.19 的推荐条款

球员续约进入 `Terms` 且有“推荐条款”时，`propose_contract_offer(operation="submit_offer", player_id=编号, player_name=全名, wage=165000, length_years=5)` 可以显式核对当前周薪和年限。仅在当前合同的 `wage-term` 数值框和 `negotiation.enddate` 选项中匹配请求，忽略其他金额和日期中的年份。先核实两项，再修改不同值，点击前重读。`submit_offer` 返回 `Applied` 只说明已向经纪人提出条款。即使进入 `ReadyToFinalize`，经纪人也可能重申原有条件。先复核回应中的周薪、年限和其他条款，完全符合授权时才另行 `finalize`。

无面板时只能查到本进程最近操作的合同。切换球员或重启后，`stage=None`、`isActive=false` 或原合同尚未更新，均不足以判断旧报价已经失效。先查提交回执、收件箱和合同。没有明确结果时先等待或复查，避免重复报价。

## 2.3.18 的合同面板

连续谈判时，FM27 可能把同一面板位置分配给另一名球员。插件从当前合同按钮取得会谈对象，按存档和球员分别绑定编号和姓名。只有唯一对象的正数编号和报告全名核对通过后，打开的面板才返回 `playerId`。

`start_renewal` 后用 `get_transfers_and_contracts(section="contract_negotiation", allow_navigation=false)` 核对当前阶段、编号和全名。若身份仍未确认，保留面板并重读。遇到目标不符时停止操作。已提交的报价无需重发。

## 2.3.17 的临场换人

`get_live_match_state` 和 `wait_for_match_event.liveState` 的 `usedSubstituteIds` 列出本场已确认出场的替补，包括仍在场上和后来被换下的球员。后者不能二次上场。换下仍在场上的替补时，照常用该球员在 `lineup` 中的球员 ID 和实时槽位。加时增加换人名额时，已出场记录仍有效。

从最新的 `bench` 选择换入者。先检查球员资格、伤病、`canMakeSubstitution` 和剩余次数。`pendingSubstitutions` 里的换入者暂时不可重复选择，撤销后重新读取。只有原生出场标记或比赛绑定阵容能确认替补已出场。仅看赛前名单、可见底栏或体能数值无法确认。名单未变化时，事件等待仍返回已出场记录。

发生强制伤退时，FM27 可能把后面的球员往前显示一行。在场内战术面板核对 `injuredPlayers` 中 `mustSubOff=true` 的球员，缺员时用 `source=tactics-table` 的 `slotIndex` 和伤员 ID。换人返回 `PendingInGame` 后先读 `get_match_day_flow`。若战术面板仍打开，核对草稿后调用 `control_match_flow(action="close_panel", confirm_changes=true)`，不要先恢复播放。遇到伤员弹窗，按编号和标题处理，再核对原提案、实时阵容、待生效名单和剩余次数。结果不明时禁止重发。助教站仅在[工单回执](../integrations/career-archive/README.md#工单回执)所列证据齐全时免除该次自动补报。

## 2.3.16 的个人临场微调

`propose_match_tweak(scope="player")` 继续使用实时阵容同一行的 `slot_index`（0–10）和 `player_id`。在 `get_live_match_state` 或 `wait_for_match_event` 的 `activePlayerTweaks`、`pendingPlayerTweaks` 中，`targetPlayerIndex` 保留游戏的原始比赛名单编号。替补第 2 席的球员可以从名单编号 12 换到场上槽位 9。按 `targetPlayerId` 和 `tweakId` 核对该球员，禁止把名单编号直接填入场上槽位。

检查 `Apply`、`Remove` 和 `Active`，比赛恢复后再核对同一名球员。目标缺失或身份不唯一时保留未核实状态。批量提案查看每个 `steps` 的 `submittedToGame` 和状态，遇到 `Unverified` 停止新写入，按原提案编号查回执。后续未执行的项目不能算作已提交。

## 2.3.15 的战术向导

用 `get_tactics(section="overview")` 核实空槽和当前战术。`propose_setup_wizard(target="tactics")` 的 `style` 使用向导预设，如「快速防反」。心态「积极进取」用 `propose_tactic_change(operation="set_mentality")` 单独调整。`ip_formation` 和 `oop_formation` 分别取对应阶段的完整名称。有球可选的阵型在无球阶段可能没有同名选项。

向已有战术的存档添加战术时，若选项稳定可读且所需选项不可用，助教尝试取消自己打开的向导。阵型阶段还要读到「所有」列表。游戏确认退出向导，同档同日三个槽位、激活战术及两阶段阵型均未变化，才将该拒绝记为 `Rejected`，`submittedToGame=false`。前面步骤的选择只在向导草稿中。核对 `steps` 的原因、可选项和前后回读，再用 `get_tactics` 检查。若仍有授权，可以按可选项提出不同方案。成功后核实实际槽位和两个阵型，游戏显示的名称可能不同。

`Processing` 先按原编号查 `check_proposal`。选项未加载、取消无法核实、部分执行或结果未知仍按故障流程处理。勿根据摘要、后续一次成功或已保存的事实重试原操作。

## 2.3.13 的职员隐藏属性

先用职员搜索取得同一行的正编号和完整姓名，再传 `get_ige(mode="hidden_profile",target_type="staff",target_id=职员编号,target_name=全名)`。允许导航时按全名重新定位，按编号排除同名者。未给编号且全名匹配多名职员时终止。指定 `open_panel=false` 只检查现有面板。成功时核对 `data.targetId`、`targetTitle`、`activeTabs` 和 `fields`。

失败时检查 `ok=false`、`code`、`error` 和 `nextAction`。`ige_unavailable` 表示编辑器不可用。其余情况包括目标未打开 `ige_target_not_open`、身份未核实 `ige_target_unverified`、标签不可用 `ige_hidden_tab_unavailable`、缺少有效字段 `ige_hidden_fields_empty`。面板状态仍可用 `mode="panel"` 查询。旧版可能在 `ok=true` 的结果内返回说明和空字段，不能推断能力值或用编辑操作测试。

## 2.3.12 的收件箱

`navigate_to_screen(screen="inbox")` 以 `pageReady` 表示消息面板就绪。用 `get_inbox(mode="message",message_id=原编号,allow_navigation=true)` 核对主题、正文及可用动作。编号不在已加载的当前列表或点击前选中邮件变化时，`respond_inbox_message` 会返回 `Stale` 和 `submitted=false`。先核实原处理结果，避免换请求号重试。

转会和租借按最新报价的来源选择入口。活动列表的 `ta:p…:r…` 是当次行位置。回复前核对完整球员名、俱乐部、报价与竞争报价。不要用另一封邮件的编号代替报价编号。对同人多份报价须逐一核实。

## 2.3.11 的转会合同

俱乐部接受报价后，先用 `get_transfers_and_contracts(section="contract_negotiation",allow_navigation=false)` 查看当前会谈。尚未开始时，核对原邮件的消息编号、主题和「开始合同协商」动作。进入谈判后留在当前面板，避免导航到转会或收件箱。按当前报告核对 `playerId` 和 `playerName`。编号缺失或与目标冲突时停止写入。

`set_promises` 的 `playing_time` 按完整选项匹配，忽略末尾的「(推荐)」或「(Recommended)」。只在选项回读一致后确认。回读同一人的 `Terms` 或 `ReadyToFinalize` 表示可以审阅条款，尚未提交合同。结果不明时先查原提案、当前会谈和弹窗，不自动重试。

## 2.3.10 的人员编号

`search_database(entity="staff")` 等待职员编号绑定。结果的 `totalMatches` 仅统计有正编号的行。未解析的姓名见 `unresolvedNames`，用全名且不加岗位筛选复查，核对人员和岗位。俱乐部为空、工资为「无」都不能单独证明自由身。职员概览中未取得编号的行保留空值。

`get_squad` 在人员编号不完整时标记 `squadTruncated` 并单列 `unresolvedNames`。不要从不完整名单推断人员离队。球员、职员、换人双方和批量训练中的人员编号必须是正整数。槽位、位置序号、下拉选项仍按各自的取值范围处理。

`get_player_detail` 同时传入 `query`、`player_id` 或 `player_name` 时，各项需指向同一人。数字查询也必须为正整数。

续约需要可验证的本人编号或唯一全名。提供两者时必须一致。查询当前会谈时使用完整姓名或已核实编号，勿用姓氏或片段。球员报告缺失或不匹配时不得沿用上一份合同的编号和提交状态。职员报告须与会谈中本人姓名吻合，其他发言人可能只是预算顾问。

## 2.3.9 的提案回执与个人训练

全自动和手动确认都可能返回 `Processing`。一秒的等待从执行开始计算，前面的排队、预览和确认校验仍需时间。用原 `proposal_id` 或同一请求范围的 `request_id` 调用 `check_proposal(timeout_seconds=25)`，先核对分支、目标和每一步结果。等待超时不能证明提交失败，禁止直接重发。

个人训练按游戏中完整的选项名称匹配。球员身份唯一、列表完整可读且选项缺失或禁用时，单步设置会返回 `Rejected` 和 `submittedToGame=false`。诊断最多列 64 项，`ok` 可选，`dis` 禁用。未能确认球员或选项时仍报读取失败。批量变更按逐步回执核实已生效的部分。

## 2.3.8 的中文结果

读取工具返回的 `content[0].text` 时，按 JSON 解析一次即可得到与 `structuredContent` 相同的数据。中文可直接显示，控制字符、引号和 HTML 敏感字符仍按 JSON 编码。不要额外替换反斜杠或对文本做二次反转义。结构化结果、回执存储和请求身份校验不变。

## 2.3.7 的转会与租借报价

- 在同一搜索页核对球员 ID、姓名和俱乐部，检查预算和在途报价。`propose_transfer_action(section="bid")` 按原生报价界面可用的唯一开价按钮提交。`get_active_conversation` 在该页面可能暂时显示 `TransferOffer`。不要使用普通谈话操作代为报价。
- 发送后先查原提案。`submittedToGame=true` 且 `Applied` 表示游戏确认已送出。等待退出会谈后用 `get_transfers_and_contracts(section="offers", allow_navigation=true)` 核对本人、方向、金额和 `OfferMade`，再查回信。被动读取的 `ui-offer-*` 只涵盖当前可见部分，可能把「转会」当作名称，不足以据此重报或撤回。
- 发送前被拒时核实 `submittedToGame`、原生费用、按钮状态和页面可见提示。必要时在离开页面前用 `get_screen_snapshot` 核对。工具无法确认具体限制时按故障规则处理。杯赛报名、临时窗口、主转会窗与到队时间分别记录。主窗日期应来自当前赛季规则或完整通知。

## 2.3.6 的续接与停手

- 自动续接把派发请求末尾的 32 位小写十六进制字符传给 `set_autonomy_policy(request_scope=...)`。回执和 `get_status` 返回 `requestScope`。本轮 `request_id` 用不重复的 1 至 63 位短号。服务端以 `范围.短号` 持久化，`check_proposal` 兼容本轮短号。重连要恢复同一范围，跨轮查回执使用原来的完整 `requestId`。不传范围即恢复全局编号。`RequestIdConflict` 不提交，原回执仍有效。操作结果不明时勿用新编号再试。
- `kick_off` 只用于 `KickOffReady`。`MatchHandover` 时没有提交，先观察 `get_match_day_flow`。`PendingInGame` 时核对现场。金额确认面板弹出后，`get_active_conversation` 的新键包含确认选项与金额。核对授权后才可用新键回复。金额不明确或控件不唯一不允许确认。
- 游戏机维护者可在 `%LOCALAPPDATA%\FM27AiAssistant\issues\STATUS.json` 写入 `{"pauseOnFault":["完整的 saveBranchKey"],"resolved":["已复验的工单编号"],"archived":[]}`。先备份，使用临时文件原子替换。未设置时不自动拦截本地写入。启用后，活跃故障阻止新的游戏操作，保留回执查询、继续报送、显式暂停与普通原档保存。已提交的动作不撤销。非故障需求不触发暂停。通过 `get_status.blockingIssueId` 检查。修复并复验后由维护者把对应编号加入 `resolved`，并移除项目活跃清单中的对应条目。原始 `INDEX.jsonl` 及工单文件始终保留。历史重试返回原号和 `active=false`，新复发使用新 `issue_key`。
- 助教站对照本轮真实调用和工具回执，发现故障后关闭派发并显示编号。收尾核实正式存档后才能留待恢复。缺少存档证据会阻止自动续接。新回合开始前也会检查实机故障。若只有回执待核实，先查原工单或项目再决定是否恢复。

## 连接与恢复

首次连接和重连后在同一 MCP 会话中依次读取 `get_status` 和 `get_game_flow_state`，核对存档分支、日期和俱乐部，再按玩家授权设置策略并回读。HTTP 客户端需保留初始化返回的会话 ID。每次工具调用都重新初始化的客户端无法沿用上一步的授权。

Hermes 1.0.3 在 `mcp_servers.fm27` 下与 `url` 同级设置 `protocol: handshake`，空闲时重载该配置。自动协商可能走无状态的 `server/discover`，即使列出所有工具，下一次请求也拿不到上一步的授权。验证时先等 `set_autonomy_policy` 成功，再单独调用 `get_status`，逐项比对 `policyRevision`、`requestScope`、策略和赛前备份。若刚设置后又读到版本 0 和空范围，先排查连接。不要通过保存来试探权限，也不要让其他客户端共享授权。

`assisted` 支持查询、生成预览和玩家明确确认。直接操作需要 `supervised` 或 `full_auto`。后者还会自动确认提案，首次启用时如无明确配置会开启赛前备份。同一会话可显式关闭赛前备份，后续省略参数时保留设置。自治策略控制工具行为，网络访问权限仍由游戏机单独管理。

对于声明了 `request_id` 的写入，给每次决策分配唯一请求号并在发起前记下。遇到连接中断先查原请求。若回执为 `PendingInGame` 或 `Unverified`，结合原存档和游戏状态核对结果。`UnknownOutcome` 表示无法确定原操作结果，禁止盲目重发。服务重启后可查已持久化的回执，无法恢复全部内存中的执行上下文。

## 比赛

| 工具 | 使用与核对 |
| --- | --- |
| `wait_for_match_event` | 传 1–45 秒等待事件，0 秒读历史。默认看最近记录，按顺序追赶用 `history_mode="incremental"`。下一页传 `since_seq=cursorSeq`。检查 `hasMore`、`gap`、`cursorReset`、`stateEpoch` 和比赛身份。历史缓冲最多 200 条。长等待可传 `lineup_key` 复用未变化的阵容。 |
| `get_live_match_state` | 比赛观察可以在另一个客户端长等待期间读取。核对球员 ID、槽位、当前与待生效调整。 |
| `get_match_day_flow` | 保留独立阶段查询。以 `readiness`、可用动作和弹窗判断下一步。原生 Continue 文本可能滞后。 |
| `control_match_flow` | 投递、移出伤员和提交整队可分别判断。查 `submitted`、`changedSlot`、`teamSubmitted` 和 `nextAction`。重置微调后核对实际状态。 |
| `propose_match_substitution` | 核对出场球员、下场球员和原槽。待生效时等比赛中断，再查原提案与阵容。 |
| `propose_match_tweak` | 个人微调同时传 `scope="player"`、`slot_index` 和 `player_id`。省略作用范围却传入个人参数会被拒绝。 |
| `get_opponent_intel` | 无对手时可返回 `NotReady`。后台读取按需禁止打开报告。 |
| `get_schedule_and_standings` | 仅需赛程时传 `include_last_match=false`，国内联赛用 `include_league_table`。2.3.3 起启用 `include_competition_tables` 可从 `competitionTables` 读取本队其他赛事当前阶段的完整排名，无榜或比赛进行中返回空数组。 |

## 日常推进

| 工具 | 使用与核对 |
| --- | --- |
| `advance_game` | `until_date` 要求有效的 `YYYY-MM-DD` 日期。依据实际经过天数判断上限。单次继续可能跨日，核对 `daysElapsed`、`targetReached` 和 `stopReason`。 |
| `respond_conversation` | `reply` 必须传当前选项的 `option_index`。同时传最新的 `expected_conversation_key`，避免答错题。“结束聊天”若为可用回复，按该项 `index` 调用 `reply`。只有 `canEndTalk=true` 才使用 `end_talk`。若上一题生效后对话仍开且选项为空，先单独重读 `get_active_conversation`。已关闭就核实流程，同一对话仍可结束且无选项才结束一次。遇到明确未提交的 `No active conversation in FM27.` 禁止重发，按[工单回执](../integrations/career-archive/README.md#工单回执)核实流程和必回列表。 |
| `get_active_conversation` | 读取题目、可选答复和 `conversationKey`。回复已返回下一题且状态未变时可以复用。 |
| `respond_dialog` | 只按唯一按钮或可确定的动作响应。建议传 `expected_dialog_key`，过期后重新读取。 |
| `get_inbox` | 根据需要读取列表、正文或提醒。读取正文可能选中邮件，后台传 `allow_navigation=false`。 |
| `respond_inbox_message` | 单封操作传消息与动作 ID，可附预期主题。全部标为已读不能和单封参数混用。 |
| `manage_save_game` | 列表实时读取。加载和另存须提供名称，参数错误会在登记请求前拒绝。 |
| `get_game_flow_state` | 状态版本覆盖活动弹窗正文和按钮变化。核对 `stateRev` 与 `stateEpoch`。 |
| `wait_for_state_change` | `after_rev` 与 `state_epoch` 成对传入。可指定 `expected_save_branch`，区分等待结束与切档。 |

## 策略、提案与编辑器

| 工具 | 使用与核对 |
| --- | --- |
| `set_autonomy_policy` | 按当前 MCP 会话设置权限和赛前备份偏好。 |
| `get_status` | 快速核对存档、权限、策略版本以及繁忙工具。 |
| `check_proposal` | 用提案编号或请求号二选一。0 秒不等后台执行，仍可能进行游戏回读。1–40 秒可等待进度和复查。 |
| `confirm_proposal` | 使用原提案编号与预览版本。复核预览和存档。有序排队时，前一项未成功会停止后续执行。 |
| `cancel_proposal` | 只能取消未提交的操作。带请求号的取消回执可在重启后查询。 |
| `propose_batch` | 最多 30 项，拒绝批次嵌套及混合赛内外修改。核对 `firstFailedStep` 和逐项回读，已经执行的步骤不会自动回滚。 |
| `get_ige` | 默认可能打开编辑器。检查当前页面可传 `open_panel=false` 和 `allow_navigation=false`。 |
| `propose_ige` | 精确匹配字段并检查实际结果。无法核实的修改保留未验证状态。无法确认目标俱乐部的直接转会交由原生编辑器处理。 |

## 名单、战术与训练

| 工具 | 使用与核对 |
| --- | --- |
| `get_squad` | 按球员 ID 去重，分页核对 `rosterKey`。检查 `squadSourceCount` 和 `squadTruncated`。 |
| `get_player_detail` | 查 `source`、`profileOpened` 和返回的 ID。优先使用编号区分同名球员。支持被动读取。 |
| `get_tactics` | 查询概览或指令。球队及个人指令均按 `phase` 筛选。 |
| `propose_tactic_change` | 自 2.3.5 起，`set_starter` 必须同时传同一条 `get_squad` 的 `player_name` 与 `player_id`，包括批量排阵。单席选人支持 0–25，以本场席位为准。职责和个人指令限 0–10。批量修改逐项校验。 |
| `propose_setup_wizard` | 有球与无球阵型分别传入，选择以各自向导可用选项为准。定位球预览可能进入设置页面，查看 `previewNavigation` 或拒绝原因。 |
| `get_set_pieces_and_roles` | 分项读取定位球、主罚、点球和队长。按 `pageReady` 和下一步提示处理。 |
| `propose_set_pieces_and_roles` | 先打开 `set_pieces` 或 `set_piece_takers` 并核对类型。`set_aim` 用 `aimChoices` 原文。排序核对原人选及目标顺序，`Processing` 查原提案。 |
| `get_training` | 个人计划保留原有字段并附两阶段职责、人数和截断提示。读取习惯时支持禁止开菜单。 |
| `propose_training_change` | 校验日期、周风格和个人目标。单人编号与多人列表二选一。 |

## 人事、合同与俱乐部

| 工具 | 使用与核对 |
| --- | --- |
| `move_player_squad` | 核对目标梯队或可参赛标记。结果无法从游戏确认时先复查。 |
| `get_registration_and_numbers` | 后台查询禁止切页和自动滚动，缺少可见名单时检查页面状态。 |
| `propose_registration_and_numbers` | 报名可带 `expected_competition`，用逗号分隔不同的正整数 ID。区分草稿、确认动作与最终名单。 |
| `search_database` | 职员查询使用姓名、岗位和数量，拒绝误传的球员筛选项。支持被动查询。 |
| `manage_shortlist_and_scouting` | 名单读回可见球员身份。区分请求球探、已知评分和实际收到的报告。 |
| `get_transfers_and_contracts` | 后台读取报价时传 `allow_navigation=false`。页面未就绪时避免用空结果覆盖记录。 |
| `propose_transfer_action` | 预览前拒绝未支持的工资分摊和附加条款。解约核对原对象。 |
| `propose_contract_offer` | 区分接洽与正式报价。按阶段验证姓名、ID、薪资与年限。2.3.4 起，职员的 `submit_offer`、`finalize` 和 `walk_away` 使用 `staff_id` 与 `staff_name`，前两项另传 `role`。先读 `contract_negotiation`，签约确认先查必须回复的邮件。入职后查 `finances_and_staff`，按 `staffIds` 同下标核对岗位。2.3.4 取消前 40 人限制，`staffSourceCount` 为来源行数，`staffComplete=false` 时不能依据缺行判定未签约。 |
| `get_club_management` | 允许被动读取董事会、职责和求职信息。资料缺失时稍后复查。 |
| `propose_club_management` | 处理董事会请求前匹配目标弹窗。职员 `hire` 和 `renew` 尽量传 `staff_id`，`Applied` 只确认进入本人会谈。`check_proposal` 复查原提案，不会重新接洽。 |

## 界面和记录

| 工具 | 使用与核对 |
| --- | --- |
| `navigate_to_screen` | 保留显式导航。分别检查 `navigated` 和 `pageReady`。 |
| `get_screen_snapshot` | 文字和控件读取。整行模式默认 25 行，其他模式默认 100 项。核对 `tableKey` 和 `viewportKey`。 |
| `scroll_screen_table` | 先读对应表格，传表号与表键。页面或表头变化时重新读取。 |
| `story_moment` | 记录与查询文字故事。导出分镜会写入文件。 |
| `report_issue` | 每个新故障单独提交，游戏提案执行中也可上报。`expected_save_branch` 可防跨档，`issue_key` 用于同一分支重试去重。检查 `ok=true` 与 `issueId`。 |
| `get_diagnostics_bundle` | 按分支筛选最近审计，只读有限长度的日志尾部。需要时另开界面探针。 |
