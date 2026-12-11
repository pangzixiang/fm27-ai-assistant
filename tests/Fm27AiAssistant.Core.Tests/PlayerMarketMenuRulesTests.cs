using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public class PlayerMarketMenuRulesTests
{
    [Theory]
    [InlineData("transfer_list", "转会>转会状态>列入转会名单", true)]
    [InlineData("transfer_list", "转会>转会报价选项>接受所有转会报价", false)]
    [InlineData("transfer_list", "转会>设定转会状态", false)]
    [InlineData("unlist", "转会>转会状态>没有定位", true)]
    [InlineData("unlist", "转会>租借状态>没有定位", false)]
    [InlineData("loan_list", "转会>租借状态>可以租借", true)]
    [InlineData("loan_list", "转会>租借状态>不可租借", false)]
    [InlineData("loan_list", "Transfer>Loan Status>Available for Loan", true)]
    public void SharedActionIdRequiresTheRequestedStatus(string operation, string path, bool matches) =>
        Assert.Equal(matches, PlayerMarketMenuRules.Matches(operation, "PersonSetPlayersTransferStatus", path));

    [Theory]
    [InlineData("设定转会状态", "穆特卢", "是", false, true)]
    [InlineData("设置租借状态", "穆特卢", "是", true, true)]
    [InlineData("设置租借状态", "穆特卢", "是", false, false)]
    [InlineData("设定转会状态", "迪克斯", "是", false, false)]
    [InlineData("设定转会状态", "穆特卢", "否", false, false)]
    public void ConfirmationMustMatchOperationAndPlayer(string title, string target, string primary, bool loan, bool expected)
    {
        var dialog = new ActiveDialogSnapshot { Title = title, Body = $"确定要修改{target}的状态吗?", PrimaryLabel = primary };
        Assert.Equal(expected, PlayerMarketMenuRules.IsListingConfirmation(dialog, loan, "穆特卢"));
    }

    [Theory]
    [InlineData("release_free", "PersonReleaseClubFreeTransfer", true)]
    [InlineData("mutual_termination", "PersonMutualTerminationContract", true)]
    [InlineData("release_free", "PersonTerminateContract", false)]
    [InlineData("mutual_termination", "PersonReleaseClubFreeTransfer", false)]
    [InlineData("release_free", "SetForReleasePlayer", false)]
    public void ReleaseRequiresExactManagerAction(string operation, string action, bool expected) =>
        Assert.Equal(expected, PlayerMarketMenuRules.Matches(operation, action, "合同>中止合同"));

    [Theory]
    [InlineData("和贝利施解约吗?", "马尔科·贝利施", "release_free", true)]
    [InlineData("和贝利施解约吗?", "其他人", "release_free", false)]
    [InlineData("和贝利施解约吗?", "马尔科·贝利施", "mutual_termination", false)]
    [InlineData("协商解约", "马尔科·贝利施", "release_free", false)]
    public void ReleaseDialogChecksPlayerAndType(string title, string name, string operation, bool expected) =>
        Assert.Equal(expected, PlayerMarketMenuRules.IsReleaseConfirmation(new ActiveDialogSnapshot
        { Title = title, Body = "你确定要和马尔科·贝利施解约?", PrimaryLabel = "是" }, operation, name));

    [Fact]
    public void TransferRoomAndIntermediaryOffersUseDifferentActions()
    {
        Assert.True(PlayerMarketMenuRules.Matches("offer_to_clubs", "PersonOfferToClubs", "转会>通过TransferRoom推荐给其他俱乐部"));
        Assert.False(PlayerMarketMenuRules.Matches("offer_to_clubs", "PersonAskIntermediariesToOfferPlayerToClubs", "转会>雇佣交易中间人来出售球员"));
    }
}
