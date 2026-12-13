using System.Text.Json;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Agent;

internal sealed partial class AgentToolExecutor
{
    private Task<ActionProposal?> TryBuildV200ProposalAsync(
        string name, JsonElement args, GameSnapshot live, CancellationToken cancellationToken)
    {
        ActionProposal? proposal = name switch
        {
            "propose_squad_registration" => BuildSquadRegistrationProposal(args, live),
            "propose_shirt_numbers" => BuildShirtNumbersProposal(args, live),
            "propose_transfer_offer_response" => BuildTransferOfferResponseProposal(args, live),
            "propose_transfer_or_loan_bid" => BuildTransferOrLoanBidProposal(args, live),
            "propose_player_transfer_status" => BuildPlayerTransferStatusProposal(args, live),
            "propose_contract_offer" => BuildContractOfferProposal(args, live),
            "propose_staff_responsibility" => BuildStaffResponsibilityProposal(args, live),
            "propose_staff_action" => BuildStaffActionProposal(args, live),
            "propose_board_request" => BuildBoardRequestProposal(args, live),
            "propose_player_interaction" => BuildPlayerInteractionProposal(args, live),
            "propose_ige_edit" => BuildIgeEditProposal(args, live),
            "propose_ige_quick_action" => BuildIgeQuickActionProposal(args, live),
            "propose_manager_career_action" => BuildManagerCareerActionProposal(args, live),
            _ => null
        };
        return Task.FromResult(proposal);
    }

