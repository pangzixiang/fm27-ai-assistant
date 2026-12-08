using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V227SubmitTeamAndShirtNumbersTests
{
    [Fact]
    public void SquadNumbersAndRegistrationSuppressGhostPlayerChatAndClearButton()
    {
        Assert.True(MatchKickoffRules.IsNonConversationContinueState("SquadNumbers"));
        Assert.True(MatchKickoffRules.IsNonConversationContinueState("SquadRegistration"));
        Assert.True(MatchKickoffRules.IsNonConversationContinueState("Registration"));
        Assert.True(MatchKickoffRules.IsNonConversationContinueState("Tactics"));
        Assert.True(MatchKickoffRules.IsNonConversationContinueState("SubmitTeam"));
        Assert.False(MatchKickoffRules.IsNonConversationContinueState("PressConference"));
        Assert.False(MatchKickoffRules.IsNonConversationContinueState("TeamTalk"));
        Assert.False(MatchKickoffRules.IsNonConversationContinueState("CanContinue"));

        Assert.True(MatchKickoffRules.IsNonConversationActionLabel("清除"));
        Assert.True(MatchKickoffRules.IsNonConversationActionLabel("Clear"));
        Assert.True(MatchKickoffRules.IsNonConversationActionLabel("自动选择"));
        Assert.True(MatchKickoffRules.IsNonConversationActionLabel("Reset"));
        Assert.False(MatchKickoffRules.IsNonConversationActionLabel("我对你最近的表现非常满意。"));
        Assert.False(MatchKickoffRules.IsNonConversationActionLabel("离开新闻发布会"));
    }

    [Fact]
    public void SubmitTeamOutcomeSurfacesOpenedDialogSquadNumbersOrPendingInGame()
    {
        var before = new MatchDayFlowSnapshot
        {
            IsMatchDay = true,
            Phase = "PreMatchLineup",
            Readiness = "ActionRequired"
        };

        var withDialog = before with
        {
            ActiveDialog = new ActiveDialogSnapshot
            {
                IsOpen = true,
                Title = "阵容选择",
                Buttons = new List<string> { "稍等", "好的" }
            }
        };
        var dialogOutcome = MatchKickoffRules.FormatSubmitTeamOutcome(before, withDialog, "SubmitTeam", "SubmitTeam");
        Assert.Equal(VerificationStatus.Applied, dialogOutcome.Status);
        Assert.Contains("阵容选择", dialogOutcome.Message);
        Assert.Contains("respond_dialog", dialogOutcome.Message);

        var squadNumbersOutcome = MatchKickoffRules.FormatSubmitTeamOutcome(before, before, "SubmitTeam", "SquadNumbers");
        Assert.Equal(VerificationStatus.Applied, squadNumbersOutcome.Status);
        Assert.Contains("SquadNumbers", squadNumbersOutcome.Message);
        Assert.Contains("shirt_numbers", squadNumbersOutcome.Message);

        var progressed = before with { Phase = "PreMatchTeamTalk", IsDuringMatch = true, IsPaused = true };
        var progressedOutcome = MatchKickoffRules.FormatSubmitTeamOutcome(before, progressed, "SubmitTeam", "TeamTalk");
        Assert.Equal(VerificationStatus.Applied, progressedOutcome.Status);

        var stalledOutcome = MatchKickoffRules.FormatSubmitTeamOutcome(before, before, "SubmitTeam", "SubmitTeam");
        Assert.Equal(VerificationStatus.PendingInGame, stalledOutcome.Status);
        Assert.Contains("remained on PreMatchLineup", stalledOutcome.Message);
    }

    [Fact]
    public void ShirtNumberAvailabilityReportsOfferedRangeDisabledNumbersAndMultiDropdownFreeNumbers()
    {
        // Repro of Hertha BSC 2. Bundesliga: #1 disabled for outfielders (GK-only), #2..#49 all taken (48 taken, 0 free).
        var outfieldChoices = new List<ShirtNumberChoice>
        {
            ShirtNumberChoiceParser.Parse("-", false),
            ShirtNumberChoiceParser.Parse("1", disabled: true)
        };
        for (var n = 2; n <= 49; n++)
            outfieldChoices.Add(ShirtNumberChoiceParser.Parse($"{n}. Player{n}", disabled: true));

        var outfieldAvail = ShirtNumberAvailabilityBuilder.Build(outfieldChoices);
        Assert.Equal(1, outfieldAvail.MinOffered);
        Assert.Equal(49, outfieldAvail.MaxOffered);
        Assert.Equal(48, outfieldAvail.TakenBy.Count);
        Assert.Empty(outfieldAvail.FreeNumbers);
        Assert.Equal(new[] { 1 }, outfieldAvail.DisabledNumbers);

        var hint = outfieldAvail.FormatAvailabilityHint();
        Assert.Contains("range 1..49", hint);
        Assert.Contains("48 taken, 0 free", hint);
        Assert.Contains("[1]", hint);
        Assert.Contains("auto_assign", hint);

        // When a GK dropdown is also scanned, #1 is free for GKs so it moves from DisabledNumbers to FreeNumbers.
        var combined = new List<ShirtNumberChoice>(outfieldChoices)
        {
            ShirtNumberChoiceParser.Parse("1", disabled: false)
        };
        var combinedAvail = ShirtNumberAvailabilityBuilder.Build(combined);
        Assert.Equal(new[] { 1 }, combinedAvail.FreeNumbers);
        Assert.Empty(combinedAvail.DisabledNumbers);
    }
}
