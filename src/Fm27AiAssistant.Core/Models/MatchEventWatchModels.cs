namespace Fm27AiAssistant.Core.Models;

public static class MatchEventWatchKinds
{
    public const string Goal = "goal";
    public const string RedCard = "red_card";
    public const string YellowCard = "yellow_card";
    public const string Injury = "injury";
    public const string Fatigue = "fatigue";
    public const string DugoutAdvice = "dugout_advice";
    public const string HalfTime = "half_time";
    public const string FullTime = "full_time";
    public const string PhaseChange = "phase_change";
    public const string TacticsPanelOpened = "tactics_panel_opened";
    public const string DialogOpened = "dialog_opened";
    public const string DialogReopened = "dialog_reopened";
    public const string InjuryDialog = "injury_dialog";
    public const string MatchPaused = "match_paused";
    public const string MinuteCheckpoint = "minute_checkpoint";

    public static readonly string[] All =
    [
        Goal,
        RedCard,
        YellowCard,
        Injury,
        Fatigue,
        DugoutAdvice,
        HalfTime,
        FullTime,
        PhaseChange,
        TacticsPanelOpened,
        DialogOpened,
        DialogReopened,
        InjuryDialog,
        MatchPaused,
        MinuteCheckpoint
    ];

    /// <summary>
    /// Default high-signal match events (includes yellow_card; excludes dugout_advice unless explicitly subscribed).
    /// </summary>
    public static readonly string[] Default =
    [
        Goal,
        RedCard,
        YellowCard,
        Injury,
        Fatigue,
        HalfTime,
        FullTime,
        PhaseChange,
        TacticsPanelOpened,
        DialogOpened,
        DialogReopened,
        InjuryDialog,
        MatchPaused
    ];

    public static HashSet<string> ResolveWatchSet(IEnumerable<string>? requested)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (requested is not null)
        {
            foreach (var raw in requested)
            {
                var trimmed = raw?.Trim();
                if (!string.IsNullOrEmpty(trimmed) && All.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    set.Add(trimmed.ToLowerInvariant());
            }
        }

        if (set.Count == 0)
        {
            foreach (var item in Default)
                set.Add(item);
        }

        return set;
    }
}

public sealed record LiveMatchEventRecord
{
    public long Seq { get; init; }
    public string MatchId { get; init; } = string.Empty;
    public int Minute { get; init; }
    public string Period { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string Severity { get; init; } = "info"; // critical, warning, info
    public string Team { get; init; } = string.Empty;
    public int? PlayerId { get; init; }
    public string? PlayerName { get; init; }
    public string Score { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public DateTimeOffset ObservedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record WaitForMatchEventRequest
{
    public long SinceSeq { get; init; }
    public List<string> WatchEvents { get; init; } = new();
    public int? UntilMinute { get; init; }
    public int? MinuteInterval { get; init; }
    public int FatigueThreshold { get; init; } = 68;
    public int FatigueMinMinute { get; init; } = 55;
    public int TimeoutSeconds { get; init; } = 25;
    public bool AutoPauseOnEvent { get; init; } = true;
    public bool ResumeFirst { get; init; }
    public bool IncludeLiveState { get; init; } = true;
}

public sealed record WaitForMatchEventResult
{
    public bool Ok { get; init; } = true;
    public bool Triggered { get; init; }
    public string Reason { get; init; } = string.Empty; // event, checkpoint, timeout, not_in_match, match_ended
    public long CursorSeq { get; init; }
    public bool PausedByTrigger { get; init; }
    public bool ResumedBeforeWait { get; init; }
    public bool IsDuringMatch { get; init; }
    public bool IsPaused { get; init; }
    public string MatchId { get; init; } = string.Empty;
    public string Period { get; init; } = string.Empty;
    public int Minute { get; init; }
    public string Score { get; init; } = string.Empty;
    public List<LiveMatchEventRecord> Events { get; init; } = new();
    public ActiveDialogSnapshot? ActiveDialog { get; init; }
    public MatchSnapshot? LiveMatch { get; init; }
    public string? Note { get; init; }
}

public sealed record MatchEventsQueryResult
{
    public bool Ok { get; init; } = true;
    public bool IsDuringMatch { get; init; }
    public string MatchId { get; init; } = string.Empty;
    public long CursorSeq { get; init; }
    public List<LiveMatchEventRecord> Events { get; init; } = new();
}
