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
        return poll == 0 || (poll == 2 && !clickedOnAttempt);
    }

    public static bool IsReadyToReturn(InboxMessageDetailSnapshot detail, int poll, bool clickedThisPoll)
    {
        if (!detail.Found)
            return false;

        // Never accept a same-frame snapshot right after clicking NewsItemButton:
        // SetNewsActionDataOnPanelEventContext tears down and rebuilds the right pane on the following frame(s).
        if (clickedThisPoll)
            return false;

        if (detail.MustRespond)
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
