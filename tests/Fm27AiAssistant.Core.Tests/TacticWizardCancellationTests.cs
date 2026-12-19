using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class TacticWizardCancellationTests
{
    private static readonly string[] Styles = ["控制球权", "高位压迫", "快速防反", "空白"];
    private static readonly string[] Formations = ["4-2-2-2 后腰 拉开", "4-4-1-1 2 后腰", "4-1-4-1 后腰", "4-3-3 后腰 拉开"];

    [Fact]
    public void MentalityIsNotAStyleAndPhasesHaveIndependentChoices()
    {
        Assert.True(TacticCreationRules.IsUnavailableWizardOption(0, "积极进取", Styles, false));
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(0, "快速防反", Styles, false));
        Assert.True(TacticCreationRules.IsUnavailableWizardOption(2, "4-2-3-1", Formations, true));
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(2, "4-3-3 后腰 拉边", Formations, true));
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(1, "4-2-3-1", [.. Formations, "4-2-3-1 后腰 拉开"], true));
    }

    [Fact]
    public void MissingOrAmbiguousControlsCannotProveAnOptionIsUnavailable()
    {
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(0, "积极进取", [], false));
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(0, "积极进取", Formations, false));
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(1, "4-2-3-1", Styles, true));
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(1, "4-2-3-1", Formations, false));
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(2, "4-2-3-1", Formations[..3], true));
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(2, "", Formations, true));
        Assert.False(TacticCreationRules.IsUnavailableWizardOption(2, "4-2-3-1", [.. Formations, ""], true));
    }

    private static GameSnapshot Career(int count = 1) => new()
    {
        CurrentDate = "2033-10-15",
        Save = new() { ClubName = "Roma", SaveFileName = "test.fm" },
        Tactic = new()
        {
            TacticName = "A",
            TacticCount = count,
            ActiveSlot = 0,
            TacticSlots =
            [
                new() { Slot = 1, Name = "A", Valid = true, Active = true },
                new() { Slot = 2, Name = count > 1 ? "B" : "", Valid = count > 1 },
                new() { Slot = 3, Name = count > 2 ? "C" : "", Valid = count > 2 }
            ],
            InPossessionFormation = "3-4-3 后腰 收缩",
            OutOfPossessionFormation = "3-4-3 后腰 收缩"
        }
    };

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void CancellationRequiresAnEmptySlotAndTheSameCareer(int count, bool expected)
    {
        var first = Career(count);
        var fresh = Career(count);
        Assert.Equal(expected, TacticCreationRules.VerifyWizardCancellation(first, fresh));
        Assert.False(TacticCreationRules.VerifyWizardCancellation(first, fresh with { CurrentDate = "2033-10-16" }));
        Assert.False(TacticCreationRules.VerifyWizardCancellation(first, fresh with { Save = fresh.Save with { SaveFileName = "other.fm" } }));
        Assert.False(TacticCreationRules.VerifyWizardCancellation(first, fresh with { Match = new() { IsDuringMatch = true } }));
        Assert.False(TacticCreationRules.VerifyWizardCancellation(first, fresh with { CanApplyWrites = false }));
    }

    [Fact]
    public void MissingUnknownAndChangedSlotsDoNotProveCancellation()
    {
        var first = Career();
        var t = first.Tactic;
        Assert.False(TacticCreationRules.VerifyWizardCancellation(first, Career(2)));
        foreach (var changed in new[]
        {
            t with { TacticCount = 2 },
            t with { ActiveSlot = 1 },
            t with { TacticName = "B" },
            t with { InPossessionFormation = "" },
            t with { OutOfPossessionFormation = "4-3-3" },
            t with { TacticSlots = t.TacticSlots.Take(2).ToList() },
            t with { TacticSlots = t.TacticSlots.Select(s => s.Slot == 3 ? s with { AvailabilityKnown = false } : s).ToList() },
            t with { TacticSlots = t.TacticSlots.Select(s => s with { Slot = 1 }).ToList() }
        })
        {
            var after = first with { Tactic = changed };
            Assert.False(TacticCreationRules.VerifyWizardCancellation(first, after));
            if (changed.TacticSlots != t.TacticSlots)
                Assert.False(TacticCreationRules.VerifyWizardCancellation(after, after));
        }
    }
}
