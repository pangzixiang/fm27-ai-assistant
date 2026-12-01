using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class GameActionExecutor
{
    private const string SetPieceDeliveryEvent = "SetPieceRoutineDeliverySelect";
    private const string SetPieceStrategyEvent = "SetPieceStrategyConfirmed";
    private const string SetPieceDutyEvent = "EventFmxSetPieceInstrChanged";
    private const string SetPieceSecondaryEvent = "EventFmxSetPieceSecondaryInstrChanged";

    private static async Task<GameActionApplyResult> ExecuteSetPieceRoutineAsync(ActionStep step, CancellationToken ct)
    {
        var kind = step.Parameters.GetValueOrDefault("kind", string.Empty);
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty);
        if (kind.Length == 0 || operation.Length == 0) return Failed("缺少 kind / operation。");

        var ready = await MainThreadDispatcher.RunAsync(NativeSetPieceReader.EnsurePageOpen, ct);
        if (!ready) return Failed("请先打开 FM27 的定位球页面（比赛日 > 定位球），再重试。");
        await Task.Delay(500, ct);

        var submitted = await MainThreadDispatcher.RunAsync(() => operation switch
        {
            "set_delivery" => PressDelivery(step),
            "set_aim" => PressAim(step),
            "set_duty" => PressDuty(step),
            _ => false
        }, ct);
        if (!submitted) return Failed($"定位球页面未找到目标控件（{operation}）；请确认已打开正确的定位球类型。");

        await Task.Delay(900, ct);
        return await ReadbackSetPieceAsync(step, ct);
    }

    private static bool PressDelivery(ActionStep step)
    {
        var wanted = step.Parameters.GetValueOrDefault("delivery", string.Empty);
        var buttons = VisibleElements<SIButton>()
            .Where(b => NativeSetPieceReader.HasEvent(b, SetPieceDeliveryEvent))
            .OrderBy(b => b.worldBound.x)
            .ToList();
        if (buttons.Count == 0) return false;
        var button = wanted == "out" ? buttons.Last() : buttons.First();
        return PressNative(button);
    }

    private static int SelectedDeliveryIndex()
    {
        var buttons = VisibleElements<SIButton>()
            .Where(b => NativeSetPieceReader.HasEvent(b, SetPieceDeliveryEvent))
            .OrderBy(b => b.worldBound.x).ToList();
        if (buttons.Count == 0) return -1;
        try
        {
            if (buttons[0].m_group?.TryCast<ButtonGroup>() is { } group) return group.m_selected;
        }
        catch { }
        return -1;
    }

    private static bool PressAim(ActionStep step)
    {
        var wanted = step.Parameters.GetValueOrDefault("aim", string.Empty).Trim();
        var buttons = VisibleElements<SIButton>()
            .Where(b => NativeSetPieceReader.HasEvent(b, SetPieceStrategyEvent))
            .ToList();
        var button = buttons.FirstOrDefault(b => ReadVisualElementLabel(b).Trim()
            .Equals(wanted, StringComparison.OrdinalIgnoreCase));
        if (button is not null) return PressNative(button);

        var dropdown = VisibleElements<SIDropdown>().FirstOrDefault(d =>
            NativeSetPieceReader.HasEvent(d, SetPieceStrategyEvent) && d.m_choices is { Count: > 0 });
        if (dropdown is null) return false;
        var index = IndexOfChoice(dropdown, wanted);
        if (index < 0) return false;
        dropdown.OnSelectionChangedInternal(index);
        if (dropdown.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);
        return true;
    }

    private static bool PressDuty(ActionStep step)
    {
        var place = step.Parameters.GetValueOrDefault("place", string.Empty).Trim();
        var duty = step.Parameters.GetValueOrDefault("duty", string.Empty).Trim();
        var otherwise = step.Parameters.GetValueOrDefault("otherwise", string.Empty).Trim();
        var dropdowns = VisibleElements<SIDropdown>()
            .Where(d => (NativeSetPieceReader.HasEvent(d, SetPieceDutyEvent) ||
                         NativeSetPieceReader.HasEvent(d, SetPieceSecondaryEvent)) && d.m_choices is { Count: > 0 })
            .ToList();
        var target = dropdowns.FirstOrDefault(d => NativeSetPieceReader.RowLabel(d)
            .Trim().Equals(place, StringComparison.OrdinalIgnoreCase));
        if (target is null) return false;

        var index = IndexOfChoice(target, duty);
        if (index < 0) return false;
        target.OnSelectionChangedInternal(index);
        if (target.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);

        if (otherwise.Length == 0) return true;
        var secondaries = dropdowns.Where(d => NativeSetPieceReader.HasEvent(d, SetPieceSecondaryEvent)).ToList();
        var secondary = secondaries.FirstOrDefault(d => NativeSetPieceReader.RowLabel(d)
            .Trim().Equals(place, StringComparison.OrdinalIgnoreCase));
        if (secondary is null) return false;
        var otherIndex = IndexOfChoice(secondary, otherwise);
        if (otherIndex < 0) return false;
        secondary.OnSelectionChangedInternal(otherIndex);
        if (secondary.SelectionEvents is { Count: > 0 } otherEvents) BindingAccess.UiEvents?.QueueEvents(otherEvents);
        return true;
    }

    private static async Task<GameActionApplyResult> ReadbackSetPieceAsync(ActionStep step, CancellationToken ct)
    {
        var kind = step.Parameters.GetValueOrDefault("kind", string.Empty);
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty);
        var overview = await MainThreadDispatcher.RunAsync(() => NativeSetPieceReader.Read(kind, out _), ct);
        var routine = overview.Routines.FirstOrDefault();
        if (routine is null)
            return new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.Unverified,
                Message = "定位球页面已不在前台，无法回读 routine。",
                ReadbackBefore = step.Parameters.GetValueOrDefault("before")
            };

        return operation switch
        {
            "set_delivery" => new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = SelectedDeliveryIndex() ==
                                 (step.Parameters.GetValueOrDefault("delivery") == "out" ? 1 : 0)
                    ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = SelectedDeliveryIndex() < 0
                    ? "已发送传球方式，但页面没有可读的当前值，请核对。"
                    : $"定位球回读：传球方式 = {routine.Delivery ?? $"index {SelectedDeliveryIndex()}"}。",
                ReadbackAfter = routine.Delivery
            },
            "set_aim" => new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = string.Equals(routine.Aim, step.Parameters.GetValueOrDefault("aim"),
                    StringComparison.OrdinalIgnoreCase) ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = $"定位球回读：目标 = {routine.Aim ?? "未读到"}。",
                ReadbackAfter = routine.Aim
            },
            "set_duty" => new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = DutyMatches(routine, step) ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = $"定位球回读：{step.Parameters.GetValueOrDefault("place")} = " +
                          (routine.Duties.FirstOrDefault(d => d.Place.Equals(
                              step.Parameters.GetValueOrDefault("place"), StringComparison.OrdinalIgnoreCase))?.Task ?? "未读到"),
                ReadbackAfter = routine.Duties.FirstOrDefault(d => d.Place.Equals(
                    step.Parameters.GetValueOrDefault("place"), StringComparison.OrdinalIgnoreCase))?.Task
            },
            _ => new GameActionApplyResult { ObservedStatus = VerificationStatus.Unverified, Message = "未知定位球操作。" }
        };
    }

    private static bool DutyMatches(SetPieceRoutineSnapshot routine, ActionStep step)
    {
        var duty = routine.Duties.FirstOrDefault(d => d.Place.Equals(
            step.Parameters.GetValueOrDefault("place"), StringComparison.OrdinalIgnoreCase));
        if (duty is null) return false;
        if (!duty.Task.Equals(step.Parameters.GetValueOrDefault("duty"), StringComparison.OrdinalIgnoreCase)) return false;
        var otherwise = step.Parameters.GetValueOrDefault("otherwise");
        return string.IsNullOrWhiteSpace(otherwise) ||
               string.Equals(duty.Otherwise, otherwise, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<GameActionApplyResult> ExecuteClearIndividualTrainingAsync(ActionStep step,
        CancellationToken ct)
    {
        var part = (step.Parameters.GetValueOrDefault("part") ?? "focus").Trim().ToLowerInvariant();
        if (part == "intensity")
        {
            var intensityStep = step with
            {
                Kind = AssistantActionKind.ApplyIndividualTraining,
                Parameters = new Dictionary<string, string>(step.Parameters, StringComparer.OrdinalIgnoreCase)
                {
                    ["part"] = "intensity",
                    ["value"] = "-1"
                }
            };
            var result = await ExecuteIndividualTrainingAsync(intensityStep, ct);
            return result with
            {
                Message = result.ObservedStatus == VerificationStatus.Applied
                    ? "已恢复个人训练强度为自动。"
                    : result.Message
            };
        }

        var targetEvent = part switch
        {
            "role" or "position" => "EventFmxPlayerTrainingPositionChanged",
            "oop" => "EventFmxPlayerOOPTrainingRoleChanged",
            _ => "EventFmxPlayerTrainingFocusChanged"
        };
        var playerId = step.TargetPlayerId;
        var before = await MainThreadDispatcher.RunAsync(() =>
            GameStateReader.CaptureOnMainThread().Training.IndividualPlans.FirstOrDefault(p => p.PlayerId == playerId), ct);
        var beforeText = before is null ? null : $"{before.PositionRoleFocus} | {before.AdditionalFocus}";

        var submitted = await MainThreadDispatcher.RunAsync(() =>
        {
            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (doc?.rootVisualElement is null) continue;
                foreach (var dropdown in FindElementsOfType<SIDropdown>(doc.rootVisualElement))
                {
                    if (dropdown.panel is null || !dropdown.enabledInHierarchy) continue;
                    SI.Bindable.EventList? events;
                    try { events = dropdown.SelectionEvents; } catch { continue; }
                    if (events is null || events.Count == 0 || dropdown.m_choices is not { } choices) continue;
                    var matches = false;
                    for (var i = 0; i < events.Events.Length; i++)
                    {
                        var ctx = events.Events[i];
                        if (ctx is null) continue;
                        if (string.Equals(ReadEventContextId(ctx), targetEvent, StringComparison.OrdinalIgnoreCase))
                        {
                            matches = true;
                            break;
                        }
                    }
                    if (!matches || playerId is { } expected && ReadTrainingPlayerId(dropdown, events) != expected) continue;

                    for (var i = 0; i < choices.Count; i++)
                    {
                        var label = ExtractChoiceText(choices[i]).Trim();
                        var code = ReadDropdownChoiceCode(choices[i]);
                        var isNone = code == 0 || label is "无" or "None" or "-" or "—" ||
                                     label.Contains("无", StringComparison.Ordinal) ||
                                     label.Contains("None", StringComparison.OrdinalIgnoreCase);
                        if (!isNone || IsDropdownChoiceDisabled(choices[i])) continue;
                        dropdown.OnSelectionChangedInternal(i);
                        if (BindingAccess.UiEvents is { } queue) queue.QueueEvents(events);
                        return true;
                    }
                }
            }
            return false;
        }, ct);
        if (!submitted)
            return Failed("未找到「无 / None」选项；请先打开 FM27 的个人训练页并选中该球员。", beforeText);

        await Task.Delay(SettleDelayMs, ct);
        var after = await MainThreadDispatcher.RunAsync(() =>
            GameStateReader.CaptureOnMainThread().Training.IndividualPlans.FirstOrDefault(p => p.PlayerId == playerId), ct);
        return VerifyClearedIndividualTraining(step, after, beforeText, submitted: true);
    }

    private static GameActionApplyResult VerifyClearedIndividualTraining(ActionStep step,
        IndividualTrainingRecord? plan, string? before, bool submitted)
    {
        var part = (step.Parameters.GetValueOrDefault("part") ?? "focus").Trim().ToLowerInvariant();
        var actual = part switch
        {
            "intensity" => plan?.IsIntensityAutomatic == true ? "Automatic" : plan?.Intensity,
            "role" or "oop" => plan?.PositionRoleFocus,
            _ => plan?.AdditionalFocus
        };
        var cleared = part == "intensity"
            ? plan?.IsIntensityAutomatic == true
            : string.IsNullOrWhiteSpace(actual) || actual is "无" or "None" or "-" or "—" ||
              actual.Contains("无", StringComparison.Ordinal) || actual.Contains("None", StringComparison.OrdinalIgnoreCase);
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = cleared ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = cleared ? "已清除该球员的个人训练设置。" : $"尚未回读到清除结果，当前：{actual ?? "未读到"}。",
            ReadbackBefore = before,
            ReadbackAfter = actual
        };
    }
}
