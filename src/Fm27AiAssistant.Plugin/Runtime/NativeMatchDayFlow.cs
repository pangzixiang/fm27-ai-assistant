using System.Text.RegularExpressions;
using FM.Match;
using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Pure-MCP native FM27 match-day lifecycle controller:
/// lineup quick-pick/submit, kick-off, pause/resume, proceed stage, skip replay, leave match,
/// dugout advice accept/dismiss, tweak reset, and animation-off / commentary-only / speed playback controls.
/// </summary>
internal static class NativeMatchDayFlow
{
    private static readonly Regex DugoutEventRegex = new(@"^DugoutEvent\d+$", RegexOptions.Compiled);

    public static MatchDayFlowSnapshot ReadMatchDayFlowOnMainThread()
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        var continueState = BindingAccess.TryReadString("continue.State") ?? string.Empty;
        var isDuringMatch = header.Match.IsDuringMatch;
        // The highlights/replay viewer ("观看精彩片段") is not a live match: detect it before phase/isMatchDay.
        var hasMatchExitButton = HasMatchExitButtonOnMainThread();
        var isMatchReplay = MatchReplayRules.IsMatchReplayViewer(isDuringMatch, hasMatchExitButton);
        var isMatchDay = isDuringMatch || isMatchReplay || continueState is "Tactics" or "SubmitTeam" or "TeamNews" or "TeamTalk" or "TunnelInterview" or "Match";
        var dialog = NativeGameFlow.ReadActiveDialogOnMainThread();

        var period = header.Match.Period;
        var isPaused = isDuringMatch && header.Match.IsPaused;

        var isPreMatchKickoffPeriod = isDuringMatch && period.Contains("KickOff", StringComparison.OrdinalIgnoreCase);
        var phase = !isMatchDay ? "NotMatchDay"
            : isMatchReplay ? "MatchReplay"
            : continueState == "TeamTalk" && (!isDuringMatch || isPreMatchKickoffPeriod) ? "PreMatchTeamTalk"
            : continueState is "Tactics" or "SubmitTeam" or "TeamNews" ? "PreMatchLineup"
            : isPreMatchKickoffPeriod && continueState == "StepOntoThePitch" ? "KickOffReady"
            : period.Contains("HalfTime", StringComparison.OrdinalIgnoreCase) ? "HalfTime"
            : period.Contains("FullTime", StringComparison.OrdinalIgnoreCase) ? "FullTime"
            : period.Contains("Penalties", StringComparison.OrdinalIgnoreCase) ? "Penalties"
            : period.Contains("ExtraTime", StringComparison.OrdinalIgnoreCase) ? "ExtraTime"
            : period.Contains("SecondHalf", StringComparison.OrdinalIgnoreCase) ? "SecondHalf"
            : period.Contains("FirstHalf", StringComparison.OrdinalIgnoreCase) ? "FirstHalf"
            : isPreMatchKickoffPeriod ? "KickOffReady"
            : isDuringMatch ? "FirstHalf"
            : "KickOffReady";

        var lineupIssues = new List<string>();
        var selection = !isDuringMatch && continueState is "Tactics" or "SubmitTeam"
            ? GameStateReader.ReadPreMatchSelection(out _) : null;
        if (selection is not null)
        {
            foreach (var (slot, player) in selection.Blockers())
                lineupIssues.Add(PreMatchSelection.Describe(slot, player) + PreMatchSelection.Repair);
        }
        if (PreMatchSelection.IsSelectionError(dialog))
            lineupIssues.Add($"{dialog!.Body} respond_dialog 仅关闭提示。{PreMatchSelection.Repair}");
        else if (dialog is { IsOpen: true } && dialog.Body.Contains("TeamSelection", StringComparison.OrdinalIgnoreCase))
            lineupIssues.Add(dialog.Title);

        var available = new List<string>();
        var dugoutCards = new List<DugoutCardSnapshot>();
        var isPanelOpen = isDuringMatch && GameMatchPlayback.IsInTacticalChanges(GameMatchPlayback.GetActiveUi());
        var panelCloseAvailable = false;
        string? continueButtonText = null;
        var continueButtonIsTransition = false;
        var hasActionableContinueButton = false;
        var hasPlayPauseButton = false;

        if (dialog is not { IsOpen: true })
        {
            try
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                    if (el.TryCast<SIButton>() is not { } btn) continue;
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);

