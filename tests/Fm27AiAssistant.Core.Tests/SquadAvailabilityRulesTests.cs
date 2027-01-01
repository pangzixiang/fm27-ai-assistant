using Fm27AiAssistant.Core.Domain;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class SquadAvailabilityRulesTests
{
    private const string Next = "阵容>可入选20岁以下...>下场U20比赛可用>45分钟";
    private const string Ongoing = "阵容>可入选20岁以下...>可参加U20的比赛>45分钟";
    private const string UntilFit = "阵容>可入选20岁以下...>可参加U20的比赛，直到达到一线队比赛要求>45分钟";
    private const string Other = "阵容>可入选18岁以下...>下场U18比赛可用>45分钟";

    private static readonly AvailabilityOption[] Menu =
    [
        new(Other, true, true), new(Ongoing, true, true), new(UntilFit, false, false),
        new(Next, true, false), new(Next.Replace("45", "90"), true, true)
    ];

    [Theory]
    [InlineData(null, AvailabilityDecision.List)]
    [InlineData(Next, AvailabilityDecision.Select)]
    [InlineData(UntilFit, AvailabilityDecision.Reject)]
    [InlineData(Ongoing, AvailabilityDecision.AlreadySelected)]
    [InlineData(Other, AvailabilityDecision.AlreadySelected)]
    [InlineData("阵容>转到20岁以下", AvailabilityDecision.Reject)]
    [InlineData("下场U20比赛可用>45分钟", AvailabilityDecision.Reject)]
    [InlineData("阵容>可入选20岁以下...>下场U20比赛可用>60分钟", AvailabilityDecision.Reject)]
    [InlineData("45分钟", AvailabilityDecision.Reject)]
    public void OnlyAnExactNativeChoiceCanBeSelected(string? path, AvailabilityDecision expected) =>
        Assert.Equal(expected, SquadAvailabilityRules.Decide(Menu, path));

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DuplicatePathNeverInvokesOrVerifies(bool enabled, bool selected) =>
        Assert.Equal(AvailabilityDecision.Reject, SquadAvailabilityRules.Decide(
            [..Menu, new(Next, enabled, selected)], Next));

    [Fact]
    public void SelectedOptionRemainsANoOpWhenDisabled() =>
        Assert.Equal(AvailabilityDecision.AlreadySelected,
            SquadAvailabilityRules.Decide([new(Next, false, true)], Next));
}
