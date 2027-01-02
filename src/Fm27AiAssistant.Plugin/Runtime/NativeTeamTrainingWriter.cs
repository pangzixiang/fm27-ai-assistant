using System.Globalization;
using FM.GamePlugin;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Interop;
using TypedValue = SI.Core.TypedValue;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class NativeTeamTrainingWriter
{
    private const string CalendarPath = "Human.TrainingCalendar";
    private const string SelectionPath = CalendarPath + ".TrainingEditSelection";
    private const int SettleDelayMs = 350;

    public static async Task<GameActionApplyResult?> TryExecuteAsync(
        ActionStep step, GameSnapshot snapshot, CancellationToken cancellationToken)
    {
        // This event payload was verified against FM27 27.1.1. Other builds can use the
        // visible native editor until the off-screen event is verified there.
        if (!string.Equals(snapshot.Save.GameVersion, "27.1.1.2511875", StringComparison.Ordinal))
            return null;

        var wanted = step.Parameters.GetValueOrDefault("sessionName", string.Empty);
        if (!int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var slotIndex) ||
            slotIndex is < 0 or > 2 ||
            !System.DateTime.TryParseExact(step.Parameters.GetValueOrDefault("date"), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
            string.IsNullOrWhiteSpace(wanted))
        {
            return null;
        }

        var dateText = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var dayIndex = ((int)date.DayOfWeek + 6) % 7;
        var picked = await ResolveSessionAsync(wanted, cancellationToken);
        if (picked is null) return null;

        var begin = await MainThreadDispatcher.RunAsync(() =>
        {
            var current = GameStateReader.CaptureLightHeaderOnMainThread();
            if (!SameContext(snapshot, current) || GameActionExecutor.HasVisibleTrainingEditor())
                return (Before: (string?)null, Started: false, Stale: true);

            var bound = false;
            var currentSlot = FindSlot(current, dateText, slotIndex);
            if (currentSlot is null || currentSlot.Slot.IsLocked || currentSlot.SessionType is not { } previousType)
                return (Before: (string?)null, Started: false, Stale: true);

            var before = currentSlot.Slot.SessionName;
            if (!string.IsNullOrWhiteSpace(step.Diff.Before) &&
                !string.Equals(step.Diff.Before, before, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(wanted, before, StringComparison.OrdinalIgnoreCase))
            {
                return (Before: (string?)before, Started: false, Stale: true);
            }
            if (previousType == picked)
                return (Before: (string?)before, Started: false, Stale: false);

            // These are the payloads emitted by the training calendar card, its session
            // picker, and the confirm button. The short-lived edit is scoped by the card's Date.
            var selection = MakeRecord(("Date", currentSlot.Date), ("SessionIndex", TypedValue.Create(slotIndex)),
                ("SessionType", TypedValue.Create(previousType)));
            if (selection is null || !Send(InteropEventIDs.EventFmxBeginTrainingWeekEditFromCard, selection, ref bound))
                return (Before: (string?)before, Started: false, Stale: false);

            Send(InteropEventIDs.EventFmxSelectTrainingSession, selection, ref bound);
            return (Before: (string?)before, Started: true, Stale: false);
        }, cancellationToken);

        if (begin.Stale) return Result(VerificationStatus.Stale, "日期、课次或存档状态已变化。", begin.Before);
        if (!begin.Started)
            return string.Equals(begin.Before, wanted, StringComparison.OrdinalIgnoreCase)
                ? ExistingSettings.Session(dateText, slotIndex, begin.Before!)
                : null;

        var submitted = false;
        try
        {
            await Task.Delay(SettleDelayMs, cancellationToken);
            var prepared = await MainThreadDispatcher.RunAsync(() =>
            {
                var bound = false;
                if (!SameContext(snapshot, GameStateReader.CaptureLightHeaderOnMainThread()) ||
                    GameActionExecutor.HasVisibleTrainingEditor() || ReadSelection(ref bound) != (dayIndex, slotIndex)) return false;

                var change = MakeRecord(("SessionType", TypedValue.Create(picked.Value)));
                return change is not null && Send(InteropEventIDs.EventFmxConfirmTrainingSessionFromCard, change, ref bound);
            }, cancellationToken);
            if (!prepared) return Result(VerificationStatus.Failed, "FM27 未打开该课次的原生编辑会话。", begin.Before);

            await Task.Delay(SettleDelayMs, cancellationToken);
            submitted = await MainThreadDispatcher.RunAsync(() =>
            {
                var bound = false;
                return SameContext(snapshot, GameStateReader.CaptureLightHeaderOnMainThread()) &&
                    !GameActionExecutor.HasVisibleTrainingEditor() && ReadSelection(ref bound) == (dayIndex, slotIndex) &&
                    Send(InteropEventIDs.EventFmxCommitTrainingWeekFromCard, null, ref bound);
            }, cancellationToken);
            if (!submitted) return Result(VerificationStatus.Failed, "FM27 的训练编辑会话在提交前已变化。", begin.Before);

            NativeTrainingCalendar.NativeSlot? observed = null;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                await Task.Delay(SettleDelayMs);
                observed = await MainThreadDispatcher.RunAsync(() =>
                {
                    var current = GameStateReader.CaptureLightHeaderOnMainThread();
                    return SameContext(snapshot, current) ? FindSlot(current, dateText, slotIndex) : null;
                });
                if (observed is not null && observed.SessionType == picked &&
                    string.Equals(observed.Slot.SessionName, wanted, StringComparison.OrdinalIgnoreCase))
                    return Result(VerificationStatus.Applied, $"原生训练日历回读确认：{observed.Slot.SessionName}",
                        begin.Before, observed.Slot.SessionName, true);
            }
            return Result(VerificationStatus.Unverified, "已提交，原生训练日历尚未确认该课程。", begin.Before,
                observed?.Slot.SessionName, true);
        }
        finally
        {
            if (!submitted)
            {
                await MainThreadDispatcher.RunAsync(() =>
                {
                    var bound = false;
                    if (SameContext(snapshot, GameStateReader.CaptureLightHeaderOnMainThread()) &&
                        !GameActionExecutor.HasVisibleTrainingEditor() && ReadSelection(ref bound) == (dayIndex, slotIndex))
                        Send(InteropEventIDs.EventFmxCancelTrainingWeekEditFromCard, null, ref bound);
                });
            }
        }
    }

    private static NativeTrainingCalendar.NativeSlot? FindSlot(GameSnapshot snapshot, string date, int index)
    {
        var bound = false;
        return NativeTrainingCalendar.ReadNative(snapshot.CurrentDate, ref bound)
            .SingleOrDefault(item => item.Slot.Date == date && item.Slot.SlotIndex == index);
    }

    private static bool SameContext(GameSnapshot original, GameSnapshot current) =>
        current.Save.SaveBranchKey == original.Save.SaveBranchKey && current.CurrentDate == original.CurrentDate &&
        current.CanApplyWrites && !current.Match.IsDuringMatch;

    private static (int Day, int Slot)? ReadSelection(ref bool bound)
    {
        var value = BindingAccess.TryGetOrBindValue(SelectionPath, ref bound);
        if (value?.Get()?.TryCast<DynamicReference>() is not { } selection) return null;
        var fields = BindingAccess.ReadDynamicRecordFields(selection);
        return int.TryParse(fields.GetValueOrDefault("DayIndex"), out var day) && day is >= 0 and <= 6 &&
               int.TryParse(fields.GetValueOrDefault("SessionIndex"), out var slot) && slot is >= 0 and <= 2
            ? (day, slot) : null;
    }

    private static TypedValue? MakeRecord(params (string Name, TypedValue Value)[] fields)
    {
        var record = new DynamicReference();
        foreach (var (name, value) in fields)
        {
            if (BindingAccess.TryGetIdentifierId(name) is not { } id) return null;
            record.InsertOrAssign<TypedValue>(id, value);
        }
        return TypedValue.Create(record);
    }

    private static bool Send(InteropEventIDs eventId, TypedValue? data, ref bool bound)
    {
        var target = BindingAccess.TryGetOrBindValue(CalendarPath, ref bound)?.Get()?.TryCast<InteropReference>();
        if (target is null || BindingAccess.Interop is not { } interop) return false;
        interop.SendEvent((uint)eventId, target, data!);
        return true;
    }

    private static async Task<int?> ResolveSessionAsync(string wanted, CancellationToken cancellationToken)
    {
        var paths = await MainThreadDispatcher.RunAsync(() =>
        {
            var bound = false;
            BindingAccess.TryGetOrBindValue(CalendarPath + ".TrainingSessionCategoryOnlyDropdown", ref bound);
            BindingAccess.TryGetOrBindValue(SelectionPath, ref bound);
            return BindCatalogue(ref bound);
        }, cancellationToken);
        if (paths.Count == 0)
        {
            await Task.Delay(SettleDelayMs, cancellationToken);
            paths = await MainThreadDispatcher.RunAsync(() =>
            {
                var bound = false;
                return BindCatalogue(ref bound);
            }, cancellationToken);
        }
        if (paths.Count == 0) return null;

        await Task.Delay(SettleDelayMs, cancellationToken);
        return await MainThreadDispatcher.RunAsync<int?>(() =>
        {
            var matches = paths.SelectMany(path => ReadOptions(BindingAccess.TryGetValue(path)))
                .Where(choice => choice.Label.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                .Select(choice => choice.Id).Distinct().ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }, cancellationToken);
    }

    private static List<string> BindCatalogue(ref bool bound)
    {
        var paths = new List<string>();
        foreach (var category in ReadOptions(BindingAccess.TryGetValue(CalendarPath + ".TrainingSessionCategoryOnlyDropdown")))
        {
            var scope = $"fm27ai.g{GameStateReader.PullGen}.trainingCatalogue.{category.Id}";
            if (!BindingAccess.TrySetIntNode($"{scope}.TrainingSessionCategory", category.Id) ||
                !BindingAccess.TryCopyNode($"{scope}.Calendar", CalendarPath, ref bound)) continue;

            var path = $"{scope}.Calendar.TrainingSessionsForCategoryDropdown";
            BindingAccess.TryGetOrBindValue(path, ref bound);
            paths.Add(path);
        }
        return paths;
    }

    private static IEnumerable<(int Id, string Label)> ReadOptions(TypedValue? value)
    {
        var rows = BindingAccess.TryGetValueList(value);
        if (rows is null) yield break;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i]?.Get()?.TryCast<DynamicReference>() is not { } row) continue;
            var fields = BindingAccess.ReadDynamicRecordFields(row);
            if (fields.GetValueOrDefault("Disabled") != "False" ||
                !int.TryParse(fields.GetValueOrDefault("PropertyValue"), out var id) ||
                fields.GetValueOrDefault("DisplayValue") is not { Length: > 0 } label) continue;
            yield return (id, label);
        }
    }

    private static GameActionApplyResult Result(VerificationStatus status, string message,
        string? before, string? after = null, bool submitted = false) =>
        new() { ObservedStatus = status, Message = message, ReadbackBefore = before, ReadbackAfter = after, Submitted = submitted };
}
