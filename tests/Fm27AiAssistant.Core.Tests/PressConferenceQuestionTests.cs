using System.Text.Json;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;
using static Fm27AiAssistant.Core.Domain.PressConferenceQuestion;

namespace Fm27AiAssistant.Core.Tests;

public sealed class PressConferenceQuestionTests
{
    private const string Question = "训练表现足以让他首发吗？";
    private const string Followup = "公众希望你做出一个明确的回答。 训练表现足以让他首发吗？";

    private static ConversationSnapshot Chat(string kind = "PressConference") => new()
    {
        IsActive = true, CanEndTalk = true, ConversationType = kind, Title = kind, Speaker = "满意",
        Options = Enumerable.Range(0, 5).Select(i => new ConversationOption
            { Index = i, Text = $"回答 {i}", IsEnabled = true }).ToList()
    };

    private static ScreenItem Row(string name, string text, int? table = null, int? index = null) =>
        new("text", text, name, new(0, 0, 100, 20), null, null, table, index, null, null);

    private static ScreenSnapshot Screen(string question = Question, string progress = "媒体问题5 (共8条)") =>
        new("Messages", "screen", 1920, 1200,
        [
            Row("FinishedText", progress), Row("continue-text", "离开发布会"), Row("MainTabText", "新闻发布会"),
            Row("text", "记者甲"), Row("text", "体育日报"), Row("text", "肢体语言"), Row("text", "积极"),
            Row("text", question, 2, 0), Row("Name", "记者乙"), Row("Publication", "比赛周刊"), Row("text", "满意")
        ], 11, null, false);

    private static VerificationStatus Verify(ConversationSnapshot before, ConversationSnapshot after) =>
        ConversationOptionRules.EvaluateResponse("reply", before, after, null).Status;

    [Theory]
    [InlineData("PlayerChat", "Messages", Question)]
    [InlineData("PressConference", "PressConference", Followup)]
    public void VisibleQuestionSuppliesOnlyTheMissingPromptAndBindsItsKey(string kind, string page, string text)
    {
        var chat = Chat(kind);
        var frame = Screen(text) with { ActiveScreen = page };
        var actual = WithVisiblePrompt(chat, frame);
        Assert.Equal(text, actual.PromptText);
        Assert.Equal(chat.Speaker, actual.Speaker);
        Assert.Equal(kind, actual.ConversationType);
        Assert.Empty(actual.TranscriptTail);
        Assert.Same(chat.Options, actual.Options);
        Assert.NotEqual(chat.ConversationKey, actual.ConversationKey);
        Assert.Equal(actual.ConversationKey, WithVisiblePrompt(chat, frame).ConversationKey);
        var serialized = JsonSerializer.Serialize(actual);
        Assert.DoesNotContain("HasVisiblePressQuestion", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(actual.ConversationKey, JsonSerializer.Deserialize<ConversationSnapshot>(serialized)!.ConversationKey);
    }

    [Theory]
    [InlineData("您为何选择了自己的球队呢? 您似乎非常有自信可以兑现您的预言。", true)]
    [InlineData("你会让他首发吗？请明确回答！", true)]
    [InlineData("你会让他首发吗？记者正在...", false)]
    [InlineData("你会让他首发吗？请明确回", false)]
    [InlineData("您似乎非常有自信可以兑现您的预言。", false)]
    public void AQuestionCanIncludeAFollowingStatement(string text, bool complete)
    {
        var original = Chat();
        var result = WithVisiblePrompt(original, Screen(text, "媒体问题9 (共9条)"));
        Assert.Equal(complete ? text : "", result.PromptText);
        Assert.Equal(complete, original.ConversationKey != result.ConversationKey);
    }

    [Fact]
    public void SameFiveAnswersRequireTwoDifferentCompleteQuestions()
    {
        var chat = Chat();
        var original = WithVisiblePrompt(chat, Screen());
        var followup = WithVisiblePrompt(chat, Screen(Followup));
        Assert.Equal(VerificationStatus.Applied, Verify(original, followup));
        Assert.Equal(VerificationStatus.Unverified, Verify(original, original));
        Assert.Equal(VerificationStatus.Unverified, Verify(chat, original));
        Assert.Equal(VerificationStatus.Unverified, Verify(original, chat));
        var remounted = chat with { PromptText = Question, TranscriptTail = [Question] };
        Assert.Equal(VerificationStatus.Unverified, Verify(original, remounted));
        Assert.Equal(VerificationStatus.Unverified, Verify(remounted, original));
        var changedMood = WithVisiblePrompt(chat with { Speaker = "积极" }, Screen("训练表现  足以让他首发吗?", "媒体问题6(共8条)"));
        Assert.Equal(VerificationStatus.Unverified, Verify(original, changedMood));
        Assert.Equal(VerificationStatus.Unverified, Verify(original, original with { Options = [] }));
        Assert.Equal(VerificationStatus.Unverified, Verify(original, original with
            { Options = original.Options.Select(o => o with { IsEnabled = false }).ToList() }));
        var next = chat with { Options = [new() { Index = 0, IsEnabled = true, Text = "离开新闻发布会" }] };
        Assert.Equal(VerificationStatus.Applied, Verify(original, next));
        Assert.Equal(VerificationStatus.Applied, Verify(original, new ConversationSnapshot()));
    }

    [Fact]
    public void NeverOverwriteAnExistingPromptOrBorrowFromAnotherScreen()
    {
        var frame = Screen();
        foreach (var input in new[]
        {
            Chat() with { PromptText = "谈话原文" }, Chat() with { TranscriptTail = ["正在载入"] },
            Chat() with { Note = ConversationOptionRules.CashPanelNote }, Chat("TeamTalk"),
            Chat() with { IsActive = false }, Chat() with { CanEndTalk = false },
            Chat() with { Options = [new() { Index = 0, IsEnabled = true, Text = "离开新闻发布会" }] }
        })
            Assert.Same(input, WithVisiblePrompt(input, frame));
        var chat = Chat();
        foreach (var other in new[]
        {
            frame with { Scope = "dialog" }, frame with { ActiveScreen = "MatchDay" }, frame with { ScanTruncated = true },
            Screen("问题还没有显示完…"), Screen("？"), Screen(""), Screen(progress: "媒体问题9 (共8条)"),
            Screen(progress: "媒体问题x (共8条)")
        })
            Assert.Same(chat, WithVisiblePrompt(chat, other));
    }

    [Fact]
    public void IgnoreUnboundRowsDuplicateMarkersAndOtherJournalists()
    {
        var chat = Chat();
        var screen = Screen();
        foreach (var index in new[] { 0, 1, 2, 5, 6, 7 })
        {
            var missing = Screen();
            missing.Items.RemoveAt(index);
            Assert.Same(chat, WithVisiblePrompt(chat, missing));
        }
        foreach (var index in new[] { 0, 1, 2, 5, 7 })
        {
            var duplicate = Screen();
            duplicate.Items.Add(screen.Items[index]);
            Assert.Same(chat, WithVisiblePrompt(chat, duplicate));
        }
        foreach (var bad in new[]
        {
            Row("text", Question), Row("text", Question, 2, 1), Row("text", Question, 0, 0),
            Row("Name", Question, 2, 0), Row("text", Question, 2, 0) with { Role = "button" }
        })
        {
            var invalid = Screen();
            invalid.Items[7] = bad;
            Assert.Same(chat, WithVisiblePrompt(chat, invalid));
        }
    }
}
