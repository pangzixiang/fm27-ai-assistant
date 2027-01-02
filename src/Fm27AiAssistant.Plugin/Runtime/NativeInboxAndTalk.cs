using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Pure-MCP native FM27 inbox reader/responder and conversation (press conference, team talk, player/board meeting) handler.
/// </summary>
internal static class NativeInboxAndTalk
{
    public static InboxListSnapshot ReadInboxListOnMainThread(string? filter, int limit, IEnumerable<string>? paths = null)
    {
        var normalizedFilter = (filter ?? "all").Trim().ToLowerInvariant();
        var items = new List<InboxMessageListItem>();
        var totalUnread = 0;
        var mustRespondCount = 0;
        var unresolvedResponse = false;
        // Flow supplies its own scan and reads the portal count separately.
        var portal = paths is null ? ReadPortalOnMainThread() : null;

        try
        {
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // The inbox may be virtualized. Prefer the current portal rows for unread
            // queries even when the corresponding NewsItemButton has not mounted yet.
            var news = paths ?? BindingAccess.EnumeratePaths();
            if (normalizedFilter == "unread" && portal != null)
                news = portal.Rows.Select(row => $"{row["_row"]}.NewsTitleString").Concat(news);
            foreach (var path in news)
            {
                if (!path.EndsWith(".NewsTitleString", StringComparison.Ordinal)) continue;
                var prefix = path[..^".NewsTitleString".Length];
                var subject = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                if (string.IsNullOrWhiteSpace(subject)) continue;

                var id = BindingAccess.TryReadString($"{prefix}.UniqueId");
                if (!InboxMessageReadRules.IsMessageId(id))
                {
                    // Header and news tiles also have titles. Their binding paths cannot
                    // select an inbox message. Keep independent evidence of a blocker.
                    if (IsPrefixAwaitingResponse(prefix))
                    {
                        unresolvedResponse = true;
                        mustRespondCount++;
                    }
                    continue;
                }
                if (!seenIds.Add(id)) continue;

                var hasBeenRead = ReadFlag(prefix, "NewsItemHasBeenRead", subject);
                var hasResponded = ReadFlag(prefix, "NewsHasResponded", subject) == true;
                var canRespond = IsTrue($"{prefix}.CanRespond") && !InboxMessageReadRules.CompletedPress(subject, hasResponded);
                var isPriority = IsTrue($"{prefix}.NewsItemIsPriority");
                var mustRespond = isPriority && canRespond && !hasResponded;
                var isUnread = InboxMessageReadRules.IsUnread(subject, hasBeenRead, canRespond, hasResponded);

                if (isUnread) totalUnread++;
                if (mustRespond) mustRespondCount++;

                var include = normalizedFilter switch
                {
                    "unread" => isUnread,
                    "must_respond" => mustRespond,
                    "tasks" => mustRespond || canRespond,
                    _ => true
                };
                if (!include || items.Count >= Math.Clamp(limit, 1, 100)) continue;

                var sender = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{prefix}.NewsPersonSender.Name") ?? string.Empty);
                var date = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{prefix}.Date")
                           ?? BindingAccess.TryReadString($"{prefix}.NewsItemTimeSent") ?? string.Empty);
                var category = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{prefix}.TagsList") ?? string.Empty);

                items.Add(new InboxMessageListItem
                {
                    MessageId = id,
                    Index = items.Count + 1,
                    Date = date,
                    Subject = subject,
                    Sender = sender,
                    Category = category,
                    IsUnread = isUnread,
                    MustRespond = mustRespond,
                    HasActionButtons = canRespond
                });
            }
        }
        catch { }