    private ActionProposal BuildIgeEditProposal(JsonElement args, GameSnapshot live)
    {
        var op = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["operation"] = op,
            ["targetType"] = Read(args, "target_type") ?? "current"
        };
        int? targetId = null;
        if (args.TryGetProperty("target_id", out var tid) && tid.ValueKind == JsonValueKind.Number)
        {
            targetId = tid.GetInt32();
            parameters["targetId"] = targetId.Value.ToString();
        }
        var targetName = Read(args, "target_name");
        if (!string.IsNullOrWhiteSpace(targetName)) parameters["targetName"] = targetName;
        if (Read(args, "tab") is { Length: > 0 } tab) parameters["tab"] = tab;
        var fieldName = Read(args, "field_name");
        if (!string.IsNullOrWhiteSpace(fieldName)) parameters["fieldName"] = fieldName;
        var val = Read(args, "value");
        if (val is not null) parameters["value"] = val;
        return SingleOutsideMatchProposal(live, "IGE", title, rationale, AssistantActionKind.ApplyIgeEdit,
            targetName ?? parameters["targetType"], fieldName ?? op, val ?? op, parameters, targetId);
    }

    private ActionProposal BuildIgeQuickActionProposal(JsonElement args, GameSnapshot live)
    {
        var action = Required(args, "action");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["action"] = action };
        int? playerId = null;
        if (args.TryGetProperty("player_id", out var pid) && pid.ValueKind == JsonValueKind.Number)
        {
            playerId = pid.GetInt32();
            parameters["playerId"] = playerId.Value.ToString();
        }
        var playerName = Read(args, "player_name");
        if (!string.IsNullOrWhiteSpace(playerName)) parameters["playerName"] = playerName;
        foreach (var numKey in new[] { "ca", "pa", "bank_balance", "transfer_budget", "wage_budget", "training_facilities", "youth_facilities", "youth_recruitment" })
        {
            if (args.TryGetProperty(numKey, out var n) && n.ValueKind == JsonValueKind.Number)
                parameters[numKey] = n.GetInt32().ToString();
        }
        if (Read(args, "club_name") is { Length: > 0 } club) parameters["clubName"] = club;
        if (args.TryGetProperty("enabled", out var en) && en.ValueKind is JsonValueKind.True or JsonValueKind.False)
            parameters["enabled"] = en.GetBoolean().ToString();
        return SingleOutsideMatchProposal(live, "IGE", title, rationale, AssistantActionKind.ApplyIgeQuickAction,
            playerName ?? "Club", "IGE", action, parameters, playerId);
    }

    private ActionProposal BuildManagerCareerActionProposal(JsonElement args, GameSnapshot live)
    {
        var op = Required(args, "operation").Trim().ToLowerInvariant();
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var clubName = Read(args, "club_name");
        var expectedCurrent = Read(args, "expected_current");
        if (op is "resign_club" or "resign_nation" && string.IsNullOrWhiteSpace(expectedCurrent))
            throw new ArgumentException("resign_club and resign_nation require expected_current matching the current club/nation name.");

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = op };
        if (!string.IsNullOrWhiteSpace(clubName)) parameters["clubName"] = clubName;
        if (args.TryGetProperty("job_index", out var idx) && idx.ValueKind == JsonValueKind.Number)
            parameters["jobIndex"] = idx.GetInt32().ToString();
        if (!string.IsNullOrWhiteSpace(expectedCurrent)) parameters["expectedCurrent"] = expectedCurrent;

        var targetLabel = clubName ?? expectedCurrent ?? (string.IsNullOrWhiteSpace(live.Save.ClubName) ? "Manager" : live.Save.ClubName);
        return SingleOutsideMatchProposal(live, "Career", title, rationale, AssistantActionKind.ApplyManagerCareerAction,
            targetLabel, "career", op, parameters);
    }

    private ActionProposal BuildPlayerInteractionProposal(JsonElement args, GameSnapshot live)
    {
        var op = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = op };
        int? playerId = null;
        if (args.TryGetProperty("player_id", out var pid) && pid.ValueKind == JsonValueKind.Number)
        {
            playerId = pid.GetInt32();
            parameters["playerId"] = playerId.Value.ToString();
        }
        var playerName = Read(args, "player_name");
        if (!string.IsNullOrWhiteSpace(playerName)) parameters["playerName"] = playerName;
        return SingleOutsideMatchProposal(live, "Squad", title, rationale, AssistantActionKind.ManagePlayerInteraction,
            playerName ?? "Squad", "interaction", op, parameters, playerId);
    }

    private ActionProposal BuildSquadRegistrationProposal(JsonElement args, GameSnapshot live)
    {
        var op = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = op };
        if (Read(args, "expected_competition") is { Length: > 0 } competition)
            parameters["competition"] = competition;
        if (Read(args, "player_ids") is { Length: > 0 } ids) parameters["playerIds"] = ids;
        if (op is "register" or "unregister" && !parameters.ContainsKey("playerIds"))
            throw new ArgumentException("player_ids is required for register/unregister.");
        return SingleOutsideMatchProposal(live, "Squad", title, rationale, AssistantActionKind.ManageSquadRegistration,
            "SquadRegistration", op, parameters.GetValueOrDefault("playerIds", op), parameters);
    }

    private ActionProposal BuildShirtNumbersProposal(JsonElement args, GameSnapshot live)
    {
        var op = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = op };
        int? playerId = null;
        if (args.TryGetProperty("player_id", out var pid) && pid.ValueKind == JsonValueKind.Number)
        {
            playerId = pid.GetInt32();
            parameters["playerId"] = playerId.Value.ToString();
        }
        if (args.TryGetProperty("number", out var num) && num.ValueKind == JsonValueKind.Number)
            parameters["number"] = num.GetInt32().ToString();
        if (op == "assign" && (!playerId.HasValue || !parameters.ContainsKey("number")))
            throw new ArgumentException("player_id and number are required for assign.");
        return SingleOutsideMatchProposal(live, "Squad", title, rationale, AssistantActionKind.ManageShirtNumbers,
            "ShirtNumbers", op, parameters.GetValueOrDefault("number", op), parameters, playerId);
    }

    private ActionProposal BuildTransferOfferResponseProposal(JsonElement args, GameSnapshot live)
    {
        var offerId = Required(args, "offer_id");
        var op = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["offerId"] = offerId,
            ["operation"] = op
        };
        if (args.TryGetProperty("fee", out var fee) && fee.ValueKind == JsonValueKind.Number)
            parameters["fee"] = fee.GetInt32().ToString();
        var expected = Read(args, "expected_player");
        if (!string.IsNullOrWhiteSpace(expected))
            parameters["expectedPlayer"] = expected;
        return SingleOutsideMatchProposal(live, "Personnel", title, rationale, AssistantActionKind.RespondTransferOffer,
            expected ?? offerId, $"offer:{op}", parameters.GetValueOrDefault("fee", op), parameters);
    }

    private ActionProposal BuildTransferOrLoanBidProposal(JsonElement args, GameSnapshot live)
    {
        var playerId = args.GetProperty("player_id").GetInt32();
        var playerName = Required(args, "player_name");
        var bidType = Required(args, "bid_type");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["playerId"] = playerId.ToString(),
            ["playerName"] = playerName,
            ["bidType"] = bidType
        };
        if (args.TryGetProperty("fee", out var fee) && fee.ValueKind == JsonValueKind.Number)
            parameters["fee"] = fee.GetInt32().ToString();
        if (args.TryGetProperty("wage_percent", out var wp) && wp.ValueKind == JsonValueKind.Number)
            parameters["wagePercent"] = wp.GetInt32().ToString();
        if (Read(args, "clauses") is { Length: > 0 } clauses)
            parameters["clauses"] = clauses;
        return SingleOutsideMatchProposal(live, "Personnel", title, rationale, AssistantActionKind.SubmitTransferOrLoanBid,
            playerName, bidType, parameters.GetValueOrDefault("fee", bidType), parameters, playerId);
    }

    private ActionProposal BuildPlayerTransferStatusProposal(JsonElement args, GameSnapshot live)
    {
        var playerId = args.GetProperty("player_id").GetInt32();
        var op = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["playerId"] = playerId.ToString(),
            ["operation"] = op
        };
        if (args.TryGetProperty("asking_price", out var price) && price.ValueKind == JsonValueKind.Number)
            parameters["askingPrice"] = price.GetInt32().ToString();
        if (Read(args, "expected_current") is { Length: > 0 } expected)
            parameters["expectedCurrent"] = expected;
        if (op is "release_free" or "mutual_termination" && !parameters.ContainsKey("expectedCurrent"))
            throw new ArgumentException("expected_current (player name) is required for destructive release/termination.");
        var player = live.Squad.FirstOrDefault(p => p.PlayerId == playerId);
        return SingleOutsideMatchProposal(live, "Personnel", title, rationale, AssistantActionKind.ManagePlayerTransferStatus,
            player?.Name ?? playerId.ToString(), "transferStatus", op, parameters, playerId);
    }

    private ActionProposal BuildContractOfferProposal(JsonElement args, GameSnapshot live)
    {
        var op = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = op };
        int? playerId = null;
        if (args.TryGetProperty("player_id", out var pid) && pid.ValueKind == JsonValueKind.Number)
        {
            playerId = pid.GetInt32();
            parameters["playerId"] = playerId.Value.ToString();
        }
        if (Read(args, "player_name") is { Length: > 0 } pname) parameters["playerName"] = pname;
        if (op == "start_free_agent" && (playerId is null or <= 0 || !parameters.ContainsKey("playerName")))
            throw new ArgumentException("start_free_agent requires a positive player_id and player_name.");
        if (args.TryGetProperty("wage", out var wage) && wage.ValueKind == JsonValueKind.Number)
            parameters["wage"] = wage.GetInt32().ToString();
        if (args.TryGetProperty("length_years", out var len) && len.ValueKind == JsonValueKind.Number)
            parameters["lengthYears"] = len.GetInt32().ToString();
        if (Read(args, "playing_time") is { Length: > 0 } pt) parameters["playingTime"] = pt;
        if (args.TryGetProperty("staff_id", out var staffId))
        {
            parameters["staffId"] = staffId.GetInt32().ToString();
            parameters["staffName"] = Required(args, "staff_name");
            if (Read(args, "role") is { Length: > 0 } role) parameters["role"] = role;
            var terms = new[] { parameters.GetValueOrDefault("role"), parameters.GetValueOrDefault("wage"),
                parameters.TryGetValue("lengthYears", out var years) ? $"{years}y" : null };
            return SingleOutsideMatchProposal(live, "Club", title, rationale, AssistantActionKind.ManageContractOffer,
                $"{parameters["staffName"]} (#{staffId})", op, string.Join(" ", terms.Where(t => t != null)), parameters);
        }
        return SingleOutsideMatchProposal(live, "Personnel", title, rationale, AssistantActionKind.ManageContractOffer,
            parameters.GetValueOrDefault("playerName", "Contract"), op, parameters.GetValueOrDefault("wage", op), parameters, playerId);
    }

    private ActionProposal BuildStaffResponsibilityProposal(JsonElement args, GameSnapshot live)
    {
        var duty = Required(args, "duty");
        var assignee = Required(args, "assignee");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["duty"] = duty,
            ["assignee"] = assignee
        };
        return SingleOutsideMatchProposal(live, "Club", title, rationale, AssistantActionKind.ManageStaffResponsibility,
            duty, "responsibility", assignee, parameters);
    }

    private ActionProposal BuildStaffActionProposal(JsonElement args, GameSnapshot live)
    {
        var op = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = op };
        if (args.TryGetProperty("staff_id", out var id)) parameters["staffId"] = id.GetInt32().ToString();
        if (Read(args, "staff_name") is { Length: > 0 } staffName) parameters["staffName"] = staffName;
        var role = Read(args, "role");
        if (!string.IsNullOrWhiteSpace(role)) parameters["role"] = role;
        if (Read(args, "expected_current") is { Length: > 0 } expected) parameters["expectedCurrent"] = expected;
        if (op == "terminate" && !parameters.ContainsKey("expectedCurrent"))
            throw new ArgumentException("expected_current is required when terminating a staff member.");
        return SingleOutsideMatchProposal(live, "Club", title, rationale, AssistantActionKind.ManageStaffAction,
            parameters.GetValueOrDefault("staffName", role ?? "Staff"), op, role ?? op, parameters);
    }

    private ActionProposal BuildBoardRequestProposal(JsonElement args, GameSnapshot live)
    {
        var category = Required(args, "category");
        var request = Required(args, "request");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["category"] = category,
            ["request"] = request
        };
        return SingleOutsideMatchProposal(live, "Club", title, rationale, AssistantActionKind.SubmitBoardRequest,
            category, "boardRequest", request, parameters);
    }

    private static ActionProposal SingleOutsideMatchProposal(
        GameSnapshot live,
        string category,
        string title,
        string rationale,
        AssistantActionKind kind,
        string target,
        string field,
        string after,
        Dictionary<string, string> parameters,
        int? targetPlayerId = null) => new()
    {
        SaveBranchKey = live.Save.SaveBranchKey,
        Category = category,
        Title = title,
        Rationale = rationale,
        Steps =
        {
            new ActionStep
            {
                Kind = kind,
                Title = title,
                RequiresOutsideMatch = true,
                TargetPlayerId = targetPlayerId,
                Parameters = parameters,
                Diff = new ActionDiffItem { Target = target, Field = field, After = after, Reason = rationale }
            }
        }
    };
}
