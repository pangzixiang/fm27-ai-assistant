using System.IO.Pipes;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Bridge;

/// <summary>Same-user bridge containing only game I/O. Closing the lifetime pipe stops the companion.</summary>
public sealed class GamePipeServer : IDisposable
{
    private readonly IGameGateway _game;
    private readonly Action<Exception>? _logError;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly NamedPipeServerStream _requests;
    private readonly NamedPipeServerStream _lifetime;
    private readonly NamedPipeServerStream _observer;
    private int _disposed;

    private static readonly JsonSerializerOptions QueryJson = new() { PropertyNameCaseInsensitive = true };

    public GamePipeServer(string pipeName, IGameGateway game, Action<Exception>? logError = null)
    {
        _game = game;
        _logError = logError;
        _requests = Open(pipeName);
        try
        {
            _observer = Open(GamePipeProtocol.ObserverPipe(pipeName));
            try { _lifetime = Open(GamePipeProtocol.LifetimePipe(pipeName)); }
            catch { _observer.Dispose(); throw; }
        }
        catch
        {
            _requests.Dispose();
            _shutdown.Dispose();
            throw;
        }
        Completion = Task.WhenAll(ServeRequestsAsync(_requests, false, _shutdown.Token),
            ServeRequestsAsync(_observer, true, _shutdown.Token), ServeLifetimeAsync(_shutdown.Token));
    }

    public Task Completion { get; }

