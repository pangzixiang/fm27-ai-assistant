using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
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

    /// <summary>Legacy display hint only. Writes and verification require IsExplicitClearLabel.</summary>
    public static bool IsNoneOrClearLabel(string? label)
    {
        var text = (label ?? string.Empty).Trim();
        if (text.Length == 0) return true;
        return text is "无" or "None" or "-" or "—" ||
               text.Contains("无", StringComparison.Ordinal) ||
               text.Contains("None", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Legacy display hint only. FM27 training choices can use different codes per field.</summary>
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
            Role => plan.InPossessionRole?.Trim() ?? SplitRoleFocus(plan.PositionRoleFocus).Role,
            Oop => plan.OutOfPossessionRole?.Trim() ?? SplitRoleFocus(plan.PositionRoleFocus).Oop,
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
            : IsExplicitClearLabel(ExtractPartValue(plan, normalized));
    }

    // A missing field, a placeholder, a numeric code, or a label such as 无球跑动 is not evidence of a clear.
    public static bool IsExplicitClearLabel(string? value) =>
        value?.Trim() is "无" or "无 (None selected)" || MatchesChoiceLabel(value, "None");

    // A recycled card may lose its UniqueId child when FM unmounts it. Keep the actual
    // menu owner in a separate binding per save generation and native person reference.
    public static string MenuOwnerPath(int generation, int combinedIndexAndType) =>
        $"fm27ai.g{generation}.trainingMenu.person{combinedIndexAndType:X8}";

    // Selection and event bindings can warm independently. Every observed owner must
    // resolve to the same player. A missing card field is fine, a contradictory one is not.
    public static int? ResolveMenuOwner(IEnumerable<(int? Reference, string? OwnerId, string? CardId)> owners)
    {
        int? player = null, reference = null;
        foreach (var (key, owner, card) in owners)
        {
            if (!int.TryParse(owner, out var id) || id <= 0 ||
                player.HasValue && player != id ||
                reference.HasValue && key.HasValue && reference != key ||
                !string.IsNullOrWhiteSpace(card) && (!int.TryParse(card, out var shown) || shown != id))
                return null;
            player = id;
            reference ??= key;
        }
        return player;
    }

    public static bool HasSingleTargetMenu(int? target, IEnumerable<int?> boundIds) =>
        target is > 0 && boundIds.Count(id => id == target) == 1;

    public static string RequestedValue(ActionStep step)
    {
        if (step.Kind == AssistantActionKind.ClearIndividualTraining)
            return NormalizePart(step.Parameters.GetValueOrDefault("part")) == Intensity ? "-1" : "None";
        return (step.Parameters.GetValueOrDefault("additionalFocus") ?? step.Parameters.GetValueOrDefault("focus") ??
                step.Parameters.GetValueOrDefault("value") ?? string.Empty).Trim();
    }

    public static bool MatchesStep(ActionStep step, IndividualTrainingRecord? plan)
    {
        if (plan is null || step.TargetPlayerId is not > 0 || step.TargetPlayerId != plan.PlayerId) return false;
        var part = step.Parameters.GetValueOrDefault("part", Focus).Trim().ToLowerInvariant();
        if (part is not (Focus or Role or "position" or Oop or Intensity)) return false;
        if (step.Kind == AssistantActionKind.ClearIndividualTraining) return IsAlreadyCleared(plan, part);
        if (step.Kind != AssistantActionKind.ApplyIndividualTraining) return false;
        var wanted = RequestedValue(step);
        if (part != Intensity) return MatchesChoiceLabel(ExtractPartValue(plan, part), wanted);
        return int.TryParse(wanted, out var code) && (code == -1
            ? plan.IsIntensityAutomatic == true
            : code is >= 0 and <= 2 && plan.IntensityCode == code && plan.IsIntensityAutomatic == false);
    }

    private static string Operation(ActionStep step) =>
        step.Kind == AssistantActionKind.ClearIndividualTraining ? "individual_clear" : "individual_set";

    private static JsonElement Evidence(ActionStep step, IndividualTrainingRecord? plan, int? boundPlayerId)
    {
        var part = NormalizePart(step.Parameters.GetValueOrDefault("part"));
        var evidence = new Dictionary<string, object?>
        {
            ["operation"] = Operation(step), ["part"] = part, ["requestedPlayerId"] = step.TargetPlayerId,
            ["observedPlayerId"] = plan?.PlayerId, ["boundPlayerId"] = boundPlayerId,
            ["requestedValue"] = RequestedValue(step), ["actualValue"] = plan is null ? null : ExtractPartValue(plan, part)
        };
        if (part == Intensity)
        {
            // An automatic setting can still expose the underlying numeric level.
            evidence["intensityCode"] = plan?.IntensityCode;
            evidence["isIntensityAutomatic"] = plan?.IsIntensityAutomatic;
        }
        return JsonSerializer.SerializeToElement(evidence);
    }

    // The consolidated MCP normalizes role and intensity into part/value, while
    // raw batch items can still include the original native parameter names.
    private static bool ConsistentTarget(ActionStep step)
    {
        var fields = step.Parameters;
        var part = fields.GetValueOrDefault("part", Focus).Trim().ToLowerInvariant();
        if (part is not (Focus or Role or "position" or Oop or Intensity)) return false;
        var wanted = RequestedValue(step);
        if (string.IsNullOrWhiteSpace(wanted) || part == Intensity && wanted is not ("-1" or "0" or "1" or "2"))
            return false;

        bool Consistent(string key, bool allowed) =>
            !fields.TryGetValue(key, out var value) ||
            step.Kind == AssistantActionKind.ApplyIndividualTraining && allowed && MatchesChoiceLabel(value, wanted);

        return Consistent("additionalFocus", part == Focus) && Consistent("focus", part == Focus) &&
               Consistent("positionRoleFocus", part is Role or "position" or Oop) &&
               Consistent("intensityLevel", part == Intensity) && Consistent("value", true) &&
               (!fields.TryGetValue("phase", out var phase) ||
                step.Kind == AssistantActionKind.ApplyIndividualTraining && part is Role or "position" or Oop &&
                phase == (part == Oop ? "oop" : "ip"));
    }

    internal static bool VerifiedExistingBatchTarget(
        IReadOnlyList<ActionStep> steps, ActionStep step, JsonElement evidence, string actual)
    {
        // Each native receipt covers only one part. A later edit to the same
        // player does not re-verify the other parts of that player's plan.
        var players = new HashSet<int>();
        foreach (var item in steps)
        {
            if (item.Kind is not (AssistantActionKind.ApplyIndividualTraining or AssistantActionKind.ClearIndividualTraining) ||
                !item.RequiresOutsideMatch || item.RequiresDuringMatch || item.Parameters.ContainsKey("bindingPath") ||
                item.TargetPlayerId is not (> 0 and { } id) || !players.Add(id)) return false;
            if (!ConsistentTarget(item)) return false;
        }

        bool Text(string key, string expected) =>
            evidence.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() == expected;
        bool Player(JsonElement value) =>
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var id) && id == step.TargetPlayerId;

        var part = NormalizePart(step.Parameters.GetValueOrDefault("part"));
        var wanted = RequestedValue(step);
        if (!evidence.TryGetProperty("requestedPlayerId", out var target) || !Player(target) ||
            !evidence.TryGetProperty("observedPlayerId", out var observed) || !Player(observed) ||
            !evidence.TryGetProperty("boundPlayerId", out var bound) || bound.ValueKind != JsonValueKind.Null && !Player(bound) ||
            !Text("operation", Operation(step)) || !Text("part", part) ||
            !Text("requestedValue", wanted) || !Text("actualValue", actual))
            return false;

        if (part != Intensity)
            return step.Kind == AssistantActionKind.ClearIndividualTraining
                ? IsExplicitClearLabel(actual) : MatchesChoiceLabel(actual, wanted);

        if (!evidence.TryGetProperty("isIntensityAutomatic", out var auto) ||
            !evidence.TryGetProperty("intensityCode", out var code)) return false;
        if (wanted == "-1")
            return auto.ValueKind == JsonValueKind.True && actual == "Automatic" &&
                   (code.ValueKind == JsonValueKind.Null ||
                    code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var level) && level is >= -1 and <= 2);
        return auto.ValueKind == JsonValueKind.False && actual != "Automatic" &&
               code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var manual) && manual.ToString() == wanted;
    }

    public static GameActionApplyResult Unsubmitted(ActionStep step, string? before, int? boundPlayerId,
        bool unavailable, string diagnostic)
    {
        var part = NormalizePart(step.Parameters.GetValueOrDefault("part"));
        var expected = $"球员 #{step.TargetPlayerId} 的个人训练 {part}";
        var reason = unavailable
            ? $"{expected} 没有可选的「{RequestedValue(step)}」。请核对启用的完整名称。"
            : $"无法唯一核对{expected}的下拉菜单和选项。请通过 get_training 核对目标及当前值。";
        return new GameActionApplyResult
        {
            Submitted = false, ObservedStatus = VerificationStatus.Rejected, ReadbackBefore = before,
            Verification = unavailable ? "trainingChoiceUnavailable" : "trainingTargetNotBound",
            Evidence = Evidence(step, null, boundPlayerId), NextAction = "get_training",
            Message = $"未提交。{reason}{diagnostic}"
        };
    }

    public static GameActionApplyResult Verify(ActionStep step, IndividualTrainingRecord? plan, string? before,
        bool submitted, int? boundPlayerId = null, bool readOnly = false)
    {
        var part = NormalizePart(step.Parameters.GetValueOrDefault("part"));
        var actual = plan?.PlayerId == step.TargetPlayerId ? ExtractPartValue(plan, part) : null;
        var matched = MatchesStep(step, plan) && (boundPlayerId == step.TargetPlayerId ||
            boundPlayerId is null && (!submitted || part == Intensity));
        var already = matched && !submitted && !readOnly;
        var target = $"球员 #{step.TargetPlayerId} 的个人训练 {part}";
        return new GameActionApplyResult
        {
            Submitted = submitted, AlreadyConfigured = readOnly ? null : already,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = already ? $"{target} 已是「{actual}」，未重复提交。" :
                matched ? $"已回读确认{target}为「{actual}」。" :
                $"{target} 尚未确认，当前为「{(string.IsNullOrWhiteSpace(actual) ? "未读到" : actual)}」。请核对原提案，勿重复提交。",
            NextAction = matched ? null : "get_training",
            Evidence = Evidence(step, plan, boundPlayerId),
            ReadbackBefore = before, ReadbackAfter = actual
        };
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
