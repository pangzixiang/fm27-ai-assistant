using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V229GhostMustRespondBlockerTests
{
    [Theory]
    [InlineData("CanContinue", "1", 0)]
    [InlineData("Messages", "1", 0)]
    [InlineData("NextUnreadMessage", "1", 0)]
    [InlineData("Portal", "1", 0)]
    [InlineData("CanContinue", "14", 0)]
    [InlineData("Messages", "14", 0)]
    [InlineData("CanContinue", "3", 0)]
    [InlineData("CanContinue", "8", 0)]
    public void StaleGroupingOutsideNeedActionWithZeroMustRespondDoesNotBlockContinue(
        string continueState, string staleGrouping, int mustRespondCount)
    {
        // Exact repro of issue f88de386b4: FM27 transitions continue.State to CanContinue / Messages /
        // NextUnreadMessage with mustRespondCount=0 while ContinueButtonMustRespondGrouping retains "1".
        Assert.False(GameFlowRules.IsInboxMessageBlocker(continueState, staleGrouping, mustRespondCount));
        Assert.False(GameFlowRules.NeedsNativeResponsePrompt(continueState, staleGrouping, mustRespondCount));
        Assert.False(GameFlowRules.IsTransferOfferBlocker(continueState, staleGrouping));
        Assert.False(GameFlowRules.IsTransferConfirmationBlocker(continueState, staleGrouping, mustRespondCount));
        Assert.False(GameFlowRules.IsSetPieceGroupingActive(continueState, staleGrouping));
    }

    [Theory]
    [InlineData("CanContinue", "1", 1)]
    [InlineData("Messages", "0", 1)]
    [InlineData("NextUnreadMessage", "1", 2)]
    [InlineData("NeedAction", "1", 1)]
    [InlineData("NeedAction", "14", 0)]
    [InlineData("NeedAction", null, 0)]
    public void RealMustRespondItemsOrActiveNeedActionGroupingsStillBlockContinue(
        string continueState, string? grouping, int mustRespondCount)
    {
        Assert.True(GameFlowRules.IsInboxMessageBlocker(continueState, grouping, mustRespondCount));
    }

    [Fact]
    public void TransferOfferAndSetPieceGroupingsRequireNeedActionState()
    {
        Assert.True(GameFlowRules.IsTransferOfferBlocker("NeedAction", "3"));
        Assert.False(GameFlowRules.IsInboxMessageBlocker("NeedAction", "3", 0));
        Assert.False(GameFlowRules.IsInboxMessageBlocker("NeedAction", "3", 1));
        Assert.False(GameFlowRules.IsTransferOfferBlocker("CanContinue", "3"));
        Assert.False(GameFlowRules.IsTransferOfferBlocker("Messages", "3"));

        Assert.True(GameFlowRules.IsSetPieceGroupingActive("NeedAction", "14"));
        Assert.False(GameFlowRules.IsSetPieceGroupingActive("CanContinue", "14"));
        Assert.False(GameFlowRules.IsSetPieceGroupingActive("Messages", "14"));
    }

    [Fact]
    public void NeedActionSpecialGroupingsPreserveExistingSemantics()
    {
        Assert.False(GameFlowRules.IsInboxMessageBlocker("NeedAction", "0", 0));
        Assert.True(GameFlowRules.NeedsNativeResponsePrompt("NeedAction", "1", 0));
        Assert.False(GameFlowRules.IsInboxMessageBlocker("NeedAction", "1", 0));
        Assert.True(GameFlowRules.IsTransferConfirmationBlocker("NeedAction", "8", 0));
        Assert.False(GameFlowRules.IsInboxMessageBlocker("NeedAction", "8", 0));
    }
}
