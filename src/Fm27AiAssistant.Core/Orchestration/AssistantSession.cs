using System.Collections.Concurrent;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Localization;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Proactive;
using Fm27AiAssistant.Core.Skills;
using Fm27AiAssistant.Core.Updates;

namespace Fm27AiAssistant.Core.Orchestration;

public sealed class AssistantSession
{
    public const int AutoCompactThresholdMessages = 12; // 6 user+assistant turns
    public const int AutoCompactKeepRecentMessages = 4; // Keep latest 2 turns verbatim

    private readonly ConfigStore _configStore;
    private readonly SaveMemoryStore _memoryStore;
    private readonly GlobalPreferencesStore _globalPreferences;
    private readonly ILlmClient _llmClient;
    private readonly IGameGateway _gateway;
    private readonly ActionExecutionEngine _actionEngine;
    private readonly ReleaseUpdater _updater;
    private readonly SemaphoreSlim _compactionGate = new(1, 1);
    private readonly SemaphoreSlim _confirmationGate = new(1, 1);
    private readonly ConcurrentDictionary<(string Url, string Model), byte> _unsupportedTools = new();
    private UpdateCheckResult? _lastUpdateCheck;
    private Task? _lastCompactionTask;

    private AssistantConfig _config;

    public string CurrentVersion { get; }
    public string? PluginInstallDirectory { get; }
    public SkillCatalog Skills { get; }
    public GlobalPreferencesStore GlobalPreferences { get; }
    public ProactiveTriggerEngine ProactiveTriggers { get; } = new();
    public ProactiveAdvisorService ProactiveAdvisor { get; }

