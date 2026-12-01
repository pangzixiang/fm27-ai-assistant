using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Mcp;

/// <summary>Owns previews and receipts for the current game process, across MCP client reconnects.</summary>
internal sealed class GameToolSession(IGameGateway game, CancellationToken gameStopping)
{
    private const int PreviewVersion = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1);
    private readonly ActionExecutionEngine _engine = new(game);
    private readonly Dictionary<string, ProposalRecord> _proposals = new(StringComparer.Ordinal);
    private AutonomyPolicyState _autonomy = new();

    public async Task<(JsonElement Data, bool Error)> InvokeAsync(string name, JsonElement arguments, CancellationToken requestToken)
    {
        using var requestStop = CancellationTokenSource.CreateLinkedTokenSource(requestToken, gameStopping);
        var cancellationToken = requestStop.Token;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return name switch
            {
                "get_status" => await StatusAsync(arguments, cancellationToken),
                "confirm_proposal" => await ConfirmAsync(arguments, cancellationToken),
                "get_proposal_status" => await ReadbackAsync(arguments, cancellationToken),
                "cancel_proposal" => Cancel(arguments),
                "set_autonomy_policy" => SetAutonomyPolicy(arguments),
                _ => await ReadOrStageAsync(name, arguments, cancellationToken)
            };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
                                   ex is ArgumentException or InvalidOperationException or IOException or InvalidDataException or TimeoutException or JsonException or OperationCanceledException)
        {
            var message = ex is OperationCanceledException or TimeoutException or IOException
                ? "The FM27 interface did not respond. Check that the game is running."
                : ex.Message;
            return Reply(new { ok = false, error = message }, error: true);
        }
        finally { _gate.Release(); }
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

    private async Task<(JsonElement, bool)> ReadOrStageAsync(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        if (name == "control_match_flow" && _autonomy.AutoCheckpointBeforeMatch &&
            arguments.TryGetProperty("action", out var actProp) && actProp.ValueKind == JsonValueKind.String &&
            actProp.GetString() is "submit_team" or "kick_off")
        {
            await TryAutoCheckpointAsync(cancellationToken);
        }

        var invocation = await GameToolCatalog.ExecuteAsync(game, name, arguments, cancellationToken);
        if (invocation.Proposal is not { } proposal)
        {
            var data = invocation.Data!.Value;
            return (data, data.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False);
        }

        var entry = new ProposalRecord(proposal, name, arguments.Clone(), PreviewKey(invocation));
        _proposals.Add(proposal.ProposalId, entry);

        if (_autonomy.Policy == "full_auto")
        {
            return await AutoConfirmAsync(entry, cancellationToken);
        }

        return Show(entry);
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
        entry.Result = new ActionExecutionResult
        {
            ProposalId = entry.Proposal.ProposalId,
            OverallStatus = VerificationStatus.Unverified,
            Summary = "Auto-confirm submission in progress."
        };
        try
        {
            var result = await _engine.ConfirmAndApplyAsync(entry.Proposal, gameStopping);
            entry.Result = result with { ReadbackSnapshot = null };
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or OperationCanceledException)
        {
            // Leave receipt for readback.
        }
        return Show(entry);
    }

    private async Task<(JsonElement, bool)> ConfirmAsync(JsonElement arguments, CancellationToken requestToken)
    {
        CheckKeys(arguments, "proposal_id", "preview_version");
        var entry = Find(arguments);
        if (!arguments.TryGetProperty("preview_version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var parsed) || parsed != PreviewVersion)
            throw new ArgumentException("Use the preview_version displayed with this proposal.");
        if (entry.Result is not null) return Show(entry);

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

        requestToken.ThrowIfCancellationRequested();
        // Record the uncertain receipt before submitting. A client disconnect after this point must not
        // cancel the receipt or turn a retry into a second submission.
        entry.Result = new ActionExecutionResult
        {
            ProposalId = entry.Proposal.ProposalId,
            OverallStatus = VerificationStatus.Unverified,
            Summary = "Submission outcome is uncertain. Use get_proposal_status to read back the action."
        };
        try
        {
            var result = await _engine.ConfirmAndApplyAsync(entry.Proposal, gameStopping);
            entry.Result = result with { ReadbackSnapshot = null };
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or OperationCanceledException)
        {
            // An event could already have reached FM27. Leave the receipt available for readback.
        }
        return Show(entry);
    }

    private async Task<(JsonElement, bool)> ReadbackAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        CheckKeys(arguments, "proposal_id");
        var entry = Find(arguments);
        if (entry.Result?.OverallStatus is VerificationStatus.PendingInGame or VerificationStatus.Unverified)
        {
            var previous = entry.Result;
            var result = await _engine.RecheckUnverifiedAsync(entry.Proposal, cancellationToken);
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
        return Show(entry);
    }

    private ProposalRecord Find(JsonElement arguments)
    {
        if (!arguments.TryGetProperty("proposal_id", out var id) || id.ValueKind != JsonValueKind.String ||
            !_proposals.TryGetValue(id.GetString()!, out var entry))
            throw new ArgumentException("Unknown proposal in this FM27 session.");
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
        return JsonSerializer.Serialize(new
        {
            proposal.SaveBranchKey, proposal.ExpectedMatchFingerprint, snapshot.CurrentDate,
            tacticSlot = proposal.Category == "PreMatch" ? snapshot.Tactic.ActiveSlot : 0,
            tacticCount = snapshot.Tactic.TacticCount,
            tacticSlots = snapshot.Tactic.TacticSlots.Select(s => new { s.Slot, s.Name, s.Valid, s.Active }),
            steps = proposal.Steps.Select(step => new { step.Kind, step.TargetPlayerId, step.Parameters, step.Diff })
        }, Json);
    }

    private static (JsonElement, bool) Show(ProposalRecord entry)
    {
        if (entry.Result is not { } result)
        {
            return Reply(new { ok = true, entry.Proposal.ProposalId, previewVersion = PreviewVersion,
                status = VerificationStatus.PendingConfirmation.ToString(), entry.Proposal.Title, entry.Proposal.SaveBranchKey,
                steps = entry.Proposal.Steps.Select(step => new { kind = step.Kind.ToString(), step.Diff }),
                warnings = entry.Proposal.PreApplyWarnings });
        }

        var successful = result.OverallStatus is VerificationStatus.Applied or VerificationStatus.PendingInGame or VerificationStatus.Cancelled;
        return Reply(new { ok = successful, result.ProposalId, status = result.OverallStatus.ToString(), result.Summary,
            result.StaleReason, result.RequiresRefreshAndRegenerate, entry.Proposal.SaveBranchKey,
            steps = result.StepOutcomes.Select(step => new { step.StepId, step.Title, status = step.Status.ToString(),
                step.Message, step.ReadbackBefore, step.ReadbackAfter, step.SubmittedToGame }) }, error: !successful);
    }

    private static ActionExecutionResult Stale(ProposalRecord entry, string reason) => new()
    {
        ProposalId = entry.Proposal.ProposalId,
        OverallStatus = VerificationStatus.Stale,
        Summary = reason,
        RequiresRefreshAndRegenerate = true
    };

    private static (JsonElement, bool) Reply(object payload, bool error = false) => (JsonSerializer.SerializeToElement(payload, Json), error);

    private sealed record ProposalRecord(ActionProposal Proposal, string Name, JsonElement Arguments, string PreviewKey)
    {
        public ActionExecutionResult? Result { get; set; }
    }
}
