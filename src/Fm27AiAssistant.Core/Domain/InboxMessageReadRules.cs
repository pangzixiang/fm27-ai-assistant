using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public enum InboxReadPollDecision
{
    ReturnNow,
    ContinuePolling,
    JumpToInboxNavigation
}

/// <summary>
/// Pure timing and selection rules for reading/responding to FM27 inbox messages without
/// re-clicking an already-selected row (which tears down mounted action buttons) or returning
/// prematurely before FM27 finishes mounting must-respond SpeakToAction buttons.
/// </summary>
public static class InboxMessageReadRules
{
    public const int MaxPollsPerAttempt = 20;
    public const int NonMustRespondMinPollsForBody = 4;

    // NewsItemId identifies a kind of news. Only UniqueId identifies one message.
    public static bool IsMessageId([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? id) =>
        !string.IsNullOrEmpty(id) && id[0] != '0' && id.All(c => c is >= '0' and <= '9') &&
        long.TryParse(id, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var value) && value > 0;

    // FM can retain already-read messages in the portal collection. Lower its count only
    // with a complete set of distinct, explicitly flagged rows and an independent count.
    public static int? UnreadCount(int? humanCount, int? portalCount, IReadOnlyList<(string? Id, bool? Read)> rows)
    {
        if (portalCount is null or < 0) return null;
        var conservative = Math.Max(portalCount.Value, humanCount ?? 0);
        if (portalCount == 0 || humanCount is null or < 0 || rows.Count != portalCount) return conservative;

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var unread = 0;
        foreach (var (id, read) in rows)
        {
            if (!IsMessageId(id) || !ids.Add(id) || read is null) return conservative;
            if (!read.Value) unread++;
        }
        return humanCount == unread ? unread : conservative;
    }

    public static bool IsMessagesTab(string? label)
    {
        var parts = label?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is not { Length: 1 or 2 } ||
            !(parts[0] == "消息" || parts[0].Equals("Messages", StringComparison.OrdinalIgnoreCase) ||
              parts[0].Equals("Inbox", StringComparison.OrdinalIgnoreCase)))
            return false;
        if (parts.Length == 1) return true;

        // Portal caps the badge at "9+". It identifies the subtab only, never the unread count.
        var capped = parts[1].EndsWith('+');
        var digits = capped ? parts[1].AsSpan()[..^1] : parts[1].AsSpan();
        return int.TryParse(digits, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var count) && (!capped || count > 0);
    }

    // A Portal tab is only a route. Its presence says nothing about the message pane.
    public static bool ShouldOpenMessages(bool contentReady, bool tabClicked, bool bookmarkOpened, int poll) =>
        !contentReady && !bookmarkOpened && (!tabClicked || poll >= 5);

    // Look through the virtualized rows only after a normal selection attempt failed.
    // Leave two polls for the last viewport to mount and never disturb a selected row.
    public static float? InboxScrollPosition(int attempt, int poll) =>
        attempt == 1 && poll >= 2 && poll <= MaxPollsPerAttempt - 4 && poll % 2 == 0
            ? (poll - 2f) / (MaxPollsPerAttempt - 6) : null;

    public static bool IsMissingFromLoadedList(string messageId, bool contentReady, bool bindingPresent,
        IEnumerable<string> visibleIds)
    {
        if (!contentReady || bindingPresent || !long.TryParse(messageId, out var id) || id <= 0) return false;
        var populated = false;
        foreach (var other in visibleIds)
        {
            // Portal tiles and the selected message header are also bound as NewsItem.
            // Their path fallback is neither a numeric inbox row nor evidence of a loaded list.
            if (other.EndsWith(".NewsItem", StringComparison.Ordinal)) continue;
            if (!long.TryParse(other, out var visible) || visible <= 0 || visible == id) return false;
            populated = true;
        }
        return populated;
    }

    public static bool IsTeamMeeting(string subject) =>
        subject.Trim() == "召开球队会议" || subject.Trim().Equals("Hold a Team Meeting", StringComparison.OrdinalIgnoreCase);

    public static string? MeetingAction(InboxMessageDetailSnapshot detail)
    {
        if (!detail.Found || !IsTeamMeeting(detail.Subject) || !long.TryParse(detail.MessageId, out var id) || id <= 0 ||
            !detail.Body.Contains("待回应信息", StringComparison.Ordinal) ||
            detail.Body.Contains("已回应", StringComparison.Ordinal)) return null;
        var enabled = detail.Actions.Where(a => a.IsEnabled).ToArray();
        return enabled is [{ IsDestructive: false, Label: "与球队探讨夺冠机会", ActionId: "与球队探讨夺冠机会" }]
            ? enabled[0].ActionId : null;
    }

    public static bool IsPressInvitation(string subject) =>
        subject.Contains("新闻发布会即将开始", StringComparison.Ordinal) ||
        subject.Contains("press conference", StringComparison.OrdinalIgnoreCase);

