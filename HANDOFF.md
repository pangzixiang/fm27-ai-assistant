# 开发交接

## 2026-12-12 v2.2.30 实况阵容、对手指令和比赛日切槽

- 工单 `8099379b93`。阵容条可在球衣号码前后显示额外数字 1，旧解析器把它当成评分而丢弃整行。用 02-08 和 02-13 上报前后的 13 条不同原文回放，全部恢复姓名、球衣号、评分。回归测试覆盖迪亚洛槽 7 的换人、微调以及相邻槽拒绝。底栏缺少原生换人数据时可打开场内战术表，仍需原生选项和回读。02-26 第 74 分钟的提案已通过槽位校验，失败位置在原生菜单，不能据此断定同为缺行。
- 141 的 Steam FM27 27.2.0.2531741 格拉纳达独立副本。第 1 分钟用克雷斯波换下奥拉巴列塔，确认面板后第 6 分钟回读 AMCL 槽 9、已使用 1 次、无待换，原提案 `4983e7189c` 从 PendingInGame 转 Applied。实测为 binding 路径，同样伤情与底栏缺菜单时自动打开面板仍待自然复验。
- 工单 `fca283b74a`。对话下拉选择与标准按钮共用工具动作过滤。副本给奥维多三人设置经常逼抢，批次 `92771790d8` 三项 Applied，仍在战术页时对话为空、无阻塞。直接推进停在真实发布会邀请，处理后到 2032-02-29 比赛日。
- 工单 `b564c995e0`。日常与 PreMatchLineup 的 3→1→3 均成功，原赛前故障未复现。实测赛中 3→2 后原生面板显示槽 2、已无待生效，旧逻辑仍报槽 3，原回执 `05e8a65861` 变为 Unverified。改为核对面板当前选中项和本场战术，待生效期间不提前报告成功。
- 最终提交 `c7c4367`，远端标签 `v2.2.30` 已核对。第二次冷启动相同副本，赛前 `06f0082388` 从槽 3 切到 1。赛中从 1 切到 2（4-2-3-1）再切到 3（5-2-2-1），`5dd56c73a4` 和 `f8883d81f4` 均先 PendingInGame，分别在 3′ 和 7′ 回读 Applied。关闭面板的实时数据、重开面板后的战术概览和原生选中下拉一致。7′ 提交迪亚洛（本场槽 4）EaseOff 和同组换人，10′ 读回微调 Active、克雷斯波在槽 9，两份提案 `ee78a37684` 和 `34b9cf6ff6` 均 Applied。
- Release 零警告零错误，745 项离线测试通过。两套互操作程序集审计零未解析引用。两份本地 ZIP 的 SHA-256 与压缩包完整性检查通过。141 五个部署文件与安装包一致。未上传发行资产，未使用截图或读图。Hermes BUGS.md 已移除三条工单并补充使用方式，原文保存在容器 `/opt/data/profiles/fm27/backups/bugfix30-20261212073001`。
- 141 Steam Build 27154886 已回载格拉纳达 2032-02-28 正式分支，Daily、Portal、full_auto、赛前自动存档关闭。正式文件与通用覆盖备份 SHA-256 均与维护前相同，备份在 141 临时目录 `fm27-fix30-before`。测试副本和临时启动任务已移除。原会话第 339 轮在维护前已结束，本次没有启动下一轮或推进正式档。

## 2026-12-12 青训中心、球员培养复查和董事会目标

- `abe4f30` 修复梯队名单与详情，`a2c81fe` 接入青训中心、董事会要求、Hermes 复查及 Windows 技能文件，已核对远端 main 和标签 `v2.2.29`。两份本地安装包通过 SHA-256 与 ZIP 完整性校验。未上传发行包。
- 141 通过 Steam 正常启动 FM27 27.2.0.2531741，先用独立测试档验收，再冷启动回正式分支，核对正式存档与覆盖备份的 SHA-256 未变，移除临时副本，恢复 full_auto 与原赛前存档设置。青年队默认读取与按 13 人翻页都得到相同 55 个不同编号。52 有潜力评价、47 有到期日，首尾球员可按编号读属性。正式档一队 27、预备 0，外租提醒 6。Windows 维护清单补齐以前漏装的技能，27 个受管文件已与完整包逐一比对一致。未改 PowerShell 执行策略。
- Orange Pi `/opt/fm27-career-archive` 网页与采集镜像标记 a2c81fe，导入服务、采集代码、网页和二进制散列与本地一致。网页所有者接口、项目 COACHING 和 ACADEMY 快照与 PostgreSQL 内容一致，匿名 API 为 403，外网入口跳转登录。2032-01-30 格拉纳达有 64 名跟踪对象，55 名青年队均有详情采样，57 人年龄不超过 21 岁。赫罗纳一战有一次 34→0→36 的时钟跳变，凭相同球员编号及比赛统计排除异常点，复得佩雷兹 49 分钟采样下限。
- 已核对聘任函预算、老将合同、保级与杯赛条款，愿景列表为空时标示旧来源需复核。董事会总体满意仍单列年轻签约不满。项目 AGENTS、两个配置 SOUL 及生涯、阵容、MCP 技能已同步，保留原有本地定制，用实际账号核实 12 个主题、日期阻断和临时目录登记去重。已请求刷新两个配置的提示，管理 CLI 有 pnpm 不同步提示。原会话重载 MCP 后未启用截图或读图，代次 325 已恢复，原生核实存档、读取新简报和 academy.md，实际执行 board、results、plans 查询，并核实实时愿景与信心、两人详情和注册情况。4 次一周考察有提交回执，需看后续确认框和报告，不计为签约。
- 暂停维护前，上一代次更新赛后 STATE 的命令审批超时，Hermes 在收到停止指令前经文件补丁更新了记录。没有代批或降低审批设置，已核赛果、日期、下场安排和存档。补充审批受阻或超时立即停止且不得换工具绕行的指令。尚未以真实拒绝场景验证，属于行为约束。
- 通过 736 项离线 .NET 测试、两套游戏程序集引用审计、57 项档案 Python 测试、5 项轮换测试、7 项前端测试、4 项 Rust 测试、Ruff、Clippy 和构建。正式与预览数据在 Chromium 6 个宽度检查导航、青训 12 栏目、筛选、翻页、球员详情和溢出。长期反馈用隔离数据验证，仍需等真实培养选择、30 个游戏日及后续样本。入营、外租效果、青年签约和董事会评价改善尚未证实。
- 如需回退先保存暂停并保留新记录。Orange Pi 原文件及 Hermes 配置备份在 `/opt/fm27-youth-Iu38k8XD/before`，旧镜像标签 `before-youth-iu38k8xd`。141 存档备份位于临时目录 `fm27-youth-before`，不要覆盖后续正式进度。

## 2026-12-12 九项执教分析与 Hermes 决策复查

- `d8147e2`、`b8788d0` 已推送并核对远端 main。助教分析增加「深度分析」，含对手备战、临场指挥、战术排行、训练趋势、出场公平、球员成长、引援复盘、更衣室与执教趋势。用正式比赛的实况变化、已读报告和已核个人训练回执。采集器空闲时补读轻量对手情报，保留同一分钟的人员、位置和心态变化。观察口径及缺失限制见 `integrations/career-archive/README.md`。
- `COACHING.md` 和 `COACHING.json` 与网页共用快照。两个 Hermes 配置都已更新生涯、战术技能和 SOUL 接班段，正式工作区 AGENTS 已同步。由各自运行账户调用 skill_view、加载上下文，逐项读通九个主题，验证客场落后筛选和过期拒绝。在临时目录演练脚本登记与去重，未向正式项目登记选择。已请求原会话下轮刷新提示，CLI 有容器 pnpm 同步警告，两个刷新请求均已接受。未重启共享网关或推进游戏。
- Orange Pi 网页与采集镜像为 d8147e2，导入文件与本地散列一致。第一次实库演练发现 PostgreSQL LIKE 占位符错误，已改为绑定参数，导入连续成功。正式接口与本人工作区 JSON 逐项一致，九条建议均在简报。21 场、27 人逐一回读，98 次变化有 27 次具备前后段、8 次无干扰标记，正式决策登记为零。Chromium 六种视口覆盖九个主题、筛选、原有导航与跳转，无溢出或脚本异常。匿名接口拒绝，公网未登录为 302。50 项 Python 档案、5 项轮换、4 项 Rust、7 项前端测试及 Ruff、Prettier、构建通过。未用图像读取，未从玩家手机实测。
- 回退前核对新增记录。旧文件、配置原件在 `/opt/fm27-review-r7H79m3b/before`，旧网页及采集镜像的标签均为 `before-review-r7h79m3b`。保留历史与玩家文件，回退后停止引用新增简报和脚本。下一轮核查 Agent 实际选择、游戏回执和后续联赛或训练周报，样本不足不得判断优化成效。

## 2026-12-12 网页助教分析与当日球员档案

- `958816f` 已推送并核对远端 main。首页新增三个摘要入口，`/fm-career/?view=coach` 提供比赛表现、选人与轮换、训练反馈。可从时段追到比赛复盘、从位置或投诉追到球员。球员页按编号读取当日信息，覆盖尚无月度记录的球员。导入器与简报共用校验和样本，由只读 API 核对分支、球队、日期，详细口径见 `integrations/career-archive/README.md`。
- Orange Pi 先只读对比新旧简报，当前正文一致。更新两个宿主导入模块，在回环预览端口验证后将同一镜像发布到 9157，未重启采集器，未向游戏发操作。部署文件散列与本地一致，导入定时器连续成功，预览容器已移除。回退时核对后续变更，旧文件在 `/opt/fm-assistant-page-2mV5D28O/before`，旧镜像为 `fm27-career-archive-archive:before-coach-2mv5d28o`。未改表结构。
- 41 项 Python、4 项 Rust、6 项前端测试及 Clippy、Ruff、格式、构建检查通过。正式服务验证 11 个主接口、详情、身份拒绝和首页摘要。当前 21 场联赛逐场核对分支、球队与日期，27 名球员逐一核对本人资料和反馈。Chromium 用正式响应测试 320–1440 像素六种视口，覆盖入口、时段、返回、筛选、缺档、个人训练和既有流程，无溢出或脚本报错。外部无会话访问为 302，未从已登录手机实测。未使用截图或读图。后续待自然推进验证新反馈和新比赛更新。

## 2026-12-12 执教简报、阵容适配与训练反馈

- `b0ec6e3`、`56eea62` 已推送核对 main。采集端仅在日常空闲轮询时分开读训练、名单和战术，按分支、日期和阶段复查。导入器从 Hermes 已读的指定中文训练模板提取分类与姓名，按消息编号去重。生成项目内 `COACHING.md`，复用正式场次和对应实况，按主客方向统计射门、射正、xG、分时进失球与上场分段变化。匹配同分支球员档案和较新的阵容评估。支持的范围、缺数与日期限制见 `integrations/career-archive/README.md`。
- 更新四个 Hermes 技能、轮换提示及发行脚本。保留玩家指定阵型选项，核对中前腰、边锋、后腰、翼卫与连带调位。训练区分 oop、role、focus 和 intensity，保护恢复与赛前安排，按后续反馈验证。原正式配置中生涯和战术主文件逐场扩写至约 95 KB，含将无球反馈一律清附加专项等失效经验。两个 profile 已同步托管正文与引用，正式 profile 保留连接排障补充和可写玩法笔记，已备份后整理旧经验与活跃项目，未改玩家 GOALS。本人阵容与转会接口核对同日十一人评估。两个配置已通过 skill_view，已请求下次继续原会话时刷新系统提示。未触发 Hermes 推进。
- Orange Pi 已更换采集容器和宿主导入模块，四个部署文件逐一核对，导入定时器连续执行成功。上线后核实三类当日快照、近八周五封去重反馈和两人无球项为空，21/21 场联赛时间线与赛果相符。确认同日档案修正早先采样的熟练度。网页十个主接口与详情、权限拒绝验证通过。回退时使用 `/opt/fm-coaching-3IyiOG6d/before` 和 `fm27-career-archive-collector:before-coaching-b0ec6e3`，容器内技能与项目原件在 `/opt/data/profiles/fm27/backups/coaching-b0ec6e3-c8ri6i7w`，恢复前核对后续增量。
- Windows 141 正式分支 FM27 27.2.0.2531741、MCP 2.2.28，只读取文字与业务数据。核实前后为同一分支、日期、Daily、Portal 和状态版本，无游戏写入。738 项 .NET、40 项档案、5 项轮换测试、Python 变更检查、项目初始化与引用检查通过。未改 Windows 插件。下一轮检查 Agent 实际加载与选人，下两次报告核同人同原因复发，后续可比比赛核机会与失球时段。效果尚未实战验证。

## 2026-12-12 生涯档案 502 修复及 PostgreSQL、Rust、React 切换

- `ba11e9a`。Orange Pi 日志显示战术、转会、故事返回 502。原只读镜像在操作记录排序时复现 SQLite 错误 6410 `SQLITE_IOERR_GETTEMPPATH`，决策、操作也受影响。旧库完整性正常。先指定私有临时目录并拆出故事查询，实测旧站 10 个主页面恢复。此版及原采集镜像保留标签 `sqlite-ba11e9a`，旧部署目录在 `/opt/fm27-career-before-pg-20261212`。
- 按玩家要求迁移。应用 `04dbae0`，server-config `b82b4a87`，两个远端 main 均已核对。Orange Pi 的 `/opt/fm27-career-archive` 使用 ARM64 Rust/Axum、React 19 和共享 PostgreSQL 17.11 的独立 fm27_career 库。网页、采集容器及 15 秒一次的导入任务均使用本机套接字。Python 仅保留数据采集和导入任务、迁移及离线测试。Hermes 自有会话库仍只读。原 HTTPS 8443 的 /fm-career/ 入口和 Pocket ID 登录保留，未开放数据库端口。
- 首次在隔离模式演练整库迁移、导入、目标保存及冲突。正式切换前 141 Steam Build 27154886，游戏已回到日常界面。08:04:23 至 08:04:30 暂停旧服务并启动新版。最终 4 个分支、10807 条记录、73 次比赛、15 条历史摘要、78 条元数据及 0 条目标编辑逐行一致，比赛重算一致，71 场正式赛果。核对最后一场皇家桑坦德竞技 2–1 格拉纳达（2032-01-26）。游戏和正式目标未改，采集连接时间已推进，定时导入连续成功。网页、脚本、样式和二进制与构建一致。
- 28 项 Python、2 项 Rust、4 项前端测试，Clippy、格式及差异检查通过。本人请求静态资源及十个主页面的接口返回 200，五个受影响接口两轮并发通过。73 个比赛、81 个球员、16 个任期和赛季组合各自的赛季、董事会及积分榜，共 202 个详情请求通过。用正式接口响应在 Chromium 测试六种宽度（320–1440px）的导航、详情、搜索、分页与战术切换，无布局溢出或脚本异常。缺少代理凭据或身份不符时拒绝访问。公网无会话访问返回 302 登录，未从玩家已登录的手机复验。未使用截图或读图。
- 迁移前备份 `/var/lib/fm27-career-archive/before-pg-vdw_ae_h.sqlite`。迁移后 `/var/backups/server-maintain/fm27-career/cutover-20261212-0805.dump` 已核对 6 张数据表并完整读档，两份权限均为 0600。演练模式已清理。正式库已恢复写入，回退前需先核对切换后的增量。构建、部署及验证方法见 `integrations/career-archive/README.md`。下一场完整比赛可继续核对新版的实况采集、保存回执和正式赛果。

## 2026-12-11 v2.2.28 原生表格整行读取与停用截图

- 新增通用行快照与表格滚动。141 的 FM27 27.2.0.2531741 独立测试存档实读职员招募 20 行、一线队 22 行、战术 19 行。职员按自由身和目标工作组合筛得 4 人；翻页从行 0–19 到 16–35，再返回表首。仅有图标且无原生文字的单元格保留空值。
- MCP 已移除截图工具。实机调用旧名称返回 Unknown tool。高光与报障使用文字。Hermes 原会话重新连接后工具清单含 get_screen_snapshot 与 scroll_screen_table，无 capture_game_screenshot 和 vision_analyze。
- Release 构建零警告零错误，734 项测试通过，新旧游戏程序集审计各为 0 个未解析引用。141 的五个部署文件与发行包散列一致。
- Hermes 第 272 轮先保存格拉纳达 2031-07-14 正式档并暂停。验证完成后从 Steam 冷启动回载正式分支，核对正式档与覆盖备份散列、恢复 full_auto 并移除测试副本。第 275 轮已调用 get_status 和 get_game_flow_state 继续执教。

## 2026-12-11 v2.2.27 解约、合同占位日期与已安排转会

- 工单 `d9a9ec2e61`。维护前 Hermes 原会话第 271 轮已亲自存档并暂停。格拉纳达正式档 2031-07-13，173711491 字节，落盘 00:35:59 UTC。
- 一线队使用真实合同到期说明，过滤 1900 年占位日期。解约操作核对当前阵容 ID、全名、原生经理菜单和确认弹窗。只有读回球员离开阵容且同一 ID 成为自由球员才报告已完成。未来转会导致解约、挂牌不可用时返回具体原因。
- 141 的 FM27 27.2.0.2531741 独立副本。克西里韦利亚（67185037）的合同页显示全职每月续约合同、到期日无、周薪 €1.05 万；转会页显示费萨里、合同结束、€0、2031-07-22，姓名查询读回 hasFutureTransfer=true。解约、协商解约、挂牌均 Rejected，submittedToGame=false。该笔转会的实际离队留待正式生涯届时回读。
- 对照同一副本内的马尔科·贝利施（43272464），回执 `ebb28f3325` 通过普通解约菜单，游戏显示 €85 万赔偿及 €8750 佣金。07-14 独立搜索证实为自由球员，原提案从 PendingInGame 更新为 Applied。734 项离线测试通过，两版游戏程序集审计无未解析引用。
- 141 五个部署文件散列与最终包一致。Steam 冷启动回载 07-13 正式档，确认 full_auto 和关闭赛前自动检查点；正式文件与覆盖备份散列均与维护前一致，测试副本已移除。Hermes 原会话第 272 轮已实际启动并调用 get_status、get_game_flow_state。

## 2026-12-11 v2.2.26 职员检索与雇佣接洽

- 工单 `c167adaf5e`。职员招募页的就绪状态与筛选结果分别读取。姓名查询使用原生人员搜索，雇佣提案以唯一全名、人员 ID 和对应菜单发起接洽。
- 141，FM27 27.2.0.2531741，格拉纳达 2031-06-08 独立副本。搜「阿莫尔」返回安东尼（67006081）和本（2000312510）；无匹配查询返回页面已打开、0 人。雇佣回执 `af275072dd` 为 Applied，游戏进入安东尼本人的合同会谈。他表示刚签新约，拒绝加盟。Hermes 活跃工单已清除。
- Release 构建零警告、零错误，725 项离线测试通过，两版游戏程序集均无未解析引用。141 的五个部署文件与发行包散列一致。Steam 冷启动恢复格拉纳达正式档及 full_auto，关闭赛前自动检查点。正式档与覆盖备份 SHA-256 均与维护前一致，已移除临时测试存档。

## 2026-12-10 v2.2.25 替补登场后重伤离场

- 工单 480ac0ccaa。格拉纳达客战马德里竞技第 50 分钟，半场上阵的所罗门·安布罗瑟被强制移出场上名单。实时名单只剩十人，中锋前移一行，赛前名单仍将伤员列在替补席。旧版通过赛前首发 ID 查找伤员位置失败，比赛反复要求补位。
- 在原比赛战术表的安布罗瑟行换上原会话指定的尼古拉斯·阿里亚斯，读回左边锋和场上十一人。Hermes 原会话完成比赛、赛后工作，于游戏日期 2031-01-05 保存并暂停，马德里竞技 3–2 格拉纳达。正式文件及通用覆盖备份分别留存并核对。
- 新版优先读取伤员所在战术行的原生位置。缺少原生位置时，核对其余十人的姓名和阵型位置，确认唯一空位，再结合伤员身份和强制离场事件或伤标识别。用本场第 50 分钟的真实数据回放，识别安布罗瑟的左边锋槽 9，拒绝中锋槽 10。725 项 .NET 测试通过，两版游戏程序集审计均无未解析引用。新版本的下一次自然伤停换人仍待实机复验。
- v2.2.25 已安装在 141，五个部署文件与发行包散列一致。从 Steam 冷启动回载正式档，读回格拉纳达 2031-01-05、同一赛果、正式分支可写和 full_auto；正式档与通用覆盖备份的 SHA-256 分别为 565C25C5D6635BB1F653E030A5062D8AB36667B4E1D09C3F09CB90B120DA72F3 和 85A1F9F268C133A5A0380644B7B96210DC2986CEA3E8283ABCE164515652DEFE，均与赛后维护前一致。已向 Hermes 原会话提交恢复执教指令。

## 2026-12-10 v2.2.24 比赛内两阶段职责

- 工单 28c40fc961。旧助手在赛中提前拒绝 set_role。提案现在绑定当场比赛、场上槽位及球员 ID，执行时从比赛战术表的同名唯一行、对应的有球或无球列选择原生菜单选项。navigate_to_screen(tactics) 在比赛中可打开该面板。面板打开时 get_tactics 显示原生表内的当前职责。存在弹窗时先回应，再确认生效。
- 141 Steam Build 27154886，格拉兹风暴对柏林赫塔的独立友谊赛副本。第 7 分钟左边锋约瑟普·布雷卡洛从边锋改为内锋；第 12 分钟无球改为边锋，有球保持内锋。两次均由 PendingInGame 后回读 Applied，核对了原生表对应行、列和 MCP 概览；无球请求内锋在写入前失败。724 项离线 .NET 测试通过，发布包五个部署文件散列一致，两份 Steam 互操作程序集均无未解析引用。
- 正式文件为格拉纳达 2030-12-08，维护前 SHA-256 为 0739B3B9E4976D7757DFB0607C1A56A51D29D589041E14CE8EC461718DF3A830。原件另有相同散列的保护副本。FM 在测试副本上保存时轮换了整个 games 目录共用的 last save overwrite backup.fm。维护前该备份为 168749592 字节（05:01:56 UTC），已检查可访问的磁盘、Steam 目录与系统快照，未找到同一版本。以后在同一 games 目录内进行保存测试前，也需备份通用轮换文件。

- 从比赛中直接触发载入后，游戏仍在测试分支；经 Steam 冷启动从主菜单正式回载，读回格拉纳达 12-08、经理中心、可写、full_auto、关闭赛前自动检查点。正式文件 SHA-256 与维护前一致，已移除本次测试存档，Hermes 原会话第 219 轮已启动。

## 2026-12-10 执教档案换队同步与董事会期望

- 游戏换队到格拉纳达后，工作区在赛后才登记新分支。旧导入游标已越过该分支的回执，缺少保存凭据；另有 STATE 缺少 season，导致当前任期也未出现在首页。导入器按已登记分支重放相关会话的公开工具回执；首页显示当前球队、游戏日期与赛程，战术页也读取独立的两阶段阵型字段。
- 董事会页从聘任函和愿景回读归档目标，按来源、任期与赛季显示。已回补 2030-12-05 格拉纳达聘任函 1033120，核实预算、两项老将合同期限、西甲保级和国王杯目标。Orange Pi 本人视图核对首页、赛季、战术及董事会页，12-08 奥维多 2-3 格拉纳达已凭保存回执计入正式赛果，并补回 80 条游戏操作记录。26 项归档测试通过。

## 2026-12-10 按阵型评估深度与引援

- 新增 `fm27-squad-planning`，通过生涯接手/备战和战术技能触发。脚本按球员 ID 对十一对有球/无球职责做独立席位匹配，逐人模拟缺阵后的连锁调位，输出同分支报告。各缺口记录队内与外部方案、成本、证据、待查事项和下一步。两个实际 Hermes profile 的技能、引用及入口经 skill_view 核对，脚本散列与仓库一致。
- Orange Pi 私人档案从项目 reports/recruitment 读取同分支、球队、截至当前游戏日的报告，球员页显示两阶段职责、可行十一人和共用人选，转会页对照方案并给出取舍。无业且无上任分支字段时，只展示同根生涯、上任球队、截止日之前的历史报告。已核对正式页面服务返回的 HTML、手机和桌面交互。
- 里昂历史评估放在受保护工作区；使用 11-01 名单（27/27）、11-01 至 02 的 27 份球员档案、11-15 两套完整战术回读与结档笔记。历史名单以两阶段位置熟练度均至少 15/20 作为初筛，外租、报名待核实者不计入。新生涯按实际证据筛选。正式项目已继续无业求职；本次未操作游戏或报价。归档 25 项测试与三个技能格式检查通过，独立模拟测试覆盖共用左后卫、双后腰缺人及青年递补。

## 2026-12-10 v2.2.23 有球与无球职责

- 工单 `4e3aee3daa`。旧版在里昂正式档把 134217728 列为无球「内锋」、65536 列为无球「全能中场」。核对 Steam Build 27154886 的两份职责枚举，前者分别表示有球内锋、无球压迫型中前卫，后者分别表示有球全能中场、无球回撤型后腰。旧插件按遍历次序交替判定下拉框阶段，并共享未带阶段的名称缓存。
- 战术表现在按原生 `ip-role` 和 `oop-role` 列读取中文；写入时核对该球员、该阶段和该位置原生菜单的选项。提交、已生效和后续查询均以相应阶段的实际角色编码核对，解析时剥离附加的职责标志。
- 141 原 Hermes 第 215 轮在 2030-11-24 里昂对洛里昂赛后正式档停手。已核对磁盘 171912977 字节、04:24:31 UTC。实机修改只在独立副本进行。Release 构建零警告零错误，723 项离线 .NET 测试通过。两版 Steam 程序集各核对 495 个成员引用，均无未解析引用。
- 最终包在 141 核对五个部署文件哈希。副本冷启动后从经理中心用中文分别设置、回读压迫型中前卫和屏障型中前卫。战术页实际验证 134217728 在 MCL 无球为压迫型中前卫，有球「内锋」在 AMR 生效；再用数字把该边锋无球改为回追型边锋，有球仍是内锋。无球「内锋」、无球「全能中场」和在 AMR 无球写入 134217728 均在提交前被拒，回读原位置未变。
- 清理测试存档后连续三次确认正式分支为里昂 2030-11-24，经理中心可写、full_auto。正式档回载后的 SHA-256 与维护前一致（`06E5853AABA577E2C40C1E65AACD759A1845D30EB24A6DB6176D5A2DDC8EB337`），原 Hermes 会话已启动第 216 轮。

## 2026-12-10 v2.2.22 尼斯第 70 分钟伤停恢复

- 工单 `1720afb70d`。141 的里昂正式档在 2030-11-08 客战尼斯时停在 70:53。比斯特鲁普只有轻伤；比赛解说明确记载民修（ID 2000330773）必须离场。实况名单已经移除民修，战术表仍在左边锋行显示他，该行没有伤病文字徽标。旧插件因此漏掉民修，只读出比斯特鲁普。
- 在原场撤销比斯特鲁普的待生效换人，在民修所在行用最后一个名额换上安贝尔并确认。第 72 分钟恢复播放，第 77 分钟回读 11 人，安贝尔在 AML、比斯特鲁普在 DML，换人 5/5、待生效列表为空。终场尼斯 1–0 里昂。原 Hermes 会话第 211 轮完成赛后工作，保存回执与磁盘均为 11 月 8 日正式档、170626783 字节、修改时间 03:47:39 UTC。
- 新版用当场强制离场事件的球员 ID 与当前战术表首发行、存档队员及槽位交叉核对；下拉菜单打开前再次核对目标。回归覆盖强制离场、同场轻伤、红牌及后续球员占用压缩后的同一索引。723 项离线 .NET 测试通过，两版 Steam 程序集核验均为 0 项未解析引用。原随机伤停现场由原生界面恢复，新版对此组合的验证使用离线回归。
- 141 已通过 Steam 启动 v2.2.22，五项部署文件与发行包 SHA-256 一致。在独立副本实际另存、读取尼斯赛后赛程并恢复正式档，维护前后正式文件 SHA-256 均为 `BB8907253F2318FB6D7093152A1540CD755DF656A591448C9A30509AE784A770`。已恢复 full_auto、关闭赛前自动检查点并清理临时验证档。原 Hermes 会话第 212 轮已启动，并从新版 MCP 实际读到赛后日常界面。

## 2026-12-10 私人生涯网页战术板

- 「战术」页从 Hermes 当前快照展示战术槽、有球与无球阵型、下场预案和临场观察点。球场示意使用明确标注的阶段阵型，缺项提示待记录；双前锋试阵示例单列。最近五场正式比赛可进入逐场详情，切槽分钟来自同次比赛的实际回读。
- Orange Pi 已部署并重建网页容器，导入单元执行成功。正式网页服务经本人身份请求返回战术页、样式、脚本和比赛详情；HTTPS 8443 无会话请求返回 302。用该服务实际返回的网页在 Chromium 1280px 与 390px 视口检查 12 组槽位/阶段切换，每图 11 人，无横向溢出或脚本错误。里昂 2030-10-16 快照读到槽 2 有球 4-2-3-1、无球 4-1-4-1。22 项归档测试通过。

## 2026-12-10 Hermes 按对手与人员选阵

- 更新 `fm27-tactical-coaching` 和赛后复盘。赛前比较有球及无球站位、关键角色和转换保护；现成槽适合时可直接用，缺少适用结构时可在空槽安排试用。按观察信号决定继续或回退，并把实际阵型、生效分钟与可见事件记入赛报。
- Orange Pi 的 `fm27`、`fm27-local` 经各自 Hermes `skill_view` 读回新版正文与复盘引用。正式 profile 保留密集赛程和进攻选择的案例，修正其自学的主客场及比分固定动作、续接指令和玩法笔记。里昂项目的 AGENTS、BRAIN 与 STATE 已同步；STATE 仅调整战术、下场备注和待办。原文备份在容器 `/opt/data/profiles/fm27/backups/tactical-coaching-uhzhja8i/`。
- 技能格式、两个 profile 的相对引用、快照 JSON 与预算通过检查。独立只读情景验证覆盖主场启用备选槽、落后仍创造机会、赛后只有全场 xG 以及合适人选需用空槽试阵。未操作游戏；下一场正式选阵、读回和赛果需由生涯赛报验证。

## 2026-12-10 生涯董事会评价与帅位

- v2.2.21 的 `get_club_management(section="confidence")` 直接读当前球队绑定；Orange Pi 在比赛外采集并核对日期、分支、俱乐部后入库。积分榜有当期摘要，专页与各赛季入口显示董事会、帅位、球迷和六项评价。
- 141 正式里昂档在 2030-10-13 开球前保存，核对回执、磁盘时间与大小后维护。Steam 重启加载 v2.2.21，同一存档加载前后哈希一致，已恢复 full_auto 并保留关闭赛前检查点。原 Hermes 会话第 204 轮已恢复并实际踢到上半场。
- 正式游戏董事会页面回读 B-；游戏管理接口返回董事会、球迷满意及帅位码 5。在 141 当前 Steam Build 27154886 的 CompManagerJobStatusCollection 和 GradesDataCollection 核对原生键与翻译映射，5 对应 Secure（稳固），7 对应 B-。两个生产网页已核实显示正确。718 项 .NET、19 项归档测试通过，两个支持的 Steam Build 接口核对无未解析引用，五项已安装文件与包内哈希一致。

## 2026-12-10 全联赛实机验收与网页目标编辑

- 原里昂会话在 2030-09-19 客战马赛前保存并停手。已核对正式档回执和磁盘时间、大小；141 安装 v2.2.20，经 Steam 正常启动并加载同一正式档，SHA-256 与备份一致。五项已安装文件与发行包一致。恢复 full_auto 与赛前检查点关闭后，原会话第 195 轮已开始操作马赛比赛日。
- 游戏回读完整法甲 18 队，Orange Pi 已归档并在本人网页渲染全部 18 行。验收快照中巴黎 18 分，里昂 6 场 10 分、第 4。
- 网页新增生涯目标查看与编辑；源为玩家的 GOALS.md，表单提交通过本人验证和 CSRF 校验，在导入周期写回，下一次生涯续接生效。并发冲突保留草稿。17 项归档测试通过；在 Orange Pi 用隔离文件及导入服务权限验证实际写回，正式目标通过原文提交验证且未改变。

## 2026-12-10 生涯联赛积分榜

- Orange Pi 已部署积分榜主导航、赛季入口和按工具能力采集的服务。旧接口回读里昂在 2030-09-13 排法甲第 4，网页单列已归档的联赛场次。本人网页端点验证 200。
- v2.2.20 为赛程工具增加可选的全榜读取，使用执教球队所属联赛当前阶段的总积分表，包含胜平负和进失球。717 项离线 .NET 测试、14 项归档测试和两个 Steam Build 的程序集接口核对通过。
- 完整包和校验清单已暂存于 141 游戏用户的临时目录，文件名前缀为 FM27AiAssistant-v2.2.20。该机正式生涯仍使用旧插件。插件更换需要游戏退出，完整法甲各队行数和积分仍待实机验收。

## 2026-12-10 v2.2.19 南特比赛恢复及 Steam 更新兼容检查

- 141 的 Steam 安装与 App 4530370 公开分支均为 Build 27154886，游戏版本 27.2.0.2531741。原里昂档对南特第 36 分钟，右后卫尼科洛·萨沃纳伤退后从实况阵容栏消失，战术表第 1 行仍显示本人及伤病。先在这行选择可用替补乔治·宋，关闭战术面板后比赛走到第 38 分钟。原 Hermes 会话打到终场，里昂 5–4 胜，赛后保存到 `FM27-AUTO-2026-07-15.fm`。正式存档 SHA-256 为 `B553EBCD4DE0E625E52C0E585F3B9A6F63E9A82FB120673748E54F0619558E88`，确认落盘后才修改插件。
- 修复工单 `d74334d18a`。战术表的受伤状态、唯一匹配的球员和原战术槽位共同作为依据，拒绝红牌及身份不符的换人。改用当前已挂载的原生下拉行，兼容新版本删除的旧接口。最终安装包在独立比赛中回读萨沃纳换成宋、战术表第 1 行变更、确认后宋出现在实况 DR 且已用换人次数为 1。原场第 36 分钟的随机受伤在新包复测中未再次发生；阵容栏压缩的分支另有回归测试。
- 兼容旧全局命名空间和新 FM.UI 命名空间中的 FM 菜单事件。141 副本另存为新文件后，已核对分支、切到战术页再返回、进场、修改比赛速度 16× → 14× → 16× 并核对全部播放设置恢复。收件箱适配带未读数的按钮；董事会、职位、对手页使用当前父菜单。候选名单用本页原生控件判断是否打开。
- 最终包在独立存档通过全部 24 个 `navigate_to_screen` 入口，包括指定萨沃纳的个人训练页。董事会读到提议控件，职位页有 9 个空缺；南特情报读到最近 5 场、25 名重点球员和 1 个分析卡片，并确认报告、对手针对性指令均已读取。日常回归另外覆盖阵容、球员、训练、转会、报名、赛程、收件箱、只读快照等。没有为遍历接口而在正式档执行签约或修改俱乐部等操作。
- 旧 Build 26797085 和 141 新 Build 均通过编译。用仓库内的 `scripts/audit-steam-interop.fsx` 对四个程序集核对 218 个游戏或加载器类型引用、494 个成员引用、27 类枚举，两边未解析数均为 0。717 项 .NET 测试、12 项归档测试及 5 项 Hermes 续接测试通过。141 安装的引导程序、插件、Core、MCP 和使用技能与最终 ZIP 逐项 SHA-256 一致。
- 141 本机前台 1920×1200，纯解说、关闭动画和回放、16×。南特副本上半场第 3 至 16 分钟，PresentMon 取得 2,093 个实际显示帧（34.97 秒），平均 59.86 FPS，P95 19.16 ms，最长 51.68 ms，超过 100 ms 为 0；37 次前台检查均为 FM。此次从主菜单加载副本到 MCP 就绪为 23.53 秒。原版对照见下方 v2.2.18，不同对阵；本轮无新版完整 3D 或无模组加载时间对照。

- 清理三个独立存档副本和本轮临时任务，切回正式档后连续两次核对同一分支、日期、可写状态及 SHA-256 与维护前一致。保持 full_auto、赛前自动检查点关闭。只重新挂载 fm27 profile，原里昂会话接收恢复任务，generation 187 已启动。

## 2026-12-10 v2.2.18 降低比赛与日常界面开销，修复三项实机问题

- 实现提交 `8bf2304`、`33a8d49`、`0d46c9e`、`e8aa8ce`。141 实机使用 FM `27.2.0.2531741`。经理中心与实况读取复用已挂载面板的结构，文字、可见性和控件状态实时获取。流程查询共用一次绑定树遍历，分帧处理排队任务。比赛事件仍每秒检测四次。
- 初轮比赛平均 59.87 FPS，但帧耗时 P95 达 28.81 ms，慢帧约每 250 ms 一次。对 141 比赛主线程用 EventPipe 采样后定位到两处全局 Unity 对象搜索。最终版复用仍存活且在场的比赛控件，从当前已挂载的原生面板读取弹窗。实机走通阵容确认、开球和实时比赛读回。
- 141 本机屏幕 1920×1200，Steam 正常启动，PresentMon 每个场景采集 35 秒，按游戏实际显示的帧计算。原版对照关闭模组加载器并确认 MCP 未监听。经理中心用同一赛后存档副本，工具组每 2.5 秒轮流读状态、流程和控件快照，共 12 次。比赛对照用同一赛前存档、同一场斯旺西对里昂的上半场独立开赛，纯解说、16 倍速、关闭动画及回放。测试覆盖这些场景；完整 3D 比赛和读档耗时无原版对照。

| 141 前台场景 | 版本 | 平均 FPS | 帧耗时 P95 | 最长单帧 | 超过 100 ms |
| --- | --- | ---: | ---: | ---: | ---: |
| 经理中心静置 | 无插件 | 60.00 | 17.26 ms | 18.82 ms | 0 |
| 经理中心静置 | v2.2.17 | 56.30 | 17.48 ms | 593.58 ms | 4 |
| 经理中心静置 | v2.2.18 | 59.74 | 17.34 ms | 74.21 ms | 0 |
| 经理中心连续读取 MCP | v2.2.17 | 52.10 | 18.39 ms | 616.25 ms | 8 |
| 经理中心连续读取 MCP | v2.2.18 | 59.14 | 17.51 ms | 82.36 ms | 0 |
| 斯旺西对里昂，上半场 | 无插件 | 59.98 | 18.94 ms | 40.30 ms | 0 |
| 斯旺西对里昂，上半场 | v2.2.18 | 59.96 | 19.27 ms | 44.90 ms | 0 |

- 经理中心流程查询的四次往返从 604–938 ms 降到 111–140 ms。最终版从主菜单加载赛后测试档到 MCP 就绪用时 24.04 秒。
- 141 的结构化工单最新仍为已修复的队长候选问题 `a423472f4d`。检查 Hermes 的 BUGS、BRAIN 和原聊天的工具失败，修复了以下三处。新 Steam 构建更改了翻译接口，实况和等待事件读取会抛出 `MissingMethodException`。新旧两个 Steam 版本的翻译接口均经过绑定测试；141 实况读回球员阵容和六条本地化战术指令，等待事件在一次实测中返回第 4 分钟黄牌，另一次无事件等待正常超时。另两处是报名和个人训练子页未能展开实际选项，已验证一线队报名页的法甲赛事控件、尼科洛·萨沃纳个人训练页的训练项目、强度及位置角色。Hermes 的 BUGS、BRAIN 已同步复验结论。
- 712 项 .NET 测试、12 项生涯归档测试和 5 项 Hermes 续接测试通过。构建零警告、零错误；141 的插件、引导程序、Core、MCP 和技能文件与最终发布包哈希一致。
- 最终版再次用只读 `get_screen_snapshot` 回读同一行的球员、位置、黄牌等 11 列、禁用的前进按钮、文字和分页，读取前后分支、日期和页面一致。完成报名、个人训练与队长路由回归后，从比赛副本返回正式档时，直接在比赛中请求切档未完成。通过 Steam 重启测试实例后正常读档；清理了两个测试副本和本轮临时计划任务。
- 正式里昂档在维护前后 SHA-256 均为 `1CFEEC39F4674605CE1D9F26CFCD74926797FB4EC1516BC93DD5A19D5DA19BC5`。连续两次回读确认里昂 `2030-08-10`、原分支 `fm27-auto-2026-07-15-fm-f4aded83c82f` 可写、`full_auto`、无赛前自动检查点。原 Hermes 聊天 `20261209_153217_62ca6c41` 已接回生涯任务，游戏重启后一度缺少 FM 工具。结束该次恢复回合（generation 183），只重新挂载 fm27 profile，网关日志确认已注册 50 个工具。原聊天的新回合（generation 184）成功用 MCP 回读正式档及日程，并继续读取转会、训练和阵容，为下一场备战。

## 2026-12-09 恢复里昂 2030-08-03 自动续接

- 游戏正式档与项目 STATE 均为里昂 `2030-08-03`、分支 `fm27-auto-2026-07-15-fm-f4aded83c82f`。原会话正常完成了本周并保存。交接 UUID `a18ace7f-7d23-42a0-826a-044cd413f239` 的 JSON 落在项目 `/opt/data/workspace/fm/fm27-rotation/`，网关在 profile 下读取同一 UUID 时记录文件不存在，下一段未入队。
- 实现 `fb98183`。续接消息给出当前 profile 的交接目录绝对路径，SOUL 要求写后回读。若 profile 目录没有该 UUID，只使用前一段续接确定的项目目录回收旧文件，核对项目、分支、STATE 日期及阻塞，继续沿用现有队列、进度和消费规则。5 项路径回归测试通过。
- Orange Pi 已安装并回读新处理程序与 SOUL，保留该 profile 自定义内容。单独卸载、重新挂载 fm27 profile 仍命中了共享网关的旧 Python 钩子缓存。核对各 profile 没有进行中或排队的请求后平滑重启宿主网关，退出日志确认当时活跃任务为零。
- 在原聊天重新交给网关处理同一份交接；实机日志确认文件已消费，`week:2030-08-03` 轮换到 `20261209_153217_62ca6c41`，插件自动提交的新回合已启动（generation 181），携带原目标和正确的 profile 交接目录。新回合回读正式档并检查转会收件箱后，141 已实测推进到 `2030-08-04`，里昂分支未变，仍为 `full_auto`。

## 2026-12-09 v2.2.17 修复非比赛界面周期性卡顿

- 实现提交 `2817412`。比赛事件监听器每 250 毫秒先读原生比赛标志，非比赛且未等待开球时立即返回。等待开球时继续检查存档身份，比赛中继续读取比分、时钟和事件。经理中心、消息和转会页面只对匹配的控件做可见性判断。
- 141 使用 Steam Build `27154886`、FM `27.2.0.2531741`，在同一个里昂 `2030-07-18` 副本的经理中心比较 v2.2.16 和 v2.2.17。PresentMon 按游戏进程采集本机显示帧，每个场景、每个版本各 35 秒。工具场景每 2.5 秒顺序轮流读取状态、游戏流程和控件快照，共 12 次。

| 场景 | 版本 | 平均 FPS | 帧耗时 P95 | 最长单帧 | 超过 100 ms 的帧数 |
| --- | --- | ---: | ---: | ---: | ---: |
| 经理中心静置 | 2.2.16 | 15.09 | 229.08 ms | 951.15 ms | 128 |
| 经理中心静置 | 2.2.17 | 56.43 | 17.33 ms | 734.78 ms | 3 |
| 经理中心 + MCP 读取 | 2.2.16 | 12.58 | 236.06 ms | 931.69 ms | 123 |
| 经理中心 + MCP 读取 | 2.2.17 | 50.30 | 19.17 ms | 717.33 ms | 9 |

- 优化后 13 秒 .NET 采样中，监听器栈下没有出现原来的 `CaptureLightHeaderOnMainThread` 和控件可见性扫描。新版控件快照往返 146–178 ms，流程查询 751–776 ms，各 4 次。仍偶有长帧。新版主菜单加载副本至 MCP 读回分支约 23.4 秒，没有同条件旧版读档计时。帧率取样仅覆盖经理中心，先前一次 Unity 整体无响应的原因仍未证实。
- Release 构建 0 警告、0 错误，712 项 .NET 测试与 12 项生涯归档测试通过。141 经 Steam 启动后核对 Bootstrap、Plugin、Core、MCP 和使用技能的 SHA-256。副本实测 `wait_for_match_event` 在非比赛返回 `not_in_match`；只读快照再次读出阵容同一行的球员罗伯特·桑切斯、位置门将及出场 0，前进按钮禁用，文字翻页连续，读前读后页面、日期和分支一致。
- 维护前由原 Hermes 会话保存里昂正式档；回载后连续核实 `2030-07-18`、`full_auto`、`autoCheckpointBeforeMatch=false`。维护前后正式文件 SHA-256 均为 `E8E7E2F9EA339F5343E6B542676E4A76A7CFECC521DA406A3BFF523F8D09F3E4`。已清理 141 临时副本、启动任务和测试目录，并恢复原 Hermes 生涯会话。该会话已回读正式档、进入战术页，在回执 `927ced1956` 中确认戈麦斯已进入首发中锋位。该写操作的应用阶段耗时约 17 秒；上述帧率测试仅覆盖只读调用。

## 2026-12-09 v2.2.16 原生界面快照与队长候选资格

- 只读 MCP 工具 `get_screen_snapshot` 从 Unity UI Toolkit 读取当前可见文字、按钮、输入框、开关、下拉框以及已挂载的表格。使用原生行绑定和列 ID 关联单元格；分页、过滤均在读取时完成。字段及局限见 [使用技能](skills/fm27-mcp-use/SKILL.md)。
- 141 在 Steam 更新至 `27.2.0.2531741`（Build `27154886`）后完成测试。启动器校验该版本三个文件的 SHA-256，保留原 Build `26797085` 的指纹。新增版本首次通过 Steam 验证后正常重启。
- 141 的里昂独立副本 `FM27-V2216QA` 上，阵容表同一行读出球员「罗伯特·桑切斯」、位置「门将」、出场「0」；下一行读出「尼科洛·萨沃纳」。前进按钮返回 `enabled=false`。分页连续返回「经理中心」「阵容」。复查当前页面、存档分支和生涯日期与读取前一致。
- 工单 `a423472f4d` 在旧版重现。队长页改从「阵容 → 一线队 → 队长」进入，并等候实际下拉框挂载。读取和提交使用同一份候选项，逐人返回姓名、原始显示文字和原生禁用状态。球员名支持全名、唯一部分匹配及带括号注释的显示文字。
- 两个 Hermes profile（`fm27`、`fm27-local`）的使用技能均已同步并回读，保留各自现有的生涯指引。Release 构建无警告或错误，712 项 .NET 离线测试及 12 项生涯归档测试通过。
- 最终安装包在 141 通过 Steam 启动。逐项校验启动器、插件、Core、MCP 和使用技能与包内 SHA-256 相同。Hermes 的 fm27 profile 从 50 个工具中发现并实际调用了快照，读回「经理中心」「阵容」「战术」。
- 原生选项「泰勒·莫顿（前队长）」为 `enabled=false`，回执 `e1ce5851f9` 正确说明禁用、未向游戏提交；独立回读仍为劳乌·阿森西奥。相同副本上的尼科洛·萨沃纳为 `enabled=true`，任命回执 `88ac66aa4f` 为 `Applied`，另一次读取确认萨沃纳已任队长。Hermes 工单保留莫顿个人任命的验收条件，已记录游戏资格限制。
- 验收后已回到正式里昂存档，日期 `2030-07-14`、`full_auto`、`autoCheckpointBeforeMatch=false`，连续读回通过。正式存档文件 SHA-256 前后均为 `CD81EB106A26816CA6B00CBBABE32C6EBF2E9CC2D060F9782020CE8270CD4B09`。临时测试副本和启动任务均已清理。

## 2026-12-09 v2.2.15 修复里昂的战术向导、职员招聘与球员队籍

- 141 的 FM27 `27.1.1.2511875`，里昂 `2030-06-10`。从上报问题的正式档创建独立副本 `FM27-V2215QA`。v2.2.14 复现了职员页导航失败、战术创建失败和 Balland 的资料验证错误。
- 战术向导（`e5bede6eb1`）按有球和无球阶段分别等待并读取选项，保留阵型变体，失败回执标明当前阶段及已选内容。该存档支持有球「4-2-3-1 后腰 拉开」，无球的 10 个选项里没有它。用同一阵型请求两个阶段时回执 `be79bfd440` 报明无球阶段限制。改用无球「4-1-4-1 后腰」并选择「灵活防反」后，回执 `9c76ef74b0` 确认建成槽 2，随后独立读取了激活槽和两阶段阵型。
- 职员招聘（`a370c97c7e`）改从招募页打开原生职员数据库及招聘广告。副本读到 20 名可见候选人。投放「教练」回执 `69f9f8671d` 读到游戏确认「你已经成功发布了一则为里昂招聘教练的广告」。接洽自由身职员的回执 `f3ba01b9c4` 打开合同协商，原生职位是 19 岁以下主教练，已接受条款待确认。本次没有签订该合同；正式档的董事会人数目标仍待生涯执行。
- 球员队籍（`75887f75f1`）取自原生队伍名单。18 岁的 Quentin Balland（`2002091044`）原已在一线队，重复提拔回读 `first_team`、`submitted=false`。另在副本将青年队的奥马尔·库鲁马（`2002091042`）实际调入一线队，游戏回执确认目标队籍，再读青年队名单已移出。
- 最终安装包在 141 经 Steam 启动，插件、Core、MCP 程序的 SHA-256 均与包内文件一致。重新从副本建槽（`bb7a90b686`）、回读 Balland、按姓名和 ID 查到非本队的候选球探、投放教练广告（`7a657b4c14`）均通过。重复投放（`f1283c751e`）回读「职位已投放过广告」。Release 构建 0 警告、0 错误，708 项 .NET 测试及 12 项生涯归档测试通过。
- 已回载正式档，连续读回里昂、`2030-06-10`、`full_auto`、`autoCheckpointBeforeMatch=false`。验收前后正式档 SHA-256 均为 `5AF54235553F1403CFE6D4F77BD642EFF9EFE545CE4AF9E6F0DB2D168C766C3A`。已清理临时副本、启动任务和诊断文件。Hermes 活跃工单已归清；战术设置、继续招聘等正式生涯事项保留在原待办。

## 2026-12-09 归档采集迁至 Orange Pi

- Orange Pi 的 Compose 服务 `collector` 使用与 Hermes 相同的局域网 DNS，通过 `http://shawn:5728/mcp` 调用游戏只读工具。采集记录与游标在本机 SQLite 同一事务提交，连接状态另记在 `meta.collector:connection`。网页与 Hermes 导入沿用原入口和数据。
- 接手前在游戏机停用原任务，确认 outbox 为空，迁移游标；Orange Pi 读回游戏状态与赛程并提交新轮询进度。数据库 quick_check 正常，切换前后正式场次数一致。已注销 141 的 `FM27CareerArchive` 并清理专用目录；回查任务数为 0，游戏进程在运行。
- 旧写入凭据已撤下，旧上传路由 POST 返回 410。未登录网页返回 302，带本人身份及可信代理头的后端页面返回 200。12 项归档测试通过，包括沿用赛中尝试与事件序号、采样途中换档和写入失败回滚。切换在两场比赛之间，未在新架构下见证下一场完整比赛。

## 2026-12-09 私人执教生涯档案

- 实现 `ccde774`，前端格式 `a00d1d0`，保存回执与延后到达的赛果关联修正 `dfdb96e`。部署说明见 [career-archive](integrations/career-archive/README.md)。141 运行独立的只读 MCP 采集任务，游戏与原有模组继续使用 v2.2.14。Orange Pi 运行独立 Docker 网页服务、持久 SQLite 库与 Hermes 导入定时器。入口通过现有通行密钥认证并核对本人账户。
- 正式生涯在 Hermes 原会话自然进行。旁路见证一场完整联赛比赛，归档赛中阵容与战术、29 条本场事件、终场时间线、实际操作与存档回执；赛季统计只增加一场。第一次正式保存与 Windows 赛果回读相隔约 1.3 秒，两端乱序纳入回归。未切换或关闭正在游玩的正式存档。
- 从历史备份和工作区核对并录入 7 条赛季任期摘要。首批阵容包含 27 名球员。补录资料、数据库、个人链接参数及访问凭据均留在受保护的部署目录。重要的主动不行动决定通过已有 `story_moment` 标签归档；已把增量说明写入运行中的 FM27 profile 技能，保留其现有维护内容。
- 验证：原有离线测试 702/702，归档回归 8/8，Ruff、JS 和 141 PowerShell 语法检查通过。实测外部匿名网页请求转登录、无凭据上传 401、非本人及缺少可信代理凭据的后端请求 403。对生产网页输出在 390 与 1440 像素浏览器中验证赛季、球员搜索、回执和比赛详情。网络隔离的容器从只读一致性快照渲染相同赛果，数据库 quick_check 为 ok。
- 141 任务运行，队列清空；网页服务和导入 timer 已启动。未实测实体手机登录，也未在正式档刻意制造重赛；重复上传、同比分重赛、回滚和较早一次尝试成为正式赛果已作独立回归。跨游戏月份的球员增长及后续转会记录将随生涯继续累积。

## 2026-12-09 v2.2.14 修复切槽提案将有效战术判为空槽（工单 `3381c50707`）

- 正式档审计记录显示，v2.2.13 在游戏日期 `2030-04-13` 拒绝槽 1 并返回 `Tactic slot 1 is empty`，随后 `get_tactics` 读出两套有效战术。同版本在副本上首次切槽成功，旧故障是间歇性的。先前 v2.2.13 验收在提交切换前读过战术列表。
- 原读取逻辑把尚未填充的槽名和有效标志折算为空槽。现将 FM27 的战术总数、逐槽的名称和有效标志、实际激活槽以及战术页可用切换按钮的槽号合并判定。快照在数据不齐时有界重读，`get_tactics` 提供逐槽 `availabilityKnown`，未知槽位的提案会提示数据仍在读取。
- Release 构建 0 警告、0 错误，离线测试 702/702，含 6 个新回归用例。141 通过 Steam 载入 v2.2.14，安装的插件、Core 及 MCP 程序的 SHA-256 与最终安装包一致。
- 独立副本 `FM27-V2214QA` 冷启动后直接进战术页，首次工具写入即从槽 2 切到槽 1，回执 `bf35ae4345` 为 `Applied`，随后 `get_tactics` 回读 4-2-3-1 激活。再选槽 1 正确返回已激活，槽 3 正确返回空槽；切回槽 2 的回执 `b77eb81c33` 为 `Applied`，回读 4-3-3 激活。
- 正式档重新载入后，临时使用监督模式直接在战术页提交槽 1。预览 `bd06a6af27` 为 `PendingConfirmation`，列出从 4-3-3 切到 4-2-3-1 的差异。取消预览后回读槽 2 仍激活，恢复 `full_auto`、`autoCheckpointBeforeMatch=false` 和 Portal。正式档前后 SHA-256 均为 `DF5799E667706D0BACACE3CA93C9E01F72DAC4E769F216A26A87F57D101E1006`。已清理 141 的测试副本、暂存目录及启动任务，并移除 Hermes 生涯 BUGS.md 中本工单。

## 2026-12-09 v2.2.13 修复赛前切换战术槽（工单 `3a5651f094`）

- 141 的 FM27 `27.1.1.2511875`，云达不莱梅 `2030-04-13`。在独立副本 `FM27-V2213QA` 上用 v2.2.12 复现。槽 2 激活时，战术页上有槽 1 按钮，旧版回执 `18daf5e443` 却报告未找到按钮。
- 槽号绑定在按钮的原生事件源上。现在从启用按钮的 `EventFmxSetTacticSlot` 事件读取目标槽号，等待控件就绪后点击一次，再轮询球队的 `CurrentTacticSlot`。清空非激活槽之前也须确认已切到目标槽。
- v2.2.13 实机从收件箱切到槽 1，回执 `c6c540bc04` 为 `Applied`，4-2-3-1 激活。随后从战术页切回槽 2，回执 `6e2b8b303c` 为 `Applied`，4-3-3 激活。两次均独立调用 `get_tactics` 核对槽位和战术名称。本次实机覆盖赛前场景。
- Release 构建 0 警告、0 错误，离线测试 696/696。141 经 Steam 启动了新版，插件、Core 和 MCP 可执行文件的 SHA-256 与安装包一致。
- 正式档已回载并连续读回云达不莱梅、原日期、`full_auto` 和 `autoCheckpointBeforeMatch=false`。正式档验收前后 SHA-256 均为 `9953FDD74A518CF8044F2B9F983BAB593BDE6F0FC914381B477445C6F461736B`。已清理 141 的测试副本、安装暂存目录及启动任务，并从 Hermes 活跃问题和实战笔记移除手动切槽的临时说明。

## 2026-12-09 v2.2.12 修复球员挂牌、撤牌和 TransferRoom 推荐（工单 `d547085822`）

- 门兴 `2030-01-01` 正式档副本在 v2.2.11 复现坎科拉伊挂牌返回空菜单。转会操作未传目标球员 ID，读错了菜单。FM27 对挂牌、租借状态及自动接受或拒绝报价复用 `PersonSetPlayersTransferStatus`。
- 现在先按球员 ID 定位原生菜单，再精确选择操作对应的父菜单及叶项。等待弹窗姓名、标题及确认按钮就绪，只确认对应球员与操作。用球队上下文读取状态标志，必要时重开同一人的菜单读取选中状态。TransferRoom 推荐回读请求的价格、发送并检查发送操作消失。
- Release 构建 0 警告、0 错误，离线测试 696/696。141 的 Steam 启动日志为 `2.2.12`，插件、Core 和 MCP 可执行文件与最终 Windows 安装包逐项 SHA-256 一致。
- 独立副本实机回执均为 `Applied`，每笔之后游戏均为 `Daily` 且无弹窗。坎科拉伊挂牌 `cbeb42424f`、乌尔比奇挂牌外租 `4eb2d09d6f`、迪克斯挂牌 `d07bba2f80` 后撤牌 `ac56df77d7`、以 €1,200,000 通过 TransferRoom 推荐坎科拉伊 `56b8f04f19`。
- 回载正式档 `fm27-auto-2026-07-15-fm-5c307cd08635`，核对门兴、`2030-01-01`、`full_auto`、`autoCheckpointBeforeMatch=false`。QA 前与恢复时正式档 SHA-256 均为 `2656D40B6B5B4EA55A27F914C0CCD2C294BD427A978C11413FEA11614463D90F`。已清理 141 的副本、暂存目录及启动任务。Hermes 原聊天第 118 次执行已启动，原记录 `20261208_155154_d22960db` 已发出新的 `get_status` 并读回正式档日期。 随后原聊天在正式档将坎科拉伊·穆特卢列入转会名单，回执 `e794b14245` 为 `Applied`，已回读 `transfer_list`。

## 2026-12-09 v2.2.11 修复外部招募球员档案并恢复 Hermes 正式生涯（工单 `5aa648aacd`）

- 招募搜索按当前存档分支记录候选的 ID 和姓名。详情查询核对固定 PersonReference 的 UniqueId，读取普通属性、位置与合同字段。仅给姓名时也支持原生搜索，精确匹配后再按 ID 读取。切换分支会清除此索引。官方 IGE 查询复用同一路径，同时指定 ID 和姓名时须匹配同一人。
- 原生绑定有时先返回姓名和位置，之后才提供属性。详情查询在该情况下做有界重读，空属性不会写入档案缓存。
- Release 构建 0 警告、0 错误，离线测试 682/682。141 上的插件、Core DLL 和 MCP 可执行文件 SHA-256 与最终 Windows 安装包一致。
- 141，FM27 `27.1.1.2511875`，门兴 `2030-01-01`。独立副本冷启动仅传 `player_name` 成功。自由球员搜索后切到转会页，按 ID 查详情、按姓名查 IGE，三人各读到 47 项普通属性、14 项位置能力和 13 项隐藏属性。拉马德里 CA/PA 为 109/130，伊莱尼奇 109/125，普罗菲塔 117/134。
- 回载正式档 `fm27-auto-2026-07-15-fm-5c307cd08635` 后，三人首次按 ID 均返回 47 项属性（2.66、2.70、2.07 秒）。从部署前保存到回载验收结束，正式档 SHA-256 为 `E43624F644E1D6B513B115DAF93279A64065F3A8EBE1E5E565558B8E5CEEBF77`。测试副本、安装暂存目录和启动任务已清理；部署前备份位于 141 的 `%LOCALAPPDATA%\FM27AiAssistant\backups\v2211-before-save.fm`。
- 恢复原有 `full_auto` 和 `autoCheckpointBeforeMatch=false`。在原 Hermes 生涯聊天提交一次继续指令，网关接受为第 116 次执行；原记录 `20261208_155154_d22960db` 已出现新的游戏工具调用。

- 续跑结果：Hermes 在原聊天亲自查回三名候选。网关关闭中断第 116 次执行后，第 117 次在同一聊天接续，先核对合同回执再处理冬窗。原工单已从生涯项目 BUGS.md 移除。对乌尔比奇、坎科拉伊和迪克斯调用挂牌或推荐给俱乐部时，原生球员菜单没有可用条目；Hermes 已上报独立工单 `d547085822`，随后保存正式档并回读日期 `2030-01-01`。

## 2026-12-08 v2.2.10 修复收件箱 `mustRespond=true` 邀请消息异步挂载过早返回与重点击撕裂导致 `respond_inbox_message` 误报「无可用回应」（issue `77b7848d93`）

- 根因（issue `77b7848d93` 与 141 门兴格拉德巴赫 `2029-12-15` 独立副本实机复现证实）：
  1. 赛后 `PlayerChat` 为球员通道快采，收件箱 `789884`（`赛后新闻发布会即将开始`）是完全正常可交互的赛后新闻发布会邀请（`SIButton[委派给简·莫瑞兹·利希特 / 派遣助教 / 出席新闻发布会](SpeakToActionEventContext)` 全部启用）。
  2. 旧 `NativeInboxAndTalk.ReadInboxMessageAsync` 存在两处竞态缺陷：
     - 仅在 `poll >= 5`（`750ms`）即提前返回 `detail`，而 FM27 刚切至收件箱选中该邮件时往往仅渲染出 17 字标题头（`赛后新闻发布会即将开始 17:22`），3 个 `SpeakToAction` 按钮约在 `1.0–2.5s` 才异步挂载完成（实机复现 `get_inbox(789884)` 首调返回 `actions=[], body_len=17`）；
     - 即使 `789884` 已选中且 3 个按钮已挂载，`poll == 0` 仍无条件重新点击 `NewsItemButton`（触发 `SetNewsActionDataOnPanelEventContext` 销毁重建右栏），同时在同帧返回点击前的旧快照，导致下一帧 `ExecuteRespondInboxMessageAsync` 恰好在按钮被销毁重建的空窗期读到 `actions=[]` 并误报 `Rejected: FM27 exposes no enabled response`。
- 实现：
  - 新增 `src/Fm27AiAssistant.Core/Domain/InboxMessageReadRules.cs`：纯规则 `ShouldClickInboxRow`（已由 `NewsActionHandlerModule` 选中或当前内容已就绪时严禁重点击）、`IsReadyToReturn`（点击行同帧绝不直接返回旧快照；`mustRespond` 邮件轮询最多 20×150ms = 3.0s 等待启用按钮挂载；非必答邮件短暂等待正文超越标题头）、`DecideAfterPoll` 与 `ShouldStopAfterAttempt`（`attempt 0` 若仅见无按钮的标题头，允许 `attempt 1` 导航至完整收件箱）。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeInboxAndTalk.cs`：`ReadInboxMessageAsync` 接入 `InboxMessageReadRules`；`ExecuteRespondInboxMessageAsync` 在触发按钮前新增最多 8×150ms（1.2s）等待启用按钮稳定的短轮询，杜绝跨帧误拒单。
  - 版本升至 `2.2.10`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **681/681** 通过（新增 `V2210InboxMessageMountRaceTests` 5 项）。
- 141 实机验收（`v2.2.10.0`，独立副本 `FM27-V2210QA.fm`，门兴格拉德巴赫 `2029-12-15 -> 2029-12-16`）：
  - `Portal` 冷启动首次 `get_inbox(mode="message", message_id="789884")`：`4.41s` 一次返回完整 459 字正文与全部 3 个启用动作（对比 v2.2.9 返回 `actions=[], body_len=17`）。
  - 已选中态再次 `get_inbox(789884)`：`0.30s` 瞬时返回且零撕裂。
  - 精确复现工单路径（先切 `Job Centre`，再直接调用 `respond_inbox_message(789884, "派遣助教")`）：一次 `Applied`（`mustRespond 1->0`、`blockers=[]`）。
  - `advance_game(mode="until_date", target_date="2029-12-16")`：顺利推进至 `2029-12-16 (Daily / Messages)`。
  - 正式档无损恢复：`FM27-AUTO-2026-07-15.fm`（`2029-12-15`，门兴格拉德巴赫，`full_auto`，`autoCheckpointBeforeMatch=false`）SHA-256 `D992A75CDD119F6C8B3FB07BFA813077D4251BDF594E1708090A54343A9DCCEB` 前后完全一致，已清理 `FM27-V2210QA.fm`、`Downloads\fm27-v2210` 与计划任务 `FM27-Launch-v2210`。
- 发行资产：`FM27AiAssistant-v2.2.10-win-x64-full.zip`（SHA-256 `ec649c56f95f6bee11e844a7658b61d03ea2fb27fbcc436c402e35729c6e34f0`）、`FM27AiAssistant-v2.2.10-hermes.zip`（`ee1ea62ac04d16904e0bfb0218f3e37943efc9fc4b0f61665f6cda1cd62a3a83`）。

## 2026-12-08 v2.2.9 修复 `NeedAction` 之外残留 `ContinueButtonMustRespondGrouping` 触发幽灵 `MustRespondMessage (0)` 阻塞（issue `f88de386b4`）

- 根因（issue `f88de386b4` 与 141 门兴格拉德巴赫 `2029-12-14` 实机探针证实）：
  1. FM27 的 `continue.ContinueButtonMustRespondGrouping` 仅在 `continue.State == "NeedAction"` 时有效；当状态已切至 `CanContinue`（按钮文案「继续」）、`Messages` 或 `NextUnreadMessage` 且 `mustRespondCount == 0`（界面显示 `必须 (0)`、`未读 (0)`）时，FM27 仍可能保留旧值 `"1"`。
  2. 旧 `GameFlowRules.IsInboxMessageBlocker` 无条件匹配 `mustRespondGroup is "1" or "14"`，且 `NativeGameFlow` / `GameStateReader` / `NativeClubAndTransfers` 对 `"3"` / `"14"` 同样未校验 `continueState == "NeedAction"`，导致 `advance_game` 被幽灵阻塞 `Stopped at blocker: Must-respond inbox item(s) pending (0).` 永久拒绝。
  3. 此外 `PassableContinueStates` 与消息卡死恢复缺少 `"NextUnreadMessage"`；`NativeGameFlow` 的 `UnreadInboxCount` 复用 `ReadInboxListOnMainThread` 将 Portal 媒体新闻卡计入未读（常驻 `5`），导致 `mark_read_before_continue=true` 每次推进都空转跳转收件箱；`NativeGameFlow` 内残留 5 处 v2.1 旧工具名提示。
- 实现：
  - `src/Fm27AiAssistant.Core/Models/AutonomousModels.cs`：新增 `GameFlowRules.IsNeedActionState`、`IsTransferOfferBlocker`、`IsSetPieceGroupingActive`，收紧 `IsInboxMessageBlocker` 仅在 `mustRespondCount > 0` 或 `continueState == "NeedAction"`（且非 `"0"`/`"1"+0`/`"3"`/`"8"+0`）时返回 `true`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeGameFlow.cs`、`NativeInboxAndTalk.cs`、`GameStateReader.cs`、`NativeClubAndTransfers.FullAuto.cs`、`NativeClubAndTransfers.cs`：全部 `ContinueButtonMustRespondGrouping` 判定统一经由 `GameFlowRules` 校验 `NeedAction`；`PassableContinueStates` 与消息恢复补齐 `"NextUnreadMessage"`；`UnreadInboxCount` 优先读取原生 `Human.HumanPortalUnreadMessages`；清理 `NativeGameFlow` 中 `list_inbox_messages` / `get_inbox_message` / `get_transfer_offers` 旧提示。
  - 版本升至 `2.2.9`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **676/676** 通过（新增 `V229GhostMustRespondBlockerTests` 16 项用例）。
- 141 实机验收（`v2.2.9.0`，独立副本 `FM27-V229QA.fm`，门兴格拉德巴赫 `2029-12-14 -> 2029-12-15`）：
  - 载入 `FM27-V229QA`：`continueState="CanContinue"`、`unreadInboxCount=0`（消除媒体新闻卡伪未读）、`blockers=[]`、`canContinue=true`。
  - 完整推进链路零幽灵阻塞：`CanContinue` → `PressConference`（`789036` 提示已更新为 `get_inbox(mode="message")`）→ 派助教 → 真实必答 `789094`（`赫罗尔德想谈谈个人方面的问题`，`suggestedTool="get_inbox"`）→ `PlayerChat` → 真实 `NeedAction (grouping=1, mustRespondCount=0)` 正确报 `NativeResponseRequired` → `step` 打开并回复「谢绝」→ `NextUnreadMessage (canContinue=true, blockers=[])` → **`advance_game(until_match)` 顺利进入 `2029-12-15 (MatchDay / Tactics)` vs 汉诺威96**！
  - 正式档无损恢复：`FM27-AUTO-2026-07-15.fm`（`2029-12-14`，门兴格拉德巴赫，`full_auto`，`autoCheckpointBeforeMatch=false`）SHA-256 `B44DA2F8869E59F839EACA6F7807E8B85E39730C3F5CE82A381EC040B54E4BAE` 前后完全一致，已回载并清理 `FM27-V229QA.fm`、`Downloads\fm27-v229` 与计划任务 `FM27-Launch-v229`。
- 发行资产：`FM27AiAssistant-v2.2.9-win-x64-full.zip`（SHA-256 `11f15d152c628227d71cc7fdb92703b110b38917593703775c526f5a9e465d5e`）、`FM27AiAssistant-v2.2.9-hermes.zip`（`d0aff4584f2c387292cce5326306630632e30ceb484992fffdc369354aae6ce0`）。

## 2026-12-08 v2.2.8 修复转会活动页将己方待回复签约误报为 `Incoming` / `MustRespond` / 球员名 `"合同"` / 仅 `["reject"]`（issue `0adee5bbc9`）

- 根因（issue `0adee5bbc9` 与 141 `Transfers` 实机截图及收件箱 `726102`/`726103` 证实）：
  1. 柏林赫塔提交的三笔引援（本·戈德弗雷自由身 `€1.15万/周`、布鲁诺·昂耶马齐自由身 `€1万/周`、达乌达·古因多转会兰斯 `€120万/€160万` + `€2.15万/周` 合同，合计潜在工资影响 `€4.3万/周`）在 FM27 中属于正常的**己方转出报价/已提供合同，正在异步等待球员本人答复**，并未卡死。
  2. 旧 `NativeClubAndTransfers.FullAuto.cs` 存在三处误读：
     - `IsTransferActivityStatusSubtitle` 遗漏 `"合同"` / `"Contract"`，导致 `CollectPlayerRadioTexts` 停在左侧卡片副标题，把三人 `playerName` 全部读成 `"合同"`；
     - `ReadTransferActivityRightPaneRowsOnMainThread` 硬编码 `Direction="Incoming"` 且 `MustRespond = actions.Count > 0`，把己方待答复合同上唯一启用的红色撤回按钮 `×`（`EventFmxTransferCentreResponseCancelReject`）误报为 `Incoming + MustRespond=true + ["reject"]`；
     - `QueryTransferOffersAutoNavAsync` 切屏等待固定 650ms 过短，从 `Portal`/`Messages` 首次调用容易返回空数组。
- 实现：
  - `src/Fm27AiAssistant.Core/Models/TransferOfferRules.cs`：新增 `IsTransferActivityStatusSubtitle`、`ClassifyTransferActivityRow`（精准区分 `Outgoing`/`Incoming`、`mustRespond=false`、将己方撤回动作映射为 `"withdraw"`、输出 `ContractOffered (awaiting player decision; ...)` 状态并过滤条款片段提取俱乐部与费用）及 `BuildTransferActivityNote`（使用 v2.2 工具名 `propose_transfer_action(section="respond_offer")` 并明确提示不要对等待答复的己方签约调用 `withdraw`）。
  - `src/Fm27AiAssistant.Core/Agent/AgentToolRegistry.cs`、`McpToolConsolidation.cs`、`NativeClubAndTransfers.cs`、`NativeClubAndTransfers.FullAuto.cs`：在 `respond_offer` schema 与执行器中支持 `"withdraw"`；检测右侧顶部 `"出价"` 标记并传入左侧卡片副标题；将 `QueryTransferOffersAutoNavAsync` 挂载等待升级为最多 6×250ms 轮询。
  - 版本升至 `2.2.8`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **660/660** 通过（新增 `V228TransferActivityRulesTests` 5 项）。
- 141 实机验收（`v2.2.8.0`，正式档 `FM27-AUTO-2026-07-15.fm`，`2029-09-01` 纯只读验收）：
  - 直接从 `Portal` 首次调用 `get_transfers_and_contracts(section="offers")` 即完整返回全部 4 条：
    - `本·戈德弗雷`、`布鲁诺·昂耶马齐`、`达乌达·古因多` 全部显示真实姓名（零 `"合同"`）、`direction="Outgoing"`、`mustRespond=false`、`availableActions=["withdraw"]`、`status="ContractOffered (awaiting player decision; ...)"`；`阿德里安·阿塔纳索夫斯基` 显示 `direction="Outgoing"`、`status="ContractRejected (...)"`、`availableActions=[]`；`note` 明确给出不要误点 `withdraw` 的异步等待说明。
  - 正式档无损核验：`FM27-AUTO-2026-07-15.fm`（`2029-09-01`，柏林赫塔，`full_auto`，`autoCheckpointBeforeMatch=false`）SHA-256 `DFCA185AC0534C61CF2CF88E3D176ECC4A57ADD9B54B0DDF422AE441A1A736CB` 前后完全一致，临时下载目录与计划任务已清理。
- 发行资产：`FM27AiAssistant-v2.2.8-win-x64-full.zip`（SHA-256 `5a6447a609d2f38fa517b1849b3c55b18f680eccaf7a25e902b6eaa7b023dff4`）、`FM27AiAssistant-v2.2.8-hermes.zip`（`b563642cbce3cea7f6bf997fc3fd9ff97ea2200f1a612dad687eba42a5c9346c`）。

## 2026-12-08 v2.2.7 修复赛前 `submit_team` 延迟弹窗漏报、`SquadNumbers`「清除」按钮伪 `PlayerChat` 及球衣号码可用范围/回读缺失（issue `7e6d177849`）

- 根因（issue `7e6d177849`、Hermes `#70` 调用轨迹与 141 实机核查证实）：
  1. **`submit_team` 未轮询延迟弹出的 `阵容选择` 弹窗或 `SquadNumbers` 切屏**：`NativeMatchDayFlow.ExecuteControlMatchFlowAsync` 仅对 `PreMatchTeamTalk`/`KickOffReady` 的 `proceed_stage`/`kick_off` 做 2.5s 轮询，对 `submit_team` 仅等 550ms 即返回 `Applied (PreMatchLineup -> PreMatchLineup)`，漏报约 1s 后弹出的 `阵容选择` 对话框，迫使 Agent 盲试或截屏。
  2. **`SquadNumbers` 页面「清除」按钮被误判为伪 `PlayerChat`**：`ReadActiveConversationOnMainThread` 仅屏蔽了 `Tactics`/`SubmitTeam`/`TeamNews`，进入 `SquadNumbers` 后 `StandardButton["清除"]`（带 `SpeakToAction`）被合成唯一选项「清除」的伪 `PlayerChat`，劫持 `stage="Conversation"` 并阻塞 `advance_game`。
  3. **`shirt_numbers` 报 `availableNumbers=[]`（`48 taken, 0 free`）无范围/受限提示、旧会话缓存与 `auto_assign` 盲报**：柏林赫塔 51 人注册名单中 2–49 号共 48 个外场号码全满、仅 1 号对门将开放（外场下拉禁用），旧逻辑仅扫第一个下拉框且不报告范围/禁用号，导致 Agent 盲猜 5 次号码；`FindSquadNumbersSessionBaseOnMainThread` 取首个匹配路径易读到旧缓存会话；`auto_assign` 执行后未回读 `canConfirm`/`needsNumber`；`NativeGameFlow` 的 `SquadNumbers`/`TransferOffer` blocker 仍残留 v2.1 旧工具名。
- 实现：
  - `src/Fm27AiAssistant.Core/Domain/MatchKickoffRules.cs`：新增 `IsNonConversationContinueState`（覆盖 `SquadNumbers`/`SquadRegistration`/`Registration`/`SquadSelection` 等）、`IsNonConversationActionLabel`（过滤「清除」/「Clear」/「自动选择」等工具栏按钮）及 `FormatSubmitTeamOutcome`（显式回报弹窗标题与按钮、`SquadNumbers` 入口或未推进时的 `PendingInGame`）。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeMatchDayFlow.cs`：将 `submit_team`（`PreMatchLineup`）纳入最多 6×400ms 推进轮询并按 `FormatSubmitTeamOutcome` 返回精准状态与指引。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeInboxAndTalk.cs` & `NativeGameFlow.cs`：在 `IsNonConversationContinueState` 画面直接返回非会话并过滤工具栏按钮；更新 `SquadNumbers`/`TransferOffer` blocker 的 `SuggestedTool` 为 `get_registration_and_numbers` / `get_transfers_and_contracts`。
  - `src/Fm27AiAssistant.Core/Models/ShirtNumberChoices.cs` & `src/Fm27AiAssistant.Plugin/Runtime/NativeClubAndTransfers.cs`：`ShirtNumberAvailability` 新增 `MinOffered`/`MaxOffered`/`DisabledNumbers`/`FormatAvailabilityHint()`，扫描多个可见下拉框并在 `get_registration_and_numbers`、`assign` 拒单和 `confirm` 失败中直接给出号段范围、受限号（如 `[1]`）与下一步建议；`FindSquadNumbersSessionBaseOnMainThread` 优先选择带活跃可见行绑定的最新会话；`auto_assign` 补齐回读、`confirm` 补齐挂载重试。
  - 版本升至 `2.2.7`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **655/655** 通过（新增 `V227SubmitTeamAndShirtNumbersTests` 3 项）。
- 141 实机验收（`v2.2.7.0`）：
  - `shirt_numbers`：零伪 `PlayerChat`；`note` 精准输出 `range 1..49, 48 taken, 0 free; restricted/disabled (e.g. GK-only): [1]` 与 `auto_assign` 指引；`assign(24)` 拒单直接附带完整 `Availability` 提示；`auto_assign` 返回 `Applied` 回读；`TransferOffer` blocker 已更新为 `get_transfers_and_contracts` / `propose_transfer_action`。
  - `2029-08-18` 足协杯赛前 `submit_team`：清晰回报 `阵容选择` 弹窗（`稍等`/`好的`）及进入 `MatchDay / Match` 零伪 `PlayerChat`。
  - 注：本次 QA 期间 Hermes `#70` 会话仍在后台运行并在 14:17:11 自行保存了 `FM27-AUTO-2026-07-15.fm`（`2029-08-17`，分支 `fm27-auto-2026-07-15-fm-fb1e0aaa94d8`，正式档有效无损；后续部署 QA 前应先暂停活跃 Hermes 会话再切换 QA 副本）。已清理 `FM27-V227QA.fm`、下载目录与计划任务，并重启 FM27 `v2.2.7.0` 载入 `FM27-AUTO-2026-07-15.fm`（`full_auto`, `autoCheckpointBeforeMatch=false`）。
- 发行资产：`FM27AiAssistant-v2.2.7-win-x64-full.zip`（SHA-256 `17a7d18eb06839880af31598f2e6c376ee2ffefeaf43ed91495a7d3e08ea4819`）、`FM27AiAssistant-v2.2.7-hermes.zip`（`8215c4d5aa36936c8ddab53b95a90876bbad133749f14afbbe3a97b18b81adc1`）。

## 2026-12-08 v2.2.6 修复比赛中暂停被误判为 `KickoffTransition` 导致无法恢复（issue `ea532e179c`）及收件箱「观看精彩片段」下拉伪 `PlayerChat` 阻塞

- 根因（issue `ea532e179c` 与 141 实机 QA 证实）：
  1. **比赛中暂停永久卡死在 `KickoffTransition`**：FM27 在整个直播比赛期间（`FirstHalf` / `SecondHalf`）持续保留 `continue.State == "MatchLoading"`，而右上/底栏实际已挂载启用的 `playpause[](MatchTogglePlayPauseEventContext)`。旧版 `ReadReadinessOnMainThread` 在 `IsPaused == true` 时只要见到 `continueState == "MatchLoading"` 就直接返回 `KickoffTransition`，导致 `wait_for_match_event(auto_pause_on_event=true)` 到达 10' 暂停后，`control_match_flow(action="resume")` 反复进过渡等待循环报 `PendingInGame`，`wait_for_match_event(resume_first=true)` 直接报 `reason="match_loading"`。
  2. **收件箱赛后新闻「观看精彩片段」下拉伪 `PlayerChat`（141 实机 QA 现场捕获）**：`NativeInboxAndTalk.CollectConversationOptionsOnMainThread` 复用 `IsInboxResponseDropdown` 时未排除 `MessagesTool` / `MessagesToolBlockMessageContent` 内部的下拉框，导致停留在 `Inbox` 浏览赛后新闻（含 `观看精彩片段: 进球/关键/加长/综合`）时合成伪 `PlayerChat` 阻塞 `advance_game`。
- 实现：
  - `src/Fm27AiAssistant.Core/Domain/MatchKickoffRules.cs`：新增纯规则 `ClassifyMatchReadiness(...)`，当 `hasPlayPauseButton == true` 或 `period` 已进入 `FirstHalf`/`SecondHalf`/`ExtraTime`（非 `KickOff`）且无过渡按钮（「准备中」）时，比赛中暂停一律返回 `ActionRequired`（绝不误判为 `KickoffTransition`）；扩展 `NonConversationDropdownMarkers` 过滤「观看精彩片段」/「Watch Highlights」。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeMatchDayFlow.cs`：追踪 `hasPlayPauseButton`（`MatchTogglePlayPause`）并委托 `MatchKickoffRules.ClassifyMatchReadiness`；`ExecuteControlMatchFlowAsync` 在 `action == "resume"` 且 `AvailableFlowActions` 含 `"resume"` 时直接执行播放/暂停切换。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeInboxAndTalk.cs`：新增 `IsInsideInboxMessagePanel(el)` 并在 `CollectConversationOptionsOnMainThread` Pass 2 中跳过 `MessagesTool`/`MessagesToolBlockMessageContent` 内下拉框与非会话下拉项（同时保留其作为 `get_inbox` 消息动作的正常可见性）。
  - 版本升至 `2.2.6`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **652/652** 通过（新增 `MidMatchPauseWithMatchLoadingContinueStateIsActionRequiredNotKickoffTransition` 与 `WatchHighlightsDropdownIsFilteredAsNonConversationOption`）。
- 141 实机端到端验收（`v2.2.6.0`，独立副本 `FM27-PauseQA.fm`，推进 `2029-07-14 -> 2029-07-18` 友谊赛开球至 18'）：
  - `2029-07-14` 收件箱赛后新闻（「观看精彩片段」下拉）零伪 `PlayerChat` 顺畅推进。
  - 精确复现 `ea532e179c`：`wait_for_match_event(auto_pause_on_event=true, minute_interval=5, until_minute=12)` 在 12' 触发暂停后，`get_match_day_flow` 返回 `readiness="ActionRequired", isPaused=true, availableFlowActions=["resume", "set_playback"]`（非 `KickoffTransition`）。
  - `control_match_flow(action="resume")` 立即返回 `Applied`（`FirstHalf (paused=True) -> FirstHalf (paused=False)`, `readiness="Playing"`）。
  - 13' 手动 `pause` 后调用 `wait_for_match_event(resume_first=true, auto_pause_on_event=true, until_minute=18)`：`resumedBeforeWait=true`、未出现 `match_loading`，顺利推进至 18'（`reason="checkpoint"`, `pausedByTrigger=true`，完整 11+6 阵容/替补与 `subsRemaining=15` 回读）。
  - 正式档无损恢复：`FM27-AUTO-2026-07-15.fm`（`2029-07-14`，柏林赫塔，`full_auto`，`autoCheckpointBeforeMatch=false`）SHA-256 `801270B63FBE1D458D8F25079E7CE3E6DD1EBBD2A8F8A3FB3DF03D58485CF352` 前后完全一致，清理全部临时文件与计划任务。
- 发行资产：`FM27AiAssistant-v2.2.6-win-x64-full.zip`（SHA-256 `c22ed830fb425c376002aed5ba442bac731595fdd7281ad8272d411a5c7b8b5c`）、`FM27AiAssistant-v2.2.6-hermes.zip`（`dc114a33a34a6c8fdad9de4757d2154a085c6996f6c44a9fecf3769485a2cfae`）。

## 2026-12-08 v2.2.5 修复 `StepOntoThePitch`（「前往场边」）无法触发开球、赛前 `Tactics` 快速挑选下拉伪 `PlayerChat` 及直调工具 `isError` 遗漏

- 根因（issue `31d529767f` 与 141 实机 UI Probe 证实）：
  1. **`StepOntoThePitch` 被误归类为被动过渡态并移除可执行按钮**：`v2.2.4` 将 `StepOntoThePitch` 放入 `TransitionContinueStates`，导致 FM27 赛前更衣室讲话结束、等待点击启用按钮 `continue-button[前往场边](EventFmxTeamTalkProcessTalk, MatchContinueEventContext)` 时，`ReadMatchDayFlowOnMainThread` 反而把 `proceed_stage`/`kick_off` 从 `availableFlowActions` 移除并拒绝点击，比赛永久停在 `KickoffTransition` 1′。
  2. **赛前 `Tactics` 页伪 `PlayerChat`（7 项下拉）**：`NativeInboxAndTalk.IsInboxResponseDropdown` 捕获了战术页的「快速挑选」下拉框（`快速挑选`/`没有选择限制`/`挑选轮换阵容`/`包括希望之星`/`管理球队阵容`/`挑选角色`/`清除`），使 `options.Count == 7` 触发伪 `Conversation (PlayerChat)` 阻塞。
  3. **直调工具 `isError=true` 遗漏**：`GameToolSession.ReadOrStageAsync:203` 对返回 `ok=false` 的直调工具（如比赛中 `manage_save_game` 报 `CanSave=false`）仍设置了 MCP wire `isError=true`。
- 实现：
  - `src/Fm27AiAssistant.Core/Domain/MatchKickoffRules.cs`：将 `StepOntoThePitch` 移出被动过渡态并新增 `IsActionablePreMatchContinueState`、`IsPreMatchLineupContinueState`、`IsNonConversationDropdownOption`、`FormatActionablePreMatchNote`；`HasMatchFlowProgressed` 纳入 `continueState` 变化判定。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeMatchDayFlow.cs`：存在启用且非「准备中/Loading」的 `continue-button`（`和球队讲话`/`前往场边`/`开球`/`下半场`）时统一报 `readiness="ActionRequired"`（`phase="PreMatchTeamTalk"`/`"KickOffReady"`），同时提供 `kick_off` 与 `proceed_stage`；新增 `TryPressMatchButton` 与赛前推进后最多 2.5s 状态变化轮询；仅在真正的「准备中 / Preparing / Loading」期间报 `KickoffTransition`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeInboxAndTalk.cs`：在 `Tactics`/`SubmitTeam`/`TeamNews` 画面直接返回非会话状态，并在下拉收集时过滤「快速挑选」选项。
  - `src/Fm27AiAssistant.Mcp/GameToolSession.cs`：直调工具结构化拒单统一返回 wire `isError=false`。
  - 版本升至 `2.2.5`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **650/650** 通过（扩展 `V224MatchFlowAndCircuitBreakerTests` 覆盖 `StepOntoThePitch`/`前往场边`/快速挑选过滤/`continueState` 推进判定）。
- 141 实机端到端验收（`v2.2.5.0`，独立副本 `FM27-KickoffQA.fm`，推进 `2029-07-14 -> 2029-07-18` 友谊赛开球）：
  - `Tactics` 画面：`stage=MatchDay, activeConversationType=None, conv_active=False`，彻底消除伪 `PlayerChat`（零 workaround）。
  - 完整赛前链路全自动跑通（零截图）：`submit_team` → `respond_dialog(阵容选择)` → `PreMatchTeamTalk (和球队讲话, ActionRequired)` → `proceed_stage` → `KickOffReady (前往场边, StepOntoThePitch, ActionRequired)` → `respond_conv` + `proceed_stage` → `KickoffTransition (准备中)` → `KickOffReady (开球, WarmUp, ActionRequired)` → `proceed_stage` → **`FirstHalf (Playing, paused=False)` 实机开球成功**！
  - 比赛中调用 `manage_save_game(save)` 实测 `wire_isError=False`、`ok=false`。
  - 正式档无损恢复：`FM27-AUTO-2026-07-15.fm`（`2029-07-14`，柏林赫塔，`full_auto`）SHA-256 `801270B63FBE1D458D8F25079E7CE3E6DD1EBBD2A8F8A3FB3DF03D58485CF352` 前后完全一致，清理全部临时文件与计划任务。
- 发行资产：`FM27AiAssistant-v2.2.5-win-x64-full.zip`（SHA-256 `a8877cbcfaa006fb3699f8fdba53486185a3b2c6844e3c675928c59e327b9047`）、`FM27AiAssistant-v2.2.5-hermes.zip`（`501139231f773323f30eb41df05bf518ffdf0543d22aee738920cf477a005ca8`）。

## 2026-12-08 v2.2.4 修复 `KickoffTransition` 伪 `Applied` 卡死、半场换人提示与 MCP 业务拒单触发 Hermes 60s 熔断

- 根因（issues `c7f3be3b1d`、`aaddec4002` 与 Hermes `mcp_tool_handlers.py` 实机取证）：
  1. **连续 3 次业务拒单触发 Hermes 60s 全局熔断（连只读工具一起被封）**：Hermes `tools/mcp_tool_handlers.py:801` 会将任何 `CallToolResult.isError = true` 包装为 `{"error": ...}` 并计入 `_server_error_counts`；3 次后直接打开 60s 熔断器封锁整个 `fm27` 服务（含只读 `get_live_match_state`）。旧版 `GameToolSession` 对普通参数/游戏状态拒单（`InvalidOperationException` / `ArgumentException` / `VerificationStatus.Failed`）也设置了 `isError = true`。
  2. **`KickoffTransition`（`StepOntoThePitch` / 按钮「准备中」）误推 `proceed_stage` 并谎报 `Applied`**：FM27 球员入场过渡期右上角按钮仍叫 `continue-button` 但文案为「准备中」，`ReadMatchDayFlowOnMainThread` 仍宣传 `availableFlowActions=["proceed_stage"]`，而 `ExecuteControlMatchFlowAsync` 未校验状态是否推进即返回 `Applied (FirstHalf -> FirstHalf)`，迫使 Agent 截屏猜状态。
  3. **半场换人误导提示 & `canMakeSubstitution` 口径**：半场更衣室画面（`HalfTime`）不挂载球场底栏（`lineupSource=none`），但旧 `DescribeMissingLineupReadback` 在 `dialog=none, panel=None` 时仍提示「调用 `close_panel` 或 `respond_dialog`」，且 `get_live_match_state` 仍可能返回 `canMakeSubstitution=true`。
  4. **赛前阵型页关闭对话框后残留伪 `PlayerChat`**：`Tactics`/`SubmitTeam`/`StepOntoThePitch` 画面上 `continue-button` 的 `ClosePanel` 或缓存 `.bubble.Text` 在 `options.Count == 0` 时被误判为活跃会话。
- 实现：
  - 新增 `src/Fm27AiAssistant.Core/Domain/McpErrorClassification.cs` 与 `MatchKickoffRules.cs`。
  - `src/Fm27AiAssistant.Mcp/GameToolSession.cs`：仅真正 IPC/传输/超时/坏图异常设置 MCP wire `isError=true`；所有游戏状态/参数/提案拒单返回 `isError=false` + `{"ok":false,"status":"Rejected"|"Failed",...}`，彻底避免触发客户端熔断。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeMatchDayFlow.cs`：识别「准备中 / Preparing / Loading」及 `StepOntoThePitch`，不再在 `KickoffTransition` 宣传/盲点 `proceed_stage`；`Note` 直接给出 `continueState` 与按钮文案并指引 `wait_for_state_change(until="match_ready")`；若在 `KickoffTransition` 调用 `proceed_stage`/`kick_off`/`resume` 则先轮询等待最多 6s，未推进时返回 `PendingInGame`（绝不谎报 `Applied`）；`HalfTime` 更衣室画面也在 `Note` 中给出明确指引。
  - `src/Fm27AiAssistant.Core/Actions/ActionExecutionEngine.cs` 与 `GameStateReader.cs`：`DescribeMissingLineupReadback` 改为分阶段精准指引（半场提示先 `proceed_stage` 进下半场再换人，不再误导 `close_panel`）；`lineupSource=="none"` 时 `CanMakeSubstitution=false`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeInboxAndTalk.cs`：过滤谈判按钮，且在赛前/过渡态 `options.Count==0` 时不合成伪 `PlayerChat`。
  - 版本升至 `2.2.4`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **649/649** 通过（新增 `V224MatchFlowAndCircuitBreakerTests` 6 项）。
- 141 实机验收（`v2.2.4.0`，正式档 `FM27-AUTO-2026-07-15.fm`，`2029-07-14`）：
  - 连续 4 次发送被拒的 `propose_match_substitution` 实机 wire 验证：`isError` 全部为 `false`、`ok=false, status="Rejected"`，紧接 `get_status` / `get_game_flow_state` 零熔断瞬时返回。
  - 正式档 SHA-256 `801270B63FBE1D458D8F25079E7CE3E6DD1EBBD2A8F8A3FB3DF03D58485CF352` 前后完全一致（无损），恢复 `full_auto`（`autoCheckpointBeforeMatch=false`），清理全部临时文件与计划任务。
- 发行资产：`FM27AiAssistant-v2.2.4-win-x64-full.zip`（SHA-256 `f27b1919cf8fca99e7c3ab4265056f4e80b12aeafba86a4d64350828f9bef1c9`）、`FM27AiAssistant-v2.2.4-hermes.zip`（`b58af3f9e1c5b4e3223e4c0d22bd158a5683b3d844c48da5d98597054df40985`）。

## 2026-12-08 v2.2.3 修复续约谈判误判失败（`SpeakToAction` 误点 + 异步签约回读缺失 + 阶段/球员串台）

- 根因（issue `6cabe593e1` 实机截图与 UI Probe 证实）：
  1. **FM27 续约本身是异步签约（1–4 天后收件箱生效），但 MCP 回读与反馈严重误导**：
     - 实机验证塔利布（`2000280742`）此前续约**其实已经成功签约**（`2033-06-30`，`€7500/周`）；布赫曼（`2000171001`）在点击 `确认协议` 后界面全部变绿、经纪人回复「我认为这些谈判相当具有建设性。我的球员会尽快做出决定…」，合同报价已正式提交。
     - 但 `ExecuteRealContractOfferAsync` 从未调用 `RecordContractProposal`，`ReadContractNegotiationOnMainThread` 也从未读取经纪人反馈、实时周薪、合同年限和球员姓名，导致即使在已敲定的绿屏上仍返回 `stage="Terms", submittedToGame=false, nextAction="propose_contract_offer(submit_offer)"`。
  2. **危险的裸 `ClickButtonWithEvent("SpeakToAction")` 兜底**：
     - 谈判页右侧全部按钮（`确定承诺`/`合同谈判`/`推荐条款`/`确认协议`/`取消协商`/`退出会谈`/`调整预算`）共用同一事件 `SpeakToActionEventContext`。当 Agent 误在绿屏再次调用 `submit_offer` 或提前调用 `finalize` 时，裸兜底会盲点第一个 `SpeakToAction` 按钮（即 `退出会谈` 或 `取消协商`）还谎报 `Applied`。
  3. **多处关联缺口**：`set_promises` 点击 `确定承诺` 后 FM27 还会出现中间按钮 `合同谈判` 才进入条款页；`start_renewal` 未校验已打开面板是否属于同一球员，且可能将谈判按钮误识别为 `PlayerChat`；`length_years` 与 `playing_time` 参数未真正写入下拉框；`walk_away` 点击 `取消协商` 若触发 `停止谈判 — 你是否也想撤回之前的报价?` 未上报 `PendingInGame`。
- 实现：
  - 新增 `src/Fm27AiAssistant.Core/Domain/ContractNegotiationRules.cs`：纯规则覆盖中英文按钮分类、操作白名单、面板阶段分类（新增 `ReadyToFinalize` / `BrokenDown`）、经纪人发言提取、球员报告姓名提取、年限/出场时间下拉匹配及「撤回之前报价」弹窗识别。
  - 更新 `src/Fm27AiAssistant.Core/Models/NegotiationStage.cs`：新增 `ReadyToFinalize` / `BrokenDown` 阶段并在有 `AvailableActions`/`AgentComment` 时走精准分类，保持全部历史单测 100% 兼容。
  - 更新 `src/Fm27AiAssistant.Plugin/Runtime/NativeFormAndPersonHelper.cs`、`NativeClubAndTransfers.cs`、`NativeClubAndTransfers.FullAuto.cs`：
    - 彻底移除裸 `ClickButtonWithEvent("SpeakToAction")` 兜底，改为按 `ContractActionKind` 精准点击并严格拦截跨阶段/跨球员误操作。
    - `ReadContractNegotiationOnMainThread` 完整回读球员名、周薪、年限、出场时间与经纪人回复。
    - `set_promises` 接入 `playing_time` 并自动连续穿过 `确定承诺 -> 合同谈判`；`submit_offer` 接入本地化周薪关键词（`工资`/`薪资`/`Wage`）与 `length_years`；`finalize` 等待绿屏确认、记录 `SubmittedToGame=true`、自动点 `退出会谈` 收口，并明确告知 FM27 续约需推进 1–4 个游戏日等待签约邮件；`walk_away` 遇到「撤回之前报价」弹窗时返回 `PendingInGame`。
  - 版本升至 `2.2.3`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **643/643** 通过（新增 `V223ContractNegotiationTests` 6 项）。
- 141 实机验收（独立副本 `FM27-ContractQA.fm`，柏林赫塔 `2029-06-23`）：
  - 蒂姆·戈勒尔（`2000180805`）：`start_renewal` 打开 `Promises`；跨球员 `start_renewal(布赫曼)` 与跨阶段 `submit_offer` 均精准返回 `Rejected`；`set_promises(playing_time="重要球员")` 顺利穿过 `确定承诺 -> 合同谈判`；`finalize` 敲定 `€12,250/周, 3 年` 并自动退出绿屏，回读 `stage="Submitted", submittedToGame=true`。
  - 紧接背靠背塔雷克·布赫曼（`2000171001`）：`start_renewal` 完整读回 `wage=€8,250/周, length=1 年` 与经纪人原话；`submit_offer(wage=9000, length_years=1)` 精准识别经纪人接受并返回 `ReadyToFinalize`；`finalize` 点击 `确认协议` 返回 `Submitted` 并提示推进 1–4 天等签约邮件。
  - 正式档无损恢复：`FM27-AUTO-2026-07-15.fm` SHA-256 `ABC4AB8848AD53F1793A7FC4FCCFDE05923140161D74802D42E7BF3612110708` 前后完全一致，已恢复 `full_auto`（`autoCheckpointBeforeMatch=false`），临时文件与计划任务已清理。
- 发行资产：`FM27AiAssistant-v2.2.3-win-x64-full.zip`（SHA-256 `2a38f61e50171a7c7b08da71e8b469a8ca656856af74073d5ee4f5cf5cc41836`）、`FM27AiAssistant-v2.2.3-hermes.zip`（`81affb9e5d320a2c1fbda2f86493db52d2ca8d9d9f52e0b7d3608eb6de1fc8af`）。

## 2026-12-08 v2.2.2 修复 Job Centre 职位申请误投/禁用按钮/多级确认弹窗与 `工作申请中` 状态识别 + 关闭 Hermes `tool_search` 根除 `report_issue` JSON 解析失败

- 根因：
  1. **Hermes `report_issue` 连续 19 次失败**：并非 MCP 服务端故障（直接合法 JSON 调用两次均 `ok=true`），而是 Hermes `fm27` profile 默认启用 `tools.tool_search: auto`，将全部 MCP 工具包进 `tool_call(calls=[...])` 元工具；DeepSeek-V4.1-Flash 在长文本参数下将 `calls` 误字符串化导致 `tool_call 'calls' is not valid JSON`。
  2. **Job Centre 与 `apply_job`/`apply_all_jobs` 四个缺陷**：
     - `JobCentreRowRules` 漏掉 `"工作申请中"` / `"不稳妥"` 状态，导致已投递球队（如 AS 罗马、贝加莫、伯恩茅斯）被漏读或错把末尾财政列 `"安全"/"不安全"` 当作工作状态。
     - `ExecuteManagerCareerActionAsync` 未检查 `rowSelected == false`，当 `club_name`（如英文 `"AS Roma"`）未命中任何中文行时仍继续点击默认第 0 行（伯恩茅斯）的「申请执教」并误报 `Applied`。
     - 选中行后未核验右侧详情面板标题（`<俱乐部>经理职位`），且未区分「申请执教」按钮处于禁用状态（灰色不可点）与按钮不存在。
     - `apply_all_jobs` 会触发连续两级「请确定」模态框，旧 `ConfirmDialogIfOpenAsync` 仅等待 500ms 点一次即返回 `Applied`，残留未确认弹窗。
- 实现：
  - `src/Fm27AiAssistant.Core/Domain/JobCentreRowRules.cs`：新增 `"工作申请中"` / `"申请中"` / `"不稳妥"` / `"Pending"` / `"Under Review"` 识别、`IsApplicationPending`、`FormatRole()`（明确输出 `"Vacant (Applied)"`）与 `MatchesDetailHeader()`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeJobCentreController.cs`：
    - `SelectJobRowOnMainThread` 返回 `(Selected, MatchedClub, Error)`，`club_name` 未命中任何可见行立即返回 `Failed` 并列出真实本地化俱乐部名，绝不回落误投第 0 行；同步通过 `SIRadioButton` + `StreamedListView.ListElement.SelectionInternal.SetSelected` 切换选中行。
    - 选中行后轮询最多 1.6s 核验右侧详情面板 `<俱乐部>经理职位` 标题与目标俱乐部一致才允许点击申请。
    - 新增 `TryClickActionButtonStateOnMainThread` 明确区分 `Clicked` / `Disabled` / `NotFound`，按钮禁用时返回 `Rejected` 与真实原因。
    - 新增 `ConfirmDialogsIfOpenAsync` 轮询连续确认最多 3 个串联模态框，若有残留弹窗返回 `PendingInGame`。
  - 版本升至 `2.2.2`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
  - Orange Pi Hermes `fm27/config.yaml`：在 `tools.tool_search.enabled` 设置为 `"off"`（利用 v2.2.0 精简后的 49 工具直接原生暴露），消除 `tool_call` 双重嵌套 JSON 报错。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **637/637** 通过（新增 `V222JobCentreApplyTests`）。
- 141 实机验收（独立副本 `FM27-JobApplyQA.fm`，柏林赫塔 `2029-06-17`）：
  - `get_club_management(section="job_centre")` 返回全部 16 行，清晰呈现 `[06] AS罗马 | Vacant (Applied) | 意甲联赛 · 意大利 · #3 · 世界闻名 · 工作申请中 · 财政:富裕` 与 `[14] 切尔西 | Manager: 佩普·瓜迪奥拉 | ... · 不稳妥`。
  - 英文错名 `apply_job(club_name="AS Roma", job_index=5)` 立即安全拦截返回 `Failed`（`Club 'AS Roma' did not match any visible Job Centre row`），未误投第 0 行。
  - `apply_job(club_name="拜耳04勒沃库森")` 核验标题后精准识别禁用按钮返回 `Rejected`；非第 0 行 `apply_job(club_name="浙江队")` 成功切换右侧面板至 `浙江队经理职位` 并准确识别禁用状态返回 `Rejected`。
  - 正式档无损恢复：`FM27-AUTO-2026-07-15.fm` SHA-256 `DC461CC56CA363352BA3286272ABD4B849335CF006E352F9D1BC097D5EFCD57C` 前后完全一致，已恢复 `full_auto`（`autoCheckpointBeforeMatch=false`），临时文件与计划任务已清理。
- 发行资产：`FM27AiAssistant-v2.2.2-win-x64-full.zip`（SHA-256 `0882a391f1645cc360053b7b3b0dd111a71dfa35f591b853e894d8868da651f5`）、`FM27AiAssistant-v2.2.2-hermes.zip`（`a91e258f18d10f856314fa8cf6f9fc379c5b1b84dbbd9010ebe6c83146ca009d`）。

## 2026-12-08 v2.2.1 修复 Job Centre 空缺职位总返回空（宽屏列错位 + 异步行绑定）并加固续约菜单诊断 / 纯姓名查找 / `walk_away`

- 根因：
  1. **Job Centre（`get_club_management(section="job_centre")` 与 `apply_job`/`declare_interest`）总返回空**：
     - `NativeJobCentreController.cs` 的 `ReadJobCentreOnMainThread` 与 `SelectJobRowOnMainThread` 硬编码把 `cells[4]` 当作「工作稳定性」状态列；在 1920×1200 宽屏 8 列布局（`当前主帅 | 球队 | 联赛 | 俱乐部评分 | 国家或地区 | 排名 | 工作稳定性 | 财政`）下 `cells[4]` 读到国家或排名数字，导致页面上全部 20 个真实空缺（含 AS 罗马、拜耳 04 勒沃库森、伯恩茅斯、贝加莫）被过滤成 `[]`。
     - `TryOpenJobViewAsync` 在 250ms 见到「申请所有职位」按钮即提前返回，未等 `StreamedListView` 绑定完整俱乐部与联赛文本（首帧半绑定行甚至会把声望 `世界闻名`/`享誉一方` 错排到 `cells[1]`）。
  2. **续约入口 `start_renewal` 排查与加固**：
     - 实机验证同档下塔利布（`2000280742`）与同日到期的布赫曼（`2000171001`）`start_renewal` 均正常 `Applied`；唯独贝内尔（`2000197399`）因已签未来转会预合同（菜单含 `PlayerCancelFutureTransfer`），FM27 本身不提供「提供新合同」选项。但旧版 `InvokePersonContextActionAsync` 仅打印前 12 项启用条目（全被转队/预备队时长占满），掩盖了真实原因；此外 `OpenPersonProfileAsync` 仅传姓名时找不到 `PersonReference`，`walk_away` 在 `Promises` 阶段未匹配「取消协商」。
- 实现：
  - 新增 `src/Fm27AiAssistant.Core/Domain/JobCentreRowRules.cs`：纯规则 `TryParseRow` / `IsJobStatusCell` / `IsReputationCell`，从第 3 列起从左到右扫描状态列（避免与末尾财政列「安全/不安全」混淆）、拒绝半绑定声望占位行，同时兼容 5 列紧凑与 7/8 列宽屏布局。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeJobCentreController.cs`：读取与选行共享 `JobCentreRowRules.TryParseRow`；新增 `WaitForJobCentreRowsAsync` 轮询等待全列绑定稳定（最多 10×250ms），冷启动首次调用即可直接返回完整空缺列表；`isJobControl` 补齐「申请执教」「公开表示对这个职位感兴趣」。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeContextMenuHelper.cs`、`NativeFormAndPersonHelper.cs`、`GameStateReader.cs`、`NativeClubAndTransfers.FullAuto.cs`、`NativeClubAndTransfers.cs`：遍历全部匹配 `PersonReference` 的菜单并检查禁用项；诊断优先置顶 `Contract`/合同条目并限制批量转会/预备队条数；若检测到 `PlayerCancelFutureTransfer` 直接提示已有未来转会无法续约；`OpenPersonProfileAsync` 支持已开资料页识别与 `FindVerifiedSquadPersonByName` 姓名反查；`start_renewal` 补齐 `verifiedShortcut` 与可见按钮兜底；`walk_away` 支持精确/子串按钮文案（「取消协商」等）并自动确认后续弹窗。
  - 版本号升至 `2.2.1`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **635/635** 通过（新增 `V221JobCentreAndRenewalTests` 4 项覆盖宽屏 8 列、财政列防混淆、5 列/英文与半绑定声望行拒绝）。
- 141 实机验收（独立副本 `FM27-RenewBugQA.fm`，柏林赫塔 `2029-06-10`）：
  - 冷启动首次调用 `get_club_management(section="job_centre", view="vacancies")` 即返回全部 **16 个完整空缺职位**（含 `[00] 伯恩茅斯 英超 #20`、`[02] 贝加莫 意甲 #8`、`[05] AS罗马 意甲 #3 世界闻名`、`[06] 拜耳04勒沃库森 德甲 #6 誉满大洲` 等），无半绑定声望行。
  - `propose_contract_offer(operation="start_renewal", player_name="塔雷克·布赫曼")` 纯姓名一次 `Applied`；贝内尔诊断清晰输出 `Player appears to have an agreed future transfer (PlayerCancelFutureTransfer present), so FM27 does not allow a renewal.`。
  - 正式档无损恢复：`FM27-AUTO-2026-07-15.fm` SHA-256 `D5BE3EA71682CF8051F680F27262585A9408121B6F652F7D98C1396773A43E65` 前后完全一致，已恢复 `full_auto`（`autoCheckpointBeforeMatch=false`），临时副本与计划任务已清理。
- 发行资产：`FM27AiAssistant-v2.2.1-win-x64-full.zip`（SHA-256 `d422f0792ee68f6c7487d2ab4a27242b7c11fb420ae24baa3abe7e26ec3885ef`）、`FM27AiAssistant-v2.2.1-hermes.zip`（`8e9e5b30052a6acd4523ed7fe39b38b7725ba7c0b6bb2222c27ace8a34931b80`）。

## 2026-12-08 v2.2.0 MCP 工具面精简重构（90 → 49 个高内聚域工具，Schema 体积压缩 51.5%）

- 目标：在不丢失任何玩法能力、不改动 Plugin IL2CPP 运行时执行器、保持全部历史单测兼容的前提下，将 MCP `tools/list` 从 **90 工具 / 67,218 字节（~19,200 tokens）** 合并收敛为 **49 个高内聚域工具（38 Core + 11 Session）**，显著降低每轮 Agent 系统提示开销。
- 实现（`mcode` 实现初版合并层 + 主 Agent 语法修复、契约审计与运行时加固、实机验收与部署）：
  - 新增 `src/Fm27AiAssistant.Core/Agent/McpToolConsolidation.cs`：纯 Facade 路由层，暴露 38 个精简 Core 工具定义并精确投影/路由至底层 `AgentToolRegistry`（收件箱 `get_inbox`、战术 `get_tactics` / 扩展 `propose_tactic_change` 支持 `set_starter`/`set_role`/`set_opposition` 及混合 `batch` 自动升级、定位球与队长 `get_set_pieces_and_roles` / `propose_set_pieces_and_roles`、比赛微调与流控 `control_match_flow` + `propose_match_tweak`、训练 `get_training` / `propose_training_change`、报名与号码 `get_registration_and_numbers` / `propose_registration_and_numbers`、数据库检索 `search_database`、转会与合同 `get_transfers_and_contracts` / `propose_transfer_action`、俱乐部与生涯 `get_club_management` / `propose_club_management`、官方核武 `get_ige` / `propose_ige`，并从 `tools/list` 移除冗余 `get_scouting_and_registration`）。
  - `src/Fm27AiAssistant.Core/Agent/GameToolCatalog.cs` & `AgentToolProposals.cs`：暴露 `McpDefinitions`，执行前先校验合并 Schema、再经 `Resolve` 投影并对目标工具再次执行 `ValidateToolArguments`；`propose_batch` 支持直接传入合并后的 `propose_*` 子项；旧工具名仍保留内部兼容以保证历史核心单测全部通过。
  - `src/Fm27AiAssistant.Mcp/FmMcpTool.cs`、`GameToolSession.cs`、`GameToolSession.Receipts.cs`：Session 工具精简为 11 个（`get_proposal_status` + `wait_for_proposal` → `check_proposal(timeout_seconds=0|1..40)`，`record_story_moment` + `query_story_moments` → `story_moment(operation="record"|"query")`，`get_match_events` → `wait_for_match_event(timeout_seconds=0)`）；同步更新直播自动暂停名单（含 `propose_match_tweak`）、异步 `Processing` 回执规则（`propose_ige`/`propose_transfer_action(bid)`/`propose_registration_and_numbers(shirt_numbers)`/`propose_training_change(week_style)`）与 `nextAction="check_proposal"`；精简 `request_id` 注入描述。
  - 技能与文档：重写 `skills/fm27-mcp-use/SKILL.md` 与 `skills/fm27-tactical-coaching` 以匹配 49 工具契约，更新 `CHANGELOG.md` 与版本号 `2.2.0`（`Directory.Build.props`、`Plugin.cs`）。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **631/631** 通过（新增 `V220ConsolidatedMcpToolsTests` 62 项，`McpBridgeAcceptanceTests` 全面迁至 v2.2.0 49 工具 HTTP MCP 端到端断言）。
- 141 实机验收（独立副本 `FM27-V220QA.fm`，柏林赫塔 `2029-04-20`）：
  - `initialize` 返回 `version=2.2.0.0`，`tools/list` 精确 **49 个工具 / 32,605 字节（较 v2.1.42 的 67,218 字节减少 51.5%）**。
  - 12 项合并只读工具全部 `ok=true`；`propose_tactic_change(operation="set_mentality", mentality="进攻")` 返回 `Processing`（`nextAction="check_proposal"`）并经 `check_proposal(timeout_seconds=0)` 跨会话回收 `Applied`（`当前心态：进攻`）；`propose_batch` 嵌套合并项 `propose_tactic_change(mentality="平衡")` 生效并回读为 `攻守平衡`。
  - 正式档无损恢复：`FM27-AUTO-2026-07-15.fm` SHA-256 `2924D66D1890884AAC07505E1D9C3FCF316308352661B21DAAD3108E6BB7281A` 部署前后完全一致，已回载并恢复 `full_auto`（`autoCheckpointBeforeMatch=false`），临时副本 `FM27-V220QA.fm`、`Downloads\fm27-v220` 与计划任务 `FM27-Launch-v220` 已清理。
- 发行资产：`FM27AiAssistant-v2.2.0-win-x64-full.zip`（SHA-256 `2bbfdbcbf6b46f9ac73978292d066029273d1c3a3e4dcd8a1f8aef86d2cce50e`）、`FM27AiAssistant-v2.2.0-hermes.zip`（`971159a4963c5d30b5e6714ef7b517f3a0224e9dd842f145fb5ae877b47c5e07`）。
- Hermes（Orange Pi）：已将 `fm27-mcp-use` 与 `fm27-tactical-coaching` 同步至 `fm27` 与 `fm27-local`，更新 `SOUL.md`、`fm27-play-notes/SKILL.md`、`GOALS.md`、`BRAIN.md` 中旧工具名引用并重启 `server-hermes`，容器内验证 `version=2.2.0.0`、`tools=49` 与正式档状态正常。

## 2026-12-07 v2.1.42 修复 Hermes 工单 `9a9b1176f1`（空槽位新建不同阵型战术）+ Hermes 文档与上下文全量瘦身自维护机制

- 根因（`9a9b1176f1`）：
  1. `AgentToolProposals.cs` 对 `InitializeTacticAndLineup` 在已有战术时无条件抛 `"This save already has a tactic."`，即使槽位 2/3 为空也无法调用 `propose_setup_wizard(target="tactics")` 新建三中卫等不同阵型。
  2. `GameActionExecutor.cs` 的 `ExecuteInitializeTacticAndLineupAsync` 未对已有战术走战术页 `add-data` 下拉（需 `FindDropdownByBinding("add-data")` + `UpdateDropdownSelectionBinding` + `SelectionEvents`）；向导卡片标签只读 `parts[0]` 误读角标「建议」；且第 2/3 步默认在「建议」标签页（仅 3 套推荐阵型），未在未命中时自动切到 `navigation-tab-default-default[所有]` 标签页。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写初版 + 主 Agent 实机 UI 探针/截图定位修复 `UpdateDropdownSelectionBinding`、角标过滤、自动切「所有」页、正则转义修复与验收）：
  - 新增 `src/Fm27AiAssistant.Core/Domain/TacticCreationRules.cs`：`CanCreateNewTacticInEmptySlot`（仅 3 槽全满才拒绝）、`IsCreateNewTacticMenuItem`、严格阵型数字匹配 `MatchWizardOptionIndex`（指定如 `3-5-2` 时严禁误匹配 `4-3-3 后腰`；未命中返回 `-1` 报出真实可选项）与 `VerifyNewTacticCreated`。
  - `src/Fm27AiAssistant.Core/Agent/AgentToolProposals.cs` & `AgentToolRegistry.cs`：放开空槽位 2/3 建战术，预览标明 `在空槽位 N 新建战术`。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameActionExecutor.cs`：`NavigateAsync("tactics")` 后用 `FindDropdownByBinding("add-data")` + `UpdateDropdownSelectionBinding` 触发新建向导；新增 `ReadTacticCreatorOptionLabel` 跳过「建议/推荐/Recommended」角标与 `TrySwitchTacticCreatorToAllTab` 自动切「所有」标签页；未命中时触发 `EventFmxTacticCreatorCancel` 干净取消向导，不留半开界面。
  - **Hermes 文档瘦身与自维护机制**：
    - `skills/fm27-mcp-use/SKILL.md` 去重重构为现态手册（`33.6 KB → 9.6 KB`，-71%）。
    - `integrations/hermes/fm27-career-rotation/handler.py` 新增 `maintain_workspace_hygiene()`：每次交接自动保留最近 5 场赛报、清理旧俱乐部赛报目录与 stray `.bak*` 文件，并对超预算文件在续接提示中自动注入 `【文档瘦身提醒】`。
    - `integrations/hermes/fm27-career-rotation/SOUL-addendum.md` 新增 `## 文档精简与自维护铁律`（已修 bug 立刻删除、换队/换季即时清前俱乐部资料、单文件硬预算）。
    - Orange Pi `server-hermes` 已全量备份至 `/opt/data/backups/fm-hygiene-20261207/` 后执行瘦身：`/opt/data/workspace/fm/` 从 **2.60 MB → ~34 KB（-98.7%）**（`STATE.json` 250KB→5KB、`BRAIN.md` 275KB→2.5KB、`BUGS.md` 110KB→0.3KB 清空已修历史、`PROGRESS.md` 240KB→1.1KB、清理奥尔良前俱乐部 44 份赛报与 15+ 份 `.bak`、`README.md` 修正旧错 `secondary` 口径）；`/opt/data/profiles/fm27/skills/` 中 `fm27-play-notes/SKILL.md` 从 **181.8 KB → 2.3 KB（-98.7%）**、`fm27-career-project/SKILL.md` 从 **13.2 KB → 2.1 KB（-84%）**，并移除 6 份已过时参考文件。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **569/569** 通过（新增 `V142CreateTacticInEmptySlotTests` 23 项）；`handler.py` 独立 Python 清理与预算告警单测通过。
- 141 实机复现与验收（独立副本 `FM27-TacticSlotQA-v2142.fm`，柏林赫塔 `2029-04-20`）：
  - 调用不存在的 `3-5-2 后腰 拉边`：自动切「所有」标签页、返回全部 12 个真实 FM27 阵型选项、自动取消向导（槽位数维持 1，无脏战术）。
  - 调用「所有」标签页独有的三中卫阵型 `propose_setup_wizard(target="tactics", style="控制球权", ip_formation="5-2-1-2 后腰 边翼卫", oop_formation="5-2-1-2 后腰 边翼卫", quick_pick=true)`：返回 **`Applied`**，成功在 **槽位 2** 建出 `积极进取5-2-1-2 后腰 前腰 - 控制球权`（IP/OOP=`5-2-1-2 后腰 翼卫`，首发 11/11，`tacticCount: 1 → 2`）。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` SHA-256 `2924D66D1890884AAC07505E1D9C3FCF316308352661B21DAAD3108E6BB7281A` 在部署前后与回载后完全一致；已回载并恢复 `full_auto`、关闭赛前自动存档；已清理 `FM27-TacticSlotQA-v2142.fm`、`Downloads\fm27-v2142` 与 `FM27-Launch-v2142`。
- 发行资产：`FM27AiAssistant-v2.1.42-win-x64-full.zip`（SHA-256 `53eda5f019cda3855216c7edd50bd719cd46e2d7e74e2a256ef2f208ccea18b7`）、`FM27AiAssistant-v2.1.42-hermes.zip`（`9761a35e026c3749317a0f3ea1aabecb3c386dea63800cb4f57774d4b652d91c`）。
- Hermes（Orange Pi）：`SKILL.md`（SHA-256 `6efe573b02208e0aaf6727e320bd4bb5583fc7a9272157dfb68d94a7c964e85c`）、`handler.py`（`90a2b911f7eaa88e12f9094b6018aaa5b24282b875e69ff9d69cad5115425367`）、`SOUL.md` 及瘦身后工作区已落盘并重启 `server-hermes`，容器内复验 `version=2.1.42.0` 与正式档正常。

## 2026-12-07 v2.1.41 修复 Hermes 工单 `6b7325a059`（`start_renewal` 误报 `Applied` 与「开始合同协商？」弹窗阻塞）

- 根因：
  1. 对球员调用 `propose_contract_offer(operation="start_renewal")` 点击 `PersonOfferContract` 后，FM27 会弹出原生模态确认框「开始合同协商？」（`你即将在未和球员经纪人沟通的情况下开始与球员进行合同协商。确定现在要开始合同协商吗？`，按钮 `是/否`）。
  2. 原 `start_renewal` 在点击后仅等待 500ms 即盲目返回 `Applied`，未自动确认该确认框、未轮询等待谈判面板真正打开；同时 `ReadContractNegotiationOnMainThread` 未检查模态弹窗，导致 `get_contract_negotiation` 报 `isActive=false, stage=None` 掩盖了弹窗阻塞，`submit_offer` 也只报泛化错误。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent Diff 审阅、补 `IsNegotiationPanelOpen` 仅认 `Promises`/`Terms`/`Started` 面板与部署验收）：
  - 新增 `src/Fm27AiAssistant.Core/Domain/ContractNegotiationDialogRules.cs`：纯规则识别中英文「开始合同协商？」/ `"Enter Contract Negotiations?"` 确认框（含 `Confirm1749837424`）、格式化阻塞弹窗指引 `FormatDialogBlockedNote`，以及 4 分支 `EvaluateStartRenewalOutcome`（面板已开 `Applied` / 对话已开 `Applied` / 其他弹窗阻塞 `PendingInGame` / 未出现面板 `Unverified`）。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeGameFlow.cs`：`TryAnswerDialogOnMainThread` 改为 `internal`，供合同流通过 `FMDialogHandler` 与 UI Toolkit `[DIALOG]` 双路径自动点主按钮。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeClubAndTransfers.FullAuto.cs`：`start_free_agent` 与 `start_renewal` 统一使用 `ContractNegotiationDialogRules`；`start_renewal` 支持幂等复用（仅当 `IsNegotiationPanelOpen` 即 `Promises`/`Terms`/`Started` 为真时）及对已弹出的「开始合同协商？」直接自动点「是」，触发后轮询最长 10s（250ms 步进）确认谈判面板或对话真正打开，永不盲目返回 `Applied`；`submit_offer` / `set_promises` / `finalize` / `walk_away` 失败路径明确指出阻塞弹窗或未开面板原因。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeClubAndTransfers.cs`：`ReadContractNegotiationOnMainThread` 在无打开面板但存在模态框时将 `NextAction` 与 `Note` 设为弹窗阻塞提示。
  - 版本与文档：版本 `2.1.40` → `2.1.41`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md` 与 `skills/fm27-mcp-use/SKILL.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **546/546** 通过（新增 `tests/Fm27AiAssistant.Core.Tests/V141ContractRenewalDialogTests.cs` 11 项）。
- 141 实机复现与验收（独立副本 `FM27-RenewalQA-v2141.fm`，柏林赫塔 `2029-04-16`，托马斯·苏斯洛夫 `playerId=37076659`）：
  - `propose_contract_offer(operation="start_renewal")` 自动确认「开始合同协商？」并打开 `Promises` 谈判界面，返回 **`Applied`**（`readbackAfter="Promises"`），`activeDialog` 已清空。
  - 截图证实苏斯洛夫经纪人（加库·克里克尔）当场拒绝续约（「我的客户对加入你的俱乐部不感兴趣。他的合同就快要到期了，目前正在考虑之后的一切可能出路」），面板仅剩 `退出会谈` 按钮；经 `respond_conversation(action="reply", option_index=0)` 干净退出回到常规界面。
  - 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` SHA-256 `C745357EE17098613683A7A20AA7057AF120471141B023FB6661E12344E02056` 在部署前后与回载后完全一致；已回载并恢复 `full_auto`、关闭赛前自动存档；已清理 `FM27-RenewalQA-v2141.fm`、`Downloads\fm27-v2141` 与 `FM27-Launch-v2141`。
- 发行资产：`FM27AiAssistant-v2.1.41-win-x64-full.zip`（SHA-256 `d13d16ab2a52c6b69475f5e30fd2902a21d1baef897ff59dc89c38c9afe9875c`）、`FM27AiAssistant-v2.1.41-hermes.zip`（`257d0b569d167e93ab450a88e3ab1fc6025092ca825af2093a31f90efb23661e`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.41（SHA-256 `3455aa464d54fc359304daf13bd8214e16c68616123fc3d339ddb3f95041d588`，备份在 `/opt/data/backups/fm27-v2141.v2141/`）；`BUGS.md` 已追加 v2.1.41 修复与验证记录（备份 `BUGS.md.bak-v2141`）；`server-hermes` 已重启并从容器内复验 `version=2.1.41.0` 与正式档状态。

## 2026-12-07 v2.1.40 修复 Hermes BLOCKER 工单 `bac4029648`（比赛精彩片段回放视图卡死，`leave_match` 无法退出）

- 根因：
  1. 在收件箱赛后新闻中点击「观看精彩片段」（经 `PlayerChat` 选项）进入 FM27 3D 比赛回放视图后，`header.Match.IsDuringMatch=false`、`continue.State=CanContinue`、`activeScreen=Inbox`、`game.CanSave=false`，但顶栏存在原生红色「离开比赛」按钮（`MatchExitEventContext`）。
  2. `NativeMatchDayFlow` 与 `NativeGameFlow` 未识别 `MatchExitEventContext`，导致 `get_game_flow_state` 报 `stage=Daily, blockers=[]`、`get_match_day_flow` 报 `phase=NotMatchDay` 且不暴露 `leave_match`；`TryExecuteMatchFlowActionOnMainThread("leave_match")` 只找 `continue-button` 并回退到 `TryTriggerContinueOnMainThread`，误返 `Applied (NotMatchDay -> NotMatchDay)` 而未退出回放，使 `advance_game` 与 `manage_save_game(save)` 全部卡死。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent Diff 审阅、打包部署与实机全链路验收）：
  - 新增 `src/Fm27AiAssistant.Core/Domain/MatchReplayRules.cs`：纯规则判定 `IsMatchExitButtonEvent`、`IsMatchReplayViewer`、`CanTriggerLeaveMatch` 与 `VerifyLeaveMatchOutcome`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeMatchDayFlow.cs`：新增 `HasMatchExitButtonOnMainThread()` 与 `IsMatchReplayOpenOnMainThread()`；`ReadMatchDayFlowOnMainThread` 先探测退出按钮，回放视图下报告 `phase="MatchReplay"`、`isMatchDay=true`、`readiness="ActionRequired"`、`availableFlowActions` 含 `leave_match` 并附 `note`；`TryExecuteMatchFlowActionOnMainThread("leave_match")` 优先点击 `MatchExitEventContext` 按钮，在 `MatchReplay`/`NotMatchDay` 下绝不回退到 Continue；`ExecuteControlMatchFlowAsync` 退出回放后轮询最多 6×400ms 并用 `VerifyLeaveMatchOutcome` 严核（仍在回放时返回 `Unverified`）。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeGameFlow.cs`：`ReadGameFlowStateOnMainThread` 在回放视图下返回 `stage="MatchReplay"`、`canContinue=false`、`blockers=[{kind="MatchReplay", suggestedTool="control_match_flow"}]`；`ExecuteAdvanceGameAsync` 检测到 `MatchReplay` 立即 `Rejected` 并提示先调 `leave_match`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeClubAndTransfers.cs`：`game.CanSave=false` 时若处于回放视图返回专属提示，引导先调 `control_match_flow(action="leave_match")`。
  - 版本与文档：版本 `2.1.39` → `2.1.40`（`Directory.Build.props`、`Plugin.cs`），更新 `AutonomousModels.cs`、`CHANGELOG.md` 与 `skills/fm27-mcp-use/SKILL.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **535/535** 通过（新增 `tests/Fm27AiAssistant.Core.Tests/V140MatchReplayExitTests.cs` 41 项）。
- 141 实机全链路复现与验收（独立副本 `FM27-ReplayQA-v2140.fm`，柏林赫塔 `2029-04-14`，消息 `636222` → `PlayerChat` → `观看精彩片段: 进球`）：
  - 进入回放后 `get_game_flow_state` 报 **`stage="MatchReplay"`**、`canContinue=false`、`blockers=[{kind="MatchReplay", suggestedTool="control_match_flow"}]`。
  - `get_match_day_flow` 报 **`phase="MatchReplay"`**、`isMatchDay=true`、`availableFlowActions=["leave_match", "pause", "set_playback"]`。
  - `advance_game(mode="step")` 报 **`Rejected`** 并提示先调 `leave_match`；`manage_save_game(save)` 报回放专属 `CanSave=false` 提示。
  - `control_match_flow(action="leave_match")` 返回 **`Applied`**（`Exited match highlights/replay viewer (MatchReplay -> NotMatchDay).`）；退出后 `get_game_flow_state` 恢复 `stage="Daily", canContinue=true, blockers=[]`，`manage_save_game(save)` 返回 **`Applied`**（`Saved current game.`）。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` SHA-256 `C62DE242B641E79500196AA34866C698FE2BD050B44E5D06D0F38A1C5F9169E1` 在部署前后与回载后完全一致；已回载并恢复 `full_auto`、关闭赛前自动存档；已清理 `FM27-ReplayQA-v2140.fm`、`Downloads\fm27-v2140` 与 `FM27-Launch-v2140`。
- 发行资产：`FM27AiAssistant-v2.1.40-win-x64-full.zip`（SHA-256 `1eba1781814e4aa3e13d21af8be4d982b5e76a4dffb6c2515e7e91b7267cc19d`）、`FM27AiAssistant-v2.1.40-hermes.zip`（`c52a566adb2675b359eee2f4b690f0b42820309151fb6f93bb6f99564cc3cd84`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.40（SHA-256 `479fa81b7bfc753b3e7959f619a5daa1169015ee6071e00129756eebbab640dd`，备份在 `/opt/data/backups/fm27-v2140.v2140/`）；`BUGS.md` 已追加 v2.1.40 修复与验证记录（备份 `BUGS.md.bak-v2140`）；`server-hermes` 已重启并从容器内复验 `version=2.1.40.0` 与正式档状态。

## 2026-12-07 v2.1.39 修复 Hermes 工单 `6e71a54dd9`（进球后战术确认弹窗语义误判）与 `08f5a3201f`（比赛内 `set_mentality` 找不到下拉）

- 根因：
  1. 比赛中进球后 FM27 弹出原生模态框「确认战术调整」/「Confirm Tactical Changes」（正文「在这个进球后照常进行战术变化」/ "Make tactical changes after this goal"，按钮 `是/否`），其原生语义是 **`primary`/「是」= 保留并照常执行待生效换人与战术调整**、**`secondary`/「否」= 取消并丢弃待生效换人与战术调整**。弹窗快照与 `respond_dialog` 回执未提示该语义，导致 Agent 误选「否」丢弃排队换人（含换下伤员）。
  2. `GameActionExecutor.Tactics.cs` 的 `ExecuteInMatchMentalityAsync` 在比赛底栏心态下拉隐藏/未挂载（`availableMentalities=[]`）时仅尝试绑定节点，从未像 `ExecuteInMatchSwitchTacticSlotAsync` 那样打开比赛内战术浮层，直接报错「比赛画面未找到可用的心态下拉」。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent Diff 审阅、补浮层失败回退绑定兜底与部署验收）：
  - 新增 `src/Fm27AiAssistant.Core/Domain/MatchDialogRules.cs`：纯规则识别中英文「确认战术调整」弹窗（`IsConfirmTacticalChangesDialog`）、生成 `BuildActionGuidance` 语义提示、分类 `ClassifyConfirmTacticalChangesChoice`（显式 `buttonLabel` 优先于泛型 `action`）并生成 `FormatConfirmTacticalChangesOutcomeNote` 结果后缀。
  - `src/Fm27AiAssistant.Core/Models/AutonomousModels.cs` 与 `src/Fm27AiAssistant.Plugin/Runtime/NativeGameFlow.cs`：`ActiveDialogSnapshot` 新增可选 `ActionGuidance`；`ReadActiveDialogOnMainThread` 在 `DialogManager` 与 UI Toolkit 两条路径均填充 `ActionGuidance`；`ExecuteRespondDialogAsync` 在弹窗 `Closed` / `ReplacedByOther` 时向 `Message` 追加保留/丢弃结果说明。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameActionExecutor.Tactics.cs`：`ExecuteInMatchMentalityAsync` 在未找到底栏下拉时自动打开比赛内战术浮层（绝不切到 Portal 战术页），轮询最多 5s（200ms 步进）等待下拉出现、写入心态并等待 500ms 后以 `confirmChanges: true` 确认关闭；若未提交成功则以 `confirmChanges: false` 关闭恢复现场；浮层打开失败时仍继续尝试 `${matchTacticPath}.MentalityDropdown` 绑定回退；回读在 `SettleDelayMs` 后轮询最多 3×300ms，未匹配但存在待生效变化时返回 `PendingInGame`。
  - 版本与文档：版本 `2.1.38` → `2.1.39`（`Directory.Build.props`、`Plugin.cs`），更新 `CHANGELOG.md` 与 `skills/fm27-mcp-use/SKILL.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 **494/494** 通过（新增 `tests/Fm27AiAssistant.Core.Tests/V139InMatchMentalityAndDialogTests.cs` 32 项，覆盖中英文标题/正文匹配、action/label/dialog-label 优先级、outcome note 与 `ActionGuidance` JSON 往返）。
- 141 实机与正式档保护：
  - 部署 `v2.1.39` 至 `192.168.1.141` 并经 Steam 重启，MCP `initialize` 确认 `version=2.1.39.0`。
  - 在独立副本 `FM27-InMatchQA-v2139.fm`（柏林赫塔 `2029-04-09`）验证加载、流状态读回与 `propose_tactic_change(operation="set_mentality", mentality="平衡")` 写入并读回 `攻守平衡`（注：当前正式档距下一场比赛 `2029-04-14` 尚有 5 天且含 `PlayerChat` 对话阻塞，比赛内浮层与进球弹窗路径由 494 项离线单测与编译检查覆盖，待下场实战进一步观察）。
  - 正式档 `FM27-AUTO-2026-07-15.fm` SHA-256 `16B13FD5AE649D6FFC216C2F003A88CBEE8F26D539EC81A3360ED18DD48E8A58` 在部署前后与回载后完全一致；已回载并恢复 `full_auto`、关闭赛前自动存档；已清理 `FM27-InMatchQA-v2139.fm`、`Downloads\fm27-v2139` 与 `FM27-Launch-v2139`。
- 发行资产：`FM27AiAssistant-v2.1.39-win-x64-full.zip`（SHA-256 `d68b8bc71a4be2b74496d185e00ebf53b28da5c549c406943dbf01445d374b05`）、`FM27AiAssistant-v2.1.39-hermes.zip`（`8bce6d3105b8c096ef18260c9ad75f15a940a777bcd70a7e0512219129c0cb91`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.39（SHA-256 `573160d21d18d58909a68a67af25f32a5b3ce2ed507b44eee73fe49cd12753d2`，备份在 `/opt/data/backups/fm27-v2139.v2139/`）；`BUGS.md` 已追加 v2.1.39 修复与验证记录（备份 `BUGS.md.bak-v2139`）；`server-hermes` 已重启并从容器内复验 `version=2.1.39.0` 与正式档状态。

## 2026-12-07 v2.1.38 修复 Hermes 工单 `6aba35e0e2`（新闻发布会下拉框题无选项与 `end_talk` 假阳性回执）

- 根因：
  1. FM27 赛前新闻发布会的「选择一支球队 >」类问题渲染为带 `SpeakToActionEventContext` 的 `GenericDropdown`（13 个球队选项），`NativeInboxAndTalk.ReadActiveConversationOnMainThread` 与 `TryRespondConversationOnMainThread` 仅扫描 `StandardButton` 和 `Gesture` 下拉框，导致 `options` 为空、无法作答；且 `respond_conversation` schema 的 `option_index.maximum=20` 对大联赛下拉项偏紧。
  2. `ExecuteRespondConversationAsync` 固定等 500ms 后无条件返回 `Applied`，未区分对话结束、弹出确认框或状态未变化。
- 实现：
  - 新增 `src/Fm27AiAssistant.Core/Domain/ConversationOptionRules.cs`（下拉排除 `Gesture`、标签格式化、选项签名与 `EvaluateResponse` 严格判定）。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeInboxAndTalk.cs`：抽取统一 `CollectConversationOptionsOnMainThread()`（按钮在前、非 Gesture 的 `SpeakToAction` 下拉项在后，读写完全同序）；`TryRespondConversationOnMainThread` 支持按 `option_index` 触发下拉选择；`ExecuteRespondConversationAsync` 改为 `300ms` + 最多 `8×250ms` 有界轮询并附带 `FlowState`，`end_talk` 仅在对话结束或弹出确认框时返回 `Applied`（否则 `Unverified`）。
  - `src/Fm27AiAssistant.Core/Agent/AgentToolRegistry.cs`：`respond_conversation` 的 `option_index.maximum` 提高至 `100`；版本升至 `2.1.38`，同步更新 `CHANGELOG.md` 与 `skills/fm27-mcp-use/SKILL.md`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 462/462 通过（新增 `V138ConversationDropdownTests` 17 项）。
- 141 实机（独立副本 `FM27-PressDropdownQA-v2138.fm`，柏林赫塔 `2029-04-07` 对阵 VfL 波鸿 1848 赛前发布会）：
  - `get_active_conversation` 完整读回第 6/6 问全部 **13 个下拉框选项**（`选择一支球队: 荷尔斯泰因基尔`、`杜塞尔多夫`、`FC圣保利` 等）。
  - `respond_conversation(action="reply", option_index=0)` 返回 **`Applied`**，成功提交「荷尔斯泰因基尔」并推进到 5 个追问选项。
  - `respond_conversation(action="end_talk")` 返回 **`Applied`**（`ConversationEnded`），退出发布会回到 `Inbox`。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` SHA-256 `EA5A6B278982749996D9E841A040F11D5790D22CDBFE2172494E09074CC96099` 在部署前后与回载后完全一致；已回载并恢复 `full_auto`、关闭赛前自动存档；已清理 `FM27-PressDropdownQA-v2138.fm`、`Downloads\fm27-v2138` 与 `FM27-Launch-v2138`。
- 发行资产：`FM27AiAssistant-v2.1.38-win-x64-full.zip`（SHA-256 `e49691bd99fbbb97dd43b97d6bcb941dbf06428742d35f64fef1ec7dd393dc6d`）、`FM27AiAssistant-v2.1.38-hermes.zip`（`d8a8132e1b5e97abbf1093f5dc9c2f9d02545babeb4c5d0adbda75811c584d0e`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.38（SHA-256 `0eeb79ffc084bb85bcea60445c03623e09200132ca24512a532f4e8465abc856`，备份在 `backups/fm27-v2138.v2138/`），`server-hermes` 已重启并从容器内复验 `version=2.1.38.0` 与正式档状态。

## 2026-12-07 修复 Hermes `objective: null` 停手时轮换出空会话

- 根因：bot 在 `2029-04-07` 因赛前发布会下拉框阻塞（工单 `6aba35e0e2`）主动停手并发出 `FM27-HANDOFF`（`objective: null`）时，`handler.py` 仍调用 `_hmwa_rotate_exhausted_session` 结束了带最终汇报的会话 `20261207_101110_0003a0f1`（466 条消息）并切到全新的 0 消息空会话 `20261207_105338_7700868c`，导致手机端看不到刚发出的汇报且显示空会话。
- 改动：
  - `integrations/hermes/fm27-career-rotation/handler.py`：`settle_checkpoint` 消费交接文件后，若 `objective is None`，记录日志并直接返回，不再调用 `_hmwa_rotate_exhausted_session` 创建 0 消息空会话。
  - `integrations/hermes/fm27-career-rotation/SOUL-addendum.md` 与 `README.md`：明确遇到阻塞需要玩家介入时直接普通回复停下、不发轮换指令，且 `objective: null` 停手时保留当前汇报会话。
- 验证：隔离 Python 单元测试覆盖 `objective=None`（消费文件、不轮换、不注入）、`week:` 带目标（轮换并注入）与 `match:` 低于 token 阈值（同会话复用并注入）三路径全部通过。
- Orange Pi 部署：备份至 `profiles/fm27/backups/fm27-no-empty-rotation-20261207/`，部署新版 `handler.py`（SHA-256 `5a07be226256d8dd7be8467c399a5d7b9fd7f7d8a0ed0a52c292f6a030a4a468`）与 `SOUL.md`，重启 `server-hermes` 并刷新 `fm27` 会话提示。

## 2026-12-07 v2.1.37 修复 Hermes 工单 `fccb64ad41`（战术批首步 Unverified 中止）与 `9bc14e1be9`（`get_proposal_status` 挂死 60s）

- 根因：
  1. `GameActionExecutor.Tactics.cs` 的 `ExecuteTeamInstructionAsync` / `ExecutePlayerInstructionAsync` 写入后只固定等 `450ms` 并读回一次，而 FM27 常需 ~500–1200ms 才提交到读回绑定，导致批量首步判 `Unverified` 而中止整批，且 `!matched` 时 `ReadbackAfter` 误输出了目标名。
  2. `GamePipeServer.ApplyOrReadAsync` 与 `ActionExecutionEngine.RecheckUnverifiedAsync` 对所有 `Readback` 都无条件抓取 ~18–20s 全量快照，且 `RecheckUnverifiedAsync` 会遍历从未提交的后续步骤，导致单步 `get_proposal_status` 耗时 ~37s、5–6 步批量耗时 >100s 直接撞死 60s 客户端超时。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent Diff 审阅与实机验收）：
  - `src/Fm27AiAssistant.Plugin/Runtime/GameActionExecutor.Tactics.cs`：`ExecuteTeamInstructionAsync` / `ExecutePlayerInstructionAsync` 改为 `350ms` + 最多 `7×250ms` 有界回读轮询，命中即返回 `Applied`；未命中时 `ReadbackAfter` 解析并输出当前实际选项名。
  - `src/Fm27AiAssistant.Core/Actions/ActionExecutionEngine.cs`、`src/Fm27AiAssistant.Core/Bridge/GamePipeServer.cs` 与 `src/Fm27AiAssistant.Mcp/GameToolSession.cs`：新增 `NeedsFullSnapshotForReadback(ActionStep)`，自包含回读切 `CaptureLightHeaderAsync`；`RecheckUnverifiedAsync` 接收 `previousOutcomes`，仅重查已提交且仍 `Unverified`/`PendingInGame` 的步骤，跳过未执行步骤并准确输出 `PartialStopped`。
  - 文档与版本：更新 `Directory.Build.props`、`Plugin.cs`、`CHANGELOG.md`、`skills/fm27-mcp-use/SKILL.md`，版本升至 `2.1.37`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 445/445 通过（含新增 `V137TacticBatchAndStatusTests` 34 项）。
- 141 实机（独立副本 `FM27-TacticBatchQA-v2137.fm`，柏林赫塔 `2029-01-19`）：
  - 4 步 `propose_tactic_change(operation="batch")`（后防线=标准、遭遇线=中位逼抢、耐心=尽早传中、槽位 10 射门=多些打门）一次全部 **`Applied`（`completedSteps=4/4`）**，不再在首步 `Unverified` 中止。
  - `get_proposal_status` 耗时 `0.01s` 返回 `Applied`（`completedSteps=4/4`）。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `1E440AC8F54BB4077E034ABEF0B5CE974463859302EE15EFF0215583D328521E` 在部署前后与回载后完全一致；已回载（2029-01-19 柏林赫塔、`full_auto`、关闭赛前自动存档）；`FM27-TacticBatchQA-v2137.fm`、`Downloads\fm27-v2137` 与计划任务 `FM27-Launch-v2137` 已清理。
- 发行资产：`FM27AiAssistant-v2.1.37-win-x64-full.zip`（SHA-256 `a3ba376619a5e9c68355564208842f9e325025858c6c5d5445073b48725f621b`）、`FM27AiAssistant-v2.1.37-hermes.zip`（`e52de99fda433f993a35551991871f125307b4bee4f0428185ab4ab7c1df28a3`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.37（SHA-256 `061913b7e2d8ed8a5d43df51ddc81d3e26927fc0a4bbb6963b50bd5b03e2ff5f`，备份在 `backups/fm27-v2137.v2137/`）；`BUGS.md` 已补 v2.1.37 复验（备份 `BUGS.md.bak-v2137`）；`server-hermes` 已重启并从容器内复验 `version=2.1.37.0` 与正式档状态。

## 2026-12-07 v2.1.36 修复 Hermes 工单 `c394419b2c`（外部有合同球员转会报价菜单未绑定）

- 根因：`NativeContextMenuHelper.FindPersonMenuOnMainThread(int playerId)` 仅通过 `GameStateReader.VerifiedSquadPersonPath(playerId)` 查找本队 `Human.Team.Players`，对任何外部有合同引援目标恒返回 `null`，导致 `propose_transfer_or_loan_bid` 一律 `Rejected`（「FM27 did not expose an offer for '<球员名>'. No context menu was bound to the requested record.」）。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent Diff 审阅与实机验收）：
  - 新增纯领域规则 `src/Fm27AiAssistant.Core/Domain/RecruitmentMenuRules.cs`（`RankMenuContainer` 排序 `FrameActions > ActionsBar > ActionsDropdown > 表格行`、`MatchesPersonContext`、`TransferBidActionIds` 与中英文 `TransferBidFallbackKeywords`）。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeContextMenuHelper.cs`：新增 `ResolvePersonReferenceOnMainThread(playerId)`，先经 `PinnedCandidateLookup.FindPinnedPathOnMainThread`（本队 + `search_players` 钉住行 + 市场行）解析，再回退扫描绑定树 `.UniqueId` 解析外部球员 `PersonReference`；`FindPersonMenuOnMainThread` 按 `RecruitmentMenuRules.RankMenuContainer` 择优选取目标球员唯一绑定的菜单。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeClubAndTransfers.FullAuto.cs`：`ExecuteRealTransferOrLoanBidAsync` 打开档案后增加尽力而为的 `WaitForPlayerProfileAsync` 等待，并传入共享的 `TransferBidActionIds` 与 `TransferBidFallbackKeywords`。
  - 文档与版本：更新 `Directory.Build.props`、`Plugin.cs`、`CHANGELOG.md`、`skills/fm27-mcp-use/SKILL.md`，版本升至 `2.1.36`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 411/411 通过（含新增 `V136TransferBidMenuTests` 20 项）。
- 141 实机（独立副本 `FM27-BidQA-v2136.fm`，柏林赫塔 `2029-01-17`）：
  - `navigate_to_screen(recruitment)` → `search_players(position="左后卫", max_age=30, limit=10)`（`totalMatches=343`）选中外部有合同球员 `阿比拉夫兹尔·贾拉利 (#29223847, 波斯波利斯)`。
  - `propose_transfer_or_loan_bid(bid_type="transfer", fee=500000)` 返回 `Processing`（`e908bdc7b0`），经 `wait_for_proposal` 回读 `Applied`（`FM27 offer acknowledgment; fee=500000`）。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `A816445ED377F960DC3DD06D8A28E7887079CC7EEDBBA205B06BE7E80DF04E83` 在部署前后与回载后完全一致；已回载（2029-01-17 柏林赫塔、`full_auto`、关闭赛前自动存档）；`FM27-BidQA-v2136.fm`、`Downloads\fm27-v2136` 与计划任务 `FM27-Launch-v2136` 已清理。
- 发行资产：`FM27AiAssistant-v2.1.36-win-x64-full.zip`（SHA-256 `48e093ed9373fdc6027fe01df916afaa765b4f96194b374a8ca74a4cdcf870cf`）、`FM27AiAssistant-v2.1.36-hermes.zip`（`98906684d1aee4ab66acd2c06c7df2c572246a4e972cf046b2f5616cc93e7197`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.36（SHA-256 `269060e23befa924940161255244f7fee6a11a91baa8e2ecba5a651550a47927`，备份在 `backups/fm27-v2136.v2136/`）；`BUGS.md` 已补 v2.1.36 复验（备份 `BUGS.md.bak-v2136`）；`server-hermes` 已重启并从容器内复验 `version=2.1.36.0` 与正式档状态。

## 2026-12-07 v2.1.35 修复 Hermes 工单 `e317dffe88`（`propose_training_week_style` 首次 60s 超时）与 `player_training` 姓名冷绑定匹配

- 根因：
  1. `GameToolSession.UsesProcessingReceipt` 未包含 `propose_training_week_style`，`full_auto` 下暂存读周课表（~15–20s）叠加 45s 同步软上限直接超过 60s MCP 客户端超时，客户端超时前未能拿到可恢复的 `Processing` 回执。
  2. `GameActionExecutor.V101.Training.cs` 的 `ExecuteSetTrainingWeekStyleAsync` 分类循环每类固定等 `450ms + 300ms`，周弹窗日期冷绑定未重试，回读未做短轮询。
  3. `NativeScreenNavigation.TryOpenSquadPlayerOnMainThread` 每次新建临时绑定根且冷绑定无重试、未归一化中点/空格变体，导致偶发 `No squad player matches`。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent Diff 审阅、端到端测试门控补齐与实机验收）：
  - `src/Fm27AiAssistant.Mcp/GameToolSession.cs`：将 `propose_training_week_style` 加入 `UsesProcessingReceipt`，提交后立即返回 `Processing` + `proposalId` + `nextAction=wait_for_proposal`。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameActionExecutor.V101.Training.cs`：`FindWeekPopupByMondayOnMainThread` 改用稳定临时根 `fm27ai.findwkpop` 并返回 `newlyBound`（冷绑定等待 250ms 重试一次）；分类扫描改为 `300ms` + 仅 `newlyBound` 时补 `200ms`；`ReadbackTrainingWeekStyleAsync` 提交后最多短轮询 3×400ms。
  - `src/Fm27AiAssistant.Core/Domain/PlayerNameMatching.cs` 与 `NativeScreenNavigation.cs`：新增 `PlayerNameMatching` 归一化空格与中点变体（`·`/`•`/`・`/`-`/`.`），`TryOpenSquadPlayerOnMainThread` 改用稳定临时根 `fm27ai.navplayer` 并在 `OpenPlayerTrainingAsync` 冷绑定失败时等 250ms 重试一次。
  - 文档与版本：更新 `Directory.Build.props`、`Plugin.cs`、`CHANGELOG.md`、`skills/fm27-mcp-use/SKILL.md`，版本升至 `2.1.35`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 391/391 通过（含新增 `V135TrainingWeekStyleTests` 15 项及 `McpBridgeAcceptanceTests.TrainingWeekStyleProposalReturnsProcessingReceiptAndSettlesToApplied` 完整断言 `Processing` → `Applied`）。
- 141 实机（独立副本 `FM27-WeekStyleQA-v2135.fm`，柏林赫塔 `2028-12-02` Portal）：
  - 冷态调用 `propose_training_week_style(2028-12-11)` 在 `8.3s` / `3.1s` 内返回 `Processing` + `wait_for_proposal`；写入 `培养重点 - 均衡` 经 `wait_for_proposal`（`23.4s`）回读 `Applied`（`战术重点 - 均衡` → `培养重点 - 均衡`）。
  - `navigate_to_screen(player_training)` 按完整姓名 `苏菲安·古拉姆` 与空格变体 `塞利姆 塔利布` 均返回 `ok=true`、`pageReady=true`。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `5B2C0A7BB253C3ECE6621CC41B6DB4A4DD1CD9132EAE3F6332C2A6F56455F108` 在部署前后与回载后完全一致；已回载（2028-12-02 柏林赫塔、`full_auto`、关闭赛前自动存档）；`FM27-WeekStyleQA-v2135.fm`、`Downloads\fm27-v2135` 与计划任务 `FM27-Launch-v2135` 已清理。
- 发行资产：`FM27AiAssistant-v2.1.35-win-x64-full.zip`（SHA-256 `9fb62d7ffd1fd68093093b6a3ea75806af6fd0ec03bd8452ddb9f6f5828e6b46`）、`FM27AiAssistant-v2.1.35-hermes.zip`（`6c1ced04b517aa9ded589a6a926cb55d9021924e6b6939cda542fce2481d1468`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.35（SHA-256 `8f2efdde7fbb13e5128b4f995ba6c1ca072f9e9bb74ab001a0ff84dbcf00f6d2`，备份在 `backups/fm27-v2135.v2135/`）；`BUGS.md` 已补 v2.1.35 复验（备份 `BUGS.md.bak-v2135`）；`server-hermes` 已重启并从容器内复验 `version=2.1.35.0` 与正式档状态。

## 2026-12-07 v2.1.34 修复 Hermes 工单 `5c99192f30`（个人训练清/改重点在第一名球员后失败）并新增个人训练批量快捷参数

- 根因（经 141 柏林赫塔 `2028-12-02` 实机复现与诊断确认）：
  1. `ExecuteIndividualTrainingAsync`（`focus`/`role`/`oop`）与 `ExecuteClearIndividualTrainingAsync` 仅扫描当前可见 `UIDocument` 内的 `SIDropdown`，既不会自动切入目标球员的 `Development > Training` 页面，也未对已清空项短路，且 `VerifyClearedIndividualTraining` 未按 `" / OOP: "` 拆分 `role` 与 `oop`；实机验证确认 FM27 27.1.1 下 `intensity` 可走页面无关原生 Interop，而 `focus`/`role`/`oop` 需通过球员训练页原生 `SIDropdown` 提交。
  2. `NativeScreenNavigation.OpenPlayerTrainingAsync` 从「阵容」页跳转时被阵容页已挂载的 `SecondaryTabDropdownButton[一线队]` 提前命中 `IndividualTrainingPageGuid` 导致 `#ActionsBar did not appear`；在两名球员之间切换时 FM27 会复用球员卡片子标签下拉与 `#ActionsBar` 指针，旧排除集合误排除了复用控件；单人训练页偶发 `UniqueId` 延迟绑定导致下拉被跳过。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent Diff 审阅、实机调优与验收）：
  - 新增纯领域规则 `src/Fm27AiAssistant.Core/Domain/IndividualTrainingRules.cs`（`NormalizePart`、`IsExactNoneLabel`、`IsNoneOrClearLabel`、`IsNoneChoice`、`ExtractPartValue`、`IsAlreadyCleared`、`GetInteropListCandidatePaths`、`GetInteropTargetSubpath`、`GetInteropEventName`、`MatchesChoiceLabel`）。
  - `GameActionExecutor.cs` 与 `GameActionExecutor.SetPieces.cs`：`intensity` 继续走页面无关原生 `PlayerTraining` Interop；`focus`/`role`/`oop` 优先命中可见 `SIDropdown`，未命中时自动调用 `NativeScreenNavigation.OpenPlayerTrainingAsync(playerId)` 切入目标球员训练页并在单人页 `UniqueId` 延迟绑定时增加 `allowSingleUnboundOnPlayerPage` 兜底与详细下拉诊断；`ClearIndividualTraining` 对已清空项直接短路返回 `Applied`，`VerifyClearedIndividualTraining` 按 `" / OOP: "` 分别校验 `role` 与 `oop`。
  - `NativeScreenNavigation.cs`：`OpenPlayerTrainingAsync` 记录并排除非球员页（如 `Squad`）既有子标签下拉，球员间切换先等旧 `#ActionsBar` 卸载且不排除复用子标签指针，并用可见训练下拉绑定的球员 ID 复核就绪状态（同球员直接短路）。
  - **个人训练快捷批量 `target_player_ids`**：`AgentToolRegistry.cs` 与 `AgentToolProposals.cs` 为 `propose_squad_or_training_action` 的 `ApplyIndividualTraining` / `ClearIndividualTraining` 新增 `target_player_ids`（1–30 名不重复正整数球员 ID，与 `target_player_id` 互斥、与 `propose_batch` 完全兼容），按球员逐条展开校验并合并为单份多步骤提案。
  - 文档与技能：同步更新 `CHANGELOG.md`、`docs/ACTIONS_AND_DATA.md`、`skills/fm27-mcp-use/SKILL.md`，版本升至 `2.1.34`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 375/375 通过（含新增 `V134IndividualTrainingTests` 39 项用例）。
- 141 实机（独立副本 `FM27-TrainQA-v2134.fm`，柏林赫塔 `2028-12-02` Portal，6/6 全过）：
  - Portal 连续清空 P1（詹恩·贝内尔 `防守站位`→`无`）与 P2（杰罗姆·迪亚洛 `抢断`→`无`）均返回 `Applied`；对 P1 二次清空短路 `Applied`（`submittedToGame=false`）。
  - `target_player_ids` 批量清空 `[迪约瓦西奥·泽夫克, 博巴]` 返回 `Applied`（`completedSteps=2/2`，均回读 `无`）。
  - `propose_batch` 异构批量（清空 `苏菲安·古拉姆` + 为 `杰罗姆·迪亚洛` 设置 `抢断`）返回 `Applied`（`completedSteps=2/2`，回读 `无` 与 `抢断`）。
  - `navigate_to_screen` 连续跳转 `squad` → `迪约瓦西奥·泽夫克` → `博巴` 全部 `ok=true`、`pageReady=true`。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `1500BD435ECE2A49634B8491A2EE295E96AA7308B785763F265EE26468915CB8` 在部署前后与回载后完全一致；已回载（2028-12-02 柏林赫塔、`full_auto`、关闭赛前自动存档）；`FM27-TrainQA-v2134.fm`、`Downloads\fm27-v2134` 与计划任务 `FM27-Launch-v2134` 已清理。
- 发行资产：`FM27AiAssistant-v2.1.34-win-x64-full.zip`（SHA-256 `9fcfb1e3a870ef2f6324f16ed739031f8d4d1f32efd3bc71484ea7652dbe90c1`）、`FM27AiAssistant-v2.1.34-hermes.zip`（`746e37248d2f729acb8d7980ecce2fa21d3d702b5d2e313cd8623c46cde4adc2`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.34（SHA-256 `ecd0cd0afb4b44c61429ddc2f714c28ff24c88423e64c1f14a9bc5a26821c5fb`，备份在 `backups/fm27-v2134.v2134/`）；`BUGS.md` 已补 v2.1.34 复验（备份 `BUGS.md.bak-v2134`）；`server-hermes` 已重启并从容器内复验 `version=2.1.34.0`、90 工具（`propose_squad_or_training_action` 含 `target_player_ids`）与正式档状态。

## 2026-12-06 v2.1.33 通用批量提案（`propose_batch` + 战术快捷批量）与多步执行优化

- 背景：此前所有 25 个 `propose_*` 工具均只生成单步提案，调整多项战术指令、多名阵容槽位或组合调整需反复往返 MCP 并在每步之间重复全量快照，效率偏低。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent Diff 审阅、并发竞态修复与实机验收）：
  - **通用批量提案 `propose_batch`**：在 `AgentToolRegistry` / `AgentToolProposals` 新增 `propose_batch`（`items[{tool, arguments}]`，1..30 项，支持所有非 `propose_batch` 的 `propose_*` 工具同构或异构组合；自动继承外层 `title`（带 `[n]`）与 `rationale`；禁止嵌套、禁止非提案工具、禁止混合比赛内外步骤、拦截同槽位/同球员/超额换人冲突）。
  - **战术快捷批量**：`propose_tactic_change` 新增 `operation="batch"` 与 `changes` 有序数组（1..30 项非 batch 战术操作），保持原有单条参数 100% 向后兼容；`GameToolCatalog.ValidateArguments` 新增 `array` 类型与 `minItems`/`maxItems` 校验。
  - **暂存与执行提速**：`AgentToolExecutor` 新增单次暂存作用域缓存 `BeginStagingScope()`（同批内 9 类只读查询各只走一次游戏管道）；`ActionExecutionEngine` 仅在下一步 `RequiresDuringMatch` 时重拍全量快照，非比赛多步跳过冗余中间快照；`GamePipeServer.ApplyOrReadAsync` 对非比赛非团队训练的 `Execute` 改走 `CaptureLightHeaderAsync`（比赛内 `SetTacticMentality`/`SwitchTacticSlot` 自动升级全量快照）。
  - **回执与并发安全**：`GameToolSession` 对多步提案与 `propose_batch` 统一走 `Processing` 回执 + `wait_for_proposal`，返回 `totalSteps`/`completedSteps`，扩展 `PreviewKey` 战术字段覆盖；主 Agent 审阅时修复了 `full_auto` 比赛内异步批量提案的 `AutoPausedLiveMatch` 归属竞态（改在启动后台执行前通过 `Interlocked` 原子移交并在 `DrainProposalQueueAsync` 完成后恢复）。
  - **文档与技能**：同步更新 `docs/ACTIONS_AND_DATA.md`、`skills/fm27-mcp-use/SKILL.md`、`CHANGELOG.md`，版本升至 `2.1.33`（MCP 工具总数 89 → 90）。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 336/336 通过（含新增 `V133BatchProposalsTests` 20 项及 `McpBridgeAcceptanceTests.BatchProposalFlowsThroughMcpSessionWithProcessingAndRequestId` 真实 MCP 进程端到端测试）。
- 141 实机（独立副本 `FM27-BatchQA-v2133.fm`，柏林赫塔 `2028-11-11` MatchDay `Tactics`）：
  - `assisted` 模式 `propose_batch` 一次交换两名替补槽位（slot 11 ↔ slot 12）：单次暂存 `PendingConfirmation`（`totalSteps=2`）→ 单次 `confirm_proposal`（`Processing`）→ `wait_for_proposal` 回读 `Applied`（`completedSteps=2/2`），`get_proposal_status(request_id)` 精准恢复回执。
  - `full_auto` 模式 `propose_batch` 一次还原两名替补槽位：`Applied`（`completedSteps=2/2`）。
  - `PartialStopped` 遇错止损验证（3 步异构批次：合法槽位 + 非法心态 + 合法槽位）：第 1 步 `Applied`，第 2 步 `Failed`，第 3 步未执行，回读 `PartialStopped`（`totalSteps=3`、`completedSteps=1`、`executedSteps=2`）。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `A3B647CA1E404F7944E43E444ADF60E1B26E93575613569A75AB3EF143DFDD24` 在部署前后与回载后完全一致；已回载（2028-11-11 柏林赫塔、`full_auto`、关闭赛前自动存档）；`FM27-BatchQA-v2133.fm`、`Downloads\fm27-v2133` 与计划任务 `FM27-Launch-v2133` 已清理。
- 发行资产：`FM27AiAssistant-v2.1.33-win-x64-full.zip`（SHA-256 `c4e4e00d6280b1cd12ebc9c62e071bb95eee94aaf8de657d18abc95c9b17cebe`）、`FM27AiAssistant-v2.1.33-hermes.zip`（`36e46ff6499b24cb0051faceba2fdbde2a4de1cb81d0113d9254200bd32cadc8`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.33（SHA-256 `9d80256ddd25666fddd7799d01634b51572ff93eab694edfaaa2f5105303f4a6`，备份在 `backups/fm27-v2133.v2133/`）；`server-hermes` 已重启并从容器内复验 `version=2.1.33.0`、90 工具（含 `propose_batch`）与正式档状态。

## 2026-12-06 v2.1.32 修复 Hermes 工单 `9700f9d646`（比赛中伤病弹窗循环、伤员不可见与待确认换人槽位蒸发）

- 根因（经 141 卡在 77′ 的实机截图与诊断确认）：2028-11-11 卡尔斯鲁厄SC vs 柏林赫塔 77′，47 号塞利姆·塔利布（MCL，slot 6）带红十字重伤，FM27 弹出「有受伤的球员（西鲁斯·莫特卡勒米告诉你，场上还有一名伤员呢。）」阻止关闭战术面板；但旧插件存在 4 处叠加缺陷：
  1. `GameMatchPlayback.ReadHumanMatchPlayer` 用 `TryReadString` 读取 `MatchInjuryType`（未主动绑定且仅认数字）且未扫描 `MatchFrame.CommentaryEvents` 的伤病事件，`AgentToolExecutor`/`GameToolSession` 序列化 `lineup` 时丢弃了 `IsInjured`，`MatchDayFlowSnapshot.InjuryStopPlayer` 恒为 `null`——调用方看不到谁受重伤，误换了艾茨贝格/古拉姆/苏斯洛夫。
  2. `ReadHumanMatchPlayer` 将战术面板中待确认的换人草稿（`slot < 11 && IsSub && !MatchWasSubbedOn`）直接 `return null` 吞掉，导致 `lineup` 从 11 人缩成 8 人且看不到待确认换人草稿。
  3. `NativeGameFlow.ReadActiveDialogOnMainThread` 在 `DialogManager` 有按钮时直接把 `Body` 设为 `current.Type`（`"injuredplayer"`），跳过了 UI Toolkit 的 `dialog-description` 真实中文正文。
  4. `NativeMatchDayFlow.ClosePanelAndVerifyAsync` 在面板被弹窗拦住仍打开时仍谎称 `"Closed the in-match tactics overlay"`，且 `GameMatchPlayback.TryCloseInMatchTacticsOverlay(false)` 在无取消按钮时会 fallback 到「确认改变」。
- 改动：
  - 新增 `Core/Domain/MatchInjuryRules.cs`（`ParseMatchInjurySeverity` 兼容数值 0/1/2+ 与枚举名 `MajorInjury`/`MinorInjury`/`ForcedOff` 等、`ClassifyInjuryCommentaryEvent` 映射 `EventPlayerInjuredForcedOff` 等事件、`MaxSeverity`、`FormatInjuryStopPlayer`、`BuildClosePanelDialogMessage`、`IsInjuryDialog`）。
  - `GameContextModels.cs` 新增 `LiveMatchInjuredPlayerSnapshot`、`LiveMatchPendingSubstitutionSnapshot`，`MatchSnapshot` 新增 `InjuredPlayers`、`PendingSubstitutions`。
  - `GameMatchPlayback.cs`：主动 `TryReadOrBindString` 读取 `MatchInjuryType`/`IsInjured`；新增 `TryReadPendingSubstitutionOnSlot` 与 `ReadMatchInjuries`（扫描 `MatchFrame.CommentaryEvents`）；修复 `TryCloseInMatchTacticsOverlay(false)` 不再误 fallback 到确认按钮。
  - `GameStateReader.cs`：合并绑定与 `MatchFrame` 伤病信息输出 `InjuredPlayers`、`PendingSubstitutions` 与补充 `InjuryHints`，新增轻量 `ReadLiveInjuredPlayersOnMainThread`（带 `_cachedSquad` 缓存）。
  - `NativeGameFlow.cs`：`ReadActiveDialogOnMainThread` 优先读取 UI Toolkit `dialog-description` 真实描述文本。
  - `NativeMatchDayFlow.cs`：填充 `InjuryStopPlayer`，并在 `ClosePanelAndVerifyAsync` 面板仍打开时诚实报错并给出伤员与 `confirm_changes=false` 放弃草稿指引。
  - `AgentToolExecutor.cs`、`GameToolSession.cs`、`AgentToolRegistry.cs`、`docs/ACTIONS_AND_DATA.md`、`skills/fm27-mcp-use/SKILL.md`、`CHANGELOG.md`：`playerFields` 更新为 `"id,name,position,condition,yellow,red,injured,rating,slot"`，输出 `injuredPlayers` 与 `pendingSubstitutions`，并将 `injuredPlayers`/`pendingSubstitutions`/`injuryHints`/`sentOff` 加入 `TrimProtectedKeys`；版本升至 `2.1.32`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 315/315 通过（新增 `V132MatchInjuryAndPendingSubsTests` 34 项用例）。
- 141 实机（独立副本 `FM27-InjuryQA-v2132.fm`，柏林赫塔 2028-11-11 对卡尔斯鲁厄SC）：
  - 赛前「阵容选择」弹窗正文直接读出真实中文描述「鲍里斯·马穆扎·卢姆由于受伤，这场比赛无法出场。」。
  - 上半场 6′ `get_live_match_state` 与 `wait_for_match_event` 读回 `playerFields="id,name,position,condition,yellow,red,injured,rating,slot"`、9 元素 `lineup`、`injuredPlayers`、`pendingSubstitutions`。
  - 比赛中提交 `slot 1` 换人（詹恩·贝内尔 ← 尤利安·艾茨贝格）回读 `PendingInGame`，`get_live_match_state.pendingSubstitutions` 精准返回 `[{"slotIndex": 1, "incomingPlayerId": 2000197399, "incomingPlayerName": "詹恩·贝内尔", "outgoingPlayerId": 2000154590, "outgoingPlayerName": "尤利安·艾茨贝格", "position": "后卫/翼卫 (右)"}]`。
  - 注：本场 QA 未自然触发 77′ 场上重伤，`MatchInjuryType` 符号/数字解析、`MatchFrame` 伤病事件映射与 `InjuryStopPlayer` 路径由 34 项离线单元测试覆盖。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `A3B647CA1E404F7944E43E444ADF60E1B26E93575613569A75AB3EF143DFDD24` 在部署前后与回载后完全一致；已回载（2028-11-11 `Tactics`、`full_auto`、关闭赛前自动存档）；`FM27-InjuryQA-v2132.fm`、`Downloads\fm27-v2132` 与计划任务 `FM27-Launch-v2132` 已清理。
- 发行资产：`FM27AiAssistant-v2.1.32-win-x64-full.zip`（SHA-256 `eab764ee76994dcf1ac14051b2261a1cb19c0fcb61360717b8bfa0c189154b53`）、`FM27AiAssistant-v2.1.32-hermes.zip`（`0f5767dd53973376b966212e3e2f75057a8fc143d09fe12fa6c70c3f4bc4d583`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.32（SHA-256 `10c7c8cf8178b1adc81ed0b8e39801050e66aec53fb32ef8889436fc76127e28`，备份在 `backups/fm27-v2132.v2132/`）；`BUGS.md` 已补 v2.1.32 复验（备份 `BUGS.md.bak-v2132`）；`server-hermes` 已重启并从容器内复验 `version=2.1.32.0` 与正式档状态。

## 2026-12-06 修复 Hermes 自动续接因 `objective` 超长中断

- 根因：`2028-11-04` 柏林赫塔主场 2-0 胜 VfL 波鸿赛后，交接文件 `324adc45-d09c-40da-95db-65499f581a0d.json` 的 `objective` 因多轮把战术代码、轮换名单、实验结论与事故备忘堆入而达到 `1218` 字符，超出 `handler.py` 原 `1200` 字符上限（仅超 18 字符），网关日志记录 `FM27 rotation skipped: missing or oversized continuation objective` 后跳过续接。
- 改动：
  - `integrations/hermes/fm27-career-rotation/handler.py`：新增 `MAX_OBJECTIVE_LENGTH = 4000`，将空值报错与超长报错分开并在超长时输出实际长度与上限（`oversized continuation objective (<len> > 4000)`）。
  - `integrations/hermes/fm27-career-rotation/SOUL-addendum.md` 与 `README.md`：明确 `objective` 仅保留精简的原目标、停止条件和玩家授权（建议 600 字符以内、硬上限 4000 字符），不要重复堆叠已写入 `STATE.json` / `BRAIN.md` 的细节。
- 验证：隔离 Python 单元测试覆盖 `1218`、`4000`、`4001`、空/空白、非字符串、`null`、`target:` 拒绝与带空格比赛键全部通过。
- Orange Pi 部署与恢复：
  - 备份 `fm27` profile 的 `handler.py` 与 `SOUL.md` 至 `profiles/fm27/backups/fm27-objective-limit-20261206/`，部署新版 `handler.py`（SHA-256 `4598832543338d6508e6c0299329818d0b431613c495fd864850406358c32f37`）与 `SOUL.md`；重启 `server-hermes` 并执行 `hermes -p fm27 sessions refresh-prompts`（91 个会话已标记刷新）。
  - 实机复核 FM27 处于柏林赫塔 `2028-11-04`（`fm27-auto-2026-07-15-fm-fb1e0aaa94d8`、`Daily`、`full_auto`、无阻塞），与 `STATE.json` 一致；经本地网关 `session.resume` + `prompt.submit` 向原聊天 `local-b3c130dc65263958fc49509f2045e407094eaf348f8f17f43d0b46bf4b2a132b` 提交精简后的 `【FM27 自动续接】`（`admission_id=4e1a3e8531574fbeafcbed229f993b7d`，`sequence=175`）并清理原交接文件 `324adc45-d09c-40da-95db-65499f581a0d.json`。

## 2026-12-06 v2.1.31 补齐比赛实时技术统计、对手场上状态与比赛内心态/战术槽切换

- 背景：v2.1.30 的 `get_live_match_state` 尚未填充实时技术统计（`MatchSnapshot.Stats` 恒空，无法读控球/射门/射正/xG/角球等）与对手实时阵型/阵容，且 `propose_tactic_change` 的 `set_mentality` 与 `switch_slot` 受 `RequiresOutsideMatch` 限制无法在比赛中使用。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent 审阅修复与实机调优）：
  - 模型与纯规则：`GameContextModels.cs` 新增 `LiveMatchTeamStatsSnapshot`、`LiveMatchStatsSnapshot`、`LiveMatchOpponentPlayerSnapshot`，`MatchSnapshot` 新增 `LiveStats`、`OpponentLineup`、`Mentality`、`AvailableMentalities`、`MentalityDropdownEnabled`、`ActiveTacticSlot`、`TacticSlots`；新增 `Domain/LiveMatchStatsRules.cs`（数值/百分比/逗号小数解析、`"{home} - {away}"` 汇总字典、中英文心态别名映射含 FM27 简中 `小心谨慎`/`攻守平衡`）。
  - 插件读取器：新增 `NativeLiveMatchStatsReader.cs`，经 `"Match"` 根绑定（`fm27ai.livestats.home/away` + `isHomeTeam=1/0`）读取 `Match.Stats`、比赛底栏心态下拉、1-based 战术槽、对手实时阵型（`OpponentShapeNote`）与对手阵容（`OpponentLineup`，按 `!humanIsHome` 选边并经 `DecodePositionMask` 解码位置掩码）；`Fm27GameGateway.CaptureSnapshotAsync` 首次绑定后非主线程最多 2 次 250ms 轻等重读。
  - 工具与裁剪保护：`AgentToolExecutor` 在 `get_live_match_state` 输出全部新增字段并新增 `TrimProtectedKeys`，避免 2500 字符裁剪误删尾部实时统计/心态/战术槽字段；`AgentToolRegistry`、`docs/ACTIONS_AND_DATA.md`、`skills/fm27-mcp-use/SKILL.md` 同步更新。
  - 比赛中 `set_mentality` / `switch_slot`：`AgentToolProposals`、`AssistantSession`、`GamePipeServer` 放开比赛中执行（`RequiresDuringMatch=true`），`set_style`/`copy_slot`/`clear_slot` 仍仅限非比赛态；`GameActionExecutor.Tactics.cs` 与 `GameMatchPlayback.cs` 比赛中绝不调用 `EnsureTacticsPageOpen()`——心态直写比赛底栏下拉（识别冷却期），战术槽经比赛内战术覆盖层（`MatchOpenTactics` → `EventFmxSetTacticSlot` → `MatchCloseTacticalPanel` 确认，失败时 `confirm_changes=false` 恢复现场），回读区分 `Applied` / `PendingInGame` / `Unverified`。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 281/281 通过（新增 `V131LiveMatchStatsAndTacticsTests` 62 项用例）。
- 141 实机（独立副本 `FM27-LiveMatch-QA.fm`，柏林赫塔 2028-10-22 对阵纽伦堡一队）：
  - 15′ `get_live_match_state` 读回实时统计：`Possession="42% - 58%"`、`Shots="0 - 2"`、`ShotsOnTarget="0 - 0"`、`xG="0.00 - 0.27"`、`Corners="0 - 1"`、`Offsides="3 - 1"`、`YellowCards="0 - 0"`、`RedCards="0 - 0"`；读回 `mentality="积极进取"`、7 项心态选项（`全力防守`/`防守`/`小心谨慎`/`攻守平衡`/`积极进取`/`进攻`/`全力进攻`）、`mentalityDropdownEnabled=true`、`activeTacticSlot=1`、`opponentShapeNote="4-2-3-1 后腰 拉边"` 与 11 名对手球员。
  - 比赛内 `propose_tactic_change(operation="set_mentality")`：`Attacking`（英文别名）→ `Applied`（回读 `进攻`，4.56s）；`攻守平衡` → `Applied`（回读 `攻守平衡`，4.57s）；按实机发现补齐简中 `小心谨慎`/`攻守平衡` 别名映射与对手位置掩码解码后重打包部署。
  - 注：当前测试档仅配置了 1 个战术槽（`tacticCount=1`），比赛内 `switch_slot` 已通过 62 项离线/提案/覆盖层路径测试并完成代码审计，待多槽位存档实机复验。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `ED0C790BBA7395BBDDAAAD70D9A09829837F9B998F4492FDA3D6CE8F23B6DF2B` 在部署前后与回载后完全一致；已回载并恢复 `full_auto`、关闭赛前自动存档；`FM27-LiveMatch-QA.fm`、`Downloads\fm27-v2131` 与临时计划任务已清理。
- 发行资产：`FM27AiAssistant-v2.1.31-win-x64-full.zip`（SHA-256 `cb2cca4cd08e27ee93772f7c752e162242523f1de3e4f37f2c01efa9f2731b5e`）、`FM27AiAssistant-v2.1.31-hermes.zip`（`f79e5b1ea9b7e27e73fcafb3bf7a24796206dad9106e4d2af9f07e0ed38a98e0`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.31（SHA-256 `fab9c0233fb6534080dfd6c8eac5b33248204304fa635bdd8b2b1eb00690f67b`，备份在 `backups/fm27-v2131.v2131/`）；`server-hermes` 已重启并从容器内复验 `version=2.1.31.0`、89 工具与正式档状态（柏林赫塔 `2028-10-21` `Portal` `full_auto`）。

## 2026-12-06 v2.1.30 优化 `get_opponent_intel` 一站式对手情报读取（P0 + P1 + P2）

- 背景：v2.1.29 的 `get_opponent_intel` 走全量 `SnapshotAsync()`（141 实测耗时 19.22s），只读回 `TeamOpponent` 的少量字段，且 `RecentFormValues` 泄漏为 `System.Collections.Generic.List`1[SI.Core.TypedValue]`，`outOfPossessionFormation`/`pressingTendency`/`exploitableAreas` 恒空，收件箱对手/球探报告、原生「对手报告」页与对手指令均需多次调其他工具或切页。
- 实现（`mcode` `minimax/MiniMax-M4` `--effort max` 编写 + 主 Agent 审阅修复与实机调优）：
  - `GameContextModels.cs`：扩展 `OpponentIntelSnapshot`（新增 `OpponentRecentMatchSnapshot`、`OpponentPlayerBriefSnapshot`、`OpponentAnalystStatSnapshot`、`OpponentAnalystTileSnapshot`、`OpponentInboxReportSnapshot`、`OpponentIntelQueryOptions` 及 24 项结构化字段），保持现有字段兼容并放宽 `IsComplete` 判定。
  - `OpponentIntelRules.cs`：新增纯领域规则（`DecodeRecentFormCode`/`DecodeRecentFormCodes`/`DecodeRecentFormString`、`IsOpponentInboxMessage`、`ClassifyInboxReportType`、`BuildMissingDataNotes`），解码 FM27 近况代码 `3/1/2/0` → `W/D/L`，匹配对手/球探/赛前报告邮件并排除我方「队伍选择建议」。
  - 管道与工具层：新增 `GamePipeOperation.OpponentIntel`、`IGameGateway.QueryOpponentIntelAsync`（带默认回退实现）、`GamePipeGateway`/`GamePipeServer` 编解码；`AgentToolRegistry` 为 `get_opponent_intel` 增加 5 个按需开关（`include_squad`、`include_recent_matches`、`include_report_page`、`include_inbox_reports` 默认 `true`，`include_opposition_instructions` 默认 `false`、页面已开时自动附带）并为 `navigate_to_screen` 增加 `opponent_report`；`AgentToolExecutor` 在 `SnapshotAsync()` 之前走独立快读通道。
  - 插件运行时：`BindingAccess.TryReadOrBindStringList` 展开 `List<TypedValue>`；`GameStateReader.ReadNextOpponentBaseOnMainThread` 修复近况解码并补充对手 ID、开球时间、友谊赛标志、联赛/媒体预期排名与助攻王；`NativeScreenNavigation` 新增 `OppositionReportPageGuid`（`b96211c5068254e4287314ac009797f1`）；新增 `NativeOpponentIntelReader` 聚合基础信息、最近 5 场赛果、对手主力与伤停名单、原生对手报告页（队讯/历史交锋/分析师多边形卡片）、收件箱对手报告与对手指令。
  - 审阅与实机调优：补齐多轮绑定预热循环（复用稳定临时根节点）与 `FixtureList` 上下文参数；针对非比赛日对手指令页无行导致 21s 切页重试触发 30s 管道超时的问题，将 `include_opposition_instructions` 默认改为 `false`（已打开时自动附带，显式传 `true` 时改为 ~2.1s 有界等待）。
- 构建与测试：Release 构建 0 编译器警告、0 错误；离线测试 219/219 通过（新增 `V130OpponentIntelTests` 54 项用例）。
- 141 实机（独立副本 `FM27-OppIntel-QA.fm`，柏林赫塔 2028-08-25 对阵马格德堡一队）：
  - 免切页快读（5.99s）：读回 `opponentId=2233`、`kickoffTime=13:00`、`leaguePosition=3`、`mediaExpectedPosition=13`、`recentForm="W D W"`、`recentFormAllComps="L W D W W"`、`topScorer`/`topAssists`/`highestAverageRating`、最近 5 场赛果（含比分与 W/D/L）与 25 名对手球员。
  - 原生对手报告页（8.25s）：读回 2 条伤停队讯、1 场历史交锋（`2027-2-13 0 - 1`）与 2 张分析师多边形卡片（每张 8 项指标及文字结论）。
  - 默认一站式 `get_opponent_intel()`（24.79s，`ok=true`、`isComplete=true`、`missingDataNotes=[]`）：一次返回基础信息、5 场近期赛果、25 名主力球员与 3 封收件箱对手/球探/赛前报告。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `85A71DDDC393D95F3EC3C8BD1C4E32E4FD88CC585FA1C3128DE5D1B528AC521A` 在部署前后与回载后一致；已回载并恢复 `full_auto`、关闭赛前自动存档；`FM27-OppIntel-QA.fm` 与 `Downloads\fm27-v2130` 已清理。
- 发行资产：`FM27AiAssistant-v2.1.30-win-x64-full.zip`（SHA-256 `6e589b25552839779bf16359cff1291b483e5d0f3a3cf6882d0a0ddbcae6e435`）、`FM27AiAssistant-v2.1.30-hermes.zip`（`81895cfeba6c1f53c9215468a2558dddf7419f64daa40da684378b048c4d2904`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.30（SHA-256 `b12ee07d99f546f3fa6b65aef3ee7cbb8a7b772a63f22264cc52f45994d04647`，备份在 `backups/fm27-v2130.v2130/`）；`server-hermes` 已重启并从容器内复验 `version=2.1.30.0`、89 工具与正式档状态（柏林赫塔 `2028-08-25` `Portal` `full_auto`）。

## 2026-12-06 v2.1.29 修复 Hermes 工单 `536053d012`（`PressConference` 未进面板时双向死锁）

- 范围：2028-08-03 柏林赫塔，`continueState=PressConference`、`continueButtonText=出席新闻发布会`、`mustRespondGrouping=2`、`mustRespondCount=0`，屏幕上并无打开的新闻发布会问答面板。旧逻辑只要看到 `continueState=PressConference` 就把 `ReadActiveConversationOnMainThread` 标为 `isActive=true`，导致 `advance_game` 因 `ActiveConversationType=PressConference` 拒绝按「出席新闻发布会」，而 `respond_conversation` 因无选项/按钮全部失败，双向锁死。
- 改动：
  - `AutonomousModels.cs`（`GameFlowRules`）：新增 `IsConversationUiActive(optionCount, canEndTalk, transcriptCount)` 与 `IsPendingPressConferenceBlocker(continueState, hasActiveConversation)`。
  - `NativeInboxAndTalk.cs`：`ReadActiveConversationOnMainThread` 仅在对话控件或对话气泡实际打开时返回 `isActive=true`。
  - `NativeGameFlow.cs`：新增 `PressConferencePending` blocker 及 `advance_game(mode="step")` 对应的 `OpenPressConferenceAsync`——按一次原生 `continue-button` 后，若进入对话面板则返回对话提示，若 FM27 在收件箱选中了发布会邀请邮件（`ReadSelectedResponseOnMainThread`）则返回 `Applied`、稳定 `message_id` 与启用动作（如「谢绝」「出席新闻发布会」）。
  - `skills/fm27-mcp-use/SKILL.md` 补充 `PressConferencePending` 处理指引。
- 构建与测试：Release 构建 0 警告、0 错误；165/165 离线测试通过（新增 `V129PressConferenceTests` 10 项用例）。
- 141 实机（独立副本 `FM27-Bug5360-QA.fm`，柏林赫塔 2028-08-03）：
  - `advance_game(mode="step")` 停在 `PressConferencePending`；再次 `advance_game(mode="step")` 返回 `Applied`，回读 `Inbox message 475850: 庞 帅将要宣布古格沙什维利的加盟` 及可用动作 `谢绝, 出席新闻发布会`；`respond_inbox_message("475850", "谢绝")` 返回 `Applied`（`blockers changed`），随后 `advance_game(mode="step")` 顺利推进到 `2028-08-04`。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `B0A4C5AD1EA4E3B7EEF81B8EC9ABFA5B05EC67F056ED211A599BC7BEB295D6C5` 在部署前后与回载后一致；已回载并恢复 `full_auto`、关闭赛前自动存档；`FM27-Bug5360-QA.fm`、`Downloads\fm27-v2129` 与临时计划任务已清理。
- 发行资产：`FM27AiAssistant-v2.1.29-win-x64-full.zip`（SHA-256 `944d1f5265d43987b84dc1dd490a3f105ed10621fb712026cb0edc4f102d7ef9`）、`FM27AiAssistant-v2.1.29-hermes.zip`（`8f164ad9dbf8b8e4458de2d74f0518a1f6b3d115c19752b659a6aa5ea22c14b3`）、`SHA256SUMS.txt`（`0d6fd23ffa258df62716d17d6e65ccd1eb976c0926fed7860e7981b6c00917c0`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.29（SHA-256 `7e12793de548d33b18fe0d4192ea439a7ae1521e1facc8920a8fbcd2b03e2233`，备份在 `backups/fm27-v2129.v2129/`）；`BUGS.md` 已补 v2.1.29 复验（备份 `BUGS.md.bak-v2129`）；`server-hermes` 已重启并从容器内复验 `version=2.1.29.0` 与正式档状态。

## 2026-12-06 v2.1.28 修复 Hermes 工单 `26d5ee3b5b`（continue 卡在「评估转会报价」）

- 范围：2028-08-03 `Daily/NeedAction`、`continueButtonText=评估转会报价`、`mustRespondGrouping=3`、`mustRespondCount=0`、`blockers=[TransferOffer(grouping 3)]`。`get_transfer_offers` 只返回 2 条已完成的非必答收件箱历史消息（`474702`、`475324`，`mustRespond=false`、`availableActions=[]`），短路了原生 `continue-button` 跳转与「转会活动」页扫描；`propose_transfer_offer_response` 也未按球员/行定位目标。
- 改动：
  - 新增 `TransferOfferRules.cs`（`HasActionableOffer`/`IsActionable`/`HasMustRespondInboxOffer`/`BuildTransferActivityOfferId`/`TryParseTransferActivityOfferId`/`MatchesPlayerName`/`OrderOffersForDisplay`），非必答历史收件箱通知不再拦截原生跳转或转会活动页扫描。
  - `NativeClubAndTransfers.FullAuto.cs`：`QueryTransferOffersAutoNavAsync` 优先必答收件箱报价邮件，其次在 `grouping 3/8` 时触发原生 `continue-button` 跳转，若打开「转会活动」页则遍历左侧全部球员单选项（`SIRadioButton`），按 `StreamedListView` 行容器精准提取每份报价、可用动作（排除底部批量操作栏），生成稳定 ID `ta:p<playerIndex>:r<rowIndex>`，并将可操作报价排在历史行前。
  - `NativeClubAndTransfers.cs`：`ExecuteRespondTransferOfferAsync` 按 `expected_player`（优先）或 `ta:p<playerIndex>:r<rowIndex>` 选中左侧目标球员、短重试等待虚拟化表格按钮启用后点击目标行动作按钮，并回读最新 `GameFlowState`。
  - `skills/fm27-mcp-use/SKILL.md` 补充 `ta:p<playerIndex>:r<rowIndex>` 与 `expected_player` 用法。
- 构建与测试：Release 构建 0 警告、0 错误；155 项离线测试全过（新增 `V128TransferOfferTests` 12 项用例）。
- 141 实机（独立副本 `FM27-Bug26d5-QA.fm`，柏林赫塔 2028-08-03）：
  - 路径一（收件箱必答跳转）：`get_transfer_offers` 自动点击「评估转会报价」并读回必答邮件 `469976`（「拉戈€47.5万求购沙菲尔」，`mustRespond=true`）；`get_inbox_message` 读回 3 个动作，`respond_inbox_message("拒绝")` 后 `mustRespond 1->0`、`CanContinue`，`advance_game(mode="step")` 推进成功。
  - 路径二（转会活动多球员遍历与精准响应）：`navigate_to_screen("transfers")` 后 `get_transfer_offers` 读回全部 4 名球员 6 份报价（5 份 `mustRespond=true`：亨利·沙菲尔 2 份、伊萨克·里德博格 1 份、盐贝健人 2 份；1 份历史 `合同被拒`）；对 `ta:p1:r0`（亨利·沙菲尔）执行 `propose_transfer_offer_response(operation="reject")` + `confirm_proposal(dd20e927ae)` 返回 `Applied`，回读可操作报价 5→4（仅拒绝沙菲尔第 1 份），`continueState` 变为 `CanContinue (grouping=0)`。
- 正式档核对与收尾：`FM27-AUTO-2026-07-15.fm` 哈希 `D2E7392EFEA273CB82DB62BA194B4D7DD75433641E46C0E98B8036AF08833BF1` 在部署前后与回载后一致；已回载并恢复 `full_auto`、关闭赛前自动存档；`FM27-Bug26d5-QA.fm`、`Downloads\fm27-v2128` 与临时计划任务已清理。
- 发行资产：`FM27AiAssistant-v2.1.28-win-x64-full.zip`（SHA-256 `ea2f7e4c439d5d38ad3994117dc0c79a915794f96e718ec9e05235e928cb2c1d`）、`FM27AiAssistant-v2.1.28-hermes.zip`（`9c1a3925b38b588fb2905deeda3facc0b8878ed149a5cea422fea62e083d016a`）、`SHA256SUMS.txt`（`141104f76771f1e36165e302b586d8e2054cb22ddf38e74ead36bfbdbf42030d`）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 的 `fm27-mcp-use/SKILL.md` 已同步到 v2.1.28（SHA-256 `b52406bb1f3b1391546d769185673fcb322c47785890f186ac33954be525d92f`，备份在 `backups/fm27-v2128.v2128/`）；`BUGS.md` 已补 v2.1.28 复验（备份 `BUGS.md.bak-v2128`）；`server-hermes` 已重启并从容器内复验 `version=2.1.28.0` 与正式档状态。

## 2026-12-06 v2.1.27 修正 `screenshot.delivered` 的措辞

- 范围：v2.1.26 的技能文本、CHANGELOG 与发行说明把 `screenshot.delivered` 说成三个截图工具都有，实际只有 `record_story_moment` 与 `report_issue` 的 `screenshot` 对象里有；`capture_game_screenshot` 的响应没有该字段（看 `ok`/`error` 或响应里有没有图片块）。
- 改动：只改文档措辞，行为不变。`skills/fm27-mcp-use/SKILL.md` 两处、`CHANGELOG.md`（2.1.26 条目改准并新增 `[2.1.27]`）、`HANDOFF.md` 的 v2.1.26 条目；`Directory.Build.props` 与 `Plugin.cs` 升到 2.1.27。`docs/ACTIONS_AND_DATA.md`、工具描述与测试都不涉及该字段，未改。
- 构建与测试：Release 构建 0 错误；发布口径 143 项、全量 147 项离线测试通过；`scripts/package-release.sh` 产出 `FM27AiAssistant-v2.1.27-win-x64-full.zip`（SHA-256 `c80cb5fea1ed006ca498e5919edd87aa42ecc4daa4a2da3d92a521510c9f83c8`）与 `FM27AiAssistant-v2.1.27-hermes.zip`（`814fef98a32ace7c47339c0206db04095342a6be06d31aecd22484c494c30529`）。
- 发布：分支 `docs/delivered-wording-v2127`（`412ed93`）squash 合并为 `a541083`，标签 `v2.1.27`，GitHub Release 3 个资产已回下载核对（`SHA256SUMS.txt` `d6edfad9…a0b2f`）；v2.1.26 的发行说明已同步改成修正后的措辞；合并后分支已从本地与 origin 删除。
- 141 部署：`update.ps1` 升级到 2.1.27（旧版备份 `BepInEx\fm27-backups\20261206-030425-426`），18 个安装文件与包内哈希一致；安装后 MCP 回报 `2.1.27.0`。
- 141 实机（独立副本 `FM27-DocQA-v2127.fm`，分支 `fm27-docqa-v2127-fm-62337f56f53c`）：`capture_game_screenshot` 返回 `text` + `image`（PNG 1,151,098 字节、头尾完整，sha256 `77181dc2…9c20`），元数据无 `filePath`/`screenshotPath`；调用后 `%TEMP%\fm27-shot-*.png` 为 0，chronicle PNG 77、工单包 PNG 35 未增。
- 正式档哈希 `19D282D6…493D` 在部署前后与回载后一致；已回载（柏林赫塔、2028-07-29、分支 `fm27-auto-2026-07-15-fm-fb1e0aaa94d8`、`full_auto`、关闭赛前自动存档——回载后自治策略一度回到 `assisted`，已用 `set_autonomy_policy` 恢复）。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 两个 profile 的 `fm27-mcp-use` 技能已同步到 v2.1.27（SHA-256 `57b2b1a3…86de`，与 hermes 包内副本一致；备份 `profiles/<profile>/backups/fm27-v2127.v2127/`，原 v2.1.26 文本 `5ed563af…cea4a`）；`BUGS.md` 已补 v2.1.27 复验（备份 `BUGS.md.bak-v2127`，75,156 → 77402 字节）；容器 `server-hermes` 已重启（`2026-12-06T03:09:51Z`）。
- 容器内复验：`initialize` 返回 `serverInfo.version=2.1.27.0`；`get_status` 读回正式档分支与 `full_auto`；`tools/list` 89 个工具；从容器内调用 `capture_game_screenshot` 返回 `text` + `image`（PNG 1,204,043 字节、1920×1200、sha256 `8cd23ecb…92b3`），无 `filePath`/`screenshotPath`；141 无临时截图残留。
- 收尾：141 上的 `FM27-*` 计划任务、`Downloads\fm27-v2127` 与 QA 副本已清理。
- 观察（与 v2.1.26 相同）：`manage_save_game` load 回执里的 `flowState.saveBranchKey` 在切换瞬间仍是旧存档分支，随后 `get_game_flow_state` 才读回新分支。

## 2026-12-06 v2.1.26 截图交给调用方，游戏机不再留副本

- 范围：`capture_game_screenshot` 虽内联返回 PNG，但仍在游戏机 `chronicle\<存档>\media\` 归档；`record_story_moment`（`take_screenshot` 默认 true）与 `report_issue`（`include_screenshot` 默认 true）只在游戏机写文件，只返回游戏机路径。
- 改动：三个工具都在同一响应里以 MCP 图片块返回 PNG，游戏机不保留持久副本。`GameToolSession` 新增 `CaptureForCallerAsync`（`%TEMP%\fm27-shot-<guid>.png` 临时文件 → 读回字节 → `finally` 删除；`DeleteStaleScreenshotTemps` 清 10 分钟前残留）。响应去掉 `filePath`/`screenshotPath`，新增 `suggestedFileName`；`record_story_moment` 与 `report_issue` 另有 `screenshot.delivered`，`capture_game_screenshot` 没有该字段；`label`/`category` 保留，改用于建议文件名。`StoryChronicleStore.BuildScreenshotPath` 改为静态 `BuildScreenshotFileName`（不再建目录）；工单包与分镜不再含截图文件，工单包写明图片已交给调用方；`IssueReportRecord` 新增 `ScreenshotDeliveredToCaller`。
- 已知限制：Unity `ScreenCapture` 必须给文件路径，游戏机仍有一次瞬时写入（读回后立即删除）；旧存档已有的 `chronicle\...\media\*.png`（77 张）与旧工单包截图（35 张）未清理。
- 构建与测试：Release 构建 0 错误；离线测试全过（发布口径 143 项、全量 147 项）；新增 `StoryMomentAndIssueReportHandTheScreenshotToTheCallerAndKeepNoGameHostCopy`，`V200AutonomousAcceptanceTests` 改用 `BuildScreenshotFileName` 并保留旧记录路径覆盖。
- 发布：分支 `fix/screenshot-to-caller`（`fd70e85`、`ef2f93f`、`bd3ec1b`）squash 合并为 `efe4b4d`，标签 `v2.1.26`，GitHub Release 3 个资产已回下载核对——完整包 SHA-256 `4cc8658481dbc16a4aa21090953521bb037f8c77fe68593247532a4b1dfae617`，hermes 包 `e43e5c87048231c1f4b471bea464d80396bc4f3ec333ffb9faa03d56acdb2282`，`SHA256SUMS.txt` `58325294c2918e0e126ff5a6118d8f27ea6a72a7011adea2907a33d352f856d3`；合并后分支已从本地与 origin 删除。
- 141 实机（独立副本 `FM27-ShotQA-v2126.fm`，分支 `fm27-shotqa-v2126-fm-4e91930cbca8`；WSL 作为远程调用方）：三个工具均返回图片块（1,203,862 字节、1920×1200、PNG 头尾完整、sha256 `b4375b38a876ea4821c703d1ac643f7ccbe66cf189ae90c5cbc587f40f43ef7d`），元数据无 `filePath`/`screenshotPath`；`take_screenshot=false` 不带图片；图片为真实游戏画面（柏林赫塔 2028-07-29 Portal）。
- 141 残留核对：chronicle PNG 77（未增）、工单包 PNG 35（未增）、`%TEMP%\fm27-shot-*.png` 0；测试 chronicle 仅 `moments.jsonl`，工单包仅 `issue.json`/`issue.md`。
- 正式档哈希 `19D282D6…493D` 在部署前后与回载后一致；已回载（柏林赫塔、2028-07-29、分支 `fm27-auto-2026-07-15-fm-fb1e0aaa94d8`、`full_auto`、关闭赛前自动存档）；MCP 回报 `2.1.26.0`、89 工具；18 个安装文件与包内哈希一致。
- 收尾：141 上的 `FM27-*` 计划任务、`Downloads\fm27-v2126`、QA 副本与测试 chronicle/issue 目录已清理。
- Hermes（Orange Pi）：`fm27` 与 `fm27-local` 两个 profile 的 `fm27-mcp-use` 技能已同步到 v2.1.26（SHA-256 `5ed563af…cea4a`，与 hermes 包内副本一致；各自备份在 `profiles/<profile>/backups/fm27-v2126.v2126/`，原 v2.1.25 文本 `81a9fe9e…91ce`）；`BUGS.md` 已补 v2.1.26 复验（备份 `BUGS.md.bak-v2126`，71,921 → 74,002 字节）；容器 `server-hermes` 已重启（`2026-12-06T02:44:13Z`）。
- 容器内复验：`initialize` 返回 `serverInfo.version=2.1.26.0`；`get_status` 读回正式档分支 `fm27-auto-2026-07-15-fm-fb1e0aaa94d8`（柏林赫塔、2028-07-29、Portal、`full_auto`、关闭赛前自动存档）；`tools/list` 89 个工具；从容器内调用 `capture_game_screenshot` 返回 `text` + `image`（PNG 1,204,040 字节、1920×1200、sha256 `85d660d9…a44b1`），无 `filePath`/`screenshotPath`；调用后 141 `%TEMP%\fm27-shot-*.png` 为 0，chronicle PNG 77、工单包 PNG 35 未增。
- 字段提醒（已写入 Hermes `BUGS.md`）：`screenshot.delivered` 只在 `record_story_moment` 与 `report_issue` 的 `screenshot` 对象里，`capture_game_screenshot` 响应没有该字段；仓库 `skills/fm27-mcp-use/SKILL.md` 的并列描述已在 v2.1.27 修正。
- 观察：`manage_save_game` load 回执里的 `flowState.saveBranchKey` 在切换瞬间仍是旧存档分支，数秒后 `get_status`/`get_game_flow_state` 才读回新分支。

## 2026-12-06 v2.1.25 探针收录已显示但未启用的控件

- 范围：探针主循环额外要求 `el.enabledInHierarchy`，球衣号码页 20 个号码下拉（显示但未启用）不进探针与工单。
- 改动：只改 `NativeScreenshotAndDiagnostics.cs` 的 `ReadUiDiagnosticsProbeOnMainThread` 主循环——过滤条件只保留 `NativeUiTableHelper.IsShown`，未启用的按钮与下拉同样生成条目并加 `[DISABLED]` 前缀；总数与截断标记沿用 `seenBtn`/`seenDd` 统计，弹窗按钮优先收集与 400/200 上限不变。
- 构建与测试：Release 构建 0 错误，142 项离线测试通过。
- 发布：提交 `5347c47`、标签 `v2.1.25`、GitHub Release（3 个资产）；完整包 SHA-256 `038367cb62385926308a1ec5af7b8f6e12fbb25594a3bb99a3916997691e8cdc`，hermes 包 `61a7ce0ce99a0cd8e88d605a5bcc68c12b67449af41ab32480b9235e55375525`。
- 141 实机（独立副本 `FM27-Bug35-ProbeQA.fm`，球衣号码页）：按钮总数 63→68、下拉总数 20→40，截断标记均为 false；20 个号码下拉全部出现（`[DISABLED]SIDropdown[NN](50 choices,)`），「取消改变/清除全部/确认球衣号码」为 `[DISABLED]`，「委托助教安排」为启用；`issue.md` 写为 `Visible Buttons (68)`（5 个 `[DISABLED]`）与 `Visible Dropdowns (40)`（20 个 `[DISABLED]`、20 个号码下拉）。
- 正式档哈希 `19D282D6…493D` 在部署前后与回载后一致；已回载（柏林赫塔、2028-07-29、分支 `fm27-auto-2026-07-15-fm-fb1e0aaa94d8`、`full_auto`、关闭赛前自动存档）。
- 部署一致性：141 已装 `2.1.25.0`，其技能文本与仓库最新版哈希一致（`81a9fe9e…91ce`）；Hermes `BUGS.md` 已补 v2.1.25 复验（备份 `BUGS.md.bak-v2125`），`fm27` 与 `fm27-local` 两个 profile 的技能均已同步（备份 `profiles/<profile>/backups/fm27-v2125.v2125/`），容器已重启并从容器内读回 `2.1.25.0` 与正式档。
- 收尾：141 上的 `FM27-*` 计划任务、`Downloads\fm27-v2125`、QA 副本与验证用工单包已清理。

## 2026-12-06 v2.1.24 UI 探针与工单包不再静默截断

- 范围：`get_diagnostics_bundle` 的 uiProbe 把可见按钮截断在 60、下拉截断在 25 且无截断标记；`report_issue` 的 `issue.md` 又只写前 25/15 条，球衣号码页控件因此在探针与工单里都看不到。
- 探针：`NativeScreenshotAndDiagnostics` 主循环上限提高到 400 按钮 / 200 下拉，并统计全部可见控件的真实总数；`UiDiagnosticsProbeSnapshot` 新增 `visibleButtonsTotal`、`visibleDropdownsTotal`、`visibleButtonsTruncated`、`visibleDropdownsTruncated`。
- 工单：`IssueReportStore` 写明总数与是否截断，并列出探针已捕获的全部控件，不再二次截断到 25/15。
- 构建与测试：Release 构建 0 错误，142 项离线测试通过。
- 发布：提交 `089acd5`、标签 `v2.1.24`、GitHub Release（3 个资产）；完整包 SHA-256 `f8b8d9613710bdc02c13ccd92544bcc14ea190b28d5888e17caff4228a5567a9`，hermes 包 `be6695341345da09b0577c7dd87b8e662279bb73b1f4d4c0c115d4d648922000`。
- 141 实机（独立副本 `FM27-Bug35-ProbeQA.fm`，球衣号码页）：`get_diagnostics_bundle(include_ui_probe=true)` 返回按钮总数 63、下拉总数 20、两个截断标记 false，列表长度与总数一致；`report_issue` 生成的 `issue.md` 下拉行写为 `Visible Dropdowns (20): …` 并列出全部 20 项（按钮行同一格式，未单独取样）。正式档哈希 `19D282D6…493D` 在部署前后与回载后一致；验证后已回载（柏林赫塔、2028-07-29、分支 `fm27-auto-2026-07-15-fm-fb1e0aaa94d8`、`full_auto`、关闭赛前自动存档）。
- 已知缺口：探针主循环仍要求 `enabledInHierarchy`，球衣号码页的 20 个号码下拉（显示但未启用）不进探针与工单；已另存建议卡。
- 部署一致性：141 已装 `2.1.24.0`，其 `fm27-mcp-use` 技能文本与仓库最新版哈希一致（`f695b752…da4d`）；Hermes `BUGS.md` 已补 v2.1.24 复验（备份 `BUGS.md.bak-v2124`），`fm27` 与 `fm27-local` 两个 profile 的技能均已同步到同一版本（备份 `profiles/<profile>/backups/fm27-v2124.v2124/`），容器已重启并从容器内读回 `2.1.24.0` 与正式档。
- 收尾：141 上的 `FM27-*` 计划任务、`Downloads\fm27-v2124`、QA 副本与验证用工单包已清理；`dist` 中 v2.1.22 的两个包已恢复为已发布资产的哈希。

## 2026-12-06 v2.1.23 球衣号码读取与 assign 实现

- 范围：`get_shirt_numbers` 不返回球员行（`players` 恒空、`availableNumbers` 固定 1–30），`propose_shirt_numbers(operation="assign")` 未实现（执行器只处理 `auto_assign`/`confirm`）。
- 读取器：改为从球衣号码页自身的会话名单（`<base>.SquadNumbers.Players`）按每个 `PersonReference` 的 `UniqueId` 解析球员 ID、姓名与位置，不再依赖只覆盖一线队的 Index 映射；号码占用与空闲来自页面号码下拉选项文本（`-` / 纯数字 / `N. 球员名`）。实机 56 人全部解析（未解析 0），可用号码 3/44/48，10 人待分配。
- assign：按可见行绑定（`Items.<hex>.binding.UniqueId`/`.Index`）与下拉所在表格行槽位（`NativeUiTableHelper.RowOf`）配对；滚动改用该表格自身的滚动视图（先 `ScrollViewToScroll`，再祖先、再后代）；读回不符时先把下拉恢复为原值再返回，不留半应用草稿。
- 确认：页面无待确认改动时返回明确错误，不再只报「Could not execute」。
- 诊断：两轮临时 `debug` 字段（已全部撤掉，模型与读取器均无残留）确认可见行键为十六进制、下拉位于 `StreamedTable+Cell`、表格滚动视图在表格内部。
- 测试：新增 `ShirtNumberChoices.cs`（`ShirtNumberChoiceParser`/`ShirtNumberAvailabilityBuilder`）与 `V123AcceptanceTests`，全量 142 项通过。
- 141 实机（独立副本 `FM27-Bug35-ShirtQA.fm`；正式档 `FM27-AUTO-2026-07-15.fm` 哈希 `19D282D6…493D` 在本轮三次部署前后一致）：`get_shirt_numbers` 返回 56 人；对不在首屏的乔治·加姆（`2000330176`）执行 `assign` 44 号，滚动命中并读回 `number=44`；随后 `confirm` 点击页面确认按钮并确认原生弹窗，号码持久化（47 已占 / 2 空闲）。
- 协作归属：`GameStateReader.cs` 中转会页 `activeScreen="Transfers"` 的判定由协作会话 `mvs_b321c4d53ae94e919cdd2bfbb9d19d1c` 提供，随本版本一并提交，其逻辑与顺序未改动。
- 已知限制：号码 ≥50（超出页面下拉提供的 1–49）的球员会被标为 `needsNumber`；行槽位与绑定 `Index` 不一致时回退到自上而下顺序；`competitionName` 仍为空。
- 发行资产：`FM27AiAssistant-v2.1.23-win-x64-full.zip`（SHA-256 `6029355e20b7cdbb5529b2e13b0d48516be0344794887f909268ffe73dcf1ff4`）、`FM27AiAssistant-v2.1.23-hermes.zip`（`408d3cb537fd0e134bfd543605d2d08cb0486655e309e0493e1ee8fad0e42a15`）、`SHA256SUMS.txt`。

## 2026-12-06 v2.1.22 修复 Hermes 11 条未结工单

- 范围：7 条新上报（`678cb36777` blocker、`eaafb757e5`、`a401bfadac`、`25f60eddc4`、`cbe765fc46`、`56242e69c7`、`6a39b5b42f`）与 4 条旧待修（#4 `2ec349ca94`、#6 `ede44ba89f`、#13 `aa38b2d4cb`、#16 `1570b220bc`）。
- 弹窗与比赛内卡死：`respond_dialog` 按标题/正文/按钮识别弹窗，同一弹窗重开返回 `Rejected`（`reopened=true`、`reopenCount`）并阻止无限重试；关闭战术覆盖层后复检，新增 `control_match_flow(close_panel)` 与 `get_match_day_flow` 的 `isPanelOpen`/`panelKind`/`panelCloseAvailable`；弹窗打开时 `availableFlowActions` 给出 `respond_dialog`/`close_panel` 而不是空列表。
- 实时阵容：`ReadMatch` 改为绑定树 + 可见阵容条两级读取，首发判定放宽到 1–11 人（红牌后 10 人不再整半场失败），输出 `lineupSource`/`visibleStarters`/`visibleBench`/`sentOff`/`injuryHints`；换人预检与回读接受 `visible-bar` 来源；事件监听新增 `dialog_reopened` 与 `injury_dialog`。
- 回执与超时：球衣号码确认纳入 `Processing` 回执并有界等待原生确认弹窗（未出现时 `PendingInGame` + `dialogExpected=true`），新增号码/收件箱/弹窗回读分支；同步写 45 秒软上限，超时返回 `Processing` + `proposalId` + `requestId` + `nextAction=wait_for_proposal`；直接工具回执带 `requestId` 并写入请求日志，重启后 `get_proposal_status` 不再返回 `UnknownOutcome`；`respond_inbox_message` 用状态变化等待并区分 `applied`/`appliedButUnconfirmed`/`notApplied`。
- 档案/合同/导航：`get_player_detail` 支持 `player_id` 并复用 `search_players` 钉住的行（`source`/`profileOpened`）；`search_players` 不再静默丢弃读不到的行（`unreadableRows`）；`get_contract_negotiation` 按原生面板与最近合同提案判定 `isActive`/`stage`（`Submitted`/`AwaitingResponse`）并给出 `pendingInboxMessageId`/`nextAction`；导航回执改为 `navigated`/`pageReady`/`route`/`availableEntries`，页面已开但控件未就绪不算失败。
- 旧工单：定位球页已配置时 `propose_setup_wizard` 返回 `Applied` + `alreadyConfigured=true`；`scout_player` 可打开自由球员档案，自由球员转会报价提前 `Rejected` 并指向 `start_free_agent`；#13 代码未改（v2.1.0 已修并实机闭环），仅回写工单状态。
- 构建与测试：Release 构建 0 错误；130 项离线测试通过（新增 `V122AcceptanceTests`，并按新回执契约更新 `McpBridgeAcceptanceTests` 的重启后回执断言）。
- 141 实机（独立副本 `FM27-Bug35-QA.fm`；正式档 `FM27-AUTO-2026-07-15.fm` 哈希 `19D282D6…493D` 在两次部署前后一致，回载后复核 `match=True`）：
  - 已验证：transfers 从 Portal 实际导航（`route=guid`）；`get_player_detail(player_id=…)` 读到检索候选的姓名/年龄/位置；自由球员 `scout_player` `Applied`、转会报价提前 `Rejected` 并提示 `start_free_agent`；`start_free_agent` 后 `get_contract_negotiation` 返回 `isActive=true`、`stage=Promises`；`respond_inbox_message` 判定 `Applied`（`mustRespond 1->0`）；`respond_dialog` 在 4 个真实弹窗上正确识别「同标题不同正文的下一个确认弹窗」；比赛中 `get_live_match_state` 为 `lineupSource=binding` 且条件可读；`close_panel` 在无面板时返回 `Applied` 且不动暂停态；换人 `PendingInGame` 后恢复推进（20′→24′，`subsUsed=1`）；球衣号码 `auto_assign`/`confirm` 返回 `Processing` 并收敛为 `Applied`（原生确认弹窗已确认）。
  - 未复现/未验证：38′ 伤病弹框循环与红牌 10 人场景未在本场复现（可见阵容条降级读取与 `dialog_reopened`/`injury_dialog` 事件只有离线覆盖）；比赛内战术面板本场未自动弹出，`close_panel` 的「面板已开」分支未实机验证；定位球「已配置」分支因定位球页在赛前与比赛日赛前均无法打开而未实机验证；`respond_dialog` 的「关闭」分支未单独取样（现有样本均为「下一个弹窗」）。
- 已知缺口：`get_shirt_numbers` 仍不返回球员行（`ReadShirtNumbersOnMainThread` 未填充 `players`/`usedNumbers`），因此号码 `assign` 的回读只能停在 `Unverified`，`confirm` 靠 `continue.State` 收敛。
- 141 已部署 2.1.22（MCP 回报 `2.1.22.0`）；`fm27-mcp-use` 技能文本的本次更新随下一次安装生效。验证后已回载正式档（分支 `fm27-auto-2026-07-15-fm-fb1e0aaa94d8`、柏林赫塔、2028-07-29、`full_auto`、关闭赛前自动存档），141 上的 `FM27-*` 计划任务、`Downloads\fm27-v2122` 与 QA 副本已清理。

## 2026-12-05 v2.1.20 开球接管、转会报价与自由球员详情

- Hermes 会话记录显示，赛前推进后执行了 `sleep 45`，重新读取已是 22′，柏林赫塔 0–1 落后。已更新 `SOUL.md`、实战笔记及 MCP 技能，开球时使用 `wait_for_state_change(until="match_ready")` 和 `wait_for_match_event(resume_first=true)`。全自动开球在首次可播放时由游戏插件暂停一次，回读为 `ReadyPaused`。
- Bug #33 在 2028-07-03 柏林赫塔独立副本实机通过。卡普拉利克（63038267）的 €150,000 转会报价按原生会谈「开价」提交，随后回读「退出会谈」。提案 `80cd78a75f` 返回 `Applied`、`submittedToGame=true` 和 `fee=150000`，执行阶段 10.874 秒。之后的 `get_transfer_offers` 读到的是消息里的入站条目。本次报价成功由游戏原生会谈确认。
- 同一副本按姓名和 ID 读回两名自由球员优素福·卡巴达伊（2000066002）及安杜·约贝尔·凯拉蒂（2000076664）的档案、位置和球探可见属性。本次转会报价验收覆盖固定转会费。
- 发布代码 `a1919f2`。Release 构建 0 个错误、0 个警告，98 项离线测试通过。三个 GitHub 资产已回下载核对，Windows 完整包 SHA-256 为 `3650923ffa37b0cdfb9e8c4b281884dd43fd42511bae781254db5e90adbba4cd`。141 已核对全部 18 个安装文件。
- 开球的实机测试做到更换独立副本的赛前阵容。玩家要求接手验收后停止测试，等待副本的最后一笔阵容提案结束，再切换到正式档。开球的原生暂停和事件接管仍由玩家验收。
- 141 已回载 2028-07-03 柏林赫塔正式档，下一场对里德，散列与部署前一致。Hermes 容器回读同一正式分支、版本 2.1.20.0、89 个工具、`full_auto` 和关闭赛前自动存档。维护期间只在独立副本修改阵容和提交报价。

## 2026-12-05 v2.1.19 MCP 延迟和招募市场

- 提案回执保留调用方的 `request_id`。同一请求断开后可以在新 MCP 会话取回原提案。已展示的确认可主动排队并在执行时重新校验。等待提案或状态变更时，状态读通道继续可用。
- 141 的 2028-04-27 独立副本复跑五个相同目标槽位。v2.1.18 合计 218.896 秒，中位 48.77 秒。v2.1.19 合计 97.992 秒，中位 19.582 秒，五个槽位均回读目标 ID。新回执 4.735–4.875 秒，提案运行中的状态读取 1.984 秒。主动断开 MCP 后使用同一 `request_id` 取回同一提案。
- Bug #32 `9a9754f1f3` 的俱乐部字段曾错误地取自 `LoanClub`，并且把可见行数当成全量命中。柏林赫塔 2028-07-03 的副本确认卡普拉利克 `63038267` 效力于荷尔斯泰因基尔，合同到 2030-06-30。招募页原生回读无筛选 5,032 人、挂牌出售 143 人、可租借 490 人、自由球员 1,275 人、合同即将到期 29 人。前腰为 476 人，边锋为 863 人，28 岁及以下边锋组合命中 631 人，位置和年龄均由 FM27 执行。自由球员用独立合同入口，转会和合同动作支持异步回执。
- 杰克·亨德利原生搜索读回 `isFreeAgent=true`。零费用转会提案返回 `Rejected` 并提示选择 `start_free_agent`，`submittedToGame=false`。
- 合同入口在 2028-02-19 的独立奥尔良副本复验。洛尼·洛朗提案 `9ff01149b9` 为 `Applied`，游戏原生「询问签约可能？」处理后回读 `Promises`，独立查询显示「确定承诺」「取消协商」。验收止于发起协商。
- 比赛加载和就绪状态的分类通过离线覆盖。2028-07-03 副本中，原生阵容弹窗指出两名球员没有参赛资格。已在实机确认 `wait_for_state_change(until="match_ready")` 在赛前阻塞时返回等待超时。实机开球后的就绪事件尚未复验。
- 发布代码 `709fdae`。Release 构建 0 警告、0 错误，97 项离线测试通过。三个 GitHub 资产已回下载核对，Windows 完整包 SHA-256 为 `5e0baf2b94bbdbe6445c5cff34cfdc72886af4c869d148644ed4a9fe1aa8f5ef`。141 安装的 18 个文件均与发布包一致。
- 正式档已回载至 2028-07-03 柏林赫塔赛前战术页，原档哈希一致，恢复 `full_auto` 和关闭赛前自动存档。Hermes `fm27` 已更新技能并从容器实测连接，返回 89 项工具和同一正式存档。技能备份位于 `fm27/backups/fm27-v2119.csvzmb_q/SKILL.md`。

## 2026-12-05 v2.1.18 修复跨日推进、失效必答信与续约菜单

- 代码提交 `ec824a1`、`168ab60`。141 游戏版本 `27.1.1.2511875`。Bug #30 `703a0cf1fb` 的跨日推进达到时间预算即返回最后回读，含日期、已提交的 Continue 次数与 `flowStateNeedsRefresh`。独立副本从 2028-05-19 推进时首个回执于 35.13 秒返回 `PendingInGame`，回执和独立查询均读回 05-21。恢复到原目标的后续请求在 35.29 秒返回回执，独立查询看到 05-22 的原生结算，并在新必答事项处停止。
- Bug #31 `e7ba363abc` 已用 v2.1.17 在副本复现。接受柏林赫塔后，奥尔良旧董事会信仍标为必答且无响应控件，单步推进被拒。v2.1.18 在 FM27 可继续、grouping 为 0 且唯一必答信无可用动作时，实机核对无动作的董事会信 `419585` 后点击一次原生 Continue，返回 `Applied`。独立回读同日柏林赫塔及三封新俱乐部必答说明。
- 续约工单 `8a2e999565`。独立 2028-05-19 副本按 `2000191471` 命中朱尼尔·恩甘比的原生「合同 → 开始合同协商」`PersonOfferContract`，回执 `Applied`，独立回读 `get_contract_negotiation` 的 `Promises` 阶段，以及「确定承诺」「取消协商」。验收限于发起协商。
- Release 构建 0 警告、0 错误，96 项离线测试通过。GitHub 三个资产已回下载核对。Windows 完整包 SHA-256 为 `fc9e264df8a30d0449fefb6d8db996d0d11b3a3c608e449408353adddbe35895`。141 已核对全部 18 个安装文件。Hermes `fm27` 已同步 MCP 技能，备份位于 `fm27/backups/fm27-v2118.mppecge8/SKILL.md`。
- 141 已重新载入正式档至 2028-05-22、奥尔良体育联盟、`CanContinue`，恢复 `full_auto` 及关闭赛前自动存档。正式文件通过部署前的 SHA-256 校验。原档备份位于 `Downloads/fm27-v2118/FM27-AUTO-before-v2118.fm`。Hermes 工单表已更新。

## 2026-12-04 修复 Hermes 冠军赛后的自动续接

- 实现提交 `abae1e5`。奥尔良体育联盟 4–1 击败 US 孔卡诺夺冠后，旧钩子拒绝了带空格的比赛键。比赛键现允许最多 100 个可打印字符，并排除首尾空白。其余交接条件沿用原检查。
- 实机、赛后存档回执和 `last_confirmed_save` 均确认同一正式存档分支已到 2028-05-12。项目和待处理交接的顶层日期仍是 05-06。备份后校正日期，SOUL 增加赛后回读游戏状态、写入项目日期并再次核对的步骤。
- 已部署到 Orange Pi 的 `fm27` profile，备份在 `fm27/backups/fm27-boundary-format.jbxmb8om/`，空闲重载后刷新该 profile 的提示。原聊天恢复 2028-05-12 冠军赛后检查点，网关确认续接回合启动。原目标及停手条件随交接恢复。实机确认已推进到 2028-05-14，在处理愿景、赛季总结及季前集训三封必答信后存档成功。职位中心读回有空缺。Hermes 在原聊天继续核实克雷莫纳的赛事级别，随后按既有执教目标判断是否值得申请。
- 隔离测试覆盖真实比赛键、控制字符和长度边界、过期日期、同记录继续、新记录轮换、无比赛边界以及目标完成后空闲。

## 2026-12-04 v2.1.17 报名接口返回免注册规则

- 实现提交 `9f91d42`。现有 `get_squad_registration` 新增 `additionalRules`，读取当前选中赛事报名页上可见的附加规则，包括免注册的年龄截止日和培养条款。字段保留 FM27 原文。空数组表示未读到附加条款。报名勾选控件和比赛资格各自以游戏回读为准。
- 141 用 `FM27-Bug27b-QA.fm` 验收。Orange Pi 的 Hermes 容器通过实际 MCP 端点读回法国足球国家联赛两条免注册规则：2027-06-20 时年龄未超过 20 岁，以及 15 至 21 岁期间在本国受训达 3 年。报名窗口仍回读为关闭。实机覆盖中文报名页。
- Release 构建 0 警告、0 错误，89 项离线测试及命名管道回包检查通过。GitHub 三项资产已下载核对。Windows 完整包 SHA-256 为 `d99459da5f530d75a371c13efee9f6a97bf5391cdc8e9bd0ccccbddc7b424a52`。141 校验 18 个安装文件。Hermes `fm27` 技能已更新，备份在 `fm27/backups/fm27-v2117.sbasrd0a/`。
- 按玩家确认，在 Hermes 保存 2028-05-06 对维萨勒斯赛前进度后暂停该回合。部署前备份 `Downloads/fm27-v2117/FM27-AUTO-before-v2117.fm`，重新载入时确认同一正式档分支、日期和对手，原文件 SHA-256 与切换前相同。恢复了 `full_auto` 与关闭赛前自动存档的设置。Hermes 仍停在此次维护暂停点。

## 2026-12-04 v2.1.16 修复 Hermes Bug #27b 报名草稿误报

- 工单 `4423dcca4b`，实现提交 `456a166`。奥尔良体育联盟 2028-04-27 对瓦朗谢讷赛前，国家联赛报名页原生显示「注册关闭中，65 天后重新开启」。v2.1.15 冷读副本后能找到莫维尔和莱奥德，勾选莫维尔也能改变草稿，但游戏仍拒绝其出场。
- v2.1.16 从当前可见报名页按球员 ID 汇总候选，报告报名窗口和草稿状态。141 独立档读回两名门将、`isWindowOpen=false` 和 `canConfirm=false`。注册、撤销注册、自动选择、确认四项步骤均被拒绝，`submittedToGame=false`，规则和每人的勾选值一致。两次回读中，一次未解析出贝利的 ID，另一次回读到了该 ID。原报告中两名门将在热运行现场同时缺席的状态未复现。
- Release 构建 0 警告、0 错误，89 项离线测试通过。GitHub 发行的三个资产均已回下载校验，Windows 完整包 SHA-256 为 `ca6f8f1aef7e7c66d75ef5d64898728bfad2f2973fc4086b6408276612803805`。141 已核对全部 18 个安装文件，Orange Pi 的 Hermes `fm27` 技能已更新，备份位于 `fm27/backups/fm27-v2116.kybdpzdl/`。
- 141 副本确认莱奥德受伤。将健康的 20 岁预备队门将梅尔文·埃尔南德兹（`2000509102`）升入一线队，首发槽 0 回读正确，提交后原生进入球衣号码提示并提醒只选了六名替补。验收到该提示。开放报名窗口的实机提交未复验。
- 已重新载入 141 正式档至 2028-04-27 对瓦朗谢讷赛前，仍为 `full_auto`，赛前自动存档关闭。正式档散列与接手时相同。Orange Pi 的 Hermes 容器通过 MCP 读回版本 `2.1.16.0`、87 个工具和正式存档分支，`BUGS.md` 已记录结果。

## 2026-12-04 v2.1.15 修复 Hermes 新 Bug #26–29

- 代码提交 `718451e`。Release 构建 0 警告、0 错误，89 项离线测试通过。GitHub 三项发行资产已回读校验。完整包 SHA-256 为 `781d271e3421afe2ba2d7470522f44989ce16483cf17a43b15551064fa8ce158`。
- 新 #26 `d7bdd699dc` 和 #28 `d94bf3b172`。IGE 限定原生 `IGEGenericCard`，等待请求的球员身份就绪，然后才读取标签页或执行操作。141 的 `FM27-Bug26-QA.fm` 连续打开纳齐赫两次，并在「个人信息」读回原生医疗动作。提交「移除所有伤病」后回读 `Applied`，球员档案由 `isInjured=true` 变为 `false`。
- #27 `f607522cae`。冷启动后读到预备队 24 人及青年筛选 26 人。以原生 `PersonChangePlayersClubSquad` 和「转到一线队」匹配目标球员菜单，莱奥德、莫维尔、埃拉祖齐均提升并回读。三人出现在国家联赛报名页且可按 ID 操作。埃拉祖齐勾选后回读为已报名，规则 20/20。莱奥德也勾选成功，规则随之报 21/20，原生禁止确认。这些写入都发生在独立测试档。
- #29 `1ec3169380`。招募工具打开并核对实际球员数据库。141 实测 `position=门将,max_value=0` 和 `position=GK` 均返回萨图尔宁·阿尔拉格比（`36515153`）。结果计数范围是当前可读取的数据库行。
- 141 已安装 v2.1.15 并核对全部 18 个清单文件。正式档重新载入到奥尔良体育联盟 2028-02-19，核对 `full_auto`、关闭赛前自动存档，正式文件散列与部署前一致。Hermes 的 `fm27` 技能及四项工单已更新，技能备份位于 `fm27/backups/fm27-v2115.L6UgLg/`。

## 2026-12-04 v2.1.14 修复旧 Bug #26 的战术回执

- 原工单是 2027-11-06 对克雷泰伊赛前断线。141 在香港时间 03:00:51 至 03:06:33 记录到 WLAN 断开及关联失败，FM27 与 MCP 进程在该时段持续运行。Hermes 于 03:02:27 进入重连退避，03:10:28 自行恢复。生涯在原分支的赛前谈话恢复，四项赛前设置仍在，并最终 2–1 结束比赛。
- 实现提交 `02fb6e6`。战术指令复用赛前选人的提案回执。执行无法在约 8 秒内验证时，返回 `Processing` 和原提案 ID。连接恢复后可用 `get_proposal_status` 查询，执行中阻止第二次提交。Release 构建 0 警告、0 错误，89 项离线测试通过，GitHub 三个发行资产已回下载核验。Windows 包 SHA-256 为 `2e30d96c0593a890f016d13eb67e5c6fba7df7ad35bb0a57e8dfdb5a8fa357c3`。
- 141 通过 Steam 重启进入 `2.1.14.0`，校验 18 个安装文件。重启期间 Hermes 原会话自动重新连上并成功调用 FM27 工具。`fm27` 技能已更新，备份位于 `fm27/backups/fm27-v2114.2l0E8Y/`。无线网络未调整，原 11-06 现场未重演。
- 141 独立 `FM27-Bug26-QA.fm` 将后防线设为「相对靠后」。27.06 秒返回 `Processing` 和提案 `aa64e82a19`，换 MCP 会话后同一提案回读为 `Applied`，另取战术指令核实 `valueId=807423041`。已重新载入正式档 2028-02-19，恢复 `full_auto` 和关闭赛前自动存档，文件散列保持一致。
- 同日下午 Hermes 工单表另外新增了 #26（IGE 治疗）、#27（预备队提升及报名）、#28（IGE 面板绑定）和 #29（招募球员搜索）。表内 #26 与先前详细记录的断线 #26 是两条不同工单。

## 2026-12-04 降低 Hermes 比赛会话轮换频率

- 保留每场赛后的保存、状态回读和独立续接回合。同一会话已打两场且最近一次输入低于 50 万 token 时，可以接第三场。达到 50 万、读数缺失或第三场完成时轮换。无比赛期间仍按原七日交接规则处理。
- 输入量使用 Hermes 在回合结算后保存在活动会话记录中的 last_prompt_tokens。续接记录携带由钩子设置的会话 ID 和该会话已打场次，换会话后重新计数。
- Orange Pi 的 fm27 profile 单独设置 compression.threshold = 0.80，并同步钩子和 SOUL 的轮换说明。备份为 `fm27/backups/fm27-match-cadence.52256xgc/`，通过 Hermes 的空闲后重启机制安装。旧续接立即开了下一轮，因此在 2028-02-12 赛后做了一次维护暂停，并核对了暂停前已提交的战术写入。香港时间 14:27 网关重载并加载了新钩子，检查同分支的安全停点后，原聊天已重新开始执行原续接目标。
- 隔离校验覆盖同会话续接、第二场 50 万门槛、第三场轮换、缺失读数、无比赛七日停点和目标完成。按玩家要求跳过正式存档连跑验收。

## 2026-12-04 修复 Hermes 生涯状态文件超限中断续接

- 香港时间 13:15，奥尔良体育联盟在游戏内 2028-02-05 以 2-1 战胜 SM 卡昂后生成赛后交接。交接 JSON 为 2,661 字节，项目 STATE.json 为 67,960 字节。旧钩子用同一个 64 KiB 上限读取两者，读取 STATE.json 时拒绝交接，网关没有提交下一轮。
- 交接 JSON 继续使用 64 KiB 上限，STATE.json 使用独立的 4 MiB 上限，超限日志标明文件名和限制。隔离测试复现旧钩子拒绝大状态，验证新钩子接受大状态，校验两个上限的边界以及日期冲突和待处理阻塞拦截。
- Orange Pi 的 fm27 钩子已更新并核对散列。所有 profile 的执行队列空闲时重启共享网关，启动日志确认加载钩子。旧钩子备份位于 `fm27/backups/fm27-large-state.H8uHTv/`。
- 141 的实时存档分支、日期和可推进状态均与交接吻合。原聊天接受了一次恢复提交，恢复回合已通过 MCP 回读存档和比赛流程，并报告下一场目标。原交接保存在 `fm27/backups/fm27-recovered-checkpoints/`。本轮赛后的下一次自动轮换待观察。

## 2026-12-03 v2.1.13 MCP 截图传输

- `capture_game_screenshot` 在同一次响应中返回原始 PNG 的 MCP 图片块和原有截图元数据。归档文件在游戏机，Hermes 的图片缓存建立在调用端。
- Release 构建 0 警告、0 错误，88 项离线测试通过。新增的 HTTP 回归测试经真实 MCP 伴随进程和游戏管道核对 PNG 字节、元数据及截断报错。
- 实现提交 `05e1e73` 已发布 GitHub v2.1.13，Windows 完整包 SHA-256 为 `9e1b87e97a59585097a6854c1cefa9bc4c2186cf51e7824ae1776953205f32c1`，三个发行资产的远端散列均与本地一致。
- 本机 Windows 已安装 v2.1.13 并核对 18 个文件，Steam 启动停在云同步 `pendingcloudsessions`，本机游戏端未完成实机取图。Orange Pi 上的 `fm27` 和 `fm27-local` 使用技能均已同步。
- 141 的 v2.1.12 现场确认旧 MCP 回包只有文本元数据。按玩家确认先备份原档，再等当前比赛结束后保存 2027-08-28 的进度。常规关闭超时后，核对已保存的 SHA-256，再结束旧进程，通过官方脚本安装并从 Steam 启动 v2.1.13。已核对 18 个安装文件和重启前后的存档 SHA-256，原分支恢复到 2027-08-28、Portal、`full_auto`，赛前自动存档关闭。原档备份为 `Downloads/fm27-v2113/FM27-AUTO-before-v2113-20261203-231715.fm`。
- 远程 MCP 实测在启动阶段和存档内取得 1920×1200 PNG，逐块校验 CRC。Orange Pi 使用 Hermes 的 10 MiB SSE 接收上限和媒体渲染路径，从 141 接收 1,757,667 字节的真实截图并写入调用端缓存。缓存、MCP 图片块和游戏机归档的 SHA-256 均为 `caa47c36ea40cc13443d0cc782c9fed4f60bf221f868471fd8abbb4103175742`。裸 MCP Python SDK 的默认 1 MiB 上限会拒绝该尺寸的 SSE 响应，当前 Hermes 版本的内置传输已扩大该上限。

## 2026-12-03 v2.1.12 部署 Bug #23、#24 和 #25

- Bug #24 工单 `4d76e02f74`。赛前选人提交后直接回读目标槽位的球员 ID，已是目标球员时避免重复提交。处理超过八秒时返回 `Processing` 和原提案 ID，可用 `get_proposal_status` 继续核对。
- Bug #25 工单 `ea464b0acb`。临场换人读取玩家球队的比赛战术数据，分别返回剩余人数名额、停表机会和 FM27 原生能否提交换人。原生人数读数和停表机会均归零时，用实时阵容中已确认登场的替补核算剩余人数名额。
- Release 构建和 87 项离线测试通过。`Shawn` 在 SSH 恢复后由 v2.1.10 升至 v2.1.12，包含 Bug #23 到 #25。Windows 完整包 SHA-256 为 `c26b35deaa7a1c5c2a772d8b749dfdbfbe04847a7f1227d822e419813707181e`，已逐项校验 18 个安装文件。
- 通过 Steam 重启后，MCP 回报 `2.1.12.0` 和 87 个工具。正式档回到 2027-08-06、奥尔良体育联盟、`Portal`，恢复 `full_auto` 和关闭赛前自动存档。正式档 SHA-256 未变。重启前另存 `FM27-Deployment-v2112-Checkpoint.fm`。职位中心实机回读 `isPageOpen=true` 后切回 Portal。Bug #24 和 #25 原场景实机复验仍待完成。
- Orange Pi 的 Hermes `fm27-mcp-use` 技能更新后已确认启用并核对散列，备份位于 `fm27/backups/fm27-v2112.pp2LW2/`。共享网关继续运行。

## 2026-12-03 v2.1.11 修复 Bug #23 赛后职位中心导航

- 工单 `084254a168`。141 在 2027-08-06 的赛后新闻页没有生涯导航。用现有 MCP 执行 `navigate_to_screen(portal)` 后打开职位中心，实机回读 `isPageOpen=true`，空结果和已打开页面同时可确认。该实机核对只切页，未推进或保存正式生涯。
- `navigate_to_screen(job_centre)` 和 `get_job_centre` 共用回退路径。直接导航未获回读时先回经理中心，接着打开生涯职位页。导航成功以游戏控件回读为准，失败提示明确说明职位列表未核对，并列出游戏可见导航项。空职位页的禁用按钮可用于识别页面。
- Release 构建及 82/82 离线测试通过。v2.1.11 Windows 包 SHA-256 `b639d1f4a208c1d9ba70ca7ff76c31d3d56b4b2b2bfd92d4d789998cec194521`。Hermes `fm27` 的技能已部署同样的经理中心回退指引，旧技能备份位于 `fm27/backups/fm27-bug23.V2b1sD/`。
- v2.1.11 打包时 141 的 SSH 管理入口超时。修复随后随 v2.1.12 一并部署，实机回读见上一节。

## 2026-12-03 v2.1.10 修复 Bug #22 赛后推进及多笔报价邮件

- 141 工单 `27bf30b7fa`，奥尔良体育联盟 2027-07-17 索肖友谊赛后停在 `Messages`，顶部实际显示「消息」，两封未读在原故障现场无法打开。推进失效时新逻辑按同存档、同日期和无必答阻塞校验后重建 Portal，再走常规 Continue。
- QA 从 07-17 读档后推进至 07-18，`228361` 从可选事项变为「评估转会报价」的必答项。FM27 顶部原生入口会打开埃施的报价汇总邮件，其内有两家俱乐部。收件箱工具优先使用这个入口，转会工具标记 `inboxMessageId`，并拒绝将数字邮件 ID 作为单笔报价来点击。
- Release 构建 0 警告、0 错误，82/82 离线测试通过；141 的最终 v2.1.10 完整包 SHA-256 为 `e78f122ce40c5d88c674850a99c1bffd0f2928dc7142e4dcfda06ccfb57a67e9`，18 项安装文件校验通过。Hermes `fm27` 的技能已更新，备份在 `fm27/backups/fm27-bug22.VDMZCO/`。
- 最终包用独立 `FM27-Bug22-QA.fm` 跨过 07-17，确认 07-18 报价为必答且给出 `inboxMessageId=228361`，单笔拒绝提案被拒且 `submittedToGame=false`。在 QA 通过邮件选择「拒绝剩余所有报价」后，分组归零，再推进至 07-19。额外从 07-19 的 `Messages` 正常推进，目标 07-20 时 FM27 一次结算到 07-21；此时无阻塞。冷读档没有带回原现场的 Portal 停滞，重建分支未能在相同运行态复验。
- Steam 重启后已恢复正式档到 07-17、`CanContinue`、`full_auto`，赛前自动存档沿用关闭。正式档哈希与接手时相同，报价处理写入仅发生在 QA 副本。Hermes 的 `BUGS.md` 已更新。

## 2026-12-03 v2.1.9 修复 Bug #18 赛后消息推进阻塞

- 工单 `f9aadc2044`。141 在 2027-07-10 的友谊赛赛程界面停在 `Messages`，全标已读和收件箱导航误报成功，转发新闻 `228001` 无法读回。承接 Antigravity 任务 `7e12c6a2-31d1-44cc-9dda-2c47554a65f5` 留下的工作树和 141 候选部署。
- 沿用原生按钮事件及 Portal 面板恢复逻辑，收件箱进入后检查消息控件。转发新闻以原生选择及正文回读校验，限定额外新闻事件所属的消息面板。推进恢复使用常规 Continue，实际未读数清零后才把全标已读判为成功。
- WSL Release 构建 0 警告、0 错误，82/82 离线测试通过。141 最终 v2.1.9 包校验 18 个安装文件，完整包 SHA-256 为 `ea20422d2216630bfe4ef3896f4fe6d812ebb5f1e4ad21abbb98b5e96da0d37b`。
- 141 独立 `FM27-Bug18-QA.fm` 从 2027-07-10 读档，验证切入 Inbox、读回 `228001` 正文和集锦选项、推进到 2027-07-11、游戏未读数从 4 降到 0。冷读档从 Portal 开始，验收未复现报告截图中赛程面板叠在 Portal 上的布局。正式存档文件散列与接手时相同。
- 通过 Steam 重启后重新载入正式生涯，确认原分支为 2027-07-10、`CanContinue`、`full_auto`，赛前自动存档沿用关闭。Hermes 的 `BUGS.md` 已记录 QA 结果。

## 2026-12-03 v2.1.8 修复 Bug #17「需回应」但任务为零

- 141 工单 `758a891ca1` 在奥尔良体育联盟 2027-07-04 复现。FM27 使用 `NeedAction / grouping=1` 拦截推进，但收件箱摘要未把消息列为必答。原生按钮实际打开「迪亚哈比迫切希望探讨未来」，稳定邮件 ID 为 `220860`。
- `NativeResponseRequired` 让多日推进停在该状态，并提示用 `advance_game(mode=step)`。单步只触发一次启用的原生按钮，核对游戏状态及当前邮件正文、稳定 ID 和可用动作。调用方使用原有的收件箱读取与回应工具处理消息。
- WSL Release 构建 0 警告、0 错误，82/82 离线测试通过。141 的 v2.1.8 安装核对 18 个清单文件，完整包 SHA-256 为 `59b7220f056910b5d4c1c630cf12a684e62405dcfc6fb149f13578457d9780f5`。
- 实机用独立副本 `FM27-Bug17-Final-QA.fm` 验证多日推进停止、单步回传 `220860`、邮件回读及「谢绝」后可继续，并成功推进到 2027-07-05。正式存档 SHA-256 与部署前一致。
- Orange Pi 的 Hermes `fm27` profile 已更新 MCP 技能指引，文件散列为 `5d6969d32d01ad0e4a091f98d92578b9cda529d8d76941c3ede046a674082bf5`。原文件备份在 `fm27/backups/fm27-bug17.DAFRWD/`。

## 2026-12-03 修正 Hermes 连续第二次换会话

- 正式生涯从游戏内 2027-05-28 自动续接到 2027-06-04，之后交接文件已写入但下一段未提交。旧钩子用压缩链根 ID 查找本地聊天的队列负责人。第一次重置后，物理记录和保持不变的本地聊天 ID 已经分开，导致下次交接提前返回。
- 本地聊天现在按稳定 ID 查队列，并用 Hermes 的绑定回执核对当前物理记录及沿革。轮换前后的排队检查均使用本地聊天 ID。已在网关内用隔离会话和模拟模型验证同一个本地聊天连续两次完成轮换，两次新记录均只带各自的交接输入。
- Orange Pi 已部署修正钩子并在所有 profile 空闲时重启共享网关。已从游戏 MCP 回读 2027-06-04、奥尔良体育联盟、同一分支和 `full_auto`。通过 Hermes 网关在原聊天提交了那份交接，回执确认已开始执行。旧交接文件留在 `fm27/backups/fm27-recovered-checkpoints/`，旧钩子备份位于 `fm27/backups/fm27-local-owner.yt6NuE/`。

## 2026-12-03 v2.1.7 GitHub 发行

- Windows 完整包更新到 v2.1.7，并新增独立的 Hermes ZIP，包含会话轮换钩子、主动汇报规则、三套技能与安装说明。两份归档共用 `SHA256SUMS.txt`。
- WSL Release 构建 0 警告、0 错误，82/82 离线测试通过。此次只发布 GitHub。已运行的 Hermes 配置沿用下文的部署与验收记录。

## 2026-12-03 Hermes fm27 推进期间主动汇报

- 在 `fm27` 的 [SOUL 追加规则](integrations/hermes/fm27-career-rotation/SOUL-addendum.md) 指定开场、半场或关键决策、赛后和阻塞时的可见进度。长时间处理中约五分钟补一条有事实依据的简讯。沿用 Hermes 原聊天的中间回复通道。
- Orange Pi 已更新 SOUL 并校验与仓库一致。通过原生 `hermes -p fm27 sessions refresh-prompts` 请求已有会话从下一回合加载新规则，当前回合继续执行，共享网关未重启。SOUL 备份为 `backups/fm27-progress.zSQbjn/SOUL.md`。
- 用现有网关、隔离 CLI 会话与模拟模型验证了规则进入模型系统提示，以及调用生涯技能时中间回复在最终回复前出现在聊天。验收没有调用 FM27 写入工具，正式比赛的汇报频率待后续实际回合观察。

## 2026-12-03 Hermes fm27 生涯会话自动轮换

- [网关钩子](integrations/hermes/fm27-career-rotation/handler.py) 仅部署到 Orange Pi 的 `fm27` profile。普通比赛以赛后退出比赛画面、复盘和状态落盘为交接点，无比赛时每段最多七个游戏日。已有玩家目标未完成时，从新会话回读同一存档并接续。目标完成时新会话保持空闲。
- 使用 Hermes v0.23.4（`8fc03744`）的回合结算回调和原生会话轮换。交接快照必须与项目的 `STATE.json` 分支、日期一致。失败、已中断、待确认、结果未知或已有下一条玩家输入时停止自动接续。Hermes 升级后复核私有网关接口。
- 在真实共享网关内用独立 CLI 会话、假模型和临时项目验收。连续目标首次结算后切换到新 transcript，仅产生一条成功的续接 admission。模型收到交接目标且没有旧回合消息。目标完成用例创建空 transcript，未提交续接。针对中断、失败、排队、结果未知和变更后的路由执行了守卫验证。正式 FM27 存档未用于本次试跑。
- 部署文件位于 `/opt/data/profiles/fm27/hooks/fm27-career-rotation/`，同 profile 的 `SOUL.md` 应用 [会话交接规则](integrations/hermes/fm27-career-rotation/SOUL-addendum.md)，运行收件目录是 `fm27-rotation/`。SOUL 备份位于 `backups/fm27-career-rotation.WWsKAE/SOUL.md`。确认各 profile 无已启动或排队的回合后重启共享网关（PID 831 → 2451），两个 FM27 验收回合由重启后的网关处理。回退时移出该钩子并还原备份中的 SOUL，再于空闲期重启共享网关。

## 2026-12-03 v2.1.6 将战术和生涯技能纳入完整安装

- 代码提交 `c25fc08` 基于 Bug #15 修复 `bf4549f` 及两项技能提交。2.1.5 成品缺少生涯项目技能，旧安装映射也未安装两个新技能。2.1.6 将两套技能和引用／脚本纳入安装、更新及卸载清单，同步版本与安装说明。
- Codex-Ubuntu Release 构建 0 警告、0 错误，82/82 离线测试通过。完整包 `dist/FM27AiAssistant-v2.1.6-win-x64-full.zip` SHA-256 `6a4f56d4269500feba5b055d4658f3b7b5e2c21c6438e12cdd2adfadce5145b8`，两台 Windows 均已通过官方脚本安装，并逐项与归档核对全部 18 个清单文件。
- 141 通过游戏退出确认后从 Steam 重启（游戏 PID 12564、MCP PID 11428），Orange Pi 读到 MCP 2.1.6.0 与 87 项工具。恢复 `FM27-AUTO-2026-07-15.fm` 到奥尔良体育联盟 `2027-05-21 / CanContinue`，原存档 SHA-256 保持一致，并恢复重启前的 `full_auto`、赛前 checkpoint 开启。
- 重启了实际承载两个 FM27 profile 的 Hermes 共享网关（PID 210 → 831）。启动日志确认 profile 已恢复。以各 profile 验证两套新增技能可加载，重新锁定外部维护技能为 root:root、文件 0644 和目录 0755；保留 Hermes 自维护笔记所有权。按 `fm27` 的真实配置发现 87 项 MCP 工具。
- 220 安装验收已通过。Steam 记录本地启动的云存档同步提示，后续 URI 启动弹出远程串流，Windows 桌面输入拒绝访问。等待玩家在 220 的 Steam 选择本机运行并处理云提示，再验收 `fm27-local` 的 MCP。现有防火墙有匹配 MCP 程序的 Public 入站允许规则，普通用户安装本次未更新官方规则。

## 2026-12-03 v2.1.5 修复 Bug #15 收件箱下拉动作支持、休赛期 `NeedAction/grp=0` 假阻塞与长推进时间预算保护

- **实机根因（141 工单 `b0b97a9e8c` 及休赛期推进复盘）**：
  1. **Bug #15（`2027-05-23` 赛季末「季前集训时间待定」`messageId=180792`）**：收件箱内「确认季前周期」等带多选选项的回复控件在 FM27 中是带 `SpeakToActionEventContext` 的 `SIDropdown`（`GenericDropdown`，4 个季前日期选项），而非 `SIButton`；`NativeInboxAndTalk` 原只扫描 `SIButton` 且 `GameActionExecutor.ExtractChoiceText` 对下拉动态属性字段覆盖不足，导致 `get_inbox_message` 返回 `actions: []`、`respond_inbox_message` 失败并永久拦截 `advance_game`。
  2. **休赛期 `2027-05-30` `NeedAction` 假阻塞**：`continueState == "NeedAction"` 且 `mustRespondGrouping == "0"`、`mustRespondCount == 0`（顶部按钮实际为「继续」）时，`NativeGameFlow.ReadGameFlowStateOnMainThread` 已将 `canContinue` 设为 `true`，却仍同时生成 `MustRespondMessage (0)` blocker 导致 `advance_game` 拒绝执行。
  3. **长跨赛季推进超时**：`2027-05-28` → `2027-06-16` 跨赛季结算单次 `advance_game(until_match)` 连续多次继续累计超过 `115s/120s` 管道上限（及 Hermes `60s` 工具硬超时），触发 `The FM27 interface did not respond`。
- **代码改动（版本 `2.1.2` → `2.1.5`，经 `2.1.3`/`2.1.4` 递增验证）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号升至 `2.1.5`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeInboxAndTalk.cs`、`NativeGameFlow.cs`、`GameActionExecutor.cs`、`NativeScreenshotAndDiagnostics.cs`：
    - 抽离 `DescribeEventList` / `DescribeDropdownEvents` 与 `internal IsDropdownChoiceDisabled`；增强 `ExtractChoiceText`（支持 `ActionTitle`、`PanelTitle`、`Label`、`Description` 及动态字段回退）。
    - `TrySelectAndReadInboxMessageOnMainThread` 与 `TryInvokeInboxActionOnMainThread` 同时支持 `SIDropdown`（`SpeakToAction`）展开为 `"<菜单>: <选项>"` `InboxActionOption` 列表及精确/子串匹配选择（禁止裸传下拉菜单名盲猜首项，失败时列出 `Available actions`）；`ExecuteRespondInboxMessageAsync` 补充已答/消失邮件状态检查；`ReadInboxMessageAsync` 对必答且暂未绑出动作的邮件多轮短等待。
    - `NativeScreenshotAndDiagnostics` 在 `visibleDropdowns` 中补充控件文本、事件与首选项样例以便排障。
  - `src/Fm27AiAssistant.Core/Models/AutonomousModels.cs`、`NativeGameFlow.cs`：新增 `GameFlowRules.IsInboxMessageBlocker` 区分真正阻塞与 `NeedAction + mustRespondGroup="0" + mustRespondCount=0`；`ExecuteAdvanceGameAsync` 增加 `40s` 总时间预算并将 `WaitForContinueSettleAsync` 单步等待上限收紧至 `45s`，在跨赛季长处理时平滑返回阶段状态或提示续调；若连续 `Continue` + 恢复均无任何状态变化则提前退出避免空转。
  - `src/Fm27AiAssistant.Core/Agent/AgentToolRegistry.cs`、`skills/fm27-mcp-use/SKILL.md`：更新 `get_inbox_message` / `respond_inbox_message` 说明与技能指引，明确下拉选择型邮件用法。
  - `tests/Fm27AiAssistant.Core.Tests/V200AutonomousAcceptanceTests.cs`：补充「季前集训时间待定」下拉动作流及 `GameFlowRules.IsInboxMessageBlocker` 单元测试。
- **构建、测试与发行包**：
  - `NuGetAudit=false bash scripts/package-release.sh` 通过：Release 构建 0 警告、0 错误，离线测试 **82/82 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.1.5-win-x64-full.zip`（SHA-256 `802ca8c9004ac2c1cd54f87aa90b6fc57b7554dee50b58958ffa7b7eda97ed48`）。
  - 核心二进制与技能 SHA-256：`Fm27AiAssistant.Plugin.dll` `a33fe7c3b6a4044f58ec34d00d5d91ce5eb397e16b76470f770a5f06e86d3aae`、`Fm27AiAssistant.Core.dll` `4c91977a65b6daae948392bbd43acf16ef8a6a0c00c30ab37d70b6ae3189b80c`、`Fm27AiAssistant.Bootstrap.dll` `2ed89b04c347016b07a05522dd51158d26c5b85641a496e1afd59e42ea474e97`、`Fm27AiAssistant.Mcp.exe` `cf3d32efadc63936320e916b4ad777970db6c8eda2a970965b975344a7e5f9fb`、`skills/fm27-mcp-use/SKILL.md` `9f9da1079596d6d9a9a30102786fa8a7e6982e29e3ea0e2a1e77c72da3a695b3`。
- **部署与 141 实机验收（不保存覆盖原存档）**：
  - **141 实机全流程复验（独立测试档 `FM27-QA-V215.fm`，从 `2027-05-21` 一路推进至下一场季前赛赛前 `2027-07-10` vs 敦刻尔克海岸体育联盟）**：
    - `2027-05-23`：「季前集训时间待定」`get_inbox_message` 返回全部 4 个选项（如 `确认季前周期: 2027-6-21(季前阶段持续6周)`），裸传 `"确认季前周期"` 按预期报错并提示可选动作，传完整 `actionId` 一次返回 `Applied` 并回读 `mustRespond=false`（「已回应 你已经确认了季前开始日期。」）；
    - `2027-05-30`：`NeedAction / mustRespondGrouping=0 / mustRespondCount=0` 不再误报阻塞，顺利推进；
    - `2027-06-03`：转会报价 blocker 正常由 `get_transfer_offers` + `propose_transfer_offer_response` 解阻；
    - `2027-06-11` / `2027-06-18` / `2027-06-30`：跨赛季长休赛期按 `40s` 预算平滑分段返回 `Applied`，零超时报错；
    - `2027-06-21` ~ `2027-07-09`：依次通过「确认行为准则」、「季前会议」（多轮 `PlayerChat`）、伤病处理、「赛季期望」及 3 次球员谈话，最终于 `2027-07-10` 稳定停在 `MatchDay / PreMatchLineup`（无新 bug）。
  - **部署与还原**：141（`C:\games\Steam\steamapps\common\Football Manager 27`，官方 `install.ps1`）已升级至 `2.1.5` 并核对四件二进制及 `SKILL.md` SHA-256 与 `version.txt=2.1.5` 一致；141 临时测试档与安装脚本已清理，FM27 已重新载入原存档 `FM27-AUTO-2026-07-15.fm`（奥尔良体育联盟、`2027-05-21`、`CanContinue`）；Orange Pi `server-hermes` 两个 profile（`fm27`、`fm27-local`）的只读 `fm27-mcp-use/SKILL.md` 已同步为 `9f9da107...`、`BUGS.md` 工单 #15 已标为已修复，容器已重启。

## 2026-12-03 Hermes 单存档项目规范与新档初始化

- 审查 `/opt/data/workspace/fm` 后新增 [fm27-career-project](skills/fm27-career-project/SKILL.md)。旧项目的日期、待办和阻塞分散在 STATE、BRAIN 与 PROGRESS，且 STATE 的分支 key 落后于 BRAIN 的后续记录。新规范把状态快照、教练判断、历史进度和逐场赛报分开写入，显式记录已确认的分支沿革。
- [项目规则](skills/fm27-career-project/references/project-layout.md) 定义 5 个基础文件、按需的 BUGS／IGE／STORY 和按分支去重的 `reports/matches/`。初始化脚本只按已载入状态补建缺失文件，已有内容不覆盖；分支不匹配或目录身份不明时退出。战术复盘在绑定项目时优先写项目目录。
- Orange Pi 两个 FM27 profile 安装了只读技能，各自 `SOUL.md` 追加开局／恢复时的技能入口。旧项目补 `AGENTS.md` 作为入口，未迁移其历史或刷新旧快照。两 profile 的原提示及战术复盘引用备份在各自 `backups/fm27-career-project-20261203/`。
- Skill 格式校验、Hermes profile 实际加载入口与脚本、隔离项目的创建／重复创建复用／切换、可选文件、旧状态保留和跨档拒绝均通过。验收使用模拟读回与隔离项目数据库，没有占用正式新档或运行比赛。

## 2026-12-03 Hermes 战术执教、笔记维护与赛后复盘

- 新增 [fm27-tactical-coaching](skills/fm27-tactical-coaching/SKILL.md)，把 MCPFM 社区的阵容适配、对手分析与赛果验证思路接到本项目已暴露的 MCP 工具。包括赛前预案、临场事件决策、调整回读，以及按存档和比赛去重的复盘。
- 通过 [笔记维护规则](skills/fm27-tactical-coaching/references/play-notes-rules.md) 约定玩家偏好、已验证操作、单场观察、待验证假设及已替代条目的写法。保留原笔记的属主和可写权限，针对性更正 Bug #12 半场验证状态、事件监听参数，以及提速个案的适用范围。
- Orange Pi 的 `fm27` 和 `fm27-local` 均已安装该只读技能及两份引用，并在各自 `fm27-play-notes` 接入维护规则。`fm27` 原有同名 MCP 技能备份造成加载冲突，完整移到该 profile 的 `backups/fm27-tactical-coaching-20261203T030920Z/`，主技能内容未修改。原笔记备份也在各自 profile 的同名备份目录。
- Skill 格式校验和两个 profile 以 Hermes 用户加载入口与两份引用通过。141 的 MCP 2.1.5.0 只读验收取得当前 QA 分支最近赛报（奥尔良 0–1 奎维利，xG 0.26–0.34），示范复盘放在 `fm27/workspace/fm27-reviews/fm27-qa-v215-fm-279325c9b1dc/`。220 当时的 5728 连接超时。未推进比赛或写入游戏存档，战绩效果待后续场次检验。

## 2026-12-03 v2.1.2 修复 Bug #14 新俱乐部定位球向导阻断、`propose_setup_wizard` 入口与邮件串读/误报 `Applied`

- **实机根因（141 工单 `80186a93db`）**：
  1. 新接手俱乐部（「奥尔良体育联盟」`2027-03-01`）尚未初始化定位球时，收件箱必答邮件「定位球说明」（`messageId=132455`）中的「继续介绍」需要打开并走完定位球设置向导，但 `ExecuteRespondInboxMessageAsync` 原先仅触发按钮后等待 500ms 即返回 `Applied`，未观察真实状态是否变更，导致 `mustRespondCount` 仍为 `1`、`advance_game` 持续被拦截。
  2. `NativeInboxAndTalk.TrySelectAndReadInboxMessageOnMainThread` 原在未命中 `matchedPrefix` 或正文未切换完成时仍返回旧正文；`ReadInboxMessageAsync` 首次切页打开收件箱时只轮询一次即放弃。
  3. 定位球页在未初始化状态下仅显示原生创建向导按钮（`EventFmxSetPieceCreatorStart` / `NextStep`），尚未生成常规套路下拉框（`FindSetPieceKindDropdown`），导致 `navigate_to_screen("set_pieces")`、`get_set_pieces`、`NativeGameFlow` 和 `propose_setup_wizard(target="set_pieces")` 均将页面判为未加载或无需初始化。
- **代码改动（版本 `2.1.1` → `2.1.2`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.1.2`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeInboxAndTalk.cs`：`ReadInboxMessageAsync` 支持最多两轮（含切入 `inbox`）并轮询等待正文与 `subject` 对齐，消除切换邮件串读；`ExecuteRespondInboxMessageAsync` 发送操作后持续轮询确认向导打开、弹窗/对话出现或邮件响应状态/动作变化，否则返回 `Unverified` 并提示调用 `propose_setup_wizard(target="set_pieces")`。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameActionExecutor.cs`、`NativeScreenNavigation.cs`、`NativeSetPieceReader.cs`、`NativeGameFlow.cs`、`src/Fm27AiAssistant.Core/Models/GameContextModels.cs`、`AgentToolExecutor.cs`：统一由 `IsSetPieceCreatorVisible()` 识别定位球创建向导；`navigate_to_screen("set_pieces")` 在无种类型过滤时将向导视为已就绪；`get_set_pieces` 返回 `needsSetup: true`；`NativeGameFlow` 对齐 `SetPieceWizard` blocker；`AgentToolExecutor.PrepareSetupPageAsync` 在调用 `propose_setup_wizard(target="set_pieces")` 时若尚未在向导页则自动打开定位球页并重抓快照；`ExecuteInitializeSetPiecesAsync` 走完 6 步后重新打开定位球页绑定套路并完成关联引导邮件，最后回读确认套路非空才返回 `Applied`。
  - `skills/fm27-mcp-use/SKILL.md`：补充新俱乐部定位球初始化时直接调用 `propose_setup_wizard(target="set_pieces")` 的说明。
  - `tests/Fm27AiAssistant.Core.Tests/V100AcceptanceTests.cs`：新增 `SetPieceInductionFromInboxStagesAfterOpeningCreator` 回归测试。
- **构建、测试与发行包**：
  - `NuGetAudit=false bash scripts/package-release.sh` 通过：Release 构建 0 警告、0 错误，离线测试 **82/82 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.1.2-win-x64-full.zip`（SHA-256 `b3dcbeb3158cc9d5091110b1575997362adeba130f1e75bcc6b0ed9de3d7d299`）。
  - 核心二进制与技能 SHA-256：`Fm27AiAssistant.Plugin.dll` `3c61d55e30978f42ccfa52f9c8b464006cd961a27dd20f3c64b3611d862ab7c2`、`Fm27AiAssistant.Core.dll` `87ae1b11be8192bca09ab7baf4b1223be9368d3ecdea705275b55c45bb9d6838`、`Fm27AiAssistant.Bootstrap.dll` `e2472c5600f056618885850ee183494ed1b538181adda1ed2d6b13bb6056bc98`、`Fm27AiAssistant.Mcp.exe` `78134cb79128fd0df85612efca95ab74a950460cf65d400fbf6dc553af3fa889`、`skills/fm27-mcp-use/SKILL.md` `c3a649074f06c24638c4d508f7e42b82dc8039a823390e4218182129b7cf1d7a`。
- **部署与 141 实机验收（不保存覆盖原存档）**：
  - **141 实机复验（独立测试档 `FM27-QA-Bug14-Orleans.fm`，`2027-03-01` 奥尔良体育联盟）**：
    - 连续切换读取 `132455` → `132454` → `132455` 均返回与 `subject` 匹配的准确正文，无串读；
    - 从收件箱直接调用 `propose_setup_wizard(target="set_pieces")` 自动打开定位球页并生成 `InitializeSetPieces` 提案；`navigate_to_screen("set_pieces")`、`get_set_pieces`（`needsSetup=true`）与 `get_game_flow_state`（`SetPieceWizard` blocker）全部状态一致；
    - `confirm_proposal` 执行 6 步向导后回读 7 个定位球职责位、`Applied` 确认；切回 `inbox` 核对 `132455` 已转为 `mustRespond=false`（「引导完成」），`mustRespondCount` 清零为 `0`，`advance_game(mode="step")` 顺利推进。
  - **部署与还原**：141（`C:\games\Steam\steamapps\common\Football Manager 27`，官方 `install.ps1`）与本机（`D:\SteamLibrary\steamapps\common\Football Manager 27`）均已升级至 `2.1.2` 并核对四件二进制及 `SKILL.md` SHA-256 与 `version.txt=2.1.2` 一致；141 临时测试档与下载包已清理，FM27 已重新载入原存档 `FM27-AUTO-2026-07-15.fm`（奥尔良体育联盟、`2027-02-28`、`CanContinue`）；Orange Pi `server-hermes` 两个 profile（`fm27`、`fm27-local`）的只读 `fm27-mcp-use/SKILL.md` 已同步为 `c3a64907...` 并重启容器。

## 2026-12-03 v2.1.1 优化 `wait_for_match_event` 阶段暂停秒返 `stage_break` 与 25s/45s 超时保护

- **实机根因（Hermes 调用 `wait_for_match_event` 超时复盘）**：
  1. 在 `HalfTime` / `KickOff` / `FullTime` 等阶段暂停态或存在弹窗/更衣室谈话/强制战术面板时，`wait_for_match_event` 原先仍阻塞等待至超时，撞上 Hermes `60.0s` 硬超时并占住单连接管道导致后续 4 秒断连熔断。
  2. Hermes 传 `timeout_seconds=40` 且漏传 `since_seq`、手动移除 `yellow_card`/`fatigue` 且未设 `minute_interval` 时，跳过思考期内刚发生的事件并干等到超时。
- **代码改动（版本 `2.1.0` → `2.1.1`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.1.1`。
  - `src/Fm27AiAssistant.Plugin/Runtime/LiveMatchEventWatcher.cs`：`ResumeFirst` 后新增快速状态检查，遇到打开的模态弹窗、活跃比赛谈话（如 `TeamTalk`）、强制战术面板或 `KickOff`/`HalfTime`/`FullTime` 暂停态时立即返回 `triggered=true, reason="stage_break"` 与明确操作指引，不再傻等超时。
  - `src/Fm27AiAssistant.Core/Models/MatchEventWatchModels.cs`、`GamePipeGateway.cs`、`FmMcpTool.cs`、`GameToolSession.cs`：`timeout_seconds` 默认值由 `45` 下调为 `25`、上限由 `90` 收紧为 `45`（安全低于 Hermes 60s 硬超时）。
  - `skills/fm27-mcp-use/SKILL.md`：补充 `wait_for_match_event` 最佳实践（保持默认 `watch_events` + `minute_interval: 15`、始终透传 `cursorSeq` 给 `since_seq`、`timeout_seconds` 保持默认 `25`、遇 `stage_break` 先处理阶段动作）。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.1.1-win-x64-full.zip`（SHA-256 `fe1f177190d583f540488088b2cd138ef306ac00511bb3c1a79efbf9febac72a`）。
  - 核心二进制与技能 SHA-256：`Fm27AiAssistant.Plugin.dll` `a7d204344d7bdb2cb81c766979915292e0f98476d465f5cfa3f441fe5b66410c`、`Fm27AiAssistant.Core.dll` `6a2841617e55c72281e6e1582d7f7ae50d493d7e9840ff7b829b7dd1ce8e73af`、`Fm27AiAssistant.Bootstrap.dll` `47c1211782d245d259dd8dc411ceb04ba9eeb43cdff9cebdde29d342cb32bc55`、`Fm27AiAssistant.Mcp.exe` `11d32c3921e1075232ebaab2bcb3154b31365e0a58c73ed6eded1dbe24a6cf40`、`skills/fm27-mcp-use/SKILL.md` `3a10acbd6508919f35eb7b285864197271bd6f25fcdd1982600d24f778c733ae`。
- **部署状态**：
  - 本机（`D:\SteamLibrary\steamapps\common\Football Manager 27`）已升级至 `2.1.1` 并核对四件二进制 SHA-256 一致；
  - Orange Pi `server-hermes` 两个 profile（`fm27`、`fm27-local`）的只读 `fm27-mcp-use/SKILL.md` 已同步为 `3a10acbd...`；
  - 141（`C:\games\Steam\steamapps\common\Football Manager 27`，官方 `install.ps1`）已升级至 `2.1.1` 并核对四件二进制 SHA-256 与 `version.txt=2.1.1` 一致，FM27 已重启就绪（`2.1.1.0`，87 工具）并载入最新存档 `FM27-AUTO-2026-07-15.fm`（克鲁足球俱乐部、`2027-01-13`、`CanContinue`）；Orange Pi `server-hermes` 已重启以重建 MCP 会话。

## 2026-12-02 v2.1.0 新增比赛实时事件监控 MCP（`wait_for_match_event` / `get_match_events`）并修复 Bug #13 转会报价 blocker

- **需求与背景**：
  1. 比赛中（尤其 `commentary_only` + 高倍速 `18x`）AI 原先只能 `sleep` 轮询再查 `get_live_match_state`，导致丢球、红黄牌、伤病、体能下降或阶段切换后战术/换人严重滞后。
  2. **Bug #13（141 工单 `aa38b2d4cb`）**：`mustRespondGrouping=3`（「评估转会报价」、顶栏 `BookmarkButton[转会活动 1]`、消息栏「任务 (1)」）时，`get_transfer_offers` 调用 `navigate_to_screen("transfers")` 未点开转会活动书签且只扫 `TransferActivity*.Name` 绑定，恒返回 `offers: []`，导致 `advance_game` 被永久拦截。
- **代码改动（版本 `2.0.13` → `2.1.0`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.1.0`。
  - `src/Fm27AiAssistant.Core/Models/MatchEventWatchModels.cs`、`IGameGateway.cs`、`GamePipeProtocol.cs`、`GamePipeGateway.cs`、`GamePipeServer.cs`：
    - 新增 `MatchEventWatchKinds`、`LiveMatchEventRecord`、`WaitForMatchEventRequest`/`Result`、`MatchEventsQueryResult` 与管道操作 `WaitForMatchEvent`/`MatchEvents`。
    - 默认监听集合 `MatchEventWatchKinds.Default` 包含 `goal`、`red_card`、`yellow_card`、`injury`、`fatigue`、`half_time`、`full_time`、`phase_change`、`tactics_panel_opened`、`dialog_opened`、`match_paused`（**不含 `dugout_advice`**，需监听教练席建议时可显式传入 `watch_events`）。
  - `src/Fm27AiAssistant.Plugin/Runtime/LiveMatchEventWatcher.cs`、`MainThreadDispatcher.cs`、`Fm27GameGateway.cs`：
    - 在 Unity 主线程挂载 ~250ms 轻量事件监视器（O(1) 轻量比赛字段 + `MatchFrame.CommentaryEvents` 增量扫牌 + 1Hz 缓存 11 人槽位伤病/体能/牌双保险），支持单调 `since_seq` 游标、`until_minute`/`minute_interval` 检查点、`resume_first` 先恢复再等、以及 `auto_pause_on_event=true` 命中瞬间自动原生暂停并返回最新比赛快照。
  - `src/Fm27AiAssistant.Mcp/FmMcpTool.cs`、`GameToolSession.cs`：注册并路由 `wait_for_match_event` 与 `get_match_events`（MCP 工具总数 `85 → 87`）。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeClubAndTransfers.FullAuto.cs`、`NativeClubAndTransfers.cs`、`NativeGameFlow.cs`（Bug #13 修复）：
    - `QueryTransferOffersAutoNavAsync` 优先点击顶栏 `BookmarkButton[转会活动*]`，回退 `NavigateAsync("transfers")`；在 `mustRespondGrouping=3` 仍为空时切换消息「任务」页签或触发一次 `continue-button` 跳转待评估报价页。
    - `ReadTransferOffersEnhancedOnMainThread` 新增可见 UI 转会报价卡片/按钮扫描（`EventFmxTransferCentreResponse*` 与中英文报价按钮），并扩展收件箱任务关键词覆盖租借/续租类报价。
    - `ExecuteRespondTransferOfferAsync` 支持当前页直接点击、书签/跳转回退、按钮文本回退及确认弹窗自动确认。
  - `skills/fm27-mcp-use/SKILL.md`：更新比赛日流程指引，推荐使用 `wait_for_match_event` + `get_match_events` 替代 `sleep` 轮询。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**（含 `wait_for_match_event` 默认事件过滤、瞬间唤醒+自动暂停、`get_match_events` 游标流水端到端测试，工具数校验 `87`）。
  - 发行包：`dist/FM27AiAssistant-v2.1.0-win-x64-full.zip`（SHA-256 `ffdf5c127ad0a5e9e39e926f8e2dc200b1bf0f9280e6b796b6d852c3dc00b2bb`）。
  - 核心二进制与技能 SHA-256：`Fm27AiAssistant.Plugin.dll` `4e5ac1a5a175be7e463b56d29a093b86a9ec2e608ae9735e2895f89b6f981331`、`Fm27AiAssistant.Core.dll` `fefb905d8c9dac613c1865ad63ca2c393b796981b98b799d849b95a6dcce1d39`、`Fm27AiAssistant.Bootstrap.dll` `93be5c91cac2a0536101d8ed4768f0d6bde6fc7a22d64b65760064eda393b66b`、`Fm27AiAssistant.Mcp.exe` `dedcd3d70c3d19249b887f2e1fd3473231e5ef3c8f48ea9755ba4fc0c1f582ed`、`skills/fm27-mcp-use/SKILL.md` `dd05582a6d86bd5371e60ac42bfe7042e8975949a17ca3605df0f9653030aa90`。
- **部署与 141 实机验收（不保存覆盖原存档）**：
  - **部署**：141（`C:\games\Steam\steamapps\common\Football Manager 27`，官方 `install.ps1`）与本机（`D:\SteamLibrary\steamapps\common\Football Manager 27`）均已升级至 `2.1.0` 且四件核心二进制 SHA-256 全部一致；Orange Pi 上 `server-hermes` 两个 profile（`fm27`、`fm27-local`）的只读 `fm27-mcp-use/SKILL.md` 已同步为 `dd05582a...`（`root:root` `0644`），未触碰 `fm27-play-notes`，容器已重启；Hermes `BUGS.md` 工单 #13 已标记为已修复。
  - **141 实机复验（`2.1.0.0`，87 工具）**：
    - **Bug #13 闭环**：在 `2026-12-30`、`mustRespondGrouping=3`（「评估转会报价」）状态下，调用 `get_transfer_offers` 精准读出待处理报价 `offerId=83669`（`谢尔本€4.05万求购哈钦森`），调用 `propose_transfer_offer_response(reject)` 一次返回 `Applied`，阻塞清零（`blockers=[]`），`advance_game(until_match)` 顺利推进至 `2027-01-01` vs 奥尔德姆比赛日。
    - **`wait_for_match_event` 与 `get_match_events`**：开球进入 `FirstHalf`（`commentary_only` 18x）后调用 `wait_for_match_event(since_seq=0, resume_first=true, auto_pause_on_event=true, until_minute=25)`：第 6 分钟出现 `seq=1` `dugout_advice` 按默认配置**未误唤醒**；同分钟出现 `seq=2` `yellow_card`（`保尔·马斯登黄牌警告了罗布松`）**瞬间唤醒**并触发 `pausedByTrigger=true`，2.5 秒后回读仍稳停在第 7 分钟（`paused=True`）；`get_match_events` 完整返回事件流水。实机中顺带发现并修复了自动暂停瞬间触发一条自生 `match_paused` 事件的边界细节（在 `TryAutoPauseNowAsync` 中先设 `_lastIsPaused=true` 与 1.5s 抑制窗口），已重编同步至 141 与本机。
    - 验收后未保存测试比赛，已干净重启 141 FM27 并重新载入原存档 `FM27-AUTO-2026-07-15.fm` 待命。

## 2026-12-02 v2.0.13 修复 bug #12 比赛中（含半场暂停）修改球队/球员战术指令被拒

- **实机根因（141 工单 `0785ede168`）**：
  - `src/Fm27AiAssistant.Core/Agent/AgentToolProposals.cs` 中 `Single(...)` 对 `ApplyPreMatchTeamInstruction` / `ApplyPlayerInstruction` 未设置 `RequiresDuringMatch`、`ExpectedMatchFingerprint` 与 `Category = "Match"`，且提案提交校验（第 505 行）在 `live.Match.IsDuringMatch` 时仅放行 `TogglePlayerTacticalTweak` 与 `MakeMatchSubstitution`，导致比赛中（含半场暂停）调用 `propose_tactic_change(set_team_instruction / set_player_instruction)` 一律报错 `The action is unavailable in the current match state.`。
- **代码改动（版本 `2.0.12` → `2.0.13`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.13`。
  - `src/Fm27AiAssistant.Core/Agent/AgentToolProposals.cs`：新增 `IsTacticalInstruction(AssistantActionKind)`（覆盖 `ApplyPreMatchTeamInstruction` 与 `ApplyPlayerInstruction`）；当 `live.Match.IsDuringMatch` 时自动设置 `RequiresDuringMatch = true`、`RequiresOutsideMatch = false`、`ExpectedMatchFingerprint = live.Match.StateFingerprint` 与 `Category = "Match"`，并在 `ValidateProposal` 中对比赛中战术指令放行。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.13-win-x64-full.zip`（SHA-256 `88c5643d0deb64fa90334df296349a3b5c190c38a100d08cd9f637fa34326158`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `e0ff73b0a1b1c6eaa46ddcb013784739fc542afad1b4ac9fcde06ec520a8c012`、`Fm27AiAssistant.Core.dll` `c8264252a40024cd2a2b62af29be1ceab1ada08a72d83adfdc10fff877d723f0`、`Fm27AiAssistant.Bootstrap.dll` `a3179876c5866d350a169e5834a02c7a995907dd22415dab16804098110807eb`、`Fm27AiAssistant.Mcp.exe` `c98016ab28cfca6a3ae9f298fb9c4db397def4d22116031603a0996ae5dea5fe`。
- **部署与 141 实机验收**：
  - 141（官方 `install.ps1`）已升级至 `2.0.13`；Hermes `BUGS.md` 工单 #12 已更新为已修复。
  - **141 实机复验**（独立测试档 `FM27-Bug12-QA.fm` 半场暂停 `HalfTime 45 True`）：
    - `propose_tactic_change(set_team_instruction, id=3, option=846284410)`（「进攻转换」：`立即反击` → `正常频度`）返回 `Applied` 并回读确认。
    - `propose_tactic_change(set_player_instruction, slot_index=1, id=3, option=22)`（「向前插上」：`标准` → `增加插上`）返回 `Applied` 并回读确认。
  - 验收后已清理 `FM27-Bug12-QA.fm`、通过计划任务重启 141 FM27 并重新载入原存档 `FM27-AUTO-2026-07-15.fm`（克鲁足球俱乐部、`2026-12-22`、`fm27-auto-2026-07-15-fm-789fa93b86b2`、`isDuringMatch=false`）。

## 2026-12-02 v2.0.12 修复 bug #11 冷启动读档时序

- 141 的 2.0.11 在 Steam 刚启动时已报告 MainMenu，但 activeScreen 为空。此时发出的命名读档请求未载入，等真正的主菜单出现后，相同文件名成功载入。Hermes 的工单 4c36282f33 当时仍标为 2.0.10 待修。
- load 和 continue_last 在冷启动时等待可见且可用的原生读档按钮，最多等待 95 秒，再发送一次读档事件。等待超时会返回未提交和可重试的提示。
- 141 / FM 27.1.1.2511875 / 助教 2.0.12 实机：从 Steam 冷启动，在 isLoaded=false、activeScreen 为空时仅调用一次 load(FM27-AUTO-2026-07-15.fm)，返回 Applied。随后独立回读克鲁足球俱乐部、2026-11-21、原分支 fm27-auto-2026-07-15-fm-789fa93b86b2，下一场格林斯比镇。此次未重复测试 continue_last。
- 完整包 SHA-256 为 f70d26ee5877c50c122ee5c641778f78c988a2ce06fc03967b25472c4c9b48be。

## 2026-12-02 v2.0.11 修复主菜单 `manage_save_game(load / continue_last)` 原生读档失败

- **实机根因（141 工单 `4c36282f33`）**：
  - `continue_last` 原查询缺少 `app.` 前缀的 `"LastSave"`，且在原 `LastSave` 指向已被清理的测试档时无回退，导致主菜单无「继续上次游戏」磁贴时恒返回失败。
  - `load(save_name)` 原通过扫描 `SIButton` 点击存档行并在同帧点击 `LoadSelectedGame`，当主菜单没有「继续上次游戏」磁贴时无法选中并载入目标存档。
- **代码改动（版本 `2.0.10` → `2.0.11`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.11`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeClubAndTransfers.cs`：新增 `WarmLastSaveBindingAsync`、`ResolveSaveStemOnDisk`、`ResolveMostRecentSaveStemOnDisk`、`ReadLastSaveFileName` 与 `TryBuildLoadRecordOnMainThread`；`load` 与 `continue_last` 统一以 `app.LastSave` 为模板（或按字段 ID 构造 `DynamicReference`）填充 `SelectedFileName`/`SelectedFolderName`/`SelectedFileType`/`SelectedSaveMethod`/`SelectedLoadScope` 并发送原生 `LoadSelectedGameEvent`；`load` 支持不区分大小写及自动剥离 `.fm` 后缀匹配磁盘真实存档；`continue_last` 在 `app.LastSave` 失效时自动回退至磁盘最近修改的 `.fm` 存档。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.11-win-x64-full.zip`（SHA-256 `ad85ba43452636b8d62e55fd0d5eff9c34f38f38aeb0fe70670fb249b2fdd68e`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `c5a765d139f9da6f635b462d2e052b9bf42b619bac99bdc8fbfb46265b48c1c0`、`Fm27AiAssistant.Core.dll` `4123e246c3a0e2808ce943331786c141110f2d541c81af61562d9aeff98da4ba`、`Fm27AiAssistant.Bootstrap.dll` `fcd5f8a62e13b2d758e9cc4e0abddc630d9b3f8b0071ad805c2bfcf4682b96d2`、`Fm27AiAssistant.Mcp.exe` `6e00aa8e1a795e3b3652e9e07a271292c1c576d64ff0a88ebf71bd4a1150b34e`。
- **部署与 141 实机复验**：
  - 141（官方 `install.ps1`）与本机（`D:\SteamLibrary\steamapps\common\Football Manager 27`）均已升级至 `2.0.11`，四件核心二进制 SHA-256 与 `version.txt=2.0.11` 校验一致，临时包与备份目录已清理；Orange Pi 上的 `server-hermes` 容器已重启。
  - **141 实机复验**：在 `LastSave` 已失效的主菜单状态下调用 `manage_save_game(operation="continue_last")`，自动回退至磁盘最近存档 `FM27-AUTO-2026-07-15` 并经 `TryBuildLoadRecordOnMainThread` + `LoadSelectedGameEvent` 一次载入成功（`status=Applied`, `isLoaded=true`, `clubName="克鲁足球俱乐部"`, `currentDate="2026-10-03"`）。当前 141 已停留在已载入的主存档待 Hermes 继续游玩。

## 2026-12-02 v2.0.10 修复战术/心态/首发/个人训练强度写入失败与「处理伤病」blocker 误判

- **实机根因（141 工单 `99f6049c3a` + `02c8a2b043`）**：
  1. `NativeTacticReader` 每次读写球队/球员战术指令时自增独立 `_generation` 且通过 `const.True`/`const.False` 复制布尔节点，导致写入节点与读回作用域不同步、`SelectedTeamInstructionOption`/`SelectedPlayerInstruction` 未先绑定即写入失败。
  2. `GameActionExecutor.Tactics.cs` 修改心态/战术风格仅依赖已展开的下拉框，且切页仍走旧 `TryOpenNavPageByGuid`；覆盖层打开时未能直接写入 `Human.Team.Tactic.{binding}` 原生绑定。
  3. `ApplyPreMatchLineupSlot` 用 `playerId`（UniqueId）而非 `PersonReference.Index` 匹配下拉项，且在无 UI 下拉列表时缺少原生 `EventFmxTeamSelectionPickPlayer` 直发路径。
  4. `ApplyIndividualTraining(part=intensity)` 原先仅扫描当前屏幕 `SIDropdown`；补加原生 `EventFmxPlayerTrainingIntensityLevelChanged` 后，`ReadIndividualIntensityChoice` 在 `PlayerTraining` 尚未绑定就绪时提前把 `IndividualTrainingIntensityList` 写入 `BoundPaths` 缓存并误用 `TryPullList`，导致始终无法匹配到 `0/1/2/-1` 强度行。
  5. `NativeGameFlow` 未区分 `MustRespondGrouping == "12"` 且 `ContinueState == "NeedAction"`、`mustRespondCount == 0` 的「处理伤病」节点，将其误判为 `MustRespondMessage (0)` 导致 `advance_game` 被拦截无法打开原生伤病处理决策。
- **代码改动（版本 `2.0.9` → `2.0.10`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.10`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeTacticReader.cs`、`GameActionExecutor.Tactics.cs`：统一复用 `GameStateReader.PullGen`、直接写入 `TypedValue.Create(bool)`、`TryGetOrBindValue` + `TrySetIntNode` 并在写前预热重试；心态/风格增加 `Human.Team.Tactic.{binding}` 原生选项直写主路径，切页改走 `NativeScreenNavigation.TryOpenPageGuidOnMainThread`。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameStateReader.cs`、`GameActionExecutor.cs`：新增 `VerifiedSquadPersonPath`；`ApplyPreMatchLineupSlot` 改用 `person.Index` 匹配并补齐 `EventFmxTeamSelectionPickPlayer` 原生事件回退；`ReadIndividualIntensityChoice` 改为等待 `PlayerTraining` 目标就绪后再绑定 `IndividualTrainingIntensityList`，通过 `TryGetValueList` 递归遍历顶层项与 `ChildList` 读取 `RowData`/`PropertyValue` 并以 `TypedValue.CreateCopyFrom` 发送 `EventFmxPlayerTrainingIntensityLevelChanged`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeGameFlow.cs`：新增 `InjuryDecision` blocker 分类（`mustRespondGroup == "12" && continueState == "NeedAction" && mustRespondCount == 0`，建议 `advance_game`），允许 `advance_game` 触发一次继续进入原生伤病决策并在其后停下。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.10-win-x64-full.zip`（SHA-256 `dda861ac6fbfff403e3fdb072381bc273b85cd3a3b3f6750739945e5cf94d695`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `49ea86f88196f17ade10a3c1fb05b000bbb3a2cc89634a7b8238a991d7c6f03e`、`Fm27AiAssistant.Core.dll` `a0536ba404ba5470d925763c7254134ec962f9701073c4a4d448956b3147c60a`、`Fm27AiAssistant.Bootstrap.dll` `6420e0b388ec946b86945ce379151198872f77ddc13c0b6e82f533afd47378ef`、`Fm27AiAssistant.Mcp.exe` `dea2c0a016beab6f44ea09791e47df5dc7118267220928883e1d4a067c3b7a6a`。
- **部署与 141 实机复验**：
  - 141（官方 `install.ps1`）与本机（`D:\SteamLibrary\steamapps\common\Football Manager 27`）均已升级至 `2.0.10`，四件核心二进制 SHA-256 与 `version.txt=2.0.10` 全部一致，临时包与备份目录已清理；Orange Pi 上的 `server-hermes` 容器已重启。
  - **141 实机复验**（独立测试档 `fm27-qa-2010-live` 上 `full_auto` 验收，验收后已删除测试档并干净重启 141 FM27 回到主菜单待命，原存档未改动）：
    - `propose_tactic_change(set_mentality, "平衡")`、`set_team_instruction(11, 2001753209)`、`set_player_instruction(slot=1, instruction=3, option=23)` 全部 `Applied` 并回读确认。
    - `propose_squad_or_training_action(ApplyPreMatchLineupSlot, slotIndex=5, target_player_id=28059561)` 返回 `Applied` 并回读确认。
    - `propose_squad_or_training_action(ApplyIndividualTraining, target_player_id=2000033224, intensityLevel=0 / 2 / -1)` 连续三档切换（「普通强度」→「一半强度」→「双倍强度」→ 恢复自动「普通强度」）全部 `Applied` 并回读确认。
    - `navigate_to_screen(player_training, player="汤姆·布斯")` 返回 `ok=true, navigated=true`。
  - **备注**：磁盘上原存档日期为 `2026-10-03`，工单 `02c8a2b043` 记录的「处理伤病」节点在 `2026-10-05`，待后续推进到伤病事件时顺带观察实机表现。

## 2026-12-02 Hermes 技能读写分离（只读 `fm27-mcp-use` + 可写 `fm27-play-notes`）

- **背景**：Hermes 在游玩期间会主动更新技能文件；若与外部发版共写 `skills/fm27-mcp-use/SKILL.md`，外部升级会覆盖 Hermes 积累的实战笔记。
- **改动**：
  - `skills/fm27-mcp-use/SKILL.md`：顶部增加只读维护边界说明，约定游玩实战经验、避坑笔记、玩家偏好与素材交接流程统一写入独立技能 `fm27-play-notes`（及其 `references/`），不再修改 `fm27-mcp-use`（SHA-256 `0725bc056daa24984cf82817c3db933a3b3ea5d7330e3264ee0a39301ac01071`）。
  - **Orange Pi（`server-hermes`，`fm27` 与 `fm27-local` 两个 profile）**：
    - 完整迁移 `fm27` 原先写入 `fm27-mcp-use/SKILL.md` 的实战笔记及 `references/{tactic-design.md,autonomous-career-play.md}` 至 `/opt/data/profiles/fm27/skills/fm27-play-notes/`（属主 `hermes:hermes`，可自由更新）。
    - 为 `fm27-local` 初始化 `/opt/data/profiles/fm27-local/skills/fm27-play-notes/SKILL.md`（属主 `hermes:hermes`）。
    - 两个 profile 的 `skills/fm27-mcp-use/` 均同步为新版官方 `SKILL.md` 并设为 `root:root`（目录 `0755`、文件 `0644`），网关进程（`hermes` 用户）可读不可写；后续外部分发只覆盖 `fm27-mcp-use`，不触碰 `fm27-play-notes`。
- **验证**：`hermes -p fm27 skills list` 与 `hermes -p fm27-local skills list` 均显示 `fm27-mcp-use` 与 `fm27-play-notes` 为 `local / enabled`；以 `hermes` 用户验证 `READ_OFFICIAL=OK`、`PROTECT_OFFICIAL=OK`、`WRITE_NOTES=OK`，且两处官方 `SKILL.md` SHA-256 与仓库一致。

## 2026-12-02 v2.0.9 修复阵容报名页读回、勾选、`auto_select` 补齐下限与确认弹窗

- **实机根因（141 工单 `7031b57411`）**：
  - `ReadSquadRegistrationOnMainThread` 从未填充 `Players` 与 `CompetitionName`，且 FM27 报名表使用虚拟化 `StreamedListView`/`StreamedTable`，未滚动无法采集全量球员行。
  - `TryRegistrationOpOnMainThread` 直接用数字 `playerIds` 去匹配仅显示球员姓名的 UI 文本、未滚动虚拟列表，且读取延迟更新的 `SICheckBox.value` 而非绑定真值 `box.m_valueKey`。
  - 英乙等联赛中 U21 与门将默认无需注册，`EventFmxAutoSelect`（委托助教自动选择）只选出 12 名超龄非门将球员，导致「报名人数下限 12/14 最少 (NOT MET)」使「确定」按钮保持禁用；原 `confirm` 亦未轮询等待并经 `NativeGameFlow.ExecuteRespondDialogAsync` 确认弹窗。
- **代码改动（版本 `2.0.8` → `2.0.9`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.9`。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameStateReader.cs`：新增 `ReadSquadListOnMainThread()`，供报名页快速建立 `PlayerId <-> Name` 双向映射。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeClubAndTransfers.cs`、`NativeClubAndTransfers.FullAuto.cs`：
    - `QuerySquadRegistrationAutoNavAsync` 改为 `ReadSquadRegistrationScrolledAsync`：确保报名表打开（支持点击 `RegistrationPageGuid` 磁贴回退），沿 `[0, 0.25, 0.5, 0.75, 1.0]` 滚动虚拟表并回滚至顶部，通过 `NativeUiTableHelper.LaidRows()`、`primary-text`、`StatusFlags` 与 `box.m_valueKey` 读取全量球员（含 `playerId`/`name`/`position`/`age`/`isRegistered`/`isEligible`/`statusTag`）及 `competitionName`。
    - `ExecuteManageSquadRegistrationAsync` 支持数字 `player_ids` 解析为球员姓名与直接传姓名，滚动定位并切换 `SICheckBox`；`auto_select` 在点击 `EventFmxAutoSelect` 后若仍未满足下限规则，自动补选所需数量的可报名未注册球员；`confirm` 点击 `button-primary*`（`TriggerDialog`）后轮询等待确认弹窗并通过 `NativeGameFlow.ExecuteRespondDialogAsync(primary)` 接受。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.9-win-x64-full.zip`（SHA-256 `204c2dffb6e8d21e652d07eb32c9b601b50ecba1bf1007aa34ec3b2d4686fc40`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `91482b2616980cc622c8cf74cb61c1141a907c82f58c92369880c603b7353db8`、`Fm27AiAssistant.Core.dll` `dae58190c7a7d255feb685afc4cb5e927b128a3111f916687e7bbc720a76ea09`、`Fm27AiAssistant.Bootstrap.dll` `21ad16a28fe6f54d04e52cdffa8a7ea95f8041c246f693e40bd01af7bb95d9b9`、`Fm27AiAssistant.Mcp.exe` `5883087fe9e9d75d1777fb03f55bc50f14b7b7c536b5b0b8c68238f1e8b4c821`。
- **部署与 141 实机复验**：
  - 141（官方 `install.ps1`）与本机均已升级至 `2.0.9`，四件核心二进制 SHA-256 与 `version.txt=2.0.9` 校验一致，临时包与备份目录已清理；Orange Pi 上的 `server-hermes` 容器已重启。
  - **141 实机复验**（未保存覆盖原存档，复验后已干净重启 FM27）：
    - `get_squad_registration` 返回 `isPageOpen=True`、非空 `competitionName`、全量 `22` 名球员（含准确 `playerId`/`isRegistered`/`isEligible`/`statusTag`）与 3 条规则。
    - `propose_squad_registration(register, "28066231,2000033224")`、`unregister("28066231")`、`auto_select`（自动补齐下限至 `14/14 最少 (OK)`、`allRulesMet=True`、`canConfirm=True`）及 `confirm`（触发并接受确认弹窗，`dialog: None`）全部返回 `Applied` 并回读确认。

## 2026-12-02 v2.0.8 修复阵容注册覆盖层吞掉继续事件导致 `advance_game` 卡死

- **实机根因（141 工单 `2d98d1d863`）**：
  - 141 赛后（`2026-07-25`）调用 `get_squad_registration` 打开「阵容注册」覆盖层（`12/14` 未满足）后，该覆盖层盖在 Portal/收件箱之上，导致顶栏 `continue-button[消息]` 与 `navigate_to_screen(portal/inbox/tactics)` 均被吞掉，连续 6 次 `advance_game` 均未产生处理也未推进日期，但仍误报 `Applied`。
- **代码改动（版本 `2.0.7` → `2.0.8`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.8`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeGameFlow.cs`：`ExecuteAdvanceGameAsync` 拆出 `WaitForContinueSettleAsync` 检测真实处理状态；若点击继续后既未处理也未推进日期/状态且无弹窗/对话/阻塞项，自动调用 `TryRecoverStuckContinueOnMainThread`（通过原生 `ContinueManagerModule.ClosePanelsForPortal(true, false)` + `GoToPortalScreen(false, false)` 关闭覆盖层，并执行 `TryMarkAllMessagesReadOnMainThread` + `ContinueGame(TimerType.None)`）；若仍无推进则返回 `Unverified` 而非误报 `Applied`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeScreenNavigation.cs`：`portal` / `inbox` 导航优先通过 `ContinueManagerModule.ClosePanelsForPortal` + `GoToPortalScreen` 退出覆盖面板。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.8-win-x64-full.zip`（SHA-256 `865a226a1faecd3eae743357586e677d03b9bb40f71db0f750abe5ba013a9144`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `a729f443b4371a59bd5eeb6ee85c5047eff0b240ee2576ef304183679140ed51`、`Fm27AiAssistant.Core.dll` `a5ffd3bec6ad2a5cbf4b3def88ff3407c2bcdb1d34db64e55aa4aa52d6637c88`、`Fm27AiAssistant.Bootstrap.dll` `4fc1cc29dea5068c527d9388c0b402d4c050b2dbece8b9857b4b311d538ed881`、`Fm27AiAssistant.Mcp.exe` `20c25a70d5458b9e6e818a5e19fd807036cfb959cf64ec9ed905e63f7ba00d68`。
- **部署与 141 实机复验**：
  - 141（官方 `install.ps1`）与本机均已升级至 `2.0.8`，四件核心二进制 SHA-256 与 `version.txt=2.0.8` 校验一致，临时包与备份目录已清理；Orange Pi 上的 `server-hermes` 容器已重启。
  - **141 实机复验**：载入 `2026-07-25` 存档 → 调用 `get_squad_registration` 打开阵容注册覆盖层（`12/14 NOT MET`）→ 直接调用 `advance_game(mode="until_date", target_date="2026-07-26", mark_read_before_continue=true)` 一次成功自动脱困并推进至 `2026-07-26`（`Reached target date 2026-07-26`）。

## 2026-12-02 v2.0.7 修复比赛内战术面板弹出导致卡住（确认并关闭面板以恢复比赛）

- **实机根因（141 工单 `ede44ba89f`）**：
  - 141 友谊赛（楠特威奇 1-1 克鲁 `2026-07-25`）第 70:29 丢球后，FM27 因存在待生效换人自动弹出比赛内战术面板（右下角「✓ 确认改变 / 取消」），此时 `playpause` 按钮被隐藏、`IsInTacticalChanges() == true`，`get_match_day_flow` 仅暴露 `["set_playback"]`，调用 `control_match_flow(resume)` 无法关闭面板并解除暂停。
- **代码改动（版本 `2.0.6` → `2.0.7`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.7`。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameMatchPlayback.cs`：新增 `IsInTacticalChanges(FMMatchUIComponent?)` 与 `TryCloseInMatchTacticsOverlay(bool confirmChanges = true)`，优先查找并点击带 `MatchCloseTacticalPanelEventContext`（`ConfirmTacticalChanges == confirmChanges`）的「确认改变」按钮，回退发送原生 `MatchCloseTacticalPanelEvent` / `OnCloseTacticalChanges`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeMatchDayFlow.cs`：检测到 `MatchCloseTacticalPanel` 按钮或 `IsInTacticalChanges` 时暴露 `resume` 与 `proceed_stage`；`ExecuteControlMatchFlowAsync` 在 `resume`/`proceed_stage` 时先确认并关闭比赛内战术面板，若关闭后仍暂停则继续执行解除暂停。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.7-win-x64-full.zip`（SHA-256 `fafad794053429001ab20754cc4a90e05431e8167724661ac943645bdd2d3737`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `31a8d3393d50c8a684a918b94e31bd5c54fe0ef2c3cae95d49a79f01c5277c71`、`Fm27AiAssistant.Core.dll` `e897c7cfc47a8068ec9353feb7cad5b3f1a08c08dfc3365de156ddd6c943fa8c`、`Fm27AiAssistant.Bootstrap.dll` `48c56805f0c4656b4a51419ed472d0cc9a80dd04cc14e1d210eae3c4d2a7c683`、`Fm27AiAssistant.Mcp.exe` `971292d8fbe9550864c9e494eac95b74d463fbfa47b471e1630c95ef39aacb42`。
- **部署与联动**：
  - 141（官方 `install.ps1`）与本机均已升级至 `2.0.7`，四件核心二进制 SHA-256 与 `version.txt=2.0.7` 一致，临时包与备份目录已清理；141 FM27 已重新启动并就绪于 `http://192.168.1.141:5728/mcp`（`2.0.7.0`）；Orange Pi 上的 `server-hermes` 容器已重启。

## 2026-12-02 v2.0.6 修复完成引导 blocker 误判、`registration` 导航与战术指令目录直读

- **实机根因（141 工单 `2ec349ca94` + `37476f22a7`）**：
  1. `MustRespondGrouping == "14"`（按钮文案「完成引导」）在 FM27 中同时用于收件箱引导邮件（如「招募说明」）与定位球向导，原 `NativeGameFlow` 一律归类为 `SetPieceWizard` 并仅建议 `propose_setup_wizard`，遮蔽了真实必答邮件。
  2. `navigate_to_screen("registration")`（与 `shirt_numbers`）原走 `OpenSimplePageAsync`，在非阵容页找不到子页签入口，需先切入 `SquadPageGuid` 再点子页签。
  3. `NativeTacticReader.TeamCatalogue`/`PlayerCatalogue` 原依赖 `TryCopyNode(..., "data")` 绑定查询，在 FM27 `27.1.1` 中根路径 `"data"` 不可拷贝，导致即使打开战术页也恒返回『FM27 did not expose its team-instruction catalogue』。
- **代码改动（版本 `2.0.5` → `2.0.6`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.6`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeGameFlow.cs`：新增 `HasVisibleSetPieceWizardOnMainThread()`；`MustRespondGrouping == "14"` 仅在页面真实可见 `EventFmxSetPieceCreatorStart`/`NextStep` 时建议 `propose_setup_wizard`，否则归类为 `MustRespondMessage` 并优先建议 `list_inbox_messages`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeScreenNavigation.cs`：`registration` 与 `shirt_numbers` 改为经 `SquadPageGuid` 走 `OpenSubpageAsync`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeTacticReader.cs`、`Fm27GameGateway.cs`：`TeamCatalogue` 与 `PlayerCatalogue` 主路径改为直接读取已加载 Unity `ScriptableObject` 资源 `FM.UI.TacticTeamInstructionData` 与 `PlayerInstructionEntries`（免切页、零绑定失败），保留并修复原绑定路径（透传 `ref newlyBound` + `continue` 并行预热），并将 `ReadWithBindingWarmupAsync` 预热上限提升至 4 轮。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.6-win-x64-full.zip`（SHA-256 `4be82d2cdfd566280618617f74e749fafdeed28f26093ee4f2bcb9e3f28279ab`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `a3beb2d41001c9788f03338b4bd06015870e2acd6b558548ec02583b4b95a336`、`Fm27AiAssistant.Core.dll` `3cd802991e40fcc3bcfe1daa837eb3cde1af6b4ed0b2f838f27a2bdd153bdeb2`、`Fm27AiAssistant.Bootstrap.dll` `0d29aab0c292f2a409712c19744044c11522e2101766a18e0f0d4ab6f99e7c0a`、`Fm27AiAssistant.Mcp.exe` `3bb08254e937c28d7d988276297b2528c04451f0c990168227d45060840c5d55`。
- **部署与 141 实机验收**：
  - 141（官方 `install.ps1`）与本机均已升级至 `2.0.6`，四件核心二进制 SHA-256 与 `version.txt=2.0.6` 一致，临时包与备份目录已清理；Orange Pi 上 `server-hermes` 容器已重启。
  - **141 实机复验（克鲁 `2026-07-18` 存档，只读未保存）**：
    - 免切页直接调用 `get_tactic_instructions(scope="team", phase="both")` 返回 `ok=true`、**28 项完整中文球队战术指令与可选值**；`get_tactic_instructions(scope="players", slot_index=0)` 返回 `ok=true`、**17 项球员战术指令**。
    - `navigate_to_screen("registration")` 返回 `ok=true, navigated=true`，`get_squad_registration` 返回 `isPageOpen=true`。

## 2026-12-02 v2.0.5 修复 141 临场换人 18x 竞态 `Stale` 与半场底栏缺失提示并全量部署

- **实机根因（141 工单 `224fed3054` + `c96c05862f`）**：
  - `full_auto` 模式下比赛以 18x 纯解说运行期间调用 `propose_match_substitution`，在提案生成与确认提交的 ~500ms 窗口内比赛状态极易变化（进球/阶段切换），导致 `StateFingerprint` 漂移反复返回 `Stale`。
  - 半场休息/喊话界面不渲染实时阵容底栏（`hasLiveLineupReadback=false`），原校验仅返回泛化的『FM27 未核对剩余换人次数、下场槽位或可登场的替补』，未提示需先进入比赛画面。
- **代码改动（版本 `2.0.4` → `2.0.5`，含 `v2.0.4` 的 `minute`/`score` 预热修复）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.5`。
  - `src/Fm27AiAssistant.Mcp/GameToolSession.cs`：`full_auto` 下执行 `propose_match_substitution` / `propose_live_tweak` / `propose_player_tweak` 前，若比赛正在播放（`isDuringMatch && !isPaused`），自动调用 `pause` → 提案与自动确认 → `finally` 中自动 `resume`，彻底消除 18x 竞态 `Stale`。
  - `src/Fm27AiAssistant.Core/Actions/ActionExecutionEngine.cs`：`hasLiveLineupReadback=false` 时返回明确提示（说明中场休息/喊话界面未显示实时阵容底栏，需先 `proceed_stage` 进入比赛画面再换人）。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.5-win-x64-full.zip`（SHA-256 `4b3fcf77233e24aceea66ddeca648852f2c80b2269c786e92223d7076629e0ea`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `ed9f70e5000b107f6ea335d6bedd5bd21eeb3e94f7c9c372f77f19eee48a216a`、`Fm27AiAssistant.Core.dll` `1647820c34b1cf99a97cd1293ac08d2160cbb949886674b1e4351fc567595ea4`、`Fm27AiAssistant.Bootstrap.dll` `8cb7ff76258d377b6c6f96f6f33df8c76d1a84e51444c52e5c7ce654d5c641b4`、`Fm27AiAssistant.Mcp.exe` `1f74a14d07135392010969d8a582b21d36dceae636d724abb76ba75b8b1797c7`。
- **部署与联动**：
  - 141（官方 `install.ps1`）与本机均已升级至 `2.0.5` 并核对四件核心二进制 SHA-256 与 `version.txt=2.0.5` 一致，临时包与备份目录已清理；141 FM27 已重新启动并监听 `http://192.168.1.141:5728/mcp`（`2.0.5.0`）。
  - Orange Pi 上 `server-hermes` 容器已重启，以重建与 141 MCP 的会话连接。

## 2026-12-02 v2.0.4 修复 `get_match_day_flow` 首次读取 `minute` 与比分归零

- **实机根因**：
  - 在 141 实机中，若比赛开球后未先调用 `get_live_match_state`，`get_match_day_flow` 走的轻量路径 `GameStateReader.ReadLightMatch` 直接查 `MatchFieldPaths` 缓存，此时缓存为空，导致 `minute` 与 `score` 回落为 `0` / `0-0`（同刻 `get_live_match_state` 为 `45'` / `0-2`）。
- **代码改动（版本 `2.0.3` → `2.0.4`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.4`。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameMatchPlayback.cs`：新增 `TryReadCurrentMinute(FMMatchUIComponent?)`，直接读取原生 `m_controller.Match.GetCurrentMinute()`。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameStateReader.cs`：`ReadLightMatch` 在 `MatchTime` 或 `MatchHomeScore` 未命中缓存时自动调用 `WarmMatchFieldPaths()` 一次性预热所有比赛字段路径，并以 `TryReadCurrentMinute(nativeUi)` 作为分钟数原生兜底。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.4-win-x64-full.zip`（SHA-256 `8c7835312e299f870206bc5cc5a3bdd6131064fdd355e7d0e7e5431d0996cdf1`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `59934b2e0a9c291593b3b34d07ab35d0bfda2bbbebc0661c8b2940347aade005`、`Fm27AiAssistant.Core.dll` `ece19ab4287312c624385d8e5bc5d982a11032fc5c2d98e7263a4ed9eceb953b`、`Fm27AiAssistant.Bootstrap.dll` `f81d59754242f023be2597bfef5fcd5c8d8719f5fdd9e6ea310c2a3061ea7741`、`Fm27AiAssistant.Mcp.exe` `dab13b96666d4b80567cd93f1c51ad640b830048f0aadeb80b2df7da7004b32c`。
- **部署状态**：本机（`D:\SteamLibrary\steamapps\common\Football Manager 27`）已升级至 `2.0.4` 并核对四件二进制 SHA-256 一致；141 当前正处于克鲁 `0-2` 中场休息，暂未强停打断，待本场结束或用户确认后再部署 `2.0.4` 至 141。

## 2026-12-02 v2.0.3 修复 141 比赛暂停态误报/误切换与 `set_playback` 原生偏好直写

- **实机根因（141 工单 `90b4e5a45d`）**：
  - 141 克鲁友谊赛（爱丁堡城 vs 克鲁 `2026-07-15`）出现两项阻塞：(1) 比赛中 `get_match_day_flow` 的 `isPaused` 恒为 `true`，导致 AI 误判比赛暂停并调用 `resume`，进而误触 `MatchTogglePlayPause` 把正在播放的比赛暂停在 39'；(2) `set_playback` 在赛前与赛中均无法绑定控件，返回 `Unverified`。
  - 根因定位：
    1. `NativeMatchDayFlow.ReadMatchDayFlowOnMainThread` 直接读取根路径 `BindingAccess.TryReadString("IsPlaying")`（实际不存在），且 `GameStateReader.ReadLightMatch` 未填充 `IsPlaying`/`IsPaused`，导致 `get_match_day_flow` 恒返回 `isPaused=true`；同时 `pause`/`resume` 均盲目点击 `MatchTogglePlayPause` 切换按钮，既无幂等保护也未回读校验暂停态是否真正翻转。
    2. `set_playback` 原依赖打开偏好/比赛齿轮 UI 查找绑定控件，且集锦模式索引硬编码 `commentary_only=0`（FM27 `27.1.1` 实机 `MatchPreferences.MatchHighlightModes` 中 `CommentaryOnly` 实际为索引 `4`）。FM27 原生全局单例 `FM.Match.MatchPreferences.Instance` 在赛前与赛中均直接可用。
- **代码改动（版本 `2.0.2` → `2.0.3`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.3`。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameMatchPlayback.cs`：新增 `TryReadIsPlaying(FMMatchUIComponent?)`（优先读取 `m_controller.IsPausedLocally` 与 `m_controller.m_isPlaying.Value`）与 `TryTogglePlayPauseDirect(FMMatchUIComponent?)`（调用原生 `TogglePlayPause(true, false)`）。
  - `src/Fm27AiAssistant.Plugin/Runtime/GameStateReader.cs`：`ReadLightMatch` 与 `ReadMatch` 统一接入 `GameMatchPlayback.TryReadIsPlaying(nativeUi)`（保留 `ReadMatchField("IsPlaying")` 回退），补齐轻量头部的 `IsPlaying`/`IsPaused`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeMatchDayFlow.cs`：
    - `ReadMatchDayFlowOnMainThread` 复用 `header.Match.IsPaused` 并通过 `ReadPlaybackSettingsOnMainThread()` 直读 `MatchPreferences.Instance`（集锦模式、动画开关、回放、倍速）。
    - `ExecuteControlMatchFlowAsync` 为 `pause`/`resume` 增加幂等保护（已播放时 `resume`、已暂停时 `pause` 直接返回 `Applied` 不再误翻转），并在点击 `playpause` 未翻转时回退 `TryTogglePlayPauseDirect` 且按真实回读判定 `Applied`/`Unverified`。
    - `ExecuteSetPlaybackAsync` 新增 `TryApplyPlaybackViaMatchPreferencesOnMainThread` 主路径：动态按 `MatchHighlightModes` 属性匹配 `commentary_only`/`key`/`extended`/`comprehensive`/`full` 索引并关闭动态集锦、设置 `MatchShowReplays`/`MatchShowOppositionReplays` + `SendReplayPreferences()`、按 `GetDefaultSettings(...).SpeedValues` 映射写入 `LiveMatchSpeedDuringHighlights` 与 `MatchSpeedBetweenHighlights`（保留 UI 路径作为兜底）。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.3-win-x64-full.zip`（SHA-256 `f4b9fe1dd1abd2885c3f81ba642e8c7591fd2763c9e9f98fc6bf69350e16b4c1`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `3810fcef671b206aabd711e3ce87b151f0ac6f21a0b3e4512e967224de9e5901`、`Fm27AiAssistant.Core.dll` `a526744890dfc62168926fc0c8850dc88cda947eee1645ada540ca94aeb5ee13`、`Fm27AiAssistant.Bootstrap.dll` `792ff9c7c2e3c10b40c83e94790b080690e049fdd3a0d54547b11066905e53c8`、`Fm27AiAssistant.Mcp.exe` `79c68faa4b02c82ba7f7b50426933e2918f2c00c1afa8070d4c15e009d78c0d8`。
- **部署与 141 实机验收（不保存测试比赛）**：
  - **部署**：141（`C:\games\Steam\steamapps\common\Football Manager 27`，官方 `install.ps1`）与本机（`D:\SteamLibrary\steamapps\common\Football Manager 27`）均已升级至 `2.0.3`，四件核心二进制 SHA-256 与 `version.txt=2.0.3` 全部一致，临时包与备份目录已清理。
  - **141 实机闭环验收**（克鲁 `2026-07-15` 赛前存档 `fm27-auto-2026-07-15-fm-789fa93b86b2`）：
    - 赛前调用 `control_match_flow(set_playback, highlight_mode=commentary_only, replays=off, match_speed=9, between_highlights_speed=4)` 一次返回 `Applied`（`idx=4`, `animationsDisabled=true`, `replays=off`, `18x` / `20x`），入场后赛中回读一致。
    - 开球运行后 `get_match_day_flow` 与 `get_live_match_state` 均准确返回 `isPaused=false`、`availableFlowActions=['pause','set_playback']`；播放中调用 `resume` 幂等返回 `Applied (submitted=false, Match is already playing)` 未误暂停；调用 `pause` 实机暂停并回读 `paused=True`（第 3 分钟）；暂停中调用 `pause` 幂等返回 `Applied (submitted=false, Match is already paused)` 未误恢复；调用 `resume` 实机恢复并回读 `paused=False`，4 秒内推进至第 5 分钟。
    - 验收结束后未保存测试比赛，已重启 141 FM27 回到主菜单待命（原存档未修改）。

## 2026-12-02 v2.0.2 修复 `set_playback` / `reset_match_tweaks` 的 BindingKey 哈希匹配并分发

- **实机根因**：
  - 在本机 FM27 实机探测 `control_match_flow(set_playback)` 时发现，原 `NativeMatchDayFlow.cs` 对 `SIRadioGroup.m_selectionKey`、`SICheckBox.m_valueKey`、`SISlider.m_bindingKey`、`SIDropdown.m_selectionValueBindingKey` 直接调用 `.ToString()`，返回的是 `Bindings.Key` 的 64 位整数哈希（如 `17028559503924187209`）而非路径字符串，导致所有 `Contains("MatchHighlightMode")` / `Contains("LiveMatchSpeedDuringHighlightsIndex")` / `Contains("resetscope")` 匹配恒为假。
  - 同时确认 FM27 偏好设置默认打开精简概览页（含「查看全部」按钮），比赛集锦/倍速控件需展开详细偏好或进入比赛画面后通过齿轮设置弹窗绑定。
- **代码改动（版本 `2.0.1` → `2.0.2`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.2`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeMatchDayFlow.cs`：新增 `ResolveBindingKeyPath(Bindings.Key)` 与 `ReadDropdownBindingPath(SIDropdown)`，通过 `BindingAccess.Bindings.GetNode(ref key)` 与 `SelectionValueBinding?.Path` 还原真实绑定路径，同步修复 `TryApplyPlaybackSettingsOnMainThread` 与 `TryTriggerResetTweaksOnMainThread`；补充 `SIDropdown` 集锦/回放匹配；打开偏好设置后自动尝试点击「查看全部 / View All」并切换「比赛 / Match」分类，并在非比赛画面未绑定时返回明确指引（提示进入比赛后 `isDuringMatch=true` 再调用 `set_playback`）。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.2-win-x64-full.zip`（SHA-256 `3d12fdde7a6174857f7c6d16536e320eedcf8d7d0e2f490cb919b1f0d09bfd2e`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `e52d7e6bf217096d1de84a4a905375831d4c4b4cad76618f280ab4c464647c0f`、`Fm27AiAssistant.Core.dll` `6f6bbc9c5e56cdc42bed479b770bf0d624269c69b4571f6e8ffb9a0305f918f6`、`Fm27AiAssistant.Bootstrap.dll` `145bdbe6b5388a26c2db5eac541d880873961869a80a0bf9e45ec6083c4264c5`、`Fm27AiAssistant.Mcp.exe` `70373251ca7c4b8286d4a8abfd57905e63975f0903457f40547685f1fb1e28f7`。
- **部署**：141（`C:\games\Steam\steamapps\common\Football Manager 27`）与本机（`D:\SteamLibrary\steamapps\common\Football Manager 27`）均已通过官方 `install.ps1` 升级至 `2.0.2`，四件核心二进制 SHA-256 与 `version.txt=2.0.2` 校验一致，临时包与备份目录已清理。

## 2026-12-02 v2.0.1 141 赛前确认弹窗阻塞修复与分发

- **问题根因（141 工单 `e3382f1a0d`）**：
  - 141（`31322@192.168.1.141`）克鲁足球俱乐部 `2026-07-15` 赛前触发原生确认弹窗（标题「阵容选择」、正文「进入比赛?」、按钮「好的」/「稍等」），`get_game_flow_state` 返回 `activeDialog.buttons: []`，`respond_dialog` 四种动作全部 `Failed`。
  - 根因在 `Plugin/Runtime/NativeGameFlow.cs` 的 UI Toolkit fallback：`dialog-title` 向上查找父容器时，一遇到含 `dialog-description` 的文本容器就 `break`，未继续上溯到包含兄弟按钮栏的弹窗外层容器，导致 `CollectButtonsUnder` 漏掉「好的」「稍等」按钮。
  - 同时发现三项关联问题：(1) 模态弹窗打开期间 `NativeMatchDayFlow.ExecuteControlMatchFlowAsync` 未拦截底层按钮点击，误报 `Applied`；(2) `NativeScreenshotAndDiagnostics.ReadUiDiagnosticsProbeOnMainThread` 仅采集前 40 个 `SIButton`，导致顶层弹窗按钮被底层战术页按钮截断；(3) 赛前战术页调用 `set_playback` 因偏好设置未停留在比赛设置页返回 `Unverified`（仍待后续补齐自动切至比赛设置子页）。
- **代码改动（版本 `2.0.0` → `2.0.1`）**：
  - `Directory.Build.props`、`src/Fm27AiAssistant.Plugin/Plugin.cs`：版本号同步升至 `2.0.1`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeGameFlow.cs`：新增 `TryFindUiDialogOnMainThread` 共享容器查找，向上遍历至包含 `1..10` 个可见启用 `SIButton` 的弹窗容器（不爬到整屏根）；`DialogManager` 按钮为空时自动回退 UI Toolkit 补全；`TryAnswerDialogOnMainThread` 仅在 `DialogManager` 对应按钮可见时走 `FMDialogHandler`，否则回退点击真实 UI 按钮。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeMatchDayFlow.cs`：活动弹窗打开时不暴露底层比赛流动作，且 `ExecuteControlMatchFlowAsync`（非 `set_playback`）直接返回 `Rejected` 并提示先调用 `respond_dialog`。
  - `src/Fm27AiAssistant.Plugin/Runtime/NativeScreenshotAndDiagnostics.cs`：优先采集活动弹窗子树内可见按钮（带 `[DIALOG]` 标记），上限升至 60。
- **构建、测试与发行包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 代码警告、0 错误，离线测试 **81/81 通过**。
  - 发行包：`dist/FM27AiAssistant-v2.0.1-win-x64-full.zip`（SHA-256 `9acfe0ba0510c5be3ea13763fd80c5c31bfc9412a4aa8dfdb7907a2fd23d1412`）。
  - 核心二进制 SHA-256：`Fm27AiAssistant.Plugin.dll` `80e2531c1deee651eb948daa4abb448951dbbbbe4a7a8eba4d21a7b5fc635064`、`Fm27AiAssistant.Core.dll` `2e8db7b6693ec00f80fa17ade146277b372ebb3bf7146075bdb169d80e20c51c`、`Fm27AiAssistant.Bootstrap.dll` `951ce91e633319fc13671097f50a52142b66d870f382a5c1293e5cd33fa423b1`、`Fm27AiAssistant.Mcp.exe` `72812cfd75d978887834e820b57a10c460d2a2ed653441c24326765b9a05f328`。
- **部署与验证**：
  - **141（`C:\games\Steam\steamapps\common\Football Manager 27`）**：通过官方 `install.ps1` 从 `2.0.0` 升级至 `2.0.1`，四件二进制 SHA-256 与 `version.txt=2.0.1` 全部校验一致，`BepInEx.cfg` 保持 `[Logging.Console] Enabled = false`，防火墙规则 `FM27AiAssistant-MCP`（TCP 5728，Any）正常，已清理临时安装包与备份目录。
  - **本机（`D:\SteamLibrary\steamapps\common\Football Manager 27`）**：已先实机加载 `FM27 AI Assistant 2.0.1` 确认无异常后，同样通过官方 `install.ps1` 升级至 `2.0.1` 并清理备份。
  - **待复验**：在 141 启动 FM27 并载入克鲁足球俱乐部赛前存档，直接验证「阵容选择 / 进入比赛?」弹窗的 `respond_dialog` 一次点过；以及后续补齐 `set_playback` 在非比赛画面自动切至偏好设置「比赛」分页。

## 2026-12-01 v2.0.0 分发：Hermes 两个 FM bot 技能升级与 141 安装

- **Hermes 两个 FM bot（Orange Pi `shawn@192.168.1.7`）**：`fm27`（指向 `192.168.1.141`）与 `fm27-local`（指向 `192.168.1.220`）的 `skills/fm27-mcp-use/SKILL.md` 已升级为 v2.0.0 版本，SHA-256 `1e2108f9f9467410141aa5d6ea03e5a12baadaa5342eaa5101650933b3cdd713cd`，与 `dist/FM27AiAssistant-v2.0.0-win-x64-full.zip` 内同名技能一致。旧文件未保留备份（按用户要求删除）。`hermes -p fm27 skills list` 与 `hermes -p fm27-local skills list` 均显示 `fm27-mcp-use` 为 `local / enabled`。技能扫描缓存 TTL 30 秒，运行中的 gateway 在下一次扫描读取新内容，无需重启。仅改 profile 内技能文件，未改 Hermes 容器或 `server-config` 仓库。
- **141（`31322@192.168.1.141`，`C:\games\Steam\steamapps\common\Football Manager 27`）**：用官方 `dist/FM27AiAssistant-v2.0.0-win-x64-full.zip`（SHA-256 `08ed4b750d160c53060b1d34207edd69e835cf99620a27375b5c7fbb4cdb84f5`）从 `1.0.1` 升级到 `2.0.0`。`version.txt=2.0.0`；`Fm27AiAssistant.Plugin.dll` `fd5d7f29f7b76668f1324a5ef5b0fab0061128cc1255cf55bf73bf4afd00874b`、`Fm27AiAssistant.Core.dll` `c7e94616b4a1b00cfd8756f866dfced5c2b468d02aabea50f597aa0de5b943aa`、`Fm27AiAssistant.Mcp.exe` `2a7db288253f69b072c9f8e3dbfcec8652271ebe18e21fa8afa8a44c3a79cfc3`、`BepInEx\core\Fm27AiAssistant.Bootstrap.dll` `dabb1db49bbf803387c369f14485797caeff9184387d127d27e53906596357ee`、`skills/fm27-mcp-use/SKILL.md` `1e2108f9...` 均与发行包一致；`BepInEx.cfg` 的 `[Logging.Console] Enabled=false`；防火墙规则 `FM27AiAssistant-MCP`（DisplayName `FM27 MCP`，TCP 5728，Any/Any，Program 指向 MCP exe）已重建；按用户要求未保留安装备份。安装时 FM27 未运行，未在 141 启动游戏或执行 MCP 握手。
- **本机 192.168.1.220（`fm27-local` 所连游戏机）**：FM27 正在运行，MCP `http://192.168.1.220:5728/mcp` 实连返回 `serverInfo.version=2.0.0.0` 与 **85 个工具**（含 `get_job_centre`、`get_ige_panel_state`、`propose_manager_career_action`、`capture_game_screenshot`），确认已是最终 85 工具版本，因此未再改动本机正在运行的游戏安装。本机安装目录内随包技能文档早于最终提交，但不影响两个 bot profile 内已升级的 `fm27-mcp-use`。
- **验证方式**：SCP 上传 ZIP 后在 141 校验 ZIP SHA-256，安装后用脚本回读版本、四个二进制/技能散列、防火墙与 BepInEx 配置；两个 bot 用 `hermes skills list` 核对技能来源与启用状态；本机 220 用 MCP `initialize` + `tools/list` 核对工具数。141 的 SSH 使用 `.local/lan-fm27/identity`（用户 `31322`），该会话具备管理员权限。

## 2026-12-01 v2.0.0 纯 MCP 全自动游玩、失业求职、官方核武（IGE）、画面素材记录与自检反馈（85 工具 + Windows 实机验收）

- **版本**：`2.0.0`（`Directory.Build.props`、`Plugin.Version` 同步）。MCP 工具总数 **40 → 85 个**（+34 个纯 MCP 全自动游玩与俱乐部经营工具 + 2 个失业求职/工作中心与主帅生涯工具 + 4 个官方核武 IGE 独立工具 + 3 个画面截取/故事素材工具 + 2 个自检/工单反馈工具；按用户要求**不开放 `instant_result` 与 `go_on_holiday`**，开放比赛日关闭 3D/2D 动画的 `set_playback` 纯解说模式、关回放与倍速控制；所有需切页的读/写工具均支持自动导航；非核武玩家完全不受影响）。
- **核心改动**：
  - `Core/Models/AutonomousModels.cs`、`Core/Memory/StoryChronicleStore.cs`、`Core/Memory/IssueReportStore.cs`、`ActionModels.cs`、`IGameGateway.cs`、`GamePipeProtocol.cs`、`GamePipeGateway.cs`、`GamePipeServer.cs`：新增 17 项查询协议（含 `IgePanelState`）、22 项 `AssistantActionKind`（含 `ApplyIgeEdit` / `ApplyIgeQuickAction`）、主菜单无存档放行与 120s 推进超时。
  - `Core/Agent/AgentToolRegistry.cs`、`GameToolCatalog.cs`、`AgentToolExecutor.cs`、`AgentToolExecutor.V200.cs`、`AgentToolProposals.V200.cs`：注册 37 个游戏工具（含 4 个官方核武专用工具 `get_ige_panel_state`、`get_ige_player_hidden_profile`、`propose_ige_edit`、`propose_ige_quick_action`；并将隐藏属性与精确 CA/PA 从常规 `get_player_detail` 剥离并迁入 `get_ige_player_hidden_profile`）+ 8 个新导航白名单页面（`squad`/`inbox`/`registration`/`shirt_numbers`/`transfers`/`responsibilities`/`board`/`shortlists`）。
  - `Mcp/FmMcpTool.cs`、`GameToolSession.cs`：新增 `set_autonomy_policy`（`assisted` / `supervised` / `full_auto` + 赛前自动 `save_as` Checkpoint）、`capture_game_screenshot`、`record_story_moment`、`query_story_moments`（支持 `video_storyboard` 分镜导出）、`report_issue`、`get_diagnostics_bundle` 及 60 条 MCP 调用审计环形缓存。
  - `Plugin/Runtime/NativeGameFlow.cs`、`NativeInboxAndTalk.cs`、`NativeMatchDayFlow.cs`、`NativeClubAndTransfers.cs`、`NativeClubAndTransfers.FullAuto.cs`、`NativeFormAndPersonHelper.cs`、`NativeIgeController.cs`、`NativeScreenshotAndDiagnostics.cs`：全面接入 FM27 `27.1.1` 原生 `BindableTextEditBox`、`FMCombobox`、`EmbeddedDataClickedEvent`、`ContextMenuSubsystem`（语言无关 `ActionID`）、`FMMenuOptionQuantiseAndMapEventContext`、`OpenIGEPanelEventContext`（严格检测原生 `dashboard-hud-edit-button` / `IgeDataAvailable`，绝不绕过或解锁 IGE）与 `UnityEngine.ScreenCapture`。
- **实机验收（本机 Windows Steam FM27 `27.1.1.2511875` / Build `26797085`，独立另存新档 `v200-live-fresh.fm`）**：
  - `http://192.168.1.220:5728/mcp` 成功握手并发现全部 **85 个工具**。
  - **被解雇 / 失业找工作全闭环实机验收（独立测试档不保存）**：`propose_manager_career_action(resign_club)` 保护校验（错俱乐部名返回 `Stale`）与正确 `expected_current="北京国安"` 辞职（`HumanClubResign` + 确认弹窗 → `Applied`）全部通过；`get_game_flow_state` 自动识别 `isLoaded=true, isUnemployed=true, clubName="Unemployed"`；`get_job_centre(vacancies)` 自动切入 `生涯 > 经理岗位空缺` 读回 49 条真实空缺与帅位不稳岗位；`propose_manager_career_action(apply_job, "福塔雷萨")`（`SIRadioButton` 选行 + `申请执教` → `Applied`）与 `propose_manager_career_action(declare_interest, "山东泰山")`（`公开表示对这个职位感兴趣` → `Applied`）全部实机通过。
  - **主菜单读档与自定义新档保存**：`manage_save_game(continue_last)` 6.3s 读档 → `manage_save_game(save_as, "v200-live-fresh")` 3.8s 成功创建并切换至独立新档分支 `v200-live-fresh-fm-8899787026c4`（`status="Applied"`）。
  - **免手动切页自动导航读取**：未手动切页直接调用 `get_staff_responsibilities`（1.0s）、`get_board_and_vision`（1.8s，读回 31 条 2/3 级真实董事会请求）、`get_transfer_offers`（1.6s）、`manage_shortlist_and_scouting(list_shortlist)`（1.5s）全部自动切页并回读成功；`propose_board_request("球场", "扩建球场")` 实机提交并自动确认 `board_request_ok` 对话框（`Applied`）。
  - **球员档案 + 上下文菜单 + 实时对话闭环**：`full_auto` 模式下 `propose_player_interaction(praise_training, 侯森)` 自动打开球员档案、唤起原生上下文菜单并触发 `交流>表扬>表扬训练/成长 [PraisePlayerTrainingDevelopment]`（`Applied`）；紧接着 `get_active_conversation` 读回 2 条中文对话选项，`respond_conversation(reply, 0)` 成功发言。
  - **官方核武（IGE）全链路实机验收 + 非核武玩家隔离**：
    - `get_player_detail("侯森")` 干净返回显式属性与位置熟练度，**完全不含** `currentAbility`/`potentialAbility`/`hiddenAttributes`。
    - `get_ige_player_hidden_profile("侯森")` 实机读回精确 `CA=88 / PA=101`、全部 13 项隐藏属性与风险提示；非核武存档通过单元测试验证优雅降级返回 `isIgeAvailable: false`。
    - `get_ige_panel_state` 实机在 **主教练**（10 个页签 + 5 个动作 + 9 个字段）、**俱乐部（北京国安）**（9 个页签 + 10 个动作 + 3 个下拉）与 **球员（侯森 id=23027077）**（7 个页签 + 9 个动作 + 个人/属性字段）全部成功打开并枚举真实控件，支持页签切换（`职员属性` → `关键属性/隐藏属性/职员职位`）与 `propose_ige_edit(close_panel)`（`Applied`）。
    - `propose_ige_quick_action(max_morale_and_familiarity)` 在 `v200-live-fresh.fm` 实机一次成功执行俱乐部官方核武 4 项连招：`familiarity_maxed, cohesion_boosted, unhappiness_removed, morale_perfect`（`Applied`）。
  - **时间推进与阻塞识别**：`respond_inbox_message(mark_all_read=true)` 1.06s 清空未读（`50 → 1`）；`advance_game(until_date="2026-07-06")` 8.0s 跨 2 个游戏日并在转会报价必答节点（`评估转会报价`、`mustRespondGrouping="3"`）自动停下。
  - **画面截取、短视频分镜与自检工单**：`capture_game_screenshot`（主菜单 1.17MB PNG + 存档内高清 PNG，零白屏）、`record_story_moment`、`query_story_moments(video_storyboard)`、`report_issue`、`get_diagnostics_bundle` 全部实机通过。
- **构建与测试**：
  - `dotnet build Fm27AiAssistant.slnx -c Release`：0 代码警告、0 错误；离线测试 **85/85 通过**。
  - 最终发行包：`dist/FM27AiAssistant-v2.0.0-win-x64-full.zip`（SHA-256 见 `dist/SHA256SUMS.txt`）。

## 2026-12-01 v1.0.1 8 域读写、显式切页与关闭控制台窗口

- **版本**：`1.0.1`（`Directory.Build.props`、`Plugin.Version` 同步）。MCP 工具总数 **40 个**。
- **8 个新域实机闭环（本机 Windows Steam FM27 `27.1.1.2511875` / Build `26797085`，独立测试存档 `v040-takeover-test.fm` & `v040-gap-contract-test.fm`，均未保存）**：
  1. **定位球主罚者**：`get_set_piece_takers` + `propose_set_piece_takers_change`（`move` / `add` / `remove` 全部 `Applied` + 回读确认）。
  2. **点球顺序与规则**：`get_penalties` + `propose_penalties_change`（`set_rule` 开/关、`move`、`add`、`remove` 全部 `Applied` + 回读确认）。
  3. **队长 / 副队长 / 顺位替补**：`get_captains` + `propose_captains_change`（`set_captain`、`set_vice_captain`、`quick_pick_standins`、`remove_standin` 全部 `Applied` + 回读确认）。
  4. **整周训练风格**：`get_training_week_styles` + `propose_training_week_style`（`2026-02-09` 改写为「季前 - 中期」`Applied` + 回读确认）。
  5. **教练分工（9 区）**：`get_coach_assignments` + `propose_coach_assignments_change`（`assign`、`unassign`、`clear_all`、`auto_assign` 全部 `Applied` + 回读确认）。
  6. **师徒小组**：`get_mentoring_groups` + `propose_mentoring_change`（`create` 新建 3 人小组、`disband` 解散回读 `0 groups` 全部 `Applied` + 回读确认）。
  7. **球员习惯训练**：`get_player_traits` + `propose_player_trait_change`（`learn`、`unlearn`、`cancel` 全部 `Applied` + 回读确认）。
  8. **对手指令**：友谊赛自动识别 `isFriendly=true`；正式比赛（中超 vs 武汉三镇赛前）读回 11 名首发与 4 项指令，`apply_advice`、`set_player`、`clear` 全部 `Applied` + 回读确认。
- **显式切页与控制台窗口**：
  - 新增显式 `navigate_to_screen` 工具（含日常页面、子页签与赛前比赛日子页签），所有只读 `get_*` 工具保持不静默切页。
  - `scripts/install.ps1` 自动将 `BepInEx\config\BepInEx.cfg` 中 `[Logging.Console] Enabled` 设为 `false`，启动 FM27 不再弹出 BepInEx 终端窗口。
- **构建、测试与打包**：
  - `scripts/package-release.sh` 通过：Release 构建 0 错误，离线测试 **78/78 通过**（含 `V101AcceptanceTests` 与 40 工具端到端管道测试）。
  - 发行包：`dist/FM27AiAssistant-v1.0.1-win-x64-full.zip`（80,515,433 字节，SHA-256 `86bd9eb4fa69c505b6fcc39c8c5f249a6efc195e49b5f471fbe0809c7673a53d`）；`Fm27AiAssistant.Plugin.dll` SHA-256 `4c8332a066afec044ae07877d524e765669c1ba44dd71c064b545509c57d3129`，`Fm27AiAssistant.Core.dll` SHA-256 `24ae77f58e34cd9fcb8c4ecde5efb44ffe7ea4f886aca09b402f179b554b32ea`。
- **发行与安装**：
  - 注解标签 `v1.0.1` 指向 `48a5fc30f576e3be394d3485b661e6332e528089`，GitHub Release `https://github.com/pangzixiang/fm27-ai-assistant/releases/tag/v1.0.1` 已发布并设为 latest。
  - **本机**（`D:\SteamLibrary\steamapps\common\Football Manager 27`）与 **141**（`C:\games\Steam\steamapps\common\Football Manager 27`）均已通过正式 ZIP `install.ps1` 安装 `1.0.1`，两台机器的 `version.txt` 均为 `1.0.1`，`Plugin.dll` / `Core.dll` SHA-256 与发行包一致，`BepInEx\config\BepInEx.cfg` 均为 `[Logging.Console] Enabled = false`；141 已添加 `FM27AiAssistant-MCP`（TCP 5728，Any）防火墙规则，未在 141 执行任何测试。

## 2026-12-01 v1.0.1 交接（141 已停用并清理，转本机）

- **当前状态**：`v1.0.0` 已发布并安装两台机器（提交 `3b82de0`，远端 `main` `0f7d50f`，Release 资产 SHA-256 `5a2aa35b...e359cef1be`）。用户决定不在 141 继续，剩余功能改在本机由接手的 Agent 完成，目标版本 `1.0.1`。
- **141 清理**：已停止 141 的 FM27，删除 PSTools、临时脚本、截图、上传的 1.0.0/0.4.0 zip/解压目录、`FM27SessInfo*` 计划任务和 `PSEXESVC` 服务。随后执行官方卸载脚本并手动清理残留：删除 `BepInEx`、`dotnet`、`winhttp.dll`、`doorstop_config.ini`、`.doorstop_version`、插件/MCP/备份目录、`%LOCALAPPDATA%\FM27AiAssistant` 和 `FM27AiAssistant-MCP` 防火墙规则。141 游戏目录只剩原版文件，旧版本已完全移除。
- **本机状态**：FM27 当前未运行；桌面会话为 `rdp-tcp#0 pangzixiang`，运行中；1.0.0 已安装于 `D:\SteamLibrary\steamapps\common\Football Manager 27`。测试存档在 `C:\Users\pangzixiang\Documents\Sports Interactive\Football Manager 27\games`。
- **1.0.1 范围**：定位球主罚者顺序、点球顺序/规则、队长/副队长；整周训练风格；教练分工；师徒小组；习惯学习/取消；对手指令。详细接手提示词见 [docs/V1_0_1_HANDOFF_PROMPT.md](docs/V1_0_1_HANDOFF_PROMPT.md)。
- **代码状态**：尚未开始 1.0.1 代码改动，工作树干净（本文件与提示词提交后）。剩余项主要依赖 FM27 页面控件/表格（`StreamedTable`、`rowtexts`、`checkrows`、`ActionsBar` 等），必须实机逐项探测后接入。
- **本机GUI提示**：桌面控制 MCP 在 `http://127.0.0.1:17852/mcp`，Bearer token 在 `C:\Users\pangzixiang\AppData\Local\HermesWindowsLink\token`；若 `Screenshot`/`CopyFromScreen` 白屏，用 `PrintWindow(hwnd, dc, 2)` 抓 `UnityWndClass` / “Football Manager 27” 窗口。
- **下一步**：按提示词在本机启动 FM27、载入测试存档、逐项闭环六类功能 → 构建/测试 → 发布 1.0.1 并只安装本机 → 更新本文件与验收清单。

## 2026-12-01 v1.0.0 战术、定位球与训练的可修改/可删除能力

- 版本统一为 `1.0.0`（`Directory.Build.props`、`Plugin.Version`）。本条目记录代码、测试与发行过程；按用户要求，1.0.0 未在 FM27 实机执行新增写操作。
- **战术**：`get_tactics` 新增 `tacticCount` 与三槽 `slots`；新增 `get_tactic_instructions`（球队/球员指令、选项 ID、角色锁定）与 `propose_tactic_change`（风格、心态、球队指令、球员指令、槽切换、复制、清空/删除、删除 `.fmf`）。球队/球员指令免切页写 `SelectedTeamInstructionOption` / `SelectedPlayerInstruction`；风格/心态、槽生命周期走战术页原生控件；清空经 `deleteTacticConfirmation` 对话框（`FMDialogHandler.PressPrimaryButton`）。
- **定位球**：新增 `get_set_pieces` 与 `propose_set_piece_change`，读改定位球页的 delivery/aim/duty；页面未打开时返回 `navigationHint`。
- **训练**：`propose_squad_or_training_action` 新增 `ClearIndividualTraining`，可清除个人训练重点/角色或恢复强度自动。
- **MCP 表面**：移除 `GameToolCatalog.ForExternalClient` 对 TacticSlot/TeamInstruction 的剥离；`GamePipeServer` 允许这些语义步骤；工具总数 19 → 23。
- **安全**：清空/删除要求 `expected_current` 与实时槽名一致；最后一个战术不可删除；复制校验空槽与 3 槽上限；`PreviewKey` 仍包含战术槽状态，槽位变化返回 `Stale`。
- **验证**：`dotnet build Fm27AiAssistant.slnx -c Release` 通过；离线测试 72/72 通过（新增 `V100AcceptanceTests` 7 项，覆盖槽位读取、指令前后值、角色锁定拒绝、最后一槽/槽名漂移拒绝、定位球读改校验、个人训练清除）。未做 FM27 实机验收；新增页面向导/菜单路径仍需在实机逐项核对。
- **后续优先**：实机验证战术页风格/心态、槽切换/复制/清空与对话框、定位球页 routine 读改、个人训练“无/None”选项；确认后再补定位球主罚者/点球/队长、整周训练风格、教练分工、师徒与习惯。
- **发行**：实现提交 `3b82de0`（`9aa4f34` + 管道查询修复），注解标签 `v1.0.0`，GitHub Release `v1.0.0` 已发布并设为 latest。资产 `FM27AiAssistant-v1.0.0-win-x64-full.zip`（80,358,624 字节，SHA-256 `5a2aa35bbb67a22fbd09a7d36ee0ea7e7a309fbf6622b3b68ac8e5e359cef1be`）与 `SHA256SUMS.txt`；从发行页重新下载的校验文件与本地包一致。
- **安装**：本机 `D:\SteamLibrary\steamapps\common\Football Manager 27` 与 141 `C:\games\Steam\steamapps\common\Football Manager 27` 均安装 `1.0.0`，`version.txt` 为 `1.0.0`，两台机器的 `Fm27AiAssistant.Plugin.dll` SHA-256 均为 `687c9568362ceaf92aae85fc866ba6e7cd4ced397fd08b076a406ac6821db311`，`Fm27AiAssistant.Core.dll` 均为 `a4bf0db3e0d4063b8bc8137c70e15b235eb76eba8f6721084616f4a031804340`，与发行包内文件一致。141 安装为管理员会话，已添加 `FM27AiAssistant-MCP`（TCP 5728，Any）防火墙规则；本机安装以普通权限完成，新的 Any 规则因 UAC 取消未添加，但现有 `Fm27AiAssistant.Mcp` 公用配置文件规则允许 TCP 入站，本机当前网络为 Public。

## 2026-12-01 v0.5.3 MCP 监听所有 IPv4 接口

- 实现提交 `d06fa87` 已推送 `origin/main`；注解标签 `v0.5.3`，GitHub Release `v0.5.3` 已发布并设为 latest。资产 `FM27AiAssistant-v0.5.3-win-x64-full.zip`（80,303,347 字节，SHA-256 `fd5a8dd0dc6cc2e34df251105e659b363b38121abdc5699c798427b755de0fce`）和 `SHA256SUMS.txt`，发行页重新下载后校验一致。
- MCP 改为监听 `0.0.0.0:5728`；删除 `McpNetworkAccess.cs` 中的 LAN 开关、`mcp.json`、私有地址/子网、Host/Origin 和按客户端会话隔离逻辑。安装脚本新增 `FM27AiAssistant-MCP` 防火墙规则（TCP 5728，任意地址），并移除旧 `FM27AiAssistant-MCP-LAN` 规则与 `mcp.json`。维护/使用 Skill、README、INSTALL 和测试已同步。
- Codex-Ubuntu Release 构建通过，10 条 `NU1900`（NuGet 漏洞元数据源不可达），65/65 离线测试通过。
- 本机 `D:\SteamLibrary\...\Football Manager 27` 与 141 `C:\games\Steam\...\Football Manager 27` 均已安装 v0.5.3；本机按用户要求未做功能测试；141 已停止 FM27，等待用户启动后验证本机/跨机连接。
- Hermes 现有 `fm27` profile 保持 `http://192.168.1.141:5728/mcp`；新增 `fm27-local` profile 指向 `http://192.168.1.220:5728/mcp`，两者均由现有 multiplex gateway 提供。
- 141 安装后 `mcp.json` 已删除，防火墙规则为 `FM27AiAssistant-MCP`（Profile Any、Address Any），旧 LAN 规则不存在。

## 2026-12-01 v0.5.2 推送与 GitHub 发行

- `codex/fm27-mcp-bridge` 已通过合并提交 `65a0e4794b461eb0a3c9ea7d8ccd4d150cf0bc2f` 进入 `origin/main`。注解标签 `v0.5.2` 指向该提交，远端标签对象为 `e8a64324d698d2c7e25146547344f88304bb3e36`。
- 在 Codex-Ubuntu 对 `65a0e47` 重跑 Release 构建：0 错误，4 条 `NU1900`（本机当前无法访问 NuGet 漏洞元数据源）。离线测试 66/66 通过。
- GitHub Release `v0.5.2` 已发布并设为 latest。资产为 `FM27AiAssistant-v0.5.2-win-x64-full.zip`（80,302,782 字节，SHA-256 `4672ade2edbb5e07170c45bf0f4b31904bff0319e50f3d539bb6d5838e4cca5e`，与 Windows 实机验收所用包相同）和 `SHA256SUMS.txt`。发行页重新下载 ZIP 后校验散列一致。
- 包内 README 仍保留构建时的“待实机验收”状态句（ZIP 生成早于发布文档提交 `7eb0366`），发行页与仓库 README 已是正式发布文案；安装入口、`INSTALL.md` 和两份 Skill 与仓库一致。
- 仍待补：开启局域网后的跨机连接实机验收，Windows 关窗异常根因及禁用模组对照。若需包内文案与发布文案完全一致，可在下次发版时用发布后的文档重新打包并复验。

## 2026-12-01 v0.5.2 Windows 本机首次使用验收

- 按 `INSTALL.md` 用完整 ZIP 从干净状态安装。包的 SHA-256 为 `4672ade2edbb5e07170c45bf0f4b31904bff0319e50f3d539bb6d5838e4cca5e`。插件、MCP 和两份 Skill 的安装文件均与包内散列一致。Steam AppID `4530370`、Build `26797085` 正常启动 FM27 `27.1.1.2511875`，bootstrap 通过指纹校验，BepInEx 加载 `0.5.2`，游戏启动 MCP 并仅监听 `127.0.0.1:5728`。
- 一个原生 Windows Codex 会话在 `http://127.0.0.1:5728/mcp` 无令牌发现 19 个工具。主菜单的 `get_status` 返回 `no-save`。玩家载入独立的本地副本后，`get_status` 回读副本分支、俱乐部、游戏日期及 `canApplyWrites=true`，`get_squad` 回读 27 名一线队球员。
- 球队训练强度体况档 3 预览由普通强度 `2` 改为一半强度 `1`，暂存后回读仍为 `2`。玩家确认后，`confirm_proposal` 和 `get_proposal_status` 返回 `Applied`，训练总览实读 `1`。重复确认返回原回执。玩家确认独立恢复提案后，档位实读 `2`。再次提交旧确认仍返回原回执，五个档位的实读值与初始一致。源档及测试副本的文件散列前后一致。
- 第一次通过 Windows 关窗时，事件日志记录 `fm.exe` 在 `game_plugin.dll` 中发生 `0xc0000005`。MCP 收到插件关闭请求并释放端口。经 Steam 重启后，原 Codex 会话重连。再次载入同一测试副本，从游戏菜单退出时 FM27 和 MCP 均以退出码 `0` 结束，端口释放，原客户端读到连接断开，该轮没有新的 FM27 应用故障事件。
- 待补证据为 Windows 关窗异常的根因及禁用模组对照，以及开启 LAN 后的跨机连接。此次验收包的实现提交为 `b92d1ab743c604e662163d8dee0598a42869857e`。

## 2026-12-01 v0.5.2 HTTP 同网段接入

- 实现提交 `b92d1ab743c604e662163d8dee0598a42869857e`，分支 `codex/fm27-mcp-bridge`。本机和局域网使用 Streamable HTTP，客户端填写地址即可。局域网默认关闭，开启后绑定选定私有 IPv4，由服务按网卡子网掩码校验来源。Windows 防火墙使用私有配置文件和 `LocalSubnet` 范围。同网段可发现完整工具，变更继续走预览、玩家确认和回读。
- 安装提示和两份 Skill 已同步。MCP 可以读取上一版的局域网开关及监听地址。已有 0.5.1 局域网规则时，维护 Skill 重跑开启命令刷新网段范围。旧版证书和令牌字段不参与新版连接。
- Codex-Ubuntu Release 构建 0 警告、0 错误，66 项离线测试和两份 Skill 校验通过。模拟连接覆盖本机与局域网 HTTP 握手、旧设置、网段外拒绝、跨来源会话隔离、提案确认、端口冲突回退及游戏退出。
- Windows PowerShell 5.1 临时目录从 0.5.1 ZIP 升级到 0.5.2 并卸载。模拟防火墙验证了旧地址规则更新为 `LocalSubnet`、配置写入失败后的回滚和关闭。Windows MCP 启动验证被工具策略拦截，握手验证使用 Codex-Ubuntu 模拟游戏进程。
- 候选包 `dist/FM27AiAssistant-v0.5.2-win-x64-full.zip` 的 Windows x64 文件头、ZIP 完整性、文档字节和 SHA-256 均已核对。散列为 `4672ade2edbb5e07170c45bf0f4b31904bff0319e50f3d539bb6d5838e4cca5e`。按约定停在真实 FM27 安装前，Windows 实机启动、局域网跨机访问和独立存档读写仍待验收。

## 2026-12-01 v0.5.1 首次使用与局域网接入

- 实现提交 `b0d1390976ce494e6907836fbb40c1190bbe154b`，分支 `codex/fm27-mcp-bridge`。[安装提示](INSTALL.md) 增加首次连接和读数的可复制提示。[使用 Skill](skills/fm27-mcp-use/SKILL.md) 覆盖连接、核对存档、查询、预览、确认、回读和重连。[维护 Skill](skills/fm27-mcp-maintenance/SKILL.md) 增加局域网授权、撤销和关闭。
- 局域网默认关闭。MCP 在启动时读取 `%LOCALAPPDATA%\FM27AiAssistant\mcp.json`，选定网卡的私有 IPv4 使用 HTTPS。每台设备凭地址与独立令牌认证。未授权确认的设备可以读数和提案，确认与取消工具只发给有权限的客户端。LAN 绑定失败时保留本机服务。Windows 防火墙规则限定私有网络、已授权地址和安装的 MCP 可执行文件。
- Codex-Ubuntu Release 构建 0 警告、0 错误，66 项离线测试及两个 Skill 的格式校验通过。模拟测试覆盖已授权设备读数与提案、确认权限隔离、跨凭据重用会话被拒、错误令牌和来源、端口冲突后回退，及游戏退出断开。
- Windows PowerShell 5.1 临时目录从上一轮实际 0.5.0 ZIP 升级至 0.5.1，核对旧版备份、两份 Skill、默认关闭 LAN 和卸载。网络脚本在隔离配置中生成实际 IP 证书，验证管理员检查，并用模拟防火墙测试授权、撤销与关闭。最终包内 Windows x64 MCP 在模拟游戏管道上通过可信 HTTPS 握手及退出。
- 候选包 `dist/FM27AiAssistant-v0.5.1-win-x64-full.zip` 已核对 ZIP 完整性、Skill 内容及 SHA-256，散列为 `5af82eb634683d82f713a8a6cc07a481376ef1de990e96761766faa224c49f2b`。
- 按约定暂停在真实游戏安装前。真实 Windows 防火墙开通、跨电脑连接和实际存档读写留到用一个客户端的实机验收。

## 2026-12-01 安装提示与维护 Skill

- 提交 `96bb65fd1616f954e88b37709debf960d7a48efb` 在 `codex/fm27-mcp-bridge` 提供 [可复制的安装提示](INSTALL.md) 和 [维护 Skill](skills/fm27-mcp-maintenance/SKILL.md)。完整包将 Skill 安装在 `BepInEx\fm27-mcp\skills\fm27-mcp-maintenance`，玩家可通过路径交给 Agent 或导入已选客户端项目。
- 更新核对 ZIP 的 SHA-256 和版本，复用安装器。卸载将项目文件移到 `BepInEx\fm27-backups`，将原先指向项目引导程序的 Doorstop 配置恢复为共享 BepInEx 入口。保留启用或禁用状态。
- Skill 校验通过。Codex-Ubuntu Release 构建 0 警告、0 错误，64 项离线测试通过。Windows PowerShell 临时目录从完整包首次安装后，用模拟 `0.5.1` 包验证正常更新、错误校验和、降级拒绝与同版本重试。还验证了卸载时文件被占用后的回滚、卸载重试、重装、启用和禁用状态下的 BepInEx 入口，以及其他模组与配置保留。
- 该轮候选包 `dist/FM27AiAssistant-v0.5.0-win-x64-full.zip` 包含安装提示与维护 Skill。ZIP 完整性和 SHA-256 已核对，散列为 `e66e0c122b83d4475fffc65db5e8b3ca4422f8f53676c4b92f11758c99ae050b`，用于 0.5.1 的升级验收。

## 2026-12-01 v0.5.0 游戏接口与 MCP

- 实现提交 `13e58e94764bb6731437d2edbcf7866e7e3cf39a`，分支 `codex/fm27-mcp-bridge`，基线 `v0.4.4`。Windows Steam FM27 `27.1.1.2511875`（Build `26797085`）的启动入口先核对版本和游戏文件散列，再加载所附 BepInEx。Unity 主线程就绪后，插件通过当前用户的命名管道与 MCP 通信。正常退出和卸载关闭管道，MCP 也独立监视启动它的游戏进程。
- 本机 Streamable HTTP MCP 地址为 `http://127.0.0.1:5728/mcp`。共提供 19 个工具，覆盖按需读数、提案、确认、取消和回读。模型、会话、偏好和执教资料由用户自己的客户端管理。直接切换战术槽和写球队指令需要补齐原生写入路径，当前工具提供战术读取、角色与阵容修改和原生初始化。
- Codex-Ubuntu Release 构建 0 警告、0 错误，64 项离线测试通过。模拟验收覆盖版本不符、标准 MCP 握手、球员档案查询、变化后拒绝旧预览、重复确认只提交一次、待生效回读、正常退出、游戏进程被强制结束后释放端口，以及重开后的重连。
- Windows PowerShell 临时目录验收了全新安装、旧版升级备份、文件被占用后的回滚、禁用状态保留、重新启用和不兼容加载器识别。包内的 Windows x64 MCP 在模拟管道就绪前保持端口关闭，就绪后完成带令牌的 MCP 握手，关闭管道后退出并释放端口。
- 首轮候选包通过 ZIP 完整性和 SHA-256 校验，散列为 `e0c4b8cd691fbe18210ce0825d56f98413e69b272bb8391e55dbcd66968c354b`。当前同名候选包的散列见上一节。
- 按用户要求暂停在真实 FM27 安装前。实机阶段用一个 Windows Codex 客户端和独立单机存档，验收 Steam 启动后自动连接、实际属性读取、确认写入和回读、游戏退出及重开。版本拦截的实机表现与真实存档的写入仍待验证。

## 2026-11-30 FM 原生手柄光标与助教焦点

- Steam Build 26797085、FM27 27.1.1.2511875 的原生 `Global/ToggleVirtualMouse` 绑定 L3。面板随 FM 的 `MouseEmulation` 与 `GamepadFocus` 来回切换。面板在两种模式下都可保持打开。焦点模式屏蔽传给后台的游戏动作，保留原生 L3 切换。关闭时等 A 或 B 松开再释放焦点。手柄移除后归还输入，已连接的另一只手柄不会自动接管助教。
- 旧双摇杆快捷键改为焦点模式下长按 R3 约 0.65 秒。FM 当前已启用的 R3 绑定优先。原生光标用 A 点击助教入口和面板控件。光标停在助教滚动区域时，右摇杆交给该区域。
- Windows FM27 主菜单通过临时 Unity Input System 虚拟手柄验收。短按 R3 未打开，长按打开。L3 在打开的面板内双向切换。肩键切页，B 收起后原生 Submit、Cancel 和 Scroll 恢复启用。记忆页在两种模式下均从滚动位置 0 到 9。移除测试手柄时，另一只设备成为 Unity 的当前手柄，原生动作继续可用，面板焦点已释放。
- Codex-Ubuntu Release 构建 0 警告、0 错误，65/65 项测试通过。验收前后助教配置及 `v040-takeover-test.fm` 的 SHA-256 一致。实体手柄按键未复测。

## 2026-11-30 推荐话题回到对话页

- 当前阶段的推荐话题出现在「对话」末尾，可一键发送并在原页继续问答。「建议」页展示主动建议。「新对话」和切换存档时清理会话消息，推荐话题会按当前上下文刷新。
- Codex-Ubuntu Release 构建 0 警告、0 错误，65/65 项测试通过。Windows 本机安装后核对两个 DLL 的 SHA-256。FM27 27.1.1.2511875 主菜单实测一键发送、DGX 流式回复及完成后的继续选题。「新对话」清理了本次测试消息，三条推荐仍可选。
- 载入独立 `v040-takeover-test.fm` 后，「对话」显示对富川的三条赛前话题，建议页桥接读回 12 张主动建议卡片。验收前后测试存档与助教配置的 SHA-256 一致。此改动基于已发布的 `v0.4.2`，验收使用本机验证构建。

## 2026-11-30 Agent 长回复

- 提交 `4e024e2` 移除了普通对话和 Agent 请求的固定输出预算。旧配置里的 `maxTokens` 自动失效。流式响应按等待新数据的时间判定超时。界面显示流式思考全文，模型返回 `finish_reason: length` 时标记答复截断。
- Codex-Ubuntu Release 构建 0 警告、0 错误，65/65 项测试通过。回归覆盖旧配置、思考开启、分段到达的超时判定和模型截断标记。真实 DGX 接口省略输出预算后返回完整 200 行、2,601 token，结束原因为 `stop`。
- 局域网 Windows 测试机安装 `4e024e2` 并核对两个 DLL 的 SHA-256。FM27 27.1.1.2511875 主菜单的 `/chat` 走实际 Agent 与 DGX，连续返回编号 0001–0400 的全部 400 行（22,399 字符），模型耗时 58,275 ms，`outputTruncated=false`。测试机配置文件的 SHA-256 前后一致。

## 2026-11-30 对话框中文输入退格修复

- FM27 27.1.1.2511875、Steam Build 26797085、Unity 6000.3.18f1-custom 的故障日志显示，原生 `TextEditingUtilities.Backspace` 在删除选区时因 `Substring` 起点越界抛出异常。正式 v0.4.1 在独立副本中重做比赛中选中拼音的操作，未自然重现退出。受控实机探针让选区指向显示的拼音预览、编辑器底层保留较短的已提交文本，复现了同一个原生异常。导致原现场产生该状态的完整操作序列尚未确认。
- 对话框让 Windows IME 处理组合中的退格、删除和回车。普通删除由 Unity 执行，执行前核对光标及选区在编辑器实际文本中的 UTF-16 偏移。发现越界时保留已提交文本、重置选区并拦下当次删除。清空已发送文本或载入建议草稿时重置选区。
- 修复构建基于 `0d831365d63939caa7ea48a507c6702674b55750`。本机 WSL Release 构建 0 警告、0 错误，63/63 项单测通过。独立探针在 FM27 通过 11 项检查，覆盖普通退格、行首、正反选区、Delete、左右选择、含代理对的中文选区、组合期间按键、原生受控异常及修复回归。探针只用于验收。
- 局域网 Windows 测试机加载了无探针构建，核对了两个 DLL 的 SHA-256 与本机产物一致。独立比赛副本中验证了拼音候选、组合中退格、中文上屏发送、模型回包及输出期间继续输入。主动建议能带入草稿，选区回删能编辑已载入草稿，再打开建议时现有草稿得以保留。在同一比赛三次选中 `you'yi` 并退格，选区均清空，游戏进程保持运行，Player.log 无删除越界。助教日志在无探针会话中实际记录了一次选区越界恢复。
- 正式 `v0.4.1` 标签保留于 `ba96904a0251a5f211ec83956f94d4e412c4ff24`。本次没有创建发行版。实机改动限于独立测试副本与测试机的助教 DLL，原 DLL 已按散列备份。

## 2026-11-30 v0.4.1

- Windows 安装、更新和启停脚本共用 Steam 游戏路径探测。常规对话、长密钥和工具流式均使用实机与本地测试接口验证。
- 正式 v0.4.0 与 v0.4.1 候选包在同一 Windows Steam 安装中完成升级前后核对。完成独立副本的 180 天合同阈值复测及严格姓名与 ID 外部查询。实体手柄验收按用户要求跳过，虚拟手柄走 FM27 的 Unity Input System，已回读助教焦点、按键、切页、滚动和归还焦点。
- 详见 [v0.4.1 验收记录](docs/V0_4_1_ACCEPTANCE.md)。本机密钥和模组设置已按原样恢复。所有实机玩法变更限于独立测试副本。


## 2026-11-29 建议页、训练强度与临场换人实机复测

- 主动建议卡片和预设提问移至「建议」。对话保留玩家消息、回复、工具结果和玩家请求生成的提案。实机从已打开的「对话」点有数量标记的「建议」，读到 12 张卡片。点「到对话继续」只带入待发送草稿。建议卡没有出现在对话里。
- 在训练页外确认球队「状况好」（体况档 3）训练强度，原生 EventFmxSetTrainingIntensity 回读普通强度改为一半强度（提案 77cfd34346）。在训练强度页反向恢复普通强度（1c517b6ede）。两次均报告 Applied。
- 从原生「训练强度」页确认侯森（23027077）从自动选出的普通强度改为一半强度（f69a7f7402），再恢复自动（ffa63ae0f8）。回读依赖球员原生强度档位和自动标志。两次均报告 Applied。
- 从全局收件箱读到两条独立报价「梅州客家求租努尔艾力」（消息 1717）及「延边龙鼎求租努尔艾力」（消息 401）。两条均生成报价建议。招募页实机按 ID 23328907 命中素帕乔克的 47 项属性。
- 在 2026-02-07 富川对北京国安的独立友谊赛，Agent 调用 get_live_match_state 和 propose_match_substitution 创建 dd765b9674。01:57 确认由张玉宁（23221070）换下法比奥·阿布雷乌（90022932），读回 PendingInGame，剩余 15 次。进球后按 FM27 的原生提示保留该换人，05:22 复查返回 Applied，槽位 10 为张玉宁、实时阵容读回为 true，剩余 14 次。复查提交次数为 0。
- 比赛底栏的 PlayersList5 和 PlayersListSmall 均按原生比赛球员槽位识别。换人后的 Person.UniqueId 子绑定可能暂时为空，改用本队原生 PersonReference.Index 与稳定 ID 的映射验证球员。
- F8 在运行中的 FM27 实测可打开及收起助教。远程拖动未复现位置持久化，保留原交互。合同 ISO 到期日可在测试副本读取，跨阈值规则有自动化覆盖。合同跨阈值的实机场景和从未加载过的外部数据库 ID 查询仍待验证。测试过程中不保存比赛，测试文件的 SHA-256 与接手时相同。
- 部署无探针的 eea8eff 构建到 Windows 后重新载入测试副本。Agent 调用 get_training_overview 及 propose_squad_or_training_action，确认球队「状况好」修改（345d422ba9）并恢复（28c9fee3c6），均回读 Applied。测试副本保持暂停推进，球员训练仍为自动，球队体况档 3 已恢复普通强度。
- 重启后在原生战术上下文中独立生成「青训重点观察 · 卢同赟」，球员 ID 2000533061，建议类型 GlobalYouthWatch，由已配置模型生成。
- WSL Release 构建 0 警告、0 错误，59/59 项测试通过。Windows 验收探针仅编入本机测试构建，正常 Release 构建使用原有入口。

## 2026-11-29 建议页空白和卡片按钮

- 在主菜单打开并收起助教后载入测试副本。旧构建收起时有 4 条未读，打开后变为 0 条，复现了玩家报告。聊天上下文第一次刷新时会误清空已按新存档接收的建议。
- 建议列表改由实际存档分支管理。聊天切档刷新沿用该分支已经收到的卡片。修复后按同一顺序复测，打开前后的 8 条建议 ID 完全一致，8 张卡片均渲染，未读变为 0。
- 每张卡片增加「到对话继续」。在 FM27 实机点击后进入对话并带入该建议的追问草稿，既有待发送输入会保留。带提案的卡片保留「确认并应用」。
- 测试副本战术页通过原生事件将消息标为未读，读回 24 条，触发 `GlobalInboxImportant`。修复消息中的实体链接解码后，完整显示「北京国安训练报告」「梅州客家求租努尔艾力」「张稀哲生病」等主题。

## 2026-11-29 全局周训练与主动建议验收

- 在 `v040-takeover-test.fm` 的战术页使用 `CalendarReference.WeeksOverview` 和原生日历日期上下文读取 7 天 21 个训练课次。比赛、旅途、恢复和休息保留原生槽位与锁定状态。训练总览对照同样返回 21 条。
- 全局伤病通过 `Person.CurrentInjury` 读到实际诊断和回归预估。停赛记录展示原生剩余天数，缺失的赛事、原因和场次保留未知。外租通过球员的租借合同与报告列表读回租期和报告评语。
- 修复只含周标签时训练页主动建议无法触发的问题。FM27 原生导航进入训练总览后，检测到 `TrainingCalendar` 并自然生成 `OnScreenTraining`。从非训练页实测收到伤病建议。

- 在非训练页确认修改 2026-02-10 第 2 课次，原生卡片编辑、选课、提交后返回 `Applied`，全局与训练页读回「传球风格」。独立复测在同一进程内再次改动并改回「进攻组织」。2 月 11 日比赛时段的提案返回 `Rejected`、0 步提交。
- Release 构建 0 警告、0 错误，56/56 测试通过。已移除可直接写角色的旧诊断路由，角色试验走确认流程。
- 外部球员、球员数据库和职员招募均已实机触发建议。外部球员档案的默认绑定缺少 ID，显式读取 `Person.UniqueId` 后可用同一球员的原生全知档案，阿尔穆兹·阿里回读 13 项隐藏属性、14 项位置能力。

## 2026-11-29 AI 助教入口随窗口调整

- 从 `b9a397d` 接续。旧版将 Windows 客户区像素与 Unity 布局单位混用，并对浮层应用固定尺寸上限。浮层现在订阅 FM27 原生文档的尺寸变化，入口贴游戏视口右边，展开后移到面板左边。窗口缩小时限制入口的可见位置，并保留原来保存的拖动位置。未读数字放入入口的点击区域。
- FM27 `27.1.1.2511875` 实机将 Windows 游戏窗口从 836×1541 缩到 836×767，Unity 视口从 1024×1848 变为 1024×900。收起时入口右侧间距为 0，点击可展开。缩短后的面板底部保留 8 个 Unity 布局单位，输入框可见。
- 在独立测试副本 `v040-takeover-test.fm` 中，点入口上的琥珀数字「1」成功打开面板，对话页仍显示 1 条未读。窗口横向调整后，Unity 视口由 1024×900 变为 1053×768，展开的入口仍紧贴面板左边。再次最大化后，面板和游戏右侧均完整可见。
- 当前远程桌面自动化未能触发 `F8` 切换和拖动位置保存。保留原有快捷键和拖动交互，窗口缩放与点击有实机回读。
- WSL Release 构建 0 警告、0 错误，55/55 测试通过。本机部署时核对 Core 和 Plugin DLL 的 SHA-256 与构建产物一致。

## 2026-11-29 个人临场微调直写

- 找到 `targetPlayerIndex=-1` 的原因：原生个人微调事件接收绑定树里的 `PersonReference`，前一版合成的是 `MatchPlayerReference`。现从比赛底栏取得原始 `PersonReference`，同时核对场上槽位与球员 ID，再经原生事件写入。提交前重新核对存档、比赛指纹、当前球员和适用位置，拒绝重复启用或取消。回读缺少同一名球员或原生队列时报告 `Unverified`。
- 在 FM27 `27.1.1.2511875` 的独立测试副本 `v040-takeover-test.fm` 中实测富川对北京国安。DGX 按实时阵容给林良铭（ID `23232280`、槽位 `9`）生成「简单至上」提案。02:45 确认后回读 `PendingInGame / Apply / 9`，03:25 进入 `Active / 9`，03:35 从助教面板确认停用并回读 `PendingInGame / Remove / 9`，09:10 回读 `Applied`，待生效与已生效列表均为空，复查未重复发送事件。全程无需打开原生微调菜单。
- 带严格回读校验的构建复测了同一动作：01:24 入队，02:30 回读槽位 `9` 已生效，02:41 提交停用。比赛随后进球，FM27 弹出「这粒进球后照常进行微调吗」，点「是」后于 02:51 回读 `Applied`，两条列表均为空。
- 恢复 `propose_player_tweak`。Release 构建 0 警告、0 错误，55/55 测试通过。回归覆盖按槽位和 ID 暂存、拒绝错误槽位、重复启用、实时阵容不可用及换人后的过期提案。
- 复测复用旧对话时，DGX 曾有一次回复声称已暂存，但工具调用记录和待确认列表均无新提案。使用测试副本的新对话重新生成后，启用与停用均实际调用了 `get_live_match_state` 和 `propose_player_tweak`。
- 继续补齐免切页训练日历和伤停／外租详情。

## 2026-11-29 接手核对

- 接手基线为 `origin/main` 的 `e0df3db`，接手时本地工作树干净。`v0.4.0` 在本机验证，远端最近的版本标签为 `v0.3.0`。
- 使用 Orange Pi Mihomo 恢复 NuGet 漏洞元数据访问，清除全知诊断中的编译警告。Release 构建 0 警告、0 错误，55/55 测试通过。Windows FM27 版本为 `27.1.1.2511875`（Steam Build `26797085`）。临时探针已移到 BepInEx 的 `Fm27V040Probe.disabled`，部署前的正式 DLL 备份于 `Fm27AiAssistant.pre-takeover`。
- 实机点击「IGE 隐藏数据」与「保存配置」，核对磁盘配置先写入 `false`、再恢复为原来的 `true`，两次保存均保留已配置的 API 密钥。阶段性实机试验使用 `v030-acceptance-A.fm` 的本地副本 `v040-takeover-test.fm`。
- 在测试副本将受伤的张稀哲从替补阵容撤下后开赛。DGX 调用 `get_live_match_state` 和 `propose_player_tweak`，耗时 11.854 秒。3:30 暂停后在助教内确认林良铭（ID `23232280`、槽位 `9`）的「简单至上」。日志显示执行器使用合成的 `MatchPlayerReference`，游戏待生效队列返回 `targetPlayerIndex=-1`，助教报告 `Unverified`。同场通过 FM27 原生个人菜单点同一项，回读 `targetPlayerIndex=9`，在原生菜单取消后该条目消失。
- 已移除 Agent 的个人临场微调写入工具，执行前校验也会拒绝既有待确认提案。`get_live_match_state` 仍提供原生个人微调的可用项和状态。下一步对照原生按钮如何构造 `TargetPlayer`，在准确完成启用、比赛中生效和取消回读后再恢复直写。训练日历免切页和伤停／外租详情仍待补齐。
- 代码提交 `0acefb3` 已推送并核对 `origin/main`。部署后两份 DLL 的 SHA-256 均与构建产物一致。FM27 重启加载 `0.4.0`，`/agent/tools` 返回 16 项，保留 `get_live_match_state` 与 `propose_live_tweak`，个人微调写入不再注册。已核对原始验收存档与本轮副本的游戏存档文件均未写入试验进度。

## 2026-11-29 v0.4.0 前一轮交接

### 状态速览

- **版本**：`0.4.0`（`Directory.Build.props`、`Plugin.cs`、`AssistantSession`、`ReleaseUpdater` 已统一）。
- **代码提交**：`8e2de79`，已推送 `origin/main`；工作树干净，远端 SHA 已核对一致。
- **构建/测试**：`dotnet build Fm27AiAssistant.slnx -c Release` 成功，0 代码警告/0 错误；`dotnet test ... -c Release --no-build` **54/54 通过**（41 项旧测试 + 13 项 `V040AcceptanceTests`）。
- **本机已部署**：`Fm27AiAssistant.Plugin.dll` 已同步到 `D:\SteamLibrary\steamapps\common\Football Manager 27\BepInEx\plugins\Fm27AiAssistant\`，FM27 当前加载的是 `0.4.0`。
- **测试存档**：`v030-acceptance-A.fm`（北京国安，游戏日期 `2026-02-07`，分支键 `v030-acceptance-a-fm-9e2e6acf6af7`）；当前停在富川 vs 北京国安的赛前阵容选择界面。该存档有「张稀哲受伤，无法出场」的阵容提示；最后实机把 AML 槽位 9 的角色从 `Winger` 改为 `Inside Forward`（仅内存未保存，若不想保留请勿保存该存档，或改回 `Winger`）。

### 已实现并实机验证

1. **IGE 全知档案与开关**
   - `get_player_detail` 按需读取 `SI.Bindable.PersonReference`；使用 `(SaveBranchKey, PlayerId, CurrentDate)` 短期缓存，分支/日期变化自动隔离。
   - IGE 开启时张玉宁实机返回 **47 项显性属性、13 项隐藏属性、14 项位置能力**，精确 `CA=111`、`PA=129`，`Consistency=13`、`ImportantMatches=13`、`InjuryProneness=12`。
   - 设置页新增 **「IGE 隐藏数据：开 / 关」**（`AssistantConfig.EnableIgeReads`，默认开）。关闭后同一球员仍返回 47 项显性 + 14 项位置能力，隐藏属性 0 项、CA/PA 为空，`igeReadsEnabled=false` / `igeDataAvailable=false`；无 IGE 用户自动降级。
   - 未启用 IGE 时隐藏属性记录仍返回 `0`，当前实现把 0 视为“未知”并跳过，不展示虚假的 `0/20`。
   - 实机验证命令：`/diagnostics/omniscient?player=张玉宁`、`/diagnostics/person-raw?player=张玉宁`；开关验证也可用 `POST /config` 设置 `enableIgeReads`。
   - **注意**：设置页开关已实机可见且可切换；配置接口开/关已验证。UI 的「保存配置」按钮在自动化点击下未确认落盘，接手时请手动点一次“保存配置”确认（或直接用 `/config` 接口）。

2. **全局免切页预警**
   - `GameSnapshot.Alerts` 已接入：未读收件箱/门户计数、伤病名单（3 人）、停赛名单（4 人）、外租（8 人）、青训重点观察（1 人）、DOF 招募目标、债务/贷款（4 条）、青年招募天数、可训练人数、自定义训练名称。
   - 新增 `get_inbox_and_alerts`；`get_training_overview`、`get_scouting_and_registration`、`get_staff_and_finances` 在缺少页面数据时返回结构化 `navigationHint`（`screen`/`action`/`message`/`silentNavigation=false`），不静默切页。
   - 实机 `/diagnostics/alerts` 已返回上述名单；伤病描述、停赛原因/剩余场次、外租报告等详情字段仍有部分为空（见“未完成”）。

3. **免切页原生角色直写**
   - `ApplyPreMatchRole` 写入原生 `PositionRole` 绑定（`Boolean` + `InPossession` + `TeamSelectionIndex` 上下文），写入前先预绑定一帧；实机将 AML 槽位 9 从 `Winger` 改为 `Inside Forward`：
     - `/proposals/confirm` 返回 **`Applied`**
     - before=`Winger`，after=`Inside Forward`
     - `/snapshot` 回读槽位 9 为 `Inside Forward`
     - 比赛准备界面的战术板显示「内锋」。
   - 原可见下拉保留为兜底。

4. **主动建议 UI（已实机逐项验证）**
   - 第 4 个 **「建议」页签**：主动建议持久保留、可逐条忽略、带提案可直接确认/回读/取消。
   - 聊天页顶部未读横幅「● N 条主动建议待查看 / 查看建议」；拉手独立琥珀数字徽章（`1–99+`）。
   - 实机验证：未读 1 条时聊天页显示横幅、页签显示「建议 1」；点击「查看建议」后未读清零，建议页签显示卡片；再触发后页签显示「建议 (4)」。
   - 抽屉根因已修复：助手创建自己的 `Fm27AiAssistantOverlayDocument`（高 `sortingOrder`）并限制在可见窗口范围；四个页签「对话 / 建议 / 记忆 / 设置」完整可见，设置页可见「IGE 隐藏数据：开/关」。

5. **诊断接口**
   - `/diagnostics/omniscient`、`/diagnostics/person-raw`、`/diagnostics/alerts`、`/diagnostics/screen-context`、`/diagnostics/role-options`、`/diagnostics/role-write`、`/diagnostics/role-event`、`/diagnostics/calendar`、`/diagnostics/ui-documents`。
   - 用于实机核对属性/隐藏属性/角色码/日历/UIDocument 排序；不需要开助手 UI。

### 未完成 / 已知缺口（接手优先处理）

1. **个人临场微调 `TogglePlayerTacticalTweak` 实机未闭环**
   - 代码已改为 `TargetPlayer` 优先复用 `MatchPlayerReference`（`TacticalPositionsMatchInformation`），其次合成 `MatchPlayerReference`，最后回退 `sbyte/byte/int`；回读要求 `targetPlayerIndex == slotIndex`。
   - 当前测试存档赛前提示「张稀哲受伤无法出场」，比赛未开始，尚未完成比赛内真实写入/回读。修复阵容后开赛，用 `propose_player_tweak`（如 `KeepItSimple`，AML 槽位 9 林良铭）验证 `PendingInGame`/`Active` 与取消。

2. **免切页训练日历课次未打通**
   - `Human.TrainingCalendar.TrainingScheduleWeek.*`、`NextTrainingScheduleWeek.*`、`CustomTrainingSchedule.CalendarWeek.*` 在当前实机均返回空；只有 `Human.CustomTrainingSchedule.Name`（如「自训1」）可读。
   - 目前训练课次依赖训练页 UI，并返回 `navigationHint`。需要补探正确的日历上下文（`CalendarReference` 可能需要 `Date/Month` 上下文或 `TrainingSchedules/TrainingSessions` 列表）。

3. **伤病/停赛/外租详情字段部分为空**
   - 已拿到姓名/ID/人数；`DisplayString`、`ActiveBanReason`、`LoanReportComments` 等字段当前多数为空或返回列表占位。需要按 `InjuryListItemReference`、`ActiveBanReference`、`LoanReportReference` 的实际属性继续补探（资料见 `fm-cli` data-model）。

4. **团队训练 `TeamTrainingChangeEvent` 免切页直写未做**
   - 当前仍走原生训练编辑器 + 可见控件；符合“未 100% 实机闭环不向 Agent 开放”的红线，但 WP3 计划中的免切页团队训练仍未实现。

5. **设置页“保存配置”按钮自动化点击未确认落盘**
   - 手动点一次即可确认；配置接口已验证。

### 本机环境与操作入口

- WSL 开发目录：`/home/pangzixiang/projects/fm27-ai-assistant`。
- FM27：`D:\SteamLibrary\steamapps\common\Football Manager 27`，`27.1.1.2511875`，Unity `6000.3.18f1-custom`，中文界面；Steam AppID `4530370`。
- 部署：关闭 FM27 后执行 `scripts/deploy-plugin.ps1`（WSL 路径用 `\\wsl.localhost\Codex-Ubuntu\...`）。
- 构建/测试：
  ```bash
  dotnet build Fm27AiAssistant.slnx -c Release
  dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release --no-build
  ```
- 本机 HTTP 诊断：`http://127.0.0.1:5727/`（仅 Windows 宿主可访问；WSL 内 curl 可能不通，用 `powershell.exe Invoke-WebRequest`）。
- **Windows-MCP**：本机已安装 `C:\Users\pangzixiang\.local\bin\windows-mcp.exe`。为实机点击/截图，本次临时启动了 `serve --transport streamable-http --host 127.0.0.1 --port 8765 --control`，并用 `.local/win-mcp-call.ps1` 调用。屏幕为 **3840×2160**，对 1920×1080 截图做点击时坐标需 **×2**；AI 拉手本体在截图右侧约 `(1180, 620)`，实际点击约 `(2360,1240)`，不要点徽章（徽章 `pickingMode=Ignore`，会穿透到游戏）。
- 当前 FM27 已启动并加载测试存档；如后续关闭，重新启动后需手动载入 `v030-acceptance-A.fm`。

### 建议接手顺序

1. 先确认设置页「IGE 隐藏数据」开关与保存落盘，保持默认开。
2. 修复赛前阵容（张稀哲受伤），开始比赛，验证个人 `KeepItSimple` 微调写入/回读/取消。
3. 补探训练日历 `CalendarReference` 上下文；若无法免切页，保留 `navigationHint` 并明确告知玩家。
4. 补伤病/停赛/外租详情字段。
5. 全量跑 `dotnet build` + `dotnet test`，更新 `CHANGELOG.md`/`ACCEPTANCE_CHECKLIST.md` 后按需打包发布。

## 2026-11-29 v0.4.0 实机探测与迭代交接方案落盘（待接手执行）

- 已完成 FM27 `27.1.1.2511875` 实机只读探测（原始报告已存档至 `.local/v040-probe-report.txt`，不入库），并落盘经用户确认的 `v0.4.0` 完整方案：[docs/V0_4_0_OMNISCIENT_AND_DIRECT_OPS_PLAN.md](docs/V0_4_0_OMNISCIENT_AND_DIRECT_OPS_PLAN.md)（基线 `v0.3.0` / `beb096b`）。
- **已确认产品决策**：
  1. 统一采用**全知模式**（无需保留「真实球探 / 全知」切换开关），全程走 FM27 原生 `SI.Bindable` / `FM.UI` 绑定层，零裸内存偏移扫描；
  2. 能通过原生事件（`FM.UI.RoleOptionEvent`、`ToggleTacticalTweakEvent`、`TeamTrainingChangeEvent` 等）直连写入的动作**免切页直接应用**；**仅在确有必要且无法绕开页面控件时**，按需提供基于 `OpenSubtabEvent` / `OpenPanelEvent` 的「点一下才跳」兜底（已探测 47 个 `PanelID` 存于 `.local/v040-probe-report.txt`，绝不静默抢切）。
- **关键实机探测结果（未切页、无 IGE DLC）**：
  - `FM.UI.PersonReference` 共暴露 `1,302` 项属性，免切页实测返回非空：**全部 40+ 项显性属性**（`AttributeFinishing` 等）、**全部 13 项隐藏属性**（`Consistency`、`ImportantMatches`、`InjuryProneness`、`Dirtiness`、`Versatility`、`AttributeProfessionalism`/`Ambition`/`Pressure`/`Loyalty`/`Adaptability`/`Temperament`/`Sportsmanship`/`Controversy`）、**15 项位置熟练度**、`PerceivedPotentialAbility`、`Fatigue`、`OverallInjuryRisk`、`Personality`、`BestRole`、`BestOOPRole`、`TransferValueRange`；（`PlayerCurrentAbility`/`PlayerPotentialAbility`/`IGE.*` 在未购 IGE DLC 时返回空，开启 IGE 时自动兼容读取）。
  - 免切页全局根实测非空：`Human.TrainingCalendar`、`Human.CustomTrainingSchedule`、`Human.NumberUnreadMessages`、`Human.HumanPortalUnreadMessages`、`Human.Team.CurrentInjuryList`（3）、`Human.Team.AllCompsActiveBans`（4）、`Human.Team.PlayersAvailableForTraining`（23）、`Human.Team.NextSquadRegistration`、`Human.Club.PlayersOutOnLoan`（8）、`Human.Club.DevelopmentPlayersOnesToWatch`（1）、`Human.Club.PlayerTargetsList`、`Human.Club.DofTransferTargets`、`Human.Club.DebtsAndLoansData`（4）。
- **接手下一步**：直接按 [docs/V0_4_0_OMNISCIENT_AND_DIRECT_OPS_PLAN.md](docs/V0_4_0_OMNISCIENT_AND_DIRECT_OPS_PLAN.md) 的 **WP1–WP5** 开工（WP1 首步先解码 `Attribute*` / `Consistency` 等 `DynamicReference` 的内部数值字段）。
- **本机环境清理提示**：一次性只读探测插件 `D:\SteamLibrary\steamapps\common\Football Manager 27\BepInEx\plugins\Fm27V040Probe\` 因探测结束时 FM27 正在运行而被文件锁占用，已挂起退出后自动清理（或关闭 FM27 后手动删除该子目录即可）；正式 `Fm27AiAssistant` `v0.3.0` DLL 已同步且未受任何改动。

## 2026-11-29 v0.3.0 实现、FM27 27.1.1 实机验收与发布

- **接手背景**：接手 Codex 线程 `01a22456-57f1-7ed2-a37e-c33a473a1fdc`（此前已完成 WP1–WP3 主体代码与 41 项测试并在交接前触发额度上限），补齐 WP4 招募页可见表读回与个人微调执行器、清理 `Plugin.cs` 临时探针钩子、修复实机发现的 4 处细节，并在 FM27 `27.1.1.2511875` 完成全链路实机验收。
- **核心交付（WP1–WP5）**：
  1. **WP1 全局 `AGENTS.md` + 本档双层偏好**：`GlobalPreferencesStore`、`SaveMemoryDocument.SaveNotesMarkdown`、`PromptBuilder` 显式写入意图护栏与本档优先覆盖规则、`get_save_memory` / `update_save_memory(scope="global"|"save")` 与 `AssistantSession` 偏好 API；实机在主菜单、`v030-acceptance-A.fm` 与 `v030-acceptance-B.fm` 验证主菜单写全局、本档覆盖全局、双分支零泄漏与磁盘手动编辑 `AGENTS.md` 即时生效。
  2. **WP2 第 2 页签（「存档记忆」）修复与卡片化重构**：重写 `BuildMemoryTab` / `RenderMemory` 为垂直三行录入区（作用域分段按钮 + 可折叠 `AGENTS.md` 原文编辑器）+ 深色 5 卡片视图（每条规则带「编辑 / ×」按钮），新增 `/preferences/global` 与 `/preferences/delete`；实机截屏定位并修复了加载存档态下 `_prefKeyField` `flexGrow` 导致纵向压扁的问题，复测 540px 主菜单与存档态均零挤压、零重叠、零空白。
  3. **WP3 全阶段主动建议推送与一键确认浮条**：新增 `ProactiveModels`、`ProactiveTriggerEngine`、`ProactiveAdvisorService`（默认 `ProactiveAdviceMode="all"`、`ProactiveThinkingMode="off"`、去重/冷却/离线规则兜底）、右侧拉手未读琥珀徽章 `●N`、340px 悬停暂停轻量浮条（12s 自动收起、原地一键确认应用）、设置页开关及 `/proactive/*` 诊断接口；实机比赛日验证自动捕捉 `MatchDugoutHint` + 诊断触发 `MatchFatigueDrop`、`PressLessAggressively` 一键确认返回 `PendingInGame`、取消返回 `Applied`、过时指纹返回 `Stale`、`off` 模式立即静音。
  4. **WP4 实机读回扩展与安全边界**：
     - 实机已验证并启用：`GameMatchPlayback` 底部球员条实时读回（`HasLiveLineupReadback`、`SubsRemaining`、实时体能、红黄牌）、个人/团队微调读回拆分（`ActivePlayerTweaks` / `PendingPlayerTweaks`）、球员数据库与职员数据库可见表读回（含省略号前缀匹配、`.playertable`/`.nonplayertable` 精确区分、位置掩码解码与 `MultiColumnListView` 同行文字单元格保留）。
     - 严格遵守安全红线（未 100% 实机闭环不向 Agent 开放）：`TogglePlayerTacticalTweak` 实机已可入队至 `pendingPlayerTweaks` 但 `TargetPlayer` 原生槽位映射尚返回 `-1`，`MakeMatchSubstitution` 需独立球员菜单行派发器，`ApplyPreMatchRole` 在 `27.1.1` 战术页实际走 `TacticRoleMenuModule` / `RoleOptionEvent`；后续版本可围绕这三项补齐原生事件映射并实机闭环后再开放给 Agent。
  5. **WP5 验收、打包与发布**：`Directory.Build.props`、`Plugin.cs`、`AssistantSession.cs`、`ReleaseUpdater.cs` 统一为 `0.3.0`，更新 [CHANGELOG.md](CHANGELOG.md)、[README.md](README.md)、[README.en.md](README.en.md) 与 [docs/ACCEPTANCE_CHECKLIST.md](docs/ACCEPTANCE_CHECKLIST.md)；WSL 下 `dotnet build Fm27AiAssistant.slnx -c Release` 0 警告 0 错误、**41/41 单元测试全绿**，执行 `./scripts/package-release.sh` 生成 `v0.3.0` 发行包与 `SHA256SUMS.txt` 并提交推送至 `origin/main`。
- **本机后续提示**：最后 3 行招募页小修复（`.playertable` 点前缀、位置位掩码解码、职员同行 Y 坐标文字抓取）已编入 `src/Fm27AiAssistant.Plugin/bin/Release/net6.0/Fm27AiAssistant.Plugin.dll`；因验收结束时未强关当前运行中的 FM27，下次关闭 FM27 后执行 `scripts/deploy-plugin.ps1` 即可同步最新 DLL。

## 2026-11-29 v0.3.0 迭代规划落盘（已完成执行）

- 已完成 `v0.3.0` 需求确认、代码根因调研与多 Agent 交接方案落盘：[docs/V0_3_0_ITERATION_PLAN.md](docs/V0_3_0_ITERATION_PLAN.md)（基线 `v0.2.0` / `382f66e`）。
- 涵盖 4 大核心任务与 **WP1–WP5** 分包边界：
  1. **WP1**：全局偏好 `%LOCALAPPDATA%\FM27AiAssistant\AGENTS.md` + 当前档偏好双层读写与 Agent 工具（冲突时本档优先）；
  2. **WP2**：彻底修复第 2 个 Tab（「存档记忆 / Memory」）横向挤压、空白屏与视觉层级问题，升级为全局/本档双卡片管理 + `AGENTS.md` 原文编辑；
  3. **WP3**：主动建议推送引擎（**默认全阶段 `all`**：比赛日事件 + 赛前伤停/双赛周/赛后复盘）与拉手红点 + 轻量浮条一键确认应用；
  4. **WP4–WP5**：赛中个人微调/换人/赛前角色写入与招募页读回扩展、≥ 10 项新增单元测试、FM27 `27.1.1` 实机验收与 `v0.3.0` 发布。
- 接手 Agent 可直接按 [docs/V0_3_0_ITERATION_PLAN.md](docs/V0_3_0_ITERATION_PLAN.md) 启动 **WP1–WP5**。

## 2026-11-29 v0.2.0 发行：游戏内 ReAct Agent、15 工具、6 双语技能、3 页签内联确认卡与全量实机验收

- 版本号统一升级至 `0.2.0`（[Directory.Build.props](Directory.Build.props)、[Plugin.cs](src/Fm27AiAssistant.Plugin/Plugin.cs)、[AssistantSession.cs](src/Fm27AiAssistant.Core/Orchestration/AssistantSession.cs)、[ReleaseUpdater.cs](src/Fm27AiAssistant.Core/Updates/ReleaseUpdater.cs)），更新 [CHANGELOG.md](CHANGELOG.md)、[README.md](README.md) 与 [README.en.md](README.en.md)。
- 本地已通过 `./scripts/package-release.sh` 构建 0 警告 0 错误、22/22 单元测试全绿，生成 `FM27AiAssistant-v0.2.0-win-x64-full.zip`、`FM27AiAssistant-v0.2.0-plugin-only.zip` 与 `SHA256SUMS.txt`，同步部署 `0.2.0` DLL 至本机 FM27 插件目录并发布 GitHub Release `v0.2.0`。

## 2026-11-28 – 2026-11-29 游戏内 Agent（WP1–WP5）与完整实机验收

- 以 `1766544` 为基线。Core 与 Plugin 保持 `net6.0`，测试运行于 WSL 的 `net10.0`。Agent 默认使用 OpenAI SSE 流式并行工具调用，最多执行 6 轮，比赛中最多 4 轮；支持 `legacy` 兼容模式，并在 `auto` 下按 URL 与模型缓存不支持 `tools` 的接口。
- 15 个工具与 6 个双语内置技能已接入会话，玩家可在 `%LOCALAPPDATA%\FM27AiAssistant\skills` 下通过 Markdown 扩展；抽屉顶栏精简为「对话」「存档记忆」「模型设置」三页签，提案工具只暂存动作，训练与比赛写入由玩家在对话内联确认卡片确认后执行；存档记忆按 FM27 实际加载的文件识别。
- 在 `27.1.1.2511875` 与 `t t-北京国安.fm` 实机核对三页签、并行工具胶囊、轻量头（冷读 `9.11 ms` / 预热约 `0.35 ms`）与逐项答复：战术页读回 11 名首发位置与两套角色、9 名替补、下场对手富川及 8 场日程；张玉宁 ID `23221070`，合同到期 `2028-12-31`，约定出场时间常规先发，训练附加重点「无」。
- 使用同俱乐部两个独立测试副本 `t t-北京国安-agent-A.fm` 与 `t t-北京国安-agent-B.fm` 完成首版全部验收项实机验证（详见 [docs/ACCEPTANCE_CHECKLIST.md](docs/ACCEPTANCE_CHECKLIST.md)）：
  - **分支 A**：比分 0–0 漂移到 1–0 后旧临场提案返回 `Stale`（0 步提交）；赛后读回富川 5–1 北京国安、6 粒进球、换人与 xG `2.17–1.46`；张玉宁个人训练附加重点「无 → 把握机会」返回 `Applied` 且原生页一致；保存重启后分支记忆完整恢复。
  - **分支 B**：与分支 A 切换确认记忆与状态完全隔离；团队训练将 `2026-02-10` 第 2 课次（`slotIndex=1`）从「进攻组织 → 传球风格」返回 `Applied` 且原生训练日历回读一致；比赛第 3 分钟启用 `PressLessAggressively` 返回 `PendingInGame`、第 4 分钟生效转入 `Active`，随后确认取消并在第 7 分钟停用、`/proposals/recheck` 回读确认 `Applied`（`Active=[] Pending=[]`）。
- 实机联调顺带修复两处 FM27 `27.1.1` 运行时绑定问题：`GameStateReader.NormalizeTweakId` 按 `byte` 与泛型 `Enum.IsDefined` 解析 `FM.UI.TacticalTweak`（避免激活微调后 `/snapshot` 抛出 `ArgumentException`），以及 `TacticPendingTweakOps` 优先读取原生字段 `TacticTweakPendingOpKind`（`0=None / 1=Apply / 2=Remove`）。
- WSL 验证命令：`dotnet build Fm27AiAssistant.slnx -c Release` 与 `dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release --no-build`，0 警告 0 错误，**22/22 测试通过**（含 2 项真实 DGX 调用）。
- **本机后续提示**：最后一次 `TacticTweakPendingOpKind` 修复已编入 `src/Fm27AiAssistant.Plugin/bin/Release/net6.0/Fm27AiAssistant.Plugin.dll`，因实机验收结束后未强关玩家当前运行中的 FM27，下次关闭 FM27 后执行 `scripts/deploy-plugin.ps1` 即可同步最新 DLL。

## 2026-11-28 基线增强（全局绑定、向导自动化、四层上下文、对话内联确认卡）与 Agent 重构交接

- **当前定位与交接入口**：本轮已将所有核心读回、向导自动化、流式 UI、四层上下文管理与对话内联确认卡全部落地并通过编译与 15/15 自动化测试；下一阶段的 **游戏内原生 Agent（15 工具 Tool Calling + 6 内置/本地可扩展 Skills + 移除「预览与确认」页签精简为 3 页签）** 完整重构规范已落盘至 **[docs/AGENT_ARCHITECTURE_PLAN.md](docs/AGENT_ARCHITECTURE_PLAN.md)**，新接手 Agent 可直接按文档中的 **WP1–WP5** 开展重构。
- **DGX Tool Calling 实测确认**：已实测本机局域网 DGX（`http://192.168.1.123:18002/v1`，模型 `DeepSeek-V4.1-Flash-1017`）原生支持 OpenAI 流式并行 `tool_calls`（单轮 < 1s 并行返回 `get_tactics` + `get_next_opponent`）。
- **本轮新增与修复（全部已编译 `0 Warning / 0 Error`，`dotnet test` 15/15 通过）**：
  1. **FM27 `27.1.1` 全局绑定读取与字段补全**（[BindingAccess.cs](src/Fm27AiAssistant.Plugin/Runtime/BindingAccess.cs)、[GameStateReader.cs](src/Fm27AiAssistant.Plugin/Runtime/GameStateReader.cs)、[Fm27GameGateway.cs](src/Fm27AiAssistant.Plugin/Runtime/Fm27GameGateway.cs)）：
     - 新增 `TrySetNode`、`TryCopyNode`、`TrySetIntNode`、`TryReadOrBindString`、`TryPullList`、`TryGetDynamicProperty`、50,000 节点 BFS 树遍历、CJK 零宽空格 `\u200b` 清洗、伤病负体能映射 `null` 及首次绑定 2 轮 220ms 预热。
     - 跨界面全局读回 `Human.Team.Players`（27 名真实球员 + 27 份个人训练）、`Human.Team.Tactic`（11 首发 + 9 替补，自动将 FM27 位置位掩码解码为 `GK/DR/DCR/...`，并从战术页 `SIDropdown` 与 `Position` 节点抓回并缓存本地化有球/无球角色名）、`Human.Team.NextFixture.TeamOpponent`（常用阵型、预期风格、主帅、威胁评估、近况、头号射手/最高评分及友谊赛无球探报告说明）、`Human.Team.LastFixture`、`Human.Club` 预算与 `Human.Team.StaffAllList` + 三大部门编制缺口。
  2. **玩家确认后的游戏内向导自动化**（[ActionModels.cs](src/Fm27AiAssistant.Core/Models/ActionModels.cs)、[GameActionExecutor.cs](src/Fm27AiAssistant.Plugin/Runtime/GameActionExecutor.cs)、[LocalHttpBridge.cs](src/Fm27AiAssistant.Plugin/Bridge/LocalHttpBridge.cs)）：
     - 新增 `InitializeTacticAndLineup`（自动走完 3 步 FM27 战术创建向导 + `EventFmxQuickPick` + 回读；已在 `t t-北京国安.fm` 实机验收通过，建成 `积极进取4-3-3 后腰 拉边 - 控制球权` 11 首发 + 9 替补）与 `InitializeSetPieces`（自动走完 6 步定位球向导；实机验收通过）；新增 `ApplyIndividualTraining` 实机 `SIDropdown` 执行器。
  3. **实时 SSE 流式思考、Markdown 排版与对话内联确认卡**（[OpenAiCompatibleLlmClient.cs](src/Fm27AiAssistant.Core/Llm/OpenAiCompatibleLlmClient.cs)、[InGameAssistantUi.cs](src/Fm27AiAssistant.Plugin/UI/InGameAssistantUi.cs)）：
     - 支持 `stream: true` 实时展示 `reasoning_content` 思考流与答复流、完成态折叠思考块、原生 Markdown 表格/标题/引用渲染、宽屏/标准切换（`740px`/`540px`）、7px 细滚动条、自动滚底、防挤压 Flexbox 锁定、Enter 发送及修复 `TrickleDown` 拦截导致输入框无法打字的问题。
     - 对话气泡底部直接渲染交互式 **「✓ 确认并应用 / 回读核对 / 取消」** 内联提案卡片（无需切标签页即可原地执行并展示实机回读）。
  4. **四层上下文管理架构**（[MemoryModels.cs](src/Fm27AiAssistant.Core/Models/MemoryModels.cs)、[DomainAnalysisModels.cs](src/Fm27AiAssistant.Core/Models/DomainAnalysisModels.cs)、[PromptBuilder.cs](src/Fm27AiAssistant.Core/Domain/PromptBuilder.cs)、[SaveMemoryStore.cs](src/Fm27AiAssistant.Core/Memory/SaveMemoryStore.cs)、[AssistantSession.cs](src/Fm27AiAssistant.Core/Orchestration/AssistantSession.cs)）：
     - Layer 1：按 `LiveMatch`/`PreMatch`/`Training`/`Personnel`/`PostMatch`/`General` 动态裁剪快照，且赛前上下文已补齐全部替补席与对手基础情报；
     - Layer 2：单条历史压缩（去表格/提案块、500 字上限）、总预算 2400 字控制、跨日期/跨阶段 `[历史节点]` 标记；
     - Layer 3：对话内「新对话 / New Chat」（`POST /chat/reset`，保留偏好/方案/跟踪）+ 实时上下文 token/聚焦预算条（`GET /context/stats`）；
     - Layer 4：活跃对话达 6 轮（12 条消息）自动后台 `thinkingMode=off` 滚动压缩摘要（已在 `t t-北京国安.fm` 实机触发并验证 `hasRollingSummary: true`）。
- **FM27 实机状态与剩余事项**：
  - 本机测试存档 `t t-北京国安.fm` 当前已保存至 `2026-02-07` 赛前（客场友谊赛对阵 `富川`）。注：最新编译出的 DLL（含位置/角色解码、替补/对手补全与对话内联确认卡）已通过本机构建与 15/15 单测，尚未重启部署进正在运行的 `fm.exe`（部署前请先提醒玩家 `Ctrl+S`）。
  - **接手 Agent 下一步**：直接按 [docs/AGENT_ARCHITECTURE_PLAN.md](docs/AGENT_ARCHITECTURE_PLAN.md) 的 **WP1–WP5** 实现游戏内 Agent（15 工具 + 6 内置/本地可扩展 Skills + 移除冗余的「预览与确认」标签页精简为 3 页签），完成后部署到 FM27 实机并一并收尾 `docs/ACCEPTANCE_CHECKLIST.md` 中的验收项 3、4、6（赛后时间线）与 7（双分支隔离）。

## 2026-11-28 v0.1.1：完整中英文支持、对话框内推荐卡片与游戏内检查/一键更新

- **GitHub 公开仓库与发行**：`https://github.com/pangzixiang/fm27-ai-assistant`（`main` + Tag/Release `v0.1.1`）。
- **新增与改动**：
  - 全程序完整双语（`Auto` 自动跟随 FM27 显示语言 / `中文` / `English`）：[AssistantLanguage.cs](src/Fm27AiAssistant.Core/Localization/AssistantLanguage.cs)、[PromptBuilder.cs](src/Fm27AiAssistant.Core/Domain/PromptBuilder.cs)、[StagePromptRecommender.cs](src/Fm27AiAssistant.Core/Domain/StagePromptRecommender.cs)、[OpenAiCompatibleLlmClient.cs](src/Fm27AiAssistant.Core/Llm/OpenAiCompatibleLlmClient.cs)、[InGameAssistantUi.cs](src/Fm27AiAssistant.Plugin/UI/InGameAssistantUi.cs)，在设置页切换语言即时生效无需重启；新增英文版 [README.en.md](README.en.md) 并与 [README.md](README.md) 互链。
  - 推荐对话移至对话框（`_chatScroll`）内部作为整行可点击卡片展示，点击即发送开始对话。
  - 新增游戏内检查更新与安全一键更新（[ReleaseUpdater.cs](src/Fm27AiAssistant.Core/Updates/ReleaseUpdater.cs)、`GET /update/check`、`POST /update/apply`）：自动下载 `plugin-only.zip` 并校验 `SHA256SUMS.txt`，采用非破坏性后台脚本在玩家正常保存退出 FM27 后自动备份旧版并完成替换；同时提供独立升级脚本 [scripts/update.ps1](scripts/update.ps1) 并打包进 Release。

## 2026-11-28 开源仓库发布、版本管理与 v0.1.0 Release 打包

- **GitHub 公开仓库**：`https://github.com/pangzixiang/fm27-ai-assistant`（分支 `main`，标签 `v0.1.0`）。
- **新增文件**：[LICENSE](LICENSE)（MIT）、[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)（BepInEx LGPL-2.1、`fm-cli` MIT、`FootballManagerMCP` MIT 致谢）、[CHANGELOG.md](CHANGELOG.md)、[.github/workflows/ci.yml](.github/workflows/ci.yml)、[scripts/install.ps1](scripts/install.ps1)、[scripts/package-release.sh](scripts/package-release.sh)，并完善 [README.md](README.md) 与 [Directory.Build.props](Directory.Build.props) 统一版本号。
- **发行产物（GitHub Release `v0.1.0`）**：
  - `FM27AiAssistant-v0.1.0-win-x64-full.zip`（内置 BepInEx `6.0.0-be.791` + 插件 + 一键 `install.ps1` / `disable-mod.ps1` / `enable-mod.ps1`，普通玩家免编译安装）
  - `FM27AiAssistant-v0.1.0-plugin-only.zip`（仅插件升级包）
  - `SHA256SUMS.txt`

## 2026-11-28 按阶段动态推荐对话（数量可配、点击即聊）

- **改动文件**：[StagePromptRecommender.cs](src/Fm27AiAssistant.Core/Domain/StagePromptRecommender.cs)、[AssistantConfig.cs](src/Fm27AiAssistant.Core/Config/AssistantConfig.cs)、[AssistantSession.cs](src/Fm27AiAssistant.Core/Orchestration/AssistantSession.cs)、[InGameAssistantUi.cs](src/Fm27AiAssistant.Plugin/UI/InGameAssistantUi.cs)、[LocalHttpBridge.cs](src/Fm27AiAssistant.Plugin/Bridge/LocalHttpBridge.cs)、[AcceptanceSuiteTests.cs](tests/Fm27AiAssistant.Core.Tests/AcceptanceSuiteTests.cs)。
- **完成内容**：
  - 新增 `StagePromptRecommender`，依据实时 `GameSnapshot` 与分存档记忆自动识别 6 类游戏阶段（主菜单、赛前备战、临场指挥、赛后复盘、双赛周训练、日常管理与备战），结合真实俱乐部名、对手、比分/分钟、已启用微调与跟踪事项生成推荐对话。
  - 在「模型设置」新增 `推荐对话数量 (0-8)`（`AssistantConfig.RecommendedPromptCount`，默认 `3`，设为 `0` 隐藏推荐区），保存后即时生效。
  - 「对话」页顶部改为动态推荐区，显示当前阶段名称与对应数量的可点击按钮，点击任意推荐立即发送并开始对话；新增 `GET /recommendations` 核验接口。
- **验证**：`dotnet build Fm27AiAssistant.slnx -c Release` 0 警告 0 错误，`dotnet test -c Release` **9/9 通过**；FM27 实机部署并核验 `GET http://127.0.0.1:5727/recommendations` 与游戏内「对话」页挂载正常。

## 2026-11-28 右侧贴边可拖拽拉手与 FM27 实体链接文本清洗

- **改动文件**：[AssistantConfig.cs](src/Fm27AiAssistant.Core/Config/AssistantConfig.cs)、[BindingAccess.cs](src/Fm27AiAssistant.Plugin/Runtime/BindingAccess.cs)、[InGameAssistantUi.cs](src/Fm27AiAssistant.Plugin/UI/InGameAssistantUi.cs)。
- **完成内容**：
  - 入口按钮由顶栏悬浮改为**窗口最右侧贴边竖向拉手**（`28×96`，默认垂直居中，完全避开 FM27 顶栏与「继续」按钮）；支持按住上下拖拽并持久化 `HandleTopPx` 到本机 `config.json`，点击展开/收起抽屉（抽屉从 `top: 54` 以下展开，不遮挡顶栏），仍保留 `F8` 快捷键。
  - 修复 `BindingAccess.CleanRichText` 清洗 FM27 实机存档字符串中的 `\u0001<base64>\u0002<可见名>\u0001` 实体链接头（此前实测读回 `北京国安` 存档时俱乐部名与教练名带该前缀）。
- **验证**：`dotnet build Fm27AiAssistant.slnx -c Release` 0 警告 0 错误，`dotnet test -c Release` 8/8 通过；FM27 实机部署并核验 `/health` 返回 `handle=(996,543 28x96)`、`fontApplied=True`；本机已存在测试存档 `t t-北京国安.fm`，下一步载入该存档继续跑通验收项 2–7。

## 2026-11-28 交互打磨：思考模式选择、通用测试连接与 API Key 密码遮罩

- **改动文件**：[AssistantConfig.cs](src/Fm27AiAssistant.Core/Config/AssistantConfig.cs)、[DomainAnalysisModels.cs](src/Fm27AiAssistant.Core/Models/DomainAnalysisModels.cs)、[OpenAiCompatibleLlmClient.cs](src/Fm27AiAssistant.Core/Llm/OpenAiCompatibleLlmClient.cs)、[AssistantSession.cs](src/Fm27AiAssistant.Core/Orchestration/AssistantSession.cs)、[InGameAssistantUi.cs](src/Fm27AiAssistant.Plugin/UI/InGameAssistantUi.cs)、[AcceptanceSuiteTests.cs](tests/Fm27AiAssistant.Core.Tests/AcceptanceSuiteTests.cs)。
- **完成内容**：
  - 模型设置页按钮由「测试 DGX 连接」改为通用「测试连接」；`API Key` 框在已设置密钥时自动显示 `*` 密码遮罩字符，不再留空。
  - 新增四档思考模式（`关闭` / `低` / `高` / `极高`，映射 `off` / `low` / `high` / `max` 与 `reasoning_effort` + `chat_template_kwargs`）：模型设置页可保存默认思考模式，对话页输入框上方可按单轮即时切换思考模式。
  - 顶栏按钮移至 `right: 14` 不再贴近 FM27「退出」按钮，所有输入框统一为暗色主题。
- **验证**：`dotnet build Fm27AiAssistant.slnx -c Release`（0 警告、0 错误），`dotnet test -c Release` 8/8 通过；FM27 实机部署并截屏复核「对话」与「模型设置」两页签显示正常，`/chat` 实测 `thinkingMode: "low"` 端到端返回正常（`2450 ms`）。

## 2026-11-28 首版架构实现、单元测试、DGX 实连与 FM27 实机启动验收

- **分支与提交**：`main` 分支（首次完整提交见本轮交接后 `git log -n 1`；当前仓库未配置 Git `origin` 远端，待用户指定远端后再推送并核对远端 SHA）。
- **目标环境核对**：
  - 本机 Steam 版 FM27 安装于 `D:\SteamLibrary\steamapps\common\Football Manager 27`（AppID `4530370`，Steam Build `26797085`，实机运行版本 `27.1.1.2511875`，Unity `6000.3.18f1-custom`，界面语言 `schinese` / `chinese`）。
  - 本机 WSL Ubuntu 24.04 已安装 `.NET SDK 10.0.115`；FM27 目录已安装 BepInEx `6.0.0-be.791`（IL2CPP win-x64）并首次启动生成 182 个 `27.1.1` IL2CPP 互操作程序集。
  - 局域网 DGX OpenAI 兼容接口：`http://192.168.1.123:18002/v1`，实测可用模型 `DeepSeek-V4.1-Flash-1017`；本机 Windows 受保护配置文件已生成在 `C:\Users\pangzixiang\AppData\Local\FM27AiAssistant\config.json`（不入库、密钥不回显）。

### 本轮改动与涉及文件

1. **核心领域库 `src/Fm27AiAssistant.Core`（`.NET 6.0`，零 Unity 依赖）**：
   - `Config/AssistantConfig.cs`：可配置 DGX/OpenAI 兼容 API 地址、模型、密钥（脱敏）、超时、思考开关及环境变量覆盖，原子落盘至 `%LOCALAPPDATA%\FM27AiAssistant\config.json`。
   - `Models/GameContextModels.cs`、`ActionModels.cs`、`DomainAnalysisModels.cs`、`MemoryModels.cs`：完整建模存档分支指纹（`SaveBranchKey`）、赛前/临场/训练/球探/职员/青训外租续约/赛后报告上下文及提案回读契约。
   - `Llm/ILlmClient.cs`、`OpenAiCompatibleLlmClient.cs`：对接 DGX 与兼容模型，测量端到端延迟；接口离线或超时返回结构化错误，不阻塞 FM27。
   - `Memory/SaveMemoryStore.cs`：按 `SaveBranchKey` 独立落盘各存档分支的执教偏好、已确认方案、已应用操作、待确认提案和青训/外租/续约跟踪。
   - `Domain/DomainAnalyzers.cs`、`PromptBuilder.cs`、`ProposalParser.cs`：覆盖全部 8 项首版能力（赛前对手缺失数据标注与健康/资格预警、临场微调冲突检查与取消提案构建、双赛周比赛/恢复/锁定时段冲突拦截、球探遮蔽属性区间与职员文字粒度保留、赛后统一时间线与并发事件标记、青训/外租/合同自动提取、结构化 `fm27-proposals` 解析）。
   - `Actions/IGameGateway.cs`、`ActionExecutionEngine.cs`：执行前校验存档分支、比赛状态指纹（比分/阵容/页面漂移返回 `Stale` 并提示重生成）、球员资格、训练时段冲突；多步失败立即停止余项并回读（`PartialStopped`）；切换类动作返回 `Unverified` 时下次重试先回读防重复翻转。
   - `Orchestration/AssistantSession.cs`：串联上下文刷新、DGX 问答、离线降级、提案暂存/确认/回读/取消和分存档记忆持久化。
2. **BepInEx 6 IL2CPP 插件 `src/Fm27AiAssistant.Plugin`（`.NET 6.0`）**：
   - `Plugin.cs`、`Runtime/MainThreadDispatcher.cs`、`BindingAccess.cs`、`GameStateReader.cs`、`GameActionExecutor.cs`、`Fm27GameGateway.cs`：基于 `SI.Bindable`、FNV-1a `PathKey`、`EventSubsystem`、`UIEventQueue` 与 `FM.Match` 读取实时状态并执行 `FM.UI.ToggleTacticalTweakEvent`（启停）、`TacticTeamSelectionDropdown` 选人及绑定属性写入+延迟回读。
   - `UI/InGameAssistantUi.cs`：FM27 原生 Unity UI Toolkit 面板，自动择优挂载全屏 `MainUIDocument` 并继承 FM27 实时中文字体，提供顶栏入口按钮 `AI 助教 (F8)`、`F8` 快捷键、`KeyDownEvent` 防穿透保护及「对话」「预览与确认」「存档记忆」「模型设置」四页签。
   - `Bridge/LocalHttpBridge.cs`：仅监听 `http://127.0.0.1:5727/` 的本机核验与诊断 API（`/health`、`/snapshot`、`/config`、`/llm/test`、`/chat`、`/proposals/*`、`/memory`、`/ui/*`）。
3. **测试、脚本与文档**：
   - `tests/Fm27AiAssistant.Core.Tests/AcceptanceSuiteTests.cs`：覆盖 PLAN.md 全部 7 项验收条件的 7 组单元测试 + 1 组局域网 DGX 实连集成测试。
   - `scripts/deploy-plugin.ps1`、`disable-mod.ps1`、`enable-mod.ps1`、`verify-live.py`。
   - `docs/ACTIONS_AND_DATA.md`、`docs/ACCEPTANCE_CHECKLIST.md`、`README.md`、`.env.example`、`Directory.Build.props`、`Fm27AiAssistant.slnx`。

### 已运行的检查与实机结果

- **编译**：`dotnet build Fm27AiAssistant.slnx -c Release` — **0 警告、0 错误**。
- **自动化测试**：`dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release` — **8/8 通过**（含 `LiveDgxIntegrationSmokeTest_WhenLocalKeyAvailable` 实连 DGX 通过）。
- **FM27 实机加载与原生入口（已验证）**：
  - 部署 `Fm27AiAssistant.Plugin.dll` 与 `Fm27AiAssistant.Core.dll` 至 `D:\SteamLibrary\steamapps\common\Football Manager 27\BepInEx\plugins\Fm27AiAssistant\`。
  - Steam 启动 FM27，`BepInEx/LogOutput.log` 零报错加载 `FM27 AI Assistant 0.1.0`。
  - 原生 UI Toolkit 面板成功挂载到全屏 `MainUIDocument` / `UIHighlighting`，自动识别并绑定 FM27 原生中文字体 `FM27-Asset:NotoSansSC-Regular SDF`（三层字形回退：实机中文 `TextElement` -> FM27 已加载 CJK `FontAsset` -> Windows 微软雅黑动态 SDF），截屏实测全部中文显示清晰无方块，顶栏按钮定位 `right: 14` 不与 FM27 原生按钮重叠，输入框为暗色主题。
- **游戏进程内 DGX 实连问答（已验证）**：
  - `GET http://127.0.0.1:5727/llm/test` 返回 `reachable: true`，耗时 **`26 ms`**，模型 `DeepSeek-V4.1-Flash-1017`。
  - `POST http://127.0.0.1:5727/chat` 返回 `success: true`，端到端耗时 **`2769 ms`**，模型准确引用了实机读回的 `27.1.1.2511875`、`chinese`、`MainMenu` 状态。
- **禁用模组与恢复（已验证）**：
  - 将 `winhttp.dll` 与 `doorstop_config.ini` 改名为 `.disabled` 后重启 FM27，`fm.exe`（PID `35100`）纯净启动正常、`127.0.0.1:5727` 未运行；随后已恢复启用模组文件供下次测试直接启动。

### 技术阻塞与待完成实机项

- **单机测试存档缺失**：目前 `C:\Users\pangzixiang\Documents\Sports Interactive\Football Manager 27\games\` 中仅有 `config.xml`，尚未创建任何 `.fm` 单机测试存档，因此以下需在**载入存档/进入比赛后**才能触发的实机验收项尚未在真实存档中跑完：
  1. 验收项 2：赛前战术页有球/无球阵型、职责、首发/替补写入与回读，以及开球后真实首发一致性核对。
  2. 验收项 3：进入比赛日画面（例如第 65 分钟领先且体能下降），实测 `ToggleTacticalTweakEvent`（如 `EaseOffPressing`）返回 `PendingInGame` / `Applied` / `Unverified`、比分或阵容变化触发 `Stale` 重生成、以及取消微调实际停用。
  3. 验收项 4：一周双赛训练页核对比赛/恢复时段保留、写入至少 1 项团队课表与 1 项个人训练并在原生日历和球员训练页回读。
  4. 验收项 5：在真实存档的球探与职员页面核对未充分侦察候选的属性区间字段和文字粒度职员字段绑定（若 `GameStateReader.ReadScouting` / `ReadStaff` / `ReadTraining` 在真实界面节点名与 `27.1.1` 存在差异，需用实机绑定树按 `docs/ACTIONS_AND_DATA.md` 补齐精确路径）。
  5. 验收项 6 & 7（存档分支隔离）：同一俱乐部另存为两个 `.fm` 分支存档，实测赛后报告时间线关联、青训/外租/续约跨重启带回，以及双分支偏好与待确认动作隔离。

### 下一步

1. 在 Windows 上打开 FM27 创建一个单机测试存档（建议选一家顶级联赛俱乐部并另存一份分支存档 `branch-A.fm` / `branch-B.fm`）。
2. 启动 FM27 载入测试存档后，用游戏内 `AI 助教 (F8)` 面板及 `python3 scripts/verify-live.py --open-ui --test-llm` 核对 `/snapshot` 中真实存档的 `club`、`tactic`、`squad`、`training`、`scouting`、`staff` 绑定字段，按实机节点补强 `GameStateReader.cs` 与 `GameActionExecutor.cs` 的赛前角色/训练写入路径。
3. 逐项跑通验收项 2–7 并将实机证据（含延迟、读写前后状态、回读结果）补记至 `docs/ACCEPTANCE_CHECKLIST.md` 与 `HANDOFF.md`。
4. 待用户指定 Git 远端仓库后，配置 `origin` 并推送核对远端 SHA。

## 2026-11-28 项目初始化

已建立独立工作目录，导入完整首版方案和社区集成调研。实现与实机验收待接手。

- 开发目录 `/home/pangzixiang/projects/fm27-ai-assistant`
- 本机此前确认 Steam 版 FM27 已安装，观察到的 Build ID 为 `26797085`。接手时核对当前版本和语言。
- 交付范围见 [PLAN.md](PLAN.md)。第一步是在一个单机测试存档上，验证游戏内入口、DGX 对话、用户确认、一次原生战术微调以及游戏回读。全部首版功能按方案验收。
- 选型证据见 [RESEARCH.md](RESEARCH.md)。本地 Git 以 `main` 为初始分支，远端使用用户指定的仓库。
