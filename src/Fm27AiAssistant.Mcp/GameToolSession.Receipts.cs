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
            foreach (var key in new[] { "message", "submitted", "flowStateNeedsRefresh", "changedSlot", "teamSubmitted", "nextAction", "targetReached", "daysElapsed", "stopReason" })
                if (nested.TryGetProperty(key, out var value)) response[key] = JsonNode.Parse(value.GetRawText());
            outcome.Data = JsonSerializer.SerializeToElement(response, Json);
        }
        outcome = (WithRecovery(name, status, AnnotateDirectFlow(outcome.Data)), outcome.Error);
        var error = outcome.Error && status is not ("Busy" or "Rejected" or "Stale" or "Unverified" or "PartialStopped" or "UnknownOutcome" or "NotReady");
        if (name != "get_diagnostics_bundle")
            RecordAudit(name, arguments, outcome.Data, error, elapsedMs, queueWaitMs);
        return (outcome.Data, error, png);
    }

    // Attach guidance only at the wire boundary so existing journal entries, replays
    // and live receipts share the same contract. Never turn input IDs into evidence.
    private static JsonElement WithRecovery(string name, string? status, JsonElement data)
    {
        if (status is not ("Processing" or "Queued" or "Busy" or "PendingInGame" or "Unverified" or
            "UnknownOutcome" or "PartialStopped" or "TransportError" or "Stale" or "NotFound" or "Rejected") ||
            data.TryGetProperty("recovery", out _)) return data;

        var lookup = name is "check_proposal" or "get_proposal_status" or "wait_for_proposal";
        var proposal = ReadString(data, "proposalId");
        var request = ReadString(data, "requestId");
        var replay = ReadBool(data, "journalReplay", false);
        var reason = ReadString(data, "reason");
        static object Read(string code, string tool, object args) =>
            new { code, tool, arguments = args, resubmit = false };

        object? recovery = status switch
        {
            // Busy.proposalId identifies the *blocking* proposal, never the caller's receipt.
            "Busy" => Read(lookup ? "lookup_busy" : "wait_for_idle", "get_status", new { }),
            "Rejected" when reason == "RequestIdConflict" && !string.IsNullOrWhiteSpace(request) =>
                Read("inspect_original", "check_proposal", new { request_id = request, timeout_seconds = 0 }),
            "Rejected" when reason == "IssuePause" => new { code = "stop", resubmit = false },
            "Processing" or "Queued" when !replay && !string.IsNullOrWhiteSpace(proposal) =>
                Read("wait_for_receipt", "check_proposal", new { proposal_id = proposal, timeout_seconds = 25 }),
            "PendingInGame" or "Unverified" when !lookup && !replay && !string.IsNullOrWhiteSpace(proposal) =>
                Read("check_receipt", "check_proposal", new { proposal_id = proposal, timeout_seconds = 0 }),
            "PendingInGame" or "Unverified" or "UnknownOutcome" or "PartialStopped" or "Stale" =>
                Read("verify_in_game", "get_game_flow_state", new { }),
            "NotFound" when lookup => Read("verify_scope", "get_status", new { }),
            "TransportError" => new { code = "verify_connection", resubmit = false },
            _ => null
        };
        if (recovery is null) return data;
        var response = JsonNode.Parse(data.GetRawText())!.AsObject();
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
                        last = await ReadbackAsync(arguments, budget.Token);
                        if (ReadString(last.Item1, "status") is not ("PendingInGame" or "Unverified")) return last;
                    }
                    else if (completion is null && entry.Result?.OverallStatus is not
                        (VerificationStatus.PendingInGame or VerificationStatus.Unverified) && entry.Result != null)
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
            // A live match that full_auto paused for this proposal only resumes after the write finished.
            await ResumeAutoPausedMatchAsync(executing);
            await _gate.WaitAsync(gameStopping);
            try
            {
                executing.Result ??= result;
                executing.QueueCompletion.TrySetResult();
                PersistReceipt(executing);
                if (ReferenceEquals(_activeProposal, executing))
                    _activeProposal = null;
                var allowNext = result.OverallStatus == VerificationStatus.Applied;
                while (_queuedConfirmations.TryDequeue(out var queued))
                {
                    queued.Entry.IsQueued = false;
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
    private JsonElement ScopeRequest(JsonElement arguments)
    {
        if (_caller.Value?.RequestScope is not { } scope ||
            !arguments.TryGetProperty("request_id", out var value) || value.ValueKind != JsonValueKind.String)
            return arguments;
        var id = value.GetString()!;
        ValidateRequestId(id);
        if (id.Length > 33 && id[32] == '.' && id[..32].All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f'))
            return arguments;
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
            receipt = (JsonSerializer.SerializeToElement(data, Json), stored.Error);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            receipt = default;
            return false;
        }
    }

    private (JsonElement, bool) ResolveReceipt(string id) =>
        _directReceipts.TryGetValue(id, out var direct) ? direct
        : TryLoadReceipt(id, out var stored) ? stored
        : UnknownOutcome(id);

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

    private JsonElement WithRequestId(JsonElement data, string requestId)
    {
        if (data.ValueKind != JsonValueKind.Object) return data;
        var response = JsonNode.Parse(data.GetRawText())!.AsObject();
        response["requestId"] = requestId;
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
