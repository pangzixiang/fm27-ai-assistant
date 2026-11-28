# FM27 AI 助教 — v0.3.0 迭代与多 Agent 交接实施方案

> **文档用途**：本文件为已获用户确认的 **`v0.3.0`** 架构与迭代执行规范（基线版本 `v0.2.0`，提交 `382f66e`）。接手 Agent 阅读本文件及 [HANDOFF.md](../HANDOFF.md)、[AGENTS.md](../AGENTS.md) 后，即可直接按 **WP1–WP5** 独立或并行开展开发、单元测试与 FM27 `27.1.1` 实机验收。

---

## 1. 已确认的产品决策与核心目标

在 `v0.2.0`（ReAct Agent + 15 工具 + 6 双语 Skills + 3 页签内联确认卡 + FM27 `27.1.1` 全量实机验收通过）基础上，`v0.3.0` 聚焦 4 个核心方向：

1. **双层执教偏好（全局 `AGENTS.md` + 当前档偏好）**：
   - 全局偏好文件固定位于 **`%LOCALAPPDATA%\FM27AiAssistant\AGENTS.md`**（与 `config.json`、`skills\` 同目录），跨所有存档生效，既允许用户通过自然语言让 Agent 写入/更新，也支持玩家用外部文本编辑器直接修改或在游戏内编辑。
   - 保留并增强按 `SaveBranchKey` 严格隔离的**当前档偏好**与当前档自由备忘。
   - **优先级规则**：同主题存在冲突时，**当前档偏好优先于全局 `AGENTS.md`**。
2. **彻底修复第 2 个 Tab（「存档记忆 / Memory」）显示问题并升级交互**：
   - 修复当前已定位的三处缺陷：顶部双 `TextField` 横向挤压错位、未刷新/切换存档时整页空白、缺少深色容器/卡片层级/空状态与编辑删除操作；
   - 重构为清晰分区展示「全局偏好（`AGENTS.md`）」「当前档偏好」「已应用操作与回读」「青训/外租/续约跟踪」「提案与摘要」的卡片式视图。
3. **主动推送建议并支持一键确认应用（默认全阶段开启，重点打磨比赛日事件）**：
   - 默认配置 **`ProactiveAdviceMode = "all"`（全阶段开启：比赛日 + 赛前伤停/阵容风险 + 双赛周训练提醒 + 赛后复盘入口）**，玩家可在「模型设置」切换为 `仅比赛中 (match)` 或 `关闭 (off)`；
   - 抽屉收起时在右侧贴边拉手显示未读红点并弹出半透明轻量浮条（12 秒自动收起，保留拉手红点与对话流卡片），支持直接点击 **「✓ 确认并应用 / 展开详情 / 忽略」**；
   - 严格防刷屏（事件指纹去重 + 冷却护栏）与异步无阻塞执行（主动推送独立的 `ProactiveThinkingMode` 可在设置中自由选择 `关闭 / 低 / 高 / 极高`，默认 `off` 保证秒级响应，模型离线时退化为本地确定性规则卡片）。
4. **原生写入与招募读回扩展（WP4）**：
   - 在 FM27 `27.1.1` 实机核对绑定与事件结构后，逐步开放球员个人临场微调、赛中换人、赛前单名球员有球/无球角色写入，以及球探/职员招募页候选列表深度读回。

### 架构与安全红线（所有接手 Agent 必守）

- `Fm27AiAssistant.Core` 与 `Fm27AiAssistant.Plugin` 均必须保持 `net6.0` 目标框架；`Core` 严禁引入任何 Unity / BepInEx / IL2CPP 依赖，所有编排、偏好存储与主动触发逻辑必须在 WSL 下通过 `dotnet test`（`net10.0`）无游戏完成单元测试。
- **主动推送的建议绝不静默改写 FM27**：所有游戏内动作一律生成经 `ValidateProposal` 校验的 `ActionProposal`，必须由玩家点击确认后经 `ActionExecutionEngine` 执行并回读；点击前若比分/阵容/页面变化，必须由既有 `Stale` 护栏拦截。
- **仅本机配置文件允许 Agent 直接落盘**：全局 `%LOCALAPPDATA%\FM27AiAssistant\AGENTS.md` 与分存档 `%LOCALAPPDATA%\FM27AiAssistant\saves\<SaveBranchKey>.json` 仅在玩家明确要求记住偏好/跟踪事项时写入，不触碰 FM27 游戏状态与 `.fm` 存档文件。

---

## 2. 总体架构

```mermaid
flowchart TB
    subgraph Storage["本机持久化 (%LOCALAPPDATA%\\FM27AiAssistant)"]
        GlobalMd["AGENTS.md<br/>全局执教原则（跨存档共享 / 可外部编辑）"]
        SaveJson["saves/&lt;SaveBranchKey&gt;.json<br/>当前档偏好 / 备忘 / 方案 / 跟踪 / 回读"]
        SkillsDir["skills/*.md<br/>本地自定义技能"]
    end

    subgraph Core["Fm27AiAssistant.Core (net6.0, 零 Unity 依赖)"]
        GlobalStore["GlobalPreferencesStore"]
        SaveStore["SaveMemoryStore"]
        Prompt["PromptBuilder<br/>注入全局+本档双层偏好（本档优先）"]
        Tools["AgentToolRegistry &amp; Executor<br/>get_save_memory / update_save_memory(scope)"]
        Trigger["ProactiveTriggerEngine<br/>事件差分 + 指纹去重 + 冷却护栏"]
        Advisor["ProactiveAdvisorService<br/>异步推理(思考模式可配) / 离线规则兜底"]
        Engine["ActionExecutionEngine<br/>确认后写入 + Stale 校验 + 回读"]
    end

    subgraph Plugin["Fm27AiAssistant.Plugin (BepInEx 6 IL2CPP)"]
        Tick["TickOnMainThread (1.5s)<br/>轻量头 + 比赛事件采样"]
        UI["InGameAssistantUi<br/>① Tab2 卡片化修复 ② 拉手红点 ③ 主动建议浮条"]
        Exec["GameActionExecutor<br/>微调 / 个人微调 / 换人 / 角色 / 训练写入"]
    end

    GlobalMd <--> GlobalStore
    SaveJson <--> SaveStore
    GlobalStore --> Prompt
    SaveStore --> Prompt
    GlobalStore <--> Tools
    SaveStore <--> Tools
    Tick --> Trigger --> Advisor --> UI
    UI -->|玩家点击 确认并应用| Engine --> Exec
