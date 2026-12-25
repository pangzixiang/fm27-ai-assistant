using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure rules for classifying FM27 in-match player injuries, formatting the active injury stop summary,
/// and building honest close-panel dialog messages.
/// </summary>
public static class MatchInjuryRules
{
    public const string TacticsTableSource = "tactics-table";

    // FM compacts the live strip after a forced exit. The tactics view may also be sorted.
    // Use a display row as a slot only if all ten remaining names occupy their actual formation positions.
    public static int? FindVacantTacticsSlot(IReadOnlyList<(int Row, string Name)> table,
        IReadOnlyList<TacticSlotSnapshot> formation, IReadOnlyList<PlayerSnapshot> live)
    {
        if (table.Count != 11 || formation.Count != 11 || live.Count != 10 ||
            live.Select(p => p.Name).Distinct().Count() != 10 ||
            table.Select(r => r.Name).Distinct().Count() != 11) return null;

        var orderedRows = table.OrderBy(r => r.Row).ToList();
        var orderedSlots = formation.OrderBy(s => s.SlotIndex).ToList();
        int? vacancy = null;
        for (var i = 0; i < orderedRows.Count; i++)
        {
            var row = orderedRows[i];
            var slot = orderedSlots[i];
            if (row.Row != i || slot.SlotIndex != i || string.IsNullOrWhiteSpace(row.Name)) return null;
            var player = live.FirstOrDefault(p => p.Name == row.Name);
            if (player is null)
            {
                if (vacancy.HasValue) return null;
                vacancy = i;
                continue;
            }
            var position = slot.PositionLabel.Split('/')[0].Trim();
            if (position.Length == 0 || position != player.Position) return null;
        }
        return vacancy;
    }

    // The tactics table can show "S. Choquet" for "Steve Choquet". Match the
    // complete remaining name, never a surname suffix or the player's row number.
    public static PlayerSnapshot? TacticsRowPlayer(string label, IReadOnlyList<PlayerSnapshot> squad)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        var abbreviated = label.Length > 3 && char.IsLetter(label[0]) && label[1] == '.' &&
            label[2] == ' ' && !char.IsWhiteSpace(label[3]);
        bool Matches(string? full)
        {
            if (full == label) return true;
            if (!abbreviated || string.IsNullOrEmpty(full) || full[0] != label[0]) return false;
            var space = full.IndexOf(' ');
            return space > 1 && full.AsSpan(space + 1).SequenceEqual(label.AsSpan(3));
        }

