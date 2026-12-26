using System.Text.Json;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Agent;

internal sealed partial class AgentToolExecutor
{
    private async Task<ActionProposal?> TryBuildV101ProposalAsync(string name, JsonElement args, GameSnapshot live,
        CancellationToken cancellationToken)
    {
        return name switch
        {
            "propose_set_piece_takers_change" => await BuildSetPieceTakersProposalAsync(args, live, cancellationToken),
            "propose_penalties_change" => await BuildPenaltiesProposalAsync(args, live, cancellationToken),
            "propose_captains_change" => await BuildCaptainsProposalAsync(args, live, cancellationToken),
            "propose_training_week_style" => await BuildTrainingWeekStyleProposalAsync(args, live, cancellationToken),
            "propose_coach_assignments_change" => await BuildCoachAssignmentsProposalAsync(args, live, cancellationToken),
            "propose_mentoring_change" => await BuildMentoringProposalAsync(args, live, cancellationToken),
            "propose_player_trait_change" => await BuildPlayerTraitProposalAsync(args, live, cancellationToken),
            "propose_opposition_instructions_change" => await BuildOppositionInstructionsProposalAsync(args, live, cancellationToken),
            _ => null
        };
    }

    private async Task<ActionProposal> BuildSetPieceTakersProposalAsync(JsonElement args, GameSnapshot live, CancellationToken ct)
    {
        var kind = Required(args, "kind").Trim().ToLowerInvariant();
        var side = Required(args, "side").Trim().ToLowerInvariant();
        var operation = Required(args, "operation").Trim().ToLowerInvariant();
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var player = Read(args, "player");
        var fromOrder = OptionalInt(args, "from_order");
        var toOrder = OptionalInt(args, "to_order");
        var expectedCurrent = Read(args, "expected_current");

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["kind"] = kind,
            ["side"] = side,
            ["operation"] = operation
        };
        if (!string.IsNullOrWhiteSpace(player)) parameters["player"] = player;
        if (fromOrder is { } fo) parameters["fromOrder"] = fo.ToString();
        if (toOrder is { } to) parameters["toOrder"] = to.ToString();
        if (!string.IsNullOrWhiteSpace(expectedCurrent)) parameters["expectedCurrent"] = expectedCurrent;

        var liveTakers = await CachedSetPieceTakersAsync(kind, ct);
        var sideList = liveTakers?.IsOpen == true
            ? liveTakers.Sides.FirstOrDefault(s => s.Side.Equals(side, StringComparison.OrdinalIgnoreCase))?.Takers
            : null;
        var currentSummary = sideList is { Count: > 0 }
            ? string.Join(", ", sideList.Select(t => $"{t.Order}. {t.Name}"))
            : $"{kind} ({side}) takers";

