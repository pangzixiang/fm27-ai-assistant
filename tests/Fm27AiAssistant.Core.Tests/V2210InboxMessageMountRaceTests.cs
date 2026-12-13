using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V2210InboxMessageMountRaceTests
{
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
