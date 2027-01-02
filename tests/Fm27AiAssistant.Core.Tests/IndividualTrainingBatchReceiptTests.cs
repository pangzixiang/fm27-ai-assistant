using System.Text.Json;
using System.Text.Json.Nodes;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class IndividualTrainingBatchReceiptTests
{
    private static IndividualTrainingRecord Plan(int id) => new()
    {
        PlayerId = id, PlayerName = $"Player {id}", AdditionalFocus = "控球",
        InPossessionRole = "中前卫", OutOfPossessionRole = "防守型中场",
        Intensity = "普通强度", IntensityCode = 1, IsIntensityAutomatic = false, CanEditIntensity = true
    };

    private sealed class Gateway : IGameGateway
    {
        private readonly GameSnapshot _snapshot = new()
        {
            Save = new() { ClubId = "7", SaveFileName = "training.fm" }, CanApplyWrites = true,
            Squad = Enumerable.Range(1, 3).Select(id => new PlayerSnapshot { PlayerId = id, Name = $"Player {id}" }).ToList(),
            Training = new() { IndividualPlans = [Plan(1), Plan(2), Plan(3)] }
        };
        public List<ActionStep> Calls { get; } = [];
        public Dictionary<int, GameActionApplyResult> Results { get; } = [];
        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_snapshot);

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken token = default)
        {
            Calls.Add(step);
            return Task.FromResult(Results.TryGetValue(Calls.Count, out var result) ? result : new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.Applied
            });
        }

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken token = default) =>
            throw new InvalidOperationException("An existing, confirmed setting must not be polled again.");
    }

    private static async Task<ActionProposal> Stage(Gateway game, string change)
    {
        var args = JsonNode.Parse(change)!.AsObject();
        args["target_player_ids"] = new JsonArray(1, 2, 3);
        args["title"] = "Training";
        args["rationale"] = "One plan per player";
        var staged = await GameToolCatalog.ExecuteAsync(game, "propose_training_change", JsonSerializer.SerializeToElement(args), default);
        return Assert.IsType<ActionProposal>(staged.Proposal);
    }

    private static GameActionApplyResult Existing(ActionStep step, IndividualTrainingRecord plan) =>
        IndividualTrainingRules.Verify(step, plan, IndividualTrainingRules.ExtractPartValue(plan,
            step.Parameters.GetValueOrDefault("part", "focus")), submitted: false);

    [Theory]
    [InlineData("""{"operation":"individual_set","additional_focus":"控球"}""", "focus")]
    [InlineData("""{"operation":"individual_set","position_role_focus":"中前卫","phase":"ip"}""", "role")]
    [InlineData("""{"operation":"individual_set","position_role_focus":"防守型中场","phase":"oop"}""", "oop")]
    [InlineData("""{"operation":"individual_set","intensity_level":1}""", "intensity")]
    [InlineData("""{"operation":"individual_set","intensity_level":-1}""", "intensity")]
    [InlineData("""{"operation":"individual_clear","part":"focus"}""", "focus")]
    [InlineData("""{"operation":"individual_clear","part":"role"}""", "role")]
    [InlineData("""{"operation":"individual_clear","part":"oop"}""", "oop")]
    [InlineData("""{"operation":"individual_clear","part":"intensity"}""", "intensity")]
    public async Task MatchingMiddlePlayerContinuesOnceWithoutSubmittingAgain(string change, string part)
    {
        var game = new Gateway();
        var proposal = await Stage(game, change);
        var middle = proposal.Steps[1];
        var plan = Plan(2);
        if (middle.Kind == AssistantActionKind.ClearIndividualTraining)
            plan = plan with { AdditionalFocus = "None", InPossessionRole = "无", OutOfPossessionRole = "无 (None selected)" };
        if (IndividualTrainingRules.RequestedValue(middle) == "-1")
            plan = plan with { IsIntensityAutomatic = true };
        game.Results[2] = Existing(middle, plan);
        var engine = new ActionExecutionEngine(game);
        var applied = await engine.ConfirmAndApplyAsync(proposal, includeReadbackSnapshot: false);
        Assert.Equal(VerificationStatus.Applied, applied.OverallStatus);
        Assert.Equal(new[] { true, false, true }, applied.StepOutcomes.Select(x => x.SubmittedToGame));
        var existing = applied.StepOutcomes[1];
        Assert.True(existing.AlreadyConfigured);
        Assert.Equal(existing.ReadbackBefore, existing.ReadbackAfter);
        var evidence = existing.Evidence!.Value;
        Assert.Equal(part, evidence.GetProperty("part").GetString());
        Assert.Equal(2, evidence.GetProperty("observedPlayerId").GetInt32());
        if (part == "intensity")
        {
            Assert.Equal(1, evidence.GetProperty("intensityCode").GetInt32());
            Assert.Equal(plan.IsIntensityAutomatic, evidence.GetProperty("isIntensityAutomatic").GetBoolean());
        }
        var recheck = await engine.RecheckUnverifiedAsync(proposal, default, applied.StepOutcomes);
        Assert.Equal(applied.StepOutcomes, recheck.StepOutcomes);
        Assert.Equal(proposal.Steps, game.Calls);
    }

    [Fact]
    public async Task DifferentPlayersMaySetAndClearDifferentPartsButLaterFailureStillStops()
    {
        var game = new Gateway();
        var proposal = await Stage(game, """{"operation":"individual_set","additional_focus":"控球"}""");
        var clear = proposal.Steps[1] with { Kind = AssistantActionKind.ClearIndividualTraining, Parameters = new() { ["part"] = "oop" } };
        proposal.Steps[1] = clear;
        game.Results[1] = Existing(proposal.Steps[0], Plan(1));
        game.Results[2] = Existing(clear, Plan(2) with { OutOfPossessionRole = "无" });
        var engine = new ActionExecutionEngine(game);
        var applied = await engine.ConfirmAndApplyAsync(proposal);
        Assert.Equal(VerificationStatus.Applied, applied.OverallStatus);
        Assert.Equal(new[] { false, false, true }, applied.StepOutcomes.Select(s => s.SubmittedToGame));
        game.Calls.Clear();
        game.Results[2] = IndividualTrainingRules.Unsubmitted(clear, "控球", 3, false, "");
        var rejected = await engine.ConfirmAndApplyAsync(proposal);
        Assert.Equal(VerificationStatus.PartialStopped, rejected.OverallStatus);
        Assert.Equal(VerificationStatus.Rejected, rejected.StepOutcomes[^1].Status);
        Assert.Equal(proposal.Steps.Take(2), game.Calls);
    }

    private static GameActionApplyResult ChangeEvidence(GameActionApplyResult result, string key, JsonNode? value)
    {
        var node = JsonNode.Parse(result.Evidence!.Value.GetRawText())!.AsObject();
        node[key] = value;
        return result with { Evidence = JsonSerializer.SerializeToElement(node) };
    }

    private static async Task AssertStopped(Gateway game, ActionProposal proposal, GameActionApplyResult first)
    {
        game.Calls.Clear();
        game.Results[1] = first;
        var engine = new ActionExecutionEngine(game);
        var result = await engine.ConfirmAndApplyAsync(proposal);
        Assert.Equal(VerificationStatus.PartialStopped, result.OverallStatus);
        var recheck = await engine.RecheckUnverifiedAsync(proposal, default, result.StepOutcomes, result.OverallStatus);
        Assert.Equal(VerificationStatus.PartialStopped, recheck.OverallStatus);
        Assert.Single(recheck.StepOutcomes);
        Assert.Equal(proposal.Steps[0], Assert.Single(game.Calls));
    }

    [Fact]
    public async Task AppliedWithoutCompleteMatchingPlayerAndPartEvidenceStops()
    {
        var game = new Gateway();
        var proposal = await Stage(game, """{"operation":"individual_set","additional_focus":"控球"}""");
        var current = Existing(proposal.Steps[0], Plan(1));
        foreach (var invalid in new[]
        {
            current with { Evidence = null },
            current with { AlreadyConfigured = null },
            current with { ReadbackUnsupported = true },
            current with { FlowStateNeedsRefresh = true },
            current with { Verification = "notApplied" },
            current with { ReadbackBefore = "传球" },
            current with { ReadbackAfter = null },
            ChangeEvidence(current, "requestedPlayerId", 2),
            ChangeEvidence(current, "observedPlayerId", "1"),
            ChangeEvidence(current, "boundPlayerId", 3),
            ChangeEvidence(current, "part", "role"),
            ChangeEvidence(current, "operation", "individual_clear"),
            ChangeEvidence(current, "requestedValue", "传球"),
            ChangeEvidence(current, "actualValue", "传球") with { ReadbackBefore = "传球", ReadbackAfter = "传球" }
        })
            await AssertStopped(game, proposal, invalid);
    }

    [Theory]
    [InlineData(0, "一半强度")]
    [InlineData(2, "Double intensity")]
    public async Task ManualLevelsRequireNumericProofEvenWithAnExactLabel(int level, string label)
    {
        var game = new Gateway();
        var proposal = await Stage(game, JsonSerializer.Serialize(new { operation = "individual_set", intensity_level = level }));
        var first = Existing(proposal.Steps[0], Plan(1) with { Intensity = label, IntensityCode = level });
        game.Results[1] = first;
        var result = await new ActionExecutionEngine(game).ConfirmAndApplyAsync(proposal);
        Assert.Equal(VerificationStatus.Applied, result.OverallStatus);
        Assert.Equal(proposal.Steps, game.Calls);

        var legacy = JsonNode.Parse(first.Evidence!.Value.GetRawText())!.AsObject();
        legacy.Remove("isIntensityAutomatic");
        legacy.Remove("intensityCode");
        await AssertStopped(game, proposal, first with { Evidence = JsonSerializer.SerializeToElement(legacy) });
    }

    [Fact]
    public async Task MissingIntensityCodeOrContradictoryAutomaticFlagCannotProveASetting()
    {
        var game = new Gateway();
        var proposal = await Stage(game, """{"operation":"individual_set","intensity_level":1}""");
        var current = Existing(proposal.Steps[0], Plan(1));
        foreach (var invalid in new[]
        {
            ChangeEvidence(current, "isIntensityAutomatic", null),
            ChangeEvidence(current, "isIntensityAutomatic", true),
            ChangeEvidence(current, "intensityCode", null),
            ChangeEvidence(current, "intensityCode", "1"),
            ChangeEvidence(current, "intensityCode", 2)
        })
            await AssertStopped(game, proposal, invalid);

        proposal = await Stage(game, """{"operation":"individual_clear","part":"intensity"}""");
        var auto = Existing(proposal.Steps[0], Plan(1) with { IsIntensityAutomatic = true });
        await AssertStopped(game, proposal, ChangeEvidence(auto, "isIntensityAutomatic", false));
        await AssertStopped(game, proposal, ChangeEvidence(auto, "intensityCode", "1"));
        game.Calls.Clear();
        game.Results[1] = Existing(proposal.Steps[0], Plan(1) with { IsIntensityAutomatic = true, IntensityCode = null });
        var cleared = await new ActionExecutionEngine(game).ConfirmAndApplyAsync(proposal);
        Assert.Equal(VerificationStatus.Applied, cleared.OverallStatus);
    }

    [Fact]
    public async Task AnotherToolRepeatedPlayerOrUnrecognizedTargetIsNotIndependent()
    {
        var game = new Gateway();
        var proposal = await Stage(game, """{"operation":"individual_clear","part":"focus"}""");
        var present = Existing(proposal.Steps[0], Plan(1) with { AdditionalFocus = "无" });
        var last = proposal.Steps[^1];
        foreach (var conflict in new[]
        {
            last with { Kind = AssistantActionKind.ApplyTeamTrainingIntensity },
            last with { Kind = AssistantActionKind.ManageShirtNumbers },
            last with { TargetPlayerId = 1, Parameters = new() { ["part"] = "oop" } },
            last with { TargetPlayerId = 0 },
            last with { Parameters = new() { ["part"] = "unknown" } },
            last with { Parameters = new() { ["part"] = "focus", ["additionalFocus"] = "传球" } },
            last with { Kind = AssistantActionKind.ApplyIndividualTraining,
                Parameters = new() { ["part"] = "role", ["phase"] = "oop", ["value"] = "中锋" } },
            last with { Kind = AssistantActionKind.ApplyIndividualTraining,
                Parameters = new() { ["part"] = "intensity", ["intensityLevel"] = "2", ["value"] = "1" } },
            last with { Parameters = new() { ["bindingPath"] = "unrelated" } }
        })
        {
            proposal.Steps[^1] = conflict;
            await AssertStopped(game, proposal, present);
        }
    }
}
