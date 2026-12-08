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
    private readonly ActionExecutionEngine _engine = new(game);
    private readonly Dictionary<string, ProposalRecord> _proposals = new(StringComparer.Ordinal);
    private ProposalRecord? _activeProposal;
    private readonly Queue<McpToolAuditEntry> _auditTrail = new(MaxAuditEntries + 1);
    private readonly StoryChronicleStore _chronicle = new(Path.Combine(dataDirectory, "chronicle"));
    private readonly IssueReportStore _issues = new(dataDirectory);
    private AutonomyPolicyState _autonomy = new();

    public async Task<(JsonElement Data, bool Error, byte[]? Png)> InvokeAsync(string name, JsonElement arguments, CancellationToken requestToken,
        Func<string, CancellationToken, Task>? reportProgress = null)
    {
        using var requestStop = CancellationTokenSource.CreateLinkedTokenSource(requestToken, gameStopping);
        var cancellationToken = requestStop.Token;
        var sw = Stopwatch.StartNew();
        (JsonElement Data, bool Error) outcome;
        byte[]? png = null;
        var gateHeld = false;
        long queueWaitMs = 0;
        try
        {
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
            var identity = ReadRequestIdentity(name, arguments);
            if (identity is not null && FindRequest(identity) is { } previous)
                return FinishCall(name, arguments, previous, null, sw.ElapsedMilliseconds, queueWaitMs);

            if (_activeProposal is { } active)
            {
                if (name is "confirm_proposal" or "cancel_proposal" && ReferenceEquals(Find(arguments), active))
                    return FinishCall(name, arguments, Show(active), null, sw.ElapsedMilliseconds, queueWaitMs);

                if (name == "confirm_proposal" && ReadBool(arguments, "queue_if_busy", false))
                    return FinishCall(name, arguments, QueueConfirmation(arguments), null, sw.ElapsedMilliseconds, queueWaitMs);

                if (name is "get_proposal_status" or "check_proposal")
                    return FinishCall(name, arguments, CachedReceipt(arguments), null, sw.ElapsedMilliseconds, queueWaitMs);
                if (name != "cancel_proposal" && (name != "get_diagnostics_bundle" || ReadBool(arguments, "include_ui_probe", false)))
                    return FinishCall(name, arguments, Reply(new { ok = false, status = "Busy",
                        active.Proposal.ProposalId, retryAfterMs = 1000, nextAvailableActions = new[] { "check_proposal", "get_game_flow_state" },
                        message = "An FM27 proposal is still running." }), null, sw.ElapsedMilliseconds, queueWaitMs);
            }
            if (name == "capture_game_screenshot")
            {
                (outcome, png) = await CaptureScreenshotToolAsync(arguments, cancellationToken);
            }
            else if (name is "record_story_moment" or "report_issue" or "story_moment")
            {
                var op = ReadString(arguments, "operation");
                if (name == "story_moment" && op is not ("record" or "query"))
                    throw new ArgumentException("story_moment requires operation=\"record\" or \"query\".");
                if (name == "record_story_moment" || op == "record")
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
                    "get_proposal_status" => await ReadbackAsync(arguments, cancellationToken),
                    "check_proposal" => await ReadbackAsync(arguments, cancellationToken),
                    "cancel_proposal" => Cancel(arguments),
                    "set_autonomy_policy" => SetAutonomyPolicy(arguments),
                    "query_story_moments" => await QueryStoryMomentsAsync(arguments, cancellationToken),
                    "get_diagnostics_bundle" => await GetDiagnosticsBundleAsync(arguments, cancellationToken),
                    "wait_for_match_event" => arguments.ValueKind == JsonValueKind.Object &&
                        arguments.TryGetProperty("timeout_seconds", out var matchWait) && matchWait.ValueKind == JsonValueKind.Number &&
                        matchWait.TryGetInt32(out var matchSeconds) && matchSeconds == 0
                            ? await GetMatchEventsAsync(arguments, cancellationToken)
                            : await WaitForMatchEventAsync(arguments, cancellationToken),
                    "get_match_events" => await GetMatchEventsAsync(arguments, cancellationToken),
                    _ => await ReadOrStageAsync(name, StripRequestId(arguments), cancellationToken, identity)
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
            if (gateHeld) _gate.Release();
        }

        return FinishCall(name, arguments, outcome, png, sw.ElapsedMilliseconds, queueWaitMs);
    }

    private async Task<(JsonElement, bool)> StatusAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        CheckKeys(arguments);
        var status = await game.CaptureLightHeaderAsync(cancellationToken);
        return Reply(new { ok = true, status.Save.IsLoaded, status.Save.GameVersion, status.Save.SaveBranchKey,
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

        var autoCheckpoint = _autonomy.AutoCheckpointBeforeMatch;
        if (arguments.TryGetProperty("auto_checkpoint_before_match", out var cpProp) &&
            cpProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
            autoCheckpoint = cpProp.GetBoolean();
        else if (policy == "full_auto")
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
        return Reply(new { ok = true, policy = _autonomy.Policy,
            autoCheckpointBeforeMatch = _autonomy.AutoCheckpointBeforeMatch,
            checkpointPrefix = _autonomy.CheckpointPrefix,
            lastCheckpointSave = _autonomy.LastCheckpointSave });
    }

    private async Task<(JsonElement, bool)> ReadOrStageAsync(string name, JsonElement arguments, CancellationToken cancellationToken,
        RequestIdentity? identity)
    {
        var started = Stopwatch.GetTimestamp();
        if (identity is not null && !GameToolCatalog.IsProposal(name))
            ReserveRequest(identity, proposalId: null);
        if (name == "control_match_flow" && _autonomy.AutoCheckpointBeforeMatch &&
            arguments.TryGetProperty("action", out var actProp) && actProp.ValueKind == JsonValueKind.String &&
            actProp.GetString() is "submit_team" or "kick_off")
        {
            await TryAutoCheckpointAsync(cancellationToken);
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
            var invocation = await GameToolCatalog.ExecuteAsync(game, name, arguments, cancellationToken);
            if (invocation.Proposal is not { } proposal)
            {
                var data = invocation.Data!.Value;
                if (identity is not null) data = WithRequestId(data, identity.Id);
                // Direct game-state rejections (e.g. CanSave=false during a match) are valid reachable responses
                // and must keep MCP wire IsError=false so client circuit breakers do not trip.
                var result = (data, false);
                if (identity is not null)
                {
                    _directReceipts[identity.Id] = result;
                    SaveReceipt(identity.Id, result);
                }
                return result;
            }

            entry = new ProposalRecord(proposal, name, arguments.Clone(), PreviewKey(invocation))
            {
                PreviewMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                RequestId = identity?.Id,
                RequestFingerprint = identity?.Fingerprint
            };
            if (identity is not null) ReserveRequest(identity, proposal.ProposalId);
            _proposals.Add(proposal.ProposalId, entry);

            if (_autonomy.Policy == "full_auto")
            {
                // A staged batch can still target the running match even when the tool arguments did not name it.
                if (!autoPausedForLiveProposal && ProposalTargetsLiveMatch(entry))
                    autoPausedForLiveProposal = await TryAutoPauseLiveMatchAsync(cancellationToken);
                // Hand ownership of the auto-pause flag to the entry BEFORE starting background execution so
                // DrainProposalQueueAsync can never observe a stale false if the write finishes right after the 1s wait.
                entry.AutoPausedLiveMatch = autoPausedForLiveProposal;
                return await AutoConfirmAsync(entry, cancellationToken);
            }

            return Show(entry);
        }
        finally
        {
            if (autoPausedForLiveProposal)
            {
                // When entry.Execution is set, DrainProposalQueueAsync owns resuming after the write completes.
                // Otherwise (synchronous completion or exception before background launch), resume here.
                if (entry is null)
                    await TryAutoResumeLiveMatchAsync();
                else if (entry.Execution is null)
                    await ResumeAutoPausedMatchAsync(entry);
            }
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
            return res.Submitted && res.ObservedStatus == VerificationStatus.Applied;
        }
        catch
        {
            return false;
        }
    }

    private async Task TryAutoResumeLiveMatchAsync()
    {
        try
        {
            var header = await game.CaptureLightHeaderAsync(gameStopping);
            if (!header.Match.IsDuringMatch) return;
            var step = new ActionStep
            {
                Kind = AssistantActionKind.ControlMatchFlow,
                Title = "Auto-resume live match after full_auto proposal",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["action"] = "resume"
                }
            };
            await game.ExecuteStepAsync(step, header, gameStopping);
        }
        catch
        {
            // Best-effort resume; caller can still resume explicitly if match entered a break.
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

    /// <summary>
    /// Resumes a live match that full_auto paused for a proposal. Called once the background write finished, so the
    /// match never resumes while a step of that proposal is still being applied.
    /// </summary>
    private async Task ResumeAutoPausedMatchAsync(ProposalRecord entry)
    {
        if (!entry.TakeAutoPauseResumeOwnership()) return;
        await TryAutoResumeLiveMatchAsync();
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

    private async Task<(JsonElement, bool)> AutoConfirmAsync(ProposalRecord entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (UsesProcessingReceipt(entry))
            return await StartProposalAsync(entry, cancellationToken);
        return await ApplyWithSoftCapAsync(entry, cancellationToken);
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

        var confirmationStarted = Stopwatch.GetTimestamp();
        var header = await game.CaptureLightHeaderAsync(requestToken);
        if (header.Save.SaveBranchKey != entry.Proposal.SaveBranchKey)
        {
            entry.Result = Stale(entry, "The active save changed. Preview a new action in the current save.");
            return Show(entry);
        }

        try
        {
            var refreshed = await GameToolCatalog.ExecuteAsync(game, entry.Name, entry.Arguments, requestToken);
            if (entry.PreviewKey != PreviewKey(refreshed))
            {
                entry.Result = Stale(entry, "The game state or previewed values changed. Review a new proposal.");
                return Show(entry);
            }
        }
        catch (InvalidOperationException ex)
        {
            entry.Result = Stale(entry, ex.Message);
            return Show(entry);
        }

        entry.ConfirmationMs = (long)Stopwatch.GetElapsedTime(confirmationStarted).TotalMilliseconds;
        requestToken.ThrowIfCancellationRequested();
        // The journal entry must exist before the first event reaches FM27, so a timeout at any moment stays
        // recoverable by request_id or proposal_id.
        EnsureRequestReserved(entry);
        if (UsesProcessingReceipt(entry))
            return await StartProposalAsync(entry, requestToken);
        return await ApplyWithSoftCapAsync(entry, requestToken);
    }

    /// <summary>
    /// Multi-step proposals and batches always answer with a Processing receipt: the write keeps running on the
    /// game side and the client collects the outcome with wait_for_proposal instead of holding the call open.
    /// </summary>
    private static bool UsesProcessingReceipt(ProposalRecord entry) =>
        entry.Proposal.Steps.Count > 1 ||
        entry.Name is "propose_batch" or "propose_tactic_change"
            or "propose_ige" or "propose_ige_edit" or "propose_ige_quick_action"
            or "propose_transfer_or_loan_bid" or "propose_contract_offer" or "propose_shirt_numbers"
            or "propose_training_week_style" ||
        (entry.Name == "propose_transfer_action" && ReadString(entry.Arguments, "section") is null or "bid") ||
        (entry.Name == "propose_registration_and_numbers" && ReadString(entry.Arguments, "section") == "shirt_numbers") ||
        (entry.Name == "propose_training_change" && ReadString(entry.Arguments, "operation") == "week_style") ||
        (entry.Proposal.Steps.Count == 1 && entry.Proposal.Steps[0].Kind == AssistantActionKind.ApplyPreMatchLineupSlot);

    private async Task<(JsonElement, bool)> StartProposalAsync(ProposalRecord entry, CancellationToken ct)
    {
        _activeProposal = entry;
        entry.Execution = ApplyProposalAsync(entry);
        _ = DrainProposalQueueAsync(entry);
        if (await Task.WhenAny(entry.Execution, Task.Delay(TimeSpan.FromSeconds(1), ct)) == entry.Execution)
            entry.Result = await entry.Execution;
        return Show(entry);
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
                Summary = "FM27 may have applied the action. Check this proposal with check_proposal before retrying."
            };
        }
        finally
        {
            entry.ApplyMs = timer.ElapsedMilliseconds;
            entry.ApplyFinishedUtc = DateTimeOffset.UtcNow;
        }
    }

    private static readonly TimeSpan SynchronousWriteSoftCap = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Runs a confirmed write and returns its receipt. A write that is still running after the soft cap hands back
    /// a recoverable Processing receipt with nextAction=wait_for_proposal instead of letting the client's own
    /// timeout fire first; the write keeps running and its receipt is filled in when it finishes.
    /// </summary>
    private async Task<(JsonElement, bool)> ApplyWithSoftCapAsync(ProposalRecord entry, CancellationToken requestToken)
    {
        var execution = ApplyConfirmedAsync(entry);
        if (await Task.WhenAny(execution, Task.Delay(SynchronousWriteSoftCap, requestToken)) == execution)
        {
            entry.Result = await execution;
            PersistReceipt(entry);
            return Show(entry);
        }

        entry.Execution = execution;
        _activeProposal = entry;
        _ = DrainProposalQueueAsync(entry);
        return Reply(new
        {
            ok = true, entry.Proposal.ProposalId, entry.RequestId, status = "Processing",
            nextAction = "check_proposal", entry.Proposal.SaveBranchKey,
            summary = "The FM27 write is still running. Call check_proposal with this proposal_id (timeout_seconds=25 to wait)."
        });
    }

    private async Task<ActionExecutionResult> ApplyConfirmedAsync(ProposalRecord entry)
    {
        try
        {
            var result = await _engine.ConfirmAndApplyAsync(entry.Proposal, gameStopping);
            return result with { ReadbackSnapshot = null };
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or OperationCanceledException)
        {
            // An event could already have reached FM27. Leave the receipt available for readback.
            return new ActionExecutionResult
            {
                ProposalId = entry.Proposal.ProposalId,
                OverallStatus = VerificationStatus.Unverified,
                Summary = "Submission outcome is uncertain. Use check_proposal to read back the action."
            };
        }
        catch (Exception ex)
        {
            // Keep the proposal recoverable, including when the write finishes in the background.
            return new ActionExecutionResult
            {
                ProposalId = entry.Proposal.ProposalId,
                OverallStatus = VerificationStatus.Unverified,
                Summary = $"FM27 may have applied the action ({ex.Message}). Check this proposal with check_proposal before retrying."
            };
        }
    }

    private async Task<(JsonElement, bool)> ReadbackAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (TryResolveRequestReceipt(arguments, out var receipt)) return receipt;
        var entry = Find(arguments);
        if (entry.Result?.OverallStatus is VerificationStatus.PendingInGame or VerificationStatus.Unverified)
        {
            var previous = entry.Result;
            var result = await _engine.RecheckUnverifiedAsync(entry.Proposal, cancellationToken, previous.StepOutcomes);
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
        }
        return Show(entry);
    }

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

    private static (JsonElement, bool) Show(ProposalRecord entry)
    {
        if (entry.IsQueued && entry.Execution is null && entry.Result is null)
            return Reply(new { ok = true, entry.Proposal.ProposalId, entry.RequestId, status = "Queued", entry.QueuePosition, entry.Proposal.SaveBranchKey,
                totalSteps = entry.Proposal.Steps.Count });
        if (entry.Execution is not null && entry.Result is null)
            return Reply(new { ok = true, entry.Proposal.ProposalId, entry.RequestId, status = "Processing",
                nextAction = "check_proposal",
                summary = "Use check_proposal with this proposal_id (timeout_seconds=25 to wait). The action has not yet been verified.",
                entry.Proposal.SaveBranchKey, totalSteps = entry.Proposal.Steps.Count });

        if (entry.Result is not { } result)
        {
            return Reply(new { ok = true, entry.Proposal.ProposalId, entry.RequestId, previewVersion = PreviewVersion,
                status = VerificationStatus.PendingConfirmation.ToString(), entry.Proposal.Title, entry.Proposal.SaveBranchKey,
                totalSteps = entry.Proposal.Steps.Count,
                steps = entry.Proposal.Steps.Select(step => new { kind = step.Kind.ToString(), step.Diff }),
                warnings = entry.Proposal.PreApplyWarnings });
        }

        var successful = result.OverallStatus is VerificationStatus.Applied or VerificationStatus.PendingInGame or VerificationStatus.Cancelled;
        var completedSteps = result.StepOutcomes.Count(step =>
            step.Status is VerificationStatus.Applied or VerificationStatus.PendingInGame);
        return Reply(new { ok = successful, result.ProposalId, entry.RequestId, status = result.OverallStatus.ToString(), result.Summary,
            result.StaleReason, result.RequiresRefreshAndRegenerate, entry.Proposal.SaveBranchKey,
            totalSteps = entry.Proposal.Steps.Count, completedSteps,
            timing = ProposalTiming(entry),
            steps = result.StepOutcomes.Select(step => new { step.StepId, step.Title, status = step.Status.ToString(),
                step.Message, step.ReadbackBefore, step.ReadbackAfter, step.SubmittedToGame }) },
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

    private async Task<((JsonElement Data, bool Error) Outcome, byte[]? Png)> CaptureScreenshotToolAsync(JsonElement arguments, CancellationToken ct)
    {
        var label = ReadString(arguments, "label");
        var category = ReadString(arguments, "category") ?? "general";
        var header = await game.CaptureLightHeaderAsync(ct);
        var fileName = StoryChronicleStore.BuildScreenshotFileName(header.CurrentDate, category, label);
        var (shot, png, error) = await CaptureForCallerAsync(ct);

        return (Reply(new
        {
            ok = png is not null,
            sizeBytes = png?.LongLength ?? shot.SizeBytes,
            shot.Width,
            shot.Height,
            shot.CaptureMethod,
            shot.GameDate,
            shot.ClubName,
            shot.SaveBranchKey,
            shot.ActiveScreen,
            shot.MatchScore,
            shot.MatchMinute,
            suggestedFileName = fileName,
            error
        }, error: png is null), png);
    }

    private const string ScreenshotTempPrefix = "fm27-shot-";
    private static readonly TimeSpan StaleScreenshotTempAge = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Captures the current frame for the caller. Unity's capture API needs a file path, so the frame goes to a
    /// transient file in the game host's temp directory, is read back and is deleted again; no copy is kept on the host.
    /// </summary>
    private async Task<(ScreenshotResultSnapshot Shot, byte[]? Png, string? Error)> CaptureForCallerAsync(CancellationToken ct)
    {
        DeleteStaleScreenshotTemps();
        var path = Path.Combine(Path.GetTempPath(), $"{ScreenshotTempPrefix}{Guid.NewGuid():N}.png");
        ScreenshotResultSnapshot shot;
        try
        {
            shot = await game.CaptureScreenshotAsync(path, ct);
        }
        catch
        {
            TryDelete(path);
            throw;
        }

        try
        {
            if (!shot.Captured)
                return (shot, null, shot.Error ?? "The game did not capture a screenshot.");
            var bytes = await File.ReadAllBytesAsync(path, ct);
            if (!IsCompletePng(bytes))
                return (shot, null, "The game did not write a complete screenshot PNG.");
            return (shot, bytes, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (shot, null, "The screenshot PNG could not be read on the game host.");
        }
        finally
        {
            TryDelete(path);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Removes capture files a crashed companion left behind, so nothing accumulates on the game host.</summary>
    private static void DeleteStaleScreenshotTemps()
    {
        try
        {
            var cutoff = DateTime.UtcNow - StaleScreenshotTempAge;
            foreach (var file in Directory.EnumerateFiles(Path.GetTempPath(), ScreenshotTempPrefix + "*.png"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsCompletePng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 45 &&
        bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
        bytes.EndsWith(new byte[] { 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130 });

    private async Task<((JsonElement Data, bool Error) Outcome, byte[]? Png)> RecordStoryMomentAsync(JsonElement arguments, CancellationToken ct)
    {
        var title = ReadString(arguments, "title");
        var summary = ReadString(arguments, "summary");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(summary))
            throw new ArgumentException("title and summary are required.");

        var category = ReadString(arguments, "category") ?? "other";
        var importance = ReadInt(arguments, "importance", 3, 1, 5);
        var quote = ReadString(arguments, "quote");
        var takeScreenshot = ReadBool(arguments, "take_screenshot", true);
        var tags = SplitCsv(ReadString(arguments, "tags"));
        var players = SplitCsv(ReadString(arguments, "players"));

        var header = await game.CaptureLightHeaderAsync(ct);
        byte[]? png = null;
        object? screenshot = null;
        if (takeScreenshot)
        {
            var (shot, bytes, error) = await CaptureForCallerAsync(ct);
            png = bytes;
            screenshot = new
            {
                delivered = bytes is not null,
                sizeBytes = bytes?.LongLength ?? shot.SizeBytes,
                shot.Width,
                shot.Height,
                error,
                suggestedFileName = StoryChronicleStore.BuildScreenshotFileName(header.CurrentDate, category, title)
            };
        }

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
            screenshot
        }), png);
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
        var includeScreenshot = ReadBool(arguments, "include_screenshot", true);
        var includeDiagnostics = ReadBool(arguments, "include_diagnostics", true);

        var header = await game.CaptureLightHeaderAsync(ct);
        var issueId = Guid.NewGuid().ToString("N")[..10];
        var bundleDir = _issues.PrepareBundleDirectory(header.Save.SaveBranchKey, issueId);

        GameFlowStateSnapshot? flow = null;
        UiDiagnosticsProbeSnapshot? uiProbe = null;
        if (includeDiagnostics)
        {
            try { flow = await game.QueryGameFlowStateAsync(ct); } catch { }
            try { uiProbe = await game.QueryUiDiagnosticsProbeAsync(ct); } catch { }
        }

        byte[]? png = null;
        object? screenshot = null;
        var screenshotDelivered = false;
        if (includeScreenshot)
        {
            try
            {
                var (shot, bytes, error) = await CaptureForCallerAsync(ct);
                png = bytes;
                screenshotDelivered = bytes is not null;
                screenshot = new
                {
                    delivered = screenshotDelivered,
                    sizeBytes = bytes?.LongLength ?? shot.SizeBytes,
                    shot.Width,
                    shot.Height,
                    error,
                    suggestedFileName = $"issue-{issueId}.png"
                };
            }
            catch
            {
                screenshot = new
                {
                    delivered = false,
                    sizeBytes = 0L,
                    width = 0,
                    height = 0,
                    error = "The screenshot could not be captured.",
                    suggestedFileName = $"issue-{issueId}.png"
                };
            }
        }

        var logTails = includeDiagnostics
            ? _issues.ReadLogTails(uiProbe?.BepInExLogPath, maxLines: 80)
            : new Dictionary<string, List<string>>();

        var recentCalls = ReadAudit(25);
        var record = new IssueReportRecord
        {
            IssueId = issueId,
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
            ScreenshotDeliveredToCaller = screenshotDelivered,
            FlowState = flow,
            UiProbe = uiProbe,
            RecentToolCalls = recentCalls
        };

        var saved = _issues.SaveIssueBundle(record, logTails);
        return (Reply(new
        {
            ok = true,
            saved.IssueId,
            saved.Category,
            saved.Severity,
            saved.Title,
            bundleDir = saved.BundleDirectory,
            markdownPath = saved.MarkdownPath,
            screenshot,
            recentToolCallsAttached = recentCalls.Count,
            logsAttached = logTails.Keys.ToList()
        }), png);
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
        var issues = includeIssues ? _issues.ListRecentIssues(20) : new List<JsonElement>();

        return Reply(new
        {
            ok = true,
            autonomyPolicy = _autonomy.Policy,
            recentToolCalls = ReadAudit(recentCount),
            recentProposalTimings = _proposals.Values.Where(entry => entry.Result is not null && entry.ApplyFinishedUtc is not null)
                .TakeLast(recentCount).Select(ProposalTiming).ToList(),
            uiProbe,
            logTails,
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
            TimeoutSeconds = ReadInt(arguments, "timeout_seconds", 25, 5, 45),
            AutoPauseOnEvent = ReadBool(arguments, "auto_pause_on_event", true),
            ResumeFirst = ReadBool(arguments, "resume_first", false),
            IncludeLiveState = ReadBool(arguments, "include_live_state", true)
        };

        var result = await game.WaitForMatchEventAsync(req, ct);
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
                pendingSubstitutions = m.PendingSubstitutions,
                playerFields = "id,name,position,condition,yellow,red,injured,rating,slot",
                lineup = m.KickoffLineup.Select(FormatCompactMatchPlayer).ToList(),
                bench = m.Bench.Select(FormatCompactMatchPlayer).ToList(),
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
        var result = await game.QueryMatchEventsAsync(sinceSeq, limit, ct);
        return Reply(new
        {
            ok = result.Ok,
            result.IsDuringMatch,
            result.MatchId,
            result.CursorSeq,
            total = result.Events.Count,
            events = result.Events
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
        var argsText = arguments.GetRawText();
        if (argsText.Length > 180) argsText = argsText[..180] + "...";
        var resText = result.GetRawText();
        if (resText.Length > 200) resText = resText[..200] + "...";
        lock (_auditTrail)
        {
            if (_auditTrail.Count >= MaxAuditEntries) _auditTrail.Dequeue();
            _auditTrail.Enqueue(new McpToolAuditEntry
            {
                ToolName = toolName,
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
        public int QueuePosition { get; set; }
        private int _autoPausedLiveMatch;
        /// <summary>True while a live match stays paused for this proposal and the write still runs in the background.</summary>
        public bool AutoPausedLiveMatch
        {
            get => Volatile.Read(ref _autoPausedLiveMatch) != 0;
            set => Volatile.Write(ref _autoPausedLiveMatch, value ? 1 : 0);
        }
        public bool TakeAutoPauseResumeOwnership() => Interlocked.Exchange(ref _autoPausedLiveMatch, 0) != 0;
        public string? RequestId { get; init; }
        public string? RequestFingerprint { get; init; }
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
