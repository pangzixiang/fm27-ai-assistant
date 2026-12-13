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
