using FM.UI;
using Fm27AiAssistant.Core.Domain;
using SI.Bindable;
using UnityEngine;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeIgeController
{
    // Reading a named staff member is deliberately separate from editor writes. A mailbox
    // visit or another search can replace the visible rows between search_database and get_ige.
    private static async Task<int?> OpenStaffReadAsync(string name, int? requestedId, CancellationToken ct)
    {
        if (requestedId is { } id && await MainThreadDispatcher.RunAsync(() => MatchesStaffReadPanel(name, id), ct))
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

    private static bool MatchesStaffReadPanel(string? name, int? id)
    {
        if (!MatchesPanel("staff", name)) return false;
        if (id is null) return true;
        var bound = false;
        if (int.TryParse(BindingAccess.TryReadOrBindString("IGE.IGEObject.UniqueId", ref bound), out var direct) && direct > 0)
            return direct == id;

        // Some builds expose the person through the editor module but no UniqueId child.
        // Compare the live editor object to the search row, never just the visible title.
        var path = GameStateReader.StaffSearchPath(id.Value);
        var pinned = BindingAccess.TryGetValue(path)?.Get()?.TryCast<PersonReference>();
        if (pinned is null || FindIgePanelRootOnMainThread() is not { } root) return false;
        var current = BindingAccess.TryGetValue("IGE.IGEObject")?.Get()?.TryCast<PersonReference>();
        if (current is null)
        {
            var module = Resources.FindObjectsOfTypeAll<IGEModule>().FirstOrDefault(m =>
                m?.m_igePanelRef is not null && m.m_currentPanelIndex == IGEModule.IGEPanelIndex.Person);
            current = module?.m_igeObject?.Value?.TryCast<PersonReference>();
            if (current is null)
            {
                // A staff profile opened from search uses the report layer. Its stored
                // reference alone can be stale, so also check the currently viewed profile.
                var report = module?.m_reportLayerIGEObject?.TryCast<PersonReference>();
                var viewed = BindingAccess.TryGetValue("gameworldsubtabsandbookmarks.CurrentViewedPlayer")
                    ?.Get()?.TryCast<PersonReference>();
                if (report is null || viewed?.CombinedIndexAndType != report.CombinedIndexAndType) return false;
                current = report;
            }
        }
        return StaffIgeRead.MatchesReference(id.Value, EditingName(root, out _),
            BindingAccess.TryReadOrBindString($"{path}.UniqueId", ref bound),
            BindingAccess.TryReadOrBindString($"{path}.Name", ref bound),
            current.CombinedIndexAndType, pinned.CombinedIndexAndType);
    }

    private static async Task<bool> WaitForStaffEditorAsync(string? name, int? id, CancellationToken ct)
    {
        for (var i = 0; i < 12; i++)
        {
            if (await MainThreadDispatcher.RunAsync(() => MatchesStaffReadPanel(name, id), ct)) return true;
            await Task.Delay(150, ct);
        }
        return false;
    }
}
