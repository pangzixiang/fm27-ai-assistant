using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Pure-MCP native FM27 flow state inspection, Continue advancement, and modal dialog handling.
/// Uses SI.Bindable, FM.UI.ContinueGameEvent, ContinueManagerModule, DialogManager, and FMDialogHandler.
/// Zero OS mouse/keyboard simulation, zero screenshots.
/// </summary>
internal static class NativeGameFlow
{
    private static readonly HashSet<string> PassableContinueStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "CanContinue", "NewsAggregator", "Portal", "LatestScores", "Fixtures", "Results",
        "Messages", "NextUnreadMessage", "AroundTheWorld", "CompetitionHub", "ManagerVacancies", "TransferHub",
        "NewsForYou", "CompetitionOverview", "DataHub", "YouthSetup"
    };

    private static readonly string[] TransferConfirmationKeywords =
    {
        "确认", "Confirm", "转会", "Transfer", "接受", "Accept", "拒绝", "Reject", "继续", "Continue"
    };

    // Counts how often the same dialog identity comes back after being answered, so a reopen loop
    // is reported instead of being retried forever.
    private static readonly DialogReopenTracker DialogReopens = new();

    private static readonly HashSet<string> MatchDayContinueStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "Tactics", "SubmitTeam", "TeamNews", "TeamTalk", "TunnelInterview", "Match"
    };

    public static GameFlowStateSnapshot ReadGameFlowStateOnMainThread()
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        var continueState = BindingAccess.TryReadString("continue.State") ?? string.Empty;
        var continueText = BindingAccess.TryReadString("continue.ContinueButtonMainString") ?? string.Empty;
        var mustRespondGroup = BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping");
        var isProcessing = IsProcessingOnMainThread();
        var isSaving = IsTrue("game.GameSaving") || string.Equals(continueState, "Saving", StringComparison.OrdinalIgnoreCase);
        var isDuringMatch = header.Match.IsDuringMatch;
        // The 3D match highlights/replay viewer is not a live match but blocks Continue and Save.
        var isMatchReplay = !isDuringMatch && NativeMatchDayFlow.HasMatchExitButtonOnMainThread();
        var dialog = ReadActiveDialogOnMainThread();
        var paths = header.Save.IsLoaded ? NativeInboxAndTalk.ReadFlowPathsOnMainThread() : default;
        var conv = NativeInboxAndTalk.ReadActiveConversationOnMainThread(paths.Conversation);

        var unreadCount = 0;
        var mustRespondCount = 0;
        if (header.Save.IsLoaded)
        {
            var inbox = NativeInboxAndTalk.ReadInboxListOnMainThread("all", 50, paths.News);
            unreadCount = NativeInboxAndTalk.ReadPortalOnMainThread().Count ?? inbox.TotalUnread;
            mustRespondCount = inbox.MustRespondCount;
        }

        var blockers = new List<PendingBlockerSnapshot>();
        if (isProcessing)
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "Processing",
                Summary = "FM27 is currently processing.",
                SuggestedTool = "get_game_flow_state"
            });
        }
        if (dialog is { IsOpen: true })
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "Dialog",
                Summary = string.IsNullOrWhiteSpace(dialog.Title) ? "Native modal dialog is open." : $"Dialog: {dialog.Title}",
                SuggestedTool = "respond_dialog"
            });
        }
        if (isMatchReplay)
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "MatchReplay",
                Summary = "A match highlights/replay viewer is currently open (blocking Continue and Save). Call control_match_flow(action=\"leave_match\") to exit it.",
                SuggestedTool = "control_match_flow"
            });
        }
        if (conv.IsActive)
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "Conversation",
                Summary = conv.ConversationType == "ContractNegotiation"
                    ? conv.Note ?? "Review the open contract negotiation."
                    : $"{conv.ConversationType}: {conv.PromptText}".Trim(),
                SuggestedTool = conv.ConversationType == "ContractNegotiation"
                    ? "get_transfers_and_contracts" : "respond_conversation"
            });
        }
        else if (GameFlowRules.IsPendingPressConferenceBlocker(continueState, conv.IsActive))
        {
            var pcLabel = BindingAccess.CleanRichText(continueText);
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "PressConferencePending",
                Summary = string.IsNullOrWhiteSpace(pcLabel)
                    ? "A press conference is waiting to be attended. Call advance_game in step mode to enter it, then use get_active_conversation and respond_conversation."
                    : $"A press conference is waiting to be attended ({pcLabel}). Call advance_game in step mode to enter it, then use get_active_conversation and respond_conversation.",
                GroupingCode = mustRespondGroup,
                SuggestedTool = "advance_game"
            });
        }
        if (isDuringMatch || MatchDayContinueStates.Contains(continueState))
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "MatchDay",
                Summary = isDuringMatch
                    ? $"Live match ({header.Match.HomeTeam} {header.Match.HomeScore}-{header.Match.AwayScore} {header.Match.AwayTeam}, {header.Match.Minute}')."
                    : $"Match day stage: {continueState}.",
                SuggestedTool = "get_match_day_flow"
            });
        }
        if (string.Equals(continueState, "SquadNumbers", StringComparison.OrdinalIgnoreCase))
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "ShirtNumbers",
                Summary = "Squad shirt numbers must be confirmed. Call get_registration_and_numbers(section=\"shirt_numbers\") and propose_registration_and_numbers(section=\"shirt_numbers\", ...).",
                SuggestedTool = "get_registration_and_numbers"
            });
        }
        if (GameFlowRules.IsTransferOfferBlocker(continueState, mustRespondGroup))
        {
            var label = BindingAccess.CleanRichText(continueText);
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "TransferOffer",
                Summary = string.IsNullOrWhiteSpace(label)
                    ? "A transfer or loan offer requires a response."
                    : $"A transfer or loan offer requires a response ({label}). Call get_transfers_and_contracts(section=\"offers\") and propose_transfer_action(section=\"respond_offer\", ...).",
                GroupingCode = "3",
                SuggestedTool = "get_transfers_and_contracts"
            });
        }
        else if ((GameFlowRules.IsSetPieceGroupingActive(continueState, mustRespondGroup) || mustRespondCount > 0) &&
                 GameActionExecutor.IsSetPieceCreatorVisible())
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "SetPieceWizard",
                Summary = "Set-piece setup wizard is open. Use propose_setup_wizard with target=set_pieces.",
                GroupingCode = mustRespondGroup,
                SuggestedTool = "propose_setup_wizard"
            });
        }
        else if (GameFlowRules.IsNeedActionState(continueState) && mustRespondGroup == "12" && mustRespondCount == 0)
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "InjuryDecision",
                Summary = BindingAccess.CleanRichText(continueText),
                GroupingCode = mustRespondGroup,
                SuggestedTool = "advance_game"
            });
        }
        else if (GameFlowRules.IsTransferConfirmationBlocker(continueState, mustRespondGroup, mustRespondCount))
        {
            var confirmLabel = BindingAccess.CleanRichText(continueText);
            var label = string.IsNullOrWhiteSpace(confirmLabel) ? "" : $" ({confirmLabel})";
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "TransferConfirmation",
                Summary = $"FM27 requires confirmation{label}. Call advance_game in step mode once. " +
                    "For staff, check get_inbox(mode=\"list\",filter=\"must_respond\") before navigating away. " +
                    "For player transfers, read get_transfers_and_contracts(section=\"offers\").",
                GroupingCode = mustRespondGroup,
                SuggestedTool = "advance_game"
            });
        }
        else if (GameFlowRules.NeedsNativeResponsePrompt(continueState, mustRespondGroup, mustRespondCount))
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "NativeResponseRequired",
                Summary = "FM27 requires a response, but the inbox exposes no required item. Call advance_game in step mode once to open the native response.",
                GroupingCode = mustRespondGroup,
                SuggestedTool = "advance_game"
            });
        }
        else if (GameFlowRules.IsInboxMessageBlocker(continueState, mustRespondGroup, mustRespondCount))
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "MustRespondMessage",
                Summary = mustRespondCount == 0 && mustRespondGroup == "5"
                    ? "FM27 needs a response but no required mail is visible. Check contract_negotiation without navigation. If no panel, dialog or conversation is open, navigate to inbox and read the refreshed list."
                    : $"Must-respond inbox item(s) pending ({mustRespondCount}).",
                GroupingCode = mustRespondGroup,
                SuggestedTool = mustRespondCount == 0 && mustRespondGroup == "5"
                    ? "get_transfers_and_contracts" : "get_inbox"
            });
        }

        var stage = !header.Save.IsLoaded ? "MainMenu"
            : isSaving ? "Saving"
            : isProcessing ? "Processing"
            : dialog is { IsOpen: true } ? "Dialog"
            : conv.IsActive ? "Conversation"
            : (isDuringMatch || MatchDayContinueStates.Contains(continueState)) ? "MatchDay"
            : isMatchReplay ? "MatchReplay"
            : "Daily";

        var canContinue = header.Save.IsLoaded && !isProcessing && !isSaving &&
                          dialog is not { IsOpen: true } &&
                          !isMatchReplay &&
                          (PassableContinueStates.Contains(continueState) || string.Equals(mustRespondGroup, "0", StringComparison.Ordinal));

        return new GameFlowStateSnapshot
        {
            IsLoaded = header.Save.IsLoaded,
            IsUnemployed = NativeJobCentreController.IsUnemployed(header),
            Stage = stage,
            CurrentDate = header.CurrentDate,
            ClubName = header.Save.ClubName,
            SaveBranchKey = header.Save.SaveBranchKey,
            ContinueState = continueState,
            ContinueButtonText = BindingAccess.CleanRichText(continueText),
            MustRespondGrouping = mustRespondGroup,
            IsProcessing = isProcessing,
            IsSaving = isSaving,
            IsDuringMatch = isDuringMatch,
            MatchId = isDuringMatch ? header.Match.MatchId : null,
            MatchPeriod = isDuringMatch ? header.Match.Period : null,
            MatchIsPaused = isDuringMatch ? header.Match.IsPaused : null,
            CanContinue = canContinue,
            ActiveScreen = header.ActiveScreen,
            ActiveConversationType = conv.IsActive ? conv.ConversationType : null,
            ActiveDialog = dialog,
            Blockers = blockers,
            UnreadInboxCount = unreadCount,
            MustRespondCount = mustRespondCount,
            NextMatchOpponent = header.NextOpponent?.OpponentName
        };
    }

    public static ActiveDialogSnapshot? ReadActiveDialogOnMainThread()
    {
        ActiveDialogSnapshot? managerDialog = null;
        try
        {
            var mgr = DialogManager.Instance;
            if (mgr is not null && mgr.m_isDialogVisible)
            {
                var current = mgr.m_currentDialog?.Value;
                if (current is not null)
                {
                    var buttons = new List<string>();
                    string? primary = null, secondary = null, tertiary = null;
                    foreach (var (slot, btn) in new[] { ("primary", current.PrimaryButton), ("secondary", current.SecondaryButton), ("tertiary", current.TertiaryButton), ("quaternary", current.QuaternaryButton) })
                    {
                        if (btn is null || !btn.IsVisible) continue;
                        var label = BindingAccess.CleanRichText(btn.Text ?? btn.EventID ?? string.Empty);
                        if (string.IsNullOrWhiteSpace(label)) continue;
                        buttons.Add(label);
                        if (slot == "primary") primary = label;
                        else if (slot == "secondary") secondary = label;
                        else if (slot == "tertiary") tertiary = label;
                    }

                    var uiBody = TryReadUiDialogDescriptionOnMainThread();
                    var dialogTitle = BindingAccess.CleanRichText(current.Title ?? current.Type ?? string.Empty);
                    var dialogBody = !string.IsNullOrWhiteSpace(uiBody)
                        ? BindingAccess.CleanRichText(uiBody)
                        : BindingAccess.CleanRichText(current.Type ?? string.Empty);
                    managerDialog = new ActiveDialogSnapshot
                    {
                        IsOpen = true,
                        Title = dialogTitle,
                        Body = dialogBody,
                        PrimaryLabel = primary,
                        SecondaryLabel = secondary,
                        CancelLabel = tertiary ?? secondary,
                        ActionGuidance = MatchDialogRules.BuildActionGuidance(dialogTitle, dialogBody),
                        Buttons = buttons
                    };

                    if (buttons.Count > 0)
                        return managerDialog;
                }
            }
        }
        catch { }

        // UI Toolkit fallback for panel-based dialogs (e.g. TeamSelectionInfoDialog) or when DialogManager exposes no buttons
        try
        {
            if (TryFindUiDialogOnMainThread(out var root, out var titleText, out var descText, out var candidates) && root is not null)
            {
                var buttons = new List<string>();
                string? primary = null;
                string? secondary = null;
                foreach (var btn in candidates)
                {
                    var label = ReadButtonText(btn);
                    if (string.IsNullOrWhiteSpace(label)) continue;
                    buttons.Add(label);
                    if (primary is null && IsPrimaryDialogButtonName(btn.name))
                        primary = label;
                    else if (secondary is null && IsSecondaryDialogButtonName(btn.name))
                        secondary = label;
                }

                var uiTitle = !string.IsNullOrWhiteSpace(titleText) ? BindingAccess.CleanRichText(titleText) : (managerDialog?.Title ?? string.Empty);
                var uiBodyText = !string.IsNullOrWhiteSpace(descText) ? BindingAccess.CleanRichText(descText) : (managerDialog?.Body ?? string.Empty);
                return NativeIgeController.DescribePicker(new ActiveDialogSnapshot
                {
                    IsOpen = true,
                    Title = uiTitle,
                    Body = uiBodyText,
                    PrimaryLabel = primary ?? buttons.FirstOrDefault(),
                    SecondaryLabel = secondary ?? (buttons.Count > 1 ? buttons[^1] : null),
                    CancelLabel = secondary ?? (buttons.Count > 1 ? buttons[^1] : null),
                    ActionGuidance = MatchDialogRules.BuildActionGuidance(uiTitle, uiBodyText),
                    Buttons = buttons
                });
            }
        }
        catch { }

        return managerDialog ?? NativeImmediateTransfer.Read(out _, out _) ?? NativeIgeController.ReadMoveTerms(out _, out _);
    }

    internal static VisualElement? FindActiveUiDialogRootOnMainThread()
    {
        return TryFindUiDialogOnMainThread(out var root, out _, out _, out _) ? root : null;
    }

    private static string? TryReadUiDialogDescriptionOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.name != "dialog-description" || !NativeUiTableHelper.IsShown(el)) continue;
                var text = el.TryCast<TextElement>()?.text;
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
            }
        }
        catch { }

        return null;
    }

    private static bool TryFindUiDialogOnMainThread(
        out VisualElement? dialogRoot,
        out string titleText,
        out string descText,
        out List<SIButton> buttons)
    {
        dialogRoot = null;
        titleText = string.Empty;
        descText = string.Empty;
        buttons = new List<SIButton>();

        foreach (var el in NativeUiTableHelper.DialogTitles())
        {
            if (!NativeUiTableHelper.IsShown(el)) continue;
            titleText = el.TryCast<TextElement>()?.text ?? string.Empty;

            VisualElement? descContainer = null;
            VisualElement? buttonContainer = null;
            List<SIButton>? foundButtons = null;

            VisualElement? cur = el;
            for (var depth = 0; depth < 12 && cur?.parent is not null; depth++)
            {
                cur = cur.parent;
                if (cur.parent is null) break; // do not climb to the whole screen root

                if (descContainer is null && cur.Q<TextElement>("dialog-description") is not null)
                    descContainer = cur;

                var candidateButtons = new List<SIButton>();
                CollectButtonsUnder(cur, b =>
                {
                    if (NativeUiTableHelper.IsShown(b) && b.enabledInHierarchy && !string.IsNullOrWhiteSpace(ReadButtonText(b)))
                        candidateButtons.Add(b);
                });

                if (candidateButtons.Count is >= 1 and <= 10)
                {
                    buttonContainer = cur;
                    foundButtons = candidateButtons;
                    break;
                }
            }

            dialogRoot = buttonContainer ?? descContainer ?? el.parent;
            if (dialogRoot is null) continue;
            descText = dialogRoot.Q<TextElement>("dialog-description")?.text
                       ?? descContainer?.Q<TextElement>("dialog-description")?.text
                       ?? string.Empty;
            buttons = foundButtons ?? new List<SIButton>();
            return true;
        }

        return false;
    }

    private static bool IsPrimaryDialogButtonName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        (name.Contains("-primary-", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("primary", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("confirm", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("accept", StringComparison.OrdinalIgnoreCase));

    private static bool IsSecondaryDialogButtonName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        (name.Contains("-secondary-", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("secondary", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("cancel", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("decline", StringComparison.OrdinalIgnoreCase));

    private sealed class AdvanceProgress
    {
        public GameFlowStateSnapshot? Start { get; set; }
        public GameFlowStateSnapshot? Latest { get; set; }
        public int Presses { get; set; }
    }

    public static async Task<GameActionApplyResult> ExecuteAdvanceGameAsync(ActionStep step, CancellationToken ct)
    {
        // Leave room for the companion and transport to return before the client's 60-second timeout.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(35));
        var progress = new AdvanceProgress();
        try
        {
            return await AdvanceGameBatchAsync(step, progress, budget.Token);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            var last = progress.Latest;
            return new GameActionApplyResult
            {
                Submitted = progress.Presses > 0,
                ObservedStatus = progress.Presses > 0 ? VerificationStatus.PendingInGame : VerificationStatus.Unverified,
                Message = last is null
                    ? "The time budget expired before FM27 returned its flow state. Check get_game_flow_state before trying again."
                    : $"Time budget reached. Last verified date: {last.CurrentDate}; Continue presses submitted: {progress.Presses}. Check get_game_flow_state and wait for FM27 to settle before resuming.",
                ReadbackBefore = progress.Start is { } start ? DescribeAdvanceState(start) : null,
                ReadbackAfter = last is null ? null : DescribeAdvanceState(last),
                FlowState = last,
                FlowStateNeedsRefresh = true
            };
        }
    }

    private static string DescribeAdvanceState(GameFlowStateSnapshot state) =>
        $"{state.CurrentDate} ({state.Stage} / {state.ContinueState})";

    private static async Task<GameActionApplyResult> AdvanceGameBatchAsync(ActionStep step, AdvanceProgress progress, CancellationToken ct)
    {
        var mode = step.Parameters.GetValueOrDefault("mode", "step").Trim().ToLowerInvariant();
        var targetDate = step.Parameters.GetValueOrDefault("targetDate");
        var maxDays = int.TryParse(step.Parameters.GetValueOrDefault("maxDays"), out var md) && md > 0 ? Math.Min(md, 60) : 14;
        var markRead = bool.TryParse(step.Parameters.GetValueOrDefault("markReadBeforeContinue"), out var mr) && mr;

        var startState = progress.Start = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
        if (!startState.IsLoaded)
            return Fail("Load a save in FM27 before advancing the game.");

        if (startState.Stage == "MatchReplay" || startState.Blockers.Any(b => b.Kind == "MatchReplay"))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Message = "A match highlights/replay viewer is currently open (blocking Continue and Save). Call control_match_flow(action=\"leave_match\") to exit it, then retry advance_game.",
                ReadbackBefore = DescribeAdvanceState(startState),
                ReadbackAfter = DescribeAdvanceState(startState),
                FlowState = startState
            };
        }

        var startDate = startState.CurrentDate;
        static bool ParseDay(string? text, out DateOnly date) => DateOnly.TryParseExact(text, "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date);
        var goal = default(DateOnly);
        if (!ParseDay(startDate, out var firstDay) || mode == "until_date" && !ParseDay(targetDate, out goal))
            return Fail("Cannot advance without a valid current date and (for until_date) target_date in yyyy-MM-dd format.");
        var deadline = GameFlowRules.AdvanceDeadline(firstDay, maxDays, mode == "until_date" ? goal : null);
        using var limit = mode == "step" ? null : new NativeAdvanceLimit(deadline);
        var didAnyProcess = false;
        var targetReached = false;
        var maxPresses = mode == "step" ? 1 : 180; // Separate guard against looping on one day.
        var stopReason = "Advanced";
        var pendingMessagesNote = string.Empty;
        var pendingMessagesHold = false;

        for (var i = 0; i < maxPresses; i++)
        {
            ct.ThrowIfCancellationRequested();
            var current = progress.Latest = i == 0 ? startState : await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
            if (!current.IsLoaded || current.SaveBranchKey != startState.SaveBranchKey || current.ClubName != startState.ClubName)
            {
                stopReason = "The active career or club changed. Inspect the returned flow state before continuing.";
                break;
            }
            if (!ParseDay(current.CurrentDate, out var today) || today < firstDay)
            {
                stopReason = "Cannot verify the current career date.";
                break;
            }
            if (today >= deadline)
            {
                stopReason = mode == "until_date" && today == goal ? "Reached target date." : "Reached max_days.";
                break;
            }
            if (current.IsProcessing || current.IsSaving)
            {
                stopReason = $"FM27 is busy at {current.CurrentDate}; check get_game_flow_state before continuing.";
                break;
            }
            if (current.ActiveDialog is { IsOpen: true })
            {
                stopReason = $"Stopped at dialog: {current.ActiveDialog.Title}";
                break;
            }
            if (!string.IsNullOrWhiteSpace(current.ActiveConversationType))
            {
                stopReason = $"Stopped at conversation: {current.ActiveConversationType}";
                break;
            }
            if (current.IsDuringMatch || MatchDayContinueStates.Contains(current.ContinueState))
            {
                stopReason = $"Stopped at match day ({current.ContinueState})";
                break;
            }
            if (current.Stage == "MatchReplay" || current.Blockers.Any(b => b.Kind == "MatchReplay"))
            {
                stopReason = "Stopped: a match highlights/replay viewer is open. Call control_match_flow(action=\"leave_match\") to exit it.";
                break;
            }
            var nativeResponse = current.Blockers.FirstOrDefault(b => b.Kind == "NativeResponseRequired");
            if (nativeResponse is not null)
            {
                if (mode == "step")
                    return await OpenNativeResponseAsync(current, progress, ct);
                stopReason = nativeResponse.Summary;
                break;
            }
            var transferConfirmation = current.Blockers.FirstOrDefault(b => b.Kind == "TransferConfirmation");
            if (transferConfirmation is not null)
            {
                if (mode == "step")
                    return await OpenTransferConfirmationAsync(current, progress, ct);
                stopReason = transferConfirmation.Summary;
                break;
            }
            var pendingPress = current.Blockers.FirstOrDefault(b => b.Kind == "PressConferencePending");
            if (pendingPress is not null)
            {
                if (mode == "step")
                    return await OpenPressConferenceAsync(current, progress, ct);
                stopReason = pendingPress.Summary;
                break;
            }
            var blocker = current.Blockers.FirstOrDefault(b =>
                b.Kind is "MustRespondMessage" or "TransferOffer" or "ShirtNumbers" or "SetPieceWizard");
            if (blocker is not null)
            {
                if (GameFlowRules.CanCheckUnavailableInboxResponse(current))
                {
                    if (mode == "step")
                        return await OpenUnavailableInboxResponseAsync(current, progress, ct);
                    stopReason = $"{blocker.Summary} If the message has no available response, call advance_game in step mode to check the native Continue control.";
                    break;
                }

                stopReason = $"Stopped at blocker: {blocker.Summary}";
                break;
            }

            if (markRead && current.UnreadInboxCount > 0)
            {
                var clickedMarkRead = await MainThreadDispatcher.RunAsync(NativeInboxAndTalk.TryMarkAllMessagesReadOnMainThread, ct);
                if (!clickedMarkRead)
                {
                    var inbox = await NativeScreenNavigation.NavigateAsync("inbox", null, ct);
                    if (inbox.Navigated)
                        await MainThreadDispatcher.RunAsync(NativeInboxAndTalk.TryMarkAllMessagesReadOnMainThread, ct);
                }
                await Task.Delay(250, ct);
            }

            var sent = await MainThreadDispatcher.RunAsync(() =>
            {
                if (limit != null || markRead && current.UnreadInboxCount > 0)
                {
                    var ready = progress.Latest = ReadGameFlowStateOnMainThread();
                    if (!ready.IsLoaded || ready.IsSaving || ready.IsProcessing || ready.IsDuringMatch ||
                        ready.ActiveDialog is { IsOpen: true } || !string.IsNullOrWhiteSpace(ready.ActiveConversationType) ||
                        (markRead && current.UnreadInboxCount > 0 && ready.Stage != "Daily") ||
                        ready.SaveBranchKey != current.SaveBranchKey ||
                        ready.ClubName != current.ClubName || ready.CurrentDate != current.CurrentDate ||
                        ready.Blockers.Any(b => b.Kind != "InjuryDecision" &&
                            (markRead && current.UnreadInboxCount > 0 || !current.Blockers.Any(old => old.Kind == b.Kind))))
                        return false;
                }
                if (ct.IsCancellationRequested || IsProcessingOnMainThread() || !TryTriggerContinueOnMainThread())
                    return false;
                limit?.Arm();
                progress.Presses++;
                return true;
            }, ct);
            if (!sent)
            {
                stopReason = "Continue event/button was not available.";
                break;
            }

            var (stepProcessed, stillProcessing) = await WaitForContinueSettleAsync(ct);
            if (stepProcessed || stillProcessing) didAnyProcess = true;

            var afterStep = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
            if (stillProcessing || afterStep.IsProcessing)
            {
                stopReason = $"FM27 is still processing at {afterStep.CurrentDate}; wait briefly and check get_game_flow_state.";
                break;
            }

            // Continue that moves counters but neither the date nor the continue state is still stuck.
            var unchanged = !stepProcessed &&
                            afterStep.SaveBranchKey == current.SaveBranchKey &&
                            afterStep.ClubName == current.ClubName &&
                            afterStep.CurrentDate == current.CurrentDate &&
                            string.Equals(afterStep.ContinueState, current.ContinueState, StringComparison.Ordinal) &&
                            afterStep.Stage == current.Stage &&
                            afterStep.Blockers.Count == 0 &&
                            afterStep.ActiveDialog is not { IsOpen: true } &&
                            string.IsNullOrWhiteSpace(afterStep.ActiveConversationType);

            if (unchanged)
            {
                // Overlay panels (e.g. Squad Registration) or non-dismissed Messages state can swallow continue-button clicks.
                var recoveredProcessed = false;
                var recoveredStillProcessing = false;
                var recovered = current.ContinueState is "Messages" or "NextUnreadMessage"
                    ? await RecoverMessagesContinueAsync(current, markRead, ct)
                    : await MainThreadDispatcher.RunAsync(() => TryRecoverStuckContinueOnMainThread(current, markRead), ct);
                if (recovered)
                {
                    progress.Presses++;
                    (recoveredProcessed, recoveredStillProcessing) = await WaitForContinueSettleAsync(ct);
                    if (recoveredProcessed || recoveredStillProcessing) didAnyProcess = true;
                    afterStep = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
                    if (recoveredStillProcessing || afterStep.IsProcessing)
                    {
                        stopReason = $"FM27 is still processing at {afterStep.CurrentDate}; wait briefly and check get_game_flow_state.";
                        break;
                    }
                }

                if (!recoveredProcessed &&
                    afterStep.CurrentDate == current.CurrentDate &&
                    string.Equals(afterStep.ContinueState, current.ContinueState, StringComparison.Ordinal) &&
                    afterStep.Stage == current.Stage &&
                    afterStep.Blockers.Count == 0 &&
                    afterStep.ActiveDialog is not { IsOpen: true } &&
                    string.IsNullOrWhiteSpace(afterStep.ActiveConversationType))
                {
                    stopReason = $"Continue was triggered at {afterStep.CurrentDate} ({afterStep.ContinueState}), but state did not advance.";
                    if (current.ContinueState is "Messages" or "NextUnreadMessage")
                    {
                        // FM27 holds Continue until these messages are read and handled; never read them for the caller.
                        var pending = await MainThreadDispatcher.RunAsync(GameStateReader.ReadPendingHumanUnreadMessagesOnMainThread, ct);
                        if (pending.Count > 0)
                        {
                            pendingMessagesHold = true;
                            var parts = pending.Take(6).Select(message =>
                                $"'{message.Subject}' (id {message.MessageId}{(message.CanRespond ? ", response actions available" : string.Empty)})");
                            pendingMessagesNote = $" FM27 holds Continue until these unread messages are read and handled: {string.Join("; ", parts)}. Read each with get_inbox(mode=\"message\"), answer with respond_inbox_message where a response is offered, then call advance_game again.";
                        }
                    }
                    break;
                }
            }

            // Open the native injury decision once. A multi-day request must stop for the choice.
            if (current.Blockers.Any(b => b.Kind == "InjuryDecision") || mode == "step")
            {
                stopReason = afterStep.Blockers.Count > 0
                    ? $"Stopped at {afterStep.Blockers[0].Kind}: {afterStep.Blockers[0].Summary}"
                    : $"Advanced to {afterStep.CurrentDate} ({afterStep.ContinueState})";
                break;
            }
        }

        var endState = progress.Latest!;
        int? daysElapsed = null;
        var exceeded = false;
        if (endState.SaveBranchKey == startState.SaveBranchKey && ParseDay(endState.CurrentDate, out var lastDay))
        {
            daysElapsed = lastDay.DayNumber - firstDay.DayNumber;
            exceeded = mode != "step" && lastDay > deadline;
            targetReached = !exceeded && (mode switch
            {
                "until_date" => GameFlowRules.ReachedExactDate(lastDay, goal, endState.IsProcessing || endState.IsSaving),
                "until_match" => endState.IsDuringMatch || MatchDayContinueStates.Contains(endState.ContinueState),
                _ => false
            });
            if (exceeded)
                stopReason = $"Past date limit {deadline:yyyy-MM-dd}. FM27 reports {lastDay:yyyy-MM-dd}. No further Continue sent. Check the game before proceeding.";
        }
        var presses = progress.Presses;
        var noProgress = presses > 0 && !didAnyProcess && !endState.IsProcessing &&
                         endState.CurrentDate == startDate &&
                         string.Equals(endState.ContinueState, startState.ContinueState, StringComparison.Ordinal) &&
                         endState.Stage == startState.Stage &&
                         (endState.Blockers.Count == 0 ||
                          endState.Blockers.Any(b => b.Kind == "InjuryDecision") &&
                          startState.Blockers.Any(b => b.Kind == "InjuryDecision")) &&
                         endState.ActiveDialog is not { IsOpen: true } &&
                         string.IsNullOrWhiteSpace(endState.ActiveConversationType);

        return new GameActionApplyResult
        {
            Submitted = presses > 0, DaysElapsed = daysElapsed, StopReason = stopReason,
            TargetReached = mode == "step" ? null : targetReached,
            NextAction = endState.ActiveDialog is { IsOpen: true } ? "respond_dialog" :
                endState.UnreadInboxCount > 0 ? "get_inbox" : "get_game_flow_state",
            ObservedStatus = exceeded ? (presses > 0 ? VerificationStatus.PartialStopped : VerificationStatus.Rejected)
                : endState.IsProcessing && presses > 0 ? VerificationStatus.PendingInGame
                : pendingMessagesHold ? VerificationStatus.Rejected
                : noProgress ? VerificationStatus.Unverified
                : presses > 0 || targetReached ? VerificationStatus.Applied : VerificationStatus.Rejected,
            Message = pendingMessagesHold
                ? $"Continue did not advance at {endState.CurrentDate} ({endState.ContinueState}).{pendingMessagesNote}"
                : noProgress
                    ? $"Continue was triggered, but FM27 remained at {endState.CurrentDate} ({endState.ContinueState}); an overlay panel may be blocking progression.{pendingMessagesNote}"
                    : stopReason + pendingMessagesNote,
            ReadbackBefore = $"{startDate} ({startState.ContinueState})",
            ReadbackAfter = DescribeAdvanceState(endState),
            FlowState = endState
        };
    }

    private static async Task<GameActionApplyResult> OpenUnavailableInboxResponseAsync(
        GameFlowStateSnapshot before, AdvanceProgress progress, CancellationToken ct)
    {
        var inbox = await MainThreadDispatcher.RunAsync(() => NativeInboxAndTalk.ReadInboxListOnMainThread("must_respond", 2), ct);
        if (inbox.Messages.Count != 1)
            return InboxResponseStopped(before, "FM27 did not expose a single required inbox message.");

        var item = inbox.Messages[0];
        var detail = await NativeInboxAndTalk.ReadInboxMessageAsync(item.MessageId, ct);
        if (!detail.Found || !detail.MustRespond || detail.Actions.Any(action => action.IsEnabled))
        {
            var state = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
            var message = detail.Found && detail.Actions.Any(action => action.IsEnabled)
                ? $"Inbox message '{item.Subject}' ({item.MessageId}) has an available response. Choose it with respond_inbox_message."
                : $"FM27 did not display inbox message '{item.Subject}' ({item.MessageId}). Inspect the in-game response before continuing.";
            return InboxResponseStopped(state, message);
        }

        var submitted = await MainThreadDispatcher.RunAsync(() =>
        {
            var current = ReadGameFlowStateOnMainThread();
            if (!GameFlowRules.CanCheckUnavailableInboxResponse(current) ||
                current.SaveBranchKey != before.SaveBranchKey || current.CurrentDate != before.CurrentDate ||
                current.ClubName != before.ClubName)
                return false;
            var selected = NativeInboxAndTalk.ReadSelectedInboxMessageOnMainThread(item.MessageId);
            if (!selected.Found || !selected.MustRespond || selected.Actions.Any(action => action.IsEnabled) ||
                ct.IsCancellationRequested || !TryClickContinueButtonOnMainThread())
                return false;
            progress.Presses++;
            return true;
        }, ct);
        if (!submitted)
        {
            var state = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
            return InboxResponseStopped(state, "The inbox or native Continue control changed. Inspect the returned flow state.");
        }

        var (_, stillProcessing) = await WaitForContinueSettleAsync(ct);
        var after = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
        var changed = after.CurrentDate != before.CurrentDate || after.ClubName != before.ClubName ||
                      after.ContinueState != before.ContinueState || after.Stage != before.Stage ||
                      after.MustRespondCount != before.MustRespondCount;
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = stillProcessing || after.IsProcessing ? VerificationStatus.PendingInGame
                : changed ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = changed
                ? $"Pressed native Continue once with no enabled response on inbox message {item.MessageId}. Inspect the returned flow state."
                : $"Pressed native Continue once for inbox message {item.MessageId}. Check get_game_flow_state before retrying.",
            ReadbackBefore = DescribeAdvanceState(before),
            ReadbackAfter = DescribeAdvanceState(after),
            FlowState = after
        };
    }

    private static GameActionApplyResult InboxResponseStopped(GameFlowStateSnapshot state, string message) =>
        Fail(message) with { FlowState = state, ReadbackAfter = DescribeAdvanceState(state) };

    private static async Task<GameActionApplyResult> OpenNativeResponseAsync(GameFlowStateSnapshot before, AdvanceProgress progress, CancellationToken ct)
    {
        var submitted = await MainThreadDispatcher.RunAsync(() =>
        {
            var current = ReadGameFlowStateOnMainThread();
            if (!current.IsLoaded || current.Stage != "Daily" ||
                current.SaveBranchKey != before.SaveBranchKey || current.CurrentDate != before.CurrentDate ||
                current.ClubName != before.ClubName ||
                !current.Blockers.Any(b => b.Kind == "NativeResponseRequired") ||
                ct.IsCancellationRequested || !TryClickContinueButtonOnMainThread())
                return false;
            progress.Presses++;
            return true;
        }, ct);
        if (submitted)
            await WaitForContinueSettleAsync(ct);

        var after = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
        var response = submitted && after.SaveBranchKey == before.SaveBranchKey && after.Stage == "Daily" &&
                       after.Blockers.Any(b => b.Kind == "NativeResponseRequired")
            ? await MainThreadDispatcher.RunAsync(NativeInboxAndTalk.ReadSelectedResponseOnMainThread, ct)
            : null;
        var changed = after.CurrentDate != before.CurrentDate || after.ClubName != before.ClubName ||
                      after.ContinueState != before.ContinueState ||
                      after.Stage != before.Stage ||
                      !after.Blockers.Any(b => b.Kind == "NativeResponseRequired");
        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = !submitted ? VerificationStatus.Rejected : changed || response is not null
                ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = !submitted
                ? "The native response state changed or its enabled Continue button was not available."
                : response is not null
                    ? $"FM27 opened '{response.Subject}'. Call get_inbox(mode=\"message\", message_id='{response.MessageId}') and choose a response."
                : changed
                    ? "Opened the native response once. Inspect the returned flow state before continuing."
                    : "Pressed the native response button once, but FM27 still reports a required response without an inbox item. Inspect the in-game panel before retrying.",
            ReadbackBefore = $"{before.CurrentDate} ({before.ContinueState})",
            ReadbackAfter = response is null
                ? $"{after.CurrentDate} ({after.Stage} / {after.ContinueState})"
                : $"Inbox message {response.MessageId}: {response.Subject}",
            FlowState = after
        };
    }

    private static async Task<(bool SawProcessing, bool StillProcessing)> WaitForContinueSettleAsync(CancellationToken ct)
    {
        var sawProcessing = false;
        await Task.Delay(350, ct);
        var settleDeadline = Environment.TickCount64 + 45_000;
        while (Environment.TickCount64 < settleDeadline)
        {
            ct.ThrowIfCancellationRequested();
            var busy = await MainThreadDispatcher.RunAsync(IsProcessingOnMainThread, ct);
            if (busy)
            {
                sawProcessing = true;
            }
            else
            {
                await Task.Delay(300, ct);
                if (!await MainThreadDispatcher.RunAsync(IsProcessingOnMainThread, ct))
                    return (sawProcessing, false);
                sawProcessing = true;
            }
            await Task.Delay(250, ct);
        }
        var stillBusy = await MainThreadDispatcher.RunAsync(IsProcessingOnMainThread, ct);
        return (sawProcessing, stillBusy);
    }

    private static bool TryRecoverStuckContinueOnMainThread(GameFlowStateSnapshot expected, bool markRead)
    {
        try
        {
            var current = ReadGameFlowStateOnMainThread();
            if (!CanRetryDailyContinue(expected, current))
                return false;

            ContinueManagerModule? mod = null;
            foreach (var candidate in Resources.FindObjectsOfTypeAll<ContinueManagerModule>())
            {
                if (candidate is not null && candidate.isActiveAndEnabled)
                {
                    mod = candidate;
                    break;
                }
            }

            if (mod is null) return false;

            if (!mod.IsPortalPanelOpenOrOpening)
            {
                mod.ClosePanelsForPortal(false, false);
                mod.GoToPortalScreen(false, false);
            }

            if (markRead)
                NativeInboxAndTalk.TryMarkAllMessagesReadOnMainThread();

            mod.ContinueGame(ContinueManagerModule.TimerType.None);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool CanRetryDailyContinue(GameFlowStateSnapshot expected, GameFlowStateSnapshot current) =>
        current.CanContinue && current.Stage == "Daily" && current.Blockers.Count == 0 &&
        current.SaveBranchKey == expected.SaveBranchKey && current.CurrentDate == expected.CurrentDate &&
        current.ContinueState == expected.ContinueState;

    private static async Task<bool> RecoverMessagesContinueAsync(
        GameFlowStateSnapshot expected, bool markRead, CancellationToken ct)
    {
        // A Portal left open by the post-match flow can keep stale controls even after its covering layers close.
        var reset = await MainThreadDispatcher.RunAsync(() =>
        {
            if (!CanRetryDailyContinue(expected, ReadGameFlowStateOnMainThread()))
                return false;
            var manager = Resources.FindObjectsOfTypeAll<ContinueManagerModule>()
                .FirstOrDefault(module => module is not null && module.isActiveAndEnabled);
            if (manager is null || manager.m_hasDeferredTaskAction)
                return false;
            manager.ClosePanelsForPortal(false, false);
            if (manager.IsPortalPanelOpenOrOpening)
                manager.ClosePortalPanel();
            return true;
        }, ct);
        if (!reset)
            return false;

        await Task.Delay(350, ct);
        await NativeScreenNavigation.NavigateAsync(markRead ? "inbox" : "portal", null, ct);
        if (markRead)
        {
            await MainThreadDispatcher.RunAsync(NativeInboxAndTalk.TryMarkAllMessagesReadOnMainThread, ct);
            await Task.Delay(250, ct);
        }

        return await MainThreadDispatcher.RunAsync(() =>
        {
            var current = ReadGameFlowStateOnMainThread();
            if (!CanRetryDailyContinue(expected, current))
                return false;
            // Dispatch through the gameplay event subsystem after rebuilding the Portal.
            if (BindingAccess.Events is not { } events)
                return false;
            events.SendEvent(new ContinueGameEvent());
            return true;
        }, ct);
    }

    public static async Task<GameActionApplyResult> ExecuteRespondDialogAsync(ActionStep step, CancellationToken ct, bool directTool = false)
    {
        var action = step.Parameters.GetValueOrDefault("action", "primary").Trim().ToLowerInvariant();
        var buttonLabel = step.Parameters.GetValueOrDefault("buttonLabel");
        var expectedTitle = step.Parameters.GetValueOrDefault("expectedTitle");

        var before = await MainThreadDispatcher.RunAsync(ReadActiveDialogOnMainThread, ct);
        if (before is not { IsOpen: true })
            return new GameActionApplyResult
            {
                // No button was invoked. This says nothing about the operation that opened the dialog.
                ObservedStatus = VerificationStatus.Rejected,
                Submitted = false,
                Verification = "notApplied",
                NextAction = "get_game_flow_state",
                Message = "No native modal dialog is currently open in FM27. No button was pressed. " +
                    "Read get_game_flow_state and verify the original action. Do not replay the click."
            };

        if (!string.IsNullOrWhiteSpace(expectedTitle) &&
            !before.Title.Equals(expectedTitle, StringComparison.OrdinalIgnoreCase))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Stale,
                Message = $"Open dialog title '{before.Title}' did not match expected '{expectedTitle}'.",
                ReadbackBefore = before.Title
            };
        }

        if (step.Parameters.TryGetValue("expectedDialogKey", out var key) && key != before.DialogKey ||
            action == "button_label" && before.Buttons.Count(b => b.Trim().Equals(buttonLabel?.Trim(), StringComparison.OrdinalIgnoreCase)) != 1)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Stale,
                Message = $"Dialog changed or button not unique. Available: {string.Join(" | ", before.Buttons)}",
                FlowState = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct) };
        var immediate = before.ImmediateTransferFee != null;
        if (immediate && (!directTool || !ImmediateTransferRules.CanAnswer(before, key, expectedTitle, action, buttonLabel)))
            return new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.Rejected, Submitted = false, Verification = "notApplied",
                Message = "Review the immediate transfer terms. Supply the current dialog key, exact title and button_label. Nothing submitted.",
                FlowState = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct)
            };
        var beforeIdentity = DialogIdentity.From(before);
        var submitted = await MainThreadDispatcher.RunAsync(() =>
            ReadActiveDialogOnMainThread()?.DialogKey == before.DialogKey &&
            (immediate ? NativeImmediateTransfer.Answer(key, expectedTitle, action, buttonLabel) :
                NativeIgeController.AnswerMove(before, action, buttonLabel, key) ?? TryAnswerDialogOnMainThread(action, buttonLabel)), ct);
        if (!submitted)
            return Fail($"Could not invoke dialog action '{action}' on '{before.Title}'.");

        // Poll instead of taking one snapshot: after the press FM27 may close the dialog, swap it for
        // another one, or reopen the same dialog. A single read cannot tell "still open" from "reopened".
        var observations = new List<DialogIdentity?>();
        ActiveDialogSnapshot? after = null;
        ActiveDialogSnapshot? nextDialog = null;
        var stableAfterChange = 0;
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(150, ct);
            after = await MainThreadDispatcher.RunAsync(ReadActiveDialogOnMainThread, ct);
            // null means "no dialog is open"; an empty identity would be read as a different dialog.
            var identity = after is { IsOpen: true } ? DialogIdentity.From(after) : null;
            observations.Add(identity);
            if (nextDialog is null && identity is not null && !identity.Matches(beforeIdentity)) nextDialog = after;
            if (identity is not null && identity.Matches(beforeIdentity))
            {
                stableAfterChange = 0;
                continue;
            }

            stableAfterChange++;
            if (stableAfterChange >= 3) break;
        }

        var transition = DialogTransitionClassifier.Classify(beforeIdentity, observations);
        var reopenCount = DialogReopens.Record(beforeIdentity, transition);
        var needsInGameAction = DialogReopens.RequiresInGameAction(reopenCount);
        var beforeSummary = DescribeDialog(before);
        var afterSummary = DescribeDialog(after);
        // Post-goal "确认战术调整" / "Confirm Tactical Changes": tell the caller immediately whether pending
        // substitutions and tactical tweaks were kept (primary/是) or discarded (secondary/否).
        var tacticalOutcomeNote = MatchDialogRules.FormatConfirmTacticalChangesOutcomeNote(action, buttonLabel, before);

        if (immediate)
            tacticalOutcomeNote = buttonLabel == before.PrimaryLabel
                ? " Immediate transfer requested at " + before.ImmediateTransferFee + ". Verify the club's response and actual move separately."
                : " Immediate transfer cancelled. No request sent.";
        switch (transition)
        {
            case DialogTransition.Closed:
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"Dialog '{before.Title}' answered and closed." + tacticalOutcomeNote,
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = "Closed"
                };

            case DialogTransition.ReplacedByOther:
            {
                var flow = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"Answered '{before.Title}'; FM27 opened the next dialog '{nextDialog?.Title}' (body={nextDialog?.Body}). Follow up with respond_dialog." + tacticalOutcomeNote,
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = DescribeDialog(nextDialog) + DescribeFlow(flow),
                    FlowState = flow
                };
            }

            case DialogTransition.ReopenedSame:
            {
                var flow = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
                var message = needsInGameAction
                    ? $"Dialog '{before.Title}' (body={before.Body}) reopened {reopenCount} times after '{action}'. FM27 needs an in-game action that MCP cannot perform; stop retrying and ask the player to handle it in the game."
                    : $"Answered '{before.Title}', but FM27 reopened the same dialog (reopen #{reopenCount}). It needs an in-game action; do not retry blindly.";
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Rejected,
                    Message = message,
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = $"{afterSummary} | reopened=true reopenCount={reopenCount}" + DescribeFlow(flow),
                    FlowState = flow
                };
            }

            default:
            {
                var flow = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Unverified,
                    Message = $"Submitted '{action}', but dialog '{before.Title}' (body={before.Body}) is still visible after about 3 seconds.",
                    ReadbackBefore = beforeSummary,
                    ReadbackAfter = afterSummary + DescribeFlow(flow),
                    FlowState = flow
                };
            }
        }
    }

    private static string DescribeDialog(ActiveDialogSnapshot? dialog) =>
        dialog is not { IsOpen: true }
            ? "Closed"
            : $"{dialog.Title} (body={dialog.Body}, buttons={string.Join("/", dialog.Buttons)})";

    private static string DescribeFlow(GameFlowStateSnapshot? flow) =>
        flow is null
            ? string.Empty
            : $" | stage={flow.Stage} blockers=[{string.Join("; ", flow.Blockers.Select(b => $"{b.Kind}: {b.Summary}"))}]";

    internal static bool IsProcessingOnMainThread()
    {
        if (IsTrue("game.GameProcessing") || IsTrue("game.GameWaiting") || IsTrue("game.GameSaving"))
            return true;
        try
        {
            foreach (var mod in Resources.FindObjectsOfTypeAll<ContinueManagerModule>())
            {
                if (mod is null || !mod.isActiveAndEnabled) continue;
                if (mod.IsProcessing || mod.m_isProcessingInstantResult)
                    return true;
            }
        }
        catch { }
        return false;
    }

    internal static bool TryTriggerContinueOnMainThread()
    {
        DismissTutorialOverlayOnMainThread();
        if (TryClickContinueButtonOnMainThread())
            return true;

        try
        {
            if (BindingAccess.Events is not null)
            {
                BindingAccess.Events.SendEvent(new ContinueGameEvent());
                return true;
            }
        }
        catch { }

        return false;
    }

    private static bool TryClickContinueButtonOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.name != "continue-button" || !NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                var btn = el.TryCast<SIButton>();
                if (btn is null) continue;
                var eventsText = DescribeButtonEvents(btn);
                if (eventsText.Contains("ContinueGame", StringComparison.OrdinalIgnoreCase) &&
                    !eventsText.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase))
                    return NativeUiTableHelper.ClickButton(btn);
            }
        }
        catch { }

        return false;
    }

    internal static bool TryOpenTransferResponseOnMainThread()
    {
        if (BindingAccess.TryReadString("continue.State") != "NeedAction" ||
            BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping") != "3" ||
            IsProcessingOnMainThread() || ReadActiveDialogOnMainThread() is { IsOpen: true })
            return false;

        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.name != "continue-button" || !NativeUiTableHelper.IsShown(element) || !element.enabledInHierarchy ||
                element.TryCast<SIButton>() is not { } button || !DescribeButtonEvents(button).Contains("ContinueGameEventContext", StringComparison.Ordinal))
                continue;
            // In NeedAction group 3 the HUD button selects the pending transfer response.
            button.SimulateButtonClick(false);
            return true;
        }
        return false;
    }

    internal static bool TryOpenTransferConfirmationOnMainThread()
    {
        if (BindingAccess.TryReadString("continue.State") != "NeedAction" ||
            BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping") != "8" ||
            IsProcessingOnMainThread() || ReadActiveDialogOnMainThread() is { IsOpen: true })
            return false;

        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.name != "continue-button" || !NativeUiTableHelper.IsShown(element) || !element.enabledInHierarchy ||
                element.TryCast<SIButton>() is not { } button || !DescribeButtonEvents(button).Contains("ContinueGameEventContext", StringComparison.Ordinal))
                continue;
            // In NeedAction group 8 the HUD button opens the pending transfer confirmation.
            button.SimulateButtonClick(false);
            return true;
        }
        return false;
    }

    private static async Task<GameActionApplyResult> OpenTransferConfirmationAsync(
        GameFlowStateSnapshot before, AdvanceProgress progress, CancellationToken ct)
    {
        var submitted = await MainThreadDispatcher.RunAsync(() =>
        {
            var current = ReadGameFlowStateOnMainThread();
            if (!current.IsLoaded || current.Stage != "Daily" ||
                current.SaveBranchKey != before.SaveBranchKey || current.CurrentDate != before.CurrentDate ||
                current.ClubName != before.ClubName ||
                !current.Blockers.Any(b => b.Kind == "TransferConfirmation") ||
                ct.IsCancellationRequested || !TryOpenTransferConfirmationOnMainThread())
                return false;
            progress.Presses++;
            return true;
        }, ct);
        if (submitted)
            await WaitForContinueSettleAsync(ct);

        var after = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
        var offers = await MainThreadDispatcher.RunAsync(NativeClubAndTransfers.ReadTransferConfirmationOffersOnMainThread, ct);
        var probe = await MainThreadDispatcher.RunAsync(NativeScreenshotAndDiagnostics.ReadUiDiagnosticsProbeOnMainThread, ct);
        var controls = probe.VisibleButtons
            .Where(entry => TransferConfirmationKeywords.Any(keyword => entry.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            .Take(12)
            .ToList();
        var stillBlocked = after.Blockers.Any(b => b.Kind == "TransferConfirmation");
        var dialog = after.ActiveDialog is { IsOpen: true } ? after.ActiveDialog : null;
        var changed = after.CurrentDate != before.CurrentDate || after.ContinueState != before.ContinueState ||
                      after.Stage != before.Stage || !stillBlocked || dialog is not null;

        var detail = new List<string>();
        if (dialog is not null)
            detail.Add($"dialog '{dialog.Title}'");
        if (offers.Offers.Count > 0)
            detail.Add($"{offers.Offers.Count} transfer entr{(offers.Offers.Count == 1 ? "y" : "ies")}: " +
                        string.Join("; ", offers.Offers.Take(4).Select(offer => $"{offer.PlayerName} ({offer.Status})")));
        if (controls.Count > 0)
            detail.Add("controls: " + string.Join(" | ", controls));
        detail.Add($"screen={after.ActiveScreen}");

        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = !submitted ? VerificationStatus.Rejected
                : after.IsProcessing ? VerificationStatus.PendingInGame
                : changed || offers.Offers.Count > 0 || controls.Count > 0 ? VerificationStatus.Applied
                : VerificationStatus.Unverified,
            Message = !submitted
                ? "The transfer confirmation state changed or its native Continue button was not available."
                : stillBlocked
                    ? $"Pressed native Continue once for the pending transfer confirmation; FM27 still requires it ({string.Join("; ", detail)}). Inspect the in-game confirmation before retrying."
                    : $"Opened the native transfer confirmation ({string.Join("; ", detail)}). Inspect the returned flow state before continuing.",
            ReadbackBefore = DescribeAdvanceState(before),
            ReadbackAfter = DescribeAdvanceState(after),
            FlowState = after
        };
    }

    private static async Task<GameActionApplyResult> OpenPressConferenceAsync(
        GameFlowStateSnapshot before, AdvanceProgress progress, CancellationToken ct)
    {
        var submitted = await MainThreadDispatcher.RunAsync(() =>
        {
            var current = ReadGameFlowStateOnMainThread();
            if (!current.IsLoaded || current.Stage != "Daily" ||
                current.SaveBranchKey != before.SaveBranchKey || current.CurrentDate != before.CurrentDate ||
                current.ClubName != before.ClubName ||
                !current.Blockers.Any(b => b.Kind == "PressConferencePending") ||
                ct.IsCancellationRequested || !TryClickContinueButtonOnMainThread())
                return false;
            progress.Presses++;
            return true;
        }, ct);

        if (submitted)
            await WaitForContinueSettleAsync(ct);

        GameFlowStateSnapshot after = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
        ConversationSnapshot conv = await MainThreadDispatcher.RunAsync(NativeInboxAndTalk.ReadActiveConversationOnMainThread, ct);
        InboxMessageDetailSnapshot? response = null;
        if (submitted && !conv.IsActive && after.ActiveDialog is not { IsOpen: true } &&
            after.Blockers.Any(b => b.Kind == "PressConferencePending"))
        {
            for (var attempt = 0; attempt < 6; attempt++)
            {
                response = await MainThreadDispatcher.RunAsync(NativeInboxAndTalk.ReadSelectedResponseOnMainThread, ct);
                if (response is not null)
                    break;
                await Task.Delay(250, ct);
                after = progress.Latest = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
                conv = await MainThreadDispatcher.RunAsync(NativeInboxAndTalk.ReadActiveConversationOnMainThread, ct);
                if (conv.IsActive || after.ActiveDialog is { IsOpen: true } ||
                    !after.Blockers.Any(b => b.Kind == "PressConferencePending"))
                    break;
            }
        }

        var stillPending = after.Blockers.Any(b => b.Kind == "PressConferencePending");
        var dialog = after.ActiveDialog is { IsOpen: true } ? after.ActiveDialog : null;
        var changed = conv.IsActive || dialog is not null || response is not null || !stillPending ||
                      after.CurrentDate != before.CurrentDate ||
                      !string.Equals(after.ContinueState, before.ContinueState, StringComparison.Ordinal);
        var enabledResponseActions = response?.Actions.Where(a => a.IsEnabled).Select(a => a.ActionId).ToList() ?? new List<string>();

        return new GameActionApplyResult
        {
            Submitted = submitted,
            ObservedStatus = !submitted ? VerificationStatus.Rejected
                : after.IsProcessing ? VerificationStatus.PendingInGame
                : changed ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = !submitted
                ? "The pending press conference state changed or its native Continue button was not available."
                : conv.IsActive
                    ? $"Entered press conference ({conv.Options.Count} options, canEndTalk={conv.CanEndTalk}, canDelegate={conv.CanDelegateToAssistant}). Call get_active_conversation and respond_conversation."
                : response is not null
                    ? $"FM27 opened press-conference invitation '{response.Subject}' (message_id='{response.MessageId}'). Call get_inbox(mode=\"message\") and respond_inbox_message with one of: {string.Join(", ", enabledResponseActions)}."
                : dialog is not null
                    ? $"Pressed native Continue to enter the press conference and opened dialog '{dialog.Title}'. Call respond_dialog."
                : !stillPending
                    ? $"Pressed native Continue for the pending press conference; FM27 transitioned to {after.CurrentDate} ({after.Stage} / {after.ContinueState})."
                    : "Pressed native Continue once for the pending press conference, but no press-conference UI or inbox invitation appeared. Inspect the screen before retrying.",
            ReadbackBefore = DescribeAdvanceState(before),
            ReadbackAfter = conv.IsActive
                ? $"Conversation ({conv.ConversationType}, {conv.Options.Count} options)"
                : response is not null
                    ? $"Inbox message {response.MessageId}: {response.Subject}"
                    : DescribeAdvanceState(after),
            FlowState = after
        };
    }

    internal static void DismissTutorialOverlayOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.name == "EndTutorialButton")
                {
                    NativeUiTableHelper.ClickButton(el.TryCast<SIButton>());
                    return;
                }
                if (el.name == "ContinueSection" && HasAncestorNamed(el, "TutorialPopup"))
                {
                    CollectButtonsUnder(el, b =>
                    {
                        if (NativeUiTableHelper.IsShown(b) && b.enabledInHierarchy)
                            NativeUiTableHelper.ClickButton(b);
                    });
                    return;
                }
            }
        }
        catch { }
    }

    internal static bool TryAnswerDialogOnMainThread(string action, string? buttonLabel)
    {
        try
        {
            var handler = FMDialogHandler.Instance;
            var mgr = DialogManager.Instance;
            var current = mgr is { m_isDialogVisible: true } ? mgr.m_currentDialog?.Value : null;
            if (handler is not null && current is not null)
            {
                switch (action)
                {
                    case "primary" when current.PrimaryButton is { IsVisible: true }:
                        handler.PressPrimaryButton(null);
                        return true;
                    case "secondary" or "cancel" when current.SecondaryButton is { IsVisible: true }:
                        handler.PressSecondaryButton(null);
                        return true;
                }
            }
        }
        catch { }

        // Fallback to visible dialog UI buttons (or exact button_label match)
        try
        {
            if (TryFindUiDialogOnMainThread(out _, out _, out _, out var candidates) && candidates.Count > 0)
            {
                SIButton? target = action switch
                {
                    "primary" => candidates.SingleOrDefault(b => IsPrimaryDialogButtonName(b.name)) ?? (candidates.Count == 1 ? candidates[0] : null),
                    "secondary" or "cancel" => candidates.SingleOrDefault(b => IsSecondaryDialogButtonName(b.name)),
                    "button_label" when !string.IsNullOrWhiteSpace(buttonLabel) =>
                        candidates.SingleOrDefault(b => ReadButtonText(b).Trim().Equals(buttonLabel.Trim(), StringComparison.OrdinalIgnoreCase)),
                    _ => null
                };
                if (target is not null && !DescribeButtonEvents(target).Contains("EventFmxRequestImmediateTransfer", StringComparison.Ordinal))
                    return NativeUiTableHelper.ClickButton(target);
            }
        }
        catch { }

        return false;
    }

    internal static string DescribeButtonEvents(SIButton button) => DescribeEventList(button.Events);

    internal static string DescribeDropdownEvents(SIDropdown dropdown)
    {
        try { return DescribeEventList(dropdown.SelectionEvents); }
        catch { return string.Empty; }
    }

    internal static string DescribeEventList(SI.Bindable.EventList? list)
    {
        try
        {
            if (list is null || list.Count == 0) return string.Empty;
            var parts = new List<string>(list.Count * 2);
            for (var i = 0; i < list.Count; i++)
            {
                var ev = list[i];
                if (ev is null) continue;
                parts.Add(ev.GetIl2CppType().Name);
                var ctxId = GameActionExecutor.ReadEventContextId(ev);
                if (!string.IsNullOrWhiteSpace(ctxId)) parts.Add(ctxId);
            }
            return string.Join(",", parts);
        }
        catch { return string.Empty; }
    }

    internal static string ReadButtonText(VisualElement element)
    {
        var texts = new List<string>();
        var stack = new Stack<VisualElement>();
        stack.Push(element);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (cur.TryCast<TextElement>() is { } te && !string.IsNullOrWhiteSpace(te.text))
                texts.Add(BindingAccess.CleanRichText(te.text));
            try
            {
                var h = cur.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--)
                    stack.Push(h.ElementAt(i));
            }
            catch { }
        }
        return string.Join(" ", texts.Distinct()).Trim();
    }

    internal static void CollectButtonsUnder(VisualElement root, Action<SIButton> onButton)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (cur.TryCast<SIButton>() is { } btn)
                onButton(btn);
            try
            {
                var h = cur.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--)
                    stack.Push(h.ElementAt(i));
            }
            catch { }
        }
    }

    private static bool HasAncestorNamed(VisualElement el, string name)
    {
        for (var p = el.parent; p is not null; p = p.parent)
            if (string.Equals(p.name, name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsTrue(string path) =>
        string.Equals(BindingAccess.TryReadString(path), "True", StringComparison.OrdinalIgnoreCase);

    private static GameActionApplyResult Fail(string message) => new()
    {
        Submitted = false,
        ObservedStatus = VerificationStatus.Failed,
        Message = message
    };
}