    public AssistantSession(
        ConfigStore configStore,
        SaveMemoryStore memoryStore,
        ILlmClient llmClient,
        IGameGateway gateway,
        string currentVersion = "0.4.4",
        string? pluginInstallDirectory = null,
        ReleaseUpdater? updater = null,
        SkillCatalog? skills = null,
        GlobalPreferencesStore? globalPreferences = null)
    {
        _configStore = configStore;
        _memoryStore = memoryStore;
        _globalPreferences = globalPreferences ?? new GlobalPreferencesStore();
        _llmClient = llmClient;
        _gateway = gateway;
        CurrentVersion = currentVersion;
        PluginInstallDirectory = pluginInstallDirectory;
        _actionEngine = new ActionExecutionEngine(gateway);
        _updater = updater ?? new ReleaseUpdater();
        Skills = skills ?? new SkillCatalog();
        GlobalPreferences = _globalPreferences;
        ProactiveAdvisor = new ProactiveAdvisorService(llmClient, memoryStore, _globalPreferences);
        _config = _configStore.Load();
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(GameSnapshot? snapshot = null, CancellationToken cancellationToken = default)
    {
        var result = await _updater.CheckLatestAsync(CurrentVersion, ResolveIsEnglish(snapshot), cancellationToken);
        _lastUpdateCheck = result;
        return result;
    }

    public async Task<UpdateApplyResult> ApplyLatestUpdateAsync(GameSnapshot? snapshot = null, CancellationToken cancellationToken = default)
    {
        var isEn = ResolveIsEnglish(snapshot);
        var check = _lastUpdateCheck ?? await CheckForUpdatesAsync(snapshot, cancellationToken);
        if (!check.Success)
        {
            return new UpdateApplyResult { Success = false, Message = check.Message };
        }

        if (!check.HasUpdate)
        {
            return new UpdateApplyResult
            {
                Success = true,
                TargetVersion = check.LatestVersion,
                Message = check.Message
            };
        }

        return await _updater.DownloadVerifyAndStageAsync(
            check,
            PluginInstallDirectory,
            armWindowsDeferredSwap: true,
            isEn,
            cancellationToken);
    }

    public AssistantConfig GetConfig(bool redacted = false) =>
        redacted ? _config.Redacted() : _config.Clone();

    private readonly object _configWrite = new();

    public List<string> UpdateConfig(AssistantConfig updated)
    {
        var errors = updated.Validate();
        if (errors.Count > 0)
        {
            return errors;
        }

        lock (_configWrite)
        {
            var next = updated.Clone();
            _configStore.Save(next);
            _config = next;
        }
        return errors;
    }

    public Task<LlmHealthCheckResult> TestConnectionAsync(CancellationToken cancellationToken = default) =>
        _llmClient.CheckConnectionAsync(_config, cancellationToken);

    public Task<LlmHealthCheckResult> TestConnectionAsync(AssistantConfig candidate, CancellationToken cancellationToken = default) =>
        _llmClient.CheckConnectionAsync(candidate, cancellationToken);

    public async Task<(GameSnapshot Snapshot, SaveMemoryDocument Memory)> RefreshContextAsync(
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        return (snapshot, SyncObservedMemory(snapshot));
    }

    private SaveMemoryDocument SyncObservedMemory(GameSnapshot snapshot)
    {
        var memory = _memoryStore.Load(snapshot.Save);

        // Automatically sync observed youth/loan/contract development watch items into this save branch.
        var extractedWatch = PostMatchDevelopmentAnalyzer.ExtractDevelopmentWatchlist(snapshot);
        if (extractedWatch.Count > 0 && snapshot.Save.IsLoaded)
        {
            memory = _memoryStore.Update(snapshot.Save, doc =>
            {
                foreach (var item in extractedWatch)
                {
                    var idx = doc.DevelopmentWatchlist.FindIndex(w =>
                        w.PlayerId == item.PlayerId && string.Equals(w.Category, item.Category, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0)
                    {
                        if (!doc.DevelopmentWatchlist[idx].IsUserManaged) doc.DevelopmentWatchlist[idx] = item;
                    }
                    else
                    {
                        doc.DevelopmentWatchlist.Add(item);
                    }
                }
            });
        }

        return memory;
    }

    public bool ResolveIsEnglish(GameSnapshot? snapshot = null) =>
        AssistantLanguage.IsEnglish(_config.PreferredLanguage, snapshot?.Save.Language);

    public async Task<StageRecommendationSet> GetRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var (snapshot, memory) = await RefreshContextAsync(cancellationToken);
        return StagePromptRecommender.Recommend(snapshot, memory, _config.RecommendedPromptCount, ResolveIsEnglish(snapshot));
    }

    public StageRecommendationSet GetRecommendationsFromCached(GameSnapshot snapshot, SaveMemoryDocument? memory) =>
        StagePromptRecommender.Recommend(snapshot, memory, _config.RecommendedPromptCount, ResolveIsEnglish(snapshot));

    /// <summary>
    /// Evaluates proactive triggers for the current snapshot, generates at most a few cards, and
    /// stages any validated proposal into the current save branch. Never writes FM27 state.
    /// </summary>
    public async Task<IReadOnlyList<ProactiveSuggestionCard>> EvaluateProactiveAsync(
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        return await EvaluateProactiveAsync(snapshot, isFullSample: true, cancellationToken);
    }

    public async Task<IReadOnlyList<ProactiveSuggestionCard>> EvaluateProactiveAsync(
        GameSnapshot sample, bool isFullSample, CancellationToken cancellationToken = default)
    {
        var signals = ProactiveTriggers.Evaluate(sample, _config, isFullSample: isFullSample);
        if (signals.Count == 0) return Array.Empty<ProactiveSuggestionCard>();

        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        if (!SameProactiveContext(sample, snapshot)) return Array.Empty<ProactiveSuggestionCard>();

        if (!snapshot.Match.IsDuringMatch)
        {
            snapshot = snapshot with { ScreenContext = sample.ScreenContext };
            var generated = await Task.WhenAll(signals.Select(signal =>
                PrepareProactiveCardAsync(signal, snapshot, cancellationToken)));
            return generated.OfType<ProactiveSuggestionCard>().ToList();
        }

        var cards = new List<ProactiveSuggestionCard>();
        foreach (var signal in signals)
        {
            var card = await PrepareProactiveCardAsync(signal, snapshot, cancellationToken);
            if (card is not null) cards.Add(card);
        }
        return cards;
    }

    public async Task<ProactiveSuggestionCard?> PrepareProactiveCardAsync(
        ProactiveEventSignal signal, GameSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        if (!CanShowProactive(snapshot, signal)) return null;

        var card = await ProactiveAdvisor.GenerateAsync(signal, snapshot, _config, cancellationToken);
        var current = await _gateway.CaptureLightHeaderAsync(cancellationToken);
        if (!CanShowProactive(current, signal) || !SameProactiveContext(snapshot, current)) return null;

        if (card.Proposal is not { } proposal) return card;
        AgentToolExecutor.ValidateProposal(proposal, snapshot);
        var staged = proposal with { IsProactive = true };
        _memoryStore.Update(snapshot.Save, doc =>
        {
            var discard = doc.PendingProposals.Where(p => p.IsProactive &&
                p.Status is VerificationStatus.PendingConfirmation or VerificationStatus.Stale)
                .SkipLast(7).Select(p => p.ProposalId).ToHashSet(StringComparer.Ordinal);
            doc.PendingProposals.RemoveAll(p => discard.Contains(p.ProposalId));
            doc.PendingProposals.Add(staged);
        });
        return card with { Proposal = staged };
    }

    private bool CanShowProactive(GameSnapshot snapshot, ProactiveEventSignal signal)
    {
        var mode = AssistantConfig.NormalizeProactiveAdviceMode(_config.ProactiveAdviceMode);
        return snapshot.Save.IsLoaded && snapshot.Save.SaveBranchKey == signal.SaveBranchKey &&
            (mode == "all" || mode == "match" && snapshot.Match.IsDuringMatch) &&
            (signal.MatchId is null || snapshot.Match.MatchId == signal.MatchId);
    }

    private static bool SameProactiveContext(GameSnapshot before, GameSnapshot current) =>
        before.Save.SaveBranchKey == current.Save.SaveBranchKey &&
        before.Match.IsDuringMatch == current.Match.IsDuringMatch &&
        (before.Match.IsDuringMatch
            ? before.Match.MatchId == current.Match.MatchId &&
              before.Match.HomeScore == current.Match.HomeScore && before.Match.AwayScore == current.Match.AwayScore &&
              before.Match.Period == current.Match.Period
            : before.CurrentDate == current.CurrentDate && before.ContinueFlowState == current.ContinueFlowState);

    public Task<AssistantTurnResponse> AskAsync(
        AssistantTurnRequest request,
        CancellationToken cancellationToken = default) =>
        AskAsync(request, onStreamProgress: null, cancellationToken);

    public Task<AssistantTurnResponse> AskAsync(
        AssistantTurnRequest request,
        Action<string, string>? onStreamProgress,
        CancellationToken cancellationToken = default) =>
        AskAsync(request, onStreamProgress is null ? null : update =>
            onStreamProgress(update.ReasoningSoFar, update.ContentSoFar), cancellationToken);

    public async Task<AssistantTurnResponse> AskAsync(
        AssistantTurnRequest request,
        Action<AgentStreamUpdate>? onAgentProgress,
        CancellationToken cancellationToken = default)
    {
        var effectiveConfig = _config.Clone();
        var usedTools = CanUseTools(effectiveConfig);
        var snapshot = usedTools
            ? await _gateway.CaptureLightHeaderAsync(cancellationToken)
            : await _gateway.CaptureSnapshotAsync(cancellationToken);
        var isEnglish = AssistantLanguage.IsEnglish(effectiveConfig.PreferredLanguage, snapshot.Save.Language);
        var memory = SyncObservedMemory(snapshot);
        effectiveConfig.PreferredLanguage = isEnglish ? AssistantLanguage.English : AssistantLanguage.Chinese;
        if (!string.IsNullOrWhiteSpace(request.ThinkingMode))
        {
            var overrideMode = AssistantConfig.NormalizeThinkingMode(request.ThinkingMode);
            effectiveConfig.ThinkingMode = overrideMode;
            effectiveConfig.EnableThinking = overrideMode != "off";
        }

        var usedThinkingMode = effectiveConfig.EffectiveThinkingMode;
        var trace = new List<AgentToolCallRecord>();
        var staged = new List<ActionProposal>();
        AgentToolExecutor? executor = null;
        var built = BuildTurnPrompt(snapshot, memory, request, isEnglish, usedTools);
        LlmCompletionResult llm;
        if (usedTools)
        {
            executor = new AgentToolExecutor(_gateway, snapshot, _memoryStore, Skills, isEnglish, cancellationToken,
                request.UserMessage, _globalPreferences);
            llm = await RunAgentLoopAsync(built.Messages, snapshot, effectiveConfig, executor, trace, staged,
                onAgentProgress, isEnglish, cancellationToken);
            if (llm.ToolsUnsupportedError && effectiveConfig.AgentMode == "auto" && trace.Count == 0)
            {
                _unsupportedTools.TryAdd(CapabilityKey(effectiveConfig), 0);
                usedTools = false;
                (snapshot, memory) = await RefreshContextAsync(cancellationToken);
                built = BuildTurnPrompt(snapshot, memory, request, isEnglish, false);
                onAgentProgress?.Invoke(new AgentStreamUpdate());
                llm = await CompleteLegacyAsync(effectiveConfig, built.Messages, onAgentProgress, cancellationToken);
            }
        }
        else
        {
            llm = await CompleteLegacyAsync(effectiveConfig, built.Messages, onAgentProgress, cancellationToken);
        }

        if (executor?.CapturedSnapshot is { } observed)
        {
            snapshot = observed;
            SyncObservedMemory(snapshot);
        }
        var (preEvidence, preMissing, preWarnings) = PreMatchAnalyzer.Analyze(snapshot);
        var outputTruncated = llm.FinishReason == "length";
        if (!llm.Success)
        {
            var fallback = BuildOfflineFallbackAdvice(snapshot, preEvidence, preMissing, preWarnings, llm.ErrorMessage, isEnglish);
            return new AssistantTurnResponse
            {
                Success = false,
                AssistantText = fallback,
                ErrorMessage = llm.ErrorMessage,
                LatencyMs = llm.LatencyMs,
                ModelUsed = llm.Model,
                ThinkingModeUsed = usedThinkingMode,
                SaveBranchKey = snapshot.Save.SaveBranchKey,
                EvidenceSummary = preEvidence,
                MissingDataNotes = preMissing,
                LlmUnavailableFallbackUsed = true,
                OutputTruncated = outputTruncated,
                ContextMetrics = built.Metrics,
                ToolTrace = trace,
                UsedAgentToolLoop = usedTools
            };
        }

        var (cleanText, proposals) = ProposalParser.Extract(llm.Content, snapshot);
        if (usedTools)
        {
            foreach (var proposal in proposals)
            {
                if (executor is null) break;
                try
                {
                    var live = await executor.SnapshotAsync();
                    var bound = proposal with
                    {
                        ExpectedMatchFingerprint = live.Match.IsDuringMatch ? live.Match.StateFingerprint : null,
                        ProposedAtMatchMinute = live.Match.IsDuringMatch ? live.Match.Minute : null,
                        ProposedAtScore = live.Match.IsDuringMatch ? $"{live.Match.HomeScore}-{live.Match.AwayScore}" : null,
                        Steps = proposal.Steps.Select(s =>
                        {
                            // In-match mentality and tactic-slot switches are applied from the match bar, not the Portal tactics page.
                            var duringMatch = s.Kind == AssistantActionKind.ToggleTeamTacticalTweak ||
                                              (live.Match.IsDuringMatch &&
                                               s.Kind is AssistantActionKind.SetTacticMentality or AssistantActionKind.SwitchTacticSlot or AssistantActionKind.ApplyPreMatchRole);
                            return s with { RequiresDuringMatch = duringMatch, RequiresOutsideMatch = !duringMatch };
                        }).ToList()
                    };
                    AgentToolExecutor.ValidateProposal(bound, live);
                    staged.Add(bound);
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
                {
                    // A rejected fallback block remains a text-only recommendation.
                }
            }
            proposals = staged.DistinctBy(ProposalKey).TakeLast(10).ToList();
        }
        if (string.IsNullOrWhiteSpace(cleanText))
            cleanText = ActionSummary(proposals.Count, isEnglish);
        var stageTag = PromptBuilder.ResolveStageTag(snapshot);
        SaveMemoryDocument? updatedMemory = null;

        if (snapshot.Save.IsLoaded)
        {
            // If the player switched saves while the model/tools were running, never persist this
            // turn into the old branch. The UI will refresh the newly active branch instead.
            var currentHeader = await _gateway.CaptureLightHeaderAsync(cancellationToken);
            if (currentHeader.Save.SaveBranchKey != snapshot.Save.SaveBranchKey)
            {
                return new AssistantTurnResponse
                {
                    Success = true,
                    AssistantText = cleanText,
                    ReasoningContent = llm.ReasoningContent,
                    LatencyMs = llm.LatencyMs,
                    ModelUsed = llm.Model,
                    ThinkingModeUsed = usedThinkingMode,
                    SaveBranchKey = snapshot.Save.SaveBranchKey,
                    Proposals = proposals,
                    EvidenceSummary = preEvidence,
                    MissingDataNotes = preMissing,
                    OutputTruncated = outputTruncated,
                    ContextMetrics = built.Metrics,
                    ToolTrace = trace,
                    UsedAgentToolLoop = usedTools
                };
            }

            updatedMemory = _memoryStore.Update(snapshot.Save, doc =>
            {
                doc.RecentConversation.Add(new ConversationTurnRecord
                {
                    Role = "user",
                    Content = request.UserMessage,
                    GameDate = snapshot.CurrentDate,
                    StageTag = stageTag
                });
                doc.RecentConversation.Add(new ConversationTurnRecord
                {
                    Role = "assistant",
                    Content = cleanText,
                    LatencyMs = llm.LatencyMs,
                    GameDate = snapshot.CurrentDate,
                    StageTag = stageTag
                });

                foreach (var proposal in proposals)
                {
                    doc.PendingProposals.RemoveAll(p => p.ProposalId == proposal.ProposalId);
                    doc.PendingProposals.Add(proposal);
                }

                // Keep pending proposals trimmed to latest 10.
                if (doc.PendingProposals.Count > 10)
                {
                    doc.PendingProposals = doc.PendingProposals.Skip(doc.PendingProposals.Count - 10).ToList();
                }
            });

            var activeCount = updatedMemory.RecentConversation.Count - Math.Clamp(updatedMemory.ActiveConversationStartIndex, 0, updatedMemory.RecentConversation.Count);
            if (activeCount >= AutoCompactThresholdMessages)
            {
                ScheduleBackgroundCompaction(snapshot, isEnglish);
            }
        }

        return new AssistantTurnResponse
        {
            Success = true,
            AssistantText = cleanText,
            ReasoningContent = llm.ReasoningContent,
            LatencyMs = llm.LatencyMs,
            ModelUsed = llm.Model,
            ThinkingModeUsed = usedThinkingMode,
            SaveBranchKey = snapshot.Save.SaveBranchKey,
            Proposals = proposals,
            EvidenceSummary = preEvidence,
            MissingDataNotes = preMissing,
            LlmUnavailableFallbackUsed = false,
            OutputTruncated = outputTruncated,
            ContextMetrics = built.Metrics,
            ToolTrace = trace,
            UsedAgentToolLoop = usedTools
        };
    }

    private bool CanUseTools(AssistantConfig config) => config.AgentMode == "tools" ||
        (config.AgentMode == "auto" && !_unsupportedTools.ContainsKey(CapabilityKey(config)));

    private static (string, string) CapabilityKey(AssistantConfig config) =>
        (config.BaseUrl.Trim().TrimEnd('/'), config.Model.Trim());

    private PromptBuildResult BuildTurnPrompt(GameSnapshot snapshot, SaveMemoryDocument memory,
        AssistantTurnRequest request, bool english, bool agent) =>
        agent ? PromptBuilder.BuildAgentInitialPrompt(snapshot, memory, request, Skills.List(english), english, _globalPreferences)
            : PromptBuilder.BuildPrompt(snapshot, memory, request, english, _globalPreferences);

    private Task<LlmCompletionResult> CompleteLegacyAsync(AssistantConfig config, List<LlmMessage> messages,
        Action<AgentStreamUpdate>? progress, CancellationToken ct) =>
        _llmClient.CompleteStreamingAsync(config, messages, progress is null ? null :
            (reasoning, content) => progress(new AgentStreamUpdate { ReasoningSoFar = reasoning, ContentSoFar = content }), ct);

    private async Task<LlmCompletionResult> RunAgentLoopAsync(List<LlmMessage> messages, GameSnapshot header,
        AssistantConfig config, AgentToolExecutor executor, List<AgentToolCallRecord> trace,
        List<ActionProposal> staged, Action<AgentStreamUpdate>? progress, bool english, CancellationToken ct)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var maximum = header.Match.IsDuringMatch ? Math.Min(config.MaxAgentToolRounds, 4) : config.MaxAgentToolRounds;
        var reasoningHistory = new List<string>();
        var earlierText = string.Empty;
        var active = Array.Empty<string>();
        void Emit(string reasoning, string text) => progress?.Invoke(new AgentStreamUpdate
        {
            ReasoningSoFar = string.Join("\n\n", reasoningHistory.Append(reasoning).Where(s => !string.IsNullOrWhiteSpace(s))),
            ContentSoFar = text,
            ActiveToolName = active.FirstOrDefault(),
            ActiveToolNames = active,
            CompletedTools = trace.ToArray()
        });

        for (var round = 0; round < maximum; round++)
        {
            var llm = await _llmClient.CompleteWithToolsStreamingAsync(config, messages, AgentToolRegistry.Tools, Emit, ct);
            if (llm.FinishReason == "length" && (llm.ToolCalls.Count > 0 || string.IsNullOrWhiteSpace(llm.Content)))
                break;
            if (!llm.Success || llm.ToolCalls.Count == 0)
                return Finish(llm);

            if (!string.IsNullOrWhiteSpace(llm.ReasoningContent)) reasoningHistory.Add(llm.ReasoningContent);
            if (!string.IsNullOrWhiteSpace(llm.Content)) earlierText = llm.Content;
            messages.Add(new LlmMessage("assistant", string.IsNullOrWhiteSpace(llm.Content) ? null : llm.Content)
                { ToolCalls = llm.ToolCalls, ReasoningContent = llm.ReasoningContent });

            var results = new AgentToolResult[llm.ToolCalls.Count];
            var reads = llm.ToolCalls.Select((call, index) => (call, index))
                .Where(item => !AgentToolRegistry.IsProposal(item.call.Name) && item.call.Name != "update_save_memory").ToArray();
            active = reads.Select(item => item.call.Name).ToArray();
            if (reads.Length > 0) Emit(string.Empty, earlierText);
            var tasks = reads.ToDictionary(item => item.index, item => executor.ExecuteAsync(item.call, ct));
            while (tasks.Count > 0)
            {
                await Task.WhenAny(tasks.Values);
                foreach (var (index, task) in tasks.Where(pair => pair.Value.IsCompleted).ToArray())
                {
                    var result = await task;
                    results[index] = result;
                    trace.Add(result.Trace);
                    tasks.Remove(index);
                }
                active = tasks.Keys.Select(index => llm.ToolCalls[index].Name).ToArray();
                Emit(string.Empty, earlierText);
            }

            for (var index = 0; index < results.Length; index++)
            {
                var call = llm.ToolCalls[index];
                var result = results[index];
                if (result is null)
                {
                    active = new[] { call.Name };
                    Emit(string.Empty, earlierText);
                    result = await executor.ExecuteAsync(call, ct);
                    trace.Add(result.Trace);
                    if (result.Proposal is { } proposal) staged.Add(proposal);
                    active = Array.Empty<string>();
                    Emit(string.Empty, earlierText);
                }
                messages.Add(new LlmMessage("tool", result.Json) { ToolCallId = call.Id, ToolName = call.Name });
            }
        }

        messages.Add(new LlmMessage("user", english
            ? "Answer now from the tool results. Say which requested details are unavailable."
            : "请根据已经取得的工具结果直接作答，并列出还缺哪些数据。"));
        var closing = await _llmClient.CompleteWithToolsStreamingAsync(config, messages, null, Emit, ct);
        return Finish(closing);

        LlmCompletionResult Finish(LlmCompletionResult result)
        {
            var canSummarize = trace.Count > 0 && !result.ToolsUnsupportedError;
            var answer = !string.IsNullOrWhiteSpace(result.Content) ? result.Content
                : !string.IsNullOrWhiteSpace(earlierText) ? earlierText : ActionSummary(staged.Count, english);
            return result with
            {
                Success = result.Success || canSummarize,
                Content = result.Success || canSummarize ? answer : result.Content,
                LatencyMs = timer.ElapsedMilliseconds,
                ReasoningContent = string.Join("\n\n", reasoningHistory.Append(result.ReasoningContent)
                    .Where(s => !string.IsNullOrWhiteSpace(s)))
            };
        }
    }

    private static string ProposalKey(ActionProposal proposal) =>
        string.Join("|", proposal.Steps.Select(s => $"{s.Kind}:{s.TargetPlayerId}:" + string.Join(",",
            s.Parameters.Where(p => !p.Key.Equals("displayName", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                .Select(p => $"{p.Key.ToLowerInvariant()}={p.Value.ToLowerInvariant()}"))));

    private static string ActionSummary(int count, bool english) => count > 0
        ? (english ? "Review the staged changes below, then confirm any you want to apply." : "请核对下方已暂存的修改，确认后才会应用。")
        : (english ? "The model did not finish its answer. Expand the tool trace to review what was retrieved."
            : "模型未完成答复，可展开工具轨迹查看本轮查询结果。");

    public ContextMetrics EstimateCurrentContextMetrics(
        GameSnapshot snapshot,
        SaveMemoryDocument memory,
        bool? isEnglish = null) =>
        BuildTurnPrompt(
            snapshot,
            memory,
            new AssistantTurnRequest { UserMessage = string.Empty, TopicHint = "auto" },
            isEnglish ?? ResolveIsEnglish(snapshot), CanUseTools(_config)).Metrics;

    /// <summary>
    /// Starts a fresh dialogue context window for the current save branch while preserving all
    /// long-term save memory (coaching preferences, confirmed plans, applied actions, watchlist).
    /// </summary>
    public async Task<SaveMemoryDocument> StartNewConversationAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        if (!snapshot.Save.IsLoaded)
        {
            return new SaveMemoryDocument
            {
                SaveBranchKey = snapshot.Save.SaveBranchKey,
                Identity = snapshot.Save
            };
        }

        return _memoryStore.Update(snapshot.Save, doc =>
        {
            doc.ActiveConversationStartIndex = doc.RecentConversation.Count;
            doc.RollingSummary = string.Empty;
            doc.RollingSummaryTurnCount = 0;
            doc.RollingSummaryLastGameDate = string.Empty;
        });
    }

    public async Task WaitForPendingCompactionAsync()
    {
        var task = _lastCompactionTask;
        if (task is not null)
        {
            await task;
        }
    }

    private void ScheduleBackgroundCompaction(GameSnapshot snapshot, bool isEnglish)
    {
        _lastCompactionTask = Task.Run(async () =>
        {
            try
            {
                await CompactConversationIfNeededAsync(snapshot, isEnglish, CancellationToken.None);
            }
            catch
            {
                // Fault-tolerant: background compaction must never crash chat or FM27 gameplay.
            }
        });
    }

    public async Task<bool> CompactConversationIfNeededAsync(
        GameSnapshot snapshot,
        bool isEnglish,
        CancellationToken cancellationToken = default)
    {
        if (!snapshot.Save.IsLoaded)
        {
            return false;
        }

        if (!await _compactionGate.WaitAsync(0, cancellationToken))
        {
            return false;
        }

        try
        {
            var doc = _memoryStore.Load(snapshot.Save);
            var startIdx = Math.Clamp(doc.ActiveConversationStartIndex, 0, doc.RecentConversation.Count);
            var activeCount = doc.RecentConversation.Count - startIdx;
            if (activeCount < AutoCompactThresholdMessages)
            {
                return false;
            }

            var toCompactCount = activeCount - AutoCompactKeepRecentMessages;
            if (toCompactCount % 2 != 0)
            {
                toCompactCount--;
            }

            if (toCompactCount < 2)
            {
                return false;
            }

            var slice = doc.RecentConversation.Skip(startIdx).Take(toCompactCount).ToList();
            var existingSummary = doc.RollingSummary;
            var compactedTurnsDelta = Math.Max(1, slice.Count / 2);
            var lastDate = slice.LastOrDefault(t => !string.IsNullOrWhiteSpace(t.GameDate))?.GameDate ?? snapshot.CurrentDate;

            var compactConfig = _config.Clone();
            compactConfig.ThinkingMode = "off";
            compactConfig.EnableThinking = false;
            compactConfig.MaxTokens = 360;
            compactConfig.Temperature = 0.2;
            compactConfig.TimeoutSeconds = Math.Clamp(compactConfig.TimeoutSeconds, 8, 25);

            var promptMessages = BuildCompactionMessages(existingSummary, slice, isEnglish);
            var result = await _llmClient.CompleteAsync(compactConfig, promptMessages, cancellationToken);
            if (!result.Success || string.IsNullOrWhiteSpace(result.Content))
            {
                return false;
            }

            var newSummary = result.Content.Trim();
            if (newSummary.Length > 900)
            {
                newSummary = newSummary[..900].TrimEnd() + "…";
            }

            var applied = false;
            _memoryStore.Update(snapshot.Save, latest =>
            {
                // Atomic guard: if the player clicked "New Chat" while compaction was running, discard stale summary.
                var latestStart = Math.Clamp(latest.ActiveConversationStartIndex, 0, latest.RecentConversation.Count);
                if (latestStart != startIdx || latest.RecentConversation.Count < startIdx + toCompactCount)
                {
                    return;
                }

                latest.RollingSummary = newSummary;
                latest.RollingSummaryTurnCount += compactedTurnsDelta;
                latest.RollingSummaryLastGameDate = lastDate;
                latest.ActiveConversationStartIndex = Math.Min(latest.RecentConversation.Count, startIdx + toCompactCount);
                applied = true;
            });

            return applied;
        }
        finally
        {
            _compactionGate.Release();
        }
    }

    private static List<LlmMessage> BuildCompactionMessages(
        string existingSummary,
        IReadOnlyList<ConversationTurnRecord> olderTurns,
        bool isEnglish)
    {
        var sys = isEnglish
            ? "You compress earlier Football Manager 27 assistant dialogue into a concise memory block. Output 3-5 short bullet points (max 200 words) capturing tactical decisions discussed, player/staff constraints mentioned, and pending follow-ups. Omit markdown tables, JSON blocks, and filler."
            : "你负责将《Football Manager 27》AI 助教的早期对话压缩为精简记忆摘要。请输出 3-5 条简短要点（不超过 260 字），仅保留讨论过的战术/阵容结论、提到的关键球员/职员约束及待跟进事项；省略表格、JSON 与客套话。";

        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrWhiteSpace(existingSummary))
        {
            sb.AppendLine(isEnglish ? "[Existing Summary]" : "【已有早期摘要】");
            sb.AppendLine(existingSummary.Trim());
            sb.AppendLine();
        }

        sb.AppendLine(isEnglish ? "[Older Dialogue Turns to Merge]" : "【需要合并压缩的较早对话】");
        foreach (var t in olderTurns)
        {
            var tag = string.IsNullOrWhiteSpace(t.GameDate) ? string.Empty : $"({t.GameDate}/{t.StageTag}) ";
            var condensed = PromptBuilder.CompressHistoricalTurnContent(t.Role, t.Content, isEnglish);
            sb.AppendLine($"- {tag}{t.Role}: {condensed}");
        }

        return new List<LlmMessage>
        {
            new("system", sys),
            new("user", sb.ToString())
        };
    }

    public async Task<ActionProposal> StageProposalAsync(
        ActionProposal proposal,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        var boundProposal = proposal with
        {
            SaveBranchKey = string.IsNullOrWhiteSpace(proposal.SaveBranchKey) ? snapshot.Save.SaveBranchKey : proposal.SaveBranchKey
        };

        if (snapshot.Save.IsLoaded)
        {
            _memoryStore.Update(snapshot.Save, doc =>
            {
                doc.PendingProposals.RemoveAll(p => p.ProposalId == boundProposal.ProposalId);
                doc.PendingProposals.Add(boundProposal);
            });
        }

        return boundProposal;
    }

    public async Task<ActionExecutionResult> ConfirmProposalAsync(
        string proposalId,
        CancellationToken cancellationToken = default)
    {
        await _confirmationGate.WaitAsync(cancellationToken);
        try
        {
            return await ConfirmCurrentProposalAsync(proposalId, cancellationToken);
        }
        finally
        {
            _confirmationGate.Release();
        }
    }

    private async Task<ActionExecutionResult> ConfirmCurrentProposalAsync(string proposalId, CancellationToken cancellationToken)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        var memory = _memoryStore.Load(snapshot.Save);
        var proposal = memory.PendingProposals.FirstOrDefault(p => string.Equals(p.ProposalId, proposalId, StringComparison.OrdinalIgnoreCase));

        if (proposal is null)
        {
            return new ActionExecutionResult
            {
                ProposalId = proposalId,
                OverallStatus = VerificationStatus.Rejected,
                Summary = $"当前存档分支（{snapshot.Save.SaveBranchKey}）中未找到待确认提案 {proposalId}。",
                ReadbackSnapshot = snapshot
            };
        }

        if (proposal.Status == VerificationStatus.Stale)
        {
            return new ActionExecutionResult
            {
                ProposalId = proposal.ProposalId, OverallStatus = VerificationStatus.Stale,
                Summary = "原提案已过期，请根据当前比赛状态重新生成。",
                RequiresRefreshAndRegenerate = true, ReadbackSnapshot = snapshot
            };
        }

        var result = proposal.Status is VerificationStatus.PendingInGame or VerificationStatus.Unverified
            ? await _actionEngine.RecheckUnverifiedAsync(proposal, cancellationToken)
            : await _actionEngine.ConfirmAndApplyAsync(proposal, cancellationToken);
        RecordProposalResult(snapshot, proposal, result);
        return result;
    }

