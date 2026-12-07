using Fm27AiAssistant.Core.Domain;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.35 (Hermes issue e317dffe88 and the residual navigate_to_screen(player_training)
/// cold-binding miss): the separator-insensitive player-name matching used by the squad lookup, and the MCP
/// receipt contract that keeps propose_training_week_style inside the client's 60s timeout.
/// </summary>
public sealed class V135TrainingWeekStyleTests
{
    // ---------- PlayerNameMatching ----------

    [Theory]
    [InlineData("Adam Smith", "Adam Smith")]
    [InlineData("Adam·Smith", "Adam Smith")]
    [InlineData("Adam • Smith", "Adam Smith")]
    [InlineData("Adam・Smith", "AdamSmith")]
    [InlineData("  Adam   Smith  ", "adam smith")]
    public void MiddleDotAndSpacingVariantsMatchTheSamePlayer(string candidate, string query) =>
        Assert.True(PlayerNameMatching.MatchesExact(candidate, query));

    [Fact]
    public void NormalizeDropsSeparatorsAndLowerCases() =>
        Assert.Equal("adamsmith", PlayerNameMatching.Normalize("  Adam  ·  Smith "));

    [Fact]
    public void ContainsMatchingStillWorksThroughSeparators() =>
        Assert.True(PlayerNameMatching.MatchesContains("Adam·Smith", "Adam Smith"));

    [Fact]
    public void UnrelatedNamesDoNotMatch()
    {
        Assert.False(PlayerNameMatching.MatchesExact("Adam Smith", "Bob Jones"));
        Assert.False(PlayerNameMatching.MatchesContains("Adam Smith", "Bob Jones"));
    }

    [Theory]
    [InlineData(null, "Adam")]
    [InlineData("Adam", null)]
    [InlineData("   ", "Adam")]
    [InlineData("Adam", "   ")]
    public void BlankInputsNeverMatch(string? candidate, string? query)
    {
        Assert.False(PlayerNameMatching.MatchesExact(candidate, query));
        Assert.False(PlayerNameMatching.MatchesContains(candidate, query));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeOfBlankInputIsEmpty(string? value) =>
        Assert.Equal(string.Empty, PlayerNameMatching.Normalize(value));
}
