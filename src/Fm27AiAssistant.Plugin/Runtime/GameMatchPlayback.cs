using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using FM.Match;
using System.Globalization;
using SI.MatchTypes;
using UnityEngine;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class GameMatchPlayback
{
    private static FMMatchUIComponent? _activeUi;

    internal static FMMatchUIComponent? GetActiveUi()
    {
        // Unity's null comparison also detects destruction when the match scene unloads.
        if (_activeUi != null && _activeUi.gameObject.activeInHierarchy)
            return _activeUi;

        _activeUi = Resources.FindObjectsOfTypeAll<FMMatchUIComponent>()
            .FirstOrDefault(component => component != null && component.gameObject.activeInHierarchy);
        return _activeUi;
    }

    internal static bool? TryReadIsPlaying(FMMatchUIComponent? nativeUi)
    {
        try
        {
            var controller = nativeUi?.m_controller;
            if (controller is not null)
            {
                if (controller.IsPausedLocally)
                    return false;
                return controller.m_isPlaying.Value;
            }
        }
        catch { }

        return null;
    }

    internal static bool TryTogglePlayPauseDirect(FMMatchUIComponent? nativeUi)
    {
        try
        {
            if (nativeUi is null) return false;
            nativeUi.TogglePlayPause(true, false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static int? TryReadCurrentMinute(FMMatchUIComponent? nativeUi)
    {
        try
        {
            var match = nativeUi?.m_controller?.Match ?? nativeUi?.m_controller?.m_match;
            if (match is not null)
            {
                var minute = match.GetCurrentMinute();
                if (minute >= 0) return minute;
            }
        }
        catch { }

        return null;
    }

    internal static bool IsInTacticalChanges(FMMatchUIComponent? nativeUi)
    {
        try
        {
            if (nativeUi is not null && nativeUi.IsInTacticalChanges())
                return true;
            if (nativeUi?.m_matchUIState?.m_tacticsPanelForcedOpen?.Value == true)
                return true;
        }
        catch { }

        return false;
    }

    internal static bool TryCloseInMatchTacticsOverlay(bool confirmChanges = true)
    {
        try
        {
            SI.Bindable.SIButton? fallbackButton = null;
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SI.Bindable.SIButton>() is not { } btn) continue;
                var events = btn.Events;
                if (events is null) continue;
                for (var i = 0; i < events.Count; i++)
                {
                    var ctx = events[i]?.TryCast<MatchCloseTacticalPanelEventContext>();
                    if (ctx is null) continue;
                    if (ctx.ConfirmTacticalChanges == confirmChanges)
                    {
                        btn.SimulateButtonClick(false);
                        return true;
                    }
                    if (confirmChanges)
                        fallbackButton ??= btn;
                }
            }

            if (confirmChanges && fallbackButton is not null)
            {
                fallbackButton.SimulateButtonClick(false);
                return true;
            }

            var ui = GetActiveUi();
            if (ui is not null && IsInTacticalChanges(ui))
            {
                var ev = new MatchCloseTacticalPanelEvent
                {
                    ConfirmTacticalChanges = confirmChanges,
                    HasPendingTacticalChanges = confirmChanges
                };
                if (BindingAccess.Events is not null)
                {
                    BindingAccess.Events.SendEvent(ev.TryCast<SI.Core.EventBase>());
                    return true;
                }
                ui.OnCloseTacticalChanges(ev);
                return true;
            }
        }
        catch { }

        return false;
    }

    /// <summary>True while FM27's in-match tactics overlay is on screen.</summary>
    internal static bool IsInMatchTacticsOverlayOpen()
    {
        try
        {
            var ui = GetActiveUi();
            if (ui is not null && IsInTacticalChanges(ui)) return true;

            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SI.Bindable.SIButton>() is not { } btn) continue;
                var events = btn.Events;
                if (events is null) continue;
                for (var i = 0; i < events.Count; i++)
                    if (events[i]?.TryCast<MatchCloseTacticalPanelEventContext>() is not null)
                        return true;
            }
        }
        catch
        {
        }

        return false;
    }

    /// <summary>True when the overlay offers an enabled "confirm changes" close button.</summary>
    internal static bool HasEnabledConfirmOverlayButton()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SI.Bindable.SIButton>() is not { } btn) continue;
                var events = btn.Events;
                if (events is null) continue;
                for (var i = 0; i < events.Count; i++)
                    if (events[i]?.TryCast<MatchCloseTacticalPanelEventContext>() is { ConfirmTacticalChanges: true })
                        return true;
            }
        }
        catch
        {
        }

        return false;
    }

    /// <summary>
    /// Opens the in-match tactics overlay without leaving the match: presses the main tactics button when FM27
    /// shows one (sub-tabs such as Set Pieces are skipped), otherwise sends the native open event.
    /// </summary>
    internal static bool TryOpenInMatchTacticsOverlay()
    {
        try
        {
            var ui = GetActiveUi();
            SI.Bindable.SIButton? mainButton = null;
            SI.Bindable.SIButton? genericButton = null;

            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SI.Bindable.SIButton>() is not { } btn) continue;
                var events = btn.Events;
                if (events is null) continue;

                for (var i = 0; i < events.Count; i++)
                {
                    if (events[i]?.TryCast<MatchOpenTacticsEventContext>() is not { } ctx) continue;
                    if (ctx.PanelToOpen is { } panel && !string.IsNullOrEmpty(SafeAssetGuid(panel)))
                    {
                        if (ui is not null && SafeIsTacticsPanel(ui, panel)) mainButton ??= btn;
                        // Any other panel is a sub-tab (Set Pieces and friends) and must not be pressed here.
                        continue;
                    }

                    genericButton ??= btn;
                }
            }

            var chosen = mainButton ?? genericButton;
            if (chosen is not null)
            {
                try
                {
                    chosen.SimulateButtonClick(false);
                    return true;
                }
                catch
                {
                }
            }

            if (ui is null) return false;

            var evt = new MatchOpenTacticsEvent
            {
                EnableSubs = true,
                InPossession = false,
                HasPendingTacticalChanges = false,
                TabIndex = 0
            };
            if (BindingAccess.Events is not null)
            {
                BindingAccess.Events.SendEvent(evt.TryCast<SI.Core.EventBase>());
                return true;
            }

            ui.OnOpenTacticalChanges(evt);
            return true;
        }
        catch
        {
        }

        return false;
    }

    private static bool SafeIsTacticsPanel(FMMatchUIComponent ui, UnityEngine.AddressableAssets.AssetReferenceT<SI.Bindable.PanelID> panel)
    {
        try { return ui.IsTacticsPanel(panel); }
        catch { return false; }
    }

    private static string SafeAssetGuid(UnityEngine.AddressableAssets.AssetReferenceT<SI.Bindable.PanelID> panel)
    {
        try { return panel.AssetGUID ?? string.Empty; }
        catch { return string.Empty; }
    }

    internal static bool TryFindHumanMatchRow(string path, out string group, out int slot)
    {
        group = string.Empty;
        slot = -1;
        if (!path.EndsWith(".playerinfo", StringComparison.OrdinalIgnoreCase)) return false;
        var rowEnd = path.LastIndexOf('.');
        var groupEnd = path.LastIndexOf('.', rowEnd - 1);
        if (groupEnd < 0) return false;
        var listEnd = path.LastIndexOf('.', groupEnd - 1);
        if (listEnd < 0 || !path[(listEnd + 1)..groupEnd].StartsWith("items", StringComparison.OrdinalIgnoreCase))
            return false;
        var listStart = path.LastIndexOf('.', listEnd - 1) + 1;
        var listName = path[listStart..listEnd];
        const string prefix = "PlayersList";
        if (!listName.Equals("PlayersListSmall", StringComparison.OrdinalIgnoreCase) &&
            (!listName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(listName.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            return false;
        }

        group = path[..groupEnd].TrimStart('.');
        // The visible match strip uses hexadecimal item keys even when there are more than ten entries.
        return int.TryParse(path.AsSpan(groupEnd + 1, rowEnd - groupEnd - 1),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out slot);
    }

    internal static PlayerSnapshot? ReadHumanMatchPlayer(
        string playerPath, int slot, IReadOnlyList<PlayerSnapshot> squad, ref bool newlyBound)
    {
        var row = playerPath[..playerPath.LastIndexOf('.')];
        var id = ReadHumanMatchPlayerId(playerPath, ref newlyBound);
        var player = id.HasValue ? squad.FirstOrDefault(member => member.PlayerId == id.Value) : null;
        if (player is null) return null;

        // The strip shows pending substitutions before the engine applies them.
        // Until MatchWasSubbedOn is true, a designated substitute is still on the bench.
        var fromBench = IsTrue(BindingAccess.TryReadString($"{playerPath}.IsSub"));
        if (slot < 11 && fromBench && !IsTrue(BindingAccess.TryReadString($"{playerPath}.MatchWasSubbedOn")))
            return null;

        var condition = BindingAccess.TryReadString($"{row}.2.playerinfo.Condition");
        var position = BindingAccess.TryReadString($"{row}.2.playerinfo.Position");
        var injuryTypeRaw = BindingAccess.TryReadOrBindString($"{playerPath}.MatchInjuryType", ref newlyBound);
        var isInjuredRaw = BindingAccess.TryReadOrBindString($"{playerPath}.IsInjured", ref newlyBound);
        var severity = MatchInjuryRules.ParseMatchInjurySeverity(injuryTypeRaw, isInjuredRaw, player.IsInjured);
        var injured = MatchInjuryRules.IsInjuredSeverity(severity);
        return player with
        {
            SelectionSlotIndex = slot,
            Condition = int.TryParse(condition, out var percent) && percent is >= 0 and <= 100 ? percent : null,
            Position = position is null ? player.Position : GameStateReader.DecodePositionMask(position),
            HasYellowCard = IsTrue(BindingAccess.TryReadString($"{playerPath}.YellowCardedInMatch")),
            HasRedCard = IsTrue(BindingAccess.TryReadString($"{playerPath}.RedCardedInMatch")),
            IsInjured = injured,
            InjuryDescription = injured
                ? (string.IsNullOrWhiteSpace(player.InjuryDescription) || MatchInjuryRules.IsForcedOffSeverity(severity)
                    ? severity
                    : player.InjuryDescription)
                : player.InjuryDescription
        };
    }

    /// <summary>
    /// Reads a staged/pending substitution occupying a starter slot (<c>slot &lt; 11</c>, <c>IsSub == true</c>,
    /// <c>MatchWasSubbedOn == false</c>) so callers can see pending draft changes instead of empty slots.
    /// </summary>
    internal static LiveMatchPendingSubstitutionSnapshot? TryReadPendingSubstitutionOnSlot(
        string playerPath,
        int slot,
        IReadOnlyList<PlayerSnapshot> squad,
        IReadOnlyList<PlayerSnapshot> kickoffTemplate,
        ref bool newlyBound)
    {
        if (slot is < 0 or >= 11) return null;
        if (!IsTrue(BindingAccess.TryReadString($"{playerPath}.IsSub")) ||
            IsTrue(BindingAccess.TryReadString($"{playerPath}.MatchWasSubbedOn")))
        {
            return null;
        }

        var id = ReadHumanMatchPlayerId(playerPath, ref newlyBound);
        if (!id.HasValue) return null;

        var incoming = squad.FirstOrDefault(member => member.PlayerId == id.Value);
        var row = playerPath[..playerPath.LastIndexOf('.')];
        var positionRaw = BindingAccess.TryReadString($"{row}.2.playerinfo.Position");
        var position = positionRaw is null
            ? (incoming?.Position ?? string.Empty)
            : GameStateReader.DecodePositionMask(positionRaw);
        var outgoing = kickoffTemplate.FirstOrDefault(p => p.SelectionSlotIndex == slot && p.PlayerId != id.Value)
            ?? (slot < kickoffTemplate.Count && kickoffTemplate[slot].PlayerId != id.Value ? kickoffTemplate[slot] : null);

        return new LiveMatchPendingSubstitutionSnapshot
        {
            SlotIndex = slot,
            IncomingPlayerId = id.Value,
            IncomingPlayerName = incoming?.Name ?? $"Player#{id.Value}",
            OutgoingPlayerId = outgoing?.PlayerId,
            OutgoingPlayerName = outgoing?.Name,
            Position = string.IsNullOrWhiteSpace(position) ? (outgoing?.Position ?? string.Empty) : position
        };
    }

    internal static int? ReadHumanMatchPlayerId(string playerPath, ref bool newlyBound)
    {
        var personPath = $"{playerPath}.Person";
        if (BindingAccess.TryGetOrBindValue(personPath, ref newlyBound)?.Get()?.TryCast<FM.UI.PersonReference>() is not { } person)
            return null;
        if (GameStateReader.TryGetSquadPlayerId(person) is { } known) return known;

        return int.TryParse(BindingAccess.TryReadOrBindString($"{personPath}.UniqueId", ref newlyBound), out var id) && id > 0
            ? id : null;
    }

    private static bool IsTrue(string? value) => bool.TryParse(value, out var parsed) && parsed;

    internal static List<MatchEventEntry> ReadCards(
        MatchFrame? frame, int minute, string home, string away, IReadOnlyList<PlayerSnapshot> squad)
    {
        var cards = new List<MatchEventEntry>();
        var commentary = frame?.CommentaryEvents;
        if (commentary is null || frame is null)
            return cards;

        // A frame contains precomputed commentary beyond the point the player has seen.
        var last = Math.Min(frame.CurrentLastEventIndex, commentary.Count - 1);
        for (var index = last; index >= Math.Max(0, last - 180) && cards.Count < 12; index--)
        {
            var entry = commentary[index];
            if (entry is null || entry.TimeSlice > frame.CurrentTimeSlice)
                continue;

            var kind = entry.CommentaryEventID switch
            {
                CommentaryEventDefinitions.EventYellowCard or
                CommentaryEventDefinitions.EventVarResultRefGivesYellowCard => "YellowCard",
                CommentaryEventDefinitions.EventSentOff or
                CommentaryEventDefinitions.EventSecondYellowCard or
                CommentaryEventDefinitions.EventSecondYellowCardForAbusingOfficial or
                CommentaryEventDefinitions.EventSentOffForDeliberateHandball or
                CommentaryEventDefinitions.EventSentOffForProfessionalFoul or
                CommentaryEventDefinitions.EventSentOffForProfessionalFoulLastMan or
                CommentaryEventDefinitions.EventSentOffForTwoFootedTackle or
                CommentaryEventDefinitions.EventSentOffForAbusingOfficial or
                CommentaryEventDefinitions.EventSentOffForElbowingOpponent or
                CommentaryEventDefinitions.EventVarResultRefGivesRedCard => "RedCard",
                _ => null
            };
            if (kind is null)
                continue;

            var playerId = entry.PlayerUniqueIDs is { Length: > 0 } ids && ids[0] > 0 ? (int?)ids[0] : null;
            var player = squad.FirstOrDefault(candidate => candidate.PlayerId == playerId);
            var text = entry.TextPresent is { Length: > 0 } words ? string.Join(" ", words) : string.Empty;
            cards.Add(new MatchEventEntry
            {
                Minute = Math.Max(1, minute - (frame.CurrentTimeSlice - entry.TimeSlice) / 240),
                EventType = kind,
                Team = entry.Team == FixtureTeam.Home ? home : entry.Team == FixtureTeam.Away ? away : string.Empty,
                PlayerId = playerId,
                Summary = player?.Name ?? BindingAccess.CleanRichText(text)
            });
        }

        cards.Reverse();
        return cards;
    }

    /// <summary>
    /// Scans already-played commentary events in <paramref name="frame"/> for human-team injuries
    /// (including forced-off major injuries that trigger FM27's "有受伤的球员" modal dialog).
    /// </summary>
    internal static (Dictionary<int, string> HumanPlayerSeverities, List<MatchEventEntry> Events) ReadMatchInjuries(
        MatchFrame? frame,
        int minute,
        string home,
        string away,
        bool humanIsHome,
        IReadOnlyList<PlayerSnapshot> squad)
    {
        var severities = new Dictionary<int, string>();
        var events = new List<MatchEventEntry>();
        var commentary = frame?.CommentaryEvents;
        if (commentary is null || frame is null)
            return (severities, events);

        var humanSide = humanIsHome ? FixtureTeam.Home : FixtureTeam.Away;
        var last = Math.Min(frame.CurrentLastEventIndex, commentary.Count - 1);
        for (var index = 0; index <= last; index++)
        {
            var entry = commentary[index];
            if (entry is null || entry.TimeSlice > frame.CurrentTimeSlice)
                continue;

            var severity = MatchInjuryRules.ClassifyInjuryCommentaryEvent(entry.CommentaryEventID.ToString());
            if (severity is null)
                continue;

            var playerId = entry.PlayerUniqueIDs is { Length: > 0 } ids && ids[0] > 0 ? (int?)ids[0] : null;
            var player = playerId.HasValue ? squad.FirstOrDefault(candidate => candidate.PlayerId == playerId.Value) : null;
            var isHumanTeam = entry.Team == humanSide || (player is not null && entry.Team != (humanIsHome ? FixtureTeam.Away : FixtureTeam.Home));
            if (isHumanTeam && playerId.HasValue)
            {
                severities[playerId.Value] = severities.TryGetValue(playerId.Value, out var prev)
                    ? MatchInjuryRules.MaxSeverity(prev, severity)
                    : severity;
            }

            if (events.Count < 16)
            {
                var text = entry.TextPresent is { Length: > 0 } words ? string.Join(" ", words) : string.Empty;
                var label = player?.Name ?? BindingAccess.CleanRichText(text);
                var suffix = MatchInjuryRules.IsForcedOffSeverity(severity) ? " (forced off)" : string.Empty;
                events.Add(new MatchEventEntry
                {
                    Minute = Math.Max(1, minute - (frame.CurrentTimeSlice - entry.TimeSlice) / 240),
                    EventType = "Injury",
                    Team = entry.Team == FixtureTeam.Home ? home : entry.Team == FixtureTeam.Away ? away : (isHumanTeam ? (humanIsHome ? home : away) : string.Empty),
                    PlayerId = playerId,
                    Summary = string.IsNullOrWhiteSpace(label) ? $"Injury{suffix}" : $"{label}{suffix}"
                });
            }
        }

        return (severities, events);
    }
}
