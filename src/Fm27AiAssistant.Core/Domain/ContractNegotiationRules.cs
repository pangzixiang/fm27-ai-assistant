using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public enum ContractActionKind
{
    Unknown,
    ConfirmPromises,
    SuggestTerms,
    ConfirmDeal,
    CancelNegotiation,
    ExitTalks,
    AdjustBudget,
    SuggestPromises
}

public sealed record ContractPanelClassification
{
    public ContractNegotiationStage Stage { get; init; } = ContractNegotiationStage.Started;
    public bool IsOfferSubmitted { get; init; }
    public bool IsBrokenDown { get; init; }
    public string NextAction { get; init; } = string.Empty;
}

/// <summary>
/// Pure, unit-testable rules for classifying FM27 contract negotiation buttons, agent feedback,
/// panel stages, and form controls across zh/en UI without relying on bare SpeakToAction fallback.
/// </summary>
public static class ContractNegotiationRules
{
    public static bool SamePlayer(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) && string.Equals(left.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool MatchesQuery(string? query, int? id, string? name) =>
        string.IsNullOrWhiteSpace(query) || (int.TryParse(query.Trim(), out var requested)
            ? requested > 0 && requested == id : SamePlayer(name, query));

    // Only the player's own remap on the active contract action identifies the client.
    // Sender messages can instead point at an agent, a coach or the human manager.
    public static string? ContractPlayerPath(string? actionPath)
    {
        if (string.IsNullOrWhiteSpace(actionPath)) return null;
        var match = Regex.Match(actionPath.TrimStart('.'),
            @"^(.+\.contract-(?:promises|negotiation)-speakto-remapper[0-9A-F]+)\.SpeakToContainerBindingVariables[0-9A-F]+\.");
        return match.Success ? match.Groups[1].Value + "._remap0" : null;
    }

    // FM recycles the same contract remapper across talks. Its temporary children disappear
    // on close, while our binding registrations last for the entire save generation.
    public static string ContractIdentityPath(int generation, int combinedIndexAndType) =>
        $"fm27ai.g{generation}.contract.client{combinedIndexAndType:X8}";

    public static int? VerifiedPanelId(string? reportName, string? clientName, string? clientId) =>
        SamePlayer(reportName, clientName) && int.TryParse(clientId, out var id) && id > 0 ? id : null;

    // A visible panel must prove identity independently of the previous command.
    public static bool CanReuseProposal(bool panelVisible, string? reportName, string? previousName,
        int generation, int previousGeneration, int? panelId, int? previousId) =>
        generation == previousGeneration && (!panelVisible ||
            panelId > 0 && panelId == previousId && SamePlayer(reportName, previousName));

    public static bool MatchesTarget(ContractNegotiationSnapshot panel, int? id, string? name) =>
        panel.IsActive && !panel.PlayerMismatch && panel.StaffId == null && panel.StaffName == null &&
        panel.PlayerId > 0 && !string.IsNullOrWhiteSpace(panel.PlayerName) &&
        (id is null || panel.PlayerId == id) &&
        (string.IsNullOrWhiteSpace(name) || SamePlayer(panel.PlayerName, name));

    private static readonly string[] SuggestPromisesLabels =
    [
        "建议约定", "建议承诺", "提供承诺", "Suggest Promises"
    ];

    private static readonly string[] ConfirmPromisesLabels =
    [
        "确定承诺", "确认承诺", "Confirm Promises", "Finalize Promises"
    ];

    private static readonly string[] EnterTermsLabels =
    [
        "进入合同谈判", "进行合同谈判", "合同谈判", "Proceed to Contract Negotiations",
        "Proceed to Contract", "Start Contract Negotiations", "Contract Negotiations"
    ];

    private static readonly string[] SuggestTermsLabels =
    [
        "推荐条款", "提交报价", "提供条款", "建议条款", "提出报价",
        "Suggest Terms", "Submit Offer", "Make Offer", "Propose Terms"
    ];

    private static readonly string[] ConfirmDealLabels =
    [
        "确认协议", "确定条款", "确认条款", "敲定协议", "敲定合同", "接受条款",
        "Finalize Deal", "Confirm Terms", "Confirm Deal", "Accept Terms", "Agree Terms", "Finalise Deal"
    ];

    private static readonly string[] CancelNegotiationLabels =
    [
        "取消协商", "取消谈判", "取消合同谈判",
        "Cancel Negotiation", "Cancel Negotiations", "Cancel Talks"
    ];

    private static readonly string[] ExitTalksLabels =
    [
        "退出会谈", "退出谈判", "退出协商", "结束会谈", "离开会谈",
        "Exit Talks", "Walk Away", "Leave Talks", "End Talks"
    ];

    private static readonly string[] AdjustBudgetLabels =
    [
        "调整预算", "Adjust Budget"
    ];

    private static readonly string[] PositiveSubmissionMarkers =
    [
        "具有建设性", "建设性", "尽快做出决定", "随时保持联系", "保持联系",
        "对合同条款很满意", "条款很满意", "接受这份", "达成协议", "考虑这份报价",
        "constructive", "decision soon", "keep in touch", "in touch",
        "happy with the terms", "pleased with the terms", "happy with", "consider the offer"
    ];

    private static readonly string[] BreakdownMarkers =
    [
        "谈判破裂", "终止谈判", "结束谈判", "不再谈判", "失去耐心", "没有诚意",
        "无法接受", "不能接受", "不感兴趣", "拒绝", "不想继续", "不会接受", "谈崩",
        "broken down", "walked away", "ended talks", "lost patience",
        "no longer interested", "not interested", "unacceptable", "refuse", "unwilling"
    ];

    private static readonly string[] WithdrawOfferDialogMarkers =
    [
        "停止谈判", "撤回之前的报价", "撤回现有报价", "撤回报价",
        "Withdraw Offer", "withdraw your previous offer", "withdraw the previous offer",
        "withdraw existing offer", "Stop Negotiations"
    ];

    private static readonly string[] AdviceSplitMarkers =
    [
        "助理教练", "足球总监", "技术总监", "建议 俱乐部", "调整预算",
        "Assistant Manager", "Director of Football", "Adjust Budget"
    ];

    public static ContractActionKind ClassifyActionButton(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return ContractActionKind.Unknown;
        var text = label.Trim();

        if (MatchesAny(text, ConfirmDealLabels)) return ContractActionKind.ConfirmDeal;
        if (MatchesAny(text, SuggestTermsLabels)) return ContractActionKind.SuggestTerms;
        if (MatchesAny(text, SuggestPromisesLabels)) return ContractActionKind.SuggestPromises;
        if (MatchesAny(text, ConfirmPromisesLabels) || MatchesAny(text, EnterTermsLabels))
            return ContractActionKind.ConfirmPromises;
        if (MatchesAny(text, ExitTalksLabels)) return ContractActionKind.ExitTalks;
        if (MatchesAny(text, CancelNegotiationLabels)) return ContractActionKind.CancelNegotiation;
        if (MatchesAny(text, AdjustBudgetLabels)) return ContractActionKind.AdjustBudget;
        return ContractActionKind.Unknown;
    }

    public static bool IsContractActionLabel(string? label) =>
        ClassifyActionButton(label) != ContractActionKind.Unknown;

    public static bool IsTargetButtonForOperation(string operation, string? label)
    {
        var kind = ClassifyActionButton(label);
        return operation.Trim().ToLowerInvariant() switch
        {
            "set_promises" => kind is ContractActionKind.SuggestPromises or ContractActionKind.ConfirmPromises,
            "submit_offer" => kind == ContractActionKind.SuggestTerms,
            "finalize" => kind == ContractActionKind.ConfirmDeal,
            "walk_away" => kind is ContractActionKind.ExitTalks or ContractActionKind.CancelNegotiation,
            _ => false
        };
    }

    // A visible offer button alongside a promise action can be a panel transition.
    // Never resolve ambiguous buttons by taking the first one, even for identical labels.
    public static string? UniquePromiseAction(IReadOnlyList<string>? actions)
    {
        string? choice = null;
        foreach (var label in actions ?? Array.Empty<string>())
        {
            var kind = ClassifyActionButton(label);
            if (kind is ContractActionKind.SuggestTerms or ContractActionKind.ConfirmDeal) return null;
            if (kind is not (ContractActionKind.SuggestPromises or ContractActionKind.ConfirmPromises)) continue;
            if (choice != null) return null;
            choice = label.Trim();
        }
        return choice;
    }

    public static string? PromiseActionForDraft(ContractNegotiationSnapshot before,
        ContractNegotiationSnapshot current, string? playingTime, bool edited)
    {
        if (before.Stage != "Promises" || current.Stage != "Promises" ||
            !MatchesTarget(before, current.PlayerId, current.PlayerName) ||
            !MatchesTarget(current, before.PlayerId, before.PlayerName)) return null;

        var original = UniquePromiseAction(before.AvailableActions);
        var action = UniquePromiseAction(current.AvailableActions);
        if (original == null || action == null) return null;
        var specified = !string.IsNullOrWhiteSpace(playingTime);
        if (specified && !SamePlayingTime(current.PlayingTime, playingTime)) return null;
        if (!specified && (edited || MatchesAny(action, SuggestPromisesLabels))) return null;
        if (!edited && before.PlayingTime != current.PlayingTime) return null;

        // Editing the selected playing time can turn Confirm Promises into Suggest Promises.
        // Never turn a suggestion into acceptance or navigation after the player's draft changes.
        if (original == action) return action;
        return edited && MatchesAny(original, ConfirmPromisesLabels) && MatchesAny(action, SuggestPromisesLabels)
            ? action : null;
    }

    public static bool CanAdvanceAfterPromises(string? clicked, IReadOnlyList<string>? actions) =>
        MatchesAny(clicked, ConfirmPromisesLabels) && MatchesAny(UniquePromiseAction(actions), EnterTermsLabels);

    public static bool ReachedPromiseReview(string? clicked, IReadOnlyList<string>? actions) =>
        MatchesAny(clicked, SuggestPromisesLabels) && MatchesAny(UniquePromiseAction(actions), ConfirmPromisesLabels);

    public static bool IsPositiveSubmissionComment(string? comment) =>
        ContainsAny(comment, PositiveSubmissionMarkers);

    public static bool IsBreakdownComment(string? comment) =>
        ContainsAny(comment, BreakdownMarkers);

    public static bool IsStopNegotiationWithdrawDialog(ActiveDialogSnapshot? dialog) =>
        dialog is { IsOpen: true } &&
        (ContainsAny(dialog.Title, WithdrawOfferDialogMarkers) || ContainsAny(dialog.Body, WithdrawOfferDialogMarkers));

    public static ContractPanelClassification ClassifyPanel(
        bool promisesVisible,
        bool termsVisible,
        IReadOnlyList<string>? availableActions,
        string? agentComment)
    {
        var actions = availableActions ?? Array.Empty<string>();
        var kinds = actions.Select(ClassifyActionButton).ToList();

        var hasPromiseAction = kinds.Any(k => k is ContractActionKind.SuggestPromises or ContractActionKind.ConfirmPromises);
        var hasSuggestTerms = kinds.Contains(ContractActionKind.SuggestTerms);
        var hasConfirmDeal = kinds.Contains(ContractActionKind.ConfirmDeal);
        var hasExitTalks = kinds.Contains(ContractActionKind.ExitTalks);
        var hasCancel = kinds.Contains(ContractActionKind.CancelNegotiation);

        // The promises form can also contain cash controls and elements ending in -term.
        // Only the enabled action establishes whether the agent is reviewing promises.
        if (hasPromiseAction)
        {
            var action = UniquePromiseAction(actions);
            return new ContractPanelClassification
            {
                Stage = ContractNegotiationStage.Promises,
                NextAction = action is null
                    ? "Ambiguous contract actions. Re-read contract_negotiation before acting."
                    : ClassifyActionButton(action) == ContractActionKind.SuggestPromises
                        ? "Review the promises. Use propose_contract_offer(set_promises) with the exact playing_time to suggest once, then re-read contract_negotiation."
                        : "propose_contract_offer(set_promises)"
            };
        }

        if (hasConfirmDeal)
        {
            return new ContractPanelClassification
            {
                Stage = ContractNegotiationStage.ReadyToFinalize,
                NextAction = "Review the complete terms. Only use propose_contract_offer(finalize) to submit an acceptable offer."
            };
        }

        if (promisesVisible && !termsVisible && !hasSuggestTerms && !hasExitTalks)
        {
            return new ContractPanelClassification
            {
                Stage = ContractNegotiationStage.Promises,
                NextAction = "propose_contract_offer(set_promises)"
            };
        }

        if (hasSuggestTerms)
        {
            return new ContractPanelClassification
            {
                Stage = ContractNegotiationStage.Terms,
                NextAction = "propose_contract_offer(submit_offer)"
            };
        }

        // Terminal states on the negotiation screen: no forward negotiation button remains.
        if (hasExitTalks || (!hasCancel && !string.IsNullOrWhiteSpace(agentComment)))
        {
            if (IsBreakdownComment(agentComment))
            {
                return new ContractPanelClassification
                {
                    Stage = ContractNegotiationStage.BrokenDown,
                    IsBrokenDown = true,
                    NextAction = "Talks broke down; call propose_contract_offer(walk_away) to close the panel."
                };
            }

            if (IsPositiveSubmissionComment(agentComment) || (hasExitTalks && !hasCancel))
            {
                return new ContractPanelClassification
                {
                    Stage = ContractNegotiationStage.Submitted,
                    IsOfferSubmitted = true,
                    NextAction = "Offer finalized and submitted to the player. Exit talks and advance 1-4 in-game days to receive the signing confirmation in inbox (profile contractExpiry/wage updates only after signing)."
                };
            }
        }

        if (termsVisible)
        {
            return new ContractPanelClassification
            {
                Stage = ContractNegotiationStage.Terms,
                NextAction = "propose_contract_offer(submit_offer)"
            };
        }

        return new ContractPanelClassification
        {
            Stage = ContractNegotiationStage.Started,
            NextAction = "Read the negotiation panel again or check get_transfers_and_contracts(section=\"contract_negotiation\")."
        };
    }

    /// <summary>
    /// Cleans the concatenated right-hand agent panel text into concise agent feedback by trimming
    /// trailing action buttons and assistant-manager budget advice.
    /// </summary>
    public static string? ExtractAgentComment(string? rawText, IReadOnlyList<string>? actionLabels = null)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return null;
        var text = Regex.Replace(rawText.Trim(), @"\s+", " ");

        // Cut off assistant manager / budget advice appended inside the same sidebar container.
        foreach (var marker in AdviceSplitMarkers)
        {
            var idx = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx > 0)
            {
                // Back up to remove the advisor's name right before "助理教练" / "Assistant Manager".
                var prefix = text[..idx].TrimEnd();
                var lastSpace = prefix.LastIndexOf(' ');
                if (lastSpace > 8 && prefix.Length - lastSpace <= 22)
                    prefix = prefix[..lastSpace].TrimEnd();
                text = prefix;
            }
        }

