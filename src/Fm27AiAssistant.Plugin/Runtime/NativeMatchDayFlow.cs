using System.Text.RegularExpressions;
using FM.Match;
using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Pure-MCP native FM27 match-day lifecycle controller:
/// lineup quick-pick/submit, kick-off, pause/resume, proceed stage, skip replay, leave match,
/// dugout advice accept/dismiss, tweak reset, and animation-off / commentary-only / speed playback controls.
/// </summary>
internal static class NativeMatchDayFlow
{
    private static readonly Regex DugoutEventRegex = new(@"^DugoutEvent\d+$", RegexOptions.Compiled);

    public static MatchDayFlowSnapshot ReadMatchDayFlowOnMainThread()
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        var continueState = BindingAccess.TryReadString("continue.State") ?? string.Empty;
        var isDuringMatch = header.Match.IsDuringMatch;
        var isMatchDay = isDuringMatch || continueState is "Tactics" or "SubmitTeam" or "TeamNews" or "TeamTalk" or "TunnelInterview" or "Match";
        var dialog = NativeGameFlow.ReadActiveDialogOnMainThread();

        var period = header.Match.Period;
        var isPlaying = string.Equals(BindingAccess.TryReadString("IsPlaying"), "True", StringComparison.OrdinalIgnoreCase);
        var isPaused = isDuringMatch && !isPlaying;

        var phase = !isMatchDay ? "NotMatchDay"
            : continueState == "TeamTalk" && !isDuringMatch ? "PreMatchTeamTalk"
            : continueState is "Tactics" or "SubmitTeam" or "TeamNews" ? "PreMatchLineup"
            : period.Contains("HalfTime", StringComparison.OrdinalIgnoreCase) ? "HalfTime"
            : period.Contains("FullTime", StringComparison.OrdinalIgnoreCase) ? "FullTime"
            : period.Contains("Penalties", StringComparison.OrdinalIgnoreCase) ? "Penalties"
            : period.Contains("ExtraTime", StringComparison.OrdinalIgnoreCase) ? "ExtraTime"
            : period.Contains("SecondHalf", StringComparison.OrdinalIgnoreCase) ? "SecondHalf"
            : period.Contains("FirstHalf", StringComparison.OrdinalIgnoreCase) ? "FirstHalf"
            : isDuringMatch ? "FirstHalf"
            : "KickOffReady";

        var lineupIssues = new List<string>();
        if (dialog is { IsOpen: true } && dialog.Body.Contains("TeamSelection", StringComparison.OrdinalIgnoreCase))
            lineupIssues.Add(dialog.Title);

        var available = new List<string>();
        var dugoutCards = new List<DugoutCardSnapshot>();

        if (dialog is not { IsOpen: true })
        {
            try
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                    if (el.TryCast<SIButton>() is not { } btn) continue;
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);

