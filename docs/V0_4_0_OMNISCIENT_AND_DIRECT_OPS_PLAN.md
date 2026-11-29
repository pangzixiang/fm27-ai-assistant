# FM27 AI 助教 — v0.4.0 全知免切页读取、直连原生写入与点击跳转方案（多 Agent 交接文档）

> **文档用途**：本文件为已获用户确认、且基于 FM27 `27.1.1.2511875` 实机只读探测证据（完整原始报告留存于本机 `.local/v040-probe-report.txt`）落盘的 **`v0.4.0`** 迭代与交接实施方案（基线版本 `v0.3.0`，提交 `beb096b`）。接手 Agent 阅读本文件及 [HANDOFF.md](../HANDOFF.md)、[AGENTS.md](../AGENTS.md) 后，即可直接按 **WP1–WP5** 推进实现、单元测试与 FM27 `27.1.1` 实机验收。

---

## 1. 已确认的产品决策与核心定位

1. **统一全知模式（默认且唯一，不增加「真实球探 / 全知」切换开关）**：
   - 不再局限于「只读当前画面球探遮蔽区间」，直接通过 FM27 原生 IL2CPP 绑定层（`SI.Bindable` + `FM.UI.PersonReference`）免切页读取球员**全部 40+ 项显性属性、全部 13 项隐藏属性、15 项位置熟练度、体能/疲劳/伤病风险、性格、最佳有球/无球角色与感知潜力**。
   - **全程零 C++ 裸内存偏移扫描**：全部走 FM27 原生属性名与强类型事件，抗补丁更新、无内存崩溃风险。
2. **能直接应用的免切页直接应用；仍需页面控件的操作提供「点一下才跳、跳后应用」**：
   - 优先打通 FM27 原生直连事件（如 `FM.UI.RoleOptionEvent`、`FM.UI.TeamTrainingChangeEvent`、`FM.UI.ToggleTacticalTweakEvent`、`FM.UI.QuickChangeTacticInstructionEvent`），玩家确认后**无需切页即可原地执行并回读**。
   - 仅当某项读取/写入仍强依赖特定页面控件（如浏览外部球员数据库、查看完整球员档案或未直连事件的 UI 操作）时，才在对话或提案卡中给出 **「↗ 前往对应页面」 / 「↗ 跳转并应用」一键按钮**——**绝不静默抢切玩家当前画面**。
3. **补齐工具缺页提示与双层主动推送**：
   - 工具在任何仍需切页的边缘场景返回结构化 `navigationHint` + `targetPanelKey`，Agent 明确提示并附带一键跳转入口。
   - 主动推送扩展为「**全局免切页事件**（新增收件箱未读/要闻、伤停/停赛变动、外租与青训重点观察、合同预警）+ **进页上下文轻建议**（打开外部球员档案/球员库/职员库/训练日历时按全知数据给出针对性点评）」。

---

## 2. FM27 `27.1.1.2511875` 实机探测铁证（2026-11-29）

以下全部来自 `v030-acceptance-A.fm`（北京国安，未切换任何页面）通过 `SI.Bindable` 实机绑定与 1.5s 预热回读结果（完整 1,155 行原始输出见 `.local/v040-probe-report.txt`）：

### 2.1 `FM.UI.PersonReference` 免切页全知读回（共 1,302 个属性，无需购 IGE DLC）

通过将 `Human.Team.Players[i]`（或任意 `PersonReference`）写入虚拟绑定节点（如 `fm27ai.g{N}.person.{id}`）后直接绑定子路径，**在战术/首页/任意画面均实测返回非空对象**：

