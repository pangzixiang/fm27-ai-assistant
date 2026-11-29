using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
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
            var currentScreenSignals = candidates.Where(c => c.ScreenContextKind is not null)
                .Select(c => c.EventFingerprint).ToHashSet(StringComparer.Ordinal);
            foreach (var signal in state.Waiting.Values.ToArray())
            {
                var wrongStage = signal.MatchId is { } matchId
                    ? !snapshot.Match.IsDuringMatch || matchId != snapshot.Match.MatchId
                    : snapshot.Match.IsDuringMatch || mode != "all";
                var leftScreen = isFullSample && signal.ScreenContextKind is not null &&
                    !currentScreenSignals.Contains(signal.EventFingerprint);
                if (mode == "off" || wrongStage || leftScreen || now - signal.CreatedAtUtc > TimeSpan.FromMinutes(3))
                    state.Waiting.Remove(signal.EventFingerprint);
            }

            var emitted = new List<ProactiveEventSignal>();
            var nonMatchBatch = 0;
            foreach (var candidate in state.Waiting.Values
                         .OrderBy(c => c.Priority)
                         .ThenByDescending(c => c.MatchMinute ?? int.MinValue).ToArray())
            {
                if (string.IsNullOrWhiteSpace(candidate.EventFingerprint) || state.Fired.Contains(candidate.EventFingerprint))
                {
                    continue;
                }

                // A page-load burst can legitimately surface several independent global/on-screen alerts at once.
                // Match advice remains throttled by the normal cooldown to avoid spamming the dugout.
                var batchAllowed = !snapshot.Match.IsDuringMatch && candidate.MatchId is null && nonMatchBatch < 4 &&
                    candidate.Kind is ProactiveTriggerKind.GlobalInboxImportant or ProactiveTriggerKind.GlobalInjuryAlert or
                        ProactiveTriggerKind.GlobalBanAlert or ProactiveTriggerKind.GlobalContractExpiry or
                        ProactiveTriggerKind.GlobalLoanWatch or ProactiveTriggerKind.GlobalYouthWatch or
                        ProactiveTriggerKind.GlobalTransferOffer;
                var lastPush = candidate.Priority <= 1 ? state.LastUrgentPushUtc : state.LastNormalPushUtc;
                var cooldown = candidate.Priority <= 1
                    ? TimeSpan.FromSeconds(15)
                    : TimeSpan.FromSeconds(Math.Clamp(config.ProactiveCooldownSeconds, 15, 600));
                if (!batchAllowed && lastPush != DateTimeOffset.MinValue && now - lastPush < cooldown)
                {
                    continue;
                }

                state.Fired.Add(candidate.EventFingerprint);
                state.Waiting.Remove(candidate.EventFingerprint);
                if (batchAllowed)
                {
                    nonMatchBatch++;
                }
                else if (candidate.Priority <= 1)
                {
                    state.LastUrgentPushUtc = now;
                }
                else
                {
                    state.LastNormalPushUtc = now;
                }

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

        AddGlobalCandidates(snapshot, state, candidates, english);
        AddOnScreenCandidates(snapshot, candidates, english);
    }

    private static void AddGlobalCandidates(GameSnapshot snapshot, BranchState state,
        List<ProactiveEventSignal> candidates, bool english)
    {
        var branch = snapshot.Save.SaveBranchKey;
        var alerts = snapshot.Alerts;

        var unread = Math.Max(alerts.UnreadMessages, alerts.PortalUnreadMessages);
        var unreadMessages = alerts.UnreadMessageItems.Where(message => message.IsUnread).ToList();
        var offers = unreadMessages.Where(IsOfferNotice).ToList();
        foreach (var offer in offers)
        {
            var identity = string.IsNullOrWhiteSpace(offer.MessageId) || offer.MessageId == "0"
                ? StableHash(offer.Subject + "|" + offer.Sender).ToString()
                : offer.MessageId;
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"Offer|{identity}",
                Kind = ProactiveTriggerKind.GlobalTransferOffer,
                SaveBranchKey = branch,
                Priority = 2,
                Headline = english ? $"Transfer or loan offer · {offer.Subject}" : $"转会或租借报价 · {offer.Subject}",
                EvidenceSummary = string.Join(" · ", new[] { offer.Subject, offer.Sender }
                    .Where(value => !string.IsNullOrWhiteSpace(value)))
            });
        }

        var subjects = unreadMessages.Where(message => message.IsImportant != false && !IsOfferNotice(message))
            .Select(message => message.Subject).Where(subject => !string.IsNullOrWhiteSpace(subject)).Distinct().Take(3).ToList();
        if (subjects.Count > 0 || (unread > 0 && alerts.UnreadMessageItems.Count == 0))
        {
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"Inbox|{snapshot.CurrentDate}|{unread}|{StableHash(string.Join("|", subjects))}",
                Kind = ProactiveTriggerKind.GlobalInboxImportant,
                SaveBranchKey = branch,
                Priority = 2,
                Headline = english
                    ? $"Unread inbox · {unread} item(s)"
                    : $"收件箱要闻 · {unread} 条未读",
                EvidenceSummary = subjects.Count > 0
                    ? string.Join("；", subjects)
                    : (english ? "Unread counts are available globally; open the Portal to read message bodies." : "未读计数已免切页读取；消息正文需打开门户收件箱。")
            });
        }

        foreach (var injury in alerts.Injuries)
        {
            var player = FindPlayer(snapshot, injury.PlayerId, injury.PlayerName);
            var risks = player is null ? new List<string>() : PlayerRiskAnalyzer.DescribeHiddenRisks(player, english);
            var evidence = string.Join("；", new[]
            {
                injury.Description,
                injury.ExpectedReturn is { Length: > 0 } ret ? (english ? $"Expected return: {ret}" : $"预计回归：{ret}") : null,
                injury.DaysOut is { } days ? (english ? $"{days} day(s) out" : $"预计缺阵 {days} 天") : null
            }.Concat(risks).Where(s => !string.IsNullOrWhiteSpace(s)));
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"Injury|{injury.InjuryDate ?? snapshot.CurrentDate}|{injury.PlayerId}",
                Kind = ProactiveTriggerKind.GlobalInjuryAlert,
                SaveBranchKey = branch,
                PlayerId = injury.PlayerId,
                PlayerName = injury.PlayerName,
                Priority = 1,
                Headline = english ? $"Injury alert · {injury.PlayerName}" : $"伤病预警 · {injury.PlayerName}",
                EvidenceSummary = evidence
            });
        }

        foreach (var ban in alerts.Bans)
        {
            var evidence = string.Join("；", new[] { ban.Competition, ban.Scope, ban.Description,
                ban.MatchesRemaining is { Length: > 0 } remaining ? (english ? $"{remaining} match(es) remaining" : $"剩余 {remaining} 场") : null,
                ban.DaysRemaining is > 0 ? (english ? $"{ban.DaysRemaining} day(s) remaining" : $"剩余 {ban.DaysRemaining} 天") : null }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"Ban|{snapshot.CurrentDate}|{ban.PlayerId}|{StableHash(ban.Description)}",
                Kind = ProactiveTriggerKind.GlobalBanAlert,
                SaveBranchKey = branch,
                PlayerId = ban.PlayerId,
                PlayerName = ban.PlayerName,
                Priority = 2,
                Headline = english ? $"Suspension · {ban.PlayerName}" : $"停赛预警 · {ban.PlayerName}",
                EvidenceSummary = evidence
            });
        }

        if (DateTime.TryParse(snapshot.CurrentDate, out var today))
        {
            foreach (var player in snapshot.Squad.Where(p => !string.IsNullOrWhiteSpace(p.ContractExpiry)))
            {
                if (!DateTime.TryParse(player.ContractExpiry, out var expiry) || expiry < today || expiry > today.AddDays(180))
                {
                    continue;
                }

                var days = (expiry.Date - today.Date).Days;
                var window = days <= 7 ? 7 : days <= 30 ? 30 : days <= 90 ? 90 : 180;
                candidates.Add(new ProactiveEventSignal
                {
                    EventFingerprint = $"Contract|{player.PlayerId}|{expiry:yyyy-MM-dd}|{window}",
                    Kind = ProactiveTriggerKind.GlobalContractExpiry,
                    SaveBranchKey = branch,
                    PlayerId = player.PlayerId,
                    PlayerName = player.Name,
                    Priority = 3,
                    Headline = english ? $"Contract expiring · {player.Name}" : $"合同预警 · {player.Name}",
                    EvidenceSummary = english
                        ? $"{days} day(s) until expiry ({expiry:yyyy-MM-dd}); wage {player.WageText ?? "unknown"}."
                        : $"合同将于 {expiry:yyyy-MM-dd} 到期（约 {days} 天），当前薪资 {player.WageText ?? "未知"}。"
                });
            }
        }

        foreach (var youth in alerts.DevelopmentOnesToWatch.Where(player => player.PlayerId > 0))
        {
            var role = PlayerRiskAnalyzer.SummarizeRoleFit(youth, english);
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"Youth|{youth.PlayerId}",
                Kind = ProactiveTriggerKind.GlobalYouthWatch,
                SaveBranchKey = branch,
                PlayerId = youth.PlayerId,
                PlayerName = youth.Name,
                Priority = 3,
                Headline = english ? $"Youth player to watch · {youth.Name}" : $"青训重点观察 · {youth.Name}",
                EvidenceSummary = string.Join(" · ", new[] { youth.Name, youth.Position, role }
                    .Where(value => !string.IsNullOrWhiteSpace(value)))
            });
        }

        foreach (var loan in alerts.PlayersOutOnLoan.Where(loan =>
                     loan.ReportComments.Count > 0 || loan.Appearances is > 0))
        {
            candidates.Add(new ProactiveEventSignal
            {
                EventFingerprint = $"Loan|{loan.PlayerId}|{StableHash(loan.ReportSummary ?? loan.LoanClub)}",
                Kind = ProactiveTriggerKind.GlobalLoanWatch,
                SaveBranchKey = branch,
                PlayerId = loan.PlayerId,
                PlayerName = loan.Name,
                Priority = 3,
                Headline = english ? $"Loan watch · {loan.Name} ({loan.LoanClub})" : $"外租观察 · {loan.Name}（{loan.LoanClub}）",
                EvidenceSummary = loan.ReportSummary ?? (english ? alerts.DevelopmentLoanReportText ?? "Loan report available." : alerts.DevelopmentLoanReportText ?? "外租报告可读。")
            });
        }
    }

    private static bool IsOfferNotice(InboxMessageSnapshot message) =>
        new[] { "转会报价", "租借报价", "求租", "求购", "transfer offer", "loan offer", "transfer bid", "loan bid" }
            .Any(phrase => message.Subject.Contains(phrase, StringComparison.OrdinalIgnoreCase));

    private static void AddOnScreenCandidates(GameSnapshot snapshot,
        List<ProactiveEventSignal> candidates, bool english)
    {
        var context = snapshot.ScreenContext;
        if (context.Kind == "None" || !context.HasFocus)
        {
            return;
        }

        var branch = snapshot.Save.SaveBranchKey;
        var focus = context.FocusPlayer;
        var risks = focus is null ? new List<string>() : PlayerRiskAnalyzer.DescribeHiddenRisks(focus, english);
        switch (context.Kind)
        {
            case "PlayerCard" when focus is not null:
                candidates.Add(new ProactiveEventSignal
                {
                    EventFingerprint = $"Screen|{snapshot.CurrentDate}|PlayerCard|{focus.PlayerId}|{StableHash(focus.Name)}",
                    Kind = ProactiveTriggerKind.OnScreenPlayerCard,
                    SaveBranchKey = branch,
                    PlayerId = focus.PlayerId,
                    PlayerName = focus.Name,
                    ScreenContextKind = context.Kind,
                    Priority = 2,
                    Headline = english ? $"Player card · {focus.Name}" : $"球员档案 · {focus.Name}",
                    EvidenceSummary = BuildOnScreenEvidence(focus, risks, english)
                });
                break;
            case "Recruitment":
                var names = context.VisiblePlayers.Select(p => p.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Take(6).ToList();
                candidates.Add(new ProactiveEventSignal
                {
                    EventFingerprint = $"Screen|{snapshot.CurrentDate}|Recruitment|{StableHash(string.Join(",", names))}",
                    Kind = ProactiveTriggerKind.OnScreenRecruitment,
                    SaveBranchKey = branch,
                    PlayerId = focus?.PlayerId,
                    PlayerName = focus?.Name,
                    ScreenContextKind = context.Kind,
                    Priority = 3,
                    Headline = english ? $"Recruitment list · {names.Count} visible" : $"招募列表 · 当前可见 {names.Count} 人",
                    EvidenceSummary = names.Count == 0 ? string.Empty : string.Join("、", names) + (risks.Count > 0 ? "；" + string.Join("；", risks) : string.Empty)
                });
                break;
            case "StaffDatabase":
                var staff = context.VisibleStaffNames.Take(6).ToList();
                candidates.Add(new ProactiveEventSignal
                {
                    EventFingerprint = $"Screen|{snapshot.CurrentDate}|Staff|{StableHash(string.Join(",", staff))}",
                    Kind = ProactiveTriggerKind.OnScreenStaff,
                    SaveBranchKey = branch,
                    ScreenContextKind = context.Kind,
                    Priority = 3,
                    Headline = english ? $"Staff database · {staff.Count} visible" : $"职员库 · 当前可见 {staff.Count} 人",
                    EvidenceSummary = staff.Count == 0 ? string.Empty : string.Join("、", staff)
                });
                break;
            case "TrainingCalendar":
                candidates.Add(new ProactiveEventSignal
                {
                    EventFingerprint = $"Screen|{snapshot.CurrentDate}|Training|{StableHash(context.TrainingWeekLabel ?? string.Empty)}",
                    Kind = ProactiveTriggerKind.OnScreenTraining,
                    SaveBranchKey = branch,
                    ScreenContextKind = context.Kind,
                    Priority = 3,
                    Headline = english ? $"Training calendar · {context.TrainingWeekLabel ?? snapshot.CurrentDate}" : $"训练日历 · {context.TrainingWeekLabel ?? snapshot.CurrentDate}",
                    EvidenceSummary = english
                        ? "Preserve match, recovery and locked slots before editing the week."
                        : "编辑周课表前先保留比赛、恢复与锁定时段。"
                });
                break;
        }
    }

    private static string BuildOnScreenEvidence(PlayerSnapshot player, IReadOnlyList<string> risks, bool english)
    {
        var parts = new List<string>();
        if (player.Attributes.Count > 0)
        {
            parts.Add(english ? $"{player.Attributes.Count} explicit attributes" : $"{player.Attributes.Count} 项显性属性");
        }

        if (player.HiddenAttributes.Count > 0)
        {
            parts.Add(english ? $"{player.HiddenAttributes.Count} hidden attributes" : $"{player.HiddenAttributes.Count} 项隐藏属性");
        }

        if (player.PositionalAbilities.Count > 0)
        {
            parts.Add(english ? $"{player.PositionalAbilities.Count} positional abilities" : $"{player.PositionalAbilities.Count} 项位置能力");
        }

        if (!string.IsNullOrWhiteSpace(player.BestRole) || !string.IsNullOrWhiteSpace(player.BestOopRole))
        {
            parts.Add(PlayerRiskAnalyzer.SummarizeRoleFit(player, english) ?? string.Empty);
        }

        parts.AddRange(risks);
        return string.Join("；", parts.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    private static PlayerSnapshot? FindPlayer(GameSnapshot snapshot, int playerId, string? name)
    {
        var player = snapshot.Squad.FirstOrDefault(p =>
            (playerId > 0 && p.PlayerId == playerId) ||
            (!string.IsNullOrWhiteSpace(name) && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        if (player is not null)
        {
            return player;
        }

        var focus = snapshot.ScreenContext.FocusPlayer;
        return focus is not null &&
               ((playerId > 0 && focus.PlayerId == playerId) ||
                (!string.IsNullOrWhiteSpace(name) && focus.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            ? focus
            : null;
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
