namespace Fm27AiAssistant.Core.Models;

public enum AssistantActionKind
{
    ToggleTeamTacticalTweak,
    TogglePlayerTacticalTweak,
    ApplyPreMatchLineupSlot,
    ApplyPreMatchRole,
    ApplyPreMatchTacticSlot,
    ApplyPreMatchTeamInstruction,
    ApplyTeamTrainingSession,
    ApplyIndividualTraining,
    MakeMatchSubstitution,
    InitializeTacticAndLineup,
    InitializeSetPieces,
    ApplyTeamTrainingIntensity,
    SetTacticStyle,
    SetTacticMentality,
    ApplyPlayerInstruction,
    SwitchTacticSlot,
    CopyTacticSlot,
    ClearTacticSlot,
    DeleteSavedTactic,
    ApplySetPieceRoutine,
    ClearIndividualTraining,
    ManageSetPieceTakers,
    ManagePenalties,
    ManageCaptains,
    SetTrainingWeekStyle,
    ManageCoachAssignments,
    ManageMentoringGroups,
    ManagePlayerTrait,
    ManageOppositionInstructions,
    // v2.0.0 pure-MCP autonomous gameplay actions
    AdvanceGame,
    RespondDialog,
    RespondInboxMessage,
    RespondConversation,
    ControlMatchFlow,
    HandleDugoutAdvice,
    ResetMatchTweaks,
    ManageSquadRegistration,
    ManageShirtNumbers,
    ManageSaveGame,
    RespondTransferOffer,
    SubmitTransferOrLoanBid,
    ManagePlayerTransferStatus,
    ManageContractOffer,
    ManageStaffResponsibility,
    ManageStaffAction,
    SubmitBoardRequest,
    ManagePlayerInteraction,
    ManageShortlistAndScouting,
    MovePlayerSquad,
    ApplyIgeEdit,
    ApplyIgeQuickAction,
    ApplyManagerCareerAction
}

public enum VerificationStatus
{
    PendingConfirmation,
    PendingInGame,
    Applied,
    Unverified,
    Stale,
    Rejected,
    PartialStopped,
    Failed,
    Cancelled
}

public sealed record ActionDiffItem
{
    public string Target { get; init; } = string.Empty;
    public string Field { get; init; } = string.Empty;
    public string Before { get; init; } = string.Empty;
    public string After { get; init; } = string.Empty;
    public string? InPossessionRole { get; init; }
    public string? OutOfPossessionRole { get; init; }
    public string Reason { get; init; } = string.Empty;
}

public sealed record ActionStep
{
    public string StepId { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public AssistantActionKind Kind { get; init; }
    public string Title { get; init; } = string.Empty;
    public Dictionary<string, string> Parameters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public ActionDiffItem Diff { get; init; } = new();
    public bool RequiresDuringMatch { get; init; }
    public bool RequiresOutsideMatch { get; init; }
    public int? TargetPlayerId { get; init; }
    public bool IsToggleAction => Kind is AssistantActionKind.ToggleTeamTacticalTweak or AssistantActionKind.TogglePlayerTacticalTweak;
}

public sealed record ActionProposal
{
    public string ProposalId { get; init; } = Guid.NewGuid().ToString("N")[..10];
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string SaveBranchKey { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty; // PreMatch, LiveMatch, Training, Personnel
    public string Title { get; init; } = string.Empty;
    public string Rationale { get; init; } = string.Empty;
    public string? ExpectedMatchFingerprint { get; init; }
    public int? ProposedAtMatchMinute { get; init; }
    public string? ProposedAtScore { get; init; }
    public bool IsProactive { get; init; }
    public List<ActionStep> Steps { get; init; } = new();
    public List<string> EvidenceNotes { get; init; } = new();
    public List<string> MissingDataNotes { get; init; } = new();
    public List<string> PreApplyWarnings { get; init; } = new();
    public VerificationStatus Status { get; init; } = VerificationStatus.PendingConfirmation;
}

public sealed record StepExecutionOutcome
{
    public string StepId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public VerificationStatus Status { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? ReadbackBefore { get; init; }
    public string? ReadbackAfter { get; init; }
    public bool SubmittedToGame { get; init; }
    public bool ReadbackUnsupported { get; init; }
    public string? Verification { get; init; }
    public bool? AlreadyConfigured { get; init; }
    public string? NextAction { get; init; }
    /// <summary>Action-specific, explicitly selected facts. Never include the raw request or game snapshot.</summary>
    public System.Text.Json.JsonElement? Evidence { get; init; }
    /// <summary>Original receipt retained when a subsequent observation replaces its message or readback.</summary>
    public System.Text.Json.JsonElement? InitialEvidence { get; init; }
    public string? InitialMessage { get; init; }
    public string? InitialReadbackAfter { get; init; }
}

public sealed record ActionExecutionResult
{
    public string ProposalId { get; init; } = string.Empty;
    public DateTimeOffset ExecutedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public VerificationStatus OverallStatus { get; init; }
    public string Summary { get; init; } = string.Empty;
    public bool RequiresRefreshAndRegenerate { get; init; }
    public string? StaleReason { get; init; }
    public List<StepExecutionOutcome> StepOutcomes { get; init; } = new();
    public GameSnapshot? ReadbackSnapshot { get; init; }
}
