using FM.UI;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class NativeCoachAssignments
{
    private static readonly string[] Columns = CoachAssignmentRules.Areas
        .Select(a => a.RecordName[..^"Category".Length].ToLowerInvariant()).Append("person").ToArray();

    internal static StreamedTable? FindTable()
    {
        StreamedTable? found = null;
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.TryCast<StreamedTable>() is not { } table || table.m_columns is not { } columns ||
                columns.Count < Columns.Length) continue;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < columns.Count; i++)
                if (columns[i]?.ColumnID is { } id) ids.Add(id);
            if (!Columns.All(ids.Contains) || !NativeScreenSnapshot.IsForeground(table)) continue;
            if (found is not null) return null;
            found = table;
        }
        return found;
    }

    private sealed record Window(IntPtr Id, int Count, float Offset, float High, float Step,
        Dictionary<int, CoachAssignmentRowSnapshot> Rows, Dictionary<string, int> Stars);

    private static Window? ReadWindow()
    {
        var table = FindTable();
        if (table is null) return null;
        var rows = new Dictionary<int, CoachAssignmentRowSnapshot>();
        var stars = new Dictionary<string, int>(StringComparer.Ordinal);
        if (table.m_boundElements is { } bound)
        {
            var iterator = bound.GetEnumerator();
            while (iterator.MoveNext())
            {
                var (root, index) = (iterator.Current.Key, iterator.Current.Value);
                if (index < 0 || root?.panel is null || root.worldBound.width <= 0) continue;
                var row = ReadRow(root, stars);
                if (row is not null && !rows.TryAdd(index, row)) return null;
            }
        }
        var view = NativeClubAndTransfers.FindScrollableViewOnMainThread(table);
        var bar = view?.verticalScroller;
        return new(table.Pointer, table.ItemCount, bar?.value ?? 0, bar?.highValue ?? 0,
            Math.Max(1f, (view?.contentViewport.layout.height ?? 0) * .8f), rows, stars);
    }

    private static CoachAssignmentRowSnapshot? ReadRow(VisualElement root, Dictionary<string, int> stars)
    {
        var items = CollectFormEntries(root);
        var first = items.FindIndex(x => x.Path == "Person.Name");
        if (first < 0 || first + 1 >= items.Count || items[first + 1].Kind != "text") return null;
        var cells = new Dictionary<string, CoachAssignmentCellSnapshot>(StringComparer.OrdinalIgnoreCase);
        for (var i = first + 2; i + 1 < items.Count; i++)
        {
            if (items[i] is not { Kind: "checkbox", HeldAs: { } key } box ||
                items[i + 1] is not { Kind: "stars", RawValue: { } raw } rating) continue;
            var area = CoachAssignmentRules.Areas.FirstOrDefault(a => a.RecordName.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (area.Key is null || !cells.TryAdd(area.Key, new CoachAssignmentCellSnapshot
                {
                    AreaKey = area.Key, Assigned = box.Checked, Enabled = box.Enabled, Stars = rating.HalfStars / 2.0
                })) return null;
            stars[raw] = rating.HalfStars;
        }
        if (cells.Count != CoachAssignmentRules.Areas.Count) return null;
        return new CoachAssignmentRowSnapshot
        {
            Name = items[first].Text, Role = items[first + 1].Text,
            Areas = CoachAssignmentRules.Areas.Select(a => cells[a.Key]).ToList()
        };
    }

    private static bool Scroll(Window initial, float offset)
    {
        var table = FindTable();
        if (table is null || table.Pointer != initial.Id || table.ItemCount != initial.Count ||
            NativeClubAndTransfers.FindScrollableViewOnMainThread(table)?.verticalScroller is not { } bar) return false;
        bar.value = Math.Clamp(offset, bar.lowValue, bar.highValue);
        return true;
    }

    internal static async Task<CoachAssignmentsSnapshot> ReadAsync(CancellationToken ct, bool passive = false)
    {
        var initial = await MainThreadDispatcher.RunAsync(ReadWindow, ct);
        if (initial is null) return new() { Error = "FM27's Coach Assignments page is not open." };
        var incomplete = new CoachAssignmentsSnapshot
        {
            IsPageOpen = true,
            Error = $"Coach Assignments is open, but not all {initial.Count} coaches and nine areas could be verified."
        };
        var grid = new CoachAssignmentGrid(initial.Count);
        var stars = new Dictionary<string, int>(StringComparer.Ordinal);
        var moved = false;
        var page = initial;
        try
        {
            // A virtualized list can start midway down. Start at the top unless the whole
            // roster is already bound. A passive lookup must never move the viewport.
            if (!passive && initial.Offset > .1f && initial.Rows.Count < initial.Count)
            {
                moved = await MainThreadDispatcher.RunAsync(() => Scroll(initial, 0), ct);
                if (!moved) return incomplete;
                await Task.Delay(220, ct);
                page = await MainThreadDispatcher.RunAsync(ReadWindow, ct);
            }
            for (var i = 0; i < 28; i++)
            {
                if (page is null || page.Id != initial.Id || page.Count != initial.Count || !grid.TryMerge(page.Rows))
                    return incomplete;
                foreach (var (raw, rating) in page.Stars) stars[raw] = rating;
                if (grid.Complete)
                    return await MainThreadDispatcher.RunAsync(() => Summarize(initial, grid, stars) ?? incomplete, ct);
                if (passive || page.Offset >= page.High - .1f ||
                    !await MainThreadDispatcher.RunAsync(() => Scroll(initial, page.Offset + page.Step), ct)) break;
                moved = true;
                await Task.Delay(220, ct);
                page = await MainThreadDispatcher.RunAsync(ReadWindow, ct);
            }
            return incomplete;
        }
        finally
        {
            if (moved) await MainThreadDispatcher.RunAsync(() => Scroll(initial, initial.Offset), CancellationToken.None);
        }
    }

    private static CoachAssignmentsSnapshot? Summarize(Window initial, CoachAssignmentGrid grid,
        Dictionary<string, int> starsByUnmapped)
    {
        var table = FindTable();
        if (table is null || table.Pointer != initial.Id || table.ItemCount != initial.Count) return null;
        var coaches = grid.Rows.ToList();
        var elements = NativeUiTableHelper.AllElements();
        // Read the two actions without invoking either.
        var canAutoAssign = false;
        var canClearAll = false;
        foreach (var e in elements)
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var btn = e.TryCast<SIButton>();
            if (btn is null) continue;
            if (NativeUiTableHelper.ElementHasEvent(btn, "EventFmxAssistantAssignCoaches"))
            {
                if (btn.enabledInHierarchy) canAutoAssign = true;
            }
            if (NativeUiTableHelper.ElementHasEvent(btn, "EventFmxClearCoaches"))
            {
                if (btn.enabledInHierarchy) canClearAll = true;
            }
        }

        // Read area workload and lead coach ratings from CoachAssignments binding node.
        var workloadByRecord = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var leadByRecord = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, node) in BindingAccess.WalkTree(30000))
        {
            if (!string.Equals(node.Name, "CoachAssignments", StringComparison.Ordinal)) continue;
            if (node.Value?.Get()?.TryCast<DynamicReference>() is not { } record) continue;
            ReadCategoryNumbers(BindingAccess.TryGetDynamicProperty(record, "CoachWorkload")?.Get()?.TryCast<DynamicReference>(), workloadByRecord);
            ReadCategoryNumbers(BindingAccess.TryGetDynamicProperty(record, "LeadCoachRating")?.Get()?.TryCast<DynamicReference>(), leadByRecord);
            if (workloadByRecord.Count > 0) break;
        }

        var areas = CoachAssignmentRules.Areas.Select(def =>
        {
            int? wCode = workloadByRecord.TryGetValue(def.RecordName, out var wRaw) && int.TryParse(wRaw, out var wn) ? wn : null;
            var wWord = wCode switch
            {
                0 => "No load",
                1 => "Light",
                2 => "Average",
                3 => "Heavy",
                >= 4 => "Very heavy",
                _ => string.Empty
            };
            var halfStars = leadByRecord.TryGetValue(def.RecordName, out var leadRaw) &&
                            starsByUnmapped.TryGetValue(leadRaw, out var hs) ? hs : 0;
            return new CoachAreaSummarySnapshot
            {
                Key = def.Key,
                RecordName = def.RecordName,
                Label = def.Label,
                Workload = wWord,
                WorkloadCode = wCode,
                LeadStars = halfStars / 2.0
            };
        }).ToList();

        var page = new CoachAssignmentsSnapshot
        {
            Areas = areas,
            Coaches = coaches,
            CanAutoAssign = canAutoAssign,
            CanClearAll = canClearAll,
            IsPageOpen = true
        };
        return CoachAssignmentRules.IsReady(page) ? page : null;
    }

    private static void ReadCategoryNumbers(DynamicReference? record, Dictionary<string, string> target)
    {
        if (record is null) return;
        try
        {
            var keys = new Il2CppSystem.Collections.Generic.List<PropertyID>();
            record.GetProperties(keys);
            foreach (var key in keys)
            {
                var name = BindingAccess.PropertyNameOf(key);
                if (string.IsNullOrEmpty(name) || !name.EndsWith("Category", StringComparison.Ordinal)) continue;
                try
                {
                    var val = record[key.ID];
                    if (val is null || val.IsNull) continue;
                    if (val.Get()?.TryCast<DynamicReference>() is { } range)
                    {
                        var min = BindingAccess.TryGetDynamicProperty(range, "MinValue");
                        if (min is { IsNull: false }) target[name] = BindingAccess.FormatTypedValue(min);
                    }
                    else
                    {
                        target[name] = BindingAccess.FormatTypedValue(val);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private sealed record FormEntry(string Kind, string Text, string? Path, bool Checked, bool Enabled, string? HeldAs, string? RawValue, int HalfStars);

    private static List<FormEntry> CollectFormEntries(VisualElement root)
    {
        var items = new List<FormEntry>();
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            try
            {
                if (e.resolvedStyle.display == DisplayStyle.None || e.panel is null) continue;

                if (e.TryCast<SICheckBox>() is { } box)
                {
                    items.Add(new FormEntry("checkbox", string.Empty, null, box.value, e.enabledInHierarchy,
                        NativeUiTableHelper.HeldAsPropertyName(box.m_valueKey), null, 0));
                    continue;
                }

                if (e.TryCast<FMStarRatingTemp>() is { } stars)
                {
                    items.Add(new FormEntry("stars", string.Empty, null, false, true, null,
                        stars.m_unmappedMinValue.ToString(), (int)Math.Round((double)stars.m_minValue)));
                    continue;
                }

                if (e.TryCast<TextElement>() is { } t && e.worldBound.width > 0)
                {
                    var plain = NativeUiTableHelper.ReadPlainText(t);
                    if (plain.Length > 0)
                        items.Add(new FormEntry("text", plain, NativeUiTableHelper.TextBindingPath(t), false, true, null, null, 0));
                }

                var h = e.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--) stack.Push(h.ElementAt(i));
            }
            catch { }
        }
        return items;
    }
}
