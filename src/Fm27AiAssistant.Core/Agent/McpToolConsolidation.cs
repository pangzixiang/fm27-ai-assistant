using System.Text.Json;
using Fm27AiAssistant.Core.Llm;

namespace Fm27AiAssistant.Core.Agent;

/// <summary>
/// v2.2.0 consolidated MCP tool surface. Pure facade: every exposed tool resolves to one exact
/// <see cref="AgentToolRegistry"/> tool plus its arguments, so no gameplay handler changes.
/// </summary>
public static class McpToolConsolidation
{
    public static IReadOnlyList<LlmToolDefinition> McpCoreDefinitions { get; } = Array.AsReadOnly(new[]
    {
        Tool("get_game_flow_state", "Read flow, blockers, modal identity and save branch, including at Main Menu.", "{}"),
        Tool("advance_game", "Continue until blocked or max_days. until_date needs target_date YYYY-MM-DD. Check targetReached and actual date. Never retry an overrun.", """{"mode":{"type":"string","enum":["step","until_match","until_date"],"default":"step"},"target_date":{"type":"string"},"max_days":{"type":"integer","minimum":1,"maximum":60,"default":14},"mark_read_before_continue":{"type":"boolean","default":false}}"""),
        Tool("navigate_to_screen", "Open a page. player_training requires player. Check pageReady.", """{"screen":{"type":"string","enum":["squad","tactics","set_pieces","set_piece_takers","penalties","captains","training","coach_assignments","mentoring","player_training","opposition_instructions","recruitment","staff","portal","inbox","registration","shirt_numbers","transfers","responsibilities","board","shortlists","job_centre","job_security","opponent_report"]},"kind":{"type":"string","enum":["corner","freekick","wide","deep","throw"]},"player":{"type":"string"}}""", "screen"),
        Tool("manage_save_game", "List or save. load and save_as require save_name.", """{"operation":{"type":"string","enum":["list","save","save_as","load","continue_last"]},"save_name":{"type":"string"}}""", "operation"),
        Tool("respond_dialog", "Match the dialog and one exact button.", """{"expected_dialog_key":{"type":"string"},"action":{"type":"string","enum":["primary","secondary","cancel","button_label"]},"button_label":{"type":"string"},"expected_title":{"type":"string"}}""", "action"),
        Tool("get_inbox", "Read mail. message requires message_id and may select it.", """{"allow_navigation":{"type":"boolean"},"mode":{"type":"string","enum":["list","message","alerts"],"default":"list"},"filter":{"type":"string","enum":["all","unread","must_respond","tasks"],"default":"all"},"limit":{"type":"integer","minimum":1,"maximum":100,"default":30},"message_id":{"type":"string"},"include_messages":{"type":"boolean","default":true}}"""),
        Tool("respond_inbox_message", "Pass message_id + action_id OR mark_all_read.", """{"message_id":{"type":"string"},"action_id":{"type":"string"},"mark_all_read":{"type":"boolean","default":false},"expected_subject":{"type":"string"}}"""),
        Tool("get_active_conversation", "Current question and reply indices.", "{}"),
        Tool("respond_conversation", "reply requires option_index. Reuse returned conversation.", """{"expected_conversation_key":{"type":"string"},"action":{"type":"string","enum":["reply","delegate_assistant","end_talk"]},"option_index":{"type":"integer","minimum":0,"maximum":100},"gesture":{"type":"string"}}""", "action"),
        Tool("get_tactics", "Formation, instructions by phase or opposition.", """{"section":{"type":"string","enum":["overview","instructions","opposition"],"default":"overview"},"include_bench":{"type":"boolean","default":true},"scope":{"type":"string","enum":["team","players","all"],"default":"all"},"slot_index":{"type":"integer","minimum":0,"maximum":10},"phase":{"type":"string","enum":["ip","oop","both"],"default":"both"}}"""),
        Tool("propose_tactic_change", "set_starter requires slot_index 0-25, player_id AND exact player_name from get_squad. Roles/instructions 0-10.", """{"operation":{"type":"string","enum":["set_style","set_mentality","set_team_instruction","set_player_instruction","switch_slot","copy_slot","clear_slot","delete_file","set_starter","set_role","set_opposition","batch"]},"title":{"type":"string"},"rationale":{"type":"string"},"style":{"type":"string"},"mentality":{"type":"string"},"instruction_id":{"type":"integer"},"option_id":{"type":"integer"},"slot_index":{"type":"integer","minimum":0,"maximum":25},"slot":{"type":"integer","minimum":1,"maximum":3},"source_slot":{"type":"integer","minimum":1,"maximum":3},"target_slot":{"type":"integer","minimum":1,"maximum":3},"expected_current":{"type":"string"},"file_name":{"type":"string"},"changes":{"type":"array","minItems":1,"maxItems":30,"items":{"type":"object"}},"player_id":{"type":"integer","minimum":1},"player_name":{"type":"string","minLength":1},"role":{"type":"string"},"phase":{"type":"string","enum":["ip","oop"]},"op_action":{"type":"string","enum":["apply_advice","clear","set_player"]},"player":{"type":"string"},"field":{"type":"string","enum":["marking","pressing","tackling","foot"]},"value":{"type":"string"}}""", "operation", "title", "rationale"),
        Tool("propose_setup_wizard", "Create tactics or set pieces. Use a style preset (快速防反), set mentality (积极进取) separately. IP and OOP offer different formations. Preview may open page. Keep quick_pick=false to preserve players. Quick Pick requires an empty lineup and bench.", """{"target":{"type":"string","enum":["tactics","set_pieces"]},"style":{"type":"string"},"ip_formation":{"type":"string"},"oop_formation":{"type":"string"},"quick_pick":{"type":"boolean","default":false}}""", "target"),
        Tool("get_set_pieces_and_roles", "Read page or navigation hint.", """{"section":{"type":"string","enum":["routines","takers","penalties","captains"]},"kind":{"type":"string","enum":["corner","freekick","wide","deep","throw","all"]}}""", "section"),
        Tool("propose_set_pieces_and_roles", "Stage by section. takers need kind and side. move needs to_order.", """{"section":{"type":"string","enum":["routine","takers","penalties","captains"]},"operation":{"type":"string","enum":["set_delivery","set_aim","set_duty","move","add","remove","set_rule","set_captain","set_vice_captain","quick_pick_standins","add_standin","remove_standin","clear_standins"]},"title":{"type":"string"},"rationale":{"type":"string"},"kind":{"type":"string","enum":["corner","freekick","wide","deep","throw"]},"side":{"type":"string","enum":["right","left"]},"delivery":{"type":"string","enum":["in","out"]},"aim":{"type":"string"},"place":{"type":"string"},"duty":{"type":"string"},"otherwise":{"type":"string"},"rule":{"type":"string","enum":["allow_two_goals","change_already_taken","change_if_missed"]},"enabled":{"type":"boolean"},"player":{"type":"string"},"from_order":{"type":"integer","minimum":1,"maximum":20},"to_order":{"type":"integer","minimum":1,"maximum":20},"expected_current":{"type":"string"}}""", "section", "operation", "title", "rationale"),
        Tool("get_opponent_intel", "Opponent data. Reports may open pages.", """{"allow_navigation":{"type":"boolean"},"include_squad":{"type":"boolean","default":true},"include_recent_matches":{"type":"boolean","default":true},"include_report_page":{"type":"boolean","default":true},"include_inbox_reports":{"type":"boolean","default":true},"include_opposition_instructions":{"type":"boolean","default":false}}"""),
        Tool("get_match_day_flow", "Match phase, lineupIssues, actions and panels.", "{}"),
        Tool("control_match_flow", "Check lineupIssues. submit_team may first remove one injured sub. Review before retry.", """{"action":{"type":"string","enum":["quick_pick_lineup","submit_team","kick_off","pause","resume","proceed_stage","skip_replay","leave_match","set_playback","close_panel","reset_tweaks","dugout_advice"]},"pause_on_start":{"type":"boolean"},"confirm_changes":{"type":"boolean","default":true},"highlight_mode":{"type":"string","enum":["commentary_only","key","extended","comprehensive","full"]},"replays":{"type":"string","enum":["off","goals","all"]},"match_speed":{"type":"integer","minimum":0,"maximum":10},"between_highlights_speed":{"type":"integer","minimum":0,"maximum":5},"scope":{"type":"string","enum":["team","individual","all"],"default":"all"},"dugout_action":{"type":"string","enum":["apply","dismiss","dismiss_all"]},"card_index":{"type":"integer","minimum":0,"maximum":20}}""", "action"),
        Tool("get_live_match_state", "Live lineups, injuries, stats, subs, slots and tweaks.", "{}"),
        Tool("propose_match_substitution", "Use the live slot and an unused player from bench. Forced off: check injuredPlayers in tactics. Verify after close_panel.", """{"slot_index":{"type":"integer","minimum":0,"maximum":10},"off_player_id":{"type":"integer","minimum":1},"on_player_id":{"type":"integer","minimum":1},"rationale":{"type":"string"}}""", "slot_index", "off_player_id", "on_player_id", "rationale"),
        Tool("propose_match_tweak", "Player tweaks require scope=player, slot_index and player_id.", """{"scope":{"type":"string","enum":["team","player"],"default":"team"},"tweak_id":{"type":"string"},"rationale":{"type":"string"},"turn_off":{"type":"boolean","default":false},"slot_index":{"type":"integer","minimum":0,"maximum":10},"player_id":{"type":"integer","minimum":1}}""", "tweak_id", "rationale"),
        Tool("get_squad", "Page by nextOffset. Check rosterKey and squadTruncated.", """{"filter":{"type":"string","enum":["all","starters","bench","injured","expiring","youth","reserves","loan"],"default":"all"},"position":{"type":"string"},"offset":{"type":"integer","minimum":0,"default":0},"limit":{"type":"integer","minimum":1,"maximum":128},"include_development":{"type":"boolean","default":false}}"""),
        Tool("get_player_detail", "Profile by query or player_id. May open candidate.", """{"allow_navigation":{"type":"boolean"},"query":{"type":"string"},"player_id":{"type":"integer","minimum":1},"player_name":{"type":"string"}}"""),
        Tool("get_schedule_and_standings", "Fixtures, optional domestic league and other competition tables, last report.", """{"future_count":{"type":"integer","minimum":1,"maximum":20,"default":8},"include_last_match":{"type":"boolean","default":true},"include_league_table":{"type":"boolean","default":false},"include_competition_tables":{"type":"boolean","default":false}}"""),
        Tool("get_training", "Training. Traits may open a menu.", """{"allow_navigation":{"type":"boolean"},"section":{"type":"string","enum":["overview","week_styles","coaches","mentoring","traits"],"default":"overview"},"include_individual":{"type":"boolean","default":true},"player":{"type":"string"}}"""),
        Tool("propose_training_change", "week_style needs week_date and style. Individual targets use one ID or a list.", """{"operation":{"type":"string","enum":["week_style","team_session","team_intensity","individual_set","individual_clear","coach","mentoring","trait"]},"title":{"type":"string"},"rationale":{"type":"string"},"week_date":{"type":"string"},"style":{"type":"string"},"date":{"type":"string"},"slot_index":{"type":"integer","minimum":0,"maximum":10},"session_name":{"type":"string"},"condition_band":{"type":"integer","minimum":0,"maximum":4},"level":{"type":"integer","minimum":0,"maximum":3},"target_player_id":{"type":"integer","minimum":1},"target_player_ids":{"type":"array","minItems":1,"maxItems":30,"items":{"type":"integer","minimum":1}},"additional_focus":{"type":"string"},"position_role_focus":{"type":"string"},"phase":{"type":"string","enum":["ip","oop"]},"intensity_level":{"type":"integer","minimum":-1,"maximum":2},"part":{"type":"string","enum":["focus","role","oop","intensity"]},"sub_operation":{"type":"string","enum":["assign","unassign","auto_assign","clear_all","create","disband","learn","unlearn","cancel"]},"coach":{"type":"string"},"area":{"type":"string","enum":["att_tact","att_tech","def_tact","def_tech","poss_tact","poss_tech","gk","fitness","set_pieces"]},"expected_current":{"type":"string"},"player_1":{"type":"string"},"player_2":{"type":"string"},"player_3":{"type":"string"},"group_name":{"type":"string"},"player":{"type":"string"},"trait":{"type":"string"}}""", "operation", "title", "rationale"),
        Tool("move_player_squad", "Change squad or availability.", """{"operation":{"type":"string","enum":["promote_first_team","move_youth","move_reserves","available_youth","available_reserves"]},"player_id":{"type":"integer","minimum":1},"player_name":{"type":"string"}}""", "operation"),
        Tool("get_registration_and_numbers", "May scroll. scouting ranks visible candidates only.", """{"allow_navigation":{"type":"boolean"},"section":{"type":"string","enum":["registration","shirt_numbers","scouting"]}}""", "section"),
        Tool("propose_registration_and_numbers", "Draft then confirm. Comma-separated player_ids or assign player_id and number.", """{"expected_competition":{"type":"string"},"section":{"type":"string","enum":["registration","shirt_numbers"]},"operation":{"type":"string","enum":["register","unregister","auto_select","confirm","assign","auto_assign"]},"title":{"type":"string"},"rationale":{"type":"string"},"player_ids":{"type":"string"},"player_id":{"type":"integer","minimum":1},"number":{"type":"integer","minimum":1,"maximum":99}}""", "section", "operation", "title", "rationale"),
        Tool("search_database", "Players: use WBR/WBL, DC or ST. Repeat filters with offset=nextOffset even after an empty page. Staff: query, role and limit only. May navigate.", """{"allow_navigation":{"type":"boolean"},"entity":{"type":"string","enum":["players","staff"],"default":"players"},"query":{"type":"string"},"position":{"type":"string"},"offset":{"type":"integer","minimum":0,"maximum":2147483647},"role":{"type":"string"},"min_age":{"type":"integer","minimum":15,"maximum":50},"max_age":{"type":"integer","minimum":15,"maximum":50},"max_value":{"type":"integer","minimum":0},"transfer_listed":{"type":"boolean"},"loan_listed":{"type":"boolean"},"expiring_contract":{"type":"boolean"},"free_agent":{"type":"boolean"},"limit":{"type":"integer","minimum":1,"maximum":50,"default":25}}"""),
        Tool("manage_shortlist_and_scouting", "Manage shortlists and scouting. For get_scout_report, restore the original recruitment filters and page, verify club, then use player_id and exact player_name. A missing grade does not justify repeat scouting.", """{"operation":{"type":"string","enum":["list_shortlist","add_shortlist","remove_shortlist","scout_player","get_scout_report"]},"player_id":{"type":"integer","minimum":1},"player_name":{"type":"string"}}""", "operation"),
        Tool("get_transfers_and_contracts", "Offers or negotiation. May navigate.", """{"allow_navigation":{"type":"boolean"},"section":{"type":"string","enum":["offers","contract_negotiation"]},"player":{"type":"string"}}""", "section"),
        Tool("propose_transfer_action", "Buy/borrow: section=bid, bid_type, no operation. List/sell: section=player_status, operation=transfer_list or offer_to_clubs, no bid_type or fee. For respond_offer use the current row and action. For ta:p…:r… pass full playerName as expected_player.", """{"section":{"type":"string","enum":["bid","respond_offer","player_status"]},"title":{"type":"string"},"rationale":{"type":"string"},"player_id":{"type":"integer","minimum":1},"player_name":{"type":"string"},"bid_type":{"type":"string","enum":["transfer","loan"]},"fee":{"type":"integer","minimum":0},"wage_percent":{"type":"integer","minimum":0,"maximum":100},"clauses":{"type":"string"},"offer_id":{"type":"string"},"operation":{"type":"string","enum":["accept","reject","stall","negotiate","withdraw","transfer_list","unlist","loan_list","offer_to_clubs","recall_loan","terminate_loan","release_free","mutual_termination"]},"expected_player":{"type":"string"},"asking_price":{"type":"integer","minimum":0},"expected_current":{"type":"string"}}""", "section", "title", "rationale"),
        Tool("propose_contract_offer", "start_free_agent needs player_id and player_name. For staff terms use staff_id, staff_name and role from contract_negotiation.", """{"operation":{"type":"string","enum":["start_renewal","start_free_agent","ask_agent","set_promises","submit_offer","finalize","walk_away"]},"title":{"type":"string"},"rationale":{"type":"string"},"staff_id":{"type":"integer","minimum":1},"staff_name":{"type":"string"},"role":{"type":"string"},"player_id":{"type":"integer","minimum":1},"player_name":{"type":"string"},"wage":{"type":"integer","minimum":0},"length_years":{"type":"integer","minimum":1,"maximum":8},"playing_time":{"type":"string"}}""", "operation", "title", "rationale"),
        Tool("get_club_management", "Club, jobs and board. May navigate. Job Centre reads native job indices. Check rowsComplete before ruling out vacancies.", """{"allow_navigation":{"type":"boolean"},"section":{"type":"string","enum":["finances_and_staff","responsibilities","board_and_vision","confidence","job_centre"]},"view":{"type":"string","enum":["vacancies","security"],"default":"vacancies"},"search":{"type":"string"}}""", "section"),
        Tool("propose_club_management", "Stage staff, board, player or career action. Use a positive staff_id from a full-name search. Hire/renew opens talks only. Read contract_negotiation next.", """{"staff_id":{"type":"integer","minimum":1},"section":{"type":"string","enum":["responsibility","staff","board","interaction","career"]},"title":{"type":"string"},"rationale":{"type":"string"},"duty":{"type":"string"},"assignee":{"type":"string"},"operation":{"type":"string","enum":["hire","renew","terminate","place_advert","praise_training","criticise_training","praise_form","criticise_form","praise_conduct","warn_player","discipline_player","hold_team_meeting","apply_job","apply_all_jobs","declare_interest","withdraw_application","resign_club","resign_nation"]},"staff_name":{"type":"string"},"role":{"type":"string"},"expected_current":{"type":"string"},"category":{"type":"string"},"request":{"type":"string"},"player_id":{"type":"integer","minimum":1},"player_name":{"type":"string"},"club_name":{"type":"string"},"job_index":{"type":"integer","minimum":0}}""", "section", "title", "rationale"),
        Tool("get_ige", "Official editor. Check targetTitle and activeTabs. For staff hidden_profile use target_id and exact full target_name from staff search. A failed or empty staff read returns ok=false. Player hidden_profile needs query. Use exact field labels.", """{"allow_navigation":{"type":"boolean"},"mode":{"type":"string","enum":["panel","hidden_profile"]},"target_type":{"type":"string","enum":["current","club","player","staff"],"default":"current"},"target_id":{"type":"integer","minimum":1},"target_name":{"type":"string"},"tab":{"type":"string"},"open_panel":{"type":"boolean","default":true},"query":{"type":"string"},"player_name":{"type":"string"}}""", "mode"),
        Tool("propose_ige", "Stage an official editor change on one verified target. Use exact tab and field_name from get_ige, including separate reputation values.", """{"mode":{"type":"string","enum":["edit","quick_action"]},"title":{"type":"string"},"rationale":{"type":"string"},"target_type":{"type":"string","enum":["current","club","player","staff"],"default":"current"},"target_id":{"type":"integer","minimum":1},"target_name":{"type":"string"},"tab":{"type":"string"},"operation":{"type":"string","enum":["set_field","toggle","select_option","click_action","close_panel"]},"field_name":{"type":"string"},"value":{"type":"string"},"action":{"type":"string","enum":["heal_player","heal_all_squad","remove_ban","set_ca_pa","set_finances","set_facilities","toggle_unsackable","move_player_to_club","max_morale_and_familiarity"]},"player_id":{"type":"integer","minimum":1},"player_name":{"type":"string"},"ca":{"type":"integer","minimum":1,"maximum":200},"pa":{"type":"integer","minimum":1,"maximum":200},"bank_balance":{"type":"integer"},"transfer_budget":{"type":"integer"},"wage_budget":{"type":"integer"},"training_facilities":{"type":"integer","minimum":1,"maximum":20},"youth_facilities":{"type":"integer","minimum":1,"maximum":20},"youth_recruitment":{"type":"integer","minimum":1,"maximum":20},"club_name":{"type":"string"},"enabled":{"type":"boolean"}}""", "mode", "title", "rationale"),
        Tool("propose_batch", "Up to 30 ordered proposals, no nesting. At most one respond_offer. Refresh offers after every reply because rows move. Stops on failure.", """{"title":{"type":"string"},"rationale":{"type":"string"},"items":{"type":"array","minItems":1,"maxItems":30,"items":{"type":"object","required":["tool","arguments"],"additionalProperties":false,"properties":{"tool":{"type":"string"},"arguments":{"type":"object"}}}}}""", "title", "rationale", "items")
    });

