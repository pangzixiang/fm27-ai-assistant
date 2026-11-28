# FM27 AI 助教

在《Football Manager 27》游戏内直接对话、预览、确认并应用赛前、临场与训练设置的原生 AI 助教插件，支持连接本机/局域网 DGX 或任意 OpenAI 兼容大模型，具备分存档分支隔离记忆、状态漂移保护、部分应用止损和游戏状态回读验证。

## 核心架构

- `src/Fm27AiAssistant.Core`（`.NET 6.0` 纯领域库）：
  - `Config/AssistantConfig.cs`：本机受保护配置存储（`%LOCALAPPDATA%\FM27AiAssistant\config.json`），密钥脱敏展示，支持环境变量覆盖。
  - `Llm/OpenAiCompatibleLlmClient.cs`：OpenAI 兼容接口客户端（已对接局域网 DGX `DeepSeek-V4.1-Flash-1017`），测量端到端耗时，接口不可用时自动降级为离线提醒且不阻塞游戏。
  - `Memory/SaveMemoryStore.cs`：按 `SaveBranchKey`（俱乐部 + 存档文件 + 分支指纹）严格隔离各存档分支的执教偏好、已确认方案、已应用操作、待确认提案和青训/外租/续约跟踪。
  - `Domain/DomainAnalyzers.cs` & `PromptBuilder.cs` & `ProposalParser.cs`：覆盖赛前排阵、临场微调与取消、双赛周训练冲突检查、球员有球/无球角色适配与球探遮蔽区间保留、职员文字/数字粒度分析、赛后统一时间线复盘及青训/外租/续约跟踪。
  - `Actions/ActionExecutionEngine.cs`：执行前核对存档分支、比赛状态指纹（比分/阵容/页面漂移即判 `Stale` 并提示刷新）、球员健康与参赛资格、训练时段冲突；多步应用遇错立即停止余项并回读（`PartialStopped`）；无法确认的切换动作记录并在下次重试前先回读以防重复翻转开关。
- `src/Fm27AiAssistant.Plugin`（BepInEx 6 IL2CPP 插件，目标 `FM27 27.1.1+2511875` / Unity `6000.3.18f1-custom`）：
  - `UI/InGameAssistantUi.cs`：挂载在 FM27 活跃 `UIDocument` 上的原生 Unity UI Toolkit 面板（自动继承 FM27 中文字体），顶栏入口按钮 `AI 助教 (F8)` 与 `F8` 快捷键，提供「对话」「预览与确认」「存档记忆」「模型设置」四页签。
  - `Runtime/GameStateReader.cs` & `GameActionExecutor.cs`：通过 `SI.Bindable`、`EventSubsystem`、`UIEventQueue` 与 `FM.Match` 读取实时存档/比赛/战术/阵容/训练/球探/职员状态，应用经确认的 `ToggleTacticalTweakEvent` 与赛前/训练写入并回读验证。
  - `Bridge/LocalHttpBridge.cs`：仅监听 `http://127.0.0.1:5727/` 的本机核验与诊断桥接。
- `tests/Fm27AiAssistant.Core.Tests`：覆盖 [PLAN.md](PLAN.md) 全部 7 项验收标准及可选实机 DGX 联调测试。

## 构建、测试与部署

```bash
# 1. 在 WSL 中编译并运行全部单元与 DGX 联调测试
dotnet build Fm27AiAssistant.slnx -c Release
dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj
```

Windows 宿主脚本（FM27 关闭时运行）：
- 部署插件：`powershell -ExecutionPolicy Bypass -File scripts/deploy-plugin.ps1`
- 禁用模组并恢复纯净 FM27：`powershell -ExecutionPolicy Bypass -File scripts/disable-mod.ps1`
- 重新启用模组：`powershell -ExecutionPolicy Bypass -File scripts/enable-mod.ps1`
- 实机状态核验：`python3 scripts/verify-live.py --open-ui --test-llm`

## 项目文档

- [完整首版方案和验收条件](PLAN.md)
- [官方入口、社区先例和证据](RESEARCH.md)
- [支持动作、参数与回读契约](docs/ACTIONS_AND_DATA.md)
- [验收清单与实机记录](docs/ACCEPTANCE_CHECKLIST.md)
- [当前交接状态](HANDOFF.md)
- [本项目 Agent 工作约定](AGENTS.md)
