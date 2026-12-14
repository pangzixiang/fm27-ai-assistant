using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.34 (Hermes issue 5c99192f30): the pure individual-training rules that drive the
/// page-independent native PlayerTraining Interop writer, plus proposal / propose_batch staging for several players.
/// </summary>
public sealed class V134IndividualTrainingTests
{
    [Fact]
    public void OnlyACompletePlayerBoundMenuCanRejectAnUnavailableChoice()
    {
        (string, bool)[] choices = [("无", false), ("灵活和平衡", false), ("速度", true)];
        bool Missing(string wanted, int? bound = 7, int menus = 1, int count = 3) =>
            IndividualTrainingRules.IsUnavailableChoice(7, bound, menus, wanted, count, choices);
        Assert.True(Missing("灵活平衡"));
        Assert.True(IndividualTrainingRules.IsUnavailableChoice(7, 7, 1, "前锋", 2, [("边锋", false), ("前锋", true)]));
        Assert.True(Missing("速度"));
        Assert.False(Missing(" 灵活和平衡 "));
        Assert.False(Missing("弱势脚", null));
        Assert.False(Missing("弱势脚", 8));
        Assert.False(Missing("弱势脚", menus: 2));
        Assert.False(Missing("弱势脚", count: 25));
        Assert.False(IndividualTrainingRules.IsUnavailableChoice(7, 7, 1, "弱势脚", 0, []));
        Assert.False(IndividualTrainingRules.IsUnavailableChoice(7, 7, 1, "弱势脚", 1, [("无", false)]));
        Assert.False(IndividualTrainingRules.IsUnavailableChoice(7, 7, 1, "弱势脚", 2, [("速度", false), ("", false)]));
    }

    // ---------- IndividualTrainingRules ----------

    [Theory]
    [InlineData("focus", "focus")]
    [InlineData("Focus", "focus")]
    [InlineData("role", "role")]
    [InlineData("position", "role")]
    [InlineData(" POSITION ", "role")]
    [InlineData("oop", "oop")]
    [InlineData("intensity", "intensity")]
    [InlineData("unknown", "focus")]
    [InlineData(null, "focus")]
    public void NormalizePartMapsEveryCallerValue(string? part, string expected) =>
        Assert.Equal(expected, IndividualTrainingRules.NormalizePart(part));

    [Theory]
    [InlineData("无")]
    [InlineData("None")]
    [InlineData("-")]
    [InlineData("—")]
    public void ExactNoneLabelsAreRecognised(string label)
    {
        Assert.True(IndividualTrainingRules.IsExactNoneLabel(label));
        Assert.True(IndividualTrainingRules.IsNoneOrClearLabel(label));
        Assert.True(IndividualTrainingRules.IsNoneChoice(1, label));
    }

    [Fact]
    public void LowerCaseNoneIsClearedButNotAnExactNoneLabel()
    {
        // Exact matching is case-sensitive; the fallback none check is not.
        Assert.False(IndividualTrainingRules.IsExactNoneLabel("none"));
        Assert.True(IndividualTrainingRules.IsNoneOrClearLabel("none"));
        Assert.True(IndividualTrainingRules.IsNoneChoice(4, "none"));
    }

    [Fact]
    public void PartialNoneLabelsAreNotExactButStillCountAsCleared()
    {
        Assert.False(IndividualTrainingRules.IsExactNoneLabel("无 (None selected)"));
        Assert.True(IndividualTrainingRules.IsNoneOrClearLabel("无 (None selected)"));
        Assert.False(IndividualTrainingRules.IsExactNoneLabel("Finishing"));
        Assert.False(IndividualTrainingRules.IsNoneOrClearLabel("Finishing"));
        Assert.False(IndividualTrainingRules.IsNoneChoice(3, "Finishing"));
        // Code 0 always means "none", whatever the label says.
        Assert.True(IndividualTrainingRules.IsNoneChoice(0, "Finishing"));
        Assert.False(IndividualTrainingRules.IsExactNoneLabel(null));
        Assert.False(IndividualTrainingRules.IsExactNoneLabel("  "));
        Assert.True(IndividualTrainingRules.IsNoneOrClearLabel("  "));
    }