        // Strip trailing button labels (e.g., "推荐条款 取消协商" / "确认协议 取消协商" / "退出会谈").
        var stripList = new List<string>(actionLabels ?? Array.Empty<string>());
        stripList.AddRange(ConfirmDealLabels);
        stripList.AddRange(SuggestTermsLabels);
        stripList.AddRange(SuggestPromisesLabels);
        stripList.AddRange(ConfirmPromisesLabels);
        stripList.AddRange(EnterTermsLabels);
        stripList.AddRange(CancelNegotiationLabels);
        stripList.AddRange(ExitTalksLabels);
        stripList.AddRange(AdjustBudgetLabels);

        bool trimmedAny;
        do
        {
            trimmedAny = false;
            foreach (var label in stripList)
            {
                if (string.IsNullOrWhiteSpace(label)) continue;
                var candidate = label.Trim();
                if (text.EndsWith(" " + candidate, StringComparison.OrdinalIgnoreCase))
                {
                    text = text[..^(candidate.Length + 1)].TrimEnd();
                    trimmedAny = true;
                }
                else if (text.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    text = string.Empty;
                    trimmedAny = true;
                }
            }
        }
        while (trimmedAny && text.Length > 0);

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>
    /// Extracts the player's name from the left-hand "球员报告 <Name> <Pos> ..." or "Player Report <Name> ..." tile.
    /// </summary>
    public static string? ExtractPlayerNameFromReportTile(string? tileText)
    {
        if (string.IsNullOrWhiteSpace(tileText)) return null;
        var normalized = Regex.Replace(tileText.Trim(), @"\s+", " ");

        foreach (var prefix in new[] { "球员报告 ", "Player Report " })
        {
            if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var rest = normalized[prefix.Length..].Trim();
                if (rest.Length == 0) return null;
                // Stop before position/age/metadata markers.
                var tokens = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var nameParts = new List<string>();
                foreach (var token in tokens)
                {
                    if (IsReportMetadataToken(token)) break;
                    nameParts.Add(token);
                    // Chinese localized names are usually a single token ("塔雷克·布赫曼"), English 2-3 tokens.
                    if (token.Contains('·') || nameParts.Count >= 3) break;
                }
                if (nameParts.Count > 0) return string.Join(" ", nameParts);
            }
        }

