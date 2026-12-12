using System.Diagnostics;
using FM.Match;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using SI.MatchTypes;
using UnityEngine;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Low-overhead in-process match event watcher running on Unity's main thread (~250ms tick).
/// Captures score changes, cards, injuries, fatigue drops, dugout advice, phase transitions,
/// forced tactics panel / modal dialogs, and unexpected pauses, and wakes MCP wait_for_match_event
/// callers immediately (with optional instant auto-pause).
/// </summary>
internal static class LiveMatchEventWatcher
{
    private const int MaxJournalEntries = 200;
    private static readonly long SampleIntervalTicks = Stopwatch.Frequency / 4;
    private const float LineupSampleIntervalSeconds = 1.0f;
    private const float LineupDiscoverRetrySeconds = 3.0f;

    private static readonly object Gate = new();
    private static readonly List<LiveMatchEventRecord> Journal = new(MaxJournalEntries + 8);
    private static readonly List<TaskCompletionSource<bool>> Waiters = new();
    private static long _nextSeq;

    // Main-thread sampling state
    private static long _nextSampleTicks;
    private static float _lastLineupSampleTime = -10f;
    private static float _lastLineupDiscoverTime = -10f;
    private static float _ignorePauseUntilTime = -10f;
    private static int _fatigueThreshold = 68;
    private static int _fatigueMinMinute = 55;

    private static string _activeMatchId = string.Empty;
    private static bool _wasDuringMatch;
    private static int _lastHomeScore;
    private static int _lastAwayScore;
    private static int _lastMinute;
    private static string _lastPeriod = string.Empty;
    private static bool _lastIsPaused;
    private static bool _lastInTacticalChanges;
    private static bool _lastDialogOpen;
    private static string _lastDugoutHint = string.Empty;
    private static int _lastCommentaryIndex = -1;

    private static List<PlayerSnapshot> _cachedSquad = new();
    private static SortedDictionary<int, string> _cachedLineupPaths = new();
    private static readonly HashSet<int> SeenInjuredPlayers = new();
    private static readonly HashSet<int> SeenYellowPlayers = new();
    private static readonly HashSet<int> SeenRedPlayers = new();
    private static readonly Dictionary<int, int> LastFatigueAlertMinuteByPlayer = new();
    private static readonly HashSet<string> SeenCardKeys = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> SeenVisibleInjuryKeys = new(StringComparer.Ordinal);
    private static readonly HashSet<string> SeenVisibleRedKeys = new(StringComparer.Ordinal);
    private static readonly HashSet<string> SeenInjuryDialogKeys = new(StringComparer.Ordinal);
    private static readonly DialogReopenTracker DialogReopens = new();
    private static DialogIdentity? _lastOpenDialog;

    /// <summary>Called from MainThreadDispatcher.Update() every frame; throttled internally.</summary>
    public static void TickOnMainThread()
    {
        var ticks = Stopwatch.GetTimestamp();
        if (ticks < _nextSampleTicks) return;
        _nextSampleTicks = ticks + SampleIntervalTicks;

        try
        {
            SampleOnMainThread(Time.unscaledTime);
        }
        catch
        {
            // Never disturb FM27's main loop.
        }
    }

    public static MatchEventsQueryResult QueryEvents(long sinceSeq, int limit)
    {
        var capped = Math.Clamp(limit, 1, 200);
        lock (Gate)
        {
            var items = Journal
                .Where(e => e.Seq > sinceSeq)
                .TakeLast(capped)
                .ToList();
            return new MatchEventsQueryResult
            {
                Ok = true,
                IsDuringMatch = _wasDuringMatch,
                MatchId = _activeMatchId,
                CursorSeq = _nextSeq,
                Events = items
            };
        }
    }

