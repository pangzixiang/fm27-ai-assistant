using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class MatchTacticsSelection
{
    internal sealed record Starter(string Name, bool Injured, SIDropdown Menu, int Row, SIDropdown? IpRole, SIDropdown? OopRole, string IpText, string OopText);

    internal static List<Starter> ReadStarters()
    {
        var result = new List<Starter>();
        if (!GameMatchPlayback.IsInMatchTacticsOverlayOpen()) return result;

        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.TryCast<StreamedTable>() is not { } table || !NativeUiTableHelper.IsShown(table) ||
                table.m_columns is not { } columns) continue;
            var names = -1;
            var status = -1;
            var roles = -1;
            var oopRoles = -1;
            for (var i = 0; i < columns.Count; i++)
            {
                switch (columns[i]?.ColumnID)
                {
                    case "name": names = i; break;
                    case "inf": status = i; break;
                    case "ip-role": roles = i; break;
                    case "oop-role": oopRoles = i; break;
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
                var oopCell = oopRoles >= 0 ? Cell(oopRoles) : null;
                result.Add(new Starter(name, injured, menu, rows.Current.Value, role.Q<SIDropdown>(),
                    oopCell?.Q<SIDropdown>(), NativeGameFlow.ReadButtonText(role),
                    oopCell is null ? "" : NativeGameFlow.ReadButtonText(oopCell)));
            }
        }
        return result;
    }

    internal static TacticSnapshot WithVisibleMatchRoles(TacticSnapshot tactic)
    {
        var byName = ReadStarters().GroupBy(row => row.Name)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());
        if (byName.Count == 0) return tactic;
        return tactic with
        {
            Starters = tactic.Starters.Select(slot =>
                slot.PlayerName is not null && byName.TryGetValue(slot.PlayerName, out var row) ? slot with
                {
                    InPossessionRole = row.IpText.Length > 0 ? row.IpText : slot.InPossessionRole,
                    OutOfPossessionRole = row.OopText.Length > 0 ? row.OopText : slot.OutOfPossessionRole
                } : slot).ToList()
        };
    }

    internal static void AddMissingInjuries(List<LiveMatchInjuredPlayerSnapshot> injuries,
        List<PlayerSnapshot> squad, IReadOnlyList<TacticSlotSnapshot> slots, IReadOnlyList<PlayerSnapshot> live,
        IReadOnlyList<string> sentOff, IReadOnlyDictionary<int, string> frameSeverities)
    {
        var rows = ReadStarters();
        var mapped = rows.Select(row => (Row: row, Player: MatchInjuryRules.TacticsRowPlayer(row.Name, squad))).ToList();
        var vacancy = MatchInjuryRules.FindVacantTacticsSlot(
            mapped.Select(x => (x.Row.Row, x.Player?.Name ?? x.Row.Name)).ToList(), slots, live);
        foreach (var (row, player) in mapped)
        {
            if (player is null || live.Any(p => p.PlayerId == player.PlayerId) ||
                mapped.Count(x => x.Player?.PlayerId == player.PlayerId) != 1) continue;
            var ip = row.IpRole is null ? null : GameStateReader.ReadRoleContext(row.IpRole);
            var oop = row.OopRole is null ? null : GameStateReader.ReadRoleContext(row.OopRole);
            if (ip is { InPossession: false } || oop is { InPossession: true } ||
                (ip.HasValue && oop.HasValue && ip.Value.Slot != oop.Value.Slot)) continue;
            int? slot = ip?.Slot ?? oop?.Slot ?? (row.Row == vacancy ? vacancy : null);
            var injury = MatchInjuryRules.MissingTacticsStarter(row.Name, row.Injured, squad, slots, live,
                sentOff, frameSeverities, slot);
            if (injury is not null && injuries.All(p => p.PlayerId != injury.PlayerId)) injuries.Add(injury);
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
