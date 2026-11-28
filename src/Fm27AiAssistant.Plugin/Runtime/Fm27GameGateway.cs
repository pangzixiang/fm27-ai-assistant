using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Plugin.Runtime;

internal sealed class Fm27GameGateway : IGameGateway
{
    public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, cancellationToken);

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
