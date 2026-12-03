using System.Text.Json;
using FM.UI;
using Fm27AiAssistant.Core.Actions;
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
internal static class NativeJobCentreController
{
    private static readonly string[] CareerTabLabels = { "生涯", "Career", "我的个人资料", "My Profile" };
    private static readonly string[] JobCentreLabels = { "经理岗位空缺", "岗位空缺", "工作中心", "职缺", "职位空缺", "求职", "Job Centre", "Job Center", "Job Vacancies", "Manager Jobs", "Available Jobs" };
    private static readonly string[] JobSecurityLabels = { "帅位稳固度", "帅位稳固", "工作安全", "职位稳固", "Job Security", "经理岗位空缺" };
    private static readonly string[] VacancyPanelKeywords = { "JobCentre", "JobCenter", "JobVacanc", "JobsScreen", "JobMarket" };
    private static readonly string[] SecurityPanelKeywords = { "JobSecurity", "Job_Security" };

    public static bool IsUnemployed(GameSnapshot header) =>
        header.Save.IsLoaded &&
        (string.IsNullOrWhiteSpace(header.Save.ClubId) || header.Save.ClubId == "0") &&
        !string.IsNullOrWhiteSpace(header.Save.ManagerName);

    public static async Task<JobCentreSnapshot> QueryJobCentreAsync(string? requestJson, CancellationToken ct)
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

