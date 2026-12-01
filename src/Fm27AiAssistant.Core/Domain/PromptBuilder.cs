using System.Text;
using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Skills;

namespace Fm27AiAssistant.Core.Domain;

public sealed record PromptBuildResult(List<LlmMessage> Messages, ContextMetrics Metrics);

public static class PromptBuilder
{
    public const int MaxHistoryAssistantTurnChars = 500;
    public const int MaxHistoryUserTurnChars = 400;
    public const int MaxTotalHistoryChars = 2400;
    public const int MaxActiveHistoryMessages = 8;
    public const int MaxGlobalPreferenceChars = 500;
    public const int MaxSavePreferenceChars = 250;

    private static readonly Regex ProposalFenceRegex = new(
        @"```fm27-proposals[\s\S]*?```",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TableSeparatorRegex = new(
        @"^\|?[\s:]*-{2,}[\s:]*(\|[\s:]*-{2,}[\s:]*)+\|?$",
        RegexOptions.Compiled);

    private static readonly Regex MultiBlankLinesRegex = new(
        @"\n{3,}",
        RegexOptions.Compiled);

    public static List<LlmMessage> BuildMessages(
        GameSnapshot snapshot,
        SaveMemoryDocument memory,
        AssistantTurnRequest request,
        bool isEnglish = false) =>
        BuildPrompt(snapshot, memory, request, isEnglish).Messages;

    public static PromptBuildResult BuildPrompt(
        GameSnapshot snapshot,
        SaveMemoryDocument memory,
        AssistantTurnRequest request,
        bool isEnglish = false,
        GlobalPreferencesStore? globalPreferences = null)
    {
        var focusScope = DetermineFocusScope(snapshot, request.TopicHint, request.UserMessage);
        var systemText = BuildSystemPrompt(isEnglish);
        var contextText = BuildGroundedContext(snapshot, memory, request.TopicHint, request.UserMessage, focusScope, isEnglish, globalPreferences);
        var contextMessage = isEnglish
            ? $"[LIVE FM27 CONTEXT]\n{contextText}"
            : $"【当前 FM27 实机上下文】\n{contextText}";
        return BuildWithHistory(snapshot, memory, request, isEnglish, focusScope, systemText, contextMessage);
    }

    public static PromptBuildResult BuildAgentInitialPrompt(GameSnapshot headerSnapshot, SaveMemoryDocument memory,
        AssistantTurnRequest request, IReadOnlyList<SkillMetadata> skills, bool isEnglish,
        GlobalPreferencesStore? globalPreferences = null)
    {
        var index = string.Join(" · ", skills.Take(24).Select(s => $"{s.Name} ({s.Description})"));
        var system = isEnglish
            ? "You are the FM27 in-game assistant. Reply in English. Use tools for current facts and cite the in-game evidence. Batch independent reads and load relevant skills on demand. Write out the requested rows from current tool results. Never copy omitted-table markers from compressed dialogue. Use propose_* for game changes and report that staged actions await confirmation. Only update memory when the player explicitly asks to remember a preference, note or watch item. Identify missing data."
            : "你是 FM27 游戏内助教。用中文答复，用工具获取实机证据并引用。并行查询独立数据，按需加载相关技能。用本轮工具结果逐项列出玩家要求的资料，勿复用历史摘要中的「表格略」占位符。改游戏用 propose_*，暂存后明确等待玩家确认。仅在玩家明确要求记住偏好、备注或跟踪事项时才更新记忆。明确缺失数据。";
        system += isEnglish
            ? "\nPreference scopes: call update_save_memory(scope=\"global\") only when the player says global / all saves / from now on everywhere; call update_save_memory(scope=\"save\") when the player says this save / this club / here. Save preferences override conflicting global AGENTS.md rules. Never write memory without an explicit player request."
            : "\n偏好作用域：玩家说「全局 / 所有存档 / 以后通用」时才调用 update_save_memory(scope=\"global\")；玩家说「当前档 / 这支球队 / 本档」时调用 update_save_memory(scope=\"save\")。当前档偏好与全局 AGENTS.md 冲突时以当前档优先。玩家未明确要求时绝不写记忆。";
        system += $"\n{(isEnglish ? "Available skills" : "可用技能")} · {index}";
        return BuildWithHistory(headerSnapshot, memory, request, isEnglish,
            DetermineFocusScope(headerSnapshot, request.TopicHint, request.UserMessage), system,
            BuildWorldHeader(headerSnapshot, memory, isEnglish, globalPreferences));
    }

    internal static string BuildWorldHeader(GameSnapshot s, SaveMemoryDocument memory, bool english,
        GlobalPreferencesStore? globalPreferences = null, bool includeTactic = true)
    {
        var text = new StringBuilder();
        text.AppendLine(english
            ? $"[FM27] {s.Save.ClubName} / {s.Save.ManagerName} · {s.CurrentDate} · {s.ContinueFlowState}/{s.ActiveScreen} · During match: {s.Match.IsDuringMatch}"
            : $"【FM27】{s.Save.ClubName} / {s.Save.ManagerName} · {s.CurrentDate} · {s.ContinueFlowState}/{s.ActiveScreen} · 比赛中 {s.Match.IsDuringMatch}");
        if (s.Match.IsDuringMatch)
            text.AppendLine($"{s.Match.HomeTeam} {s.Match.HomeScore}-{s.Match.AwayScore} {s.Match.AwayTeam} · {s.Match.Minute}' · {s.Match.Period}");
        else if (s.NextOpponent?.OpponentName is { Length: > 0 } team)
            text.AppendLine(english ? $"Next: {team}" : $"下场对手 {team}");

        var tactic = s.Tactic;
        if (includeTactic && s.Save.IsLoaded)
        {
            text.AppendLine(string.IsNullOrWhiteSpace(tactic.InPossessionFormation) && string.IsNullOrWhiteSpace(tactic.TacticName)
                ? (english ? "Tactic: no initialized tactic observed." : "战术：未读到已初始化战术。")
                : $"#{tactic.ActiveSlot} {tactic.TacticName} · IP {tactic.InPossessionFormation} / OOP {tactic.OutOfPossessionFormation}");
            if (tactic.NeedsSetPieceSetup)
                text.AppendLine(english ? "Set pieces require setup." : "定位球待初始化。");
        }

        var globalExcerpt = BuildGlobalPreferenceExcerpt(globalPreferences, MaxGlobalPreferenceChars);
        if (globalExcerpt.Length > 0)
            text.AppendLine($"{(english ? "Global AGENTS.md" : "全局 AGENTS.md")} · {globalExcerpt.Replace('\n', ' ')}");
        var savePreferences = BuildSavePreferenceExcerpt(memory, MaxSavePreferenceChars);
        if (savePreferences.Length > 0)
            text.AppendLine($"{(english ? "This save (overrides global)" : "本档偏好（优先于全局）")} · {savePreferences.Replace('\n', ' ')}");
        var plans = string.Join(" · ", memory.ConfirmedPlans.TakeLast(3).Select(p => TrimHeader(p.Title, 36)));
        if (plans.Length > 0) text.AppendLine($"{(english ? "Confirmed plans" : "已确认方案")} · {plans}");
        if (!string.IsNullOrWhiteSpace(memory.RollingSummary))
            text.AppendLine($"{(english ? "Recent summary" : "早期摘要")} · {TrimHeader(memory.RollingSummary, 150)}");
        return text.ToString().TrimEnd();
    }

    private static string TrimHeader(string text, int length) =>
        text.Length <= length ? text : text[..length] + "…";

    private static PromptBuildResult BuildWithHistory(GameSnapshot snapshot, SaveMemoryDocument memory, AssistantTurnRequest request,
        bool isEnglish, ContextFocusScope focusScope, string systemText, string contextMessage)
    {
        var messages = new List<LlmMessage>
        {
            new("system", systemText),
            new("user", contextMessage)
        };

        var startIndex = Math.Clamp(memory.ActiveConversationStartIndex, 0, memory.RecentConversation.Count);
        var activeTurns = memory.RecentConversation.Skip(startIndex).ToList();
        var currentStageTag = ResolveStageTag(snapshot);

        // Select recent turns from the active window within MaxActiveHistoryMessages & MaxTotalHistoryChars.
        var selectedReversed = new List<LlmMessage>();
        var historyChars = 0;

        for (var i = activeTurns.Count - 1; i >= 0 && selectedReversed.Count < MaxActiveHistoryMessages; i--)
        {
            var turn = activeTurns[i];
            if (turn.Role is not ("user" or "assistant") || string.IsNullOrWhiteSpace(turn.Content))
            {
                continue;
            }

            var compressed = CompressHistoricalTurnContent(turn.Role, turn.Content, isEnglish);
            var transitionPrefix = BuildTransitionPrefix(turn, snapshot.CurrentDate, currentStageTag, isEnglish);
            var finalContent = string.IsNullOrEmpty(transitionPrefix)
                ? compressed
                : $"{transitionPrefix}\n{compressed}";

            // Always allow at least the last 2 messages (1 full turn) so immediate follow-ups stay coherent.
            if (selectedReversed.Count >= 2 && historyChars + finalContent.Length > MaxTotalHistoryChars)
            {
                break;
            }

            selectedReversed.Add(new LlmMessage(turn.Role, finalContent));
            historyChars += finalContent.Length;
        }

        selectedReversed.Reverse();
        messages.AddRange(selectedReversed);

        var userMessage = request.UserMessage ?? string.Empty;
        messages.Add(new LlmMessage("user", userMessage));

        var totalChars = systemText.Length + contextMessage.Length + historyChars + userMessage.Length;
        var estimatedTokens = EstimateTokenCount(systemText)
            + EstimateTokenCount(contextMessage)
            + selectedReversed.Sum(m => EstimateTokenCount(m.Content))
            + EstimateTokenCount(userMessage);

        var hasRollingSummary = !string.IsNullOrWhiteSpace(memory.RollingSummary);
        var metrics = new ContextMetrics
        {
            FocusScope = focusScope,
            SystemChars = systemText.Length,
            SnapshotContextChars = contextMessage.Length,
            HistoryChars = historyChars,
            TotalChars = totalChars,
            EstimatedTokens = estimatedTokens,
            ActiveHistoryMessageCount = activeTurns.Count,
            IncludedHistoryMessageCount = selectedReversed.Count,
            HasRollingSummary = hasRollingSummary,
            RollingSummaryTurnCount = hasRollingSummary ? memory.RollingSummaryTurnCount : 0,
            RollingSummaryChars = hasRollingSummary ? memory.RollingSummary.Length : 0,
            IsContextLarge = estimatedTokens >= 3200 || activeTurns.Count >= 10
        };

        return new PromptBuildResult(messages, metrics);
    }

    public static ContextFocusScope DetermineFocusScope(GameSnapshot snapshot, string? topicHint, string? userMessage)
    {
        var hint = (topicHint ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(hint) && hint != "auto")
        {
            if (hint.Contains("live")) return ContextFocusScope.LiveMatch;
            if (hint.Contains("post")) return ContextFocusScope.PostMatch;
            if (hint.Contains("train")) return ContextFocusScope.Training;
            if (hint.Contains("person") || hint.Contains("scout") || hint.Contains("staff") || hint.Contains("dev") || hint.Contains("squad"))
                return ContextFocusScope.Personnel;
            if (hint.Contains("pre") || hint.Contains("tactic") || hint.Contains("setpiece") || hint.Contains("lineup"))
                return ContextFocusScope.PreMatch;
        }

        var msg = (userMessage ?? string.Empty).Trim().ToLowerInvariant();

        var asksPostMatch = ContainsAny(msg, "复盘", "赛后", "上一场", "上场", "上轮", "post-match", "postmatch", "last match", "match review");
        var asksTraining = ContainsAny(msg, "训练", "个人训练", "双赛", "赛程负荷", "恢复日", "training", "schedule", "intensity", "individual focus", "double gameweek");
        var asksPersonnel = ContainsAny(msg, "球探", "引援", "转会", "买人", "签人", "职员", "教练组", "教练团队", "续约", "合同", "青训", "外租", "预算", "工资", "薪资", "复查", "名单", "人员", "财务",
            "scout", "transfer", "signing", "staff", "coach", "contract", "renew", "youth", "loan", "budget", "wage", "watchlist", "review next month", "squad audit");
        var asksPreMatch = ContainsAny(msg, "战术", "阵型", "首发", "排阵", "定位球", "对手", "轮换", "赛前", "初始化", "有球", "无球", "角色",
            "tactic", "formation", "lineup", "starter", "set piece", "opponent", "rotation", "pre-match", "prematch", "in possession", "out of possession");
        var asksLive = ContainsAny(msg, "临场", "微调", "换人", "逼抢", "拖延", "稳守", "半场", "比分", "红牌", "黄牌", "领先", "落后",
            "live", "tweak", "substitution", "pressing", "time wasting", "protect lead", "halftime", "score");

        // During a live match, stay locked to LiveMatch unless the player explicitly asks about off-pitch topics.
        if (snapshot.Match.IsDuringMatch)
        {
            if (asksPersonnel && !asksLive) return ContextFocusScope.Personnel;
            if (asksTraining && !asksLive) return ContextFocusScope.Training;
            return ContextFocusScope.LiveMatch;
        }

        if (asksPostMatch) return ContextFocusScope.PostMatch;
        if (asksTraining && !asksPreMatch) return ContextFocusScope.Training;
        if (asksPersonnel && !asksPreMatch) return ContextFocusScope.Personnel;
        if (asksPreMatch) return ContextFocusScope.PreMatch;
        if (asksLive) return ContextFocusScope.LiveMatch;

        // Fallback to active FM27 screen / game stage.
        var screen = (snapshot.ActiveScreen ?? string.Empty).ToLowerInvariant();
        if (screen.Contains("train")) return ContextFocusScope.Training;
        if (screen.Contains("scout") || screen.Contains("staff") || screen.Contains("transfer") || screen.Contains("squad"))
            return ContextFocusScope.Personnel;
        if (screen.Contains("tactic") || screen.Contains("setpiece"))
            return ContextFocusScope.PreMatch;

        if (snapshot.NextOpponent is not null) return ContextFocusScope.PreMatch;
        if (snapshot.LastMatchReport is not null) return ContextFocusScope.PostMatch;
        return ContextFocusScope.General;
    }

    public static string ResolveStageTag(GameSnapshot snapshot)
    {
        if (!snapshot.Save.IsLoaded) return "MainMenu";
        if (snapshot.Match.IsDuringMatch) return "LiveMatch";
        if (snapshot.LastMatchReport is not null && snapshot.NextOpponent is null) return "PostMatch";
        var screen = (snapshot.ActiveScreen ?? string.Empty).ToLowerInvariant();
        if (screen.Contains("train")) return "Training";
        if (snapshot.NextOpponent is not null) return "PreMatch";
        return "SquadManagement";
    }

    public static string FormatFocusScopeLabel(ContextFocusScope scope, bool isEnglish) =>
        scope switch
        {
            ContextFocusScope.LiveMatch => isEnglish ? "LiveMatch" : "临场",
            ContextFocusScope.PreMatch => isEnglish ? "PreMatch" : "赛前",
            ContextFocusScope.Training => isEnglish ? "Training" : "训练",
            ContextFocusScope.Personnel => isEnglish ? "Personnel" : "人事/球探",
            ContextFocusScope.PostMatch => isEnglish ? "PostMatch" : "赛后",
            _ => isEnglish ? "General" : "综合"
        };

    public static string CompressHistoricalTurnContent(string role, string content, bool isEnglish = false)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return string.Empty;
        }

