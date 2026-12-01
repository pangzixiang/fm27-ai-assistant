using System.Text.Json;
using FM.UI;
using FM.UI.Widgets;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Safe, opt-in controller for FM27's Official In-Game Editor (IGE / 官方核武).
/// Strictly respects FM27's native IGE entitlement & save toggle: never unlocks or bypasses IGE.
/// Players who do not own or enable Official IGE are 100% unaffected.
/// </summary>
internal static class NativeIgeController
{
    public static bool IsOfficialIgeAvailableOnMainThread()
    {
        try
        {
            if (FindIgePanelRootOnMainThread() is not null)
                return true;

            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.name == "dashboard-hud-edit-button" && el.TryCast<SIButton>() is { } btn &&
                    NativeGameFlow.DescribeButtonEvents(btn).Contains("OpenIGEPanel", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    public static async Task<IgePanelStateSnapshot> QueryIgePanelStateAsync(string? requestJson, CancellationToken ct)
    {
        var targetType = "current";
        int? targetId = null;
        string? targetName = null;
        string? tab = null;
        var openPanel = true;

        try
        {
            if (!string.IsNullOrWhiteSpace(requestJson))
            {
                using var doc = JsonDocument.Parse(requestJson);
                var r = doc.RootElement;
                if (r.TryGetProperty("target_type", out var tt) && tt.ValueKind == JsonValueKind.String) targetType = tt.GetString()!.Trim().ToLowerInvariant();
                if (r.TryGetProperty("target_id", out var tid) && tid.ValueKind == JsonValueKind.Number) targetId = tid.GetInt32();
                if (r.TryGetProperty("target_name", out var tn) && tn.ValueKind == JsonValueKind.String) targetName = tn.GetString();
                if (r.TryGetProperty("tab", out var tb) && tb.ValueKind == JsonValueKind.String) tab = tb.GetString();
                if (r.TryGetProperty("open_panel", out var op) && op.ValueKind is JsonValueKind.True or JsonValueKind.False) openPanel = op.GetBoolean();
            }
        }
        catch { }

        if (!await MainThreadDispatcher.RunAsync(IsOfficialIgeAvailableOnMainThread, ct))
        {
            return new IgePanelStateSnapshot
            {
                IsIgeAvailable = false,
                IsIgePanelOpen = false,
                TargetType = targetType,
                Note = "Official In-Game Editor (IGE) is not enabled in this save or not owned. Regular gameplay tools remain unaffected."
            };
        }

        await NavigateToTargetAsync(targetType, targetId, targetName, ct);

        if (openPanel)
        {
            await EnsureIgePanelOpenAsync(ct);
            if (!string.IsNullOrWhiteSpace(tab))
            {
                await MainThreadDispatcher.RunAsync(() => TryClickIgeTabOrButtonOnMainThread(tab), ct);
                await Task.Delay(400, ct);
            }
        }

        return await MainThreadDispatcher.RunAsync(() => ReadCurrentIgePanelOnMainThread(targetType), ct);
    }

    public static async Task<GameActionApplyResult> ExecuteIgeEditAsync(ActionStep step, CancellationToken ct)
    {
        if (!await MainThreadDispatcher.RunAsync(IsOfficialIgeAvailableOnMainThread, ct))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Message = "Official In-Game Editor (IGE) is not enabled in this save or not owned."
            };
        }

        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        if (op == "close_panel")
        {
            var closed = await MainThreadDispatcher.RunAsync(TryCloseIgePanelOnMainThread, ct);
            return new GameActionApplyResult
            {
                Submitted = closed,
                ObservedStatus = closed ? VerificationStatus.Applied : VerificationStatus.Failed,
                Message = closed ? "Closed Official IGE panel." : "Official IGE panel close button not found."
            };
        }

        var targetType = step.Parameters.GetValueOrDefault("targetType", "current").Trim().ToLowerInvariant();
        int? targetId = int.TryParse(step.Parameters.GetValueOrDefault("targetId"), out var tid) ? tid : null;
        var targetName = step.Parameters.GetValueOrDefault("targetName");
        var tab = step.Parameters.GetValueOrDefault("tab");
        var fieldName = step.Parameters.GetValueOrDefault("fieldName", string.Empty).Trim();
        var value = step.Parameters.GetValueOrDefault("value", string.Empty).Trim();

        await NavigateToTargetAsync(targetType, targetId, targetName, ct);
        await EnsureIgePanelOpenAsync(ct);

        if (!string.IsNullOrWhiteSpace(tab))
        {
            await MainThreadDispatcher.RunAsync(() => TryClickIgeTabOrButtonOnMainThread(tab), ct);
            await Task.Delay(450, ct);
        }

        var (ok, detail) = await MainThreadDispatcher.RunAsync(() => ApplyIgeControlEditOnMainThread(op, fieldName, value), ct);
        if (!ok)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = detail
            };
        }

