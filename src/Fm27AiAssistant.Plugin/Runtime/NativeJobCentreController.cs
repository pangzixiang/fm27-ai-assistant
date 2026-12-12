using System.Text.Json;
using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Native FM27 Job Centre, Job Security, and Manager Career lifecycle controller
/// (unemployed job hunting, applying for vacancies, declaring interest, withdrawing applications, and resigning).
/// Works both while employed and after being sacked / unemployed.
/// </summary>
internal static partial class NativeJobCentreController
{
    private static readonly string[] CareerTabLabels = { "生涯", "Career", "我的个人资料", "My Profile" };
    private static readonly string[] JobCentreLabels = { "经理岗位空缺", "岗位空缺", "工作中心", "职缺", "职位空缺", "求职", "Job Centre", "Job Center", "Job Vacancies", "Manager Jobs", "Available Jobs" };
    private static readonly string[] JobSecurityLabels = { "帅位稳固度", "帅位稳固", "工作稳定性", "工作安全", "职位稳固", "Job Security", "经理岗位空缺" };
    private static readonly string[] VacancyPanelKeywords = { "JobCentre", "JobCenter", "JobVacanc", "JobsScreen", "JobMarket" };
    private static readonly string[] SecurityPanelKeywords = { "JobSecurity", "Job_Security" };

    public static bool IsUnemployed(GameSnapshot header) =>
        header.Save.IsLoaded &&
        (string.IsNullOrWhiteSpace(header.Save.ClubId) || header.Save.ClubId == "0") &&
        !string.IsNullOrWhiteSpace(header.Save.ManagerName);

