using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V123AcceptanceTests
{
    [Theory]
    [InlineData("-", null, null, true, false)]
    [InlineData("", null, null, true, false)]
    [InlineData("3", 3, null, false, false)]
    [InlineData(" 12 ", 12, null, false, false)]
    [InlineData("1. 康斯坦丁·海德", 1, "康斯坦丁·海德", false, true)]
    [InlineData("42.  迪约瓦西奥·泽夫克", 42, "迪约瓦西奥·泽夫克", false, true)]
    [InlineData("abc", null, null, true, false)]
    [InlineData("0", null, null, true, false)]
    public void ShirtNumberChoiceParserReadsNoneFreeAndTakenLabels(
        string text, int? number, string? owner, bool isNone, bool isTaken)
    {
        var choice = ShirtNumberChoiceParser.Parse(text, disabled: isTaken);
        Assert.Equal(number, choice.Number);
        Assert.Equal(owner, choice.Owner);
        Assert.Equal(isNone, choice.IsNone);
        Assert.Equal(isTaken, choice.IsTaken);
    }

    [Fact]
    public void FreeChoiceRequiresAnEnabledBareNumber()
    {
        Assert.True(ShirtNumberChoiceParser.Parse("7").IsFree);
        Assert.False(ShirtNumberChoiceParser.Parse("7", disabled: true).IsFree);
        Assert.False(ShirtNumberChoiceParser.Parse("7. Someone").IsFree);
        Assert.False(ShirtNumberChoiceParser.Parse("-").IsFree);
    }

    [Fact]
    public void AvailabilitySeparatesFreeAndTakenNumbersAndFindsTheOwner()
    {
        var availability = ShirtNumberAvailabilityBuilder.Build(new[]
        {
            ShirtNumberChoiceParser.Parse("-"),
            ShirtNumberChoiceParser.Parse("1. 康斯坦丁·海德", disabled: true),
            ShirtNumberChoiceParser.Parse("2. 尤利安·艾茨贝格", disabled: true),
            ShirtNumberChoiceParser.Parse("3"),
            ShirtNumberChoiceParser.Parse("4")
        });

        Assert.Equal(new[] { 3, 4 }, availability.FreeNumbers);
        Assert.Equal(2, availability.TakenBy.Count);
        Assert.Equal(1, availability.NumberFor("康斯坦丁·海德"));
        Assert.Equal(2, availability.NumberFor(" 尤利安·艾茨贝格 "));
        Assert.Null(availability.NumberFor("未知球员"));
        Assert.Null(availability.NumberFor(null));
        Assert.True(availability.TryGetOwner(1, out var owner));
        Assert.Equal("康斯坦丁·海德", owner);
        Assert.False(availability.TryGetOwner(3, out _));
    }

    [Fact]
    public void ANumberListedBothFreeAndTakenIsTaken()
    {
        var availability = ShirtNumberAvailabilityBuilder.Build(new[]
        {
            ShirtNumberChoiceParser.Parse("5"),
            ShirtNumberChoiceParser.Parse("5. 某人", disabled: true)
        });

        Assert.Empty(availability.FreeNumbers);
        Assert.Equal("某人", availability.TakenBy[5]);
    }

    [Fact]
    public void EmptyChoicesProduceNoNumbers()
    {
        var availability = ShirtNumberAvailabilityBuilder.Build(null);
        Assert.Empty(availability.FreeNumbers);
        Assert.Empty(availability.TakenBy);
    }
}
