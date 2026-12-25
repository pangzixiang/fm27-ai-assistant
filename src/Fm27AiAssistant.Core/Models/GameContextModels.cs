using System.Security.Cryptography;
using System.Text;

namespace Fm27AiAssistant.Core.Models;

public sealed record SaveIdentity
{
    public string ClubId { get; init; } = string.Empty;
    public string ClubName { get; init; } = string.Empty;
    public string ManagerName { get; init; } = string.Empty;
    public string SaveFileName { get; init; } = string.Empty;
    public string SaveBranchFingerprint { get; init; } = string.Empty;
    public string GameVersion { get; init; } = string.Empty;
    public string Language { get; init; } = "schinese";

    public bool IsLoaded => !string.IsNullOrWhiteSpace(ClubName) || !string.IsNullOrWhiteSpace(SaveFileName) || !string.IsNullOrWhiteSpace(SaveBranchFingerprint);

    /// <summary>
    /// Stable per-save-branch key that isolates even two save branches of the exact same club.
    /// </summary>
    public string SaveBranchKey
    {
        get
        {
            var raw = $"{ClubId}|{ClubName}|{SaveFileName}|{SaveBranchFingerprint}";
            if (string.IsNullOrWhiteSpace(raw.Replace("|", string.Empty)))
            {
                return "no-save";
            }

            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw.Trim().ToLowerInvariant()));
            var hash = Convert.ToHexString(bytes)[..12].ToLowerInvariant();
            var slug = Sanitize(string.IsNullOrWhiteSpace(SaveFileName) ? ClubName : SaveFileName);
            return $"{slug}-{hash}";
        }
    }

    private static string Sanitize(string input)
    {
        var sb = new StringBuilder();
        foreach (var ch in input)
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }

            if (sb.Length >= 28)
            {
                break;
            }
        }

        var res = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(res) ? "save" : res;
    }
}

public sealed record AttributeValue
{
    public string Name { get; init; } = string.Empty;
    public int? Exact { get; init; }
    public int? Min { get; init; }
    public int? Max { get; init; }
    public string? TextDescription { get; init; }

    public bool IsMaskedRange => Exact is null && (Min is not null || Max is not null);
    public bool IsTextOnly => Exact is null && Min is null && Max is null && !string.IsNullOrWhiteSpace(TextDescription);

    public string FormatDisplay()
    {
        if (Exact is not null)
        {
            return Exact.Value.ToString();
        }

        if (Min is not null && Max is not null)
        {
            return $"{Min}-{Max}";
        }

        if (Min is not null)
        {
            return $"{Min}+";
        }

        if (Max is not null)
        {
            return $"<={Max}";
        }

        return string.IsNullOrWhiteSpace(TextDescription) ? "未知" : TextDescription;
    }
}

