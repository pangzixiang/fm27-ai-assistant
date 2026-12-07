using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// How a respond_dialog choice on FM27's post-goal tactical confirmation dialog was interpreted.
/// </summary>
public enum ConfirmTacticalChangesChoice
{
    /// <summary>The choice could not be mapped to a keep/discard outcome.</summary>
    Unknown,

    /// <summary>primary / 是 / Yes: pending substitutions and tactical tweaks are kept and applied at the next stoppage.</summary>
    KeptPendingChanges,

    /// <summary>secondary / 否 / No: pending substitutions and tactical tweaks are cancelled and discarded.</summary>
    DiscardedPendingChanges
}

/// <summary>
/// Pure rules for FM27's post-goal "确认战术调整" / "Confirm Tactical Changes" native modal dialog.
/// Choosing primary (是/Yes) keeps the already submitted pending substitutions and tactical tweaks;
/// choosing secondary (否/No) cancels and discards them. No game runtime dependency, so it is fully unit testable.
/// </summary>
public static class MatchDialogRules
{
    /// <summary>Unmistakable semantics hint attached to the dialog snapshot for agents.</summary>
    public const string ConfirmTacticalChangesGuidance =
        "FM27 语义：选 primary（是/Yes）= 保留并照常执行已提交的待生效换人与战术调整；选 secondary（否/No）= 取消并丢弃已提交的待生效换人与战术调整。";

    /// <summary>Suffix appended to respond_dialog receipts when pending changes were kept.</summary>
    public const string KeptOutcomeNote = " 已保留待生效的换人与战术调整，将在下一次死球照常执行。";

    /// <summary>Suffix appended to respond_dialog receipts when pending changes were discarded.</summary>
    public const string DiscardedOutcomeNote =
        " 注意：选「否/No」已取消并丢弃此前提交的待生效换人与战术调整；如需执行请重新提交。";

    private static readonly string[] TitleMarkers =
    [
        "确认战术调整",
        "确认微调",
        "Confirm Tactical Changes",
        "Confirm Tactics"
    ];

    private static readonly string[] BodyMarkers =
    [
        "在这个进球后照常进行战术变化",
        "照常进行战术变化",
        "tactical changes after",
        "proceed with your tactical changes",
        "still want to make these tactical changes"
    ];

    private static readonly string[] KeptLabels = ["是", "Yes"];
    private static readonly string[] DiscardedLabels = ["否", "No"];

    public static bool IsConfirmTacticalChangesDialog(ActiveDialogSnapshot? dialog) =>
        dialog is not null && IsConfirmTacticalChangesDialog(dialog.Title, dialog.Body);

    public static bool IsConfirmTacticalChangesDialog(string? title, string? body) =>
        ContainsAny(title, TitleMarkers) || ContainsAny(body, BodyMarkers);

    public static string? BuildActionGuidance(ActiveDialogSnapshot? dialog) =>
        IsConfirmTacticalChangesDialog(dialog) ? ConfirmTacticalChangesGuidance : null;

    public static string? BuildActionGuidance(string? title, string? body) =>
        IsConfirmTacticalChangesDialog(title, body) ? ConfirmTacticalChangesGuidance : null;

    /// <summary>
    /// Classifies whether the caller's respond_dialog choice kept or discarded pending changes.
    /// An explicit, recognizable button label wins over the generic action name.
    /// </summary>
    public static ConfirmTacticalChangesChoice ClassifyConfirmTacticalChangesChoice(
        string? action, string? buttonLabel, ActiveDialogSnapshot? dialog)
    {
        var label = buttonLabel?.Trim();
        if (!string.IsNullOrEmpty(label))
        {
            if (MatchesLabel(label, KeptLabels, dialog?.PrimaryLabel)) return ConfirmTacticalChangesChoice.KeptPendingChanges;
            if (MatchesLabel(label, DiscardedLabels, dialog?.SecondaryLabel)) return ConfirmTacticalChangesChoice.DiscardedPendingChanges;
            return ConfirmTacticalChangesChoice.Unknown;
        }

        return (action?.Trim().ToLowerInvariant()) switch
        {
            "primary" => ConfirmTacticalChangesChoice.KeptPendingChanges,
            "secondary" or "cancel" => ConfirmTacticalChangesChoice.DiscardedPendingChanges,
            _ => ConfirmTacticalChangesChoice.Unknown
        };
    }

    /// <summary>
    /// Concise suffix for ExecuteRespondDialogAsync's Message. Empty for ordinary dialogs and unknown choices.
    /// </summary>
    public static string FormatConfirmTacticalChangesOutcomeNote(
        string? action, string? buttonLabel, ActiveDialogSnapshot? dialog)
    {
        if (!IsConfirmTacticalChangesDialog(dialog)) return string.Empty;

        return ClassifyConfirmTacticalChangesChoice(action, buttonLabel, dialog) switch
        {
            ConfirmTacticalChangesChoice.KeptPendingChanges => KeptOutcomeNote,
            ConfirmTacticalChangesChoice.DiscardedPendingChanges => DiscardedOutcomeNote,
            _ => string.Empty
        };
    }

    private static bool ContainsAny(string? text, string[] markers)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var marker in markers)
            if (text!.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static bool MatchesLabel(string label, string[] known, string? dialogLabel) =>
        known.Any(knownLabel => label.Equals(knownLabel, StringComparison.OrdinalIgnoreCase)) ||
        (!string.IsNullOrWhiteSpace(dialogLabel) && label.Equals(dialogLabel!.Trim(), StringComparison.OrdinalIgnoreCase));
}
