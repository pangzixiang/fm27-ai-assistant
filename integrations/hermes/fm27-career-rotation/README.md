# FM27 Hermes 集成

这里是独立轮换方案。已启用[助教站 PostgreSQL 续接](../../career-archive/README.md#自动续接)的会话请移出本钩子并替换旧 SOUL 轮换段，避免两个来源同时提交任务。

此包为 Hermes 的 `fm27` profile 提供生涯会话自动轮换和原聊天进度汇报。已用 Hermes Agent v0.23.4（上游 `8fc03744`）验证。轮换钩子调用该版本的网关内部接口。升级 Hermes 后，先用独立会话验证再恢复长时间推进。

## 安装

1. 用发行页同批 `SHA256SUMS.txt` 核对 Hermes ZIP 并解压。
2. 确认已有名为 `fm27` 的 Hermes profile，并且该 profile 能通过 FM27 MCP 回读已载入存档。以下目录均相对于该 profile 的 Hermes home。
3. 把 `fm27-career-rotation/HOOK.yaml` 和 `handler.py` 放入 `hooks/fm27-career-rotation/`。创建 `fm27-rotation/`，让运行 Hermes 的账户能写入，权限设为 `0700`。
4. 将包内 `skills/` 中的四个技能安装到 profile 的 `skills/`。保留已有的生涯记录和实战笔记。
5. 备份 `SOUL.md`，追加 `fm27-career-rotation/SOUL-addendum.md`。如果已有同名章节，按包内内容更新一次。
6. 在 fm27 profile 的 config.yaml 设定 `compression.threshold: 0.80`，在网关空闲时重启以加载钩子。共享网关将已加载的 Python 钩子缓存在进程中，需平滑重启宿主网关，随后核实 `fm27` 已重新提供服务。运行 `hermes -p fm27 sessions refresh-prompts`，使已有会话在下一回合加载新规则。

给 bot 一个明确的终点，例如「继续执教到本月最后一场比赛结束」。它在每场赛后保存和交接，无比赛时每段最多七个游戏日。赛后输入低于 50 万 token 时，网关可在同一会话接下一场，最多连续三场。达到门槛、没有可用的 token 读数或进入无比赛的七日交接点时轮换。每次续接先核对存档与项目状态，再继续原目标。遇到需要玩家决定的事项时，在原聊天汇报并暂停。到达目标或 `objective: null` 停手时，网关只消费交接文件而不再轮换出空会话，保留当前汇报会话供玩家直接查看和回复。

## 交接与排查

网关为每个自动回合生成一个新的 `next_checkpoint_id`，随续接消息给出完整的 JSON 文件路径。Hermes 用 write_file 原子写入、read_file 回读后，首行只需回复 `FM27-HANDOFF READY`。网关从本轮已提交的原始请求取得编号，核对插件、聊天、项目和分支。普通聊天中引用或复制续接消息无法使用 READY。直接发起的首轮和旧版回合仍用 `FM27-HANDOFF <uuid>`。已分配编号时，显式 UUID 必须与本轮一致。

标记独占第一个非空行。支持前导空白、Markdown 加粗、斜体、行内代码、标题或列表、大小写和中英文冒号。引用、正文示例、尾随说明、多个标记和错误编号均不触发。Hermes 仅向钩子传入回复开头的 500 个字符。若旧会话将文件写到项目的同名子目录，仅在配置目录缺少该 UUID 时按上一段续接的项目和存档分支查找。不扫描目录挑选最近文件。

查看该 profile 的 `logs/gateway.log`，搜索 `gateway.fm27_career_rotation`。日志区分格式异常、交接校验失败、已消费、主动停止及队列变化。只有网关记录 `Plugin message injection admitted` 并且新一轮开始执行，才表示已恢复推进。中断、结果未知、有玩家输入或状态阻塞时不自动重试。排查时先看原聊天的最新指令和队列，再比对实机、STATE.json 及交接，避免重复操作。

比赛键保留 FM27 回传名称中的空格和标点，使用最多 100 个可打印字符，首尾须无空格。STATE.json 与交接日期使用安全停点的最新实机回读。

交接 JSON 上限为 64 KiB，项目 STATE.json 上限为 4 MiB，`objective` 硬上限为 4000 字符（建议只保留简洁的原目标、停止条件和授权，不要重复堆叠 `STATE.json`/`BRAIN.md` 细节）。若文件或字段超限，网关日志会记录原因，交接文件会保留。

移除时在空闲期移出钩子，恢复 `SOUL.md` 的相应章节，再重启网关。
