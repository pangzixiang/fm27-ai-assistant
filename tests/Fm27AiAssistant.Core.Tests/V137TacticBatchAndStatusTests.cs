using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Bridge;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.37: the tactic batch no longer stops at step 1 with Unverified, and
/// get_proposal_status no longer pays for a full snapshot plus readbacks of steps that were never submitted.
/// </summary>
public sealed class V137TacticBatchAndStatusTests
{
    // ---------- NeedsFullSnapshotForReadback ----------

    [Theory]
    [InlineData(AssistantActionKind.ToggleTeamTacticalTweak, false)]
    [InlineData(AssistantActionKind.TogglePlayerTacticalTweak, false)]
    [InlineData(AssistantActionKind.MakeMatchSubstitution, false)]
    [InlineData(AssistantActionKind.ApplyPreMatchLineupSlot, false)]
    [InlineData(AssistantActionKind.ApplyPreMatchRole, false)]
    [InlineData(AssistantActionKind.ApplyTeamTrainingSession, false)]
    [InlineData(AssistantActionKind.ApplyTeamTrainingIntensity, false)]
    [InlineData(AssistantActionKind.ApplyIndividualTraining, false)]
    [InlineData(AssistantActionKind.ClearIndividualTraining, false)]
    public void SnapshotBackedReadbacksNeedTheFullSnapshot(AssistantActionKind kind, bool requiresDuringMatch) =>
        Assert.True(ActionExecutionEngine.NeedsFullSnapshotForReadback(new ActionStep
        {
            Kind = kind,
            RequiresDuringMatch = requiresDuringMatch
        }));

    [Theory]
    [InlineData(AssistantActionKind.ApplyPreMatchTeamInstruction)]
    [InlineData(AssistantActionKind.ApplyPlayerInstruction)]
    [InlineData(AssistantActionKind.SetTacticStyle)]
    [InlineData(AssistantActionKind.SetTacticMentality)]
    [InlineData(AssistantActionKind.SwitchTacticSlot)]
    [InlineData(AssistantActionKind.CopyTacticSlot)]
    [InlineData(AssistantActionKind.ClearTacticSlot)]
    [InlineData(AssistantActionKind.DeleteSavedTactic)]
    [InlineData(AssistantActionKind.ApplySetPieceRoutine)]
    [InlineData(AssistantActionKind.ManageSetPieceTakers)]
    [InlineData(AssistantActionKind.ManagePenalties)]
    [InlineData(AssistantActionKind.ManageCaptains)]
    [InlineData(AssistantActionKind.SetTrainingWeekStyle)]
    [InlineData(AssistantActionKind.ManageCoachAssignments)]
    [InlineData(AssistantActionKind.ManageMentoringGroups)]
    [InlineData(AssistantActionKind.ManagePlayerTrait)]
    [InlineData(AssistantActionKind.ManageOppositionInstructions)]
    [InlineData(AssistantActionKind.ManageShirtNumbers)]
    [InlineData(AssistantActionKind.RespondInboxMessage)]
    [InlineData(AssistantActionKind.RespondDialog)]
    public void SelfContainedReadbacksUseTheLightHeader(AssistantActionKind kind) =>
        Assert.False(ActionExecutionEngine.NeedsFullSnapshotForReadback(new ActionStep { Kind = kind }));

    [Fact]
    public void InMatchStepsAlwaysNeedTheFullSnapshot() =>
        Assert.True(ActionExecutionEngine.NeedsFullSnapshotForReadback(new ActionStep
        {
            Kind = AssistantActionKind.ApplyPreMatchTeamInstruction,
            RequiresDuringMatch = true
        }));

    // ---------- RecheckUnverifiedAsync ----------

    [Theory]
    [InlineData(AssistantActionKind.InitializeTacticAndLineup)]
    [InlineData(AssistantActionKind.InitializeSetPieces)]
    public async Task UnsupportedPollPreservesNativeEvidenceWithoutClaimingSuccess(AssistantActionKind kind)
    {
        var proposal = TacticBatch(1);
        proposal.Steps[0] = proposal.Steps[0] with { Kind = kind };
        var prior = new StepExecutionOutcome
        {
            StepId = proposal.Steps[0].StepId, SubmittedToGame = true, Status = VerificationStatus.Unverified,
            Message = "Verify the actual lineup", ReadbackBefore = "XI=11 Bench=12", ReadbackAfter = "XI=0 Bench=0"
        };
        var gateway = new CountingGateway { ReadbackStatus = VerificationStatus.Unverified, Unsupported = true };
        var result = await new ActionExecutionEngine(gateway).RecheckUnverifiedAsync(proposal, default, [prior]);
        Assert.Equal(VerificationStatus.Unverified, result.OverallStatus);
        Assert.Equal(prior with { ReadbackUnsupported = true, NextAction = kind == AssistantActionKind.InitializeSetPieces
            ? "get_set_pieces_and_roles" : "get_tactics" }, Assert.Single(result.StepOutcomes));
        var fresh = await new ActionExecutionEngine(new CountingGateway()).RecheckUnverifiedAsync(proposal, default, [prior]);
        Assert.Equal(VerificationStatus.Applied, fresh.OverallStatus);
        Assert.Equal(prior.ReadbackBefore, Assert.Single(fresh.StepOutcomes).ReadbackBefore);
    }

