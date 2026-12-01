# FM27 AI 助教 — 游戏内 Agent（Tool Calling + Skills）重构方案与交接规范

> **文档用途**：本文件为已确认架构方案与多 Agent 交接执行规范。接手 Agent 阅读本文件及 [HANDOFF.md](../HANDOFF.md)、[AGENTS.md](../AGENTS.md) 后，即可直接按 **WP1–WP5** 独立完成开发、测试与实机验收。

---

## 1. 背景与重构目标

将 `FM27 AI Assistant` 从当前的「每轮拼接固定快照」问答模式，重构为**游戏内原生 ReAct Agent 架构（OpenAI 流式并行 Tool Calling + 渐进式 Skills + 实时工具轨迹 UI + 纯对话内联确认卡片）**。

### 核心收益

1. **彻底解决「上下文膨胀」与「细节未读回」的矛盾**：每轮请求仅注入约 **250 tokens 的精简世界头（Minimal World Header）**，其余数据由模型按需自主调用只读工具精准获取。
2. **DGX 原生能力已实测验证**：本机局域网 DGX（`http://192.168.1.123:18002/v1`，模型 `DeepSeek-V4.1-Flash-1017`）已实测原生支持 OpenAI 流式并行 `tool_calls`（单轮 < 1s 并行发出多个工具调用）。
3. **精简 UI（移除「预览与确认」标签页）**：所有游戏修改均通过 `propose_*` 工具在**当前对话回复气泡底部直接渲染交互式「✓ 确认并应用 / 回读核对 / 取消」内联卡片**；抽屉顶部精简为 **3 个标签页：`对话` / `存档记忆` / `模型设置`**，不再需要冗余的「预览与确认」页签。
4. **严格的读写安全边界**：
   - **只读工具**在 ReAct 循环内免打扰自动执行，并在聊天气泡实时显示调用胶囊；
   - **写入 FM27 工具**绝不静默改写游戏，一律经预校验后生成 `ActionProposal` 内联确认卡片，由玩家点击确认后再经 `ActionExecutionEngine` 执行并回读；
   - **仅 `update_save_memory`** 允许自动落盘，且只写插件本地 `%LOCALAPPDATA%\FM27AiAssistant\saves\<SaveBranchKey>.json`，不触碰 FM27 游戏状态与 `.fm` 存档。
5. **渐进式 Skills 与本地自定义扩展**：内置 6 个双语执教 Skill，支持玩家在 `%LOCALAPPDATA%\FM27AiAssistant\skills\*.md` 中自定义扩展，无需重新编译插件。
6. **老模型自动降级**：默认 `AgentMode = "auto"`；若第三方 OpenAI 兼容接口返回 `HTTP 400/422` 不支持 `tools`，自动缓存能力并无缝降级到已有的四层上下文裁剪模式（`PromptBuilder.BuildPrompt` + `fm27-proposals` 代码块）。

---

## 2. 总体架构与时序

```mermaid
flowchart TB
    User["玩家（FM27 游戏内抽屉 / Enter 发送）"]
    UI["InGameAssistantUi (3 页签：对话 / 存档记忆 / 模型设置)<br/>实时工具轨迹胶囊 + 流式思考 + 对话内联确认卡片"]
    Session["AssistantSession (Core)<br/>ReAct Agent Loop (常规 6 轮 / 比赛中 4 轮)<br/>+ 4 层上下文管理 / 滚动摘要"]
    Llm["OpenAiCompatibleLlmClient (Core)<br/>SSE 流式 content / reasoning / tool_calls"]
    Registry["AgentToolRegistry &amp; AgentToolExecutor (Core)<br/>15 个标准 OpenAI Tool Schema + 缓存与体积裁剪"]
    Skills["SkillCatalog (Core)<br/>6 个内置双语 Skill + %LOCALAPPDATA%\\FM27AiAssistant\\skills\\*.md"]
    Engine["ActionExecutionEngine (Core)<br/>资格/冲突/比分指纹护栏 + 确认后写入回读"]
    Gateway["IGameGateway / Fm27GameGateway (Plugin)<br/>MainThreadDispatcher 调度 SI.Bindable &amp; UIEventQueue"]
    FM27["Football Manager 27 (27.1.1 IL2CPP)"]

    User --> UI --> Session
    Session <--> Llm
    Session --> Registry
    Registry --> Skills
    Registry -->|只读工具自动执行| Gateway
    Registry -->|写入工具仅暂存提案| Session
    Session -->|流式回调 AgentStreamUpdate| UI
    UI -->|玩家在对话内点击「✓ 确认并应用」| Session --> Engine --> Gateway <--> FM27
```

