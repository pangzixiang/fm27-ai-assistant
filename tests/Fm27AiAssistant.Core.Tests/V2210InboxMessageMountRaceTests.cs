using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V2210InboxMessageMountRaceTests
{
    [Theory]
    [InlineData("立即出售")]
    [InlineData(" Sell Now ")]
    [InlineData("sell immediately")]
    [InlineData("转会: 立即出售")]
    public void OptionalEarlySaleRetainsTheNewsAndOtherResponses(string action)
    {
        var original = new InboxMessageDetailSnapshot
        {
            Found = true, MessageId = "42", Subject = "蓝队准备签入球员",
            Body = "转会将在7月1日进行。 待回应信息 立即出售", MustRespond = false,
            Actions = [new() { ActionId = action, Label = action }, new() { ActionId = "查看报价" }],
            Note = "Existing note."
        };
        var detail = InboxMessageReadRules.ForAutomation(original);
        Assert.True(original.Actions[0].IsEnabled);
        Assert.Equal(original.Body, detail.Body);
        Assert.Equal(original.MessageId, detail.MessageId);
        Assert.False(detail.MustRespond);
        Assert.Equal(original.Actions[0] with { IsEnabled = false }, detail.Actions[0]);
        Assert.StartsWith(original.Note, detail.Note);
        Assert.Contains("Sell Now", detail.Note);
        Assert.Null(InboxMessageReadRules.ResolveEnabledAction(original, action));
        Assert.Null(InboxMessageReadRules.ResolveEnabledAction(detail, "立即出售"));
        Assert.Equal("查看报价", InboxMessageReadRules.ResolveEnabledAction(detail, "查看报价"));
    }

    [Theory]
    [InlineData("拒绝立即出售")]
    [InlineData("Sell now for 100")]
    [InlineData("查看报价")]
    [InlineData("同意")]
    public void OtherResponsesStillUseTheOriginalControl(string label)
    {
        var detail = new InboxMessageDetailSnapshot
        {
            Found = true, Subject = "立即出售", Actions = [new() { ActionId = label }]
        };
        Assert.Same(detail, InboxMessageReadRules.ForAutomation(detail));
        Assert.Equal(label, InboxMessageReadRules.ResolveEnabledAction(detail, label));
    }

    [Theory]
    [InlineData("消息", true)]
    [InlineData("消息 18", true)]
    [InlineData("消息 9+", true)]
    [InlineData("Messages 9+", true)]
    [InlineData("Inbox 99+", true)]
    [InlineData("消息 +", false)]
    [InlineData("消息 +9", false)]
    [InlineData("消息 0+", false)]
    [InlineData("消息 9++", false)]
    [InlineData("消息 9+ 设置", false)]
    [InlineData("消息设置 9+", false)]
    [InlineData("任务 9+", false)]
    [InlineData("Messages 0", true)]
    [InlineData("Inbox 3", true)]
    [InlineData("消息设置", false)]
    [InlineData("Inbox Tasks", false)]
    [InlineData("未读 2", false)]
    public void RecognizesOnlyMessageTabsWithOptionalCount(string label, bool expected) =>
        Assert.Equal(expected, InboxMessageReadRules.IsMessagesTab(label));

    [Fact]
    public void PortalTabAloneMustOpenAndWaitForMessages()
    {
        Assert.True(InboxMessageReadRules.ShouldOpenMessages(false, false, false, 0));
        Assert.False(InboxMessageReadRules.ShouldOpenMessages(false, true, false, 4));
        Assert.True(InboxMessageReadRules.ShouldOpenMessages(false, true, false, 5));
        Assert.False(InboxMessageReadRules.ShouldOpenMessages(false, true, true, 6));
        Assert.False(InboxMessageReadRules.ShouldOpenMessages(true, false, false, 0));
        Assert.False(InboxMessageReadRules.ShouldOpenMessages(true, true, false, 6));
    }

    [Fact]
    public void VirtualizedInboxVisitsBothEndsOnlyOnSecondAttempt()
    {
        var polls = Enumerable.Range(0, InboxMessageReadRules.MaxPollsPerAttempt);
        Assert.All(polls, i => Assert.Null(InboxMessageReadRules.InboxScrollPosition(0, i)));
        var positions = polls.Select(i => InboxMessageReadRules.InboxScrollPosition(1, i)).OfType<float>().ToArray();
        Assert.Equal(0f, positions.First());
        Assert.Equal(1f, positions.Last());
        Assert.Equal(positions.OrderBy(x => x).Distinct(), positions);
        Assert.Null(InboxMessageReadRules.InboxScrollPosition(1, InboxMessageReadRules.MaxPollsPerAttempt - 2));
        Assert.False(InboxMessageReadRules.ShouldClickInboxRow(true, false, 4, false));
        Assert.False(InboxMessageReadRules.ShouldClickInboxRow(false, false, 4, true));
    }

    [Fact]
    public void MissingIdRequiresALoadedPopulatedInboxAndNoMatchingBinding()
    {
        const string id = "1676740";
        Assert.True(InboxMessageReadRules.IsMissingFromLoadedList(id, true, false, ["1676746", "1678720"]));
        Assert.False(InboxMessageReadRules.IsMissingFromLoadedList(id, false, false, ["1676746"]));
        Assert.False(InboxMessageReadRules.IsMissingFromLoadedList(id, true, true, ["1676746"]));
        Assert.False(InboxMessageReadRules.IsMissingFromLoadedList(id, true, false, []));
        Assert.False(InboxMessageReadRules.IsMissingFromLoadedList(id, true, false, ["1676746", id]));
        Assert.False(InboxMessageReadRules.IsMissingFromLoadedList(id, true, false, ["1676746", "path"]));
        Assert.False(InboxMessageReadRules.IsMissingFromLoadedList("invalid", true, false, ["1676746"]));
        Assert.True(InboxMessageReadRules.IsMissingFromLoadedList(id, true, false,
            ["1676746", "PortalScreen.StoriesList.NewsItem", "Messages.SenderArea.NewsItem"]));
        Assert.False(InboxMessageReadRules.IsMissingFromLoadedList(id, true, false, ["PortalScreen.StoriesList.NewsItem"]));
    }

    [Fact]
    public void DelegateOrPartialLabelCannotStandInForTheSelectedResponse()
    {
        var detail = new InboxMessageDetailSnapshot
        {
            Found = true, Actions = [new() { ActionId = "委派给托尼", IsEnabled = true },
                new() { ActionId = "拒绝所有报价", IsEnabled = true }, new() { ActionId = "拒绝", IsEnabled = false },
                new() { ActionId = "报价: 同意", IsEnabled = true }]
        };
        Assert.Null(InboxMessageReadRules.ResolveEnabledAction(detail, "拒绝"));
        Assert.Null(InboxMessageReadRules.ResolveEnabledAction(detail, "委派"));
        Assert.Equal("报价: 同意", InboxMessageReadRules.ResolveEnabledAction(detail, "同意"));
        detail.Actions.Add(new() { ActionId = "另一份报价: 同意", IsEnabled = true });
        Assert.Null(InboxMessageReadRules.ResolveEnabledAction(detail, "同意"));
        Assert.Equal("报价: 同意", InboxMessageReadRules.ResolveEnabledAction(detail, "报价: 同意"));
        Assert.Null(InboxMessageReadRules.ResolveEnabledAction(detail with { Found = false }, "报价: 同意"));
    }

    [Fact]
    public void PressReceiptSuppressesGhostWithoutConcealingPendingInvites()
    {
        const string subject = "赛后新闻发布会即将开始";
        Assert.True(InboxMessageReadRules.CompletedPress(subject, false, "已回应  你亲自出席了新闻发布会。 委派给助教"));
        Assert.False(InboxMessageReadRules.CompletedPress(subject, false, "待回应信息 出席新闻发布会 委派给助教"));
        Assert.False(InboxMessageReadRules.IsUnread(subject, false, true, true));
        Assert.False(InboxMessageReadRules.IsUnread(subject, null, false, false));
        Assert.True(InboxMessageReadRules.IsUnread(subject, null, true, false));
        Assert.True(InboxMessageReadRules.IsUnread(subject, false, false, false));
        Assert.True(InboxMessageReadRules.IsUnread("球员受伤", null, false, false));
    }

    [Fact]
    public void OnlyOneVerifiedPendingTeamMeetingActionCanOpenTheConversation()
    {
        const string label = "与球队探讨夺冠机会";
        var button = new InboxActionOption { ActionId = label, Label = label };
        var detail = new InboxMessageDetailSnapshot
        {
            MessageId = "1626569", Subject = "召开球队会议", Found = true,
            Body = "建议召开球队会议，激励球队。下场比赛预览。待回应信息 " + label
        };
        Assert.False(InboxMessageReadRules.IsReadyToReturn(detail, 1, false));
        Assert.Null(InboxMessageReadRules.MeetingAction(detail));
        detail = detail with { Actions = [button] };
        Assert.True(InboxMessageReadRules.IsReadyToReturn(detail, 2, false));
        Assert.Equal(label, InboxMessageReadRules.MeetingAction(detail));
        Assert.Null(InboxMessageReadRules.MeetingAction(detail with { MessageId = "page.NewsItem" }));
        Assert.Null(InboxMessageReadRules.MeetingAction(detail with { Body = "已回应" }));
        Assert.Null(InboxMessageReadRules.MeetingAction(detail with { Subject = "召开董事会会议" }));
        Assert.Null(InboxMessageReadRules.MeetingAction(detail with { Actions = [button, button] }));
        Assert.Null(InboxMessageReadRules.MeetingAction(detail with { Actions = [button with { IsDestructive = true }] }));
        Assert.Null(InboxMessageReadRules.MeetingAction(detail with { Actions = [button with { IsEnabled = false }] }));
    }

    private static InboxMessageDetailSnapshot MakePressConferenceInvite(bool withActions, string? body = null) =>
        new()
        {
            Found = true,
            MessageId = "789884",
            Subject = "赛后新闻发布会即将开始",
            Body = body ?? (withActions
                ? "罗宾·基利恩 赛后新闻发布会即将开始 17:22 德国足球甲级联赛刚刚结束的这场比赛由门兴格拉德巴赫与汉诺威96联手奉献..."
                : "赛后新闻发布会即将开始 17:22"),
            MustRespond = true,
            Actions = withActions
                ? new List<InboxActionOption>
                {
                    new() { ActionId = "委派给简·莫瑞兹·利希特", Label = "委派给简·莫瑞兹·利希特", IsEnabled = true },
                    new() { ActionId = "派遣助教", Label = "派遣助教", IsEnabled = true },
                    new() { ActionId = "出席新闻发布会", Label = "出席新闻发布会", IsEnabled = true }
                }
                : new List<InboxActionOption>()
        };

    [Fact]
    public void AlreadySelectedMessageIsNotReClickedSoActionButtonsAreNotTornDown()
    {
        // Exact repro of issue 77b7848d93: re-clicking NewsItemButton on an already-selected
        // press conference invite fires SetNewsActionDataOnPanelEventContext and destroys the 3 buttons.
        Assert.False(InboxMessageReadRules.ShouldClickInboxRow(
            alreadySelectedInHandler: true,
            currentlyFoundWithReadyContent: false,
            poll: 0,
            clickedOnAttempt: false));

        Assert.False(InboxMessageReadRules.ShouldClickInboxRow(
            alreadySelectedInHandler: false,
            currentlyFoundWithReadyContent: true,
            poll: 0,
            clickedOnAttempt: false));

        Assert.True(InboxMessageReadRules.ShouldClickInboxRow(
            alreadySelectedInHandler: false,
            currentlyFoundWithReadyContent: false,
            poll: 0,
            clickedOnAttempt: false));
    }

    [Fact]
    public void MustRespondMessageKeepsPollingPastPoll5UntilEnabledButtonsMount()
    {
        var headerOnly = MakePressConferenceInvite(withActions: false);

        // Old code returned early at poll >= 5 (750ms) with actions=[]; new code waits up to MaxPollsPerAttempt (3s).
        Assert.Equal(InboxReadPollDecision.ContinuePolling,
            InboxMessageReadRules.DecideAfterPoll(attempt: 1, poll: 5, clickedOnAttempt: true, clickedThisPoll: false, headerOnly));
        Assert.Equal(InboxReadPollDecision.ContinuePolling,
            InboxMessageReadRules.DecideAfterPoll(attempt: 1, poll: 12, clickedOnAttempt: true, clickedThisPoll: false, headerOnly));
        Assert.Equal(InboxReadPollDecision.ReturnNow,
            InboxMessageReadRules.DecideAfterPoll(attempt: 1, poll: InboxMessageReadRules.MaxPollsPerAttempt - 1, clickedOnAttempt: true, clickedThisPoll: false, headerOnly));
    }

    [Fact]
    public void MustRespondMessageReturnsImmediatelyOnceButtonsMountButNeverOnSameFrameAsClick()
    {
        var withButtons = MakePressConferenceInvite(withActions: true);

        // Never return the pre-teardown same-frame snapshot right after clicking NewsItemButton
        Assert.Equal(InboxReadPollDecision.ContinuePolling,
            InboxMessageReadRules.DecideAfterPoll(attempt: 0, poll: 0, clickedOnAttempt: true, clickedThisPoll: true, withButtons));

        // Already mounted without clicking returns immediately on poll 0
        Assert.Equal(InboxReadPollDecision.ReturnNow,
            InboxMessageReadRules.DecideAfterPoll(attempt: 0, poll: 0, clickedOnAttempt: false, clickedThisPoll: false, withButtons));

        // Mounted on a later poll after click returns immediately
        Assert.Equal(InboxReadPollDecision.ReturnNow,
            InboxMessageReadRules.DecideAfterPoll(attempt: 1, poll: 6, clickedOnAttempt: true, clickedThisPoll: false, withButtons));
    }

    [Fact]
    public void Attempt0HeaderOnlyMustRespondDoesNotBlockAttempt1InboxNavigation()
    {
        var headerOnly = MakePressConferenceInvite(withActions: false);
        var withButtons = MakePressConferenceInvite(withActions: true);

        Assert.False(InboxMessageReadRules.ShouldStopAfterAttempt(attempt: 0, headerOnly));
        Assert.True(InboxMessageReadRules.ShouldStopAfterAttempt(attempt: 0, withButtons));
        Assert.True(InboxMessageReadRules.ShouldStopAfterAttempt(attempt: 1, headerOnly));
    }

    [Fact]
    public void NonMustRespondMessageWaitsBrieflyForBodyBeyondHeaderThenReturns()
    {
        var headerOnly = new InboxMessageDetailSnapshot
        {
            Found = true,
            MessageId = "789885",
            Subject = "体能测试",
            Body = "体能测试 12:24",
            MustRespond = false
        };
        var fullBody = headerOnly with { Body = "罗恩·罗洛夫 体能测试 12:24 以下球员今天接受了队医体能评估并获准恢复全面训练。" };

        Assert.False(InboxMessageReadRules.IsReadyToReturn(headerOnly, poll: 1, clickedThisPoll: false));
        Assert.True(InboxMessageReadRules.IsReadyToReturn(headerOnly, poll: InboxMessageReadRules.NonMustRespondMinPollsForBody, clickedThisPoll: false));
        Assert.True(InboxMessageReadRules.IsReadyToReturn(fullBody, poll: 0, clickedThisPoll: false));
    }
}
