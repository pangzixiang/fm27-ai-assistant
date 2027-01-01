using FM.GamePlugin;
using FM.UI;
using Fm27AiAssistant.Core.Domain;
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

    /// <summary>
    /// Resolves the <see cref="PersonReference"/> bound anywhere in FM27 for <paramref name="playerId"/>.
    /// Own-squad players resolve through the verified squad path; external transfer / loan targets (players found by
    /// search_players, market rows, shortlists) resolve through the rows pinned by search_players; anything else that
    /// is already bound (an open profile, a shortlist row) is found by walking the binding tree.
    /// Hermes issue c394419b2c: only the human squad was searched, so every external player resolved to null and
    /// propose_transfer_or_loan_bid could never bind a context menu.
    /// </summary>
    internal static PersonReference? ResolvePersonReferenceOnMainThread(int playerId)
    {
        if (playerId <= 0) return null;
        try
        {
            var bound = false;
            var staffPath = GameStateReader.StaffSearchPath(playerId);
            if (BindingAccess.TryGetValue(staffPath)?.Get()?.TryCast<PersonReference>() is { } staff &&
                BindingAccess.TryReadOrBindString($"{staffPath}.UniqueId", ref bound) == playerId.ToString())
                return staff;
            if (PinnedCandidateLookup.FindPinnedPathOnMainThread(playerId, ref bound) is { } pinned &&
                BindingAccess.TryGetValue(pinned)?.Get()?.TryCast<PersonReference>() is { } pinnedPerson)
                return pinnedPerson;
        }
        catch { }

        try
        {
            var idStr = playerId.ToString();
            foreach (var (path, _) in BindingAccess.WalkTree(60000))
            {
                if (!path.EndsWith(".UniqueId", StringComparison.Ordinal)) continue;
                if (!string.Equals(BindingAccess.TryReadString(path), idStr, StringComparison.Ordinal)) continue;
                var personPath = path[..^".UniqueId".Length];
                if (string.IsNullOrWhiteSpace(personPath)) continue;
                if (BindingAccess.TryGetValue(personPath)?.Get()?.TryCast<PersonReference>() is { } person)
                    return person;
            }
        }
        catch { }
        return null;
    }

    internal static PluginContextMenuBindings? FindPersonMenuOnMainThread(int playerId) =>
        FindPersonMenusOnMainThread(playerId).FirstOrDefault();

    internal static List<PluginContextMenuBindings> FindPersonMenusOnMainThread(int playerId)
    {
        var results = new List<(PluginContextMenuBindings Menu, int Score)>();
        if (ResolvePersonReferenceOnMainThread(playerId) is not { } person) return new();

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
            if (!RecruitmentMenuRules.MatchesPersonContext(hasTarget, hasOtherPerson)) continue;
            var score = RecruitmentMenuRules.RankMenuContainer(
                NativeUiTableHelper.HasAncestorNamed(element, "FrameActions"),
                NativeUiTableHelper.HasAncestorNamed(element, "ActionsBar"),
                NativeUiTableHelper.HasAncestorNamed(element, "ActionsDropdown"));
            results.Add((menu, score));
        }
        return results.OrderByDescending(item => item.Score).Select(item => item.Menu).ToList();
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
        TryReadOpenMenuEntries(out var entries);
        return entries;
    }

    // Existing diagnostics can use a partial list. An exact path write needs the entire menu.
    public static bool TryReadOpenMenuEntries(out List<NativeMenuEntry> entries)
    {
        entries = new();
        try
        {
            var root = GetSubsystem()?.m_popupContext?.Description?.m_root;
            return root is not null && Walk(root, string.Empty, entries, 0);
        }
        catch { return false; }
    }

    private static bool Walk(MenuDescription.Entry? parent, string path, List<NativeMenuEntry> entries, int depth)
    {
        if (parent is null || depth > 5) return false;
        var complete = true;
        for (var child = parent.FirstChild; child is not null; child = child.Next)
        {
            if (entries.Count >= 400) return false;
            var flags = child.Flags;
            if ((flags & MenuDescription.EntryFlags.Visible) == 0) continue;
            var shown = BindingAccess.CleanRichText(child.Name ?? string.Empty);
            var fullPath = path.Length > 0 ? $"{path}>{shown}" : shown;
            var isFolder = child.Kind == MenuDescription.EntryKind.Folder;
            var enabled = (flags & MenuDescription.EntryFlags.Enabled) != 0;
            var action = ReadActionName(child) ?? string.Empty;
            entries.Add(new NativeMenuEntry(fullPath, shown, shown, action, isFolder, enabled, child));
            if (isFolder) complete &= Walk(child, fullPath, entries, depth + 1);
        }
        return complete;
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

    // Verify the popup and current binding on the UI thread before selecting or reading any item.
    internal static async Task<T?> VisitVerifiedPersonMenuAsync<T>(int playerId,
        Func<List<NativeMenuEntry>, T?> inspect, Func<T, bool> complete, CancellationToken ct) where T : class
    {
        T? empty = null;
        for (var index = 0; index < 6; index++)
        {
            IntPtr? target = null;
            // Navigation may finish before the new profile binds its first person menu.
            for (var wait = 0; wait < (index == 0 ? 12 : 1); wait++)
            {
                if (wait > 0) await Task.Delay(250, ct);
                target = await MainThreadDispatcher.RunAsync(() =>
                {
                    var menu = FindPersonMenusOnMainThread(playerId).ElementAtOrDefault(index);
                    if (menu is null) return (IntPtr?)null;
                    CloseMenu();
                    return TryOpenMenu(menu, verifiedRecord: true) ? menu.Pointer : IntPtr.Zero;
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
                        if (GetSubsystem()?.m_popupContext?.Target?.Pointer != target ||
                            !TryReadOpenMenuEntries(out var entries))
                            return null;
                        // A recycled UI element can still have the same pointer. Require the current
                        // person binding on inspection and readback as well as immediately before a click.
                        if (!FindPersonMenusOnMainThread(playerId).Any(m => m.Pointer == target))
                            return null;
                        return inspect(entries);
                    }, ct);
                    if (result is null) continue;
                    if (complete(result)) return result;
                    empty = result;
                }
            }
            finally
            {
                await MainThreadDispatcher.RunAsync(() =>
                {
                    if (GetSubsystem()?.m_popupContext?.Target?.Pointer == target)
                        CloseMenu();
                });
            }
        }
        return empty;
    }
}
