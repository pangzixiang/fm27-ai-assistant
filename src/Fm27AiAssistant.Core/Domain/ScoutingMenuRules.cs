namespace Fm27AiAssistant.Core.Domain;

public enum ScoutingDecision { Missing, Reject, AlreadyActive, Start }

public static class ScoutingMenuRules
{
    // PersonStopScoutPlayersClub contains "ScoutPlayer" too. Only the club's positive action may run.
    public const string Start = "PersonScoutPlayersClub";
    public const string Stop = "PersonStopScoutPlayersClub";

    public static ScoutingDecision Decide(IEnumerable<(string Action, string Path, bool Enabled)> entries) =>
        Select(entries).Decision;

    public static (ScoutingDecision Decision, string? Path, string Reason) Select(
        IEnumerable<(string Action, string Path, bool Enabled)> entries)
    {
        var candidates = entries.Where(e => e.Action is Start or Stop).ToArray();
        if (candidates.Length == 0) return (ScoutingDecision.Missing, null, "noClubScoutEntry");
        // The inverse action is evidence only. Never start another assignment while it is present.
        if (candidates.Any(e => e.Enabled && e.Action == Stop))
            return (ScoutingDecision.AlreadyActive, null, "activeAssignment");

        var enabled = candidates.Where(e => e.Enabled && e.Action == Start).ToArray();
        if (enabled.Length == 0) return (ScoutingDecision.Reject, null, "noEnabledStart");
        if (enabled.Length > 1)
        {
            var defaults = enabled.Where(e => IsTopLevelWeek(e.Path)).ToArray();
            return defaults.Length == 1
                ? (ScoutingDecision.Start, defaults[0].Path, "topLevelAnyScoutOneWeek")
                : (ScoutingDecision.Reject, null, "ambiguousStarts");
        }

        var path = enabled[0].Path;
        if (string.IsNullOrWhiteSpace(path) ||
            new[] { "停止", "取消", "终止", "撤销", "stop", "cancel" }.Any(word => path.Contains(word, StringComparison.OrdinalIgnoreCase)))
            return (ScoutingDecision.Reject, null, "unsafeStartLabel");
        return (ScoutingDecision.Start, path, "uniqueStart");
    }

    private static bool IsTopLevelWeek(string path) =>
        !string.IsNullOrWhiteSpace(path) && !path.Contains('>') &&
        string.Concat(path.Where(c => !char.IsWhiteSpace(c))).Replace('（', '(').Replace('）', ')') == "考察球员(任何球探-持续一周)";
}
