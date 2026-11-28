namespace Fm27AiAssistant.Core.Models;

public sealed record CoachingPreference
{
    public string Key { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record ConfirmedPlanRecord
{
    public string PlanId { get; init; } = Guid.NewGuid().ToString("N")[..10];
    public string Category { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? ContingencyPlan { get; init; }
    public string GameDate { get; init; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record AppliedActionRecord
{
    public string ProposalId { get; init; } = string.Empty;
    public string MatchId { get; init; } = string.Empty;
    public int? MatchMinute { get; init; }
    public string GameDate { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public AssistantActionKind PrimaryKind { get; init; }
    public VerificationStatus Status { get; init; }
    public string ReadbackSummary { get; init; } = string.Empty;
    public DateTimeOffset AppliedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record DevelopmentWatchItem
{
    public string ItemId { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public int PlayerId { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty; // Youth, Loan, Contract
    public string StatusSummary { get; init; } = string.Empty;
    public string RecommendedAction { get; init; } = string.Empty;
    public string ReviewDate { get; init; } = string.Empty;
    public bool IsUserManaged { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record ConversationTurnRecord
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public string Role { get; init; } = string.Empty; // user | assistant
    public string Content { get; init; } = string.Empty;
    public long? LatencyMs { get; init; }
    public string GameDate { get; init; } = string.Empty;
    public string StageTag { get; init; } = string.Empty; // MainMenu | PreMatch | LiveMatch | PostMatch | Training | SquadManagement
}

public sealed class SaveMemoryDocument
{
    public string SaveBranchKey { get; set; } = string.Empty;
    public SaveIdentity Identity { get; set; } = new();
    public DateTimeOffset LastUpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<CoachingPreference> Preferences { get; set; } = new();

    /// <summary>
    /// Free-form notes scoped strictly to this save branch (SaveBranchKey), edited through
    /// the Agent memory tool. Kept separate from structured preferences so it can be shown
    /// verbatim without leaking across save branches.
    /// </summary>
    public string SaveNotesMarkdown { get; set; } = string.Empty;

    public List<ConfirmedPlanRecord> ConfirmedPlans { get; set; } = new();
    public List<AppliedActionRecord> AppliedActions { get; set; } = new();
    public List<ActionProposal> PendingProposals { get; set; } = new();
    public List<DevelopmentWatchItem> DevelopmentWatchlist { get; set; } = new();
    public List<string> NextMatchCheckpoints { get; set; } = new();
    public List<ConversationTurnRecord> RecentConversation { get; set; } = new();

    // Active conversation window cursor & rolling summary (preserved independently of long-term save memory).
    public int ActiveConversationStartIndex { get; set; }
    public string RollingSummary { get; set; } = string.Empty;
    public int RollingSummaryTurnCount { get; set; }
    public string RollingSummaryLastGameDate { get; set; } = string.Empty;
}
