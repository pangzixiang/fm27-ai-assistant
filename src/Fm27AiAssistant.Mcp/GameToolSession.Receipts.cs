using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Mcp;

internal sealed partial class GameToolSession
{
    private const int MaxQueuedConfirmations = 12;
    private readonly Queue<(ProposalRecord Entry, JsonElement Arguments)> _queuedConfirmations = new();
    private readonly Dictionary<string, (JsonElement Data, bool Error)> _directReceipts = new(StringComparer.Ordinal);
    private readonly string _requestJournal = Path.Combine(dataDirectory, "request-journal");

    internal static bool SupportsRequestId(string name) => GameToolCatalog.IsProposal(name) ||
        McpToolConsolidation.IsConsolidatedDirectAction(name) ||
        name is "handle_dugout_advice" or "reset_match_tweaks";

    private (JsonElement Data, bool Error, byte[]? Png) FinishCall(string name, JsonElement arguments,
        (JsonElement Data, bool Error) outcome, byte[]? png, long elapsedMs, long queueWaitMs)
    {
        // A game-state refusal is a normal reply with an application status. Hermes reserves its
        // transport breaker for failures to obtain a usable reply.
        var status = ReadString(outcome.Data, "status");
        if (status is null && outcome.Data.TryGetProperty("result", out var nested) && nested.ValueKind == JsonValueKind.Object &&
            ReadString(nested, "status") is { } innerStatus)
        {
            var response = JsonNode.Parse(outcome.Data.GetRawText())!.AsObject();
            response["status"] = status = innerStatus;
            foreach (var key in new[] { "message", "submitted", "flowStateNeedsRefresh", "changedSlot", "teamSubmitted",
                "targetReached", "daysElapsed", "stopReason", "verification", "alreadyConfigured", "readbackUnsupported", "evidence" })
                if (nested.TryGetProperty(key, out var value)) response[key] = JsonNode.Parse(value.GetRawText());
            if (ReadString(outcome.Data, "receiptSource") is not ("cached" or "journal") &&
                nested.TryGetProperty("nextAction", out var next)) response["nextAction"] = JsonNode.Parse(next.GetRawText());
            outcome.Data = JsonSerializer.SerializeToElement(response, Json);
        }
        outcome = (WithRecovery(name, status, AnnotateDirectFlow(outcome.Data)), outcome.Error);
        var error = outcome.Error && status is not ("Busy" or "Rejected" or "Stale" or "Unverified" or "PartialStopped" or "UnknownOutcome" or "NotReady");
        if (name != "get_diagnostics_bundle")
            RecordAudit(name, arguments, outcome.Data, error, elapsedMs, queueWaitMs);
        return (outcome.Data, error, png);
    }

    // Never copy an arbitrary native action into a recovery instruction. All targets below
    // are bounded reads. Only response IDs, never unverified request arguments, can be used.
    private sealed record Recovery(string Code, string? Tool = null, object? Arguments = null)
    {
        public bool Resubmit => false;
    }

    private static Recovery ReadIndividualTraining() => new("verify_in_game", "get_training",
        new { section = "overview", include_individual = true });

    private static bool UnsubmittedTraining(JsonElement data)
    {
        if (!data.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array ||
            steps.GetArrayLength() != 1) return false;
        var step = steps[0];
        return ReadString(step, "kind") is "ApplyIndividualTraining" or "ClearIndividualTraining" &&
            ReadString(step, "verification") is "trainingTargetNotBound" or "trainingChoiceUnavailable" &&
            ReadString(step, "status") == "Rejected" && !ReadBool(step, "submittedToGame", true);
    }

    private static bool CheckPlayerStatusDialog(JsonElement data) =>
        data.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array &&
        steps.GetArrayLength() == 1 && ReadString(steps[0], "kind") == "ManagePlayerTransferStatus" &&
        ReadBool(steps[0], "submittedToGame", false) && ReadString(steps[0], "nextAction") == "get_game_flow_state";

