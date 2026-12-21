using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V100AcceptanceTests
{
    [Fact]
    public async Task TacticReadIncludesSlotsAndInstructionCatalogue()
    {
        var gateway = new FakeGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var tactics = await executor.ExecuteAsync(new LlmToolCall("1", "get_tactics", "{}"), CancellationToken.None);
        using var tacticsJson = JsonDocument.Parse(tactics.Json);
        var data = tacticsJson.RootElement.GetProperty("data");
        Assert.Equal(2, data.GetProperty("tacticCount").GetInt32());
        Assert.Equal(3, data.GetProperty("slots").GetArrayLength());
        Assert.True(data.GetProperty("slots")[0].GetProperty("active").GetBoolean());

        var instructions = await executor.ExecuteAsync(new LlmToolCall("2", "get_tactic_instructions", """{"scope":"all"}"""), CancellationToken.None);
        using var instructionsJson = JsonDocument.Parse(instructions.Json);
        var instructionData = instructionsJson.RootElement.GetProperty("data");
        Assert.Equal(2, instructionData.GetProperty("team").GetArrayLength());
        Assert.Equal(1, instructionData.GetProperty("players").GetArrayLength());
    }

    [Fact]
    public async Task TacticProposalReadsBeforeAfterAndDispatchesTheSemanticStep()
    {
        var gateway = new FakeGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"set_team_instruction","title":"Higher line","rationale":"Push up",
             "instruction_id":9,"option_id":2}
            """), CancellationToken.None);
        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        var step = Assert.Single(proposal.Steps);
        Assert.Equal(AssistantActionKind.ApplyPreMatchTeamInstruction, step.Kind);
        Assert.Equal("9", step.Parameters["instructionId"]);
        Assert.Equal("2", step.Parameters["optionId"]);
        Assert.Equal("Standard", step.Diff.Before);
        Assert.Equal("Higher", step.Diff.After);
    }

    [Fact]
    public async Task PlayerInstructionLockedByRoleIsRejected()
    {
        var gateway = new FakeGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"set_player_instruction","title":"More runs","rationale":"Test",
             "slot_index":0,"instruction_id":1,"option_id":1}
            """), CancellationToken.None);
        Assert.Null(result.Proposal);
        using var json = JsonDocument.Parse(result.Json);
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("fixed by the role", json.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task ClearSlotRejectsLastTacticAndMismatchedPreview()
    {
        var gateway = new FakeGateway();
        var snapshot = gateway.Snapshot with
        {
            Tactic = gateway.Snapshot.Tactic with
            {
                TacticCount = 1,
                TacticSlots = [new TacticSlotInfo { Slot = 1, Name = "Only", Valid = true, Active = true }]
            }
        };
        var original = gateway.Snapshot;
        gateway.Snapshot = snapshot;
        var executor = new AgentToolExecutor(gateway, snapshot, english: true, CancellationToken.None);
        var last = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"clear_slot","title":"Delete","rationale":"Test","slot":1,"expected_current":"Only"}
            """), CancellationToken.None);
        using (var json = JsonDocument.Parse(last.Json))
            Assert.Contains("last tactic", json.RootElement.GetProperty("error").GetString());

        gateway.Snapshot = original;
        var multi = new AgentToolExecutor(gateway, original, english: true, CancellationToken.None);
        var mismatch = await multi.ExecuteAsync(new LlmToolCall("2", "propose_tactic_change", """
            {"operation":"clear_slot","title":"Delete","rationale":"Test","slot":2,"expected_current":"Other"}
            """), CancellationToken.None);
        using var mismatchJson = JsonDocument.Parse(mismatch.Json);
        Assert.False(mismatchJson.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task SwitchSlotRejectsTheActiveSlotAndAcceptsAnEmptyOneOnlyWhenValid()
    {
        var gateway = new FakeGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);
        var active = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"switch_slot","title":"Switch","rationale":"Test","slot":1}
            """), CancellationToken.None);
        using (var json = JsonDocument.Parse(active.Json))
            Assert.Contains("already active", json.RootElement.GetProperty("error").GetString());

        var empty = await executor.ExecuteAsync(new LlmToolCall("2", "propose_tactic_change", """
            {"operation":"switch_slot","title":"Switch","rationale":"Test","slot":3}
            """), CancellationToken.None);
        using var emptyJson = JsonDocument.Parse(empty.Json);
        Assert.Contains("empty", emptyJson.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task SwitchSlotReportsUnresolvedOccupancyBeforeStaging()
    {
        var gateway = new FakeGateway();
        var tactic = gateway.Snapshot.Tactic;
        gateway.Snapshot = gateway.Snapshot with
        {
            Tactic = tactic with
            {
                TacticSlots = tactic.TacticSlots.Select(s => s.Slot == 2
                    ? s with { Name = "", Valid = false, AvailabilityKnown = false } : s).ToList()
            }
        };
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);
        var result = await executor.ExecuteAsync(new LlmToolCall("1", "propose_tactic_change", """
            {"operation":"switch_slot","title":"Switch","rationale":"Test","slot":2}
            """), CancellationToken.None);
        using var json = JsonDocument.Parse(result.Json);
        Assert.Contains("has not finished reading tactic slot 2", json.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task SetPieceReadAndProposalValidateAgainstTheRoutine()
    {
        var gateway = new FakeGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var read = await executor.ExecuteAsync(new LlmToolCall("1", "get_set_pieces", """{"kind":"corner"}"""), CancellationToken.None);
        using (var json = JsonDocument.Parse(read.Json))
            Assert.Equal("corner", json.RootElement.GetProperty("data").GetProperty("routines")[0].GetProperty("kind").GetString());

        var aim = await executor.ExecuteAsync(new LlmToolCall("2", "propose_set_piece_change", """
            {"kind":"corner","operation":"set_aim","title":"Near post","rationale":"Test","aim":"Near post"}
            """), CancellationToken.None);
        var proposal = Assert.IsType<ActionProposal>(aim.Proposal);
        Assert.Equal(AssistantActionKind.ApplySetPieceRoutine, Assert.Single(proposal.Steps).Kind);

        var bad = await executor.ExecuteAsync(new LlmToolCall("3", "propose_set_piece_change", """
            {"kind":"corner","operation":"set_duty","title":"Bad","rationale":"Test","place":"A1","duty":"Nonsense"}
            """), CancellationToken.None);
        using var badJson = JsonDocument.Parse(bad.Json);
        Assert.Contains("not a duty", badJson.RootElement.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("{\"target\":\"tactics\"}", "false")]
    [InlineData("{\"target\":\"tactics\",\"quick_pick\":false}", "false")]
    [InlineData("{\"target\":\"tactics\",\"quick_pick\":true}", "true")]
    public async Task TacticWizardOnlyRequestsQuickPickByExplicitOptIn(string input, string expected)
    {
        foreach (var definitions in new[] { AgentToolRegistry.Tools, McpToolConsolidation.McpCoreDefinitions })
        {
            var tool = definitions.Single(d => d.Name == "propose_setup_wizard");
            using var schema = JsonDocument.Parse(tool.ParametersJsonSchema);
            Assert.False(schema.RootElement.GetProperty("properties").GetProperty("quick_pick").GetProperty("default").GetBoolean());
        }
        var gateway = new FakeGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);
        using var args = JsonDocument.Parse(input);
        var proposal = await executor.BuildProposal("propose_setup_wizard", args.RootElement, gateway.Snapshot, CancellationToken.None);
        Assert.Equal(expected, Assert.Single(proposal.Steps).Parameters["quickPick"]);
    }

    [Fact]
    public async Task SetPieceInductionFromInboxStagesAfterOpeningCreator()
    {
        var gateway = new FakeGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);
        using var args = JsonDocument.Parse("""{"target":"set_pieces"}""");
        var result = await executor.ExecuteGameToolAsync("propose_setup_wizard", args.RootElement, CancellationToken.None);
        Assert.Equal(AssistantActionKind.InitializeSetPieces, Assert.Single(result.Proposal!.Steps).Kind);
        Assert.True(result.PreviewNavigation?.Navigated);
        Assert.Equal("set_pieces", result.PreviewNavigation?.Screen);

        var read = await executor.ExecuteAsync(new LlmToolCall("read", "get_set_pieces", "{}"), CancellationToken.None);
        using var response = JsonDocument.Parse(read.Json);
        Assert.True(response.RootElement.GetProperty("data").GetProperty("needsSetup").GetBoolean());
    }

    [Fact]
    public async Task ClearIndividualTrainingProposesTheNativeNoneValue()
    {
        var gateway = new FakeGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);
        var result = await executor.ExecuteAsync(new LlmToolCall("1", "propose_squad_or_training_action", """
            {"action_kind":"ClearIndividualTraining","title":"Clear focus","rationale":"Test",
             "target_player_id":7,"parameters":{"part":"focus"}}
            """), CancellationToken.None);
        var proposal = Assert.IsType<ActionProposal>(result.Proposal);
        var step = Assert.Single(proposal.Steps);
        Assert.Equal(AssistantActionKind.ClearIndividualTraining, step.Kind);
        Assert.Equal("None", step.Diff.After);
    }

    private sealed class FakeGateway : IGameGateway
    {
        public GameSnapshot Snapshot { get; set; } = new()
        {
            Save = new SaveIdentity { ClubId = "1", ClubName = "Fixture FC", SaveFileName = "fixture.fm" },
            CurrentDate = "2026-12-01",
            CanApplyWrites = true,
            Tactic = new TacticSnapshot
            {
                ActiveSlot = 0,
                TacticCount = 2,
                TacticSlots =
                [
                    new TacticSlotInfo { Slot = 1, Name = "Control", Valid = true, Active = true },
                    new TacticSlotInfo { Slot = 2, Name = "Counter", Valid = true, Active = false },
                    new TacticSlotInfo { Slot = 3, Name = string.Empty, Valid = false, Active = false }
                ],
                TacticName = "Control",
                TacticalStyle = "Positive",
                Mentality = "Balanced",
                InPossessionFormation = "4-3-3",
                OutOfPossessionFormation = "4-1-4-1",
                Starters = [new TacticSlotSnapshot { SlotIndex = 0, PositionLabel = "GK", PlayerId = 7, PlayerName = "Keeper" }]
            },
            Squad = [new PlayerSnapshot { PlayerId = 7, Name = "Keeper", Position = "GK" }],
            Training = new TrainingSnapshot
            {
                IndividualPlans =
                [
                    new IndividualTrainingRecord
                    {
                        PlayerId = 7, PlayerName = "Keeper", AdditionalFocus = "Pace",
                        PositionRoleFocus = "Goalkeeper", Intensity = "Normal", IntensityCode = 1
                    }
                ]
            }
        };

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<TacticDetailSnapshot?> QueryTacticDetailAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<TacticDetailSnapshot?>(new TacticDetailSnapshot
            {
                TeamInstructions =
                [
                    new InstructionSettingSnapshot
                    {
                        Id = 9, Name = "Line of Engagement", Value = "Standard", ValueId = 0,
                        Options = [new InstructionOptionSnapshot { Id = 0, Name = "Standard" },
                            new InstructionOptionSnapshot { Id = 2, Name = "Higher" }]
                    },
                    new InstructionSettingSnapshot { Id = 10, Name = "Defensive Line", Value = "Standard", ValueId = 0 }
                ],
                Players =
                [
                    new PlayerInstructionsSnapshot
                    {
                        SlotIndex = 0, PlayerName = "Keeper", Position = "GK",
                        Instructions =
                        [
                            new InstructionSettingSnapshot
                            {
                                Id = 1, Name = "Distribution", Phase = "ip", Value = "Standard", ValueId = 0,
                                Locked = true,
                                Options = [new InstructionOptionSnapshot { Id = 0, Name = "Standard" }]
                            }
                        ]
                    }
                ]
            });

        public Task<NavigationResultSnapshot> NavigateToScreenAsync(string screen, string? target = null, CancellationToken cancellationToken = default)
        {
            Assert.Equal("set_pieces", screen);
            Snapshot = Snapshot with { Tactic = Snapshot.Tactic with { NeedsSetPieceSetup = true } };
            return Task.FromResult(new NavigationResultSnapshot { Navigated = true, Screen = screen });
        }

        public Task<SetPieceOverviewSnapshot?> QuerySetPiecesAsync(string? kind, CancellationToken cancellationToken = default) =>
            Task.FromResult<SetPieceOverviewSnapshot?>(Snapshot.Tactic.NeedsSetPieceSetup
                ? new SetPieceOverviewSnapshot { NeedsSetup = true } : new SetPieceOverviewSnapshot
            {
                Routines =
                [
                    new SetPieceRoutineSnapshot
                    {
                        Kind = "corner", Delivery = "Inswinging", Aim = "Far post",
                        AimChoices = ["Near post", "Far post"],
                        Duties =
                        [
                            new SetPieceDutySnapshot
                            {
                                Place = "A1", Group = "Attack", Task = "Attack near post",
                                Choices = ["Attack near post", "Attack far post"]
                            }
                        ]
                    }
                ]
            });

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied });

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }
}
