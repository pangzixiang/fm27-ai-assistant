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

    async Task<PlayerSnapshot?> QueryPlayerDetailByIdAsync(int id, string playerName, CancellationToken cancellationToken = default)
    {
        var result = await QueryPlayerDetailAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);
        return result?.PlayerId == id && (result.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(result.EnglishName, playerName, StringComparison.OrdinalIgnoreCase)) ? result : null;
    }

    Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAndStandingsAsync(int futureCount, CancellationToken cancellationToken = default) =>
        Task.FromResult((new List<TrainingSessionSlot>(), (string?)null, (PostMatchReportSnapshot?)null));

    Task<TacticDetailSnapshot?> QueryTacticDetailAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<TacticDetailSnapshot?>(null);

    Task<SetPieceOverviewSnapshot?> QuerySetPiecesAsync(string? kind, CancellationToken cancellationToken = default) =>
        Task.FromResult<SetPieceOverviewSnapshot?>(null);

    Task<SetPieceTakersSnapshot?> QuerySetPieceTakersAsync(string? kind, CancellationToken cancellationToken = default) =>
        Task.FromResult<SetPieceTakersSnapshot?>(null);

    Task<PenaltiesSnapshot?> QueryPenaltiesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<PenaltiesSnapshot?>(null);

    Task<CaptainsSnapshot?> QueryCaptainsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<CaptainsSnapshot?>(null);

    Task<TrainingWeekStylesSnapshot?> QueryTrainingWeekStylesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<TrainingWeekStylesSnapshot?>(null);

    Task<CoachAssignmentsSnapshot?> QueryCoachAssignmentsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<CoachAssignmentsSnapshot?>(null);

    Task<MentoringGroupsSnapshot?> QueryMentoringGroupsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<MentoringGroupsSnapshot?>(null);

    Task<PlayerTraitsSnapshot?> QueryPlayerTraitsAsync(string? playerQuery, CancellationToken cancellationToken = default) =>
        Task.FromResult<PlayerTraitsSnapshot?>(null);

    Task<OppositionInstructionsSnapshot?> QueryOppositionInstructionsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<OppositionInstructionsSnapshot?>(null);

    Task<NavigationResultSnapshot> NavigateToScreenAsync(string screen, string? target = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new NavigationResultSnapshot { Navigated = false, Screen = screen, Target = target, Message = "Navigation is not supported by this gateway." });

    Task<GameActionApplyResult> ExecuteStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default);

    Task<GameActionApplyResult> ReadbackStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default);
}
