using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Actions;

public sealed record GameActionApplyResult
{
    public bool Submitted { get; init; }
    public VerificationStatus ObservedStatus { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? ReadbackBefore { get; init; }
    public string? ReadbackAfter { get; init; }
}

/// <summary>
/// Abstraction between Core orchestration and the live FM27 runtime (or test doubles).
/// </summary>
public interface IGameGateway
{
    Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default);

    Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
        CaptureSnapshotAsync(cancellationToken);

    Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
        Task.FromResult<PlayerSnapshot?>(null);

    Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAndStandingsAsync(int futureCount, CancellationToken cancellationToken = default) =>
        Task.FromResult((new List<TrainingSessionSlot>(), (string?)null, (PostMatchReportSnapshot?)null));

    Task<GameActionApplyResult> ExecuteStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default);

    Task<GameActionApplyResult> ReadbackStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default);
}
