using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V128TransferOfferTests
{
    [Fact]
    public void HistoricalNonRequiredInboxNoticesAreNotActionableOffers()
    {
        // Regression for Hermes issue 26d5ee3b5b: completed transfer/loan inbox notices (mustRespond=false,
        // availableActions=[]) must not short-circuit Transfer Activity navigation.
        var snapshot = new TransferOffersSnapshot
        {
            Offers =
            [
                new TransferOfferEntry
                {
                    OfferId = "474702",
                    InboxMessageId = "474702",
                    PlayerName = "格鲁施维茨以租借的方式加盟梅乌瑟威茨",
                    Status = "Pending",
                    MustRespond = false,
                    AvailableActions = []
                },
                new TransferOfferEntry
                {
                    OfferId = "475324",
                    InboxMessageId = "475324",
                    PlayerName = "奥萨琴科完成了到柏林赫塔的转会",
                    Status = "Pending",
                    MustRespond = false,
                    AvailableActions = []
                }
            ]
        };

        Assert.False(TransferOfferRules.HasActionableOffer(snapshot));
        Assert.False(TransferOfferRules.HasMustRespondInboxOffer(snapshot.Offers));
    }

    [Fact]
    public void MustRespondInboxOfferAndActionableActivityOfferAreRecognized()
    {
        var inboxRequired = new TransferOfferEntry
        {
            OfferId = "228361",
            InboxMessageId = "228361",
            PlayerName = "埃施收到多份报价",
            Status = "MustRespond",
            MustRespond = true
        };
        var activityOffer = new TransferOfferEntry
        {
            OfferId = TransferOfferRules.BuildTransferActivityOfferId(1, 0),
            PlayerName = "亨利·沙菲尔",
            CounterpartyClub = "达姆施塔特",
            Status = "开出报价",
            MustRespond = true,
            AvailableActions = ["accept", "reject", "stall"]
        };

        Assert.True(TransferOfferRules.HasMustRespondInboxOffer([inboxRequired]));
        Assert.True(TransferOfferRules.HasActionableOffer(new TransferOffersSnapshot { Offers = [inboxRequired] }));
        Assert.False(TransferOfferRules.HasMustRespondInboxOffer([activityOffer]));
        Assert.True(TransferOfferRules.HasActionableOffer(new TransferOffersSnapshot { Offers = [activityOffer] }));
    }

    [Theory]
    [InlineData("ta:p0:r0", true, 0, 0)]
    [InlineData("ta:p3:r1", true, 3, 1)]
    [InlineData("TA:P12:R4", true, 12, 4)]
    [InlineData("474702", false, -1, -1)]
    [InlineData("ui-offer-0", false, -1, -1)]
    [InlineData("ta:p-1:r0", false, -1, -1)]
    [InlineData("ta:p1:r", false, -1, -1)]
    [InlineData("", false, -1, -1)]
    public void TransferActivityOfferIdParsesSafely(string offerId, bool expectedOk, int expectedPlayer, int expectedRow)
    {
        var ok = TransferOfferRules.TryParseTransferActivityOfferId(offerId, out var p, out var r);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(expectedPlayer, p);
            Assert.Equal(expectedRow, r);
        }
    }

    [Fact]
    public void OrderOffersForDisplayPlacesActionableOffersBeforeHistoricalRows()
    {
        var rejected = new TransferOfferEntry
        {
            OfferId = "ta:p0:r0",
            PlayerName = "莱昂·格鲁施维茨",
            Status = "合同被拒",
            MustRespond = false,
            AvailableActions = []
        };
        var actionable = new TransferOfferEntry
        {
            OfferId = "ta:p1:r0",
            PlayerName = "亨利·沙菲尔",
            Status = "开出报价",
            MustRespond = true,
            AvailableActions = ["accept", "reject", "stall"]
        };

        var ordered = TransferOfferRules.OrderOffersForDisplay([rejected, actionable]);
        Assert.Equal("ta:p1:r0", ordered[0].OfferId);
        Assert.Equal("ta:p0:r0", ordered[1].OfferId);
    }

    [Fact]
    public void PlayerNameMatchingHandlesExactAndSubstringMatches()
    {
        Assert.True(TransferOfferRules.MatchesPlayerName("亨利·沙菲尔", "亨利·沙菲尔"));
        Assert.True(TransferOfferRules.MatchesPlayerName("亨利·沙菲尔", "沙菲尔"));
        Assert.True(TransferOfferRules.MatchesPlayerName("盐贝健人", "盐贝"));
        Assert.False(TransferOfferRules.MatchesPlayerName("莱昂·格鲁施维茨", "盐贝健人"));
        Assert.False(TransferOfferRules.MatchesPlayerName("亨利·沙菲尔", ""));
    }
}
