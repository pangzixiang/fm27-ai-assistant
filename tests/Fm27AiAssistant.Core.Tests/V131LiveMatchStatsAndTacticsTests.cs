using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Bridge;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for the in-match additions: live technical statistics parsing, the Data Hub style summary
/// dictionary, mentality option matching, in-match mentality / tactic-slot proposals and the get_live_match_state payload.
/// </summary>
public sealed class V131LiveMatchStatsAndTacticsTests
{
    private const string Garbage = "System.Collections.Generic.List`1[SI.Core.TypedValue]";

    private static readonly string[] EnglishMentalities =
        ["Very Defensive", "Defensive", "Cautious", "Balanced", "Positive", "Attacking", "Very Attacking"];

    private static readonly string[] ChineseMentalities =
        ["全力防守", "防守", "谨慎", "平衡", "积极进取", "进攻", "全力进攻"];

    private static readonly LiveMatchTeamStatsSnapshot FullHomeStats = new()
    {
        Possession = 54, Shots = 8, ShotsOnTarget = 4, ExpectedGoals = 1.24, Corners = 5, Fouls = 7,
        Offsides = 2, YellowCards = 1, RedCards = 0, PassesCompleted = 412, PassesAttempted = 470,
        PassCompletionPercent = 88, TacklesWon = 13, ClearCutChances = 3, HalfChances = 6, Saves = 2
    };

    private static readonly LiveMatchTeamStatsSnapshot FullAwayStats = new()
    {
        Possession = 46, Shots = 5, ShotsOnTarget = 2, ExpectedGoals = 0.61, Corners = 2, Fouls = 9,
        Offsides = 1, YellowCards = 2, RedCards = 1, PassesCompleted = 356, PassesAttempted = 430,
        PassCompletionPercent = 83, TacklesWon = 11, ClearCutChances = 1, HalfChances = 4, Saves = 4
    };

    private static readonly LiveMatchTeamStatsSnapshot CompactHomeStats = new()
    {
        Possession = 54, Shots = 8, ShotsOnTarget = 4, ExpectedGoals = 1.24, Corners = 5
    };

    private static readonly LiveMatchTeamStatsSnapshot CompactAwayStats = new()
    {
        Possession = 46, Shots = 5, ShotsOnTarget = 2, ExpectedGoals = 0.61, Corners = 2
    };

    // ---------- LiveMatchStatsRules.ParseTeamStats ----------

    [Fact]
    public void ParseTeamStatsReadsEveryMappedStatistic()
    {
        var stats = LiveMatchStatsRules.ParseTeamStats(new Dictionary<string, string>
        {
            ["TotalPossession"] = "54",
            ["TotalShots"] = "8",
            ["ShotsOnTarget"] = "4",
            ["ExpectedGoals"] = "1.24",
            ["Corners"] = "5",
            ["Fouls"] = "7",
            ["Offsides"] = "2",
            ["YellowCards"] = "1",
            ["RedCards"] = "0",
            ["PassesCompleted"] = "412",
            ["PassesAttempted"] = "470",
            ["PassCompletion"] = "88",
            ["TacklesWon"] = "13",
            ["ClearCutChances"] = "3",
            ["HalfChances"] = "6",
            ["Saves"] = "2"
        });

        Assert.Equal(54, stats.Possession);
        Assert.Equal(8, stats.Shots);
        Assert.Equal(4, stats.ShotsOnTarget);
        Assert.NotNull(stats.ExpectedGoals);
        Assert.Equal(1.24, stats.ExpectedGoals!.Value);
        Assert.Equal(5, stats.Corners);
        Assert.Equal(7, stats.Fouls);
        Assert.Equal(2, stats.Offsides);
        Assert.Equal(1, stats.YellowCards);
        Assert.Equal(0, stats.RedCards);
        Assert.Equal(412, stats.PassesCompleted);
        Assert.Equal(470, stats.PassesAttempted);
        Assert.Equal(88, stats.PassCompletionPercent);
        Assert.Equal(13, stats.TacklesWon);
        Assert.Equal(3, stats.ClearCutChances);
        Assert.Equal(6, stats.HalfChances);
        Assert.Equal(2, stats.Saves);
        Assert.Empty(stats.Raw);
    }

    [Fact]
    public void ParseTeamStatsAcceptsAliasesPercentSignsAndCommaDecimals()
    {
        var stats = LiveMatchStatsRules.ParseTeamStats(new Dictionary<string, string>
        {
            ["Possession"] = "54%",
            ["Shots"] = "8",
            ["xG"] = "1,24",
            ["FoulsCommitted"] = "7",
            ["PassCompletionPercent"] = "0.88"
        });

        Assert.Equal(54, stats.Possession);
        Assert.Equal(8, stats.Shots);
        Assert.NotNull(stats.ExpectedGoals);
        Assert.Equal(1.24, stats.ExpectedGoals!.Value);
        Assert.Equal(7, stats.Fouls);
        Assert.Equal(88, stats.PassCompletionPercent);
        Assert.Empty(stats.Raw);
    }

