using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Reads the set-piece routine shown on FM27's Set Pieces page. FM27 keeps the routine beside the
/// page's duty lists rather than in a global binding, so this needs the page (or the in-match
/// tactics panel) to be open. Read the active kind from FM, independently of the request.
/// </summary>
internal static class NativeSetPieceReader
{
    private const string DeliveryEvent = "SetPieceRoutineDeliverySelect";
    private const string StrategyEvent = "SetPieceStrategyConfirmed";
    private const string DutyEvent = "EventFmxSetPieceInstrChanged";
    private const string SecondaryEvent = "EventFmxSetPieceSecondaryInstrChanged";
    private const string SetPiecesPageGuid = "f222c8c1e9d78bd4e88e70cc14affc4d";

    public static SetPieceOverviewSnapshot Read(out bool newlyBound) => Read(null, out newlyBound);

    public static SetPieceOverviewSnapshot Read(string? kind, out bool newlyBound)
    {
        newlyBound = false;
        if (GameActionExecutor.IsSetPieceCreatorVisible())
            return new SetPieceOverviewSnapshot { NeedsSetup = true, NavigationHint = "Use propose_setup_wizard with target=set_pieces." };

        var activeKind = NativeScreenNavigation.ActiveSetPieceKind();
        if (!string.IsNullOrWhiteSpace(kind) && kind is not ("all" or "current") &&
            !string.Equals(kind, activeKind, StringComparison.OrdinalIgnoreCase))
        {
            var hint = $"Use navigate_to_screen(screen=set_pieces, kind={kind}) and read the routine again.";
            return new SetPieceOverviewSnapshot { Error = $"Active kind: {activeKind ?? "unknown"}. {hint}", NavigationHint = hint };
        }

        var deliveryButtons = GameActionExecutor.VisibleElements<SIButton>()
            .Where(b => HasEvent(b, DeliveryEvent))
            .Where(b => !string.IsNullOrWhiteSpace(GameActionExecutor.ReadVisualElementLabel(b)))
            .ToList();
        var strategyButtons = GameActionExecutor.VisibleElements<SIButton>()
            .Where(b => HasEvent(b, StrategyEvent))
            .Where(b => !string.IsNullOrWhiteSpace(GameActionExecutor.ReadVisualElementLabel(b)))
            .ToList();
        var strategyDropdowns = GameActionExecutor.VisibleElements<SIDropdown>()
            .Where(d => HasEvent(d, StrategyEvent) && d.m_choices is { Count: > 0 })
            .ToList();
        var dutyDropdowns = GameActionExecutor.VisibleElements<SIDropdown>()
            .Where(d => (HasEvent(d, DutyEvent) || HasEvent(d, SecondaryEvent)) && d.m_choices is { Count: > 0 })
            .ToList();

        var duties = new List<SetPieceDutySnapshot>();
        foreach (var dropdown in dutyDropdowns)
        {
            var place = RowLabel(dropdown);
            var task = CurrentChoice(dropdown);
            var choices = Choices(dropdown);
            if (choices.Count == 0) continue;
            if (duties.Any(d => d.Place.Equals(place, StringComparison.OrdinalIgnoreCase))) continue;
            duties.Add(new SetPieceDutySnapshot
            {
                Place = string.IsNullOrWhiteSpace(place) ? $"Row{duties.Count + 1}" : place,
                Task = task,
                Choices = choices
            });
        }

        var routines = new List<SetPieceRoutineSnapshot>();
        if (deliveryButtons.Count > 0 || strategyButtons.Count > 0 || strategyDropdowns.Count > 0 || duties.Count > 0)
        {
            var aimDropdown = strategyDropdowns.FirstOrDefault();
            routines.Add(new SetPieceRoutineSnapshot
            {
                Kind = activeKind ?? "current",
                Delivery = SelectedButtonLabel(deliveryButtons),
                Aim = aimDropdown is null ? SelectedButtonLabel(strategyButtons) : ReadAim(aimDropdown),
                AimChoices = strategyButtons.Count > 0
                    ? strategyButtons.Select(GameActionExecutor.ReadVisualElementLabel).Where(s => s.Length > 0).ToList()
                    : aimDropdown is null ? new List<string>() : Choices(aimDropdown),
                Taker = ReadTaker(),
                Duties = duties
            });
        }

        return new SetPieceOverviewSnapshot
        {
            Routines = routines,
            NavigationHint = routines.Count == 0
                ? $"Open FM27's Set Pieces page ({SetPiecesPageGuid}) and select the {(kind ?? "wanted")} routine, then retry."
                : null,
            Error = routines.Count == 0 ? "The Set Pieces page did not expose its routine controls." : null
        };
    }

