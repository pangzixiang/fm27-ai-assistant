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

        // A blank team sheet (e.g. after Quick Pick) does not free a tactic slot.
        var validCount = Math.Max(tactic.TacticCount, tactic.TacticSlots.Count(s => s.Valid));

        if (validCount < 3)
        {
            var emptySlot = tactic.TacticSlots.FirstOrDefault(s => !s.Valid && s.AvailabilityKnown)?.Slot;
            if (validCount > 0 && tactic.TacticSlots.Count > 0 && emptySlot is null)
                return (false, 0, "Empty tactic slot not confirmed. Read get_tactics before opening the wizard.");
            return (true, emptySlot ?? Math.Clamp(validCount + 1, 1, 3), null);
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
            SelectionPreserved(original, current) && original.ActiveSlot == current.ActiveSlot && !string.IsNullOrWhiteSpace(original.TacticName) &&
            original.TacticName == current.TacticName &&
            !string.IsNullOrWhiteSpace(original.InPossessionFormation) && original.InPossessionFormation == current.InPossessionFormation &&
            !string.IsNullOrWhiteSpace(original.OutOfPossessionFormation) && original.OutOfPossessionFormation == current.OutOfPossessionFormation;
    }

    public static bool HasSelection(TacticSnapshot tactic) =>
        tactic.Starters.Concat(tactic.Bench).Any(p => p.PlayerId > 0 || !string.IsNullOrWhiteSpace(p.PlayerName));

    // FM can remap positions when creating a new shape. Preserve XI and bench membership
    // separately. A repeated player, missing ID or a name without an ID is not proof.
    public static bool SelectionPreserved(TacticSnapshot before, TacticSnapshot after)
    {
        static bool SameGroup(List<TacticSlotSnapshot> left, List<TacticSlotSnapshot> right)
        {
            static int[] Ids(List<TacticSlotSnapshot> group) =>
                group.Where(p => p.PlayerId > 0).Select(p => p.PlayerId!.Value).OrderBy(id => id).ToArray();
            return Ids(left).SequenceEqual(Ids(right));
        }

        return ValidSelection(before) && ValidSelection(after) &&
            SameGroup(before.Starters, after.Starters) && SameGroup(before.Bench, after.Bench);
    }

    private static bool ValidSelection(TacticSnapshot tactic)
    {
        var ids = new HashSet<int>();
        var slots = new HashSet<int>();
        foreach (var player in tactic.Starters.Concat(tactic.Bench))
        {
            if (player.PlayerId is not > 0 && string.IsNullOrWhiteSpace(player.PlayerName)) continue;
            if (player.PlayerId is not > 0 || string.IsNullOrWhiteSpace(player.PlayerName) ||
                !ids.Add(player.PlayerId.Value) || !slots.Add(player.SlotIndex)) return false;
        }
        return true;
    }

    public static bool FullStartingEleven(TacticSnapshot tactic) =>
        tactic.Starters.Count == 11 && ValidSelection(tactic) &&
        tactic.Starters.All(p => p.SlotIndex is >= 0 and < 11 && p.PlayerId > 0);

    public static bool VerifyNewTacticCreated(GameSnapshot before, GameSnapshot after, bool wizardCompleted)
    {
        var original = before.Tactic;
        var current = after.Tactic;
        if (!before.Save.IsLoaded || !after.Save.IsLoaded || before.Save.SaveBranchKey != after.Save.SaveBranchKey ||
            string.IsNullOrWhiteSpace(before.CurrentDate) || before.CurrentDate != after.CurrentDate ||
            before.Match.IsDuringMatch || after.Match.IsDuringMatch || current.ActiveSlot is < 0 or > 2 ||
            string.IsNullOrWhiteSpace(current.InPossessionFormation) || string.IsNullOrWhiteSpace(current.OutOfPossessionFormation) ||
            !wizardCompleted) return false;
        if (original.TacticCount == 0 && !original.TacticSlots.Any(s => s.Valid))
            return current.TacticCount == 1 && current.ActiveSlot == 0;
        if (original.TacticCount is not (1 or 2) || current.TacticCount != original.TacticCount + 1) return false;
        static bool KnownSlots(TacticSnapshot t) =>
            t.TacticSlots.Select(s => s.Slot).SequenceEqual(new[] { 1, 2, 3 }) &&
            t.TacticSlots.Count(s => s.Valid) == t.TacticCount && t.TacticSlots.Any(s => s.Active && s.Valid) &&
            t.TacticSlots.All(s => s.AvailabilityKnown && s.Active == (s.Slot == t.ActiveSlot + 1));
        if (!KnownSlots(original) || !KnownSlots(current)) return false;
        for (var i = 0; i < 3; i++)
        {
            var oldSlot = original.TacticSlots[i];
            var newSlot = current.TacticSlots[i];
            if (i == current.ActiveSlot)
            {
                if (oldSlot.Valid || !newSlot.Valid || string.IsNullOrWhiteSpace(newSlot.Name)) return false;
            }
            else if (oldSlot.Valid != newSlot.Valid || oldSlot.Name != newSlot.Name) return false;
        }
        return true;
    }
}
