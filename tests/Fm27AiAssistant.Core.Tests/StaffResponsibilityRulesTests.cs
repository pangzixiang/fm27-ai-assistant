using Fm27AiAssistant.Core.Domain;
using Xunit;
using Duty = Fm27AiAssistant.Core.Domain.StaffResponsibilityRules.Duty;

namespace Fm27AiAssistant.Core.Tests;

public sealed class StaffResponsibilityRulesTests
{
    private static readonly Duty Training = new(new("5", "4", "first", "Training"), true, "", false, true);
    private static readonly Duty Media = new(new("4", "2", "first", "Press conference"), false, "Coach", true, false);
    private static readonly Duty HandedOff = Training with { Human = false, Holder = "Assistant" };

    [Theory]
    [InlineData(" human ", true)]
    [InlineData("DELEGATE", false)]
    [InlineData("assistant", null)]
    [InlineData("Jane Doe", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NeverTurnsNamedOrUnknownStaffIntoGenericDelegation(string? input, bool? expected) =>
        Assert.Equal(expected, StaffResponsibilityRules.RequestedControl(input));

    [Fact]
    public void ExactSingleDutyOnly()
    {
        Assert.Equal(Training, StaffResponsibilityRules.UniqueDuty([Training, Media], " training "));
        Assert.Null(StaffResponsibilityRules.UniqueDuty([Training, Media], "Train"));
        Assert.Null(StaffResponsibilityRules.UniqueDuty([Training, Media], null));
        Assert.Null(StaffResponsibilityRules.UniqueDuty([Training, Training], "Training"));
        Assert.Null(StaffResponsibilityRules.UniqueDuty([Training,
            Training with { Id = Training.Id with { Team = "u19" } }], "Training"));
        Assert.Null(StaffResponsibilityRules.UniqueDuty([Training,
            Media with { Id = Media.Id with { Group = "" } }], "Training"));
    }

    [Fact]
    public void ToggleRequiresCleanEditorAndDirectionSpecificPermission()
    {
        Assert.True(StaffResponsibilityRules.CanToggle(Training, false, false));
        Assert.True(StaffResponsibilityRules.CanToggle(Media, true, false));
        Assert.False(StaffResponsibilityRules.CanToggle(Training, true, false));
        Assert.False(StaffResponsibilityRules.CanToggle(Media, false, false));
        Assert.False(StaffResponsibilityRules.CanToggle(Training with { CanDelegate = false }, false, false));
        Assert.False(StaffResponsibilityRules.CanToggle(Media with { CanTake = false }, true, false));
        Assert.False(StaffResponsibilityRules.CanToggle(Media, true, null));
        Assert.False(StaffResponsibilityRules.CanToggle(Training, false, true));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    [InlineData(null, true, false)]
    [InlineData(null, false, false)]
    public void DraftAndConfirmationMustReadBackDistinctStates(bool? canRevert, bool draft, bool valid) =>
        Assert.Equal(valid, StaffResponsibilityRules.OnlyRequestedChange(
            [Training, Media], [Media, HandedOff], Training.Id, false, canRevert, draft));

    [Fact]
    public void NeverConfirmsCollateralChangesOrPartialLists()
    {
        bool Matches(params Duty[] rows) => StaffResponsibilityRules.OnlyRequestedChange(
            [Training, Media], rows, Training.Id, false, true, true);
        Assert.False(Matches(Training, Media));
        Assert.False(Matches(HandedOff));
        Assert.False(Matches(HandedOff, Media with { Human = true }));
        Assert.False(Matches(HandedOff, Media with { Holder = "Another coach" }));
        Assert.False(Matches(HandedOff, HandedOff));
        Assert.False(Matches(HandedOff with { Id = Training.Id with { Group = "8" } }, Media));
        Assert.False(Matches(HandedOff with { Id = Training.Id with { Team = "u19" } }, Media));
        Assert.False(Matches(HandedOff with { Id = Training.Id with { Tab = "0" } }, Media));
    }
}