public sealed record PlayerSnapshot
{
    public int PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? EnglishName { get; init; }
    public int Age { get; init; }
    public string Position { get; init; } = string.Empty;
    public int? Condition { get; init; }
    public int? Sharpness { get; init; }
    public string? Morale { get; init; }
    public bool IsInjured { get; init; }
    public bool IsSuspended { get; init; }
    public bool IsIneligible { get; init; }
    public string? EligibilityNote { get; init; }
    public bool HasYellowCard { get; init; }
    public bool HasRedCard { get; init; }
    public int? SelectionSlotIndex { get; init; }
    public string? BestRole { get; init; }
    public string? BestOopRole { get; init; }
    public string? InPossessionRoleFit { get; init; }
    public string? OutOfPossessionRoleFit { get; init; }
    public string? TacticalEffectiveness { get; init; }
    public double? AverageRating { get; init; }
    public int? MinutesPlayed { get; init; }
    public string? ContractExpiry { get; init; }
    public string? WageText { get; init; }
    public string? AgreedPlayingTime { get; init; }
    public string? InjuryDescription { get; init; }
    public IndividualTrainingRecord? IndividualTraining { get; init; }
    public string? EstimatedCostText { get; init; }
    public string? ScoutKnowledgePercent { get; init; }
    public string? ScoutGrade { get; init; }
    public string? SquadMembership { get; init; }
    public bool IsYouthProspect { get; init; }
    /// <summary>Origin of the data, e.g. profile, squad, development, search, binding or recruitment_row.</summary>
    public string? Source { get; init; }
    /// <summary>True for a native player card. Reading a bound squad or recruitment row does not open one.</summary>
    public bool ProfileOpened { get; init; } = true;
    public bool IsOnLoan { get; init; }
    public string? LoanClub { get; init; }
    public string? LoanReportSummary { get; init; }
    public Dictionary<string, AttributeValue> Attributes { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    // Omniscient profile (FM27 27.1.1 SI.Bindable.PersonReference, no page switch and no IGE DLC required).
    public Dictionary<string, AttributeValue> HiddenAttributes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, AttributeValue> PositionalAbilities { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string? Personality { get; init; }
    public int? Fatigue { get; init; }
    public int? OverallInjuryRisk { get; init; }
    public int? PerceivedPotential { get; init; }
    public int? CurrentAbility { get; init; }
    public int? PotentialAbility { get; init; }
    public string? CurrentAbilityStarRange { get; init; }
    public string? PotentialAbilityStarRange { get; init; }
    public string? TransferValueRange { get; init; }
    public List<string> RiskNotes { get; init; } = new();
    public bool HasOmniscientProfile { get; init; }
    public bool IgeReadsEnabled { get; init; }
    public bool IgeDataAvailable { get; init; }
    public string? OmniscientSource { get; init; }

    public List<string> UnknownScoutFields { get; init; } = new();
}

public sealed record RoleOptionSnapshot
{
    public string Code { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
}

public sealed record TacticSlotSnapshot
{
    public int SlotIndex { get; init; }
    public string PositionLabel { get; init; } = string.Empty;
    public string InPossessionRole { get; init; } = string.Empty;
    public string OutOfPossessionRole { get; init; } = string.Empty;
    public int? PlayerId { get; init; }
    public string? PlayerName { get; init; }
    public string? Effectiveness { get; init; }
}

public sealed record TacticSlotInfo
{
    public bool AvailabilityKnown { get; init; } = true;
    public int Slot { get; init; }
    public string Name { get; init; } = string.Empty;
    public bool Valid { get; init; }
    public bool Active { get; init; }
}

public sealed record InstructionOptionSnapshot
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
}

public sealed record InstructionSettingSnapshot
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Phase { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public int? ValueId { get; init; }
    public bool Locked { get; init; }
    public List<InstructionOptionSnapshot> Options { get; init; } = new();
}

public sealed record PlayerInstructionsSnapshot
{
    public int SlotIndex { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public string Position { get; init; } = string.Empty;
    public List<InstructionSettingSnapshot> Instructions { get; init; } = new();
}

public sealed record TacticDetailSnapshot
{
    public List<InstructionSettingSnapshot> TeamInstructions { get; init; } = new();
    public List<PlayerInstructionsSnapshot> Players { get; init; } = new();
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record SetPieceDutySnapshot
{
    public string Place { get; init; } = string.Empty;
    public string Group { get; init; } = string.Empty;
    public string Task { get; init; } = string.Empty;
    public string? Otherwise { get; init; }
    public List<string> Choices { get; init; } = new();
    public List<string> OtherwiseChoices { get; init; } = new();
}

public sealed record SetPieceRoutineSnapshot
{
    public string Kind { get; init; } = string.Empty;
    public string? Delivery { get; init; }
    public string? Aim { get; init; }
    public List<string> AimChoices { get; init; } = new();
    public string? Taker { get; init; }
    public List<SetPieceDutySnapshot> Duties { get; init; } = new();
    public string? NavigationHint { get; init; }
}

public sealed record SetPieceOverviewSnapshot
{
    public bool NeedsSetup { get; init; }
    public List<SetPieceRoutineSnapshot> Routines { get; init; } = new();
    public string? NavigationHint { get; init; }
    public string? Error { get; init; }
}

public sealed record TacticSnapshot
{
    public int ActiveSlot { get; init; } = 1;
    public int TacticCount { get; init; }
    public List<TacticSlotInfo> TacticSlots { get; init; } = new();
    public string TacticName { get; init; } = string.Empty;
    public string TacticalStyle { get; init; } = string.Empty;
    public string Mentality { get; init; } = string.Empty;
    public string InPossessionFormation { get; init; } = string.Empty;
    public string OutOfPossessionFormation { get; init; } = string.Empty;
    public string? OverallEffectiveness { get; init; }
    public Dictionary<int, string> AvailableSlots { get; init; } = new();
    public List<TacticSlotSnapshot> Starters { get; init; } = new();
    public List<TacticSlotSnapshot> Bench { get; init; } = new();
    public List<string> TeamInstructions { get; init; } = new();
    public List<RoleOptionSnapshot> InPossessionRoleOptions { get; init; } = new();
    public List<RoleOptionSnapshot> OutOfPossessionRoleOptions { get; init; } = new();
    public bool NeedsSetPieceSetup { get; init; }
}

public sealed record MatchTweakOption
{
    public string TweakId { get; init; } = string.Empty;
    public int NumericId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public List<string> ConflictsWith { get; init; } = new();
    public List<string> AffectedInstructions { get; init; } = new();
}

public sealed record PendingTweakOperation
{
    public string TweakId { get; init; } = string.Empty;
    public string Operation { get; init; } = string.Empty; // Apply / Remove
    public int? TargetPlayerIndex { get; init; } // Native match roster index, excluding empty bench seats.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? TargetPlayerId { get; init; }
}

public sealed record MatchEventEntry
{
    public int Minute { get; init; }
    public string EventType { get; init; } = string.Empty; // Goal, Chance, Sub, YellowCard, RedCard, OpponentShapeChange, TweakApplied
    public string Team { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public int? PlayerId { get; init; }
}

/// <summary>One side's live in-match technical statistics as read from FM27's Match stats binding.</summary>
public sealed record LiveMatchTeamStatsSnapshot
{
    /// <summary>Ball possession percentage (0-100).</summary>
    public int? Possession { get; init; }
    public int? Shots { get; init; }
    public int? ShotsOnTarget { get; init; }
    public double? ExpectedGoals { get; init; }
    public int? Corners { get; init; }
    public int? Fouls { get; init; }
    public int? Offsides { get; init; }
    public int? YellowCards { get; init; }
    public int? RedCards { get; init; }
    public int? PassesCompleted { get; init; }
    public int? PassesAttempted { get; init; }
    /// <summary>Pass completion percentage (0-100).</summary>
    public int? PassCompletionPercent { get; init; }
    public int? TacklesWon { get; init; }
    public int? ClearCutChances { get; init; }
    public int? HalfChances { get; init; }
    public int? Saves { get; init; }
    /// <summary>Non-empty raw statistics FM27 exposed that have no typed field yet, kept for extension.</summary>
    public Dictionary<string, string> Raw { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Both sides' live in-match technical statistics plus where they came from.</summary>
public sealed record LiveMatchStatsSnapshot
{
    public LiveMatchTeamStatsSnapshot Home { get; init; } = new();
    public LiveMatchTeamStatsSnapshot Away { get; init; } = new();
    /// <summary>match.stats when the live binding produced data, otherwise none.</summary>
    public string Source { get; init; } = "none";
    public int CapturedMinute { get; init; }

    public bool HasAnyData =>
        Home.Possession is not null || Home.Shots is not null || Home.ShotsOnTarget is not null ||
        Home.ExpectedGoals is not null || Home.Corners is not null || Home.Fouls is not null ||
        Home.Offsides is not null || Home.YellowCards is not null || Home.RedCards is not null ||
        Home.PassesCompleted is not null || Home.PassesAttempted is not null ||
        Home.PassCompletionPercent is not null || Home.TacklesWon is not null ||
        Home.ClearCutChances is not null || Home.HalfChances is not null || Home.Saves is not null ||
        Home.Raw.Count > 0 ||
        Away.Possession is not null || Away.Shots is not null || Away.ShotsOnTarget is not null ||
        Away.ExpectedGoals is not null || Away.Corners is not null || Away.Fouls is not null ||
        Away.Offsides is not null || Away.YellowCards is not null || Away.RedCards is not null ||
        Away.PassesCompleted is not null || Away.PassesAttempted is not null ||
        Away.PassCompletionPercent is not null || Away.TacklesWon is not null ||
        Away.ClearCutChances is not null || Away.HalfChances is not null || Away.Saves is not null ||
        Away.Raw.Count > 0;
}

/// <summary>Best-effort live readback of one opposing player during a match.</summary>
public sealed record LiveMatchOpponentPlayerSnapshot
{
    public int? PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Position { get; init; } = string.Empty;
    public int? Condition { get; init; }
    public double? Rating { get; init; }
    public bool HasYellowCard { get; init; }
    public bool HasRedCard { get; init; }
    public bool IsInjured { get; init; }
    public bool IsSubbedOff { get; init; }
    public bool IsSubbedOn { get; init; }
}

public sealed record LiveMatchInjuredPlayerSnapshot
{
    public int PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Position { get; init; } = string.Empty;
    public int? SlotIndex { get; init; }
    public int? Condition { get; init; }
    /// <summary>Major (forced off / red cross), Minor (knock / orange cross), or Injured.</summary>
    public string Severity { get; init; } = "Injured";
    public bool MustSubOff { get; init; }
    /// <summary>binding, commentary, visible-bar or tactics-table.</summary>
    public string Source { get; init; } = "binding";
}

public sealed record LiveMatchPendingSubstitutionSnapshot
{
    public int SlotIndex { get; init; }
    public int IncomingPlayerId { get; init; }
    public string IncomingPlayerName { get; init; } = string.Empty;
    /// <summary>Slot of the outgoing player before staging. SlotIndex is the current native strip row.</summary>
    public int? OutgoingSlotIndex { get; init; }
    public int? OutgoingPlayerId { get; init; }
    public string? OutgoingPlayerName { get; init; }
    public string Position { get; init; } = string.Empty;
}

public sealed record MatchSnapshot
{
    public bool IsDuringMatch { get; init; }
    public string MatchId { get; init; } = string.Empty;
    public string Period { get; init; } = string.Empty;
    public int Minute { get; init; }
    public string MatchTimeText { get; init; } = string.Empty;
    public string HomeTeam { get; init; } = string.Empty;
    public string AwayTeam { get; init; } = string.Empty;
    public bool HumanIsHome { get; init; } = true;
    public int HomeScore { get; init; }
    public int AwayScore { get; init; }
    public bool IsPlaying { get; init; }
    public bool IsPaused { get; init; }
    public string ActiveMatchScreen { get; init; } = string.Empty;
    public string Commentary { get; init; } = string.Empty;
    public string? OpponentShapeNote { get; init; }
    public string? DugoutHint { get; init; }
    public int? SubsRemaining { get; init; }
    public int? SubsUsed { get; init; }
    public int? SubsAllowed { get; init; }
    public int? SubstitutionStoppagesRemaining { get; init; }
    public int? NativeSubsRemaining { get; init; }
    public bool? CanMakeSubstitution { get; init; }
    public bool HasLiveLineupReadback { get; init; }
    /// <summary>True only when the PlayersList*/playerinfo binding tree produced the lineup.</summary>
    public bool HasBindingLineupReadback { get; init; }
    /// <summary>binding, visible-bar or none.</summary>
    public string LineupSource { get; init; } = "none";
    public List<VisibleLineupRow> VisibleStarters { get; init; } = new();
    public List<VisibleLineupRow> VisibleBench { get; init; } = new();
    public List<string> UnparsedLineupRows { get; init; } = new();
    public List<string> SentOff { get; init; } = new();
    public List<string> InjuryHints { get; init; } = new();
    /// <summary>Structured list of human team players currently injured on the pitch (forced-off first).</summary>
    public List<LiveMatchInjuredPlayerSnapshot> InjuredPlayers { get; init; } = new();
    /// <summary>Unconfirmed/pending substitutions staged on starter slots in the in-match tactics overlay.</summary>
    public List<LiveMatchPendingSubstitutionSnapshot> PendingSubstitutions { get; init; } = new();
    /// <summary>Confirmed substitute appearances, including players subsequently taken off.</summary>
    public List<int> UsedSubstituteIds { get; init; } = new();
    public List<PlayerSnapshot> KickoffLineup { get; init; } = new();
    public List<PlayerSnapshot> Bench { get; init; } = new();
    public List<MatchTweakOption> AvailableTeamTweaks { get; init; } = new();
    public List<MatchTweakOption> AvailablePlayerTweaks { get; init; } = new();
    public List<string> ActiveTeamTweaks { get; init; } = new();
    public List<PendingTweakOperation> PendingTeamTweaks { get; init; } = new();
    public List<PendingTweakOperation> ActivePlayerTweaks { get; init; } = new();
    public List<PendingTweakOperation> PendingPlayerTweaks { get; init; } = new();
    public List<MatchEventEntry> RecentEvents { get; init; } = new();
    public Dictionary<string, string> Stats { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Live technical statistics for both sides; null when FM27 exposed no readable match stats.</summary>
    public LiveMatchStatsSnapshot? LiveStats { get; init; }
    /// <summary>Best-effort opposing players; empty when FM27 exposed none. Never blocks the main read.</summary>
    public List<LiveMatchOpponentPlayerSnapshot> OpponentLineup { get; init; } = new();
    /// <summary>Current in-match mentality as shown by FM27.</summary>
    public string? Mentality { get; init; }
    /// <summary>Mentality options FM27 currently offers on the visible in-match dropdown.</summary>
    public List<string> AvailableMentalities { get; init; } = new();
    /// <summary>False while FM27 locks the mentality dropdown (shouts / just-changed cooldown).</summary>
    public bool? MentalityDropdownEnabled { get; init; }
    /// <summary>1-based active tactic slot during the match.</summary>
    public int? ActiveTacticSlot { get; init; }
    public List<TacticSlotInfo> TacticSlots { get; init; } = new();

    public string StateFingerprint =>
        $"{MatchId}|{Period}|{HomeScore}-{AwayScore}|Lineup:{string.Join(",", KickoffLineup.Select(p => p.PlayerId))}|Screen:{ActiveMatchScreen}";
}

public sealed record OpponentRecentMatchSnapshot
{
    public string Date { get; init; } = string.Empty;
    public string Competition { get; init; } = string.Empty;
    public string HomeTeam { get; init; } = string.Empty;
    public string AwayTeam { get; init; } = string.Empty;
    public string Score { get; init; } = string.Empty;
    public string Result { get; init; } = string.Empty;
    public bool IsHome { get; init; }
}

public sealed record OpponentPlayerBriefSnapshot
{
    public int PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Position { get; init; } = string.Empty;
    public int Age { get; init; }
    public double? AverageRating { get; init; }
    public bool IsInjured { get; init; }
    public string? InjuryDescription { get; init; }
    public bool IsSuspended { get; init; }
    public string? BestRole { get; init; }
    public string? BestOopRole { get; init; }
}

public sealed record OpponentAnalystStatSnapshot
{
    public string Label { get; init; } = string.Empty;
    public string ShortLabel { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
}

public sealed record OpponentAnalystTileSnapshot
{
    public string Name { get; init; } = string.Empty;
    public string? Verdict { get; init; }
    public List<OpponentAnalystStatSnapshot> Stats { get; init; } = new();
}

public sealed record OpponentInboxReportSnapshot
{
    public string MessageId { get; init; } = string.Empty;
    public string Date { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Sender { get; init; } = string.Empty;
    public string ReportType { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
}

public sealed record OpponentIntelQueryOptions
{
    public bool IncludeSquad { get; init; } = true;
    public bool IncludeRecentMatches { get; init; } = true;
    public bool IncludeReportPage { get; init; } = true;
    public bool IncludeInboxReports { get; init; } = true;
    public bool IncludeOppositionInstructions { get; init; } = false;
}

public sealed record OpponentIntelSnapshot
{
    public string OpponentName { get; init; } = string.Empty;
    public bool IsHomeMatch { get; init; }
    public string Competition { get; init; } = string.Empty;
    public string MatchDate { get; init; } = string.Empty;
    public string? InPossessionFormation { get; init; }
    public string? OutOfPossessionFormation { get; init; }
    public string? TacticalStyle { get; init; }
    public string? PressingTendency { get; init; }
    public List<string> RecentFormEvidence { get; init; } = new();
    public List<string> ExploitableAreas { get; init; } = new();
    public List<string> MissingDataNotes { get; init; } = new();

    public string? OpponentId { get; init; }
    public string? KickoffTime { get; init; }
    public int? DaysUntilMatch { get; init; }
    public bool IsFriendly { get; init; }
    public string? LeaguePosition { get; init; }
    public string? MediaExpectedPosition { get; init; }
    public string? ManagerName { get; init; }
    public string? ThreatAssessment { get; init; }
    public string? RecentForm { get; init; }
    public string? RecentFormAllComps { get; init; }
    public string? TopScorer { get; init; }
    public string? TopAssists { get; init; }
    public string? HighestAverageRating { get; init; }
    public List<OpponentRecentMatchSnapshot> RecentMatches { get; init; } = new();
    public List<OpponentPlayerBriefSnapshot> KeyPlayers { get; init; } = new();
    public List<OpponentPlayerBriefSnapshot> InjuredOrSuspendedPlayers { get; init; } = new();
    public List<string> SquadNews { get; init; } = new();
    public List<string> PreviousMeetings { get; init; } = new();
    public List<OpponentAnalystTileSnapshot> AnalystTiles { get; init; } = new();
    public List<OpponentInboxReportSnapshot> InboxReports { get; init; } = new();
    public OppositionInstructionsSnapshot? OppositionInstructions { get; init; }
    public bool ReportPageRead { get; init; }
    public bool InboxReportsRead { get; init; }
    public bool OppositionInstructionsRead { get; init; }
    public List<string> SourcesUsed { get; init; } = new();

    public bool IsComplete => MissingDataNotes.Count == 0
        && !string.IsNullOrWhiteSpace(InPossessionFormation)
        && (!string.IsNullOrWhiteSpace(OutOfPossessionFormation) || ReportPageRead || AnalystTiles.Count > 0 || InboxReports.Count > 0);
}

public sealed record TrainingSessionSlot
{
    public string DayOfWeek { get; init; } = string.Empty;
    public string Date { get; init; } = string.Empty;
    public int SlotIndex { get; init; } // 0 = Session 1, 1 = Session 2, 2 = Extra
    public string SessionName { get; init; } = string.Empty;
    public bool IsMatchSlot { get; init; }
    public bool IsRecoverySlot { get; init; }
    public bool IsLocked { get; init; }
}

public sealed record IndividualTrainingRecord
{
    public string? InPossessionRole { get; init; }
    public string? OutOfPossessionRole { get; init; }
    public int PlayerId { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public string PositionRoleFocus { get; init; } = string.Empty;
    public string AdditionalFocus { get; init; } = string.Empty;
    public string Intensity { get; init; } = string.Empty;
    public int? IntensityCode { get; init; }
    public bool? IsIntensityAutomatic { get; init; }
    public bool? CanEditIntensity { get; init; }
    public double? TrainingRating { get; init; }
}

public sealed record TeamTrainingIntensitySetting
{
    public int ConditionBand { get; init; }
    public int Level { get; init; }
    public string DisplayName { get; init; } = string.Empty;
}

public sealed record TrainingSnapshot
{
    public string WeekLabel { get; init; } = string.Empty;
    public bool IsDelegatedToStaff { get; init; }
    public int MatchesThisWeek { get; init; }
    public List<TrainingSessionSlot> WeeklySchedule { get; init; } = new();
    public List<TeamTrainingIntensitySetting> TeamIntensitySettings { get; init; } = new();
    public List<IndividualTrainingRecord> IndividualPlans { get; init; } = new();
}

public sealed record StaffMemberSnapshot
{
    public int StaffId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string Department { get; init; } = string.Empty; // Coaching, Scouting, Analysis, Medical
    public bool IsCurrentClubStaff { get; init; }
    public string? WageText { get; init; }
    public string? CompensationText { get; init; }
    public List<string> AssignedCategories { get; init; } = new();
    public Dictionary<string, AttributeValue> Attributes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record StaffOverviewSnapshot
{
    public int? StaffSourceCount { get; init; }
    public bool StaffComplete => StaffSourceCount == CurrentStaff.Count &&
        CurrentStaff.All(p => p.StaffId > 0 && !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.Role)) &&
        CurrentStaff.Select(p => p.StaffId).Distinct().Count() == CurrentStaff.Count;
    public List<StaffMemberSnapshot> CurrentStaff { get; init; } = new();
    public List<StaffMemberSnapshot> CandidateStaff { get; init; } = new();
    public Dictionary<string, string> CategoryCoverage { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string? StaffBudgetSummary { get; init; }
}

public sealed record ScoutingOverviewSnapshot
{
    public string? TransferBudgetText { get; init; }
    public string? WageBudgetRemainingText { get; init; }
    public string? ScoutingBudgetText { get; init; }
    public List<string> RegistrationRules { get; init; } = new();
    public List<PlayerSnapshot> Candidates { get; init; } = new();
}

public sealed record PostMatchReportSnapshot
{
    public string MatchId { get; init; } = string.Empty;
    public string MatchDate { get; init; } = string.Empty;
    public string OpponentName { get; init; } = string.Empty;
    public string FinalScore { get; init; } = string.Empty;
    public Dictionary<string, string> DataHubSummary { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<MatchEventEntry> Events { get; init; } = new();
    public List<string> OfficialAnalysisNotes { get; init; } = new();
}

public sealed record InboxMessageSnapshot
{
    public string? MessageId { get; init; }
    public string Subject { get; init; } = string.Empty;
    public string Sender { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public bool IsUnread { get; init; } = true;
    public bool? IsImportant { get; init; }
}

public sealed record InjuryAlertSnapshot
{
    public int PlayerId { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string? InjuryDate { get; init; }
    public string? ExpectedReturn { get; init; }
    public int? DaysOut { get; init; }
}

public sealed record BanAlertSnapshot
{
    public int PlayerId { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public string Competition { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string? MatchesRemaining { get; init; }
    public int? DaysRemaining { get; init; }
    public string? Scope { get; init; }
}

public sealed record LoanPlayerSnapshot
{
    public int PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string LoanClub { get; init; } = string.Empty;
    public string? Position { get; init; }
    public int Age { get; init; }
    public string? StartDate { get; init; }
    public string? EndDate { get; init; }
    public int? Appearances { get; init; }
    public int? Goals { get; init; }
    public int? Assists { get; init; }
    public string? AverageRating { get; init; }
    public List<string> ReportComments { get; init; } = new();
    public string? ReportSummary { get; init; }
}

public sealed record TransferTargetSnapshot
{
    public int PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Club { get; init; }
    public string? Position { get; init; }
    public string? ValueText { get; init; }
    public string? Priority { get; init; }
}

public sealed record GlobalAlertsSnapshot
{
    public int UnreadMessages { get; init; }
    public int PortalUnreadMessages { get; init; }
    public List<InboxMessageSnapshot> UnreadMessageItems { get; init; } = new();
    public List<InjuryAlertSnapshot> Injuries { get; init; } = new();
    public List<BanAlertSnapshot> Bans { get; init; } = new();
    public List<LoanPlayerSnapshot> PlayersOutOnLoan { get; init; } = new();
    public List<PlayerSnapshot> DevelopmentOnesToWatch { get; init; } = new();
    public List<TransferTargetSnapshot> PlayerTargets { get; init; } = new();
    public List<string> DebtsAndLoans { get; init; } = new();
    public int DaysUntilYouthIntake { get; init; }
    public int PlayersAvailableForTraining { get; init; }
    public string? DevelopmentLoanReportText { get; init; }
    public string? CustomTrainingScheduleName { get; init; }
    public string? TrainingCalendarSummary { get; init; }
    public List<TrainingSessionSlot> CalendarSessions { get; init; } = new();
    public List<string> MissingDataNotes { get; init; } = new();

    public bool HasData => UnreadMessages > 0 || PortalUnreadMessages > 0 || UnreadMessageItems.Count > 0 ||
        Injuries.Count > 0 || Bans.Count > 0 || PlayersOutOnLoan.Count > 0 || DevelopmentOnesToWatch.Count > 0 ||
        PlayerTargets.Count > 0 || DebtsAndLoans.Count > 0 || DaysUntilYouthIntake > 0 ||
        PlayersAvailableForTraining > 0 || CalendarSessions.Count > 0;
}

public sealed record ScreenContextSnapshot
{
    public string Kind { get; init; } = "None"; // PlayerCard, PlayerDatabase, StaffDatabase, TrainingCalendar, Recruitment, MatchDay, None
    public string? ScreenTitle { get; init; }
    public PlayerSnapshot? FocusPlayer { get; init; }
    public List<PlayerSnapshot> VisiblePlayers { get; init; } = new();
    public List<string> VisibleStaffNames { get; init; } = new();
    public string? TrainingWeekLabel { get; init; }
    public string? NavigationHint { get; init; }
    public bool HasFocus => FocusPlayer is not null || VisiblePlayers.Count > 0 || VisibleStaffNames.Count > 0 ||
        !string.IsNullOrWhiteSpace(TrainingWeekLabel);
}

public enum SnapshotView { Full, Match, Tactics, Squad, Training }

public sealed record GameSnapshot
{
    public int? SquadSourceCount { get; init; }
    public bool SquadTruncated { get; init; }
    public DateTimeOffset CapturedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public SaveIdentity Save { get; init; } = new();
    public string CurrentDate { get; init; } = string.Empty;
    public string ContinueFlowState { get; init; } = string.Empty;
    public string ActiveScreen { get; init; } = string.Empty;
    public bool CanApplyWrites { get; init; } = true;
    public MatchSnapshot Match { get; init; } = new();
    public OpponentIntelSnapshot? NextOpponent { get; init; }
    public TacticSnapshot Tactic { get; init; } = new();
    public List<PlayerSnapshot> Squad { get; init; } = new();
    public TrainingSnapshot Training { get; init; } = new();
    public ScoutingOverviewSnapshot Scouting { get; init; } = new();
    public StaffOverviewSnapshot Staff { get; init; } = new();
    public GlobalAlertsSnapshot Alerts { get; init; } = new();
    public ScreenContextSnapshot ScreenContext { get; init; } = new();
    public PostMatchReportSnapshot? LastMatchReport { get; init; }
    public List<string> Warnings { get; init; } = new();
}

public sealed record LeagueTableRow(int Position, string Team, int Played, int Points, int? Won,
    int? Drawn, int? Lost, int? GoalsFor, int? GoalsAgainst, int? GoalDifference);

public sealed record CompetitionTable(string Competition, List<LeagueTableRow> Rows);
