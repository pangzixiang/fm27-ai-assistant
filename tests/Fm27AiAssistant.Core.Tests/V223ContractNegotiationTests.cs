using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V223ContractNegotiationTests
{
    [Fact]
    public void ContractReportMatchesOnlyFullNameOrVerifiedPositiveId()
    {
        const string name = "里卡多·卡拉菲奥里";
        Assert.True(ContractNegotiationRules.MatchesQuery(name, null, name));
        Assert.True(ContractNegotiationRules.MatchesQuery("43424738", 43424738, name));
        Assert.False(ContractNegotiationRules.MatchesQuery("里卡多", 43424738, name));
        Assert.False(ContractNegotiationRules.MatchesQuery(name + " Jr", 43424738, name));
        Assert.False(ContractNegotiationRules.MatchesQuery(name, 43424738, null));
        Assert.False(ContractNegotiationRules.MatchesQuery("43424738", null, name));
        Assert.False(ContractNegotiationRules.MatchesQuery("0", 0, name));
    }

    [Fact]
    public void ContractReportCannotInheritAnotherPlayersIdOrSubmittedOffer()
    {
        const string name = "Ricardo";
        Assert.True(ContractNegotiationRules.CanReuseProposal(true, " Ricardo ", name, 7, 7, 11, 11));
        Assert.True(ContractNegotiationRules.CanReuseProposal(false, null, name, 7, 7, 11, 11));
        Assert.False(ContractNegotiationRules.CanReuseProposal(true, null, name, 7, 7, 11, 11));
        Assert.False(ContractNegotiationRules.CanReuseProposal(true, "Ricardo Jr", name, 7, 7, 11, 11));
        Assert.False(ContractNegotiationRules.CanReuseProposal(true, name, name, 8, 7, 11, 11));
        Assert.False(ContractNegotiationRules.CanReuseProposal(false, null, name, 8, 7, 11, 11));
    }

    [Theory]
    [InlineData("promises", "4")]
    [InlineData("negotiation", "A")]
    public void ContractActionIdentifiesTheClientInsteadOfTheSpeaker(string stage, string slot)
    {
        var root = $"card.TeamRemapper4.SpeakToVariables4.contract-{stage}-speakto-remapper{slot}";
        var action = root + ".SpeakToContainerBindingVariables3.2.SingleNPCRemapper2.OptionalActionsAnchorVariables9";
        Assert.Equal(root + "._remap0", ContractNegotiationRules.ContractPlayerPath(action));
        Assert.Null(ContractNegotiationRules.ContractPlayerPath(root + ".Human"));
        Assert.Null(ContractNegotiationRules.ContractPlayerPath(action.Replace("contract-", "other-")));
    }

    [Fact]
    public void RecycledContractPanelKeepsSeparateBindingsPerClientAndSave()
    {
        var first = ContractNegotiationRules.ContractIdentityPath(7, 31);
        var second = ContractNegotiationRules.ContractIdentityPath(7, 32);
        Assert.NotEqual(first, second);
        Assert.Equal(second, ContractNegotiationRules.ContractIdentityPath(7, 32));
        Assert.NotEqual(second, ContractNegotiationRules.ContractIdentityPath(8, 32));
    }

    [Fact]
    public void SwitchingContractClientsNeedsFreshIdAndFullReportName()
    {
        const string current = "马尔科·奥雷利奥·索萨";
        const string previous = "乔希·彭伯顿";
        Assert.Null(ContractNegotiationRules.VerifiedPanelId(current, null, null));
        Assert.Null(ContractNegotiationRules.VerifiedPanelId(current, current, ""));
        Assert.Null(ContractNegotiationRules.VerifiedPanelId(current, previous, "2002091179"));
        var id = ContractNegotiationRules.VerifiedPanelId(current, current, "2002116112");
        Assert.Equal(2002116112, id);
        var panel = new ContractNegotiationSnapshot { IsActive = true, PlayerName = current, PlayerId = id };
        Assert.False(ContractNegotiationRules.MatchesTarget(panel, 2002091179, current));
        Assert.False(ContractNegotiationRules.MatchesTarget(panel, id, previous));
        Assert.True(ContractNegotiationRules.MatchesTarget(panel, id, current));
    }

    [Fact]
    public void InboxNegotiationUsesLiveIdAndCannotBorrowANamesakesSubmission()
    {
        const string name = "奥贝德·恩卡姆巴迪奥";
        var id = ContractNegotiationRules.VerifiedPanelId(name, name, "2000006104");
        Assert.Equal(2000006104, id);
        Assert.Null(ContractNegotiationRules.VerifiedPanelId(name, "恩卡姆巴迪奥", "2000006104"));
        Assert.Null(ContractNegotiationRules.VerifiedPanelId(name, name, "0"));
        Assert.Null(ContractNegotiationRules.VerifiedPanelId(null, name, "2000006104"));
        Assert.False(ContractNegotiationRules.CanReuseProposal(true, name, name, 7, 7, id, 12));
        Assert.False(ContractNegotiationRules.CanReuseProposal(true, name, name, 7, 7, null, id));
        var panel = new ContractNegotiationSnapshot { IsActive = true, PlayerName = name, PlayerId = id };
        Assert.True(ContractNegotiationRules.MatchesTarget(panel, id, name));
        Assert.False(ContractNegotiationRules.MatchesTarget(panel with { PlayerId = null }, null, name));
    }

    [Fact]
    public void PlayingTimeRequiresTheCompleteChoiceEvenWithRecommendationSuffixes()
    {
        string[] labels = ["", "替补", "应急替补 (推荐)"];
        Assert.Equal(2, ContractNegotiationRules.MatchPlayingTimeChoiceIndex(labels, "应急替补"));
        Assert.Equal(1, ContractNegotiationRules.MatchPlayingTimeChoiceIndex(labels, "替补"));
        Assert.Equal(-1, ContractNegotiationRules.MatchPlayingTimeChoiceIndex(labels, "不存在的替补"));
        Assert.Equal(-1, ContractNegotiationRules.MatchPlayingTimeChoiceIndex(["替补", "替补（推荐）"], "替补"));
        Assert.True(ContractNegotiationRules.SamePlayingTime("应急替补（推荐）", "应急替补"));
        Assert.True(ContractNegotiationRules.SamePlayingTime("Backup (Recommended)", "Backup"));
        Assert.False(ContractNegotiationRules.SamePlayingTime("Backup", "Emergency Backup"));
    }

    [Fact]
    public void ContractActionChecksBothIdentitiesAndRejectsMissingEvidence()
    {
        var panel = new ContractNegotiationSnapshot { IsActive = true, PlayerName = "Ricardo", PlayerId = 11 };
        Assert.True(ContractNegotiationRules.MatchesTarget(panel, 11, "Ricardo"));
        Assert.True(ContractNegotiationRules.MatchesTarget(panel, 11, null));
        Assert.False(ContractNegotiationRules.MatchesTarget(panel, 12, "Ricardo"));
        Assert.False(ContractNegotiationRules.MatchesTarget(panel, 11, "Rica"));
        Assert.False(ContractNegotiationRules.MatchesTarget(panel with { PlayerId = null }, 11, "Ricardo"));
        Assert.False(ContractNegotiationRules.MatchesTarget(panel with { PlayerName = "" }, 11, null));
        Assert.False(ContractNegotiationRules.MatchesTarget(panel with { StaffName = "Ricardo" }, null, "Ricardo"));
        Assert.False(ContractNegotiationRules.MatchesTarget(panel with { IsActive = false }, 11, "Ricardo"));
    }

    [Fact]
    public void ClassifiesChineseAndEnglishContractActionButtonsAccurately()
    {
        Assert.Equal(ContractActionKind.ConfirmPromises, ContractNegotiationRules.ClassifyActionButton("确定承诺"));
        Assert.Equal(ContractActionKind.ConfirmPromises, ContractNegotiationRules.ClassifyActionButton("合同谈判"));
        Assert.Equal(ContractActionKind.ConfirmPromises, ContractNegotiationRules.ClassifyActionButton("Contract Negotiations"));
        Assert.Equal(ContractActionKind.ConfirmPromises, ContractNegotiationRules.ClassifyActionButton("Proceed to Contract Negotiations"));
        Assert.Equal(ContractActionKind.SuggestTerms, ContractNegotiationRules.ClassifyActionButton("推荐条款"));
        Assert.Equal(ContractActionKind.SuggestTerms, ContractNegotiationRules.ClassifyActionButton("Suggest Terms"));
        Assert.Equal(ContractActionKind.ConfirmDeal, ContractNegotiationRules.ClassifyActionButton("确认协议"));
        Assert.Equal(ContractActionKind.ConfirmDeal, ContractNegotiationRules.ClassifyActionButton("Finalize Deal"));
        Assert.Equal(ContractActionKind.CancelNegotiation, ContractNegotiationRules.ClassifyActionButton("取消协商"));
        Assert.Equal(ContractActionKind.ExitTalks, ContractNegotiationRules.ClassifyActionButton("退出会谈"));
        Assert.Equal(ContractActionKind.ExitTalks, ContractNegotiationRules.ClassifyActionButton("Exit Talks"));
        Assert.Equal(ContractActionKind.AdjustBudget, ContractNegotiationRules.ClassifyActionButton("调整预算"));
    }

    [Fact]
    public void StrictOperationButtonTargetingPreventsMisclickingWrongSpeakToActionButton()
    {
        // submit_offer must NEVER match 确认协议, 退出会谈, 取消协商, or 调整预算
        Assert.True(ContractNegotiationRules.IsTargetButtonForOperation("submit_offer", "推荐条款"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("submit_offer", "确认协议"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("submit_offer", "退出会谈"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("submit_offer", "取消协商"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("submit_offer", "调整预算"));

        // finalize must ONLY match 确认协议 / Finalize Deal
        Assert.True(ContractNegotiationRules.IsTargetButtonForOperation("finalize", "确认协议"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("finalize", "推荐条款"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("finalize", "退出会谈"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("finalize", "取消协商"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("finalize", "调整预算"));

        // set_promises must ONLY match 确定承诺 / Confirm Promises
        Assert.True(ContractNegotiationRules.IsTargetButtonForOperation("set_promises", "确定承诺"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("set_promises", "推荐条款"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("set_promises", "取消协商"));

        // walk_away matches 退出会谈 / 取消协商 but NEVER 调整预算 or 确认协议
        Assert.True(ContractNegotiationRules.IsTargetButtonForOperation("walk_away", "退出会谈"));
        Assert.True(ContractNegotiationRules.IsTargetButtonForOperation("walk_away", "取消协商"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("walk_away", "调整预算"));
        Assert.False(ContractNegotiationRules.IsTargetButtonForOperation("walk_away", "确认协议"));
    }

    [Fact]
    public void ClassifiesReadyToFinalizeSubmittedAndBrokenDownPanels()
    {
        // Agent accepted terms -> 确认协议 visible -> ReadyToFinalize
        var ready = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs
        {
            PanelVisible = true,
            TermsVisible = true,
            AvailableActions = ["确认协议", "取消协商", "调整预算"],
            AgentComment = "杰尼克·林德曼 经纪人 推荐条款 我的客户对合同条款很满意，不过我希望你可以理解，我们还需要再好好考虑一下，做出最后决定时我们会通知你的。"
        });
        Assert.True(ready.IsActive);
        Assert.Equal(ContractNegotiationStage.ReadyToFinalize, ready.Stage);
        Assert.False(ready.SubmittedToGame);
        Assert.Contains("finalize", ready.NextAction, StringComparison.OrdinalIgnoreCase);

        // After clicking 确认协议 -> green screen with 退出会谈 + constructive comment -> Submitted
        var submitted = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs
        {
            PanelVisible = true,
            TermsVisible = true,
            AvailableActions = ["退出会谈", "调整预算"],
            AgentComment = "杰尼克·林德曼 经纪人 确认协议 我认为这些谈判相当具有建设性。 我的球员会尽快做出决定，在此之前我会随时保持联系。"
        });
        Assert.True(submitted.IsActive);
        Assert.Equal(ContractNegotiationStage.Submitted, submitted.Stage);
        Assert.True(submitted.SubmittedToGame);
        Assert.Contains("1-4", submitted.NextAction, StringComparison.OrdinalIgnoreCase);

        // Breakdown -> 退出会谈 + breakdown comment -> BrokenDown
        var broken = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs
        {
            PanelVisible = true,
            TermsVisible = true,
            AvailableActions = ["退出会谈", "调整预算"],
            AgentComment = "杰尼克·林德曼 经纪人 我的客户失去耐心，我们决定终止谈判。"
        });
        Assert.True(broken.IsActive);
        Assert.Equal(ContractNegotiationStage.BrokenDown, broken.Stage);
        Assert.False(broken.SubmittedToGame);
        Assert.Contains("walk_away", broken.NextAction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExtractsCleanAgentCommentWithoutAssistantBudgetAdviceOrButtons()
    {
        var raw = "杰尼克·林德曼 经纪人 确认协议 我认为这些谈判相当具有建设性。 我的球员会尽快做出决定，在此之前我会随时保持联系。 退出会谈 西鲁斯·莫特卡勒米 助理教练 建议 俱乐部目前的工资预算高于我们实际的工资花销，可以考虑调整预算把多出来的预算投在转会预算里。 调整预算";
        var cleaned = ContractNegotiationRules.ExtractAgentComment(raw, ["退出会谈", "调整预算"]);

        Assert.NotNull(cleaned);
        Assert.Contains("具有建设性", cleaned);
        Assert.Contains("尽快做出决定", cleaned);
        Assert.DoesNotContain("西鲁斯", cleaned);
        Assert.DoesNotContain("调整预算", cleaned);
        Assert.DoesNotContain("退出会谈", cleaned);
    }

    [Fact]
    public void RecommendedWageAndFiveYearTermRequireNoEdits()
    {
        string[] choices = ["4 年 (2034年6月 - 2038年6月)", "5 年 (2034年6月 - 2039年6月)"];
        var exact = ContractNegotiationRules.PlanTermEdits(165000, 5, 165000, 1, choices);
        Assert.True(exact.HasValue);
        Assert.False(exact.Value.ChangeWage);
        Assert.Null(exact.Value.SelectLength);
        var changeBoth = ContractNegotiationRules.PlanTermEdits(165000, 5, 160000, 0, choices);
        Assert.True(changeBoth.HasValue);
        Assert.True(changeBoth.Value.ChangeWage);
        Assert.Equal(1, changeBoth.Value.SelectLength);
        Assert.Null(ContractNegotiationRules.PlanTermEdits(155000, 3, 165000, 1, choices));
        Assert.Null(ContractNegotiationRules.PlanTermEdits(165000, 5, null, 1, choices));
        Assert.Null(ContractNegotiationRules.PlanTermEdits(165000, 5, 165000, -1, choices));
        Assert.Null(ContractNegotiationRules.PlanTermEdits(165000, 5, 165000, 2, choices));
    }

    [Fact]
    public void UnavailableLengthCannotChangeEitherTermAndAnotherPlayerCanOfferThreeYears()
    {
        string[] labels = ["4 年 (2034年9月 - 2038年6月)", "5 年 (2034年9月 - 2039年6月)"];
        var panel = new ContractNegotiationSnapshot
        {
            IsActive = true, PlayerId = 42, PlayerName = "Player", Stage = "ReadyToFinalize",
            ContractLength = labels[0], WageText = "€15,000/周",
            AvailableLengthYears = ContractNegotiationRules.AvailableLengthYears(0, labels)
        };
        Assert.Equal(new[] { 4, 5 }, panel.AvailableLengthYears);
        Assert.True(ContractNegotiationRules.ConfirmsUnavailableLength(panel, panel, 3));
        Assert.Null(ContractNegotiationRules.PlanTermEdits(9000, 3, 15000, 0, labels));
        Assert.False(ContractNegotiationRules.ConfirmsUnavailableLength(panel, panel, 4));
        Assert.True(ContractNegotiationRules.PlanTermEdits(12000, 4, 15000, 0, labels)
            is { ChangeWage: true, SelectLength: null });
        string[] shorter = ["3 Years (2034 - 2037)", "4 years"];
        var other = panel with { PlayerId = 43, AvailableLengthYears = ContractNegotiationRules.AvailableLengthYears(1, shorter) };
        Assert.False(ContractNegotiationRules.ConfirmsUnavailableLength(other, other, 3));
        Assert.True(ContractNegotiationRules.PlanTermEdits(9000, 3, 15000, 1, shorter)
            is { ChangeWage: true, SelectLength: 0 });
    }

    [Fact]
    public void IncompleteOrAmbiguousListsDoNotProveAnotherLengthIsUnavailable()
    {
        Assert.Empty(ContractNegotiationRules.AvailableLengthYears(null, ["4 年"]));
        Assert.Empty(ContractNegotiationRules.AvailableLengthYears(-1, ["4 年"]));
        Assert.Empty(ContractNegotiationRules.AvailableLengthYears(1, ["4 年"]));
        Assert.Empty(ContractNegotiationRules.AvailableLengthYears(0, []));
        foreach (var broken in new[] { "", "4 years", "3 年可选", "0 年", "2037", "2+1 年" })
            Assert.Empty(ContractNegotiationRules.AvailableLengthYears(0, ["4 年", broken]));
    }

    [Fact]
    public void UnavailableLengthRequiresTheSameLivePlayerDraftAndChoicesTwice()
    {
        var panel = new ContractNegotiationSnapshot
        {
            IsActive = true, PlayerName = "Player", PlayerId = 42, Stage = "Terms",
            WageText = "€15,000/周", ContractLength = "4 年", AvailableLengthYears = [4, 5]
        };
        Assert.True(ContractNegotiationRules.ConfirmsUnavailableLength(panel, panel, 3));
        foreach (var changed in new[]
        {
            panel with { PlayerId = null }, panel with { PlayerId = 1 }, panel with { PlayerName = "Another" },
            panel with { PlayerMismatch = true }, panel with { StaffId = 42 }, panel with { IsActive = false },
            panel with { Stage = "ReadyToFinalize" }, panel with { ContractLength = "5 年" },
            panel with { WageText = "€9,000/周" }, panel with { AvailableLengthYears = [] },
            panel with { AvailableLengthYears = [4] }, panel with { AvailableLengthYears = [3, 4] }
        })
            Assert.False(ContractNegotiationRules.ConfirmsUnavailableLength(panel, changed, 3));
        var stale = panel with { Stage = "Submitted" };
        Assert.False(ContractNegotiationRules.ConfirmsUnavailableLength(stale, stale, 3));
    }

    [Fact]
    public void AgentCanReturnPreviousTermsDespiteAnEnabledConfirmButton()
    {
        string[] choices = ["4 年 (2034年6月 - 2038年6月)", "5 年 (2034年6月 - 2039年6月)"];
        var before = ContractNegotiationRules.PlanTermEdits(170000, 4, 170000, 0, choices);
        Assert.True(before is { ChangeWage: false, SelectLength: null });
        var after = ContractNegotiationRules.PlanTermEdits(170000, 4, 165000, 1, choices);
        Assert.True(after is { ChangeWage: true, SelectLength: 0 });
    }

    [Fact]
    public void OnlyRequestedContractFieldsAreEdited()
    {
        var wage = ContractNegotiationRules.PlanTermEdits(165000, null, 155000, null, []);
        Assert.True(wage.HasValue);
        Assert.True(wage.Value.ChangeWage);
        Assert.Null(wage.Value.SelectLength);
        var years = ContractNegotiationRules.PlanTermEdits(null, 5, null, 0, ["4 years", "5 years"]);
        Assert.True(years.HasValue);
        Assert.False(years.Value.ChangeWage);
        Assert.Equal(1, years.Value.SelectLength);
    }

    [Fact]
    public void ContractLengthMustBeUniqueAndNotPartOfAnEndDateOrClause()
    {
        string[] choices = ["4 年 (2031年6月 - 2035年6月)", "15 years", "5 years optional", "工资每年上浮 5 年"];
        Assert.Equal(-1, ContractNegotiationRules.MatchContractLengthChoiceIndex(choices, 5));
        Assert.Equal(-1, ContractNegotiationRules.MatchContractLengthChoiceIndex(["5 年", "5年（2034-2039）"], 5));
        Assert.Equal(1, ContractNegotiationRules.MatchContractLengthChoiceIndex(["4年", "5年（2034-2039）"], 5));
        Assert.Equal(0, ContractNegotiationRules.MatchContractLengthChoiceIndex(["1 Year (2034 - 2035)"], 1));
        Assert.Null(ContractNegotiationRules.PlanTermEdits(165000, 5, 165000, 0, ["5 年", "5 年"]));
    }

    [Fact]
    public void MissingLastOfferDoesNotEstablishThatAnEarlierOfferExpired()
    {
        var closed = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs());
        Assert.False(closed.IsActive);
        Assert.Contains("previous submission receipt", closed.NextAction);
        Assert.DoesNotContain("start_renewal", closed.NextAction);
    }

    [Fact]
    public void ExtractsPlayerNameFromReportTileAndMatchesLengthAndPlayingTimeChoices()
    {
        var tileZh = "球员报告 塔雷克·布赫曼 后卫 (中) 多哥 24岁 柏林赫塔 转会身价 €5万 - €8万";
        Assert.Equal("塔雷克·布赫曼", ContractNegotiationRules.ExtractPlayerNameFromReportTile(tileZh));

        var tileGk = "球员报告 蒂姆·戈勒尔 门将 德国 24岁 柏林赫塔";
        Assert.Equal("蒂姆·戈勒尔", ContractNegotiationRules.ExtractPlayerNameFromReportTile(tileGk));

        var lengthChoices = new[] { "1 年 (2029年6月 - 2030年6月)", "2 年 (2029年6月 - 2031年6月)", "3 年 (2029年6月 - 2032年6月)" };
        Assert.Equal(0, ContractNegotiationRules.MatchContractLengthChoiceIndex(lengthChoices, 1));
        Assert.Equal(2, ContractNegotiationRules.MatchContractLengthChoiceIndex(lengthChoices, 3));
        Assert.Equal(-1, ContractNegotiationRules.MatchContractLengthChoiceIndex(lengthChoices, 5));

        var ptChoices = new[] { "明星球员", "重要球员", "常规首发", "有用一员", "应急替补" };
        Assert.Equal(3, ContractNegotiationRules.MatchPlayingTimeChoiceIndex(ptChoices, "有用一员"));
        Assert.Equal(1, ContractNegotiationRules.MatchPlayingTimeChoiceIndex(ptChoices, "重要球员"));
    }

    [Fact]
    public void DetectsStopNegotiationWithdrawPreviousOfferDialog()
    {
        var modal = new ActiveDialogSnapshot
        {
            IsOpen = true,
            Title = "停止谈判",
            Body = "你是否也想撤回之前的报价?",
            Buttons = ["是", "否"]
        };
        Assert.True(ContractNegotiationRules.IsStopNegotiationWithdrawDialog(modal));

        var other = new ActiveDialogSnapshot
        {
            IsOpen = true,
            Title = "开始合同协商？",
            Body = "你即将在未和球员经纪人沟通的情况下开始与球员进行合同协商。"
        };
        Assert.False(ContractNegotiationRules.IsStopNegotiationWithdrawDialog(other));
    }
}
