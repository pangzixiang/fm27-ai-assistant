using System.IO.Pipes;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Bridge;

public sealed class GamePipeGateway(string pipeName, bool passive = false) : IGameGateway
{
    public IGameGateway ForPassiveReads() => new GamePipeGateway(pipeName, true);
    private static readonly JsonSerializerOptions QueryJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async Task WatchLifetimeAsync(TaskCompletionSource<bool> ready, CancellationToken cancellationToken)
    {
        using var pipe = CreateClient(GamePipeProtocol.LifetimePipe(pipeName));
        try
        {
            await pipe.ConnectAsync(8_000, cancellationToken);
            var signal = new byte[1];
            if (await pipe.ReadAsync(signal.AsMemory(), cancellationToken) == 0 || signal[0] != 1)
                throw new IOException("FM27 closed its interface before MCP startup.");
            ready.TrySetResult(true);
            await pipe.ReadAsync(signal.AsMemory(), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ready.TrySetCanceled(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            ready.TrySetException(ex);
        }
    }

    public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<GameSnapshot>(new(GamePipeOperation.Snapshot), cancellationToken);

    public async Task<GameSnapshot> CaptureMatchReadbackContextAsync(CancellationToken cancellationToken)
    {
        var header = await CaptureLightHeaderAsync(cancellationToken);
        return header.Match.IsDuringMatch && string.IsNullOrEmpty(header.Match.MatchId)
            ? await CaptureViewAsync(SnapshotView.Tactics, cancellationToken)
            : header;
    }

    public Task<GameSnapshot> CaptureViewAsync(SnapshotView view, CancellationToken cancellationToken = default) =>
        RequestAsync<GameSnapshot>(new(view == SnapshotView.Match ? GamePipeOperation.MatchView : GamePipeOperation.TeamView,
            Number: (int)view), cancellationToken);

    public Task<GameSnapshot> CaptureLineupSnapshotAsync(int playerId, int slotIndex, CancellationToken cancellationToken = default) =>
        RequestAsync<GameSnapshot>(new(GamePipeOperation.LineupSnapshot, Query: slotIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), Number: playerId), cancellationToken);

    public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<GameSnapshot>(new(GamePipeOperation.Header), cancellationToken);

    public Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
        RequestAsync<PlayerSnapshot?>(new(GamePipeOperation.Player, Query: nameOrId), cancellationToken);

    public Task<PlayerSnapshot?> QueryPlayerDetailByIdAsync(int id, string playerName, CancellationToken cancellationToken = default) =>
        RequestAsync<PlayerSnapshot?>(new(GamePipeOperation.PlayerById, Query: playerName, Number: id), cancellationToken);

    public async Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAndStandingsAsync(int futureCount, CancellationToken cancellationToken = default) =>
        await QueryScheduleAsync(futureCount, true, cancellationToken);

    public async Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAsync(int futureCount, bool includeLast, CancellationToken cancellationToken)
    {
        var schedule = await RequestAsync<GamePipeSchedule>(new(GamePipeOperation.Schedule, Query: includeLast ? null : "fixtures", Number: futureCount), cancellationToken);
        return (schedule.UpcomingFixtures, schedule.LeagueStandingSummary, schedule.LastMatch);
    }

    public Task<List<LeagueTableRow>> QueryLeagueTableAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<List<LeagueTableRow>>(new(GamePipeOperation.LeagueTable), cancellationToken);

    public Task<List<CompetitionTable>> QueryCompetitionTablesAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<List<CompetitionTable>>(new(GamePipeOperation.CompetitionTables), cancellationToken);

    public Task<TacticDetailSnapshot?> QueryTacticDetailAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<TacticDetailSnapshot?>(new(GamePipeOperation.TacticDetail), cancellationToken);

    public Task<SetPieceOverviewSnapshot?> QuerySetPiecesAsync(string? kind, CancellationToken cancellationToken = default) =>
        RequestAsync<SetPieceOverviewSnapshot?>(new(GamePipeOperation.SetPieces, Query: kind), cancellationToken);

    public Task<SetPieceTakersSnapshot?> QuerySetPieceTakersAsync(string? kind, CancellationToken cancellationToken = default) =>
        RequestAsync<SetPieceTakersSnapshot?>(new(GamePipeOperation.SetPieceTakers, Query: kind), cancellationToken);

    public Task<PenaltiesSnapshot?> QueryPenaltiesAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<PenaltiesSnapshot?>(new(GamePipeOperation.Penalties), cancellationToken);

    public Task<CaptainsSnapshot?> QueryCaptainsAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<CaptainsSnapshot?>(new(GamePipeOperation.Captains), cancellationToken);

    public Task<TrainingWeekStylesSnapshot?> QueryTrainingWeekStylesAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<TrainingWeekStylesSnapshot?>(new(GamePipeOperation.TrainingWeekStyles), cancellationToken);

    public Task<CoachAssignmentsSnapshot?> QueryCoachAssignmentsAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<CoachAssignmentsSnapshot?>(new(GamePipeOperation.CoachAssignments), cancellationToken);

    public Task<MentoringGroupsSnapshot?> QueryMentoringGroupsAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<MentoringGroupsSnapshot?>(new(GamePipeOperation.MentoringGroups), cancellationToken);

    public Task<PlayerTraitsSnapshot?> QueryPlayerTraitsAsync(string? playerQuery, CancellationToken cancellationToken = default) =>
        RequestAsync<PlayerTraitsSnapshot?>(new(GamePipeOperation.PlayerTraits, Query: playerQuery), cancellationToken);

    public Task<OppositionInstructionsSnapshot?> QueryOppositionInstructionsAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<OppositionInstructionsSnapshot?>(new(GamePipeOperation.OppositionInstructions), cancellationToken);

    public Task<NavigationResultSnapshot> NavigateToScreenAsync(string screen, string? target = null, CancellationToken cancellationToken = default) =>
        RequestAsync<NavigationResultSnapshot>(new(GamePipeOperation.Navigate, Query: screen, MatchId: target), cancellationToken);

    public Task<OpponentIntelSnapshot?> QueryOpponentIntelAsync(OpponentIntelQueryOptions? options = null, CancellationToken cancellationToken = default) =>
        RequestAsync<OpponentIntelSnapshot?>(new(GamePipeOperation.OpponentIntel,
            Query: JsonSerializer.Serialize(options ?? new OpponentIntelQueryOptions(), QueryJson)), cancellationToken);

    public Task<GameFlowStateSnapshot> QueryGameFlowStateAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<GameFlowStateSnapshot>(new(GamePipeOperation.GameFlowState), cancellationToken);

    public Task<InboxListSnapshot> QueryInboxListAsync(string? filter, int limit, CancellationToken cancellationToken = default) =>
        RequestAsync<InboxListSnapshot>(new(GamePipeOperation.InboxList, Query: filter, Number: limit), cancellationToken);

    public Task<InboxMessageDetailSnapshot> QueryInboxMessageAsync(string messageId, CancellationToken cancellationToken = default) =>
        RequestAsync<InboxMessageDetailSnapshot>(new(GamePipeOperation.InboxMessage, Query: messageId), cancellationToken);

    public Task<ConversationSnapshot> QueryActiveConversationAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<ConversationSnapshot>(new(GamePipeOperation.ActiveConversation), cancellationToken);

    public Task<MatchDayFlowSnapshot> QueryMatchDayFlowAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<MatchDayFlowSnapshot>(new(GamePipeOperation.MatchDayFlow), cancellationToken);

    public Task<List<PlayerSnapshot>> QueryDevelopmentSquadAsync(string squad, CancellationToken cancellationToken = default) =>
        RequestAsync<List<PlayerSnapshot>>(new(GamePipeOperation.DevelopmentSquad, Query: squad), cancellationToken);

    public Task<SquadRegistrationSnapshot> QuerySquadRegistrationAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<SquadRegistrationSnapshot>(new(GamePipeOperation.SquadRegistration), cancellationToken);

    public Task<ShirtNumbersSnapshot> QueryShirtNumbersAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<ShirtNumbersSnapshot>(new(GamePipeOperation.ShirtNumbers), cancellationToken);

    public Task<SaveListSnapshot> QuerySaveListAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<SaveListSnapshot>(new(GamePipeOperation.SaveList), cancellationToken);

    public Task<PlayerSearchSnapshot> QuerySearchPlayersAsync(string? filterJson, int limit, CancellationToken cancellationToken = default) =>
        RequestAsync<PlayerSearchSnapshot>(new(GamePipeOperation.SearchPlayers, Query: filterJson, Number: limit), cancellationToken);

    public Task<StaffSearchSnapshot> QuerySearchStaffAsync(string? filterJson, int limit, CancellationToken cancellationToken = default) =>
        RequestAsync<StaffSearchSnapshot>(new(GamePipeOperation.SearchStaff, Query: filterJson, Number: limit), cancellationToken);

    public Task<TransferOffersSnapshot> QueryTransferOffersAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<TransferOffersSnapshot>(new(GamePipeOperation.TransferOffers), cancellationToken);

    public Task<ContractNegotiationSnapshot> QueryContractNegotiationAsync(string? playerQuery, CancellationToken cancellationToken = default) =>
        RequestAsync<ContractNegotiationSnapshot>(new(GamePipeOperation.ContractNegotiation, Query: playerQuery), cancellationToken);

    public Task<StaffResponsibilitiesSnapshot> QueryStaffResponsibilitiesAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<StaffResponsibilitiesSnapshot>(new(GamePipeOperation.StaffResponsibilities), cancellationToken);

    public Task<JsonElement> QueryCareerProfileAsync(int playerId, CancellationToken cancellationToken = default) =>
        RequestAsync<JsonElement>(new(GamePipeOperation.CareerProfile, Number: playerId), cancellationToken);

    public Task<Dictionary<string, string>> QueryClubConfidenceAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<Dictionary<string, string>>(new(GamePipeOperation.ClubConfidence), cancellationToken);

    public Task<BoardAndVisionSnapshot> QueryBoardAndVisionAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<BoardAndVisionSnapshot>(new(GamePipeOperation.BoardAndVision), cancellationToken);

    public Task<ScreenshotResultSnapshot> CaptureScreenshotAsync(string filePath, CancellationToken cancellationToken = default) =>
        RequestAsync<ScreenshotResultSnapshot>(new(GamePipeOperation.CaptureScreenshot, Query: filePath), cancellationToken);

    public Task<ScreenSnapshot> QueryScreenSnapshotAsync(ScreenSnapshotRequest request, CancellationToken cancellationToken = default) =>
        RequestAsync<ScreenSnapshot>(new(GamePipeOperation.ScreenSnapshot, Screen: request), cancellationToken);

    public Task<UiDiagnosticsProbeSnapshot> QueryUiDiagnosticsProbeAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<UiDiagnosticsProbeSnapshot>(new(GamePipeOperation.UiDiagnosticsProbe), cancellationToken);

    public Task<IgePanelStateSnapshot> QueryIgePanelStateAsync(string? requestJson, CancellationToken cancellationToken = default) =>
        RequestAsync<IgePanelStateSnapshot>(new(GamePipeOperation.IgePanelState, Query: requestJson), cancellationToken);

    public Task<JobCentreSnapshot> QueryJobCentreAsync(string? requestJson, CancellationToken cancellationToken = default) =>
        RequestAsync<JobCentreSnapshot>(new(GamePipeOperation.JobCentre, Query: requestJson), cancellationToken);

    public Task<WaitForMatchEventResult> WaitForMatchEventAsync(WaitForMatchEventRequest request, CancellationToken cancellationToken = default) =>
        RequestAsync<WaitForMatchEventResult>(new(GamePipeOperation.WaitForMatchEvent,
            Query: JsonSerializer.Serialize(request), Number: Math.Clamp(request.TimeoutSeconds, 1, 45)), cancellationToken);

    public Task<MatchEventsQueryResult> QueryMatchEventsAsync(long sinceSeq, int limit, CancellationToken cancellationToken = default) =>
        RequestAsync<MatchEventsQueryResult>(new(GamePipeOperation.MatchEvents,
            Query: sinceSeq.ToString(System.Globalization.CultureInfo.InvariantCulture), Number: Math.Clamp(limit, 1, 200)), cancellationToken);

    public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default) => RequestAsync<GameActionApplyResult>(
        new(GamePipeOperation.Execute, Step: step, SaveBranchKey: currentSnapshot.Save.SaveBranchKey,
            MatchFingerprint: currentSnapshot.Match.StateFingerprint), cancellationToken);