                    if (ev.Contains("EventFmxQuickPick", StringComparison.OrdinalIgnoreCase))
                        AddUnique(available, "quick_pick_lineup");
                    if (ev.Contains("MatchTogglePlayPause", StringComparison.OrdinalIgnoreCase))
                        AddUnique(available, isPaused ? "resume" : "pause");
                    if (ev.Contains("MatchSkipReplay", StringComparison.OrdinalIgnoreCase))
                        AddUnique(available, "skip_replay");
                    if (el.name == "continue-button" && !ev.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase))
                    {
                        if (phase == "PreMatchLineup") AddUnique(available, "submit_team");
                        else if (phase is "KickOffReady" or "PreMatchTeamTalk") AddUnique(available, "kick_off");
                        else if (phase is "FullTime" or "PostMatchTalk") AddUnique(available, "leave_match");
                        else AddUnique(available, "proceed_stage");
                    }
                    if (el.name == "DoItDugoutEvent" || (el.name is not null && DugoutEventRegex.IsMatch(el.name)))
                    {
                        var label = NativeGameFlow.ReadButtonText(btn);
                        dugoutCards.Add(new DugoutCardSnapshot
                        {
                            Index = dugoutCards.Count,
                            Title = string.IsNullOrWhiteSpace(label) ? (el.name ?? "Dugout") : label,
                            Summary = BindingAccess.CleanRichText(header.Match.DugoutHint ?? string.Empty),
                            CanApply = true,
                            CanDismiss = true
                        });
                    }
                }
            }
            catch { }

            AddUnique(available, "set_playback");
        }

        var highlightRaw = BindingAccess.TryReadString("settings.MatchHighlightMode") ?? string.Empty;
        var animOff = highlightRaw.Contains("Commentary", StringComparison.OrdinalIgnoreCase) ||
                      highlightRaw.Contains("解说", StringComparison.OrdinalIgnoreCase) ||
                      highlightRaw == "0";

        return new MatchDayFlowSnapshot
        {
            IsMatchDay = isMatchDay,
            IsDuringMatch = isDuringMatch,
            Phase = phase,
            IsPaused = isPaused,
            Minute = header.Match.Minute,
            Score = isDuringMatch ? $"{header.Match.HomeTeam} {header.Match.HomeScore}-{header.Match.AwayScore} {header.Match.AwayTeam}" : string.Empty,
            LineupIssues = lineupIssues,
            AvailableFlowActions = available,
            DugoutCards = dugoutCards,
            Playback = new MatchPlaybackSettingsSnapshot
            {
                HighlightMode = animOff ? "commentary_only" : (string.IsNullOrWhiteSpace(highlightRaw) ? "unknown" : highlightRaw),
                AnimationsDisabled = animOff,
                ReplaysMode = string.Equals(BindingAccess.TryReadString("settings.MatchDynamicHighlightMode"), "False", StringComparison.OrdinalIgnoreCase) ? "off" : "default",
                MatchSpeed = BindingAccess.TryReadString("settings.LiveMatchSpeedDuringHighlights") ?? BindingAccess.TryReadString("settings.LiveMatchSpeedDuringHighlightsIndex"),
                BetweenHighlightsSpeed = BindingAccess.TryReadString("settings.MatchSpeedBetweenHighlights") ?? BindingAccess.TryReadString("settings.MatchSpeedBetweenHighlightsIndex")
            },
            ActiveDialog = dialog
        };
    }

    public static async Task<GameActionApplyResult> ExecuteControlMatchFlowAsync(ActionStep step, CancellationToken ct)
    {
        var action = step.Parameters.GetValueOrDefault("action", string.Empty).Trim().ToLowerInvariant();
        if (action == "set_playback")
            return await ExecuteSetPlaybackAsync(step, ct);

        var before = await MainThreadDispatcher.RunAsync(ReadMatchDayFlowOnMainThread, ct);
        if (before.ActiveDialog is { IsOpen: true } openDialog)
        {
            var btns = openDialog.Buttons.Count > 0 ? $" (buttons: {string.Join(", ", openDialog.Buttons)})" : string.Empty;
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Message = $"Blocked by open modal dialog '{openDialog.Title}'{btns}; call respond_dialog first.",
                ReadbackBefore = $"{before.Phase} (dialog={openDialog.Title})",
                ReadbackAfter = $"{before.Phase} (dialog={openDialog.Title})"
            };
        }

        var submitted = await MainThreadDispatcher.RunAsync(() => TryExecuteMatchFlowActionOnMainThread(action), ct);
        if (!submitted)
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = $"Match flow action '{action}' is not currently available (phase={before.Phase}).",
                ReadbackBefore = before.Phase
            };
        }

        await Task.Delay(550, ct);
        var after = await MainThreadDispatcher.RunAsync(ReadMatchDayFlowOnMainThread, ct);
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Applied,
            Message = $"Executed match flow action '{action}' ({before.Phase} -> {after.Phase}).",
            ReadbackBefore = $"{before.Phase} (paused={before.IsPaused})",
            ReadbackAfter = $"{after.Phase} (paused={after.IsPaused})"
        };
    }

    private static async Task<GameActionApplyResult> ExecuteSetPlaybackAsync(ActionStep step, CancellationToken ct)
    {
        var highlightMode = step.Parameters.GetValueOrDefault("highlightMode");
        var replays = step.Parameters.GetValueOrDefault("replays");
        var matchSpeed = int.TryParse(step.Parameters.GetValueOrDefault("matchSpeed"), out var ms) ? (int?)ms : null;
        var betweenSpeed = int.TryParse(step.Parameters.GetValueOrDefault("betweenHighlightsSpeed"), out var bhs) ? (int?)bhs : null;

        var changed = await MainThreadDispatcher.RunAsync(
            () => TryApplyPlaybackSettingsOnMainThread(highlightMode, replays, matchSpeed, betweenSpeed, out var detail) ? detail : null, ct);

        if (changed is null)
        {
            // Open Preferences or in-match settings gear and retry
            await MainThreadDispatcher.RunAsync(TryOpenMatchSettingsOrPreferencesOnMainThread, ct);
            await Task.Delay(500, ct);
            changed = await MainThreadDispatcher.RunAsync(
                () => TryApplyPlaybackSettingsOnMainThread(highlightMode, replays, matchSpeed, betweenSpeed, out var detail) ? detail : null, ct);
            await Task.Delay(300, ct);
            await MainThreadDispatcher.RunAsync(TryConfirmPreferencesOnMainThread, ct);
        }

        await Task.Delay(350, ct);
        var after = await MainThreadDispatcher.RunAsync(ReadMatchDayFlowOnMainThread, ct);
        return new GameActionApplyResult
        {
            Submitted = changed is not null,
            ObservedStatus = changed is not null ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = changed is not null
                ? $"Updated match playback settings ({changed})."
                : "Match playback controls were not currently bound; open Match Settings or Preferences and retry.",
            ReadbackAfter = $"highlight={after.Playback.HighlightMode}, animOff={after.Playback.AnimationsDisabled}, speed={after.Playback.MatchSpeed}"
        };
    }

    public static async Task<GameActionApplyResult> ExecuteHandleDugoutAdviceAsync(ActionStep step, CancellationToken ct)
    {
        var action = step.Parameters.GetValueOrDefault("action", "dismiss").Trim().ToLowerInvariant();
        var cardIndex = int.TryParse(step.Parameters.GetValueOrDefault("cardIndex"), out var idx) ? idx : 0;

        var ok = await MainThreadDispatcher.RunAsync(() => TryHandleDugoutOnMainThread(action, cardIndex), ct);
        await Task.Delay(450, ct);
        var dialog = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct);

        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok
                ? (dialog is { IsOpen: true }
                    ? $"Dugout action '{action}' triggered; confirmation dialog '{dialog.Title}' is now open (call respond_dialog)."
                    : $"Dugout action '{action}' applied.")
                : $"No actionable dugout advice card found for '{action}'.",
            ReadbackAfter = dialog is { IsOpen: true } ? $"Dialog: {dialog.Title}" : "Done"
        };
    }

    public static async Task<GameActionApplyResult> ExecuteResetMatchTweaksAsync(ActionStep step, CancellationToken ct)
    {
        var scope = step.Parameters.GetValueOrDefault("scope", "all").Trim().ToLowerInvariant();
        var scopeIdx = scope switch { "team" => 0, "individual" => 1, _ => 2 };

        await MainThreadDispatcher.RunAsync(TryOpenTweaksPopupOnMainThread, ct);
        await Task.Delay(300, ct);
        var ok = await MainThreadDispatcher.RunAsync(() => TryTriggerResetTweaksOnMainThread(scopeIdx), ct);
        await Task.Delay(450, ct);

        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Reset match tweaks (scope={scope})." : "Could not locate match tweaks reset control.",
            ReadbackAfter = ok ? $"reset:{scope}" : "unchanged"
        };
    }

    private static bool TryExecuteMatchFlowActionOnMainThread(string action)
    {
        NativeGameFlow.DismissTutorialOverlayOnMainThread();
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);

                var match = action switch
                {
                    "quick_pick_lineup" => ev.Contains("EventFmxQuickPick", StringComparison.OrdinalIgnoreCase),
                    "pause" or "resume" => ev.Contains("MatchTogglePlayPause", StringComparison.OrdinalIgnoreCase),
                    "skip_replay" => ev.Contains("MatchSkipReplay", StringComparison.OrdinalIgnoreCase),
                    "submit_team" or "kick_off" or "proceed_stage" or "leave_match" =>
                        el.name == "continue-button" && !ev.Contains("ClosePanel", StringComparison.OrdinalIgnoreCase),
                    _ => false
                };

                if (match)
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { }

        if (action is "submit_team" or "kick_off" or "proceed_stage" or "leave_match")
            return NativeGameFlow.TryTriggerContinueOnMainThread();

        return false;
    }

    private static bool TryApplyPlaybackSettingsOnMainThread(
        string? highlightMode, string? replays, int? matchSpeed, int? betweenSpeed, out string summary)
    {
        var applied = new List<string>();
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;

                // Radio group for settings.MatchHighlightMode (Commentary Only disables 3D/2D match animations)
                if (!string.IsNullOrWhiteSpace(highlightMode) && el.TryCast<SIRadioGroup>() is { } rg)
                {
                    var key = rg.m_selectionKey.ToString() ?? string.Empty;
                    if (key.Contains("MatchHighlightMode", StringComparison.OrdinalIgnoreCase))
                    {
                        var targetIndex = highlightMode.ToLowerInvariant() switch
                        {
                            "commentary_only" => 0,
                            "key" => 1,
                            "extended" => 2,
                            "comprehensive" => 3,
                            "full" => 4,
                            _ => -1
                        };
                        if (targetIndex >= 0 && rg.m_radioButtons is not null && targetIndex < rg.m_radioButtons.Count)
                        {
                            rg.m_radioButtons[targetIndex]?.TryCast<SIRadioButton>()?.OnClickedOrSubmitted();
                            applied.Add($"highlightMode={highlightMode}");
                        }
                    }
                }

                // Checkbox for dynamic highlights / replays
                if (!string.IsNullOrWhiteSpace(replays) && el.TryCast<SICheckBox>() is { } cb)
                {
                    var key = cb.m_valueKey.ToString() ?? string.Empty;
                    if (key.Contains("MatchDynamicHighlightMode", StringComparison.OrdinalIgnoreCase))
                    {
                        var wantOn = replays != "off";
                        if (cb.value != wantOn) cb.SimulateCheckboxClick();
                        applied.Add($"replays={replays}");
                    }
                }

                // Sliders for highlight speed and between-highlights speed
                if ((matchSpeed.HasValue || betweenSpeed.HasValue) && el.TryCast<SISlider>() is { } sl)
                {
                    var key = sl.m_bindingKey.ToString() ?? string.Empty;
                    if (matchSpeed.HasValue && key.Contains("LiveMatchSpeedDuringHighlightsIndex", StringComparison.OrdinalIgnoreCase))
                    {
                        sl.value = Math.Clamp(matchSpeed.Value, 0, 10);
                        applied.Add($"matchSpeed={matchSpeed.Value}");
                    }
                    else if (betweenSpeed.HasValue && key.Contains("MatchSpeedBetweenHighlightsIndex", StringComparison.OrdinalIgnoreCase))
                    {
                        sl.value = Math.Clamp(betweenSpeed.Value, 0, 5);
                        applied.Add($"betweenHighlightsSpeed={betweenSpeed.Value}");
                    }
                }
            }
        }
        catch { }

        summary = string.Join(", ", applied);
        return applied.Count > 0;
    }

    private static void TryOpenMatchSettingsOrPreferencesOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                if (ev.Contains("OpenPanel", StringComparison.OrdinalIgnoreCase) &&
                    el.parent?.name == "settings")
                {
                    btn.SimulateButtonClick(true);
                    return;
                }
            }
            NativeClubAndTransfers.TriggerFmMenuOptionOnMainThread("Preferences");
        }
        catch { }
    }

    private static void TryConfirmPreferencesOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                if (ev.Contains("PreferencesConfirmChanges", StringComparison.OrdinalIgnoreCase) ||
                    ev.Contains("PanelHistoryClose", StringComparison.OrdinalIgnoreCase))
                {
                    btn.SimulateButtonClick(false);
                    return;
                }
            }
        }
        catch { }
    }

    private static bool TryHandleDugoutOnMainThread(string action, int cardIndex)
    {
        try
        {
            // First click the dugout timeline card if a specific card button is visible
            var cards = new List<SIButton>();
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                if (el.name == "DoItDugoutEvent" && action == "apply")
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
                if (el.name is not null && DugoutEventRegex.IsMatch(el.name))
                    cards.Add(btn);
            }
            if (cardIndex >= 0 && cardIndex < cards.Count)
                cards[cardIndex].SimulateButtonClick(false);

            var wantEvent = action == "apply" ? "DugoutAdviceAccept" : "MatchDugoutDismiss";
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                if (NativeGameFlow.DescribeButtonEvents(btn).Contains(wantEvent, StringComparison.OrdinalIgnoreCase))
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static void TryOpenTweaksPopupOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.name == "tweaks-button" && NativeUiTableHelper.IsShown(el) && el.enabledInHierarchy)
                {
                    el.TryCast<SIButton>()?.SimulateButtonClick(false);
                    return;
                }
            }
        }
        catch { }
    }

    private static bool TryTriggerResetTweaksOnMainThread(int scopeIndex)
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIDropdown>() is not { } dd) continue;
                var key = dd.m_selectionValueBindingKey.ToString() ?? el.name ?? string.Empty;
                if (!key.Contains("resetscope", StringComparison.OrdinalIgnoreCase)) continue;
                dd.OnSelectionChangedInternal(scopeIndex);
                if (dd.SelectionEvents is not null) BindingAccess.UiEvents?.QueueEvents(dd.SelectionEvents);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static void AddUnique(List<string> list, string item)
    {
        if (!list.Contains(item, StringComparer.OrdinalIgnoreCase))
            list.Add(item);
    }
}
