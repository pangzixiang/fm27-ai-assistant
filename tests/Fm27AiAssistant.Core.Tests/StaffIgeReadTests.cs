using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public class StaffIgeReadTests
{
    private static StaffSearchResultEntry Coach(int id) => new() { StaffId = id, Name = "Fixture Coach" };

    [Fact]
    public void IdentityRequiresAnExactNameAndOnePositiveNumber()
    {
        var results = new[] { Coach(27), Coach(27), Coach(28) };
        Assert.Null(StaffIgeRead.Resolve(results, "Fixture Coach", null));
        Assert.Equal(27, StaffIgeRead.Resolve(results, " Fixture Coach ", 27)?.StaffId);
        Assert.Equal(28, StaffIgeRead.Resolve(results, "fixture coach", 28)?.StaffId);
        Assert.Null(StaffIgeRead.Resolve(results, "Coach", 27));
        Assert.Null(StaffIgeRead.Resolve(results, "Fixture Coach", 29));
        Assert.Null(StaffIgeRead.Resolve([Coach(0)], "Fixture Coach", null));
        Assert.Null(StaffIgeRead.Resolve([], "Fixture Coach", 27));
        Assert.Equal(27, StaffIgeRead.Resolve([Coach(27)], "Fixture Coach", null)?.StaffId);
    }

    [Theory]
    [InlineData("27", "Fixture Coach", 123, 123, true)]
    [InlineData("27", "Fixture Coach", 124, 123, false)]
    [InlineData("27", "Fixture Coach", null, 123, false)]
    [InlineData("27", "Fixture Coach", 0, 0, false)]
    [InlineData("28", "Fixture Coach", 123, 123, false)]
    [InlineData(null, "Fixture Coach", 123, 123, false)]
    [InlineData("27", "Other Coach", 123, 123, false)]
    public void MissingEditorNumberRequiresTheSamePersonAndVerifiedSearchRow(
        string? number, string name, int? current, int pinned, bool expected) =>
        Assert.Equal(expected, StaffIgeRead.MatchesReference(27, "Fixture Coach", number, name, current, pinned));

    private static IgePanelStateSnapshot Valid => new()
    {
        IsIgeAvailable = true, IsIgePanelOpen = true, TargetType = "staff", TargetId = 27,
        TargetTitle = "Fixture Coach", ActiveTabs = ["职员属性", "隐藏属性"],
        Fields = [new IgeFieldEntry { Label = "职业素养", CurrentValue = "15", Kind = "number" }]
    };

    [Theory]
    [InlineData("隐藏属性")]
    [InlineData("Hidden Attributes")]
    public void ActiveHiddenTabWithDataIsReadable(string label)
    {
        Assert.Null(StaffIgeRead.Failure(Valid with { ActiveTabs = [label] }, "Fixture Coach", 27));
    }

    [Fact]
    public void UnopenedAndUnlicensedAreDifferentFailures()
    {
        var failed = new IgePanelStateSnapshot { IsIgeAvailable = true, TargetType = "staff",
            Note = "FM27 did not open the requested IGE target." };
        Assert.Equal("ige_target_not_open", StaffIgeRead.Failure(failed, "Fixture Coach", 27));
        Assert.Equal("ige_unavailable", StaffIgeRead.Failure(failed with { IsIgeAvailable = false }, "Fixture Coach", 27));
    }

    [Fact]
    public void WrongOrMissingIdentityNeverReturnsAnotherPersonsFields()
    {
        foreach (var page in new[] { Valid with { TargetType = "player" }, Valid with { TargetTitle = "Fixture Coach II" },
                     Valid with { TargetId = 28 }, Valid with { TargetId = null }, Valid with { TargetTitle = "" } })
            Assert.Equal("ige_target_unverified", StaffIgeRead.Failure(page, "Fixture Coach", 27));
    }

    [Fact]
    public void EmptyAttributesAndAnInactiveTabAreNotReadable()
    {
        Assert.Equal("ige_hidden_tab_unavailable", StaffIgeRead.Failure(Valid with { ActiveTabs = ["关键属性"] }, null, 27));
        Assert.Equal("ige_hidden_fields_empty", StaffIgeRead.Failure(Valid with { Fields = [] }, null, 27));
        Assert.Equal("ige_hidden_fields_empty", StaffIgeRead.Failure(Valid with
            { Fields = [new IgeFieldEntry { Label = "职业素养", CurrentValue = " " }] }, null, 27));
    }
}
