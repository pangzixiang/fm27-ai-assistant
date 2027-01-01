namespace Fm27AiAssistant.Core.Domain;

public readonly record struct AvailabilityOption(string Path, bool Enabled, bool Selected);

public enum AvailabilityDecision { List, Reject, AlreadySelected, Select }

/// <summary>The team, duration and minutes all belong to the same native menu path.</summary>
public static class SquadAvailabilityRules
{
    public const string Action = "PersonMakePlayersAvailableForReserves";

    public static bool IsFullPath(string path) =>
        path.Contains('>') && path == path.Trim() && !path.Split('>').Any(string.IsNullOrWhiteSpace);

    public static AvailabilityDecision Decide(IReadOnlyList<AvailabilityOption> options, string? path)
    {
        if (path is null) return AvailabilityDecision.List;
        if (!IsFullPath(path))
            return AvailabilityDecision.Reject;
        var matches = options.Where(o => o.Path == path).Take(2).ToArray();
        if (matches.Length != 1) return AvailabilityDecision.Reject;
        if (matches[0].Selected) return AvailabilityDecision.AlreadySelected;
        return matches[0].Enabled ? AvailabilityDecision.Select : AvailabilityDecision.Reject;
    }
}