    private static NamedPipeServerStream Open(string name) => new(name, PipeDirection.InOut, 1,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task ServeRequestsAsync(NamedPipeServerStream pipe, bool observationOnly, CancellationToken stopping)
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                await pipe.WaitForConnectionAsync(stopping).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                timeout.CancelAfter(TimeSpan.FromSeconds(observationOnly ? 8 : 115));
                try
                {
                    var request = await GamePipeProtocol.ReadAsync<GamePipeRequest>(pipe, timeout.Token).ConfigureAwait(false);
                    if (observationOnly && !GamePipeProtocol.IsObservation(request.Operation))
                        throw new ArgumentException("The observation pipe only accepts read-only status requests.");
                    var value = await DispatchAsync(request, timeout.Token).ConfigureAwait(false);
                    await GamePipeProtocol.WriteAsync(pipe, new GamePipeResponse(JsonSerializer.SerializeToElement(value)), timeout.Token)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (!stopping.IsCancellationRequested)
                {
                    if (ex is not (IOException or OperationCanceledException)) _logError?.Invoke(ex);
                    // The operation may have finished as a connection dropped. The caller must read back, never resubmit.
                    if (!timeout.IsCancellationRequested && pipe.IsConnected && ex is not IOException)
                    {
                        try
                        {
                            await GamePipeProtocol.WriteAsync(pipe, new GamePipeResponse(Error: ex.Message), timeout.Token)
                                .ConfigureAwait(false);
                        }
                        catch (Exception writeError) when (writeError is IOException or OperationCanceledException) { }
                    }
                }
                finally
                {
                    if (!stopping.IsCancellationRequested) pipe.Disconnect();
                }
            }
        }
        catch (Exception ex) when (stopping.IsCancellationRequested &&
                                   ex is OperationCanceledException or ObjectDisposedException or IOException) { }
    }

    private async Task ServeLifetimeAsync(CancellationToken stopping)
    {
        try
        {
            await _lifetime.WaitForConnectionAsync(stopping).ConfigureAwait(false);
            await _lifetime.WriteAsync(new byte[] { 1 }, stopping).ConfigureAwait(false);
            await _lifetime.ReadAsync(new byte[1], stopping).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            if (!stopping.IsCancellationRequested) _logError?.Invoke(ex);
        }
    }

    private async Task<object?> DispatchAsync(GamePipeRequest request, CancellationToken cancellationToken)
    {
        switch (request.Operation)
        {
            case GamePipeOperation.LineupSnapshot:
                return await _game.CaptureLineupSnapshotAsync(request.Number,
                    int.TryParse(request.Query, out var slot) ? slot : -1, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.Header:
                return await _game.CaptureLightHeaderAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.Snapshot:
                return await _game.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.Player when !string.IsNullOrWhiteSpace(request.Query):
                return await _game.QueryPlayerDetailAsync(request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.PlayerById when request.Number > 0 && !string.IsNullOrWhiteSpace(request.Query):
                return await _game.QueryPlayerDetailByIdAsync(request.Number, request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.Schedule when request.Number is >= 1 and <= 20:
                var (fixtures, standing, lastMatch) = await _game.QueryScheduleAndStandingsAsync(request.Number, cancellationToken)
                    .ConfigureAwait(false);
                return new GamePipeSchedule(fixtures, standing, lastMatch);
            case GamePipeOperation.LeagueTable:
                return await _game.QueryLeagueTableAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.TacticDetail:
                return await _game.QueryTacticDetailAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.SetPieces:
                return await _game.QuerySetPiecesAsync(request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.SetPieceTakers:
                return await _game.QuerySetPieceTakersAsync(request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.Penalties:
                return await _game.QueryPenaltiesAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.Captains:
                return await _game.QueryCaptainsAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.TrainingWeekStyles:
                return await _game.QueryTrainingWeekStylesAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.CoachAssignments:
                return await _game.QueryCoachAssignmentsAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.MentoringGroups:
                return await _game.QueryMentoringGroupsAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.PlayerTraits:
                return await _game.QueryPlayerTraitsAsync(request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.OppositionInstructions:
                return await _game.QueryOppositionInstructionsAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.Navigate when !string.IsNullOrWhiteSpace(request.Query):
                return await _game.NavigateToScreenAsync(request.Query, request.MatchId, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.OpponentIntel:
            {
                var options = string.IsNullOrWhiteSpace(request.Query)
                    ? new OpponentIntelQueryOptions()
                    : JsonSerializer.Deserialize<OpponentIntelQueryOptions>(request.Query, QueryJson) ?? new OpponentIntelQueryOptions();
                return await _game.QueryOpponentIntelAsync(options, cancellationToken).ConfigureAwait(false);
            }
            case GamePipeOperation.GameFlowState:
                return await _game.QueryGameFlowStateAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.InboxList:
                return await _game.QueryInboxListAsync(request.Query, request.Number > 0 ? request.Number : 30, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.InboxMessage when !string.IsNullOrWhiteSpace(request.Query):
                return await _game.QueryInboxMessageAsync(request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.ActiveConversation:
                return await _game.QueryActiveConversationAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.MatchDayFlow:
                return await _game.QueryMatchDayFlowAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.DevelopmentSquad:
                return await _game.QueryDevelopmentSquadAsync(request.Query ?? "youth", cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.SquadRegistration:
                return await _game.QuerySquadRegistrationAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.ShirtNumbers:
                return await _game.QueryShirtNumbersAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.SaveList:
                return await _game.QuerySaveListAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.SearchPlayers:
                return await _game.QuerySearchPlayersAsync(request.Query, request.Number > 0 ? request.Number : 25, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.SearchStaff:
                return await _game.QuerySearchStaffAsync(request.Query, request.Number > 0 ? request.Number : 25, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.TransferOffers:
                return await _game.QueryTransferOffersAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.ContractNegotiation:
                return await _game.QueryContractNegotiationAsync(request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.StaffResponsibilities:
                return await _game.QueryStaffResponsibilitiesAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.ClubConfidence:
                return await _game.QueryClubConfidenceAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.BoardAndVision:
                return await _game.QueryBoardAndVisionAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.CaptureScreenshot when !string.IsNullOrWhiteSpace(request.Query):
                return await _game.CaptureScreenshotAsync(request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.ScreenSnapshot:
                return await _game.QueryScreenSnapshotAsync(request.Screen ?? new(), cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.UiDiagnosticsProbe:
                return await _game.QueryUiDiagnosticsProbeAsync(cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.IgePanelState:
                return await _game.QueryIgePanelStateAsync(request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.JobCentre:
                return await _game.QueryJobCentreAsync(request.Query, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.WaitForMatchEvent:
                var watchReq = string.IsNullOrWhiteSpace(request.Query)
                    ? new WaitForMatchEventRequest()
                    : JsonSerializer.Deserialize<WaitForMatchEventRequest>(request.Query) ?? new WaitForMatchEventRequest();
                return await _game.WaitForMatchEventAsync(watchReq, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.MatchEvents:
                var since = long.TryParse(request.Query, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsedSince) ? parsedSince : 0;
                return await _game.QueryMatchEventsAsync(since, request.Number > 0 ? request.Number : 50, cancellationToken).ConfigureAwait(false);
            case GamePipeOperation.Execute or GamePipeOperation.Readback when request.Step is { } step:
                return await ApplyOrReadAsync(request, step, cancellationToken).ConfigureAwait(false);
            default:
                throw new ArgumentException("Invalid FM27 bridge operation or arguments.");
        }
    }

    private async Task<GameActionApplyResult> ApplyOrReadAsync(GamePipeRequest request, ActionStep step, CancellationToken cancellationToken)
    {
        step = step with { Parameters = new Dictionary<string, string>(step.Parameters, StringComparer.OrdinalIgnoreCase) };
        if (!Enum.IsDefined(typeof(AssistantActionKind), step.Kind) || step.Parameters.ContainsKey("bindingPath"))
            throw new ArgumentException("This FM27 bridge accepts only supported game actions and their semantic parameters.");

        // A readback always works from the full snapshot. A write only needs it for in-match steps and for the
        // team training write, which resolves its target slot from the weekly schedule of the snapshot; every
        // other write is decided by the save branch, the match state and the write-ready flag alone.
        var needsFullSnapshot = request.Operation == GamePipeOperation.Readback
            ? ActionExecutionEngine.NeedsFullSnapshotForReadback(step)
            : step.RequiresDuringMatch || step.Kind == AssistantActionKind.ApplyTeamTrainingSession;
        var live = needsFullSnapshot
            ? await _game.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false)
            : await _game.CaptureLightHeaderAsync(cancellationToken).ConfigureAwait(false);
        // FM27 applies mentality and tactic-slot switches from the match bar while a match runs, so a step that
        // arrives with pre-match flags must not be rejected as "outside match only".
        if (live.Match.IsDuringMatch &&
            step.Kind is AssistantActionKind.SetTacticMentality or AssistantActionKind.SwitchTacticSlot)
        {
            step = step with { RequiresDuringMatch = true, RequiresOutsideMatch = false };
            if (!needsFullSnapshot)
            {
                // The live match fingerprint carries the on-pitch lineup, so the in-match snapshot must be complete.
                live = await _game.CaptureSnapshotAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        var allowWithoutSave = step.Kind is AssistantActionKind.ManageSaveGame or AssistantActionKind.RespondDialog;
        if ((!allowWithoutSave && !live.Save.IsLoaded) ||
            (live.Save.IsLoaded && !string.IsNullOrEmpty(request.SaveBranchKey) &&
             request.SaveBranchKey != "no-save" && live.Save.SaveBranchKey != request.SaveBranchKey) ||
            (step.RequiresDuringMatch && !live.Match.IsDuringMatch))
            return new() { ObservedStatus = VerificationStatus.Stale, Message = "The active save or match has changed." };

        if (request.Operation == GamePipeOperation.Readback && step.RequiresDuringMatch && live.Match.MatchId != request.MatchId)
            return new() { ObservedStatus = VerificationStatus.Stale, Message = "The active match changed before readback." };
        if (request.Operation == GamePipeOperation.Readback)
            return await _game.ReadbackStepAsync(step, live, cancellationToken).ConfigureAwait(false);

        if (step.RequiresDuringMatch && !string.IsNullOrEmpty(request.MatchFingerprint) && live.Match.StateFingerprint != request.MatchFingerprint)
            return new() { ObservedStatus = VerificationStatus.Stale, Message = "The live match changed before submission." };
        var allowDuringBusyOrMenu = step.Kind is AssistantActionKind.ManageSaveGame or AssistantActionKind.RespondDialog
            or AssistantActionKind.AdvanceGame or AssistantActionKind.RespondConversation or AssistantActionKind.ControlMatchFlow;
        if ((!allowDuringBusyOrMenu && !live.CanApplyWrites) || (step.RequiresOutsideMatch && live.Match.IsDuringMatch))
            return new() { ObservedStatus = VerificationStatus.Rejected, Message = "FM27 is not ready for this change." };
        return await _game.ExecuteStepAsync(step, live, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _shutdown.Cancel();
        _lifetime.Dispose();
        _requests.Dispose();
        _observer.Dispose();
        _ = FinishShutdownAsync();
    }

    private async Task FinishShutdownAsync()
    {
        try { await Completion.ConfigureAwait(false); }
        catch (Exception ex) { _logError?.Invoke(ex); }
        finally { _shutdown.Dispose(); }
    }
}