    public static async Task<JobCentreSnapshot> QueryJobCentreAsync(string? requestJson, CancellationToken ct, bool passive = false)
    {
        var view = "vacancies";
        string? search = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(requestJson))
            {
                using var doc = JsonDocument.Parse(requestJson);
                var r = doc.RootElement;
                if (r.TryGetProperty("view", out var v) && v.ValueKind == JsonValueKind.String)
                    view = v.GetString()!.Trim().ToLowerInvariant();
                if (r.TryGetProperty("search", out var s) && s.ValueKind == JsonValueKind.String)
                    search = s.GetString();
            }
        }
        catch { }

        if (passive) return await MainThreadDispatcher.RunAsync(() => ReadJobCentreOnMainThread(view, search), ct);
        await NavigateToJobCentreAsync(view, ct);
        return await WaitForJobCentreRowsAsync(view, search, ct);
    }

    public static async Task<bool> NavigateToJobCentreAsync(string view, CancellationToken ct)
    {
        var header = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, ct);
        if (!header.Save.IsLoaded || header.Match.IsDuringMatch)
            return false;

        if (await MainThreadDispatcher.RunAsync(() => JobTable() is not null, ct))
            return true;

        var labels = view == "security" ? JobSecurityLabels : JobCentreLabels;
        var panelKeywords = view == "security" ? SecurityPanelKeywords : VacancyPanelKeywords;

        if (await TryOpenJobViewAsync(view, () => TrySelectNavDropdownOrButtonOnMainThread(labels), ct))
            return true;

        // Post-match news and other full-screen panels can hide Career's navigation controls.
        var portal = await NativeScreenNavigation.NavigateAsync("portal", null, ct);
        if (portal.Navigated)
        {
            var career = await NativeScreenNavigation.OpenSecondaryPageAsync(view, NativeScreenNavigation.PortalGuid,
                "生涯", "Career", null, () => JobTable() is not null, ct, labels);
            if (career.Navigated) return true;
        }

        if (await MainThreadDispatcher.RunAsync(() => TrySelectNavDropdownOrButtonOnMainThread(CareerTabLabels), ct))
        {
            await Task.Delay(500, ct);
            if (await TryOpenJobViewAsync(view, () => TrySelectNavDropdownOrButtonOnMainThread(labels), ct))
                return true;
        }

        return await TryOpenJobViewAsync(view, () => TryOpenPanelByKeywordOnMainThread(panelKeywords), ct);
    }

    private static async Task<bool> TryOpenJobViewAsync(string view, Func<bool> open, CancellationToken ct)
    {
        if (!await MainThreadDispatcher.RunAsync(open, ct))
            return false;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await Task.Delay(250, ct);
            if (await MainThreadDispatcher.RunAsync(() => JobTable() is not null, ct))
                return true;
        }
        return false;
    }

    private static bool TryOpenPanelByKeywordOnMainThread(string[] panelKeywords)
    {
        try
        {
            var events = BindingAccess.Events;
            if (events is null) return false;
            var allPanels = Resources.FindObjectsOfTypeAll<PanelID>();
            if (allPanels is null) return false;

            PanelID? match = null;
            foreach (var p in allPanels)
            {
                if (p is null || string.IsNullOrWhiteSpace(p.name)) continue;
                if (panelKeywords.Any(k => p.name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                {
                    match = p;
                    break;
                }
            }
            if (match is null) return false;

            events.SendEvent(new OpenSubtabEvent
            {
                MainTabPanelID = match,
                SubtabPanelID = match
            }.TryCast<SI.Core.EventBase>());
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static JobCentreSnapshot ReadJobCentreOnMainThread(string view, string? search)
    {
        var page = ReadPage(view);
        return Result(page.Snapshot, page.Snapshot.Vacancies, search);
    }

    internal static string DescribeJobCentreNavigationFailureOnMainThread()
    {
        var choices = DumpNavDropdownSummaryOnMainThread();
        const string hint = "FM27 did not open the requested job view. Open Career > Job Centre or Job Security in FM27. The vacancy list could not be checked.";
        return string.IsNullOrWhiteSpace(choices)
            ? hint + " No career navigation choices are visible on the current screen."
            : $"{hint} Visible navigation choices: {choices}";
    }

    private static string DumpNavDropdownSummaryOnMainThread()
    {
        var items = new List<string>();
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.TryCast<SIDropdown>() is not { m_choices: { Count: > 0 } } dd) continue;
                var name = el.name ?? string.Empty;
                if (!name.Contains("NavTab", StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains("YourWorld", StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains("SecondaryTab", StringComparison.OrdinalIgnoreCase))
                    continue;
                var labels = new List<string>();
                for (var i = 0; i < dd.m_choices.Count; i++)
                {
                    var t = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(dd.m_choices[i]));
                    var guid = NativeScreenNavigation.PageGuid(dd.m_choices[i]);
                    labels.Add($"{t}({guid?[..Math.Min(8, guid.Length)] ?? ""})");
                }
                items.Add($"{name}:[{string.Join(",", labels)}]");
            }
        }
        catch { }
        return string.Join(" | ", items);
    }

    public static async Task<GameActionApplyResult> ExecuteManagerCareerActionAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var clubName = step.Parameters.GetValueOrDefault("clubName");
        int? jobIndex = int.TryParse(step.Parameters.GetValueOrDefault("jobIndex"), out var ji) ? ji : null;
        var expectedCurrent = step.Parameters.GetValueOrDefault("expectedCurrent");

        switch (op)
        {
            case "resign_club":
            case "resign_nation":
            {
                var header = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, ct);
                if (IsUnemployed(header) && op == "resign_club")
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Rejected,
                        Message = "Manager is already unemployed."
                    };
                }
                if (op == "resign_club" && !string.IsNullOrWhiteSpace(expectedCurrent) &&
                    !header.Save.ClubName.Contains(expectedCurrent, StringComparison.OrdinalIgnoreCase))
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Stale,
                        Message = $"expected_current '{expectedCurrent}' does not match current club '{header.Save.ClubName}'."
                    };
                }

                var actionId = op == "resign_nation" ? "HumanNationResign" : "HumanClubResign";
                var triggered = await MainThreadDispatcher.RunAsync(() =>
                    TryClickActionButtonOnMainThread(new[] { actionId, "Resign", "辞职" }), ct);

                if (!triggered)
                {
                    await NativeScreenNavigation.NavigateAsync("board", null, ct);
                    await Task.Delay(500, ct);
                    triggered = await MainThreadDispatcher.RunAsync(() =>
                        TryClickActionButtonOnMainThread(new[] { actionId, "Resign", "辞职" }), ct);
                }

                if (!triggered)
                {
                    await NativeFormAndPersonHelper.OpenPersonProfileAsync(null, header.Save.ManagerName, ct);
                    var (ok, _) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                        new[] { actionId }, new[] { "辞职", "Resign" }, ct, confirmDialogAfter: true);
                    triggered = ok;
                }

                if (!triggered)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Failed,
                        Message = $"Could not locate native resign control ({actionId})."
                    };
                }

                await ConfirmDialogIfOpenAsync(ct);
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"Submitted {op} ({actionId}) and confirmed dialog."
                };
            }

            case "apply_all_jobs":
            {
                await NavigateToJobCentreAsync("vacancies", ct);
                var all = await WaitForJobCentreRowsAsync("vacancies", null, ct);
                if (!all.IsPageOpen || !all.RowsComplete || !all.Vacancies.Any(r => r.IsVacant))
                    return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected,
                        Message = "The complete list of vacant jobs could not be confirmed." };
                var (clickState, btnLabel) = await MainThreadDispatcher.RunAsync(() =>
                    TryClickActionButtonStateOnMainThread(new[] { "EventFmxApplyForAllJobs", "PersonApplyForAllJobs", "申请全部职位", "申请所有职位", "Apply for All Jobs" }), ct);
                if (clickState == ButtonClickState.Disabled)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Rejected,
                        Message = $"FM27 shows '{btnLabel}' as DISABLED on Job Centre (no eligible vacancies left to batch-apply)."
                    };
                }
                if (clickState != ButtonClickState.Clicked)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Failed,
                        Message = "Could not find 'Apply for All Jobs' button on Job Centre."
                    };
                }
                var (confirmed, remainingDialog) = await ConfirmDialogsIfOpenAsync(ct);
                if (!string.IsNullOrWhiteSpace(remainingDialog))
                {
                    return new GameActionApplyResult
                    {
                        Submitted = true,
                        ObservedStatus = VerificationStatus.PendingInGame,
                        ReadbackAfter = remainingDialog,
                        Message = $"Clicked '{btnLabel}' and confirmed {confirmed} dialog(s), but FM27 is still showing modal dialog '{remainingDialog}'. Call respond_dialog to finish."
                    };
                }
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"Applied to all available jobs on Job Centre (confirmed {confirmed} modal dialog(s))."
                };
            }

            case "apply_job":
            case "declare_interest":
            case "withdraw_application":
            {
                var targetView = op == "declare_interest" ? "security" : "vacancies";
                await NavigateToJobCentreAsync(targetView, ct);
                var list = await WaitForJobCentreRowsAsync(targetView, clubName, ct);
                var matches = list.Vacancies.Where(r =>
                    (!jobIndex.HasValue || r.Index == jobIndex.Value) &&
                    (string.IsNullOrWhiteSpace(clubName) || string.Equals(r.ClubOrNation, clubName.Trim(), StringComparison.OrdinalIgnoreCase))).ToList();
                if (matches.Count != 1 || (string.IsNullOrWhiteSpace(clubName) && !jobIndex.HasValue) ||
                    op == "apply_job" && !matches[0].IsVacant ||
                    op == "withdraw_application" && !matches[0].IsApplicationPending)
                    return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected,
                        Message = "Job no longer matches its exact club, row or application status. Refresh Job Centre." };
                var candidate = matches[0];
                var (rowSelected, matchedClub, selectError) = await SelectVerifiedJobAsync(candidate, ct);
                if (!rowSelected)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Failed,
                        Message = selectError ?? $"Could not find matching job row for '{clubName ?? jobIndex?.ToString()}' on Job Centre. Aborted without clicking apply."
                    };
                }

                // Wait for the right-hand detail panel ("<Club>经理职位" / "<Club> Manager Job") to switch to the selected club
                // so we NEVER click Apply on the wrong default row (e.g. row 0).
                string? detailHeader = null;
                var panelMatched = string.IsNullOrWhiteSpace(matchedClub);
                if (!panelMatched)
                {
                    for (var attempt = 0; attempt < 8; attempt++)
                    {
                        await Task.Delay(200, ct);
                        detailHeader = await MainThreadDispatcher.RunAsync(ReadSelectedJobPanelHeaderOnMainThread, ct);
                        if (JobCentreRowRules.MatchesDetailHeader(detailHeader, matchedClub))
                        {
                            panelMatched = true;
                            break;
                        }
                    }
                    if (!panelMatched)
                    {
                        return new GameActionApplyResult
                        {
                            Submitted = false,
                            ObservedStatus = VerificationStatus.Failed,
                            Message = $"Selected row for '{matchedClub}', but the Job Centre detail panel still shows '{detailHeader ?? "(none)"}'. Aborted to avoid applying to the wrong club."
                        };
                    }
                }
                else
                {
                    await Task.Delay(400, ct);
                }

                var actionIds = op switch
                {
                    "apply_job" => new[] { "TeamApplyForJob", "TeamContainerApplyForJob", "EventFmxApplyForJob" },
                    "declare_interest" => new[] { "EventFmxDeclareInterestInJob", "DeclareInterestInJob" },
                    _ => new[] { "WithdrawJobApplication", "TeamWithdrawJobApplication" }
                };
                var keywords = op switch
                {
                    "apply_job" => new[] { "申请执教", "EventFmxApplyForJob", "TeamApplyForJob", "TeamContainerApplyForJob", "申请职位", "申请工作", "Apply for Job" },
                    "declare_interest" => new[] { "公开表示对这个职位感兴趣", "对这个职位感兴趣", "EventFmxDeclareInterestInJob", "表达兴趣", "宣布有兴趣", "Declare Interest" },
                    _ => new[] { "撤回申请", "取消申请", "Withdraw Application", "Withdraw" }
                };

                var (btnState, btnText) = await MainThreadDispatcher.RunAsync(() => TryClickActionButtonStateOnMainThread(keywords), ct);
                if (btnState == ButtonClickState.Disabled)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Rejected,
                        Message = $"FM27 shows '{btnText}' as DISABLED for '{matchedClub ?? clubName ?? $"row #{jobIndex}"}' (already applied, recently rejected, or ineligible)."
                    };
                }

                var clicked = btnState == ButtonClickState.Clicked;
                string matchedInfo = clicked ? (btnText ?? op) : op;
                string? remainingDialog = null;
                var confirmedDialogs = 0;
                if (!clicked)
                {
                    var (ctxOk, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                        actionIds, keywords, ct, confirmDialogAfter: true);
                    clicked = ctxOk;
                    if (!string.IsNullOrWhiteSpace(matched)) matchedInfo = matched;
                }
                else
                {
                    (confirmedDialogs, remainingDialog) = await ConfirmDialogsIfOpenAsync(ct);
                }

                if (!clicked)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Failed,
                        Message = $"Could not find enabled '{op}' button or context menu action for '{matchedClub ?? clubName ?? jobIndex?.ToString() ?? "selected row"}' on Job Centre (detail panel: '{detailHeader ?? "(none)"}')."
                    };
                }

                if (!string.IsNullOrWhiteSpace(remainingDialog))
                {
                    return new GameActionApplyResult
                    {
                        Submitted = true,
                        ObservedStatus = VerificationStatus.PendingInGame,
                        ReadbackAfter = remainingDialog,
                        Message = $"Clicked '{matchedInfo}' for '{matchedClub ?? clubName ?? $"row #{jobIndex}"}' and confirmed {confirmedDialogs} dialog(s), but modal '{remainingDialog}' is still open. Call respond_dialog to finish."
                    };
                }

                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Applied,
                    ReadbackAfter = detailHeader,
                    Message = $"Executed '{op}' ({matchedInfo}) for '{matchedClub ?? clubName ?? $"row #{jobIndex}"}' (confirmed {confirmedDialogs} dialog(s))."
                };
            }

            default:
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Rejected,
                    Message = $"Unsupported manager career operation '{op}'."
                };
        }
    }

    private static bool TrySelectNavDropdownOrButtonOnMainThread(string[] labels)
    {
        // 1. Check visible subtab / panel buttons first
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
            if (el.TryCast<SIButton>() is { } btn)
            {
                var text = NativeGameFlow.ReadButtonText(btn);
                if (labels.Any(l => text.Contains(l, StringComparison.OrdinalIgnoreCase)))
                {
                    try { btn.SimulateButtonClick(true); return true; } catch { }
                }
            }
        }

        // 2. Scan NavTabDropdown / YourWorldDropdown / SecondaryTabDropdownButton choices
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
            if (el.TryCast<SIDropdown>() is not { m_choices: { Count: > 0 } } dd) continue;
            var name = el.name ?? string.Empty;
            if (!name.Contains("NavTab", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("SecondaryTab", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("YourWorld", StringComparison.OrdinalIgnoreCase))
                continue;

            for (var i = 0; i < dd.m_choices.Count; i++)
            {
                var choiceText = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(dd.m_choices[i]));
                if (labels.Any(l => choiceText.Contains(l, StringComparison.OrdinalIgnoreCase)))
                {
                    var guid = NativeScreenNavigation.PageGuid(dd.m_choices[i]);
                    if (!string.IsNullOrWhiteSpace(guid) &&
                        (NativeScreenNavigation.TryOpenSubtabOnMainThread(guid, barOnly: false) ||
                         NativeScreenNavigation.TryOpenPageGuidOnMainThread(guid)))
                    {
                        return true;
                    }
                    try
                    {
                        dd.OnSelectionChangedInternal(i);
                        if (dd.SelectionEvents is { Count: > 0 } sel && BindingAccess.UiEvents is { } q)
                            q.QueueEvents(sel);
                        return true;
                    }
                    catch { }
                }
            }
        }

        return false;
    }

    private enum ButtonClickState { NotFound, Disabled, Clicked }

    private static async Task<(bool Selected, string? MatchedClub, string? Error)> SelectVerifiedJobAsync(
        JobVacancyEntry job, CancellationToken ct)
    {
        var first = await MainThreadDispatcher.RunAsync(() => ReadPage("security"), ct);
        var page = first;
        for (var attempt = 0; attempt < 28 && page.Id != IntPtr.Zero && page.Id == first.Id; attempt++)
        {
            if (page.Snapshot.Vacancies.Any(r => r.Index == job.Index && r.ClubOrNation == job.ClubOrNation))
                return await MainThreadDispatcher.RunAsync(() => SelectJobRowOnMainThread(job, first.Id), ct);
            var offset = page.Snapshot.Vacancies.FirstOrDefault()?.Index > job.Index ? 0 : page.Offset + page.Step;
            if (!await MainThreadDispatcher.RunAsync(() => ScrollJobs(page.Id, offset), ct)) break;
            await Task.Delay(220, ct);
            page = await MainThreadDispatcher.RunAsync(() => ReadPage("security"), ct);
        }
        return (false, null, "The verified job row could not be brought into view.");
    }

    private static (bool Selected, string? MatchedClub, string? Error) SelectJobRowOnMainThread(JobVacancyEntry job, IntPtr tableId)
    {
        try
        {
            var table = JobTable();
            if (table is null || table.Pointer != tableId) return (false, null, "The Job Centre list changed.");
            var candidates = BoundJobs(table).Where(r => r.Index == job.Index && r.Job.Club == job.ClubOrNation &&
                r.Job.IsVacant == job.IsVacant && r.Job.IsApplicationPending == job.IsApplicationPending).ToList();
            if (candidates.Count != 1) return (false, null, "Job changed before selection.");
            var target = candidates[0];
            var rowEl = target.Row;
            var selected = false;

            // 1. Prefer selecting the row's SIRadioButton / Toggle (updates right-hand detail panel without navigating away)
            WalkSubtree(rowEl, child =>
            {
                if (selected || !NativeUiTableHelper.IsShown(child) || !child.enabledInHierarchy) return;
                if (child.TryCast<SIRadioButton>() is { } rb)
                {
                    try { rb.OnClickedOrSubmitted(); selected = true; } catch { }
                    if (!selected)
                    {
                        try { rb.value = true; selected = true; } catch { }
                    }
                }
                else if (child.TryCast<Toggle>() is { } tog)
                {
                    try { tog.value = true; selected = true; } catch { }
                }
            });

            // 2. Also update StreamedListView selection if available so row highlight & right-hand detail panel sync cleanly
            try
            {
                var sel = table.ListElement?.SelectionInternal;
                if (sel is not null)
                {
                    for (var sIdx = 0; sIdx < table.ItemCount; sIdx++)
                    {
                        if (sIdx == target.Index) continue;
                        try { if (sel.Contains(sIdx)) sel.SetSelected(sIdx, false); } catch { }
                    }
                    if (!sel.Contains(target.Index)) sel.SetSelected(target.Index, true);
                    if (sel.Contains(target.Index)) selected = true;
                }
            }
            catch { }

            if (!selected && rowEl.TryCast<SIButton>() is { } btn)
            {
                try { btn.SimulateButtonClick(true); selected = true; } catch { }
            }

            return selected
                ? (true, target.Job.Club, null)
                : (false, target.Job.Club, $"Found row for '{target.Job.Club}' but could not activate its selection control.");
        }
        catch (Exception ex)
        {
            return (false, null, $"Error selecting Job Centre row: {ex.Message}");
        }
    }

    private static string? ReadSelectedJobPanelHeaderOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.TryCast<TextElement>() is not { } te || string.IsNullOrWhiteSpace(te.text)) continue;
                var clean = BindingAccess.CleanRichText(te.text).Trim();
                if (clean.Length is < 4 or > 60) continue;
                if (clean.EndsWith("经理职位", StringComparison.OrdinalIgnoreCase) ||
                    clean.EndsWith("主教练职位", StringComparison.OrdinalIgnoreCase) ||
                    clean.EndsWith("Manager Job", StringComparison.OrdinalIgnoreCase) ||
                    clean.EndsWith("Head Coach Job", StringComparison.OrdinalIgnoreCase))
                    return clean;
            }
        }
        catch { }
        return null;
    }

    private static (ButtonClickState State, string? Label) TryClickActionButtonStateOnMainThread(string[] keywords)
    {
        string? disabledLabel = null;
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el)) continue;
            if (el.TryCast<SIButton>() is not { } btn) continue;
            var text = NativeGameFlow.ReadButtonText(btn);
            var ev = NativeGameFlow.DescribeButtonEvents(btn);
            if (!keywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                                   ev.Contains(k, StringComparison.OrdinalIgnoreCase)))
                continue;
            var label = string.IsNullOrWhiteSpace(text) ? ev : text.Trim();
            if (!el.enabledInHierarchy)
            {
                disabledLabel ??= label;
                continue;
            }
            try { btn.SimulateButtonClick(true); return (ButtonClickState.Clicked, label); } catch { }
        }
        return disabledLabel is not null
            ? (ButtonClickState.Disabled, disabledLabel)
            : (ButtonClickState.NotFound, null);
    }

    private static bool TryClickActionButtonOnMainThread(string[] keywords) =>
        TryClickActionButtonStateOnMainThread(keywords).State == ButtonClickState.Clicked;

    private static async Task ConfirmDialogIfOpenAsync(CancellationToken ct) =>
        await ConfirmDialogsIfOpenAsync(ct);

    private static async Task<(int ConfirmedCount, string? RemainingDialogTitle)> ConfirmDialogsIfOpenAsync(CancellationToken ct)
    {
        var confirmed = 0;
        // FM27 can raise 1 or 2 sequential "请确定" modals (e.g. employed warning + "申请所有主教练职位?").
        // Poll up to ~3.5s, answering up to 3 sequential confirmation dialogs until the modal chain clears.
        var idleTicks = 0;
        for (var tick = 0; tick < 14; tick++)
        {
            await Task.Delay(250, ct);
            var state = await MainThreadDispatcher.RunAsync(() =>
            {
                var dlg = NativeGameFlow.ReadActiveDialogOnMainThread();
                if (dlg is not { IsOpen: true }) return (Open: false, Answered: false, Title: (string?)null);
                var answered = confirmed < 3 && NativeGameFlow.TryAnswerDialogOnMainThread("primary", null);
                return (Open: true, Answered: answered, Title: dlg.Title);
            }, ct);

            if (state.Answered)
            {
                confirmed++;
                idleTicks = 0;
                await Task.Delay(350, ct);
                continue;
            }
            if (state.Open)
                return (confirmed, state.Title);

            if (++idleTicks >= 3 && (confirmed > 0 || tick >= 3))
                return (confirmed, null);
        }

        var tail = await MainThreadDispatcher.RunAsync(() => NativeGameFlow.ReadActiveDialogOnMainThread(), ct);
        return (confirmed, tail is { IsOpen: true } ? tail.Title : null);
    }

    private static void WalkSubtree(VisualElement root, Action<VisualElement> visit)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        var visited = 0;
        while (stack.Count > 0 && visited < 500)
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