        var count = Math.Max(portal?.Count ?? 0, totalUnread);
        return new InboxListSnapshot
        {
            Filter = normalizedFilter,
            TotalUnread = count,
            MustRespondCount = mustRespondCount,
            Note = unresolvedResponse ? "A required response has no usable message ID yet. Check get_game_flow_state and get_inbox(mode=alerts)."
                : normalizedFilter == "unread" && count > items.Count
                    ? "Only part of the unread list is available. Check get_inbox(mode=alerts) and read numeric IDs with isUnread=true."
                    : null,
            Messages = items
        };
    }

    public static async Task<InboxMessageDetailSnapshot> ReadInboxMessageAsync(string messageId, CancellationToken ct)
    {
        if (!InboxMessageReadRules.IsMessageId(messageId))
            return new InboxMessageDetailSnapshot { MessageId = messageId, Note = "Use a numeric message ID from get_inbox." };
        InboxMessageDetailSnapshot? lastFound = null;
        var interacted = false;
        // Portal news cards have a partial row list. Mount the full messages pane before
        // selecting a row there. A transfer HUD selection is only an intermediate route.
        var transferOpened = false;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt == 1 || !await MainThreadDispatcher.RunAsync(NativeScreenNavigation.IsMessagesPanelContentVisibleOnMainThread, ct))
            {
                if (!transferOpened && await MainThreadDispatcher.RunAsync(NativeGameFlow.TryOpenTransferResponseOnMainThread, ct))
                {
                    transferOpened = true;
                    await Task.Delay(500, ct);
                }
                else
                    await NativeScreenNavigation.NavigateAsync("inbox", null, ct);
                interacted = true;
            }

            var clickedOnAttempt = false;
            for (var poll = 0; poll < InboxMessageReadRules.MaxPollsPerAttempt; poll++)
            {
                var (detail, clicked) = await MainThreadDispatcher.RunAsync(
                    () =>
                    {
                        var alreadySelected = IsNewsItemSelectedInHandlerOnMainThread(messageId);
                        var current = TrySelectAndReadInboxMessageOnMainThread(messageId, clickRow: false, out _);
                        var currentlyReady = InboxMessageReadRules.IsReadyToReturn(current, poll, clickedThisPoll: false);
                        if (InboxMessageReadRules.ShouldClickInboxRow(alreadySelected, currentlyReady, poll, clickedOnAttempt))
                        {
                            var didClick = false;
                            var afterClick = TrySelectAndReadInboxMessageOnMainThread(messageId, clickRow: true, out didClick);
                            if (!didClick && !afterClick.Found &&
                                InboxMessageReadRules.InboxScrollPosition(attempt, poll) is { } offset)
                                ScrollInboxRowsOnMainThread(offset);
                            return (afterClick, didClick);
                        }
                        return (current, false);
                    }, ct);
                if (clicked) clickedOnAttempt = true;
                interacted |= clicked;
                detail = detail with { NavigationAttempted = interacted };

                if (detail.Found &&
                    (lastFound is null ||
                     !InboxMessageReadRules.HasEnabledAction(lastFound) ||
                     InboxMessageReadRules.HasEnabledAction(detail)))
                {
                    lastFound = detail;
                }

                var decision = InboxMessageReadRules.DecideAfterPoll(attempt, poll, clickedOnAttempt, clicked, detail);
                if (decision == InboxReadPollDecision.ReturnNow)
                    return detail;
                if (decision == InboxReadPollDecision.JumpToInboxNavigation)
                    break;

                await Task.Delay(150, ct);
            }

            if (InboxMessageReadRules.ShouldStopAfterAttempt(attempt, lastFound))
                return lastFound!;
        }
        return lastFound ?? new InboxMessageDetailSnapshot { MessageId = messageId, Note = "FM27 did not display the requested message." };
    }

    private static void ScrollInboxRowsOnMainThread(float share)
    {
        if (!NativeScreenNavigation.IsMessagesPanelContentVisibleOnMainThread()) return;
        foreach (var row in NativeUiTableHelper.AllElements())
        {
            if (row.name != "NewsItemButton" || !NativeUiTableHelper.IsShown(row)) continue;
            for (var parent = row.hierarchy.parent; parent != null; parent = parent.hierarchy.parent)
            {
                var view = parent.TryCast<ScrollView>() ?? parent.TryCast<StreamedListView>()?.ScrollViewToScroll;
                if (view?.verticalScroller is not { } bar || bar.highValue <= bar.lowValue) continue;
                bar.value = bar.lowValue + share * (bar.highValue - bar.lowValue);
                return;
            }
        }
    }

    internal static InboxMessageDetailSnapshot? ReadSelectedResponseOnMainThread()
    {
        var content = NativeUiTableHelper.AllElements().FirstOrDefault(element =>
            element.name == "MessagesToolBlockMessageContent" && NativeUiTableHelper.IsShown(element));
        if (content is null)
            return null;

        var body = NativeGameFlow.ReadButtonText(content);
        var matchingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in BindingAccess.EnumeratePaths())
        {
            if (!path.EndsWith(".NewsTitleString", StringComparison.Ordinal))
                continue;
            var prefix = path[..^".NewsTitleString".Length];
            var subject = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty).Trim();
            if (subject.Length == 0 || !body.Contains(subject, StringComparison.OrdinalIgnoreCase) ||
                !IsTrue($"{prefix}.CanRespond"))
                continue;
            var id = BindingAccess.TryReadString($"{prefix}.UniqueId");
            if (InboxMessageReadRules.IsMessageId(id))
                matchingIds.Add(id);
        }

        if (matchingIds.Count != 1)
            return null;
        var detail = TrySelectAndReadInboxMessageOnMainThread(matchingIds.Single(), clickRow: false);
        return detail.Found && detail.Actions.Any(a => a.IsEnabled) ? detail : null;
    }

    public static async Task<GameActionApplyResult> ExecuteRespondInboxMessageAsync(ActionStep step, CancellationToken ct)
    {
        if (bool.TryParse(step.Parameters.GetValueOrDefault("markAllRead"), out var markAll) && markAll)
        {
            var beforeUnread = await MainThreadDispatcher.RunAsync(ReadPortalOnMainThread, ct);
            var marked = false;
            var afterUnread = beforeUnread;
            for (var poll = 0; poll < 16 && afterUnread.Count != 0; poll++)
            {
                if (poll == 1 && !marked)
                    await NativeScreenNavigation.NavigateAsync("inbox", null, ct);
                if (poll > 0) await Task.Delay(150, ct);
                // Switching to the inbox can itself clear the last unread item. Wait for binding
                // and the enabled control together. Once clicked, only observe, never click again.
                (afterUnread, marked) = await MainThreadDispatcher.RunAsync(() =>
                {
                    var portal = ReadPortalOnMainThread();
                    return (portal, marked || portal.Count > 0 && TryMarkAllMessagesReadOnMainThread());
                }, ct);
            }
            var cleared = afterUnread.Count == 0;
            return new GameActionApplyResult
            {
                Submitted = marked,
                ObservedStatus = cleared ? VerificationStatus.Applied : marked ? VerificationStatus.Unverified : VerificationStatus.Failed,
                ReadbackBefore = beforeUnread.Describe(),
                ReadbackAfter = afterUnread.Describe(),
                Message = cleared
                    ? marked ? "Marked all inbox messages as read." : "FM27 reports zero unread portal messages."
                    : marked ? "FM27 did not confirm that all portal messages were read."
                    : "No verified mark-all-read control and count. Nothing submitted. Check get_inbox(mode=alerts) for numeric IDs with isUnread=true and recheck get_game_flow_state."
            };
        }

        var messageId = step.Parameters.GetValueOrDefault("messageId", string.Empty);
        var actionId = step.Parameters.GetValueOrDefault("actionId", string.Empty);
        var sale = InboxMessageReadRules.IsImmediateSale(actionId);
        var expectedSubject = step.Parameters.GetValueOrDefault("expectedSubject");

        var detail = await ReadInboxMessageAsync(messageId, ct);
        if (!detail.Found)
        {
            // No action was attempted. Only a mounted, populated inbox can prove that the
            // supplied ID is absent from the current list. Keep navigation failures visible.
            var missing = await MainThreadDispatcher.RunAsync(() =>
                InboxMessageReadRules.IsMissingFromLoadedList(messageId,
                    NativeScreenNavigation.IsMessagesPanelContentVisibleOnMainThread(),
                    TryFindInboxBindingPrefixOnMainThread(messageId) != null,
                    ReadInboxListOnMainThread("all", 100).Messages.Select(row => row.MessageId)), ct);
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = missing ? VerificationStatus.Stale : VerificationStatus.Failed,
                Message = missing
                    ? $"Message '{messageId}' is absent from the current inbox list. Refresh get_inbox and verify the exact item and action. For transfer offers check the current offer ID. No response was sent."
                    : $"Cannot verify inbox message '{messageId}' and its content. Check the Messages pane and get_game_flow_state. No response was sent."
            };
        }

        if (sale ? expectedSubject != detail.Subject :
            !string.IsNullOrWhiteSpace(expectedSubject) && !detail.Subject.Contains(expectedSubject, StringComparison.OrdinalIgnoreCase))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Stale,
                Message = $"Message subject '{detail.Subject}' did not match expected '{expectedSubject}'.",
                ReadbackBefore = detail.Subject
            };
        }

        InboxMessageDetailSnapshot selection = detail;
        bool triggered = false;
        InboxResponseState before = null!;
        for (var invokePoll = 0; invokePoll < 8; invokePoll++)
        {
            if (invokePoll > 0)
                await Task.Delay(150, ct);

            (selection, triggered, before) = await MainThreadDispatcher.RunAsync(() =>
            {
                var selected = ReadSelectedInboxMessageOnMainThread(messageId);
                var state = ReadInboxResponseStateOnMainThread(messageId);
                var currentAction = InboxMessageReadRules.ResolveEnabledAction(selected, actionId);
                var canInvoke = currentAction != null &&
                    string.Equals(selected.Subject, detail.Subject, StringComparison.OrdinalIgnoreCase);
                if (step.Parameters.ContainsKey("teamMeeting"))
                    canInvoke &= InboxMessageReadRules.MeetingAction(selected) == actionId;
                return (selected, canInvoke && (sale
                    ? state.Dialog.Matches(DialogIdentity.Empty) && TryOpenSaleOnMainThread(currentAction!)
                    : TryInvokeInboxActionOnMainThread(currentAction!)), state);
            }, ct);

            // Wait if only a delegate button is mounted. Never invoke a response twice.
            if (triggered || !selection.Found ||
                !string.Equals(selection.Subject, detail.Subject, StringComparison.OrdinalIgnoreCase) ||
                InboxMessageReadRules.ResolveEnabledAction(selection, actionId) != null)
                break;
        }
        if (!triggered && (!selection.Found ||
            !string.Equals(selection.Subject, detail.Subject, StringComparison.OrdinalIgnoreCase)))
            return new GameActionApplyResult
            {
                Submitted = false, ObservedStatus = VerificationStatus.Stale,
                Message = $"Inbox selection changed before responding to '{messageId}'. Recheck the message and enabled actions. No response was sent."
            };

        if (selection.Found && !InboxMessageReadRules.HasEnabledAction(selection))
        {
            return new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.Rejected,
                Message = selection.MustRespond
                    ? $"FM27 exposes no enabled response for '{selection.Subject}' ({messageId}). Call advance_game in step mode to check native Continue, or inspect the message in FM27."
                    : $"FM27 exposes no enabled response for '{selection.Subject}' ({messageId}). Refresh the inbox to see the current message state."
            };
        }
        if (!triggered)
        {
            var available = string.Join(", ", selection.Actions.Where(a => a.IsEnabled).Select(a => a.ActionId));
            if (InboxMessageReadRules.ResolveEnabledAction(selection, actionId) == null)
                return new GameActionApplyResult
                {
                    Submitted = false, ObservedStatus = VerificationStatus.Rejected,
                    Message = $"No exact enabled response '{actionId}' on '{detail.Subject}'. Available actions: {available}. No response was sent."
                };
            var notApplied = DirectActionVerification.Describe(
                DirectActionVerification.Classify(new DirectActionObservation { Submitted = false }));
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Verification = notApplied,
                Message = $"Could not invoke inbox action '{actionId}' on '{detail.Subject}'. Available actions: {available} (verification={notApplied})"
            };
        }

        if (sale)
        {
            // The news stays unchanged behind the form. A pending reply count of zero,
            // screen change or unrelated modal cannot verify the early transfer request.
            GameFlowStateSnapshot? observed = null;
            for (var i = 0; i < InboxResponsePolls; i++)
            {
                await Task.Delay(InboxResponsePollMs, ct);
                observed = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadGameFlowStateOnMainThread, ct);
                if (observed.ActiveDialog is not { } panel || !ImmediateTransferRules.HasReviewableTerms(panel)) continue;
                return new GameActionApplyResult
                {
                    Submitted = true, ObservedStatus = VerificationStatus.Applied, FlowState = observed,
                    Message = "Opened immediate transfer terms only. No transfer requested. Review the player, club and fee before responding.",
                    ReadbackBefore = detail.Subject, ReadbackAfter = $"{panel.Title}: {panel.Body}", NextAction = "get_game_flow_state"
                };
            }
            return new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.Unverified, FlowState = observed,
                Verification = "appliedButUnconfirmed", Message = "Could not verify the immediate transfer panel. Do not repeat the click."
            };
        }

        // Verify by a change in the observable flow state instead of a fixed poll: a response that opens a dialog,
        // starts a conversation, clears must-respond, swaps the action list or moves to another screen is confirmed.
        var last = before;
        string? change = null;
        for (var poll = 0; poll < InboxResponsePolls && change is null; poll++)
        {
            await Task.Delay(InboxResponsePollMs, ct);
            last = await MainThreadDispatcher.RunAsync(() => ReadInboxResponseStateOnMainThread(messageId), ct);
            change = DescribeInboxResponseChange(before, last, detail);
        }
        if (change is not null)
            return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied,
                Message = $"Submitted '{actionId}' on '{detail.Subject}': {change}.", ReadbackAfter = change };

        var flow = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadGameFlowStateOnMainThread, ct);
        var verdict = DirectActionVerification.Classify(new DirectActionObservation
        {
            Submitted = true,
            DialogChanged = !last.Dialog.Matches(before.Dialog),
            FlowStateChanged = last.MustRespondCount != before.MustRespondCount ||
                               !string.Equals(last.ActiveScreen, before.ActiveScreen, StringComparison.Ordinal) ||
                               !string.Equals(last.ConversationType, before.ConversationType, StringComparison.Ordinal) ||
                               !string.Equals(last.BlockerKey, before.BlockerKey, StringComparison.Ordinal),
            ExpectedSignalObserved = false
        });
        var hint = detail.Subject.Contains("定位球") || detail.Subject.Contains("set piece", StringComparison.OrdinalIgnoreCase)
            ? " Open the native setup with propose_setup_wizard (target=set_pieces)." : string.Empty;
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = verdict == DirectActionVerdict.Applied ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Verification = DirectActionVerification.Describe(verdict),
            Message = $"Submitted '{actionId}' but FM27 has not shown a change for '{detail.Subject}' within {InboxResponsePolls * InboxResponsePollMs / 1000}s (verification={DirectActionVerification.Describe(verdict)}).{hint}",
            ReadbackAfter = DescribeFlowForReadback(flow),
            FlowState = flow
        };
    }

    private const int InboxResponsePolls = 20;
    private const int InboxResponsePollMs = 250;

    private sealed record InboxResponseState(
        bool SetPieceWizardVisible,
        DialogIdentity Dialog,
        string? ConversationType,
        string ActiveScreen,
        int MustRespondCount,
        string BlockerKey,
        bool MessageFound,
        bool MessageMustRespond,
        bool MessageAwaitingResponse,
        string ActionKey);

    private static InboxResponseState ReadInboxResponseStateOnMainThread(string messageId)
    {
        var flow = NativeGameFlow.ReadGameFlowStateOnMainThread();
        var current = TrySelectAndReadInboxMessageOnMainThread(messageId, clickRow: false, out _);
        return new InboxResponseState(
            GameActionExecutor.IsSetPieceCreatorVisible(),
            DialogIdentity.From(flow.ActiveDialog),
            flow.ActiveConversationType,
            flow.ActiveScreen,
            flow.MustRespondCount,
            string.Join("~", flow.Blockers.Select(blocker => $"{blocker.Kind}:{blocker.TargetId}:{blocker.GroupingCode}")),
            current.Found,
            current.MustRespond,
            IsMessageAwaitingResponseOnMainThread(messageId),
            string.Join("~", current.Actions.Select(action => action.ActionId)));
    }

    private static string? DescribeInboxResponseChange(
        InboxResponseState before, InboxResponseState current, InboxMessageDetailSnapshot detail)
    {
        if (current.SetPieceWizardVisible && !before.SetPieceWizardVisible)
            return "Set-piece setup wizard";
        if (!current.Dialog.Matches(before.Dialog))
            return current.Dialog.Key.Length == 0 ? "Dialog closed" : $"Dialog: {current.Dialog.Title}";
        if (!string.Equals(current.ConversationType, before.ConversationType, StringComparison.Ordinal))
            return current.ConversationType ?? "Conversation ended";
        if (current.MustRespondCount != before.MustRespondCount)
            return $"mustRespond {before.MustRespondCount}->{current.MustRespondCount}";
        if (!string.Equals(current.ActiveScreen, before.ActiveScreen, StringComparison.Ordinal))
            return $"screen {before.ActiveScreen}->{current.ActiveScreen}";
        if (!string.Equals(current.BlockerKey, before.BlockerKey, StringComparison.Ordinal))
            return "blockers changed";
        if (current.MessageFound && detail.MustRespond && !current.MessageMustRespond)
            return "Inbox response completed";
        if (current.MessageFound && !string.Equals(current.ActionKey, before.ActionKey, StringComparison.Ordinal))
            return "Inbox response changed";
        if (!current.MessageFound && detail.MustRespond && !current.MessageAwaitingResponse)
            return "Inbox response completed";
        return null;
    }

    private static string DescribeFlowForReadback(GameFlowStateSnapshot flow) =>
        $"activeDialog={(flow.ActiveDialog is { IsOpen: true } dialog ? $"{dialog.Title} (buttons={string.Join("/", dialog.Buttons)})" : "none")}; " +
        $"blockers=[{string.Join("; ", flow.Blockers.Select(blocker => $"{blocker.Kind}: {blocker.Summary}"))}]; " +
        $"mustRespondCount={flow.MustRespondCount}";

    /// <summary>Re-checks an inbox response by message id: FM27 no longer awaiting a response means it was applied.</summary>
    public static async Task<GameActionApplyResult> ReadbackRespondInboxMessageAsync(ActionStep step, CancellationToken ct)
    {
        if (bool.TryParse(step.Parameters.GetValueOrDefault("markAllRead"), out var markAll) && markAll)
        {
            var unread = await MainThreadDispatcher.RunAsync(ReadPortalOnMainThread, ct);
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = unread.Count == 0 ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = unread.Count == 0
                    ? "FM27 reports zero unread portal messages."
                    : $"FM27 still reports {unread.Count?.ToString() ?? "unknown"} unread portal messages.",
                ReadbackAfter = unread.Describe()
            };
        }

        var messageId = step.Parameters.GetValueOrDefault("messageId", string.Empty);
        if (string.IsNullOrWhiteSpace(messageId))
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Unverified,
                Message = "The step carries no messageId, so the inbox response cannot be read back."
            };

        // An optional early sale never required a reply, even before the original click.
        if (InboxMessageReadRules.IsImmediateSale(step.Parameters.GetValueOrDefault("actionId")))
            return new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.Unverified, ReadbackUnsupported = true,
                Message = "An optional inbox reply cannot establish whether a transfer was requested."
            };

        var (known, awaiting, state) = await MainThreadDispatcher.RunAsync(() =>
        {
            var prefix = TryFindInboxBindingPrefixOnMainThread(messageId);
            var current = TrySelectAndReadInboxMessageOnMainThread(messageId, clickRow: false, out _);
            return (prefix is not null,
                    prefix is not null && IsPrefixAwaitingResponse(prefix),
                    $"mustRespond={current.MustRespond} actions=[{string.Join("~", current.Actions.Select(action => action.ActionId))}]");
        }, ct);

        if (!known)
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Unverified,
                Message = $"Inbox message '{messageId}' is not in FM27's bindings any more; the response cannot be read back.",
                ReadbackAfter = state
            };
        if (awaiting)
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Unverified,
                Message = $"FM27 still lists '{messageId}' as awaiting a response, so the earlier click did not register.",
                ReadbackAfter = state
            };
        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = VerificationStatus.Applied,
            Message = $"FM27 no longer requires a response for '{messageId}'.",
            ReadbackAfter = state
        };
    }

    // The flow reader needs both inbox counts and conversation state from the same
    // binding tree. Keep only relevant paths for this read; values stay live.
    internal static (List<string> News, List<string> Conversation) ReadFlowPathsOnMainThread()
    {
        var news = new List<string>();
        var conversation = new List<string>();
        try
        {
            foreach (var path in BindingAccess.EnumeratePaths())
            {
                if (path.EndsWith(".NewsTitleString", StringComparison.Ordinal)) news.Add(path);
                else if (IsConversationBinding(path)) conversation.Add(path);
            }
        }
        catch { }
        return (news, conversation);
    }

    private static bool IsConversationBinding(string path) =>
        path.EndsWith(".InteractionBodyLanguageString", StringComparison.Ordinal) ||
        (path.Contains(".bubble", StringComparison.OrdinalIgnoreCase) &&
         (path.EndsWith(".Text", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".Speech", StringComparison.OrdinalIgnoreCase)));

    private const string ContractPanelNote = "Contract negotiation is open. Review get_transfers_and_contracts(section=contract_negotiation) without navigation.";

    public static ConversationSnapshot ReadActiveConversationOnMainThread() => ReadActiveConversationOnMainThread(null);

    internal static ConversationSnapshot ReadActiveConversationOnMainThread(IEnumerable<string>? paths)
    {
        var continueState = BindingAccess.TryReadString("continue.State") ?? string.Empty;
        // Pre-match lineup/tactics and squad-number/registration screens never host a PlayerChat conversation;
        // suppress Quick Pick dropdowns, "清除" utility buttons, and ClosePanel/bubble artifacts.
        if (MatchKickoffRules.IsNonConversationContinueState(continueState))
        {
            return new ConversationSnapshot { IsActive = false, ConversationType = "None", Title = "None" };
        }

        var transcript = new List<string>();
        var options = new List<ConversationOption>();
        var gestures = new List<string>();
        CashPanel? cash = null;
        string? mood = null;
        string? title = null;
        var canEnd = false;
        var canDelegate = false;
        var checkPressQuestion = false;

        try
        {
            // Read spoken bubbles and mood from binding tree
            foreach (var path in paths ?? BindingAccess.EnumeratePaths().Where(IsConversationBinding))
            {
                if (path.EndsWith(".InteractionBodyLanguageString", StringComparison.Ordinal))
                {
                    var m = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(m)) mood = m;
                }
                else
                {
                    var line = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(line) && !transcript.Contains(line))
                        transcript.Add(line);
                }
            }

            var elements = NativeUiTableHelper.AllElements();
            // The negotiation owns the chat bubbles, gestures and SpeakToAction controls together.
            // Unknown translations and cash steppers must never escape as generic conversation actions.
            if (elements.Any(el => el.name == "ContractNegotiationTool" && NativeUiTableHelper.IsShown(el)))
                return new ConversationSnapshot
                {
                    IsActive = true, ConversationType = "ContractNegotiation", Title = "ContractNegotiation",
                    Note = ContractPanelNote
                };

            // Offer controls share both SpeakToAction and cash increment/decrement events
            // with player promises. Only the bid path may press these buttons.
            if (NativeClubAndTransfers.IsOfferScreenOpenOnMainThread(elements))
                return new ConversationSnapshot
                {
                    IsActive = true, ConversationType = "TransferOffer", Title = "TransferOffer",
                    Note = TransferBidRules.EditorNote
                };

            // Read StandardButton and SpeakToAction dropdown options in a single deterministic order.
            foreach (var el in elements)
            {
                if (el.TryCast<SIButton>() is { } btn)
                {
                    if (el.name == "continue-button" && btn.enabledInHierarchy &&
                        NativeGameFlow.DescribeButtonEvents(btn).Contains("ClosePanel", StringComparison.OrdinalIgnoreCase) &&
                        NativeUiTableHelper.IsShown(btn))
                        canEnd = true;
                }
                else if (el.TryCast<SIDropdown>() is { } dd &&
                         !ConversationOptionRules.IsSpeakToActionDropdownName(el.name) &&
                         dd.enabledInHierarchy && NativeUiTableHelper.IsShown(dd))
                {
                    try
                    {
                        var count = dd.m_choices?.Count ?? 0;
                        for (var i = 0; i < count; i++)
                        {
                            var choice = BindingAccess.CleanRichText(dd.m_choices![i]?.ToString() ?? string.Empty);
                            if (!string.IsNullOrWhiteSpace(choice)) gestures.Add(choice);
                        }
                    }
                    catch { }
                }
            }

            foreach (var item in CollectConversationOptionsOnMainThread(elements))
            {
                if (item.Button is not null &&
                    (item.Text.Contains("助教", StringComparison.OrdinalIgnoreCase) ||
                     item.Text.Contains("Assistant", StringComparison.OrdinalIgnoreCase)))
                    canDelegate = true;
                options.Add(new ConversationOption
                {
                    Index = item.Index,
                    Text = item.Text,
                    IsEnabled = item.IsEnabled
                });
            }
            if (options.Count > 0 && continueState is not ("PressConference" or "TeamTalk" or "TunnelInterview"))
                cash = ReadCashPanel(elements);
            if (transcript.Count == 0 && cash is null && options.Count >= 2)
            {
                checkPressQuestion = canEnd && continueState is "PressConference" or "Messages" &&
                    elements.Any(e => e.name == "FinishedText" && NativeUiTableHelper.IsShown(e));
                if (!checkPressQuestion && PressConferenceQuestion.InterviewPanelTitle(continueState, canEnd) is { } expectedTitle)
                    checkPressQuestion = elements.Any(e => e.name == "PanelTitleText" && e.TryCast<TextElement>() is { } panelTitle &&
                        NativeUiTableHelper.IsShown(panelTitle) &&
                        NativeUiTableHelper.ReadPlainText(panelTitle) == expectedTitle);
            }
        }
        catch { }

        var isPrepNonConversation = MatchKickoffRules.IsMatchPrepNonConversationState(continueState);
        // On transition screens (MatchLoading / PreparingMatch), a ClosePanel continue-button or stale cached
        // speech bubble must not synthesize a ghost PlayerChat when no reply options are visible.
        var isActive = isPrepNonConversation
            ? options.Count > 0
            : GameFlowRules.IsConversationUiActive(options.Count, canEnd, transcript.Count);

        var convType = !isActive ? "None"
            : continueState == "PressConference" || continueState == "TunnelInterview" ? "PressConference"
            : continueState == "TeamTalk" ? "TeamTalk"
            : "PlayerChat";

        // A promise opens a nested amount editor. Its old SpeakToAction buttons are still
        // mounted behind it. Bind a new conversation key to the actual amount and prompt.
        if (cash is not null && convType == "PlayerChat")
        {
            var prompt = options.FirstOrDefault()?.Text ?? transcript.LastOrDefault() ?? string.Empty;
            options = new() { ConversationOptionRules.CashConfirmation(cash.Amount, prompt, cash.Button is not null) };
            canEnd = canDelegate = false;
            gestures.Clear();
        }
        var conversation = new ConversationSnapshot
        {
            Note = cash is not null && convType == "PlayerChat" ? ConversationOptionRules.CashPanelNote : null,
            IsActive = isActive,
            ConversationType = convType,
            Title = title ?? convType,
            Speaker = mood ?? string.Empty,
            PromptText = transcript.LastOrDefault() ?? string.Empty,
            TranscriptTail = transcript.TakeLast(6).ToList(),
            AvailableGestures = gestures,
            Options = options,
            CanDelegateToAssistant = canDelegate,
            CanEndTalk = canEnd
        };
        return checkPressQuestion ? ReadVisiblePressQuestionOnMainThread(conversation) : conversation;
    }

    private static ConversationSnapshot ReadVisiblePressQuestionOnMainThread(ConversationSnapshot conversation)
    {
        try
        {
            // Read only foreground UI text, in the same table order as get_screen_snapshot.
            var screen = NativeScreenSnapshot.Read(new ScreenSnapshotRequest(Section: "text", Limit: 512));
            if (screen.NextOffset is null)
                return PressConferenceQuestion.WithVisiblePrompt(conversation, screen);
        }
        catch
        {
            // Unmounting rows cannot prove that a question changed.
        }
        return conversation;
    }

    private sealed record CashPanel(string? Amount, SIButton? Button);

    private static CashPanel? ReadCashPanel(List<VisualElement> elements)
    {
        SIButton? confirm = null;
        string? amount = null;
        var up = false;
        var down = false;
        var amounts = 0;
        var confirmations = 0;
        foreach (var el in elements)
        {
            if (el.TryCast<SIButton>() is not { } button || !NativeUiTableHelper.IsShown(el)) continue;
            var events = NativeGameFlow.DescribeButtonEvents(button);
            if (events.Contains("EventFmxIncrementCashValue", StringComparison.Ordinal)) up = true;
            if (events.Contains("EventFmxDecrementCashValue", StringComparison.Ordinal)) down = true;
            if (events.Contains("EventFmxConfirmChanges", StringComparison.Ordinal) &&
                events.Contains("ClosePanel", StringComparison.Ordinal) && el.name == "button-primary-label")
            {
                confirmations++;
                if (el.enabledInHierarchy) confirm = button;
            }
            // The native value control is unnamed. "SIButton" is the UI probe's display fallback.
            if (!string.IsNullOrWhiteSpace(el.name) && el.name != "SIButton" || !string.IsNullOrEmpty(events)) continue;
            var text = NativeGameFlow.ReadButtonText(el).Trim();
            if (!ConversationOptionRules.IsCashAmount(text)) continue;
            amount = text;
            amounts++;
        }
        return up && down ? new CashPanel(amounts == 1 ? amount : null, confirmations == 1 ? confirm : null) : null;
    }

    private const int ConversationResponsePolls = 8;
    private const int ConversationResponsePollMs = 250;

    private static readonly ConversationReplyGuard ReplyGuard = new();

    public static async Task<GameActionApplyResult> ExecuteRespondConversationAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct)
    {
        var action = step.Parameters.GetValueOrDefault("action", "reply").Trim().ToLowerInvariant();
        var optionIndex = int.TryParse(step.Parameters.GetValueOrDefault("optionIndex"), out var idx) ? idx : -1;
        if (action == "reply" && optionIndex < 0 || step.Parameters.ContainsKey("targetGroup"))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "reply requires option_index. target_group is unsupported." };
        var gesture = step.Parameters.GetValueOrDefault("gesture");

        var before = await MainThreadDispatcher.RunAsync(ReadActiveConversationOnMainThread, ct);
        if (before.ConversationType == "ContractNegotiation")
            return new GameActionApplyResult { Submitted = false, ObservedStatus = VerificationStatus.Rejected, Message = ContractPanelNote };
        if (!before.IsActive)
            return new GameActionApplyResult { Submitted = false, ObservedStatus = VerificationStatus.Failed, Message = "No active conversation in FM27." };

        if (step.Parameters.TryGetValue("expectedConversationKey", out var key) && key != before.ConversationKey ||
            !string.IsNullOrWhiteSpace(gesture) && before.AvailableGestures.Count(g => string.Equals(g, gesture, StringComparison.OrdinalIgnoreCase)) != 1)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Stale, Message = "Question, choices or gesture changed. Read the returned conversation." };

        if (before.Note == TransferBidRules.EditorNote)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = TransferBidRules.EditorNote };

        if (before.Note == ConversationOptionRules.CashPanelNote &&
            (action != "reply" || optionIndex != 0 || key != before.ConversationKey || gesture is not null))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected,
                Message = "A cash editor is open. Review the current amount and its conversation key. Do not repeat the original reply." };

        if (action == "reply")
        {
            if (optionIndex < 0 || optionIndex >= before.Options.Count)
            {
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Failed,
                    Message = $"Conversation option_index {optionIndex} is out of range ({before.Options.Count} options available)."
                };
            }
            if (!before.Options[optionIndex].IsEnabled)
            {
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Rejected,
                    Message = $"Conversation option {optionIndex} ('{before.Options[optionIndex].Text}') is currently disabled in FM27."
                };
            }
        }

        ConversationReplyGuard.Attempt? attempt = null;
        var ok = await MainThreadDispatcher.RunAsync(() =>
        {
            var header = GameStateReader.CaptureLightHeaderOnMainThread();
            if (header.Save.SaveBranchKey != snapshot.Save.SaveBranchKey || header.CurrentDate != snapshot.CurrentDate ||
                ReadActiveConversationOnMainThread().ConversationKey != before.ConversationKey) return false;
            return ReplyGuard.TrySubmit(header.Save.SaveBranchKey, header.CurrentDate, before, optionIndex, () =>
                before.Note == ConversationOptionRules.CashPanelNote
                    ? ReadCashPanel(NativeUiTableHelper.AllElements()) is { Amount: not null, Button: { } button } &&
                      NativeUiTableHelper.ClickButton(button)
                    : TryRespondConversationOnMainThread(action, optionIndex, gesture,
                        action == "reply" ? before.Options[optionIndex].Text : null), out attempt);
        }, ct);
        if (!ok && attempt is null)
            return new GameActionApplyResult
            {
                Submitted = false, ObservedStatus = VerificationStatus.Rejected, NextAction = "get_active_conversation",
                Message = "Question changed or a previous answer remains unverified. Nothing submitted. Read the current conversation and screen text. Do not resend."
            };
        if (!ok)
            return new GameActionApplyResult { Submitted = false, ObservedStatus = VerificationStatus.Failed, Message = $"Could not execute conversation action '{action}'." };

        await Task.Delay(300, ct);
        ConversationSnapshot after = before;
        ActiveDialogSnapshot? afterDialog = null;
        var (status, message) = (VerificationStatus.Unverified, string.Empty);
        for (var poll = 0; poll < ConversationResponsePolls; poll++)
        {
            if (poll > 0)
                await Task.Delay(ConversationResponsePollMs, ct);
            (after, afterDialog) = await MainThreadDispatcher.RunAsync(() =>
                (ReadActiveConversationOnMainThread(), NativeGameFlow.ReadActiveDialogOnMainThread()), ct);
            (status, message) = ConversationOptionRules.EvaluateResponse(action, before, after, afterDialog);
            if (status == VerificationStatus.Applied ||
                status == VerificationStatus.PendingInGame && before.Note != ConversationOptionRules.CashPanelNote &&
                after.Options.Any(o => o.IsEnabled))
                break;
        }

        if (status is VerificationStatus.Applied or VerificationStatus.PendingInGame)
            ReplyGuard.Confirm(attempt!);

        var flow = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadGameFlowStateOnMainThread, ct);
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = status,
            Message = message,
            ReadbackBefore = before.PromptText,
            ReadbackAfter = afterDialog is { IsOpen: true } dialog
                ? $"Dialog:{dialog.Title}"
                : after.IsActive ? after.PromptText : "ConversationEnded",
            FlowState = flow
        };
    }

    internal static GameStateReader.PortalUnread ReadPortalOnMainThread()
    {
        var newlyBound = false;
        return GameStateReader.ReadPortalUnreadOnMainThread(ref newlyBound);
    }

    internal static bool TryMarkAllMessagesReadOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                // Some FM27 layouts bind the click through the named portal control and
                // expose no event name. Never fall back to a dropdown index or a text match.
                var portalButton = el.name == "MarkAllReadButton" && el.parent?.name == "MarkAllReadEnabled" &&
                    (NativeUiTableHelper.HasAncestorNamed(el, "PortalScreen") ||
                     NativeUiTableHelper.HasAncestorNamed(el, "PortalMessagesTool"));
                if (portalButton || ev.Contains("MarkAllHumanMessagesAsRead", StringComparison.OrdinalIgnoreCase))
                    return NativeUiTableHelper.ClickButton(btn);
            }
        }
        catch { }
        return false;
    }

    internal static InboxMessageDetailSnapshot ReadSelectedInboxMessageOnMainThread(string messageId) =>
        TrySelectAndReadInboxMessageOnMainThread(messageId, clickRow: false);

    private static InboxMessageDetailSnapshot TrySelectAndReadInboxMessageOnMainThread(string messageId, bool clickRow) =>
        TrySelectAndReadInboxMessageOnMainThread(messageId, clickRow, out _);

    private static InboxMessageDetailSnapshot TrySelectAndReadInboxMessageOnMainThread(string messageId, bool clickRow, out bool clickedRow)
    {
        clickedRow = false;
        string? matchedPrefix = null;
        string subject = string.Empty;
        string sender = string.Empty;
        string date = string.Empty;
        bool isUnread = false;
        bool responded = false;
        bool mustRespond = false;

        try
        {
            matchedPrefix = TryFindInboxBindingPrefixOnMainThread(messageId);
            if (matchedPrefix is not null)
            {
                subject = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{matchedPrefix}.NewsTitleString") ?? string.Empty);
                sender = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{matchedPrefix}.NewsPersonSender.Name") ?? string.Empty);
                date = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{matchedPrefix}.Date") ?? string.Empty);
                responded = ReadFlag(matchedPrefix, "NewsHasResponded", subject) == true;
                isUnread = InboxMessageReadRules.IsUnread(subject, ReadFlag(matchedPrefix, "NewsItemHasBeenRead", subject),
                    IsTrue($"{matchedPrefix}.CanRespond"), responded);
                mustRespond = IsPrefixAwaitingResponse(matchedPrefix);
            }

            if (clickRow && !string.IsNullOrWhiteSpace(subject))
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (el.name != "NewsItemButton" || !NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                    if (NativeGameFlow.ReadButtonText(el).Contains(subject, StringComparison.OrdinalIgnoreCase))
                    {
                        if (el.TryCast<SIButton>() is { } btn && NativeUiTableHelper.ClickButton(btn))
                            clickedRow = true;
                        break;
                    }
                }
            }

            var body = string.Empty;
            var attachments = new List<string>();
            var actions = new List<InboxActionOption>();
            var seenActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.name == "MessagesToolBlockMessageContent")
                    body = NativeGameFlow.ReadButtonText(el);
                else if (el.name == "MessageAttachments")
                {
                    var att = NativeGameFlow.ReadButtonText(el);
                    if (!string.IsNullOrWhiteSpace(att)) attachments.Add(att);
                }
                if (el.enabledInHierarchy && el.TryCast<SIButton>() is { } btn && el.name != "StandardButton" && el.name != "NewsItemButton")
                {
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if (IsInboxActionEvent(el, ev))
                    {
                        var label = NativeGameFlow.ReadButtonText(btn);
                        if (!string.IsNullOrWhiteSpace(label) && seenActions.Add(label))
                        {
                            actions.Add(new InboxActionOption
                            {
                                ActionId = label,
                                Label = label,
                                IsPrimary = btn.name?.Contains("primary", StringComparison.OrdinalIgnoreCase) ?? false,
                                IsEnabled = !InboxMessageReadRules.IsImmediateSale(label) || ev == "SpeakToActionEventContext"
                            });
                        }
                    }
                }
                if (IsInboxResponseDropdown(el, out var dd))
                {
                    var dropdownLabel = NativeGameFlow.ReadButtonText(el);
                    var choices = dd!.m_choices!;
                    for (var i = 0; i < choices.Count; i++)
                    {
                        var choice = choices[i];
                        var choiceText = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(choice)).Trim();
                        if (string.IsNullOrWhiteSpace(choiceText)) continue;
                        var optionLabel = FormatDropdownActionLabel(dropdownLabel, choiceText);
                        if (!seenActions.Add(optionLabel)) continue;
                        actions.Add(new InboxActionOption
                        {
                            ActionId = optionLabel,
                            Label = optionLabel,
                            IsPrimary = false,
                            // Only a dedicated SpeakToAction button can open verified sale terms.
                            IsEnabled = !InboxMessageReadRules.IsImmediateSale(optionLabel) &&
                                        !GameActionExecutor.IsDropdownChoiceDisabled(choice)
                        });
                    }
                }
            }

            var contentMatches = !string.IsNullOrWhiteSpace(body) &&
                                 (body.Contains(subject, StringComparison.OrdinalIgnoreCase) ||
                                  IsNewsItemSelectedInHandlerOnMainThread(messageId));
            if (matchedPrefix is null || string.IsNullOrWhiteSpace(subject) || !contentMatches)
                return new InboxMessageDetailSnapshot { Found = false, MessageId = messageId, Note = "Message not found in active inbox." };

            // The mounted pane may still contain the delegation button after attendance.
            if (InboxMessageReadRules.CompletedPress(subject, responded, body))
            {
                mustRespond = isUnread = false;
                actions.Clear();
            }
            return new InboxMessageDetailSnapshot
            {
                Found = true, Selected = IsNewsItemSelectedInHandlerOnMainThread(messageId),
                MessageId = messageId,
                Date = date,
                Subject = subject,
                Sender = sender,
                Body = body,
                IsUnread = isUnread,
                MustRespond = mustRespond,
                Attachments = attachments,
                Actions = actions,
                Note = actions.Any(a => a.IsEnabled && InboxMessageReadRules.IsImmediateSale(a.ActionId))
                    ? "Sell Now opens terms only. Use the exact expected_subject, then review the immediate transfer dialog." : null
            };
        }
        catch (Exception ex)
        {
            return new InboxMessageDetailSnapshot { Found = false, MessageId = messageId, Note = ex.Message };
        }
    }

    private static bool TryOpenSaleOnMainThread(string actionId)
    {
        SIButton? target = null;
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (el.TryCast<SIButton>() is not { } button || !button.enabledInHierarchy ||
                !NativeUiTableHelper.IsShown(button) || !IsInsideInboxMessagePanel(button) ||
                NativeGameFlow.DescribeButtonEvents(button) != "SpeakToActionEventContext" ||
                !NativeGameFlow.ReadButtonText(button).Trim().Equals(actionId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (target != null && target.Pointer != button.Pointer) return false;
            target = button;
        }
        if (target == null) return false;
        target.SimulateButtonClick(true);
        return true;
    }

    private static bool TryInvokeInboxActionOnMainThread(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return false;
        var wanted = actionId.Trim();

        try
        {
            var elements = NativeUiTableHelper.AllElements();

            foreach (var el in elements)
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;

                if (el.TryCast<SIButton>() is { } btn && el.name != "StandardButton" && el.name != "NewsItemButton")
                {
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if (IsInboxActionEvent(el, ev))
                    {
                        var label = NativeGameFlow.ReadButtonText(btn);
                        if (label.Trim().Equals(wanted, StringComparison.OrdinalIgnoreCase))
                            return NativeUiTableHelper.ClickButton(btn);
                    }
                }
                if (IsInboxResponseDropdown(el, out var dd))
                {
                    var dropdownLabel = NativeGameFlow.ReadButtonText(el);
                    var choices = dd!.m_choices!;
                    for (var i = 0; i < choices.Count; i++)
                    {
                        var choice = choices[i];
                        if (GameActionExecutor.IsDropdownChoiceDisabled(choice)) continue;
                        var choiceText = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(choice)).Trim();
                        if (string.IsNullOrWhiteSpace(choiceText)) continue;
                        var fullLabel = FormatDropdownActionLabel(dropdownLabel, choiceText);
                        if (fullLabel.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                        {
                            SelectInboxDropdownChoice(dd, i);
                            return true;
                        }
                    }
                }
            }
        }
        catch { }
        return false;
    }

    private static bool IsNewsItemSelectedInHandlerOnMainThread(string messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId)) return false;
        try
        {
            foreach (var mod in UnityEngine.Resources.FindObjectsOfTypeAll<NewsActionHandlerModule>())
            {
                if (mod is null || !mod.m_messagesToolOpenAndReady) continue;
                var uid = mod.m_newsItemReference?.m_uniqueID.ToString();
                if (string.Equals(uid, messageId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static bool IsInsideInboxMessagePanel(VisualElement element) =>
        NativeUiTableHelper.HasAncestorNamed(element, "MessagesToolBlockMessageContent", 30) ||
        NativeUiTableHelper.HasAncestorNamed(element, "MessagesTool", 30);

    private static bool IsInboxActionEvent(VisualElement element, string eventsText) =>
        eventsText.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase) ||
        ((eventsText.Contains("NewsResponseAction", StringComparison.OrdinalIgnoreCase) ||
          eventsText.Contains("RunNewsAction", StringComparison.OrdinalIgnoreCase)) &&
         IsInsideInboxMessagePanel(element));

    private static bool IsInboxResponseDropdown(VisualElement el, out SIDropdown? dropdown)
    {
        dropdown = null;
        if (!ConversationOptionRules.IsSpeakToActionDropdownName(el.name) || !el.enabledInHierarchy)
            return false;
        var dd = el.TryCast<SIDropdown>();
        if (dd?.m_choices is not { Count: > 0 }) return false;
        var ddEvents = NativeGameFlow.DescribeDropdownEvents(dd);
        if (!ddEvents.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase))
            return false;
        if (ddEvents.Contains("QuickPick", StringComparison.OrdinalIgnoreCase))
            return false;
        dropdown = dd;
        return true;
    }

    private sealed record ConversationOptionBinding(
        int Index,
        string Text,
        bool IsEnabled,
        SIButton? Button,
        SIDropdown? Dropdown,
        int DropdownChoiceIndex);

    private static List<ConversationOptionBinding> CollectConversationOptionsOnMainThread(List<VisualElement>? elements = null)
    {
        var result = new List<ConversationOptionBinding>();
        var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        elements ??= NativeUiTableHelper.AllElements();

        // Pass 1: standard SpeakToAction reply buttons
        foreach (var el in elements)
        {
            if (el.name != "StandardButton" || el.TryCast<SIButton>() is not { } btn || !btn.enabledInHierarchy) continue;
            var ev = NativeGameFlow.DescribeButtonEvents(btn);
            if (!ev.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase) || !NativeUiTableHelper.IsShown(btn)) continue;
            var text = NativeGameFlow.ReadButtonText(btn);
            if (string.IsNullOrWhiteSpace(text) ||
                ContractNegotiationRules.IsContractActionLabel(text) ||
                MatchKickoffRules.IsNonConversationActionLabel(text) ||
                !seenLabels.Add(text))
                continue;
            result.Add(new ConversationOptionBinding(result.Count, text, true, btn, null, -1));
        }

        // Pass 2: SpeakToAction dropdown choices (e.g. press-conference "选择一支球队 >" questions).
        // Never collect dropdowns living inside the Inbox message viewer (e.g. post-match "观看精彩片段" dropdowns)
        // or Quick Pick / Watch Highlights dropdowns as an active PlayerChat conversation.
        foreach (var el in elements)
        {
            if (!IsInboxResponseDropdown(el, out var dd) ||
                !NativeUiTableHelper.IsShown(el) || IsInsideInboxMessagePanel(el))
                continue;
            var dropdownLabel = NativeGameFlow.ReadButtonText(el);
            if (MatchKickoffRules.IsNonConversationDropdownOption(dropdownLabel)) continue;
            var choices = dd!.m_choices!;
            for (var i = 0; i < choices.Count; i++)
            {
                var choice = choices[i];
                var choiceText = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(choice)).Trim();
                if (MatchKickoffRules.IsNonConversationDropdownOption(choiceText)) continue;
                var optionLabel = ConversationOptionRules.FormatDropdownOptionLabel(dropdownLabel, choiceText);
                if (string.IsNullOrWhiteSpace(optionLabel) ||
                    MatchKickoffRules.IsNonConversationDropdownOption(optionLabel) ||
                    !seenLabels.Add(optionLabel))
                    continue;
                var isEnabled = !GameActionExecutor.IsDropdownChoiceDisabled(choice);
                result.Add(new ConversationOptionBinding(result.Count, optionLabel, isEnabled, null, dd, i));
            }
        }

        return result;
    }

    private static string FormatDropdownActionLabel(string dropdownLabel, string choiceText) =>
        ConversationOptionRules.FormatDropdownOptionLabel(dropdownLabel, choiceText);

    private static void SelectInboxDropdownChoice(SIDropdown dd, int index)
    {
        dd.OnSelectionChangedInternal(index);
        if (dd.SelectionEvents is { Count: > 0 } evs)
            BindingAccess.UiEvents?.QueueEvents(evs);
    }

    private static string? TryFindInboxBindingPrefixOnMainThread(string messageId)
    {
        foreach (var path in BindingAccess.EnumeratePaths())
        {
            if (!path.EndsWith(".NewsTitleString", StringComparison.Ordinal)) continue;
            var prefix = path[..^".NewsTitleString".Length];
            var uid = BindingAccess.TryReadString($"{prefix}.UniqueId");
            if (InboxMessageReadRules.IsMessageId(uid) && uid == messageId)
                return prefix;
        }
        return null;
    }

    private static bool IsPrefixAwaitingResponse(string prefix) =>
        IsTrue($"{prefix}.NewsItemIsPriority") && IsTrue($"{prefix}.CanRespond") && !IsTrue($"{prefix}.NewsHasResponded");

    private static bool IsMessageAwaitingResponseOnMainThread(string messageId)
    {
        var prefix = TryFindInboxBindingPrefixOnMainThread(messageId);
        return prefix is not null && IsPrefixAwaitingResponse(prefix);
    }

    internal static bool TryRespondConversationOnMainThread(string action, int optionIndex, string? gesture, string? expectedText = null)
    {
        try
        {
            if (action == "end_talk")
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                    if (el.TryCast<SIButton>() is not { } btn) continue;
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if (el.name == "continue-button" && ev.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase))
                        return NativeUiTableHelper.ClickButton(btn);
                }
            }

            if (!string.IsNullOrWhiteSpace(gesture))
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                    if (el.TryCast<SIDropdown>() is not { } dd) continue;
                    if (!(el.name?.Contains("Gesture", StringComparison.OrdinalIgnoreCase) ?? false)) continue;
                    var count = dd.m_choices?.Count ?? 0;
                    for (var i = 0; i < count; i++)
                    {
                        var choice = BindingAccess.CleanRichText(dd.m_choices![i]?.ToString() ?? string.Empty);
                        if (choice.Equals(gesture, StringComparison.OrdinalIgnoreCase))
                        {
                            dd.OnSelectionChangedInternal(i);
                            if (dd.SelectionEvents is not null) BindingAccess.UiEvents?.QueueEvents(dd.SelectionEvents);
                            break;
                        }
                    }
                }
            }

            var options = CollectConversationOptionsOnMainThread();
            if (action == "delegate_assistant")
            {
                var delegateBtn = options.FirstOrDefault(o =>
                    o.Button is not null && o.IsEnabled &&
                    (o.Text.Contains("助教", StringComparison.OrdinalIgnoreCase) ||
                     o.Text.Contains("Assistant", StringComparison.OrdinalIgnoreCase)));
                if (delegateBtn?.Button is not null)
                    return NativeUiTableHelper.ClickButton(delegateBtn.Button);
                return false;
            }

            if (action == "reply" && optionIndex >= 0 && optionIndex < options.Count)
            {
                var target = options[optionIndex];
                if (!target.IsEnabled || expectedText != null && target.Text != expectedText)
                    return false;
                if (target.Button is not null)
                    return NativeUiTableHelper.ClickButton(target.Button);
                if (target.Dropdown is not null && target.DropdownChoiceIndex >= 0)
                {
                    SelectInboxDropdownChoice(target.Dropdown, target.DropdownChoiceIndex);
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static bool? ReadFlag(string prefix, string field, string subject)
    {
        var key = $"{prefix}.{field}";
        var warm = false;
        var value = InboxMessageReadRules.IsPressInvitation(subject)
            ? BindingAccess.TryReadOrBindString(key, ref warm)
            : BindingAccess.TryReadString(key);
        return bool.TryParse(value, out var flag) ? flag : null;
    }

    private static bool IsTrue(string path) =>
        string.Equals(BindingAccess.TryReadString(path), "True", StringComparison.OrdinalIgnoreCase);
}