    [Fact]
    public void ExtractPartValueSplitsRoleAndOopAndReadsIntensity()
    {
        var plan = new IndividualTrainingRecord
        {
            PlayerId = 7,
            PositionRoleFocus = "Box-to-box / OOP: Anchor Man",
            AdditionalFocus = "Finishing",
            Intensity = "Normal",
            IntensityCode = 1,
            IsIntensityAutomatic = false
        };

        Assert.Equal("Box-to-box", IndividualTrainingRules.ExtractPartValue(plan, "role"));
        Assert.Equal("Box-to-box", IndividualTrainingRules.ExtractPartValue(plan, "position"));
        Assert.Equal("Anchor Man", IndividualTrainingRules.ExtractPartValue(plan, "oop"));
        Assert.Equal("Finishing", IndividualTrainingRules.ExtractPartValue(plan, "focus"));
        Assert.Equal("Normal", IndividualTrainingRules.ExtractPartValue(plan, "intensity"));
        Assert.Equal(string.Empty, IndividualTrainingRules.ExtractPartValue(null, "focus"));
    }

    [Fact]
    public void ExtractPartValueReturnsEmptyOopWhenThereIsNoOopSegment()
    {
        var plan = new IndividualTrainingRecord { PositionRoleFocus = "Box-to-box", AdditionalFocus = "None" };
        Assert.Equal("Box-to-box", IndividualTrainingRules.ExtractPartValue(plan, "role"));
        Assert.Equal(string.Empty, IndividualTrainingRules.ExtractPartValue(plan, "oop"));
    }

    [Fact]
    public void IsAlreadyClearedFollowsThePart()
    {
        var cleared = new IndividualTrainingRecord
        {
            PositionRoleFocus = "无 / OOP: None",
            AdditionalFocus = "None",
            IsIntensityAutomatic = true,
            Intensity = "Normal"
        };
        Assert.True(IndividualTrainingRules.IsAlreadyCleared(cleared, "focus"));
        Assert.True(IndividualTrainingRules.IsAlreadyCleared(cleared, "role"));
        Assert.True(IndividualTrainingRules.IsAlreadyCleared(cleared, "oop"));
        Assert.True(IndividualTrainingRules.IsAlreadyCleared(cleared, "intensity"));

        var active = new IndividualTrainingRecord
        {
            PositionRoleFocus = "Box-to-box / OOP: Anchor Man",
            AdditionalFocus = "Finishing",
            IsIntensityAutomatic = false,
            Intensity = "Normal"
        };
        Assert.False(IndividualTrainingRules.IsAlreadyCleared(active, "focus"));
        Assert.False(IndividualTrainingRules.IsAlreadyCleared(active, "role"));
        Assert.False(IndividualTrainingRules.IsAlreadyCleared(active, "oop"));
        Assert.False(IndividualTrainingRules.IsAlreadyCleared(active, "intensity"));
        Assert.False(IndividualTrainingRules.IsAlreadyCleared(null, "focus"));
    }