    public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default) => RequestAsync<GameActionApplyResult>(
        new(GamePipeOperation.Readback, Step: step, SaveBranchKey: currentSnapshot.Save.SaveBranchKey,
            MatchId: currentSnapshot.Match.MatchId), cancellationToken);

    private async Task<T> RequestAsync<T>(GamePipeRequest request, CancellationToken cancellationToken)
    {
        var observation = GamePipeProtocol.IsObservation(request.Operation);
        using var pipe = CreateClient(observation ? GamePipeProtocol.ObserverPipe(pipeName) : pipeName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var seconds = observation ? 10 : request.Operation == GamePipeOperation.WaitForMatchEvent
            ? Math.Clamp(request.Number, 1, 45) + 15
            : request.Step?.Kind is AssistantActionKind.AdvanceGame or AssistantActionKind.ManageSaveGame ? 120
            : request.Step?.Kind == AssistantActionKind.SubmitTransferOrLoanBid ? 75
            : request.Step?.Kind == AssistantActionKind.ManageContractOffer &&
                request.Step.Parameters.GetValueOrDefault("operation") == "start_free_agent" ? 45 : 30;
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        await pipe.ConnectAsync(observation ? 8_000 : 4_000, timeout.Token);
        await GamePipeProtocol.WriteAsync(pipe, request with { Passive = passive }, timeout.Token);
        var response = await GamePipeProtocol.ReadAsync<GamePipeResponse>(pipe, timeout.Token);
        if (response.Error is { } error) throw new InvalidOperationException(error);
        if (response.Data is not { } data)
        {
            if (request.Operation is GamePipeOperation.Player or GamePipeOperation.PlayerById or GamePipeOperation.OpponentIntel) return default!;
            throw new InvalidDataException("FM27 returned an empty response for this operation.");
        }
        return data.Deserialize<T>()!;
    }

    private static NamedPipeClientStream CreateClient(string name) => new(".", name, PipeDirection.InOut,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}
