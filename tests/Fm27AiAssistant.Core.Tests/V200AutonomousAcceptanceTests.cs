using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Bridge;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V200AutonomousAcceptanceTests
{
    [Theory]
    [InlineData(0, 5, 0, 3, 2, 3)]
    [InlineData(0, 5, 0, 5, 0, 5)]
    [InlineData(3, 5, 1, 2, 3, 2)]
    [InlineData(0, 5, 0, null, null, null)]
    [InlineData(0, 5, 1, 5, 0, 5)]
    public void MatchSubstitutionQuotaDistinguishesPlayersFromStoppages(
        int? nativeRemaining, int? allowed, int? stoppages, int? applied, int? remaining, int? used)
    {
        Assert.Equal((remaining, used), MatchSubstitutionCounts.Read(nativeRemaining, allowed, stoppages, applied));
    }

    [Fact]
    public void CatalogIncludesAllV200AutonomousToolsAndExcludesHolidayAndInstantResult()
    {
        var names = GameToolCatalog.Definitions.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("get_game_flow_state", names);
        Assert.Contains("advance_game", names);
        Assert.Contains("respond_dialog", names);
        Assert.Contains("list_inbox_messages", names);
        Assert.Contains("get_inbox_message", names);
        Assert.Contains("respond_inbox_message", names);
        Assert.Contains("get_active_conversation", names);
        Assert.Contains("respond_conversation", names);
        Assert.Contains("get_match_day_flow", names);
        Assert.Contains("control_match_flow", names);
        Assert.Contains("handle_dugout_advice", names);
        Assert.Contains("reset_match_tweaks", names);
        Assert.Contains("get_squad_registration", names);
        Assert.Contains("propose_squad_registration", names);
        Assert.Contains("get_shirt_numbers", names);
        Assert.Contains("propose_shirt_numbers", names);
        Assert.Contains("manage_save_game", names);
        Assert.Contains("search_players", names);
        Assert.Contains("search_staff", names);
        Assert.Contains("get_transfer_offers", names);
        Assert.Contains("propose_transfer_offer_response", names);
        Assert.Contains("propose_transfer_or_loan_bid", names);
        Assert.Contains("propose_player_transfer_status", names);
        Assert.Contains("get_contract_negotiation", names);
        Assert.Contains("propose_contract_offer", names);
        Assert.Contains("get_staff_responsibilities", names);
        Assert.Contains("propose_staff_responsibility", names);
        Assert.Contains("propose_staff_action", names);
        Assert.Contains("get_board_and_vision", names);
        Assert.Contains("propose_board_request", names);

        // User explicitly excluded instant_result and go_on_holiday
        Assert.DoesNotContain("go_on_holiday", names);
        Assert.DoesNotContain("instant_result", names);

        var matchFlowSchema = GameToolCatalog.Definitions.Single(t => t.Name == "control_match_flow").ParametersJsonSchema;
        Assert.Contains("set_playback", matchFlowSchema);
        Assert.Contains("commentary_only", matchFlowSchema);
        Assert.DoesNotContain("instant_result", matchFlowSchema);
    }

    [Fact]
    public async Task AdvanceBudgetReceiptTravelsOverPipeWithoutAnotherGameRead()
    {
        var pipeName = $"fm27-advance-budget-{Guid.NewGuid():N}";
        var fakeGame = new AutonomousFakeGateway();
        using var server = new GamePipeServer(pipeName, fakeGame);
        var gateway = new GamePipeGateway(pipeName);
        await GameToolCatalog.ExecuteAsync(gateway, "manage_save_game",
            Parse("""{"operation":"load","save_name":"beijing-auto"}"""), CancellationToken.None);
        var flowReadsBefore = fakeGame.FlowReads;
        fakeGame.AdvanceOutcome = new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.PendingInGame,
            Message = "Time budget reached.",
            FlowState = new() { CurrentDate = "2026-02-08" },
            FlowStateNeedsRefresh = true
        };

        var result = await GameToolCatalog.ExecuteAsync(gateway, "advance_game",
            Parse("""{"mode":"until_date","target_date":"2026-02-12"}"""), CancellationToken.None);

        var receipt = result.Data!.Value;
        Assert.True(receipt.GetProperty("ok").GetBoolean());
        Assert.Equal("PendingInGame", receipt.GetProperty("status").GetString());
        Assert.True(receipt.GetProperty("flowStateNeedsRefresh").GetBoolean());
        Assert.Equal("2026-02-08", receipt.GetProperty("flowState").GetProperty("currentDate").GetString());
        Assert.Equal(flowReadsBefore, fakeGame.FlowReads);
    }

    [Theory]
    [InlineData("CanContinue", "0", 1, "Daily", true)]
    [InlineData("CanContinue", "1", 1, "Daily", false)]
    [InlineData("CanContinue", "0", 2, "Daily", false)]
    [InlineData("CanContinue", "0", 1, "Conversation", false)]
    [InlineData("NeedAction", "0", 1, "Daily", false)]
    [InlineData("Messages", "0", 1, "Daily", false)]
    public void CheckingUnavailableInboxResponseRequiresNativeContinue(
        string continueState, string grouping, int requiredMessages, string stage, bool expected)
    {
        var state = new GameFlowStateSnapshot
        {
            IsLoaded = true,
            Stage = stage,
            CanContinue = true,
            ContinueState = continueState,
            MustRespondGrouping = grouping,
            MustRespondCount = requiredMessages,
            Blockers = new() { new() { Kind = "MustRespondMessage" } }
        };

        Assert.Equal(expected, GameFlowRules.CanCheckUnavailableInboxResponse(state));
        Assert.False(GameFlowRules.CanCheckUnavailableInboxResponse(state with
        {
            ActiveDialog = new() { IsOpen = true }
        }));
    }

    [Fact]
    public async Task PureMcpAutonomousLoopWorksFromMainMenuThroughMatchDayAndClubOpsOverPipe()
    {
        var pipeName = $"fm27-v200-test-{Guid.NewGuid():N}";
        var fakeGame = new AutonomousFakeGateway();
        using var server = new GamePipeServer(pipeName, fakeGame);
        var gateway = new GamePipeGateway(pipeName);

        // 1. Main Menu (no save loaded): get_game_flow_state and manage_save_game(list/load) succeed
        var flowMainMenu = await GameToolCatalog.ExecuteAsync(gateway, "get_game_flow_state", Parse("{}"), CancellationToken.None);
        Assert.Equal("MainMenu", flowMainMenu.Data!.Value.GetProperty("data").GetProperty("stage").GetString());

        var saves = await GameToolCatalog.ExecuteAsync(gateway, "manage_save_game", Parse("""{"operation":"list"}"""), CancellationToken.None);
        Assert.Single(saves.Data!.Value.GetProperty("data").GetProperty("saves").EnumerateArray());

        var loaded = await GameToolCatalog.ExecuteAsync(gateway, "manage_save_game",
            Parse("""{"operation":"load","save_name":"beijing-auto"}"""), CancellationToken.None);
        Assert.True(loaded.Data!.Value.GetProperty("ok").GetBoolean());
        Assert.True(fakeGame.IsLoaded);

        // 2. Daily loop: advance_game -> inbox -> press conference
        var adv = await GameToolCatalog.ExecuteAsync(gateway, "advance_game",
            Parse("""{"mode":"until_match","max_days":7}"""), CancellationToken.None);
        Assert.True(adv.Data!.Value.GetProperty("ok").GetBoolean());

        var inbox = await GameToolCatalog.ExecuteAsync(gateway, "list_inbox_messages",
            Parse("""{"filter":"must_respond"}"""), CancellationToken.None);
        Assert.Equal(1, inbox.Data!.Value.GetProperty("data").GetProperty("mustRespondCount").GetInt32());

        var msg = await GameToolCatalog.ExecuteAsync(gateway, "get_inbox_message",
            Parse("""{"message_id":"msg-101"}"""), CancellationToken.None);
        Assert.Equal("Press Conference", msg.Data!.Value.GetProperty("data").GetProperty("subject").GetString());

        var replyMsg = await GameToolCatalog.ExecuteAsync(gateway, "respond_inbox_message",
            Parse("""{"message_id":"msg-101","action_id":"Attend"}"""), CancellationToken.None);
        Assert.True(replyMsg.Data!.Value.GetProperty("ok").GetBoolean());

        var preSeasonMsg = await GameToolCatalog.ExecuteAsync(gateway, "get_inbox_message",
            Parse("""{"message_id":"msg-180792"}"""), CancellationToken.None);
        var preSeasonActions = preSeasonMsg.Data!.Value.GetProperty("data").GetProperty("actions");
        Assert.Equal(2, preSeasonActions.GetArrayLength());
        Assert.Equal("确认季前周期: 2027年6月28日", preSeasonActions[0].GetProperty("actionId").GetString());

        var replyPreSeason = await GameToolCatalog.ExecuteAsync(gateway, "respond_inbox_message",
            Parse("""{"message_id":"msg-180792","action_id":"确认季前周期: 2027年6月28日","expected_subject":"季前集训时间待定"}"""),
            CancellationToken.None);
        Assert.True(replyPreSeason.Data!.Value.GetProperty("ok").GetBoolean());
        Assert.Equal("确认季前周期: 2027年6月28日", fakeGame.LastInboxActionId);

        Assert.False(GameFlowRules.IsInboxMessageBlocker("NeedAction", "0", 0));
        Assert.False(GameFlowRules.IsInboxMessageBlocker("NeedAction", "1", 0));
        Assert.True(GameFlowRules.IsInboxMessageBlocker("NeedAction", "1", 1));
        Assert.True(GameFlowRules.IsInboxMessageBlocker("NeedAction", null, 0));
        Assert.True(GameFlowRules.IsInboxMessageBlocker("Messages", "0", 1));
        Assert.True(GameFlowRules.NeedsNativeResponsePrompt("NeedAction", "1", 0));
        Assert.False(GameFlowRules.NeedsNativeResponsePrompt("NeedAction", "1", 1));
        Assert.False(GameFlowRules.NeedsNativeResponsePrompt("NeedAction", "0", 0));
        Assert.False(GameFlowRules.NeedsNativeResponsePrompt("NeedAction", "14", 0));

        Assert.True(GameFlowRules.IsTransferConfirmationBlocker("NeedAction", "8", 0));
        Assert.False(GameFlowRules.IsTransferConfirmationBlocker("NeedAction", "8", 1));
        Assert.False(GameFlowRules.IsTransferConfirmationBlocker("CanContinue", "8", 0));
        Assert.False(GameFlowRules.IsTransferConfirmationBlocker("NeedAction", "3", 0));
        Assert.False(GameFlowRules.IsTransferConfirmationBlocker("NeedAction", null, 0));
        Assert.False(GameFlowRules.IsInboxMessageBlocker("NeedAction", "8", 0));

        var conv = await GameToolCatalog.ExecuteAsync(gateway, "get_active_conversation", Parse("{}"), CancellationToken.None);
        Assert.True(conv.Data!.Value.GetProperty("data").GetProperty("isActive").GetBoolean());

        var replyConv = await GameToolCatalog.ExecuteAsync(gateway, "respond_conversation",
            Parse("""{"action":"reply","option_index":0,"gesture":"Calm"}"""), CancellationToken.None);
        Assert.True(replyConv.Data!.Value.GetProperty("ok").GetBoolean());

        // 3. Match day: disable animations (commentary_only, replays off, speed 10) -> submit -> kick_off -> dugout -> dialog -> reset -> leave
        var playback = await GameToolCatalog.ExecuteAsync(gateway, "control_match_flow",
            Parse("""{"action":"set_playback","highlight_mode":"commentary_only","replays":"off","match_speed":10,"between_highlights_speed":5}"""),
            CancellationToken.None);
        Assert.True(playback.Data!.Value.GetProperty("ok").GetBoolean());
        Assert.True(fakeGame.AnimationsDisabled);

        var kickOff = await GameToolCatalog.ExecuteAsync(gateway, "control_match_flow",
            Parse("""{"action":"kick_off"}"""), CancellationToken.None);
        Assert.True(kickOff.Data!.Value.GetProperty("ok").GetBoolean());

        var dugout = await GameToolCatalog.ExecuteAsync(gateway, "handle_dugout_advice",
            Parse("""{"action":"apply","card_index":0}"""), CancellationToken.None);
        Assert.True(dugout.Data!.Value.GetProperty("ok").GetBoolean());

        var dialog = await GameToolCatalog.ExecuteAsync(gateway, "respond_dialog",
            Parse("""{"action":"primary","expected_title":"Tactical Tweak"}"""), CancellationToken.None);
        Assert.True(dialog.Data!.Value.GetProperty("ok").GetBoolean());

        var reset = await GameToolCatalog.ExecuteAsync(gateway, "reset_match_tweaks",
            Parse("""{"scope":"all"}"""), CancellationToken.None);
        Assert.True(reset.Data!.Value.GetProperty("ok").GetBoolean());

        // 4. Club & Transfers proposals stage cleanly
        var regProposal = await GameToolCatalog.ExecuteAsync(gateway, "propose_squad_registration",
            Parse("""{"operation":"auto_select","title":"Auto register","rationale":"Meet CSL rules"}"""), CancellationToken.None);
        Assert.NotNull(regProposal.Proposal);
        Assert.Equal(AssistantActionKind.ManageSquadRegistration, regProposal.Proposal!.Steps[0].Kind);

        var respProposal = await GameToolCatalog.ExecuteAsync(gateway, "propose_staff_responsibility",
            Parse("""{"duty":"U19 Matches","assignee":"delegate","title":"Delegate U19","rationale":"Focus on first team"}"""), CancellationToken.None);
        Assert.NotNull(respProposal.Proposal);
        Assert.Equal(AssistantActionKind.ManageStaffResponsibility, respProposal.Proposal!.Steps[0].Kind);

        var boardProposal = await GameToolCatalog.ExecuteAsync(gateway, "propose_board_request",
            Parse("""{"category":"Finances","request":"Increase Transfer Budget","title":"Request budget","rationale":"Title push"}"""), CancellationToken.None);
        Assert.NotNull(boardProposal.Proposal);
        Assert.Equal(AssistantActionKind.SubmitBoardRequest, boardProposal.Proposal!.Steps[0].Kind);
    }

    [Fact]
    public void StoryChronicleAndIssueReportStoresPersistStoryboardAndDiagnosticBundles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"fm27-v200-stores-{Guid.NewGuid():N}");
        try
        {
            var chronicle = new StoryChronicleStore(Path.Combine(tempDir, "chronicle"));
            var fileName = StoryChronicleStore.BuildScreenshotFileName("2026-03-10", "goal", "90min-winner");
            Assert.EndsWith(".png", fileName, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Path.DirectorySeparatorChar, fileName);
            // Naming a screenshot for the caller must not create anything on the game host.
            Assert.False(Directory.Exists(Path.Combine(tempDir, "chronicle")));

            chronicle.AppendMoment(new StoryMomentRecord
            {
                SaveBranchKey = "test-save-1",
                ClubName = "Beijing Guoan",
                GameDate = "2026-03-10",
                Category = "comeback",
                Importance = 5,
                Title = "90th-Minute Derby Winner",
                Summary = "Zhang Yuning scored in stoppage time to complete a 3-2 comeback.",
                Quote = "What a night at Workers' Stadium!",
                Players = new List<string> { "Zhang Yuning" },
                Tags = new List<string> { "derby", "comeback" },
                MatchScore = "Beijing Guoan 3-2 Shanghai Port",
                MatchMinute = 90
            });

            var found = chronicle.QueryMoments("test-save-1", category: "comeback", minImportance: 4, player: "Zhang");
            Assert.Single(found);
            var storyboardPath = chronicle.ExportVideoStoryboard("test-save-1", found);
            Assert.True(File.Exists(storyboardPath));
            var sbText = File.ReadAllText(storyboardPath);
            Assert.Contains("90th-Minute Derby Winner", sbText);
            Assert.Contains("Zhang Yuning", sbText);
            Assert.DoesNotContain("Screenshot", sbText);

            // Moments recorded before screenshots moved to the caller still export their game-host path.
            chronicle.AppendMoment(new StoryMomentRecord
            {
                SaveBranchKey = "test-save-1",
                ClubName = "Beijing Guoan",
                GameDate = "2026-01-01",
                Category = "goal",
                Importance = 2,
                Title = "Legacy moment",
                Summary = "Recorded while the game host still archived screenshots.",
                ScreenshotPath = "D:\\legacy\\moment.png"
            });
            var legacy = chronicle.QueryMoments("test-save-1");
            Assert.Equal(2, legacy.Count);
            Assert.Contains("D:\\legacy\\moment.png",
                File.ReadAllText(chronicle.ExportVideoStoryboard("test-save-1", legacy)));

            var issues = new IssueReportStore(tempDir);
            var bundleDir = issues.PrepareBundleDirectory("test-save-1", "iss001");
            var saved = issues.SaveIssueBundle(new IssueReportRecord
            {
                IssueId = "iss001",
                SaveBranchKey = "test-save-1",
                ClubName = "Beijing Guoan",
                GameDate = "2026-03-10",
                GameVersion = "27.1.1",
                Category = "stuck",
                Severity = "high",
                Title = "Unknown popup after cup draw",
                Description = "Continue stayed blocked on a custom popup.",
                ToolName = "advance_game",
                BundleDirectory = bundleDir,
                ScreenshotDeliveredToCaller = true,
                RecentToolCalls = new List<McpToolAuditEntry>
                {
                    new() { ToolName = "advance_game", DurationMs = 420, IsError = false, ResultSummary = "Stopped" }
                }
            }, new Dictionary<string, List<string>> { ["mcp.log"] = new() { "INFO test line" } });

            Assert.True(File.Exists(saved.MarkdownPath));
            var issueText = File.ReadAllText(saved.MarkdownPath);
            Assert.Contains("Unknown popup after cup draw", issueText);
            Assert.Contains("returned to the caller", issueText);
            Assert.Single(issues.ListRecentIssues(10));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private sealed class AutonomousFakeGateway : IGameGateway
    {
        public bool IsLoaded { get; private set; }
        public bool AnimationsDisabled { get; private set; }
        public int FlowReads { get; private set; }
        public GameActionApplyResult? AdvanceOutcome { get; set; }
        public string? LastInboxActionId { get; private set; }
        public string CurrentDate { get; private set; } = "2026-02-07";
        private bool _inConversation;
        private bool _dialogOpen;
        private string _matchPhase = "PreMatchLineup";

        private GameSnapshot BuildSnapshot() => new()
        {
            Save = IsLoaded
                ? new SaveIdentity { ClubId = "1", ClubName = "Beijing Guoan", SaveFileName = "beijing-auto.fm", SaveBranchFingerprint = "fp-v200" }
                : new SaveIdentity(),
            CurrentDate = CurrentDate,
            CanApplyWrites = IsLoaded,
            ContinueFlowState = IsLoaded ? "CanContinue" : "MainMenu",
            ActiveScreen = IsLoaded ? "Portal" : "MainMenu"
        };

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken ct = default) => Task.FromResult(BuildSnapshot());
        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken ct = default) => Task.FromResult(BuildSnapshot());

        public Task<GameFlowStateSnapshot> QueryGameFlowStateAsync(CancellationToken ct = default)
        {
            FlowReads++;
            return Task.FromResult(new GameFlowStateSnapshot
            {
                IsLoaded = IsLoaded,
                Stage = !IsLoaded ? "MainMenu" : _dialogOpen ? "Dialog" : _inConversation ? "Conversation" : "Daily",
                CurrentDate = CurrentDate,
                ClubName = IsLoaded ? "Beijing Guoan" : string.Empty,
                SaveBranchKey = BuildSnapshot().Save.SaveBranchKey,
                CanContinue = IsLoaded && !_dialogOpen && !_inConversation
            });
        }

        public Task<SaveListSnapshot> QuerySaveListAsync(CancellationToken ct = default) =>
            Task.FromResult(new SaveListSnapshot
            {
                IsSaveLoaded = IsLoaded,
                Saves = new List<SaveFileInfo> { new() { Name = "beijing-auto", FileName = "beijing-auto.fm" } }
            });

        public Task<InboxListSnapshot> QueryInboxListAsync(string? filter, int limit, CancellationToken ct = default) =>
            Task.FromResult(new InboxListSnapshot
            {
                Filter = filter ?? "all",
                TotalUnread = 1,
                MustRespondCount = 1,
                Messages = new List<InboxMessageListItem>
                {
                    new() { MessageId = "msg-101", Index = 1, Date = CurrentDate, Subject = "Press Conference", IsUnread = true, MustRespond = true, HasActionButtons = true }
                }
            });

        public Task<InboxMessageDetailSnapshot> QueryInboxMessageAsync(string messageId, CancellationToken ct = default) =>
            messageId == "msg-180792"
                ? Task.FromResult(new InboxMessageDetailSnapshot
                {
                    Found = true,
                    MessageId = messageId,
                    Subject = "季前集训时间待定",
                    Body = "奥尔良体育联盟众将已开启假期。",
                    MustRespond = true,
                    Actions = new List<InboxActionOption>
                    {
                        new() { ActionId = "确认季前周期: 2027年6月28日", Label = "确认季前周期: 2027年6月28日" },
                        new() { ActionId = "确认季前周期: 2027年6月21日", Label = "确认季前周期: 2027年6月21日" }
                    }
                })
                : Task.FromResult(new InboxMessageDetailSnapshot
                {
                    Found = messageId == "msg-101",
                    MessageId = messageId,
                    Subject = "Press Conference",
                    Body = "Pre-match press conference invitation.",
                    MustRespond = true,
                    Actions = new List<InboxActionOption> { new() { ActionId = "Attend", Label = "Attend", IsPrimary = true } }
                });

        public Task<ConversationSnapshot> QueryActiveConversationAsync(CancellationToken ct = default) =>
            Task.FromResult(new ConversationSnapshot
            {
                IsActive = _inConversation,
                ConversationType = _inConversation ? "PressConference" : "None",
                PromptText = _inConversation ? "How confident are you for tomorrow?" : string.Empty,
                Options = _inConversation ? new List<ConversationOption> { new() { Index = 0, Text = "We are fully prepared." } } : new()
            });

        public Task<MatchDayFlowSnapshot> QueryMatchDayFlowAsync(CancellationToken ct = default) =>
            Task.FromResult(new MatchDayFlowSnapshot
            {
                IsMatchDay = true,
                Phase = _matchPhase,
                Playback = new MatchPlaybackSettingsSnapshot
                {
                    HighlightMode = AnimationsDisabled ? "commentary_only" : "key",
                    AnimationsDisabled = AnimationsDisabled,
                    ReplaysMode = AnimationsDisabled ? "off" : "goals"
                }
            });

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken ct = default)
        {
            switch (step.Kind)
            {
                case AssistantActionKind.ManageSaveGame when step.Parameters.GetValueOrDefault("operation") == "load":
                    IsLoaded = true;
                    return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Loaded save." });
                case AssistantActionKind.AdvanceGame:
                    if (AdvanceOutcome is not null)
                        return Task.FromResult(AdvanceOutcome);
                    CurrentDate = "2026-02-08";
                    return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Advanced to 2026-02-08." });
                case AssistantActionKind.RespondInboxMessage:
                    LastInboxActionId = step.Parameters.GetValueOrDefault("actionId");
                    if (step.Parameters.GetValueOrDefault("messageId") == "msg-101")
                        _inConversation = true;
                    return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = $"Responded {LastInboxActionId}." });
                case AssistantActionKind.RespondConversation:
                    _inConversation = false;
                    return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Answered press conference." });
                case AssistantActionKind.ControlMatchFlow:
                    var act = step.Parameters.GetValueOrDefault("action");
                    if (act == "set_playback" && step.Parameters.GetValueOrDefault("highlightMode") == "commentary_only")
                        AnimationsDisabled = true;
                    if (act == "kick_off") _matchPhase = "FirstHalf";
                    return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = $"Match flow {act} applied." });
                case AssistantActionKind.HandleDugoutAdvice:
                    _dialogOpen = true;
                    return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Dugout applied." });
                case AssistantActionKind.RespondDialog:
                    _dialogOpen = false;
                    return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Dialog answered." });
                case AssistantActionKind.ResetMatchTweaks:
                    return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Tweaks reset." });
                default:
                    return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Applied." });
            }
        }

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken ct = default) =>
            Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Verified." });
    }
}