        await Task.Delay(450, ct);
        await MainThreadDispatcher.RunAsync(() =>
        {
            if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
                FMDialogHandler.Instance?.PressPrimaryButton(null);
        }, ct);

        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Applied,
            Message = detail,
            ReadbackAfter = value
        };
    }

    public static async Task<GameActionApplyResult> ExecuteIgeQuickActionAsync(ActionStep step, CancellationToken ct)
    {
        if (!await MainThreadDispatcher.RunAsync(IsOfficialIgeAvailableOnMainThread, ct))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Message = "Official In-Game Editor (IGE) is not enabled in this save or not owned."
            };
        }

        var action = step.Parameters.GetValueOrDefault("action", string.Empty).Trim().ToLowerInvariant();
        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var playerName = step.Parameters.GetValueOrDefault("playerName");

        var isPlayerAction = action is "heal_player" or "remove_ban" or "set_ca_pa" or "move_player_to_club";
        var navTarget = action == "toggle_unsackable" ? "current" : (isPlayerAction ? "player" : "club");
        await NavigateToTargetAsync(navTarget, playerId, playerName, ct);
        await EnsureIgePanelOpenAsync(ct);

        var applied = new List<string>();
        switch (action)
        {
            case "heal_player":
                if (await ClickAnyMatchingIgeActionAsync(new[] { "移除所有伤病", "治愈", "伤病", "Heal", "Remove All Injuries", "Remove Injury" }, ct))
                    applied.Add("healed");
                break;
            case "heal_all_squad":
                if (await ClickAnyMatchingIgeActionAsync(new[] { "移除所有伤病", "治愈全队", "解除伤病", "Heal Team", "Heal All", "Remove All Injuries" }, ct))
                    applied.Add("healed_squad");
                break;
            case "remove_ban":
                if (await ClickAnyMatchingIgeActionAsync(new[] { "移除所有禁赛", "解除停赛", "取消停赛", "Remove Ban", "Remove All Bans" }, ct))
                    applied.Add("ban_removed");
                break;
            case "max_morale_and_familiarity":
                if (await ClickAnyMatchingIgeActionAsync(new[] { "最大化战术理解力", "战术熟练度", "Tactical Familiarity" }, ct))
                    applied.Add("familiarity_maxed");
                if (await ClickAnyMatchingIgeActionAsync(new[] { "提升球队磨合度", "Team Cohesion" }, ct))
                    applied.Add("cohesion_boosted");
                if (await ClickAnyMatchingIgeActionAsync(new[] { "移除所有不满", "Remove All Unhappiness" }, ct))
                    applied.Add("unhappiness_removed");
                var (moraleOk, _) = await MainThreadDispatcher.RunAsync(
                    () => ApplyIgeControlEditOnMainThread("select_option", "修改所有士气", "完美"), ct);
                if (moraleOk) applied.Add("morale_perfect");
                break;
            case "toggle_unsackable":
            {
                var want = !bool.TryParse(step.Parameters.GetValueOrDefault("enabled"), out var e) || e;
                var (ok, msg) = await MainThreadDispatcher.RunAsync(
                    () => ApplyIgeControlEditOnMainThread("click_action", "不可解雇", string.Empty) is { Ok: true } r0 ? r0
                        : ApplyIgeControlEditOnMainThread("toggle", "不可解雇", want.ToString()) is { Ok: true } r1 ? r1
                        : ApplyIgeControlEditOnMainThread("click_action", "Unsackable", string.Empty) is { Ok: true } r2 ? r2
                        : ApplyIgeControlEditOnMainThread("toggle", "Unsackable", want.ToString()), ct);
                if (ok) applied.Add(msg);
                break;
            }
            case "set_ca_pa":
                await MainThreadDispatcher.RunAsync(() => TryClickIgeTabOrButtonOnMainThread("球员属性") || TryClickIgeTabOrButtonOnMainThread("Attributes"), ct);
                await Task.Delay(400, ct);
                if (step.Parameters.TryGetValue("ca", out var ca))
                {
                    var (ok, _) = await MainThreadDispatcher.RunAsync(
                        () => ApplyIgeControlEditOnMainThread("set_field", "当前能力", ca) is { Ok: true } r1 ? r1
                            : ApplyIgeControlEditOnMainThread("set_field", "Current Ability", ca), ct);
                    if (ok) applied.Add($"CA={ca}");
                }
                if (step.Parameters.TryGetValue("pa", out var pa))
                {
                    var (ok, _) = await MainThreadDispatcher.RunAsync(
                        () => ApplyIgeControlEditOnMainThread("set_field", "潜力", pa) is { Ok: true } r1 ? r1
                            : ApplyIgeControlEditOnMainThread("set_field", "Potential Ability", pa), ct);
                    if (ok) applied.Add($"PA={pa}");
                }
                break;
            case "set_finances":
                await MainThreadDispatcher.RunAsync(() => TryClickIgeTabOrButtonOnMainThread("财政") || TryClickIgeTabOrButtonOnMainThread("Finances"), ct);
                await Task.Delay(400, ct);
                foreach (var (param, zh, en) in new[]
                {
                    ("bank_balance", "银行余额", "Balance"),
                    ("transfer_budget", "转会预算", "Transfer Budget"),
                    ("wage_budget", "工资预算", "Wage Budget")
                })
                {
                    if (!step.Parameters.TryGetValue(param, out var val)) continue;
                    var (ok, _) = await MainThreadDispatcher.RunAsync(
                        () => ApplyIgeControlEditOnMainThread("set_field", zh, val) is { Ok: true } r1 ? r1
                            : ApplyIgeControlEditOnMainThread("set_field", en, val), ct);
                    if (ok) applied.Add($"{param}={val}");
                }
                break;
            case "set_facilities":
                await MainThreadDispatcher.RunAsync(() => TryClickIgeTabOrButtonOnMainThread("设施") || TryClickIgeTabOrButtonOnMainThread("Facilities"), ct);
                await Task.Delay(400, ct);
                foreach (var (param, zh, en) in new[]
                {
                    ("training_facilities", "训练设施", "Training Facilities"),
                    ("youth_facilities", "青训设施", "Youth Facilities"),
                    ("youth_recruitment", "青年招募", "Youth Recruitment")
                })
                {
                    if (!step.Parameters.TryGetValue(param, out var val)) continue;
                    var (ok, _) = await MainThreadDispatcher.RunAsync(
                        () => ApplyIgeControlEditOnMainThread("set_field", zh, val) is { Ok: true } r1 ? r1
                            : ApplyIgeControlEditOnMainThread("set_field", en, val), ct);
                    if (ok) applied.Add($"{param}={val}");
                }
                break;
            case "move_player_to_club":
                if (await ClickAnyMatchingIgeActionAsync(new[] { "转会到其他球队", "转会至", "移至", "Move to My Club", "Move to Other Club", "IgeMovePerson" }, ct))
                    applied.Add("move_triggered");
                break;
        }

        return new GameActionApplyResult
        {
            Submitted = applied.Count > 0,
            ObservedStatus = applied.Count > 0 ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = applied.Count > 0
                ? $"Official IGE quick action '{action}' applied: {string.Join(", ", applied)}."
                : $"Could not locate matching Official IGE control for '{action}'. Call get_ige_panel_state to inspect exact visible IGE tabs/actions/fields."
        };
    }

    private static async Task NavigateToTargetAsync(string targetType, int? targetId, string? targetName, CancellationToken ct)
    {
        if (targetType is "player" or "staff" or "club")
        {
            var closed = await MainThreadDispatcher.RunAsync(TryCloseIgePanelOnMainThread, ct);
            if (closed) await Task.Delay(400, ct);
        }

        if (targetType is "player" or "staff" && (targetId.HasValue || !string.IsNullOrWhiteSpace(targetName)))
        {
            _lastOpenedIgeRoot = null;
            if (targetType == "player")
            {
                await NativeScreenNavigation.NavigateAsync("squad", null, ct);
                await Task.Delay(450, ct);
            }
            await NativeFormAndPersonHelper.OpenPersonProfileAsync(targetId, targetName, ct);
            await Task.Delay(450, ct);
        }
        else if (targetType == "club")
        {
            _lastOpenedIgeRoot = null;
            // Click ClubButton in top HUD to open Club Overview (where Official IGE edits Club data)
            var clickedClub = await MainThreadDispatcher.RunAsync(() =>
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (el.name == "ClubButton" && NativeUiTableHelper.IsShown(el) && el.enabledInHierarchy &&
                        el.TryCast<SIButton>() is { } btn &&
                        NativeGameFlow.DescribeButtonEvents(btn).Contains("OpenPanel", StringComparison.OrdinalIgnoreCase))
                    {
                        try { btn.SimulateButtonClick(true); return true; } catch { }
                    }
                }
                return false;
            }, ct);
            if (!clickedClub)
                await NativeScreenNavigation.NavigateAsync("board", null, ct);
            await Task.Delay(600, ct);
        }
    }

    private static VisualElement? _lastOpenedIgeRoot;

    private static async Task EnsureIgePanelOpenAsync(CancellationToken ct)
    {
        if (await MainThreadDispatcher.RunAsync(() => FindIgePanelRootOnMainThread() is not null, ct))
            return;

        HashSet<nint> beforeShownPtrs = await MainThreadDispatcher.RunAsync(() =>
        {
            var set = new HashSet<nint>();
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (NativeUiTableHelper.IsShown(el))
                    set.Add(el.Pointer);
            }
            return set;
        }, ct);

        await MainThreadDispatcher.RunAsync(() =>
        {
            SIButton? targetBtn = null;
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.name == "dashboard-hud-edit-button" && NativeUiTableHelper.IsShown(el) && el.enabledInHierarchy &&
                    el.TryCast<SIButton>() is { } btn)
                {
                    targetBtn = btn; // take topmost/last matching HUD edit button
                }
            }
            if (targetBtn is not null)
            {
                try { targetBtn.SimulateButtonClick(true); } catch { }
            }
        }, ct);
        await Task.Delay(750, ct);

        bool TryCaptureOpenedRoot()
        {
            if (FindIgePanelRootOnMainThread() is not null) return true;
            VisualElement? best = null;
            int bestScore = 0;
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || beforeShownPtrs.Contains(el.Pointer)) continue;
                if (IsInsideDashboardHud(el)) continue;
                var interactiveCount = CountInteractiveDescendants(el);
                if (interactiveCount >= 2 && interactiveCount > bestScore)
                {
                    bestScore = interactiveCount;
                    best = el;
                }
            }
            if (best is not null)
            {
                _lastOpenedIgeRoot = best;
                return true;
            }
            return false;
        }

        var opened = await MainThreadDispatcher.RunAsync(TryCaptureOpenedRoot, ct);
        if (!opened)
        {
            // Wait a bit longer in case IGE panel animates/loads asynchronously (never double-click!)
            await Task.Delay(750, ct);
            await MainThreadDispatcher.RunAsync(TryCaptureOpenedRoot, ct);
        }
    }

    private static bool IsInsideDashboardHud(VisualElement el)
    {
        for (var cur = el; cur is not null; cur = cur.parent)
        {
            var n = cur.name ?? string.Empty;
            if (n.Contains("dashboard-hud", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static int CountInteractiveDescendants(VisualElement root)
    {
        int count = 0;
        WalkSubtree(root, el =>
        {
            if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) return;
            if (el.TryCast<SIButton>() is not null || el.TryCast<SICheckBox>() is not null ||
                el.TryCast<FMCombobox>() is not null || el.TryCast<BindableTextEditBox>() is not null ||
                el.TryCast<SIDropdown>() is not null)
            {
                count++;
            }
        });
        return count;
    }

    private static VisualElement? FindIgePanelRootOnMainThread()
    {
        if (_lastOpenedIgeRoot is not null && NativeUiTableHelper.IsShown(_lastOpenedIgeRoot) &&
            CountInteractiveDescendants(_lastOpenedIgeRoot) >= 2)
        {
            return _lastOpenedIgeRoot;
        }

        VisualElement? best = null;
        int bestScore = 0;
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el) || IsInsideDashboardHud(el)) continue;
            var name = el.name ?? string.Empty;
            if ((name.Contains("IGE", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("InGameEditor", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("EditorPanel", StringComparison.OrdinalIgnoreCase)) &&
                !name.Equals("dashboard-hud-edit-button", StringComparison.OrdinalIgnoreCase))
            {
                var count = CountInteractiveDescendants(el);
                if (count >= 2 && count > bestScore)
                {
                    bestScore = count;
                    best = el;
                }
            }
        }
        if (best is not null)
            _lastOpenedIgeRoot = best;
        return best;
    }

    private static IgePanelStateSnapshot ReadCurrentIgePanelOnMainThread(string targetType)
    {
        var root = FindIgePanelRootOnMainThread();
        var isOpen = root is not null;
        var tabs = new List<string>();
        var actions = new List<string>();
        var fields = new List<IgeFieldEntry>();
        var title = string.Empty;

        if (root is not null)
        {
            var seenActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            WalkSubtree(root, el =>
            {
                if (!NativeUiTableHelper.IsShown(el)) return;
                if (string.IsNullOrEmpty(title) && (el.name?.Contains("title", StringComparison.OrdinalIgnoreCase) ?? false) &&
                    el.TryCast<TextElement>() is { } te && !string.IsNullOrWhiteSpace(te.text))
                {
                    title = BindingAccess.CleanRichText(te.text);
                }
                else if (el.enabledInHierarchy && el.TryCast<SIButton>() is { } btn)
                {
                    var text = NativeGameFlow.ReadButtonText(btn);
                    if (string.IsNullOrWhiteSpace(text)) return;
                    if (el.name?.Contains("tab", StringComparison.OrdinalIgnoreCase) ?? false)
                    {
                        if (!tabs.Contains(text, StringComparer.OrdinalIgnoreCase)) tabs.Add(text);
                    }
                    else if (seenActions.Add(text))
                    {
                        actions.Add(text);
                    }
                }
                else if (el.enabledInHierarchy && el.TryCast<SICheckBox>() is { } cb)
                {
                    var label = GuessFieldLabel(el);
                    if (!string.IsNullOrWhiteSpace(label) && seenFields.Add("cb:" + label))
                        fields.Add(new IgeFieldEntry { Label = label, Kind = "checkbox", CurrentValue = cb.value.ToString(), ControlName = el.name });
                }
                else if (el.enabledInHierarchy && el.TryCast<FMCombobox>() is { m_numericInput: not null } box)
                {
                    var label = GuessFieldLabel(el);
                    if (!string.IsNullOrWhiteSpace(label) && seenFields.Add("num:" + label))
                        fields.Add(new IgeFieldEntry { Label = label, Kind = "number", CurrentValue = box.m_numericInput.value.ToString(), ControlName = el.name });
                }
                else if (el.enabledInHierarchy && el.TryCast<BindableTextEditBox>() is { m_textField: not null } tb)
                {
                    var label = GuessFieldLabel(el);
                    if (!string.IsNullOrWhiteSpace(label) && seenFields.Add("txt:" + label))
                        fields.Add(new IgeFieldEntry { Label = label, Kind = "text", CurrentValue = tb.m_textField.value ?? string.Empty, ControlName = el.name });
                }
                else if (el.enabledInHierarchy && el.TryCast<SIDropdown>() is { m_choices: { Count: > 0 } } dd)
                {
                    var label = GuessFieldLabel(el);
                    if (!string.IsNullOrWhiteSpace(label) && seenFields.Add("dd:" + label))
                    {
                        var choices = new List<string>();
                        for (var i = 0; i < Math.Min(dd.m_choices.Count, 20); i++)
                        {
                            var c = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(dd.m_choices[i]));
                            if (!string.IsNullOrWhiteSpace(c)) choices.Add(c);
                        }
                        fields.Add(new IgeFieldEntry { Label = label, Kind = "dropdown", CurrentValue = dd.SelectedIndex.ToString(), ControlName = el.name, Choices = choices });
                    }
                }
            });
        }

        return new IgePanelStateSnapshot
        {
            IsIgeAvailable = true,
            IsIgePanelOpen = isOpen,
            TargetType = targetType,
            TargetTitle = title,
            Tabs = tabs,
            Actions = actions.Take(40).ToList(),
            Fields = fields.Take(60).ToList(),
            Note = isOpen ? null : "Official IGE is enabled; open panel or switch to a Club/Player/Staff screen to inspect editable fields."
        };
    }

    private static (bool Ok, string Message) ApplyIgeControlEditOnMainThread(string op, string fieldName, string value)
    {
        var root = FindIgePanelRootOnMainThread();
        if (root is null)
            return (false, "Official IGE panel is not currently open.");

        var matched = false;
        var message = $"Field or action '{fieldName}' was not found on the current Official IGE panel.";

        WalkSubtree(root, el =>
        {
            if (matched || !NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) return;

            if (op == "click_action" && el.TryCast<SIButton>() is { } btn)
            {
                var text = NativeGameFlow.ReadButtonText(btn);
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                if (text.Contains(fieldName, StringComparison.OrdinalIgnoreCase) ||
                    ev.Contains(fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    try { btn.SimulateButtonClick(true); } catch { }
                    matched = true;
                    message = $"Clicked Official IGE action '{text}'.";
                }
            }
            else if (op == "toggle" && el.TryCast<SICheckBox>() is { } cb)
            {
                var label = GuessFieldLabel(el);
                if (label.Contains(fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    var want = bool.TryParse(value, out var b) ? b : !cb.value;
                    if (cb.value != want) cb.SimulateCheckboxClick();
                    matched = true;
                    message = $"Toggled Official IGE '{label}' -> {want}.";
                }
            }
            else if (op == "set_field" && el.TryCast<FMCombobox>() is { m_numericInput: not null } box &&
                     long.TryParse(value, out var longVal))
            {
                var label = GuessFieldLabel(el);
                if (label.Contains(fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    if (NativeFormAndPersonHelper.SetComboboxLongOnMainThread(box, longVal))
                    {
                        matched = true;
                        message = $"Set Official IGE numeric field '{label}' -> {longVal}.";
                    }
                }
            }
            else if (op == "set_field" && el.TryCast<BindableTextEditBox>() is { m_textField: not null } tb)
            {
                var label = GuessFieldLabel(el);
                if (label.Contains(fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    tb.m_textField.value = value;
                    if (tb.OnSubmitEvents is { Count: > 0 } evs && BindingAccess.UiEvents is { } q)
                        q.QueueEvents(evs);
                    matched = true;
                    message = $"Set Official IGE text field '{label}' -> '{value}'.";
                }
            }
            else if (op == "select_option" && el.TryCast<SIDropdown>() is { m_choices: { Count: > 0 } } dd)
            {
                var label = GuessFieldLabel(el);
                if (label.Contains(fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    for (var i = 0; i < dd.m_choices.Count; i++)
                    {
                        var choiceText = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(dd.m_choices[i]));
                        if (choiceText.Contains(value, StringComparison.OrdinalIgnoreCase))
                        {
                            dd.OnSelectionChangedInternal(i);
                            if (dd.SelectionEvents is { Count: > 0 } sel && BindingAccess.UiEvents is { } q)
                                q.QueueEvents(sel);
                            matched = true;
                            message = $"Selected Official IGE option '{choiceText}' on '{label}'.";
                            break;
                        }
                    }
                }
            }
        });

        return (matched, message);
    }

    private static async Task<bool> ClickAnyMatchingIgeActionAsync(string[] keywords, CancellationToken ct)
    {
        foreach (var kw in keywords)
        {
            var (ok, _) = await MainThreadDispatcher.RunAsync(() => ApplyIgeControlEditOnMainThread("click_action", kw, string.Empty), ct);
            if (ok)
            {
                await Task.Delay(450, ct);
                await MainThreadDispatcher.RunAsync(() =>
                {
                    if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
                        FMDialogHandler.Instance?.PressPrimaryButton(null);
                }, ct);
                return true;
            }
        }
        return false;
    }

    private static bool TryClickIgeTabOrButtonOnMainThread(string label)
    {
        var root = FindIgePanelRootOnMainThread();
        if (root is null) return false;
        var clicked = false;
        WalkSubtree(root, el =>
        {
            if (clicked || !NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) return;
            if (el.TryCast<SIButton>() is { } btn &&
                NativeGameFlow.ReadButtonText(btn).Contains(label, StringComparison.OrdinalIgnoreCase))
            {
                try { btn.SimulateButtonClick(true); clicked = true; } catch { }
            }
        });
        return clicked;
    }

    private static bool TryCloseIgePanelOnMainThread()
    {
        var root = FindIgePanelRootOnMainThread();
        if (root is null) return false;
        var closed = false;
        WalkSubtree(root, el =>
        {
            if (closed || !NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) return;
            if (el.TryCast<SIButton>() is { } btn)
            {
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                var text = NativeGameFlow.ReadButtonText(btn);
                if (ev.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase) ||
                    ev.Contains("Cancel", StringComparison.OrdinalIgnoreCase) ||
                    ev.Contains("Close", StringComparison.OrdinalIgnoreCase) ||
                    text.Equals("关闭", StringComparison.OrdinalIgnoreCase) ||
                    text.Equals("取消", StringComparison.OrdinalIgnoreCase) ||
                    text.Equals("Close", StringComparison.OrdinalIgnoreCase) ||
                    text.Equals("X", StringComparison.OrdinalIgnoreCase))
                {
                    try { btn.SimulateButtonClick(true); closed = true; } catch { }
                }
            }
        });
        if (!closed)
        {
            // Fallback: toggle dashboard-hud-edit-button or click BackButton
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if ((el.name == "BackButton" || el.name == "close-button" || el.name == "CloseButton") &&
                    el.TryCast<SIButton>() is { } btn)
                {
                    try { btn.SimulateButtonClick(true); closed = true; } catch { }
                    break;
                }
            }
        }
        if (closed) _lastOpenedIgeRoot = null;
        return closed;
    }

    private static string GuessFieldLabel(VisualElement el)
    {
        var row = el.parent;
        for (var depth = 0; depth < 3 && row is not null; depth++)
        {
            var text = NativeGameFlow.ReadButtonText(row);
            if (!string.IsNullOrWhiteSpace(text) && text.Length <= 80)
                return text;
            row = row.parent;
        }
        return el.name ?? string.Empty;
    }

    private static void WalkSubtree(VisualElement root, Action<VisualElement> visit)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        var visited = 0;
        while (stack.Count > 0 && visited < 4000)
        {
            var cur = stack.Pop();
            visited++;
            visit(cur);
            try
            {
                var h = cur.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--)
                    stack.Push(h.ElementAt(i));
            }
            catch { }
        }
    }
}
