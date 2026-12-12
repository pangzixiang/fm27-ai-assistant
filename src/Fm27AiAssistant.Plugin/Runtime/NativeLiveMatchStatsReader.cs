using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Everything one live-match read adds on top of the classic score/lineup snapshot.
/// </summary>
internal sealed record LiveMatchLiveExtras
{
    public LiveMatchStatsSnapshot? LiveStats { get; init; }
    public Dictionary<string, string> Stats { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string? Mentality { get; init; }
    public List<string> AvailableMentalities { get; init; } = new();
    public bool? MentalityDropdownEnabled { get; init; }
    public int? ActiveTacticSlot { get; init; }
    public List<TacticSlotInfo> TacticSlots { get; init; } = new();
    public string? OpponentShapeNote { get; init; }
    public List<LiveMatchOpponentPlayerSnapshot> OpponentLineup { get; init; } = new();
}

/// <summary>
/// Reads the live in-match data FM27 27.1.1 only exposes through the "Match" root binding: per-side technical
/// statistics, the match-bar mentality dropdown, the active tactic slot and best-effort opponent data.
/// Must run on the Unity main thread. Every read is defensive: a failure leaves the field empty instead of
/// breaking the snapshot.
/// </summary>
internal static class NativeLiveMatchStatsReader
{
    internal const string HomeScope = "fm27ai.livestats.home";
    internal const string AwayScope = "fm27ai.livestats.away";
    private const string OpponentScope = "fm27ai.livestats.opp";

    private static readonly string[] StatProps =
    [
        "TotalPossession", "TotalShots", "ShotsOnTarget", "ExpectedGoals", "Corners", "Fouls", "FoulsCommitted",
        "Offsides", "PassesCompleted", "PassesAttempted", "PassCompletion", "TacklesWon", "ClearCutChances",
        "HalfChances", "YellowCards", "RedCards", "Saves"
    ];

    private static readonly string[] OpponentPlayerProps =
    [
        "Player.UniqueId", "Player.Name", "Player.Position", "Position", "PositionName",
        "Condition", "MatchCondition", "Rating", "MatchRating", "AverageRating",
        "YellowCardedInMatch", "HasYellowCard", "RedCardedInMatch", "HasRedCard",
        "MatchInjuryType", "IsInjured", "MatchWasSubbedOff", "IsSub", "MatchWasSubbedOn"
    ];

    /// <summary>Reads every live extra in one pass. Never throws.</summary>
    internal static LiveMatchLiveExtras ReadOnMainThread(
        int minute,
        bool humanIsHome,
        TacticSnapshot tactic,
        string? humanMatchTacticPath,
        IReadOnlyList<string> matchTacticCandidates,
        ref bool newlyBound)
    {
        var extras = new LiveMatchLiveExtras();
        try
        {
            var stats = ReadLiveStats(minute, ref newlyBound);
            if (stats is not null)
            {
                extras = extras with
                {
                    LiveStats = stats,
                    Stats = LiveMatchStatsRules.BuildSummaryStatsDictionary(stats.Home, stats.Away)
                };
            }
        }
        catch
        {
            // Live statistics are optional; the score and lineup read must never fail because of them.
        }

        try
        {
            extras = extras with { Mentality = ReadCurrentMentality(humanMatchTacticPath, ref newlyBound) };
            var dropdown = FindMatchMentalityDropdown();
            if (dropdown is not null)
            {
                extras = extras with
                {
                    AvailableMentalities = ReadDropdownChoices(dropdown),
                    MentalityDropdownEnabled = SafeEnabled(dropdown)
                };
            }
        }
        catch
        {
        }

        try
        {
            var activeSlot = ReadActiveTacticSlot(tactic, humanMatchTacticPath, ref newlyBound);
            extras = extras with
            {
                ActiveTacticSlot = activeSlot,
                TacticSlots = tactic.TacticSlots
                    .Select(slot => slot with { Active = activeSlot is { } current ? slot.Slot == current : slot.Active })
                    .ToList()
            };
        }
        catch
        {
        }

        try
        {
            var opponentTactic = SelectOpponentMatchTacticPath(matchTacticCandidates, humanMatchTacticPath, ref newlyBound);
            extras = extras with
            {
                OpponentShapeNote = ReadOpponentShape(opponentTactic, ref newlyBound),
                OpponentLineup = ReadOpponentPlayers(opponentTactic, opponentIsHome: !humanIsHome, ref newlyBound)
            };
        }
        catch
        {
            // Opponent data is best effort only.
        }

        return extras;
    }

