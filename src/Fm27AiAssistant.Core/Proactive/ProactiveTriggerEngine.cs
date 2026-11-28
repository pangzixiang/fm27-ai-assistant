using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Localization;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Proactive;

/// <summary>
/// Deterministic event-delta engine for proactive advice. State and fingerprints are isolated by
/// SaveBranchKey so switching saves never leaks suggestions or suppresses legitimate new events.
/// </summary>
public sealed class ProactiveTriggerEngine
{
    private readonly object _gate = new();
    private readonly Dictionary<string, BranchState> _branches = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ProactiveEventSignal> Evaluate(
        GameSnapshot snapshot,
        AssistantConfig config,
        DateTimeOffset? nowUtc = null,
        bool isFullSample = true)
    {
        if (!snapshot.Save.IsLoaded) return Array.Empty<ProactiveEventSignal>();
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var mode = AssistantConfig.NormalizeProactiveAdviceMode(config.ProactiveAdviceMode);
        var branchKey = snapshot.Save.SaveBranchKey;
        var isEnglish = AssistantLanguage.IsEnglish(config.PreferredLanguage, snapshot.Save.Language);
        lock (_gate)
        {
            if (!_branches.TryGetValue(branchKey, out var state))
            {
                state = new BranchState();
                _branches[branchKey] = state;
            }

            var candidates = new List<ProactiveEventSignal>();
            if (mode != "off")
            {
                if (snapshot.Match.IsDuringMatch && !string.IsNullOrWhiteSpace(snapshot.Match.MatchId))
                {
                    AddMatchCandidates(snapshot, config, state, candidates, isFullSample, isEnglish);
                }

                if (mode == "all" && !snapshot.Match.IsDuringMatch && isFullSample)
                {
                    AddNonMatchCandidates(snapshot, state, candidates, isEnglish);
                }
            }

            foreach (var candidate in candidates)
            {
                if (!state.Fired.Contains(candidate.EventFingerprint))
                    state.Waiting.TryAdd(candidate.EventFingerprint, candidate with { CreatedAtUtc = now });
            }
            foreach (var signal in state.Waiting.Values.ToArray())
            {
                var wrongStage = signal.MatchId is { } matchId
                    ? !snapshot.Match.IsDuringMatch || matchId != snapshot.Match.MatchId
                    : snapshot.Match.IsDuringMatch || mode != "all";
                if (mode == "off" || wrongStage || now - signal.CreatedAtUtc > TimeSpan.FromMinutes(3))
                    state.Waiting.Remove(signal.EventFingerprint);
            }

            var emitted = new List<ProactiveEventSignal>();
            foreach (var candidate in state.Waiting.Values
                         .OrderBy(c => c.Priority)
                         .ThenByDescending(c => c.MatchMinute ?? int.MinValue).ToArray())
            {
                if (string.IsNullOrWhiteSpace(candidate.EventFingerprint) || state.Fired.Contains(candidate.EventFingerprint))
                {
                    continue;
                }

                var lastPush = candidate.Priority <= 1 ? state.LastUrgentPushUtc : state.LastNormalPushUtc;
                var cooldown = candidate.Priority <= 1
                    ? TimeSpan.FromSeconds(15)
                    : TimeSpan.FromSeconds(Math.Clamp(config.ProactiveCooldownSeconds, 15, 600));
                if (lastPush != DateTimeOffset.MinValue && now - lastPush < cooldown)
                {
                    continue;
                }

                state.Fired.Add(candidate.EventFingerprint);
                state.Waiting.Remove(candidate.EventFingerprint);
                if (candidate.Priority <= 1) state.LastUrgentPushUtc = now;
                else state.LastNormalPushUtc = now;
                emitted.Add(candidate with { CreatedAtUtc = now });
            }

            if (snapshot.Match.IsDuringMatch && !string.IsNullOrWhiteSpace(snapshot.Match.MatchId))
            {
                if (state.PreviousMatch?.MatchId != snapshot.Match.MatchId)
                    state.PreviousMatchEvents = Array.Empty<MatchEventEntry>();
                state.PreviousMatch = snapshot.Match;
                if (isFullSample) state.PreviousMatchEvents = snapshot.Match.RecentEvents;
            }
            else if (!snapshot.Match.IsDuringMatch)
            {
                state.PreviousMatch = null;
                state.PreviousMatchEvents = Array.Empty<MatchEventEntry>();
                if (isFullSample && snapshot.LastMatchReport is { } report)
                    state.PreviousLastMatchId = report.MatchId;
            }
            return emitted;
        }
    }

