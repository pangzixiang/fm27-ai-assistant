using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeIgeController
{
    private static string FieldLabel(VisualElement element)
    {
        if (element.TryCast<SIDropdown>() is not null && NativeUiTableHelper.HasAncestorNamed(element, "QuickActionsFrame"))
            return NativeGameFlow.ReadButtonText(element);
        // NameText and the input sit in different branches of the same field.
        // The immediate parent often contains only the current value.
        for (var e = element.parent; e is not null; e = e.parent)
        {
            if (e.name == "IGEGenericCard") break;
            if (e.name is not { } name || !name.StartsWith("IGE", StringComparison.Ordinal) ||
                !name.EndsWith("Field", StringComparison.Ordinal)) continue;
            var title = NativeUiTableHelper.FindDescendantNamed(e, "NameText", 6);
            return title is null ? "" : NativeGameFlow.ReadButtonText(title).Trim();
        }
        return "";
    }

    private static (int? Min, int? Max) Bounds(VisualElement el)
    {
        for (var row = el.parent; row is not null; row = row.parent)
        {
            if (row.name == "IGEGenericCard") break;
            if (row.name != "IGEIntegerField") continue;
            string? hint = null;
            WalkSubtree(row, e =>
            {
                if (e.TryCast<TextElement>() is { } text && NativeUiTableHelper.IsShown(e))
                    hint = NativeUiTableHelper.ReadPlainText(text);
            });
            return IgeFieldRules.Limits(hint, NativeUiTableHelper.HasAncestorNamed(el, "ReputationElement"),
                NativeUiTableHelper.HasAncestorNamed(el, "DynamicFieldDynamicAttributesItem"));
        }
        return default;
    }

    private static (SIButton Button, string Label, bool Checked)? ActionCheckbox(VisualElement action)
    {
        if (string.IsNullOrEmpty(action.name) || action.TryCast<FM.UI.FMActionButton>() is null || FindEnabledIgeActionButton(action) is not { } button ||
            NativeUiTableHelper.FindDescendantNamed(button, "SpeakToActionTicked", 14) is not { } tick ||
            !NativeUiTableHelper.IsShown(tick) || !tick.ClassListContains("inputs-switch-checkbox-default-switch-false--icon-none"))
            return null;
        return (button, NativeGameFlow.ReadButtonText(button), tick.ClassListContains("ui-concepts-tick_small"));
    }

    private static string EditingName(VisualElement root, out string kind)
    {
        foreach (var (id, type) in new[] { ("EditingPersonName", "staff"), ("EditingPlayerName", "player"), ("EditingClubName", "club") })
        {
            var title = NativeUiTableHelper.FindDescendantNamed(root, id, 40);
            if (title?.TryCast<TextElement>() is not { } label || !NativeUiTableHelper.IsShown(label)) continue;
            var text = NativeUiTableHelper.ReadPlainText(label);
            if (string.IsNullOrWhiteSpace(text)) continue;
            kind = type;
            return text;
        }
        kind = "";
        return "";
    }

    private static bool MatchesPanel(string type, string? name = null, int? expectedId = null)
    {
        if (FindIgePanelRootOnMainThread() is not { } root) return false;
        var title = EditingName(root, out var actual);
        if (expectedId is { } id)
        {
            var bound = false;
            if (actual == "player" ? ReadIgePlayerIdOnMainThread() != id :
                !int.TryParse(BindingAccess.TryReadOrBindString("IGE.IGEObject.UniqueId", ref bound), out var current) || current != id)
                return false;
        }
        return title.Length > 0 && (type == "current" || type == actual) &&
            (string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), title, StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> SelectedTabs(VisualElement root)
    {
        var active = new List<string>();
        WalkSubtree(root, e =>
        {
            if (e.name != "TabButtons" || !NativeUiTableHelper.IsShown(e) || e.TryCast<ButtonGroup>() is not { } group) return;
            var index = group.GetSelectedIndex();
            var slots = group.m_slots;
            if (slots is not null && index >= 0 && index < slots.Count &&
                slots[index]?.TryCast<SIButton>() is { } button && NativeUiTableHelper.IsShown(button))
                active.Add(NativeGameFlow.ReadButtonText(button));
        });
        return active;
    }

    private static async Task<bool> SelectTabAsync(string label, CancellationToken ct)
    {
        async Task<bool> Select(string name)
        {
            if (await MainThreadDispatcher.RunAsync(() => FindIgePanelRootOnMainThread() is { } root &&
                SelectedTabs(root).Contains(name, StringComparer.OrdinalIgnoreCase), ct)) return true;
            if (!await MainThreadDispatcher.RunAsync(() => TryClickIgeTabOrButtonOnMainThread(name), ct)) return false;
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(i == 0 ? 350 : 120, ct);
                if (await MainThreadDispatcher.RunAsync(() => FindIgePanelRootOnMainThread() is { } root &&
                    SelectedTabs(root).Contains(name, StringComparer.OrdinalIgnoreCase), ct)) return true;
            }
            return false;
        }

        if (label == "隐藏属性" && GameStateReader.IsEnglishGame) label = "Hidden Attributes";
        // A newly opened panel can expose the title a few frames before the nested tab strip.
        // Navigation may be retried. No field operation is repeated.
        if (await Select(label)) return true;
        var parents = label switch
        {
            "隐藏属性" or "关键属性" or "职员职位" or "位置" or "个人习惯" or "身体" or "培养于" or "禁赛"
                or "Hidden Attributes" or "Key Attributes" or "Staff Roles" or "Positions" or "Physical" or "Bans"
                => new[] { "职员属性", "球员属性", "Staff Attributes", "Player Attributes", "Attributes" },
            "财政" or "设施" or "关系" or "转会条款" or "Finances" or "Facilities" => new[] { "俱乐部详情", "Club Details" },
            "一般" or "奖金" or "解约条款" or "工资" or "附加条款" or "General" or "Bonuses" or "Wages"
                => new[] { "合同", "Contract" },
            _ => Array.Empty<string>()
        };
        foreach (var parent in parents)
            if (await Select(parent)) break;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await Task.Delay(200, ct);
            if (await Select(label)) return true;
        }
        return false;
    }

    // Generic details (including the bottom of Facilities) use virtualized rows.
    // Always reacquire the panel, scroller and controls on the main thread.
    private static Scroller? FieldsScroll()
    {
        var root = FindIgePanelRootOnMainThread();
        if (root is null) return null;
        Scroller? result = null;
        WalkSubtree(root, e =>
        {
            if (result is null && e.TryCast<ScrollView>() is { } view && NativeUiTableHelper.IsShown(view) &&
                NativeUiTableHelper.HasAncestorNamed(view, "FieldsStreamedObjectList", 4) &&
                view.verticalScroller is { highValue: > 5 } bar) result = bar;
        });
        return result;
    }

    private static async Task<IgePanelStateSnapshot> ReadPagesAsync(IgePanelStateSnapshot page, CancellationToken ct)
    {
        var scroll = await MainThreadDispatcher.RunAsync(() => FieldsScroll() is { } bar
            ? (bar.Pointer, bar.value, bar.highValue) : default, ct);
        if (scroll.Pointer == IntPtr.Zero) return page;
        var fields = page.Fields.ToList();
        bool Move(float y)
        {
            var bar = FieldsScroll();
            if (bar is null || bar.Pointer != scroll.Pointer) return false;
            bar.value = Math.Clamp(y, bar.lowValue, bar.highValue);
            return true;
        }
        try
        {
            for (var i = 0; i <= 8; i++)
            {
                var y = Math.Min(scroll.highValue, i * 400f);
                if (Math.Abs(scroll.value - y) > 1)
                {
                    if (!await MainThreadDispatcher.RunAsync(() => Move(y), ct)) break;
                    await Task.Delay(200, ct);
                    var next = await MainThreadDispatcher.RunAsync(() => ReadCurrentIgePanelOnMainThread(page.TargetType), ct);
                    if (next.TargetTitle != page.TargetTitle || !next.ActiveTabs.SequenceEqual(page.ActiveTabs))
                        return page with { Fields = new(), Actions = new(), Note = "IGE page changed. Read again." };
                    var known = fields.Select(f => (f.Label, f.Kind)).ToHashSet();
                    fields.AddRange(next.Fields.Where(f => !known.Contains((f.Label, f.Kind))));
                }
                if (y >= scroll.highValue) break;
            }
        }
        finally
        {
            await MainThreadDispatcher.RunAsync(() => Move(scroll.value), CancellationToken.None);
            await Task.Delay(150, ct);
        }
        return page with { Fields = fields };
    }

    private static async Task LocateFieldAsync(string target, string op, string label, string alias, CancellationToken ct)
    {
        for (int i = 0; i <= 9; i++)
        {
            var next = await MainThreadDispatcher.RunAsync(() =>
            {
                if (FieldsScroll() is not { } scroll) return false;
                var page = ReadCurrentIgePanelOnMainThread(target);
                if (page.Fields.Any(f => IgeFieldRules.Matches(op, f.Kind) &&
                    (f.Label.Equals(label, StringComparison.OrdinalIgnoreCase) || f.Label.Equals(alias, StringComparison.OrdinalIgnoreCase)))) return false;
                if (i > 0 && scroll.value >= scroll.highValue - .5f) return false;
                scroll.value = Math.Min(i * 400f, scroll.highValue);
                return true;
            }, ct);
            if (!next) return;
            await Task.Delay(200, ct);
        }
    }
}
