using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure rules for creating a NEW tactic through FM27's native Tactic Creator wizard.
/// A save that already owns a tactic in slot 1 may still create another tactic in an empty
/// slot 2 or 3; only a save with all 3 slots occupied must clear a slot first.
/// No game runtime dependency, so it is fully unit testable.
/// </summary>
public static class TacticCreationRules
{
    private static readonly string[] CreateNewTacticLabels =
    [
        "创建新战术",
        "新建战术",
        "Create New Tactic",
        "New Tactic",
        "Create Tactic"
    ];

    private static readonly Regex FormationPattern = new(@"\d-\d(-\d)+", RegexOptions.Compiled);

    /// <summary>
    /// Decides whether the Tactic Creator wizard may run, and which slot the new tactic will land in.
    /// </summary>
    public static (bool Allowed, int TargetSlot, string? RejectReason) CanCreateNewTacticInEmptySlot(TacticSnapshot? tactic)
    {
        if (tactic is null) return (true, 1, null);
        if (tactic.Starters.Count == 0 || string.IsNullOrWhiteSpace(tactic.InPossessionFormation)) return (true, 1, null);

        var validSlots = tactic.TacticSlots.Where(s => s.Valid).ToList();
        var validCount = tactic.TacticSlots.Count > 0 ? validSlots.Count : tactic.TacticCount;

        if (validCount < 3)
        {
            var emptySlot = tactic.TacticSlots.FirstOrDefault(s => !s.Valid)?.Slot ?? Math.Clamp(validCount + 1, 1, 3);
            return (true, emptySlot, null);
        }

        return (false, 0,
            "All 3 tactic slots are already occupied. Clear a slot with propose_tactic_change(operation=\"clear_slot\", slot=2|3) before creating a new tactic.");
    }

    /// <summary>True when the add-data menu item is the leaf "create new tactic" entry.</summary>
    public static bool IsCreateNewTacticMenuItem(string? label, bool hasChildren)
    {
        if (hasChildren) return false;
        if (string.IsNullOrWhiteSpace(label)) return false;
        var trimmed = label.Trim();
        foreach (var candidate in CreateNewTacticLabels)
        {
            if (trimmed.Equals(candidate, StringComparison.OrdinalIgnoreCase)) return true;
            if (trimmed.Contains(candidate, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>
    /// Matches a wanted wizard option against the labels FM27 actually offers.
    /// Returns -1 when nothing matches, so the caller can report the real options instead of
    /// silently picking option 0.
    /// </summary>
    public static int MatchWizardOptionIndex(IReadOnlyList<string> labels, string? wanted)
    {
        if (labels is null || labels.Count == 0) return -1;
        if (string.IsNullOrWhiteSpace(wanted)) return 0;
        var wantedTrimmed = wanted.Trim();

        var shape = FormationPattern.Match(wantedTrimmed);
        if (shape.Success)
        {
            // A named variant is a specific choice. Sharing a shape or a modifier
            // with another option cannot make that variant available in this phase.
            static string Normalize(string label) =>
                Regex.Replace(label.Trim().Replace("拉边", "拉开"), @"\s+", "").ToLowerInvariant();
            var wantedLabel = Normalize(wantedTrimmed);
            for (var i = 0; i < labels.Count; i++)
            {
                var label = labels[i] ?? string.Empty;
                if (Normalize(label) == wantedLabel) return i;
            }
            if (shape.Value == wantedTrimmed)
                for (var i = 0; i < labels.Count; i++)
                    if (FormationPattern.Match(labels[i] ?? string.Empty).Value == shape.Value) return i;
            return -1;
        }

        for (var i = 0; i < labels.Count; i++)
        {
            if (string.Equals((labels[i] ?? string.Empty).Trim(), wantedTrimmed, StringComparison.OrdinalIgnoreCase)) return i;
        }

        for (var i = 0; i < labels.Count; i++)
        {
            var label = (labels[i] ?? string.Empty).Trim();
            if (label.Length == 0) continue;
            if (label.Contains(wantedTrimmed, StringComparison.OrdinalIgnoreCase)) return i;
            if (label.Length >= 3 && wantedTrimmed.Contains(label, StringComparison.OrdinalIgnoreCase)) return i;
        }

        var tokens = wantedTrimmed
            .Split([' ', '\t', '/', '\\', '·', ',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 0)
            .ToList();
        if (tokens.Count == 0) return -1;

        var best = -1;
        var bestScore = 0;
        for (var i = 0; i < labels.Count; i++)
        {
            var label = (labels[i] ?? string.Empty).Trim();
            if (label.Length == 0) continue;
            var score = tokens.Count(t => label.Contains(t, StringComparison.OrdinalIgnoreCase));
            if (score > bestScore)
            {
                bestScore = score;
                best = i;
            }
        }

        return bestScore > 0 ? best : -1;
    }

    // The recommended tab alone cannot prove a formation is unavailable.
    public static bool IsUnavailableWizardOption(int stage, string wanted, IReadOnlyList<string> labels, bool switchedToAll)
    {
        if (string.IsNullOrWhiteSpace(wanted) || labels.Count < 2 || labels.Any(string.IsNullOrWhiteSpace) ||
            MatchWizardOptionIndex(labels, wanted) >= 0) return false;
        return stage switch
        {
            0 => labels.All(label => !FormationPattern.IsMatch(label)),
            1 or 2 => switchedToAll && labels.Count > 3 && labels.All(FormationPattern.IsMatch),
            _ => false
        };
    }

    /// <summary>Only a known empty slot and unchanged, complete tactics can prove cancellation.</summary>
    public static bool VerifyWizardCancellation(GameSnapshot before, GameSnapshot after)
    {
        var original = before.Tactic;
        var current = after.Tactic;
        return before.Save.IsLoaded && before.Save.SaveBranchKey == after.Save.SaveBranchKey &&
            !string.IsNullOrWhiteSpace(before.CurrentDate) && before.CurrentDate == after.CurrentDate &&
            before.CanApplyWrites && after.CanApplyWrites && !before.Match.IsDuringMatch && !after.Match.IsDuringMatch &&
            original.TacticCount is 1 or 2 && original.TacticCount == current.TacticCount &&
            original.TacticSlots.Count == 3 && original.TacticSlots.Count(s => s.Valid) == original.TacticCount &&
            original.TacticSlots.Select(s => s.Slot).SequenceEqual(new[] { 1, 2, 3 }) &&
            original.TacticSlots.All(s => s.AvailabilityKnown && s.Active == (s.Slot == original.ActiveSlot + 1)) &&
            original.TacticSlots.Any(s => s.Active && s.Valid) && original.TacticSlots.SequenceEqual(current.TacticSlots) &&
            original.ActiveSlot == current.ActiveSlot && !string.IsNullOrWhiteSpace(original.TacticName) &&
            original.TacticName == current.TacticName &&
            !string.IsNullOrWhiteSpace(original.InPossessionFormation) && original.InPossessionFormation == current.InPossessionFormation &&
            !string.IsNullOrWhiteSpace(original.OutOfPossessionFormation) && original.OutOfPossessionFormation == current.OutOfPossessionFormation;
    }

    /// <summary>Verifies that a new tactic really landed in a previously empty slot.</summary>
    public static bool VerifyNewTacticCreated(int beforeValidCount, int afterValidCount, bool wizardCompleted,
        bool hasTacticNow, bool runQuickPick, int namedStarters)
    {
        if (beforeValidCount > 0)
            return wizardCompleted && afterValidCount > beforeValidCount && (!runQuickPick || namedStarters >= 11);

        return hasTacticNow && (!runQuickPick || namedStarters >= 11);
    }
}
