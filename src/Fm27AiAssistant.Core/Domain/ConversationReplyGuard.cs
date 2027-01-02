using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Remember the last unresolved native click, independently of MCP connections and request IDs.</summary>
public sealed class ConversationReplyGuard
{
    public sealed record Attempt(string Branch, string Day, string Key, string Speaker, string Prompt, string Choices, int Option);

    private Attempt? _pending;

    // The caller checks the active game and question on the game thread immediately before this call.
    public bool TrySubmit(string branch, string day, ConversationSnapshot question, int option, Func<bool> click,
        out Attempt? attempt)
    {
        var current = new Attempt(branch, day, question.ConversationKey, question.Speaker,
            PressConferenceQuestion.Normalize(question.PromptText),
            ConversationOptionRules.BuildOptionsSignature(question.Options), option);
        var previous = Volatile.Read(ref _pending);
        attempt = null;
        if (previous != null && previous.Branch == branch && previous.Day == day &&
            (previous.Key == current.Key ||
             previous.Choices == current.Choices && (previous.Speaker == current.Speaker || previous.Option == option) &&
             (previous.Prompt == current.Prompt || string.IsNullOrWhiteSpace(previous.Prompt) || string.IsNullOrWhiteSpace(current.Prompt))))
            return false;

        // Publish before clicking. A lost response or cancellation must not enable another click.
        attempt = current;
        Volatile.Write(ref _pending, current);
        if (click()) return true;
        Interlocked.CompareExchange(ref _pending, previous, current);
        return false;
    }

    public void Confirm(Attempt attempt) => Interlocked.CompareExchange(ref _pending, null, attempt);
}