| 类别 | 实测非空属性名（FM27 `27.1.1`） | 实测返回类型 | 说明 |
| --- | --- | --- | --- |
| **全部显性属性（40+）** | `AttributeFinishing`、`AttributePassing`、`AttributePace`、`AttributeDecisions`、`AttributeDribbling`、`AttributeAcceleration`、`AttributeAgility`、`AttributeBalance`、`AttributeJumpingReach`、`AttributeNaturalFitness`、`AttributeStamina`、`AttributeStrength`、`AttributeCorners`、`AttributeCrossing`、`AttributeFirstTouch`、`AttributeFreeKicks`、`AttributeHeading`、`AttributeLongShots`、`AttributeLongThrows`、`AttributeMarking`、`AttributePenaltyTaking`、`AttributeTackling`、`AttributeTechnique`、`AttributeAggression`、`AttributeAnticipation`、`AttributeBravery`、`AttributeComposure`、`AttributeConcentration`、`AttributeDetermination`、`AttributeFlair`、`AttributeLeadership`、`AttributeMovement`（无球跑动）、`AttributePositioning`、`AttributeTeamwork`、`AttributeVision`、`AttributeWorkRate` + 门将 11 项（`AttributeAerialReach`、`AttributeCommandOfArea`、`AttributeCommunication`、`AttributeEccentricity`、`AttributeHandling`、`AttributeKicking`、`AttributeOneOnOnes`、`AttributeReflexes`、`AttributeRushingOut`、`AttributeTendencyToPunch`、`AttributeThrowing`） | `SI.Bindable.DynamicReference` | 接手 Agent 需核实 `DynamicReference` 内部值字段名（如 `Value` / `PropertyValue` / `DisplayValue`），经 `BindingAccess.ReadDynamicRecordFields` 一次读出精确整数 |
| **全部 13 项隐藏属性** | `Consistency`（稳定性）、`ImportantMatches`（大赛发挥）、`InjuryProneness`（伤病倾向）、`Dirtiness`（肮脏）、`Versatility`（多面性）、`AttributeAdaptability`（适应性）、`AttributeAmbition`（野心）、`AttributeControversy`（争议）、`AttributeLoyalty`（忠诚）、`AttributePressure`（抗压）、`AttributeProfessionalism`（职业素养）、`AttributeSportsmanship`（体育精神）、`AttributeTemperament`（情绪控制） | `SI.Bindable.DynamicReference` | **无 IGE DLC、不开球员档案页直接可读！** |
| **15 项位置熟练度** | `AbilityGoalkeeper`、`AbilityCentreBack`、`AbilityLeftBack`、`AbilityRightBack`、`AbilityLeftWingBack`、`AbilityRightWingBack`、`AbilityDefensiveMidfielder`、`AbilityCentreMidfielder`、`AbilityLeftMidfielder`、`AbilityRightMidfielder`、`AbilityAttackingMidfielder`、`AbilityLeftWinger`、`AbilityRightWinger`、`AbilityForward` | `DynamicNumber` | 免切页精准量化球员多位置适配度 |
| **状态、角色与潜力** | `PerceivedPotentialAbility`、`Fatigue`、`OverallInjuryRisk`、`Personality`（如 `尽忠竭力`）、`BestRole`（如 `门将`）、`BestOOPRole`（如 `门线型门将`）、`TransferValueRange`（`DynamicReference`） | `DynamicNumber` / `String` / `DynamicReference` | 建议 WP1 顺带核实 `CurrentAbilityStarRange`、`PotentialAbilityStarRange`、`CurrentAbilityScore`、`PotentialAbilityScore` 与 `CoachCurrentAbilityStarRange` |
| **实测受 IGE DLC 门控项** | `PlayerCurrentAbility`、`PlayerPotentialAbility`、`DebugIsWonderkid`、`Human.Club.Editor`、`IGE.IGEEditor` / `IGEPanel` / `IGEObject` | `null` / `NullReference` | 未启用 IGE DLC 时返回空；**核心策略是：以全套 40+ 显性属性 + 13 项隐藏属性 + 15 项位置能力 + `PerceivedPotentialAbility` / 星级为主力，若某存档启用了 IGE 且 `PlayerCurrentAbility`/`PlayerPotentialAbility` 非空则自动附带精确 CA/PA** |

### 2.2 免切页全局根数据（`Human` / `Human.Team` / `Human.Club`）

以下路径在未切换页面的情况下全部实测返回**非空数据**：

- **训练与日历**：
  - `Human.TrainingCalendar` → `FM.UI.CalendarReference`
  - `Human.CustomTrainingSchedule` → `FM.UI.CustomTrainingScheduleReference`
  - `Human.Team.PlayersAvailableForTraining` → `List<TypedValue>`（实测 `Count=23`）
  - `Human.Team.CoachingStaffDropdownList` → `List<TypedValue>`（实测 `Count=9`）