    public static bool CompletedPress(string subject, bool responded, string? body = null) =>
        IsPressInvitation(subject) && (responded ||
            body is not null && System.Text.RegularExpressions.Regex.IsMatch(body,
                @"已回应\s*你亲自出席了新闻发布会|You attended the press conference", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    public static bool IsUnread(string subject, bool? read, bool canRespond, bool responded) =>
        !CompletedPress(subject, responded) &&
        (read == false || read is null && (canRespond || !IsPressInvitation(subject)));

    // Sell Now concerns an already agreed future move. Its SpeakToAction exposes no
    // reliable evidence of the new terms or date through the ordinary news response.
    public static bool IsImmediateSale(string? actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return false;
        // Dropdowns expose "menu: choice" and accept either form.
        var separator = actionId.LastIndexOf(": ", StringComparison.Ordinal);
        var label = (separator < 0 ? actionId : actionId[(separator + 2)..]).Trim();
        return label == "立即出售" || label.Equals("Sell Now", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Sell Immediately", StringComparison.OrdinalIgnoreCase);
    }

    private const string SaleNote =
        "MCP cannot verify Sell Now through an inbox response. Check the agreed date and any early transfer terms in FM27. Do not retry automatically.";

    public static InboxMessageDetailSnapshot ForAutomation(InboxMessageDetailSnapshot detail)
    {
        if (!detail.Found || !detail.Actions.Any(a => IsImmediateSale(a.ActionId))) return detail;
        return detail with
        {
            Actions = detail.Actions.Select(a => IsImmediateSale(a.ActionId) ? a with { IsEnabled = false } : a).ToList(),
            Note = string.IsNullOrWhiteSpace(detail.Note) ? SaleNote : $"{detail.Note} {SaleNote}"
        };
    }

    public static GameActionApplyResult SaleUnavailable(bool readback = false) => new()
    {
        Submitted = false,
        ObservedStatus = readback ? VerificationStatus.Unverified : VerificationStatus.Rejected,
        ReadbackUnsupported = readback,
        Verification = readback ? null : "notApplied",
        Message = readback ? $"The original result is still unknown. {SaleNote}" : $"Nothing submitted. {SaleNote}"
    };

    public static string? ResolveEnabledAction(InboxMessageDetailSnapshot detail, string requested)
    {
        var wanted = requested.Trim();
        if (!detail.Found || wanted.Length == 0 || IsImmediateSale(wanted)) return null;
        var enabled = detail.Actions.Where(a => a.IsEnabled).Select(a => a.ActionId.Trim()).ToList();
        var exact = enabled.FirstOrDefault(id => id.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;
        // Support a complete unprefixed dropdown choice only if it identifies one control.
        var choices = enabled.Where(id => id.EndsWith(": " + wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return choices.Count == 1 ? choices[0] : null;
    }

    public static bool HasEnabledAction(InboxMessageDetailSnapshot detail) =>
        detail.Actions.Any(action => action.IsEnabled);

    public static bool ShouldClickInboxRow(
        bool alreadySelectedInHandler,
        bool currentlyFoundWithReadyContent,
        int poll,
        bool clickedOnAttempt)
    {
        if (alreadySelectedInHandler || currentlyFoundWithReadyContent)
            return false;
        // The portal can expose the tab before rows mount. Retry discovery, never a successful click.
        return !clickedOnAttempt && poll >= 0 && poll < MaxPollsPerAttempt && poll % 2 == 0;
    }

    public static bool IsReadyToReturn(InboxMessageDetailSnapshot detail, int poll, bool clickedThisPoll)
    {
        if (!detail.Found)
            return false;

        // Never accept a same-frame snapshot right after clicking NewsItemButton:
        // SetNewsActionDataOnPanelEventContext tears down and rebuilds the right pane on the following frame(s).
        if (clickedThisPoll)
            return false;

        // Optional meeting invitations also mount the response after the body text.
        if (detail.MustRespond || IsTeamMeeting(detail.Subject))
            return HasEnabledAction(detail) || poll >= MaxPollsPerAttempt - 1;

        var bodyHasMoreThanHeader = detail.Body.Length > detail.Subject.Length + 16;
        return bodyHasMoreThanHeader || HasEnabledAction(detail) || poll >= NonMustRespondMinPollsForBody;
    }

    public static InboxReadPollDecision DecideAfterPoll(
        int attempt,
        int poll,
        bool clickedOnAttempt,
        bool clickedThisPoll,
        InboxMessageDetailSnapshot detail)
    {
        if (IsReadyToReturn(detail, poll, clickedThisPoll))
            return InboxReadPollDecision.ReturnNow;

        if (attempt == 0 && !clickedOnAttempt && !detail.Found && poll >= 1)
            return InboxReadPollDecision.JumpToInboxNavigation;

        return InboxReadPollDecision.ContinuePolling;
    }

    /// <summary>
    /// If attempt 0 only found a header-only must-respond item without enabled buttons (e.g. from Portal),
    /// allow attempt 1 to navigate to the full Inbox screen and mount its action buttons.
    /// </summary>
    public static bool ShouldStopAfterAttempt(int attempt, InboxMessageDetailSnapshot? lastFound)
    {
        if (lastFound is not { Found: true })
            return false;
        if (attempt == 0 && lastFound.MustRespond && !HasEnabledAction(lastFound))
            return false;
        return true;
    }
}
