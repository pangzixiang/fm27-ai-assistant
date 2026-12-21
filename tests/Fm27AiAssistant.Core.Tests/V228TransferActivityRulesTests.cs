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

    [Theory]
    [InlineData("工作证")]
    [InlineData("工作许可")]
    [InlineData("等待工作许可")]
    [InlineData("Work Permit")]
    [InlineData("Awaiting Work Permit")]
    public void PermitIsAStageAndTheFeeContainsOnlyTerms(string stage)
    {
        const string name = "路易斯·曼萨内特";
        const string terms = "€3.1万 (€3.7万) 每月 工资: 60% (70%)";
        Assert.True(TransferOfferRules.IsTransferActivityStatusSubtitle(stage));
        var card = TransferOfferRules.ReadPlayerCard([(stage, 299.25f), (name, 273f)]);
        Assert.Equal((name, stage), card!.Value);
        var row = TransferOfferRules.ClassifyTransferActivityRow(stage, ["租借", stage, terms],
            $"{stage} {terms}", [], false, name, ["查尔顿竞技", "租借"]);
        Assert.Equal("Outgoing", row.Direction);
        Assert.Equal("查尔顿竞技", row.CounterpartyClub);
        Assert.Equal(terms, row.FeeSummary);
        var amountOnly = TransferOfferRules.ClassifyTransferActivityRow(stage, ["租借", stage], terms, [], false);
        Assert.Equal(row.Status, amountOnly.Status);
        Assert.StartsWith("WorkPermit", row.Status);
        Assert.False(row.MustRespond);
        Assert.Empty(row.AvailableActions);
    }

    [Fact]
    public void CardReadsTheUpperLineEvenForAnUnseenSubtitleAndRefusesMissingNames()
    {
        var card = TransferOfferRules.ReadPlayerCard([("等待审核", 30f), ("Player", 10f), ("Player", 10f)]);
        Assert.Equal(("Player", "等待审核"), card!.Value);
        Assert.Null(TransferOfferRules.ReadPlayerCard([("等待审核", 30f)]));
        Assert.Null(TransferOfferRules.ReadPlayerCard([("工作证", 30f)]));
        Assert.Null(TransferOfferRules.ReadPlayerCard([("合同", 10f), ("工作证", 30f)]));
        Assert.Null(TransferOfferRules.ReadPlayerCard([("First", 10f), ("Second", 10f), ("工作证", 30f)]));
        Assert.Null(TransferOfferRules.ReadPlayerCard([("A", 10f), ("B", 10f)]));
    }

    [Fact]
    public void OfferIndexNeedsTheFullNameOnThatCard()
    {
        Assert.True(TransferOfferRules.MatchesIndexedPlayer("路易斯·曼萨内特", "路易斯·曼萨内特"));
        Assert.False(TransferOfferRules.MatchesIndexedPlayer("路易斯·曼萨内特", "曼萨内特"));
        Assert.False(TransferOfferRules.MatchesIndexedPlayer("路易斯·曼萨内特", "工作证"));
        Assert.False(TransferOfferRules.MatchesIndexedPlayer("工作证", "工作证"));
        Assert.False(TransferOfferRules.MatchesIndexedPlayer("Player", null));
        Assert.False(TransferOfferRules.MatchesIndexedPlayer(null, null));
    }

    [Fact]
    public void AnotherBidForTheSamePlayerKeepsItsOwnStatus()
    {
        var other = TransferOfferRules.ClassifyTransferActivityRow("工作证", ["租借", "开出报价"],
            "开出报价 €82.5万 (€150万)", ["accept", "reject", "stall"], true);
        Assert.Equal("Incoming", other.Direction);
        Assert.True(other.MustRespond);
        Assert.DoesNotContain("WorkPermit", other.Status);
        Assert.Contains("reject", other.AvailableActions);
        var loan = TransferOfferRules.ClassifyTransferActivityRow("工作证", ["工作证", "€5万"], null, ["reject"], false);
        Assert.StartsWith("WorkPermit", loan.Status);
        Assert.Equal(new[] { "withdraw" }, loan.AvailableActions);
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

    [Theory]
    [InlineData("accept")]
    [InlineData("negotiate")]
    [InlineData("stall")]
    public void RowResponseBeatsAnOutgoingPlayerHeaderAndOfferMadeSubtitle(string response)
    {
        var result = TransferOfferRules.ClassifyTransferActivityRow(
            "开出报价", ["下次出售纯利润20%", "转会", "开出报价"], "开出报价 €3900万 (€5900万)",
            [response, "reject"], true, clubCell: ["利物浦", "转会"]);
        Assert.Equal("reject", TransferOfferRules.SharedButtonOperation([response, "reject"]));
        Assert.Equal("利物浦", result.CounterpartyClub);
        Assert.Equal("Incoming", result.Direction);
        Assert.True(result.MustRespond);
        Assert.Contains(response, result.AvailableActions);
        Assert.Contains("reject", result.AvailableActions);
        Assert.DoesNotContain("withdraw", result.AvailableActions);
        Assert.DoesNotContain("awaiting reply", result.Status);
    }

    [Fact]
    public void ClauseAndPlaceholdersAreNotClubsAndAnEmptyClubCellIsRespected()
    {
        string[] row = ["-", "下次出售纯利润20%", "拜耳04", "转会"];
        var outgoing = TransferOfferRules.ClassifyTransferActivityRow(
            "开出报价", row, "开出报价 €1500万", ["reject"], true);
        Assert.Equal("withdraw", TransferOfferRules.SharedButtonOperation(["reject"]));
        Assert.Equal("拜耳04", outgoing.CounterpartyClub);
        Assert.Equal(new[] { "withdraw" }, outgoing.AvailableActions);
        Assert.False(outgoing.MustRespond);
        var pending = TransferOfferRules.ClassifyTransferActivityRow(
            "合同", row, "合同 €3900万", [], true, clubCell: []);
        Assert.Empty(pending.CounterpartyClub);
        Assert.StartsWith("ContractOffered", pending.Status);
        Assert.False(pending.MustRespond);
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
