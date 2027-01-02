using System.Text;
using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class PressConferenceQuestion
{
    public const string PreMatchInterviewTitle = "球员通道采访";
    public const string PostMatchInterviewTitle = "赛后球员通道采访";

    // During the native TunnelInterview phase the team talk can still be mounted.
    // The actual pre-match interview appears after proceeding to StepOntoThePitch.
    public static string? InterviewPanelTitle(string continueState, bool canEndTalk) => (continueState, canEndTalk) switch
    {
        ("StepOntoThePitch", false) => PreMatchInterviewTitle,
        ("CanContinue" or "NeedAction" or "Messages", true) => PostMatchInterviewTitle,
        _ => null
    };

    // Press conferences opened through Messages can still be reported as PlayerChat.
    // BindingAccess may return the mood of a different journalist; the current speaker's
    // question is the first table row directly following the visible body-language label.
    public static ConversationSnapshot WithVisiblePrompt(ConversationSnapshot conversation, ScreenSnapshot screen)
    {
        if (!conversation.IsActive || conversation.ConversationType is not ("PressConference" or "PlayerChat") ||
            conversation.Options.Count < 2 || !conversation.Options.Any(o => o.IsEnabled) ||
            !string.IsNullOrWhiteSpace(conversation.PromptText) || conversation.TranscriptTail.Count != 0 ||
            conversation.Note is not null || screen.Scope != "screen" || screen.ScanTruncated)
            return conversation;

        var rows = screen.Items;
        if (rows.Any(r => r.Role != "text" || string.IsNullOrWhiteSpace(r.Text))) return conversation;
        string? Unique(string name)
        {
            var matches = rows.Where(r => r.Name == name).ToArray();
            return matches.Length == 1 ? matches[0].Text : null;
        }

        // A tunnel interview has a titled panel instead of the formal
        // conference's progress and exit controls. Bind it to the actual answer rows.
        if (rows.Any(r => r.Name == "PanelTitleText" && r.Text is PreMatchInterviewTitle or PostMatchInterviewTitle))
        {
            var title = rows.FindIndex(r => r.Name == "PanelTitleText");
            var preMatch = screen.ActiveScreen == "MatchDay";
            if (conversation.ConversationType != "PlayerChat" || conversation.CanEndTalk == preMatch ||
                !preMatch && screen.ActiveScreen is not ("Portal" or "Messages" or "NeedAction") ||
                screen.NextOffset is not null || Unique("PanelTitleText") != (preMatch ? PreMatchInterviewTitle : PostMatchInterviewTitle) ||
                title < 1 || rows[title - 1] is not { Name: "text", TableId: null, RowIndex: null } ||
                rows[title - 1].Text != (preMatch ? "前往场边" : "比赛反应") ||
                rows.Any(r => r.Name is "MainTabText" or "FinishedText" or "continue-text") ||
                conversation.Options.Any(o => rows.Count(r => r is { Name: "text", TableId: > 0, RowIndex: >= 0 } &&
                    r.Text == o.Text) != 1))
                return conversation;
        }
        else
        {
            if (!conversation.CanEndTalk || screen.ActiveScreen is not ("Messages" or "PressConference") ||
                Unique("MainTabText") != "新闻发布会" || Unique("continue-text") != "离开发布会") return conversation;
            var progress = Regex.Match(Unique("FinishedText") ?? "",
                @"\A媒体问题([1-9][0-9]?) ?\(共([1-9][0-9]?)条\)\z", RegexOptions.CultureInvariant);
            if (!progress.Success || int.Parse(progress.Groups[1].Value) > int.Parse(progress.Groups[2].Value)) return conversation;
        }

        var label = rows.FindIndex(row => row.Text == "肢体语言");
        if (label < 0 || label + 2 >= rows.Count || label != rows.FindLastIndex(row => row.Text == "肢体语言") ||
            rows[label] is not { Name: "text", TableId: null, RowIndex: null } ||
            rows[label + 1] is not { Name: "text", TableId: null, RowIndex: null } ||
            rows[label + 2] is not { Name: "text", TableId: > 0, RowIndex: 0, Text: { } text } prompt ||
            rows.Count(r => r.TableId == prompt.TableId && r.RowIndex == 0) != 1)
            return conversation;

        var question = text.Trim();
        // A journalist may add a statement after asking the question. Preserve the whole row.
        if (question.Length < 3 || !question.Any(char.IsLetterOrDigit) ||
            !(question.Contains('？') || question.Contains('?')) ||
            question[^1] is not ('？' or '?' or '。' or '.' or '！' or '!') ||
            question.EndsWith("..", StringComparison.Ordinal) ||
            conversation.Options.Any(o => o.Text.Trim() == question))
            return conversation;
        return conversation with { PromptText = question, HasVisiblePressQuestion = true };
    }

    internal static string Normalize(string text) =>
        string.Concat(text.Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c)));

    internal static bool Changed(ConversationSnapshot before, ConversationSnapshot after) =>
        before.HasVisiblePressQuestion == after.HasVisiblePressQuestion &&
        !string.IsNullOrWhiteSpace(before.PromptText) && !string.IsNullOrWhiteSpace(after.PromptText) &&
        Normalize(before.PromptText) != Normalize(after.PromptText);
}
