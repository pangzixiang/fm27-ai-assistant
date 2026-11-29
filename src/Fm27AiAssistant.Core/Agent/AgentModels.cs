using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Agent;

public sealed record AgentToolCallRecord
{
    public string CallId { get; init; } = string.Empty;
    public string ToolName { get; init; } = string.Empty;
    public string ArgumentsSummary { get; init; } = string.Empty;
    public bool Success { get; init; }
    public bool IsWriteProposalTool { get; init; }
    public string ResultSummary { get; init; } = string.Empty;
    public long DurationMs { get; init; }
    public string? NavigationScreen { get; init; }
}

public sealed record AgentStreamUpdate
{
    public string ReasoningSoFar { get; init; } = string.Empty;
    public string ContentSoFar { get; init; } = string.Empty;
    public string? ActiveToolName { get; init; }
    public IReadOnlyList<string> ActiveToolNames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<AgentToolCallRecord> CompletedTools { get; init; } = Array.Empty<AgentToolCallRecord>();
}

internal sealed record AgentToolResult(string Json, AgentToolCallRecord Trace, ActionProposal? Proposal);