        string before = currentSummary;
        string after;
        switch (operation)
        {
            case "move":
                if (string.IsNullOrWhiteSpace(player) && fromOrder is null)
                    throw new ArgumentException("move requires player or from_order.");
                if (toOrder is not > 0)
                    throw new ArgumentException("move requires to_order.");
                if (fromOrder is not null)
                {
                    var source = sideList?.SingleOrDefault(item => item.Order == fromOrder);
                    if (source is null || string.IsNullOrWhiteSpace(source.Name) ||
                        !string.Equals(liveTakers?.ActiveKind, kind, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Open set_piece_takers ({kind} {side}) and read the source row first.");
                    if (!string.IsNullOrWhiteSpace(player) && !source.Name.Equals(player.Trim(), StringComparison.OrdinalIgnoreCase)
                        && source.PlayerId?.ToString() != player.Trim())
                        throw new InvalidOperationException("from_order and player refer to different takers. Read the list again.");
                    player = source.Name;
                    parameters["player"] = player;
                    if (source.PlayerId is > 0) parameters["takerId"] = source.PlayerId.Value.ToString();
                }
                after = $"Move {player} to #{toOrder} ({kind} {side})";
                break;
            case "add":
                if (string.IsNullOrWhiteSpace(player))
                    throw new ArgumentException("add requires player.");
                after = $"Add {player}{(toOrder is { } pos ? $" at #{pos}" : string.Empty)} ({kind} {side})";
                break;
            case "remove":
                if (string.IsNullOrWhiteSpace(expectedCurrent))
                    throw new ArgumentException("remove requires expected_current matching the taker name.");
                if (string.IsNullOrWhiteSpace(player) && fromOrder is null)
                    parameters["player"] = expectedCurrent;
                if (sideList is { Count: > 0 } && !sideList.Any(t => t.Name.Equals(expectedCurrent, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"'{expectedCurrent}' is not currently in the {kind} ({side}) taker list.");
                before = expectedCurrent;
                after = $"Removed from {kind} ({side}) takers";
                break;
            default:
                throw new ArgumentException("Unsupported set-piece takers operation.");
        }

        return Single(live, AssistantActionKind.ManageSetPieceTakers, title, rationale, parameters, null, before, after);
    }

    private async Task<ActionProposal> BuildPenaltiesProposalAsync(JsonElement args, GameSnapshot live, CancellationToken ct)
    {
        var operation = Required(args, "operation").Trim().ToLowerInvariant();
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["operation"] = operation
        };

        var current = await CachedPenaltiesAsync(ct);
        string before;
        string after;

        switch (operation)
        {
            case "set_rule":
            {
                var rule = Required(args, "rule").Trim().ToLowerInvariant();
                if (!args.TryGetProperty("enabled", out var enabledVal) || enabledVal.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new ArgumentException("set_rule requires boolean enabled.");
                var enabled = enabledVal.GetBoolean();
                parameters["rule"] = rule;
                parameters["enabled"] = enabled ? "true" : "false";
                var existing = current?.IsOpen == true
                    ? current.Rules.FirstOrDefault(r => r.Key.Equals(rule, StringComparison.OrdinalIgnoreCase))
                    : null;
                before = existing is null ? $"{rule}: current" : $"{rule}: {(existing.Enabled ? "on" : "off")}";
                after = $"{rule}: {(enabled ? "on" : "off")}";
                break;
            }
            case "move":
            {
                var player = Read(args, "player");
                var fromOrder = OptionalInt(args, "from_order");
                var toOrder = OptionalInt(args, "to_order");
                if (string.IsNullOrWhiteSpace(player) && fromOrder is null)
                    throw new ArgumentException("move requires player or from_order.");
                if (toOrder is not > 0)
                    throw new ArgumentException("move requires to_order.");
                if (!string.IsNullOrWhiteSpace(player)) parameters["player"] = player;
                if (fromOrder is { } fo) parameters["fromOrder"] = fo.ToString();
                parameters["toOrder"] = toOrder.Value.ToString();
                before = current?.IsOpen == true && current.Takers.Count > 0
                    ? string.Join(", ", current.Takers.Select(t => $"{t.Order}. {t.Name}"))
                    : "Current penalty order";
                after = $"Move {player ?? $"#{fromOrder}"} to #{toOrder}";
                break;
            }
            case "add":
            {
                var player = Required(args, "player");
                var toOrder = OptionalInt(args, "to_order");
                parameters["player"] = player;
                if (toOrder is { } to) parameters["toOrder"] = to.ToString();
                before = current?.IsOpen == true && current.Takers.Count > 0
                    ? string.Join(", ", current.Takers.Select(t => $"{t.Order}. {t.Name}"))
                    : "Current penalty takers";
                after = $"Add {player}{(toOrder is { } pos ? $" at #{pos}" : string.Empty)}";
                break;
            }
            case "remove":
            {
                var expectedCurrent = Required(args, "expected_current");
                var player = Read(args, "player") ?? expectedCurrent;
                var fromOrder = OptionalInt(args, "from_order");
                parameters["player"] = player;
                parameters["expectedCurrent"] = expectedCurrent;
                if (fromOrder is { } fo) parameters["fromOrder"] = fo.ToString();
                if (current?.IsOpen == true && !current.Takers.Any(t => t.Name.Equals(expectedCurrent, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"'{expectedCurrent}' is not currently in the penalty takers list.");
                before = expectedCurrent;
                after = "Removed from penalty takers";
                break;
            }
            default:
                throw new ArgumentException("Unsupported penalties operation.");
        }

        return Single(live, AssistantActionKind.ManagePenalties, title, rationale, parameters, null, before, after);
    }

    private async Task<ActionProposal> BuildCaptainsProposalAsync(JsonElement args, GameSnapshot live, CancellationToken ct)
    {
        var operation = Required(args, "operation").Trim().ToLowerInvariant();
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var player = Read(args, "player");
        var expectedCurrent = Read(args, "expected_current");

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["operation"] = operation
        };
        if (!string.IsNullOrWhiteSpace(player)) parameters["player"] = player;
        if (!string.IsNullOrWhiteSpace(expectedCurrent)) parameters["expectedCurrent"] = expectedCurrent;

        var current = await CachedCaptainsAsync(ct);
        string before;
        string after;

        switch (operation)
        {
            case "set_captain":
                if (string.IsNullOrWhiteSpace(player)) throw new ArgumentException("set_captain requires player.");
                before = current?.CaptainName ?? "Current captain";
                after = player;
                break;
            case "set_vice_captain":
                if (string.IsNullOrWhiteSpace(player)) throw new ArgumentException("set_vice_captain requires player.");
                before = current?.ViceCaptainName ?? "Current vice-captain";
                after = player;
                break;
            case "quick_pick_standins":
                before = current?.StandIns.Count > 0
                    ? string.Join(", ", current.StandIns.Select(s => $"{s.Rank}. {s.Name}"))
                    : "None";
                after = "Assistant quick-picked stand-ins";
                break;
            case "add_standin":
                if (string.IsNullOrWhiteSpace(player)) throw new ArgumentException("add_standin requires player.");
                before = current?.StandIns.Count > 0
                    ? string.Join(", ", current.StandIns.Select(s => $"{s.Rank}. {s.Name}"))
                    : "None";
                after = $"Add stand-in: {player}";
                break;
            case "remove_standin":
                if (string.IsNullOrWhiteSpace(expectedCurrent))
                    throw new ArgumentException("remove_standin requires expected_current matching the stand-in name.");
                if (string.IsNullOrWhiteSpace(player)) parameters["player"] = expectedCurrent;
                if (current?.IsPageOpen == true && !current.StandIns.Any(s => s.Name.Equals(expectedCurrent, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"'{expectedCurrent}' is not currently a stand-in captain.");
                before = expectedCurrent;
                after = "Removed from stand-ins";
                break;
            case "clear_standins":
                if (string.IsNullOrWhiteSpace(expectedCurrent))
                    throw new ArgumentException("clear_standins requires expected_current.");
                before = current?.StandIns.Count > 0
                    ? string.Join(", ", current.StandIns.Select(s => s.Name))
                    : expectedCurrent;
                after = "Cleared all stand-ins";
                break;
            default:
                throw new ArgumentException("Unsupported captains operation.");
        }

        return Single(live, AssistantActionKind.ManageCaptains, title, rationale, parameters, null, before, after);
    }

    private async Task<ActionProposal> BuildTrainingWeekStyleProposalAsync(JsonElement args, GameSnapshot live, CancellationToken ct)
    {
        var weekDate = Required(args, "week_date").Trim();
        var style = Required(args, "style").Trim();
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        if (!DateTime.TryParse(weekDate, out var parsedDate))
            throw new ArgumentException("week_date must be yyyy-MM-dd.");
        var monday = parsedDate.AddDays(-(((int)parsedDate.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd");

        var current = await CachedTrainingWeekStylesAsync(ct);
        var week = current?.IsPageOpen == true
            ? current.Weeks.FirstOrDefault(w => w.WeekStartDate == monday)
            : null;
        if (week is { Editable: false })
            throw new InvalidOperationException($"The week of {monday} is not editable (past or already under way).");

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["weekDate"] = weekDate,
            ["weekStartDate"] = monday,
            ["style"] = style
        };
        var before = week?.CurrentStyle ?? $"Week {monday} current schedule";
        return Single(live, AssistantActionKind.SetTrainingWeekStyle, title, rationale, parameters, null, before, style);
    }

    private async Task<ActionProposal> BuildCoachAssignmentsProposalAsync(JsonElement args, GameSnapshot live, CancellationToken ct)
    {
        var operation = Required(args, "operation").Trim().ToLowerInvariant();
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var coach = Read(args, "coach");
        var area = Read(args, "area")?.ToLowerInvariant();
        var expectedCurrent = Read(args, "expected_current");

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["operation"] = operation
        };
        if (!string.IsNullOrWhiteSpace(coach)) parameters["coach"] = coach;
        if (!string.IsNullOrWhiteSpace(area)) parameters["area"] = area;
        if (!string.IsNullOrWhiteSpace(expectedCurrent)) parameters["expectedCurrent"] = expectedCurrent;

        var current = await CachedCoachAssignmentsAsync(ct);
        string before;
        string after;

        switch (operation)
        {
            case "assign" or "unassign":
            {
                if (string.IsNullOrWhiteSpace(coach) || string.IsNullOrWhiteSpace(area))
                    throw new ArgumentException($"{operation} requires coach and area.");
                var row = current?.IsPageOpen == true
                    ? current.Coaches.FirstOrDefault(c => c.Name.Contains(coach, StringComparison.OrdinalIgnoreCase))
                    : null;
                var cell = row?.Areas.FirstOrDefault(a => a.AreaKey.Equals(area, StringComparison.OrdinalIgnoreCase));
                if (cell is { Enabled: false })
                    throw new InvalidOperationException($"{row!.Name} ({row.Role}) cannot be assigned to {area}.");
                before = cell is null ? $"{coach} / {area}" : $"{row!.Name} {area}: {(cell.Assigned ? "assigned" : "unassigned")}";
                after = $"{coach} {area}: {(operation == "assign" ? "assigned" : "unassigned")}";
                break;
            }
            case "auto_assign":
                before = "Current coach assignments";
                after = "Assistant-assigned coach matrix";
                break;
            case "clear_all":
                if (string.IsNullOrWhiteSpace(expectedCurrent))
                    throw new ArgumentException("clear_all requires expected_current.");
                before = expectedCurrent;
                after = "All editable coach assignments cleared";
                break;
            default:
                throw new ArgumentException("Unsupported coach assignments operation.");
        }

        return Single(live, AssistantActionKind.ManageCoachAssignments, title, rationale, parameters, null, before, after);
    }

    private async Task<ActionProposal> BuildMentoringProposalAsync(JsonElement args, GameSnapshot live, CancellationToken ct)
    {
        var operation = Required(args, "operation").Trim().ToLowerInvariant();
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var groupName = Read(args, "group_name");
        var expectedCurrent = Read(args, "expected_current");

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["operation"] = operation
        };
        var current = await CachedMentoringGroupsAsync(ct);
        if (current is null || !MentoringRules.IsReadable(current, operation == "disband" ? expectedCurrent : null))
            throw new InvalidOperationException("Check mentoring groups first. A confirmed empty group can only be disbanded by its exact unique name.");
        string before = $"{current.Groups.Count} mentoring group(s)";
        string after;

        switch (operation)
        {
            case "auto_assign":
                parameters["previousMembers"] = MentoringRules.Membership(current.Groups);
                after = "Assistant-recommended mentoring groups";
                break;
            case "create":
            {
                parameters["previousMembers"] = MentoringRules.Membership(current.Groups);
                var players = Enumerable.Range(1, 3)
                    .Select(i => MentoringRules.ResolvePlayer(live, Required(args, $"player_{i}"))).ToArray();
                if (players.Select(p => p.PlayerId).Distinct().Count() != 3 ||
                    current.Groups.SelectMany(g => g.Members).Any(m => players.Any(p => p.PlayerId == m.PlayerId)))
                    throw new ArgumentException("Choose three different first-team players not already in a mentoring group.");
                for (var i = 0; i < players.Length; i++)
                    parameters[$"player{i + 1}"] = players[i].PlayerId.ToString();
                if (!string.IsNullOrWhiteSpace(groupName))
                {
                    groupName = groupName.Trim();
                    if (current.Groups.Any(g => g.Name.Trim().Equals(groupName, StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("That mentoring group name is already in use.");
                    parameters["groupName"] = groupName;
                }
                var members = string.Join(", ", players.Select(p => $"{p.Name} (#{p.PlayerId})"));
                after = $"New mentoring group{(string.IsNullOrWhiteSpace(groupName) ? string.Empty : $" '{groupName}'")}: {members}";
                break;
            }
            case "disband":
            {
                if (string.IsNullOrWhiteSpace(expectedCurrent) || !string.IsNullOrWhiteSpace(groupName) &&
                    !expectedCurrent.Trim().Equals(groupName.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("disband requires expected_current matching the group name.");
                var index = MentoringRules.UniqueIndex(current, expectedCurrent);
                if (index < 0)
                    throw new InvalidOperationException($"No unique mentoring group named '{expectedCurrent}' exists.");
                var target = current.Groups[index];
                parameters["groupName"] = parameters["expectedCurrent"] = target.Name.Trim();
                parameters["expectedMembers"] = MentoringRules.Membership([target]);
                parameters["remainingMembers"] = MentoringRules.Membership(current.Groups.Where((_, i) => i != index));
                before = $"{target.Name} ({parameters["expectedMembers"]})";
                after = "Disbanded mentoring group";
                break;
            }
            default:
                throw new ArgumentException("Unsupported mentoring operation.");
        }

        return Single(live, AssistantActionKind.ManageMentoringGroups, title, rationale, parameters, null, before, after);
    }

    private async Task<ActionProposal> BuildPlayerTraitProposalAsync(JsonElement args, GameSnapshot live, CancellationToken ct)
    {
        var player = Required(args, "player").Trim();
        var operation = Required(args, "operation").Trim().ToLowerInvariant();
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var trait = Read(args, "trait");
        var expectedCurrent = Read(args, "expected_current");

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["player"] = player,
            ["operation"] = operation
        };
        if (!string.IsNullOrWhiteSpace(trait)) parameters["trait"] = trait;
        if (!string.IsNullOrWhiteSpace(expectedCurrent)) parameters["expectedCurrent"] = expectedCurrent;

        var current = await _gateway.QueryPlayerTraitsAsync(player, ct);
        string before;
        string after;

        switch (operation)
        {
            case "learn":
                if (string.IsNullOrWhiteSpace(trait)) throw new ArgumentException("learn requires trait.");
                if (current?.IsPageOpen == true && !string.IsNullOrWhiteSpace(current.CurrentTraining))
                    throw new InvalidOperationException($"Player is already training a trait ({current.CurrentTraining}); cancel it first.");
                before = current?.CurrentTraining ?? "No active trait training";
                after = $"Learn trait: {trait}";
                break;
            case "unlearn":
                if (string.IsNullOrWhiteSpace(trait)) throw new ArgumentException("unlearn requires trait.");
                if (current?.IsPageOpen == true && !string.IsNullOrWhiteSpace(current.CurrentTraining))
                    throw new InvalidOperationException($"Player is already training a trait ({current.CurrentTraining}); cancel it first.");
                before = $"Has trait: {trait}";
                after = $"Unlearn trait: {trait}";
                break;
            case "cancel":
                if (string.IsNullOrWhiteSpace(expectedCurrent))
                    throw new ArgumentException("cancel requires expected_current.");
                before = current?.CurrentTraining ?? expectedCurrent;
                after = "Trait training cancelled";
                break;
            default:
                throw new ArgumentException("Unsupported player trait operation.");
        }

        return Single(live, AssistantActionKind.ManagePlayerTrait, title, rationale, parameters, null, before, after);
    }

    private async Task<ActionProposal> BuildOppositionInstructionsProposalAsync(JsonElement args, GameSnapshot live, CancellationToken ct)
    {
        var operation = Required(args, "operation").Trim().ToLowerInvariant();
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var player = Read(args, "player");
        var field = Read(args, "field")?.ToLowerInvariant();
        var value = Read(args, "value");
        var expectedCurrent = Read(args, "expected_current");

        var current = await CachedOppositionInstructionsAsync(ct);
        if (current is { HasNextMatch: false })
            throw new InvalidOperationException("There is no upcoming match for opposition instructions.");
        if (current is { IsFriendly: true, IsPageOpen: false })
            throw new InvalidOperationException("Next match is a friendly; FM27 has no opposition instructions for friendlies.");

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["operation"] = operation
        };
        if (!string.IsNullOrWhiteSpace(player)) parameters["player"] = player;
        if (!string.IsNullOrWhiteSpace(field)) parameters["field"] = field;
        if (!string.IsNullOrWhiteSpace(value)) parameters["value"] = value;
        if (!string.IsNullOrWhiteSpace(expectedCurrent)) parameters["expectedCurrent"] = expectedCurrent;

        string before;
        string after;

        switch (operation)
        {
            case "apply_advice":
                before = "Current opposition instructions";
                after = "Apply assistant's opposition instructions advice";
                break;
            case "clear":
                if (string.IsNullOrWhiteSpace(expectedCurrent))
                    throw new ArgumentException("clear requires expected_current.");
                before = expectedCurrent;
                after = "Cleared all opposition instructions";
                break;
            case "set_player":
            {
                if (string.IsNullOrWhiteSpace(player) || string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(value))
                    throw new ArgumentException("set_player requires player, field, and value.");
                var row = current?.IsPageOpen == true
                    ? current.Players.FirstOrDefault(p => p.Name.Contains(player, StringComparison.OrdinalIgnoreCase))
                    : null;
                var existing = row is null ? null : field switch
                {
                    "marking" => row.Marking.Value,
                    "pressing" => row.Pressing.Value,
                    "tackling" => row.Tackling.Value,
                    "foot" => row.Foot.Value,
                    _ => null
                };
                before = existing is null ? $"{player} {field}" : $"{row!.Name} {field}: {existing}";
                after = $"{player} {field}: {value}";
                break;
            }
            default:
                throw new ArgumentException("Unsupported opposition instructions operation.");
        }

        return Single(live, AssistantActionKind.ManageOppositionInstructions, title, rationale, parameters, null, before, after);
    }

    private static int? OptionalInt(JsonElement args, string key) =>
        args.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number : null;
}
