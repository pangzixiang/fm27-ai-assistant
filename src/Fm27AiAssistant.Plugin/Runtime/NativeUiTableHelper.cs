using System.Reflection;
using Il2CppInterop.Runtime;
using SI.Bindable;
using SI.Bindable.Events;
using SI.Bindable.Reference.Core;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Shared native UI / SI.Bindable inspection helpers for StreamedTable, StreamedListView,
/// form controls, floating popups, and event contexts. Must run on the Unity main thread.
/// </summary>
internal static class NativeUiTableHelper
{
    private const int MaxWalkElements = 60000;
    private static readonly Dictionary<string, (Type? Type, ConstructorInfo? Ctor)> TypeShapeCache = new(StringComparer.Ordinal);
    private static long _tempGen;

    public static string NextTempRoot(string prefix) =>
        $"fm27ai.{prefix}.g{Interlocked.Increment(ref _tempGen)}";

    public static bool IsShown(VisualElement? element)
    {
        if (element is null) return false;
        try
        {
            if (element.panel is null || element.worldBound.width <= 0) return false;
            for (var e = element; e is not null; e = e.parent)
            {
                var style = e.resolvedStyle;
                if (style.display == DisplayStyle.None ||
                    style.visibility == Visibility.Hidden ||
                    style.opacity <= 0f)
                    return false;
            }
            return true;
        }
        catch { return false; }
    }

    // Keep only the last observed set of mounted document trees. Values, visibility,
    // labels and enabled state are always read live by the caller.
    private sealed record DocumentTree(IntPtr Panel, uint Version, List<VisualElement> Elements);
    private static Dictionary<IntPtr, DocumentTree> _documentTrees = new();

    private static IEnumerable<VisualElement> DocumentRoots()
    {
        foreach (var obj in Resources.FindObjectsOfTypeAll(Il2CppType.Of<UIDocument>()))
        {
            VisualElement? root;
            try { root = obj.TryCast<UIDocument>()?.rootVisualElement; }
            catch { continue; }
            if (root is not null) yield return root;
        }
    }

    public static List<VisualElement> AllElements()
    {
        var elements = new List<VisualElement>(1024);
        var current = new Dictionary<IntPtr, DocumentTree>();
        foreach (var root in DocumentRoots())
        {
            var remaining = MaxWalkElements - elements.Count;
            if (remaining == 0) break;
            var panel = root.elementPanel;
            var version = panel?.hierarchyVersion ?? 0;
            if (panel is not null && _documentTrees.TryGetValue(root.Pointer, out var tree) &&
                tree.Panel == panel.Pointer && tree.Version == version)
            {
                if (tree.Elements.Count <= remaining) elements.AddRange(tree.Elements);
                else elements.AddRange(tree.Elements.GetRange(0, remaining));
                current[root.Pointer] = tree;
                continue;
            }

            var start = elements.Count;
            var complete = true;
            var stack = new Stack<VisualElement>();
            stack.Push(root);
            while (stack.Count > 0 && elements.Count < MaxWalkElements)
            {
                var element = stack.Pop();
                elements.Add(element);
                try
                {
                    var hierarchy = element.hierarchy;
                    for (var i = hierarchy.childCount - 1; i >= 0; i--)
                        stack.Push(hierarchy.ElementAt(i));
                }
                catch { complete = false; }
            }
            if (panel is not null && complete && stack.Count == 0 && panel.hierarchyVersion == version)
                current[root.Pointer] = new DocumentTree(panel.Pointer, version, elements.GetRange(start, elements.Count - start));
        }
        _documentTrees = current;
        return elements;
    }

    public static IEnumerable<VisualElement> DialogTitles()
    {
        var matches = new List<VisualElement>();
        try
        {
            var panels = UIElementsRuntimeUtility.GetSortedPlayerPanels();
            if (panels.Count == 0)
                return AllElements().Where(element => element.name == "dialog-title");

            // Search mounted panels from front to back, including inactive-looking titles.
            // The caller checks current visibility so hidden templates cannot mask a modal.
            for (var index = panels.Count - 1; index >= 0; index--)
            {
                var root = panels[index].visualTree;
                if (root is null) continue;
                var titles = root.Query<VisualElement>("dialog-title", (string?)null).ToList();
                foreach (var title in titles) matches.Add(title);
            }
        }
        catch
        {
            return AllElements().Where(element => element.name == "dialog-title");
        }
        return matches;
    }

    public static string? TextBindingPath(TextElement? element)
    {
        if (element is null) return null;
        try
        {
            var text = element.TryCast<SIText>();
            if (text is null) return null;
            var path = text.m_textBinding.Direct.Path.Path;
            return string.IsNullOrEmpty(path) ? null : path;
        }
        catch { return null; }
    }

