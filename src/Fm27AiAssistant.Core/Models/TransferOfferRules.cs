namespace Fm27AiAssistant.Core.Models;

/// <summary>
/// Shared transfer-offer classification, ID parsing, and inbox filtering rules.
/// </summary>
public static class TransferOfferRules
{
    /// <summary>
    /// Returns true only when the snapshot contains at least one actionable transfer offer
    /// (either a must-respond inbox item or an offer with enabled response actions).
    /// Non-actionable historical inbox notices must not short-circuit Transfer Activity navigation.
    /// </summary>
    public static bool HasActionableOffer(TransferOffersSnapshot? snapshot) =>
        snapshot is not null && snapshot.Offers.Any(IsActionable);

    public static bool IsActionable(TransferOfferEntry? offer) =>
        offer is not null && (offer.MustRespond || offer.AvailableActions.Count > 0);

    public static bool HasMustRespondInboxOffer(IEnumerable<TransferOfferEntry>? offers) =>
        offers is not null && offers.Any(o => !string.IsNullOrWhiteSpace(o.InboxMessageId) && o.MustRespond);

    public static string BuildTransferActivityOfferId(int playerIndex, int rowIndex) =>
        $"ta:p{playerIndex}:r{rowIndex}";

    public static bool TryParseTransferActivityOfferId(string? offerId, out int playerIndex, out int rowIndex)
    {
        playerIndex = -1;
        rowIndex = -1;
        if (string.IsNullOrWhiteSpace(offerId)) return false;
        var trimmed = offerId.Trim();
        if (!trimmed.StartsWith("ta:p", StringComparison.OrdinalIgnoreCase)) return false;
        var split = trimmed.IndexOf(":r", 4, StringComparison.OrdinalIgnoreCase);
        if (split < 0) return false;
        var pPart = trimmed[4..split];
        var rPart = trimmed[(split + 2)..];
        return int.TryParse(pPart, out playerIndex) && playerIndex >= 0 &&
               int.TryParse(rPart, out rowIndex) && rowIndex >= 0;
    }