```

---

## 3. 分组件改造规范

### Component 1 (WP1): 全局 `AGENTS.md` 与当前档双层偏好系统

#### `[NEW]` `src/Fm27AiAssistant.Core/Memory/GlobalPreferencesStore.cs`
- 默认文件路径：`Path.Combine(ConfigStore.DefaultDataDirectory(), "AGENTS.md")`（Windows 即 `%LOCALAPPDATA%\FM27AiAssistant\AGENTS.md`），构造函数支持注入自定义路径便于单元测试。
- 线程安全 + 原子写入（写 `.tmp` 后 `File.Move(..., overwrite: true)`）：
  - `string FilePath { get; }`
  - `string LoadRawMarkdown()`：文件不存在时返回空字符串（不污染 Prompt）；读取失败时安全降级为空字符串。
  - `void SaveRawMarkdown(string markdown)`：直接保存完整 Markdown 原文（供 UI 原文编辑器使用，规范化换行并去除尾随冗余空白）。
  - `IReadOnlyList<CoachingPreference> ParseStructuredRules()`：解析 `## Coaching Preferences` 下的 `- **<key>**: <value>` 条目供 UI 卡片逐条展示与删除。
  - `void UpsertRule(string key, string value)`：在 `## Coaching Preferences` 下新增或覆盖同名条目，完整保留用户手写的其他 Markdown 章节与注释。
  - `bool RemoveRule(string key)`：按 key（不区分大小写）移除条目。
  - `void AppendNote(string note)`：在 `## Notes` 下追加自由规则行（避免重复行）。
  - `string BuildPromptExcerpt(int maxChars = 500)`：去除空标题与注释，裁剪至 `maxChars` 以内注入 Prompt（避免大文件撑爆上下文）。

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Models/MemoryModels.cs`
- 在 `SaveMemoryDocument` 新增：
  - `public string SaveNotesMarkdown { get; set; } = string.Empty;`（当前存档专属自由规则备忘，严格按 `SaveBranchKey` 隔离）。

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Agent/AgentToolRegistry.cs`
#### `[MODIFY]` `src/Fm27AiAssistant.Core/Agent/AgentToolExecutor.cs`
#### `[MODIFY]` `src/Fm27AiAssistant.Core/Agent/AgentToolProposals.cs`
- 扩展 `get_save_memory` 返回结构：新增 `globalAgentsPath`、`globalAgentsMarkdown`、`globalRules`、`saveNotesMarkdown`，与当前档 `preferences` 明确区分。
- 扩展 `update_save_memory` 参数 Schema：
  - `operation`: `"set_preference" | "remove_preference" | "append_note" | "upsert_watch"`
  - `scope`: `"save" | "global"`（默认 `"save"`）
  - `key` / `value` / `note`（加上原有 `upsert_watch` 参数）
