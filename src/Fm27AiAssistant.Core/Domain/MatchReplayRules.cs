namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure rules for the FM27 3D match highlights / replay viewer ("观看精彩片段").
/// The replay viewer is opened from an inbox match-report item: the match is no longer live
/// (<c>header.Match.IsDuringMatch == false</c>), <c>continue.State</c> stays <c>CanContinue</c>,
/// the active screen stays <c>Inbox</c>, and <c>game.CanSave</c> is <c>false</c>.
/// The only way out is the native "离开比赛" button carrying <c>MatchExitEventContext</c>.
/// </summary>
public static class MatchReplayRules
{
    /// <summary>
    /// True when a button event description belongs to the native "leave match" button
    /// (<c>MatchExitEventContext</c> / <c>MatchExit</c>), case-insensitively.
    /// </summary>
    public static bool IsMatchExitButtonEvent(string? eventDescription)
    {
        if (string.IsNullOrWhiteSpace(eventDescription)) return false;
        return eventDescription.Contains("MatchExitEventContext", StringComparison.OrdinalIgnoreCase) ||
               eventDescription.Contains("MatchExit", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The match highlights/replay viewer is open when a leave-match button is visible
    /// while the game does not consider the match live.
    /// </summary>
    public static bool IsMatchReplayViewer(bool isDuringMatch, bool hasMatchExitButton) =>
        !isDuringMatch && hasMatchExitButton;

    /// <summary>
    /// Whether <c>control_match_flow(action="leave_match")</c> can be triggered right now.
    /// </summary>
    public static bool CanTriggerLeaveMatch(string? phase, bool hasMatchExitButton)
    {
        if (hasMatchExitButton) return true;
        if (string.IsNullOrWhiteSpace(phase)) return false;
        return string.Equals(phase, "MatchReplay", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(phase, "FullTime", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(phase, "PostMatchTalk", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Verifies the outcome of a submitted <c>leave_match</c> action so a still-open replay viewer
    /// is never falsely reported as <c>Applied</c>.
    /// </summary>
    public static (bool Verified, string Message) VerifyLeaveMatchOutcome(
        bool wasMatchReplay, bool isMatchReplayAfter, string? phaseBefore, string? phaseAfter)
    {
        if (wasMatchReplay)
        {
            return isMatchReplayAfter
                ? (false, "Triggered 'leave_match', but the match highlights/replay viewer is still open.")
                : (true, $"Exited match highlights/replay viewer ({phaseBefore} -> {phaseAfter}).");
        }

        var changed = !string.Equals(phaseBefore, phaseAfter, StringComparison.OrdinalIgnoreCase);
        var notMatchDayBefore = !string.Equals(phaseBefore, "NotMatchDay", StringComparison.OrdinalIgnoreCase);
        return changed || notMatchDayBefore
            ? (true, $"Triggered 'leave_match' ({phaseBefore} -> {phaseAfter}).")
            : (false, $"Triggered 'leave_match', but the match phase did not change ({phaseBefore} -> {phaseAfter}).");
    }
}