    [Fact]
    public void InteropListPathsAndEventNamesCoverAllFourParts()
    {
        Assert.Equal(new[] { "IndividualTrainingAdditionalFocusList", "AdditionalFocus.IndividualTrainingAdditionalFocusList" },
            IndividualTrainingRules.GetInteropListCandidatePaths("focus"));
        Assert.Equal(new[] { "IndividualTrainingPositionList", "TrainingPosition.IndividualTrainingPositionList" },
            IndividualTrainingRules.GetInteropListCandidatePaths("position"));
        Assert.Equal(new[] { "IndividualOOPTrainingRoleList", "OOPTraining.IndividualOOPTrainingRoleList" },
            IndividualTrainingRules.GetInteropListCandidatePaths("oop"));
        Assert.Equal(new[] { "IndividualTrainingIntensityList", "TrainingIntensityOrRest.IndividualTrainingIntensityList" },
            IndividualTrainingRules.GetInteropListCandidatePaths("intensity"));

        Assert.Equal("EventFmxPlayerTrainingFocusChanged", IndividualTrainingRules.GetInteropEventName("focus"));
        Assert.Equal("EventFmxPlayerTrainingPositionChanged", IndividualTrainingRules.GetInteropEventName("role"));
        Assert.Equal("EventFmxPlayerTrainingPositionChanged", IndividualTrainingRules.GetInteropEventName("position"));
        Assert.Equal("EventFmxPlayerOOPTrainingRoleChanged", IndividualTrainingRules.GetInteropEventName("oop"));
        Assert.Equal("EventFmxPlayerTrainingIntensityLevelChanged", IndividualTrainingRules.GetInteropEventName("intensity"));
    }

    [Theory]
    [InlineData("focus", "AdditionalFocus")]
    [InlineData("Focus", "AdditionalFocus")]
    [InlineData("role", "TrainingPosition")]
    [InlineData("position", "TrainingPosition")]
    [InlineData(" POSITION ", "TrainingPosition")]
    [InlineData("oop", "OOPTraining")]
    [InlineData("unknown", "AdditionalFocus")]
    [InlineData(null, "AdditionalFocus")]
    public void InteropTargetSubpathUsesThePartsOwnReference(string? part, string expected) =>
        Assert.Equal(expected, IndividualTrainingRules.GetInteropTargetSubpath(part!));

    [Theory]
    [InlineData("intensity")]
    [InlineData("Intensity")]
    public void InteropTargetSubpathIsNullForPartsCommittedOnPlayerTraining(string? part) =>
        Assert.Null(IndividualTrainingRules.GetInteropTargetSubpath(part!));

    [Fact]
    public void MatchesChoiceLabelIsExactTrimmedAndCaseInsensitive()
    {
        Assert.True(IndividualTrainingRules.MatchesChoiceLabel("  Finishing ", "finishing"));
        Assert.True(IndividualTrainingRules.MatchesChoiceLabel("Finishing", " Finishing"));
        Assert.False(IndividualTrainingRules.MatchesChoiceLabel("Finishing (advanced)", "Finishing"));
        Assert.False(IndividualTrainingRules.MatchesChoiceLabel(null, "Finishing"));
        Assert.False(IndividualTrainingRules.MatchesChoiceLabel("Finishing", "   "));
    }

    // ---------- proposal staging ----------

