using Fm27AiAssistant.Core.Domain;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.40 (Hermes BLOCKER bac4029648): the 3D match highlights/replay viewer
/// ("观看精彩片段") opened from an inbox match-report item must be detected as stage/phase/blocker
/// <c>MatchReplay</c> and must only be exited through the native "离开比赛" (MatchExitEventContext) button.
/// </summary>
public sealed class V140MatchReplayExitTests
{
    [Theory]
    [InlineData("MatchExitEventContext", true)]
    [InlineData("MatchExitEventContext,MatchTogglePlayPauseEventContext", true)]
    [InlineData("MatchExit", true)]
    [InlineData("matchexit", true)]
    [InlineData("matchexiteventcontext", true)]
    [InlineData("MATCHEXIT", true)]
    [InlineData("button-primary-label(MatchExitEventContext)", true)]
    [InlineData("MatchTogglePlayPauseEventContext", false)]
    [InlineData("MatchSkipReplayEventContext", false)]
    [InlineData("ContinueGameEvent", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void IsMatchExitButtonEvent_DetectsLeaveMatchButton(string? description, bool expected) =>
        Assert.Equal(expected, MatchReplayRules.IsMatchExitButtonEvent(description));

    [Theory]
    [InlineData(false, true, true)]   // replay viewer: not live, leave-match button visible
    [InlineData(true, true, false)]   // live match with the leave button is not a replay viewer
    [InlineData(false, false, false)] // ordinary Inbox / daily state
    [InlineData(true, false, false)]
    public void IsMatchReplayViewer_RequiresNotLiveAndExitButton(bool isDuringMatch, bool hasMatchExitButton, bool expected) =>
        Assert.Equal(expected, MatchReplayRules.IsMatchReplayViewer(isDuringMatch, hasMatchExitButton));

    [Theory]
    [InlineData("MatchReplay", false, true)]
    [InlineData("FullTime", false, true)]
    [InlineData("PostMatchTalk", false, true)]
    [InlineData("matchreplay", false, true)]
    [InlineData("fulltime", false, true)]
    [InlineData("postmatchtalk", false, true)]
    [InlineData("NotMatchDay", false, false)]
    [InlineData("FirstHalf", false, false)]
    [InlineData("PreMatchLineup", false, false)]
    [InlineData("", false, false)]
    [InlineData(null, false, false)]
    [InlineData("NotMatchDay", true, true)]   // visible leave-match button always wins
    [InlineData("FirstHalf", true, true)]
    public void CanTriggerLeaveMatch_CoversReplayAndPostMatchPhases(string? phase, bool hasMatchExitButton, bool expected) =>
        Assert.Equal(expected, MatchReplayRules.CanTriggerLeaveMatch(phase, hasMatchExitButton));

    [Fact]
    public void VerifyLeaveMatchOutcome_ReplayExited_IsVerified()
    {
        var (verified, message) = MatchReplayRules.VerifyLeaveMatchOutcome(true, false, "MatchReplay", "NotMatchDay");
        Assert.True(verified);
        Assert.Equal("Exited match highlights/replay viewer (MatchReplay -> NotMatchDay).", message);
    }

    [Fact]
    public void VerifyLeaveMatchOutcome_ReplayStillOpen_IsNotVerified()
    {
        var (verified, message) = MatchReplayRules.VerifyLeaveMatchOutcome(true, true, "MatchReplay", "MatchReplay");
        Assert.False(verified);
        Assert.Equal("Triggered 'leave_match', but the match highlights/replay viewer is still open.", message);
    }

    [Theory]
    [InlineData("FullTime", "NotMatchDay", true)]
    [InlineData("PostMatchTalk", "NotMatchDay", true)]
    [InlineData("FullTime", "FullTime", true)]        // non-replay phases are verified even when unchanged
    [InlineData("NotMatchDay", "MatchReplay", true)]  // phase changed
    public void VerifyLeaveMatchOutcome_NonReplayVerified(string before, string after, bool expected)
    {
        var (verified, _) = MatchReplayRules.VerifyLeaveMatchOutcome(false, false, before, after);
        Assert.Equal(expected, verified);
    }

    [Theory]
    [InlineData("NotMatchDay", "NotMatchDay")]
    [InlineData("notmatchday", "NotMatchDay")]
    public void VerifyLeaveMatchOutcome_NonReplayNoChange_IsNotVerified(string before, string after)
    {
        var (verified, message) = MatchReplayRules.VerifyLeaveMatchOutcome(false, false, before, after);
        Assert.False(verified);
        Assert.Contains("did not change", message);
    }

    [Fact]
    public void VerifyLeaveMatchOutcome_NonReplayMessage_ContainsBothPhases()
    {
        var (_, message) = MatchReplayRules.VerifyLeaveMatchOutcome(false, false, "FullTime", "NotMatchDay");
        Assert.Contains("FullTime", message);
        Assert.Contains("NotMatchDay", message);
    }

    [Fact]
    public void VerifyLeaveMatchOutcome_ReplayVerifiedMessage_UsesActualPhases()
    {
        var (verified, message) = MatchReplayRules.VerifyLeaveMatchOutcome(true, false, "MatchReplay", "MatchLoading");
        Assert.True(verified);
        Assert.Equal("Exited match highlights/replay viewer (MatchReplay -> MatchLoading).", message);
    }

    [Fact]
    public void ReplayViewerState_MatchesReportedHermesSnapshot()
    {
        // Hermes bac4029648: IsDuringMatch=false, visible button-primary-label[离开比赛](MatchExitEventContext).
        const string exitButton = "button-primary-label(MatchExitEventContext)";
        const string playPause = "playpause(MatchTogglePlayPauseEventContext)";

        Assert.True(MatchReplayRules.IsMatchExitButtonEvent(exitButton));
        Assert.False(MatchReplayRules.IsMatchExitButtonEvent(playPause));
        Assert.True(MatchReplayRules.IsMatchReplayViewer(false, MatchReplayRules.IsMatchExitButtonEvent(exitButton)));
        Assert.True(MatchReplayRules.CanTriggerLeaveMatch("MatchReplay", true));
    }
}
