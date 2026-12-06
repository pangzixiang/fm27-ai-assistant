using System.Globalization;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure rules for FM27 live in-match data: raw team statistics parsing, the "{home} - {away}" summary
/// dictionary used by MatchSnapshot.Stats, and in-match mentality option matching (English and Chinese).
/// No game runtime dependency, so it is fully unit testable.
/// </summary>
public static class LiveMatchStatsRules
{
    private static readonly string[] PossessionKeys = ["TotalPossession", "Possession"];
    private static readonly string[] ShotsKeys = ["TotalShots", "Shots"];
    private static readonly string[] ShotsOnTargetKeys = ["ShotsOnTarget"];
    private static readonly string[] ExpectedGoalsKeys = ["ExpectedGoals", "xG"];
    private static readonly string[] CornersKeys = ["Corners"];
    private static readonly string[] FoulsKeys = ["Fouls", "FoulsCommitted"];
    private static readonly string[] OffsidesKeys = ["Offsides"];
    private static readonly string[] YellowCardsKeys = ["YellowCards"];
    private static readonly string[] RedCardsKeys = ["RedCards"];
    private static readonly string[] PassesCompletedKeys = ["PassesCompleted"];
    private static readonly string[] PassesAttemptedKeys = ["PassesAttempted"];
    private static readonly string[] PassCompletionKeys = ["PassCompletion", "PassCompletionPercent"];
    private static readonly string[] TacklesWonKeys = ["TacklesWon"];
    private static readonly string[] ClearCutChancesKeys = ["ClearCutChances"];
    private static readonly string[] HalfChancesKeys = ["HalfChances"];
    private static readonly string[] SavesKeys = ["Saves"];

    private static readonly string[][] AllKnownKeys =
    [
        PossessionKeys, ShotsKeys, ShotsOnTargetKeys, ExpectedGoalsKeys, CornersKeys, FoulsKeys, OffsidesKeys,
        YellowCardsKeys, RedCardsKeys, PassesCompletedKeys, PassesAttemptedKeys, PassCompletionKeys,
        TacklesWonKeys, ClearCutChancesKeys, HalfChancesKeys, SavesKeys
    ];

    private static readonly HashSet<string> KnownKeys = new(
        AllKnownKeys.SelectMany(keys => keys), StringComparer.OrdinalIgnoreCase);

    /// <summary>FM27's seven mentality steps with their English and Chinese names.</summary>
    private static readonly string[][] MentalityGroups =
    [
        ["Very Defensive", "全力防守"],
        ["Defensive", "防守"],
        ["Cautious", "谨慎", "小心谨慎"],
        ["Balanced", "平衡", "攻守平衡"],
        ["Positive", "积极进取"],
        ["Attacking", "进攻"],
        ["Very Attacking", "全力进攻"]
    ];