    public static async Task<WaitForMatchEventResult> WaitForEventAsync(WaitForMatchEventRequest request, CancellationToken ct)
    {
        var timeoutSeconds = Math.Clamp(request.TimeoutSeconds, 1, 45);
        var fatigueThreshold = Math.Clamp(request.FatigueThreshold, 40, 85);
        var fatigueMinMinute = Math.Clamp(request.FatigueMinMinute, 1, 120);
        var watchSet = MatchEventWatchKinds.ResolveWatchSet(request.WatchEvents);

        // Apply caller's fatigue parameters to watcher thresholds.
        _fatigueThreshold = fatigueThreshold;
        _fatigueMinMinute = fatigueMinMinute;

        // Force an immediate main-thread sample before deciding baseline / checking existing state.
        var (initialHeader, initialReadiness) = await MainThreadDispatcher.RunAsync(() =>
        {
            SampleOnMainThread(Time.unscaledTime);
            var header = GameStateReader.CaptureLightHeaderOnMainThread();
            var matchDay = header.Match.IsDuringMatch || header.ContinueFlowState == "Match";
            return (header, NativeMatchDayFlow.ReadReadinessOnMainThread(header, matchDay, null));
        }, ct);

        if (!initialHeader.Save.IsLoaded || !initialHeader.Match.IsDuringMatch)
        {
            long currentSeq;
            lock (Gate) currentSeq = _nextSeq;
            return new WaitForMatchEventResult
            {
                Ok = true,
                Triggered = false,
                Reason = "not_in_match",
                CursorSeq = currentSeq,
                IsDuringMatch = false,
                IsPaused = false,
                Note = "FM27 is not currently in a live match."
            };
        }

        var resumedBeforeWait = false;
        var expectedMatch = string.IsNullOrWhiteSpace(initialHeader.Match.MatchId)
            ? $"{initialHeader.Match.HomeTeam}_vs_{initialHeader.Match.AwayTeam}" : initialHeader.Match.MatchId;
        if (request.ResumeFirst && initialHeader.Match.IsPaused && (initialReadiness is "ActionRequired" or "ReadyPaused"))
        {
            var openDialog = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct);
            if (openDialog is not { IsOpen: true })
            {
                if (!await SameMatchAsync(expectedMatch, ct))
                    return new WaitForMatchEventResult { Ok = false, Reason = "match_changed" };
                var resumeStep = new ActionStep
                {
                    Kind = AssistantActionKind.ControlMatchFlow,
                    Title = "Resume match before wait_for_match_event",
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["action"] = "resume"
                    }
                };
                var resumeRes = await NativeMatchDayFlow.ExecuteControlMatchFlowAsync(resumeStep, ct);
                resumedBeforeWait = resumeRes.ObservedStatus == VerificationStatus.Applied;
                if (resumedBeforeWait)
                {
                    await MainThreadDispatcher.RunAsync(() =>
                    {
                        _lastIsPaused = false;
                        _ignorePauseUntilTime = Time.unscaledTime + 1.2f;
                    }, ct);
                }
            }
        }

        // Fast-return if the match is stuck on a stage break (KickOff/HalfTime/FullTime), modal dialog,
        // active conversation (e.g. TeamTalk), or forced tactics overlay instead of waiting until timeout.
        var (postResumeHeader, postResumeDialog, postResumeTactics, postResumeConv) = await MainThreadDispatcher.RunAsync(() =>
        {
            var h = GameStateReader.CaptureLightHeaderOnMainThread();
            var d = NativeGameFlow.ReadActiveDialogOnMainThread();
            var t = GameMatchPlayback.IsInTacticalChanges(GameMatchPlayback.GetActiveUi());
            var c = NativeInboxAndTalk.ReadActiveConversationOnMainThread();
            return (h, d, t, c);
        }, ct);

        long currentSeqSnapshot;
        lock (Gate) currentSeqSnapshot = _nextSeq;

        if (postResumeDialog is { IsOpen: true })
        {
            return await BuildFinalResultAsync(
                triggered: true,
                reason: "stage_break",
                events: new List<LiveMatchEventRecord>(),
                cursorSeq: currentSeqSnapshot,
                pausedByTrigger: false,
                resumedBeforeWait: resumedBeforeWait,
                includeLiveState: request.IncludeLiveState,
                note: $"Blocked by open modal dialog '{postResumeDialog.Title}'; call respond_dialog first.",
                ct);
        }

        if (postResumeConv.IsActive)
        {
            return await BuildFinalResultAsync(
                triggered: true,
                reason: "stage_break",
                events: new List<LiveMatchEventRecord>(),
                cursorSeq: currentSeqSnapshot,
                pausedByTrigger: false,
                resumedBeforeWait: resumedBeforeWait,
                includeLiveState: request.IncludeLiveState,
                note: $"Active match conversation ({postResumeConv.ConversationType}); handle via respond_conversation or control_match_flow(proceed_stage).",
                ct);
        }

        if (postResumeTactics)
        {
            return await BuildFinalResultAsync(
                triggered: true,
                reason: "stage_break",
                events: new List<LiveMatchEventRecord>(),
                cursorSeq: currentSeqSnapshot,
                pausedByTrigger: false,
                resumedBeforeWait: resumedBeforeWait,
                includeLiveState: request.IncludeLiveState,
                note: "In-match tactics overlay is open; call control_match_flow(resume/proceed_stage) to confirm and close it.",
                ct);
        }

        var isStageBreakPeriod = postResumeHeader.Match.Period.Contains("KickOff", StringComparison.OrdinalIgnoreCase) ||
                                 postResumeHeader.Match.Period.Contains("HalfTime", StringComparison.OrdinalIgnoreCase) ||
                                 postResumeHeader.Match.Period.Contains("FullTime", StringComparison.OrdinalIgnoreCase);
        var readiness = await MainThreadDispatcher.RunAsync(() => NativeMatchDayFlow.ReadReadinessOnMainThread(
            postResumeHeader, postResumeHeader.Match.IsDuringMatch, postResumeDialog), ct);
        if (readiness is "Loading" or "KickoffTransition")
            return await BuildFinalResultAsync(
                triggered: false, reason: "match_loading", events: new List<LiveMatchEventRecord>(),
                cursorSeq: currentSeqSnapshot, pausedByTrigger: false, resumedBeforeWait: resumedBeforeWait,
                includeLiveState: false, note: "Wait for the match with wait_for_state_change (until=match_ready).", ct);

        if (postResumeHeader.Match.IsPaused && isStageBreakPeriod)
        {
            return await BuildFinalResultAsync(
                triggered: true,
                reason: "stage_break",
                events: new List<LiveMatchEventRecord>(),
                cursorSeq: currentSeqSnapshot,
                pausedByTrigger: false,
                resumedBeforeWait: resumedBeforeWait,
                includeLiveState: request.IncludeLiveState,
                note: $"Match is paused at stage break ({postResumeHeader.Match.Period}); call control_match_flow(proceed_stage/kick_off/leave_match) before waiting.",
                ct);
        }

        var startMinute = postResumeHeader.Match.Minute;
        int? targetMinute = null;
        if (request.UntilMinute is > 0)
            targetMinute = request.UntilMinute.Value;
        if (request.MinuteInterval is > 0)
        {
            var intervalTarget = startMinute + request.MinuteInterval.Value;
            targetMinute = targetMinute.HasValue ? Math.Min(targetMinute.Value, intervalTarget) : intervalTarget;
        }

        long cursor;
        lock (Gate)
        {
            cursor = request.SinceSeq > 0 ? request.SinceSeq : _nextSeq;
        }

        var sw = Stopwatch.StartNew();
        while (true)
        {
            List<LiveMatchEventRecord> matched;
            bool stillDuringMatch;
            int currentMinute;
            string currentPeriod;
            string currentMatchId;
            long latestSeq;

            lock (Gate)
            {
                matched = Journal.Where(e => e.Seq > cursor && e.MatchId == expectedMatch && watchSet.Contains(e.Kind)).ToList();
                stillDuringMatch = _wasDuringMatch;
                currentMinute = _lastMinute;
                currentPeriod = _lastPeriod;
                currentMatchId = _activeMatchId;
                latestSeq = _nextSeq;
            }

            if (stillDuringMatch && currentMatchId != expectedMatch)
                return new WaitForMatchEventResult { Ok = false, Reason = "match_changed", MatchId = currentMatchId, CursorSeq = latestSeq };
            if (matched.Count > 0)
            {
                return await BuildTriggeredResultAsync(
                    "event",
                    matched,
                    latestSeq,
                    request,
                    resumedBeforeWait,
                    ct);
            }

            if (!stillDuringMatch)
            {
                return await BuildFinalResultAsync(
                    triggered: true,
                    reason: "match_ended",
                    events: new List<LiveMatchEventRecord>(),
                    cursorSeq: latestSeq,
                    pausedByTrigger: false,
                    resumedBeforeWait: resumedBeforeWait,
                    includeLiveState: false,
                    note: "The match ended or exited the live match screen.",
                    ct);
            }

            if (targetMinute.HasValue && currentMinute >= targetMinute.Value)
            {
                var checkpointEvent = AppendEvent(
                    matchId: currentMatchId,
                    minute: currentMinute,
                    period: currentPeriod,
                    kind: MatchEventWatchKinds.MinuteCheckpoint,
                    severity: "info",
                    team: string.Empty,
                    playerId: null,
                    playerName: null,
                    score: $"{_lastHomeScore}-{_lastAwayScore}",
                    summary: $"Reached target minute {currentMinute}' (target {targetMinute.Value}').");

                return await BuildTriggeredResultAsync(
                    "checkpoint",
                    new List<LiveMatchEventRecord> { checkpointEvent },
                    checkpointEvent.Seq,
                    request,
                    resumedBeforeWait,
                    ct);
            }

            var remaining = TimeSpan.FromSeconds(timeoutSeconds) - sw.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return await BuildFinalResultAsync(
                    triggered: false,
                    reason: "timeout",
                    events: new List<LiveMatchEventRecord>(),
                    cursorSeq: latestSeq,
                    pausedByTrigger: false,
                    resumedBeforeWait: resumedBeforeWait,
                    includeLiveState: request.IncludeLiveState,
                    note: $"No watched match event occurred within {timeoutSeconds}s; call wait_for_match_event again with since_seq={latestSeq}.",
                    ct);
            }

            var signal = RegisterWaiter(latestSeq);
            var waitSlice = remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1);
            try
            {
                await signal.Task.WaitAsync(waitSlice, ct);
            }
            catch (TimeoutException)
            {
                // Loop to re-check deadline / minute checkpoint.
            }
            finally { lock (Gate) Waiters.Remove(signal); }
        }
    }

    private static async Task<WaitForMatchEventResult> BuildTriggeredResultAsync(
        string reason,
        List<LiveMatchEventRecord> events,
        long cursorSeq,
        WaitForMatchEventRequest request,
        bool resumedBeforeWait,
        CancellationToken ct)
    {
        var pausedByTrigger = false;
        var shouldSkipAutoPause = events.Any(e =>
            e.Kind is MatchEventWatchKinds.FullTime
                or MatchEventWatchKinds.DialogOpened
                or MatchEventWatchKinds.TacticsPanelOpened
                or MatchEventWatchKinds.MatchPaused);

        if (request.AutoPauseOnEvent && !shouldSkipAutoPause)
        {
            pausedByTrigger = await TryAutoPauseNowAsync(events[^1].MatchId, ct);
        }

        return await BuildFinalResultAsync(
            triggered: true,
            reason: reason,
            events: events,
            cursorSeq: cursorSeq,
            pausedByTrigger: pausedByTrigger,
            resumedBeforeWait: resumedBeforeWait,
            includeLiveState: request.IncludeLiveState,
            note: null,
            ct);
    }

    private static bool SameMatch(string id)
    {
        var match = GameStateReader.CaptureLightHeaderOnMainThread().Match;
        return match.IsDuringMatch && id == (string.IsNullOrWhiteSpace(match.MatchId)
            ? $"{match.HomeTeam}_vs_{match.AwayTeam}" : match.MatchId);
    }

    private static Task<bool> SameMatchAsync(string id, CancellationToken ct) =>
        MainThreadDispatcher.RunAsync(() => SameMatch(id), ct);

    private static async Task<bool> TryAutoPauseNowAsync(string expectedMatch, CancellationToken ct)
    {
        try
        {
            var toggled = await MainThreadDispatcher.RunAsync(() =>
            {
                if (!SameMatch(expectedMatch)) return false;
                var ui = GameMatchPlayback.GetActiveUi();
                if (ui is null) return false;
                var playing = GameMatchPlayback.TryReadIsPlaying(ui);
                if (playing == false) return false; // already paused
                // Suppress self-induced match_paused event while auto-pausing on trigger.
                _lastIsPaused = true;
                _ignorePauseUntilTime = Time.unscaledTime + 1.5f;
                return GameMatchPlayback.TryTogglePlayPauseDirect(ui);
            }, ct);

            if (!toggled) return false;

            await Task.Delay(120, ct);
            var paused = await MainThreadDispatcher.RunAsync(() =>
            {
                var ui = GameMatchPlayback.GetActiveUi();
                var isPaused = GameMatchPlayback.TryReadIsPlaying(ui) == false;
                if (isPaused) _lastIsPaused = true;
                return isPaused;
            }, ct);

            if (paused) return true;

            if (!await SameMatchAsync(expectedMatch, ct)) return false;
            // Fallback via NativeMatchDayFlow if direct toggle didn't stick.
            var step = new ActionStep
            {
                Kind = AssistantActionKind.ControlMatchFlow,
                Title = "Auto-pause match on event trigger",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["action"] = "pause" }
            };
            var res = await NativeMatchDayFlow.ExecuteControlMatchFlowAsync(step, ct);
            var ok = res.ObservedStatus == VerificationStatus.Applied;
            if (ok)
            {
                await MainThreadDispatcher.RunAsync(() => _lastIsPaused = true, ct);
            }
            return ok;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<WaitForMatchEventResult> BuildFinalResultAsync(
        bool triggered,
        string reason,
        List<LiveMatchEventRecord> events,
        long cursorSeq,
        bool pausedByTrigger,
        bool resumedBeforeWait,
        bool includeLiveState,
        string? note,
        CancellationToken ct)
    {
        var (header, dialog, liveMatch) = await MainThreadDispatcher.RunAsync(() =>
        {
            var h = GameStateReader.CaptureLightHeaderOnMainThread();
            var d = NativeGameFlow.ReadActiveDialogOnMainThread();
            MatchSnapshot? m = null;
            if (includeLiveState && h.Match.IsDuringMatch)
            {
                m = GameStateReader.CaptureViewOnMainThread(SnapshotView.Match, out _).Match;
            }
            return (h, d, m);
        }, ct);

        var match = liveMatch ?? header.Match;
        var scoreText = match.IsDuringMatch && (!string.IsNullOrWhiteSpace(match.HomeTeam) || !string.IsNullOrWhiteSpace(match.AwayTeam))
            ? $"{match.HomeTeam} {match.HomeScore}-{match.AwayScore} {match.AwayTeam}"
            : string.Empty;

        return new WaitForMatchEventResult
        {
            Ok = true,
            Triggered = triggered,
            Reason = reason,
            CursorSeq = cursorSeq,
            PausedByTrigger = pausedByTrigger,
            ResumedBeforeWait = resumedBeforeWait,
            IsDuringMatch = match.IsDuringMatch,
            IsPaused = match.IsPaused,
            MatchId = match.MatchId,
            Period = match.Period,
            Minute = match.Minute,
            Score = scoreText,
            Events = events,
            ActiveDialog = dialog is { IsOpen: true } ? dialog : null,
            LiveMatch = liveMatch,
            Note = note
        };
    }

    private static void SampleOnMainThread(float now)
    {
        var header = GameStateReader.ReadMatchWatcherState(KickoffPauseGuard.IsArmed);
        if (header is null || !header.Match.IsDuringMatch)
        {
            if (header is not null) KickoffPauseGuard.Sample(header, null, false);
            if (_wasDuringMatch)
            {
                _wasDuringMatch = false;
                SignalWaiters();
            }
            return;
        }

        var match = header.Match;
        var nativeUi = GameMatchPlayback.GetActiveUi();
        var matchId = string.IsNullOrWhiteSpace(match.MatchId) ? $"{match.HomeTeam}_vs_{match.AwayTeam}" : match.MatchId;
        var scoreText = $"{match.HomeTeam} {match.HomeScore}-{match.AwayScore} {match.AwayTeam}";
        var inTacticalChanges = GameMatchPlayback.IsInTacticalChanges(nativeUi);
        var dialog = NativeGameFlow.ReadActiveDialogOnMainThread();
        KickoffPauseGuard.Sample(header, nativeUi, dialog?.IsOpen == true || inTacticalChanges);
        var dialogOpen = dialog is { IsOpen: true };
        var dugoutHint = match.DugoutHint ?? string.Empty;

        if (!_wasDuringMatch || !string.Equals(_activeMatchId, matchId, StringComparison.OrdinalIgnoreCase))
        {
            ResetMatchBaseline(matchId, match, inTacticalChanges, dialogOpen, dugoutHint, nativeUi);
            return;
        }

        var changed = false;

        // 1. Score change (Goal)
        if (match.HomeScore != _lastHomeScore || match.AwayScore != _lastAwayScore)
        {
            var scoringTeam = match.HomeScore > _lastHomeScore ? match.HomeTeam
                : match.AwayScore > _lastAwayScore ? match.AwayTeam
                : string.Empty;
            var isHumanGoal = (scoringTeam == match.HomeTeam && match.HumanIsHome) ||
                              (scoringTeam == match.AwayTeam && !match.HumanIsHome);
            var label = string.IsNullOrEmpty(scoringTeam)
                ? $"Score changed {_lastHomeScore}-{_lastAwayScore} -> {match.HomeScore}-{match.AwayScore}"
                : isHumanGoal
                    ? $"GOAL FOR {scoringTeam}! {scoreText} ({match.Minute}')"
                    : $"GOAL CONCEDED to {scoringTeam}! {scoreText} ({match.Minute}')";
            AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.Goal, "critical",
                scoringTeam, null, null, scoreText, label);
            _lastHomeScore = match.HomeScore;
            _lastAwayScore = match.AwayScore;
            changed = true;
        }

        // 2. Period / Phase change (HalfTime, FullTime, ExtraTime, Penalties, SecondHalf)
        if (!string.Equals(match.Period, _lastPeriod, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(match.Period))
        {
            var kind = match.Period.Contains("HalfTime", StringComparison.OrdinalIgnoreCase)
                ? MatchEventWatchKinds.HalfTime
                : match.Period.Contains("FullTime", StringComparison.OrdinalIgnoreCase)
                    ? MatchEventWatchKinds.FullTime
                    : MatchEventWatchKinds.PhaseChange;
            var severity = kind is MatchEventWatchKinds.HalfTime or MatchEventWatchKinds.FullTime ? "critical" : "info";
            AppendEvent(matchId, match.Minute, match.Period, kind, severity,
                string.Empty, null, null, scoreText,
                $"Match phase changed: {_lastPeriod} -> {match.Period} ({match.Minute}', {scoreText})");
            _lastPeriod = match.Period;
            changed = true;
        }

        // 3. Modal dialog opened / reopened, plus injury dialogs decided from the dialog body
        if (dialogOpen)
        {
            var identity = DialogIdentity.From(dialog);
            if (!_lastDialogOpen)
            {
                var reopened = _lastOpenDialog is not null && identity.Matches(_lastOpenDialog);
                var transition = reopened ? DialogTransition.ReopenedSame
                    : _lastOpenDialog is null ? DialogTransition.Closed : DialogTransition.ReplacedByOther;
                var reopenCount = DialogReopens.Record(identity, transition);
                AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.DialogOpened, "critical",
                    string.Empty, null, null, scoreText,
                    $"Modal dialog opened: {dialog!.Title} — {dialog.Body}".Trim());
                if (reopened)
                {
                    AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.DialogReopened,
                        DialogReopens.RequiresInGameAction(reopenCount) ? "critical" : "warning",
                        string.Empty, null, null, scoreText,
                        $"Modal dialog '{dialog!.Title}' reopened after being answered (count={reopenCount}); it needs an in-game action.");
                }

                changed = true;
            }

            if (SeenInjuryDialogKeys.Add(identity.Key) &&
                (VisibleMatchReadback.IsInjuryText(dialog!.Body) || VisibleMatchReadback.IsInjuryText(dialog.Title)))
            {
                AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.InjuryDialog, "critical",
                    string.Empty, null, null, scoreText,
                    $"Injury dialog open: {dialog.Title} — {dialog.Body}".Trim());
                changed = true;
            }

            _lastOpenDialog = identity;
        }
        _lastDialogOpen = dialogOpen;

        // 4. Forced in-match tactics overlay opened
        if (inTacticalChanges && !_lastInTacticalChanges)
        {
            AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.TacticsPanelOpened, "warning",
                string.Empty, null, null, scoreText,
                $"In-match tactics panel opened at {match.Minute}' (requires confirm/close before match resumes).");
            changed = true;
        }
        _lastInTacticalChanges = inTacticalChanges;

        // 5. Unexpected pause (e.g. injury stop / user pause / engine pause)
        if (match.IsPaused && !_lastIsPaused && now >= _ignorePauseUntilTime && !dialogOpen && !inTacticalChanges)
        {
            AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.MatchPaused, "warning",
                string.Empty, null, null, scoreText,
                $"Match paused at {match.Minute}' ({match.Period}, {scoreText}).");
            changed = true;
        }
        _lastIsPaused = match.IsPaused;

        // 6. Dugout advice update (recorded in journal; only wakes callers who explicitly watch dugout_advice)
        if (!string.IsNullOrEmpty(dugoutHint) && !string.Equals(dugoutHint, _lastDugoutHint, StringComparison.Ordinal))
        {
            AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.DugoutAdvice, "info",
                string.Empty, null, null, scoreText,
                $"Dugout advice at {match.Minute}': {dugoutHint}");
            _lastDugoutHint = dugoutHint;
            changed = true;
        }

        // 7. Incremental CommentaryEvents scan for Yellow/Red cards (O(new events))
        if (ScanNewCommentaryCards(nativeUi?.m_currentMatchFrame, matchId, match, scoreText))
            changed = true;

        // 8. Low-cost cached 11-player lineup scan (1 Hz) for injuries, fatigue, and card backup
        if (now - _lastLineupSampleTime >= LineupSampleIntervalSeconds)
        {
            _lastLineupSampleTime = now;
            if (SampleCachedLineup(now, matchId, match, scoreText))
                changed = true;
        }

        if (match.Minute != _lastMinute)
        {
            _lastMinute = match.Minute;
            changed = true;
        }

        if (changed)
            SignalWaiters();
    }

    private static void ResetMatchBaseline(
        string matchId,
        MatchSnapshot match,
        bool inTacticalChanges,
        bool dialogOpen,
        string dugoutHint,
        FMMatchUIComponent? nativeUi)
    {
        lock (Gate)
        {
            _activeMatchId = matchId;
            _wasDuringMatch = true;
            _lastHomeScore = match.HomeScore;
            _lastAwayScore = match.AwayScore;
            _lastMinute = match.Minute;
            _lastPeriod = match.Period;
            _lastIsPaused = match.IsPaused;
            _lastInTacticalChanges = inTacticalChanges;
            _lastDialogOpen = dialogOpen;
            _lastDugoutHint = dugoutHint;
        }

        _cachedSquad = GameStateReader.ReadSquadListOnMainThread();
        _cachedLineupPaths.Clear();
        _lastLineupDiscoverTime = -10f;
        SeenInjuredPlayers.Clear();
        SeenYellowPlayers.Clear();
        SeenRedPlayers.Clear();
        LastFatigueAlertMinuteByPlayer.Clear();
        SeenCardKeys.Clear();
        SeenVisibleInjuryKeys.Clear();
        SeenVisibleRedKeys.Clear();
        SeenInjuryDialogKeys.Clear();
        DialogReopens.Reset();
        _lastOpenDialog = null;

        var frame = nativeUi?.m_currentMatchFrame;
        _lastCommentaryIndex = frame?.CommentaryEvents is { } c
            ? Math.Min(frame.CurrentLastEventIndex, c.Count - 1)
            : -1;
    }

    private static bool ScanNewCommentaryCards(MatchFrame? frame, string matchId, MatchSnapshot match, string scoreText)
    {
        var commentary = frame?.CommentaryEvents;
        if (commentary is null || frame is null || commentary.Count == 0)
            return false;

        var last = Math.Min(frame.CurrentLastEventIndex, commentary.Count - 1);
        if (last <= _lastCommentaryIndex)
            return false;

        var start = Math.Max(0, _lastCommentaryIndex + 1);
        var emitted = false;
        for (var i = start; i <= last; i++)
        {
            var entry = commentary[i];
            if (entry is null || entry.TimeSlice > frame.CurrentTimeSlice)
                continue;

            var kind = entry.CommentaryEventID switch
            {
                CommentaryEventDefinitions.EventYellowCard or
                CommentaryEventDefinitions.EventVarResultRefGivesYellowCard => MatchEventWatchKinds.YellowCard,
                CommentaryEventDefinitions.EventSentOff or
                CommentaryEventDefinitions.EventSecondYellowCard or
                CommentaryEventDefinitions.EventSecondYellowCardForAbusingOfficial or
                CommentaryEventDefinitions.EventSentOffForDeliberateHandball or
                CommentaryEventDefinitions.EventSentOffForProfessionalFoul or
                CommentaryEventDefinitions.EventSentOffForProfessionalFoulLastMan or
                CommentaryEventDefinitions.EventSentOffForTwoFootedTackle or
                CommentaryEventDefinitions.EventSentOffForAbusingOfficial or
                CommentaryEventDefinitions.EventSentOffForElbowingOpponent or
                CommentaryEventDefinitions.EventVarResultRefGivesRedCard => MatchEventWatchKinds.RedCard,
                _ => null
            };
            if (kind is null) continue;

            var playerId = entry.PlayerUniqueIDs is { Length: > 0 } ids && ids[0] > 0 ? (int?)ids[0] : null;
            var player = playerId.HasValue ? _cachedSquad.FirstOrDefault(p => p.PlayerId == playerId.Value) : null;
            var team = entry.Team == FixtureTeam.Home ? match.HomeTeam
                : entry.Team == FixtureTeam.Away ? match.AwayTeam
                : string.Empty;
            var text = entry.TextPresent is { Length: > 0 } words ? BindingAccess.CleanRichText(string.Join(" ", words)) : string.Empty;
            var displayName = player?.Name ?? (string.IsNullOrWhiteSpace(text) ? $"Player#{playerId}" : text);
            var cardMinute = Math.Max(1, match.Minute - (frame.CurrentTimeSlice - entry.TimeSlice) / 240);
            var key = $"{kind}|{playerId ?? 0}|{team}|{cardMinute / 2}";
            if (!SeenCardKeys.Add(key))
                continue;

            if (playerId.HasValue)
            {
                if (kind == MatchEventWatchKinds.YellowCard) SeenYellowPlayers.Add(playerId.Value);
                else if (kind == MatchEventWatchKinds.RedCard) SeenRedPlayers.Add(playerId.Value);
            }

            var severity = kind == MatchEventWatchKinds.RedCard ? "critical" : "warning";
            var summary = kind == MatchEventWatchKinds.RedCard
                ? $"RED CARD at {cardMinute}': {displayName} ({team})"
                : $"Yellow card at {cardMinute}': {displayName} ({team})";
            AppendEvent(matchId, cardMinute, match.Period, kind, severity, team, playerId, player?.Name, scoreText, summary);
            emitted = true;
        }

        _lastCommentaryIndex = last;
        return emitted;
    }

    private static bool SampleCachedLineup(float now, string matchId, MatchSnapshot match, string scoreText)
    {
        if (_cachedLineupPaths.Count < 11 && now - _lastLineupDiscoverTime >= LineupDiscoverRetrySeconds)
        {
            _lastLineupDiscoverTime = now;
            DiscoverLineupPaths();
        }

        var humanTeam = match.HumanIsHome ? match.HomeTeam : match.AwayTeam;
        var dummyBound = false;

        // Tier 1: the PlayersList*/playerinfo binding tree.
        var bindingPlayers = new List<PlayerSnapshot>();
        foreach (var (slot, path) in _cachedLineupPaths)
        {
            var player = GameMatchPlayback.ReadHumanMatchPlayer(path, slot, _cachedSquad, ref dummyBound);
            if (player is not null) bindingPlayers.Add(player);
        }

        if (LineupReadbackRules.IsUsableStarterSet(bindingPlayers.Select(player => player.PlayerId.ToString())))
        {
            var emitted = false;
            foreach (var player in bindingPlayers)
            {
                if (EmitPlayerSignals(player, matchId, match, scoreText, humanTeam))
                    emitted = true;
            }

            return emitted;
        }

        // Tier 2: the visible in-match squad bar, so injuries and red cards are still detected when the
        // binding tree exposes no usable starter set.
        return SampleVisibleSquadBar(matchId, match, scoreText, humanTeam);
    }

    private static bool EmitPlayerSignals(PlayerSnapshot player, string matchId, MatchSnapshot match, string scoreText, string humanTeam)
    {
        var emitted = false;

        // Injury on pitch
        if (player.IsInjured && SeenInjuredPlayers.Add(player.PlayerId))
        {
            AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.Injury, "critical",
                humanTeam, player.PlayerId, player.Name, scoreText,
                $"INJURY at {match.Minute}': {player.Name} ({player.Position}, cond={player.Condition?.ToString() ?? "?"}%) injured on pitch.");
            emitted = true;
        }

        // Red card backup from player row
        if (player.HasRedCard && SeenRedPlayers.Add(player.PlayerId))
        {
            AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.RedCard, "critical",
                humanTeam, player.PlayerId, player.Name, scoreText,
                $"RED CARD at {match.Minute}': {player.Name} ({humanTeam})");
            emitted = true;
        }

        // Yellow card backup from player row
        if (player.HasYellowCard && SeenYellowPlayers.Add(player.PlayerId))
        {
            AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.YellowCard, "warning",
                humanTeam, player.PlayerId, player.Name, scoreText,
                $"Yellow card at {match.Minute}': {player.Name} ({humanTeam})");
            emitted = true;
        }

        // Fatigue threshold check (5-minute cooldown per player)
        if (match.Minute >= _fatigueMinMinute &&
            player.Condition is >= 0 &&
            player.Condition.Value < _fatigueThreshold &&
            !player.HasRedCard)
        {
            if (!LastFatigueAlertMinuteByPlayer.TryGetValue(player.PlayerId, out var prevMin) ||
                match.Minute - prevMin >= 5)
            {
                LastFatigueAlertMinuteByPlayer[player.PlayerId] = match.Minute;
                AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.Fatigue, "warning",
                    humanTeam, player.PlayerId, player.Name, scoreText,
                    $"Low fitness at {match.Minute}': {player.Name} ({player.Position}) condition dropped to {player.Condition.Value}% (< {_fatigueThreshold}%).");
                emitted = true;
            }
        }

        return emitted;
    }

    private static bool SampleVisibleSquadBar(string matchId, MatchSnapshot match, string scoreText, string humanTeam)
    {
        var rows = VisibleMatchReadback.ReadOnMainThread().Lineup;
        if (!rows.HasUsableLineup)
            return false;

        var emitted = false;
        foreach (var row in rows.Starters.Concat(rows.Substitutes))
        {
            var player = VisibleMatchReadback.FindSquadPlayer(row, _cachedSquad);
            var injured = VisibleMatchReadback.IsInjuryText(row.ConditionText) || VisibleMatchReadback.IsInjuryText(row.Raw);
            if (injured && SeenVisibleInjuryKeys.Add(row.Key) &&
                (player is null || SeenInjuredPlayers.Add(player.PlayerId)))
            {
                AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.Injury, "critical",
                    humanTeam, player?.PlayerId, player?.Name ?? row.Name, scoreText,
                    $"INJURY at {match.Minute}': {row.Name} ({row.SlotLabel}) reported by the visible squad bar: {row.Raw}.");
                emitted = true;
            }

            if ((VisibleMatchReadback.IsRedCardText(row.ConditionText) || VisibleMatchReadback.IsRedCardText(row.Raw)) &&
                SeenVisibleRedKeys.Add(row.Key) &&
                (player is null || SeenRedPlayers.Add(player.PlayerId)))
            {
                AppendEvent(matchId, match.Minute, match.Period, MatchEventWatchKinds.RedCard, "critical",
                    humanTeam, player?.PlayerId, player?.Name ?? row.Name, scoreText,
                    $"RED CARD at {match.Minute}': {row.Name} ({humanTeam}) reported by the visible squad bar.");
                emitted = true;
            }
        }

        return emitted;
    }

    private static void DiscoverLineupPaths()
    {
        if (_cachedSquad.Count == 0)
            _cachedSquad = GameStateReader.ReadSquadListOnMainThread();

        var groups = new Dictionary<string, SortedDictionary<int, string>>(StringComparer.Ordinal);
        foreach (var (path, node) in BindingAccess.WalkTree(50000))
        {
            if (node.Name == "playerinfo" && GameMatchPlayback.TryFindHumanMatchRow(path, out var group, out var slot) && slot < 11)
            {
                if (!groups.TryGetValue(group, out var rows))
                    groups[group] = rows = new SortedDictionary<int, string>();
                rows.TryAdd(slot, path.TrimStart('.'));
            }
        }

        var best = groups.Values.OrderByDescending(g => g.Count).FirstOrDefault();
        // Fewer than 11 rows are expected after a red card; SampleCachedLineup validates the player ids.
        if (best is not null && best.Count >= 1)
            _cachedLineupPaths = best;
    }

    private static LiveMatchEventRecord AppendEvent(
        string matchId,
        int minute,
        string period,
        string kind,
        string severity,
        string team,
        int? playerId,
        string? playerName,
        string score,
        string summary)
    {
        LiveMatchEventRecord record;
        lock (Gate)
        {
            var seq = ++_nextSeq;
            record = new LiveMatchEventRecord
            {
                Seq = seq,
                MatchId = matchId,
                Minute = minute,
                Period = period,
                Kind = kind,
                Severity = severity,
                Team = team,
                PlayerId = playerId,
                PlayerName = playerName,
                Score = score,
                Summary = summary,
                ObservedAtUtc = DateTimeOffset.UtcNow
            };
            Journal.Add(record);
            if (Journal.Count > MaxJournalEntries)
                Journal.RemoveRange(0, Journal.Count - MaxJournalEntries);
        }
        return record;
    }

    private static TaskCompletionSource<bool> RegisterWaiter(long observedSeq)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Gate)
        {
            if (_nextSeq == observedSeq) Waiters.Add(tcs);
            else tcs.TrySetResult(true);
        }
        return tcs;
    }

    private static void SignalWaiters()
    {
        TaskCompletionSource<bool>[] pending;
        lock (Gate)
        {
            if (Waiters.Count == 0) return;
            pending = Waiters.ToArray();
            Waiters.Clear();
        }
        foreach (var waiter in pending)
            waiter.TrySetResult(true);
    }
}
