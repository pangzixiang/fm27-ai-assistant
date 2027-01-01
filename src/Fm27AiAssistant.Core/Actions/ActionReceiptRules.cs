using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Actions;

/// <summary>Separate the initial invocation from later observations, which never submit a new action.</summary>
internal static class ActionReceiptRules
{
    internal static GameActionApplyResult NormalizeSubmission(GameActionApplyResult result) =>
        result is { ObservedStatus: VerificationStatus.PendingInGame, Submitted: false }
            ? result with { ObservedStatus = VerificationStatus.Rejected, Verification = "notApplied" }
            : result;

    internal static string BusinessRead(ActionStep step) => step.Kind switch
    {
        AssistantActionKind.ManageSquadRegistration or AssistantActionKind.ManageShirtNumbers => "get_registration_and_numbers",
        AssistantActionKind.ManageContractOffer or AssistantActionKind.SubmitTransferOrLoanBid or
            AssistantActionKind.RespondTransferOffer or AssistantActionKind.ManagePlayerTransferStatus => "get_transfers_and_contracts",
        AssistantActionKind.ApplyManagerCareerAction => "get_club_management",
        AssistantActionKind.InitializeTacticAndLineup => "get_tactics",
        AssistantActionKind.InitializeSetPieces => "get_set_pieces_and_roles",
        _ when step.RequiresDuringMatch => "get_live_match_state",
        _ => "get_game_flow_state"
    };

    internal static StepExecutionOutcome Observe(ActionStep step, GameActionApplyResult result,
        StepExecutionOutcome? prior = null, bool readOnly = false)
    {
        // Unsupported is a capability statement. No observation has replaced the native receipt.
        if (prior is not null && result.ReadbackUnsupported)
            return prior with { ReadbackUnsupported = true, NextAction = prior.NextAction ?? BusinessRead(step) };

        var submitted = prior?.SubmittedToGame ?? (!readOnly && result.Submitted);
        var blocked = result.ObservedStatus is VerificationStatus.PendingInGame or VerificationStatus.Unverified &&
                      (!submitted || result.ReadbackUnsupported);
        return new StepExecutionOutcome
        {
            StepId = step.StepId, Title = step.Title, Status = result.ObservedStatus,
            SubmittedToGame = submitted, Message = result.Message,
            ReadbackBefore = prior?.ReadbackBefore ?? result.ReadbackBefore,
            ReadbackAfter = result.ReadbackAfter,
            ReadbackUnsupported = result.ReadbackUnsupported, Verification = result.Verification,
            NextAction = result.NextAction ?? (blocked ? BusinessRead(step) : null),
            AlreadyConfigured = result.AlreadyConfigured ?? prior?.AlreadyConfigured,
            Evidence = result.Evidence ?? prior?.Evidence,
            InitialEvidence = prior?.InitialEvidence ?? (result.Evidence is null ? null : prior?.Evidence),
            InitialMessage = prior?.InitialMessage ?? prior?.Message,
            InitialReadbackAfter = prior?.InitialMessage is not null ? prior.InitialReadbackAfter : prior?.ReadbackAfter
        };
    }
}