    private static readonly Dictionary<string, LlmToolDefinition> ByName =
        McpCoreDefinitions.ToDictionary(tool => tool.Name);

    private static readonly Dictionary<string, HashSet<string>> RegistryProperties =
        AgentToolRegistry.Tools.ToDictionary(tool => tool.Name, tool => SchemaProperties(tool.ParametersJsonSchema));

    public static bool TryGetDefinition(string name, out LlmToolDefinition definition) =>
        ByName.TryGetValue(name, out definition!);

    public static bool IsConsolidatedProposal(string name) =>
        name is "propose_tactic_change" or "propose_setup_wizard" or "propose_set_pieces_and_roles" or
            "propose_match_substitution" or "propose_match_tweak" or "propose_training_change" or
            "propose_registration_and_numbers" or "propose_transfer_action" or "propose_contract_offer" or
            "propose_club_management" or "propose_ige" or "propose_batch";

    public static bool IsConsolidatedDirectAction(string name) =>
        name is "control_match_flow" or "advance_game" or "respond_dialog" or "respond_inbox_message" or
            "respond_conversation" or "manage_save_game" or "manage_shortlist_and_scouting" or "move_player_squad";

    public static bool AllowsUnloadedSave(string name) =>
        name is "get_game_flow_state" or "respond_dialog" or "manage_save_game";