    private void RecordProposalResult(GameSnapshot snapshot, ActionProposal proposal, ActionExecutionResult result)
    {
        if (!snapshot.Save.IsLoaded) return;
        _memoryStore.Update(snapshot.Save, doc =>
        {
            var pendingIndex = doc.PendingProposals.FindIndex(p => p.ProposalId == proposal.ProposalId);
            if (pendingIndex < 0) return;
            if (result.OverallStatus is VerificationStatus.Applied or VerificationStatus.PendingInGame)
            {
                var index = doc.AppliedActions.FindIndex(a => a.ProposalId == proposal.ProposalId);
                if (index < 0)
                {
                    doc.ConfirmedPlans.Add(new ConfirmedPlanRecord
                    {
                        Category = proposal.Category,
                        Title = proposal.Title,
                        Summary = proposal.Rationale,
                        GameDate = snapshot.CurrentDate
                    });
                    doc.AppliedActions.Add(new AppliedActionRecord
                    {
                        ProposalId = proposal.ProposalId,
                        MatchId = snapshot.Match.IsDuringMatch ? snapshot.Match.MatchId : string.Empty,
                        MatchMinute = proposal.ProposedAtMatchMinute ?? (snapshot.Match.IsDuringMatch ? snapshot.Match.Minute : null),
                        GameDate = snapshot.CurrentDate,
                        Title = proposal.Title,
                        PrimaryKind = proposal.Steps.FirstOrDefault()?.Kind ?? AssistantActionKind.ToggleTeamTacticalTweak,
                        Status = result.OverallStatus,
                        ReadbackSummary = result.Summary
                    });
                }
                else
                {
                    doc.AppliedActions[index] = doc.AppliedActions[index] with
                    {
                        Status = result.OverallStatus, ReadbackSummary = result.Summary
                    };
                }

                if (result.OverallStatus == VerificationStatus.Applied) doc.PendingProposals.RemoveAt(pendingIndex);
                else doc.PendingProposals[pendingIndex] = proposal with { Status = VerificationStatus.PendingInGame };
            }
            else if (result.OverallStatus == VerificationStatus.Stale)
            {
                doc.PendingProposals[pendingIndex] = proposal with { Status = VerificationStatus.Stale };
            }
            else if (result.OverallStatus == VerificationStatus.Unverified && result.StepOutcomes.Any(s => s.SubmittedToGame))
            {
                doc.PendingProposals[pendingIndex] = proposal with { Status = VerificationStatus.Unverified };
            }
        });
    }

