using System.Text.Json.Serialization;

namespace Fm27AiAssistant.Core.Models;

public sealed record ScreenSnapshotRequest(string Section = "all", string Query = "", int Offset = 0, int Limit = 100);

public sealed record ScreenSnapshot(string ActiveScreen, string Scope, int ScreenWidth, int ScreenHeight,
    List<ScreenItem> Items, int Matched, int? NextOffset, bool ScanTruncated);

public sealed record PanelBounds(float X, float Y, float Width, float Height);

public sealed record ScreenItem(string Role, string? Text, string? Name, PanelBounds Bounds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Enabled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Selected,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TableId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RowIndex,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ColumnId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ColumnLabel);
