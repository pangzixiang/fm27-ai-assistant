using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class TacticSlotRulesTests
{
    private static readonly TacticSnapshot Bremen = new() { ActiveSlot = 1, TacticName = "4-3-3" };

    [Fact]
    public void IncompleteBindingsDoNotProveThatAnInactiveSlotIsEmpty()
    {
        var result = TacticSlotRules.Resolve(Bremen, 2, [(null, false), (null, true), (null, false)], []);
        Assert.Equal(2, result.TacticCount);
        Assert.False(result.TacticSlots[0].AvailabilityKnown);
        Assert.True(result.TacticSlots[1].Active);
        Assert.Equal("4-3-3", result.TacticSlots[1].Name);
        Assert.False(result.TacticSlots[2].AvailabilityKnown);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("4-2-3-1", false)]
    public void SwitchButtonOrSlotNameIdentifiesTheSecondOccupiedSlot(string? name, bool hasButton)
    {
        var result = TacticSlotRules.Resolve(Bremen, 2, [(name, null), (null, true), (null, null)],
            hasButton ? [1] : []);
        Assert.True(result.TacticSlots[0].Valid);
        Assert.False(result.TacticSlots[0].Active);
        Assert.True(result.TacticSlots[2].AvailabilityKnown);
        Assert.False(result.TacticSlots[2].Valid);
    }

    [Fact]
    public void ActiveTacticAndUnpopulatedFlagsCannotConfirmOtherSlotsAreEmpty()
    {
        var result = TacticSlotRules.Resolve(Bremen, null, [(null, false), (null, false), (null, false)], []);
        Assert.True(result.TacticSlots[1].Valid);
        Assert.False(result.TacticSlots[0].AvailabilityKnown);
        Assert.False(result.TacticSlots[2].AvailabilityKnown);
    }

    [Fact]
    public void MissingCountAndFlagsDoNotProveOccupancy()
    {
        var result = TacticSlotRules.Resolve(new TacticSnapshot { ActiveSlot = -1 }, null,
            [(null, null), (null, null), (null, null)], []);
        Assert.All(result.TacticSlots, s => Assert.False(s.AvailabilityKnown || s.Valid || s.Active));
    }
}
