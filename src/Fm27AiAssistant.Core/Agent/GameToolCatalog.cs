using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Localization;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Agent;

public sealed record GameToolResult(JsonElement? Data, ActionProposal? Proposal, GameSnapshot? PreviewSnapshot,
    NavigationResultSnapshot? PreviewNavigation = null);

/// <summary>Gameplay tools shared by local clients, with no model or preference store.</summary>
public static class GameToolCatalog
{
    public static IReadOnlyList<LlmToolDefinition> Definitions { get; } = Array.AsReadOnly(AgentToolRegistry.Tools
        .Where(tool => tool.Name is not ("load_skill" or "get_save_memory" or "update_save_memory"))
        .Select(ForExternalClient).ToArray());

    private static readonly Dictionary<string, LlmToolDefinition> ByName = Definitions.ToDictionary(tool => tool.Name);

    /// <summary>v2.2.0 consolidated MCP surface: 38 high-cohesion domain tools.</summary>
    public static IReadOnlyList<LlmToolDefinition> McpDefinitions => McpToolConsolidation.McpCoreDefinitions;

    public static bool IsProposal(string name) =>
        AgentToolRegistry.IsProposal(name) || McpToolConsolidation.IsConsolidatedProposal(name);

    public static async Task<GameToolResult> ExecuteAsync(IGameGateway gateway, string name, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var (targetTool, targetArguments) = ValidateCall(name, arguments);
        if (arguments.TryGetProperty("allow_navigation", out var nav) && !nav.GetBoolean())
            gateway = gateway.ForPassiveReads();
        var header = await gateway.CaptureLightHeaderAsync(cancellationToken);
        if (!header.Save.IsLoaded && !AgentToolRegistry.AllowsUnloadedSave(targetTool) &&
            !McpToolConsolidation.AllowsUnloadedSave(name))
        {
            // During handover the save binding can briefly disappear while match controls are mounting.
            // Observe only. A KickOff period alone does not mean that play has begun.
            if (targetTool == "control_match_flow" && targetArguments.GetProperty("action").GetString() == "kick_off")
            {
                var flow = await gateway.QueryMatchDayFlowAsync(cancellationToken);
                if (flow.IsMatchDay || flow.IsDuringMatch || header.Match.IsDuringMatch ||
                    header.ContinueFlowState is "MatchLoading" or "SettingUpMatch" or "PreparingMatch" or "KickOffTransition" or "StepOntoThePitch")
                    return new GameToolResult(JsonSerializer.SerializeToElement(new
                    {
                        ok = false,
                        status = "NotReady",
                        reason = "MatchHandover",
                        submitted = false,
                        nextAction = "get_match_day_flow",
                        phase = flow.Phase,
                        readiness = flow.Readiness,
                        message = "Match handover. No kickoff submitted. Check get_match_day_flow. Finish the team talk with proceed_stage when available. Never repeat kickoff once play has started."
                    }), null, null);
            }
            return new GameToolResult(JsonSerializer.SerializeToElement(new
            {
                ok = false,
                status = "NotReady",
                retryAfterMs = 1000,
                message = "FM27 has no stable loaded save. Read get_game_flow_state before continuing."
            }), null, null);
        }
        var english = AssistantLanguage.IsEnglish("auto", header.Save.Language);
        var executor = new AgentToolExecutor(gateway, header, english, cancellationToken);
        return await executor.ExecuteGameToolAsync(targetTool, targetArguments, cancellationToken);
    }

    public static (string Target, JsonElement Arguments) ValidateCall(string name, JsonElement arguments)
    {
        string targetTool;
        JsonElement targetArguments;
        if (McpToolConsolidation.TryGetDefinition(name, out var mcpDefinition))
        {
            ValidateArguments(mcpDefinition.ParametersJsonSchema, arguments);
            McpArgumentRules.Check(name, arguments);
            if (arguments.TryGetProperty("allow_navigation", out _))
                arguments = JsonSerializer.SerializeToElement(arguments.EnumerateObject()
                    .Where(p => p.Name != "allow_navigation").ToDictionary(p => p.Name, p => p.Value));
            (targetTool, targetArguments) = McpToolConsolidation.Resolve(name, arguments);
            ValidateToolArguments(targetTool, targetArguments);
        }
        else
        {
            if (!ByName.TryGetValue(name, out var definition)) throw new ArgumentException("Unknown FM27 tool.");
            ValidateArguments(definition.ParametersJsonSchema, arguments);
            (targetTool, targetArguments) = (name, arguments);
        }
        return (targetTool, targetArguments);
    }