- 执行边界：
  - `scope == "global"` 时调用 `GlobalPreferencesStore`（即使主菜单未加载存档也允许写入 `AGENTS.md`）；
  - `scope == "save"` 时校验 `Save.IsLoaded` 与 `SaveBranchKey`，写入当前档 `SaveMemoryDocument`。

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Domain/PromptBuilder.cs`
#### `[MODIFY]` `src/Fm27AiAssistant.Core/Orchestration/AssistantSession.cs`
- `AssistantSession` 持有 `GlobalPreferencesStore`（保留原构造函数兼容性，未传时默认实例化），暴露：
  - `GlobalPreferencesStore GlobalPreferences { get; }`
  - `Task SetPreferenceAsync(string key, string value, string scope = "save", CancellationToken ct = default)`
  - `Task<bool> RemovePreferenceAsync(string key, string scope = "save", CancellationToken ct = default)`
  - `void SaveGlobalPreferencesMarkdown(string markdown)`
- `PromptBuilder.BuildAgentInitialPrompt`、`BuildWorldHeader` 与 `BuildGroundedContext` 同时注入全局偏好摘要（≤ 500 字符）与当前档偏好摘要（≤ 250 字符），并在 System Prompt 中明确：
  - 玩家说「全局 / 以后所有档 / 通用习惯」时调用 `update_save_memory(scope="global")`；
  - 玩家说「当前档 / 这支球队 / 本档」时调用 `update_save_memory(scope="save")`；
  - 全局与本档冲突时以**本档偏好优先**。

---

### Component 2 (WP2): 第 2 个 Tab（「存档记忆 / Memory」）显示修复与重构

#### 已查明的代码根因（`src/Fm27AiAssistant.Plugin/UI/InGameAssistantUi.cs`）
1. **顶部录入行横向挤压错位（L710–L742）**：`prefRow` 将带标签的 `_prefKeyField`、带标签的 `_prefValField` 与 `_savePrefButton` 水平并排塞入单行，在 `540px` 标准抽屉宽度下受 FM27 默认 USS `.unity-base-field__label` 最小宽度影响，产生标签截断、输入框重叠与按钮溢出。
2. **空白屏缺陷（L1486 / L1349–L1354）**：切到 Tab 2 时若 `_lastMemory is null`（首次打开或刚切换存档后 `SetChatBranch` 清空了 `_memoryScroll` 并置 `_lastMemory = null`），`RenderMemory()` 直接 `return` 且不展示占位文本，导致整个区域空白。
3. **无容器样式、无卡片层级、无删改与全局展示（L744–L750 / L1491–L1541）**：`_memoryScroll` 缺少深色背景与内边距；内部纯裸 `Label` 堆砌，长文本与哈希分支 Key 可读性差，无法删除偏好，也无法查看/编辑全局 `AGENTS.md`。

#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/UI/InGameAssistantUi.cs`
- **重写 `BuildMemoryTab()`**：
  - 顶部改为**垂直三行录入卡片**（`flexDirection: Column`，彻底消除横向挤压）：
    - 行 1：作用域切换分段按钮 **`[当前档]`** / **`[全局 AGENTS.md]`** + 右侧 **`[编辑全局原文]`** 折叠切换按钮；
    - 行 2：`偏好项` 输入框（显式约束 `.unity-base-field__label` 宽度 `54px`，容器 `minWidth = 0; flexShrink = 1`）；
    - 行 3：`内容` 输入框（`flexGrow = 1; minWidth = 0`）+ 右侧 **`[保存]`** 按钮（默认空值 + 清晰占位提示，不预填长字符串）；
  - 可折叠的 **`AGENTS.md` 多行原文编辑器**（`multiline = true`，固定高度 `130px`，带 `保存原文` / `取消` 按钮，点击「编辑全局原文」时展开并加载最新原文）；
  - `_memoryScroll` 统一样式：深色面板背景 `rgba(0.05,0.07,0.10,0.9)`、内边距 `8px`、圆角 `6px`、`StyleSlimScrollView`。