```mermaid
sequenceDiagram
    participant P as 玩家
    participant UI as InGameAssistantUi
    participant S as AssistantSession
    participant LLM as OpenAiCompatibleLlmClient
    participant EX as AgentToolExecutor
    participant GW as Fm27GameGateway

    P->>UI: 输入问题并按 Enter
    UI->>S: AskAsync(request, onAgentProgress)
    S->>GW: CaptureLightHeaderAsync() (< 30ms)
    S->>S: 构建 Minimal World Header + 历史 + Tools Schema + Skill 索引
    loop 最多 MaxAgentToolRounds 轮（比赛中上限 4 轮）
        S->>LLM: CompleteWithToolsStreamingAsync(messages, tools)
        LLM-->>UI: 流式更新 reasoning / content
        alt finish_reason == "tool_calls"
            S-->>UI: 推送正在执行的工具胶囊（🔧 get_tactics...）
            S->>EX: ExecuteToolCallsAsync(toolCalls)
            EX->>GW: 只读工具按需读回 FM27 / 写入工具暂存 Proposal
            EX-->>S: 返回受控 JSON 结果 + stagedProposals
            S-->>UI: 更新工具完成状态（✓ 11首发/9替补 · 18ms）
            S->>S: 追加 assistant(tool_calls) 与 tool 消息
        else finish_reason == "stop"
            S->>S: 合并 stagedProposals + ProposalParser 兜底去重
            S-->>UI: 渲染最终回复 + 折叠工具轨迹 + 内联「✓ 确认并应用」卡片
        end
    end
```

---

## 3. 分组件详细改造规范

> **架构红线**：`Fm27AiAssistant.Core` 与 `Fm27AiAssistant.Plugin` 均必须保持 `net6.0` 目标框架；`Core` 严禁引入任何 Unity / BepInEx / IL2CPP 依赖，所有编排与工具逻辑必须可在 WSL 下通过 `dotnet test`（`net10.0`）无游戏完成单元测试。

### Component 1: OpenAI 流式 Tool Calling 协议层

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Llm/ILlmClient.cs`
扩展消息、工具定义与返回模型（保留旧构造函数 `new LlmMessage(role, content)` 向后兼容）：

```csharp
public sealed record LlmToolDefinition(
    string Name,
    string Description,
    string ParametersJsonSchema);

public sealed record LlmToolCall(
    string Id,
    string Name,
    string ArgumentsJson);

public sealed record LlmMessage
{
    public string Role { get; init; } = string.Empty; // system | user | assistant | tool
    public string? Content { get; init; }
    public string? ToolCallId { get; init; }           // role == "tool" 时必填
    public string? ToolName { get; init; }             // role == "tool" 时可选
    public List<LlmToolCall>? ToolCalls { get; init; } // role == "assistant" 发起调用时填充

    public LlmMessage() { }
    public LlmMessage(string role, string content) { Role = role; Content = content; }
}

public sealed record LlmCompletionResult
{
    public bool Success { get; init; }
    public string Content { get; init; } = string.Empty;
    public string? ReasoningContent { get; init; }
    public List<LlmToolCall> ToolCalls { get; init; } = new();
    public string FinishReason { get; init; } = string.Empty; // stop | tool_calls | length
    public bool ToolsUnsupportedError { get; init; }
    public string? ErrorMessage { get; init; }
    public int? StatusCode { get; init; }
    public long LatencyMs { get; init; }
    public string Model { get; init; } = string.Empty;
}
```

在 `ILlmClient` 新增带默认实现的方法（不破坏现有测试 Mock）：

```csharp
Task<LlmCompletionResult> CompleteWithToolsStreamingAsync(
    AssistantConfig config,
    IReadOnlyList<LlmMessage> messages,
    IReadOnlyList<LlmToolDefinition>? tools,
    Action<string, string>? onProgress,
    CancellationToken cancellationToken = default) =>
    CompleteStreamingAsync(config, messages, onProgress, cancellationToken);
