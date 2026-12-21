# FM27 AI 助教

[English](README.en.md)

给 Windows 上的《Football Manager 27》提供 MCP 工具。你从 Steam 打开游戏，在自己的 Agent 会话里查看赛况、准备调整，经确认后应用并核对游戏中的实际结果。

个人生涯网页可以在关闭游戏后查看赛季战绩、逐场复盘和 AI 决策。[生涯档案与部署说明](integrations/career-archive/README.md)

## v2.3.18

连续为多名球员谈合同时，游戏复用面板也能读到当前球员的 [`playerId`](docs/MCP-2.3.0.md#2318-的合同面板)。确认承诺前仍须核对球员编号和全名。

## v2.3.17

换人从实时 `bench` 选人。替补出场后再被换下，加时也不会重新出现在候选名单里。可以用 [`usedSubstituteIds`](docs/MCP-2.3.0.md#2317-的临场换人) 核对本场已出场的替补。

## v2.3.16

替补上场后，个人临场微调按球员 ID 核对。提交用当前场上槽位，回读用 [`targetPlayerId`](docs/MCP-2.3.0.md#2316-的个人临场微调) 对照实时阵容。原始名单编号 `targetPlayerIndex` 可以大于 10。

## v2.3.15

新建战术时，`style` 选「快速防反」等预设，「积极进取」属于心态。有球和无球阵型分别选择。向导找不到指定选项且核实取消后，会列出该阶段的可选项，保留原战术。详见[战术向导回执](docs/MCP-2.3.0.md#2315-的战术向导)。

## v2.3.14

FM27 `27.2.1.2536568`（Steam 构建 `27314995`）已通过实机验证。助教可以载入单机测试存档、另存为新文件并读回结果。助教站遇到 Denuvo 激活窗口会提示在游戏机上完成激活。

## v2.3.13

查询职员隐藏属性时请同时传职员编号和完整姓名。即使在搜索后切换了页面，插件也会重新定位职员并核对编辑器中的身份、标签和属性值。若返回 `ok=false`，请保留错误原因，先用可见职员资料评估。

## v2.3.12

打开收件箱会等待消息面板加载。处理邮件前核对当前编号、主题和可用操作。若收到 `Stale` 且 `submitted=false`，请刷新当前列表，先核实处理结果。

## v2.3.11

转会报价获接受后，可从原邮件进入合同谈判。保持面板打开，核对球员编号和全名。上场时间按完整选项匹配，「应急替补」和「替补」分开处理。确认承诺后仍需单独审核合同。

## v2.3.10

职员搜索和球员名单把缺少本人编号的姓名放进 `unresolvedNames`。请先用全名复查，确认编号、姓名及对象相符后再操作。工具会拦截 0 或负数的人员编号。

续约请使用名单中的完整姓名或本人编号。两者同时提供时必须一致。会谈中可能有预算顾问发言，签约前请核对会谈报告和当前条款。

## v2.3.9

所有提案在确认后都可返回 `Processing`。用原提案号或请求号查询执行结果，避免重复提交。个人训练会列出更多选项，并标明当前球员无法选择的项目。

## v2.3.8

MCP 文本结果直接显示中文，保留完整的结构化数据和原回执。助教站的自动执教回合可以单独精简工具清单，详见[部署说明](integrations/career-archive/README.md#自动续接)。

## v2.3.7

转会和租借使用独立的原生开价按钮。报价失败时查看原提案和界面提示。Hermes 分开核实联赛主转会窗和杯赛报名期限，并保留引援待办。

## v2.3.6

比赛交接明确区分未提交和等待确认。收件箱等待原生行和按钮就绪，并核对未读数。球员谈话会单独显示金额确认。支持分回合的请求号、按存档遇故障暂停和活跃工单过滤。球员搜索支持分组位置和续页，跨回合复查引援任务。详见 [MCP 接入与回读](docs/MCP-2.3.0.md)。

## v2.3.5

`set_starter` 现在必须同时传 `get_squad` 同一行的 `player_name` 和 `player_id`。定位球主罚排序请按提案编号核对结果。球队会议支持收件箱邀请。Hermes 会逐项上报工具故障并核对工单号。

## v2.3.4

职员聘用和续约分步核对。`propose_club_management` 的 `hire` 和 `renew` 只发起会谈。用 `get_transfers_and_contracts(section="contract_negotiation")` 查看本人、岗位、待遇、反馈和下一步。确认报价后仍需查收件箱和职员表核实入职。

## v2.3.3

积分榜可按赛事展开欧冠等联赛阶段的游戏原生排名。使用 `get_schedule_and_standings` 时，`include_competition_tables=true` 查询本队参加的其他赛事积分榜，`include_league_table=true` 查询国内联赛。

## v2.3.2

官方编辑器按正在编辑的对象、页签和字段类型读写。主教练声望从职员属性下的隐藏属性读取，分为当前、国内、国际三项。网页每次分发新回合前在原聊天中开启空白上下文，历史记录留存。

## v2.3.1

职位中心会翻页核对经理空缺。按日期推进会在结算中请求停下，请核对实际游戏日。私人网站可使用[自动续接](integrations/career-archive/README.md#自动续接)暂停、恢复和查看原因。

## v2.3.0 接入变化

50 个工具名称保持不变。每条新 MCP 会话默认使用 `assisted`。重连后先核对存档，再按玩家授权在同一会话调用 `set_autonomy_policy`。直接推进、加载和保存需要 `supervised` 或 `full_auto`。后者还会自动确认提案。后台读取在支持时传 `allow_navigation=false`。写入失联先查原请求的 `check_proposal`，确认游戏状态后再决定是否继续。详见[使用说明](skills/fm27-mcp-use/SKILL.md)。

## 安装与连接

从 [v2.1.7 发行页](https://github.com/pangzixiang/fm27-ai-assistant/releases/tag/v2.1.7) 下载完整包和校验文件。把 [安装提示](INSTALL.md) 复制给你的 Agent，让它校验安装包并完成安装。

1. 保存并关闭 FM27。用同批 `SHA256SUMS.txt` 核对 `FM27AiAssistant-v2.1.7-win-x64-full.zip`，然后解压。
2. 在解压目录打开 PowerShell，运行 `powershell -ExecutionPolicy Bypass -File .\install.ps1`。自定义 Steam 安装目录可传 `-FM27Dir`。升级同样运行此安装入口，安装器会备份它替换的文件。
3. 从 Steam 正常打开 FM27，载入职业存档。游戏接口就绪时会启动本机 MCP 进程。FM27 退出后，MCP 端口随之关闭。
4. 在你选择的客户端添加 Streamable HTTP MCP，填入 `http://127.0.0.1:5728/mcp` 即可连接。客户端负责模型、项目和会话配置。

启动诊断在 `%LOCALAPPDATA%\FM27AiAssistant\bootstrap.log` 和 `mcp.log`。加载入口按 Steam Build 校验游戏文件指纹，支持 FM27 `27.1.1.2511875`（`26797085`）、`27.2.0.2531741`（`27154886`）和 `27.2.1.2536568`（`27314995`）。遇到未验收版本，加载入口记录原因，FM27 继续启动。关闭游戏后，可用 `disable-mod.ps1` 暂停加载，用 `enable-mod.ps1` 恢复加载。

安装后可把 `BepInEx\fm27-mcp\skills` 下的两个目录导入你选定的客户端项目。首次连接、查询阵容、提案确认与断线重连使用 `fm27-mcp-use`。[使用 Skill](skills/fm27-mcp-use/SKILL.md)

MCP 默认监听所有 IPv4 接口（`0.0.0.0:5728`），同网段的电脑直接填入 `http://<游戏电脑的 IPv4>:5728/mcp` 即可使用整套工具。Windows 防火墙规则、更新或卸载使用 `fm27-mcp-maintenance`。[维护 Skill](skills/fm27-mcp-maintenance/SKILL.md)

Hermes 用户可另外下载发行页的 `FM27AiAssistant-v2.1.7-hermes.zip`，为 `fm27` profile 启用自动换会话和推进期间汇报。见 [Hermes 集成](integrations/hermes/fm27-career-rotation/README.md)。

## 游戏工具

- 按需查询当前存档、阵容与战术、球员档案、实时比赛、训练、对手、赛程、球探、报名、职员、预算和收件箱。游戏内编辑器可提供隐藏字段时，球员档案包含相应数据。
- 提案可覆盖赛前选人、角色、战术或定位球初始化、临场换人和微调，以及球队训练课表和个人训练。`propose_*` 返回预览。你在会话里确认后，客户端使用 `confirm_proposal` 提交具体提案与预览版本。
- 可读取并修改现有战术：风格、心态、球队指令、球员指令、三槽切换、复制、清空/删除和 `.fmf` 文件删除；可读取并修改定位球 routine（传球方式、目标、职责）与定位球/点球主罚者顺序及点球规则；可修改正/副队长及顺位替补队长；可切换整周训练风格、调整 9 个训练区教练分工、管理师徒小组、安排/取消球员习惯训练，以及管理赛前对手指令；提供显式 `navigate_to_screen` 切页工具（只读 `get_*` 工具绝不静默切页）。
- 安装脚本会自动关闭 BepInEx 控制台窗口（`[Logging.Console] Enabled = false`），启动 FM27 时不再额外弹出终端窗口。
- `get_proposal_status` 回读待生效或无法确认的动作，`cancel_proposal` 撤销待提交提案。重复确认返回已有结果。提案和回执属于当前游戏进程。切档或提案相关的游戏状态变化时，接口会提示重新预览。

## 构建与验收

WSL 使用 .NET SDK 10 和与目标游戏匹配的 BepInEx 6.0.0-be.791 interop 编译。`scripts/package-release.sh` 运行离线验收并生成 Windows x64 安装包及 SHA-256 校验和。模拟测试覆盖标准 MCP 握手、按需读数、提案确认、回读、重复提交、退出和重连。

Windows Steam Build `26797085` 的本机与跨机连接、提案确认与回读、重复确认和游戏菜单退出记录见 [HANDOFF.md](HANDOFF.md)。本项目为社区项目。[第三方依赖与许可证](THIRD_PARTY_NOTICES.md)
