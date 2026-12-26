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

    public static bool IsReadable(MentoringGroupsSnapshot snapshot)
    {
        if (snapshot.Error is not null) return false;
        var ids = new HashSet<int>();
        return snapshot.Groups.All(g => !string.IsNullOrWhiteSpace(g.Name) && g.Members.Count > 0 &&
            g.Members.All(m => m.PlayerId is > 0 && ids.Add(m.PlayerId.Value)));
    }

    // Order and display names may change. An unchanged partition is not proof of auto-assignment.
    public static string Membership(IEnumerable<MentoringGroupSnapshot> groups) =>
        string.Join(";", groups.Select(g => string.Join(",", g.Members.Select(m => m.PlayerId).OrderBy(id => id)))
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
                return p.TryGetValue("expectedCurrent", out var name) && !string.IsNullOrWhiteSpace(name) &&
                    snapshot.Groups.All(g => !string.Equals(g.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) &&
                    p.TryGetValue("remainingMembers", out var remaining) && Membership(snapshot.Groups) == remaining;
            case "auto_assign":
                return snapshot.Groups.Count > 0 && p.TryGetValue("previousMembers", out var previous) &&
                    Membership(snapshot.Groups) != previous;
            default:
                return false;
        }
    }
}
