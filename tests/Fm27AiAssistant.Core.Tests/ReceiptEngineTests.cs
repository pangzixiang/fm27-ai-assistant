using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class ReceiptEngineTests
{
    private sealed class Gateway(GameActionApplyResult initial) : IGameGateway
    {
        public int Writes { get; private set; }
        public int Reads { get; private set; }
        public GameActionApplyResult Observation { get; set; } = new()
        {
            ObservedStatus = VerificationStatus.Unverified, ReadbackUnsupported = true, Message = "Refresh the page."
        };
        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameSnapshot { Save = new() { ClubId = "7", SaveFileName = "fixture.fm" }, CanApplyWrites = true });
        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken token = default)
        {
            Writes++;
            return Task.FromResult(initial);
        }
        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken token = default)
        {
            Reads++;
            return Task.FromResult(Observation);
        }
    }

    private static ActionProposal Proposal(AssistantActionKind kind, int count = 1) => new()
    {
        Steps = Enumerable.Range(1, count).Select(i => new ActionStep
        {
            StepId = i.ToString(), Title = "Step " + i, Kind = kind, TargetPlayerId = 37,
            Parameters = new() { ["operation"] = "confirm", ["private"] = "not-for-receipt" }
        }).ToList()
    };

    [Theory]
    [InlineData(AssistantActionKind.ManageContractOffer, VerificationStatus.PendingInGame, "get_transfers_and_contracts")]
    [InlineData(AssistantActionKind.SubmitTransferOrLoanBid, VerificationStatus.PendingInGame, "get_transfers_and_contracts")]
    [InlineData(AssistantActionKind.ApplyManagerCareerAction, VerificationStatus.PendingInGame, "get_club_management")]
    [InlineData(AssistantActionKind.ManageSquadRegistration, VerificationStatus.Unverified, "get_registration_and_numbers")]
    public async Task UnsupportedPollPreservesOriginalStatusAndStopsRepeatedReads(
        AssistantActionKind kind, VerificationStatus status, string nextRead)
    {
        var proposal = Proposal(kind);
        var native = new GameActionApplyResult
        {
            Submitted = true, ObservedStatus = status, Message = "Waiting for FM", ReadbackAfter = "Modal",
            Verification = "appliedButUnconfirmed", Evidence = JsonSerializer.SerializeToElement(new { playerId = 37 })
        };
        var gateway = new Gateway(native);
        var engine = new ActionExecutionEngine(gateway);
        var first = await engine.ConfirmAndApplyAsync(proposal);
        Assert.DoesNotContain("比赛中断", first.Summary);
        var result = await engine.RecheckUnverifiedAsync(proposal, default, first.StepOutcomes);
        var repeated = await engine.RecheckUnverifiedAsync(proposal, default, result.StepOutcomes);
        Assert.Equal(status, repeated.OverallStatus);
        Assert.Equal(1, gateway.Writes);
        Assert.Equal(1, gateway.Reads);
        var step = Assert.Single(repeated.StepOutcomes);
        Assert.True(step.SubmittedToGame);
        Assert.True(step.ReadbackUnsupported);
        Assert.Equal(native.ReadbackAfter, step.ReadbackAfter);
        Assert.Equal(native.Message, step.Message);
        Assert.Equal(native.Verification, step.Verification);
        Assert.Equal(native.Evidence, step.Evidence);
        Assert.Equal(nextRead, step.NextAction);
    }

    [Fact]
    public async Task ARealObservationPreservesInitialEvidenceAndDoesNotResubmit()
    {
        var proposal = Proposal(AssistantActionKind.ManageContractOffer);
        var gateway = new Gateway(new()
        {
            Submitted = true, ObservedStatus = VerificationStatus.Unverified,
            Message = "sent", ReadbackBefore = "A", ReadbackAfter = "B",
            Details = JsonSerializer.SerializeToElement(new { secret = "not-for-receipt" }),
            Evidence = JsonSerializer.SerializeToElement(new { value = 1 })
        });
        var engine = new ActionExecutionEngine(gateway);
        var receipt = await engine.ConfirmAndApplyAsync(proposal);
        foreach (var status in new[] { VerificationStatus.PendingInGame, VerificationStatus.Applied })
        {
            gateway.Observation = new GameActionApplyResult
            {
                ObservedStatus = status, ReadbackBefore = "C", ReadbackAfter = status.ToString(),
                Evidence = JsonSerializer.SerializeToElement(new { value = 2 })
            };
            receipt = await engine.RecheckUnverifiedAsync(proposal, default, receipt.StepOutcomes);
            Assert.Equal(status, receipt.OverallStatus);
            var step = Assert.Single(receipt.StepOutcomes);
            Assert.True(step.SubmittedToGame);
            Assert.Equal("sent", step.InitialMessage);
            Assert.Equal("A", step.ReadbackBefore);
            Assert.Equal("B", step.InitialReadbackAfter);
            Assert.Equal(status.ToString(), step.ReadbackAfter);
            Assert.Equal(1, step.InitialEvidence!.Value.GetProperty("value").GetInt32());
            Assert.Equal(2, step.Evidence!.Value.GetProperty("value").GetInt32());
            Assert.DoesNotContain("not-for-receipt", JsonSerializer.Serialize(step));
        }
        Assert.Equal(1, gateway.Writes);
    }

    [Theory]
    [InlineData(false, VerificationStatus.PendingInGame, VerificationStatus.Rejected)]
    [InlineData(false, VerificationStatus.Applied, VerificationStatus.PartialStopped)]
    [InlineData(false, VerificationStatus.Unverified, VerificationStatus.Unverified)]
    [InlineData(true, VerificationStatus.PendingInGame, VerificationStatus.PartialStopped)]
    [InlineData(true, VerificationStatus.Unverified, VerificationStatus.Unverified)]
    public async Task BlockedNoOpWaitingAndRevertedActionsDoNotTriggerDependentSteps(
        bool submitted, VerificationStatus status, VerificationStatus expected)
    {
        var gateway = new Gateway(new()
        {
            Submitted = submitted, ObservedStatus = status, AlreadyConfigured = status == VerificationStatus.Applied,
            ReadbackUnsupported = status == VerificationStatus.Unverified,
            Message = "Review the current page."
        });
        var engine = new ActionExecutionEngine(gateway);
        var proposal = Proposal(AssistantActionKind.ManageShirtNumbers, 2);
        var result = await engine.ConfirmAndApplyAsync(proposal);
        var step = Assert.Single(result.StepOutcomes);
        Assert.Equal(1, gateway.Writes);
        Assert.Equal(expected, result.OverallStatus);
        Assert.Equal(submitted, step.SubmittedToGame);
        Assert.Equal(status == VerificationStatus.Applied, step.AlreadyConfigured);
        if (!submitted) Assert.DoesNotContain("已提交", result.Summary);
    }

    [Theory]
    [InlineData(null, false, false, true, VerificationStatus.Unverified)]
    [InlineData(" ", false, false, true, VerificationStatus.Unverified)]
    [InlineData("CanContinue", false, false, false, VerificationStatus.Unverified)]
    [InlineData("CanContinue", true, false, true, VerificationStatus.Unverified)]
    [InlineData("CanContinue", false, true, true, VerificationStatus.PendingInGame)]
    [InlineData("SquadNumbers", false, false, true, VerificationStatus.PendingInGame)]
    [InlineData("CanContinue", false, false, true, VerificationStatus.Applied)]
    public void SquadNumberConfirmationRequiresDialogAndFlowEvidence(string? state, bool pageOpen, bool dialogOpen,
        bool accepted, VerificationStatus expected) =>
        Assert.Equal(expected, ShirtNumberConfirmationRules.Observe(state, pageOpen, dialogOpen, accepted));

    [Theory]
    [InlineData("确认球衣号码", true)]
    [InlineData("Confirm Squad Numbers", true)]
    [InlineData("是否提交这个阵容名单？", false)]
    [InlineData("确认转会", false)]
    [InlineData("确认清除球衣号码？", false)]
    [InlineData("确定取消球衣号码分配？", false)]
    [InlineData("Confirm reset of squad numbers", false)]
    [InlineData("Shirt numbers", false)]
    public void OtherDialogsMustNotBeAnsweredAsNumberConfirmations(string title, bool accepted) =>
        Assert.Equal(accepted, ShirtNumberConfirmationRules.IsConfirmation(new() { IsOpen = true, Title = title }));

    [Fact]
    public void ContractFallbackRequiresACleanMiss()
    {
        var miss = new PersonMenuResult(false, "translated label");
        Assert.True(miss.CanTryRenewalFallback);
        Assert.False((miss with { Ok = true }).CanTryRenewalFallback);
        Assert.False((miss with { InvocationFailed = true }).CanTryRenewalFallback);
        Assert.False((miss with { HasFutureTransfer = true }).CanTryRenewalFallback);
        Assert.False((miss with { Disabled = (7, "PersonOfferContract", "本地文字") }).CanTryRenewalFallback);
    }

    [Fact]
    public void RegistrationEvidenceKeepsNativeDraftSignalsAndSelectionsSeparate()
    {
        var before = new SquadRegistrationSnapshot
        {
            IsPageOpen = true, CompetitionName = "Serie A", HasMadeChanges = true, HasUnconfirmedChanges = true,
            Players = [new() { PlayerId = 42, IsRegistered = true }, new() { PlayerId = 37, IsRegistered = true }]
        };
        var result = ActionReceiptEvidence.Registration("confirm", before, new(), true, "same-key", false);
        var draft = result.GetProperty("before");
        Assert.True(draft.GetProperty("hasMadeChanges").GetBoolean());
        Assert.Equal("[37,42]", draft.GetProperty("selectedIds").GetRawText());
        Assert.Equal("same-key", result.GetProperty("dialogKey").GetString());
        Assert.False(result.GetProperty("dialogAccepted").GetBoolean());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("after").GetProperty("hasUnconfirmedChanges").ValueKind);
    }

    [Fact]
    public void ObservedAndRequestedIdentitiesAreNeverInterchanged()
    {
        var step = Proposal(AssistantActionKind.ManageContractOffer).Steps[0];
        var panel = ActionReceiptEvidence.Contract(step, new() { PlayerId = 23, Stage = "Terms" });
        Assert.Equal(37, panel.GetProperty("requestedPlayerId").GetInt32());
        Assert.Equal(23, panel.GetProperty("observedPlayerId").GetInt32());
        Assert.DoesNotContain("not-for-receipt", panel.ToString());
        step.Parameters["offPlayerId"] = "23";
        step.Parameters["slotIndex"] = "3";
        var sub = ActionReceiptEvidence.Substitution(step, new()
        {
            MatchId = "one", KickoffLineup = [new() { SelectionSlotIndex = 3, PlayerId = 23 }], SubsRemaining = 2
        }, "binding");
        Assert.Equal("one", sub.GetProperty("matchId").GetString());
        Assert.Equal(37, sub.GetProperty("incomingPlayerId").GetInt32());
        Assert.Equal(23, sub.GetProperty("observedSlotPlayerId").GetInt32());
        Assert.Equal(2, sub.GetProperty("subsRemaining").GetInt32());
    }

    [Fact]
    public void RecheckingAnOldSalePreservesTheOriginalUnverifiedSubmission()
    {
        var step = new ActionStep { Kind = AssistantActionKind.RespondInboxMessage };
        var prior = ActionReceiptRules.Observe(step, new()
        {
            Submitted = true, ObservedStatus = VerificationStatus.Unverified,
            Verification = "appliedButUnconfirmed", ReadbackAfter = "mustRespondCount=0"
        });
        var result = ActionReceiptRules.Observe(step, InboxMessageReadRules.SaleUnavailable(readback: true), prior, readOnly: true);
        Assert.True(result.SubmittedToGame);
        Assert.True(result.ReadbackUnsupported);
        Assert.Equal(VerificationStatus.Unverified, result.Status);
        Assert.Equal(prior.Verification, result.Verification);
        Assert.Equal(prior.ReadbackAfter, result.ReadbackAfter);
    }

    [Fact]
    public async Task DirectReceiptCarriesVerification()
    {
        var gateway = new Gateway(new()
        {
            Submitted = true, ObservedStatus = VerificationStatus.Unverified, Verification = "appliedButUnconfirmed"
        });
        var response = await GameToolCatalog.ExecuteAsync(gateway, "respond_inbox_message",
            JsonSerializer.SerializeToElement(new { message_id = "42", action_id = "reply" }), default);
        Assert.Equal("appliedButUnconfirmed", response.Data!.Value.GetProperty("verification").GetString());
    }

    [Theory]
    [InlineData("propose_transfer_action")]
    [InlineData("propose_transfer_or_loan_bid")]
    public void BidSchemasDoNotAdvertiseEditorOnlyFields(string tool)
    {
        var schema = GameToolCatalog.McpDefinitions.Concat(GameToolCatalog.Definitions).First(d => d.Name == tool);
        Assert.DoesNotContain("wage_percent", schema.ParametersJsonSchema);
        Assert.DoesNotContain("clauses", schema.ParametersJsonSchema);
        Assert.Contains("native FM27 offer editor", schema.Description);
    }

    [Theory]
    [InlineData("PersonStopScoutPlayersClub", "停止考察球员", ScoutingDecision.AlreadyActive)]
    [InlineData("PersonCancelScoutPlayersClub", "考察球员", ScoutingDecision.Missing)]
    [InlineData("PersonScoutPlayersNational", "考察球员", ScoutingDecision.Missing)]
    [InlineData("", "Scout Player", ScoutingDecision.Missing)]
    [InlineData("PersonScoutPlayersClub", "取消考察球员", ScoutingDecision.Reject)]
    [InlineData("PersonScoutPlayersClub", "Stop Scouting", ScoutingDecision.Reject)]
    [InlineData("PersonScoutPlayersClub", "Cancel Scout Player", ScoutingDecision.Reject)]
    [InlineData("PersonScoutPlayersClub", "考察球员 (任何球探 - 持续一周)", ScoutingDecision.Start)]
    public void ClubScoutingNeverInvokesAnInverseAction(string action, string path, ScoutingDecision decision) =>
        Assert.Equal(decision, ScoutingMenuRules.Decide([(action, path, true)]));

    [Fact]
    public void DisabledOrConflictingScoutEntriesCannotStartScouting()
    {
        var start = (ScoutingMenuRules.Start, "Scout Player", true);
        Assert.Equal(ScoutingDecision.Reject, ScoutingMenuRules.Decide([start, start]));
        Assert.Equal(ScoutingDecision.AlreadyActive, ScoutingMenuRules.Decide([start, (ScoutingMenuRules.Stop, "Stop", true)]));
        Assert.Equal(ScoutingDecision.Reject, ScoutingMenuRules.Decide([(ScoutingMenuRules.Start, "Scout Player", false)]));
    }

    [Fact]
    public void SquadNumberAutoAssignmentRequiresTheSameRosterAndDistinctRealNumbers()
    {
        var page = new ShirtNumbersSnapshot
        {
            IsPageOpen = true, Players = [new() { PlayerId = 7, CurrentNumber = 10 }, new() { PlayerId = 9, CurrentNumber = 11 }]
        };
        var first = page.Players[0];
        var second = page.Players[1];
        Assert.False(ShirtNumberConfirmationRules.CanAutoAssign(new(), false));
        Assert.False(ShirtNumberConfirmationRules.CanAutoAssign(page with { Players = [] }, false));
        Assert.False(ShirtNumberConfirmationRules.CanAutoAssign(page, true));
        Assert.True(ShirtNumberConfirmationRules.AutoAssignmentVerified(page, page with { Players = [second, first] }, false));
        foreach (var bad in new[] { new ShirtNumbersSnapshot(), page with { Players = [] },
                     page with { Players = [first, second with { CurrentNumber = 10 }] },
                     page with { Players = [first, second with { PlayerId = 8 }] },
                     page with { Players = [first, second with { CurrentNumber = null }] } })
            Assert.False(ShirtNumberConfirmationRules.AutoAssignmentVerified(page, bad, false));
    }

    [Theory]
    [InlineData(VerificationStatus.Unverified, 2, VerificationStatus.PartialStopped)]
    [InlineData(VerificationStatus.Rejected, 2, VerificationStatus.PartialStopped)]
    [InlineData(VerificationStatus.Applied, 3, VerificationStatus.PartialStopped)]
    [InlineData(VerificationStatus.Applied, 2, VerificationStatus.Applied)]
    public async Task PartialBatchOnlyCompletesWhenEveryStepIsConfirmed(
        VerificationStatus observed, int count, VerificationStatus expected)
    {
        var gateway = new Gateway(new()) { Observation = new() { ObservedStatus = observed } };
        var proposal = Proposal(AssistantActionKind.ManageContractOffer, count);
        var previous = new StepExecutionOutcome[]
        {
            new() { SubmittedToGame = true, StepId = "1", Status = VerificationStatus.Applied },
            new() { SubmittedToGame = true, StepId = "2", Status = VerificationStatus.Unverified }
        };
        var result = await new ActionExecutionEngine(gateway).RecheckUnverifiedAsync(
            proposal, default, previous, previousStatus: VerificationStatus.PartialStopped);
        Assert.Equal(expected, result.OverallStatus);
        Assert.Equal(1, gateway.Reads);
        Assert.Equal(0, gateway.Writes);
        Assert.Equal(2, result.StepOutcomes.Count);
    }

    [Fact]
    public void VisibleBarNeedsAnUnambiguousIdentityAtTheExpectedSlotWithNumberAndPosition()
    {
        var on = new PlayerSnapshot { PlayerId = 37, Name = "张三", EnglishName = "Zhang", SelectionSlotIndex = 3 };
        var off = new PlayerSnapshot { PlayerId = 23, Name = "李四" };
        var row = new VisibleLineupRow { Name = "张三", StarterIndex = 3, ShirtNumber = 10, SlotLabel = "左后卫" };
        var match = new MatchSnapshot
        {
            IsDuringMatch = true, HasLiveLineupReadback = true, LineupSource = "visible-bar",
            KickoffLineup = [on], VisibleStarters = [row]
        };
        var sample = new GameSnapshot { Match = match, Squad = [on, off] };
        static VisibleLineupRow? Confirm(GameSnapshot input) => VisibleSubstitutionRules.ConfirmedIncoming(input, 3, 23, 37);
        Assert.Equal(row, Confirm(sample));
        Assert.NotNull(Confirm(sample with { Match = match with { VisibleStarters = [row with { Name = "ZHANG" }] } }));
        Assert.Null(Confirm(sample with { Squad = [on] }));
        Assert.Null(Confirm(sample with { Squad = [on, off, on with { PlayerId = 62 }] }));
        Assert.Null(Confirm(sample with { Squad = [on, off, new() { PlayerId = 62, EnglishName = "张三" }] }));
        Assert.Null(Confirm(sample with { Match = match with { VisibleBench = [row with { IsSubstitute = true }] } }));
        foreach (var bad in new[] { row with { StarterIndex = 4 }, row with { ShirtNumber = null },
                     row with { ShirtNumber = 0 }, row with { Name = "李四" }, row with { SlotLabel = "" } })
            Assert.Null(Confirm(sample with { Match = match with { VisibleStarters = [bad] } }));
        var step = new ActionStep { TargetPlayerId = 37, Parameters = new() { ["offPlayerId"] = "23", ["slotIndex"] = "3" } };
        var evidence = ActionReceiptEvidence.Substitution(step, match, "visible-bar", "onPitch");
        Assert.Equal(10, evidence.GetProperty("observedShirtNumber").GetInt32());
        Assert.Equal("左后卫", evidence.GetProperty("observedPosition").GetString());
    }

    [Theory]
    [InlineData(false, true, 37, "Submitted", true, VerificationStatus.Applied, true)]
    [InlineData(true, true, 37, "Submitted", true, VerificationStatus.Applied, false)]
    [InlineData(true, false, 37, "Submitted", true, VerificationStatus.Unverified, false)]
    [InlineData(true, true, 38, "Submitted", true, VerificationStatus.Unverified, false)]
    [InlineData(true, true, 37, "Submitted", false, VerificationStatus.Unverified, false)]
    [InlineData(true, false, 37, "None", false, VerificationStatus.Unverified, false)]
    [InlineData(true, true, 37, "ReadyToFinalize", false, VerificationStatus.Unverified, false)]
    [InlineData(true, true, 37, "BrokenDown", false, VerificationStatus.Rejected, false)]
    [InlineData(true, true, 38, "BrokenDown", false, VerificationStatus.Unverified, false)]
    public void FinalizationRequiresSamePlayerAndFreshSubmissionEvidence(bool attempted, bool open, int playerId,
        string stage, bool submitted, VerificationStatus status, bool already)
    {
        var step = new ActionStep { TargetPlayerId = 37, Parameters = new() { ["operation"] = "finalize" } };
        var panel = new ContractNegotiationSnapshot
        {
            IsActive = true, PlayerId = playerId, PlayerName = "Alex", Stage = stage, SubmittedToGame = submitted
        };
        var receipt = ActionReceiptEvidence.ContractFinalization(step, "Alex", panel, open, attempted);
        Assert.Equal(status, receipt.ObservedStatus);
        Assert.Equal(attempted, receipt.Submitted);
        Assert.Equal(already, receipt.AlreadyConfigured);
        if (attempted && !open)
        {
            Assert.Equal("PanelClosed", receipt.ReadbackAfter);
            Assert.Equal(JsonValueKind.Null, receipt.Evidence!.Value.GetProperty("offerSubmitted").ValueKind);
        }
    }

    [Fact]
    public void ScoutingUsesOnlyTheUniqueEnabledTopLevelDefaultAmongMultipleChoices()
    {
        const string path = "考察球员 (任何球探 - 持续一周)";
        var oneWeek = (ScoutingMenuRules.Start, path, true);
        var nested = (ScoutingMenuRules.Start, "考察>" + path, true);
        var other = (ScoutingMenuRules.Start, "考察球员 (任何球探 - 持续两周)", true);
        var choice = ScoutingMenuRules.Select([nested, other, oneWeek, (ScoutingMenuRules.Stop, "停止考察", false)]);
        Assert.Equal(ScoutingDecision.Start, choice.Decision);
        Assert.Equal(path, choice.Path);
        Assert.Equal("topLevelAnyScoutOneWeek", choice.Reason);
        Assert.Equal(ScoutingDecision.Reject, ScoutingMenuRules.Select([oneWeek, oneWeek]).Decision);
        Assert.Equal(ScoutingDecision.Reject, ScoutingMenuRules.Select([nested, other]).Decision);
        Assert.Equal(ScoutingDecision.Reject, ScoutingMenuRules.Select([nested, other, (ScoutingMenuRules.Start, path, false)]).Decision);
        Assert.Equal(ScoutingDecision.Reject, ScoutingMenuRules.Select([other, (ScoutingMenuRules.Start, "取消" + path, true)]).Decision);
        var active = ScoutingMenuRules.Select([oneWeek, nested, other, (ScoutingMenuRules.Stop, "停止考察", true)]);
        Assert.Equal(ScoutingDecision.AlreadyActive, active.Decision);
        Assert.Null(active.Path);
    }
}
