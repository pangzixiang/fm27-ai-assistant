using System.Text.Json;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Mcp;

internal sealed partial class GameToolSession
{
    // Access only under _gate. A client reconnect, a new request scope or replaying a receipt
    // must neither forget an outstanding submission nor reopen one already verified.
    private readonly Dictionary<string, RegistrationReview> _registrationReviews = new(StringComparer.Ordinal);

    private sealed record RegistrationReview(string Branch, string Date, string ProposalId, string Competition,
        HashSet<int>? Players, HashSet<int> Selected, string? DialogKey)
    {
        public bool Attempted { get; set; }
        public bool Closed { get; set; }
    }

    private static HashSet<int>? RegistrationIds(JsonElement before, string field)
    {
        if (!before.TryGetProperty(field, out var values) || values.ValueKind != JsonValueKind.Array)
            return null;
        var ids = new HashSet<int>();
        foreach (var value in values.EnumerateArray())
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var id) || id <= 0 || !ids.Add(id))
                return null;
        return ids.Count > 0 ? ids : null;
    }

    private void TrackRegistrationSubmission(ProposalRecord entry, ActionExecutionResult result)
    {
        if (result.OverallStatus != VerificationStatus.Unverified ||
            entry.Proposal.Steps is not [{ Kind: AssistantActionKind.ManageSquadRegistration } action] ||
            action.Parameters.GetValueOrDefault("operation") != "confirm" ||
            result.StepOutcomes is not [{ Status: VerificationStatus.Unverified, SubmittedToGame: true,
                Evidence: { ValueKind: JsonValueKind.Object } evidence } step] ||
            step.StepId != action.StepId || ReadString(evidence, "operation") != "confirm" ||
            !ReadBool(evidence, "confirmClicked", false) || !evidence.TryGetProperty("before", out var before) ||
            !ReadBool(before, "pageOpen", false) || ReadString(before, "competition") is not { Length: > 0 } competition ||
            RegistrationIds(before, "selectedIds") is not { } selected)
            return;

        // The selection is sufficient to stop further writes. An incomplete roster is never
        // sufficient to lift that stop, even if a re-opened editor displays the same count.
        var players = RegistrationIds(before, "playerIds");
        if (players is null || !players.IsSupersetOf(selected) ||
            ReadInt(before, "playerCount", -1, 0, int.MaxValue) != players.Count ||
            ReadInt(before, "registeredPlayersCount", -1, 0, int.MaxValue) != selected.Count)
            players = null;

        var branch = entry.Proposal.SaveBranchKey;
        var key = ReadString(evidence, "dialogKey");
        var accepted = ReadBool(evidence, "dialogAccepted", false);
        _registrationReviews.TryAdd(branch, new RegistrationReview(branch, entry.PreviewDate, entry.Proposal.ProposalId,
            competition, players, selected, key) { Attempted = accepted, Closed = accepted && !string.IsNullOrWhiteSpace(key) });
    }

    private async Task<bool> IsRegistrationAnswerAsync(RegistrationReview review, string name, JsonElement arguments,
        CancellationToken ct)
    {
        if (name != "respond_dialog" || review.Attempted || string.IsNullOrWhiteSpace(review.DialogKey) ||
            ReadString(arguments, "expected_dialog_key") != review.DialogKey || ReadString(arguments, "action") != "primary")
            return false;

        var flow = await game.QueryGameFlowStateAsync(ct);
        return flow.IsLoaded && flow.SaveBranchKey == review.Branch && flow.CurrentDate == review.Date &&
            flow.ActiveDialog is { IsOpen: true } dialog && dialog.DialogKey == review.DialogKey &&
            (ReadString(arguments, "expected_title") is not { } title || title == dialog.Title);
    }

    private static bool RegistrationDialogClosed(RegistrationReview review, JsonElement reply) =>
        ReadBool(reply, "ok", false) && ReadBool(reply, "submitted", false) &&
        ReadString(reply, "status") == "Applied" && ReadString(reply, "readbackAfter") == "Closed" &&
        !ReadBool(reply, "flowStateNeedsRefresh", false) && reply.TryGetProperty("flowState", out var flow) &&
        ReadBool(flow, "isLoaded", false) && ReadString(flow, "saveBranchKey") == review.Branch &&
        ReadString(flow, "currentDate") == review.Date &&
        (!flow.TryGetProperty("activeDialog", out var dialog) || dialog.ValueKind == JsonValueKind.Null);

    private async Task CheckRegistrationReadAsync(RegistrationReview review, JsonElement reply, CancellationToken ct)
    {
        if (!ReadBool(reply, "ok", false) || !reply.TryGetProperty("data", out var page) ||
            !ReadBool(page, "isPageOpen", false) || ReadBool(page, "hasMadeChanges", true) ||
            ReadBool(page, "hasUnconfirmedChanges", true) || !page.TryGetProperty("players", out var rows) ||
            rows.ValueKind != JsonValueKind.Array || review.Players is not { } players ||
            rows.GetArrayLength() != players.Count ||
            ReadString(page, "competitionName") != review.Competition ||
            ReadInt(page, "registeredPlayersCount", -1, 0, int.MaxValue) != review.Selected.Count)
            return;

        var seen = new HashSet<int>();
        foreach (var player in rows.EnumerateArray())
        {
            var id = ReadInt(player, "playerId", -1, 0, int.MaxValue);
            if (!players.Contains(id) || !seen.Add(id) || !player.TryGetProperty("isRegistered", out var selected) ||
                selected.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                selected.GetBoolean() != review.Selected.Contains(id)) return;
        }
        var flow = await game.QueryGameFlowStateAsync(ct);
        if (flow.IsLoaded && flow.ActiveDialog is null && flow.SaveBranchKey == review.Branch &&
            flow.CurrentDate == review.Date)
            _registrationReviews.Remove(review.Branch);
    }

    private const string RegistrationInstructions =
        "A registration submission is unresolved. Do not resubmit, confirm by inbox or advance. " +
        "Check get_game_flow_state. Only answer the matching registration dialog once. " +
        "Read get_registration_and_numbers(section=registration, allow_navigation=true). " +
        "If the full selection or draft flags remain uncertain after re-opening, report_issue and stop.";

    private (JsonElement, bool) RejectForRegistration(RegistrationReview review, string name, RequestIdentity? identity)
    {
        var (reply, _) = Reply(new { ok = false, status = "Rejected", reason = "RegistrationReview",
            submitted = false, blockingProposalId = review.ProposalId, message = RegistrationInstructions });
        if (identity is not null) ReserveRequest(identity, proposalId: null, review.Branch);
        return DirectReceipt(name, reply, identity);
    }
}
