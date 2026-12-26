using Fm27AiAssistant.Core.Domain;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class InboxUnreadTests
{
    [Theory]
    [InlineData("1", true)]
    [InlineData("2119661", true)]
    [InlineData("9223372036854775807", true)]
    [InlineData("9223372036854775808", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("01", false)]
    [InlineData("+1", false)]
    [InlineData("-1", false)]
    [InlineData(" 1", false)]
    [InlineData("1 ", false)]
    [InlineData("1\n", false)]
    [InlineData("１", false)]
    [InlineData("Messages-Page6.SenderArea7.NewsItem", false)]
    [InlineData("PortalScreen.StoriesList.items1.2.NewsItem", false)]
    public void MessageIdsRequireCanonicalPositiveInt64(string? id, bool valid) =>
        Assert.Equal(valid, InboxMessageReadRules.IsMessageId(id));

    [Fact]
    public void FivePortalEntriesCanIncludeThreePendingMessages()
    {
        // Model the five-slot hold with the three IDs that Continue reported.
        (string? Id, bool? Read)[] rows =
        [
            ("1", true), ("2119661", false), ("2119662", false), ("2", true), ("2119663", false)
        ];
        Assert.Equal(3, InboxMessageReadRules.UnreadCount(3, 5, rows));
        Assert.Equal(5, InboxMessageReadRules.UnreadCount(0, 5, rows));
        Assert.Equal(5, InboxMessageReadRules.UnreadCount(null, 5, rows));
        Assert.Equal(7, InboxMessageReadRules.UnreadCount(7, 5, rows));
    }

    [Fact]
    public void TwoAlreadyReadPortalEntriesRequireAgreementBeforeReportingZero()
    {
        (string? Id, bool? Read)[] rows = [("2121331", true), ("2121330", true)];
        Assert.Equal(0, InboxMessageReadRules.UnreadCount(0, 2, rows));
        Assert.Equal(2, InboxMessageReadRules.UnreadCount(null, 2, rows));
        Assert.Equal(2, InboxMessageReadRules.UnreadCount(1, 2, rows));
        Assert.Equal(3, InboxMessageReadRules.UnreadCount(3, 2, rows));
    }

    [Fact]
    public void IncompleteOrAmbiguousRowsCannotClearPendingMail()
    {
        Assert.Equal(5, InboxMessageReadRules.UnreadCount(0, 5, []));
        Assert.Equal(2, InboxMessageReadRules.UnreadCount(0, 2, [("1", true)]));
        Assert.Equal(1, InboxMessageReadRules.UnreadCount(0, 1, [("1", true), ("2", true)]));
        Assert.Equal(2, InboxMessageReadRules.UnreadCount(0, 2, [("1", true), ("1", true)]));
        Assert.Equal(2, InboxMessageReadRules.UnreadCount(0, 2, [("1", true), (null, true)]));
        Assert.Equal(2, InboxMessageReadRules.UnreadCount(0, 2, [("1", true), ("02", true)]));
        Assert.Equal(2, InboxMessageReadRules.UnreadCount(0, 2, [("1", true), ("Tile.NewsItem", true)]));
        Assert.Equal(2, InboxMessageReadRules.UnreadCount(0, 2, [("1", true), ("2", null)]));
        Assert.Equal(4, InboxMessageReadRules.UnreadCount(4, 2, [("1", false), ("2", null)]));
    }

    [Fact]
    public void MissingPortalBindingDiffersFromAnObservedEmptyList()
    {
        Assert.Null(InboxMessageReadRules.UnreadCount(null, null, []));
        Assert.Null(InboxMessageReadRules.UnreadCount(0, null, []));
        Assert.Null(InboxMessageReadRules.UnreadCount(3, null, [("1", false)]));
        Assert.Equal(0, InboxMessageReadRules.UnreadCount(null, 0, []));
        Assert.Equal(0, InboxMessageReadRules.UnreadCount(0, 0, []));
        Assert.Equal(3, InboxMessageReadRules.UnreadCount(3, 0, []));
    }
}