```

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Llm/OpenAiCompatibleLlmClient.cs`
- **请求体构造**：
  - 序列化 `messages`：当 `m.ToolCalls is { Count: > 0 }` 时输出标准 OpenAI `tool_calls` 数组（`id`, `type: "function"`, `function: { name, arguments }`）；当 `m.Role == "tool"` 时输出 `tool_call_id` 与 `content`。
  - 当 `tools is { Count: > 0 }` 时附加 `"tools"` 数组（解析 `ParametersJsonSchema` 为 `JsonElement` 写入 `function.parameters`）及 `"tool_choice": "auto"`。
- **SSE 流式 `tool_calls` 增量聚合**（已按 DGX `DeepSeek-V4.1-Flash-1017` 实测格式校验）：
  - 维护 `SortedDictionary<int, (string Id, string Name, StringBuilder Args)>` 按 `delta.tool_calls[i].index` 聚合 `id`、`function.name` 与分段 `function.arguments`。
  - 记录 `choices[0].finish_reason`。
  - **关键点**：当 `ToolCalls.Count > 0` 时，即使 `content` 为空字符串，`Success` 仍必须为 `true`（不可误判为空内容错误）。
- **非流式回退解析**：同步解析 `choices[0].message.tool_calls`。
- **老模型容错检测**：当请求携带 `tools` 且返回 `HTTP 400` / `422`，响应文本包含 `tool` / `function` / `unsupported` / `not support` 时置 `ToolsUnsupportedError = true`。

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Config/AssistantConfig.cs`
新增并在 `Clone()`、`Validate()` 中维护：
- `public string AgentMode { get; set; } = "auto";`（有效值：`auto` | `tools` | `legacy`）
- `public int MaxAgentToolRounds { get; set; } = 6;`（校验范围：`1..10`）

---

### Component 2: Agent 工具注册表与执行器（Core/Agent）

#### `[NEW]` `src/Fm27AiAssistant.Core/Agent/AgentModels.cs`
```csharp
public sealed record AgentToolCallRecord
{
    public string CallId { get; init; } = string.Empty;
    public string ToolName { get; init; } = string.Empty;
    public string ArgumentsSummary { get; init; } = string.Empty;
    public bool Success { get; init; }
    public bool IsWriteProposalTool { get; init; }
    public string ResultSummary { get; init; } = string.Empty;
    public long DurationMs { get; init; }
}

