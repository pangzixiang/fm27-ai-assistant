using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Localization;

namespace Fm27AiAssistant.Core.Llm;

public sealed class OpenAiCompatibleLlmClient : ILlmClient, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public OpenAiCompatibleLlmClient(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            _ownsHttpClient = true;
        }
    }

    public async Task<LlmHealthCheckResult> CheckConnectionAsync(
        AssistantConfig config,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var errors = config.Validate();
        if (errors.Count > 0)
        {
            return new LlmHealthCheckResult
            {
                Reachable = false,
                LatencyMs = sw.ElapsedMilliseconds,
                Message = string.Join(" ", errors)
            };
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Min(config.TimeoutSeconds, 15)));

            var url = BuildEndpoint(config.BaseUrl, "models");
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyAuth(req, config);

            using var resp = await _http.SendAsync(req, cts.Token);
            var body = await resp.Content.ReadAsStringAsync(cts.Token);
            sw.Stop();

            if (!resp.IsSuccessStatusCode)
            {
                return new LlmHealthCheckResult
                {
                    Reachable = false,
                    LatencyMs = sw.ElapsedMilliseconds,
                    Message = DescribeHttpError((int)resp.StatusCode, body, config, 200)
                };
            }

            var models = new List<string>();
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in data.EnumerateArray())
                    {
                        if (item.TryGetProperty("id", out var idEl) && idEl.GetString() is { Length: > 0 } id)
                        {
                            models.Add(id);
                        }
                    }
                }
            }
            catch
            {
                // Non-standard /models response still counts as reachable if 200 OK.
            }

            var isEn = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
            return new LlmHealthCheckResult
            {
                Reachable = true,
                LatencyMs = sw.ElapsedMilliseconds,
                Models = models,
                Message = isEn
                    ? (models.Count > 0
                        ? $"Connected ({sw.ElapsedMilliseconds} ms), models: {string.Join(", ", models)}"
                        : $"Connected ({sw.ElapsedMilliseconds} ms)")
                    : (models.Count > 0
                        ? $"连接正常 ({sw.ElapsedMilliseconds} ms)，可用模型: {string.Join(", ", models)}"
                        : $"连接正常 ({sw.ElapsedMilliseconds} ms)")
            };
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            var isEn = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
            return new LlmHealthCheckResult
            {
                Reachable = false,
                LatencyMs = sw.ElapsedMilliseconds,
                Message = isEn
                    ? $"Connection timed out ({sw.ElapsedMilliseconds} ms)"
                    : $"连接超时 ({sw.ElapsedMilliseconds} ms)"
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            var isEn = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
            return new LlmHealthCheckResult
            {
                Reachable = false,
                LatencyMs = sw.ElapsedMilliseconds,
                Message = isEn
                    ? $"Unable to reach model endpoint: {RemoveApiKey(ex.Message, config)}"
                    : $"无法连接模型服务: {RemoveApiKey(ex.Message, config)}"
            };
        }
    }

    public Task<LlmCompletionResult> CompleteAsync(
        AssistantConfig config,
        IReadOnlyList<LlmMessage> messages,
        CancellationToken cancellationToken = default) =>
        CompleteInternalAsync(config, messages, null, false, true, null, cancellationToken);

    public Task<LlmCompletionResult> CompleteStreamingAsync(
        AssistantConfig config,
        IReadOnlyList<LlmMessage> messages,
        Action<string, string>? onProgress,
        CancellationToken cancellationToken = default) =>
        CompleteInternalAsync(config, messages, null, true, true, onProgress, cancellationToken);

    public Task<LlmCompletionResult> CompleteWithToolsStreamingAsync(
        AssistantConfig config,
        IReadOnlyList<LlmMessage> messages,
        IReadOnlyList<LlmToolDefinition>? tools,
        Action<string, string>? onProgress,
        CancellationToken cancellationToken = default) =>
        CompleteInternalAsync(config, messages, tools, true, false, onProgress, cancellationToken);

    private async Task<LlmCompletionResult> CompleteInternalAsync(
        AssistantConfig config,
        IReadOnlyList<LlmMessage> messages,
        IReadOnlyList<LlmToolDefinition>? tools,
        bool useStream,
        bool allowReasoningFallback,
        Action<string, string>? onProgress,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var errors = config.Validate();
        if (errors.Count > 0)
        {
            return new LlmCompletionResult
            {
                Success = false,
                ErrorMessage = string.Join(" ", errors),
                LatencyMs = sw.ElapsedMilliseconds,
                Model = config.Model
            };
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var idleTimeout = TimeSpan.FromSeconds(config.TimeoutSeconds);
            cts.CancelAfter(idleTimeout);

            var thinkingMode = config.EffectiveThinkingMode;

            var payload = new Dictionary<string, object?>
            {
                ["model"] = config.Model,
                ["messages"] = messages.Select(SerializeMessage).ToArray(),
                ["temperature"] = config.Temperature,
                ["stream"] = useStream
            };

            if (config.MaxTokens > 0)
            {
                payload["max_tokens"] = thinkingMode == "off" ? config.MaxTokens : Math.Max(config.MaxTokens, 2048);
            }

            if (tools is { Count: > 0 })
            {
                payload["tools"] = tools.Select(tool => new
                {
                    type = "function",
                    function = new
                    {
                        name = tool.Name,
                        description = tool.Description,
                        parameters = JsonSerializer.Deserialize<JsonElement>(tool.ParametersJsonSchema)
                    }
                }).ToArray();
                payload["tool_choice"] = "auto";
            }

            if (thinkingMode == "off")
            {
                payload["chat_template_kwargs"] = new Dictionary<string, object> { ["enable_thinking"] = false };
            }
            else
            {
                payload["reasoning_effort"] = thinkingMode;
                payload["chat_template_kwargs"] = new Dictionary<string, object>
                {
                    ["enable_thinking"] = true,
                    ["reasoning_effort"] = thinkingMode
                };
            }

            var url = BuildEndpoint(config.BaseUrl, "chat/completions");
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            ApplyAuth(req, config);

            using var resp = await _http.SendAsync(
                req,
                useStream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead,
                cts.Token);

            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync(cts.Token);
                sw.Stop();
                return new LlmCompletionResult
                {
                    Success = false,
                    StatusCode = (int)resp.StatusCode,
                    ToolsUnsupportedError = tools is { Count: > 0 } &&
                        (int)resp.StatusCode is 400 or 422 &&
                        new[] { "tool", "function", "unsupported", "not support" }
                            .Any(term => errBody.Contains(term, StringComparison.OrdinalIgnoreCase)),
                    ErrorMessage = DescribeHttpError((int)resp.StatusCode, errBody, config, 280),
                    LatencyMs = sw.ElapsedMilliseconds,
                    Model = config.Model
                };
            }

            var contentType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (contentType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
            {
                var contentSb = new StringBuilder();
                var reasoningSb = new StringBuilder();
                var resolvedModel = config.Model;
                var calls = new SortedDictionary<int, (StringBuilder Id, StringBuilder Name, StringBuilder Args)>();
                var finishReason = string.Empty;
                long lastEmitMs = 0;

                await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
                cts.CancelAfter(Timeout.InfiniteTimeSpan);
                using var reader = new StreamReader(new IdleTimeoutStream(stream, cts, idleTimeout), Encoding.UTF8);
                while (true)
                {
                    var line = await reader.ReadLineAsync();
                    if (line is null) break;
                    var trimmed = line.Trim();
                    if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var data = trimmed[5..].Trim();
                    if (data == "[DONE]")
                    {
                        break;
                    }
                    if (string.IsNullOrEmpty(data))
                    {
                        continue;
                    }

                    try
                    {
                        using var chunk = JsonDocument.Parse(data);
                        var cRoot = chunk.RootElement;
                        if (cRoot.TryGetProperty("model", out var mEl) && mEl.GetString() is { Length: > 0 } mName)
                        {
                            resolvedModel = mName;
                        }

                        if (cRoot.TryGetProperty("choices", out var ch) && ch.ValueKind == JsonValueKind.Array && ch.GetArrayLength() > 0)
                        {
                            var first = ch[0];
                            finishReason = ReadString(first, "finish_reason") ?? finishReason;
                            if (first.TryGetProperty("delta", out var delta))
                            {
                                if (delta.TryGetProperty("tool_calls", out var toolDeltas) && toolDeltas.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var toolDelta in toolDeltas.EnumerateArray())
                                    {
                                        if (!toolDelta.TryGetProperty("index", out var index) || !index.TryGetInt32(out var i))
                                        {
                                            continue;
                                        }
                                        if (!calls.TryGetValue(i, out var call))
                                        {
                                            call = (new StringBuilder(), new StringBuilder(), new StringBuilder());
                                            calls.Add(i, call);
                                        }
                                        call.Id.Append(ReadString(toolDelta, "id"));
                                        if (toolDelta.TryGetProperty("function", out var function))
                                        {
                                            call.Name.Append(ReadString(function, "name"));
                                            call.Args.Append(ReadString(function, "arguments"));
                                        }
                                    }
                                }

                                var updated = false;
                                if (delta.TryGetProperty("reasoning_content", out var rcEl) && rcEl.ValueKind == JsonValueKind.String)
                                {
                                    reasoningSb.Append(rcEl.GetString());
                                    updated = true;
                                }
                                else if (delta.TryGetProperty("reasoning", out var rEl) && rEl.ValueKind == JsonValueKind.String)
                                {
                                    reasoningSb.Append(rEl.GetString());
                                    updated = true;
                                }

                                if (delta.TryGetProperty("content", out var ctEl) && ctEl.ValueKind == JsonValueKind.String)
                                {
                                    contentSb.Append(ctEl.GetString());
                                    updated = true;
                                }

                                if (updated && (sw.ElapsedMilliseconds - lastEmitMs >= 90 || contentSb.Length <= 8))
                                {
                                    lastEmitMs = sw.ElapsedMilliseconds;
                                    try { onProgress?.Invoke(reasoningSb.ToString(), contentSb.ToString()); } catch { }
                                }
                            }
                        }
                    }
                    catch (JsonException)
                    {
                        // Ignore malformed keepalive SSE chunks.
                    }
                }

                sw.Stop();
                var finalReasoning = reasoningSb.ToString().Trim();
                var finalContent = contentSb.ToString().Trim();
                var toolCalls = calls.Values
                    .Where(call => call.Id.Length > 0 && call.Name.Length > 0)
                    .Select(call => new LlmToolCall(call.Id.ToString(), call.Name.ToString(), call.Args.ToString()))
                    .ToList();
                if (allowReasoningFallback && string.IsNullOrWhiteSpace(finalContent) && toolCalls.Count == 0 && !string.IsNullOrWhiteSpace(finalReasoning))
                {
                    finalContent = finalReasoning;
                }

                try { onProgress?.Invoke(finalReasoning, finalContent); } catch { }

                var isEnStream = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
                return new LlmCompletionResult
                {
                    Success = toolCalls.Count > 0 || !string.IsNullOrWhiteSpace(finalContent),
                    Content = finalContent,
                    ToolCalls = toolCalls,
                    FinishReason = finishReason,
                    ReasoningContent = string.IsNullOrWhiteSpace(finalReasoning) ? null : finalReasoning,
                    ErrorMessage = toolCalls.Count == 0 && string.IsNullOrWhiteSpace(finalContent)
                        ? (isEnStream ? "Model returned empty content." : "模型返回空内容。")
                        : null,
                    StatusCode = (int)resp.StatusCode,
                    LatencyMs = sw.ElapsedMilliseconds,
                    Model = resolvedModel
                };
            }

            var body = await resp.Content.ReadAsStringAsync(cts.Token);
            sw.Stop();

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string content = string.Empty;
            string? reasoning = null;
            var parsedCalls = new List<LlmToolCall>();
            var parsedFinishReason = string.Empty;

            if (root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                parsedFinishReason = ReadString(first, "finish_reason") ?? string.Empty;
                if (first.TryGetProperty("message", out var msg))
                {
                    if (msg.TryGetProperty("tool_calls", out var parsed) && parsed.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var call in parsed.EnumerateArray())
                        {
                            if (ReadString(call, "id") is { Length: > 0 } id &&
                                call.TryGetProperty("function", out var function) &&
                                ReadString(function, "name") is { Length: > 0 } name)
                            {
                                parsedCalls.Add(new LlmToolCall(id, name, ReadString(function, "arguments") ?? string.Empty));
                            }
                        }
                    }

                    if (msg.TryGetProperty("content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String)
                    {
                        content = contentEl.GetString() ?? string.Empty;
                    }

                    if (msg.TryGetProperty("reasoning_content", out var reasoningEl) && reasoningEl.ValueKind == JsonValueKind.String)
                    {
                        reasoning = reasoningEl.GetString();
                    }
                    else if (msg.TryGetProperty("reasoning", out var reasoningAlt) && reasoningAlt.ValueKind == JsonValueKind.String)
                    {
                        reasoning = reasoningAlt.GetString();
                    }
                }
            }

            if (allowReasoningFallback && parsedCalls.Count == 0 && string.IsNullOrWhiteSpace(content) && !string.IsNullOrWhiteSpace(reasoning))
            {
                content = reasoning;
            }

            var isEn = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
            return new LlmCompletionResult
            {
                Success = parsedCalls.Count > 0 || !string.IsNullOrWhiteSpace(content),
                Content = content.Trim(),
                ToolCalls = parsedCalls,
                FinishReason = parsedFinishReason,
                ReasoningContent = string.IsNullOrWhiteSpace(reasoning) ? null : reasoning.Trim(),
                ErrorMessage = parsedCalls.Count == 0 && string.IsNullOrWhiteSpace(content)
                    ? (isEn ? "Model returned empty content." : "模型返回空内容。")
                    : null,
                StatusCode = (int)resp.StatusCode,
                LatencyMs = sw.ElapsedMilliseconds,
                Model = root.TryGetProperty("model", out var modelEl) && modelEl.GetString() is { Length: > 0 } modelName
                    ? modelName
                    : config.Model
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            var isEn = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
            return new LlmCompletionResult
            {
                Success = false,
                ErrorMessage = isEn
                    ? $"Timed out waiting for model data (>{config.TimeoutSeconds}s). FM27 remains responsive."
                    : $"等待模型数据超时（>{config.TimeoutSeconds}s），游戏界面仍可正常操作。",
                LatencyMs = sw.ElapsedMilliseconds,
                Model = config.Model
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            var isEn = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
            return new LlmCompletionResult
            {
                Success = false,
                ErrorMessage = isEn
                    ? $"Model service unavailable ({RemoveApiKey(ex.Message, config)}). FM27 remains responsive."
                    : $"模型服务暂不可用（{RemoveApiKey(ex.Message, config)}），游戏界面仍可正常操作。",
                LatencyMs = sw.ElapsedMilliseconds,
                Model = config.Model
            };
        }
    }

    private sealed class IdleTimeoutStream(Stream inner, CancellationTokenSource deadline, TimeSpan idleTimeout) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            deadline.CancelAfter(idleTimeout);
            try
            {
                return await inner.ReadAsync(buffer, deadline.Token);
            }
            finally
            {
                deadline.CancelAfter(Timeout.InfiniteTimeSpan);
            }
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
    }

    private static string? ReadString(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Dictionary<string, object?> SerializeMessage(LlmMessage message)
    {
        var result = new Dictionary<string, object?> { ["role"] = message.Role, ["content"] = message.Content };
        if (message.ToolCalls is { Count: > 0 })
        {
            result["tool_calls"] = message.ToolCalls.Select(call => new
            {
                id = call.Id,
                type = "function",
                function = new { name = call.Name, arguments = call.ArgumentsJson }
            }).ToArray();
            if (!string.IsNullOrEmpty(message.ReasoningContent))
            {
                result["reasoning_content"] = message.ReasoningContent;
            }
        }
        if (message.Role == "tool")
        {
            result["tool_call_id"] = message.ToolCallId;
            if (!string.IsNullOrEmpty(message.ToolName))
            {
                result["name"] = message.ToolName;
            }
        }
        return result;
    }

    private static string BuildEndpoint(string baseUrl, string suffix)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) && suffix == "chat/completions")
        {
            return trimmed;
        }

        return $"{trimmed}/{suffix}";
    }

    private static string DescribeHttpError(int status, string body, AssistantConfig config, int maxLength)
    {
        var english = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
        var detail = status switch
        {
            401 or 403 => english ? "The endpoint rejected authentication. Check the key and its permissions."
                : "模型接口拒绝认证，请核对密钥及其权限。",
            431 => english ? "The endpoint rejected the request header size. Check the model server or proxy limits."
                : "模型接口拒绝了请求头长度，请检查模型服务或代理的限制。",
            _ => Truncate(RemoveApiKey(body, config), maxLength)
        };
        return $"HTTP {status}: {detail}";
    }

    private static string RemoveApiKey(string text, AssistantConfig config)
    {
        var key = config.ApiKey?.Trim();
        return string.IsNullOrEmpty(key) ? text : text.Replace(key, "[redacted]", StringComparison.Ordinal);
    }

    private static void ApplyAuth(HttpRequestMessage request, AssistantConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey.Trim());
        }
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "...";

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }
}
