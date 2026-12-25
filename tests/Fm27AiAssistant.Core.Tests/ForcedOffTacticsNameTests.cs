using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class ForcedOffTacticsNameTests
{
    private static readonly PlayerSnapshot Forward = new() { PlayerId = 35, Name = "Forward", Position = "ST", SelectionSlotIndex = 9 };
    private static readonly PlayerSnapshot Missing = new() { PlayerId = 7, Name = "Steve Choquet", SelectionSlotIndex = 9 };
    private static readonly TacticSlotSnapshot Slot = new() { SlotIndex = 9, PlayerId = 7, PositionLabel = "AMCL" };
    private static readonly Dictionary<int, string> Forced = new() { [7] = MatchInjuryRules.SeverityMajor };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AbbreviatedInjuryUsesTheForcedPlayerIdAndProtectsTheShiftedForward(bool badge)
    {
        var injury = Assert.IsType<LiveMatchInjuredPlayerSnapshot>(MatchInjuryRules.MissingTacticsStarter(
            "S. Choquet", badge, [Missing, Forward], [Slot], [Forward], [], Forced));
        Assert.True(injury.MustSubOff);
        Assert.Equal(7, injury.PlayerId);
        Assert.Equal(9, injury.SlotIndex);
        Assert.Equal("AMCL", injury.Position);
        Assert.Equal("Steve Choquet", injury.Name);
        Assert.Equal("tactics-table", injury.Source);
        var m = new MatchSnapshot { KickoffLineup = [Forward], InjuredPlayers = [injury] };
        Assert.Equal(Missing.Name, MatchInjuryRules.SubstitutionTargetName(m, 9, 7));
        Assert.Null(MatchInjuryRules.SubstitutionTargetName(m, 10, 7));
        Assert.Null(MatchInjuryRules.SubstitutionTargetName(m, 9, 35));
        Assert.Equal(Forward.Name, MatchInjuryRules.SubstitutionTargetName(m with { InjuredPlayers = [] }, 9, 35));
    }

    [Theory]
    [InlineData("Choquet")]
    [InlineData("S Choquet")]
    [InlineData("S. Cho")]
    [InlineData("S.  Choquet")]
    [InlineData("S. Choquet II")]
    [InlineData("T. Choquet")]
    [InlineData("S.")]
    [InlineData("")]
    public void NoPartialOrWrongInitialMatch(string label)
    {
        Assert.Null(MatchInjuryRules.MissingTacticsStarter(label, true, [Missing, Forward], [Slot], [Forward], [], Forced, 9));
    }

    [Theory]
    [InlineData("Sara Choquet")]
    [InlineData("S. Choquet")]
    [InlineData("Steve Choquet")]
    public void AmbiguousRowsFailEvenWithAnInjuryBadgeAndAForcedExit(string name)
    {
        var squad = new[] { Missing, Forward, new PlayerSnapshot { Name = name, PlayerId = 42 } };
        Assert.Null(MatchInjuryRules.TacticsRowPlayer("S. Choquet", squad));
        Assert.Null(MatchInjuryRules.MissingTacticsStarter("S. Choquet", true, squad, [Slot], [Forward], [], Forced, 9));
    }

    [Theory]
    [InlineData(7, "Minor")]
    [InlineData(7, "Injured")]
    [InlineData(35, "Major")]
    public void ShortLabelNeedsTheSamePlayersForcedExit(int id, string severity)
    {
        var frame = new Dictionary<int, string> { [id] = severity };
        Assert.Null(MatchInjuryRules.MissingTacticsStarter("S. Choquet", true, [Missing, Forward], [Slot], [Forward], [], frame, 9));
    }

    [Fact]
    public void EnglishNameIsAnAliasForOneIdOnly()
    {
        var p = Missing with { Name = "本地姓名", EnglishName = Missing.Name };
        Assert.Equal(7, MatchInjuryRules.TacticsRowPlayer("S. Choquet", [p])?.PlayerId);
        Assert.Null(MatchInjuryRules.TacticsRowPlayer("S. Choquet", [p, Forward with { EnglishName = "Sam Choquet" }]));
        Assert.Equal(p.Name, MatchInjuryRules.MissingTacticsStarter("S. Choquet", true, [p, Forward], [Slot],
            [Forward], [], Forced)?.Name);
    }

    [Fact]
    public void NoInjuryTargetForAPlayerOnThePitchOrSentOffOrWithoutAConfirmedSlot()
    {
        var players = new[] { Missing, Forward };
        Assert.Null(MatchInjuryRules.MissingTacticsStarter("S. Choquet", true, players, [Slot], players, [], Forced));
        Assert.Null(MatchInjuryRules.MissingTacticsStarter("S. Choquet", true, players, [Slot], [Forward], [Missing.Name], Forced));
        Assert.Null(MatchInjuryRules.MissingTacticsStarter("S. Choquet", true, players, [Slot], [Forward], [], Forced, 10));
        var previous = Slot with { PlayerId = 93 };
        Assert.Null(MatchInjuryRules.MissingTacticsStarter("S. Choquet", true, players, [previous], [Forward], [], Forced));
        Assert.Equal(7, MatchInjuryRules.MissingTacticsStarter("S. Choquet", true, players, [previous],
            [Forward], [], Forced, 9)?.PlayerId);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("wrong incoming")]
    [InlineData("wrong outgoing")]
    [InlineData("other forward")]
    [InlineData("reordered")]
    [InlineData("cancelled")]
    [InlineData("resumed")]
    [InlineData("no injury")]
    [InlineData("red card")]
    [InlineData("duplicate")]
    [InlineData("missing row")]
    public void ForcedExitDraftRestoresOnlyTheExactTenPlayersAndTheVerifiedPair(string scenario)
    {
        var compact = Enumerable.Range(0, 10).Select(i => new PlayerSnapshot
        {
            PlayerId = 100 + i, Name = $"Player {i}", SelectionSlotIndex = i
        }).ToList();
        var restored = compact.Select(p => p.SelectionSlotIndex == 9 ? p with { SelectionSlotIndex = 10 } : p).ToList();
        var incoming = new PlayerSnapshot { PlayerId = 13, Name = "Replacement" };
        var injury = new LiveMatchInjuredPlayerSnapshot
        {
            PlayerId = 7, Name = Missing.Name, MustSubOff = true, Source = "tactics-table", SlotIndex = 9
        };
        var match = new MatchSnapshot
        {
            MatchId = "away", IsDuringMatch = true, IsPaused = true, HasBindingLineupReadback = true, Minute = 40,
            KickoffLineup = compact, Bench = [incoming], InjuredPlayers = [injury], UsedSubstituteIds = [102, 107, 109]
        };
        var history = new MatchBench();
        var row = new LiveMatchPendingSubstitutionSnapshot { SlotIndex = 9, IncomingPlayerId = 13 };
        void ReadTen() => history.Read("away", [incoming], compact, true, [], match.UsedSubstituteIds, 40);
        ReadTen();
        switch (scenario)
        {
            case "wrong incoming": row = row with { IncomingPlayerId = 14 }; break;
            case "other forward": restored[9] = restored[9] with { PlayerId = 200 }; break;
            case "reordered": restored[9] = compact[9]; break;
            case "no injury": match.InjuredPlayers.Clear(); break;
            case "red card": match.SentOff.Add("Other"); break;
            case "duplicate": compact[1] = compact[0]; break;
            case "missing row": restored.RemoveAt(1); break;
        }
        history.RecordSubmission(match, 9, scenario == "wrong outgoing" ? 109 : 7, 13);
        if (scenario == "cancelled") ReadTen();
        if (scenario == "resumed") history.EndPause();
        var result = history.Read("away", [incoming], restored, true, [row], match.UsedSubstituteIds, 40);
        var draft = Assert.Single(result.Pending);
        Assert.Equal(match.UsedSubstituteIds, result.Used);
        if (scenario != "valid")
        {
            Assert.Null(draft.OutgoingPlayerId);
            return;
        }
        Assert.Equal(7, draft.OutgoingPlayerId);
        Assert.Equal(9, draft.OutgoingSlotIndex);
        Assert.Equal(Missing.Name, draft.OutgoingPlayerName);
        Assert.Equal(13, draft.IncomingPlayerId);
        Assert.Empty(result.Bench);
        restored.Add(incoming with { SelectionSlotIndex = 9 });
        var final = history.Read("away", [incoming], restored, true, [], match.UsedSubstituteIds);
        Assert.Empty(final.Pending);
        Assert.Equal(new[] { 13, 102, 107, 109 }, final.Used);
    }
}
