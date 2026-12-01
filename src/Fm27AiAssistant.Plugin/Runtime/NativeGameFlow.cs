using FM.UI;
using Fm27AiAssistant.Core.Actions;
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
        "Messages", "AroundTheWorld", "CompetitionHub", "ManagerVacancies", "TransferHub",
        "NewsForYou", "CompetitionOverview", "DataHub", "YouthSetup"
    };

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
        var dialog = ReadActiveDialogOnMainThread();
        var conv = NativeInboxAndTalk.ReadActiveConversationOnMainThread();

        var unreadCount = 0;
        var mustRespondCount = 0;
        if (header.Save.IsLoaded)
        {
            var inbox = NativeInboxAndTalk.ReadInboxListOnMainThread("all", 50);
            unreadCount = inbox.TotalUnread;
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
        if (conv.IsActive)
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "Conversation",
                Summary = $"{conv.ConversationType}: {conv.PromptText}".Trim(),
                SuggestedTool = "respond_conversation"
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
                Summary = "Squad shirt numbers must be confirmed.",
                SuggestedTool = "get_shirt_numbers"
            });
        }
        if (string.Equals(mustRespondGroup, "3", StringComparison.Ordinal))
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "TransferOffer",
                Summary = "A transfer or loan offer requires a response.",
                GroupingCode = "3",
                SuggestedTool = "get_transfer_offers"
            });
        }
        else if (string.Equals(mustRespondGroup, "14", StringComparison.Ordinal))
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "SetPieceWizard",
                Summary = "Set-piece setup wizard or intro briefing requires completion.",
                GroupingCode = "14",
                SuggestedTool = "propose_setup_wizard"
            });
        }
        else if (string.Equals(mustRespondGroup, "1", StringComparison.Ordinal) ||
                 string.Equals(continueState, "NeedAction", StringComparison.OrdinalIgnoreCase) ||
                 mustRespondCount > 0)
        {
            blockers.Add(new PendingBlockerSnapshot
            {
                Kind = "MustRespondMessage",
                Summary = $"Must-respond inbox item(s) pending ({mustRespondCount}).",
                GroupingCode = mustRespondGroup,
                SuggestedTool = "list_inbox_messages"
            });
        }

        var stage = !header.Save.IsLoaded ? "MainMenu"
            : isSaving ? "Saving"
            : isProcessing ? "Processing"
            : dialog is { IsOpen: true } ? "Dialog"
            : conv.IsActive ? "Conversation"
            : (isDuringMatch || MatchDayContinueStates.Contains(continueState)) ? "MatchDay"
            : "Daily";

        var canContinue = header.Save.IsLoaded && !isProcessing && !isSaving &&
                          dialog is not { IsOpen: true } &&
                          (PassableContinueStates.Contains(continueState) || string.Equals(mustRespondGroup, "0", StringComparison.Ordinal));

        return new GameFlowStateSnapshot
        {
            IsLoaded = header.Save.IsLoaded,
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

                    return new ActiveDialogSnapshot
                    {
                        IsOpen = true,
                        Title = BindingAccess.CleanRichText(current.Title ?? current.Type ?? string.Empty),
                        Body = BindingAccess.CleanRichText(current.Type ?? string.Empty),
                        PrimaryLabel = primary,
                        SecondaryLabel = secondary,
                        CancelLabel = tertiary ?? secondary,
                        Buttons = buttons
                    };
                }
            }
        }
        catch { }

        // UI Toolkit fallback for panel-based dialogs (e.g. TeamSelectionInfoDialog)
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.name != "dialog-title" || !NativeUiTableHelper.IsShown(el)) continue;
                var titleText = el.TryCast<TextElement>()?.text ?? string.Empty;
                VisualElement? root = el;
                for (var depth = 0; depth < 8 && root?.parent is not null; depth++)
                {
                    root = root.parent;
                    if (root.Q<TextElement>("dialog-description") is not null) break;
                }
                if (root is null) continue;
                var desc = root.Q<TextElement>("dialog-description")?.text ?? string.Empty;
                var buttons = new List<string>();
                string? primary = null;
                string? secondary = null;
                CollectButtonsUnder(root, btn =>
                {
                    if (!NativeUiTableHelper.IsShown(btn) || !btn.enabledInHierarchy) return;
                    var label = ReadButtonText(btn);
                    if (string.IsNullOrWhiteSpace(label)) return;
                    buttons.Add(label);
                    if (primary is null && (btn.name?.Contains("-primary-", StringComparison.OrdinalIgnoreCase) ?? false))
                        primary = label;
                    else if (secondary is null && (btn.name?.Contains("-secondary-", StringComparison.OrdinalIgnoreCase) ?? false))
                        secondary = label;
                });
                return new ActiveDialogSnapshot
                {
                    IsOpen = true,
                    Title = BindingAccess.CleanRichText(titleText),
                    Body = BindingAccess.CleanRichText(desc),
                    PrimaryLabel = primary ?? buttons.FirstOrDefault(),
                    SecondaryLabel = secondary ?? (buttons.Count > 1 ? buttons[1] : null),
                    CancelLabel = secondary ?? (buttons.Count > 1 ? buttons[^1] : null),
                    Buttons = buttons
                };
            }
        }
        catch { }

        return null;
    }

    public static async Task<GameActionApplyResult> ExecuteAdvanceGameAsync(ActionStep step, CancellationToken ct)
    {
        var mode = step.Parameters.GetValueOrDefault("mode", "step").Trim().ToLowerInvariant();
        var targetDate = step.Parameters.GetValueOrDefault("targetDate");
        var maxDays = int.TryParse(step.Parameters.GetValueOrDefault("maxDays"), out var md) && md > 0 ? Math.Min(md, 60) : 14;
        var markRead = bool.TryParse(step.Parameters.GetValueOrDefault("markReadBeforeContinue"), out var mr) && mr;

        var startState = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
        if (!startState.IsLoaded)
            return Fail("Load a save in FM27 before advancing the game.");

        var startDate = startState.CurrentDate;
        var presses = 0;
        var maxPresses = mode == "step" ? 1 : maxDays * 3;
        var stopReason = "Advanced";

        for (var i = 0; i < maxPresses; i++)
        {
            ct.ThrowIfCancellationRequested();
            await MainThreadDispatcher.RunAsync(DismissTutorialOverlayOnMainThread, ct);

            var current = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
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
            if (i > 0 && mode == "until_date" && !string.IsNullOrWhiteSpace(targetDate) &&
                string.Compare(current.CurrentDate, targetDate, StringComparison.Ordinal) >= 0)
            {
                stopReason = $"Reached target date {current.CurrentDate}";
                break;
            }
            if (current.Blockers.Any(b => b.Kind is "MustRespondMessage" or "TransferOffer" or "ShirtNumbers" or "SetPieceWizard"))
            {
                stopReason = $"Stopped at blocker: {current.Blockers[0].Summary}";
                break;
            }

            if (markRead && current.UnreadInboxCount > 0)
            {
                await MainThreadDispatcher.RunAsync(NativeInboxAndTalk.TryMarkAllMessagesReadOnMainThread, ct);
                await Task.Delay(250, ct);
            }

            var sent = await MainThreadDispatcher.RunAsync(TryTriggerContinueOnMainThread, ct);
            if (!sent)
            {
                stopReason = "Continue event/button was not available.";
                break;
            }
            presses++;

            // Wait for processing to begin and finish settling.
            await Task.Delay(350, ct);
            var settleDeadline = Environment.TickCount64 + 60_000;
            while (Environment.TickCount64 < settleDeadline)
            {
                ct.ThrowIfCancellationRequested();
                var busy = await MainThreadDispatcher.RunAsync(IsProcessingOnMainThread, ct);
                if (!busy)
                {
                    await Task.Delay(300, ct);
                    if (!await MainThreadDispatcher.RunAsync(IsProcessingOnMainThread, ct))
                        break;
                }
                await Task.Delay(250, ct);
            }

            if (mode == "step")
            {
                var afterStep = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
                stopReason = afterStep.Blockers.Count > 0
                    ? $"Stopped at {afterStep.Blockers[0].Kind}: {afterStep.Blockers[0].Summary}"
                    : $"Advanced to {afterStep.CurrentDate} ({afterStep.ContinueState})";
                break;
            }
        }

        var endState = await MainThreadDispatcher.RunAsync(ReadGameFlowStateOnMainThread, ct);
        return new GameActionApplyResult
        {
            Submitted = presses > 0,
            ObservedStatus = presses > 0 ? VerificationStatus.Applied : VerificationStatus.Rejected,
            Message = stopReason,
            ReadbackBefore = $"{startDate} ({startState.ContinueState})",
            ReadbackAfter = $"{endState.CurrentDate} ({endState.Stage} / {endState.ContinueState})"
        };
    }

    public static async Task<GameActionApplyResult> ExecuteRespondDialogAsync(ActionStep step, CancellationToken ct)
    {
        var action = step.Parameters.GetValueOrDefault("action", "primary").Trim().ToLowerInvariant();
        var buttonLabel = step.Parameters.GetValueOrDefault("buttonLabel");
        var expectedTitle = step.Parameters.GetValueOrDefault("expectedTitle");

        var before = await MainThreadDispatcher.RunAsync(ReadActiveDialogOnMainThread, ct);
        if (before is not { IsOpen: true })
            return Fail("No native modal dialog is currently open in FM27.");

        if (!string.IsNullOrWhiteSpace(expectedTitle) &&
            !before.Title.Contains(expectedTitle, StringComparison.OrdinalIgnoreCase))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Stale,
                Message = $"Open dialog title '{before.Title}' did not match expected '{expectedTitle}'.",
                ReadbackBefore = before.Title
            };
        }

        var submitted = await MainThreadDispatcher.RunAsync(() => TryAnswerDialogOnMainThread(action, buttonLabel), ct);
        if (!submitted)
            return Fail($"Could not invoke dialog action '{action}' on '{before.Title}'.");

        await Task.Delay(450, ct);
        var after = await MainThreadDispatcher.RunAsync(ReadActiveDialogOnMainThread, ct);
        var closedOrChanged = after is not { IsOpen: true } || !string.Equals(after.Title, before.Title, StringComparison.Ordinal);

        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = closedOrChanged ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = closedOrChanged
                ? (after is { IsOpen: true } ? $"Answered '{before.Title}'; next dialog '{after.Title}' opened." : $"Dialog '{before.Title}' answered and closed.")
                : $"Submitted '{action}', but dialog '{before.Title}' is still visible.",
            ReadbackBefore = before.Title,
            ReadbackAfter = after is { IsOpen: true } ? after.Title : "Closed"
        };
    }

    internal static bool IsProcessingOnMainThread()
    {
        if (IsTrue("game.GameProcessing") || IsTrue("game.GameWaiting") || IsTrue("game.GameSaving"))
            return true;
        try
        {
            foreach (var mod in Resources.FindObjectsOfTypeAll<ContinueManagerModule>())
            {
                if (mod is null || !mod.isActiveAndEnabled) continue;
                if (mod.IsProcessing || mod.m_isProcessingInstantResult ||
                    mod.m_processingCardTimerCoroutine is not null || mod.m_currentAction is not null)
                    return true;
            }
        }
        catch { }
        return false;
    }

    internal static bool TryTriggerContinueOnMainThread()
    {
        DismissTutorialOverlayOnMainThread();
        // Prefer enabled continue-button with ContinueGame event (works reliably on Today's Fixtures & matchday too)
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
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { }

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

    internal static void DismissTutorialOverlayOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.name == "EndTutorialButton")
                {
                    el.TryCast<SIButton>()?.SimulateButtonClick(false);
                    return;
                }
                if (el.name == "ContinueSection" && HasAncestorNamed(el, "TutorialPopup"))
                {
                    CollectButtonsUnder(el, b =>
                    {
                        if (NativeUiTableHelper.IsShown(b) && b.enabledInHierarchy)
                            b.SimulateButtonClick(false);
                    });
                    return;
                }
            }
        }
        catch { }
    }

    private static bool TryAnswerDialogOnMainThread(string action, string? buttonLabel)
    {
        try
        {
            var handler = FMDialogHandler.Instance;
            if (handler is not null && DialogManager.Instance is { m_isDialogVisible: true })
            {
                switch (action)
                {
                    case "primary":
                        handler.PressPrimaryButton(null);
                        return true;
                    case "secondary":
                    case "cancel":
                        handler.PressSecondaryButton(null);
                        return true;
                }
            }
        }
        catch { }

        // Fallback to visible dialog UI buttons (or exact button_label match)
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.name != "dialog-title" || !NativeUiTableHelper.IsShown(el)) continue;
                VisualElement? root = el;
                for (var depth = 0; depth < 8 && root?.parent is not null; depth++)
                {
                    root = root.parent;
                    if (root.Q<TextElement>("dialog-description") is not null) break;
                }
                if (root is null) continue;
                var candidates = new List<SIButton>();
                CollectButtonsUnder(root, b =>
                {
                    if (NativeUiTableHelper.IsShown(b) && b.enabledInHierarchy)
                        candidates.Add(b);
                });
                SIButton? target = action switch
                {
                    "primary" => candidates.FirstOrDefault(b => b.name?.Contains("-primary-", StringComparison.OrdinalIgnoreCase) ?? false) ?? candidates.FirstOrDefault(),
                    "secondary" or "cancel" => candidates.FirstOrDefault(b => b.name?.Contains("-secondary-", StringComparison.OrdinalIgnoreCase) ?? false) ?? (candidates.Count > 1 ? candidates[^1] : null),
                    "button_label" when !string.IsNullOrWhiteSpace(buttonLabel) =>
                        candidates.FirstOrDefault(b => ReadButtonText(b).Equals(buttonLabel.Trim(), StringComparison.OrdinalIgnoreCase)) ??
                        candidates.FirstOrDefault(b => ReadButtonText(b).Contains(buttonLabel.Trim(), StringComparison.OrdinalIgnoreCase)),
                    _ => null
                };
                if (target is not null)
                {
                    target.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { }

        return false;
    }

    internal static string DescribeButtonEvents(SIButton button)
    {
        try
        {
            var parts = new List<string>();
            foreach (var prop in button.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (prop.PropertyType != typeof(EventList)) continue;
                var list = prop.GetValue(button) as EventList;
                if (list is null || list.Count == 0) continue;
                for (var i = 0; i < list.Count; i++)
                {
                    var ev = list[i];
                    if (ev is null) continue;
                    var typeName = ev.GetIl2CppType().Name;
                    parts.Add(typeName);
                    if (ev.TryCast<FM.GamePlugin.EventToPlugin>() is { } pEv)
                        parts.Add(pEv.ID.ToString());
                }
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
