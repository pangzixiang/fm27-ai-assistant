namespace Fm27AiAssistant.Core.Models;

public sealed record AssistantTurnRequest
{
    public string UserMessage { get; init; } = string.Empty;
    public string TopicHint { get; init; } = "auto"; // auto, prematch, live, postmatch, training, personnel, staff, development
    public bool IncludeSquadAttributes { get; init; } = true;
    public string? ThinkingMode { get; init; } // null/empty = use saved default; otherwise off | low | medium | high | max
}

public sealed record AssistantTurnResponse
{
    public bool Success { get; init; }
    public string AssistantText { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
    public long LatencyMs { get; init; }
    public string ModelUsed { get; init; } = string.Empty;
    public string ThinkingModeUsed { get; init; } = "off";
    public string SaveBranchKey { get; init; } = string.Empty;
    public List<ActionProposal> Proposals { get; init; } = new();
    public List<string> EvidenceSummary { get; init; } = new();
    public List<string> MissingDataNotes { get; init; } = new();
    public bool LlmUnavailableFallbackUsed { get; init; }
}

public sealed record PostMatchTimelineEntry
{
    public int Minute { get; init; }
    public string Source { get; init; } = string.Empty; // AssistantAdjustment | GameEvent
    public string EventType { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public bool HasConcurrentConfoundingEvent { get; init; }
    public string? ImpactNote { get; init; }
}

public sealed record PostMatchReviewSummary
{
    public string MatchId { get; init; } = string.Empty;
    public string OpponentName { get; init; } = string.Empty;
    public string FinalScore { get; init; } = string.Empty;
    public List<PostMatchTimelineEntry> Timeline { get; init; } = new();
    public List<string> NextMatchCheckpoints { get; init; } = new();
}

public sealed record TrainingConflictCheck
{
    public bool HasConflict { get; init; }
    public List<string> Conflicts { get; init; } = new();
    public List<string> PreservedSlots { get; init; } = new();
}

public sealed record PersonnelComparisonItem
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string RoleSummary { get; init; } = string.Empty;
    public string InPossessionEvidence { get; init; } = string.Empty;
    public string OutOfPossessionEvidence { get; init; } = string.Empty;
    public string BudgetAndEligibilityNote { get; init; } = string.Empty;
    public List<string> MissingScoutOrDataItems { get; init; } = new();
    public double TraceableScore { get; init; }
}
