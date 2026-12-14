using Fm27AiAssistant.Core.Domain;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public class TransferBidRulesTests
{
    [Theory]
    [InlineData("transfer-offer-button", "开价")]
    [InlineData("loan-offer-button", "提出报价")]
    [InlineData("Text_TotalCostValue", " Make Offer ")]
    [InlineData("transfer-offer-button", "make an offer")]
    public void OfferUsesOriginalControlAndNeverAPromise(string marker, string label)
    {
        var editor = TransferBidRules.IsEditorMarker(marker);
        var cash = ConversationOptionRules.CashConfirmation("€8800万", label, true);
        var raw = new object();
        var wrapped = new object();
        Assert.Same(raw, TransferBidRules.SelectButton(new[] { (wrapped, cash.Text, true), (raw, label, true) }, editor));
        Assert.Null(TransferBidRules.SelectButton(new[] { (wrapped, cash.Text, true) }, editor));
        Assert.Null(TransferBidRules.SelectButton(new[] { (raw, label, true) }, false));
    }

    [Fact]
    public void DisabledAmbiguousOrUnrelatedButtonsDoNotSubmit()
    {
        var send = ("send", "开价", true);
        var leave = ("close", "退出会谈", true);
        Assert.Null(TransferBidRules.SelectButton(new[] { ("disabled", "开价", false), leave }, true));
        Assert.Null(TransferBidRules.SelectButton(new[] { send, send }, true));
        Assert.Null(TransferBidRules.SelectButton(new[] { send, ("other", "Make Offer", true) }, true));
        Assert.Null(TransferBidRules.SelectButton(new[] { ("counter", "重新开价", true) }, true));
        Assert.Equal("close", TransferBidRules.SelectButton(new[] { leave }, false, exit: true));
        Assert.Null(TransferBidRules.SelectButton(new[] { send }, true, exit: true));
        Assert.False(TransferBidRules.IsEditorMarker("button-primary-label"));
        Assert.True(ConversationOptionRules.CashConfirmation("€8800万", "我的承诺", true).IsEnabled);
    }
}