    [Fact]
    public void ParseTeamStatsReadsFractionsAsPercentagesAndClampsThem()
    {
        var stats = LiveMatchStatsRules.ParseTeamStats(new Dictionary<string, string>
        {
            ["TotalPossession"] = "0.54",
            ["PassCompletion"] = "140%",
            ["Shots"] = "8.6",
            ["Corners"] = "-3"
        });

        Assert.Equal(54, stats.Possession);
        Assert.Equal(100, stats.PassCompletionPercent);
        Assert.Equal(9, stats.Shots);
        Assert.Equal(-3, stats.Corners);
        Assert.Empty(stats.Raw);
    }

    [Fact]
    public void ParseTeamStatsMatchesKeysCaseInsensitively()
    {
        var stats = LiveMatchStatsRules.ParseTeamStats(new Dictionary<string, string>
        {
            ["totalpossession"] = "61",
            ["SHOTSONTARGET"] = "6",
            ["expectedgoals"] = "2.05"
        });

        Assert.Equal(61, stats.Possession);
        Assert.Equal(6, stats.ShotsOnTarget);
        Assert.NotNull(stats.ExpectedGoals);
        Assert.Equal(2.05, stats.ExpectedGoals!.Value);
    }

    [Fact]
    public void ParseTeamStatsKeepsOnlyUnmappedNonEmptyValuesInRaw()
    {
        var stats = LiveMatchStatsRules.ParseTeamStats(new Dictionary<string, string>
        {
            ["TotalPossession"] = "54",
            ["Shots"] = "8",
            ["HeadersWon"] = "19",
            ["DistanceCovered"] = "  112.4 km  ",
            ["Blank"] = "   ",
            ["Broken"] = Garbage,
            [""] = "ignored"
        });

        Assert.Equal(54, stats.Possession);
        Assert.Equal("19", stats.Raw["HeadersWon"]);
        Assert.Equal("112.4 km", stats.Raw["DistanceCovered"]);
        Assert.False(stats.Raw.ContainsKey("Shots"));
        Assert.False(stats.Raw.ContainsKey("TotalPossession"));
        Assert.False(stats.Raw.ContainsKey("Blank"));
        Assert.False(stats.Raw.ContainsKey("Broken"));
    }

    [Fact]
    public void ParseTeamStatsLeavesUnreadableAndMissingFieldsNull()
    {
        var stats = LiveMatchStatsRules.ParseTeamStats(new Dictionary<string, string>
        {
            ["TotalPossession"] = Garbage,
            ["Shots"] = "",
            ["ExpectedGoals"] = "n/a",
            ["Corners"] = "   "
        });

        Assert.Null(stats.Possession);
        Assert.Null(stats.Shots);
        Assert.Null(stats.ExpectedGoals);
        Assert.Null(stats.Corners);
        Assert.Empty(stats.Raw);
    }

    [Fact]
    public void ParseTeamStatsToleratesAMissingDictionary()
    {
        var stats = LiveMatchStatsRules.ParseTeamStats(null!);

        Assert.Null(stats.Possession);
        Assert.Null(stats.Shots);
        Assert.Null(stats.ExpectedGoals);
        Assert.Empty(stats.Raw);
    }

    // ---------- LiveMatchStatsRules.BuildSummaryStatsDictionary ----------

    [Fact]
    public void BuildSummaryStatsDictionaryFormatsBothSidesLikeTheDataHub()
    {
        var stats = LiveMatchStatsRules.BuildSummaryStatsDictionary(FullHomeStats, FullAwayStats);

        Assert.Equal("54% - 46%", stats["Possession"]);
        Assert.Equal("8 - 5", stats["Shots"]);
        Assert.Equal("4 - 2", stats["ShotsOnTarget"]);
        Assert.Equal("1.24 - 0.61", stats["xG"]);
        Assert.Equal("5 - 2", stats["Corners"]);
        Assert.Equal("7 - 9", stats["Fouls"]);
        Assert.Equal("2 - 1", stats["Offsides"]);
        Assert.Equal("1 - 2", stats["YellowCards"]);
        Assert.Equal("0 - 1", stats["RedCards"]);
        Assert.Equal("412 - 356", stats["PassesCompleted"]);
        Assert.Equal("470 - 430", stats["PassesAttempted"]);
        Assert.Equal("88% - 83%", stats["PassCompletion"]);
        Assert.Equal("13 - 11", stats["TacklesWon"]);
        Assert.Equal("3 - 1", stats["ClearCutChances"]);
        Assert.Equal("6 - 4", stats["HalfChances"]);
        Assert.Equal("2 - 4", stats["Saves"]);
    }

