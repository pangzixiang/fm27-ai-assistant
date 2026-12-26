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
    private const string MentoringAskActionId = "1882280514";

    private static readonly (string Key, string RecordName)[] CoachAreaMap =
    [
        ("att_tact", "AttackingTacticalCategory"),
        ("att_tech", "AttackingTechnicalCategory"),
        ("def_tact", "DefendingTacticalCategory"),
        ("def_tech", "DefendingTechnicalCategory"),
        ("poss_tact", "PossessionTacticalCategory"),
        ("poss_tech", "PossessionTechnicalCategory"),
        ("gk", "GoalkeepingCategory"),
        ("fitness", "FitnessCategory"),
        ("set_pieces", "SetPiecesCategory")
    ];

    // ------------------------------------------------------------------ 5. Training Week Style

    private static async Task<GameActionApplyResult> ExecuteSetTrainingWeekStyleAsync(ActionStep step, CancellationToken ct)
    {
        var weekStart = step.Parameters.GetValueOrDefault("weekStartDate", string.Empty).Trim();
        var wantedStyle = step.Parameters.GetValueOrDefault("style", string.Empty).Trim();
        if (weekStart.Length == 0 || wantedStyle.Length == 0) return Failed("缺少 weekStartDate 或 style。");

        var nav = await NativeScreenNavigation.NavigateAsync("training", null, ct);
        if (!nav.Navigated) return Failed(nav.Message);

        var beforeSnap = await ReadWeekStylesSettledAsync(ct);
        var targetWeek = beforeSnap.Weeks.FirstOrDefault(w => w.WeekStartDate == weekStart);
        var beforeTitle = targetWeek?.CurrentStyle;
        if (targetWeek is { Editable: false })
            return Failed($"该周（{weekStart}）不可编辑（已过去或进行中）。", beforeTitle);

        // Close any already-open selector popup first.
        var coldDateBinding = false;
        var opened = await MainThreadDispatcher.RunAsync(() => OpenWeekSelectorPopupOnMainThread(weekStart, out coldDateBinding), ct);
        if (!opened.Ok && coldDateBinding)
        {
            // The card's Date binding was created by this very probe: FM27 needs one more tick before the popup resolves.
            await Task.Delay(250, ct);
            opened = await MainThreadDispatcher.RunAsync(() => OpenWeekSelectorPopupOnMainThread(weekStart, out coldDateBinding), ct);
        }
        if (!opened.Ok) return Failed(opened.Error ?? $"未找到 {weekStart} 的周训练风格选择器。", beforeTitle);

        // Wait for #category-list to appear.
        var catCount = 0;
        for (var i = 0; i < 20 && catCount == 0; i++)
        {
            await Task.Delay(250, ct);
            catCount = await MainThreadDispatcher.RunAsync(GetCategoryListCountOnMainThread, ct);
        }
        if (catCount == 0)
        {
            await MainThreadDispatcher.RunAsync(() => CloseWeekSelectorPopupOnMainThread(weekStart), ct);
            return Failed("训练计划选择弹窗未打开。", beforeTitle);
        }

        // Iterate through categories to find matching schedule and press its EventFmxConfirmTrainingSchedule button.
        var applied = false;
        string? matchedName = null;
        var seenNames = new List<string>();
        try
        {
            for (var c = 0; c < catCount && !applied; c++)
            {
                await MainThreadDispatcher.RunAsync(() => SelectCategoryIndexOnMainThread(c), ct);
                await Task.Delay(300, ct);
                // Warm bindings inside schedule rows; only a newly bound row needs another tick before it is readable.
                var newlyBound = await MainThreadDispatcher.RunAsync(() =>
                {
                    ProbeVisibleScheduleRowsOnMainThread(out var bound);
                    return bound;
                }, ct);
                if (newlyBound) await Task.Delay(200, ct);

                var pick = await MainThreadDispatcher.RunAsync(() => TryPressMatchingScheduleOnMainThread(wantedStyle, seenNames), ct);
                if (pick.Pressed)
                {
                    applied = true;
                    matchedName = pick.MatchedName;
                }
            }
        }
        finally
        {
            if (!applied)
                await MainThreadDispatcher.RunAsync(() => CloseWeekSelectorPopupOnMainThread(weekStart), ct);
        }

        if (!applied)
            return Failed($"未在训练计划选择器中找到「{wantedStyle}」。可见方案：{string.Join("、", seenNames.Distinct().Take(15))}", beforeTitle);

        // Confirm delegation takeover dialog if one pops up.
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(250, ct);
            if (await MainThreadDispatcher.RunAsync(() => ConfirmVisibleDialog(), ct)) break;
        }

        await Task.Delay(600, ct);
        return await ReadbackTrainingWeekStyleAsync(step, beforeTitle, matchedName ?? wantedStyle, submitted: true, ct);
    }

    private static (bool Ok, string? Error) OpenWeekSelectorPopupOnMainThread(string weekStart, out bool newlyBound)
    {
        var popup = FindWeekPopupByMondayOnMainThread(weekStart, out newlyBound);
        if (popup is null) return (false, $"训练总览中未找到 {weekStart} 对应周的 TrainingScheduleSelectorPopup。");
        if (!popup.enabledInHierarchy) return (false, $"{weekStart} 周的训练风格选择器当前被禁用。");
        try
        {
            if (GetCategoryListCountOnMainThread() > 0) popup.HideFloatingPart();
            popup.Clicked(popup);
            return (true, null);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static void CloseWeekSelectorPopupOnMainThread(string weekStart)
    {
        try { FindWeekPopupByMondayOnMainThread(weekStart, out _)?.HideFloatingPart(); }
        catch { }
    }

    private static SIFloatingPopupWidget? FindWeekPopupByMondayOnMainThread(string weekStart, out bool newlyBound)
    {
        // A stable root keeps the Date bindings warm between probes instead of re-binding them on every call.
        const string tempRoot = "fm27ai.findwkpop";
        newlyBound = false;
        var idx = 0;
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var btn = e.TryCast<SIButton>();
            if (btn is null) continue;
            TypedValue? sentVal = null;
            foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(btn))
            {
                if (!NativeUiTableHelper.EventMatches(ctx, "EventFmxBeginTrainingWeekEditFromCard")) continue;
                sentVal = NativeUiTableHelper.ReadEventSentValue(ctx)?.Value;
                if (sentVal is not null) break;
            }
            if (sentVal is null) continue;
            if (!NativeUiTableHelper.TryBindAndReadTempProps(sentVal, $"{tempRoot}.{idx++}", ["Date"], out var fields, ref newlyBound))
                continue;
            var raw = fields.GetValueOrDefault("Date", string.Empty);
            var monday = NormalizeDateToMonday(raw);
            if (!string.Equals(monday, weekStart, StringComparison.Ordinal)) continue;

            for (var at = btn.hierarchy.parent; at is not null; at = at.hierarchy.parent)
            {
                var hit = NativeUiTableHelper.FindDescendantNamed(at, "TrainingScheduleSelectorPopup", 12);
                if (hit?.TryCast<SIFloatingPopupWidget>() is { } popup) return popup;
            }
        }
        return null;
    }

    private static string NormalizeDateToMonday(string rawDate)
    {
        if (System.DateTime.TryParse(rawDate, out var parsed))
            return parsed.AddDays(-(((int)parsed.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd");
        if (BindingAccess.ParsePackedDate(rawDate) is { } packed)
            return packed.Day.AddDays(-(((int)packed.Day.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd");
        return rawDate;
    }

    private static int GetCategoryListCountOnMainThread()
    {
        var table = NativeUiTableHelper.FindCheckableTables("category-list").FirstOrDefault();
        return table?.ItemCount ?? 0;
    }

    private static bool SelectCategoryIndexOnMainThread(int index)
    {
        var table = NativeUiTableHelper.FindCheckableTables("category-list").FirstOrDefault();
        if (table is null || index < 0 || index >= table.ItemCount) return false;
        try { table.SetListSelection(index); return true; }
        catch { return false; }
    }

    private static List<(SIButton Button, string Id, string Name)> ProbeVisibleScheduleRowsOnMainThread(out bool newlyBound)
    {
        newlyBound = false;
        var results = new List<(SIButton, string, string)>();
        var tempRoot = NativeUiTableHelper.NextTempRoot("schedopt");
        var idx = 0;

        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var btn = e.TryCast<SIButton>();
            if (btn is null || !btn.enabledInHierarchy) continue;
            if (!NativeUiTableHelper.ElementHasEvent(btn, "EventFmxConfirmTrainingSchedule")) continue;
            var rowInfo = NativeUiTableHelper.RowOf(btn);
            if (rowInfo is null) continue;
            TypedValue? item;
            try { item = rowInfo.Value.Table.GetItemFromView(rowInfo.Value.Index)?.TryCast<TypedValue>(); }
            catch { continue; }
            if (item is null || item.IsNull) continue;
            if (!NativeUiTableHelper.TryBindAndReadTempProps(item, $"{tempRoot}.{idx++}",
                    ["ScheduleIndex", "DescriptionShort", "ScheduleCategory.PropertyValue"], out var fields, ref newlyBound))
                continue;
            var cat = fields.GetValueOrDefault("ScheduleCategory.PropertyValue", string.Empty);
            var sIdx = fields.GetValueOrDefault("ScheduleIndex", string.Empty);
            var name = fields.GetValueOrDefault("DescriptionShort", string.Empty);
            if (string.IsNullOrWhiteSpace(name)) continue;
            var id = cat.Length > 0 && sIdx.Length > 0 ? $"{cat}.{sIdx}" : sIdx;
            results.Add((btn, id, name));
        }
        return results;
    }

    private static (bool Pressed, string? MatchedName) TryPressMatchingScheduleOnMainThread(string wanted, List<string> seenNames)
    {
        var rows = ProbeVisibleScheduleRowsOnMainThread(out _);
        foreach (var r in rows) seenNames.Add($"{r.Name} ({r.Id})");

        var hit = rows.FirstOrDefault(r => r.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                  is { Button: not null } byId ? byId
            : rows.FirstOrDefault(r => r.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                  is { Button: not null } exact ? exact
            : rows.FirstOrDefault(r => r.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase));

        if (hit.Button is null) return (false, null);
        return PressNative(hit.Button) ? (true, hit.Name) : (false, null);
    }

    private static async Task<TrainingWeekStylesSnapshot> ReadWeekStylesSettledAsync(CancellationToken ct)
    {
        var snap = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadTrainingWeekStyles(out _), ct);
        await Task.Delay(250, ct);
        return await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadTrainingWeekStyles(out _), ct);
    }

    private static async Task<GameActionApplyResult> ReadbackTrainingWeekStyleAsync(
        ActionStep step, string? beforeTitle, string? expectedName, bool submitted, CancellationToken ct)
    {
        var weekStart = step.Parameters.GetValueOrDefault("weekStartDate", string.Empty);
        var wanted = expectedName ?? step.Parameters.GetValueOrDefault("style", string.Empty);
        string? actual = null;
        var matched = false;
        // A submitted style change can need a few more FM27 ticks before the week card commits it.
        var attempts = submitted ? 3 : 1;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt > 0) await Task.Delay(400, ct);
            var snap = await ReadWeekStylesSettledAsync(ct);
            var week = snap.Weeks.FirstOrDefault(w => w.WeekStartDate == weekStart);
            actual = week?.CurrentStyle;
            matched = !string.IsNullOrWhiteSpace(actual) &&
                      (actual.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
                       actual.Contains(wanted, StringComparison.OrdinalIgnoreCase) ||
                       wanted.Contains(actual, StringComparison.OrdinalIgnoreCase) ||
                       (!string.IsNullOrWhiteSpace(beforeTitle) && !actual.Equals(beforeTitle, StringComparison.OrdinalIgnoreCase)));
            if (matched) break;
        }
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched ? $"周训练风格回读确认：{weekStart} = {actual}" : $"周训练风格当前：{weekStart} = {actual ?? "未读到"}",
            ReadbackBefore = beforeTitle,
            ReadbackAfter = actual
        };
    }

    // ------------------------------------------------------------------ 6. Coach Assignments

    private static async Task<GameActionApplyResult> ExecuteManageCoachAssignmentsAsync(ActionStep step, CancellationToken ct)
    {
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var nav = await NativeScreenNavigation.NavigateAsync("coach_assignments", null, ct);
        if (!nav.Navigated) return Failed(nav.Message);

        var beforeSnap = await ReadCoachesSettledAsync(ct);
        if (!beforeSnap.IsPageOpen) return Failed("教练分工页面未就绪。");

        if (operation == "auto_assign")
        {
            var beforeSig = CoachAssignmentsSignature(beforeSnap);
            var pressed = await MainThreadDispatcher.RunAsync(() => PressEnabledButtonByEvent("EventFmxAssistantAssignCoaches"), ct);
            if (!pressed) return Failed("「交给助教分配」按钮当前不可用。", beforeSig);
            await Task.Delay(900, ct);
            return await ReadbackCoachAssignmentsAsync(step, beforeSig, submitted: true, ct);
        }

        if (operation == "clear_all")
        {
            var beforeSig = CoachAssignmentsSignature(beforeSnap);
            var pressed = await MainThreadDispatcher.RunAsync(() => PressEnabledButtonByEvent("EventFmxClearCoaches"), ct);
            if (!pressed) return Failed("「清空所有分配」按钮当前不可用。", beforeSig);
            await Task.Delay(900, ct);
            return await ReadbackCoachAssignmentsAsync(step, beforeSig, submitted: true, ct);
        }

        if (operation is "assign" or "unassign")
        {
            var coachQuery = step.Parameters.GetValueOrDefault("coach", string.Empty).Trim();
            var areaKey = step.Parameters.GetValueOrDefault("area", string.Empty).Trim().ToLowerInvariant();
            var recordName = CoachAreaMap.FirstOrDefault(a => a.Key == areaKey).RecordName;
            if (string.IsNullOrEmpty(recordName)) return Failed($"未知训练区：{areaKey}");
            var turnOn = operation == "assign";

            var result = await MainThreadDispatcher.RunAsync(() => ToggleCoachAreaCheckboxOnMainThread(coachQuery, recordName, turnOn), ct);
            if (!result.Ok) return Failed(result.Error ?? "无法修改该教练分工。", result.Before);

            // Wait for stars & workload to settle after checkbox click.
            for (var i = 0; i < 12; i++)
            {
                await Task.Delay(300, ct);
                var now = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadCoachAssignments(out _), ct);
                var row = now.Coaches.FirstOrDefault(c => c.Name.Equals(result.CoachName, StringComparison.OrdinalIgnoreCase));
                var cell = row?.Areas.FirstOrDefault(a => a.AreaKey == areaKey);
                if (cell is not null && cell.Assigned == turnOn && (cell.Stars > 0) == turnOn) break;
            }
            return await ReadbackCoachAssignmentsAsync(step, result.Before, submitted: true, ct, result.CoachName);
        }

        return Failed($"不支持的教练分工操作：{operation}");
    }

    private static (bool Ok, string? CoachName, string? Before, string? Error) ToggleCoachAreaCheckboxOnMainThread(
        string coachQuery, string recordName, bool turnOn)
    {
        // Locate the same Person.Name anchor container used by ReadCoachAssignments.
        VisualElement? bestRoot = null;
        var bestCount = 0;
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var t = e.TryCast<TextElement>();
            if (t is null || !string.Equals(NativeUiTableHelper.TextBindingPath(t), "Person.Name", StringComparison.Ordinal))
                continue;
            var root = e;
            for (var up = 0; up < 14 && root.hierarchy.parent is not null; up++) root = root.hierarchy.parent;
            var count = CountCheckboxesUnder(root);
            if (count > bestCount) { bestCount = count; bestRoot = root; }
        }
        if (bestRoot is null) return (false, null, null, "未找到教练分工网格。");

        string? currentCoach = null;
        var stack = new Stack<VisualElement>();
        stack.Push(bestRoot);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            try
            {
                if (e.resolvedStyle.display == DisplayStyle.None || e.panel is null) continue;
                if (e.TryCast<TextElement>() is { } text &&
                    string.Equals(NativeUiTableHelper.TextBindingPath(text), "Person.Name", StringComparison.Ordinal))
                {
                    currentCoach = NativeUiTableHelper.ReadPlainText(text);
                }
                else if (e.TryCast<SICheckBox>() is { } box && !string.IsNullOrWhiteSpace(currentCoach))
                {
                    if (currentCoach.Equals(coachQuery, StringComparison.OrdinalIgnoreCase) ||
                        currentCoach.Contains(coachQuery, StringComparison.OrdinalIgnoreCase))
                    {
                        var held = NativeUiTableHelper.HeldAsPropertyName(box.m_valueKey);
                        if (string.Equals(held, recordName, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!box.enabledInHierarchy)
                                return (false, currentCoach, null, $"{currentCoach} 的岗位不允许分配到 {recordName}。");
                            var before = $"{currentCoach}: {(box.value ? "assigned" : "unassigned")}";
                            if (box.value != turnOn) box.SimulateCheckboxClick();
                            return (true, currentCoach, before, null);
                        }
                    }
                    continue;
                }

                var h = e.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--) stack.Push(h.ElementAt(i));
            }
            catch { }
        }
        return (false, null, null, $"未在教练分工网格中找到教练「{coachQuery}」的 {recordName} 复选框。");
    }

    private static int CountCheckboxesUnder(VisualElement root)
    {
        var count = 0;
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        var seen = 0;
        while (stack.Count > 0 && seen++ < 2500)
        {
            var e = stack.Pop();
            try
            {
                if (e.TryCast<SICheckBox>() is not null) count++;
                var h = e.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--) stack.Push(h.ElementAt(i));
            }
            catch { }
        }
        return count;
    }

    private static async Task<CoachAssignmentsSnapshot> ReadCoachesSettledAsync(CancellationToken ct)
    {
        var snap = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadCoachAssignments(out _), ct);
        await Task.Delay(250, ct);
        return await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadCoachAssignments(out _), ct);
    }

    private static async Task<GameActionApplyResult> ReadbackCoachAssignmentsAsync(
        ActionStep step, string? beforeText, bool submitted, CancellationToken ct, string? resolvedCoach = null)
    {
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var snap = await ReadCoachesSettledAsync(ct);
        if (!snap.IsPageOpen)
            return new GameActionApplyResult { Submitted = submitted, ObservedStatus = VerificationStatus.Unverified, Message = "教练分工页面未打开，无法回读。", ReadbackBefore = beforeText };

        if (operation is "assign" or "unassign")
        {
            var coachQuery = resolvedCoach ?? step.Parameters.GetValueOrDefault("coach", string.Empty);
            var areaKey = step.Parameters.GetValueOrDefault("area", string.Empty).ToLowerInvariant();
            var wanted = operation == "assign";
            var row = snap.Coaches.FirstOrDefault(c => c.Name.Equals(coachQuery, StringComparison.OrdinalIgnoreCase))
                      ?? snap.Coaches.FirstOrDefault(c => c.Name.Contains(coachQuery, StringComparison.OrdinalIgnoreCase));
            var cell = row?.Areas.FirstOrDefault(a => a.AreaKey == areaKey);
            var ok = cell is not null && cell.Assigned == wanted;
            var after = cell is null ? "未读到" : $"{row!.Name} {areaKey}: {(cell.Assigned ? $"assigned ({cell.Stars:0.#}★)" : "unassigned")}";
            return new GameActionApplyResult
            {
                Submitted = submitted,
                ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = ok ? $"教练分工回读确认：{after}" : $"教练分工当前：{after}",
                ReadbackBefore = beforeText, ReadbackAfter = after
            };
        }

        var assignedEditableCount = snap.Coaches.Sum(c => c.Areas.Count(a => a.Assigned && a.Enabled));
        var afterSig = CoachAssignmentsSignature(snap);
        var matched = operation == "clear_all"
            ? assignedEditableCount == 0
            : assignedEditableCount > 0;
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = operation == "clear_all"
                ? (matched ? "已清空所有可编辑教练分工并回读确认。" : $"清空后仍有 {assignedEditableCount} 项分配。")
                : $"助教已自动分配教练分工（共 {assignedEditableCount} 项分配）。",
            ReadbackBefore = beforeText,
            ReadbackAfter = $"{assignedEditableCount} assignments"
        };
    }

    private static string CoachAssignmentsSignature(CoachAssignmentsSnapshot snap) =>
        string.Join("|", snap.Coaches.Select(c => c.Name + ":" + string.Concat(c.Areas.Select(a => a.Assigned ? "1" : "0"))));

    // ------------------------------------------------------------------ 7. Mentoring Groups

    private static async Task<GameActionApplyResult> ExecuteManageMentoringGroupsAsync(ActionStep step, CancellationToken ct)
    {
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var nav = await NativeScreenNavigation.NavigateAsync("mentoring", null, ct);
        if (!nav.Navigated) return Failed(nav.Message);

        var beforeSnap = await ReadMentoringSettledAsync(ct);
        if (!beforeSnap.IsPageOpen || !MentoringRules.IsReadable(beforeSnap,
                operation == "disband" ? step.Parameters.GetValueOrDefault("expectedCurrent") : null))
            return Failed("师徒指导页或分组信息尚未完整读取，请重新核实。");
        var beforeSummary = $"{beforeSnap.Groups.Count} groups";

        if (operation == "auto_assign")
        {
            if (step.Parameters.GetValueOrDefault("previousMembers") != MentoringRules.Membership(beforeSnap.Groups))
                return Failed("师徒小组成员已变化，未请求重新分配。", beforeSummary);
            // Two-pass bind+read so SI.Bindable resolves SpeakToAction ActionID/Event on newly-bound nodes.
            await MainThreadDispatcher.RunAsync(TryPressMentoringAskOnMainThread_BindOnly, ct);
            await Task.Delay(260, ct);
            var hasAsk = await MainThreadDispatcher.RunAsync(() => FindMentoringAskControlOnMainThread() is not null, ct);
            if (!hasAsk)
            {
                // First bind/acknowledge any lingering assistant answer.
                await MainThreadDispatcher.RunAsync(TryAcknowledgeSpeakToOnMainThread, ct);
                await Task.Delay(260, ct);
                await MainThreadDispatcher.RunAsync(TryAcknowledgeSpeakToOnMainThread, ct);
                for (var i = 0; i < 12; i++)
                {
                    await Task.Delay(300, ct);
                    if (await MainThreadDispatcher.RunAsync(() => FindMentoringAskControlOnMainThread() is not null, ct)) break;
                }
            }

            var pressed = await MainThreadDispatcher.RunAsync(() =>
            {
                var hit = FindMentoringAskControlOnMainThread();
                return hit is { } h && NativeUiTableHelper.PressControlEventList(h.Element, h.List);
            }, ct);
            if (!pressed) return Failed("师徒指导页面未找到「让助教分配小组」按钮。", beforeSummary);

            // Handle Confirm1882280514 dialog (if existing groups exist) and wait for assistant's acknowledge button.
            for (var i = 0; i < 24; i++)
            {
                await Task.Delay(300, ct);
                await MainThreadDispatcher.RunAsync(() => ConfirmVisibleDialog("Confirm" + MentoringAskActionId), ct);
                if (await MainThreadDispatcher.RunAsync(TryAcknowledgeSpeakToOnMainThread, ct)) break;
            }
            await Task.Delay(700, ct);
            return await ReadbackMentoringGroupsAsync(step, beforeSummary, submitted: true, ct);
        }

        if (operation == "disband")
        {
            var expectedCurrent = step.Parameters.GetValueOrDefault("expectedCurrent", string.Empty).Trim();
            var idx = MentoringRules.UniqueIndex(beforeSnap, expectedCurrent);
            if (idx < 0 || step.Parameters.GetValueOrDefault("expectedMembers") != MentoringRules.Membership([beforeSnap.Groups[idx]]) ||
                step.Parameters.GetValueOrDefault("remainingMembers") != MentoringRules.Membership(beforeSnap.Groups.Where((_, i) => i != idx)))
                return new GameActionApplyResult
                {
                    Submitted = false, ObservedStatus = VerificationStatus.Stale,
                    Message = $"师徒小组「{expectedCurrent}」无法唯一确认或成员已变化。", ReadbackBefore = beforeSummary
                };

            var pressed = await DeleteMentoringGroupAsync(beforeSnap, idx, ct);
            if (!pressed) return Failed($"未能解散师徒小组「{expectedCurrent}」。", beforeSummary);
            return await ReadbackMentoringGroupsAsync(step, beforeSummary, submitted: true, ct);
        }

        if (operation == "create")
        {
            if (!MentoringRules.PreservesGroups(step, beforeSnap))
                return Failed("原师徒小组成员已变化，未新建小组。", beforeSummary);
            var targetIds = new int[3];
            for (var i = 0; i < targetIds.Length; i++)
                if (!int.TryParse(step.Parameters.GetValueOrDefault($"player{i + 1}"), out targetIds[i]) || targetIds[i] <= 0 ||
                    beforeSnap.Groups.Any(g => g.Members.Any(m => m.PlayerId == targetIds[i])))
                    return Failed("须提供未加入师徒小组的一线队球员编号。", beforeSummary);
            if (targetIds.Distinct().Count() != 3)
                return Failed("3 名球员不能重复。", beforeSummary);
            var customName = step.Parameters.GetValueOrDefault("groupName", string.Empty).Trim();
            if (customName.Length > 0 && beforeSnap.Groups.Any(g => g.Name.Trim().Equals(customName, StringComparison.OrdinalIgnoreCase)))
                return Failed("师徒小组名称已被使用。", beforeSummary);

            // All three IDs come from the proposal. Warm one stable roster binding
            // instead of resolving each player against a new, still cold path.
            var bindings = new MentoringBindings();
            var roster = await Fm27GameGateway.ReadWithBindingWarmupAsync((out bool bound) =>
                ReadMentoringIdsOnMainThread("Human.Team.Players", $"{bindings.Root}.roster", out bound, out _), ct);
            if (roster is null || !targetIds.All(roster.Contains))
                return Failed("未能从当前一线队名单核实全部 3 人的编号，未创建师徒小组。", beforeSummary);

            var pressedAdd = await MainThreadDispatcher.RunAsync(() =>
                PressEnabledButtonByEvent("EventFmxAddMentoringGroup", NativeV101Readers.MentoringPageGuid), ct);
            if (!pressedAdd) return Failed("未找到新建师徒小组按钮（EventFmxAddMentoringGroup）。", beforeSummary);

            MentoringEditor? editor = null;
            string? reason = null;
            MentoringGroupsSnapshot? previous = null;
            for (var i = 0; i < 32 && editor is null; i++)
            {
                await Task.Delay(250, ct);
                var now = await MainThreadDispatcher.RunAsync(() =>
                    NativeV101Readers.ReadMentoringGroups(out _, includeControls: false), ct);
                if (MentoringRules.SameRows(previous, now))
                    (editor, reason) = await MainThreadDispatcher.RunAsync(() =>
                        FindMentoringEditorOnMainThread(beforeSnap, now, targetIds, bindings), ct);
                else reason = now.Error ?? "新建师徒小组的成员仍在变化。";
                previous = now;
            }
            if (editor is null)
            {
                await AbandonMentoringEditorAsync(beforeSnap, ct);
                return Failed($"{reason} 未提交选人，请回读师徒小组。", beforeSummary);
            }

            var groupRowPath = editor.Row;
            for (var i = 0; i < targetIds.Length; i++)
            {
                var targetId = targetIds[i];
                var dispatched = false;
                var ticked = false;
                for (var poll = 0; poll < 18 && !ticked; poll++)
                {
                    if (poll > 0) await Task.Delay(250, ct);
                    var picked = await MainThreadDispatcher.RunAsync(() => ReadMentoringSelectionOnMainThread(groupRowPath, bindings), ct);
                    if (picked is null) continue;
                    if (picked.Length == i + 1 && targetIds.Take(i + 1).All(picked.Contains))
                    {
                        ticked = true;
                        break;
                    }
                    if (picked.Length != i || !targetIds.Take(i).All(picked.Contains)) break;
                    if (!dispatched)
                        dispatched = await MainThreadDispatcher.RunAsync(() =>
                            MatchMentoringTableOnMainThread(editor.Offered, targetId, editor.Table, bindings) != IntPtr.Zero, ct);
                }
                if (!ticked)
                {
                    await AbandonMentoringEditorAsync(beforeSnap, ct);
                    return Failed($"未核实师徒候选表中球员 #{targetId} 的勾选结果（已发送 {dispatched}，" +
                        $"{bindings.TableState}，已选 {bindings.SelectionState}），请回读师徒小组。", beforeSummary);
                }
            }

            // Wait for IsValid == True
            var valid = false;
            for (var i = 0; i < 16 && !valid; i++)
            {
                await Task.Delay(250, ct);
                valid = await MainThreadDispatcher.RunAsync(() =>
                {
                    var dummy = false;
                    return string.Equals(BindingAccess.TryReadOrBindString($"{groupRowPath}.IsValid", ref dummy), "True", StringComparison.OrdinalIgnoreCase);
                }, ct);
            }
            if (!valid)
            {
                await AbandonMentoringEditorAsync(beforeSnap, ct);
                return Failed("未能确认这 3 人组成的小组有效（IsValid 未返回 true），请回读师徒小组。", beforeSummary);
            }

            if (customName.Length > 0)
            {
                await MainThreadDispatcher.RunAsync(() => TrySetMentoringGroupNameOnMainThread(customName), ct);
                await Task.Delay(200, ct);
            }

            var confirmed = await MainThreadDispatcher.RunAsync(() =>
            {
                var selected = ReadMentoringSelectionOnMainThread(groupRowPath, bindings);
                return selected?.Length == targetIds.Length && targetIds.All(selected.Contains) &&
                    HasMentoringEditorOnMainThread() &&
                    string.Equals(BindingAccess.TryReadString($"{groupRowPath}.IsValid"), "True", StringComparison.OrdinalIgnoreCase) &&
                    PressEnabledButtonByEvent("EventFmxEditMentoringGroup");
            }, ct);
            if (!confirmed)
            {
                await AbandonMentoringEditorAsync(beforeSnap, ct);
                return Failed("师徒小组选人发生变化或未找到确认按钮，请回读师徒小组。", beforeSummary);
            }

            await Task.Delay(800, ct);
            return await ReadbackMentoringGroupsAsync(step, beforeSummary, submitted: true, ct);
        }

        return Failed($"不支持的师徒小组操作：{operation}");
    }

    private static void TryPressMentoringAskOnMainThread_BindOnly()
    {
        FindMentoringAskControlOnMainThread();
    }

    private static (VisualElement Element, EventList List)? FindMentoringAskControlOnMainThread()
    {
        const string tempRoot = "fm27ai.mentask";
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
                    if (NativeUiTableHelper.TryBindAndReadTempProps(actionVal, $"{tempRoot}.{idx++}", ["ActionID"], out var fields, ref dummy) &&
                        fields.GetValueOrDefault("ActionID") == MentoringAskActionId)
                        return (e, list);
                }
            }
        }
        return null;
    }

    // One namespace per editor session. Index zero in the next candidate table
    // can be a different person, even when its roster has exactly the same size.
    private sealed class MentoringBindings
    {
        public string Root { get; } = NativeUiTableHelper.NextTempRoot("menteditor");
        public int[]? LastOffered { get; set; }
        public Dictionary<IntPtr, int[]> TableOrders { get; } = new();
        public string TableState { get; set; } = "候选表未就绪";
        public string SelectionState { get; set; } = "未知";
    }

    private sealed record MentoringEditor(string Row, int[] Offered, IntPtr Table);

    private static bool HasMentoringEditorOnMainThread() =>
        NativeUiTableHelper.AllElements().Any(e => NativeUiTableHelper.IsShown(e) &&
            NativeUiTableHelper.ElementHasEvent(e, "EventFmxRevertMentoringGroupChanges"));

    private static (MentoringEditor? Editor, string? Reason) FindMentoringEditorOnMainThread(
        MentoringGroupsSnapshot before, MentoringGroupsSnapshot now, int[] targetIds, MentoringBindings bindings)
    {
        if (!HasMentoringEditorOnMainThread()) return (null, "未找到师徒选人页的取消按钮。");
        var index = MentoringRules.NewEmptyGroupIndex(before, now);
        if (index < 0)
            return (null, $"未能唯一核实新增空组（原有 {before.Groups.Count} 组，现有 {now.Groups.Count} 组，" +
                $"已证实空组 {now.Groups.Count(g => g.EmptyConfirmed)} 个，原分组是否保留 " +
                $"{MentoringRules.Membership(now.Groups.Where(g => !g.EmptyConfirmed)) == MentoringRules.Membership(before.Groups)}）。");
        var row = $"{NativeV101Readers.MentoringGroupRoot}.{index}";
        var offered = ReadMentoringIdsOnMainThread($"{row}.PlayersAvailableForMentoring",
            $"{bindings.Root}.offered", out _, out var counts);
        if (offered is null) return (null, $"第 {index + 1} 组候选球员编号尚未完整读取（{counts}）。");
        // Rebinding is not evidence that a list is incomplete. Compare the
        // actual candidate IDs across frames, allowing a change in display order.
        var previous = bindings.LastOffered;
        bindings.LastOffered = offered;
        if (previous is null || !previous.ToHashSet().SetEquals(offered))
            return (null, $"第 {index + 1} 组候选名单仍在变化（{counts}）。");
        var missing = targetIds.Except(offered).ToArray();
        if (missing.Length > 0)
            return (null, $"第 {index + 1} 组的 {offered.Length} 名候选人未包含编号 {string.Join(", ", missing)}。");
        if (ReadMentoringSelectionOnMainThread(row, bindings) is not { Length: 0 })
            return (null, $"未能核实新增组的已选名单为空（{bindings.SelectionState}）。");
        var table = MatchMentoringTableOnMainThread(offered, targetIds[0], IntPtr.Zero, bindings);
        if (table == IntPtr.Zero) return (null, $"无法唯一匹配 {offered.Length} 人的师徒候选表（{bindings.TableState}）。");
        return (new MentoringEditor(row, offered, table), null);
    }

    // A null result means we have no complete list yet. Only an observed count
    // of zero can denote an empty selection.
    private static int[]? ReadMentoringIdsOnMainThread(string path, string root, out bool bound, out string state)
    {
        bound = false;
        int? count = null;
        var rows = BindingAccess.TryPullList(path, root, ["UniqueId"], ref bound, maxItems: 256, reportCount: n => count = n);
        var ids = rows.Select(r => int.TryParse(r.GetValueOrDefault("UniqueId"), out var id) ? id : 0).ToArray();
        var valid = ids.Count(id => id > 0);
        var distinct = ids.Where(id => id > 0).Distinct().Count();
        state = $"总数 {count?.ToString() ?? "未知"}，读取 {rows.Count}，有效编号 {valid}，不同编号 {distinct}";
        return count == rows.Count && distinct == rows.Count ? ids : null;
    }

    private static int[]? ReadMentoringSelectionOnMainThread(string row, MentoringBindings bindings)
    {
        var ids = ReadMentoringIdsOnMainThread($"{row}.SelectedPlayers", $"{bindings.Root}.selected", out _, out var state);
        bindings.SelectionState = state;
        return ids;
    }

    // Locate the editor's own checkable table by its entire roster. Once pinned,
    // find the player again in the live sort order immediately before selecting.
    private static IntPtr MatchMentoringTableOnMainThread(int[] offered, int playerId, IntPtr pinned,
        MentoringBindings bindings)
    {
        if (!HasMentoringEditorOnMainThread()) return IntPtr.Zero;
        var tables = NativeUiTableHelper.FindCheckableTables();
        var matched = IntPtr.Zero;
        bindings.TableState = $"可勾选表 {tables.Count} 张，行数 {string.Join("/", tables.Select(t => t.ItemCount))}";
        foreach (var table in tables)
        {
            if (pinned != IntPtr.Zero && table.Pointer != pinned) continue;
            var selection = table.ListElement?.SelectionInternal;
            if (selection is null || table.ItemCount != offered.Length) continue;
            var ids = new int[offered.Length];
            var bound = false;
            for (var i = 0; i < ids.Length; i++)
            {
                TypedValue? item;
                try { item = table.GetItemFromView(i)?.TryCast<TypedValue>(); }
                catch { continue; }
                if (item is null || item.IsNull) continue;
                var row = $"{bindings.Root}.table{table.Pointer.ToInt64():x}.{i}";
                if (BindingAccess.TryGetValue(row)?.Pointer != item.Pointer && !BindingAccess.TrySetNode(row, item)) continue;
                int.TryParse(BindingAccess.TryReadOrBindString($"{row}.UniqueId", ref bound), out ids[i]);
            }
            bindings.TableOrders.TryGetValue(table.Pointer, out var previous);
            bindings.TableOrders[table.Pointer] = ids;
            var distinct = ids.Where(id => id > 0).Distinct().Count();
            if (distinct != ids.Length || previous is null || !previous.SequenceEqual(ids))
            {
                bindings.TableState += $"，编号 {distinct}/{ids.Length}，待排序稳定";
                return IntPtr.Zero;
            }
            var index = MentoringRules.CandidateIndex(offered, ids, playerId);
            if (index < 0)
            {
                bindings.TableState += $"，候选差异 {offered.Except(ids).Count()}";
                continue;
            }
            if (matched != IntPtr.Zero)
            {
                bindings.TableState += "，有多个匹配表";
                return IntPtr.Zero;
            }
            matched = table.Pointer;
            if (pinned != IntPtr.Zero && !selection.Contains(index)) selection.SetSelected(index, true);
        }
        return matched;
    }

    private static void TrySetMentoringGroupNameOnMainThread(string name)
    {
        var b = BindingAccess.Bindings;
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var box = e.TryCast<BindableTextEditBox>();
            if (box?.m_textField is null) continue;
            try
            {
                var key = box.m_bindingKey;
                if (b is null || !b.Exists(ref key)) continue;
                var path = b.GetPathDebug(ref key) ?? string.Empty;
                var leaf = path[(path.LastIndexOf('.') + 1)..];
                if (string.Equals(leaf, "newgroupname", StringComparison.OrdinalIgnoreCase))
                {
                    box.m_textField.value = name;
                    return;
                }
            }
            catch { }
        }
    }

    private static async Task AbandonMentoringEditorAsync(MentoringGroupsSnapshot before, CancellationToken ct)
    {
        if (!await MainThreadDispatcher.RunAsync(() => PressEnabledButtonByEvent("EventFmxRevertMentoringGroupChanges"), ct)) return;
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(250, ct);
            if (!await MainThreadDispatcher.RunAsync(HasMentoringEditorOnMainThread, ct)) break;
        }
        if (await MainThreadDispatcher.RunAsync(HasMentoringEditorOnMainThread, ct)) return;
        var now = await ReadMentoringSettledAsync(ct);
        var emptyIdx = MentoringRules.NewEmptyGroupIndex(before, now);
        if (emptyIdx < 0) return;
        await DeleteMentoringGroupAsync(now, emptyIdx, ct);
    }

    private static async Task<bool> DeleteMentoringGroupAsync(MentoringGroupsSnapshot before, int index, CancellationToken ct)
    {
        var target = before.Groups[index];
        if (!MentoringRules.IsReadable(before, target.Name) || MentoringRules.UniqueIndex(before, target.Name) != index)
            return false;
        SIRadioButton? FindButton()
        {
            SIRadioButton? match = null;
            foreach (var e in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(e) || e.TryCast<SIRadioGroup>() is not { } radio) continue;
                try
                {
                    if (!string.Equals(radio.SelectionBinding?.Path, "selectedmentoringgroup", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var buttons = radio.m_radioButtons;
                    if (buttons is null || buttons.Count != before.Groups.Count) continue;
                    if (buttons[index]?.TryCast<SIRadioButton>() is not { enabledInHierarchy: true } button) continue;
                    // The native radio list is bound directly to team.MentoringGroups.
                    // Some skins render a separate count beside the label or no text element.
                    var direct = string.Equals(radio.ItemsBinding?.Path?.TrimStart('.'), "team.mentoringgroups",
                        StringComparison.OrdinalIgnoreCase);
                    var named = FindElementsOfType<TextElement>(button).Any(label =>
                        BindingAccess.CleanRichText(label.text ?? string.Empty).Trim().Equals(target.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (!direct && !named) continue;
                    if (match is not null) return null;
                    match = button;
                }
                catch { return null; }
            }
            return match;
        }

        var selected = await MainThreadDispatcher.RunAsync(() =>
        {
            if (HasMentoringEditorOnMainThread() || FindButton() is not { } button) return false;
            if (!button.value) button.OnClickedOrSubmitted(button);
            return true;
        }, ct);
        if (!selected) return false;
        await Task.Delay(400, ct);

        var pressed = await MainThreadDispatcher.RunAsync(() =>
        {
            var now = NativeV101Readers.ReadMentoringGroups(out _, includeControls: false);
            return !HasMentoringEditorOnMainThread() && MentoringRules.SameRows(before, now) &&
                MentoringRules.UniqueIndex(now, target.Name) == index &&
                FindButton() is { value: true } && PressEnabledButtonByEvent("EventFmxDeleteMentoringGroup");
        }, ct);
        if (!pressed) return false;

        for (var i = 0; i < 16; i++)
        {
            await Task.Delay(300, ct);
            var now = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadMentoringGroups(out _), ct);
            if (now.Error is null && now.Groups.Count == before.Groups.Count - 1) break;
        }
        // A dispatched delete is submitted, even if its effect has not yet appeared.
        return true;
    }

    private static async Task<MentoringGroupsSnapshot> ReadMentoringSettledAsync(CancellationToken ct)
    {
        MentoringGroupsSnapshot? previous = null;
        for (var pass = 0; pass < 7; pass++)
        {
            if (pass > 0) await Task.Delay(220, ct);
            var snap = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadMentoringGroups(out _), ct);
            if (MentoringRules.SameRows(previous, snap)) return snap;
            previous = snap;
        }
        return previous! with { Error = previous.Error ?? "师徒小组成员仍在加载，请重新读取。" };
    }

    private static async Task<GameActionApplyResult> ReadbackMentoringGroupsAsync(
        ActionStep step, string? beforeText, bool submitted, CancellationToken ct)
    {
        var snap = await ReadMentoringSettledAsync(ct);
        var afterText = snap.Error ?? $"{snap.Groups.Count} groups: {string.Join("; ", snap.Groups.Select(g => $"{g.Name}({string.Join(",", g.Members.Select(m => $"{m.Name} #{m.PlayerId}"))})"))}";
        var ok = MentoringRules.MatchesReadback(step, snap);
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = ok ? $"师徒小组回读确认：{afterText}" : $"师徒小组当前：{afterText}",
            ReadbackBefore = beforeText,
            ReadbackAfter = afterText
        };
    }

    // ------------------------------------------------------------------ 8. Player Traits

    private static async Task<GameActionApplyResult> ExecuteManagePlayerTraitAsync(ActionStep step, CancellationToken ct)
    {
        var player = step.Parameters.GetValueOrDefault("player", string.Empty).Trim();
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var trait = step.Parameters.GetValueOrDefault("trait", string.Empty).Trim();

        var nav = await NativeScreenNavigation.OpenPlayerTrainingAsync(player, ct);
        if (!nav.Navigated) return Failed(nav.Message);

        // Open #ActionsBar, wait for entries, invoke matching entry!
        var opened = await MainThreadDispatcher.RunAsync(() =>
        {
            NativeContextMenuHelper.CloseMenu();
            var menu = NativeContextMenuHelper.FindActionsMenu("ActionsBar");
            return menu is not null && NativeContextMenuHelper.TryOpenMenu(menu);
        }, ct);
        if (!opened) return Failed("未能在球员训练页打开 #ActionsBar 菜单。");

        List<NativeMenuEntry> entries = new();
        var prevKey = string.Empty;
        var stopAt = Environment.TickCount64 + 3500;
        while (Environment.TickCount64 < stopAt)
        {
            await Task.Delay(220, ct);
            entries = await MainThreadDispatcher.RunAsync(NativeContextMenuHelper.ReadOpenMenuEntries, ct);
            var key = string.Join("|", entries.Select(e => e.Path));
            if (entries.Count > 0 && key == prevKey) break;
            prevKey = key;
        }

        var (teachable, removable, stop) = NativeV101Readers.ClassifyTraitEntries(entries);
        NativeMenuEntry? chosen = null;
        string? beforeText = stop?.Shown ?? "None";

        if (operation == "cancel")
        {
            chosen = stop;
            if (chosen is null)
            {
                await MainThreadDispatcher.RunAsync(NativeContextMenuHelper.CloseMenu, ct);
                return Failed("该球员当前没有正在进行的习惯训练。", beforeText);
            }
        }
        else if (operation == "learn")
        {
            if (stop is not null)
            {
                await MainThreadDispatcher.RunAsync(NativeContextMenuHelper.CloseMenu, ct);
                return Failed($"该球员正在训练习惯（{stop.Shown}），请先中止。", beforeText);
            }
            chosen = teachable.FirstOrDefault(e => e.Path.Equals(trait, StringComparison.OrdinalIgnoreCase) || e.Shown.Equals(trait, StringComparison.OrdinalIgnoreCase))
                     ?? teachable.FirstOrDefault(e => e.Shown.Contains(trait, StringComparison.OrdinalIgnoreCase));
            if (chosen is null)
            {
                await MainThreadDispatcher.RunAsync(NativeContextMenuHelper.CloseMenu, ct);
                return Failed($"可学习惯中未找到「{trait}」。", beforeText);
            }
        }
        else if (operation == "unlearn")
        {
            if (stop is not null)
            {
                await MainThreadDispatcher.RunAsync(NativeContextMenuHelper.CloseMenu, ct);
                return Failed($"该球员正在训练习惯（{stop.Shown}），请先中止。", beforeText);
            }
            chosen = removable.FirstOrDefault(e => e.Path.Equals(trait, StringComparison.OrdinalIgnoreCase) || e.Shown.Equals(trait, StringComparison.OrdinalIgnoreCase))
                     ?? removable.FirstOrDefault(e => e.Shown.Contains(trait, StringComparison.OrdinalIgnoreCase));
            if (chosen is null)
            {
                await MainThreadDispatcher.RunAsync(NativeContextMenuHelper.CloseMenu, ct);
                return Failed($"可移除习惯中未找到「{trait}」。", beforeText);
            }
        }
        else
        {
            await MainThreadDispatcher.RunAsync(NativeContextMenuHelper.CloseMenu, ct);
            return Failed($"不支持的习惯操作：{operation}");
        }

        var invoked = await MainThreadDispatcher.RunAsync(() => NativeContextMenuHelper.TryInvokeEntry(chosen.RawEntry, closeAfter: true), ct);
        if (!invoked) return Failed($"触发习惯菜单项「{chosen.Shown}」失败。", beforeText);

        // Handle assistant's confirmation dialog if one appears (player already confirmed our proposal).
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(250, ct);
            if (await MainThreadDispatcher.RunAsync(() => ConfirmVisibleDialog(), ct)) break;
        }

        await Task.Delay(700, ct);
        return await ReadbackPlayerTraitAsync(step, beforeText, chosen.Shown, submitted: true, ct);
    }

    private static async Task<GameActionApplyResult> ReadbackPlayerTraitAsync(
        ActionStep step, string? beforeText, string? chosenTrait, bool submitted, CancellationToken ct)
    {
        var player = step.Parameters.GetValueOrDefault("player", string.Empty);
        var operation = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var target = chosenTrait ?? step.Parameters.GetValueOrDefault("trait", string.Empty);

        var after = await NativeV101Readers.ReadPlayerTraitsAsync(player, ct);
        if (!after.IsPageOpen)
            return new GameActionApplyResult { Submitted = submitted, ObservedStatus = VerificationStatus.Unverified, Message = "球员训练页未打开，无法回读习惯训练状态。", ReadbackBefore = beforeText };

        var ok = operation switch
        {
            "learn" => !string.IsNullOrWhiteSpace(after.CurrentTraining) ||
                       !after.TeachableTraits.Any(t => t.Shown.Equals(target, StringComparison.OrdinalIgnoreCase)),
            "unlearn" => !string.IsNullOrWhiteSpace(after.CurrentTraining) &&
                         !after.RemovableTraits.Any(t => t.Shown.Equals(target, StringComparison.OrdinalIgnoreCase)),
            "cancel" => string.IsNullOrWhiteSpace(after.CurrentTraining),
            _ => false
        };
        var afterText = string.IsNullOrWhiteSpace(after.CurrentTraining) ? "No active trait training" : after.CurrentTraining;
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = ok ? $"习惯训练回读确认：{afterText}" : $"习惯训练当前状态：{afterText}",
            ReadbackBefore = beforeText,
            ReadbackAfter = afterText
        };
    }
}
