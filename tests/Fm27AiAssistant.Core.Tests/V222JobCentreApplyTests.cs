using Fm27AiAssistant.Core.Domain;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V222JobCentreApplyTests
{
    [Fact]
    public void TryParseRow_RecognizesApplicationPendingAndInsecureChineseVariants()
    {
        var romaApplied = new[] { "-", "AS罗马", "意甲联赛", "世界闻名", "意大利", "3", "工作申请中", "富裕" };
        Assert.True(JobCentreRowRules.TryParseRow(romaApplied, out var parsedRoma));
        Assert.Equal("AS罗马", parsedRoma.Club);
        Assert.Equal("工作申请中", parsedRoma.Status);
        Assert.Equal("富裕", parsedRoma.Finances);
        Assert.True(parsedRoma.IsApplicationPending);
        Assert.False(parsedRoma.IsVacant);
        Assert.Equal("Vacant (Applied)", parsedRoma.FormatRole());

        // Atlético Mineiro: Status="工作申请中", Finances="不安全" -> must NOT confuse "不安全" for status!
        var mineiro = new[] { "-", "米内罗竞技", "巴甲联赛", "誉满大洲", "巴西", "20", "工作申请中", "不安全" };
        Assert.True(JobCentreRowRules.TryParseRow(mineiro, out var parsedMineiro));
        Assert.Equal("工作申请中", parsedMineiro.Status);
        Assert.Equal("不安全", parsedMineiro.Finances);
        Assert.True(parsedMineiro.IsApplicationPending);

        // Chelsea with Pep Guardiola: Status="不稳妥"
        var chelsea = new[] { "佩普·瓜迪奥拉", "切尔西", "英超联赛", "誉满大洲", "英格兰", "7", "不稳妥", "富裕" };
        Assert.True(JobCentreRowRules.TryParseRow(chelsea, out var parsedChelsea));
        Assert.Equal("切尔西", parsedChelsea.Club);
        Assert.Equal("不稳妥", parsedChelsea.Status);
        Assert.Equal("富裕", parsedChelsea.Finances);
        Assert.False(parsedChelsea.IsVacant);
        Assert.False(parsedChelsea.IsApplicationPending);
        Assert.Equal("Manager: 佩普·瓜迪奥拉", parsedChelsea.FormatRole());
    }

    [Fact]
    public void MatchesDetailHeader_VerifiesRightHandPanelMatchesSelectedClub()
    {
        Assert.True(JobCentreRowRules.MatchesDetailHeader("拜耳04勒沃库森经理职位", "拜耳04勒沃库森"));
        Assert.True(JobCentreRowRules.MatchesDetailHeader("AS罗马经理职位", "AS罗马"));
        Assert.True(JobCentreRowRules.MatchesDetailHeader("Bournemouth Manager Job", "Bournemouth"));
        Assert.False(JobCentreRowRules.MatchesDetailHeader("伯恩茅斯经理职位", "AS罗马"));
        Assert.False(JobCentreRowRules.MatchesDetailHeader(null, "AS罗马"));
    }
}
