using Fm27AiAssistant.Core.Models;
using FM.Match;
using System.Globalization;
using SI.MatchTypes;
using UnityEngine;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class GameMatchPlayback
{
    internal static FMMatchUIComponent? GetActiveUi() =>
        Resources.FindObjectsOfTypeAll<FMMatchUIComponent>()
            .FirstOrDefault(component => component is not null && component.gameObject.activeInHierarchy);

    internal static bool TryFindHumanMatchRow(string path, out string group, out int slot)
    {
        group = string.Empty;
        slot = -1;
        if (!path.EndsWith(".playerinfo", StringComparison.OrdinalIgnoreCase)) return false;
        var rowEnd = path.LastIndexOf('.');
        var groupEnd = path.LastIndexOf('.', rowEnd - 1);
        if (groupEnd < 0 || !path[..groupEnd].Contains(".PlayersListSmall", StringComparison.OrdinalIgnoreCase))
            return false;
        var listName = path[(path.LastIndexOf('.', groupEnd - 1) + 1)..groupEnd];
        if (!listName.StartsWith("items", StringComparison.OrdinalIgnoreCase))
            return false;

        group = path[..groupEnd].TrimStart('.');
        // The visible match strip uses hexadecimal item keys even when there are more than ten entries.
        return int.TryParse(path.AsSpan(groupEnd + 1, rowEnd - groupEnd - 1),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out slot);
    }

    internal static PlayerSnapshot? ReadHumanMatchPlayer(
        string playerPath, int slot, IReadOnlyList<PlayerSnapshot> squad, ref bool newlyBound)
    {
        var row = playerPath[..playerPath.LastIndexOf('.')];
        var idText = BindingAccess.TryReadOrBindString($"{playerPath}.Person.UniqueId", ref newlyBound);
        var name = BindingAccess.TryReadOrBindString($"{playerPath}.Person.Name", ref newlyBound);
        var player = int.TryParse(idText, out var id) && id > 0
            ? squad.FirstOrDefault(member => member.PlayerId == id)
            : squad.FirstOrDefault(member => string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase));
        if (player is null) return null;

        // The strip shows pending substitutions before the engine applies them.
        // Until MatchWasSubbedOn is true, a designated substitute is still on the bench.
        var fromBench = IsTrue(BindingAccess.TryReadString($"{playerPath}.IsSub"));
        if (slot < 11 && fromBench && !IsTrue(BindingAccess.TryReadString($"{playerPath}.MatchWasSubbedOn")))
            return null;

        var condition = BindingAccess.TryReadString($"{row}.2.playerinfo.Condition");
        var position = BindingAccess.TryReadString($"{row}.2.playerinfo.Position");
        return player with
        {
            SelectionSlotIndex = slot,
            Condition = int.TryParse(condition, out var percent) && percent is >= 0 and <= 100 ? percent : null,
            Position = position is null ? player.Position : GameStateReader.DecodePositionMask(position),
            HasYellowCard = IsTrue(BindingAccess.TryReadString($"{playerPath}.YellowCardedInMatch")),
            HasRedCard = IsTrue(BindingAccess.TryReadString($"{playerPath}.RedCardedInMatch")),
            IsInjured = player.IsInjured || int.TryParse(BindingAccess.TryReadString($"{playerPath}.MatchInjuryType"),
                out var injury) && injury > 0
        };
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
}