- **重写 `RenderMemory()`**：
  - 始终先渲染 **卡片 1：全局执教偏好（`AGENTS.md`）**（即使在主菜单或 `_lastMemory == null` 时也立即可见可编辑），列出路径、逐条结构化规则（每条带 `×` 删除按钮）及自由备注预览；
  - 若 `_lastMemory is null`，在下方渲染「正在读取当前存档记忆…」提示卡片并异步触发 `RefreshContextAsync()`，不再留白；
  - `_lastMemory` 就绪后依次渲染独立圆角卡片（均含标题栏、计数徽标与友好空状态文案）：
    - **卡片 2：当前存档与本档偏好**（展示俱乐部、存档文件名、短分支 ID、逐条本档偏好 + `×` 删除按钮）；
    - **卡片 3：已应用操作与回读**（带状态色标：`Applied` 绿、`PendingInGame` 琥珀、`Stale` 灰、`Unverified` 黄、`Failed` 红）；
    - **卡片 4：青训 / 外租 / 续约跟踪**；
    - **卡片 5：近期提案记录与对话滚动摘要**（有数据时展示）。
  - 所有动态新增节点执行 `ApplyFontRecursive(...)` 确保 FM27 中文字体生效。

#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/Bridge/LocalHttpBridge.cs`
- 新增诊断接口供自动化脚本核验：
  - `GET /preferences/global`（返回路径、原文与解析后的结构化条目）
  - `POST /preferences/global`（支持 `markdown` 整文更新或 `key`+`value` upsert）
  - `POST /preferences/delete`（按 `scope` + `key` 删除）

---

### Component 3 (WP3): 主动建议推送引擎与一键确认应用（默认全阶段）

#### `[NEW]` `src/Fm27AiAssistant.Core/Proactive/ProactiveModels.cs`
定义触发类型 `ProactiveTriggerKind`：
- 比赛日：`MatchScoreChanged`、`MatchRedCard`、`MatchYellowCardRisk`、`MatchFatigueDrop`、`MatchHalfTime`、`MatchDugoutHint`
- 非比赛日：`PreMatchLineupRisk`、`DoubleGameweekAlert`、`PostMatchSummaryReady`

