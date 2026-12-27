using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class CoachAssignmentRules
{
    public static IReadOnlyList<(string Key, string RecordName, string Label)> Areas { get; } =
    [
        ("att_tact", "AttackingTacticalCategory", "Attacking Tactical"),
        ("att_tech", "AttackingTechnicalCategory", "Attacking Technical"),
        ("def_tact", "DefendingTacticalCategory", "Defending Tactical"),
        ("def_tech", "DefendingTechnicalCategory", "Defending Technical"),
        ("poss_tact", "PossessionTacticalCategory", "Possession Tactical"),
        ("poss_tech", "PossessionTechnicalCategory", "Possession Technical"),
        ("gk", "GoalkeepingCategory", "Goalkeeping"),
        ("fitness", "FitnessCategory", "Fitness"),
        ("set_pieces", "SetPiecesCategory", "Set Pieces")
    ];

    private static readonly HashSet<string> AreaKeys = Areas.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);

    public static bool IsSubtab(string label, string events) =>
        events == "OpenSubtabEventContext" &&
        (label.Trim() == "教练分配" || label.Trim().Equals("Coach Assignments", StringComparison.OrdinalIgnoreCase));

    // FM can mount the action buttons and the first workload before binding the grid.
    public static bool IsReady(CoachAssignmentsSnapshot page) =>
        page.IsPageOpen && string.IsNullOrEmpty(page.Error) &&
        page.Areas.Count == Areas.Count && page.Areas.All(a => a.WorkloadCode is >= 0) &&
        AreaKeys.SetEquals(page.Areas.Select(a => a.Key)) &&
        page.Coaches.Count > 0 && page.Coaches.All(c =>
            !string.IsNullOrWhiteSpace(c.Name) && c.Areas.Count == Areas.Count &&
            AreaKeys.SetEquals(c.Areas.Select(a => a.AreaKey)));
}

/// <summary>Merge overlapping windows of one FM training table by native row index.</summary>
public sealed class CoachAssignmentGrid(int count)
{
    private readonly SortedDictionary<int, CoachAssignmentRowSnapshot> rows = new();

    public bool Complete => count > 0 && rows.Count == count;
    public IReadOnlyList<CoachAssignmentRowSnapshot> Rows => rows.Values.ToList();

    public bool TryMerge(IReadOnlyDictionary<int, CoachAssignmentRowSnapshot> window)
    {
        if (window.Count == 0 || (rows.Count > 0 && !window.Keys.Any(rows.ContainsKey))) return false;
        foreach (var (index, row) in window)
        {
            if (index < 0 || index >= count) return false;
            if (rows.TryGetValue(index, out var previous) &&
                (previous.Name != row.Name || previous.Role != row.Role || !previous.Areas.SequenceEqual(row.Areas)))
                return false;
        }
        foreach (var (index, row) in window) rows[index] = row;
        return true;
    }
}
