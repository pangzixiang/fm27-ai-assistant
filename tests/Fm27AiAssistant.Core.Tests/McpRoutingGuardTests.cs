using System.Text.Json;
using Fm27AiAssistant.Core.Agent;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class McpRoutingGuardTests
{
    private static JsonElement Args(string json) => JsonSerializer.Deserialize<JsonElement>(json);
    private static object Item(string tool, string args) => new { tool, arguments = Args(args) };
    private static JsonElement Batch(params object[] items) =>
        JsonSerializer.SerializeToElement(new { title = "Review", rationale = "Check", items });

    [Theory]
    [InlineData("propose_training_change", """{"operation":"mentoring","sub_operation":"create","player_1":"2","player_2":"3"}""", "player_3")]
    [InlineData("propose_training_change", """{"operation":"mentoring","sub_operation":"create","player_1":"02","player_2":"2","player_3":"3"}""", "distinct")]
    [InlineData("propose_training_change", """{"operation":"mentoring","sub_operation":"create","player_1":"A","player_2":" a ","player_3":"B"}""", "distinct")]
    [InlineData("propose_training_change", """{"operation":"mentoring","sub_operation":"disband","group_name":"A","expected_current":"B"}""", "expected_current")]
    [InlineData("propose_training_change", """{"operation":"mentoring","sub_operation":"auto_assign","target_player_id":9}""", "target_player_id")]
    [InlineData("propose_training_change", """{"operation":"mentoring","sub_operation":"assign"}""", "sub_operation")]
    [InlineData("propose_training_change", """{"operation":"coach","sub_operation":"unassign","coach":"Ann"}""", "area")]
    [InlineData("propose_training_change", """{"operation":"coach","sub_operation":"clear_all"}""", "expected_current")]
    [InlineData("propose_training_change", """{"operation":"trait","sub_operation":"cancel","player":"Lee"}""", "expected_current")]
    [InlineData("propose_training_change", """{"operation":"trait","sub_operation":"learn","player":"Lee"}""", "trait")]
    [InlineData("propose_training_change", """{"operation":"team_session","date":"2030-01-02","slot_index":0,"session_name":"A","target_player_id":7}""", "target_player_id")]
    [InlineData("propose_training_change", """{"operation":"individual_set","target_player_id":7,"intensity_level":0,"part":"focus"}""", "part=intensity")]
    [InlineData("propose_training_change", """{"operation":"individual_set","target_player_id":7,"intensity_level":0,"additional_focus":"A"}""", "exactly one")]
    [InlineData("propose_training_change", """{"operation":"individual_clear","target_player_ids":[7,7],"part":"focus"}""", "distinct")]
    [InlineData("propose_registration_and_numbers", """{"section":"registration","operation":"confirm","player_ids":"7,8"}""", "player_ids")]
    [InlineData("propose_registration_and_numbers", """{"section":"shirt_numbers","operation":"confirm","expected_competition":"League"}""", "expected_competition")]
    [InlineData("propose_club_management", """{"section":"responsibility","operation":"resign_club","duty":"Training","assignee":"human"}""", "operation")]
    [InlineData("propose_club_management", """{"section":"interaction","operation":"hold_team_meeting","player_id":7}""", "player_id")]
    [InlineData("propose_set_pieces_and_roles", """{"section":"captains","operation":"set_captain","player":"A","side":"right"}""", "side")]
    [InlineData("propose_tactic_change", """{"operation":"set_role","role":"GK","slot_index":0}""", "player_id")]
    [InlineData("propose_tactic_change", """{"operation":"set_opposition","op_action":"clear"}""", "expected_current")]
    [InlineData("propose_tactic_change", """{"operation":"clear_slot","slot":2}""", "expected_current")]
    [InlineData("propose_ige", """{"mode":"quick_action","action":"heal_all_squad","player_id":7}""", "player_id")]
    [InlineData("propose_ige", """{"mode":"edit","operation":"close_panel","target_name":"A","player_id":7}""", "player_id")]
    public void InvalidProposalsAreRejectedDirectlyAndInBatches(string tool, string args, string expected)
    {
        var direct = McpToolConsolidation.WithProposalText(Args(args), "Review", "Check");
        var single = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall(tool, direct));
        Assert.Contains(expected, single.Message);
        var batch = Batch(Item(tool, args));
        var nested = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_batch", batch));
        Assert.Contains("Batch item 1", nested.Message);
        Assert.Contains(expected, nested.Message);
    }

    private static object Pick(int slot, int player) => new
    {
        operation = "set_starter", slot_index = slot, player_id = player, player_name = $"Player {player}"
    };

    private static JsonElement TacticBatch(params object[] changes) =>
        JsonSerializer.SerializeToElement(new { operation = "batch", title = "Selection", rationale = "Rotate", changes });

    [Theory]
    [InlineData(7, 107, "slot")]
    [InlineData(13, 113, "player")]
    public void BothBatchRoutesRejectConflictingLineupPicksBeforeStaging(int slot, int player, string conflict)
    {
        var picks = new[] { Pick(7, 113), Pick(slot, player) };
        var explicitBatch = Batch(picks.Select(p => new { tool = "propose_tactic_change", arguments = p }).ToArray());
        foreach (var (tool, args) in new[] { ("propose_batch", explicitBatch), ("propose_tactic_change", TacticBatch(picks)) })
        {
            var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall(tool, args));
            Assert.Contains("Batch item 2", error.Message);
            Assert.Contains(conflict, error.Message);
        }
    }

    [Fact]
    public void LegacyAndPublicLineupPicksCompareNumericSlotsAcrossOtherItems()
    {
        var legacy = Item("propose_squad_or_training_action",
            """{"action_kind":"ApplyPreMatchLineupSlot","target_player_id":107,"parameters":{"SlotIndex":"07","playerName":"Player 107"}}""");
        var team = Item("propose_tactic_change", """{"operation":"set_team_instruction","instruction_id":9,"option_id":1}""");
        var current = new { tool = "propose_tactic_change", arguments = Pick(7, 113) };
        var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_batch", Batch(legacy, team, current)));
        Assert.Contains("Batch item 3", error.Message);
        Assert.Contains("slot", error.Message);
    }

    [Fact]
    public void SwappingAStarterAndSubstituteKeepsBothPicksInOrder()
    {
        var (target, args) = GameToolCatalog.ValidateCall("propose_tactic_change", TacticBatch(Pick(7, 113), Pick(13, 107)));
        Assert.Equal("propose_batch", target);
        var items = args.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("arguments")).ToArray();
        Assert.Equal(new[] { 7, 13 }, items.Select(i => i.GetProperty("parameters").GetProperty("slotIndex").GetInt32()));
        Assert.Equal(new[] { 113, 107 }, items.Select(i => i.GetProperty("target_player_id").GetInt32()));
    }

    [Fact]
    public void APlayerRoleInTheSameSlotIsNotASecondPick()
    {
        var batch = TacticBatch(Pick(7, 107), new { operation = "set_role", slot_index = 7, player_id = 107, role = "WM" });
        Assert.Equal("propose_batch", GameToolCatalog.ValidateCall("propose_tactic_change", batch).Target);
    }

    private const string FirstGroup = """
        {"operation":"mentoring","sub_operation":"create","group_name":"North","player_1":"7","player_2":"8","player_3":"9"}
        """;

    [Theory]
    [InlineData("""{"operation":"create","group_name":" north ","player_1":"1","player_2":"2","player_3":"3"}""")]
    [InlineData("""{"operation":"create","group_name":"South","player_1":"1","player_2":"2","player_3":"007"}""")]
    [InlineData("""{"operation":"auto_assign"}""")]
    [InlineData("""{"operation":"disband","expected_current":"South"}""")]
    public void MixedPublicAndLegacyMentoringCannotInvalidatePriorItems(string other)
    {
        var first = Item("propose_training_change", FirstGroup);
        var second = Item("propose_mentoring_change", other);
        foreach (var batch in new[] { Batch(first, second), Batch(second, first) })
        {
            var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_batch", batch));
            Assert.Contains("Batch item 2", error.Message);
        }
    }

    [Fact]
    public void SeparateGroupsAndCompatibleTrainingPartRemainValidInOneBatch()
    {
        var batch = Batch(Item("propose_training_change", FirstGroup),
            Item("propose_training_change", """{"operation":"individual_set","target_player_ids":[7,8],"intensity_level":0,"part":"intensity"}"""),
            Item("propose_mentoring_change", """{"operation":"create","group_name":"South","player_1":"1","player_2":"2","player_3":"3"}"""));
        Assert.Equal("propose_batch", GameToolCatalog.ValidateCall("propose_batch", batch).Target);
    }

    [Theory]
    [InlineData("""{"operation":"individual_set","target_player_id":7,"part":"focus","additional_focus":"A"}""", "additionalFocus")]
    [InlineData("""{"operation":"individual_set","target_player_id":7,"part":"oop","position_role_focus":"GK","phase":"oop"}""", "positionRoleFocus")]
    [InlineData("""{"operation":"individual_set","target_player_id":7,"part":"intensity","intensity_level":0}""", "intensityLevel")]
    public void MatchingPartKeepsThePlayerAndTheActualSetting(string args, string setting)
    {
        var result = GameToolCatalog.ValidateCall("propose_training_change", McpToolConsolidation.WithProposalText(Args(args), "t", "r"));
        Assert.Equal(7, result.Arguments.GetProperty("target_player_id").GetInt32());
        Assert.True(result.Arguments.GetProperty("parameters").TryGetProperty(setting, out _));
    }

    [Fact]
    public void MatchDefaultsPreserveSubmissionButDiscardIsLimitedToClosingThePanel()
    {
        var submitted = GameToolCatalog.ValidateCall("control_match_flow", Args("""{"action":"submit_team","confirm_changes":true,"scope":"all"}"""));
        Assert.Equal("submit_team", submitted.Arguments.GetProperty("action").GetString());
        var closed = GameToolCatalog.ValidateCall("control_match_flow", Args("""{"action":"close_panel","confirm_changes":false}"""));
        Assert.False(closed.Arguments.GetProperty("confirm_changes").GetBoolean());
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("control_match_flow",
            Args("""{"action":"submit_team","confirm_changes":false}""")));
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_match_substitution",
            Args("""{"slot_index":0,"off_player_id":7,"on_player_id":7,"rationale":"change"}""")));
    }

    [Fact]
    public void TacticBatchPinpointsTheOperationThatWouldLoseThePlayer()
    {
        var args = Args("""
            {"operation":"batch","title":"t","rationale":"r","changes":[
              {"operation":"set_style","style":"A"},
              {"operation":"set_player_instruction","slot_index":1,"instruction_id":4,"option_id":1,"player_id":7}]}
            """);
        var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_tactic_change", args));
        Assert.Contains("Change 2", error.Message);
        Assert.Contains("player_id", error.Message);
    }
}
