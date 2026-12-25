using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Tracks the binding rows for one fixture, independently of the original team sheet.</summary>
internal sealed class MatchSubstitutionRows
{
    private readonly Dictionary<int, PlayerSnapshot> _lineup = new();
    private LiveMatchPendingSubstitutionSnapshot[] _previous = [];

    public void Reset()
    {
        _lineup.Clear();
        _previous = [];
    }

    public List<LiveMatchPendingSubstitutionSnapshot> Read(IReadOnlyList<PlayerSnapshot> players,
        IReadOnlyList<LiveMatchPendingSubstitutionSnapshot> pending, IReadOnlyList<PlayerSnapshot> bench,
        HashSet<int> used, HashSet<int> unavailable)
    {
        if (pending.Count == 0)
        {
            Reset();
            foreach (var p in players)
            {
                if (p.SelectionSlotIndex is int slot && slot is >= 0 and < 11 &&
                    p.PlayerId > 0 && _lineup.TryAdd(slot, p)) continue;
                Reset();
                return [];
            }
            if (players.Select(p => p.PlayerId).Distinct().Count() != players.Count) Reset();
            return [];
        }

        // Red cards can shorten the strip. An ordinary change still has to account for
        // exactly the previously occupied rows, with each player and slot appearing once.
        var slots = players.Select(p => p.SelectionSlotIndex ?? -1).Concat(pending.Select(p => p.SlotIndex));
        if (players.Count + pending.Count != _lineup.Count || !_lineup.Keys.ToHashSet().SetEquals(slots) ||
            players.Select(p => p.PlayerId).Concat(pending.Select(p => p.IncomingPlayerId)).Distinct().Count() != _lineup.Count ||
            pending.Any(p => p.IncomingPlayerId <= 0 || used.Contains(p.IncomingPlayerId) ||
                bench.Count(b => b.PlayerId == p.IncomingPlayerId) != 1 || _lineup[p.SlotIndex].HasRedCard ||
                _lineup.Values.Any(x => x.PlayerId == p.IncomingPlayerId)))
            return pending.ToList();

        // A previous change can take effect while the next one is still pending.
        bool Matches(PlayerSnapshot p) => _lineup[p.SelectionSlotIndex!.Value].PlayerId == p.PlayerId ||
            (used.Contains(p.PlayerId) && _previous.Any(change =>
                change.SlotIndex == p.SelectionSlotIndex && change.IncomingPlayerId == p.PlayerId));

        if (players.All(Matches))
        {
            foreach (var p in players) _lineup[p.SelectionSlotIndex!.Value] = p;
            _previous = pending.ToArray();
            return pending.Select(change => WithOutgoing(change, _lineup[change.SlotIndex])).ToList();
        }

        // FM can move the earlier outgoing players to the tail of the strip. Require
        // exactly this permutation of a full XI, with one new substitute filling the gap.
        if (_lineup.Count != 11 || _previous.Length == 0 || pending.Count != 1 ||
            players.Any(p => p.HasRedCard) || _lineup.Values.Any(p => p.HasRedCard) ||
            _previous.Any(p => used.Contains(p.IncomingPlayerId) || p.IncomingPlayerId == pending[0].IncomingPlayerId))
            return pending.ToList();

        var moved = _previous.Select(p => p.SlotIndex).ToHashSet();
        var order = Enumerable.Range(0, 11).OrderBy(moved.Contains).ToArray();
        var originalSlot = order[pending[0].SlotIndex];
        if (moved.Contains(originalSlot) || !players.All(p => _lineup[order[p.SelectionSlotIndex!.Value]].PlayerId == p.PlayerId))
            return pending.ToList();

        // Their pending rows are temporarily hidden, so keep these players out of the
        // eligible bench until the strip settles. Only a confirmed appearance counts as used.
        unavailable.UnionWith(_previous.Select(p => p.IncomingPlayerId));
        return [WithOutgoing(pending[0], _lineup[originalSlot])];
    }

    private static LiveMatchPendingSubstitutionSnapshot WithOutgoing(
        LiveMatchPendingSubstitutionSnapshot row, PlayerSnapshot outgoing) => row with
    {
        OutgoingPlayerId = outgoing.PlayerId,
        OutgoingPlayerName = outgoing.Name,
        OutgoingSlotIndex = outgoing.SelectionSlotIndex
    };
}
