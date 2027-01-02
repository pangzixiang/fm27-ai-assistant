using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Small, allow-listed observations. Requested targets and observed identities are separate.</summary>
public static class ActionReceiptEvidence
{
    public static JsonElement Registration(string operation, SquadRegistrationSnapshot before,
        SquadRegistrationSnapshot after, bool confirmClicked, string? dialogKey, bool dialogAccepted)
    {
        static object Selection(SquadRegistrationSnapshot value) => new
        {
            competition = value.CompetitionName, pageOpen = value.IsPageOpen, playerCount = value.Players.Count,
            playerIds = value.Players.Select(p => p.PlayerId).OrderBy(id => id),
            selectedIds = value.Players.Where(p => p.IsRegistered).Select(p => p.PlayerId).OrderBy(id => id),
            allRulesMet = value.Rules.Count == 0 ? (bool?)null : value.AllRulesMet,
            hasMadeChanges = value.HasMadeChanges,
            hasUnconfirmedChanges = value.IsPageOpen ? (bool?)value.HasUnconfirmedChanges : null,
            registeredPlayersCount = value.RegisteredPlayersCount
        };
        return JsonSerializer.SerializeToElement(new
        {
            operation, before = Selection(before), after = Selection(after), confirmClicked, dialogKey, dialogAccepted
        });
    }

    // A primary-button invocation and an empty dialog stack are independent of the player's contract.
    public static GameActionApplyResult PlayerRelease(int playerId, string name, bool stillInSquad,
        IEnumerable<PlayerSearchResultEntry> matches, ActiveDialogSnapshot? after,
        ActiveDialogSnapshot? before = null, bool? primaryInvoked = null)
    {
        var free = !stillInSquad && playerId > 0 && !string.IsNullOrWhiteSpace(name) &&
            matches.Any(p => p.PlayerId == playerId && p.IsFreeAgent == true &&
                name.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
        var open = after is { IsOpen: true };
        return new GameActionApplyResult
        {
            ObservedStatus = free ? VerificationStatus.Applied : VerificationStatus.PendingInGame,
            Message = free
                ? $"FM27 confirms {name} ({playerId}) left the squad and is a free agent."
                : $"Release of {name} ({playerId}) is unverified. Read get_game_flow_state. " +
                  "Only a currently open, matching dialog can be answered. Never reuse an earlier dialog. " +
                  "Check the squad and contract, then recheck the original request with check_proposal. Do not resubmit.",
            ReadbackBefore = before is { IsOpen: true } ? $"{before.Title}: {before.Body}" : null,
            ReadbackAfter = free ? "Free agent" : open ? "Dialog open" : "No active dialog",
            NextAction = free ? null : "get_game_flow_state",
            Evidence = JsonSerializer.SerializeToElement(new
            {
                requestedPlayerId = playerId, stillInSquad, freeAgentVerified = free,
                beforeDialogKey = before is { IsOpen: true } ? before.DialogKey : null,
                primaryAttempted = primaryInvoked.HasValue, primaryInvoked,
                activeDialogKey = open ? after!.DialogKey : null
            })
        };
    }

    public static JsonElement Contract(ActionStep step, ContractNegotiationSnapshot? observed = null,
        string? dialogKey = null, string? reason = null, bool? termsMatch = null)
    {
        int? Id(string key) => int.TryParse(step.Parameters.GetValueOrDefault(key), out var id) && id > 0 ? id : null;
        return JsonSerializer.SerializeToElement(new
        {
            operation = step.Parameters.GetValueOrDefault("operation"),
            requestedPlayerId = step.TargetPlayerId ?? Id("playerId"), requestedStaffId = Id("staffId"),
            observedPlayerId = observed?.PlayerId, observedStaffId = observed?.StaffId,
            stage = observed?.Stage, offerSubmitted = observed?.SubmittedToGame, dialogKey, reason, termsMatch
        });
    }

    // A closed panel can echo the previous proposal. Only a live, matching panel can prove a new finalization.
    public static GameActionApplyResult ContractFinalization(ActionStep step, string expectedName,
        ContractNegotiationSnapshot observed, bool panelOpen, bool attempted)
    {
        var matched = step.TargetPlayerId > 0 && ContractNegotiationRules.MatchesTarget(observed, step.TargetPlayerId, expectedName);
        var status = (!attempted || panelOpen) && matched && observed is { Stage: "Submitted", SubmittedToGame: true }
            ? VerificationStatus.Applied
            : attempted && panelOpen && matched && observed.Stage == "BrokenDown"
                ? VerificationStatus.Rejected : VerificationStatus.Unverified;
        var unavailable = attempted && !panelOpen;
        return new GameActionApplyResult
        {
            Submitted = attempted, AlreadyConfigured = !attempted && status == VerificationStatus.Applied,
            ObservedStatus = status, ReadbackUnsupported = status == VerificationStatus.Unverified,
            ReadbackAfter = unavailable ? "PanelClosed" : observed.Stage,
            Evidence = Contract(step, unavailable ? null : observed, reason: unavailable ? "panelClosed" : null),
            Message = status switch
            {
                VerificationStatus.Applied when !attempted => $"The offer for '{expectedName}' was already submitted. No new confirmation was sent.",
                VerificationStatus.Applied => $"FM27 confirmed submission to '{expectedName}'. Check the inbox for the signing decision.",
                VerificationStatus.Rejected => $"Talks broke down for '{expectedName}'.",
                _ => "Cannot verify the same player's final response. Check the negotiation and inbox. Do not resubmit."
            }
        };
    }

    public static JsonElement Substitution(ActionStep step, MatchSnapshot match, string source, string stage = "unknown")
    {
        var slot = int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var s) ? s : (int?)null;
        var visible = source == "visible-bar" && stage == "onPitch" && slot.HasValue
            ? match.VisibleStarters.FirstOrDefault(row => row.StarterIndex == slot) : null;
        var outgoing = int.TryParse(step.Parameters.GetValueOrDefault("offPlayerId"), out var id) ? id : (int?)null;
        return JsonSerializer.SerializeToElement(new
        {
            matchId = match.MatchId, minute = match.Minute, source, stage, slotIndex = slot,
            outgoingPlayerId = outgoing, incomingPlayerId = step.TargetPlayerId,
            hasLiveLineupReadback = match.HasLiveLineupReadback,
            observedShirtNumber = visible?.ShirtNumber, observedPosition = visible?.SlotLabel,
            observedSlotPlayerId = match.KickoffLineup.FirstOrDefault(p => p.SelectionSlotIndex == slot)?.PlayerId,
            subsRemaining = match.SubsRemaining, stoppagesRemaining = match.SubstitutionStoppagesRemaining
        });
    }
}
