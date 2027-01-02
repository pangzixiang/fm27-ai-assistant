namespace Fm27AiAssistant.Core.Models;

public enum AutonomyPolicy
{
    Assisted,
    Supervised,
    FullAuto
}

public sealed record AutonomyPolicyState
{
    public string Policy { get; init; } = "assisted";
    public bool AutoCheckpointBeforeMatch { get; init; }
    public string CheckpointPrefix { get; init; } = "auto-checkpoint";
    public string? LastCheckpointSave { get; init; }
}

internal static class InteractionKey
{
    public static string Of(object value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value)))[..24];
}

public sealed record ActiveDialogSnapshot
{
    public string DialogKey => ImmediateTransferInstance is null
        ? InteractionKey.Of(new { IsOpen, Title, Body, PrimaryLabel, SecondaryLabel, CancelLabel, Buttons })
        : InteractionKey.Of(new { IsOpen, Title, Body, PrimaryLabel, SecondaryLabel, CancelLabel, Buttons, ImmediateTransferInstance });
    // FM can reuse the same prompt and fee after cancellation. Authorize only this opening.
    public string? ImmediateTransferInstance { get; init; }
    public bool IsOpen { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string? PrimaryLabel { get; init; }
    public string? SecondaryLabel { get; init; }
    public string? CancelLabel { get; init; }
    /// <summary>Non-null only for an immediate transfer panel. Empty until the fee is available.</summary>
    public string? ImmediateTransferFee { get; init; }
    /// <summary>FM27 semantics hint for dialogs whose buttons are easy to misread (e.g. post-goal tactical confirmation).</summary>
    public string? ActionGuidance { get; init; }
    public List<string> Buttons { get; init; } = new();
}

public sealed record PendingBlockerSnapshot
{
    public string Kind { get; init; } = string.Empty; // Dialog, Conversation, MatchDay, MustRespondMessage, Registration, ShirtNumbers, TransferOffer, SetPieceWizard, Processing
    public string Summary { get; init; } = string.Empty;
    public string? GroupingCode { get; init; }
    public string? SuggestedTool { get; init; }
    public string? TargetId { get; init; }
}

public sealed record GameFlowStateSnapshot
{
    public bool IsLoaded { get; init; }
    public bool IsUnemployed { get; init; }
    public string Stage { get; init; } = "MainMenu"; // MainMenu, Daily, Processing, Saving, MatchDay, Conversation, Dialog
    public string CurrentDate { get; init; } = string.Empty;
    public string ClubName { get; init; } = string.Empty;
    public string SaveBranchKey { get; init; } = string.Empty;
    public string ContinueState { get; init; } = string.Empty;
    public string ContinueButtonText { get; init; } = string.Empty;
    public string? MustRespondGrouping { get; init; }
    public bool IsProcessing { get; init; }
    public bool IsSaving { get; init; }
    public bool IsDuringMatch { get; init; }
    public string? MatchId { get; init; }
    public string? MatchPeriod { get; init; }
    public bool? MatchIsPaused { get; init; }
    public bool CanContinue { get; init; }
    public string ActiveScreen { get; init; } = string.Empty;
    public string? ActiveConversationType { get; init; }
    public ActiveDialogSnapshot? ActiveDialog { get; init; }
    public List<PendingBlockerSnapshot> Blockers { get; init; } = new();
    public int UnreadInboxCount { get; init; }
    public int MustRespondCount { get; init; }
    public string? NextMatchOpponent { get; init; }
    public string? NextMatchDate { get; init; }
}

public static class GameFlowRules
{
    public static DateOnly AdvanceDeadline(DateOnly start, int maxDays, DateOnly? target)
    {
        var last = DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber,
            start.DayNumber + Math.Clamp(maxDays, 1, 60)));
        return target is { } goal && goal < last ? goal : last;
    }

    public static bool ReachedExactDate(DateOnly current, DateOnly target, bool processing) =>
        !processing && current == target;

    public static bool IsNeedActionState(string? continueState) =>
        string.Equals(continueState, "NeedAction", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// FM27 only requires a transfer/loan offer response (grouping "3") while continue.State is NeedAction.
    /// Outside NeedAction (e.g. CanContinue / Messages / NextUnreadMessage), ContinueButtonMustRespondGrouping
    /// may retain a stale non-zero value and must not fabricate a ghost TransferOffer blocker.
    /// </summary>
    public static bool IsTransferOfferBlocker(string? continueState, string? mustRespondGroup) =>
        IsNeedActionState(continueState) &&
        string.Equals(mustRespondGroup, "3", StringComparison.Ordinal);

    /// <summary>
    /// FM27 grouping "14" (onboarding / set-piece setup) is only active while continue.State is NeedAction.
    /// </summary>
    public static bool IsSetPieceGroupingActive(string? continueState, string? mustRespondGroup) =>
        IsNeedActionState(continueState) &&
        string.Equals(mustRespondGroup, "14", StringComparison.Ordinal);

    public static bool NeedsNativeResponsePrompt(string? continueState, string? mustRespondGroup, int mustRespondCount) =>
        mustRespondGroup == "1" && mustRespondCount == 0 &&
        IsNeedActionState(continueState);

    public static bool CanCheckUnavailableInboxResponse(GameFlowStateSnapshot state) =>
        state.IsLoaded && state.Stage == "Daily" && state.CanContinue &&
        !state.IsProcessing && !state.IsSaving && !state.IsDuringMatch &&
        state.ActiveDialog is not { IsOpen: true } && string.IsNullOrEmpty(state.ActiveConversationType) &&
        state.ContinueState == "CanContinue" && state.MustRespondGrouping == "0" &&
        state.MustRespondCount == 1 && state.Blockers.Count == 1 &&
        state.Blockers[0].Kind == "MustRespondMessage";

    /// <summary>
    /// FM27 sets continue.State=NeedAction with ContinueButtonMustRespondGrouping="0" and 0 must-respond items
    /// when a message only needs to be opened/continued past; only non-zero groupings while continue.State is
    /// NeedAction, or positive must-respond counts, block Continue. When continue.State has already left
    /// NeedAction (e.g. CanContinue / Messages / NextUnreadMessage), FM27 can retain a stale grouping such as
    /// "1" or "14" even though mustRespondCount=0; that stale value must not fabricate a ghost blocker.
    /// </summary>
    public static bool IsInboxMessageBlocker(string? continueState, string? mustRespondGroup, int mustRespondCount) =>
        !NeedsNativeResponsePrompt(continueState, mustRespondGroup, mustRespondCount) &&
        !IsTransferConfirmationBlocker(continueState, mustRespondGroup, mustRespondCount) &&
        !IsTransferOfferBlocker(continueState, mustRespondGroup) &&
        (mustRespondCount > 0 ||
         (IsNeedActionState(continueState) &&
          !string.Equals(mustRespondGroup, "0", StringComparison.Ordinal)));

    /// <summary>
    /// FM27 sets continue.State=NeedAction with ContinueButtonMustRespondGrouping="8" and 0 must-respond items
    /// while completed transfers wait for the manager's confirmation in Transfer Activity ("确认转会").
    /// </summary>
    public static bool IsTransferConfirmationBlocker(string? continueState, string? mustRespondGroup, int mustRespondCount) =>
        mustRespondGroup == "8" && mustRespondCount == 0 &&
        IsNeedActionState(continueState);

    /// <summary>
    /// A conversation is only active when its native UI controls or transcript are actually open,
    /// not merely when continue.State announces an upcoming PressConference / TeamTalk / TunnelInterview.
    /// </summary>
    public static bool IsConversationUiActive(int optionCount, bool canEndTalk, int transcriptCount) =>
        optionCount > 0 || canEndTalk || transcriptCount > 0;

    /// <summary>
    /// FM27 sets continue.State=PressConference ("出席新闻发布会") while still on Portal/Inbox before the
    /// press-conference panel is opened. Pressing native Continue once in step mode enters the conference.
    /// </summary>
    public static bool IsPendingPressConferenceBlocker(string? continueState, bool hasActiveConversation) =>
        !hasActiveConversation &&
        string.Equals(continueState, "PressConference", StringComparison.OrdinalIgnoreCase);
}

