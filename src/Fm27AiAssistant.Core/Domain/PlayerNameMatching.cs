using System;
using System.Text;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure, offline-testable player-name comparison for squad lookups (v2.1.35).
/// FM27 renders names with middle dots, bullets and irregular spacing, so a lookup that only compares the raw
/// string misses a player that is visibly listed. These helpers keep the plain exact / contains behaviour and add a
/// separator-insensitive fallback for the cases where the raw comparison fails.
/// </summary>
public static class PlayerNameMatching
{
    private static bool IsSeparator(char c) =>
        char.IsWhiteSpace(c) || c is '·' or '•' or '・' or '‧' or '∙' or '⋅' or '-' or '.';

    /// <summary>Lower-cases a name and drops every separator (whitespace, middle dots, bullets, hyphens, periods).</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (IsSeparator(ch)) continue;
            builder.Append(char.ToLowerInvariant(ch));
        }
        return builder.ToString();
    }

    /// <summary>True when the names are equal as written, or equal once separators are ignored.</summary>
    public static bool MatchesExact(string? candidate, string? query)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(query)) return false;
        if (candidate.Equals(query, StringComparison.OrdinalIgnoreCase)) return true;
        var normalizedQuery = Normalize(query);
        return normalizedQuery.Length > 0 && Normalize(candidate) == normalizedQuery;
    }

    /// <summary>True when the candidate contains the query as written, or once separators are ignored.</summary>
    public static bool MatchesContains(string? candidate, string? query)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(query)) return false;
        if (candidate.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        var normalizedQuery = Normalize(query);
        return normalizedQuery.Length > 0 && Normalize(candidate).Contains(normalizedQuery, StringComparison.Ordinal);
    }
}
