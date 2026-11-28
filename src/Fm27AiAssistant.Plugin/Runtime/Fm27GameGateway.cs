using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Plugin.Runtime;

internal sealed class Fm27GameGateway : IGameGateway
{
    public async Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var (snapshot, newlyBound) = await MainThreadDispatcher.RunAsync(() =>
        {
            var snap = GameStateReader.CaptureOnMainThread(out var bound);
            return (snap, bound);
        }, cancellationToken);

        // Lazy SI.Bindable paths populate over the next few Unity frames after first bind.
        for (var pass = 0; pass < 2 && newlyBound; pass++)
        {
            await Task.Delay(220, cancellationToken);
            (snapshot, newlyBound) = await MainThreadDispatcher.RunAsync(() =>
            {
                var snap = GameStateReader.CaptureOnMainThread(out var bound);
                return (snap, bound);
            }, cancellationToken);
        }

        return snapshot;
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
