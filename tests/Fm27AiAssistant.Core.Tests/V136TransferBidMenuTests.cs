using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.36 (Hermes issue c394419b2c): propose_transfer_or_loan_bid failed with
/// "No context menu was bound to the requested record." for every contracted external player, because the person
/// lookup only searched the human club's own squad. These tests pin the pure menu-selection rules that make the
/// profile action menus win over table rows, and confirm the bid tool is still exposed for proposal staging.
/// </summary>
public sealed class V136TransferBidMenuTests
{
    // ---------- RecruitmentMenuRules.RankMenuContainer ----------

    [Fact]
    public void FrameActionsOutranksEveryOtherContainer() =>
        Assert.True(RecruitmentMenuRules.RankMenuContainer(true, false, false) >
                    RecruitmentMenuRules.RankMenuContainer(false, true, false));

    [Fact]
    public void ActionsBarOutranksActionsDropdown() =>
        Assert.True(RecruitmentMenuRules.RankMenuContainer(false, true, false) >
                    RecruitmentMenuRules.RankMenuContainer(false, false, true));

    [Fact]
    public void ActionsDropdownOutranksAPlainTableRow() =>
        Assert.True(RecruitmentMenuRules.RankMenuContainer(false, false, true) >
                    RecruitmentMenuRules.RankMenuContainer(false, false, false));

    [Fact]
    public void PlainTableRowIsTheFallbackScore() =>
        Assert.Equal(RecruitmentMenuRules.FallbackRowScore,
            RecruitmentMenuRules.RankMenuContainer(false, false, false));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    public void FrameActionsWinsWhenSeveralContainersMatch(bool frame, bool bar, bool dropdown) =>
        Assert.Equal(RecruitmentMenuRules.FrameActionsScore, RecruitmentMenuRules.RankMenuContainer(frame, bar, dropdown));

    // ---------- RecruitmentMenuRules.MatchesPersonContext ----------

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    public void OnlyAMenuBoundToExactlyTheTargetPersonMatches(bool hasTarget, bool hasOther, bool expected) =>
        Assert.Equal(expected, RecruitmentMenuRules.MatchesPersonContext(hasTarget, hasOther));

    // ---------- Transfer bid action IDs and keywords ----------

    [Fact]
    public void TransferBidUsesTheNativeMakeOfferAction() =>
        Assert.Equal(["PersonMakeOfferForPlayer"], RecruitmentMenuRules.TransferBidActionIds);

    [Theory]
    [InlineData("提出报价")]
    [InlineData("转会报价")]
    [InlineData("租借报价")]
    [InlineData("Make Offer")]
    [InlineData("Make an Offer")]
    public void TransferBidKeepsLocalizedFallbackKeywords(string keyword) =>
        Assert.Contains(keyword, RecruitmentMenuRules.TransferBidFallbackKeywords);

    [Fact]
    public void TransferBidFallbackKeywordsAreNotEmpty() =>
        Assert.NotEmpty(RecruitmentMenuRules.TransferBidFallbackKeywords);

    // ---------- propose_transfer_or_loan_bid stays stageable ----------

    [Fact]
    public void TransferOrLoanBidToolIsStillExposedForProposalStaging()
    {
        var names = GameToolCatalog.Definitions.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("propose_transfer_or_loan_bid", names);
    }
}
