using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Memory;

/// <summary>
/// Persists per-save story moments (moments.jsonl) and short-video storyboard exports
/// under %LOCALAPPDATA%\FM27AiAssistant\chronicle\<saveBranchKey>\.
/// </summary>
public sealed class StoryChronicleStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    private readonly string _rootDirectory;

    public StoryChronicleStore(string? rootDirectory = null)
    {
        _rootDirectory = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FM27AiAssistant",
            "chronicle");
    }

    public string GetSaveDirectory(string saveBranchKey)
    {
        var key = SanitizeSegment(string.IsNullOrWhiteSpace(saveBranchKey) ? "no-save" : saveBranchKey, 48);
        var dir = Path.Combine(_rootDirectory, key);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Names a screenshot the caller received. Nothing is written here: screenshots are handed to the caller as an
    /// MCP image and no copy is kept on the game host.
    /// </summary>
    public static string BuildScreenshotFileName(string? gameDate, string? category, string? label)
    {
        var dateTag = SanitizeSegment(string.IsNullOrWhiteSpace(gameDate) ? "menu" : gameDate, 16);
        var catTag = SanitizeSegment(string.IsNullOrWhiteSpace(category) ? "general" : category, 20);
        var labelTag = SanitizeSegment(string.IsNullOrWhiteSpace(label) ? "shot" : label, 36);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        return $"{dateTag}_{stamp}_{catTag}_{labelTag}.png";
    }

    public void AppendMoment(StoryMomentRecord moment)
    {
        var path = Path.Combine(GetSaveDirectory(moment.SaveBranchKey), "moments.jsonl");
        var line = JsonSerializer.Serialize(moment, Json);
        File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
    }

    public List<StoryMomentRecord> QueryMoments(
        string saveBranchKey,
        string? category = null,
        int? minImportance = null,
        string? tag = null,
        string? player = null,
        string? dateFrom = null,
        string? dateTo = null,
        int limit = 30)
    {
        var path = Path.Combine(GetSaveDirectory(saveBranchKey), "moments.jsonl");
        if (!File.Exists(path)) return new List<StoryMomentRecord>();

        var results = new List<StoryMomentRecord>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var item = JsonSerializer.Deserialize<StoryMomentRecord>(line, Json);
                if (item is null) continue;
                if (!string.IsNullOrWhiteSpace(category) && !item.Category.Equals(category, StringComparison.OrdinalIgnoreCase)) continue;
                if (minImportance.HasValue && item.Importance < minImportance.Value) continue;
                if (!string.IsNullOrWhiteSpace(tag) && !item.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))) continue;
                if (!string.IsNullOrWhiteSpace(player) && !item.Players.Any(p => p.Contains(player, StringComparison.OrdinalIgnoreCase)) &&
                    !item.Title.Contains(player, StringComparison.OrdinalIgnoreCase) &&
                    !item.Summary.Contains(player, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(dateFrom) && string.Compare(item.GameDate, dateFrom, StringComparison.Ordinal) < 0) continue;
                if (!string.IsNullOrWhiteSpace(dateTo) && string.Compare(item.GameDate, dateTo, StringComparison.Ordinal) > 0) continue;
                results.Add(item);
            }
            catch { }
        }

        return results.TakeLast(Math.Clamp(limit, 1, 200)).ToList();
    }

    public string ExportVideoStoryboard(string saveBranchKey, IReadOnlyList<StoryMomentRecord> moments)
    {
        var exportsDir = Path.Combine(GetSaveDirectory(saveBranchKey), "exports");
        Directory.CreateDirectory(exportsDir);
        var path = Path.Combine(exportsDir, $"storyboard-{DateTime.UtcNow:yyyyMMdd-HHmmss}.md");

        var sb = new StringBuilder();
        sb.AppendLine($"# FM27 Storyboard ({saveBranchKey})");
        sb.AppendLine();
        sb.AppendLine($"- Generated UTC: {DateTimeOffset.UtcNow:O}");
        sb.AppendLine($"- Total Scenes: {moments.Count}");
        sb.AppendLine();

        for (var i = 0; i < moments.Count; i++)
        {
            var m = moments[i];
            sb.AppendLine($"## Scene {i + 1}: {m.Title} ({m.GameDate})");
            sb.AppendLine($"- **Category**: `{m.Category}` | **Importance**: `{m.Importance}/5`");
            if (!string.IsNullOrWhiteSpace(m.MatchScore))
                sb.AppendLine($"- **Match**: {m.MatchScore}{(m.MatchMinute.HasValue ? $" ({m.MatchMinute}')" : string.Empty)}");
            if (m.Players.Count > 0)
                sb.AppendLine($"- **Players**: {string.Join(", ", m.Players)}");
            if (m.Tags.Count > 0)
                sb.AppendLine($"- **Tags**: {string.Join(", ", m.Tags)}");
            sb.AppendLine($"- **Narration Beat**: {m.Summary}");
            if (!string.IsNullOrWhiteSpace(m.Quote))
                sb.AppendLine($"- **Quote**: > {m.Quote}");
            if (!string.IsNullOrWhiteSpace(m.ScreenshotPath))
                sb.AppendLine($"- **Screenshot**: `{m.ScreenshotPath}`");
            sb.AppendLine();
        }

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        return path;
    }

    internal static string SanitizeSegment(string input, int maxLen)
    {
        var sb = new StringBuilder();
        foreach (var ch in input.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_')
                sb.Append(char.ToLowerInvariant(ch));
            else if (sb.Length > 0 && sb[^1] != '-')
                sb.Append('-');
            if (sb.Length >= maxLen) break;
        }
        var cleaned = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(cleaned) ? "item" : cleaned;
    }
}
