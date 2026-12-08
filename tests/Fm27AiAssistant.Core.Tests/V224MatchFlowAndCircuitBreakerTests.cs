using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V224MatchFlowAndCircuitBreakerTests
{
    [Fact]
    public void DetectsNonActionableKickoffTransitionLabelsAndContinueStates()
    {
        Assert.True(MatchKickoffRules.IsTransitionContinueLabel("准备中"));
        Assert.True(MatchKickoffRules.IsTransitionContinueLabel("正在加载"));
        Assert.True(MatchKickoffRules.IsTransitionContinueLabel("Preparing"));
        Assert.True(MatchKickoffRules.IsTransitionContinueLabel("Loading..."));

        Assert.False(MatchKickoffRules.IsTransitionContinueLabel("开球"));
        Assert.False(MatchKickoffRules.IsTransitionContinueLabel("下半场"));
        Assert.False(MatchKickoffRules.IsTransitionContinueLabel("提交阵容"));
        Assert.False(MatchKickoffRules.IsTransitionContinueLabel("Kick Off"));

        Assert.True(MatchKickoffRules.IsKickoffTransitionContinueState("StepOntoThePitch"));
        Assert.True(MatchKickoffRules.IsKickoffTransitionContinueState("MatchLoading"));
        Assert.False(MatchKickoffRules.IsKickoffTransitionContinueState("SecondHalf"));
        Assert.False(MatchKickoffRules.IsKickoffTransitionContinueState("TeamTalk"));
    }

    [Fact]
    public void HasMatchFlowProgressedRequiresRealStateMovement()
    {
        var stuck = new MatchDayFlowSnapshot
        {
            IsDuringMatch = true,
            Phase = "FirstHalf",
            Readiness = "KickoffTransition",
            IsPaused = true,
            Minute = 1
        };

        Assert.False(MatchKickoffRules.HasMatchFlowProgressed(stuck, stuck with { }));
        Assert.True(MatchKickoffRules.HasMatchFlowProgressed(stuck, stuck with { Readiness = "Playing", IsPaused = false }));
        Assert.True(MatchKickoffRules.HasMatchFlowProgressed(stuck, stuck with { Minute = 2 }));
        Assert.True(MatchKickoffRules.HasMatchFlowProgressed(stuck, stuck with { Readiness = "ReadyPaused" }));
    }

    [Fact]
    public void FormatsActionableKickoffTransitionNote()
    {
        var note = MatchKickoffRules.FormatKickoffTransitionNote("StepOntoThePitch", "准备中");
        Assert.Contains("StepOntoThePitch", note);
        Assert.Contains("准备中", note);
        Assert.Contains("wait_for_state_change(until=\"match_ready\")", note);
    }

    [Fact]
    public void ClassifiesOnlyTransportFailuresAsMcpWireErrors()
    {
        Assert.True(McpErrorClassification.IsTransportOrHostFailure(new IOException("pipe broken")));
        Assert.True(McpErrorClassification.IsTransportOrHostFailure(new TimeoutException("timed out")));
        Assert.True(McpErrorClassification.IsTransportOrHostFailure(new OperationCanceledException()));
        Assert.True(McpErrorClassification.IsTransportOrHostFailure(new InvalidDataException("bad framing")));

        Assert.False(McpErrorClassification.IsTransportOrHostFailure(new ArgumentException("bad arg")));
        Assert.False(McpErrorClassification.IsTransportOrHostFailure(new InvalidOperationException("HalfTime lineupSource=none")));

        Assert.False(McpErrorClassification.ShouldSetProposalWireIsError(VerificationStatus.Failed));
        Assert.False(McpErrorClassification.ShouldSetProposalWireIsError(VerificationStatus.Rejected));
        Assert.False(McpErrorClassification.ShouldSetProposalWireIsError(VerificationStatus.PartialStopped));
        Assert.False(McpErrorClassification.ShouldSetProposalWireIsError(VerificationStatus.Applied));
    }

    [Fact]
    public void HalfTimeMissingLineupMessageDirectsCallerToProceedStageInsteadOfClosePanel()
    {
        var match = new MatchSnapshot
        {
            IsDuringMatch = true,
            Period = "HalfTime",
            ActiveMatchScreen = "MatchDay",
            LineupSource = "none",
            HasLiveLineupReadback = false
        };
        var flow = new MatchDayFlowSnapshot
        {
            IsDuringMatch = true,
            Phase = "HalfTime",
            IsPanelOpen = false,
            PanelCloseAvailable = false
        };

        var msg = ActionExecutionEngine.DescribeMissingLineupReadback(match, flow);
        Assert.Contains("中场更衣室", msg);
        Assert.Contains("proceed_stage", msg);
        Assert.DoesNotContain("close_panel", msg);

        // When tactics overlay IS open, still direct to close_panel
        var withPanel = flow with { IsPanelOpen = true, PanelKind = "InMatchTactics", PanelCloseAvailable = true };
        var panelMsg = ActionExecutionEngine.DescribeMissingLineupReadback(match, withPanel);
        Assert.Contains("close_panel", panelMsg);

        // When dialog IS open, still direct to respond_dialog
        var withDialog = flow with { ActiveDialog = new ActiveDialogSnapshot { IsOpen = true, Title = "确认" } };
        var dialogMsg = ActionExecutionEngine.DescribeMissingLineupReadback(match, withDialog);
        Assert.Contains("respond_dialog", dialogMsg);
    }

    [Fact]
    public void MatchPrepNonConversationStatesExcludeTeamTalkAndPressConference()
    {
        Assert.True(MatchKickoffRules.IsMatchPrepNonConversationState("Tactics"));
        Assert.True(MatchKickoffRules.IsMatchPrepNonConversationState("SubmitTeam"));
        Assert.True(MatchKickoffRules.IsMatchPrepNonConversationState("StepOntoThePitch"));
        Assert.False(MatchKickoffRules.IsMatchPrepNonConversationState("TeamTalk"));
        Assert.False(MatchKickoffRules.IsMatchPrepNonConversationState("PressConference"));
        Assert.False(MatchKickoffRules.IsMatchPrepNonConversationState("Messages"));
    }
}