    // The selector's local index may change before the game has accepted the routine.
    internal static string? ReadAim(SIDropdown dropdown)
    {
        var key = dropdown.m_selectionValueBindingKey;
        var path = BindingAccess.Bindings?.GetPathDebug(ref key)?.TrimStart('.');
        const string suffix = ".setpiecestrategyrecord";
        if (path?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) != true)
            return GameActionExecutor.ExtractChoiceText(dropdown.SelectedValue);
        var value = BindingAccess.TryGetValue(path[..^suffix.Length] + ".routine.SetPieceStrategyDropdownValue");
        return value is null ? null : GameActionExecutor.ExtractChoiceText(value);
    }

    public static bool EnsurePageOpen()
    {
        if (GameActionExecutor.VisibleElements<SIButton>().Any(b => HasEvent(b, DeliveryEvent) || HasEvent(b, StrategyEvent)) ||
            GameActionExecutor.VisibleElements<SIDropdown>().Any(d => HasEvent(d, DutyEvent) || HasEvent(d, StrategyEvent)))
            return true;
        return GameActionExecutor.TryOpenNavPageByGuid(SetPiecesPageGuid);
    }

    public static bool HasEvent(VisualElement element, string eventId)
    {
        try
        {
            SI.Bindable.EventList? events = element.TryCast<SIButton>()?.Events ?? element.TryCast<SIDropdown>()?.SelectionEvents;
            if (events is null || events.Count == 0) return false;
            for (var i = 0; i < events.Events.Length; i++)
                if (events.Events[i] is { } context &&
                    GameActionExecutor.ReadEventContextId(context) is { } id &&
                    (id.Equals(eventId, StringComparison.OrdinalIgnoreCase) ||
                     id.Equals("EventFmx" + eventId, StringComparison.OrdinalIgnoreCase)))
                    return true;
        }
        catch { }
        return false;
    }

    public static List<string> Choices(SIDropdown dropdown)
    {
        var choices = new List<string>();
        if (dropdown.m_choices is not { } rows) return choices;
        for (var i = 0; i < rows.Count; i++)
        {
            var text = GameActionExecutor.ExtractChoiceText(rows[i]);
            if (!string.IsNullOrWhiteSpace(text)) choices.Add(text);
        }
        return choices;
    }

    public static string CurrentChoice(SIDropdown dropdown)
    {
        try
        {
            var index = dropdown.SelectedIndex;
            if (dropdown.m_choices is { } rows && index >= 0 && index < rows.Count)
                return GameActionExecutor.ExtractChoiceText(rows[index]);
            return GameActionExecutor.ExtractChoiceText(dropdown.SelectedValue);
        }
        catch { return string.Empty; }
    }

    public static string RowLabel(VisualElement element)
    {
        for (var parent = element.parent; parent is not null; parent = parent.parent)
        {
            var label = GameActionExecutor.ReadVisualElementLabel(parent);
            if (!string.IsNullOrWhiteSpace(label)) return label.Trim();
        }
        return string.Empty;
    }

    private static string? SelectedButtonLabel(List<SIButton> buttons)
    {
        if (buttons.Count == 0) return null;
        try
        {
            if (buttons[0].m_group?.TryCast<ButtonGroup>() is { } group &&
                group.m_selected >= 0 && group.m_selected < buttons.Count)
                return GameActionExecutor.ReadVisualElementLabel(buttons[group.m_selected]);
        }
        catch { }
        return null;
    }

    private static string? ReadTaker()
    {
        foreach (var path in new[] { "routine.SetPieceTaker.Name", "SetPieceRoutine.SetPieceTaker.Name" })
        {
            var value = BindingAccess.TryReadString(path);
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return null;
    }
}
