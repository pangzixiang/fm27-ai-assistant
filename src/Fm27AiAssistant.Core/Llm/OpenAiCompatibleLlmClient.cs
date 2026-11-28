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
            _http = new HttpClient();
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
                    Message = $"HTTP {(int)resp.StatusCode}: {Truncate(body, 200)}"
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
                    ? $"Unable to reach model endpoint: {ex.Message}"
                    : $"无法连接模型服务: {ex.Message}"
            };
        }
    }

    public Task<LlmCompletionResult> CompleteAsync(
        AssistantConfig config,
        IReadOnlyList<LlmMessage> messages,
        CancellationToken cancellationToken = default) =>
        CompleteInternalAsync(config, messages, onProgress: null, cancellationToken);

    public Task<LlmCompletionResult> CompleteStreamingAsync(
        AssistantConfig config,
        IReadOnlyList<LlmMessage> messages,
        Action<string, string>? onProgress,
        CancellationToken cancellationToken = default) =>
        CompleteInternalAsync(config, messages, onProgress, cancellationToken);

    private async Task<LlmCompletionResult> CompleteInternalAsync(
        AssistantConfig config,
        IReadOnlyList<LlmMessage> messages,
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
            cts.CancelAfter(TimeSpan.FromSeconds(config.TimeoutSeconds));

            var thinkingMode = config.EffectiveThinkingMode;
            var effectiveMaxTokens = thinkingMode == "off"
                ? config.MaxTokens
                : Math.Max(config.MaxTokens, 2048);

            var useStream = onProgress is not null;
            var payload = new Dictionary<string, object?>
            {
                ["model"] = config.Model,
                ["messages"] = messages.Select(m => new { role = m.Role, content = m.Content }).ToArray(),
                ["temperature"] = config.Temperature,
                ["max_tokens"] = effectiveMaxTokens,
                ["stream"] = useStream
            };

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
                    ErrorMessage = $"模型接口返回 HTTP {(int)resp.StatusCode}: {Truncate(errBody, 280)}",
                    LatencyMs = sw.ElapsedMilliseconds,
                    Model = config.Model
                };
            }

            var contentType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (useStream && contentType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
            {
                var contentSb = new StringBuilder();
                var reasoningSb = new StringBuilder();
                var resolvedModel = config.Model;
                long lastEmitMs = 0;

                await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (!reader.EndOfStream && !cts.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync();
                    if (line is null) break;
                    var trimmed = line.Trim();
                    if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var data = trimmed[5..].Trim();
                    if (string.IsNullOrEmpty(data) || data == "[DONE]")
                    {
                        break;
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
                            if (first.TryGetProperty("delta", out var delta))
                            {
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
                    catch
                    {
                        // Ignore malformed keepalive SSE chunks.
                    }
                }

                sw.Stop();
                var finalReasoning = reasoningSb.ToString().Trim();
                var finalContent = contentSb.ToString().Trim();
                if (string.IsNullOrWhiteSpace(finalContent) && !string.IsNullOrWhiteSpace(finalReasoning))
                {
                    finalContent = finalReasoning;
                }

                try { onProgress?.Invoke(finalReasoning, finalContent); } catch { }

                var isEnStream = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
                return new LlmCompletionResult
                {
                    Success = !string.IsNullOrWhiteSpace(finalContent),
                    Content = finalContent,
                    ReasoningContent = string.IsNullOrWhiteSpace(finalReasoning) ? null : finalReasoning,
                    ErrorMessage = string.IsNullOrWhiteSpace(finalContent)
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

            if (root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("message", out var msg))
                {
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

            if (string.IsNullOrWhiteSpace(content) && !string.IsNullOrWhiteSpace(reasoning))
            {
                content = reasoning;
            }

            var isEn = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
            return new LlmCompletionResult
            {
                Success = !string.IsNullOrWhiteSpace(content),
                Content = content.Trim(),
                ReasoningContent = string.IsNullOrWhiteSpace(reasoning) ? null : reasoning.Trim(),
                ErrorMessage = string.IsNullOrWhiteSpace(content)
                    ? (isEn ? "Model returned empty content." : "模型返回空内容。")
                    : null,
                StatusCode = (int)resp.StatusCode,
                LatencyMs = sw.ElapsedMilliseconds,
                Model = root.TryGetProperty("model", out var modelEl) && modelEl.GetString() is { Length: > 0 } modelName
                    ? modelName
                    : config.Model
            };
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            var isEn = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
            return new LlmCompletionResult
            {
                Success = false,
                ErrorMessage = isEn
                    ? $"Model request timed out (>{config.TimeoutSeconds}s). FM27 remains responsive."
                    : $"模型请求超时（>{config.TimeoutSeconds}s），游戏界面仍可正常操作。",
                LatencyMs = sw.ElapsedMilliseconds,
                Model = config.Model
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            var isEn = AssistantLanguage.IsEnglish(config.PreferredLanguage, null);
            return new LlmCompletionResult
            {
                Success = false,
                ErrorMessage = isEn
                    ? $"Model service unavailable ({ex.Message}). FM27 remains responsive."
                    : $"模型服务暂不可用（{ex.Message}），游戏界面仍可正常操作。",
                LatencyMs = sw.ElapsedMilliseconds,
                Model = config.Model
            };
        }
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
