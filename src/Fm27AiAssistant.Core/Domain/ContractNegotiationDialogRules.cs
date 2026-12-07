using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure rules for FM27's native "开始合同协商？" / "Enter Contract Negotiations?" modal confirmation dialog,
/// which FM27 raises when a contract negotiation is started without having spoken to the player's agent.
/// Pressing primary (是/Yes) enters the negotiation panel; secondary (否/No) cancels it.
/// No game runtime dependency, so it is fully unit testable.
/// </summary>
public static class ContractNegotiationDialogRules
{
    private static readonly string[] TitleMarkers =
    [
        "开始合同协商",
        "Enter Contract Negotiations",
        "Start Contract Negotiations"
    ];

    private static readonly string[] BodyMarkers =
    [
        "未和球员经纪人沟通",
        "开始合同协商",
        "Confirm1749837424",
        "without having spoken to",
        "enter contract negotiations",
        "proceed to contract negotiations"
    ];

    /// <summary>True when the supplied dialog snapshot is FM27's start-contract-negotiations confirmation.</summary>
    public static bool IsStartContractNegotiationConfirmDialog(ActiveDialogSnapshot? dialog) =>
        dialog is not null && IsStartContractNegotiationConfirmDialog(dialog.Title, dialog.Body);

    /// <summary>True when the title or body matches FM27's start-contract-negotiations confirmation (zh/en).</summary>
    public static bool IsStartContractNegotiationConfirmDialog(string? title, string? body) =>
        ContainsAny(title, TitleMarkers) || ContainsAny(body, BodyMarkers);

    /// <summary>
    /// Concise, actionable guidance when a modal dialog blocks the caller; null when no dialog is open.
    /// </summary>
    public static string? FormatDialogBlockedNote(ActiveDialogSnapshot? dialog)
    {
        if (dialog is not { IsOpen: true }) return null;

        var buttons = dialog.Buttons is { Count: > 0 }
            ? $" (buttons: {string.Join(", ", dialog.Buttons)})"
            : string.Empty;

        return $"FM27 modal dialog '{dialog.Title}' is open{buttons}. " +
               "Call respond_dialog(action=\"primary\") to proceed or dismiss it.";
    }

    /// <summary>
    /// Classifies the outcome of starting a contract renewal from what FM27 actually shows afterwards.
    /// Never reports Applied unless a negotiation panel or an active conversation really opened.
    /// </summary>
    public static (VerificationStatus Status, string? ReadbackAfter, string Message) EvaluateStartRenewalOutcome(
        bool negotiationActive,
        string? stage,
        ActiveDialogSnapshot? activeDialog,
        bool conversationActive,
        string? conversationType,
        string playerLabel,
        string detail)
    {
        if (negotiationActive)
            return (VerificationStatus.Applied, stage,
                $"Opened contract negotiations for '{playerLabel}' ({stage}). " +
                "Call get_contract_negotiation to read terms before submit_offer/set_promises.");

        if (conversationActive)
            return (VerificationStatus.Applied, conversationType,
                $"Started contract discussion for '{playerLabel}' ({conversationType}). " +
                "Call get_active_conversation and respond_conversation.");

        if (activeDialog is { IsOpen: true })
        {
            var buttons = activeDialog.Buttons is { Count: > 0 }
                ? $" (buttons: {string.Join(", ", activeDialog.Buttons)})"
                : string.Empty;
            return (VerificationStatus.PendingInGame, activeDialog.Title,
                $"Started '{detail}' for '{playerLabel}', but FM27 is waiting on dialog '{activeDialog.Title}'{buttons}. " +
                "Call respond_dialog first.");
        }

        return (VerificationStatus.Unverified, "NoNegotiationPanel",
            $"Triggered '{detail}' for '{playerLabel}', but no contract negotiation panel or dialog appeared within the wait window. " +
            "Check get_game_flow_state or get_contract_negotiation.");
    }

    private static bool ContainsAny(string? text, string[] markers)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var marker in markers)
            if (text!.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
