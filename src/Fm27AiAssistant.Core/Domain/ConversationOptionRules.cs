using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class ConversationOptionRules
{
    public const string CashPanelNote = "Review the amount. Only confirm with explicit authority and this conversation key. Do not repeat the underlying reply.";

    public static bool IsCashAmount(string text) =>
        text.Length is > 1 and <= 32 && text.Any(char.IsDigit) &&
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^[\p{Sc}\d.,\s万亿千百萬億KkMmBb]+$") &&
        text.Any(c => char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.CurrencySymbol);

    public static ConversationOption CashConfirmation(string? amount, string prompt, bool enabled) =>
        new()
        {
            Index = 0,
            Text = $"确认当前金额 {amount ?? "（金额未读回）"} · {prompt}",
            IsEnabled = enabled && amount is not null && IsCashAmount(amount) && !string.IsNullOrWhiteSpace(prompt)
        };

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
        if (after.Note == CashPanelNote)
            return (VerificationStatus.PendingInGame, CashPanelNote);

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

        // Interviews can appear as PlayerChat. A visible question may mount after
        // the buttons or disappear while FM recycles a row. Neither is a new question.
        var possibleInterview = before.ConversationType == "PlayerChat" && before.CanEndTalk &&
            before.TranscriptTail.Count == 0 && after.TranscriptTail.Count == 0;
        if (before.HasVisiblePressQuestion || after.HasVisiblePressQuestion ||
            (before.ConversationType == "PressConference" || possibleInterview) &&
            after.ConversationType is "PlayerChat" or "PressConference" && before.Options.Count >= 2)
        {
            promptChanged = PressConferenceQuestion.Changed(before, after);
            transcriptChanged = false;
            optionsChanged = before.Options.Count > 0 && after.Options.Count > 0 &&
                !ConversationReplyGuard.ChoiceTexts(before).SequenceEqual(
                    ConversationReplyGuard.ChoiceTexts(after), StringComparer.Ordinal);
        }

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
