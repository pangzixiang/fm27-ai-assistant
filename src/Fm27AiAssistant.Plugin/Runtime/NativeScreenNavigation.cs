using FM.UI;
using Fm27AiAssistant.Core.Agent;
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
    private const string PortalGuid = "b557c0aee6f6fcb4eb20a1212a26b388";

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
            _ => null
        };
        if (pageGuid is null) return false;
        return TryOpenPageGuidOnMainThread(pageGuid);
    }

    public static async Task<NavigationResultSnapshot> NavigateAsync(string screen, string? target, CancellationToken ct)
    {
        var normalized = (screen ?? string.Empty).Trim().ToLowerInvariant();
        var header = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, ct);
        if (!header.Save.IsLoaded)
            return Fail(normalized, target, "Load a save in FM27 before navigating.");
        if (header.Match.IsDuringMatch)
            return Fail(normalized, target, "Cannot switch main screens during an active match.");

        await MainThreadDispatcher.RunAsync(DismissTutorialIntroIfPresent, ct);

        switch (normalized)
        {
            case "squad":
                return await OpenSimplePageAsync(normalized, target, NativeClubAndTransfers.SquadPageGuid, ct);
            case "tactics":
                return await OpenSimplePageAsync(normalized, target, TacticsGuid, ct);
            case "recruitment":
                return await OpenRecruitmentDatabaseAsync(target, ct);
            case "staff":
                return await OpenSimplePageAsync(normalized, target, StaffGuid, ct);
            case "portal":
            case "inbox":
                return await OpenPortalOrInboxAsync(normalized, target, openInbox: normalized == "inbox", ct);
            case "registration":
                return await OpenSubpageAsync(normalized, target, NativeClubAndTransfers.SquadPageGuid, NativeClubAndTransfers.RegistrationPageGuid, ct,
                    NativeClubAndTransfers.IsRegistrationPageOpenOnMainThread);
            case "shirt_numbers":
                return await OpenSubpageAsync(normalized, target, NativeClubAndTransfers.SquadPageGuid, NativeClubAndTransfers.ShirtNumbersPageGuid, ct,
                    () => NativeClubAndTransfers.ReadShirtNumbersOnMainThread().IsPageOpen);
            case "transfers":
            {
                var page = await OpenSimplePageAsync(normalized, target, NativeClubAndTransfers.TransferActivityPageGuid, ct);
                if (page.Navigated) return page;
                var opened = await MainThreadDispatcher.RunAsync(NativeClubAndTransfers.TryClickTransferActivityBookmarkOnMainThread, ct);
                if (!opened) return page;
                await Task.Delay(650, ct);
                return Ok(normalized, target, "Opened Transfer Activity from the bookmark bar.");
            }
            case "responsibilities":
                return await OpenSimplePageAsync(normalized, target, NativeClubAndTransfers.ResponsibilitiesPageGuid, ct,
                    () => NativeClubAndTransfers.ReadStaffResponsibilitiesOnMainThread().IsPageOpen);
            case "board":
                return await OpenSubpageAsync(normalized, target, NativeClubAndTransfers.ClubHomePageGuid, NativeClubAndTransfers.BoardPageGuid, ct,
                    () => NativeClubAndTransfers.ReadBoardAndVisionOnMainThread().IsPageOpen);
            case "shortlists":
                return await OpenSimplePageAsync(normalized, target, NativeClubAndTransfers.ShortlistsPageGuid, ct);
            case "job_centre":
            case "job_security":
            {
                var view = normalized == "job_security" ? "security" : "vacancies";
                var ok = await NativeJobCentreController.NavigateToJobCentreAsync(view, ct);
                return ok
                    ? Ok(normalized, target, $"Opened {normalized}.")
                    : Fail(normalized, target, await MainThreadDispatcher.RunAsync(NativeJobCentreController.DescribeJobCentreNavigationFailureOnMainThread, ct));
            }
            case "training":
                return await OpenSimplePageAsync(normalized, target, NativeV101Readers.TrainingPageGuid, ct,
                    () => NativeV101Readers.ReadTrainingWeekStyles(out _).IsPageOpen);
            case "penalties":
                return await OpenSimplePageAsync(normalized, target, NativeV101Readers.PenaltiesPageGuid, ct,
                    () => NativeV101Readers.ReadPenalties(out _).IsOpen);
            case "opposition_instructions":
                return await OpenSimplePageAsync(normalized, target, NativeV101Readers.OppositionInstructionsPageGuid, ct,
                    () => NativeV101Readers.ReadOppositionInstructions(out _).IsPageOpen);
            case "captains":
                return await OpenSubpageAsync(normalized, target, NativeV101Readers.DynamicsPageGuid, NativeV101Readers.CaptainsPageGuid, ct,
                    () => NativeV101Readers.ReadCaptains(out _).IsPageOpen);
            case "coach_assignments":
                return await OpenSubpageAsync(normalized, target, NativeV101Readers.TrainingPageGuid, NativeV101Readers.CoachAssignmentsPageGuid, ct,
                    () => NativeV101Readers.ReadCoachAssignments(out _).IsPageOpen);
            case "mentoring":
                return await OpenSubpageAsync(normalized, target, NativeV101Readers.TrainingPageGuid, NativeV101Readers.MentoringPageGuid, ct,
                    () => NativeV101Readers.ReadMentoringGroups(out _).IsPageOpen);
            case "set_pieces":
                return await OpenSetPiecesAsync(normalized, target, openTakers: false, ct);
            case "set_piece_takers":
                return await OpenSetPiecesAsync(normalized, target, openTakers: true, ct);
            case "player_training":
                return await OpenPlayerTrainingAsync(target, ct);
            default:
                return Fail(normalized, target, $"Unsupported screen: {screen}");
        }
    }

    private static async Task<NavigationResultSnapshot> OpenPortalOrInboxAsync(
        string screen, string? target, bool openInbox, CancellationToken ct)
    {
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
                    TryClickPrimaryTabOnMainThread(PortalGuid);
                    TryOpenPageGuidOnMainThread(PortalGuid);
                }, ct);
            }
        }

        if (!portalReady)
            return Fail(screen, target, "FM27 did not display Portal controls (a blocking panel may still be active).");

        if (!openInbox)
            return Ok(screen, target, $"Navigated to {screen}.");

        var alreadyInbox = await MainThreadDispatcher.RunAsync(IsMessagesViewOpenOnMainThread, ct);
        if (!alreadyInbox)
        {
            var clickedInbox = await MainThreadDispatcher.RunAsync(TryClickInboxTabOnMainThread, ct);
            if (!clickedInbox)
                clickedInbox = await MainThreadDispatcher.RunAsync(() => TryOpenPortalBookmarkOnMainThread("消息", "Messages", "Inbox"), ct);

            for (var i = 0; i < 14; i++)
            {
                await Task.Delay(150, ct);
                if (await MainThreadDispatcher.RunAsync(IsMessagesViewOpenOnMainThread, ct))
                {
                    alreadyInbox = true;
                    break;
                }
                if (i == 4 && clickedInbox)
                    await MainThreadDispatcher.RunAsync(() => TryOpenPortalBookmarkOnMainThread("消息", "Messages", "Inbox"), ct);
            }
        }

        return alreadyInbox
            ? Ok(screen, target, $"Navigated to {screen}.")
            : Fail(screen, target, "Clicked Inbox ('消息'), but the full Messages panel did not become ready.");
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
            if (!NativeUiTableHelper.IsShown(el)) continue;
            if (el.name is "NewsItemButton" or "MarkAllReadButton" or "MessagesToolBlockMessageContent")
                return true;
            if (el.name == "SIButton" && el.TryCast<SIButton>() is { } btn)
            {
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                var label = NativeGameFlow.ReadButtonText(btn);
                if (ev.Contains("OpenSubtab", StringComparison.OrdinalIgnoreCase) &&
                    (label.Equals("消息", StringComparison.OrdinalIgnoreCase) ||
                     label.Equals("Inbox", StringComparison.OrdinalIgnoreCase) ||
                     label.Equals("Messages", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
        }
        return false;
    }

    internal static bool IsMessagesViewOpenOnMainThread()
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
            if (!NativeUiTableHelper.IsShown(el)) continue;
            if (el.name == "MessagesToolBlockMessageContent")
                return true;
        }
        return false;
    }

    private static bool TryClickInboxTabOnMainThread()
    {
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
            if (el.TryCast<SIButton>() is not { } btn) continue;
            var ev = NativeGameFlow.DescribeButtonEvents(btn);
            var label = NativeGameFlow.ReadButtonText(btn).Trim();
            if (el.name == "SIButton" &&
                ev.Contains("OpenSubtab", StringComparison.OrdinalIgnoreCase) &&
                (label.Equals("消息", StringComparison.OrdinalIgnoreCase) ||
                 label.Equals("Messages", StringComparison.OrdinalIgnoreCase) ||
                 label.Equals("Inbox", StringComparison.OrdinalIgnoreCase)))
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
            PortalGuid => new[] { "经理中心", "Portal", "Home" },
            _ when string.Equals(pageGuid, NativeClubAndTransfers.SquadPageGuid, StringComparison.OrdinalIgnoreCase) => new[] { "阵容", "Squad" },
            _ when string.Equals(pageGuid, TacticsGuid, StringComparison.OrdinalIgnoreCase) => new[] { "战术", "Tactics" },
            _ when string.Equals(pageGuid, RecruitmentGuid, StringComparison.OrdinalIgnoreCase) => new[] { "招募", "Recruitment" },
            _ when string.Equals(pageGuid, StaffGuid, StringComparison.OrdinalIgnoreCase) => new[] { "职员", "Staff" },
            _ when string.Equals(pageGuid, NativeV101Readers.TrainingPageGuid, StringComparison.OrdinalIgnoreCase) => new[] { "训练", "Training" },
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

    private static async Task<NavigationResultSnapshot> OpenRecruitmentDatabaseAsync(string? target, CancellationToken ct)
    {
        const string screen = "recruitment";
        if (await MainThreadDispatcher.RunAsync(NativeClubAndTransfers.IsRecruitmentDatabaseOpenOnMainThread, ct))
            return Ok(screen, target, "Already on the Player Database.");

        await MainThreadDispatcher.RunAsync(NativeIgeController.TryCloseIgePanelOnMainThread, ct);
        await Task.Delay(300, ct);
        if (!await MainThreadDispatcher.RunAsync(TryClickPlayerDatabaseOnMainThread, ct))
        {
            var overview = await OpenSimplePageAsync(screen, target, RecruitmentGuid, ct,
                () => NativeUiTableHelper.AllElements().Any(IsPlayerDatabaseTab));
            if (!overview.Navigated) return overview;
            if (!await MainThreadDispatcher.RunAsync(TryClickPlayerDatabaseOnMainThread, ct))
                return Fail(screen, target, "The Recruitment screen did not expose a Player Database tab.");
        }

        for (var attempt = 0; attempt < 24; attempt++)
        {
            await Task.Delay(250, ct);
            if (await MainThreadDispatcher.RunAsync(NativeClubAndTransfers.IsRecruitmentDatabaseOpenOnMainThread, ct))
                return Ok(screen, target, "Opened the Player Database.");
        }
        return Fail(screen, target, "FM27 did not display the Player Database.");
    }

    private static bool IsPlayerDatabaseTab(VisualElement element) =>
        NativeUiTableHelper.IsShown(element) && element.enabledInHierarchy &&
        element.TryCast<SIButton>() is { } button &&
        NativeGameFlow.ReadButtonText(button).Trim() is "球员数据库" or "Player Database" or "Players in Range" &&
        NativeGameFlow.DescribeButtonEvents(button).Contains("OpenSubtab", StringComparison.Ordinal);

    private static bool TryClickPlayerDatabaseOnMainThread() =>
        NativeUiTableHelper.AllElements().Where(IsPlayerDatabaseTab).Any(element =>
            NativeUiTableHelper.ClickButton(element.TryCast<SIButton>()));

    private static async Task<NavigationResultSnapshot> OpenSimplePageAsync(
        string screen, string? target, string guid, CancellationToken ct, Func<bool>? readyCheck = null)
    {
        if (readyCheck is not null && await MainThreadDispatcher.RunAsync(readyCheck, ct))
            return Ok(screen, target, $"Already on {screen}.");

        var wasOnPortal = await MainThreadDispatcher.RunAsync(IsPortalControlsVisibleOnMainThread, ct);
        var sent = await MainThreadDispatcher.RunAsync(() =>
        {
            ClosePanelsForPortalOnMainThread();
            return TryClickPrimaryTabOnMainThread(guid) ||
                   TryOpenSubtabOnMainThread(guid, barOnly: true) ||
                   TryOpenPageGuidOnMainThread(guid);
        }, ct);
        if (!sent) return Fail(screen, target, $"Could not find navigation entry for {screen} ({guid}).");

        if (readyCheck is null)
        {
            if (string.Equals(guid, PortalGuid, StringComparison.OrdinalIgnoreCase))
            {
                for (var i = 0; i < 8; i++)
                {
                    await Task.Delay(150, ct);
                    if (await MainThreadDispatcher.RunAsync(IsPortalControlsVisibleOnMainThread, ct))
                        return Ok(screen, target, $"Navigated to {screen}.");
                }
                return Fail(screen, target, $"Triggered navigation to {screen}, but Portal controls did not appear.");
            }

            if (wasOnPortal)
            {
                for (var i = 0; i < 8; i++)
                {
                    await Task.Delay(150, ct);
                    if (await MainThreadDispatcher.RunAsync(() => !IsPortalControlsVisibleOnMainThread(), ct))
                    {
                        await Task.Delay(300, ct);
                        return Ok(screen, target, $"Navigated to {screen}.");
                    }
                }
                return Fail(screen, target, $"Triggered navigation to {screen}, but FM27 remained on Portal.");
            }

            await Task.Delay(600, ct);
            return Ok(screen, target, $"Navigated to {screen}.");
        }

        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(300, ct);
            if (i == 3) await MainThreadDispatcher.RunAsync(DismissTutorialIntroIfPresent, ct);
            if (await MainThreadDispatcher.RunAsync(readyCheck, ct))
                return Ok(screen, target, $"Navigated to {screen}.");
        }
        return Fail(screen, target, $"Requested navigation to {screen}, but target page did not become ready.");
    }

    internal static async Task<NavigationResultSnapshot> OpenSubpageAsync(
        string screen, string? target, string parentGuid, string childGuid, CancellationToken ct, Func<bool> readyCheck)
    {
        if (await MainThreadDispatcher.RunAsync(readyCheck, ct))
            return Ok(screen, target, $"Already on {screen}.");

        // Try direct subtab bar first (in case parent is already open), then parent -> subtab.
        var direct = await MainThreadDispatcher.RunAsync(() => TryOpenSubtabOnMainThread(childGuid, barOnly: false), ct);
        if (direct)
        {
            for (var i = 0; i < 12; i++)
            {
                await Task.Delay(300, ct);
                if (await MainThreadDispatcher.RunAsync(readyCheck, ct))
                    return Ok(screen, target, $"Navigated to {screen}.");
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
        if (!opened) return Fail(screen, target, $"Opened parent page, but subtab for {screen} ({childGuid}) was not found.");

        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(300, ct);
            if (await MainThreadDispatcher.RunAsync(readyCheck, ct))
                return Ok(screen, target, $"Navigated to {screen}.");
        }
        return Fail(screen, target, $"Clicked subtab for {screen}, but its controls did not finish loading.");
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

        // Select requested kind if specified.
        if (kindCode is { } code)
        {
            var selected = await MainThreadDispatcher.RunAsync(() => SelectSetPieceKindOnMainThread(code), ct);
            if (!selected) return Fail(screen, kind, $"Could not select set-piece kind '{kind}'.");
            await Task.Delay(700, ct);
        }

        if (!openTakers)
            return Ok(screen, kind, $"Navigated to Set Pieces{(string.IsNullOrWhiteSpace(kind) ? string.Empty : $" ({kind})")}.");

        var btnName = isThrow ? "taker-picker-button" : "taker-button";
        var existingTables = await MainThreadDispatcher.RunAsync(() =>
            NativeUiTableHelper.FindStreamedTablesByEvent("SetPieceTakerMove").Select(t => t.Pointer).ToHashSet(), ct);

        // If no kind was forced and two taker tables are already open, we are ready.
        if (kindCode is null && existingTables.Count == 2)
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

    internal static async Task<NavigationResultSnapshot> OpenPlayerTrainingAsync(string? playerQuery, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(playerQuery))
            return Fail("player_training", playerQuery, "A squad player name or ID is required.");

        var query = playerQuery.Trim();
        var openedPlayer = await MainThreadDispatcher.RunAsync(() => TryOpenSquadPlayerOnMainThread(query), ct);
        if (!openedPlayer.Found)
            return Fail("player_training", query, openedPlayer.Error ?? $"Squad player '{query}' not found.");

        // Wait for player card to open and its subtab bar to contain IndividualTraining.
        var openedTrainingTab = false;
        for (var i = 0; i < 20 && !openedTrainingTab; i++)
        {
            await Task.Delay(300, ct);
            openedTrainingTab = await MainThreadDispatcher.RunAsync(() =>
                TryOpenSubtabOnMainThread(NativeV101Readers.IndividualTrainingPageGuid, barOnly: true), ct);
        }
        if (!openedTrainingTab)
            return Fail("player_training", openedPlayer.PlayerName, $"Opened {openedPlayer.PlayerName}, but could not open Development > Training subtab.");

        // Wait for ActionsBar to appear.
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(300, ct);
            var hasBar = await MainThreadDispatcher.RunAsync(() => NativeContextMenuHelper.FindActionsMenu("ActionsBar") is not null, ct);
            if (hasBar)
                return Ok("player_training", openedPlayer.PlayerName, $"Navigated to {openedPlayer.PlayerName}'s Development > Training page.");
        }
        return Fail("player_training", openedPlayer.PlayerName, $"Opened {openedPlayer.PlayerName}'s training tab, but #ActionsBar did not appear.");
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

    internal static bool TryOpenSubtabOnMainThread(string guid, bool barOnly)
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

    private static bool TryClickSubtabBarForGuid(string guid)
    {
        var queue = BindingAccess.UiEvents;
        if (queue is null) return false;
        foreach (var e in NativeUiTableHelper.AllElements())
        {
            var dd = e.TryCast<SIDropdown>();
            if (dd is null || dd.name == "NavTabDropdown" || !NativeUiTableHelper.IsShown(dd)) continue;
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

    private static bool SelectSetPieceKindOnMainThread(int kindCode)
    {
        var dd = FindSetPieceKindDropdown();
        if (dd?.m_choices is not { Count: > 0 } choices) return false;
        for (var i = 0; i < choices.Count; i++)
        {
            var val = ChoicePropertyValue(choices[i]);
            if (val != kindCode) continue;
            dd.OnSelectionChangedInternal(i);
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

    private static (bool Found, string? PlayerName, string? Error) TryOpenSquadPlayerOnMainThread(string query)
    {
        var events = BindingAccess.Events;
        if (events is null) return (false, null, "EventSubsystem unavailable.");

        var listVal = BindingAccess.TryGetValue("Human.Team.Players");
        if (listVal is null)
        {
            BindingAccess.TryBindPath("Human.Team.Players");
            listVal = BindingAccess.TryGetValue("Human.Team.Players");
        }
        var entries = BindingAccess.TryGetValueList(listVal);
        if (entries is null || entries.Count == 0)
            return (false, null, "Squad list Human.Team.Players is not loaded.");

        var tempRoot = NativeUiTableHelper.NextTempRoot("navplayer");
        var isId = int.TryParse(query, out var wantedId) && wantedId > 0;
        var dummyBound = false;

        var matches = new List<(TypedValue Entry, string Name, int Id)>();
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry is null || entry.IsNull) continue;
            if (!NativeUiTableHelper.TryBindAndReadTempProps(entry, $"{tempRoot}.{i}", ["Name", "UniqueId"], out var fields, ref dummyBound))
                continue;
            var name = fields.GetValueOrDefault("Name", string.Empty);
            var id = int.TryParse(fields.GetValueOrDefault("UniqueId"), out var pid) ? pid : 0;
            if (isId)
            {
                if (id == wantedId) matches.Add((entry, name, id));
            }
            else if (name.Equals(query, StringComparison.OrdinalIgnoreCase))
            {
                matches.Clear();
                matches.Add((entry, name, id));
                break;
            }
            else if (name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add((entry, name, id));
            }
        }

        if (matches.Count == 0)
            return (false, null, $"No squad player matches '{query}'.");
        if (matches.Count > 1)
            return (false, null, $"'{query}' matches multiple players: {string.Join(", ", matches.Select(m => $"{m.Name} (#{m.Id})"))}.");

        var chosen = matches[0];
        try
        {
            var click = new EmbeddedDataClickedEvent
            {
                Record = EmbeddedDataClickedEvent.PackValueInRecordForEvent(chosen.Entry)
            };
            events.SendEvent(click.TryCast<SI.Core.EventBase>());
            return (true, chosen.Name, null);
        }
        catch (Exception ex)
        {
            return (false, chosen.Name, $"Failed to open player card: {ex.Message}");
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

    private static NavigationResultSnapshot Ok(string screen, string? target, string message) =>
        new() { Navigated = true, Screen = screen, Target = target, Message = message };

    private static NavigationResultSnapshot Fail(string screen, string? target, string message) =>
        new() { Navigated = false, Screen = screen, Target = target, Message = message };
}