        // Also handle header form: "当前报价 柏林赫塔 (塔雷克·布赫曼)"
        var parenStart = normalized.LastIndexOf('(');
        var parenEnd = normalized.LastIndexOf(')');
        if (parenStart >= 0 && parenEnd > parenStart + 1)
        {
            var inside = normalized[(parenStart + 1)..parenEnd].Trim();
            if (inside.Length is >= 2 and <= 40 && !inside.Any(char.IsDigit))
                return inside;
        }

        return null;
    }

    private static int? LengthYears(string? label)
    {
        // Never use the calendar years inside the parentheses as the duration.
        var match = Regex.Match(label?.Trim() ?? "",
            @"^([0-9]+)\s*(?:年|years?)(?:\s*[（(][^()（）]+[）)])?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success && int.TryParse(match.Groups[1].Value, out var years) && years > 0 ? years : null;
    }

    // Proving absence requires a complete, unambiguous list including the current selection.
    public static int[] AvailableLengthYears(int? selected, IReadOnlyList<string> choices)
    {
        if (selected is null or < 0 || selected >= choices.Count) return [];
        var years = new List<int>(choices.Count);
        foreach (var label in choices)
        {
            if (LengthYears(label) is not { } value || years.Contains(value)) return [];
            years.Add(value);
        }
        return years.ToArray();
    }

    public static bool ConfirmsUnavailableLength(ContractNegotiationSnapshot before,
        ContractNegotiationSnapshot current, int requested) =>
        requested > 0 && before.Stage is "Terms" or "ReadyToFinalize" && before.Stage == current.Stage &&
        MatchesTarget(before, current.PlayerId, current.PlayerName) &&
        MatchesTarget(current, before.PlayerId, before.PlayerName) &&
        !string.IsNullOrWhiteSpace(before.WageText) && before.WageText == current.WageText &&
        !string.IsNullOrWhiteSpace(before.ContractLength) && before.ContractLength == current.ContractLength &&
        before.AvailableLengthYears.Length > 0 && !before.AvailableLengthYears.Contains(requested) &&
        before.AvailableLengthYears.SequenceEqual(current.AvailableLengthYears);

    public static int MatchContractLengthChoiceIndex(IReadOnlyList<string> choices, int lengthYears)
    {
        if (lengthYears <= 0) return -1;
        var index = -1;
        for (var i = 0; i < choices.Count; i++)
        {
            if (LengthYears(choices[i]) != lengthYears) continue;
            if (index >= 0) return -1;
            index = i;
        }
        return index;
    }

    // Validate both fields before changing either. Missing controls or ambiguous lengths
    // cannot prove a draft. A matching draft needs no focus or selection events.
    public static (bool ChangeWage, int? SelectLength)? PlanTermEdits(
        long? wage, int? years, long? currentWage, int? selected, IReadOnlyList<string> choices)
    {
        if (wage.HasValue && !currentWage.HasValue) return null;
        var changeWage = wage.HasValue && wage != currentWage;
        if (!years.HasValue) return (changeWage, null);
        var index = MatchContractLengthChoiceIndex(choices, years.Value);
        if (index < 0 || selected is null or < 0 || selected >= choices.Count) return null;
        return (changeWage, index == selected ? null : index);
    }

    private static string PlayingTimeLabel(string? text) =>
        Regex.Replace(text?.Trim() ?? string.Empty, @"\s*[（(](?:推荐|Recommended)[）)]$", "",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();

    public static bool SamePlayingTime(string? actual, string? requested) =>
        !string.IsNullOrWhiteSpace(actual) && !string.IsNullOrWhiteSpace(requested) &&
        string.Equals(PlayingTimeLabel(actual), PlayingTimeLabel(requested), StringComparison.OrdinalIgnoreCase);

    public static int MatchPlayingTimeChoiceIndex(IReadOnlyList<string> choices, string playingTime)
    {
        if (string.IsNullOrWhiteSpace(playingTime)) return -1;
        var match = -1;
        for (var i = 0; i < choices.Count; i++)
        {
            if (!SamePlayingTime(choices[i], playingTime)) continue;
            if (match >= 0) return -1;
            match = i;
        }
        return match;
    }

    private static bool IsReportMetadataToken(string token) =>
        token is "门将" or "后卫" or "中场" or "前锋" or "边锋" or "后腰" or "前腰"
            or "GK" or "D" or "DC" or "DL" or "DR" or "DM" or "MC" or "AM" or "ST"
            or "转会身价" or "薪资" or "合同到期" ||
        token.EndsWith("岁", StringComparison.Ordinal) ||
        token.StartsWith("(", StringComparison.Ordinal);

    // For example, 取消合同谈判 contains 合同谈判 but is the opposite action.
    private static bool MatchesAny(string? text, string[] candidates) =>
        text != null && candidates.Contains(text.Trim(), StringComparer.OrdinalIgnoreCase);

    private static bool ContainsAny(string? text, string[] markers)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var marker in markers)
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
