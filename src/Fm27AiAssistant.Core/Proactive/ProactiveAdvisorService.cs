using System.Text;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Localization;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Proactive;

/// <summary>
/// Generates one concise proactive suggestion card asynchronously. The LLM is optional: any
/// offline/timeout failure falls back to deterministic rules. A proposal is only attached when it
/// passes the same validation as normal Agent proposals, so the player must still confirm it.
/// </summary>
public sealed class ProactiveAdvisorService
{
    private static readonly LlmToolDefinition[] LiveTools =
    {
        new("propose_live_tweak", "Propose a single available team tactical tweak for player confirmation.",
            """{"type":"object","properties":{"tweak_id":{"type":"string"},"turn_off":{"type":"boolean"},"rationale":{"type":"string"}},"required":["tweak_id","rationale"],"additionalProperties":false}""")
    };

    private readonly ILlmClient _llm;
    private readonly SaveMemoryStore _memory;
    private readonly GlobalPreferencesStore _globalPreferences;

    public ProactiveAdvisorService(
        ILlmClient llm,
        SaveMemoryStore memory,
        GlobalPreferencesStore? globalPreferences = null)
    {
        _llm = llm;
        _memory = memory;
        _globalPreferences = globalPreferences ?? new GlobalPreferencesStore();
    }

    public async Task<ProactiveSuggestionCard> GenerateAsync(
        ProactiveEventSignal signal,
        GameSnapshot snapshot,
        AssistantConfig config,
        CancellationToken cancellationToken = default)
    {
        var isEnglish = AssistantLanguage.IsEnglish(config.PreferredLanguage, snapshot.Save.Language);
        cancellationToken.ThrowIfCancellationRequested();
        var branchMatches = snapshot.Save.IsLoaded &&
            string.Equals(signal.SaveBranchKey, snapshot.Save.SaveBranchKey, StringComparison.OrdinalIgnoreCase);

        var proposal = branchMatches ? BuildDeterministicProposal(snapshot, signal, isEnglish) : null;
        var summary = BuildRuleSummary(signal, proposal, isEnglish);
        var fallback = true;

        if (branchMatches && config.HasApiKey)
        {
            var llmConfig = config.Clone();
            llmConfig.ThinkingMode = AssistantConfig.NormalizeThinkingMode(config.ProactiveThinkingMode);
            llmConfig.EnableThinking = llmConfig.ThinkingMode != "off";
            llmConfig.TimeoutSeconds = llmConfig.ThinkingMode == "off"
                ? 10
                : Math.Min(Math.Max(llmConfig.TimeoutSeconds, 3), 35);
            llmConfig.MaxTokens = 220;
            llmConfig.Temperature = 0.2;

            try
            {
                var messages = BuildMessages(signal, snapshot, proposal, isEnglish);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(llmConfig.TimeoutSeconds));
                var completion = snapshot.Match.IsDuringMatch && snapshot.CanApplyWrites
                    ? _llm.CompleteWithToolsStreamingAsync(llmConfig, messages, LiveTools, null, deadline.Token)
                    : _llm.CompleteAsync(llmConfig, messages, deadline.Token);
                var result = await completion.WaitAsync(deadline.Token);
                if (result.Success && result.ToolCalls.Count == 1 &&
                    TryBuildModelProposal(result.ToolCalls[0], snapshot, signal) is { } modelProposal)
                {
                    proposal = modelProposal;
                    summary = Bound(modelProposal.Rationale, 420);
                    fallback = false;
                }
                else if (result.Success && result.ToolCalls.Count == 0 && !string.IsNullOrWhiteSpace(result.Content))
                {
                    summary = Bound(result.Content.Trim(), 420);
                    fallback = false;
                }
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Offline/timeout fallback is deliberate; never block the game UI.
            }
        }

        var riskText = BuildHiddenRiskText(signal, snapshot, isEnglish);
        if (riskText.Length > 0 && !summary.Contains(riskText, StringComparison.Ordinal))
        {
            summary = Bound(summary + " " + riskText, 420);
        }

        return new ProactiveSuggestionCard
        {
            SaveBranchKey = signal.SaveBranchKey,
            Signal = signal,
            Summary = summary,
            Proposal = proposal,
            GeneratedByRuleFallback = fallback,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
    }

    private static string BuildHiddenRiskText(ProactiveEventSignal signal, GameSnapshot snapshot, bool isEnglish)
    {
        var player = signal.PlayerId is { } id
            ? snapshot.Squad.FirstOrDefault(p => p.PlayerId == id) ??
              (snapshot.ScreenContext.FocusPlayer is { } focusById && focusById.PlayerId == id ? focusById : null)
            : snapshot.ScreenContext.FocusPlayer;
        if (player is null && signal.PlayerName is { Length: > 0 } name)
        {
            player = snapshot.Squad.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ??
                     (snapshot.ScreenContext.FocusPlayer is { } focusPlayer &&
                      focusPlayer.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ? focusPlayer : null);
        }

        return player is null
            ? string.Empty
            : string.Join(" ", PlayerRiskAnalyzer.DescribeHiddenRisks(player, isEnglish).Take(3));
    }

