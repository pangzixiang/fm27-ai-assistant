using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Plugin.Runtime;

internal sealed class Fm27GameGateway : IGameGateway
{
    private static readonly SemaphoreSlim PlayerSearchGate = new(1);

    public async Task<PlayerSnapshot?> QueryPlayerDetailByIdAsync(int id, string playerName,
        CancellationToken cancellationToken = default)
    {
        var name = playerName.Trim();
        if (id <= 0 || name.Length is < 1 or > 65 || name.Any(char.IsControl)) return null;

        var before = await CaptureLightHeaderAsync(cancellationToken);
        if (!before.Save.IsLoaded) return null;
        var branch = before.Save.SaveBranchKey;
        var known = await QueryPlayerDetailAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);
        if ((await CaptureLightHeaderAsync(cancellationToken)).Save.SaveBranchKey != branch) return null;
        if (known is not null && (known.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(known.EnglishName, name, StringComparison.OrdinalIgnoreCase))) return known;

        await PlayerSearchGate.WaitAsync(cancellationToken);
        try
        {
            for (var i = 0; i < 3; i++)
            {
                if (await MainThreadDispatcher.RunAsync(() => GameStateReader.PreparePlayerSearchOnMainThread(branch), cancellationToken))
                    break;
                if (i == 2) return null;
                await Task.Delay(120, cancellationToken);
            }
            if (!await MainThreadDispatcher.RunAsync(() => GameStateReader.StartPlayerSearchOnMainThread(branch, name), cancellationToken))
                return null;

            var stopAt = Environment.TickCount64 + 3000;
            PlayerSnapshot? found = null;
            do
            {
                await Task.Delay(180, cancellationToken);
                var (player, bound, stillCurrent) = await MainThreadDispatcher.RunAsync(() =>
                {
                    if (GameStateReader.CaptureLightHeaderOnMainThread().Save.SaveBranchKey != branch)
                        return (null, false, false);
                    var candidate = GameStateReader.ReadPlayerSearchOnMainThread(branch, id, name, out var warming);
                    return (candidate, warming, true);
                }, cancellationToken);
                if (!stillCurrent) return null;
                if (player is not null)
                {
                    found = player;
                    if (!bound) return found;
                }
            }
            while (Environment.TickCount64 < stopAt);
            return found;
        }
        finally
        {
            PlayerSearchGate.Release();
        }
    }

    public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, cancellationToken);

    public Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync((out bool bound) => GameStateReader.QueryPlayerDetailOnMainThread(nameOrId, out bound), cancellationToken);

    public Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAndStandingsAsync(int futureCount, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync((out bool bound) => GameStateReader.QueryScheduleAndStandingsOnMainThread(futureCount, out bound), cancellationToken);

    public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<GameSnapshot>(GameStateReader.CaptureOnMainThread, cancellationToken);

    public Task<TacticDetailSnapshot?> QueryTacticDetailAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<TacticDetailSnapshot?>(GameStateReader.ReadTacticDetailOnMainThread, cancellationToken);

    public Task<SetPieceOverviewSnapshot?> QuerySetPiecesAsync(string? kind, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<SetPieceOverviewSnapshot?>((out bool newlyBound) =>
            GameStateReader.ReadSetPiecesOnMainThread(kind, out newlyBound), cancellationToken);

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
