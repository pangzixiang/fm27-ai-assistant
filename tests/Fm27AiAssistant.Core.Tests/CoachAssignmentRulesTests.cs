using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class CoachAssignmentRulesTests
{
    private const string Open = "OpenSubtabEventContext";

    [Theory]
    [InlineData(" 教练分配 ", Open, true)]
    [InlineData("coach ASSIGNMENTS", Open, true)]
    [InlineData("自动教练分配", Open, false)]
    [InlineData("Coach Assignments (U18)", Open, false)]
    [InlineData("教练分配", "OpenPrimaryTabEventContext", false)]
    [InlineData("教练分配", Open + ",EventFmxAssistantAssignCoaches", false)]
    [InlineData("教练分配", "", false)]
    public void OnlyTheDedicatedNavigationButtonMatches(string label, string events, bool expected) =>
        Assert.Equal(expected, CoachAssignmentRules.IsSubtab(label, events));

    private static CoachAssignmentsSnapshot Page()
    {
        string[] keys = ["att_tact", "att_tech", "def_tact", "def_tech", "poss_tact", "poss_tech", "gk", "fitness", "set_pieces"];
        return new()
        {
            IsPageOpen = true,
            Areas = keys.Select(k => new CoachAreaSummarySnapshot { Key = k, WorkloadCode = 0 }).ToList(),
            Coaches = [new() { Name = "Alex", Areas = keys.Select(k => new CoachAssignmentCellSnapshot { AreaKey = k }).ToList() }]
        };
    }

    [Fact]
    public void ACompleteUnassignedGridIsReadyEvenWithZeroStars()
    {
        var page = Page();
        Assert.True(CoachAssignmentRules.IsReady(page));
        Assert.False(CoachAssignmentRules.IsReady(page with { IsPageOpen = false }));
        Assert.False(CoachAssignmentRules.IsReady(page with { Error = "Loading" }));
        Assert.False(CoachAssignmentRules.IsReady(page with { Coaches = [] }));
        Assert.False(CoachAssignmentRules.IsReady(page with { Coaches = [page.Coaches[0] with { Name = " " }] }));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    public void EveryAreaNeedsAWorkload(int? code)
    {
        var page = Page();
        page.Areas[^1] = page.Areas[^1] with { WorkloadCode = code };
        Assert.False(CoachAssignmentRules.IsReady(page));
    }

    [Theory]
    [InlineData("gk")]
    [InlineData("unknown")]
    public void DuplicateOrUnknownKeysFailEvenWhenSummaryAndCellsAgree(string key)
    {
        var page = Page();
        page.Areas[0] = page.Areas[0] with { Key = key };
        page.Coaches[0].Areas[0] = new() { AreaKey = key };
        Assert.False(CoachAssignmentRules.IsReady(page));
    }

    [Fact]
    public void ACompleteFirstCoachDoesNotHideAPartialOrDuplicateSecondRow()
    {
        var page = Page();
        var cells = page.Coaches[0].Areas.Skip(1).ToList();
        page.Coaches.Add(new() { Name = "Sam", Areas = cells });
        Assert.False(CoachAssignmentRules.IsReady(page));
        cells.Add(cells[0]);
        Assert.False(CoachAssignmentRules.IsReady(page));
    }
}
