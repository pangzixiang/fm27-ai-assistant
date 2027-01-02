using System.Diagnostics;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Mcp;

/// <summary>Owns previews and receipts for the current game process, across MCP client reconnects.</summary>
internal sealed partial class GameToolSession(IGameGateway game, CancellationToken gameStopping, string dataDirectory)
{
    private const int PreviewVersion = 1;
    private const int MaxAuditEntries = 60;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1);
    // Only live executions under _gate can change a review. get_status reads it outside the gate.
    private sealed record ConversationReview(string? RequestId);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ConversationReview> _conversationReviews = new(StringComparer.Ordinal);
    private readonly ActionExecutionEngine _engine = new(game);
    private readonly Dictionary<string, ProposalRecord> _proposals = new(StringComparer.Ordinal);
    private ProposalRecord? _activeProposal;
    private readonly Queue<McpToolAuditEntry> _auditTrail = new(MaxAuditEntries + 1);
    private readonly StoryChronicleStore _chronicle = new(Path.Combine(dataDirectory, "chronicle"));
    private readonly IssueReportStore _issues = new(dataDirectory);
    // Transport lifetime scopes consent. The write gate, audit and journal still belong to this game process.
    private sealed class ClientPolicy
    {
        public volatile AutonomyPolicyState State = new();
        public bool CheckpointConfigured;
        public volatile string? RequestScope;
        public long Revision;
        public long LastUse;
        public readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> Tables = new();
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ClientPolicy> _clients = new();
    private readonly AsyncLocal<ClientPolicy> _caller = new();
    private AutonomyPolicyState _autonomy
    {
        get => _caller.Value!.State;
        set => _caller.Value!.State = value;
    }
    private volatile string? _busyTool;
    private (string Branch, string MatchId)? _pausedBySession;
    private volatile string? _auditBranch;
    private static readonly Dictionary<string, string> SessionSchemas = FmMcpTool.Definitions
        .Skip(GameToolCatalog.McpDefinitions.Count).ToDictionary(d => d.Name, d => d.ParametersJsonSchema);

    public async Task<(JsonElement Data, bool Error, byte[]? Png)> InvokeAsync(string? client, string name, JsonElement arguments, CancellationToken requestToken,
        Func<string, CancellationToken, Task>? reportProgress = null)
    {
        var now = Environment.TickCount64;
        if (_clients.Count > 64)
            foreach (var pair in _clients)
                if (now - Interlocked.Read(ref pair.Value.LastUse) > 3_600_000) _clients.TryRemove(pair);
        var policy = string.IsNullOrEmpty(client) ? new ClientPolicy() : _clients.GetOrAdd(client, _ => new ClientPolicy());
        Interlocked.Exchange(ref policy.LastUse, now);
        _caller.Value = policy;
        using var requestStop = CancellationTokenSource.CreateLinkedTokenSource(requestToken, gameStopping);
        var cancellationToken = requestStop.Token;
        var sw = Stopwatch.StartNew();
        (JsonElement Data, bool Error) outcome;
        byte[]? png = null;
        var gateHeld = false;
        long queueWaitMs = 0;
        try
        {
            if (SessionSchemas.TryGetValue(name, out var schema))
            {
                if (name is "story_moment" or "report_issue")
                    arguments = JsonSerializer.SerializeToElement(arguments.EnumerateObject()
                        .Where(p => p.Name is not ("include_screenshot" or "capture_screenshot" or "screenshot" or "take_screenshot"))
                        .ToDictionary(p => p.Name, p => p.Value));
                GameToolCatalog.ValidateArguments(schema, arguments);
            }
            if (name is "check_proposal" or "wait_for_proposal" or "get_proposal_status")
                arguments = ScopeRequest(arguments);
            if (name == "wait_for_match_event" && ReadInt(arguments, "timeout_seconds", 25, 0, 45) == 0)
                return FinishCall(name, arguments, await GetMatchEventsAsync(arguments, cancellationToken), null, sw.ElapsedMilliseconds, 0);
            if (name == "get_live_match_state")
                return FinishCall(name, arguments, await ReadOrStageAsync(name, arguments, cancellationToken, null), null, sw.ElapsedMilliseconds, 0);
            if (IsObservationTool(name))
                return await ObserveToolAsync(name, arguments, sw, cancellationToken, reportProgress);
            var checkWaits = name == "check_proposal" && arguments.ValueKind == JsonValueKind.Object &&
                arguments.TryGetProperty("timeout_seconds", out var waitSeconds) && waitSeconds.ValueKind == JsonValueKind.Number &&
                waitSeconds.TryGetInt32(out var boundedWait) && boundedWait > 0;
            if (name == "wait_for_proposal" || checkWaits)
            {
                outcome = await WaitForProposalAsync(arguments, cancellationToken, reportProgress);
                return FinishCall(name, arguments, outcome, null, sw.ElapsedMilliseconds, 0);
            }
            await _gate.WaitAsync(cancellationToken);
            gateHeld = true;
            queueWaitMs = sw.ElapsedMilliseconds;
            _busyTool = name;
            var reading = name switch
            {
                "manage_save_game" => ReadString(arguments, "operation") == "list",
                "manage_shortlist_and_scouting" => ReadString(arguments, "operation") is "list_shortlist" or "get_scout_report",
                // Only an omitted path means inspection. A supplied value always goes through write validation.
                "move_player_squad" => ReadString(arguments, "operation") is ("available_youth" or "available_reserves")
                    && !arguments.TryGetProperty("availability_path", out _),
                _ => false
            };
            if (!reading && SupportsRequestId(name)) arguments = ScopeRequest(arguments);
            var identity = reading ? null : ReadRequestIdentity(name, arguments);
            if (identity is not null && FindRequest(identity) is { } previous)
                return FinishCall(name, arguments, previous, null, sw.ElapsedMilliseconds, queueWaitMs);

            // A qualified ID from another dispatch can recover its original receipt, never start a write.
            if (identity is not null && IsQualifiedId(identity.Id) &&
                !identity.Id[..32].Equals(_caller.Value?.RequestScope, StringComparison.Ordinal))
                return FinishCall(name, arguments, Reply(new
                {
                    ok = false, status = "Rejected", reason = "RequestScopeMismatch", requestId = identity.Id,
                    submitted = false, message = "No receipt exists for this ID in the other scope. Verify the connection, scope and game state. Do not replay the write."
                }), null, sw.ElapsedMilliseconds, queueWaitMs);

            if (GameToolSession.SupportsRequestId(name))
                GameToolCatalog.ValidateCall(name, StripRequestId(arguments));
            if (_autonomy.Policy == "assisted" &&
                (McpToolConsolidation.IsConsolidatedDirectAction(name) && !reading ||
                 name == "wait_for_match_event" && (ReadBool(arguments, "resume_first", false) || ReadBool(arguments, "auto_pause_on_event", false))))
                throw new ArgumentException("Assisted mode requires an explicit switch to supervised or full_auto in this MCP session for direct actions.");

            // A fault must outlive reconnections and autonomy policy changes. Leave receipt
            // checks, observation, reporting, an explicit pause and an ordinary save available.
            var gameplay = !reading && (SupportsRequestId(name) || name == "confirm_proposal" ||
                name == "wait_for_match_event" && (ReadBool(arguments, "resume_first", false) ||
                    ReadBool(arguments, "auto_pause_on_event", _autonomy.Policy != "assisted")));
            var writeBranch = gameplay && !(name == "manage_save_game" && ReadString(arguments, "operation") == "save") &&
                !(name == "control_match_flow" && ReadString(arguments, "action") == "pause")
                    ? (await game.CaptureLightHeaderAsync(cancellationToken)).Save.SaveBranchKey : null;
            if (writeBranch is not null && _issues.BlockingIssue(writeBranch) is { } blocking)
                return FinishCall(name, arguments, Reply(new
                {
                    ok = false, status = "Rejected", reason = "IssuePause", issueId = blocking, submitted = false,
                    message = "Gameplay paused for an open fault. Notify the player, record dispatch=pause and stop. Do not retry."
                }), null, sw.ElapsedMilliseconds, queueWaitMs);

            if (writeBranch is not null && _conversationReviews.TryGetValue(writeBranch, out var conversation))
            {
                var (rejection, _) = Reply(new
                {
                    ok = false, status = "Rejected", reason = "ConversationReview", submitted = false,
                    blockingRequestId = conversation.RequestId,
                    message = "A conversation answer was submitted but not verified. Do not answer again, end the talk or advance. " +
                        "Read get_active_conversation and get_screen_snapshot(section=text), then report_issue for the original answer and stop."
                });
                if (identity is not null) ReserveRequest(identity, proposalId: null, writeBranch);
                return FinishCall(name, arguments, DirectReceipt(name, rejection, identity), null, sw.ElapsedMilliseconds, queueWaitMs);
            }

            RegistrationReview? registrationAnswer = null;
            if (writeBranch is not null && _registrationReviews.TryGetValue(writeBranch, out var review))
            {
                if (!await IsRegistrationAnswerAsync(review, name, arguments, cancellationToken))
                    return FinishCall(name, arguments, RejectForRegistration(review, name, identity), null,
                        sw.ElapsedMilliseconds, queueWaitMs);
                registrationAnswer = review;
            }

            if (_activeProposal is { } active)
            {
                if (name is "confirm_proposal" or "cancel_proposal" && ReferenceEquals(Find(arguments), active))
                    return FinishCall(name, arguments, Show(active), null, sw.ElapsedMilliseconds, queueWaitMs);

                if (name == "confirm_proposal" && ReadBool(arguments, "queue_if_busy", false))
                    return FinishCall(name, arguments, QueueConfirmation(arguments), null, sw.ElapsedMilliseconds, queueWaitMs);

                if (name is "get_proposal_status" or "check_proposal")
                    return FinishCall(name, arguments, CachedReceipt(arguments), null, sw.ElapsedMilliseconds, queueWaitMs);
                if (name is not ("cancel_proposal" or "report_issue") && (name != "get_diagnostics_bundle" || ReadBool(arguments, "include_ui_probe", false)))
                    return FinishCall(name, arguments, Reply(new { ok = false, status = "Busy",
                        active.Proposal.ProposalId, blockingProposalId = active.Proposal.ProposalId, retryAfterMs = 1000, nextAvailableActions = new[] { "get_status" },
                        message = "The proposal ID belongs to the blocking action. Check status, then verify your own original request." }), null, sw.ElapsedMilliseconds, queueWaitMs);
            }
            if (name is "record_story_moment" or "report_issue" or "story_moment")
            {
                var op = ReadString(arguments, "operation");
                if (name == "story_moment" && op is not ("record" or "query"))
                    throw new ArgumentException("story_moment requires operation=\"record\" or \"query\".");
                if (name == "record_story_moment" || name == "story_moment" && op == "record")
                    (outcome, png) = await RecordStoryMomentAsync(arguments, cancellationToken);
                else if (name == "report_issue")
                    (outcome, png) = await ReportIssueAsync(arguments, cancellationToken);
                else
                    outcome = await QueryStoryMomentsAsync(arguments, cancellationToken);
            }
            else
            {
                outcome = name switch
                {
                    "confirm_proposal" => await ConfirmAsync(arguments, cancellationToken),
                    "get_proposal_status" or "check_proposal" => await ReadbackAsync(arguments, cancellationToken),
                    "cancel_proposal" => Cancel(arguments),
                    "set_autonomy_policy" => SetAutonomyPolicy(arguments),
                    "query_story_moments" => await QueryStoryMomentsAsync(arguments, cancellationToken),
                    "scroll_screen_table" => await ScrollScreenTableAsync(arguments, cancellationToken),
                    "get_diagnostics_bundle" => await GetDiagnosticsBundleAsync(arguments, cancellationToken),
                    "wait_for_match_event" => await WaitForMatchEventAsync(arguments, cancellationToken),
                    "get_match_events" => await GetMatchEventsAsync(arguments, cancellationToken),
                    _ => await ReadOrStageAsync(name, StripRequestId(arguments), cancellationToken, identity, registrationAnswer)
                };
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
                                   ex is ArgumentException or InvalidOperationException or IOException or InvalidDataException or TimeoutException or JsonException or OperationCanceledException)
        {
            var isTransportError = Fm27AiAssistant.Core.Domain.McpErrorClassification.IsTransportOrHostFailure(ex);
            var message = isTransportError
                ? "The FM27 interface did not respond. Check that the game is running."
                : ex.Message;
            outcome = Reply(new { ok = false, status = isTransportError ? "TransportError" : "Rejected", error = message }, error: isTransportError);
        }
        finally
        {
            if (gateHeld) { _busyTool = null; _gate.Release(); }
        }

        return FinishCall(name, arguments, outcome, png, sw.ElapsedMilliseconds, queueWaitMs);
    }

    private async Task<(JsonElement, bool)> StatusAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        CheckKeys(arguments);
        var status = await game.CaptureLightHeaderAsync(cancellationToken);
        _auditBranch = status.Save.SaveBranchKey;
        var client = _caller.Value!;
        var blocking = _issues.BlockingIssue(status.Save.SaveBranchKey);
        return Reply(new { ok = true, policyScope = "mcp_session", policyRevision = Interlocked.Read(ref client.Revision),
            requestScope = client.RequestScope, blockingIssueId = blocking,
            gameplayPaused = blocking is not null || _conversationReviews.ContainsKey(status.Save.SaveBranchKey),
            busyTool = _activeProposal?.Name ?? _busyTool, activeProposalId = _activeProposal?.Proposal.ProposalId,
            directActionsEnabled = _autonomy.Policy != "assisted", stateEpoch = _stateEpoch, status.Save.IsLoaded, status.Save.GameVersion, status.Save.SaveBranchKey,
            status.Save.ClubName, status.CurrentDate, status.ContinueFlowState, status.ActiveScreen, status.CanApplyWrites,
            canConfirmProposals = true, autonomyPolicy = _autonomy.Policy,
            autoCheckpointBeforeMatch = _autonomy.AutoCheckpointBeforeMatch,
            lastCheckpointSave = _autonomy.LastCheckpointSave });
    }

    private (JsonElement, bool) SetAutonomyPolicy(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Tool arguments must be an object.");
        if (!arguments.TryGetProperty("policy", out var policyProp) || policyProp.ValueKind != JsonValueKind.String)
            throw new ArgumentException("Missing policy.");
        var policy = policyProp.GetString()!.Trim().ToLowerInvariant();
        if (policy is not ("assisted" or "supervised" or "full_auto"))
            throw new ArgumentException("Unsupported policy. Expected assisted, supervised, or full_auto.");

        var scope = ReadString(arguments, "request_scope");
        if (scope is not null && (scope.Length != 32 || scope.Any(c => !char.IsAsciiDigit(c) && c is not (>= 'a' and <= 'f'))))
            throw new ArgumentException("request_scope must be 32 lowercase hex characters identifying this dispatch.");
        var autoCheckpoint = _autonomy.AutoCheckpointBeforeMatch;
        if (arguments.TryGetProperty("auto_checkpoint_before_match", out var cpProp) &&
            cpProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            _caller.Value!.CheckpointConfigured = true;
            autoCheckpoint = cpProp.GetBoolean();
        }
        else if (policy == "full_auto" && !_caller.Value!.CheckpointConfigured)
            autoCheckpoint = true;

        var prefix = _autonomy.CheckpointPrefix;
        if (arguments.TryGetProperty("checkpoint_prefix", out var prefProp) && prefProp.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(prefProp.GetString()))
            prefix = prefProp.GetString()!.Trim();

        _autonomy = _autonomy with
        {
            Policy = policy,
            AutoCheckpointBeforeMatch = autoCheckpoint,
            CheckpointPrefix = prefix
        };
        _caller.Value!.RequestScope = scope;
        var revision = Interlocked.Increment(ref _caller.Value!.Revision);
        return Reply(new { ok = true, policyScope = "mcp_session", policyRevision = revision, policy = _autonomy.Policy, requestScope = scope,
            autoCheckpointBeforeMatch = _autonomy.AutoCheckpointBeforeMatch,
            checkpointPrefix = _autonomy.CheckpointPrefix,
            lastCheckpointSave = _autonomy.LastCheckpointSave });
    }

    private async Task<(JsonElement, bool)> ReadOrStageAsync(string name, JsonElement arguments, CancellationToken cancellationToken,
        RequestIdentity? identity, RegistrationReview? registrationAnswer = null)
    {
        var started = Stopwatch.GetTimestamp();
        string? conversationBranch = null;
        if (name == "respond_conversation" || identity is not null && !GameToolCatalog.IsProposal(name))
        {
            var header = await game.CaptureLightHeaderAsync(cancellationToken);
            _auditBranch = header.Save.SaveBranchKey;
            if (name == "respond_conversation") conversationBranch = header.Save.SaveBranchKey;
            if (identity is not null) ReserveRequest(identity, proposalId: null, header.Save.SaveBranchKey);
        }
        if (name == "control_match_flow" && _autonomy.AutoCheckpointBeforeMatch &&
            arguments.TryGetProperty("action", out var actProp) && actProp.ValueKind == JsonValueKind.String &&
            actProp.GetString() is "submit_team" or "kick_off")
        {
            await TryAutoCheckpointAsync(cancellationToken);
        }

        RegistrationReview? registrationRead = null;
        if (name == "get_registration_and_numbers" && ReadString(arguments, "section") == "registration" &&
            ReadBool(arguments, "allow_navigation", false) && _registrationReviews.Count > 0)
        {
            var header = await game.CaptureLightHeaderAsync(cancellationToken);
            if (_registrationReviews.TryGetValue(header.Save.SaveBranchKey, out var review) &&
                review.Closed && review.Date == header.CurrentDate)
                registrationRead = review;
        }

        var autoPausedForLiveProposal = false;
        if (_autonomy.Policy == "full_auto" && TargetsLiveMatchProposal(name, arguments))
        {
            autoPausedForLiveProposal = await TryAutoPauseLiveMatchAsync(cancellationToken);
        }

        ProposalRecord? entry = null;

        try
        {
            if (name == "control_match_flow" && _autonomy.Policy == "full_auto" &&
                !arguments.TryGetProperty("pause_on_start", out _))
            {
                var options = arguments.EnumerateObject().ToDictionary(property => property.Name, property => (object)property.Value);
                options["pause_on_start"] = true;
                arguments = JsonSerializer.SerializeToElement(options, Json);
            }
            // Even if the caller disconnects mid-click, never grant a second attempt.
            if (registrationAnswer is not null) registrationAnswer.Attempted = true;
            var invocation = await GameToolCatalog.ExecuteAsync(game, name, arguments, cancellationToken);
            if (invocation.Proposal is not { } proposal)
            {
                var data = invocation.Data!.Value;
                // The direct reply is still nested here. FinishCall flattens even cached replies.
                if (conversationBranch is not null && data.TryGetProperty("result", out var answer) &&
                    answer.ValueKind == JsonValueKind.Object && ReadString(answer, "status") == "Unverified" &&
                    ReadBool(answer, "submitted", false))
                    _conversationReviews.TryAdd(conversationBranch, new ConversationReview(identity?.Id));
                if (registrationAnswer is not null)
                    registrationAnswer.Closed = RegistrationDialogClosed(registrationAnswer, data);
                if (registrationRead is not null)
                    await CheckRegistrationReadAsync(registrationRead, data, cancellationToken);
                return DirectReceipt(name, data, identity);
            }

            entry = new ProposalRecord(proposal, name, arguments.Clone(), PreviewKey(invocation))
            {
                PreviewNavigation = invocation.PreviewNavigation,
                PreviewDate = invocation.PreviewSnapshot!.CurrentDate,
                PreviewMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                RequestId = identity?.Id,
                RequestFingerprint = identity?.Fingerprint
            };
            if (identity is not null) ReserveRequest(identity, proposal.ProposalId, proposal.SaveBranchKey);
            _proposals.Add(proposal.ProposalId, entry);

            if (_autonomy.Policy == "full_auto")
            {
                // A staged batch can still target the running match even when the tool arguments did not name it.
                if (!autoPausedForLiveProposal && ProposalTargetsLiveMatch(entry))
                    autoPausedForLiveProposal = await TryAutoPauseLiveMatchAsync(cancellationToken);
                // The background execution owns this pause, even if the client times out.
                entry.AutoPausedLiveMatch = autoPausedForLiveProposal;
                return await StartProposalAsync(entry, cancellationToken);
            }

            return Show(entry);
        }
        finally
        {
            // A preview that failed before execution made no changes. Still check for a new panel or fault.
            if (autoPausedForLiveProposal && entry?.Execution is null)
                await TryAutoResumeLiveMatchAsync();
        }
    }

    private async Task<bool> TryAutoPauseLiveMatchAsync(CancellationToken cancellationToken)
    {
        try
        {
            var flow = await game.QueryMatchDayFlowAsync(cancellationToken);
            if (!flow.IsDuringMatch || flow.IsPaused) return false;
            var header = await game.CaptureLightHeaderAsync(cancellationToken);
            var step = new ActionStep
            {
                Kind = AssistantActionKind.ControlMatchFlow,
                Title = "Auto-pause live match for full_auto proposal",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["action"] = "pause"
                }
            };
            var res = await game.ExecuteStepAsync(step, header, cancellationToken);
            if (!res.Submitted || res.ObservedStatus != VerificationStatus.Applied) return false;
            _pausedBySession = (header.Save.SaveBranchKey, header.Match.MatchId);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task<bool> TryAutoResumeLiveMatchAsync()
    {
        try
        {
            var paused = _pausedBySession;
            _pausedBySession = null;
            // Native resume may close the tactics panel first. Never implicitly confirm a draft.
            var flow = await game.QueryMatchDayFlowAsync(gameStopping);
            if (paused == null || !flow.IsDuringMatch || !flow.IsPaused || flow.IsPanelOpen ||
                flow.ActiveDialog?.IsOpen == true || !string.IsNullOrWhiteSpace(flow.InjuryStopPlayer) ||
                !flow.AvailableFlowActions.Contains("resume")) return false;
            var header = await game.CaptureLightHeaderAsync(gameStopping);
            if (!header.Match.IsDuringMatch || !header.Match.IsPaused ||
                paused.Value != (header.Save.SaveBranchKey, header.Match.MatchId) ||
                _issues.BlockingIssue(paused.Value.Branch) is not null) return false;
            var step = new ActionStep
            {
                Kind = AssistantActionKind.ControlMatchFlow,
                Title = "Auto-resume live match after full_auto proposal",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["action"] = "resume"
                }
            };
            var resume = await game.ExecuteStepAsync(step, header, gameStopping);
            return resume.ObservedStatus == VerificationStatus.Applied;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Proposal tools that write into a running match and therefore need a paused match in full_auto.</summary>
    private static readonly string[] LiveMatchProposalTools =
    [
        "propose_match_substitution", "propose_match_tweak", "propose_live_tweak", "propose_player_tweak", "propose_tactic_change"
    ];

    /// <summary>
    /// True when the staged call can write into a running match, so full_auto pauses the match before the write.
    /// </summary>
    private static bool TargetsLiveMatchProposal(string name, JsonElement arguments) => name switch
    {
        "propose_match_substitution" or "propose_match_tweak" or "propose_live_tweak" or "propose_player_tweak" => true,
        "propose_tactic_change" => ReadString(arguments, "operation") is "set_mentality" or "switch_slot" or "batch",
        "propose_batch" => BatchTargetsLiveMatchProposal(arguments),
        _ => false
    };

    /// <summary>
    /// True when a batch item targets one of the live-match proposal tools. The declared item list is read first;
    /// the generic scan stays as the fallback for any other argument shape.
    /// </summary>
    private static bool BatchTargetsLiveMatchProposal(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object ||
            !arguments.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return MentionsLiveMatchProposal(arguments);

        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!item.TryGetProperty("tool", out var tool) || tool.ValueKind != JsonValueKind.String) continue;
            var toolName = tool.GetString() ?? string.Empty;
            if (toolName is "propose_match_substitution" or "propose_match_tweak" or "propose_live_tweak" or "propose_player_tweak")
                return true;
            if (toolName == "propose_tactic_change" &&
                item.TryGetProperty("arguments", out var itemArguments) &&
                ReadString(itemArguments, "operation") is "set_mentality" or "switch_slot" or "batch")
                return true;
        }

        return false;
    }

    /// <summary>Scans arguments for items that target one of the live-match proposal tools.</summary>
    private static bool MentionsLiveMatchProposal(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => LiveMatchProposalTools.Contains(value.GetString() ?? string.Empty, StringComparer.Ordinal),
        JsonValueKind.Array => value.EnumerateArray().Any(MentionsLiveMatchProposal),
        JsonValueKind.Object => value.EnumerateObject().Any(property =>
            LiveMatchProposalTools.Contains(property.Name, StringComparer.Ordinal) ||
            MentionsLiveMatchProposal(property.Value)),
        _ => false
    };

    /// <summary>True when a staged proposal holds a step that can only be applied during a live match.</summary>
    private static bool ProposalTargetsLiveMatch(ProposalRecord entry) =>
        entry.Proposal.Steps.Any(step => step.RequiresDuringMatch ||
            step.Kind is AssistantActionKind.MakeMatchSubstitution or AssistantActionKind.ToggleTeamTacticalTweak
                or AssistantActionKind.TogglePlayerTacticalTweak);

    // A pending live change may need the next stoppage, but an open draft, incomplete
    // batch or unknown write must remain paused for a separate decision.
    private static bool MayResumeAfter(ActionProposal proposal, ActionExecutionResult result)
    {
        if (result.OverallStatus is not (VerificationStatus.Applied or VerificationStatus.PendingInGame) ||
            result.StepOutcomes.Count != proposal.Steps.Count) return false;
        foreach (var step in proposal.Steps)
        {
            var outcome = result.StepOutcomes.FirstOrDefault(o => o.StepId == step.StepId);
            if (outcome?.Status == VerificationStatus.Applied) continue;
            if (outcome is not { Status: VerificationStatus.PendingInGame, SubmittedToGame: true }) return false;
            if (step.Kind == AssistantActionKind.MakeMatchSubstitution)
            {
                if (outcome.Evidence is not { ValueKind: JsonValueKind.Object } evidence ||
                    ReadString(evidence, "stage") != "pendingInMatch") return false;
            }
            else if (step.Kind is not (AssistantActionKind.ToggleTeamTacticalTweak or
                AssistantActionKind.TogglePlayerTacticalTweak or AssistantActionKind.SetTacticMentality or
                AssistantActionKind.SwitchTacticSlot)) return false;
        }
        return true;
    }

    private async Task TryAutoCheckpointAsync(CancellationToken cancellationToken)
    {
        try
        {
            var header = await game.CaptureLightHeaderAsync(cancellationToken);
            if (!header.Save.IsLoaded || header.Match.IsDuringMatch) return;
            var dateTag = string.IsNullOrWhiteSpace(header.CurrentDate)
                ? DateTime.UtcNow.ToString("yyyyMMdd-HHmm")
                : header.CurrentDate.Replace("/", "-").Replace(" ", "_");
            var saveName = $"{_autonomy.CheckpointPrefix}-{dateTag}";
            if (string.Equals(_autonomy.LastCheckpointSave, saveName, StringComparison.OrdinalIgnoreCase)) return;
            var step = new ActionStep
            {
                Kind = AssistantActionKind.ManageSaveGame,
                Title = $"Auto checkpoint {saveName}",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["operation"] = "save_as",
                    ["saveName"] = saveName
                }
            };
            var res = await game.ExecuteStepAsync(step, header, cancellationToken);
            if (res.ObservedStatus == VerificationStatus.Applied)
                _autonomy = _autonomy with { LastCheckpointSave = saveName };
        }
        catch
        {
            // Auto-checkpoint is best-effort and must not block match progression if save is temporarily unavailable.
        }
    }

    private async Task<(JsonElement, bool)> ConfirmAsync(JsonElement arguments, CancellationToken requestToken)
    {
        CheckKeys(arguments, "proposal_id", "preview_version", "queue_if_busy");
        var entry = Find(arguments);
        if (entry.IsQueued) return Show(entry);
        if (entry.Execution is not null) return Show(entry);
        if (!arguments.TryGetProperty("preview_version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var parsed) || parsed != PreviewVersion)
            throw new ArgumentException("Use the preview_version displayed with this proposal.");
        if (entry.Result is not null) return Show(entry);

        if (_issues.BlockingIssue(entry.Proposal.SaveBranchKey) is { } ticket)
            throw new InvalidOperationException($"Gameplay paused for open fault {ticket}.");
        var confirmationStarted = Stopwatch.GetTimestamp();
        var header = await game.CaptureLightHeaderAsync(requestToken);
        if (header.Save.SaveBranchKey != entry.Proposal.SaveBranchKey)
        {
            entry.Result = Stale(entry, "The active save changed. Preview a new action in the current save.");
            PersistReceipt(entry);
            return Show(entry);
        }

        try
        {
            var refreshed = await GameToolCatalog.ExecuteAsync(game, entry.Name, entry.Arguments, requestToken);
            if (entry.PreviewKey != PreviewKey(refreshed))
            {
                entry.Result = Stale(entry, "The game state or previewed values changed. Review a new proposal.");
                PersistReceipt(entry);
                return Show(entry);
            }
        }
        catch (InvalidOperationException ex)
        {
            entry.Result = Stale(entry, ex.Message);
            PersistReceipt(entry);
            return Show(entry);
        }

        entry.ConfirmationMs = (long)Stopwatch.GetElapsedTime(confirmationStarted).TotalMilliseconds;
        requestToken.ThrowIfCancellationRequested();
        // The journal entry must exist before the first event reaches FM27, so a timeout at any moment stays
        // recoverable by request_id or proposal_id.
        EnsureRequestReserved(entry);
        return await StartProposalAsync(entry, requestToken);
    }

    // Any proposal can wait behind a busy game thread. Keep the step readbacks and let the client
    // collect the same durable receipt without paying for a second, discarded snapshot.
    private async Task<(JsonElement, bool)> StartProposalAsync(ProposalRecord entry, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _activeProposal = entry;
        entry.Execution = ExecuteAndHandlePauseAsync(entry);
        _ = DrainProposalQueueAsync(entry);
        if (await Task.WhenAny(entry.Execution, Task.Delay(TimeSpan.FromSeconds(1), ct)) == entry.Execution)
        {
            entry.Result = await entry.Execution;
            PersistReceipt(entry);
        }
        return Show(entry, "execution");
    }

    private async Task<ActionExecutionResult> ExecuteAndHandlePauseAsync(ProposalRecord entry)
    {
        var result = await ApplyProposalAsync(entry);
        if (!entry.AutoPausedLiveMatch) return result;
        if (!MayResumeAfter(entry.Proposal, result))
        {
            _pausedBySession = null;
            entry.MatchPauseOutcome = "heldForReview";
        }
        else
        {
            entry.MatchPauseOutcome = await TryAutoResumeLiveMatchAsync() ? "resumed" : "resumeUnconfirmed";
        }
        return result;
    }

    private async Task<ActionExecutionResult> ApplyProposalAsync(ProposalRecord entry)
    {
        var timer = Stopwatch.StartNew();
        entry.ApplyStartedUtc = DateTimeOffset.UtcNow;
        try
        {
            return await _engine.ConfirmAndApplyAsync(entry.Proposal, gameStopping, includeReadbackSnapshot: false,
                observeTiming: (phase, ms) =>
                {
                    switch (phase)
                    {
                        case "validation": entry.ValidationMs += ms; break;
                        case "rpc": entry.GameRpcMs += ms; break;
                        case "submit": entry.SubmitMs += ms; break;
                        case "readback": entry.ReadbackMs += ms; break;
                        case "mainQueue": entry.MainThreadQueueMs += ms; break;
                        case "mainWork": entry.MainThreadWorkMs += ms; break;
                    }
                });
        }
        catch (Exception)
        {
            return new ActionExecutionResult
            {
                ProposalId = entry.Proposal.ProposalId,
                OverallStatus = VerificationStatus.Unverified,
                Summary = "FM27 may have applied the action. No step receipt is available. Verify game state and do not resubmit."
            };
        }
        finally
        {
            entry.ApplyMs = timer.ElapsedMilliseconds;
            entry.ApplyFinishedUtc = DateTimeOffset.UtcNow;
        }
    }

    private async Task<(JsonElement, bool)> ReadbackAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (TryResolveRequestReceipt(arguments, out var receipt)) return receipt;
        var entry = Find(arguments);
        if (CanRecheck(entry.Result))
        {
            var previous = entry.Result!;
            var current = await game.CaptureLightHeaderAsync(cancellationToken);
            if (!current.Save.IsLoaded || current.Save.SaveBranchKey != entry.Proposal.SaveBranchKey)
                return Reply(new { ok = false, status = "Stale", entry.Proposal.ProposalId, entry.Proposal.SaveBranchKey,
                    entry.RequestId, canRecheck = false,
                    message = "The active save differs from this receipt. No recheck or submission occurred." });
            var result = await _engine.RecheckUnverifiedAsync(entry.Proposal, cancellationToken, previous.StepOutcomes,
                previousStatus: previous.OverallStatus);
            entry.Result = result with
            {
                ExecutedAtUtc = previous.ExecutedAtUtc,
                ReadbackSnapshot = null,
                StepOutcomes = result.StepOutcomes.Count == 0 ? previous.StepOutcomes : result.StepOutcomes.Select(step =>
                {
                    var initial = previous.StepOutcomes.FirstOrDefault(outcome => outcome.StepId == step.StepId);
                    return step with { SubmittedToGame = initial?.SubmittedToGame ?? false,
                        ReadbackBefore = step.ReadbackBefore ?? initial?.ReadbackBefore };
                }).ToList()
            };
            PersistReceipt(entry);
            // A gateway without a dedicated readback returned no new observation.
            var observed = result.StepOutcomes.Any(step => !step.ReadbackUnsupported &&
                previous.StepOutcomes.Any(old => old.StepId == step.StepId && NeedsObservation(old) &&
                    !ReferenceEquals(old, step)));
            return Show(entry, observed ? "recheck" : "cached");
        }
        return Show(entry);
    }

    private static bool NeedsObservation(StepExecutionOutcome step) =>
        step.SubmittedToGame && !step.ReadbackUnsupported &&
        step.Status is VerificationStatus.PendingInGame or VerificationStatus.Unverified;

    private static bool CanRecheck(ActionExecutionResult? result) =>
        result?.OverallStatus is VerificationStatus.PendingInGame or VerificationStatus.Unverified or VerificationStatus.PartialStopped &&
        result.StepOutcomes.Any(NeedsObservation);

    private (JsonElement, bool) Cancel(JsonElement arguments)
    {
        CheckKeys(arguments, "proposal_id");
        var entry = Find(arguments);
        entry.Result ??= new ActionExecutionResult
        {
            ProposalId = entry.Proposal.ProposalId,
            OverallStatus = VerificationStatus.Cancelled,
            Summary = "Proposal cancelled before submission."
        };
        PersistReceipt(entry);
        if (entry.IsQueued) entry.QueueCompletion.TrySetResult();
        return Show(entry);
    }

    private ProposalRecord Find(JsonElement arguments)
    {
        var proposalId = ReadString(arguments, "proposal_id");
        var requestId = ReadString(arguments, "request_id");
        if ((proposalId is null) == (requestId is null))
            throw new ArgumentException("Provide exactly one proposal_id or request_id.");
        if (requestId is not null && TryFindIntent(requestId, out var intent))
            proposalId = intent.ProposalId;
        if (proposalId is null || !_proposals.TryGetValue(proposalId, out var entry))
            throw new ArgumentException("Unknown proposal in this FM27 process.");
        return entry;
    }

    private static void CheckKeys(JsonElement arguments, params string[] keys)
    {
        foreach (var argument in arguments.EnumerateObject())
        {
            if (!keys.Contains(argument.Name, StringComparer.Ordinal))
                throw new ArgumentException($"Unknown argument: {argument.Name}.");
        }
    }

    private static string PreviewKey(GameToolResult invocation)
    {
        var proposal = invocation.Proposal ?? throw new InvalidOperationException("The tool did not produce a game action.");
        var snapshot = invocation.PreviewSnapshot!;
        // The active tactic slot and name belong to the preview of every tactic related change, not only of the
        // pre-match proposals, so a changed tactic invalidates the staged preview.
        var includeTactic = proposal.Category == "PreMatch" || proposal.Steps.Any(step => step.Kind is
            AssistantActionKind.SetTacticStyle or AssistantActionKind.SetTacticMentality or
            AssistantActionKind.ApplyPreMatchTeamInstruction or AssistantActionKind.ApplyPlayerInstruction or
            AssistantActionKind.SwitchTacticSlot or AssistantActionKind.CopyTacticSlot or
            AssistantActionKind.ClearTacticSlot or AssistantActionKind.ApplyPreMatchLineupSlot or
            AssistantActionKind.ApplyPreMatchRole);
        return JsonSerializer.Serialize(new
        {
            proposal.SaveBranchKey, proposal.ExpectedMatchFingerprint, snapshot.CurrentDate,
            tacticSlot = includeTactic ? snapshot.Tactic.ActiveSlot : 0,
            tacticName = includeTactic ? snapshot.Tactic.TacticName : null,
            tacticCount = snapshot.Tactic.TacticCount,
            tacticSlots = snapshot.Tactic.TacticSlots.Select(s => new { s.Slot, s.Name, s.Valid, s.Active }),
            steps = proposal.Steps.Select(step => new { step.Kind, step.TargetPlayerId, step.Parameters, step.Diff })
        }, Json);
    }

    private static (JsonElement, bool) Show(ProposalRecord entry, string receiptSource = "cached")
    {
        if (entry.RegistrationBlock is { } blockedBy)
            return Reply(new { ok = false, status = "Rejected", reason = "RegistrationReview", submitted = false,
                blockingProposalId = blockedBy, message = RegistrationInstructions, entry.Proposal.ProposalId,
                entry.RequestId, requestTool = entry.Name, requestSaveBranchKey = entry.Proposal.SaveBranchKey,
                entry.Proposal.SaveBranchKey, receiptSource, canRecheck = false });
        if (entry.IsQueued && entry.Execution is null && entry.Result is null)
            return Reply(new { ok = true, entry.Proposal.ProposalId, entry.RequestId, entry.PreviewNavigation, status = "Queued", entry.QueuePosition, entry.Proposal.SaveBranchKey,
                totalSteps = entry.Proposal.Steps.Count });
        if (entry.Execution is not null && entry.Result is null)
            return Reply(new { ok = true, entry.Proposal.ProposalId, entry.RequestId, entry.PreviewNavigation, status = "Processing",
                summary = "Use check_proposal with this proposal_id (timeout_seconds=25 to wait). The action has not yet been verified.",
                entry.Proposal.SaveBranchKey, totalSteps = entry.Proposal.Steps.Count });

        if (entry.Result is not { } result)
        {
            return Reply(new { ok = true, entry.Proposal.ProposalId, entry.RequestId, entry.PreviewNavigation, previewVersion = PreviewVersion,
                status = VerificationStatus.PendingConfirmation.ToString(), entry.Proposal.Title, entry.Proposal.SaveBranchKey,
                totalSteps = entry.Proposal.Steps.Count,
                steps = entry.Proposal.Steps.Select(step => new { kind = step.Kind.ToString(), step.Diff }),
                warnings = entry.Proposal.PreApplyWarnings });
        }

        var successful = result.OverallStatus is VerificationStatus.Applied or VerificationStatus.PendingInGame or VerificationStatus.Cancelled;
        static bool Completed(StepExecutionOutcome step) => step.Status == VerificationStatus.Applied ||
            step.Status == VerificationStatus.PendingInGame && step.SubmittedToGame;
        var completedSteps = result.StepOutcomes.Count(Completed);
        return Reply(new { ok = successful, result.ProposalId, entry.RequestId, entry.PreviewNavigation, status = result.OverallStatus.ToString(), result.Summary,
            result.StaleReason, result.RequiresRefreshAndRegenerate, entry.Proposal.SaveBranchKey,
            totalSteps = entry.Proposal.Steps.Count, completedSteps,
            firstFailedStep = result.StepOutcomes.Select((s, i) => (Step: s, Number: (int?)(i + 1)))
                .FirstOrDefault(s => !Completed(s.Step)).Number,
            receiptSource, canRecheck = CanRecheck(result),
            entry.MatchPauseOutcome,
            matchFlowAdvice = entry.MatchPauseOutcome switch
            {
                "heldForReview" or "resumeUnconfirmed" =>
                    "Check get_match_day_flow and get_live_match_state. Verify submitted changes and any draft before closing a panel. Resume manually only when safe and authorized. Do not resubmit.",
                "resumed" when result.OverallStatus == VerificationStatus.PendingInGame =>
                    "Wait for the next stoppage and verify the original proposal against the live match. Do not resubmit.",
                _ => null
            },
            timing = ProposalTiming(entry),
            steps = result.StepOutcomes.Select(step => new { step.StepId, step.Title, status = step.Status.ToString(),
                kind = entry.Proposal.Steps.FirstOrDefault(s => s.StepId == step.StepId)?.Kind.ToString(),
                step.Message, step.ReadbackBefore, step.ReadbackAfter, step.SubmittedToGame,
                step.ReadbackUnsupported, step.Verification, step.AlreadyConfigured, step.NextAction,
                step.Evidence, step.InitialMessage, step.InitialReadbackAfter, step.InitialEvidence }) },
            error: Fm27AiAssistant.Core.Domain.McpErrorClassification.ShouldSetProposalWireIsError(result.OverallStatus));
    }

    private static object ProposalTiming(ProposalRecord entry) => new
    {
        entry.Proposal.ProposalId, entry.Name, entry.PreviewMs, entry.ConfirmationMs, entry.ValidationMs,
        entry.GameRpcMs, entry.SubmitMs, entry.ReadbackMs, entry.MainThreadQueueMs, entry.MainThreadWorkMs,
        entry.ApplyMs, entry.ApplyStartedUtc, entry.ApplyFinishedUtc
    };

    private static ActionExecutionResult Stale(ProposalRecord entry, string reason) => new()
    {
        ProposalId = entry.Proposal.ProposalId,
        OverallStatus = VerificationStatus.Stale,
        Summary = reason,
        RequiresRefreshAndRegenerate = true
    };

    private static (JsonElement, bool) Reply(object payload, bool error = false) => (JsonSerializer.SerializeToElement(payload, Json), error);

    private async Task<((JsonElement Data, bool Error) Outcome, byte[]? Png)> RecordStoryMomentAsync(JsonElement arguments, CancellationToken ct)
    {
        var title = ReadString(arguments, "title");
        var summary = ReadString(arguments, "summary");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(summary))
            throw new ArgumentException("title and summary are required.");

        var category = ReadString(arguments, "category") ?? "other";
        var importance = ReadInt(arguments, "importance", 3, 1, 5);
        var quote = ReadString(arguments, "quote");
        var tags = SplitCsv(ReadString(arguments, "tags"));
        var players = SplitCsv(ReadString(arguments, "players"));

        var header = await game.CaptureLightHeaderAsync(ct);
        var moment = new StoryMomentRecord
        {
            SaveBranchKey = header.Save.SaveBranchKey,
            ClubName = header.Save.ClubName,
            GameDate = header.CurrentDate,
            Category = category,
            Importance = importance,
            Title = title.Trim(),
            Summary = summary.Trim(),
            Quote = string.IsNullOrWhiteSpace(quote) ? null : quote.Trim(),
            Tags = tags,
            Players = players,
            ActiveScreen = header.ActiveScreen,
            Opponent = header.NextOpponent?.OpponentName,
            MatchScore = header.Match.IsDuringMatch ? $"{header.Match.HomeTeam} {header.Match.HomeScore}-{header.Match.AwayScore} {header.Match.AwayTeam}" : null,
            MatchMinute = header.Match.IsDuringMatch ? header.Match.Minute : null
        };
        _chronicle.AppendMoment(moment);
        return (Reply(new
        {
            ok = true,
            moment,
            chronicleDirectory = _chronicle.GetSaveDirectory(header.Save.SaveBranchKey),
            screenshot = (object?)null
        }), null);
    }

    private async Task<(JsonElement, bool)> QueryStoryMomentsAsync(JsonElement arguments, CancellationToken ct)
    {
        var header = await game.CaptureLightHeaderAsync(ct);
        var category = ReadString(arguments, "category");
        var minImportance = arguments.TryGetProperty("min_importance", out var mi) && mi.ValueKind == JsonValueKind.Number
            ? (int?)mi.GetInt32() : null;
        var tag = ReadString(arguments, "tag");
        var player = ReadString(arguments, "player");
        var dateFrom = ReadString(arguments, "date_from");
        var dateTo = ReadString(arguments, "date_to");
        var limit = ReadInt(arguments, "limit", 30, 1, 200);
        var format = ReadString(arguments, "format") ?? "list";

        var moments = _chronicle.QueryMoments(header.Save.SaveBranchKey, category, minImportance, tag, player, dateFrom, dateTo, limit);
        if (string.Equals(format, "video_storyboard", StringComparison.OrdinalIgnoreCase))
        {
            var storyboardPath = _chronicle.ExportVideoStoryboard(header.Save.SaveBranchKey, moments);
            var scenes = moments.Select((m, i) => new
            {
                sceneIndex = i + 1,
                m.GameDate,
                headline = m.Title,
                m.Category,
                m.Importance,
                narrationBeat = m.Summary,
                m.Quote,
                m.Players,
                m.Tags,
                m.MatchScore,
                m.MatchMinute,
                m.ScreenshotPath
            }).ToList();
            return Reply(new
            {
                ok = true,
                format = "video_storyboard",
                saveBranchKey = header.Save.SaveBranchKey,
                totalScenes = scenes.Count,
                storyboardPath,
                chronicleDirectory = _chronicle.GetSaveDirectory(header.Save.SaveBranchKey),
                scenes
            });
        }

        return Reply(new
        {
            ok = true,
            format = "list",
            saveBranchKey = header.Save.SaveBranchKey,
            total = moments.Count,
            chronicleDirectory = _chronicle.GetSaveDirectory(header.Save.SaveBranchKey),
            moments
        });
    }

    private async Task<((JsonElement Data, bool Error) Outcome, byte[]? Png)> ReportIssueAsync(JsonElement arguments, CancellationToken ct)
    {
        var category = ReadString(arguments, "category");
        var title = ReadString(arguments, "title");
        var description = ReadString(arguments, "description");
        if (string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("category, title, and description are required.");

        var severity = ReadString(arguments, "severity") ?? "medium";
        var toolName = ReadString(arguments, "tool_name");
        var reproSteps = ReadString(arguments, "repro_steps");
        var includeDiagnostics = ReadBool(arguments, "include_diagnostics", true);

        var header = await game.CaptureLightHeaderAsync(ct);
        var expectedBranch = ReadString(arguments, "expected_save_branch");
        if (expectedBranch is not null && expectedBranch != header.Save.SaveBranchKey)
            throw new InvalidOperationException("The save branch changed. No issue was filed.");
        var issueKey = ReadString(arguments, "issue_key")?.Trim();
        if (issueKey is { Length: 0 or > 128 }) throw new ArgumentException("Invalid issue_key.");
        // The session gate serializes lookup and append. A lost reply must not create a second ticket.
        if (issueKey is not null && _issues.FindIssue(header.Save.SaveBranchKey, issueKey) is { } previous)
            return (Reply(new { ok = true, issueId = previous, reused = true, active = _issues.IsActive(previous),
                gameplayPaused = _issues.BlockingIssue(header.Save.SaveBranchKey) is not null ||
                    _conversationReviews.ContainsKey(header.Save.SaveBranchKey) }), null);
        var issueId = Guid.NewGuid().ToString("N")[..10];
        var bundleDir = _issues.PrepareBundleDirectory(header.Save.SaveBranchKey, issueId);

        GameFlowStateSnapshot? flow = null;
        UiDiagnosticsProbeSnapshot? uiProbe = null;
        // A report can be filed during a write. Never probe half-applied UI state.
        if (includeDiagnostics && _activeProposal is null)
        {
            try { flow = await game.QueryGameFlowStateAsync(ct); } catch { }
            try { uiProbe = await game.QueryUiDiagnosticsProbeAsync(ct); } catch { }
        }

        var logTails = includeDiagnostics
            ? _issues.ReadLogTails(uiProbe?.BepInExLogPath, maxLines: 80)
            : new Dictionary<string, List<string>>();

        var recentCalls = includeDiagnostics ? ReadAudit(25, header.Save.SaveBranchKey) : new List<McpToolAuditEntry>();
        var record = new IssueReportRecord
        {
            IssueId = issueId,
            IssueKey = issueKey,
            SaveBranchKey = header.Save.SaveBranchKey,
            ClubName = header.Save.ClubName,
            GameDate = header.CurrentDate,
            GameVersion = header.Save.GameVersion,
            Category = category,
            Severity = severity,
            Title = title.Trim(),
            Description = description.Trim(),
            ToolName = toolName,
            ReproSteps = reproSteps,
            BundleDirectory = bundleDir,
            ScreenshotDeliveredToCaller = false,
            FlowState = flow,
            UiProbe = uiProbe,
            RecentToolCalls = recentCalls
        };

        var saved = _issues.SaveIssueBundle(record, logTails);
        var blocking = _issues.BlockingIssue(saved.SaveBranchKey);
        // A new fault transfers the conversation stop to this save's configured pause policy.
        // Reused tickets returned above, including those from before the answer, cannot release it.
        if (saved.Category != "feature_request") _conversationReviews.TryRemove(saved.SaveBranchKey, out _);
        // Only a newly filed, actually blocking fault can take over this branch's registration stop.
        if (blocking == saved.IssueId) _registrationReviews.Remove(saved.SaveBranchKey);
        return (Reply(new
        {
            ok = true,
            saved.IssueId,
            active = true,
            gameplayPaused = blocking is not null || _conversationReviews.ContainsKey(saved.SaveBranchKey),
            saved.Category,
            saved.Severity,
            saved.Title,
            bundleDir = saved.BundleDirectory,
            markdownPath = saved.MarkdownPath,
            screenshot = (object?)null,
            recentToolCallsAttached = recentCalls.Count,
            logsAttached = logTails.Keys.ToList()
        }), null);
    }

    private async Task<(JsonElement, bool)> GetDiagnosticsBundleAsync(JsonElement arguments, CancellationToken ct)
    {
        var recentCount = ReadInt(arguments, "recent_tool_calls", 20, 1, 50);
        var logLines = ReadInt(arguments, "log_lines", 50, 1, 200);
        var includeUiProbe = ReadBool(arguments, "include_ui_probe", false);
        var includeIssues = ReadBool(arguments, "include_issues", true);

        UiDiagnosticsProbeSnapshot? uiProbe = null;
        if (includeUiProbe)
        {
            try { uiProbe = await game.QueryUiDiagnosticsProbeAsync(ct); } catch { }
        }

        var logTails = _issues.ReadLogTails(uiProbe?.BepInExLogPath, logLines);
        var branch = (await game.CaptureLightHeaderAsync(ct)).Save.SaveBranchKey;
        var issues = includeIssues ? _issues.ListRecentIssues(20, branch) : new List<JsonElement>();

        return Reply(new
        {
            ok = true,
            autonomyPolicy = _autonomy.Policy,
            recentToolCalls = ReadAudit(recentCount, branch),
            recentProposalTimings = _proposals.Values.Where(entry => entry.Proposal.SaveBranchKey == branch && entry.Result is not null && entry.ApplyFinishedUtc is not null)
                .TakeLast(recentCount).Select(ProposalTiming).ToList(),
            uiProbe,
            logTails,
            issueFilter = "active",
            blockingIssueId = _issues.BlockingIssue(branch),
            recentIssues = issues
        });
    }

    private async Task<(JsonElement, bool)> WaitForMatchEventAsync(JsonElement arguments, CancellationToken ct)
    {
        var req = new WaitForMatchEventRequest
        {
            SinceSeq = ReadLong(arguments, "since_seq", 0, 0, long.MaxValue),
            WatchEvents = ReadStringList(arguments, "watch_events"),
            UntilMinute = ReadOptionalInt(arguments, "until_minute", 1, 130),
            MinuteInterval = ReadOptionalInt(arguments, "minute_interval", 1, 45),
            FatigueThreshold = ReadInt(arguments, "fatigue_threshold", 68, 40, 85),
            FatigueMinMinute = ReadInt(arguments, "fatigue_min_minute", 55, 1, 120),
            TimeoutSeconds = ReadInt(arguments, "timeout_seconds", 25, 1, 45),
            AutoPauseOnEvent = ReadBool(arguments, "auto_pause_on_event", _autonomy.Policy != "assisted"),
            ResumeFirst = ReadBool(arguments, "resume_first", false),
            IncludeLiveState = ReadBool(arguments, "include_live_state", true)
        };

        var result = await game.WaitForMatchEventAsync(req, ct);
        var lineupKey = result.LiveMatch is { IsDuringMatch: true } live
            ? Hash(JsonSerializer.Serialize(new { _stateEpoch, live.MatchId, players = live.KickoffLineup.Select(FormatCompactMatchPlayer),
                bench = live.Bench.Select(FormatCompactMatchPlayer) }, Json))[..20] : null;
        var unchanged = lineupKey != null && lineupKey == ReadString(arguments, "lineup_key");
        object? compactLive = result.LiveMatch is { IsDuringMatch: true } m
            ? new
            {
                m.IsDuringMatch,
                m.MatchId,
                m.Period,
                m.Minute,
                m.HomeTeam,
                m.AwayTeam,
                m.HomeScore,
                m.AwayScore,
                m.IsPaused,
                m.SubsRemaining,
                m.SubsUsed,
                m.SubsAllowed,
                m.SubstitutionStoppagesRemaining,
                m.NativeSubsRemaining,
                m.CanMakeSubstitution,
                m.HasLiveLineupReadback,
                m.InjuryHints,
                injuredPlayers = m.InjuredPlayers,
                pendingSubstitutions = m.PendingSubstitutions, m.UsedSubstituteIds,
                lineupKey, lineupUnchanged = unchanged,
                playerFields = "id,name,position,condition,yellow,red,injured,rating,slot",
                lineup = unchanged ? null : m.KickoffLineup.Select(FormatCompactMatchPlayer).ToList(),
                bench = unchanged ? null : m.Bench.Select(FormatCompactMatchPlayer).ToList(),
                active = m.ActiveTeamTweaks,
                pending = m.PendingTeamTweaks,
                activePlayerTweaks = m.ActivePlayerTweaks,
                pendingPlayerTweaks = m.PendingPlayerTweaks,
                m.DugoutHint
            }
            : null;

        return Reply(new
        {
            ok = result.Ok,
            result.Triggered,
            result.Reason,
            result.CursorSeq,
            result.PausedByTrigger,
            result.ResumedBeforeWait,
            result.IsDuringMatch,
            result.IsPaused,
            result.MatchId,
            result.Period,
            result.Minute,
            result.Score,
            events = result.Events,
            activeDialog = result.ActiveDialog,
            liveState = compactLive,
            result.Note
        }, error: false);
    }

    private async Task<(JsonElement, bool)> GetMatchEventsAsync(JsonElement arguments, CancellationToken ct)
    {
        var sinceSeq = ReadLong(arguments, "since_seq", 0, 0, long.MaxValue);
        var limit = ReadInt(arguments, "limit", 50, 1, 200);
        // The game journal is bounded to 200. Slice a single consistent read, never skip the rest of a page.
        var incremental = ReadString(arguments, "history_mode") == "incremental";
        var result = await game.QueryMatchEventsAsync(0, 200, ct);
        var earliestSeq = result.Events.FirstOrDefault()?.Seq;
        var reset = sinceSeq > result.CursorSeq;
        var eligible = result.Events.Where(e => reset || e.Seq > sinceSeq).ToArray();
        var events = (incremental ? eligible.Take(limit) : eligible.TakeLast(limit)).ToList();
        var cursorSeq = incremental && events.Count > 0 ? events[^1].Seq : result.CursorSeq;
        return Reply(new
        {
            ok = result.Ok,
            result.IsDuringMatch,
            result.MatchId,
            cursorSeq, earliestSeq, latestSeq = result.CursorSeq, stateEpoch = _stateEpoch,
            gap = reset || sinceSeq > 0 && earliestSeq > sinceSeq + 1, cursorReset = reset,
            hasMore = incremental && eligible.Length > limit, omittedEarlier = !incremental && eligible.Length > limit,
            total = events.Count, events
        }, error: false);
    }

    private static object?[] FormatCompactMatchPlayer(PlayerSnapshot p) =>
        [p.PlayerId, p.Name, p.Position, p.Condition, p.HasYellowCard, p.HasRedCard, p.IsInjured, p.AverageRating, p.SelectionSlotIndex];

    private static long ReadLong(JsonElement args, string key, long defaultValue, long min, long max) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var prop) &&
        prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var v)
            ? Math.Clamp(v, min, max) : defaultValue;

    private static int? ReadOptionalInt(JsonElement args, string key, int min, int max) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var prop) &&
        prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var v)
            ? Math.Clamp(v, min, max) : null;

    private static List<string> ReadStringList(JsonElement args, string key)
    {
        var list = new List<string>();
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var prop) || prop.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                list.Add(item.GetString()!.Trim());
        }
        return list;
    }

    private void RecordAudit(string toolName, JsonElement arguments, JsonElement result, bool isError, long durationMs, long queueWaitMs)
    {
        var argsText = JsonSerializer.Serialize(arguments.EnumerateObject()
            .Where(p => p.Name is "operation" or "action" or "mode" or "section" or "scope" or "timeout_seconds" or "limit" or "offset")
            .ToDictionary(p => p.Name, p => p.Value));
        if (argsText.Length > 180) argsText = argsText[..180] + "...";
        var resText = JsonSerializer.Serialize(result.EnumerateObject()
            .Where(p => p.Name is "ok" or "status" or "proposalId" or "reason" or "submitted")
            .ToDictionary(p => p.Name, p => p.Value));
        if (resText.Length > 200) resText = resText[..200] + "...";
        lock (_auditTrail)
        {
            if (_auditTrail.Count >= MaxAuditEntries) _auditTrail.Dequeue();
            _auditTrail.Enqueue(new McpToolAuditEntry
            {
                ToolName = toolName, SaveBranchKey = _auditBranch,
                ArgumentsSummary = argsText,
                IsError = isError,
                DurationMs = durationMs,
                QueueWaitMs = queueWaitMs,
                ResultSummary = resText
            });
        }
    }

    private static string? ReadString(JsonElement args, string key) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() : null;

    private static bool ReadBool(JsonElement args, string key, bool defaultValue) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var prop) &&
        prop.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? prop.GetBoolean() : defaultValue;

    private static int ReadInt(JsonElement args, string key, int defaultValue, int min, int max) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var prop) &&
        prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var v)
            ? Math.Clamp(v, min, max) : defaultValue;

    private static List<string> SplitCsv(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? new List<string>()
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private sealed record ProposalRecord(ActionProposal Proposal, string Name, JsonElement Arguments, string PreviewKey)
    {
        public ActionExecutionResult? Result { get; set; }
        public Task<ActionExecutionResult>? Execution { get; set; }
        public TaskCompletionSource QueueCompletion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool IsQueued { get; set; }
        public string? RegistrationBlock { get; set; }
        public int QueuePosition { get; set; }
        public bool AutoPausedLiveMatch { get; set; }
        public string? MatchPauseOutcome { get; set; }
        public string? RequestId { get; init; }
        public string? RequestFingerprint { get; init; }
        public NavigationResultSnapshot? PreviewNavigation { get; init; }
        public required string PreviewDate { get; init; }
        public long PreviewMs { get; init; }
        public long ConfirmationMs { get; set; }
        public long ValidationMs { get; set; }
        public long GameRpcMs { get; set; }
        public long SubmitMs { get; set; }
        public long ReadbackMs { get; set; }
        public long MainThreadQueueMs { get; set; }
        public long MainThreadWorkMs { get; set; }
        public long ApplyMs { get; set; }
        public DateTimeOffset? ApplyStartedUtc { get; set; }
        public DateTimeOffset? ApplyFinishedUtc { get; set; }
    }
}
