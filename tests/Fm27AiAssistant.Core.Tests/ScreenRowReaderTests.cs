using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public class ScreenRowReaderTests
{
    [Fact]
    public void FiltersAcrossWholeRowsBeforePagingAndKeepsTablesSeparate()
    {
        ScreenItem Cell(int table, int? row, string column, string text) =>
            new("text", text, null, new(0, 0, 5, 5), null, null, table, row, column, column.ToUpperInvariant());
        var frame = new ScreenSnapshot("Transfers", "screen", 100, 100, new()
        {
            Cell(1, null, "status", "FREE"), Cell(1, 2, "name", "A"), Cell(2, 2, "name", "B"),
            Cell(1, 4, "name", "C"), Cell(1, 4, "role", "Scout"), Cell(1, 4, "status", "Free"),
            Cell(1, 2, "role", "Scout"), Cell(1, 2, "status", "Free"), Cell(1, 2, "role", "Scout"),
            Cell(2, 2, "role", "Scout"), Cell(2, 2, "status", "Employed")
        }, 0, null, false);
        var request = new ScreenSnapshotRequest("rows", "scou", Limit: 1,
            Filters: new() { ["ROLE"] = ["Scout", "Analyst"], ["status"] = ["Free"] });
        var page = ScreenRowReader.Read(frame, request);
        Assert.Equal(2, page.Matched);
        Assert.Equal(1, page.NextOffset);
        Assert.Equal(new[] { "A", "Scout", "Free" }, Assert.Single(page.Rows!).Cells.SelectMany(c => c.Values));
        var last = ScreenRowReader.Read(frame, request with { Offset = 1 });
        Assert.Equal(4, Assert.Single(last.Rows!).RowIndex);
        Assert.Null(last.NextOffset);
        Assert.Empty(ScreenRowReader.Read(frame, request with { TableId = 2 }).Rows!);
    }
}
