using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class TacticSlotRules
{
    public static TacticSnapshot WithActiveSlot(TacticSnapshot tactic, int? slot)
    {
        if (slot is not (>= 1 and <= 3) || tactic.ActiveSlot == slot - 1) return tactic;
        var selected = tactic.TacticSlots.FirstOrDefault(s => s.Slot == slot && s.Valid);
        if (selected is null) return tactic;
        return tactic with
        {
            ActiveSlot = selected.Slot - 1,
            TacticName = selected.Name,
            TacticSlots = tactic.TacticSlots.Select(s => s with { Active = s.Slot == slot }).ToList()
        };
    }

    public static TacticSnapshot Resolve(TacticSnapshot tactic, int? nativeCount,
        IReadOnlyList<(string? Name, bool? Valid)> rows, IReadOnlyCollection<int> switchableSlots)
    {
        var slots = rows.Select((row, i) =>
        {
            var active = i == tactic.ActiveSlot;
            var name = string.IsNullOrWhiteSpace(row.Name) && active ? tactic.TacticName : row.Name;
            return new TacticSlotInfo
            {
                Slot = i + 1, Active = active, Name = name ?? string.Empty,
                Valid = row.Valid == true || !string.IsNullOrWhiteSpace(name) || switchableSlots.Contains(i + 1)
            };
        }).ToList();
        var occupied = slots.Count(slot => slot.Valid);
        // A missing binding does not prove a slot is empty. A complete native count can account for it.
        var flagsAgree = slots.All(slot => rows[slot.Slot - 1].Valid == slot.Valid);
        var countMatches = nativeCount == occupied &&
            (occupied > 0 || (flagsAgree && string.IsNullOrEmpty(tactic.TacticName)));
        var emptySlotsKnown = countMatches || (nativeCount == null && flagsAgree);
        for (var i = 0; i < slots.Count; i++)
        {
            if (!slots[i].Valid)
                slots[i] = slots[i] with { AvailabilityKnown = emptySlotsKnown };
        }
        return tactic with
        {
            TacticSlots = slots,
            TacticCount = Math.Max(nativeCount ?? 0, occupied),
            AvailableSlots = slots.Where(s => !string.IsNullOrWhiteSpace(s.Name)).ToDictionary(s => s.Slot, s => s.Name)
        };
    }
}