    [Fact]
    public void BuildSummaryStatsDictionaryOmitsRowsOnlyOneSideExposes()
    {
        var home = new LiveMatchTeamStatsSnapshot { Possession = 54, Shots = 8, ExpectedGoals = 1.2 };
        var away = new LiveMatchTeamStatsSnapshot { Possession = 46 };

        var stats = LiveMatchStatsRules.BuildSummaryStatsDictionary(home, away);

        Assert.Single(stats);
        Assert.Equal("54% - 46%", stats["Possession"]);
        Assert.False(stats.ContainsKey("Shots"));
        Assert.False(stats.ContainsKey("xG"));
    }

    [Fact]
    public void BuildSummaryStatsDictionaryReturnsNothingWithoutBothSides()
    {
        Assert.Empty(LiveMatchStatsRules.BuildSummaryStatsDictionary(
            new LiveMatchTeamStatsSnapshot(), new LiveMatchTeamStatsSnapshot()));
        Assert.Empty(LiveMatchStatsRules.BuildSummaryStatsDictionary(null!, null!));
    }

    // ---------- LiveMatchStatsRules.MatchMentalityOption ----------

    [Theory]
    [InlineData("Very Defensive", 0)]
    [InlineData("Defensive", 1)]
    [InlineData("Cautious", 2)]
    [InlineData("Balanced", 3)]
    [InlineData("Positive", 4)]
    [InlineData("Attacking", 5)]
    [InlineData("Very Attacking", 6)]
    public void MatchMentalityOptionFindsEveryEnglishStep(string wanted, int expected) =>
        Assert.Equal(expected, LiveMatchStatsRules.MatchMentalityOption(wanted, EnglishMentalities));

    [Theory]
    [InlineData("全力防守", 0)]
    [InlineData("防守", 1)]
    [InlineData("谨慎", 2)]
    [InlineData("平衡", 3)]
    [InlineData("积极进取", 4)]
    [InlineData("进攻", 5)]
    [InlineData("全力进攻", 6)]
    public void MatchMentalityOptionFindsEveryChineseStep(string wanted, int expected) =>
        Assert.Equal(expected, LiveMatchStatsRules.MatchMentalityOption(wanted, ChineseMentalities));

    [Fact]
    public void MatchMentalityOptionMapsChineseNamesOntoAnEnglishDropdown()
    {
        Assert.Equal(5, LiveMatchStatsRules.MatchMentalityOption("进攻", EnglishMentalities));
        Assert.Equal(0, LiveMatchStatsRules.MatchMentalityOption("全力防守", EnglishMentalities));
    }

    [Fact]
    public void MatchMentalityOptionMapsEnglishNamesOntoAChineseDropdown()
    {
        Assert.Equal(4, LiveMatchStatsRules.MatchMentalityOption("Positive", ChineseMentalities));
        Assert.Equal(6, LiveMatchStatsRules.MatchMentalityOption("Very Attacking", ChineseMentalities));
    }

    [Fact]
    public void MatchMentalityOptionAcceptsAUniquePrefix()
    {
        Assert.Equal(4, LiveMatchStatsRules.MatchMentalityOption("Pos", EnglishMentalities));
        Assert.Equal(6, LiveMatchStatsRules.MatchMentalityOption("Very A", EnglishMentalities));
        Assert.Equal(4, LiveMatchStatsRules.MatchMentalityOption("积极", ChineseMentalities));
        Assert.Equal(3, LiveMatchStatsRules.MatchMentalityOption("Bal", EnglishMentalities));
    }

    [Fact]
    public void MatchMentalityOptionRejectsAnAmbiguousPrefix()
    {
        Assert.Equal(-1, LiveMatchStatsRules.MatchMentalityOption("Very", EnglishMentalities));
        Assert.Equal(-1, LiveMatchStatsRules.MatchMentalityOption("全力", ChineseMentalities));
    }

    [Theory]
    [InlineData("Nonsense")]
    [InlineData("")]
    [InlineData("   ")]
    public void MatchMentalityOptionRejectsUnknownMentalities(string wanted) =>
        Assert.Equal(-1, LiveMatchStatsRules.MatchMentalityOption(wanted, EnglishMentalities));

