using System.Net;
using System.Text;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Orchestration;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed partial class AcceptanceSuiteTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "fm27-ai-tests-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class FakeLlmClient : ILlmClient
    {
        public Func<AssistantConfig, IReadOnlyList<LlmMessage>, LlmCompletionResult>? OnComplete { get; set; }
        public List<IReadOnlyList<LlmMessage>> SeenMessages { get; } = new();

        public Task<LlmCompletionResult> CompleteAsync(
            AssistantConfig config,
            IReadOnlyList<LlmMessage> messages,
            CancellationToken cancellationToken = default)
        {
            SeenMessages.Add(messages);
            if (OnComplete is not null)
            {
                return Task.FromResult(OnComplete(config, messages));
            }

            return Task.FromResult(new LlmCompletionResult
            {
                Success = true,
                Content = "收到，已结合当前 FM27 存档数据完成分析。",
                LatencyMs = 42,
                Model = config.Model
            });
        }

        public Task<LlmHealthCheckResult> CheckConnectionAsync(
            AssistantConfig config,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new LlmHealthCheckResult
            {
                Reachable = true,
                LatencyMs = 15,
                Models = new List<string> { config.Model },
                Message = "OK"
            });
    }

    private sealed class FakeGameGateway : IGameGateway
    {
        public GameSnapshot Snapshot { get; set; } = CreateBaseSnapshot("branch-A");
        public Func<ActionStep, GameSnapshot, GameActionApplyResult>? OnExecute { get; set; }
        public Func<ActionStep, GameSnapshot, GameActionApplyResult>? OnReadback { get; set; }
        public List<ActionStep> ExecutedSteps { get; } = new();
        public int ReadbackCount { get; private set; }

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<GameActionApplyResult> ExecuteStepAsync(
            ActionStep step,
            GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default)
        {
            ExecutedSteps.Add(step);
            if (OnExecute is not null)
            {
                return Task.FromResult(OnExecute(step, currentSnapshot));
            }

            return Task.FromResult(new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Message = "Applied and verified",
                ReadbackBefore = step.Diff.Before,
                ReadbackAfter = step.Diff.After
            });
        }

        public Task<GameActionApplyResult> ReadbackStepAsync(
            ActionStep step,
            GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default)
        {
            ReadbackCount++;
            if (OnReadback is not null)
            {
                return Task.FromResult(OnReadback(step, currentSnapshot));
            }

            return Task.FromResult(new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Applied,
                Message = "Readback confirmed applied",
                ReadbackAfter = step.Diff.After
            });
        }
    }

    private static GameSnapshot CreateBaseSnapshot(string branchFingerprint, bool duringMatch = false, int homeScore = 1, int awayScore = 0)
    {
        return new GameSnapshot
        {
            Save = new SaveIdentity
            {
                ClubId = "602",
                ClubName = "Arsenal",
                ManagerName = "Test Coach",
                SaveFileName = $"Arsenal_{branchFingerprint}.fm",
                SaveBranchFingerprint = branchFingerprint,
                GameVersion = "27.1.1+2511875",
                Language = "schinese"
            },
            CurrentDate = "2026-10-15",
            ContinueFlowState = duringMatch ? "Match" : "CanContinue",
            ActiveScreen = duringMatch ? "MatchDay" : "Tactics",
            CanApplyWrites = true,
            Tactic = new TacticSnapshot
            {
                ActiveSlot = 1,
                TacticName = "4-3-3 控制高位",
                TacticalStyle = "ControlPossession",
                Mentality = "Positive",
                InPossessionFormation = "4-3-3 DM Wide",
                OutOfPossessionFormation = "4-4-2 Mid Block",
                OverallEffectiveness = "78",
                Starters = new List<TacticSlotSnapshot>
                {
                    new() { SlotIndex = 1, PositionLabel = "DR", InPossessionRole = "IWB-Su", OutOfPossessionRole = "FB-De", PlayerId = 101, PlayerName = "Ben White", Effectiveness = "76" },
                    new() { SlotIndex = 9, PositionLabel = "ST", InPossessionRole = "AF-At", OutOfPossessionRole = "PF-Su", PlayerId = 102, PlayerName = "Kai Havertz", Effectiveness = "81" }
                }
            },
            NextOpponent = new OpponentIntelSnapshot
            {
                OpponentName = "Liverpool",
                IsHomeMatch = false,
                Competition = "Premier League",
                MatchDate = "2026-10-18",
                InPossessionFormation = "4-2-3-1",
                OutOfPossessionFormation = null,
                PressingTendency = "High Press",
                MissingDataNotes = new List<string> { "无球阵型样本不足，仅基于近 2 场球探录像。" }
            },
            Squad = new List<PlayerSnapshot>
            {
                new() { PlayerId = 101, Name = "Ben White", Age = 29, Position = "D (RC)", Condition = 74, Sharpness = 90, ContractExpiry = "2027-06-30", WageText = "£150K p/w" },
                new() { PlayerId = 102, Name = "Kai Havertz", Age = 27, Position = "AM (C), ST", Condition = 92, Sharpness = 95, ContractExpiry = "2028-06-30" },
                new() { PlayerId = 103, Name = "Jurrien Timber", Age = 25, Position = "D (RLC)", Condition = 96, Sharpness = 88, InPossessionRoleFit = "IWB-Su (82)", OutOfPossessionRoleFit = "FB-De (84)" },
                new() { PlayerId = 104, Name = "Injured Wing", Age = 22, Position = "AM (R)", Condition = 50, IsInjured = true },
                new() { PlayerId = 105, Name = "Ethan Nwaneri", Age = 19, Position = "AM (RC)", Condition = 95, MinutesPlayed = 180, BestRole = "AP-Su", IsYouthProspect = true, ContractExpiry = "2027-06-30" },
                new() { PlayerId = 106, Name = "Loan Striker", Age = 20, Position = "ST", IsOnLoan = true, LoanClub = "Southampton", AverageRating = 6.32, LoanReportSummary = "近5场仅替补出场1次" }
            },
            Match = new MatchSnapshot
            {
                IsDuringMatch = duringMatch,
                MatchId = "match-2026-10-18-liv",
                Period = duringMatch ? "SecondHalf" : string.Empty,
                Minute = duringMatch ? 65 : 0,
                HomeTeam = "Arsenal",
                AwayTeam = "Liverpool",
                HumanIsHome = true,
                HomeScore = homeScore,
                AwayScore = awayScore,
                IsPlaying = duringMatch,
                ActiveMatchScreen = "MatchDay",
                OpponentShapeNote = "对手变阵 4-2-4 加强前场压迫",
                KickoffLineup = new List<PlayerSnapshot>
                {
                    new() { PlayerId = 103, Name = "Jurrien Timber", Position = "DR", Condition = 71 },
                    new() { PlayerId = 102, Name = "Kai Havertz", Position = "ST", Condition = 66, HasYellowCard = true }
                },
                AvailableTeamTweaks = new List<MatchTweakOption>
                {
                    new()
                    {
                        TweakId = "EaseOffPressing",
                        NumericId = 7,
                        DisplayName = "降低逼抢",
                        ConflictsWith = new List<string> { "PressMoreUrgently" },
                        AffectedInstructions = new List<string> { "降低逼抢强度", "保持阵型紧凑" }
                    },
                    new()
                    {
                        TweakId = "PressMoreUrgently",
                        NumericId = 8,
                        DisplayName = "加强逼抢",
                        ConflictsWith = new List<string> { "EaseOffPressing" }
                    }
                }
            },
            Training = new TrainingSnapshot
            {
                WeekLabel = "2026-10-19 周（一周双赛）",
                MatchesThisWeek = 2,
                IsDelegatedToStaff = false,
                WeeklySchedule = new List<TrainingSessionSlot>
                {
                    new() { DayOfWeek = "Monday", SlotIndex = 0, SessionName = "Match Preview" },
                    new() { DayOfWeek = "Tuesday", SlotIndex = 0, SessionName = "UCL vs Bayern", IsMatchSlot = true, IsLocked = true },
                    new() { DayOfWeek = "Wednesday", SlotIndex = 0, SessionName = "Recovery", IsRecoverySlot = true },
                    new() { DayOfWeek = "Thursday", SlotIndex = 0, SessionName = "Attacking Movement" },
                    new() { DayOfWeek = "Saturday", SlotIndex = 0, SessionName = "PL vs Chelsea", IsMatchSlot = true, IsLocked = true }
                },
                IndividualPlans = new List<IndividualTrainingRecord>
                {
                    new() { PlayerId = 105, PlayerName = "Ethan Nwaneri", PositionRoleFocus = "AM(C) AP", AdditionalFocus = "Quickness", Intensity = "Normal" }
                }
            },
            Scouting = new ScoutingOverviewSnapshot
            {
                TransferBudgetText = "£45M",
                WageBudgetRemainingText = "£180K p/w",
                ScoutingBudgetText = "£2.4M",
                RegistrationRules = new List<string> { "最多 17 名非本土球员" },
                Candidates = new List<PlayerSnapshot>
                {
                    new()
                    {
                        PlayerId = 901,
                        Name = "Partially Scouted LB",
                        Age = 21,
                        Position = "D (L)",
                        ScoutGrade = "B+",
                        ScoutKnowledgePercent = "45%",
                        EstimatedCostText = "£18M-£26M",
                        WageText = null,
                        InPossessionRoleFit = "IWB-Su",
                        OutOfPossessionRoleFit = "FB-De",
                        EligibilityNote = "需确认非本土报名名额",
                        Attributes = new Dictionary<string, AttributeValue>
                        {
                            ["Tackling"] = new() { Name = "抢断", Min = 12, Max = 15 },
                            ["Pace"] = new() { Name = "速度", Exact = 15 }
                        }
                    }
                }
            },
            Staff = new StaffOverviewSnapshot
            {
                StaffBudgetSummary = "剩余 2 名教练名额",
                CategoryCoverage = new Dictionary<string, string>
                {
                    ["Defending Tactical"] = "3.5★（负荷重）",
                    ["Medical"] = "缺 1 名运动科学家"
                },
                CandidateStaff = new List<StaffMemberSnapshot>
                {
                    new()
                    {
                        StaffId = 501,
                        Name = "Text-Rated Coach",
                        Department = "Coaching",
                        Role = "First Team Coach",
                        WageText = "£8K p/w",
                        Attributes = new Dictionary<string, AttributeValue>
                        {
                            ["Defending"] = new() { Name = "防守训练", TextDescription = "出色 (Very Good)" },
                            ["Tactical"] = new() { Name = "战术指导", TextDescription = "优秀 (Good)" }
                        }
                    }
                }
            }
        };
    }

    [Fact]
    public async Task Criterion1_ConfigSaveMaskingAndOfflineGracefulFallback()
    {
        var cfgStore = new ConfigStore(Path.Combine(_tempDir, "config.json"));
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        var llm = new FakeLlmClient
        {
            OnComplete = (_, _) => new LlmCompletionResult
            {
                Success = false,
                ErrorMessage = "Connection refused (DGX offline)",
                LatencyMs = 310,
                Model = "DeepSeek-V4.1-Flash-1017"
            }
        };
        var gateway = new FakeGameGateway { Snapshot = CreateBaseSnapshot("branch-A", duringMatch: true) };
        var session = new AssistantSession(cfgStore, memStore, llm, gateway);

        var errs = session.UpdateConfig(new AssistantConfig
        {
            BaseUrl = "http://192.168.1.123:18002/v1",
            Model = "DeepSeek-V4.1-Flash-1017",
            ApiKey = "sk-local-secret-12345678",
            ThinkingMode = "low",
            EnableThinking = true
        });
        Assert.Empty(errs);
        Assert.Equal("sk-l...5678", session.GetConfig(redacted: true).ApiKey);
        Assert.Equal("sk-local-secret-12345678", session.GetConfig(redacted: false).ApiKey);
        Assert.Equal("low", session.GetConfig().EffectiveThinkingMode);

        string? seenTurnThinkingMode = null;
        llm.OnComplete = (cfg, _) =>
        {
            seenTurnThinkingMode = cfg.EffectiveThinkingMode;
            return new LlmCompletionResult
            {
                Success = false,
                ErrorMessage = "Connection refused (DGX offline)",
                LatencyMs = 310,
                Model = cfg.Model
            };
        };

        var reply = await session.AskAsync(new AssistantTurnRequest
        {
            UserMessage = "第65分钟怎么稳住比分？",
            ThinkingMode = "high"
        });
        Assert.Equal("high", seenTurnThinkingMode);
        Assert.Equal("high", reply.ThinkingModeUsed);
        Assert.Equal("low", session.GetConfig().EffectiveThinkingMode); // Saved default unchanged by per-turn override.
        Assert.False(reply.Success);
        Assert.True(reply.LlmUnavailableFallbackUsed);
        Assert.Contains("离线保护模式", reply.AssistantText);
        Assert.Contains("Arsenal", reply.AssistantText);
    }

    [Fact]
    public async Task Criterion2_PreMatchMissingIntelAndEligibilityGuard()
    {
        var snap = CreateBaseSnapshot("branch-A", duringMatch: false);
        var (evidence, missing, warnings) = PreMatchAnalyzer.Analyze(snap);
        Assert.NotEmpty(evidence);
        Assert.Contains(missing, m => m.Contains("无球阵型样本不足"));
        Assert.Contains(warnings, w => w.Contains("Ben White") && w.Contains("体能偏低"));

        var gateway = new FakeGameGateway { Snapshot = snap };
        var engine = new ActionExecutionEngine(gateway);

        var injuredLineupProposal = new ActionProposal
        {
            SaveBranchKey = snap.Save.SaveBranchKey,
            Category = "PreMatch",
            Title = "错误排上受伤球员",
            Steps = new List<ActionStep>
            {
                new()
                {
                    Kind = AssistantActionKind.ApplyPreMatchLineupSlot,
                    Title = "安排 Injured Wing 首发",
                    RequiresOutsideMatch = true,
                    TargetPlayerId = 104
                }
            }
        };

        var result = await engine.ConfirmAndApplyAsync(injuredLineupProposal);
        Assert.Equal(VerificationStatus.Rejected, result.OverallStatus);
        Assert.Empty(gateway.ExecutedSteps);
    }

    [Fact]
    public async Task Criterion3_LiveTweakPendingAppliedCancelAndStaleScoreGuard()
    {
        var snap = CreateBaseSnapshot("branch-A", duringMatch: true, homeScore: 1, awayScore: 0);
        var gateway = new FakeGameGateway { Snapshot = snap };
        var cfgStore = new ConfigStore(Path.Combine(_tempDir, "config.json"));
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        var session = new AssistantSession(cfgStore, memStore, new FakeLlmClient(), gateway);

        // 1. Apply EaseOffPressing -> returns PendingInGame
        gateway.OnExecute = (_, _) => new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.PendingInGame,
            Message = "已在 TacticPendingTweakOps 中登记，等待比赛中断生效",
            ReadbackBefore = "Active=False",
            ReadbackAfter = "Pending=Apply:EaseOffPressing"
        };

        var enableProposal = LiveMatchAnalyzer.BuildTweakProposal(snap, "EaseOffPressing", turnOff: false, "领先且前场体能降至66%，降低逼抢稳守");
        await session.StageProposalAsync(enableProposal);
        var enableResult = await session.ConfirmProposalAsync(enableProposal.ProposalId);
        Assert.Equal(VerificationStatus.PendingInGame, enableResult.OverallStatus);

        // 2. Score changes to 1-1 -> old proposal must become Stale and request refresh/regenerate!
        var secondProposal = LiveMatchAnalyzer.BuildTweakProposal(snap, "EaseOffPressing", turnOff: false, "旧比分提案");
        await session.StageProposalAsync(secondProposal);
        gateway.Snapshot = CreateBaseSnapshot("branch-A", duringMatch: true, homeScore: 1, awayScore: 1);

        var staleResult = await session.ConfirmProposalAsync(secondProposal.ProposalId);
        Assert.Equal(VerificationStatus.Stale, staleResult.OverallStatus);
        Assert.True(staleResult.RequiresRefreshAndRegenerate);
        Assert.Contains("1-0", staleResult.StaleReason);
        Assert.Contains("1-1", staleResult.StaleReason);

        // 3. Cancel tweak as separate confirmable action once active
        var activeSnap = gateway.Snapshot with
        {
            Match = gateway.Snapshot.Match with { ActiveTeamTweaks = new List<string> { "EaseOffPressing" } }
        };
        gateway.Snapshot = activeSnap;
        gateway.OnExecute = (_, _) => new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Applied,
            Message = "已取消并确认停用 EaseOffPressing",
            ReadbackBefore = "Active=True",
            ReadbackAfter = "Active=False"
        };

        var cancelProposal = LiveMatchAnalyzer.BuildTweakProposal(activeSnap, "EaseOffPressing", turnOff: true, "被扳平后取消降低逼抢");
        await session.StageProposalAsync(cancelProposal);
        var cancelResult = await session.ConfirmProposalAsync(cancelProposal.ProposalId);
        Assert.Equal(VerificationStatus.Applied, cancelResult.OverallStatus);
    }

    [Fact]
    public async Task Criterion4_DoubleGameweekTrainingConflictCheckAndSafeApply()
    {
        var snap = CreateBaseSnapshot("branch-A", duringMatch: false);
        var gateway = new FakeGameGateway { Snapshot = snap };
        var engine = new ActionExecutionEngine(gateway);

        // Attempt to overwrite Tuesday match slot and Wednesday recovery slot -> blocked!
        var conflictProposal = new ActionProposal
        {
            SaveBranchKey = snap.Save.SaveBranchKey,
            Category = "Training",
            Title = "冲突训练安排",
            Steps = new List<ActionStep>
            {
                new()
                {
                    Kind = AssistantActionKind.ApplyTeamTrainingSession,
                    Title = "周二改高强度进攻",
                    RequiresOutsideMatch = true,
                    Parameters = new Dictionary<string, string> { ["dayOfWeek"] = "Tuesday", ["slotIndex"] = "0", ["sessionName"] = "Attacking" }
                },
                new()
                {
                    Kind = AssistantActionKind.ApplyTeamTrainingSession,
                    Title = "周三恢复改体能",
                    RequiresOutsideMatch = true,
                    Parameters = new Dictionary<string, string> { ["dayOfWeek"] = "Wednesday", ["slotIndex"] = "0", ["sessionName"] = "Endurance" }
                }
            }
        };

        var blocked = await engine.ConfirmAndApplyAsync(conflictProposal);
        Assert.Equal(VerificationStatus.Rejected, blocked.OverallStatus);
        Assert.Contains("比赛占用时段", blocked.Summary);
        Assert.Contains("赛后恢复时段", blocked.Summary);

        // Non-conflicting Thursday session + individual training -> succeeds!
        var validProposal = new ActionProposal
        {
            SaveBranchKey = snap.Save.SaveBranchKey,
            Category = "Training",
            Title = "双赛周合理备战",
            Steps = new List<ActionStep>
            {
                new()
                {
                    Kind = AssistantActionKind.ApplyTeamTrainingSession,
                    Title = "周四改定位球备战",
                    RequiresOutsideMatch = true,
                    Parameters = new Dictionary<string, string> { ["dayOfWeek"] = "Thursday", ["slotIndex"] = "0", ["sessionName"] = "Set Pieces" }
                },
                new()
                {
                    Kind = AssistantActionKind.ApplyIndividualTraining,
                    Title = "Ethan Nwaneri 个人额外训练改为敏捷",
                    RequiresOutsideMatch = true,
                    TargetPlayerId = 105,
                    Parameters = new Dictionary<string, string> { ["playerId"] = "105", ["additionalFocus"] = "Agility" }
                }
            }
        };

        var applied = await engine.ConfirmAndApplyAsync(validProposal);
        Assert.Equal(VerificationStatus.Applied, applied.OverallStatus);
        Assert.Equal(2, gateway.ExecutedSteps.Count);
    }

    [Fact]
    public void Criterion5_PersonnelPreservesScoutRangesAndTextStaffGranularity()
    {
        var snap = CreateBaseSnapshot("branch-A");
        var ranked = PersonnelAnalyzer.RankScoutingCandidates(snap.Scouting);
        Assert.Single(ranked);
        var candidate = ranked[0];
        Assert.Contains("12-15", candidate.InPossessionEvidence);
        Assert.Contains(candidate.MissingScoutOrDataItems, m => m.Contains("球探遮蔽属性区间"));
        Assert.Contains(candidate.MissingScoutOrDataItems, m => m.Contains("薪资要求未知"));
        Assert.Contains(candidate.MissingScoutOrDataItems, m => m.Contains("非本土报名名额"));

        var staffNotes = PersonnelAnalyzer.SummarizeStaffGaps(snap.Staff);
        Assert.Contains(staffNotes, n => n.Contains("出色 (Very Good)") && n.Contains("文字粒度"));
        Assert.Contains(staffNotes, n => n.Contains("Medical"));
    }

    [Fact]
    public async Task Criterion6_PostMatchUnifiedTimelineAndYouthLoanContractPersistence()
    {
        var snap = CreateBaseSnapshot("branch-A");
        var report = new PostMatchReportSnapshot
        {
            MatchId = "match-2026-10-18-liv",
            OpponentName = "Liverpool",
            FinalScore = "2-1",
            Events = new List<MatchEventEntry>
            {
                new() { Minute = 66, EventType = "Sub", Team = "Arsenal", Summary = "替补登场：Trossard 换下 Havertz" },
                new() { Minute = 72, EventType = "Chance", Team = "Liverpool", Summary = "对手远射偏出" },
                new() { Minute = 84, EventType = "Goal", Team = "Arsenal", Summary = "反击锁定胜局 2-1" }
            }
        };

        var appliedActions = new List<AppliedActionRecord>
        {
            new()
            {
                ProposalId = "p1",
                MatchId = "match-2026-10-18-liv",
                MatchMinute = 65,
                Title = "启用降低逼抢",
                PrimaryKind = AssistantActionKind.ToggleTeamTacticalTweak,
                Status = VerificationStatus.Applied,
                ReadbackSummary = "第65分钟生效"
            }
        };

        var review = PostMatchDevelopmentAnalyzer.BuildUnifiedTimeline(report, appliedActions);
        Assert.Equal(4, review.Timeline.Count);
        Assert.Equal(65, review.Timeline[0].Minute);
        Assert.True(review.Timeline[0].HasConcurrentConfoundingEvent); // Concurrent 66' sub!
        Assert.NotEmpty(review.NextMatchCheckpoints);

        // Verify youth + loan + contract watchlist auto-persists into save memory for next Q&A.
        var cfgStore = new ConfigStore(Path.Combine(_tempDir, "config.json"));
        cfgStore.Save(new AssistantConfig { AgentMode = "legacy" });
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        var llm = new FakeLlmClient();
        var gateway = new FakeGameGateway { Snapshot = snap };
        var session = new AssistantSession(cfgStore, memStore, llm, gateway);

        await session.AskAsync(new AssistantTurnRequest { UserMessage = "复盘一下青训、外租和到期合同" });
        var memory = memStore.Load(snap.Save);
        Assert.Contains(memory.DevelopmentWatchlist, w => w.Category == "Youth" && w.PlayerName == "Ethan Nwaneri");
        Assert.Contains(memory.DevelopmentWatchlist, w => w.Category == "Loan" && w.PlayerName == "Loan Striker");
        Assert.Contains(memory.DevelopmentWatchlist, w => w.Category == "Contract" && w.PlayerName == "Ben White");

        // Second session instance (simulating restart) brings watchlist back into LLM prompt!
        var restartedSession = new AssistantSession(cfgStore, memStore, llm, gateway);
        await restartedSession.AskAsync(new AssistantTurnRequest { UserMessage = "下个月谁要复查？" });
        var secondPrompt = string.Join("\n", llm.SeenMessages.Last().Select(m => m.Content));
        Assert.Contains("Ethan Nwaneri", secondPrompt);
        Assert.Contains("Loan Striker", secondPrompt);
    }

    [Fact]
    public async Task Criterion7_SameClubSaveBranchIsolationPartialStopAndUnverifiedIdempotency()
    {
        var cfgStore = new ConfigStore(Path.Combine(_tempDir, "config.json"));
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        var gateway = new FakeGameGateway { Snapshot = CreateBaseSnapshot("branch-A") };
        var session = new AssistantSession(cfgStore, memStore, new FakeLlmClient(), gateway);

        // 1. Two save branches of the SAME club ("Arsenal") stay completely isolated.
        await session.SetPreferenceAsync("PressingStyle", "Conservative");
        var proposalA = new ActionProposal
        {
            SaveBranchKey = gateway.Snapshot.Save.SaveBranchKey,
            Category = "PreMatch",
            Title = "Branch A Only Proposal",
            Steps = new List<ActionStep> { new() { Kind = AssistantActionKind.ApplyPreMatchTeamInstruction, Title = "Step A" } }
        };
        await session.StageProposalAsync(proposalA);

        gateway.Snapshot = CreateBaseSnapshot("branch-B");
        var memB = memStore.Load(gateway.Snapshot.Save);
        Assert.Empty(memB.Preferences);
        Assert.Empty(memB.PendingProposals);

        var crossBranchConfirm = await session.ConfirmProposalAsync(proposalA.ProposalId);
        Assert.Equal(VerificationStatus.Rejected, crossBranchConfirm.OverallStatus);

        // 2. Partial-apply halt: step 1 succeeds, step 2 fails -> step 3 MUST NOT execute!
        var engine = new ActionExecutionEngine(gateway);
        var callIndex = 0;
        gateway.OnExecute = (_, _) =>
        {
            callIndex++;
            return callIndex == 1
                ? new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Step 1 ok" }
                : new GameActionApplyResult { Submitted = false, ObservedStatus = VerificationStatus.Failed, Message = "Step 2 rejected by FM27" };
        };

        var multiStep = new ActionProposal
        {
            SaveBranchKey = gateway.Snapshot.Save.SaveBranchKey,
            Category = "PreMatch",
            Title = "3-step tactic update",
            Steps = new List<ActionStep>
            {
                new() { Kind = AssistantActionKind.ApplyPreMatchTacticSlot, Title = "Step 1" },
                new() { Kind = AssistantActionKind.ApplyPreMatchRole, Title = "Step 2" },
                new() { Kind = AssistantActionKind.ApplyPreMatchLineupSlot, Title = "Step 3 (must not run)" }
            }
        };

        var partial = await engine.ConfirmAndApplyAsync(multiStep);
        Assert.Equal(VerificationStatus.PartialStopped, partial.OverallStatus);
        Assert.Equal(2, gateway.ExecutedSteps.Count); // Step 3 stopped!
        Assert.NotNull(partial.ReadbackSnapshot);

        // 3. Unverified toggle protection: first submit returns Unverified -> retry reads back instead of double-toggling!
        gateway.Snapshot = CreateBaseSnapshot("branch-B", duringMatch: true);
        gateway.ExecutedSteps.Clear();
        gateway.OnExecute = (_, _) => new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Unverified,
            Message = "绑定树尚未返回状态"
        };
        gateway.OnReadback = (_, _) => new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = VerificationStatus.Applied,
            Message = "回读确认已生效"
        };

        var toggleProposal = LiveMatchAnalyzer.BuildTweakProposal(gateway.Snapshot, "EaseOffPressing", turnOff: false, "测试防重复翻转");
        var firstAttempt = await engine.ConfirmAndApplyAsync(toggleProposal);
        Assert.Equal(VerificationStatus.Unverified, firstAttempt.OverallStatus);
        Assert.Single(gateway.ExecutedSteps);

        var secondAttempt = await engine.ConfirmAndApplyAsync(toggleProposal);
        Assert.Equal(VerificationStatus.Applied, secondAttempt.OverallStatus);
        Assert.Single(gateway.ExecutedSteps); // Did NOT re-submit ToggleTacticalTweakEvent!
        Assert.Equal(1, gateway.ReadbackCount);
    }

    [Fact]
    public void StagePromptRecommender_AdaptsToStageAndRespectsConfigurableCount()
    {
        // 1. Main menu stage
        var menuSnap = new GameSnapshot();
        var menuRecs = StagePromptRecommender.Recommend(menuSnap, null, requestedCount: 2);
        Assert.Equal(GameStage.MainMenu, menuRecs.Stage);
        Assert.Equal(2, menuRecs.Prompts.Count);

        // 2. Live match stage (leading 1-0 at 65')
        var liveSnap = CreateBaseSnapshot("branch-A", duringMatch: true, homeScore: 1, awayScore: 0);
        var liveRecs = StagePromptRecommender.Recommend(liveSnap, null, requestedCount: 4);
        Assert.Equal(GameStage.LiveMatch, liveRecs.Stage);
        Assert.Equal(4, liveRecs.Prompts.Count);
        Assert.Contains(liveRecs.Prompts, p => p.Title.Contains("领先稳守") && p.Prompt.Contains("65"));

        // 3. Pre-match stage (NextOpponent present)
        var preSnap = CreateBaseSnapshot("branch-A", duringMatch: false);
        var preRecs = StagePromptRecommender.Recommend(preSnap, null, requestedCount: 3);
        Assert.Equal(GameStage.PreMatch, preRecs.Stage);
        Assert.Equal(3, preRecs.Prompts.Count);
        Assert.Contains(preRecs.Prompts, p => p.Title.Contains("Liverpool"));

        // 4. Double-gameweek training stage (when NextOpponent is null)
        var trainSnap = preSnap with { NextOpponent = null };
        var trainRecs = StagePromptRecommender.Recommend(trainSnap, null, requestedCount: 3);
        Assert.Equal(GameStage.DoubleGameweekTraining, trainRecs.Stage);
        Assert.Equal(3, trainRecs.Prompts.Count);

        // 5. Squad management daily stage (in-save, single/0 match week, no immediate next opponent)
        var dailySnap = trainSnap with { Training = new TrainingSnapshot { MatchesThisWeek = 0 } };
        var dailyRecs = StagePromptRecommender.Recommend(dailySnap, null, requestedCount: 5);
        Assert.Equal(GameStage.SquadManagement, dailyRecs.Stage);
        Assert.Equal(5, dailyRecs.Prompts.Count);
        Assert.Contains(dailyRecs.Prompts, p => p.Title.Contains("Arsenal"));

        // 6. Count = 0 hides recommendations cleanly, and config validates bounds (0..8)
        var zeroRecs = StagePromptRecommender.Recommend(dailySnap, null, requestedCount: 0);
        Assert.Empty(zeroRecs.Prompts);
        Assert.NotEmpty(new AssistantConfig { RecommendedPromptCount = 9 }.Validate());
        Assert.Empty(new AssistantConfig { RecommendedPromptCount = 5 }.Validate());

        // 7. English & Auto language resolution + English prompts and recommendations
        Assert.True(Fm27AiAssistant.Core.Localization.AssistantLanguage.IsEnglish("auto", "english"));
        Assert.False(Fm27AiAssistant.Core.Localization.AssistantLanguage.IsEnglish("auto", "chinese"));
        Assert.True(Fm27AiAssistant.Core.Localization.AssistantLanguage.IsEnglish("en", "chinese"));
        Assert.False(Fm27AiAssistant.Core.Localization.AssistantLanguage.IsEnglish("zh-CN", "english"));

        var enLiveRecs = StagePromptRecommender.Recommend(liveSnap, null, requestedCount: 3, isEnglish: true);
        Assert.Contains("Live Match", enLiveRecs.StageLabel);
        Assert.Contains(enLiveRecs.Prompts, p => p.Title.Contains("Protect Lead"));
        Assert.Equal("Low", AssistantConfig.FormatThinkingModeLabel("low", isEnglish: true));

        var enMessages = PromptBuilder.BuildMessages(liveSnap, new SaveMemoryDocument(), new AssistantTurnRequest { UserMessage = "How do we hold the lead?" }, isEnglish: true);
        Assert.Contains("Respond clearly and concisely in English", enMessages[0].Content);
    }

    [Fact]
    public void ReleaseUpdater_ComparesSemVerParsesReleaseAndVerifiesSha256()
    {
        Assert.True(Fm27AiAssistant.Core.Updates.ReleaseUpdater.CompareSemVer("v0.1.1", "0.1.0") > 0);
        Assert.Equal(0, Fm27AiAssistant.Core.Updates.ReleaseUpdater.CompareSemVer("v0.1.1", "0.1.1"));
        Assert.True(Fm27AiAssistant.Core.Updates.ReleaseUpdater.CompareSemVer("0.2.0", "0.1.9") > 0);

        const string sampleReleaseJson = """
        {
          "tag_name": "v0.1.2",
          "html_url": "https://github.com/pangzixiang/fm27-ai-assistant/releases/tag/v0.1.2",
          "assets": [
            { "name": "FM27AiAssistant-v0.1.2-plugin-only.zip", "browser_download_url": "https://example.invalid/plugin-only.zip" },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://example.invalid/SHA256SUMS.txt" }
          ]
        }
        """;

        var check = Fm27AiAssistant.Core.Updates.ReleaseUpdater.ParseReleaseJson(sampleReleaseJson, "0.1.1", isEnglish: true);
        Assert.True(check.Success);
        Assert.True(check.HasUpdate);
        Assert.Equal("0.1.2", check.LatestVersion);
        Assert.Equal("FM27AiAssistant-v0.1.2-plugin-only.zip", check.PluginZipFileName);
        Assert.Contains("Update available", check.Message);

        var bytes = Encoding.UTF8.GetBytes("test-zip-bytes");
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        var validSums = $"{hash}  FM27AiAssistant-v0.1.2-plugin-only.zip\n";
        Assert.True(Fm27AiAssistant.Core.Updates.ReleaseUpdater.VerifySha256FromSumsText(validSums, "FM27AiAssistant-v0.1.2-plugin-only.zip", bytes, out var err));
        Assert.Null(err);

        var badSums = "0000000000000000000000000000000000000000000000000000000000000000  FM27AiAssistant-v0.1.2-plugin-only.zip\n";
        Assert.False(Fm27AiAssistant.Core.Updates.ReleaseUpdater.VerifySha256FromSumsText(badSums, "FM27AiAssistant-v0.1.2-plugin-only.zip", bytes, out var badErr));
        Assert.Contains("mismatch", badErr);
    }

    [Fact]
    public void ContextManagement_Layer1_DynamicPruningRoutesLiveMatchVsPersonnel()
    {
        var liveSnap = CreateBaseSnapshot("branch-ctx", duringMatch: true, homeScore: 1, awayScore: 0);
        var memory = new SaveMemoryDocument
        {
            SaveBranchKey = liveSnap.Save.SaveBranchKey,
            Identity = liveSnap.Save,
            DevelopmentWatchlist = new List<DevelopmentWatchItem>
            {
                new() { PlayerId = 105, PlayerName = "Ethan Nwaneri", Category = "Youth", StatusSummary = "出场偏少", RecommendedAction = "杯赛轮换" }
            }
        };

        var liveBuilt = PromptBuilder.BuildPrompt(liveSnap, memory, new AssistantTurnRequest
        {
            UserMessage = "第65分钟我们领先1-0，要不要降低逼抢？"
        });
        var liveContext = liveBuilt.Messages[1].Content;

        Assert.Equal(ContextFocusScope.LiveMatch, liveBuilt.Metrics.FocusScope);
        Assert.Contains("[临场状态]", liveContext);
        Assert.Contains("EaseOffPressing", liveContext);
        Assert.DoesNotContain("[引援与球探]", liveContext);
        Assert.DoesNotContain("[职员]", liveContext);
        Assert.DoesNotContain("Partially Scouted LB", liveContext);
        Assert.DoesNotContain("Text-Rated Coach", liveContext);
        Assert.DoesNotContain("[本存档青训/外租/续约跟踪]", liveContext);

        // Off-pitch personnel question routes to Personnel and includes full scouting, staff & watchlist.
        var offPitchSnap = CreateBaseSnapshot("branch-ctx", duringMatch: false);
        var personnelBuilt = PromptBuilder.BuildPrompt(offPitchSnap, memory, new AssistantTurnRequest
        {
            UserMessage = "帮我盘点球探候选、职员短板和合同续约跟踪"
        });
        var personnelContext = personnelBuilt.Messages[1].Content;

        Assert.Equal(ContextFocusScope.Personnel, personnelBuilt.Metrics.FocusScope);
        Assert.Contains("[引援与球探]", personnelContext);
        Assert.Contains("Partially Scouted LB", personnelContext);
        Assert.Contains("[职员]", personnelContext);
        Assert.Contains("Text-Rated Coach", personnelContext);
        Assert.Contains("[本存档青训/外租/续约跟踪]", personnelContext);
        Assert.True(liveBuilt.Metrics.SnapshotContextChars < personnelBuilt.Metrics.SnapshotContextChars);
    }

    [Fact]
    public void ContextManagement_Layer2_HistoryCompressionBudgetAndStageDateTransition()
    {
        var snap = CreateBaseSnapshot("branch-ctx2", duringMatch: true, homeScore: 1, awayScore: 0);
        var longTableReply = "### 赛前分析\n| 位置 | 球员 | 角色 |\n| --- | --- | --- |\n| GK | Raya | SK |\n| DR | White | IWB |\n| ST | Havertz | AF |\n"
            + new string('详', 800)
            + "\n结论：保持稳守反击。\n```fm27-proposals\n[{\"title\":\"dummy\"}]\n```";

        var memory = new SaveMemoryDocument
        {
            SaveBranchKey = snap.Save.SaveBranchKey,
            Identity = snap.Save,
            RecentConversation = new List<ConversationTurnRecord>
            {
                new() { Role = "user", Content = "三天前的赛前备战问题", GameDate = "2026-10-12", StageTag = "PreMatch" },
                new() { Role = "assistant", Content = longTableReply, GameDate = "2026-10-12", StageTag = "PreMatch" },
                new() { Role = "user", Content = "半场休息怎么调整？", GameDate = "2026-10-15", StageTag = "LiveMatch" },
                new() { Role = "assistant", Content = "半场保持阵型紧凑，注意黄牌风险。", GameDate = "2026-10-15", StageTag = "LiveMatch" }
            }
        };

        var built = PromptBuilder.BuildPrompt(snap, memory, new AssistantTurnRequest { UserMessage = "第65分钟继续问" });

        // Messages: [0]=system, [1]=context, [2..5]=4 historical turns, [6]=current user message.
        Assert.Equal(7, built.Messages.Count);
        var earlierUser = built.Messages[2].Content;
        var earlierAssistant = Assert.IsType<string>(built.Messages[3].Content);
        var sameStageAssistant = built.Messages[5].Content;

        // Date/Stage changed -> transition marker prepended.
        Assert.Contains("[历史节点: 2026-10-12 · PreMatch]", earlierUser);
        Assert.Contains("[历史节点: 2026-10-12 · PreMatch]", earlierAssistant);
        // Table & proposal JSON stripped + length capped.
        Assert.Contains("[表格略：3 行]", earlierAssistant);
        Assert.DoesNotContain("fm27-proposals", earlierAssistant);
        Assert.True(earlierAssistant.Length <= PromptBuilder.MaxHistoryAssistantTurnChars + 60);
        // Same date & stage -> no redundant transition prefix.
        Assert.DoesNotContain("[历史节点:", sameStageAssistant);
        Assert.True(built.Metrics.HistoryChars <= PromptBuilder.MaxTotalHistoryChars);
    }

    [Fact]
    public async Task ContextManagement_Layer3_StartNewConversationClearsWindowPreservesLongTermMemory()
    {
        var cfgStore = new ConfigStore(Path.Combine(_tempDir, "config.json"));
        cfgStore.Save(new AssistantConfig { AgentMode = "legacy" });
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        var llm = new FakeLlmClient();
        var gateway = new FakeGameGateway { Snapshot = CreateBaseSnapshot("branch-reset") };
        var session = new AssistantSession(cfgStore, memStore, llm, gateway);

        await session.SetPreferenceAsync("Pressing", "High intensity first half");
        await session.AskAsync(new AssistantTurnRequest { UserMessage = "第一句：讨论右后卫人选 UNIQUE_TOKEN_OLD_CHAT" });
        await session.AskAsync(new AssistantTurnRequest { UserMessage = "第二句：继续追问" });

        // Before reset: old chat token appears in prompt history.
        Assert.Contains("UNIQUE_TOKEN_OLD_CHAT", string.Join("\n", llm.SeenMessages.Last().Select(m => m.Content)));

        // Reset conversation -> clears active chat window while preserving long-term save memory!
        var resetDoc = await session.StartNewConversationAsync();
        Assert.Equal(resetDoc.RecentConversation.Count, resetDoc.ActiveConversationStartIndex);
        Assert.NotEmpty(resetDoc.Preferences);
        Assert.NotEmpty(resetDoc.DevelopmentWatchlist);

        await session.AskAsync(new AssistantTurnRequest { UserMessage = "开启新话题：看看职员和偏好" });
        var freshPrompt = string.Join("\n", llm.SeenMessages.Last().Select(m => m.Content));
        Assert.DoesNotContain("UNIQUE_TOKEN_OLD_CHAT", freshPrompt);
        Assert.Contains("High intensity first half", freshPrompt);
        Assert.Contains("Ethan Nwaneri", freshPrompt);
    }

    [Fact]
    public async Task ContextManagement_Layer4_AutoRollingSummaryCompactsAfterSixTurns()
    {
        var cfgStore = new ConfigStore(Path.Combine(_tempDir, "config.json"));
        cfgStore.Save(new AssistantConfig { AgentMode = "legacy" });
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        AssistantConfig? compactionConfigSeen = null;
        var llm = new FakeLlmClient
        {
            OnComplete = (cfg, msgs) =>
            {
                if (msgs[0].Content?.Contains("压缩为精简记忆摘要") == true)
                {
                    compactionConfigSeen = cfg;
                    return new LlmCompletionResult
                    {
                        Success = true,
                        Content = "- 已决定首发使用 4-3-3 控制高位。\n- 注意 Ben White 体能偏低，65分钟后考虑降低逼抢。",
                        LatencyMs = 25,
                        Model = cfg.Model
                    };
                }

                return new LlmCompletionResult
                {
                    Success = true,
                    Content = "收到，已基于当前数据给出建议。",
                    LatencyMs = 30,
                    Model = cfg.Model
                };
            }
        };
        var gateway = new FakeGameGateway { Snapshot = CreateBaseSnapshot("branch-compact") };
        var session = new AssistantSession(cfgStore, memStore, llm, gateway);

        // Send 6 turns (12 messages) -> hits AutoCompactThresholdMessages (12) and triggers background compaction.
        for (var i = 1; i <= 6; i++)
        {
            var resp = await session.AskAsync(new AssistantTurnRequest { UserMessage = $"第 {i} 轮战术讨论" });
            Assert.True(resp.Success);
            Assert.NotNull(resp.ContextMetrics);
        }

        await session.WaitForPendingCompactionAsync();

        Assert.NotNull(compactionConfigSeen);
        Assert.Equal("off", compactionConfigSeen!.EffectiveThinkingMode);
        Assert.Equal(360, compactionConfigSeen.MaxTokens);

        var memAfterCompact = memStore.Load(gateway.Snapshot.Save);
        Assert.False(string.IsNullOrWhiteSpace(memAfterCompact.RollingSummary));
        Assert.Equal(4, memAfterCompact.RollingSummaryTurnCount); // 8 oldest messages compacted = 4 turns
        Assert.Equal(8, memAfterCompact.ActiveConversationStartIndex); // Latest 4 messages (2 turns) kept verbatim!

        // 7th turn must inject the rolling summary into the context and keep only the latest 2 turns verbatim.
        var turn7 = await session.AskAsync(new AssistantTurnRequest { UserMessage = "第 7 轮继续聊战术" });
        Assert.NotNull(turn7.ContextMetrics);
        Assert.True(turn7.ContextMetrics!.HasRollingSummary);
        Assert.Equal(4, turn7.ContextMetrics.RollingSummaryTurnCount);
        Assert.Equal(4, turn7.ContextMetrics.IncludedHistoryMessageCount);

        var turn7Context = llm.SeenMessages.Last()[1].Content;
        Assert.Contains("[本段早期对话压缩摘要（已压缩 4 轮）]", turn7Context);
        Assert.Contains("已决定首发使用 4-3-3 控制高位", turn7Context);
    }

    [Fact]
    public void PreMatchContext_IncludesSelectedBenchAndOpponentEvidence()
    {
        var snap = CreateBaseSnapshot("branch-bench", duringMatch: false);
        snap = snap with
        {
            Tactic = snap.Tactic with
            {
                Bench = new List<TacticSlotSnapshot>
                {
                    new() { SlotIndex = 11, PositionLabel = "S1", PlayerId = 103, PlayerName = "Jurrien Timber" },
                    new() { SlotIndex = 12, PositionLabel = "S2", PlayerId = 105, PlayerName = "Ethan Nwaneri" }
                }
            },
            NextOpponent = snap.NextOpponent! with
            {
                TacticalStyle = "Gegenpress",
                RecentFormEvidence = new List<string> { "主教练：Arne Slot", "近期状态：W W D W W" }
            }
        };

        var built = PromptBuilder.BuildPrompt(snap, new SaveMemoryDocument(), new AssistantTurnRequest
        {
            UserMessage = "分析下一场赛前首发、替补和对手"
        });
        var ctx = built.Messages[1].Content;
        Assert.Contains("[已选替补席] 共 2 人", ctx);
        Assert.Contains("S1: Jurrien Timber", ctx);
        Assert.Contains("S2: Ethan Nwaneri", ctx);
        Assert.Contains("风格:Gegenpress", ctx);
        Assert.Contains("主教练：Arne Slot", ctx);
    }

    [Fact]
    public async Task LiveDgxIntegrationSmokeTest_WhenLocalKeyAvailable()
    {
        var keyFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "opencode", "credentials", "dgx.key");
        var apiKey = Environment.GetEnvironmentVariable("FM27_AI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey) && File.Exists(keyFile))
        {
            apiKey = File.ReadAllText(keyFile).Trim();
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return; // Skip cleanly on CI or machines without local DGX credentials.
        }

        using var client = new OpenAiCompatibleLlmClient();
        var config = new AssistantConfig
        {
            BaseUrl = "http://192.168.1.123:18002/v1",
            Model = "DeepSeek-V4.1-Flash-1017",
            ApiKey = apiKey,
            TimeoutSeconds = 30,
            MaxTokens = 384,
            EnableThinking = false
        };

        var health = await client.CheckConnectionAsync(config);
        Assert.True(health.Reachable, health.Message);
        Assert.Contains("DeepSeek-V4.1-Flash-1017", health.Models);

        var snap = CreateBaseSnapshot("dgx-live-test", duringMatch: true);
        var memory = new SaveMemoryDocument { SaveBranchKey = snap.Save.SaveBranchKey, Identity = snap.Save };
        var messages = PromptBuilder.BuildMessages(snap, memory, new AssistantTurnRequest
        {
            UserMessage = "第65分钟我们1-0领先但前场体能降到66%，请简短建议是否启用 EaseOffPressing 并附上 fm27-proposals 块。"
        });

        var completion = await client.CompleteAsync(config, messages);
        Assert.True(completion.Success, completion.ErrorMessage);
        Assert.True(completion.LatencyMs > 0);
        Assert.False(string.IsNullOrWhiteSpace(completion.Content));
    }
}
