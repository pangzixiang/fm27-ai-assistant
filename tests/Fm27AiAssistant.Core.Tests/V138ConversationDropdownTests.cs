using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V138ConversationDropdownTests
{
    [Theory]
    [InlineData("GenericDropdown", true)]
    [InlineData("ClubPickerDropdown", true)]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("GestureDropdown", false)]
    [InlineData("press-gesture-select", false)]
    public void IsSpeakToActionDropdownName_ExcludesGestureDropdowns(string? name, bool expected)
    {
        Assert.Equal(expected, ConversationOptionRules.IsSpeakToActionDropdownName(name));
    }

    [Theory]
    [InlineData("选择一支球队", "荷尔斯泰因基尔", "选择一支球队: 荷尔斯泰因基尔")]
    [InlineData("  选择一支球队  ", "  VfL波鸿1848  ", "选择一支球队: VfL波鸿1848")]
    [InlineData("", "荷尔斯泰因基尔", "荷尔斯泰因基尔")]
    [InlineData(null, "荷尔斯泰因基尔", "荷尔斯泰因基尔")]
    [InlineData("选择一支球队", "   ", "")]
    public void FormatDropdownOptionLabel_FormatsCleanly(string? label, string? choice, string expected)
    {
        Assert.Equal(expected, ConversationOptionRules.FormatDropdownOptionLabel(label, choice));
    }

    [Fact]
    public void EvaluateResponse_EndTalk_UnverifiedWhenConversationStaysActiveWithoutDialog()
    {
        var active = new ConversationSnapshot { IsActive = true, PromptText = "谁会沉沦下去？" };
        var (status, message) = ConversationOptionRules.EvaluateResponse("end_talk", active, active, null);

        Assert.Equal(VerificationStatus.Unverified, status);
        Assert.Contains("kept the conversation active", message);
    }

    [Fact]
    public void EvaluateResponse_EndTalk_AppliedWhenConversationEnds()
    {
        var before = new ConversationSnapshot { IsActive = true, PromptText = "谁会沉沦下去？" };
        var after = new ConversationSnapshot { IsActive = false };
        var (status, message) = ConversationOptionRules.EvaluateResponse("end_talk", before, after, null);

        Assert.Equal(VerificationStatus.Applied, status);
        Assert.Contains("conversation ended", message);
    }

    [Fact]
    public void EvaluateResponse_EndTalk_AppliedWhenConfirmationDialogOpens()
    {
        var active = new ConversationSnapshot { IsActive = true, PromptText = "谁会沉沦下去？" };
        var dialog = new ActiveDialogSnapshot
        {
            IsOpen = true,
            Title = "离开发布会",
            Buttons = new List<string> { "取消", "确定" }
        };
        var (status, message) = ConversationOptionRules.EvaluateResponse("end_talk", active, active, dialog);

        Assert.Equal(VerificationStatus.Applied, status);
        Assert.Contains("respond_dialog", message);
        Assert.Contains("离开发布会", message);
    }

    [Fact]
    public void EvaluateResponse_Reply_AppliedWhenOptionsChangeEvenWithSamePromptAndCount()
    {
        var before = new ConversationSnapshot
        {
            IsActive = true,
            PromptText = "",
            Options = new List<ConversationOption>
            {
                new() { Index = 0, Text = "选择一支球队: 荷尔斯泰因基尔", IsEnabled = true }
            }
        };
        var after = new ConversationSnapshot
        {
            IsActive = true,
            PromptText = "",
            Options = new List<ConversationOption>
            {
                new() { Index = 0, Text = "我们只关注自己。", IsEnabled = true }
            }
        };
        var (status, message) = ConversationOptionRules.EvaluateResponse("reply", before, after, null);

        Assert.Equal(VerificationStatus.Applied, status);
        Assert.Contains("conversation continues", message);
    }

    [Fact]
    public void EvaluateResponse_Reply_UnverifiedWhenNothingChanges()
    {
        var snap = new ConversationSnapshot
        {
            IsActive = true,
            PromptText = "谁会沉沦下去？",
            Options = new List<ConversationOption>
            {
                new() { Index = 0, Text = "选择一支球队: 荷尔斯泰因基尔", IsEnabled = true }
            }
        };
        var (status, message) = ConversationOptionRules.EvaluateResponse("reply", snap, snap, null);

        Assert.Equal(VerificationStatus.Unverified, status);
        Assert.Contains("did not change", message);
    }

    [Fact]
    public void RespondConversationSchema_AllowsLargeDropdownOptionIndices()
    {
        var tool = AgentToolRegistry.Tools.Single(t => t.Name == "respond_conversation");
        Assert.Contains("\"maximum\":100", tool.ParametersJsonSchema);
    }
}
