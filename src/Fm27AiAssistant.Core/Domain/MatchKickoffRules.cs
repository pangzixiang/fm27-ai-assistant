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

    private static readonly string[] NonConversationDropdownMarkers =
    [
        "快速挑选", "没有选择限制", "挑选轮换阵容", "包括希望之星", "管理球队阵容", "挑选角色",
        "Quick Pick", "No Selection Restrictions", "Pick Rotated", "Include Youth", "Manage Team Selection",
        "Pick Roles", "Clear Selection",
        "观看精彩片段", "精彩片段", "Watch Highlights", "Match Highlights"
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

    private static readonly string[] NonConversationActionLabels =
    [
        "清除", "清空", "重置", "自动选择", "自动分配", "确认更改", "取消更改",
        "Clear", "Clear All", "Clear Selection", "Reset", "Auto Pick", "Auto Number", "Auto Select"
    ];

    public static bool IsPreMatchLineupContinueState(string? continueState) =>
        continueState is not null &&
        (continueState.Equals("Tactics", StringComparison.OrdinalIgnoreCase) ||
         continueState.Equals("SubmitTeam", StringComparison.OrdinalIgnoreCase) ||
         continueState.Equals("TeamNews", StringComparison.OrdinalIgnoreCase));

    public static bool IsNonConversationContinueState(string? continueState) =>
        IsPreMatchLineupContinueState(continueState) ||
        (continueState is not null &&
         (continueState.Equals("SquadNumbers", StringComparison.OrdinalIgnoreCase) ||
          continueState.Equals("SquadRegistration", StringComparison.OrdinalIgnoreCase) ||
          continueState.Equals("Registration", StringComparison.OrdinalIgnoreCase) ||
          continueState.Equals("SquadSelection", StringComparison.OrdinalIgnoreCase)));

    public static bool IsMatchPrepNonConversationState(string? continueState) =>
        IsNonConversationContinueState(continueState) ||
        IsKickoffTransitionContinueState(continueState);

    public static bool IsNonConversationActionLabel(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        foreach (var label in NonConversationActionLabels)
            if (trimmed.Equals(label, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static bool IsNonConversationDropdownOption(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        // Opposition instructions also expose utility actions as SpeakToAction dropdown choices.
        if (IsNonConversationActionLabel(trimmed)) return true;
        foreach (var marker in NonConversationDropdownMarkers)
            if (trimmed.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    // The period binding can be empty for a few frames at minute zero. FM also reports
    // KickOff during media and team talks. None of these prove that play has begun.
    public static string OpeningPhase(string continueState, bool kickoffPeriod, bool duringMatch) =>
        continueState switch
        {
            "TeamTalk" => "PreMatchTeamTalk",
            "TunnelInterview" => "TunnelInterview",
            "StepOntoThePitch" => "StepOntoThePitch",
            "WarmUp" or "KickOff" or "KickOffReady" => "KickOffReady",
            _ when kickoffPeriod || duringMatch => "KickoffTransition",
            _ => "KickOffReady"
        };

    public static bool PlayStarted(MatchDayFlowSnapshot flow) =>
        flow.IsDuringMatch && flow.Phase is "FirstHalf" or "HalfTime" or "SecondHalf" or "ExtraTime" or "Penalties" or "FullTime";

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

    /// <summary>
    /// Classifies live match readiness so mid-match pauses (where FM27 keeps continue.State="MatchLoading"
    /// throughout FirstHalf/SecondHalf while the live play/pause button is visible) are NEVER misclassified
    /// as KickoffTransition.
    /// </summary>
    public static string ClassifyMatchReadiness(
        bool isDialogOpen,
        bool isMatchDay,
        bool isProcessing,
        bool isDuringMatch,
        string? period,
        bool isPaused,
        bool hasActiveMatchUi,
        bool isKickoffPauseHeld,
        bool isKickoffPausePending,
        string? continueState,
        bool continueButtonIsTransition,
        bool hasActionableContinueButton,
        bool hasPlayPauseButton)
    {
        if (isDialogOpen) return "ActionRequired";
        if (!isMatchDay) return "NotMatchDay";
        if (isProcessing) return "Loading";
        if (!isDuringMatch) return "ActionRequired";
        if (continueButtonIsTransition) return "KickoffTransition";

        var isKickoffPeriod = !string.IsNullOrWhiteSpace(period) &&
                              period.Contains("KickOff", StringComparison.OrdinalIgnoreCase);
        var isHalfTimePeriod = !string.IsNullOrWhiteSpace(period) &&
                               period.Contains("HalfTime", StringComparison.OrdinalIgnoreCase);

        if (hasActionableContinueButton &&
            (IsActionablePreMatchContinueState(continueState) || isKickoffPeriod || isHalfTimePeriod))
            return "ActionRequired";

        if (isKickoffPeriod && !hasActiveMatchUi) return "Loading";
        if (isKickoffPauseHeld) return "ReadyPaused";
        if (isKickoffPausePending) return "KickoffTransition";
        if (!isPaused) return "Playing";

        // Mid-match pause: when the live match play/pause button is visible or period has already left KickOff
        // (FirstHalf/SecondHalf/ExtraTime), FM27 often leaves continue.State="MatchLoading" — this is a normal
        // paused match requiring resume, NEVER KickoffTransition.
        if (hasPlayPauseButton || (!isKickoffPeriod && !string.IsNullOrWhiteSpace(period)))
            return "ActionRequired";

        if (isKickoffPeriod || IsKickoffTransitionContinueState(continueState))
            return "KickoffTransition";

        return "ActionRequired";
    }

    public static (VerificationStatus Status, string Message) FormatSubmitTeamOutcome(
        MatchDayFlowSnapshot before,
        MatchDayFlowSnapshot after,
        string? continueStateBefore,
        string? continueStateAfter)
    {
        if (after.ActiveDialog is { IsOpen: true } dialog)
        {
            if (PreMatchSelection.IsSelectionError(dialog))
                return (VerificationStatus.Rejected, $"阵容未提交。{dialog.Body} respond_dialog 仅关闭提示。{PreMatchSelection.Repair}");
            var buttons = dialog.Buttons is { Count: > 0 }
                ? $" (buttons: {string.Join(", ", dialog.Buttons)})"
                : string.Empty;
            var title = string.IsNullOrWhiteSpace(dialog.Title) ? "confirmation" : dialog.Title.Trim();
            return (VerificationStatus.Applied,
                $"Executed 'submit_team'; FM27 opened modal dialog '{title}'{buttons}. Call respond_dialog to confirm.");
        }

        if (string.Equals(continueStateAfter, "SquadNumbers", StringComparison.OrdinalIgnoreCase))
        {
            return (VerificationStatus.Applied,
                "Executed 'submit_team'; FM27 opened Squad Numbers (continueState=SquadNumbers). Call get_registration_and_numbers(section=\"shirt_numbers\") to review, assign/auto_assign, and confirm numbers.");
        }

        if (HasMatchFlowProgressed(before, after, continueStateBefore, continueStateAfter))
        {
            return (VerificationStatus.Applied,
                $"Executed match flow action 'submit_team' ({before.Phase} -> {after.Phase}).");
        }

        var statePart = string.IsNullOrWhiteSpace(continueStateAfter) ? "unknown" : continueStateAfter.Trim();
        return (VerificationStatus.PendingInGame,
            $"Clicked 'submit_team', but FM27 remained on {after.Phase} (continueState={statePart}). Call get_match_day_flow or get_game_flow_state to check for a pending dialog or squad-number screen before retrying.");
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
               "Call control_match_flow(action=\"proceed_stage\") and recheck get_match_day_flow. Only use kick_off when offered in KickOffReady.";
    }
}
