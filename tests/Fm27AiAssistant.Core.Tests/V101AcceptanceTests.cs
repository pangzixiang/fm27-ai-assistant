using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V101AcceptanceTests
{
    [Fact]
    public async Task SetPieceTakersReadAndProposalValidateExpectedCurrentOnRemove()
    {
        var gateway = new FakeV101Gateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var read = await executor.ExecuteAsync(new LlmToolCall("1", "get_set_piece_takers", """{"kind":"corner"}"""), CancellationToken.None);
        using (var json = JsonDocument.Parse(read.Json))
            Assert.Equal("Zhang", json.RootElement.GetProperty("data").GetProperty("sides")[0].GetProperty("takers")[0].GetProperty("name").GetString());

        var move = await executor.ExecuteAsync(new LlmToolCall("2", "propose_set_piece_takers_change", """
            {"kind":"corner","side":"right","operation":"move","player":"Zhang","to_order":2,"title":"Reorder","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Equal(AssistantActionKind.ManageSetPieceTakers, Assert.Single(Assert.IsType<ActionProposal>(move.Proposal).Steps).Kind);

        var source = await executor.ExecuteAsync(new LlmToolCall("source", "propose_set_piece_takers_change", """
            {"kind":"corner","side":"right","operation":"move","from_order":1,"to_order":2,"title":"Reorder","rationale":"Test"}
            """), CancellationToken.None);
        var bound = Assert.Single(Assert.IsType<ActionProposal>(source.Proposal).Steps).Parameters;
        Assert.Equal("Zhang", bound["player"]);
        Assert.Equal("1", bound["takerId"]);
        var mismatch = await executor.ExecuteAsync(new LlmToolCall("mismatch", "propose_set_piece_takers_change", """
            {"kind":"corner","side":"right","operation":"move","from_order":1,"player":"Li","to_order":2,"title":"Reorder","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Null(mismatch.Proposal);

        var badRemove = await executor.ExecuteAsync(new LlmToolCall("3", "propose_set_piece_takers_change", """
            {"kind":"corner","side":"right","operation":"remove","expected_current":"Nobody","title":"Remove","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Null(badRemove.Proposal);
    }

    [Fact]
    public async Task PenaltiesRuleAndOrderProposalsBuildSemanticSteps()
    {
        var gateway = new FakeV101Gateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var rule = await executor.ExecuteAsync(new LlmToolCall("1", "propose_penalties_change", """
            {"operation":"set_rule","rule":"allow_two_goals","enabled":true,"title":"Hat-trick rule","rationale":"Test"}
            """), CancellationToken.None);
        var step = Assert.Single(Assert.IsType<ActionProposal>(rule.Proposal).Steps);
        Assert.Equal(AssistantActionKind.ManagePenalties, step.Kind);
        Assert.Equal("true", step.Parameters["enabled"]);

        var removeMissing = await executor.ExecuteAsync(new LlmToolCall("2", "propose_penalties_change", """
            {"operation":"remove","player":"Fabio","title":"Remove","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Null(removeMissing.Proposal);
    }

    [Fact]
    public async Task CaptainsAndTrainingWeekStyleValidateEditableWeeksAndGuards()
    {
        var gateway = new FakeV101Gateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var cap = await executor.ExecuteAsync(new LlmToolCall("1", "propose_captains_change", """
            {"operation":"set_captain","player":"Fabio","title":"New captain","rationale":"Leadership"}
            """), CancellationToken.None);
        Assert.Equal(AssistantActionKind.ManageCaptains, Assert.Single(Assert.IsType<ActionProposal>(cap.Proposal).Steps).Kind);

        var pastWeek = await executor.ExecuteAsync(new LlmToolCall("2", "propose_training_week_style", """
            {"week_date":"2026-02-02","style":"General","title":"Past week","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Null(pastWeek.Proposal);

        var editableWeek = await executor.ExecuteAsync(new LlmToolCall("3", "propose_training_week_style", """
            {"week_date":"2026-02-09","style":"Pre-Season Mid","title":"Next week","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Equal(AssistantActionKind.SetTrainingWeekStyle, Assert.Single(Assert.IsType<ActionProposal>(editableWeek.Proposal).Steps).Kind);
    }

    [Fact]
    public async Task CoachAssignmentsRejectsDisabledRoleAreaAndMentoringValidatesDisband()
    {
        var gateway = new FakeV101Gateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var disabled = await executor.ExecuteAsync(new LlmToolCall("1", "propose_coach_assignments_change", """
            {"operation":"assign","coach":"GK Coach","area":"att_tact","title":"Invalid","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Null(disabled.Proposal);

        var valid = await executor.ExecuteAsync(new LlmToolCall("2", "propose_coach_assignments_change", """
            {"operation":"assign","coach":"GK Coach","area":"gk","title":"Assign GK","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Equal(AssistantActionKind.ManageCoachAssignments, Assert.Single(Assert.IsType<ActionProposal>(valid.Proposal).Steps).Kind);

        var badDisband = await executor.ExecuteAsync(new LlmToolCall("3", "propose_mentoring_change", """
            {"operation":"disband","expected_current":"Missing Group","title":"Disband","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Null(badDisband.Proposal);

        var create = await executor.ExecuteAsync(new LlmToolCall("4", "propose_mentoring_change", """
            {"operation":"create","player_1":"A","player_2":"B","player_3":"C","group_name":"Mentors","title":"Create","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Equal(AssistantActionKind.ManageMentoringGroups, Assert.Single(Assert.IsType<ActionProposal>(create.Proposal).Steps).Kind);
    }

    [Fact]
    public async Task TraitsAndOppositionInstructionsBuildProposalsAndEnforceFriendlyGuard()
    {
        var gateway = new FakeV101Gateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var trait = await executor.ExecuteAsync(new LlmToolCall("1", "propose_player_trait_change", """
            {"player":"Zhang","operation":"learn","trait":"Places Shots","title":"Learn trait","rationale":"Finishing"}
            """), CancellationToken.None);
        Assert.Equal(AssistantActionKind.ManagePlayerTrait, Assert.Single(Assert.IsType<ActionProposal>(trait.Proposal).Steps).Kind);

        var opp = await executor.ExecuteAsync(new LlmToolCall("2", "propose_opposition_instructions_change", """
            {"operation":"set_player","player":"Opp Wing","field":"pressing","value":"Always","title":"Press winger","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Equal(AssistantActionKind.ManageOppositionInstructions, Assert.Single(Assert.IsType<ActionProposal>(opp.Proposal).Steps).Kind);

        gateway.Friendly = true;
        var friendlyOpp = await executor.ExecuteAsync(new LlmToolCall("3", "propose_opposition_instructions_change", """
            {"operation":"apply_advice","title":"Advice","rationale":"Test"}
            """), CancellationToken.None);
        Assert.Null(friendlyOpp.Proposal);
    }

    [Fact]
    public async Task NavigateToScreenRequiresPlayerForPlayerTraining()
    {
        var gateway = new FakeV101Gateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var missingPlayer = await executor.ExecuteAsync(new LlmToolCall("1", "navigate_to_screen", """{"screen":"player_training"}"""), CancellationToken.None);
        using (var json = JsonDocument.Parse(missingPlayer.Json))
            Assert.False(json.RootElement.GetProperty("ok").GetBoolean());

        var ok = await executor.ExecuteAsync(new LlmToolCall("2", "navigate_to_screen", """{"screen":"player_training","player":"Zhang"}"""), CancellationToken.None);
        using (var json = JsonDocument.Parse(ok.Json))
            Assert.True(json.RootElement.GetProperty("data").GetProperty("navigated").GetBoolean());
    }

    private sealed class FakeV101Gateway : IGameGateway
    {
        public bool Friendly { get; set; }

        public GameSnapshot Snapshot { get; } = new()
        {
            Save = new SaveIdentity { ClubId = "1", ClubName = "Fixture FC", SaveFileName = "fixture.fm" },
            CurrentDate = "2026-02-07",
            CanApplyWrites = true,
            Squad = "ABC".Select((n, i) => new PlayerSnapshot { Name = n.ToString(), PlayerId = 100 + i }).ToList()
        };

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(Snapshot);

        public Task<SetPieceTakersSnapshot?> QuerySetPieceTakersAsync(string? kind, CancellationToken cancellationToken = default) =>
            Task.FromResult<SetPieceTakersSnapshot?>(new SetPieceTakersSnapshot
            {
                ActiveKind = "corner", IsOpen = true,
                Sides = [new SetPieceTakerSideSnapshot { Side = "right", Takers = [new SetPieceTakerItemSnapshot { Order = 1, Name = "Zhang", PlayerId = 1 }] }]
            });

        public Task<PenaltiesSnapshot?> QueryPenaltiesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<PenaltiesSnapshot?>(new PenaltiesSnapshot
            {
                IsOpen = true,
                Takers = [new PenaltyTakerSnapshot { Order = 1, Name = "Fabio", PlayerId = 2 }],
                Rules = [new PenaltyRuleSnapshot { Key = "allow_two_goals", Label = "Allow two goals", Enabled = false }]
            });

        public Task<CaptainsSnapshot?> QueryCaptainsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<CaptainsSnapshot?>(new CaptainsSnapshot
            {
                CaptainName = "Zhang", CaptainId = 1, ViceCaptainName = "Fabio", ViceCaptainId = 2, IsPageOpen = true
            });

        public Task<TrainingWeekStylesSnapshot?> QueryTrainingWeekStylesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<TrainingWeekStylesSnapshot?>(new TrainingWeekStylesSnapshot
            {
                IsPageOpen = true,
                Weeks =
                [
                    new TrainingWeekStyleItemSnapshot { WeekStartDate = "2026-02-02", CurrentStyle = "Pre-Season Early", Editable = false },
                    new TrainingWeekStyleItemSnapshot { WeekStartDate = "2026-02-09", CurrentStyle = "Pre-Season Early", Editable = true }
                ]
            });

        public Task<CoachAssignmentsSnapshot?> QueryCoachAssignmentsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<CoachAssignmentsSnapshot?>(new CoachAssignmentsSnapshot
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
                            new CoachAssignmentCellSnapshot { AreaKey = "gk", Assigned = true, Enabled = true, Stars = 3.5 }
                        ]
                    }
                ]
            });

        public Task<MentoringGroupsSnapshot?> QueryMentoringGroupsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<MentoringGroupsSnapshot?>(new MentoringGroupsSnapshot
            {
                IsPageOpen = true, CanAddGroup = true, CanAutoAssign = true,
                Groups = [new MentoringGroupSnapshot { Index = 0, Name = "Group 1", Members = [new() { PlayerId = 4 }] }]
            });

        public Task<PlayerTraitsSnapshot?> QueryPlayerTraitsAsync(string? playerQuery, CancellationToken cancellationToken = default) =>
            Task.FromResult<PlayerTraitsSnapshot?>(new PlayerTraitsSnapshot
            {
                PlayerName = "Zhang", IsPageOpen = true,
                TeachableTraits = [new PlayerTraitOptionSnapshot { Name = "Places Shots", Shown = "Places Shots", Category = "Finishing", Path = "Learn>Finishing>Places Shots" }]
            });

        public Task<OppositionInstructionsSnapshot?> QueryOppositionInstructionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<OppositionInstructionsSnapshot?>(new OppositionInstructionsSnapshot
            {
                HasNextMatch = true, IsFriendly = Friendly, IsPageOpen = !Friendly,
                Players = Friendly ? [] :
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

        public Task<NavigationResultSnapshot> NavigateToScreenAsync(string screen, string? target = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new NavigationResultSnapshot { Navigated = true, Screen = screen, Target = target, Message = "ok" });

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied });

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }
}
