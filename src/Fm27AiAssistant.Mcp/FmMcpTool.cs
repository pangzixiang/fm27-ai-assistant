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

    public static IEnumerable<LlmToolDefinition> Definitions => GameToolCatalog.Definitions.Concat(new[]
    {
        new LlmToolDefinition("get_status", "The current FM27 save and date, and whether the game can accept writes.",
            """{"type":"object","properties":{},"additionalProperties":false}"""),
        new LlmToolDefinition("confirm_proposal", "Apply a previewed change only after the player confirms it. Repeating this call returns the original result.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"},"preview_version":{"type":"integer","const":1},"queue_if_busy":{"type":"boolean","description":"Queue this already previewed confirmation if another proposal is executing."}},"required":["proposal_id","preview_version"],"additionalProperties":false}"""),
        new LlmToolDefinition("get_proposal_status", "Check a proposal or read back a pending or uncertain game action. Supply proposal_id or request_id.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"},"request_id":{"type":"string"}},"additionalProperties":false}"""),
        new LlmToolDefinition("wait_for_proposal", "Wait for a submitted or queued proposal. Use proposal_id or request_id. On timeout the same receipt is returned. PendingInGame may need a native game action before it can be verified.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"},"request_id":{"type":"string"},"timeout_seconds":{"type":"integer","minimum":1,"maximum":40,"default":25}},"additionalProperties":false}"""),
        new LlmToolDefinition("wait_for_state_change", "Read-only bounded wait for changed flow, settled processing, or playable match. Pass stateEpoch/stateRev from get_game_flow_state as state_epoch/after_rev, and expected_save_branch to stop on a different save.",
            """{"type":"object","properties":{"until":{"type":"string","enum":["changed","settled","match_ready"],"default":"changed"},"after_rev":{"type":"integer","minimum":0},"state_epoch":{"type":"string"},"expected_save_branch":{"type":"string"},"timeout_seconds":{"type":"integer","minimum":1,"maximum":40,"default":25}},"additionalProperties":false}"""),
        new LlmToolDefinition("cancel_proposal", "Cancel a staged proposal before it has been submitted to FM27.",
            """{"type":"object","properties":{"proposal_id":{"type":"string"}},"required":["proposal_id"],"additionalProperties":false}"""),
        new LlmToolDefinition("set_autonomy_policy", "Configure this MCP session's autonomy policy: 'assisted' (default, stage all proposals for human confirmation), 'supervised' (direct flow tools + staged proposals), or 'full_auto' (auto-confirm proposals with optional automatic pre-match save_as checkpoints).",
            """{"type":"object","properties":{"policy":{"type":"string","enum":["assisted","supervised","full_auto"]},"auto_checkpoint_before_match":{"type":"boolean"},"checkpoint_prefix":{"type":"string"}},"required":["policy"],"additionalProperties":false}"""),
        new LlmToolDefinition("capture_game_screenshot", "Capture the live FM27 game frame at the main menu or in a save. Returns the PNG directly as an MCP image for the caller to keep; no copy is stored on the game host.",
            """{"type":"object","properties":{"label":{"type":"string","description":"Short slug for filename, e.g. derby-winner-90min."},"category":{"type":"string","enum":["highlight","tactics","transfer","table","trophy","bug","general"],"default":"general"}},"additionalProperties":false}"""),
        new LlmToolDefinition("record_story_moment", "Record a structured highlight/story moment (with optional automatic screenshot returned as an MCP image, and live match/date metadata) into the save's chronicle for later AI recall or short-video generation.",
            """{"type":"object","properties":{"title":{"type":"string"},"summary":{"type":"string"},"category":{"type":"string","enum":["goal","match_result","comeback","tactical_masterclass","transfer","youth_debut","injury_drama","press_quote","trophy","milestone","funny","other"],"default":"other"},"importance":{"type":"integer","minimum":1,"maximum":5,"default":3},"tags":{"type":"string","description":"Comma-separated tags."},"players":{"type":"string","description":"Comma-separated player names."},"quote":{"type":"string","description":"Optional memorable commentary or press quote."},"take_screenshot":{"type":"boolean","default":true,"description":"Return the current frame as an MCP image; nothing is stored on the game host."}},"required":["title","summary"],"additionalProperties":false}"""),
        new LlmToolDefinition("query_story_moments", "Query recorded story moments for the active save, or export a chronological short-video storyboard pack (format=video_storyboard).",
            """{"type":"object","properties":{"category":{"type":"string"},"min_importance":{"type":"integer","minimum":1,"maximum":5},"tag":{"type":"string"},"player":{"type":"string"},"date_from":{"type":"string"},"date_to":{"type":"string"},"limit":{"type":"integer","minimum":1,"maximum":200,"default":30},"format":{"type":"string","enum":["list","video_storyboard"],"default":"list"}},"additionalProperties":false}"""),
        new LlmToolDefinition("report_issue", "Submit a structured bug, stuck-state, UI-mismatch, or feature-request report with automatic game flow state, visible UI probe, recent MCP tool call audit trail, log tails, and an optional screenshot returned as an MCP image. The bundle on the game host keeps the diagnostics only.",
            """{"type":"object","properties":{"category":{"type":"string","enum":["bug","feature_request","stuck","ui_mismatch","data_gap"]},"severity":{"type":"string","enum":["low","medium","high","blocker"],"default":"medium"},"title":{"type":"string"},"description":{"type":"string"},"tool_name":{"type":"string"},"repro_steps":{"type":"string"},"include_screenshot":{"type":"boolean","default":true},"include_diagnostics":{"type":"boolean","default":true}},"required":["category","title","description"],"additionalProperties":false}"""),
        new LlmToolDefinition("get_diagnostics_bundle", "Inspect recent MCP tool call history, mcp.log/bootstrap.log/BepInEx log tails, optional live Unity UI control probe, and previously reported issues.",
            """{"type":"object","properties":{"recent_tool_calls":{"type":"integer","minimum":1,"maximum":50,"default":20},"log_lines":{"type":"integer","minimum":1,"maximum":200,"default":50},"include_ui_probe":{"type":"boolean","default":false},"include_issues":{"type":"boolean","default":true}},"additionalProperties":false}"""),
        new LlmToolDefinition("wait_for_match_event", "Block until a live match event or minute checkpoint occurs (eliminates sleep-polling lag). Monitors score/goals, red cards, yellow cards, injuries, fatigue drops, phase changes (half-time/full-time), forced tactics panel/modal dialogs, and unexpected pauses at ~250ms in-process resolution. Automatically pauses the match on trigger by default so you can analyze and adjust tactics at the exact minute. Pass since_seq from the previous cursorSeq to avoid missing events, and resume_first=true to resume playback and immediately resume watching.",
            """{"type":"object","properties":{"since_seq":{"type":"integer","minimum":0,"default":0,"description":"Cursor sequence number from previous wait_for_match_event or get_match_events call. 0 watches only new events from now."},"watch_events":{"type":"array","items":{"type":"string","enum":["goal","red_card","yellow_card","injury","fatigue","dugout_advice","half_time","full_time","phase_change","tactics_panel_opened","dialog_opened","match_paused","minute_checkpoint"]},"description":"Optional subset of events to wake on. Defaults to goal, red_card, yellow_card, injury, fatigue, half_time, full_time, phase_change, tactics_panel_opened, dialog_opened, match_paused (excludes dugout_advice unless explicitly listed)."},"until_minute":{"type":"integer","minimum":1,"maximum":130,"description":"Optional target match minute checkpoint (e.g. 60 for planned substitutions)."},"minute_interval":{"type":"integer","minimum":1,"maximum":45,"description":"Optional relative minute interval from current minute before waking."},"fatigue_threshold":{"type":"integer","minimum":40,"maximum":85,"default":68,"description":"Condition percentage threshold for fatigue alerts."},"fatigue_min_minute":{"type":"integer","minimum":1,"maximum":120,"default":55,"description":"Earliest match minute to emit fatigue alerts."},"timeout_seconds":{"type":"integer","minimum":5,"maximum":45,"default":25,"description":"Maximum seconds to wait (default 25, max 45 to stay safely below 60s MCP client timeouts) before returning timeout with latest cursorSeq."},"auto_pause_on_event":{"type":"boolean","default":true,"description":"Automatically pause the live match immediately when an event or checkpoint triggers."},"resume_first":{"type":"boolean","default":false,"description":"If the match is currently paused (without an open modal dialog), resume playback before waiting."},"include_live_state":{"type":"boolean","default":true,"description":"Include compact live lineup, bench, tweaks, and score snapshot on return."}},"additionalProperties":false}"""),
        new LlmToolDefinition("get_match_events", "Read the real-time in-match event journal captured since since_seq without blocking, along with the latest cursorSeq.",
            """{"type":"object","properties":{"since_seq":{"type":"integer","minimum":0,"default":0},"limit":{"type":"integer","minimum":1,"maximum":200,"default":50}},"additionalProperties":false}""")
    });

    public FmMcpTool(LlmToolDefinition definition, GameToolSession session)
    {
        _session = session;
        var schemaNode = JsonNode.Parse(definition.ParametersJsonSchema)!;
        if (GameToolSession.SupportsRequestId(definition.Name))
            schemaNode["properties"]!["request_id"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = "Unique caller-generated ID for this write. Reuse only for the same arguments when recovering the original receipt."
            };
        var schema = JsonSerializer.SerializeToElement(schemaNode);
        ProtocolTool = new Tool
        {
            Name = definition.Name,
            Description = definition.Description,
            InputSchema = schema,
            Annotations = new ToolAnnotations { ReadOnlyHint = definition.Name.StartsWith("get_", StringComparison.Ordinal) ||
                definition.Name is "wait_for_proposal" or "wait_for_state_change" }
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
