using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeJobCentreController
{
    // The overview also contains a Job Centre tile and action labels. Only a frontmost
    // vacancy/security table is evidence that the actual manager list is mounted.
    internal static bool IsJobCentreVisible() => JobTable() is not null;

    private static StreamedTable? JobTable(List<VisualElement>? elements = null)
    {
        foreach (var element in elements ?? NativeUiTableHelper.AllElements())
        {
            if (element.TryCast<StreamedTable>() is not { } table || table.m_columns is not { } columns) continue;
            var team = false;
            var security = false;
            var manager = false;
            for (var i = 0; i < columns.Count; i++)
            {
                switch (columns[i]?.ColumnID)
                {
                    case "team": team = true; break;
                    case "manager": manager = true; break;
                    case "jobsecurity": security = true; break;
                }
            }
            if (team && security && manager && NativeScreenSnapshot.IsForeground(table)) return table;
        }
        return null;
    }

    private sealed record NativeRow(VisualElement Row, int Index, ParsedJobCentreRow Job);

    private static List<NativeRow> BoundJobs(StreamedTable table)
    {
        var columns = table.m_columns;
        var result = new List<NativeRow>();
        var cells = new Dictionary<IntPtr, string>();
        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            if (col?.Cells is not { } roots) continue;
            for (var j = 0; j < roots.Count; j++)
                if (roots[j] is { } root) cells[root.Pointer] = col.ColumnID;
        }
        if (table.m_boundElements is not { } bound) return result;
        var iterator = bound.GetEnumerator();
        while (iterator.MoveNext())
        {
            var (row, index) = (iterator.Current.Key, iterator.Current.Value);
            if (index < 0 || row is null || !NativeUiTableHelper.IsShown(row)) continue;
            var values = new List<ScreenCell>();
            WalkSubtree(row, cell =>
            {
                if (!cells.TryGetValue(cell.Pointer, out var key)) return;
                var text = new List<string>();
                WalkSubtree(cell, el =>
                {
                    if (el.TryCast<TextElement>() is not { } label || !NativeUiTableHelper.IsShown(el)) return;
                    var value = NativeUiTableHelper.ReadPlainText(label);
                    if (value.Length > 0 && !text.Contains(value)) text.Add(value);
                });
                values.Add(new ScreenCell(key, null, text));
            });
            if (JobCentreRowRules.TryReadColumns(values, out var parsed)) result.Add(new(row, index, parsed));
        }
        return result.OrderBy(r => r.Index).ToList();
    }

    private sealed record JobPage(IntPtr Id, float Offset, float High, float Step, JobCentreSnapshot Snapshot);

    private static JobPage ReadPage(string view)
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        var unemployed = IsUnemployed(header);
        var elements = NativeUiTableHelper.AllElements();
        var table = JobTable(elements);
        var model = new JobCentreSnapshot
        {
            IsUnemployed = unemployed, ManagerName = header.Save.ManagerName,
            CurrentClub = unemployed ? "Unemployed" : header.Save.ClubName,
            IsPageOpen = table is not null, View = view
        };
        if (table is null)
            return new(IntPtr.Zero, 0, 0, 0, model with { Note = "Job Centre table is not visible." });

        var actions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int? advertised = null;
        foreach (var el in elements)
        {
            if (el.TryCast<TextElement>() is { } label && advertised is null)
            {
                var title = NativeUiTableHelper.ReadPlainText(label);
                if (title.Length is > 0 and < 90 && NativeUiTableHelper.IsShown(el))
                {
                    var match = Regex.Match(title, @"(\d+)\s*(?:个空闲职位|个空缺职位|vacant jobs?|vacancies|available jobs?)", RegexOptions.IgnoreCase);
                    if (match.Success && int.TryParse(match.Groups[1].Value, out var n)) advertised = n;
                }
            }
            if (el.TryCast<SIButton>() is not { } btn || !el.enabledInHierarchy || !NativeUiTableHelper.IsShown(el)) continue;
            var text = NativeGameFlow.ReadButtonText(btn);
            if (text.Length is > 0 and < 90 && Regex.IsMatch(text,
                "申请|表示对这个职位感兴趣|表达兴趣|撤回|辞职|Apply|Declare Interest|Withdraw|Resign", RegexOptions.IgnoreCase))
                actions.Add(text);
        }
        var rows = BoundJobs(table).Select(r => new JobVacancyEntry
        {
            Index = r.Index, ClubOrNation = r.Job.Club, Role = r.Job.FormatRole(),
            IsVacant = r.Job.IsVacant, IsApplicationPending = r.Job.IsApplicationPending,
            LeagueOrStatus = r.Job.FormatLeagueOrStatus(), RawRow = r.Job.RawRow
        }).ToList();
        var scroll = NativeClubAndTransfers.FindScrollableViewOnMainThread(table);
        var bar = scroll?.verticalScroller;
        return new(table.Pointer, bar?.value ?? 0, bar?.highValue ?? 0,
            Math.Max(1f, (scroll?.contentViewport.layout.height ?? 0) * .8f), model with
            {
                TableRowCount = table.ItemCount, AdvertisedVacancies = advertised,
                AvailableActions = actions.Take(20).ToList(), Vacancies = rows
            });
    }

    private static bool ScrollJobs(IntPtr id, float offset)
    {
        var table = JobTable();
        if (table is null || table.Pointer != id ||
            NativeClubAndTransfers.FindScrollableViewOnMainThread(table)?.verticalScroller is not { } bar) return false;
        bar.value = Math.Clamp(offset, bar.lowValue, bar.highValue);
        return true;
    }

    private static JobCentreSnapshot Result(JobCentreSnapshot info, IEnumerable<JobVacancyEntry> source,
        string? search, bool changed = false)
    {
        if (!info.IsPageOpen) return info;
        var rows = source.OrderBy(r => r.Index).ToList();
        var all = rows.Count == info.TableRowCount && rows.Select((row,i) => row.Index == i).All(ok => ok);
        var vacancies = info.View == "vacancies";
        var jobs = rows.Where(r => !vacancies || r.IsVacant || r.IsApplicationPending).ToList();
        var count = jobs.Count(j => j.IsVacant);
        var complete = !changed && (vacancies && info.AdvertisedVacancies is { } total
            ? count == total && (total > 0 || rows.Count != 0 || info.TableRowCount == 0)
            : all);
        if (!string.IsNullOrWhiteSpace(search))
            jobs = jobs.Where(j => j.RawRow.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        if (jobs.Count > 80) complete = false;
        return info with
        {
            RowsRead = rows.Count, RowsComplete = complete, Vacancies = jobs.Take(80).ToList(),
            Note = changed ? "Job list changed while reading. Refresh before acting."
                : !complete ? $"Partial Job Centre list. Read {count} vacancies, {rows.Count} table rows. Do not infer that missing clubs are unavailable."
                : jobs.Count == 0 ? "No matching jobs." : null
        };
    }

    private static async Task<JobCentreSnapshot> WaitForJobCentreRowsAsync(string view, string? search, CancellationToken ct)
    {
        async Task<JobPage> Page() => await MainThreadDispatcher.RunAsync(() => ReadPage(view), ct);
        var page = await Page();
        for (var i = 0; i < 10 && (!page.Snapshot.IsPageOpen || page.Snapshot.Vacancies.Count == 0); i++)
        {
            await Task.Delay(200, ct);
            page = await Page();
        }
        if (!page.Snapshot.IsPageOpen) return page.Snapshot;
        var initial = page;
        var merged = new Dictionary<int, JobVacancyEntry>();
        var moved = false;
        try
        {
            // FM virtualizes this list. A one-page read can omit the last vacancy and
            // include occupied security rows. Verify overlap on each scroll.
            if (initial.Offset > .1f && await MainThreadDispatcher.RunAsync(() => ScrollJobs(initial.Id, 0), ct))
            {
                moved = true;
                await Task.Delay(220, ct);
                page = await Page();
            }
            for (var i = 0; i < 28; i++)
            {
                if (page.Id != initial.Id || page.Snapshot.TableRowCount != initial.Snapshot.TableRowCount ||
                    page.Snapshot.AdvertisedVacancies != initial.Snapshot.AdvertisedVacancies)
                    return Result(initial.Snapshot, Array.Empty<JobVacancyEntry>(), search, true);
                foreach (var job in page.Snapshot.Vacancies)
                {
                    if (merged.TryGetValue(job.Index, out var prior) && prior.ClubOrNation != job.ClubOrNation)
                        return Result(initial.Snapshot, Array.Empty<JobVacancyEntry>(), search, true);
                    merged[job.Index] = job;
                }
                var result = Result(page.Snapshot, merged.Values, search);
                if (result.RowsComplete || (view == "security" && string.IsNullOrWhiteSpace(search) && merged.Count >= 80)) return result;
                var end = page.Offset + .1f >= page.High;
                if (end && i >= 2) return result;
                if (!end)
                {
                    if (!await MainThreadDispatcher.RunAsync(() => ScrollJobs(page.Id, page.Offset + page.Step), ct)) break;
                    moved = true;
                }
                await Task.Delay(220, ct);
                page = await Page();
            }
            return Result(initial.Snapshot, merged.Values, search);
        }
        finally
        {
            if (moved) await MainThreadDispatcher.RunAsync(() => ScrollJobs(initial.Id, initial.Offset), CancellationToken.None);
        }
    }
}
