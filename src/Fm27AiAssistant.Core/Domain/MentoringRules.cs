using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class MentoringRules
{
    // Resolve names once, while staging. The game and every later receipt use exactly those IDs.
    public static PlayerSnapshot ResolvePlayer(GameSnapshot live, string query)
    {
        var text = query.Trim();
        var numeric = text.All(char.IsDigit);
        var id = int.TryParse(text, out var parsed) && parsed > 0 ? parsed : 0;
        if (text.Length == 0 || numeric && id == 0 || !numeric && live.SquadTruncated)
            throw new ArgumentException("Use a positive first-team player ID from get_squad.");
        var matches = live.Squad.Where(p => numeric ? p.PlayerId == id :
            string.Equals(p.Name.Trim(), text, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        if (matches.Count != 1 || matches[0].PlayerId <= 0 || matches[0].IsOnLoan ||
            matches[0].SquadMembership is "youth" or "reserves")
            throw new ArgumentException($"No unique available first-team player for '{query}'. Check get_squad and use player IDs.");
        return matches[0];
    }

    public static int UniqueIndex(MentoringGroupsSnapshot snapshot, string name)
    {
        if (snapshot.Error is not null || string.IsNullOrWhiteSpace(name)) return -1;
        var index = -1;
        for (var i = 0; i < snapshot.Groups.Count; i++)
        {
            if (!string.Equals(snapshot.Groups[i].Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (index >= 0) return -1;
            index = i;
        }
        return index;
    }

    public static bool IsReadable(MentoringGroupsSnapshot snapshot, string? emptyTarget = null)
    {
        if (snapshot.Error is not null) return false;
        var ids = new HashSet<int>();
        var permittedIndex = emptyTarget is null ? -1 : UniqueIndex(snapshot, emptyTarget);
        for (var i = 0; i < snapshot.Groups.Count; i++)
        {
            var group = snapshot.Groups[i];
            if (string.IsNullOrWhiteSpace(group.Name)) return false;
            if (group.Members.Count == 0)
            {
                if (!group.EmptyConfirmed || i != permittedIndex) return false;
            }
            else if (group.EmptyConfirmed || group.Members.Any(m => m.PlayerId is not > 0 || !ids.Add(m.PlayerId.Value)))
                return false;
        }
        return true;
    }

    // FM may rebind unchanged rows each frame. Compare observed contents, including
    // the association between names and IDs, rather than treating a bind as a change.
    public static bool SameRows(MentoringGroupsSnapshot? previous, MentoringGroupsSnapshot current) =>
        previous is { Error: null } && current.Error is null && previous.Groups.Count == current.Groups.Count &&
        previous.Groups.Zip(current.Groups).All(pair =>
            pair.First.Name == pair.Second.Name && pair.First.EmptyConfirmed == pair.Second.EmptyConfirmed &&
            Membership([pair.First]) == Membership([pair.Second]));

    // The editor can insert the draft anywhere. Prove the old groups survived,
    // the extra row is empty, and it is not a previously existing label.
    public static int NewEmptyGroupIndex(MentoringGroupsSnapshot before, MentoringGroupsSnapshot now)
    {
        if (!IsReadable(before) || now.Error is not null || now.Groups.Count != before.Groups.Count + 1) return -1;
        var index = now.Groups.FindIndex(g => g.Members.Count == 0);
        if (index < 0 || !now.Groups[index].EmptyConfirmed) return -1;
        var name = now.Groups[index].Name;
        if (UniqueIndex(now, name) != index ||
            before.Groups.Any(g => g.Name.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))) return -1;
        var rest = now with { Groups = now.Groups.Where((_, i) => i != index).ToList() };
        return IsReadable(rest) && Membership(rest.Groups) == Membership(before.Groups) ? index : -1;
    }

    // The editor re-sorts after opening. Use the current table order only when
    // its complete, unique roster agrees with this group's offered players.
    public static int CandidateIndex(int[] offered, int[] table, int playerId)
    {
        if (offered.Length == 0 || offered.Length != table.Length || offered.Any(id => id <= 0)) return -1;
        var ids = offered.ToHashSet();
        if (ids.Count != offered.Length || !ids.SetEquals(table)) return -1;
        return Array.IndexOf(table, playerId);
    }

    // Order and display names may change. An unchanged partition is not proof of auto-assignment.
    public static string Membership(IEnumerable<MentoringGroupSnapshot> groups) =>
        string.Join(";", groups.Select(g => g.Members.Count == 0 ? (g.EmptyConfirmed ? "empty" : "unknown") :
                string.Join(",", g.Members.Select(m => m.PlayerId).OrderBy(id => id)))
            .OrderBy(s => s, StringComparer.Ordinal));

    public static bool PreservesGroups(ActionStep step, MentoringGroupsSnapshot snapshot)
    {
        if (!step.Parameters.TryGetValue("previousMembers", out var previous)) return false;
        var present = Membership(snapshot.Groups).Split(';').ToHashSet();
        return previous.Split(';', StringSplitOptions.RemoveEmptyEntries).All(present.Contains);
    }

    public static bool MatchesReadback(ActionStep step, MentoringGroupsSnapshot snapshot)
    {
        if (!IsReadable(snapshot)) return false;
        var p = step.Parameters;
        switch (p.GetValueOrDefault("operation"))
        {
            case "create":
                var ids = new HashSet<int>();
                for (var i = 1; i <= 3; i++)
                    if (!int.TryParse(p.GetValueOrDefault($"player{i}"), out var id) || id <= 0 || !ids.Add(id))
                        return false;
                return PreservesGroups(step, snapshot) &&
                    snapshot.Groups.Any(g => g.Members.Count == 3 && g.Members.All(m => ids.Contains(m.PlayerId!.Value)));
            case "disband":
                // FM can immediately recycle the deleted group's number and default name.
                // Require the exact surviving partition and the absence of every removed ID.
                return p.TryGetValue("expectedCurrent", out var name) && !string.IsNullOrWhiteSpace(name) &&
                    p.TryGetValue("remainingMembers", out var remaining) && Membership(snapshot.Groups) == remaining &&
                    p.TryGetValue("expectedMembers", out var removed) && (removed == "empty" || removed.Split(',').All(value =>
                        int.TryParse(value, out var id) && id > 0 &&
                        snapshot.Groups.All(g => g.Members.All(m => m.PlayerId != id))));
            case "auto_assign":
                return snapshot.Groups.Count > 0 && p.TryGetValue("previousMembers", out var previous) &&
                    Membership(snapshot.Groups) != previous;
            default:
                return false;
        }
    }
}
