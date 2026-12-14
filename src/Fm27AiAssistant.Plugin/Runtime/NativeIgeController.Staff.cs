using FM.UI;
using Fm27AiAssistant.Core.Domain;
using SI.Bindable;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeIgeController
{
    // Reading a named staff member is deliberately separate from editor writes. A mailbox
    // visit or another search can replace the visible rows between search_database and get_ige.
    private static async Task<int?> OpenStaffReadAsync(string name, int? requestedId, CancellationToken ct)
    {
        if (requestedId is { } id && await MainThreadDispatcher.RunAsync(() => MatchesPanel("staff", name, id), ct))
            return id;
        if (!await ClosePriorPanelAsync(ct)) return null;

        var gateway = new Fm27GameGateway();
        var before = await gateway.CaptureLightHeaderAsync(ct);
        if (!before.Save.IsLoaded || string.IsNullOrEmpty(before.Save.SaveBranchKey)) return null;
        await NativeScreenNavigation.NavigateAsync("portal", null, ct);
        var rows = await gateway.QueryStaffNameAsync(name, ct);
        var exact = StaffIgeRead.Resolve(rows, name, requestedId);
        if (exact is null) return null;

        // Rebind the pinned reference itself. The search result may have obtained its
        // name and number from a different path on a previous frame.
        var generation = GameStateReader.PullGen;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var opened = await MainThreadDispatcher.RunAsync(() =>
            {
                var current = GameStateReader.CaptureLightHeaderOnMainThread();
                if (generation != GameStateReader.PullGen || !current.Save.IsLoaded ||
                    current.Save.SaveBranchKey != before.Save.SaveBranchKey || current.CurrentDate != before.CurrentDate)
                    return (bool?)false;
                var path = GameStateReader.StaffSearchPath(exact.StaffId);
                var value = BindingAccess.TryGetValue(path);
                if (BindingAccess.Events is not { } events || value?.Get()?.TryCast<PersonReference>() is null)
                    return false;
                var bound = false;
                var number = BindingAccess.TryReadOrBindString($"{path}.UniqueId", ref bound);
                var title = BindingAccess.TryReadOrBindString($"{path}.Name", ref bound);
                if (bound || string.IsNullOrWhiteSpace(number) || string.IsNullOrWhiteSpace(title)) return null;
                if (!int.TryParse(number, out var actual) || actual != exact.StaffId ||
                    !string.Equals(title.Trim(), name, StringComparison.OrdinalIgnoreCase)) return false;
                events.SendEvent(new EmbeddedDataClickedEvent { Record = EmbeddedDataClickedEvent.PackValueInRecordForEvent(value) });
                return true;
            }, ct);
            if (opened == false) return null;
            if (opened == true)
            {
                await Task.Delay(700, ct);
                return exact.StaffId;
            }
            await Task.Delay(150, ct);
        }
        return null;
    }

    private static async Task<bool> WaitForStaffEditorAsync(string? name, int? id, CancellationToken ct)
    {
        for (var i = 0; i < 12; i++)
        {
            if (await MainThreadDispatcher.RunAsync(() => MatchesPanel("staff", name, id), ct)) return true;
            await Task.Delay(150, ct);
        }
        return false;
    }
}
