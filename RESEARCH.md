# FM27 集成调研

临场助教的首要验证是从比赛画面取得足够信息，再把玩家确认的一项调整应用到正确的比赛。赛前和赛后可利用更新较慢的数据，把战术、人员、训练和复盘串起来。

# 游戏内入口的证据

- **Sports Interactive 的公开支持。** 截至 2026 年 11 月 28 日，已核对 FM27 官方界面说明、两个编辑器、Steam 工坊和 27.1.1 公告。书签、快捷键及可换板块使用现有界面。工坊提供联赛与数据、战术、日程、视图、筛选和候选名单。两个编辑器用于修改数据库或存档数据。官方公开资料尚未给出可注册游戏内聊天面板、配置模型并调用临场动作的接口。Sports Interactive 表示无法为未获许可的社区改动提供官方支持。 [FM27 界面自定义说明](https://www.footballmanager.com/fm27/features/fm27-clearer-interface-smoother-navigation) · [Steam 工坊](https://steamcommunity.com/app/4530370/workshop/) · [赛前编辑器](https://support.sega.com/hc/en-us/articles/52324155452945-How-To) · [游戏内编辑器](https://store.steampowered.com/app/4530440/) · [27.1.1 更新](https://store.steampowered.com/news/app/4530370/view/681893370842317884) · [Sports Interactive 社区负责人回复](https://www.reddit.com/r/footballmanagergames/comments/1wnb9km/comment/pbl8eaf/)

- **FM LLM 0.30.24。** 作者展示了中文游戏内聊天、谈判填表，以及在游戏偏好填写 API 地址、模型和密钥的能力。它提供原生交互参考。局域网 DGX 连接、比赛动作、公开源码和可扩展接口均待核实。 [FM LLM 版本说明](https://fm.juyiba.com/cn/) · [作者发布说明](https://sortitoutsi.net/content/78633/fm-llm-for-fm27-type-to-players-agents-and-clubs-in-game-windows-beta)

- **Training Assistant。** FM Season Hub 展示了在训练日历一周一周批准计划后写入游戏的流程。它说明确认后应用可以在训练场景中实现，赛中 Tactical Tweaks 的调用和结果恢复需要独立验证。 [Training Assistant 作者发布说明](https://www.patreon.com/fmsh/posts/new-plugin-for-174679774)

- **The Director 0.72.0。** 作者展示了 FM27 顶栏的足球总监面板，可针对存档的阵容和招募对话，并明确支持 OpenAI 兼容模型接口。它提供游戏内入口及自选模型的参考，赛中战术应用和可复用源码尚待确认。 [The Director 作者发布说明](https://sortitoutsi.net/content/78228/the-director-a-director-of-football-you-can-talk-to-fm27-windows-and-mac?page=2)

- **fm-cli v0.9.5。** MIT 开源社区项目提供 Windows x64 版本，手册记录赛中开启和停用团队或球员 Tactical Tweaks，以及调整等待下一次比赛中断的情况。它是赛中数据和动作的候选参考，现有交互在终端。主分支文档另描述 OpenAI 兼容模型，固定发行版的手册尚无该段说明。复用代码和与游戏集成各自核对适用条件。 [源代码和许可证](https://github.com/farukkavlak/fm-cli) · [v0.9.5 比赛手册](https://github.com/farukkavlak/fm-cli/blob/v0.9.5/docs/MANUAL.md#6-match-day) · [主分支模型说明](https://github.com/farukkavlak/fm-cli/blob/main/docs/MANUAL.md#smart-mode)

**原生临场流程。** 现有作者资料分别证实了游戏内可配置模型的对话界面和赛中战术微调的技术先例。还需在目标版本验证两者能否组成游戏内聊天、预览、玩家确认、应用和回读的完整流程。

# FM27 可利用的数据和入口

- **比赛画面。** FM27 的 Tactical Tweaks 在比赛日画面提供降低逼抢、边锋换边等原生动作。多个指令可由一次微调触发，部分选项互斥，取消选中会停用该微调。教练席也会提示对手战术变化。 [Sports Interactive 战术与比赛数据说明](https://www.footballmanager.com/fm27/features/fm27-tactical-tweaks-and-match-engine-upgrades)

- **实时比赛上下文。** 原生助教需要取得当前比分、分钟、场上阵容、体能、黄牌和对手变阵提示，并给每条证据记录比赛时刻。全场累计数据用于说明整体趋势，最近几分钟的判断需要对应时间段的数据。目标版本可读字段和更新时机仍待核实。

- **赛前可复用模板。** FM27 工坊有战术、训练计划、视图、筛选器和候选名单。社区项目已展示将生成的 `.fmf` 战术和训练周表加载到 FM27。目标版本应验证有球与无球阵型、角色、指令以及训练时段能否完整导入，再决定把哪些设置列为可应用。 [FM27 Steam 工坊](https://steamcommunity.com/app/4530370/workshop/) · [FM Tactic Generator 作者发布说明](https://sortitoutsi.net/content/78471/fm-tactic-generator?page=6)

- **球队和球探数据。** Sports Interactive 社区负责人表示 FM27 暂无球员数据导出的计划。社区有对本地存档副本的只读方案，但已登记的布局和字段依版本而定，适合作为赛程、训练日历及赛后分析的候选来源。球探报告中的未知值保留原有区间，在看到职员属性描述时使用能够观察到的粒度。 [Sports Interactive 社区负责人 AMA](https://www.reddit.com/r/footballmanagergames/comments/1woz6xm/summary_for_ama_on_fm27_user_interface_and/) · [fmsave 作者的字段与版本说明](https://github.com/rhiever/fmsave/blob/main/README.md)

- **确认后应用。** 原生助教需要提交当前比赛支持的一项 Tactical Tweak 并回读游戏反馈。可接受的游戏内扩展入口、目标版本兼容性和动作权限是这条路径的前置条件。

## 赛前战术与阵容

- **原生战术的约束。** FM27 可准备最多三套战术，球员在有球与无球时的角色适配、对手信息和熟练度都会影响战术效能。赛前方案需同时检查两套职责，也要解释新打法与已熟练打法之间的取舍。 [FM27 战术效能攻略](https://www.footballmanager.com/the-dugout/tactical-effectiveness-understanding-fm27s-key-new-feature)

- **已有战术和首发。** fm-cli v0.9.5 的手册记录了读取当前阵型、风格、心态、角色和效能，以及修改有球或无球角色、调整首发和替补、更新部分团队及个人指令。从空白创建整套战术、切换战术槽、载入 `.fmf` 和完整写入两套阵型，需另找可验证的方式。 [fm-cli v0.9.5 赛前手册](https://github.com/farukkavlak/fm-cli/blob/v0.9.5/docs/MANUAL.md#5-tactics-and-training)

- **切换战术与写入阵型。** MCPFM 的较早 FM27 版本文档有切换战术槽、改有球与无球阵型、设置首发和逐项核对的先例。作者记录换阵型可能重新排列球员并重置角色、各战术槽共享选人。目标版本需要重新验证这些行为。确认页面应展示实际影响，并在阵型应用后核对角色和名单。 [MCPFM 作者战术流程](https://github.com/FootballManagerMCP/FootballManagerMCP/blob/main/skills/fm-tactical-analysis/SKILL.md#5-set-a-tactic-up-in-the-game) · [版本限制](https://github.com/FootballManagerMCP/FootballManagerMCP#known-limits)

# 首版功能

| 功能 | 玩家可以怎么用 |
| --- | --- |
| 赛前对手情报与预案 | 汇总对手有球及无球阵型、近期比赛证据和可利用区域。给出首发、替补顺序，以及领先、落后时的调整预案。 |
| 临场监控与调整 | 当体能下降、对手变阵或某一侧持续受压时，解释原因并给出少量动作。列出目标球员、适用条件和应继续观察的数据。 |
| 赛后复盘 | 把应用过的调整和之后的进攻、失球机会及换人放在同一时间线上。对同时发生的事件标记影响，给出下场要验证的假设。 |
| 轮换、训练与负荷 | 按未来赛程、球员可用状态和训练负荷，安排恢复、备战、轮换和个人训练。举例说，一周双赛时比较保留备战课和改成恢复课的代价。 |
| 球员适配与引援 | 分开看球员在有球、无球时的角色要求，结合球探报告、转会费、工资、报名资格和队内替代者给出短名单。列出需要继续侦察的项目。 |
| 职员配置 | 先定位教练训练分类、球探覆盖、分析及医疗的缺口，再按能力、预算和岗位职责比较候选，并建议分工。 |
| 青训、外租与续约 | 跟进青年球员的角色训练和实际出场，根据外租表现及一线队位置缺口提出回收、续租或续约的复查时间。 |
| 执教风格与存档记忆 | 记住每个存档的战术偏好、训练取舍和你接受过的建议，下次问答延续相同目标。 |

FM27 的战术效能已经把战术理解、球员能力、球员认同和下场比赛情报带入训练、战术与招募界面。助教可以用这组游戏数据解释同一球员为什么适合某个角色，以及换战术后怎样调整训练。 [Sports Interactive 训练与战术效能说明](https://www.footballmanager.com/fm27/features/fm27-training-and-tactical-effectiveness)

## 训练、人员与复盘的验证依据

- **双赛周训练。** fm-cli v0.9.5 作者手册列出周训练时段、同一球队的课表复制与粘贴，以及个人训练重点、位置和角色等能力。Training Assistant 展示了批准周计划后写入原生日历。目标版本需要验证两场比赛及恢复时段是否保留、至少一项团队课表和一项个人训练能否写入并回读，以及职员委托时游戏实际允许的操作。 [fm-cli v0.9.5 训练手册](https://github.com/farukkavlak/fm-cli/blob/v0.9.5/docs/MANUAL.md#5-tactics-and-training) · [Training Assistant 作者说明](https://www.patreon.com/fmsh/posts/new-plugin-for-174679774) · [FM27 训练官方说明](https://www.footballmanager.com/fm27/features/fm27-training-and-tactical-effectiveness)

- **球探和职员。** 版本手册有球探报告、目标筛选、预算、职员和教练分工查询的先例。FM27 的球探遮蔽会影响能看到的属性。27.1.1 公告把职员数字与文字属性切换列为待测试的后续功能。验收使用一位未充分球探的候选和一位属性以文字呈现的职员，核对建议能回到实际角色、信息区间和未知项。 [fm-cli 引援与职员手册](https://github.com/farukkavlak/fm-cli/blob/v0.9.5/docs/MANUAL.md#8-transfers-and-contracts) · [FM27 球探说明](https://www.footballmanager.com/the-dugout/top-tips-starting-your-first-fm27-save) · [27.1.1 更新](https://store.steampowered.com/news/app/4530370/view/681893370842317884)

- **复盘、青训和存档记忆。** 以实际赛后报告和游戏可见的 Data Hub 数据核对事件记录，标出同时发生的换人和红牌。FM27 的外租月报、球员职业记录和合同时间提供发展跟踪的依据。用同一俱乐部的两个存档分支验证历史建议、训练结果、外租出场和续约提示的归属。 [FM27 报告与 Data Hub](https://www.footballmanager.com/fm27/features/fm27-2d-match-engine-game-editor-and-deeper-world-upgrades) · [fm-cli 版本手册](https://github.com/farukkavlak/fm-cli/blob/v0.9.5/docs/MANUAL.md)

# 临场应用的首个验证场景

选一项可取消的原生微调，例如第 65 分钟领先、球员体能下降时启用降低逼抢。用目标版本的说明展示本次将改变哪些团队指令，你确认后，助教先核对比赛、比分和该开关的当前状态。应用后回读，区分游戏显示的待生效和已生效。取消是另一项可确认操作。

本机已确认安装 Windows Steam 版 FM27，Steam Build 为 `26797085`。测试时核对 FM27 实际版本和语言，记录模型答复延迟及动作进入待生效、已生效的条件。

在测试存档检查比赛状态变化、暂停、弹窗和切换比赛页面。如果比分或赛况发生关键变化，先重新取数再提出调整。应用状态暂时无法确认时，先核对原动作结果，以免再次提交反转开关。
