using System.Net;
using System.Text;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Orchestration;
using Fm27AiAssistant.Core.Skills;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed partial class AcceptanceSuiteTests
{
    [Fact]
    public async Task Agent_LlmClient_ParsesStreamingParallelToolCallsAndNonStreamingFallback()
    {
        var sse = """
            : keepalive
            data: {"choices":[{"delta":{"reasoning_content":"looking"}}]}

            data: {"choices":[{"delta":{"tool_calls":[{"index":1,"id":"call_b","function":{"name":"get_player_detail","arguments":"{\"que"}},{"index":0,"id":"call_","function":{"name":"get_","arguments":"{}"}}]}}]}

            data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"a","function":{"name":"tactics"}},{"index":1,"function":{"arguments":"ry\":\"Ben White\"}"}}]},"finish_reason":"tool_calls"}]}

            data: [DONE]
            """;
        var json = """
            {"choices":[{"message":{"content":null,"tool_calls":[{"id":"call_c","function":{"name":"get_tactics","arguments":"{}"}}]},"finish_reason":"tool_calls"}]}
            """;
        var requests = new List<string>();
        using var http = new HttpClient(new AgentHttpHandler((body, index) =>
        {
            requests.Add(body);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(index == 0 ? sse : json, System.Text.Encoding.UTF8,
                    index == 0 ? "text/event-stream" : "application/json")
            };
        }));
        using var client = new OpenAiCompatibleLlmClient(http);
        var config = new AssistantConfig { AgentMode = "tools", MaxAgentToolRounds = 10 };
        Assert.Empty(config.Clone().Validate());
        Assert.Equal("tools", config.Clone().AgentMode);
        Assert.Equal(10, config.Clone().MaxAgentToolRounds);
        Assert.Equal(2, new AssistantConfig { AgentMode = "unknown", MaxAgentToolRounds = 0 }.Validate().Count);
        var messages = new List<LlmMessage> { new("user", "read tactic and player") };

        var result = await client.CompleteWithToolsStreamingAsync(config, messages, AgentToolRegistry.Tools, null);
        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal("tool_calls", result.FinishReason);
        Assert.Empty(result.Content);
        Assert.Equal("looking", result.ReasoningContent);
        Assert.Equal(new LlmToolCall("call_a", "get_tactics", "{}"), result.ToolCalls[0]);
        Assert.Equal(new LlmToolCall("call_b", "get_player_detail", """{"query":"Ben White"}"""), result.ToolCalls[1]);
        messages.Add(new LlmMessage("assistant", null) { ToolCalls = result.ToolCalls });
        messages.Add(new LlmMessage("tool", """{"ok":true}""") { ToolCallId = "call_a" });
        var nonStreaming = await client.CompleteWithToolsStreamingAsync(config, messages, AgentToolRegistry.Tools, null);
        Assert.True(nonStreaming.Success, nonStreaming.ErrorMessage);
        Assert.Equal("call_c", Assert.Single(nonStreaming.ToolCalls).Id);
        using var request = JsonDocument.Parse(requests[1]);
        Assert.True(request.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal("auto", request.RootElement.GetProperty("tool_choice").GetString());
        Assert.Equal(AgentToolRegistry.Tools.Count, request.RootElement.GetProperty("tools").GetArrayLength());
        Assert.Equal("function", request.RootElement.GetProperty("tools")[0].GetProperty("type").GetString());
        var sent = request.RootElement.GetProperty("messages");
        Assert.Equal("call_b", sent[1].GetProperty("tool_calls")[1].GetProperty("id").GetString());
        Assert.Equal("call_a", sent[2].GetProperty("tool_call_id").GetString());
    }

    [Theory]
    [InlineData("tools", "high", "stop")]
    [InlineData("legacy", "off", "length")]
    public async Task Chat_StreamsWithoutTheSavedOutputLimit(string agentMode, string thinkingMode, string finishReason)
    {
        var expected = new string('x', 4096) + " End of reply.";
        var reasoning = new string('r', 1500);
        var eventJson = JsonSerializer.Serialize(new
        {
            choices = new[] { new { delta = new { content = expected, reasoning_content = reasoning }, finish_reason = finishReason } }
        });
        var data = Encoding.UTF8.GetBytes($"data: {eventJson}\n\ndata: [DONE]\n");
        using var http = new HttpClient(new AgentHttpHandler((body, requestIndex) =>
        {
            using var request = JsonDocument.Parse(body);
            Assert.False(request.RootElement.TryGetProperty("max_tokens", out _));
            Assert.True(request.RootElement.GetProperty("stream").GetBoolean());
            Assert.Equal(agentMode == "tools", request.RootElement.TryGetProperty("tools", out _));

            // One SSE event takes longer than the idle timeout to arrive in full.
            var stream = agentMode == "tools" ? new PacedModelStream(data) : new MemoryStream(data);
            var content = new StreamContent(stream);
            content.Headers.ContentType = new("text/event-stream");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));
        using var client = new OpenAiCompatibleLlmClient(http);
        var configPath = Path.Combine(_tempDir, "old-agent.json");
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(configPath, JsonSerializer.Serialize(new
        {
            maxTokens = 2048,
            timeoutSeconds = 3,
            thinkingMode,
            agentMode
        }));
        var session = new AssistantSession(new ConfigStore(configPath), new SaveMemoryStore(Path.Combine(_tempDir, "long-replies")),
            client, new AgentGateway { Snapshot = CreateBaseSnapshot("long-reply") });

        var answer = await session.AskAsync(new AssistantTurnRequest { UserMessage = "Print the full reply." });

        Assert.True(answer.Success, answer.ErrorMessage);
        Assert.Equal(expected, answer.AssistantText);
        Assert.Equal(reasoning, answer.ReasoningContent);
        Assert.Equal(finishReason == "length", answer.OutputTruncated);
    }

    [Fact]
    public async Task Agent_ReActLoop_ExecutesReadToolsInParallelAndAnswersGrounded()
    {
        var gateway = new AgentGateway { Snapshot = CreateBaseSnapshot("parallel") };
        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = 0;
        gateway.QueryPlayer = async (query, ct) =>
        {
            if (Interlocked.Increment(ref active) == 2) bothEntered.TrySetResult();
            await bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(3), ct);
            return new PlayerSnapshot { Name = query, PlayerId = 99 };
        };
        var client = new AgentLlm((index, messages, tools) =>
        {
            if (index == 0)
                return Calls(new("t1", "get_tactics", "{}"), new("t2", "get_squad", "{}"),
                    new("t3", "get_tactics", "{}"), new("p1", "get_player_detail", """{"query":"Ben White"}"""),
                    new("p2", "get_player_detail", """{"query":"Kai Havertz"}"""));
            var responses = messages.Where(m => m.Role == "tool").ToDictionary(m => m.ToolCallId!, m => m.Content!);
            Assert.Contains("4-3-3", responses["t1"]);
            Assert.Contains("cached", responses["t3"]);
            Assert.Contains("Ben White", responses["p1"]);
            Assert.Contains("Kai Havertz", responses["p2"]);
            Assert.All(responses.Values, response => Assert.True(response.Length <= 2500));
            return Reply("4-3-3，已查询 Ben White 和 Kai Havertz。");
        });
        var progress = new List<AgentStreamUpdate>();
        var (session, _) = AgentSession(client, gateway);
        var answer = await session.AskAsync(new AssistantTurnRequest { UserMessage = "查一下战术和两名球员" }, progress.Add);
        Assert.True(answer.Success);
        Assert.True(answer.UsedAgentToolLoop);
        Assert.Equal(1, gateway.FullCaptures);
        Assert.Equal(5, answer.ToolTrace.Count);
        Assert.All(answer.ToolTrace, trace => Assert.True(trace.Success, trace.ResultSummary));
        Assert.Contains(progress, update => update.ActiveToolNames.Count == 5);
        Assert.Contains("Ben White", answer.AssistantText);
        Assert.Empty(gateway.Executed);
    }

    [Fact]
    public async Task Agent_WriteTool_StagesProposalWithoutMutatingGame()
    {
        var gateway = new AgentGateway { Snapshot = CreateBaseSnapshot("writes", duringMatch: true) };
        var client = new AgentLlm((index, _, _) => index == 0
            ? Calls(new LlmToolCall("w1", "propose_live_tweak", """{"tweak_id":"EaseOffPressing","rationale":"Preserve stamina"}"""),
                new LlmToolCall("w2", "propose_live_tweak", """{"tweak_id":"fake","rationale":"Invalid"}"""))
            : Reply("请确认降低逼抢。"));
        var (session, memory) = AgentSession(client, gateway);
        var answer = await session.AskAsync(new AssistantTurnRequest { UserMessage = "降低逼抢" });
        Assert.True(answer.Success);
        var proposal = Assert.Single(answer.Proposals);
        Assert.Equal("1-0", proposal.ProposedAtScore);
        Assert.Equal(gateway.Snapshot.Match.StateFingerprint, proposal.ExpectedMatchFingerprint);
        Assert.Equal(proposal.ProposalId, Assert.Single(memory.Load(gateway.Snapshot.Save).PendingProposals).ProposalId);
        Assert.Empty(gateway.Executed);
        Assert.Contains(answer.ToolTrace, t => t.IsWriteProposalTool && !t.Success);
        var changed = gateway.Snapshot with { Match = gateway.Snapshot.Match with { HomeScore = 2 } };
        var before = gateway.Snapshot;
        gateway.Snapshot = changed;
        Assert.Equal(VerificationStatus.Stale, (await session.ConfirmProposalAsync(proposal.ProposalId)).OverallStatus);
        Assert.Empty(gateway.Executed);
        gateway.Snapshot = before;
        Assert.Equal(VerificationStatus.Stale, (await session.ConfirmProposalAsync(proposal.ProposalId)).OverallStatus);
        var fresh = await session.StageProposalAsync(LiveMatchAnalyzer.BuildTweakProposal(before,
            "EaseOffPressing", false, "Preserve stamina"));
        Assert.Equal(VerificationStatus.Applied, (await session.ConfirmProposalAsync(fresh.ProposalId)).OverallStatus);
        Assert.Single(gateway.Executed);
    }

    [Fact]
    public void Agent_SkillCatalog_LoadsBuiltInAndUserCustomMarkdownSkills()
    {
        var directory = Path.Combine(_tempDir, "skills");
        var catalog = new SkillCatalog(directory);
        Assert.Equal(6, catalog.List(false).Count);
        Assert.Contains("70%", catalog.Load("live-match-director", true));
        Assert.Contains("黄牌", catalog.Load("live-match-director", false));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "club.md"), "Use the academy.\n");
        File.WriteAllText(Path.Combine(directory, "override.md"),
            "---\r\nname: prematch-prep\r\ndescription: 'Club-specific: pre-match'\r\n---\r\nCustom preparation.\r\n");
        File.WriteAllText(Path.Combine(directory, "oversized.md"), new string('x', 70_000));
        Assert.Equal(7, catalog.List(true).Count);
        Assert.Equal("Custom preparation.", catalog.Load("PREMATCH-PREP", false));
        Assert.Equal("Use the academy.", catalog.Load("club", true));
        Assert.Contains(catalog.List(false), m => m.Description == "Club-specific: pre-match");
        Assert.Null(catalog.Load("../outside", false));
    }

    [Fact]
    public async Task Agent_UnsupportedToolsError_GracefullyFallsBackToLegacyGroundedPrompt()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new AgentHttpHandler((body, index) =>
        {
            requests.Add(body);
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("tools", out _)
                ? new HttpResponseMessage(HttpStatusCode.UnprocessableEntity) { Content = new StringContent("function calling not supported") }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"choices":[{"message":{"content":"Verified Liverpool"},"finish_reason":"stop"}]}""")
                };
        }));
        using var client = new OpenAiCompatibleLlmClient(http);
        var (session, _) = AgentSession(client, new AgentGateway { Snapshot = CreateBaseSnapshot("legacy") });
        var question = new AssistantTurnRequest { UserMessage = "Read the next opponent", TopicHint = "prematch" };
        var first = await session.AskAsync(question);
        var second = await session.AskAsync(question);
        Assert.True(first.Success, first.ErrorMessage);
        Assert.False(first.UsedAgentToolLoop);
        Assert.False(second.UsedAgentToolLoop);
        Assert.Equal(3, requests.Count);
        Assert.Contains("\"tools\"", requests[0]);
        Assert.DoesNotContain("\"tools\"", requests[1]);
        Assert.DoesNotContain("\"tools\"", requests[2]);
        Assert.Contains("Liverpool", requests[1]);
        Assert.Contains("Ben White", requests[1]);
    }

    [Fact]
    public async Task Agent_ContextMetrics_MinimalHeaderIsSmallerAndExcludesRawToolJsonFromHistory()
    {
        var snapshot = CreateBaseSnapshot("budget");
        var gateway = new AgentGateway { Snapshot = snapshot };
        var client = new AgentLlm((index, messages, tools) =>
        {
            if (index == 0) return Calls(new LlmToolCall("id", "get_squad", "{}"));
            if (index == 1) Assert.Contains(messages, m => m.Role == "tool" && m.Content!.Contains("Ben White"));
            if (index == 2) Assert.DoesNotContain(messages, m => m.Role == "tool" || m.ToolCalls is not null);
            return Reply("已核对阵容。");
        });
        var (session, memory) = AgentSession(client, gateway);
        var request = new AssistantTurnRequest { UserMessage = "检查阵容", TopicHint = "prematch" };
        var legacy = PromptBuilder.BuildPrompt(snapshot, memory.Load(snapshot.Save), request);
        var first = await session.AskAsync(request);
        Assert.True(first.ContextMetrics!.SnapshotContextChars < legacy.Metrics.SnapshotContextChars);
        Assert.True(first.ContextMetrics.EstimatedTokens < legacy.Metrics.EstimatedTokens);
        Assert.Equal(new[] { "user", "assistant" }, memory.Load(snapshot.Save).RecentConversation.Select(t => t.Role));
        Assert.DoesNotContain(memory.Load(snapshot.Save).RecentConversation, t => t.Content.Contains("Ben White"));
        Assert.True((await session.AskAsync(request)).Success);
    }

    [Fact]
    public async Task LiveDgxIntegration_AgentToolCallingSmokeTest_WhenLocalKeyAvailable()
    {
        var key = Environment.GetEnvironmentVariable("FM27_AI_API_KEY");
        var keyFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "opencode", "credentials", "dgx.key");
        if (string.IsNullOrWhiteSpace(key) && File.Exists(keyFile)) key = File.ReadAllText(keyFile).Trim();
        if (string.IsNullOrWhiteSpace(key)) return;
        using var client = new OpenAiCompatibleLlmClient();
        var config = new AssistantConfig { ApiKey = key, AgentMode = "tools", TimeoutSeconds = 30, Temperature = 0 };
        var (session, _) = AgentSession(client, new AgentGateway { Snapshot = CreateBaseSnapshot("dgx-agent") }, config);
        var reply = await session.AskAsync(new AssistantTurnRequest
        {
            UserMessage = "Call get_tactics and get_opponent_intel in parallel. Then name our in-possession formation and next opponent."
        });
        Assert.True(reply.Success, reply.ErrorMessage);
        Assert.Contains(reply.ToolTrace, t => t.ToolName == "get_tactics" && t.Success);
        Assert.Contains(reply.ToolTrace, t => t.ToolName == "get_opponent_intel" && t.Success);
        Assert.Contains("Liverpool", reply.AssistantText, StringComparison.OrdinalIgnoreCase);
    }

    private (AssistantSession Session, SaveMemoryStore Memory) AgentSession(ILlmClient client, AgentGateway gateway, AssistantConfig? config = null)
    {
        var settings = new ConfigStore(Path.Combine(_tempDir, "agent.json"));
        settings.Save(config ?? new AssistantConfig());
        var memory = new SaveMemoryStore(Path.Combine(_tempDir, "agent-saves"));
        return (new AssistantSession(settings, memory, client, gateway, skills: new SkillCatalog(Path.Combine(_tempDir, "skills"))), memory);
    }

    private static LlmCompletionResult Calls(params LlmToolCall[] calls) =>
        new() { Success = true, FinishReason = "tool_calls", ToolCalls = calls.ToList() };

    private static LlmCompletionResult Reply(string content) => new() { Success = true, Content = content, FinishReason = "stop" };

    private sealed class PacedModelStream(byte[] data) : MemoryStream(data)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position < Length)
            {
                await Task.Delay(1250, cancellationToken);
            }
            return await base.ReadAsync(buffer[..Math.Min(buffer.Length, 2048)], cancellationToken);
        }
    }

    private sealed class AgentHttpHandler(Func<string, int, HttpResponseMessage> reply) : HttpMessageHandler
    {
        private int _requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            reply(await request.Content!.ReadAsStringAsync(cancellationToken), _requests++);
    }

    private sealed class AgentLlm(Func<int, IReadOnlyList<LlmMessage>, IReadOnlyList<LlmToolDefinition>?, LlmCompletionResult> reply) : ILlmClient
    {
        private int _calls;
        public Task<LlmCompletionResult> CompleteAsync(AssistantConfig config, IReadOnlyList<LlmMessage> messages,
            CancellationToken cancellationToken = default) => Task.FromResult(reply(_calls++, messages, null));

        public Task<LlmCompletionResult> CompleteWithToolsStreamingAsync(AssistantConfig config, IReadOnlyList<LlmMessage> messages,
            IReadOnlyList<LlmToolDefinition>? tools, Action<string, string>? onProgress, CancellationToken cancellationToken = default) =>
            Task.FromResult(reply(_calls++, messages, tools));

        public Task<LlmHealthCheckResult> CheckConnectionAsync(AssistantConfig config, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LlmHealthCheckResult { Reachable = true });
    }

    private sealed class AgentGateway : IGameGateway
    {
        public required GameSnapshot Snapshot { get; set; }
        public Func<string, CancellationToken, Task<PlayerSnapshot?>>? QueryPlayer { get; set; }
        public int FullCaptures { get; private set; }
        public List<ActionStep> Executed { get; } = new();
        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot with { Squad = new(), Tactic = Snapshot.Tactic with { Starters = new(), Bench = new() } });

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
        {
            FullCaptures++;
            return Task.FromResult(Snapshot);
        }
        public Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
            QueryPlayer?.Invoke(nameOrId, cancellationToken) ?? Task.FromResult<PlayerSnapshot?>(null);

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default)
        {
            Executed.Add(step);
            return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied });
        }
        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }
}
