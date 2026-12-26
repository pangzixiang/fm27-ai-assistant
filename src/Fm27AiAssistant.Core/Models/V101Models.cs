namespace Fm27AiAssistant.Core.Models;

public sealed record SetPieceTakerItemSnapshot
{
    public int Order { get; init; }
    public string Name { get; init; } = string.Empty;
    public int? PlayerId { get; init; }
}

public sealed record SetPieceTakerSideSnapshot
{
    public string Side { get; init; } = string.Empty; // "right" | "left"
    public List<SetPieceTakerItemSnapshot> Takers { get; init; } = new();
}

public sealed record SetPieceTakersSnapshot
{
    public string? ActiveKind { get; init; }
    public List<SetPieceTakerSideSnapshot> Sides { get; init; } = new();
    public bool IsOpen { get; init; }
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record PenaltyTakerSnapshot
{
    public int Order { get; init; }
    public string Name { get; init; } = string.Empty;
    public int? PlayerId { get; init; }
    public string? LineupStatus { get; init; }
}

public sealed record PenaltyRuleSnapshot
{
    public string Key { get; init; } = string.Empty; // allow_two_goals | change_already_taken | change_if_missed
    public string Label { get; init; } = string.Empty;
    public bool Enabled { get; init; }
}

public sealed record PenaltiesSnapshot
{
    public List<PenaltyTakerSnapshot> Takers { get; init; } = new();
    public List<PenaltyRuleSnapshot> Rules { get; init; } = new();
    public bool IsOpen { get; init; }
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record CaptainStandInSnapshot
{
    public int Rank { get; init; }
    public string Name { get; init; } = string.Empty;
    public int? PlayerId { get; init; }
}

public sealed record CaptainChoice(int Index, string Name, string Label, bool Enabled);

public sealed record CaptainsSnapshot
{
    public string? CaptainName { get; init; }
    public int? CaptainId { get; init; }
    public string? ViceCaptainName { get; init; }
    public int? ViceCaptainId { get; init; }
    public List<CaptainStandInSnapshot> StandIns { get; init; } = new();
    public bool IsPageOpen { get; init; }
    public bool CanChangeCaptain { get; init; }
    public bool CanChangeViceCaptain { get; init; }
    public bool CanQuickPickStandIns { get; init; }
    public List<CaptainChoice> CaptainChoices { get; init; } = new();
    public List<CaptainChoice> ViceCaptainChoices { get; init; } = new();
    public List<string> CaptainCandidates { get; init; } = new();
    public List<string> ViceCaptainCandidates { get; init; } = new();
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record TrainingWeekStyleItemSnapshot
{
    public string WeekStartDate { get; init; } = string.Empty;
    public string CurrentStyle { get; init; } = string.Empty;
    public bool Editable { get; init; }
}

public sealed record TrainingScheduleOptionSnapshot
{
    public string Id { get; init; } = string.Empty; // "{category}.{index}"
    public string Category { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool Recommended { get; init; }
}

public sealed record TrainingWeekStylesSnapshot
{
    public List<TrainingWeekStyleItemSnapshot> Weeks { get; init; } = new();
    public List<TrainingScheduleOptionSnapshot> VisibleCatalogOptions { get; init; } = new();
    public bool IsPageOpen { get; init; }
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record CoachAreaSummarySnapshot
{
    public string Key { get; init; } = string.Empty;
    public string RecordName { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Workload { get; init; } = string.Empty;
    public int? WorkloadCode { get; init; }
    public double LeadStars { get; init; }
}

public sealed record CoachAssignmentCellSnapshot
{
    public string AreaKey { get; init; } = string.Empty;
    public bool Assigned { get; init; }
    public bool Enabled { get; init; }
    public double Stars { get; init; }
}

public sealed record CoachAssignmentRowSnapshot
{
    public string Name { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public List<CoachAssignmentCellSnapshot> Areas { get; init; } = new();
}

public sealed record CoachAssignmentsSnapshot
{
    public List<CoachAreaSummarySnapshot> Areas { get; init; } = new();
    public List<CoachAssignmentRowSnapshot> Coaches { get; init; } = new();
    public bool CanAutoAssign { get; init; }
    public bool CanClearAll { get; init; }
    public bool IsPageOpen { get; init; }
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record MentoringMemberSnapshot
{
    public int? PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Personality { get; init; } = string.Empty;
}

public sealed record MentoringGroupSnapshot
{
    public int Index { get; init; }
    public string Name { get; init; } = string.Empty;
    public List<MentoringMemberSnapshot> Members { get; init; } = new();
    public bool EmptyConfirmed { get; init; }
}

public sealed record MentoringGroupsSnapshot
{
    public List<MentoringGroupSnapshot> Groups { get; init; } = new();
    public bool IsPageOpen { get; init; }
    public bool CanAddGroup { get; init; }
    public bool CanAutoAssign { get; init; }
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record PlayerTraitOptionSnapshot
{
    public string Name { get; init; } = string.Empty;
    public string Shown { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
}

public sealed record PlayerTraitsSnapshot
{
    public string? PlayerName { get; init; }
    public int? PlayerId { get; init; }
    public string? CurrentTraining { get; init; }
    public List<PlayerTraitOptionSnapshot> RemovableTraits { get; init; } = new();
    public List<PlayerTraitOptionSnapshot> TeachableTraits { get; init; } = new();
    public bool IsPageOpen { get; init; }
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record OppositionInstructionFieldSnapshot
{
    public string Value { get; init; } = string.Empty;
    public List<string> Choices { get; init; } = new();
}

public sealed record OppositionPlayerInstructionsSnapshot
{
    public string Name { get; init; } = string.Empty;
    public OppositionInstructionFieldSnapshot Marking { get; init; } = new();
    public OppositionInstructionFieldSnapshot Pressing { get; init; } = new();
    public OppositionInstructionFieldSnapshot Tackling { get; init; } = new();
    public OppositionInstructionFieldSnapshot Foot { get; init; } = new();
}

public sealed record OppositionInstructionsSnapshot
{
    public string? NextCompetition { get; init; }
    public string? NextOpponent { get; init; }
    public bool IsFriendly { get; init; }
    public bool HasNextMatch { get; init; }
    public List<OppositionPlayerInstructionsSnapshot> Players { get; init; } = new();
    public bool CanApplyAdvice { get; init; }
    public bool CanClear { get; init; }
    public bool IsPageOpen { get; init; }
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record NavigationResultSnapshot
{
    public bool Navigated { get; init; }
    public string Screen { get; init; } = string.Empty;
    public string? Target { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool PageReady { get; init; } = true;
    public string Route { get; init; } = "none";
    public List<string> AvailableEntries { get; init; } = new();
}