    private static ActionProposal? TryBuildModelProposal(
        LlmToolCall call, GameSnapshot snapshot, ProactiveEventSignal signal)
    {
        if (call.Name != "propose_live_tweak" || !snapshot.Match.IsDuringMatch || !snapshot.CanApplyWrites)
            return null;

        using var document = JsonDocument.Parse(call.ArgumentsJson);
        var args = document.RootElement;
        var id = args.GetProperty("tweak_id").GetString();
        var rationale = args.GetProperty("rationale").GetString();
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(rationale)) return null;

        var turnOff = args.TryGetProperty("turn_off", out var off) && off.GetBoolean();
        var proposal = LiveMatchAnalyzer.BuildTweakProposal(snapshot, id, turnOff, Bound(rationale, 420),
            new[] { signal.EvidenceSummary });
        AgentToolExecutor.ValidateProposal(proposal, snapshot);
        return proposal;
    }

    private List<LlmMessage> BuildMessages(
        ProactiveEventSignal signal,
        GameSnapshot snapshot,
        ActionProposal? proposal,
        bool isEnglish)
    {
        var context = new StringBuilder();
        context.AppendLine(isEnglish ? "[Proactive trigger]" : "【主动触发】");
        context.AppendLine($"{signal.Kind} · {signal.Headline}");
        context.AppendLine(signal.EvidenceSummary);
        context.AppendLine(isEnglish ? "[Live context]" : "【实机上下文】");
        context.AppendLine(PromptBuilder.BuildGroundedContext(snapshot, _memory.Load(snapshot.Save),
            "live", string.Empty, null, isEnglish, _globalPreferences));
        if (proposal is not null)
        {
            context.AppendLine(isEnglish ? "[Deterministic safe proposal]" : "【本地安全提案】");
            context.AppendLine($"{proposal.Title}: {proposal.Rationale}");
        }

        var system = isEnglish
            ? "Give one item of proactive FM27 advice in English. Use the latest game evidence and respect this save's preferences over global preferences. Return 1–2 sentences, or use the provided tool once for an available team tweak. Put the advice and its reason in the tool rationale. A change always awaits player confirmation."
            : "用中文提供一条 FM27 主动建议，依据当前实机证据，本档偏好优先于全局偏好。回答 1–2 句，或仅调用一次已提供的工具建议当前可用的球队微调，把建议及理由写在 rationale 中。游戏改动须等待玩家确认。";
        return new List<LlmMessage>
        {
            new("system", system),
            new("user", context.ToString())
        };
    }

    private static ActionProposal? BuildDeterministicProposal(GameSnapshot snapshot, ProactiveEventSignal signal, bool isEnglish)
    {
        if (!snapshot.Match.IsDuringMatch || !snapshot.CanApplyWrites)
        {
            return null;
        }

        var available = snapshot.Match.AvailableTeamTweaks.Select(t => t.TweakId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var active = snapshot.Match.ActiveTeamTweaks.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pendingApply = snapshot.Match.PendingTeamTweaks
            .Where(p => p.Operation.Equals("Apply", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.TweakId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Enabled(string id) => active.Contains(id) || pendingApply.Contains(id);

        var humanScore = snapshot.Match.HumanIsHome ? snapshot.Match.HomeScore : snapshot.Match.AwayScore;
        var opponentScore = snapshot.Match.HumanIsHome ? snapshot.Match.AwayScore : snapshot.Match.HomeScore;

        string? tweakId = null;
        var rationale = string.Empty;
        switch (signal.Kind)
        {
            case ProactiveTriggerKind.MatchFatigueDrop:
                tweakId = FirstAvailable(available, "PressLessAggressively", "EaseOffPressing", "TakeABreather");
                rationale = isEnglish
                    ? "Several starters are below the fatigue threshold; reduce pressing intensity while keeping shape."
                    : "多名首发体能低于阈值，建议降低逼抢强度并保持阵型。";
                break;
            case ProactiveTriggerKind.MatchScoreChanged:
                if (humanScore > opponentScore)
                {
                    tweakId = FirstAvailable(available, "PressLessAggressively", "EaseOffPressing", "TakeABreather");
                    rationale = isEnglish ? "Protect the lead by easing off pressing." : "领先时降低逼抢以保护领先优势。";
                }
                else if (humanScore < opponentScore && snapshot.Match.Minute >= 70)
                {
                    tweakId = FirstAvailable(available, "PlayWithMoreUrgency", "PushForward");
                    rationale = isEnglish ? "Trailing late; increase urgency to chase the equaliser." : "落后且时间不多，提高进攻紧迫度争取扳平。";
                }
                break;
            case ProactiveTriggerKind.MatchRedCard:
                tweakId = FirstAvailable(available, "PressLessAggressively", "TakeABreather", "EaseOffPressing");
                rationale = isEnglish ? "After a red card, consolidate shape and reduce exposure." : "出现红牌后先稳固阵型、降低暴露风险。";
                break;
            case ProactiveTriggerKind.MatchHalfTime:
                tweakId = humanScore >= opponentScore
                    ? FirstAvailable(available, "PressLessAggressively", "EaseOffPressing")
                    : FirstAvailable(available, "PlayWithMoreUrgency");
                rationale = isEnglish ? "Half-time checkpoint: adjust intensity for the second half." : "半场节点：按比分调整下半场强度。";
                break;
            case ProactiveTriggerKind.MatchYellowCardRisk:
                tweakId = FirstAvailable(available, "PressLessAggressively", "EaseOffPressing");
                rationale = isEnglish ? "A booked defender/midfielder is exposed by aggressive pressing." : "已有黄牌的防守/中场球员在高压逼抢下风险较高。";
                break;
            case ProactiveTriggerKind.MatchDugoutHint:
                tweakId = FirstAvailable(available, "TakeABreather", "PressLessAggressively");
                rationale = isEnglish ? "Respond to the dugout hint with a measured intensity change." : "根据教练席提示做一次温和的强度调整。";
                break;
        }

        if (tweakId is null || Enabled(tweakId))
        {
            return null;
        }

        try
        {
            var proposal = LiveMatchAnalyzer.BuildTweakProposal(snapshot, tweakId, turnOff: false, rationale,
                new[] { signal.EvidenceSummary });
            AgentToolExecutor.ValidateProposal(proposal, snapshot);
            return proposal;
        }
        catch
        {
            return null;
        }
    }

    private static string? FirstAvailable(HashSet<string> available, params string[] ids) =>
        ids.FirstOrDefault(id => available.Contains(id));

    private static string BuildRuleSummary(ProactiveEventSignal signal, ActionProposal? proposal, bool isEnglish)
    {
        var advice = signal.Kind switch
        {
            ProactiveTriggerKind.PreMatchLineupRisk => isEnglish
                ? "Review the flagged starters and replace any unavailable player before submitting."
                : "提交阵容前复查这些首发，优先替换无法出场的球员。",
            ProactiveTriggerKind.DoubleGameweekAlert => isEnglish
                ? "Reserve recovery after each match and rotate players with the heaviest workload."
                : "先保留两场比赛后的恢复时段，再轮换负荷最高的球员。",
            ProactiveTriggerKind.PostMatchSummaryReady => isEnglish
                ? "Review the match timeline and choose one change to test in the next match."
                : "复查比赛时间线，选一项可在下一场验证的调整。",
            ProactiveTriggerKind.GlobalInboxImportant => isEnglish
                ? "Open the Portal only if the subject needs a reply; the unread count itself is already grounded."
                : "仅在需要回复时打开门户阅读正文；未读计数与要闻摘要已免切页读回。",
            ProactiveTriggerKind.GlobalInjuryAlert => isEnglish
                ? "Check the injury list, expected return and hidden injury proneness before naming the next lineup."
                : "安排下一场阵容前，核对伤病名单、预计回归与隐藏伤病倾向。",
            ProactiveTriggerKind.GlobalBanAlert => isEnglish
                ? "Remove the suspended player from the next matchday plan and verify competition-specific bans."
                : "把停赛球员从下一场名单中移除，并核对具体赛事的停赛范围。",
            ProactiveTriggerKind.GlobalContractExpiry => isEnglish
                ? "Decide whether to renew, sell or let the contract run before the expiry window closes."
                : "在合同窗口关闭前决定续约、出售或放任到期。",
            ProactiveTriggerKind.GlobalLoanWatch => isEnglish
                ? "Review the loan report and decide whether to recall, extend or sell."
                : "复查外租报告，决定回收、续租或出售。",
            ProactiveTriggerKind.OnScreenPlayerCard => isEnglish
                ? "Use the hidden attributes and positional profile on screen to challenge or confirm the current role."
                : "结合当前档案中的隐藏属性与位置能力，复核或确认当前角色安排。",
            ProactiveTriggerKind.OnScreenRecruitment => isEnglish
                ? "Compare the visible candidates by hidden risk and positional fit before shortlisting."
                : "在加入候选名单前，按隐藏风险与位置适配比较当前可见球员。",
            ProactiveTriggerKind.OnScreenStaff => isEnglish
                ? "Check department coverage before opening negotiations or reassigning responsibilities."
                : "在谈判或调整职责前，先核对部门覆盖缺口。",
            ProactiveTriggerKind.OnScreenTraining => isEnglish
                ? "Preserve match, recovery and locked slots, then adjust the remaining training load."
                : "先保留比赛、恢复与锁定时段，再调整其余训练负荷。",
            _ => isEnglish ? "Review the change before adjusting your match plan." : "决定是否调整比赛计划前，先核对场上变化。"
        };
        var text = signal.EvidenceSummary + " " + advice;
        if (proposal is not null)
        {
            text = proposal.Rationale;
        }

        return Bound(text, 420);
    }

    private static string Bound(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text;
        var cut = maxChars - 1;
        if (char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut].TrimEnd() + "…";
    }
}
