using System.Diagnostics;
using System.Text.Json;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Actions;

/// <summary>
/// Enforces player confirmation, save-branch checks, live match staleness checks,
/// conflict/eligibility guards, partial-apply stopping, and unverified readback protection.
/// </summary>
public sealed class ActionExecutionEngine
{
    private readonly IGameGateway _gateway;
    private readonly Dictionary<string, ActionStep> _unverifiedToggleSteps = new(StringComparer.OrdinalIgnoreCase);

    public ActionExecutionEngine(IGameGateway gateway)
    {
        _gateway = gateway;
    }

    public async Task<ActionExecutionResult> ConfirmAndApplyAsync(
        ActionProposal proposal,
        CancellationToken cancellationToken = default,
        bool includeReadbackSnapshot = true,
        Action<string, long>? observeTiming = null)
    {
        var validationTimer = Stopwatch.StartNew();
        var live = proposal.Steps.Count == 1 && proposal.Steps[0].Kind == AssistantActionKind.ApplyPreMatchLineupSlot &&
                   proposal.Steps[0].TargetPlayerId is > 0 and { } lineupPlayerId &&
                   int.TryParse(proposal.Steps[0].Parameters.GetValueOrDefault("slotIndex"), out var lineupSlot)
            ? await _gateway.CaptureLineupSnapshotAsync(lineupPlayerId, lineupSlot, cancellationToken)
            : !includeReadbackSnapshot && proposal.Steps.Count > 0 && proposal.Steps.All(IsLiveLineupAction)
                ? await _gateway.CaptureViewAsync(SnapshotView.Tactics, cancellationToken)
                : await _gateway.CaptureSnapshotAsync(cancellationToken);
        observeTiming?.Invoke("validation", validationTimer.ElapsedMilliseconds);

        // 1. Save-branch isolation check.
        if (!live.Save.IsLoaded)
        {
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId,
                OverallStatus = VerificationStatus.Rejected,
                Summary = "当前未加载存档，已拒绝应用任何修改。",
                ReadbackSnapshot = live
            };
        }

