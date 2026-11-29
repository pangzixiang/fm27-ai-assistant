using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class PreMatchAnalyzer
{
    public static (List<string> Evidence, List<string> MissingData, List<string> Warnings) Analyze(GameSnapshot snapshot)
    {
        var evidence = new List<string>();
        var missing = new List<string>();
        var warnings = new List<string>();

        if (!string.IsNullOrWhiteSpace(snapshot.Tactic.TacticName))
        {
            evidence.Add(
                $"当前基准战术：槽位 {snapshot.Tactic.ActiveSlot}「{snapshot.Tactic.TacticName}」" +
                $"（有球 {snapshot.Tactic.InPossessionFormation} / 无球 {snapshot.Tactic.OutOfPossessionFormation}，" +
                $"风格 {snapshot.Tactic.TacticalStyle}，心态 {snapshot.Tactic.Mentality}，效能 {snapshot.Tactic.OverallEffectiveness ?? "未读回"}）。");
        }
        else
        {
            missing.Add("尚未从游戏读取到当前战术详情，请打开战术界面或刷新上下文。");
        }

        if (snapshot.NextOpponent is { } opp)
        {
            evidence.Add(
                $"下场对手：{opp.OpponentName}（{(opp.IsHomeMatch ? "主场" : "客场")}，{opp.Competition}，{opp.MatchDate}），" +
                $"情报阵型：有球 {opp.InPossessionFormation ?? "未知"} / 无球 {opp.OutOfPossessionFormation ?? "未知"}，" +
                $"风格 {opp.TacticalStyle ?? "未知"}，逼抢 {opp.PressingTendency ?? "未知"}。");

            if (!opp.IsComplete)
            {
                missing.AddRange(opp.MissingDataNotes.Count > 0
                    ? opp.MissingDataNotes
                    : new[] { $"对手 {opp.OpponentName} 情报不完整，部分针对性建议仅基于现有数据。" });
            }
        }
        else
        {
            missing.Add("未读取到下场对手情报报告，赛前预案将优先基于己方战术效能与体能。");
        }

        foreach (var starter in snapshot.Tactic.Starters)
        {
            if (starter.PlayerId is not { } pid)
            {
                warnings.Add($"首发位置 {starter.PositionLabel}（槽位 {starter.SlotIndex}）尚未指派球员。");
                continue;
            }

            var p = snapshot.Squad.FirstOrDefault(x => x.PlayerId == pid);
            if (p is null)
            {
                continue;
            }

            if (p.IsInjured)
            {
                warnings.Add($"首发 {p.Name}（{starter.PositionLabel}）当前受伤，必须更换人选。");
            }

            if (p.IsSuspended || p.IsIneligible)
            {
                warnings.Add($"首发 {p.Name}（{starter.PositionLabel}）无参赛资格/停赛：{p.EligibilityNote ?? "不可出场"}。");
            }

            if (p.Condition is { } cond && cond < 82)
            {
                warnings.Add($"首发 {p.Name}（{starter.PositionLabel}）体能偏低（{cond}%），建议评估轮换或降低无球消耗。");
            }
        }

        return (evidence, missing, warnings);
    }
}