    public async Task<ActionExecutionResult> RecheckProposalAsync(
        string proposalId,
        CancellationToken cancellationToken = default)
    {
        await _confirmationGate.WaitAsync(cancellationToken);
        try
        {
            return await RecheckCurrentProposalAsync(proposalId, cancellationToken);
        }
        finally
        {
            _confirmationGate.Release();
        }
    }

    private async Task<ActionExecutionResult> RecheckCurrentProposalAsync(string proposalId, CancellationToken cancellationToken)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        var memory = _memoryStore.Load(snapshot.Save);
        var proposal = memory.PendingProposals.FirstOrDefault(p => string.Equals(p.ProposalId, proposalId, StringComparison.OrdinalIgnoreCase));
        if (proposal is null)
        {
            return new ActionExecutionResult
            {
                ProposalId = proposalId,
                OverallStatus = VerificationStatus.Rejected,
                Summary = $"未找到提案 {proposalId}。",
                ReadbackSnapshot = snapshot
            };
        }

        var result = await _actionEngine.RecheckUnverifiedAsync(proposal, cancellationToken);
        if (proposal.Status is VerificationStatus.PendingInGame or VerificationStatus.Unverified)
            RecordProposalResult(snapshot, proposal, result);
        return result;
    }

    public async Task<bool> CancelProposalAsync(string proposalId, CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        if (!snapshot.Save.IsLoaded)
        {
            return false;
        }

        var removed = false;
        _memoryStore.Update(snapshot.Save, doc =>
        {
            removed = doc.PendingProposals.RemoveAll(p => string.Equals(p.ProposalId, proposalId, StringComparison.OrdinalIgnoreCase)) > 0;
        });
        return removed;
    }

    /// <summary>
    /// Backwards-compatible save-scoped preference write. New callers should pass an explicit scope
    /// so global AGENTS.md writes can be requested without ambiguity.
    /// </summary>
    public Task<SaveMemoryDocument> SetPreferenceAsync(
        string key,
        string value,
        CancellationToken cancellationToken = default) =>
        SetPreferenceAsync(key, value, "save", cancellationToken);

    public async Task<SaveMemoryDocument> SetPreferenceAsync(
        string key,
        string value,
        string scope,
        CancellationToken cancellationToken = default)
    {
        var normalizedScope = NormalizePreferenceScope(scope);
        if (normalizedScope == "global")
        {
            _globalPreferences.UpsertRule(key, value);
            var header = await _gateway.CaptureLightHeaderAsync(cancellationToken);
            return _memoryStore.Load(header.Save);
        }

        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        if (!snapshot.Save.IsLoaded)
        {
            throw new InvalidOperationException("Load an active save before writing save-scoped preferences.");
        }

        return _memoryStore.Update(snapshot.Save, doc =>
        {
            doc.Preferences.RemoveAll(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
            doc.Preferences.Add(new CoachingPreference { Key = key, Value = value });
        });
    }

    public async Task<bool> RemovePreferenceAsync(
        string key,
        string scope = "save",
        CancellationToken cancellationToken = default)
    {
        var normalizedScope = NormalizePreferenceScope(scope);
        if (normalizedScope == "global")
        {
            return _globalPreferences.RemoveRule(key);
        }

        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        if (!snapshot.Save.IsLoaded)
        {
            throw new InvalidOperationException("Load an active save before removing save-scoped preferences.");
        }

        var removed = false;
        _memoryStore.Update(snapshot.Save, doc =>
        {
            removed = doc.Preferences.RemoveAll(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) > 0;
        });
        return removed;
    }

    public void SaveGlobalPreferencesMarkdown(string markdown) =>
        _globalPreferences.SaveRawMarkdown(markdown);

    /// <summary>
    /// Appends a free-form note to the current save branch. SaveMemoryStore.Update serialises the
    /// read-modify-write so concurrent Agent/UI updates cannot overwrite each other.
    /// </summary>
    public async Task<SaveMemoryDocument> AppendSaveNoteAsync(
        string note,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        if (!snapshot.Save.IsLoaded)
        {
            throw new InvalidOperationException("Load an active save before appending save notes.");
        }

        return _memoryStore.Update(snapshot.Save, doc =>
        {
            doc.SaveNotesMarkdown = SaveMemoryStore.AppendNoteLine(doc.SaveNotesMarkdown, note);
        });
    }

    private static string NormalizePreferenceScope(string? scope) =>
        (scope ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "" or "save" or "current" or "branch" => "save",
            "global" or "all" or "all_saves" => "global",
            _ => throw new ArgumentException("Preference scope must be 'save' or 'global'.")
        };

    public async Task<SaveMemoryDocument> UpsertWatchItemAsync(
        DevelopmentWatchItem item,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        return _memoryStore.Update(snapshot.Save, doc =>
        {
            doc.DevelopmentWatchlist.RemoveAll(w =>
                w.PlayerId == item.PlayerId && string.Equals(w.Category, item.Category, StringComparison.OrdinalIgnoreCase));
            doc.DevelopmentWatchlist.Add(item with { IsUserManaged = true });
        });
    }

    private static string BuildOfflineFallbackAdvice(
        GameSnapshot snapshot,
        List<string> evidence,
        List<string> missing,
        List<string> warnings,
        string? error,
        bool isEnglish)
    {
        if (isEnglish)
        {
            var enLines = new List<string>
            {
                $"[Offline Protection] Model endpoint unavailable: {error ?? "connection failed"}. FM27 gameplay and match UI remain unaffected.",
                $"Live save: {(snapshot.Save.IsLoaded ? snapshot.Save.ClubName : "No save loaded")} ({snapshot.CurrentDate}, state: {snapshot.ContinueFlowState})."
            };

            if (snapshot.Match.IsDuringMatch)
            {
                enLines.Add($"Live match: {snapshot.Match.HomeTeam} {snapshot.Match.HomeScore}-{snapshot.Match.AwayScore} {snapshot.Match.AwayTeam} ({snapshot.Match.Minute}').");
            }

            if (warnings.Count > 0)
            {
                enLines.Add("Local checks: " + string.Join("; ", warnings));
            }

            return string.Join("\n", enLines);
        }

        var lines = new List<string>
        {
            $"【离线保护模式】模型接口暂不可用：{error ?? "连接失败"}。FM27 比赛与界面操作不受影响。",
            $"当前读回存档：{snapshot.Save.ClubName}（{snapshot.CurrentDate}，状态 {snapshot.ContinueFlowState}）。"
        };

        if (snapshot.Match.IsDuringMatch)
        {
            lines.Add($"当前比赛：{snapshot.Match.HomeTeam} {snapshot.Match.HomeScore}-{snapshot.Match.AwayScore} {snapshot.Match.AwayTeam}（第 {snapshot.Match.Minute}'）。");
        }

        if (warnings.Count > 0)
        {
            lines.Add("本地规则即时提醒：" + string.Join("；", warnings));
        }

        if (evidence.Count > 0)
        {
            lines.Add("已读回摘要：" + string.Join(" ", evidence.Take(2)));
        }

        if (missing.Count > 0)
        {
            lines.Add("缺失数据：" + string.Join("；", missing.Take(2)));
        }

        return string.Join("\n", lines);
    }
}