        var cleaned = ProposalFenceRegex.Replace(content, isEnglish ? "[action proposal omitted]" : "[提案JSON略]");
        var isAssistant = string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase);

        if (isAssistant)
        {
            cleaned = CollapseMarkdownTables(cleaned, isEnglish);
        }

        cleaned = MultiBlankLinesRegex.Replace(cleaned.Replace("\r\n", "\n"), "\n\n").Trim();

        var maxChars = isAssistant ? MaxHistoryAssistantTurnChars : MaxHistoryUserTurnChars;
        if (cleaned.Length <= maxChars)
        {
            return cleaned;
        }

        if (isAssistant)
        {
            var headLen = Math.Min(340, maxChars - 140);
            var tailLen = Math.Max(80, maxChars - headLen - 20);
            return $"{cleaned[..headLen].TrimEnd()}\n…({(isEnglish ? "earlier reply condensed" : "历史回复已精简")})…\n{cleaned[^tailLen..].TrimStart()}";
        }

        return cleaned[..(maxChars - 1)].TrimEnd() + "…";
    }

    public static int EstimateTokenCount(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var cjk = 0;
        var other = 0;
        foreach (var ch in text)
        {
            if (ch is (>= '\u4E00' and <= '\u9FFF') or (>= '\u3000' and <= '\u303F') or (>= '\uFF00' and <= '\uFFEF'))
            {
                cjk++;
            }
            else
            {
                other++;
            }
        }

        return (int)Math.Ceiling(cjk * 0.72 + other * 0.28);
    }

    public static string BuildGroundedContext(
        GameSnapshot snapshot,
        SaveMemoryDocument memory,
        string topicHint,
        string userMessage = "",
        ContextFocusScope? scopeOverride = null,
        bool isEnglish = false,
        GlobalPreferencesStore? globalPreferences = null)
    {
        var scope = scopeOverride ?? DetermineFocusScope(snapshot, topicHint, userMessage);
        var sb = new StringBuilder();
        sb.AppendLine($"存档分支Key: {snapshot.Save.SaveBranchKey} | 俱乐部: {snapshot.Save.ClubName} | 教练: {snapshot.Save.ManagerName} | 游戏日期: {snapshot.CurrentDate} | 版本: {snapshot.Save.GameVersion} | 语言: {snapshot.Save.Language}");
        sb.AppendLine($"流程状态: {snapshot.ContinueFlowState} | 当前页面: {snapshot.ActiveScreen} | 比赛中: {snapshot.Match.IsDuringMatch} | 上下文聚焦: {FormatFocusScopeLabel(scope, false)}");

        // 1. Live Match section (always included when during match)
        if (snapshot.Match.IsDuringMatch)
        {
            AppendLiveMatchSection(sb, snapshot);
        }

        // 2. Tactics section
        if (!string.IsNullOrWhiteSpace(snapshot.Tactic.TacticName))
        {
            if (scope is ContextFocusScope.PreMatch or ContextFocusScope.General ||
                (scope == ContextFocusScope.LiveMatch && snapshot.Match.KickoffLineup.Count == 0))
            {
                AppendFullTacticSection(sb, snapshot);
            }
            else
            {
                sb.AppendLine($"[战术摘要] 槽位{snapshot.Tactic.ActiveSlot} {snapshot.Tactic.TacticName} | 有球:{snapshot.Tactic.InPossessionFormation} 无球:{snapshot.Tactic.OutOfPossessionFormation} | 风格:{snapshot.Tactic.TacticalStyle} | 心态:{snapshot.Tactic.Mentality}");
            }
        }

        // 3. Next Opponent section
        if (snapshot.NextOpponent is { } opp && scope != ContextFocusScope.LiveMatch)
        {
            if (scope is ContextFocusScope.PreMatch or ContextFocusScope.General)
            {
                var styleNote = string.IsNullOrWhiteSpace(opp.TacticalStyle) ? string.Empty : $" 风格:{opp.TacticalStyle}";
                sb.AppendLine($"[下场对手] {opp.OpponentName} ({(opp.IsHomeMatch ? "主" : "客")}) {opp.Competition} {opp.MatchDate} | 有球/常用阵型:{opp.InPossessionFormation ?? "未知"} 无球:{opp.OutOfPossessionFormation ?? "未知"}{styleNote} 逼抢:{opp.PressingTendency ?? "未知"}");
                if (opp.RecentFormEvidence.Count > 0)
                {
                    sb.AppendLine("对手基础情报: " + string.Join(" | ", opp.RecentFormEvidence));
                }

                if (opp.MissingDataNotes.Count > 0)
                {
                    sb.AppendLine("对手情报缺失项: " + string.Join("；", opp.MissingDataNotes));
                }
            }
            else
            {
                sb.AppendLine($"[下场对手摘要] {opp.OpponentName} ({(opp.IsHomeMatch ? "主" : "客")}) {opp.Competition} {opp.MatchDate}");
            }
        }

        // 4. Squad section (pruned during LiveMatch when kickoff lineup is present)
        if (snapshot.Squad.Count > 0)
        {
            if (scope == ContextFocusScope.LiveMatch)
            {
                if (snapshot.Match.KickoffLineup.Count == 0)
                {
                    AppendSquadSection(sb, snapshot, maxPlayers: 14, personnelDetail: false);
                }
            }
            else if (scope == ContextFocusScope.Training)
            {
                AppendTrainingFitnessSquadSection(sb, snapshot, maxPlayers: 22);
            }
            else if (scope == ContextFocusScope.Personnel)
            {
                AppendSquadSection(sb, snapshot, maxPlayers: 28, personnelDetail: true);
            }
            else if (scope == ContextFocusScope.PreMatch)
            {
                AppendSquadSection(sb, snapshot, maxPlayers: 24, personnelDetail: false);
            }
            else if (scope == ContextFocusScope.General)
            {
                AppendSquadSection(sb, snapshot, maxPlayers: 18, personnelDetail: false);
            }
            else if (scope == ContextFocusScope.PostMatch)
            {
                var injuredCount = snapshot.Squad.Count(p => p.IsInjured);
                var lowFitCount = snapshot.Squad.Count(p => p.Condition is > 0 and < 80);
                sb.AppendLine($"[阵容摘要] 一线队共 {snapshot.Squad.Count} 人（伤病 {injuredCount} 人，体能<80% 共 {lowFitCount} 人）");
            }
        }

        // 4b. Global alerts (inbox, injuries, bans, loans, targets, training calendar)
        if (snapshot.Alerts.HasData)
        {
            AppendGlobalAlertsSection(sb, snapshot, isEnglish);
        }

        // 4c. On-screen omniscient focus (player card / visible recruitment row)
        if (snapshot.ScreenContext.FocusPlayer is { HasOmniscientProfile: true } focus)
        {
            AppendOmniscientFocusSection(sb, focus, isEnglish);
        }

        // 5. Training section
        if (snapshot.Training.WeeklySchedule.Count > 0 || snapshot.Training.IndividualPlans.Count > 0)
        {
            if (scope == ContextFocusScope.Training)
            {
                AppendFullTrainingSection(sb, snapshot, maxIndividualPlans: 16);
            }
            else if (scope == ContextFocusScope.General)
            {
                AppendFullTrainingSection(sb, snapshot, maxIndividualPlans: 8);
            }
            else if (scope is ContextFocusScope.PreMatch or ContextFocusScope.PostMatch)
            {
                sb.AppendLine($"[训练摘要] {snapshot.Training.WeekLabel} | 本周比赛数:{snapshot.Training.MatchesThisWeek} | 个人训练计划:{snapshot.Training.IndividualPlans.Count} 项");
            }
        }

        // 6. Scouting & Budgets section
        if (snapshot.Scouting.Candidates.Count > 0 || !string.IsNullOrWhiteSpace(snapshot.Scouting.TransferBudgetText))
        {
            if (scope == ContextFocusScope.Personnel)
            {
                AppendScoutingSection(sb, snapshot, maxCandidates: 10);
            }
            else if (scope == ContextFocusScope.General)
            {
                AppendScoutingSection(sb, snapshot, maxCandidates: 4);
            }
            else if (scope != ContextFocusScope.LiveMatch)
            {
                sb.AppendLine($"[预算摘要] 转会:{snapshot.Scouting.TransferBudgetText ?? "未知"} | 工资余量:{snapshot.Scouting.WageBudgetRemainingText ?? "未知"} | 球探:{snapshot.Scouting.ScoutingBudgetText ?? "未知"} | 候选:{snapshot.Scouting.Candidates.Count} 人");
            }
        }

        // 7. Staff section
        if (snapshot.Staff.CurrentStaff.Count > 0 || snapshot.Staff.CandidateStaff.Count > 0 || snapshot.Staff.CategoryCoverage.Count > 0)
        {
            if (scope == ContextFocusScope.Personnel)
            {
                AppendStaffSection(sb, snapshot, maxNotes: 14);
            }
            else if (scope == ContextFocusScope.General)
            {
                AppendStaffSection(sb, snapshot, maxNotes: 6);
            }
            else if (scope == ContextFocusScope.Training)
            {
                sb.AppendLine($"[职员摘要] 现有 {snapshot.Staff.CurrentStaff.Count} 人 | 预算:{snapshot.Staff.StaffBudgetSummary ?? "未知"}");
            }
        }

        // 8. Post-match unified timeline
        if (snapshot.LastMatchReport is { } report && scope != ContextFocusScope.LiveMatch)
        {
            if (scope is ContextFocusScope.PostMatch or ContextFocusScope.General)
            {
                var review = PostMatchDevelopmentAnalyzer.BuildUnifiedTimeline(report, memory.AppliedActions);
                sb.AppendLine($"[赛后复盘时间线] 对阵 {review.OpponentName} ({review.FinalScore})");
                foreach (var t in review.Timeline.Take(scope == ContextFocusScope.PostMatch ? 16 : 10))
                {
                    sb.AppendLine($"  - {t.Minute}' [{t.Source}] {t.Summary} {(t.ImpactNote is not null ? "(" + t.ImpactNote + ")" : "")}");
                }
            }
            else
            {
                sb.AppendLine($"[上场结果摘要] 对阵 {report.OpponentName} ({report.FinalScore})");
            }
        }

        // 9. Dual-layer long-term memory. Save-scoped preferences take precedence over global AGENTS.md.
        var globalExcerpt = BuildGlobalPreferenceExcerpt(globalPreferences, MaxGlobalPreferenceChars);
        if (globalExcerpt.Length > 0)
        {
            sb.AppendLine(isEnglish
                ? "[Global AGENTS.md coaching principles (cross-save, lower precedence)]"
                : "[全局 AGENTS.md 执教原则（跨存档，优先级低于本档）]");
            sb.AppendLine(globalExcerpt);
        }

        var saveExcerpt = BuildSavePreferenceExcerpt(memory, MaxSavePreferenceChars);
        if (saveExcerpt.Length > 0)
        {
            sb.AppendLine(isEnglish
                ? "[This save preferences/notes (takes precedence over global on conflicts)]"
                : "[本存档偏好/备注（与全局冲突时以本档为准）]");
            sb.AppendLine(saveExcerpt);
        }

        if (memory.Preferences.Count > 0)
        {
            sb.AppendLine(isEnglish
                ? "[Save preference count] " + memory.Preferences.Count
                : $"[本存档执教偏好条数] {memory.Preferences.Count}");
        }

        if (memory.ConfirmedPlans.Count > 0)
        {
            sb.AppendLine("[本存档近期已确认方案]");
            foreach (var p in memory.ConfirmedPlans.TakeLast(3))
            {
                sb.AppendLine($"  - ({p.GameDate}) [{p.Category}] {p.Title}: {p.Summary} {(p.ContingencyPlan is not null ? "| 预案:" + p.ContingencyPlan : "")}");
            }
        }

        if (memory.DevelopmentWatchlist.Count > 0 && scope is ContextFocusScope.Personnel or ContextFocusScope.PostMatch or ContextFocusScope.General)
        {
            var limit = scope == ContextFocusScope.Personnel ? 12 : 6;
            sb.AppendLine("[本存档青训/外租/续约跟踪]");
            foreach (var w in memory.DevelopmentWatchlist.TakeLast(limit))
            {
                sb.AppendLine($"  - [{w.Category}] {w.PlayerName}: {w.StatusSummary} -> {w.RecommendedAction} (复查:{w.ReviewDate})");
            }
        }

        // 10. Layer 4: Rolling summary of compacted earlier turns in this active conversation
        if (!string.IsNullOrWhiteSpace(memory.RollingSummary))
        {
            var dateSuffix = string.IsNullOrWhiteSpace(memory.RollingSummaryLastGameDate)
                ? string.Empty
                : $" (截至游戏日期 {memory.RollingSummaryLastGameDate})";
            sb.AppendLine(isEnglish
                ? $"[Earlier Conversation Summary ({memory.RollingSummaryTurnCount} condensed turns)]{dateSuffix}"
                : $"[本段早期对话压缩摘要（已压缩 {memory.RollingSummaryTurnCount} 轮）]{dateSuffix}");
            sb.AppendLine(memory.RollingSummary.Trim());
        }

        if (scope == ContextFocusScope.LiveMatch)
        {
            sb.AppendLine("[上下文裁剪说明] 当前处于临场模式，已自动省略非临场的训练/球探/职员/青训明细以保持低延迟与高聚焦。");
        }

        if (!string.IsNullOrWhiteSpace(topicHint) && topicHint != "auto")
        {
            sb.AppendLine($"[当前请求主题] {topicHint}");
        }

        return sb.ToString();
    }

    private static string BuildGlobalPreferenceExcerpt(GlobalPreferencesStore? store, int maxChars)
    {
        if (store is null)
        {
            return string.Empty;
        }

        try
        {
            return store.BuildPromptExcerpt(maxChars).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string BuildSavePreferenceExcerpt(SaveMemoryDocument memory, int maxChars)
    {
        var parts = new List<string>();
        if (memory.Preferences.Count > 0)
        {
            parts.Add(string.Join("；", memory.Preferences.Select(p => $"{p.Key}={p.Value}")));
        }

        if (!string.IsNullOrWhiteSpace(memory.SaveNotesMarkdown))
        {
            parts.Add(memory.SaveNotesMarkdown.Trim());
        }

        var text = string.Join("\n", parts).Trim();
        if (text.Length <= maxChars)
        {
            return text;
        }

        if (maxChars <= 0) return string.Empty;
        var cut = maxChars - 1;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut].TrimEnd() + "…";
    }

    /// <summary>
    /// Detects whether the current player message explicitly authorises an assistant memory write.
    /// The Agent tool layer uses this to refuse silent preference/notes/watch writes.
    /// </summary>
    public static bool HasExplicitMemoryWriteIntent(string? userMessage, string? scope = null, string? operation = null)
    {
        var msg = (userMessage ?? string.Empty).Trim().ToLowerInvariant();
        if (msg.Length == 0)
        {
            return false;
        }

        // Looking up the rules or discussing how to save them does not authorise a write.
        if (ContainsAny(msg, "如何保存", "怎么保存", "怎样保存", "能否查看", "如何删除", "怎么删除",
                "不要保存", "不要记住", "不用记住", "别记住", "别保存", "how to save", "how to remember",
                "how to delete", "don't remember", "do not remember", "don't save", "do not save"))
        {
            return false;
        }

        var persist = ContainsAny(msg, "记住", "记下", "记录", "保存", "写入", "存为", "设为", "添加偏好", "更新偏好") ||
            Regex.IsMatch(msg, @"\b(?:remember|save|record|store|note down|write down|append|set as)\b");
        var remove = ContainsAny(msg, "忘掉", "忘记", "删除", "移除") ||
            Regex.IsMatch(msg, @"\b(?:forget|remove|delete)\b");
        var track = ContainsAny(msg, "加入跟踪", "添加跟踪", "持续跟踪", "帮我跟踪", "请跟踪") ||
            Regex.IsMatch(msg, @"\b(?:track|monitor)\b");
        var normalizedScope = string.IsNullOrWhiteSpace(scope) ? "save" : scope.Trim().ToLowerInvariant();
        if (normalizedScope == "global")
        {
            var globalIntent = ContainsAny(msg,
                "全局", "所有档", "所有存档", "跨存档", "每个档", "以后所有", "通用", "global", "all saves", "every save",
                "across saves", "all careers");
            if (!globalIntent)
            {
                return false;
            }
        }
        else if (normalizedScope != "save")
        {
            return false;
        }

        return (operation ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "set_preference" or "append_note" => persist,
            "remove_preference" => remove,
            "upsert_watch" => track || persist && ContainsAny(msg, "跟踪", "观察", "外租", "青训", "续约", "watch", "loan", "youth", "contract"),
            "" => persist || remove || track,
            _ => false
        };
    }

    private static string BuildSystemPrompt(bool isEnglish)
    {
        var system = new StringBuilder();
        if (isEnglish)
        {
            system.AppendLine("You are the native in-game AI Assistant Manager for Football Manager 27.");
            system.AppendLine("Follow these strict rules:");
            system.AppendLine("1. Ground every recommendation in the live FM27 data provided below. Never fabricate unread attributes, injuries, scores, or contract figures.");
            system.AppendLine("2. When scouted player attributes are masked ranges (e.g., 11-14) or staff ratings are text descriptions, preserve that exact granularity and list missing scouting items.");
            system.AppendLine("3. Pre-match plans must separate In Possession (IP) and Out of Possession (OOP) roles and include at least 1 live tactical contingency.");
            system.AppendLine("4. You cannot directly edit the game; whenever recommending actionable in-game changes, append a fenced ```fm27-proposals JSON block so an interactive Confirm & Apply card renders directly under your reply in chat.");
            system.AppendLine("5. Supported step kinds: ToggleTeamTacticalTweak, ApplyPreMatchLineupSlot, ApplyPreMatchRole, ApplyPreMatchTacticSlot, ApplyPreMatchTeamInstruction, ApplyPlayerInstruction, SetTacticStyle, SetTacticMentality, SwitchTacticSlot, CopyTacticSlot, ClearTacticSlot, DeleteSavedTactic, ApplySetPieceRoutine, ApplyTeamTrainingSession, ApplyIndividualTraining, ClearIndividualTraining, InitializeTacticAndLineup, InitializeSetPieces.");
            system.AppendLine("6. Respond clearly and concisely in English, formatted for an in-game side drawer: use short headings, concise bullet points, and compact tables (max 3-4 short columns) rather than walls of text.");
            system.AppendLine("7. Treat [LIVE FM27 CONTEXT] as the authoritative current state; if older conversation turns carry an earlier date/stage marker, do not confuse them with the live state.");
            system.AppendLine("8. Only update assistant memory when the player explicitly asks to remember a preference, note or watch item. Use scope=global only for global/all-save wording and scope=save for this-save wording.");
            system.AppendLine("9. On conflicts between global AGENTS.md and this save's preferences, this save wins.");
            system.AppendLine("JSON example:");
            system.AppendLine("```fm27-proposals");
            system.AppendLine("[{\"category\":\"LiveMatch\",\"title\":\"Enable Ease Off Pressing\",\"rationale\":\"Protecting a lead with tired forwards\",\"steps\":[{\"kind\":\"ToggleTeamTacticalTweak\",\"title\":\"Enable Ease Off Pressing\",\"requiresDuringMatch\":true,\"parameters\":{\"tweakId\":\"EaseOffPressing\",\"turnOff\":\"false\"},\"diff\":{\"target\":\"Team Tweaks\",\"field\":\"Ease Off Pressing\",\"before\":\"Off\",\"after\":\"On\",\"reason\":\"Protect lead\"}}]}]");
            system.AppendLine("```");
        }
        else
        {
            system.AppendLine("你是《Football Manager 27》游戏内原生 AI 助教。");
            system.AppendLine("严格遵守以下规则：");
            system.AppendLine("1. 所有结论必须以提供的 FM27 实际读回数据为依据，严禁编造未读回的属性、伤情、比分或合同数字。");
            system.AppendLine("2. 若球探属性为区间（如 11-14）或职员属性为文字描述，必须原样保留粒度并标出待补查项。");
            system.AppendLine("3. 赛前排阵必须区分有球（In Possession）与无球（Out of Possession）职责，并给出至少 1 条临场变阵预案。");
            system.AppendLine("4. 你不能直接改写游戏；如需建议具体游戏内修改，请在回答末尾附加一个 ```fm27-proposals JSON 代码块，界面会在你的回复下方直接渲染可一键点击「确认并应用」的提案卡片（玩家无需切换标签页）。");
            system.AppendLine("5. 支持的 proposal step kind 值：ToggleTeamTacticalTweak, ApplyPreMatchLineupSlot, ApplyPreMatchRole, ApplyPreMatchTacticSlot, ApplyPreMatchTeamInstruction, ApplyPlayerInstruction, SetTacticStyle, SetTacticMentality, SwitchTacticSlot, CopyTacticSlot, ClearTacticSlot, DeleteSavedTactic, ApplySetPieceRoutine, ApplyTeamTrainingSession, ApplyIndividualTraining, ClearIndividualTraining, InitializeTacticAndLineup（新档自动建战术与快捷选人）, InitializeSetPieces（自动走完定位球创建向导）。");
            system.AppendLine("6. 输出面向游戏内侧边栏阅读：请保持简洁分点、小标题清晰，表格最多 3-4 个简短列，避免冗长铺陈。");
            system.AppendLine("7. 以【当前 FM27 实机上下文】为最新权威状态；若历史对话带有更早日期/阶段标记，切勿与当前实机状态混淆。");
            system.AppendLine("8. 仅在玩家明确要求记住偏好、备注或跟踪事项时才更新助教记忆。玩家说「全局 / 所有存档 / 以后通用」用 scope=global；说「当前档 / 这支球队 / 本档」用 scope=save。");
            system.AppendLine("9. 全局 AGENTS.md 与本档偏好冲突时，以本档偏好为准。");
            system.AppendLine("JSON 格式示例：");
            system.AppendLine("```fm27-proposals");
            system.AppendLine("[{\"category\":\"LiveMatch\",\"title\":\"启用降低逼抢\",\"rationale\":\"领先且前场体能下降\",\"steps\":[{\"kind\":\"ToggleTeamTacticalTweak\",\"title\":\"启用降低逼抢\",\"requiresDuringMatch\":true,\"parameters\":{\"tweakId\":\"EaseOffPressing\",\"turnOff\":\"false\"},\"diff\":{\"target\":\"团队微调\",\"field\":\"降低逼抢\",\"before\":\"未启用\",\"after\":\"启用\",\"reason\":\"稳守领先优势\"}}]}]");
            system.AppendLine("```");
        }

        return system.ToString();
    }

    private static string BuildTransitionPrefix(
        ConversationTurnRecord turn,
        string currentDate,
        string currentStageTag,
        bool isEnglish)
    {
        var dateChanged = !string.IsNullOrWhiteSpace(turn.GameDate)
            && !string.IsNullOrWhiteSpace(currentDate)
            && !string.Equals(turn.GameDate, currentDate, StringComparison.OrdinalIgnoreCase);

        var stageChanged = !string.IsNullOrWhiteSpace(turn.StageTag)
            && !string.IsNullOrWhiteSpace(currentStageTag)
            && !string.Equals(turn.StageTag, currentStageTag, StringComparison.OrdinalIgnoreCase);

        if (!dateChanged && !stageChanged)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(turn.GameDate)) parts.Add(turn.GameDate);
        if (!string.IsNullOrWhiteSpace(turn.StageTag)) parts.Add(turn.StageTag);
        var joined = string.Join(" · ", parts);
        return isEnglish ? $"[Prior Context: {joined}]" : $"[历史节点: {joined}]";
    }

    private static string CollapseMarkdownTables(string text, bool isEnglish)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder();
        var i = 0;
        while (i < lines.Length)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Contains('|') && i + 1 < lines.Length && TableSeparatorRegex.IsMatch(lines[i + 1].Trim()))
            {
                var rowCount = 0;
                i += 2;
                while (i < lines.Length && lines[i].Trim().Contains('|') && !string.IsNullOrWhiteSpace(lines[i]))
                {
                    rowCount++;
                    i++;
                }

                sb.AppendLine(isEnglish ? $"[table omitted: {rowCount} rows]" : $"[表格略：{rowCount} 行]");
                continue;
            }

            sb.AppendLine(lines[i]);
            i++;
        }

        return sb.ToString();
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        if (string.IsNullOrEmpty(haystack)) return false;
        foreach (var needle in needles)
        {
            if (haystack.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendLiveMatchSection(StringBuilder sb, GameSnapshot snapshot)
    {
        sb.AppendLine($"[临场状态] {snapshot.Match.HomeTeam} {snapshot.Match.HomeScore}-{snapshot.Match.AwayScore} {snapshot.Match.AwayTeam} | 第 {snapshot.Match.Minute}' ({snapshot.Match.Period}) | 播放中: {snapshot.Match.IsPlaying} | 暂停: {snapshot.Match.IsPaused}");
        if (!string.IsNullOrWhiteSpace(snapshot.Match.OpponentShapeNote))
        {
            sb.AppendLine($"对手变阵提示: {snapshot.Match.OpponentShapeNote}");
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Match.DugoutHint))
        {
            sb.AppendLine($"教练席提示: {snapshot.Match.DugoutHint}");
        }

        if (snapshot.Match.AvailableTeamTweaks.Count > 0)
        {
            sb.AppendLine("可用团队微调: " + string.Join(", ", snapshot.Match.AvailableTeamTweaks.Select(t => $"{t.TweakId}({t.DisplayName})")));
        }

        sb.AppendLine("已启用微调: " + (snapshot.Match.ActiveTeamTweaks.Count > 0 ? string.Join(", ", snapshot.Match.ActiveTeamTweaks) : "无"));
        sb.AppendLine("待生效微调: " + (snapshot.Match.PendingTeamTweaks.Count > 0 ? string.Join(", ", snapshot.Match.PendingTeamTweaks.Select(p => $"{p.Operation}:{p.TweakId}")) : "无"));

        if (snapshot.Match.KickoffLineup.Count > 0)
        {
            sb.AppendLine("场上实际阵容:");
            foreach (var p in snapshot.Match.KickoffLineup.Take(11))
            {
                sb.AppendLine($"  - #{p.PlayerId} {p.Name} ({p.Position}) 体能:{p.Condition?.ToString() ?? "?"}% 黄牌:{p.HasYellowCard} 评分:{p.AverageRating?.ToString("0.0") ?? "?"}");
            }
        }

        if (snapshot.Match.Bench.Count > 0)
        {
            sb.AppendLine("替补席:");
            foreach (var p in snapshot.Match.Bench.Take(9))
            {
                sb.AppendLine($"  - #{p.PlayerId} {p.Name} ({p.Position}) 体能:{p.Condition?.ToString() ?? "?"}%");
            }
        }

        if (snapshot.Match.RecentEvents.Count > 0)
        {
            sb.AppendLine("近期比赛事件:");
            foreach (var ev in snapshot.Match.RecentEvents.TakeLast(8))
            {
                sb.AppendLine($"  - {ev.Minute}' [{ev.EventType}/{ev.Team}] {ev.Summary}");
            }
        }
    }

    private static void AppendFullTacticSection(StringBuilder sb, GameSnapshot snapshot)
    {
        sb.AppendLine($"[战术] 槽位{snapshot.Tactic.ActiveSlot} {snapshot.Tactic.TacticName} | 有球:{snapshot.Tactic.InPossessionFormation} 无球:{snapshot.Tactic.OutOfPossessionFormation} | 风格:{snapshot.Tactic.TacticalStyle} | 心态:{snapshot.Tactic.Mentality} | 效能:{snapshot.Tactic.OverallEffectiveness ?? "?"}");
        foreach (var s in snapshot.Tactic.Starters.Take(11))
        {
            sb.AppendLine($"  - 槽位{s.SlotIndex} {s.PositionLabel}: {s.PlayerName ?? "空"} (有球:{s.InPossessionRole} / 无球:{s.OutOfPossessionRole} / 效能:{s.Effectiveness ?? "?"})");
        }

        if (snapshot.Tactic.Bench.Count > 0)
        {
            sb.AppendLine($"[已选替补席] 共 {snapshot.Tactic.Bench.Count} 人：");
            foreach (var b in snapshot.Tactic.Bench.Take(12))
            {
                var p = snapshot.Squad.FirstOrDefault(x =>
                    (b.PlayerId.HasValue && x.PlayerId == b.PlayerId.Value) ||
                    (!string.IsNullOrWhiteSpace(b.PlayerName) && string.Equals(x.Name, b.PlayerName, StringComparison.OrdinalIgnoreCase)));
                var extra = p is not null
                    ? $" ({p.Position}, 体能:{p.Condition?.ToString() ?? "?"}%, 锐度:{p.Sharpness?.ToString() ?? "?"}%)"
                    : string.Empty;
                sb.AppendLine($"  - {b.PositionLabel}: {b.PlayerName ?? "空"}{extra}");
            }
        }
    }

    private static void AppendSquadSection(StringBuilder sb, GameSnapshot snapshot, int maxPlayers, bool personnelDetail)
    {
        var shown = Math.Min(snapshot.Squad.Count, maxPlayers);
        sb.AppendLine($"[一线队阵容概览] 共 {snapshot.Squad.Count} 人（展示 {shown} 人）：");
        foreach (var p in snapshot.Squad.Take(maxPlayers))
        {
            var flags = new List<string>();
            if (p.IsInjured) flags.Add("伤");
            if (p.IsSuspended) flags.Add("停");
            if (p.IsIneligible) flags.Add("无资格");
            if (p.IsYouthProspect) flags.Add("青训");
            if (p.IsOnLoan) flags.Add($"外租:{p.LoanClub}");
            var flagStr = flags.Count > 0 ? " [" + string.Join(",", flags) + "]" : string.Empty;

            var omniscient = string.Join(" ", new[]
            {
                p.Fatigue is { } fatigue ? $"疲劳:{fatigue}" : null,
                p.OverallInjuryRisk is { } risk ? $"伤病风险指标 {risk}" : null,
                p.Personality is { Length: > 0 } personality ? $"性格:{personality}" : null,
                p.PerceivedPotential is { } potential ? $"感知潜力:{potential}" : null
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

            if (personnelDetail)
            {
                var wage = string.IsNullOrWhiteSpace(p.WageText) ? string.Empty : $" 薪资:{p.WageText}";
                var mins = p.MinutesPlayed.HasValue ? $" 出场:{p.MinutesPlayed}分" : string.Empty;
                sb.AppendLine($"  - #{p.PlayerId} {p.Name} {p.Age}岁 {p.Position} 合同:{p.ContractExpiry ?? "?"}{wage}{mins} 体能:{p.Condition?.ToString() ?? "?"} 角色:{p.BestRole ?? p.InPossessionRoleFit ?? "?"} 无球角色:{p.BestOopRole ?? "?"} {omniscient}{flagStr}");
            }
            else
            {
                sb.AppendLine($"  - #{p.PlayerId} {p.Name} {p.Age}岁 {p.Position} 体能:{p.Condition?.ToString() ?? "?"} 锐度:{p.Sharpness?.ToString() ?? "?"} 有球:{p.InPossessionRoleFit ?? p.BestRole ?? "?"} 无球:{p.OutOfPossessionRoleFit ?? p.BestOopRole ?? "?"} {omniscient}{flagStr}");
            }

            if (p.RiskNotes.Count > 0)
            {
                sb.AppendLine($"    隐患: {string.Join("；", p.RiskNotes.Take(2))}");
            }
        }
    }

    private static void AppendGlobalAlertsSection(StringBuilder sb, GameSnapshot snapshot, bool isEnglish)
    {
        var alerts = snapshot.Alerts;
        sb.AppendLine(isEnglish
            ? $"[Global alerts] unread:{Math.Max(alerts.UnreadMessages, alerts.PortalUnreadMessages)} injuries:{alerts.Injuries.Count} bans:{alerts.Bans.Count} loans:{alerts.PlayersOutOnLoan.Count} targets:{alerts.PlayerTargets.Count} available-for-training:{alerts.PlayersAvailableForTraining}"
            : $"[全局预警] 未读:{Math.Max(alerts.UnreadMessages, alerts.PortalUnreadMessages)} 伤病:{alerts.Injuries.Count} 停赛:{alerts.Bans.Count} 外租:{alerts.PlayersOutOnLoan.Count} 招募目标:{alerts.PlayerTargets.Count} 可训练:{alerts.PlayersAvailableForTraining}");

        if (alerts.Injuries.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Injuries: " : "  伤病: ") + string.Join("；", alerts.Injuries.Take(8)
                .Select(i => $"{i.PlayerName} {i.Description} {(i.ExpectedReturn is { Length: > 0 } ret ? $"(回归 {ret})" : string.Empty)}")));
        }

        if (alerts.Bans.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Bans: " : "  停赛: ") + string.Join("；", alerts.Bans.Take(8)
                .Select(b => $"{b.PlayerName} {b.Competition} {b.Description}")));
        }

        if (alerts.PlayersOutOnLoan.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Loans out: " : "  外租: ") + string.Join("；", alerts.PlayersOutOnLoan.Take(8)
                .Select(l => $"{l.Name}->{l.LoanClub}")));
            if (!string.IsNullOrWhiteSpace(alerts.DevelopmentLoanReportText))
            {
                sb.AppendLine($"  {(isEnglish ? "Loan report" : "外租报告")}: {alerts.DevelopmentLoanReportText}");
            }
        }

        if (alerts.DevelopmentOnesToWatch.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Ones to watch: " : "  重点观察: ") + string.Join("；", alerts.DevelopmentOnesToWatch.Take(6)
                .Select(p => $"{p.Name} {p.Position} {p.BestRole}")));
        }

        if (alerts.PlayerTargets.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Transfer targets: " : "  招募目标: ") + string.Join("；", alerts.PlayerTargets.Take(8)
                .Select(t => $"{t.Name} {t.Position} {t.ValueText}")));
        }

        if (alerts.DebtsAndLoans.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Debts/loans: " : "  债务/贷款: ") + string.Join("；", alerts.DebtsAndLoans.Take(6)));
        }

        if (alerts.CalendarSessions.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Calendar: " : "  训练日历: ") + string.Join("；", alerts.CalendarSessions.Take(10)
                .Select(s => $"{s.Date} {s.SessionName}{(s.IsMatchSlot ? "[比赛]" : s.IsRecoverySlot ? "[恢复]" : string.Empty)}")));
        }

        if (alerts.MissingDataNotes.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Missing: " : "  缺失: ") + string.Join("；", alerts.MissingDataNotes));
        }
    }

    private static void AppendOmniscientFocusSection(StringBuilder sb, PlayerSnapshot player, bool isEnglish)
    {
        sb.AppendLine(isEnglish ? $"[Omniscient focus] {player.Name} (#{player.PlayerId})" : $"[全知聚焦] {player.Name} (#{player.PlayerId})");
        if (player.Attributes.Count > 0)
        {
            sb.AppendLine("  " + string.Join(" · ", player.Attributes.Take(20).Select(a => $"{a.Key}:{a.Value.FormatDisplay()}")));
        }

        if (player.HiddenAttributes.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Hidden: " : "  隐藏: ") + string.Join(" · ", player.HiddenAttributes.Select(a => $"{a.Key}:{a.Value.FormatDisplay()}")));
        }

        if (player.PositionalAbilities.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Positions: " : "  位置: ") + string.Join(" · ", player.PositionalAbilities.Select(a => $"{a.Key}:{a.Value.FormatDisplay()}")));
        }

        if (player.RiskNotes.Count > 0)
        {
            sb.AppendLine((isEnglish ? "  Risks: " : "  隐患: ") + string.Join("；", player.RiskNotes));
        }
    }

    private static void AppendTrainingFitnessSquadSection(StringBuilder sb, GameSnapshot snapshot, int maxPlayers)
    {
        sb.AppendLine($"[一线队体能与伤停] 共 {snapshot.Squad.Count} 人（展示 {Math.Min(snapshot.Squad.Count, maxPlayers)} 人）：");
        foreach (var p in snapshot.Squad.Take(maxPlayers))
        {
            var injury = p.IsInjured ? " [伤]" : string.Empty;
            var youth = p.IsYouthProspect ? " [青训]" : string.Empty;
            sb.AppendLine($"  - #{p.PlayerId} {p.Name} {p.Age}岁 {p.Position} 体能:{p.Condition?.ToString() ?? "?"}% 锐度:{p.Sharpness?.ToString() ?? "?"}%{injury}{youth}");
        }
    }

    private static void AppendFullTrainingSection(StringBuilder sb, GameSnapshot snapshot, int maxIndividualPlans)
    {
        sb.AppendLine($"[训练] {snapshot.Training.WeekLabel} | 本周比赛数:{snapshot.Training.MatchesThisWeek} | 职员委托:{snapshot.Training.IsDelegatedToStaff}");
        foreach (var slot in snapshot.Training.WeeklySchedule.Take(21))
        {
            sb.AppendLine($"  - {slot.DayOfWeek} 时段{slot.SlotIndex + 1}: {slot.SessionName} {(slot.IsMatchSlot ? "[比赛]" : slot.IsRecoverySlot ? "[恢复]" : "")}");
        }

        foreach (var ind in snapshot.Training.IndividualPlans.Take(maxIndividualPlans))
        {
            sb.AppendLine($"  - 个人训练 #{ind.PlayerId} {ind.PlayerName}: 角色={ind.PositionRoleFocus} 额外={ind.AdditionalFocus} 强度={ind.Intensity}");
        }
    }

    private static void AppendScoutingSection(StringBuilder sb, GameSnapshot snapshot, int maxCandidates)
    {
        sb.AppendLine($"[引援与球探] 转会预算:{snapshot.Scouting.TransferBudgetText ?? "未知"} | 工资余量:{snapshot.Scouting.WageBudgetRemainingText ?? "未知"} | 球探预算:{snapshot.Scouting.ScoutingBudgetText ?? "未知"}");
        foreach (var item in PersonnelAnalyzer.RankScoutingCandidates(snapshot.Scouting).Take(maxCandidates))
        {
            sb.AppendLine($"  - 候选 {item.Name} ({item.RoleSummary}, 评分:{item.TraceableScore}): {item.InPossessionEvidence} | {item.OutOfPossessionEvidence} | {item.BudgetAndEligibilityNote} | 缺失:{string.Join(";", item.MissingScoutOrDataItems)}");
        }
    }

    private static void AppendStaffSection(StringBuilder sb, GameSnapshot snapshot, int maxNotes)
    {
        sb.AppendLine($"[职员] 预算:{snapshot.Staff.StaffBudgetSummary ?? "未知"}");
        foreach (var note in PersonnelAnalyzer.SummarizeStaffGaps(snapshot.Staff).Take(maxNotes))
        {
            sb.AppendLine($"  - {note}");
        }
    }
}