定义 `ProactiveEventSignal`（含 `EventFingerprint`、`Kind`、`SaveBranchKey`、`MatchMinute`、`Headline`、`EvidenceSummary`、`Priority`）与 `ProactiveSuggestionCard`（含 `SuggestionId`、`SaveBranchKey`、`Signal`、`Summary`、`Proposal`、`GeneratedByRuleFallback`、`CreatedAtUtc`、`IsDismissed`）。

#### `[NEW]` `src/Fm27AiAssistant.Core/Proactive/ProactiveTriggerEngine.cs`
- 按 `SaveBranchKey` 隔离维护上一帧状态、已触发指纹集合 `HashSet<string>` 与最近推送时间戳：
  - `config.ProactiveAdviceMode == "off"` 时不触发；
  - `"match"` 仅评估比赛日触发器；
  - `"all"`（**默认**）同时评估比赛日与非比赛日触发器。
- **比赛日触发规则**：
  1. **比分变化（Priority 1）**：`HomeScore` / `AwayScore` 相对上一帧变化（忽略进入比赛的首帧 `0-0`），指纹 `{matchId}|Score|{home}-{away}`；
  2. **红牌事件（Priority 1）**：`RecentEvents` 新增 `RedCard`，指纹 `{matchId}|Red|{minute}|{summary}`；
  3. **半场节点（Priority 2）**：`Period` 首次切换至 `HalfTime`，指纹 `{matchId}|HalfTime`；
  4. **原生教练席提示（Priority 2）**：`DugoutHint` 非空且内容变化，指纹 `{matchId}|Dugout|{hash}`；
  5. **下半场体能下降（Priority 2）**：`Minute >= 55` 且至少 2 名场上首发体能 `< config.ProactiveFatigueThreshold`（默认 `70`）且未启用 `PressLessAggressively` / `TakeABreather`，指纹 `{matchId}|Fatigue|{minuteBucket}`；
  6. **黄牌高压风险（Priority 2）**：防守/后腰球员拿黄牌且当前启用了 `PressAggressively` / `GetPhysical`，指纹 `{matchId}|YellowRisk|{playerId}`。
- **非比赛日触发规则（`ProactiveAdviceMode == "all"`）**：
  1. **赛前首发风险（Priority 2）**：`ContinueFlowState == "SubmitTeam"` 且首发含伤停或体能 `< 75%` 球员，指纹 `PreMatch|{date}|{opponent}|LineupRisk`；
  2. **双赛周训练提醒（Priority 3）**：本周赛程 `MatchesThisWeek >= 2` 且当前非比赛中，指纹 `Training|{weekLabel}|DGW`；
  3. **赛后复盘就绪（Priority 3）**：检测到新 `LastMatchReport.MatchId`，指纹 `PostMatch|{matchId}`。
- **防刷屏与去重护栏**：
  - 同一 `EventFingerprint` 在该分支内绝不重复推送；
  - Priority ≥ 2 受 `config.ProactiveCooldownSeconds`（默认 `90s`）节流；Priority 1（比分/红牌）仅受 `15s` 短防抖限制。

#### `[NEW]` `src/Fm27AiAssistant.Core/Proactive/ProactiveAdvisorService.cs`
- 异步后台生成建议，不阻塞主线程与玩家手动对话：
  1. 拉取完整快照并核对 `SaveBranchKey` 未切换；
  2. **异步 LLM 生成**：读取配置项 `config.ProactiveThinkingMode`（默认 `"off"`，允许玩家设为 `"off" | "low" | "high" | "max"`；`off` 时超时上限 `10s`，开启思考时使用 `Math.Min(config.TimeoutSeconds, 35)` 秒），注入触发事件摘要 + 当前比赛/赛前快照 + 全局/本档偏好，开放对应提案工具（比赛中仅开放 `propose_live_tweak`，最多 1 轮工具调用），产出 1–2 句精炼建议与最多 1 条经 `ValidateProposal` 校验的 `ActionProposal`；
  3. **离线 / 超时确定性兜底**：若 LLM 不可用或超时，由 `LiveMatchAnalyzer` / `PreMatchAnalyzer` 按规则生成确定性建议卡（例如 60'+ 领先且体能下降 → 暂存 `PressLessAggressively`；70'+ 落后 → 暂存 `PlayWithMoreUrgency`；赛前伤停 → 提示替换目标并附依据）；
  4. 若包含 `Proposal`，同步落盘至当前档 `PendingProposals`，回调 UI 展示。

