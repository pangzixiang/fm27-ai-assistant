using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class RegistrationDraftRules
{
    public sealed record Editor(string Competition, string ShortName, bool? HasMadeChanges,
        bool? CanUndoChanges, int? RegisteredCount, IReadOnlyList<int>? RegisteredIds);

    // Undo is sometimes enabled before editing and after confirmation. Only a matched
    // native editor with the same selected IDs can override this conservative signal.
    public static SquadRegistrationSnapshot Reconcile(SquadRegistrationSnapshot page, Editor? editor)
    {
        if (!page.IsPageOpen) return page;
        var competition = page.CompetitionName.Trim();
        if (editor is null || competition.Length == 0 ||
            !string.Equals(editor.Competition.Trim(), competition, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(editor.ShortName.Trim(), competition, StringComparison.OrdinalIgnoreCase))
            return Unknown(page, "No unique registration editor for the visible competition.");

        page = page with { CanUndoChanges = editor.CanUndoChanges, RegisteredPlayersCount = editor.RegisteredCount };
        if (editor.HasMadeChanges is true)
            return page with { HasUnconfirmedChanges = true, HasMadeChanges = true };
        if (editor.HasMadeChanges is not false || editor.RegisteredIds is not { } registered ||
            editor.RegisteredCount != registered.Count || registered.Any(id => id <= 0) ||
            registered.Distinct().Count() != registered.Count || page.Players.Count == 0 ||
            page.Players.Any(p => p.PlayerId <= 0) || page.Players.Select(p => p.PlayerId).Distinct().Count() != page.Players.Count ||
            !registered.ToHashSet().SetEquals(page.Players.Where(p => p.IsRegistered).Select(p => p.PlayerId)))
            return Unknown(page, "Registration editor or selected IDs could not be verified.");
        return page with { HasUnconfirmedChanges = false, HasMadeChanges = false };
    }

    private static SquadRegistrationSnapshot Unknown(SquadRegistrationSnapshot page, string reason) =>
        page with
        {
            HasUnconfirmedChanges = true,
            HasMadeChanges = null,
            Note = reason + " Treat the selection as a possible draft. Do not resubmit."
        };
}
