using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.42 (Hermes issue 9a9b1176f1): a save that already owns a tactic in slot 1
/// must still be able to create a NEW tactic with a custom formation in an empty slot 2 or 3.
/// </summary>
public sealed class V142CreateTacticInEmptySlotTests
{
    private static TacticSnapshot Tactic(int validSlots, bool withLineup = true)
    {
        var slots = new List<TacticSlotInfo>();
        for (var slot = 1; slot <= 3; slot++)
            slots.Add(new TacticSlotInfo { Slot = slot, Name = $"T{slot}", Valid = slot <= validSlots, Active = slot == 1 });

        return new TacticSnapshot
        {
            ActiveSlot = 0,
            TacticCount = validSlots,
            TacticSlots = slots,
            TacticName = "现有战术",
            InPossessionFormation = withLineup ? "4-2-3-1" : string.Empty,
            Starters = withLineup ? new List<TacticSlotSnapshot> { new() { SlotIndex = 0, PlayerName = "A" } } : new List<TacticSlotSnapshot>()
        };
    }

    [Fact]
    public void CanCreate_NullTactic_AllowsSlot1()
    {
        var result = TacticCreationRules.CanCreateNewTacticInEmptySlot(null);
        Assert.True(result.Allowed);
        Assert.Equal(1, result.TargetSlot);
        Assert.Null(result.RejectReason);
    }

    [Fact]
    public void CanCreate_NoLineup_AllowsInitialSetup()
    {
        var result = TacticCreationRules.CanCreateNewTacticInEmptySlot(Tactic(1, withLineup: false));
        Assert.True(result.Allowed);
        Assert.Equal(1, result.TargetSlot);
        Assert.Null(result.RejectReason);
    }

    [Fact]
    public void CanCreate_ZeroValidSlots_AllowsSlot1()
    {
        var result = TacticCreationRules.CanCreateNewTacticInEmptySlot(Tactic(0));
        Assert.True(result.Allowed);
        Assert.Equal(1, result.TargetSlot);
    }

    [Fact]
    public void CanCreate_OneValidSlot_AllowsEmptySlot2()
    {
        var result = TacticCreationRules.CanCreateNewTacticInEmptySlot(Tactic(1));
        Assert.True(result.Allowed);
        Assert.Equal(2, result.TargetSlot);
        Assert.Null(result.RejectReason);
    }

    [Fact]
    public void CanCreate_TwoValidSlots_AllowsEmptySlot3()
    {
        var result = TacticCreationRules.CanCreateNewTacticInEmptySlot(Tactic(2));
        Assert.True(result.Allowed);
        Assert.Equal(3, result.TargetSlot);
    }

    [Fact]
    public void CanCreate_ThreeValidSlots_Rejects()
    {
        var result = TacticCreationRules.CanCreateNewTacticInEmptySlot(Tactic(3));
        Assert.False(result.Allowed);
        Assert.Equal(0, result.TargetSlot);
        Assert.Contains("clear_slot", result.RejectReason);
    }

    [Fact]
    public void CanCreate_NoSlotList_FallsBackToTacticCount()
    {
        var tactic = Tactic(1) with { TacticSlots = new List<TacticSlotInfo>() };
        var result = TacticCreationRules.CanCreateNewTacticInEmptySlot(tactic);
        Assert.True(result.Allowed);
        Assert.Equal(2, result.TargetSlot);
    }

    [Theory]
    [InlineData("创建新战术", false, true)]
    [InlineData(" 新建战术 ", false, true)]
    [InlineData("Create New Tactic", false, true)]
    [InlineData("new tactic", false, true)]
    [InlineData("创建新战术", true, false)]
    [InlineData("导出战术", false, false)]
    [InlineData(null, false, false)]
    [InlineData("   ", false, false)]
    public void IsCreateNewTacticMenuItem_MatchesLeafLabels(string? label, bool hasChildren, bool expected)
    {
        Assert.Equal(expected, TacticCreationRules.IsCreateNewTacticMenuItem(label, hasChildren));
    }

