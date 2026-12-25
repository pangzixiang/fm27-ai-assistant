using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Position and identity evidence for one native menu submission during a pause.</summary>
internal sealed class SubmittedMatchSubstitution
{
    private readonly Dictionary<int, int> _unchanged = new();
    private readonly Dictionary<int, LiveMatchPendingSubstitutionSnapshot> _changes = new();

    private SubmittedMatchSubstitution(int minute) => Minute = minute;
    public int Minute { get; }
    public bool ReplacingForcedExit { get; private init; }

    public static SubmittedMatchSubstitution? Capture(MatchSnapshot before, int slot, int leaving, int entering)
    {
        if (!before.IsDuringMatch || !before.IsPaused || !before.HasBindingLineupReadback ||
            before.SentOff.Count != 0 || slot is < 0 or > 10 || leaving <= 0 || entering == leaving ||
            before.Bench.Count(p => p.PlayerId == entering) != 1 || MatchBench.EligibleIncoming(before, entering) is null)
            return null;

        // When the injured starter disappears, the strip has ten consecutive
        // rows. Staging a replacement puts the other ten back in formation.
        var forced = before.KickoffLineup.Count == 10 && before.PendingSubstitutions.Count == 0;
        if (!forced && before.KickoffLineup.Count + before.PendingSubstitutions.Count != 11) return null;
        var proof = new SubmittedMatchSubstitution(before.Minute) { ReplacingForcedExit = forced };
        var ids = new HashSet<int> { entering };
        var slots = new HashSet<int>();
        if (forced)
        {
            if (before.KickoffLineup.Any(p => p.PlayerId == leaving) ||
                MatchInjuryRules.SubstitutionTargetName(before, slot, leaving) is not { } name)
                return null;
            ids.Add(leaving);
            proof._changes.Add(slot, new LiveMatchPendingSubstitutionSnapshot
            {
                SlotIndex = slot, IncomingPlayerId = entering, OutgoingSlotIndex = slot,
                OutgoingPlayerId = leaving, OutgoingPlayerName = name
            });
        }
        foreach (var player in before.KickoffLineup)
        {
            if (player.SelectionSlotIndex is not int index || index is < 0 or > 10 || !slots.Add(index) ||
                player.PlayerId <= 0 || !ids.Add(player.PlayerId) || player.HasRedCard)
                return null;
            if (forced)
            {
                if (index >= 10) return null;
                proof._unchanged.Add(index < slot ? index : index + 1, player.PlayerId);
                continue;
            }
            if (index != slot)
            {
                proof._unchanged.Add(index, player.PlayerId);
                continue;
            }
            if (player.PlayerId != leaving) return null;
            proof._changes.Add(index, new LiveMatchPendingSubstitutionSnapshot
            {
                SlotIndex = slot, IncomingPlayerId = entering, OutgoingSlotIndex = slot,
                OutgoingPlayerId = leaving, OutgoingPlayerName = player.Name
            });
        }
        if (!proof._changes.ContainsKey(slot)) return null;

        // Later steps of the same batch must retain every already verified pair.
        foreach (var row in before.PendingSubstitutions)
        {
            if (row.SlotIndex is < 0 or > 10 || !slots.Add(row.SlotIndex) || row.OutgoingSlotIndex != row.SlotIndex ||
                row.OutgoingPlayerId is not > 0 || !ids.Add(row.OutgoingPlayerId.Value) ||
                row.IncomingPlayerId <= 0 || !ids.Add(row.IncomingPlayerId) || before.UsedSubstituteIds.Contains(row.IncomingPlayerId))
                return null;
            proof._changes.Add(row.SlotIndex, row);
        }
        return proof;
    }

    public List<LiveMatchPendingSubstitutionSnapshot>? Resolve(IReadOnlyList<PlayerSnapshot> players,
        IReadOnlyList<LiveMatchPendingSubstitutionSnapshot> pending, IReadOnlyList<PlayerSnapshot> bench, HashSet<int> used)
    {
        if (players.Count != _unchanged.Count || pending.Count != _changes.Count) return null;
        var seen = new HashSet<int>();
        foreach (var player in players)
            if (player.SelectionSlotIndex is not int index || !seen.Add(index) || player.HasRedCard ||
                !_unchanged.TryGetValue(index, out var id) || id != player.PlayerId)
                return null;

        var result = new List<LiveMatchPendingSubstitutionSnapshot>();
        foreach (var row in pending)
        {
            if (!seen.Add(row.SlotIndex) || !_changes.TryGetValue(row.SlotIndex, out var change) ||
                row.IncomingPlayerId != change.IncomingPlayerId || used.Contains(row.IncomingPlayerId) ||
                bench.Count(p => p.PlayerId == row.IncomingPlayerId) > 1 ||
                row.OutgoingPlayerId is { } outgoing && outgoing != change.OutgoingPlayerId ||
                row.OutgoingSlotIndex is { } original && original != change.OutgoingSlotIndex)
                return null;
            result.Add(row with
            {
                OutgoingSlotIndex = change.OutgoingSlotIndex, OutgoingPlayerId = change.OutgoingPlayerId,
                OutgoingPlayerName = change.OutgoingPlayerName
            });
        }
        return result;
    }
}