    /// <summary>
    /// Normalizes one side's raw FM27 statistics. Unknown keys with a non-empty value are kept in
    /// <see cref="LiveMatchTeamStatsSnapshot.Raw"/> so new FM27 statistics stay visible without a code change.
    /// </summary>
    public static LiveMatchTeamStatsSnapshot ParseTeamStats(IReadOnlyDictionary<string, string> raw)
    {
        var snapshot = new LiveMatchTeamStatsSnapshot
        {
            Possession = ReadPercent(raw, PossessionKeys),
            Shots = ReadInt(raw, ShotsKeys),
            ShotsOnTarget = ReadInt(raw, ShotsOnTargetKeys),
            ExpectedGoals = ReadDouble(raw, ExpectedGoalsKeys),
            Corners = ReadInt(raw, CornersKeys),
            Fouls = ReadInt(raw, FoulsKeys),
            Offsides = ReadInt(raw, OffsidesKeys),
            YellowCards = ReadInt(raw, YellowCardsKeys),
            RedCards = ReadInt(raw, RedCardsKeys),
            PassesCompleted = ReadInt(raw, PassesCompletedKeys),
            PassesAttempted = ReadInt(raw, PassesAttemptedKeys),
            PassCompletionPercent = ReadPercent(raw, PassCompletionKeys),
            TacklesWon = ReadInt(raw, TacklesWonKeys),
            ClearCutChances = ReadInt(raw, ClearCutChancesKeys),
            HalfChances = ReadInt(raw, HalfChancesKeys),
            Saves = ReadInt(raw, SavesKeys)
        };

        if (raw is null) return snapshot;

        var extras = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in raw)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || KnownKeys.Contains(pair.Key)) continue;
            if (string.IsNullOrWhiteSpace(pair.Value) || IsTypeName(pair.Value)) continue;
            extras[pair.Key] = pair.Value.Trim();
        }

        return snapshot with { Raw = extras };
    }

    /// <summary>
    /// Builds the "{home} - {away}" summary FM27's post-match Data Hub uses, so live and post-match reads look alike.
    /// A line is only added when both sides expose the statistic, so no half-empty row is reported as fact.
    /// </summary>
    public static Dictionary<string, string> BuildSummaryStatsDictionary(
        LiveMatchTeamStatsSnapshot home, LiveMatchTeamStatsSnapshot away)
    {
        var stats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Add(stats, "Possession", Percent(home?.Possession), Percent(away?.Possession));
        Add(stats, "Shots", Count(home?.Shots), Count(away?.Shots));
        Add(stats, "ShotsOnTarget", Count(home?.ShotsOnTarget), Count(away?.ShotsOnTarget));
        Add(stats, "xG", Goals(home?.ExpectedGoals), Goals(away?.ExpectedGoals));
        Add(stats, "Corners", Count(home?.Corners), Count(away?.Corners));
        Add(stats, "Fouls", Count(home?.Fouls), Count(away?.Fouls));
        Add(stats, "Offsides", Count(home?.Offsides), Count(away?.Offsides));
        Add(stats, "YellowCards", Count(home?.YellowCards), Count(away?.YellowCards));
        Add(stats, "RedCards", Count(home?.RedCards), Count(away?.RedCards));
        Add(stats, "PassesCompleted", Count(home?.PassesCompleted), Count(away?.PassesCompleted));
        Add(stats, "PassesAttempted", Count(home?.PassesAttempted), Count(away?.PassesAttempted));
        Add(stats, "PassCompletion", Percent(home?.PassCompletionPercent), Percent(away?.PassCompletionPercent));
        Add(stats, "TacklesWon", Count(home?.TacklesWon), Count(away?.TacklesWon));
        Add(stats, "ClearCutChances", Count(home?.ClearCutChances), Count(away?.ClearCutChances));
        Add(stats, "HalfChances", Count(home?.HalfChances), Count(away?.HalfChances));
        Add(stats, "Saves", Count(home?.Saves), Count(away?.Saves));
        return stats;
    }

    /// <summary>
    /// Resolves the dropdown index for a wanted mentality. Matches the visible label first (when
    /// <paramref name="shown"/> is supplied), then the raw choice text, using exact names, the English/Chinese
    /// alias groups, and finally a unique prefix. Returns -1 when nothing matches or the prefix is ambiguous.
    /// </summary>
    public static int MatchMentalityOption(string wanted, IReadOnlyList<string> choices, IReadOnlyList<string>? shown = null)
    {
        if (string.IsNullOrWhiteSpace(wanted) || choices is null || choices.Count == 0) return -1;
        var target = wanted.Trim();

        var sources = new List<IReadOnlyList<string>>();
        if (shown is { Count: > 0 }) sources.Add(shown);
        sources.Add(choices);

        // 1. Exact match on the label as FM27 shows it.
        foreach (var source in sources)
            for (var index = 0; index < Math.Min(source.Count, choices.Count); index++)
                if (Same(source[index], target)) return index;

        // 2. English/Chinese alias group of the wanted mentality.
        var aliases = AliasesOf(target);
        foreach (var source in sources)
            for (var index = 0; index < Math.Min(source.Count, choices.Count); index++)
                if (aliases.Any(alias => Same(source[index], alias))) return index;

        // 3. Unique prefix, either of the label itself or of an alias group the prefix selects.
        var prefixGroups = MentalityGroups
            .Where(group => group.Any(alias => alias.StartsWith(target, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        foreach (var source in sources)
        {
            var hits = new List<int>();
            for (var index = 0; index < Math.Min(source.Count, choices.Count); index++)
            {
                var label = source[index];
                if (string.IsNullOrWhiteSpace(label)) continue;
                var trimmed = label.Trim();
                if (trimmed.StartsWith(target, StringComparison.OrdinalIgnoreCase) ||
                    prefixGroups.Any(group => group.Any(alias => Same(trimmed, alias))))
                    hits.Add(index);
            }

            if (hits.Count == 1) return hits[0];
            if (hits.Count > 1) return -1;
        }

        return -1;
    }

    /// <summary>True when two mentality names mean the same FM27 step, in English or Chinese.</summary>
    public static bool IsSameMentality(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return false;
        var first = left.Trim();
        var second = right.Trim();
        return first.Equals(second, StringComparison.OrdinalIgnoreCase) ||
               AliasesOf(first).Any(alias => alias.Equals(second, StringComparison.OrdinalIgnoreCase));
    }

    private static string[] AliasesOf(string wanted)
    {
        foreach (var group in MentalityGroups)
            if (group.Any(alias => Same(alias, wanted))) return group;
        return [wanted];
    }

    private static bool Same(string? left, string right) =>
        !string.IsNullOrWhiteSpace(left) && left.Trim().Equals(right, StringComparison.OrdinalIgnoreCase);

    private static void Add(IDictionary<string, string> stats, string key, string? home, string? away)
    {
        if (home is null || away is null) return;
        stats[key] = $"{home} - {away}";
    }

    private static string? Count(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture);

    private static string? Percent(int? value) =>
        value is null ? null : value.Value.ToString(CultureInfo.InvariantCulture) + "%";

    private static string? Goals(double? value) =>
        value?.ToString("0.00", CultureInfo.InvariantCulture);

    private static string? FirstValue(IReadOnlyDictionary<string, string>? raw, IReadOnlyList<string> keys)
    {
        if (raw is null) return null;
        foreach (var key in keys)
        {
            var value = Lookup(raw, key);
            if (!string.IsNullOrWhiteSpace(value) && !IsTypeName(value)) return value.Trim();
        }

        return null;
    }

    private static string? Lookup(IReadOnlyDictionary<string, string> raw, string key)
    {
        if (raw.TryGetValue(key, out var direct)) return direct;
        foreach (var pair in raw)
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase)) return pair.Value;
        return null;
    }

    private static int? ReadInt(IReadOnlyDictionary<string, string>? raw, IReadOnlyList<string> keys)
    {
        var text = FirstValue(raw, keys);
        if (text is null) return null;
        var cleaned = text.Replace("%", string.Empty, StringComparison.Ordinal).Trim();
        if (int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out var exact)) return exact;
        var number = ParseDouble(cleaned);
        return number is null ? null : (int)Math.Round(number.Value, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Reads a percentage FM27 may expose as "54", "54%" or the 0-1 fraction "0.54".
    /// </summary>
    private static int? ReadPercent(IReadOnlyDictionary<string, string>? raw, IReadOnlyList<string> keys)
    {
        var text = FirstValue(raw, keys);
        if (text is null) return null;
        var cleaned = text.Replace("%", string.Empty, StringComparison.Ordinal).Trim();
        var number = ParseDouble(cleaned);
        if (number is null) return null;
        var percent = number.Value is > 0 and <= 1 ? number.Value * 100 : number.Value;
        return Math.Clamp((int)Math.Round(percent, MidpointRounding.AwayFromZero), 0, 100);
    }

    private static double? ReadDouble(IReadOnlyDictionary<string, string>? raw, IReadOnlyList<string> keys)
    {
        var text = FirstValue(raw, keys);
        return text is null ? null : ParseDouble(text);
    }

    private static double? ParseDouble(string text)
    {
        var cleaned = text.Replace("%", string.Empty, StringComparison.Ordinal)
            .Replace(",", ".", StringComparison.Ordinal)
            .Trim();
        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
               !double.IsNaN(value) && !double.IsInfinity(value)
            ? value
            : null;
    }

    private static bool IsTypeName(string? text) =>
        text is not null &&
        (text.Contains("System.Collections", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("Il2CppSystem", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("DynamicReference", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("NullReference", StringComparison.OrdinalIgnoreCase));
}
