using FM.GamePlugin;
using FM.UI;
using SI.Core;
using SI.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal sealed record NativeMenuEntry(
    string Path,
    string Name,
    string Shown,
    string Action,
    bool IsFolder,
    bool Enabled,
    MenuDescription.Entry RawEntry);

/// <summary>
/// Abstraction over FM27's PluginContextMenuBindings (#ActionsBar) and ContextMenuSubsystem,
/// used to read and invoke cascading actions such as PersonTrainingNewPreferredMove.
/// Must run on the Unity main thread.
/// </summary>
internal static class NativeContextMenuHelper
{
    public static ContextMenuSubsystem? GetSubsystem()
    {
        try
        {
            var all = GameSubsystems.s_subsystems;
            if (all is null) return null;
            foreach (var item in all)
            {
                if (item is null) continue;
                var typed = new Il2CppSystem.Object(item.Pointer).TryCast<ContextMenuSubsystem>();
                if (typed is not null) return typed;
            }
        }
        catch { }
        return null;
    }

    public static PluginContextMenuBindings? FindActionsMenu(string elementName = "ActionsBar")
    {
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            try
            {
                if (!string.Equals(element.name, elementName, StringComparison.Ordinal) || !NativeUiTableHelper.IsShown(element))
                    continue;
                var menu = element.TryCast<PluginContextMenuBindings>() ?? FindInside(element);
                if (menu?.m_manipulator is not null) return menu;
            }
            catch { }
        }
        return null;
    }

    private static PluginContextMenuBindings? FindInside(VisualElement element)
    {
        try
        {
            var h = element.hierarchy;
            for (var i = 0; i < h.childCount; i++)
            {
                var child = h.ElementAt(i);
                if (child.TryCast<PluginContextMenuBindings>() is { } menu) return menu;
                if (FindInside(child) is { } deeper) return deeper;
            }
        }
        catch { }
        return null;
    }

    internal static PluginContextMenuBindings? FindPersonMenuOnMainThread(int playerId)
    {
        var bound = false;
        var path = GameStateReader.VerifiedSquadPersonPath(playerId, ref bound);
        if (path is null || BindingAccess.TryGetValue(path)?.Get()?.TryCast<PersonReference>() is not { } person)
            return null;

        PluginContextMenuBindings? matchingRow = null;
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(element) || !element.enabledInHierarchy ||
                element.TryCast<PluginContextMenuBindings>() is not { m_manipulator: not null } menu)
                continue;
            var contexts = new Il2CppSystem.Collections.Generic.List<TypedValue>();
            menu.GetContextValues(contexts);
            var hasTarget = false;
            var hasOtherPerson = false;
            foreach (var context in contexts)
            {
                if (context?.Get()?.TryCast<PersonReference>() is not { } target) continue;
                if (target.CombinedIndexAndType == person.CombinedIndexAndType) hasTarget = true;
                else hasOtherPerson = true;
            }
            if (!hasTarget || hasOtherPerson) continue;
            if (NativeUiTableHelper.HasAncestorNamed(element, "FrameActions") ||
                NativeUiTableHelper.HasAncestorNamed(element, "ActionsBar"))
                return menu;
            matchingRow ??= menu;
        }
        return matchingRow;
    }

    public static bool TryOpenMenu(PluginContextMenuBindings menu, bool verifiedRecord = false)
    {
        try
        {
            var manipulator = menu.m_manipulator;
            if (manipulator is null) return false;
            if (verifiedRecord && GetSubsystem() is { } subsystem)
            {
                subsystem.OpenContextMenu(new MenuContext
                {
                    Target = menu, TargetWasPicked = true, Description = new MenuDescription(32),
                    PreferredFolderAnchor = manipulator.PreferredFolderAnchor,
                    CascadeDirection = manipulator.CascadeDirection
                });
                return true;
            }
            var evt = NavigationEventBase<NavigationSubmitEvent>.GetPooled(EventModifiers.None);
            evt.elementTarget = menu;
            manipulator.OpenOnShortcutEvent(evt);
            return true;
        }
        catch { return false; }
    }

    public static void CloseMenu()
    {
        try { GetSubsystem()?.CloseContextMenu(); }
        catch { }
    }

    public static List<NativeMenuEntry> ReadOpenMenuEntries()
    {
        var entries = new List<NativeMenuEntry>();
        try
        {
            var subsystem = GetSubsystem();
            var description = subsystem?.m_popupContext?.Description;
            if (description?.m_root is null) return entries;
            Walk(description.m_root, string.Empty, entries, 0);
        }
        catch { }
        return entries;
    }

    private static void Walk(MenuDescription.Entry? parent, string path, List<NativeMenuEntry> entries, int depth)
    {
        if (parent is null || depth > 5) return;
        for (var child = parent.FirstChild; child is not null && entries.Count < 400; child = child.Next)
        {
            var flags = child.Flags;
            if ((flags & MenuDescription.EntryFlags.Visible) == 0) continue;
            var shown = BindingAccess.CleanRichText(child.Name ?? string.Empty);
            var fullPath = path.Length > 0 ? $"{path}>{shown}" : shown;
            var isFolder = child.Kind == MenuDescription.EntryKind.Folder;
            var enabled = (flags & MenuDescription.EntryFlags.Enabled) != 0;
            var action = ReadActionName(child) ?? string.Empty;
            entries.Add(new NativeMenuEntry(fullPath, shown, shown, action, isFolder, enabled, child));
            if (isFolder) Walk(child, fullPath, entries, depth + 1);
        }
    }

    public static bool TryInvokeEntry(MenuDescription.Entry entry, bool closeAfter = true)
    {
        try
        {
            if (entry.Kind != MenuDescription.EntryKind.Item) return false;
            if ((entry.Flags & MenuDescription.EntryFlags.Enabled) == 0) return false;
            var handler = entry.HandleInteraction;
            if (handler is null) return false;
            handler.Invoke();
            if (closeAfter) CloseMenu();
            return true;
        }
        catch { return false; }
    }

    public static string? ReadActionName(MenuDescription.Entry entry)
    {
        try
        {
            var target = entry.HandleInteraction?.Target;
            if (target is null) return null;
            var typeName = target.GetIl2CppType().FullName ?? string.Empty;
            var shape = NativeUiTableHelper.GetShape(typeName.Replace("<>", "__"));
            if (shape.Type is null) shape = NativeUiTableHelper.GetShape(typeName);
            if (shape.Type is null || shape.Ctor is null) return null;
            var prop = shape.Type.GetProperties().FirstOrDefault(p => p.PropertyType == typeof(ActionID));
            if (prop is null) return null;
            return prop.GetValue(shape.Ctor.Invoke(new object[] { target.Pointer }))?.ToString();
        }
        catch { return null; }
    }
}