                    if (ev.Contains("EventFmxQuickPick", StringComparison.OrdinalIgnoreCase))
                        AddUnique(available, "quick_pick_lineup");
                    if (ev.Contains("MatchTogglePlayPause", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPlayPauseButton = true;
                        AddUnique(available, isPaused ? "resume" : "pause");
                    }
                    if (ev.Contains("MatchCloseTacticalPanel", StringComparison.OrdinalIgnoreCase))
                    {
                        panelCloseAvailable = true;
                        AddUnique(available, "close_panel");
                        AddUnique(available, "resume");
                        AddUnique(available, "proceed_stage");
                    }
                    if (ev.Contains("MatchSkipReplay", StringComparison.OrdinalIgnoreCase))
                        AddUnique(available, "skip_replay");
                    if (MatchReplayRules.IsMatchExitButtonEvent(ev))
                        AddUnique(available, "leave_match");
                    if (el.name == "continue-button" && !ev.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase))
                    {
                        var label = NativeGameFlow.ReadButtonText(btn).Trim();
                        if (!string.IsNullOrWhiteSpace(label)) continueButtonText ??= label;
                        if (MatchKickoffRules.IsTransitionContinueLabel(label))
                        {
                            continueButtonIsTransition = true;
                        }
                        else
                        {
                            hasActionableContinueButton = true;
                            if (phase == "PreMatchLineup") AddUnique(available, "submit_team");
                            else if (phase is "KickOffReady" or "PreMatchTeamTalk")
                            {
                                AddUnique(available, "kick_off");
                                AddUnique(available, "proceed_stage");
                            }
                            else if (phase is "FullTime" or "PostMatchTalk") AddUnique(available, "leave_match");
                            else AddUnique(available, "proceed_stage");
                        }
                    }
                    if (el.name == "DoItDugoutEvent" || (el.name is not null && DugoutEventRegex.IsMatch(el.name)))
                    {
                        var label = NativeGameFlow.ReadButtonText(btn);
                        dugoutCards.Add(new DugoutCardSnapshot
                        {
                            Index = dugoutCards.Count,
                            Title = string.IsNullOrWhiteSpace(label) ? (el.name ?? "Dugout") : label,
                            Summary = BindingAccess.CleanRichText(header.Match.DugoutHint ?? string.Empty),
                            CanApply = true,
                            CanDismiss = true
                        });
                    }
                }
            }
            catch { }

            if (isPanelOpen || panelCloseAvailable)
            {
                isPanelOpen = true;
                AddUnique(available, "close_panel");
                AddUnique(available, "resume");
                AddUnique(available, "proceed_stage");
            }

            AddUnique(available, "set_playback");
        }
        else
        {
            // An open modal dialog must not deadlock the flow: offer respond_dialog next to close_panel.
            panelCloseAvailable = HasCloseTacticalPanelButtonOnMainThread();
            isPanelOpen = isPanelOpen || panelCloseAvailable;
            AddUnique(available, "respond_dialog");
            if (isPanelOpen) AddUnique(available, "close_panel");
        }

        if (selection?.UnsafeQuickPick == true) available.Remove("quick_pick_lineup");
        var readiness = ReadReadinessOnMainThread(header, isMatchDay, dialog, continueState, continueButtonIsTransition, hasActionableContinueButton, hasPlayPauseButton);
        // Game processing must not hide the dialog/panel actions of a running match.
        if (readiness == "Loading" && !(isDuringMatch && dialog is { IsOpen: true }))
            available.Clear();

        // During genuine KickoffTransition ("准备中" / MatchLoading without an actionable button), never advertise
        // a bogus proceed_stage that does nothing.
        if (readiness == "KickoffTransition" && !hasActionableContinueButton &&
            (continueButtonIsTransition || MatchKickoffRules.IsKickoffTransitionContinueState(continueState)))
        {
            available.Remove("proceed_stage");
            available.Remove("kick_off");
        }

        // The replay viewer can stay visible while FM27 loads the 3D scene: never hide leave_match.
        if (hasMatchExitButton) AddUnique(available, "leave_match");

        string? injuryStopPlayer = null;
        if (isDuringMatch && (isPanelOpen || (dialog is { IsOpen: true } && MatchInjuryRules.IsInjuryDialog(dialog.Title, dialog.Body))))
        {
            injuryStopPlayer = MatchInjuryRules.FormatInjuryStopPlayer(GameStateReader.ReadLiveInjuredPlayersOnMainThread());
        }

        string? note = isMatchReplay
            ? "Match highlights/replay viewer is open (blocking Continue and Save). Call control_match_flow(action=\"leave_match\") to exit."
            : readiness == "KickoffTransition"
                ? MatchKickoffRules.FormatKickoffTransitionNote(continueState, continueButtonText)
                : hasActionableContinueButton && phase is "KickOffReady" or "PreMatchTeamTalk"
                    ? MatchKickoffRules.FormatActionablePreMatchNote(continueState, continueButtonText)
                    : phase == "HalfTime" && !isPanelOpen
                        ? "Half-time dressing room screen: the pitch lineup bar is not mounted here, so propose_match_substitution cannot run until the second half starts. Finish team talk (if active) and call control_match_flow(action=\"proceed_stage\") to begin the second half, then make substitutions once paused with hasLiveLineupReadback=true."
                        : null;

        return new MatchDayFlowSnapshot
        {
            Readiness = readiness,
            IsMatchDay = isMatchDay,
            IsDuringMatch = isDuringMatch,
            Phase = readiness == "Loading" ? "MatchLoading" : phase,
            IsPaused = isPaused,
            Minute = header.Match.Minute,
            Score = isDuringMatch ? $"{header.Match.HomeTeam} {header.Match.HomeScore}-{header.Match.AwayScore} {header.Match.AwayTeam}" : string.Empty,
            InjuryStopPlayer = injuryStopPlayer,
            LineupIssues = lineupIssues,
            AvailableFlowActions = available,
            IsPanelOpen = isPanelOpen,
            PanelKind = isPanelOpen ? "InMatchTactics" : "None",
            PanelCloseAvailable = panelCloseAvailable,
            DugoutCards = dugoutCards,
            Playback = ReadPlaybackSettingsOnMainThread(),
            ActiveDialog = dialog,
            Note = note
        };
    }

    internal static string ReadReadinessOnMainThread(GameSnapshot header, bool isMatchDay, ActiveDialogSnapshot? dialog) =>
        ReadReadinessOnMainThread(header, isMatchDay, dialog, BindingAccess.TryReadString("continue.State") ?? string.Empty, false, false, false);

    internal static string ReadReadinessOnMainThread(
        GameSnapshot header,
        bool isMatchDay,
        ActiveDialogSnapshot? dialog,
        string? continueState,
        bool continueButtonIsTransition,
        bool hasActionableContinueButton = false,
        bool hasPlayPauseButton = false) =>
        MatchKickoffRules.ClassifyMatchReadiness(
            isDialogOpen: dialog?.IsOpen == true,
            isMatchDay: isMatchDay,
            isProcessing: NativeGameFlow.IsProcessingOnMainThread(),
            isDuringMatch: header.Match.IsDuringMatch,
            period: header.Match.Period,
            isPaused: header.Match.IsPaused,
            hasActiveMatchUi: GameMatchPlayback.GetActiveUi() is not null,
            isKickoffPauseHeld: KickoffPauseGuard.IsHeld(header),
            isKickoffPausePending: KickoffPauseGuard.IsPending(header),
            continueState: continueState,
            continueButtonIsTransition: continueButtonIsTransition,
            hasActionableContinueButton: hasActionableContinueButton,
            hasPlayPauseButton: hasPlayPauseButton);

    public static async Task<GameActionApplyResult> ExecuteControlMatchFlowAsync(ActionStep step, CancellationToken ct)
    {
        var action = step.Parameters.GetValueOrDefault("action", string.Empty).Trim().ToLowerInvariant();
        if (action == "set_playback")
            return await ExecuteSetPlaybackAsync(step, ct);

        var beforeState = await MainThreadDispatcher.RunAsync(() =>
            (Flow: ReadMatchDayFlowOnMainThread(), ContinueState: BindingAccess.TryReadString("continue.State") ?? string.Empty), ct);
        var before = beforeState.Flow;
        var continueStateBefore = beforeState.ContinueState;
        if (before.Readiness == "Loading")
        {
            // The replay viewer stays open while FM27 loads the 3D scene: leaving it must remain possible.
            var replayOpen = action == "leave_match" &&
                             await MainThreadDispatcher.RunAsync(IsMatchReplayOpenOnMainThread, ct);
            if (!replayOpen)
                return new GameActionApplyResult
                {
                    ObservedStatus = VerificationStatus.Rejected,
                    Message = "FM27 is loading the match. Use wait_for_state_change with until=match_ready."
                };
        }
        if (action == "close_panel")
            return await ExecuteClosePanelAsync(step, before, ct);

        if (before.ActiveDialog is { IsOpen: true } openDialog)
        {
            var btns = openDialog.Buttons.Count > 0 ? $" (buttons: {string.Join(", ", openDialog.Buttons)})" : string.Empty;
            var panelHint = before.IsPanelOpen
                ? $" control_match_flow(close_panel) is also available (panel={before.PanelKind})."
                : string.Empty;
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Message = $"Blocked by open modal dialog '{openDialog.Title}'{btns}; call respond_dialog first.{panelHint}",
                ReadbackBefore = $"{before.Phase} (dialog={openDialog.Title})",
                ReadbackAfter = $"{before.Phase} (dialog={openDialog.Title})"
            };
        }

        // Tactics -> SubmitTeam opens the selection screen. Only SubmitTeam commits the lineup.
        if (!before.IsDuringMatch && (action == "quick_pick_lineup" ||
            continueStateBefore == "SubmitTeam" && action is "submit_team" or "kick_off" or "proceed_stage"))
        {
            var blocked = await CheckSelectionAsync(action, continueStateBefore, ct);
            if (blocked is not null) return blocked;
        }

        var closedInMatchTactics = false;
        if (action is "resume" or "proceed_stage" && before.IsDuringMatch && before.IsPanelOpen)
        {
            // Close the overlay first and verify that on its own, then run the requested action and verify it separately.
            var (closeResult, afterClose) = await ClosePanelAndVerifyAsync(step, before, ct);
            if (closeResult.ObservedStatus != VerificationStatus.Applied)
                return closeResult;

            closedInMatchTactics = true;
            before = afterClose;
        }

        if (action == "resume" && before.IsDuringMatch && !before.IsPaused)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Applied,
                Message = $"Match is already playing (phase={before.Phase}, minute={before.Minute}).",
                ReadbackBefore = $"{before.Phase} (paused=False)",
                ReadbackAfter = $"{before.Phase} (paused=False)"
            };
        }

        if (action == "pause" && before.IsDuringMatch && before.IsPaused)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Applied,
                Message = $"Match is already paused (phase={before.Phase}, minute={before.Minute}).",
                ReadbackBefore = $"{before.Phase} (paused=True)",
                ReadbackAfter = $"{before.Phase} (paused=True)"
            };
        }

        // During KickoffTransition ("准备中" / pre-kickoff loading without a live play/pause button), never blindly
        // click a non-actionable transition button and report a false Applied. If a live play/pause button IS
        // already available ("resume" in AvailableFlowActions), fall through to toggle play/pause directly.
        if (before.Readiness == "KickoffTransition" &&
            action is "proceed_stage" or "kick_off" or "resume" &&
            !(action == "resume" && before.AvailableFlowActions.Contains("resume")))
        {
            var settled = before;
            var deadline = Environment.TickCount64 + 6_000;
            while (Environment.TickCount64 < deadline)
            {
                var attempt = await MainThreadDispatcher.RunAsync(() =>
                {
                    var cur = ReadMatchDayFlowOnMainThread();
                    if (MatchKickoffRules.HasMatchFlowProgressed(before, cur))
                        return (Done: true, Clicked: false, Flow: cur);
                    if (cur.AvailableFlowActions.Contains("kick_off") || cur.AvailableFlowActions.Contains("proceed_stage"))
                    {
                        var clicked = TryExecuteMatchFlowActionOnMainThread(action, cur.Phase);
                        return (Done: false, Clicked: clicked, Flow: cur);
                    }
                    return (Done: false, Clicked: false, Flow: cur);
                }, ct);

                settled = attempt.Flow;
                if (attempt.Done)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = true,
                        ObservedStatus = VerificationStatus.Applied,
                        Message = $"Match transitioned past KickoffTransition ({before.Phase} -> {settled.Phase}, readiness={settled.Readiness}, minute={settled.Minute}, paused={settled.IsPaused}).",
                        ReadbackBefore = $"{before.Phase} (readiness={before.Readiness}, paused={before.IsPaused})",
                        ReadbackAfter = $"{settled.Phase} (readiness={settled.Readiness}, paused={settled.IsPaused}, minute={settled.Minute})"
                    };
                }

                await Task.Delay(500, ct);
                settled = await MainThreadDispatcher.RunAsync(ReadMatchDayFlowOnMainThread, ct);
                if (MatchKickoffRules.HasMatchFlowProgressed(before, settled))
                {
                    return new GameActionApplyResult
                    {
                        Submitted = true,
                        ObservedStatus = VerificationStatus.Applied,
                        Message = $"Executed '{action}' after KickoffTransition ({before.Phase} -> {settled.Phase}, readiness={settled.Readiness}, minute={settled.Minute}, paused={settled.IsPaused}).",
                        ReadbackBefore = $"{before.Phase} (readiness={before.Readiness}, paused={before.IsPaused})",
                        ReadbackAfter = $"{settled.Phase} (readiness={settled.Readiness}, paused={settled.IsPaused}, minute={settled.Minute})"
                    };
                }
            }

            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.PendingInGame,
                Message = settled.Note ?? MatchKickoffRules.FormatKickoffTransitionNote(null, null),
                ReadbackBefore = $"{before.Phase} (readiness={before.Readiness}, paused={before.IsPaused})",
                ReadbackAfter = $"{settled.Phase} (readiness={settled.Readiness}, paused={settled.IsPaused}, minute={settled.Minute})"
            };
        }

        var submitted = await MainThreadDispatcher.RunAsync(() =>
        {
            if (action == "resume") KickoffPauseGuard.Clear();
            var opening = action is "submit_team" or "kick_off" or "proceed_stage" &&
                (before.Phase is "PreMatchLineup" or "PreMatchTeamTalk" or "KickOffReady" ||
                    before.Readiness == "KickoffTransition");
            var wantsPause = opening && step.Parameters.GetValueOrDefault("pauseOnStart") == bool.TrueString;
            var kickoffHeader = wantsPause ? GameStateReader.CaptureLightHeaderOnMainThread() : null;
            if (!TryExecuteMatchFlowActionOnMainThread(action, before.Phase)) return false;
            if (kickoffHeader is not null) KickoffPauseGuard.Arm(kickoffHeader);
            else if (opening && step.Parameters.GetValueOrDefault("pauseOnStart") == bool.FalseString)
                KickoffPauseGuard.Clear();
            return true;
        }, ct);
        if (!submitted && action is "pause" or "resume")
        {
            submitted = await MainThreadDispatcher.RunAsync(
                () => GameMatchPlayback.TryTogglePlayPauseDirect(GameMatchPlayback.GetActiveUi()), ct);
        }

        if (!submitted)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Message = $"Match flow action '{action}' is not currently available (phase={before.Phase}).",
                ReadbackBefore = before.Phase
            };
        }

        await Task.Delay(550, ct);
        var afterState = await MainThreadDispatcher.RunAsync(() =>
            (Flow: ReadMatchDayFlowOnMainThread(), ContinueState: BindingAccess.TryReadString("continue.State") ?? string.Empty), ct);
        var after = afterState.Flow;
        var continueStateAfter = afterState.ContinueState;

        if (((action is "proceed_stage" or "kick_off" && before.Phase is "PreMatchTeamTalk" or "KickOffReady") ||
             (action == "submit_team" && before.Phase == "PreMatchLineup")) &&
            !MatchKickoffRules.HasMatchFlowProgressed(before, after, continueStateBefore, continueStateAfter))
        {
            var maxAttempts = action == "submit_team" ? 6 : 5;
            var delayMs = action == "submit_team" ? 400 : 500;
            for (var attempt = 0; attempt < maxAttempts; attempt++)
            {
                await Task.Delay(delayMs, ct);
                afterState = await MainThreadDispatcher.RunAsync(() =>
                    (Flow: ReadMatchDayFlowOnMainThread(), ContinueState: BindingAccess.TryReadString("continue.State") ?? string.Empty), ct);
                after = afterState.Flow;
                continueStateAfter = afterState.ContinueState;
                if (MatchKickoffRules.HasMatchFlowProgressed(before, after, continueStateBefore, continueStateAfter))
                    break;
            }
        }

        if (action == "leave_match" && before.Phase == "MatchReplay")
        {
            // Exiting the 3D replay scene back to the Inbox takes ~1-2s: poll up to 6 x 400ms (~3s).
            for (var attempt = 0; attempt < 6 && after.Phase == "MatchReplay"; attempt++)
            {
                await Task.Delay(400, ct);
                after = await MainThreadDispatcher.RunAsync(ReadMatchDayFlowOnMainThread, ct);
            }
        }

        if (action is "pause" or "resume")
        {
            var wantPaused = action == "pause";
            if (after.IsDuringMatch && after.Phase == before.Phase && after.IsPaused != wantPaused)
            {
                var retried = await MainThreadDispatcher.RunAsync(
                    () => GameMatchPlayback.TryTogglePlayPauseDirect(GameMatchPlayback.GetActiveUi()), ct);
                if (retried)
                {
                    await Task.Delay(550, ct);
                    after = await MainThreadDispatcher.RunAsync(ReadMatchDayFlowOnMainThread, ct);
                }
            }

            if (after.IsDuringMatch && after.Phase == before.Phase && after.IsPaused != wantPaused)
            {
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Unverified,
                    Message = $"Triggered '{action}', but match pause state did not change (phase={after.Phase}, paused={after.IsPaused}, minute={after.Minute}).",
                    ReadbackBefore = $"{before.Phase} (paused={before.IsPaused})",
                    ReadbackAfter = $"{after.Phase} (paused={after.IsPaused})"
                };
            }
        }

        if (action == "leave_match")
        {
            var (verified, message) = MatchReplayRules.VerifyLeaveMatchOutcome(
                before.Phase == "MatchReplay", after.Phase == "MatchReplay", before.Phase, after.Phase);
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = verified ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = message,
                ReadbackBefore = $"{before.Phase} (paused={before.IsPaused})",
                ReadbackAfter = $"{after.Phase} (paused={after.IsPaused})"
            };
        }

        if (action is "proceed_stage" or "kick_off" &&
            !MatchKickoffRules.HasMatchFlowProgressed(before, after, continueStateBefore, continueStateAfter) &&
            after.Readiness is "KickoffTransition" or "Loading")
        {
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.PendingInGame,
                Message = after.Note ?? $"FM27 is still transitioning ({after.Phase}, readiness={after.Readiness}). Call wait_for_state_change(until=\"match_ready\") to wait for kickoff.",
                ReadbackBefore = $"{before.Phase} (readiness={before.Readiness}, paused={before.IsPaused})",
                ReadbackAfter = $"{after.Phase} (readiness={after.Readiness}, paused={after.IsPaused}, minute={after.Minute})"
            };
        }

        if (action == "submit_team" || before.Phase == "PreMatchLineup" &&
            action is "kick_off" or "proceed_stage" && PreMatchSelection.IsSelectionError(after.ActiveDialog))
        {
            var (submitStatus, submitMessage) = MatchKickoffRules.FormatSubmitTeamOutcome(
                before, after, continueStateBefore, continueStateAfter);
            var afterDetail = after.ActiveDialog is { IsOpen: true } dlg
                ? $"{after.Phase} (dialog={dlg.Title})"
                : $"{after.Phase} (continueState={continueStateAfter}, paused={after.IsPaused})";
            return new GameActionApplyResult
            {
                Submitted = true,
                TeamSubmitted = submitStatus == VerificationStatus.Applied && after.Phase != "PreMatchLineup",
                NextAction = "get_match_day_flow",
                ObservedStatus = submitStatus,
                Message = submitMessage,
                ReadbackBefore = $"{before.Phase} (continueState={continueStateBefore}, paused={before.IsPaused})",
                ReadbackAfter = afterDetail
            };
        }

        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Applied,
            Message = $"Executed match flow action '{action}' ({before.Phase} -> {after.Phase}){(closedInMatchTactics ? " after closing the in-match tactics overlay" : string.Empty)}.",
            ReadbackBefore = $"{before.Phase} (paused={before.IsPaused}{(closedInMatchTactics ? ", panelClosed=True" : string.Empty)})",
            ReadbackAfter = $"{after.Phase} (paused={after.IsPaused})"
        };
    }

    private static async Task<GameActionApplyResult> ExecuteSetPlaybackAsync(ActionStep step, CancellationToken ct)
    {
        var highlightMode = step.Parameters.GetValueOrDefault("highlightMode");
        var replays = step.Parameters.GetValueOrDefault("replays");
        var matchSpeed = int.TryParse(step.Parameters.GetValueOrDefault("matchSpeed"), out var ms) ? (int?)ms : null;
        var betweenSpeed = int.TryParse(step.Parameters.GetValueOrDefault("betweenHighlightsSpeed"), out var bhs) ? (int?)bhs : null;

        // Primary path: direct native FM.Match.MatchPreferences singleton (works pre-match & in-match without opening UI).
        var changed = await MainThreadDispatcher.RunAsync(
            () => TryApplyPlaybackViaMatchPreferencesOnMainThread(highlightMode, replays, matchSpeed, betweenSpeed, out var detail) ? detail : null, ct);

        if (changed is null)
        {
            changed = await MainThreadDispatcher.RunAsync(
                () => TryApplyPlaybackSettingsOnMainThread(highlightMode, replays, matchSpeed, betweenSpeed, out var detail) ? detail : null, ct);
        }

        if (changed is null)
        {
            // Open in-match settings gear or Preferences and retry
            await MainThreadDispatcher.RunAsync(TryOpenMatchSettingsOrPreferencesOnMainThread, ct);
            await Task.Delay(700, ct);
            changed = await MainThreadDispatcher.RunAsync(
                () => TryApplyPlaybackSettingsOnMainThread(highlightMode, replays, matchSpeed, betweenSpeed, out var detail) ? detail : null, ct);

            if (changed is null)
            {
                // Expand Preferences "View All / 查看全部" if shown, then switch to Match tab and retry
                var expanded = await MainThreadDispatcher.RunAsync(TryExpandPreferencesViewAllOnMainThread, ct);
                if (expanded) await Task.Delay(500, ct);

                var switchedTab = await MainThreadDispatcher.RunAsync(TrySelectPreferencesMatchTabOnMainThread, ct);
                if (switchedTab)
                {
                    await Task.Delay(600, ct);
                    changed = await MainThreadDispatcher.RunAsync(
                        () => TryApplyPlaybackSettingsOnMainThread(highlightMode, replays, matchSpeed, betweenSpeed, out var detail) ? detail : null, ct);
                }
            }

            await Task.Delay(300, ct);
            await MainThreadDispatcher.RunAsync(TryConfirmPreferencesOnMainThread, ct);
        }

        await Task.Delay(250, ct);
        var after = await MainThreadDispatcher.RunAsync(ReadMatchDayFlowOnMainThread, ct);
        return new GameActionApplyResult
        {
            Submitted = changed is not null,
            ObservedStatus = changed is not null ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = changed is not null
                ? $"Updated match playback settings ({changed})."
                : (after.IsDuringMatch
                    ? "Match playback controls were not bound; open the in-match settings gear and retry."
                    : "Match playback controls are not currently available; retry after entering the match."),
            ReadbackAfter = $"highlight={after.Playback.HighlightMode}, animOff={after.Playback.AnimationsDisabled}, replays={after.Playback.ReplaysMode}, speed={after.Playback.MatchSpeed}, between={after.Playback.BetweenHighlightsSpeed}"
        };
    }

    public static async Task<GameActionApplyResult> ExecuteHandleDugoutAdviceAsync(ActionStep step, CancellationToken ct)
    {
        var action = step.Parameters.GetValueOrDefault("action", "dismiss").Trim().ToLowerInvariant();
        var cardIndex = int.TryParse(step.Parameters.GetValueOrDefault("cardIndex"), out var idx) ? idx : 0;

        var ok = await MainThreadDispatcher.RunAsync(() => TryHandleDugoutOnMainThread(action, cardIndex), ct);
        await Task.Delay(450, ct);
        var dialog = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct);

        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok
                ? (dialog is { IsOpen: true }
                    ? $"Dugout action '{action}' triggered; confirmation dialog '{dialog.Title}' is now open (call respond_dialog)."
                    : $"Dugout action '{action}' applied.")
                : $"No actionable dugout advice card found for '{action}'.",
            ReadbackAfter = dialog is { IsOpen: true } ? $"Dialog: {dialog.Title}" : "Done"
        };
    }

    public static async Task<GameActionApplyResult> ExecuteResetMatchTweaksAsync(ActionStep step, CancellationToken ct)
    {
        var scope = step.Parameters.GetValueOrDefault("scope", "all").Trim().ToLowerInvariant();
        var scopeIdx = scope switch { "team" => 0, "individual" => 1, _ => 2 };

        var before = await MainThreadDispatcher.RunAsync(() => GameStateReader.CaptureViewOnMainThread(SnapshotView.Match, out _).Match, ct);
        if (!before.IsDuringMatch) return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "No live match." };
        await MainThreadDispatcher.RunAsync(TryOpenTweaksPopupOnMainThread, ct);
        await Task.Delay(300, ct);
        var ok = await MainThreadDispatcher.RunAsync(() => TryTriggerResetTweaksOnMainThread(scopeIdx), ct);
        await Task.Delay(450, ct);

        var after = await MainThreadDispatcher.RunAsync(() => GameStateReader.CaptureViewOnMainThread(SnapshotView.Match, out _).Match, ct);
        var cleared = after.IsDuringMatch && before.MatchId == after.MatchId &&
            (scope == "individual" || after.AvailableTeamTweaks.Count > 0 && after.ActiveTeamTweaks.Count + after.PendingTeamTweaks.Count == 0) &&
            (scope == "team" || after.AvailablePlayerTweaks.Count > 0 && after.ActivePlayerTweaks.Count + after.PendingPlayerTweaks.Count == 0);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = !ok ? VerificationStatus.Failed : cleared ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = !ok ? "Could not locate match tweaks reset control." : cleared ? $"Reset match tweaks ({scope})." : "Check get_live_match_state before retrying.",
            ReadbackAfter = $"team={after.ActiveTeamTweaks.Count}, player={after.ActivePlayerTweaks.Count}, pending={after.PendingPlayerTweaks.Count + after.PendingTeamTweaks.Count}"
        };
    }

    private static bool TryExecuteMatchFlowActionOnMainThread(string action, string? currentPhase = null)
    {
        NativeGameFlow.DismissTutorialOverlayOnMainThread();

        // A match highlights/replay viewer is exited only through the native "离开比赛" (MatchExit) button.
        // Continue must never be used as a fallback for MatchReplay / NotMatchDay.
        var isReplayOrNotMatchDay =
            string.Equals(currentPhase, "MatchReplay", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(currentPhase, "NotMatchDay", StringComparison.OrdinalIgnoreCase);

        if (action == "leave_match")
        {
            try
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                    if (el.TryCast<SIButton>() is not { } btn) continue;
                    if (!MatchReplayRules.IsMatchExitButtonEvent(NativeGameFlow.DescribeButtonEvents(btn))) continue;
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
            catch { }
        }

        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);

                var match = action switch
                {
                    "quick_pick_lineup" => ev.Contains("EventFmxQuickPick", StringComparison.OrdinalIgnoreCase),
                    "pause" or "resume" => ev.Contains("MatchTogglePlayPause", StringComparison.OrdinalIgnoreCase) ||
                        (action == "resume" && currentPhase is "KickOffReady" or "PreMatchTeamTalk" &&
                         el.name == "continue-button" && !ev.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase) &&
                         !MatchKickoffRules.IsTransitionContinueLabel(NativeGameFlow.ReadButtonText(btn))),
                    "skip_replay" => ev.Contains("MatchSkipReplay", StringComparison.OrdinalIgnoreCase),
                    "submit_team" or "kick_off" or "proceed_stage" =>
                        el.name == "continue-button" && !ev.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase) &&
                        !MatchKickoffRules.IsTransitionContinueLabel(NativeGameFlow.ReadButtonText(btn)),
                    "leave_match" => !isReplayOrNotMatchDay &&
                        el.name == "continue-button" && !ev.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase),
                    _ => false
                };

                if (match)
                {
                    if (TryPressMatchButton(btn))
                        return true;
                }
            }
        }
        catch { }

        if (action is "submit_team" or "kick_off" or "proceed_stage")
            return NativeGameFlow.TryTriggerContinueOnMainThread();
        if (action == "leave_match" && !isReplayOrNotMatchDay)
            return NativeGameFlow.TryTriggerContinueOnMainThread();

        return false;
    }

    private static async Task<GameActionApplyResult?> CheckSelectionAsync(string action, string state, CancellationToken ct)
    {
        static GameActionApplyResult Reject(string message) =>
            new() { ObservedStatus = VerificationStatus.Rejected, Message = message };

        // The pre-match flow read already warmed the selection bindings on these two screens.
        if (state is not ("Tactics" or "SubmitTeam"))
        {
            await MainThreadDispatcher.RunAsync(() => GameStateReader.ReadPreMatchSelection(out _), ct);
            await Task.Delay(300, ct);
        }

        PreMatchSelection? original = null;
        int removed = -1;
        string? description = null;
        var result = await MainThreadDispatcher.RunAsync<GameActionApplyResult?>(() =>
        {
            var header = GameStateReader.CaptureLightHeaderOnMainThread();
            if (!header.CanApplyWrites || header.Match.IsDuringMatch || BindingAccess.TryReadString("continue.State") != state ||
                NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
                return Reject("比赛状态已变化，请回读 get_match_day_flow。");

            var lineup = GameStateReader.ReadPreMatchSelection(out _);
            if (lineup.Squad.Count == 0 || action != "quick_pick_lineup" && lineup.Slots.Count == 0)
                return Reject("尚未读到球队名单，请回读 get_squad 和 get_tactics。");
            var blocked = lineup.Blockers().ToList();
            if (action == "quick_pick_lineup" && lineup.UnsafeQuickPick)
                return Reject("队内有伤停或无资格球员，快速挑选可能将其选入并重写全队。已保留原阵容。" +
                    string.Join(" ", blocked.Select(x => PreMatchSelection.Describe(x.Slot, x.Player))) + PreMatchSelection.Repair);
            if (blocked.Count == 0) return null;

            var (slot, player) = blocked[0];
            description = PreMatchSelection.Describe(slot, player);
            if (!lineup.CanRemoveInjuredSub(action, slot, player))
                return Reject("未提交。" + description + PreMatchSelection.Repair);

            var bound = false;
            var path = GameStateReader.BindLineupSlot(slot, ref bound);
            if (BindingAccess.Interop is not { } interop ||
                BindingAccess.TryGetValue(path)?.Get()?.TryCast<SI.Interop.InteropReference>() is not { } tactic ||
                !int.TryParse(BindingAccess.TryReadOrBindString(path + ".PlayerFromTeamSelectionIndex.UniqueId", ref bound), out var currentId) ||
                currentId != player.PlayerId)
                return Reject("未能核对原生替补席位，未提交。" + description + PreMatchSelection.Repair);
            original = lineup;
            removed = slot;
            interop.SendEvent((uint)FM.GamePlugin.InteropEventIDs.EventFmxTeamSelectionClearPlayer, tactic, SI.Core.TypedValue.Create(slot));
            return null;
        }, ct);
        if (original is null) return result;

        // Never chain a lineup change and a submission. Verify the entire XI and remaining bench first.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await Task.Delay(250, ct);
            var after = await MainThreadDispatcher.RunAsync(() => GameStateReader.ReadPreMatchSelection(out _), ct);
            if (original.OnlyRemoved(removed, after.Slots))
                return Reject("未提交阵容。" + description + "已单独移出并核对其余球员。回读 get_tactics 后可重新提交。如需补选，" + PreMatchSelection.Repair)
                    with { Submitted = true, ChangedSlot = removed, TeamSubmitted = false, NextAction = "get_tactics" };
        }
        return new GameActionApplyResult
        {
            TeamSubmitted = false, NextAction = "get_tactics",
            Submitted = true, ObservedStatus = VerificationStatus.Unverified,
            Message = "未提交阵容，无法核实移出结果。" + description + "先回读 get_tactics 和 get_match_day_flow，勿重复操作。"
        };
    }

    private static bool TryPressMatchButton(SIButton btn)
    {
        try { btn.SimulateButtonClick(false); return true; } catch { }
        try { btn.SimulateButtonClick(true); return true; } catch { }
        try
        {
            if (btn.Events is { Count: > 0 } evs && BindingAccess.UiEvents is { } q)
            {
                q.QueueEvents(evs);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static MatchPlaybackSettingsSnapshot ReadPlaybackSettingsOnMainThread()
    {
        try
        {
            var prefs = MatchPreferences.Instance;
            if (prefs is not null)
            {
                var animOff = prefs.IsCurrentHighlightModeCommentaryOnly() || prefs.IsSelectedHighlightModeCommentaryOnly();
                var modeData = prefs.GetCurrentHighlightModeData() ?? prefs.GetHighlightMode(prefs.MatchHighlightModeIndex);
                var modeName = modeData?.Name ?? string.Empty;
                var normalizedMode = NormalizeHighlightModeName(modeName, animOff, modeData?.IsFullHighlightMode == true);

                var showReplays = prefs.MatchShowReplays;
                var showOppReplays = prefs.MatchShowOppositionReplays;
                var replaysMode = !showReplays ? "off" : (showOppReplays ? "all" : "goals");

                var hlMode = animOff ? MatchPlaybackMode.CommentaryHighlight : MatchPlaybackMode.Highlight;
                var hlIdx = prefs.GetPlaybackModeSpeedIndex(hlMode);
                var btIdx = prefs.GetPlaybackModeSpeedIndex(MatchPlaybackMode.BetweenHighlightsFast);

                return new MatchPlaybackSettingsSnapshot
                {
                    HighlightMode = normalizedMode,
                    AnimationsDisabled = animOff,
                    ReplaysMode = replaysMode,
                    MatchSpeed = $"{hlIdx} ({prefs.LiveMatchSpeedDuringHighlights:0.##}x)",
                    BetweenHighlightsSpeed = $"{btIdx} ({prefs.MatchSpeedBetweenHighlights:0.##}x)"
                };
            }
        }
        catch { }

        var highlightRaw = BindingAccess.TryReadString("settings.MatchHighlightMode") ?? string.Empty;
        var fallbackAnimOff = highlightRaw.Contains("Commentary", StringComparison.OrdinalIgnoreCase) ||
                              highlightRaw.Contains("解说", StringComparison.OrdinalIgnoreCase) ||
                              highlightRaw == "0";
        return new MatchPlaybackSettingsSnapshot
        {
            HighlightMode = fallbackAnimOff ? "commentary_only" : (string.IsNullOrWhiteSpace(highlightRaw) ? "unknown" : highlightRaw),
            AnimationsDisabled = fallbackAnimOff,
            ReplaysMode = string.Equals(BindingAccess.TryReadString("settings.MatchDynamicHighlightMode"), "False", StringComparison.OrdinalIgnoreCase) ? "off" : "default",
            MatchSpeed = BindingAccess.TryReadString("settings.LiveMatchSpeedDuringHighlights") ?? BindingAccess.TryReadString("settings.LiveMatchSpeedDuringHighlightsIndex"),
            BetweenHighlightsSpeed = BindingAccess.TryReadString("settings.MatchSpeedBetweenHighlights") ?? BindingAccess.TryReadString("settings.MatchSpeedBetweenHighlightsIndex")
        };
    }

    private static string NormalizeHighlightModeName(string rawName, bool commentaryOnly, bool isFull)
    {
        if (commentaryOnly || rawName.Contains("Commentary", StringComparison.OrdinalIgnoreCase)) return "commentary_only";
        if (isFull || rawName.Contains("Full", StringComparison.OrdinalIgnoreCase)) return "full";
        if (rawName.Contains("Comprehensive", StringComparison.OrdinalIgnoreCase)) return "comprehensive";
        if (rawName.Contains("Extended", StringComparison.OrdinalIgnoreCase)) return "extended";
        if (rawName.Contains("Key", StringComparison.OrdinalIgnoreCase)) return "key";
        return string.IsNullOrWhiteSpace(rawName) ? "unknown" : rawName;
    }

    private static bool TryApplyPlaybackViaMatchPreferencesOnMainThread(
        string? highlightMode, string? replays, int? matchSpeed, int? betweenSpeed, out string summary)
    {
        var applied = new List<string>();
        try
        {
            var prefs = MatchPreferences.Instance;
            if (prefs is null)
            {
                summary = string.Empty;
                return false;
            }

            if (!string.IsNullOrWhiteSpace(highlightMode))
            {
                var targetIndex = ResolveHighlightModeIndex(prefs, highlightMode);
                if (targetIndex >= 0)
                {
                    prefs.MatchDynamicHighlightMode = false;
                    prefs.SetHighlightMode(targetIndex, false);
                    if (prefs.MatchHighlightModeIndex != targetIndex)
                        prefs.MatchHighlightModeIndex = targetIndex;
                    applied.Add($"highlightMode={highlightMode} (idx={targetIndex})");
                }
            }

            if (!string.IsNullOrWhiteSpace(replays))
            {
                var norm = replays.Trim().ToLowerInvariant();
                if (norm == "off")
                {
                    prefs.MatchShowReplays = false;
                    prefs.MatchShowOppositionReplays = false;
                    prefs.SendReplayPreferences();
                    applied.Add("replays=off");
                }
                else if (norm is "goals" or "all")
                {
                    prefs.MatchShowReplays = true;
                    prefs.MatchShowOppositionReplays = norm == "all";
                    prefs.SendReplayPreferences();
                    applied.Add($"replays={norm}");
                }
            }

            if (matchSpeed.HasValue)
            {
                var mode = prefs.IsCurrentHighlightModeCommentaryOnly() || prefs.IsSelectedHighlightModeCommentaryOnly()
                    ? MatchPlaybackMode.CommentaryHighlight
                    : MatchPlaybackMode.Highlight;
                var speedValue = ResolveSpeedValue(prefs, mode, matchSpeed.Value, 10);
                prefs.LiveMatchSpeedDuringHighlights = speedValue;
                applied.Add($"matchSpeed={matchSpeed.Value} ({speedValue:0.##}x)");
            }

            if (betweenSpeed.HasValue)
            {
                var speedValue = ResolveSpeedValue(prefs, MatchPlaybackMode.BetweenHighlightsFast, betweenSpeed.Value, 5);
                prefs.MatchSpeedBetweenHighlights = speedValue;
                applied.Add($"betweenHighlightsSpeed={betweenSpeed.Value} ({speedValue:0.##}x)");
            }
        }
        catch { }

        summary = string.Join(", ", applied);
        return applied.Count > 0;
    }

    private static int ResolveHighlightModeIndex(MatchPreferences prefs, string highlightMode)
    {
        var norm = highlightMode.Trim().ToLowerInvariant();
        var modes = prefs.MatchHighlightModes;
        if (modes is not null && modes.Count > 0)
        {
            for (var i = 0; i < modes.Count; i++)
            {
                var m = modes[i];
                if (m is null) continue;
                var name = m.Name ?? string.Empty;
                var matched = norm switch
                {
                    "commentary_only" => m.CommentaryOnly || prefs.IsHighlightModeCommentaryOnly(i) || name.Contains("Commentary", StringComparison.OrdinalIgnoreCase),
                    "key" => name.Contains("Key", StringComparison.OrdinalIgnoreCase),
                    "extended" => name.Contains("Extended", StringComparison.OrdinalIgnoreCase),
                    "comprehensive" => name.Contains("Comprehensive", StringComparison.OrdinalIgnoreCase),
                    "full" => m.IsFullHighlightMode || name.Contains("Full", StringComparison.OrdinalIgnoreCase),
                    _ => false
                };
                if (matched) return i;
            }
        }

        if (norm == "full")
        {
            var fullIdx = prefs.FindFullHighlightModeIndex();
            if (fullIdx >= 0) return fullIdx;
        }

        return norm switch
        {
            "commentary_only" => 0,
            "key" => 1,
            "extended" => 2,
            "comprehensive" => 3,
            "full" => 4,
            _ => -1
        };
    }

    private static float ResolveSpeedValue(MatchPreferences prefs, MatchPlaybackMode mode, int requested, int maxRequested)
    {
        var clamped = Math.Clamp(requested, 0, maxRequested);
        try
        {
            var settings = prefs.GetDefaultSettings(mode, false);
            var values = settings.SpeedValues;
            if (values is not null && values.Length > 0)
            {
                var idx = maxRequested > 0
                    ? Math.Clamp((int)Math.Round(clamped * (values.Length - 1) / (double)maxRequested), 0, values.Length - 1)
                    : 0;
                return values[idx];
            }
        }
        catch { }

        return clamped;
    }

    private static bool TryApplyPlaybackSettingsOnMainThread(
        string? highlightMode, string? replays, int? matchSpeed, int? betweenSpeed, out string summary)
    {
        var applied = new List<string>();
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;

                // Radio group for settings.MatchHighlightMode (Commentary Only disables 3D/2D match animations)
                if (!string.IsNullOrWhiteSpace(highlightMode) && el.TryCast<SIRadioGroup>() is { } rg)
                {
                    var key = ResolveBindingKeyPath(rg.m_selectionKey);
                    if (key.Contains("MatchHighlightMode", StringComparison.OrdinalIgnoreCase))
                    {
                        var targetIndex = highlightMode.ToLowerInvariant() switch
                        {
                            "commentary_only" => 0,
                            "key" => 1,
                            "extended" => 2,
                            "comprehensive" => 3,
                            "full" => 4,
                            _ => -1
                        };
                        if (targetIndex >= 0 && rg.m_radioButtons is not null && targetIndex < rg.m_radioButtons.Count)
                        {
                            rg.m_radioButtons[targetIndex]?.TryCast<SIRadioButton>()?.OnClickedOrSubmitted();
                            applied.Add($"highlightMode={highlightMode}");
                        }
                    }
                }

                // Dropdown fallback for highlight mode or replay mode in Preferences
                if ((!string.IsNullOrWhiteSpace(highlightMode) || !string.IsNullOrWhiteSpace(replays)) && el.TryCast<SIDropdown>() is { } dd)
                {
                    var key = ReadDropdownBindingPath(dd);
                    if (!string.IsNullOrWhiteSpace(highlightMode) && key.Contains("MatchHighlightMode", StringComparison.OrdinalIgnoreCase))
                    {
                        var targetIndex = highlightMode.ToLowerInvariant() switch
                        {
                            "commentary_only" => 0,
                            "key" => 1,
                            "extended" => 2,
                            "comprehensive" => 3,
                            "full" => 4,
                            _ => -1
                        };
                        if (targetIndex >= 0 && dd.m_choices is not null && targetIndex < dd.m_choices.Count)
                        {
                            dd.OnSelectionChangedInternal(targetIndex);
                            if (dd.SelectionEvents is not null) BindingAccess.UiEvents?.QueueEvents(dd.SelectionEvents);
                            applied.Add($"highlightMode={highlightMode}");
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(replays) &&
                             (key.Contains("Replay", StringComparison.OrdinalIgnoreCase) || key.Contains("ShowReplays", StringComparison.OrdinalIgnoreCase)))
                    {
                        var targetIndex = replays.Equals("off", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                        if (dd.m_choices is not null && targetIndex < dd.m_choices.Count)
                        {
                            dd.OnSelectionChangedInternal(targetIndex);
                            if (dd.SelectionEvents is not null) BindingAccess.UiEvents?.QueueEvents(dd.SelectionEvents);
                            applied.Add($"replays={replays}");
                        }
                    }
                }

                // Checkbox for dynamic highlights / replays
                if (!string.IsNullOrWhiteSpace(replays) && el.TryCast<SICheckBox>() is { } cb)
                {
                    var key = ResolveBindingKeyPath(cb.m_valueKey);
                    if (key.Contains("MatchDynamicHighlightMode", StringComparison.OrdinalIgnoreCase) ||
                        key.Contains("ShowReplays", StringComparison.OrdinalIgnoreCase))
                    {
                        var wantOn = replays != "off";
                        if (cb.value != wantOn) cb.SimulateCheckboxClick();
                        applied.Add($"replays={replays}");
                    }
                }

                // Sliders for highlight speed and between-highlights speed
                if ((matchSpeed.HasValue || betweenSpeed.HasValue) && el.TryCast<SISlider>() is { } sl)
                {
                    var key = ResolveBindingKeyPath(sl.m_bindingKey);
                    if (matchSpeed.HasValue && key.Contains("LiveMatchSpeedDuringHighlightsIndex", StringComparison.OrdinalIgnoreCase))
                    {
                        sl.value = Math.Clamp(matchSpeed.Value, 0, 10);
                        applied.Add($"matchSpeed={matchSpeed.Value}");
                    }
                    else if (betweenSpeed.HasValue && key.Contains("MatchSpeedBetweenHighlightsIndex", StringComparison.OrdinalIgnoreCase))
                    {
                        sl.value = Math.Clamp(betweenSpeed.Value, 0, 5);
                        applied.Add($"betweenHighlightsSpeed={betweenSpeed.Value}");
                    }
                }
            }
        }
        catch { }

        summary = string.Join(", ", applied);
        return applied.Count > 0;
    }

    private static string ReadDropdownBindingPath(SIDropdown dd)
    {
        try
        {
            var direct = dd.SelectionValueBinding?.Path;
            if (!string.IsNullOrWhiteSpace(direct)) return direct;
        }
        catch { }
        var resolved = ResolveBindingKeyPath(dd.m_selectionValueBindingKey);
        return !string.IsNullOrWhiteSpace(resolved) ? resolved : (dd.name ?? string.Empty);
    }

    private static string ResolveBindingKeyPath(Bindings.Key key)
    {
        try
        {
            var b = BindingAccess.Bindings;
            if (b is null) return string.Empty;
            var node = b.GetNode(ref key);
            if (node is null) return string.Empty;
            var parts = new List<string>();
            for (var cur = node; cur is not null && parts.Count < 12; cur = cur.Parent)
            {
                if (!string.IsNullOrWhiteSpace(cur.Name))
                    parts.Add(cur.Name);
            }
            parts.Reverse();
            return string.Join(".", parts);
        }
        catch { return string.Empty; }
    }

    private static bool TryExpandPreferencesViewAllOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var label = NativeGameFlow.ReadButtonText(btn);
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                if (!ev.Contains("SetDatastoreValue", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(label, "查看全部", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(label, "View All", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(label, "All", StringComparison.OrdinalIgnoreCase))
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static bool TrySelectPreferencesMatchTabOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var label = NativeGameFlow.ReadButtonText(btn);
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                if (ev.Contains("ContinueGame", StringComparison.OrdinalIgnoreCase)) continue;
                if (el.name is not null && el.name.Contains("layout-tile", StringComparison.OrdinalIgnoreCase)) continue;

                var isTabLike = ev.Contains("SetDatastoreValue", StringComparison.OrdinalIgnoreCase) ||
                                ev.Contains("Subtab", StringComparison.OrdinalIgnoreCase) ||
                                ev.Contains("OpenPanel", StringComparison.OrdinalIgnoreCase);

                if (string.Equals(label, "比赛", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(label, "Match", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(label, "比赛画面", StringComparison.OrdinalIgnoreCase) ||
                    (isTabLike &&
                     (label.StartsWith("比赛", StringComparison.OrdinalIgnoreCase) ||
                      label.StartsWith("Match", StringComparison.OrdinalIgnoreCase) ||
                      label.StartsWith("详细", StringComparison.OrdinalIgnoreCase) ||
                      label.StartsWith("Detailed", StringComparison.OrdinalIgnoreCase))))
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static void TryOpenMatchSettingsOrPreferencesOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                if (ev.Contains("OpenPanel", StringComparison.OrdinalIgnoreCase) &&
                    el.parent?.name == "settings")
                {
                    btn.SimulateButtonClick(true);
                    return;
                }
            }
            NativeClubAndTransfers.TriggerFmMenuOptionOnMainThread("Preferences");
        }
        catch { }
    }

    private static void TryConfirmPreferencesOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                if (ev.Contains("PreferencesConfirmChanges", StringComparison.OrdinalIgnoreCase) ||
                    ev.Contains("PanelHistoryClose", StringComparison.OrdinalIgnoreCase))
                {
                    btn.SimulateButtonClick(false);
                    return;
                }
            }
        }
        catch { }
    }

    private static bool TryHandleDugoutOnMainThread(string action, int cardIndex)
    {
        try
        {
            // First click the dugout timeline card if a specific card button is visible
            var cards = new List<SIButton>();
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                if (el.name == "DoItDugoutEvent" && action == "apply")
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
                if (el.name is not null && DugoutEventRegex.IsMatch(el.name))
                    cards.Add(btn);
            }
            if (cardIndex >= 0 && cardIndex < cards.Count)
                cards[cardIndex].SimulateButtonClick(false);

            var wantEvent = action == "apply" ? "DugoutAdviceAccept" : "MatchDugoutDismiss";
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                if (NativeGameFlow.DescribeButtonEvents(btn).Contains(wantEvent, StringComparison.OrdinalIgnoreCase))
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static void TryOpenTweaksPopupOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.name == "tweaks-button" && NativeUiTableHelper.IsShown(el) && el.enabledInHierarchy)
                {
                    el.TryCast<SIButton>()?.SimulateButtonClick(false);
                    return;
                }
            }
        }
        catch { }
    }

    private static bool TryTriggerResetTweaksOnMainThread(int scopeIndex)
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIDropdown>() is not { } dd) continue;
                var key = ReadDropdownBindingPath(dd);
                if (!key.Contains("resetscope", StringComparison.OrdinalIgnoreCase)) continue;
                dd.OnSelectionChangedInternal(scopeIndex);
                if (dd.SelectionEvents is not null) BindingAccess.UiEvents?.QueueEvents(dd.SelectionEvents);
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>True when the native "离开比赛" button (MatchExitEventContext) is shown and enabled.</summary>
    internal static bool HasMatchExitButtonOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.TryCast<SIButton>() is not { } btn || !btn.enabledInHierarchy) continue;
                if (MatchReplayRules.IsMatchExitButtonEvent(NativeGameFlow.DescribeButtonEvents(btn)) &&
                    NativeUiTableHelper.IsShown(btn))
                    return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>True when the 3D match highlights/replay viewer is open (not a live match, leave-match button visible).</summary>
    internal static bool IsMatchReplayOpenOnMainThread() =>
        !GameStateReader.CaptureLightHeaderOnMainThread().Match.IsDuringMatch && HasMatchExitButtonOnMainThread();

    private static bool HasCloseTacticalPanelButtonOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                if (NativeGameFlow.DescribeButtonEvents(btn).Contains("MatchCloseTacticalPanel", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static async Task<GameActionApplyResult> ExecuteClosePanelAsync(
        ActionStep step, MatchDayFlowSnapshot before, CancellationToken ct)
    {
        if (!before.IsPanelOpen)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Applied,
                Message = $"No in-match panel is open (phase={before.Phase}); the pause state was not touched (paused={before.IsPaused}).",
                ReadbackBefore = DescribePanelState(before),
                ReadbackAfter = DescribePanelState(before)
            };
        }

        var (result, _) = await ClosePanelAndVerifyAsync(step, before, ct);
        return result;
    }

    private static async Task<(GameActionApplyResult Result, MatchDayFlowSnapshot After)> ClosePanelAndVerifyAsync(
        ActionStep step, MatchDayFlowSnapshot before, CancellationToken ct)
    {
        var confirmChanges = !string.Equals(
            step.Parameters.GetValueOrDefault("confirmChanges", bool.TrueString),
            bool.FalseString,
            StringComparison.OrdinalIgnoreCase);
        var closed = await MainThreadDispatcher.RunAsync(
            () => GameMatchPlayback.TryCloseInMatchTacticsOverlay(confirmChanges), ct);
        if (!closed)
        {
            return (new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Message = $"Could not close the in-match tactics overlay (panel={before.PanelKind}, confirmChanges={confirmChanges}).",
                ReadbackBefore = DescribePanelState(before),
                ReadbackAfter = DescribePanelState(before)
            }, before);
        }

        await Task.Delay(650, ct);
        var after = await MainThreadDispatcher.RunAsync(ReadMatchDayFlowOnMainThread, ct);
        if (after.ActiveDialog is { IsOpen: true } dialog)
        {
            return (new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Rejected,
                Message = MatchInjuryRules.BuildClosePanelDialogMessage(
                    confirmChanges, after.IsPanelOpen, dialog.Title, dialog.Body, after.InjuryStopPlayer),
                ReadbackBefore = DescribePanelState(before),
                ReadbackAfter = DescribePanelState(after)
            }, after);
        }

        if (after.IsPanelOpen)
        {
            return (new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Unverified,
                Message = $"Submitted the panel close (confirmChanges={confirmChanges}), but the in-match tactics overlay is still open.",
                ReadbackBefore = DescribePanelState(before),
                ReadbackAfter = DescribePanelState(after)
            }, after);
        }

        return (new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Applied,
            Message = $"Closed the in-match tactics overlay (confirmChanges={confirmChanges}); no dialog is open and the pause state was not touched (paused={after.IsPaused}).",
            ReadbackBefore = DescribePanelState(before),
            ReadbackAfter = DescribePanelState(after)
        }, after);
    }

    private static string DescribePanelState(MatchDayFlowSnapshot flow) =>
        $"{flow.Phase} (paused={flow.IsPaused}, panel={(flow.IsPanelOpen ? flow.PanelKind : "None")}, dialog={(flow.ActiveDialog is { IsOpen: true } open ? open.Title : "none")})";

    private static void AddUnique(List<string> list, string item)
    {
        if (!list.Contains(item, StringComparer.OrdinalIgnoreCase))
            list.Add(item);
    }
}
