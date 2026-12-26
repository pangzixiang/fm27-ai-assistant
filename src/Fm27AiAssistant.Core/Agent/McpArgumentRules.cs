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
        switch (tool)
        {
            case "get_player_detail":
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
            case "propose_match_tweak":
                if (Text("scope") == "player") Need("player_id", "slot_index");
                else if (Has("player_id") || Has("slot_index"))
                    throw new ArgumentException("player_id and slot_index require explicit scope=player.");
                break;
            case "propose_tactic_change":
                if (op != "set_starter") Reject("player_name");
                if (op is "set_role" or "set_player_instruction" or "set_starter")
                {
                    Need("slot_index");
                    if (op != "set_starter" && args.GetProperty("slot_index").GetInt32() > 10)
                        throw new ArgumentException($"{op} requires slot_index 0-10.");
                    if (op == "set_starter") Need("player_id", "player_name");
                    if (op == "set_role") Need("role");
                    if (op == "set_player_instruction") Need("instruction_id", "option_id");
                }
                if (op == "set_team_instruction") Need("instruction_id", "option_id");
                if (op == "set_mentality") Need("mentality");
                if (op == "set_style") Need("style");
                if (op == "switch_slot") Need("slot");
                if (op == "copy_slot") Need("source_slot", "target_slot");
                if (op == "batch")
                {
                    Need("changes");
                    var index = 0;
                    foreach (var change in args.GetProperty("changes").EnumerateArray())
                    {
                        index++;
                        if (!change.TryGetProperty("operation", out var operation) ||
                            operation.ValueKind != JsonValueKind.String || operation.GetString() == "batch")
                            throw new ArgumentException($"Change {index} requires a non-batch operation.");
                        var item = McpToolConsolidation.WithProposalText(change, Text("title")!, Text("rationale")!);
                        GameToolCatalog.ValidateCall(tool, item);
                    }
                }
                break;
            case "propose_training_change":
                if (op == "week_style") { Date("week_date"); Need("style"); }
                if (op == "team_session") Date("date");
                if (op is "individual_set" or "individual_clear")
                {
                    if (Has("target_player_id") == Has("target_player_ids"))
                        throw new ArgumentException("Specify exactly one of target_player_id and target_player_ids.");
                    if (op == "individual_set" && !Has("additional_focus") && !Has("position_role_focus") && !Has("intensity_level"))
                        throw new ArgumentException("Specify a focus, position_role_focus or intensity_level.");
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
            case "propose_club_management" when section == "staff":
                if (op == "place_advert") Need("role");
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
                    case "move_player_to_club":
                        Need("player_id", "club_name");
                        break;
                    case "set_ca_pa":
                        Need("player_id");
                        if (!Has("ca")) Need("pa");
                        break;
                    case "set_finances" when !Has("transfer_budget") && !Has("wage_budget"): Need("bank_balance"); break;
                    case "set_facilities" when !Has("youth_facilities") && !Has("youth_recruitment"): Need("training_facilities"); break;
                    case "toggle_unsackable": Need("enabled"); break;
                    case "remove_ban": Need("player_id"); break;
                    case "heal_player" when !Has("player_name"): Need("player_id"); break;
                }
                break;
            case "propose_batch":
                var indexInBatch = 0;
                foreach (var item in args.GetProperty("items").EnumerateArray())
                {
                    try { AgentToolExecutor.ResolveBatchItem(item, Text("title")!, Text("rationale")!, indexInBatch); }
                    catch (ArgumentException ex) { throw new ArgumentException($"Batch item {indexInBatch + 1}: {ex.Message}", ex); }
                    indexInBatch++;
                }
                break;
        }
    }
}