        await NavigateToJobCentreAsync(view, ct);
        return await MainThreadDispatcher.RunAsync(() => ReadJobCentreOnMainThread(view, search), ct);
    }

    public static async Task<bool> NavigateToJobCentreAsync(string view, CancellationToken ct)
    {
        var header = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, ct);
        if (!header.Save.IsLoaded || header.Match.IsDuringMatch)
            return false;

        if (view == "vacancies" && await MainThreadDispatcher.RunAsync(() => ReadJobCentreOnMainThread(view, null).IsPageOpen, ct))
            return true;

        var labels = view == "security" ? JobSecurityLabels : JobCentreLabels;
        var panelKeywords = view == "security" ? SecurityPanelKeywords : VacancyPanelKeywords;

        if (await TryOpenJobViewAsync(view, () => TrySelectNavDropdownOrButtonOnMainThread(labels), ct))
            return true;

        // Post-match news and other full-screen panels can hide Career's navigation controls.
        var portal = await NativeScreenNavigation.NavigateAsync("portal", null, ct);
        if (portal.Navigated && await TryOpenJobViewAsync(view, () => TrySelectNavDropdownOrButtonOnMainThread(labels), ct))
            return true;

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
            if (await MainThreadDispatcher.RunAsync(() => ReadJobCentreOnMainThread(view, null).IsPageOpen, ct))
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

    public static JobCentreSnapshot ReadJobCentreOnMainThread(string view, string? search)
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        var unemployed = IsUnemployed(header);
        var vacancies = new List<JobVacancyEntry>();
        var actions = new List<string>();
        var isPageOpen = false;

        try
        {
            // Inspect visible buttons for job actions
            var seenActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var text = NativeGameFlow.ReadButtonText(btn);
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                var isJobControl = ev.Contains("ApplyForJob", StringComparison.OrdinalIgnoreCase) ||
                    ev.Contains("ApplyForAllJobs", StringComparison.OrdinalIgnoreCase) ||
                    ev.Contains("DeclareInterestInJob", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("申请职位", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Apply for Job", StringComparison.OrdinalIgnoreCase);
                isPageOpen |= isJobControl;
                if (!el.enabledInHierarchy) continue;

                if (isJobControl ||
                    ev.Contains("Resign", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("申请", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("表达兴趣", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("撤回", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("辞职", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Apply", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Declare Interest", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("Resign", StringComparison.OrdinalIgnoreCase))
                {
                    var label = string.IsNullOrWhiteSpace(text) ? ev : text;
                    if (seenActions.Add(label)) actions.Add(label);
                }
            }

            // Read visible StreamedListView / StreamedTable rows on Job Centre (经理岗位空缺: 5 columns = Manager | Club | League | Nation | Status)
            var laidRows = NativeUiTableHelper.LaidRows();
            for (var i = 0; i < laidRows.Count; i++)
            {
                var cells = ReadRowCells(laidRows[i].Row);
                if (cells.Count < 5) continue;
                var statusCell = cells[4];
                var looksLikeJobStatus =
                    statusCell.Contains("可用", StringComparison.OrdinalIgnoreCase) ||
                    statusCell.Contains("不稳", StringComparison.OrdinalIgnoreCase) ||
                    statusCell.Contains("安全", StringComparison.OrdinalIgnoreCase) ||
                    statusCell.Contains("稳定", StringComparison.OrdinalIgnoreCase) ||
                    statusCell.Contains("已申请", StringComparison.OrdinalIgnoreCase) ||
                    statusCell.Contains("Available", StringComparison.OrdinalIgnoreCase) ||
                    statusCell.Contains("Insecure", StringComparison.OrdinalIgnoreCase) ||
                    statusCell.Contains("Stable", StringComparison.OrdinalIgnoreCase) ||
                    statusCell.Contains("Secure", StringComparison.OrdinalIgnoreCase) ||
                    statusCell.Contains("Applied", StringComparison.OrdinalIgnoreCase);
                if (!looksLikeJobStatus) continue;

                isPageOpen = true;
                var managerCell = cells[0];
                var clubCell = cells[1];
                var leagueCell = cells[2];
                var nationCell = cells[3];
                if (view == "vacancies" && managerCell != "-" &&
                    !statusCell.Contains("可用", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("Available", StringComparison.OrdinalIgnoreCase))
                {
                    // In vacancies view, prioritize vacant/available jobs first (still include pressured jobs in security view)
                }

                var joined = string.Join(" | ", cells.Take(5));
                if (!string.IsNullOrWhiteSpace(search) &&
                    !joined.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                vacancies.Add(new JobVacancyEntry
                {
                    Index = vacancies.Count,
                    ClubOrNation = clubCell,
                    Role = managerCell == "-" ? "Vacant" : $"Manager: {managerCell}",
                    LeagueOrStatus = $"{leagueCell} · {nationCell} · {statusCell}",
                    RawRow = joined
                });
            }
        }
        catch { }

        return new JobCentreSnapshot
        {
            IsUnemployed = unemployed,
            ManagerName = header.Save.ManagerName,
            CurrentClub = unemployed ? "Unemployed" : header.Save.ClubName,
            IsPageOpen = isPageOpen,
            View = view,
            Vacancies = isPageOpen ? vacancies.Take(80).ToList() : new List<JobVacancyEntry>(),
            AvailableActions = actions.Take(20).ToList(),
            Note = !isPageOpen
                ? DescribeJobCentreNavigationFailureOnMainThread()
                : (vacancies.Count == 0 ? "No matching job vacancies currently listed." : null)
        };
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
                var clicked = await MainThreadDispatcher.RunAsync(() =>
                    TryClickActionButtonOnMainThread(new[] { "EventFmxApplyForAllJobs", "PersonApplyForAllJobs", "申请全部职位", "申请所有职位", "Apply for All Jobs" }), ct);
                if (!clicked)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Failed,
                        Message = "Could not find 'Apply for All Jobs' button on Job Centre."
                    };
                }
                await ConfirmDialogIfOpenAsync(ct);
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = "Applied to all available jobs on Job Centre."
                };
            }

            case "apply_job":
            case "declare_interest":
            case "withdraw_application":
            {
                var targetView = op == "declare_interest" ? "security" : "vacancies";
                await NavigateToJobCentreAsync(targetView, ct);

                var rowSelected = await MainThreadDispatcher.RunAsync(() => SelectJobRowOnMainThread(clubName, jobIndex), ct);
                if (rowSelected) await Task.Delay(750, ct);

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

                var clicked = await MainThreadDispatcher.RunAsync(() => TryClickActionButtonOnMainThread(keywords), ct);
                string matchedInfo = op;
                if (!clicked)
                {
                    // Clicking a row in 经理岗位空缺 opens the club profile; invoke the native ActionsDropdown / ContextMenu action there!
                    var (ctxOk, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                        actionIds, keywords, ct, confirmDialogAfter: true);
                    clicked = ctxOk;
                    if (!string.IsNullOrWhiteSpace(matched)) matchedInfo = matched;
                }
                else
                {
                    await ConfirmDialogIfOpenAsync(ct);
                }

                if (!clicked)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Failed,
                        Message = $"Could not find native '{op}' button or context menu action for '{clubName ?? jobIndex?.ToString() ?? "selected row"}' on Job Centre / Club Profile."
                    };
                }

                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"Executed '{op}' ({matchedInfo}) for '{clubName ?? $"row #{jobIndex}"}'."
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

    private static List<string> ReadRowCells(VisualElement row)
    {
        var cells = new List<string>();
        WalkSubtree(row, child =>
        {
            if (!NativeUiTableHelper.IsShown(child)) return;
            if (child.TryCast<TextElement>() is { } te && !string.IsNullOrWhiteSpace(te.text))
            {
                var clean = BindingAccess.CleanRichText(te.text);
                if (!string.IsNullOrWhiteSpace(clean) && !cells.Contains(clean))
                    cells.Add(clean);
            }
        });
        return cells;
    }

    private static bool SelectJobRowOnMainThread(string? clubName, int? jobIndex)
    {
        try
        {
            var rows = NativeUiTableHelper.LaidRows();
            var filteredIdx = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                var cells = ReadRowCells(rows[i].Row);
                if (cells.Count < 5) continue;
                var statusCell = cells[4];
                if (!statusCell.Contains("可用", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("不稳", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("安全", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("稳定", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("已申请", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("Available", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("Insecure", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("Stable", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("Secure", StringComparison.OrdinalIgnoreCase) &&
                    !statusCell.Contains("Applied", StringComparison.OrdinalIgnoreCase))
                    continue;

                var match = (!string.IsNullOrWhiteSpace(clubName) &&
                             cells.Any(c => c.Contains(clubName, StringComparison.OrdinalIgnoreCase))) ||
                            (string.IsNullOrWhiteSpace(clubName) && jobIndex.HasValue && filteredIdx == jobIndex.Value);
                filteredIdx++;
                if (!match) continue;
                var rowEl = rows[i].Row;
                // Prefer selecting the row's SIRadioButton / Toggle (updates right-hand detail panel without navigating away to Club Profile!)
                var selected = false;
                WalkSubtree(rowEl, child =>
                {
                    if (selected || !NativeUiTableHelper.IsShown(child) || !child.enabledInHierarchy) return;
                    if (child.TryCast<SIRadioButton>() is { } rb)
                    {
                        try { rb.OnClickedOrSubmitted(); selected = true; } catch { }
                    }
                    else if (child.TryCast<Toggle>() is { } tog)
                    {
                        try { tog.value = true; selected = true; } catch { }
                    }
                });
                if (selected) return true;
                if (rowEl.TryCast<SIButton>() is { } btn)
                {
                    btn.SimulateButtonClick(true);
                    return true;
                }
                return false;
            }
        }
        catch { }
        return false;
    }

    private static bool TryClickActionButtonOnMainThread(string[] keywords)
    {
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
            if (el.TryCast<SIButton>() is not { } btn) continue;
            var text = NativeGameFlow.ReadButtonText(btn);
            var ev = NativeGameFlow.DescribeButtonEvents(btn);
            if (keywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                                  ev.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                try { btn.SimulateButtonClick(true); return true; } catch { }
            }
        }
        return false;
    }

    private static async Task ConfirmDialogIfOpenAsync(CancellationToken ct)
    {
        await Task.Delay(500, ct);
        await MainThreadDispatcher.RunAsync(() =>
        {
            if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
                FMDialogHandler.Instance?.PressPrimaryButton(null);
        }, ct);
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