    [Fact]
    public async Task ClearIndividualTrainingStagesForAnySquadPlayer()
    {
        var gateway = new TrainingGateway();
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_squad_or_training_action", Json("""
            {"action_kind":"ClearIndividualTraining","title":"Clear B","rationale":"Reset","target_player_id":2,
             "parameters":{"part":"oop"}}
            """), CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        var step = Assert.Single(proposal.Steps);
        Assert.Equal(AssistantActionKind.ClearIndividualTraining, step.Kind);
        Assert.Equal(2, step.TargetPlayerId);
        Assert.Equal("oop", step.Parameters["part"]);
    }

    [Fact]
    public async Task ApplyIndividualTrainingStagesFocusAndIntensity()
    {
        var gateway = new TrainingGateway();
        var focus = await GameToolCatalog.ExecuteAsync(gateway, "propose_squad_or_training_action", Json("""
            {"action_kind":"ApplyIndividualTraining","title":"Focus A","rationale":"Sharpen","target_player_id":1,
             "parameters":{"part":"focus","additionalFocus":"Finishing"}}
            """), CancellationToken.None);
        var focusProposal = Assert.IsType<ActionProposal>(focus.Proposal);
        Assert.Equal(AssistantActionKind.ApplyIndividualTraining, Assert.Single(focusProposal.Steps).Kind);

        var intensity = await GameToolCatalog.ExecuteAsync(gateway, "propose_squad_or_training_action", Json("""
            {"action_kind":"ApplyIndividualTraining","title":"Intensity A","rationale":"Rest","target_player_id":1,
             "parameters":{"part":"intensity","value":"-1"}}
            """), CancellationToken.None);
        Assert.IsType<ActionProposal>(intensity.Proposal);
    }

    [Fact]
    public async Task ProposeBatchStagesClearsForSeveralPlayersInOneProposal()
    {
        var gateway = new TrainingGateway();
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_batch", Json("""
            {"title":"Clear individual training","rationale":"One decision","items":[
              {"tool":"propose_squad_or_training_action","arguments":{"action_kind":"ClearIndividualTraining","target_player_id":1,"parameters":{"part":"focus"}}},
              {"tool":"propose_squad_or_training_action","arguments":{"action_kind":"ClearIndividualTraining","target_player_id":2,"parameters":{"part":"role"}}}]}
            """), CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        Assert.Equal(2, proposal.Steps.Count);
        Assert.All(proposal.Steps, step => Assert.Equal(AssistantActionKind.ClearIndividualTraining, step.Kind));
        Assert.Equal(new int?[] { 1, 2 }, proposal.Steps.Select(s => s.TargetPlayerId).ToArray());
    }

    // ---------- target_player_ids batch shortcut ----------

    [Fact]
    public async Task ClearIndividualTrainingTargetPlayerIdsExpandsPerPlayer()
    {
        var gateway = new TrainingGateway();
        var result = await GameToolCatalog.ExecuteAsync(gateway, "propose_squad_or_training_action", Json("""
            {"action_kind":"ClearIndividualTraining","title":"Clear focus","rationale":"Reset",
             "target_player_ids":[1,2],"parameters":{"part":"focus"}}
            """), CancellationToken.None);

        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        Assert.Equal(2, proposal.Steps.Count);
        Assert.All(proposal.Steps, step => Assert.Equal(AssistantActionKind.ClearIndividualTraining, step.Kind));
        Assert.Equal(new int?[] { 1, 2 }, proposal.Steps.Select(step => step.TargetPlayerId).ToArray());
        // Each step reads its own player's live plan.
        Assert.Equal("Finishing", proposal.Steps[0].Diff.Before);
        Assert.Equal("Passing", proposal.Steps[1].Diff.Before);
        Assert.Equal("Clear focus", proposal.Title);
        Assert.Equal("Reset", proposal.Rationale);
    }

    [Fact]
    public async Task ApplyIndividualTrainingTargetPlayerIdsExpandsFocusAndIntensity()
    {
        var gateway = new TrainingGateway();
        var focus = await GameToolCatalog.ExecuteAsync(gateway, "propose_squad_or_training_action", Json("""
            {"action_kind":"ApplyIndividualTraining","title":"Focus","rationale":"Sharpen",
             "target_player_ids":[1,2],"parameters":{"part":"focus","additionalFocus":"Finishing"}}
            """), CancellationToken.None);
        var focusProposal = Assert.IsType<ActionProposal>(focus.Proposal);
        Assert.Equal(2, focusProposal.Steps.Count);
        Assert.All(focusProposal.Steps, step => Assert.Equal(AssistantActionKind.ApplyIndividualTraining, step.Kind));
        Assert.Equal(new int?[] { 1, 2 }, focusProposal.Steps.Select(step => step.TargetPlayerId).ToArray());
        Assert.Equal("Finishing", focusProposal.Steps[0].Diff.Before);
        Assert.Equal("Passing", focusProposal.Steps[1].Diff.Before);

        var intensity = await GameToolCatalog.ExecuteAsync(gateway, "propose_squad_or_training_action", Json("""
            {"action_kind":"ApplyIndividualTraining","title":"Intensity","rationale":"Rest",
             "target_player_ids":[1,2],"parameters":{"intensityLevel":2}}
            """), CancellationToken.None);
        var intensityProposal = Assert.IsType<ActionProposal>(intensity.Proposal);
        Assert.Equal(2, intensityProposal.Steps.Count);
        Assert.All(intensityProposal.Steps, step => Assert.Equal("intensity", step.Parameters["part"]));
        Assert.Equal(new int?[] { 1, 2 }, intensityProposal.Steps.Select(step => step.TargetPlayerId).ToArray());
        Assert.Equal("Normal", intensityProposal.Steps[0].Diff.Before);
        Assert.Equal("Half", intensityProposal.Steps[1].Diff.Before);
    }

    [Fact]
    public async Task TargetPlayerIdsIsRejectedWithASingleTargetPlayerId() =>
        await Assert.ThrowsAnyAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(new TrainingGateway(),
            "propose_squad_or_training_action", Json("""
            {"action_kind":"ClearIndividualTraining","title":"Clear","rationale":"Reset",
             "target_player_id":1,"target_player_ids":[1,2],"parameters":{"part":"focus"}}
            """), CancellationToken.None));

    [Fact]
    public async Task TargetPlayerIdsRejectsDuplicatePlayers() =>
        await Assert.ThrowsAnyAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(new TrainingGateway(),
            "propose_squad_or_training_action", Json("""
            {"action_kind":"ClearIndividualTraining","title":"Clear","rationale":"Reset",
             "target_player_ids":[1,1],"parameters":{"part":"focus"}}
            """), CancellationToken.None));

    [Fact]
    public async Task TargetPlayerIdsIsRejectedForNonIndividualTrainingActions() =>
        await Assert.ThrowsAnyAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(new TrainingGateway(),
            "propose_squad_or_training_action", Json("""
            {"action_kind":"ApplyPreMatchLineupSlot","title":"Lineup","rationale":"Swap",
             "target_player_ids":[1,2],"parameters":{"slotIndex":0}}
            """), CancellationToken.None));

    [Fact]
    public async Task TargetPlayerIdsRejectsMoreThanThirtyPlayers()
    {
        var ids = string.Join(",", Enumerable.Range(1, 31));
        var json = "{\"action_kind\":\"ClearIndividualTraining\",\"title\":\"Clear\",\"rationale\":\"Reset\"," +
            $"\"target_player_ids\":[{ids}],\"parameters\":{{\"part\":\"focus\"}}}}";
        await Assert.ThrowsAnyAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(new TrainingGateway(),
            "propose_squad_or_training_action", Json(json), CancellationToken.None));
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    private sealed class TrainingGateway : IGameGateway
    {
        public GameSnapshot Snapshot { get; } = new()
        {
            // Proposal tools are refused without a loaded save.
            Save = new SaveIdentity { ClubName = "Test FC", SaveFileName = "test.fmf", Language = "en" },
            Squad =
            [
                new PlayerSnapshot { PlayerId = 1, Name = "Player A" },
                new PlayerSnapshot { PlayerId = 2, Name = "Player B" }
            ],
            Training = new TrainingSnapshot
            {
                IndividualPlans =
                [
                    new IndividualTrainingRecord
                    {
                        PlayerId = 1, PlayerName = "Player A",
                        PositionRoleFocus = "Box-to-box / OOP: Anchor Man",
                        AdditionalFocus = "Finishing", Intensity = "Normal",
                        IntensityCode = 1, IsIntensityAutomatic = false, CanEditIntensity = true
                    },
                    new IndividualTrainingRecord
                    {
                        PlayerId = 2, PlayerName = "Player B",
                        PositionRoleFocus = "Advanced Playmaker / OOP: Ball-Winning Midfielder",
                        AdditionalFocus = "Passing", Intensity = "Half",
                        IntensityCode = 0, IsIntensityAutomatic = false, CanEditIntensity = true
                    }
                ]
            }
        };

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(Snapshot);
        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) => Task.FromResult(Snapshot);

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied });

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }
}
