using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class StaffNegotiationTests
{
    [Fact]
    public void StaffReportSelectsTheNegotiatorEvenWhenABudgetAdviserAlsoSpeaks()
    {
        const string target = "埃里克·阿贝热尔";
        const string adviser = "雅各布·斯布拉瓦提";
        Assert.Equal(target, StaffNegotiationRules.ReportedSpeaker([target, adviser], [target]));
        Assert.Equal(target, StaffNegotiationRules.ReportedSpeaker([adviser, target], [target]));
        Assert.Equal(target, StaffNegotiationRules.ReportedSpeaker([target], [target, target]));
        Assert.Null(StaffNegotiationRules.ReportedSpeaker([adviser], [target]));
        Assert.Null(StaffNegotiationRules.ReportedSpeaker([target], [target, adviser]));
        Assert.Null(StaffNegotiationRules.ReportedSpeaker([target], []));
        Assert.Null(StaffNegotiationRules.ReportedSpeaker(["阿贝热尔"], [target]));
    }

    private static readonly ContractNegotiationSnapshot Terms = new()
    {
        IsActive = true, Stage = "Terms", StaffId = 2000123456, StaffName = "安东·林森",
        StaffRole = "招募分析师", AvailableActions = ["推荐条款", "取消协商"]
    };

    [Fact]
    public void APartialOrAmbiguousRosterCannotDisproveAnAppointment()
    {
        var roster = new StaffOverviewSnapshot { StaffSourceCount = 41 };
        for (int i = 1; i <= 40; i++)
            roster.CurrentStaff.Add(new StaffMemberSnapshot { StaffId = i, Name = $"Staff {i}", Role = "Coach" });
        Assert.False(roster.StaffComplete);
        roster.CurrentStaff.Add(new StaffMemberSnapshot { StaffId = Terms.StaffId!.Value, Name = Terms.StaffName!, Role = Terms.StaffRole! });
        Assert.True(roster.StaffComplete);
        roster.CurrentStaff[40] = roster.CurrentStaff[0];
        Assert.False(roster.StaffComplete);
        Assert.False(new StaffOverviewSnapshot().StaffComplete);
    }

    [Fact]
    public void DurationCannotBeInferredFromAnEndDateOrAmbiguousChoices()
    {
        string[] choices = ["2 年 (2029年3月 - 2031年6月)", "3 years (2029-2032)"];
        Assert.Equal(-1, StaffNegotiationRules.LengthIndex(choices, 1));
        Assert.Equal(0, StaffNegotiationRules.LengthIndex(choices, 2));
        Assert.Equal(1, StaffNegotiationRules.LengthIndex(choices, 3));
        Assert.Equal(-1, StaffNegotiationRules.LengthIndex(["2 年", "2年"], 2));
    }

    [Theory]
    [InlineData("退出会谈", "保持联系", ContractNegotiationStage.Started)]
    [InlineData("退出会谈", "我无法接受，我会尽快做出决定。", ContractNegotiationStage.BrokenDown)]
    [InlineData("退出会谈", "我目前并没有兴趣和你的俱乐部进行合同谈判。", ContractNegotiationStage.BrokenDown)]
    [InlineData("Exit Talks", "I am not interested in entering contract negotiations.", ContractNegotiationStage.BrokenDown)]
    [InlineData("退出会谈", "我会尽快做出决定。", ContractNegotiationStage.Submitted)]
    [InlineData("退出会谈", null, ContractNegotiationStage.Started)]
    [InlineData("调整预算", "保持联系", ContractNegotiationStage.Started)]
    [InlineData("推荐条款", "我无法接受上一份报价。", ContractNegotiationStage.Terms)]
    [InlineData("Confirm Terms", "Looks good.", ContractNegotiationStage.ReadyToFinalize)]
    public void ExitAloneDoesNotConfirmAnOffer(string action, string? comment, ContractNegotiationStage expected)
    {
        Assert.Equal(expected, StaffNegotiationRules.Stage([action, "调整预算"], comment));
    }

    [Fact]
    public void TargetRequiresStaffPanelWithVerifiedIdAndFullName()
    {
        Assert.True(StaffNegotiationRules.Matches(Terms, 2000123456, "安东·林森"));
        Assert.False(StaffNegotiationRules.Matches(Terms, 2000123456, "林森"));
        Assert.False(StaffNegotiationRules.Matches(Terms, 2000123457, Terms.StaffName));
        Assert.False(StaffNegotiationRules.Matches(Terms with { IsActive = false }, 2000123456, Terms.StaffName));
        var player = Terms with { StaffId = null, StaffName = null, PlayerName = Terms.StaffName!, PlayerId = Terms.StaffId };
        Assert.False(StaffNegotiationRules.Matches(player, 2000123456, Terms.StaffName));
    }

    [Fact]
    public void NoOfferToAnotherPersonOrRoleAndNoImplicitConfirmation()
    {
        bool Allows(ContractNegotiationSnapshot panel, string operation) =>
            StaffNegotiationRules.CanAct(panel, operation, 2000123456, Terms.StaffName, Terms.StaffRole);
        Assert.True(Allows(Terms, "submit_offer"));
        Assert.False(Allows(Terms with { StaffId = 7 }, "submit_offer"));
        Assert.False(Allows(Terms with { StaffRole = "首席招募分析师" }, "submit_offer"));
        Assert.False(Allows(Terms with { AvailableActions = [] }, "submit_offer"));
        Assert.False(Allows(Terms, "finalize"));
        var agreed = Terms with { Stage = "ReadyToFinalize", AvailableActions = ["确认协议"] };
        Assert.True(Allows(agreed, "finalize"));
        Assert.False(Allows(agreed, "submit_offer"));
        var submitted = Terms with { Stage = "Submitted", AvailableActions = ["退出会谈"] };
        Assert.True(Allows(submitted, "walk_away"));
        Assert.False(Allows(submitted with { AvailableActions = ["取消协商"] }, "walk_away"));
        Assert.False(Allows(agreed with { Stage = "Submitted" }, "finalize"));
        Assert.True(Allows(Terms with { Stage = "BrokenDown", StaffRole = null, AvailableActions = ["退出会谈"] }, "walk_away"));
    }

    [Fact]
    public void OnlyTheStageObservedForThisOperationIsVerified()
    {
        var ready = Terms with { Stage = "ReadyToFinalize" };
        var sent = Terms with { Stage = "Submitted", SubmittedToGame = true };
        Assert.Equal(VerificationStatus.Applied, StaffNegotiationRules.Outcome("hire", Terms, Terms.StaffRole));
        Assert.Equal(VerificationStatus.Applied, StaffNegotiationRules.Outcome("renew", Terms, null));
        Assert.Equal(VerificationStatus.Rejected, StaffNegotiationRules.Outcome("hire", Terms with { Stage = "BrokenDown" }, null));
        Assert.Equal(VerificationStatus.Unverified, StaffNegotiationRules.Outcome("hire", new(), null));
        Assert.Equal(VerificationStatus.Unverified, StaffNegotiationRules.Outcome("hire", sent, null));
        Assert.Equal(VerificationStatus.Unverified, StaffNegotiationRules.Outcome("submit_offer", Terms, Terms.StaffRole));
        Assert.Equal(VerificationStatus.Unverified, StaffNegotiationRules.Outcome("submit_offer", ready, "分析师"));
        Assert.Equal(VerificationStatus.Applied, StaffNegotiationRules.Outcome("submit_offer", ready, Terms.StaffRole));
        Assert.Equal(VerificationStatus.Unverified, StaffNegotiationRules.Outcome("finalize", ready, Terms.StaffRole));
        Assert.Equal(VerificationStatus.Unverified, StaffNegotiationRules.Outcome("finalize", sent with { SubmittedToGame = false }, Terms.StaffRole));
        Assert.Equal(VerificationStatus.Applied, StaffNegotiationRules.Outcome("finalize", sent, Terms.StaffRole));
    }
}
