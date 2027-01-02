using System.Text.Json;
using FM.UI;
using Fm27AiAssistant.Core.Domain;
using FM.UI.Widgets;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Bindable.Events;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Safe, opt-in controller for FM27's Official In-Game Editor (IGE / 官方核武).
/// Strictly respects FM27's native IGE entitlement & save toggle: never unlocks or bypasses IGE.
/// Players who do not own or enable Official IGE are 100% unaffected.
/// </summary>
internal static partial class NativeIgeController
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

    public static async Task<IgePanelStateSnapshot> QueryIgePanelStateAsync(string? requestJson, CancellationToken ct, bool passive = false)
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

        if (passive) openPanel = false;
        var staffHidden = targetType == "staff" && StaffIgeRead.IsHiddenTab(tab);
        if (openPanel && staffHidden && !string.IsNullOrWhiteSpace(targetName))
        {
            // Unlike player rows, staff search references are pinned outside the current screen.
            targetName = targetName.Trim();
            targetId = await OpenStaffReadAsync(targetName, targetId, ct);
            if (targetId is null)
                return new IgePanelStateSnapshot { IsIgeAvailable = true, TargetType = targetType,
                    Note = "FM27 could not verify and open the exact staff record. Check the full name and staff ID in staff search." };
        }
        else if (openPanel && !await NavigateToTargetAsync(targetType, targetId, targetName, ct))
            return new IgePanelStateSnapshot { IsIgeAvailable = true, TargetType = targetType, Note = "FM27 did not open the requested IGE target." };

        if (openPanel)
        {
            await EnsureIgePanelOpenAsync(ct, targetType == "player" ? targetId : null);
            if (staffHidden && !await WaitForStaffEditorAsync(targetName, targetId, ct))
                return new IgePanelStateSnapshot { IsIgeAvailable = true, TargetType = targetType,
                    IsIgePanelOpen = await MainThreadDispatcher.RunAsync(() => FindIgePanelRootOnMainThread() is not null, ct),
                    Note = "The requested staff member was not verified in the IGE panel. No fields returned." };
            if (!string.IsNullOrWhiteSpace(tab) && !await SelectTabAsync(tab, ct))
                return new IgePanelStateSnapshot { IsIgeAvailable = true, IsIgePanelOpen = true,
                    TargetType = targetType, Note = $"Requested IGE tab '{tab}' is unavailable. No fields returned." };
        }

        IgePanelStateSnapshot ReadPage()
        {
            if (targetType == "player" && targetId.HasValue && ReadIgePlayerIdOnMainThread() != targetId)
                return new IgePanelStateSnapshot { IsIgeAvailable = true, TargetType = targetType, Note = "Requested player was not verified in the IGE panel." };
            if (FindIgePanelRootOnMainThread() is not null &&
                !(staffHidden ? MatchesStaffReadPanel(targetName, targetId) : MatchesPanel(targetType, targetName, targetId)))
                return new IgePanelStateSnapshot { IsIgeAvailable = true, IsIgePanelOpen = true, TargetType = targetType,
                    Note = "IGE target did not match. No fields returned." };
            var result = ReadCurrentIgePanelOnMainThread(targetType);
            if (staffHidden && result.IsIgePanelOpen)
            {
                if (!result.ActiveTabs.Any(StaffIgeRead.IsHiddenTab))
                    return result with { Fields = new(), Actions = new(), Note = "Staff hidden attributes tab is not active." };
                return result with { TargetId = targetId };
            }
            if (!openPanel && !string.IsNullOrWhiteSpace(tab) && !result.ActiveTabs.Contains(tab, StringComparer.OrdinalIgnoreCase))
                return result with { Fields = new(), Actions = new(), Note = "Requested tab is not active. Open it before reading." };
            return result;
        }
        var page = await MainThreadDispatcher.RunAsync(ReadPage, ct);
        if (staffHidden && openPanel)
        {
            // Tab selection can settle before the streamed field controls have values.
            for (var i = 0; i < 10 && page.IsIgePanelOpen && page.Note is null &&
                 StaffIgeRead.Failure(page, targetName, targetId) == "ige_hidden_fields_empty"; i++)
            {
                await Task.Delay(120, ct);
                page = await MainThreadDispatcher.RunAsync(ReadPage, ct);
            }
        }
        if (!openPanel || !page.IsIgePanelOpen || page.Note is not null) return page;
        var complete = await ReadPagesAsync(page, ct);
        if (staffHidden && !await MainThreadDispatcher.RunAsync(() =>
                MatchesStaffReadPanel(targetName, targetId) && FindIgePanelRootOnMainThread() is { } panel &&
                SelectedTabs(panel).Any(StaffIgeRead.IsHiddenTab), ct))
            return new IgePanelStateSnapshot { IsIgeAvailable = true, TargetType = targetType,
                Note = "Staff target or tab changed during the read. No fields returned." };
        return complete;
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
            await Task.Delay(300, ct);
            var gone = await MainThreadDispatcher.RunAsync(() => FindIgePanelRootOnMainThread() is null, ct);
            return new GameActionApplyResult
            {
                Submitted = closed,
                ObservedStatus = closed && gone ? VerificationStatus.Applied : closed ? VerificationStatus.Unverified : VerificationStatus.Failed,
                Message = closed ? $"Official IGE panel closed={gone}." : "Official IGE panel close button not found."
            };
        }

        var targetType = step.Parameters.GetValueOrDefault("targetType", "current").Trim().ToLowerInvariant();
        int? targetId = int.TryParse(step.Parameters.GetValueOrDefault("targetId"), out var tid) ? tid : null;
        var targetName = step.Parameters.GetValueOrDefault("targetName");
        var tab = step.Parameters.GetValueOrDefault("tab");
        var fieldName = step.Parameters.GetValueOrDefault("fieldName", string.Empty).Trim();
        var value = step.Parameters.GetValueOrDefault("value", string.Empty).Trim();

        if (!await NavigateToTargetAsync(targetType, targetId, targetName, ct))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "FM27 did not open the requested IGE target." };
        await EnsureIgePanelOpenAsync(ct, targetType == "player" ? targetId : null);
        var verifiedPlayer = await MainThreadDispatcher.RunAsync(ReadIgePlayerIdOnMainThread, ct);
        if (targetType == "player" && targetId.HasValue && verifiedPlayer != targetId)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "FM27 did not verify the requested player in the IGE panel." };
        if (!await MainThreadDispatcher.RunAsync(() => MatchesPanel(targetType, targetName, targetId), ct))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "IGE target did not match." };
        if (op == "click_action" && IsRemoveInjuriesAction(fieldName) && verifiedPlayer is { } playerId)
            return await HealPlayerAsync(playerId, ct);

        if (!string.IsNullOrWhiteSpace(tab))
        {
            if (!await SelectTabAsync(tab, ct))
                return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = $"IGE tab '{tab}' was not found." };
        }

        return await EditFieldsAsync(targetType, verifiedPlayer, [(op, fieldName, fieldName, value)], ct, targetName, targetId);
    }

    // The requested value is never evidence. Read the actual control after Unity has processed the edit.
    private static async Task<GameActionApplyResult> EditFieldsAsync(string target, int? player,
        List<(string Op, string Label, string Alias, string Value)> requests, CancellationToken ct,
        string? expectedName = null, int? expectedId = null)
    {
        var initial = await MainThreadDispatcher.RunAsync(() => ReadCurrentIgePanelOnMainThread(target), ct);
        if (requests.Count > 1)
        {
            var available = await ReadPagesAsync(initial, ct);
            foreach (var (operation, requested, alias, desired) in requests)
            {
                var items = available.Fields.Where(f => IgeFieldRules.Matches(operation, f.Kind) &&
                    (f.Label.Equals(requested, StringComparison.OrdinalIgnoreCase) || f.Label.Equals(alias, StringComparison.OrdinalIgnoreCase))).ToList();
                if (items.Count != 1 || !IgeFieldRules.Accepts(items[0], operation, desired))
                    return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected,
                        Message = $"Could not verify the exact field and value for {requested}. No changes submitted." };
            }
        }
        var rows = new List<string>();
        var sent = false;
        var unchanged = false;
        var verified = 0;
        foreach (var (op, label, alias, value) in requests)
        {
            if (op != "click_action") await LocateFieldAsync(target, op, label, alias, ct);
            var outcome = await MainThreadDispatcher.RunAsync(() =>
            {
                if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true } ||
                    !MatchesPanel(target, expectedName, expectedId ?? player))
                    return (Ok: false, Submitted: false, Name: label, Before: "blocked or target changed");
                var panel = ReadCurrentIgePanelOnMainThread(target);
                if (panel.TargetTitle != initial.TargetTitle || !panel.ActiveTabs.SequenceEqual(initial.ActiveTabs))
                    return (Ok: false, Submitted: false, Name: label, Before: "editor target or tab changed");
                bool Match(string s) => label.Equals(s, StringComparison.OrdinalIgnoreCase) || alias.Equals(s, StringComparison.OrdinalIgnoreCase);
                var controls = panel.Fields.Where(f => Match(f.Label) && IgeFieldRules.Matches(op, f.Kind)).ToArray();
                if (op != "click_action" && controls.Length != 1 || op == "click_action" && panel.Actions.Count(Match) != 1)
                    return (Ok: false, Submitted: false, Name: label, Before: "missing or ambiguous");
                if (op != "click_action" && !IgeFieldRules.Accepts(controls[0], op, value))
                    return (Ok: false, Submitted: false, Name: label, Before: "invalid value or outside the displayed range");
                var name = op == "click_action" ? panel.Actions.Single(Match) : controls[0].Label;
                var edited = ApplyIgeControlEditOnMainThread(op, name, value);
                return (edited.Ok, edited.Submitted, Name: name,
                    Before: edited.Ok ? controls.FirstOrDefault()?.CurrentValue ?? "action" : edited.Message);
            }, ct);
            if (!outcome.Ok)
            {
                rows.Add($"{label}: not submitted ({outcome.Before})");
                continue;
            }
            sent |= outcome.Submitted;
            unchanged |= !outcome.Submitted;
            await Task.Delay(450, ct);
            var after = await MainThreadDispatcher.RunAsync(() =>
            {
                if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true } ||
                    !MatchesPanel(target, null, expectedId ?? player)) return null;
                var panel = ReadCurrentIgePanelOnMainThread(target);
                if (!panel.ActiveTabs.SequenceEqual(initial.ActiveTabs) ||
                    panel.TargetTitle != initial.TargetTitle && !(op == "set_field" && panel.TargetTitle == value)) return null;
                var matches = panel.Fields.Where(f => f.Label == outcome.Name && IgeFieldRules.Matches(op, f.Kind)).ToArray();
                var field = matches.Length == 1 ? matches[0] : null;
                if (field?.Kind == "dropdown" && int.TryParse(field.CurrentValue, out var index))
                    return field.Choices?.ElementAtOrDefault(index);
                return field?.CurrentValue;
            }, ct);
            var matches = op != "click_action" && after != null && string.Equals(after, value, StringComparison.OrdinalIgnoreCase);
            if (matches) verified++;
            rows.Add($"{outcome.Name}: {outcome.Before} -> {after ?? "unavailable"} (requested={value}, verified={matches})");
            if (!matches) break;
        }
        return new GameActionApplyResult
        {
            Submitted = sent, ReadbackAfter = string.Join(" | ", rows),
            ObservedStatus = verified > 0 && verified == requests.Count ? VerificationStatus.Applied :
                sent || unchanged ? VerificationStatus.Unverified : VerificationStatus.Rejected,
            Message = unchanged && !sent && verified == requests.Count ? "IGE switch already matched. No edit submitted." :
                verified == requests.Count && sent ? $"IGE verified {verified}/{requests.Count} controls." :
                $"IGE verified {verified}/{requests.Count} controls. {string.Join(" | ", rows)}"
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
        var navTarget = action == "toggle_unsackable" ? "staff" : (isPlayerAction ? "player" : "club");
        var header = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, ct);
        var expected = navTarget == "staff" ? header.Save.ManagerName : navTarget == "club" ? header.Save.ClubName : playerName;
        if (navTarget == "club" && NativeJobCentreController.IsUnemployed(header))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "There is no current club to edit." };
        if (!await NavigateToTargetAsync(navTarget, playerId, expected, ct))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "FM27 did not open the requested IGE target." };
        await EnsureIgePanelOpenAsync(ct, isPlayerAction ? playerId : null);
        if (!await MainThreadDispatcher.RunAsync(() => MatchesPanel(navTarget, expected), ct))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "IGE target did not match." };
        if (isPlayerAction && playerId.HasValue && await MainThreadDispatcher.RunAsync(ReadIgePlayerIdOnMainThread, ct) != playerId)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "The IGE player ID changed." };
        if (action == "move_player_to_club" && playerId.HasValue)
            return await StageMoveAsync(playerId.Value, step.Parameters.GetValueOrDefault("clubName", "").Trim(), ct);
        if (action == "heal_player")
        {
            var id = playerId ?? await MainThreadDispatcher.RunAsync(ReadIgePlayerIdOnMainThread, ct);
            return id is { } target ? await HealPlayerAsync(target, ct) :
                new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "FM27 did not identify the player in the IGE panel." };
        }

        var applied = new List<string>();
        switch (action)
        {
            case "heal_all_squad":
                var injured = await MainThreadDispatcher.RunAsync(() => GameStateReader.ReadSquadListOnMainThread()
                    .Where(p => p.IsInjured).Select(p => p.PlayerId).Distinct().ToList(), ct);
                if (await ClickAnyMatchingIgeActionAsync(new[] { "移除所有伤病", "治愈全队", "解除伤病", "Heal Team", "Heal All", "Remove All Injuries" }, ct))
                {
                    applied.Add("healed_squad");
                    if (injured.Count > 0 && await VerifySquadFlagAsync(injured, "IsInjured", ct))
                        return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied,
                            ReadbackAfter = $"IsInjured=false for {injured.Count}/{injured.Count} previously injured first-team players",
                            Message = "FM27 confirmed recovery for all injured players identified in the first team." };
                }
                break;
            case "remove_ban":
                if (await ClickAnyMatchingIgeActionAsync(new[] { "移除所有禁赛", "解除停赛", "取消停赛", "Remove Ban", "Remove All Bans" }, ct))
                {
                    applied.Add("ban_removed");
                    if (playerId.HasValue && await VerifySquadFlagAsync([playerId.Value], "IsSuspended", ct))
                        return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied,
                            ReadbackAfter = "IsSuspended=false", Message = "FM27 reports that this player is not suspended." };
                }
                break;
            case "max_morale_and_familiarity":
                if (await ClickAnyMatchingIgeActionAsync(new[] { "最大化战术理解力", "战术熟练度", "Tactical Familiarity" }, ct))
                    applied.Add("familiarity_maxed");
                if (await ClickAnyMatchingIgeActionAsync(new[] { "提升球队磨合度", "Team Cohesion" }, ct))
                    applied.Add("cohesion_boosted");
                if (await ClickAnyMatchingIgeActionAsync(new[] { "移除所有不满", "Remove All Unhappiness" }, ct))
                    applied.Add("unhappiness_removed");
                var (moraleOk, _, _) = await MainThreadDispatcher.RunAsync(
                    () => GameStateReader.IsEnglishGame
                        ? ApplyIgeControlEditOnMainThread("select_option", "Change All Morale", "Superb")
                        : ApplyIgeControlEditOnMainThread("select_option", "修改所有士气", "完美"), ct);
                if (moraleOk)
                {
                    applied.Add("morale_perfect");
                    await Task.Delay(650, ct);
                    var ready = await MainThreadDispatcher.RunAsync(() =>
                    {
                        var squad = GameStateReader.ReadSquadListOnMainThread();
                        var panel = ReadCurrentIgePanelOnMainThread("club");
                        return squad.Count > 0 && squad.All(p => p.Morale is "完美" or "Superb") &&
                            panel.TargetTitle == expected && !panel.Actions.Any(a => a is "最大化战术理解力" or "Maximise Tactical Familiarity");
                    }, ct);
                    if (ready && applied.Contains("familiarity_maxed"))
                        return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied,
                            ReadbackAfter = "First-team morale at maximum and tactical action no longer enabled.",
                            Message = "Confirmed first-team morale and tactical control state." };
                }
                break;
            case "toggle_unsackable":
                return await EditFieldsAsync(navTarget, null,
                    [("toggle", "不可解雇", "Unsackable", step.Parameters.GetValueOrDefault("enabled", "true"))], ct, expected);
            case "set_ca_pa":
            case "set_finances":
            case "set_facilities":
                var (zh, en) = action switch
                {
                    "set_ca_pa" => ("球员属性", "Attributes"),
                    "set_finances" => ("财政", "Finances"),
                    _ => ("设施", "Facilities")
                };
                if (!await SelectTabAsync(zh, ct) && !await SelectTabAsync(en, ct) &&
                    !(action == "set_ca_pa" && await SelectTabAsync("Player Attributes", ct)))
                    return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "Required IGE tab not available." };
                var fields = new[]
                {
                    ("set_ca_pa", "ca", "当前能力", "Current Ability"), ("set_ca_pa", "pa", "潜在能力", "Potential Ability"),
                    ("set_finances", "bank_balance", "结余", "Balance"), ("set_finances", "transfer_budget", "转会预算", "Transfer Budget"),
                    ("set_finances", "wage_budget", "工资预算", "Wage Budget"),
                    ("set_facilities", "training_facilities", "训练", "Training Facilities"),
                    ("set_facilities", "youth_facilities", "青训设施", "Youth Facilities"),
                    ("set_facilities", "youth_recruitment", "青年球员招募", "Youth Recruitment")
                };
                return await EditFieldsAsync(navTarget, isPlayerAction ? playerId : null, fields
                    .Where(f => f.Item1 == action && step.Parameters.ContainsKey(f.Item2))
                    .Select(f => ("set_field", f.Item3, f.Item4, step.Parameters[f.Item2])).ToList(), ct, expected);
        }

        return new GameActionApplyResult
        {
            Submitted = applied.Count > 0,
            ObservedStatus = applied.Count > 0 ? VerificationStatus.Unverified : VerificationStatus.Rejected,
            Message = applied.Count > 0
                ? $"IGE invoked {string.Join(", ", applied)}. Inspect get_ige and any pending dialog. The final result is unverified."
                : $"No matching controls for {action}. Read get_ige."
        };
    }

    private static async Task<bool> VerifySquadFlagAsync(List<int> ids, string flag, CancellationToken ct)
    {
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(250, ct);
            if (await MainThreadDispatcher.RunAsync(() => ids.All(id =>
            {
                var bound = false;
                var path = GameStateReader.VerifiedSquadPersonPath(id, ref bound);
                return path is not null && bool.TryParse(BindingAccess.TryReadOrBindString($"{path}.{flag}", ref bound), out var value) && !value;
            }), ct)) return true;
        }
        return false;
    }

    private static bool IsRemoveInjuriesAction(string action) =>
        action.Equals("移除所有伤病", StringComparison.OrdinalIgnoreCase) ||
        action.Equals("Remove All Injuries", StringComparison.OrdinalIgnoreCase) ||
        action.Equals("PlayerRemoveAllInjuries", StringComparison.OrdinalIgnoreCase);

    private static int? ReadIgePlayerIdOnMainThread()
    {
        if (FindIgePanelRootOnMainThread() is not { } root ||
            NativeUiTableHelper.FindDescendantNamed(root, "EditingPlayerName", 35)?.TryCast<TextElement>() is not { } nameElement)
            return null;
        var name = NativeUiTableHelper.ReadPlainText(nameElement);
        var bound = false;
        if (int.TryParse(BindingAccess.TryReadOrBindString("IGE.IGEObject.UniqueId", ref bound), out var id) && id > 0)
            return id;
        var matches = GameStateReader.ReadSquadListOnMainThread().Where(player => player.Name == name).ToArray();
        return matches.Length == 1 ? matches[0].PlayerId : null;
    }

    private static SIButton? FindEnabledIgeActionButton(VisualElement action)
    {
        SIButton? button = null;
        WalkSubtree(action, element =>
        {
            if (button is null && NativeUiTableHelper.IsShown(element) && element.enabledInHierarchy &&
                element.TryCast<SIButton>() is { } candidate)
                button = candidate;
        });
        return button;
    }

    private static async Task<GameActionApplyResult> HealPlayerAsync(int playerId, CancellationToken ct)
    {
        var submitted = false;
        for (var attempt = 0; attempt < 12 && !submitted; attempt++)
        {
            submitted = await MainThreadDispatcher.RunAsync(() =>
            {
                if (ReadIgePlayerIdOnMainThread() != playerId ||
                    FindIgePanelRootOnMainThread() is not { } root ||
                    NativeUiTableHelper.FindDescendantNamed(root, "RemoveAllInjuriesButton", 40) is not { } action)
                    return false;
                return NativeUiTableHelper.ClickButton(FindEnabledIgeActionButton(action));
            }, ct);
            if (!submitted) await Task.Delay(200, ct);
        }

        if (!submitted)
            return new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.Rejected,
                Message = "FM27 did not expose an enabled Remove All Injuries action for the requested player."
            };

        for (var attempt = 0; attempt < 12; attempt++)
        {
            await Task.Delay(250, ct);
            var injured = await MainThreadDispatcher.RunAsync(() =>
            {
                var bound = false;
                var path = GameStateReader.VerifiedSquadPersonPath(playerId, ref bound);
                return path is null ? null : BindingAccess.TryReadOrBindString($"{path}.IsInjured", ref bound);
            }, ct);
            if (bool.TryParse(injured, out var hasInjury) && !hasInjury)
                return new GameActionApplyResult
                {
                    Submitted = true, ObservedStatus = VerificationStatus.Applied,
                    Message = "FM27 confirmed that the player has no remaining injury.", ReadbackAfter = "IsInjured=false"
                };
        }

        return new GameActionApplyResult
        {
            Submitted = true, ObservedStatus = VerificationStatus.Unverified,
            Message = "FM27 received Remove All Injuries. Check the player and any active dialog before retrying."
        };
    }

    private static async Task<bool> ClosePriorPanelAsync(CancellationToken ct)
    {
        var closed = await MainThreadDispatcher.RunAsync(TryCloseIgePanelOnMainThread, ct);
        for (var i = 0; closed && i < 12; i++)
        {
            await Task.Delay(200, ct);
            if (await MainThreadDispatcher.RunAsync(() => FindIgePanelRootOnMainThread() is null, ct))
                break;
        }
        return await MainThreadDispatcher.RunAsync(() => FindIgePanelRootOnMainThread() is null, ct);
    }

    private static async Task<bool> NavigateToTargetAsync(string targetType, int? targetId, string? targetName, CancellationToken ct)
    {
        if (targetType == "current") return true;
        if (targetType == "staff" && !string.IsNullOrWhiteSpace(targetName) &&
            await MainThreadDispatcher.RunAsync(() => MatchesPanel("staff", targetName), ct)) return true;
        if (targetType == "player" && targetId.HasValue &&
            await MainThreadDispatcher.RunAsync(ReadIgePlayerIdOnMainThread, ct) == targetId)
            return true;

        if (!await ClosePriorPanelAsync(ct)) return false;

        if (targetType is "player" or "staff" && (targetId.HasValue || !string.IsNullOrWhiteSpace(targetName)))
        {
            await NativeScreenNavigation.NavigateAsync("portal", null, ct);
            var player = targetType == "player" && targetId is { } id
                ? await new Fm27GameGateway().QueryPlayerDetailAsync(id.ToString(), ct) : null;
            if (!await NativeFormAndPersonHelper.OpenPersonProfileAsync(targetId, targetName, ct)) return false;
            return targetType != "player" ||
                await NativeFormAndPersonHelper.WaitForPlayerProfileAsync(player?.Name ?? targetName ?? "", ct);
        }

        if (targetType == "club")
        {
            await NativeScreenNavigation.NavigateAsync("portal", null, ct);
            return await MainThreadDispatcher.RunAsync(() =>
            {
                foreach (var element in NativeUiTableHelper.AllElements())
                    if (element.name == "ClubButton" && NativeUiTableHelper.IsShown(element) && element.enabledInHierarchy &&
                        element.TryCast<SIButton>() is { } button &&
                        NativeGameFlow.DescribeButtonEvents(button).Contains("OpenPanel", StringComparison.OrdinalIgnoreCase) &&
                        NativeUiTableHelper.ClickButton(button))
                        return true;
                return false;
            }, ct);
        }
        return true;
    }

    private static async Task EnsureIgePanelOpenAsync(CancellationToken ct, int? expectedPlayerId)
    {
        bool IsReady() => expectedPlayerId is { } id
            ? ReadIgePlayerIdOnMainThread() == id
            : FindIgePanelRootOnMainThread() is { } panel && EditingName(panel, out _).Length > 0 &&
              SelectedTabs(panel).Count > 0;
        if (await MainThreadDispatcher.RunAsync(IsReady, ct))
            return;

        for (var attempt = 0; attempt < 20; attempt++)
        {
            var opened = await MainThreadDispatcher.RunAsync(() => FindIgePanelRootOnMainThread() is not null ||
                NativeUiTableHelper.AllElements().Any(element =>
                    element.name == "dashboard-hud-edit-button" && NativeUiTableHelper.IsShown(element) && element.enabledInHierarchy &&
                    element.TryCast<SIButton>() is { } button &&
                    NativeGameFlow.DescribeButtonEvents(button).Contains("OpenIGEPanel", StringComparison.Ordinal) &&
                    NativeUiTableHelper.ClickButton(button)), ct);
            if (opened) break;
            await Task.Delay(200, ct);
        }

        for (var attempt = 0; attempt < 24; attempt++)
        {
            await Task.Delay(250, ct);
            if (await MainThreadDispatcher.RunAsync(IsReady, ct))
                return;
        }
    }

    private static VisualElement? FindIgePanelRootOnMainThread() =>
        NativeUiTableHelper.AllElements().LastOrDefault(element =>
            element.name == "IGEGenericCard" && NativeUiTableHelper.IsShown(element));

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
            title = EditingName(root, out _);
            var seenActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            WalkSubtree(root, el =>
            {
                if (!NativeUiTableHelper.IsShown(el)) return;
                if (ActionCheckbox(el) is { } check && check.Label.Length > 0)
                    fields.Add(new IgeFieldEntry { Label = check.Label, Kind = "checkbox", CurrentValue = check.Checked.ToString(), ControlName = el.name });
                else if (el.TryCast<BindableIntEditBox>() is { m_textField: not null } integer && el.enabledInHierarchy)
                {
                    var label = FieldLabel(el);
                    var limits = Bounds(el);
                    if (label.Length > 0)
                        fields.Add(new IgeFieldEntry { Label = label, Kind = "number", CurrentValue = integer.m_textField.value.ToString(),
                            ControlName = "BindableIntEditBox", Minimum = limits.Min, Maximum = limits.Max });
                }
                else if (el.name == "RemoveAllInjuriesButton" && FindEnabledIgeActionButton(el) is not null)
                {
                    var label = GameStateReader.IsEnglishGame ? "Remove All Injuries" : "移除所有伤病";
                    if (seenActions.Add(label)) actions.Add(label);
                }
                else if (el.enabledInHierarchy && el.TryCast<SIButton>() is { } btn)
                {
                    var text = NativeGameFlow.ReadButtonText(btn);
                    if (string.IsNullOrWhiteSpace(text)) return;
                    if (NativeUiTableHelper.HasAncestorNamed(el, "TabButtons"))
                    {
                        if (!tabs.Contains(text, StringComparer.OrdinalIgnoreCase)) tabs.Add(text);
                    }
                    else if (NativeUiTableHelper.HasAncestorNamed(el, "QuickActionsFrame") && seenActions.Add(text))
                    {
                        actions.Add(text);
                    }
                }
                else if (el.enabledInHierarchy && el.TryCast<SICheckBox>() is { } cb)
                {
                    var label = FieldLabel(el);
                    if (!string.IsNullOrWhiteSpace(label))
                        fields.Add(new IgeFieldEntry { Label = label, Kind = "checkbox", CurrentValue = cb.value.ToString(), ControlName = el.name });
                }
                else if (el.enabledInHierarchy && el.TryCast<FMCombobox>() is { m_numericInput: not null } box)
                {
                    var label = FieldLabel(el);
                    if (!string.IsNullOrWhiteSpace(label))
                        fields.Add(new IgeFieldEntry { Label = label, Kind = "number", CurrentValue = box.m_numericInput.value.ToString(), ControlName = el.name });
                }
                else if (el.enabledInHierarchy && el.TryCast<BindableTextEditBox>() is { m_textField: not null } tb)
                {
                    var label = FieldLabel(el);
                    if (!string.IsNullOrWhiteSpace(label))
                        fields.Add(new IgeFieldEntry { Label = label, Kind = "text", CurrentValue = tb.m_textField.value ?? string.Empty, ControlName = el.name });
                }
                else if (el.enabledInHierarchy && !NativeUiTableHelper.HasAncestorNamed(el, "IntervalsDropdown") && el.TryCast<SIDropdown>() is { m_choices: { Count: > 0 } } dd)
                {
                    var label = FieldLabel(el);
                    if (!string.IsNullOrWhiteSpace(label))
                    {
                        var choices = new List<string>();
                        for (var i = 0; i < Math.Min(dd.m_choices.Count, 80); i++)
                        {
                            var c = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(dd.m_choices[i]));
                            choices.Add(c);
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
            ActiveTabs = root is null ? new() : SelectedTabs(root),
            Actions = actions.Take(40).ToList(),
            Fields = fields,
            Note = isOpen ? null : "Official IGE is enabled; open panel or switch to a Club/Player/Staff screen to inspect editable fields."
        };
    }

    private static (bool Ok, bool Submitted, string Message) ApplyIgeControlEditOnMainThread(string op, string fieldName, string value)
    {
        if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
            return (false, false, "Review the active dialog first.");
        var root = FindIgePanelRootOnMainThread();
        if (root is null || string.IsNullOrWhiteSpace(fieldName))
            return (false, false, "Official IGE panel or exact field is unavailable.");

        var matched = false;
        var unchanged = false;
        var message = $"Field or action '{fieldName}' was not found on the current Official IGE panel.";

        WalkSubtree(root, el =>
        {
            if (matched || !NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) return;

            if (op == "click_action" && NativeUiTableHelper.HasAncestorNamed(el, "QuickActionsFrame") && el.TryCast<SIButton>() is { } btn)
            {
                var text = NativeGameFlow.ReadButtonText(btn);
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                if (text.Equals(fieldName, StringComparison.OrdinalIgnoreCase) ||
                    ev.Equals(fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    matched = NativeUiTableHelper.ClickButton(btn);
                    if (matched) message = $"Clicked Official IGE action '{text}'.";
                }
            }
            else if (op == "toggle" && ActionCheckbox(el) is { } check &&
                     check.Label.Equals(fieldName, StringComparison.OrdinalIgnoreCase) && bool.TryParse(value, out var desired))
            {
                unchanged = check.Checked == desired;
                matched = unchanged || NativeUiTableHelper.ClickButton(check.Button);
                message = $"Official IGE switch '{fieldName}' requested={desired}";
            }
            else if (op == "toggle" && el.TryCast<SICheckBox>() is { } cb)
            {
                var label = FieldLabel(el);
                if (label.Equals(fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    if (!bool.TryParse(value, out var want)) return;
                    unchanged = cb.value == want;
                    if (!unchanged) cb.SimulateCheckboxClick();
                    matched = true;
                    message = $"Official IGE switch '{label}' requested={want}";
                }
            }
            else if (op == "set_field" && el.TryCast<BindableIntEditBox>() is { m_textField: not null } number &&
                FieldLabel(el).Equals(fieldName, StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(value, out var amount) || !number.m_range.InRangeInclusive(amount) ||
                    NativeUiTableHelper.HasAncestorNamed(el, "ReputationElement") && amount is < 1 or > 10000) return;
                number.m_textField.value = amount;
                matched = true;
            }
            else if (op == "set_field" && el.TryCast<FMCombobox>() is { m_numericInput: not null } box &&
                     long.TryParse(value, out var longVal))
            {
                var label = FieldLabel(el);
                if (label.Equals(fieldName, StringComparison.OrdinalIgnoreCase))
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
                var label = FieldLabel(el);
                if (label.Equals(fieldName, StringComparison.OrdinalIgnoreCase))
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
                var label = FieldLabel(el);
                if (label.Equals(fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    for (var i = 0; i < dd.m_choices.Count; i++)
                    {
                        var choiceText = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(dd.m_choices[i]));
                        if (choiceText.Equals(value, StringComparison.OrdinalIgnoreCase))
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

        var submitted = matched && !unchanged;
        if (submitted) GameStateReader.ClearOmniscientCache();
        return (matched, submitted, message);
    }

    private static async Task<bool> ClickAnyMatchingIgeActionAsync(string[] keywords, CancellationToken ct)
    {
        foreach (var kw in keywords)
        {
            var (ok, _, _) = await MainThreadDispatcher.RunAsync(() => ApplyIgeControlEditOnMainThread("click_action", kw, string.Empty), ct);
            if (ok)
            {
                await Task.Delay(450, ct);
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
                NativeUiTableHelper.HasAncestorNamed(el, "TabButtons") &&
                NativeGameFlow.ReadButtonText(btn).Equals(label, StringComparison.OrdinalIgnoreCase))
            {
                try { btn.SimulateButtonClick(true); clicked = true; } catch { }
            }
        });
        return clicked;
    }

    internal static bool TryCloseIgePanelOnMainThread()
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
                    el.name is "close-button" or "CloseButton" ||
                    text.Equals("关闭", StringComparison.OrdinalIgnoreCase) ||
                    text.Equals("Close", StringComparison.OrdinalIgnoreCase))
                {
                    try { btn.SimulateButtonClick(true); closed = true; } catch { }
                }
            }
        });
        if (!closed && BindingAccess.Events is { } events &&
            Resources.FindObjectsOfTypeAll<IGEModule>().FirstOrDefault(module => module?.m_igePanelRef is not null)?.m_igePanelRef is { } panel)
        {
            events.SendEvent(new ClosePanelEvent { PanelID = panel });
            closed = true;
        }
        return closed;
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
