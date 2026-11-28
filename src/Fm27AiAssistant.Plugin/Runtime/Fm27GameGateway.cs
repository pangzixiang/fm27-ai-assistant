using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Plugin.Runtime;

internal sealed class Fm27GameGateway : IGameGateway
{
    public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, cancellationToken);

    public Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync((out bool bound) => GameStateReader.QueryPlayerDetailOnMainThread(nameOrId, out bound), cancellationToken);

    public Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAndStandingsAsync(int futureCount, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync((out bool bound) => GameStateReader.QueryScheduleAndStandingsOnMainThread(futureCount, out bound), cancellationToken);

    public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<GameSnapshot>(GameStateReader.CaptureOnMainThread, cancellationToken);

    private delegate T ReadWithBindings<T>(out bool newlyBound);

    private static async Task<T> ReadWithBindingWarmupAsync<T>(ReadWithBindings<T> read, CancellationToken cancellationToken)
    {
        (T Value, bool NewlyBound) Read()
        {
            var value = read(out var bound);
            return (value, bound);
        }
        var (value, newlyBound) = await MainThreadDispatcher.RunAsync(Read, cancellationToken);

        // Lazy SI.Bindable paths populate over the next few Unity frames after first bind.
        for (var pass = 0; pass < 2 && newlyBound; pass++)
        {
            await Task.Delay(220, cancellationToken);
            (value, newlyBound) = await MainThreadDispatcher.RunAsync(Read, cancellationToken);
        }

        return value;
    }

    public Task<GameActionApplyResult> ExecuteStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default) =>
        GameActionExecutor.ExecuteAndVerifyAsync(step, currentSnapshot, cancellationToken);

    public Task<GameActionApplyResult> ReadbackStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default) =>
        GameActionExecutor.ReadbackAsync(step, currentSnapshot, cancellationToken);
}