    /// <summary>
    /// Reads both sides' live statistics from the stable temp scopes. The first read after the paths are laid
    /// down can still be empty, so the gateway re-reads once the binding has settled.
    /// </summary>
    internal static LiveMatchStatsSnapshot? ReadLiveStats(int minute, ref bool newlyBound)
    {
        var statsBound = false;
        var home = ReadTeamStats(HomeScope, home: true, ref statsBound);
        var away = ReadTeamStats(AwayScope, home: false, ref statsBound);
        LastReadBoundStatsPaths = statsBound;
        if (statsBound) newlyBound = true;

        var snapshot = new LiveMatchStatsSnapshot
        {
            Home = home,
            Away = away,
            CapturedMinute = minute,
            Source = "none"
        };

        return snapshot.HasAnyData ? snapshot with { Source = "match.stats" } : null;
    }

    /// <summary>True when this read laid down the live-statistics temp paths for the first time.</summary>
    internal static bool LastReadBoundStatsPaths { get; private set; }

    private static LiveMatchTeamStatsSnapshot ReadTeamStats(string scope, bool home, ref bool newlyBound)
    {
        var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!BindingAccess.TryCopyNode($"{scope}.Match", "Match", ref newlyBound))
                return new LiveMatchTeamStatsSnapshot();
            BindingAccess.TrySetIntNode($"{scope}.isHomeTeam", home ? 1 : 0);

            foreach (var prop in StatProps)
            {
                var text = BindingAccess.TryReadOrBindString($"{scope}.Match.Stats.{prop}", ref newlyBound);
                if (!string.IsNullOrWhiteSpace(text)) raw[prop] = text;
            }

            // Any other statistic FM27 exposes on the same node stays visible through Raw.
            foreach (var pair in ReadNodeFields($"{scope}.Match.Stats"))
                if (!raw.ContainsKey(pair.Key)) raw[pair.Key] = pair.Value;
        }
        catch
        {
            // Keep whatever was read before the failure.
        }