        PlayerSnapshot? result = null;
        foreach (var player in squad)
        {
            if (!Matches(player.Name) && !(abbreviated && Matches(player.EnglishName))) continue;
            if (result is not null || player.PlayerId <= 0 || string.IsNullOrWhiteSpace(player.Name)) return null;
            result = player;
        }
        return result;
    }

    public static LiveMatchInjuredPlayerSnapshot? MissingTacticsStarter(string rowName, bool hasInjuryBadge,
        IReadOnlyList<PlayerSnapshot> squad, IReadOnlyList<TacticSlotSnapshot> slots, IReadOnlyList<PlayerSnapshot> live,
        IReadOnlyList<string> sentOff, IReadOnlyDictionary<int, string> frameSeverities, int? currentSlot = null)
    {
        if (TacticsRowPlayer(rowName, squad) is not { } player) return null;
        if (player.HasRedCard || sentOff.Contains(player.Name) || live.Any(p => p.PlayerId == player.PlayerId))
            return null;
        // A short label and a generic injury badge alone cannot prove a forced exit.
        if ((!hasInjuryBadge || rowName != player.Name) &&
            (!frameSeverities.TryGetValue(player.PlayerId, out var severity) || !IsForcedOffSeverity(severity)))
            return null;
        var slot = currentSlot.HasValue
            ? slots.FirstOrDefault(s => s.SlotIndex == currentSlot && s.SlotIndex is >= 0 and < 11)
            : slots.FirstOrDefault(s => s.PlayerId == player.PlayerId && s.SlotIndex is >= 0 and < 11);
        return slot is null ? null : new LiveMatchInjuredPlayerSnapshot
        {
            PlayerId = player.PlayerId, Name = player.Name, Position = slot.PositionLabel, SlotIndex = slot.SlotIndex,
            MustSubOff = true, Severity = SeverityMajor, Source = TacticsTableSource
        };
    }

    public static string? SubstitutionTargetName(MatchSnapshot match, int slot, int playerId)
    {
        // A player in the next position can move into the injured player's strip
        // row. Until the vacancy is filled, that number belongs to the forced exit.
        if (match.InjuredPlayers.Any(p => p.Source == TacticsTableSource && p.MustSubOff &&
                p.SlotIndex == slot && p.PlayerId != playerId && !match.SentOff.Contains(p.Name)))
            return null;
        var starter = match.KickoffLineup.FirstOrDefault(p => p.PlayerId == playerId);
        if (starter is not null)
            return !starter.HasRedCard && starter.SelectionSlotIndex == slot ? starter.Name : null;
        var injury = match.InjuredPlayers.FirstOrDefault(p => p.Source == TacticsTableSource &&
            p.MustSubOff && p.PlayerId == playerId && p.SlotIndex == slot);
        return injury is not null && !match.SentOff.Contains(injury.Name) ? injury.Name : null;
    }

    public const string SeverityNone = "None";
    public const string SeverityMinor = "Minor";
    public const string SeverityMajor = "Major";
    public const string SeverityInjured = "Injured";

    /// <summary>
    /// Classifies FM27's binding-tree MatchInjuryType and IsInjured values into None / Minor / Major / Injured.
    /// Supports numeric enum values (0=none, 1=minor/orange, >=2=major/red) as well as symbolic names
    /// (e.g. MajorInjury, MinorInjury, ForcedOff, Knock).
    /// </summary>
    public static string ParseMatchInjurySeverity(string? matchInjuryTypeRaw, string? isInjuredRaw = null, bool fallbackIsInjured = false)
    {
        var type = (matchInjuryTypeRaw ?? string.Empty).Trim();
        if (type.Length > 0)
        {
            if (int.TryParse(type, out var code))
            {
                if (code >= 2) return SeverityMajor;
                if (code == 1) return SeverityMinor;
                // code <= 0 means no match injury code; still honor explicit IsInjured below.
            }
            else if (!IsNoneToken(type))
            {
                if (ContainsAny(type, "major", "severe", "forced", "red", "cannotcontinue", "off"))
                    return SeverityMajor;
                if (ContainsAny(type, "minor", "light", "knock", "orange", "yellow", "carryon", "goes_on", "goeson"))
                    return SeverityMinor;
                return SeverityInjured;
            }
        }

        if (IsTrueToken(isInjuredRaw) || fallbackIsInjured)
            return SeverityInjured;

        return SeverityNone;
    }

    public static bool IsInjuredSeverity(string? severity) =>
        !string.IsNullOrWhiteSpace(severity) &&
        !string.Equals(severity.Trim(), SeverityNone, StringComparison.OrdinalIgnoreCase);

    public static bool IsForcedOffSeverity(string? severity) =>
        string.Equals(severity?.Trim(), SeverityMajor, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Maps FM27 CommentaryEventDefinitions enum names to an injury severity, or null when not an injury event.
    /// </summary>
    public static string? ClassifyInjuryCommentaryEvent(string? commentaryEventName)
    {
        if (string.IsNullOrWhiteSpace(commentaryEventName)) return null;
        var name = commentaryEventName.Trim();
        return name switch
        {
            "EventPlayerInjuredForcedOff" or
            "EventPlayerInjuredForcedOffNoCommentaryDiagnosis" => SeverityMajor,

            "EventPlayerInjuredGoesOn" or
            "EventPlayerInjuredGoesOnNoCommentaryDiagnosis" or
            "EventPlayerInjuredByOpponent" or
            "EventPlayerInjuredFoulingOpponent" or
            "EventPlayerInjuredSentOff" => SeverityMinor,

            _ => null
        };
    }

    /// <summary>Returns the stronger of two severity labels (Major &gt; Injured &gt; Minor &gt; None).</summary>
    public static string MaxSeverity(string? a, string? b)
    {
        return Rank(a) >= Rank(b)
            ? NormalizeSeverity(a)
            : NormalizeSeverity(b);

        static int Rank(string? s) => NormalizeSeverity(s) switch
        {
            SeverityMajor => 3,
            SeverityInjured => 2,
            SeverityMinor => 1,
            _ => 0
        };
    }

    public static string NormalizeSeverity(string? severity)
    {
        if (string.IsNullOrWhiteSpace(severity)) return SeverityNone;
        var trimmed = severity.Trim();
        if (string.Equals(trimmed, SeverityMajor, StringComparison.OrdinalIgnoreCase)) return SeverityMajor;
        if (string.Equals(trimmed, SeverityMinor, StringComparison.OrdinalIgnoreCase)) return SeverityMinor;
        if (string.Equals(trimmed, SeverityInjured, StringComparison.OrdinalIgnoreCase)) return SeverityInjured;
        return SeverityNone;
    }

    /// <summary>
    /// Builds a concise, actionable summary of injured on-pitch players for MatchDayFlowSnapshot.InjuryStopPlayer.
    /// Forced-off (Major) injuries are listed first.
    /// </summary>
    public static string? FormatInjuryStopPlayer(IEnumerable<LiveMatchInjuredPlayerSnapshot>? injured)
    {
        if (injured is null) return null;
        var ordered = injured
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Name))
            .OrderByDescending(p => p.MustSubOff)
            .ThenBy(p => p.SlotIndex ?? int.MaxValue)
            .ToList();
        if (ordered.Count == 0) return null;

        var forced = ordered.Where(p => p.MustSubOff).ToList();
        var targets = forced.Count > 0 ? forced : ordered;
        return string.Join("; ", targets.Select(FormatSingleInjuredPlayer));
    }

    public static string FormatSingleInjuredPlayer(LiveMatchInjuredPlayerSnapshot p)
    {
        var idPart = p.PlayerId > 0 ? $"#{p.PlayerId}" : "id?";
        var slotPart = p.SlotIndex.HasValue ? $"slot {p.SlotIndex.Value}" : "slot?";
        var posPart = string.IsNullOrWhiteSpace(p.Position) ? string.Empty : $", {p.Position}";
        var severity = string.IsNullOrWhiteSpace(p.Severity) ? SeverityInjured : p.Severity;
        var tag = p.MustSubOff ? $"{severity}, must sub off" : severity;
        return $"{p.Name} ({idPart}, {slotPart}{posPart}, {tag})";
    }

    /// <summary>
    /// Builds an accurate message when closing the in-match tactics overlay leaves a modal dialog open.
    /// Never claims the panel was closed when <paramref name="panelStillOpen"/> is true.
    /// </summary>
    public static string BuildClosePanelDialogMessage(
        bool confirmChanges,
        bool panelStillOpen,
        string dialogTitle,
        string dialogBody,
        string? injuryStopPlayer)
    {
        var title = string.IsNullOrWhiteSpace(dialogTitle) ? "ModalDialog" : dialogTitle.Trim();
        var body = string.IsNullOrWhiteSpace(dialogBody) ? string.Empty : $" (body={dialogBody.Trim()})";
        var prefix = panelStillOpen
            ? $"The in-match tactics overlay remained open (confirmChanges={confirmChanges}) because FM27 raised modal dialog '{title}'{body}."
            : $"Closed the in-match tactics overlay (confirmChanges={confirmChanges}), but a modal dialog is open: '{title}'{body}.";

        if (!string.IsNullOrWhiteSpace(injuryStopPlayer))
        {
            return $"{prefix} Injury readback: {injuryStopPlayer}. Call respond_dialog to dismiss, then check injuredPlayers for the player marked mustSubOff before using a substitution (or call control_match_flow(action='close_panel', confirm_changes=false) to discard pending draft changes).";
        }

        return $"{prefix} Call respond_dialog first.";
    }

    /// <summary>True when a modal dialog title or body indicates an on-pitch injury warning.</summary>
    public static bool IsInjuryDialog(string? title, string? body)
    {
        return ContainsAny(title, "受伤", "伤员", "injur") ||
               ContainsAny(body, "受伤", "伤员", "injur");
    }

    private static bool IsNoneToken(string value) =>
        value.Equals("none", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("noinjury", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("no_injury", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("false", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("null", StringComparison.OrdinalIgnoreCase);

    private static bool IsTrueToken(string? value) =>
        bool.TryParse(value?.Trim(), out var parsed) && parsed;

    private static bool ContainsAny(string? haystack, params string[] needles)
    {
        if (string.IsNullOrWhiteSpace(haystack)) return false;
        foreach (var needle in needles)
        {
            if (haystack.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
