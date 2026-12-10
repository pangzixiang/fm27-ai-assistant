---
name: fm27-career-project
description: 初始化并维护一档一个目录的 Hermes FM27 生涯项目。用于新档开局、切档、恢复自动执教、阶段交接及写入项目状态、进度与复盘。
---

# FM27 生涯项目

## 开局和恢复

1. 用本 profile 的 FM27 MCP `get_status` 确认已载入及 `saveBranchKey`、`clubName`、`currentDate`；用 `get_game_flow_state` 确定阶段和阻塞。只有开展或恢复生涯推进、或玩家要求建立项目时初始化目录。只读临时问答沿用当前上下文；主菜单先按已有授权处理读档，未载入时等待真实分支。
2. 用 `desktop_project(action="list")` 看当前及已有项目，读候选的 `STATE.json`。优先复用已匹配的项目。旧项目的状态落后时查阅进度或判断记录中的已确认分支来历。当前获准建立生涯，且没有对应项目时，在当前 profile 工作区的 `careers/<saveBranchKey>/` 或玩家指定位置执行 `scripts/init_project.py`，再用 `desktop_project(action="create", name="<球队> · <档名或分支>", path="<目录绝对路径>")` 注册并切换本会话。已有项目用 `switch`；工具不可用时沿用已核对的目录，用绝对路径写入。已有旧式项目沿用其目录和历史，按 [项目规则](references/project-layout.md) 渐进整理。
3. 复用项目时重新确认分支、日期和游戏阶段。已知同一生涯的自动 checkpoint、授权另存或换队留在原项目并记录来源；独立新档和测试分支单独建项目。身份不清先核对，回滚时只修正当前快照，并在日志标记失效的后续记录。
4. 读 `GOALS.md`、`STATE.json` 和 `BRAIN.md` 的当前判断，遇阻塞才读 `BUGS.md` 的相关条目。根据实际状态及已授权的自治模式续跑。赛前、临场和赛后调用 `fm27-tactical-coaching` 的流程。

转会窗备战、换阵出现人员缺口或核心球员变动时，加载 `fm27-squad-planning`，比较两阶段职责和队内替代者，更新阵容深度与引援对比。

## 初始化和落盘

初始化脚本只写项目文件。用当前 `get_status` 的 JSON（可从标准输入传入）运行：

```bash
python3 <本技能路径>/scripts/init_project.py --project <目录绝对路径> --status <状态JSON文件>
```

`--status -` 接受标准输入。按需传一个或多个 `--with bugs`、`--with ige`、`--with story` 来创建扩展文件。脚本校验存档身份，重复运行保留现有文件；已匹配的旧项目可以补缺。没有 `STATE.json` 的非空目录按原项目查证，避免把不同生涯归入同一目录。

日常以 [项目规则](references/project-layout.md) 选写入位置。每场按战术技能收取复盘，关键节点先复核工具与存档结果，再写记录和当前状态。日期或阻塞发生逆转时回读一次，沿用真实游戏状态恢复。

## 个人生涯档案

启用个人网页归档的生涯，遇到重要且已明确决定不行动的取舍时（放弃引援、暂缓续约、考虑变阵后维持原阵），当时调用一次 `story_moment(operation="record", tags="career_no_action", title="决定", summary="当时的局面及一句理由", take_screenshot=false)`。使用这次真实的决定和理由。普通查阅无需记录，已发起的操作由工具回执归档。