- **收件箱 / 经理中心**：
  - `Human.NumberUnreadMessages` → `DynamicNumber`
  - `Human.HumanPortalUnreadMessages` → `List<TypedValue>`
  - `Human.HumanPortalNewMessages` → `List<TypedValue>`
- **伤病、停赛、报名、士气与导师组**：
  - `Human.Team.CurrentInjuryList` → `List<TypedValue>`（实测 `Count=3`）
  - `Human.Team.AllCompsActiveBans` → `List<TypedValue>`（实测 `Count=4`）
  - `Human.Team.HappinessIssuesPlayers` → `List<TypedValue>`
  - `Human.Team.NextSquadRegistration` → `FM.UI.SquadRegistrationEditSession`
  - `Human.Team.MentoringGroups` → `List<TypedValue>`
- **外租、青训、引援目标与财务债务**：
  - `Human.Club.PlayersOutOnLoan` → `List<TypedValue>`（实测 `Count=8`）
  - `Human.Club.DevelopmentPlayersOnLoanReportText` → `String`（实测 `"外租的球员大部分感到高兴。"`）
  - `Human.Club.DevelopmentPlayersOnesToWatch` → `List<TypedValue>`（实测 `Count=1`）
  - `Human.Club.PlayerTargetsList` → `DynamicReference`
  - `Human.Club.DofTransferTargets` → `FM.UI.DofTransferTargetsReference`
  - `Human.Club.DebtsAndLoansData` → `List<TypedValue>`（实测 `Count=4`）
  - `Human.Club.AffiliatesSharedScoutingKnowledge` → `List<TypedValue>`（实测 `Count=2`）
  - `Human.Club.DaysUntilYouthIntake` → `DynamicNumber`
- *(待 WP2 补探)*：`Human.HumanShortlists` 直接挂 `Human` 返回空，需核实是否需附带 `Shortlist` 作用域上下文或通过 `DofTransferTargets` / `PlayerTargetsList` 读取。

### 2.3 原生直连写入事件（`FM.UI.dll` & `FM.GamePlugin.dll`）

| 动作 | 原生事件 / 枚举 | 关键字段（已从 `FM.UI.dll` 核实） | 目标 |
| --- | --- | --- | --- |
| **赛前单名球员有球/无球角色写入** | `FM.UI.RoleOptionEvent` | `Tactic` (`InteropReference`), `InPossession` (`TypedValue`), `SelectionIndex` (`TypedValue`), `PositionMask` (`TypedValue`), `Person` (`TypedValue`), `Data` (`TypedValue`) | **免切页直连写入 + 原生回读** |
| **团队周训练写入** | `FM.UI.TeamTrainingChangeEvent` + `FM.GamePlugin.InteropEventIDs` (`EventFmxConfirmTrainingSession*`, `EventFmxSetTrainingIntensity`) | `TeamTrainingTarget`, `SingleTrainingTarget`, `Data`, `TeamEventID`, `SingleEventID` | 实机验证免切页（或从 `Human.TrainingCalendar`）写入周课表与强度 |
| **个人临场微调** | `FM.UI.ToggleTacticalTweakEvent` | `Target` (`MatchTacticReference`), `Tweak` (`TacticalTweakEntry`), `TargetPlayer` (`TypedValue`), `TurnOff` (`bool`) | 将 `TargetPlayer` 从纯 `int` 修正为实机匹配对象（优先试 `FM.UI.MatchPlayerReference` / `sbyte` / `byte`）直至 `pendingPlayerTweaks.targetPlayerIndex == slotIndex` |
| **团队战术指令微调** | `FM.UI.QuickChangeTacticInstructionEvent` / `FM.UI.ModifyTacticEvent` | `TargetHandler` / `Target`, `Data`, `SecondaryData`, `Team` | 实机验证后再决定开放范围 |
| **比赛日换人** | `FM.UI.MatchPlayerMenuEvent`（或球员条 `PlayerMenuOption.SUBSTITUTE_OFF` 行派发） | `Target` (`MatchTacticReference`), `Data` (`TypedValue`) | 实机验证扣减 `SubsRemaining` 且 `HasLiveLineupReadback` 确认换上球员后再开放 |

### 2.4 原生页面跳转（已实测加载的 `SI.Bindable.PanelID`）

