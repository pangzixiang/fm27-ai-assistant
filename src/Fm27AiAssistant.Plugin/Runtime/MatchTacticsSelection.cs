using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class MatchTacticsSelection
{
    internal sealed record Starter(string Name, bool Injured, SIDropdown Menu, int Row);

    internal static List<Starter> ReadStarters()
    {
        var result = new List<Starter>();
        if (!GameMatchPlayback.IsInTacticalChanges(GameMatchPlayback.GetActiveUi())) return result;

        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.TryCast<StreamedTable>() is not { } table || !NativeUiTableHelper.IsShown(table) ||
                table.m_columns is not { } columns) continue;
            var names = -1;
            var status = -1;
            var roles = -1;
            for (var i = 0; i < columns.Count; i++)
            {
                switch (columns[i]?.ColumnID)
                {
                    case "name": names = i; break;
                    case "inf": status = i; break;
                    case "ip-role": roles = i; break;
                }
            }
            if (names < 0 || status < 0 || roles < 0) continue;
            if (table.m_boundElements is not { } mounted) continue;
            var rows = mounted.GetEnumerator();
            while (rows.MoveNext())
            {
                var row = rows.Current.Key;
                VisualElement? Cell(int column)
                {
                    var cells = columns[column].Cells;
                    for (var i = 0; i < cells.Count; i++)
                        if (cells[i] is { } cell && row.Contains(cell)) return cell;
                    return null;
                }
                // Substitute rows lack a playing role. The view can be sorted, so its row
                // number alone must never authorize replacing a player.
                if (Cell(roles) is not { } role || NativeGameFlow.ReadButtonText(role).Length == 0 ||
                    Cell(names) is not { } nameCell || nameCell.Q<SIDropdown>() is not { enabledInHierarchy: true } menu ||
                    !NativeUiTableHelper.IsShown(menu)) continue;
                string? name = null;
                foreach (var elementName in nameCell.Query<TextElement>(null, (string?)null).ToList())
                {
                    var label = NativeUiTableHelper.ReadPlainText(elementName);
                    if (label.Length == 0 || int.TryParse(label, out _)) continue;
                    name = label;
                    break;
                }
                if (name is null) continue;
                var badge = Cell(status)?.Q<SIButton>("pc-status-button");
                var injured = badge is not null && NativeUiTableHelper.IsShown(badge) &&
                    NativeGameFlow.ReadButtonText(badge) is "受伤" or "受傷" or "Injured" or "Inj";
                result.Add(new Starter(name, injured, menu, rows.Current.Value));
            }
        }
        return result;
    }

    internal static void AddMissingInjuries(List<LiveMatchInjuredPlayerSnapshot> injuries,
        List<PlayerSnapshot> squad, IReadOnlyList<TacticSlotSnapshot> slots, IReadOnlyList<PlayerSnapshot> live,
        IReadOnlyList<string> sentOff)
    {
        foreach (var row in ReadStarters().Where(row => row.Injured))
        {
            var candidates = squad.Where(player => player.Name == row.Name).Take(2).ToList();
            if (candidates.Count != 1) continue;
            var player = candidates[0];
            var slot = slots.FirstOrDefault(s => s.PlayerId == player.PlayerId && s.SlotIndex is >= 0 and < 11);
            if (slot is null || player.HasRedCard || sentOff.Contains(player.Name) ||
                live.Any(p => p.PlayerId == player.PlayerId) || injuries.Any(p => p.PlayerId == player.PlayerId)) continue;
            injuries.Add(new LiveMatchInjuredPlayerSnapshot
            {
                PlayerId = player.PlayerId, Name = player.Name, Position = slot.PositionLabel,
                SlotIndex = slot.SlotIndex, MustSubOff = true, Severity = MatchInjuryRules.SeverityMajor,
                Source = MatchInjuryRules.TacticsTableSource
            });
        }
    }

    internal static bool SelectBenchPlayer(SIDropdown menu, string name)
    {
        if (menu.panel is null || menu.m_streamedDropdownList is not { } list ||
            menu.m_choices is not { Count: > 0 } choices || menu.SelectionEvents is not { Count: > 0 } events ||
            BindingAccess.UiEvents is not { } queue) return false;
        if (list.m_boundElements is not { } mounted) return false;
        var rows = mounted.GetEnumerator();
        while (rows.MoveNext())
        {
            var row = rows.Current.Key;
            var i = rows.Current.Value;
            if (i < 0 || i >= choices.Count) continue;
            if (row is null || !row.enabledInHierarchy || !menu.PopupContains(row) ||
                row.Q<TextElement>("playertext") is not { } label || !NativeUiTableHelper.IsShown(label) ||
                NativeUiTableHelper.ReadPlainText(label) != name ||
                row.Q<TextElement>("Sub") is not { } sub || !NativeUiTableHelper.IsShown(sub)) continue;

            menu.OnSelectionChangedInternal(i);
            queue.QueueEvents(events);
            menu.CloseSelfAndAllChildren();
            return true;
        }
        return false;
    }
}
