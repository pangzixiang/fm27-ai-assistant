using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Staff hidden attributes require one person, the requested tab and actual values.</summary>
public static class StaffIgeRead
{
    public static bool IsHiddenTab(string? label) => label?.Trim() == "隐藏属性" ||
        string.Equals(label?.Trim(), "Hidden Attributes", StringComparison.OrdinalIgnoreCase);

    public static StaffSearchResultEntry? Resolve(IEnumerable<StaffSearchResultEntry> rows, string fullName, int? expectedId)
    {
        if (expectedId is <= 0 || string.IsNullOrWhiteSpace(fullName)) return null;
        var exact = rows.Where(row => string.Equals(row.Name?.Trim(), fullName.Trim(), StringComparison.OrdinalIgnoreCase) &&
            (expectedId is null || row.StaffId == expectedId)).DistinctBy(row => row.StaffId).Take(2).ToList();
        return exact.Count == 1 && exact[0].StaffId > 0 ? exact[0] : null;
    }

    public static bool MatchesReference(int expectedId, string title, string? pinnedId, string? pinnedName,
        long? editorReference, long pinnedReference) =>
        expectedId > 0 && int.TryParse(pinnedId, out var id) && id == expectedId &&
        pinnedReference > 0 && editorReference == pinnedReference && !string.IsNullOrWhiteSpace(title) &&
        string.Equals(title.Trim(), pinnedName?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static string? Failure(IgePanelStateSnapshot page, string? name, int? id)
    {
        if (!page.IsIgeAvailable) return "ige_unavailable";
        if (!page.IsIgePanelOpen) return "ige_target_not_open";
        if (page.TargetType != "staff" || string.IsNullOrWhiteSpace(page.TargetTitle) ||
            (id.HasValue && page.TargetId != id) ||
            (!string.IsNullOrWhiteSpace(name) && !string.Equals(page.TargetTitle.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)))
            return "ige_target_unverified";
        if (!page.ActiveTabs.Any(IsHiddenTab)) return "ige_hidden_tab_unavailable";
        if (!page.Fields.Any(field => !string.IsNullOrWhiteSpace(field.Label) && !string.IsNullOrWhiteSpace(field.CurrentValue)))
            return "ige_hidden_fields_empty";
        return null;
    }
}
