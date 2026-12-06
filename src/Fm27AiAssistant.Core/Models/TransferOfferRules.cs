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
}