public sealed record AgentStreamUpdate
{
    public string ReasoningSoFar { get; init; } = string.Empty;
    public string ContentSoFar { get; init; } = string.Empty;
    public string? ActiveToolName { get; init; }
    public IReadOnlyList<AgentToolCallRecord> CompletedTools { get; init; } = Array.Empty<AgentToolCallRecord>();
}
```

#### `[NEW]` `src/Fm27AiAssistant.Core/Agent/AgentToolRegistry.cs`
定义全部 **15 个高信号工具**（单个工具返回 JSON 严格控制在 **≤ 2,500 字符**，超长截断并附 `"truncated": true`）：

| # | 工具名 | 类型 | 参数 Schema | 核心返回内容 |
|---|---|---|---|---|
| 1 | `get_tactics` | 只读 | `include_bench?: bool (default true)` | 战术槽、IP/OOP 阵型、风格/心态/效能、11 首发（解码后位置 + 本地化 IP/OOP 角色）、9 替补（体能/锐度） |
| 2 | `get_squad` | 只读 | `filter?: "all"\|"starters"\|"bench"\|"injured"\|"expiring"\|"youth"\|"loan"`, `position?: string`, `limit?: int (default 28)` | 筛选后的一线队紧凑列表（ID/姓名/年龄/位置/体能/锐度/合同/薪资/状态标签/槽位） |
| 3 | `get_player_detail` | 只读 | `query: string`（姓名或数字 ID） | 球员深层档案：合同、上场时间承诺、伤病描述、个人训练计划、若球员卡打开则附精确/遮蔽区间属性 |
| 4 | `get_opponent_intel` | 只读 | `{}` | 下场对手名称、主客场、赛事、常用阵型、预期风格、主帅、威胁评估、近况、头号射手、最高评分及缺失项 |
| 5 | `get_schedule_and_standings` | 只读 | `future_count?: int (default 8)`, `include_last_match?: bool (default true)` | 未来赛程（识别双赛周）、联赛积分排名概况、上场比赛统计（xG/射门/控球/POTM/时间线） |
| 6 | `get_live_match_state` | 只读 | `{}` | 实时比分、分钟、阶段、场上 11 人（体能/黄牌/评分）、替补席、可用/已启/待生效微调、教练席提示、近期事件 |
| 7 | `get_training_overview` | 只读 | `include_individual?: bool (default true)` | 周训练日历（标记比赛/恢复锁定槽）、本周比赛负荷、个人训练计划 |
| 8 | `get_staff_and_finances` | 只读 | `{}` | 转会/工资/球探预算、职员名单汇总、董事会编制缺口（现有/上限）与教练类别覆盖 |
| 9 | `get_scouting_and_registration` | 只读 | `{}` | 联赛报名规则、球探候选排序（保留 `11-14` 遮蔽区间与缺失球探项） |
| 10 | `get_save_memory` | 只读 | `{}` | 本存档执教偏好、近期已确认方案、已应用操作回读、青训/外租/续约跟踪与待确认提案 |
| 11 | `load_skill` | 只读 | `skill_name: string` | 按需加载指定 Skill 正文（不存在时返回可用 Skill 列表） |
| 12 | `propose_live_tweak` | 写入提案 | `tweak_id: string`, `turn_off?: bool`, `rationale: string` | 校验冲突与比赛指纹，暂存 `ToggleTeamTacticalTweak` 提案，返回 `{ok, staged, proposalId, warnings}` |
| 13 | `propose_setup_wizard` | 写入提案 | `target: "tactics"\|"set_pieces"`, `style?: string`, `ip_formation?: string`, `oop_formation?: string`, `quick_pick?: bool` | 暂存 `InitializeTacticAndLineup` 或 `InitializeSetPieces` 确认卡片 |
| 14 | `propose_squad_or_training_action` | 写入提案 | `action_kind: string`, `title: string`, `rationale: string`, `parameters?: object`, `target_player_id?: int`, `before?: string`, `after?: string` | 预校验伤停资格与双赛周训练冲突，暂存排阵/角色/战术槽/周训练/个人训练提案 |
| 15 | `update_save_memory` | 本地记忆 | `operation: "set_preference"\|"upsert_watch"`, `key?: string`, `value?: string`, `player_id?: int`, `player_name?: string`, `category?: string`, `summary?: string`, `action?: string`, `review_date?: string` | 仅更新本机 `saves/<SaveBranchKey>.json`，不修改游戏状态 |

#### `[NEW]` `src/Fm27AiAssistant.Core/Agent/AgentToolExecutor.cs`
- 单轮维护 `Dictionary<string, string>` 去重缓存（`toolName + canonicalArgs`），命中同参数只读调用直接返回缓存并附 `"cached": true`。
- 内部延迟缓存完整 `GameSnapshot`（同一轮中若先后调用 `get_tactics` 与 `get_squad`，只触发一次 `CaptureSnapshotAsync`，避免重复遍历绑定树）。
- 捕获所有工具异常并返回 `{ "ok": false, "error": "..." }`，绝不抛出导致对话崩溃或阻塞 FM27。

---

### Component 3: 渐进式 Skills 系统（Core/Skills）

#### `[NEW]` `src/Fm27AiAssistant.Core/Skills/SkillCatalog.cs`
#### `[NEW]` `src/Fm27AiAssistant.Core/Skills/BuiltInSkills.cs`

- **内置 6 个双语 Skill**（元数据目录仅 ~120 tokens 注入 System Prompt，正文通过 `load_skill(skill_name)` 按需加载）：
  1. `new-save-onboarding`：新档开荒体检（预算 + 职员缺口 + 到期合同 + 战术/定位球向导初始化）。
  2. `prematch-prep`：赛前备战流程（有球/无球职责配对 + 替补顺序 + 对手情报核查 + 双向临场预案）。
  3. `live-match-director`：临场指挥规则（黄牌/体能 <70% 预警 + 微调冲突互斥 + 比分指纹 Stale 防护）。
  4. `training-load-manager`：双赛周/季前训练负荷管理（严禁覆盖比赛/恢复槽 + 个人训练优化）。
  5. `squad-and-contracts`：阵容深度、到期合同分级、职员编制短板与青训/外租跟踪。
  6. `postmatch-review`：赛后统一时间线归因（合并助教微调与红牌/换人/进球，输出下场检查点）。
- **本地扩展目录**：`Path.Combine(ConfigStore.DefaultDataDirectory(), "skills")`（Windows 即 `%LOCALAPPDATA%\FM27AiAssistant\skills\*.md`）。支持可选 YAML frontmatter（`name` / `description`），同名本地 Skill 覆盖内置版本，读取异常时安全跳过不影响内置 Skill。

---

### Component 4: ReAct 编排器与精简世界头（Core/Domain & Core/Orchestration）

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Models/DomainAnalysisModels.cs`
在 `AssistantTurnResponse` 上增加：
- `public List<AgentToolCallRecord> ToolTrace { get; init; } = new();`
- `public bool UsedAgentToolLoop { get; init; }`

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Domain/PromptBuilder.cs`
- 完整保留现有 `BuildPrompt(...)` / `BuildGroundedContext(...)` 供 `legacy` 降级模式与全部现有单元测试使用。
- 新增 `BuildAgentInitialPrompt(GameSnapshot headerSnapshot, SaveMemoryDocument memory, AssistantTurnRequest request, IReadOnlyList<SkillMetadata> skills, bool isEnglish)`：
  - **System Prompt**：规则 + Skill 元数据目录（引导模型缺数就调工具，改游戏就调 `propose_*`）。
  - **Minimal World Header（~250 tokens）**：俱乐部/教练/日期/流程状态/页面/是否比赛中 + 1 行比分或下场对手 + 1 行战术头（未建战术或待初始化定位球时显式提示）+ 本存档执教偏好 + 近 3 条已确认方案 + 第 4 层滚动摘要 `RollingSummary`。
  - **历史窗口**：沿用第 2 层历史压缩与 `[历史节点]` 标记；仅持久化最终 `user`/`assistant` 对话，**绝不将原始工具 JSON 存入 `RecentConversation`**。

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Orchestration/AssistantSession.cs`
- 新增 `AskAsync(AssistantTurnRequest request, Action<AgentStreamUpdate>? onAgentProgress, CancellationToken ct)`，原有重载转发至此。
- ReAct 循环上限：`snapshot.Match.IsDuringMatch ? Math.Min(_config.MaxAgentToolRounds, 4) : _config.MaxAgentToolRounds`。
- 最后一轮若仍未输出文本，移除 `tools` 参数再发 1 次收尾总结请求，保证必有可读答复。
- 遇到 `ToolsUnsupportedError` 且 `AgentMode == "auto"` 时，将该 `BaseUrl|Model` 记入内存不支持集并立刻无缝回退执行传统 `BuildPrompt` 流程。
- 合并 `stagedProposals`（来自 `propose_*` 工具）与 `ProposalParser.Extract` 兜底结果（去重），统一落盘 `PendingProposals` 并触发第 4 层后台滚动摘要压缩。

