using System.Reflection;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Il2CppInterop.Runtime.InteropTypes;
using SI.Bindable;
using SI.Bindable.Events;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;
using DateTime = System.DateTime;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Executes confirmed FM27 game actions on the main thread and verifies the result by reading back live game state.
/// </summary>
internal static partial class GameActionExecutor
{
    private const int SettleDelayMs = 450;

    public static async Task<GameActionApplyResult> ExecuteAndVerifyAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken)
    {
        if (step.Kind != AssistantActionKind.RespondDialog &&
            await MainThreadDispatcher.RunAsync(() => NativeImmediateTransfer.Read(out _, out _) != null, cancellationToken))
            return new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.Rejected, Verification = "notApplied",
                Message = "Immediate transfer terms are already open. Read get_game_flow_state and review the dialog. Nothing submitted."
            };

        var result = step.Kind switch
        {
            AssistantActionKind.ToggleTeamTacticalTweak =>
                await ExecuteTeamTweakAsync(step, cancellationToken),
            AssistantActionKind.TogglePlayerTacticalTweak =>
                await ExecutePlayerTweakAsync(step, currentSnapshot, cancellationToken),
            AssistantActionKind.MakeMatchSubstitution =>
                await NativeMatchSubstitution.ApplyAsync(step, currentSnapshot, cancellationToken),
            AssistantActionKind.ApplyPreMatchLineupSlot =>
                await ExecutePreMatchLineupPickAsync(step, currentSnapshot, cancellationToken),
            AssistantActionKind.InitializeTacticAndLineup =>
                await ExecuteInitializeTacticAndLineupAsync(step, cancellationToken),
            AssistantActionKind.InitializeSetPieces =>
                await ExecuteInitializeSetPiecesAsync(step, cancellationToken),
            AssistantActionKind.ApplyIndividualTraining or AssistantActionKind.ClearIndividualTraining =>
                await ExecuteIndividualTrainingAsync(step, cancellationToken),
            AssistantActionKind.ApplyTeamTrainingIntensity =>
                await NativeTrainingIntensity.ApplyAsync(step, currentSnapshot.Save.SaveBranchKey, cancellationToken),
            AssistantActionKind.ApplyPreMatchRole when currentSnapshot.Match.IsDuringMatch =>
                await ExecuteMatchRoleAsync(step, currentSnapshot, true, cancellationToken),
            AssistantActionKind.ApplyPreMatchRole =>
                await ExecutePreMatchRoleAsync(step, currentSnapshot, cancellationToken),
            AssistantActionKind.ApplyTeamTrainingSession when !step.Parameters.ContainsKey("bindingPath") =>
                await ExecuteTeamTrainingAsync(step, currentSnapshot, cancellationToken),
            AssistantActionKind.SetTacticStyle or AssistantActionKind.SetTacticMentality =>
                await ExecuteTacticSettingAsync(step, cancellationToken),
            AssistantActionKind.ApplyPreMatchTeamInstruction =>
                await ExecuteTeamInstructionAsync(step, cancellationToken),
            AssistantActionKind.ApplyPlayerInstruction =>
                await ExecutePlayerInstructionAsync(step, cancellationToken),
            AssistantActionKind.SwitchTacticSlot =>
                await ExecuteSwitchTacticSlotAsync(step, cancellationToken),
            AssistantActionKind.CopyTacticSlot =>
                await ExecuteCopyTacticSlotAsync(step, cancellationToken),
            AssistantActionKind.ClearTacticSlot =>
                await ExecuteClearTacticSlotAsync(step, cancellationToken),
            AssistantActionKind.DeleteSavedTactic =>
                await ExecuteDeleteSavedTacticAsync(step, cancellationToken),
            AssistantActionKind.ApplySetPieceRoutine =>
                await ExecuteSetPieceRoutineAsync(step, cancellationToken),
            AssistantActionKind.ManageSetPieceTakers =>
                await ExecuteManageSetPieceTakersAsync(step, cancellationToken),
            AssistantActionKind.ManagePenalties =>
                await ExecuteManagePenaltiesAsync(step, cancellationToken),
            AssistantActionKind.ManageCaptains =>
                await ExecuteManageCaptainsAsync(step, cancellationToken),
            AssistantActionKind.SetTrainingWeekStyle =>
                await ExecuteSetTrainingWeekStyleAsync(step, cancellationToken),
            AssistantActionKind.ManageCoachAssignments =>
                await ExecuteManageCoachAssignmentsAsync(step, cancellationToken),
            AssistantActionKind.ManageMentoringGroups =>
                await ExecuteManageMentoringGroupsAsync(step, cancellationToken),
            AssistantActionKind.ManagePlayerTrait =>
                await ExecuteManagePlayerTraitAsync(step, cancellationToken),
            AssistantActionKind.ManageOppositionInstructions =>
                await ExecuteManageOppositionInstructionsAsync(step, cancellationToken),
            // v2.0.0 pure-MCP autonomous gameplay actions
            AssistantActionKind.AdvanceGame =>
                await NativeGameFlow.ExecuteAdvanceGameAsync(step, cancellationToken),
            AssistantActionKind.RespondDialog =>
                await NativeGameFlow.ExecuteRespondDialogAsync(step, cancellationToken, directTool: true),
            AssistantActionKind.RespondInboxMessage =>
                await NativeInboxAndTalk.ExecuteRespondInboxMessageAsync(step, cancellationToken),
            AssistantActionKind.RespondConversation =>
                await NativeInboxAndTalk.ExecuteRespondConversationAsync(step, currentSnapshot, cancellationToken),
            AssistantActionKind.ControlMatchFlow =>
                await NativeMatchDayFlow.ExecuteControlMatchFlowAsync(step, cancellationToken),
            AssistantActionKind.HandleDugoutAdvice =>
                await NativeMatchDayFlow.ExecuteHandleDugoutAdviceAsync(step, cancellationToken),
            AssistantActionKind.ResetMatchTweaks =>
                await NativeMatchDayFlow.ExecuteResetMatchTweaksAsync(step, cancellationToken),
            AssistantActionKind.ManageSquadRegistration =>
                await NativeClubAndTransfers.ExecuteManageSquadRegistrationAsync(step, cancellationToken),
            AssistantActionKind.ManageShirtNumbers =>
                await NativeClubAndTransfers.ExecuteManageShirtNumbersAsync(step, cancellationToken),
            AssistantActionKind.ManageSaveGame =>
                await NativeClubAndTransfers.ExecuteManageSaveGameAsync(step, cancellationToken),
            AssistantActionKind.RespondTransferOffer =>
                await NativeClubAndTransfers.ExecuteRespondTransferOfferAsync(step, cancellationToken),
            AssistantActionKind.SubmitTransferOrLoanBid =>
                await NativeClubAndTransfers.ExecuteRealTransferOrLoanBidAsync(step, cancellationToken),
            AssistantActionKind.ManagePlayerTransferStatus =>
                await NativeClubAndTransfers.ExecuteRealPlayerTransferStatusAsync(step, cancellationToken),
            AssistantActionKind.ManageContractOffer =>
                await NativeClubAndTransfers.ExecuteRealContractOfferAsync(step, cancellationToken),
            AssistantActionKind.ManageStaffResponsibility =>
                await NativeClubAndTransfers.ExecuteManageStaffResponsibilityAsync(step, cancellationToken),
            AssistantActionKind.ManageStaffAction =>
                await NativeClubAndTransfers.ExecuteRealStaffActionAsync(step, cancellationToken),
            AssistantActionKind.SubmitBoardRequest =>
                await NativeClubAndTransfers.ExecuteSubmitBoardRequestAsync(step, cancellationToken),
            AssistantActionKind.ManagePlayerInteraction =>
                await NativeClubAndTransfers.ExecuteManagePlayerInteractionAsync(step, cancellationToken),
            AssistantActionKind.ManageShortlistAndScouting =>
                await NativeClubAndTransfers.ExecuteManageShortlistAndScoutingAsync(step, cancellationToken),
            AssistantActionKind.MovePlayerSquad =>
                await NativeClubAndTransfers.ExecuteMovePlayerSquadAsync(step, cancellationToken),
            AssistantActionKind.ApplyIgeEdit =>
                await NativeIgeController.ExecuteIgeEditAsync(step, cancellationToken),
            AssistantActionKind.ApplyIgeQuickAction =>
                await NativeIgeController.ExecuteIgeQuickActionAsync(step, cancellationToken),
            AssistantActionKind.ApplyManagerCareerAction =>
                await NativeJobCentreController.ExecuteManagerCareerActionAsync(step, cancellationToken),
            AssistantActionKind.ApplyPreMatchTacticSlot or
            AssistantActionKind.ApplyTeamTrainingSession =>
                await ExecuteBoundPropertyOrDropdownAsync(step, cancellationToken),
            _ => new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = $"当前版本尚未直接绑定动作类型 {step.Kind}，请先在 FM27 对应页面中核对并操作。"
            }
        };

        var contract = step.Kind == AssistantActionKind.ManageContractOffer || StaffNegotiationRules.IsApproach(step);
        if (contract && result.Evidence is null)
            result = result with { Evidence = ActionReceiptEvidence.Contract(step) };

        // Avoid polling once we know there is no operation-specific passive reader.
        if (result.ObservedStatus is VerificationStatus.PendingInGame or VerificationStatus.Unverified &&
            (step.Kind is AssistantActionKind.ManageSquadRegistration or AssistantActionKind.SubmitTransferOrLoanBid
                or AssistantActionKind.ApplyManagerCareerAction or AssistantActionKind.RespondTransferOffer
                or AssistantActionKind.InitializeSetPieces or AssistantActionKind.InitializeTacticAndLineup ||
             contract && !StaffNegotiationRules.IsStaffContract(step)))
            return result with { ReadbackUnsupported = true };
        return result;
    }

    public static async Task<GameActionApplyResult> ReadbackAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken)
    {
        if (step.Kind == AssistantActionKind.ApplyIgeQuickAction &&
            step.Parameters.GetValueOrDefault("action") == "move_player_to_club" &&
            int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var playerId) &&
            step.Parameters.GetValueOrDefault("clubName") is { Length: > 0 } club)
            return await MainThreadDispatcher.RunAsync(() => NativeIgeController.ReadMoveOnMainThread(playerId, club.Trim()), cancellationToken);

        if (step.Kind == AssistantActionKind.ManagePlayerTransferStatus &&
            step.Parameters.GetValueOrDefault("operation") is "release_free" or "mutual_termination" &&
            step.TargetPlayerId is { } releaseId && step.Parameters.GetValueOrDefault("expectedCurrent") is { } expectedName)
            return await NativeClubAndTransfers.ReadReleaseStatusAsync(releaseId, expectedName.Trim(), cancellationToken);

        if (step.Kind == AssistantActionKind.MakeMatchSubstitution)
            return await MainThreadDispatcher.RunAsync(() => NativeMatchSubstitution.Readback(step, currentSnapshot), cancellationToken);

        if (step.Kind == AssistantActionKind.ToggleTeamTacticalTweak)
        {
            var tweakId = step.Parameters.GetValueOrDefault("tweakId", string.Empty);
            var turnOff = string.Equals(step.Parameters.GetValueOrDefault("turnOff", "false"), "true", StringComparison.OrdinalIgnoreCase);

            return await MainThreadDispatcher.RunAsync(() =>
            {
                var path = GameStateReader.FindMatchTacticPath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Unverified,
                        Message = "当前界面未找到比赛战术绑定节点，无法回读微调状态。"
                    };
                }

                return EvaluateTweakReadback(path, tweakId, turnOff, beforeSummary: null, submitted: false);
            }, cancellationToken);
        }

        if (step.Kind == AssistantActionKind.TogglePlayerTacticalTweak)
        {
            var tweakId = step.Parameters.GetValueOrDefault("tweakId", string.Empty);
            var turnOff = string.Equals(step.Parameters.GetValueOrDefault("turnOff", "false"), "true", StringComparison.OrdinalIgnoreCase);
            var slotIndex = int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var s) ? s : -1;

            return await MainThreadDispatcher.RunAsync(() =>
            {
                var path = GameStateReader.FindMatchTacticPath();
                if (string.IsNullOrWhiteSpace(path) || slotIndex is < 0 or > 10 || step.TargetPlayerId is not > 0)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Unverified,
                        Message = "当前界面未找到比赛战术绑定节点或球员槽位无效，无法回读个人微调状态。"
                    };
                }

                return EvaluatePlayerTweakReadback(path, tweakId, slotIndex, step.TargetPlayerId.Value,
                    turnOff, beforeSummary: null, submitted: false);
            }, cancellationToken);
        }

        if (step.Kind == AssistantActionKind.ApplyPreMatchLineupSlot)
        {
            var slot = int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var s) ? s : -1;
            var player = step.TargetPlayerId ?? (int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var p) ? p : -1);
            return await VerifyLineupSlotAsync(step, currentSnapshot, slot, player, submitted: false, cancellationToken);
        }

        if (step.Kind == AssistantActionKind.ApplyPreMatchRole && step.RequiresDuringMatch)
            return await ExecuteMatchRoleAsync(step, currentSnapshot, false, cancellationToken);

        if (step.Kind == AssistantActionKind.ApplyPreMatchRole)
        {
            return await MainThreadDispatcher.RunAsync(() =>
            {
                var slot = int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var s) ? s : -1;
                var phase = (step.Parameters.GetValueOrDefault("phase") ?? "ip").Trim().ToLowerInvariant();
                var wanted = (step.Parameters.GetValueOrDefault("role") ?? step.Parameters.GetValueOrDefault("value") ?? string.Empty).Trim();
                var snap = GameStateReader.CaptureOnMainThread();
                var found = snap.Tactic.Starters.FirstOrDefault(x => x.SlotIndex == slot);
                var actual = found is null ? null : phase == "oop" ? found.OutOfPossessionRole : found.InPossessionRole;
                var code = GameStateReader.ReadNativeRoleCode(slot, phase == "oop");
                var wantedMask = GameStateReader.TryResolveRoleMask(wanted, phase == "oop", out var resolvedMask)
                    ? resolvedMask
                    : 0UL;
                var matched = found?.PlayerId == step.TargetPlayerId && step.TargetPlayerId is > 0 &&
                    wantedMask > 0 && RoleCodeMatches(code, wantedMask);
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
                    Message = matched
                        ? $"回读确认槽位 {slot} {(phase == "oop" ? "无球" : "有球")}角色：{actual}。"
                        : $"回读槽位 {slot} 当前角色为 {actual ?? "未读到"}，尚未确认目标角色。",
                    ReadbackAfter = actual
                };
            }, cancellationToken);
        }

        if (step.Kind == AssistantActionKind.ApplyTeamTrainingSession && !step.Parameters.ContainsKey("bindingPath"))
        {
            var actual = currentSnapshot.Training.WeeklySchedule.FirstOrDefault(slot => IsTrainingSlot(step, slot))?.SessionName;
            return VerifyTeamTraining(step, before: null, actual, submitted: false);
        }

        if (step.Kind == AssistantActionKind.ApplyTeamTrainingIntensity &&
            NativeTrainingIntensity.TryParse(step, out var band, out _))
            return NativeTrainingIntensity.Verify(step, currentSnapshot.Training.TeamIntensitySettings
                .FirstOrDefault(item => item.ConditionBand == band));

        if (step.Kind is AssistantActionKind.ApplyIndividualTraining or AssistantActionKind.ClearIndividualTraining &&
            step.TargetPlayerId is { } id &&
            !step.Parameters.ContainsKey("bindingPath"))
        {
            var plan = currentSnapshot.Training.IndividualPlans.FirstOrDefault(p => p.PlayerId == id);
            return IndividualTrainingRules.Verify(step, plan, before: null, submitted: false, readOnly: true);
        }

        if (step.Kind is AssistantActionKind.SetTacticStyle or AssistantActionKind.SetTacticMentality
            or AssistantActionKind.SwitchTacticSlot or AssistantActionKind.CopyTacticSlot or AssistantActionKind.ClearTacticSlot)
            return await ReadbackTacticAsync(step, cancellationToken);

        if (step.Kind is AssistantActionKind.ApplyPreMatchTeamInstruction or AssistantActionKind.ApplyPlayerInstruction)
            return await ReadbackInstructionAsync(step, cancellationToken);

        if (step.Kind == AssistantActionKind.DeleteSavedTactic)
            return await MainThreadDispatcher.RunAsync(() => VerifyDeletedTacticFile(step), cancellationToken);

        if (step.Kind == AssistantActionKind.ApplySetPieceRoutine)
            return await ReadbackSetPieceAsync(step, cancellationToken);

        if (step.Kind == AssistantActionKind.ManageSetPieceTakers)
            return await ReadbackSetPieceTakersAsync(step, beforeText: null, submitted: false, cancellationToken);
        if (step.Kind == AssistantActionKind.ManagePenalties)
            return await ReadbackPenaltiesAsync(step, beforeText: null, submitted: false, cancellationToken);
        if (step.Kind == AssistantActionKind.ManageCaptains)
            return await ReadbackCaptainsAsync(step, beforeText: null, expectedName: null, submitted: false, cancellationToken);
        if (step.Kind == AssistantActionKind.SetTrainingWeekStyle)
            return await ReadbackTrainingWeekStyleAsync(step, beforeTitle: null, expectedName: null, submitted: false, cancellationToken);
        if (step.Kind == AssistantActionKind.ManageCoachAssignments)
            return await ReadbackCoachAssignmentsAsync(step, beforeText: null, submitted: false, cancellationToken);
        if (step.Kind == AssistantActionKind.ManageMentoringGroups)
            return await ReadbackMentoringGroupsAsync(step, beforeText: null, submitted: false, cancellationToken);
        if (step.Kind == AssistantActionKind.ManagePlayerTrait)
            return await ReadbackPlayerTraitAsync(step, beforeText: null, chosenTrait: null, submitted: false, cancellationToken);
        if (step.Kind == AssistantActionKind.ManageOppositionInstructions)
            return await ReadbackOppositionInstructionsAsync(step, beforeText: null, submitted: false, cancellationToken);

        if (StaffNegotiationRules.IsStaffContract(step))
            return await MainThreadDispatcher.RunAsync(() => NativeClubAndTransfers.ReadbackStaffContract(step), cancellationToken);
        if (step.Kind == AssistantActionKind.ManageShirtNumbers)
            return await MainThreadDispatcher.RunAsync(() => ReadbackShirtNumbers(step), cancellationToken);
        if (step.Kind == AssistantActionKind.RespondInboxMessage)
            return await NativeInboxAndTalk.ReadbackRespondInboxMessageAsync(step, cancellationToken);
        if (step.Kind == AssistantActionKind.RespondDialog)
            return await ReadbackRespondDialogAsync(step, cancellationToken);

        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = VerificationStatus.Unverified,
            ReadbackUnsupported = true,
            Message = "已请求回读，但该动作需在对应 FM27 页面刷新确认。"
        };
    }

    private static GameActionApplyResult ReadbackShirtNumbers(ActionStep step)
    {
        var operation = (step.Parameters.GetValueOrDefault("operation") ?? string.Empty).Trim().ToLowerInvariant();
        var snapshot = NativeClubAndTransfers.ReadShirtNumbersOnMainThread();
        var continueState = BindingAccess.TryReadString("continue.State") ?? string.Empty;
        var state = $"pageOpen={snapshot.IsPageOpen} canConfirm={snapshot.CanConfirm} continueState={continueState} players={snapshot.Players.Count}";

        if (operation == "confirm")
        {
            var dialog = NativeGameFlow.ReadActiveDialogOnMainThread();
            var status = ShirtNumberConfirmationRules.Observe(continueState, snapshot.IsPageOpen, dialog?.IsOpen == true);
            return new GameActionApplyResult
            {
                ObservedStatus = status,
                Message = status == VerificationStatus.PendingInGame
                    ? "球衣号码仍有待确认流程或弹窗，请核对游戏流程。"
                    : "仅凭流程状态无法证明球衣号码已确认。请核对球衣号码页，勿重复提交。",
                ReadbackUnsupported = true,
                NextAction = dialog?.IsOpen == true ? "get_game_flow_state" : "get_registration_and_numbers",
                ReadbackAfter = state
            };
        }

        var playerId = step.TargetPlayerId ??
                       (int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var parsed) ? parsed : -1);
        var wanted = int.TryParse(step.Parameters.GetValueOrDefault("number"), out var number) ? (int?)number : null;
        var entry = snapshot.Players.FirstOrDefault(player => player.PlayerId == playerId);
        if (entry is not null && wanted is { } target)
        {
            var matched = entry.CurrentNumber == target;
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = matched
                    ? $"回读确认 {entry.Name} 的球衣号码为 {target}。"
                    : $"回读 {entry.Name} 当前号码为 {entry.CurrentNumber?.ToString() ?? "未读到"}，尚未确认目标号码 {target}。",
                ReadbackAfter = state
            };
        }

        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = VerificationStatus.Unverified,
            Message = "球衣号码页面未暴露可读的球员号码行，无法回读该号码分配；请在 FM27 的 Squad Numbers 页面核对，或先执行 confirm。",
            ReadbackAfter = state
        };
    }

    private static async Task<GameActionApplyResult> ReadbackRespondDialogAsync(ActionStep step, CancellationToken ct)
    {
        var expectedTitle = step.Parameters.GetValueOrDefault("expectedTitle");
        var dialog = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct);
        if (dialog is not { IsOpen: true })
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Applied,
                Message = "回读时已没有打开的原生对话框，原对话框已被处理。",
                ReadbackAfter = "Closed"
            };
        }

        var identity = DialogIdentity.From(dialog);
        var stillExpected = string.IsNullOrWhiteSpace(expectedTitle) ||
                            dialog.Title.Contains(expectedTitle, StringComparison.OrdinalIgnoreCase);
        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = stillExpected ? VerificationStatus.Unverified : VerificationStatus.Applied,
            Message = stillExpected
                ? $"对话框 '{dialog.Title}' 仍然打开，无法确认上一次应答已生效。"
                : $"原对话框已关闭，FM27 打开了另一个对话框 '{dialog.Title}'（body={dialog.Body}）。",
            ReadbackAfter = $"{identity.Title} (body={identity.Body}, buttons={string.Join("/", identity.Buttons)})"
        };
    }

    private static async Task<GameActionApplyResult> ExecuteTeamTweakAsync(
        ActionStep step,
        CancellationToken cancellationToken)
    {
        var tweakId = step.Parameters.GetValueOrDefault("tweakId", string.Empty);
        var turnOff = string.Equals(step.Parameters.GetValueOrDefault("turnOff", "false"), "true", StringComparison.OrdinalIgnoreCase);

        var submitResult = await MainThreadDispatcher.RunAsync<(bool Submitted, string? Path, string Before, string? Error)>(() =>
        {
            if (!Enum.TryParse<FM.UI.TacticalTweak>(tweakId, ignoreCase: true, out var enumId))
            {
                return (false, null, string.Empty, $"未知 TacticalTweak 枚举值：{tweakId}");
            }

            var optionsVal = BindingAccess.TryGetValue("data.TacticalTweakTeamOptions");
            if (optionsVal is null)
            {
                BindingAccess.TryBindPath("data.TacticalTweakTeamOptions");
                return (false, null, string.Empty, "比赛日微调列表 data.TacticalTweakTeamOptions 刚发起绑定，请稍候 1 秒重试。");
            }

            FM.UI.TacticalTweakEntry? entry = null;
            var entries = optionsVal.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<FM.UI.TacticalTweakEntry>>();
            for (var i = 0; i < (entries?.Count ?? 0); i++)
            {
                if (entries![i] is not null && entries[i].TweakID == enumId)
                {
                    entry = entries[i];
                    break;
                }
            }

            if (entry is null)
            {
                return (false, null, string.Empty, $"当前比赛未提供微调项 {enumId}。");
            }

            var path = GameStateReader.FindMatchTacticPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                return (false, null, string.Empty, "绑定树中未找到 FM.UI.MatchTacticReference（请确认处于比赛画面）。");
            }

            var tactic = BindingAccess.TryGetValue(path)?.Get()?.TryCast<FM.UI.MatchTacticReference>();
            if (tactic is null)
            {
                return (false, null, string.Empty, $"节点 {path} 不是有效的 MatchTacticReference。");
            }

            var (_, beforeActive, beforePending) = GameStateReader.ReadMatchTweaks(path);
            var beforeSummary = $"Active=[{string.Join(",", beforeActive)}] Pending=[{string.Join(",", beforePending.Select(p => $"{p.Operation}:{p.TweakId}"))}]";

            var events = BindingAccess.Events;
            if (events is null)
            {
                return (false, path, beforeSummary, "EventSubsystem 不可用。");
            }

            var evt = new FM.UI.ToggleTacticalTweakEvent
            {
                Target = tactic,
                Tweak = entry,
                TurnOff = turnOff
            };
            events.SendEvent(evt.TryCast<SI.Core.EventBase>());
            Plugin.Log?.LogInfo($"[Fm27AiAssistant] Sent ToggleTacticalTweakEvent {enumId} TurnOff={turnOff}");
            return (true, path, beforeSummary, (string?)null);
        }, cancellationToken);

        if (!submitResult.Submitted || submitResult.Error is not null)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = submitResult.Error ?? "发送微调事件失败。",
                ReadbackBefore = submitResult.Before
            };
        }

        await Task.Delay(SettleDelayMs, cancellationToken);

        return await MainThreadDispatcher.RunAsync(() =>
            EvaluateTweakReadback(submitResult.Path!, tweakId, turnOff, submitResult.Before, submitted: true),
            cancellationToken);
    }

    private static GameActionApplyResult EvaluateTweakReadback(
        string matchTacticPath,
        string tweakId,
        bool turnOff,
        string? beforeSummary,
        bool submitted)
    {
        var (_, active, pending) = GameStateReader.ReadMatchTweaks(matchTacticPath);
        var afterSummary = $"Active=[{string.Join(",", active)}] Pending=[{string.Join(",", pending.Select(p => $"{p.Operation}:{p.TweakId}"))}]";

        var isActive = active.Any(a => string.Equals(a, tweakId, StringComparison.OrdinalIgnoreCase));
        var isPendingApply = pending.Any(p =>
            string.Equals(p.TweakId, tweakId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Operation, "Apply", StringComparison.OrdinalIgnoreCase));
        var isPendingRemove = pending.Any(p =>
            string.Equals(p.TweakId, tweakId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Operation, "Remove", StringComparison.OrdinalIgnoreCase));

        if (!turnOff)
        {
            if (isActive)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"已回读确认微调 {tweakId} 在比赛中【已生效】。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }

            if (isPendingApply)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.PendingInGame,
                    Message = $"已回读确认微调 {tweakId} 进入游戏【待生效】队列（将在比赛中断/确认后应用）。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }
        }
        else
        {
            if (!isActive && !isPendingApply && !isPendingRemove)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"已回读确认微调 {tweakId} 已【停用】。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }

            if (isPendingRemove)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.PendingInGame,
                    Message = $"已回读确认微调 {tweakId} 的取消操作进入游戏【待生效】队列。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }
        }

        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = VerificationStatus.Unverified,
            Message = $"已发送事件，但暂未从 TacticActiveTweaks/TacticPendingTweakOps 确认 {tweakId} 状态（{afterSummary}）。请先回读，勿盲目重复提交。",
            ReadbackBefore = beforeSummary,
            ReadbackAfter = afterSummary
        };
    }

    private static async Task<GameActionApplyResult> ExecutePlayerTweakAsync(
        ActionStep step,
        GameSnapshot confirmedSnapshot,
        CancellationToken cancellationToken)
    {
        var tweakId = step.Parameters.GetValueOrDefault("tweakId", string.Empty).Trim();
        var turnOff = string.Equals(step.Parameters.GetValueOrDefault("turnOff", "false"), "true", StringComparison.OrdinalIgnoreCase);
        if (!int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var slotIndex) ||
            slotIndex is < 0 or > 10 || step.TargetPlayerId is not int playerId || playerId <= 0)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = "缺少有效的球员 ID 或场上槽位（0–10）。"
            };
        }

        var submitResult = await MainThreadDispatcher.RunAsync<(bool Submitted, string? Path, string Before, string? Error)>(() =>
        {
            if (!Enum.TryParse<FM.UI.TacticalTweak>(tweakId, ignoreCase: true, out var enumId) ||
                !GameStateReader.IsIndividualTweak(enumId.ToString()))
            {
                return (false, null, string.Empty, $"不支持的个人微调项：{tweakId}");
            }

            var snap = GameStateReader.CaptureOnMainThread();
            if (!snap.Match.IsDuringMatch || !snap.CanApplyWrites ||
                snap.Save.SaveBranchKey != confirmedSnapshot.Save.SaveBranchKey ||
                snap.Match.StateFingerprint != confirmedSnapshot.Match.StateFingerprint)
            {
                return (false, null, string.Empty, "当前比赛或存档状态已变化，请刷新后重新生成提案。");
            }

            var starter = snap.Match.KickoffLineup.FirstOrDefault(p => p.SelectionSlotIndex == slotIndex);
            if (!snap.Match.HasLiveLineupReadback || starter is null || starter.HasRedCard ||
                starter.PlayerId != playerId)
            {
                return (false, null, string.Empty, $"槽位 {slotIndex} 场上球员与目标球员不匹配，请重新生成提案。");
            }

            var entry = FindIndividualTweakEntry(enumId);
            if (entry is null)
            {
                return (false, null, string.Empty, $"当前比赛未加载个人微调定义 {enumId}。");
            }

            var path = GameStateReader.FindMatchTacticPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                return (false, null, string.Empty, "绑定树中未找到 FM.UI.MatchTacticReference（请确认处于比赛画面）。");
            }

            var tactic = BindingAccess.TryGetValue(path)?.Get()?.TryCast<FM.UI.MatchTacticReference>();
            if (tactic is null)
            {
                return (false, null, string.Empty, $"节点 {path} 不是有效的 MatchTacticReference。");
            }

            var dummy = false;
            var roster = GameStateReader.ReadTweakRoster(ref dummy);
            var index = PlayerTweakState.SelectionIndex(roster, playerId);
            GameStateReader.ReadMatchTweaks(path, ref dummy, out var beforeActive, out var beforePending, roster);
            var beforeSummary = FormatPlayerTweakSummary(slotIndex, playerId, index, beforeActive, beforePending);
            if (!index.HasValue || PlayerTweakState.Read(tweakId, playerId, beforeActive, beforePending) is not { } state)
                return (false, path, beforeSummary, "比赛名单无法唯一核对个人微调目标，未发送。");
            if (turnOff != state.IsOn)
                return (false, path, beforeSummary, "个人微调状态已变化，未重复发送。");

            var events = BindingAccess.Events;
            if (events is null)
            {
                return (false, path, beforeSummary, "EventSubsystem 不可用。");
            }

            var targetPlayer = FindPlayerTweakTarget(slotIndex, starter.PlayerId, out var position);
            if (targetPlayer is null)
            {
                return (false, null, beforeSummary, "比赛底栏未能核对目标球员，请回到比赛画面或使用 FM27 原生个人微调菜单。");
            }

            if (!turnOff && (position is null ||
                !FM.UI.TacticalTweakVisualFunctions.IsPlayerTweakValidForPosition(TypedValue.Create(entry), position.Value)))
            {
                return (false, null, beforeSummary, $"个人微调 {enumId} 不适用于球员当前场上位置。");
            }

            var evt = new FM.UI.ToggleTacticalTweakEvent
            {
                Target = tactic,
                Tweak = entry,
                TargetPlayer = targetPlayer,
                TurnOff = turnOff
            };
            events.SendEvent(evt.TryCast<SI.Core.EventBase>());
            Plugin.Log?.LogInfo($"[Fm27AiAssistant] Sent player ToggleTacticalTweakEvent {enumId} slot={slotIndex} roster={index} player={starter.PlayerId} target=live PersonReference TurnOff={turnOff}");
            return (true, path, beforeSummary, (string?)null);
        }, cancellationToken);

        if (!submitResult.Submitted || submitResult.Error is not null)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = submitResult.Error ?? "发送个人微调事件失败。",
                ReadbackBefore = submitResult.Before
            };
        }

        await Task.Delay(SettleDelayMs, cancellationToken);

        return await MainThreadDispatcher.RunAsync(() =>
            EvaluatePlayerTweakReadback(submitResult.Path!, tweakId, slotIndex, playerId,
                turnOff, submitResult.Before, submitted: true),
            cancellationToken);
    }

    private static TypedValue? FindPlayerTweakTarget(int slotIndex, int playerId, out uint? position)
    {
        position = null;
        var newlyBound = false;
        foreach (var (path, _) in BindingAccess.WalkTree())
        {
            if (!GameMatchPlayback.TryFindHumanMatchRow(path, out _, out var slot) || slot != slotIndex)
                continue;

            var playerPath = path.TrimStart('.');
            var personPath = $"{playerPath}.Person";
            var person = BindingAccess.TryGetOrBindValue(personPath, ref newlyBound);
            var id = BindingAccess.TryReadOrBindString($"{personPath}.UniqueId", ref newlyBound);
            if (person?.Get()?.TryCast<FM.UI.PersonReference>() is null || !int.TryParse(id, out var uid) || uid != playerId)
                continue;

            var row = playerPath[..playerPath.LastIndexOf('.')];
            var rawPosition = BindingAccess.TryReadOrBindString($"{row}.2.playerinfo.Position", ref newlyBound);
            position = uint.TryParse(rawPosition, out var mask) ? mask : null;
            // The native player tweak menu passes the original TypedValue for a PersonReference.
            return person;
        }

        return null;
    }

    private static FM.UI.TacticalTweakEntry? FindIndividualTweakEntry(FM.UI.TacticalTweak enumId)
    {
        try
        {
            foreach (var data in Resources.FindObjectsOfTypeAll<FM.UI.TacticalTweakData>())
            {
                if (data is null) continue;
                var entry = data.GetEntry(enumId);
                if (entry is not null) return entry;
            }
        }
        catch
        {
        }

        try
        {
            foreach (var entry in Resources.FindObjectsOfTypeAll<FM.UI.TacticalTweakEntry>())
            {
                if (entry is not null && entry.TweakID == enumId) return entry;
            }
        }
        catch
        {
        }

        return null;
    }

    private static string FormatPlayerTweakSummary(
        int slotIndex, int playerId, int? index,
        List<PendingTweakOperation> activePlayers,
        List<PendingTweakOperation> pendingPlayers)
    {
        var active = activePlayers.Where(p => p.TargetPlayerId == playerId).Select(p => p.TweakId);
        var pending = pendingPlayers.Where(p => p.TargetPlayerId == playerId).Select(p => $"{p.Operation}:{p.TweakId}");
        return $"Slot{slotIndex} Player#{playerId} RosterIndex={index} Active=[{string.Join(",", active)}] Pending=[{string.Join(",", pending)}]";
    }

    private static GameActionApplyResult EvaluatePlayerTweakReadback(
        string matchTacticPath,
        string tweakId,
        int slotIndex,
        int playerId,
        bool turnOff,
        string? beforeSummary,
        bool submitted)
    {
        var dummy = false;
        var roster = GameStateReader.ReadTweakRoster(ref dummy);
        var index = PlayerTweakState.SelectionIndex(roster, playerId);
        GameStateReader.ReadMatchTweaks(matchTacticPath, ref dummy, out var activePlayers, out var pendingPlayers, roster);
        var afterSummary = FormatPlayerTweakSummary(slotIndex, playerId, index, activePlayers, pendingPlayers);
        if (!index.HasValue || FindPlayerTweakTarget(slotIndex, playerId, out _) is null ||
            BindingAccess.TryGetValue($"{matchTacticPath}.TacticActiveTweaks") is null ||
            BindingAccess.TryGetValue($"{matchTacticPath}.TacticPendingTweakOps") is null ||
            PlayerTweakState.Read(tweakId, playerId, activePlayers, pendingPlayers) is not { } state)
        {
            return new GameActionApplyResult
            {
                Submitted = submitted,
                ObservedStatus = VerificationStatus.Unverified,
                Message = "当前无法回读同一名场上球员的个人微调，请在比赛画面核对。",
                ReadbackBefore = beforeSummary,
                ReadbackAfter = afterSummary
            };
        }

        var (isActive, isPendingApply, isPendingRemove) = state;
        if (!turnOff)
        {
            if (isActive)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"已回读确认槽位 {slotIndex} 个人微调 {tweakId}【已生效】。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }

            if (isPendingApply)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.PendingInGame,
                    Message = $"已回读确认槽位 {slotIndex} 个人微调 {tweakId} 进入【待生效】队列。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }
        }
        else
        {
            if (!isActive && !isPendingApply && !isPendingRemove)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"已回读确认槽位 {slotIndex} 个人微调 {tweakId} 已【停用】。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }

            if (isPendingRemove)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted,
                    ObservedStatus = VerificationStatus.PendingInGame,
                    Message = $"已回读确认槽位 {slotIndex} 个人微调 {tweakId} 的取消操作进入【待生效】队列。",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary
                };
            }
        }

        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = VerificationStatus.Unverified,
            Message = $"已发送个人微调事件，但暂未确认槽位 {slotIndex} 的 {tweakId} 状态（{afterSummary}）。请先回读。",
            ReadbackBefore = beforeSummary,
            ReadbackAfter = afterSummary
        };
    }

    private static async Task<GameActionApplyResult> ExecutePreMatchLineupPickAsync(
        ActionStep step,
        GameSnapshot expected,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var slotIndex) || slotIndex is < 0 or >= PreMatchSelection.SlotCount)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = "缺少有效的 slotIndex 参数。"
            };
        }

        var playerId = step.TargetPlayerId ?? (int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : -1);
        if (playerId <= 0)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = "缺少有效的 playerId 参数。"
            };
        }

        var submissionTimer = System.Diagnostics.Stopwatch.StartNew();
        var existing = await MainThreadDispatcher.RunAsync(() =>
        {
            if (!SameLineupContext(expected, GameStateReader.CaptureLightHeaderOnMainThread()))
                return false;
            var bound = false;
            var path = GameStateReader.BindLineupSlot(slotIndex, ref bound);
            return int.TryParse(BindingAccess.TryReadOrBindString(path + ".PlayerFromTeamSelectionIndex.UniqueId", ref bound), out var id)
                && id == playerId;
        }, cancellationToken);
        if (existing)
            return await VerifyLineupSlotAsync(step, expected, slotIndex, playerId, submitted: false, cancellationToken, existing: true);

        await MainThreadDispatcher.RunAsync(() =>
        {
            var bound = false;
            var path = GameStateReader.BindLineupSlot(slotIndex, ref bound);
            var scope = path[..^".team.Tactic".Length];
            BindingAccess.TrySetNode(scope + ".InPossession", TypedValue.Create(true));
            BindingAccess.TryGetOrBindValue(path + ".TeamSelectionIndexDropdown", ref bound);
            if (!string.Equals(expected.ActiveScreen, "Tactics", StringComparison.OrdinalIgnoreCase))
                EnsureTacticsPageOpen();
        }, cancellationToken);
        await Task.Delay(SettleDelayMs, cancellationToken);
        var submit = await MainThreadDispatcher.RunAsync<(bool Submitted, string? Error)>(() =>
        {
            var live = GameStateReader.CaptureLightHeaderOnMainThread();
            if (!SameLineupContext(expected, live) || !live.CanApplyWrites)
                return (false, "赛前阵容操作的存档、日期或战术槽位已变化，请刷新后生成新提案。");

            var queue = BindingAccess.UiEvents;
            if (queue is null)
            {
                return (false, "UIEventQueue 不可用。");
            }

            var bound = false;
            var personPath = GameStateReader.VerifiedSquadPersonPath(playerId, ref bound);
            if (personPath is null || BindingAccess.TryGetValue(personPath)?.Get()?.TryCast<FM.UI.PersonReference>() is not { } person)
                return (false, $"无法从当前阵容核对球员 #{playerId} 的数据库索引。");
            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (doc?.rootVisualElement is null)
                {
                    continue;
                }

                foreach (var dropdown in FindElementsOfType<SIDropdown>(doc.rootVisualElement))
                {
                    SI.Bindable.EventList? events;
                    try { events = dropdown.SelectionEvents; } catch { continue; }
                    if (events is null || events.Count == 0)
                    {
                        continue;
                    }

                    string? evtType;
                    try { evtType = events.Events[0]?.GetIl2CppType().Name; } catch { continue; }
                    if (evtType is null || !evtType.StartsWith("TacticTeamSelectionDropdown", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var matchedRow = FindSelectionRow(dropdown.m_choices, slotIndex, person.Index, depth: 2);
                    if (matchedRow is null)
                    {
                        continue;
                    }

                    dropdown.UpdateDropdownSelectionBinding(matchedRow);
                    queue.QueueEvents(events);
                    return (true, null);
                }
            }

            var slotPath = $"fm27ai.g{GameStateReader.PullGen}.tactic.slot{slotIndex}.team.Tactic";
            var nativeSquad = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(slotPath + ".TeamSelectionIndexDropdown", ref bound));
            if (BindingAccess.Interop is { } interop && nativeSquad is { Count: > 0 } &&
                BindingAccess.TryGetValue(slotPath)?.Get()?.TryCast<SI.Interop.InteropReference>() is { } tactic)
            {
                var from = -1;
                foreach (var entry in nativeSquad)
                {
                    var outer = entry?.Get()?.TryCast<DynamicReference>();
                    if (outer is null || BindingAccess.TryGetDynamicProperty(outer, "RowData")?.Get()?.TryCast<DynamicReference>() is not { } row ||
                        BindingAccess.TryGetDynamicProperty(row, "player")?.Get()?.TryCast<FM.UI.PersonReference>()?.Index != person.Index)
                        continue;
                    from = BindingAccess.ReadNumericValue(BindingAccess.TryGetDynamicProperty(row, "Index")) ?? -1;
                    break;
                }
                var stars = new DynamicReference();
                var display = new DynamicReference();
                var selection = new DynamicReference();
                static void Add(DynamicReference row, string field, TypedValue value) =>
                    row.Add(BindingAccess.TryGetIdentifierId(field) ?? throw new InvalidOperationException(field), value);
                Add(stars, "MaxValue", TypedValue.Create(0));
                Add(stars, "MinValue", TypedValue.Create(0));
                Add(stars, "IsScoutsOpinion", TypedValue.Create(false));
                Add(display, "player", TypedValue.Create(person));
                Add(display, "PlayerTeamSelectionIndex", TypedValue.Create(from));
                Add(display, "Index", TypedValue.Create(person.Index));
                Add(display, "StarRange", TypedValue.Create(stars));
                Add(display, "TeamSelectionIndex", TypedValue.Create(slotIndex));
                Add(selection, "PropertyValue", TypedValue.Create(2));
                Add(selection, "DisplayValue", TypedValue.Create(display));
                interop.SendEvent((uint)FM.GamePlugin.InteropEventIDs.EventFmxTeamSelectionPickPlayer, tactic, TypedValue.Create(selection));
                return (true, null);
            }

            return (false, $"当前屏幕未找到包含槽位 {slotIndex} / 球员 #{playerId} 的战术选人下拉列表（请打开 FM27 战术界面后重试）。");
        }, cancellationToken);

        var submitMs = submissionTimer.ElapsedMilliseconds;
        if (!submit.Submitted)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = submit.Error ?? "选人失败。"
            };
        }

        var readbackTimer = System.Diagnostics.Stopwatch.StartNew();
        await Task.Delay(SettleDelayMs, cancellationToken);
        var verified = await VerifyLineupSlotAsync(step, expected, slotIndex, playerId, submitted: true, cancellationToken);
        return verified with { NativeSubmitMs = submitMs, NativeReadbackMs = readbackTimer.ElapsedMilliseconds };
    }

    private static bool SameLineupContext(GameSnapshot expected, GameSnapshot current) =>
        current.Save.IsLoaded && !current.Match.IsDuringMatch &&
        current.Save.SaveBranchKey == expected.Save.SaveBranchKey && current.CurrentDate == expected.CurrentDate &&
        current.Tactic.ActiveSlot == expected.Tactic.ActiveSlot;

    private static async Task<GameActionApplyResult> VerifyLineupSlotAsync(
        ActionStep step, GameSnapshot expected, int slot, int player, bool submitted, CancellationToken ct, bool existing = false)
    {
        if (slot is < 0 or >= PreMatchSelection.SlotCount || player <= 0)
            return new() { Submitted = submitted, ObservedStatus = VerificationStatus.Unverified, Message = "无法核对目标槽位或球员。" };

        string? actual = null;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var result = await MainThreadDispatcher.RunAsync(() =>
            {
                if (!SameLineupContext(expected, GameStateReader.CaptureLightHeaderOnMainThread()))
                    return (Current: false, Selected: (PlayerSnapshot?)null);
                var bound = false;
                var path = GameStateReader.BindLineupSlot(slot, ref bound) + ".PlayerFromTeamSelectionIndex";
                int.TryParse(BindingAccess.TryReadOrBindString(path + ".UniqueId", ref bound), out var id);
                var name = BindingAccess.TryReadOrBindString(path + ".Name", ref bound);
                var position = BindingAccess.TryReadOrBindString(path + ".PositionCombinedString", ref bound);
                return (Current: true, Selected: new PlayerSnapshot
                {
                    PlayerId = id, Name = name ?? string.Empty,
                    Position = string.IsNullOrWhiteSpace(position) && id == player
                        ? step.Parameters.GetValueOrDefault("playerPosition", string.Empty) : position ?? string.Empty
                });
            }, ct);
            if (!result.Current)
                break;
            var selected = result.Selected!;
            actual = PreMatchSelection.Identity(selected);
            if (selected.PlayerId == player && !string.IsNullOrWhiteSpace(selected.Name) &&
                (!step.Parameters.TryGetValue("playerName", out var expectedName) || PreMatchSelection.MatchesName(selected, expectedName)))
                return new()
                {
                    Submitted = submitted, ObservedStatus = VerificationStatus.Applied,
                    AlreadyConfigured = existing ? true : null,
                    Evidence = existing ? PreMatchSelection.ExistingSlotEvidence(slot, player, selected.PlayerId) : null,
                    Message = $"已回读确认槽位 {slot} 为 {actual}。", ReadbackAfter = actual
                };
            if (attempt < 3) await Task.Delay(250, ct);
        }

        return new()
        {
            Submitted = submitted, ObservedStatus = VerificationStatus.Unverified, ReadbackAfter = actual,
            Message = $"尚未回读确认槽位 {slot} 为球员 #{player}。请查询原提案状态或用 get_tactics 核对后再操作。"
        };
    }

    internal static bool IsSetPieceCreatorVisible() =>
        HasVisibleButtonByPluginEvent("EventFmxSetPieceCreatorStart", "EventFmxSetPieceCreatorNextStep");

    private static async Task<GameActionApplyResult> ExecuteInitializeSetPiecesAsync(
        ActionStep step,
        CancellationToken cancellationToken)
    {
        const string startEvent = "EventFmxSetPieceCreatorStart";
        const string nextEvent = "EventFmxSetPieceCreatorNextStep";

        var started = false;
        var navigated = false;
        var hasStart = await MainThreadDispatcher.RunAsync(() => HasVisibleButtonByPluginEvent(startEvent), cancellationToken);
        var hasNext = await MainThreadDispatcher.RunAsync(() => HasVisibleButtonByPluginEvent(nextEvent), cancellationToken);

        // If neither button is on screen yet, try opening the Set Pieces page via NavTabDropdown (GUID f222c8c1e9d78bd4e88e70cc14affc4d).
        if (!hasStart && !hasNext)
        {
            navigated = await MainThreadDispatcher.RunAsync(() => TryOpenNavPageByGuid("f222c8c1e9d78bd4e88e70cc14affc4d"), cancellationToken);
            if (navigated)
            {
                for (var wait = 0; wait < 20; wait++)
                {
                    await Task.Delay(250, cancellationToken);
                    hasStart = await MainThreadDispatcher.RunAsync(() => HasVisibleButtonByPluginEvent(startEvent), cancellationToken);
                    hasNext = await MainThreadDispatcher.RunAsync(() => HasVisibleButtonByPluginEvent(nextEvent), cancellationToken);
                    if (hasStart || hasNext) break;
                }
            }
        }

        if (hasStart)
        {
            started = await MainThreadDispatcher.RunAsync(() => TryPressButtonByPluginEvent(startEvent), cancellationToken);
            if (started)
            {
                for (var wait = 0; wait < 24; wait++)
                {
                    await Task.Delay(250, cancellationToken);
                    hasNext = await MainThreadDispatcher.RunAsync(() => HasVisibleButtonByPluginEvent(nextEvent), cancellationToken);
                    if (hasNext) break;
                }
            }
        }

        if (!hasNext)
        {
            // An already initialized club shows no creator buttons at all, only the routine selector on the page.
            var wizardVisible = await MainThreadDispatcher.RunAsync(IsSetPieceCreatorVisible, cancellationToken);
            if (!wizardVisible)
            {
                var overview = await MainThreadDispatcher.RunAsync(() => NativeSetPieceReader.Read(out _), cancellationToken);
                if (overview.Routines.Count > 0)
                {
                    var summary = string.Join("; ", overview.Routines.Select(routine =>
                        $"{routine.Kind}: delivery={routine.Delivery ?? "未读到"}, aim={routine.Aim ?? "未读到"}, taker={routine.Taker ?? "未读到"}, duties={routine.Duties.Count}"));
                    return new GameActionApplyResult
                    {
                        Submitted = started,
                        ObservedStatus = VerificationStatus.Applied,
                        AlreadyConfigured = true,
                        Message = $"定位球战术已配置（alreadyConfigured=true）：未检测到初始化向导，已在定位球页读回 {overview.Routines.Count} 个套路（{summary}）。",
                        ReadbackBefore = "待初始化定位球战术",
                        ReadbackAfter = summary
                    };
                }

                if (navigated)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = started,
                        ObservedStatus = VerificationStatus.Failed,
                        Message = "定位球页面已打开，但未检测到初始化向导（EventFmxSetPieceCreatorStart / NextStep），也读不到任何套路选择器；请确认定位球页面已完全加载后重试。"
                    };
                }
            }

            return new GameActionApplyResult
            {
                Submitted = started,
                ObservedStatus = VerificationStatus.Failed,
                Message = "当前页面未检测到定位球战术向导（EventFmxSetPieceCreatorStart / NextStep）。请先进入定位球初始化提示或定位球页面后重试。"
            };
        }

        var stepsCompleted = 0;
        var lastOptionSignature = string.Empty;

        for (var q = 0; q < 12; q++)
        {
            // Wait briefly for the current question's Option list to populate (FM27 pre-selects its recommended default).
            var currentSig = string.Empty;
            for (var wait = 0; wait < 16; wait++)
            {
                currentSig = await MainThreadDispatcher.RunAsync(ReadSetPieceQuestionSignature, cancellationToken);
                if (!string.IsNullOrWhiteSpace(currentSig) && !string.Equals(currentSig, lastOptionSignature, StringComparison.Ordinal))
                {
                    break;
                }

                await Task.Delay(200, cancellationToken);
            }

            if (!string.IsNullOrWhiteSpace(currentSig))
            {
                lastOptionSignature = currentSig;
            }

            var pressedNext = await MainThreadDispatcher.RunAsync(() => TryPressButtonByPluginEvent(nextEvent), cancellationToken);
            if (!pressedNext)
            {
                break;
            }

            stepsCompleted++;

            // Wait for either the next question to load or the wizard to finish (NextStep disappears).
            var stillActive = true;
            for (var wait = 0; wait < 20; wait++)
            {
                await Task.Delay(250, cancellationToken);
                stillActive = await MainThreadDispatcher.RunAsync(() => HasVisibleButtonByPluginEvent(nextEvent), cancellationToken);
                if (!stillActive) break;
                var nextSig = await MainThreadDispatcher.RunAsync(ReadSetPieceQuestionSignature, cancellationToken);
                if (!string.IsNullOrWhiteSpace(nextSig) && !string.Equals(nextSig, lastOptionSignature, StringComparison.Ordinal))
                    break;
            }
            if (!stillActive) break;
        }

        // The final answer removes NextStep before the routines page finishes binding.
        // Reopening the initialized page lets FM27 finish the associated inbox induction.
        var remaining = await MainThreadDispatcher.RunAsync(IsSetPieceCreatorVisible, cancellationToken);
        var verified = false;
        if (stepsCompleted > 0 && !remaining)
        {
            var page = await NativeScreenNavigation.OpenSetPiecesAsync("set_pieces", null, false, cancellationToken);
            if (page.Navigated)
                verified = await MainThreadDispatcher.RunAsync(
                    () => NativeSetPieceReader.Read(out _).Routines.Count > 0, cancellationToken);
        }
        return new GameActionApplyResult
        {
            Submitted = started || stepsCompleted > 0,
            ObservedStatus = verified ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = verified
                ? $"已完成定位球向导的 {stepsCompleted} 步，并在定位球页读回实际套路。"
                : $"已推进定位球向导 {stepsCompleted} 步，尚未读回初始化后的套路。",
            ReadbackBefore = "待初始化定位球战术",
            ReadbackAfter = verified ? "定位球套路可读取" : "定位球套路待核实"
        };
    }

    private static string ReadSetPieceQuestionSignature()
    {
        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is null) continue;
            foreach (var dd in FindElementsOfType<SIDropdown>(doc.rootVisualElement))
            {
                try
                {
                    if (dd.panel is null || dd.worldBound.width <= 0 || dd.name != "Option" || dd.m_choices is not { Count: > 0 })
                    {
                        continue;
                    }

                    var labels = new List<string>();
                    for (var i = 0; i < dd.m_choices.Count; i++)
                    {
                        labels.Add(ExtractChoiceText(dd.m_choices[i]));
                    }

                    if (labels.All(l => !string.IsNullOrWhiteSpace(l)))
                    {
                        return string.Join("|", labels);
                    }
                }
                catch { }
            }

            foreach (var group in FindElementsOfType<SIRadioGroup>(doc.rootVisualElement))
            {
                try
                {
                    if (group.panel is null || group.worldBound.width <= 0 || group.name != "Option" || group.m_radioButtons is not { Count: > 0 })
                    {
                        continue;
                    }

                    var labels = new List<string>();
                    for (var i = 0; i < group.m_radioButtons.Count; i++)
                    {
                        labels.Add(ReadVisualElementLabel(group.m_radioButtons[i]));
                    }

                    if (labels.Any(l => !string.IsNullOrWhiteSpace(l)))
                    {
                        return string.Join("|", labels);
                    }
                }
                catch { }
            }
        }

        return string.Empty;
    }

    internal static bool TryOpenNavPageByGuid(string targetGuid)
    {
        var queue = BindingAccess.UiEvents;
        if (queue is null || string.IsNullOrWhiteSpace(targetGuid))
        {
            return false;
        }

        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is null) continue;
            foreach (var dd in FindElementsOfType<SIDropdown>(doc.rootVisualElement))
            {
                try
                {
                    if (dd.name != "NavTabDropdown" || dd.m_choices is null) continue;
                    for (var i = 0; i < dd.m_choices.Count; i++)
                    {
                        var text = BindingAccess.FormatTypedValue(dd.m_choices[i]);
                        if (dd.m_choices[i]?.Get()?.TryCast<DynamicReference>() is { } rec)
                        {
                            var fields = BindingAccess.ReadDynamicRecordFields(rec);
                            if (fields.Values.Any(v => v.Contains(targetGuid, StringComparison.OrdinalIgnoreCase)))
                            {
                                dd.OnSelectionChangedInternal(i);
                                if (dd.SelectionEvents is { Count: > 0 } evs)
                                {
                                    queue.QueueEvents(evs);
                                }

                                return true;
                            }
                        }
                        else if (text.Contains(targetGuid, StringComparison.OrdinalIgnoreCase))
                        {
                            dd.OnSelectionChangedInternal(i);
                            return true;
                        }
                    }
                }
                catch { }
            }
        }

        return false;
    }

    private static bool HasVisibleButtonByPluginEvent(params string[] wantedEventIds)
    {
        if (wantedEventIds.Length == 0) return false;

        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is null) continue;
            foreach (var btn in FindElementsOfType<SIButton>(doc.rootVisualElement))
            {
                try
                {
                    if (btn.panel is null || !btn.enabledInHierarchy || btn.worldBound.width <= 0)
                    {
                        continue;
                    }

                    foreach (var list in GetEventLists(btn))
                    {
                        var events = list.Events;
                        if (events is null) continue;
                        for (var i = 0; i < events.Length; i++)
                        {
                            var ctx = events[i];
                            if (ctx is null) continue;
                            var id = ReadEventContextId(ctx);
                            if (id is not null && wantedEventIds.Any(w => string.Equals(w, id, StringComparison.OrdinalIgnoreCase)))
                            {
                                return true;
                            }
                        }
                    }
                }
                catch { }
            }
        }

        return false;
    }

    private static async Task<GameActionApplyResult> ExecuteInitializeTacticAndLineupAsync(
        ActionStep step,
        CancellationToken cancellationToken)
    {
        var picks = new[]
        {
            step.Parameters.GetValueOrDefault("style", string.Empty).Trim(),
            step.Parameters.GetValueOrDefault("ipFormation", string.Empty).Trim(),
            step.Parameters.GetValueOrDefault("oopFormation", string.Empty).Trim()
        };
        var runQuickPick = string.Equals(step.Parameters.GetValueOrDefault("quickPick"), "true", StringComparison.OrdinalIgnoreCase);

        var chosenSummary = new List<string>();
        var beforeSnap = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, cancellationToken);
        static string Describe(TacticSnapshot tactic) => tactic.ActiveSlot < 0
            ? "未初始化战术槽"
            : $"{tactic.TacticName} ({tactic.InPossessionFormation}/{tactic.OutOfPossessionFormation}) 首发={tactic.Starters.Count(s => !string.IsNullOrWhiteSpace(s.PlayerName))} 替补={tactic.Bench.Count}";
        var beforeSummary = Describe(beforeSnap.Tactic);
        // Quick Pick can clear the entire XI and bench even when the button is enabled.
        // Reject the combined request before opening a wizard or creating a slot.
        if (runQuickPick && TacticCreationRules.HasSelection(beforeSnap.Tactic))
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Message = "已有首发或替补，快速挑选可能清空名单。未操作向导。请用 quick_pick=false 新建战术，再逐槽核对名单。",
                ReadbackBefore = beforeSummary, ReadbackAfter = beforeSummary
            };

        var creation = TacticCreationRules.CanCreateNewTacticInEmptySlot(beforeSnap.Tactic);
        if (!creation.Allowed)
            return new GameActionApplyResult
            {
                Submitted = false, ObservedStatus = VerificationStatus.Rejected,
                Message = creation.RejectReason!, ReadbackBefore = beforeSummary, ReadbackAfter = beforeSummary
            };
        var creatingInEmptySlot = beforeSnap.Tactic.TacticCount > 0 || beforeSnap.Tactic.TacticSlots.Any(s => s.Valid);

        // 1. Check if the Tactic Creator wizard is already open; if not, open it for the right context.
        var stage = await MainThreadDispatcher.RunAsync(ReadTacticCreatorStage, cancellationToken);
        var openingEmptySlot = stage is null && creatingInEmptySlot;
        if (openingEmptySlot)
        {
            // A tactic already exists: navigate to tactics and open the wizard exclusively via the add-data menu.
            await MainThreadDispatcher.RunAsync(() => FindDropdownByBinding("add-data") is not null ||
                NativeScreenNavigation.OpenBookmarkOnMainThread(TacticsPageGuid, TacticsPageGuid), cancellationToken);
            var opened = false;
            for (var navWait = 0; navWait < 12 && !opened; navWait++)
            {
                opened = await MainThreadDispatcher.RunAsync(() => TryOpenTacticCreatorWizard(preferAddMenu: true), cancellationToken);
                if (!opened)
                {
                    if (navWait == 3)
                        await MainThreadDispatcher.RunAsync(NativeScreenNavigation.TryOpenTacticsOverviewTab, cancellationToken);
                    await Task.Delay(250, cancellationToken);
                }
            }
            for (var wait = 0; wait < 20 && stage is null; wait++)
            {
                await Task.Delay(250, cancellationToken);
                stage = await MainThreadDispatcher.RunAsync(ReadTacticCreatorStage, cancellationToken);
            }

            if (stage is null)
            {
                return Failed(opened
                    ? "已在战术页触发新建战术菜单（add-data），但未检测到战术创建向导；请确认当前存在空槽位并处于战术页后重试。"
                    : "在战术页未找到可用的新建战术下拉（add-data）；请确认当前存在空槽位并处于战术页后重试。");
            }
        }
        else if (stage is null && beforeSnap.Tactic.ActiveSlot < 0)
        {
            var opened = await MainThreadDispatcher.RunAsync(() => TryOpenTacticCreatorWizard(preferAddMenu: false), cancellationToken);
            if (opened)
            {
                for (var wait = 0; wait < 20 && stage is null; wait++)
                {
                    await Task.Delay(250, cancellationToken);
                    stage = await MainThreadDispatcher.RunAsync(ReadTacticCreatorStage, cancellationToken);
                }
            }
        }

        // 2. Drive the 3 wizard stages (0 = Style, 1 = IP Formation, 2 = OOP Formation).
        if (stage is not null)
        {
            for (var s = stage.Value; s < 3; s++)
            {
                var wanted = s < picks.Length ? picks[s] : string.Empty;
                if (s == 0 && wanted == "自定") wanted = "空白";
                string? pickedLabel = null;
                string[] options = [];
                var switchedToAllTab = false;
                var stable = false;
                for (var attempt = 0; attempt < 16 && pickedLabel is null; attempt++)
                {
                    var previous = options;
                    pickedLabel = await MainThreadDispatcher.RunAsync(() => TrySelectTacticCreatorOption(wanted, out options), cancellationToken);
                    if (pickedLabel is not null) break;
                    stable = options.Length > 0 && options.SequenceEqual(previous);
                    if (s == 0 && stable) break;
                    // Formation stages initially show only the three recommendations.
                    if (s >= 1 && options.Length > 0 && !switchedToAllTab && !string.IsNullOrWhiteSpace(wanted))
                    {
                        switchedToAllTab = await MainThreadDispatcher.RunAsync(TrySwitchTacticCreatorToAllTab, cancellationToken);
                        if (switchedToAllTab)
                        {
                            options = [];
                            stable = false;
                            await Task.Delay(350, cancellationToken);
                            continue;
                        }
                    }
                    await Task.Delay(250, cancellationToken);
                }

                if (pickedLabel is null)
                {
                    var cancelled = creatingInEmptySlot && await MainThreadDispatcher.RunAsync(() =>
                        ReadTacticCreatorStage() == s && TryPressButtonByPluginEvent("EventFmxTacticCreatorCancel"), cancellationToken);
                    var unavailable = stable && TacticCreationRules.IsUnavailableWizardOption(s, wanted, options, switchedToAllTab);
                    var unchanged = cancelled && openingEmptySlot && stage == 0 && unavailable
                        ? await ReadCancelledTacticAsync(beforeSnap, cancellationToken)
                        : null;
                    var reason = options.Length > 0
                        ? $"战术向导第 {s + 1} 步（{new[] { "战术风格", "有球阵型", "无球阵型" }[s]}）：向导未找到与「{wanted}」匹配的选项；当前可选项：{string.Join(" · ", options)}" +
                            (chosenSummary.Count > 0 ? $"。此前已选择：{string.Join(" → ", chosenSummary)}。" : "")
                        : $"战术向导第 {s + 1} 步未能找到可选项（请确认处于 FM27 战术创建向导页面）。";
                    // Earlier steps modify the wizard draft. Only a verified cancellation
                    // proves that no tactic was committed, even after selecting a style.
                    return new GameActionApplyResult
                    {
                        Submitted = unchanged is null && chosenSummary.Count > 0,
                        ObservedStatus = unchanged is not null ? VerificationStatus.Rejected : VerificationStatus.Failed,
                        Message = unchanged is not null ? reason + " 已核实向导取消，未创建战术。请按本阶段可选项调整参数。" : reason,
                        ReadbackBefore = beforeSummary,
                        ReadbackAfter = unchanged is not null ? Describe(unchanged) : null
                    };
                }

                chosenSummary.Add(pickedLabel);

                // Wait for onward button (IncrementStage or ConfirmedCreateNewTactic) to become enabled and press it.
                var pressed = false;
                for (var wait = 0; wait < 20 && !pressed; wait++)
                {
                    await Task.Delay(200, cancellationToken);
                    pressed = await MainThreadDispatcher.RunAsync(() =>
                        TryPressButtonByPluginEvent("EventFmxTacticCreatorIncrementStage", "EventFmxConfirmedCreateNewTactic"),
                        cancellationToken);
                }

                if (!pressed)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = true,
                        ObservedStatus = VerificationStatus.Failed,
                        Message = $"已选择「{pickedLabel}」，但未能触发战术向导下一步/确认按钮。",
                        ReadbackBefore = beforeSummary
                    };
                }

                // Wait for stage to advance (or exit wizard at stage 2).
                var expectedNext = s + 1 < 3 ? s + 1 : (int?)null;
                var advanced = false;
                for (var wait = 0; wait < 24; wait++)
                {
                    await Task.Delay(250, cancellationToken);
                    var cur = await MainThreadDispatcher.RunAsync(ReadTacticCreatorStage, cancellationToken);
                    if (cur == expectedNext)
                    {
                        advanced = true;
                        break;
                    }

                    // Never resend the final creation event when its outcome is uncertain.
                    if (wait == 8 && s < 2 && cur == s)
                    {
                        await MainThreadDispatcher.RunAsync(() =>
                            ReadTacticCreatorStage() == s && TryPressButtonByPluginEvent("EventFmxTacticCreatorIncrementStage"),
                            cancellationToken);
                    }
                }

                if (!advanced)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = true,
                        ObservedStatus = VerificationStatus.Unverified,
                        Message = $"战术向导第 {s + 1} 步（{pickedLabel}）已点击确认，但页面未在预期时间内推进，请在 FM27 中核对。",
                        ReadbackBefore = beforeSummary
                    };
                }
            }

            await Task.Delay(600, cancellationToken);
        }

        // 3. Never run Quick Pick over a selection that appeared during the wizard.
        var quickPicked = false;
        if (runQuickPick)
        {
            for (var wait = 0; wait < 16 && !quickPicked; wait++)
            {
                var picked = await MainThreadDispatcher.RunAsync(() =>
                {
                    var live = GameStateReader.CaptureOnMainThread();
                    if (!live.Save.IsLoaded || live.Save.SaveBranchKey != beforeSnap.Save.SaveBranchKey ||
                        live.CurrentDate != beforeSnap.CurrentDate || !live.CanApplyWrites || live.Match.IsDuringMatch ||
                        TacticCreationRules.HasSelection(live.Tactic)) return (bool?)null;
                    return TryPressButtonByPluginEvent("EventFmxQuickPick");
                }, cancellationToken);
                if (!picked.HasValue) break;
                quickPicked = picked.Value;
                if (!quickPicked)
                {
                    await Task.Delay(250, cancellationToken);
                }
            }

            if (quickPicked)
            {
                await Task.Delay(800, cancellationToken);
            }
        }

        // 4. Read back live tactic + starters after binding refresh.
        var afterSnap = await MainThreadDispatcher.RunAsync(() =>
        {
            BindingAccess.ResetBoundTracking();
            return GameStateReader.CaptureOnMainThread(out _);
        }, cancellationToken);
        await Task.Delay(300, cancellationToken);
        afterSnap = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureOnMainThread, cancellationToken);

        var namedStarters = afterSnap.Tactic.Starters.Count(s => !string.IsNullOrWhiteSpace(s.PlayerName));
        var hasTacticNow = afterSnap.Tactic.ActiveSlot >= 0 || !string.IsNullOrWhiteSpace(afterSnap.Tactic.InPossessionFormation);
        var afterSummary = $"槽位 {afterSnap.Tactic.ActiveSlot + 1} | {afterSnap.Tactic.TacticName} | 风格:{afterSnap.Tactic.TacticalStyle} | 阵型:{afterSnap.Tactic.InPossessionFormation}/{afterSnap.Tactic.OutOfPossessionFormation} | 首发:{namedStarters}/11 替补:{afterSnap.Tactic.Bench.Count}";
        var tacticVerified = TacticCreationRules.VerifyNewTacticCreated(beforeSnap, afterSnap, chosenSummary.Count > 0);
        var selectionVerified = runQuickPick
            ? quickPicked && TacticCreationRules.FullStartingEleven(afterSnap.Tactic)
            : TacticCreationRules.SelectionPreserved(beforeSnap.Tactic, afterSnap.Tactic);

        if (tacticVerified && selectionVerified)
        {
            var detail = chosenSummary.Count > 0 ? $"向导已选：{string.Join(" → ", chosenSummary)}；" : string.Empty;
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Message = $"{detail}{(quickPicked ? "已执行快捷选人；" : "未使用快捷选人，已核对原名单；")}回读确认：{afterSummary}",
                ReadbackBefore = beforeSummary,
                ReadbackAfter = afterSummary
            };
        }

        if (hasTacticNow || chosenSummary.Count > 0 || quickPicked)
        {
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Unverified,
                Message = $"{(tacticVerified ? "已核实新战术" : "尚未核实新战术")}，{(selectionVerified ? "名单已核实" : "首发或替补未核实")}。" +
                    $"当前回读：{afterSummary}。请用 get_tactics 核对战术槽、球员编号和替补，勿重复创建或快捷选人。",
                ReadbackBefore = beforeSummary,
                ReadbackAfter = afterSummary
            };
        }

        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = VerificationStatus.Failed,
            Message = "当前页面未检测到战术创建向导或快捷选人按钮（请先切到 FM27 战术页后重试）。",
            ReadbackBefore = beforeSummary,
            ReadbackAfter = afterSummary
        };
    }

    private static async Task<TacticSnapshot?> ReadCancelledTacticAsync(GameSnapshot before, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            await Task.Delay(250, cancellationToken);
            var unchanged = await MainThreadDispatcher.RunAsync(() =>
            {
                // A missing stage may also mean the binding is still loading.
                if (ReadTacticCreatorState().Creating is not false) return null;
                var after = GameStateReader.CaptureViewOnMainThread(SnapshotView.Tactics, out _);
                return TacticCreationRules.VerifyWizardCancellation(before, after) ? after.Tactic : null;
            }, cancellationToken);
            if (unchanged is not null) return unchanged;
        }
        return null;
    }

    private static int? ReadTacticCreatorStage() => ReadTacticCreatorState().Stage;

    private static (bool? Creating, int? Stage) ReadTacticCreatorState()
    {
        bool? isCreating = null;
        int? stage = null;
        foreach (var (_, node) in BindingAccess.WalkTree(50000))
        {
            if (node.Name == "IsCreatingTactic" && node.Value is { IsNull: false } v1)
            {
                if (bool.TryParse(BindingAccess.FormatTypedValue(v1), out var active))
                    isCreating = active || isCreating == true;
            }
            else if (node.Name == "TacticCreatorCurrentStage" && node.Value is { IsNull: false } v2)
            {
                if (int.TryParse(BindingAccess.FormatTypedValue(v2), out var s))
                {
                    stage = s;
                }
            }
        }

        return (isCreating, isCreating == true ? stage : null);
    }

    private static bool TryOpenTacticCreatorWizard(bool preferAddMenu = false)
    {
        var queue = BindingAccess.UiEvents;
        if (queue is null)
        {
            return false;
        }

        // When a tactic already exists, only the add-data menu entry may open the creator wizard;
        // never click a random layout-tile-interaction-button (that would edit the existing tactic).
        if (preferAddMenu)
        {
            return TryOpenTacticCreatorFromAddMenu();
        }

        // First look for a visible "Create Tactic" tile button (layout-tile-interaction-button), then the add-data dropdown.
        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is null)
            {
                continue;
            }

            foreach (var btn in FindElementsOfType<SIButton>(doc.rootVisualElement))
            {
                try
                {
                    if (btn.panel is null || !btn.enabledInHierarchy || btn.worldBound.width <= 0)
                    {
                        continue;
                    }

                    if (string.Equals(btn.name, "layout-tile-interaction-button", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var list in GetEventLists(btn))
                        {
                            if (list.Count > 0)
                            {
                                queue.QueueEvents(list);
                                return true;
                            }
                        }
                    }
                }
                catch { }
            }
        }

        return TryOpenTacticCreatorFromAddMenu();
    }

    private static bool TryOpenTacticCreatorFromAddMenu()
    {
        var queue = BindingAccess.UiEvents;
        if (queue is null)
        {
            return false;
        }

        try
        {
            var dd = FindDropdownByBinding("add-data");
            if (dd is null || !dd.enabledInHierarchy || dd.m_choices is not { Count: > 0 } choices)
            {
                return false;
            }

            var target = -1;
            for (var i = 0; i < choices.Count; i++)
            {
                var kids = ChoiceChildren(choices[i]);
                var hasChildren = kids is { Count: > 0 };
                if (hasChildren) continue;
                if (!Fm27AiAssistant.Core.Domain.TacticCreationRules.IsCreateNewTacticMenuItem(
                        ExtractChoiceText(choices[i]), hasChildren)) continue;
                target = i;
                break;
            }

            if (target < 0 && ChoiceChildren(choices[0]) is not { Count: > 0 })
            {
                target = 0;
            }

            if (target < 0)
            {
                return false;
            }

            // add-data uses ModifyTacticEventContext reading SelectionValueBinding, so UpdateDropdownSelectionBinding
            // must be invoked (matching ExecuteCopyTacticSlotAsync) before queuing SelectionEvents.
            dd.UpdateDropdownSelectionBinding(choices[target]);
            if (dd.SelectionEvents is { Count: > 0 } evs)
            {
                queue.QueueEvents(evs);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? TrySelectTacticCreatorOption(string wanted, out string[] unavailableOptions)
    {
        unavailableOptions = [];

        // Only the creator controls on the visible stage supply selectable options.
        var radioCandidates = new List<(SIRadioGroup Group, List<string> Labels)>();
        var dropdownCandidates = new List<(SIDropdown Dropdown, List<string> Labels)>();

        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is null)
            {
                continue;
            }

            foreach (var group in FindElementsOfType<SIRadioGroup>(doc.rootVisualElement))
            {
                try
                {
                    if (!NativeUiTableHelper.IsShown(group) || !group.enabledInHierarchy)
                    {
                        continue;
                    }

                    var binds = group.SelectionBinding?.Path ?? string.Empty;
                    if (string.IsNullOrEmpty(binds)) binds = group.IndexBinding?.Path ?? string.Empty;
                    if (string.IsNullOrEmpty(binds)) binds = group.ItemsBinding?.Path ?? string.Empty;
                    if (!binds.StartsWith("tactic.TacticCreator", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var buttons = group.m_radioButtons;
                    if (buttons is null || buttons.Count == 0)
                    {
                        continue;
                    }

                    var labels = new List<string>();
                    for (var i = 0; i < buttons.Count; i++)
                    {
                        labels.Add(ReadTacticCreatorOptionLabel(buttons[i]));
                    }

                    if (labels.All(string.IsNullOrWhiteSpace))
                    {
                        continue;
                    }

                    radioCandidates.Add((group, labels));
                }
                catch { }
            }

            foreach (var dd in FindElementsOfType<SIDropdown>(doc.rootVisualElement))
            {
                try
                {
                    if (!NativeUiTableHelper.IsShown(dd) || !dd.enabledInHierarchy)
                    {
                        continue;
                    }

                    var binds = dd.SelectionValueBinding?.Path ?? string.Empty;
                    if (!binds.StartsWith("tactic.TacticCreator", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var choices = dd.m_choices;
                    if (choices is null || choices.Count == 0)
                    {
                        continue;
                    }

                    var labels = new List<string>();
                    for (var i = 0; i < choices.Count; i++)
                    {
                        labels.Add(ExtractChoiceText(choices[i]));
                    }

                    dropdownCandidates.Add((dd, labels));
                }
                catch { }
            }
        }

        // Match the visible options for this stage and dispatch on the control owning the selected label.
        var options = new List<(string Label, Action Select)>();
        foreach (var (group, labels) in radioCandidates.OrderByDescending(c => c.Labels.Count))
        {
            for (var i = 0; i < labels.Count; i++)
            {
                if (group.m_radioButtons[i]?.TryCast<SIRadioButton>() is not { } button ||
                    !button.enabledInHierarchy || string.IsNullOrWhiteSpace(labels[i])) continue;
                options.Add((labels[i], () => button.OnClickedOrSubmitted()));
            }
        }
        foreach (var (dropdown, labels) in dropdownCandidates)
        {
            for (var i = 0; i < labels.Count; i++)
            {
                var index = i;
                if (!string.IsNullOrWhiteSpace(labels[i]))
                    options.Add((labels[i], () => dropdown.OnSelectionChangedInternal(index)));
            }
        }
        if (options.Count == 0) return null;
        var available = options.Select(option => option.Label).ToList();
        var selected = MatchOptionIndex(available, wanted);
        if (selected < 0)
        {
            unavailableOptions = available.Distinct().ToArray();
            return null;
        }
        options[selected].Select();
        return options[selected].Label;
    }

    private static int MatchOptionIndex(List<string> labels, string wanted) =>
        Fm27AiAssistant.Core.Domain.TacticCreationRules.MatchWizardOptionIndex(labels, wanted);

    private static string ReadTacticCreatorOptionLabel(VisualElement? root)
    {
        if (root is null) return string.Empty;
        var parts = new List<string>();
        foreach (var te in FindElementsOfType<UnityEngine.UIElements.TextElement>(root))
        {
            try
            {
                var txt = BindingAccess.CleanRichText(te.text ?? string.Empty).Trim();
                if (!string.IsNullOrWhiteSpace(txt)) parts.Add(txt);
            }
            catch { }
        }

        if (parts.Count == 0) return string.Empty;
        var nonBadge = parts.FirstOrDefault(p =>
            !string.Equals(p, "建议", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(p, "推荐", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(p, "Recommended", StringComparison.OrdinalIgnoreCase));
        return nonBadge ?? parts[0];
    }

    private static bool TrySwitchTacticCreatorToAllTab()
    {
        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is null) continue;
            foreach (var btn in FindElementsOfType<SIButton>(doc.rootVisualElement))
            {
                try
                {
                    if (btn.panel is null || !btn.enabledInHierarchy || btn.worldBound.width <= 0) continue;
                    if (btn.name is null || !btn.name.Contains("navigation-tab", StringComparison.OrdinalIgnoreCase)) continue;
                    var text = ReadVisualElementLabel(btn).Trim();
                    if (!string.Equals(text, "所有", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(text, "All", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (btn.TryCast<SIRadioButton>() is { } rb)
                    {
                        rb.OnClickedOrSubmitted();
                        return true;
                    }
                    btn.SimulateButtonClick(false);
                    return true;
                }
                catch { }
            }
        }

        return false;
    }

    internal static string ReadVisualElementLabel(VisualElement? root)
    {
        if (root is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        foreach (var te in FindElementsOfType<UnityEngine.UIElements.TextElement>(root))
        {
            try
            {
                var txt = BindingAccess.CleanRichText(te.text ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    parts.Add(txt);
                }
            }
            catch { }
        }

        return parts.Count > 0 ? parts[0] : string.Empty;
    }

    private static bool TryPressButtonByPluginEvent(params string[] wantedEventIds)
    {
        var queue = BindingAccess.UiEvents;
        if (queue is null || wantedEventIds.Length == 0)
        {
            return false;
        }

        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is null)
            {
                continue;
            }

            foreach (var btn in FindElementsOfType<SIButton>(doc.rootVisualElement))
            {
                try
                {
                    if (btn.panel is null || !btn.enabledInHierarchy || btn.worldBound.width <= 0)
                    {
                        continue;
                    }

                    foreach (var list in GetEventLists(btn))
                    {
                        var events = list.Events;
                        if (events is null || events.Length == 0)
                        {
                            continue;
                        }

                        for (var i = 0; i < events.Length; i++)
                        {
                            var ctx = events[i];
                            if (ctx is null) continue;
                            var id = ReadEventContextId(ctx);
                            if (id is not null && wantedEventIds.Any(w => string.Equals(w, id, StringComparison.OrdinalIgnoreCase)))
                            {
                                queue.QueueEvents(list);
                                return true;
                            }
                        }
                    }
                }
                catch { }
            }
        }

        return false;
    }

    private static readonly Dictionary<string, Type?> ContextWrapperCache = new(StringComparer.Ordinal);
    private static readonly PropertyInfo[] ButtonEventListProps = typeof(SIButton)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.PropertyType == typeof(SI.Bindable.EventList) && !p.Name.Contains("k__BackingField"))
        .ToArray();

    private static IEnumerable<SI.Bindable.EventList> GetEventLists(SIButton btn)
    {
        foreach (var prop in ButtonEventListProps)
        {
            SI.Bindable.EventList? list = null;
            try { list = prop.GetValue(btn) as SI.Bindable.EventList; } catch { }
            if (list is not null && list.Count > 0)
            {
                yield return list;
            }
        }
    }

    internal static string? ReadEventContextId(EventContextBase ctx)
        => ReadEventProperty(ctx, "m_id")?.ToString() is { Length: > 0 } value && value != "None" ? value : null;

    internal static object? ReadEventProperty(EventContextBase ctx, string property)
    {
        try
        {
            var fullName = ctx.GetIl2CppType().FullName;
            if (string.IsNullOrEmpty(fullName)) return null;

            if (!ContextWrapperCache.TryGetValue(fullName, out var wrapperType))
            {
                wrapperType = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a =>
                    {
                        try { return a.GetType(fullName); } catch { return null; }
                    })
                    .FirstOrDefault(t => t is not null && typeof(Il2CppObjectBase).IsAssignableFrom(t));
                ContextWrapperCache[fullName] = wrapperType;
            }

            if (wrapperType is null) return null;
            var wrapped = Activator.CreateInstance(wrapperType, ctx.Pointer);
            return wrapperType.GetProperty(property, BindingFlags.Public | BindingFlags.Instance)?.GetValue(wrapped);
        }
        catch
        {
            return null;
        }
    }

    internal sealed record TrainingControl(TrainingSessionSlot Slot, SI.Bindable.EventList Events);

    internal static List<TrainingSessionSlot> ReadNativeTrainingCalendar(string currentDate)
    {
        var entries = TrainingCalendarControls();
        var firstDay = DateTime.TryParse(currentDate, out var today) ? today : DateTime.MinValue;
        return entries.Select(e => e.Slot).DistinctBy(s => (s.Date, s.SlotIndex))
            .Where(s => DateTime.TryParse(s.Date, out var date) && date >= firstDay &&
                (firstDay == DateTime.MinValue || date <= firstDay.AddDays(7)))
            .OrderBy(s => s.Date, StringComparer.Ordinal).ThenBy(s => s.SlotIndex).ToList();
    }

    internal static List<TrainingControl> TrainingCalendarControls()
    {
        var result = new List<TrainingControl>();
        var bindings = BindingAccess.Bindings;
        if (bindings is null) return result;
        var bound = false;
        foreach (var button in VisibleElements<VisualElement>())
        {
            foreach (var events in GetCalendarEventLists(button))
            {
                for (var index = 0; index < events.Events.Length; index++)
                {
                    var context = events.Events[index];
                    if (context is null || ReadEventContextId(context) != "EventFmxBeginTrainingWeekEditFromCard" ||
                        ReadEventProperty(context, "m_dataToSendBinding") is not BindingPath sent) continue;
                    var variable = sent.Path?.Split('.', 2)[0];
                    if (string.IsNullOrWhiteSpace(variable)) continue;
                    var sourceKey = context.SourceKey;
                    for (var node = bindings.GetNode(ref sourceKey); node is not null; node = node.Parent)
                    {
                        var record = FindChild(node, variable);
                        if (record?.Value is not { IsNull: false } value) continue;
                        var rootKey = record.Key;
                        var root = bindings.GetPathDebug(ref rootKey)?.TrimStart('.');
                        var managed = value.Get()?.TryCast<DynamicReference>();
                        var dateField = managed is null ? null : BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(managed, "Date"));
                        var slotField = managed is null ? null : BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(managed, "SessionIndex"));
                        if (!string.IsNullOrWhiteSpace(root))
                        {
                            if (string.IsNullOrWhiteSpace(dateField)) dateField = BindingAccess.TryReadOrBindString($"{root}.Date", ref bound);
                            if (string.IsNullOrWhiteSpace(slotField)) slotField = BindingAccess.TryReadOrBindString($"{root}.SessionIndex", ref bound);
                        }
                        var day = BindingAccess.ParsePackedDate(dateField)?.Day;
                        if (day is null && DateTime.TryParse(dateField, out var parsed)) day = parsed.Date;
                        if (day is not null && int.TryParse(slotField, out var slot) && slot is >= 0 and < 3)
                        {
                            var label = ReadVisualElementLabel(button);
                            if (string.IsNullOrWhiteSpace(label) && button.TryCast<SIButton>() is { } siButton)
                                label = BindingAccess.CleanRichText(siButton.text ?? string.Empty);
                            if (!string.IsNullOrWhiteSpace(label))
                                result.Add(new TrainingControl(new TrainingSessionSlot
                                {
                                    Date = day.Value.ToString("yyyy-MM-dd"), DayOfWeek = day.Value.DayOfWeek.ToString(),
                                    SlotIndex = slot, SessionName = label, IsLocked = !button.enabledInHierarchy,
                                    IsMatchSlot = label.Contains("Match", StringComparison.OrdinalIgnoreCase) || label.Contains("比赛"),
                                    IsRecoverySlot = label.Contains("Recovery", StringComparison.OrdinalIgnoreCase) ||
                                        label.Contains("Rest", StringComparison.OrdinalIgnoreCase) || label.Contains("恢复") || label.Contains("休息")
                                }, events));
                        }
                        break;
                    }
                }
            }
        }
        return result;
    }

    private static readonly Dictionary<string, (Type? Type, PropertyInfo[] Events)> CalendarControlTypes = new(StringComparer.Ordinal);

    private static IEnumerable<SI.Bindable.EventList> GetCalendarEventLists(VisualElement element)
    {
        var name = element.GetIl2CppType().FullName;
        if (string.IsNullOrEmpty(name)) yield break;
        if (!CalendarControlTypes.TryGetValue(name, out var shape))
        {
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(name))
                .FirstOrDefault(candidate => candidate is not null && typeof(VisualElement).IsAssignableFrom(candidate));
            var properties = type?.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType == typeof(SI.Bindable.EventList) && !p.Name.Contains("k__BackingField"))
                .ToArray() ?? Array.Empty<PropertyInfo>();
            shape = (type, properties);
            CalendarControlTypes[name] = shape;
        }
        if (shape.Type is null || shape.Events.Length == 0) yield break;
        object? typed;
        try { typed = Activator.CreateInstance(shape.Type, element.Pointer); }
        catch { yield break; }
        foreach (var property in shape.Events)
        {
            SI.Bindable.EventList? events;
            try { events = property.GetValue(typed) as SI.Bindable.EventList; }
            catch { continue; }
            if (events is { Count: > 0 }) yield return events;
        }
    }

    private static IReadOnlyNode? FindChild(IReadOnlyNode node, string name)
    {
        for (var child = node.FirstChild; child is not null; child = child.NextSibling)
            if (name.Equals(child.Name, StringComparison.OrdinalIgnoreCase)) return child;
        return null;
    }

    internal static IEnumerable<T> VisibleElements<T>() where T : VisualElement
    {
        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is not { } root) continue;
            foreach (var element in FindElementsOfType<T>(root))
            {
                if (element.panel is null || element.worldBound.width <= 1 || element.worldBound.height <= 1) continue;
                var shown = true;
                for (var parent = (VisualElement)element; parent is not null; parent = parent.parent)
                {
                    if (parent.resolvedStyle.display == DisplayStyle.None || parent.resolvedStyle.visibility == Visibility.Hidden)
                    {
                        shown = false;
                        break;
                    }
                }
                if (shown) yield return element;
            }
        }
    }

    private static bool IsTrainingSlot(ActionStep step, TrainingSessionSlot slot) =>
        slot.Date == step.Parameters.GetValueOrDefault("date") &&
        int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var index) && index == slot.SlotIndex;

    private static async Task<GameActionApplyResult> ExecuteTeamTrainingAsync(
        ActionStep step, GameSnapshot snapshot, CancellationToken ct)
    {
        GameActionApplyResult Failed(string message) => new() { ObservedStatus = VerificationStatus.Failed, Message = message };
        var desired = step.Parameters.GetValueOrDefault("sessionName", string.Empty);
        if (string.IsNullOrWhiteSpace(desired)) return Failed("缺少训练课程名称。");
        bool ValidContext()
        {
            var header = GameStateReader.CaptureLightHeaderOnMainThread();
            return header.Save.SaveBranchKey == snapshot.Save.SaveBranchKey && header.CurrentDate == snapshot.CurrentDate &&
                header.CanApplyWrites && !header.Match.IsDuringMatch && !HasVisibleTrainingEditor();
        }
        static bool Editable(TrainingSessionSlot slot) =>
            !slot.IsLocked && !slot.IsMatchSlot && !slot.IsRecoverySlot && !string.IsNullOrWhiteSpace(slot.SessionName);

        var initial = await MainThreadDispatcher.RunAsync(() =>
        {
            if (!ValidContext()) return (Ready: false, Visible: false, Existing: (TrainingSessionSlot?)null);
            var visible = TrainingCalendarControls().Any(entry => IsTrainingSlot(step, entry.Slot));
            if (visible) return (Ready: true, Visible: true, Existing: (TrainingSessionSlot?)null);
            // The global calendar can prove an existing setting even when its week is off screen.
            // This read does not authorize off-screen edits on newer builds.
            var bound = false;
            var slots = NativeTrainingCalendar.Read(snapshot.CurrentDate, ref bound).Where(slot => IsTrainingSlot(step, slot)).ToList();
            var existing = slots.Count == 1 && Editable(slots[0]) &&
                slots[0].SessionName.Equals(desired, StringComparison.OrdinalIgnoreCase) ? slots[0] : null;
            return (Ready: true, Visible: false, Existing: existing);
        }, ct);
        if (!initial.Ready) return Failed("存档状态已变化或训练编辑器尚未关闭。");
        if (initial.Existing is { } existing)
            return ExistingSettings.Session(existing.Date, existing.SlotIndex, existing.SessionName);
        if (!initial.Visible)
        {
            if (await NativeTeamTrainingWriter.TryExecuteAsync(step, snapshot, ct) is { } result)
                return result;
            if (!await MainThreadDispatcher.RunAsync(ValidContext, ct) ||
                !(await NativeScreenNavigation.NavigateAsync("training", null, ct)).Navigated)
                return Failed("未能打开训练总览，未提交课表修改。");
        }

        // PageReady describes the screen, not the target card. Never retain a control across frames.
        string? calendar = null;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (attempt > 0) await Task.Delay(200, ct);
            var card = await MainThreadDispatcher.RunAsync(() =>
            {
                if (!ValidContext()) return (Retry: false, Name: (string?)null);
                var controls = TrainingCalendarControls().Where(entry => IsTrainingSlot(step, entry.Slot)).ToList();
                if (controls.Count == 0) return (Retry: true, Name: (string?)null);
                var control = controls[0];
                var name = control.Slot.SessionName;
                if (!Editable(control.Slot) || controls.Any(other => !Editable(other.Slot) || other.Slot.SessionName != name))
                    return (Retry: false, Name: (string?)null);
                if (!name.Equals(desired, StringComparison.OrdinalIgnoreCase))
                {
                    if (!name.Equals(step.Diff.Before, StringComparison.OrdinalIgnoreCase) || BindingAccess.UiEvents is not { } queue)
                        return (Retry: false, Name: (string?)null);
                    queue.QueueEvents(control.Events);
                }
                return (Retry: false, Name: (string?)name);
            }, ct);
            if (card.Retry) continue;
            calendar = card.Name;
            break;
        }
        if (calendar is null) return Failed("未核实训练总览中的原日期、课次和可编辑状态，未提交修改。");
        if (calendar.Equals(desired, StringComparison.OrdinalIgnoreCase))
            return ExistingSettings.Session(step.Parameters["date"], int.Parse(step.Parameters["slotIndex"]), calendar);

        await Task.Delay(SettleDelayMs, ct);
        const string categoryList = "TrainingSessionCategoryOnlyDropdown";
        const string sessionList = "TrainingSessionsForCategoryDropdown";
        var categories = await MainThreadDispatcher.RunAsync(() => FindRadioGroup(categoryList)?.m_radioButtons?.Count
            ?? FindTrainingDropdown(categoryList)?.m_choices?.Count ?? 0, ct);
        for (var index = -1; index < categories; index++)
        {
            if (index >= 0)
            {
                var category = index;
                await MainThreadDispatcher.RunAsync(() =>
                {
                    if (ClickRadio(FindRadioGroup(categoryList), category)) return;
                    if (FindTrainingDropdown(categoryList) is { } dropdown) SelectDropdown(dropdown, category);
                }, ct);
                await Task.Delay(180, ct);
            }
            var picked = await MainThreadDispatcher.RunAsync(() =>
            {
                if (FindTrainingEditorEvents("EventFmxCommitTrainingWeekFromCard") is null) return false;
                var group = FindRadioGroup(sessionList);
                var groups = group is null ? VisibleElements<SIRadioGroup>() : new[] { group };
                var matches = new List<(SIRadioGroup Group, int Index)>();
                foreach (var candidate in groups)
                {
                    if (!candidate.enabledInHierarchy || candidate.m_radioButtons is not { } buttons) continue;
                    for (var row = 0; row < buttons.Count; row++)
                    {
                        if (ReadVisualElementLabel(buttons[row]).Trim().Equals(desired, StringComparison.OrdinalIgnoreCase))
                            matches.Add((candidate, row));
                    }
                }
                if (matches.Count == 1) return ClickRadio(matches[0].Group, matches[0].Index);
                var dropdown = FindTrainingDropdown(sessionList);
                if (dropdown?.m_choices is not { } choices) return false;
                for (var row = 0; row < choices.Count; row++)
                    if (ExtractChoiceText(choices[row]).Trim().Equals(desired, StringComparison.OrdinalIgnoreCase))
                        return SelectDropdown(dropdown, row);
                return false;
            }, ct);
            if (!picked) continue;
            await Task.Delay(180, ct);
            var submitted = await MainThreadDispatcher.RunAsync(() =>
            {
                var current = GameStateReader.CaptureLightHeaderOnMainThread();
                return current.Save.SaveBranchKey == snapshot.Save.SaveBranchKey && !current.Match.IsDuringMatch &&
                    current.CanApplyWrites && QueueTrainingEditorButton("EventFmxCommitTrainingWeekFromCard");
            }, ct);
            if (!submitted) return Failed("训练课表确认按钮不可用或存档状态已变化。");
            await Task.Delay(SettleDelayMs, ct);
            return await MainThreadDispatcher.RunAsync(() => ReadTeamTraining(step, calendar, submitted: true), ct);
        }
        await MainThreadDispatcher.RunAsync(() => QueueTrainingEditorButton("EventFmxCancelTrainingWeekEditFromCard"), ct);
        return Failed($"原生训练编辑器未找到课程「{desired}」。");
    }

    private static SIRadioGroup? FindRadioGroup(string items) =>
        VisibleElements<SIRadioGroup>().FirstOrDefault(g => g.enabledInHierarchy &&
            g.ItemsBinding?.Path?.EndsWith(items, StringComparison.Ordinal) == true);

    private static SIDropdown? FindTrainingDropdown(string items)
    {
        var commit = TrainingEditorControls("EventFmxCommitTrainingWeekFromCard").FirstOrDefault();
        if (commit.Element is null) return null;
        var category = items == "TrainingSessionCategoryOnlyDropdown";
        var identifier = category ? "TrainingSessionCategory" : "TrainingSessionsForCategory";
        for (var root = commit.Element.parent; root is not null; root = root.parent)
        {
            var dropdowns = FindElementsOfType<SIDropdown>(root).Where(d => d.enabledInHierarchy && d.m_choices is { Count: > 0 }).ToList();
            var known = dropdowns.FirstOrDefault(d =>
                d.SelectionValueBinding?.Path?.Contains(identifier, StringComparison.OrdinalIgnoreCase) == true);
            if (known is not null) return known;
            if (dropdowns.Count == 1 && category) return dropdowns[0];
            if (dropdowns.Count > 1) break;
        }
        return null;
    }

    internal static bool HasVisibleTrainingEditor() =>
        FindTrainingEditorEvents("EventFmxCommitTrainingWeekFromCard") is not null;

    private static SI.Bindable.EventList? FindTrainingEditorEvents(string id) =>
        TrainingEditorControls(id).FirstOrDefault().Events;

    private static IEnumerable<(VisualElement Element, SI.Bindable.EventList Events)> TrainingEditorControls(string id)
    {
        foreach (var element in VisibleElements<VisualElement>().Where(element => element.enabledInHierarchy))
        {
            foreach (var events in GetCalendarEventLists(element))
            {
                for (var index = 0; index < events.Events.Length; index++)
                    if (events.Events[index] is { } context && ReadEventContextId(context) == id)
                    {
                        yield return (element, events);
                        break;
                    }
            }
        }
    }

    private static bool QueueTrainingEditorButton(string id)
    {
        if (BindingAccess.UiEvents is not { } queue || FindTrainingEditorEvents(id) is not { } events) return false;
        queue.QueueEvents(events);
        return true;
    }

    private static bool SelectDropdown(SIDropdown dropdown, int index)
    {
        if (dropdown.m_choices is not { } choices || index < 0 || index >= choices.Count) return false;
        dropdown.OnSelectionChangedInternal(index);
        if (dropdown.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);
        return true;
    }

    private static bool ClickRadio(SIRadioGroup? group, int index)
    {
        if (group?.m_radioButtons is not { } buttons || index < 0 || index >= buttons.Count ||
            buttons[index]?.TryCast<SIRadioButton>() is not { enabledInHierarchy: true } button) return false;
        button.OnClickedOrSubmitted();
        return true;
    }

    private static GameActionApplyResult ReadTeamTraining(ActionStep step, string? before, bool submitted)
    {
        var actual = TrainingCalendarControls().FirstOrDefault(entry => IsTrainingSlot(step, entry.Slot))?.Slot.SessionName;
        return VerifyTeamTraining(step, before, actual, submitted);
    }

    private static GameActionApplyResult VerifyTeamTraining(ActionStep step, string? before, string? actual, bool submitted)
    {
        var matched = actual is not null &&
            string.Equals(actual, step.Parameters.GetValueOrDefault("sessionName"), StringComparison.OrdinalIgnoreCase);
        return new GameActionApplyResult
        {
            Submitted = submitted, ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = matched ? $"训练日历回读确认：{actual}" : $"训练日历尚未确认该课次：{actual ?? "未读到"}。",
            ReadbackBefore = before, ReadbackAfter = actual
        };
    }

    private static bool PrepareRoleBinding(int slotIndex, bool withoutBall)
    {
        var bound = false;
        var scope = $"fm27ai.g{GameStateReader.PullGen}.role.{slotIndex}.{(withoutBall ? "oop" : "ip")}";
        BindingAccess.TryCopyNode($"{scope}.Boolean", "const.True", ref bound);
        BindingAccess.TryCopyNode($"{scope}.InPossession", withoutBall ? "const.False" : "const.True", ref bound);
        BindingAccess.TryCopyNode($"{scope}.team", "Human.Team", ref bound);
        BindingAccess.TrySetIntNode($"{scope}.TeamSelectionIndex", slotIndex);
        var path = $"{scope}.team.Tactic.PositionRole";
        BindingAccess.TryGetOrBindValue(path, ref bound);
        BindingAccess.TryGetOrBindValue($"{scope}.team.Tactic.AvailableRolesDropdown", ref bound);
        BindingAccess.TryGetOrBindValue($"{scope}.team.Tactic", ref bound);
        return true;
    }

    /// <summary>
    /// Pre-match IP/OOP role write. Gated on a visible SIDropdown whose event is RoleOption and
    /// whose bound Position carries the exact TeamSelectionIndex; the dropdown's current selection
    /// must also match the snapshot role. If any of those proofs is missing we refuse instead of
    /// guessing, because a wrong role list belongs to another slot or phase.
    /// </summary>
    private static async Task<GameActionApplyResult> ExecutePreMatchRoleAsync(
        ActionStep step, GameSnapshot expected,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var slotIndex) || slotIndex is < 0 or > 10)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = "缺少有效的首发 slotIndex（0-10）。"
            };
        }

        var phase = (step.Parameters.GetValueOrDefault("phase") ?? "ip").Trim().ToLowerInvariant();
        if (phase is not ("ip" or "oop"))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Failed, Message = "phase 须为 ip 或 oop。" };
        var withoutBall = phase == "oop";
        var wantedRole = (step.Parameters.GetValueOrDefault("role") ?? step.Parameters.GetValueOrDefault("value") ?? string.Empty).Trim();
        if (wantedRole.Length == 0)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = "缺少目标角色 role/value。"
            };
        }

        // A freshly-created virtual role scope is not writable until the binding tree has resolved it.
        // Bind it first, wait one frame, then write on the same scope.
        await MainThreadDispatcher.RunAsync(() => PrepareRoleBinding(slotIndex, withoutBall), cancellationToken);
        await Task.Delay(320, cancellationToken);

        ulong beforeMask = 0;
        var unavailable = false;
        var submit = await MainThreadDispatcher.RunAsync<(bool Submitted, string? Error, string? Before, string? RoleCode)>(() =>
        {
            var snap = GameStateReader.CaptureOnMainThread();
            var slot = snap.Tactic.Starters.FirstOrDefault(s => s.SlotIndex == slotIndex);
            if (slot is null)
            {
                return (false, $"当前战术未读到槽位 {slotIndex}，请打开 FM27 战术页后重试。", null, null);
            }
            if (!SameLineupContext(expected, snap) || !snap.CanApplyWrites || step.TargetPlayerId is not > 0 || step.TargetPlayerId != slot.PlayerId)
                return (false, "场景或槽位球员已变更，请重新生成角色提案。", null, null);

            var currentRole = withoutBall ? slot.OutOfPossessionRole : slot.InPossessionRole;
            if (string.IsNullOrWhiteSpace(currentRole))
            {
                return (false, $"槽位 {slotIndex} 当前{(withoutBall ? "无球" : "有球")}角色未读回，无法安全匹配角色下拉。", null, null);
            }

            var dummyBound = false;
            var roleScope = $"fm27ai.g{GameStateReader.PullGen}.role.{slotIndex}.{(withoutBall ? "oop" : "ip")}";
            BindingAccess.TryCopyNode($"{roleScope}.Boolean", "const.True", ref dummyBound);
            BindingAccess.TryCopyNode($"{roleScope}.InPossession",
                withoutBall ? "const.False" : "const.True", ref dummyBound);
            BindingAccess.TryCopyNode($"{roleScope}.team", "Human.Team", ref dummyBound);
            BindingAccess.TrySetIntNode($"{roleScope}.TeamSelectionIndex", slotIndex);
            var rolePath = $"{roleScope}.team.Tactic.PositionRole";
            BindingAccess.TryReadOrBindString(rolePath, ref dummyBound);

            var options = GameStateReader.ReadSlotRoleChoices($"{roleScope}.team.Tactic.AvailableRolesDropdown", withoutBall);
            if (!GameStateReader.TryResolveRoleMask(wantedRole, withoutBall, out var roleMask) ||
                (options.Count > 0 && !options.ContainsKey(roleMask)))
            {
                unavailable = options.Count > 0;
                var offered = string.Join("、", options.Select(item => $"{item.Value}({item.Key})"));
                return (false, $"该阶段、位置的原生菜单未提供角色「{wantedRole}」。可用选项：{offered}", currentRole, null);
            }

            var existingCode = GameStateReader.ReadNativeRoleCode(slotIndex, withoutBall);
            beforeMask = GameStateReader.ReadRoleBits(existingCode);
            if (roleMask > 0 && beforeMask == roleMask)
                return (false, "目标角色已经生效。", currentRole, roleMask.ToString());

            if (options.ContainsKey(roleMask) && BindingAccess.TrySetNumericNode(rolePath, unchecked((long)roleMask)))
            {
                Plugin.Log?.LogInfo($"[Fm27AiAssistant] Direct pre-match role binding slot {slotIndex} {(withoutBall ? "OOP" : "IP")} {currentRole} -> mask={roleMask}");
                return (true, null, currentRole, roleMask.ToString());
            }

            var queue = BindingAccess.UiEvents;
            if (queue is null)
            {
                return (false, "UIEventQueue 不可用。", currentRole, null);
            }

            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (doc?.rootVisualElement is null || !doc.gameObject.activeInHierarchy)
                {
                    continue;
                }

                foreach (var dropdown in FindElementsOfType<SIDropdown>(doc.rootVisualElement))
                {
                    if (dropdown.panel is null || !dropdown.enabledInHierarchy || !dropdown.visible ||
                        dropdown.worldBound.width <= 0 || dropdown.m_choices is not { Count: > 0 } choices)
                    {
                        continue;
                    }

                    SI.Bindable.EventList? events;
                    try { events = dropdown.SelectionEvents; } catch { continue; }
                    if (events is null || GameStateReader.ReadRoleContext(dropdown) != (slotIndex, !withoutBall))
                    {
                        continue;
                    }

                    for (var i = 0; i < choices.Count; i++)
                    {
                        var (roleCode, label) = GameStateReader.ExtractRoleBitAndLabel(choices[i]);
                        if (!RoleCodeMatches(roleCode, roleMask))
                        {
                            continue;
                        }

                        beforeMask = GameStateReader.ReadRoleBits(GameStateReader.ReadNativeRoleCode(slotIndex, withoutBall));
                        if (beforeMask == roleMask)
                            return (false, "目标角色已经生效。", currentRole, roleMask.ToString());
                        dropdown.OnSelectionChangedInternal(i);
                        queue.QueueEvents(events);
                        Plugin.Log?.LogInfo($"[Fm27AiAssistant] Pre-match role slot {slotIndex} {(withoutBall ? "OOP" : "IP")} {currentRole} -> {label}");
                        return (true, null, currentRole, roleCode);
                    }
                }
            }

            return (false,
                $"无法确认槽位 {slotIndex} 的{(withoutBall ? "无球" : "有球")}角色下拉（需可见 RoleOption 事件且绑定 Position.TeamSelectionIndex）。请在 FM27 战术页选中该槽位后重试。",
                currentRole, null);
        }, cancellationToken);

        if (!submit.Submitted && submit.RoleCode is null)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = unavailable ? VerificationStatus.Rejected : VerificationStatus.Failed,
                Message = submit.Error ?? "赛前角色写入失败。",
                ReadbackBefore = submit.Before
            };
        }

        await Task.Delay(SettleDelayMs, cancellationToken);
        return await MainThreadDispatcher.RunAsync(() =>
        {
            var snap = GameStateReader.CaptureOnMainThread();
            var slot = snap.Tactic.Starters.FirstOrDefault(s => s.SlotIndex == slotIndex);
            var actual = slot is null ? null : withoutBall ? slot.OutOfPossessionRole : slot.InPossessionRole;
            var actualCode = GameStateReader.ReadNativeRoleCode(slotIndex, withoutBall);
            var matched = SameLineupContext(expected, snap) && slot?.PlayerId == step.TargetPlayerId &&
                !string.IsNullOrWhiteSpace(actual) && ulong.TryParse(submit.RoleCode, out var expectedMask) &&
                RoleCodeMatches(actualCode, expectedMask);
            if (!submit.Submitted)
            {
                // Opening role choices can populate the translation cache between the two reads.
                // Keep both labels and prove identity using the native role bits from each read.
                if (matched && beforeMask > 0 && beforeMask.ToString() == submit.RoleCode)
                    return ExistingSettings.Confirmed(actual!, "目标角色已经生效。", new
                    {
                        slotIndex, phase, role = wantedRole, observedPlayerId = slot!.PlayerId, roleName = actual,
                        beforeRoleName = submit.Before, beforeMask = beforeMask.ToString(),
                        requestedMask = submit.RoleCode, observedMask = GameStateReader.ReadRoleBits(actualCode).ToString()
                    }) with { ReadbackBefore = submit.Before };
                return new GameActionApplyResult
                {
                    ObservedStatus = VerificationStatus.Unverified, ReadbackBefore = submit.Before, ReadbackAfter = actual,
                    Message = "复查时无法确认同一球员与目标角色，未提交角色变更。"
                };
            }
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = matched ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = matched
                    ? $"槽位 {slotIndex} {(withoutBall ? "无球" : "有球")}角色已回读确认：{actual}。"
                    : $"已提交角色变更，但槽位 {slotIndex} 回读仍为 {actual ?? "未读到"}，请核对 FM27 战术页。",
                ReadbackBefore = submit.Before,
                ReadbackAfter = actual
            };
        }, cancellationToken);
    }

    private static bool RoleCodeMatches(string? actual, ulong expected) =>
        expected > 0 && GameStateReader.ReadRoleBits(actual) == expected;

    private static async Task<GameActionApplyResult> ExecuteIndividualTrainingAsync(
        ActionStep step,
        CancellationToken cancellationToken)
    {
        var clear = step.Kind == AssistantActionKind.ClearIndividualTraining;
        if (!clear && !string.IsNullOrWhiteSpace(step.Parameters.GetValueOrDefault("bindingPath")))
            return await ExecuteBoundPropertyOrDropdownAsync(step, cancellationToken);

        var wantedFocus = IndividualTrainingRules.RequestedValue(step);
        var rawPart = step.Parameters.GetValueOrDefault("part", "focus").Trim().ToLowerInvariant();
        if (step.TargetPlayerId is not > 0 || rawPart is not ("focus" or "role" or "position" or "oop" or "intensity") ||
            string.IsNullOrWhiteSpace(wantedFocus))
            return IndividualTrainingRules.Unsubmitted(step, null, null, false, "请检查球员编号、训练项目和目标值。");

        var playerId = step.TargetPlayerId.Value;
        var part = IndividualTrainingRules.NormalizePart(rawPart);
        Task<IndividualTrainingRecord?> ReadPlan() => MainThreadDispatcher.RunAsync(() =>
            GameStateReader.CaptureOnMainThread().Training.IndividualPlans.FirstOrDefault(p => p.PlayerId == playerId),
            cancellationToken);

        var before = await ReadPlan();
        var beforeText = before is null ? null : IndividualTrainingRules.ExtractPartValue(before, part);
        if (IndividualTrainingRules.MatchesStep(step, before))
            return IndividualTrainingRules.Verify(step, before, beforeText, submitted: false);

        int? intensity = null;
        string? nativeDetail = null;
        if (part == IndividualTrainingRules.Intensity)
        {
            if (!int.TryParse(wantedFocus, out var code) || code is < -1 or > 2 ||
                before?.CanEditIntensity != true || before.IntensityCode is null)
                return IndividualTrainingRules.Unsubmitted(step, beforeText, null, false, "强度不可编辑或目标强度无效。");
            intensity = code;

            // Warm the option lists while FM27 is still loading them. A loaded list that has no match must not be polled again.
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var probe = await MainThreadDispatcher.RunAsync(() =>
                    ReadIndividualTrainingChoice(playerId, part,
                        null, intensity, matchNone: false), cancellationToken);
                if (probe.Data is not null || probe.ListLoaded) break;
                await Task.Delay(250, cancellationToken);
            }

            var native = await MainThreadDispatcher.RunAsync<(bool Submitted, string? Detail)>(() =>
            {
                var choice = ReadIndividualTrainingChoice(playerId, part,
                    null, intensity, matchNone: false);
                if (choice.Target is not null && choice.Data is not null && BindingAccess.Interop is { } interop)
                {
                    interop.SendEvent(ResolveInteropEventId(part), choice.Target, choice.Data);
                    return (true, (string?)null);
                }
                return (false, choice.Detail);
            }, cancellationToken);

            if (native.Submitted)
            {
                await Task.Delay(SettleDelayMs, cancellationToken);
                // A delayed readback must never fall through to a second submission.
                return IndividualTrainingRules.Verify(step, await ReadPlan(), beforeText, submitted: true);
            }
            nativeDetail = native.Detail;
        }

        // Only a dropdown explicitly bound to this player and training field may emit a selection.
        Task<TrainingMenuResult> TrySubmit() => MainThreadDispatcher.RunAsync(() =>
            TrySubmitIndividualTrainingDropdownOnMainThread(part, playerId, wantedFocus, intensity, clear && intensity is null),
            cancellationToken);
        var dropdown = await TrySubmit();
        string? navigationDetail = null;
        if (!dropdown.Submitted && !dropdown.Unavailable)
        {
            var navigation = await NativeScreenNavigation.OpenPlayerTrainingAsync(playerId.ToString(), cancellationToken, part);
            if (!navigation.Navigated) navigationDetail = navigation.Message;
            for (var retry = 0; retry < 6 && !dropdown.Submitted && !dropdown.Unavailable; retry++)
            {
                await Task.Delay(300, cancellationToken);
                dropdown = await TrySubmit();
            }
        }

        if (!dropdown.Submitted)
        {
            var suffix = string.Join(string.Empty, new[]
            {
                string.IsNullOrWhiteSpace(nativeDetail) ? string.Empty : $"（原生诊断：{nativeDetail}）",
                string.IsNullOrWhiteSpace(navigationDetail) ? string.Empty : $"（导航诊断：{navigationDetail}）",
                string.IsNullOrWhiteSpace(dropdown.Detail) ? string.Empty : $"（下拉诊断：{dropdown.Detail}）"
            });
            return IndividualTrainingRules.Unsubmitted(step, beforeText, dropdown.BoundPlayerId, dropdown.Unavailable, suffix);
        }

        await Task.Delay(SettleDelayMs, cancellationToken);
        return IndividualTrainingRules.Verify(step, await ReadPlan(), beforeText, submitted: true, dropdown.BoundPlayerId);
    }

    private readonly record struct TrainingMenuResult(bool Submitted, int? BoundPlayerId, string Detail, bool Unavailable);

    private static TrainingMenuResult TrySubmitIndividualTrainingDropdownOnMainThread(
        string part, int playerId, string wantedFocus, int? intensity, bool matchNone)
    {
        var queue = BindingAccess.UiEvents;
        if (queue is null) return new(false, null, "UIEventQueue unavailable", false);
        var isIntensity = IndividualTrainingRules.NormalizePart(part) == IndividualTrainingRules.Intensity;

        var candidates = new List<(SIDropdown Dropdown, SI.Bindable.EventList Events, int? BoundPlayerId)>();
        var diag = new List<string>();

        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is null) continue;

            foreach (var dropdown in FindElementsOfType<SIDropdown>(doc.rootVisualElement))
            {
                if (dropdown.panel is null || !dropdown.enabledInHierarchy || !NativeUiTableHelper.IsShown(dropdown)) continue;

                SI.Bindable.EventList? events;
                try { events = dropdown.SelectionEvents; } catch { continue; }
                if (events is null || events.Count == 0) continue;

                if (!IsTrainingMenu(events, part) || dropdown.m_choices is null) continue;
                var boundId = ReadTrainingPlayerId(dropdown, events, out var identity);
                candidates.Add((dropdown, events, boundId));
                if (diag.Count < 4)
                    diag.Add($"id={boundId?.ToString() ?? "null"},choices={dropdown.m_choices.Count},owner={identity}");
            }
        }

        if (!IndividualTrainingRules.HasSingleTargetMenu(playerId, candidates.Select(c => c.BoundPlayerId)))
            return new(false, candidates.Count == 1 ? candidates[0].BoundPlayerId : null,
                candidates.Count == 0 ? "no matching dropdown" : string.Join("; ", diag), false);

        var menu = candidates.Single(c => c.BoundPlayerId == playerId);
        var sample = new List<string>();
        var choices = new List<(string Label, bool Disabled)>();
        var selected = -1;
        var items = menu.Dropdown.m_choices!;
        for (var i = 0; i < items.Count; i++)
        {
            var choice = items[i];
            var label = ExtractChoiceText(choice).Trim();
            var code = ReadDropdownChoiceCode(choice);
            var disabled = IsDropdownChoiceDisabled(choice);
            if (choices.Count < 64)
            {
                choices.Add((label, disabled));
                sample.Add($"{code?.ToString() ?? "?"}:{label}({(disabled ? "dis" : "ok")})");
            }
            var matches = matchNone
                ? IndividualTrainingRules.IsExplicitClearLabel(label)
                : intensity is { } wantedCode
                    ? code == wantedCode
                    : IndividualTrainingRules.MatchesChoiceLabel(label, wantedFocus);
            if (!matches || disabled) continue;
            if (selected >= 0) return new(false, playerId, "multiple matching choices", false);
            selected = i;
        }
        if (selected < 0)
        {
            if (sample.Count > 0) diag.Add($"seen=[{string.Join(", ", sample)}]");
            var unavailable = !isIntensity && IndividualTrainingRules.IsUnavailableChoice(
                playerId, menu.BoundPlayerId, 1, wantedFocus, items.Count, choices);
            return new(false, playerId, string.Join("; ", diag), unavailable);
        }

        if (ReadTrainingPlayerId(menu.Dropdown, menu.Events, out _) != playerId)
            return new(false, null, "training target changed", false);
        menu.Dropdown.OnSelectionChangedInternal(selected);
        queue.QueueEvents(menu.Events);
        return new(true, playerId, string.Empty, false);
    }

    internal static uint ResolveInteropEventId(string part) => (uint)(IndividualTrainingRules.NormalizePart(part) switch
    {
        IndividualTrainingRules.Role => FM.GamePlugin.InteropEventIDs.EventFmxPlayerTrainingPositionChanged,
        IndividualTrainingRules.Oop => FM.GamePlugin.InteropEventIDs.EventFmxPlayerOOPTrainingRoleChanged,
        IndividualTrainingRules.Intensity => FM.GamePlugin.InteropEventIDs.EventFmxPlayerTrainingIntensityLevelChanged,
        _ => FM.GamePlugin.InteropEventIDs.EventFmxPlayerTrainingFocusChanged
    });

    /// <summary>
    /// Page-independent read of one option row from a player's native <c>PlayerTraining</c> Interop list.
    /// <paramref name="matchNone"/> requires a named clear option,
    /// otherwise <paramref name="wantedCode"/> wins over <paramref name="wantedLabel"/>.
    /// </summary>
    internal static (SI.Interop.InteropReference? Target, TypedValue? Data, string? ChosenLabel, bool ListLoaded, string Detail)
        ReadIndividualTrainingChoice(int playerId, string part, string? wantedLabel, int? wantedCode, bool matchNone)
    {
        var bound = false;
        var person = GameStateReader.VerifiedSquadPersonPath(playerId, ref bound);
        if (person is null) return (null, null, null, false, "player reference unavailable");

        var scope = $"fm27ai.g{GameStateReader.PullGen}.individualTraining{playerId}";
        var hasTeam = BindingAccess.TryCopyNode(scope + ".team", "Human.Team", ref bound);
        var hasHuman = BindingAccess.TryCopyNode(scope + ".human", "Human", ref bound);
        var hasJudge = BindingAccess.TryCopyNode(scope + ".Judge", "Human.Team.Manager", ref bound) ||
                       BindingAccess.TryCopyNode(scope + ".Judge", "Human", ref bound);
        var hasPerson = BindingAccess.TryCopyNode(scope + ".person", person, ref bound);
        if (!hasTeam || !hasHuman || !hasJudge || !hasPerson)
            return (null, null, null, false, $"ctx team={hasTeam},human={hasHuman},judge={hasJudge},person={hasPerson}");

        var path = scope + ".person.PlayerTraining";
        var normalized = IndividualTrainingRules.NormalizePart(part);

        // FM27 commits focus / position / OOP through distinct InteropReference sub-objects under PlayerTraining,
        // so try the part's own sub-object first and only fall back to PlayerTraining itself.
        var targetSubpath = IndividualTrainingRules.GetInteropTargetSubpath(normalized);
        SI.Interop.InteropReference? target = null;
        if (targetSubpath is not null)
        {
            target = BindingAccess.TryGetOrBindValue(path + "." + targetSubpath, ref bound)?.Get()
                ?.TryCast<SI.Interop.InteropReference>();
        }
        target ??= BindingAccess.TryGetOrBindValue(path, ref bound)?.Get()?.TryCast<SI.Interop.InteropReference>();
        if (target is null)
            return (null, null, null, false, "PlayerTraining target pending");

        var candidates = IndividualTrainingRules.GetInteropListCandidatePaths(normalized);
        var loaded = false;
        var counts = new List<string>();
        foreach (var relative in candidates)
        {
            var entries = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(path + "." + relative, ref bound));
            if (entries is null || entries.Count == 0)
            {
                counts.Add($"{relative}=none");
                continue;
            }

            loaded = true;
            counts.Add($"{relative}={entries.Count}");
            var seen = new List<string>();
            var matched = FindIndividualTrainingChoiceRow(entries, wantedLabel, wantedCode, matchNone, seen);
            if (matched is { } found)
                return (target, found.Data, found.Label, true, string.Empty);

            return (target, null, null, true, $"{normalized}: {string.Join(", ", counts)}, seen=[{string.Join(", ", seen)}]");
        }

        return (target, null, null, loaded, $"{normalized}: {string.Join(", ", counts)}");
    }

    private static (TypedValue Data, string? Label)? FindIndividualTrainingChoiceRow(
        Il2CppSystem.Collections.Generic.List<TypedValue>? rows,
        string? wantedLabel,
        int? wantedCode,
        bool matchNone,
        List<string>? seen)
    {
        if (rows is null) return null;
        for (var i = 0; i < rows.Count; i++)
        {
            var entry = rows[i];
            if (entry is null || entry.IsNull) continue;
            var outer = entry.Get()?.TryCast<DynamicReference>();
            if (outer is null) continue;

            var rowVal = BindingAccess.TryGetDynamicProperty(outer, "RowData");
            var rowRec = rowVal?.Get()?.TryCast<DynamicReference>();
            var effective = rowRec ?? outer;
            var disabled = BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(outer, "Disabled")) == "True" ||
                           (rowRec is not null && BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(rowRec, "Disabled")) == "True");
            var code = BindingAccess.ReadNumericValue(BindingAccess.TryGetDynamicProperty(effective, "PropertyValue"))
                       ?? BindingAccess.ReadNumericValue(BindingAccess.TryGetDynamicProperty(outer, "PropertyValue"));
            var label = ExtractChoiceText(rowVal is { IsNull: false } ? rowVal : entry).Trim();
            if (label.Contains("DynamicReference", StringComparison.Ordinal) ||
                label.Contains("TypedValue", StringComparison.Ordinal))
            {
                label = string.Empty;
            }

            if (seen is not null && seen.Count < 12)
                seen.Add($"{code?.ToString() ?? "?"}:{(label.Length == 0 ? "?" : label)}({(disabled ? "dis" : "ok")})");

            if (!disabled && RowMatchesChoice(code, label, wantedLabel, wantedCode, matchNone))
                return (TypedValue.CreateCopyFrom(rowVal is { IsNull: false } ? rowVal : entry), label);

            var children = BindingAccess.TryGetValueList(BindingAccess.TryGetDynamicProperty(outer, "ChildList"));
            if (children is { Count: > 0 })
            {
                var nested = FindIndividualTrainingChoiceRow(children, wantedLabel, wantedCode, matchNone, seen);
                if (nested is not null) return nested;
            }
        }

        return null;
    }

    private static bool RowMatchesChoice(int? code, string label, string? wantedLabel, int? wantedCode,
        bool matchNone)
    {
        if (matchNone) return IndividualTrainingRules.IsExplicitClearLabel(label);
        if (wantedCode.HasValue) return code == wantedCode.Value;
        return IndividualTrainingRules.MatchesChoiceLabel(label, wantedLabel ?? string.Empty);
    }

    internal static bool IsTrainingMenu(SI.Bindable.EventList events, string? part)
    {
        var target = part is null ? null : IndividualTrainingRules.GetInteropEventName(part);
        try
        {
            for (var i = 0; i < events.Events.Length; i++)
            {
                var ctx = events.Events[i];
                if (ctx is null) continue;
                var id = ReadEventContextId(ctx) ?? ctx.ToString() ?? string.Empty;
                if (target is not null
                        ? id.Contains(target, StringComparison.OrdinalIgnoreCase)
                        : id.Contains("EventFmxPlayerTraining", StringComparison.OrdinalIgnoreCase) ||
                          id.Contains("EventFmxPlayerOOPTraining", StringComparison.OrdinalIgnoreCase)) return true;
                if (part == IndividualTrainingRules.Intensity &&
                    ctx.TryCast<FM.UI.TeamTrainingChangeEventContext>()?.m_singleTrainingID ==
                        FM.GamePlugin.InteropEventIDs.EventFmxPlayerTrainingIntensityLevelChanged) return true;
            }
        }
        catch { }
        return false;
    }

    internal static int? ReadTrainingPlayerId(SIDropdown dropdown, SI.Bindable.EventList events, out string detail)
    {
        detail = "no binding subsystem";
        var bindings = BindingAccess.Bindings;
        if (bindings is null) return null;
        var key = dropdown.m_selectionValueBindingKey;
        var bound = false;
        var written = bindings.GetNode(ref key);
        var sources = new List<IReadOnlyNode>();
        if (written is not null) sources.Add(written);
        for (var i = 0; i < events.Events.Length; i++)
        {
            if (events.Events[i] is not { } context) continue;
            var source = context.SourceKey;
            if (bindings.GetNode(ref source) is { } node) sources.Add(node);
        }
        var owners = new List<(int? Reference, string? OwnerId, string? CardId)>();
        foreach (var source in sources)
        {
            for (var ancestor = source; ancestor is not null; ancestor = ancestor.Parent)
            {
                var person = FindChild(ancestor, "person") ?? FindChild(ancestor, "player");
                if (person is not { Value: { IsNull: false } value }) continue;
                if (value.Get()?.TryCast<FM.UI.PersonReference>() is { } owner)
                {
                    // Only pin the person from this live control. Never fill a missing
                    // binding from the requested ID, current squad order or a player name.
                    var card = BindingAccess.FormatTypedValue(FindChild(person, "UniqueId")?.Value);
                    owners.Add((owner.CombinedIndexAndType, ReadTrainingOwnerId(owner, ref bound), card));
                }
                else
                {
                    // Some controls expose a record with a direct UniqueId instead.
                    var personKey = person.Key;
                    var prefix = bindings.GetPathDebug(ref personKey)?.TrimStart('.');
                    var id = string.IsNullOrWhiteSpace(prefix) ? null :
                        BindingAccess.TryReadOrBindString($"{prefix}.UniqueId", ref bound);
                    owners.Add((null, id, null));
                }
                break;
            }
        }
        detail = owners.Count == 0 ? $"no person in {sources.Count} sources" :
            string.Join(", ", owners.Distinct().Take(3).Select(o => o.Reference.HasValue
                ? $"person={o.OwnerId ?? "pending"},card={(string.IsNullOrEmpty(o.CardId) ? "absent" : o.CardId)}"
                : $"record={o.OwnerId ?? "unknown"}"));
        return IndividualTrainingRules.ResolveMenuOwner(owners);
    }

    private static string? ReadTrainingOwnerId(FM.UI.PersonReference owner, ref bool bound)
    {
        var reference = owner.CombinedIndexAndType;
        var path = IndividualTrainingRules.MenuOwnerPath(GameStateReader.PullGen, reference);
        var pinned = BindingAccess.TryGetValue(path);
        if (pinned is null)
        {
            if (!BindingAccess.TrySetNode(path, TypedValue.Create(owner))) return null;
            pinned = BindingAccess.TryGetValue(path);
        }
        if (pinned?.Get()?.TryCast<FM.UI.PersonReference>()?.CombinedIndexAndType != reference) return null;
        return BindingAccess.TryReadOrBindString(path + ".UniqueId", ref bound);
    }

    internal static bool IsDropdownChoiceDisabled(TypedValue? choice)
    {
        if (choice is null || choice.IsNull) return true;
        if (choice.Get()?.TryCast<DynamicReference>() is not { } outer) return false;
        var row = BindingAccess.TryGetDynamicProperty(outer, "RowData")?.Get()?.TryCast<DynamicReference>();
        return BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(outer, "Disabled")) == "True" ||
            row is not null && BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(row, "Disabled")) == "True";
    }

    private static int? ReadDropdownChoiceCode(TypedValue? choice)
    {
        if (choice?.Get()?.TryCast<DynamicReference>() is not { } outer) return null;
        var row = BindingAccess.TryGetDynamicProperty(outer, "RowData")?.Get()?.TryCast<DynamicReference>() ?? outer;
        return int.TryParse(BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(row, "PropertyValue")), out var code)
            ? code : null;
    }

    internal static string ExtractChoiceText(TypedValue? row, int depth = 0)
    {
        if (row is null || row.IsNull || depth > 5)
        {
            return string.Empty;
        }

        try
        {
            if (row.Get()?.TryCast<DynamicReference>() is { } rec)
            {
                foreach (var key in new[] { "RowData", "DisplayValue", "TacticsRoleName", "ActionTitle", "PanelTitle", "Name", "Text", "Title", "Label", "Description" })
                {
                    if (BindingAccess.TryGetDynamicProperty(rec, key) is not { } field) continue;
                    var value = ExtractChoiceText(field, depth + 1);
                    if (!string.IsNullOrWhiteSpace(value)) return value;
                }
                foreach (var (k, v) in BindingAccess.ReadDynamicRecordFields(rec))
                {
                    if (k is "Disabled" or "Selected" or "PropertyValue" or "ChildList" or "Index" or "IsEnabled")
                        continue;
                    if (BindingAccess.TryGetDynamicProperty(rec, k) is { } sub && sub.Get()?.TryCast<DynamicReference>() is not null)
                    {
                        var nested = ExtractChoiceText(sub, depth + 1);
                        if (!string.IsNullOrWhiteSpace(nested)) return nested;
                    }
                    if (!string.IsNullOrWhiteSpace(v) && !v.Contains("DynamicReference", StringComparison.Ordinal) &&
                        !v.Contains("TypedValue", StringComparison.Ordinal))
                        return v;
                }
                return string.Empty;
            }
        }
        catch { }

        return BindingAccess.FormatTypedValue(row);
    }

    private static async Task<GameActionApplyResult> ExecuteBoundPropertyOrDropdownAsync(
        ActionStep step,
        CancellationToken cancellationToken)
    {
        var bindingPath = step.Parameters.GetValueOrDefault("bindingPath", string.Empty);
        var valueText = step.Parameters.GetValueOrDefault("value", step.Parameters.GetValueOrDefault("sessionName", step.Parameters.GetValueOrDefault("additionalFocus", string.Empty)));

        if (string.IsNullOrWhiteSpace(bindingPath))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = $"动作「{step.Title}」未指定可写 bindingPath，请先打开对应 FM27 页面刷新绑定上下文。"
            };
        }

        var writeAttempt = await MainThreadDispatcher.RunAsync(() =>
        {
            var before = BindingAccess.TryReadString(bindingPath) ?? "<未绑定>";
            if (int.TryParse(valueText, out var intVal))
            {
                var ok = BindingAccess.TrySetValue(bindingPath, TypedValue.Create(intVal));
                return (ok, before, ok ? null : $"无法写入路径 {bindingPath}");
            }

            if (bool.TryParse(valueText, out var boolVal))
            {
                var ok = BindingAccess.TrySetValue(bindingPath, TypedValue.Create(boolVal));
                return (ok, before, ok ? null : $"无法写入路径 {bindingPath}");
            }

            var okStr = BindingAccess.TrySetValue(bindingPath, TypedValue.Create(valueText));
            return (okStr, before, okStr ? null : $"路径 {bindingPath} 未在当前页面绑定或不支持字符串直接写入。");
        }, cancellationToken);

        if (!writeAttempt.Item1)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = writeAttempt.Item3 ?? "写入失败。",
                ReadbackBefore = writeAttempt.before
            };
        }

        await Task.Delay(SettleDelayMs, cancellationToken);

        return await MainThreadDispatcher.RunAsync(() =>
        {
            var after = BindingAccess.TryReadString(bindingPath) ?? "<空>";
            var changed = !string.Equals(writeAttempt.before, after, StringComparison.OrdinalIgnoreCase);
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = changed ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = changed
                    ? $"已写入并回读确认：{writeAttempt.before} -> {after}"
                    : $"已提交至 {bindingPath}，但回读值仍为 {after}，请核对游戏页面。",
                ReadbackBefore = writeAttempt.before,
                ReadbackAfter = after
            };
        }, cancellationToken);
    }

    internal static IEnumerable<T> FindElementsOfType<T>(VisualElement root) where T : VisualElement
    {
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            T? cast = null;
            try { cast = cur.TryCast<T>(); } catch { }
            if (cast is not null)
            {
                yield return cast;
            }

            try
            {
                var h = cur.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--)
                {
                    stack.Push(h.ElementAt(i));
                }
            }
            catch { }
        }
    }

    private static TypedValue? FindSelectionRow(Il2CppSystem.Collections.Generic.List<TypedValue>? rows, int slot, int player, int depth)
    {
        if (rows is null || depth == 0)
        {
            return null;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (RowMatchesSelection(row, slot, player)) return row;
            if (depth > 1 && FindSelectionRow(ChoiceChildren(row), slot, player, depth - 1) is { } nested)
                return nested;
        }

        return null;
    }

    private static bool RowMatchesSelection(TypedValue? row, int slot, int player)
    {
        try
        {
            var rec = row?.Get()?.TryCast<DynamicReference>();
            if (rec is null)
            {
                return false;
            }

            // FM27 27.1 wraps selection rows under RowData -> DisplayValue.
            var rowDataId = BindingAccess.TryGetIdentifierId("RowData");
            if (rowDataId.HasValue && rec[rowDataId.Value] is { IsNull: false } wrapped)
            {
                return RowMatchesSelection(wrapped, slot, player);
            }

            var fields = BindingAccess.ReadDynamicRecordFields(rec);
            if (fields.TryGetValue("TeamSelectionIndex", out var s) &&
                fields.TryGetValue("Index", out var p) &&
                s == slot.ToString() &&
                p == player.ToString())
            {
                return true;
            }

            var displayId = BindingAccess.TryGetIdentifierId("DisplayValue");
            if (displayId.HasValue && rec[displayId.Value]?.Get()?.TryCast<DynamicReference>() is { } inner)
            {
                var innerFields = BindingAccess.ReadDynamicRecordFields(inner);
                return innerFields.TryGetValue("TeamSelectionIndex", out var s2) &&
                       innerFields.TryGetValue("Index", out var p2) &&
                       s2 == slot.ToString() &&
                       p2 == player.ToString();
            }
        }
        catch
        {
        }

        return false;
    }
}
