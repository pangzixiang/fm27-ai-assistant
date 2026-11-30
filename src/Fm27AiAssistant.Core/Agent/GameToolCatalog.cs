using System.Text.Json;
using System.Text.Json.Nodes;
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

    public static bool IsProposal(string name) => AgentToolRegistry.IsProposal(name);

    public static async Task<GameToolResult> ExecuteAsync(IGameGateway gateway, string name, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        if (!ByName.TryGetValue(name, out var definition)) throw new ArgumentException("Unknown FM27 tool.");
        ValidateArguments(definition.ParametersJsonSchema, arguments);
        var header = await gateway.CaptureLightHeaderAsync(cancellationToken);
        if (!header.Save.IsLoaded) throw new InvalidOperationException("Load a save in FM27 first.");
        var english = AssistantLanguage.IsEnglish("auto", header.Save.Language);
        var executor = new AgentToolExecutor(gateway, header, english, cancellationToken);
        return await executor.ExecuteGameToolAsync(name, arguments, cancellationToken);
    }

    private static LlmToolDefinition ForExternalClient(LlmToolDefinition tool)
    {
        if (tool.Name == "get_player_detail")
            return tool with { Description = "Game player profile by name or ID, including attributes, positional ability and contract data. Includes hidden attributes and exact CA/PA when the game's In-Game Editor exposes them. For an external ID also supply player_name to verify the exact name and ID." };

        if (tool.Name != "propose_squad_or_training_action") return tool;
        var schema = JsonNode.Parse(tool.ParametersJsonSchema)!.AsObject();
        var properties = schema["properties"]!.AsObject();
        var actionKinds = properties["action_kind"]!["enum"]!.AsArray();
        foreach (var kind in actionKinds.Where(value => value!.GetValue<string>() is
                     "ApplyPreMatchTacticSlot" or "ApplyPreMatchTeamInstruction").ToList())
            actionKinds.Remove(kind);
        properties.Remove("before");
        properties.Remove("after");
        return tool with
        {
            Description = tool.Description.Replace("Tactic slot: tacticSlot. ", string.Empty, StringComparison.Ordinal),
            ParametersJsonSchema = schema.ToJsonString()
        };
    }

    private static void ValidateArguments(string schemaJson, JsonElement arguments)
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
                _ => false
            };
            if (!isExpectedType) throw new ArgumentException($"Expected {type} for {property.Name}.");
            if (definition.TryGetProperty("enum", out var values) && !values.EnumerateArray()
                    .Any(value => value.GetString() == property.Value.GetString()))
                throw new ArgumentException($"Unsupported value for {property.Name}.");
        }
    }
}
