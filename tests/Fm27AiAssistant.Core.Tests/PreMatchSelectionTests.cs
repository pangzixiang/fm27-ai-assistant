using System.Text.Json;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class PreMatchSelectionTests
{
    private static readonly PlayerSnapshot Injured = new() { PlayerId = 2000134778, Name = "博扬·科瓦切维奇", IsInjured = true };

    [Fact]
    public void SelectedInjuriesUseStableIdsNotNamesOrCondition()
    {
        var fit = new PlayerSnapshot { PlayerId = 42, Name = Injured.Name };
        var other = new PlayerSnapshot { PlayerId = 67263546, IsInjured = true, Condition = 91 };
        var selection = new PreMatchSelection(new Dictionary<int, int> { [9] = 42, [19] = Injured.PlayerId }, [fit, other, Injured]);
        var issue = Assert.Single(selection.Blockers());
        Assert.Equal(19, issue.Slot);
        Assert.Equal(Injured, issue.Player);
        Assert.Contains("slot_index=19", PreMatchSelection.Describe(issue.Slot, issue.Player));
        var repaired = selection with { Slots = new Dictionary<int, int> { [9] = 42 } };
        Assert.Empty(repaired.Blockers());
        Assert.True(repaired.UnsafeQuickPick);
        Assert.False((repaired with { Squad = [fit] }).UnsafeQuickPick);
        Assert.True((repaired with { Squad = [] }).UnsafeQuickPick);
    }

    [Theory]
    [InlineData("submit_team", 19, true)]
    [InlineData("submit_team", 9, false)]
    [InlineData("kick_off", 19, false)]
    [InlineData("proceed_stage", 19, false)]
    [InlineData("quick_pick_lineup", 19, false)]
    public void OnlySubmissionCanRemoveAnIdentifiedInjuredSub(string action, int slot, bool expected)
    {
        var slots = new Dictionary<int, int> { [slot] = Injured.PlayerId };
        var selection = new PreMatchSelection(slots, [Injured]);
        Assert.Equal(expected, selection.CanRemoveInjuredSub(action, slot, Injured));
        Assert.False(selection.CanRemoveInjuredSub(action, slot, Injured with { IsInjured = false, IsSuspended = true }));
        Assert.False(selection.CanRemoveInjuredSub(action, slot, Injured with { PlayerId = 1 }));
        slots[3] = Injured.PlayerId;
        Assert.False(selection.CanRemoveInjuredSub(action, slot, Injured));
    }

    [Fact]
    public void RemovalRequiresUnchangedStartersAndRemainingSubstitutes()
    {
        var before = new PreMatchSelection(new Dictionary<int, int> { [9] = 1, [19] = 2, [20] = 3 }, []);
        Assert.True(before.OnlyRemoved(19, new Dictionary<int, int> { [9] = 1, [19] = 3 }));
        Assert.True(before.OnlyRemoved(19, new Dictionary<int, int> { [9] = 1, [20] = 3 }));
        Assert.False(before.OnlyRemoved(19, new Dictionary<int, int> { [9] = 3, [20] = 1 }));
        Assert.False(before.OnlyRemoved(19, new Dictionary<int, int> { [9] = 1, [19] = 2 }));
        Assert.False(before.OnlyRemoved(19, before.Slots));
    }

    [Fact]
    public void OneButtonInjuryRejectionIsNotConfirmation()
    {
        var error = new ActiveDialogSnapshot { IsOpen = true, Title = "阵容选择", Body = "博扬·科瓦切维奇由于受伤，这场比赛无法出场。", Buttons = ["确定"] };
        var before = new MatchDayFlowSnapshot { Phase = "PreMatchLineup" };
        var result = MatchKickoffRules.FormatSubmitTeamOutcome(before, before with { ActiveDialog = error }, "SubmitTeam", "SubmitTeam");
        Assert.Equal(VerificationStatus.Rejected, result.Status);
        Assert.Contains("博扬", result.Message);
        Assert.Contains("set_starter", result.Message);
        var confirm = error with { Body = "球员缺乏比赛锻炼。进入比赛?", Buttons = ["是", "否"] };
        Assert.Equal(VerificationStatus.Applied, MatchKickoffRules.FormatSubmitTeamOutcome(before, before with { ActiveDialog = confirm }, "SubmitTeam", "SubmitTeam").Status);
        Assert.False(PreMatchSelection.IsSelectionError(error with { Buttons = ["是", "否"] }));
    }

    [Fact]
    public void McpSchemaExposesBenchForTargetedReplacement()
    {
        var tool = McpToolConsolidation.McpCoreDefinitions.Single(t => t.Name == "propose_tactic_change");
        using var schema = JsonDocument.Parse(tool.ParametersJsonSchema);
        Assert.Equal(PreMatchSelection.SlotCount - 1, schema.RootElement.GetProperty("properties").GetProperty("slot_index").GetProperty("maximum").GetInt32());
    }
}
