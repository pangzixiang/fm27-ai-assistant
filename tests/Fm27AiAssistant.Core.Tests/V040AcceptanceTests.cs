using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Proactive;
using Fm27AiAssistant.Core.Skills;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V040AcceptanceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "fm27-v040-" + Guid.NewGuid().ToString("N")[..8]);

    public V040AcceptanceTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task OmniscientPlayerProfile_FormatsExplicitHiddenAndPositionalAttributes_InToolAndPrompt()
    {
        var player = OmniscientPlayer("张玉宁", 23221070);
        var gateway = new TestGateway { Snapshot = SquadSnapshot(new[] { player }), Player = player };
        var executor = Executor(gateway, gateway.Snapshot);
        var result = await executor.ExecuteAsync(
            new LlmToolCall("omni-1", "get_player_detail", """{"query":"张玉宁"}"""), CancellationToken.None);

        using var json = JsonDocument.Parse(result.Json);
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("16", data.GetProperty("attributes").GetProperty("Finishing").GetString());
        Assert.False(data.TryGetProperty("hiddenAttributes", out _));
        Assert.Equal("20", data.GetProperty("positionalAbilities").GetProperty("ST").GetString());

        var igeResult = await executor.ExecuteAsync(
            new LlmToolCall("omni-ige-1", "get_ige_player_hidden_profile", """{"query":"张玉宁"}"""), CancellationToken.None);
        using var igeJson = JsonDocument.Parse(igeResult.Json);
        var igeData = igeJson.RootElement.GetProperty("data");
        Assert.Equal("8", igeData.GetProperty("hiddenAttributes").GetProperty("Consistency").GetString());
        Assert.Equal("16", igeData.GetProperty("hiddenAttributes").GetProperty("Injury Proneness").GetString());
        Assert.Contains(igeData.GetProperty("riskNotes").EnumerateArray(),
            note => note.GetString()!.Contains("伤病倾向", StringComparison.Ordinal));

        var memory = new SaveMemoryStore(Path.Combine(_tempDir, "saves")).Load(gateway.Snapshot.Save);
        var prompt = PromptBuilder.BuildPrompt(gateway.Snapshot with
        {
            ScreenContext = new ScreenContextSnapshot { Kind = "PlayerCard", FocusPlayer = player }
        }, memory, new AssistantTurnRequest { UserMessage = "张玉宁怎么样？" }, false);
        var context = string.Join("\n", prompt.Messages.Select(m => m.Content));
        Assert.Contains("全知聚焦", context);
        Assert.Contains("Consistency:8", context);
        Assert.Contains("Injury Proneness:16", context);
        Assert.Contains("伤病倾向偏高", context);
    }

    [Fact]
    public async Task PlayerNameAloneResolvesDetailAndWrongNameCannotReadHiddenProfile()
    {
        var player = OmniscientPlayer("Candidate", 123);
        var gateway = new TestGateway { Snapshot = SquadSnapshot([player]), Player = player };
        var executor = Executor(gateway, gateway.Snapshot);
        var detail = await executor.ExecuteAsync(
            new LlmToolCall("detail", "get_player_detail", """{"player_name":"Candidate"}"""), CancellationToken.None);
        using var result = JsonDocument.Parse(detail.Json);
        Assert.Equal(123, result.RootElement.GetProperty("data").GetProperty("id").GetInt32());
        var mismatch = await executor.ExecuteAsync(new LlmToolCall(
            "hidden", "get_ige_player_hidden_profile", """{"query":"123","player_name":"Different player"}"""), CancellationToken.None);
        using var rejected = JsonDocument.Parse(mismatch.Json);
        Assert.False(rejected.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task OmniscientPlayerProfile_DegradesGracefully_WhenIgeCaPaUnavailable()
    {
        var player = OmniscientPlayer("侯森", 23221071) with
        {
            CurrentAbility = null,
            PotentialAbility = null,
            IgeDataAvailable = false,
            HiddenAttributes = new Dictionary<string, AttributeValue>()
        };
        var gateway = new TestGateway { Snapshot = SquadSnapshot(new[] { player }), Player = player };
        var detail = await Executor(gateway, gateway.Snapshot).ExecuteAsync(
            new LlmToolCall("omni-2a", "get_player_detail", """{"query":"23221071"}"""), CancellationToken.None);

        using var detailJson = JsonDocument.Parse(detail.Json);
        Assert.True(detailJson.RootElement.GetProperty("ok").GetBoolean());
        var detailData = detailJson.RootElement.GetProperty("data");
        Assert.False(detailData.TryGetProperty("currentAbility", out _));
        Assert.False(detailData.TryGetProperty("potentialAbility", out _));
        Assert.False(detailData.TryGetProperty("hiddenAttributes", out _));

        var igeResult = await Executor(gateway, gateway.Snapshot).ExecuteAsync(
            new LlmToolCall("omni-2b", "get_ige_player_hidden_profile", """{"query":"23221071"}"""), CancellationToken.None);
        using var igeJson = JsonDocument.Parse(igeResult.Json);
        Assert.False(igeJson.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(igeJson.RootElement.GetProperty("isIgeAvailable").GetBoolean());
    }

    [Fact]
    public async Task ToolExecutor_MissingScreenData_ReturnsStandardNavigationHint()
    {
        var snapshot = SquadSnapshot(Array.Empty<PlayerSnapshot>()) with
        {
            Training = new TrainingSnapshot(),
            Scouting = new ScoutingOverviewSnapshot(),
            Staff = new StaffOverviewSnapshot()
        };
        var gateway = new TestGateway { Snapshot = snapshot };
        var executor = Executor(gateway, snapshot);

        var scouting = await executor.ExecuteAsync(
            new LlmToolCall("hint-1", "get_scouting_and_registration", "{}"), CancellationToken.None);
        using var scoutingJson = JsonDocument.Parse(scouting.Json);
        var scoutingHint = scoutingJson.RootElement.GetProperty("data").GetProperty("navigationHint");
        Assert.Equal("Recruitment", scoutingHint.GetProperty("screen").GetString());
        Assert.False(scoutingHint.GetProperty("silentNavigation").GetBoolean());

        var training = await executor.ExecuteAsync(
            new LlmToolCall("hint-2", "get_training_overview", """{"include_individual":false}"""), CancellationToken.None);
        using var trainingJson = JsonDocument.Parse(training.Json);
        Assert.Equal("Training", trainingJson.RootElement.GetProperty("data").GetProperty("navigationHint")
            .GetProperty("screen").GetString());
    }

    [Fact]
    public async Task PreMatchRoleProposal_ValidatesSlotPlayerIdAndStagesSafely()
    {
        var player = OmniscientPlayer("林良铭", 23221072);
        var preMatch = PreMatchSnapshot(new[] { player });
        var gateway = new TestGateway { Snapshot = preMatch, Player = player };
        var executor = Executor(gateway, preMatch);

        var role = await executor.ExecuteAsync(new LlmToolCall("proposal-role", "propose_squad_or_training_action", """
            {"action_kind":"ApplyPreMatchRole","title":"调整角色","rationale":"提高进攻宽度",
             "parameters":{"slotIndex":"9","role":"Winger","phase":"ip"},"target_player_id":23221072}
            """), CancellationToken.None);
        using var roleJson = JsonDocument.Parse(role.Json);
        Assert.True(roleJson.RootElement.GetProperty("staged").GetBoolean());
        Assert.Equal(AssistantActionKind.ApplyPreMatchRole, Assert.Single(role.Proposal!.Steps).Kind);

        var invalidRole = await executor.ExecuteAsync(new LlmToolCall("proposal-role-bad", "propose_squad_or_training_action", """
            {"action_kind":"ApplyPreMatchRole","title":"错误角色","rationale":"测试",
             "parameters":{"slotIndex":"9","role":"Winger","phase":"ip"},"target_player_id":999999}
            """), CancellationToken.None);
        using var invalidRoleJson = JsonDocument.Parse(invalidRole.Json);
        Assert.False(invalidRoleJson.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task IndividualTweak_StagesOnlyForTheLiveTargetAndRejectsDuplicateOrStaleWrites()
    {
        var player = OmniscientPlayer("林良铭", 23221072);
        var live = LiveSnapshotWithPlayerTweaks(player);
        var gateway = new TestGateway { Snapshot = live, Player = player };
        var executor = Executor(gateway, live);
        Assert.Contains(AgentToolRegistry.Tools, tool => tool.Name == "propose_player_tweak");

        var read = await executor.ExecuteAsync(new LlmToolCall("match-read", "get_live_match_state", "{}"), CancellationToken.None);
        using var readJson = JsonDocument.Parse(read.Json);
        var option = Assert.Single(readJson.RootElement.GetProperty("data").GetProperty("availablePlayerTweaks").EnumerateArray());
        Assert.Equal("KeepItSimple", option[0].GetString());

        var tweak = await executor.ExecuteAsync(new LlmToolCall("proposal-tweak", "propose_player_tweak", """
            {"tweak_id":"KeepItSimple","slot_index":9,"player_id":23221072,"rationale":"验收测试"}
            """), CancellationToken.None);
        using var tweakJson = JsonDocument.Parse(tweak.Json);
        Assert.True(tweakJson.RootElement.GetProperty("staged").GetBoolean());
        var proposal = Assert.IsType<ActionProposal>(tweak.Proposal);
        Assert.Equal(player.PlayerId, Assert.Single(proposal.Steps).TargetPlayerId);

        var wrongSlot = await executor.ExecuteAsync(new LlmToolCall("wrong-slot", "propose_player_tweak", """
            {"tweak_id":"KeepItSimple","slot_index":8,"player_id":23221072,"rationale":"验收测试"}
            """), CancellationToken.None);
        Assert.Null(wrongSlot.Proposal);

        var engine = new ActionExecutionEngine(gateway);
        Assert.Equal(VerificationStatus.Applied, (await engine.ConfirmAndApplyAsync(proposal)).OverallStatus);

        // The current slot is 9, but the player entered from the original bench index 12.
        var pending = PlayerTweakState.Identify(
            new PendingTweakOperation { TweakId = "KeepItSimple", Operation = "Apply", TargetPlayerIndex = 12 },
            new Dictionary<int, int> { [9] = 999999, [12] = player.PlayerId });
        gateway.Snapshot = live with { Match = live.Match with { PendingPlayerTweaks = new() { pending } } };
        var duplicate = await engine.ConfirmAndApplyAsync(proposal);
        Assert.Equal(VerificationStatus.Rejected, duplicate.OverallStatus);
        Assert.Empty(duplicate.StepOutcomes);

        var cancel = LiveMatchAnalyzer.BuildPlayerTweakProposal(live, "KeepItSimple", 9, player.PlayerId, true, "验收测试");
        Assert.StartsWith("停用个人微调", cancel.Title);
        Assert.Equal(VerificationStatus.Applied, (await engine.ConfirmAndApplyAsync(cancel)).OverallStatus);
        gateway.Snapshot = live with { Match = live.Match with { HasLiveLineupReadback = false } };
        Assert.Equal(VerificationStatus.Rejected, (await engine.ConfirmAndApplyAsync(proposal)).OverallStatus);
        gateway.Snapshot = live with { Match = live.Match with { KickoffLineup = live.Match.KickoffLineup.Take(9).ToList() } };
        Assert.Equal(VerificationStatus.Stale, (await engine.ConfirmAndApplyAsync(proposal)).OverallStatus);
    }

    [Fact]
    public async Task BadgedLiveRowsKeepTheInjuredPlayerEligibleForSubstitutionAndTweaks()
    {
        var rows = VisibleLineupParser.ParseAll(new[]
        {
            "门将 1 弗洛雷斯 6.5 正常", "后卫中 2 图雷 6.5 正常", "后卫中 3 科瓦切维奇 6.5 正常",
            "后卫中 4 拉马 6.5 正常", "翼卫右 5 泰兰 6.5 正常", "后腰 6 塞内 6.5 正常",
            "后腰 7 卡里姆 6.5 正常", "翼卫左 22 1 迪亚洛 6.8 正常", "前腰中 8 罗德里格斯 6.5 正常",
            "前腰中 1 20 安布罗瑟 7.1 垂头丧气", "前锋中 11 罗德里格兹 7.0 正常"
        });
        Assert.Empty(rows.Unparsed);
        var leaving = OmniscientPlayer("拜拉·迪亚洛", 49054312);
        var live = LiveSnapshotWithPlayerTweaks(leaving);
        var starters = rows.Starters.Select(row => new PlayerSnapshot
        {
            SelectionSlotIndex = row.StarterIndex, Position = row.SlotLabel, Name = row.Name,
            IsInjured = row.Name == "迪亚洛", PlayerId = row.Name == "迪亚洛" ? leaving.PlayerId : 1000 + row.StarterIndex!.Value
        }).ToList();
        live = live with { Match = live.Match with
        {
            LineupSource = "visible-bar", KickoffLineup = starters, SubsRemaining = 3,
            Bench = new() { OmniscientPlayer("替补后卫", 23221070) }
        } };
        var gateway = new TestGateway { Snapshot = live };
        var executor = Executor(gateway, live);
        var sub = await executor.ExecuteAsync(new LlmToolCall("sub", "propose_match_substitution",
            """{"slot_index":7,"off_player_id":49054312,"on_player_id":23221070,"rationale":"保护伤员"}"""), CancellationToken.None);
        Assert.Equal("49054312", Assert.Single(Assert.IsType<ActionProposal>(sub.Proposal).Steps).Parameters["offPlayerId"]);
        var tweak = await executor.ExecuteAsync(new LlmToolCall("tweak", "propose_player_tweak",
            """{"tweak_id":"KeepItSimple","slot_index":7,"player_id":49054312,"rationale":"简化处理"}"""), CancellationToken.None);
        Assert.Equal(49054312, Assert.Single(Assert.IsType<ActionProposal>(tweak.Proposal).Steps).TargetPlayerId);
        Assert.Null(MatchInjuryRules.SubstitutionTargetName(live.Match, 8, leaving.PlayerId));
    }

    [Fact]
    public async Task Agent_MatchSubstitutionUsesLiveSlotAndRejectsChangedLineupOrIneligibleBench()
    {
        var leaving = OmniscientPlayer("法比奥·阿布雷乌", 90022932);
        var entering = OmniscientPlayer("张玉宁", 23221070);
        var snapshot = LiveSnapshotWithPlayerTweaks(leaving);
        snapshot = snapshot with { Match = snapshot.Match with { SubsRemaining = 3, Bench = new() { entering } } };
        var gateway = new TestGateway { Snapshot = snapshot };
        var call = new LlmToolCall("sub", "propose_match_substitution",
            """{"slot_index":9,"off_player_id":90022932,"on_player_id":23221070,"rationale":"保持锋线强度"}""");
        var result = await Executor(gateway, snapshot).ExecuteAsync(call, CancellationToken.None);
        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        var step = Assert.Single(proposal.Steps);
        Assert.True(step.RequiresDuringMatch);
        Assert.Equal(23221070, step.TargetPlayerId);
        Assert.Equal("90022932", step.Parameters["offPlayerId"]);
        Assert.Equal(snapshot.Match.StateFingerprint, proposal.ExpectedMatchFingerprint);

        var engine = new ActionExecutionEngine(gateway);
        gateway.Snapshot = snapshot with { Match = snapshot.Match with { Bench = new() { entering with { IsInjured = true } } } };
        var ineligible = await engine.ConfirmAndApplyAsync(proposal);
        Assert.Equal(VerificationStatus.Rejected, ineligible.OverallStatus);
        Assert.Empty(ineligible.StepOutcomes);
        gateway.Snapshot = snapshot with { Match = snapshot.Match with { HomeScore = 2 } };
        var stale = await engine.ConfirmAndApplyAsync(proposal);
        Assert.Equal(VerificationStatus.Stale, stale.OverallStatus);
        Assert.Empty(stale.StepOutcomes);
    }

    [Fact]
    public async Task Agent_StagesNativeTrainingIntensityLevelsWithCorrectDiff()
    {
        var player = OmniscientPlayer("侯森", 23027077);
        var snapshot = SquadSnapshot(new[] { player }) with
        {
            Training = new TrainingSnapshot
            {
                IndividualPlans = new()
                {
                    new() { PlayerId = player.PlayerId, Intensity = "普通强度", IntensityCode = 1,
                        IsIntensityAutomatic = true, CanEditIntensity = true }
                },
                TeamIntensitySettings = new()
                {
                    new() { ConditionBand = 3, Level = 2, DisplayName = "普通强度" }
                }
            }
        };
        var executor = Executor(new TestGateway { Snapshot = snapshot }, snapshot);
        var team = await executor.ExecuteAsync(new LlmToolCall("team", "propose_squad_or_training_action",
            """{"action_kind":"ApplyTeamTrainingIntensity","title":"强度","rationale":"测试","parameters":{"conditionBand":3,"level":1}}"""), CancellationToken.None);
        var teamStep = Assert.Single(Assert.IsType<ActionProposal>(team.Proposal).Steps);
        Assert.Equal("普通强度", teamStep.Diff.Before);
        Assert.Equal("一半强度", teamStep.Diff.After);
        var person = await executor.ExecuteAsync(new LlmToolCall("person", "propose_squad_or_training_action",
            """{"action_kind":"ApplyIndividualTraining","title":"强度","rationale":"测试","target_player_id":23027077,"parameters":{"intensityLevel":0}}"""),
            CancellationToken.None);
        var personStep = Assert.Single(Assert.IsType<ActionProposal>(person.Proposal).Steps);
        Assert.Equal("自动", personStep.Diff.Before);
        Assert.Equal("一半强度", personStep.Diff.After);
        Assert.Equal("0", personStep.Parameters["value"]);
        Assert.Equal(ToolNavigationHints.TrainingScreen, person.Trace.NavigationScreen);
    }

    [Fact]
    public void ProactiveTrigger_GlobalInboxInjuryAndBanEvents_FireWithoutScreenSwitch()
    {
        var snapshot = SquadSnapshot(new[] { OmniscientPlayer("张玉宁", 23221070) }) with
        {
            Alerts = new GlobalAlertsSnapshot
            {
                UnreadMessages = 2,
                UnreadMessageItems = new List<InboxMessageSnapshot>
                {
                    new() { Subject = "董事会会议通知", Sender = "主席" },
                    new() { Subject = "转会报价", Sender = "体育总监" }
                },
                Injuries = new List<InjuryAlertSnapshot>
                {
                    new() { PlayerId = 23221070, PlayerName = "张玉宁", Description = "脚踝扭伤", ExpectedReturn = "2026-12-10" }
                },
                Bans = new List<BanAlertSnapshot>
                {
                    new() { PlayerId = 23221072, PlayerName = "林良铭", Competition = "中超", Description = "累积黄牌停赛" }
                }
            }
        };
        var engine = new ProactiveTriggerEngine();
        var signals = engine.Evaluate(snapshot, new AssistantConfig { ProactiveAdviceMode = "all" }, DateTimeOffset.UtcNow);
        Assert.Contains(signals, s => s.Kind == ProactiveTriggerKind.GlobalInboxImportant);
        Assert.Contains(signals, s => s.Kind == ProactiveTriggerKind.GlobalInjuryAlert && s.Priority == 1);
        Assert.Contains(signals, s => s.Kind == ProactiveTriggerKind.GlobalBanAlert);
        Assert.Contains(signals, s => s.Kind == ProactiveTriggerKind.GlobalTransferOffer && s.EvidenceSummary.Contains("转会报价"));
        Assert.DoesNotContain(signals.Where(s => s.Kind == ProactiveTriggerKind.GlobalInboxImportant), s => s.EvidenceSummary.Contains("转会报价"));
        Assert.Empty(engine.Evaluate(snapshot, new AssistantConfig { ProactiveAdviceMode = "all" }, DateTimeOffset.UtcNow.AddSeconds(2)));
    }

    [Fact]
    public void ProactiveTrigger_ContractThresholdAndIndependentYouthWatchAreBranchScoped()
    {
        var player = OmniscientPlayer("甲", 23221070) with { ContractExpiry = "2026-12-31" };
        var youth = OmniscientPlayer("乙", 2000533061);
        var snapshot = SquadSnapshot(new[] { player }) with
        {
            CurrentDate = "2026-10-01",
            Alerts = new GlobalAlertsSnapshot { DevelopmentOnesToWatch = new List<PlayerSnapshot> { youth } }
        };
        var engine = new ProactiveTriggerEngine();
        var config = new AssistantConfig { ProactiveAdviceMode = "all" };
        var now = DateTimeOffset.UtcNow;

        var initial = engine.Evaluate(snapshot, config, now);
        Assert.Contains(initial, signal => signal.Kind == ProactiveTriggerKind.GlobalYouthWatch && signal.PlayerId == youth.PlayerId);
        Assert.Contains(initial, signal => signal.Kind == ProactiveTriggerKind.GlobalContractExpiry &&
            signal.EventFingerprint.EndsWith("|180", StringComparison.Ordinal));

        var threshold = engine.Evaluate(snapshot with { CurrentDate = "2026-10-02" }, config, now.AddMinutes(3));
        Assert.DoesNotContain(threshold, signal => signal.Kind == ProactiveTriggerKind.GlobalYouthWatch);
        Assert.Contains(threshold, signal => signal.Kind == ProactiveTriggerKind.GlobalContractExpiry &&
            signal.EventFingerprint.EndsWith("|90", StringComparison.Ordinal));
        Assert.Empty(engine.Evaluate(snapshot with { CurrentDate = "2026-10-03" }, config, now.AddMinutes(6)));
    }

    [Fact]
    public void ProactiveTrigger_OnScreenPlayerCardAndRecruitment_DeduplicateAndRespectCooldown()
    {
        var player = OmniscientPlayer("张玉宁", 23221070);
        var snapshot = SquadSnapshot(new[] { player }) with
        {
            ScreenContext = new ScreenContextSnapshot { Kind = "PlayerCard", FocusPlayer = player }
        };
        var engine = new ProactiveTriggerEngine();
        var config = new AssistantConfig { ProactiveAdviceMode = "all", ProactiveCooldownSeconds = 90 };
        var now = DateTimeOffset.UtcNow;

        var first = engine.Evaluate(snapshot, config, now);
        Assert.Contains(first, s => s.Kind == ProactiveTriggerKind.OnScreenPlayerCard);
        Assert.Empty(engine.Evaluate(snapshot, config, now.AddSeconds(2)));

        var recruitment = snapshot with
        {
            ScreenContext = new ScreenContextSnapshot
            {
                Kind = "Recruitment",
                VisiblePlayers = new List<PlayerSnapshot> { player },
                FocusPlayer = player
            }
        };
        Assert.Empty(engine.Evaluate(recruitment, config, now.AddSeconds(3)));
        var later = engine.Evaluate(recruitment, config, now.AddSeconds(120));
        Assert.Contains(later, s => s.Kind == ProactiveTriggerKind.OnScreenRecruitment);
    }

    [Fact]
    public void ProactiveTrigger_TrainingCalendarHasFocusAndDropsQueuedAdviceAfterLeaving()
    {
        var player = OmniscientPlayer("张玉宁", 23221070);
        var snapshot = SquadSnapshot(new[] { player });
        var playerCard = snapshot with
        {
            ScreenContext = new ScreenContextSnapshot { Kind = "PlayerCard", FocusPlayer = player }
        };
        var training = snapshot with
        {
            ScreenContext = new ScreenContextSnapshot { Kind = "TrainingCalendar", TrainingWeekLabel = "2026-02-09" }
        };
        var engine = new ProactiveTriggerEngine();
        var config = new AssistantConfig { ProactiveAdviceMode = "all", ProactiveCooldownSeconds = 90 };
        var now = DateTimeOffset.UtcNow;

        Assert.Contains(engine.Evaluate(playerCard, config, now), signal => signal.Kind == ProactiveTriggerKind.OnScreenPlayerCard);
        Assert.Empty(engine.Evaluate(training, config, now.AddSeconds(12)));
        Assert.Empty(engine.Evaluate(snapshot, config, now.AddSeconds(100)));
        Assert.Contains(engine.Evaluate(training, config, now.AddSeconds(112)), signal => signal.Kind == ProactiveTriggerKind.OnScreenTraining);
        Assert.Empty(engine.Evaluate(training, config, now.AddSeconds(240)));
    }

    [Fact]
    public async Task ProactiveAdvisor_HighlightsHiddenAttributeRisks_InjuryConsistencyAndBigMatches()
    {
        var player = OmniscientPlayer("张玉宁", 23221070);
        var snapshot = SquadSnapshot(new[] { player with { HiddenAttributes = new() } }) with
        {
            ScreenContext = new ScreenContextSnapshot { Kind = "PlayerCard", FocusPlayer = player }
        };
        var advisor = new ProactiveAdvisorService(new TestLlm
        {
            OnComplete = (_, _) => new LlmCompletionResult { Success = false, ErrorMessage = "offline" }
        }, new SaveMemoryStore(Path.Combine(_tempDir, "saves")),
            new GlobalPreferencesStore(Path.Combine(_tempDir, "AGENTS.md")));
        var signal = new ProactiveEventSignal
        {
            EventFingerprint = "screen-risk",
            Kind = ProactiveTriggerKind.OnScreenPlayerCard,
            SaveBranchKey = snapshot.Save.SaveBranchKey,
            PlayerId = 23221070,
            PlayerName = "张玉宁",
            Headline = "球员档案",
            EvidenceSummary = "隐藏属性已读回"
        };
        var card = await advisor.GenerateAsync(signal, snapshot, new AssistantConfig { ProactiveThinkingMode = "off" });
        Assert.Contains("伤病倾向", card.Summary);
        Assert.Contains("稳定性", card.Summary);
        Assert.Contains("大赛", card.Summary);
    }

    [Theory]
    [InlineData("first_team", true)]
    [InlineData("reserves", true)]
    [InlineData("youth", false)]
    public async Task SquadStatusReportsTeamMembershipIndependentlyOfProspectAge(string membership, bool prospect)
    {
        var player = new PlayerSnapshot { PlayerId = 101, Name = "Test Player", SquadMembership = membership, IsYouthProspect = prospect };
        var snapshot = SquadSnapshot(new[] { player });
        var result = await Executor(new TestGateway { Snapshot = snapshot }, snapshot).ExecuteAsync(
            new LlmToolCall("squad", "get_squad", "{}"), CancellationToken.None);
        using var json = JsonDocument.Parse(result.Json);
        Assert.Equal(membership, json.RootElement.GetProperty("data").GetProperty("players")[0][14].GetString());
    }

    [Theory]
    [InlineData(56, 28)]
    [InlineData(157, 128)]
    public async Task DevelopmentRosterCanBeReadWithoutLosingRows(int count, int limit)
    {
        var snapshot = SquadSnapshot(Enumerable.Range(1, count).Select(i => new PlayerSnapshot
            { PlayerId = i, Name = $"青训{i}", SquadMembership = "youth", PerceivedPotential = 147 }).ToList());
        var executor = Executor(new TestGateway { Snapshot = snapshot }, snapshot);
        foreach (bool compact in new[] { false, true })
        {
            var ids = new List<int>();
            string? key = null;
            do
            {
                var args = JsonSerializer.SerializeToElement(new { filter = "youth", limit, offset = ids.Count, include_development = true });
                var payload = compact ? JsonDocument.Parse((await executor.ExecuteAsync(
                    new LlmToolCall("page", "get_squad", args.ToString()), CancellationToken.None)).Json).RootElement
                    : (await executor.ExecuteGameToolAsync("get_squad", args, CancellationToken.None)).Data!.Value;
                var data = payload.GetProperty("data");
                key ??= data.GetProperty("rosterKey").GetString();
                Assert.Equal(key, data.GetProperty("rosterKey").GetString());
                Assert.Equal(count, data.GetProperty("total").GetInt32());
                var rows = data.GetProperty("players");
                Assert.InRange(rows.GetArrayLength(), 1, limit);
                Assert.Equal(rows.GetArrayLength(), data.GetProperty("development").GetArrayLength());
                ids.AddRange(rows.EnumerateArray().Select(p => p[0].GetInt32()));
                if (!data.GetProperty("hasMore").GetBoolean()) break;
                Assert.Equal(ids.Count, data.GetProperty("nextOffset").GetInt32());
            } while (ids.Count < count);
            Assert.Equal(Enumerable.Range(1, count), ids);
        }
    }

    [Fact]
    public async Task OmniscientSquadSummary_ExposesFatigueInjuryRiskAndRolesWithoutFullAttributeExplosion()
    {
        var player = OmniscientPlayer("张玉宁", 23221070);
        var snapshot = SquadSnapshot(new[] { player });
        var result = await Executor(new TestGateway { Snapshot = snapshot }, snapshot).ExecuteAsync(
            new LlmToolCall("squad-omni", "get_squad", """{"filter":"all","limit":28}"""), CancellationToken.None);

        using var json = JsonDocument.Parse(result.Json);
        var row = json.RootElement.GetProperty("data").GetProperty("players")[0];
        Assert.Equal(23221070, row[0].GetInt32());
        Assert.Equal(68, row[6].GetInt32()); // fatigue
        Assert.Equal(72, row[7].GetInt32()); // injury risk
        Assert.Equal("尽忠竭力", row[8].GetString()); // personality
        Assert.Equal("Advanced Forward", row[9].GetString());
        Assert.Equal("Pressing Forward", row[10].GetString());
        Assert.False(json.RootElement.GetProperty("data").TryGetProperty("hiddenAttributes", out _));
        Assert.False(json.RootElement.GetProperty("data").TryGetProperty("positionalAbilities", out _));
    }

    [Fact]
    public void OmniscientCache_IsolatesAcrossSaveBranches_AndInvalidatesOnDateChange()
    {
        var cache = new OmniscientProfileCache(TimeSpan.FromMinutes(10));
        var player = OmniscientPlayer("张玉宁", 23221070);
        var now = DateTimeOffset.UtcNow;

        cache.Set("branch-a", 23221070, "2026-11-29", player, now);
        Assert.True(cache.TryGet("branch-a", 23221070, "2026-11-29", out var cachedA, now));
        Assert.Equal("张玉宁", cachedA.Name);

        Assert.False(cache.TryGet("branch-b", 23221070, "2026-11-29", out _, now));
        Assert.False(cache.TryGet("branch-a", 23221070, "2026-11-30", out _, now));

        cache.InvalidateBranch("branch-a");
        Assert.False(cache.TryGet("branch-a", 23221070, "2026-11-29", out _, now));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public async Task LiveDgxIntegration_OmniscientPlayerEvaluation_CitesHiddenAttributesAndRoleFit()
    {
        var keyFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share",
            "opencode", "credentials", "dgx.key");
        var apiKey = Environment.GetEnvironmentVariable("FM27_AI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey) && File.Exists(keyFile))
        {
            apiKey = File.ReadAllText(keyFile).Trim();
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return;
        }

        var player = OmniscientPlayer("张玉宁", 23221070);
        var snapshot = SquadSnapshot(new[] { player }) with
        {
            ScreenContext = new ScreenContextSnapshot { Kind = "PlayerCard", FocusPlayer = player }
        };
        var memory = new SaveMemoryStore(Path.Combine(_tempDir, "saves")).Load(snapshot.Save);
        var prompt = PromptBuilder.BuildPrompt(snapshot, memory,
            new AssistantTurnRequest { UserMessage = "结合隐藏属性和角色适配评价张玉宁，并指出风险。" }, false);
        using var client = new OpenAiCompatibleLlmClient();
        var result = await client.CompleteAsync(new AssistantConfig
        {
            BaseUrl = "http://192.168.1.123:18002/v1",
            Model = "DeepSeek-V4.1-Flash-1017",
            ApiKey = apiKey,
            TimeoutSeconds = 30,
            MaxTokens = 320,
            ThinkingMode = "off"
        }, prompt.Messages);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Contains(new[] { "Injury Proneness", "伤病倾向", "Consistency", "稳定性", "Important Matches", "大赛" },
            token => result.Content.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IgeConfigToggle_ClonesAndDisablesHiddenDataReads()
    {
        var config = new AssistantConfig { EnableIgeReads = false };
        Assert.False(config.Clone().EnableIgeReads);
        Assert.Empty(config.Validate());
        config.EnableIgeReads = true;
        Assert.True(config.Clone().EnableIgeReads);
    }

    [Fact]
    public async Task OmniscientPlayerProfile_IgeEnabled_ReturnsHiddenAndExactCaPa()
    {
        var player = OmniscientPlayer("张玉宁", 23221070) with
        {
            IgeReadsEnabled = true,
            IgeDataAvailable = true,
            CurrentAbility = 128,
            PotentialAbility = 152,
            HiddenAttributes = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase)
            {
                ["Consistency"] = new() { Name = "Consistency", Exact = 13 },
                ["Important Matches"] = new() { Name = "Important Matches", Exact = 13 },
                ["Injury Proneness"] = new() { Name = "Injury Proneness", Exact = 12 }
            }
        };
        var gateway = new TestGateway { Snapshot = SquadSnapshot(new[] { player }), Player = player };
        var result = await Executor(gateway, gateway.Snapshot).ExecuteAsync(
            new LlmToolCall("ige-on", "get_ige_player_hidden_profile", """{"query":"张玉宁"}"""), CancellationToken.None);

        using var json = JsonDocument.Parse(result.Json);
        var data = json.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("igeReadsEnabled").GetBoolean());
        Assert.True(data.GetProperty("igeDataAvailable").GetBoolean());
        Assert.Equal(128, data.GetProperty("currentAbility").GetInt32());
        Assert.Equal(152, data.GetProperty("potentialAbility").GetInt32());
        Assert.Equal("13", data.GetProperty("hiddenAttributes").GetProperty("Consistency").GetString());
        Assert.Equal("12", data.GetProperty("hiddenAttributes").GetProperty("Injury Proneness").GetString());
    }

    [Fact]
    public async Task OmniscientPlayerProfile_IgeDisabled_DegradesToUnknownHiddenData()
    {
        var player = OmniscientPlayer("张玉宁", 23221070) with
        {
            IgeReadsEnabled = false,
            IgeDataAvailable = false,
            HiddenAttributes = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase),
            CurrentAbility = null,
            PotentialAbility = null,
            RiskNotes = new List<string>()
        };
        var gateway = new TestGateway { Snapshot = SquadSnapshot(new[] { player }), Player = player };
        var detailResult = await Executor(gateway, gateway.Snapshot).ExecuteAsync(
            new LlmToolCall("ige-off-detail", "get_player_detail", """{"query":"张玉宁"}"""), CancellationToken.None);
        using var detailJson = JsonDocument.Parse(detailResult.Json);
        var detailData = detailJson.RootElement.GetProperty("data");
        Assert.Equal("16", detailData.GetProperty("attributes").GetProperty("Finishing").GetString());
        Assert.False(detailData.TryGetProperty("hiddenAttributes", out _));

        var igeResult = await Executor(gateway, gateway.Snapshot).ExecuteAsync(
            new LlmToolCall("ige-off", "get_ige_player_hidden_profile", """{"query":"张玉宁"}"""), CancellationToken.None);
        using var igeJson = JsonDocument.Parse(igeResult.Json);
        Assert.False(igeJson.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(igeJson.RootElement.GetProperty("isIgeAvailable").GetBoolean());
    }

    private AgentToolExecutor Executor(TestGateway gateway, GameSnapshot snapshot) =>
        new(gateway, snapshot, new SaveMemoryStore(Path.Combine(_tempDir, "saves")), new SkillCatalog(), false,
            CancellationToken.None, string.Empty, new GlobalPreferencesStore(Path.Combine(_tempDir, "AGENTS.md")));

    private static PlayerSnapshot OmniscientPlayer(string name, int id) => new()
    {
        PlayerId = id,
        Name = name,
        Age = 29,
        Position = "ST",
        Condition = 91,
        Sharpness = 88,
        BestRole = "Advanced Forward",
        BestOopRole = "Pressing Forward",
        Personality = "尽忠竭力",
        Fatigue = 68,
        OverallInjuryRisk = 72,
        PerceivedPotential = 82,
        HasOmniscientProfile = true,
        OmniscientSource = "SI.Bindable PersonReference",
        Attributes = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["Finishing"] = new() { Name = "Finishing", Exact = 16 },
            ["Passing"] = new() { Name = "Passing", Exact = 13 }
        },
        HiddenAttributes = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["Consistency"] = new() { Name = "Consistency", Exact = 8 },
            ["Important Matches"] = new() { Name = "Important Matches", Exact = 7 },
            ["Injury Proneness"] = new() { Name = "Injury Proneness", Exact = 16 },
            ["Pressure"] = new() { Name = "Pressure", Exact = 9 }
        },
        PositionalAbilities = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase)
        {
            ["ST"] = new() { Name = "ST", Exact = 20 },
            ["AMC"] = new() { Name = "AMC", Exact = 15 }
        },
        RiskNotes = new List<string>
        {
            "伤病倾向偏高（16/20），密集赛程应控制负荷并及时轮换。",
            "稳定性偏低（8/20），表现起伏较大，关键场次需谨慎依赖。",
            "大赛发挥偏低（7/20），关键战宜安排更稳妥的职责。"
        }
    };

    private static GameSnapshot SquadSnapshot(IReadOnlyList<PlayerSnapshot> squad) => new()
    {
        Save = new SaveIdentity
        {
            ClubId = "club-1",
            ClubName = "北京国安",
            ManagerName = "Manager",
            SaveFileName = "v040.fm",
            SaveBranchFingerprint = "v040",
            GameVersion = "27.1.1.2511875",
            Language = "schinese"
        },
        CurrentDate = "2026-11-29",
        ContinueFlowState = "Continue",
        ActiveScreen = "Squad",
        CanApplyWrites = true,
        Tactic = new TacticSnapshot
        {
            TacticName = "积极进取4-3-3",
            InPossessionFormation = "4-3-3",
            OutOfPossessionFormation = "4-4-2",
            InPossessionRoleOptions = new List<RoleOptionSnapshot>
            {
                new() { Code = "1", Label = "Winger" }
            },
            OutOfPossessionRoleOptions = new List<RoleOptionSnapshot>
            {
                new() { Code = "2", Label = "Pressing Forward" }
            }
        },
        Squad = squad.ToList(),
        Training = new TrainingSnapshot { WeekLabel = "2026-11-29", MatchesThisWeek = 1 },
        Alerts = new GlobalAlertsSnapshot { PlayersAvailableForTraining = 23 }
    };

    private static GameSnapshot PreMatchSnapshot(IReadOnlyList<PlayerSnapshot> squad)
    {
        var starters = Enumerable.Range(0, 11).Select(slot => new TacticSlotSnapshot
        {
            SlotIndex = slot,
            PositionLabel = slot == 9 ? "ST" : "MC",
            InPossessionRole = "Central Midfielder",
            OutOfPossessionRole = "Central Midfielder",
            PlayerId = slot == 9 ? 23221072 : 1000 + slot,
            PlayerName = slot == 9 ? "林良铭" : $"Player {slot}"
        }).ToList();
        return SquadSnapshot(squad) with
        {
            ContinueFlowState = "SubmitTeam",
            ActiveScreen = "Tactics",
            Tactic = SquadSnapshot(squad).Tactic with { Starters = starters }
        };
    }

    private static GameSnapshot LiveSnapshotWithPlayerTweaks(PlayerSnapshot player)
    {
        var lineup = Enumerable.Range(0, 11).Select(slot => new PlayerSnapshot
        {
            PlayerId = slot == 9 ? player.PlayerId : 1000 + slot,
            Name = slot == 9 ? player.Name : $"Player {slot}",
            Position = slot == 9 ? "AML" : "MC",
            Condition = 88,
            SelectionSlotIndex = slot
        }).ToList();
        var snapshot = SquadSnapshot(new[] { player });
        return snapshot with
        {
            ContinueFlowState = "MatchDay",
            ActiveScreen = "MatchDay",
            Match = new MatchSnapshot
            {
                IsDuringMatch = true,
                MatchId = "北京国安_vs_富川_2026-11-29",
                HasLiveLineupReadback = true,
                Period = "SecondHalf",
                Minute = 62,
                HomeTeam = "北京国安",
                AwayTeam = "富川",
                HomeScore = 1,
                AwayScore = 0,
                HumanIsHome = true,
                KickoffLineup = lineup,
                AvailableTeamTweaks = new List<MatchTweakOption>
                {
                    new() { TweakId = "PressLessAggressively", DisplayName = "降低逼抢" }
                },
                AvailablePlayerTweaks = new List<MatchTweakOption>
                {
                    new() { TweakId = "KeepItSimple", DisplayName = "简化处理" }
                }
            }
        };
    }

    private sealed class TestGateway : IGameGateway
    {
        public GameSnapshot Snapshot { get; set; } = new();
        public PlayerSnapshot? Player { get; set; }
        public Task<List<PlayerSnapshot>> QueryDevelopmentSquadAsync(string squad, CancellationToken cancellationToken = default)
            => Task.FromResult(Snapshot.Squad.ToList());

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Player);

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Message = "Applied"
            });

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }

    private sealed class TestLlm : ILlmClient
    {
        public Func<AssistantConfig, IReadOnlyList<LlmMessage>, LlmCompletionResult>? OnComplete { get; init; }

        public Task<LlmCompletionResult> CompleteAsync(AssistantConfig config, IReadOnlyList<LlmMessage> messages,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OnComplete?.Invoke(config, messages) ?? new LlmCompletionResult
            {
                Success = true,
                Content = "ok",
                FinishReason = "stop"
            });

        public Task<LlmCompletionResult> CompleteStreamingAsync(AssistantConfig config, IReadOnlyList<LlmMessage> messages,
            Action<string, string>? onProgress, CancellationToken cancellationToken = default) =>
            CompleteAsync(config, messages, cancellationToken);

        public Task<LlmHealthCheckResult> CheckConnectionAsync(AssistantConfig config,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new LlmHealthCheckResult { Reachable = true, Message = "ok" });

        public Task<LlmCompletionResult> CompleteWithToolsStreamingAsync(AssistantConfig config,
            IReadOnlyList<LlmMessage> messages, IReadOnlyList<LlmToolDefinition>? tools,
            Action<string, string>? onProgress, CancellationToken cancellationToken = default) =>
            CompleteAsync(config, messages, cancellationToken);
    }
}
