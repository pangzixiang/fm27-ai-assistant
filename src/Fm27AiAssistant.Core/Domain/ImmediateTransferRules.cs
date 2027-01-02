using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class ImmediateTransferRules
{
    // Include the displayed fee in Body. Both DialogKey and DialogIdentity cover Body.
    public static ActiveDialogSnapshot Create(string title, string description, string fee, string confirm, string cancel)
    {
        var amount = ConversationOptionRules.IsCashAmount(fee) ? fee : string.Empty;
        var canCancel = !string.IsNullOrWhiteSpace(cancel) && !cancel.Equals(confirm, StringComparison.OrdinalIgnoreCase);
        var ready = canCancel && !string.IsNullOrWhiteSpace(confirm) && amount.Length > 0 &&
                    !string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(description);
        return new ActiveDialogSnapshot
        {
            IsOpen = true,
            Title = string.IsNullOrWhiteSpace(title) ? "Immediate transfer" : title,
            Body = $"{description}\n{amount}".Trim(),
            ImmediateTransferFee = amount,
            PrimaryLabel = ready ? confirm : null,
            SecondaryLabel = canCancel ? cancel : null,
            CancelLabel = canCancel ? cancel : null,
            Buttons = ready ? [confirm, cancel] : canCancel ? [cancel] : [],
            ActionGuidance = ready
                ? "Review player, club and fee. Use respond_dialog with expected_dialog_key, expected_title and action=button_label. Confirm only to request this amount. Check the actual transfer separately."
                : "Immediate transfer details incomplete. Recheck the dialog or cancel. Do not confirm."
        };
    }

    public static bool HasReviewableTerms(ActiveDialogSnapshot? dialog) =>
        dialog is { IsOpen: true, ImmediateTransferFee.Length: > 0, PrimaryLabel: not null, CancelLabel: not null };

    public static bool CanAnswer(ActiveDialogSnapshot dialog, string? key, string? title, string action, string? label) =>
        dialog is { IsOpen: true, ImmediateTransferFee: not null } && key == dialog.DialogKey &&
        title == dialog.Title && action == "button_label" && !string.IsNullOrWhiteSpace(label) &&
        dialog.Buttons.Count(value => value == label) == 1 &&
        (label == dialog.CancelLabel || label == dialog.PrimaryLabel &&
            ConversationOptionRules.IsCashAmount(dialog.ImmediateTransferFee));
}