public sealed record InboxMessageListItem
{
    public string MessageId { get; init; } = string.Empty;
    public int Index { get; init; }
    public string Date { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Sender { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public bool IsUnread { get; init; }
    public bool MustRespond { get; init; }
    public bool HasActionButtons { get; init; }
}

public sealed record InboxListSnapshot
{
    public string Filter { get; init; } = "all";
    public int TotalUnread { get; init; }
    public int MustRespondCount { get; init; }
    public List<InboxMessageListItem> Messages { get; init; } = new();
    public string? Note { get; init; }
}

public sealed record InboxActionOption
{
    public string ActionId { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public bool IsPrimary { get; init; }
    public bool IsDestructive { get; init; }
    public bool IsEnabled { get; init; } = true;
}

public sealed record InboxMessageDetailSnapshot
{
    public bool Selected { get; init; }
    public bool NavigationAttempted { get; init; }
    public bool Found { get; init; }
    public string MessageId { get; init; } = string.Empty;
    public string Date { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Sender { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public bool IsUnread { get; init; }
    public bool MustRespond { get; init; }
    public List<string> Attachments { get; init; } = new();
    public List<InboxActionOption> Actions { get; init; } = new();
    public string? Note { get; init; }
}

public sealed record ConversationOption
{
    public int Index { get; init; }
    public string Text { get; init; } = string.Empty;
    public string? Tone { get; init; }
    public bool IsEnabled { get; init; } = true;
}

public sealed record ConversationSnapshot
{
    // Native response verification only. PromptText already participates in the public key.
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool HasVisiblePressQuestion { get; init; }

    public string ConversationKey => InteractionKey.Of(new { IsActive, ConversationType, Title, Speaker, PromptText, Options,
        AvailableGestures, TargetGroups, CanDelegateToAssistant, CanEndTalk });
    public bool IsActive { get; init; }
    public string ConversationType { get; init; } = "None"; // None, PressConference, TeamTalk, PlayerChat, BoardMeeting
    public string Title { get; init; } = string.Empty;
    public string Speaker { get; init; } = string.Empty;
    public string PromptText { get; init; } = string.Empty;
    public List<string> TranscriptTail { get; init; } = new();
    public List<string> AvailableGestures { get; init; } = new();
    public string? SelectedGesture { get; init; }
    public List<string> TargetGroups { get; init; } = new();
    public List<ConversationOption> Options { get; init; } = new();
    public bool CanDelegateToAssistant { get; init; }
    public bool CanEndTalk { get; init; }
    public string? Note { get; init; }
}

public sealed record DugoutCardSnapshot
{
    public int Index { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? Category { get; init; }
    public bool CanApply { get; init; }
    public bool CanDismiss { get; init; }
}

public sealed record MatchPlaybackSettingsSnapshot
{
    public string HighlightMode { get; init; } = string.Empty; // commentary_only, key, extended, comprehensive, full
    public bool AnimationsDisabled { get; init; }
    public string ReplaysMode { get; init; } = string.Empty; // off, goals, all
    public string? MatchSpeed { get; init; }
    public string? BetweenHighlightsSpeed { get; init; }
}

public sealed record MatchDayFlowSnapshot
{
    public bool IsMatchDay { get; init; }
    public bool IsDuringMatch { get; init; }
    public string Phase { get; init; } = "NotMatchDay"; // NotMatchDay, PreMatchLineup, PreMatchTeamTalk, KickOffReady, FirstHalf, HalfTime, SecondHalf, ExtraTime, Penalties, FullTime, PostMatchTalk, MatchReplay, Ended
    public bool IsPaused { get; init; }
    public string Readiness { get; init; } = "Unknown";
    public int Minute { get; init; }
    public string Score { get; init; } = string.Empty;
    public string? InjuryStopPlayer { get; init; }
    public List<string> LineupIssues { get; init; } = new();
    public List<string> AvailableFlowActions { get; init; } = new();
    public bool IsPanelOpen { get; init; }
    public string PanelKind { get; init; } = "None"; // None, InMatchTactics
    public bool PanelCloseAvailable { get; init; }
    public List<DugoutCardSnapshot> DugoutCards { get; init; } = new();
    public MatchPlaybackSettingsSnapshot Playback { get; init; } = new();
    public ActiveDialogSnapshot? ActiveDialog { get; init; }
    public string? Note { get; init; }
}

public sealed record RegistrationPlayerEntry
{
    public int PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Position { get; init; } = string.Empty;
    public int Age { get; init; }
    public bool IsRegistered { get; init; }
    public bool IsEligible { get; init; } = true;
    public string? StatusTag { get; init; } // HomeGrownClub, HomeGrownNation, Foreign, U21Exempt
}

public sealed record SquadRegistrationSnapshot
{
    public bool IsPageOpen { get; init; }
    public string CompetitionName { get; init; } = string.Empty;
    public bool AllRulesMet { get; init; }
    public bool CanConfirm { get; init; }
    public bool? IsWindowOpen { get; init; }
    public bool HasUnconfirmedChanges { get; init; }
    public bool? HasMadeChanges { get; init; }
    public bool? CanUndoChanges { get; init; }
    public int? RegisteredPlayersCount { get; init; }
    public string? WindowStatus { get; init; }
    public List<string> Rules { get; init; } = new();
    // Native competition rule text, including any visible exemptions. An empty list is inconclusive.
    public List<string> AdditionalRules { get; init; } = new();
    public List<RegistrationPlayerEntry> Players { get; init; } = new();
    public string? NavigationHint { get; init; }
    public string? Note { get; init; }
}

public sealed record ShirtNumberEntry
{
    public int PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Position { get; init; } = string.Empty;
    public int? CurrentNumber { get; init; }
    public bool NeedsNumber { get; init; }
}

public sealed record ShirtNumbersSnapshot
{
    public bool IsPageOpen { get; init; }
    public string CompetitionName { get; init; } = string.Empty;
    public bool CanConfirm { get; init; }
    public List<ShirtNumberEntry> Players { get; init; } = new();
    public List<int> AvailableNumbers { get; init; } = new();
    public string? NavigationHint { get; init; }
    public string? Note { get; init; }
}

public sealed record SaveFileInfo
{
    public string Name { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public DateTimeOffset LastModifiedUtc { get; init; }
    public long SizeBytes { get; init; }
    public bool IsCurrent { get; init; }
}

public sealed record SaveListSnapshot
{
    public bool IsSaveLoaded { get; init; }
    public string? CurrentSaveName { get; init; }
    public string SavesDirectory { get; init; } = string.Empty;
    public List<SaveFileInfo> Saves { get; init; } = new();
}

public sealed record PlayerSearchResultEntry
{
    public int PlayerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public int Age { get; init; }
    public string Position { get; init; } = string.Empty;
    public string Club { get; init; } = string.Empty;
    public string? ValueText { get; init; }
    public string? WageText { get; init; }
    public string? ContractExpiry { get; init; }
    public string? ScoutGrade { get; init; }
    public bool? IsTransferListed { get; init; }
    public bool? IsLoanListed { get; init; }
    public bool? IsFreeAgent { get; init; }
    public bool? IsRetired { get; init; }
    public bool? CanBeOfferedContract { get; init; }
    public bool? HasFutureTransfer { get; init; }
    public bool? IsContractExpiring { get; init; }
}

public sealed record PlayerSearchSnapshot
{
    public bool IsPageOpen { get; init; }
    public int? TotalMatches { get; init; }
    public int Offset { get; init; }
    public int ScannedRows { get; init; }
    public int? NextOffset { get; init; }
    public int ReadableRows { get; init; }
    public int? NativeMatches { get; init; }
    public List<string> NativeFilters { get; init; } = new();
    public List<string> UnverifiedFilters { get; init; } = new();
    public List<PlayerSearchResultEntry> Results { get; init; } = new();
    public List<string> UnreadableRows { get; init; } = new();
    public string? NavigationHint { get; init; }
    public string? Note { get; init; }
}

public sealed record StaffSearchResultEntry
{
    public int StaffId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string Club { get; init; } = string.Empty;
    public string? WageText { get; init; }
    public string? Summary { get; init; }
}

public sealed record StaffSearchSnapshot
{
    public bool IsPageOpen { get; init; }
    public int TotalMatches { get; init; }
    public List<StaffSearchResultEntry> Results { get; init; } = new();
    public List<string> UnresolvedNames { get; init; } = new();
    public string? NavigationHint { get; init; }
    public string? Note { get; init; }
}

public sealed record TransferOfferEntry
{
    public string OfferId { get; init; } = string.Empty;
    public string? InboxMessageId { get; init; }
    public string Direction { get; init; } = "Incoming"; // Incoming, Outgoing
    public string OfferType { get; init; } = "Transfer"; // Transfer, Loan
    public int? PlayerId { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public string CounterpartyClub { get; init; } = string.Empty;
    public string FeeText { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public bool MustRespond { get; init; }
    public List<string> AvailableActions { get; init; } = new();
}

public sealed record TransferOffersSnapshot
{
    public bool? PageReady { get; init; }
    public List<TransferOfferEntry> Offers { get; init; } = new();
    public string? TransferBudgetText { get; init; }
    public string? WageBudgetText { get; init; }
    public string? Note { get; init; }
}

public sealed record ContractNegotiationSnapshot
{
    public int? StaffId { get; init; }
    public string? StaffName { get; init; }
    public string? StaffRole { get; init; }
    public bool IsActive { get; init; }
    public string Stage { get; init; } = "None"; // None, Promises, Terms, AgentFeedback, Finalized, BrokenDown
    public int? PlayerId { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public string? PlayingTime { get; init; }
    public string? WageText { get; init; }
    public string? ContractLength { get; init; }
    public int[] AvailableLengthYears { get; init; } = [];
    public string? AgentPatience { get; init; }
    public string? AgentComment { get; init; }
    public List<string> Promises { get; init; } = new();
    public List<string> Clauses { get; init; } = new();
    public List<string> AvailableActions { get; init; } = new();
    public string? Note { get; init; }
    public string? LastProposalId { get; init; }
    public string? LastProposalOperation { get; init; }
    public bool SubmittedToGame { get; init; }
    public string? PendingInboxMessageId { get; init; }
    public string? NextAction { get; init; }
    public bool PlayerMismatch { get; init; }
}

public sealed record StaffResponsibilityEntry
{
    public string Category { get; init; } = string.Empty;
    public string Duty { get; init; } = string.Empty;
    public string AssignedTo { get; init; } = string.Empty;
    public bool IsDelegated { get; init; }
    public List<string> Candidates { get; init; } = new();
}

public sealed record StaffResponsibilitiesSnapshot
{
    public bool IsPageOpen { get; init; }
    public List<StaffResponsibilityEntry> Duties { get; init; } = new();
    public string? NavigationHint { get; init; }
    public string? Note { get; init; }
}

public sealed record BoardAndVisionSnapshot
{
    public bool IsPageOpen { get; init; }
    public string? BoardConfidence { get; init; }
    public string? SupporterConfidence { get; init; }
    public string? TransferBudgetText { get; init; }
    public string? WageBudgetText { get; init; }
    public string? OverallBalanceText { get; init; }
    public List<string> VisionObjectives { get; init; } = new();
    public List<string> AvailableRequestCategories { get; init; } = new();
    public string? NavigationHint { get; init; }
    public string? Note { get; init; }
}

// ==================== Media Capture, Story Chronicle & Issue Feedback ====================

public sealed record ScreenshotResultSnapshot
{
    public bool Captured { get; init; }
    public string FilePath { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string CaptureMethod { get; init; } = "UnityScreenCapture";
    public string GameDate { get; init; } = string.Empty;
    public string ClubName { get; init; } = string.Empty;
    public string SaveBranchKey { get; init; } = string.Empty;
    public string ActiveScreen { get; init; } = string.Empty;
    public string? MatchScore { get; init; }
    public int? MatchMinute { get; init; }
    public string? Error { get; init; }
}

public sealed record StoryMomentRecord
{
    public string MomentId { get; init; } = Guid.NewGuid().ToString("N")[..10];
    public DateTimeOffset RecordedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string SaveBranchKey { get; init; } = string.Empty;
    public string ClubName { get; init; } = string.Empty;
    public string GameDate { get; init; } = string.Empty;
    public string Category { get; init; } = "other";
    public int Importance { get; init; } = 3;
    public string Title { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? Quote { get; init; }
    public List<string> Tags { get; init; } = new();
    public List<string> Players { get; init; } = new();
    public string ActiveScreen { get; init; } = string.Empty;
    public string? Opponent { get; init; }
    public string? MatchScore { get; init; }
    public int? MatchMinute { get; init; }
    /// <summary>Only set on moments recorded before screenshots were handed to the caller.</summary>
    public string? ScreenshotPath { get; init; }
}

public sealed record UiDiagnosticsProbeSnapshot
{
    public string ActiveScreen { get; init; } = string.Empty;
    public string ContinueState { get; init; } = string.Empty;
    public string? MustRespondGrouping { get; init; }
    public bool IsProcessing { get; init; }
    public bool IsDuringMatch { get; init; }
    public int ScreenWidth { get; init; }
    public int ScreenHeight { get; init; }
    public ActiveDialogSnapshot? ActiveDialog { get; init; }
    public List<string> VisibleButtons { get; init; } = new();
    public List<string> VisibleDropdowns { get; init; } = new();
    public int VisibleButtonsTotal { get; init; }
    public int VisibleDropdownsTotal { get; init; }
    public bool VisibleButtonsTruncated { get; init; }
    public bool VisibleDropdownsTruncated { get; init; }
    public string? BepInExLogPath { get; init; }
}

public sealed record McpToolAuditEntry
{
    public string? SaveBranchKey { get; init; }
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public string ToolName { get; init; } = string.Empty;
    public string ArgumentsSummary { get; init; } = string.Empty;
    public bool IsError { get; init; }
    public long DurationMs { get; init; }
    public long QueueWaitMs { get; init; }
    public string ResultSummary { get; init; } = string.Empty;
}

public sealed record IssueReportRecord
{
    public string? IssueKey { get; init; }
    public string IssueId { get; init; } = Guid.NewGuid().ToString("N")[..10];
    public DateTimeOffset ReportedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string SaveBranchKey { get; init; } = string.Empty;
    public string ClubName { get; init; } = string.Empty;
    public string GameDate { get; init; } = string.Empty;
    public string GameVersion { get; init; } = string.Empty;
    public string Category { get; init; } = "bug";
    public string Severity { get; init; } = "medium";
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string? ToolName { get; init; }
    public string? ReproSteps { get; init; }
    public string BundleDirectory { get; init; } = string.Empty;
    public string MarkdownPath { get; init; } = string.Empty;
    public string? ScreenshotPath { get; init; }
    public bool ScreenshotDeliveredToCaller { get; init; }
    public GameFlowStateSnapshot? FlowState { get; init; }
    public UiDiagnosticsProbeSnapshot? UiProbe { get; init; }
    public List<McpToolAuditEntry> RecentToolCalls { get; init; } = new();
}

// ==================== Official In-Game Editor (IGE / 官方核武) ====================

public sealed record IgeFieldEntry
{
    public string Label { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty; // number, text, checkbox, dropdown
    public string CurrentValue { get; init; } = string.Empty;
    public int? Minimum { get; init; }
    public int? Maximum { get; init; }
    public string? ControlName { get; init; }
    public List<string>? Choices { get; init; }
}

public sealed record IgePanelStateSnapshot
{
    public bool IsIgeAvailable { get; init; }
    public bool IsIgePanelOpen { get; init; }
    public string TargetType { get; init; } = "current";
    public string TargetTitle { get; init; } = string.Empty;
    public int? TargetId { get; init; }
    public List<string> ActiveTabs { get; init; } = new();
    public List<string> Tabs { get; init; } = new();
    public List<string> Actions { get; init; } = new();
    public List<IgeFieldEntry> Fields { get; init; } = new();
    public string? Note { get; init; }
}

// ==================== Job Centre & Manager Career (失业/求职/辞职) ====================

public sealed record JobVacancyEntry
{
    public bool IsVacant { get; init; }
    public bool IsApplicationPending { get; init; }
    public int Index { get; init; }
    public string ClubOrNation { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string LeagueOrStatus { get; init; } = string.Empty;
    public string RawRow { get; init; } = string.Empty;
}

public sealed record JobCentreSnapshot
{
    public bool IsUnemployed { get; init; }
    public string ManagerName { get; init; } = string.Empty;
    public string CurrentClub { get; init; } = string.Empty;
    public bool IsPageOpen { get; init; }
    public string View { get; init; } = "vacancies"; // vacancies | security
    public List<JobVacancyEntry> Vacancies { get; init; } = new();
    public int? AdvertisedVacancies { get; init; }
    public int? TableRowCount { get; init; }
    public bool RowsComplete { get; init; }
    public int RowsRead { get; init; }
    public List<string> AvailableActions { get; init; } = new();
    public string? Note { get; init; }
}
