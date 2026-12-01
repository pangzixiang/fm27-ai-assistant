using System.Text.Json;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Llm;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Fm27AiAssistant.Mcp;

internal sealed class FmMcpTool : McpServerTool
{
    private readonly GameToolSession _session;

    public static IEnumerable<LlmToolDefinition> Definitions => GameToolCatalog.Definitions.Concat(new[]
    {
        new LlmToolDefinition("get_status", "The current FM27 save and date, and whether the game can accept writes.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new LlmToolDefinition("confirm_proposal", "Apply a previewed change only after the player confirms it. Repeating this call returns the original result.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"},"preview_version":{"type":"integer","const":1}},"required":["proposal_id","preview_version"],"additionalProperties":false}"""),
        new LlmToolDefinition("get_proposal_status", "Check a proposal or read back a pending or uncertain game action.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"}},"required":["proposal_id"],"additionalProperties":false}"""),
        new LlmToolDefinition("cancel_proposal", "Cancel a staged proposal before it has been submitted to FM27.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"}},"required":["proposal_id"],"additionalProperties":false}"""),
        new LlmToolDefinition("set_autonomy_policy", "Configure this MCP session's autonomy policy: 'assisted' (default, stage all proposals for human confirmation), 'supervised' (direct flow tools + staged proposals), or 'full_auto' (auto-confirm proposals with optional automatic pre-match save_as checkpoints).",
            """{"type":"object","properties":{"policy":{"type":"string","enum":["assisted","supervised","full_auto"]},"auto_checkpoint_before_match":{"type":"boolean"},"checkpoint_prefix":{"type":"string"}},"required":["policy"],"additionalProperties":false}""")
    });

    public FmMcpTool(LlmToolDefinition definition, GameToolSession session)
    {
        _session = session;
        using var schema = JsonDocument.Parse(definition.ParametersJsonSchema);
        ProtocolTool = new Tool
        {
            Name = definition.Name,
            Description = definition.Description,
            InputSchema = schema.RootElement.Clone(),
            Annotations = new ToolAnnotations { ReadOnlyHint = definition.Name.StartsWith("get_", StringComparison.Ordinal) }
        };
    }

    public override Tool ProtocolTool { get; }
    public override IReadOnlyList<object> Metadata { get; } = Array.Empty<object>();

    public override async ValueTask<CallToolResult> InvokeAsync(RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken = default)
    {
        var arguments = JsonSerializer.SerializeToElement(request.Params?.Arguments ?? new Dictionary<string, JsonElement>());
        var (data, error) = await _session.InvokeAsync(ProtocolTool.Name, arguments, cancellationToken);
        return new CallToolResult
        {
            IsError = error,
            StructuredContent = data,
            Content = [new TextContentBlock { Text = data.GetRawText() }]
        };
    }
}
