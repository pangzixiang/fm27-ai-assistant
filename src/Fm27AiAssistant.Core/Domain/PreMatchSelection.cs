using System.Text.Json;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Match selection uses zero-based slots and permanent player IDs, not row numbers.</summary>
public sealed record PreMatchSelection(IReadOnlyDictionary<int, int> Slots, IReadOnlyList<PlayerSnapshot> Squad)
{
    public const int SlotCount = 26; // XI + S1..S15
    public const string Repair = "用 get_tactics 和 get_squad 选未入选的健康球员，propose_tactic_change(operation=\"set_starter\", slot_index=原槽号, player_id=新球员ID, player_name=名单原名) 只换该席，回读后再提交。";

    public static bool MatchesName(PlayerSnapshot player, string name) =>
        !string.IsNullOrWhiteSpace(name) &&
        string.Equals(player.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase);

    public static string Identity(PlayerSnapshot player) =>
        $"{player.Name} (#{player.PlayerId})" + (string.IsNullOrWhiteSpace(player.Position) ? "" : $" · {player.Position}");

    /// <summary>The existing pick was confirmed against the live slot without sending a selection event.</summary>
    public static JsonElement ExistingSlotEvidence(int slotIndex, int requestedPlayerId, int observedPlayerId) =>
        JsonSerializer.SerializeToElement(new { slotIndex, requestedPlayerId, observedPlayerId });

    public bool UnsafeQuickPick => Squad.Count == 0 || Squad.Any(Unavailable);
    public static bool Unavailable(PlayerSnapshot p) => p.IsInjured || p.IsSuspended || p.IsIneligible;

    public IEnumerable<(int Slot, PlayerSnapshot Player)> Blockers()
    {
        foreach (var (slot, id) in Slots)
            if (id > 0 && Squad.FirstOrDefault(p => p.PlayerId == id) is { } player && Unavailable(player))
                yield return (slot, player);
    }

    public static string Describe(int slot, PlayerSnapshot player)
    {
        var reason = player.IsInjured ? "受伤" : player.IsSuspended ? "停赛" : "无参赛资格";
        return $"{(slot < 11 ? "首发" : "替补")} slot_index={slot} {player.Name} (#{player.PlayerId}) {reason}。";
    }

    public bool CanRemoveInjuredSub(string action, int slot, PlayerSnapshot player) =>
        action == "submit_team" && slot is >= 11 and < SlotCount && player.IsInjured &&
        Slots.TryGetValue(slot, out var id) && id > 0 && id == player.PlayerId &&
        Slots.Values.Distinct().Count() == Slots.Count;

    // FM may close the gap by moving later substitutes up one slot.
    public bool OnlyRemoved(int slot, IReadOnlyDictionary<int, int> after)
    {
        if (slot is < 11 or >= SlotCount || !Slots.TryGetValue(slot, out var id) ||
            after.Count != Slots.Count - 1 || after.Values.Contains(id)) return false;
        return Slots.All(pair => pair.Key == slot ||
            after.TryGetValue(pair.Key, out var same) && same == pair.Value ||
            pair.Key > slot && after.TryGetValue(pair.Key - 1, out var shifted) && shifted == pair.Value);
    }

    public static bool IsSelectionError(ActiveDialogSnapshot? dialog) =>
        dialog is { IsOpen: true, Buttons.Count: 1 } && string.IsNullOrWhiteSpace(dialog.SecondaryLabel) &&
        (dialog.Title.Contains("阵容选择") || dialog.Title.Contains("Team Selection", StringComparison.OrdinalIgnoreCase)) &&
        (dialog.Body.Contains("无法出场") || dialog.Body.Contains("不能出场") || dialog.Body.Contains("无法参赛") || dialog.Body.Contains("没有参赛资格") ||
         dialog.Body.Contains("cannot play", StringComparison.OrdinalIgnoreCase) ||
         dialog.Body.Contains("unavailable", StringComparison.OrdinalIgnoreCase));
}
