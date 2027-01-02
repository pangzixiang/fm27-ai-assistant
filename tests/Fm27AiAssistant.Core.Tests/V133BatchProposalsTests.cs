using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Bridge;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.33: the propose_batch tool and propose_tactic_change(operation="batch").
/// Covers the batch rules (item and step limits, inherited titles and rationales, match-mode and
/// substitution guards), the memoised staging reads, the cheaper snapshot handling for multi-step
/// writes and the client-visible tool registration.
/// </summary>
public sealed class V133BatchProposalsTests
{
    // ---------- propose_tactic_change(operation="batch") ----------

    [Fact]
    public async Task TacticBatchStagesEveryChangeAsOneProposalAndReadsTheTacticDetailOnce()
    {
        var gateway = new BatchGateway();
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_tactic_change", Json("""
            {"operation":"batch","title":"Press the opposition","rationale":"One decision","changes":[
              {"operation":"set_team_instruction","instruction_id":9,"option_id":1},
              {"operation":"set_player_instruction","slot_index":6,"instruction_id":12,"option_id":3}]}
            """), CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        Assert.Equal("Press the opposition", proposal.Title);
        Assert.Equal("One decision", proposal.Rationale);
        Assert.Equal(2, proposal.Steps.Count);
        Assert.Equal(AssistantActionKind.ApplyPreMatchTeamInstruction, proposal.Steps[0].Kind);
        Assert.Equal(AssistantActionKind.ApplyPlayerInstruction, proposal.Steps[1].Kind);
        Assert.All(proposal.Steps, step => Assert.True(step.RequiresOutsideMatch));
        Assert.All(proposal.Steps, step => Assert.False(step.RequiresDuringMatch));
        // Both changes read the same tactics page, so the batch pays for one read only.
        Assert.Equal(1, gateway.TacticDetailCalls);

        var applied = await new ActionExecutionEngine(gateway).ConfirmAndApplyAsync(proposal, CancellationToken.None);
        Assert.Equal(VerificationStatus.Applied, applied.OverallStatus);
        Assert.Equal(2, gateway.ExecutedSteps.Count);
        Assert.All(applied.StepOutcomes, outcome => Assert.Equal(VerificationStatus.Applied, outcome.Status));
    }

    [Fact]
    public async Task StarterRequiresNameAndChecksBothSingleAndBatchBeforeSubmission()
    {
        var game = new BatchGateway();
        var args = new { operation = "set_starter", player_id = 206, slot_index = 6, title = "Select", rationale = "Rest" };
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_tactic_change", JsonSerializer.SerializeToElement(args)));
        var wrong = new { args.operation, args.slot_index, args.player_id, args.title, args.rationale, player_name = "Anchor" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => GameToolCatalog.ExecuteAsync(game, "propose_tactic_change",
            JsonSerializer.SerializeToElement(wrong), default));
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(game, "propose_batch",
            BatchJson("Raw", "No player name", ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchLineupSlot","target_player_id":206,"parameters":{"slotIndex":"6"}}""")), default));
        var good = wrong with { player_name = "Young Gun" };
        var preview = await GameToolCatalog.ExecuteAsync(game, "propose_tactic_change", JsonSerializer.SerializeToElement(good), default);
        var step = Assert.Single(preview.Proposal!.Steps);
        Assert.Equal("Young Gun", step.Parameters["playerName"]);
        Assert.Contains("Young Gun (#206) · ST", step.Diff!.After);
        var wrongInBatch = wrong with { slot_index = 7, player_id = 107 }; // Creator, not Anchor
        await Assert.ThrowsAsync<InvalidOperationException>(() => GameToolCatalog.ExecuteAsync(game, "propose_tactic_change",
            JsonSerializer.SerializeToElement(new { operation = "batch", changes = new[] { good, wrongInBatch }, args.title, args.rationale }), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => GameToolCatalog.ExecuteAsync(game, "propose_batch",
            BatchJson("Pair", "Two", ("propose_tactic_change", JsonSerializer.Serialize(good)),
                ("propose_tactic_change", JsonSerializer.Serialize(wrongInBatch))), default));
        game.Snapshot = game.Snapshot with { Squad = [new PlayerSnapshot { PlayerId = 206, Name = "Someone Else" }] };
        var result = await new ActionExecutionEngine(game).ConfirmAndApplyAsync(preview.Proposal);
        Assert.NotEqual(VerificationStatus.Applied, result.OverallStatus);
        Assert.Empty(game.ExecutedSteps);
    }

    // The native swap made the fourth change redundant before the batch reached it.
    private static async Task<(BatchGateway Game, ActionProposal Proposal)> LineupSwap()
    {
        int[] slots = [6, 7, 9, 13, 16, 14];
        var squad = Enumerable.Range(101, slots.Length)
            .Select(id => new PlayerSnapshot { PlayerId = id, Name = $"Player {id}" }).ToList();
        var game = new BatchGateway { Snapshot = PreMatchSnapshot() with { Squad = squad } };
        var args = JsonSerializer.SerializeToElement(new
        {
            operation = "batch", title = "Rotate", rationale = "Rest",
            changes = squad.Select((player, i) => new
            {
                operation = "set_starter", slot_index = slots[i], player_id = player.PlayerId, player_name = player.Name
            })
        });
        var staged = await GameToolCatalog.ExecuteAsync(game, "propose_tactic_change", args, default);
        game.StepResults[4] = ExistingPick(13, 104);
        return (game, Assert.IsType<ActionProposal>(staged.Proposal));
    }

    private static GameActionApplyResult ExistingPick(int slot, int id) => new()
    {
        ObservedStatus = VerificationStatus.Applied, Submitted = false, AlreadyConfigured = true,
        ReadbackAfter = $"Player {id} (#{id}) · MC", Evidence = PreMatchSelection.ExistingSlotEvidence(slot, id, id)
    };

    [Fact]
    public async Task ExistingBenchPickDoesNotRepeatTheSwapOrSkipTheRemainingPicks()
    {
        var (game, proposal) = await LineupSwap();
        var engine = new ActionExecutionEngine(game);
        var result = await engine.ConfirmAndApplyAsync(proposal, includeReadbackSnapshot: false);
        Assert.Equal(VerificationStatus.Applied, result.OverallStatus);
        Assert.Equal(proposal.Steps, game.ExecutedSteps);
        Assert.Equal(new[] { true, true, true, false, true, true }, result.StepOutcomes.Select(x => x.SubmittedToGame));
        var existing = result.StepOutcomes[3];
        Assert.True(existing.AlreadyConfigured);
        Assert.Equal(13, existing.Evidence!.Value.GetProperty("slotIndex").GetInt32());
        Assert.Equal(104, existing.Evidence.Value.GetProperty("requestedPlayerId").GetInt32());
        Assert.Equal(104, existing.Evidence.Value.GetProperty("observedPlayerId").GetInt32());
        var recheck = await engine.RecheckUnverifiedAsync(proposal, default, result.StepOutcomes);
        Assert.Equal(result.StepOutcomes, recheck.StepOutcomes);
        Assert.Equal(proposal.Steps, game.ExecutedSteps);
    }

    [Fact]
    public async Task ExistingPicksCanStartABatchButNeverMaskALaterFailure()
    {
        var (game, proposal) = await LineupSwap();
        game.StepResults[1] = ExistingPick(6, 101);
        game.FailAtStep = 5;
        var result = await new ActionExecutionEngine(game).ConfirmAndApplyAsync(proposal);
        Assert.Equal(VerificationStatus.PartialStopped, result.OverallStatus);
        Assert.Equal(proposal.Steps.Take(5), game.ExecutedSteps);
        Assert.Equal(VerificationStatus.Failed, result.StepOutcomes[^1].Status);
    }

    [Fact]
    public async Task UnprovenExistingPickCannotAdvanceOrBeReplayedByRecheck()
    {
        var (game, proposal) = await LineupSwap();
        var existing = game.StepResults[4];
        foreach (var invalid in new[]
        {
            existing with { AlreadyConfigured = null, Evidence = null }, // previous plugin
            existing with { AlreadyConfigured = false },
            existing with { ReadbackUnsupported = true },
            existing with { Verification = "notApplied" },
            existing with { FlowStateNeedsRefresh = true },
            existing with { NextAction = "respond_dialog" },
            existing with { StopReason = "blocked" },
            existing with { ReadbackAfter = " " },
            existing with { Evidence = null },
            existing with { Evidence = Json("[]") },
            existing with { Evidence = Json("""{"slotIndex":13,"requestedPlayerId":104}""") },
            existing with { Evidence = Json("""{"slotIndex":"13","requestedPlayerId":104,"observedPlayerId":104}""") },
            existing with { Evidence = PreMatchSelection.ExistingSlotEvidence(12, 104, 104) },
            existing with { Evidence = PreMatchSelection.ExistingSlotEvidence(13, 105, 104) },
            existing with { Evidence = PreMatchSelection.ExistingSlotEvidence(13, 104, 105) },
            existing with { ObservedStatus = VerificationStatus.Unverified },
            existing with { ObservedStatus = VerificationStatus.Rejected }
        })
        {
            game.ExecutedSteps.Clear();
            game.StepResults[4] = invalid;
            var engine = new ActionExecutionEngine(game);
            var result = await engine.ConfirmAndApplyAsync(proposal);
            Assert.Equal(VerificationStatus.PartialStopped, result.OverallStatus);
            var checkedAgain = await engine.RecheckUnverifiedAsync(proposal, default, result.StepOutcomes, result.OverallStatus);
            Assert.Equal(VerificationStatus.PartialStopped, checkedAgain.OverallStatus);
            Assert.Equal(4, checkedAgain.StepOutcomes.Count);
            Assert.Equal(proposal.Steps.Take(4), game.ExecutedSteps);
        }
    }

    [Fact]
    public async Task ExistingPickCannotAdvanceMixedOrConflictingPlans()
    {
        var (game, proposal) = await LineupSwap();
        var last = proposal.Steps[^1];
        foreach (var conflict in new[]
        {
            last with { Kind = AssistantActionKind.ApplyPreMatchRole },
            last with { TargetPlayerId = 104, Parameters = new() { ["slotIndex"] = "14", ["playerName"] = "Player 104" } },
            last with { Parameters = new(last.Parameters) { ["slotIndex"] = "6" } },
            last with { Parameters = new(last.Parameters) { ["slotIndex"] = "26" } }
        })
        {
            game.ExecutedSteps.Clear();
            proposal.Steps[^1] = conflict;
            var result = await new ActionExecutionEngine(game).ConfirmAndApplyAsync(proposal);
            Assert.Equal(VerificationStatus.PartialStopped, result.OverallStatus);
            Assert.Equal(proposal.Steps.Take(4), game.ExecutedSteps);
        }
    }

    [Fact]
    public async Task ExistingSinglePickKeepsItsOwnAppliedReceipt()
    {
        var (game, proposal) = await LineupSwap();
        game.StepResults[1] = ExistingPick(13, 104);
        var single = proposal with { Steps = [proposal.Steps[3]] };
        var result = await new ActionExecutionEngine(game).ConfirmAndApplyAsync(single);
        Assert.Equal(VerificationStatus.Applied, result.OverallStatus);
        Assert.False(Assert.Single(result.StepOutcomes).SubmittedToGame);
        Assert.Equal(single.Steps, game.ExecutedSteps);
    }

    // ---------- propose_batch: homogeneous and heterogeneous batches ----------

    [Fact]
    public async Task ProposeBatchStagesHomogeneousItemsAsOneProposal()
    {
        var gateway = new BatchGateway();
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch", BatchJson("Line-up plan", "Two changes",
            ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchLineupSlot","target_player_id":206,"parameters":{"slotIndex":"16","playerName":"Young Gun"}}"""),
            ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchRole","target_player_id":106,"parameters":{"slotIndex":"6","role":"DAM","phase":"ip"}}""")),
            CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        Assert.Equal("Line-up plan", proposal.Title);
        Assert.Equal("Two changes", proposal.Rationale);
        Assert.Equal(2, proposal.Steps.Count);
        Assert.Equal(AssistantActionKind.ApplyPreMatchLineupSlot, proposal.Steps[0].Kind);
        Assert.Equal(AssistantActionKind.ApplyPreMatchRole, proposal.Steps[1].Kind);
        Assert.Equal(206, proposal.Steps[0].TargetPlayerId);
        Assert.Equal(106, proposal.Steps[1].TargetPlayerId);
        Assert.All(proposal.Steps, step => Assert.True(step.RequiresOutsideMatch));
    }

    [Fact]
    public async Task ProposeBatchStagesHeterogeneousItemsAsOneProposal()
    {
        var gateway = new BatchGateway();
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch", BatchJson("Match-day plan", "Mixed tools",
            ("propose_tactic_change", """{"operation":"set_team_instruction","instruction_id":9,"option_id":1}"""),
            ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchRole","target_player_id":106,"parameters":{"slotIndex":"6","role":"DAM","phase":"ip"}}"""),
            ("propose_set_piece_change", """{"kind":"corner","operation":"set_delivery","delivery":"in"}""")),
            CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        Assert.Equal(3, proposal.Steps.Count);
        Assert.Equal(AssistantActionKind.ApplyPreMatchTeamInstruction, proposal.Steps[0].Kind);
        Assert.Equal(AssistantActionKind.ApplyPreMatchRole, proposal.Steps[1].Kind);
        Assert.Equal(AssistantActionKind.ApplySetPieceRoutine, proposal.Steps[2].Kind);
        Assert.All(proposal.Steps, step => Assert.True(step.RequiresOutsideMatch));
        Assert.Equal("in", proposal.Steps[2].Parameters["delivery"]);
    }

    [Fact]
    public async Task ProposeBatchReadsEveryStagingPageAtMostOnce()
    {
        var gateway = new BatchGateway();
        gateway.Snapshot.Squad.AddRange("ABCDEF".Select((n, i) => new PlayerSnapshot { Name = n.ToString(), PlayerId = 300 + i }));
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch", BatchJson("Read once", "One pass",
            ("propose_tactic_change", """{"operation":"set_team_instruction","instruction_id":9,"option_id":1}"""),
            ("propose_tactic_change", """{"operation":"set_team_instruction","instruction_id":9,"option_id":2}"""),
            ("propose_set_piece_change", """{"kind":"corner","operation":"set_delivery","delivery":"in"}"""),
            ("propose_set_piece_change", """{"kind":"corner","operation":"set_delivery","delivery":"out"}"""),
            ("propose_set_piece_takers_change", """{"kind":"corner","side":"right","operation":"move","player":"Zhang","to_order":2}"""),
            ("propose_set_piece_takers_change", """{"kind":"corner","side":"right","operation":"add","player":"Newcomer","to_order":5}"""),
            ("propose_penalties_change", """{"operation":"set_rule","rule":"allow_two_goals","enabled":true}"""),
            ("propose_penalties_change", """{"operation":"move","player":"Fabio","to_order":2}"""),
            ("propose_captains_change", """{"operation":"set_captain","player":"Fabio"}"""),
            ("propose_captains_change", """{"operation":"set_vice_captain","player":"Zhang"}"""),
            ("propose_training_week_style", """{"week_date":"2026-02-09","style":"General"}"""),
            ("propose_training_week_style", """{"week_date":"2026-02-09","style":"Tactical"}"""),
            ("propose_coach_assignments_change", """{"operation":"assign","coach":"GK Coach","area":"gk"}"""),
            ("propose_coach_assignments_change", """{"operation":"assign","coach":"GK Coach","area":"fitness"}"""),
            ("propose_mentoring_change", """{"operation":"create","player_1":"A","player_2":"B","player_3":"C","group_name":"Mentors"}"""),
            ("propose_mentoring_change", """{"operation":"create","player_1":"D","player_2":"E","player_3":"F","group_name":"Young"}"""),
            ("propose_opposition_instructions_change", """{"operation":"set_player","player":"Opp Wing","field":"pressing","value":"Always"}"""),
            ("propose_opposition_instructions_change", """{"operation":"set_player","player":"Opp Wing","field":"marking","value":"Always"}""")),
            CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        Assert.Equal(18, proposal.Steps.Count);
        // Every staging page is read once for the whole batch, never once per item.
        Assert.Equal(1, gateway.TacticDetailCalls);
        Assert.Equal(1, gateway.SetPiecesCalls);
        Assert.Equal(1, gateway.SetPieceTakersCalls);
        Assert.Equal(1, gateway.PenaltiesCalls);
        Assert.Equal(1, gateway.CaptainsCalls);
        Assert.Equal(1, gateway.TrainingWeekStylesCalls);
        Assert.Equal(1, gateway.CoachAssignmentsCalls);
        Assert.Equal(1, gateway.MentoringCalls);
        Assert.Equal(1, gateway.OppositionInstructionsCalls);
    }

    // ---------- inherited title and rationale ----------

    [Fact]
    public async Task ProposeBatchItemsWithoutTitleOrRationaleInheritTheBatchTitleAndRationale()
    {
        var gateway = new BatchGateway();
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch", BatchJson("Squad reset", "One coherent reset",
            ("propose_tactic_change", """{"operation":"set_team_instruction","instruction_id":9,"option_id":1}"""),
            ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchRole","target_player_id":106,"parameters":{"slotIndex":"6","role":"DAM","phase":"ip"}}""")),
            CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        Assert.Equal("Squad reset", proposal.Title);
        Assert.Equal("One coherent reset", proposal.Rationale);
        Assert.Equal(2, proposal.Steps.Count);
        Assert.Equal("Squad reset [1]", proposal.Steps[0].Title);
        Assert.Equal("Squad reset [2]", proposal.Steps[1].Title);
        Assert.Equal("One coherent reset", proposal.Steps[0].Diff.Reason);
        Assert.Equal("One coherent reset", proposal.Steps[1].Diff.Reason);
    }

    // ---------- rejections ----------

    [Fact]
    public async Task ProposeBatchRejectsAnEmptyItemList()
    {
        var gateway = new BatchGateway();
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            Json("""{"title":"Nothing","rationale":"Nothing","items":[]}"""), CancellationToken.None));
    }

    [Fact]
    public async Task ProposeBatchRejectsMoreThanThirtyItems()
    {
        var gateway = new BatchGateway();
        var items = Enumerable.Range(0, 31).Select(_ =>
            ("propose_tactic_change", """{"operation":"set_team_instruction","instruction_id":9,"option_id":1}""")).ToArray();
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Too many", "Thirty one", items), CancellationToken.None));
    }

    [Fact]
    public async Task ProposeBatchRejectsANestedBatchItem()
    {
        var gateway = new BatchGateway();
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Nested", "Nested batch",
                ("propose_batch", """{"title":"Inner","rationale":"Inner","items":[]}""")),
            CancellationToken.None));
    }

    [Fact]
    public async Task ProposeBatchRejectsANonProposalToolItem()
    {
        var gateway = new BatchGateway();
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Read only", "Not a proposal",
                ("get_tactics", "{}")),
            CancellationToken.None));
    }

    [Fact]
    public async Task ProposeBatchRejectsInvalidItemArguments()
    {
        var gateway = new BatchGateway();
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Bad arguments", "Missing operation",
                ("propose_tactic_change", """{"style":"Positive"}""")),
            CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Bad arguments", "Unknown argument",
                ("propose_tactic_change", """{"operation":"set_style","style":"Positive","bogus":1}""")),
            CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Bad arguments", "Wrong type",
                ("propose_tactic_change", """{"operation":"set_mentality","mentality":"Attacking","slot_index":"two"}""")),
            CancellationToken.None));
    }

    [Fact]
    public async Task ProposeBatchRejectsAMixOfInMatchAndOutsideMatchItems()
    {
        var gateway = new BatchGateway { Snapshot = DuringMatchSnapshot() };
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Mixed", "Live and pre-match",
                ("propose_live_tweak", """{"tweak_id":"Tweak_1"}"""),
                ("propose_squad_or_training_action",
                    """{"action_kind":"ApplyPreMatchLineupSlot","target_player_id":106,"parameters":{"slotIndex":"6","playerName":"Anchor"}}""")),
            CancellationToken.None));
    }

    [Fact]
    public async Task LiveMatchRoleIsScopedToTheCurrentPlayerAndMatch()
    {
        var gateway = new BatchGateway { Snapshot = DuringMatchSnapshot() };
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Role", "Adjust during the game", ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchRole","target_player_id":106,"parameters":{"slotIndex":"6","role":"DAM","phase":"ip"}}""")),
            CancellationToken.None);
        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        var step = Assert.Single(proposal.Steps);
        Assert.True(step.RequiresDuringMatch);
        Assert.False(step.RequiresOutsideMatch);
        Assert.Equal(gateway.Snapshot.Match.StateFingerprint, proposal.ExpectedMatchFingerprint);
        Assert.Equal(106, step.TargetPlayerId);
    }

    // ---------- live-match batches ----------

    [Fact]
    public async Task LiveMatchBatchStagesSubstitutionTweakAndMentalityAndRefreshesTheSnapshotBeforeEachStep()
    {
        var gateway = new BatchGateway { Snapshot = DuringMatchSnapshot() };
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch", BatchJson("In-match plan", "React now",
            ("propose_match_substitution", """{"slot_index":6,"off_player_id":106,"on_player_id":206,"rationale":"Tired"}"""),
            ("propose_live_tweak", """{"tweak_id":"Tweak_1"}"""),
            ("propose_tactic_change", """{"operation":"set_mentality","mentality":"Attacking"}""")),
            CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        Assert.Equal(3, proposal.Steps.Count);
        Assert.Equal(AssistantActionKind.MakeMatchSubstitution, proposal.Steps[0].Kind);
        Assert.Equal(AssistantActionKind.ToggleTeamTacticalTweak, proposal.Steps[1].Kind);
        Assert.Equal(AssistantActionKind.SetTacticMentality, proposal.Steps[2].Kind);
        Assert.All(proposal.Steps, step => Assert.True(step.RequiresDuringMatch));
        Assert.All(proposal.Steps, step => Assert.False(step.RequiresOutsideMatch));
        Assert.Equal(gateway.Snapshot.Match.StateFingerprint, proposal.ExpectedMatchFingerprint);
        Assert.Equal(37, proposal.ProposedAtMatchMinute);
        Assert.Equal("1-0", proposal.ProposedAtScore);

        // The whole batch is staged against one live snapshot.
        Assert.Equal(1, gateway.CaptureSnapshotCalls);
        gateway.ResetCaptureCounts();

        var applied = await new ActionExecutionEngine(gateway).ConfirmAndApplyAsync(proposal, CancellationToken.None);
        Assert.Equal(VerificationStatus.Applied, applied.OverallStatus);
        Assert.Equal(3, gateway.ExecutedSteps.Count);
        // One capture for the validation, one before every following in-match step and the final readback.
        Assert.Equal(4, gateway.CaptureSnapshotCalls);
    }

    [Fact]
    public async Task ForcedExitReservesTheSlotForTheInjuredPlayerThroughoutConfirmation()
    {
        var game = DuringMatchSnapshot();
        var missing = new PlayerSnapshot { PlayerId = 109, Name = "Steve Choquet" };
        var injury = Assert.IsType<LiveMatchInjuredPlayerSnapshot>(MatchInjuryRules.MissingTacticsStarter(
            "S. Choquet", true, [missing, .. game.Match.KickoffLineup], [new TacticSlotSnapshot { SlotIndex = 6, PlayerId = 109 }],
            game.Match.KickoffLineup, [], new Dictionary<int, string> { [109] = "Major" }));
        var before = game with { Match = game.Match with { IsPaused = true, IsPlaying = false } };
        var gateway = new BatchGateway { Snapshot = before };
        const string tool = "propose_match_substitution";
        JsonElement Args(int id) => JsonSerializer.SerializeToElement(new { slot_index = 6, off_player_id = id, on_player_id = 206, rationale = "Injury" });
        var stale = (await GameToolCatalog.ExecuteAsync(gateway, tool, Args(106), default)).Proposal!;
        gateway.Snapshot = before with { Match = before.Match with { InjuredPlayers = [injury] } };
        var engine = new ActionExecutionEngine(gateway);
        Assert.Equal(VerificationStatus.Rejected, (await engine.ConfirmAndApplyAsync(stale)).OverallStatus);
        await Assert.ThrowsAsync<InvalidOperationException>(() => GameToolCatalog.ExecuteAsync(gateway, tool, Args(106), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Forced exit", "Injury", (tool, Args(106).GetRawText())), default));
        Assert.Empty(gateway.ExecutedSteps);
        var proposal = (await GameToolCatalog.ExecuteAsync(gateway, tool, Args(109), default)).Proposal!;
        Assert.Equal("109", Assert.Single(proposal.Steps).Parameters["offPlayerId"]);
        Assert.Equal(VerificationStatus.Applied, (await engine.ConfirmAndApplyAsync(proposal)).OverallStatus);
        Assert.Equal(206, Assert.Single(gateway.ExecutedSteps).TargetPlayerId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreviouslyStagedOrPlayedSubstituteCannotBeSubmittedEvenWithStaleBench(bool played)
    {
        const string tool = "propose_match_substitution";
        var args = JsonSerializer.SerializeToElement(new { slot_index = 6, off_player_id = 106, on_player_id = 206, rationale = "Tired" });
        var live = DuringMatchSnapshot();
        var gateway = new BatchGateway { Snapshot = live };
        var staged = await GameToolCatalog.ExecuteAsync(gateway, tool, args, default);
        gateway.Snapshot = live with
        {
            Match = live.Match with
            {
                UsedSubstituteIds = played ? [206] : [],
                PendingSubstitutions = played ? [] : [new LiveMatchPendingSubstitutionSnapshot { SlotIndex = 7, IncomingPlayerId = 206 }]
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => GameToolCatalog.ExecuteAsync(gateway, tool, args, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Sub", "Late change", (tool, args.GetRawText())), default));
        var result = await new ActionExecutionEngine(gateway).ConfirmAndApplyAsync(Assert.IsType<ActionProposal>(staged.Proposal));
        Assert.Equal(VerificationStatus.Rejected, result.OverallStatus);
        Assert.Empty(result.StepOutcomes);
        Assert.Empty(gateway.ExecutedSteps);
    }

    [Fact]
    public async Task LiveMatchBatchRejectsTwoSubstitutionsForTheSameSlotOrTheSameSubstitute()
    {
        var gateway = new BatchGateway { Snapshot = DuringMatchSnapshot() };
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Two subs", "Same slot",
                ("propose_match_substitution", """{"slot_index":6,"off_player_id":106,"on_player_id":206,"rationale":"First"}"""),
                ("propose_match_substitution", """{"slot_index":6,"off_player_id":106,"on_player_id":207,"rationale":"Second"}""")),
            CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Two subs", "Same substitute",
                ("propose_match_substitution", """{"slot_index":6,"off_player_id":106,"on_player_id":206,"rationale":"First"}"""),
                ("propose_match_substitution", """{"slot_index":7,"off_player_id":107,"on_player_id":206,"rationale":"Second"}""")),
            CancellationToken.None));
    }

    [Fact]
    public async Task LiveMatchBatchRejectsMoreSubstitutionsThanRemaining()
    {
        var gateway = new BatchGateway { Snapshot = DuringMatchSnapshot(subsRemaining: 1) };
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(gateway, "propose_batch",
            BatchJson("Two subs", "Only one left",
                ("propose_match_substitution", """{"slot_index":6,"off_player_id":106,"on_player_id":206,"rationale":"First"}"""),
                ("propose_match_substitution", """{"slot_index":7,"off_player_id":107,"on_player_id":207,"rationale":"Second"}""")),
            CancellationToken.None));
    }

    // ---------- execution efficiency ----------

    [Fact]
    public async Task OutsideMatchBatchSkipsTheInterStepSnapshotCapture()
    {
        var gateway = new BatchGateway();
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch", BatchJson("Three changes", "All pre-match",
            ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchRole","target_player_id":106,"parameters":{"slotIndex":"6","role":"DAM","phase":"ip"}}"""),
            ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchRole","target_player_id":107,"parameters":{"slotIndex":"7","role":"WM","phase":"ip"}}"""),
            ("propose_tactic_change", """{"operation":"set_team_instruction","instruction_id":9,"option_id":1}""")),
            CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        Assert.Equal(3, proposal.Steps.Count);
        // The whole batch is staged against one live snapshot.
        Assert.Equal(1, gateway.CaptureSnapshotCalls);
        gateway.ResetCaptureCounts();

        var applied = await new ActionExecutionEngine(gateway).ConfirmAndApplyAsync(proposal, CancellationToken.None);
        Assert.Equal(VerificationStatus.Applied, applied.OverallStatus);
        Assert.Equal(3, gateway.ExecutedSteps.Count);
        // Only the validation capture and the final readback: no redundant capture between outside-match steps.
        Assert.Equal(2, gateway.CaptureSnapshotCalls);
    }

    [Fact]
    public async Task GamePipeUsesTheLightHeaderForOutsideMatchNonTrainingWrites()
    {
        var pipeName = $"fm27-v133-batch-{Guid.NewGuid():N}";
        var fake = new BatchGateway();
        using var server = new GamePipeServer(pipeName, fake);
        var gateway = new GamePipeGateway(pipeName);

        var style = await gateway.ExecuteStepAsync(new ActionStep
        {
            Kind = AssistantActionKind.SetTacticStyle,
            Title = "Positive",
            Parameters = new Dictionary<string, string> { ["style"] = "Positive" },
            RequiresOutsideMatch = true
        }, fake.Snapshot, CancellationToken.None);

        Assert.True(style.Submitted);
        Assert.Equal(VerificationStatus.Applied, style.ObservedStatus);
        Assert.Equal(1, fake.CaptureLightHeaderCalls);
        Assert.Equal(0, fake.CaptureSnapshotCalls);

        // A team training write resolves its slot from the weekly schedule, so it still needs the full snapshot.
        var training = await gateway.ExecuteStepAsync(new ActionStep
        {
            Kind = AssistantActionKind.ApplyTeamTrainingSession,
            Title = "Attacking",
            Parameters = new Dictionary<string, string> { ["date"] = "2026-02-07", ["slotIndex"] = "0", ["sessionName"] = "Attacking" },
            RequiresOutsideMatch = true
        }, fake.Snapshot, CancellationToken.None);

        Assert.True(training.Submitted);
        Assert.Equal(VerificationStatus.Applied, training.ObservedStatus);
        Assert.Equal(1, fake.CaptureLightHeaderCalls);
        Assert.Equal(1, fake.CaptureSnapshotCalls);
    }

    // ---------- partial stop ----------

    [Fact]
    public async Task BatchStopsAtTheFailingStepAndReportsTheCompletedSteps()
    {
        var gateway = new BatchGateway { FailAtStep = 2 };
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch", BatchJson("Three changes", "All pre-match",
            ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchRole","target_player_id":106,"parameters":{"slotIndex":"6","role":"DAM","phase":"ip"}}"""),
            ("propose_squad_or_training_action",
                """{"action_kind":"ApplyPreMatchRole","target_player_id":107,"parameters":{"slotIndex":"7","role":"WM","phase":"ip"}}"""),
            ("propose_tactic_change", """{"operation":"set_team_instruction","instruction_id":9,"option_id":1}""")),
            CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        var applied = await new ActionExecutionEngine(gateway).ConfirmAndApplyAsync(proposal, CancellationToken.None);

        Assert.Equal(VerificationStatus.PartialStopped, applied.OverallStatus);
        Assert.Equal(2, applied.StepOutcomes.Count);
        Assert.Equal(VerificationStatus.Applied, applied.StepOutcomes[0].Status);
        Assert.Equal(VerificationStatus.Failed, applied.StepOutcomes[1].Status);
        Assert.Contains("1/3", applied.Summary);
        // The third step never reaches the game.
        Assert.Equal(2, gateway.ExecutedSteps.Count);
    }

    // ---------- assisted flow ----------

    [Fact]
    public async Task AssistedBatchPreviewThenConfirmAppliesEveryStep()
    {
        var gateway = new BatchGateway();
        var preview = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch", BatchJson("Confirm me", "One confirmation",
            ("propose_tactic_change", """{"operation":"set_team_instruction","instruction_id":9,"option_id":1}"""),
            ("propose_set_piece_change", """{"kind":"corner","operation":"set_delivery","delivery":"in"}""")),
            CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(preview.Proposal);
        Assert.NotNull(preview.PreviewSnapshot);
        Assert.Equal(2, proposal.Steps.Count);
        Assert.Empty(gateway.ExecutedSteps);

        var applied = await new ActionExecutionEngine(gateway).ConfirmAndApplyAsync(proposal, CancellationToken.None);
        Assert.Equal(VerificationStatus.Applied, applied.OverallStatus);
        Assert.Equal(2, gateway.ExecutedSteps.Count);
        Assert.All(applied.StepOutcomes, outcome => Assert.Equal(VerificationStatus.Applied, outcome.Status));
    }

    // ---------- tool registration ----------

    [Fact]
    public void ProposeBatchIsExposedToClientsAndAcceptsARequestId()
    {
        Assert.Contains(AgentToolRegistry.Tools, tool => tool.Name == "propose_batch");
        Assert.Contains(GameToolCatalog.Definitions, tool => tool.Name == "propose_batch");
        // Every proposal tool accepts a request_id, so the batch inherits the receipt and replay protection.
        Assert.True(AgentToolRegistry.IsProposal("propose_batch"));
        Assert.True(GameToolCatalog.IsProposal("propose_batch"));
    }

    [Fact]
    public void ValidateToolArgumentsChecksTheTargetToolSchema()
    {
        GameToolCatalog.ValidateToolArguments("propose_tactic_change",
            Json("""{"operation":"set_mentality","mentality":"Attacking","title":"Push","rationale":"Test"}"""));

        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateToolArguments("propose_tactic_change",
            Json("""{"title":"Push","rationale":"Test"}""")));
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateToolArguments("propose_tactic_change",
            Json("""{"operation":"set_mentality","title":"Push","rationale":"Test","bogus":1}""")));
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateToolArguments("propose_tactic_change",
            Json("""{"operation":"set_mentality","title":"Push","rationale":"Test","slot_index":"two"}""")));
        // The batch schema bounds its item array.
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateToolArguments("propose_batch",
            Json("""{"title":"Push","rationale":"Test","items":[]}""")));
    }

    // ---------- helpers ----------

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static JsonElement BatchJson(string title, string rationale, params (string Tool, string Arguments)[] items)
    {
        var body = string.Join(",", items.Select(item =>
            $"{{\"tool\":{JsonSerializer.Serialize(item.Tool)},\"arguments\":{item.Arguments}}}"));
        return Json($"{{\"title\":{JsonSerializer.Serialize(title)},\"rationale\":{JsonSerializer.Serialize(rationale)},\"items\":[{body}]}}");
    }

    private static GameSnapshot PreMatchSnapshot() => new()
    {
        Save = new SaveIdentity { ClubId = "1", ClubName = "Fixture FC", SaveFileName = "fixture.fm", Language = "english" },
        CurrentDate = "2026-02-07",
        CanApplyWrites = true,
        Tactic = new TacticSnapshot
        {
            ActiveSlot = 1,
            TacticCount = 2,
            TacticName = "Control",
            TacticalStyle = "Positive",
            Mentality = "Balanced",
            InPossessionFormation = "4-3-3",
            OutOfPossessionFormation = "4-1-4-1",
            TacticSlots =
            [
                new TacticSlotInfo { Slot = 1, Name = "Control", Valid = true, Active = true },
                new TacticSlotInfo { Slot = 2, Name = "Counter", Valid = true, Active = false }
            ],
            Starters =
            [
                new TacticSlotSnapshot { SlotIndex = 6, PositionLabel = "MC", PlayerId = 106, PlayerName = "Anchor", InPossessionRole = "DAM" },
                new TacticSlotSnapshot { SlotIndex = 7, PositionLabel = "MC", PlayerId = 107, PlayerName = "Creator", InPossessionRole = "WM" }
            ],
            Bench = [new TacticSlotSnapshot { SlotIndex = 16, PositionLabel = "ST", PlayerId = 206, PlayerName = "Young Gun" }],
            InPossessionRoleOptions = [new RoleOptionSnapshot { Code = "DAM", Label = "DAM" }, new RoleOptionSnapshot { Code = "WM", Label = "WM" }]
        },
        Squad =
        [
            new PlayerSnapshot { PlayerId = 106, Name = "Anchor", Position = "MC" },
            new PlayerSnapshot { PlayerId = 107, Name = "Creator", Position = "MC" },
            new PlayerSnapshot { PlayerId = 206, Name = "Young Gun", Position = "ST" }
        ],
        Training = new TrainingSnapshot
        {
            WeekLabel = "MD -2",
            WeeklySchedule =
            [
                new TrainingSessionSlot { Date = "2026-02-07", DayOfWeek = "Saturday", SlotIndex = 0, SessionName = "Attacking" }
            ]
        }
    };

    private static GameSnapshot DuringMatchSnapshot(int subsRemaining = 2)
    {
        var snapshot = PreMatchSnapshot();
        return snapshot with
        {
            Match = new MatchSnapshot
            {
                IsDuringMatch = true,
                MatchId = "match-42",
                Period = "FirstHalf",
                Minute = 37,
                MatchTimeText = "37:00",
                HomeTeam = "Fixture FC",
                AwayTeam = "Galatasaray",
                HomeScore = 1,
                AwayScore = 0,
                IsPlaying = true,
                ActiveMatchScreen = "Match",
                SubsRemaining = subsRemaining,
                SubsUsed = 0,
                SubsAllowed = 5,
                CanMakeSubstitution = true,
                HasLiveLineupReadback = true,
                HasBindingLineupReadback = true,
                LineupSource = "binding",
                KickoffLineup =
                [
                    new PlayerSnapshot { PlayerId = 106, Name = "Anchor", Position = "MC", SelectionSlotIndex = 6, Condition = 88 },
                    new PlayerSnapshot { PlayerId = 107, Name = "Creator", Position = "MC", SelectionSlotIndex = 7, Condition = 90 }
                ],
                Bench =
                [
                    new PlayerSnapshot { PlayerId = 206, Name = "Young Gun", Position = "ST", SelectionSlotIndex = 16, Condition = 95 },
                    new PlayerSnapshot { PlayerId = 207, Name = "Second Sub", Position = "ST", SelectionSlotIndex = 17, Condition = 95 }
                ],
                AvailableTeamTweaks = [new MatchTweakOption { TweakId = "Tweak_1", DisplayName = "Push up" }],
                Mentality = "Cautious",
                AvailableMentalities = ["Very Defensive", "Defensive", "Cautious", "Balanced", "Positive", "Attacking", "Very Attacking"],
                MentalityDropdownEnabled = true,
                ActiveTacticSlot = 1,
                TacticSlots =
                [
                    new TacticSlotInfo { Slot = 1, Name = "Control", Valid = true, Active = true },
                    new TacticSlotInfo { Slot = 2, Name = "Counter", Valid = true, Active = false }
                ]
            }
        };
    }

    /// <summary>A fake FM27 gateway that counts the staging reads and the snapshot captures.</summary>
    private sealed class BatchGateway : IGameGateway
    {
        public GameSnapshot Snapshot { get; set; } = PreMatchSnapshot();
        public List<ActionStep> ExecutedSteps { get; } = new();
        public int CaptureSnapshotCalls { get; private set; }
        public int CaptureLightHeaderCalls { get; private set; }
        public int TacticDetailCalls { get; private set; }
        public int SetPiecesCalls { get; private set; }
        public int SetPieceTakersCalls { get; private set; }
        public int PenaltiesCalls { get; private set; }
        public int CaptainsCalls { get; private set; }
        public int TrainingWeekStylesCalls { get; private set; }
        public int CoachAssignmentsCalls { get; private set; }
        public int MentoringCalls { get; private set; }
        public int OppositionInstructionsCalls { get; private set; }
        /// <summary>1-based index of the executed step that fails; null applies every step.</summary>
        public int? FailAtStep { get; set; }
        public Dictionary<int, GameActionApplyResult> StepResults { get; } = new();

        /// <summary>Forgets the snapshot counts so a test can measure one phase on its own.</summary>
        public void ResetCaptureCounts()
        {
            CaptureSnapshotCalls = 0;
            CaptureLightHeaderCalls = 0;
        }

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
        {
            CaptureSnapshotCalls++;
            return Task.FromResult(Snapshot);
        }

        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default)
        {
            CaptureLightHeaderCalls++;
            return Task.FromResult(Snapshot);
        }

        public Task<GameSnapshot> CaptureLineupSnapshotAsync(int playerId, int slotIndex, CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<TacticDetailSnapshot?> QueryTacticDetailAsync(CancellationToken cancellationToken = default)
        {
            TacticDetailCalls++;
            return Task.FromResult<TacticDetailSnapshot?>(new TacticDetailSnapshot
            {
                TeamInstructions =
                [
                    new InstructionSettingSnapshot
                    {
                        Id = 9, Name = "Line of engagement", Phase = "oop", Value = "Standard", ValueId = 0,
                        Options =
                        [
                            new InstructionOptionSnapshot { Id = 1, Name = "Higher" },
                            new InstructionOptionSnapshot { Id = 2, Name = "Lower" }
                        ]
                    }
                ],
                Players =
                [
                    new PlayerInstructionsSnapshot
                    {
                        SlotIndex = 6, PlayerName = "Anchor", Position = "MC",
                        Instructions =
                        [
                            new InstructionSettingSnapshot
                            {
                                Id = 12, Name = "Take more risks", Phase = "ip", Value = "Occasionally", ValueId = 3,
                                Options = [new InstructionOptionSnapshot { Id = 3, Name = "Often" }]
                            }
                        ]
                    }
                ]
            });
        }

        public Task<SetPieceOverviewSnapshot?> QuerySetPiecesAsync(string? kind, CancellationToken cancellationToken = default)
        {
            SetPiecesCalls++;
            return Task.FromResult<SetPieceOverviewSnapshot?>(new SetPieceOverviewSnapshot
            {
                Routines =
                [
                    new SetPieceRoutineSnapshot
                    {
                        Kind = "corner", Delivery = "Outswinging", Aim = "Near post",
                        AimChoices = ["Near post", "Far post"],
                        Duties =
                        [
                            new SetPieceDutySnapshot { Place = "Near post", Group = "A", Task = "Attack the near post", Choices = ["Attack", "Hold"] }
                        ]
                    }
                ]
            });
        }

        public Task<SetPieceTakersSnapshot?> QuerySetPieceTakersAsync(string? kind, CancellationToken cancellationToken = default)
        {
            SetPieceTakersCalls++;
            return Task.FromResult<SetPieceTakersSnapshot?>(new SetPieceTakersSnapshot
            {
                ActiveKind = "corner", IsOpen = true,
                Sides =
                [
                    new SetPieceTakerSideSnapshot
                    {
                        Side = "right",
                        Takers = [new SetPieceTakerItemSnapshot { Order = 1, Name = "Zhang", PlayerId = 1 }]
                    }
                ]
            });
        }

        public Task<PenaltiesSnapshot?> QueryPenaltiesAsync(CancellationToken cancellationToken = default)
        {
            PenaltiesCalls++;
            return Task.FromResult<PenaltiesSnapshot?>(new PenaltiesSnapshot
            {
                IsOpen = true,
                Takers = [new PenaltyTakerSnapshot { Order = 1, Name = "Fabio", PlayerId = 2 }],
                Rules = [new PenaltyRuleSnapshot { Key = "allow_two_goals", Label = "Allow two goals", Enabled = false }]
            });
        }

        public Task<CaptainsSnapshot?> QueryCaptainsAsync(CancellationToken cancellationToken = default)
        {
            CaptainsCalls++;
            return Task.FromResult<CaptainsSnapshot?>(new CaptainsSnapshot
            {
                CaptainName = "Zhang", CaptainId = 1, ViceCaptainName = "Fabio", ViceCaptainId = 2, IsPageOpen = true
            });
        }

        public Task<TrainingWeekStylesSnapshot?> QueryTrainingWeekStylesAsync(CancellationToken cancellationToken = default)
        {
            TrainingWeekStylesCalls++;
            return Task.FromResult<TrainingWeekStylesSnapshot?>(new TrainingWeekStylesSnapshot
            {
                IsPageOpen = true,
                Weeks =
                [
                    new TrainingWeekStyleItemSnapshot { WeekStartDate = "2026-02-02", CurrentStyle = "Pre-Season Early", Editable = false },
                    new TrainingWeekStyleItemSnapshot { WeekStartDate = "2026-02-09", CurrentStyle = "Pre-Season Early", Editable = true }
                ]
            });
        }

        public Task<CoachAssignmentsSnapshot?> QueryCoachAssignmentsAsync(CancellationToken cancellationToken = default)
        {
            CoachAssignmentsCalls++;
            return Task.FromResult<CoachAssignmentsSnapshot?>(new CoachAssignmentsSnapshot
            {
                IsPageOpen = true, CanAutoAssign = true, CanClearAll = true,
                Coaches =
                [
                    new CoachAssignmentRowSnapshot
                    {
                        Name = "GK Coach", Role = "Goalkeeping Coach",
                        Areas =
                        [
                            new CoachAssignmentCellSnapshot { AreaKey = "att_tact", Assigned = false, Enabled = false, Stars = 0 },
                            new CoachAssignmentCellSnapshot { AreaKey = "gk", Assigned = true, Enabled = true, Stars = 3.5 },
                            new CoachAssignmentCellSnapshot { AreaKey = "fitness", Assigned = false, Enabled = true, Stars = 2.5 }
                        ]
                    }
                ]
            });
        }

        public Task<MentoringGroupsSnapshot?> QueryMentoringGroupsAsync(CancellationToken cancellationToken = default)
        {
            MentoringCalls++;
            return Task.FromResult<MentoringGroupsSnapshot?>(new MentoringGroupsSnapshot
            {
                IsPageOpen = true, CanAddGroup = true, CanAutoAssign = true,
                Groups = [new MentoringGroupSnapshot { Index = 0, Name = "Group 1", Members = [new() { PlayerId = 4 }] }]
            });
        }

        public Task<OppositionInstructionsSnapshot?> QueryOppositionInstructionsAsync(CancellationToken cancellationToken = default)
        {
            OppositionInstructionsCalls++;
            return Task.FromResult<OppositionInstructionsSnapshot?>(new OppositionInstructionsSnapshot
            {
                HasNextMatch = true, IsFriendly = false, IsPageOpen = true,
                Players =
                [
                    new OppositionPlayerInstructionsSnapshot
                    {
                        Name = "Opp Wing",
                        Marking = new OppositionInstructionFieldSnapshot { Value = "-", Choices = ["-", "Always"] },
                        Pressing = new OppositionInstructionFieldSnapshot { Value = "-", Choices = ["-", "Always"] },
                        Tackling = new OppositionInstructionFieldSnapshot { Value = "-", Choices = ["-", "Hard"] },
                        Foot = new OppositionInstructionFieldSnapshot { Value = "-", Choices = ["-", "Weaker Foot"] }
                    }
                ]
            });
        }

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default)
        {
            ExecutedSteps.Add(step);
            if (StepResults.TryGetValue(ExecutedSteps.Count, out var result)) return Task.FromResult(result);
            if (FailAtStep == ExecutedSteps.Count)
                return Task.FromResult(new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Failed,
                    Message = "fixture failure"
                });
            return Task.FromResult(new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Message = "applied"
            });
        }

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }
}
