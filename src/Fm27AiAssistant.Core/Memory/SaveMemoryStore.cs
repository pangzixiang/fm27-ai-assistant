using System.Text.Json;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Memory;

/// <summary>
/// Persists coaching preferences, confirmed plans, applied actions, pending proposals,
/// and youth/loan/contract watchlists strictly partitioned by SaveIdentity.SaveBranchKey.
/// </summary>
public sealed class SaveMemoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _gate = new();

    public string RootDirectory { get; }

    public SaveMemoryStore(string? rootDirectory = null)
    {
        RootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
            ? Path.Combine(ConfigStore.DefaultDataDirectory(), "saves")
            : rootDirectory;
    }

    public string GetSaveFilePath(string saveBranchKey)
    {
        var safeKey = string.IsNullOrWhiteSpace(saveBranchKey) ? "no-save" : saveBranchKey.Trim();
        foreach (var bad in Path.GetInvalidFileNameChars())
        {
            safeKey = safeKey.Replace(bad, '_');
        }

        return Path.Combine(RootDirectory, $"{safeKey}.json");
    }

    public SaveMemoryDocument Load(SaveIdentity identity)
    {
        var key = identity.SaveBranchKey;
        lock (_gate)
        {
            var path = GetSaveFilePath(key);
            if (File.Exists(path))
            {
                try
                {
                    var doc = JsonSerializer.Deserialize<SaveMemoryDocument>(File.ReadAllText(path), JsonOptions);
                    if (doc is not null)
                    {
                        doc.SaveBranchKey = key;
                        if (identity.IsLoaded)
                        {
                            doc.Identity = identity;
                        }

                        return doc;
                    }
                }
                catch
                {
                    // Corrupted store file falls back to a fresh document without breaking gameplay.
                }
            }

            return new SaveMemoryDocument
            {
                SaveBranchKey = key,
                Identity = identity,
                LastUpdatedUtc = DateTimeOffset.UtcNow
            };
        }
    }

    public void Save(SaveMemoryDocument document)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(RootDirectory);
            document.LastUpdatedUtc = DateTimeOffset.UtcNow;

            // Keep conversation history bounded while preserving the ActiveConversationStartIndex cursor.
            if (document.RecentConversation.Count > 40)
            {
                var trimmed = document.RecentConversation.Count - 40;
                document.RecentConversation = document.RecentConversation.Skip(trimmed).ToList();
                document.ActiveConversationStartIndex = Math.Max(0, document.ActiveConversationStartIndex - trimmed);
            }

            document.ActiveConversationStartIndex = Math.Clamp(document.ActiveConversationStartIndex, 0, document.RecentConversation.Count);

            var path = GetSaveFilePath(document.SaveBranchKey);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(document, JsonOptions));
            File.Move(tmp, path, overwrite: true);
        }
    }

    public SaveMemoryDocument Update(SaveIdentity identity, Action<SaveMemoryDocument> mutate)
    {
        lock (_gate)
        {
            var doc = Load(identity);
            mutate(doc);
            Save(doc);
            return doc;
        }
    }

    /// <summary>
    /// Appends one normalized note line to a save-notes Markdown block, avoiding duplicate lines.
    /// Pure helper used inside serialized <see cref="Update"/> callbacks.
    /// </summary>
    public static string AppendNoteLine(string? markdown, string note)
    {
        var normalizedNote = (note ?? string.Empty).Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (normalizedNote.Length == 0)
        {
            return markdown ?? string.Empty;
        }

        var existing = (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
        var lines = existing.Length == 0
            ? new List<string>()
            : existing.Split('\n').ToList();

        foreach (var line in lines)
        {
            var normalizedLine = line.Trim();
            if (normalizedLine.StartsWith("- ", StringComparison.Ordinal))
            {
                normalizedLine = normalizedLine[2..].Trim();
            }

            if (normalizedLine.Equals(normalizedNote, StringComparison.OrdinalIgnoreCase))
            {
                return existing;
            }
        }

        lines.Add($"- {normalizedNote}");
        return string.Join('\n', lines) + "\n";
    }

    public IReadOnlyList<string> ListStoredSaveKeys()
    {
        lock (_gate)
        {
            if (!Directory.Exists(RootDirectory))
            {
                return Array.Empty<string>();
            }

            return Directory.GetFiles(RootDirectory, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Cast<string>()
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
