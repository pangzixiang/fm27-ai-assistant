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

    private static async Task<Menu?> VisitAsync(int playerId, string? path,
        Action<MenuDescription.Entry>? invoke, CancellationToken ct)
    {
        Menu? empty = null;
        for (var index = 0; index < 6; index++)
        {
            IntPtr? target = null;
            // Navigation may finish before the new profile binds its first person menu.
            for (var wait = 0; wait < (index == 0 ? 12 : 1); wait++)
            {
                if (wait > 0) await Task.Delay(250, ct);
                target = await MainThreadDispatcher.RunAsync(() =>
                {
                    var menu = NativeContextMenuHelper.FindPersonMenusOnMainThread(playerId).ElementAtOrDefault(index);
                    if (menu is null) return (IntPtr?)null;
                    NativeContextMenuHelper.CloseMenu();
                    return NativeContextMenuHelper.TryOpenMenu(menu, verifiedRecord: true) ? menu.Pointer : IntPtr.Zero;
                }, ct);
                if (target.HasValue) break;
            }
            if (target is null) break;
            if (target == IntPtr.Zero) continue;
            try
            {
                for (var poll = 0; poll < 4; poll++)
                {
                    await Task.Delay(poll == 0 ? 350 : 200, ct);
                    var result = await MainThreadDispatcher.RunAsync(() =>
                    {
                        if (NativeContextMenuHelper.GetSubsystem()?.m_popupContext?.Target?.Pointer != target ||
                            !NativeContextMenuHelper.TryReadOpenMenuEntries(out var entries))
                            return null;
                        var items = entries.Where(e => e.Action == SquadAvailabilityRules.Action &&
                            e.RawEntry.Kind == MenuDescription.EntryKind.Item).ToArray();
                        if (items.Length == 0 && !entries.Any(e => e.Action == "PersonChangePlayersClubSquad"))
                            return null;
                        // A recycled UI element can still have the same pointer. Require the current
                        // person binding on inspection and readback as well as immediately before a click.
                        if (!NativeContextMenuHelper.FindPersonMenusOnMainThread(playerId).Any(m => m.Pointer == target))
                            return null;
                        var options = items.Select(e => new AvailabilityOption(e.Path, e.Enabled,
                            (e.RawEntry.Flags & MenuDescription.EntryFlags.Selected) != 0)).ToArray();
                        var decision = SquadAvailabilityRules.Decide(options, path);
                        if (decision == AvailabilityDecision.Select && invoke is not null)
                            invoke(items.Single(e => e.Path == path).RawEntry);
                        return new Menu(options, decision);
                    }, ct);
                    if (result is null) continue;
                    if (result.Options.Length != 0) return result;
                    empty = result;
                }
            }
            finally
            {
                await MainThreadDispatcher.RunAsync(() =>
                {
                    if (NativeContextMenuHelper.GetSubsystem()?.m_popupContext?.Target?.Pointer == target)
                        NativeContextMenuHelper.CloseMenu();
                });
            }
        }
        return empty;
    }
}
