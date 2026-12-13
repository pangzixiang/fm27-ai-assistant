using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Memory;

/// <summary>
/// Persists structured AI-reported bug / stuck-state / feature-request diagnostic bundles
/// under %LOCALAPPDATA%\FM27AiAssistant\issues\ so developers can reproduce and fix issues rapidly.
/// </summary>
public sealed class IssueReportStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    private readonly string _baseDirectory;
    private readonly string _issuesDirectory;

    public IssueReportStore(string? baseDirectory = null)
    {
        _baseDirectory = baseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FM27AiAssistant");
        _issuesDirectory = Path.Combine(_baseDirectory, "issues");
    }

    public string PrepareBundleDirectory(string saveBranchKey, string issueId)
    {
        var key = StoryChronicleStore.SanitizeSegment(string.IsNullOrWhiteSpace(saveBranchKey) ? "no-save" : saveBranchKey, 40);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        var dir = Path.Combine(_issuesDirectory, key, $"{stamp}-{issueId}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public IssueReportRecord SaveIssueBundle(
        IssueReportRecord record,
        IReadOnlyDictionary<string, List<string>> logTails)
    {
        Directory.CreateDirectory(record.BundleDirectory);
        var jsonPath = Path.Combine(record.BundleDirectory, "issue.json");
        var mdPath = Path.Combine(record.BundleDirectory, "issue.md");
        var finalRecord = record with { MarkdownPath = mdPath };

        File.WriteAllText(jsonPath, JsonSerializer.Serialize(new { issue = finalRecord, logTails }, Json), Encoding.UTF8);

        var sb = new StringBuilder();
        sb.AppendLine($"# [{finalRecord.Severity.ToUpperInvariant()} / {finalRecord.Category}] {finalRecord.Title}");
        sb.AppendLine();
        sb.AppendLine($"- **Issue ID**: `{finalRecord.IssueId}`");
        sb.AppendLine($"- **Reported UTC**: `{finalRecord.ReportedAtUtc:O}`");
        sb.AppendLine($"- **Save**: `{finalRecord.SaveBranchKey}` | **Club**: `{finalRecord.ClubName}` | **Date**: `{finalRecord.GameDate}` | **Version**: `{finalRecord.GameVersion}`");
        if (!string.IsNullOrWhiteSpace(finalRecord.ToolName))
            sb.AppendLine($"- **Tool**: `{finalRecord.ToolName}`");
        if (!string.IsNullOrWhiteSpace(finalRecord.ScreenshotPath))
            sb.AppendLine($"- **Screenshot**: `{finalRecord.ScreenshotPath}`");
        else if (finalRecord.ScreenshotDeliveredToCaller)
            sb.AppendLine("- **Screenshot**: returned to the caller as an MCP image; no copy is stored on the game host.");
        sb.AppendLine();
        sb.AppendLine("## Description");
        sb.AppendLine(finalRecord.Description);
        if (!string.IsNullOrWhiteSpace(finalRecord.ReproSteps))
        {
            sb.AppendLine();
            sb.AppendLine("## Repro Steps");
            sb.AppendLine(finalRecord.ReproSteps);
        }
        if (finalRecord.FlowState is { } flow)
        {
            sb.AppendLine();
            sb.AppendLine("## Game Flow State");
            sb.AppendLine($"- Stage: `{flow.Stage}`, ContinueState: `{flow.ContinueState}`, MustRespondGrouping: `{flow.MustRespondGrouping}`, ActiveScreen: `{flow.ActiveScreen}`, IsDuringMatch: `{flow.IsDuringMatch}`");
            if (flow.ActiveDialog is { IsOpen: true } dlg)
                sb.AppendLine($"- Active Dialog: `{dlg.Title}` (buttons: {string.Join(", ", dlg.Buttons)})");
            if (flow.Blockers.Count > 0)
                sb.AppendLine($"- Blockers: {string.Join(" | ", flow.Blockers.Select(b => $"{b.Kind}: {b.Summary}"))}");
        }
        if (finalRecord.UiProbe is { } probe)
        {
            var buttonsTotal = Math.Max(probe.VisibleButtonsTotal, probe.VisibleButtons.Count);
            var dropdownsTotal = Math.Max(probe.VisibleDropdownsTotal, probe.VisibleDropdowns.Count);
            var buttonsTruncated = probe.VisibleButtonsTruncated || buttonsTotal > probe.VisibleButtons.Count;
            var dropdownsTruncated = probe.VisibleDropdownsTruncated || dropdownsTotal > probe.VisibleDropdowns.Count;
            sb.AppendLine();
            sb.AppendLine("## Visible UI Probe");
            sb.AppendLine($"- Resolution: `{probe.ScreenWidth}x{probe.ScreenHeight}`");
            sb.AppendLine($"- Visible Buttons ({buttonsTotal}{(buttonsTruncated ? $", truncated to {probe.VisibleButtons.Count}" : string.Empty)}): {string.Join(", ", probe.VisibleButtons)}");
            sb.AppendLine($"- Visible Dropdowns ({dropdownsTotal}{(dropdownsTruncated ? $", truncated to {probe.VisibleDropdowns.Count}" : string.Empty)}): {string.Join(", ", probe.VisibleDropdowns)}");
        }
        if (finalRecord.RecentToolCalls.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Recent MCP Tool Calls");
            foreach (var call in finalRecord.RecentToolCalls)
                sb.AppendLine($"- `{call.TimestampUtc:HH:mm:ss}` `{call.ToolName}` ({call.DurationMs}ms, {(call.IsError ? "ERROR" : "OK")}) args=`{call.ArgumentsSummary}` -> {call.ResultSummary}");
        }
        foreach (var (logName, lines) in logTails)
        {
            if (lines.Count == 0) continue;
            sb.AppendLine();
            sb.AppendLine($"## Log Tail: `{logName}`");
            sb.AppendLine("```text");
            foreach (var line in lines) sb.AppendLine(line);
            sb.AppendLine("```");
        }

        File.WriteAllText(mdPath, sb.ToString(), Encoding.UTF8);

        Directory.CreateDirectory(_issuesDirectory);
        var indexPath = Path.Combine(_issuesDirectory, "INDEX.jsonl");
        var indexEntry = new
        {
            finalRecord.IssueId,
            finalRecord.IssueKey,
            finalRecord.ReportedAtUtc,
            finalRecord.Category,
            finalRecord.Severity,
            finalRecord.Title,
            finalRecord.ToolName,
            finalRecord.SaveBranchKey,
            finalRecord.GameDate,
            finalRecord.MarkdownPath,
            finalRecord.ScreenshotPath
        };
        File.AppendAllText(indexPath, JsonSerializer.Serialize(indexEntry, CompactJson) + Environment.NewLine, Encoding.UTF8);

        return finalRecord;
    }

    // Owned locally by the maintainer. No MCP action can resolve a fault or release the pause.
    private sealed record IssuePolicy(string[]? PauseOnFault, string[]? Resolved, string[]? Archived)
    {
        public bool Active(string id) => Resolved?.Contains(id) != true && Archived?.Contains(id) != true;
    }

    private IssuePolicy Policy()
    {
        var path = Path.Combine(_issuesDirectory, "STATUS.json");
        if (!File.Exists(path)) return new(null, null, null);
        return JsonSerializer.Deserialize<IssuePolicy>(File.ReadAllText(path, Encoding.UTF8), CompactJson)
            ?? throw new InvalidDataException("Invalid FM27 issue policy.");
    }

    public bool IsActive(string issueId) => Policy().Active(issueId);

    public List<JsonElement> ListRecentIssues(int limit = 20, string? branch = null)
    {
        var policy = Policy();
        return Entries(branch).Where(item => item.TryGetProperty("issueId", out var id) &&
            id.ValueKind == JsonValueKind.String && policy.Active(id.GetString()!))
            .TakeLast(Math.Clamp(limit, 1, 100)).ToList();
    }

    public string? BlockingIssue(string branch)
    {
        var policy = Policy();
        if (policy.PauseOnFault?.Contains(branch) != true) return null;
        foreach (var item in Entries(branch))
            if (item.TryGetProperty("issueId", out var id) && id.ValueKind == JsonValueKind.String &&
                policy.Active(id.GetString()!) &&
                (!item.TryGetProperty("category", out var category) || !category.ValueEquals("feature_request")))
                return id.GetString();
        return null;
    }

    public string? FindIssue(string branch, string issueKey)
    {
        foreach (var entry in Entries(branch))
            if (entry.TryGetProperty("issueKey", out var key) && key.GetString() == issueKey &&
                entry.TryGetProperty("issueId", out var id))
                return id.GetString();
        return null;
    }

    private IEnumerable<JsonElement> Entries(string? branch)
    {
        var indexPath = Path.Combine(_issuesDirectory, "INDEX.jsonl");
        if (!File.Exists(indexPath)) yield break;
        foreach (var line in File.ReadLines(indexPath, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonElement item;
            try { item = JsonSerializer.Deserialize<JsonElement>(line); }
            catch (JsonException) { continue; }
            if (item.ValueKind == JsonValueKind.Object &&
                (branch is null || item.TryGetProperty("saveBranchKey", out var key) &&
                 key.ValueKind == JsonValueKind.String && key.GetString() == branch))
                yield return item;
        }
    }

    public Dictionary<string, List<string>> ReadLogTails(string? bepInExLogPath, int maxLines = 60)
    {
        var count = Math.Clamp(maxLines, 1, 200);
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        TryAddTail(result, "mcp.log", Path.Combine(_baseDirectory, "mcp.log"), count);
        TryAddTail(result, "bootstrap.log", Path.Combine(_baseDirectory, "bootstrap.log"), count);
        if (!string.IsNullOrWhiteSpace(bepInExLogPath))
            TryAddTail(result, "BepInEx/LogOutput.log", bepInExLogPath, count);
        return result;
    }

    private static void TryAddTail(Dictionary<string, List<string>> target, string label, string path, int count)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            const int tailBytes = 256 * 1024;
            var clipped = fs.Length > tailBytes;
            if (clipped) fs.Seek(-tailBytes, SeekOrigin.End);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            if (clipped) sr.ReadLine(); // Ignore the leading partial UTF-8 line.
            var ring = new Queue<string>(count + 1);
            while (sr.ReadLine() is { } line)
            {
                if (ring.Count == count) ring.Dequeue();
                ring.Enqueue(line);
            }
            target[label] = ring.ToList();
        }
        catch { }
    }
}
