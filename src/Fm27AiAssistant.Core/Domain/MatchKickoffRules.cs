using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure rules for FM27's kickoff transition ("准备中" / StepOntoThePitch) and match-flow
/// progress verification so KickoffTransition never advertises bogus proceed_stage actions
/// or reports a false Applied when FM27 is still loading onto the pitch.
/// </summary>
public static class MatchKickoffRules
{
    private static readonly string[] TransitionButtonLabels =
    [
        "准备中", "正在准备", "加载中", "正在加载", "请稍候", "请稍等",
        "Preparing", "Loading", "Please Wait", "Setting Up", "Initializing", "Initialising"
    ];

    private static readonly string[] TransitionContinueStates =
    [
        "StepOntoThePitch", "MatchLoading", "SettingUpMatch", "PreparingMatch", "KickOffTransition"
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

    public static bool IsMatchPrepNonConversationState(string? continueState) =>
        continueState is not null &&
        (continueState.Equals("Tactics", StringComparison.OrdinalIgnoreCase) ||
         continueState.Equals("SubmitTeam", StringComparison.OrdinalIgnoreCase) ||
         continueState.Equals("TeamNews", StringComparison.OrdinalIgnoreCase) ||
         IsKickoffTransitionContinueState(continueState));

    public static bool HasMatchFlowProgressed(MatchDayFlowSnapshot before, MatchDayFlowSnapshot after)
    {
        if (before.IsDuringMatch != after.IsDuringMatch) return true;
        if (!string.Equals(before.Phase, after.Phase, StringComparison.OrdinalIgnoreCase)) return true;
        if (before.IsPaused != after.IsPaused) return true;
        if (before.Minute != after.Minute) return true;
        if (before.Readiness is "KickoffTransition" or "Loading" &&
            after.Readiness is not ("KickoffTransition" or "Loading"))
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
}
