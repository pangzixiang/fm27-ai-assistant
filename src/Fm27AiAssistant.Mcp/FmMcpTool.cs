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
        new LlmToolDefinition("get_status", "The current FM27 save and date, whether the game can accept writes and whether these credentials can confirm proposals.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new LlmToolDefinition("confirm_proposal", "Apply a previewed change only after the player confirms it. Repeating this call returns the original result.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"},"preview_version":{"type":"integer","const":1}},"required":["proposal_id","preview_version"],"additionalProperties":false}"""),
        new LlmToolDefinition("get_proposal_status", "Check a proposal or read back a pending or uncertain game action.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"}},"required":["proposal_id"],"additionalProperties":false}"""),
        new LlmToolDefinition("cancel_proposal", "Cancel a staged proposal before it has been submitted to FM27.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"}},"required":["proposal_id"],"additionalProperties":false}""")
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

    internal static bool RequiresConfirmationPermission(string name) => name is "confirm_proposal" or "cancel_proposal";

    public override async ValueTask<CallToolResult> InvokeAsync(RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken = default)
    {
        var canConfirm = McpNetworkAccess.CanConfirm(request.User);
        if (!canConfirm && RequiresConfirmationPermission(ProtocolTool.Name))
            return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = "This client can read and preview. Use an authorized client to confirm or cancel." }] };

        var arguments = JsonSerializer.SerializeToElement(request.Params?.Arguments ?? new Dictionary<string, JsonElement>());
        var (data, error) = await _session.InvokeAsync(ProtocolTool.Name, arguments, canConfirm, cancellationToken);
        return new CallToolResult
        {
            IsError = error,
            StructuredContent = data,
            Content = [new TextContentBlock { Text = data.GetRawText() }]
        };
    }
}
