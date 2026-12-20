using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>FM indexes a tweak by the original team sheet, even after its player changes live slots.</summary>
public readonly record struct PlayerTweakState(bool Active, bool Applying, bool Removing)
{
    public bool IsOn => Applying || Active && !Removing;

    public static int? SelectionIndex(IReadOnlyDictionary<int, int> selection, int playerId)
    {
        if (playerId <= 0) return null;
        int? index = null;
        foreach (var (slot, id) in selection)
        {
            if (id != playerId) continue;
            if (index.HasValue || slot is < 0 or >= PreMatchSelection.SlotCount) return null;
            index = slot;
        }
        return index;
    }

    public static PendingTweakOperation Identify(PendingTweakOperation row, IReadOnlyDictionary<int, int> selection)
    {
        var id = row.TargetPlayerIndex is int index && selection.TryGetValue(index, out var playerId)
            && SelectionIndex(selection, playerId) == index ? playerId : (int?)null;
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
