using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using FM.UI;
using SI.Bindable;
using SI.Core;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class GameActionExecutor
{
    // ------------------------------------------------------------------ Shared V101 helpers

    internal static bool ConfirmVisibleDialog(string? expectedType = null)
    {
        try
        {
            var manager = DialogManager.Instance;
            if (manager?.m_isDialogVisible != true || manager.m_currentDialog?.Value is not { } data) return false;
            if (!string.IsNullOrWhiteSpace(expectedType) &&
                !string.Equals(data.Type, expectedType, StringComparison.OrdinalIgnoreCase))
                return false;
            FMDialogHandler.Instance?.PressPrimaryButton(null);
            return true;
        }
        catch { return false; }
    }

    internal static (int? PlayerId, string? PlayerName) ResolveSquadPlayer(string query)
    {
        var trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length == 0) return (null, null);

        var listVal = BindingAccess.TryGetValue("Human.Team.Players");
        if (listVal is null)
        {
            BindingAccess.TryBindPath("Human.Team.Players");
            listVal = BindingAccess.TryGetValue("Human.Team.Players");
        }
        var entries = BindingAccess.TryGetValueList(listVal);
        if (entries is null || entries.Count == 0) return (null, null);

        var tempRoot = NativeUiTableHelper.NextTempRoot("resolveplayer");
        var isId = int.TryParse(trimmed, out var wantedId) && wantedId > 0;
        var dummy = false;
        (int? Id, string? Name) partial = (null, null);

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry is null || entry.IsNull) continue;
            if (!NativeUiTableHelper.TryBindAndReadTempProps(entry, $"{tempRoot}.{i}", ["Name", "UniqueId"], out var fields, ref dummy))
                continue;
            var name = fields.GetValueOrDefault("Name", string.Empty);
            if (!int.TryParse(fields.GetValueOrDefault("UniqueId"), out var pid)) continue;
            if (isId && pid == wantedId) return (pid, name);
            if (!isId && name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) return (pid, name);
            if (!isId && partial.Id is null && name.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                partial = (pid, name);
        }
        return partial;
    }

    internal static bool TickPlayerInCheckableTable(int playerId, string? ancestorName = null)
    {
        var tables = NativeUiTableHelper.FindCheckableTables(ancestorName);
        if (tables.Count == 0 && !string.IsNullOrEmpty(ancestorName))
            tables = NativeUiTableHelper.FindCheckableTables(null);
        var tempRoot = NativeUiTableHelper.NextTempRoot("tickplayer");
        var dummy = false;

        foreach (var table in tables)
        {
            var selection = table.ListElement?.SelectionInternal;
            if (selection is null) continue;
            var targetIndex = -1;
            for (var i = 0; i < table.ItemCount; i++)
            {
                TypedValue? item;
                try { item = table.GetItemFromView(i)?.TryCast<TypedValue>(); }
                catch { continue; }
                if (item is null || item.IsNull) continue;
                if (!NativeUiTableHelper.TryBindAndReadTempProps(item, $"{tempRoot}.{i}", ["UniqueId", "Player.UniqueId"], out var fields, ref dummy))
                    continue;
                var uid = fields.GetValueOrDefault("UniqueId");
                if (string.IsNullOrWhiteSpace(uid)) uid = fields.GetValueOrDefault("Player.UniqueId");
                if (int.TryParse(uid, out var pid) && pid == playerId)
                {
                    targetIndex = i;
                    break;
                }
            }
            if (targetIndex < 0) continue;

            for (var i = 0; i < table.ItemCount; i++)
            {
                if (i == targetIndex) continue;
                try { if (selection.Contains(i)) selection.SetSelected(i, false); }
                catch { }
            }
            try
            {
                if (!selection.Contains(targetIndex)) selection.SetSelected(targetIndex, true);
                return selection.Contains(targetIndex);
            }
            catch { return false; }
        }
        return false;
    }

    internal static bool PressEnabledButtonByEvent(string eventSubstring, string? pageGuid = null)
    {
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e) || !e.enabledInHierarchy) continue;
            foreach (var (_, list) in NativeUiTableHelper.EnumerateEventLists(e))
            {
                if (list.Events is null) continue;
                for (var i = 0; i < list.Events.Length; i++)
                {
                    var ctx = list.Events[i];
                    if (ctx is null || !NativeUiTableHelper.EventMatches(ctx, eventSubstring)) continue;
                    if (!string.IsNullOrWhiteSpace(pageGuid) &&
                        !string.Equals(NativeUiTableHelper.ReadEventPageGuid(ctx), pageGuid, StringComparison.OrdinalIgnoreCase))
                        continue;
                    return NativeUiTableHelper.PressControlEventList(e, list);
                }
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ 1. Set Piece Takers

    private static async Task<GameActionApplyResult> ExecuteManageSetPieceTakersAsync(ActionStep step, CancellationToken ct)
    {
        var kind = step.Parameters.GetValueOrDefault("kind", string.Empty).Trim().ToLowerInvariant();
        var side = step.Parameters.GetValueOrDefault("side", string.Empty).Trim().ToLowerInvariant();
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var player = step.Parameters.GetValueOrDefault("player", string.Empty).Trim();
        var expectedCurrent = step.Parameters.GetValueOrDefault("expectedCurrent", string.Empty).Trim();
        int? fromOrder = int.TryParse(step.Parameters.GetValueOrDefault("fromOrder"), out var fo) ? fo : null;
        int? toOrder = int.TryParse(step.Parameters.GetValueOrDefault("toOrder"), out var to) ? to : null;

        var nav = await NativeScreenNavigation.OpenSetPiecesAsync("set_piece_takers", kind, openTakers: true, ct);
        if (!nav.Navigated) return Failed(nav.Message);

        var beforeSnap = await ReadSetPieceTakersSettledAsync(kind, ct);
        if (!beforeSnap.IsOpen || !string.Equals(beforeSnap.ActiveKind, kind, StringComparison.OrdinalIgnoreCase))
            return Failed("主罚名单未打开或定位球类型已变，请重新读取。");
        var beforeSide = beforeSnap.Sides.FirstOrDefault(s => s.Side == side)?.Takers ?? new List<SetPieceTakerItemSnapshot>();
        var beforeText = string.Join(", ", beforeSide.Select(t => $"{t.Order}. {t.Name}"));

        if (operation == "add")
        {
            var resolved = await MainThreadDispatcher.RunAsync(() => ResolveSquadPlayer(player), ct);
            if (resolved.PlayerId is not { } pid || string.IsNullOrWhiteSpace(resolved.PlayerName))
                return Failed($"未在阵容中找到球员「{player}」。", beforeText);
            if (beforeSide.Any(t => t.PlayerId == pid || t.Name.Equals(resolved.PlayerName, StringComparison.OrdinalIgnoreCase)))
                return Failed($"{resolved.PlayerName} 已在 {kind} ({side}) 主罚者列表中。", beforeText);

            var ticked = await MainThreadDispatcher.RunAsync(() => TickPlayerInCheckableTable(pid), ct);
            if (!ticked) return Failed($"未在主罚者候选表中找到 {resolved.PlayerName}。", beforeText);

            var addEvent = side == "right" ? "EventFmxAddSetPieceRightFooter" : "EventFmxAddSetPieceLeftFooter";
            var pressed = false;
            for (var i = 0; i < 12 && !pressed; i++)
            {
                await Task.Delay(250, ct);
                pressed = await MainThreadDispatcher.RunAsync(() => PressEnabledButtonByEvent(addEvent), ct);
            }
            if (!pressed) return Failed($"添加按钮（{addEvent}）不可用，游戏不允许将 {resolved.PlayerName} 加入该侧。", beforeText);

            SetPieceTakersSnapshot afterAdd = beforeSnap;
            var added = false;
            for (var i = 0; i < 16; i++)
            {
                await Task.Delay(300, ct);
                afterAdd = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadSetPieceTakers(kind, out _), ct);
                var list = afterAdd.Sides.FirstOrDefault(s => s.Side == side)?.Takers ?? new List<SetPieceTakerItemSnapshot>();
                if (list.Any(t => t.PlayerId == pid || t.Name.Equals(resolved.PlayerName, StringComparison.OrdinalIgnoreCase)))
                {
                    added = true;
                    break;
                }
            }
            if (!added) return new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.Unverified,
                Message = $"已点击添加 {resolved.PlayerName}，但回读列表尚未出现。", ReadbackBefore = beforeText
            };

            if (toOrder is { } targetPos)
            {
                var afterList = afterAdd.Sides.FirstOrDefault(s => s.Side == side)?.Takers ?? new List<SetPieceTakerItemSnapshot>();
                var currentIdx = afterList.FindIndex(t => t.PlayerId == pid || t.Name.Equals(resolved.PlayerName, StringComparison.OrdinalIgnoreCase));
                var targetIdx = Math.Clamp(targetPos - 1, 0, Math.Max(0, afterList.Count - 1));
                if (currentIdx >= 0 && currentIdx != targetIdx)
                {
                    await MainThreadDispatcher.RunAsync(() => MoveSetPieceTakerOnMainThread(side, currentIdx, targetIdx), ct);
                    await Task.Delay(700, ct);
                }
            }
            return await ReadbackSetPieceTakersAsync(step, beforeText, submitted: true, ct);
        }

        // move or remove
        var matchIdx = FindTakerIndex(beforeSide, player, fromOrder);
        if (matchIdx < 0) return Failed($"在 {kind} ({side}) 主罚者列表中未找到目标球员（{player} / #{fromOrder}）。", beforeText);
        var targetTaker = beforeSide[matchIdx];
        if (operation == "move" && (!IsExpectedTaker(targetTaker, step) ||
            beforeSide.Count(item => IsExpectedTaker(item, step)) != 1))
            return new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.Stale,
                Message = "主罚者身份或顺序已变化，请重新读取名单。", ReadbackBefore = beforeText
            };

        if (operation == "remove")
        {
            if (!targetTaker.Name.Equals(expectedCurrent, StringComparison.OrdinalIgnoreCase))
                return new GameActionApplyResult
                {
                    Submitted = false, ObservedStatus = VerificationStatus.Stale,
                    Message = $"主罚者列表已变化：当前第 {matchIdx + 1} 位是 {targetTaker.Name}，与预期 {expectedCurrent} 不一致。",
                    ReadbackBefore = beforeText
                };
            var removed = await MainThreadDispatcher.RunAsync(() => RemoveSetPieceTakerOnMainThread(side, matchIdx), ct);
            if (!removed) return Failed("未找到对应的定位球主罚者表格。", beforeText);
            await Task.Delay(700, ct);
            return await ReadbackSetPieceTakersAsync(step, beforeText, submitted: true, ct);
        }

        if (operation == "move")
        {
            if (toOrder is not { } targetOrder || targetOrder < 1 || targetOrder > beforeSide.Count)
                return Failed($"to_order 须在 1–{beforeSide.Count} 之间。", beforeText);
            var targetIdx = targetOrder - 1;
            if (targetIdx == matchIdx)
                return ExistingSetPieceOrCoach.CheckSetPieceOrder(step, beforeSnap, await ReadSetPieceTakersSettledAsync(kind, ct));
            var moved = await MainThreadDispatcher.RunAsync(() => MoveSetPieceTakerOnMainThread(side, matchIdx, targetIdx), ct);
            if (!moved) return Failed("未找到对应的定位球主罚者表格。", beforeText);
            await Task.Delay(700, ct);
            return await ReadbackSetPieceTakersAsync(step, beforeText, submitted: true, ct);
        }

        return Failed($"不支持的定位球主罚者操作：{operation}", beforeText);
    }

    private static async Task<SetPieceTakersSnapshot> ReadSetPieceTakersSettledAsync(string kind, CancellationToken ct)
    {
        var (snap, warming) = await MainThreadDispatcher.RunAsync(() =>
        {
            var snapshot = NativeV101Readers.ReadSetPieceTakers(kind, out var newlyBound);
            return (snapshot, newlyBound);
        }, ct);
        if (!warming && snap.IsOpen && snap.Sides.Count == 2 && snap.Sides.All(s => s.Takers.Count > 0)) return snap;
        await Task.Delay(260, ct);
        return await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadSetPieceTakers(kind, out _), ct);
    }

    private static StreamedTable? FindSetPieceTakerTableOnMainThread(string side)
    {
        var elements = NativeUiTableHelper.AllElements();
        var tables = NativeUiTableHelper.FindStreamedTablesByEvent("SetPieceTakerMove", elements);
        if (tables.Count == 0) return null;
        var wantedSide = side == "right" ? "1" : "0";
        var tempRoot = NativeUiTableHelper.NextTempRoot("sptbl");
        var dummy = false;
        var idx = 0;

        foreach (var (_, table, viewIndex) in NativeUiTableHelper.LaidRows(elements))
        {
            var matchedTable = tables.FirstOrDefault(t => t.Pointer == table.Pointer);
            if (matchedTable is null) continue;
            TypedValue? item;
            try { item = table.GetItemFromView(viewIndex)?.TryCast<TypedValue>(); }
            catch { continue; }
            if (item is null || item.IsNull) continue;
            if (NativeUiTableHelper.TryBindAndReadTempProps(item, $"{tempRoot}.{idx++}", ["SetPieceSide"], out var fields, ref dummy) &&
                fields.GetValueOrDefault("SetPieceSide") == wantedSide)
                return matchedTable;
        }
        return side == "right" ? tables.FirstOrDefault() : tables.LastOrDefault();
    }

    private static bool MoveSetPieceTakerOnMainThread(string side, int from, int to)
    {
        var table = FindSetPieceTakerTableOnMainThread(side);
        if (table is null) return false;
        try { table.OnMoveItemInternal(from, to); return true; }
        catch { return false; }
    }

    private static bool RemoveSetPieceTakerOnMainThread(string side, int index)
    {
        var table = FindSetPieceTakerTableOnMainThread(side);
        if (table is null) return false;
        try { table.OnRemoveItemInternal(index); return true; }
        catch { return false; }
    }

    private static bool IsExpectedTaker(SetPieceTakerItemSnapshot taker, ActionStep step)
    {
        var player = step.Parameters.GetValueOrDefault("player", string.Empty).Trim();
        if (step.Parameters.TryGetValue("takerId", out var id) && taker.PlayerId?.ToString() != id) return false;
        return player.Length > 0 && (taker.Name.Equals(player, StringComparison.OrdinalIgnoreCase) ||
            taker.PlayerId?.ToString() == player);
    }

    private static async Task<GameActionApplyResult> ReadbackSetPieceTakersAsync(
        ActionStep step, string? beforeText, bool submitted, CancellationToken ct)
    {
        var kind = step.Parameters.GetValueOrDefault("kind", string.Empty);
        var side = step.Parameters.GetValueOrDefault("side", string.Empty);
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty);
        var player = step.Parameters.GetValueOrDefault("player", string.Empty);
        var expectedCurrent = step.Parameters.GetValueOrDefault("expectedCurrent", string.Empty);
        int? toOrder = int.TryParse(step.Parameters.GetValueOrDefault("toOrder"), out var to) ? to : null;

        var afterSnap = await ReadSetPieceTakersSettledAsync(kind, ct);
        if (!afterSnap.IsOpen || !string.Equals(afterSnap.ActiveKind, kind, StringComparison.OrdinalIgnoreCase))
            return new GameActionApplyResult { Submitted = submitted, ObservedStatus = VerificationStatus.Unverified, Message = "定位球主罚者列表已关闭或类型已变，无法回读。", ReadbackBefore = beforeText };

        var list = afterSnap.Sides.FirstOrDefault(s => s.Side == side)?.Takers ?? new List<SetPieceTakerItemSnapshot>();
        var afterText = string.Join(", ", list.Select(t => $"{t.Order}. {t.Name}"));
        var matched = operation switch
        {
            "add" => list.Any(t => MatchesPlayer(t.Name, t.PlayerId, player)),
            "remove" => !list.Any(t => MatchesPlayer(t.Name, t.PlayerId, expectedCurrent)),
            "move" when toOrder is { } pos && pos >= 1 && pos <= list.Count =>
                list[pos - 1].Order == pos && IsExpectedTaker(list[pos - 1], step),
            _ => false
        };

        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched ? $"定位球主罚者回读确认：{afterText}" : $"定位球主罚者当前为：{afterText}",
            ReadbackBefore = beforeText,
            ReadbackAfter = afterText
        };
    }

    // ------------------------------------------------------------------ 2. Penalties

    private static async Task<GameActionApplyResult> ExecuteManagePenaltiesAsync(ActionStep step, CancellationToken ct)
    {
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var nav = await NativeScreenNavigation.NavigateAsync("penalties", null, ct);
        if (!nav.Navigated) return Failed(nav.Message);

        var beforeSnap = await ReadPenaltiesSettledAsync(ct);
        if (!beforeSnap.IsOpen) return Failed("点球页面未就绪。");

        if (operation == "set_rule")
        {
            var rule = step.Parameters.GetValueOrDefault("rule", string.Empty).Trim().ToLowerInvariant();
            if (!bool.TryParse(step.Parameters.GetValueOrDefault("enabled"), out var wanted))
                return Failed("缺少有效的点球规则开关值。");
            var binding = rule switch
            {
                "allow_two_goals" => "setpiece.PenaltyAllowTwoGoalsScorers",
                "change_already_taken" => "setpiece.PenaltyChangeAlreadyTaken",
                "change_if_missed" => "setpiece.PenaltyChangeIfMissed",
                _ => string.Empty
            };
            if (binding.Length == 0) return Failed($"未知点球规则：{rule}");
            var beforeRule = beforeSnap.Rules.FirstOrDefault(r => r.Key == rule);
            var beforeText = beforeRule is null ? null : $"{rule}={(beforeRule.Enabled ? "on" : "off")}";

            var clicked = await MainThreadDispatcher.RunAsync(() =>
            {
                var box = FindPenaltyRuleOnMainThread(binding);
                if (box is null) return (bool?)null;
                if (box.value == wanted) return false;
                box.SimulateCheckboxClick();
                return true;
            }, ct);
            if (clicked is null) return Failed($"未在点球页面找到唯一可用的规则开关 {rule}。", beforeText);
            if (clicked == false)
            {
                var after = await ReadPenaltiesSettledAsync(ct);
                // The general reader defaults unreadable checkboxes to false. Confirm the live value independently.
                if (!await MainThreadDispatcher.RunAsync(() => FindPenaltyRuleOnMainThread(binding)?.value == wanted, ct))
                    return Failed($"点球规则开关 {rule} 已变化或无法确认。", beforeText);
                return ExistingSetPieceOrCoach.CheckRule(step, beforeSnap, after);
            }

            await Task.Delay(500, ct);
            return await ReadbackPenaltiesAsync(step, beforeText, submitted: true, ct);
        }

        var beforeTextTakers = string.Join(", ", beforeSnap.Takers.Select(t => $"{t.Order}. {t.Name}"));
        var player = step.Parameters.GetValueOrDefault("player", string.Empty).Trim();
        var expectedCurrent = step.Parameters.GetValueOrDefault("expectedCurrent", string.Empty).Trim();
        int? fromOrder = int.TryParse(step.Parameters.GetValueOrDefault("fromOrder"), out var fo) ? fo : null;
        int? toOrder = int.TryParse(step.Parameters.GetValueOrDefault("toOrder"), out var to) ? to : null;

        if (operation == "add")
        {
            var resolved = await MainThreadDispatcher.RunAsync(() => ResolveSquadPlayer(player), ct);
            if (resolved.PlayerId is not { } pid || string.IsNullOrWhiteSpace(resolved.PlayerName))
                return Failed($"未在阵容中找到球员「{player}」。", beforeTextTakers);
            if (beforeSnap.Takers.Any(t => t.PlayerId == pid || t.Name.Equals(resolved.PlayerName, StringComparison.OrdinalIgnoreCase)))
                return Failed($"{resolved.PlayerName} 已在点球主罚者列表中。", beforeTextTakers);

            var ticked = await MainThreadDispatcher.RunAsync(() => TickPlayerInCheckableTable(pid), ct);
            if (!ticked) return Failed($"未在点球候选表中找到 {resolved.PlayerName}。", beforeTextTakers);

            var pressed = false;
            for (var i = 0; i < 12 && !pressed; i++)
            {
                await Task.Delay(250, ct);
                pressed = await MainThreadDispatcher.RunAsync(() => PressEnabledButtonByEvent("EventFmxAddPenaltyTakersToArea"), ct);
            }
            if (!pressed) return Failed("点球添加按钮不可用。", beforeTextTakers);

            PenaltiesSnapshot afterAdd = beforeSnap;
            var added = false;
            for (var i = 0; i < 16; i++)
            {
                await Task.Delay(300, ct);
                afterAdd = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadPenalties(out _), ct);
                if (afterAdd.Takers.Any(t => t.PlayerId == pid || t.Name.Equals(resolved.PlayerName, StringComparison.OrdinalIgnoreCase)))
                {
                    added = true;
                    break;
                }
            }
            if (!added) return new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.Unverified,
                Message = $"已点击添加 {resolved.PlayerName}，但点球列表尚未回读到该球员。", ReadbackBefore = beforeTextTakers
            };

            if (toOrder is { } targetPos)
            {
                var currentIdx = afterAdd.Takers.FindIndex(t => t.PlayerId == pid || t.Name.Equals(resolved.PlayerName, StringComparison.OrdinalIgnoreCase));
                var targetIdx = Math.Clamp(targetPos - 1, 0, Math.Max(0, afterAdd.Takers.Count - 1));
                if (currentIdx >= 0 && currentIdx != targetIdx)
                {
                    await MainThreadDispatcher.RunAsync(() => MovePenaltyTakerOnMainThread(currentIdx, targetIdx), ct);
                    await Task.Delay(700, ct);
                }
            }
            return await ReadbackPenaltiesAsync(step, beforeTextTakers, submitted: true, ct);
        }

        var matchIdx = FindPenaltyIndex(beforeSnap.Takers, player, fromOrder);
        if (matchIdx < 0) return Failed($"点球列表中未找到目标球员（{player} / #{fromOrder}）。", beforeTextTakers);
        var targetTaker = beforeSnap.Takers[matchIdx];

        if (operation == "remove")
        {
            if (!targetTaker.Name.Equals(expectedCurrent, StringComparison.OrdinalIgnoreCase))
                return new GameActionApplyResult
                {
                    Submitted = false, ObservedStatus = VerificationStatus.Stale,
                    Message = $"点球列表已变化：当前第 {matchIdx + 1} 位是 {targetTaker.Name}，不是 {expectedCurrent}。",
                    ReadbackBefore = beforeTextTakers
                };
            var removed = await MainThreadDispatcher.RunAsync(() => RemovePenaltyTakerOnMainThread(matchIdx), ct);
            if (!removed) return Failed("未找到点球主罚者表格。", beforeTextTakers);
            await Task.Delay(700, ct);
            return await ReadbackPenaltiesAsync(step, beforeTextTakers, submitted: true, ct);
        }

        if (operation == "move")
        {
            if (toOrder is not { } targetOrder || targetOrder < 1 || targetOrder > beforeSnap.Takers.Count)
                return Failed($"to_order 须在 1–{beforeSnap.Takers.Count} 之间。", beforeTextTakers);
            var targetIdx = targetOrder - 1;
            if (targetIdx == matchIdx)
                return ExistingSetPieceOrCoach.CheckPenaltyOrder(step, beforeSnap, await ReadPenaltiesSettledAsync(ct));
            var moved = await MainThreadDispatcher.RunAsync(() => MovePenaltyTakerOnMainThread(matchIdx, targetIdx), ct);
            if (!moved) return Failed("未找到点球主罚者表格。", beforeTextTakers);
            await Task.Delay(700, ct);
            return await ReadbackPenaltiesAsync(step, beforeTextTakers, submitted: true, ct);
        }

        return Failed($"不支持的点球操作：{operation}");
    }

    private static SICheckBox? FindPenaltyRuleOnMainThread(string binding)
    {
        SICheckBox? found = null;
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e) || e.TryCast<SICheckBox>() is not { } box) continue;
            string path;
            try { path = box.SelectionBinding?.Path ?? string.Empty; }
            catch { continue; }
            if (!string.Equals(path, binding, StringComparison.OrdinalIgnoreCase)) continue;
            if (found is not null || !box.enabledInHierarchy) return null;
            found = box;
        }
        return found;
    }

    private static async Task<PenaltiesSnapshot> ReadPenaltiesSettledAsync(CancellationToken ct)
    {
        var snap = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadPenalties(out _), ct);
        await Task.Delay(250, ct);
        return await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadPenalties(out _), ct);
    }

    private static bool MovePenaltyTakerOnMainThread(int from, int to)
    {
        var table = NativeUiTableHelper.FindStreamedTablesByEvent("PenaltyCandidatesMove").FirstOrDefault();
        if (table is null) return false;
        try { table.OnMoveItemInternal(from, to); return true; }
        catch { return false; }
    }

    private static bool RemovePenaltyTakerOnMainThread(int index)
    {
        var table = NativeUiTableHelper.FindStreamedTablesByEvent("PenaltyCandidatesMove").FirstOrDefault();
        if (table is null) return false;
        try { table.OnRemoveItemInternal(index); return true; }
        catch { return false; }
    }

    private static async Task<GameActionApplyResult> ReadbackPenaltiesAsync(
        ActionStep step, string? beforeText, bool submitted, CancellationToken ct)
    {
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var snap = await ReadPenaltiesSettledAsync(ct);
        if (!snap.IsOpen)
            return new GameActionApplyResult { Submitted = submitted, ObservedStatus = VerificationStatus.Unverified, Message = "点球页面未打开，无法回读。", ReadbackBefore = beforeText };

        if (operation == "set_rule")
        {
            var rule = step.Parameters.GetValueOrDefault("rule", string.Empty);
            var wanted = string.Equals(step.Parameters.GetValueOrDefault("enabled"), "true", StringComparison.OrdinalIgnoreCase);
            var actual = snap.Rules.FirstOrDefault(r => r.Key == rule);
            var matched = actual is not null && actual.Enabled == wanted;
            var afterText = actual is null ? "未读到" : $"{rule}={(actual.Enabled ? "on" : "off")}";
            return new GameActionApplyResult
            {
                Submitted = submitted,
                ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = matched ? $"点球规则回读确认：{afterText}" : $"点球规则当前为：{afterText}",
                ReadbackBefore = beforeText, ReadbackAfter = afterText
            };
        }

        var player = step.Parameters.GetValueOrDefault("player", string.Empty);
        var expectedCurrent = step.Parameters.GetValueOrDefault("expectedCurrent", string.Empty);
        int? toOrder = int.TryParse(step.Parameters.GetValueOrDefault("toOrder"), out var to) ? to : null;
        var afterList = string.Join(", ", snap.Takers.Select(t => $"{t.Order}. {t.Name}"));
        var ok = operation switch
        {
            "add" => snap.Takers.Any(t => MatchesPlayer(t.Name, t.PlayerId, player)),
            "remove" => !snap.Takers.Any(t => MatchesPlayer(t.Name, t.PlayerId, expectedCurrent)),
            "move" when toOrder is { } pos && pos >= 1 && pos <= snap.Takers.Count =>
                string.IsNullOrWhiteSpace(player) || MatchesPlayer(snap.Takers[pos - 1].Name, snap.Takers[pos - 1].PlayerId, player),
            _ => false
        };
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = ok ? $"点球主罚者回读确认：{afterList}" : $"点球主罚者当前为：{afterList}",
            ReadbackBefore = beforeText, ReadbackAfter = afterList
        };
    }

    // ------------------------------------------------------------------ 3. Captains & Stand-Ins

    private static async Task<GameActionApplyResult> ExecuteManageCaptainsAsync(ActionStep step, CancellationToken ct)
    {
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var player = step.Parameters.GetValueOrDefault("player", string.Empty).Trim();
        var expectedCurrent = step.Parameters.GetValueOrDefault("expectedCurrent", string.Empty).Trim();

        var nav = await NativeScreenNavigation.NavigateAsync("captains", null, ct);
        if (!nav.Navigated) return Failed(nav.Message);

        var beforeSnap = await ReadCaptainsSettledAsync(ct);

        if (operation is "set_captain" or "set_vice_captain")
        {
            var isCaptain = operation == "set_captain";
            var beforeName = isCaptain ? beforeSnap.CaptainName : beforeSnap.ViceCaptainName;
            var wantedName = int.TryParse(player, out _)
                ? await MainThreadDispatcher.RunAsync(() => ResolveSquadPlayer(player).PlayerName ?? player, ct)
                : CaptainChoiceRules.Name(player);
            if (PlayerNameMatching.MatchesExact(beforeName, wantedName))
                return ExistingSetPieceOrCoach.CheckCaptain(step, beforeSnap, await ReadCaptainsSettledAsync(ct));
            var sourceSuffix = isCaptain ? ".ChangeCaptain" : ".ChangeViceCaptain";

            var waitingForChoices = await MainThreadDispatcher.RunAsync(() =>
            {
                var dropdown = NativeV101Readers.FindCaptainDropdown(sourceSuffix);
                if (dropdown is not { enabledInHierarchy: true } || dropdown.m_choices is { Count: > 0 }) return false;
                dropdown.ShowDropdown();
                return true;
            }, ct);
            for (var i = 0; waitingForChoices && i < 12; i++)
            {
                await Task.Delay(150, ct);
                waitingForChoices = await MainThreadDispatcher.RunAsync(() =>
                    NativeV101Readers.FindCaptainDropdown(sourceSuffix)?.m_choices is not { Count: > 0 }, ct);
            }
            var selected = await MainThreadDispatcher.RunAsync(() => SelectCaptainDropdownOnMainThread(sourceSuffix, wantedName), ct);
            if (!selected.Ok) return Failed(selected.Error ?? "无法选择该队长人选。", beforeName);

            var binding = isCaptain ? "Human.Team.Captain.Name" : "Human.Team.ViceCaptain.Name";
            // Confirm "Are you sure..." dialog if it pops up.
            for (var i = 0; i < 20; i++)
            {
                await Task.Delay(250, ct);
                if (await MainThreadDispatcher.RunAsync(() => ConfirmVisibleDialog(), ct)) break;
                var currentName = await MainThreadDispatcher.RunAsync(() => BindingAccess.TryReadString(binding), ct);
                if (string.Equals(currentName, selected.PickedName, StringComparison.OrdinalIgnoreCase)) break;
            }

            // Wait for global captain binding to update.
            for (var i = 0; i < 20; i++)
            {
                var currentName = await MainThreadDispatcher.RunAsync(() => BindingAccess.TryReadString(binding), ct);
                if (string.Equals(currentName, selected.PickedName, StringComparison.OrdinalIgnoreCase)) break;
                await Task.Delay(250, ct);
            }

            // Acknowledge assistant follow-up if present (SpeakToAction with Event == 31).
            await Task.Delay(300, ct);
            await MainThreadDispatcher.RunAsync(TryAcknowledgeSpeakToOnMainThread, ct);

            return await ReadbackCaptainsAsync(step, beforeName, selected.PickedName, submitted: true, ct);
        }

        var beforeStandIns = string.Join(", ", beforeSnap.StandIns.Select(s => $"{s.Rank}. {s.Name}"));
        if (operation == "quick_pick_standins")
        {
            var pressed = await MainThreadDispatcher.RunAsync(() =>
                PressEnabledButtonByEvent("EventFmxCaptainQuickPick", NativeV101Readers.CaptainsPageGuid), ct);
            if (!pressed) return Failed("快速选择顺位队长按钮当前不可用（列表可能已满）。", beforeStandIns);
            await Task.Delay(800, ct);
            return await ReadbackCaptainsAsync(step, beforeStandIns, null, submitted: true, ct);
        }

        if (operation == "add_standin")
        {
            var resolved = await MainThreadDispatcher.RunAsync(() => ResolveSquadPlayer(player), ct);
            if (resolved.PlayerId is not { } pid || string.IsNullOrWhiteSpace(resolved.PlayerName))
                return Failed($"未在阵容中找到球员「{player}」。", beforeStandIns);
            var ticked = await MainThreadDispatcher.RunAsync(() => TickPlayerInCheckableTable(pid, "SquadCaptains"), ct);
            if (!ticked) return Failed($"未在队长页面的阵容表中找到 {resolved.PlayerName}。", beforeStandIns);

            var pressed = false;
            for (var i = 0; i < 12 && !pressed; i++)
            {
                await Task.Delay(250, ct);
                pressed = await MainThreadDispatcher.RunAsync(() =>
                    PressEnabledButtonByEvent("EventFmxAddCandidatesToCaptainStandin", NativeV101Readers.CaptainsPageGuid), ct);
            }
            if (!pressed) return Failed($"无法将 {resolved.PlayerName} 加入顺位替补队长（可能是正副队长或列表已满）。", beforeStandIns);
            await Task.Delay(800, ct);
            return await ReadbackCaptainsAsync(step, beforeStandIns, resolved.PlayerName, submitted: true, ct);
        }

        if (operation is "remove_standin" or "clear_standins")
        {
            var targets = operation == "clear_standins"
                ? beforeSnap.StandIns.ToList()
                : beforeSnap.StandIns.Where(s => s.Name.Equals(expectedCurrent, StringComparison.OrdinalIgnoreCase)).ToList();
            if (targets.Count == 0)
                return Failed(operation == "clear_standins" ? "顺位替补队长列表已为空。" : $"顺位替补队长中未找到「{expectedCurrent}」。", beforeStandIns);

            foreach (var standIn in targets)
            {
                var pressed = await MainThreadDispatcher.RunAsync(() => PressStandInRemoveButtonOnMainThread(standIn.PlayerId, standIn.Name), ct);
                if (!pressed) return Failed($"未找到 {standIn.Name} 的移除按钮。", beforeStandIns);
                await Task.Delay(600, ct);
            }
            return await ReadbackCaptainsAsync(step, beforeStandIns, null, submitted: true, ct);
        }

        return Failed($"不支持的队长操作：{operation}");
    }

    private static (bool Ok, string? PickedName, string? Error) SelectCaptainDropdownOnMainThread(string sourceSuffix, string wanted)
    {
        var dropdown = NativeV101Readers.FindCaptainDropdown(sourceSuffix);
        if (dropdown is not { enabledInHierarchy: true } || dropdown.m_choices is not { Count: > 0 })
            return (false, null, "队长页面当前没有可用的更换选项。");

        var choicesSnapshot = NativeV101Readers.ReadCaptainChoices(dropdown);
        var (picked, error) = CaptainChoiceRules.Find(choicesSnapshot, wanted);
        if (picked is null) return (false, null, error);

        dropdown.OnSelectionChangedInternal(picked.Index);
        if (dropdown.SelectionEvents is { Count: > 0 } evs) BindingAccess.UiEvents?.QueueEvents(evs);
        return (true, picked.Name, null);
    }

    private static bool PressStandInRemoveButtonOnMainThread(int? playerId, string playerName)
    {
        string? tablePath = null;
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(e))
            {
                if (string.Equals(NativeUiTableHelper.ReadEventPageGuid(ctx), NativeV101Readers.CaptainsPageGuid, StringComparison.OrdinalIgnoreCase) &&
                    NativeUiTableHelper.EventMatches(ctx, "EventFmxSetPieceCaptainCandidatesRemove"))
                {
                    tablePath = NativeUiTableHelper.ReadEventSourcePath(ctx);
                    break;
                }
            }
            if (!string.IsNullOrWhiteSpace(tablePath)) break;
        }
        if (string.IsNullOrWhiteSpace(tablePath)) return false;

        var itemIdx = -1;
        var dummy = false;
        for (var n = 0; n < 8; n++)
        {
            var uidText = BindingAccess.TryReadOrBindString($"{tablePath}.Items.{n}.binding.Player.UniqueId", ref dummy);
            var name = BindingAccess.TryReadOrBindString($"{tablePath}.Items.{n}.binding.Player.Name", ref dummy);
            if ((playerId is { } pid && int.TryParse(uidText, out var parsed) && parsed == pid) ||
                (!string.IsNullOrWhiteSpace(name) && name.Equals(playerName, StringComparison.OrdinalIgnoreCase)))
            {
                itemIdx = n;
                break;
            }
        }
        if (itemIdx < 0) return false;

        var prefix = $"{tablePath}.Items.{itemIdx}.";
        var exactItem = $"{tablePath}.Items.{itemIdx}";
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (e.panel is null || !e.enabledInHierarchy) continue;
            foreach (var (_, list) in NativeUiTableHelper.EnumerateEventLists(e))
            {
                if (list.Events is null) continue;
                var hasRemove = false;
                string? firstSource = null;
                for (var i = 0; i < list.Events.Length; i++)
                {
                    var ctx = list.Events[i];
                    if (ctx is null) continue;
                    firstSource ??= NativeUiTableHelper.ReadEventSourcePath(ctx);
                    if (NativeUiTableHelper.EventMatches(ctx, "TableRemoveElement"))
                    {
                        hasRemove = true;
                        var src = NativeUiTableHelper.ReadEventSourcePath(ctx) ?? firstSource ?? string.Empty;
                        if (src.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                            src.Equals(exactItem, StringComparison.OrdinalIgnoreCase))
                            return NativeUiTableHelper.PressControlEventList(e, list);
                    }
                }
                if (hasRemove && firstSource is not null &&
                    (firstSource.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                     firstSource.Equals(exactItem, StringComparison.OrdinalIgnoreCase)))
                    return NativeUiTableHelper.PressControlEventList(e, list);
            }
        }
        return false;
    }

    internal static bool TryAcknowledgeSpeakToOnMainThread()
    {
        const string tempRoot = "fm27ai.speakack";
        var dummy = false;
        var idx = 0;
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e) || !e.enabledInHierarchy) continue;
            foreach (var (_, list) in NativeUiTableHelper.EnumerateEventLists(e))
            {
                if (list.Events is null) continue;
                for (var i = 0; i < list.Events.Length; i++)
                {
                    var ctx = list.Events[i];
                    if (ctx is null) continue;
                    var actionVal = NativeUiTableHelper.ReadEventSpeakToActionValue(ctx);
                    if (actionVal is null) continue;
                    if (NativeUiTableHelper.TryBindAndReadTempProps(actionVal, $"{tempRoot}.{idx++}", ["Event", "IsExitButton"], out var fields, ref dummy) &&
                        (fields.GetValueOrDefault("Event") == "31" || string.Equals(fields.GetValueOrDefault("IsExitButton"), "True", StringComparison.OrdinalIgnoreCase)))
                    {
                        return NativeUiTableHelper.PressControlEventList(e, list);
                    }
                }
            }
        }
        return false;
    }

    private static async Task<CaptainsSnapshot> ReadCaptainsSettledAsync(CancellationToken ct)
    {
        var (snapshot, newlyBound) = await MainThreadDispatcher.RunAsync(() =>
        {
            var snapshot = NativeV101Readers.ReadCaptains(out var newlyBound);
            return (snapshot, newlyBound);
        }, ct);
        if (!newlyBound) return snapshot;
        await Task.Delay(250, ct);
        return await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadCaptains(out _), ct);
    }

    private static async Task<GameActionApplyResult> ReadbackCaptainsAsync(
        ActionStep step, string? beforeText, string? expectedName, bool submitted, CancellationToken ct)
    {
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var expectedCurrent = step.Parameters.GetValueOrDefault("expectedCurrent", string.Empty).Trim();
        var player = expectedName ?? step.Parameters.GetValueOrDefault("player", string.Empty).Trim();

        var snap = await ReadCaptainsSettledAsync(ct);
        if (operation == "set_captain")
        {
            var ok = PlayerNameMatching.MatchesExact(snap.CaptainName, player);
            return new GameActionApplyResult
            {
                Submitted = submitted, ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = ok ? $"队长回读确认：{snap.CaptainName}" : $"当前队长为：{snap.CaptainName ?? "未读到"}",
                ReadbackBefore = beforeText, ReadbackAfter = snap.CaptainName
            };
        }
        if (operation == "set_vice_captain")
        {
            var ok = PlayerNameMatching.MatchesExact(snap.ViceCaptainName, player);
            return new GameActionApplyResult
            {
                Submitted = submitted, ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = ok ? $"副队长回读确认：{snap.ViceCaptainName}" : $"当前副队长为：{snap.ViceCaptainName ?? "未读到"}",
                ReadbackBefore = beforeText, ReadbackAfter = snap.ViceCaptainName
            };
        }

        var afterStandIns = string.Join(", ", snap.StandIns.Select(s => $"{s.Rank}. {s.Name}"));
        var standOk = operation switch
        {
            "quick_pick_standins" => snap.StandIns.Count > 0,
            "add_standin" => snap.StandIns.Any(s => MatchesPlayer(s.Name, s.PlayerId, player)),
            "remove_standin" => !snap.StandIns.Any(s => MatchesPlayer(s.Name, s.PlayerId, expectedCurrent)),
            "clear_standins" => snap.StandIns.Count == 0,
            _ => false
        };
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = standOk ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = standOk ? $"顺位替补队长回读确认：{(afterStandIns.Length > 0 ? afterStandIns : "空")}" : $"顺位替补队长当前为：{afterStandIns}",
            ReadbackBefore = beforeText, ReadbackAfter = afterStandIns
        };
    }

    // ------------------------------------------------------------------ 4. Opposition Instructions

    private static async Task<GameActionApplyResult> ExecuteManageOppositionInstructionsAsync(ActionStep step, CancellationToken ct)
    {
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var nav = await NativeScreenNavigation.NavigateAsync("opposition_instructions", null, ct);
        if (!nav.Navigated) return Failed(nav.Message);

        var beforeSnap = await ReadOppositionSettledAsync(ct);
        if (!beforeSnap.HasNextMatch || beforeSnap.IsFriendly)
            return Failed("当前无正式下场比赛，FM27 不提供对手指令。");
        if (!beforeSnap.IsPageOpen)
            return Failed("对手指令页面未打开或未加载出对手球员。");

        if (operation == "apply_advice")
        {
            var beforeSig = OppositionSignature(beforeSnap);
            var pressed = false;
            for (var i = 0; i < 12 && !pressed; i++)
            {
                pressed = await MainThreadDispatcher.RunAsync(() =>
                {
                    foreach (var e in NativeUiTableHelper.AllElements())
                    {
                        if (!NativeUiTableHelper.IsShown(e) || !string.Equals(e.name, "ApplyAllAdviceButton", StringComparison.Ordinal))
                            continue;
                        if (e.TryCast<SIButton>() is { enabledInHierarchy: true } btn) return PressNative(btn);
                    }
                    return false;
                }, ct);
                if (!pressed) await Task.Delay(250, ct);
            }
            if (!pressed) return Failed("助教当前没有对手指令建议（或已全部应用）。", beforeSig);
            await Task.Delay(900, ct);
            return await ReadbackOppositionInstructionsAsync(step, beforeSig, submitted: true, ct);
        }

        if (operation == "clear")
        {
            var beforeSig = OppositionSignature(beforeSnap);
            var pressed = await MainThreadDispatcher.RunAsync(() =>
                PressEnabledButtonByEvent("EventFmxOppositionInstructionsClear"), ct);
            if (!pressed) return Failed("未找到对手指令的清空按钮。", beforeSig);
            await Task.Delay(900, ct);
            return await ReadbackOppositionInstructionsAsync(step, beforeSig, submitted: true, ct);
        }

        if (operation == "set_player")
        {
            var player = step.Parameters.GetValueOrDefault("player", string.Empty).Trim();
            var field = step.Parameters.GetValueOrDefault("field", string.Empty).Trim().ToLowerInvariant();
            var value = step.Parameters.GetValueOrDefault("value", string.Empty).Trim();
            var binding = field switch
            {
                "marking" => "tactic.oppositionplayermarking",
                "pressing" => "tactic.oppositionplayerpressingtrigger",
                "tackling" => "tactic.oppositionplayertackling",
                "foot" => "tactic.oppositionplayershowontofoot",
                _ => string.Empty
            };
            if (binding.Length == 0) return Failed($"不支持的对手指令字段：{field}");

            // Fresh lookup right before setting (opposition card redraws on every change).
            var result = await MainThreadDispatcher.RunAsync(() => SetOppositionFieldOnMainThread(player, binding, value), ct);
            if (!result.Ok) return Failed(result.Error ?? "无法设置该对手球员指令。", result.Before);

            // Wait for card redraw to settle and show the chosen value.
            for (var i = 0; i < 16; i++)
            {
                await Task.Delay(300, ct);
                var now = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadOppositionInstructions(out _), ct);
                var row = now.Players.FirstOrDefault(p => p.Name.Equals(result.MatchedPlayer, StringComparison.OrdinalIgnoreCase));
                if (row is not null && ReadOppositionFieldValue(row, field).Equals(result.ChosenValue, StringComparison.OrdinalIgnoreCase))
                    break;
            }
            return await ReadbackOppositionInstructionsAsync(step, result.Before, submitted: true, ct, result.MatchedPlayer, result.ChosenValue);
        }

        return Failed($"不支持的对手指令操作：{operation}");
    }

    private static (bool Ok, string? MatchedPlayer, string? Before, string? ChosenValue, string? Error)
        SetOppositionFieldOnMainThread(string playerQuery, string bindingPath, string wantedValue)
    {
        var matches = new List<(string Name, SIDropdown Dropdown)>();
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var dd = e.TryCast<SIDropdown>();
            if (dd is null || !dd.enabledInHierarchy) continue;
            string writes;
            try { writes = dd.SelectionValueBinding?.Path ?? string.Empty; }
            catch { continue; }
            if (!string.Equals(writes, bindingPath, StringComparison.OrdinalIgnoreCase)) continue;

            string? rowName = null;
            for (var p = dd.parent; p is not null; p = p.parent)
            {
                var found = FindOppositionRowNames(p);
                if (found.Count == 0) continue;
                if (found.Count == 1) rowName = NativeUiTableHelper.ReadPlainText(found[0]);
                break;
            }
            if (string.IsNullOrWhiteSpace(rowName)) continue;
            if (rowName.Equals(playerQuery, StringComparison.OrdinalIgnoreCase))
            {
                matches.Clear();
                matches.Add((rowName, dd));
                break;
            }
            if (rowName.Contains(playerQuery, StringComparison.OrdinalIgnoreCase))
                matches.Add((rowName, dd));
        }

        if (matches.Count == 0) return (false, null, null, null, $"对手指令卡片中未找到球员「{playerQuery}」。");
        if (matches.Count > 1) return (false, null, null, null, $"「{playerQuery}」匹配多名对手球员：{string.Join(", ", matches.Select(m => m.Name))}。");

        var (matchedName, dropdown) = matches[0];
        var before = NativeSetPieceReader.CurrentChoice(dropdown);
        var idx = IndexOfChoice(dropdown, wantedValue);
        if (idx < 0)
            return (false, matchedName, before, null, $"未找到选项「{wantedValue}」。可选：{string.Join(" / ", NativeSetPieceReader.Choices(dropdown))}");
        var chosen = ExtractChoiceText(dropdown.m_choices[idx]).Trim();
        dropdown.OnSelectionChangedInternal(idx);
        if (dropdown.SelectionEvents is { Count: > 0 } evs) BindingAccess.UiEvents?.QueueEvents(evs);
        return (true, matchedName, before, chosen, null);
    }

    private static List<TextElement> FindOppositionRowNames(VisualElement root)
    {
        var found = new List<TextElement>();
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0 && found.Count < 2)
        {
            var e = stack.Pop();
            try
            {
                var t = e.TryCast<TextElement>();
                if (t is not null && (string.Equals(e.name, "NameText", StringComparison.Ordinal) ||
                                      string.Equals(NativeUiTableHelper.TextBindingPath(t), "primarytext", StringComparison.OrdinalIgnoreCase)))
                    found.Add(t);
                var h = e.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--) stack.Push(h.ElementAt(i));
            }
            catch { }
        }
        return found;
    }

    private static async Task<OppositionInstructionsSnapshot> ReadOppositionSettledAsync(CancellationToken ct)
    {
        var snap = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadOppositionInstructions(out _), ct);
        await Task.Delay(250, ct);
        return await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadOppositionInstructions(out _), ct);
    }

    private static async Task<GameActionApplyResult> ReadbackOppositionInstructionsAsync(
        ActionStep step, string? beforeText, bool submitted, CancellationToken ct,
        string? matchedPlayer = null, string? chosenValue = null)
    {
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var snap = await ReadOppositionSettledAsync(ct);
        if (!snap.IsPageOpen)
            return new GameActionApplyResult { Submitted = submitted, ObservedStatus = VerificationStatus.Unverified, Message = "对手指令页面未打开，无法回读。", ReadbackBefore = beforeText };

        if (operation == "set_player")
        {
            var player = matchedPlayer ?? step.Parameters.GetValueOrDefault("player", string.Empty).Trim();
            var field = step.Parameters.GetValueOrDefault("field", string.Empty).Trim().ToLowerInvariant();
            var wanted = chosenValue ?? step.Parameters.GetValueOrDefault("value", string.Empty).Trim();
            var row = snap.Players.FirstOrDefault(p => p.Name.Equals(player, StringComparison.OrdinalIgnoreCase))
                      ?? snap.Players.FirstOrDefault(p => p.Name.Contains(player, StringComparison.OrdinalIgnoreCase));
            var actual = row is null ? null : ReadOppositionFieldValue(row, field);
            var ok = actual is not null && (actual.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
                                            actual.Contains(wanted, StringComparison.OrdinalIgnoreCase));
            return new GameActionApplyResult
            {
                Submitted = submitted,
                ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = ok ? $"对手指令回读确认：{row!.Name} {field} = {actual}" : $"对手指令当前：{row?.Name ?? player} {field} = {actual ?? "未读到"}",
                ReadbackBefore = beforeText, ReadbackAfter = actual
            };
        }

        var afterSig = OppositionSignature(snap);
        var activeCount = CountActiveOppositionInstructions(snap);
        var matched = operation == "clear" ? activeCount == 0 : activeCount > 0 || afterSig != beforeText;
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = operation == "clear"
                ? (matched ? "已清空所有对手指令并回读确认。" : $"清空后仍有 {activeCount} 项对手指令。")
                : (matched ? $"已应用助教对手指令建议（当前 {activeCount} 项生效）。" : "对手指令未检测到变化。"),
            ReadbackBefore = beforeText,
            ReadbackAfter = $"{activeCount} active"
        };
    }

    private static string ReadOppositionFieldValue(OppositionPlayerInstructionsSnapshot row, string field) => field switch
    {
        "marking" => row.Marking.Value,
        "pressing" => row.Pressing.Value,
        "tackling" => row.Tackling.Value,
        "foot" => row.Foot.Value,
        _ => string.Empty
    };

    private static string OppositionSignature(OppositionInstructionsSnapshot snap) =>
        string.Join("|", snap.Players.Select(p => $"{p.Name}:{p.Marking.Value},{p.Pressing.Value},{p.Tackling.Value},{p.Foot.Value}"));

    private static int CountActiveOppositionInstructions(OppositionInstructionsSnapshot snap) =>
        snap.Players.Sum(p =>
            (IsEmptyOppValue(p.Marking.Value) ? 0 : 1) +
            (IsEmptyOppValue(p.Pressing.Value) ? 0 : 1) +
            (IsEmptyOppValue(p.Tackling.Value) ? 0 : 1) +
            (IsEmptyOppValue(p.Foot.Value) ? 0 : 1));

    private static bool IsEmptyOppValue(string? val) =>
        string.IsNullOrWhiteSpace(val) || val.Trim() is "-" or "—" or "无" or "None";

    private static int FindTakerIndex(List<SetPieceTakerItemSnapshot> list, string player, int? fromOrder)
    {
        if (fromOrder is { } fo && fo >= 1 && fo <= list.Count) return fo - 1;
        if (string.IsNullOrWhiteSpace(player)) return -1;
        var exact = list.FindIndex(t => MatchesPlayer(t.Name, t.PlayerId, player));
        return exact;
    }

    private static int FindPenaltyIndex(List<PenaltyTakerSnapshot> list, string player, int? fromOrder)
    {
        if (fromOrder is { } fo && fo >= 1 && fo <= list.Count) return fo - 1;
        if (string.IsNullOrWhiteSpace(player)) return -1;
        return list.FindIndex(t => MatchesPlayer(t.Name, t.PlayerId, player));
    }

    private static bool MatchesPlayer(string name, int? playerId, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return false;
        if (int.TryParse(query.Trim(), out var qid) && playerId == qid) return true;
        return name.Equals(query.Trim(), StringComparison.OrdinalIgnoreCase) ||
               name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
