using Fm27AiAssistant.Core.Domain;

namespace Fm27AiAssistant.Core.Models;

public enum ContractNegotiationStage
{
    None,
    Started,
    Terms,
    Promises,
    ReadyToFinalize,
    Submitted,
    AwaitingResponse,
    BrokenDown
}

public sealed record ContractNegotiationInputs
{
    public bool PanelVisible { get; init; }
    public bool TermsVisible { get; init; }
    public bool PromisesVisible { get; init; }
    public bool PlayerMatches { get; init; } = true;
    public bool HasRecentProposal { get; init; }
    public bool ProposalSubmittedToGame { get; init; }
    public bool ProposalFinalized { get; init; }
    public string? LastProposalId { get; init; }
    public string? PendingInboxMessageId { get; init; }
    public IReadOnlyList<string>? AvailableActions { get; init; }
    public string? AgentComment { get; init; }
}

public sealed record ContractNegotiationDecision
{
    public ContractNegotiationStage Stage { get; init; } = ContractNegotiationStage.None;
    public bool IsActive { get; init; }
    public bool PlayerMismatch { get; init; }
    public string? LastProposalId { get; init; }
    public bool SubmittedToGame { get; init; }
    public string? PendingInboxMessageId { get; init; }
    public string NextAction { get; init; } = string.Empty;
}

/// <summary>
/// Decides whether a contract negotiation is active from the native panel, the visible term/promise
/// elements and the most recent contract proposal. Element-name suffixes alone are not enough: an offer
/// that was submitted and is waiting for the player's reply has no open panel.
/// </summary>
public static class NegotiationStageMapper
{
    public static ContractNegotiationDecision Evaluate(ContractNegotiationInputs? input)
    {
        if (input is null)
            return new ContractNegotiationDecision { NextAction = "No negotiation state was readable; start one with propose_contract_offer(start_free_agent | start_renewal)." };

        if (!input.PlayerMatches)
            return new ContractNegotiationDecision
            {
                PlayerMismatch = true,
                LastProposalId = input.LastProposalId,
                SubmittedToGame = input.ProposalSubmittedToGame,
                PendingInboxMessageId = input.PendingInboxMessageId,
                NextAction = "Cannot match this player. Read contract_negotiation without a filter and verify the full name and ID."
            };

        if (input.PanelVisible)
        {
            var hasRichSignals = (input.AvailableActions is { Count: > 0 }) || !string.IsNullOrWhiteSpace(input.AgentComment);
            if (hasRichSignals)
            {
                var panel = ContractNegotiationRules.ClassifyPanel(
                    input.PromisesVisible,
                    input.TermsVisible,
                    input.AvailableActions,
                    input.AgentComment);
                return new ContractNegotiationDecision
                {
                    Stage = panel.Stage,
                    IsActive = true,
                    LastProposalId = input.LastProposalId,
                    SubmittedToGame = input.ProposalSubmittedToGame || panel.IsOfferSubmitted,
                    PendingInboxMessageId = input.PendingInboxMessageId,
                    NextAction = panel.NextAction
                };
            }

            var stage = input.PromisesVisible
                ? ContractNegotiationStage.Promises
                : input.TermsVisible ? ContractNegotiationStage.Terms : ContractNegotiationStage.Started;
            return new ContractNegotiationDecision
            {
                Stage = stage,
                IsActive = true,
                LastProposalId = input.LastProposalId,
                SubmittedToGame = input.ProposalSubmittedToGame,
                PendingInboxMessageId = input.PendingInboxMessageId,
                NextAction = stage switch
                {
                    ContractNegotiationStage.Promises => "propose_contract_offer(set_promises | submit_offer)",
                    ContractNegotiationStage.Terms => "propose_contract_offer(submit_offer)",
                    _ => "propose_contract_offer(submit_offer) or read the panel again"
                }
            };
        }

        if (input.HasRecentProposal && input.ProposalSubmittedToGame && !input.ProposalFinalized)
        {
            var awaiting = !string.IsNullOrWhiteSpace(input.PendingInboxMessageId);
            return new ContractNegotiationDecision
            {
                Stage = awaiting ? ContractNegotiationStage.AwaitingResponse : ContractNegotiationStage.Submitted,
                IsActive = true,
                LastProposalId = input.LastProposalId,
                SubmittedToGame = true,
                PendingInboxMessageId = input.PendingInboxMessageId,
                NextAction = awaiting
                    ? "respond_inbox_message(message_id=" + input.PendingInboxMessageId + ", action_id=退出) clears the must-respond offer message"
                    : "The offer was submitted; wait for the player's reply. No MCP action is required."
            };
        }

        return new ContractNegotiationDecision
        {
            LastProposalId = input.LastProposalId,
            SubmittedToGame = input.ProposalSubmittedToGame,
            PendingInboxMessageId = input.PendingInboxMessageId,
            NextAction = input.HasRecentProposal && !input.ProposalFinalized
                ? "The last contract proposal has not reached the game yet; use wait_for_proposal or get_proposal_status."
                : "No negotiation is open. For an accepted transfer, check the original inbox action. Use start_free_agent for unattached players or start_renewal for your squad."
        };
    }
}