        return LiveMatchStatsRules.ParseTeamStats(raw);
    }

    private static Dictionary<string, string> ReadNodeFields(string path)
    {
        try
        {
            var bindings = BindingAccess.Bindings;
            if (bindings is null) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var key = BindingAccess.KeyOf(path);
            var node = bindings.GetNode(ref key);
            return node is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : BindingAccess.ReadImmediateChildFields(node);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>The visible, populated mentality dropdown on the match bar or the open in-match tactics overlay.</summary>
    internal static SIDropdown? FindMatchMentalityDropdown()
    {
        try
        {
            return GameActionExecutor.VisibleElements<SIDropdown>()
                .Where(dropdown => dropdown.m_choices is { Count: > 0 })
                .FirstOrDefault(dropdown =>
                {
                    var path = BindingPathOf(dropdown);
                    return path.EndsWith("match.tactic.mentalitydropdown", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith("MentalityDropdown", StringComparison.OrdinalIgnoreCase);
                });
        }
        catch
        {
            return null;
        }
    }

    internal static string BindingPathOf(SIDropdown dropdown)
    {
        try { return dropdown.SelectionValueBinding?.Path ?? string.Empty; }
        catch { return string.Empty; }
    }

    internal static bool SafeEnabled(SIDropdown dropdown)
    {
        try { return dropdown.enabledInHierarchy; }
        catch { return false; }
    }

    internal static List<string> ReadDropdownChoices(SIDropdown dropdown)
    {
        var choices = new List<string>();
        try
        {
            if (dropdown.m_choices is not { } raw) return choices;
            for (var i = 0; i < raw.Count; i++)
            {
                var text = GameActionExecutor.ExtractChoiceText(raw[i]).Trim();
                if (text.Length > 0) choices.Add(text);
            }
        }
        catch
        {
        }

        return choices;
    }

    internal static string? ReadDropdownLabel(SIDropdown dropdown)
    {
        try
        {
            var selected = GameActionExecutor.ExtractChoiceText(dropdown.m_selectedValueRowData).Trim();
            if (selected.Length > 0) return selected;
        }
        catch
        {
        }

        try
        {
            var path = BindingPathOf(dropdown);
            if (path.Length == 0) return null;
            var text = BindingAccess.TryReadString(path);
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Match-bar dropdown label first, then the match tactic reference, then the caller falls back to tactic.Mentality.</summary>
    internal static string? ReadCurrentMentality(string? humanMatchTacticPath, ref bool newlyBound)
    {
        var dropdown = FindMatchMentalityDropdown();
        if (dropdown is not null && ReadDropdownLabel(dropdown) is { Length: > 0 } label) return label;

        if (string.IsNullOrWhiteSpace(humanMatchTacticPath)) return null;
        var text = BindingAccess.TryReadOrBindString($"{humanMatchTacticPath}.MentalityString", ref newlyBound);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    // Human.Team.Tactic can retain the kickoff slot even after a dead ball.
    // Prefer the human match reference. A panel with unconfirmed edits is a draft.
    private static int? ReadActiveTacticSlot(TacticSnapshot tactic, string? humanMatchTacticPath, ref bool newlyBound)
    {
        if (GameMatchPlayback.IsInMatchTacticsOverlayOpen() &&
            !GameMatchPlayback.HasEnabledConfirmOverlayButton() && !HasPendingTacticChanges() &&
            GameActionExecutor.ReadSelectedTactic() is { } selected)
            return selected.Slot;

        if (!string.IsNullOrWhiteSpace(humanMatchTacticPath))
        {
            var text = BindingAccess.TryReadOrBindString($"{humanMatchTacticPath}.CurrentTacticSlot", ref newlyBound);
            if (int.TryParse(text, out var slot) && slot is >= 0 and <= 2) return slot + 1;
        }
        return tactic.ActiveSlot is >= 0 and <= 2 ? tactic.ActiveSlot + 1 : null;
    }

    /// <summary>True while FM27 holds the tactic change until the next dead ball.</summary>
    internal static bool HasPendingTacticChanges()
    {
        try { return GameMatchPlayback.GetActiveUi()?.m_hasPendingTacticChanges == true; }
        catch { return false; }
    }

    private static string? SelectOpponentMatchTacticPath(
        IReadOnlyList<string> candidates, string? humanPath, ref bool newlyBound)
    {
        if (candidates is null || candidates.Count == 0) return null;

        var humanTeam = BindingAccess.TryReadOrBindString("Human.Team.UniqueId", ref newlyBound);
        if (int.TryParse(humanTeam, out var humanId) && humanId > 0)
        {
            foreach (var path in candidates)
            {
                if (string.Equals(path, humanPath, StringComparison.OrdinalIgnoreCase)) continue;
                var team = BindingAccess.TryReadOrBindString($"{path}.Team.UniqueId", ref newlyBound);
                if (int.TryParse(team, out var candidateId) && candidateId > 0 && candidateId != humanId)
                    return path;
            }
        }

        return candidates.FirstOrDefault(path => !string.Equals(path, humanPath, StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadOpponentShape(string? opponentTacticPath, ref bool newlyBound)
    {
        if (string.IsNullOrWhiteSpace(opponentTacticPath)) return null;
        var inPossession = BindingAccess.TryReadOrBindString($"{opponentTacticPath}.FormationName", ref newlyBound);
        var outOfPossession = BindingAccess.TryReadOrBindString($"{opponentTacticPath}.OOPFormationName", ref newlyBound);
        inPossession = string.IsNullOrWhiteSpace(inPossession) ? null : inPossession.Trim();
        outOfPossession = string.IsNullOrWhiteSpace(outOfPossession) ? null : outOfPossession.Trim();

        if (inPossession is null && outOfPossession is null) return null;
        if (inPossession is not null && outOfPossession is not null && !inPossession.Equals(outOfPossession, StringComparison.OrdinalIgnoreCase))
            return $"有球 {inPossession} / 无球 {outOfPossession}";
        return inPossession ?? outOfPossession;
    }

    private static List<LiveMatchOpponentPlayerSnapshot> ReadOpponentPlayers(string? opponentTacticPath, bool opponentIsHome, ref bool newlyBound)
    {
        var players = new List<LiveMatchOpponentPlayerSnapshot>();
        var rows = new List<Dictionary<string, string>>();

        try
        {
            BindingAccess.TryCopyNode($"{OpponentScope}.Match", "Match", ref newlyBound);
            BindingAccess.TrySetIntNode($"{OpponentScope}.isHomeTeam", opponentIsHome ? 1 : 0);
            rows = BindingAccess.TryPullList($"{OpponentScope}.Match.PlayerMatchStats", $"{OpponentScope}.rows",
                OpponentPlayerProps, ref newlyBound, maxItems: 30);
        }
        catch
        {
        }

        if (rows.Count == 0 && !string.IsNullOrWhiteSpace(opponentTacticPath))
        {
            try
            {
                BindingAccess.TryCopyNode($"{OpponentScope}.tactic", opponentTacticPath!, ref newlyBound);
                rows = BindingAccess.TryPullList($"{OpponentScope}.tactic.PlayerMatchStats", $"{OpponentScope}.rows",
                    OpponentPlayerProps, ref newlyBound, maxItems: 30);
            }
            catch
            {
            }
        }

        foreach (var row in rows)
        {
            var name = FirstOf(row, "Player.Name", "Name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            var rawPos = FirstOf(row, "Player.Position", "Position", "PositionName") ?? string.Empty;
            var pos = int.TryParse(rawPos, out _) ? GameStateReader.DecodePositionMask(rawPos) : rawPos;
            players.Add(new LiveMatchOpponentPlayerSnapshot
            {
                PlayerId = ParseInt(FirstOf(row, "Player.UniqueId", "UniqueId")),
                Name = name,
                Position = pos,
                Condition = ParsePercent(FirstOf(row, "Condition", "MatchCondition")),
                Rating = ParseDouble(FirstOf(row, "Rating", "MatchRating", "AverageRating")),
                HasYellowCard = IsTrue(FirstOf(row, "YellowCardedInMatch", "HasYellowCard")),
                HasRedCard = IsTrue(FirstOf(row, "RedCardedInMatch", "HasRedCard")),
                IsInjured = IsTrue(FirstOf(row, "IsInjured")) || ParseInt(FirstOf(row, "MatchInjuryType")) is > 0,
                IsSubbedOff = IsTrue(FirstOf(row, "MatchWasSubbedOff", "IsSub")),
                IsSubbedOn = IsTrue(FirstOf(row, "MatchWasSubbedOn"))
            });
        }

        return players;
    }

    private static string? FirstOf(IReadOnlyDictionary<string, string> row, params string[] keys)
    {
        foreach (var key in keys)
            if (row.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) return value.Trim();
        return null;
    }

    private static bool IsTrue(string? value) =>
        bool.TryParse(value, out var parsed) && parsed;

    private static int? ParseInt(string? value) =>
        int.TryParse(value, out var parsed) ? parsed : null;

    private static int? ParsePercent(string? value)
    {
        var parsed = ParseInt(value?.Replace("%", string.Empty, StringComparison.Ordinal).Trim());
        return parsed is >= 0 and <= 100 ? parsed : null;
    }

    private static double? ParseDouble(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var cleaned = value.Replace(",", ".", StringComparison.Ordinal).Trim();
        return double.TryParse(cleaned, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }
}
