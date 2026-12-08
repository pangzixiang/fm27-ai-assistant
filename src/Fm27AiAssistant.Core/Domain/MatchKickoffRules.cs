using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure rules for FM27's kickoff transition ("准备中" / MatchLoading) vs actionable pre-match
/// buttons ("和球队讲话" / TeamTalk, "前往场边" / StepOntoThePitch, "开球" / KickOff), plus
/// Quick Pick dropdown filtering so pre-match Tactics never synthesizes a ghost PlayerChat.
/// </summary>
public static class MatchKickoffRules
{
    private static readonly string[] TransitionButtonLabels =
    [
        "准备中", "正在准备", "加载中", "正在加载", "请稍候", "请稍等",
        "Preparing", "Loading", "Please Wait", "Setting Up", "Initializing", "Initialising"
    ];

    // Passive loading states where no clickable manager button is waiting (StepOntoThePitch and TeamTalk
    // are intentionally EXCLUDED because FM27 waits on enabled buttons "前往场边" / "和球队讲话" there).
    private static readonly string[] TransitionContinueStates =
    [
        "MatchLoading", "SettingUpMatch", "PreparingMatch", "KickOffTransition"
    ];

    private static readonly string[] ActionablePreMatchContinueStates =
    [
        "TeamTalk", "StepOntoThePitch", "KickOff", "KickOffReady"
    ];

    private static readonly string[] QuickPickDropdownMarkers =
    [
        "快速挑选", "没有选择限制", "挑选轮换阵容", "包括希望之星", "管理球队阵容", "挑选角色",
        "Quick Pick", "No Selection Restrictions", "Pick Rotated", "Include Youth", "Manage Team Selection",
        "Pick Roles", "Clear Selection"
    ];

    public static bool IsTransitionContinueLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return false;
        var text = label.Trim();
        foreach (var marker in TransitionButtonLabels)
            if (text.Equals(marker, StringComparison.OrdinalIgnoreCase) ||
                text.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static bool IsKickoffTransitionContinueState(string? continueState)
    {
        if (string.IsNullOrWhiteSpace(continueState)) return false;
        var text = continueState.Trim();
        foreach (var state in TransitionContinueStates)
            if (text.Equals(state, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static bool IsActionablePreMatchContinueState(string? continueState)
    {
        if (string.IsNullOrWhiteSpace(continueState)) return false;
        var text = continueState.Trim();
        foreach (var state in ActionablePreMatchContinueStates)
            if (text.Equals(state, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static bool IsPreMatchLineupContinueState(string? continueState) =>
        continueState is not null &&
        (continueState.Equals("Tactics", StringComparison.OrdinalIgnoreCase) ||
         continueState.Equals("SubmitTeam", StringComparison.OrdinalIgnoreCase) ||
         continueState.Equals("TeamNews", StringComparison.OrdinalIgnoreCase));

    public static bool IsMatchPrepNonConversationState(string? continueState) =>
        IsPreMatchLineupContinueState(continueState) ||
        IsKickoffTransitionContinueState(continueState);

    public static bool IsNonConversationDropdownOption(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        foreach (var marker in QuickPickDropdownMarkers)
            if (trimmed.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static bool HasMatchFlowProgressed(
        MatchDayFlowSnapshot before,
        MatchDayFlowSnapshot after,
        string? continueStateBefore = null,
        string? continueStateAfter = null)
    {
        if (before.IsDuringMatch != after.IsDuringMatch) return true;
        if (!string.Equals(before.Phase, after.Phase, StringComparison.OrdinalIgnoreCase)) return true;
        if (before.IsPaused != after.IsPaused) return true;
        if (before.Minute != after.Minute) return true;
        if (before.Readiness is "KickoffTransition" or "Loading" &&
            after.Readiness is not ("KickoffTransition" or "Loading"))
            return true;
        if (!string.IsNullOrWhiteSpace(continueStateBefore) &&
            !string.IsNullOrWhiteSpace(continueStateAfter) &&
            !string.Equals(continueStateBefore, continueStateAfter, StringComparison.OrdinalIgnoreCase))
            return true;
        if ((before.ActiveDialog?.IsOpen ?? false) != (after.ActiveDialog?.IsOpen ?? false))
            return true;
        return false;
    }

    public static string FormatKickoffTransitionNote(string? continueState, string? continueButtonText)
    {
        var btnPart = string.IsNullOrWhiteSpace(continueButtonText) ? "none" : $"'{continueButtonText.Trim()}'";
        var statePart = string.IsNullOrWhiteSpace(continueState) ? "unknown" : continueState.Trim();
        return $"FM27 is transitioning onto the pitch (KickoffTransition; continueState={statePart}, continueButton={btnPart}). " +
               "Do NOT repeat proceed_stage/resume or take screenshots; call wait_for_state_change(until=\"match_ready\") to wait until kickoff completes.";
    }

    public static string FormatActionablePreMatchNote(string? continueState, string? continueButtonText)
    {
        var btnPart = string.IsNullOrWhiteSpace(continueButtonText) ? "continue" : $"'{continueButtonText.Trim()}'";
        var statePart = string.IsNullOrWhiteSpace(continueState) ? "KickOff" : continueState.Trim();
        return $"Pre-match action required: button {btnPart} (continueState={statePart}) is enabled. " +
               "Call control_match_flow(action=\"proceed_stage\") or control_match_flow(action=\"kick_off\") to advance to kickoff.";
    }
}
