using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class ConversationOptionRules
{
    public static bool IsSpeakToActionDropdownName(string? elementName) =>
        string.IsNullOrWhiteSpace(elementName) ||
        !elementName.Contains("Gesture", StringComparison.OrdinalIgnoreCase);

    public static string FormatDropdownOptionLabel(string? dropdownLabel, string? choiceText)
    {
        var label = (dropdownLabel ?? string.Empty).Trim();
        var choice = (choiceText ?? string.Empty).Trim();
        if (choice.Length == 0)
            return string.Empty;
        return label.Length == 0 ? choice : $"{label}: {choice}";
    }

    public static string BuildOptionsSignature(IEnumerable<ConversationOption>? options)
    {
        if (options is null)
            return string.Empty;
        return string.Join("|", options.Select(o => $"{o.Index}:{(o.IsEnabled ? '1' : '0')}:{o.Text}"));
    }

    public static (VerificationStatus Status, string Message) EvaluateResponse(
        string action,
        ConversationSnapshot before,
        ConversationSnapshot after,
        ActiveDialogSnapshot? afterDialog)
    {
        var normalizedAction = (action ?? string.Empty).Trim().ToLowerInvariant();
        if (afterDialog is { IsOpen: true } dialog)
        {
            var buttons = dialog.Buttons.Count > 0 ? $" (buttons: {string.Join(", ", dialog.Buttons)})" : string.Empty;
            return (
                VerificationStatus.Applied,
                $"Submitted '{normalizedAction}'; FM27 opened dialog '{dialog.Title}'{buttons}. Call respond_dialog to continue."
            );
        }

        if (!after.IsActive)
            return (VerificationStatus.Applied, $"Submitted '{normalizedAction}'; conversation ended.");

        if (normalizedAction == "end_talk")
        {
            return (
                VerificationStatus.Unverified,
                "Submitted 'end_talk' but FM27 kept the conversation active."
            );
        }

        var promptChanged = !string.Equals(before.PromptText, after.PromptText, StringComparison.Ordinal);
        var optionsChanged = !string.Equals(
            BuildOptionsSignature(before.Options),
            BuildOptionsSignature(after.Options),
            StringComparison.Ordinal);
        var transcriptChanged = before.TranscriptTail.Count != after.TranscriptTail.Count ||
                                !before.TranscriptTail.SequenceEqual(after.TranscriptTail, StringComparer.Ordinal);

        if (promptChanged || optionsChanged || transcriptChanged)
        {
            return (
                VerificationStatus.Applied,
                $"Submitted '{normalizedAction}'; conversation continues ({after.Options.Count} options)."
            );
        }

        return (
            VerificationStatus.Unverified,
            $"Submitted '{normalizedAction}' but FM27 did not change the conversation state ({after.Options.Count} options)."
        );
    }
}
