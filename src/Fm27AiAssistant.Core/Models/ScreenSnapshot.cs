using System.Text.Json.Serialization;

namespace Fm27AiAssistant.Core.Models;

public sealed record ScreenSnapshotRequest(string Section = "all", string Query = "", int Offset = 0, int Limit = 100,
    int? TableId = null, Dictionary<string, string[]>? Filters = null, string? Scroll = null, string? ExpectedTableKey = null);

public sealed record ScreenSnapshot(string ActiveScreen, string Scope, int ScreenWidth, int ScreenHeight,
    List<ScreenItem> Items, int Matched, int? NextOffset, bool ScanTruncated)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ScreenRow>? Rows { get; init; }
    public string? TableKey { get; init; }
    public string? ViewportKey { get; init; }
    public bool? CanScrollNext { get; init; }
    public bool? CanScrollPrevious { get; init; }
    public bool? AtBoundary { get; init; }
    public int? FirstVisibleRow { get; init; }
    public int? LastVisibleRow { get; init; }
}

public sealed record PanelBounds(float X, float Y, float Width, float Height);

public sealed record ScreenItem(string Role, string? Text, string? Name, PanelBounds Bounds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Enabled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Selected,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TableId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RowIndex,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ColumnId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ColumnLabel);

public sealed record ScreenRow(int TableId, int RowIndex, List<ScreenCell> Cells);
public sealed record ScreenCell(string? ColumnId, string? ColumnLabel, List<string> Values);

public static class ScreenRowReader
{
    public static string TableIdentity(string screen, string scope, int? tableId, IEnumerable<ScreenItem> items) =>
        InteractionKey.Of(new { screen, scope, tableId, columns = items.Where(x => x.TableId == tableId)
            .Select(x => new { x.ColumnId, x.ColumnLabel }).Distinct() });

    public static ScreenSnapshot Read(ScreenSnapshot frame, ScreenSnapshotRequest request)
    {
        var matches = frame.Items.Where(i => i.TableId.HasValue && i.RowIndex.HasValue &&
                (request.TableId == null || request.TableId == i.TableId))
            .GroupBy(i => (Table: i.TableId!.Value, Row: i.RowIndex!.Value))
            .OrderBy(g => g.Key.Table).ThenBy(g => g.Key.Row)
            .Select(g => new ScreenRow(g.Key.Table, g.Key.Row, g
                .GroupBy(i => (i.ColumnId, i.ColumnLabel))
                .Select(cell => new ScreenCell(cell.Key.ColumnId, cell.Key.ColumnLabel,
                    cell.Select(i => i.Text).OfType<string>().Distinct().ToList())).ToList()))
            .Where(row => Matches(row, request)).ToList();
        var page = matches.Skip(request.Offset).Take(request.Limit).ToList();
        var visible = frame.Items.Where(i => i.RowIndex != null && (request.TableId == null || i.TableId == request.TableId)).ToList();
        frame = frame with
        {
            TableKey = request.TableId != null ? TableIdentity(frame.ActiveScreen, frame.Scope, request.TableId, visible) : null,
            ViewportKey = InteractionKey.Of(new { frame.ActiveScreen, frame.Scope, visible }),
            FirstVisibleRow = visible.Min(i => i.RowIndex), LastVisibleRow = visible.Max(i => i.RowIndex)
        };
        return frame with { Items = new(), Rows = page, Matched = matches.Count,
            NextOffset = (long)request.Offset + page.Count < matches.Count ? request.Offset + page.Count : null };
    }

    private static bool Matches(ScreenRow row, ScreenSnapshotRequest request)
    {
        if (request.Query.Length > 0 && !row.Cells.Any(cell =>
            cell.Values.Any(value => value.Contains(request.Query, StringComparison.OrdinalIgnoreCase)))) return false;
        return request.Filters == null || request.Filters.All(filter => row.Cells.Any(cell =>
            (string.Equals(cell.ColumnId, filter.Key, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(cell.ColumnLabel, filter.Key, StringComparison.OrdinalIgnoreCase)) &&
            cell.Values.Any(value => filter.Value.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))));
    }
}