public static class LiveMatchAnalyzer
{
    public static ActionProposal BuildTweakProposal(
        GameSnapshot snapshot,
        string tweakId,
        bool turnOff,
        string rationale,
        IReadOnlyList<string>? extraEvidence = null)
    {
        var option = snapshot.Match.AvailableTeamTweaks
            .FirstOrDefault(t => string.Equals(t.TweakId, tweakId, StringComparison.OrdinalIgnoreCase));

        var displayName = option?.DisplayName is { Length: > 0 } n ? n : tweakId;
        var actionVerb = turnOff ? "取消停用" : "启用";
        var warnings = new List<string>();

        if (!turnOff && option is not null && option.ConflictsWith.Count > 0)
        {
            var activeConflicts = option.ConflictsWith
                .Where(c => snapshot.Match.ActiveTeamTweaks.Any(a => string.Equals(a, c, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (activeConflicts.Count > 0)
            {
                warnings.Add($"该微调与当前已启用的互斥项冲突：{string.Join(", ", activeConflicts)}，启用后游戏可能自动替换互斥指令。");
            }
        }

        var affectedText = option is not null && option.AffectedInstructions.Count > 0
            ? $"（影响指令：{string.Join("、", option.AffectedInstructions)}）"
            : string.Empty;

        var step = new ActionStep
        {
            Kind = AssistantActionKind.ToggleTeamTacticalTweak,
            Title = $"{actionVerb}临场微调：{displayName}",
            RequiresDuringMatch = true,
            Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["tweakId"] = option?.TweakId ?? tweakId,
                ["displayName"] = displayName,
                ["turnOff"] = turnOff ? "true" : "false"
            },
            Diff = new ActionDiffItem
            {
                Target = "比赛日团队微调 (Tactical Tweaks)",
                Field = displayName,
                Before = turnOff ? "已启用" : "未启用",
                After = turnOff ? "停用" : $"启用{affectedText}",
                Reason = rationale
            }
        };

        var evidence = new List<string>
        {
            $"比赛时刻：{snapshot.Match.Minute}'（{snapshot.Match.Period}），比分 {snapshot.Match.HomeTeam} {snapshot.Match.HomeScore}-{snapshot.Match.AwayScore} {snapshot.Match.AwayTeam}"
        };

        var lowStamina = snapshot.Match.KickoffLineup
            .Where(p => p.Condition is <= 72)
            .OrderBy(p => p.Condition)
            .Take(4)
            .Select(p => $"{p.Name}({p.Position} 体能{p.Condition}%)")
            .ToList();
        if (lowStamina.Count > 0)
        {
            evidence.Add($"低体能场上球员：{string.Join("、", lowStamina)}");
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Match.OpponentShapeNote))
        {
            evidence.Add($"对手变阵/教练席提示：{snapshot.Match.OpponentShapeNote}");
        }

        if (extraEvidence is not null)
        {
            evidence.AddRange(extraEvidence);
        }

        return new ActionProposal
        {
            SaveBranchKey = snapshot.Save.SaveBranchKey,
            Category = "LiveMatch",
            Title = $"{actionVerb}原生临场微调「{displayName}」",
            Rationale = rationale,
            ExpectedMatchFingerprint = snapshot.Match.StateFingerprint,
            ProposedAtMatchMinute = snapshot.Match.Minute,
            ProposedAtScore = $"{snapshot.Match.HomeScore}-{snapshot.Match.AwayScore}",
            Steps = new List<ActionStep> { step },
            EvidenceNotes = evidence,
            PreApplyWarnings = warnings
        };
    }

    public static ActionProposal BuildPlayerTweakProposal(
        GameSnapshot snapshot,
        string tweakId,
        int slotIndex,
        int playerId,
        bool turnOff,
        string rationale,
        IReadOnlyList<string>? extraEvidence = null)
    {
        var option = snapshot.Match.AvailablePlayerTweaks
            .FirstOrDefault(t => string.Equals(t.TweakId, tweakId, StringComparison.OrdinalIgnoreCase));
        var player = snapshot.Match.KickoffLineup.FirstOrDefault(p => p.SelectionSlotIndex == slotIndex)
                     ?? snapshot.Squad.FirstOrDefault(p => p.PlayerId == playerId);
        var displayName = option?.DisplayName is { Length: > 0 } name ? name : tweakId;
        var playerName = player?.Name ?? $"slot {slotIndex}";
        var actionVerb = turnOff ? "停用" : "启用";

        var step = new ActionStep
        {
            Kind = AssistantActionKind.TogglePlayerTacticalTweak,
            Title = $"{actionVerb}个人临场微调：{playerName} · {displayName}",
            RequiresDuringMatch = true,
            Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["tweakId"] = option?.TweakId ?? tweakId,
                ["displayName"] = displayName,
                ["slotIndex"] = slotIndex.ToString(),
                ["playerId"] = playerId.ToString(),
                ["turnOff"] = turnOff ? "true" : "false"
            },
            TargetPlayerId = playerId,
            Diff = new ActionDiffItem
            {
                Target = $"个人临场微调 · 槽位 {slotIndex}",
                Field = displayName,
                Before = turnOff ? "已启用" : "未启用",
                After = turnOff ? "停用" : "启用",
                Reason = rationale
            }
        };

        var evidence = new List<string>
        {
            $"比赛时刻：{snapshot.Match.Minute}'（{snapshot.Match.Period}），比分 {snapshot.Match.HomeTeam} {snapshot.Match.HomeScore}-{snapshot.Match.AwayScore} {snapshot.Match.AwayTeam}",
            $"目标球员：{playerName} (#{playerId})，场上槽位 {slotIndex}"
        };
        if (player is not null)
        {
            evidence.Add($"体能 {player.Condition?.ToString() ?? "?"}% · 评分 {player.AverageRating?.ToString("0.0") ?? "?"} · 位置 {player.Position}");
            evidence.AddRange(PlayerRiskAnalyzer.DescribeHiddenRisks(player));
        }

        if (extraEvidence is not null)
        {
            evidence.AddRange(extraEvidence);
        }

        return new ActionProposal
        {
            SaveBranchKey = snapshot.Save.SaveBranchKey,
            Category = "LiveMatch",
            Title = $"{actionVerb}个人微调「{displayName}」 · {playerName}",
            Rationale = rationale,
            ExpectedMatchFingerprint = snapshot.Match.StateFingerprint,
            ProposedAtMatchMinute = snapshot.Match.Minute,
            ProposedAtScore = $"{snapshot.Match.HomeScore}-{snapshot.Match.AwayScore}",
            Steps = new List<ActionStep> { step },
            EvidenceNotes = evidence,
            PreApplyWarnings = new List<string>()
        };
    }
}

