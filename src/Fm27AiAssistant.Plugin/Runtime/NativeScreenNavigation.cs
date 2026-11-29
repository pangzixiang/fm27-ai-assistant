using FM.UI;
using Fm27AiAssistant.Core.Agent;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>Opens allowlisted game pages from a player click on the main thread.</summary>
internal static class NativeScreenNavigation
{
    public static bool TryOpen(string screen, string? expectedBranch)
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        if (!header.Save.IsLoaded || header.Match.IsDuringMatch ||
            header.Save.SaveBranchKey != expectedBranch || BindingAccess.Events is not { } events)
        {
            return false;
        }

        var pageGuid = screen switch
        {
            ToolNavigationHints.RecruitmentScreen => "bfe5117deac3c454f8970018733ac664",
            ToolNavigationHints.StaffScreen => "a6331fde9dbe9fa47a9da59a7fc09715",
            ToolNavigationHints.TrainingScreen => "ceb0e5333c8c69c448f04279129fdb38",
            ToolNavigationHints.PortalScreen => "b557c0aee6f6fcb4eb20a1212a26b388",
            _ => null
        };
        if (pageGuid is null) return false;

        if (screen == ToolNavigationHints.TrainingScreen &&
            Resources.FindObjectsOfTypeAll<PanelID>().FirstOrDefault(panel => panel.name == "TrainingScreen") is { } training)
        {
            events.SendEvent(new OpenSubtabEvent { MainTabPanelID = training, SubtabPanelID = training }.TryCast<SI.Core.EventBase>());
            return true;
        }

        foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
        {
            if (doc?.rootVisualElement is not { panel: not null } root) continue;
            foreach (var menu in GameActionExecutor.FindElementsOfType<SIDropdown>(root))
            {
                if (menu.name != "NavTabDropdown" || menu.m_choices is not { Count: > 0 } choices) continue;
                string? tabGuid = null;
                for (var i = 0; i < choices.Count; i++)
                {
                    var candidate = PageGuid(choices[i]);
                    if (candidate is null) continue;
                    tabGuid ??= candidate;
                    if (!candidate.Equals(pageGuid, StringComparison.OrdinalIgnoreCase)) continue;

                    events.SendEvent(new OpenBookmarkEvent
                    {
                        BookmarkPanelID = new AssetReferenceT<PanelID>(pageGuid),
                        MainTabPanelID = new AssetReferenceT<PanelID>(tabGuid)
                    }.TryCast<SI.Core.EventBase>());
                    return true;
                }
            }
        }
        return false;
    }

    private static string? PageGuid(TypedValue? choice)
    {
        var entry = choice?.Get()?.TryCast<DynamicReference>();
        if (entry is null) return null;
        var row = BindingAccess.TryGetDynamicProperty(entry, "RowData")?.Get()?.TryCast<DynamicReference>();
        if (row is null) return null;
        var page = BindingAccess.TryGetDynamicProperty(row, "PropertyValue")?.Get()?.TryCast<DynamicReference>();
        if (page is null) return null;
        var guid = BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(page, "Value"));
        return Guid.TryParseExact(guid, "N", out _) ? guid : null;
    }
}
