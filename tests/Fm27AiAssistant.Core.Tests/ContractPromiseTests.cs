using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;
using Rules = Fm27AiAssistant.Core.Domain.ContractNegotiationRules;

namespace Fm27AiAssistant.Core.Tests;

public sealed class ContractPromiseTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void EditingPlayingTimeKeepsTheAgentOnPromises(bool promisesVisible, bool termsVisible)
    {
        // Changing playing time can leave a terms container mounted without wage or duration controls.
        string[] actions = ["建议约定", "取消协商"];
        var panel = Rules.ClassifyPanel(promisesVisible, termsVisible, actions, null);
        Assert.Equal(ContractNegotiationStage.Promises, panel.Stage);
        Assert.False(panel.IsOfferSubmitted);
        Assert.False(panel.IsBrokenDown);

        var input = new ContractNegotiationInputs
        {
            PanelVisible = true,
            PromisesVisible = promisesVisible,
            TermsVisible = termsVisible,
            AvailableActions = actions
        };
        var decision = NegotiationStageMapper.Evaluate(input);
        Assert.True(decision.IsActive);
        Assert.Equal(ContractNegotiationStage.Promises, decision.Stage);
        Assert.False(decision.SubmittedToGame);
        Assert.Contains("set_promises", decision.NextAction);
        Assert.DoesNotContain("submit_offer", decision.NextAction);
        var wrongPlayer = NegotiationStageMapper.Evaluate(input with { PlayerMatches = false });
        Assert.True(wrongPlayer.PlayerMismatch);
        Assert.False(wrongPlayer.IsActive);
        Assert.DoesNotContain("set_promises", wrongPlayer.NextAction);
    }

    [Theory]
    [InlineData("取消合同谈判")]
    [InlineData(" 取消协商 ")]
    [InlineData("Cancel Negotiations")]
    public void CancelIsOnlyAvailableToWalkAway(string label)
    {
        Assert.Equal(ContractActionKind.CancelNegotiation, Rules.ClassifyActionButton(label));
        Assert.True(Rules.IsTargetButtonForOperation("walk_away", label));
        Assert.False(Rules.IsTargetButtonForOperation("set_promises", label));
        Assert.False(Rules.IsTargetButtonForOperation("submit_offer", label));
        Assert.False(Rules.IsTargetButtonForOperation("finalize", label));
    }

    [Theory]
    [InlineData("不要确认协议")]
    [InlineData("取消合同谈判后确定承诺")]
    [InlineData("建议约定 取消协商")]
    [InlineData("Do not Confirm Promises")]
    [InlineData("Suggest Terms later")]
    public void PartialLabelsCannotSelectAContractAction(string label)
    {
        Assert.Equal(ContractActionKind.Unknown, Rules.ClassifyActionButton(label));
        Assert.False(Rules.IsContractActionLabel(label));
    }

    [Theory]
    [InlineData("建议约定")]
    [InlineData("建议承诺")]
    [InlineData("提供承诺")]
    [InlineData("  sUgGeSt PrOmIsEs  ")]
    public void SuggestingPromisesIsAContractActionButCannotSubmitAnOffer(string label)
    {
        Assert.Equal(ContractActionKind.SuggestPromises, Rules.ClassifyActionButton(label));
        Assert.True(Rules.IsContractActionLabel(label));
        Assert.True(Rules.IsTargetButtonForOperation("set_promises", label));
        Assert.False(Rules.IsTargetButtonForOperation("submit_offer", label));
        Assert.False(Rules.IsTargetButtonForOperation("finalize", label));
        Assert.False(Rules.IsTargetButtonForOperation("walk_away", label));
    }

    [Theory]
    [InlineData("建议约定", "确定承诺", "合同谈判")]
    [InlineData("建议承诺", "确认承诺", "进入合同谈判")]
    [InlineData("Suggest Promises", "Confirm Promises", "Proceed to Contract Negotiations")]
    public void SuggestionStopsForReviewAndOnlyConfirmationCanContinueToTerms(
        string suggest, string confirm, string enter)
    {
        string[] review = ["取消协商", confirm];
        Assert.Equal(confirm, Rules.UniquePromiseAction(review));
        Assert.True(Rules.ReachedPromiseReview(suggest, review));
        Assert.False(Rules.CanAdvanceAfterPromises(suggest, review));
        Assert.Equal(ContractNegotiationStage.Promises, Rules.ClassifyPanel(false, true, review, null).Stage);

        string[] navigation = ["调整预算", enter, "取消协商"];
        Assert.Equal(enter, Rules.UniquePromiseAction(navigation));
        Assert.False(Rules.ReachedPromiseReview(confirm, navigation));
        Assert.True(Rules.CanAdvanceAfterPromises(confirm, navigation));
    }

    [Theory]
    [InlineData("建议约定", "建议约定")]
    [InlineData("建议约定", "合同谈判")]
    [InlineData("确定承诺", "确定承诺")]
    [InlineData("确定承诺", "取消合同谈判")]
    [InlineData("确定承诺", "推荐条款")]
    [InlineData("确定承诺", "确认协议")]
    [InlineData("合同谈判", "合同谈判")]
    [InlineData("不要确定承诺", "合同谈判")]
    [InlineData(null, "合同谈判")]
    public void UnchangedOrUnrelatedActionsCannotTriggerAnotherClick(string? clicked, string next)
    {
        Assert.False(Rules.ReachedPromiseReview(clicked, [next]));
        Assert.False(Rules.CanAdvanceAfterPromises(clicked, [next]));
    }

    [Theory]
    [InlineData("建议约定", "确定承诺")]
    [InlineData("建议约定", "推荐条款")]
    [InlineData("确定承诺", "确定承诺")]
    [InlineData("合同谈判", "合同谈判")]
    [InlineData("合同谈判", "确定承诺")]
    [InlineData("确认协议", "合同谈判")]
    public void DuplicateOrConflictingButtonsRequireANewRead(string first, string second)
    {
        string[] actions = [first, second, "取消协商"];
        Assert.Null(Rules.UniquePromiseAction(actions));
        Assert.False(Rules.ReachedPromiseReview("建议约定", actions));
        Assert.False(Rules.CanAdvanceAfterPromises("确定承诺", actions));
        var panel = Rules.ClassifyPanel(false, true, actions, null);
        Assert.Equal(ContractNegotiationStage.Promises, panel.Stage);
        Assert.False(panel.IsOfferSubmitted);
        Assert.DoesNotContain("propose_contract_offer", panel.NextAction);
    }

    [Fact]
    public void NoPromiseButtonDoesNotAuthorizeNavigation()
    {
        Assert.Null(Rules.UniquePromiseAction(null));
        Assert.Null(Rules.UniquePromiseAction(["调整预算", "取消协商"]));
        Assert.False(Rules.ReachedPromiseReview("建议约定", []));
        Assert.False(Rules.CanAdvanceAfterPromises("确定承诺", null));
        var terms = Rules.ClassifyPanel(true, true, ["推荐条款", "取消协商"], null);
        Assert.Equal(ContractNegotiationStage.Terms, terms.Stage);
        Assert.Contains("submit_offer", terms.NextAction);
    }

    private static ContractNegotiationSnapshot PromiseDraft(string playingTime, string action) => new()
    {
        IsActive = true,
        Stage = "Promises",
        PlayerId = 151184,
        PlayerName = "萨利纳斯",
        PlayingTime = playingTime,
        AvailableActions = [action, "取消协商"]
    };

    [Fact]
    public void EditingPlayingTimeCanChangeConfirmationIntoASuggestionForTheSamePlayer()
    {
        var before = PromiseDraft("明星球员 (推荐)", "确定承诺");
        var after = PromiseDraft("常规先发", "建议约定");
        string? Action(ContractNegotiationSnapshot current) =>
            Rules.PromiseActionForDraft(before, current, "常规先发", edited: true);

        Assert.Equal("建议约定", Action(after));
        Assert.Null(Action(after with { PlayerId = 151185 }));
        Assert.Null(Action(after with { PlayerName = "其他球员" }));
        Assert.Null(Action(after with { PlayerMismatch = true }));
        Assert.Null(Action(after with { IsActive = false }));
        Assert.Null(Action(after with { Stage = "Terms" }));
        Assert.Null(Action(after with { PlayingTime = null }));
        Assert.Null(Action(after with { PlayingTime = "明星球员" }));
        Assert.Null(Action(after with { AvailableActions = ["建议约定", "确定承诺"] }));
        Assert.Null(Action(after with { AvailableActions = ["合同谈判"] }));
        Assert.Null(Rules.PromiseActionForDraft(before, after, "常规先发", edited: false));
        Assert.Null(Rules.PromiseActionForDraft(after, before, "明星球员", edited: true));
    }

    [Fact]
    public void AnUneditedDraftNeedsExplicitPlayingTimeForASuggestionButNotForConfirmation()
    {
        var confirm = PromiseDraft("明星球员 (推荐)", "确定承诺");
        var suggest = PromiseDraft("常规先发", "建议约定");

        Assert.Equal("确定承诺", Rules.PromiseActionForDraft(confirm, confirm, null, edited: false));
        Assert.Equal("确定承诺", Rules.PromiseActionForDraft(confirm, confirm, "明星球员", edited: false));
        Assert.Null(Rules.PromiseActionForDraft(confirm, confirm with { PlayingTime = "常规先发" }, null, edited: false));
        Assert.Equal("建议约定", Rules.PromiseActionForDraft(suggest, suggest, "常规先发", edited: false));
        Assert.Null(Rules.PromiseActionForDraft(suggest, suggest, null, edited: false));
        Assert.Null(Rules.PromiseActionForDraft(suggest, suggest, "先发", edited: false));
    }
}
