using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Tracks appearances on the Unity main thread while the original team sheet stays unchanged.</summary>
public sealed class MatchBench
{
    private readonly MatchSubstitutionRows _rows = new();
    private SubmittedMatchSubstitution? _submission;
    private string _matchId = string.Empty;
    private readonly HashSet<int> _used = new();

    public void Reset()
    {
        _matchId = string.Empty;
        _used.Clear();
        _rows.Reset();
        _submission = null;
    }

    // A light playback poll can see the resume before the next full lineup is captured.
    public void EndPause() => _submission = null;

    public void RecordSubmission(MatchSnapshot before, int slot, int leaving, int entering)
    {
        _submission = _matchId.Length > 0 && before.MatchId == _matchId
            ? SubmittedMatchSubstitution.Capture(before, slot, leaving, entering)
            : null;
    }

    public (List<PlayerSnapshot> Bench, List<int> Used,
        List<LiveMatchPendingSubstitutionSnapshot> Pending) Read(
        string matchId, IReadOnlyList<PlayerSnapshot> originalBench, IReadOnlyList<PlayerSnapshot> lineup,
        bool hasBindingLineup, IReadOnlyList<LiveMatchPendingSubstitutionSnapshot> pending,
        IEnumerable<int> confirmed, int? pausedMinute = null)
    {
        // A missing match header during a panel transition cannot establish a new fixture.
        if (matchId.Length > 0 && matchId != _matchId)
        {
            Reset();
            _matchId = matchId;
        }

        var active = lineup.Select(player => player.PlayerId).ToHashSet();
        var staged = pending.Select(change => change.IncomingPlayerId).ToHashSet();
        var appearances = matchId.Length > 0 ? _used : new HashSet<int>(_used);
        foreach (var id in confirmed)
            if (id > 0) appearances.Add(id);

        // Only the native starter rows distinguish an appearance from a draft. A visible name
        // or a pending change can hide a candidate temporarily, but cannot consume a substitute.
        if (hasBindingLineup)
            foreach (var player in originalBench)
                if (active.Contains(player.PlayerId) && !staged.Contains(player.PlayerId))
                    appearances.Add(player.PlayerId);

        var rows = hasBindingLineup && matchId.Length > 0
            ? _rows.Read(lineup, pending, originalBench, appearances, staged)
            : pending.ToList();
        // A partial poll can replace the last lineup between submission and readback.
        // Use the immutable pre-event evidence only for a complete matching native strip.
        if (_submission is { } proof)
        {
            if (pausedMinute != proof.Minute || matchId != _matchId ||
                hasBindingLineup && pending.Count == 0 &&
                (lineup.Count == 11 || proof.ReplacingForcedExit && lineup.Count == 10))
                _submission = null;
            else if (hasBindingLineup && rows.Any(row => row.OutgoingPlayerId is null))
                rows = proof.Resolve(lineup, rows, originalBench, appearances) ?? rows;
        }

        var bench = originalBench.Where(p => !appearances.Contains(p.PlayerId) &&
            !active.Contains(p.PlayerId) && !staged.Contains(p.PlayerId)).ToList();
        return (bench, appearances.OrderBy(id => id).ToList(), rows);
    }

    public static int? PendingRow(MatchSnapshot match, int slot, int leaving, int entering)
    {
        if (!match.HasBindingLineupReadback || !match.IsDuringMatch ||
            match.UsedSubstituteIds.Contains(entering) ||
            match.KickoffLineup.Any(p => p.PlayerId == leaving || p.PlayerId == entering))
            return null;

        var rows = match.PendingSubstitutions.Where(p => p.IncomingPlayerId == entering).ToList();
        return rows.Count == 1 && rows[0].OutgoingSlotIndex == slot && rows[0].OutgoingPlayerId == leaving
            ? rows[0].SlotIndex : null;
    }

    public static PlayerSnapshot? EligibleIncoming(MatchSnapshot match, int id)
    {
        if (id <= 0 || match.UsedSubstituteIds.Contains(id) ||
            match.KickoffLineup.Any(p => p.PlayerId == id) ||
            match.PendingSubstitutions.Any(p => p.IncomingPlayerId == id))
            return null;

        return match.Bench.FirstOrDefault(p => p.PlayerId == id &&
            !p.IsInjured && !p.IsSuspended && !p.IsIneligible && !p.HasRedCard);
    }
}
