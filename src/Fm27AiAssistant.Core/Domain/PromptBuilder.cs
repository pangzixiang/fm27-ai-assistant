using System.Text;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class PromptBuilder
{
    public static List<LlmMessage> BuildMessages(
        GameSnapshot snapshot,
        SaveMemoryDocument memory,
        AssistantTurnRequest request,
        bool isEnglish = false)
    {
        var system = new StringBuilder();
        if (isEnglish)
        {
            system.AppendLine("You are the native in-game AI Assistant Manager for Football Manager 27.");
            system.AppendLine("Follow these strict rules:");
            system.AppendLine("1. Ground every recommendation in the live FM27 data provided below. Never fabricate unread attributes, injuries, scores, or contract figures.");
            system.AppendLine("2. When scouted player attributes are masked ranges (e.g., 11-14) or staff ratings are text descriptions, preserve that exact granularity and list missing scouting items.");
            system.AppendLine("3. Pre-match plans must separate In Possession (IP) and Out of Possession (OOP) roles and include at least 1 live tactical contingency.");
            system.AppendLine("4. You cannot directly edit the game; whenever recommending actionable in-game changes, append a fenced ```fm27-proposals JSON block for player preview & confirmation.");
            system.AppendLine("5. Supported step kinds: ToggleTeamTacticalTweak, TogglePlayerTacticalTweak, ApplyPreMatchLineupSlot, ApplyPreMatchRole, ApplyPreMatchTacticSlot, ApplyPreMatchTeamInstruction, ApplyTeamTrainingSession, ApplyIndividualTraining, MakeMatchSubstitution.");
            system.AppendLine("6. Respond clearly and concisely in English.");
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
            system.AppendLine("4. 你不能直接改写游戏；如需建议具体游戏内修改，请在回答末尾附加一个 ```fm27-proposals JSON 代码块，由游戏内预览面板给玩家确认后再执行。");
            system.AppendLine("5. 支持的 proposal step kind 值：ToggleTeamTacticalTweak, TogglePlayerTacticalTweak, ApplyPreMatchLineupSlot, ApplyPreMatchRole, ApplyPreMatchTacticSlot, ApplyPreMatchTeamInstruction, ApplyTeamTrainingSession, ApplyIndividualTraining, MakeMatchSubstitution。");
            system.AppendLine("JSON 格式示例：");
            system.AppendLine("```fm27-proposals");
            system.AppendLine("[{\"category\":\"LiveMatch\",\"title\":\"启用降低逼抢\",\"rationale\":\"领先且前场体能下降\",\"steps\":[{\"kind\":\"ToggleTeamTacticalTweak\",\"title\":\"启用降低逼抢\",\"requiresDuringMatch\":true,\"parameters\":{\"tweakId\":\"EaseOffPressing\",\"turnOff\":\"false\"},\"diff\":{\"target\":\"团队微调\",\"field\":\"降低逼抢\",\"before\":\"未启用\",\"after\":\"启用\",\"reason\":\"稳守领先优势\"}}]}]");
            system.AppendLine("```");
        }

        var context = BuildGroundedContext(snapshot, memory, request.TopicHint);

        var messages = new List<LlmMessage>
        {
            new("system", system.ToString()),
            new("user", isEnglish
                ? $"[LIVE FM27 CONTEXT]\n{context}"
                : $"【当前 FM27 实机上下文】\n{context}")
        };

        // Include recent turns from THIS save branch only.
        foreach (var turn in memory.RecentConversation.TakeLast(6))
        {
            messages.Add(new LlmMessage(turn.Role, turn.Content));
        }

        messages.Add(new LlmMessage("user", request.UserMessage));
        return messages;
    }

    public static string BuildGroundedContext(GameSnapshot snapshot, SaveMemoryDocument memory, string topicHint)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"存档分支Key: {snapshot.Save.SaveBranchKey} | 俱乐部: {snapshot.Save.ClubName} | 教练: {snapshot.Save.ManagerName} | 游戏日期: {snapshot.CurrentDate} | 版本: {snapshot.Save.GameVersion} | 语言: {snapshot.Save.Language}");
        sb.AppendLine($"流程状态: {snapshot.ContinueFlowState} | 当前页面: {snapshot.ActiveScreen} | 比赛中: {snapshot.Match.IsDuringMatch}");

        if (snapshot.Match.IsDuringMatch)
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

            if (snapshot.Match.RecentEvents.Count > 0)
            {
                sb.AppendLine("近期比赛事件:");
                foreach (var ev in snapshot.Match.RecentEvents.TakeLast(8))
                {
                    sb.AppendLine($"  - {ev.Minute}' [{ev.EventType}/{ev.Team}] {ev.Summary}");
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Tactic.TacticName))
        {
            sb.AppendLine($"[战术] 槽位{snapshot.Tactic.ActiveSlot} {snapshot.Tactic.TacticName} | 有球:{snapshot.Tactic.InPossessionFormation} 无球:{snapshot.Tactic.OutOfPossessionFormation} | 风格:{snapshot.Tactic.TacticalStyle} | 心态:{snapshot.Tactic.Mentality} | 效能:{snapshot.Tactic.OverallEffectiveness ?? "?"}");
            foreach (var s in snapshot.Tactic.Starters.Take(11))
            {
                sb.AppendLine($"  - 槽位{s.SlotIndex} {s.PositionLabel}: {s.PlayerName ?? "空"} (有球:{s.InPossessionRole} / 无球:{s.OutOfPossessionRole} / 效能:{s.Effectiveness ?? "?"})");
            }
        }

        if (snapshot.NextOpponent is { } opp)
        {
            sb.AppendLine($"[下场对手] {opp.OpponentName} ({(opp.IsHomeMatch ? "主" : "客")}) {opp.Competition} {opp.MatchDate} | 有球:{opp.InPossessionFormation ?? "未知"} 无球:{opp.OutOfPossessionFormation ?? "未知"} 逼抢:{opp.PressingTendency ?? "未知"}");
            if (opp.MissingDataNotes.Count > 0)
            {
                sb.AppendLine("对手情报缺失项: " + string.Join("；", opp.MissingDataNotes));
            }
        }

        if (snapshot.Squad.Count > 0)
        {
            sb.AppendLine($"[一线队阵容概览] 共 {snapshot.Squad.Count} 人（展示前 18 人）：");
            foreach (var p in snapshot.Squad.Take(18))
            {
                var flags = new List<string>();
                if (p.IsInjured) flags.Add("伤");
                if (p.IsSuspended) flags.Add("停");
                if (p.IsIneligible) flags.Add("无资格");
                if (p.IsYouthProspect) flags.Add("青训");
                if (p.IsOnLoan) flags.Add($"外租:{p.LoanClub}");
                sb.AppendLine($"  - #{p.PlayerId} {p.Name} {p.Age}岁 {p.Position} 体能:{p.Condition?.ToString() ?? "?"} 锐度:{p.Sharpness?.ToString() ?? "?"} 有球:{p.InPossessionRoleFit ?? p.BestRole ?? "?"} 无球:{p.OutOfPossessionRoleFit ?? "?"} 合同:{p.ContractExpiry ?? "?"} {(flags.Count > 0 ? "[" + string.Join(",", flags) + "]" : "")}");
            }
        }

        if (snapshot.Training.WeeklySchedule.Count > 0 || snapshot.Training.IndividualPlans.Count > 0)
        {
            sb.AppendLine($"[训练] {snapshot.Training.WeekLabel} | 本周比赛数:{snapshot.Training.MatchesThisWeek} | 职员委托:{snapshot.Training.IsDelegatedToStaff}");
            foreach (var slot in snapshot.Training.WeeklySchedule.Take(21))
            {
                sb.AppendLine($"  - {slot.DayOfWeek} 时段{slot.SlotIndex + 1}: {slot.SessionName} {(slot.IsMatchSlot ? "[比赛]" : slot.IsRecoverySlot ? "[恢复]" : "")}");
            }

            foreach (var ind in snapshot.Training.IndividualPlans.Take(10))
            {
                sb.AppendLine($"  - 个人训练 #{ind.PlayerId} {ind.PlayerName}: 角色={ind.PositionRoleFocus} 额外={ind.AdditionalFocus} 强度={ind.Intensity}");
            }
        }

        if (snapshot.Scouting.Candidates.Count > 0 || !string.IsNullOrWhiteSpace(snapshot.Scouting.TransferBudgetText))
        {
            sb.AppendLine($"[引援与球探] 转会预算:{snapshot.Scouting.TransferBudgetText ?? "未知"} | 工资余量:{snapshot.Scouting.WageBudgetRemainingText ?? "未知"} | 球探预算:{snapshot.Scouting.ScoutingBudgetText ?? "未知"}");
            foreach (var item in PersonnelAnalyzer.RankScoutingCandidates(snapshot.Scouting).Take(8))
            {
                sb.AppendLine($"  - 候选 {item.Name} ({item.RoleSummary}, 评分:{item.TraceableScore}): {item.InPossessionEvidence} | {item.OutOfPossessionEvidence} | {item.BudgetAndEligibilityNote} | 缺失:{string.Join(";", item.MissingScoutOrDataItems)}");
            }
        }

        if (snapshot.Staff.CurrentStaff.Count > 0 || snapshot.Staff.CandidateStaff.Count > 0)
        {
            sb.AppendLine($"[职员] 预算:{snapshot.Staff.StaffBudgetSummary ?? "未知"}");
            foreach (var note in PersonnelAnalyzer.SummarizeStaffGaps(snapshot.Staff).Take(10))
            {
                sb.AppendLine($"  - {note}");
            }
        }

        if (snapshot.LastMatchReport is { } report)
        {
            var review = PostMatchDevelopmentAnalyzer.BuildUnifiedTimeline(report, memory.AppliedActions);
            sb.AppendLine($"[赛后复盘时间线] 对阵 {review.OpponentName} ({review.FinalScore})");
            foreach (var t in review.Timeline.Take(12))
            {
                sb.AppendLine($"  - {t.Minute}' [{t.Source}] {t.Summary} {(t.ImpactNote is not null ? "(" + t.ImpactNote + ")" : "")}");
            }
        }

        // Per-save memory injection
        if (memory.Preferences.Count > 0)
        {
            sb.AppendLine("[本存档执教偏好] " + string.Join("；", memory.Preferences.Select(p => $"{p.Key}={p.Value}")));
        }

        if (memory.ConfirmedPlans.Count > 0)
        {
            sb.AppendLine("[本存档近期已确认方案]");
            foreach (var p in memory.ConfirmedPlans.TakeLast(3))
            {
                sb.AppendLine($"  - ({p.GameDate}) [{p.Category}] {p.Title}: {p.Summary} {(p.ContingencyPlan is not null ? "| 预案:" + p.ContingencyPlan : "")}");
            }
        }

        if (memory.DevelopmentWatchlist.Count > 0)
        {
            sb.AppendLine("[本存档青训/外租/续约跟踪]");
            foreach (var w in memory.DevelopmentWatchlist.TakeLast(6))
            {
                sb.AppendLine($"  - [{w.Category}] {w.PlayerName}: {w.StatusSummary} -> {w.RecommendedAction} (复查:{w.ReviewDate})");
            }
        }

        if (!string.IsNullOrWhiteSpace(topicHint) && topicHint != "auto")
        {
            sb.AppendLine($"[当前请求主题] {topicHint}");
        }

        return sb.ToString();
    }
}