通过 `SI.Bindable.Events.OpenPanelEvent`（`PanelID`、`Arguments`、`CheckForExistingOpenedPanel`）或 `FM.UI.OpenSubtabEvent`（`SubtabPanelID`、`MainTabPanelID`、`ObjectUniqueID`、`SecondaryTab`）实现**点击才跳**：

- `TacticalPlannerTool` (`id=195478016`, 战术)
- `TrainingScreen` (`id=305880064`, 训练)
- `SquadScreen` (`id=1355920640`, 阵容)
- `RecruitmentScreen` (`id=445212160`, 招募)
- `PortalScreen` (`id=989379584`, 经理中心 / 收件箱)
- `PlayerReport` (`id=2208093440`, 球员报告)
- `PlayerInstructionRoleEditCard` (`id=2831727104`, 球员角色)
- `PlayerInstructionsCard` (`id=862320640`, 球员指令)
- `ClubProfileCard` (`id=3051211776`, 俱乐部资料)
- `CompetitionFixturesTool` (`id=4035196416`, 比赛日程表)

---

## 3. 架构总览与工作包拆解（WP1–WP5）

```mermaid
flowchart LR
    subgraph Read["WP1–WP2: 全知免切页读取层"]
        P["PersonReference 全知拉取<br/>40+显性 + 13隐藏 + 15位置 + 性格/疲劳/风险"]
        G["Human.* 全局拉取<br/>训练日历 / 收件箱 / 伤停禁赛 / 外租青训 / 目标"]
        D["任意 ID 查人<br/>DatabaseRecordReference(Person, index)"]
    end

    subgraph Write["WP3: 直连原生写入与点击跳转"]
        Dir["直连事件执行器<br/>RoleOptionEvent / TogglePlayerTweak / TeamTrainingChangeEvent"]
        Nav["UiNavigator (OpenSubtabEvent / OpenPanelEvent)<br/>仅玩家点击按钮时跳转，绝不静默抢屏"]
    end

    subgraph Agent["WP4: Agent 工具、缺页提示与双层主动推送"]
        Tools["扩展工具输出 + 统一 navigationHint"]
        UI["对话内「↗ 前往页面」与提案「↗ 跳转并应用」按钮"]
        Pro["全局事件（收件箱/伤停/外租）+ 进页上下文轻建议"]
    end

    Read --> Agent
    Write --> Agent
```

### 工作包明细

