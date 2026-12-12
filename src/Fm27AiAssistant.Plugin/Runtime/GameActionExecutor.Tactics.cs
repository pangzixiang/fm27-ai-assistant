using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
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

        var duringMatch = step.RequiresDuringMatch ||
                          await MainThreadDispatcher.RunAsync(GameStateReader.IsDuringMatchOnMainThread, ct);
        if (duringMatch)
            return isStyle
                ? Failed("比赛进行中无法修改战术风格；请在赛前或赛后的战术页调整。")
                : await ExecuteInMatchMentalityAsync(step, wanted, ct);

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

    /// <summary>
    /// Applies a mentality change from the match bar or the in-match tactics overlay. When the bottom-bar dropdown is
    /// hidden or unmounted the in-match tactics overlay is opened, applied, confirmed and closed again. The Portal
    /// tactics page is never opened during a match.
    /// </summary>
    private static async Task<GameActionApplyResult> ExecuteInMatchMentalityAsync(ActionStep step, string wanted, CancellationToken ct)
    {
        // 1) Match bar, or an overlay the player already left open.
        var outcome = await MainThreadDispatcher.RunAsync(() => TrySelectMatchMentalityDropdown(wanted), ct);
        var openedByUs = false;

        // 2) No visible dropdown: open the in-match tactics overlay (never the Portal tactics page).
        if (!outcome.Found)
        {
            var wasOverlayOpen = await MainThreadDispatcher.RunAsync(GameMatchPlayback.IsInMatchTacticsOverlayOpen, ct);
            if (!wasOverlayOpen && await MainThreadDispatcher.RunAsync(GameMatchPlayback.TryOpenInMatchTacticsOverlay, ct))
            {
                openedByUs = true;
                var deadline = Environment.TickCount64 + 5_000;
                var visible = false;
                while (!visible && Environment.TickCount64 < deadline)
                {
                    await Task.Delay(200, ct);
                    visible = await MainThreadDispatcher.RunAsync(
                        () => NativeLiveMatchStatsReader.FindMatchMentalityDropdown() is not null, ct);
                }
            }

            if (openedByUs || wasOverlayOpen)
                outcome = await MainThreadDispatcher.RunAsync(() => TrySelectMatchMentalityDropdown(wanted), ct);
        }

        // 3) The overlay still exposes no dropdown: fall back to the match tactic's own binding.
        if (!outcome.Found)
            outcome = await MainThreadDispatcher.RunAsync(() => TrySelectMatchMentalityBinding(wanted), ct);

        if (!outcome.Submitted)
        {
            // Restore the screen exactly as we found it.
            if (openedByUs) await CloseInMatchOverlayAsync(confirmChanges: false, ct);
            return Failed(outcome.Reason + (openedByUs ? "；已关闭面板恢复现场" : string.Empty));
        }

        if (openedByUs || await MainThreadDispatcher.RunAsync(GameMatchPlayback.HasEnabledConfirmOverlayButton, ct))
        {
            await Task.Delay(500, ct);
            await CloseInMatchOverlayAsync(confirmChanges: true, ct);
        }

        await Task.Delay(SettleDelayMs, ct);
        var matched = false;
        var after = string.Empty;
        for (var attempt = 0; attempt < 3 && !matched; attempt++)
        {
            if (attempt > 0) await Task.Delay(300, ct);
            after = await MainThreadDispatcher.RunAsync(() =>
            {
                var bound = false;
                var current = NativeLiveMatchStatsReader.ReadCurrentMentality(GameStateReader.FindHumanMatchTacticPath(), ref bound);
                return string.IsNullOrWhiteSpace(current) ? GameStateReader.CaptureOnMainThread().Tactic.Mentality : current!;
            }, ct);
            matched = LiveMatchStatsRules.IsSameMentality(after, wanted);
        }

        if (matched)
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Message = $"比赛回读确认：心态 = {after}。",
                ReadbackBefore = step.Parameters.GetValueOrDefault("before"),
                ReadbackAfter = after
            };

        var pending = await MainThreadDispatcher.RunAsync(NativeLiveMatchStatsReader.HasPendingTacticChanges, ct);
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = pending ? VerificationStatus.PendingInGame : VerificationStatus.Unverified,
            Message = pending
                ? $"已提交「{outcome.Picked}」，FM27 将在下一次死球时生效。"
                : $"已在比赛中选择「{outcome.Picked}」，但回读心态为 {after}，请在比赛底栏核对。",
            ReadbackBefore = step.Parameters.GetValueOrDefault("before"),
            ReadbackAfter = after
        };
    }

    private static (bool Found, bool Submitted, string Picked, string Reason) TrySelectMatchMentalityDropdown(string wanted)
    {
        var dropdown = NativeLiveMatchStatsReader.FindMatchMentalityDropdown();
        if (dropdown is null) return (false, false, string.Empty, string.Empty);

        if (!NativeLiveMatchStatsReader.SafeEnabled(dropdown))
            return (true, false, string.Empty,
                "当前比赛心态下拉处于冷却期（刚喊话或刚调整过），FM27 暂不允许修改心态；请稍后重试。");

        var choices = NativeLiveMatchStatsReader.ReadDropdownChoices(dropdown);
        var index = LiveMatchStatsRules.MatchMentalityOption(wanted, choices, choices);
        if (index < 0)
            return (true, false, string.Empty,
                $"比赛底栏心态下拉未找到「{wanted}」；当前可选项：{string.Join(" · ", choices)}。");

        dropdown.OnSelectionChangedInternal(index);
        return (true, true, choices[index], string.Empty);
    }

    private static (bool Found, bool Submitted, string Picked, string Reason) TrySelectMatchMentalityBinding(string wanted)
    {
        var bound = false;
        var matchTacticPath = GameStateReader.FindHumanMatchTacticPath();
        if (string.IsNullOrWhiteSpace(matchTacticPath))
            return (false, false, string.Empty,
                "比赛画面未找到心态下拉，也未找到比赛战术绑定节点；请回到比赛画面后重试。");

        var dropdownPath = $"{matchTacticPath}.MentalityDropdown";
        var options = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(dropdownPath + "Options", ref bound));
        if (options is null || options.Count == 0 || BindingAccess.TryGetOrBindValue(dropdownPath, ref bound) is null)
            return (false, false, string.Empty,
                "比赛画面未找到可用的心态下拉（比赛底栏或比赛内战术面板）；请确认面板已打开后重试。");

        var labels = new List<string>();
        for (var i = 0; i < options.Count; i++) labels.Add(ExtractChoiceText(options[i]).Trim());
        var optionIndex = LiveMatchStatsRules.MatchMentalityOption(wanted, labels, labels);
        if (optionIndex < 0)
            return (true, false, string.Empty,
                $"比赛战术绑定中未找到「{wanted}」；当前可选项：{string.Join(" · ", labels)}。");

        return BindingAccess.TrySetValue(dropdownPath, options[optionIndex])
            ? (true, true, labels[optionIndex], string.Empty)
            : (true, false, string.Empty,
                "比赛战术绑定的心态下拉不可写；请在比赛内战术面板中手动调整。");
    }

    internal static (int Slot, string Name)? ReadSelectedTactic()
    {
        // Only the selected slot has a ModifyTactic dropdown. Other slots are buttons.
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.TryCast<SIDropdown>() is not { } menu ||
                !BindingPathOf(menu).EndsWith("modify-data", StringComparison.OrdinalIgnoreCase) ||
                !NativeUiTableHelper.IsShown(menu)) continue;
            var label = NativeGameFlow.ReadButtonText(menu).Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (label.Length == 2 && int.TryParse(label[0], out var slot) && slot is >= 1 and <= 3)
                return (slot, label[1]);
        }
        return null;
    }

    internal static int[] ReadSwitchableTacticSlots() =>
        VisibleElements<SIButton>().Where(button => button.enabledInHierarchy)
            .Select(ReadTacticSlotIndex).Where(index => index is >= 0 and <= 2)
            .Select(index => index!.Value + 1).Distinct().ToArray();

    private static bool PressTacticSlotButton(int slot)
    {
        var button = VisibleElements<SIButton>().FirstOrDefault(candidate =>
            candidate.enabledInHierarchy && ReadTacticSlotIndex(candidate) == slot - 1);
        return button is not null && PressNative(button);
    }

    private static async Task CloseInMatchOverlayAsync(bool confirmChanges, CancellationToken ct)
    {
        var closed = await MainThreadDispatcher.RunAsync(() => GameMatchPlayback.TryCloseInMatchTacticsOverlay(confirmChanges), ct);
        if (!closed) return;

        var deadline = Environment.TickCount64 + 5_000;
        while (Environment.TickCount64 < deadline)
        {
            await Task.Delay(200, ct);
            if (!await MainThreadDispatcher.RunAsync(GameMatchPlayback.IsInMatchTacticsOverlayOpen, ct)) return;
        }
    }

    /// <summary>
    /// Switches the tactic slot from inside the match: opens the in-match tactics overlay when needed, presses the
    /// slot button, confirms and always leaves the overlay closed.
    /// </summary>
    private static async Task<GameActionApplyResult> ExecuteInMatchSwitchTacticSlotAsync(ActionStep step, int slot, CancellationToken ct)
    {
        // Never open the Portal tactics page during a match.
        var openedByUs = !await MainThreadDispatcher.RunAsync(GameMatchPlayback.IsInMatchTacticsOverlayOpen, ct);
        if (openedByUs && !await MainThreadDispatcher.RunAsync(GameMatchPlayback.TryOpenInMatchTacticsOverlay, ct))
            return Failed("未能打开比赛内战术面板；请手动打开比赛战术面板后重试。");

        var pressed = false;
        var deadline = Environment.TickCount64 + 5_000;
        while (!pressed && Environment.TickCount64 < deadline)
        {
            await Task.Delay(200, ct);
            pressed = await MainThreadDispatcher.RunAsync(() => PressTacticSlotButton(slot), ct);
        }

        if (!pressed)
        {
            if (openedByUs) await CloseInMatchOverlayAsync(confirmChanges: false, ct);
            return Failed($"比赛内战术面板未找到槽位 {slot} 的切换按钮{(openedByUs ? "；已关闭面板恢复现场" : string.Empty)}。");
        }

        await Task.Delay(500, ct);
        var confirmAvailable = await MainThreadDispatcher.RunAsync(GameMatchPlayback.HasEnabledConfirmOverlayButton, ct);
        if (openedByUs || confirmAvailable) await CloseInMatchOverlayAsync(confirmChanges: true, ct);

        await Task.Delay(SettleDelayMs, ct);
        var readback = await MainThreadDispatcher.RunAsync(() =>
        {
            var snapshot = GameStateReader.CaptureOnMainThread();
            return (Active: snapshot.Match.ActiveTacticSlot, Pending: NativeLiveMatchStatsReader.HasPendingTacticChanges(), Name: snapshot.Tactic.TacticName);
        }, ct);

        var before = step.Parameters.GetValueOrDefault("before");
        if (!readback.Pending && readback.Active == slot)
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Message = $"比赛内战术槽已切换为 {slot}（{readback.Name}）。",
                ReadbackBefore = before,
                ReadbackAfter = readback.Name
            };

        if (readback.Pending)
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.PendingInGame,
                Message = $"已提交战术槽 {slot} 的切换，FM27 将在下一次死球时生效。",
                ReadbackBefore = before,
                ReadbackAfter = readback.Name
            };

        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Unverified,
            Message = $"已点击槽位 {slot}，但回读当前槽为 {readback.Active?.ToString() ?? "未知"}。",
            ReadbackBefore = before,
            ReadbackAfter = readback.Name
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
        // FM27 often needs 500-1200ms to publish the new binding, so poll until the readback matches instead of
        // reading once after a single settle delay (which made step 1 of a tactic batch return Unverified).
        int? actual = null;
        await Task.Delay(350, ct);
        for (var poll = 0; poll < 8; poll++)
        {
            actual = await MainThreadDispatcher.RunAsync(() =>
                NativeTacticReader.ReadTeamInstruction(instructionId), ct);
            if (actual == optionId) break;
            if (poll < 7) await Task.Delay(250, ct);
        }
        var matched = actual == optionId;
        var option = matched
            ? await MainThreadDispatcher.RunAsync(() =>
                NativeTacticReader.TeamInstructionOptionName(instructionId, optionId), ct)
            : actual is { } actualValue
                ? await MainThreadDispatcher.RunAsync(() =>
                    NativeTacticReader.TeamInstructionOptionName(instructionId, actualValue), ct)
                : null;
        return new GameActionApplyResult
        {
            Submitted = true,
            NativeSubmitMs = submitMs,
            NativeReadbackMs = readbackTimer.ElapsedMilliseconds,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched
                ? $"球队指令回读确认：{step.Parameters.GetValueOrDefault("instructionName")} = {option}。"
                : $"已写入，但回读值为 {option ?? actual?.ToString()}，请核对。",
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
        // FM27 often needs 500-1200ms to publish the new binding, so poll until the readback matches instead of
        // reading once after a single settle delay (which made step 1 of a tactic batch return Unverified).
        int? actual = null;
        await Task.Delay(350, ct);
        for (var poll = 0; poll < 8; poll++)
        {
            actual = await MainThreadDispatcher.RunAsync(() =>
                NativeTacticReader.ReadPlayerInstruction(slotIndex, instructionId), ct);
            if (actual == optionId) break;
            if (poll < 7) await Task.Delay(250, ct);
        }
        var matched = actual == optionId;
        var option = matched
            ? await MainThreadDispatcher.RunAsync(() =>
                NativeTacticReader.PlayerInstructionOptionName(instructionId, optionId), ct)
            : actual is { } actualValue
                ? await MainThreadDispatcher.RunAsync(() =>
                    NativeTacticReader.PlayerInstructionOptionName(instructionId, actualValue), ct)
                : null;
        return new GameActionApplyResult
        {
            Submitted = true,
            NativeSubmitMs = submitMs,
            NativeReadbackMs = readbackTimer.ElapsedMilliseconds,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched
                ? $"球员指令回读确认：槽位 {slotIndex} 的 {step.Parameters.GetValueOrDefault("instructionName")} = {option}。"
                : $"已写入，但回读值为 {option ?? actual?.ToString()}，请核对。",
            ReadbackBefore = step.Parameters.GetValueOrDefault("before"),
            ReadbackAfter = option ?? actual?.ToString()
        };
    }

    private static async Task<GameActionApplyResult> ExecuteSwitchTacticSlotAsync(ActionStep step, CancellationToken ct)
    {
        if (!int.TryParse(step.Parameters.GetValueOrDefault("slot"), out var slot) || slot is < 1 or > 3)
            return Failed("slot 须为 1-3。");

        var duringMatch = step.RequiresDuringMatch ||
                          await MainThreadDispatcher.RunAsync(GameStateReader.IsDuringMatchOnMainThread, ct);
        if (duringMatch) return await ExecuteInMatchSwitchTacticSlotAsync(step, slot, ct);

        await MainThreadDispatcher.RunAsync(EnsureTacticsPageOpen, ct);
        var deadline = Environment.TickCount64 + 5_000;
        while (!await MainThreadDispatcher.RunAsync(() => PressTacticSlotButton(slot), ct))
        {
            if (Environment.TickCount64 >= deadline)
                return Failed($"战术页未找到槽位 {slot} 的可用切换按钮。");
            await Task.Delay(200, ct);
        }

        deadline = Environment.TickCount64 + 5_000;
        GameActionApplyResult result;
        do
        {
            await Task.Delay(200, ct);
            result = await MainThreadDispatcher.RunAsync(() => ReadTacticSlotResult(step), ct);
        } while (result.ObservedStatus != VerificationStatus.Applied && Environment.TickCount64 < deadline);
        return result with { Submitted = true };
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
            if (switched.ObservedStatus != VerificationStatus.Applied)
                return Failed($"未确认已切换到槽位 {slot}，已停止清空。{switched.Message}");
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
        var duringMatch = step.RequiresDuringMatch ||
                          await MainThreadDispatcher.RunAsync(GameStateReader.IsDuringMatchOnMainThread, ct);
        if (duringMatch) return await ReadbackInMatchTacticAsync(step, ct);

        if (step.Kind == AssistantActionKind.SwitchTacticSlot)
            return await MainThreadDispatcher.RunAsync(() => ReadTacticSlotResult(step), ct);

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

    /// <summary>In-match readback: the match-bar dropdown and the match tactic reference win over the Portal tactic.</summary>
    private static async Task<GameActionApplyResult> ReadbackInMatchTacticAsync(ActionStep step, CancellationToken ct)
    {
        var read = await MainThreadDispatcher.RunAsync(() =>
        {
            var bound = false;
            var path = GameStateReader.FindHumanMatchTacticPath();
            var snapshot = GameStateReader.CaptureOnMainThread();
            return (Mentality: NativeLiveMatchStatsReader.ReadCurrentMentality(path, ref bound) ?? snapshot.Tactic.Mentality,
                Active: snapshot.Match.ActiveTacticSlot,
                Pending: NativeLiveMatchStatsReader.HasPendingTacticChanges(),
                Name: snapshot.Tactic.TacticName);
        }, ct);

        if (step.Kind == AssistantActionKind.SetTacticMentality)
        {
            var wanted = step.Parameters.GetValueOrDefault("mentality", string.Empty);
            var matched = LiveMatchStatsRules.IsSameMentality(read.Mentality, wanted);
            return new GameActionApplyResult
            {
                ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = $"当前比赛心态：{read.Mentality}",
                ReadbackAfter = read.Mentality
            };
        }

        if (step.Kind == AssistantActionKind.SwitchTacticSlot)
        {
            var slot = int.TryParse(step.Parameters.GetValueOrDefault("slot"), out var parsed) ? parsed : -1;
            var status = read.Pending ? VerificationStatus.PendingInGame
                : read.Active == slot ? VerificationStatus.Applied : VerificationStatus.Unverified;
            return new GameActionApplyResult
            {
                ObservedStatus = status,
                Message = status == VerificationStatus.Applied
                    ? $"当前比赛战术槽：{slot}（{read.Name}）。"
                    : $"比赛战术槽回读为 {read.Active?.ToString() ?? "未知"}，待生效：{read.Pending}。",
                ReadbackAfter = read.Name
            };
        }

        return new GameActionApplyResult { ObservedStatus = VerificationStatus.Unverified, Message = "无法回读该战术动作。" };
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

    private static GameActionApplyResult ReadTacticSlotResult(ActionStep step)
    {
        var bound = false;
        var path = $"fm27ai.g{GameStateReader.PullGen}.tactic.ip.team.Tactic";
        var raw = BindingAccess.TryReadOrBindString($"{path}.CurrentTacticSlot", ref bound);
        var name = BindingAccess.TryReadOrBindString($"{path}.CurrentTacticSlotName", ref bound);
        int? active = int.TryParse(raw, out var index) && index is >= 0 and <= 2 ? index + 1 : null;
        if (MatchKickoffRules.IsPreMatchLineupContinueState(BindingAccess.TryReadString("continue.State")) &&
            ReadSelectedTactic() is { } selected)
            (active, name) = selected;
        var matched = int.TryParse(step.Parameters.GetValueOrDefault("slot"), out var slot) && slot == active;
        return new GameActionApplyResult
        {
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched ? $"已确认当前战术槽为 {slot}。" : $"未确认已切换到槽位 {slot}，当前槽位：{active?.ToString() ?? "未知"}。",
            ReadbackBefore = step.Parameters.GetValueOrDefault("before"),
            ReadbackAfter = active.HasValue ? $"{active} {name}".TrimEnd() : null
        };
    }

    private static int? ReadTacticSlotIndex(SIButton button)
    {
        try
        {
            var events = button.Events;
            if (events is null) return null;
            for (var i = 0; i < events.Events.Length; i++)
            {
                if (events.Events[i] is not { } context || ReadEventContextId(context) != SetTacticSlotEvent)
                    continue;
                // Each button binds its slot number relative to its own event source.
                if (NativeUiTableHelper.ReadEventSentValue(context) is { Props.Length: 0 } sent)
                    return int.TryParse(BindingAccess.FormatTypedValue(sent.Value), out var slot) ? slot : null;
                if (ReadEventProperty(context, "m_dataToSendBinding") is BindingPath binding &&
                    !string.IsNullOrEmpty(binding.Path)) return null;
                if (ReadEventProperty(context, "m_dataToSend") is TypedValue literal &&
                    int.TryParse(BindingAccess.FormatTypedValue(literal), out var direct)) return direct;
            }
        }
        catch { }
        return null;
    }
}
