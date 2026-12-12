using Fm27AiAssistant.Core.Models;
using Il2CppInterop.Runtime;
using SI.Bindable;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal sealed class NativeScreenSnapshot(ScreenSnapshotRequest request)
{
    private const int MaxNodes = 60000;
    private const int MaxTextLength = 2400;
    private readonly HashSet<IntPtr> visited = new();
    private readonly Dictionary<IntPtr, int> rows = new();
    private readonly Dictionary<IntPtr, Column> columnRoots = new();
    private readonly List<ScreenItem> items = new();
    private StreamedListView? targetTable;
    private int matched;
    private int tableCount;
    private bool scanTruncated;

    private sealed record Column(string Id, string? Label);
    private readonly record struct Context(int? TableId = null, int? Row = null, Column? Column = null);

    public static ScreenSnapshot Read(ScreenSnapshotRequest request)
    {
        var capture = new NativeScreenSnapshot(request);
        var screen = GameStateReader.CaptureLightHeaderOnMainThread().ActiveScreen;
        var dialog = NativeGameFlow.FindActiveUiDialogRootOnMainThread();
        if (dialog is not null)
            capture.Walk(dialog, default);
        else
        {
            foreach (var obj in Resources.FindObjectsOfTypeAll(Il2CppType.Of<UIDocument>()))
                if (obj.TryCast<UIDocument>()?.rootVisualElement is { panel: not null } root)
                    capture.Walk(root.panel.visualTree, default);
        }

        if (dialog is null && capture.columnRoots.Values.Any(c => c.Id == "jobsecurity") &&
            NativeJobCentreController.IsJobCentreVisible()) screen = "JobCentre";

        bool? nextPage = null, previousPage = null, boundary = null;
        var scope = dialog is null ? "screen" : "dialog";
        if (request.ExpectedTableKey is { } expected && expected != ScreenRowReader.TableIdentity(screen, scope, request.TableId,
            capture.items.Where(i => i.RowIndex.HasValue)))
            throw new InvalidOperationException("The active page or table headers changed. Read get_screen_snapshot again.");
        if (capture.targetTable is { } table && NativeClubAndTransfers.FindScrollableViewOnMainThread(table) is { } scroll)
        {
            var current = scroll.verticalScroller;
            previousPage = current.value > current.lowValue + 0.1f;
            nextPage = current.value < current.highValue - 0.1f;
        }
        if (request.Scroll != null)
        {
            if (capture.targetTable is not { } target || VisibleRect(target) is not { } rect ||
                !InFront(target, rect) || NativeClubAndTransfers.FindScrollableViewOnMainThread(target) is not { } view)
                throw new InvalidOperationException("The selected visible table has no vertical scrollbar.");
            var bar = view.verticalScroller;
            var page = Math.Max(1, Math.Min(rect.Height, view.contentViewport.layout.height) * 0.85f);
            var offset = request.Scroll switch
            {
                "next" => bar.value + page, "previous" => bar.value - page, "first" => bar.lowValue,
                _ => throw new ArgumentException("Unsupported scroll direction.")
            };
            boundary = Math.Abs(bar.value - Math.Clamp(offset, bar.lowValue, bar.highValue)) < 0.1f;
            if (boundary == false) bar.value = Math.Clamp(offset, bar.lowValue, bar.highValue);
        }

        var next = (long)request.Offset + capture.items.Count;
        var frame = new ScreenSnapshot(screen, dialog is null ? "screen" : "dialog", Screen.width, Screen.height,
            capture.items, capture.matched, next < capture.matched ? (int)next : null, capture.scanTruncated)
            { CanScrollNext = nextPage, CanScrollPrevious = previousPage, AtBoundary = boundary };
        return request.Section == "rows" ? ScreenRowReader.Read(frame, request) : frame;
    }

    private void Walk(VisualElement element, Context context)
    {
        if (scanTruncated) return;
        if (visited.Count >= MaxNodes)
        {
            scanTruncated = true;
            return;
        }
        if (!visited.Add(element.Pointer)) return;
        var style = element.resolvedStyle;
        if (style.display == DisplayStyle.None || style.opacity <= 0f) return;

        if (element.TryCast<StreamedListView>() is { } list)
        {
            context = new Context(++tableCount);
            if (context.TableId == request.TableId) targetTable = list;
            IndexTable(list);
        }
        if (rows.TryGetValue(element.Pointer, out var row))
            context = context with { Row = row, Column = null };
        var cellRoot = columnRoots.TryGetValue(element.Pointer, out var column);
        if (cellRoot) context = context with { Column = column };

        if (style.visibility == Visibility.Visible)
            ReadItem(element, context, cellRoot);

        if (element.TryCast<TextField>() is { isPasswordField: true }) return;
        var children = element.hierarchy;
        for (var i = 0; i < children.childCount && !scanTruncated; i++)
            Walk(children.ElementAt(i), context);
    }

    // Intersect panel-coordinate bounds with the inherited scroll/overflow clip and panel viewport.
    private static PanelBounds? VisibleRect(VisualElement element)
    {
        var rect = element.worldBound;
        var clip = element.worldClip;
        var viewport = element.panel.visualTree.worldBound;
        var left = Math.Max(rect.xMin, Math.Max(clip.xMin, viewport.xMin));
        var top = Math.Max(rect.yMin, Math.Max(clip.yMin, viewport.yMin));
        var right = Math.Min(rect.xMax, Math.Min(clip.xMax, viewport.xMax));
        var bottom = Math.Min(rect.yMax, Math.Min(clip.yMax, viewport.yMax));
        return right > left && bottom > top ? new(left, top, right - left, bottom - top) : null;
    }

    private void IndexTable(StreamedListView list)
    {
        if (list.m_boundElements is { } bound)
        {
            var iterator = bound.GetEnumerator();
            while (iterator.MoveNext())
                rows[iterator.Current.Key.Pointer] = iterator.Current.Value;
        }

        if (list.TryCast<StreamedTable>()?.m_columns is not { } columns) return;
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            if (column is null) continue;
            var label = NativeUiTableHelper.ReadPlainText(column.Header?.TextLabel);
            var info = new Column(column.ColumnID, label.Length > 0 ? label : null);
            if (column.HeaderElement is { } header) columnRoots[header.Pointer] = info;
            if (column.Cells is not { } cells) continue;
            for (var j = 0; j < cells.Count; j++)
                if (cells[j] is { } cell) columnRoots[cell.Pointer] = info;
        }
    }

    private void ReadItem(VisualElement el, Context context, bool cellRoot)
    {
        if (request.Section == "tables" && context.TableId is null) return;
        var rowMode = request.Section == "rows";
        if (rowMode && (!context.Row.HasValue || !context.TableId.HasValue ||
            (request.TableId != null && request.TableId != context.TableId))) return;
        string role;
        string? text = null;
        bool? enabled = null;
        bool? selected = null;
        if (el.TryCast<Toggle>() is { } toggle)
        {
            role = "toggle";
            selected = toggle.value;
        }
        else if (el.TryCast<SIDropdown>() is not null) role = "dropdown";
        else if (el.TryCast<Button>() is not null || el.TryCast<SIButton>() is not null) role = "button";
        else if (el.TryCast<TextField>() is { } field)
        {
            role = "input";
            text = field.isPasswordField ? "••••" : field.value;
        }
        else if (el.TryCast<TextElement>() is { } label)
        {
            if (request.Section == "controls") return;
            role = "text";
            text = NativeUiTableHelper.ReadPlainText(label);
            if (string.IsNullOrWhiteSpace(text)) return;
        }
        else if (cellRoot) role = context.Row.HasValue ? "cell" : "column";
        else return;

        if (role is "button" or "toggle" or "dropdown" or "input")
        {
            if (request.Section == "text") return;
            enabled = el.enabledInHierarchy;
            if ((el.pseudoStates & PseudoStates.Checked) != 0) selected = true;
            text ??= VisibleLabel(el);
        }
        else if (request.Section == "controls" || (request.Section == "text" && role != "text")) return;

        var name = el.name;
        var column = context.Column;
        if (!rowMode && request.Query.Length > 0 && !Matches(text) && !Matches(name) &&
            !Matches(column?.Id) && !Matches(column?.Label)) return;
        // Layout and occlusion checks are needed only for matching candidate items.
        if (VisibleRect(el) is not { } bounds || !InFront(el, bounds)) return;
        if (!rowMode && (matched++ < request.Offset || items.Count >= request.Limit)) return;
        if (text?.Length > MaxTextLength) text = text[..MaxTextLength] + "…";
        items.Add(new ScreenItem(role, string.IsNullOrEmpty(text) ? null : text,
            string.IsNullOrEmpty(name) ? null : name, bounds, enabled, selected,
            context.TableId, context.Row, column?.Id, column?.Label));
    }

    internal static bool IsForeground(VisualElement element) =>
        NativeUiTableHelper.IsShown(element) && VisibleRect(element) is { } bounds && InFront(element, bounds);

    private static bool InFront(VisualElement element, PanelBounds bounds)
    {
        bool OnBranch(float x, float y)
        {
            var point = new Vector2(bounds.X + bounds.Width * x, bounds.Y + bounds.Height * y);
            var front = element.panel.Pick(point);
            return front is null || front.Pointer == element.Pointer || front.Contains(element) || element.Contains(front);
        }
        return OnBranch(.5f, .5f) || OnBranch(.1f, .2f) || OnBranch(.9f, .8f);
    }

    private static string VisibleLabel(VisualElement control)
    {
        var labels = new List<string>();
        var pending = new Stack<VisualElement>();
        pending.Push(control);
        while (pending.TryPop(out var element))
        {
            var style = element.resolvedStyle;
            if (style.display == DisplayStyle.None || style.opacity <= 0 ||
                element.TryCast<TextField>() is { isPasswordField: true }) continue;
            if (style.visibility == Visibility.Visible && element.TryCast<TextElement>() is { } label &&
                VisibleRect(element) is not null)
            {
                var value = NativeUiTableHelper.ReadPlainText(label);
                if (value.Length > 0) labels.Add(value);
            }
            var children = element.hierarchy;
            for (var i = children.childCount - 1; i >= 0; i--) pending.Push(children.ElementAt(i));
        }
        return string.Join(" ", labels);
    }

    private bool Matches(string? value) =>
        value?.Contains(request.Query, StringComparison.OrdinalIgnoreCase) == true;
}
