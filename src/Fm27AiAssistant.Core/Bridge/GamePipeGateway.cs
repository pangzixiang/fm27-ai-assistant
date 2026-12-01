using System.IO.Pipes;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Bridge;

public sealed class GamePipeGateway(string pipeName) : IGameGateway
{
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

    public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<GameSnapshot>(new(GamePipeOperation.Header), cancellationToken);

    public Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
        RequestAsync<PlayerSnapshot?>(new(GamePipeOperation.Player, Query: nameOrId), cancellationToken);

    public Task<PlayerSnapshot?> QueryPlayerDetailByIdAsync(int id, string playerName, CancellationToken cancellationToken = default) =>
        RequestAsync<PlayerSnapshot?>(new(GamePipeOperation.PlayerById, Query: playerName, Number: id), cancellationToken);

    public async Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAndStandingsAsync(int futureCount, CancellationToken cancellationToken = default)
    {
        var schedule = await RequestAsync<GamePipeSchedule>(new(GamePipeOperation.Schedule, Number: futureCount), cancellationToken);
        return (schedule.UpcomingFixtures, schedule.LeagueStandingSummary, schedule.LastMatch);
    }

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
        using var pipe = CreateClient(pipeName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await pipe.ConnectAsync(4_000, timeout.Token);
        await GamePipeProtocol.WriteAsync(pipe, request, timeout.Token);
        var response = await GamePipeProtocol.ReadAsync<GamePipeResponse>(pipe, timeout.Token);
        if (response.Error is { } error) throw new InvalidOperationException(error);
        if (response.Data is not { } data)
        {
            if (request.Operation is GamePipeOperation.Player or GamePipeOperation.PlayerById) return default!;
            throw new InvalidDataException("FM27 returned an empty response for this operation.");
        }
        return data.Deserialize<T>()!;
    }

    private static NamedPipeClientStream CreateClient(string name) => new(".", name, PipeDirection.InOut,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}
