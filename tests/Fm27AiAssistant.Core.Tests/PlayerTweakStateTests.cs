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
    public void RejectDuplicateOrMissingIdentity()
    {
        var duplicate = new Dictionary<int, int>(Sheet) { [11] = 112 };
        Assert.Null(PlayerTweakState.SelectionIndex(duplicate, 112));
        Assert.Null(PlayerTweakState.SelectionIndex(duplicate, 113));
        Assert.Null(PlayerTweakState.Identify(Tweak(12), duplicate).TargetPlayerId);
    }
}
