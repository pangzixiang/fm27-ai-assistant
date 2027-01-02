using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public class ConversationReplyGuardTests
{
    private readonly ConversationReplyGuard _guard = new();
    private int _clicks;
    private const string Day = "2036-04-11";

    private static ConversationSnapshot Question(string prompt = "", string mood = "受到鼓舞") => new()
    {
        IsActive = true, ConversationType = "PressConference", Title = "PressConference",
        Speaker = mood, PromptText = prompt, CanEndTalk = true,
        Options = Enumerable.Range(0, 5).Select(i => new ConversationOption { Index = i, Text = $"Answer {i}" }).ToList()
    };

    private ConversationReplyGuard.Attempt? Send(ConversationSnapshot question, int option = 1, string day = Day, string branch = "career")
    {
        var submitted = _guard.TrySubmit(branch, day, question, option, () => { _clicks++; return true; }, out var attempt);
        Assert.Equal(submitted, attempt != null);
        return attempt;
    }

    [Fact]
    public void UnverifiedReplyCannotBeClickedAgainEvenWithChangedSelectionOrMood()
    {
        var q = Question();
        Assert.NotNull(Send(q));
        Assert.Null(Send(Question()));
        Assert.Null(Send(Question(), 3));
        Assert.Null(Send(Question(), -1));
        Assert.Null(Send(Question(mood: "积极")));
        Assert.Null(Send(Question("Question just loaded?")));
        Assert.Equal(1, _clicks);
    }

    [Fact]
    public void NewQuestionOrDifferentOptionsCanUseTheSameIndex()
    {
        var a = Send(Question("First?"));
        Assert.Null(Send(Question("First ？")));
        var b = Send(Question("Second?"));
        Assert.NotNull(b);
        _guard.Confirm(a!);
        Assert.Null(Send(Question("Second?")));
        var changed = Question("Second?");
        changed.Options[0] = new() { Index = 0, Text = "New answer" };
        Assert.NotNull(Send(changed));
        Assert.Equal(3, _clicks);
    }

    [Fact]
    public void ConfirmedRepliesDoNotBlockLaterQuestionsOrOtherSaves()
    {
        _guard.Confirm(Send(Question())!);
        Assert.NotNull(Send(Question()));
        Assert.NotNull(Send(Question(), day: "2036-04-12"));
        Assert.NotNull(Send(Question(), day: "2036-04-12", branch: "test"));
    }

    [Fact]
    public void ADefiniteFailureRestoresTheUnresolvedAnswerButLostResponseKeepsTheNewOne()
    {
        Assert.NotNull(Send(Question("First?")));
        Assert.False(_guard.TrySubmit("career", Day, Question("Second?"), 0, () => false, out _));
        Assert.Null(Send(Question("First?")));
        Assert.Throws<OperationCanceledException>(() =>
            _guard.TrySubmit("career", Day, Question("Second?"), 0, () => throw new OperationCanceledException(), out _));
        Assert.Null(Send(Question("Second?")));
    }
}
