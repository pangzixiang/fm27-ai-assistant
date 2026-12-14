using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Staff talks use some of the player contract buttons, including Exit Talks on a refusal.</summary>
public static class StaffNegotiationRules
{
    public static bool IsApproach(ActionStep step) =>
        step.Kind == AssistantActionKind.ManageStaffAction &&
        step.Parameters.GetValueOrDefault("operation") is "hire" or "renew";

    public static bool IsStaffContract(ActionStep step) =>
        IsApproach(step) || step.Kind == AssistantActionKind.ManageContractOffer && step.Parameters.ContainsKey("staffId");

    // Budget advisers also appear as PrimarySender. Only the independent staff report
    // can identify which of the speakers is negotiating. Never use their order or the request.
    public static string? ReportedSpeaker(IEnumerable<string> speakers, IEnumerable<string> reports)
    {
        var names = reports.Select(name => name.Trim()).Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        return names is [var name] && speakers.Any(s => name.Equals(s.Trim(), StringComparison.OrdinalIgnoreCase))
            ? name : null;
    }

    public static bool Matches(ContractNegotiationSnapshot panel, int id, string? name) =>
        panel.IsActive && id > 0 && panel.StaffId == id && !string.IsNullOrWhiteSpace(name) &&
        string.Equals(panel.StaffName, name.Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool RoleMatches(ContractNegotiationSnapshot panel, string? role) =>
        !string.IsNullOrWhiteSpace(role) && string.Equals(panel.StaffRole, role.Trim(), StringComparison.OrdinalIgnoreCase);

    // Only accept the leading duration. A year in the end date can also contain e.g. "1年".
    public static int LengthIndex(IReadOnlyList<string> choices, int years)
    {
        if (years <= 0) return -1;
        var match = -1;
        for (var i = 0; i < choices.Count; i++)
        {
            var label = choices[i].Trim();
            if (!label.StartsWith($"{years} 年", StringComparison.Ordinal) &&
                !label.StartsWith($"{years}年", StringComparison.Ordinal) &&
                !label.StartsWith($"{years} year", StringComparison.OrdinalIgnoreCase)) continue;
            if (match >= 0) return -1;
            match = i;
        }
        return match;
    }

    private static readonly string[] SubmissionMarkers =
        ["尽快做出决定", "尽快作出决定", "考虑这份报价", "decision soon", "consider the offer"];

    public static ContractNegotiationStage Stage(IReadOnlyList<string> actions, string? comment)
    {
        var kinds = actions.Select(ContractNegotiationRules.ClassifyActionButton).ToList();
        if (kinds.Contains(ContractActionKind.ConfirmDeal)) return ContractNegotiationStage.ReadyToFinalize;
        if (kinds.Contains(ContractActionKind.SuggestTerms)) return ContractNegotiationStage.Terms;
        if (!kinds.Contains(ContractActionKind.ExitTalks)) return ContractNegotiationStage.Started;

        if (ContractNegotiationRules.IsBreakdownComment(comment) ||
            comment?.Contains("没有兴趣", StringComparison.Ordinal) == true ||
            comment?.Contains("没什么兴趣", StringComparison.Ordinal) == true ||
            comment?.Contains("no interest", StringComparison.OrdinalIgnoreCase) == true)
            return ContractNegotiationStage.BrokenDown;
        return comment != null && SubmissionMarkers.Any(marker => comment.Contains(marker, StringComparison.OrdinalIgnoreCase))
            ? ContractNegotiationStage.Submitted : ContractNegotiationStage.Started;
    }

    public static bool CanAct(ContractNegotiationSnapshot panel, string operation, int id, string? name, string? role)
    {
        if (!Matches(panel, id, name) ||
            !panel.AvailableActions.Any(label => ContractNegotiationRules.IsTargetButtonForOperation(operation, label)))
            return false;
        if (operation == "walk_away")
            return panel.Stage != "Submitted" || panel.AvailableActions.Count == 1 &&
                ContractNegotiationRules.ClassifyActionButton(panel.AvailableActions[0]) == ContractActionKind.ExitTalks;
        return RoleMatches(panel, role) &&
               (operation, panel.Stage) is ("submit_offer", "Terms") or ("finalize", "ReadyToFinalize");
    }

    public static VerificationStatus Outcome(string operation, ContractNegotiationSnapshot panel, string? role)
    {
        if (!panel.IsActive || panel.StaffId is not > 0 || string.IsNullOrWhiteSpace(panel.StaffName))
            return VerificationStatus.Unverified;
        if (panel.Stage == "BrokenDown") return VerificationStatus.Rejected;
        if (operation is "hire" or "renew")
            return panel.Stage is "Terms" or "ReadyToFinalize" ? VerificationStatus.Applied : VerificationStatus.Unverified;
        if (!RoleMatches(panel, role)) return VerificationStatus.Unverified;
        return (operation, panel.Stage) switch
        {
            ("submit_offer", "ReadyToFinalize") => VerificationStatus.Applied,
            ("finalize", "Submitted") when panel.SubmittedToGame => VerificationStatus.Applied,
            _ => VerificationStatus.Unverified
        };
    }

    public static string NextAction(ContractNegotiationStage stage) => stage switch
    {
        ContractNegotiationStage.Terms => "Review the staff role, wage and length. Use propose_contract_offer(submit_offer) with staff_id, staff_name and role.",
        ContractNegotiationStage.ReadyToFinalize => "Check the agreed terms. Use propose_contract_offer(finalize) with staff_id, staff_name and role to confirm separately.",
        ContractNegotiationStage.BrokenDown => "Staff declined. Use propose_contract_offer(walk_away) with staff_id and staff_name to exit.",
        ContractNegotiationStage.Submitted => "Offer submitted. If only Exit Talks is available, use walk_away with staff_id and staff_name. Check must-respond inbox items and verify the appointment by staff ID in finances_and_staff.",
        _ => "Check the staff conversation and available actions before proceeding. No offer confirmed."
    };
}
