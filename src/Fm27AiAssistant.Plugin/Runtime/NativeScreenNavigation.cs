using FM.UI;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Opens allowlisted FM27 pages, subtabs, set-piece taker panels, and player training pages
/// via FM27's native navigation dropdowns, subtab bars, OpenBookmarkEvent, and EmbeddedDataClickedEvent.
/// </summary>
internal static class NativeScreenNavigation
{
    private const string TacticsGuid = "a69d2d19d0ea8054b82d191ecfea01be";
    private const string RecruitmentGuid = "bfe5117deac3c454f8970018733ac664";
    private const string StaffGuid = "a6331fde9dbe9fa47a9da59a7fc09715";
    internal const string PortalGuid = "b557c0aee6f6fcb4eb20a1212a26b388";

    /// <summary>Match Day &gt; Opposition Report: the analysts' tiles, team news and previous meetings.</summary>
    internal const string OppositionReportPageGuid = "b96211c5068254e4287314ac009797f1";

    internal static async Task<bool> OpenMatchTacticsAsync(CancellationToken ct)
    {
        if (await MainThreadDispatcher.RunAsync(GameMatchPlayback.IsInMatchTacticsOverlayOpen, ct)) return true;
        if (!await MainThreadDispatcher.RunAsync(GameMatchPlayback.TryOpenInMatchTacticsOverlay, ct)) return false;
        for (var i = 0; i < 25; i++)
        {
            await Task.Delay(200, ct);
            if (await MainThreadDispatcher.RunAsync(GameMatchPlayback.IsInMatchTacticsOverlayOpen, ct)) return true;
        }
        return false;
    }

    public static bool TryOpen(string screen, string? expectedBranch)
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        if (!header.Save.IsLoaded || header.Match.IsDuringMatch ||
            header.Save.SaveBranchKey != expectedBranch || BindingAccess.Events is null)
        {
            return false;
        }

