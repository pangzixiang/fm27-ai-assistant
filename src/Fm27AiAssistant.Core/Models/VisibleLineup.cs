using System.Globalization;
using System.Text.RegularExpressions;

namespace Fm27AiAssistant.Core.Models;

/// <summary>
/// One row of FM27's visible in-match squad bar, parsed from its label text.
/// </summary>
public sealed record VisibleLineupRow
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int? StarterIndex { get; init; }
    public string Raw { get; init; } = string.Empty;
    public string SlotLabel { get; init; } = string.Empty;
    public int? ShirtNumber { get; init; }
    public string Name { get; init; } = string.Empty;
    public double? Rating { get; init; }
    public string? ConditionText { get; init; }
    public bool IsSubstitute { get; init; }

    public bool IsStarter => !IsSubstitute;

    public string Key => string.Join("|", SlotLabel, ShirtNumber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, Name);
}

public sealed record VisibleLineupParseResult
{
    public List<VisibleLineupRow> Starters { get; init; } = new();
    public List<VisibleLineupRow> Substitutes { get; init; } = new();
    public List<string> Unparsed { get; init; } = new();

    public bool HasUsableLineup => Starters.Count > 0;
}

/// <summary>
/// Parses the visible in-match squad bar rows used as a fallback when FM27 does not expose the
/// <c>PlayersList*/playerinfo</c> binding tree (for example behind a tactics overlay, a modal dialog,
/// or after a red card).
/// </summary>
public static class VisibleLineupParser
{
    private static readonly Regex RatingPattern = new(@"^\d{1,2}(?:[.,]\d)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly string[] SubstituteMarkers = { "替补", "Sub" };

    /// <summary>
    /// Parses rows such as "门将 43 戈勒尔 6.7 正常", "后卫中 31 达尔道伊 6.6 热情高涨",
    /// "替补2 42 泽夫克 - 正常" or "GK 43 John Smith 6.7 Fit".
    /// Returns null when the text does not describe a player row.
    /// </summary>
    public static VisibleLineupRow? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var tokens = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 3) return null;

        var numberIndex = -1;
        for (var i = 1; i < tokens.Length; i++)
        {
            if (int.TryParse(tokens[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                numberIndex = i;
                break;
            }
        }

        if (numberIndex <= 0 || numberIndex >= tokens.Length - 1) return null;

        var slot = string.Join(" ", tokens[..numberIndex]).Trim();
        if (slot.Length == 0) return null;
        var number = int.Parse(tokens[numberIndex], CultureInfo.InvariantCulture);

        // FM can render a numeric badge on either side of the shirt number.
        // Only consume the observed "1" badge, never a decimal rating or a nameless row.
        var nameStart = numberIndex + 1;
        if (nameStart + 1 < tokens.Length &&
            int.TryParse(tokens[nameStart], NumberStyles.None, CultureInfo.InvariantCulture, out var second) &&
            (number == 1 || second == 1) && number is >= 1 and <= 99 && second is >= 1 and <= 99)
        {
            if (number == 1) number = second;
            nameStart++;
        }

        var ratingIndex = -1;
        for (var i = nameStart; i < tokens.Length; i++)
        {
            if (RatingPattern.IsMatch(tokens[i]) || tokens[i] == "-")
            {
                ratingIndex = i;
                break;
            }
        }

        string name;
        double? rating = null;
        string? condition = null;
        if (ratingIndex == nameStart)
        {
            // No name between the shirt number and the rating: not a player row.
            return null;
        }

        if (ratingIndex > nameStart)
        {
            name = string.Join(" ", tokens[nameStart..ratingIndex]).Trim();
            if (RatingPattern.IsMatch(tokens[ratingIndex]) &&
                double.TryParse(tokens[ratingIndex].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                rating = parsed;
            }

            var rest = tokens[(ratingIndex + 1)..];
            condition = rest.Length > 0 ? string.Join(" ", rest).Trim() : null;
        }
        else
        {
            name = string.Join(" ", tokens[nameStart..]).Trim();
        }

        if (name.Length == 0) return null;

        return new VisibleLineupRow
        {
            Raw = raw,
            SlotLabel = slot,
            ShirtNumber = number,
            Name = name,
            Rating = rating,
            ConditionText = string.IsNullOrWhiteSpace(condition) ? null : condition,
            IsSubstitute = SubstituteMarkers.Any(marker => slot.StartsWith(marker, StringComparison.OrdinalIgnoreCase))
        };
    }

    public static VisibleLineupParseResult ParseAll(IEnumerable<string?>? rows)
    {
        var result = new VisibleLineupParseResult();
        var starterIndex = 0;
        foreach (var raw in rows ?? Array.Empty<string?>())
        {
            var parsed = Parse(raw);
            if (parsed is null)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                result.Unparsed.Add(raw);
                // Preserve a damaged starter row's position instead of renumbering its neighbours.
                if (!SubstituteMarkers.Any(marker => raw.TrimStart().StartsWith(marker, StringComparison.OrdinalIgnoreCase)))
                    starterIndex++;
                continue;
            }

            if (parsed.IsSubstitute) result.Substitutes.Add(parsed);
            else result.Starters.Add(parsed with { StarterIndex = starterIndex++ });
        }

        return result;
    }
}

public static class LineupReadbackRules
{
    public const int MaxStarters = 11;

    /// <summary>
    /// A usable starter set has 1..11 distinct players. FM27 shows fewer than 11 after a red card, so
    /// requiring exactly 11 makes the readback fail for the rest of the half.
    /// </summary>
    public static bool IsUsableStarterSet(IEnumerable<string?>? keys)
    {
        if (keys is null) return false;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (!distinct.Add(key)) return false;
        }

        return distinct.Count is > 0 and <= MaxStarters;
    }
}
