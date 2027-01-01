using System.Text.Json;
using Fm27AiAssistant.Core.Agent;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V220ConsolidatedMcpToolsTests
{
    private static JsonElement Args(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static (string Tool, JsonElement Args) Route(string tool, string json) =>
        McpToolConsolidation.Resolve(tool, Args(json));

    private static void AssertValidForRegistry(string targetTool, JsonElement args)
    {
        var definition = AgentToolRegistry.Tools.FirstOrDefault(tool => tool.Name == targetTool);
        Assert.NotNull(definition);
        using var schema = JsonDocument.Parse(definition!.ParametersJsonSchema);
        var properties = schema.RootElement.GetProperty("properties");
        foreach (var required in schema.RootElement.GetProperty("required").EnumerateArray())
            Assert.True(args.TryGetProperty(required.GetString()!, out _), $"{targetTool} missing {required.GetString()}");
        foreach (var argument in args.EnumerateObject())
            Assert.True(properties.TryGetProperty(argument.Name, out _), $"{targetTool} rejects {argument.Name}");
    }

    [Fact]
    public void CareerProfileSelectsOnlyTheRequestedPerson()
    {
        var (_, manager) = Route("get_club_management", """{"section":"career_profile","allow_navigation":false}""");
        Assert.False(manager.TryGetProperty("player_id", out _));
        var (_, player) = Route("get_club_management", """{"section":"career_profile","player_id":2000000042,"allow_navigation":false}""");
        Assert.Equal(2000000042, player.GetProperty("player_id").GetInt32());
        var (_, board) = Route("get_club_management", """{"section":"confidence","player_id":42}""");
        Assert.False(board.TryGetProperty("player_id", out _));
    }

    [Fact]
    public void McpCoreDefinitions_Exposes38UniqueToolsWithValidSchemas()
    {
        var definitions = McpToolConsolidation.McpCoreDefinitions;
        Assert.Equal(38, definitions.Count);
        Assert.Equal(38, definitions.Select(definition => definition.Name).Distinct(StringComparer.Ordinal).Count());
        foreach (var definition in definitions)
        {
            using var document = JsonDocument.Parse(definition.ParametersJsonSchema);
            Assert.Equal("object", document.RootElement.GetProperty("type").GetString());
            Assert.True(document.RootElement.TryGetProperty("properties", out _));
            Assert.True(document.RootElement.TryGetProperty("required", out _));
            Assert.False(document.RootElement.GetProperty("additionalProperties").GetBoolean());
            Assert.InRange(definition.Description.Length, 20, 260);
            Assert.True(McpToolConsolidation.TryGetDefinition(definition.Name, out var found));
            Assert.Equal(definition.Name, found.Name);
        }
    }

    [Fact]
    public void McpCoreDefinitions_SerializedSurfaceStaysCompact()
    {
        var bytes = McpToolConsolidation.McpCoreDefinitions.Sum(definition => JsonSerializer.SerializeToElement(new
        {
            name = definition.Name,
            description = definition.Description,
            inputSchema = JsonSerializer.Deserialize<JsonElement>(definition.ParametersJsonSchema)
        }).GetRawText().Length);
        Assert.True(bytes <= 23_500, $"consolidated core surface serialized to {bytes} bytes");
    }

    [Theory]
    [InlineData("get_inbox", """{"mode":"alerts","include_messages":false}""", "get_inbox_and_alerts")]
    [InlineData("get_inbox", """{"mode":"message","message_id":"m-1"}""", "get_inbox_message")]
    [InlineData("get_inbox", """{"filter":"unread","limit":5}""", "list_inbox_messages")]
    [InlineData("get_tactics", """{"section":"instructions","scope":"team","slot_index":2}""", "get_tactic_instructions")]
    [InlineData("get_tactics", """{"section":"opposition"}""", "get_opposition_instructions")]
    [InlineData("get_tactics", """{"include_bench":false}""", "get_tactics")]
    [InlineData("get_set_pieces_and_roles", """{"section":"routines","kind":"corner"}""", "get_set_pieces")]
    [InlineData("get_set_pieces_and_roles", """{"section":"takers"}""", "get_set_piece_takers")]
    [InlineData("get_set_pieces_and_roles", """{"section":"penalties"}""", "get_penalties")]
    [InlineData("get_set_pieces_and_roles", """{"section":"captains"}""", "get_captains")]
    [InlineData("get_training", """{"section":"overview","include_individual":false}""", "get_training_overview")]
    [InlineData("get_training", """{"section":"week_styles"}""", "get_training_week_styles")]
    [InlineData("get_training", """{"section":"coaches"}""", "get_coach_assignments")]
    [InlineData("get_training", """{"section":"mentoring"}""", "get_mentoring_groups")]
    [InlineData("get_training", """{"section":"traits","player":"Ann"}""", "get_player_traits")]
    [InlineData("get_registration_and_numbers", """{"section":"scouting"}""", "get_scouting_and_registration")]
    [InlineData("get_registration_and_numbers", """{"section":"registration"}""", "get_squad_registration")]
    [InlineData("get_registration_and_numbers", """{"section":"shirt_numbers"}""", "get_shirt_numbers")]
    [InlineData("search_database", """{"entity":"players","query":"ann"}""", "search_players")]
    [InlineData("search_database", """{"entity":"staff","role":"coach"}""", "search_staff")]
    [InlineData("get_transfers_and_contracts", """{"section":"offers"}""", "get_transfer_offers")]
    [InlineData("get_transfers_and_contracts", """{"section":"contract_negotiation","player":"Ann"}""", "get_contract_negotiation")]
    [InlineData("get_club_management", """{"section":"finances_and_staff"}""", "get_staff_and_finances")]
    [InlineData("get_club_management", """{"section":"responsibilities"}""", "get_staff_responsibilities")]
    [InlineData("get_club_management", """{"section":"career_profile"}""", "get_career_profile")]
    [InlineData("get_club_management", """{"section":"career_profile","player_id":42}""", "get_career_profile")]
    [InlineData("get_club_management", """{"section":"confidence"}""", "get_club_confidence")]
    [InlineData("get_club_management", """{"section":"board_and_vision"}""", "get_board_and_vision")]
    [InlineData("get_club_management", """{"section":"job_centre","view":"security"}""", "get_job_centre")]
    [InlineData("get_ige", """{"mode":"panel","target_type":"club"}""", "get_ige_panel_state")]
    [InlineData("get_ige", """{"mode":"hidden_profile","query":"Ann"}""", "get_ige_player_hidden_profile")]
    public void MergedReadTools_RouteToExactRegistryTool(string tool, string json, string expected)
    {
        var (target, args) = Route(tool, json);
        Assert.Equal(expected, target);
        AssertValidForRegistry(target, args);
    }

    [Theory]
    [InlineData("propose_set_pieces_and_roles", """{"section":"routine","operation":"set_aim","kind":"corner","aim":"near post","title":"t","rationale":"r"}""", "propose_set_piece_change")]
    [InlineData("propose_set_pieces_and_roles", """{"section":"takers","operation":"move","kind":"corner","side":"right","player":"Ann","from_order":1,"to_order":2,"title":"t","rationale":"r"}""", "propose_set_piece_takers_change")]
    [InlineData("propose_set_pieces_and_roles", """{"section":"penalties","operation":"set_rule","rule":"allow_two_goals","enabled":true,"title":"t","rationale":"r"}""", "propose_penalties_change")]
    [InlineData("propose_set_pieces_and_roles", """{"section":"captains","operation":"set_captain","player":"Ann","title":"t","rationale":"r"}""", "propose_captains_change")]
    [InlineData("propose_registration_and_numbers", """{"section":"registration","operation":"register","player_ids":"1,2","title":"t","rationale":"r"}""", "propose_squad_registration")]
    [InlineData("propose_registration_and_numbers", """{"section":"shirt_numbers","operation":"assign","player_id":7,"number":9,"title":"t","rationale":"r"}""", "propose_shirt_numbers")]
    [InlineData("propose_transfer_action", """{"section":"bid","player_id":7,"player_name":"Ann","bid_type":"loan","title":"t","rationale":"r"}""", "propose_transfer_or_loan_bid")]
    [InlineData("propose_transfer_action", """{"section":"respond_offer","offer_id":"o-1","operation":"accept","title":"t","rationale":"r"}""", "propose_transfer_offer_response")]
    [InlineData("propose_transfer_action", """{"section":"player_status","player_id":7,"operation":"transfer_list","title":"t","rationale":"r"}""", "propose_player_transfer_status")]
    [InlineData("propose_club_management", """{"section":"responsibility","duty":"Training","assignee":"delegate","title":"t","rationale":"r"}""", "propose_staff_responsibility")]
    [InlineData("propose_club_management", """{"section":"staff","operation":"hire","staff_name":"Ann","role":"coach","title":"t","rationale":"r"}""", "propose_staff_action")]
    [InlineData("propose_club_management", """{"section":"board","category":"budget","request":"more","title":"t","rationale":"r"}""", "propose_board_request")]
    [InlineData("propose_club_management", """{"section":"interaction","operation":"praise_form","player_id":7,"title":"t","rationale":"r"}""", "propose_player_interaction")]
    [InlineData("propose_club_management", """{"section":"career","operation":"apply_job","club_name":"FC","title":"t","rationale":"r"}""", "propose_manager_career_action")]
    [InlineData("propose_ige", """{"mode":"edit","operation":"set_field","field_name":"ca","value":"150","title":"t","rationale":"r"}""", "propose_ige_edit")]
    [InlineData("propose_ige", """{"mode":"quick_action","action":"heal_all_squad","title":"t","rationale":"r"}""", "propose_ige_quick_action")]
    [InlineData("propose_match_tweak", """{"scope":"team","tweak_id":"press","rationale":"r"}""", "propose_live_tweak")]
    [InlineData("propose_match_tweak", """{"scope":"player","tweak_id":"press","slot_index":3,"player_id":7,"rationale":"r"}""", "propose_player_tweak")]
    [InlineData("control_match_flow", """{"action":"reset_tweaks","scope":"individual"}""", "reset_match_tweaks")]
    [InlineData("control_match_flow", """{"action":"dugout_advice","dugout_action":"apply","card_index":1}""", "handle_dugout_advice")]
    [InlineData("control_match_flow", """{"action":"kick_off"}""", "control_match_flow")]
    public void MergedWriteTools_RouteToExactRegistryTool(string tool, string json, string expected)
    {
        var (target, args) = Route(tool, json);
        Assert.Equal(expected, target);
        AssertValidForRegistry(target, args);
    }

    [Fact]
    public void ProposeTacticChange_NewOperationsRouteToSquadAndOppositionTools()
    {
        var (starterTool, starterArgs) = Route("propose_tactic_change",
            """{"operation":"set_starter","slot_index":4,"player_id":91,"title":"t","rationale":"r"}""");
        Assert.Equal("propose_squad_or_training_action", starterTool);
        Assert.Equal("ApplyPreMatchLineupSlot", starterArgs.GetProperty("action_kind").GetString());
        Assert.Equal(91, starterArgs.GetProperty("target_player_id").GetInt32());
        Assert.Equal(4, starterArgs.GetProperty("parameters").GetProperty("slotIndex").GetInt32());
        AssertValidForRegistry(starterTool, starterArgs);

        var (roleTool, roleArgs) = Route("propose_tactic_change",
            """{"operation":"set_role","slot_index":2,"role":"AF","phase":"oop","title":"t","rationale":"r"}""");
        Assert.Equal("propose_squad_or_training_action", roleTool);
        Assert.Equal("ApplyPreMatchRole", roleArgs.GetProperty("action_kind").GetString());
        Assert.Equal("AF", roleArgs.GetProperty("parameters").GetProperty("role").GetString());
        Assert.Equal("oop", roleArgs.GetProperty("parameters").GetProperty("phase").GetString());
        AssertValidForRegistry(roleTool, roleArgs);

        var (oppositionTool, oppositionArgs) = Route("propose_tactic_change",
            """{"operation":"set_opposition","op_action":"set_player","player":"Ann","field":"marking","value":"tight","title":"t","rationale":"r"}""");
        Assert.Equal("propose_opposition_instructions_change", oppositionTool);
        Assert.Equal("set_player", oppositionArgs.GetProperty("operation").GetString());
        Assert.Equal("marking", oppositionArgs.GetProperty("field").GetString());
        AssertValidForRegistry(oppositionTool, oppositionArgs);

        var (nativeTool, nativeArgs) = Route("propose_tactic_change",
            """{"operation":"set_mentality","mentality":"attacking","title":"t","rationale":"r"}""");
        Assert.Equal("propose_tactic_change", nativeTool);
        Assert.False(nativeArgs.TryGetProperty("player_id", out _));
        AssertValidForRegistry(nativeTool, nativeArgs);
    }

    [Fact]
    public void ProposeTacticChange_BatchEscalatesOnlyWhenNewOperationsArePresent()
    {
        var (nativeTool, nativeArgs) = Route("propose_tactic_change",
            """{"operation":"batch","title":"t","rationale":"r","changes":[{"operation":"set_style","style":"gegenpress"}]}""");
        Assert.Equal("propose_tactic_change", nativeTool);
        Assert.Equal("batch", nativeArgs.GetProperty("operation").GetString());
        AssertValidForRegistry(nativeTool, nativeArgs);

        var (batchTool, batchArgs) = Route("propose_tactic_change",
            """{"operation":"batch","title":"t","rationale":"r","changes":[{"operation":"set_style","style":"gegenpress"},{"operation":"set_starter","slot_index":1,"player_id":12}]}""");
        Assert.Equal("propose_batch", batchTool);
        var items = batchArgs.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal("propose_tactic_change", items[0].GetProperty("tool").GetString());
        Assert.Equal("propose_squad_or_training_action", items[1].GetProperty("tool").GetString());
        Assert.Equal("t [2]", items[1].GetProperty("arguments").GetProperty("title").GetString());
        AssertValidForRegistry(batchTool, batchArgs);
    }

    [Theory]
    [InlineData("week_style", """{"operation":"week_style","week_date":"2026-12-07","style":"balanced","title":"t","rationale":"r"}""", "propose_training_week_style")]
    [InlineData("team_session", """{"operation":"team_session","date":"2026-12-07","slot_index":1,"session_name":"Team Bonding","title":"t","rationale":"r"}""", "propose_squad_or_training_action")]
    [InlineData("team_intensity", """{"operation":"team_intensity","condition_band":2,"level":3,"title":"t","rationale":"r"}""", "propose_squad_or_training_action")]
    [InlineData("individual_set", """{"operation":"individual_set","target_player_id":7,"additional_focus":"shooting","intensity_level":2,"title":"t","rationale":"r"}""", "propose_squad_or_training_action")]
    [InlineData("individual_clear", """{"operation":"individual_clear","target_player_id":7,"part":"focus","title":"t","rationale":"r"}""", "propose_squad_or_training_action")]
    [InlineData("coach", """{"operation":"coach","sub_operation":"assign","coach":"Ann","area":"gk","title":"t","rationale":"r"}""", "propose_coach_assignments_change")]
    [InlineData("mentoring", """{"operation":"mentoring","sub_operation":"create","player_1":"A","player_2":"B","player_3":"C","title":"t","rationale":"r"}""", "propose_mentoring_change")]
    [InlineData("trait", """{"operation":"trait","sub_operation":"learn","player":"Ann","trait":"tries first time shots","title":"t","rationale":"r"}""", "propose_player_trait_change")]
    public void ProposeTrainingChange_RoutesEveryOperation(string _, string json, string expected)
    {
        var (target, args) = Route("propose_training_change", json);
        Assert.Equal(expected, target);
        AssertValidForRegistry(target, args);
    }

    [Fact]
    public void ConsolidatedProposalAndDirectActionClassificationIsComplete()
    {
        foreach (var name in McpToolConsolidation.McpCoreDefinitions.Select(definition => definition.Name))
        {
            var isProposal = McpToolConsolidation.IsConsolidatedProposal(name);
            Assert.Equal(isProposal, GameToolCatalog.IsProposal(name));
            Assert.True(isProposal || McpToolConsolidation.IsConsolidatedDirectAction(name) || name.StartsWith("get_", StringComparison.Ordinal) ||
                name is "navigate_to_screen" or "search_database" or "manage_save_game", name);
        }
        Assert.True(McpToolConsolidation.AllowsUnloadedSave("get_game_flow_state"));
        Assert.True(McpToolConsolidation.AllowsUnloadedSave("manage_save_game"));
        Assert.False(McpToolConsolidation.AllowsUnloadedSave("get_tactics"));
    }

    [Fact]
    public void ProposeBatch_ResolvesConsolidatedProposalItems()
    {
        var items = new[]
        {
            new { tool = "propose_match_tweak", arguments = Args("""{"scope":"player","tweak_id":"press","slot_index":1,"player_id":7,"rationale":"r"}""") },
            new { tool = "propose_training_change", arguments = Args("""{"operation":"trait","sub_operation":"learn","player":"Ann","trait":"x","title":"t","rationale":"r"}""") }
        };
        foreach (var item in items)
        {
            Assert.True(McpToolConsolidation.TryGetDefinition(item.tool, out var definition));
            Assert.True(McpToolConsolidation.IsConsolidatedProposal(item.tool));
            var (target, args) = McpToolConsolidation.Resolve(item.tool, item.arguments);
            AssertValidForRegistry(target, args);
            using var schema = JsonDocument.Parse(definition.ParametersJsonSchema);
            Assert.Equal("object", schema.RootElement.GetProperty("type").GetString());
        }
    }
}