    [Fact]
    public void MatchMentalityOptionRejectsMissingChoices()
    {
        Assert.Equal(-1, LiveMatchStatsRules.MatchMentalityOption("Balanced", Array.Empty<string>()));
        Assert.Equal(-1, LiveMatchStatsRules.MatchMentalityOption("Balanced", null!));
    }

    [Fact]
    public void MatchMentalityOptionPrefersTheVisibleLabelsOverTheRawChoices()
    {
        var choices = new[] { "MENTALITY_0", "MENTALITY_1", "MENTALITY_2" };
        var shown = new[] { "Defensive", "Balanced", "Attacking" };

        Assert.Equal(1, LiveMatchStatsRules.MatchMentalityOption("Balanced", choices, shown));
        Assert.Equal(2, LiveMatchStatsRules.MatchMentalityOption("进攻", choices, shown));
        Assert.Equal(0, LiveMatchStatsRules.MatchMentalityOption("MENTALITY_0", choices, shown));
    }

    [Theory]
    [InlineData("Attacking", "attacking", true)]
    [InlineData("Attacking", "进攻", true)]
    [InlineData("进攻", "Attacking", true)]
    [InlineData("Balanced", "平衡", true)]
    [InlineData("Balanced", "Attacking", false)]
    [InlineData("", "Balanced", false)]
    [InlineData("Balanced", null, false)]
    public void IsSameMentalityTreatsEnglishAndChineseNamesAsEqual(string? left, string? right, bool expected) =>
        Assert.Equal(expected, LiveMatchStatsRules.IsSameMentality(left, right));

    // ---------- In-match proposals ----------