public static class TrainingRotationAnalyzer
{
    public static TrainingConflictCheck CheckScheduleConflicts(
        TrainingSnapshot training,
        IReadOnlyList<ActionStep> proposedTeamTrainingSteps)
    {
        var conflicts = new List<string>();
        var preserved = new List<string>();

        foreach (var slot in training.WeeklySchedule)
        {
            if (slot.IsMatchSlot || slot.IsRecoverySlot || slot.IsLocked)
            {
                preserved.Add($"{slot.DayOfWeek} 时段{slot.SlotIndex + 1}：{slot.SessionName}（{(slot.IsMatchSlot ? "比赛" : slot.IsRecoverySlot ? "恢复" : "锁定")}）");
            }
        }

        if (training.IsDelegatedToStaff)
        {
            conflicts.Add("团队训练当前委托给职员管理，请先在 FM27 职员职责中接管训练控制权后再写入周课表。");
        }

        foreach (var step in proposedTeamTrainingSteps)
        {
            var date = step.Parameters.GetValueOrDefault("date", string.Empty);
            var day = step.Parameters.GetValueOrDefault("dayOfWeek", string.Empty);
            var slotIdx = int.TryParse(step.Parameters.GetValueOrDefault("slotIndex", "-1"), out var idx) ? idx : -1;
            var newSession = step.Parameters.GetValueOrDefault("sessionName", string.Empty);

            var existing = training.WeeklySchedule.FirstOrDefault(s => s.SlotIndex == slotIdx &&
                (date.Length > 0 ? s.Date == date : string.Equals(s.DayOfWeek, day, StringComparison.OrdinalIgnoreCase)));

            if (existing is null)
            {
                continue;
            }

            if (existing.IsMatchSlot)
            {
                conflicts.Add($"{day} 时段{slotIdx + 1} 为比赛占用时段（{existing.SessionName}），禁止覆盖为「{newSession}」。");
            }
            else if (existing.IsLocked)
            {
                conflicts.Add($"{day} 时段{slotIdx + 1} 为游戏锁定时段（{existing.SessionName}），无法修改。");
            }
            else if (existing.IsRecoverySlot && training.MatchesThisWeek >= 2 &&
                     !newSession.Contains("恢复", StringComparison.OrdinalIgnoreCase) &&
                     !newSession.Contains("Recovery", StringComparison.OrdinalIgnoreCase) &&
                     !newSession.Contains("Rest", StringComparison.OrdinalIgnoreCase))
            {
                conflicts.Add($"一周双赛（本周 {training.MatchesThisWeek} 场）下 {day} 时段{slotIdx + 1} 为赛后恢复时段，不可直接替换为高负荷课「{newSession}」。");
            }
        }

        return new TrainingConflictCheck
        {
            HasConflict = conflicts.Count > 0,
            Conflicts = conflicts,
            PreservedSlots = preserved
        };
    }
}