| 工作包 | 负责文件 | 依赖 | 完成标志 |
| --- | --- | --- | --- |
| **WP1：球员全知属性 + 13 项隐藏属性免切页读回** | `Core/Models/GameContextModels.cs`（新增 `HiddenAttributes`、`PositionalAbilities`、`Personality`、`Fatigue`、`InjuryRisk`、`CurrentAbility`、`PotentialAbility`、`PerceivedPotential` 字段）、`Plugin/Runtime/GameStateReader.cs`（实现 `ReadOmniscientPersonProfile(PersonReference)` + 动态记录值解码）、`Core/Agent/AgentToolExecutor.cs`（`get_player_detail` / `get_squad` 透出全知字段） | 无 | 无需打开球员档案页，对队内任意球员（及可见候选球员）即可返回全部 40+ 显性属性、13 项隐藏属性、15 项位置熟练度、疲劳/伤病风险与性格；若 IGE 已开启则同步返回精确 CA/PA |
| **WP2：全局免切页扩展（训练日历、收件箱、伤停禁赛、外租青训与招募）** | `Core/Models/GameContextModels.cs`、`Plugin/Runtime/GameStateReader.cs`（接入 `Human.TrainingCalendar` / `CustomTrainingSchedule`、`Human.HumanPortalUnreadMessages` / `NewMessages`、`Human.Team.CurrentInjuryList` / `AllCompsActiveBans`、`Human.Club.PlayersOutOnLoan` / `DevelopmentPlayersOnesToWatch` / `PlayerTargetsList` / `DofTransferTargets`）、`Core/Agent/AgentToolRegistry.cs` & `AgentToolExecutor.cs`（新增 `get_inbox_and_alerts` 或扩展既有工具 + 所有工具统一 `navigationHint`） | WP1 | 不切页即可读回外租 8 人、伤病/停赛名单、收件箱未读要闻、训练日历/可用人数；任何仍需切页的空结果必带标准 `navigationHint` 与 `targetPanelKey` |
| **WP3：直连原生写入闭环 + 点击式一键跳转导航** | `Plugin/Runtime/GameNavigator.cs`（新：基于 `OpenSubtabEvent` / `OpenPanelEvent` + 已加载 `PanelID` 映射表提供 `NavigateTo(panelKey, objectUniqueId?)`）、`Plugin/Runtime/GameActionExecutor.cs`（实机闭环 `ApplyPreMatchRole` 经 `FM.UI.RoleOptionEvent` 免切页写入、修复 `TogglePlayerTacticalTweak` 的 `TargetPlayer` 映射直至 `targetPlayerIndex == slotIndex`、验证 `TeamTrainingChangeEvent` 与 `MatchPlayerMenuEvent`）、`Plugin/Bridge/LocalHttpBridge.cs`（新增 `POST /ui/navigate` 诊断接口）、`Core/Agent/AgentToolRegistry.cs`（仅开放 100% 实机回读通过的新动作） | 无 | 至少 `ApplyPreMatchRole`（免切页）与 `TogglePlayerTacticalTweak`（精准槽位）通过 FM27 `27.1.1` 实机写入与回读；`POST /ui/navigate` 可精准跳到战术/训练/招募/经理中心/指定球员档案；绝不静默切页 |
| **WP4：UI「点一下才跳」按钮 + 双层主动推送升级** | `Core/Proactive/ProactiveModels.cs`、`ProactiveTriggerEngine.cs`、`ProactiveAdvisorService.cs`、`Plugin/UI/InGameAssistantUi.cs`、`Core/Domain/PromptBuilder.cs` | WP1–WP3 | 1. 提案卡/缺页提示渲染 `[↗ 前往对应页面]` 或 `[↗ 跳转并应用]` 按钮（仅玩家点击时触发跳转）；<br>2. 新增全局主动触发器（收件箱重要/伤病/报价消息、停赛与合同倒计时预警）与进页上下文触发器（打开外部球员档案/球员库/职员库/训练日历时按全知属性推送 1 条精炼建议）；<br>3. 全知数据自动融入赛前/临场/引援/训练分析与主动建议（如识别高伤病倾向/低大赛发挥/低稳定性风险） |
| **WP5：自动化测试、FM27 `27.1.1` 实机验收与 `v0.4.0` 发布** | `tests/Fm27AiAssistant.Core.Tests/V040AcceptanceTests.cs`、`docs/ACCEPTANCE_CHECKLIST.md`、`HANDOFF.md`、`CHANGELOG.md`、`README.md`、`README.en.md`、`Directory.Build.props`、`Plugin.cs` | WP1–WP4 | 0 警告 0 错误、现有 41 项 + ≥ 10 项 `V040AcceptanceTests` 全绿；FM27 `27.1.1` 实机全链路验收；打包并发布 `v0.4.0` |

---

## 4. 关键工程实现注意事项（供接手 Agent 避坑）

1. **`DynamicReference` 属性值解码（WP1 首步核对）**：
   - 实机已确认 `Person.AttributeFinishing`、`Person.Consistency`、`Person.ImportantMatches`、`Person.InjuryProneness` 等均返回 `SI.Bindable.DynamicReference`。
   - WP1 开工第一步先调用 `BindingAccess.ReadDynamicRecordFields(rec)` 打印其中 1 条样本的内部字段名（常见为 `PropertyValue` / `Value` / `DisplayValue` / `MinValue` / `MaxValue`），确认精确数字字段后再批量解析 40+ 显性 + 13 隐藏属性。
2. **避免单次快照过重（性能红线）**：
   - **不要**在每次 `CaptureLightHeaderOnMainThread()` 或全队 `CaptureOnMainThread()` 时一次性把 27 名球员 × 70 个属性（~1,890 条绑定）全绑死。
   - **正确做法**：
     - 全队列表仅拉轻量汇总（已有字段 + `Personality` / `Fatigue` / `OverallInjuryRisk` / `PerceivedPotentialAbility` / `BestRole` / `BestOOPRole`）；
     - 完整 40+ 显性 + 13 项隐藏 + 15 项位置能力在 **`get_player_detail`（按需按单名球员）** 或 **进页查看单个球员 / 筛选 Top 候选** 时懒绑定读取并按 `(SaveBranchKey, PlayerId, CurrentDate)` 短期缓存，保证主线程轻量头仍 `< 2 ms`。