    [Fact]
    public async Task SetMentalityIsAllowedDuringAMatchAndReadsTheMatchBarValue()
    {
        var gateway = new LiveMatchGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"set_mentality","title":"Push up","rationale":"Chasing the game","mentality":"Attacking"}
            """), CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        var step = Assert.Single(proposal.Steps);
        Assert.Equal(AssistantActionKind.SetTacticMentality, step.Kind);
        Assert.True(step.RequiresDuringMatch);
        Assert.False(step.RequiresOutsideMatch);
        Assert.Equal("Attacking", step.Parameters["mentality"]);
        Assert.Equal("Cautious", step.Diff.Before);
        Assert.Equal("Attacking", step.Diff.After);
        Assert.Equal("Match", proposal.Category);
        Assert.Equal(gateway.Snapshot.Match.StateFingerprint, proposal.ExpectedMatchFingerprint);
    }

    [Fact]
    public async Task SetMentalityFallsBackToTheTacticMentalityWhenTheMatchBarIsUnreadable()
    {
        var gateway = new LiveMatchGateway
        {
            Snapshot = DuringMatchSnapshot() with { Match = DuringMatchSnapshot().Match with { Mentality = null } }
        };
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"set_mentality","title":"Push up","rationale":"Test","mentality":"Positive"}
            """), CancellationToken.None);

        var step = Assert.Single(Assert.IsType<ActionProposal>(result.Proposal).Steps);
        Assert.Equal(AssistantActionKind.SetTacticMentality, step.Kind);
        Assert.True(step.RequiresDuringMatch);
        Assert.Equal("Balanced", step.Diff.Before);
    }

    [Fact]
    public async Task SetMentalityDuringAMatchNeedsNoPortalTacticWhenTheMatchBarShowsOne()
    {
        var gateway = new LiveMatchGateway
        {
            Snapshot = DuringMatchSnapshot() with { Tactic = new TacticSnapshot() }
        };
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"set_mentality","title":"Drop deeper","rationale":"Test","mentality":"Defensive"}
            """), CancellationToken.None);

        var step = Assert.Single(Assert.IsType<ActionProposal>(result.Proposal).Steps);
        Assert.Equal(AssistantActionKind.SetTacticMentality, step.Kind);
        Assert.True(step.RequiresDuringMatch);
        Assert.Equal("Cautious", step.Diff.Before);
    }

    [Fact]
    public async Task SwitchSlotIsAllowedDuringAMatch()
    {
        var gateway = new LiveMatchGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"switch_slot","title":"Counter","rationale":"Protect the lead","slot":2}
            """), CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        var step = Assert.Single(proposal.Steps);
        Assert.Equal(AssistantActionKind.SwitchTacticSlot, step.Kind);
        Assert.True(step.RequiresDuringMatch);
        Assert.False(step.RequiresOutsideMatch);
        Assert.Equal("2", step.Parameters["slot"]);
        Assert.Equal("Control", step.Diff.Before);
        Assert.Equal("Counter", step.Diff.After);
        Assert.Equal("Match", proposal.Category);
    }

    [Fact]
    public async Task SwitchSlotDuringAMatchRejectsTheSlotTheMatchBarShowsAsActive()
    {
        var gateway = new LiveMatchGateway
        {
            Snapshot = DuringMatchSnapshot() with { Match = DuringMatchSnapshot().Match with { ActiveTacticSlot = 2 } }
        };
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"switch_slot","title":"Counter","rationale":"Test","slot":2}
            """), CancellationToken.None);

        Assert.Null(result.Proposal);
        using var json = JsonDocument.Parse(result.Json);
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("already active", json.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task SwitchSlotDuringAMatchStillRejectsEmptyAndOutOfRangeSlots()
    {
        var gateway = new LiveMatchGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var empty = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"switch_slot","title":"Empty","rationale":"Test","slot":3}
            """), CancellationToken.None);
        Assert.Null(empty.Proposal);
        using (var json = JsonDocument.Parse(empty.Json))
            Assert.Contains("empty", json.RootElement.GetProperty("error").GetString());

        var outOfRange = await executor.ExecuteAsync(new LlmToolCall("2", "propose_tactic_change", """
            {"operation":"switch_slot","title":"Out of range","rationale":"Test","slot":4}
            """), CancellationToken.None);
        Assert.Null(outOfRange.Proposal);
        using var rangeJson = JsonDocument.Parse(outOfRange.Json);
        Assert.Contains("slot must be 1-3", rangeJson.RootElement.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("""{"operation":"set_style","title":"Style","rationale":"Test","style":"Gegenpress"}""")]
    [InlineData("""{"operation":"copy_slot","title":"Copy","rationale":"Test","source_slot":1,"target_slot":3}""")]
    [InlineData("""{"operation":"clear_slot","title":"Clear","rationale":"Test","slot":2,"expected_current":"Counter"}""")]
    public async Task PreMatchOnlyTacticOperationsStayRejectedDuringAMatch(string arguments)
    {
        var gateway = new LiveMatchGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(
            new LlmToolCall("1", "propose_tactic_change", arguments), CancellationToken.None);

        Assert.Null(result.Proposal);
        using var json = JsonDocument.Parse(result.Json);
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("unavailable in the current match state", json.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void ValidateProposalAcceptsInMatchMentalityAndSlotSwitchesButRejectsStyle()
    {
        var live = DuringMatchSnapshot();

        AgentToolExecutor.ValidateProposal(
            Proposal(AssistantActionKind.SetTacticMentality, new Dictionary<string, string> { ["mentality"] = "Attacking" }),
            live);
        AgentToolExecutor.ValidateProposal(
            Proposal(AssistantActionKind.SwitchTacticSlot, new Dictionary<string, string> { ["slot"] = "2" }),
            live);

        var style = Assert.Throws<InvalidOperationException>(() => AgentToolExecutor.ValidateProposal(
            Proposal(AssistantActionKind.SetTacticStyle, new Dictionary<string, string> { ["style"] = "Gegenpress" }),
            live));
        Assert.Contains("unavailable in the current match state", style.Message);
    }

    [Fact]
    public async Task ConfirmAndApplyRunsAnInMatchSlotSwitchWithoutThePreMatchRejection()
    {
        var gateway = new LiveMatchGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);
        var staged = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"switch_slot","title":"Counter","rationale":"Protect the lead","slot":2}
            """), CancellationToken.None);

        var engine = new ActionExecutionEngine(gateway);
        var result = await engine.ConfirmAndApplyAsync(staged.Proposal!, CancellationToken.None);

        Assert.Equal(VerificationStatus.Applied, result.OverallStatus);
        Assert.Equal(AssistantActionKind.SwitchTacticSlot, Assert.Single(gateway.ExecutedSteps).Kind);
    }

    [Fact]
    public async Task GamePipeNormalisesPreMatchFlagsForInMatchMentalityAndSlotSwitches()
    {
        var pipeName = $"fm27-v131-match-{Guid.NewGuid():N}";
        var fake = new LiveMatchGateway();
        using var server = new GamePipeServer(pipeName, fake);
        var gateway = new GamePipeGateway(pipeName);

        var mentality = await gateway.ExecuteStepAsync(new ActionStep
        {
            Kind = AssistantActionKind.SetTacticMentality,
            Title = "Push up",
            Parameters = new Dictionary<string, string> { ["mentality"] = "Attacking" },
            RequiresOutsideMatch = true
        }, fake.Snapshot, CancellationToken.None);

        Assert.True(mentality.Submitted);
        Assert.Equal(VerificationStatus.Applied, mentality.ObservedStatus);
        var mentalityStep = Assert.Single(fake.ExecutedSteps);
        Assert.True(mentalityStep.RequiresDuringMatch);
        Assert.False(mentalityStep.RequiresOutsideMatch);

        var slot = await gateway.ExecuteStepAsync(new ActionStep
        {
            Kind = AssistantActionKind.SwitchTacticSlot,
            Title = "Counter",
            Parameters = new Dictionary<string, string> { ["slot"] = "2" },
            RequiresOutsideMatch = true
        }, fake.Snapshot, CancellationToken.None);

        Assert.True(slot.Submitted);
        Assert.Equal(VerificationStatus.Applied, slot.ObservedStatus);
        Assert.Equal(2, fake.ExecutedSteps.Count);
        Assert.True(fake.ExecutedSteps[1].RequiresDuringMatch);
        Assert.False(fake.ExecutedSteps[1].RequiresOutsideMatch);
    }

    [Fact]
    public async Task GamePipeStillRejectsPreMatchOnlyActionsDuringAMatch()
    {
        var pipeName = $"fm27-v131-prematch-{Guid.NewGuid():N}";
        var fake = new LiveMatchGateway();
        using var server = new GamePipeServer(pipeName, fake);
        var gateway = new GamePipeGateway(pipeName);

        var style = await gateway.ExecuteStepAsync(new ActionStep
        {
            Kind = AssistantActionKind.SetTacticStyle,
            Title = "Style",
            Parameters = new Dictionary<string, string> { ["style"] = "Gegenpress" },
            RequiresOutsideMatch = true
        }, fake.Snapshot, CancellationToken.None);

        Assert.False(style.Submitted);
        Assert.Equal(VerificationStatus.Rejected, style.ObservedStatus);
        Assert.Empty(fake.ExecutedSteps);
    }

    // ---------- get_live_match_state payload ----------

    [Fact]
    public async Task GetLiveMatchStateReturnsStatsMentalitySlotsAndOpponentLineup()
    {
        var gateway = new LiveMatchGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(
            new LlmToolCall("1", "get_live_match_state", "{}"), CancellationToken.None);

        using var json = JsonDocument.Parse(result.Json);
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(json.RootElement.TryGetProperty("truncated", out _));
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("54% - 46%", data.GetProperty("stats").GetProperty("Possession").GetString());
        Assert.Equal("8 - 5", data.GetProperty("stats").GetProperty("Shots").GetString());

        var liveStats = data.GetProperty("liveStats");
        Assert.Equal("match.stats", liveStats.GetProperty("source").GetString());
        Assert.Equal(37, liveStats.GetProperty("capturedMinute").GetInt32());
        Assert.Equal(54, liveStats.GetProperty("home").GetProperty("possession").GetInt32());
        Assert.Equal(46, liveStats.GetProperty("away").GetProperty("possession").GetInt32());
        Assert.Equal(1.24, liveStats.GetProperty("home").GetProperty("expectedGoals").GetDouble());

        Assert.Equal("Cautious", data.GetProperty("mentality").GetString());
        Assert.Equal(EnglishMentalities,
            data.GetProperty("availableMentalities").EnumerateArray().Select(value => value.GetString() ?? string.Empty).ToArray());
        Assert.True(data.GetProperty("mentalityDropdownEnabled").GetBoolean());
        Assert.Equal(1, data.GetProperty("activeTacticSlot").GetInt32());
        Assert.Equal(3, data.GetProperty("tacticSlots").GetArrayLength());
        Assert.Equal("Counter", data.GetProperty("tacticSlots")[1].GetProperty("name").GetString());

        var opponent = data.GetProperty("opponentLineup");
        Assert.Equal(1, opponent.GetArrayLength());
        Assert.Equal("Opponent Keeper", opponent[0].GetProperty("name").GetString());
        Assert.Equal(7.4, opponent[0].GetProperty("rating").GetDouble());
        Assert.True(opponent[0].GetProperty("hasYellowCard").GetBoolean());
    }

    [Fact]
    public async Task GetLiveMatchStateKeepsTheLiveFieldsWhenTheResultIsTrimmed()
    {
        var gateway = new LiveMatchGateway { Snapshot = LargeMatchSnapshot() };
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(
            new LlmToolCall("1", "get_live_match_state", "{}"), CancellationToken.None);

        using var json = JsonDocument.Parse(result.Json);
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(json.RootElement.GetProperty("truncated").GetBoolean());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("54% - 46%", data.GetProperty("stats").GetProperty("Possession").GetString());
        Assert.Equal(54, data.GetProperty("liveStats").GetProperty("home").GetProperty("possession").GetInt32());
        Assert.Equal("Cautious", data.GetProperty("mentality").GetString());
        Assert.Equal(7, data.GetProperty("availableMentalities").GetArrayLength());
        Assert.True(data.GetProperty("mentalityDropdownEnabled").GetBoolean());
        Assert.Equal(1, data.GetProperty("activeTacticSlot").GetInt32());
        Assert.Equal(3, data.GetProperty("tacticSlots").GetArrayLength());
        Assert.Equal("Control", data.GetProperty("tacticSlots")[0].GetProperty("name").GetString());
        Assert.True(data.GetProperty("opponentLineup").GetArrayLength() > 0);
        Assert.Equal("Opponent Number 0", data.GetProperty("opponentLineup")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task GetLiveMatchStateOmitsLiveStatsWhenFm27ExposedNone()
    {
        var baseSnapshot = DuringMatchSnapshot();
        var gateway = new LiveMatchGateway
        {
            Snapshot = baseSnapshot with
            {
                Match = baseSnapshot.Match with
                {
                    LiveStats = null,
                    Stats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    OpponentLineup = [],
                    AvailableMentalities = [],
                    MentalityDropdownEnabled = false,
                    ActiveTacticSlot = null,
                    TacticSlots = []
                }
            }
        };
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(
            new LlmToolCall("1", "get_live_match_state", "{}"), CancellationToken.None);

        using var json = JsonDocument.Parse(result.Json);
        var data = json.RootElement.GetProperty("data");
        Assert.False(data.TryGetProperty("liveStats", out _));
        Assert.False(data.TryGetProperty("activeTacticSlot", out _));
        Assert.Empty(data.GetProperty("stats").EnumerateObject());
        Assert.Equal(0, data.GetProperty("opponentLineup").GetArrayLength());
        Assert.Equal(0, data.GetProperty("tacticSlots").GetArrayLength());
        Assert.Equal(0, data.GetProperty("availableMentalities").GetArrayLength());
        Assert.False(data.GetProperty("mentalityDropdownEnabled").GetBoolean());
    }

    // ---------- Fixtures ----------

    private static ActionProposal Proposal(AssistantActionKind kind, Dictionary<string, string> parameters) => new()
    {
        Category = "Match",
        Title = "Test",
        Rationale = "Test",
        Steps =
        [
            new ActionStep
            {
                Kind = kind,
                Title = "Test",
                Parameters = parameters,
                RequiresDuringMatch = true
            }
        ]
    };

    private static GameSnapshot DuringMatchSnapshot() => new()
    {
        Save = new SaveIdentity { ClubId = "1", ClubName = "Fixture FC", SaveFileName = "fixture.fm" },
        CurrentDate = "2026-12-01",
        CanApplyWrites = true,
        Match = new MatchSnapshot
        {
            IsDuringMatch = true,
            MatchId = "match-42",
            Period = "FirstHalf",
            Minute = 37,
            MatchTimeText = "37:00",
            HomeTeam = "Fixture FC",
            AwayTeam = "Galatasaray",
            HomeScore = 1,
            AwayScore = 0,
            IsPlaying = true,
            ActiveMatchScreen = "Match",
            OpponentShapeNote = "有球 4-2-3-1 / 无球 4-4-2",
            SubsRemaining = 3,
            SubsUsed = 0,
            SubsAllowed = 5,
            CanMakeSubstitution = true,
            HasLiveLineupReadback = true,
            HasBindingLineupReadback = true,
            LineupSource = "binding",
            KickoffLineup =
            [
                new PlayerSnapshot
                {
                    PlayerId = 7, Name = "Keeper", Position = "GK", SelectionSlotIndex = 0,
                    Condition = 96, AverageRating = 7.1
                }
            ],
            Bench = [new PlayerSnapshot { PlayerId = 8, Name = "Backup", Position = "GK", SelectionSlotIndex = 11 }],
            Stats = LiveMatchStatsRules.BuildSummaryStatsDictionary(CompactHomeStats, CompactAwayStats),
            LiveStats = new LiveMatchStatsSnapshot
            {
                Home = CompactHomeStats, Away = CompactAwayStats, Source = "match.stats", CapturedMinute = 37
            },
            OpponentLineup =
            [
                new LiveMatchOpponentPlayerSnapshot
                {
                    PlayerId = 101, Name = "Opponent Keeper", Position = "GK", Condition = 88, Rating = 7.4,
                    HasYellowCard = true
                }
            ],
            Mentality = "Cautious",
            AvailableMentalities = [.. EnglishMentalities],
            MentalityDropdownEnabled = true,
            ActiveTacticSlot = 1,
            TacticSlots =
            [
                new TacticSlotInfo { Slot = 1, Name = "Control", Valid = true, Active = true },
                new TacticSlotInfo { Slot = 2, Name = "Counter", Valid = true, Active = false },
                new TacticSlotInfo { Slot = 3, Name = string.Empty, Valid = false, Active = false }
            ]
        },
        Tactic = new TacticSnapshot
        {
            ActiveSlot = 0,
            TacticCount = 2,
            TacticSlots =
            [
                new TacticSlotInfo { Slot = 1, Name = "Control", Valid = true, Active = true },
                new TacticSlotInfo { Slot = 2, Name = "Counter", Valid = true, Active = false },
                new TacticSlotInfo { Slot = 3, Name = string.Empty, Valid = false, Active = false }
            ],
            TacticName = "Control",
            TacticalStyle = "Positive",
            Mentality = "Balanced",
            InPossessionFormation = "4-3-3",
            OutOfPossessionFormation = "4-1-4-1"
        },
        Squad = [new PlayerSnapshot { PlayerId = 7, Name = "Keeper", Position = "GK" }]
    };

    /// <summary>A realistic full match readback, big enough to push get_live_match_state past its size limit.</summary>
    private static GameSnapshot LargeMatchSnapshot()
    {
        var snapshot = DuringMatchSnapshot();
        return snapshot with
        {
            Match = snapshot.Match with
            {
                Stats = LiveMatchStatsRules.BuildSummaryStatsDictionary(FullHomeStats, FullAwayStats),
                LiveStats = new LiveMatchStatsSnapshot
                {
                    Home = FullHomeStats, Away = FullAwayStats, Source = "match.stats", CapturedMinute = 37
                },
                KickoffLineup = Enumerable.Range(0, 11).Select(index => new PlayerSnapshot
                {
                    PlayerId = 100 + index, Name = $"Starter Number {index}", Position = "MC",
                    SelectionSlotIndex = index, Condition = 90 + index, AverageRating = 6.5 + index / 10.0
                }).ToList(),
                Bench = Enumerable.Range(0, 11).Select(index => new PlayerSnapshot
                {
                    PlayerId = 200 + index, Name = $"Substitute Number {index}", Position = "ST",
                    SelectionSlotIndex = 11 + index, Condition = 95, AverageRating = 6.0
                }).ToList(),
                VisibleStarters = Enumerable.Range(0, 11).Select(index => new VisibleLineupRow
                {
                    Raw = $"MC {index} Starter Number {index} 6.8 Fit", SlotLabel = "MC", ShirtNumber = index,
                    Name = $"Starter Number {index}", Rating = 6.8, ConditionText = "Fit"
                }).ToList(),
                VisibleBench = Enumerable.Range(0, 11).Select(index => new VisibleLineupRow
                {
                    Raw = $"Sub{index} {index} Substitute Number {index} - Fit", SlotLabel = $"Sub{index}",
                    ShirtNumber = index, Name = $"Substitute Number {index}", ConditionText = "Fit",
                    IsSubstitute = true
                }).ToList(),
                RecentEvents = Enumerable.Range(0, 8).Select(index => new MatchEventEntry
                {
                    Minute = 5 + index * 4, EventType = "Chance", Team = "Fixture FC",
                    Summary = $"Chance created by Starter Number {index} down the left flank",
                    PlayerId = 100 + index
                }).ToList(),
                OpponentLineup = Enumerable.Range(0, 11).Select(index => new LiveMatchOpponentPlayerSnapshot
                {
                    PlayerId = 300 + index, Name = $"Opponent Number {index}", Position = "MC",
                    Condition = 85 + index, Rating = 6.4 + index / 10.0, HasYellowCard = index % 4 == 0
                }).ToList()
            }
        };
    }

    [Theory]
    [InlineData("Cautious", 2)]
    [InlineData("谨慎", 2)]
    [InlineData("小心谨慎", 2)]
    [InlineData("Balanced", 3)]
    [InlineData("平衡", 3)]
    [InlineData("攻守平衡", 3)]
    public void MatchMentalityOption_MapsFm27SimplifiedChineseLabels(string wanted, int expectedIndex)
    {
        var choices = new[] { "全力防守", "防守", "小心谨慎", "攻守平衡", "积极进取", "进攻", "全力进攻" };
        Assert.Equal(expectedIndex, LiveMatchStatsRules.MatchMentalityOption(wanted, choices, choices));
    }

    private sealed class LiveMatchGateway : IGameGateway
    {
        public GameSnapshot Snapshot { get; set; } = DuringMatchSnapshot();
        public List<ActionStep> ExecutedSteps { get; } = new();

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default)
        {
            ExecutedSteps.Add(step);
            return Task.FromResult(new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Message = "applied"
            });
        }

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }
}