    private static Recovery ObserveDomain(string name, JsonElement data)
    {
        static Recovery Read(string tool, object? args = null) => new("verify_in_game", tool, args ?? new { });
        var flow = Read("get_game_flow_state");
        if (ReadBool(data, "journalReplay", false) || ReadBool(data, "flowStateNeedsRefresh", false))
            return flow;
        var tool = data.TryGetProperty("timing", out var timing) ? ReadString(timing, "name") : null;
        tool ??= ReadString(data, "requestTool") ?? name;
        // A generic list confirmation or a blocked negotiation may still own a modal.
        // Inspect the flow before changing pages. A pending substitution needs the panel first.
        if (tool == "propose_registration_and_numbers") return flow;
        if (tool is "propose_match_substitution" or "control_match_flow") return Read("get_match_day_flow");
        if (tool == "respond_conversation") return Read("get_active_conversation");
        if (tool == "manage_save_game") return Read("manage_save_game", new { operation = "list" });
        if (tool == "manage_shortlist_and_scouting")
        {
            // Do not navigate away from a cost dialog. Cached receipts have no native nextAction.
            if (data.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Object &&
                ReadString(details, "reason") is "dialogOpen" or "invocationOrReadbackFailed") return flow;
            return Read("get_inbox", new { mode = "alerts", allow_navigation = false });
        }
        if (ReadString(data, "status") == "PartialStopped") return flow;
        if (!data.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array ||
            steps.GetArrayLength() != 1) return flow;
        var step = steps[0];
        if (!ReadBool(step, "submittedToGame", false)) return flow;
        if (ReadString(step, "kind") is "ApplyIndividualTraining" or "ClearIndividualTraining" &&
            ReadString(step, "nextAction") == "get_training") return ReadIndividualTraining();
        return (tool, ReadString(step, "nextAction")) switch
        {
            (_, "get_game_flow_state") => flow,
            ("propose_contract_offer", _) => Read("get_transfers_and_contracts",
                new { section = "contract_negotiation", allow_navigation = false }),
            ("propose_transfer_action", _) => Read("get_transfers_and_contracts",
                new { section = "offers", allow_navigation = false }),
            ("propose_match_tweak", _) or (_, "get_live_match_state") => Read("get_live_match_state"),
            (_, "get_tactics") => Read("get_tactics", new { section = "overview" }),
            (_, "get_set_pieces_and_roles") => Read("get_set_pieces_and_roles", new { section = "routines" }),
            (_, "get_club_management") => Read("get_club_management",
                new { section = "job_centre", view = "vacancies", allow_navigation = false }),
            _ => flow
        };
    }

    private static bool BlockedBeforeSubmission(JsonElement data) =>
        ReadString(data, "verification") == "notApplied" ||
        data.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array &&
        steps.EnumerateArray().Any(step => ReadString(step, "verification") == "notApplied");

