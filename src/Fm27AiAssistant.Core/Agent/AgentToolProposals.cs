using System.Text.Json;
using System.Text.Json.Nodes;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Agent;

internal sealed partial class AgentToolExecutor
{
    /// <summary>
    /// Builds one staged proposal. The caller owns the live snapshot, so a batch can reuse a single
    /// snapshot for every item instead of capturing one per item.
    /// </summary>
    internal async Task<ActionProposal> BuildProposal(string name, JsonElement args, GameSnapshot live,
        CancellationToken cancellationToken)
    {
        if (name == "propose_batch")
            return await BuildBatchProposalAsync(args, live, cancellationToken);
        if (name == "propose_tactic_change")
            return await BuildTacticProposalAsync(args, live, cancellationToken);
        if (name == "propose_set_piece_change")
            return await BuildSetPieceProposalAsync(args, live, cancellationToken);
        if (await TryBuildV101ProposalAsync(name, args, live, cancellationToken) is { } v101Proposal)
            return v101Proposal;
        if (await TryBuildV200ProposalAsync(name, args, live, cancellationToken) is { } v200Proposal)
            return v200Proposal;
        if (name == "propose_live_tweak")
        {
            var id = Required(args, "tweak_id");
            var turnOff = Flag(args, "turn_off", false);
            return LiveMatchAnalyzer.BuildTweakProposal(live, id, turnOff, Required(args, "rationale"));
        }
        if (name == "propose_player_tweak")
        {
            return LiveMatchAnalyzer.BuildPlayerTweakProposal(live,
                Required(args, "tweak_id"), args.GetProperty("slot_index").GetInt32(),
                args.GetProperty("player_id").GetInt32(), Flag(args, "turn_off", false),
                Required(args, "rationale"));
        }
        if (name == "propose_match_substitution")
        {
            var slot = args.GetProperty("slot_index").GetInt32();
            var offId = args.GetProperty("off_player_id").GetInt32();
            var onId = args.GetProperty("on_player_id").GetInt32();
            var leaving = MatchInjuryRules.SubstitutionTargetName(live.Match, slot, offId)
                ?? throw new InvalidOperationException("The outgoing player no longer occupies the selected live slot.");
            if (live.Match.UsedSubstituteIds.Contains(onId))
                throw new InvalidOperationException(_english
                    ? $"Substitute #{onId} has already played in this match. Choose an unused player from the live bench."
                    : $"替补 #{onId} 本场已经出场，请从最新的 bench 选择未出场的球员。");
            var entering = MatchBench.EligibleIncoming(live.Match, onId)
                ?? throw new InvalidOperationException("The incoming player is unavailable. Check the live bench and pending substitutions.");
            var reason = Required(args, "rationale");
            var title = _english ? $"Substitute {entering.Name} for {leaving}" : $"用{entering.Name}换下{leaving}";
            return new ActionProposal
            {
                SaveBranchKey = live.Save.SaveBranchKey,
                Category = "LiveMatch",
                Title = title,
                Rationale = reason,
                ExpectedMatchFingerprint = live.Match.StateFingerprint,
                ProposedAtMatchMinute = live.Match.Minute,
                ProposedAtScore = $"{live.Match.HomeScore}-{live.Match.AwayScore}",
                Steps =
                {
                    new ActionStep
                    {
                        Kind = AssistantActionKind.MakeMatchSubstitution,
                        Title = title,
                        RequiresDuringMatch = true,
                        TargetPlayerId = onId,
                        Parameters = new Dictionary<string, string>
                        {
                            ["slotIndex"] = slot.ToString(),
                            ["offPlayerId"] = offId.ToString()
                        },
                        Diff = new ActionDiffItem
                        {
                            Target = _english ? "Match lineup" : "场上阵容",
                            Field = _english ? $"Slot {slot + 1}" : $"场上第 {slot + 1} 位",
                            Before = leaving, After = entering.Name, Reason = reason
                        }
                    }
                }
            };
        }
        if (name == "propose_setup_wizard")
        {
            var tactics = Required(args, "target") switch
            {
                "tactics" => true,
                "set_pieces" => false,
                _ => throw new ArgumentException("target must be tactics or set_pieces.")
            };
            var kind = tactics ? AssistantActionKind.InitializeTacticAndLineup : AssistantActionKind.InitializeSetPieces;
            var title = tactics ? (_english ? "Initialize tactic and lineup" : "初始化战术与阵容")
                : (_english ? "Initialize set pieces" : "初始化定位球");
            var setup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (tactics)
            {
                setup["style"] = Read(args, "style") ?? string.Empty;
                setup["ipFormation"] = Read(args, "ip_formation") ?? string.Empty;
                setup["oopFormation"] = Read(args, "oop_formation") ?? string.Empty;
                setup["quickPick"] = Flag(args, "quick_pick", false) ? "true" : "false";
            }
            var rationale = _english ? "Complete the setup through FM27's wizard." : "使用 FM27 原生向导完成当前设置。";
            var beforeSummary = _english ? "Setup required" : "待初始化";
            if (tactics && live.Tactic.TacticSlots.Any(s => s.Valid))
            {
                var creation = TacticCreationRules.CanCreateNewTacticInEmptySlot(live.Tactic);
                if (creation.Allowed && creation.TargetSlot > 1)
                {
                    title = _english ? $"Create new tactic in slot {creation.TargetSlot}" : $"在空槽位 {creation.TargetSlot} 新建战术";
                    beforeSummary = _english ? $"Slot {creation.TargetSlot} empty" : $"槽位 {creation.TargetSlot} 为空";
                }
            }
            var after = string.Join(" / ", setup.Where(pair => pair.Key != "quickPick" && pair.Value.Length > 0).Select(pair => pair.Value));
            if (after.Length == 0) after = _english ? "Use wizard defaults" : "使用向导默认选项";
            if (tactics && setup["quickPick"] == "true") after += _english ? " · Quick Pick" : " · 快速选人";
            return Single(live, kind, title, rationale, setup, null, beforeSummary, after);
        }

        var proposedKind = Required(args, "action_kind");
        if (!Enum.TryParse<AssistantActionKind>(proposedKind, true, out var action) ||
            action.ToString().Equals(proposedKind, StringComparison.OrdinalIgnoreCase) == false ||
            action is not (AssistantActionKind.ApplyPreMatchLineupSlot or AssistantActionKind.ApplyPreMatchRole
                or AssistantActionKind.ApplyPreMatchTacticSlot or AssistantActionKind.ApplyPreMatchTeamInstruction
                or AssistantActionKind.ApplyTeamTrainingSession or AssistantActionKind.ApplyIndividualTraining
                or AssistantActionKind.ApplyTeamTrainingIntensity or AssistantActionKind.ClearIndividualTraining))
        {
            throw new ArgumentException("Unsupported action_kind.");
        }

        if (args.TryGetProperty("target_player_ids", out var idsElement))
            return await BuildIndividualTrainingBatchAsync(args, idsElement, action, live, cancellationToken);

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (args.TryGetProperty("parameters", out var raw))
        {
            foreach (var property in raw.EnumerateObject())
            {
                parameters[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => property.Value.GetRawText(),
                    _ => throw new ArgumentException("Action parameters must be scalar.")
                };
            }
        }
        var playerId = args.TryGetProperty("target_player_id", out var target) ? target.GetInt32() : (int?)null;
        var before = Read(args, "before");
        var afterValue = Read(args, "after");
        if (action == AssistantActionKind.ApplyIndividualTraining)
        {
            var plan = live.Training.IndividualPlans.FirstOrDefault(p => p.PlayerId == playerId);
            var role = parameters.GetValueOrDefault("positionRoleFocus");
            if (int.TryParse(parameters.GetValueOrDefault("intensityLevel"), out var intensity))
            {
                parameters["part"] = "intensity";
                parameters["value"] = intensity.ToString();
                before = plan?.IsIntensityAutomatic == true ? (_english ? "Automatic" : "自动") : plan?.Intensity ?? before;
                afterValue = IndividualIntensityName(intensity);
            }
            else if (!string.IsNullOrWhiteSpace(role))
            {
                parameters["part"] = parameters.GetValueOrDefault("phase") == "oop" ? "oop" : "role";
                parameters["value"] = role;
                before = plan?.PositionRoleFocus ?? before;
                afterValue = role;
            }
            else if (parameters.GetValueOrDefault("additionalFocus") is { Length: > 0 } focus)
            {
                before = plan?.AdditionalFocus ?? before;
                afterValue = focus;
            }
        }
        if (action == AssistantActionKind.ApplyTeamTrainingSession)
        {
            var slot = FindTrainingSlot(live, parameters);
            if (slot is not null)
            {
                parameters["dayOfWeek"] = slot.DayOfWeek;
                parameters["date"] = slot.Date;
                before = slot.SessionName;
            }
            afterValue = parameters.GetValueOrDefault("sessionName", afterValue ?? string.Empty);
        }
        if (action == AssistantActionKind.ApplyTeamTrainingIntensity &&
            int.TryParse(parameters.GetValueOrDefault("conditionBand"), out var band) &&
            int.TryParse(parameters.GetValueOrDefault("level"), out var level))
        {
            var setting = live.Training.TeamIntensitySettings.FirstOrDefault(s => s.ConditionBand == band);
            before = setting?.DisplayName ?? before;
            afterValue = TeamIntensityName(level);
        }
        if (action == AssistantActionKind.ClearIndividualTraining)
        {
            var plan = live.Training.IndividualPlans.FirstOrDefault(p => p.PlayerId == playerId);
            var part = (parameters.GetValueOrDefault("part") ?? "focus").Trim().ToLowerInvariant();
            before = part switch
            {
                "intensity" => plan?.IsIntensityAutomatic == true ? (_english ? "Automatic" : "自动") : plan?.Intensity,
                "role" => plan?.PositionRoleFocus,
                "oop" => plan?.PositionRoleFocus,
                _ => plan?.AdditionalFocus
            };
            afterValue = part switch
            {
                "intensity" => _english ? "Automatic" : "自动",
                _ => _english ? "None" : "无"
            };
        }
        if (action == AssistantActionKind.ApplyPreMatchLineupSlot && int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var slotIndex))
        {
            var slot = live.Tactic.Starters.Concat(live.Tactic.Bench).FirstOrDefault(s => s.SlotIndex == slotIndex);
            before = slot?.PlayerName ?? (_english ? "Empty" : "空");
            var player = live.Squad.FirstOrDefault(p => p.PlayerId == playerId)
                ?? throw new InvalidOperationException("A current squad player ID is required.");
            if (!parameters.TryGetValue("playerName", out var expectedName) || string.IsNullOrWhiteSpace(expectedName))
                throw new ArgumentException("Lineup changes require the exact player_name from get_squad.");
            if (!PreMatchSelection.MatchesName(player, expectedName))
                throw new InvalidOperationException($"球员编号与姓名不符。当前为 {PreMatchSelection.Identity(player)}，请从 get_squad 重新核对目标球员。");
            parameters["playerName"] = player.Name;
            parameters["playerPosition"] = player.Position ?? string.Empty;
            afterValue = PreMatchSelection.Identity(player);
        }
        if (action == AssistantActionKind.ApplyPreMatchRole && int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var roleSlotIndex))
        {
            var slot = live.Tactic.Starters.FirstOrDefault(s => s.SlotIndex == roleSlotIndex);
            before = parameters.GetValueOrDefault("phase") == "oop" ? slot?.OutOfPossessionRole : slot?.InPossessionRole;
            afterValue = parameters.GetValueOrDefault("role") ?? parameters.GetValueOrDefault("value");
        }
        return Single(live, action, Required(args, "title"), Required(args, "rationale"), parameters, playerId,
            before ?? (_english ? "Current setting" : "当前设置"), afterValue ?? (_english ? "Proposed setting" : "拟改设置"));
    }

    /// <summary>Upper bound for one batch: staged items and flattened steps alike.</summary>
    internal const int MaxBatchItems = 30;

    /// <summary>
    /// Stages several existing propose_* tools as ONE ordered multi-step proposal so the player confirms a
    /// single decision. Every item is built against the same live snapshot and the same memoised staging
    /// reads, so the batch costs one game round trip instead of one per item.
    /// </summary>
    internal async Task<ActionProposal> BuildBatchProposalAsync(JsonElement args, GameSnapshot live,
        CancellationToken cancellationToken)
    {
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var subProposals = new List<ActionProposal>();
        foreach (var (itemTool, normalized) in ResolveBatchItems(args, title, rationale))
            subProposals.Add(await BuildProposal(itemTool, normalized, live, cancellationToken));

        var steps = subProposals.SelectMany(proposal => proposal.Steps).ToList();
        if (steps.Count > MaxBatchItems) throw new ArgumentException($"A batch accepts at most {MaxBatchItems} steps.");
        ValidateBatchMatchMode(steps);
        ValidateBatchSubstitutions(steps, live);
        return MergeBatchProposal(subProposals, steps, live, title, rationale);
    }

    // Validate the entire batch before any item can perform staging reads or reserve a write.
    internal static List<(string Tool, JsonElement Arguments)> ResolveBatchItems(JsonElement args, string title, string rationale)
    {
        if (!args.TryGetProperty("items", out var itemsElement) || itemsElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("items must be an array of {tool, arguments} objects.");
        var count = itemsElement.GetArrayLength();
        if (count == 0) throw new ArgumentException("A batch needs at least one item.");
        if (count > MaxBatchItems) throw new ArgumentException($"A batch accepts at most {MaxBatchItems} items.");

        var items = new List<(string Tool, JsonElement Arguments)>(count);
        var lineupSlots = new HashSet<int>();
        var lineupPlayers = new HashSet<int>();
        var hasOfferResponse = false;
        foreach (var item in itemsElement.EnumerateArray())
        {
            try
            {
                var resolved = ResolveBatchItem(item, title, rationale, items.Count);
                // Picking a substitute can swap both players. Only the requested destinations
                // must be unique, regardless of where each player currently sits.
                if (resolved.Tool == "propose_squad_or_training_action" &&
                    Read(resolved.Arguments, "action_kind") == nameof(AssistantActionKind.ApplyPreMatchLineupSlot))
                {
                    if (!resolved.Arguments.TryGetProperty("target_player_id", out var target) ||
                        !resolved.Arguments.TryGetProperty("parameters", out var parameters))
                        throw new ArgumentException("A lineup pick requires a player and slot.");
                    var slots = parameters.EnumerateObject()
                        .Where(p => p.Name.Equals("slotIndex", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (slots.Length != 1 || !int.TryParse(slots[0].Value.ToString(), out var slot) ||
                        slot is < 0 or >= PreMatchSelection.SlotCount)
                        throw new ArgumentException("A lineup pick requires one valid slotIndex.");
                    if (!lineupSlots.Add(slot))
                        throw new ArgumentException($"Two lineup picks target the same slot ({slot}).");
                    var player = target.GetInt32();
                    if (!lineupPlayers.Add(player))
                        throw new ArgumentException($"The same player (#{player}) cannot occupy two lineup slots.");
                }
                // Replying can reorder both player cards and offer rows, including other players.
                if (resolved.Tool == "propose_transfer_offer_response")
                {
                    if (hasOfferResponse)
                        throw new ArgumentException("Reply to one transfer offer at a time. After each reply, refresh " +
                            "get_transfers_and_contracts(section=offers) and verify the player, club, terms and current offer_id.");
                    hasOfferResponse = true;
                }
                items.Add(resolved);
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException($"Batch item {items.Count + 1}: {ex.Message}", ex);
            }
        }
        return items;
    }

    private static (string Tool, JsonElement Arguments) ResolveBatchItem(JsonElement item, string title, string rationale, int index)
    {
        if (item.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Item must be an object.");
        if (!item.TryGetProperty("tool", out var toolElement) || toolElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(toolElement.GetString()))
            throw new ArgumentException("Item needs a tool name.");
        var itemTool = toolElement.GetString()!.Trim();
        if (itemTool == "propose_batch")
            throw new ArgumentException("A batch cannot contain another batch.");
        var consolidated = McpToolConsolidation.TryGetDefinition(itemTool, out var mcpDefinition) &&
            McpToolConsolidation.IsConsolidatedProposal(itemTool);
        if (!consolidated && (!AgentToolRegistry.IsProposal(itemTool) || !AgentToolRegistry.Tools.Any(tool => tool.Name == itemTool)))
            throw new ArgumentException($"'{itemTool}' is not a proposal tool.");
        if (!item.TryGetProperty("arguments", out var itemArguments) || itemArguments.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Item needs an arguments object.");
        var normalized = NormalizeBatchItem(itemTool, itemArguments, title, rationale, index);
        if (consolidated)
        {
            normalized = EnsureConsolidatedText(normalized, mcpDefinition.ParametersJsonSchema, title, rationale, index);
            GameToolCatalog.ValidateArguments(mcpDefinition.ParametersJsonSchema, normalized);
            if (itemTool == "propose_tactic_change" && Read(normalized, "operation") == "batch")
                throw new ArgumentException("A batch cannot contain another batch.");
            McpArgumentRules.Check(itemTool, normalized);
            (itemTool, normalized) = McpToolConsolidation.Resolve(itemTool, normalized);
            if (itemTool == "propose_batch") throw new ArgumentException("Nested batch after projection.");
        }
        GameToolCatalog.ValidateToolArguments(itemTool, normalized);
        if (!consolidated) McpArgumentRules.Check(itemTool, normalized);
        return (itemTool, normalized);
    }

    /// <summary>
    /// Fills in the inherited batch title and rationale for a consolidated propose_* item whose own schema
    /// requires them, so the item validates before it is resolved to its underlying registry tool.
    /// </summary>
    private static JsonElement EnsureConsolidatedText(JsonElement arguments, string schemaJson, string batchTitle,
        string batchRationale, int index)
    {
        using var schema = JsonDocument.Parse(schemaJson);
        var required = schema.RootElement.GetProperty("required").EnumerateArray()
            .Select(value => value.GetString()!).ToHashSet(StringComparer.Ordinal);
        var normalized = new JsonObject();
        foreach (var property in arguments.EnumerateObject()) normalized[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        var missingTitle = IsBlank(normalized["title"]);
        var missingRationale = IsBlank(normalized["rationale"]);
        if (required.Contains("title") && missingTitle) normalized["title"] = $"{batchTitle} [{index + 1}]";
        if (required.Contains("rationale") && missingRationale) normalized["rationale"] = batchRationale;
        using var document = JsonDocument.Parse(normalized.ToJsonString());
        return document.RootElement.Clone();
    }

    private static bool IsBlank(JsonNode? node) =>
        node is null || (node is JsonValue value && value.TryGetValue<string>(out var text) && string.IsNullOrWhiteSpace(text));

    private static JsonElement NormalizeBatchItem(string itemTool, JsonElement itemArguments, string batchTitle,
        string batchRationale, int index)
    {
        var normalized = new JsonObject();
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var blank = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in itemArguments.EnumerateObject())
        {
            present.Add(property.Name);
            normalized[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            if (property.Value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(property.Value.GetString()))
                blank.Add(property.Name);
        }
        if (ToolRequiresArgument(itemTool, "title") && (!present.Contains("title") || blank.Contains("title")))
            normalized["title"] = $"{batchTitle} [{index + 1}]";
        if (ToolRequiresArgument(itemTool, "rationale") && (!present.Contains("rationale") || blank.Contains("rationale")))
            normalized["rationale"] = batchRationale;
        using var document = JsonDocument.Parse(normalized.ToJsonString());
        return document.RootElement.Clone();
    }

    private static bool ToolRequiresArgument(string toolName, string argumentName)
    {
        var definition = AgentToolRegistry.Tools.FirstOrDefault(tool => tool.Name == toolName);
        if (definition is null) return false;
        using var document = JsonDocument.Parse(definition.ParametersJsonSchema);
        if (!document.RootElement.TryGetProperty("required", out var required)) return false;
        return required.EnumerateArray().Any(value => value.GetString() == argumentName);
    }

    /// <summary>A batch may only stage changes that share the same match context.</summary>
    private static void ValidateBatchMatchMode(List<ActionStep> steps)
    {
        if (steps.Any(step => step.RequiresDuringMatch) && steps.Any(step => step.RequiresOutsideMatch))
            throw new ArgumentException("A batch cannot mix in-match and outside-match changes.");
    }

    /// <summary>
    /// A live batch may not reuse a substitution slot, an outgoing player or an incoming player, and may not
    /// ask for more substitutions than FM27 still allows.
    /// </summary>
    private static void ValidateBatchSubstitutions(List<ActionStep> steps, GameSnapshot live)
    {
        var substitutions = steps.Where(step => step.Kind == AssistantActionKind.MakeMatchSubstitution).ToList();
        if (substitutions.Count == 0) return;
        var slots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outgoing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var incoming = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in substitutions)
        {
            var slot = step.Parameters.GetValueOrDefault("slotIndex");
            if (!string.IsNullOrWhiteSpace(slot) && !slots.Add(slot))
                throw new ArgumentException($"Two substitutions target the same slot ({slot}).");
            var offPlayer = step.Parameters.GetValueOrDefault("offPlayerId");
            if (!string.IsNullOrWhiteSpace(offPlayer) && !outgoing.Add(offPlayer))
                throw new ArgumentException($"Two substitutions replace the same player ({offPlayer}).");
            if (step.TargetPlayerId is > 0 && !incoming.Add(step.TargetPlayerId.Value.ToString()))
                throw new ArgumentException($"The same substitute ({step.TargetPlayerId}) cannot enter twice.");
        }
        if (live.Match.SubsRemaining is { } remaining && substitutions.Count > remaining)
            throw new ArgumentException($"The batch stages {substitutions.Count} substitutions but only {remaining} remain.");
    }

    /// <summary>Merges the staged sub-proposals into one proposal that keeps the batch's own title and rationale.</summary>
    private static ActionProposal MergeBatchProposal(List<ActionProposal> subProposals, List<ActionStep> steps,
        GameSnapshot live, string title, string rationale)
    {
        var duringMatch = steps.Any(step => step.RequiresDuringMatch);
        var warnings = subProposals.SelectMany(proposal => proposal.PreApplyWarnings)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new ActionProposal
        {
            SaveBranchKey = live.Save.SaveBranchKey,
            Category = duringMatch ? subProposals[0].Category : ResolveBatchCategory(subProposals),
            Title = title,
            Rationale = rationale,
            ExpectedMatchFingerprint = duringMatch ? live.Match.StateFingerprint : null,
            ProposedAtMatchMinute = duringMatch ? live.Match.Minute : null,
            ProposedAtScore = duringMatch ? $"{live.Match.HomeScore}-{live.Match.AwayScore}" : null,
            Steps = steps,
            PreApplyWarnings = warnings
        };
    }

    /// <summary>
    /// Expands the <c>target_player_ids</c> batch shortcut into one sub-proposal per player, so a single
    /// individual-training change can cover several players without spelling out one propose_batch item each.
    /// Each step reads its own player's live plan and is validated on its own before the merge.
    /// </summary>
    private async Task<ActionProposal> BuildIndividualTrainingBatchAsync(JsonElement args, JsonElement idsElement,
        AssistantActionKind action, GameSnapshot live, CancellationToken cancellationToken)
    {
        if (args.TryGetProperty("target_player_id", out _))
            throw new ArgumentException("Provide either target_player_id or target_player_ids, not both.");
        if (action is not (AssistantActionKind.ApplyIndividualTraining or AssistantActionKind.ClearIndividualTraining))
            throw new ArgumentException("target_player_ids is only supported for ApplyIndividualTraining and ClearIndividualTraining.");
        if (idsElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("target_player_ids must be an array of player IDs.");

        var rawIds = idsElement.EnumerateArray().ToList();
        if (rawIds.Count == 0)
            throw new ArgumentException("target_player_ids needs at least one player ID.");
        if (rawIds.Count > MaxBatchItems)
            throw new ArgumentException($"target_player_ids accepts at most {MaxBatchItems} player IDs.");

        var playerIds = new List<int>();
        var seen = new HashSet<int>();
        foreach (var element in rawIds)
        {
            if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var id) || id <= 0)
                throw new ArgumentException("target_player_ids must contain positive integer player IDs.");
            if (!seen.Add(id))
                throw new ArgumentException($"target_player_ids repeats player {id}.");
            playerIds.Add(id);
        }

        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var subProposals = new List<ActionProposal>();
        for (var index = 0; index < playerIds.Count; index++)
        {
            var id = playerIds[index];
            var perPlayer = new JsonObject();
            foreach (var property in args.EnumerateObject())
            {
                if (property.Name.Equals("target_player_ids", StringComparison.OrdinalIgnoreCase)) continue;
                perPlayer[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            }
            perPlayer["target_player_id"] = id;
            var playerName = live.Squad.FirstOrDefault(p => p.PlayerId == id)?.Name;
            perPlayer["title"] = string.IsNullOrWhiteSpace(playerName) ? $"{title} [{index + 1}]" : $"{title} · {playerName}";

            using var document = JsonDocument.Parse(perPlayer.ToJsonString());
            var subProposal = await BuildProposal("propose_squad_or_training_action", document.RootElement.Clone(),
                live, cancellationToken);
            ValidateProposal(subProposal, live);
            subProposals.Add(subProposal);
        }

        var steps = subProposals.SelectMany(proposal => proposal.Steps).ToList();
        if (steps.Count > MaxBatchItems)
            throw new ArgumentException($"A batch accepts at most {MaxBatchItems} steps.");
        return MergeBatchProposal(subProposals, steps, live, title, rationale);
    }

    private static string ResolveBatchCategory(List<ActionProposal> subProposals)
    {
        var categories = subProposals.Select(proposal => proposal.Category)
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (categories.Count == 1) return categories[0];
        if (categories.Any(category => category.Equals("PreMatch", StringComparison.OrdinalIgnoreCase)))
            return "PreMatch";
        return "Batch";
    }

    private static ActionProposal Single(GameSnapshot live, AssistantActionKind action, string title, string rationale,
        Dictionary<string, string> parameters, int? player, string before, string after)
    {
        var duringMatch = live.Match.IsDuringMatch && IsTacticalInstruction(action);
        return new()
        {
            SaveBranchKey = live.Save.SaveBranchKey,
            ExpectedMatchFingerprint = duringMatch ? live.Match.StateFingerprint : null,
            Category = duringMatch ? "Match" : action is AssistantActionKind.ApplyTeamTrainingSession or AssistantActionKind.ApplyIndividualTraining
                or AssistantActionKind.ApplyTeamTrainingIntensity or AssistantActionKind.ClearIndividualTraining
                or AssistantActionKind.SetTrainingWeekStyle or AssistantActionKind.ManageCoachAssignments
                or AssistantActionKind.ManageMentoringGroups or AssistantActionKind.ManagePlayerTrait
                ? "Training" : "PreMatch",
            Title = title,
            Rationale = rationale,
            Steps = new List<ActionStep>
            {
                new()
                {
                    Kind = action, Title = title, RequiresDuringMatch = duringMatch, RequiresOutsideMatch = !duringMatch, Parameters = parameters, TargetPlayerId = player,
                    Diff = new ActionDiffItem { Target = "FM27", Field = title, Before = before, After = after, Reason = rationale }
                }
            }
        };

    }

    /// <summary>
    /// Actions FM27 accepts while a match is running: team/player instructions plus the in-match mentality
    /// dropdown and tactic-slot switch. Everything else stays pre-match only.
    /// </summary>
    private static bool IsTacticalInstruction(AssistantActionKind kind) =>
        kind is AssistantActionKind.ApplyPreMatchTeamInstruction or AssistantActionKind.ApplyPlayerInstruction
            or AssistantActionKind.SetTacticMentality or AssistantActionKind.SwitchTacticSlot or AssistantActionKind.ApplyPreMatchRole;

    private async Task<ActionProposal> BuildTacticProposalAsync(JsonElement args, GameSnapshot live,
        CancellationToken cancellationToken)
    {
        if (string.Equals(Required(args, "operation"), "batch", StringComparison.OrdinalIgnoreCase))
            return await BuildTacticBatchProposalAsync(args, live, cancellationToken);
        return await BuildSingleTacticProposalAsync(args, live, cancellationToken);
    }

    /// <summary>Stages one tactic change; the "batch" operation is handled by the caller.</summary>
    private async Task<ActionProposal> BuildSingleTacticProposalAsync(JsonElement args, GameSnapshot live,
        CancellationToken cancellationToken)
    {
        var operation = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        AssistantActionKind kind;
        string before;
        string after;

        TacticSlotInfo Slot(int number)
        {
            var slot = live.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == number)
                ?? throw new InvalidOperationException($"FM27 has no tactic slot {number}.");
            if (!slot.AvailabilityKnown)
                throw new InvalidOperationException($"FM27 has not finished reading tactic slot {number}. Retry after the tactics page is ready.");
            return slot;
        }

        switch (operation)
        {
            case "set_style":
            {
                if (string.IsNullOrWhiteSpace(live.Tactic.InPossessionFormation))
                    throw new InvalidOperationException("This save has no tactic to change.");
                var style = Required(args, "style");
                kind = AssistantActionKind.SetTacticStyle;
                parameters["style"] = style;
                before = live.Tactic.TacticalStyle;
                after = style;
                break;
            }
            case "set_mentality":
            {
                var duringMatch = live.Match.IsDuringMatch;
                if (string.IsNullOrWhiteSpace(live.Tactic.InPossessionFormation) &&
                    !(duringMatch && (!string.IsNullOrWhiteSpace(live.Match.Mentality) || live.Match.TacticSlots.Count > 0)))
                    throw new InvalidOperationException("This save has no tactic to change.");
                var mentality = Required(args, "mentality");
                kind = AssistantActionKind.SetTacticMentality;
                parameters["mentality"] = mentality;
                // During a match the match-bar dropdown is authoritative, so prefer what FM27 shows there.
                before = duringMatch && !string.IsNullOrWhiteSpace(live.Match.Mentality)
                    ? live.Match.Mentality!
                    : live.Tactic.Mentality;
                after = mentality;
                break;
            }
            case "set_team_instruction":
            {
                if (string.IsNullOrWhiteSpace(live.Tactic.InPossessionFormation))
                    throw new InvalidOperationException("This save has no tactic to change.");
                var instructionId = RequiredInt(args, "instruction_id");
                var optionId = RequiredInt(args, "option_id");
                var detail = await CachedTacticDetailAsync(cancellationToken)
                    ?? throw new InvalidOperationException("FM27 did not return the team instructions. Open the tactics page and retry.");
                if (!string.IsNullOrWhiteSpace(detail.Error)) throw new InvalidOperationException(detail.Error);
                var setting = detail.TeamInstructions.FirstOrDefault(i => i.Id == instructionId)
                    ?? throw new InvalidOperationException($"FM27 has no team instruction {instructionId}.");
                if (setting.Options.Count > 0 && setting.Options.All(o => o.Id != optionId))
                    throw new InvalidOperationException($"Instruction {setting.Name} has no option {optionId}.");
                kind = AssistantActionKind.ApplyPreMatchTeamInstruction;
                parameters["instructionId"] = instructionId.ToString();
                parameters["optionId"] = optionId.ToString();
                parameters["instructionName"] = setting.Name;
                before = setting.Value;
                after = setting.Options.FirstOrDefault(o => o.Id == optionId)?.Name ?? optionId.ToString();
                break;
            }
            case "set_player_instruction":
            {
                if (string.IsNullOrWhiteSpace(live.Tactic.InPossessionFormation))
                    throw new InvalidOperationException("This save has no tactic to change.");
                var slotIndex = RequiredInt(args, "slot_index");
                var instructionId = RequiredInt(args, "instruction_id");
                var optionId = RequiredInt(args, "option_id");
                if (slotIndex is < 0 or > 10)
                    throw new ArgumentException("slot_index must be 0-10.");
                var detail = await CachedTacticDetailAsync(cancellationToken)
                    ?? throw new InvalidOperationException("FM27 did not return the player instructions. Open the tactics page and retry.");
                if (!string.IsNullOrWhiteSpace(detail.Error)) throw new InvalidOperationException(detail.Error);
                var slot = detail.Players.FirstOrDefault(p => p.SlotIndex == slotIndex)
                    ?? throw new InvalidOperationException($"FM27 returned no player instructions for slot {slotIndex}.");
                var setting = slot.Instructions.FirstOrDefault(i => i.Id == instructionId)
                    ?? throw new InvalidOperationException($"FM27 has no player instruction {instructionId}.");
                if (setting.Locked)
                    throw new InvalidOperationException($"{setting.Name} is fixed by the role; change the role instead.");
                if (setting.Options.Count > 0 && setting.Options.All(o => o.Id != optionId))
                    throw new InvalidOperationException($"Instruction {setting.Name} has no option {optionId}.");
                kind = AssistantActionKind.ApplyPlayerInstruction;
                parameters["slotIndex"] = slotIndex.ToString();
                parameters["instructionId"] = instructionId.ToString();
                parameters["optionId"] = optionId.ToString();
                parameters["instructionName"] = setting.Name;
                before = setting.Value;
                after = setting.Options.FirstOrDefault(o => o.Id == optionId)?.Name ?? optionId.ToString();
                break;
            }
            case "switch_slot":
            {
                var number = RequiredInt(args, "slot");
                if (number is < 1 or > 3)
                    throw new ArgumentException("slot must be 1-3.");
                var target = Slot(number);
                if (!target.Valid)
                    throw new InvalidOperationException($"Tactic slot {number} is empty.");
                if (target.Active || (live.Match.IsDuringMatch && live.Match.ActiveTacticSlot == number))
                    throw new InvalidOperationException($"Tactic slot {number} is already active.");
                var active = live.Tactic.TacticSlots.FirstOrDefault(s => s.Active);
                kind = AssistantActionKind.SwitchTacticSlot;
                parameters["slot"] = number.ToString();
                before = active?.Name ?? live.Tactic.TacticName;
                after = target.Name;
                break;
            }
            case "copy_slot":
            {
                var sourceNumber = RequiredInt(args, "source_slot");
                var targetNumber = RequiredInt(args, "target_slot");
                var source = Slot(sourceNumber);
                if (!source.Valid)
                    throw new InvalidOperationException($"Tactic slot {sourceNumber} is empty.");
                if (Slot(targetNumber).Valid)
                    throw new InvalidOperationException($"Tactic slot {targetNumber} already holds a tactic.");
                if (live.Tactic.TacticCount is > 0 and >= 3)
                    throw new InvalidOperationException("All three tactic slots are taken; clear one first.");
                kind = AssistantActionKind.CopyTacticSlot;
                parameters["sourceSlot"] = sourceNumber.ToString();
                parameters["targetSlot"] = targetNumber.ToString();
                before = $"Slot {targetNumber}: empty";
                after = $"Slot {targetNumber}: copy of {source.Name}";
                break;
            }
            case "clear_slot":
            {
                var number = RequiredInt(args, "slot");
                var target = Slot(number);
                if (!target.Valid)
                    throw new InvalidOperationException($"Tactic slot {number} is empty.");
                if (live.Tactic.TacticCount is > 0 and <= 1)
                    throw new InvalidOperationException("The last tactic cannot be cleared.");
                var expected = Required(args, "expected_current");
                if (!target.Name.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Tactic slot {number} now holds '{target.Name}', not '{expected}'.");
                kind = AssistantActionKind.ClearTacticSlot;
                parameters["slot"] = number.ToString();
                parameters["expectedCurrent"] = expected.Trim();
                before = target.Name;
                after = "Empty";
                break;
            }
            case "delete_file":
            {
                var fileName = Required(args, "file_name").Trim();
                if (fileName.Length == 0 || fileName.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 ||
                    fileName.Contains("..", StringComparison.Ordinal))
                    throw new ArgumentException("file_name must be a plain .fmf file name.");
                if (!fileName.EndsWith(".fmf", StringComparison.OrdinalIgnoreCase))
                    fileName += ".fmf";
                kind = AssistantActionKind.DeleteSavedTactic;
                parameters["fileName"] = fileName;
                before = fileName;
                after = "Deleted from the game's tactics folder";
                break;
            }
            default:
                throw new ArgumentException("Unsupported tactic operation.");
        }

        return Single(live, kind, title, rationale, parameters, null, before, after);
    }

    /// <summary>The tactic operations a batch may repeat; "batch" itself is not repeatable.</summary>
    private static readonly HashSet<string> TacticBatchOperations = new(StringComparer.OrdinalIgnoreCase)
    {
        "set_style", "set_mentality", "set_team_instruction", "set_player_instruction",
        "switch_slot", "copy_slot", "clear_slot", "delete_file"
    };

    /// <summary>
    /// Stages an ordered list of tactic changes as ONE multi-step proposal, reusing the live snapshot and the
    /// memoised tactic detail read for every change.
    /// </summary>
    private async Task<ActionProposal> BuildTacticBatchProposalAsync(JsonElement args, GameSnapshot live,
        CancellationToken cancellationToken)
    {
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        if (!args.TryGetProperty("changes", out var changesElement) || changesElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("changes must be an array of tactic changes.");
        var changes = changesElement.EnumerateArray().ToList();
        if (changes.Count == 0) throw new ArgumentException("A tactic batch needs at least one change.");
        if (changes.Count > MaxBatchItems)
            throw new ArgumentException($"A tactic batch accepts at most {MaxBatchItems} changes.");

        var subProposals = new List<ActionProposal>();
        for (var index = 0; index < changes.Count; index++)
        {
            var change = changes[index];
            if (change.ValueKind != JsonValueKind.Object)
                throw new ArgumentException($"Tactic change {index + 1} must be an object.");
            if (!change.TryGetProperty("operation", out var operationElement) ||
                operationElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(operationElement.GetString()))
                throw new ArgumentException($"Tactic change {index + 1} needs an operation.");
            var operation = operationElement.GetString()!.Trim();
            if (string.Equals(operation, "batch", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A tactic batch cannot contain another batch.");
            if (!TacticBatchOperations.Contains(operation))
                throw new ArgumentException($"Unsupported tactic operation: {operation}.");
            var changeArgs = BuildTacticChangeArguments(args, change, operation, title, rationale, index);
            GameToolCatalog.ValidateToolArguments("propose_tactic_change", changeArgs);
            subProposals.Add(await BuildSingleTacticProposalAsync(changeArgs, live, cancellationToken));
        }

        var steps = subProposals.SelectMany(proposal => proposal.Steps).ToList();
        if (steps.Count > MaxBatchItems) throw new ArgumentException($"A tactic batch accepts at most {MaxBatchItems} steps.");
        ValidateBatchMatchMode(steps);
        return MergeBatchProposal(subProposals, steps, live, title, rationale);
    }

    /// <summary>The arguments each tactic operation reads, so a batch can inherit a misplaced outer value.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> TacticOperationArguments =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["set_style"] = new[] { "style" },
            ["set_mentality"] = new[] { "mentality" },
            ["set_team_instruction"] = new[] { "instruction_id", "option_id" },
            ["set_player_instruction"] = new[] { "slot_index", "instruction_id", "option_id" },
            ["switch_slot"] = new[] { "slot" },
            ["copy_slot"] = new[] { "source_slot", "target_slot" },
            ["clear_slot"] = new[] { "slot", "expected_current" },
            ["delete_file"] = new[] { "file_name" }
        };

    /// <summary>
    /// Builds one change's own arguments and inherits the batch title and rationale when the change leaves them
    /// out. A value the batch itself carries for the change's operation is used only when the change omits it.
    /// </summary>
    private static JsonElement BuildTacticChangeArguments(JsonElement batchArgs, JsonElement change, string operation,
        string title, string rationale, int index)
    {
        var merged = new JsonObject();
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var blank = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in change.EnumerateObject())
        {
            present.Add(property.Name);
            merged[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            if (property.Value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(property.Value.GetString()))
                blank.Add(property.Name);
        }
        var operationArguments = TacticOperationArguments.TryGetValue(operation, out var knownArguments)
            ? knownArguments
            : Array.Empty<string>();
        foreach (var key in operationArguments)
        {
            if (present.Contains(key)) continue;
            if (batchArgs.TryGetProperty(key, out var inherited))
                merged[key] = JsonNode.Parse(inherited.GetRawText());
        }
        merged["operation"] = operation;
        if (!present.Contains("title") || blank.Contains("title")) merged["title"] = $"{title} [{index + 1}]";
        if (!present.Contains("rationale") || blank.Contains("rationale")) merged["rationale"] = rationale;
        using var document = JsonDocument.Parse(merged.ToJsonString());
        return document.RootElement.Clone();
    }

    private async Task<ActionProposal> BuildSetPieceProposalAsync(JsonElement args, GameSnapshot live,
        CancellationToken cancellationToken)
    {
        var kindName = Required(args, "kind").Trim();
        var operation = Required(args, "operation");
        var title = Required(args, "title");
        var rationale = Required(args, "rationale");
        var overview = await CachedSetPiecesAsync(kindName, cancellationToken)
            ?? throw new InvalidOperationException("Open FM27's Set Pieces page first; set-piece routines are read from it.");
        if (!string.IsNullOrWhiteSpace(overview.Error))
            throw new InvalidOperationException(overview.Error);
        var routine = overview.Routines.FirstOrDefault(r => r.Kind.Equals(kindName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(overview.NavigationHint ??
                $"FM27 did not return a '{kindName}' routine. Open the Set Pieces page and retry.");

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["kind"] = routine.Kind,
            ["operation"] = operation
        };
        string before;
        string after;
        switch (operation)
        {
            case "set_delivery":
            {
                var delivery = Required(args, "delivery").Trim().ToLowerInvariant();
                if (delivery is not ("in" or "out"))
                    throw new ArgumentException("delivery must be in or out.");
                parameters["delivery"] = delivery;
                before = routine.Delivery ?? "Not readable";
                after = delivery == "in" ? "Inswinging" : "Outswinging";
                break;
            }
            case "set_aim":
            {
                var aim = Required(args, "aim").Trim();
                if (routine.AimChoices.Count == 0)
                    throw new InvalidOperationException("No aim choices exposed. Open the requested routine and read it again.");
                if (!routine.AimChoices.Any(choice => choice.Equals(aim, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"'{aim}' is not an aim for {routine.Kind}. Options: {string.Join(" · ", routine.AimChoices)}");
                parameters["aim"] = aim;
                before = routine.Aim ?? "Not readable";
                if (!string.IsNullOrWhiteSpace(routine.Aim)) parameters["before"] = routine.Aim;
                after = aim;
                break;
            }
            case "set_duty":
            {
                var place = Required(args, "place").Trim();
                var duty = Required(args, "duty").Trim();
                var dutySlot = routine.Duties.FirstOrDefault(d => d.Place.Equals(place, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"'{place}' is not a place in the {routine.Kind} routine. Places: {string.Join(", ", routine.Duties.Select(d => d.Place))}");
                if (dutySlot.Choices.Count > 0 &&
                    !dutySlot.Choices.Any(choice => choice.Equals(duty, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"'{duty}' is not a duty for {place}. Options: {string.Join(" · ", dutySlot.Choices)}");
                parameters["place"] = dutySlot.Place;
                parameters["duty"] = duty;
                var otherwise = Read(args, "otherwise");
                if (!string.IsNullOrWhiteSpace(otherwise)) parameters["otherwise"] = otherwise.Trim();
                before = $"{dutySlot.Task}{(string.IsNullOrWhiteSpace(dutySlot.Otherwise) ? string.Empty : " / " + dutySlot.Otherwise)}";
                after = $"{duty}{(string.IsNullOrWhiteSpace(otherwise) ? string.Empty : " / " + otherwise)}";
                break;
            }
            default:
                throw new ArgumentException("Unsupported set-piece operation.");
        }

        return Single(live, AssistantActionKind.ApplySetPieceRoutine, title, rationale, parameters, null, before, after);
    }

    private static int RequiredInt(JsonElement args, string key) =>
        args.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number : throw new ArgumentException($"Missing {key}.");

    internal static void ValidateProposal(ActionProposal proposal, GameSnapshot live)
    {
        if (!live.Save.IsLoaded || !live.CanApplyWrites || proposal.Steps.Count == 0)
            throw new InvalidOperationException("Load an active save before staging a game change.");

        foreach (var step in proposal.Steps)
        {
            var parameters = step.Parameters;
            if (parameters.ContainsKey("bindingPath"))
                throw new InvalidOperationException("Use the action's game parameters.");
            if (step.Kind == AssistantActionKind.ToggleTeamTacticalTweak)
            {
                if (!live.Match.IsDuringMatch || string.IsNullOrEmpty(live.Match.MatchId))
                    throw new InvalidOperationException("A live match with a known match ID is required.");
                var id = parameters.GetValueOrDefault("tweakId", string.Empty);
                var option = live.Match.AvailableTeamTweaks.FirstOrDefault(t => t.TweakId.Equals(id, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Tweak {id} is not available in this match.");
                var turningOff = parameters.GetValueOrDefault("turnOff")?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;
                var pending = live.Match.PendingTeamTweaks.Where(t => t.Operation.Equals("Apply", StringComparison.OrdinalIgnoreCase))
                    .Select(t => t.TweakId);
                var enabled = live.Match.ActiveTeamTweaks.Concat(pending).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!turningOff && (enabled.Contains(id) || option.ConflictsWith.Any(enabled.Contains)
                    || live.Match.AvailableTeamTweaks.Any(t => enabled.Contains(t.TweakId) &&
                        t.ConflictsWith.Contains(id, StringComparer.OrdinalIgnoreCase))))
                    throw new InvalidOperationException("This tweak is already enabled, pending, or conflicts with another active/pending tweak.");
                continue;
            }

            if (!Enum.IsDefined(typeof(AssistantActionKind), step.Kind))
                throw new InvalidOperationException("Unknown action kind.");

            if (step.Kind is AssistantActionKind.TogglePlayerTacticalTweak or AssistantActionKind.MakeMatchSubstitution)
                continue;

            if (live.Match.IsDuringMatch && !IsTacticalInstruction(step.Kind))
                throw new InvalidOperationException("The action is unavailable in the current match state.");

            if (step.Kind is AssistantActionKind.ApplyPreMatchLineupSlot or AssistantActionKind.ApplyIndividualTraining
                    or AssistantActionKind.ClearIndividualTraining &&
                (step.TargetPlayerId is not > 0 || !live.Squad.Any(p => p.PlayerId == step.TargetPlayerId)))
                throw new InvalidOperationException("A current squad player ID is required.");
            switch (step.Kind)
            {
                case AssistantActionKind.ApplyPreMatchLineupSlot:
                    if (!int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var slot) || slot is < 0 or >= PreMatchSelection.SlotCount)
                        throw new ArgumentException("A valid lineup slotIndex is required.");
                    break;
                case AssistantActionKind.ApplyPreMatchRole:
                    if (!int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var roleSlot) || roleSlot is < 0 or > 10)
                        throw new ArgumentException("A valid starter slotIndex (0-10) is required for a role change.");
                    if (step.TargetPlayerId is not > 0 ||
                        (live.Match.IsDuringMatch
                            ? !live.Match.KickoffLineup.Any(p => p.SelectionSlotIndex == roleSlot && p.PlayerId == step.TargetPlayerId)
                            : live.Tactic.Starters.All(slot => slot.SlotIndex != roleSlot || slot.PlayerId != step.TargetPlayerId)))
                        throw new InvalidOperationException("The role proposal requires the current player's ID in that slot.");
                    if (string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("role") ?? parameters.GetValueOrDefault("value")))
                        throw new ArgumentException("Specify the target role.");
                    var rolePhase = parameters.GetValueOrDefault("phase") ?? "ip";
                    if (rolePhase is not ("ip" or "oop"))
                        throw new ArgumentException("Role phase must be ip or oop.");
                    break;
                case AssistantActionKind.ApplyIndividualTraining:
                    if (parameters.GetValueOrDefault("part") == "intensity")
                    {
                        if (parameters.ContainsKey("additionalFocus") ||
                            !int.TryParse(parameters.GetValueOrDefault("value"), out var playerLevel) || playerLevel is < -1 or > 2 ||
                            live.Training.IndividualPlans.All(p => p.PlayerId != step.TargetPlayerId ||
                                p.CanEditIntensity != true || p.IntensityCode is null))
                            throw new InvalidOperationException("FM27 must expose an editable player intensity and a valid level.");
                    }
                    else if (string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("additionalFocus") ?? parameters.GetValueOrDefault("value")))
                        throw new ArgumentException("Specify an individual training focus, role or intensity.");
                    break;
                case AssistantActionKind.ApplyTeamTrainingIntensity:
                    if (!int.TryParse(parameters.GetValueOrDefault("conditionBand"), out var band) || band is < 0 or > 4 ||
                        !int.TryParse(parameters.GetValueOrDefault("level"), out var teamLevel) || teamLevel is < 0 or > 3 ||
                        live.Training.TeamIntensitySettings.All(setting => setting.ConditionBand != band))
                        throw new InvalidOperationException("FM27 must expose the team condition band and the requested level must be between 0 and 3.");
                    break;
                case AssistantActionKind.ApplyTeamTrainingSession:
                    var training = FindTrainingSlot(live, parameters);
                    if (training is null || training.IsLocked || training.IsMatchSlot || training.IsRecoverySlot ||
                        string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("sessionName")))
                        throw new InvalidOperationException("Select a native editable training slot and preserve match, recovery and locked slots.");
                    break;
                case AssistantActionKind.ClearIndividualTraining:
                {
                    var part = (parameters.GetValueOrDefault("part") ?? "focus").Trim().ToLowerInvariant();
                    if (part is not ("focus" or "role" or "oop" or "intensity"))
                        throw new ArgumentException("part must be focus, role, oop or intensity.");
                    if (live.Training.IndividualPlans.All(p => p.PlayerId != step.TargetPlayerId))
                        throw new InvalidOperationException("FM27 does not expose this player's individual training.");
                    break;
                }
                case AssistantActionKind.SetTacticStyle:
                    if (string.IsNullOrWhiteSpace(live.Tactic.InPossessionFormation) ||
                        string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("style")))
                        throw new InvalidOperationException("A tactic and a target style are required.");
                    break;
                case AssistantActionKind.SetTacticMentality:
                    if (string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("mentality")))
                        throw new InvalidOperationException("A target mentality is required.");
                    if (string.IsNullOrWhiteSpace(live.Tactic.InPossessionFormation) &&
                        !(live.Match.IsDuringMatch &&
                          (!string.IsNullOrWhiteSpace(live.Match.Mentality) || live.Match.TacticSlots.Count > 0)))
                        throw new InvalidOperationException("A tactic and a target mentality are required.");
                    break;
                case AssistantActionKind.ApplyPreMatchTeamInstruction:
                    if (!int.TryParse(parameters.GetValueOrDefault("instructionId"), out var teamInstruction) ||
                        teamInstruction <= 0 ||
                        !int.TryParse(parameters.GetValueOrDefault("optionId"), out var teamOption) || teamOption < 0)
                        throw new ArgumentException("instructionId and optionId are required.");
                    break;
                case AssistantActionKind.ApplyPlayerInstruction:
                    if (!int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var playerSlot) ||
                        playerSlot is < 0 or > 10 ||
                        !int.TryParse(parameters.GetValueOrDefault("instructionId"), out var playerInstruction) ||
                        playerInstruction <= 0 ||
                        !int.TryParse(parameters.GetValueOrDefault("optionId"), out var playerOption) || playerOption < 0)
                        throw new ArgumentException("slotIndex, instructionId and optionId are required.");
                    break;
                case AssistantActionKind.SwitchTacticSlot:
                {
                    if (!int.TryParse(parameters.GetValueOrDefault("slot"), out var switchSlot) || switchSlot is < 1 or > 3)
                        throw new ArgumentException("slot must be 1-3.");
                    var target = live.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == switchSlot)
                        ?? throw new InvalidOperationException($"FM27 has no tactic slot {switchSlot}.");
                    if (!target.Valid || target.Active)
                        throw new InvalidOperationException("The target tactic slot is empty or already active.");
                    break;
                }
                case AssistantActionKind.CopyTacticSlot:
                {
                    if (!int.TryParse(parameters.GetValueOrDefault("sourceSlot"), out var copySource) || copySource is < 1 or > 3 ||
                        !int.TryParse(parameters.GetValueOrDefault("targetSlot"), out var copyTarget) || copyTarget is < 1 or > 3 ||
                        copySource == copyTarget)
                        throw new ArgumentException("sourceSlot and targetSlot must differ and be 1-3.");
                    if (live.Tactic.TacticCount is > 0 and >= 3)
                        throw new InvalidOperationException("All three tactic slots are taken; clear one first.");
                    var source = live.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == copySource && s.Valid)
                        ?? throw new InvalidOperationException($"Tactic slot {copySource} is empty.");
                    if (live.Tactic.TacticSlots.Any(s => s.Slot == copyTarget && s.Valid))
                        throw new InvalidOperationException($"Tactic slot {copyTarget} already holds a tactic.");
                    break;
                }
                case AssistantActionKind.ClearTacticSlot:
                {
                    if (!int.TryParse(parameters.GetValueOrDefault("slot"), out var clearSlot) || clearSlot is < 1 or > 3)
                        throw new ArgumentException("slot must be 1-3.");
                    var target = live.Tactic.TacticSlots.FirstOrDefault(s => s.Slot == clearSlot && s.Valid)
                        ?? throw new InvalidOperationException($"Tactic slot {clearSlot} is empty.");
                    if (live.Tactic.TacticCount is > 0 and <= 1)
                        throw new InvalidOperationException("The last tactic cannot be cleared.");
                    if (!target.Name.Equals(parameters.GetValueOrDefault("expectedCurrent") ?? string.Empty,
                            StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Tactic slot {clearSlot} no longer holds the previewed tactic.");
                    break;
                }
                case AssistantActionKind.DeleteSavedTactic:
                    if (string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("fileName")) ||
                        parameters.GetValueOrDefault("fileName")!.Contains("..", StringComparison.Ordinal))
                        throw new ArgumentException("A plain .fmf file name is required.");
                    break;
                case AssistantActionKind.ApplySetPieceRoutine:
                    if (string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("kind")) ||
                        string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("operation")))
                        throw new ArgumentException("kind and operation are required.");
                    break;
                case AssistantActionKind.InitializeTacticAndLineup:
                {
                    var creation = TacticCreationRules.CanCreateNewTacticInEmptySlot(live.Tactic);
                    if (!creation.Allowed) throw new InvalidOperationException(creation.RejectReason);
                    break;
                }
                case AssistantActionKind.InitializeSetPieces when !live.Tactic.NeedsSetPieceSetup:
                    throw new InvalidOperationException("FM27 does not indicate that set-piece setup is needed.");
            }
        }

        if (ActionExecutionEngine.ValidateStepsAgainstLiveState(proposal.Steps, live) is { } error)
            throw new InvalidOperationException(error);
    }

    private string IndividualIntensityName(int intensity) => intensity == -1
        ? _english ? "Automatic" : "自动"
        : TeamIntensityName(intensity + 1);

    private string TeamIntensityName(int intensity) => intensity switch
    {
        0 => _english ? "No pitch or gym work" : "不做安排",
        1 => _english ? "Half intensity" : "一半强度",
        2 => _english ? "Normal intensity" : "普通强度",
        3 => _english ? "Double intensity" : "双倍强度",
        _ => intensity.ToString()
    };

    private static TrainingSessionSlot? FindTrainingSlot(GameSnapshot live, Dictionary<string, string> parameters)
    {
        var date = parameters.GetValueOrDefault("date");
        var day = parameters.GetValueOrDefault("dayOfWeek");
        if (!int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var index) ||
            (string.IsNullOrWhiteSpace(date) && string.IsNullOrWhiteSpace(day)))
            return null;

        return live.Training.WeeklySchedule.FirstOrDefault(s => s.SlotIndex == index && (!string.IsNullOrWhiteSpace(date)
            ? s.Date == date : s.DayOfWeek.Equals(day, StringComparison.OrdinalIgnoreCase)));
    }

    private ToolValue UpdateMemory(JsonElement args, GameSnapshot header)
    {
        var memory = _memory!;
        var preferences = _globalPreferences!;
        var operation = Required(args, "operation");
        var scope = (Read(args, "scope") ?? "save").Trim().ToLowerInvariant();
        if (scope is not ("save" or "global"))
        {
            throw new ArgumentException("Memory scope must be 'save' or 'global'.");
        }

        if (!PromptBuilder.HasExplicitMemoryWriteIntent(_userMessage, scope, operation))
        {
            throw new InvalidOperationException(_english
                ? "The player did not explicitly ask to write this memory. Do not change preferences, notes or watch items without an explicit request."
                : "玩家未明确要求写入该记忆。未获明确指令时不得修改偏好、备注或跟踪事项。");
        }

        if (operation == "upsert_watch" && scope == "global")
        {
            throw new ArgumentException("Watch items are save-scoped; global scope supports preferences and notes only.");
        }

        if (scope == "save" && !header.Save.IsLoaded)
        {
            throw new InvalidOperationException(_english
                ? "No save is loaded; use scope=global only for AGENTS.md, or load a save first."
                : "当前未加载存档；仅全局 AGENTS.md 可在主菜单写入，本档记忆需先载入存档。");
        }

        var saved = true;
        switch (operation)
        {
            case "set_preference":
                var key = Required(args, "key");
                var value = Required(args, "value");
                if (scope == "global")
                {
                    preferences.UpsertRule(key, value);
                }
                else
                {
                    memory.Update(header.Save, doc =>
                    {
                        doc.Preferences.RemoveAll(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                        doc.Preferences.Add(new CoachingPreference { Key = key, Value = value });
                    });
                }
                break;

            case "remove_preference":
                var removeKey = Required(args, "key");
                if (scope == "global")
                {
                    saved = preferences.RemoveRule(removeKey);
                }
                else
                {
                    var removed = false;
                    memory.Update(header.Save, doc =>
                    {
                        removed = doc.Preferences.RemoveAll(p => p.Key.Equals(removeKey, StringComparison.OrdinalIgnoreCase)) > 0;
                    });
                    saved = removed;
                }
                break;

            case "append_note":
                var note = Required(args, "note");
                if (scope == "global")
                {
                    preferences.AppendNote(note);
                }
                else
                {
                    memory.Update(header.Save, doc =>
                    {
                        doc.SaveNotesMarkdown = SaveMemoryStore.AppendNoteLine(doc.SaveNotesMarkdown, note);
                    });
                }
                break;

            case "upsert_watch":
                var id = args.GetProperty("player_id").GetInt32();
                var category = Required(args, "category");
                if (id <= 0 || category is not ("Youth" or "Loan" or "Contract"))
                    throw new ArgumentException("A valid player ID and watch category are required.");
                var item = new DevelopmentWatchItem
                {
                    PlayerId = id, Category = category, PlayerName = Required(args, "player_name"),
                    StatusSummary = Required(args, "summary"), RecommendedAction = Read(args, "action") ?? string.Empty,
                    ReviewDate = Read(args, "review_date") ?? header.CurrentDate,
                    IsUserManaged = true
                };
                memory.Update(header.Save, doc =>
                {
                    doc.DevelopmentWatchlist.RemoveAll(w => w.PlayerId == id && w.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
                    doc.DevelopmentWatchlist.Add(item);
                });
                break;

            default:
                throw new ArgumentException("Unknown memory operation.");
        }

        return new ToolValue(new { ok = true, saved, operation, scope }, _english
            ? $"Memory updated ({scope})"
            : $"已更新记忆（{scope}）");
    }
}