    [Fact]
    public void MatchWizardOptionIndex_EmptyLabels_ReturnsMinusOne()
    {
        Assert.Equal(-1, TacticCreationRules.MatchWizardOptionIndex(Array.Empty<string>(), "3-5-2"));
    }

    [Fact]
    public void MatchWizardOptionIndex_NoWanted_ReturnsFirst()
    {
        Assert.Equal(0, TacticCreationRules.MatchWizardOptionIndex(new[] { "4-4-2", "3-5-2" }, null));
    }

    [Fact]
    public void MatchWizardOptionIndex_ExactMatch()
    {
        Assert.Equal(1, TacticCreationRules.MatchWizardOptionIndex(new[] { "4-4-2", "3-5-2" }, " 3-5-2 "));
    }

    [Fact]
    public void MatchWizardOptionIndex_SubstringMatch()
    {
        Assert.Equal(2, TacticCreationRules.MatchWizardOptionIndex(new[] { "4-4-2", "4-2-3-1", "3-5-2 后腰 拉边" }, "后腰"));
    }

    [Fact]
    public void MatchWizardOptionIndex_TokenOverlapPrefersFormation()
    {
        var labels = new[] { "4-2-3-1 进攻", "3-4-3 拉边", "3-5-2 后腰 拉边" };
        Assert.Equal(2, TacticCreationRules.MatchWizardOptionIndex(labels, "3-5-2 后腰 拉边"));
        Assert.Equal(1, TacticCreationRules.MatchWizardOptionIndex(labels, "3-4-3"));
    }

    [Theory]
    [InlineData("4-2-3-1 后腰 拉开", 1)]
    [InlineData("4-2-3-1 后腰 拉边", 1)]
    [InlineData("4-2-3-1 后腰 收缩", -1)]
    public void WizardMatchesOnlyTheRequestedFormationVariant(string wanted, int index) =>
        Assert.Equal(index, TacticCreationRules.MatchWizardOptionIndex(["4-2-3-1 收缩", "4-2-3-1后腰 拉开"], wanted));

    [Fact]
    public void MatchWizardOptionIndex_NoMatch_ReturnsMinusOne()
    {
        Assert.Equal(-1, TacticCreationRules.MatchWizardOptionIndex(new[] { "4-4-2", "4-2-3-1" }, "3-5-2 后腰 拉边"));
        // Different formation sharing a modifier word ("后腰") must NOT match, so the wizard switches to the "所有" tab.
        Assert.Equal(-1, TacticCreationRules.MatchWizardOptionIndex(
            new[] { "4-3-3 后腰 拉开", "4-2-3-1后腰 拉开", "3-4-3 后腰 拉开" }, "3-5-2 后腰 拉边"));
    }

    [Fact]
    public void VerifyNewTacticCreated_ExistingTactic_RequiresNewSlotAndLineup()
    {
        Assert.True(TacticCreationRules.VerifyNewTacticCreated(1, 2, true, true, true, 11));
        Assert.False(TacticCreationRules.VerifyNewTacticCreated(1, 1, true, true, true, 11));
        Assert.False(TacticCreationRules.VerifyNewTacticCreated(1, 2, false, true, true, 11));
        Assert.False(TacticCreationRules.VerifyNewTacticCreated(1, 2, true, true, true, 9));
        Assert.True(TacticCreationRules.VerifyNewTacticCreated(1, 2, true, true, false, 0));
    }

    [Fact]
    public void VerifyNewTacticCreated_InitialSetup_UsesHasTacticNow()
    {
        Assert.True(TacticCreationRules.VerifyNewTacticCreated(0, 1, true, true, true, 11));
        Assert.False(TacticCreationRules.VerifyNewTacticCreated(0, 1, true, false, true, 11));
        Assert.False(TacticCreationRules.VerifyNewTacticCreated(0, 1, true, true, true, 4));
        Assert.True(TacticCreationRules.VerifyNewTacticCreated(0, 0, false, true, false, 0));
    }
}
