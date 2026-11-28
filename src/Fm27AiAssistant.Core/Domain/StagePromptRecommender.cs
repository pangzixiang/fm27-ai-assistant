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
/// and produces grounded one-click conversation starters in Simplified Chinese or English.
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

    public static string FormatStageLabel(GameStage stage, GameSnapshot snapshot, bool isEnglish = false)
    {
        var club = string.IsNullOrWhiteSpace(snapshot.Save.ClubName) ? string.Empty : $" · {snapshot.Save.ClubName}";
        if (isEnglish)
        {
            return stage switch
            {
                GameStage.MainMenu => "Main Menu",
                GameStage.LiveMatch => $"Live Match · {snapshot.Match.Minute}' {snapshot.Match.HomeScore}-{snapshot.Match.AwayScore}",
                GameStage.PostMatch => $"Post-Match Review{club}",
                GameStage.PreMatch => snapshot.NextOpponent is { } opp ? $"Pre-Match · vs {opp.OpponentName}" : $"Pre-Match{club}",
                GameStage.DoubleGameweekTraining => $"Training & Rotation{club}",
                _ => $"Club Management{club}"
            };
        }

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

    public static StageRecommendationSet Recommend(
        GameSnapshot snapshot,
        SaveMemoryDocument? memory,
        int requestedCount,
        bool isEnglish = false)
    {
        var count = Math.Clamp(requestedCount, 0, 8);
        var stage = DetectStage(snapshot);
        var stageLabel = FormatStageLabel(stage, snapshot, isEnglish);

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
            GameStage.MainMenu => BuildMainMenuPrompts(isEnglish),
            GameStage.LiveMatch => BuildLiveMatchPrompts(snapshot, isEnglish),
            GameStage.PostMatch => BuildPostMatchPrompts(snapshot, isEnglish),
            GameStage.PreMatch => BuildPreMatchPrompts(snapshot, memory, isEnglish),
            GameStage.DoubleGameweekTraining => BuildTrainingPrompts(isEnglish),
            _ => BuildSquadManagementPrompts(snapshot, memory, isEnglish)
        };

        if (snapshot.Save.IsLoaded &&
            !snapshot.Match.IsDuringMatch &&
            snapshot.Tactic.NeedsSetPieceSetup)
        {
            var club = string.IsNullOrWhiteSpace(snapshot.Save.ClubName) ? (isEnglish ? "the club" : "球队") : snapshot.Save.ClubName;
            candidates.Insert(0, isEnglish
                ? new RecommendedPrompt
                {
                    Id = "init-setpieces",
                    Title = $"Auto-Initialize Set Piece Routines ({club})",
                    Prompt = $"FM27 is asking to initialize set piece routines for {club}. Briefly summarize a sensible default set piece setup and emit an InitializeSetPieces proposal so I can confirm and let you complete the set piece wizard automatically.",
                    TopicHint = "prematch",
                    Stage = stage
                }
                : new RecommendedPrompt
                {
                    Id = "init-setpieces",
                    Title = $"一键初始化 {club} 定位球战术",
                    Prompt = $"FM27 正在提示初始化 {club} 的定位球战术。请简述采用助教默认方案完成定位球设置的要点，并附上 InitializeSetPieces 确认提案，方便我点击确认后由你自动走完定位球向导。",
                    TopicHint = "prematch",
                    Stage = stage
                });
        }

        if (snapshot.Save.IsLoaded &&
            !snapshot.Match.IsDuringMatch &&
            snapshot.Tactic.ActiveSlot < 0 &&
            string.IsNullOrWhiteSpace(snapshot.Tactic.InPossessionFormation))
        {
            var club = string.IsNullOrWhiteSpace(snapshot.Save.ClubName) ? (isEnglish ? "the club" : "球队") : snapshot.Save.ClubName;
            candidates.Insert(0, isEnglish
                ? new RecommendedPrompt
                {
                    Id = "init-tactic-lineup",
                    Title = $"Initialize Tactic & Starting XI ({club})",
                    Prompt = $"This save does not have a tactic slot initialized yet. Based on {club}'s squad, recommend a tactical style, In Possession and Out of Possession formations, and emit an InitializeTacticAndLineup proposal so I can confirm and let you initialize the tactic and Quick Pick the lineup automatically.",
                    TopicHint = "prematch",
                    Stage = stage
                }
                : new RecommendedPrompt
                {
                    Id = "init-tactic-lineup",
                    Title = $"一键初始化 {club} 预设战术与首发",
                    Prompt = $"当前存档尚未创建战术槽。请结合 {club} 的真实阵容特点，推荐一套预设战术风格、有球/无球阵型，并附上 InitializeTacticAndLineup 确认提案，方便我点击确认后由你自动完成建战术与快捷选人。",
                    TopicHint = "prematch",
                    Stage = stage
                });
        }

        return new StageRecommendationSet
        {
            Stage = stage,
            StageLabel = stageLabel,
            Prompts = candidates.Take(count).ToList()
        };
    }

    private static List<RecommendedPrompt> BuildMainMenuPrompts(bool isEnglish) => isEnglish
        ? new()
        {
            new()
            {
                Id = "menu-verify",
                Title = "Check FM27 Environment & Connection",
                Prompt = "Verify the detected FM27 version, game language, and current state, and briefly list what assistant features we can test once a save is loaded.",
                TopicHint = "auto",
                Stage = GameStage.MainMenu
            },
            new()
            {
                Id = "menu-new-save",
                Title = "Day-One Club Setup Checklist",
                Prompt = "I am starting a new FM27 save. Give me a prioritized week-one checklist covering tactical setup, staff gaps, training schedule, and scouting.",
                TopicHint = "prematch",
                Stage = GameStage.MainMenu
            },
            new()
            {
                Id = "menu-tactics-primer",
                Title = "IP / OOP Tactical Framework",
                Prompt = "Using FM27's In Possession and Out of Possession shapes, outline a balanced tactical framework that protects transitions without sacrificing width.",
                TopicHint = "prematch",
                Stage = GameStage.MainMenu
            },
            new()
            {
                Id = "menu-workflow",
                Title = "How Preview & Confirm Works",
                Prompt = "Briefly explain how pre-match setup, live Tactical Tweaks, and training changes are previewed, confirmed, and read back safely.",
                TopicHint = "auto",
                Stage = GameStage.MainMenu
            }
        }
        : new()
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

    private static List<RecommendedPrompt> BuildLiveMatchPrompts(GameSnapshot snapshot, bool isEnglish)
    {
        var m = snapshot.Match;
        var scoreText = $"{m.HomeTeam} {m.HomeScore}-{m.AwayScore} {m.AwayTeam}";
        var humanGoals = m.HumanIsHome ? m.HomeScore : m.AwayScore;
        var oppGoals = m.HumanIsHome ? m.AwayScore : m.HomeScore;
        var list = new List<RecommendedPrompt>();

        if (isEnglish)
        {
            if (humanGoals > oppGoals)
            {
                list.Add(new RecommendedPrompt
                {
                    Id = "live-hold-lead",
                    Title = $"Protect Lead ({m.Minute}')",
                    Prompt = $"We are leading {scoreText} at minute {m.Minute}. Evaluate current stamina and our pre-match contingency to decide whether to enable a native Tactical Tweak (such as Ease Off Pressing) or make a substitution, and include a previewable proposal.",
                    TopicHint = "live",
                    Stage = GameStage.LiveMatch
                });
            }
            else
            {
                list.Add(new RecommendedPrompt
                {
                    Id = "live-chase-goal",
                    Title = $"Break the Game Open ({m.Minute}')",
                    Prompt = $"At minute {m.Minute} ({scoreText}), analyze our lineup and the opponent's shape and suggest the highest-impact Tactical Tweak or substitution with a previewable proposal.",
                    TopicHint = "live",
                    Stage = GameStage.LiveMatch
                });
            }

            if (m.ActiveTeamTweaks.Count > 0)
            {
                var activeNames = string.Join(", ", m.ActiveTeamTweaks);
                list.Add(new RecommendedPrompt
                {
                    Id = "live-review-tweaks",
                    Title = "Review / Cancel Active Tweaks",
                    Prompt = $"Active Tactical Tweaks: {activeNames}. At minute {m.Minute}, should we keep or cancel any of them? Include a confirmable cancel proposal if needed.",
                    TopicHint = "live",
                    Stage = GameStage.LiveMatch
                });
            }

            list.Add(new RecommendedPrompt
            {
                Id = "live-fatigue-cards",
                Title = "Stamina & Yellow-Card Subs",
                Prompt = "Check stamina and yellow-card risks across our current XI and recommend our substitution order, replacements, and timing.",
                TopicHint = "live",
                Stage = GameStage.LiveMatch
            });

            list.Add(new RecommendedPrompt
            {
                Id = "live-opponent-counter",
                Title = "Counter Opponent Shape Shift",
                Prompt = "Using dugout hints and opponent changes, identify which flank or zone is under the most pressure and suggest 1-2 minimal adjustments.",
                TopicHint = "live",
                Stage = GameStage.LiveMatch
            });

            list.Add(new RecommendedPrompt
            {
                Id = "live-setpiece-final15",
                Title = "Final 15-Minute Game Management",
                Prompt = "How should we balance counter-attack threat and game management in the closing 15 minutes? Give clear trigger conditions and fallback tweaks.",
                TopicHint = "live",
                Stage = GameStage.LiveMatch
            });

            return list;
        }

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
            Prompt = "请检查当前场上 11 人的体能和黄牌风险，给出接下来的换人顺序、对位替补人选及换人时机建议。",
            TopicHint = "live",
            Stage = GameStage.LiveMatch
        });

        list.Add(new RecommendedPrompt
        {
            Id = "live-opponent-counter",
            Title = "应对对手阵型与压迫",
            Prompt = "结合教练席提示与对手最新变化，分析我方当前哪一侧受压最大，提出 1-2 条最小改动的临场应对方案。",
            TopicHint = "live",
            Stage = GameStage.LiveMatch
        });

        list.Add(new RecommendedPrompt
        {
            Id = "live-setpiece-final15",
            Title = "最后阶段节奏控制",
            Prompt = "若比赛进入最后 15 分钟，我应该如何在保持反击威胁与消耗时间之间平衡？给出明确的触发条件和备选微调。",
            TopicHint = "live",
            Stage = GameStage.LiveMatch
        });

        return list;
    }

    private static List<RecommendedPrompt> BuildPreMatchPrompts(GameSnapshot snapshot, SaveMemoryDocument? memory, bool isEnglish)
    {
        var oppName = snapshot.NextOpponent?.OpponentName ?? (isEnglish ? "next opponent" : "下场对手");
        if (isEnglish)
        {
            var list = new List<RecommendedPrompt>
            {
                new()
                {
                    Id = "pre-lineup-plan",
                    Title = $"Pre-Match XI & Plan (vs {oppName})",
                    Prompt = $"Starting from our active tactic/preset and intel on {oppName}, propose In Possession and Out of Possession shapes, roles, starting XI, bench order, and 1 live contingency plan. Flag any missing opponent intel.",
                    TopicHint = "prematch",
                    Stage = GameStage.PreMatch
                },
                new()
                {
                    Id = "pre-fitness-eligibility",
                    Title = "Fitness, Injuries & Rotation",
                    Prompt = "Check fitness, sharpness, injury, and eligibility risks across our starters and recommend safe replacements with IP/OOP role fit.",
                    TopicHint = "prematch",
                    Stage = GameStage.PreMatch
                },
                new()
                {
                    Id = "pre-opposition-exploits",
                    Title = $"Exploit {oppName} Weaknesses",
                    Prompt = $"Analyze {oppName}'s usual shapes and pressing habits, and tell me what first-half signs to watch for.",
                    TopicHint = "prematch",
                    Stage = GameStage.PreMatch
                },
                new()
                {
                    Id = "pre-bench-order",
                    Title = "Bench Order & Match Contingencies",
                    Prompt = "Rank our bench options for protecting a lead, breaking a deadlock, and chasing the match.",
                    TopicHint = "prematch",
                    Stage = GameStage.PreMatch
                }
            };

            if (memory is not null && memory.NextMatchCheckpoints.Count > 0)
            {
                list.Insert(1, new RecommendedPrompt
                {
                    Id = "pre-carryover-checkpoint",
                    Title = "Follow Up Last Match Checkpoint",
                    Prompt = $"Apply the tactical checkpoints saved from our previous post-match review to our lineup and match plan against {oppName}.",
                    TopicHint = "prematch",
                    Stage = GameStage.PreMatch
                });
            }

            return list;
        }

        var zhList = new List<RecommendedPrompt>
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
                Prompt = "请检查本场首发与主要轮换球员的体能、锐度、伤停和参赛资格风险，指出谁需要顶替以及替代者的有球/无球职责适配。",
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
                Prompt = "按不同比赛走势（领先保胜、僵局破门、落后强攻）帮我排定本场替补席优先级和对应的角色变化。",
                TopicHint = "prematch",
                Stage = GameStage.PreMatch
            }
        };

        if (memory is not null && memory.NextMatchCheckpoints.Count > 0)
        {
            zhList.Insert(1, new RecommendedPrompt
            {
                Id = "pre-carryover-checkpoint",
                Title = "复查上场遗留战术目标",
                Prompt = $"结合本存档上次复盘记录的待复查目标，帮我在本场对阵 {oppName} 的排阵与观察指标中落实对应调整。",
                TopicHint = "prematch",
                Stage = GameStage.PreMatch
            });
        }

        return zhList;
    }

    private static List<RecommendedPrompt> BuildPostMatchPrompts(GameSnapshot snapshot, bool isEnglish)
    {
        var opp = snapshot.LastMatchReport?.OpponentName ?? (isEnglish ? "last opponent" : "本场对手");
        var score = snapshot.LastMatchReport?.FinalScore ?? string.Empty;
        return isEnglish
            ? new()
            {
                new()
                {
                    Id = "post-timeline-review",
                    Title = $"Post-Match Timeline ({opp} {score})".Trim(),
                    Prompt = "Place our confirmed in-match adjustments on one timeline with subsequent chances, substitutions, goals, and red cards, flag confounding events, and propose next-match checkpoints.",
                    TopicHint = "postmatch",
                    Stage = GameStage.PostMatch
                },
                new()
                {
                    Id = "post-recovery-training",
                    Title = "Next-Week Recovery & Prep",
                    Prompt = "Based on match minutes played and next week's fixture density, propose a conflict-free team training schedule and individual training plan.",
                    TopicHint = "training",
                    Stage = GameStage.PostMatch
                },
                new()
                {
                    Id = "post-role-audit",
                    Title = "Role Performance & Rotation",
                    Prompt = "Review which players struggled in their IP/OOP roles and suggest rotation or role tweaks for the next match.",
                    TopicHint = "personnel",
                    Stage = GameStage.PostMatch
                },
                new()
                {
                    Id = "post-dev-update",
                    Title = "Update Youth & Loan Tracker",
                    Prompt = "Review recent youth minutes, loan performance, and expiring contracts and update our per-save watchlist.",
                    TopicHint = "development",
                    Stage = GameStage.PostMatch
                }
            }
            : new()
            {
                new()
                {
                    Id = "post-timeline-review",
                    Title = $"赛后时间线复盘（{opp} {score}）".Trim(),
                    Prompt = "请把我确认应用过的临场调整与赛后报告中的机会、换人、进球和红牌放到同一时间线上复盘，标出并发影响事件，并提出下场要复查的战术或训练目标。",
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

    private static List<RecommendedPrompt> BuildTrainingPrompts(bool isEnglish) => isEnglish
        ? new()
        {
            new()
            {
                Id = "train-double-gw",
                Title = "Double-Gameweek Recovery Plan",
                Prompt = "Check match and recovery slots this week, compare keeping match-prep sessions vs recovery, and propose a conflict-free team schedule and rotation plan.",
                TopicHint = "training",
                Stage = GameStage.DoubleGameweekTraining
            },
            new()
            {
                Id = "train-individual",
                Title = "Individual Role & Focus Tweaks",
                Prompt = "Recommend individual position/role training, additional focus, and intensity adjustments for key rotation players and youth prospects.",
                TopicHint = "training",
                Stage = GameStage.DoubleGameweekTraining
            },
            new()
            {
                Id = "train-coach-load",
                Title = "Coach Coverage & Workload Check",
                Prompt = "Audit coaching category coverage and workload and recommend assignment tweaks or staff hires.",
                TopicHint = "staff",
                Stage = GameStage.DoubleGameweekTraining
            },
            new()
            {
                Id = "train-fitness-rotation",
                Title = "Two-Match Rotation Split",
                Prompt = "Plan a two-match rotation split using current fitness and sharpness to reduce injury risk.",
                TopicHint = "prematch",
                Stage = GameStage.DoubleGameweekTraining
            }
        }
        : new()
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

    private static List<RecommendedPrompt> BuildSquadManagementPrompts(GameSnapshot snapshot, SaveMemoryDocument? memory, bool isEnglish)
    {
        var club = string.IsNullOrWhiteSpace(snapshot.Save.ClubName)
            ? (isEnglish ? "the club" : "本队")
            : snapshot.Save.ClubName;

        if (isEnglish)
        {
            var list = new List<RecommendedPrompt>
            {
                new()
                {
                    Id = "mgmt-squad-tactic",
                    Title = $"Audit {club} Squad & Role Fit",
                    Prompt = $"Evaluate {club}'s current squad and tactic for In Possession and Out of Possession role fit, key weaknesses, and recommended starting XI / bench structure. Note any screens that need opening if data is unbound.",
                    TopicHint = "prematch",
                    Stage = GameStage.SquadManagement
                },
                new()
                {
                    Id = "mgmt-scouting",
                    Title = "Squad Gaps & Scouting Plan",
                    Prompt = $"Identify {club}'s priority recruitment gaps considering tactical roles, transfer/wage budgets, and registration rules. Preserve scouted attribute ranges and list missing scouting tasks.",
                    TopicHint = "personnel",
                    Stage = GameStage.SquadManagement
                },
                new()
                {
                    Id = "mgmt-training-week",
                    Title = "Weekly Team & Individual Training",
                    Prompt = $"For {club} on {snapshot.CurrentDate}, propose this week's team training focus, recovery balance, and individual role training priorities.",
                    TopicHint = "training",
                    Stage = GameStage.SquadManagement
                },
                new()
                {
                    Id = "mgmt-staff-gaps",
                    Title = "Staff Coverage & Workload",
                    Prompt = $"Analyze {club}'s coaching, scouting, data analysis, and medical gaps and recommend hires or assignment changes within budget.",
                    TopicHint = "staff",
                    Stage = GameStage.SquadManagement
                },
                new()
                {
                    Id = "mgmt-youth-loan-contract",
                    Title = "Youth, Loans & Expiring Contracts",
                    Prompt = $"Review {club}'s youth prospects, loaned-out players, and expiring contracts, recommending recall, loan extension, or renewal review dates.",
                    TopicHint = "development",
                    Stage = GameStage.SquadManagement
                },
                new()
                {
                    Id = "mgmt-next-match",
                    Title = "Build Pre-Match Contingency Template",
                    Prompt = $"Draft a baseline matchday blueprint for {club} with clear IP/OOP roles plus lead-protection and goal-chasing contingencies.",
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
                    Title = $"Follow Up {top.PlayerName} ({top.Category})",
                    Prompt = $"Review our tracked player {top.PlayerName} ({top.Category}: {top.StatusSummary}) and recommend next steps for role training, loan, or contract renewal.",
                    TopicHint = "development",
                    Stage = GameStage.SquadManagement
                });
            }

            return list;
        }

        var zhList = new List<RecommendedPrompt>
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
            zhList.Insert(2, new RecommendedPrompt
            {
                Id = "mgmt-watch-followup",
                Title = $"跟进 {top.PlayerName}（{top.Category}）",
                Prompt = $"结合本存档记录的 {top.PlayerName}（{top.Category}：{top.StatusSummary}），评估当前是否需要调整角色训练、外租方案或开启续约。",
                TopicHint = "development",
                Stage = GameStage.SquadManagement
            });
        }

        return zhList;
    }
}
