using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Localization;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Agent;

public sealed record GameToolResult(JsonElement? Data, ActionProposal? Proposal, GameSnapshot? PreviewSnapshot);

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
        string targetTool;
        JsonElement targetArguments;
        if (McpToolConsolidation.TryGetDefinition(name, out var mcpDefinition))
        {
            ValidateArguments(mcpDefinition.ParametersJsonSchema, arguments);
            (targetTool, targetArguments) = McpToolConsolidation.Resolve(name, arguments);
            ValidateToolArguments(targetTool, targetArguments);
        }
        else
        {
            if (!ByName.TryGetValue(name, out var definition)) throw new ArgumentException("Unknown FM27 tool.");
            ValidateArguments(definition.ParametersJsonSchema, arguments);
            (targetTool, targetArguments) = (name, arguments);
        }
        var header = await gateway.CaptureLightHeaderAsync(cancellationToken);
        if (!header.Save.IsLoaded && !AgentToolRegistry.AllowsUnloadedSave(targetTool) &&
            !McpToolConsolidation.AllowsUnloadedSave(name))
            return new GameToolResult(JsonSerializer.SerializeToElement(new
            {
                ok = false,
                status = "NotReady",
                retryAfterMs = 1000,
                message = "FM27 has no stable loaded save. Read get_game_flow_state before continuing."
            }), null, null);
        var english = AssistantLanguage.IsEnglish("auto", header.Save.Language);
        var executor = new AgentToolExecutor(gateway, header, english, cancellationToken);
        return await executor.ExecuteGameToolAsync(targetTool, targetArguments, cancellationToken);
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

    internal static void ValidateArguments(string schemaJson, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object) throw new ArgumentException("Tool arguments must be an object.");
        using var document = JsonDocument.Parse(schemaJson);
        var schema = document.RootElement;
        foreach (var required in schema.GetProperty("required").EnumerateArray())
        {
            if (!arguments.TryGetProperty(required.GetString()!, out _))
                throw new ArgumentException($"Missing {required.GetString()}.");
        }
        foreach (var property in arguments.EnumerateObject())
        {
            if (!schema.GetProperty("properties").TryGetProperty(property.Name, out var definition))
                throw new ArgumentException($"Unknown argument: {property.Name}.");
            var type = definition.GetProperty("type").GetString();
            var isExpectedType = type switch
            {
                "string" => property.Value.ValueKind == JsonValueKind.String,
                "object" => property.Value.ValueKind == JsonValueKind.Object,
                "boolean" => property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "integer" => property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out _),
                "array" => property.Value.ValueKind == JsonValueKind.Array,
                _ => false
            };
            if (!isExpectedType) throw new ArgumentException($"Expected {type} for {property.Name}.");
            if (type == "array")
            {
                var count = property.Value.GetArrayLength();
                if (definition.TryGetProperty("minItems", out var minItems) && minItems.TryGetInt32(out var minimum) &&
                    count < minimum)
                    throw new ArgumentException($"Expected at least {minimum} items for {property.Name}.");
                if (definition.TryGetProperty("maxItems", out var maxItems) && maxItems.TryGetInt32(out var maximum) &&
                    count > maximum)
                    throw new ArgumentException($"Expected at most {maximum} items for {property.Name}.");
            }
            if (definition.TryGetProperty("enum", out var values) && property.Value.ValueKind == JsonValueKind.String &&
                !values.EnumerateArray().Any(value => value.GetString() == property.Value.GetString()))
                throw new ArgumentException($"Unsupported value for {property.Name}.");
        }
    }
}