    /// <summary>Clears all per-branch state (used by diagnostics and branch-switch handling).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _branches.Clear();
        }
    }

    public void ResetBranch(string saveBranchKey)
    {
        lock (_gate)
        {
            _branches.Remove(saveBranchKey ?? string.Empty);
        }
    }

    private static void AddMatchCandidates(GameSnapshot snapshot, AssistantConfig config, BranchState state,
        List<ProactiveEventSignal> candidates, bool isFullSample, bool english)
    {
        var match = snapshot.Match;
        var branch = snapshot.Save.SaveBranchKey;
        var previous = state.PreviousMatch;

        if (previous is not null && previous.MatchId == match.MatchId &&
            (previous.HomeScore != match.HomeScore || previous.AwayScore != match.AwayScore))
        {
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"{match.MatchId}|Score|{match.HomeScore}-{match.AwayScore}",
                Kind = ProactiveTriggerKind.MatchScoreChanged,
                SaveBranchKey = branch,
                MatchId = match.MatchId,
                MatchMinute = match.Minute,
                Priority = 1,
                Headline = $"{(english ? "Score changed" : "比分变化")} · {match.HomeTeam} {match.HomeScore}-{match.AwayScore} {match.AwayTeam} · {match.Minute}'",
                EvidenceSummary = english
                    ? $"The score changed from {previous.HomeScore}-{previous.AwayScore} to {match.HomeScore}-{match.AwayScore}."
                    : $"比分由 {previous.HomeScore}-{previous.AwayScore} 变为 {match.HomeScore}-{match.AwayScore}。"
            });
        }

        if (isFullSample && previous is not null && previous.MatchId == match.MatchId)
        {
            var previousKeys = state.PreviousMatchEvents
                .Select(e => EventKey(e))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var ev in match.RecentEvents.Where(e => e.EventType.Equals("RedCard", StringComparison.OrdinalIgnoreCase)))
            {
                if (previousKeys.Contains(EventKey(ev)))
                {
                    continue;
                }

                candidates.Add(new ProactiveEventSignal
                {
                    EventFingerprint = $"{match.MatchId}|Red|{ev.Minute}|{ev.Summary}",
                    Kind = ProactiveTriggerKind.MatchRedCard,
                    SaveBranchKey = branch,
                    MatchId = match.MatchId,
                    MatchMinute = ev.Minute,
                    Priority = 1,
                    Headline = $"{(english ? "Red card" : "红牌")} · {ev.Minute}' {ev.Team} {ev.Summary}",
                    EvidenceSummary = english
                        ? $"A red card was recorded at {ev.Minute}' for {ev.Summary} ({ev.Team})."
                        : $"第 {ev.Minute} 分钟出现红牌：{ev.Summary}（{ev.Team}）。"
                });
            }
        }

        if (!string.Equals(previous?.Period, "HalfTime", StringComparison.OrdinalIgnoreCase) &&
            match.Period.Contains("HalfTime", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"{match.MatchId}|HalfTime",
                Kind = ProactiveTriggerKind.MatchHalfTime,
                SaveBranchKey = branch,
                MatchId = match.MatchId,
                MatchMinute = 45,
                Priority = 2,
                Headline = $"{(english ? "Half-time" : "半场")} · {match.HomeTeam} {match.HomeScore}-{match.AwayScore} {match.AwayTeam}",
                EvidenceSummary = english ? "Review fitness and bookings at half-time." : "比赛进入半场，可复核体能、黄牌风险与下半场计划。"
            });
        }

        var dugout = match.DugoutHint ?? string.Empty;
        if (dugout.Length > 0 && !string.Equals(dugout, previous?.DugoutHint, StringComparison.Ordinal))
        {
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"{match.MatchId}|Dugout|{StableHash(dugout)}",
                Kind = ProactiveTriggerKind.MatchDugoutHint,
                SaveBranchKey = branch,
                MatchId = match.MatchId,
                MatchMinute = match.Minute,
                Priority = 2,
                Headline = $"{(english ? "Dugout advice" : "教练席提示")} · {match.Minute}'",
                EvidenceSummary = dugout
            });
        }

        if (!isFullSample) return;
        var threshold = Math.Clamp(config.ProactiveFatigueThreshold, 50, 85);
        var tiredStarters = match.KickoffLineup
            .Where(p => p.Condition is >= 0 && p.Condition < threshold && !p.HasRedCard)
            .ToList();
        var hasCalmingTweak = match.ActiveTeamTweaks.Concat(match.PendingTeamTweaks
                .Where(p => p.Operation.Equals("Apply", StringComparison.OrdinalIgnoreCase))
                .Select(p => p.TweakId))
            .Any(id => id.Equals("PressLessAggressively", StringComparison.OrdinalIgnoreCase) ||
                       id.Equals("TakeABreather", StringComparison.OrdinalIgnoreCase));
        if (match.Minute >= 55 && tiredStarters.Count >= 2 && !hasCalmingTweak)
        {
            var bucket = match.Minute / 5 * 5;
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"{match.MatchId}|Fatigue|{bucket}",
                Kind = ProactiveTriggerKind.MatchFatigueDrop,
                SaveBranchKey = branch,
                MatchId = match.MatchId,
                MatchMinute = match.Minute,
                Priority = 2,
                Headline = english
                    ? $"Low fitness · {match.Minute}' · {tiredStarters.Count} players below {threshold}%"
                    : $"体能下降 · {match.Minute}' · {tiredStarters.Count} 名场上球员低于 {threshold}%",
                EvidenceSummary = string.Join("；", tiredStarters.Take(5).Select(p => $"{p.Name} {p.Condition}%"))
            });
        }

        var highPressure = match.ActiveTeamTweaks.Concat(match.PendingTeamTweaks
                .Where(p => p.Operation.Equals("Apply", StringComparison.OrdinalIgnoreCase))
                .Select(p => p.TweakId))
            .Any(id => id.Equals("PressAggressively", StringComparison.OrdinalIgnoreCase) ||
                       id.Equals("GetPhysical", StringComparison.OrdinalIgnoreCase));
        if (highPressure)
        {
            foreach (var ev in match.RecentEvents.Where(e => e.EventType.Equals("YellowCard", StringComparison.OrdinalIgnoreCase)))
            {
                var player = ev.PlayerId is { } id
                    ? match.KickoffLineup.FirstOrDefault(p => p.PlayerId == id)
                    : match.KickoffLineup.FirstOrDefault(p => p.Name.Equals(ev.Summary, StringComparison.OrdinalIgnoreCase));
                if (player is null || !IsDefensiveOrMidfield(player.Position))
                {
                    continue;
                }

                candidates.Add(new ProactiveEventSignal
                {
                    EventFingerprint = $"{match.MatchId}|YellowRisk|{player.PlayerId}",
                    Kind = ProactiveTriggerKind.MatchYellowCardRisk,
                    SaveBranchKey = branch,
                    MatchId = match.MatchId,
                    MatchMinute = ev.Minute,
                    Priority = 2,
                    Headline = $"{(english ? "Booking risk under high pressure" : "黄牌高压风险")} · {player.Name} ({player.Position})",
                    EvidenceSummary = english
                        ? $"{player.Name} was booked at {ev.Minute}' while an aggressive pressing or physical tweak is active."
                        : $"第 {ev.Minute} 分钟 {player.Name} 已吃黄牌，且当前启用高压逼抢/身体对抗微调。"
                });
            }
        }
    }

    private static void AddNonMatchCandidates(GameSnapshot snapshot, BranchState state,
        List<ProactiveEventSignal> candidates, bool english)
    {
        var branch = snapshot.Save.SaveBranchKey;
        var opponent = snapshot.NextOpponent?.OpponentName ?? string.Empty;

        var starters = snapshot.Tactic.Starters;
        if (snapshot.ContinueFlowState.Contains("SubmitTeam", StringComparison.OrdinalIgnoreCase) && starters.Count > 0)
        {
            var risky = starters.Where(s =>
            {
                var player = snapshot.Squad.FirstOrDefault(p =>
                    (s.PlayerId.HasValue && p.PlayerId == s.PlayerId.Value) ||
                    (!string.IsNullOrWhiteSpace(s.PlayerName) && p.Name.Equals(s.PlayerName, StringComparison.OrdinalIgnoreCase)));
                return player is not null && (player.IsInjured || player.IsSuspended || player.IsIneligible ||
                    player.Condition is >= 0 and < 75);
            }).ToList();
            if (risky.Count > 0)
            {
                candidates.Add(new ProactiveEventSignal
                {
                    EventFingerprint = $"PreMatch|{snapshot.CurrentDate}|{opponent}|LineupRisk",
                    Kind = ProactiveTriggerKind.PreMatchLineupRisk,
                    SaveBranchKey = branch,
                    Priority = 2,
                    Headline = $"{(english ? "Starting lineup risk" : "赛前首发风险")} · {opponent}",
                    EvidenceSummary = string.Join("；", risky.Take(5).Select(s => s.PlayerName ?? $"槽位{s.SlotIndex}"))
                });
            }
        }

        if (snapshot.Training.MatchesThisWeek >= 2)
        {
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"Training|{snapshot.Training.WeekLabel}|DGW",
                Kind = ProactiveTriggerKind.DoubleGameweekAlert,
                SaveBranchKey = branch,
                Priority = 3,
                Headline = $"{(english ? "Congested week" : "双赛周训练提醒")} · {snapshot.Training.WeekLabel}",
                EvidenceSummary = english ? $"{snapshot.Training.MatchesThisWeek} matches are scheduled this week."
                    : $"本周安排了 {snapshot.Training.MatchesThisWeek} 场比赛。"
            });
        }

        if (snapshot.LastMatchReport is { MatchId.Length: > 0 } report &&
            !string.Equals(report.MatchId, state.PreviousLastMatchId, StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"PostMatch|{report.MatchId}",
                Kind = ProactiveTriggerKind.PostMatchSummaryReady,
                SaveBranchKey = branch,
                Priority = 3,
                Headline = $"{(english ? "Match review ready" : "赛后复盘就绪")} · {report.OpponentName} {report.FinalScore}",
                EvidenceSummary = string.Join(" · ", report.DataHubSummary.Take(4).Select(entry => $"{entry.Key}: {entry.Value}"))
            });
        }
    }

    private static bool IsDefensiveOrMidfield(string position) =>
        position.TrimStart().StartsWith("D", StringComparison.OrdinalIgnoreCase) ||
        position.TrimStart().StartsWith("WB", StringComparison.OrdinalIgnoreCase) ||
        position.Contains("后卫", StringComparison.Ordinal) || position.Contains("后腰", StringComparison.Ordinal);

    private static string EventKey(MatchEventEntry entry) =>
        $"{entry.Minute}|{entry.EventType}|{entry.Team}|{entry.Summary}|{entry.PlayerId}";

    private static string StableHash(string text)
    {
        uint hash = 2166136261;
        foreach (var ch in text)
        {
            hash ^= ch;
            hash *= 16777619;
        }

        return hash.ToString("x8");
    }

    private sealed class BranchState
    {
        public MatchSnapshot? PreviousMatch { get; set; }
        public IReadOnlyList<MatchEventEntry> PreviousMatchEvents { get; set; } = Array.Empty<MatchEventEntry>();
        public string PreviousLastMatchId { get; set; } = string.Empty;
        public HashSet<string> Fired { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ProactiveEventSignal> Waiting { get; } = new(StringComparer.OrdinalIgnoreCase);
        public DateTimeOffset LastUrgentPushUtc { get; set; } = DateTimeOffset.MinValue;
        public DateTimeOffset LastNormalPushUtc { get; set; } = DateTimeOffset.MinValue;
    }
}