---

### Component 5: FM27 深度按需读数绑定（Core/Actions & Plugin/Runtime）

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Actions/IGameGateway.cs`
新增 3 个带默认回退实现的方法（不破坏现有测试替身）：

```csharp
Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
    CaptureSnapshotAsync(cancellationToken);

Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
    Task.FromResult<PlayerSnapshot?>(null);

Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
    QueryScheduleAndStandingsAsync(int futureCount, CancellationToken cancellationToken = default) =>
    Task.FromResult((new List<TrainingSessionSlot>(), (string?)null, (PostMatchReportSnapshot?)null));
```

#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/Runtime/Fm27GameGateway.cs`
#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/Runtime/GameStateReader.cs`
- **`CaptureLightHeaderOnMainThread`**：仅读顶层轻量绑定（`continue.State`、`game.IsDuringMatch`、`CurrentGameDate`、`Human.Team.Name`、`Human.Name`、1 行战术头、下场对手名、若比赛中读比分/分钟），**跳过 50,000 节点全树扫描**，耗时 `< 30ms`。
- **`QueryPlayerDetailOnMainThread(string nameOrId)`**：从 `Human.Team.Players` 按 ID 或中英文姓名匹配目标球员，补读 `FullContract.AgreedPlayingTime.DisplayValue`、`InjuryDescription`、个人训练计划，并在当前正好打开该球员卡时合并完整属性（保留 `11-14` 遮蔽区间）。
- **`QueryScheduleAndStandingsOnMainThread(int futureCount)`**：读取 `Team.FixtureList`（未来 `futureCount` 场）、`Human.Team.Division.Name` / 联赛位置（做空值防护）与 `Human.Team.LastFixture` 完整统计和时间线。

