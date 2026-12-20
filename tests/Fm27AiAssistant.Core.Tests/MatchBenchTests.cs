using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class MatchBenchTests
{
    private static readonly PlayerSnapshot First = new() { PlayerId = 2000015300, SelectionSlotIndex = 17, Condition = 92 };
    private static readonly PlayerSnapshot Second = new() { PlayerId = 2002116112, SelectionSlotIndex = 12 };
    private static readonly PlayerSnapshot Fresh = new() { PlayerId = 107, SelectionSlotIndex = 13 };
    private static readonly PlayerSnapshot[] Sheet = [First, Second, Fresh];

    [Fact]
    public void ReplacedSubstituteStaysOffBenchThroughExtraTimeAndTemporaryLossOfBindings()
    {
        var history = new MatchBench();
        var first = history.Read("cup", Sheet, [First with { SelectionSlotIndex = 9 }], true, [], []);
        Assert.Equal(First.PlayerId, Assert.Single(first.Used));
        Assert.DoesNotContain(First, first.Bench);

        var second = history.Read("cup", Sheet, [Second with { SelectionSlotIndex = 9 }], true, [], [Second.PlayerId]);
        Assert.Equal(Fresh, Assert.Single(second.Bench));
        Assert.Equal(new[] { First.PlayerId, Second.PlayerId }, second.Used);
        Assert.Single(first.Used);
        Assert.Equal(Fresh, Assert.Single(history.Read("", Sheet, [], false, [], []).Bench));
        Assert.Equal(Fresh, Assert.Single(history.Read("cup", Sheet, [], false, [], []).Bench));

        var match = new MatchSnapshot { Minute = 106, UsedSubstituteIds = second.Used, Bench = [.. Sheet] };
        Assert.Null(MatchBench.EligibleIncoming(match, First.PlayerId));
        Assert.Equal(Fresh, MatchBench.EligibleIncoming(match, Fresh.PlayerId));
    }

    [Fact]
    public void DraftOrVisibleRowCanBeCancelledWithoutConsumingAPlayer()
    {
        var history = new MatchBench();
        var draft = new LiveMatchPendingSubstitutionSnapshot { SlotIndex = 9, IncomingPlayerId = First.PlayerId };
        var staged = history.Read("cup", Sheet, [], true, [draft], []);
        Assert.DoesNotContain(First, staged.Bench);
        Assert.Empty(staged.Used);
        var visible = history.Read("cup", Sheet, [First], false, [], []);
        Assert.DoesNotContain(First, visible.Bench);
        Assert.Empty(visible.Used);
        Assert.Equal(Sheet, history.Read("cup", Sheet, [], true, [], []).Bench);
    }

    [Fact]
    public void NativeEvidenceWorksAtFirstReadAndIsScopedToOneFixtureAndSave()
    {
        var history = new MatchBench();
        var late = history.Read("cup", Sheet, [], false, [], [First.PlayerId, First.PlayerId]);
        Assert.DoesNotContain(First, late.Bench);
        Assert.Single(late.Used);
        Assert.Equal(Sheet, history.Read("league", Sheet, [], true, [], []).Bench);
        history.Read("league", Sheet, [Second], true, [], []);
        history.Reset();
        Assert.Equal(Sheet, history.Read("league", Sheet, [], true, [], []).Bench);
    }
}
