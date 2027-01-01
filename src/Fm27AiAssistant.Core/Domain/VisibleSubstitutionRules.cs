using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class VisibleSubstitutionRules
{
    // A visible row has no permanent ID. The inferred starter list alone cannot disambiguate names.
    public static VisibleLineupRow? ConfirmedIncoming(GameSnapshot snapshot, int slot, int outgoing, int incoming)
    {
        var match = snapshot.Match;
        var rows = match.VisibleStarters;
        if (match.LineupSource != "visible-bar" || !match.IsDuringMatch || !match.HasLiveLineupReadback ||
            slot is < 0 or > 10 || outgoing <= 0 || incoming <= 0 || outgoing == incoming ||
            rows.Count is < 1 or > 11 || rows.Count != match.KickoffLineup.Count ||
            rows.Any(row => row.StarterIndex is null or < 0 or > 10 || row.IsSubstitute || row.ShirtNumber is null or <= 0) ||
            rows.Select(row => row.StarterIndex).Distinct().Count() != rows.Count ||
            rows.Select(row => row.ShirtNumber).Distinct().Count() != rows.Count ||
            match.KickoffLineup.Any(p => p.PlayerId == outgoing) ||
            match.KickoffLineup.Count(p => p.PlayerId == incoming) != 1 ||
            !match.KickoffLineup.Any(p => p.PlayerId == incoming && p.SelectionSlotIndex == slot))
            return null;

        var row = rows.SingleOrDefault(r => r.StarterIndex == slot);
        if (row is null || string.IsNullOrWhiteSpace(row.Name) || string.IsNullOrWhiteSpace(row.SlotLabel)) return null;
        static bool SameName(PlayerSnapshot p, string name) => !string.IsNullOrWhiteSpace(name) &&
            (name.Trim().Equals(p.Name.Trim(), StringComparison.OrdinalIgnoreCase) ||
             name.Trim().Equals(p.EnglishName?.Trim(), StringComparison.OrdinalIgnoreCase));

        // Bench entries may also appear in the squad. Resolve aliases against all known identities.
        var players = snapshot.Squad.Concat(match.Bench).Concat(match.KickoffLineup).ToArray();
        var prior = players.Where(p => p.PlayerId == outgoing && !string.IsNullOrWhiteSpace(p.Name)).ToArray();
        if (prior.Length == 0 || rows.Any(r => prior.Any(p => SameName(p, r.Name))) ||
            !players.Where(p => SameName(p, row.Name)).Select(p => p.PlayerId).Distinct().SequenceEqual([incoming]) ||
            match.VisibleBench.Any(r => r.ShirtNumber == row.ShirtNumber) ||
            rows.Concat(match.VisibleBench).Count(r => players.Any(p => p.PlayerId == incoming && SameName(p, r.Name))) != 1)
            return null;
        return row;
    }
}