    private static JsonElement WithRecovery(string name, string? status, JsonElement data)
    {
        var lookup = name is "check_proposal" or "get_proposal_status" or "wait_for_proposal";
        var proposal = ReadString(data, "proposalId");
        var request = ReadString(data, "requestId");
        var replay = ReadBool(data, "journalReplay", false);
        var reason = ReadString(data, "reason");
        Recovery? recovery = status switch
        {
            // Busy.proposalId identifies the *blocking* proposal, never the caller's receipt.
            "Busy" => new(lookup ? "lookup_busy" : "wait_for_idle", "get_status", new { }),
            "Rejected" when reason == "RequestIdConflict" && !string.IsNullOrWhiteSpace(request) =>
                new("inspect_original", "check_proposal", new { request_id = request, timeout_seconds = 0 }),
            "Rejected" when reason == "IssuePause" => new("stop"),
            "Rejected" when reason == "ConversationReview" => new("verify_in_game", "get_active_conversation", new { }),
            "Rejected" when reason == "RegistrationReview" => new("verify_in_game", "get_game_flow_state", new { }),
            "Rejected" when reason == "RequestScopeMismatch" => new("verify_scope", "get_status", new { }),
            "Rejected" when !replay && UnsubmittedTraining(data) => ReadIndividualTraining(),
            "Rejected" when BlockedBeforeSubmission(data) => new("verify_in_game", "get_game_flow_state", new { }),
            "Processing" or "Queued" when !replay && !string.IsNullOrWhiteSpace(proposal) =>
                new("wait_for_receipt", "check_proposal", new { proposal_id = proposal, timeout_seconds = 25 }),
            _ when !replay && (ReadString(data, "matchPauseOutcome") is "heldForReview" or "resumeUnconfirmed" ||
                status is "PendingInGame" or "Unverified" or "PartialStopped" &&
                data.TryGetProperty("steps", out var changes) && changes.ValueKind == JsonValueKind.Array &&
                changes.EnumerateArray().Any(s => ReadString(s, "kind") == "MakeMatchSubstitution")) =>
                new("verify_in_game", "get_match_day_flow", new { }),
            // A release may already have answered its native confirmation. Check live flow before any other action.
            "PendingInGame" or "Unverified" when CheckPlayerStatusDialog(data) =>
                new("verify_in_game", "get_game_flow_state", new { }),
            "PendingInGame" or "Unverified" or "PartialStopped" when !lookup && !replay && !string.IsNullOrWhiteSpace(proposal) &&
                ReadBool(data, "canRecheck", false) && ReadString(data, "receiptSource") == "execution" &&
                (!data.TryGetProperty("timing", out var timing) || ReadString(timing, "name") != "propose_match_substitution") =>
                new("check_receipt", "check_proposal", new { proposal_id = proposal, timeout_seconds = 0 }),
            "PendingInGame" or "Unverified" or "UnknownOutcome" or "PartialStopped" or "Stale" or "NotReady" =>
                ObserveDomain(name, data),
            "NotFound" when lookup => new("verify_scope", "get_status", new { }),
            "TransportError" => new("verify_connection", "get_status", new { }),
            _ => null
        };
        if (recovery is null) return data;
        var response = JsonNode.Parse(data.GetRawText())!.AsObject();
        response["nextAction"] = recovery.Tool;
        response["recovery"] = JsonSerializer.SerializeToNode(recovery, Json);
        return JsonSerializer.SerializeToElement(response, Json);
    }

    private List<McpToolAuditEntry> ReadAudit(int count, string branch)
    {
        lock (_auditTrail) return _auditTrail.Where(x => x.SaveBranchKey == branch).TakeLast(count).ToList();
    }

    private async Task<(JsonElement, bool)> WaitForProposalAsync(JsonElement arguments, CancellationToken ct,
        Func<string, CancellationToken, Task>? reportProgress)
    {
        CheckKeys(arguments, "proposal_id", "request_id", "timeout_seconds");
        var timeout = TimeSpan.FromSeconds(ReadInt(arguments, "timeout_seconds", 25, 1, 40));
        var timer = Stopwatch.StartNew();
        (JsonElement, bool) last = Reply(new { ok = false, status = "Busy", retryAfterMs = 1000 });
        var announced = false;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(timeout);
        try
        {
            while (timer.Elapsed < timeout)
            {
                Task? completion;
                string proposalId;
                await _gate.WaitAsync(budget.Token);
                try
                {
                    if (TryResolveRequestReceipt(arguments, out var receipt, isWait: true)) return receipt;
                    var entry = Find(arguments);
                    proposalId = entry.Proposal.ProposalId;
                    last = Show(entry);
                    completion = entry.IsQueued && entry.Result is null ? entry.QueueCompletion.Task :
                        entry.Execution is { IsCompleted: false } ? entry.Execution : null;
                    if (completion is null && _activeProposal is null)
                    {
                        // The budget is for the in-flight execution. An in-game decision needs
                        // a domain read or player action, not a stream of identical rechecks.
                        return await ReadbackAsync(arguments, budget.Token);
                    }
                    else if (completion is null && entry.Result != null && !CanRecheck(entry.Result))
                        return last;
                    else if (completion is null && entry.Execution is null && entry.Result is null)
                        return last;
                }
                finally { _gate.Release(); }
                if (!announced && reportProgress is not null)
                {
                    announced = true;
                    await reportProgress($"Waiting for FM27 proposal {proposalId}.", budget.Token);
                }
                if (completion is not null) await completion.WaitAsync(budget.Token);
                else await Task.Delay(500, budget.Token);
            }
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !ct.IsCancellationRequested) { }
        return last;
    }

