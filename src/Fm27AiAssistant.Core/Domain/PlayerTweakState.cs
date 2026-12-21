using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Personal tweaks follow the player in the original match roster across substitutions.</summary>
public readonly record struct PlayerTweakState(bool Active, bool Applying, bool Removing)
{
    public bool IsOn => Applying || Active && !Removing;

    // The pre-match sheet preserves empty bench seats. FM's tweak records instead
    // number the selected players consecutively, in their original sheet order.
    public static IReadOnlyDictionary<int, int> MatchRoster(IReadOnlyDictionary<int, int> selection)
    {
        var roster = new Dictionary<int, int>(selection.Count);
        if (selection.Count < 11 || selection.Count > PreMatchSelection.SlotCount)
            return roster;

        var ids = new HashSet<int>();
        foreach (var (slot, id) in selection.OrderBy(p => p.Key))
        {
            if (slot < 0 || slot >= PreMatchSelection.SlotCount || (roster.Count < 11 && slot != roster.Count) ||
                id <= 0 || !ids.Add(id))
                return new Dictionary<int, int>();
            roster.Add(roster.Count, id);
        }
        return roster;
    }

    public static int? SelectionIndex(IReadOnlyDictionary<int, int> roster, int playerId)
    {
        if (playerId <= 0) return null;
        int? index = null;
        foreach (var (slot, id) in roster)
        {
            if (id != playerId) continue;
            if (index.HasValue || slot is < 0 or >= PreMatchSelection.SlotCount) return null;
            index = slot;
        }
        return index;
    }

    public static PendingTweakOperation Identify(PendingTweakOperation row, IReadOnlyDictionary<int, int> roster)
    {
        var id = row.TargetPlayerIndex is int index && roster.TryGetValue(index, out var playerId)
            && SelectionIndex(roster, playerId) == index ? playerId : (int?)null;
        return row with { TargetPlayerId = id };
    }

    public static PlayerTweakState? Read(string tweakId, int playerId,
        IReadOnlyList<PendingTweakOperation> active, IReadOnlyList<PendingTweakOperation> pending)
    {
        bool SameTweak(PendingTweakOperation t) => string.Equals(t.TweakId, tweakId, StringComparison.OrdinalIgnoreCase);
        if (playerId <= 0 || active.Concat(pending).Any(t => SameTweak(t) && t.TargetPlayerId is not > 0))
            return null;

        bool Matches(PendingTweakOperation t) => t.TargetPlayerId == playerId && SameTweak(t);
        var operation = pending.LastOrDefault(Matches)?.Operation;
        return new PlayerTweakState(active.Any(Matches),
            string.Equals(operation, "Apply", StringComparison.OrdinalIgnoreCase),
            string.Equals(operation, "Remove", StringComparison.OrdinalIgnoreCase));
    }
}
