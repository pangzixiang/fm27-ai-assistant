using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Localization;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Updates;

namespace Fm27AiAssistant.Core.Orchestration;

public sealed class AssistantSession
{
    public const int AutoCompactThresholdMessages = 12; // 6 user+assistant turns
    public const int AutoCompactKeepRecentMessages = 4; // Keep latest 2 turns verbatim

    private readonly ConfigStore _configStore;
    private readonly SaveMemoryStore _memoryStore;
    private readonly ILlmClient _llmClient;
    private readonly IGameGateway _gateway;
    private readonly ActionExecutionEngine _actionEngine;
    private readonly ReleaseUpdater _updater;
    private readonly SemaphoreSlim _compactionGate = new(1, 1);
    private UpdateCheckResult? _lastUpdateCheck;
    private Task? _lastCompactionTask;

    private AssistantConfig _config;

    public string CurrentVersion { get; }
    public string? PluginInstallDirectory { get; }

    public AssistantSession(
        ConfigStore configStore,
        SaveMemoryStore memoryStore,
        ILlmClient llmClient,
        IGameGateway gateway,
        string currentVersion = "0.1.1",
        string? pluginInstallDirectory = null,
        ReleaseUpdater? updater = null)
    {
        _configStore = configStore;
        _memoryStore = memoryStore;
        _llmClient = llmClient;
        _gateway = gateway;
        CurrentVersion = currentVersion;
        PluginInstallDirectory = pluginInstallDirectory;
        _actionEngine = new ActionExecutionEngine(gateway);
        _updater = updater ?? new ReleaseUpdater();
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

    public List<string> UpdateConfig(AssistantConfig updated)
    {
        var errors = updated.Validate();
        if (errors.Count > 0)
        {
            return errors;
        }

        _config = updated.Clone();
        _configStore.Save(_config);
        return errors;
    }

    public Task<LlmHealthCheckResult> TestConnectionAsync(CancellationToken cancellationToken = default) =>
        _llmClient.CheckConnectionAsync(_config, cancellationToken);

    public async Task<(GameSnapshot Snapshot, SaveMemoryDocument Memory)> RefreshContextAsync(
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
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
                        doc.DevelopmentWatchlist[idx] = item;
                    }
                    else
                    {
                        doc.DevelopmentWatchlist.Add(item);
                    }
                }
            });
        }

        return (snapshot, memory);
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

    public Task<AssistantTurnResponse> AskAsync(
        AssistantTurnRequest request,
        CancellationToken cancellationToken = default) =>
        AskAsync(request, onStreamProgress: null, cancellationToken);

    public async Task<AssistantTurnResponse> AskAsync(
        AssistantTurnRequest request,
        Action<string, string>? onStreamProgress,
        CancellationToken cancellationToken = default)
    {
        var (snapshot, memory) = await RefreshContextAsync(cancellationToken);
        var (preEvidence, preMissing, preWarnings) = PreMatchAnalyzer.Analyze(snapshot);
        var isEnglish = ResolveIsEnglish(snapshot);

        var effectiveConfig = _config.Clone();
        effectiveConfig.PreferredLanguage = isEnglish ? AssistantLanguage.English : AssistantLanguage.Chinese;
        if (!string.IsNullOrWhiteSpace(request.ThinkingMode))
        {
            var overrideMode = AssistantConfig.NormalizeThinkingMode(request.ThinkingMode);
            effectiveConfig.ThinkingMode = overrideMode;
            effectiveConfig.EnableThinking = overrideMode != "off";
        }

        var usedThinkingMode = effectiveConfig.EffectiveThinkingMode;
        var built = PromptBuilder.BuildPrompt(snapshot, memory, request, isEnglish);
        var messages = built.Messages;
        var llm = onStreamProgress is not null
            ? await _llmClient.CompleteStreamingAsync(effectiveConfig, messages, onStreamProgress, cancellationToken)
            : await _llmClient.CompleteAsync(effectiveConfig, messages, cancellationToken);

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
                ContextMetrics = built.Metrics
            };
        }

        var (cleanText, proposals) = ProposalParser.Extract(llm.Content, snapshot);
        var stageTag = PromptBuilder.ResolveStageTag(snapshot);
        SaveMemoryDocument? updatedMemory = null;

        if (snapshot.Save.IsLoaded)
        {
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
            ContextMetrics = built.Metrics
        };
    }

    public ContextMetrics EstimateCurrentContextMetrics(
        GameSnapshot snapshot,
        SaveMemoryDocument memory,
        bool? isEnglish = null) =>
        PromptBuilder.BuildPrompt(
            snapshot,
            memory,
            new AssistantTurnRequest { UserMessage = string.Empty, TopicHint = "auto" },
            isEnglish ?? ResolveIsEnglish(snapshot)).Metrics;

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

        var result = await _actionEngine.ConfirmAndApplyAsync(proposal, cancellationToken);

        if (snapshot.Save.IsLoaded)
        {
            _memoryStore.Update(snapshot.Save, doc =>
            {
                if (result.OverallStatus is VerificationStatus.Applied or VerificationStatus.PendingInGame)
                {
                    doc.PendingProposals.RemoveAll(p => p.ProposalId == proposal.ProposalId);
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
                        MatchMinute = snapshot.Match.IsDuringMatch ? snapshot.Match.Minute : null,
                        GameDate = snapshot.CurrentDate,
                        Title = proposal.Title,
                        PrimaryKind = proposal.Steps.FirstOrDefault()?.Kind ?? AssistantActionKind.ToggleTeamTacticalTweak,
                        Status = result.OverallStatus,
                        ReadbackSummary = result.Summary
                    });
                }
                else if (result.OverallStatus == VerificationStatus.Stale)
                {
                    var idx = doc.PendingProposals.FindIndex(p => p.ProposalId == proposal.ProposalId);
                    if (idx >= 0)
                    {
                        doc.PendingProposals[idx] = doc.PendingProposals[idx] with { Status = VerificationStatus.Stale };
                    }
                }
            });
        }

        return result;
    }

    public async Task<ActionExecutionResult> RecheckProposalAsync(
        string proposalId,
        CancellationToken cancellationToken = default)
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

        return await _actionEngine.RecheckUnverifiedAsync(proposal, cancellationToken);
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

    public async Task<SaveMemoryDocument> SetPreferenceAsync(
        string key,
        string value,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        return _memoryStore.Update(snapshot.Save, doc =>
        {
            doc.Preferences.RemoveAll(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
            doc.Preferences.Add(new CoachingPreference { Key = key, Value = value });
        });
    }

    public async Task<SaveMemoryDocument> UpsertWatchItemAsync(
        DevelopmentWatchItem item,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(cancellationToken);
        return _memoryStore.Update(snapshot.Save, doc =>
        {
            doc.DevelopmentWatchlist.RemoveAll(w =>
                w.PlayerId == item.PlayerId && string.Equals(w.Category, item.Category, StringComparison.OrdinalIgnoreCase));
            doc.DevelopmentWatchlist.Add(item);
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