public static class PersonnelAnalyzer
{
    public static List<PersonnelComparisonItem> RankScoutingCandidates(ScoutingOverviewSnapshot scouting)
    {
        var items = new List<PersonnelComparisonItem>();
        foreach (var c in scouting.Candidates)
        {
            var missing = new List<string>(c.UnknownScoutFields);
            var maskedAttrs = c.Attributes.Values.Where(a => a.IsMaskedRange).Select(a => $"{a.Name}:{a.FormatDisplay()}").ToList();
            if (maskedAttrs.Count > 0)
            {
                missing.Add($"球探遮蔽属性区间：{string.Join("、", maskedAttrs.Take(6))}（需继续派出球探侦察至完整报告）");
            }

            if (string.IsNullOrWhiteSpace(c.WageText))
            {
                missing.Add("薪资要求未知（需球探报告或经纪人询价）");
            }

            if (string.IsNullOrWhiteSpace(c.EstimatedCostText))
            {
                missing.Add("转会费估值未知");
            }

            if (c.IsIneligible || !string.IsNullOrWhiteSpace(c.EligibilityNote))
            {
                missing.Add($"报名/劳工证核查：{c.EligibilityNote ?? "需确认注册名额"}");
            }

            // Traceable deterministic baseline score from observed fields only (never fabricating masked attributes).
            double score = 50.0;
            if (c.AverageRating is { } rating)
            {
                score += (rating - 6.5) * 15.0;
            }

            if (!string.IsNullOrWhiteSpace(c.ScoutGrade))
            {
                score += c.ScoutGrade.Trim().ToUpperInvariant() switch
                {
                    "A+" => 25,
                    "A" => 20,
                    "A-" => 16,
                    "B+" => 12,
                    "B" => 8,
                    "C+" => 3,
                    "C" => 0,
                    _ => -5
                };
            }

            score -= missing.Count * 2.5;

            var ipEv = $"有球适配：{c.InPossessionRoleFit ?? c.BestRole ?? "待评估"}；可见属性：{FormatTopAttributes(c.Attributes, 4)}";
            var oopEv = $"无球适配：{c.OutOfPossessionRoleFit ?? "待评估"}；战术效能：{c.TacticalEffectiveness ?? "未读回"}";
            var budgetNote = $"转会估值 {c.EstimatedCostText ?? "未知"} / 薪资 {c.WageText ?? "未知"} / 球探进度 {c.ScoutKnowledgePercent ?? "未知"} / 俱乐部预算 {scouting.TransferBudgetText ?? "未知"}";

            items.Add(new PersonnelComparisonItem
            {
                Id = c.PlayerId,
                Name = c.Name,
                RoleSummary = $"{c.Position} · {c.Age}岁 · 球探评级 {c.ScoutGrade ?? "无"}",
                InPossessionEvidence = ipEv,
                OutOfPossessionEvidence = oopEv,
                BudgetAndEligibilityNote = budgetNote,
                MissingScoutOrDataItems = missing,
                TraceableScore = Math.Round(score, 1)
            });
        }

        return items.OrderByDescending(i => i.TraceableScore).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<string> SummarizeStaffGaps(StaffOverviewSnapshot staff)
    {
        var notes = new List<string>();
        foreach (var kv in staff.CategoryCoverage)
        {
            notes.Add($"岗位/训练分类覆盖「{kv.Key}」：{kv.Value}");
        }

        foreach (var candidate in staff.CandidateStaff)
        {
            var attrs = candidate.Attributes.Values
                .Take(5)
                .Select(a => $"{a.Name}={a.FormatDisplay()}{(a.IsTextOnly ? "(文字粒度)" : a.IsMaskedRange ? "(区间)" : "")}");
            notes.Add(
                $"候选职员 {candidate.Name}（{candidate.Department}/{candidate.Role}，薪资 {candidate.WageText ?? "未知"}，解约金 {candidate.CompensationText ?? "未知"}）：" +
                $"{string.Join("、", attrs)}");
        }

        return notes;
    }

    private static string FormatTopAttributes(Dictionary<string, AttributeValue> attrs, int max)
    {
        if (attrs.Count == 0)
        {
            return "无可见属性";
        }

        return string.Join("、", attrs.Values.Take(max).Select(a => $"{a.Name}:{a.FormatDisplay()}"));
    }
}

public static class PostMatchDevelopmentAnalyzer
{
    public static PostMatchReviewSummary BuildUnifiedTimeline(
        PostMatchReportSnapshot report,
        IReadOnlyList<AppliedActionRecord> appliedActions)
    {
        var matchActions = appliedActions
            .Where(a => string.Equals(a.MatchId, report.MatchId, StringComparison.OrdinalIgnoreCase) && a.MatchMinute.HasValue)
            .ToList();

        var rawTimeline = new List<PostMatchTimelineEntry>();

        foreach (var act in matchActions)
        {
            var minute = act.MatchMinute!.Value;
            var concurrentConfounder = report.Events.Any(e =>
                Math.Abs(e.Minute - minute) <= 2 &&
                (e.EventType.Equals("Sub", StringComparison.OrdinalIgnoreCase) ||
                 e.EventType.Equals("RedCard", StringComparison.OrdinalIgnoreCase)));

            rawTimeline.Add(new PostMatchTimelineEntry
            {
                Minute = minute,
                Source = "AssistantAdjustment",
                EventType = act.PrimaryKind.ToString(),
                Summary = $"[已确认应用] {act.Title}（状态：{act.Status}；{act.ReadbackSummary}）",
                HasConcurrentConfoundingEvent = concurrentConfounder,
                ImpactNote = concurrentConfounder ? "同时段存在换人或红牌事件，评估效果时需区分共同影响。" : null
            });
        }

        foreach (var ev in report.Events)
        {
            var nearAction = matchActions.Any(a => Math.Abs((a.MatchMinute ?? -99) - ev.Minute) <= 2);
            var isConfounder = ev.EventType.Equals("Sub", StringComparison.OrdinalIgnoreCase) ||
                               ev.EventType.Equals("RedCard", StringComparison.OrdinalIgnoreCase);

            rawTimeline.Add(new PostMatchTimelineEntry
            {
                Minute = ev.Minute,
                Source = "GameEvent",
                EventType = ev.EventType,
                Summary = $"[{ev.Team}] {ev.Summary}",
                HasConcurrentConfoundingEvent = nearAction && isConfounder,
                ImpactNote = nearAction && isConfounder ? "与临场战术调整同时发生，标记为并发影响事件。" : null
            });
        }

        var ordered = rawTimeline.OrderBy(t => t.Minute).ThenBy(t => t.Source == "AssistantAdjustment" ? 0 : 1).ToList();

        var checkpoints = new List<string>();
        foreach (var act in matchActions)
        {
            var afterEvents = report.Events.Where(e => e.Minute >= (act.MatchMinute ?? 0)).ToList();
            var goalsAfter = afterEvents.Count(e => e.EventType.Equals("Goal", StringComparison.OrdinalIgnoreCase));
            var chancesAfter = afterEvents.Count(e => e.EventType.Equals("Chance", StringComparison.OrdinalIgnoreCase));
            checkpoints.Add($"复查第 {act.MatchMinute}'「{act.Title}」后的比赛走势（此后记录 {chancesAfter} 次机会、{goalsAfter} 粒进球），决定下场训练或微调预案。");
        }

        if (checkpoints.Count == 0)
        {
            checkpoints.Add($"结合对阵 {report.OpponentName}（{report.FinalScore}）的比赛报告，确定下场备战的战术与训练重点。");
        }

        return new PostMatchReviewSummary
        {
            MatchId = report.MatchId,
            OpponentName = report.OpponentName,
            FinalScore = report.FinalScore,
            Timeline = ordered,
            NextMatchCheckpoints = checkpoints
        };
    }