#### `[MODIFY]` `src/Fm27AiAssistant.Core/Config/AssistantConfig.cs`
新增配置项（同步维护 `Clone()` 与 `Validate()`）：
- `public string ProactiveAdviceMode { get; set; } = "all";`（有效值：`"off" | "match" | "all"`，**默认 `"all"`**）
- `public string ProactiveThinkingMode { get; set; } = "off";`（有效值：`"off" | "low" | "high" | "max"`，经 `NormalizeThinkingMode` 规范化，**默认 `"off"`**）
- `public int ProactiveCooldownSeconds { get; set; } = 90;`（范围 `15..600`）
- `public int ProactiveFatigueThreshold { get; set; } = 70;`（范围 `50..85`）
- `public bool ProactiveToastEnabled { get; set; } = true;`

#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/Runtime/GameStateReader.cs`
- 在 `CaptureLightHeaderOnMainThread()` 的比赛态分支中，利用已缓存的 `MatchFieldPaths` 轻量补读 `MatchDugoutSelectedEventType` / `MatchDugoutSelectedEventTweakId`（不触发 50,000 节点全树扫描，维持 `< 2ms`）；
- 在 `InGameAssistantUi.TickOnMainThread()` 中按 `1.5s` 轻量头 + 比赛中每 `6s` 异步采样体能/红黄牌状态驱动 `ProactiveTriggerEngine`。

#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/UI/InGameAssistantUi.cs`
#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/Bridge/LocalHttpBridge.cs`
- **右侧拉手未读徽章**：存在未读主动建议时，拉手边框切换琥珀高亮并展示未读数（如 `●1`）；打开抽屉后自动清零未读角标。
- **抽屉关闭时的轻量浮条（Toast Card）**：
  - 当 `ProactiveToastEnabled == true` 且抽屉收起时，在拉手左侧渲染宽度 `340px` 的半透明卡片，含触发标题（如 `⚡ 67' 领先 1-0 · 体能偏低`）、1–2 句建议、前后对比（若有 `Proposal`）及 3 个按钮：**`[✓ 确认并应用]`** / **`[打开对话]`** / **`[忽略]`**；
  - 鼠标未悬停时 `12s` 自动隐藏浮条（仍保留拉手红点及对话流内的完整建议卡片）；点击「✓ 确认并应用」直接在浮条原地显示执行与回读状态（`PendingInGame` / `Applied` / `Stale`）。
- **抽屉打开时**：作为带 `⚡ 主动建议` 标识的特殊气泡插入对话流，复用既有 `BuildInlineProposalCard`（不清空、不抢占玩家输入框焦点）。
- **模型设置页**：新增「主动推送模式」（`全阶段 / 仅比赛中 / 关闭`）、「主动推送思考模式」（复用 `BuildThinkingModeSelector`，`关闭 / 低 / 高 / 极高`，默认 `关闭`）与「抽屉收起时浮条提醒」开关。
- **HTTP 诊断接口**：新增 `GET /proactive/status`、`POST /proactive/trigger`（支持脚本注入事件验证 UI 与应用链路）、`POST /proactive/dismiss`。

---

### Component 4 (WP4): 更多 FM27 原生写入与招募页深度读回

