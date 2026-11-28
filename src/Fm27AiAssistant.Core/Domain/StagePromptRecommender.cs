using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public enum GameStage
{
    MainMenu,
    PreMatch,
    LiveMatch,
    PostMatch,
    DoubleGameweekTraining,
    SquadManagement
}

public sealed record RecommendedPrompt
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Prompt { get; init; } = string.Empty;
    public string TopicHint { get; init; } = "auto";
    public GameStage Stage { get; init; }
}

public sealed record StageRecommendationSet
{
    public GameStage Stage { get; init; }
    public string StageLabel { get; init; } = string.Empty;
    public List<RecommendedPrompt> Prompts { get; init; } = new();
}

/// <summary>
/// Detects the current FM27 gameplay phase from the live GameSnapshot and SaveMemoryDocument
/// and produces grounded one-click conversation starters capped to the configured count.
/// </summary>
public static class StagePromptRecommender
{
    public static GameStage DetectStage(GameSnapshot snapshot)
    {
        if (!snapshot.Save.IsLoaded)
        {
            return GameStage.MainMenu;
        }

        if (snapshot.Match.IsDuringMatch)
        {
            return GameStage.LiveMatch;
        }

        var flow = snapshot.ContinueFlowState ?? string.Empty;
        if (snapshot.LastMatchReport is not null ||
            flow.Contains("PostMatch", StringComparison.OrdinalIgnoreCase))
        {
            return GameStage.PostMatch;
        }

        if (flow.Contains("TeamTalk", StringComparison.OrdinalIgnoreCase) ||
            flow.Contains("TeamNews", StringComparison.OrdinalIgnoreCase) ||
            flow.Contains("Tactics", StringComparison.OrdinalIgnoreCase) ||
            flow.Contains("Tunnel", StringComparison.OrdinalIgnoreCase) ||
            snapshot.NextOpponent is not null)
        {
            return GameStage.PreMatch;
        }

        if (snapshot.Training.MatchesThisWeek >= 2 ||
            (snapshot.ActiveScreen?.Contains("Training", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return GameStage.DoubleGameweekTraining;
        }

        return GameStage.SquadManagement;
    }

    public static string FormatStageLabel(GameStage stage, GameSnapshot snapshot)
    {
        var club = string.IsNullOrWhiteSpace(snapshot.Save.ClubName) ? string.Empty : $" · {snapshot.Save.ClubName}";
        return stage switch
        {
            GameStage.MainMenu => "主菜单",
            GameStage.LiveMatch => $"临场指挥 · 第{snapshot.Match.Minute}' {snapshot.Match.HomeScore}-{snapshot.Match.AwayScore}",
            GameStage.PostMatch => $"赛后复盘{club}",
            GameStage.PreMatch => snapshot.NextOpponent is { } opp ? $"赛前备战 · vs {opp.OpponentName}" : $"赛前备战{club}",
            GameStage.DoubleGameweekTraining => $"训练与轮换{club}",
            _ => $"日常管理与备战{club}"
        };
    }

    public static StageRecommendationSet Recommend(GameSnapshot snapshot, SaveMemoryDocument? memory, int requestedCount)
    {
        var count = Math.Clamp(requestedCount, 0, 8);
        var stage = DetectStage(snapshot);
        var stageLabel = FormatStageLabel(stage, snapshot);

        if (count == 0)
        {
            return new StageRecommendationSet
            {
                Stage = stage,
                StageLabel = stageLabel,
                Prompts = new List<RecommendedPrompt>()
            };
        }

        var candidates = stage switch
        {
            GameStage.MainMenu => BuildMainMenuPrompts(snapshot),
            GameStage.LiveMatch => BuildLiveMatchPrompts(snapshot),
            GameStage.PostMatch => BuildPostMatchPrompts(snapshot, memory),
            GameStage.PreMatch => BuildPreMatchPrompts(snapshot, memory),
            GameStage.DoubleGameweekTraining => BuildTrainingPrompts(snapshot),
            _ => BuildSquadManagementPrompts(snapshot, memory)
        };

        return new StageRecommendationSet
        {
            Stage = stage,
            StageLabel = stageLabel,
            Prompts = candidates.Take(count).ToList()
        };
    }

    private static List<RecommendedPrompt> BuildMainMenuPrompts(GameSnapshot snapshot) => new()
    {
        new()
        {
            Id = "menu-verify",
            Title = "检查当前 FM27 环境与连接",
            Prompt = "请核对当前读取到的 FM27 版本、界面语言和状态，并简要告诉我载入存档后推荐先测试哪些助教功能。",
            TopicHint = "auto",
            Stage = GameStage.MainMenu
        },
        new()
        {
            Id = "menu-new-save",
            Title = "新存档建队与首周清单",
            Prompt = "我准备开始或刚进入一个新的 FM27 存档，请按首周优先级给出战术框架、职员补强、训练安排和球探侦察的检查清单。",
            TopicHint = "prematch",
            Stage = GameStage.MainMenu
        },
        new()
        {
            Id = "menu-tactics-primer",
            Title = "FM27 有球/无球战术思路",
            Prompt = "请结合 FM27 的有球与无球双阵型机制，简述开档搭建一套兼顾进攻宽度与防守紧凑度的稳健战术框架。",
            TopicHint = "prematch",
            Stage = GameStage.MainMenu
        },
        new()
        {
            Id = "menu-workflow",
            Title = "预览确认与临场微调说明",
            Prompt = "请简短说明我们在赛前排阵、比赛临场微调和训练课表中，如何通过「预览与确认」安全应用修改并回读结果。",
            TopicHint = "auto",
            Stage = GameStage.MainMenu
        }
    };

    private static List<RecommendedPrompt> BuildLiveMatchPrompts(GameSnapshot snapshot)
    {
        var m = snapshot.Match;
        var scoreText = $"{m.HomeTeam} {m.HomeScore}-{m.AwayScore} {m.AwayTeam}";
        var humanGoals = m.HumanIsHome ? m.HomeScore : m.AwayScore;
        var oppGoals = m.HumanIsHome ? m.AwayScore : m.HomeScore;
        var list = new List<RecommendedPrompt>();

        if (humanGoals > oppGoals)
        {
            list.Add(new RecommendedPrompt
            {
                Id = "live-hold-lead",
                Title = $"领先稳守（第{m.Minute}'）",
                Prompt = $"当前第 {m.Minute}' 比分 {scoreText}（我方领先），请结合场上体能和赛前预案，评估是否启用「降低逼抢」等原生临场微调或换人稳守优势，并给出可预览的修改提案。",
                TopicHint = "live",
                Stage = GameStage.LiveMatch
            });
        }
        else
        {
            list.Add(new RecommendedPrompt
            {
                Id = "live-chase-goal",
                Title = $"破局进攻（第{m.Minute}'）",
                Prompt = $"当前第 {m.Minute}' 比分 {scoreText}，请结合当前阵容与对手阵型变化，给出最有效的原生临场微调或针对性换人建议，并附带可预览提案。",
                TopicHint = "live",
                Stage = GameStage.LiveMatch
            });
        }

        if (m.ActiveTeamTweaks.Count > 0)
        {
            var activeNames = string.Join("、", m.ActiveTeamTweaks);
            list.Add(new RecommendedPrompt
            {
                Id = "live-review-tweaks",
                Title = "复查/取消当前微调",
                Prompt = $"目前比赛中已启用微调：{activeNames}。请根据当前分钟（第{m.Minute}'）和局势评估是否需要继续保留或取消停用其中某项，如需取消请给出可确认提案。",
                TopicHint = "live",
                Stage = GameStage.LiveMatch
            });
        }

        list.Add(new RecommendedPrompt
        {
            Id = "live-fatigue-cards",
            Title = "体能与黄牌换人评估",
            Prompt = $"请检查当前场上 11 人的体能和黄牌风险，给出接下来的换人顺序、对位替补人选及换人时机建议。",
            TopicHint = "live",
            Stage = GameStage.LiveMatch
        });

        list.Add(new RecommendedPrompt
        {
            Id = "live-opponent-counter",
            Title = "应对对手阵型与压迫",
            Prompt = $"结合教练席提示与对手最新变化，分析我方当前哪一侧受压最大，提出 1-2 条最小改动的临场应对方案。",
            TopicHint = "live",
            Stage = GameStage.LiveMatch
        });

        list.Add(new RecommendedPrompt
        {
            Id = "live-setpiece-final15",
            Title = "最后阶段节奏控制",
            Prompt = $"若比赛进入最后 15 分钟，我应该如何在保持反击威胁与消耗时间之间平衡？给出明确的触发条件和备选微调。",
            TopicHint = "live",
            Stage = GameStage.LiveMatch
        });

        return list;
    }

    private static List<RecommendedPrompt> BuildPreMatchPrompts(GameSnapshot snapshot, SaveMemoryDocument? memory)
    {
        var oppName = snapshot.NextOpponent?.OpponentName ?? "下场对手";
        var list = new List<RecommendedPrompt>
        {
            new()
            {
                Id = "pre-lineup-plan",
                Title = $"赛前排阵与预案（vs {oppName}）",
                Prompt = $"请基于当前战术/预设和对手 {oppName} 的情报，给出有球和无球阵型、关键球员职责、首发与替补顺序，以及 1 条领先/落后时的临场变阵预案；若对手情报不完整请明确标出。",
                TopicHint = "prematch",
                Stage = GameStage.PreMatch
            },
            new()
            {
                Id = "pre-fitness-eligibility",
                Title = "核对体能、伤停与轮换",
                Prompt = $"请检查本场首发与主要轮换球员的体能、锐度、伤停和参赛资格风险，指出谁需要顶替以及替代者的有球/无球职责适配。",
                TopicHint = "prematch",
                Stage = GameStage.PreMatch
            },
            new()
            {
                Id = "pre-opposition-exploits",
                Title = $"拆解 {oppName} 弱点与针对指令",
                Prompt = $"分析 {oppName} 近期阵型与逼抢习惯，给出我方上半场应重点观察的比赛迹象和针对性防守/出球建议。",
                TopicHint = "prematch",
                Stage = GameStage.PreMatch
            },
            new()
            {
                Id = "pre-bench-order",
                Title = "制定替补席与变招预案",
                Prompt = $"按不同比赛走势（领先保胜、僵局破门、落后强攻）帮我排定本场替补席优先级和对应的角色变化。",
                TopicHint = "prematch",
                Stage = GameStage.PreMatch
            }
        };

        if (memory is not null && memory.NextMatchCheckpoints.Count > 0)
        {
            list.Insert(1, new RecommendedPrompt
            {
                Id = "pre-carryover-checkpoint",
                Title = "复查上场遗留战术目标",
                Prompt = $"结合本存档上次复盘记录的待复查目标，帮我在本场对阵 {oppName} 的排阵与观察指标中落实对应调整。",
                TopicHint = "prematch",
                Stage = GameStage.PreMatch
            });
        }

        return list;
    }

    private static List<RecommendedPrompt> BuildPostMatchPrompts(GameSnapshot snapshot, SaveMemoryDocument? memory)
    {
        var opp = snapshot.LastMatchReport?.OpponentName ?? "本场对手";
        var score = snapshot.LastMatchReport?.FinalScore ?? string.Empty;
        return new List<RecommendedPrompt>
        {
            new()
            {
                Id = "post-timeline-review",
                Title = $"赛后时间线复盘（{opp} {score}）".Trim(),
                Prompt = $"请把我确认应用过的临场调整与赛后报告中的机会、换人、进球和红牌放到同一时间线上复盘，标出并发影响事件，并提出下场要复查的战术或训练目标。",
                TopicHint = "postmatch",
                Stage = GameStage.PostMatch
            },
            new()
            {
                Id = "post-recovery-training",
                Title = "安排下周恢复与针对训练",
                Prompt = "结合刚结束比赛的出场时间和下周赛程密度，给出保留比赛与恢复时段的团队周课表和个人训练调整预览。",
                TopicHint = "training",
                Stage = GameStage.PostMatch
            },
            new()
            {
                Id = "post-role-audit",
                Title = "复盘球员角色表现与下场轮换",
                Prompt = "根据本场球员表现和体能消耗，分析哪些球员在有球/无球职责上暴露了短板，下场应如何轮换或调整角色。",
                TopicHint = "personnel",
                Stage = GameStage.PostMatch
            },
            new()
            {
                Id = "post-dev-update",
                Title = "更新青训与外租跟踪",
                Prompt = "结合近期比赛出场时间，帮我复查青训球员的出场与角色训练进度以及外租/到期合同的跟踪节点。",
                TopicHint = "development",
                Stage = GameStage.PostMatch
            }
        };
    }

    private static List<RecommendedPrompt> BuildTrainingPrompts(GameSnapshot snapshot) => new()
    {
        new()
        {
            Id = "train-double-gw",
            Title = "双赛周恢复与备战课表",
            Prompt = "请核对本周比赛和恢复占用时段，对比保留备战课与改恢复课的代价，给出无冲突的团队周课表和轮换预览方案。",
            TopicHint = "training",
            Stage = GameStage.DoubleGameweekTraining
        },
        new()
        {
            Id = "train-individual",
            Title = "核心与青训个人训练调整",
            Prompt = "结合当前战术的有球/无球角色需求，为关键轮换球员和青训小将给出个人训练位置/角色、额外重点与强度建议。",
            TopicHint = "training",
            Stage = GameStage.DoubleGameweekTraining
        },
        new()
        {
            Id = "train-coach-load",
            Title = "教练分工与训练负荷检查",
            Prompt = "请检查当前各训练分类的教练覆盖和负荷情况，提出分工微调或补充教练岗位的建议。",
            TopicHint = "staff",
            Stage = GameStage.DoubleGameweekTraining
        },
        new()
        {
            Id = "train-fitness-rotation",
            Title = "体能预警与两套首发轮换",
            Prompt = "按当前体能与比赛锐度，帮我规划未来两场比赛的轮换分配，避免主力连续高负荷受伤。",
            TopicHint = "prematch",
            Stage = GameStage.DoubleGameweekTraining
        }
    };

    private static List<RecommendedPrompt> BuildSquadManagementPrompts(GameSnapshot snapshot, SaveMemoryDocument? memory)
    {
        var club = string.IsNullOrWhiteSpace(snapshot.Save.ClubName) ? "本队" : snapshot.Save.ClubName;
        var list = new List<RecommendedPrompt>
        {
            new()
            {
                Id = "mgmt-squad-tactic",
                Title = $"体检 {club} 阵容与战术适配",
                Prompt = $"请基于当前读回的 {club} 阵容与战术信息，评估各位置有球和无球角色适配度、核心短板以及推荐的首发/替补框架；若部分页面数据尚未绑定请说明需要打开的界面。",
                TopicHint = "prematch",
                Stage = GameStage.SquadManagement
            },
            new()
            {
                Id = "mgmt-scouting",
                Title = "位置缺口与引援侦察计划",
                Prompt = $"结合 {club} 的战术角色缺口、转会/工资预算和报名规则，梳理最急需补强的位置与球探侦察重点；存在未知属性区间时请如实保留并列出待补查项。",
                TopicHint = "personnel",
                Stage = GameStage.SquadManagement
            },
            new()
            {
                Id = "mgmt-training-week",
                Title = "安排本周团队与个人训练",
                Prompt = $"结合 {club} 当前阶段（{snapshot.CurrentDate}）和体能/锐度状态，给出本周团队训练重点、恢复安排和关键球员个人训练方向。",
                TopicHint = "training",
                Stage = GameStage.SquadManagement
            },
            new()
            {
                Id = "mgmt-staff-gaps",
                Title = "职员岗位缺口与分工建议",
                Prompt = $"请分析 {club} 在教练分类覆盖、球探、数据分析和医疗岗位的潜在缺口，结合预算取舍给出招聘与分工建议。",
                TopicHint = "staff",
                Stage = GameStage.SquadManagement
            },
            new()
            {
                Id = "mgmt-youth-loan-contract",
                Title = "青训、外租与到期合同复查",
                Prompt = $"梳理 {club} 队内青训培养、外租表现与合同即将到期球员，给出复查节点及回收/续租/续约建议并记录到本存档跟踪表。",
                TopicHint = "development",
                Stage = GameStage.SquadManagement
            },
            new()
            {
                Id = "mgmt-next-match",
                Title = "准备下场比赛预案模板",
                Prompt = $"帮 {club} 准备一套常规赛前排阵思路，明确有球/无球职责和领先、落后时的两条临场调整预案。",
                TopicHint = "prematch",
                Stage = GameStage.SquadManagement
            }
        };

        if (memory is not null && memory.DevelopmentWatchlist.Count > 0)
        {
            var top = memory.DevelopmentWatchlist[0];
            list.Insert(2, new RecommendedPrompt
            {
                Id = "mgmt-watch-followup",
                Title = $"跟进 {top.PlayerName}（{top.Category}）",
                Prompt = $"结合本存档记录的 {top.PlayerName}（{top.Category}：{top.StatusSummary}），评估当前是否需要调整角色训练、外租方案或开启续约。",
                TopicHint = "development",
                Stage = GameStage.SquadManagement
            });
        }

        return list;
    }
}