    public static List<DevelopmentWatchItem> ExtractDevelopmentWatchlist(GameSnapshot snapshot)
    {
        var items = new List<DevelopmentWatchItem>();

        foreach (var p in snapshot.Squad)
        {
            if (p.IsYouthProspect)
            {
                items.Add(new DevelopmentWatchItem
                {
                    PlayerId = p.PlayerId,
                    PlayerName = p.Name,
                    Category = "Youth",
                    StatusSummary = $"青训球员（{p.Age}岁，{p.Position}，出场 {p.MinutesPlayed ?? 0} 分钟，适配 {p.BestRole ?? "待定"}）",
                    RecommendedAction = (p.MinutesPlayed ?? 0) < 300 ? "复查杯赛/替补出场时间或评估针对性外租与角色训练" : "保持当前角色训练并跟踪一线队晋升节点",
                    ReviewDate = snapshot.CurrentDate
                });
            }

            if (p.IsOnLoan)
            {
                items.Add(new DevelopmentWatchItem
                {
                    PlayerId = p.PlayerId,
                    PlayerName = p.Name,
                    Category = "Loan",
                    StatusSummary = $"外租至 {p.LoanClub ?? "未知球队"}（评分 {p.AverageRating?.ToString("0.00") ?? "未知"}，{p.LoanReportSummary ?? "待核对月报"}）",
                    RecommendedAction = p.AverageRating is < 6.5 ? "评估冬窗/节点回收并更换外租下家" : "跟踪下次外租月报并评估续租或回归竞争轮换",
                    ReviewDate = snapshot.CurrentDate
                });
            }

            if (!string.IsNullOrWhiteSpace(p.ContractExpiry) &&
                DateTime.TryParse(p.ContractExpiry, out var exp) &&
                DateTime.TryParse(snapshot.CurrentDate, out var now) &&
                (exp - now).TotalDays <= 365)
            {
                items.Add(new DevelopmentWatchItem
                {
                    PlayerId = p.PlayerId,
                    PlayerName = p.Name,
                    Category = "Contract",
                    StatusSummary = $"合同将于 {p.ContractExpiry} 到期（剩余约 {Math.Max(0, (int)(exp - now).TotalDays)} 天，当前薪资 {p.WageText ?? "未知"}）",
                    RecommendedAction = (exp - now).TotalDays <= 180 ? "进入免签窗口前立即决定续约或出售" : "结合角色定位和薪资结构排期开启续约谈判",
                    ReviewDate = snapshot.CurrentDate
                });
            }
        }

        return items;
    }
}

/// <summary>
/// Interprets the omniscient FM27 player profile (explicit, hidden and positional attributes) into
/// concise, traceable risk notes for prompts, tool output and proactive advice.
/// </summary>
public static class PlayerRiskAnalyzer
{
    public static List<string> DescribeHiddenRisks(PlayerSnapshot player, bool isEnglish = false)
    {
        var notes = new List<string>();
        int? Hidden(params string[] names)
        {
            foreach (var name in names)
            {
                if (player.HiddenAttributes.TryGetValue(name, out var value) && value.Exact is { } exact)
                {
                    return exact;
                }
            }

            return null;
        }

        var injuryProneness = Hidden("Injury Proneness", "InjuryProneness");
        if (injuryProneness is >= 14)
        {
            notes.Add(isEnglish
                ? $"High injury proneness ({injuryProneness}/20) — avoid overload and rotate after congested weeks."
                : $"伤病倾向偏高（{injuryProneness}/20），密集赛程应控制负荷并及时轮换。");
        }

        var consistency = Hidden("Consistency");
        if (consistency is <= 10)
        {
            notes.Add(isEnglish
                ? $"Low consistency ({consistency}/20) — expect noticeable match-to-match variance."
                : $"稳定性偏低（{consistency}/20），表现起伏较大，关键场次需谨慎依赖。");
        }

        var bigMatches = Hidden("Important Matches", "ImportantMatches");
        if (bigMatches is <= 10)
        {
            notes.Add(isEnglish
                ? $"Low big-match rating ({bigMatches}/20) — consider a safer role in decisive fixtures."
                : $"大赛发挥偏低（{bigMatches}/20），关键战宜安排更稳妥的职责。");
        }

        var pressure = Hidden("Pressure", "AttributePressure");
        if (pressure is <= 10)
        {
            notes.Add(isEnglish
                ? $"Low pressure handling ({pressure}/20) — protect the player from high-stakes duties."
                : $"抗压偏低（{pressure}/20），不宜承担高压职责。");
        }

        var professionalism = Hidden("Professionalism", "AttributeProfessionalism");
        if (professionalism is <= 9)
        {
            notes.Add(isEnglish
                ? $"Low professionalism ({professionalism}/20) — monitor training and contract behaviour."
                : $"职业素养偏低（{professionalism}/20），需关注训练投入与合同行为。");
        }

        var temperament = Hidden("Temperament", "AttributeTemperament");
        if (temperament is <= 9)
        {
            notes.Add(isEnglish
                ? $"Low temperament ({temperament}/20) — disciplinary risk under provocation."
                : $"情绪控制偏低（{temperament}/20），对抗激烈时存在纪律风险。");
        }

        var dirtiness = Hidden("Dirtiness");
        if (dirtiness is >= 15)
        {
            notes.Add(isEnglish
                ? $"High dirtiness ({dirtiness}/20) — card risk in physical matchups."
                : $"肮脏度偏高（{dirtiness}/20），身体对抗中吃牌风险较高。");
        }

        var controversy = Hidden("Controversy", "AttributeControversy");
        if (controversy is >= 15)
        {
            notes.Add(isEnglish
                ? $"High controversy ({controversy}/20) — dressing-room and media friction possible."
                : $"争议度偏高（{controversy}/20），可能带来更衣室或媒体摩擦。");
        }

        if (player.OverallInjuryRisk is >= 60)
        {
            notes.Add(isEnglish
                ? $"Overall injury risk indicator: {player.OverallInjuryRisk}."
                : $"综合伤病风险指标 {player.OverallInjuryRisk}。");
        }

        if (player.Fatigue is >= 70)
        {
            notes.Add(isEnglish
                ? $"Fatigue is {player.Fatigue}/100."
                : $"疲劳值 {player.Fatigue}/100。");
        }

        return notes;
    }

    public static string? SummarizeRoleFit(PlayerSnapshot player, bool isEnglish = false)
    {
        var bestRole = player.BestRole;
        var bestOop = player.BestOopRole;
        if (string.IsNullOrWhiteSpace(bestRole) && string.IsNullOrWhiteSpace(bestOop))
        {
            return null;
        }

        var ip = string.IsNullOrWhiteSpace(bestRole) ? "?" : bestRole;
        var oop = string.IsNullOrWhiteSpace(bestOop) ? "?" : bestOop;
        return isEnglish ? $"Best IP role: {ip}; best OOP role: {oop}." : $"最佳有球角色：{ip}；最佳无球角色：{oop}。";
    }
}