> 下列每一项均须**先在 FM27 `27.1.1` 实机核对绑定路径、参数类型与回读验证**，确认稳定后再在 `AgentToolRegistry` 开放对应工具参数。

#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/Runtime/GameActionExecutor.cs`
#### `[MODIFY]` `src/Fm27AiAssistant.Plugin/Runtime/GameStateReader.cs`
#### `[MODIFY]` `src/Fm27AiAssistant.Core/Agent/AgentToolRegistry.cs`
#### `[MODIFY]` `src/Fm27AiAssistant.Core/Agent/AgentToolProposals.cs`
1. **球员个人临场微调（`TogglePlayerTacticalTweak`）**：
   - 结合 `FM.UI.dll` 已核实的 `FM.UI.ToggleTacticalTweakEvent.TargetPlayer`（`TypedValue`）与 `TacticalTweakHandlerModule.GetIndividualTweakEntries`，读取个人微调枚举（`KeepItSimple` / `MakeSomethingHappen` / `ExpressYourself` / `StickToThePlan` / `EngageYourOpponent` / `EaseOff` 等）并在 `TacticActiveTweaks` / `TacticPendingTweakOps` 中按 `TacticTweakTargetPlayerIndex` 核对回读。
2. **赛中换人（`MakeMatchSubstitution`）**：
   - 实机核验 `EventFmxSwapPlayers` / `FM.UI.SwapPlayersEvent` 及 `SubsRemaining` 绑定，校验换人名额、下场/上场球员资格与换人后场上阵容回读。
3. **赛前单名球员有球/无球角色写入（`ApplyPreMatchRole`）**：
   - 实机核验 `EventFmxTacticQuickChangeRole` 或战术页 `SIDropdown` 角色选择器触发并回读 `Starters[slot].InPossessionRole` / `OutOfPossessionRole`。
4. **球探候选与职员招募页深度读回**：
   - 当玩家打开球探搜索/候选名单或职员应聘页面时，读取可见列表绑定补全 `Scouting.Candidates`（保留 `11-14` 遮蔽区间）与 `Staff.CandidateStaff`（保留文字/数字粒度）。

---

## 4. 多 Agent 工作包拆解（WP1–WP5）

| 工作包 | 负责文件 | 依赖 | 完成标志 |
| --- | --- | --- | --- |
| **WP1：全局 `AGENTS.md` + 分档双层偏好** | `Core/Memory/GlobalPreferencesStore.cs`、`Core/Models/MemoryModels.cs`、`Core/Domain/PromptBuilder.cs`、`Core/Agent/AgentToolRegistry.cs`、`AgentToolExecutor.cs`、`AgentToolProposals.cs`、`Core/Orchestration/AssistantSession.cs` | 无 | 全局 `AGENTS.md` 原子读写、本档覆盖全局优先级、主菜单可写全局/切档隔离单测全绿 |
| **WP2：第 2 个 Tab 显示修复与偏好管理重构** | `Plugin/UI/InGameAssistantUi.cs`（`BuildMemoryTab`/`RenderMemory`）、`Plugin/Bridge/LocalHttpBridge.cs`（`/preferences/*`） | WP1 | 标准/宽屏均无挤压重叠与空白屏、支持全局/本档双卡片增删与 `AGENTS.md` 原文编辑，FM27 实机截屏通过 |
| **WP3：主动建议推送引擎与一键应用 UI** | `Core/Proactive/ProactiveModels.cs`、`ProactiveTriggerEngine.cs`、`ProactiveAdvisorService.cs`、`Core/Config/AssistantConfig.cs`、`Plugin/Runtime/GameStateReader.cs`、`Plugin/UI/InGameAssistantUi.cs`（浮条/红点/设置）、`LocalHttpBridge.cs`（`/proactive/*`） | WP1 | 默认全阶段触发 + 指纹去重 + 冷却 + 离线兜底单测全绿；FM27 比赛实机浮条一键确认应用 + `Stale` 拦截通过 |
| **WP4：个人微调 / 换人 / 角色写入与招募读回** | `Plugin/Runtime/GameActionExecutor.cs`、`Plugin/Runtime/GameStateReader.cs`、`Core/Agent/AgentToolRegistry.cs`、`AgentToolProposals.cs` | 无（与 WP1 并行时注意合并 `AgentToolRegistry`） | 仅开放已在 FM27 `27.1.1` 实机验证写入与回读通过的动作 |
| **WP5：自动化测试、实机验收与 `v0.3.0` 发行** | `tests/Fm27AiAssistant.Core.Tests/V030AcceptanceTests.cs`、`docs/ACCEPTANCE_CHECKLIST.md`、`HANDOFF.md`、`CHANGELOG.md`、`README.md`、`README.en.md`、`Directory.Build.props`、`Plugin.cs` | WP1–WP4 | 0 警告 0 错误、≥ 32 项测试全绿、FM27 实机全链路验收、打包并推送 `v0.3.0` |

