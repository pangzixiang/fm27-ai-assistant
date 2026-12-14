using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure, offline-testable rules for FM27 individual-training writes (v2.1.34).
/// Covers part normalisation, "none / clear" detection, current-value extraction from a read-back
/// <see cref="IndividualTrainingRecord"/>, the already-cleared short-circuit, and the native
/// <c>PlayerTraining</c> Interop list paths / event names used by the page-independent writer.
/// </summary>
public static class IndividualTrainingRules
{
    public const string Focus = "focus";
    public const string Role = "role";
    public const string Oop = "oop";
    public const string Intensity = "intensity";

    /// <summary>Separator FM27 uses between the in-possession role and the OOP role inside <c>PositionRoleFocus</c>.</summary>
    public const string OopSeparator = " / OOP: ";

    /// <summary>Maps any caller-supplied part to one of focus / role / oop / intensity.</summary>
    public static string NormalizePart(string? part)
    {
        var value = (part ?? string.Empty).Trim().ToLowerInvariant();
        return value switch
        {
            "position" or "role" => Role,
            "oop" => Oop,
            "intensity" => Intensity,
            _ => Focus
        };
    }

    // A readable list for the exact player can reject an unavailable training choice.
    // An empty, partial, unbound or ambiguous menu is still a lookup failure.
    public static bool IsUnavailableChoice(int? playerId, int? boundId, int matchingMenus, string? wanted,
        int choiceCount, IReadOnlyList<(string Label, bool Disabled)> choices) =>
        playerId is > 0 && playerId == boundId && matchingMenus == 1 && !string.IsNullOrWhiteSpace(wanted) &&
        choices.Count == choiceCount && choices.All(c => !string.IsNullOrWhiteSpace(c.Label)) &&
        choices.Any(c => !c.Disabled && !IsExactNoneLabel(c.Label)) &&
        !choices.Any(c => !c.Disabled && string.Equals(c.Label, wanted.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>True for the exact none labels only (used to prefer an exact "none" row over a partial match).</summary>
    public static bool IsExactNoneLabel(string? label)
    {
        var text = (label ?? string.Empty).Trim();
        return text is "无" or "None" or "-" or "—";
    }

    /// <summary>True when a label means "nothing selected / cleared". Blank values count as cleared.</summary>
    public static bool IsNoneOrClearLabel(string? label)
    {
        var text = (label ?? string.Empty).Trim();
        if (text.Length == 0) return true;
        return text is "无" or "None" or "-" or "—" ||
               text.Contains("无", StringComparison.Ordinal) ||
               text.Contains("None", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when a list row represents the none / clear option.</summary>
    public static bool IsNoneChoice(int? code, string? label)
    {
        if (code == 0) return true;
        return IsNoneOrClearLabel(label);
    }

    /// <summary>Current string value of <paramref name="part"/> for a read-back plan.</summary>
    public static string ExtractPartValue(IndividualTrainingRecord? plan, string part)
    {
        if (plan is null) return string.Empty;
        return NormalizePart(part) switch
        {
            Intensity => plan.IsIntensityAutomatic == true ? "Automatic" : plan.Intensity ?? string.Empty,
            Role => SplitRoleFocus(plan.PositionRoleFocus).Role,
            Oop => SplitRoleFocus(plan.PositionRoleFocus).Oop,
            _ => plan.AdditionalFocus ?? string.Empty
        };
    }

    /// <summary>True when the target part already holds the cleared / automatic state.</summary>
    public static bool IsAlreadyCleared(IndividualTrainingRecord? plan, string part)
    {
        if (plan is null) return false;
        var normalized = NormalizePart(part);
        return normalized == Intensity
            ? plan.IsIntensityAutomatic == true
            : IsNoneOrClearLabel(ExtractPartValue(plan, normalized));
    }

    /// <summary>Ordered candidate binding paths (relative to <c>PlayerTraining</c>) for the part's option list.</summary>
    public static string[] GetInteropListCandidatePaths(string part) => NormalizePart(part) switch
    {
        Role => ["IndividualTrainingPositionList", "TrainingPosition.IndividualTrainingPositionList"],
        Oop => ["IndividualOOPTrainingRoleList", "OOPTraining.IndividualOOPTrainingRoleList"],
        Intensity => ["IndividualTrainingIntensityList", "TrainingIntensityOrRest.IndividualTrainingIntensityList"],
        _ => ["IndividualTrainingAdditionalFocusList", "AdditionalFocus.IndividualTrainingAdditionalFocusList"]
    };

    /// <summary>FM27 <c>InteropEventIDs</c> member name that commits a change for the part.</summary>
    public static string GetInteropEventName(string part) => NormalizePart(part) switch
    {
        Role => "EventFmxPlayerTrainingPositionChanged",
        Oop => "EventFmxPlayerOOPTrainingRoleChanged",
        Intensity => "EventFmxPlayerTrainingIntensityLevelChanged",
        _ => "EventFmxPlayerTrainingFocusChanged"
    };

    /// <summary>
    /// FM27 sub-object path under <c>PlayerTraining</c> that owns the part's Interop event target.
    /// <c>AdditionalFocus</c> / <c>TrainingPosition</c> / <c>OOPTraining</c> are distinct <c>InteropReference</c>
    /// sub-objects, while intensity is committed on <c>PlayerTraining</c> itself (<c>null</c>).
    /// </summary>
    public static string? GetInteropTargetSubpath(string part) => NormalizePart(part) switch
    {
        Focus => "AdditionalFocus",
        Role => "TrainingPosition",
        Oop => "OOPTraining",
        _ => null
    };

    /// <summary>Exact trimmed, case-insensitive label match against a candidate row label.</summary>
    public static bool MatchesChoiceLabel(string? candidateLabel, string wanted)
    {
        if (string.IsNullOrWhiteSpace(wanted)) return false;
        return string.Equals((candidateLabel ?? string.Empty).Trim(), wanted.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static (string Role, string Oop) SplitRoleFocus(string? positionRoleFocus)
    {
        var text = (positionRoleFocus ?? string.Empty).Trim();
        if (text.Length == 0) return (string.Empty, string.Empty);
        var index = text.IndexOf(OopSeparator, StringComparison.Ordinal);
        if (index < 0) return (text, string.Empty);
        return (text[..index].Trim(), text[(index + OopSeparator.Length)..].Trim());
    }
}