    private (JsonElement, bool) QueueConfirmation(JsonElement arguments)
    {
        CheckKeys(arguments, "proposal_id", "preview_version", "queue_if_busy");
        var entry = Find(arguments);
        if (ReadInt(arguments, "preview_version", 0, 0, int.MaxValue) != PreviewVersion)
            throw new ArgumentException("Use the preview_version displayed with this proposal.");
        if (entry.IsQueued || entry.Result is not null) return Show(entry);
        if (_queuedConfirmations.Count >= MaxQueuedConfirmations)
            return Reply(new { ok = false, status = "Busy", message = "The FM27 confirmation queue is full." });
        entry.IsQueued = true;
        entry.QueuePosition = _queuedConfirmations.Count + 1;
        _queuedConfirmations.Enqueue((entry, arguments.Clone()));
        return Show(entry);
    }

    private async Task DrainProposalQueueAsync(ProposalRecord executing)
    {
        try
        {
            var result = await executing.Execution!;
            await _gate.WaitAsync(gameStopping);
            try
            {
                executing.Result ??= result;
                TrackRegistrationSubmission(executing, result);
                executing.QueueCompletion.TrySetResult();
                PersistReceipt(executing);
                if (ReferenceEquals(_activeProposal, executing))
                    _activeProposal = null;
                var allowNext = result.OverallStatus == VerificationStatus.Applied;
                while (_queuedConfirmations.TryDequeue(out var queued))
                {
                    queued.Entry.IsQueued = false;
                    if (queued.Entry.Result is null &&
                        _registrationReviews.TryGetValue(queued.Entry.Proposal.SaveBranchKey, out var review))
                    {
                        queued.Entry.RegistrationBlock = review.ProposalId;
                        queued.Entry.Result = new ActionExecutionResult
                        {
                            ProposalId = queued.Entry.Proposal.ProposalId, OverallStatus = VerificationStatus.Rejected,
                            Summary = RegistrationInstructions
                        };
                        allowNext = false;
                    }
                    if (!allowNext || queued.Entry.Result is not null)
                    {
                        queued.Entry.Result ??= Stale(queued.Entry, "The preceding proposal did not finish as Applied. Review the current game state.");
                        PersistReceipt(queued.Entry);
                        queued.Entry.QueueCompletion.TrySetResult();
                        continue;
                    }

                    try { await ConfirmAsync(queued.Arguments, gameStopping); }
                    catch (Exception ex) when (!gameStopping.IsCancellationRequested &&
                                               ex is ArgumentException or IOException or TimeoutException or InvalidOperationException or OperationCanceledException)
                    {
                        queued.Entry.Result = Stale(queued.Entry, ex.Message);
                    }
                    if (_activeProposal is not null) break;
                    PersistReceipt(queued.Entry);
                    queued.Entry.QueueCompletion.TrySetResult();
                    allowNext = queued.Entry.Result?.OverallStatus == VerificationStatus.Applied;
                }

                var position = 0;
                foreach (var queued in _queuedConfirmations) queued.Entry.QueuePosition = ++position;
            }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException) when (gameStopping.IsCancellationRequested) { }
    }

    // The dispatcher supplies a durable scope once per turn. A fully qualified receipt
    // stays literal, including when looked up after the context or connection changes.
    private static bool IsQualifiedId(string id) =>
        id.Length > 33 && id[32] == '.' && id[..32].All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    private JsonElement ScopeRequest(JsonElement arguments)
    {
        if (_caller.Value?.RequestScope is not { } scope ||
            !arguments.TryGetProperty("request_id", out var value) || value.ValueKind != JsonValueKind.String)
            return arguments;
        var id = value.GetString()!;
        ValidateRequestId(id);
        if (IsQualifiedId(id)) return arguments;
        var scoped = JsonNode.Parse(arguments.GetRawText())!.AsObject();
        scoped["request_id"] = scope + "." + id;
        return JsonSerializer.SerializeToElement(scoped, Json);
    }

