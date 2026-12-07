---
name: fm27-tactical-coaching
description: 基于当前 FM27 存档做赛前选人和战术预案、临场决策、赛后复盘及连败诊断。在 Hermes 带队比赛、球员或战术不适配、需要解释战绩或制定下一场调整时使用。
---

# FM27 战术执教

操作流程和确认以 `fm27-mcp-use` 为准，存档经验参考 `fm27-play-notes`。分析请求默认只读取数。沿用玩家已经授权的自治模式，战术分析本身不授予操作权限。

## 赛前

1. 用 `get_status` 确认 `saveBranchKey`、俱乐部和游戏日期。结合 `get_tactics`、`get_squad`、`get_opponent_intel` 和 `get_schedule_and_standings`，核对实际首发、备选球员的伤停与疲劳、对手和主客场。对手报告缺失时，按自身阵容制订预案，标注缺失字段。
2. 分开检查有球与无球的角色适配，优先找影响比赛的一个位置或组合。遇到阵容不适配，再按需用 `get_player_detail` 查相关可见属性。重点看中轴是否连贯、丢球权时有谁补位、能否把球送到射门位置。战术效能与熟练度用于解释取舍，字段缺失时列为未知。
3. 先看该存档已有的赛后记录。用射门、射正、xG 和时间线判断问题更像机会创造不足、机会没转化、防守转换暴露或定位球失守。单场只形成假设。保留当前基线，给出本场一个主要调整、预期信号和回退条件，并准备领先、落后或少一人时的预案。比较社区打法时，先核对两套阵型、职责、阵容与训练熟练度，再决定是否用另一个战术槽试整套打法。

## 临场

- 自治模式下使用 `wait_for_match_event`，沿用默认事件集和 25 秒超时，通常设 `minute_interval=15`、`resume_first=true`、`auto_pause_on_event=true`。逐次传回 `cursorSeq` 给 `since_seq`，遇到 `stage_break` 先处理当前阶段，超时则带光标续等。只读分析用 `get_live_match_state` / `wait_for_match_event(timeout_seconds=0)`。
- 先核对比分、人数、伤病、黄牌、体能、对手提示和实际阵容。进球和黄牌是检查信号。伤病、红牌或明显的局面改变优先处置；其他时候按反复出现的场面选择一项可回读调整。落后时先区分推进太慢、射门机会差、终结波动、被反击压制。提速和耐心组织分别对应不同的原因，以当前场面选择，保留上一做法供回退。
- 球队或球员指令用 `get_tactics(section="instructions")` 的实时选项，再用 `propose_tactic_change`；微调用 `propose_match_tweak(scope="team"|"player")`，换人用 `propose_match_substitution`。检查相关弹窗，再回读本场设置或球员状态。旧版报不支持时以当前阶段、工具结果和已验证的替代操作为依据。记录变更分钟、赛况、理由及回读状态，供赛后核对。调整后优先观察到下一个合理检查点，出现伤病、红牌或明显失衡时提前处理。

## 赛后和笔记

- 比赛由本会话执教时，终场退出前捕获本场事件及已生效操作。退出比赛后，在推进下一场前完成赛后复盘并记录下一场的验证点。玩法要求每场存档时，沿用现有存档顺序。已结束的比赛可直接做只读复盘。
- 用 [赛后复盘](references/post-match-review.md) 匹配赛报、事件与调整，按同一存档积累基线。
- 需要写入或更新 Hermes 长期笔记时，按 [笔记维护规则](references/play-notes-rules.md) 标注证据与适用范围。

战术分析思路参考 [MCPFM 社区技能](https://github.com/FootballManagerMCP/FootballManagerMCP/blob/main/skills/fm-tactical-analysis/SKILL.md) 和 [FM27 官方战术效能说明](https://www.footballmanager.com/the-dugout/tactical-effectiveness-understanding-fm27s-key-new-feature)。
