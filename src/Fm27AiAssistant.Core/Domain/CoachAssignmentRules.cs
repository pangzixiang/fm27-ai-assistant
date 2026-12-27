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