    public static bool MatchesPlayerName(string? candidate, string? expected)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(expected))
            return false;
        var a = candidate.Trim();
        var b = expected.Trim();
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ||
               a.Contains(b, StringComparison.OrdinalIgnoreCase) ||
               b.Contains(a, StringComparison.OrdinalIgnoreCase);
    }

    public static List<TransferOfferEntry> OrderOffersForDisplay(IEnumerable<TransferOfferEntry> offers) =>
        offers
            .OrderByDescending(o => o.MustRespond)
            .ThenByDescending(o => o.AvailableActions.Count > 0)
            .ToList();

    private static readonly string[] WorkPermitLabels =
        ["工作证", "工作许可", "等待工作许可", "等待工作证", "Work Permit", "Awaiting Work Permit"];

    private static readonly HashSet<string> StatusSubtitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "合同", "合同被拒", "合同谈判", "已提供合同", "开出报价", "报价被拒", "已接受", "等待回应", "等待回复",
        "转会中", "体检", "即将完成", "已拒绝", "已撤回", "已取消",
        "Contract", "Contract Offered", "Contract Rejected", "Contract Talks", "Offer Made",
        "Offer Accepted", "Offer Rejected", "Accepted", "Rejected", "Withdrawn", "Cancelled",
        "Awaiting Reply", "Awaiting Response", "Medical", "In Progress"
    };

    private static readonly HashSet<string> OutgoingSubtitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "合同", "合同被拒", "合同谈判", "已提供合同", "开出报价", "报价被拒", "体检", "即将完成",
        "Contract", "Contract Offered", "Contract Rejected", "Contract Talks", "Offer Made",
        "Offer Rejected", "Medical"
    };

    private static readonly string[] ClauseOrNonClubMarkers =
    [
        "分期", "出场后", "价值", "工资", "每月", "赛季结束", "自由转会", "合同", "转会", "租借", "跳转到顶部",
        "Installment", "Instalment", "After ", "Fee", "Wage", "Per Month", "End of Season",
        "Free Transfer", "Contract", "Transfer", "Loan", "Jump to top"
    ];

    public static bool IsTransferActivityStatusSubtitle(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        var trimmed = text.Trim();
        return StatusSubtitles.Contains(trimmed) || WorkPermitLabels.Contains(trimmed, StringComparer.OrdinalIgnoreCase) ||
               trimmed.EndsWith("份报价", StringComparison.Ordinal) ||
               trimmed.EndsWith("份合同", StringComparison.Ordinal) ||
               trimmed.EndsWith(" Offers", StringComparison.OrdinalIgnoreCase) ||
               trimmed.EndsWith(" Offer", StringComparison.OrdinalIgnoreCase);
    }

    // The subtitle can be the first element in the UI tree. Read the two visible
    // lines of a single card in screen order, including unfamiliar localizations.
    public static (string Name, string Subtitle)? ReadPlayerCard(IEnumerable<(string Text, float Top)> labels)
    {
        var lines = labels.Where(l => !string.IsNullOrWhiteSpace(l.Text) && float.IsFinite(l.Top))
            .OrderBy(l => l.Top).DistinctBy(l => l.Text.Trim(), StringComparer.OrdinalIgnoreCase).ToList();
        if (lines.Count != 2 || lines[0].Top >= lines[1].Top ||
            IsTransferActivityStatusSubtitle(lines[0].Text)) return null;
        return (lines[0].Text.Trim(), lines[1].Text.Trim());
    }

    public static bool MatchesIndexedPlayer(string? name, string? expected) =>
        !IsTransferActivityStatusSubtitle(name) &&
        string.Equals(name?.Trim(), expected?.Trim(), StringComparison.OrdinalIgnoreCase);

    public sealed record TransferActivityRowClassification(
        string Direction,
        string Status,
        bool MustRespond,
        List<string> AvailableActions,
        string FeeSummary,
        string CounterpartyClub);

    // FM27 uses one CancelReject button for two opposite operations.
    private static bool HasBidResponse(IEnumerable<string> actions) =>
        actions.Any(a => a.Equals("accept", StringComparison.OrdinalIgnoreCase) ||
                         a.Equals("negotiate", StringComparison.OrdinalIgnoreCase) ||
                         a.Equals("stall", StringComparison.OrdinalIgnoreCase));

    public static string SharedButtonOperation(IEnumerable<string> enabledActions) =>
        HasBidResponse(enabledActions) ? "reject" : "withdraw";

    public static TransferActivityRowClassification ClassifyTransferActivityRow(
        string? leftSubtitle,
        IReadOnlyList<string> rowTexts,
        string? feeLinkText,
        IReadOnlyList<string> enabledActions,
        bool hasOutgoingHeaderBadge,
        string? playerName = null,
        IReadOnlyList<string>? clubCell = null)
    {
        var subtitle = (leftSubtitle ?? string.Empty).Trim();
        var texts = rowTexts ?? Array.Empty<string>();
        var rawActions = enabledActions ?? Array.Empty<string>();

        var hasAcceptOrNegotiate = HasBidResponse(rawActions);
        var onlyCancelReject = rawActions.Count > 0 && !hasAcceptOrNegotiate &&
                               rawActions.All(a => string.Equals(a, "reject", StringComparison.OrdinalIgnoreCase) ||
                                                   string.Equals(a, "withdraw", StringComparison.OrdinalIgnoreCase));

        var hasFreeTransferText = texts.Any(t =>
            t.Contains("自由转会", StringComparison.OrdinalIgnoreCase) ||
            t.Contains("Free Transfer", StringComparison.OrdinalIgnoreCase));
        var hasContractText = string.Equals(subtitle, "合同", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(subtitle, "已提供合同", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(subtitle, "Contract", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(subtitle, "Contract Offered", StringComparison.OrdinalIgnoreCase) ||
                              texts.Any(t => string.Equals(t.Trim(), "合同", StringComparison.OrdinalIgnoreCase) ||
                                             string.Equals(t.Trim(), "Contract", StringComparison.OrdinalIgnoreCase) ||
                                             t.Contains("已提供合同", StringComparison.OrdinalIgnoreCase));
        var isContractRejected = subtitle.Contains("合同被拒", StringComparison.OrdinalIgnoreCase) ||
                                 subtitle.Contains("Contract Rejected", StringComparison.OrdinalIgnoreCase) ||
                                 (feeLinkText?.Contains("合同被拒", StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 (feeLinkText?.Contains("Contract Rejected", StringComparison.OrdinalIgnoreCase) ?? false);

        var feeSummary = !string.IsNullOrWhiteSpace(feeLinkText)
            ? feeLinkText.Trim()
            : ExtractFeeAndWageSummary(texts);
        // A player can have multiple offers. A row-specific status takes
        // precedence over the subtitle shared by all the player's bids.
        static bool StartsWithAmount(string text) => text.Length > 0 &&
            (char.IsDigit(text[0]) || char.GetUnicodeCategory(text[0]) == System.Globalization.UnicodeCategory.CurrencySymbol);
        var permit = WorkPermitLabels.FirstOrDefault(label =>
            feeSummary.Equals(label, StringComparison.OrdinalIgnoreCase) ||
            (feeSummary.StartsWith(label + " ", StringComparison.OrdinalIgnoreCase) &&
             StartsWithAmount(feeSummary[label.Length..].TrimStart())));
        if (permit is not null)
            feeSummary = feeSummary[permit.Length..].TrimStart();
        else if (!hasAcceptOrNegotiate && !hasContractText &&
                 (string.IsNullOrWhiteSpace(feeLinkText) || StartsWithAmount(feeSummary)))
            permit = WorkPermitLabels.FirstOrDefault(label => label.Equals(subtitle, StringComparison.OrdinalIgnoreCase));

        // Outgoing player movement can still have an incoming bid. The response
        // buttons on this offer take precedence over the shared player header.
        var isOutgoing = !hasAcceptOrNegotiate &&
                         (hasOutgoingHeaderBadge || OutgoingSubtitles.Contains(subtitle) ||
                          hasFreeTransferText || hasContractText || permit is not null || onlyCancelReject);

        var direction = isOutgoing ? "Outgoing" : "Incoming";

        var club = ExtractCounterpartyClub(clubCell ?? texts, feeSummary, playerName, hasFreeTransferText);

        var normalizedActions = isOutgoing
            ? rawActions.Select(a => string.Equals(a, "reject", StringComparison.OrdinalIgnoreCase) ? "withdraw" : a)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : rawActions.OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList();

        var mustRespond = !isOutgoing && normalizedActions.Count > 0;

        string status;
        if (isOutgoing)
        {
            if (isContractRejected)
            {
                status = string.IsNullOrWhiteSpace(feeSummary) ? "ContractRejected" : $"ContractRejected ({feeSummary})";
            }
            else if (permit is not null)
            {
                status = $"WorkPermit ({permit})";
            }
            else if (hasContractText)
            {
                status = string.IsNullOrWhiteSpace(feeSummary)
                    ? "ContractOffered (awaiting player decision)"
                    : $"ContractOffered (awaiting player decision; {feeSummary})";
            }
            else if (subtitle.Contains("开出报价", StringComparison.OrdinalIgnoreCase) ||
                     subtitle.Contains("Offer Made", StringComparison.OrdinalIgnoreCase) ||
                     onlyCancelReject)
            {
                status = string.IsNullOrWhiteSpace(feeSummary)
                    ? "OfferMade (awaiting reply)"
                    : $"OfferMade (awaiting reply; {feeSummary})";
            }
            else
            {
                status = !string.IsNullOrWhiteSpace(feeSummary)
                    ? feeSummary
                    : (!string.IsNullOrWhiteSpace(subtitle) ? subtitle : "Pending");
            }
        }
        else
        {
            status = !string.IsNullOrWhiteSpace(feeSummary)
                ? feeSummary
                : (mustRespond ? "MustRespond" : (!string.IsNullOrWhiteSpace(subtitle) ? subtitle : "Pending"));
        }

        return new TransferActivityRowClassification(direction, status, mustRespond, normalizedActions, feeSummary, club);
    }

    public static string BuildTransferActivityNote(IReadOnlyList<TransferOfferEntry> offers)
    {
        if (offers.Count == 0) return string.Empty;
        var hasOutgoingPending = offers.Any(o =>
            string.Equals(o.Direction, "Outgoing", StringComparison.OrdinalIgnoreCase) &&
            o.Status.Contains("awaiting", StringComparison.OrdinalIgnoreCase));
        var baseNote = "Transfer Activity offers use ta:p<playerIndex>:r<rowIndex> IDs. Pass offer_id and expected_player to propose_transfer_action(section=\"respond_offer\") with accept, reject, stall, negotiate, or withdraw.";
        if (!hasOutgoingPending) return baseNote;
        return baseNote + " Outgoing entries with status 'ContractOffered (awaiting player decision)' or 'OfferMade (awaiting reply)' are pending signings waiting asynchronously for the player/selling club (mustRespond=false); advance in-game days for their reply—do NOT call withdraw unless you want to cancel the signing.";
    }

    private static string ExtractFeeAndWageSummary(IReadOnlyList<string> texts)
    {
        var parts = new List<string>();
        foreach (var raw in texts)
        {
            var t = raw.Trim();
            if (string.IsNullOrEmpty(t)) continue;
            var isMoneyOrWage = t.Contains('€') || t.Contains('£') || t.Contains('$') ||
                                t.Contains("/周", StringComparison.Ordinal) ||
                                t.Contains("/wk", StringComparison.OrdinalIgnoreCase) ||
                                t.Contains("/w", StringComparison.OrdinalIgnoreCase) ||
                                t.Contains("每周", StringComparison.Ordinal) ||
                                t.Contains("自由转会", StringComparison.Ordinal) ||
                                t.Contains("Free Transfer", StringComparison.OrdinalIgnoreCase);
            if (!isMoneyOrWage) continue;
            // Skip clause descriptions when we want the main fee/wage summary unless nothing else exists
            if (t.Contains("分期", StringComparison.Ordinal) || t.Contains("出场后", StringComparison.Ordinal) ||
                t.Contains("Installment", StringComparison.OrdinalIgnoreCase) || t.Contains("After ", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!parts.Contains(t, StringComparer.OrdinalIgnoreCase))
                parts.Add(t);
        }

        return string.Join(" · ", parts);
    }

    private static string ExtractCounterpartyClub(
        IReadOnlyList<string> texts,
        string feeSummary,
        string? playerName,
        bool hasFreeTransferText)
    {
        foreach (var raw in texts)
        {
            var t = raw.Trim();
            if (t is "" or "-" or "—" or "–" || t.Contains('%') || t.Contains('％')) continue;
            if (!string.IsNullOrEmpty(feeSummary) && feeSummary.Contains(t, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrEmpty(playerName) && string.Equals(t, playerName, StringComparison.OrdinalIgnoreCase)) continue;
            if (t.StartsWith("+", StringComparison.Ordinal) || t.Contains('€') || t.Contains('£') || t.Contains('$')) continue;
            if (IsTransferActivityStatusSubtitle(t)) continue;
            if (ClauseOrNonClubMarkers.Any(m => t.Contains(m, StringComparison.OrdinalIgnoreCase))) continue;
            return t;
        }

        return hasFreeTransferText ? "自由转会" : string.Empty;
    }
}
