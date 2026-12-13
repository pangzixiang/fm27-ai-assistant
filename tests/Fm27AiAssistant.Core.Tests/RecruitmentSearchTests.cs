using System.Text.Json;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public class RecruitmentSearchTests
{
    [Theory]
    [InlineData("后卫/翼卫 (左)", "D/WB L", true)]
    [InlineData("后卫/翼卫/中场/前腰 (左)", "WB L", true)]
    [InlineData("后卫/翼卫/中场 (右), 前腰 (右左中)", "翼卫 (右)", true)]
    [InlineData("后卫 (右左中), 翼卫 (右)", "后卫 (右)", true)]
    [InlineData("后卫 (右左), 翼卫 (左)", "WBR", false)]
    [InlineData("后卫 (右左), 翼卫 (左)", "WBL", true)]
    [InlineData("后卫 (右), 翼卫 (右左), 中场 (右)", "DL", false)]
    [InlineData("后卫 (右), 翼卫 (右左), 中场 (右)", "左翼卫", true)]
    [InlineData("后卫 (右中), 翼卫 (右), 后腰", "DC", true)]
    [InlineData("后卫 (右中), 翼卫 (右), 后腰", "WBL", false)]
    [InlineData("后卫 (右)", "WBR", false)]
    [InlineData("前腰 (左), 中场 (中)", "前腰", false)]
    [InlineData("中场/前腰 (中)", "AMC", true)]
    [InlineData("中场 (中), 前腰 (右左)", "边锋", true)]
    [InlineData("前腰 (右左), 前锋 (中)", "ST", true)]
    [InlineData("D/WB (RL), DM", "右翼卫", true)]
    [InlineData("D (RC), WB (L)", "WBR", false)]
    [InlineData("D (R), WB (L)", "wb l", true)]
    [InlineData("WBR", "翼卫（右）", true)]
    [InlineData("Winger (Left)", "边锋", true)]
    [InlineData("Wing-Back (Right)", "WBR", true)]
    [InlineData("Wing-Back (Right)", "边锋", false)]
    [InlineData("门将", "Goalkeeper", true)]
    [InlineData("门将", "ST", false)]
    [InlineData("后卫 (左)", null, true)]
    [InlineData("未知", "DC", false)]
    public void PositionAndSideMustMatchWithinOneGroup(string display, string? request, bool match) =>
        Assert.Equal(match, RecruitmentSearchRules.MatchesPosition(display, request));

    [Theory]
    [InlineData("D/WB L", 72)]
    [InlineData("WB L", 64)]
    [InlineData("翼卫 (右)", 32)]
    [InlineData("后卫 (右)", 4)]
    [InlineData("后卫 (右左), 翼卫 (左)", 76)]
    [InlineData("WBR", 32)]
    [InlineData("ST", 16384)]
    [InlineData("未知", 0)]
    public void NativePositionCodes(string query, int mask) =>
        Assert.Equal((ulong)mask, RecruitmentSearchRules.PositionMask(query));

    [Fact]
    public void EmptyPageDoesNotEndTheSearchAndLimitDoesNotSkipLaterMatches()
    {
        var rows = new List<PlayerSearchResultEntry>();
        PlayerSearchResultEntry? Read(int i) => i < 180 ? null : new()
        {
            PlayerId = i == 182 ? 181 : i, Age = i == 180 ? 33 : 22
        };
        bool Matches(PlayerSearchResultEntry row) => row.Age <= 27;
        var a = RecruitmentSearchRules.Scan(715, 0, 2, Read, Matches, rows);
        Assert.Empty(rows);
        Assert.Equal(180, a.Scanned);
        Assert.Equal(180, a.NextOffset);
        var b = RecruitmentSearchRules.Scan(715, a.NextOffset.GetValueOrDefault(), 2, Read, Matches, rows);
        Assert.Equal(4, b.Scanned);
        Assert.Equal(184, b.NextOffset);
        Assert.Equal(new[] { 181, 183 }, rows.Where(Matches).Select(r => r.PlayerId).Distinct());
        rows.Clear();
        var c = RecruitmentSearchRules.Scan(185, b.NextOffset.GetValueOrDefault(), 2, Read, Matches, rows);
        Assert.Null(c.NextOffset);
        Assert.Equal(184, Assert.Single(rows).PlayerId);
        var d = RecruitmentSearchRules.Scan(185, int.MaxValue, 2, Read, Matches, rows);
        Assert.Null(d.NextOffset);
        Assert.Equal(0, d.Scanned);
    }

    [Fact]
    public void PlayerPageOffsetAndStatusSurviveProjection()
    {
        var (name, args) = GameToolCatalog.ValidateCall("search_database",
            JsonSerializer.SerializeToElement(new { entity = "players", position = "WBR", offset = 180, transfer_listed = true }));
        Assert.Equal("search_players", name);
        Assert.Equal(180, args.GetProperty("offset").GetInt32());
        Assert.Equal("WBR", args.GetProperty("position").GetString());
        Assert.True(args.GetProperty("transfer_listed").GetBoolean());
    }

    [Theory]
    [InlineData("""{"entity":"staff","offset":180}""")]
    [InlineData("""{"query":"Player","offset":1}""")]
    [InlineData("""{"offset":-1}""")]
    [InlineData("""{"min_age":30,"max_age":25}""")]
    public void RefusesUnsupportedOrInvalidFilters(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("search_database", doc.RootElement));
    }
}
