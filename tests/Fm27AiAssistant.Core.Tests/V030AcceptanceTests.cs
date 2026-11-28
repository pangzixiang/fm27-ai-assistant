using System.Net;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Orchestration;
using Fm27AiAssistant.Core.Proactive;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V030AcceptanceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "fm27-v030-" + Guid.NewGuid().ToString("N")[..8]);

    public V030AcceptanceTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void GlobalPreferences_MarkdownReadWrite_PreservesUserSectionsAndUpsertsRules()
    {
        var path = Path.Combine(_tempDir, "AGENTS.md");
        var store = new GlobalPreferencesStore(path);
        store.SaveRawMarkdown("""
            # My Assistant Rules

            <!-- keep this comment: player-authored -->
            ## Coaching Preferences

            - **Pressing**: Balanced
            - **Rotation**: Rest after 60'

            ## Match Day
            - Always check the bench before kickoff.
            """);

        store.UpsertRule("Pressing", "High press");
        store.UpsertRule("Set Pieces", "Near-post corners");
        store.AppendNote("Never sell home-grown players without asking.");
        store.AppendNote("Never sell home-grown players without asking.");

        var raw = store.LoadRawMarkdown();
        Assert.Contains("# My Assistant Rules", raw);
        Assert.Contains("<!-- keep this comment: player-authored -->", raw);
        Assert.Contains("## Match Day", raw);
        Assert.Contains("Always check the bench before kickoff.", raw);
        Assert.Contains("- **Pressing**: High press", raw);
        Assert.Contains("- **Set Pieces**: Near-post corners", raw);
        Assert.DoesNotContain("- **Pressing**: Balanced", raw);
        Assert.Equal(1, raw.Split("Never sell home-grown players", StringSplitOptions.None).Length - 1);

        var rules = store.ParseStructuredRules();
        Assert.Contains(rules, r => r.Key == "Pressing" && r.Value == "High press");
        Assert.Contains(rules, r => r.Key == "Set Pieces" && r.Value == "Near-post corners");

        Assert.True(store.RemoveRule("pressing"));
        Assert.DoesNotContain("- **Pressing**:", store.LoadRawMarkdown());
        Assert.Contains("## Match Day", store.LoadRawMarkdown());
        Assert.False(store.RemoveRule("missing"));
    }

    [Fact]
    public async Task Preferences_SaveScopeOverridesGlobalScope_AndStaysIsolatedAcrossBranches()
    {
        var global = new GlobalPreferencesStore(Path.Combine(_tempDir, "AGENTS.md"));
        global.UpsertRule("Pressing", "Global balanced");
        var cfgStore = new ConfigStore(Path.Combine(_tempDir, "config.json"));
        cfgStore.Save(new AssistantConfig { AgentMode = "legacy" });
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        var gateway = new TestGateway { Snapshot = CreateSnapshot("branch-A") };
        var session = new AssistantSession(cfgStore, memStore, new TestLlm(), gateway,
            globalPreferences: global);

        await session.SetPreferenceAsync("Pressing", "This save high press", "save");
        var memoryA = memStore.Load(gateway.Snapshot.Save);
        Assert.Contains(memoryA.Preferences, p => p.Key == "Pressing" && p.Value == "This save high press");

        var built = PromptBuilder.BuildPrompt(gateway.Snapshot, memoryA,
            new AssistantTurnRequest { UserMessage = "怎么踢？" }, false, global);
        var context = string.Join("\n", built.Messages.Select(m => m.Content));
        Assert.Contains("Global balanced", context);
        Assert.Contains("This save high press", context);
        Assert.Contains("本存档偏好/备注", context);
        Assert.True(context.IndexOf("全局 AGENTS.md", StringComparison.Ordinal) <
                    context.IndexOf("本存档偏好/备注", StringComparison.Ordinal));

        gateway.Snapshot = CreateSnapshot("branch-B");
        var memoryB = memStore.Load(gateway.Snapshot.Save);
        Assert.Empty(memoryB.Preferences);
        Assert.Contains(global.ParseStructuredRules(), r => r.Key == "Pressing" && r.Value == "Global balanced");
    }

    [Fact]
    public async Task AgentTool_UpdateMemory_WritesGlobalAgentsMdOnMainMenu_AndGuardsSaveScope()
    {
        var globalPath = Path.Combine(_tempDir, "AGENTS.md");
        var global = new GlobalPreferencesStore(globalPath);
        var cfgStore = new ConfigStore(Path.Combine(_tempDir, "config.json"));
        cfgStore.Save(new AssistantConfig { AgentMode = "tools", MaxAgentToolRounds = 3 });
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        var gateway = new TestGateway { Snapshot = MainMenuSnapshot() };

        var globalTool = new LlmToolCall("m1", "update_save_memory",
            """{"operation":"set_preference","scope":"global","key":"Pressing","value":"Measured"}""");
        var llm = new TestLlm
        {
            OnTools = (call, _) => call == 0
                ? ToolCallResult(globalTool)
                : TextResult("已记住全局偏好。")
        };
        var session = new AssistantSession(cfgStore, memStore, llm, gateway, globalPreferences: global);
        await session.AskAsync(new AssistantTurnRequest { UserMessage = "请记住全局偏好：逼抢强度=Measured，所有存档通用" });

        Assert.Contains(global.ParseStructuredRules(), r => r.Key == "Pressing" && r.Value == "Measured");

        // Save-scope write must be refused on the main menu and must not touch AGENTS.md.
        var saveTool = new LlmToolCall("m2", "update_save_memory",
            """{"operation":"set_preference","scope":"save","key":"Pressing","value":"Illegal"}""");
        var llm2 = new TestLlm
        {
            OnTools = (call, _) => call == 0 ? ToolCallResult(saveTool) : TextResult("无法写入。")
        };
        var session2 = new AssistantSession(cfgStore, memStore, llm2, gateway, globalPreferences: global);
        var answer = await session2.AskAsync(new AssistantTurnRequest { UserMessage = "请记住当前档偏好：逼抢强度=Illegal" });

        Assert.Contains(answer.ToolTrace, t => !t.Success && t.ToolName == "update_save_memory");
        Assert.Contains(global.ParseStructuredRules(), r => r.Key == "Pressing" && r.Value == "Measured");
        Assert.DoesNotContain(global.LoadRawMarkdown(), "Illegal");
    }

    [Fact]
    public void ProactiveTrigger_ScoreChangeAndRedCard_FireImmediatelyAndDeduplicate()
    {
        var engine = new ProactiveTriggerEngine();
        var config = new AssistantConfig { ProactiveAdviceMode = "all" };
        var start = DateTimeOffset.UtcNow;

        var baseline = LiveSnapshot("m-score", minute: 10, homeScore: 0, awayScore: 0, tired: false);
        Assert.Empty(engine.Evaluate(baseline, config, start));

        var scored = LiveSnapshot("m-score", minute: 12, homeScore: 1, awayScore: 0, tired: false);
        var signals = engine.Evaluate(scored, config, start.AddSeconds(1));
        Assert.Contains(signals, s => s.Kind == ProactiveTriggerKind.MatchScoreChanged && s.Priority == 1);
        Assert.Empty(engine.Evaluate(scored, config, start.AddSeconds(2)));

        var red = scored with
        {
            Match = scored.Match with
            {
                RecentEvents = new List<MatchEventEntry>
                {
                    new() { Minute = 14, EventType = "RedCard", Team = "Away", Summary = "Opponent sent off", PlayerId = 99 }
                }
            }
        };
        var redSignals = engine.Evaluate(red, config, start.AddSeconds(20));
        Assert.Contains(redSignals, s => s.Kind == ProactiveTriggerKind.MatchRedCard && s.Priority == 1);
        Assert.Empty(engine.Evaluate(red, config, start.AddSeconds(21)));
    }

    [Fact]
    public void ProactiveTrigger_FatigueAndDugout_RespectCooldownAndModeFilter()
    {
        var engine = new ProactiveTriggerEngine();
        var config = new AssistantConfig
        {
            ProactiveAdviceMode = "match",
            ProactiveCooldownSeconds = 90,
            ProactiveFatigueThreshold = 70
        };
        var start = DateTimeOffset.UtcNow;
        var live = LiveSnapshot("m-fatigue", minute: 60, homeScore: 1, awayScore: 0, tired: true);
        var fatigue = engine.Evaluate(live, config, start);
        Assert.Contains(fatigue, s => s.Kind == ProactiveTriggerKind.MatchFatigueDrop);
        Assert.Empty(engine.Evaluate(live, config, start.AddSeconds(5)));

        // Pre-match signals are filtered out in "match" mode.
        var preMatch = PreMatchSnapshot("m-pre", matchesThisWeek: 2, withReport: false);
        Assert.Empty(engine.Evaluate(preMatch, config, start.AddSeconds(200)));

        var all = new AssistantConfig { ProactiveAdviceMode = "all", ProactiveCooldownSeconds = 90 };
        var engine2 = new ProactiveTriggerEngine();
        var calm = LiveSnapshot("m-dugout", minute: 50, homeScore: 0, awayScore: 0, tired: false);
        engine2.Evaluate(calm, all, start);
        var hint1 = calm with { Match = calm.Match with { Minute = 51, DugoutHint = "Consider easing off" } };
        var first = engine2.Evaluate(hint1, all, start.AddSeconds(1));
        Assert.Contains(first, s => s.Kind == ProactiveTriggerKind.MatchDugoutHint);
        var hint2 = hint1 with { Match = hint1.Match with { Minute = 52, DugoutHint = "Protect the lead" } };
        Assert.Empty(engine2.Evaluate(hint2, all, start.AddSeconds(20)));
        var later = engine2.Evaluate(hint2 with { Match = hint2.Match with { DugoutHint = "Fresh advice" } }, all, start.AddSeconds(200));
        Assert.Contains(later, s => s.Kind == ProactiveTriggerKind.MatchDugoutHint);
    }

    [Fact]
    public void ProactiveTrigger_AllMode_DetectsPreMatchDoubleGameweekAndPostMatch()
    {
        var engine = new ProactiveTriggerEngine();
        var config = new AssistantConfig { ProactiveAdviceMode = "all", ProactiveCooldownSeconds = 15 };
        var start = DateTimeOffset.UtcNow;

        var lineupRisk = PreMatchSnapshot("m-all", matchesThisWeek: 1, withReport: false);
        var first = engine.Evaluate(lineupRisk, config, start);
        Assert.Contains(first, s => s.Kind == ProactiveTriggerKind.PreMatchLineupRisk);

        var doubleWeek = lineupRisk with { Training = lineupRisk.Training with { MatchesThisWeek = 2 } };
        var second = engine.Evaluate(doubleWeek, config, start.AddSeconds(20));
        Assert.Contains(second, s => s.Kind == ProactiveTriggerKind.DoubleGameweekAlert);

        var postMatch = doubleWeek with
        {
            LastMatchReport = new PostMatchReportSnapshot
            {
                MatchId = "report-1",
                OpponentName = "Rivals",
                FinalScore = "2-1",
                DataHubSummary = new Dictionary<string, string> { ["Summary"] = "Late winner" }
            }
        };
        var third = engine.Evaluate(postMatch, config, start.AddSeconds(40));
        Assert.Contains(third, s => s.Kind == ProactiveTriggerKind.PostMatchSummaryReady);
    }

    [Fact]
    public async Task ProactiveAdvisor_LlmOffline_FallsBackToDeterministicProposalCard()
    {
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        var advisor = new ProactiveAdvisorService(new TestLlm
        {
            OnComplete = (_, _) => new LlmCompletionResult { Success = false, ErrorMessage = "offline" }
        }, memStore, new GlobalPreferencesStore(Path.Combine(_tempDir, "AGENTS.md")));
        var snapshot = LiveSnapshot("m-advisor", minute: 62, homeScore: 1, awayScore: 0, tired: true);
        var signal = new ProactiveEventSignal
        {
            EventFingerprint = "m-advisor|Fatigue|60",
            Kind = ProactiveTriggerKind.MatchFatigueDrop,
            SaveBranchKey = snapshot.Save.SaveBranchKey,
            MatchMinute = 62,
            Headline = "体能下降",
            EvidenceSummary = "两名首发低于 70%",
            Priority = 2
        };
        var card = await advisor.GenerateAsync(signal, snapshot, new AssistantConfig { ProactiveThinkingMode = "off" });
        Assert.True(card.GeneratedByRuleFallback);
        Assert.False(string.IsNullOrWhiteSpace(card.Summary));
        Assert.NotNull(card.Proposal);
        Assert.Contains(card.Proposal!.Steps, s => s.Kind == AssistantActionKind.ToggleTeamTacticalTweak);
    }

    [Fact]
    public async Task ProactiveSuggestion_StaleScoreDrift_BlocksConfirmAndRequiresRefresh()
    {
        var cfgStore = new ConfigStore(Path.Combine(_tempDir, "config.json"));
        cfgStore.Save(new AssistantConfig { AgentMode = "legacy", ProactiveAdviceMode = "all", ProactiveThinkingMode = "off" });
        var memStore = new SaveMemoryStore(Path.Combine(_tempDir, "saves"));
        var gateway = new TestGateway { Snapshot = LiveSnapshot("m-stale", minute: 62, homeScore: 1, awayScore: 0, tired: true) };
        var session = new AssistantSession(cfgStore, memStore, new TestLlm(), gateway,
            globalPreferences: new GlobalPreferencesStore(Path.Combine(_tempDir, "AGENTS.md")));

        var cards = await session.EvaluateProactiveAsync();
        var proposal = Assert.Single(cards, c => c.Proposal is not null).Proposal!;

        gateway.Snapshot = gateway.Snapshot with
        {
            Match = gateway.Snapshot.Match with { Minute = 70, HomeScore = 2 }
        };
        var result = await session.ConfirmProposalAsync(proposal.ProposalId);
        Assert.Equal(VerificationStatus.Stale, result.OverallStatus);
        Assert.Equal(0, gateway.Executions);
        Assert.True(result.RequiresRefreshAndRegenerate);
    }

    [Fact]
    public void ProactiveConfig_ValidationAndCloning_DefaultsToAllNormalizesThinkingModeAndClampsBounds()
    {
        var config = new AssistantConfig();
        Assert.Equal("all", config.ProactiveAdviceMode);
        Assert.Equal("off", config.ProactiveThinkingMode);
        Assert.True(config.ProactiveToastEnabled);

        config.ProactiveAdviceMode = "MATCH";
        config.ProactiveThinkingMode = "HIGH";
        config.ProactiveCooldownSeconds = 1;
        config.ProactiveFatigueThreshold = 200;
        Assert.Empty(config.Validate());
        Assert.Equal("match", config.ProactiveAdviceMode);
        Assert.Equal("high", config.ProactiveThinkingMode);
        Assert.Equal(15, config.ProactiveCooldownSeconds);
        Assert.Equal(85, config.ProactiveFatigueThreshold);

        var clone = config.Clone();
        Assert.Equal("match", clone.ProactiveAdviceMode);
        Assert.Equal("high", clone.ProactiveThinkingMode);
        Assert.Equal(15, clone.ProactiveCooldownSeconds);
        Assert.Equal(85, clone.ProactiveFatigueThreshold);
        Assert.True(clone.ProactiveToastEnabled);

        Assert.Equal("all", AssistantConfig.NormalizeProactiveAdviceMode("nonsense"));
        Assert.Equal("off", AssistantConfig.NormalizeProactiveAdviceMode("off"));
    }

    [Fact]
    public async Task LiveDgxIntegration_ProactiveMatchSuggestion_GeneratesValidTweakProposal()
    {
        var keyFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "opencode", "credentials", "dgx.key");
        var apiKey = Environment.GetEnvironmentVariable("FM27_AI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey) && File.Exists(keyFile))
        {
            apiKey = File.ReadAllText(keyFile).Trim();
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return; // Skip cleanly without local DGX credentials.
        }

        using var client = new OpenAiCompatibleLlmClient();
        var config = new AssistantConfig
        {
            BaseUrl = "http://192.168.1.123:18002/v1",
            Model = "DeepSeek-V4.1-Flash-1017",
            ApiKey = apiKey,
            TimeoutSeconds = 30,
            MaxTokens = 256,
            ProactiveThinkingMode = "off"
        };
        var advisor = new ProactiveAdvisorService(client,
            new SaveMemoryStore(Path.Combine(_tempDir, "saves")),
            new GlobalPreferencesStore(Path.Combine(_tempDir, "AGENTS.md")));
        var snapshot = LiveSnapshot("dgx-proactive", minute: 66, homeScore: 1, awayScore: 0, tired: true);
        var signal = new ProactiveEventSignal
        {
            EventFingerprint = "dgx-proactive|Fatigue|65",
            Kind = ProactiveTriggerKind.MatchFatigueDrop,
            SaveBranchKey = snapshot.Save.SaveBranchKey,
            MatchMinute = 66,
            Headline = "Late fatigue",
            EvidenceSummary = "Two starters below the fatigue threshold",
            Priority = 2
        };

        var card = await advisor.GenerateAsync(signal, snapshot, config);
        Assert.False(string.IsNullOrWhiteSpace(card.Summary));
        Assert.NotNull(card.Proposal);
        Assert.Equal(VerificationStatus.PendingConfirmation, card.Proposal!.Status);
    }

    private static GameSnapshot MainMenuSnapshot() => new()
    {
        Save = new SaveIdentity(),
        CurrentDate = "2026-11-29",
        ContinueFlowState = "MainMenu",
        ActiveScreen = "MainMenu"
    };

    private static GameSnapshot CreateSnapshot(string branch)
    {
        var save = new SaveIdentity
        {
            ClubId = "club-1",
            ClubName = "Test United",
            ManagerName = "Manager",
            SaveFileName = branch + ".fm",
            SaveBranchFingerprint = branch,
            GameVersion = "27.1.1.2511875",
            Language = "schinese"
        };
        return new GameSnapshot
        {
            Save = save,
            CurrentDate = "2026-11-29",
            ContinueFlowState = "Continue",
            ActiveScreen = "Squad",
            Tactic = new TacticSnapshot { TacticName = "Test", InPossessionFormation = "4-3-3" }
        };
    }

    private static GameSnapshot LiveSnapshot(string matchId, int minute, int homeScore, int awayScore, bool tired)
    {
        var players = Enumerable.Range(1, 11).Select(i => new PlayerSnapshot
        {
            PlayerId = i,
            Name = "Player " + i,
            Position = i == 1 ? "GK" : i <= 5 ? "DC" : i <= 8 ? "MC" : "ST",
            Condition = tired && i is 9 or 10 ? 58 : 90
        }).ToList();
        return new GameSnapshot
        {
            Save = new SaveIdentity
            {
                ClubId = "club-1",
                ClubName = "Test United",
                ManagerName = "Manager",
                SaveFileName = "branch.fm",
                SaveBranchFingerprint = "branch",
                GameVersion = "27.1.1.2511875",
                Language = "schinese"
            },
            CurrentDate = "2026-11-29",
            ContinueFlowState = "MatchDay",
            ActiveScreen = "Match",
            Match = new MatchSnapshot
            {
                IsDuringMatch = true,
                MatchId = matchId,
                Period = "SecondHalf",
                Minute = minute,
                HomeTeam = "Test United",
                AwayTeam = "Rivals",
                HumanIsHome = true,
                HomeScore = homeScore,
                AwayScore = awayScore,
                KickoffLineup = players,
                AvailableTeamTweaks = new List<MatchTweakOption>
                {
                    new() { TweakId = "PressLessAggressively", DisplayName = "Press Less Aggressively" },
                    new() { TweakId = "PlayWithMoreUrgency", DisplayName = "Play With More Urgency" }
                }
            },
            Tactic = new TacticSnapshot { TacticName = "Test", InPossessionFormation = "4-3-3" },
            Squad = players
        };
    }

    private static GameSnapshot PreMatchSnapshot(string matchId, int matchesThisWeek, bool withReport)
    {
        var starters = Enumerable.Range(1, 11).Select(i => new TacticSlotSnapshot
        {
            SlotIndex = i - 1,
            PlayerName = "Player " + i,
            PlayerId = i,
            InPossessionRole = "CM",
            OutOfPossessionRole = "CM"
        }).ToList();
        var squad = Enumerable.Range(1, 11).Select(i => new PlayerSnapshot
        {
            PlayerId = i,
            Name = "Player " + i,
            IsInjured = i == 3,
            Condition = i == 4 ? 60 : 90
        }).ToList();
        return new GameSnapshot
        {
            Save = new SaveIdentity
            {
                ClubId = "club-1",
                ClubName = "Test United",
                ManagerName = "Manager",
                SaveFileName = "branch.fm",
                SaveBranchFingerprint = "branch",
                GameVersion = "27.1.1.2511875",
                Language = "schinese"
            },
            CurrentDate = "2026-11-29",
            ContinueFlowState = "SubmitTeam",
            ActiveScreen = "Tactics",
            Tactic = new TacticSnapshot { TacticName = "Test", Starters = starters },
            Squad = squad,
            Training = new TrainingSnapshot { WeekLabel = "Week 12", MatchesThisWeek = matchesThisWeek },
            NextOpponent = new OpponentIntelSnapshot { OpponentName = "Rivals" },
            LastMatchReport = withReport ? new PostMatchReportSnapshot { MatchId = matchId, OpponentName = "Rivals", FinalScore = "1-0" } : null
        };
    }

    private static LlmCompletionResult ToolCallResult(params LlmToolCall[] calls) => new()
    {
        Success = true,
        FinishReason = "tool_calls",
        ToolCalls = calls.ToList()
    };

    private static LlmCompletionResult TextResult(string text) => new()
    {
        Success = true,
        Content = text,
        FinishReason = "stop"
    };

    private sealed class TestGateway : IGameGateway
    {
        public GameSnapshot Snapshot { get; set; } = new();
        public int Executions { get; private set; }

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default)
        {
            Executions++;
            return Task.FromResult(new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Message = "Applied"
            });
        }

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }

    private sealed class TestLlm : ILlmClient
    {
        public Func<int, IReadOnlyList<LlmMessage>, LlmCompletionResult>? OnTools { get; init; }
        public Func<AssistantConfig, IReadOnlyList<LlmMessage>, LlmCompletionResult>? OnComplete { get; init; }
        private int _toolCalls;

        public Task<LlmCompletionResult> CompleteAsync(AssistantConfig config, IReadOnlyList<LlmMessage> messages, CancellationToken cancellationToken = default) =>
            Task.FromResult(OnComplete?.Invoke(config, messages) ?? TextResult("ok"));

        public Task<LlmCompletionResult> CompleteStreamingAsync(AssistantConfig config, IReadOnlyList<LlmMessage> messages,
            Action<string, string>? onProgress, CancellationToken cancellationToken = default) =>
            CompleteAsync(config, messages, cancellationToken);

        public Task<LlmHealthCheckResult> CheckConnectionAsync(AssistantConfig config, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LlmHealthCheckResult { Reachable = true, Message = "ok" });

        public Task<LlmCompletionResult> CompleteWithToolsStreamingAsync(AssistantConfig config, IReadOnlyList<LlmMessage> messages,
            IReadOnlyList<LlmToolDefinition>? tools, Action<string, string>? onProgress, CancellationToken cancellationToken = default)
        {
            var index = _toolCalls++;
            return Task.FromResult(OnTools?.Invoke(index, messages) ?? TextResult("ok"));
        }
    }
}