    private static LlmToolDefinition ForExternalClient(LlmToolDefinition tool)
    {
        if (tool.Name == "get_player_detail")
            return tool with { Description = "Standard game player profile by name or ID, including explicit attributes, positional ability and contract data. Pass player_id for candidates returned by search_players; the result reports source and profileOpened. For Official In-Game Editor (IGE) hidden attributes and exact CA/PA, call get_ige_player_hidden_profile." };

        return tool;
    }

    /// <summary>
    /// Validates a tool call's arguments against the registry schema of <paramref name="toolName"/>.
    /// The registry holds every tool, so proposal tools stay resolvable even when the external
    /// client catalog omits the memory and skill helpers.
    /// </summary>
    internal static void ValidateToolArguments(string toolName, JsonElement arguments)
    {
        var definition = AgentToolRegistry.Tools.FirstOrDefault(tool => tool.Name == toolName)
            ?? throw new ArgumentException("Unknown FM27 tool.");
        ValidateArguments(definition.ParametersJsonSchema, arguments);
    }

    public static void ValidateArguments(string schemaJson, JsonElement arguments)
    {
        using var document = JsonDocument.Parse(schemaJson);
        ValidateValue(document.RootElement, arguments, "arguments");
    }

    private static void ValidateValue(JsonElement schema, JsonElement value, string path)
    {
        var types = schema.GetProperty("type");
        bool Matches(string? kind) => kind switch
        {
            "string" => value.ValueKind == JsonValueKind.String,
            "object" => value.ValueKind == JsonValueKind.Object,
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "number" => value.ValueKind == JsonValueKind.Number,
            "integer" => value.ValueKind == JsonValueKind.Number && (path is "since_seq" or "after_rev" ? value.TryGetInt64(out _) : value.TryGetInt32(out _)),
            "array" => value.ValueKind == JsonValueKind.Array,
            _ => false
        };
        var type = types.ValueKind == JsonValueKind.Array
            ? types.EnumerateArray().Select(t => t.GetString()).FirstOrDefault(Matches)
            : types.GetString();
        if (!Matches(type)) throw new ArgumentException($"Expected {types} for {path}.");
        if (schema.TryGetProperty("enum", out var values) && !values.EnumerateArray().Any(v => v.ToString() == value.ToString()))
            throw new ArgumentException($"Unsupported value for {path}. Allowed: {string.Join(", ", values.EnumerateArray())}.");
        if (schema.TryGetProperty("const", out var constant) && value.ToString() != constant.ToString())
            throw new ArgumentException($"Expected {constant} for {path}.");
        if (type == "integer" && (schema.TryGetProperty("minimum", out var min) && value.GetInt64() < min.GetInt64() ||
                                  schema.TryGetProperty("maximum", out var max) && value.GetInt64() > max.GetInt64()))
            throw new ArgumentException($"Out of range: {path}.");
        if (type == "string" && schema.TryGetProperty("maxLength", out var length) && value.GetString()!.Length > length.GetInt32())
            throw new ArgumentException($"Too long: {path}.");
        if (type == "array")
        {
            var size = value.GetArrayLength();
            if (schema.TryGetProperty("minItems", out var lower) && size < lower.GetInt32())
                throw new ArgumentException($"Expected at least {lower} items for {path}.");
            if (schema.TryGetProperty("maxItems", out var upper) && size > upper.GetInt32())
                throw new ArgumentException($"Expected at most {upper} items for {path}.");
            if (schema.TryGetProperty("items", out var item) && item.TryGetProperty("type", out _))
                for (var index = 0; index < size; index++) ValidateValue(item, value[index], $"{path}[{index + 1}]");
        }
        if (type != "object") return;
        if (!schema.TryGetProperty("properties", out var fields))
        {
            if (schema.TryGetProperty("additionalProperties", out var child) && child.ValueKind == JsonValueKind.Object)
                foreach (var property in value.EnumerateObject())
                    ValidateValue(child, property.Value, $"{path}.{property.Name}");
            return;
        }
        if (schema.TryGetProperty("required", out var required))
            foreach (var key in required.EnumerateArray())
                if (!value.TryGetProperty(key.GetString()!, out var supplied) ||
                    supplied.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(supplied.GetString()))
                    throw new ArgumentException($"Missing {key}.");
        foreach (var property in value.EnumerateObject())
        {
            if (!fields.TryGetProperty(property.Name, out var field))
                throw new ArgumentException($"Unknown argument: {property.Name}.");
            ValidateValue(field, property.Value, property.Name);
        }
    }
}
