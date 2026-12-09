using System.Text.Json;
using System.Text.Json.Nodes;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Llm;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Fm27AiAssistant.Mcp;

internal sealed class FmMcpTool : McpServerTool
{
    private readonly GameToolSession _session;

    public static IEnumerable<LlmToolDefinition> Definitions => GameToolCatalog.McpDefinitions.Concat(new[]
    {
        new LlmToolDefinition("get_status", "Current FM27 save and date, autonomy policy, and whether the game can accept writes.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new LlmToolDefinition("confirm_proposal", "Apply a previewed change after the player confirms it. Repeating the call returns the original result.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"},"preview_version":{"type":"integer","const":1},"queue_if_busy":{"type":"boolean"}},"required":["proposal_id","preview_version"],"additionalProperties":false}"""),
        new LlmToolDefinition("cancel_proposal", "Cancel a staged proposal before it has been submitted to FM27.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"}},"required":["proposal_id"],"additionalProperties":false}"""),
        new LlmToolDefinition("check_proposal", "Check a proposal or read back an uncertain action. timeout_seconds=0 is an instant check; 1-40 waits for completion.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"},"request_id":{"type":"string"},"timeout_seconds":{"type":"integer","minimum":0,"maximum":40,"default":0}},"additionalProperties":false}"""),
        new LlmToolDefinition("wait_for_state_change", "Read-only bounded wait for changed flow, settled processing, or playable match.",
            """{"type":"object","properties":{"until":{"type":"string","enum":["changed","settled","match_ready"],"default":"changed"},"after_rev":{"type":"integer","minimum":0},"state_epoch":{"type":"string"},"expected_save_branch":{"type":"string"},"timeout_seconds":{"type":"integer","minimum":1,"maximum":40,"default":25}},"additionalProperties":false}"""),
        new LlmToolDefinition("set_autonomy_policy", "Set session autonomy: assisted (stage everything), supervised (direct flow + staged writes), full_auto (auto-confirm, optional pre-match checkpoints).",
            """{"type":"object","properties":{"policy":{"type":"string","enum":["assisted","supervised","full_auto"]},"auto_checkpoint_before_match":{"type":"boolean"},"checkpoint_prefix":{"type":"string"}},"required":["policy"],"additionalProperties":false}"""),
        new LlmToolDefinition("wait_for_match_event", "Block until a live match event or minute checkpoint. timeout_seconds=0 returns the captured event journal without blocking.",
            """{"type":"object","properties":{"timeout_seconds":{"type":"integer","minimum":0,"maximum":45,"default":25},"since_seq":{"type":"integer","minimum":0,"default":0},"limit":{"type":"integer","minimum":1,"maximum":200,"default":50},"watch_events":{"type":"array","items":{"type":"string","enum":["goal","red_card","yellow_card","injury","fatigue","dugout_advice","half_time","full_time","phase_change","tactics_panel_opened","dialog_opened","match_paused","minute_checkpoint"]}},"until_minute":{"type":"integer","minimum":1,"maximum":130},"minute_interval":{"type":"integer","minimum":1,"maximum":45},"fatigue_threshold":{"type":"integer","minimum":40,"maximum":85,"default":68},"fatigue_min_minute":{"type":"integer","minimum":1,"maximum":120,"default":55},"auto_pause_on_event":{"type":"boolean","default":true},"resume_first":{"type":"boolean","default":false},"include_live_state":{"type":"boolean","default":true}},"additionalProperties":false}"""),
        new LlmToolDefinition("get_screen_snapshot", "Current native UI text, control states and indexed table cells. Each call reads a fresh frame.",
            """{"type":"object","properties":{"section":{"type":"string","enum":["all","text","controls","tables"],"default":"all"},"query":{"type":"string","maxLength":120},"offset":{"type":"integer","minimum":0},"limit":{"type":"integer","minimum":1,"maximum":300,"default":100}},"additionalProperties":false}"""),
        new LlmToolDefinition("capture_game_screenshot", "Capture the live FM27 frame; the PNG is returned directly as an MCP image and nothing is stored on the host.",
            """{"type":"object","properties":{"label":{"type":"string"},"category":{"type":"string","enum":["highlight","tactics","transfer","table","trophy","bug","general"],"default":"general"}},"additionalProperties":false}"""),
        new LlmToolDefinition("story_moment", "Record a highlight into the save chronicle (operation=record, optional screenshot) or query past moments (operation=query).",
            """{"type":"object","properties":{"operation":{"type":"string","enum":["record","query"]},"title":{"type":"string"},"summary":{"type":"string"},"category":{"type":"string","enum":["goal","match_result","comeback","tactical_masterclass","transfer","youth_debut","injury_drama","press_quote","trophy","milestone","funny","other"],"default":"other"},"importance":{"type":"integer","minimum":1,"maximum":5,"default":3},"tags":{"type":"string"},"players":{"type":"string"},"quote":{"type":"string"},"take_screenshot":{"type":"boolean","default":true},"min_importance":{"type":"integer","minimum":1,"maximum":5},"tag":{"type":"string"},"player":{"type":"string"},"date_from":{"type":"string"},"date_to":{"type":"string"},"limit":{"type":"integer","minimum":1,"maximum":200,"default":30},"format":{"type":"string","enum":["list","video_storyboard"],"default":"list"}},"required":["operation"],"additionalProperties":false}"""),
        new LlmToolDefinition("report_issue", "Submit a structured bug, stuck-state or UI-mismatch report with diagnostics and an optional screenshot.",
            """{"type":"object","properties":{"category":{"type":"string","enum":["bug","feature_request","stuck","ui_mismatch","data_gap"]},"severity":{"type":"string","enum":["low","medium","high","blocker"],"default":"medium"},"title":{"type":"string"},"description":{"type":"string"},"tool_name":{"type":"string"},"repro_steps":{"type":"string"},"include_screenshot":{"type":"boolean","default":true},"include_diagnostics":{"type":"boolean","default":true}},"required":["category","title","description"],"additionalProperties":false}"""),
        new LlmToolDefinition("get_diagnostics_bundle", "Recent MCP tool audit, log tails, optional live UI probe and previously reported issues.",
            """{"type":"object","properties":{"recent_tool_calls":{"type":"integer","minimum":1,"maximum":50,"default":20},"log_lines":{"type":"integer","minimum":1,"maximum":200,"default":50},"include_ui_probe":{"type":"boolean","default":false},"include_issues":{"type":"boolean","default":true}},"additionalProperties":false}""")
    });

    public FmMcpTool(LlmToolDefinition definition, GameToolSession session)
    {
        _session = session;
        var schemaNode = JsonNode.Parse(definition.ParametersJsonSchema)!;
        if (GameToolSession.SupportsRequestId(definition.Name))
            schemaNode["properties"]!["request_id"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = "Client idempotency key for receipt recovery."
            };
        var schema = JsonSerializer.SerializeToElement(schemaNode);
        ProtocolTool = new Tool
        {
            Name = definition.Name,
            Description = definition.Description,
            InputSchema = schema,
            Annotations = new ToolAnnotations { ReadOnlyHint = definition.Name.StartsWith("get_", StringComparison.Ordinal) ||
                definition.Name is "search_database" or "wait_for_state_change" or "check_proposal" }
        };
    }

    public override Tool ProtocolTool { get; }
    public override IReadOnlyList<object> Metadata { get; } = Array.Empty<object>();

    public override async ValueTask<CallToolResult> InvokeAsync(RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken = default)
    {
        var arguments = JsonSerializer.SerializeToElement(request.Params?.Arguments ?? new Dictionary<string, JsonElement>());
        Func<string, CancellationToken, Task>? reportProgress = null;
        if (request.Params?.Meta?["progressToken"] is JsonValue token)
        {
            long sequence = 0;
            reportProgress = (message, ct) => request.Server.SendNotificationAsync(
                NotificationMethods.ProgressNotification,
                new { progressToken = token, progress = Interlocked.Increment(ref sequence), message },
                cancellationToken: ct);
        }
        var (data, error, png) = await _session.InvokeAsync(ProtocolTool.Name, arguments, cancellationToken, reportProgress);
        var metadata = new TextContentBlock { Text = data.GetRawText() };
        return new CallToolResult
        {
            IsError = error,
            StructuredContent = data,
            Content = png is null ? [metadata] : [metadata, ImageContentBlock.FromBytes(png, "image/png")]
        };
    }
}