---

### Component 6: 3 页签精简 UI、实时工具轨迹与诊断接口（Plugin/UI & Plugin/Bridge）

#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/UI/InGameAssistantUi.cs`
1. **移除冗余的「预览与确认 / Confirm」标签页**（已按用户要求确认）：
   - 删除 `_proposalsTabBtn`、`_proposalsTabView`、`_proposalsHintLabel`、`_proposalsScroll`、`RenderProposals()` 等冗余页签代码；
   - 抽屉顶部精简为 **3 个页签**：**`对话 (Chat)`** / **`存档记忆 (Memory)`** / **`模型设置 (Settings)`**；
   - 若外部调用 `SwitchTab("proposals")`（如旧脚本兼容），自动定向到 `"chat"`；
   - 顶栏上下文徽标移除不再必要的 `待确认:N` 提示（或在存在未决提案时于「存档记忆」底部展示只读/可取消记录，主交互全部收敛在对话流内联卡片中）。
2. **实时工具调用胶囊（Streaming Card）**：
   - 在 `CreateLiveStreamingCard` 中新增 `toolTraceContainer`；
   - 收到 `AgentStreamUpdate` 时实时渲染：
     - 执行中：`🔧 正在调用 get_tactics()...`（琥珀色）
     - 已完成：`✓ get_tactics() — 4-1-2-3 · 11首发/9替补 (18ms)`（青绿色）
3. **历史气泡折叠工具轨迹**：
   - `AppendChatBubble` 新增 `IReadOnlyList<AgentToolCallRecord>? toolTrace = null`；
   - 有工具调用时在思考过程折叠块旁渲染 `▸ 已主动读取 N 项游戏数据（点击展开）`，展开后逐条显示工具名、参数、摘要、耗时；
   - `propose_*` 工具产出的提案直接通过现有 `BuildInlineProposalCard` 渲染在当前气泡底部，玩家在聊天里原地点击 **「✓ 确认并应用」** 即可执行并看到回读结果。
4. **模型设置页**：新增 Agent 模式切换（`自动(Agent)` / `兼容模式`）及本地 Skills 目录展示。

#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/Bridge/LocalHttpBridge.cs`
- 新增 `GET /agent/tools`（返回 15 个工具摘要）与 `GET /agent/skills`（返回内置 + 本地 Skills 清单）；
- 保留现有 `/proposals/*` 接口用于自动化验收脚本；
- `POST /chat` 响应中直接透出 `toolTrace` 与 `usedAgentToolLoop`。

---

## 4. 多 Agent 工作包拆解（WP1–WP5）

多个 Agent 并行或单个 Agent 顺序接手时，按以下文件边界推进，避免合并冲突：

| 工作包 | 负责文件 | 依赖 | 完成标志 |
|---|---|---|---|
| **WP1：LLM 流式 Tool Calling** | `ILlmClient.cs`、`OpenAiCompatibleLlmClient.cs`、`AssistantConfig.cs` | 无 | SSE + 非流式 `tool_calls` 聚合、`ToolsUnsupportedError` 检测与配置校验单测通过 |
| **WP2：Tools 与 Skills 核心层** | `Core/Agent/AgentModels.cs`、`AgentToolRegistry.cs`、`AgentToolExecutor.cs`、`Core/Skills/SkillCatalog.cs`、`BuiltInSkills.cs` | WP1 | 15 工具 Schema + 执行器 + 6 内置双语 Skill + 本地 `.md` 覆盖全部单测通过 |
| **WP3：ReAct 编排与精简世界头** | `DomainAnalysisModels.cs`、`PromptBuilder.cs`、`AssistantSession.cs` | WP1, WP2 | 多轮并行工具调用、写入工具只暂存提案、老模型自动降级、4 层上下文管理全绿 |
| **WP4：FM27 深度按需绑定** | `IGameGateway.cs`、`Fm27GameGateway.cs`、`GameStateReader.cs` | 无（可与 WP2 并行） | 轻量头 `< 30ms`；球员深层查询、赛程与上场报告在 `t t-北京国安.fm` 实机可读 |
| **WP5：3 页签 UI、工具轨迹与验收测试** | `InGameAssistantUi.cs`、`LocalHttpBridge.cs`、`AcceptanceSuiteTests.cs` | WP3, WP4 | 移除「预览与确认」页签、实时工具轨迹 + 内联确认卡上线、22/22 测试通过、FM27 实机验证通过 |

