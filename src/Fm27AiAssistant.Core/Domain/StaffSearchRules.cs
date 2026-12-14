using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class StaffSearchRules
{
    public static StaffSearchSnapshot Results(IEnumerable<StaffSearchResultEntry> rows, string? query, string? role, int limit)
    {
        var matches = rows.Where(s => !string.IsNullOrWhiteSpace(s.Name) &&
            (string.IsNullOrWhiteSpace(query) || s.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrWhiteSpace(role) || s.Role.Contains(role, StringComparison.OrdinalIgnoreCase))).ToList();
        // A visible name can arrive before its person binding. Do not borrow the role, club or ID
        // from a different record with the same name.
        var identified = matches.Where(s => s.StaffId > 0).DistinctBy(s => (s.StaffId, s.Name)).ToList();
        var unresolved = matches.Where(s => s.StaffId <= 0).Select(s => s.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new StaffSearchSnapshot
        {
            IsPageOpen = true,
            TotalMatches = identified.Count,
            Results = identified.Take(Math.Clamp(limit, 1, 50)).ToList(),
            UnresolvedNames = unresolved,
            Note = unresolved.Count == 0 ? null :
                "Unresolved names have no verified staff ID. Search staff by full name without a role filter. Check the exact person and positive ID before any action."
        };
    }
}
