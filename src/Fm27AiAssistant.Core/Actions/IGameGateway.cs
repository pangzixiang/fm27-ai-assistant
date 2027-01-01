using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Actions;

public sealed record GameActionApplyResult
{
    public bool Submitted { get; init; }
    /// <summary>The gateway has no dedicated recheck for this action. Preserve its native receipt.</summary>
    public bool ReadbackUnsupported { get; init; }
    public bool? TeamSubmitted { get; init; }
    public int? ChangedSlot { get; init; }
    public bool? TargetReached { get; init; }
    public int? DaysElapsed { get; init; }
    public string? NextAction { get; init; }
    public string? StopReason { get; init; }
    public System.Text.Json.JsonElement? Details { get; init; }
    /// <summary>Only explicitly selected native observation fields may be forwarded to a proposal receipt.</summary>
    public System.Text.Json.JsonElement? Evidence { get; init; }
    public VerificationStatus ObservedStatus { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? ReadbackBefore { get; init; }
    public string? ReadbackAfter { get; init; }
    public GameFlowStateSnapshot? FlowState { get; init; }
    public bool FlowStateNeedsRefresh { get; init; }
    public long? NativeSubmitMs { get; init; }
    public long? NativeReadbackMs { get; init; }
    public long? MainThreadQueueMs { get; init; }
    public long? MainThreadWorkMs { get; init; }
    /// <summary>applied, appliedButUnconfirmed or notApplied for direct write tools.</summary>
    public string? Verification { get; init; }
    /// <summary>True when a setup wizard was not needed because the page is already configured.</summary>
    public bool? AlreadyConfigured { get; init; }
}

/// <summary>
/// Abstraction between Core orchestration and the live FM27 runtime (or test doubles).
/// </summary>
public interface IGameGateway
{
    IGameGateway ForPassiveReads() => throw new InvalidOperationException("Passive reading is unavailable on this gateway.");
    Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default);

    // A remote gateway can defer lineup capture until its game-side readback. Local gateways need
    // the lineup here as they receive the snapshot itself in ReadbackStepAsync.
    Task<GameSnapshot> CaptureMatchReadbackContextAsync(CancellationToken cancellationToken) =>
        CaptureViewAsync(SnapshotView.Tactics, cancellationToken);

    Task<GameSnapshot> CaptureViewAsync(SnapshotView view, CancellationToken cancellationToken = default) =>
        CaptureSnapshotAsync(cancellationToken);

    Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAsync(int count, bool includeLast, CancellationToken cancellationToken) =>
        QueryScheduleAndStandingsAsync(count, cancellationToken);

    Task<GameSnapshot> CaptureLineupSnapshotAsync(int playerId, int slotIndex, CancellationToken cancellationToken = default) =>
        CaptureSnapshotAsync(cancellationToken);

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

    Task<List<LeagueTableRow>> QueryLeagueTableAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new List<LeagueTableRow>());

    Task<List<CompetitionTable>> QueryCompetitionTablesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new List<CompetitionTable>());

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

    /// <summary>Next opponent intelligence. Defaults to the opponent block of the current snapshot.</summary>
    async Task<OpponentIntelSnapshot?> QueryOpponentIntelAsync(OpponentIntelQueryOptions? options = null, CancellationToken cancellationToken = default) =>
        (await CaptureSnapshotAsync(cancellationToken)).NextOpponent;

    // v2.0.0 autonomous gameplay queries
    Task<GameFlowStateSnapshot> QueryGameFlowStateAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new GameFlowStateSnapshot());

    Task<InboxListSnapshot> QueryInboxListAsync(string? filter, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult(new InboxListSnapshot { Filter = filter ?? "all" });

    Task<InboxMessageDetailSnapshot> QueryInboxMessageAsync(string messageId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new InboxMessageDetailSnapshot { Found = false, MessageId = messageId });

    Task<ConversationSnapshot> QueryActiveConversationAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConversationSnapshot());

    Task<MatchDayFlowSnapshot> QueryMatchDayFlowAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new MatchDayFlowSnapshot());

    Task<List<PlayerSnapshot>> QueryDevelopmentSquadAsync(string squad, CancellationToken cancellationToken = default) =>
        Task.FromResult(new List<PlayerSnapshot>());

    Task<SquadRegistrationSnapshot> QuerySquadRegistrationAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new SquadRegistrationSnapshot());

    Task<ShirtNumbersSnapshot> QueryShirtNumbersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new ShirtNumbersSnapshot());

    Task<SaveListSnapshot> QuerySaveListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new SaveListSnapshot());

    Task<PlayerSearchSnapshot> QuerySearchPlayersAsync(string? filterJson, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult(new PlayerSearchSnapshot());

    Task<StaffSearchSnapshot> QuerySearchStaffAsync(string? filterJson, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult(new StaffSearchSnapshot());

    Task<TransferOffersSnapshot> QueryTransferOffersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new TransferOffersSnapshot());

    Task<ContractNegotiationSnapshot> QueryContractNegotiationAsync(string? playerQuery, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ContractNegotiationSnapshot());

    Task<StaffResponsibilitiesSnapshot> QueryStaffResponsibilitiesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new StaffResponsibilitiesSnapshot());

    Task<System.Text.Json.JsonElement> QueryCareerProfileAsync(int playerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(System.Text.Json.JsonSerializer.SerializeToElement(new { found = false }));

    Task<Dictionary<string, string>> QueryClubConfidenceAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new Dictionary<string, string>());

    Task<BoardAndVisionSnapshot> QueryBoardAndVisionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new BoardAndVisionSnapshot());

    Task<ScreenshotResultSnapshot> CaptureScreenshotAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ScreenshotResultSnapshot { Captured = false, FilePath = filePath, Error = "Screenshot capture is not supported by this gateway." });

    Task<ScreenSnapshot> QueryScreenSnapshotAsync(ScreenSnapshotRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Screen snapshots are unavailable in this gateway.");

    Task<UiDiagnosticsProbeSnapshot> QueryUiDiagnosticsProbeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new UiDiagnosticsProbeSnapshot());

    Task<IgePanelStateSnapshot> QueryIgePanelStateAsync(string? requestJson, CancellationToken cancellationToken = default) =>
        Task.FromResult(new IgePanelStateSnapshot { Note = "Official IGE is not supported by this gateway." });

    Task<JobCentreSnapshot> QueryJobCentreAsync(string? requestJson, CancellationToken cancellationToken = default) =>
        Task.FromResult(new JobCentreSnapshot { Note = "Job Centre is not supported by this gateway." });

    Task<WaitForMatchEventResult> WaitForMatchEventAsync(WaitForMatchEventRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new WaitForMatchEventResult { Ok = false, Triggered = false, Reason = "unsupported", Note = "Live match event watching is not supported by this gateway." });

    Task<MatchEventsQueryResult> QueryMatchEventsAsync(long sinceSeq, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult(new MatchEventsQueryResult { Ok = true, IsDuringMatch = false, CursorSeq = sinceSeq });

    Task<GameActionApplyResult> ExecuteStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default);

    Task<GameActionApplyResult> ReadbackStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default);
}
