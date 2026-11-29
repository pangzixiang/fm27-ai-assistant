using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Memory;

/// <summary>
/// Short-lived cache for on-demand omniscient player reads. Keyed by save branch, player id and in-game date
/// so switching branches or advancing a day never leaks another save's profile.
/// </summary>
public sealed class OmniscientProfileCache
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _maxAge;

    public OmniscientProfileCache(TimeSpan? maxAge = null)
    {
        _maxAge = maxAge ?? TimeSpan.FromMinutes(10);
    }

    public bool TryGet(string saveBranchKey, int playerId, string currentDate, out PlayerSnapshot profile,
        DateTimeOffset? nowUtc = null)
    {
        lock (_gate)
        {
            var key = KeyOf(saveBranchKey, playerId, currentDate);
            if (_entries.TryGetValue(key, out var entry) &&
                (nowUtc ?? DateTimeOffset.UtcNow) - entry.StoredAtUtc <= _maxAge)
            {
                profile = entry.Profile;
                return true;
            }

            if (entry is not null)
            {
                _entries.Remove(key);
            }
        }

        profile = new PlayerSnapshot();
        return false;
    }

    public void Set(string saveBranchKey, int playerId, string currentDate, PlayerSnapshot profile,
        DateTimeOffset? nowUtc = null)
    {
        if (string.IsNullOrWhiteSpace(saveBranchKey) || playerId <= 0)
        {
            return;
        }

        lock (_gate)
        {
            _entries[KeyOf(saveBranchKey, playerId, currentDate)] = new Entry(profile, nowUtc ?? DateTimeOffset.UtcNow);
        }
    }

    public void InvalidateBranch(string saveBranchKey)
    {
        lock (_gate)
        {
            var prefix = (saveBranchKey ?? string.Empty) + "|";
            foreach (var key in _entries.Keys.Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                _entries.Remove(key);
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    private static string KeyOf(string saveBranchKey, int playerId, string currentDate) =>
        $"{saveBranchKey}|{playerId}|{currentDate}";

    private sealed record Entry(PlayerSnapshot Profile, DateTimeOffset StoredAtUtc);
}
