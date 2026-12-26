# Changelog

All notable changes to **FM27 AI Assistant** are documented in this file.
Versioning follows [Semantic Versioning](https://semver.org/): `MAJOR.MINOR.PATCH` (Git tags `vX.Y.Z`, synchronized with `<Version>` in `Directory.Build.props` and `Plugin.Version`).

## [2.3.30] - 2026-12-26

- 修复只读球探报告同时传编号和姓名时丢失姓名的问题。找不到可核实的候选时返回未提交的 `Rejected` 并提示恢复原招募页。读取真实建议，区分已有评级与待考察提示。派遣和名单操作保留原有核验。

## [2.3.29] - 2026-12-26

- 修复批量回复转会报价后行号失效、执行部分步骤才停止的问题。提案校验和预览均在执行前拦截含多笔报价回复的批次，并提示逐笔刷新核对。

## [2.3.28] - 2026-12-26

- 修复将本队球员挂牌、推荐等操作传给买入报价入口时丢弃操作名、误开买入报价表的问题。单笔和批量提案在访问游戏前检查操作与分区，冲突时拒绝并提示正确分区。
- 本队挂牌、撤牌、挂牌外租和推荐可同时传入姓名。游戏在打开菜单前按编号复核姓名，防止对错误对象操作。

## [2.3.27] - 2026-12-25

- 修复强制伤退后战术表以首字母缩写球员名、伤员未出现在换人列表的问题。缩写须唯一匹配全队名单，且有同一球员编号的强制离场事件。
- 保护被压缩到伤员行的队友。原生战术表确认补位草稿后，核对恢复到原位置的其余十人及待上场者，再标明换下者。

## [2.3.26] - 2026-12-25

- 修复暂停中第二批换人因阵容短暂缺行或待上场球员暂时离开替补名单而丢失换下者的问题。只在原生菜单提交后保存本次换人依据，逐个比对未变动的球员与同批每一对换人。
- 补充批量换人中断后的核对步骤。仍需实机回读实际出场，无法确认的换人继续报障。

## [2.3.25] - 2026-12-25

- 修正连续换人时比赛底栏临时重排导致换下球员误认的问题。按上一批待生效的换人和其余球员的编号核对原位置，保留底栏当前行号。
- 前一批换人行暂时隐藏时，将能核实仍待出场的球员从可选替补中排除。待生效不计入已出场人数。

## [2.3.24] - 2026-12-21

- 球员谈判面板与条款回执列出当前可选年限。对同一草稿两次读到完整一致的年限且确无所选项时，在改薪前返回 `Rejected`，保留原报价。
- 修正报价未发送却提示已提交的汇总。不能核实身份或条款时仍停止并要求核对。

## [2.3.23] - 2026-12-21

- 修复替补席中间留空时个人微调误认相邻球员、批量提案提前中断的问题。按入选顺序核对比赛名单编号与永久球员 ID，保留原始排阵槽位。
- 首发不全、编号重复或有姓名却缺少 ID 时停止核验，避免误判已生效或重复提交。

## [2.3.22] - 2026-12-21

- 按转会活动中同一张球员卡的上下两行区分姓名和副标题。工作证阶段显示为 `WorkPermit`，费用字段保留金额与工资比例。
- 回复 `ta:p…:r…` 时比对当前序号、完整姓名与实际选中项。姓名缺失、错行或选中项变化时停止操作，先刷新报价。

## [2.3.21] - 2026-12-21

- 核对球员编号和菜单项。挂牌、撤牌、挂牌外租和向俱乐部推荐遇到明确置灰时，返回 `Rejected` 和菜单证据。保留菜单缺失和调用失败的故障记录。
- 转会活动按行读取俱乐部，过滤分成条款和占位符。可接受、拖延或谈判的来价保留回应动作，避免把拒绝解释成撤回。

## [2.3.20] - 2026-12-21

- 战术向导的 `quick_pick` 默认值改为 `false`。已有首发或替补时，显式要求快速挑选会在操作前被拒绝。防止休赛期快速挑选清空整份名单。
- 新建或取消战术时核对原战术、首发和替补。名单为空仍按实际战术槽判断是否可新建。最终创建结果不明时停止，避免重复确认。
- 后续查询缺少专用回读时保留原始未核实回执。单独补齐首发不能抵消未核实的替补缺失。

## [2.3.19] - 2026-12-21

- 修复球员续约按推荐周薪及年限提交时误报草稿无法核实的问题。只核对当前合同的工资和到期日控件，相同值不重复编辑。年限缺失或有歧义时，先停止操作。经纪人回应后重新核对条款，避免将还价误报成接受。
- 查不到最近一份报价时，明确提示核对历史提交回执和收件箱，以免重复报价。

## [2.3.18] - 2026-12-21

- 修复连续谈判时游戏复用合同面板，导致 `playerId` 缺失、无法确认承诺的问题。按当前存档和合同按钮指向的球员分别读取编号及姓名，核对报告全名后才允许操作。

## [2.3.17] - 2026-12-21

- 修复替补被换下后重新出现在换人候选名单的问题。单笔和批量换人都会在提交前检查本场出场记录和待生效名单。比赛状态与事件等待回执增加 `usedSubstituteIds`。

## [2.3.16] - 2026-12-20

- 修复替补上场后个人临场微调回读错误导致同类批量操作提前停止的问题。按比赛名单编号匹配永久球员 ID，提交前、待生效、已生效及取消时均核对目标。保留原始 `targetPlayerIndex`，可确认时返回 `targetPlayerId`。

## [2.3.15] - 2026-12-20

- 在空槽建战术时，若向导没有指定选项，先核实可选列表、向导取消结果和原战术。确认未创建才返回 `Rejected` 和该阶段的实际选项。无法核实时保留故障回执。
- 助教站在请求退出及确认弹窗前检查分支故障暂停状态，避免打开网页无法确认的退出弹窗。

## [2.3.14] - 2026-12-19

- 助教站区分未适配构建、等待 Denuvo 激活、尚未发出读档请求和已发出但无法核实。暂停续接时，重新打开页面仍可检查启动阻塞。
- 增加 Steam 构建 `27314995` 的兼容性校验。启动前仍逐项核对游戏程序、GameAssembly 和元数据的 SHA-256。

## [2.3.13] - 2026-12-14

- 职员隐藏属性读取按完整姓名重新搜索，核对职员编号、存档和已绑定的记录。从搜索进入报告页时，交叉核对编辑器、当前资料页和搜索记录，区分同名职员。等待编辑器确认身份并加载隐藏属性，读取结束时再次核实目标。被动查询不导航。
- 打不开目标、身份不符、标签未就绪或字段为空时明确返回 `ok=false` 和原因，避免把空字段当成成功。保留普通面板查询的启用状态和现有 IGE 写入权限。
- 生涯管理、阵容规划和战术执教可用存档位置熟练度试排两套名单，评估替补覆盖、离队、提拔和训练安排。

## [2.3.12] - 2026-12-14

- 收件箱区分门户标签和已加载的消息面板，兼容带未读数的中英文标签。首次定位失败后分段查找消息行。
- 回复前再次核对原邮件主题及完整动作，避免误点包含同样文字的其他回复。当前列表已加载但缺少原编号时，返回 `Stale` 和未提交状态，提醒先刷新。无法确认面板或读取异常时保留故障信号。

## [2.3.11] - 2026-12-14

- 从原邮件打开的转会合同、续约和自由身谈判均从当前会谈读取球员编号，核对报告全名。编号缺失、同名不同人或面板已关闭时阻止误操作。
- 上场时间按完整选项核对，允许中英文推荐标记。确认前检查当前选择，确认后核对同一球员的谈判阶段。
- 合同面板已关闭时，提示从原转会邮件核查入口，避免重复开价或误走续约。

## [2.3.10] - 2026-12-14

- 职员搜索等待编号加载，缺编号的姓名单独列出。可见球探和职员表格只认该行本人的编号，保留不同编号的同名候选人。
- 球员资料和隐藏资料查询核对全部身份条件。阵容与比赛中缺少编号的位置保留空值。
- 职员会谈按报告匹配发言人，避免预算顾问覆盖本人。球员会谈按完整姓名和正编号核实，报告不匹配、缺失或切换存档时不继承旧编号和报价状态。
- 球员名单缺少编号会标记不完整。职员、球员、换人双方及批量训练等参数在提案或提交前校验正整数，保留从 0 开始的槽位和选项。

## [2.3.9] - 2026-12-14

- 全自动和手动确认的提案均在执行约一秒后返回进度或最终结果，保留逐步回读。排队和预览时间另计。
- 个人专项、有球和无球角色会区分选项不可用和读取故障。下拉诊断最多显示 64 项。强度变更已提交时不再重复发送。
- 助教站按原请求核实超时提案的最终结果，分别保留同类操作中不同球员的故障，延长赛程采集的等待时间。

## [2.3.8] - 2026-12-14

- MCP 文本结果减少中文转义，保留结构化结果和原有回执。
- Hermes 可选插件仅在助教站自动派发的回合精简工具定义。手动聊天仍使用原工具清单。

## [2.3.7] - 2026-12-14

- 转会和租借报价直接核对原生开价按钮。球员承诺的金额确认不再覆盖报价。找不到可用操作时记录可见提示和按钮状态。
- Hermes 分别核实主转会窗、临时短窗、球员到队与赛事报名，持续跟进尚未补齐的位置。

## [2.3.6] - 2026-12-13

- 开球读取交接阶段。收件箱等待完整邮件面板和按钮，全部已读以未读数归零为准。
- 球员谈话中的金额确认有独立的选项和回执。原生角色菜单明确不支持时回 `Rejected` 并列出选项。
- `set_autonomy_policy` 支持 `request_scope`。`report_issue` 区分活跃和历史回执。按分支启用故障停手，助教站核实主动上报和补报后暂停并同步清单。
- 球员搜索支持中英文分组位置和分页，阵容规划增加引援跟进与复查日期检查。

## [2.3.5] - 2026-12-13

- Hermes 发现独立故障时立即上报并核对编号。`report_issue` 支持执行中提交、按分支检查和按 `issue_key` 去重。助教站在交班前核对本轮工具回执并补报可识别的遗漏。
- `set_starter` 新增必填 `player_name`，与 `player_id` 对照核验，批量排阵同样适用。
- 按原生定位球类型读取和校验落点，主罚人移动绑定人选并回读顺序。耗时提案先返回编号。
- 处理球队会议邀请，核实对话启动。已回应的发布会隐藏残留委派按钮，保留待办邀请。

## [2.3.4] - 2026-12-13

- 修复职员接洽固定返回 `Unverified` 的问题。首次操作与 `check_proposal` 都核对目标会谈，遇到弹窗返回待处理状态，保留拒绝原因。
- `get_transfers_and_contracts` 返回职员身份、岗位和议价阶段。`propose_contract_offer` 支持按职员身份分步议价、确认报价和退出。提交报价后仍需核实最终任职。
- 修复职员表只返回前 40 人导致漏报新职员的问题。新增名单来源行数和完整性标记，提示从收件箱核对职员签约。

## [2.3.3] - 2026-12-13

- 赛程工具新增可选参数 `include_competition_tables`，从本队赛程读取欧冠等赛事当前阶段的原生全榜。默认关闭，保持 50 个工具入口。
- 生涯档案按存档分支、球队、赛季和赛事保留完整排名，显示本队名次、积分、全榜和采集日期。纯淘汰赛保留赛程与赛果。

## [2.3.2] - 2026-12-12

- 编辑器识别整数输入框、原生标签、勾选按钮及嵌套页签。增加编辑对象、当前页、数值范围与滚动读取。职员隐藏档案使用官方职员面板。
- 修正财政、设施、球员能力、不可解雇等操作的字段匹配。多字段请求先核对输入。回执保留游戏实际金额，修改后清理隐藏档案缓存。球员转队先选俱乐部，再核对条款，两次确认使用各自的弹窗标识。
- 助教站每轮按原聊天的版本与执行代数申请空白上下文。保留已验证存档、队列编号、历史和玩家指令。普通聊天不会停止续接。
- 启动时遇到 Steam 清单临时共享锁会短暂重试，仍需通过构建号和文件指纹检查。

## [2.3.1] - 2026-12-12

- 职位中心按列读取工作状态与财政，跨页合并空缺并保留原表索引。区分空缺、已申请和现任主帅。未读全时返回提示。
- 按日期推进时在游戏结算过程中请求停下，目标日与最大天数取先到者。以实际回读判断是否到达，错过目标时报告实际日期。
- 私人助教站新增 PostgreSQL 续接队列和网页控制，安装说明见 [生涯档案](integrations/career-archive/README.md#自动续接)。

## [2.3.0] - 2026-12-12

- 保留 [50 个 MCP 入口](docs/MCP-2.3.0.md)。按连接隔离自治策略，默认辅助模式禁止直接写入。重连后核对分支并按授权重新设置策略。明确设置过的赛前备份开关在同一连接内保留。
- 提交前验证分支参数与批次子项。校验日期、对话选项、弹窗、个人微调范围、报名、训练、合同、转会和编辑器操作。无法核实目的地的编辑器转会需在游戏内完成。
- 统一等待与即时回读，保存取消、过期和完成结果，返回批次失败位置。只有游戏确认的结果才作为相应字段已生效的证据。
- 独立读取比赛历史与实况，支持增量分页、缺口提示和阵容复用。减少比赛、赛程、战术、训练的快照开销。名单按 ID 去重，返回截断提示和两阶段训练职责。
- 9 个查询增加被动读取开关。生涯采集器避免切页，拒收截断名单。表格按页面与列校验滚动，诊断限制日志读取量，文字工单和生涯记录独立处理。

## [2.2.31] - 2026-12-12

- 赛前按球员 ID 核对首发、替补和伤停名单。阵容选择页提交时，若能核对受伤替补的槽号和球员 ID，只移出该人，核对其他人并停下供复查。无法确认时提示原槽号及单席替换方法。单按钮的无法出场提示不再报告提交成功。
- 选人操作 `set_starter` 可指定替补槽 11–25，以本场可用席位为准。队内有伤停或无资格球员时阻止 `quick_pick_lineup` 重排整队。

## [2.2.30] - 2026-12-12

- 比赛日切换战术时核对原生选中槽。赛中优先读取本场战术，区分待生效与已生效，避免赛前战术覆盖比赛读数。
- 赛中阵容条可识别球衣号码前后的数字标记。遇到无法解析的首发行时，保留后续球员的槽位。底栏缺少换人菜单时，尝试在比赛战术表核对双方姓名并暂存换人，仍需确认战术改变。
- 对手指令的「清除」等下拉操作不再作为球员对话选项阻塞推进。

## [2.2.29] - 2026-12-12

- 青年队和预备队名单按编号去重，支持分页与名单版本核对。增加潜力评价、性格、合同、租借、体况和球员详情读取。可用技能查看个人培养计划并复查成效。
- 私人档案新增青训中心。Hermes 可以读取同源的培养证据和复查结果，决策时同时核对玩家目标、董事会要求、聘任条款与分项评价。

## [2.2.28] - 2026-12-11

- 原生界面表格支持按整行读取、跨列筛选和滚动。游戏截图已停用，高光和报障使用文字记录。

## [2.2.27] - 2026-12-11

- 球员合同无固定到期日时显示游戏说明。解约按球员身份和经理菜单执行；游戏已安排未来转会、无法解约或挂牌时，回执说明原因。

## [2.2.26] - 2026-12-11

- 职员姓名检索读取游戏搜索结果；雇佣按职员 ID 打开档案，零匹配时保留招募页状态。

## [2.2.25] - 2026-12-10

- 比赛中替补登场后又被迫伤退的球员，按当前战术行和实况位置识别空缺，允许用剩余名额补位。

## [2.2.24] - 2026-12-10

- 比赛中可打开原生战术面板，按场上球员、位置和阶段提交职责调整。

## [2.2.23] - 2026-12-10

- 战术职责按原生有球和无球上下文分别解析名称与数字 ID。换职责后必须从目标球员的相应阶段读回目标角色编码才能确认生效。

## [2.2.22] - 2026-12-10

- 场内战术表未显示伤病文字时，按比赛解说中的强制离场事件、球员 ID 和仍在战术表的首发行识别必须换下的球员。轻伤队友可留场。

## [2.2.21] - 2026-12-10

- 在 `get_club_management` 新增 `confidence` 分区，直接读取当前执教球队的董事会评价、帅位状态及球迷反馈。Orange Pi 在非比赛时归档，网页可按任期和赛季查看。

## [2.2.20] - 2026-12-10

- 为 `get_schedule_and_standings` 增加可选的 `include_league_table`。Orange Pi 生涯网页按游戏日期记录全联赛排名、积分和进失球，旧快照显示已归档的本队名次。

## [2.2.19] - 2026-12-10

- 比赛实况条移除伤退球员后，从场内战术表核对伤员和原槽位。换人提案可以从该球员的原生菜单选入替补，并区分战术表待确认与实际登场（`d74334d18a`）。
- 兼容 Steam Build 27154886 调整后的 FM 菜单事件类型，恢复另存为及比赛偏好设置使用的菜单路径。
- 修复带未读数的收件箱入口，以及董事会、职位和对手页面的二级菜单导航。候选名单改用本页控件确认已打开。对手情报采集核对打开的报告页后再读取数据。

## [2.2.18] - 2026-12-10

- 在一线队和球员成长菜单中加载实际子页选项，再进入报名和个人训练页面。
- 兼容两个已验证 Steam 版本的战术翻译接口，修复比赛实况、等待比赛事件及战术指令读取时可能出现的缺少方法错误。
- 比赛中复用仍然有效的比赛控件，从 Unity 已挂载的面板读取弹窗，保留每秒四次的比赛事件检测。
- 减少阵容栏和对话检测的主线程扫描。按 Unity 面板结构版本复用控件树，每次读取最新文字、可见性和按钮状态。
- 流程查询共用一次绑定树遍历，多个 MCP 请求排队时给游戏保留渲染帧。

## [2.2.17] - 2026-12-09

- The match event watcher now checks the native match flag before reading match data and avoids page detection on its periodic tick. Kickoff handoff and match-exit notifications remain active. On-demand page detection checks visibility only for relevant controls.

## [2.2.16] - 2026-12-09

- Add the read-only MCP tool `get_screen_snapshot` for visible native text, control state and table cells with row and column identifiers. The FM27 skill uses it first for UI troubleshooting.
- Open the first-team captain selectors through the squad menu on FM27 27.2. Return per-player eligibility and the original option label, and use the same options for selection and readback (issue `a423472f4d`).
- Recognize the verified Steam build 27154886 (27.2.0.2531741) alongside build 26797085.

## [2.2.15] - 2026-12-09

### Fixed

- The tactic creator checks the requested formation against the options for the current phase and names that phase in its receipt. The in-possession and out-of-possession lists can differ (issue `e5bede6eb1`).
- Open the native Staff Database and Backroom Staff Adverts pages from Recruitment. Place an advert for the selected role and check FM27's response (issue `a370c97c7e`).
- Report squad membership independently of age. A move to the first team returns the observed membership when the player is already there. Moves use the target player's native menu (issue `75887f75f1`).

## [2.2.14] - 2026-12-09

### Fixed

- Read prepared tactic slots while FM27 populates their bindings after loading a save. Slot-switch validation now checks native occupancy and visible switch buttons, and reports unresolved slots separately from empty ones (issue `3381c50707`).

## [2.2.13] - 2026-12-09

### Fixed

- Switch between prepared tactics by reading each button's native slot number. The assistant waits for the buttons to appear and verifies the active slot after the switch (issue `3a5651f094`).

## [2.2.12] - 2026-12-09

### Fixed

- Resolve transfer listing, loan listing, and TransferRoom offers through the requested squad player's native menu. Listing changes select the matching status submenu and check the player's status flags. TransferRoom offers check the requested fee before sending (issue `d547085822`).

## [2.2.11] - 2026-12-09

### Fixed

- Resolve external recruitment candidates by verified ID or exact name in player details and IGE hidden profiles. Name-only lookups can use the native person search, and the standard player tool accepts `player_name` on its own (issue `5aa648aacd`).
- Keep an empty attribute read during native binding warmup out of the profile cache.

## [2.2.10] - 2026-12-08

### Fixed
- **Fixed `get_inbox(mode="message")` / `respond_inbox_message` failing with `"FM27 exposes no enabled response"` on valid `mustRespond=true` invitations (e.g. post-match press conference `789884`, issue `77b7848d93`)**:
  - Previously `ReadInboxMessageAsync` blindly re-clicked `NewsItemButton` on `poll == 0` even when FM27 already had the message selected with enabled `SpeakToAction` buttons (triggering `SetNewsActionDataOnPanelEventContext` teardown right before `ExecuteRespondInboxMessageAsync` tried to click the button on the next frame), AND gave up after `poll >= 5` (750ms) when FM27 had only rendered the short title/time header before asynchronously mounting the action buttons.
  - Added pure `InboxMessageReadRules` (`ShouldClickInboxRow`, `IsReadyToReturn`, `DecideAfterPoll`, `ShouldStopAfterAttempt`): skips re-clicking already-selected/ready rows, never returns a same-frame pre-teardown snapshot right after clicking a row, polls up to 20 × 150ms (3.0s) for `mustRespond` action buttons to mount, and allows attempt 1 (`NavigateAsync("inbox")`) if attempt 0 only saw a header-only `mustRespond` view.
  - Added a brief settle retry (up to 8 × 150ms) in `ExecuteRespondInboxMessageAsync` before rejecting with `"no enabled response"` so transient UI mount frames never cause false rejections.

## [2.2.9] - 2026-12-08

### Fixed
- **Eliminated ghost `MustRespondMessage (0)` blocker when FM27 retains stale `ContinueButtonMustRespondGrouping` outside `NeedAction` (issue `f88de386b4`)**:
  - FM27's `continue.ContinueButtonMustRespondGrouping` is only meaningful while `continue.State == "NeedAction"`, and can keep a stale value (e.g. `"1"`) after transitioning to `CanContinue`, `Messages`, or `NextUnreadMessage` even when `mustRespondCount == 0` and the native button literally shows `继续`. Previously `GameFlowRules.IsInboxMessageBlocker` matched `mustRespondGroup is "1" or "14"` unconditionally, and `NativeGameFlow` / `GameStateReader` / `NativeClubAndTransfers` checked grouping `"3"` / `"14"` without checking `NeedAction`, permanently blocking `advance_game` with `Stopped at blocker: Must-respond inbox item(s) pending (0).`.
  - Added `GameFlowRules.IsNeedActionState`, `IsTransferOfferBlocker`, and `IsSetPieceGroupingActive`, and gated `IsInboxMessageBlocker` so non-zero groupings only trigger when `continue.State == "NeedAction"` (while positive `mustRespondCount > 0` continues to block in any state).
  - Added `"NextUnreadMessage"` to `NativeGameFlow.PassableContinueStates` and message-continue recovery, preferred `Human.HumanPortalUnreadMessages` (`ReadHumanPortalUnreadCountOnMainThread`) for `GameFlowStateSnapshot.UnreadInboxCount` so Portal media news cards do not inflate `unreadInboxCount` or trigger needless inbox navigation on every `advance_game` press, and updated remaining v2.1 blocker tool hints in `NativeGameFlow.cs` (`get_inbox`, `get_transfers_and_contracts`).

## [2.2.8] - 2026-12-08

### Fixed
- **Transfer Activity (`get_transfers_and_contracts(section="offers")`) no longer misreports outgoing pending contract offers as `Incoming` / `MustRespond` rows named `"合同"` with `["reject"]` (issue `0adee5bbc9`)**:
  - Added `"合同"`, `"已提供合同"`, `"合同谈判"`, `"体检"`, `"Contract"`, `"Contract Offered"`, `"Medical"`, etc. to `TransferOfferRules.IsTransferActivityStatusSubtitle`, so left-column player card text walking always reads the actual player name (`本·戈德弗雷`, `布鲁诺·昂耶马齐`, `达乌达·古因多`) instead of stopping on the `"合同"` subtitle.
  - Introduced `TransferOfferRules.ClassifyTransferActivityRow` and `BuildTransferActivityNote`: outgoing signing offers (detected via `"出价"` header badge, outgoing status subtitles, free-transfer/contract markers, or only the red cancel/withdraw `×` button being enabled while `accept`/`negotiate` are disabled) are now accurately reported as `direction="Outgoing"`, `mustRespond=false`, `availableActions=["withdraw"]`, and `status="ContractOffered (awaiting player decision; ...)"` / `"OfferMade (awaiting reply; ...)"`, with explicit note guidance that these are normal asynchronous signings waiting on the player/selling club (advance days; do not call `withdraw` unless cancelling).
  - Added `"withdraw"` to the `propose_transfer_action(section="respond_offer")` / `propose_transfer_offer_response` operation enum and runtime mapping to `EventFmxTransferCentreResponseCancelReject`.
  - Updated `QueryTransferOffersAutoNavAsync` to poll up to 1.5s while FM27 mounts the Transfer Activity screen so first-call `get_transfers_and_contracts(section="offers")` works reliably from `Portal` / `Messages`.

## [2.2.7] - 2026-12-08

### Fixed
- **Pre-match `submit_team` now polls for modal dialogs (`阵容选择`) and `SquadNumbers` transitions instead of returning a premature `Applied (PreMatchLineup -> PreMatchLineup)` (issue `7e6d177849`)**:
  - Extended the post-click polling loop in `NativeMatchDayFlow.ExecuteControlMatchFlowAsync` to cover `action == "submit_team"` on `PreMatchLineup` (up to 6 × 400ms), and introduced `MatchKickoffRules.FormatSubmitTeamOutcome` to explicitly report opened modal dialogs (title + buttons + `respond_dialog`), `SquadNumbers` transitions (`get_registration_and_numbers(section="shirt_numbers")`), or `PendingInGame` when FM27 did not advance.
- **Eliminated `"清除"` (`Clear`) ghost `PlayerChat` blocker on `SquadNumbers` / `SquadRegistration` screens (issue `7e6d177849`)**:
  - Added `MatchKickoffRules.IsNonConversationContinueState` (`SquadNumbers`, `SquadRegistration`, `Registration`, `SquadSelection`, plus pre-match lineup states) and `MatchKickoffRules.IsNonConversationActionLabel` (`清除`, `清空`, `重置`, `自动选择`, `自动分配`, `Clear`, `Reset`, `Auto Select`, etc.) so `NativeInboxAndTalk` never misclassifies Squad Numbers toolbar buttons as an active `PlayerChat` conversation.
  - Updated `NativeGameFlow` blocker `SuggestedTool` hints for `SquadNumbers` (`get_registration_and_numbers`) and `TransferOffer` (`get_transfers_and_contracts`) to match the `v2.2` consolidated tool catalog.
- **Improved `shirt_numbers` availability reporting, multi-dropdown scanning, session selection, and `auto_assign`/`confirm` readback (issue `7e6d177849`)**:
  - Extended `ShirtNumberAvailability` with `MinOffered`, `MaxOffered`, `DisabledNumbers`, and `FormatAvailabilityHint()`, scanning up to 6 visible dropdowns so position-restricted numbers (e.g. `#1` GK-only when `#2..#49` are all taken) and offered ranges (`1..49`) are explicitly reported in `get_registration_and_numbers(section="shirt_numbers")`, `assign` rejections, and `confirm` failures — eliminating blind number guessing.
  - `FindSquadNumbersSessionBaseOnMainThread` now prefers the newest mounted `.SquadNumbers.Players` session with active visible row bindings (preventing stale cached sessions); `auto_assign` now reads back `canConfirm` / `needsNumber` / availability; `confirm` retries briefly while FM27 finishes mounting the button.

## [2.2.6] - 2026-12-08

### Fixed
- **Mid-match pauses (e.g. `wait_for_match_event` minute-checkpoint auto-pause) are no longer trapped under `KickoffTransition` / `reason="match_loading"` (issue `ea532e179c`)**:
  - FM27 keeps `continue.State == "MatchLoading"` throughout the entire live match (`FirstHalf` / `SecondHalf`) while the live play/pause button (`MatchTogglePlayPauseEventContext`) is mounted and enabled. Previously `ReadReadinessOnMainThread` checked `IsKickoffTransitionContinueState(continueState)` unconditionally whenever `IsPaused == true`, turning any mid-match pause into `readiness="KickoffTransition"` so `control_match_flow(action="resume")` looped into `PendingInGame` and `wait_for_match_event(resume_first=true)` aborted with `reason="match_loading"`.
  - Introduced pure `MatchKickoffRules.ClassifyMatchReadiness(...)`: when `hasPlayPauseButton` is true or `period` has already left `KickOff` (`FirstHalf`, `SecondHalf`, `ExtraTime`) and no transition continue-button (`准备中`/`Loading`) is shown, a paused live match always returns `readiness="ActionRequired"`.
  - `NativeMatchDayFlow.ReadMatchDayFlowOnMainThread` now tracks `hasPlayPauseButton` (`MatchTogglePlayPause`) and delegates readiness classification to `MatchKickoffRules.ClassifyMatchReadiness`; `ExecuteControlMatchFlowAsync` also falls through directly to toggle play/pause whenever `action == "resume"` and `"resume"` is in `AvailableFlowActions`.
- **Eliminated Inbox post-match `"观看精彩片段"` (`Watch Highlights`) dropdown ghost `PlayerChat` blocker**:
  - `NativeInboxAndTalk.CollectConversationOptionsOnMainThread` previously reused `IsInboxResponseDropdown` without excluding dropdowns inside `MessagesTool` / `MessagesToolBlockMessageContent`, so reading a post-match report with a `"观看精彩片段: 进球 / 关键 / 加长 / 综合"` dropdown fabricated an active `PlayerChat` conversation on `Inbox` and blocked `advance_game`.
  - Pass 2 of `CollectConversationOptionsOnMainThread` now skips dropdowns inside `MessagesTool` / `MessagesToolBlockMessageContent` and filters Watch Highlights markers (`观看精彩片段`, `精彩片段`, `Watch Highlights`, `Match Highlights`) via `MatchKickoffRules.IsNonConversationDropdownOption`, while preserving them as normal Inbox actions on `get_inbox(mode="message")`.

## [2.2.5] - 2026-12-08

### Fixed
- **`StepOntoThePitch` (`前往场边`), `TeamTalk` (`和球队讲话`), and `WarmUp` (`开球`) are now actionable pre-match stages instead of being trapped under `KickoffTransition` (issue `31d529767f`)**:
  - Removed `"StepOntoThePitch"` from `MatchKickoffRules.TransitionContinueStates` and added `IsActionablePreMatchContinueState` (`TeamTalk`, `StepOntoThePitch`, `KickOff`, `KickOffReady`).
  - `ReadMatchDayFlowOnMainThread` and `ReadReadinessOnMainThread` now classify enabled non-transition `continue-button` states (`和球队讲话`, `前往场边`, `开球`, `下半场`) as `readiness="ActionRequired"` (with `phase="PreMatchTeamTalk"` / `"KickOffReady"` and `availableFlowActions` advertising both `"kick_off"` and `"proceed_stage"`), while keeping passive `"准备中"` / `"Preparing"` / `"Loading"` strictly as `KickoffTransition`.
  - `ExecuteControlMatchFlowAsync` now tracks `continueState` transitions in `HasMatchFlowProgressed`, polls up to 2.5s after pressing pre-match kickoff buttons, uses a robust multi-fallback button press (`TryPressMatchButton`), and allows `resume` on `KickOffReady`/`PreMatchTeamTalk` to click the actionable continue button.
- **Eliminated pre-match `Tactics` Quick Pick dropdown ghost `PlayerChat` (issue `31d529767f`)**:
  - `NativeInboxAndTalk.ReadActiveConversationOnMainThread` now immediately returns inactive on pre-match lineup screens (`Tactics`, `SubmitTeam`, `TeamNews`), and `IsInboxResponseDropdown` / `CollectConversationOptionsOnMainThread` filter out Quick Pick dropdown items (`快速挑选`, `没有选择限制`, `挑选轮换阵容`, `包括希望之星`, `管理球队阵容`, `挑选角色`, etc.).
- **Direct MCP flow tools now also keep wire `isError=false` on game-state rejections**:
  - `GameToolSession.ReadOrStageAsync` no longer sets MCP wire `IsError=true` when a direct tool returns a structured `{"ok": false, ...}` (e.g. `manage_save_game` returning `CanSave=false` during a match), completing the Hermes circuit-breaker protection across all direct and proposal tools.

## [2.2.4] - 2026-12-08

### Fixed
- **MCP wire `isError` policy no longer trips Hermes's 60-second circuit breaker on normal game/validation rejections (issue `aaddec4002`)**:
  - Introduced `McpErrorClassification` so `GameToolSession` sets MCP `CallToolResult.IsError = true` ONLY for real host/transport/IPC errors (`IOException`, `TimeoutException`, `OperationCanceledException`, `InvalidDataException`, or corrupt screenshot files), while returning `IsError = false` with structured `{"ok": false, "status": "Rejected" | "Failed", ...}` for normal game-state, argument, or proposal rejections. Read-only and recovery tools are no longer locked out for 54–60 seconds after 3 consecutive rejected writes.
- **`KickoffTransition` (`StepOntoThePitch` / `"准备中"`) no longer loops on bogus `proceed_stage` or returns false `Applied` (issue `c7f3be3b1d`)**:
  - Introduced `MatchKickoffRules` to detect non-actionable kickoff/loading `continue-button` labels (`准备中`, `正在加载`, `Preparing`, `Loading`, etc.) and transition `continueState`s (`StepOntoThePitch`, `MatchLoading`, `PreparingMatch`).
  - `ReadMatchDayFlowOnMainThread` no longer advertises `proceed_stage`/`kick_off` during non-actionable `KickoffTransition` and populates `Note` with the live `continueState` and `continueButtonText` directing callers to `wait_for_state_change(until="match_ready")` (eliminating screenshot guesswork).
  - `ExecuteControlMatchFlowAsync` polls up to 6 seconds during `KickoffTransition` for kickoff completion (or an actionable kickoff control) and returns `PendingInGame` instead of a false `Applied (FirstHalf -> FirstHalf)` when FM27 has not moved.
- **Half-time substitution guidance and live readback clarity (issue `aaddec4002`)**:
  - `ActionExecutionEngine.DescribeMissingLineupReadback` is now phase- and blocker-aware: during `HalfTime` dressing room screen (where FM27 does not mount the pitch bottom squad bar and `lineupSource=none`), it directs callers to `control_match_flow(action="proceed_stage")` to start the second half instead of misleadingly asking for `close_panel`/`respond_dialog`.
  - `GameStateReader` now reports `canMakeSubstitution = false` whenever `lineupSource == "none"`, and `ReadMatchDayFlowOnMainThread` includes clear half-time guidance in `Note`.
- **Eliminated ghost `PlayerChat` blocker on match-prep screens (secondary finding in `c7f3be3b1d`)**:
  - `NativeInboxAndTalk.ReadActiveConversationOnMainThread` now ignores contract negotiation `SpeakToAction` buttons and no longer synthesizes a ghost `PlayerChat` from `ClosePanel` or stale speech bubbles when `options.Count == 0` on `Tactics`/`SubmitTeam`/`TeamNews`/`StepOntoThePitch`/`MatchLoading` screens.

## [2.2.3] - 2026-12-08

### Fixed
- **Contract negotiation (`propose_contract_offer` & `get_transfers_and_contracts(section="contract_negotiation")`) accuracy, button safety, and async-renewal feedback (issue `6cabe593e1`)**:
  - Removed the unsafe bare `ClickButtonWithEvent("SpeakToAction")` fallback in `ExecuteRealContractOfferAsync`. All right-hand negotiation buttons (`确定承诺`, `合同谈判`, `推荐条款`, `确认协议`, `取消协商`, `退出会谈`, `调整预算`) share `SpeakToActionEventContext`, so previously calling `submit_offer` on an already-finalized green screen or `finalize` on a non-ready screen blindly clicked the first available button (e.g., exiting talks or cancelling) while reporting `Applied`. Introduced pure `ContractNegotiationRules` (`ClassifyActionButton`, `IsTargetButtonForOperation`, `ClassifyPanel`, `ExtractAgentComment`, `ExtractPlayerNameFromReportTile`, `MatchContractLengthChoiceIndex`, `MatchPlayingTimeChoiceIndex`, `IsStopNegotiationWithdrawDialog`) to strictly target the matching localized action button per operation and reject wrong-stage calls.
  - `ReadContractNegotiationOnMainThread` now reads the live player name (`球员报告`/`Player Report`), agent feedback (`AgentComment`, stripped of buttons and assistant budget advice), current `WageText`, `ContractLength`, and `PlayingTime`, distinguishes `Promises`, `Terms`, `ReadyToFinalize` (`确认协议` active), `Submitted` (green finalized screen / submitted pending player decision), and `BrokenDown`, and prevents `start_renewal` from misclassifying contract `SpeakToAction` panels as `PlayerChat` or claiming another player's open panel belongs to the requested player.
  - `set_promises` now applies `playing_time` and automatically advances through FM27's intermediate `合同谈判` (`Contract Negotiations`) button into `Terms`; `submit_offer` now targets the localized wage combobox (`工资`/`薪资`/`Wage`) and applies `length_years`; `finalize` waits for FM27's green confirmation, records `SubmittedToGame = true`, cleanly exits `退出会谈`, and explicitly informs callers that FM27 renewals are asynchronous (advance 1–4 in-game days for the signing confirmation in inbox; `contractExpiry`/`wage` do not update on the same day).
  - `walk_away` now detects FM27's `停止谈判 — 你是否也想撤回之前的报价?` modal and returns `PendingInGame` so an existing accepted offer is never silently withdrawn.

## [2.2.2] - 2026-12-08

### Fixed
- **Job Centre (`job_centre`, `apply_job`, `declare_interest`, `apply_all_jobs`) safety and status coverage**:
  - `JobCentreRowRules` now recognizes `"工作申请中"`, `"申请中"`, `"不稳妥"`, `"Pending"`, `"Under Review"` so already-applied clubs (such as AS Roma, Atalanta/贝加莫, Bournemouth) are never dropped or misread with their trailing Finances column (`安全`/`不安全`), and clearly marks their role as `"Vacant (Applied)"`.
  - `propose_club_management(section="career", operation="apply_job" | "declare_interest")` now **aborts with `Failed`** when `club_name` or `job_index` does not match any visible row (listing the actual localized clubs) instead of falling through and applying to the default row 0 club (e.g., applying to Bournemouth when `"AS Roma"` was requested).
  - After selecting a Job Centre row, `NativeJobCentreController` verifies that the right-hand detail panel header (`<Club>经理职位` / `<Club> Manager Job`) actually switched to the target club before clicking Apply, and explicitly detects **disabled** `申请执教` / `公开表示对这个职位感兴趣` buttons (returning `Rejected` with the real disabled reason instead of `"Could not find native button"`).
  - `ConfirmDialogsIfOpenAsync` now polls and confirms sequential confirmation modals (up to 3, e.g. employed warning → `申请所有主教练职位?`) for `apply_all_jobs` and `apply_job`, returning `PendingInGame` if any modal still remains open instead of a false `Applied`.

## [2.2.1] - 2026-12-08

### Fixed
- **Job Centre (`get_club_management(section="job_centre")` & `apply_job`/`declare_interest`) no longer returns an empty vacancy list on widescreen layouts**: `NativeJobCentreController` previously hardcoded `cells[4]` as the job-status column, which read the league rank or nation column on FM27's 8-column widescreen table (`当前主帅 | 球队 | 联赛 | 俱乐部评分 | 国家或地区 | 排名 | 工作稳定性 | 财政`) and dropped all vacancies (e.g., AS Roma, Bayer Leverkusen, Bournemouth). Introduced pure `JobCentreRowRules.TryParseRow` scanning left-to-right from column 3 so both compact 5-column and widescreen 7/8-column rows parse cleanly without confusing trailing Finances (`安全`/`不安全`) for Job Status, and shared it across both reading (`ReadJobCentreOnMainThread`) and row selection (`SelectJobRowOnMainThread`). Also added `申请执教` / `公开表示对这个职位感兴趣` to `isJobControl` detection.
- **Contract renewal (`start_renewal`), profile lookup, and `walk_away` hardening**:
  - `NativeContextMenuHelper.FindPersonMenusOnMainThread` now returns all matching `PluginContextMenuBindings` sorted by container priority instead of stopping at the first one, and `InvokePersonContextActionAsync` iterates across candidate menus, detects when a matching `PersonOfferContract` entry exists as **DISABLED** (e.g., active/delegated DoF offer or refusal cooldown) to report the real reason clearly, and deduplicates `Available:` entries (surfacing contract/transfer actions first so repeated reserve-availability rows never truncate diagnostics).
  - `start_renewal` now waits briefly for the player profile to mount, resolves `verifiedSquadId` by name when `player_id` is omitted, and adds `verifiedShortcut` + visible profile button fallbacks (matching `start_free_agent`).
  - `OpenPersonProfileAsync` now recognizes when the requested player's profile is already open and resolves squad players by name via `GameStateReader.FindVerifiedSquadPersonByName`.
  - `propose_contract_offer(operation="walk_away")` now also matches localized cancel buttons (`取消协商`, `退出谈判`, `退出会谈`, `Cancel Negotiation`, `Walk Away`) on the `Promises` stage and auto-confirms a follow-up confirmation dialog if raised.

## [2.2.0] - 2026-12-07

### Changed
- **Consolidated MCP tool surface (90 → 49 tools, ~52% smaller `tools/list` schema payload)**: introduced `McpToolConsolidation` as a pure facade over `AgentToolRegistry` so every external MCP client receives 38 domain-cohesive Core tools + 11 session tools (49 total) instead of 90 fragmented endpoints, with zero gameplay handler regressions and full backward compatibility for Core tests.
  - **Inbox**: merged `list_inbox_messages`, `get_inbox_message`, `get_inbox_and_alerts` → `get_inbox(mode="list"|"message"|"alerts")`.
  - **Tactics & Lineup**: merged `get_tactics`, `get_tactic_instructions`, `get_opposition_instructions` → `get_tactics(section="overview"|"instructions"|"opposition")`; extended `propose_tactic_change` with `set_starter`, `set_role`, `set_opposition` (auto-escalating mixed `batch` calls to `propose_batch`), retiring `propose_squad_or_training_action` and `propose_opposition_instructions_change` from `tools/list`.
  - **Set Pieces & Roles**: merged `get_set_pieces`, `get_set_piece_takers`, `get_penalties`, `get_captains` → `get_set_pieces_and_roles(section=...)`; merged the four write tools → `propose_set_pieces_and_roles(section=..., operation=...)`.
  - **Match Flow & Live Tweaks**: folded `reset_match_tweaks` and `handle_dugout_advice` into `control_match_flow(action="reset_tweaks"|"dugout_advice")`; merged `propose_live_tweak` + `propose_player_tweak` → `propose_match_tweak(scope="team"|"player")`; folded `get_match_events` into `wait_for_match_event(timeout_seconds=0)`.
  - **Training**: merged 5 read tools → `get_training(section="overview"|"week_styles"|"coaches"|"mentoring"|"traits")`; merged week styles, team session/intensity, individual set/clear, coach assignments, mentoring, and player traits → `propose_training_change(operation=...)`.
  - **Registration & Shirt Numbers**: merged into `get_registration_and_numbers` and `propose_registration_and_numbers`.
  - **Recruitment, Transfers & Contracts**: merged `search_players` + `search_staff` → `search_database(entity="players"|"staff")`; merged `get_transfer_offers` + `get_contract_negotiation` → `get_transfers_and_contracts(section="offers"|"contract_negotiation")`; merged transfer bids, offer responses, and player status → `propose_transfer_action(section="bid"|"respond_offer"|"player_status")`.
  - **Club Management & Career**: merged `get_staff_and_finances`, `get_staff_responsibilities`, `get_board_and_vision`, `get_job_centre` → `get_club_management(section=...)`; merged the 5 club/staff/board/interaction/career proposal tools → `propose_club_management(section=...)`.
  - **Official IGE**: merged into `get_ige(mode="panel"|"hidden_profile")` and `propose_ige(mode="edit"|"quick_action")`.
  - **Session & Chronicle**: merged `get_proposal_status` + `wait_for_proposal` → `check_proposal(timeout_seconds=0|1..40)` (updating `Processing` / `Busy` receipts to point to `check_proposal`); merged `record_story_moment` + `query_story_moments` → `story_moment(operation="record"|"query")`; removed redundant `get_scouting_and_registration` from `tools/list`.
- Updated `propose_batch` to accept and validate consolidated `propose_*` tool items directly, and updated `skills/fm27-mcp-use/SKILL.md` to match the 49-tool `v2.2.0` catalog.

## [2.1.42] - 2026-12-07

### Fixed
- `propose_setup_wizard(target="tactics", style=..., ip_formation=..., oop_formation=..., quick_pick=true)` no longer fails with `{"ok":false,"error":"This save already has a tactic."}` when the save already owns a tactic in slot 1 (Hermes issue `9a9b1176f1`, MEDIUM / feature_request). It now creates a NEW tactic with a custom style / formations in an empty tactic slot 2 or 3, and is rejected only when all 3 slots are occupied (clear one with `propose_tactic_change(operation="clear_slot", slot=2|3)`).
- New pure `TacticCreationRules` (`CanCreateNewTacticInEmptySlot`, `IsCreateNewTacticMenuItem`, `MatchWizardOptionIndex`, `VerifyNewTacticCreated`) decides the target slot, matches the add-data 「创建新战术」/ "Create New Tactic" leaf menu item, matches wizard options (exact → substring → token/formation overlap, `-1` when nothing matches so the real options are reported instead of silently picking option 0), and verifies that a new slot really gained a tactic.
- The executor opens the wizard through the add-data menu only (never a random `layout-tile-interaction-button`) when a tactic already exists, returns a clear failure instead of falling through to Quick Pick when the wizard does not appear, and reports `槽位 N` plus the valid-slot count in the readback.

## [2.1.41] - 2026-12-07

### Fixed
- `propose_contract_offer(operation="start_renewal")` no longer stops at FM27's native 「开始合同协商？」 / "Enter Contract Negotiations?" modal confirmation (Hermes issue `6b7325a059`, MEDIUM / ui_mismatch). The action previously clicked `PersonOfferContract`, slept 500ms and blindly returned `Applied`, leaving FM27 waiting on the dialog (title 「开始合同协商？」, body 「你即将在未和球员经纪人沟通的情况下开始与球员进行合同协商…」, buttons 是/否) while `get_contract_negotiation` reported `isActive=false, stage=None` and `submit_offer` failed with an unhelpful "Could not execute contract 'submit_offer' on current screen.".
- New pure `ContractNegotiationDialogRules` (`IsStartContractNegotiationConfirmDialog`, `FormatDialogBlockedNote`, `EvaluateStartRenewalOutcome`) recognises the confirmation dialog in Chinese and English and classifies the outcome.
- `start_renewal` / `ask_agent` now: (a) return `Applied` immediately when a negotiation panel is already open (idempotent), (b) press primary on an already raised 「开始合同协商？」 dialog and skip straight to verification, (c) after invoking the context menu action poll up to 10s (every 250ms), auto-confirming the confirmation dialog via `NativeGameFlow.TryAnswerDialogOnMainThread("primary", null)` (FMDialogHandler plus UI Toolkit `[DIALOG]` button fallback) and breaking as soon as the negotiation panel or an active conversation opens, and (d) return `Applied` / `PendingInGame` / `Unverified` from `EvaluateStartRenewalOutcome` instead of a blind `Applied`.
- `start_free_agent` uses the same rule instead of the hardcoded `Confirm1749837424` body match, so both localised dialogs are confirmed.
- `get_contract_negotiation` now surfaces any blocking modal dialog in both `nextAction` and `note` (e.g. "FM27 modal dialog '开始合同协商？' is open (buttons: 是, 否). Call respond_dialog(action=\"primary\") to proceed or dismiss it.").
- `submit_offer` / `set_promises` / `finalize` / `walk_away` failures now explain whether a modal dialog must be answered with `respond_dialog` or whether no negotiation panel is open (call `start_renewal` first, then read `get_contract_negotiation`).

## [2.1.40] - 2026-12-07

### Fixed
- Exiting the 3D match highlights/replay viewer opened from an inbox match-report item (「观看精彩片段: 综合」) now works end to end (Hermes BLOCKER `bac4029648`). In that state FM27 reports `header.Match.IsDuringMatch=false`, `continue.State=CanContinue`, `activeScreen=Inbox` and `game.CanSave=false`, so the flow was previously misread as an ordinary daily state: `get_game_flow_state` reported `stage=Daily, blockers=[]`, `get_match_day_flow` reported `isMatchDay=false, phase=NotMatchDay` without `leave_match`, and `control_match_flow(action="leave_match")` fell back to `TryTriggerContinueOnMainThread()` and falsely returned `Applied (NotMatchDay -> NotMatchDay)` while `advance_game` and `manage_save_game(save)` stayed stuck.
- New pure `MatchReplayRules` (`IsMatchExitButtonEvent`, `IsMatchReplayViewer`, `CanTriggerLeaveMatch`, `VerifyLeaveMatchOutcome`) drives the detection: a shown and enabled `SIButton` carrying `MatchExitEventContext` / `MatchExit` while the match is not live means the replay viewer is open.
- `get_match_day_flow` now reports `isMatchDay=true`, `phase=MatchReplay`, `availableFlowActions` including `leave_match`, and a `note` telling the agent to call `control_match_flow(action="leave_match")`.
- `get_game_flow_state` now reports `stage=MatchReplay` with a `MatchReplay` blocker (`suggestedTool=control_match_flow`) and `canContinue=false`; `advance_game` stops immediately with `Rejected` instead of pressing Continue.
- `control_match_flow(action="leave_match")` clicks the native 「离开比赛」 button (`MatchExitEventContext`) first, never falls back to Continue when the phase is `MatchReplay` or `NotMatchDay`, polls up to 6 x 400ms after the initial 550ms settle, and returns `Unverified` with a clear message when the replay viewer is still open instead of a false `Applied`.
- `manage_save_game(operation="save")` now explains that `game.CanSave=false` is caused by the open match highlights/replay viewer and points at `control_match_flow(action="leave_match")`.

## [2.1.39] - 2026-12-07

### Fixed
- The post-goal native modal 「确认战术调整」 / "Confirm Tactical Changes" dialog is now explained to agents (Hermes issue `6e71a54dd9`). Choosing `primary`/「是」 **keeps and applies** the already submitted pending substitutions and tactical tweaks at the next stoppage; choosing `secondary`/「否」 **cancels and discards** them. The new pure `MatchDialogRules` detects the dialog from its Chinese or English title/body, dialog snapshots now carry `activeDialog.actionGuidance`, and `respond_dialog` receipts append an explicit outcome note so a discarded pending substitution (including an injured player left on the pitch) is never silent.
- In-match `propose_tactic_change(operation="set_mentality")` no longer fails with "比赛画面未找到可用的心态下拉" when the match-bar mentality dropdown is hidden or unmounted (Hermes issue `08f5a3201f`). `ExecuteInMatchMentalityAsync` now mirrors `ExecuteInMatchSwitchTacticSlotAsync`: it opens the in-match tactics overlay (never the Portal tactics page), waits for the dropdown, applies the mentality, confirms and closes the overlay cleanly; when nothing was submitted the overlay is closed with `confirm_changes=false` to restore the screen. The match-tactic binding fallback is kept, and readback polls up to 3 x 300ms and reports `PendingInGame` when FM27 still holds pending tactical changes.

## [2.1.38] - 2026-12-07

### Fixed
- `get_active_conversation` and `respond_conversation` now read and submit `SpeakToAction` dropdown options (such as press-conference `"选择一支球队 >"` club pickers, Hermes issue `6aba35e0e2`). Both paths share one deterministic option collector (`StandardButton` options first, then enabled/disabled non-gesture `SIDropdown` choices formatted as `"<label>: <choice>"`), and `respond_conversation`'s `option_index` schema upper bound is raised from 20 to 100.
- `respond_conversation` now polls with a bounded settle window (`300ms` + up to `8×250ms`) and verifies actual state changes via `ConversationOptionRules.EvaluateResponse`: `end_talk` returns `Applied` only when the conversation ends or FM27 opens a confirmation dialog (otherwise `Unverified` instead of false `Applied`), and `reply` verifies prompt/options/transcript change or dialog opening and returns `FlowState` in the receipt.

## [2.1.37] - 2026-12-07

### Fixed
- `propose_tactic_change(operation=batch)` no longer stops at step 1 with `Unverified` on `set_team_instruction` /
  `set_player_instruction` even though the write landed (Hermes issue `fccb64ad41`). Both executors waited a single
  450ms settle delay and read once; FM27 often needs 500-1200ms to publish the new binding. They now wait 350ms and
  poll up to 7 more times at 250ms (about 2.1s in total), breaking as soon as the readback matches. When the readback
  still does not match, `ReadbackAfter` now reports the name of the *actual* option instead of the requested target.
- `get_proposal_status` no longer times out after 60s on multi-step `Unverified` proposals (Hermes issue
  `9bc14e1be9`). The new pure `ActionExecutionEngine.NeedsFullSnapshotForReadback` decides which readbacks read from
  the full snapshot; every self-contained readback (tactic instructions, set pieces, training week style, coaching,
  mentoring, shirt numbers, inbox and dialog answers, ...) now uses the light header, so `GamePipeServer` and
  `RecheckUnverifiedAsync` skip the ~20s full capture. `RecheckUnverifiedAsync` also accepts the previous step
  outcomes and only reads back steps that were actually submitted and are still unconfirmed, so steps that were never
  executed are no longer read back, and it reports `PartialStopped` with the confirmed/not-executed counts.

## [2.1.36] - 2026-12-07

### Fixed
- `propose_transfer_or_loan_bid` no longer fails with `Rejected: No context menu was bound to the requested record.`
  for contracted external players (Hermes issue `c394419b2c`). `FindPersonMenuOnMainThread` only resolved the person
  through `GameStateReader.VerifiedSquadPersonPath`, which searches `Human.Team.Players` alone, so every transfer or
  loan target found by `search_players`, a shortlist or the player database resolved to `null`.
  `NativeContextMenuHelper.ResolvePersonReferenceOnMainThread` now resolves own-squad players, the rows pinned by
  `search_players` (`fm27ai.g{PullGen}.playerSearch.verified.{playerId}`, `fm27ai.market.row0..199`) and any other
  bound `PersonReference` whose `UniqueId` matches (an open profile or shortlist row), and menu selection is ranked by
  the new pure `RecruitmentMenuRules.RankMenuContainer` (FrameActions > ActionsBar > ActionsDropdown > table row).
- The bid now waits briefly for the opened profile before invoking the menu, and matches `PersonMakeOfferForPlayer`
  plus localized labels (提出报价 / 转会报价 / 租借报价 / Make Offer / Make an Offer).

## [2.1.35] - 2026-12-07

### Fixed
- `propose_training_week_style` no longer times out without applying (Hermes issue `e317dffe88`): it is now in
  `UsesProcessingReceipt`, so a `full_auto` call answers immediately with a recoverable `Processing` receipt
  (`proposalId` + `nextAction="wait_for_proposal"`) instead of staging plus a 45s soft-capped write inside the
  client's 60s timeout. The write keeps running and is collected with `wait_for_proposal`.
- Training week style popup: `FindWeekPopupByMondayOnMainThread` now reports `newlyBound` and reuses a stable
  temp root (`fm27ai.findwkpop`) instead of a fresh root per probe, and the week selector is retried once after
  250ms when the `Date` binding was cold.
- Training category scan is faster: only 300ms per category plus 200ms more when
  `ProbeVisibleScheduleRowsOnMainThread` reports newly bound rows (previously a fixed 750ms per category).
- Training week style readback polls up to 3 times (400ms apart) after a submitted write, so a style change that
  FM27 commits one tick later is still confirmed.
- `navigate_to_screen(screen="player_training", player=<name>)` resolves names reliably again: the squad lookup
  uses a stable temp root (`fm27ai.navplayer`), returns `NewlyBound`, retries once after 250ms on cold
  `Name`/`UniqueId` bindings, and matches names through middle-dot / bullet / whitespace variants via the new
  pure `PlayerNameMatching` helper.

## [2.1.34] - 2026-12-07

- Add a `target_player_ids` batch shortcut to `propose_squad_or_training_action` for `ApplyIndividualTraining` and `ClearIndividualTraining`: pass 1-30 player IDs instead of one `target_player_id` and the tool expands into one step per player (each step reads its own player's live plan and is validated on its own), merged into a single proposal that needs one player confirmation. Fully backward compatible with `target_player_id` and with `propose_batch`, whose items may now also use `target_player_ids` (the flattened step count stays capped at 30). Passing both `target_player_id` and `target_player_ids`, repeating a player ID, using the shortcut with a non-individual-training `action_kind`, or exceeding 30 IDs is rejected with a clear `ArgumentException`.

- Fix individual-training clear/apply failing after the first player (Hermes issue `5c99192f30`):
  - `ApplyIndividualTraining` (`intensity`) continues to write directly via page-independent native `PlayerTraining` Interop (`IndividualTrainingIntensityList` + `EventFmxPlayerTrainingIntensityLevelChanged`); for `focus`, `role`/`position`, and `oop`, both `ApplyIndividualTraining` and `ClearIndividualTraining` now check the visible `SIDropdown` first and automatically navigate to the target player's `Development > Training` page when the dropdown is not mounted on screen, then submit and read back—eliminating manual per-player page switching and enabling multi-player batches.
  - `ClearIndividualTraining` short-circuits cleanly when the requested part is already cleared, and `role` vs `oop` verification now splits `PositionRoleFocus` on `" / OOP: "`.
  - Add the pure `IndividualTrainingRules` helper (part normalisation, none/clear detection, current-value extraction, already-cleared check, Interop list/target paths and event names) with offline unit tests.
- Fix `navigate_to_screen(player_training)` when switching between players or navigating from Squad: pre-existing non-player subtab dropdowns (e.g. Squad's `SecondaryTabDropdownButton`) are excluded while waiting for the player card, player-to-player switches wait for the previous `#ActionsBar` to detach without excluding the reused player-card subtab pointer, and readiness verifies the bound training dropdown's player ID.

## [2.1.33] - 2026-12-06

- Add a universal `propose_batch` tool that stages several `propose_*` changes as one flattened multi-step proposal (max 30 items). Items that omit `title`/`rationale` inherit the batch title (suffixed with the item index) and the batch rationale; nested batches, non-`propose_*` tools, batches that mix in-match and outside-match steps, and batches with conflicting live-match substitutions are rejected, and the whole batch needs a single player confirmation.
- Add `propose_tactic_change(operation="batch")` with an ordered `changes` array (1..30 entries) whose items are ordinary non-batch tactic operations.
- Cache the staging read queries per executor so a batch costs one pipe hit per query type instead of one hit per item.
- `ActionExecutionEngine` skips the redundant inter-step snapshot for outside-match steps.
- `GamePipeServer` captures a light header for outside-match non-training Execute steps instead of a full snapshot.
- `GameToolSession` reports batch progress (`totalSteps`, `completedSteps`) and returns a processing receipt for multi-step proposals; the `full_auto` path no longer resumes the live match before a background batch execution has finished.
- Teach the schema validator to accept array-typed arguments.

## [2.1.32] - 2026-12-06

- Fix in-match injury dialog loop and blind substitutions (Hermes issue `9700f9d646`):
  - Read human-team on-pitch injuries via both active `TryReadOrBindString` (`MatchInjuryType` numeric/symbolic + `IsInjured`) and `MatchFrame.CommentaryEvents` (`EventPlayerInjuredForcedOff` / `EventPlayerInjuredGoesOn` / etc.), exposing `injured` inside `get_live_match_state` / `wait_for_match_event` `lineup` rows (`playerFields="id,name,position,condition,yellow,red,injured,rating,slot"`), a structured `injuredPlayers` list (`slotIndex`, `severity`, `mustSubOff`, `source`), and `MatchDayFlowSnapshot.InjuryStopPlayer`.
  - Expose unconfirmed in-match draft substitutions occupying starter slots as `pendingSubstitutions` (with `slotIndex`, `incomingPlayerId`, `incomingPlayerName`, `outgoingPlayerId`, `outgoingPlayerName`, `position`) so pending drafts no longer look like mysteriously vanished slots, and protect `injuredPlayers`, `pendingSubstitutions`, `injuryHints`, and `sentOff` from the 2,500-character MCP result trimmer.
  - Fix `ReadActiveDialogOnMainThread` to prefer the real UI Toolkit `dialog-description` text over `DialogData.Type` (no more raw `"injuredplayer"` body).
  - Fix `ClosePanelAndVerifyAsync` to report honestly when the in-match tactics overlay stayed open due to a modal dialog (including `injuryStopPlayer` guidance) and prevent `TryCloseInMatchTacticsOverlay(confirmChanges: false)` from falling back to the "Confirm Changes" button.

## [2.1.31] - 2026-12-06

- Populate live in-match technical statistics (`stats` summary dictionary and structured `liveStats` for both sides: possession, shots, shots on target, xG, corners, fouls, offsides, cards, passes, tackles, chances, saves), current mentality (`mentality`, `availableMentalities`, `mentalityDropdownEnabled`), active tactic slot (`activeTacticSlot`, `tacticSlots`), opponent live formation (`opponentShapeNote`), and opponent lineup (`opponentLineup`, with decoded position codes) in `get_live_match_state` and `wait_for_match_event` via FM27's `"Match"` root binding (`Match.Stats` + `isHomeTeam`).
- Protect live-match summary/stats/mentality/tactic-slot/opponent fields from the 2,500-character MCP result trimmer in `AgentToolExecutor`.
- Enable in-match `propose_tactic_change(operation="set_mentality")` via FM27's live match-bar mentality dropdown (with English/Chinese alias support including FM27 Simplified Chinese labels `小心谨慎`/`攻守平衡` and cooldown detection) and in-match `propose_tactic_change(operation="switch_slot")` via the in-match tactics overlay (`MatchOpenTactics` → `EventFmxSetTacticSlot` → `MatchCloseTacticalPanel`), never opening the Portal tactics page during a match and restoring the overlay cleanly on failure.

## [2.1.30] - 2026-12-06

- Optimize `get_opponent_intel` with a dedicated fast pipe operation (`GamePipeOperation.OpponentIntel`) instead of capturing a full `GameSnapshot`, and add five optional flags (`include_squad`, `include_recent_matches`, `include_report_page`, `include_inbox_reports`, `include_opposition_instructions`, all defaulting to `true`) so callers can fetch complete opponent intelligence in one call or request a zero-navigation fast read.
- Fix `TeamOpponent.RecentFormValues` decoding via `BindingAccess.TryReadOrBindStringList` and `OpponentIntelRules.DecodeRecentFormCodes` (`3->W`, `1/2->D`, `0->L`), eliminating the raw `System.Collections.Generic.List`1[SI.Core.TypedValue]` leak.
- Aggregate opponent recent matches (`FixtureList`), key and injured/suspended players (`Players`), native Opposition Report page (`opponent_report`, GUID `b96211c5068254e4287314ac009797f1`: squad news, previous meetings, and analyst polygon tiles/verdicts), matching inbox opposition/scout/match-preview reports, and pre-match opposition instructions.
- Add `opponent_report` to `navigate_to_screen`.

## [2.1.29] - 2026-12-06

- Fix `PressConference` deadlock when FM27 sets `continue.State=PressConference` ("出席新闻发布会") on Portal/Inbox before the press conference panel is open (Hermes issue `536053d012`).
- `ReadActiveConversationOnMainThread` now reports `isActive=true` only when native conversation controls or transcript are actually open, preventing `get_game_flow_state` from misclassifying an unentered press conference as an active `Conversation` with 0 options.
- Add `PressConferencePending` blocker and `advance_game(mode="step")` handling: pressing native Continue once opens the press conference or selects the pending press-conference invitation email and returns its `message_id` and enabled actions (`get_inbox_message` / `respond_inbox_message`).

## [2.1.28] - 2026-12-06

- Fix `get_transfer_offers` and `propose_transfer_offer_response` when FM27 is blocked on `TransferOffer` (`continue.ContinueButtonMustRespondGrouping=3`, "评估转会报价") with `mustRespondCount=0`. Historical non-required transfer/loan inbox notices (`mustRespond=false`, `availableActions=[]`) no longer short-circuit native Continue jumping or Transfer Activity scanning.
- Sweep every player entry in Transfer Activity's left-hand list (`SIRadioButton` cards), read each offer row from its actual `StreamedListView` row container without bulk-bar noise, assign stable `ta:p<playerIndex>:r<rowIndex>` IDs, and order actionable offers ahead of historical rows.
- Target the requested player and offer row in `propose_transfer_offer_response` (matching `expected_player` before index fallback, waiting for virtualized row buttons to enable, and returning flow-state readback).

## [2.1.27] - 2026-12-06

- Clarify where `screenshot.delivered` is reported: only `record_story_moment` and `report_issue` return it, inside their `screenshot` object. `capture_game_screenshot` has no such field; its `ok` and `error` fields and the presence of the image block tell whether the image arrived. No behaviour changed.

## [2.1.26] - 2026-12-06

- Hand every screenshot to the caller instead of archiving it on the game host. `capture_game_screenshot`, `record_story_moment(take_screenshot=true)` and `report_issue(include_screenshot=true)` return the PNG as an MCP image in the same response and leave no copy on the game host. Responses no longer carry `filePath` or `screenshotPath`; `suggestedFileName` names the file for the caller, and `screenshot.delivered` in the `record_story_moment` and `report_issue` responses reports whether the image arrived.
- Issue bundles and video storyboards no longer contain screenshot files. The issue bundle records that the image went to the caller.

## [2.1.25] - 2026-12-06

- Capture controls that are visible but not enabled in the UI probe. Shown-but-disabled buttons and dropdowns are recorded with a [DISABLED] prefix and counted in the visible totals, so pages such as Squad Numbers report their number dropdowns instead of hiding them.

## [2.1.24] - 2026-12-06

- Report the real number of visible buttons and dropdowns in the UI probe. get_diagnostics_bundle now returns visibleButtonsTotal, visibleDropdownsTotal, visibleButtonsTruncated and visibleDropdownsTruncated, and the probe keeps up to 400 buttons and 200 dropdowns instead of stopping at 60 and 25 without saying so.
- Write those totals and whether the probe truncated into the issue bundle, and list every captured control instead of only the first 25 buttons and 15 dropdowns.

## [2.1.23] - 2026-12-06

- Read the Squad Numbers page roster. get_shirt_numbers now returns every player the page lists with their current number, plus the numbers that are still free, taken from the number dropdown of the page itself.
- Implement propose_shirt_numbers(operation="assign"). The number dropdown of the player is selected and read back, the table is scrolled to reach rows that are off screen, and a selection the page does not show is put back instead of being left as a draft.
- Report a clear error when a shirt-number confirm is requested while the page has no pending changes.
- Report get_game_flow_state.activeScreen as Transfers while the transfer activity page is open.

## [2.1.22] - 2026-12-06

- Identify native dialogs by title, body and buttons. A dialog that reopens after being answered is reported as Rejected with a reopen count instead of being retried forever, and a different dialog opening next is reported with its details.
- Confirm and close the in-match tactics overlay only when the panel is gone and no new dialog appeared. Add control_match_flow(close_panel) and report isPanelOpen, panelKind and panelCloseAvailable.
- Read the live lineup from the visible squad bar when FM27 does not expose the binding tree, accept fewer than 11 starters after a red card, and keep substitutions, sent-off players and injury hints available.
- Let get_player_detail read candidates returned by search_players by player_id and report where the data came from.
- Report a contract negotiation as active while a submitted offer is waiting for the player's reply, with the last proposal and the pending offer message.
- Treat a transfer or inbox page that is open but not ready as navigated, and report the route used.
- Return recoverable receipts for shirt-number confirmation, and classify inbox and dialog responses as applied, applied but unconfirmed, or not applied.
- Accept set-piece pages that are already configured instead of reporting a missing wizard.
- Open free-agent profiles for scouting and explain why a transfer bid is not available for a free agent.

## [2.1.21] - 2026-12-06

- Stop and report the unread messages when FM27 holds Continue in Messages mode, so they are read and handled before advancing.
- Recognize a pending transfer confirmation (grouping 8) as its own blocker and open it with a single native Continue in step mode.

## [2.1.20] - 2026-12-05

- Pause once at the opening of an automated match and announce readiness while paused.
- Bind transfer bids to the native fee editor and outgoing send action. Wait for native acknowledgment and preserve pending receipts.
- Give exact player lookup time to obtain the native record, even when an unattached player has no bound position.

## [2.1.19] - 2026-12-05

- Wait for proposal receipts without blocking status reads. Queue previously previewed confirmations explicitly and recover write receipts by caller-generated request ID.
- Wait for a settled game or playable match and identify native loading and kickoff transitions.
- Narrow lineup snapshots to the relevant squad and tactical data. Record proposal, game-thread and native readback timing.
- Read recruitment counts and results from FM27, including stable player IDs, actual clubs and contract data. Report which filters ran in the game.
- Open verified free-agent contract negotiations separately from club bids, with recoverable proposal receipts.

## [2.1.18] - 2026-12-05

- Return the latest verified date and flow state when a long Continue request uses its time budget. A pending response tells the caller to refresh the state before continuing.
- Allow a single native Continue when the game permits it and the sole required inbox message is visible with no enabled response. Stop for current dialogs, conversations and available inbox actions.
- Open the verified player's context menu for squad contract renewals and report the native menu result, game date and Continue state if renewal is unavailable.

## [2.1.17] - 2026-12-04

- Expose additional rules shown on the selected competition's registration page, including age cutoffs and homegrown exemptions where FM27 displays them.

## [2.1.16] - 2026-12-04

- Read players from the visible competition registration page, preserving distinct players with the same name. Report the registration window and distinguish draft selection from confirmation. Reject changes when FM27 has closed registration.

## [2.1.15] - 2026-12-04

- Scope Official IGE controls to the native editor card and verify the selected player before removing injuries. Slow editor writes return a proposal receipt for status checks.
- Expose the club's reserve and youth squads by player ID. Resolve squad actions against the intended player's native menu and match registration rows by ID.
- Open the Recruitment Player Database before reading search results. Recognize both `GK` and `门将`, and support a maximum value of zero for rows with a confirmed price.

## [2.1.13] - 2026-12-03

- Return the original PNG from `capture_game_screenshot` as MCP image content so remote clients can receive and save it.

## [2.1.12] - 2026-12-03

- Verify pre-match lineup changes against the target slot. A slow confirmation returns its proposal ID for status checks.
- Read substitution quotas from the managed team and report player allowances separately from remaining stoppages and native availability.

## [2.1.11] - 2026-12-03

- Restore Career navigation from post-match news and distinguish an unopened Job Centre from a successfully opened view with no vacancies.

## [2.1.10] - 2026-12-03

- Rebuild the Portal once when the post-match Messages screen stops responding to Continue.
- Identify transfer correspondence by inbox message ID and direct responses through the actual inbox options, including mail covering several bids.

## [2.1.9] - 2026-12-03

- Restore native Inbox navigation and forwarded-news readback when another page covers the Portal. Report whether the requested Inbox actually opened.
- Recover stalled Continue on the Messages screen through the normal FM27 action and verify mark-all-read against the game's unread count.

## [2.1.8] - 2026-12-03

- Expose the native response when FM27 requires action and the inbox shows zero required items. A single-step advance presses the native response button once and checks the result.

## [2.1.7] - 2026-12-03

- Add a separate Hermes integration package for the `fm27` profile. Career runs rotate to a fresh conversation after a completed match or up to seven in-game days without a match. Continuations verify the save and honor the player's target, authorization and stop conditions.
- Report progress in the original chat before advancing, at halftime, after material decisions, and at the end of each segment. Pause for decisions that need the player's input.
- Ship the Windows x64 full package with the existing FM27 MCP tools, career and tactical skills, and the recent inbox, match-day and off-season fixes.

## [2.0.0] - 2026-12-01

- **Pure-MCP Autonomous FM27 Gameplay + Media Chronicle, Self-Diagnostics, Official IGE & Unemployed Job Hunting (85 MCP tools total, +45 new tools; zero OS mouse/keyboard simulation)**:
  - **Game Flow, Continue & Modal Dialogs**: `get_game_flow_state` (works at Main Menu too), `advance_game` (native `ContinueGameEvent` / `continue-button` with automatic blocker stops), `respond_dialog` (`FMDialogHandler` primary/secondary/cancel & panel button fallback).
  - **Inbox & Conversations**: `list_inbox_messages`, `get_inbox_message`, `respond_inbox_message` (`SpeakToAction` & `EventFmxMarkAllHumanMessagesAsRead`); `get_active_conversation`, `respond_conversation` (press conferences, pre/half/full-time team talks, player/board meetings).
  - **Complete Match-Day Lifecycle & Animation-Off Playback**: `get_match_day_flow`, `control_match_flow` (`quick_pick_lineup`, `submit_team`, `kick_off`, `pause`, `resume`, `proceed_stage`, `skip_replay`, `leave_match`, and `set_playback` supporting `highlight_mode="commentary_only"` to disable 3D/2D match animations, `replays="off"`, and highlight/between-highlights speed; `instant_result` and `go_on_holiday` intentionally excluded), `handle_dugout_advice`, `reset_match_tweaks`.
  - **Mandatory Season Gates & Save Management**: `get_squad_registration`, `propose_squad_registration`, `get_shirt_numbers`, `propose_shirt_numbers`, `manage_save_game` (`list`, `save`, `save_as`, `load`, `continue_last` from Main Menu).
  - **Transfers, Contracts, Search & Club Governance**: `search_players`, `search_staff`, `get_transfer_offers`, `propose_transfer_offer_response`, `propose_transfer_or_loan_bid`, `propose_player_transfer_status`, `get_contract_negotiation`, `propose_contract_offer`, `get_staff_responsibilities`, `propose_staff_responsibility`, `propose_staff_action`, `get_board_and_vision`, `propose_board_request`, plus `propose_player_interaction` (praise/criticise training & form, warn/discipline, hold team meeting), `manage_shortlist_and_scouting` (shortlist & scouting assignments), and `move_player_squad` (First Team / U19 / Reserves movement). All page-bound reads and person actions auto-navigate natively (`EmbeddedDataClickedEvent`, `ContextMenuSubsystem`, `BindableTextEditBox`, `FMCombobox`).
  - **Official In-Game Editor (IGE / 官方核武) — Strictly Isolated for Non-IGE Players**: `get_ige_panel_state`, `get_ige_player_hidden_profile` (exact CA/PA and 13 hidden attributes moved out of `get_player_detail` into this dedicated IGE tool), `propose_ige_edit`, and `propose_ige_quick_action` (`heal_player`, `heal_all_squad`, `remove_ban`, `set_ca_pa`, `set_finances`, `set_facilities`, `toggle_unsackable`, `move_player_to_club`, `max_morale_and_familiarity`). Strictly checks FM27's native `dashboard-hud-edit-button` / `IgeDataAvailable`, never bypasses or unlocks IGE, and degrades cleanly (`isIgeAvailable: false`) for players who do not own or enable IGE.
  - **Unemployed / Sacked Job Hunting & Manager Career**: `get_job_centre` (auto-navigates to `生涯 > 经理岗位空缺`, parses all real managerial vacancies and pressured managers, reports `isUnemployed` across both employed and unemployed navigation maps) and `propose_manager_career_action` (`apply_job`, `apply_all_jobs`, `declare_interest`, `withdraw_application`, `resign_club`, `resign_nation` with `expected_current` safety guard). `GameFlowStateSnapshot` now exposes `isUnemployed` so sacked saves stay cleanly loaded and navigable.
  - **Autonomy Policy & Auto-Checkpoints**: `set_autonomy_policy` (`assisted` / `supervised` / `full_auto`), with automatic `save_as` checkpoints before match submission/kick-off in `full_auto` mode.
  - **Media Capture & Story Chronicle (for live recall & short-video production)**: `capture_game_screenshot` (native `UnityEngine.ScreenCapture` PNG), `record_story_moment` (structured `moments.jsonl` with automatic live metadata & screenshot), `query_story_moments` (filtered list or chronological `video_storyboard` Markdown export).
  - **AI Self-Diagnostics & Bug/Feature Feedback**: `report_issue` (auto-attaches game flow state, visible UI probe, last 25 MCP tool call audit trail, `mcp.log`/`bootstrap.log`/`BepInEx/LogOutput.log` tails, and screenshot into `%LOCALAPPDATA%\FM27AiAssistant\issues\` + `INDEX.jsonl`), `get_diagnostics_bundle`.
- Extended `navigate_to_screen` with `squad`, `inbox`, `registration`, `shirt_numbers`, `transfers`, `responsibilities`, `board`, `shortlists`, `job_centre`, and `job_security`.
- Version `2.0.0`. Release build passes with 0 errors and 85/85 offline tests (`V200AutonomousAcceptanceTests` + updated `McpBridgeAcceptanceTests` + `V040AcceptanceTests`), plus Windows Steam FM27 `27.1.1.2511875` live verification.

## [1.0.1] - 2026-12-01

- Add 8 new read + propose/confirm/readback domains (40 MCP tools total, all 8 live-verified on Windows Steam FM27 `27.1.1.2511875` / Build `26797085`):
  - **Set-piece takers**: `get_set_piece_takers` & `propose_set_piece_takers_change` (`corner`, `freekick`, `wide`, `deep`, `throw`; right/left lists; `move`, `add`, `remove`).
  - **Penalties**: `get_penalties` & `propose_penalties_change` (taker order `move`/`add`/`remove` + 3 rules `allow_two_goals`, `change_already_taken`, `change_if_missed`).
  - **Captains & stand-ins**: `get_captains` & `propose_captains_change` (`set_captain`, `set_vice_captain`, `quick_pick_standins`, `add_standin`, `remove_standin`, `clear_standins`).
  - **Full-week training schedule style**: `get_training_week_styles` & `propose_training_week_style` (change an editable week's schedule style via `TrainingScheduleSelectorPopup`).
  - **Coach assignments**: `get_coach_assignments` & `propose_coach_assignments_change` (all 9 training areas with workload & lead stars; `assign`, `unassign`, `auto_assign`, `clear_all`).
  - **Mentoring groups**: `get_mentoring_groups` & `propose_mentoring_change` (`create` with 3 players, `disband`, `auto_assign`).
  - **Player trait training**: `get_player_traits` & `propose_player_trait_change` (`learn`, `unlearn`, `cancel` via `#ActionsBar`).
  - **Opposition instructions**: `get_opposition_instructions` & `propose_opposition_instructions_change` (`apply_advice`, `set_player` for marking/pressing/tackling/foot, `clear`).
- Add explicit `navigate_to_screen` MCP tool so read-only `get_*` tools never silently switch pages, while the Agent can explicitly switch to supported FM27 screens (including subtabs and matchday tabs) when needed.
- Disable the BepInEx console window (`[Logging.Console] Enabled = false` in `BepInEx\config\BepInEx.cfg`) during installation in `scripts/install.ps1` so starting FM27 from Steam no longer opens an extra terminal window.
- Version `1.0.1`. Release build passes with 0 errors and 78/78 offline tests (`V101AcceptanceTests` + updated `McpBridgeAcceptanceTests`).

## [1.0.0] - 2026-12-01

- Add read and write support for the existing tactic: `get_tactic_instructions` exposes team and player instructions with option IDs; `propose_tactic_change` stages style, mentality, team instruction, player instruction, tactic-slot switching, copying, clearing/deleting a slot and deleting a saved `.fmf` tactic file. `get_tactics` now reports all three slots and the tactic count.
- Add set-piece routine read and write: `get_set_pieces` reads the routine shown on FM27's Set Pieces page; `propose_set_piece_change` stages delivery, aim and per-place duty changes.
- Extend `propose_squad_or_training_action` with `ClearIndividualTraining` (focus, role, out-of-possession role or automatic intensity).
- Clear/deleting a tactic requires the previewed slot name, refuses the last tactic, and confirms through FM27's native `deleteTacticConfirmation` dialog. Preview keys include the tactic-slot state so a slot change returns `Stale`.
- Remove the MCP surface restriction that hid tactic-slot and team-instruction actions from external clients, allow those semantic actions over the plugin pipe, and forward the new tactic-instruction and set-piece reads over the same pipe.
- Port the relevant FM27 binding, menu, dialog and set-piece control logic from fm-cli (MIT); the notice is recorded in `THIRD_PARTY_NOTICES.md`.
- Version 1.0.0. Release build, 72 offline tests and the new tool-contract suite pass.

## [0.5.3] - 2026-12-01

- Listen on all IPv4 interfaces (`0.0.0.0:5728`) by default. Remove the LAN switch, `mcp.json`, private-address and subnet checks, Host/Origin checks, and per-peer session authorization.
- Add or update the `FM27AiAssistant-MCP` firewall rule for TCP 5728 from any address during installation, and remove the obsolete `FM27AiAssistant-MCP-LAN` rule and `mcp.json`.
- Verify local and LAN clients on Windows Steam Build `26797085` with two Hermes profiles.

## [0.5.2] - 2026-12-01

- Use HTTP for both loopback and opt-in LAN MCP connections. Enabling LAN gives clients on the selected IPv4 subnet access to the same tools through the server address.
- Keep the LAN switch and listening address on upgrade. Update the install prompt and Skills for the address-only connection.
- Verify a fresh install, local Codex connection, proposal confirmation and readback, repeated confirmation, and game-menu shutdown on Windows Steam Build `26797085`.

## [0.5.1] - Pending in-game acceptance

- Add opt-in LAN HTTPS access in the Windows MCP companion, with device tokens and separate confirmation permissions.
- Include an Agent Skill for the first connection, checking the current save, previewing and confirming changes, and reconnecting.
- Extend the maintenance Skill to manage LAN device permissions and remove its firewall rule during uninstall.

## [0.5.0] - Pending in-game acceptance

- Provide gameplay tools through one local Streamable HTTP MCP. The FM27 interface plugin starts it when ready and closes it when the game or plugin exits.
- Preview, confirm and read back each game action in the player's agent session. Repeated confirmations reuse the original receipt.
- Check the supported Steam build and file fingerprints before BepInEx initialization. Package the companion, interface plugin and loader in one Windows x64 archive.
- Remove the in-game assistant panel, model settings, coaching memory interface and proactive suggestions.
- Include a copyable installation prompt and a portable maintenance Skill for verified updates and removal.

## [0.4.4] - 2026-11-30

- Use FM27’s native controller cursor to open, operate, and scroll the assistant. Press L3 to switch between the native cursor and assistant focus while the panel is open.
- Hold R3 in focus mode to toggle the assistant where FM27 has no active R3 binding. Closing the assistant or disconnecting the controller returns input to FM27.

## [0.4.3] - 2026-11-30

- Show suggested prompts in Chat so players can send one and continue the conversation in the same tab. Open Suggestions to review proactive advice.

## [0.4.2] - 2026-11-30

- Remove the assistant's 2,048-token chat limit and show the full reasoning stream. Indicate when the model reports a truncated reply.
- Keep a response open while data is arriving. Apply the configured timeout to gaps in a streaming response.
- Fix an out-of-range selection during Backspace and Delete in the chat input. Let the Windows IME handle composition keys and reset the editor selection when replacing a draft.

## [0.4.1] - 2026-11-30

- Windows installation and loader scripts detect Steam libraries on machines with only a C: drive and accept custom game directories.
- Proactive cards stay in Suggestions. Discuss in chat opens an editable draft.
- Streaming chat preserves the player's scroll position while they read earlier messages. Scrolling to the bottom resumes following.
- Settings accept long API keys and can test the current values before saving. The model client reports rejected authentication and oversized request headers.
- Native gamepad controls open and navigate the assistant, scroll, confirm, and return to FM27.
- Persistent diagnostics identify the build and record startup, operation outcomes, and exceptions in rotating log files.
- External player lookup can verify an exact in-game name and ID through FM27 search when the ID is outside the loaded records.
- Includes the post-v0.4.0 team and individual training intensity, live substitutions, and F8 fixes.

## [0.4.0] - 2026-11-29

### Added
- **Omniscient Player Profile (FM27 `27.1.1` `SI.Bindable.PersonReference`)**:
  - Added on-demand `get_player_detail` readback for **47 explicit technical/mental/physical/Goalkeeping attributes**, **14 positional abilities**, personality, fatigue, overall injury risk, perceived potential, best IP/OOP role and transfer-value/star ranges without opening a player card.
  - Added **Settings → IGE 隐藏数据：开/关** (`EnableIgeReads`, default On). When the FM27 In-Game Editor is active, the same profile also returns **all 13 hidden attributes** (`Consistency`, `ImportantMatches`, `InjuryProneness`, `Dirtiness`, `Versatility`, professionalism, ambition, pressure, loyalty, temperament, etc.) and **exact CA/PA** (`PlayerCurrentAbility` / `PlayerPotentialAbility`). When the toggle is Off, or IGE is not installed/active, those fields are omitted and the profile degrades gracefully.
  - Verified live on FM27 `27.1.1`: 张玉宁 returned 47 explicit + 13 hidden + 14 positional attributes, CA `111`, PA `129`, `Consistency=13`, `ImportantMatches=13`, `InjuryProneness=12`; turning the IGE setting Off returned 47 explicit + 14 positional, 0 hidden and null CA/PA.
  - Added short-lived `OmniscientProfileCache` keyed by `(SaveBranchKey, PlayerId, InGameDate)` so branch switches and date changes never leak another save's profile. Hidden-attribute zeros are still treated as unknown rather than false `0/20` ratings.
- **Global Alerts Without Page Switching**:
  - Added `get_inbox_and_alerts` and `GameSnapshot.Alerts`: unread inbox/portal counts, injury list, active bans, players out on loan, development players to watch, DOF transfer targets, debts/loans, days until youth intake, players available for training, and global training-calendar sessions.
  - Read the native calendar over the next seven days, including slot indices and the game's match, travel, recovery, and rest blocks. Read current injuries with return estimates, day-based suspensions, and loan dates and report comments while outside those screens.
  - Added structured `navigationHint` objects for the few reads that still need a native screen (Recruitment, Training, Staff, Portal, Player Report); the assistant never silently switches pages.
- **Direct Native Writes**:
  - `ApplyPreMatchRole` now writes the role card's own native `PositionRole` binding with `Boolean`/`InPossession`/`TeamSelectionIndex` contexts, so a confirmed role change works without opening the tactics page; the role scope is pre-bound for one frame before writing because the binding tree needs to resolve it. Live-verified: AML slot 9 changed from `Winger` to `Inside Forward`, returned `Applied`, and the post-apply snapshot read `Inside Forward`. The old visible-dropdown path remains a fallback.
  - Confirmed team practice changes can be applied outside Training on FM27 `27.1.1.2511875`. The assistant uses the game's own session picker and confirms the updated course in the native calendar. The visible training editor remains available.
  - `propose_player_tweak` can stage applying or removing an individual match tweak for player confirmation. The native event now uses the game's live `PersonReference` from the match strip, correcting a target index of `-1`. The FM27 `27.1.1` live test verified that `KeepItSimple` queued, took effect, and was removed for Lin Liangming in slot `9`.
- **Two-Layer Proactive Advice**:
  - Added global triggers for unread inbox, injuries, bans, contract expiry and loan watch, plus on-screen triggers for a player card, recruitment list, staff database and training calendar.
  - Added a dedicated **Suggestions** tab, a chat-top unread banner, and a numeric amber edge-handle badge (`99+` cap). Unread is cleared only after opening the Suggestions tab; opening the drawer no longer hides pending advice.
  - Proactive summaries now include hidden-attribute risk notes (injury proneness, consistency, big matches, pressure, professionalism, temperament) when those values are actually available.
- **Tests & Live Verification**:
  - Added 15 `V040AcceptanceTests` covering omniscient profiles, IGE CA/PA degradation, navigation hints, role proposals, individual tweak target and duplicate checks, proactive triggers, hidden-risk summaries, squad summary compaction, and cache isolation.
  - Release build completed with zero warnings and errors. All **56 tests passed**.
  - FM27 `27.1.1.2511875` live diagnostics added: `GET /diagnostics/omniscient`, `/diagnostics/alerts`, `/diagnostics/screen-context`, `/diagnostics/role-options`, `/diagnostics/person-raw`.

### Fixed
- Keep the AI Assistant handle on the game's visible right edge as the window resizes, fit the open drawer to the available space, and make the unread badge part of the clickable handle.
- Keep suggestions received while the assistant is closed when opening the drawer after loading a save. Each suggestion can open the conversation with a draft follow-up, and proposals retain their Confirm & Apply controls.
- Fixed the edge-handle unread badge being embedded in the vertical handle text and capped at 9; it is now a separate rounded badge with a `99+` cap.
- Fixed the assistant drawer being covered by/pushed outside FM27's multiple full-screen `UIDocument`s: the overlay now uses its own `Fm27AiAssistantOverlayDocument` with a high sorting order and is constrained to the visible game window. Four tabs (Chat / Suggestions / Memory / Settings) render as a 2×2 grid and stay fully visible.
- Fixed negative FM27 fatigue binding values being reported as negative percentages.
- Recognize the training calendar for proactive suggestions, and expire queued screen suggestions when the relevant page is left.
- Keep the full text of inbox headlines containing game entity links.
- Removed the development-only role-write HTTP diagnostics. Role updates use proposals with confirmation and readback.

## [0.3.0] - 2026-11-29

### Added
- **Dual-Layer Coaching Preferences (Global `AGENTS.md` + Per-Save Override)**:
  - Added `GlobalPreferencesStore` managing `%LOCALAPPDATA%\FM27AiAssistant\AGENTS.md` with atomic writes, structured `## Coaching Preferences` rule upsert/delete, `## Notes` append, full preservation of custom Markdown sections/comments, and prompt excerpt budgeting.
  - Added `SaveMemoryDocument.SaveNotesMarkdown` for branch-isolated per-save free-form notes.
  - Extended `get_save_memory` and `update_save_memory` (`scope = "global" | "save"`, `operation = "set_preference" | "remove_preference" | "append_note" | "upsert_watch"`) with explicit user-intent guards, allowing global `AGENTS.md` writes even on the Main Menu while strictly isolating save-scoped preferences by `SaveBranchKey`.
  - Enforced **per-save overrides global** precedence on conflicting topics across Agent prompts and proactive advice.
- **Redesigned Memory Tab (Tab 2) & Preferences Endpoints**:
  - Rebuilt the **Memory** tab into a vertical 3-row input card (scope toggle `[This save]` / `[Global AGENTS.md]` + collapsible raw `AGENTS.md` Markdown editor) above a dark scrollable 5-card layout (**Global `AGENTS.md`**, **Current Save & Preferences**, **Applied Actions & Readbacks**, **Youth / Loan / Contract Watchlist**, and **Proposals & Rolling Summary**) with per-rule Edit / Delete (`×`) buttons and empty/loading states.
  - Added localhost diagnostic endpoints `GET /preferences/global`, `POST /preferences/global`, and `POST /preferences/delete`.
- **All-Stage Proactive Advice Engine & One-Click Confirm Toast**:
  - Added `ProactiveTriggerEngine` and `ProactiveAdvisorService` defaulting to **`ProactiveAdviceMode = "all"`** (live match score changes, red cards, half-time, dugout hints, second-half fatigue drops, yellow-card pressing risks + pre-match lineup risk, double-gameweek training alerts, and post-match summary ready), with fingerprint deduplication, priority cooldowns, configurable `ProactiveThinkingMode` (`off` / `low` / `high` / `max`, default `off`), and deterministic offline fallback.
  - Added right-edge handle unread amber badge (`●N`) and translucent `340px` hover-pausing toast card (`12s` auto-hide) with inline **Confirm & Apply / Open Chat / Dismiss**, plus in-chat proactive cards and Settings controls (`ProactiveAdviceMode`, `ProactiveThinkingMode`, `ProactiveToastEnabled`).
  - Added localhost diagnostic endpoints `GET /proactive/status`, `POST /proactive/trigger`, and `POST /proactive/dismiss`.
- **FM27 `27.1.1` Live Match & Recruitment Readback Improvements (WP4)**:
  - Added `GameMatchPlayback` live bottom-strip player readback (`HasLiveLineupReadback`, `SubsRemaining`, real-time match `Condition`, match yellow/red cards from `MatchFrame.CommentaryEvents`, and split `ActivePlayerTweaks` / `PendingPlayerTweaks` so individual tweaks no longer pollute team tweak lists).
  - Added visible-table recruitment readback in `GameStateReader` for Player Database (`.playertable*.Items.*`, decoding position masks and preserving transfer/wage ranges & un-scouted markers) and Staff Database (`.nonplayertable*.Items.*`, reading same-line rendered cells to preserve word-granularity ratings such as `极差` / `合格` / `良好`).
  - Added gated `ApplyPreMatchRole` and `TogglePlayerTacticalTweak` plugin executors (keeping unverified match actions off the Agent tool schema until fully verified in-game).
- **Expanded Automated Tests**:
  - Expanded test suite from 22 to **41/41 passing tests** (`GlobalPreferencesStoreTests` + 10 tests in `V030AcceptanceTests` including live DGX proactive match proposal generation).

### Fixed
- Fixed Tab 2 (`Memory`) horizontal crowding, label clipping, vertical key-field compression on loaded saves, and blank screen on initial switch or branch change.
- Fixed live match player tweak readback leaking into `PendingTeamTweaks` and fixed static 100% squad condition masking real live match fatigue.

## [0.2.0] - 2026-11-29

### Added
- **In-Game ReAct Agent (OpenAI Streaming Parallel Tool Calling)**:
  - Added streaming & non-streaming OpenAI `tool_calls` orchestration in `OpenAiCompatibleLlmClient` and `AssistantSession` (up to 6 rounds normally, 4 during live matches), with automatic fallback to legacy grounded prompt mode (`AgentMode = "auto" | "tools" | "legacy"`) for models that do not support tool calling.
  - Added **15 Agent Tools** (`get_tactics`, `get_squad`, `get_player_detail`, `get_opponent_intel`, `get_schedule_and_standings`, `get_live_match_state`, `get_training_overview`, `get_staff_and_finances`, `get_scouting_and_registration`, `get_save_memory`, `load_skill`, `propose_live_tweak`, `propose_setup_wizard`, `propose_squad_or_training_action`, `update_save_memory`) with per-turn snapshot caching, result size budgeting, and strict read/write boundaries (write tools only stage proposals; never mutate FM27 silently).
  - Added **6 Built-In Bilingual Coaching Skills** (`new-save-onboarding`, `prematch-prep`, `live-match-director`, `training-load-manager`, `squad-and-contracts`, `postmatch-review`) plus user-extensible Markdown skills in `%LOCALAPPDATA%\FM27AiAssistant\skills\*.md`.
- **Streamlined 3-Tab Native UI & In-Chat Confirmation Cards**:
  - Removed the redundant **Preview & Confirm** tab; the drawer now has **3 clean tabs**: **Chat**, **Memory**, and **Settings**.
  - Added real-time SSE streaming for thinking (`reasoning_content`) and replies, live tool-call progress capsules, collapsible tool traces, native Markdown rendering, wide/standard drawer toggle, Enter-to-send, and interactive in-chat **Confirm & Apply / Recheck / Cancel** proposal cards.
- **4-Layer Context Management & Fast Light Header**:
  - Added lightweight FM27 world header (`< 10ms` cold / `~0.35ms` warm), history compaction, in-chat **New Chat** reset with live token meter, and automatic background rolling conversation summarization.
- **Verified FM27 `27.1.1` Global Bindings & Write Executors**:
  - Added global cross-screen bindings for squad, tactics (11 starters with decoded positions & localized In/Out-of-Possession roles + 9 bench), next opponent intel, upcoming schedule/standings, last match report, club finances, and staff department gaps.
  - Added confirmed in-game executors with readback verification for **Tactics & Set Pieces Setup Wizards**, **Team Weekly Training Calendar**, **Individual Training Focus**, and **Live Match Tactical Tweaks** (enable, pending/active detection, stale-score guard, and cancel/disable).
  - Identified saves directly by FM27's actual loaded save file for strict same-club multi-branch isolation.
- **Diagnostic Endpoints & Tests**:
  - Added `GET /agent/tools`, `GET /agent/skills`, `GET /context/stats`, and `POST /chat/reset`.
  - Expanded automated test suite to **22/22 passing tests** (including 7 Agent tests and live DGX tool-calling smoke verification).

### Fixed
- Fixed `FM.UI.TacticalTweak` `byte` enum resolution in `GameStateReader.NormalizeTweakId` (preventing `ArgumentException` when reading active/pending live tweaks) and generic `Enum.GetName` for role codes.
- Fixed `TacticPendingTweakOps` operation kind lookup to read FM27's native `TacticTweakPendingOpKind` field (`0=None / 1=Apply / 2=Remove`).
- Fixed `TrickleDown` keyboard interception preventing typing in input fields and cleaned CJK zero-width spaces (`\u200b`).

## [0.1.1] - 2026-11-28

### Added
- **Full English & Simplified Chinese Support (`Auto` / `中文` / `English`)**:
  - Added `AssistantLanguage` resolver (`auto` follows FM27's live display language; manual override available in-game in **Settings** with immediate live UI update and no restart required).
  - Full English and Chinese localization for system prompts, stage-aware recommended prompts, LLM client status/error messages, offline fallback messages, and all 4 in-game UI tabs.
  - Added complete English documentation ([README.en.md](README.en.md)) linked with [README.md](README.md).
- **In-Dialogue Recommended Conversation Cards**:
  - Moved stage-aware recommended prompts directly inside the chat dialogue scroll view as full-width clickable cards that immediately send and start the conversation.
- **In-Game Check for Updates & Safe One-Click Update**:
  - Added `ReleaseUpdater` (`GET /update/check`, `POST /update/apply`) plus **Check Updates** & **One-Click Update** buttons in **Settings**.
  - Downloads `plugin-only.zip`, verifies `SHA256SUMS.txt`, backs up previous DLLs, and arms a non-destructive Windows deferred swap helper that applies cleanly when FM27 exits (never force-killing the game).
  - Added standalone `scripts/update.ps1` bundled inside every Release archive.

## [0.1.0] - 2026-11-28

### Added
- **Core Domain Library (`Fm27AiAssistant.Core`)**:
  - Configurable OpenAI-compatible / LAN DGX client (`BaseUrl`, `Model`, `ApiKey`, timeout, 4-level thinking mode `off`/`low`/`high`/`max`, round-trip latency tracking, offline graceful fallback).
  - Save-branch-isolated memory store (`SaveBranchKey` per club + save file + branch fingerprint) persisting preferences, confirmed plans, applied actions, pending proposals, and youth/loan/contract watchlists.
  - Domain analyzers for all first-version pillars: pre-match planning (IP/OOP roles, opponent missing-intel markers, fitness/eligibility guards), live match tweaks & cancel proposals, double-gameweek training conflict checks (preserving match & recovery slots), player role fit & scout-masked attribute range preservation, staff gap analysis with textual/numeric granularity, post-match unified timeline with concurrent confounding event markers, and youth/loan/contract tracking.
  - Stage-aware dynamic conversation recommender (`StagePromptRecommender`) with configurable count (`0..8`) and one-click chat start.
  - State-guarded `ActionExecutionEngine` enforcing player confirmation, save-branch checks, live match staleness detection (`Stale`), partial-apply halting (`PartialStopped`), and unverified toggle readback protection (`Unverified`).
- **FM27 BepInEx 6 IL2CPP Plugin (`Fm27AiAssistant.Plugin`)**:
  - Native in-game Unity UI Toolkit overlay with FM27 CJK SDF font support (`NotoSansSC-Regular SDF` + Windows Microsoft YaHei fallback).
  - Slim vertically draggable right-edge handle (`28×96`, persisted position, `F8` toggle) that stays clear of FM27's top bar and Continue button.
  - Four in-game tabs: Chat (with per-turn thinking mode switcher & stage-based one-click recommendations), Preview & Confirm, Save Memory, and Model Settings (password-masked API Key, configurable recommendation count, generic Test Connection button).
  - Live FM27 `27.1.1+2511875` state reading, entity-link metadata stripping, `ToggleTacticalTweakEvent` execution + readback, and localhost-only diagnostic HTTP bridge (`127.0.0.1:5727`).
- **Packaging, Scripts & Tests**:
  - 9 xUnit automated tests (covering all 7 acceptance criteria + stage recommendations + optional live DGX test).
  - End-user Windows `install.ps1`, `disable-mod.ps1`, `enable-mod.ps1`, `deploy-plugin.ps1`, and `scripts/package-release.sh`.
