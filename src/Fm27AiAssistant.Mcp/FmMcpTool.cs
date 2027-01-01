using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Llm;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Fm27AiAssistant.Mcp;

internal sealed class FmMcpTool : McpServerTool
{
    // Only the model-facing text needs readable Unicode. Keep the structured payload and receipt bytes intact.
    private static readonly JsonSerializerOptions TextJson = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    private readonly GameToolSession _session;

    public static IEnumerable<LlmToolDefinition> Definitions => GameToolCatalog.McpDefinitions.Concat(new[]
    {
        new LlmToolDefinition("get_status", "Current FM27 save and date, autonomy policy, and whether the game can accept writes.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new LlmToolDefinition("confirm_proposal", "Apply a previewed change after the player confirms it. Repeating the call returns the original result.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"},"preview_version":{"type":"integer","const":1},"queue_if_busy":{"type":"boolean"}},"required":["proposal_id","preview_version"],"additionalProperties":false}"""),
        new LlmToolDefinition("cancel_proposal", "Cancel a staged proposal before it has been submitted to FM27.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"}},"required":["proposal_id"],"additionalProperties":false}"""),
        new LlmToolDefinition("check_proposal", "Use proposal_id or original request_id. Wait 25s for Processing/Queued. Cached/journal is not a live recheck. Follow recovery, never resubmit. Busy names the blocker.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"},"request_id":{"type":"string"},"timeout_seconds":{"type":"integer","minimum":0,"maximum":40,"default":0}},"additionalProperties":false}"""),
        new LlmToolDefinition("wait_for_state_change", "Wait for flow change, settling or match readiness. Pair after_rev with state_epoch.",
            """{"type":"object","properties":{"until":{"type":"string","enum":["changed","settled","match_ready"],"default":"changed"},"after_rev":{"type":"integer","minimum":0},"state_epoch":{"type":"string"},"expected_save_branch":{"type":"string"},"timeout_seconds":{"type":"integer","minimum":1,"maximum":40,"default":25}},"additionalProperties":false}"""),
        new LlmToolDefinition("set_autonomy_policy", "Per connection. assisted blocks direct actions, supervised enables them, full_auto also confirms proposals.",
            """{"type":"object","properties":{"policy":{"type":"string","enum":["assisted","supervised","full_auto"]},"auto_checkpoint_before_match":{"type":"boolean"},"checkpoint_prefix":{"type":"string"},"request_scope":{"type":"string","minLength":32,"maxLength":32,"description":"Optional stable 32 lowercase hex digit turn ID. Prefixes short request_id values (max 63) with scope. Across turns, full IDs retrieve existing receipts only. Omit to clear."}},"required":["policy"],"additionalProperties":false}"""),
        new LlmToolDefinition("wait_for_match_event", "Wait or use timeout_seconds=0 for history. incremental pages forward. Reuse lineup_key to omit unchanged rows.",
            """{"type":"object","properties":{"timeout_seconds":{"type":"integer","minimum":0,"maximum":45,"default":25},"since_seq":{"type":"integer","minimum":0,"default":0},"limit":{"type":"integer","minimum":1,"maximum":200,"default":50},"history_mode":{"type":"string","enum":["latest","incremental"]},"lineup_key":{"type":"string"},"watch_events":{"type":"array","items":{"type":"string","enum":["goal","red_card","yellow_card","injury","fatigue","dugout_advice","half_time","full_time","phase_change","tactics_panel_opened","dialog_opened","match_paused","minute_checkpoint"]}},"until_minute":{"type":"integer","minimum":1,"maximum":130},"minute_interval":{"type":"integer","minimum":1,"maximum":45},"fatigue_threshold":{"type":"integer","minimum":40,"maximum":85,"default":68},"fatigue_min_minute":{"type":"integer","minimum":1,"maximum":120,"default":55},"auto_pause_on_event":{"type":"boolean"},"resume_first":{"type":"boolean","default":false},"include_live_state":{"type":"boolean","default":true}},"additionalProperties":false}"""),
        new LlmToolDefinition("get_screen_snapshot", "Visible text and controls. rows defaults to 25, others 100. Filters AND columns, OR values.",
            """{"type":"object","properties":{"section":{"type":"string","enum":["all","text","controls","tables","rows"],"default":"all"},"query":{"type":"string","maxLength":120},"table_id":{"type":"integer","minimum":1},"filters":{"type":"object","additionalProperties":{"type":"array","items":{"type":"string"},"minItems":1,"maxItems":40}},"offset":{"type":"integer","minimum":0},"limit":{"type":"integer","minimum":1,"maximum":300}},"additionalProperties":false}"""),
        new LlmToolDefinition("scroll_screen_table", "Scroll using table_id and its table_key from rows.",
            """{"type":"object","properties":{"table_key":{"type":"string"},"table_id":{"type":"integer","minimum":1},"direction":{"type":"string","enum":["next","previous","first"]}},"required":["table_id","direction"],"additionalProperties":false}"""),
        new LlmToolDefinition("story_moment", "Record text with title and summary or query moments. video_storyboard writes a file.",
            """{"type":"object","properties":{"operation":{"type":"string","enum":["record","query"]},"title":{"type":"string"},"summary":{"type":"string"},"category":{"type":"string","enum":["goal","match_result","comeback","tactical_masterclass","transfer","youth_debut","injury_drama","press_quote","trophy","milestone","funny","other"],"default":"other"},"importance":{"type":"integer","minimum":1,"maximum":5,"default":3},"tags":{"type":"string"},"players":{"type":"string"},"quote":{"type":"string"},"min_importance":{"type":"integer","minimum":1,"maximum":5},"tag":{"type":"string"},"player":{"type":"string"},"date_from":{"type":"string"},"date_to":{"type":"string"},"limit":{"type":"integer","minimum":1,"maximum":200,"default":30},"format":{"type":"string","enum":["list","video_storyboard"],"default":"list"}},"required":["operation"],"additionalProperties":false}"""),
        new LlmToolDefinition("report_issue", "Report each FM fault immediately. Only ok=true with issueId proves filing. Reuse issue_key on retry.",
            """{"type":"object","properties":{"category":{"type":"string","enum":["bug","feature_request","stuck","ui_mismatch","data_gap"]},"severity":{"type":"string","enum":["low","medium","high","blocker"],"default":"medium"},"title":{"type":"string"},"description":{"type":"string"},"tool_name":{"type":"string"},"repro_steps":{"type":"string"},"expected_save_branch":{"type":"string","minLength":1},"issue_key":{"type":"string","minLength":1,"maxLength":128},"include_diagnostics":{"type":"boolean","default":true}},"required":["category","title","description"],"additionalProperties":false}"""),
        new LlmToolDefinition("get_diagnostics_bundle", "Recent MCP tool audit, log tails, optional live UI probe and active issues only. Omit resolved or archived tickets from BUGS.md.",
            """{"type":"object","properties":{"recent_tool_calls":{"type":"integer","minimum":1,"maximum":50,"default":20},"log_lines":{"type":"integer","minimum":1,"maximum":200,"default":50},"include_ui_probe":{"type":"boolean","default":false},"include_issues":{"type":"boolean","default":true}},"additionalProperties":false}""")
    });

    public FmMcpTool(LlmToolDefinition definition, GameToolSession session)
    {
        _session = session;
        var schemaNode = JsonNode.Parse(definition.ParametersJsonSchema)!;
        if (GameToolSession.SupportsRequestId(definition.Name))
            schemaNode["properties"]!["request_id"] = new JsonObject
            {
                ["type"] = "string"
            };
        var schema = JsonSerializer.SerializeToElement(schemaNode);
        ProtocolTool = new Tool
        {
            Name = definition.Name,
            Description = definition.Description,
            InputSchema = schema,
            Annotations = new ToolAnnotations { ReadOnlyHint = !schema.GetProperty("properties").TryGetProperty("allow_navigation", out _) &&
                (definition.Name.StartsWith("get_", StringComparison.Ordinal) || definition.Name is "wait_for_state_change" or "check_proposal") }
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
        var (data, error, png) = await _session.InvokeAsync(request.Server.SessionId, ProtocolTool.Name, arguments, cancellationToken, reportProgress);
        var metadata = new TextContentBlock { Text = JsonSerializer.Serialize(data, TextJson) };
        return new CallToolResult
        {
            IsError = error,
            StructuredContent = data,
            Content = png is null ? [metadata] : [metadata, ImageContentBlock.FromBytes(png, "image/png")]
        };
    }
}
