using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public class PlayerTweakStateTests
{
    private static readonly Dictionary<int, int> Sheet = new()
    {
        [9] = 109, [12] = 112, [10] = 110, [7] = 107, [1] = 101, [25] = 125
    };

    private static PendingTweakOperation Tweak(int? index, string operation = "Active", string id = "EaseOff") =>
        PlayerTweakState.Identify(new PendingTweakOperation
        {
            TweakId = id, Operation = operation, TargetPlayerIndex = index
        }, Sheet);

    [Fact]
    public void SubstituteRetainsTeamSheetIdentityWhileSharingALiveSlotWithHisPredecessor()
    {
        var active = new[] { Tweak(9) };
        var pending = new[] { Tweak(12, "Apply") };
        Assert.Equal(12, pending[0].TargetPlayerIndex);
        Assert.Equal(112, pending[0].TargetPlayerId);
        Assert.Equal(new PlayerTweakState(false, true, false), PlayerTweakState.Read("easeoff", 112, active, pending));
        Assert.Equal(new PlayerTweakState(true, false, false), PlayerTweakState.Read("EaseOff", 109, active, pending));
        Assert.Equal(125, Tweak(25).TargetPlayerId);
    }

    [Fact]
    public void SubsequentPlayersCanApplyTheSameTweakAndRemoveItIndividually()
    {
        var active = new List<PendingTweakOperation>();
        foreach (var index in new[] { 12, 10, 7, 1 })
        {
            var apply = new[] { Tweak(index, "Apply") };
            var id = Sheet[index];
            Assert.Equal(new PlayerTweakState(false, true, false), PlayerTweakState.Read("EaseOff", id, active, apply));
            active.Add(Tweak(index));
        }
        var remove = new[] { Tweak(12, "Remove") };
        foreach (var row in active)
        {
            var state = PlayerTweakState.Read("EaseOff", row.TargetPlayerId!.Value, active, remove);
            Assert.Equal(row.TargetPlayerIndex != 12, state!.Value.IsOn);
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(null)]
    [InlineData(26)]
    [InlineData(13)]
    public void MissingOrInvalidIndexNeverConfirmsAToggle(int? index)
    {
        var bad = Tweak(index);
        Assert.Null(bad.TargetPlayerId);
        var active = new[] { Tweak(10) };
        Assert.Null(PlayerTweakState.Read("EaseOff", 110, active, new[] { bad }));
        Assert.Null(PlayerTweakState.Read("EaseOff", 110, new[] { bad }, Array.Empty<PendingTweakOperation>()));
        Assert.True(PlayerTweakState.Read("EaseOff", 110, active, new[] { Tweak(index, "Apply", "KeepItSimple") })!.Value.Active);
    }

    [Fact]
    public void MatchRosterSkipsTheEmptyBenchSeatForBothSubstitutes()
    {
        // Everton away: S10 was empty. Fiorini and Jankovic came on at ST and AMCR.
        const int fiorini = 2002117723, jankovic = 2002093718;
        var selection = Enumerable.Range(0, 20).ToDictionary(i => i, i => i + 100);
        selection[22] = jankovic;
        selection[21] = fiorini;
        var roster = PlayerTweakState.MatchRoster(selection);

        Assert.Equal(21, PlayerTweakState.SelectionIndex(roster, jankovic));
        Assert.Equal(20, PlayerTweakState.SelectionIndex(roster, fiorini));
        Assert.Equal(108, roster[8]);
        Assert.Equal(110, roster[10]);
        Assert.False(roster.ContainsKey(22));
        Assert.Equal(jankovic, selection[22]);
        Assert.False(selection.ContainsKey(20));

        var pending = new[] { PlayerTweakState.Identify(Tweak(21, "Apply"), roster) };
        Assert.Equal(21, pending[0].TargetPlayerIndex);
        Assert.Equal(jankovic, pending[0].TargetPlayerId);
        Assert.True(PlayerTweakState.Read("EaseOff", jankovic, [], pending)!.Value.IsOn);
        Assert.False(PlayerTweakState.Read("EaseOff", fiorini, [], pending)!.Value.IsOn);

        var active = new[] { PlayerTweakState.Identify(Tweak(21), roster), PlayerTweakState.Identify(Tweak(20), roster) };
        var remove = new[] { PlayerTweakState.Identify(Tweak(20, "Remove"), roster) };
        Assert.Equal(fiorini, remove[0].TargetPlayerId);
        Assert.True(PlayerTweakState.Read("EaseOff", jankovic, active, remove)!.Value.IsOn);
        Assert.False(PlayerTweakState.Read("EaseOff", fiorini, active, remove)!.Value.IsOn);
    }

    [Fact]
    public void MultipleEmptySeatsDoNotShiftStartersOrReorderTheBench()
    {
        var selection = Enumerable.Range(0, 11).ToDictionary(i => i, i => i + 100);
        selection[25] = 125;
        selection[12] = 112;
        selection[17] = 117;
        var roster = PlayerTweakState.MatchRoster(selection);
        Assert.Equal(110, roster[10]);
        Assert.Equal(112, roster[11]);
        Assert.Equal(117, roster[12]);
        Assert.Equal(125, roster[13]);
        Assert.Null(PlayerTweakState.Identify(Tweak(14), roster).TargetPlayerId);
    }

    [Fact]
    public void FullSelectionIncludingLastSubstituteKeepsAllIndices()
    {
        var selection = Enumerable.Range(0, PreMatchSelection.SlotCount).ToDictionary(i => i, i => i + 100);
        var roster = PlayerTweakState.MatchRoster(selection);
        Assert.All(selection, p => Assert.Equal(p.Value, roster[p.Key]));
    }

    [Theory]
    [InlineData(12, 101)]
    [InlineData(12, 0)]
    [InlineData(12, -1)]
    [InlineData(26, 150)]
    [InlineData(-1, 150)]
    [InlineData(5, null)]
    public void InvalidOrPartialSelectionDoesNotIdentifyTargets(int slot, int? id)
    {
        var selection = Enumerable.Range(0, 11).ToDictionary(i => i, i => i + 100);
        if (id.HasValue) selection[slot] = id.Value;
        else selection.Remove(slot);
        var roster = PlayerTweakState.MatchRoster(selection);
        Assert.Empty(roster);
        Assert.Null(PlayerTweakState.Identify(Tweak(1), roster).TargetPlayerId);
    }

    [Fact]
    public void RejectDuplicateOrMissingIdentity()
    {
        var duplicate = new Dictionary<int, int>(Sheet) { [11] = 112 };
        Assert.Null(PlayerTweakState.SelectionIndex(duplicate, 112));
        Assert.Null(PlayerTweakState.SelectionIndex(duplicate, 113));
        Assert.Null(PlayerTweakState.Identify(Tweak(12), duplicate).TargetPlayerId);
    }
}