    /// <summary>Maps a consolidated tool call onto the exact registry tool and arguments it stands for.</summary>
    public static (string TargetTool, JsonElement TargetArgs) Resolve(string toolName, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object) arguments = JsonSerializer.SerializeToElement(new { });
        return toolName switch
        {
            "get_inbox" => ResolveInbox(arguments),
            "get_tactics" => ResolveTactics(arguments),
            "propose_tactic_change" => ResolveTacticChange(arguments),
            "get_set_pieces_and_roles" => ResolveSetPieceRead(arguments),
            "propose_set_pieces_and_roles" => ResolveSetPieceWrite(arguments),
            "control_match_flow" => ResolveMatchFlow(arguments),
            "propose_match_tweak" => ResolveMatchTweak(arguments),
            "get_training" => ResolveTrainingRead(arguments),
            "propose_training_change" => ResolveTrainingWrite(arguments),
            "get_registration_and_numbers" => Text(arguments, "section") switch
            {
                "scouting" => ("get_scouting_and_registration", Project("get_scouting_and_registration", arguments)),
                "shirt_numbers" => ("get_shirt_numbers", Project("get_shirt_numbers", arguments)),
                _ => ("get_squad_registration", Project("get_squad_registration", arguments))
            },
            "propose_registration_and_numbers" => Text(arguments, "section") switch
            {
                "shirt_numbers" => ("propose_shirt_numbers", Project("propose_shirt_numbers", arguments)),
                _ => ("propose_squad_registration", Project("propose_squad_registration", arguments))
            },
            "search_database" => Text(arguments, "entity") == "staff"
                ? ("search_staff", Project("search_staff", arguments))
                : ("search_players", Project("search_players", arguments)),
            "get_transfers_and_contracts" => Text(arguments, "section") switch
            {
                "contract_negotiation" => ("get_contract_negotiation", Project("get_contract_negotiation", arguments)),
                _ => ("get_transfer_offers", Project("get_transfer_offers", arguments))
            },
            "propose_transfer_action" => ResolveTransferAction(arguments),
            "get_club_management" => ResolveClubRead(arguments),
            "propose_club_management" => ResolveClubWrite(arguments),
            "get_ige" when Text(arguments, "mode") == "hidden_profile" => ResolveHiddenProfile(arguments),
            "get_ige" => ("get_ige_panel_state", Project("get_ige_panel_state", arguments)),
            "propose_ige" => Text(arguments, "mode") == "quick_action"
                ? ("propose_ige_quick_action", Project("propose_ige_quick_action", arguments))
                : ("propose_ige_edit", Project("propose_ige_edit", arguments)),
            _ => (toolName, arguments)
        };
    }

    private static (string, JsonElement) ResolveInbox(JsonElement arguments)
    {
        switch (Text(arguments, "mode") ?? "list")
        {
            case "alerts":
                return ("get_inbox_and_alerts", Project("get_inbox_and_alerts", arguments));
            case "message":
                if (Text(arguments, "message_id") is null) throw new ArgumentException("Missing message_id for mode=message.");
                return ("get_inbox_message", Project("get_inbox_message", arguments));
            default:
                return ("list_inbox_messages", Project("list_inbox_messages", arguments));
        }
    }

    private static (string, JsonElement) ResolveTactics(JsonElement arguments) => Text(arguments, "section") switch
    {
        "instructions" => ("get_tactic_instructions", Project("get_tactic_instructions", arguments)),
        "opposition" => ("get_opposition_instructions", Project("get_opposition_instructions", arguments)),
        _ => ("get_tactics", Project("get_tactics", arguments))
    };

    private static (string, JsonElement) ResolveTacticChange(JsonElement arguments)
    {
        var operation = Text(arguments, "operation") ?? throw new ArgumentException("Missing operation.");
        switch (operation)
        {
            case "set_starter":
                var selection = new Dictionary<string, JsonElement> { ["slotIndex"] = Require(arguments, "slot_index") };
                CopyInto(arguments, selection, "player_name", "playerName");
                return ("propose_squad_or_training_action", SquadAction(arguments, "ApplyPreMatchLineupSlot", selection));
            case "set_role":
                return ("propose_squad_or_training_action", SquadAction(arguments, "ApplyPreMatchRole",
                    new Dictionary<string, JsonElement>
                    {
                        ["slotIndex"] = Require(arguments, "slot_index"),
                        ["role"] = Str(RequireText(arguments, "role")),
                        ["phase"] = Str(Text(arguments, "phase") ?? "ip")
                    }));
            case "set_opposition":
                var opposition = ProjectBag("propose_opposition_instructions_change", arguments);
                opposition["operation"] = Str(RequireText(arguments, "op_action"));
                return ("propose_opposition_instructions_change", Done(opposition));
            case "batch":
                if (!arguments.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array)
                    throw new ArgumentException("Missing changes.");
                var escalated = changes.EnumerateArray().Any(change =>
                    Text(change, "operation") is "set_starter" or "set_role" or "set_opposition");
                if (!escalated) return ("propose_tactic_change", Project("propose_tactic_change", arguments));
                var title = RequireText(arguments, "title");
                var rationale = RequireText(arguments, "rationale");
                var items = new List<object>();
                var index = 1;
                foreach (var change in changes.EnumerateArray())
                {
                    var (tool, itemArguments) = ResolveTacticChange(WithProposalText(change, $"{title} [{index++}]", rationale));
                    items.Add(new { tool, arguments = itemArguments });
                }
                var bag = ProposalBase(arguments);
                bag["items"] = JsonSerializer.SerializeToElement(items);
                return ("propose_batch", Done(bag));
            default:
                return ("propose_tactic_change", Project("propose_tactic_change", arguments));
        }
    }

    private static (string, JsonElement) ResolveSetPieceRead(JsonElement arguments) => Text(arguments, "section") switch
    {
        "takers" => ("get_set_piece_takers", Project("get_set_piece_takers", arguments)),
        "penalties" => ("get_penalties", Project("get_penalties", arguments)),
        "captains" => ("get_captains", Project("get_captains", arguments)),
        _ => ("get_set_pieces", Project("get_set_pieces", arguments))
    };

    private static (string, JsonElement) ResolveSetPieceWrite(JsonElement arguments) => Text(arguments, "section") switch
    {
        "takers" => ("propose_set_piece_takers_change", Project("propose_set_piece_takers_change", arguments)),
        "penalties" => ("propose_penalties_change", Project("propose_penalties_change", arguments)),
        "captains" => ("propose_captains_change", Project("propose_captains_change", arguments)),
        _ => ("propose_set_piece_change", Project("propose_set_piece_change", arguments))
    };

    private static (string, JsonElement) ResolveMatchFlow(JsonElement arguments)
    {
        switch (Text(arguments, "action"))
        {
            case "reset_tweaks":
                return ("reset_match_tweaks", Project("reset_match_tweaks", arguments));
            case "dugout_advice":
                var dugout = ProjectBag("handle_dugout_advice", arguments);
                dugout["action"] = Str(RequireText(arguments, "dugout_action"));
                return ("handle_dugout_advice", Done(dugout));
            default:
                return ("control_match_flow", Project("control_match_flow", arguments));
        }
    }

    private static (string, JsonElement) ResolveMatchTweak(JsonElement arguments) =>
        Text(arguments, "scope") == "player"
            ? ("propose_player_tweak", Project("propose_player_tweak", arguments))
            : ("propose_live_tweak", Project("propose_live_tweak", arguments));

    private static (string, JsonElement) ResolveTrainingRead(JsonElement arguments) => Text(arguments, "section") switch
    {
        "week_styles" => ("get_training_week_styles", Project("get_training_week_styles", arguments)),
        "coaches" => ("get_coach_assignments", Project("get_coach_assignments", arguments)),
        "mentoring" => ("get_mentoring_groups", Project("get_mentoring_groups", arguments)),
        "traits" => ("get_player_traits", Project("get_player_traits", arguments)),
        _ => ("get_training_overview", Project("get_training_overview", arguments))
    };

    private static (string, JsonElement) ResolveTrainingWrite(JsonElement arguments)
    {
        switch (Text(arguments, "operation"))
        {
            case "week_style":
                return ("propose_training_week_style", Project("propose_training_week_style", arguments));
            case "team_session":
                return ("propose_squad_or_training_action", SquadAction(arguments, "ApplyTeamTrainingSession",
                    new Dictionary<string, JsonElement>
                    {
                        ["date"] = Str(RequireText(arguments, "date")),
                        ["slotIndex"] = Require(arguments, "slot_index"),
                        ["sessionName"] = Str(RequireText(arguments, "session_name"))
                    }));
            case "team_intensity":
                return ("propose_squad_or_training_action", SquadAction(arguments, "ApplyTeamTrainingIntensity",
                    new Dictionary<string, JsonElement>
                    {
                        ["conditionBand"] = Require(arguments, "condition_band"),
                        ["level"] = Require(arguments, "level")
                    }));
            case "individual_set":
                var focus = new Dictionary<string, JsonElement>();
                Copy(arguments, focus, "additional_focus", "additionalFocus");
                Copy(arguments, focus, "position_role_focus", "positionRoleFocus");
                Copy(arguments, focus, "phase", "phase");
                Copy(arguments, focus, "intensity_level", "intensityLevel");
                return ("propose_squad_or_training_action", SquadAction(arguments, "ApplyIndividualTraining", focus, true));
            case "individual_clear":
                return ("propose_squad_or_training_action", SquadAction(arguments, "ClearIndividualTraining",
                    new Dictionary<string, JsonElement> { ["part"] = Str(RequireText(arguments, "part")) }, true));
            case "coach":
                var coach = ProjectBag("propose_coach_assignments_change", arguments);
                coach["operation"] = Str(RequireText(arguments, "sub_operation"));
                return ("propose_coach_assignments_change", Done(coach));
            case "mentoring":
                var mentoring = ProjectBag("propose_mentoring_change", arguments);
                mentoring["operation"] = Str(RequireText(arguments, "sub_operation"));
                return ("propose_mentoring_change", Done(mentoring));
            case "trait":
                var trait = ProjectBag("propose_player_trait_change", arguments);
                trait["operation"] = Str(RequireText(arguments, "sub_operation"));
                return ("propose_player_trait_change", Done(trait));
            default:
                throw new ArgumentException("Unsupported training operation.");
        }
    }

    private static (string, JsonElement) ResolveTransferAction(JsonElement arguments)
    {
        // Project drops fields outside the target schema. Never let it turn a listing into a purchase.
        var section = RequireText(arguments, "section");
        var operation = Text(arguments, "operation");
        if (operation is not null)
        {
            var required = operation switch
            {
                "accept" or "reject" or "stall" or "negotiate" or "withdraw" => "respond_offer",
                "transfer_list" or "unlist" or "loan_list" or "offer_to_clubs" or "recall_loan" or
                    "terminate_loan" or "release_free" or "mutual_termination" => "player_status",
                _ => throw new ArgumentException("Unknown transfer operation.")
            };
            if (section != required)
                throw new ArgumentException($"{operation} requires section={required}. Omit bid_type. " +
                    (required == "player_status" ? "Omit fee. Use asking_price only with offer_to_clubs." : "Use the current offer_id."));
        }
        else if (section == "player_status")
            throw new ArgumentException("section=player_status requires operation, e.g. transfer_list or offer_to_clubs. Read get_transfers_and_contracts for enquiries.");

        var target = section switch
        {
            "bid" => "propose_transfer_or_loan_bid",
            "respond_offer" => "propose_transfer_offer_response",
            "player_status" => "propose_player_transfer_status",
            _ => throw new ArgumentException("Unknown transfer section.")
        };
        foreach (var field in arguments.EnumerateObject())
        {
            if (field.Name == "section" || section == "player_status" && field.Name == "player_name")
                continue;
            if (!RegistryProperties[target].Contains(field.Name))
                throw new ArgumentException($"{field.Name} is not applicable to section={section}.");
        }
        if (operation != "offer_to_clubs" && arguments.TryGetProperty("asking_price", out _))
            throw new ArgumentException("asking_price requires section=player_status and operation=offer_to_clubs.");

        var projected = ProjectBag(target, arguments);
        if (section == "player_status" && Text(arguments, "player_name") is { } name)
        {
            if (string.IsNullOrWhiteSpace(name) || Text(arguments, "expected_current") is { } expected &&
                !name.Trim().Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Provide the same exact player name in player_name and expected_current.");
            // An explicit expected_current is still mandatory for contract termination.
            if (operation is not ("release_free" or "mutual_termination"))
                projected["expected_current"] = Str(name.Trim());
        }
        return (target, Done(projected));
    }

    private static (string, JsonElement) ResolveClubRead(JsonElement arguments) => Text(arguments, "section") switch
    {
        "responsibilities" => ("get_staff_responsibilities", Project("get_staff_responsibilities", arguments)),
        "confidence" => ("get_club_confidence", Project("get_club_confidence", arguments)),
        "board_and_vision" => ("get_board_and_vision", Project("get_board_and_vision", arguments)),
        "job_centre" => ("get_job_centre", Project("get_job_centre", arguments)),
        _ => ("get_staff_and_finances", Project("get_staff_and_finances", arguments))
    };

    private static (string, JsonElement) ResolveClubWrite(JsonElement arguments) => Text(arguments, "section") switch
    {
        "staff" => ("propose_staff_action", Project("propose_staff_action", arguments)),
        "board" => ("propose_board_request", Project("propose_board_request", arguments)),
        "interaction" => ("propose_player_interaction", Project("propose_player_interaction", arguments)),
        "career" => ("propose_manager_career_action", Project("propose_manager_career_action", arguments)),
        _ => ("propose_staff_responsibility", Project("propose_staff_responsibility", arguments))
    };

    private static JsonElement SquadAction(JsonElement arguments, string actionKind,
        Dictionary<string, JsonElement> parameters, bool withPlayerTargets = false)
    {
        var bag = ProposalBase(arguments);
        bag["action_kind"] = Str(actionKind);
        bag["parameters"] = JsonSerializer.SerializeToElement(parameters);
        if (withPlayerTargets)
        {
            CopyInto(arguments, bag, "target_player_id", "target_player_id");
            CopyInto(arguments, bag, "target_player_ids", "target_player_ids");
        }
        else
        {
            CopyInto(arguments, bag, "player_id", "target_player_id");
        }
        return Done(bag);
    }

    private static (string, JsonElement) ResolveHiddenProfile(JsonElement args)
    {
        var staff = Text(args, "target_type") == "staff";
        if (Text(args, "target_type") == "club" || staff && !string.IsNullOrWhiteSpace(Text(args, "player_name")))
            throw new ArgumentException("Choose either a player or a staff member for hidden_profile.");

        // Resolve both aliases before projection. Otherwise target_id disappears on a player
        // lookup, and a numeric query can overwrite a different staff ID.
        int? id = args.TryGetProperty("target_id", out var target) ? target.GetInt32() : null;
        var query = Text(args, "query")?.Trim();
        if (int.TryParse(query, out var queryId))
        {
            if (queryId <= 0 || id != null && id != queryId)
                throw new ArgumentException("A numeric query must be positive and agree with target_id.");
            id = queryId;
            query = null;
        }
        var names = new[] { query, Text(args, "target_name"), Text(args, "player_name") }
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length > 1) throw new ArgumentException("The supplied names must refer to one person.");
        var name = names.SingleOrDefault();
        if (staff)
        {
            var fields = ProjectBag("get_ige_panel_state", args);
            if (id.HasValue) fields["target_id"] = JsonSerializer.SerializeToElement(id.Value);
            if (name != null) fields["target_name"] = Str(name);
            fields["tab"] = Str("隐藏属性");
            return ("get_ige_panel_state", Done(fields));
        }
        var player = new Dictionary<string, JsonElement>
        {
            ["query"] = Str(id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? name ??
                throw new ArgumentException("Supply the player name or ID for hidden_profile."))
        };
        if (id.HasValue && name != null) player["player_name"] = Str(name);
        return ("get_ige_player_hidden_profile", Done(player));
    }

    private static Dictionary<string, JsonElement> ProposalBase(JsonElement arguments) => new()
    {
        ["title"] = Str(RequireText(arguments, "title")),
        ["rationale"] = Str(RequireText(arguments, "rationale"))
    };

    internal static JsonElement WithProposalText(JsonElement change, string title, string rationale)
    {
        var bag = new Dictionary<string, JsonElement>();
        if (change.ValueKind == JsonValueKind.Object)
            foreach (var property in change.EnumerateObject()) bag[property.Name] = property.Value.Clone();
        if (!bag.ContainsKey("title")) bag["title"] = Str(title);
        if (!bag.ContainsKey("rationale")) bag["rationale"] = Str(rationale);
        return Done(bag);
    }

    // A merged proposal may consume a selector or rename a field. Everything else must
    // reach the registry, especially IDs and expected values supplied as safeguards.
    private static JsonElement Project(string targetTool, JsonElement arguments) => Done(ProjectBag(targetTool, arguments));

    private static Dictionary<string, JsonElement> ProjectBag(string targetTool, JsonElement arguments)
    {
        var allowed = RegistryProperties.TryGetValue(targetTool, out var names)
            ? names
            : throw new ArgumentException($"Unknown FM27 tool: {targetTool}.");
        var bag = new Dictionary<string, JsonElement>();
        foreach (var property in arguments.EnumerateObject())
        {
            if (allowed.Contains(property.Name)) bag[property.Name] = property.Value.Clone();
            else if (targetTool.StartsWith("propose_", StringComparison.Ordinal) && !Consumed(property.Name))
                throw new ArgumentException($"{property.Name} is not applicable to the selected operation ({targetTool}).");
        }
        return bag;

        bool Consumed(string field) => field switch
        {
            "section" => true,
            "operation" => targetTool == "propose_training_week_style",
            "scope" => targetTool is "propose_player_tweak" or "propose_live_tweak",
            "mode" => targetTool is "propose_ige_edit" or "propose_ige_quick_action",
            "op_action" => targetTool == "propose_opposition_instructions_change",
            "sub_operation" => targetTool is "propose_coach_assignments_change" or "propose_mentoring_change" or "propose_player_trait_change",
            "player_name" => targetTool == "propose_player_transfer_status",
            _ => false
        };
    }

    private static JsonElement Done(object bag) => JsonSerializer.SerializeToElement(bag);

    private static void Copy(JsonElement source, Dictionary<string, JsonElement> target, string from, string to)
    {
        if (source.TryGetProperty(from, out var value) && value.ValueKind != JsonValueKind.Null) target[to] = value.Clone();
    }

    private static void CopyInto(JsonElement source, Dictionary<string, JsonElement> target, string from, string to) =>
        Copy(source, target, from, to);

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string RequireText(JsonElement element, string name) =>
        Text(element, name) ?? throw new ArgumentException($"Missing {name}.");

    private static JsonElement Require(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind != JsonValueKind.Null ? value.Clone() : throw new ArgumentException($"Missing {name}.");

    private static JsonElement Str(string value) => JsonSerializer.SerializeToElement(value);

    private static HashSet<string> SchemaProperties(string schemaJson)
    {
        using var document = JsonDocument.Parse(schemaJson);
        var properties = document.RootElement.GetProperty("properties");
        return properties.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
    }

    private static LlmToolDefinition Tool(string name, string description, string properties = "{}", params string[] required) =>
        new(name, description, JsonSerializer.Serialize(new
        {
            type = "object",
            properties = JsonSerializer.Deserialize<JsonElement>(properties),
            required,
            additionalProperties = false
        }));
}