3. **无 IGE DLC 下的 CA/PA 兼容**：
   - 不强依赖 `PlayerCurrentAbility` / `PlayerPotentialAbility` 非空；若为空则自动结合 40+ 精确属性 + 15 位置熟练度 + `PerceivedPotentialAbility` / 星级做综合评估，不向用户报错；若用户已启 IGE 且返回数值则直接展示精确 `CA / PA`。
4. **严格遵守架构与安全红线**：
   - `Fm27AiAssistant.Core` 保持 `net6.0` 且零 Unity/BepInEx 依赖；
   - 所有写入操作仍必须经玩家确认、执行前做状态/分支/`Stale` 校验、执行后做实机回读；
   - 仅当某项直连写入（`RoleOptionEvent`、`TogglePlayerTacticalTweak`、`TeamTrainingChangeEvent`、`MatchPlayerMenuEvent`）在 FM27 `27.1.1` 实机验证写入+回读 100% 通过后，才在 `AgentToolRegistry` 对模型开放。

---

## 5. 验证与验收标准

### 5.1 自动化构建与测试（WSL `Codex-Ubuntu`）

```bash
dotnet build Fm27AiAssistant.slnx -c Release && \
dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release --no-build
```

要求 **0 Warning / 0 Error**，既有 **41 项测试全绿**，并在 `tests/Fm27AiAssistant.Core.Tests/V040AcceptanceTests.cs` 新增至少 **10 项测试**：
1. `OmniscientPlayerProfile_FormatsExplicitHiddenAndPositionalAttributes_InToolAndPrompt`
2. `OmniscientPlayerProfile_DegradesGracefully_WhenIgeCaPaUnavailable`
3. `ToolExecutor_MissingScreenData_ReturnsStandardNavigationHintAndPanelKey`
4. `DirectProposal_PreMatchRoleAndPlayerTweak_ValidateSlotPlayerIdAndStageSafely`
5. `ProactiveTrigger_GlobalInboxInjuryAndBanEvents_FireWithoutScreenSwitch`
6. `ProactiveTrigger_OnScreenPlayerCardAndRecruitment_DeduplicateAndRespectCooldown`
7. `ProactiveAdvisor_HighlightsHiddenAttributeRisks_InjuryConsistencyAndBigMatches`
8. `NavigationAction_NeverTriggersAutomaticallyWithoutExplicitClick`
9. `OmniscientCache_IsolatesAcrossSaveBranches_AndInvalidatesOnDateChange`
10. `LiveDgxIntegration_OmniscientPlayerEvaluation_CitesHiddenAttributesAndRoleFit`（本机存在 DGX 密钥时执行）

### 5.2 FM27 `27.1.1` 实机验收要点
1. **免切页全知读回**：停在首页/战术页（不点开任何球员档案），问助教任意一名首发或替补（如张玉宁/侯森/林良铭）的完整技术/精神/身体属性与隐藏属性（稳定性、大赛发挥、伤病倾向、职业素养、抗压、野心）及多位置熟练度，核对全部返回真实非空值。
2. **免切页全局扩展**：停在首页核对伤病名单、停赛名单、外租 8 人、未读收件箱与训练日历均能免切页读回。
3. **直连写入与点击跳转**：
   - 停在**非战术页**确认执行 `ApplyPreMatchRole`（`FM.UI.RoleOptionEvent`）验证免切页生效并回读；
   - 比赛日确认执行 `TogglePlayerTacticalTweak`（如对林良铭启用 `KeepItSimple`），验证 `pendingPlayerTweaks` 回读精确 `targetPlayerIndex == 9` 且取消后回读停用；
   - 缺页/点击跳转场景验证点击 `[↗ 前往对应页面]` 后 FM27 准确跳转至目标面板（战术/训练/招募/指定球员档案），且不点击时绝不静默切页。
4. **双层主动推送**：验证收件箱要闻/伤停预警在任意页面触发，以及点开球员库/球员档案时触发含全知隐患分析的轻建议浮条。
