using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Distinguishes genuine MCP transport/IPC failures (which should set CallToolResult.IsError=true)
/// from normal game-state, validation, or proposal rejections (which are valid structured responses
/// from a healthy server and must NOT trip MCP client circuit breakers such as Hermes's 3-strike 60s lockout).
/// </summary>
public static class McpErrorClassification
{
    public static bool IsTransportOrHostFailure(Exception ex) =>
        ex is IOException or TimeoutException or OperationCanceledException or InvalidDataException;

    public static bool ShouldSetProposalWireIsError(VerificationStatus status) => false;
}
