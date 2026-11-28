using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Memory;

/// <summary>
/// Owns the global, cross-save coaching preferences Markdown file
/// (%LOCALAPPDATA%\FM27AiAssistant\AGENTS.md).
///
/// The store deliberately edits the file line-by-line instead of re-serialising it so
/// user-written sections, headings and HTML comments are preserved verbatim.
/// All file access is serialised and writes are atomic (temporary file + replace).
/// </summary>
public sealed class GlobalPreferencesStore
{
    public const string PreferencesHeading = "Coaching Preferences";
    public const string NotesHeading = "Notes";

    private static readonly Regex HeadingRegex = new(
        @"^(?<hashes>#{1,6})\s+(?<title>.+?)\s*#*\s*$",
        RegexOptions.Compiled);

    private static readonly Regex RuleRegex = new(
        @"^\s*[-*]\s+\*\*(?<key>.+?)\*\*\s*:\s*(?<value>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex CommentRegex = new(
        @"<!--[\s\S]*?-->",
        RegexOptions.Compiled);

    private static readonly Regex MultiBlankLinesRegex = new(
        @"\n{3,}",
        RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, object> FileGates =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private readonly object _gate;
    private readonly string _filePath;

    public GlobalPreferencesStore(string? filePath = null)
    {
        _filePath = Path.GetFullPath(string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(ConfigStore.DefaultDataDirectory(), "AGENTS.md")
            : filePath);
        _gate = FileGates.GetOrAdd(_filePath, _ => new object());
    }

    public string FilePath => _filePath;

    /// <summary>
    /// Returns the complete Markdown source, or an empty string when the file is missing
    /// or cannot be read. Read failures never break chat or FM27 gameplay.
    /// </summary>
    public string LoadRawMarkdown()
    {
        lock (_gate)
        {
            try
            {
                return File.Exists(_filePath) ? NormalizeNewlines(File.ReadAllText(_filePath)) : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    /// <summary>
    /// Replaces the complete Markdown source (used by the raw editor). Other content is
    /// intentionally left untouched because this is an explicit full-document save.
    /// </summary>
    public void SaveRawMarkdown(string markdown)
    {
        lock (_gate)
        {
            WriteAtomic(NormalizeForSave(markdown ?? string.Empty));
        }
    }

    /// <summary>
    /// Parses <c>- **key**: value</c> entries under the <c>## Coaching Preferences</c>
    /// section. Only the first entry for a key is kept (case-insensitive).
    /// </summary>
    public IReadOnlyList<CoachingPreference> ParseStructuredRules()
    {
        lock (_gate)
        {
            var lines = ReadLines();
            var visible = VisibleMarkdownLines(lines);
            var section = FindSection(visible, PreferencesHeading);
            if (section is null)
            {
                return Array.Empty<CoachingPreference>();
            }

            var rules = new List<CoachingPreference>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = section.Value.Start + 1; i < section.Value.End; i++)
            {
                var match = RuleRegex.Match(visible[i]);
                if (!match.Success)
                {
                    continue;
                }

                var key = match.Groups["key"].Value.Trim();
                var value = match.Groups["value"].Value.Trim();
                if (key.Length == 0 || !seen.Add(key))
                {
                    continue;
                }

                rules.Add(new CoachingPreference { Key = key, Value = value });
            }

            return rules;
        }
    }

    /// <summary>
    /// Adds or replaces a structured rule under <c>## Coaching Preferences</c> while
    /// preserving every other section, heading and comment in the file.
    /// </summary>
    public void UpsertRule(string key, string value)
    {
        var normalizedKey = NormalizeSingleLine(key);
        if (normalizedKey.Length == 0 || normalizedKey.Contains("**", StringComparison.Ordinal))
        {
            throw new ArgumentException("Preference key is required.", nameof(key));
        }

        var normalizedValue = NormalizeSingleLine(value);
        lock (_gate)
        {
            var lines = ReadLines();
            var visible = VisibleMarkdownLines(lines);
            var section = FindSection(visible, PreferencesHeading);
            var ruleLine = $"- **{normalizedKey}**: {normalizedValue}";

            if (section is null)
            {
                AppendSection(lines, PreferencesHeading, new[] { ruleLine });
            }
            else
            {
                var matches = new List<int>();
                for (var i = section.Value.Start + 1; i < section.Value.End; i++)
                {
                    var match = RuleRegex.Match(visible[i]);
                    if (match.Success && match.Groups["key"].Value.Trim().Equals(normalizedKey, StringComparison.OrdinalIgnoreCase))
                    {
                        matches.Add(i);
                    }
                }

                if (matches.Count > 0)
                {
                    // Replace the first occurrence in place and drop any duplicate entries.
                    var original = lines[matches[0]];
                    var comment = original.IndexOf("<!--", StringComparison.Ordinal);
                    lines[matches[0]] = comment >= 0 ? ruleLine + " " + original[comment..] : ruleLine;
                    for (var i = matches.Count - 1; i >= 1; i--)
                    {
                        RemoveRuleLine(lines, matches[i]);
                    }
                }
                else
                {
                    InsertIntoSection(lines, section.Value, ruleLine);
                }
            }

            WriteAtomic(NormalizeForSave(string.Join('\n', lines)));
        }
    }

    /// <summary>
    /// Removes a structured rule by key (case-insensitive). Returns false when no such
    /// rule exists. The surrounding section and all unrelated content are preserved.
    /// </summary>
    public bool RemoveRule(string key)
    {
        var normalizedKey = NormalizeSingleLine(key);
        if (normalizedKey.Length == 0)
        {
            return false;
        }

        lock (_gate)
        {
            var lines = ReadLines();
            var visible = VisibleMarkdownLines(lines);
            var section = FindSection(visible, PreferencesHeading);
            if (section is null)
            {
                return false;
            }

            var removed = false;
            for (var i = section.Value.End - 1; i > section.Value.Start; i--)
            {
                var match = RuleRegex.Match(visible[i]);
                if (match.Success && match.Groups["key"].Value.Trim().Equals(normalizedKey, StringComparison.OrdinalIgnoreCase))
                {
                    RemoveRuleLine(lines, i);
                    removed = true;
                }
            }

            if (removed)
            {
                WriteAtomic(NormalizeForSave(string.Join('\n', lines)));
            }

            return removed;
        }
    }

    /// <summary>
    /// Appends a free-form note line under <c>## Notes</c>, skipping an identical line
    /// (case-insensitive, ignoring the leading bullet) if it is already present.
    /// </summary>
    public void AppendNote(string note)
    {
        var normalizedNote = NormalizeSingleLine(note);
        if (normalizedNote.Length == 0)
        {
            return;
        }

        lock (_gate)
        {
            var lines = ReadLines();
            var visible = VisibleMarkdownLines(lines);
            var section = FindSection(visible, NotesHeading);
            if (section is null)
            {
                AppendSection(lines, NotesHeading, new[] { $"- {normalizedNote}" });
            }
            else
            {
                for (var i = section.Value.Start + 1; i < section.Value.End; i++)
                {
                    if (NormalizeNoteLine(visible[i]).Equals(normalizedNote, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }

                InsertIntoSection(lines, section.Value, $"- {normalizedNote}");
            }

            WriteAtomic(NormalizeForSave(string.Join('\n', lines)));
        }
    }

    /// <summary>
    /// Builds a bounded prompt excerpt: HTML comments and empty headings are removed,
    /// excessive blank lines are collapsed, and the result is clipped to <paramref name="maxChars"/>.
    /// </summary>
    public string BuildPromptExcerpt(int maxChars = 500)
    {
        if (maxChars <= 0)
        {
            return string.Empty;
        }

        var raw = LoadRawMarkdown();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var withoutComments = CommentRegex.Replace(raw, string.Empty);
        var lines = NormalizeNewlines(withoutComments).Split('\n');
        var kept = RemoveEmptyHeadings(lines);
        var text = MultiBlankLinesRegex.Replace(string.Join('\n', kept), "\n\n").Trim();

        if (text.Length <= maxChars)
        {
            return text;
        }

        var cut = maxChars - 1; // Keep the ellipsis within the caller's budget.
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        // Prefer a natural line/space boundary near the limit so the excerpt does not
        // end in the middle of a word or Markdown entry.
        var boundary = cut == 0 ? -1
            : Math.Max(text.LastIndexOf('\n', cut - 1), text.LastIndexOf(' ', cut - 1));
        if (boundary > maxChars / 2)
        {
            cut = boundary;
        }

        return text[..cut].TrimEnd() + "…";
    }

    private List<string> ReadLines()
    {
        var raw = LoadRawMarkdown();
        return raw.Length == 0
            ? new List<string>()
            : raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
    }

    private static string[] VisibleMarkdownLines(IReadOnlyList<string> lines)
    {
        var visible = new string[lines.Count];
        var insideComment = false;
        var fence = '\0';
        var fenceWidth = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            var marker = trimmed.Length > 0 && trimmed[0] is ('`' or '~') ? trimmed[0] : '\0';
            var width = marker == '\0' ? 0 : trimmed.TakeWhile(ch => ch == marker).Count();
            if (fence != '\0')
            {
                if (marker == fence && width >= fenceWidth && string.IsNullOrWhiteSpace(trimmed[width..]))
                    fence = '\0';
                visible[i] = string.Empty;
                continue;
            }

            if (!insideComment && width >= 3)
            {
                fence = marker;
                fenceWidth = width;
                visible[i] = string.Empty;
                continue;
            }

            var plain = new StringBuilder(line.Length);
            var start = 0;
            while (start < line.Length)
            {
                var delimiter = insideComment ? "-->" : "<!--";
                var end = line.IndexOf(delimiter, start, StringComparison.Ordinal);
                if (end < 0)
                {
                    if (!insideComment) plain.Append(line.AsSpan(start));
                    break;
                }
                if (!insideComment) plain.Append(line.AsSpan(start, end - start));
                insideComment = !insideComment;
                start = end + delimiter.Length;
            }
            visible[i] = plain.ToString();
        }
        return visible;
    }

    private static void RemoveRuleLine(List<string> lines, int index)
    {
        var comment = lines[index].IndexOf("<!--", StringComparison.Ordinal);
        if (comment >= 0) lines[index] = lines[index][comment..];
        else lines.RemoveAt(index);
    }

    private static (int Start, int End)? FindSection(IReadOnlyList<string> lines, string title)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var heading = HeadingRegex.Match(lines[i]);
            if (!heading.Success || heading.Groups["hashes"].Value.Length != 2)
            {
                continue;
            }

            if (!heading.Groups["title"].Value.Trim().Equals(title, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var end = lines.Count;
            for (var j = i + 1; j < lines.Count; j++)
            {
                if (HeadingRegex.IsMatch(lines[j]))
                {
                    end = j;
                    break;
                }
            }

            return (i, end);
        }

        return null;
    }

    private static void InsertIntoSection(List<string> lines, (int Start, int End) section, string line)
    {
        // Insert after the last non-blank line so trailing blank lines before the next
        // heading stay where the user put them.
        var insertAt = section.Start + 1;
        for (var i = section.End - 1; i > section.Start; i--)
        {
            if (!string.IsNullOrWhiteSpace(lines[i]))
            {
                insertAt = i + 1;
                break;
            }
        }

        lines.Insert(insertAt, line);
    }

    private static void AppendSection(List<string> lines, string title, IEnumerable<string> entries)
    {
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        if (lines.Count > 0)
        {
            lines.Add(string.Empty);
        }

        lines.Add($"## {title}");
        lines.Add(string.Empty);
        lines.AddRange(entries);
    }

    private static List<string> RemoveEmptyHeadings(IReadOnlyList<string> lines)
    {
        var result = new List<string>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            if (!HeadingRegex.IsMatch(lines[i]))
            {
                result.Add(lines[i]);
                continue;
            }

            var hasContent = false;
            for (var j = i + 1; j < lines.Count; j++)
            {
                if (HeadingRegex.IsMatch(lines[j]))
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(lines[j]))
                {
                    hasContent = true;
                    break;
                }
            }

            if (hasContent)
            {
                result.Add(lines[i]);
            }
        }

        return result;
    }

    private static string NormalizeNoteLine(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
        {
            trimmed = trimmed[2..].Trim();
        }

        return trimmed;
    }

    private static string NormalizeSingleLine(string? value) =>
        (value ?? string.Empty).Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static string NormalizeNewlines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    private static string NormalizeForSave(string markdown)
    {
        var normalized = NormalizeNewlines(markdown);
        var lines = normalized.Split('\n').ToList();

        // Drop trailing blank lines and keep exactly one final newline for POSIX-friendly files.
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines.Count == 0 ? string.Empty : string.Join('\n', lines) + "\n";
    }

    private void WriteAtomic(string content)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tmp = _filePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmp, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
