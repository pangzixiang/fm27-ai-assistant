using System.Globalization;
using System.Text.Json;

namespace Fm27AiAssistant.Core.Agent;

/// <summary>Cross-field checks run before projection discards fields or a request can touch the game.</summary>
internal static class McpArgumentRules
{
    internal static void Check(string tool, JsonElement args)
    {
        bool Has(string key) => args.TryGetProperty(key, out var v) &&
            (v.ValueKind != JsonValueKind.String || !string.IsNullOrWhiteSpace(v.GetString()));
        string? Text(string key) => Has(key) ? args.GetProperty(key).GetString() : null;
        void Need(params string[] keys)
        {
            foreach (var key in keys)
                if (!Has(key)) throw new ArgumentException($"{tool} requires {key}.");
        }
        void Reject(params string[] keys)
        {
            foreach (var key in keys)
                if (Has(key)) throw new ArgumentException($"{key} is not applicable to this {tool} operation.");
        }
        void Date(string key)
        {
            Need(key);
            if (!DateOnly.TryParseExact(Text(key), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new ArgumentException($"{key} must be a calendar date (yyyy-MM-dd).");
        }
        var op = Text("operation");
        var section = Text("section");
        void Only(params string[] keys)
        {
            foreach (var field in args.EnumerateObject())
                if (field.Name is not ("operation" or "title" or "rationale") && !keys.Contains(field.Name))
                    throw new ArgumentException($"{field.Name} is not applicable to {tool} operation={op}.");
        }
        switch (tool)
        {
            case "get_player_detail":
                if (!Has("query") && !Has("player_id") && !Has("player_name"))
                    throw new ArgumentException("Provide query, player_id or player_name.");
                if (Text("query")?.Trim() is { Length: > 0 } query)
                {
                    if (int.TryParse(query, out var queryId))
                    {
                        if (queryId <= 0 || Has("player_id") && args.GetProperty("player_id").GetInt32() != queryId)
                            throw new ArgumentException("A numeric query must be positive and agree with player_id.");
                    }
                    else if (Text("player_name") is { } name && !query.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("The name in query must match player_name.");
                }
                break;
            case "advance_game":
                if (Text("mode") == "until_date") Date("target_date");
                else Reject("target_date");
                break;
            case "respond_conversation":
                if (Text("action") == "reply") Need("option_index");
                else Reject("option_index", "gesture");
                break;
            case "respond_dialog":
                if (Text("action") == "button_label") Need("button_label");
                else Reject("button_label");
                break;
            case "respond_inbox_message":
                if (Has("mark_all_read") && args.GetProperty("mark_all_read").GetBoolean())
                    Reject("message_id", "action_id", "expected_subject");
                else Need("message_id", "action_id");
                break;
            case "manage_save_game":
                if (op is "load" or "save_as") Need("save_name");
                else Reject("save_name");
                break;
            case "navigate_to_screen" when Text("screen") == "player_training":
                Need("player");
                break;
            case "control_match_flow":
                var action = Text("action");
                if (action == "dugout_advice")
                {
                    Need("dugout_action");
                    if (Text("dugout_action") == "dismiss_all") Reject("card_index");
                }
                else Reject("dugout_action", "card_index");
                // Some clients send schema defaults even on unrelated match actions.
                if (action != "reset_tweaks" && Text("scope") != "all") Reject("scope");
                if (action != "close_panel" && Has("confirm_changes") && !args.GetProperty("confirm_changes").GetBoolean())
                    throw new ArgumentException("confirm_changes=false requires action=close_panel.");
                if (action != "set_playback") Reject("highlight_mode", "replays", "match_speed", "between_highlights_speed");
                break;
            case "propose_match_substitution":
                if (args.GetProperty("off_player_id").GetInt32() == args.GetProperty("on_player_id").GetInt32())
                    throw new ArgumentException("off_player_id and on_player_id must be different.");
                break;
            case "propose_match_tweak":
                if (Text("scope") == "player") Need("player_id", "slot_index");
                else if (Has("player_id") || Has("slot_index"))
                    throw new ArgumentException("player_id and slot_index require explicit scope=player.");
                break;
            case "propose_tactic_change" when op == "set_opposition":
            case "propose_opposition_instructions_change":
                var opposition = tool == "propose_tactic_change" ? Text("op_action") : op;
                if (opposition is null) Need("op_action");
                if (opposition == "set_player") Need("player", "field", "value");
                else Reject("player", "field", "value");
                if (opposition == "clear") Need("expected_current");
                break;
            case "propose_tactic_change":
                if (op == "set_starter") Only("slot_index", "player_id", "player_name");
                if (op == "set_role") Only("slot_index", "player_id", "role", "phase");
                if (op is "set_role" or "set_player_instruction" or "set_starter")
                {
                    Need("slot_index");
                    if (op != "set_starter" && args.GetProperty("slot_index").GetInt32() > 10)
                        throw new ArgumentException($"{op} requires slot_index 0-10.");
                    if (op == "set_starter") Need("player_id", "player_name");
                    if (op == "set_role") Need("role", "player_id");
                    if (op == "set_player_instruction") Need("instruction_id", "option_id");
                }
                if (op == "set_team_instruction") Need("instruction_id", "option_id");
                if (op == "set_mentality") Need("mentality");
                if (op == "set_style") Need("style");
                if (op == "switch_slot") Need("slot");
                if (op == "copy_slot")
                {
                    Need("source_slot", "target_slot");
                    if (args.GetProperty("source_slot").GetInt32() == args.GetProperty("target_slot").GetInt32())
                        throw new ArgumentException("source_slot and target_slot must be different.");
                }
                if (op == "clear_slot") Need("slot", "expected_current");
                if (op == "delete_file") Need("file_name");
                if (op == "batch")
                {
                    Only("changes");
                    Need("changes");
                    var index = 0;
                    foreach (var change in args.GetProperty("changes").EnumerateArray())
                    {
                        index++;
                        if (!change.TryGetProperty("operation", out var operation) ||
                            operation.ValueKind != JsonValueKind.String || operation.GetString() == "batch")
                            throw new ArgumentException($"Change {index} requires a non-batch operation.");
                        var item = McpToolConsolidation.WithProposalText(change, Text("title")!, Text("rationale")!);
                        try { GameToolCatalog.ValidateCall(tool, item); }
                        catch (ArgumentException ex) { throw new ArgumentException($"Change {index}: {ex.Message}", ex); }
                    }
                }
                break;
            case "propose_training_change" when op == "mentoring":
            case "propose_mentoring_change":
                var mentoring = tool == "propose_training_change" ? Text("sub_operation") : op;
                switch (mentoring)
                {
                    case "create":
                        Need("player_1", "player_2", "player_3");
                        Reject("expected_current");
                        if (MentoringPlayers(args).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3)
                            throw new ArgumentException("Choose three distinct players for a mentoring group.");
                        break;
                    case "disband":
                        Need("expected_current");
                        Reject("player_1", "player_2", "player_3");
                        if (Text("group_name") is { } name &&
                            !name.Trim().Equals(Text("expected_current")!.Trim(), StringComparison.OrdinalIgnoreCase))
                            throw new ArgumentException("group_name must match expected_current for disband.");
                        break;
                    case "auto_assign":
                        Reject("player_1", "player_2", "player_3", "group_name", "expected_current");
                        break;
                    default: throw new ArgumentException("Mentoring requires sub_operation=create, disband or auto_assign.");
                }
                break;
            case "propose_training_change" when op == "coach":
            case "propose_coach_assignments_change":
                var coach = tool == "propose_training_change" ? Text("sub_operation") : op;
                if (coach is "assign" or "unassign") Need("coach", "area");
                else Reject("coach", "area");
                if (coach == "clear_all") Need("expected_current");
                break;
            case "propose_training_change" when op == "trait":
            case "propose_player_trait_change":
                Need("player");
                var trait = tool == "propose_training_change" ? Text("sub_operation") : op;
                if (trait == "cancel") Need("expected_current");
                if (trait is "learn" or "unlearn") Need("trait");
                break;
            case "propose_training_week_style":
            case "propose_training_change":
                if (op == "week_style" || tool == "propose_training_week_style") { Date("week_date"); Need("style"); }
                if (op == "team_session")
                {
                    Only("date", "slot_index", "session_name");
                    Date("date");
                    Need("slot_index", "session_name");
                }
                if (op == "team_intensity")
                {
                    Only("condition_band", "level");
                    Need("condition_band", "level");
                }
                if (op is "individual_set" or "individual_clear")
                {
                    if (Has("target_player_id") == Has("target_player_ids"))
                        throw new ArgumentException("Specify exactly one of target_player_id and target_player_ids.");
                    if (Has("target_player_ids"))
                    {
                        var ids = args.GetProperty("target_player_ids");
                        if (ids.EnumerateArray().Select(id => id.GetInt32()).Distinct().Count() != ids.GetArrayLength())
                            throw new ArgumentException("target_player_ids must contain distinct players.");
                    }
                    if (op == "individual_clear")
                    {
                        Only("target_player_id", "target_player_ids", "part");
                        Need("part");
                    }
                    else
                    {
                        Only("target_player_id", "target_player_ids", "additional_focus", "position_role_focus", "intensity_level", "phase", "part");
                        if (new[] { "additional_focus", "position_role_focus", "intensity_level" }.Count(Has) != 1)
                            throw new ArgumentException("Specify exactly one of additional_focus, position_role_focus or intensity_level.");
                        if (!Has("position_role_focus")) Reject("phase");
                        var part = Has("intensity_level") ? "intensity" : Has("additional_focus") ? "focus" :
                            Text("phase") == "oop" ? "oop" : "role";
                        if (Has("part") && Text("part") != part)
                            throw new ArgumentException($"The selected training change requires part={part}.");
                    }
                }
                break;
            case "propose_set_pieces_and_roles":
                if (section == "takers") Need("kind", "side");
                if (section == "routine") Need("kind");
                switch (op)
                {
                    case "set_delivery": Need("delivery"); break;
                    case "set_aim": Need("aim"); break;
                    case "set_duty": Need("place", "duty"); break;
                    case "move":
                        Need("to_order");
                        if (!Has("from_order")) Need("player");
                        break;
                    case "remove" or "remove_standin" or "clear_standins": Need("expected_current"); break;
                    case "set_rule": Need("rule", "enabled"); break;
                    case "add" or "set_captain" or "set_vice_captain" or "add_standin": Need("player"); break;
                }
                break;
            case "propose_registration_and_numbers":
            case "propose_squad_registration":
            case "propose_shirt_numbers":
                if (op is not ("register" or "unregister")) Reject("player_ids");
                if (op != "assign") Reject("player_id", "number");
                if (op is "register" or "unregister")
                {
                    Need("player_ids");
                    var ids = Text("player_ids")!.Split(',', StringSplitOptions.TrimEntries);
                    if (ids.Any(value => !int.TryParse(value, out var id) || id <= 0) || ids.Select(int.Parse).Distinct().Count() != ids.Length)
                        throw new ArgumentException("player_ids requires comma-separated, distinct positive player IDs.");
                }
                if (op == "assign") Need("player_id", "number");
                break;
            case "search_database" when Text("entity") == "staff":
                Reject("offset", "position", "min_age", "max_age", "max_value", "transfer_listed", "loan_listed", "expiring_contract", "free_agent");
                break;
            case "search_database":
                if (Has("query") && Has("offset") && args.GetProperty("offset").GetInt32() != 0)
                    throw new ArgumentException("Name searches do not support paging. Omit offset.");
                if (Has("min_age") && Has("max_age") && args.GetProperty("min_age").GetInt32() > args.GetProperty("max_age").GetInt32())
                    throw new ArgumentException("min_age cannot exceed max_age.");
                break;
            case "propose_transfer_action":
            case "propose_transfer_or_loan_bid":
                if (Has("wage_percent") || Has("clauses"))
                    throw new ArgumentException("wage_percent and clauses require the native FM27 offer editor.");
                if (section == "player_status" && op is "release_free" or "mutual_termination") Need("expected_current");
                break;
            case "propose_club_management" when section == "interaction":
            case "propose_player_interaction":
                if (op == "hold_team_meeting") Reject("player_id", "player_name");
                else if (!Has("player_name")) Need("player_id");
                break;
            case "propose_club_management" when section == "staff":
            case "propose_staff_action":
                if (op == "place_advert") { Need("role"); Reject("staff_id", "staff_name"); }
                else Need("staff_name");
                if (op == "terminate") Need("expected_current");
                break;
            case "propose_contract_offer":
                if (op != "submit_offer") Reject("wage", "length_years");
                if (Has("staff_id") || Has("staff_name") || Has("role"))
                {
                    if (op is not ("submit_offer" or "finalize" or "walk_away"))
                        throw new ArgumentException("Start staff talks with propose_club_management(section=staff, operation=hire or renew).");
                    Reject("player_id", "player_name", "playing_time");
                    Need("staff_id", "staff_name");
                    if (op != "walk_away") Need("role");
                }
                if (op == "start_free_agent") Need("player_id", "player_name");
                if (op is "start_renewal" or "ask_agent" && !Has("player_name")) Need("player_id");
                break;
            case "move_player_squad" when args.TryGetProperty("availability_path", out var path):
                if (op is not ("available_youth" or "available_reserves"))
                    throw new ArgumentException("availability_path only applies to available_youth or available_reserves.");
                Need("player_id", "availability_path");
                var menuPath = path.GetString()!;
                if (!menuPath.Contains('>') || menuPath != menuPath.Trim() || menuPath.Split('>').Any(string.IsNullOrWhiteSpace))
                    throw new ArgumentException("Copy the exact full availability_path from this player's options.");
                break;
            case "move_player_squad":
            case "manage_shortlist_and_scouting" when op != "list_shortlist":
                if (!Has("player_name")) Need("player_id");
                break;
            case "propose_ige" when Text("mode") == "edit":
            case "propose_ige_edit":
                if (op != "close_panel") Need("field_name");
                if (op is "set_field" or "select_option" or "toggle") Need("value");
                if (op == "toggle" && !bool.TryParse(Text("value"), out _))
                    throw new ArgumentException("toggle requires value=true or false.");
                break;
            case "propose_ige":
            case "propose_ige_quick_action":
                switch (Text("action"))
                {
                    case "heal_all_squad" or "max_morale_and_familiarity" or "set_finances" or "set_facilities" or "toggle_unsackable":
                        if (Text("action") == "toggle_unsackable") Need("enabled");
                        if (Text("action") == "set_finances" && !Has("transfer_budget") && !Has("wage_budget")) Need("bank_balance");
                        if (Text("action") == "set_facilities" && !Has("youth_facilities") && !Has("youth_recruitment")) Need("training_facilities");
                        Reject("player_id", "player_name");
                        break;
                    case "move_player_to_club":
                        Need("player_id", "club_name");
                        break;
                    case "set_ca_pa":
                        Need("player_id");
                        if (!Has("ca")) Need("pa");
                        break;
                    case "remove_ban": Need("player_id"); break;
                    case "heal_player" when !Has("player_name"): Need("player_id"); break;
                }
                break;
            case "propose_batch":
                CheckMentoringBatch(AgentToolExecutor.ResolveBatchItems(args, Text("title")!, Text("rationale")!));
                break;
        }
    }

    private static IEnumerable<string> MentoringPlayers(JsonElement args)
    {
        for (var i = 1; i <= 3; i++)
        {
            var player = args.GetProperty($"player_{i}").GetString()!.Trim();
            if (player.All(char.IsDigit))
            {
                if (!int.TryParse(player, out var id) || id <= 0)
                    throw new ArgumentException($"player_{i} requires a positive first-team player ID.");
                player = id.ToString(CultureInfo.InvariantCulture);
            }
            yield return player;
        }
    }

    // Every item is staged against the same snapshot. Auto-assign and disband
    // verify the whole partition, so another change would invalidate their receipts.
    private static void CheckMentoringBatch(List<(string Tool, JsonElement Arguments)> items)
    {
        var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var players = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exclusive = false;
        for (var index = 0; index < items.Count; index++)
        {
            var (tool, args) = items[index];
            if (tool != "propose_mentoring_change") continue;
            var create = args.GetProperty("operation").GetString() == "create";
            if (exclusive || !create && players.Count > 0)
                throw new ArgumentException($"Batch item {index + 1}: refresh mentoring groups after disband or auto_assign before further changes.");
            exclusive = !create;
            if (!create) continue;
            if (args.TryGetProperty("group_name", out var name) && !string.IsNullOrWhiteSpace(name.GetString()) &&
                !groups.Add(name.GetString()!.Trim()))
                throw new ArgumentException($"Batch item {index + 1}: duplicate mentoring group_name.");
            if (MentoringPlayers(args).Any(player => !players.Add(player)))
                throw new ArgumentException($"Batch item {index + 1}: a player cannot be assigned to two mentoring groups.");
        }
    }
}
