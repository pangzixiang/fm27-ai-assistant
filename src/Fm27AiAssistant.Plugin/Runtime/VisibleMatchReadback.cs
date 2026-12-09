using System.Text.RegularExpressions;
using FM.UI;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Fallback readers for FM27's visible in-match squad bar and for injury hints shown on the match incident
/// list and on dugout advice cards. Used when the PlayersList*/playerinfo binding tree exposes no usable
/// starter set (tactics overlay, modal dialog, or a match screen without the binding bar).
/// Must run on the Unity main thread.
/// </summary>
internal static class VisibleMatchReadback
{
    /// <summary>Only the visible squad-bar player buttons open a descendant dropdown.</summary>
    private const string SquadBarEventMarker = "OpenDescendantDropdown";
    private const string IncidentEventMarker = "SIButtonGoToIncident";
    private const string DugoutAdviceEventMarker = "DugoutAdviceAccept";

    private static readonly string[] InjuryMarkers =
    {
        "伤", "injury", "injured", "hurt", "strain", "sprain", "knock"
    };

    private static readonly string[] RedCardMarkers =
    {
        "红牌", "罚下", "red card", "sent off"
    };

    private static readonly Regex PercentPattern = new(@"\d{1,3}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// One UI walk that reads both the visible squad-bar rows and the injury hints shown on the incident list
    /// and on dugout advice cards (raw label plus control name).
    /// </summary>
    internal static VisibleMatchReadbackResult ReadOnMainThread()
    {
        var labels = new List<string?>();
        var hints = new List<string>();
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.TryCast<SIButton>() is not { } btn || !btn.enabledInHierarchy) continue;
                var events = NativeGameFlow.DescribeButtonEvents(btn);

                if (events.Contains(SquadBarEventMarker, StringComparison.OrdinalIgnoreCase))
                {
                    if (NativeUiTableHelper.IsShown(btn)) labels.Add(NativeGameFlow.ReadButtonText(btn));
                    continue;
                }

                if (!events.Contains(IncidentEventMarker, StringComparison.OrdinalIgnoreCase) &&
                    !events.Contains(DugoutAdviceEventMarker, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!NativeUiTableHelper.IsShown(btn)) continue;
                var text = NativeGameFlow.ReadButtonText(btn);
                if (!IsInjuryText(text)) continue;
                var control = string.IsNullOrWhiteSpace(el.name) ? "SIButton" : el.name;
                var hint = $"{text} @ {control}";
                if (!hints.Contains(hint, StringComparer.Ordinal)) hints.Add(hint);
            }
        }
        catch { }

        return new VisibleMatchReadbackResult
        {
            Lineup = VisibleLineupParser.ParseAll(labels),
            InjuryHints = hints
        };
    }

    internal static bool IsInjuryText(string? text) => ContainsAny(text, InjuryMarkers);

    internal static bool IsRedCardText(string? text) => ContainsAny(text, RedCardMarkers);

    /// <summary>Maps the bar's condition wording onto the existing 0..100 condition representation when it carries a number.</summary>
    internal static int? ParseCondition(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = PercentPattern.Match(text);
        return match.Success && int.TryParse(match.Value, out var percent) && percent is >= 0 and <= 100 ? percent : null;
    }

    /// <summary>Resolves a visible bar row to a squad player by name; the bar carries no player id.</summary>
    internal static PlayerSnapshot? FindSquadPlayer(VisibleLineupRow row, IReadOnlyList<PlayerSnapshot> squad)
    {
        var name = row.Name.Trim();
        if (name.Length == 0 || squad is null || squad.Count == 0) return null;

        var exact = squad.Where(player => NameMatches(player, name)).ToList();
        if (exact.Count == 1) return exact[0];
        // Ambiguous names cannot be disambiguated: PlayerSnapshot carries no shirt number.
        if (exact.Count > 1) return null;

        var partial = squad.Where(player =>
            player.Name.Contains(name, StringComparison.OrdinalIgnoreCase) ||
            name.Contains(player.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        return partial.Count == 1 ? partial[0] : null;
    }

    internal static bool NameMatches(PlayerSnapshot? player, string name) =>
        player is not null &&
        (string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase) ||
         (!string.IsNullOrWhiteSpace(player.EnglishName) &&
          string.Equals(player.EnglishName, name, StringComparison.OrdinalIgnoreCase)));

    private static bool ContainsAny(string? text, string[] markers)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var marker in markers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}

internal sealed record VisibleMatchReadbackResult
{
    public VisibleLineupParseResult Lineup { get; init; } = new();
    public List<string> InjuryHints { get; init; } = new();
}
