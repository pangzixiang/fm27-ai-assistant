using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Proactive;

public enum ProactiveTriggerKind
{
    MatchScoreChanged,
    MatchRedCard,
    MatchYellowCardRisk,
    MatchFatigueDrop,
    MatchHalfTime,
    MatchDugoutHint,
    PreMatchLineupRisk,
    DoubleGameweekAlert,
    PostMatchSummaryReady,
    GlobalInboxImportant,
    GlobalInjuryAlert,
    GlobalBanAlert,
    GlobalContractExpiry,
    GlobalLoanWatch,
    OnScreenPlayerCard,
    OnScreenRecruitment,
    OnScreenStaff,
    OnScreenTraining,
    GlobalYouthWatch,
    GlobalTransferOffer
}

public sealed record ProactiveEventSignal
{
    public string EventFingerprint { get; init; } = string.Empty;
    public ProactiveTriggerKind Kind { get; init; }
    public string SaveBranchKey { get; init; } = string.Empty;
    public string? MatchId { get; init; }
    public int? MatchMinute { get; init; }
    public int? PlayerId { get; init; }
    public string? PlayerName { get; init; }
    public string? ScreenContextKind { get; init; }
    public string Headline { get; init; } = string.Empty;
    public string EvidenceSummary { get; init; } = string.Empty;
    public int Priority { get; init; } = 2;
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record ProactiveSuggestionCard
{
    public string SuggestionId { get; init; } = Guid.NewGuid().ToString("N")[..10];
    public string SaveBranchKey { get; init; } = string.Empty;
    public ProactiveEventSignal Signal { get; init; } = new();
    public string Summary { get; init; } = string.Empty;
    public ActionProposal? Proposal { get; init; }
    public bool GeneratedByRuleFallback { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public bool IsDismissed { get; set; }
}
