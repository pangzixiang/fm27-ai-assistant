using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V129PressConferenceTests
{
    [Theory]
    [InlineData(0, false, 0, false)]
    [InlineData(3, false, 0, true)]
    [InlineData(0, true, 0, true)]
    [InlineData(0, false, 1, true)]
    public void ConversationUiIsOnlyActiveWhenControlsOrTranscriptExist(
        int optionCount, bool canEndTalk, int transcriptCount, bool expected)
    {
        Assert.Equal(expected, GameFlowRules.IsConversationUiActive(optionCount, canEndTalk, transcriptCount));
    }

    [Theory]
    [InlineData("PressConference", false, true)]
    [InlineData("pressconference", false, true)]
    [InlineData("PressConference", true, false)]
    [InlineData("CanContinue", false, false)]
    [InlineData("NeedAction", false, false)]
    [InlineData("", false, false)]
    public void PendingPressConferenceBlockerAppliesOnlyBeforeConferenceUiOpens(
        string continueState, bool hasActiveConversation, bool expected)
    {
        // Regression for Hermes issue 536053d012: PressConference continueState on Portal/Inbox
        // without an open conference panel must produce PressConferencePending rather than deadlocking
        // as an active Conversation with 0 options.
        Assert.Equal(expected, GameFlowRules.IsPendingPressConferenceBlocker(continueState, hasActiveConversation));
    }
}
