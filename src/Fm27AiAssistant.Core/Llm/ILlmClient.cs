using Fm27AiAssistant.Core.Config;

namespace Fm27AiAssistant.Core.Llm;

public sealed record LlmMessage(string Role, string Content);

public sealed record LlmCompletionResult
{
    public bool Success { get; init; }
    public string Content { get; init; } = string.Empty;
    public string? ReasoningContent { get; init; }
    public string? ErrorMessage { get; init; }
    public int? StatusCode { get; init; }
    public long LatencyMs { get; init; }
    public string Model { get; init; } = string.Empty;
}

public sealed record LlmHealthCheckResult
{
    public bool Reachable { get; init; }
    public long LatencyMs { get; init; }
    public List<string> Models { get; init; } = new();
    public string Message { get; init; } = string.Empty;
}

public interface ILlmClient
{
    Task<LlmCompletionResult> CompleteAsync(
        AssistantConfig config,
        IReadOnlyList<LlmMessage> messages,
        CancellationToken cancellationToken = default);

    Task<LlmCompletionResult> CompleteStreamingAsync(
        AssistantConfig config,
        IReadOnlyList<LlmMessage> messages,
        Action<string, string>? onProgress,
        CancellationToken cancellationToken = default) =>
        CompleteAsync(config, messages, cancellationToken);

    Task<LlmHealthCheckResult> CheckConnectionAsync(
        AssistantConfig config,
        CancellationToken cancellationToken = default);
}