---

## 5. 验证与验收标准

### 5.1 自动化构建与测试（WSL `Codex-Ubuntu`）

```bash
dotnet build Fm27AiAssistant.slnx -c Release && \
dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release --no-build
```

要求 **0 Warning / 0 Error**，现有 **22 项测试全绿**，并新增以下至少 **10 项测试**（`tests/Fm27AiAssistant.Core.Tests/V030AcceptanceTests.cs`）：
1. `GlobalPreferences_MarkdownReadWrite_PreservesUserSectionsAndUpsertsRules`
2. `Preferences_SaveScopeOverridesGlobalScope_AndStaysIsolatedAcrossBranches`
3. `AgentTool_UpdateMemory_WritesGlobalAgentsMdOnMainMenu_AndGuardsSaveScope`
4. `ProactiveTrigger_ScoreChangeAndRedCard_FireImmediatelyAndDeduplicate`
5. `ProactiveTrigger_FatigueAndDugout_RespectCooldownAndModeFilter`
6. `ProactiveTrigger_AllMode_DetectsPreMatchDoubleGameweekAndPostMatch`
7. `ProactiveAdvisor_LlmOffline_FallsBackToDeterministicProposalCard`
8. `ProactiveSuggestion_StaleScoreDrift_BlocksConfirmAndRequiresRefresh`
9. `ProactiveConfig_ValidationAndCloning_DefaultsToAllNormalizesThinkingModeAndClampsBounds`
10. `LiveDgxIntegration_ProactiveMatchSuggestion_GeneratesValidTweakProposal`（本机存在 DGX 密钥时执行）

### 5.2 FM27 `27.1.1` 实机验收要点

1. **双层偏好**：通过对话让 Agent 写入 1 条全局偏好（核对 `%LOCALAPPDATA%\FM27AiAssistant\AGENTS.md` 落盘且换档后仍生效）和 1 条当前档偏好（换档确认不泄漏）；手动修改 `AGENTS.md` 后重启或新对话验证立即生效。
2. **第 2 个 Tab 修复**：在 `540px` 标准宽度与 `740px` 宽屏、主菜单与载入存档态下均核验 Tab 2 布局无错位/重叠/空白，全局/本档增删与原文编辑均即时刷新。
3. **主动推送与一键应用**：
   - 默认 `all` 模式下验证赛前/双赛周/比赛日事件能触发推送；
   - 抽屉关闭状态下进入比赛，观察比分变化或体能下降时拉手亮起未读红点并弹出浮条，在浮条直接点 **「✓ 确认并应用」** 验证原生微调生效并回读；验证比分变化触发 `Stale` 与设置切为 `关闭` 后静音。
4. **WP4 实机验证**：在单机测试存档分别验证个人临场微调、赛中换人、赛前角色修改与球探/职员招募页读回。