        var pageGuid = screen switch
        {
            ToolNavigationHints.RecruitmentScreen => RecruitmentGuid,
            ToolNavigationHints.StaffScreen => StaffGuid,
            ToolNavigationHints.TrainingScreen => NativeV101Readers.TrainingPageGuid,
            ToolNavigationHints.PortalScreen => PortalGuid,
            ToolNavigationHints.TacticsScreen => TacticsGuid,
            ToolNavigationHints.SetPiecesScreen => NativeV101Readers.SetPiecesPageGuid,
            ToolNavigationHints.PenaltiesScreen => NativeV101Readers.PenaltiesPageGuid,
            ToolNavigationHints.CaptainsScreen => NativeV101Readers.CaptainsPageGuid,
            ToolNavigationHints.CoachAssignmentsScreen => NativeV101Readers.CoachAssignmentsPageGuid,
            ToolNavigationHints.MentoringScreen => NativeV101Readers.MentoringPageGuid,
            ToolNavigationHints.OppositionInstructionsScreen => NativeV101Readers.OppositionInstructionsPageGuid,
            ToolNavigationHints.OpponentReportScreen => OppositionReportPageGuid,
            _ => null
        };
        if (pageGuid is null) return false;
        return TryOpenPageGuidOnMainThread(pageGuid);
    }

    public static async Task<NavigationResultSnapshot> NavigateAsync(string screen, string? target, CancellationToken ct)
    {
        var normalized = (screen ?? string.Empty).Trim().ToLowerInvariant();
        var outcome = await NavigateOutcomeAsync(normalized, target, ct);
        return new NavigationResultSnapshot
        {
            Navigated = outcome.Navigated,
            Screen = normalized,
            Target = target,
            Message = DescribeOutcome(outcome),
            PageReady = outcome.PageReady,
            Route = outcome.Route,
            AvailableEntries = outcome.AvailableEntries.ToList()
        };
    }

    /// <summary>
    /// Navigation receipt: navigated (did FM27 reach the page), pageReady (are the page's controls readable) and
    /// route (primary-tab | bookmark | guid | subtab). An open page that is not ready yet is not a failure.
    /// </summary>
    internal static async Task<NavigationOutcome> NavigateOutcomeAsync(string screen, string? target, CancellationToken ct)
    {
        var normalized = (screen ?? string.Empty).Trim().ToLowerInvariant();
        var header = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, ct);
        if (!header.Save.IsLoaded)
            return NavigationOutcome.Failed("Load a save in FM27 before navigating.");
        if (header.Match.IsDuringMatch && normalized == "tactics")
        {
            var ready = await OpenMatchTacticsAsync(ct);
            return ready ? NavigationOutcome.Reached("match-tactics", true, "Opened the in-match tactics panel.")
                : NavigationOutcome.Failed("FM27 could not open the in-match tactics panel.");
        }
        if (header.Match.IsDuringMatch)
            return NavigationOutcome.Failed("Cannot switch main screens during an active match.");

        await MainThreadDispatcher.RunAsync(DismissTutorialIntroIfPresent, ct);

        switch (normalized)
        {
            case "squad":
                return await OpenSimplePageOutcomeAsync(normalized, NativeClubAndTransfers.SquadPageGuid, ct);
            case "tactics":
                return await OpenSimplePageOutcomeAsync(normalized, TacticsGuid, ct);
            case "recruitment":
                return await OpenRecruitmentDatabaseOutcomeAsync(ct);
            case "staff":
                return await OpenStaffPageAsync(StaffGuid, ct);
            case "portal":
            case "inbox":
                return await OpenPortalOrInboxOutcomeAsync(normalized, openInbox: normalized == "inbox", ct);
            case "registration":
                return await OpenFirstTeamSubpageAsync(normalized, NativeClubAndTransfers.RegistrationPageGuid,
                    NativeClubAndTransfers.IsRegistrationPageOpenOnMainThread, ct);
            case "shirt_numbers":
                return await OpenSubpageOutcomeAsync(normalized, NativeClubAndTransfers.SquadPageGuid, NativeClubAndTransfers.ShirtNumbersPageGuid, ct,
                    () => NativeClubAndTransfers.ReadShirtNumbersOnMainThread().IsPageOpen);
            case "transfers":
                return await OpenTransfersOutcomeAsync(ct);
            case "responsibilities":
                return await OpenResponsibilitiesAsync(ct);
            case "board":
                return await OpenSecondaryPageAsync(normalized, NativeClubAndTransfers.ClubHomePageGuid, "俱乐部愿景", "Club Vision",
                    NativeClubAndTransfers.BoardPageGuid, () => NativeClubAndTransfers.FindMakeBoardRequestDropdownOnMainThread() is not null, ct);
            case "shortlists":
                return await OpenSimplePageOutcomeAsync(normalized, NativeClubAndTransfers.ShortlistsPageGuid, ct,
                    () => NativeUiTableHelper.AllElements().Any(e => e.name == "create-shortlist-button" && NativeUiTableHelper.IsShown(e)));
            case "job_centre":
            case "job_security":
            {
                var view = normalized == "job_security" ? "security" : "vacancies";
                var ok = await NativeJobCentreController.NavigateToJobCentreAsync(view, ct);
                return ok
                    ? NavigationOutcome.Reached("subtab", true, $"Opened {normalized}.")
                    : NavigationOutcome.Failed(
                        await MainThreadDispatcher.RunAsync(NativeJobCentreController.DescribeJobCentreNavigationFailureOnMainThread, ct),
                        await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
            }
            case "training":
                return await OpenSimplePageOutcomeAsync(normalized, NativeV101Readers.TrainingPageGuid, ct,
                    () => NativeV101Readers.ReadTrainingWeekStyles(out _).IsPageOpen);
            case "penalties":
                return await OpenSimplePageOutcomeAsync(normalized, NativeV101Readers.PenaltiesPageGuid, ct,
                    () => NativeV101Readers.ReadPenalties(out _).IsOpen);
            case "opposition_instructions":
                return await OpenSecondaryPageAsync(normalized, TacticsGuid, "对手", "Opposition", NativeV101Readers.OppositionInstructionsPageGuid,
                    () => NativeV101Readers.ReadOppositionInstructions(out _).IsPageOpen, ct);
            case "opponent_report":
                return await OpenSecondaryPageAsync(normalized, TacticsGuid, "对手", "Opposition", OppositionReportPageGuid,
                    IsOppositionReportOpen, ct);
            case "captains":
                return await OpenFirstTeamSubpageAsync(normalized, NativeV101Readers.CaptainsPageGuid,
                    NativeV101Readers.IsCaptainSelectorMounted, ct);
            case "coach_assignments":
                return await OpenCoachAssignmentsAsync(ct);
            case "mentoring":
                return await OpenSubpageOutcomeAsync(normalized, NativeV101Readers.TrainingPageGuid, NativeV101Readers.MentoringPageGuid, ct,
                    () => NativeV101Readers.ReadMentoringGroups(out _).IsPageOpen);
            case "set_pieces":
                return await ToOutcomeAsync(await OpenSetPiecesAsync(normalized, target, openTakers: false, ct), "guid", ct);
            case "set_piece_takers":
                return await ToOutcomeAsync(await OpenSetPiecesAsync(normalized, target, openTakers: true, ct), "guid", ct);
            case "player_training":
                return await ToOutcomeAsync(await OpenPlayerTrainingAsync(target, ct), "subtab", ct);
            default:
                return NavigationOutcome.Failed($"Unsupported screen: {screen}");
        }
    }

    private static async Task<NavigationOutcome> OpenPortalOrInboxOutcomeAsync(
        string screen, bool openInbox, CancellationToken ct)
    {
        var route = "primary-tab";
        await MainThreadDispatcher.RunAsync(() =>
        {
            var closed = ClosePanelsForPortalOnMainThread();
            if (!closed || !IsPortalControlsVisibleOnMainThread())
                TryClickPrimaryTabOnMainThread(PortalGuid);
        }, ct);

        var portalReady = false;
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(150, ct);
            portalReady = await MainThreadDispatcher.RunAsync(IsPortalControlsVisibleOnMainThread, ct);
            if (portalReady) break;
            if (i == 4)
            {
                await MainThreadDispatcher.RunAsync(() =>
                {
                    ClosePanelsForPortalOnMainThread();
                    if (TryClickPrimaryTabOnMainThread(PortalGuid)) route = "primary-tab";
                    if (TryOpenPageGuidOnMainThread(PortalGuid)) route = "guid";
                }, ct);
            }
        }

        if (!portalReady)
            return NavigationOutcome.Failed("FM27 did not display Portal controls (a blocking panel may still be active).",
                await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));

        if (!openInbox)
            return NavigationOutcome.Reached(route, true, $"Navigated to {screen}.");

        var view = await MainThreadDispatcher.RunAsync(ReadMessagesViewOnMainThread, ct);
        var inboxRoute = "none";
        for (var poll = 0; poll < 14 && !view.IsReady; poll++)
        {
            if (InboxMessageReadRules.ShouldOpenMessages(view.IsReady, inboxRoute == "subtab", inboxRoute == "bookmark", poll))
            {
                // Recheck on the main thread. Clicking an already mounted subtab can close it.
                inboxRoute = await MainThreadDispatcher.RunAsync(() =>
                {
                    if (IsMessagesPanelContentVisibleOnMainThread()) return inboxRoute;
                    if (inboxRoute == "none" && TryClickInboxTabOnMainThread()) return "subtab";
                    return TryOpenPortalBookmarkOnMainThread("消息", "Messages", "Inbox") ? "bookmark" : inboxRoute;
                }, ct);
            }
            await Task.Delay(150, ct);
            view = await MainThreadDispatcher.RunAsync(ReadMessagesViewOnMainThread, ct);
        }

        return view.IsOpen
            ? NavigationOutcome.Reached(inboxRoute, view.IsReady,
                $"Navigated to {screen} (view={view.View}, tab={view.Tab ?? "none"}).")
            : NavigationOutcome.Failed("Clicked Inbox ('消息'), but the Messages page did not open.",
                await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
    }

    private static bool ClosePanelsForPortalOnMainThread()
    {
        try
        {
            foreach (var mod in Resources.FindObjectsOfTypeAll<ContinueManagerModule>())
            {
                if (mod is null || !mod.isActiveAndEnabled) continue;
                try { mod.ClosePanelsForPortal(false, false); } catch { }
                if (!mod.IsPortalPanelOpenOrOpening)
                {
                    try { mod.GoToPortalScreen(false, false); } catch { }
                }
                return true;
            }
        }
        catch { }
        return false;
    }

    internal static bool IsPortalControlsVisibleOnMainThread()
    {
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            var name = el.name;
            if (name is not ("NewsItemButton" or "MarkAllReadButton" or "MessagesToolBlockMessageContent" or "SIButton")) continue;
            if (!NativeUiTableHelper.IsShown(el)) continue;
            if (name != "SIButton")
                return true;
            if (el.TryCast<SIButton>() is { } btn)
            {
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                var label = NativeGameFlow.ReadButtonText(btn);
                if (ev.Contains("OpenSubtab", StringComparison.OrdinalIgnoreCase) &&
                    InboxMessageReadRules.IsMessagesTab(label))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Any tab of the messages page is visible (Messages / Tasks / unread filter) or the panel is ready.</summary>
    internal static bool IsMessagesViewOpenOnMainThread() => ReadMessagesViewOnMainThread().IsOpen;

    /// <summary>Strict variant: the Messages panel itself is ready, not just one of its tabs.</summary>
    internal static bool IsMessagesPanelContentVisibleOnMainThread()
    {
        try
        {
            foreach (var mod in Resources.FindObjectsOfTypeAll<NewsActionHandlerModule>())
            {
                if (mod is not null && mod.m_messagesToolOpenAndReady)
                    return true;
            }
        }
        catch { }

        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (el.name is ("MessagesToolBlockMessageContent" or "MessageBodyText" or "MessageTitle") && NativeUiTableHelper.IsShown(el))
                return true;
        }
        return false;
    }

    internal static (bool IsOpen, bool IsReady, string View, string? Tab) ReadMessagesViewOnMainThread()
    {
        var tab = ReadVisibleMessagesTabOnMainThread();
        if (IsMessagesPanelContentVisibleOnMainThread())
            return (true, true, "messages", tab);
        return tab is not null ? (true, false, "messages", tab) : (false, false, "none", null);
    }

    private static string? ReadVisibleMessagesTabOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                if (!NativeGameFlow.DescribeButtonEvents(btn).Contains("OpenSubtab", StringComparison.OrdinalIgnoreCase)) continue;
                var label = NativeGameFlow.ReadButtonText(btn).Trim();
                if (label.Length == 0) continue;
                if (InboxMessageReadRules.IsMessagesTab(label))
                    return "messages";
                if (label.StartsWith("任务", StringComparison.OrdinalIgnoreCase) ||
                    label.StartsWith("Tasks", StringComparison.OrdinalIgnoreCase) ||
                    label.StartsWith("Must Respond", StringComparison.OrdinalIgnoreCase))
                    return "tasks";
                if (label.StartsWith("未读", StringComparison.OrdinalIgnoreCase) ||
                    label.StartsWith("Unread", StringComparison.OrdinalIgnoreCase))
                    return "unread";
            }
        }
        catch { }
        return null;
    }

    private static bool TryClickInboxTabOnMainThread()
    {
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
            if (el.TryCast<SIButton>() is not { } btn) continue;
            var ev = NativeGameFlow.DescribeButtonEvents(btn);
            var label = NativeGameFlow.ReadButtonText(btn).Trim();
            if (ev.Contains("OpenSubtab", StringComparison.OrdinalIgnoreCase) &&
                InboxMessageReadRules.IsMessagesTab(label))
            {
                if (NativeUiTableHelper.ClickButton(btn)) return true;
            }
        }

        return false;
    }

    private static bool TryOpenPortalBookmarkOnMainThread(params string[] labels)
    {
        if (BindingAccess.Events is not { } events)
            return false;
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (el.name != "BookmarkButton" || !NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy)
                continue;
            var label = NativeGameFlow.ReadButtonText(el).Trim();
            if (!labels.Any(prefix => label.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                                      label.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase)))
                continue;
            foreach (var context in NativeUiTableHelper.EnumerateEventContexts(el))
            {
                if (context.TryCast<OpenBookmarkEventContext>() is not { } bookmark)
                    continue;
                try
                {
                    var evt = new OpenBookmarkEvent();
                    bookmark.FillEvent(evt);
                    events.SendEvent(evt);
                    return true;
                }
                catch { }
            }
        }
        return false;
    }

    private static bool TryClickPrimaryTabOnMainThread(string pageGuid)
    {
        var expectedLabels = pageGuid.ToLowerInvariant() switch
        {
            NativeClubAndTransfers.ClubHomePageGuid => new[] { "俱乐部", "Club" },
            PortalGuid => new[] { "经理中心", "Portal", "Home" },
            _ when string.Equals(pageGuid, NativeClubAndTransfers.SquadPageGuid, StringComparison.OrdinalIgnoreCase) => new[] { "阵容", "Squad" },
            _ when string.Equals(pageGuid, TacticsGuid, StringComparison.OrdinalIgnoreCase) => new[] { "战术", "Tactics" },
            _ when string.Equals(pageGuid, RecruitmentGuid, StringComparison.OrdinalIgnoreCase) => new[] { "招募", "Recruitment" },
            _ when string.Equals(pageGuid, StaffGuid, StringComparison.OrdinalIgnoreCase) => new[] { "职员", "Staff" },
            _ when string.Equals(pageGuid, NativeV101Readers.TrainingPageGuid, StringComparison.OrdinalIgnoreCase) => new[] { "训练", "Training" },
            _ when string.Equals(pageGuid, NativeClubAndTransfers.TransferActivityPageGuid, StringComparison.OrdinalIgnoreCase) =>
                new[] { "转会", "转会活动", "Transfers", "Transfer Activity", "Transfer Centre" },
            _ => Array.Empty<string>()
        };

        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
            if (el.TryCast<SIButton>() is not { } btn) continue;
            var ev = NativeGameFlow.DescribeButtonEvents(btn);
            if (!ev.Contains("OpenPrimaryTab", StringComparison.OrdinalIgnoreCase)) continue;

            if (expectedLabels.Length > 0)
            {
                var label = NativeGameFlow.ReadButtonText(btn).Trim();
                if (expectedLabels.Any(wanted => label.Equals(wanted, StringComparison.OrdinalIgnoreCase)))
                    return NativeUiTableHelper.ClickButton(btn);
            }
        }
        return false;
    }

    internal const string StaffAdvertsGuid = "fd9dc01d3924aa744aefe07fdd8472c2";

    internal static bool IsStaffSearchOpenOnMainThread() =>
        NativeUiTableHelper.AllElements().Any(e => e.name == "include-own-staff-text" && NativeUiTableHelper.IsShown(e));

    internal static async Task<NavigationOutcome> OpenStaffPageAsync(string guid, CancellationToken ct)
    {
        bool Ready() => guid == StaffAdvertsGuid
            ? NativeClubAndTransfers.FindStaffAdvertDropdown() is not null
            : IsStaffSearchOpenOnMainThread();
        if (await MainThreadDispatcher.RunAsync(Ready, ct))
            return NavigationOutcome.Reached("none", true, "Staff recruitment controls are ready.");
        await MainThreadDispatcher.RunAsync(() =>
        {
            ClosePanelsForPortalOnMainThread();
            TryClickPrimaryTabOnMainThread(RecruitmentGuid);
        }, ct);
        await Task.Delay(450, ct);
        await MainThreadDispatcher.RunAsync(() => OpenBookmarkOnMainThread(guid, RecruitmentGuid), ct);
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await Task.Delay(250, ct);
            if (await MainThreadDispatcher.RunAsync(Ready, ct))
                return NavigationOutcome.Reached("bookmark", true, "Opened staff recruitment.");
        }
        return NavigationOutcome.Failed("The requested staff recruitment controls did not appear.",
            await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
    }

    internal static bool OpenBookmarkOnMainThread(string pageGuid, string parentGuid)
    {
        if (BindingAccess.Events is not { } events) return false;
        events.SendEvent(new OpenBookmarkEvent
        {
            BookmarkPanelID = new AssetReferenceT<PanelID>(pageGuid),
            MainTabPanelID = new AssetReferenceT<PanelID>(parentGuid)
        }.TryCast<SI.Core.EventBase>());
        return true;
    }

    private static async Task<NavigationOutcome> OpenRecruitmentDatabaseOutcomeAsync(CancellationToken ct)
    {
        const string screen = "recruitment";
        if (await MainThreadDispatcher.RunAsync(NativeClubAndTransfers.IsRecruitmentDatabaseOpenOnMainThread, ct))
            return NavigationOutcome.Reached("none", true, "Already on the Player Database.");

        await MainThreadDispatcher.RunAsync(NativeIgeController.TryCloseIgePanelOnMainThread, ct);
        await Task.Delay(300, ct);
        var route = "subtab";
        if (!await MainThreadDispatcher.RunAsync(TryClickPlayerDatabaseOnMainThread, ct))
        {
            var overview = await OpenSimplePageOutcomeAsync(screen, RecruitmentGuid, ct,
                () => NativeUiTableHelper.AllElements().Any(IsPlayerDatabaseTab));
            if (!overview.Navigated) return overview;
            route = overview.Route;
            if (!await MainThreadDispatcher.RunAsync(TryClickPlayerDatabaseOnMainThread, ct))
                return NavigationOutcome.Failed("The Recruitment screen did not expose a Player Database tab.",
                    await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
            route = "subtab";
        }

        for (var attempt = 0; attempt < 24; attempt++)
        {
            await Task.Delay(250, ct);
            if (await MainThreadDispatcher.RunAsync(NativeClubAndTransfers.IsRecruitmentDatabaseOpenOnMainThread, ct))
                return NavigationOutcome.Reached(route, true, "Opened the Player Database.");
        }
        return NavigationOutcome.Failed("FM27 did not display the Player Database.",
            await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
    }

    internal static bool TryOpenTacticsOverviewTab()
    {
        var elements = NativeUiTableHelper.AllElements();
        if (!elements.Any(e => e.name == "MainTabText" && NativeUiTableHelper.IsShown(e) &&
                NativeUiTableHelper.ReadPlainText(e.TryCast<TextElement>()) is "战术" or "Tactics")) return false;
        return elements.Select(e => e.TryCast<SIButton>()).Any(btn => btn is not null && btn.enabledInHierarchy &&
            NativeUiTableHelper.IsShown(btn) && NativeGameFlow.ReadButtonText(btn).Trim() is "概要" or "Overview" &&
            NativeGameFlow.DescribeButtonEvents(btn).Contains("OpenSubtab", StringComparison.Ordinal) &&
            NativeUiTableHelper.ClickButton(btn));
    }

    private static bool IsPlayerDatabaseTab(VisualElement element) =>
        NativeUiTableHelper.IsShown(element) && element.enabledInHierarchy &&
        element.TryCast<SIButton>() is { } button &&
        NativeGameFlow.ReadButtonText(button).Trim() is "球员数据库" or "Player Database" or "Players in Range" &&
        NativeGameFlow.DescribeButtonEvents(button).Contains("OpenSubtab", StringComparison.Ordinal);

    private static bool TryClickPlayerDatabaseOnMainThread() =>
        NativeUiTableHelper.AllElements().Where(IsPlayerDatabaseTab).Any(element =>
            NativeUiTableHelper.ClickButton(element.TryCast<SIButton>()));

    // Training can expose Coach Assignments directly on the bar, outside every dropdown.
    private static async Task<NavigationOutcome> OpenCoachAssignmentsAsync(CancellationToken ct)
    {
        string? sent = null;
        for (var attempt = 0; attempt < 28; attempt++)
        {
            if (attempt > 0) await Task.Delay(250, ct);
            var open = await MainThreadDispatcher.RunAsync(() =>
            {
                if (NativeCoachAssignments.FindTable() is not null) return true;
                if (sent is not null || NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true }) return false;

                var tabs = NativeUiTableHelper.AllElements()
                    .Where(e => e.enabledInHierarchy && NativeUiTableHelper.IsShown(e))
                    .Select(e => e.TryCast<SIButton>())
                    .Where(b => b is not null && CoachAssignmentRules.IsSubtab(
                        NativeGameFlow.ReadButtonText(b), NativeGameFlow.DescribeButtonEvents(b)))
                    .Take(2).ToList();
                if (tabs.Count == 1)
                {
                    if (NativeUiTableHelper.ClickButton(tabs[0])) sent = "button";
                }
                else if (tabs.Count == 0)
                {
                    if (TryOpenSubtabOnMainThread(NativeV101Readers.CoachAssignmentsPageGuid, barOnly: attempt == 0))
                        sent = "dropdown";
                    else if (attempt == 0)
                    {
                        ClosePanelsForPortalOnMainThread();
                        TryOpenPageGuidOnMainThread(NativeV101Readers.TrainingPageGuid);
                    }
                }
                return false;
            }, ct);
            if (!open) continue;
            var page = await NativeCoachAssignments.ReadAsync(ct);
            var route = sent is null ? "none" : "subtab";
            if (CoachAssignmentRules.IsReady(page))
                return NavigationOutcome.Reached(route, true, sent is null
                    ? "Already on Coach Assignments." : $"Opened Coach Assignments via the {sent}.");
            if (attempt == 27 && page.IsPageOpen)
                return NavigationOutcome.Reached(route, false, page.Error ?? "Waiting for the coach grid.");
        }
        return NavigationOutcome.Failed(sent is null ? "Training did not expose a unique Coach Assignments tab."
            : "FM27 did not open Coach Assignments.", await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
    }

    // Responsibilities is an ordinary SIButton in Club's secondary bar. A direct
    // dropdown selection from the Portal can report success without leaving it.
    private static async Task<NavigationOutcome> OpenResponsibilitiesAsync(CancellationToken ct)
    {
        static SIButton? Tab() => NativeUiTableHelper.AllElements()
            .Where(e => NativeUiTableHelper.IsShown(e) && e.enabledInHierarchy)
            .Select(e => e.TryCast<SIButton>())
            .FirstOrDefault(b => b is not null && NativeGameFlow.ReadButtonText(b).Trim() is "职责" or "Responsibilities" &&
                NativeGameFlow.DescribeButtonEvents(b).Contains("OpenSubtab", StringComparison.Ordinal));

        var route = "none";
        for (var i = 0; i < 30; i++)
        {
            if (i > 0) await Task.Delay(250, ct);
            var result = await MainThreadDispatcher.RunAsync(() =>
            {
                var page = NativeClubAndTransfers.ReadStaffResponsibilitiesOnMainThread();
                if (page.IsPageOpen) return page;
                if (route != "none" || NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true }) return page;
                if (Tab() is { } tab)
                {
                    if (NativeUiTableHelper.ClickButton(tab)) route = "subtab";
                }
                else if (i == 0)
                {
                    ClosePanelsForPortalOnMainThread();
                    TryClickPrimaryTabOnMainThread(NativeClubAndTransfers.ClubHomePageGuid);
                }
                else if (i == 4) DismissTutorialIntroIfPresent();
                else if (i == 10 && OpenBookmarkOnMainThread(NativeClubAndTransfers.ResponsibilitiesPageGuid,
                             NativeClubAndTransfers.ClubHomePageGuid)) route = "bookmark";
                return page;
            }, ct);
            if (result.Duties.Count > 0)
                return NavigationOutcome.Reached(route, true, "Club responsibilities are readable.");
            if (i == 29 && result.IsPageOpen)
                return NavigationOutcome.Reached(route, false, result.Note ?? "Waiting for individual duty bindings.");
        }
        return NavigationOutcome.Failed("Club did not expose the responsibilities editor.",
            await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
    }

    private static async Task<NavigationOutcome> OpenSimplePageOutcomeAsync(
        string screen, string guid, CancellationToken ct, Func<bool>? readyCheck = null, Func<bool>? openCheck = null)
    {
        if (readyCheck is not null && await MainThreadDispatcher.RunAsync(readyCheck, ct))
            return NavigationOutcome.Reached("none", true, $"Already on {screen}.");

        var wasOnPortal = await MainThreadDispatcher.RunAsync(IsPortalControlsVisibleOnMainThread, ct);
        var (sent, route) = await MainThreadDispatcher.RunAsync(() =>
        {
            ClosePanelsForPortalOnMainThread();
            if (TryClickPrimaryTabOnMainThread(guid)) return (true, "primary-tab");
            if (TryOpenSubtabOnMainThread(guid, barOnly: true)) return (true, "subtab");
            return (TryOpenPageGuidOnMainThread(guid), "guid");
        }, ct);
        if (!sent)
            return NavigationOutcome.Failed($"Could not find navigation entry for {screen} ({guid}).",
                await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));

        if (readyCheck is null)
        {
            if (string.Equals(guid, PortalGuid, StringComparison.OrdinalIgnoreCase))
            {
                for (var i = 0; i < 8; i++)
                {
                    await Task.Delay(150, ct);
                    if (await MainThreadDispatcher.RunAsync(IsPortalControlsVisibleOnMainThread, ct))
                        return NavigationOutcome.Reached(route, true, $"Navigated to {screen}.");
                }
                return NavigationOutcome.Failed($"Triggered navigation to {screen}, but Portal controls did not appear.",
                    await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
            }

            if (wasOnPortal)
            {
                for (var i = 0; i < 8; i++)
                {
                    await Task.Delay(150, ct);
                    if (await MainThreadDispatcher.RunAsync(() => !IsPortalControlsVisibleOnMainThread(), ct))
                    {
                        await Task.Delay(300, ct);
                        return NavigationOutcome.Reached(route, true, $"Navigated to {screen}.");
                    }
                }
                return NavigationOutcome.Failed($"Triggered navigation to {screen}, but FM27 remained on Portal.",
                    await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
            }

            await Task.Delay(600, ct);
            return NavigationOutcome.Reached(route, true, $"Navigated to {screen}.");
        }

        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(300, ct);
            if (i == 3) await MainThreadDispatcher.RunAsync(DismissTutorialIntroIfPresent, ct);
            if (await MainThreadDispatcher.RunAsync(readyCheck, ct))
                return NavigationOutcome.Reached(route, true, $"Navigated to {screen}.");
        }

        // A page that is open but whose controls are not readable yet was reached: it is not a failure.
        if (openCheck is not null && await MainThreadDispatcher.RunAsync(openCheck, ct))
            return NavigationOutcome.Reached(route, false, $"Reached {screen}, but its controls are not readable yet.");

        return NavigationOutcome.Failed($"Requested navigation to {screen}, but target page did not become ready.",
            await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
    }

    private static async Task<NavigationOutcome> OpenFirstTeamSubpageAsync(
        string screen, string guid, Func<bool> readyCheck, CancellationToken ct)
    {
        return await OpenSecondaryPageAsync(screen, NativeClubAndTransfers.SquadPageGuid, "一线队", "First Team", guid, readyCheck, ct);
    }

    private static bool IsOppositionReportOpen() => NativeUiTableHelper.AllElements().Any(el =>
        el.name == "navigation-tab-title-text" && NativeUiTableHelper.IsShown(el) && el.TryCast<TextElement>() is { } text &&
        NativeUiTableHelper.ReadPlainText(text) is "阵形分析" or "阵型分析" or "Formation Analysis" or "进球分析" or "Goal Analysis");

    internal static async Task<NavigationOutcome> OpenSecondaryPageAsync(string screen, string parentGuid,
        string localizedMenu, string englishMenu, string? guid, Func<bool> readyCheck, CancellationToken ct,
        string[]? entryLabels = null)
    {
        if (await MainThreadDispatcher.RunAsync(readyCheck, ct))
            return NavigationOutcome.Reached("none", true, $"Already on {screen}.");
        await MainThreadDispatcher.RunAsync(() =>
        {
            if (FindSecondaryMenu(localizedMenu, englishMenu) is not null) return;
            ClosePanelsForPortalOnMainThread();
            TryClickPrimaryTabOnMainThread(parentGuid);
        }, ct);
        IntPtr opened = IntPtr.Zero;
        var sent = false;
        for (var attempt = 0; attempt < 24; attempt++)
        {
            await Task.Delay(250, ct);
            var ready = await MainThreadDispatcher.RunAsync(() =>
            {
                if (readyCheck()) return true;
                if (!sent) sent = TrySelectSecondaryPage(localizedMenu, englishMenu, guid, ref opened, entryLabels);
                return false;
            }, ct);
            if (ready) return NavigationOutcome.Reached("subtab", true, $"{screen} controls are ready.");
        }
        if (!sent && screen == "registration" && guid is not null)
            return await OpenSubpageOutcomeAsync(screen, NativeClubAndTransfers.SquadPageGuid, guid, ct, readyCheck);
        return NavigationOutcome.Failed(sent ? $"{screen} controls did not finish loading." :
            $"The {englishMenu} menu did not expose {screen}.");
    }

    private static SIDropdown? FindSecondaryMenu(string localized, string english)
    {
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.name != "SecondaryTabDropdownButton" ||
                element.TryCast<SIDropdown>() is not { enabledInHierarchy: true } menu ||
                !NativeUiTableHelper.IsShown(menu)) continue;
            var label = NativeGameFlow.ReadButtonText(menu).Trim();
            if (label == localized || label.Equals(english, StringComparison.OrdinalIgnoreCase)) return menu;
        }
        return null;
    }

    private static bool TrySelectSecondaryPage(string localized, string english, string? guid, ref IntPtr opened, string[]? entryLabels = null)
    {
        var menu = FindSecondaryMenu(localized, english);
        if (menu is null) return false;
        if (menu.m_choices is { } choices)
            for (var i = 0; i < choices.Count; i++)
                if (((guid is not null && PageGuid(choices[i]) == guid) ||
                     (entryLabels is not null && entryLabels.Contains(GameActionExecutor.ExtractChoiceText(choices[i]).Trim(), StringComparer.OrdinalIgnoreCase))) &&
                    menu.SelectionEvents is { Count: > 0 } events &&
                    BindingAccess.UiEvents is { } queue)
                {
                    menu.OnSelectionChangedInternal(i);
                    queue.QueueEvents(events);
                    menu.CloseSelfAndAllChildren();
                    return true;
                }
        if (opened != menu.Pointer)
        {
            menu.LazyBindChoices();
            menu.ShowDropdown();
            opened = menu.Pointer;
        }
        return false;
    }

    internal static async Task<NavigationOutcome> OpenSubpageOutcomeAsync(
        string screen, string parentGuid, string childGuid, CancellationToken ct, Func<bool> readyCheck)
    {
        if (await MainThreadDispatcher.RunAsync(readyCheck, ct))
            return NavigationOutcome.Reached("none", true, $"Already on {screen}.");

        // Try direct subtab bar first (in case parent is already open), then parent -> subtab.
        var direct = await MainThreadDispatcher.RunAsync(() => TryOpenSubtabOnMainThread(childGuid, barOnly: false), ct);
        if (direct)
        {
            for (var i = 0; i < 12; i++)
            {
                await Task.Delay(300, ct);
                if (await MainThreadDispatcher.RunAsync(readyCheck, ct))
                    return NavigationOutcome.Reached("subtab", true, $"Navigated to {screen}.");
            }
        }

        await MainThreadDispatcher.RunAsync(() => TryOpenPageGuidOnMainThread(parentGuid), ct);
        await Task.Delay(800, ct);
        await MainThreadDispatcher.RunAsync(DismissTutorialIntroIfPresent, ct);

        var opened = false;
        for (var attempt = 0; attempt < 8 && !opened; attempt++)
        {
            opened = await MainThreadDispatcher.RunAsync(() => TryOpenSubtabOnMainThread(childGuid, barOnly: false), ct);
            if (!opened) await Task.Delay(350, ct);
        }
        if (!opened)
            return NavigationOutcome.Failed($"Opened parent page, but subtab for {screen} ({childGuid}) was not found.",
                await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));

        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(300, ct);
            if (await MainThreadDispatcher.RunAsync(readyCheck, ct))
                return NavigationOutcome.Reached("subtab", true, $"Navigated to {screen}.");
        }
        return NavigationOutcome.Failed($"Clicked subtab for {screen}, but its controls did not finish loading.",
            await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
    }

    internal static async Task<NavigationResultSnapshot> OpenSetPiecesAsync(
        string screen, string? kind, bool openTakers, CancellationToken ct)
    {
        var kindCode = ParseSetPieceKindCode(kind);
        var isThrow = kindCode == 2;

        // New clubs see the native creator here before the routine selector exists.
        static (bool Routines, bool Creator) ReadPage() =>
            (FindSetPieceKindDropdown() is not null, GameActionExecutor.IsSetPieceCreatorVisible());

        var page = await MainThreadDispatcher.RunAsync(ReadPage, ct);
        for (var attempt = 0; !page.Routines && !page.Creator && attempt < 2; attempt++)
        {
            var sent = await MainThreadDispatcher.RunAsync(() => TryOpenPageGuidOnMainThread(NativeV101Readers.SetPiecesPageGuid), ct);
            if (!sent) return Fail(screen, kind, "Could not open Set Pieces page.");
            for (var poll = 0; poll < 20; poll++)
            {
                await Task.Delay(300, ct);
                page = await MainThreadDispatcher.RunAsync(ReadPage, ct);
                if (page.Routines || page.Creator) break;
                if (poll == 3) await MainThreadDispatcher.RunAsync(DismissTutorialIntroIfPresent, ct);
            }
        }
        if (page.Creator)
        {
            const string hint = "The Set Pieces setup wizard is open. Use propose_setup_wizard with target=set_pieces.";
            return !openTakers && kindCode is null ? Ok(screen, kind, hint) : Fail(screen, kind, hint);
        }
        if (!page.Routines) return Fail(screen, kind, "Set Pieces page did not expose its routine selector.");

        // FM27 uses nested rows. A changed top-level index alone can still point to a corner.
        var previous = await MainThreadDispatcher.RunAsync(() => ActiveSetPieceCode(), ct);
        if (kindCode is { } code && previous != code)
        {
            var selected = await MainThreadDispatcher.RunAsync(() => SelectSetPieceKindOnMainThread(code), ct);
            if (!selected) return Fail(screen, kind, $"Could not select set-piece kind '{kind}'.");
            await Task.Delay(700, ct);
            if (await MainThreadDispatcher.RunAsync(() => ActiveSetPieceCode(), ct) != code)
                return Fail(screen, kind, $"FM27 did not confirm set-piece kind '{kind}'. No routine was changed.");
        }

        if (!openTakers)
            return Ok(screen, kind, $"Navigated to Set Pieces{(string.IsNullOrWhiteSpace(kind) ? string.Empty : $" ({kind})")}.");

        var btnName = isThrow ? "taker-picker-button" : "taker-button";
        var existingTables = await MainThreadDispatcher.RunAsync(() =>
            NativeUiTableHelper.FindStreamedTablesByEvent("SetPieceTakerMove").Select(t => t.Pointer).ToHashSet(), ct);

        // Avoid closing/reopening the active list during a proposal.
        if ((kindCode is null || kindCode == previous) && existingTables.Count == 2)
            return Ok(screen, kind, "Set Piece Takers lists are already open.");

        var pressed = false;
        for (var i = 0; i < 10 && !pressed; i++)
        {
            pressed = await MainThreadDispatcher.RunAsync(() => PressTakerButtonOnMainThread(btnName), ct);
            if (!pressed) await Task.Delay(300, ct);
        }
        if (!pressed)
            return Fail(screen, kind, $"Could not find taker button '{btnName}' on Set Pieces page.");

        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(300, ct);
            var ready = await MainThreadDispatcher.RunAsync(() =>
            {
                var now = NativeUiTableHelper.FindStreamedTablesByEvent("SetPieceTakerMove");
                return now.Count == 2 && (existingTables.Count != 2 || now.Any(t => !existingTables.Contains(t.Pointer)));
            }, ct);
            if (ready)
            {
                await Task.Delay(350, ct);
                return Ok(screen, kind, $"Opened Set Piece Takers{(string.IsNullOrWhiteSpace(kind) ? string.Empty : $" ({kind})")}.");
            }
        }
        return Fail(screen, kind, "Clicked taker button, but the left/right taker tables did not appear.");
    }

    internal static async Task<NavigationResultSnapshot> OpenPlayerTrainingAsync(string? playerQuery, CancellationToken ct, string? part = null)
    {
        if (string.IsNullOrWhiteSpace(playerQuery))
            return Fail("player_training", playerQuery, "A squad player name or ID is required.");

        var query = playerQuery.Trim();
        var wantedId = int.TryParse(query, out var parsedId) && parsedId > 0 ? parsedId : (int?)null;

        // A still-mounted #ActionsBar / subtab dropdown belongs to the previously opened player — or, on the Squad
        // screen, to the squad list itself — so remember them and only accept NEW elements as the target's page.
        var previousBarPtr = await MainThreadDispatcher.RunAsync(ReadActionsBarPointerOnMainThread, ct);
        var previousSubtabPtrs = await MainThreadDispatcher.RunAsync(() =>
            ReadSubtabDropdownPointersWithGuidOnMainThread(NativeV101Readers.IndividualTrainingPageGuid), ct);

        var binding = "pending";
        // Already on the requested player's training page: a visible training dropdown is bound to that player.
        if (previousBarPtr.HasValue && wantedId is { } alreadyId)
        {
            var visibleId = await MainThreadDispatcher.RunAsync(() => ReadVisibleTrainingPlayerIdOnMainThread(part, out binding), ct);
            if (visibleId == alreadyId)
                return Ok("player_training", query, $"Already on #{alreadyId}'s Development > Training page ({binding}).");
        }

        var openedPlayer = await MainThreadDispatcher.RunAsync(() => TryOpenSquadPlayerOnMainThread(query), ct);
        if (!openedPlayer.Found && openedPlayer.NewlyBound)
        {
            // Name / UniqueId were bound by this very probe: give FM27 one more tick before calling the player missing.
            await Task.Delay(250, ct);
            openedPlayer = await MainThreadDispatcher.RunAsync(() => TryOpenSquadPlayerOnMainThread(query), ct);
        }
        if (!openedPlayer.Found)
            return Fail("player_training", query, openedPlayer.Error ?? $"Squad player '{query}' not found.");

        // Wait for Player A's #ActionsBar to detach when switching between player cards (FM27 reuses the player
        // card's subtab dropdown and #ActionsBar pointers across players, so we only exclude pre-existing subtab
        // dropdowns when leaving a non-player screen like Squad).
        if (previousBarPtr.HasValue)
        {
            for (var wait = 0; wait < 12; wait++)
            {
                await Task.Delay(200, ct);
                var (barNow, playerNow) = await MainThreadDispatcher.RunAsync(() =>
                    (ReadActionsBarPointerOnMainThread(), ReadVisibleTrainingPlayerIdOnMainThread(part, out binding)), ct);
                if (barNow.HasValue && playerNow == openedPlayer.PlayerId)
                    return Ok("player_training", openedPlayer.PlayerName, $"Navigated to {openedPlayer.PlayerName}'s Development > Training page (#{playerNow}, {binding}).");
                if (!barNow.HasValue || barNow.Value != previousBarPtr.Value) break;
            }
        }

        var subtabExclusions = previousBarPtr.HasValue ? null : previousSubtabPtrs;

        // Wait for the player card to mount a subtab dropdown that contains IndividualTraining.
        var openedTrainingTab = false;
        var developmentMenu = IntPtr.Zero;
        for (var tick = 0; tick < 20 && !openedTrainingTab; tick++)
        {
            await Task.Delay(300, ct);
            openedTrainingTab = await MainThreadDispatcher.RunAsync(() =>
                TrySelectSecondaryPage("成长", "Development", NativeV101Readers.IndividualTrainingPageGuid, ref developmentMenu) ||
                TryOpenSubtabOnMainThread(NativeV101Readers.IndividualTrainingPageGuid, barOnly: true,
                    excludePointers: subtabExclusions), ct);

            // The click can be swallowed while the previous screen is still unmounting, so re-send it once.
            if (!openedTrainingTab && tick == 6)
                await MainThreadDispatcher.RunAsync(() => TryOpenSquadPlayerOnMainThread(query), ct);
        }
        if (!openedTrainingTab)
            return Fail("player_training", openedPlayer.PlayerName, $"Opened {openedPlayer.PlayerName}, but could not open Development > Training subtab.");

        // The same mounted card can still carry the previous player's training menu. Re-open the
        // verified player once while navigating, never after a training event has been submitted.
        int? visiblePlayerId = null;
        var reopened = false;
        for (var tick = 0; tick < 20; tick++)
        {
            await Task.Delay(300, ct);
            visiblePlayerId = await MainThreadDispatcher.RunAsync(() => ReadVisibleTrainingPlayerIdOnMainThread(part, out binding), ct);
            if (visiblePlayerId > 0 && visiblePlayerId == openedPlayer.PlayerId)
                return Ok("player_training", openedPlayer.PlayerName,
                    $"Navigated to {openedPlayer.PlayerName}'s Development > Training page (#{visiblePlayerId}, {binding}).");

            if (!reopened && tick is >= 3 and <= 12 && openedPlayer.PlayerId > 0)
            {
                var target = openedPlayer.PlayerId.ToString();
                var retry = await MainThreadDispatcher.RunAsync(() => TryOpenSquadPlayerOnMainThread(target), ct);
                if (!retry.Found) return Fail("player_training", target, retry.Error ?? "Training target unavailable.");
                reopened = true;
                developmentMenu = IntPtr.Zero;
                continue;
            }

            if (tick is 4 or 8 or 12 or 16)
                await MainThreadDispatcher.RunAsync(() =>
                    TrySelectSecondaryPage("成长", "Development", NativeV101Readers.IndividualTrainingPageGuid, ref developmentMenu) ||
                    TryOpenSubtabOnMainThread(NativeV101Readers.IndividualTrainingPageGuid, barOnly: true,
                        excludePointers: subtabExclusions) ||
                    TryClickSubtabBarForGuid(NativeV101Readers.IndividualTrainingPageGuid,
                        excludePointers: subtabExclusions), ct);
        }
        return Fail("player_training", openedPlayer.PlayerName,
            $"Training target #{openedPlayer.PlayerId} did not bind (visible ID {visiblePlayerId?.ToString() ?? "unknown"}, {binding}).");
    }

    /// <summary>Pointers of every shown non-NavTabDropdown dropdown that currently offers <paramref name="guid"/>.</summary>
    private static HashSet<IntPtr> ReadSubtabDropdownPointersWithGuidOnMainThread(string guid)
    {
        var pointers = new HashSet<IntPtr>();
        try
        {
            foreach (var e in NativeUiTableHelper.AllElements())
            {
                var dd = e.TryCast<SIDropdown>();
                if (dd is null || dd.name == "NavTabDropdown" || !NativeUiTableHelper.IsShown(dd)) continue;
                var choices = dd.m_choices;
                if (choices is null) continue;
                for (var i = 0; i < choices.Count; i++)
                {
                    if (!string.Equals(PageGuid(choices[i]), guid, StringComparison.OrdinalIgnoreCase)) continue;
                    pointers.Add(dd.Pointer);
                    break;
                }
            }
        }
        catch { }
        return pointers;
    }

    /// <summary>Player ID bound to a currently shown <c>EventFmxPlayerTraining*</c> dropdown, or null when none is visible.</summary>
    private static int? ReadVisibleTrainingPlayerIdOnMainThread(string? part, out string detail)
    {
        detail = "no visible training menu";
        try
        {
            foreach (var e in NativeUiTableHelper.AllElements())
            {
                var dd = e.TryCast<SIDropdown>();
                if (dd is null || !NativeUiTableHelper.IsShown(dd)) continue;
                SI.Bindable.EventList? events;
                try { events = dd.SelectionEvents; } catch { continue; }
                if (events is null || events.Count == 0) continue;

                if (!GameActionExecutor.IsTrainingMenu(events, part)) continue;
                if (GameActionExecutor.ReadTrainingPlayerId(dd, events, out detail) is { } playerId && playerId > 0) return playerId;
            }
        }
        catch (Exception ex) { detail = $"training menu read failed ({ex.GetType().Name})"; }
        return null;
    }

    /// <summary>Pointer of the currently mounted #ActionsBar element, or null when no such bar is shown.</summary>
    private static IntPtr? ReadActionsBarPointerOnMainThread()
    {
        try
        {
            foreach (var element in NativeUiTableHelper.AllElements())
            {
                if (element is null || element.name != "ActionsBar" || !NativeUiTableHelper.IsShown(element)) continue;
                return element.Pointer;
            }
        }
        catch { }
        return null;
    }

    // ------------------------------------------------------------------ Main-thread primitives

    internal static bool TryOpenPageGuidOnMainThread(string pageGuid)
    {
        if (TryClickPrimaryTabOnMainThread(pageGuid)) return true;

        var events = BindingAccess.Events;
        var queue = BindingAccess.UiEvents;
        if (events is null && queue is null) return false;

        // First try TrainingScreen PanelID shortcut for Training Overview when applicable.
        if (string.Equals(pageGuid, NativeV101Readers.TrainingPageGuid, StringComparison.OrdinalIgnoreCase) &&
            events is not null &&
            Resources.FindObjectsOfTypeAll<PanelID>().FirstOrDefault(p => p.name == "TrainingScreen") is { } training)
        {
            try
            {
                events.SendEvent(new OpenSubtabEvent { MainTabPanelID = training, SubtabPanelID = training }.TryCast<SI.Core.EventBase>());
                return true;
            }
            catch { }
        }

        // Look through NavTabDropdown menus (matches fm-cli Pages.Open logic: choose row if no submenu, else click bar or bookmark).
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            var menu = e.TryCast<SIDropdown>();
            if (menu is null || menu.name != "NavTabDropdown" || menu.m_choices is not { Count: > 0 } choices) continue;
            string? tabGuid = null;
            for (var i = 0; i < choices.Count; i++)
            {
                var candidate = PageGuid(choices[i]);
                if (candidate is null) continue;
                tabGuid ??= candidate;
                if (!candidate.Equals(pageGuid, StringComparison.OrdinalIgnoreCase)) continue;

                var hasSubmenu = ChoiceChildrenCount(choices[i]) > 0;
                if (!hasSubmenu && queue is not null)
                {
                    try
                    {
                        menu.OnSelectionChangedInternal(i);
                        if (menu.SelectionEvents is { Count: > 0 } selEvents)
                        {
                            queue.QueueEvents(selEvents);
                            return true;
                        }
                    }
                    catch { }
                }

                if (hasSubmenu && TryClickSubtabBarForGuid(pageGuid)) return true;

                if (events is not null)
                {
                    try
                    {
                        events.SendEvent(new OpenBookmarkEvent
                        {
                            BookmarkPanelID = new AssetReferenceT<PanelID>(pageGuid),
                            MainTabPanelID = new AssetReferenceT<PanelID>(tabGuid)
                        }.TryCast<SI.Core.EventBase>());
                        return true;
                    }
                    catch { }
                }
            }
        }

        // Fallback: try subtab bars on screen.
        return TryOpenSubtabOnMainThread(pageGuid, barOnly: false);
    }

    internal static bool TryOpenSubtabOnMainThread(string guid, bool barOnly, HashSet<IntPtr>? excludePointers = null)
    {
        var queue = BindingAccess.UiEvents;
        if (queue is null) return false;

        var dropdowns = new List<SIDropdown>();
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            var dd = e.TryCast<SIDropdown>();
            if (dd is not null && NativeUiTableHelper.IsShown(dd)) dropdowns.Add(dd);
        }

        var ordered = dropdowns.Where(d => d.name != "NavTabDropdown")
            .Concat(barOnly ? Enumerable.Empty<SIDropdown>() : dropdowns.Where(d => d.name == "NavTabDropdown"));

        foreach (var dd in ordered)
        {
            if (excludePointers is not null && excludePointers.Contains(dd.Pointer)) continue;
            try
            {
                var choices = dd.m_choices;
                if (choices is null) continue;
                for (var i = 0; i < choices.Count; i++)
                {
                    var candidate = PageGuid(choices[i]);
                    if (!string.Equals(candidate, guid, StringComparison.OrdinalIgnoreCase)) continue;
                    dd.OnSelectionChangedInternal(i);
                    if (dd.SelectionEvents is { Count: > 0 } evs)
                    {
                        queue.QueueEvents(evs);
                        return true;
                    }
                }
            }
            catch { }
        }
        return false;
    }

    private static bool TryClickSubtabBarForGuid(string guid, HashSet<IntPtr>? excludePointers = null)
    {
        var queue = BindingAccess.UiEvents;
        if (queue is null) return false;
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            var dd = e.TryCast<SIDropdown>();
            if (dd is null || dd.name == "NavTabDropdown" || !NativeUiTableHelper.IsShown(dd)) continue;
            if (excludePointers is not null && excludePointers.Contains(dd.Pointer)) continue;
            try
            {
                var choices = dd.m_choices;
                if (choices is null || choices.Count == 0) continue;
                if (!string.Equals(PageGuid(choices[0]), guid, StringComparison.OrdinalIgnoreCase)) continue;
                if (dd.LeftClickEvents is { Count: > 0 } evs)
                {
                    queue.QueueEvents(evs);
                    return true;
                }
            }
            catch { }
        }
        return false;
    }

    private static void DismissTutorialIntroIfPresent()
    {
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            try
            {
                if (!NativeUiTableHelper.IsShown(e)) continue;
                if (!string.Equals(e.name, "EndTutorialButton", StringComparison.Ordinal)) continue;
                if (e.TryCast<SIButton>() is { } btn)
                {
                    NativeUiTableHelper.ClickButton(btn);
                    return;
                }
            }
            catch { }
        }
    }

    internal static int? ParseSetPieceKindCode(string? kind) => (kind ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "corner" or "corners" => 0,
        "freekick" or "free_kick" or "shooting" => 1,
        "throw" or "throwin" or "throw_in" => 2,
        "wide" or "wide_freekick" => 3,
        "deep" or "deep_freekick" => 4,
        _ => null
    };

    private static SIDropdown? FindSetPieceKindDropdown()
    {
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            var dd = e.TryCast<SIDropdown>();
            if (dd is null || !NativeUiTableHelper.IsShown(dd)) continue;
            try
            {
                if (dd.SelectionValueBinding?.Path?.EndsWith("SetPieceTypeDropdownListSelectedValue", StringComparison.OrdinalIgnoreCase) == true)
                    return dd;
            }
            catch { }
        }
        return null;
    }

    private static int? ActiveSetPieceCode()
    {
        var dropdown = FindSetPieceKindDropdown();
        if (dropdown is null) return null;
        var key = dropdown.m_selectionValueBindingKey;
        var path = BindingAccess.Bindings?.GetPathDebug(ref key)?.TrimStart('.');
        var selected = string.IsNullOrWhiteSpace(path) ? dropdown.SelectedValue : BindingAccess.TryGetValue(path);
        return ChoicePropertyValue(selected);
    }

    internal static string? ActiveSetPieceKind() => ActiveSetPieceCode() switch
    {
        0 => "corner", 1 => "freekick", 2 => "throw", 3 => "wide", 4 => "deep",
        _ => null
    };

    private static bool SelectSetPieceKindOnMainThread(int kindCode)
    {
        var dd = FindSetPieceKindDropdown();
        if (dd?.m_choices is not { Count: > 0 } choices) return false;
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            var row = choice?.Get()?.TryCast<DynamicReference>();
            var children = row is null ? null : BindingAccess.TryGetValueList(BindingAccess.TryGetDynamicProperty(row, "ChildList"));
            if (children is { Count: > 0 })
            {
                choice = null;
                for (var j = 0; j < children.Count; j++)
                    if (ChoicePropertyValue(children[j]) == kindCode)
                    {
                        choice = children[j];
                        break;
                    }
            }
            if (choice is null || ChoicePropertyValue(choice) != kindCode) continue;
            // The native selection binds to the leaf's RowData. Passing the wrapper
            // can update the local index but FM restores the previous kind next frame.
            var selected = choice.Get()?.TryCast<DynamicReference>() is { } leaf
                ? BindingAccess.TryGetDynamicProperty(leaf, "RowData") ?? choice
                : choice;
            dd.TrySelectChoiceByValue(selected);
            dd.UpdateDropdownSelectionBinding(selected);
            if (dd.SelectionEvents is { Count: > 0 } evs) BindingAccess.UiEvents?.QueueEvents(evs);
            return true;
        }
        return false;
    }

    private static bool PressTakerButtonOnMainThread(string buttonName)
    {
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(e) || !string.Equals(e.name, buttonName, StringComparison.Ordinal)) continue;
            var btn = e.TryCast<SIButton>();
            if (btn is null || !btn.enabledInHierarchy) continue;
            if (string.IsNullOrWhiteSpace(NativeUiTableHelper.ReadLabel(btn))) continue;
            try
            {
                if (btn.Events is { Count: > 0 } evs && BindingAccess.UiEvents is { } queue)
                {
                    queue.QueueEvents(evs);
                    return true;
                }
                btn.SimulateButtonClick(true);
                return true;
            }
            catch { }
        }
        return false;
    }

    private static (bool Found, string? PlayerName, int PlayerId, string? Error, bool NewlyBound) TryOpenSquadPlayerOnMainThread(string query)
    {
        var events = BindingAccess.Events;
        if (events is null) return (false, null, 0, "EventSubsystem unavailable.", false);

        var listVal = BindingAccess.TryGetValue("Human.Team.Players");
        if (listVal is null)
        {
            BindingAccess.TryBindPath("Human.Team.Players");
            listVal = BindingAccess.TryGetValue("Human.Team.Players");
        }
        var entries = BindingAccess.TryGetValueList(listVal);
        if (entries is null || entries.Count == 0)
            return (false, null, 0, "Squad list Human.Team.Players is not loaded.", false);

        // Squad order changes between days. Never reuse the old occupant's cached UniqueId at a list index.
        var tempRoot = $"fm27ai.g{GameStateReader.PullGen}.navplayer";
        var isId = int.TryParse(query, out var wantedId) && wantedId > 0;
        var newlyBound = false;

        var matches = new List<(TypedValue Entry, string Name, int Id)>();
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry is null || entry.IsNull) continue;
            if (entry.Get()?.TryCast<PersonReference>() is not { } person ||
                !NativeUiTableHelper.TryBindAndReadTempProps(entry, $"{tempRoot}.{person.CombinedIndexAndType}",
                    ["Name", "UniqueId"], out var fields, ref newlyBound)) continue;
            var name = fields.GetValueOrDefault("Name", string.Empty);
            var id = int.TryParse(fields.GetValueOrDefault("UniqueId"), out var pid) ? pid : 0;
            if (id <= 0) continue;
            if (isId)
            {
                if (id == wantedId) matches.Add((entry, name, id));
            }
            else if (PlayerNameMatching.MatchesExact(name, query))
            {
                matches.Clear();
                matches.Add((entry, name, id));
                break;
            }
            else if (PlayerNameMatching.MatchesContains(name, query))
            {
                matches.Add((entry, name, id));
            }
        }

        if (matches.Count == 0)
            return (false, null, 0, $"No squad player matches '{query}'.", newlyBound);
        if (matches.Count > 1)
            return (false, null, 0, $"'{query}' matches multiple players: {string.Join(", ", matches.Select(m => $"{m.Name} (#{m.Id})"))}.", newlyBound);

        var chosen = matches[0];
        try
        {
            var click = new EmbeddedDataClickedEvent
            {
                Record = EmbeddedDataClickedEvent.PackValueInRecordForEvent(chosen.Entry)
            };
            events.SendEvent(click.TryCast<SI.Core.EventBase>());
            return (true, chosen.Name, chosen.Id, null, newlyBound);
        }
        catch (Exception ex)
        {
            return (false, chosen.Name, chosen.Id, $"Failed to open player card: {ex.Message}", newlyBound);
        }
    }

    internal static string? PageGuid(TypedValue? choice)
    {
        var entry = choice?.Get()?.TryCast<DynamicReference>();
        if (entry is null) return null;
        var row = BindingAccess.TryGetDynamicProperty(entry, "RowData")?.Get()?.TryCast<DynamicReference>();
        if (row is null) return null;
        var page = BindingAccess.TryGetDynamicProperty(row, "PropertyValue")?.Get()?.TryCast<DynamicReference>();
        if (page is null) return null;
        var guid = BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(page, "Value"));
        return Guid.TryParseExact(guid, "N", out _) ? guid : null;
    }

    private static int ChoiceChildrenCount(TypedValue? choice)
    {
        var entry = choice?.Get()?.TryCast<DynamicReference>();
        if (entry is null) return 0;
        var children = BindingAccess.TryGetDynamicProperty(entry, "ChildList")?.Get()
            ?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
        return children?.Count ?? 0;
    }

    private static int? ChoicePropertyValue(TypedValue? choice)
    {
        var record = choice?.Get()?.TryCast<DynamicReference>();
        if (record is null) return null;
        var data = BindingAccess.TryGetDynamicProperty(record, "RowData")?.Get()?.TryCast<DynamicReference>() ?? record;
        var val = BindingAccess.TryGetDynamicProperty(data, "PropertyValue");
        return int.TryParse(BindingAccess.FormatTypedValue(val), out var number) ? number : null;
    }

    private static async Task<NavigationOutcome> OpenTransfersOutcomeAsync(CancellationToken ct)
    {
        var page = await OpenSimplePageOutcomeAsync("transfers", NativeClubAndTransfers.TransferActivityPageGuid, ct,
            NativeClubAndTransfers.IsTransferActivityPageReadyOnMainThread,
            NativeClubAndTransfers.IsTransferActivityPageOpenOnMainThread);
        if (page.Navigated && page.PageReady) return page;

        var clicked = await MainThreadDispatcher.RunAsync(NativeClubAndTransfers.TryClickTransferActivityBookmarkOnMainThread, ct);
        if (!clicked)
        {
            // FM27 can show the Transfer Activity page without any of the controls we probe for; leaving the Portal still counts as reached.
            if (!await MainThreadDispatcher.RunAsync(IsPortalControlsVisibleOnMainThread, ct))
                return NavigationOutcome.Reached(page.Navigated ? page.Route : "guid", false,
                    "Left the Portal for transfers, but its controls are not readable yet.");
            return page;
        }

        // The bookmark click is only a trigger: the page itself has to be verified afterwards.
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(250, ct);
            var state = await MainThreadDispatcher.RunAsync(() => (
                Open: NativeClubAndTransfers.IsTransferActivityPageOpenOnMainThread(),
                Ready: NativeClubAndTransfers.IsTransferActivityPageReadyOnMainThread()), ct);
            if (state.Ready)
                return NavigationOutcome.Reached("bookmark", true, "Opened Transfer Activity from the bookmark bar.");
            if (state.Open)
                return NavigationOutcome.Reached("bookmark", false,
                    "Transfer Activity page is open; its controls are not readable yet.");
        }
        if (!await MainThreadDispatcher.RunAsync(IsPortalControlsVisibleOnMainThread, ct))
            return NavigationOutcome.Reached("bookmark", false, "Left the Portal for transfers, but its controls are not readable yet.");
        return NavigationOutcome.Failed("Clicked the Transfer Activity bookmark, but the page did not open.",
            await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct));
    }

    private static async Task<NavigationOutcome> ToOutcomeAsync(NavigationResultSnapshot result, string route, CancellationToken ct)
    {
        if (result.Navigated) return NavigationOutcome.Reached(route, true, result.Message);
        var entries = await MainThreadDispatcher.RunAsync(DescribeVisibleNavigationEntriesOnMainThread, ct);
        return NavigationOutcome.Failed(result.Message, entries);
    }

    /// <summary>Navigation entries (primary tabs, subtabs and bookmarks) currently visible in the UI probe.</summary>
    private static List<string> DescribeVisibleNavigationEntriesOnMainThread()
    {
        var entries = new List<string>();
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.name == "BookmarkButton")
                {
                    var bookmark = NativeGameFlow.ReadButtonText(el).Trim();
                    if (bookmark.Length > 0) entries.Add(bookmark);
                    continue;
                }
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var events = NativeGameFlow.DescribeButtonEvents(btn);
                if (!events.Contains("OpenPrimaryTab", StringComparison.OrdinalIgnoreCase) &&
                    !events.Contains("OpenSubtab", StringComparison.OrdinalIgnoreCase))
                    continue;
                var label = NativeGameFlow.ReadButtonText(btn).Trim();
                if (label.Length > 0) entries.Add(label);
            }
        }
        catch { }
        return entries.Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
    }

    private static string DescribeOutcome(NavigationOutcome outcome)
    {
        if (outcome.Navigated)
            return $"{outcome.Message} (route={outcome.Route}, pageReady={(outcome.PageReady ? "true" : "false")})";
        return outcome.AvailableEntries.Count > 0
            ? $"{outcome.Message} Visible navigation entries: {string.Join(", ", outcome.AvailableEntries)}"
            : outcome.Message;
    }

    private static NavigationResultSnapshot Ok(string screen, string? target, string message) =>
        new() { Navigated = true, Screen = screen, Target = target, Message = message };

    private static NavigationResultSnapshot Fail(string screen, string? target, string message) =>
        new() { Navigated = false, Screen = screen, Target = target, Message = message };
}