    private sealed record RequestIdentity(string Id, string Fingerprint);
    private sealed record RequestIntent(string Fingerprint, string? ProposalId, string? SaveBranchKey = null);

    private static RequestIdentity? ReadRequestIdentity(string name, JsonElement arguments)
    {
        if (!arguments.TryGetProperty("request_id", out var value) || name is "get_proposal_status" or "check_proposal") return null;
        if (!SupportsRequestId(name) || value.ValueKind != JsonValueKind.String || value.GetString() is not { } id)
            throw new ArgumentException("request_id must be a string on a supported game write.");
        ValidateRequestId(id);
        using var canonical = new MemoryStream();
        using (var writer = new Utf8JsonWriter(canonical))
            WriteCanonical(writer, StripRequestId(arguments));
        return new RequestIdentity(id, Hash(name + ":" + Convert.ToHexString(canonical.ToArray())));
    }

    private static JsonElement StripRequestId(JsonElement arguments) =>
        !arguments.TryGetProperty("request_id", out _) ? arguments : JsonSerializer.SerializeToElement(
            arguments.EnumerateObject().Where(p => p.Name != "request_id").ToDictionary(p => p.Name, p => p.Value), Json);

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static void ValidateRequestId(string id)
    {
        if (id.Length is < 1 or > 96 || id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
            throw new ArgumentException("request_id must contain 1–96 ASCII letters, digits, dots, dashes or underscores.");
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private string IntentPath(string id) => Path.Combine(_requestJournal, Hash(id) + ".json");

    private bool TryFindIntent(string id, out RequestIntent intent)
    {
        ValidateRequestId(id);
        var path = IntentPath(id);
        if (File.Exists(path))
        {
            intent = JsonSerializer.Deserialize<RequestIntent>(File.ReadAllBytes(path), Json)
                ?? throw new InvalidDataException("Invalid FM27 request journal entry.");
            return true;
        }
        intent = null!;
        return false;
    }

    private void ReserveRequest(RequestIdentity identity, string? proposalId, string? branch)
    {
        Directory.CreateDirectory(_requestJournal);
        var destination = IntentPath(identity.Id);
        var stage = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new RequestIntent(identity.Fingerprint, proposalId, branch), Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(stage, destination);
        }
        finally { File.Delete(stage); }
    }

    private sealed record JournalReceipt(JsonElement Data, bool Error);
    private string ReceiptPath(string id) => Path.Combine(_requestJournal, Hash(id) + ".receipt.json");

    /// <summary>
    /// Writes the last known outcome of a request next to its journal intent, so get_proposal_status answers with a
    /// definite state after an MCP restart instead of UnknownOutcome. Best effort: the in-memory receipt still
    /// answers this process when the journal cannot be written.
    /// </summary>
    private void SaveReceipt(string id, (JsonElement Data, bool Error) receipt)
    {
        try
        {
            Directory.CreateDirectory(_requestJournal);
            var destination = ReceiptPath(id);
            var stage = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, new JournalReceipt(receipt.Data, receipt.Error), Json);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(stage, destination, overwrite: true);
            }
            finally { File.Delete(stage); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A journal failure must not fail the tool call; this process still holds the receipt in memory.
        }
    }

    private bool TryLoadReceipt(string id, out (JsonElement Data, bool Error) receipt)
    {
        receipt = default;
        try
        {
            var path = ReceiptPath(id);
            if (!File.Exists(path)) return false;
            if (JsonSerializer.Deserialize<JournalReceipt>(File.ReadAllBytes(path), Json) is not { } stored) return false;
            var data = JsonNode.Parse(stored.Data.GetRawText())!.AsObject();
            data["journalReplay"] = true;
            data["receiptSource"] = "journal";
            // This process has no live entry for the originating proposal.
            data["canRecheck"] = false;
            data.Remove("nextAction");
            data.Remove("recovery");
            receipt = (JsonSerializer.SerializeToElement(data, Json), stored.Error);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            receipt = default;
            return false;
        }
    }

