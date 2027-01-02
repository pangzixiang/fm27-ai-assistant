using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Retain unresolved native clicks across MCP connections and request IDs.</summary>
public sealed class ConversationReplyGuard
{
    public sealed record Attempt(string Branch, string Day, string Key, string Prompt, bool VisiblePrompt,
        string[] Choices, int Option);

    // Native submission and later verification run on different threads. An unrelated
    // confirmed answer must not erase a pending click, even after switching saves.
    private readonly List<Attempt> _pending = new();

    internal static string[] ChoiceTexts(ConversationSnapshot question) =>
        question.Options.Select(o => PressConferenceQuestion.Normalize(o.Text))
            .OrderBy(text => text, StringComparer.Ordinal).ToArray();

    private static bool Conflicts(Attempt prior, Attempt next)
    {
        if (prior.Branch != next.Branch || prior.Day != next.Day) return false;
        if (prior.Key == next.Key || next.Choices.Length == 0) return true;

        // Speaker can be just a mood. Reordering, changing the selected answer or
        // remounting controls cannot establish that a journalist asked another question.
        var differentQuestion = prior.VisiblePrompt == next.VisiblePrompt &&
            prior.Prompt.Length != 0 && next.Prompt.Length != 0 && prior.Prompt != next.Prompt;
        return !differentQuestion && prior.Choices.SequenceEqual(next.Choices, StringComparer.Ordinal);
    }

    // The caller checks the active game and question on the game thread immediately before this call.
    public bool TrySubmit(string branch, string day, ConversationSnapshot question, int option, Func<bool> click,
        out Attempt? attempt)
    {
        var current = new Attempt(branch, day, question.ConversationKey,
            PressConferenceQuestion.Normalize(question.PromptText), question.HasVisiblePressQuestion,
            ChoiceTexts(question), option);
        attempt = null;
        lock (_pending)
        {
            if (_pending.Any(previous => Conflicts(previous, current))) return false;
            attempt = current;
            _pending.Add(current);
        }

        // Publish before clicking. A lost response or cancellation must not enable another click.
        if (click()) return true;
        Confirm(current);
        return false;
    }

    public void Confirm(Attempt attempt)
    {
        lock (_pending)
            _pending.RemoveAll(pending => ReferenceEquals(pending, attempt));
    }
}
