using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public class CaptainChoiceTests
{
    [Theory]
    [InlineData("泰勒·莫顿")]
    [InlineData("泰勒·莫顿（前队长）")]
    [InlineData("莫顿")]
    public void ResolvesFormerCaptainWithoutChangingNativeIndex(string query)
    {
        const string label = "泰勒·莫顿（前队长） (Former Captain)";
        var candidate = new CaptainChoice(5, CaptainChoiceRules.Name(label), label, true);
        Assert.Equal("泰勒·莫顿", candidate.Name);
        Assert.Equal(candidate, CaptainChoiceRules.Find([candidate], query).Choice);
    }

    [Fact]
    public void RejectsDisabledAndAmbiguousChoices()
    {
        var disabled = new CaptainChoice(1, "A Smith", "A Smith", false);
        var enabled = new CaptainChoice(2, "B Smith", "B Smith", true);
        Assert.Null(CaptainChoiceRules.Find([disabled, enabled], "A Smith").Choice);
        Assert.Null(CaptainChoiceRules.Find([disabled, enabled], "Smith").Choice);
    }
}
