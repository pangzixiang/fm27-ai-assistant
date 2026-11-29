using System.Globalization;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using TypedValue = SI.Core.TypedValue;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class NativeTrainingCalendar
{
    private const string Calendar = "Human.TrainingCalendar";
    private const string TrainingEvent = "1000";
    private const string MatchEvent = "1001";
    private static readonly string[] DayNames =
    {
        "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"
    };

    internal sealed record NativeSlot(TrainingSessionSlot Slot, TypedValue Date, int? SessionType);

    internal static List<TrainingSessionSlot> Read(string date, ref bool newlyBound) =>
        ReadNative(date, ref newlyBound).Select(item => item.Slot).ToList();

    internal static List<NativeSlot> ReadNative(string date, ref bool newlyBound)
    {
        var sessions = new List<NativeSlot>();
        if (!DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var today))
        {
            return sessions;
        }

        var scope = $"fm27ai.g{GameStateReader.PullGen}.trainingCalendar";
        var source = BindingAccess.TryGetOrBindValue(Calendar, ref newlyBound);
        var gameDate = BindingAccess.TryGetValue("game.CurrentGameDate");
        var gameDay = BindingAccess.TryGetValue("game.CurrentGameDay");
        var nativeDate = BindingAccess.ParsePackedDate(BindingAccess.FormatTypedValue(gameDate))?.Day == today
            ? gameDate
            : gameDay;
        if (BindingAccess.ParsePackedDate(BindingAccess.FormatTypedValue(nativeDate))?.Day != today ||
            !SetContext($"{scope}.Date", nativeDate, ref newlyBound) ||
            !SetContext($"{scope}.Calendar", source, ref newlyBound))
        {
            return sessions;
        }

        var weeks = BindingAccess.TryGetValueList(
            BindingAccess.TryGetOrBindValue($"{scope}.Calendar.WeeksOverview", ref newlyBound));
        if (weeks is null)
        {
            return sessions;
        }

        for (var i = 0; i < weeks.Count; i++)
        {
            var week = weeks[i]?.Get()?.TryCast<DynamicReference>();
            if (week is null) continue;
            foreach (var name in DayNames)
            {
                var day = BindingAccess.TryGetDynamicProperty(week, name)?.Get()?.TryCast<DynamicReference>();
                if (day is null) continue;
                var dateValue = BindingAccess.TryGetDynamicProperty(day, "Date");
                if (dateValue is null) continue;
                var parsed = BindingAccess.ParsePackedDate(BindingAccess.FormatTypedValue(dateValue))?.Day;
                if (parsed is not { } dayDate || dayDate < today || dayDate >= today.AddDays(7)) continue;
                ReadDay(day, dayDate, dateValue, sessions);
            }
        }

        return sessions.DistinctBy(item => (item.Slot.Date, item.Slot.SlotIndex))
            .OrderBy(item => item.Slot.Date, StringComparer.Ordinal).ThenBy(item => item.Slot.SlotIndex).ToList();
    }

    private static bool SetContext(string path, TypedValue? value, ref bool newlyBound)
    {
        if (value is null || value.IsNull) return false;
        var current = BindingAccess.TryGetValue(path);
        if (current?.Pointer == value.Pointer) return true;
        if (!BindingAccess.TrySetNode(path, value)) return false;
        newlyBound = true;
        return true;
    }

    private static void ReadDay(DynamicReference day, DateTime date, TypedValue nativeDate, List<NativeSlot> sessions)
    {
        var events = BindingAccess.TryGetValueList(BindingAccess.TryGetDynamicProperty(day, "Events"));
        if (events is null) return;

        var dateText = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var occupied = new HashSet<int>();
        Dictionary<string, string>? fixture = null;
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i]?.Get()?.TryCast<DynamicReference>() is not { } entry) continue;
            var fields = BindingAccess.ReadDynamicRecordFields(entry);
            if (fields.GetValueOrDefault("EventType") == MatchEvent)
            {
                fixture ??= fields;
                continue;
            }
            if (fields.GetValueOrDefault("EventType") != TrainingEvent ||
                !int.TryParse(fields.GetValueOrDefault("SessionIndex"), out var index) ||
                index is < 0 or > 2 || !occupied.Add(index))
            {
                continue;
            }

            var label = fields.GetValueOrDefault("SessionName", string.Empty);
            if (string.IsNullOrWhiteSpace(label)) continue;
            var type = fields.GetValueOrDefault("SessionType");
            var recovery = type == "300" || label.Contains("恢复", StringComparison.Ordinal) ||
                label.Contains("休息", StringComparison.Ordinal) || label.Contains("Recovery", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Rest", StringComparison.OrdinalIgnoreCase);
            var slot = new TrainingSessionSlot
            {
                Date = dateText,
                DayOfWeek = date.DayOfWeek.ToString(),
                SlotIndex = index,
                SessionName = label,
                IsRecoverySlot = recovery,
                IsLocked = type == "402" || recovery || !bool.TryParse(fields.GetValueOrDefault("CanEdit"), out var editable) || !editable
            };
            sessions.Add(new NativeSlot(slot, nativeDate, int.TryParse(type, out var typeId) ? typeId : null));
        }

        if (fixture is not null)
        {
            var unoccupied = Enumerable.Range(0, 3).Where(index => !occupied.Contains(index)).ToArray();
            var slot = new TrainingSessionSlot
            {
                Date = dateText,
                DayOfWeek = date.DayOfWeek.ToString(),
                SlotIndex = unoccupied.Length == 1 ? unoccupied[0] : -1,
                SessionName = fixture.GetValueOrDefault("FixtureName") ??
                    (GameStateReader.IsEnglishGame ? "Match" : "比赛"),
                IsMatchSlot = true,
                IsLocked = true
            };
            sessions.Add(new NativeSlot(slot, nativeDate, null));
        }
    }
}
