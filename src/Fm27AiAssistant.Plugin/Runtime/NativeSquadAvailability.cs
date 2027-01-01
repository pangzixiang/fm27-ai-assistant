using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.UI;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class NativeSquadAvailability
{
    private sealed record Menu(AvailabilityOption[] Options, AvailabilityDecision Decision);

    public static async Task<GameActionApplyResult> ExecuteAsync(int playerId, string playerName,
        string? path, CancellationToken ct)
    {
        var attempted = false;
        Menu? menu = null;
        GameActionApplyResult Result(VerificationStatus status, string message) => new()
        {
            ObservedStatus = status,
            Submitted = attempted,
            Message = message,
            ReadbackAfter = status == VerificationStatus.Applied ? path : null,
            Details = JsonSerializer.SerializeToElement(new
            {
                playerId, playerName, inspectionOnly = path is null, requestedPath = path,
                options = menu?.Options.Select(o => new { path = o.Path, enabled = o.Enabled, selected = o.Selected })
            })
        };

        try
        {
            menu = await VisitAsync(playerId, path, entry =>
            {
                // After entering the native handler an exception cannot prove that nothing changed.
                attempted = true;
                NativeContextMenuHelper.TryInvokeEntry(entry);
            }, ct);
            if (menu is null)
                return Result(VerificationStatus.Failed, "Could not read a complete squad menu bound to this player.");
            switch (menu.Decision)
            {
                case AvailabilityDecision.List:
                    return Result(VerificationStatus.Applied,
                        $"Inspection only. {menu.Options.Length} availability options for {playerName}. No change.");
                case AvailabilityDecision.Reject:
                    return Result(VerificationStatus.Rejected,
                        "No unique enabled availability path. Check the current options. No change.");
                case AvailabilityDecision.AlreadySelected:
                    return Result(VerificationStatus.Applied, $"Already selected for {playerName}: {path}");
            }

            // Never click on readback, even if FM has not yet updated the selection.
            menu = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                await Task.Delay(350, ct);
                menu = await VisitAsync(playerId, path, null, ct);
                if (menu?.Decision == AvailabilityDecision.AlreadySelected)
                    return Result(VerificationStatus.Applied, $"Confirmed availability for {playerName}: {path}");
                if (menu is null) break;
            }
        }
        catch (Exception) when (attempted)
        {
            // Preserve the attempted write even if a later native menu read failed.
        }
        return Result(VerificationStatus.Unverified,
            $"Could not confirm {playerName}: {path}. Inspect availability without a path. Do not resubmit.");
    }

    private static Task<Menu?> VisitAsync(int playerId, string? path,
        Action<MenuDescription.Entry>? invoke, CancellationToken ct) =>
        NativeContextMenuHelper.VisitVerifiedPersonMenuAsync<Menu>(playerId, entries =>
        {
            var items = entries.Where(e => e.Action == SquadAvailabilityRules.Action &&
                e.RawEntry.Kind == MenuDescription.EntryKind.Item).ToArray();
            if (items.Length == 0 && !entries.Any(e => e.Action == "PersonChangePlayersClubSquad"))
                return null;
            var options = items.Select(e => new AvailabilityOption(e.Path, e.Enabled,
                (e.RawEntry.Flags & MenuDescription.EntryFlags.Selected) != 0)).ToArray();
            var decision = SquadAvailabilityRules.Decide(options, path);
            if (decision == AvailabilityDecision.Select && invoke is not null)
                invoke(items.Single(e => e.Path == path).RawEntry);
            return new Menu(options, decision);
        }, menu => menu.Options.Length != 0, ct);
}
