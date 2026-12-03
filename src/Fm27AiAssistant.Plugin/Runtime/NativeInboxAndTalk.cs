using FM.UI;
using Fm27AiAssistant.Core.Actions;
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
    public static InboxListSnapshot ReadInboxListOnMainThread(string? filter, int limit)
    {
        var normalizedFilter = (filter ?? "all").Trim().ToLowerInvariant();
        var items = new List<InboxMessageListItem>();
        var totalUnread = 0;
        var mustRespondCount = 0;

        try
        {
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in BindingAccess.EnumeratePaths())
            {
                if (!path.EndsWith(".NewsTitleString", StringComparison.Ordinal)) continue;
                var prefix = path[..^".NewsTitleString".Length];
                var subject = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                if (string.IsNullOrWhiteSpace(subject)) continue;

                var id = BindingAccess.TryReadString($"{prefix}.UniqueId")
                         ?? BindingAccess.TryReadString($"{prefix}.NewsItemId")
                         ?? prefix;
                if (!seenIds.Add(id)) continue;

                var hasBeenRead = IsTrue($"{prefix}.NewsItemHasBeenRead");
                var canRespond = IsTrue($"{prefix}.CanRespond");
                var hasResponded = IsTrue($"{prefix}.NewsHasResponded");
                var isPriority = IsTrue($"{prefix}.NewsItemIsPriority");
                var mustRespond = isPriority && canRespond && !hasResponded;
                var isUnread = !hasBeenRead;

                if (isUnread) totalUnread++;
                if (mustRespond) mustRespondCount++;

                var include = normalizedFilter switch
                {
                    "unread" => isUnread,
                    "must_respond" => mustRespond,
                    "tasks" => mustRespond || canRespond,
                    _ => true
                };
                if (!include) continue;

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

                if (items.Count >= Math.Clamp(limit, 1, 100)) break;
            }
        }
        catch { }

        return new InboxListSnapshot
        {
            Filter = normalizedFilter,
            TotalUnread = totalUnread,
            MustRespondCount = mustRespondCount,
            Messages = items
        };
    }

    public static async Task<InboxMessageDetailSnapshot> ReadInboxMessageAsync(string messageId, CancellationToken ct)
    {
        InboxMessageDetailSnapshot? lastFound = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt == 1)
                await NativeScreenNavigation.NavigateAsync("inbox", null, ct);
            for (var poll = 0; poll < 8; poll++)
            {
                var detail = await MainThreadDispatcher.RunAsync(
                    () => TrySelectAndReadInboxMessageOnMainThread(messageId, clickRow: poll == 0), ct);
                if (detail.Found)
                {
                    lastFound = detail;
                    if (!detail.MustRespond || detail.Actions.Count > 0 || poll >= 4)
                        return detail;
                }
                await Task.Delay(150, ct);
            }
            if (lastFound is not null) return lastFound;
        }
        return new InboxMessageDetailSnapshot { MessageId = messageId, Note = "FM27 did not display the requested message." };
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
            var id = BindingAccess.TryReadString($"{prefix}.UniqueId") ?? BindingAccess.TryReadString($"{prefix}.NewsItemId");
            if (!string.IsNullOrWhiteSpace(id))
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
            var marked = await MainThreadDispatcher.RunAsync(TryMarkAllMessagesReadOnMainThread, ct);
            if (!marked)
            {
                await NativeScreenNavigation.NavigateAsync("portal", null, ct);
                await Task.Delay(400, ct);
                marked = await MainThreadDispatcher.RunAsync(TryMarkAllMessagesReadOnMainThread, ct);
            }
            await Task.Delay(350, ct);
            return new GameActionApplyResult
            {
                Submitted = marked,
                ObservedStatus = marked ? VerificationStatus.Applied : VerificationStatus.Failed,
                Message = marked ? "Marked all inbox messages as read." : "Mark-all-read button was not available on Inbox."
            };
        }

        var messageId = step.Parameters.GetValueOrDefault("messageId", string.Empty);
        var actionId = step.Parameters.GetValueOrDefault("actionId", string.Empty);
        var expectedSubject = step.Parameters.GetValueOrDefault("expectedSubject");

        var detail = await ReadInboxMessageAsync(messageId, ct);
        if (!detail.Found)
            return new GameActionApplyResult { Submitted = false, ObservedStatus = VerificationStatus.Failed, Message = $"Inbox message '{messageId}' not found." };

        if (!string.IsNullOrWhiteSpace(expectedSubject) &&
            !detail.Subject.Contains(expectedSubject, StringComparison.OrdinalIgnoreCase))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Stale,
                Message = $"Message subject '{detail.Subject}' did not match expected '{expectedSubject}'.",
                ReadbackBefore = detail.Subject
            };
        }

        var triggered = await MainThreadDispatcher.RunAsync(() =>
            TrySelectAndReadInboxMessageOnMainThread(messageId, false).Found && TryInvokeInboxActionOnMainThread(actionId), ct);
        if (!triggered)
        {
            var available = detail.Actions.Count > 0
                ? $" Available actions: {string.Join(", ", detail.Actions.Select(a => a.ActionId))}."
                : string.Empty;
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = $"Could not invoke inbox action '{actionId}' on '{detail.Subject}'.{available}"
            };
        }

        for (var poll = 0; poll < 12; poll++)
        {
            await Task.Delay(250, ct);
            var observed = await MainThreadDispatcher.RunAsync(() =>
            {
                if (GameActionExecutor.IsSetPieceCreatorVisible()) return "Set-piece setup wizard";
                var flow = NativeGameFlow.ReadGameFlowStateOnMainThread();
                if (flow.ActiveDialog is { IsOpen: true } || flow.ActiveConversationType is not null)
                    return flow.ActiveConversationType ?? "Dialog";
                var current = TrySelectAndReadInboxMessageOnMainThread(messageId, false);
                if (current.Found)
                {
                    if ((detail.MustRespond && !current.MustRespond) ||
                        !current.Actions.Select(a => a.ActionId).SequenceEqual(detail.Actions.Select(a => a.ActionId)))
                        return "Inbox response changed";
                }
                else if (detail.MustRespond && !IsMessageAwaitingResponseOnMainThread(messageId))
                {
                    return "Inbox response completed";
                }
                return null;
            }, ct);
            if (observed is not null)
                return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied,
                    Message = $"Submitted '{actionId}' on '{detail.Subject}': {observed}.", ReadbackAfter = observed };
        }
        var hint = detail.Subject.Contains("定位球") || detail.Subject.Contains("set piece", StringComparison.OrdinalIgnoreCase)
            ? " Open the native setup with propose_setup_wizard (target=set_pieces)." : string.Empty;
        return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Unverified,
            Message = $"Submitted '{actionId}' but FM27 has not shown a change for '{detail.Subject}'.{hint}" };
    }

    public static ConversationSnapshot ReadActiveConversationOnMainThread()
    {
        var transcript = new List<string>();
        var options = new List<ConversationOption>();
        var gestures = new List<string>();
        string? mood = null;
        string? title = null;
        var canEnd = false;
        var canDelegate = false;

        try
        {
            // Read spoken bubbles and mood from binding tree
            foreach (var path in BindingAccess.EnumeratePaths())
            {
                if (path.EndsWith(".InteractionBodyLanguageString", StringComparison.Ordinal))
                {
                    var m = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(m)) mood = m;
                }
                else if (path.Contains(".bubble", StringComparison.OrdinalIgnoreCase) &&
                         (path.EndsWith(".Text", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".Speech", StringComparison.OrdinalIgnoreCase)))
                {
                    var line = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(line) && !transcript.Contains(line))
                        transcript.Add(line);
                }
            }

            // Read StandardButton SpeakToAction options
            var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is { } btn)
                {
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if (el.name == "continue-button" && ev.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase))
                    {
                        canEnd = true;
                        continue;
                    }
                    if (el.name == "StandardButton" && ev.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase))
                    {
                        var text = NativeGameFlow.ReadButtonText(btn);
                        if (string.IsNullOrWhiteSpace(text) || !seenLabels.Add(text)) continue;
                        if (text.Contains("助教", StringComparison.OrdinalIgnoreCase) || text.Contains("Assistant", StringComparison.OrdinalIgnoreCase))
                            canDelegate = true;
                        options.Add(new ConversationOption
                        {
                            Index = options.Count,
                            Text = text,
                            IsEnabled = true
                        });
                    }
                }
                else if (el.TryCast<SIDropdown>() is { } dd &&
                         (el.name?.Contains("Gesture", StringComparison.OrdinalIgnoreCase) ?? false))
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
        }
        catch { }

        var continueState = BindingAccess.TryReadString("continue.State") ?? string.Empty;
        var isActive = options.Count > 0 ||
                       continueState is "PressConference" or "TeamTalk" or "TunnelInterview";

        var convType = !isActive ? "None"
            : continueState == "PressConference" || continueState == "TunnelInterview" ? "PressConference"
            : continueState == "TeamTalk" ? "TeamTalk"
            : "PlayerChat";

        return new ConversationSnapshot
        {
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
    }

    public static async Task<GameActionApplyResult> ExecuteRespondConversationAsync(ActionStep step, CancellationToken ct)
    {
        var action = step.Parameters.GetValueOrDefault("action", "reply").Trim().ToLowerInvariant();
        var optionIndex = int.TryParse(step.Parameters.GetValueOrDefault("optionIndex"), out var idx) ? idx : 0;
        var gesture = step.Parameters.GetValueOrDefault("gesture");

        var before = await MainThreadDispatcher.RunAsync(ReadActiveConversationOnMainThread, ct);
        if (!before.IsActive)
            return new GameActionApplyResult { Submitted = false, ObservedStatus = VerificationStatus.Failed, Message = "No active conversation in FM27." };

        var ok = await MainThreadDispatcher.RunAsync(() => TryRespondConversationOnMainThread(action, optionIndex, gesture), ct);
        if (!ok)
            return new GameActionApplyResult { Submitted = false, ObservedStatus = VerificationStatus.Failed, Message = $"Could not execute conversation action '{action}'." };

        await Task.Delay(500, ct);
        var after = await MainThreadDispatcher.RunAsync(ReadActiveConversationOnMainThread, ct);
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Applied,
            Message = after.IsActive ? $"Submitted '{action}'; conversation continues ({after.Options.Count} options)." : $"Submitted '{action}'; conversation ended.",
            ReadbackBefore = before.PromptText,
            ReadbackAfter = after.IsActive ? after.PromptText : "ConversationEnded"
        };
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
                if (ev.Contains("MarkAllHumanMessagesAsRead", StringComparison.OrdinalIgnoreCase))
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static InboxMessageDetailSnapshot TrySelectAndReadInboxMessageOnMainThread(string messageId, bool clickRow)
    {
        string? matchedPrefix = null;
        string subject = string.Empty;
        string sender = string.Empty;
        string date = string.Empty;
        bool isUnread = false;
        bool mustRespond = false;

        try
        {
            matchedPrefix = TryFindInboxBindingPrefixOnMainThread(messageId);
            if (matchedPrefix is not null)
            {
                subject = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{matchedPrefix}.NewsTitleString") ?? string.Empty);
                sender = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{matchedPrefix}.NewsPersonSender.Name") ?? string.Empty);
                date = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{matchedPrefix}.Date") ?? string.Empty);
                isUnread = !IsTrue($"{matchedPrefix}.NewsItemHasBeenRead");
                mustRespond = IsPrefixAwaitingResponse(matchedPrefix);
            }

            if (clickRow && !string.IsNullOrWhiteSpace(subject))
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (el.name != "NewsItemButton" || !NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                    if (NativeGameFlow.ReadButtonText(el).Contains(subject, StringComparison.OrdinalIgnoreCase))
                    {
                        el.TryCast<SIButton>()?.SimulateButtonClick(false);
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
                if (el.enabledInHierarchy && el.TryCast<SIButton>() is { } btn && el.name != "StandardButton")
                {
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if (ev.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase))
                    {
                        var label = NativeGameFlow.ReadButtonText(btn);
                        if (!string.IsNullOrWhiteSpace(label) && seenActions.Add(label))
                        {
                            actions.Add(new InboxActionOption
                            {
                                ActionId = label,
                                Label = label,
                                IsPrimary = btn.name?.Contains("primary", StringComparison.OrdinalIgnoreCase) ?? false,
                                IsEnabled = true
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
                            IsEnabled = !GameActionExecutor.IsDropdownChoiceDisabled(choice)
                        });
                    }
                }
            }

            if (matchedPrefix is null || string.IsNullOrWhiteSpace(subject) || !body.Contains(subject, StringComparison.OrdinalIgnoreCase))
                return new InboxMessageDetailSnapshot { Found = false, MessageId = messageId, Note = "Message not found in active inbox." };

            return new InboxMessageDetailSnapshot
            {
                Found = true,
                MessageId = messageId,
                Date = date,
                Subject = subject,
                Sender = sender,
                Body = body,
                IsUnread = isUnread,
                MustRespond = mustRespond,
                Attachments = attachments,
                Actions = actions
            };
        }
        catch (Exception ex)
        {
            return new InboxMessageDetailSnapshot { Found = false, MessageId = messageId, Note = ex.Message };
        }
    }

    private static bool TryInvokeInboxActionOnMainThread(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return false;
        var wanted = actionId.Trim();

        try
        {
            var elements = NativeUiTableHelper.AllElements();
            SIButton? partialBtn = null;
            (SIDropdown Dropdown, int Index)? partialDropdown = null;

            foreach (var el in elements)
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;

                if (el.TryCast<SIButton>() is { } btn && el.name != "StandardButton")
                {
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if (ev.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase))
                    {
                        var label = NativeGameFlow.ReadButtonText(btn);
                        if (label.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                        {
                            btn.SimulateButtonClick(false);
                            return true;
                        }
                        if (partialBtn is null && label.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                            partialBtn = btn;
                    }
                }
                if (IsInboxResponseDropdown(el, out var dd))
                {
                    var dropdownLabel = NativeGameFlow.ReadButtonText(el);
                    var needle = StripDropdownPrefix(wanted, dropdownLabel);
                    var choices = dd!.m_choices!;
                    for (var i = 0; i < choices.Count; i++)
                    {
                        var choice = choices[i];
                        if (GameActionExecutor.IsDropdownChoiceDisabled(choice)) continue;
                        var choiceText = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(choice)).Trim();
                        if (string.IsNullOrWhiteSpace(choiceText)) continue;
                        var fullLabel = FormatDropdownActionLabel(dropdownLabel, choiceText);
                        if (fullLabel.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
                            choiceText.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                        {
                            SelectInboxDropdownChoice(dd, i);
                            return true;
                        }
                        if (partialDropdown is null && !string.IsNullOrEmpty(needle) &&
                            choiceText.Contains(needle, StringComparison.OrdinalIgnoreCase))
                        {
                            partialDropdown = (dd, i);
                        }
                    }
                }
            }

            if (partialBtn is not null)
            {
                partialBtn.SimulateButtonClick(false);
                return true;
            }
            if (partialDropdown is { } match)
            {
                SelectInboxDropdownChoice(match.Dropdown, match.Index);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool IsInboxResponseDropdown(VisualElement el, out SIDropdown? dropdown)
    {
        dropdown = null;
        if (!el.enabledInHierarchy ||
            (el.name?.Contains("Gesture", StringComparison.OrdinalIgnoreCase) ?? false))
            return false;
        var dd = el.TryCast<SIDropdown>();
        if (dd?.m_choices is not { Count: > 0 }) return false;
        if (!NativeGameFlow.DescribeDropdownEvents(dd).Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase))
            return false;
        dropdown = dd;
        return true;
    }

    private static string FormatDropdownActionLabel(string dropdownLabel, string choiceText) =>
        string.IsNullOrWhiteSpace(dropdownLabel) ? choiceText : $"{dropdownLabel}: {choiceText}";

    private static string StripDropdownPrefix(string actionId, string dropdownLabel)
    {
        if (string.IsNullOrWhiteSpace(dropdownLabel)) return actionId;
        if (actionId.Equals(dropdownLabel, StringComparison.OrdinalIgnoreCase)) return string.Empty;
        foreach (var sep in new[] { ':', '：' })
        {
            var prefix = dropdownLabel + sep;
            if (actionId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return actionId[prefix.Length..].Trim();
        }
        return actionId;
    }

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
            var uid = BindingAccess.TryReadString($"{prefix}.UniqueId")
                      ?? BindingAccess.TryReadString($"{prefix}.NewsItemId")
                      ?? prefix;
            if (string.Equals(uid, messageId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(prefix, messageId, StringComparison.OrdinalIgnoreCase))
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

    private static bool TryRespondConversationOnMainThread(string action, int optionIndex, string? gesture)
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
                    {
                        btn.SimulateButtonClick(false);
                        return true;
                    }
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
                        if (choice.Contains(gesture, StringComparison.OrdinalIgnoreCase))
                        {
                            dd.OnSelectionChangedInternal(i);
                            if (dd.SelectionEvents is not null) BindingAccess.UiEvents?.QueueEvents(dd.SelectionEvents);
                            break;
                        }
                    }
                }
            }

            var buttons = new List<SIButton>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.name != "StandardButton" || el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                if (!ev.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase)) continue;
                var text = NativeGameFlow.ReadButtonText(btn);
                if (string.IsNullOrWhiteSpace(text) || !seen.Add(text)) continue;

                if (action == "delegate_assistant" &&
                    (text.Contains("助教", StringComparison.OrdinalIgnoreCase) || text.Contains("Assistant", StringComparison.OrdinalIgnoreCase)))
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
                buttons.Add(btn);
            }

            if (action == "reply" && optionIndex >= 0 && optionIndex < buttons.Count)
            {
                buttons[optionIndex].SimulateButtonClick(false);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool IsTrue(string path) =>
        string.Equals(BindingAccess.TryReadString(path), "True", StringComparison.OrdinalIgnoreCase);
}