    public static string ReadPlainText(TextElement? element)
    {
        if (element is null) return string.Empty;
        try { return BindingAccess.CleanRichText(element.text ?? string.Empty); }
        catch { return string.Empty; }
    }

    public static string ReadLabel(VisualElement? element)
    {
        if (element is null) return string.Empty;
        var queue = new Queue<VisualElement>();
        queue.Enqueue(element);
        var seen = 0;
        while (queue.Count > 0 && seen++ < 40)
        {
            var current = queue.Dequeue();
            try
            {
                var text = current.TryCast<TextElement>()?.text;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var cleaned = BindingAccess.CleanRichText(text);
                    if (cleaned.Length > 0) return cleaned;
                }
                var h = current.hierarchy;
                for (var i = 0; i < h.childCount; i++) queue.Enqueue(h.ElementAt(i));
            }
            catch { }
        }
        return string.Empty;
    }

    public static bool HasAncestorNamed(VisualElement? element, string name, int maxDepth = 40)
    {
        try
        {
            var depth = 0;
            for (var parent = element; parent is not null && depth < maxDepth; parent = parent.hierarchy.parent, depth++)
                if (string.Equals(parent.name, name, StringComparison.Ordinal))
                    return true;
        }
        catch { }
        return false;
    }

    public static VisualElement? FindDescendantNamed(VisualElement? root, string name, int maxDepth = 12)
    {
        if (root is null) return null;
        return FindDescendantNamedCore(root, name, 0, maxDepth);
    }

    private static VisualElement? FindDescendantNamedCore(VisualElement element, string name, int depth, int maxDepth)
    {
        if (depth > maxDepth) return null;
        try
        {
            if (depth > 0 && string.Equals(element.name, name, StringComparison.Ordinal)) return element;
            var h = element.hierarchy;
            for (var i = 0; i < h.childCount; i++)
                if (FindDescendantNamedCore(h.ElementAt(i), name, depth + 1, maxDepth) is { } hit)
                    return hit;
        }
        catch { }
        return null;
    }

    public static List<(VisualElement Row, StreamedListView Table, int Index)> LaidRows(List<VisualElement>? elements = null)
    {
        var found = new List<(VisualElement, StreamedListView, int)>();
        foreach (var e in elements ?? AllElements())
        {
            try
            {
                var table = e.TryCast<StreamedListView>();
                if (table is null || table.panel is null || table.worldBound.width <= 0) continue;
                var rows = table.m_boundElements;
                if (rows is null) continue;
                var step = rows.GetEnumerator();
                while (step.MoveNext())
                {
                    var row = step.Current.Key;
                    if (row is null || row.panel is null || row.worldBound.width <= 0) continue;
                    found.Add((row, table, step.Current.Value));
                }
            }
            catch { }
        }
        return found;
    }

    public static List<StreamedListView> FindCheckableTables(string? ancestorName = null, List<VisualElement>? elements = null)
    {
        var tables = new List<StreamedListView>();
        foreach (var (row, table, _) in LaidRows(elements))
        {
            try
            {
                if (string.IsNullOrEmpty(ancestorName))
                {
                    if (FindToggle(row, 0) is null) continue;
                }
                else
                {
                    if (!HasAncestorNamed(table, ancestorName, 40)) continue;
                }
                if (table.ListElement?.SelectionInternal is null) continue;
                if (tables.Any(t => t.Pointer == table.Pointer)) continue;
                tables.Add(table);
            }
            catch { }
        }
        return tables;
    }

    public static Toggle? FindToggle(VisualElement element, int depth)
    {
        if (depth > 8) return null;
        try
        {
            if (element.TryCast<Toggle>() is { } toggle) return toggle;
            var h = element.hierarchy;
            for (var i = 0; i < h.childCount; i++)
                if (FindToggle(h.ElementAt(i), depth + 1) is { } found)
                    return found;
        }
        catch { }
        return null;
    }

    public static (StreamedListView Table, int Index)? RowOf(VisualElement control)
    {
        var passed = new List<VisualElement>();
        for (var at = control; at is not null; at = at.parent)
        {
            StreamedListView? table = null;
            try { table = at.TryCast<StreamedListView>(); } catch { }
            if (table is null)
            {
                passed.Add(at);
                continue;
            }
            try
            {
                var rows = table.m_boundElements;
                foreach (var element in passed)
                    if (rows.ContainsKey(element)) return (table, rows[element]);
            }
            catch { }
            return null;
        }
        return null;
    }

    public static List<StreamedTable> FindStreamedTablesByEvent(string eventSubstring, List<VisualElement>? elements = null)
    {
        var found = new List<StreamedTable>();
        foreach (var e in elements ?? AllElements())
        {
            try
            {
                if (!IsShown(e)) continue;
                var table = e.TryCast<StreamedTable>();
                if (table is null) continue;
                if (ElementHasEvent(table, eventSubstring)) found.Add(table);
            }
            catch { }
        }
        return found;
    }

    public static bool ElementHasEvent(VisualElement element, string eventSubstring)
    {
        foreach (var ctx in EnumerateEventContexts(element))
        {
            if (EventMatches(ctx, eventSubstring)) return true;
        }
        return false;
    }

    public static bool EventMatches(EventContextBase ctx, string eventSubstring)
    {
        try
        {
            var id = GameActionExecutor.ReadEventContextId(ctx);
            if (!string.IsNullOrEmpty(id) && id.Contains(eventSubstring, StringComparison.OrdinalIgnoreCase))
                return true;
            var fullName = ctx.GetIl2CppType().FullName ?? string.Empty;
            if (fullName.Contains(eventSubstring, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        catch { }
        return false;
    }

    public static List<(string ListName, EventList List)> EnumerateEventLists(VisualElement element)
    {
        var result = new List<(string, EventList)>();
        try
        {
            var typeName = element.GetIl2CppType().FullName ?? string.Empty;
            var shape = GetShape(typeName);
            if (shape.Type is null || shape.Ctor is null) return result;
            var wrapped = shape.Ctor.Invoke(new object[] { element.Pointer });
            foreach (var prop in shape.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (prop.PropertyType != typeof(EventList) || prop.GetIndexParameters().Length != 0) continue;
                EventList? list;
                try { list = prop.GetValue(wrapped) as EventList; }
                catch { continue; }
                if (list?.Events is null || list.Events.Length == 0) continue;
                result.Add((prop.Name, list));
            }
        }
        catch { }
        return result;
    }

    public static bool ClickButton(SIButton? btn)
    {
        if (btn is null) return false;
        try
        {
            if (btn.Events is { Count: > 0 } events)
                return PressControlEventList(btn, events);
            btn.SimulateButtonClick(false);
            return true;
        }
        catch { return false; }
    }

    public static bool PressControlEventList(VisualElement element, EventList list)
    {
        try
        {
            if (element.TryCast<SIButton>() is { } btn && btn.Events?.Pointer == list.Pointer)
            {
                try { btn.SimulateButtonClick(true); return true; }
                catch { }
            }
            if (BindingAccess.UiEvents is { } queue)
            {
                queue.QueueEvents(list);
                return true;
            }
        }
        catch { }
        return false;
    }

    public static List<EventContextBase> EnumerateEventContexts(VisualElement element)
    {
        var result = new List<EventContextBase>();
        foreach (var (_, list) in EnumerateEventLists(element))
        {
            if (list.Events is null) continue;
            for (var i = 0; i < list.Events.Length; i++)
                if (list.Events[i] is { } ctx) result.Add(ctx);
        }
        return result;
    }

    public static object? WrapIl2Cpp(IntPtr pointer, string fullTypeName)
    {
        var shape = GetShape(fullTypeName);
        if (shape.Type is null || shape.Ctor is null) return null;
        try { return shape.Ctor.Invoke(new object[] { pointer }); }
        catch { return null; }
    }

    public static (Type? Type, ConstructorInfo? Ctor) GetShape(string fullTypeName)
    {
        if (TypeShapeCache.TryGetValue(fullTypeName, out var cached)) return cached;
        Type? resolved = null;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                resolved = asm.GetType(fullTypeName, throwOnError: false);
                if (resolved is not null) break;
            }
            catch { }
        }
        var ctor = resolved?.GetConstructor(new[] { typeof(IntPtr) });
        var entry = (resolved, ctor);
        TypeShapeCache[fullTypeName] = entry;
        return entry;
    }

    public static string? ReadEventSourcePath(EventContextBase ctx)
    {
        try
        {
            var b = BindingAccess.Bindings;
            if (b is null) return null;
            var key = ctx.SourceKey;
            var parts = new List<string>();
            for (var node = b.GetNode(ref key); node is not null; node = node.Parent)
                if (!string.IsNullOrEmpty(node.Name)) parts.Add(node.Name);
            parts.Reverse();
            return parts.Count == 0 ? null : string.Join(".", parts).TrimStart('.');
        }
        catch { return null; }
    }

    public static string? ReadEventPageGuid(EventContextBase ctx)
    {
        try
        {
            var b = BindingAccess.Bindings;
            if (b is null) return null;
            var key = ctx.SourceKey;
            for (var node = b.GetNode(ref key); node is not null; node = node.Parent)
            {
                var name = node.Name ?? string.Empty;
                if (name.Length >= 32 && name.Take(32).All(Uri.IsHexDigit)) return name[..32];
            }
        }
        catch { }
        return null;
    }

    public static TypedValue? ReadEventTargetHandlerValue(EventContextBase ctx)
    {
        try
        {
            var typeName = ctx.GetIl2CppType().FullName ?? string.Empty;
            if (!typeName.EndsWith("EventToPluginContext", StringComparison.Ordinal)) return null;
            var wrapped = WrapIl2Cpp(ctx.Pointer, typeName);
            var prop = wrapped?.GetType().GetProperty("m_targetHandler");
            if (prop?.GetValue(wrapped) is not BindingPath path || string.IsNullOrEmpty(path.Path) || path.Path.Contains('.'))
                return null;
            return NearestNodeValue(ctx, path.Path);
        }
        catch { return null; }
    }

    public static (TypedValue Value, string Props)? ReadEventSentValue(EventContextBase ctx)
    {
        try
        {
            var typeName = ctx.GetIl2CppType().FullName ?? string.Empty;
            var propName = typeName.EndsWith("EventToPluginContext", StringComparison.Ordinal) ? "m_dataToSendBinding"
                : typeName.EndsWith("GenericActionEventContext", StringComparison.Ordinal) ? "m_actionIdBinding"
                : null;
            if (propName is null) return null;
            var wrapped = WrapIl2Cpp(ctx.Pointer, typeName);
            if (wrapped?.GetType().GetProperty(propName)?.GetValue(wrapped) is not BindingPath path || string.IsNullOrEmpty(path.Path))
                return null;
            var parts = path.Path.Split('.', 2);
            return NearestNodeValue(ctx, parts[0]) is { } value ? (value, parts.Length > 1 ? parts[1] : string.Empty) : null;
        }
        catch { return null; }
    }

    public static TypedValue? ReadEventSpeakToActionValue(EventContextBase ctx)
    {
        try
        {
            var typeName = ctx.GetIl2CppType().FullName ?? string.Empty;
            if (!typeName.EndsWith("SpeakToActionEventContext", StringComparison.Ordinal)) return null;
            return NearestNodeValue(ctx, "action");
        }
        catch { return null; }
    }

    public static TypedValue? NearestNodeValue(EventContextBase ctx, string name)
    {
        try
        {
            var b = BindingAccess.Bindings;
            if (b is null) return null;
            var key = ctx.SourceKey;
            for (var node = b.GetNode(ref key); node is not null; node = node.Parent)
                for (var c = node.FirstChild; c is not null; c = c.NextSibling)
                    if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
                        return c.Value is { IsNull: false } val ? val : null;
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Identifies which property on a parent DynamicReference holds the record bound at key
    /// (e.g., AttackingTacticalCategory for a coach assignment checkbox's binding.IsAssigned).
    /// </summary>
    public static string? HeldAsPropertyName(Bindings.Key key)
    {
        try
        {
            var b = BindingAccess.Bindings;
            if (b is null || !b.Exists(ref key)) return null;
            var held = b.GetNode(ref key)?.Parent;
            var pointer = held?.Value?.Get()?.Pointer ?? IntPtr.Zero;
            if (pointer == IntPtr.Zero) return null;

            var keys = new Il2CppSystem.Collections.Generic.List<PropertyID>();
            var depth = 0;
            for (var up = held!.Parent; up is not null && depth < 6; up = up.Parent, depth++)
            {
                for (var c = up.FirstChild; c is not null; c = c.NextSibling)
                {
                    if (c.Name != held.Name || c.Value?.Get()?.TryCast<DynamicReference>() is not { } record || record.Pointer == pointer)
                        continue;
                    keys.Clear();
                    record.GetProperties(keys);
                    foreach (var property in keys)
                    {
                        try
                        {
                            if (record[property.ID]?.Get()?.Pointer == pointer)
                                return BindingAccess.PropertyNameOf(property);
                        }
                        catch { }
                    }
                }
            }
        }
        catch { }
        return null;
    }

    public static bool TryBindAndReadTempProps(TypedValue item, string tempPath, IReadOnlyList<string> props,
        out Dictionary<string, string> fields, ref bool newlyBound)
    {
        fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (item is null || item.IsNull) return false;
        if (!BindingAccess.TrySetNode(tempPath, item)) return false;
        foreach (var prop in props)
        {
            var text = BindingAccess.TryReadOrBindString($"{tempPath}.{prop}", ref newlyBound);
            if (!string.IsNullOrWhiteSpace(text)) fields[prop] = text;
        }
        return true;
    }
}