        if (!string.IsNullOrWhiteSpace(proposal.SaveBranchKey) &&
            !string.Equals(proposal.SaveBranchKey, live.Save.SaveBranchKey, StringComparison.OrdinalIgnoreCase))
        {
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId,
                OverallStatus = VerificationStatus.Stale,
                RequiresRefreshAndRegenerate = true,
                StaleReason = $"提案属于存档分支 {proposal.SaveBranchKey}，当前存档为 {live.Save.SaveBranchKey}。",
                Summary = "检测到已切换存档分支，请刷新上下文后重新生成建议。",
                ReadbackSnapshot = live
            };
        }

        // 2. Live match stale-state guard (score, period, lineup, or screen changed).
        var requiresMatch = proposal.Steps.Any(s => s.RequiresDuringMatch);
        var requiresOutsideMatch = proposal.Steps.Any(s => s.RequiresOutsideMatch);

        if (requiresMatch && !live.Match.IsDuringMatch)
        {
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId,
                OverallStatus = VerificationStatus.Stale,
                RequiresRefreshAndRegenerate = true,
                StaleReason = "比赛已结束或已离开比赛界面。",
                Summary = "当前不在进行中的比赛，原临场建议已失效，请重新生成。",
                ReadbackSnapshot = live
            };
        }

        if (requiresOutsideMatch && live.Match.IsDuringMatch)
        {
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId,
                OverallStatus = VerificationStatus.Rejected,
                Summary = "比赛进行中不支持直接应用赛前或周训练修改，请在赛前/赛后页面操作。",
                ReadbackSnapshot = live
            };
        }

        if (proposal.Steps.Any(s => s.Kind == AssistantActionKind.MakeMatchSubstitution) &&
            string.IsNullOrWhiteSpace(proposal.ExpectedMatchFingerprint))
        {
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId,
                OverallStatus = VerificationStatus.Rejected,
                Summary = "临场换人需要从当前比赛阵容生成提案。",
                ReadbackSnapshot = live
            };
        }

        if (requiresMatch && !string.IsNullOrWhiteSpace(proposal.ExpectedMatchFingerprint) &&
            !string.Equals(proposal.ExpectedMatchFingerprint, live.Match.StateFingerprint, StringComparison.Ordinal))
        {
            var reason = DescribeMatchDrift(proposal, live.Match);
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId,
                OverallStatus = VerificationStatus.Stale,
                RequiresRefreshAndRegenerate = true,
                StaleReason = reason,
                Summary = $"比赛状态已变化（{reason}），未执行原操作，请先刷新并重新生成建议。",
                ReadbackSnapshot = live
            };
        }

        if (!live.CanApplyWrites)
        {
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId,
                OverallStatus = VerificationStatus.Rejected,
                Summary = "游戏当前处于处理/保存或只读状态，暂不可写入，请稍后重试。",
                ReadbackSnapshot = live
            };
        }

        // 3. Domain pre-apply checks (player eligibility, training double-gameweek conflicts, tweak availability).
        MatchDayFlowSnapshot? matchFlow = null;
        if (proposal.Steps.Any(s => s.Kind == AssistantActionKind.MakeMatchSubstitution) &&
            live.Match.IsDuringMatch && !live.Match.HasLiveLineupReadback)
        {
            // Only read the match-day flow when the substitution would otherwise be rejected without a reason.
            matchFlow = await _gateway.QueryMatchDayFlowAsync(cancellationToken);
        }

        var preCheckError = ValidateStepsAgainstLiveState(proposal.Steps, live, matchFlow);
        if (preCheckError is not null)
        {
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId,
                OverallStatus = VerificationStatus.Rejected,
                Summary = preCheckError,
                ReadbackSnapshot = live
            };
        }

        // 4. Execute sequentially; on failure or unverified status, STOP remaining steps and read back.
        var outcomes = new List<StepExecutionOutcome>();
        var current = live;
        var hadAnySuccess = false;

        for (var index = 0; index < proposal.Steps.Count; index++)
        {
            var step = proposal.Steps[index];
            var stepKey = $"{proposal.ProposalId}:{step.StepId}";

            // Prevent blind double-submit on an unverified toggle action: read back first!
            if (step.IsToggleAction && _unverifiedToggleSteps.ContainsKey(stepKey))
            {
                var recheck = await _gateway.ReadbackStepAsync(step, current, cancellationToken);
                outcomes.Add(new StepExecutionOutcome
                {
                    StepId = step.StepId,
                    Title = step.Title,
                    Status = recheck.ObservedStatus,
                    Message = $"先回读原动作状态以避免重复翻转开关：{recheck.Message}",
                    ReadbackBefore = recheck.ReadbackBefore,
                    ReadbackAfter = recheck.ReadbackAfter,
                    SubmittedToGame = false
                });

                if (recheck.ObservedStatus is VerificationStatus.Applied or VerificationStatus.PendingInGame)
                {
                    _unverifiedToggleSteps.Remove(stepKey);
                    hadAnySuccess = true;
                    if (NeedsFreshSnapshotBeforeNextStep(proposal, index))
                        current = await _gateway.CaptureSnapshotAsync(cancellationToken);
                    continue;
                }

                var afterRecheck = await _gateway.CaptureSnapshotAsync(cancellationToken);
                return new ActionExecutionResult
                {
                    ProposalId = proposal.ProposalId,
                    OverallStatus = VerificationStatus.Unverified,
                    Summary = $"原切换动作仍无法确认（{recheck.Message}），已阻止重复提交，请在游戏中核对后再操作。",
                    StepOutcomes = outcomes,
                    ReadbackSnapshot = afterRecheck
                };
            }

            var stepTimer = Stopwatch.StartNew();
            var applyResult = ActionReceiptRules.NormalizeSubmission(await _gateway.ExecuteStepAsync(step, current, cancellationToken));
            observeTiming?.Invoke("rpc", stepTimer.ElapsedMilliseconds);
            if (applyResult.NativeSubmitMs is { } submitMs) observeTiming?.Invoke("submit", submitMs);
            if (applyResult.NativeReadbackMs is { } readbackMs) observeTiming?.Invoke("readback", readbackMs);
            if (applyResult.MainThreadQueueMs is { } queueMs) observeTiming?.Invoke("mainQueue", queueMs);
            if (applyResult.MainThreadWorkMs is { } workMs) observeTiming?.Invoke("mainWork", workMs);
            var outcome = ActionReceiptRules.Observe(step, applyResult);
            outcomes.Add(outcome);

            // A lineup swap may fill a later bench slot, or a player's training may already match.
            // Only independently verified targets may advance without a fresh submission.
            // Live changes staged for the next stoppage can still be grouped by the match engine.
            if (index + 1 < proposal.Steps.Count &&
                (outcome.Status == VerificationStatus.Applied && !outcome.SubmittedToGame &&
                    !VerifiedExistingTarget(proposal.Steps, step, applyResult) ||
                 outcome.Status == VerificationStatus.PendingInGame && !IsLiveLineupAction(step)))
            {
                return new ActionExecutionResult
                {
                    ProposalId = proposal.ProposalId, OverallStatus = VerificationStatus.PartialStopped,
                    Summary = $"在「{step.Title}」停止，后续 {proposal.Steps.Count - outcomes.Count} 项尚未执行。{outcome.Message}",
                    StepOutcomes = outcomes,
                    ReadbackSnapshot = includeReadbackSnapshot ? await _gateway.CaptureSnapshotAsync(cancellationToken) : null
                };
            }

            if (applyResult.ObservedStatus is VerificationStatus.Applied or VerificationStatus.PendingInGame)
            {
                hadAnySuccess = true;
                _unverifiedToggleSteps.Remove(stepKey);
                // Only the next in-match step needs a fresh live snapshot (its StateFingerprint must stay current);
                // outside-match steps do not need the redundant full capture between steps.
                if (NeedsFreshSnapshotBeforeNextStep(proposal, index))
                    current = await _gateway.CaptureSnapshotAsync(cancellationToken);
                continue;
            }

            if (applyResult.ObservedStatus == VerificationStatus.Unverified && step.IsToggleAction && applyResult.Submitted)
            {
                _unverifiedToggleSteps[stepKey] = step;
            }

            // Partial-apply halt: stop remaining steps immediately, read back actual state, and report!
            var readbackOnStop = includeReadbackSnapshot
                ? await _gateway.CaptureSnapshotAsync(cancellationToken)
                : null;
            var overall = hadAnySuccess
                ? VerificationStatus.PartialStopped
                : applyResult.ObservedStatus switch
                {
                    VerificationStatus.Unverified => VerificationStatus.Unverified,
                    VerificationStatus.Stale => VerificationStatus.Stale,
                    VerificationStatus.Rejected => VerificationStatus.Rejected,
                    _ => VerificationStatus.Failed
                };

            var summary = overall switch
            {
                VerificationStatus.PartialStopped =>
                    $"已核实 {outcomes.Count(o => o.Status == VerificationStatus.Applied)}/{proposal.Steps.Count} 项，在「{step.Title}」停止。{applyResult.Message}",
                VerificationStatus.Unverified when !applyResult.Submitted &&
                    step.Kind == AssistantActionKind.ManageContractOffer &&
                    step.Parameters.GetValueOrDefault("operation") == "submit_offer" =>
                    $"「{step.Title}」未核实，未提交报价。{applyResult.Message}",
                VerificationStatus.Unverified when !applyResult.Submitted =>
                    $"「{step.Title}」未提交，已停止后续操作。{applyResult.Message}",
                VerificationStatus.Unverified =>
                    $"「{step.Title}」已提交但暂无法确认生效状态（{applyResult.Message}），已停止后续操作并在重试前优先回读。",
                VerificationStatus.Stale =>
                    $"「{step.Title}」的游戏状态已变化（{applyResult.Message}），请重新生成提案。",
                VerificationStatus.Rejected when step.Kind is AssistantActionKind.InitializeTacticAndLineup
                    or AssistantActionKind.ManagePlayerTransferStatus or AssistantActionKind.ManageContractOffer =>
                    $"「{step.Title}」已拒绝。{applyResult.Message}",
                _ =>
                    $"应用「{step.Title}」失败：{applyResult.Message}"
            };

            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId,
                OverallStatus = overall,
                Summary = summary,
                RequiresRefreshAndRegenerate = overall == VerificationStatus.Stale,
                StaleReason = overall == VerificationStatus.Stale ? applyResult.Message : null,
                StepOutcomes = outcomes,
                ReadbackSnapshot = readbackOnStop
            };
        }

        var finalSnapshot = includeReadbackSnapshot
            ? await _gateway.CaptureSnapshotAsync(cancellationToken)
            : null;
        var finalStatus = outcomes.All(o => o.Status == VerificationStatus.Applied)
            ? VerificationStatus.Applied
            : outcomes.Any(o => o.Status == VerificationStatus.PendingInGame)
                ? VerificationStatus.PendingInGame
                : VerificationStatus.Unverified;

        var staffTalk = outcomes.Count == 1 && StaffNegotiationRules.IsStaffContract(proposal.Steps[0]);
        var finalSummary = staffTalk ? outcomes[0].Message : finalStatus switch
        {
            VerificationStatus.Applied => $"已全部应用并回读确认（共 {outcomes.Count} 项）。",
            VerificationStatus.PendingInGame => $"已提交，游戏仍在等待处理。{outcomes.First(o => o.Status == VerificationStatus.PendingInGame).Message}",
            _ => $"动作已处理，但部分结果暂无法确认，请核对游戏界面。"
        };

        return new ActionExecutionResult
        {
            ProposalId = proposal.ProposalId,
            OverallStatus = finalStatus,
            Summary = finalSummary,
            StepOutcomes = outcomes,
            ReadbackSnapshot = finalSnapshot
        };
    }

    /// <summary>
    /// True only when the readback of <paramref name="step"/> reads values out of the full snapshot. Every other
    /// step reads its own state straight from the game (tactic instructions, set pieces, training week styles,
    /// inbox and dialog answers, ...), so a light header is enough and the ~20s full capture would only stall
    /// get_proposal_status.
    /// </summary>
    public static bool NeedsFullSnapshotForReadback(ActionStep step) =>
        step.RequiresDuringMatch || step.Kind is AssistantActionKind.ToggleTeamTacticalTweak
            or AssistantActionKind.TogglePlayerTacticalTweak
            or AssistantActionKind.MakeMatchSubstitution
            or AssistantActionKind.ApplyPreMatchLineupSlot
            or AssistantActionKind.ApplyPreMatchRole
            or AssistantActionKind.ApplyTeamTrainingSession
            or AssistantActionKind.ApplyTeamTrainingIntensity
            or AssistantActionKind.ApplyIndividualTraining
            or AssistantActionKind.ClearIndividualTraining;

    private static bool VerifiedExistingTarget(IReadOnlyList<ActionStep> steps, ActionStep step, GameActionApplyResult result)
    {
        if (result.AlreadyConfigured != true || result.Submitted || result.ObservedStatus != VerificationStatus.Applied ||
            steps.Any(s => string.IsNullOrWhiteSpace(s.StepId) || s.Parameters.ContainsKey("bindingPath")) ||
            steps.Select(s => s.StepId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != steps.Count ||
            result.ReadbackUnsupported || result.FlowStateNeedsRefresh || result.Verification is not (null or "applied") ||
            !string.IsNullOrWhiteSpace(result.StopReason) || !string.IsNullOrWhiteSpace(result.NextAction) ||
            string.IsNullOrWhiteSpace(result.ReadbackAfter) || result.Evidence is not { ValueKind: JsonValueKind.Object } evidence ||
            evidence.EnumerateObject().GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() != 1))
            return false;

        if (step.Kind is AssistantActionKind.ApplyIndividualTraining or AssistantActionKind.ClearIndividualTraining)
            return result.ReadbackBefore == result.ReadbackAfter &&
                   IndividualTrainingRules.VerifiedExistingBatchTarget(steps, step, evidence, result.ReadbackAfter);
        if (step.Kind is AssistantActionKind.ManageSetPieceTakers or AssistantActionKind.ManagePenalties
            or AssistantActionKind.ManageCoachAssignments)
            return ExistingSetPieceOrCoach.CanContinue(steps, step, result);
        if (step.Kind != AssistantActionKind.ApplyPreMatchLineupSlot)
            return ExistingSettings.CanContinue(steps, step, result, evidence);

        bool Matches(string key, int expected) =>
            evidence.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var actual) && actual == expected;

        // A later change to the same slot or player could undo the verified selection.
        var slots = new HashSet<int>();
        var players = new HashSet<int>();
        var confirmed = false;
        foreach (var pick in steps)
        {
            if (pick.Kind != AssistantActionKind.ApplyPreMatchLineupSlot || !pick.RequiresOutsideMatch || pick.RequiresDuringMatch ||
                pick.TargetPlayerId is not (> 0 and { } id) || !players.Add(id) ||
                string.IsNullOrWhiteSpace(pick.Parameters.GetValueOrDefault("playerName")) ||
                !int.TryParse(pick.Parameters.GetValueOrDefault("slotIndex"), out var slot) ||
                slot is < 0 or >= PreMatchSelection.SlotCount || !slots.Add(slot))
                return false;
            if (pick == step)
                confirmed = Matches("slotIndex", slot) && Matches("requestedPlayerId", id) && Matches("observedPlayerId", id);
        }
        return confirmed;
    }

    internal static bool IsLiveLineupAction(ActionStep step) => step.RequiresDuringMatch &&
        step.Kind is AssistantActionKind.MakeMatchSubstitution or AssistantActionKind.ToggleTeamTacticalTweak
            or AssistantActionKind.TogglePlayerTacticalTweak;

    public async Task<ActionExecutionResult> RecheckUnverifiedAsync(
        ActionProposal proposal,
        CancellationToken cancellationToken = default,
        IReadOnlyList<StepExecutionOutcome>? previousOutcomes = null,
        VerificationStatus? previousStatus = null)
    {
        // Only steps that were actually submitted and are still unconfirmed need another readback. Steps that
        // already confirmed as Applied keep their previous outcome, and steps that were never submitted (because
        // the batch stopped earlier) must not be read back at all.
        bool NeedsRecheck(ActionStep step)
        {
            if (previousOutcomes is null || previousOutcomes.Count == 0) return true;
            var prior = previousOutcomes.FirstOrDefault(outcome => outcome.StepId == step.StepId);
            return prior is { SubmittedToGame: true, ReadbackUnsupported: false } &&
                   prior.Status is VerificationStatus.Unverified or VerificationStatus.PendingInGame;
        }

        var stepsToRecheck = proposal.Steps.Where(NeedsRecheck).ToList();
        var useFullSnapshot = proposal.Steps.Any(s => s.RequiresDuringMatch) ||
                              stepsToRecheck.Any(NeedsFullSnapshotForReadback);
        var current = stepsToRecheck.Count > 0 && stepsToRecheck.All(IsLiveLineupAction)
            ? await _gateway.CaptureMatchReadbackContextAsync(cancellationToken)
            : useFullSnapshot
                ? await _gateway.CaptureSnapshotAsync(cancellationToken)
                : await _gateway.CaptureLightHeaderAsync(cancellationToken);
        var matchId = proposal.ExpectedMatchFingerprint?.Split('|', 2)[0];
        if ((proposal.SaveBranchKey.Length > 0 && proposal.SaveBranchKey != current.Save.SaveBranchKey) ||
            (proposal.Steps.Any(s => s.RequiresDuringMatch) && (!current.Match.IsDuringMatch ||
                (!string.IsNullOrEmpty(matchId) && !current.Match.MatchId.Equals(matchId, StringComparison.OrdinalIgnoreCase)))))
        {
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId, OverallStatus = VerificationStatus.Stale,
                Summary = "存档或比赛已变化，无法回读原提案。", ReadbackSnapshot = current,
                RequiresRefreshAndRegenerate = true
            };
        }
        var outcomes = new List<StepExecutionOutcome>();

        foreach (var step in proposal.Steps)
        {
            var prior = previousOutcomes?.FirstOrDefault(outcome => outcome.StepId == step.StepId);
            if (!NeedsRecheck(step))
            {
                // Confirmed steps keep their previous outcome; steps that were never submitted stay out entirely.
                if (prior is not null) outcomes.Add(prior);
                continue;
            }

            var rb = await _gateway.ReadbackStepAsync(step, current, cancellationToken);
            // A generic page-refresh hint is not a new observation. Keep the actual submission
            // and native evidence, including partial work, without upgrading its status.
            var missingEditorValue = step.Kind is AssistantActionKind.ApplyIgeEdit or AssistantActionKind.ApplyIgeQuickAction &&
                !string.IsNullOrEmpty(prior?.ReadbackAfter) && string.IsNullOrEmpty(rb.ReadbackAfter);
            if (prior is { Status: VerificationStatus.Unverified } &&
                rb.ObservedStatus == VerificationStatus.Unverified && !rb.ReadbackUnsupported && missingEditorValue)
            {
                outcomes.Add(prior);
                continue;
            }
            var stepKey = $"{proposal.ProposalId}:{step.StepId}";
            if (!rb.ReadbackUnsupported && rb.ObservedStatus is VerificationStatus.Applied or VerificationStatus.PendingInGame)
            {
                _unverifiedToggleSteps.Remove(stepKey);
            }

            outcomes.Add(ActionReceiptRules.Observe(step, rb, prior, readOnly: true));
        }

        var allStepsExecuted = outcomes.Count == proposal.Steps.Count;
        var confirmed = outcomes.Count(o => o.Status == VerificationStatus.Applied);
        var allConfirmed = allStepsExecuted && confirmed > 0 && confirmed == outcomes.Count;
        var allAccepted = outcomes.Count > 0 &&
                          outcomes.All(o => o.Status is VerificationStatus.Applied or VerificationStatus.PendingInGame);
        var status = allConfirmed ? VerificationStatus.Applied
            : previousStatus == VerificationStatus.PartialStopped || (!allStepsExecuted && allAccepted)
                ? VerificationStatus.PartialStopped
            : outcomes.Count == 1 ? outcomes[0].Status
            : allAccepted ? VerificationStatus.PendingInGame : VerificationStatus.Unverified;

        // Staff actions confirm a specific stage, not employment. A refusal may appear only on recheck.
        var staffTalk = proposal.Steps.Count == 1 && outcomes.Count == 1 &&
                        StaffNegotiationRules.IsStaffContract(proposal.Steps[0]);
        var summary = staffTalk || outcomes.Count == 1 && outcomes[0].ReadbackUnsupported &&
            status != VerificationStatus.PartialStopped ? outcomes[0].Message : status switch
        {
            VerificationStatus.Applied => $"回读完成，当前状态：Applied（已确认 {confirmed}/{proposal.Steps.Count} 项）。",
            VerificationStatus.PartialStopped =>
                $"批次仍已停止。已确认 {confirmed}/{proposal.Steps.Count} 项生效，" +
                $"{outcomes.Count - confirmed} 项未确认或未成功，{proposal.Steps.Count - outcomes.Count} 项此前未执行。请逐项核对，勿重发整批。",
            _ => $"回读完成，当前状态：{status}。"
        };

        return new ActionExecutionResult
        {
            ProposalId = proposal.ProposalId,
            OverallStatus = status,
            Summary = summary,
            StepOutcomes = outcomes,
            ReadbackSnapshot = current
        };
    }

    /// <summary>
    /// True when the step after <paramref name="index"/> needs a fresh full snapshot: an in-match step compares the
    /// live match fingerprint, so it must not run against the snapshot taken before the previous step. Outside-match
    /// steps do not need the redundant inter-step capture.
    /// </summary>
    private static bool NeedsFreshSnapshotBeforeNextStep(ActionProposal proposal, int index) =>
        index < proposal.Steps.Count - 1 && proposal.Steps[index + 1].RequiresDuringMatch;

    internal static string? ValidateStepsAgainstLiveState(
        IReadOnlyList<ActionStep> steps, GameSnapshot live, MatchDayFlowSnapshot? matchFlow = null)
    {
        var trainingSteps = steps.Where(s => s.Kind == AssistantActionKind.ApplyTeamTrainingSession).ToList();
        if (trainingSteps.Count > 0)
        {
            var conflict = TrainingRotationAnalyzer.CheckScheduleConflicts(live.Training, trainingSteps);
            if (conflict.HasConflict)
            {
                return $"训练课表冲突，已阻止写入：{string.Join("；", conflict.Conflicts)}";
            }
        }

        foreach (var step in steps)
        {
            if (step.Kind == AssistantActionKind.MakeMatchSubstitution)
            {
                if (!step.RequiresDuringMatch || !live.Match.IsDuringMatch || string.IsNullOrWhiteSpace(live.Match.MatchId))
                    return "FM27 未核对剩余换人次数、下场槽位或可登场的替补（当前不在进行中的比赛）。";
                if (!live.Match.HasLiveLineupReadback)
                    return DescribeMissingLineupReadback(live.Match, matchFlow);
                if (!(live.Match.CanMakeSubstitution ?? (live.Match.SubsRemaining is > 0)) ||
                    step.TargetPlayerId is not > 0 ||
                    !int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var substitutionSlot) || substitutionSlot is < 0 or > 10 ||
                    !int.TryParse(step.Parameters.GetValueOrDefault("offPlayerId"), out var offId) ||
                    offId <= 0 || offId == step.TargetPlayerId ||
                    MatchInjuryRules.SubstitutionTargetName(live.Match, substitutionSlot, offId) is null ||
                    MatchBench.EligibleIncoming(live.Match, step.TargetPlayerId.Value) is null)
                {
                    return "FM27 未核对剩余换人次数、下场槽位或可登场的替补。";
                }
            }

            if (step.Kind is AssistantActionKind.ApplyPreMatchLineupSlot or AssistantActionKind.MakeMatchSubstitution
                && step.TargetPlayerId is { } pid)
            {
                var player = live.Squad.FirstOrDefault(p => p.PlayerId == pid)
                    ?? live.Match.Bench.FirstOrDefault(p => p.PlayerId == pid);

                if (player is null && step.Kind == AssistantActionKind.ApplyPreMatchLineupSlot)
                    return $"当前阵容未能核对球员 #{pid}。";

                if (player is not null)
                {
                    if (step.Kind == AssistantActionKind.ApplyPreMatchLineupSlot &&
                        step.Parameters.TryGetValue("playerName", out var expectedName) &&
                        !PreMatchSelection.MatchesName(player, expectedName))
                        return $"排阵前复核失败，#{pid} 当前为 {player.Name}，请重新读取 get_squad。";
                    if (player.IsInjured)
                    {
                        return $"球员 {player.Name} 当前受伤，无法设为首发或替补登场。";
                    }

                    if (player.IsSuspended || player.IsIneligible)
                    {
                        return $"球员 {player.Name} 停赛或无参赛资格（{player.EligibilityNote ?? "不可出场"}），已阻止排阵。";
                    }
                }
            }

            if (step.Kind == AssistantActionKind.ToggleTeamTacticalTweak)
            {
                var tweakId = step.Parameters.GetValueOrDefault("tweakId", string.Empty);
                var turnOff = string.Equals(step.Parameters.GetValueOrDefault("turnOff", "false"), "true", StringComparison.OrdinalIgnoreCase);
                if (string.IsNullOrWhiteSpace(tweakId))
                {
                    return "缺少 TacticalTweak 标识（tweakId）。";
                }

                if (live.Match.AvailableTeamTweaks.Count > 0 &&
                    !live.Match.AvailableTeamTweaks.Any(t => string.Equals(t.TweakId, tweakId, StringComparison.OrdinalIgnoreCase)))
                {
                    return $"当前比赛界面未提供微调项 {tweakId}。";
                }

                var isCurrentlyActive = live.Match.ActiveTeamTweaks.Any(a => string.Equals(a, tweakId, StringComparison.OrdinalIgnoreCase));
                var isPendingRemove = live.Match.PendingTeamTweaks.Any(p =>
                    string.Equals(p.TweakId, tweakId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(p.Operation, "Remove", StringComparison.OrdinalIgnoreCase));

                if (turnOff && !isCurrentlyActive && !live.Match.PendingTeamTweaks.Any(p =>
                        string.Equals(p.TweakId, tweakId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(p.Operation, "Apply", StringComparison.OrdinalIgnoreCase)))
                {
                    return $"微调项 {tweakId} 当前并未启用，无需取消。";
                }

                if (turnOff && isPendingRemove)
                {
                    return $"微调项 {tweakId} 已处于待取消状态，无需重复提交。";
                }
            }

            if (step.Kind == AssistantActionKind.TogglePlayerTacticalTweak)
            {
                var match = live.Match;
                if (!match.IsDuringMatch || !match.HasLiveLineupReadback || string.IsNullOrWhiteSpace(match.MatchId))
                {
                    return "请回到比赛画面，等待助教读到当前场上阵容后再应用个人微调。";
                }

                if (!int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var slot) || slot is < 0 or > 10)
                {
                    return "个人微调需要有效的场上槽位（0–10）。";
                }

                var player = match.KickoffLineup.FirstOrDefault(p => p.SelectionSlotIndex == slot);
                if (player is null || player.HasRedCard || step.TargetPlayerId is not > 0 || player.PlayerId != step.TargetPlayerId)
                {
                    return "个人微调目标球员已不在该场上槽位，请刷新后重新生成。";
                }

                var tweakId = step.Parameters.GetValueOrDefault("tweakId", string.Empty);
                if (!match.AvailablePlayerTweaks.Any(t => string.Equals(t.TweakId, tweakId, StringComparison.OrdinalIgnoreCase)))
                {
                    return $"当前比赛未提供个人微调项 {tweakId}。";
                }

                if (PlayerTweakState.Read(tweakId, player.PlayerId, match.ActivePlayerTweaks, match.PendingPlayerTweaks) is not { } state)
                    return "无法核对同类个人微调的目标球员，请刷新比赛阵容后再操作。";
                var turnOff = string.Equals(step.Parameters.GetValueOrDefault("turnOff"), "true", StringComparison.OrdinalIgnoreCase);
                if (turnOff != state.IsOn)
                {
                    return turnOff
                        ? $"个人微调 {tweakId} 已停用或正在取消。"
                        : $"个人微调 {tweakId} 已启用或待生效。";
                }
            }
        }

        return null;
    }

    internal static string DescribeMissingLineupReadback(MatchSnapshot match, MatchDayFlowSnapshot? flow)
    {
        var dialog = flow?.ActiveDialog is { IsOpen: true } open
            ? $"dialog='{open.Title}' (body={open.Body})"
            : "dialog=none";
        var panel = flow is null
            ? "panel=unknown"
            : $"panel={(flow.IsPanelOpen ? flow.PanelKind : "None")} (panelCloseAvailable={flow.PanelCloseAvailable})";

        var isHalfTime = match.Period.Contains("HalfTime", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(flow?.Phase, "HalfTime", StringComparison.OrdinalIgnoreCase);

        string guidance;
        if (flow?.ActiveDialog is { IsOpen: true })
        {
            guidance = "请先调用 respond_dialog 处理当前弹窗，再重新读取 get_live_match_state 后重试。";
        }
        else if (flow?.IsPanelOpen == true)
        {
            guidance = "请先调用 control_match_flow(action=\"close_panel\") 关闭战术面板，再重新读取 get_live_match_state 后重试。";
        }
        else if (isHalfTime)
        {
            guidance = "中场更衣室画面不挂载球场底栏阵容，无法在此直接执行底栏换人。请先完成中场讲话并调用 control_match_flow(action=\"proceed_stage\") 进入下半场，待下半场暂停且 get_live_match_state 返回 hasLiveLineupReadback=true 后再提交换人（请勿在中场画面重复重试）。";
        }
        else if (flow?.Readiness is "Loading" or "KickoffTransition")
        {
            guidance = "比赛正在开球/加载过渡中，请先调用 wait_for_state_change(until=\"match_ready\") 等待进入可操作比赛画面后再重试。";
        }
        else
        {
            guidance = "当前画面未挂载球场底栏阵容。请先检查 get_match_day_flow（若在过渡或讲话画面先推进至比赛暂停态），待 get_live_match_state 返回 hasLiveLineupReadback=true 后再提交换人。";
        }

        return $"当前比赛画面（{match.Period}，screen={match.ActiveMatchScreen}）既没有绑定阵容底栏也没有可见阵容条" +
               $"（lineupSource={match.LineupSource}，hasLiveLineupReadback=false）；当前 {dialog}，{panel}。{guidance}";
    }

    private static string DescribeMatchDrift(ActionProposal proposal, MatchSnapshot liveMatch)
    {
        var reasons = new List<string>();
        var currentScore = $"{liveMatch.HomeScore}-{liveMatch.AwayScore}";
        if (!string.IsNullOrWhiteSpace(proposal.ProposedAtScore) && proposal.ProposedAtScore != currentScore)
        {
            reasons.Add($"比分已由 {proposal.ProposedAtScore} 变为 {currentScore}");
        }

        if (proposal.ExpectedMatchFingerprint is { } expected)
        {
            if (!expected.Contains($"Screen:{liveMatch.ActiveMatchScreen}", StringComparison.Ordinal))
            {
                reasons.Add($"比赛操作页面已切换至 {liveMatch.ActiveMatchScreen}");
            }

            var currentLineupToken = $"Lineup:{string.Join(",", liveMatch.KickoffLineup.Select(p => p.PlayerId))}";
            if (!expected.Contains(currentLineupToken, StringComparison.Ordinal))
            {
                reasons.Add("场上阵容已发生变化");
            }
        }

        return reasons.Count > 0 ? string.Join("，", reasons) : "比赛关键状态已更新";
    }
}
