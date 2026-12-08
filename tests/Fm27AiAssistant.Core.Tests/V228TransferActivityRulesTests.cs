using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V228TransferActivityRulesTests
{
    [Fact]
    public void StatusSubtitleRecognizesContractSoPlayerNameIsNotReplacedByContract()
    {
        Assert.True(TransferOfferRules.IsTransferActivityStatusSubtitle("合同"));
        Assert.True(TransferOfferRules.IsTransferActivityStatusSubtitle("已提供合同"));
        Assert.True(TransferOfferRules.IsTransferActivityStatusSubtitle("合同被拒"));
        Assert.True(TransferOfferRules.IsTransferActivityStatusSubtitle("Contract"));
        Assert.True(TransferOfferRules.IsTransferActivityStatusSubtitle("Offer Made"));
        Assert.False(TransferOfferRules.IsTransferActivityStatusSubtitle("本·戈德弗雷"));
        Assert.False(TransferOfferRules.IsTransferActivityStatusSubtitle("达乌达·古因多"));
    }

    [Fact]
    public void OutgoingPendingContractOfferIsClassifiedOutgoingNotMustRespondAndExtractsClubAndFees()
    {
        // Exact repro of issue 0adee5bbc9: Guindo outgoing signing from Reims with €82.5万 (€160万) & €2.15万/周 contract offered
        var rowTexts = new[]
        {
            "2笔分期付款价值€40万",
            "在50次联赛上场后付€16万",
            "兰斯",
            "转会",
            "+2",
            "合同",
            "€82.5万 (€160万)",
            "€2.15万/周"
        };

        var result = TransferOfferRules.ClassifyTransferActivityRow(
            leftSubtitle: "合同",
            rowTexts: rowTexts,
            feeLinkText: "",
            enabledActions: new[] { "reject" },
            hasOutgoingHeaderBadge: true,
            playerName: "达乌达·古因多");

        Assert.Equal("Outgoing", result.Direction);
        Assert.False(result.MustRespond);
        Assert.Equal(new[] { "withdraw" }, result.AvailableActions);
        Assert.Equal("兰斯", result.CounterpartyClub);
        Assert.Contains("€82.5万 (€160万)", result.FeeSummary);
        Assert.Contains("€2.15万/周", result.FeeSummary);
        Assert.Contains("ContractOffered (awaiting player decision", result.Status);
    }

    [Fact]
    public void OutgoingFreeAgentContractOfferIsOutgoingNotMustRespond()
    {
        var result = TransferOfferRules.ClassifyTransferActivityRow(
            leftSubtitle: "合同",
            rowTexts: new[] { "自由转会", "合同", "€1.15万/周" },
            feeLinkText: "",
            enabledActions: new[] { "reject" },
            hasOutgoingHeaderBadge: false,
            playerName: "本·戈德弗雷");

        Assert.Equal("Outgoing", result.Direction);
        Assert.False(result.MustRespond);
        Assert.Equal(new[] { "withdraw" }, result.AvailableActions);
        Assert.Equal("自由转会", result.CounterpartyClub);
        Assert.Contains("ContractOffered (awaiting player decision", result.Status);
    }

    [Fact]
    public void IncomingOfferWithAcceptAndRejectRemainsIncomingMustRespond()
    {
        var result = TransferOfferRules.ClassifyTransferActivityRow(
            leftSubtitle: "1份报价",
            rowTexts: new[] { "莱切", "转会", "€130万" },
            feeLinkText: "€130万",
            enabledActions: new[] { "accept", "reject", "negotiate" },
            hasOutgoingHeaderBadge: false,
            playerName: "杰拉尼·纳迪");

        Assert.Equal("Incoming", result.Direction);
        Assert.True(result.MustRespond);
        Assert.Equal(new[] { "accept", "negotiate", "reject" }, result.AvailableActions);
        Assert.Equal("莱切", result.CounterpartyClub);
    }

    [Fact]
    public void TransferActivityNoteExplainsOutgoingAsyncPendingSignings()
    {
        var offers = new List<TransferOfferEntry>
        {
            new()
            {
                OfferId = "ta:p1:r0",
                Direction = "Outgoing",
                PlayerName = "本·戈德弗雷",
                Status = "ContractOffered (awaiting player decision; 自由转会)",
                MustRespond = false,
                AvailableActions = new List<string> { "withdraw" }
            }
        };

        var note = TransferOfferRules.BuildTransferActivityNote(offers);
        Assert.Contains("propose_transfer_action", note);
        Assert.Contains("do NOT call withdraw", note);
    }
}
