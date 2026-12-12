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
        Assert.False(MatchKickoffRules.IsTransitionContinueLabel("前往场边"));
        Assert.False(MatchKickoffRules.IsTransitionContinueLabel("和球队讲话"));
        Assert.False(MatchKickoffRules.IsTransitionContinueLabel("下半场"));
        Assert.False(MatchKickoffRules.IsTransitionContinueLabel("提交阵容"));
        Assert.False(MatchKickoffRules.IsTransitionContinueLabel("Kick Off"));

        // StepOntoThePitch ("前往场边") and TeamTalk ("和球队讲话") are actionable user screens, NOT passive loading.
        Assert.False(MatchKickoffRules.IsKickoffTransitionContinueState("StepOntoThePitch"));
        Assert.True(MatchKickoffRules.IsActionablePreMatchContinueState("StepOntoThePitch"));
        Assert.True(MatchKickoffRules.IsActionablePreMatchContinueState("TeamTalk"));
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
        Assert.True(MatchKickoffRules.IsPreMatchLineupContinueState("Tactics"));
        Assert.False(MatchKickoffRules.IsPreMatchLineupContinueState("TeamTalk"));
        Assert.False(MatchKickoffRules.IsPreMatchLineupContinueState("StepOntoThePitch"));
        Assert.False(MatchKickoffRules.IsMatchPrepNonConversationState("TeamTalk"));
        Assert.False(MatchKickoffRules.IsMatchPrepNonConversationState("PressConference"));
        Assert.False(MatchKickoffRules.IsMatchPrepNonConversationState("Messages"));

        // Quick Pick dropdown options must never synthesize a ghost PlayerChat conversation.
        Assert.True(MatchKickoffRules.IsNonConversationDropdownOption(" 清除 "));
        Assert.True(MatchKickoffRules.IsNonConversationDropdownOption("Clear"));
        Assert.False(MatchKickoffRules.IsNonConversationDropdownOption("我会清除误会"));
        Assert.True(MatchKickoffRules.IsNonConversationDropdownOption("快速挑选"));
        Assert.True(MatchKickoffRules.IsNonConversationDropdownOption("挑选轮换阵容"));
        Assert.True(MatchKickoffRules.IsNonConversationDropdownOption("管理球队阵容"));
        Assert.True(MatchKickoffRules.IsNonConversationDropdownOption("Quick Pick"));
        Assert.False(MatchKickoffRules.IsNonConversationDropdownOption("我希望大家全情投入"));
    }

    [Fact]
    public void ContinueStateTransitionCountsAsRealMatchFlowProgress()
    {
        var same = new MatchDayFlowSnapshot
        {
            IsDuringMatch = true,
            Phase = "KickOffReady",
            Readiness = "ActionRequired",
            IsPaused = true,
            Minute = 1
        };
        Assert.False(MatchKickoffRules.HasMatchFlowProgressed(same, same, "TeamTalk", "TeamTalk"));
        Assert.True(MatchKickoffRules.HasMatchFlowProgressed(same, same, "TeamTalk", "StepOntoThePitch"));
    }

    [Fact]
    public void MidMatchPauseWithMatchLoadingContinueStateIsActionRequiredNotKickoffTransition()
    {
        // Regression test for issue ea532e179c: FM27 keeps continue.State="MatchLoading" during FirstHalf/SecondHalf.
        // At 10' minute-checkpoint pause with playpause button visible, readiness MUST be ActionRequired so resume works!
        var midMatchPaused = MatchKickoffRules.ClassifyMatchReadiness(
            isDialogOpen: false,
            isMatchDay: true,
            isProcessing: false,
            isDuringMatch: true,
            period: "FirstHalf",
            isPaused: true,
            hasActiveMatchUi: true,
            isKickoffPauseHeld: false,
            isKickoffPausePending: false,
            continueState: "MatchLoading",
            continueButtonIsTransition: false,
            hasActionableContinueButton: false,
            hasPlayPauseButton: true);
        Assert.Equal("ActionRequired", midMatchPaused);

        // Pre-match "准备中" button is still KickoffTransition.
        var preparing = MatchKickoffRules.ClassifyMatchReadiness(
            isDialogOpen: false,
            isMatchDay: true,
            isProcessing: false,
            isDuringMatch: true,
            period: "KickOff",
            isPaused: true,
            hasActiveMatchUi: true,
            isKickoffPauseHeld: false,
            isKickoffPausePending: false,
            continueState: "Match",
            continueButtonIsTransition: true,
            hasActionableContinueButton: false,
            hasPlayPauseButton: false);
        Assert.Equal("KickoffTransition", preparing);

        // Pre-match "前往场边" (StepOntoThePitch) is ActionRequired.
        var stepOntoPitch = MatchKickoffRules.ClassifyMatchReadiness(
            isDialogOpen: false,
            isMatchDay: true,
            isProcessing: false,
            isDuringMatch: true,
            period: "KickOff",
            isPaused: true,
            hasActiveMatchUi: true,
            isKickoffPauseHeld: false,
            isKickoffPausePending: false,
            continueState: "StepOntoThePitch",
            continueButtonIsTransition: false,
            hasActionableContinueButton: true,
            hasPlayPauseButton: false);
        Assert.Equal("ActionRequired", stepOntoPitch);
    }

    [Fact]
    public void WatchHighlightsDropdownIsFilteredAsNonConversationOption()
    {
        Assert.True(MatchKickoffRules.IsNonConversationDropdownOption("观看精彩片段"));
        Assert.True(MatchKickoffRules.IsNonConversationDropdownOption("观看精彩片段: 进球"));
        Assert.True(MatchKickoffRules.IsNonConversationDropdownOption("Watch Highlights: Key"));
        Assert.False(MatchKickoffRules.IsNonConversationDropdownOption("选择一支球队"));
        Assert.False(MatchKickoffRules.IsNonConversationDropdownOption("拜仁慕尼黑"));
    }
}
