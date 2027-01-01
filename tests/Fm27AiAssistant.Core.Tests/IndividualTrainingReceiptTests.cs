using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class IndividualTrainingReceiptTests
{
    private const int Choquet = 2002107537;
    private const int Jankovic = 2002093718;
    private static ActionStep Clear(string part = "focus") => new()
    {
        Kind = AssistantActionKind.ClearIndividualTraining, TargetPlayerId = Choquet,
        Parameters = new() { ["part"] = part }
    };

    private static IndividualTrainingRecord Plan(string focus) => new()
    {
        PlayerId = Choquet, PositionRoleFocus = "前腰 (中)- 场上位置 / OOP: 中锋",
        InPossessionRole = "前腰 (中)- 场上位置", OutOfPossessionRole = "中锋",
        AdditionalFocus = focus, IntensityCode = 1, Intensity = "普通强度", IsIntensityAutomatic = true
    };

    [Fact]
    public void RecycledTrainingCardsUseDistinctPersonBindingsWithinAndAcrossSaves()
    {
        var path = IndividualTrainingRules.MenuOwnerPath(3, 17);
        Assert.Equal(path, IndividualTrainingRules.MenuOwnerPath(3, 17));
        Assert.NotEqual(path, IndividualTrainingRules.MenuOwnerPath(3, 18));
        Assert.NotEqual(path, IndividualTrainingRules.MenuOwnerPath(4, 17));
    }

    [Fact]
    public void MenuOwnerSurvivesMissingTransientCardId()
    {
        const string player = "2002091179";
        Assert.Equal(2002091179, IndividualTrainingRules.ResolveMenuOwner(
            [(17, player, null), (17, player, "")]));
        Assert.Equal(2002091179, IndividualTrainingRules.ResolveMenuOwner(
            [(null, player, null), (17, player, player)]));
        Assert.Equal(2002091179, IndividualTrainingRules.ResolveMenuOwner([(null, player, null)]));
    }

    [Fact]
    public void MissingOrContradictoryTrainingOwnersCannotBeInferredFromAnotherControl()
    {
        const string player = "2002091179";
        Assert.Null(IndividualTrainingRules.ResolveMenuOwner([]));
        Assert.Null(IndividualTrainingRules.ResolveMenuOwner([(17, null, player)]));
        Assert.Null(IndividualTrainingRules.ResolveMenuOwner([(17, "0", null)]));
        Assert.Null(IndividualTrainingRules.ResolveMenuOwner([(17, "unknown", null)]));
        Assert.Null(IndividualTrainingRules.ResolveMenuOwner([(17, player, Choquet.ToString())]));
        Assert.Null(IndividualTrainingRules.ResolveMenuOwner([(17, player, null), (17, null, null)]));
        Assert.Null(IndividualTrainingRules.ResolveMenuOwner([(17, player, null), (18, player, null)]));
        Assert.Null(IndividualTrainingRules.ResolveMenuOwner([(17, player, null), (null, Choquet.ToString(), null)]));
    }

    [Fact]
    public void OtherPlayersMenuIsNotEvidenceThatTheNoneChoiceIsMissing()
    {
        Assert.False(IndividualTrainingRules.HasSingleTargetMenu(Choquet, [Jankovic]));
        Assert.False(IndividualTrainingRules.HasSingleTargetMenu(Choquet, [null]));
        Assert.False(IndividualTrainingRules.HasSingleTargetMenu(Choquet, [Choquet, Choquet]));
        Assert.False(IndividualTrainingRules.HasSingleTargetMenu(null, [null]));
        Assert.True(IndividualTrainingRules.HasSingleTargetMenu(Choquet, [Jankovic, Choquet]));

        var rejected = IndividualTrainingRules.Unsubmitted(Clear(), "控球", Jankovic, false, "choices=25");
        Assert.False(rejected.Submitted);
        Assert.Equal(VerificationStatus.Rejected, rejected.ObservedStatus);
        Assert.Equal("trainingTargetNotBound", rejected.Verification);
        Assert.Equal("get_training", rejected.NextAction);
        Assert.Equal(Choquet, rejected.Evidence!.Value.GetProperty("requestedPlayerId").GetInt32());
        Assert.Equal(Jankovic, rejected.Evidence.Value.GetProperty("boundPlayerId").GetInt32());
        Assert.DoesNotContain("没有可选", rejected.Message);
        Assert.Null(rejected.ReadbackAfter);
    }

    [Fact]
    public void UnavailableOptionIsDistinctFromAnUnboundMenu()
    {
        var set = Clear() with { Kind = AssistantActionKind.ApplyIndividualTraining,
            Parameters = new() { ["additionalFocus"] = "护球" } };
        var rejected = IndividualTrainingRules.Unsubmitted(set, "无", Choquet, true, "choices=25");
        Assert.False(rejected.Submitted);
        Assert.Equal(VerificationStatus.Rejected, rejected.ObservedStatus);
        Assert.Equal("trainingChoiceUnavailable", rejected.Verification);
        Assert.Equal("get_training", rejected.NextAction);
        Assert.Contains("护球", rejected.Message);
    }

    [Theory]
    [InlineData("无", true)]
    [InlineData(" None ", true)]
    [InlineData("", false)]
    [InlineData("-", false)]
    [InlineData("—", false)]
    [InlineData("无球跑动", false)]
    [InlineData("暂无数据", false)]
    [InlineData("None of these", false)]
    public void RequireExplicitClearedField(string focus, bool clear)
    {
        Assert.Equal(clear, IndividualTrainingRules.IsExplicitClearLabel(focus));
        Assert.Equal(clear, IndividualTrainingRules.MatchesStep(Clear(), Plan(focus)));
    }

    [Fact]
    public void CompletedWriteAlreadyConfiguredAndLaterReadbackAreDistinct()
    {
        var step = Clear();
        var result = IndividualTrainingRules.Verify(step, Plan("无"), "控球", true, Choquet);
        Assert.True(result.Submitted);
        Assert.False(result.AlreadyConfigured);
        Assert.Equal(VerificationStatus.Applied, result.ObservedStatus);
        Assert.Equal("控球", result.ReadbackBefore);
        Assert.Equal("无", result.ReadbackAfter);
        Assert.Equal("focus", result.Evidence!.Value.GetProperty("part").GetString());
        Assert.Equal("individual_clear", result.Evidence.Value.GetProperty("operation").GetString());
        Assert.Equal(Choquet, result.Evidence.Value.GetProperty("observedPlayerId").GetInt32());
        var existing = IndividualTrainingRules.Verify(step, Plan("无"), "无", false);
        Assert.True(existing.AlreadyConfigured);
        Assert.False(existing.Submitted);
        Assert.Equal(VerificationStatus.Applied, existing.ObservedStatus);
        var readback = IndividualTrainingRules.Verify(step, Plan("无"), null, false, readOnly: true);
        Assert.Null(readback.AlreadyConfigured);
        Assert.False(readback.Submitted);
        Assert.Equal(VerificationStatus.Applied, readback.ObservedStatus);
    }

    [Fact]
    public void WrongPlayerMissingFieldAndDelayedReadbackDoNotVerifyAWrite()
    {
        foreach (var plan in new[] { null, Plan("无") with { PlayerId = Jankovic }, Plan(""), Plan("控球") })
        {
            var unknown = IndividualTrainingRules.Verify(Clear(), plan, "控球", true, Choquet);
            Assert.True(unknown.Submitted);
            Assert.Equal(VerificationStatus.Unverified, unknown.ObservedStatus);
            Assert.Equal("get_training", unknown.NextAction);
            Assert.False(unknown.AlreadyConfigured);
        }
        Assert.Equal(VerificationStatus.Unverified,
            IndividualTrainingRules.Verify(Clear(), Plan("无"), "控球", true, Jankovic).ObservedStatus);
    }

    [Fact]
    public void FocusRolesAndIntensityAreIndependent()
    {
        var plan = Plan("控球") with { OutOfPossessionRole = "无", InPossessionRole = "中锋" };
        Assert.True(IndividualTrainingRules.MatchesStep(Clear("oop"), plan));
        Assert.True(IndividualTrainingRules.MatchesStep(Clear("intensity"), plan));
        Assert.False(IndividualTrainingRules.MatchesStep(Clear("intensity"), plan with { IsIntensityAutomatic = null }));
        Assert.False(IndividualTrainingRules.MatchesStep(Clear("role"), plan));
        Assert.False(IndividualTrainingRules.MatchesStep(Clear("position"), plan));
        Assert.False(IndividualTrainingRules.MatchesStep(Clear("focus"), plan));
        Assert.False(IndividualTrainingRules.MatchesStep(Clear("unknown"), Plan("无")));
        Assert.False(IndividualTrainingRules.MatchesStep(Clear("oop"), plan with { OutOfPossessionRole = "" }));
        Assert.True(IndividualTrainingRules.MatchesStep(Clear("focus"), Plan("无")));
    }

    [Fact]
    public void SetRequiresAnExactValueOnTheRightField()
    {
        var set = Clear() with { Kind = AssistantActionKind.ApplyIndividualTraining,
            Parameters = new() { ["additionalFocus"] = "控球" } };
        Assert.True(IndividualTrainingRules.MatchesStep(set, Plan("控球")));
        Assert.False(IndividualTrainingRules.MatchesStep(set, Plan("控球训练")));
        var oop = set with { Parameters = new() { ["part"] = "oop", ["value"] = "中锋" } };
        Assert.True(IndividualTrainingRules.MatchesStep(oop, Plan("无")));
        Assert.False(IndividualTrainingRules.MatchesStep(oop,
            new IndividualTrainingRecord { PlayerId = Choquet, PositionRoleFocus = "中锋" }));
    }
}
