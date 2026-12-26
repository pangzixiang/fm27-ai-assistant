using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>FM27 gives individual duties no ID. Names can repeat across teams and groups.</summary>
public static class StaffResponsibilityRules
{
    public readonly record struct Key(string Tab, string Group, string Team, string Duty);

    public sealed record Duty(Key Id, bool Human, string Holder, bool CanTake, bool CanDelegate);

    // A missing control flag is not evidence that the manager delegated a task.
    public static StaffResponsibilityEntry? ReadEntry(string category, string title, bool? human, string holder) =>
        human is null || string.IsNullOrWhiteSpace(title) ? null : new StaffResponsibilityEntry
        {
            Category = category, Duty = title.Trim(), IsDelegated = !human.Value,
            AssignedTo = human.Value ? "Human" : holder
        };

    public static bool? RequestedControl(string? assignee) => assignee?.Trim().ToLowerInvariant() switch
    {
        "human" => true,
        "delegate" => false,
        _ => null
    };

    public static Duty? UniqueDuty(IReadOnlyList<Duty> rows, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        Duty? found = null;
        var identities = new HashSet<Key>();
        foreach (var row in rows)
        {
            var id = row.Id;
            if (string.IsNullOrWhiteSpace(id.Tab) || string.IsNullOrWhiteSpace(id.Group) ||
                string.IsNullOrWhiteSpace(id.Team) || string.IsNullOrWhiteSpace(id.Duty) ||
                !identities.Add(id)) return null;
            if (!string.Equals(id.Duty.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (found is not null) return null;
            found = row;
        }
        return found;
    }

    // Only an explicit clean editor and a permission matching the direction permit a toggle.
    public static bool CanToggle(Duty row, bool take, bool? canRevert) =>
        canRevert is false && row.Human != take && (take ? row.CanTake : row.CanDelegate);

    // Confirm affects the entire editor. Require the same complete set of duties and no collateral edits.
    public static bool OnlyRequestedChange(IReadOnlyList<Duty> before, IReadOnlyList<Duty> current,
        Key target, bool take, bool? canRevert, bool draft)
    {
        if (canRevert != draft || before.Count != current.Count ||
            UniqueDuty(before, target.Duty) is not { } original || original.Id != target || original.Human == take ||
            UniqueDuty(current, target.Duty) is not { } changed || changed.Id != target || changed.Human != take)
            return false;
        var actual = current.ToDictionary(d => d.Id);
        return before.All(d => d.Id == target || actual.TryGetValue(d.Id, out var other) &&
            other.Human == d.Human && other.Holder == d.Holder);
    }
}