    [Fact]
    public async Task Editor_poll_retains_native_rounding_when_no_new_evidence_is_available()
    {
        var gateway = new CountingGateway { ReadbackStatus = VerificationStatus.Unverified };
        var proposal = TacticBatch(1);
        proposal.Steps[0] = proposal.Steps[0] with { Kind = AssistantActionKind.ApplyIgeQuickAction };
        var previous = new StepExecutionOutcome
        {
            StepId = proposal.Steps[0].StepId, Status = VerificationStatus.Unverified,
            SubmittedToGame = true, ReadbackAfter = "工资预算: 900000 -> 925000 (requested=920000, verified=False)"
        };
        var result = await new ActionExecutionEngine(gateway).RecheckUnverifiedAsync(proposal, default, [previous]);
        Assert.Equal(VerificationStatus.Unverified, result.OverallStatus);
        Assert.Equal(previous, Assert.Single(result.StepOutcomes));
    }

    [Fact]
    public async Task RecheckOnlyReadsBackTheSubmittedStepOfAStoppedTacticBatch()
    {
        var gateway = new CountingGateway();
        var proposal = TacticBatch(6);
        var previous = new List<StepExecutionOutcome>
        {
            new()
            {
                StepId = proposal.Steps[0].StepId,
                Title = proposal.Steps[0].Title,
                Status = VerificationStatus.Unverified,
                Message = "Written but unconfirmed.",
                SubmittedToGame = true
            }
        };

        var result = await new ActionExecutionEngine(gateway)
            .RecheckUnverifiedAsync(proposal, CancellationToken.None, previous);

        Assert.Equal(0, gateway.CaptureSnapshotCalls);
        Assert.Equal(1, gateway.CaptureLightHeaderCalls);
        // Only step 1 was submitted, so steps 2..6 must never be read back.
        Assert.Single(gateway.ReadbackSteps);
        Assert.Equal(proposal.Steps[0].StepId, gateway.ReadbackSteps[0].StepId);
        Assert.Equal(VerificationStatus.PartialStopped, result.OverallStatus);
        var outcome = Assert.Single(result.StepOutcomes);
        Assert.Equal(VerificationStatus.Applied, outcome.Status);
        Assert.Contains("1/6", result.Summary);
    }

    [Fact]
    public async Task RecheckConfirmsASingleTeamInstructionFromTheLightHeader()
    {
        var gateway = new CountingGateway();
        var proposal = TacticBatch(1);

        var result = await new ActionExecutionEngine(gateway)
            .RecheckUnverifiedAsync(proposal, CancellationToken.None);

        Assert.Equal(0, gateway.CaptureSnapshotCalls);
        Assert.Equal(1, gateway.CaptureLightHeaderCalls);
        Assert.Single(gateway.ReadbackSteps);
        Assert.Equal(VerificationStatus.Applied, result.OverallStatus);
        Assert.Single(result.StepOutcomes);
    }

    [Fact]
    public async Task RecheckWithoutPreviousOutcomesStillReadsBackEveryStep()
    {
        var gateway = new CountingGateway();
        var proposal = TacticBatch(3);

        var result = await new ActionExecutionEngine(gateway)
            .RecheckUnverifiedAsync(proposal, CancellationToken.None);

        Assert.Equal(3, gateway.ReadbackSteps.Count);
        Assert.Equal(VerificationStatus.Applied, result.OverallStatus);
    }

    // ---------- GamePipeServer readback ----------

    [Fact]
    public async Task GamePipeReadbackOfATeamInstructionUsesTheLightHeader()
    {
        var pipeName = $"fm27-v137-{Guid.NewGuid():N}";
        var fake = new CountingGateway();
        using var server = new GamePipeServer(pipeName, fake);
        var gateway = new GamePipeGateway(pipeName);

        var result = await gateway.ReadbackStepAsync(new ActionStep
        {
            Kind = AssistantActionKind.ApplyPreMatchTeamInstruction,
            Title = "Line of engagement",
            Parameters = new Dictionary<string, string> { ["instructionId"] = "9", ["optionId"] = "1" },
            RequiresOutsideMatch = true
        }, fake.Snapshot, CancellationToken.None);

        Assert.Equal(VerificationStatus.Applied, result.ObservedStatus);
        Assert.Equal(0, fake.CaptureSnapshotCalls);
        Assert.Equal(1, fake.CaptureLightHeaderCalls);
    }

    // ---------- helpers ----------

    private static ActionProposal TacticBatch(int steps) => new()
    {
        ProposalId = "v137batch",
        Category = "PreMatch",
        Title = "Press the opposition",
        Steps = Enumerable.Range(0, steps).Select(index => new ActionStep
        {
            StepId = $"step{index + 1}",
            Kind = index % 2 == 0
                ? AssistantActionKind.ApplyPreMatchTeamInstruction
                : AssistantActionKind.ApplyPlayerInstruction,
            Title = $"Instruction {index + 1}",
            RequiresOutsideMatch = true,
            Parameters = new Dictionary<string, string>
            {
                ["instructionId"] = (9 + index).ToString(),
                ["optionId"] = "1"
            }
        }).ToList()
    };

    private sealed class CountingGateway : IGameGateway
    {
        public bool Unsupported { get; init; }
        public VerificationStatus ReadbackStatus { get; init; } = VerificationStatus.Applied;
        public GameSnapshot Snapshot { get; } = new()
        {
            Save = new SaveIdentity { ClubId = "1", ClubName = "Fixture FC", SaveFileName = "fixture.fm" },
            CurrentDate = "2026-02-07",
            CanApplyWrites = true
        };

        public int CaptureSnapshotCalls { get; private set; }
        public int CaptureLightHeaderCalls { get; private set; }
        public List<ActionStep> ReadbackSteps { get; } = new();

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

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied });

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default)
        {
            ReadbackSteps.Add(step);
            return Task.FromResult(new GameActionApplyResult
            {
                ObservedStatus = ReadbackStatus, ReadbackUnsupported = Unsupported,
                Message = "Readback confirmed."
            });
        }
    }
}
