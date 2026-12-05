using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class GameActionExecutor
{
    private const string TacticsPageGuid = "a69d2d19d0ea8054b82d191ecfea01be";
    private const string SetTacticSlotEvent = "EventFmxSetTacticSlot";
    private const string DeleteTacticDialog = "deleteTacticConfirmation";

    private static string TacticsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "Sports Interactive", "Football Manager 27", "tactics");

    private static GameActionApplyResult Failed(string message, string? before = null) => new()
    {
        Submitted = false,
        ObservedStatus = VerificationStatus.Failed,
        Message = message,
        ReadbackBefore = before
    };

    private static bool PressNative(SIButton button)
    {
        try { button.SimulateButtonClick(true); return true; }
        catch { }
        try
        {
            if (button.Events is { Count: > 0 } events && BindingAccess.UiEvents is { } queue)
            {
                queue.QueueEvents(events);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool EnsureTacticsPageOpen()
    {
        if (VisibleElements<SIDropdown>().Any(d =>
                BindingPathOf(d).EndsWith("add-data", StringComparison.OrdinalIgnoreCase) ||
                BindingPathOf(d).EndsWith("modify-data", StringComparison.OrdinalIgnoreCase)))
            return true;
        return NativeScreenNavigation.TryOpenPageGuidOnMainThread(TacticsPageGuid);
    }

    private static string BindingPathOf(SIDropdown dropdown)
    {
        try { return dropdown.SelectionValueBinding?.Path ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static SIDropdown? FindDropdownByBinding(string suffix) =>
        VisibleElements<SIDropdown>()
            .Where(d => d.m_choices is { Count: > 0 })
            .FirstOrDefault(d => BindingPathOf(d).EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    private static int IndexOfChoice(SIDropdown dropdown, string wanted)
    {
        if (dropdown.m_choices is not { } choices) return -1;
        for (var i = 0; i < choices.Count; i++)
        {
            var label = ExtractChoiceText(choices[i]).Trim();
            if (label.Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase) ||
                label.Contains(wanted.Trim(), StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private static int? ChoicePropertyValue(TypedValue? choice)
    {
        if (choice?.Get()?.TryCast<DynamicReference>() is not { } record) return null;
        var data = BindingAccess.TryGetDynamicProperty(record, "RowData") is { } row && row.Get()?.TryCast<DynamicReference>() is { } inner
            ? inner : record;
        var value = BindingAccess.TryGetDynamicProperty(data, "PropertyValue");
        return int.TryParse(BindingAccess.FormatTypedValue(value), out var number) ? number : null;
    }

    private static Il2CppSystem.Collections.Generic.List<TypedValue>? ChoiceChildren(TypedValue? choice)
    {
        if (choice?.Get()?.TryCast<DynamicReference>() is not { } record) return null;
        var child = BindingAccess.TryGetDynamicProperty(record, "ChildList");
        return child?.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
    }

    private static async Task<GameActionApplyResult> ExecuteTacticSettingAsync(ActionStep step, CancellationToken ct)
    {
        var isStyle = step.Kind == AssistantActionKind.SetTacticStyle;
        var wanted = step.Parameters.GetValueOrDefault(isStyle ? "style" : "mentality", string.Empty).Trim();
        if (wanted.Length == 0) return Failed("缺少目标风格/心态。");
        var binding = isStyle ? "TacticalStyleDropdown" : "MentalityDropdown";
        await MainThreadDispatcher.RunAsync(EnsureTacticsPageOpen, ct);
        await Task.Delay(500, ct);

        var picked = await MainThreadDispatcher.RunAsync(() =>
        {
            // The active tactic exposes the same localized options even when the planner is covered.
            var bound = false;
            var scope = NativeUiTableHelper.NextTempRoot("setting");
            if (BindingAccess.TryCopyNode($"{scope}.Boolean", "const.True", ref bound) &&
                BindingAccess.TryCopyNode($"{scope}.team", "Human.Team", ref bound))
            {
                var path = $"{scope}.team.Tactic.{binding}";
                var options = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(path + "Options", ref bound));
                if (options is not null && BindingAccess.TryGetOrBindValue(path, ref bound) is not null)
                {
                    foreach (var option in options)
                    {
                        var text = ExtractChoiceText(option).Trim();
                        if (text.Equals(wanted, StringComparison.OrdinalIgnoreCase) && BindingAccess.TrySetValue(path, option))
                            return text;
                    }
                }
            }
            var dropdown = FindDropdownByBinding(binding);
            if (dropdown is null) return null;
            var index = IndexOfChoice(dropdown, wanted);
            if (index < 0) return null;
            dropdown.OnSelectionChangedInternal(index);
            if (dropdown.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);
            return ExtractChoiceText(dropdown.m_choices[index]);
        }, ct);
        if (picked is null)
            return Failed($"战术页面未找到「{wanted}」可选值；请先打开战术页并确认该风格/心态可用。");

        await Task.Delay(SettleDelayMs, ct);
        var tactic = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, ct);
        var after = isStyle ? tactic.Tactic.TacticalStyle : tactic.Tactic.Mentality;
        var matched = after.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
                      after.Contains(wanted, StringComparison.OrdinalIgnoreCase) ||
                      (!string.IsNullOrWhiteSpace(after) && picked.Contains(after, StringComparison.OrdinalIgnoreCase));
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched
                ? $"战术回读确认：{(isStyle ? "风格" : "心态")} = {after}。"
                : $"已选择「{picked}」，但战术回读为 {after}，请核对战术页。",
            ReadbackBefore = step.Parameters.GetValueOrDefault("before"),
            ReadbackAfter = after
        };
    }

    private static async Task<GameActionApplyResult> ExecuteTeamInstructionAsync(ActionStep step, CancellationToken ct)
    {
        if (!int.TryParse(step.Parameters.GetValueOrDefault("instructionId"), out var instructionId) ||
            !int.TryParse(step.Parameters.GetValueOrDefault("optionId"), out var optionId))
            return Failed("缺少 instructionId / optionId。");

        var submitTimer = System.Diagnostics.Stopwatch.StartNew();
        var applied = false;
        for (var attempt = 0; attempt < 8 && !applied; attempt++)
        {
            applied = await MainThreadDispatcher.RunAsync(() =>
            {
                NativeTacticReader.ReadTeamInstruction(instructionId);
                return NativeTacticReader.TrySetTeamInstruction(instructionId, optionId);
            }, ct);
            if (!applied) await Task.Delay(200, ct);
        }
        if (!applied) return Failed("球队指令绑定不可写；请在战术页确认该指令存在。");

        var submitMs = submitTimer.ElapsedMilliseconds;
        var readbackTimer = System.Diagnostics.Stopwatch.StartNew();
        await Task.Delay(SettleDelayMs, ct);
        var actual = await MainThreadDispatcher.RunAsync(() =>
            NativeTacticReader.ReadTeamInstruction(instructionId), ct);
        var matched = actual == optionId;
        var option = await MainThreadDispatcher.RunAsync(() =>
            NativeTacticReader.TeamInstructionOptionName(instructionId, optionId), ct);
        return new GameActionApplyResult
        {
            Submitted = true,
            NativeSubmitMs = submitMs,
            NativeReadbackMs = readbackTimer.ElapsedMilliseconds,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched
                ? $"球队指令回读确认：{step.Parameters.GetValueOrDefault("instructionName")} = {option}。"
                : $"已写入，但回读值为 {actual}，请核对。",
            ReadbackBefore = step.Parameters.GetValueOrDefault("before"),
            ReadbackAfter = option ?? actual?.ToString()
        };
    }

    private static async Task<GameActionApplyResult> ExecutePlayerInstructionAsync(ActionStep step, CancellationToken ct)
    {
        if (!int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var slotIndex) ||
            !int.TryParse(step.Parameters.GetValueOrDefault("instructionId"), out var instructionId) ||
            !int.TryParse(step.Parameters.GetValueOrDefault("optionId"), out var optionId))
            return Failed("缺少 slotIndex / instructionId / optionId。");

        var submitTimer = System.Diagnostics.Stopwatch.StartNew();
        var applied = false;
        for (var attempt = 0; attempt < 8 && !applied; attempt++)
        {
            applied = await MainThreadDispatcher.RunAsync(() =>
            {
                NativeTacticReader.ReadPlayerInstruction(slotIndex, instructionId);
                return NativeTacticReader.TrySetPlayerInstruction(slotIndex, instructionId, optionId);
            }, ct);
            if (!applied) await Task.Delay(200, ct);
        }
        if (!applied) return Failed("球员指令绑定不可写；请在战术页确认该槽位与指令存在。");

        var submitMs = submitTimer.ElapsedMilliseconds;
        var readbackTimer = System.Diagnostics.Stopwatch.StartNew();
        await Task.Delay(SettleDelayMs, ct);
        var actual = await MainThreadDispatcher.RunAsync(() =>
            NativeTacticReader.ReadPlayerInstruction(slotIndex, instructionId), ct);
        var matched = actual == optionId;
        var option = await MainThreadDispatcher.RunAsync(() =>
            NativeTacticReader.PlayerInstructionOptionName(instructionId, optionId), ct);
        return new GameActionApplyResult
        {
            Submitted = true,
            NativeSubmitMs = submitMs,
            NativeReadbackMs = readbackTimer.ElapsedMilliseconds,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched
                ? $"球员指令回读确认：槽位 {slotIndex} 的 {step.Parameters.GetValueOrDefault("instructionName")} = {option}。"
                : $"已写入，但回读值为 {actual}，请核对。",
            ReadbackBefore = step.Parameters.GetValueOrDefault("before"),
            ReadbackAfter = option ?? actual?.ToString()
        };
    }

    private static async Task<GameActionApplyResult> ExecuteSwitchTacticSlotAsync(ActionStep step, CancellationToken ct)
    {
        if (!int.TryParse(step.Parameters.GetValueOrDefault("slot"), out var slot) || slot is < 1 or > 3)
            return Failed("slot 须为 1-3。");
        await MainThreadDispatcher.RunAsync(EnsureTacticsPageOpen, ct);
        await Task.Delay(500, ct);

        var pressed = await MainThreadDispatcher.RunAsync(() =>
        {
            var buttons = VisibleElements<SIButton>()
                .Where(b => HasButtonEvent(b, SetTacticSlotEvent))
                .OrderBy(b => b.worldBound.y).ThenBy(b => b.worldBound.x).ToList();
            if (buttons.Count == 0) return false;
            var withNumbers = buttons.Select(b => (Button: b, Slot: ReadButtonSentNumber(b))).Where(x => x.Slot is not null).ToList();
            var chosen = withNumbers.Count > 0
                ? withNumbers.FirstOrDefault(x => x.Slot == slot - 1).Button
                : buttons.Count == 3 ? buttons[slot - 1] : null;
            return chosen is not null && PressNative(chosen);
        }, ct);
        if (!pressed) return Failed($"战术页未找到槽位 {slot} 的切换按钮；请先打开战术页确认该槽位有战术。");

        await Task.Delay(SettleDelayMs, ct);
        var tactic = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, ct);
        var matched = tactic.Tactic.ActiveSlot == slot - 1;
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched ? $"战术槽已切换为 {slot}。" : $"已点击槽位 {slot}，但回读当前槽为 {tactic.Tactic.ActiveSlot + 1}。",
            ReadbackBefore = step.Parameters.GetValueOrDefault("before"),
            ReadbackAfter = tactic.Tactic.TacticName
        };
    }

    private static async Task<GameActionApplyResult> ExecuteCopyTacticSlotAsync(ActionStep step, CancellationToken ct)
    {
        if (!int.TryParse(step.Parameters.GetValueOrDefault("sourceSlot"), out var sourceSlot) ||
            !int.TryParse(step.Parameters.GetValueOrDefault("targetSlot"), out var targetSlot))
            return Failed("缺少 sourceSlot / targetSlot。");
        var snapshot = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, ct);
        var source = snapshot.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == sourceSlot && s.Valid);
        if (source is null) return Failed($"槽位 {sourceSlot} 当前没有战术。");

        await MainThreadDispatcher.RunAsync(EnsureTacticsPageOpen, ct);
        await Task.Delay(500, ct);
        var submitted = await MainThreadDispatcher.RunAsync(() =>
        {
            try
            {
            var menu = FindDropdownByBinding("add-data");
            if (menu?.m_choices is not { } choices) return false;
            var folder = -1;
            for (var i = 0; i < choices.Count; i++)
            {
                var kids = ChoiceChildren(choices[i]);
                if (kids is not { Count: > 0 }) continue;
                for (var c = 0; c < kids.Count; c++)
                {
                    if (!ExtractChoiceText(kids[c]).Replace(" ›", "").Trim()
                            .Equals(source.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    folder = i;
                    break;
                }
                if (folder >= 0) break;
            }
            if (folder < 0) return false;
            var children = ChoiceChildren(choices[folder]);
            var leaf = -1;
            for (var i = 0; i < (children?.Count ?? 0); i++)
                if (ExtractChoiceText(children![i]).Replace(" ›", "").Trim()
                    .Equals(source.Name, StringComparison.OrdinalIgnoreCase))
                {
                    leaf = i;
                    break;
                }
            if (leaf < 0) return false;
            menu.UpdateDropdownSelectionBinding(children![leaf]);
            if (menu.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);
            return true;
            }
            catch { return false; }
        }, ct);
        if (!submitted) return Failed($"战术页的复制菜单未找到「{source.Name}」；请打开战术页确认。");

        await Task.Delay(900, ct);
        var after = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, ct);
        var copied = after.Tactic.TacticSlots.Any(s => s.Slot == targetSlot && s.Valid);
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = copied ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = copied ? $"已复制到战术槽 {targetSlot}。" : "已发送复制操作，但目标槽尚未回读到战术，请核对。",
            ReadbackBefore = step.Parameters.GetValueOrDefault("before"),
            ReadbackAfter = after.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == targetSlot)?.Name
        };
    }

    private static async Task<GameActionApplyResult> ExecuteClearTacticSlotAsync(ActionStep step, CancellationToken ct)
    {
        if (!int.TryParse(step.Parameters.GetValueOrDefault("slot"), out var slot) || slot is < 1 or > 3)
            return Failed("slot 须为 1-3。");
        var snapshot = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, ct);
        var target = snapshot.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == slot && s.Valid);
        if (target is null) return Failed($"槽位 {slot} 当前没有战术。");
        if (snapshot.Tactic.TacticCount is > 0 and <= 1) return Failed("最后一个战术不能被删除。");

        // The menu clears the slot in use, so make the asked slot active first.
        if (!target.Active)
        {
            var switchStep = step with { Kind = AssistantActionKind.SwitchTacticSlot };
            var switched = await ExecuteSwitchTacticSlotAsync(switchStep, ct);
            if (switched.ObservedStatus is not (VerificationStatus.Applied or VerificationStatus.Unverified))
                return switched;
        }

        await MainThreadDispatcher.RunAsync(EnsureTacticsPageOpen, ct);
        await Task.Delay(400, ct);
        var opened = await MainThreadDispatcher.RunAsync(() =>
        {
            try
            {
            var menu = FindDropdownByBinding("modify-data");
            if (menu?.m_choices is not { } choices) return false;
            var index = -1;
            for (var i = 0; i < choices.Count; i++)
                if (ChoicePropertyValue(choices[i]) == 9) { index = i; break; }
            if (index < 0) return false;
            menu.OnSelectionChangedInternal(index);
            if (menu.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);
            return true;
            }
            catch { return false; }
        }, ct);
        if (!opened) return Failed("战术页未找到「清空槽位」菜单项；请打开战术页确认。");

        var confirmed = false;
        for (var i = 0; i < 20 && !confirmed; i++)
        {
            await Task.Delay(200, ct);
            confirmed = await MainThreadDispatcher.RunAsync(ConfirmDeleteTacticDialog, ct);
        }
        if (!confirmed) return Failed("清空动作未弹出原生确认框或未能确认；槽位未改动。");

        await Task.Delay(700, ct);
        var after = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, ct);
        var cleared = after.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == slot) is not { Valid: true };
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = cleared ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = cleared ? $"已删除战术槽 {slot}（{target.Name}）。" : "已确认清空，但回读仍显示该战术，请核对。",
            ReadbackBefore = target.Name,
            ReadbackAfter = after.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == slot)?.Name
        };
    }

    private static bool ConfirmDeleteTacticDialog()
    {
        try
        {
            var manager = SI.Bindable.DialogManager.Instance;
            if (manager?.m_isDialogVisible != true || manager.m_currentDialog?.Value is not { } data) return false;
            if (!string.Equals(data.Type, DeleteTacticDialog, StringComparison.OrdinalIgnoreCase)) return false;
            FM.UI.FMDialogHandler.Instance?.PressPrimaryButton(null);
            return true;
        }
        catch { return false; }
    }

    private static async Task<GameActionApplyResult> ExecuteDeleteSavedTacticAsync(ActionStep step, CancellationToken ct)
    {
        var fileName = step.Parameters.GetValueOrDefault("fileName", string.Empty);
        var folder = Path.GetFullPath(TacticsFolder);
        var path = Path.GetFullPath(Path.Combine(folder, fileName));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return Failed("文件路径越界，已拒绝。");
        if (!File.Exists(path)) return Failed($"战术文件不存在：{fileName}");
        await Task.Delay(50, ct);
        File.Delete(path);
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = File.Exists(path) ? VerificationStatus.Unverified : VerificationStatus.Applied,
            Message = File.Exists(path) ? $"未能删除 {fileName}。" : $"已删除战术文件 {fileName}。",
            ReadbackBefore = fileName,
            ReadbackAfter = "Deleted"
        };
    }

    private static GameActionApplyResult VerifyDeletedTacticFile(ActionStep step)
    {
        var fileName = step.Parameters.GetValueOrDefault("fileName", string.Empty);
        var path = Path.Combine(TacticsFolder, fileName);
        var exists = File.Exists(path);
        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = exists ? VerificationStatus.Unverified : VerificationStatus.Applied,
            Message = exists ? $"战术文件仍在：{fileName}" : $"已确认删除战术文件 {fileName}。",
            ReadbackAfter = exists ? fileName : "Deleted"
        };
    }

    private static async Task<GameActionApplyResult> ReadbackTacticAsync(ActionStep step, CancellationToken ct)
    {
        var tactic = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, ct);
        return step.Kind switch
        {
            AssistantActionKind.SetTacticStyle => new GameActionApplyResult
            {
                ObservedStatus = tactic.Tactic.TacticalStyle.Equals(step.Parameters.GetValueOrDefault("style"),
                    StringComparison.OrdinalIgnoreCase) ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = $"当前风格：{tactic.Tactic.TacticalStyle}",
                ReadbackAfter = tactic.Tactic.TacticalStyle
            },
            AssistantActionKind.SetTacticMentality => new GameActionApplyResult
            {
                ObservedStatus = tactic.Tactic.Mentality.Equals(step.Parameters.GetValueOrDefault("mentality"),
                    StringComparison.OrdinalIgnoreCase) ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = $"当前心态：{tactic.Tactic.Mentality}",
                ReadbackAfter = tactic.Tactic.Mentality
            },
            AssistantActionKind.SwitchTacticSlot => new GameActionApplyResult
            {
                ObservedStatus = int.TryParse(step.Parameters.GetValueOrDefault("slot"), out var slot) &&
                                 tactic.Tactic.ActiveSlot == slot - 1 ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = $"当前战术：{tactic.Tactic.TacticName}",
                ReadbackAfter = tactic.Tactic.TacticName
            },
            AssistantActionKind.CopyTacticSlot => new GameActionApplyResult
            {
                ObservedStatus = int.TryParse(step.Parameters.GetValueOrDefault("targetSlot"), out var target) &&
                                 tactic.Tactic.TacticSlots.Any(s => s.Slot == target && s.Valid)
                    ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = $"当前战术槽：{tactic.Tactic.TacticCount}",
                ReadbackAfter = tactic.Tactic.TacticCount.ToString()
            },
            AssistantActionKind.ClearTacticSlot => new GameActionApplyResult
            {
                ObservedStatus = int.TryParse(step.Parameters.GetValueOrDefault("slot"), out var clear) &&
                                 tactic.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == clear) is not { Valid: true }
                    ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = $"当前战术槽：{tactic.Tactic.TacticCount}",
                ReadbackAfter = tactic.Tactic.TacticCount.ToString()
            },
            _ => new GameActionApplyResult { ObservedStatus = VerificationStatus.Unverified, Message = "无法回读该战术动作。" }
        };
    }

    private static async Task<GameActionApplyResult> ReadbackInstructionAsync(ActionStep step, CancellationToken ct)
    {
        int? actual;
        int expected;
        if (step.Kind == AssistantActionKind.ApplyPreMatchTeamInstruction)
        {
            if (!int.TryParse(step.Parameters.GetValueOrDefault("instructionId"), out var instructionId) ||
                !int.TryParse(step.Parameters.GetValueOrDefault("optionId"), out expected))
                return new GameActionApplyResult { ObservedStatus = VerificationStatus.Unverified, Message = "缺少指令参数。" };
            actual = await MainThreadDispatcher.RunAsync(() => NativeTacticReader.ReadTeamInstruction(instructionId), ct);
        }
        else
        {
            if (!int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var slot) ||
                !int.TryParse(step.Parameters.GetValueOrDefault("instructionId"), out var instructionId) ||
                !int.TryParse(step.Parameters.GetValueOrDefault("optionId"), out expected))
                return new GameActionApplyResult { ObservedStatus = VerificationStatus.Unverified, Message = "缺少指令参数。" };
            actual = await MainThreadDispatcher.RunAsync(() =>
                NativeTacticReader.ReadPlayerInstruction(slot, instructionId), ct);
        }

        var matched = actual == expected;
        return new GameActionApplyResult
        {
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched ? $"指令回读确认：{step.Parameters.GetValueOrDefault("instructionName")} = {expected}。" :
                $"指令当前值：{actual?.ToString() ?? "未读到"}。",
            ReadbackAfter = actual?.ToString()
        };
    }

    private static bool HasButtonEvent(SIButton button, string eventId)
    {
        try
        {
            var events = button.Events;
            if (events is null) return false;
            for (var i = 0; i < events.Events.Length; i++)
                if (events.Events[i] is { } context &&
                    string.Equals(ReadEventContextId(context), eventId, StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        catch { }
        return false;
    }

    private static int? ReadButtonSentNumber(SIButton button)
    {
        try
        {
            var events = button.Events;
            if (events is null) return null;
            for (var i = 0; i < events.Events.Length; i++)
            {
                if (events.Events[i] is not { } context) continue;
                if (ReadEventProperty(context, "m_dataToSendBinding") is BindingPath binding &&
                    !string.IsNullOrWhiteSpace(binding.Path))
                {
                    var text = BindingAccess.TryReadString(binding.Path);
                    if (int.TryParse(text, out var bound)) return bound;
                }
                if (ReadEventProperty(context, "m_dataToSend") is TypedValue value &&
                    int.TryParse(BindingAccess.FormatTypedValue(value), out var direct))
                    return direct;
            }
        }
        catch { }
        return null;
    }
}