    private (JsonElement, bool) ResolveReceipt(string id)
    {
        if (!_directReceipts.TryGetValue(id, out var direct))
            return TryLoadReceipt(id, out var stored) ? stored : UnknownOutcome(id);
        var data = JsonNode.Parse(direct.Data.GetRawText())!.AsObject();
        data["receiptSource"] = "cached";
        data.Remove("nextAction");
        return (JsonSerializer.SerializeToElement(data, Json), direct.Error);
    }

    private void PersistReceipt(ProposalRecord entry)
    {
        if (entry.RequestId is { } id) SaveReceipt(id, Show(entry));
    }

    /// <summary>Re-reserves the journal entry so a crash during the write still maps request_id to this proposal.</summary>
    private void EnsureRequestReserved(ProposalRecord entry)
    {
        if (entry.RequestId is not { } id || entry.RequestFingerprint is not { } fingerprint) return;
        if (TryFindIntent(id, out var intent) && intent.Fingerprint == fingerprint &&
            intent.ProposalId == entry.Proposal.ProposalId)
            return;
        ReserveRequest(new RequestIdentity(id, fingerprint), entry.Proposal.ProposalId, entry.Proposal.SaveBranchKey);
    }

    // A game-state refusal is a normal reply. Record it like any other direct result
    // so a retry with the same request ID cannot perform a previously blocked action.
    private (JsonElement, bool) DirectReceipt(string name, JsonElement data, RequestIdentity? identity)
    {
        if (identity is null) return (data, false);
        var result = (WithRequestId(data, identity.Id, name), false);
        _directReceipts[identity.Id] = result;
        SaveReceipt(identity.Id, result);
        return result;
    }

    private JsonElement WithRequestId(JsonElement data, string requestId, string tool)
    {
        if (data.ValueKind != JsonValueKind.Object) return data;
        var response = JsonNode.Parse(data.GetRawText())!.AsObject();
        response["requestId"] = requestId;
        response["requestTool"] = tool;
        response["receiptSource"] = "execution";
        response["canRecheck"] = false;
        if (TryFindIntent(requestId, out var intent)) response["requestSaveBranchKey"] = intent.SaveBranchKey;
        return JsonSerializer.SerializeToElement(response, Json);
    }

    private (JsonElement, bool)? FindRequest(RequestIdentity identity)
    {
        if (!TryFindIntent(identity.Id, out var intent)) return null;
        if (intent.Fingerprint != identity.Fingerprint)
            return Reply(new { ok = false, status = "Rejected", reason = "RequestIdConflict", submitted = false,
                requestId = identity.Id, message = "This request_id belongs to different arguments. Check the original receipt and game state. Only a distinct new action may use a new ID." });
        if (intent.ProposalId is { } proposalId && _proposals.TryGetValue(proposalId, out var proposal)) return Show(proposal);
        return ResolveReceipt(identity.Id);
    }

    private (JsonElement, bool) CachedReceipt(JsonElement arguments) =>
        TryResolveRequestReceipt(arguments, out var receipt) ? receipt : Show(Find(arguments));

    private bool TryResolveRequestReceipt(JsonElement arguments, out (JsonElement, bool) receipt, bool isWait = false)
    {
        if (!isWait) CheckKeys(arguments, "proposal_id", "request_id", "timeout_seconds");
        var id = ReadString(arguments, "request_id");
        if (id is not null)
        {
            if (arguments.TryGetProperty("proposal_id", out _))
                throw new ArgumentException("Provide exactly one proposal_id or request_id.");
            if (!TryFindIntent(id, out var intent))
            {
                receipt = Reply(new { ok = false, status = "NotFound", requestId = id, message = "This request ID has not been reserved." });
                return true;
            }
            if (intent.ProposalId is null || !_proposals.ContainsKey(intent.ProposalId))
            {
                receipt = ResolveReceipt(id);
                return true;
            }
        }
        receipt = default;
        return false;
    }

    private static (JsonElement, bool) UnknownOutcome(string requestId) => Reply(new
    {
        ok = false, status = "UnknownOutcome", requestId,
        message = "This request was already reserved. Its original outcome is unavailable. Read the game state before generating any new action."
    });
}
