using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class ImmediateTransferTests
{
    private const string Prompt = "你是否立刻将球员出售给蓝队?";
    private static ActiveDialogSnapshot Form(string fee = "€2900万", string description = Prompt) =>
        ImmediateTransferRules.Create("立即转会", description, fee, "确定", "取消");

    [Fact]
    public void ChangingFeeOrDestinationInvalidatesTheOriginalConfirmation()
    {
        var original = Form();
        Assert.Contains(Prompt, original.Body);
        Assert.Equal("€2900万", original.ImmediateTransferFee);
        Assert.Contains("€2900万", original.Body);
        Assert.True(original.IsOpen);
        Assert.True(ImmediateTransferRules.CanAnswer(original, original.DialogKey, original.Title, "button_label", "确定"));
        foreach (var changed in new[] { Form("€3000万"), Form(description: "你是否立刻将球员出售给红队?") })
        {
            Assert.NotEqual(original.DialogKey, changed.DialogKey);
            Assert.False(ImmediateTransferRules.CanAnswer(changed, original.DialogKey, original.Title, "button_label", "确定"));
        }
    }

    [Fact]
    public void GenericConfirmAndAmbiguousOrIncompleteTargetsAreNotAccepted()
    {
        var dialog = Form();
        Assert.False(ImmediateTransferRules.CanAnswer(dialog, null, dialog.Title, "button_label", "确定"));
        Assert.False(ImmediateTransferRules.CanAnswer(dialog, dialog.DialogKey, null, "button_label", "确定"));
        Assert.False(ImmediateTransferRules.CanAnswer(dialog, dialog.DialogKey, "转会", "button_label", "确定"));
        Assert.False(ImmediateTransferRules.CanAnswer(dialog, dialog.DialogKey, dialog.Title, "primary", null));
        Assert.False(ImmediateTransferRules.CanAnswer(dialog, dialog.DialogKey, dialog.Title, "button_label", "确"));
        var duplicate = dialog with { Buttons = ["确定", "确定", "取消"] };
        Assert.False(ImmediateTransferRules.CanAnswer(duplicate, duplicate.DialogKey, duplicate.Title, "button_label", "确定"));
        var other = new ActiveDialogSnapshot { IsOpen = true, Title = dialog.Title, Buttons = ["确定", "取消"], PrimaryLabel = "确定" };
        Assert.False(ImmediateTransferRules.CanAnswer(other, other.DialogKey, other.Title, "button_label", "确定"));
    }

    [Fact]
    public void ReopenedTermsRejectAnOldKeyEvenAtTheSameFee()
    {
        var first = Form() with { ImmediateTransferInstance = "first" };
        var next = first with { ImmediateTransferInstance = "second" };
        Assert.True(ImmediateTransferRules.HasReviewableTerms(first));
        Assert.NotEqual(first.DialogKey, next.DialogKey);
        Assert.False(ImmediateTransferRules.CanAnswer(next, first.DialogKey, next.Title, "button_label", "确定"));
        Assert.True(ImmediateTransferRules.CanAnswer(next, next.DialogKey, next.Title, "button_label", "确定"));
    }

    [Fact]
    public void MountingPanelBlocksContinueWithoutVerifyingTheOpening()
    {
        var pending = ImmediateTransferRules.Create("", "", "", "", "");
        Assert.True(pending.IsOpen);
        Assert.Empty(pending.Buttons);
        Assert.False(ImmediateTransferRules.HasReviewableTerms(pending));
        Assert.False(ImmediateTransferRules.HasReviewableTerms(new ActiveDialogSnapshot { IsOpen = true }));
    }

    [Theory]
    [InlineData("", Prompt)]
    [InlineData("€2900万", "")]
    public void IncompleteTermsAllowOnlyExplicitCancellation(string fee, string description)
    {
        var dialog = Form(fee, description);
        Assert.False(ImmediateTransferRules.HasReviewableTerms(dialog));
        Assert.False(ImmediateTransferRules.CanAnswer(dialog, dialog.DialogKey, dialog.Title, "button_label", "确定"));
        Assert.True(ImmediateTransferRules.CanAnswer(dialog, dialog.DialogKey, dialog.Title, "button_label", "取消"));
    }
}
