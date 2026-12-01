# v1.0.1 交接提示词（本机继续）

把下面整段复制给接手的 Agent：

---

你在 `/home/pangzixiang/projects/fm27-ai-assistant` 接手 FM27 AI Assistant 的 **v1.0.1** 收尾。先读 `AGENTS.md`、`PLAN.md`、`HANDOFF.md` 和本文件，再核对工作树。

## 已交付的 1.0.0

- 版本 `1.0.0`，提交 `3b82de0`，`main` 已推送，Release `v1.0.0` 已发布。
- 已实现：战术风格/心态、球队/球员指令、战术槽切换/复制/清空/删除、`.fmf` 删除、定位球 routine 读改、个人训练清除；23 个 MCP 工具；72/72 离线测试。
- 141 上的 FM27 AI Assistant 与开发脚手架已完全卸载/清理；141 不再参与后续验收。不要动 141。

## 1.0.1 目标

补齐以下功能，并全部在**本机 Windows FM27** 实机确认后再发布：

1. 定位球主罚者顺序（角球、射程内任意球、边路任意球、深度任意球、进攻三区界外球；左右脚/左右侧两列）。
2. 点球顺序、点球三条规则。
3. 队长/副队长。
4. 整周训练风格。
5. 教练分工（9 个训练区：指派、取消、交给助教、清空）。
6. 师徒小组（读、创建、解散、交给助教）。
7. 习惯学习/取消学习/中止。
8. 对手指令（紧逼、压迫、抢断、放脚；应用助教建议、清空、单人设置）。

## 本机环境

- FM27：`D:\SteamLibrary\steamapps\common\Football Manager 27`，已安装 1.0.0。
- 测试存档：`C:\Users\pangzixiang\Documents\Sports Interactive\Football Manager 27\games`（例如 `v040-takeover-test.fm`、`v030-acceptance-A.fm`）。
- MCP：FM27 启动后监听 `0.0.0.0:5728`，本机客户端用 `http://127.0.0.1:5728/mcp`。
- 桌面控制 MCP：`http://127.0.0.1:17852/mcp`，Bearer token 在 `C:\Users\pangzixiang\AppData\Local\HermesWindowsLink\token`；工具：`Snapshot`、`Screenshot`、`Click`、`Type`、`Move`、`Scroll`、`Shortcut`、`WaitFor`、`PowerShell`、`App`、`DisplayInventory`、`ControlStatus`。
- 先确认桌面会话已登录且未锁屏（`query session` 里 `pangzixiang` 为运行中，且没有 `LogonUI`）。锁屏/断开会造成 `screen grab failed` 或白屏。
- 若 `Screenshot`/`CopyFromScreen` 白屏，用 `PrintWindow(hwnd, dc, 2)` 抓 `UnityWndClass` / “Football Manager 27” 窗口；141 上已验证可用。

## 代码入口

- 工具注册与 schema：`src/Fm27AiAssistant.Core/Agent/AgentToolRegistry.cs`
- 提案构建/校验：`src/Fm27AiAssistant.Core/Agent/AgentToolProposals.cs`
- 读取工具实现：`src/Fm27AiAssistant.Core/Agent/AgentToolExecutor.cs`
- 动作枚举：`src/Fm27AiAssistant.Core/Models/ActionModels.cs`
- 上下文模型：`src/Fm27AiAssistant.Core/Models/GameContextModels.cs`
- 管道协议：`src/Fm27AiAssistant.Core/Bridge/GamePipeProtocol.cs`、`GamePipeServer.cs`、`GamePipeGateway.cs`
- 插件执行：`src/Fm27AiAssistant.Plugin/Runtime/GameActionExecutor.cs`、`GameActionExecutor.Tactics.cs`、`GameActionExecutor.SetPieces.cs`
- 插件读取：`GameStateReader.cs`、`NativeTacticReader.cs`、`NativeSetPieceReader.cs`
- 测试：`tests/Fm27AiAssistant.Core.Tests/V100AcceptanceTests.cs`、`McpBridgeAcceptanceTests.cs`
- 原生路径参考：`.local/references/fm-cli/`
  - 主罚者：`cli/fm/Squad/Takers.cs`
  - 点球：`cli/fm/Squad/Penalties.cs`
  - 队长/副队长：`cli/fm/Squad/StandIns.cs`
  - 整周风格：`cli/fm/Squad/TrainingSchedule.Week.cs`、`Schedule.cs`
  - 教练分工：`cli/fm/Club/Coaches.cs`
  - 师徒：`cli/fm/Squad/Mentoring.cs`
  - 习惯：`cli/fm/Squad/TraitTraining.cs`
  - 对手指令：`cli/fm/Match/OppositionCard.cs`
  - 探针读取：`plugin/FmCliProbe/src/Reads/Coaches.cs`、`Instructions.cs`、`Opposition.cs`

## 架构约束

- 只用 `SI.Bindable` / `FM.UI` 原生层，不做裸内存偏移。
- 每个写操作走 `propose_*` → 预览 → 玩家确认 → `confirm_proposal` → 回读；返回 `Applied`/`PendingInGame`/`Unverified`/`Stale`。
- 语义参数过管道，禁止把 `bindingPath` 传给插件。
- 只读工具不抢切页面；页面数据不可读时返回结构化 `navigationHint`。
- 删除/清空类必须带 `expected_current`，最后一项/最后一个不可删；状态漂移返回 `Stale`。
- 新增管道操作要同时改 `GamePipeProtocol`、`GamePipeServer`、`GamePipeGateway`，并加一条端到端 MCP 测试；否则工具存在但 MCP 进程拿不到数据。
- 未实机闭环的写入不要开放给 Agent。

## 建议顺序

1. 启动本机 FM27，载入 `v040-takeover-test.fm` 或新副本；确认 `get_status` 有存档、`canApplyWrites=true`。
2. 先做**只读**：主罚者、点球顺序/规则、队长、周风格、教练分工、师徒、习惯列表、对手指令。这些能验证页面/绑定路径。
3. 逐项做写入，每项实机确认并回读；优先做单按钮/单下拉的操作（教练清空/交给助教、对手指令清空/应用建议、点球规则、队长），再做表格排序/拖动/勾选。
4. 每项补 `V101AcceptanceTests` 或扩展 `V100AcceptanceTests`，并保持 72+ 测试通过。
5. 版本改为 `1.0.1`（`Directory.Build.props`、`Plugin.Version`），更新 `CHANGELOG`、`README`、`HANDOFF`、`docs/ACTIONS_AND_DATA.md`、`docs/ACCEPTANCE_CHECKLIST.md`。
6. `./scripts/package-release.sh` → 提交 → 打 `v1.0.1` 标签 → 推送 → GitHub Release → 本机安装并核对哈希。

## 关键提醒

- 表格类（主罚者/点球/师徒）依赖 `rowtexts`、`checkrows`、`StreamedTable`、`setcontrol`；先实现通用表格/行读取器，再写业务逻辑，不要假设行顺序或语言文本。
- 习惯训练依赖 `ActionsBar` 的 actions 菜单（`PersonTrainingNewPreferredMove`），当前插件没有 actions 抽象，需要先补。
- 整周风格是“周选择窗口”，不是普通下拉；先选中某天、打开计划选择器、按类别/方案两级选，再回读整周课次。
- 教练分工是 9 列复选框矩阵；读每格的开关、可编辑、星级和工作量。
- 对手指令卡片每次修改会重绘，修改后必须重新查行再操作下一个字段。
- 141 已完全卸载并清理，不要在上面继续开发或验证。
