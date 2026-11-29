using System.Text.Json;
using Fm27AiAssistant.Core.Llm;

namespace Fm27AiAssistant.Core.Agent;

public static class AgentToolRegistry
{
    public static IReadOnlyList<LlmToolDefinition> Tools { get; } = Array.AsReadOnly(new[]
    {
        Tool("get_tactics", "Current IP/OOP formations, tactical style, starters, roles and bench.", """{"include_bench":{"type":"boolean","default":true}}"""),
        Tool("get_squad", "Filter first-team players. Returns game IDs for proposals and detail queries.", """{"filter":{"enum":["all","starters","bench","injured","expiring","youth","loan"],"type":"string","default":"all"},"position":{"type":"string"},"limit":{"type":"integer","minimum":1,"maximum":28,"default":28}}"""),
        Tool("get_player_detail", "Omniscient player profile by name or ID: all explicit attributes, positional abilities, personality, fatigue, injury risk, perceived potential and best IP/OOP roles. When Settings > IGE data is on and the In-Game Editor is active, also returns all 13 hidden attributes and exact CA/PA; otherwise those fields are omitted and the profile degrades gracefully. Known IDs work directly. For an external ID outside the currently available records, also supply player_name to search FM27 and verify both name and ID. A missing result does not prove the ID is absent from the save.", """{"query":{"type":"string"},"player_name":{"type":"string","description":"Exact player name as shown by FM27, used with a numeric ID."}}""", "query"),
        Tool("get_inbox_and_alerts", "Global FM27 alerts without switching pages: unread inbox counts, injury list, bans, players out on loan, development players to watch, transfer targets, debts/loans, training-calendar availability and custom schedule name.", """{"include_messages":{"type":"boolean","default":true}}"""),
        Tool("get_opponent_intel", "Next opponent, venue, competition, typical shape, recent form, and gaps."),
        Tool("get_schedule_and_standings", "Upcoming fixtures, division and standing, plus previous match statistics and timeline.", """{"future_count":{"type":"integer","minimum":1,"maximum":20,"default":8},"include_last_match":{"type":"boolean","default":true}}"""),
        Tool("get_live_match_state", "Live score and minute, starters, bench, team and individual tweak IDs/states, and recent events."),
        Tool("get_training_overview", "Weekly training slots and match/recovery locks, match load and individual training.", """{"include_individual":{"type":"boolean","default":true}}"""),
        Tool("get_staff_and_finances", "Transfer, wage and scouting budgets, staff and category coverage."),
        Tool("get_scouting_and_registration", "Registration rules and ranked scout targets with visible attribute ranges and data gaps."),
        Tool("get_save_memory", "Global AGENTS.md rules/path plus this save's preferences, notes, confirmed plans, verified actions, watchlist and pending proposals. Save preferences take precedence over global rules on conflict."),
        Tool("load_skill", "Load coaching instructions by name. See the system skill index.", """{"skill_name":{"type":"string"}}""", "skill_name"),
        Tool("propose_live_tweak", "Stage an available team tweak for player confirmation. Get the real tweak ID from get_live_match_state.", """{"tweak_id":{"type":"string"},"turn_off":{"type":"boolean","default":false},"rationale":{"type":"string"}}""", "tweak_id", "rationale"),
        Tool("propose_player_tweak", "Stage an individual in-match tweak for player confirmation. Use the current line-up slot, player ID and tweak ID from get_live_match_state.", """{"tweak_id":{"type":"string"},"slot_index":{"type":"integer","minimum":0,"maximum":10},"player_id":{"type":"integer"},"turn_off":{"type":"boolean","default":false},"rationale":{"type":"string"}}""", "tweak_id", "slot_index", "player_id", "rationale"),
        Tool("propose_match_substitution", "Stage one in-match substitution for player confirmation. Use the live starter slot and IDs from get_live_match_state, with the outgoing starter and an eligible incoming bench player.", """{"slot_index":{"type":"integer","minimum":0,"maximum":10},"off_player_id":{"type":"integer"},"on_player_id":{"type":"integer"},"rationale":{"type":"string"}}""", "slot_index", "off_player_id", "on_player_id", "rationale"),
        Tool("propose_setup_wizard", "Stage initialization of a new tactic or set pieces for player confirmation.", """{"target":{"type":"string","enum":["tactics","set_pieces"]},"style":{"type":"string"},"ip_formation":{"type":"string"},"oop_formation":{"type":"string"},"quick_pick":{"type":"boolean","default":true}}""", "target"),
        Tool("propose_squad_or_training_action", "Stage a single change for confirmation. Lineup: slotIndex (0-based) and target_player_id. Role: slotIndex, role code or name from get_tactics ipRoleOptions/oopRoleOptions, phase (ip/oop). Tactic slot: tacticSlot. Team training: exact date (yyyy-MM-dd), slotIndex and native sessionName. Use an editable slot from get_training_overview. Team intensity: conditionBand 0–4 from get_training_overview and level 0 none, 1 half, 2 normal, 3 double. Individual training: target_player_id and one of additionalFocus, positionRoleFocus (phase ip/oop), or intensityLevel -1 automatic, 0 half, 1 normal, 2 double. Player intensity uses the native Training Intensity page.", """{"action_kind":{"type":"string","enum":["ApplyPreMatchLineupSlot","ApplyPreMatchRole","ApplyPreMatchTacticSlot","ApplyPreMatchTeamInstruction","ApplyTeamTrainingSession","ApplyIndividualTraining","ApplyTeamTrainingIntensity"]},"title":{"type":"string"},"rationale":{"type":"string"},"parameters":{"type":"object","additionalProperties":{"type":["string","number","boolean"]}},"target_player_id":{"type":"integer"},"before":{"type":"string"},"after":{"type":"string"}}""", "action_kind", "title", "rationale"),
        Tool("update_save_memory", "Write memory ONLY when the player explicitly asks to remember/remove a preference, note or watch item. scope=global edits AGENTS.md for all saves; scope=save edits this save branch. Save preferences override global rules on conflict. upsert_watch is save-scope only.", """{"operation":{"type":"string","enum":["set_preference","remove_preference","append_note","upsert_watch"]},"scope":{"type":"string","enum":["save","global"],"default":"save"},"key":{"type":"string"},"value":{"type":"string"},"note":{"type":"string"},"player_id":{"type":"integer"},"player_name":{"type":"string"},"category":{"type":"string","enum":["Youth","Loan","Contract"]},"summary":{"type":"string"},"action":{"type":"string"},"review_date":{"type":"string"}}""", "operation")
    });

    internal static bool IsProposal(string name) =>
        name is "propose_live_tweak" or "propose_player_tweak" or "propose_match_substitution" or "propose_setup_wizard" or
            "propose_squad_or_training_action";

    private static LlmToolDefinition Tool(string name, string description, string properties = "{}", params string[] required) =>
        new(name, description, JsonSerializer.Serialize(new
        {
            type = "object",
            properties = JsonSerializer.Deserialize<JsonElement>(properties),
            required,
            additionalProperties = false
        }));
}