---

## 5. 验证与验收标准

### 5.1 自动化构建与测试（WSL `Codex-Ubuntu`）

```bash
dotnet build Fm27AiAssistant.slnx -c Release && \
dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release --no-build
```

必须保持 **0 Warning / 0 Error**，现有 **15 项单元测试全绿**，并新增以下 **7 项 Agent 专项测试**（总计 22 项）：
1. `Agent_LlmClient_ParsesStreamingParallelToolCallsAndNonStreamingFallback`
2. `Agent_ReActLoop_ExecutesReadToolsInParallelAndAnswersGrounded`
3. `Agent_WriteTool_StagesProposalWithoutMutatingGame`
4. `Agent_SkillCatalog_LoadsBuiltInAndUserCustomMarkdownSkills`
5. `Agent_UnsupportedToolsError_GracefullyFallsBackToLegacyGroundedPrompt`
6. `Agent_ContextMetrics_MinimalHeaderIsSmallerAndExcludesRawToolJsonFromHistory`
7. `LiveDgxIntegration_AgentToolCallingSmokeTest_WhenLocalKeyAvailable`

### 5.2 FM27 `27.1.1` 实机验收（`t t-北京国安.fm`）

1. **安全部署**：部署前先确认玩家已在 FM27 按 `Ctrl+S` 保存进度，再停进程拷贝 `Fm27AiAssistant.Core.dll` / `Fm27AiAssistant.Plugin.dll` 并通过 `steam://rungameid/4530370` 重启。
2. **工具与技能接口**：`GET http://127.0.0.1:5727/agent/tools` 返回 15 个工具，`GET /agent/skills` 返回 6 个内置 Skill。
3. **端到端自主取数**：在游戏内提问「帮我查一下当前首发与替补、对手富川情况，以及张玉宁的合同和个人训练」，确认气泡实时显示工具调用轨迹，且首发 11 人位置与有球/无球角色、9 名替补、对手基础情报与球员详情均准确读回。
4. **纯对话内联确认与 3 页签 UI**：抽屉顶部仅有「对话 / 存档记忆 / 模型设置」3 个页签；模型调 `propose_*` 后直接在气泡底部点击「✓ 确认并应用」，无需切页即完成写入与实机回读。
5. **剩余核心验收项收尾**：推进 `2026-02-07` 对阵 `富川` 的比赛，按 [ACCEPTANCE_CHECKLIST.md](ACCEPTANCE_CHECKLIST.md) 补齐验收项 3（临场微调/取消/比分漂移 `Stale`）、验收项 4（训练写入回读）、验收项 6（赛后复盘时间线）与验收项 7（双分支存档隔离），并更新 `HANDOFF.md`、提交并推送到 `origin/main`。

## v1.0.0 追加：战术、定位球与训练的可修改/可删除能力

- **新增只读工具**：`get_tactic_instructions`（球队/球员指令与选项 ID）、`get_set_pieces`（定位球 routine）。`get_tactics` 增加 `tacticCount` 与三槽 `slots`。
- **新增写入工具**：`propose_tactic_change`（风格、心态、球队指令、球员指令、槽切换、复制、清空/删除、删除 `.fmf` 文件）、`propose_set_piece_change`（传球方式、目标、职责）。
- **扩展** `propose_squad_or_training_action`：新增 `ClearIndividualTraining`。
- **底层**：球队/球员指令走免切页绑定；风格/心态、槽生命周期走战术页原生控件；清空战术经 `deleteTacticConfirmation` 原生对话框；定位球走定位球页原生控件；个人训练清除选择原生“无/None”。
- **安全**：清空/删除要求 `expected_current` 与实时值一致；最后一个战术不可删除；复制前校验空槽与 3 槽上限；预览键包含战术槽状态，槽位变化返回 `Stale`。
- **未实机验收**：本次 1.0.0 仅完成 Release 构建、离线单测与工具契约测试，未在 FM27 实机执行上述写操作。
