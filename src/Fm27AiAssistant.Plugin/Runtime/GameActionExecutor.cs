using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Executes confirmed FM27 game actions on the main thread and verifies the result by reading back live game state.
/// </summary>
internal static class GameActionExecutor
{
    private const int SettleDelayMs = 450;

    public static async Task<GameActionApplyResult> ExecuteAndVerifyAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken)
    {
        return step.Kind switch
        {
            AssistantActionKind.ToggleTeamTacticalTweak =>
                await ExecuteTeamTweakAsync(step, cancellationToken),
            AssistantActionKind.ApplyPreMatchLineupSlot =>
                await ExecutePreMatchLineupPickAsync(step, cancellationToken),
            AssistantActionKind.ApplyPreMatchTacticSlot or
            AssistantActionKind.ApplyPreMatchRole or
            AssistantActionKind.ApplyPreMatchTeamInstruction or
            AssistantActionKind.ApplyTeamTrainingSession or
            AssistantActionKind.ApplyIndividualTraining =>
                await ExecuteBoundPropertyOrDropdownAsync(step, cancellationToken),
            _ => new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = $"当前版本尚未直接绑定动作类型 {step.Kind}，请先在 FM27 对应页面中核对并操作。"
            }
        };
    }

    public static async Task<GameActionApplyResult> ReadbackAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken)
    {
        if (step.Kind == AssistantActionKind.ToggleTeamTacticalTweak)
        {
            var tweakId = step.Parameters.GetValueOrDefault("tweakId", string.Empty);
            var turnOff = string.Equals(step.Parameters.GetValueOrDefault("turnOff", "false"), "true", StringComparison.OrdinalIgnoreCase);

            return await MainThreadDispatcher.RunAsync(() =>
            {
                var path = GameStateReader.FindMatchTacticPath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Unverified,
                        Message = "当前界面未找到比赛战术绑定节点，无法回读微调状态。"
                    };
                }

                return EvaluateTweakReadback(path, tweakId, turnOff, beforeSummary: null, submitted: false);
            }, cancellationToken);
        }

        if (step.Kind == AssistantActionKind.ApplyPreMatchLineupSlot)
        {
            return await MainThreadDispatcher.RunAsync(() =>
            {
                var slot = int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var s) ? s : -1;
                var pid = step.TargetPlayerId ?? (int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var p) ? p : -1);
                var snap = GameStateReader.CaptureOnMainThread();
                var found = snap.Tactic.Starters.FirstOrDefault(x => x.SlotIndex == slot)
                            ?? snap.Tactic.Bench.FirstOrDefault(x => x.SlotIndex == slot);
                var matched = found?.PlayerId == pid;
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
                    Message = matched
                        ? $"回读确认槽位 {slot} 已为球员 #{pid} ({found?.PlayerName})。"
                        : $"回读槽位 {slot} 当前为 {found?.PlayerName ?? "空"} (#{found?.PlayerId})，尚未确认变更。",
                    ReadbackAfter = found is null ? "空" : $"{found.PlayerName} (#{found.PlayerId})"
                };
            }, cancellationToken);
        }

        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = VerificationStatus.Unverified,
            Message = "已请求回读，但该动作需在对应 FM27 页面刷新确认。"
        };
    }

    private static async Task<GameActionApplyResult> ExecuteTeamTweakAsync(
        ActionStep step,
        CancellationToken cancellationToken)
    {
        var tweakId = step.Parameters.GetValueOrDefault("tweakId", string.Empty);
        var turnOff = string.Equals(step.Parameters.GetValueOrDefault("turnOff", "false"), "true", StringComparison.OrdinalIgnoreCase);

        var submitResult = await MainThreadDispatcher.RunAsync<(bool Submitted, string? Path, string Before, string? Error)>(() =>
        {
            if (!Enum.TryParse<FM.UI.TacticalTweak>(tweakId, ignoreCase: true, out var enumId))
            {
                return (false, null, string.Empty, $"未知 TacticalTweak 枚举值：{tweakId}");
            }

            var optionsVal = BindingAccess.TryGetValue("data.TacticalTweakTeamOptions");
            if (optionsVal is null)
            {
                BindingAccess.TryBindPath("data.TacticalTweakTeamOptions");
                return (false, null, string.Empty, "比赛日微调列表 data.TacticalTweakTeamOptions 刚发起绑定，请稍候 1 秒重试。");
            }

            FM.UI.TacticalTweakEntry? entry = null;
            var entries = optionsVal.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<FM.UI.TacticalTweakEntry>>();
            for (var i = 0; i < (entries?.Count ?? 0); i++)
            {
                if (entries![i] is not null && entries[i].TweakID == enumId)
                {
                    entry = entries[i];
                    break;
                }
            }

            if (entry is null)
            {
                return (false, null, string.Empty, $"当前比赛未提供微调项 {enumId}。");
            }

            var path = GameStateReader.FindMatchTacticPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                return (false, null, string.Empty, "绑定树中未找到 FM.UI.MatchTacticReference（请确认处于比赛画面）。");
            }

            var tactic = BindingAccess.TryGetValue(path)?.Get()?.TryCast<FM.UI.MatchTacticReference>();
            if (tactic is null)
            {
                return (false, null, string.Empty, $"节点 {path} 不是有效的 MatchTacticReference。");
            }

            var (_, beforeActive, beforePending) = GameStateReader.ReadMatchTweaks(path);
            var beforeSummary = $"Active=[{string.Join(",", beforeActive)}] Pending=[{string.Join(",", beforePending.Select(p => $"{p.Operation}:{p.TweakId}"))}]";

            var events = BindingAccess.Events;
            if (events is null)
            {
                return (false, path, beforeSummary, "EventSubsystem 不可用。");
            }

            var evt = new FM.UI.ToggleTacticalTweakEvent
            {
                Target = tactic,
                Tweak = entry,
                TurnOff = turnOff
            };
            events.SendEvent(evt.TryCast<SI.Core.EventBase>());
            Plugin.Log?.LogInfo($"[Fm27AiAssistant] Sent ToggleTacticalTweakEvent {enumId} TurnOff={turnOff}");
            return (true, path, beforeSummary, (string?)null);
        }, cancellationToken);

        if (!submitResult.Submitted || submitResult.Error is not null)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = submitResult.Error ?? "发送微调事件失败。",
                ReadbackBefore = submitResult.Before
            };
        }

        await Task.Delay(SettleDelayMs, cancellationToken);

        return await MainThreadDispatcher.RunAsync(() =>
            EvaluateTweakReadback(submitResult.Path!, tweakId, turnOff, submitResult.Before, submitted: true),
            cancellationToken);
    }

    private static GameActionApplyResult EvaluateTweakReadback(
        string matchTacticPath,
        string tweakId,
        bool turnOff,
        string? beforeSummary,
        bool submitted)
    {
        var (_, active, pending) = GameStateReader.ReadMatchTweaks(matchTacticPath);
        var afterSummary = $"Active=[{string.Join(",", active)}] Pending=[{string.Join(",", pending.Select(p => $"{p.Operation}:{p.TweakId}"))}]";

        var isActive = active.Any(a => string.Equals(a, tweakId, StringComparison.OrdinalIgnoreCase));
        var isPendingApply = pending.Any(p =>
            string.Equals(p.TweakId, tweakId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Operation, "Apply", StringComparison.OrdinalIgnoreCase));
        var isPendingRemove = pending.Any(p =>
            string.Equals(p.TweakId, tweakId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Operation, "Remove", StringComparison.OrdinalIgnoreCase));

        if (!turnOff)
        {
            if (isActive)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"已回读确认微调 {tweakId} 在比赛中【已生效】。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }

            if (isPendingApply)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.PendingInGame,
                    Message = $"已回读确认微调 {tweakId} 进入游戏【待生效】队列（将在比赛中断/确认后应用）。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }
        }
        else
        {
            if (!isActive && !isPendingApply && !isPendingRemove)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"已回读确认微调 {tweakId} 已【停用】。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }

            if (isPendingRemove)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.PendingInGame,
                    Message = $"已回读确认微调 {tweakId} 的取消操作进入游戏【待生效】队列。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }
        }

        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = VerificationStatus.Unverified,
            Message = $"已发送事件，但暂未从 TacticActiveTweaks/TacticPendingTweakOps 确认 {tweakId} 状态（{afterSummary}）。请先回读，勿盲目重复提交。",
            ReadbackBefore = beforeSummary,
            ReadbackAfter = afterSummary
        };
    }

    private static async Task<GameActionApplyResult> ExecutePreMatchLineupPickAsync(
        ActionStep step,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var slotIndex))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = "缺少有效的 slotIndex 参数。"
            };
        }

        var playerId = step.TargetPlayerId ?? (int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : -1);
        if (playerId <= 0)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = "缺少有效的 playerId 参数。"
            };
        }

        var submit = await MainThreadDispatcher.RunAsync<(bool Submitted, string? Error)>(() =>
        {
            var queue = BindingAccess.UiEvents;
            if (queue is null)
            {
                return (false, "UIEventQueue 不可用。");
            }

            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (doc?.rootVisualElement is null)
                {
                    continue;
                }

                foreach (var dropdown in FindElementsOfType<SIDropdown>(doc.rootVisualElement))
                {
                    SI.Bindable.EventList? events;
                    try { events = dropdown.SelectionEvents; } catch { continue; }
                    if (events is null || events.Count == 0)
                    {
                        continue;
                    }

                    string? evtType;
                    try { evtType = events.Events[0]?.GetIl2CppType().Name; } catch { continue; }
                    if (evtType is null || !evtType.StartsWith("TacticTeamSelectionDropdown", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var matchedRow = FindSelectionRow(dropdown.m_choices, slotIndex, playerId, depth: 2);
                    if (matchedRow is null)
                    {
                        continue;
                    }

                    dropdown.UpdateDropdownSelectionBinding(matchedRow);
                    queue.QueueEvents(events);
                    return (true, null);
                }
            }

            return (false, $"当前屏幕未找到包含槽位 {slotIndex} / 球员 #{playerId} 的战术选人下拉列表（请打开 FM27 战术界面后重试）。");
        }, cancellationToken);

        if (!submit.Submitted)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = submit.Error ?? "选人失败。"
            };
        }

        await Task.Delay(SettleDelayMs, cancellationToken);
        return await ReadbackAsync(step, new GameSnapshot(), cancellationToken);
    }

    private static async Task<GameActionApplyResult> ExecuteBoundPropertyOrDropdownAsync(
        ActionStep step,
        CancellationToken cancellationToken)
    {
        var bindingPath = step.Parameters.GetValueOrDefault("bindingPath", string.Empty);
        var valueText = step.Parameters.GetValueOrDefault("value", step.Parameters.GetValueOrDefault("sessionName", step.Parameters.GetValueOrDefault("additionalFocus", string.Empty)));

        if (string.IsNullOrWhiteSpace(bindingPath))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = $"动作「{step.Title}」未指定可写 bindingPath，请先打开对应 FM27 页面刷新绑定上下文。"
            };
        }

        var writeAttempt = await MainThreadDispatcher.RunAsync(() =>
        {
            var before = BindingAccess.TryReadString(bindingPath) ?? "<未绑定>";
            if (int.TryParse(valueText, out var intVal))
            {
                var ok = BindingAccess.TrySetValue(bindingPath, TypedValue.Create(intVal));
                return (ok, before, ok ? null : $"无法写入路径 {bindingPath}");
            }

            if (bool.TryParse(valueText, out var boolVal))
            {
                var ok = BindingAccess.TrySetValue(bindingPath, TypedValue.Create(boolVal));
                return (ok, before, ok ? null : $"无法写入路径 {bindingPath}");
            }

            var okStr = BindingAccess.TrySetValue(bindingPath, TypedValue.Create(valueText));
            return (okStr, before, okStr ? null : $"路径 {bindingPath} 未在当前页面绑定或不支持字符串直接写入。");
        }, cancellationToken);

        if (!writeAttempt.Item1)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = writeAttempt.Item3 ?? "写入失败。",
                ReadbackBefore = writeAttempt.before
            };
        }

        await Task.Delay(SettleDelayMs, cancellationToken);

        return await MainThreadDispatcher.RunAsync(() =>
        {
            var after = BindingAccess.TryReadString(bindingPath) ?? "<空>";
            var changed = !string.Equals(writeAttempt.before, after, StringComparison.OrdinalIgnoreCase);
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = changed ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = changed
                    ? $"已写入并回读确认：{writeAttempt.before} -> {after}"
                    : $"已提交至 {bindingPath}，但回读值仍为 {after}，请核对游戏页面。",
                ReadbackBefore = writeAttempt.before,
                ReadbackAfter = after
            };
        }, cancellationToken);
    }

    private static IEnumerable<T> FindElementsOfType<T>(VisualElement root) where T : VisualElement
    {
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            T? cast = null;
            try { cast = cur.TryCast<T>(); } catch { }
            if (cast is not null)
            {
                yield return cast;
            }

            try
            {
                var h = cur.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--)
                {
                    stack.Push(h.ElementAt(i));
                }
            }
            catch { }
        }
    }

    private static TypedValue? FindSelectionRow(Il2CppSystem.Collections.Generic.List<TypedValue>? rows, int slot, int player, int depth)
    {
        if (rows is null || depth == 0)
        {
            return null;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (RowMatchesSelection(row, slot, player))
            {
                return row;
            }
        }

        return null;
    }

    private static bool RowMatchesSelection(TypedValue? row, int slot, int player)
    {
        try
        {
            var rec = row?.Get()?.TryCast<DynamicReference>();
            if (rec is null)
            {
                return false;
            }

            var fields = BindingAccess.ReadDynamicRecordFields(rec);
            if (fields.TryGetValue("TeamSelectionIndex", out var s) &&
                fields.TryGetValue("Index", out var p) &&
                s == slot.ToString() &&
                p == player.ToString())
            {
                return true;
            }

            var displayId = BindingAccess.TryGetIdentifierId("DisplayValue");
            if (displayId.HasValue && rec[displayId.Value]?.Get()?.TryCast<DynamicReference>() is { } inner)
            {
                var innerFields = BindingAccess.ReadDynamicRecordFields(inner);
                return innerFields.TryGetValue("TeamSelectionIndex", out var s2) &&
                       innerFields.TryGetValue("Index", out var p2) &&
                       s2 == slot.ToString() &&
                       p2 == player.ToString();
            }
        }
        catch
        {
        }

        return false;
    }
}
