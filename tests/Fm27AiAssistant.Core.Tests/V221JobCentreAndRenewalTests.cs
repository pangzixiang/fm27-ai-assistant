using Fm27AiAssistant.Core.Domain;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V221JobCentreAndRenewalTests
{
    [Fact]
    public void TryParseRow_ParsesWidescreen8ColumnChineseVacanciesIncludingAsRomaAndLeverkusen()
    {
        var roma = new[] { "-", "AS罗马", "意甲联赛", "世界闻名", "意大利", "3", "可用的", "富裕" };
        Assert.True(JobCentreRowRules.TryParseRow(roma, out var parsedRoma));
        Assert.Equal("-", parsedRoma.Manager);
        Assert.Equal("AS罗马", parsedRoma.Club);
        Assert.Equal("意甲联赛", parsedRoma.League);
        Assert.Equal("世界闻名", parsedRoma.Reputation);
        Assert.Equal("意大利", parsedRoma.Nation);
        Assert.Equal("3", parsedRoma.Rank);
        Assert.Equal("可用的", parsedRoma.Status);
        Assert.Equal("富裕", parsedRoma.Finances);
        Assert.True(parsedRoma.IsVacant);
        Assert.Contains("AS罗马", parsedRoma.RawRow);
        Assert.Contains("#3", parsedRoma.FormatLeagueOrStatus());
        Assert.Contains("财政:富裕", parsedRoma.FormatLeagueOrStatus());

        var bayer = new[] { "-", "拜耳04勒沃库森", "德甲联赛", "誉满大洲", "德国", "6", "可用的", "富裕" };
        Assert.True(JobCentreRowRules.TryParseRow(bayer, out var parsedBayer));
        Assert.Equal("拜耳04勒沃库森", parsedBayer.Club);
        Assert.Equal("德甲联赛", parsedBayer.League);
        Assert.Equal("6", parsedBayer.Rank);
        Assert.Equal("可用的", parsedBayer.Status);
    }

    [Fact]
    public void TryParseRow_DoesNotConfuseTrailingFinancesSecureOrInsecureWithJobStatus()
    {
        // Genoa: Status="可用的", Finances="安全"
        var genoa = new[] { "-", "热那亚", "意甲联赛", "享誉一方", "意大利", "12", "可用的", "安全" };
        Assert.True(JobCentreRowRules.TryParseRow(genoa, out var parsedGenoa));
        Assert.Equal("可用的", parsedGenoa.Status);
        Assert.Equal("安全", parsedGenoa.Finances);
        Assert.True(parsedGenoa.IsVacant);

        // Entella: Status="可用的", Finances="不安全"
        var entella = new[] { "-", "恩特拉", "“BKT”意乙联赛", "享誉一方", "意大利", "11", "可用的", "不安全" };
        Assert.True(JobCentreRowRules.TryParseRow(entella, out var parsedEntella));
        Assert.Equal("可用的", parsedEntella.Status);
        Assert.Equal("不安全", parsedEntella.Finances);
    }

    [Fact]
    public void TryParseRow_ParsesCompact5ColumnAndEnglishLayouts()
    {
        var compact = new[] { "-", "Bournemouth", "Premier League", "England", "Available" };
        Assert.True(JobCentreRowRules.TryParseRow(compact, out var parsedCompact));
        Assert.Equal("Bournemouth", parsedCompact.Club);
        Assert.Equal("Premier League", parsedCompact.League);
        Assert.Equal("England", parsedCompact.Nation);
        Assert.Equal("Available", parsedCompact.Status);
        Assert.True(parsedCompact.IsVacant);

        var security = new[] { "John Doe", "Everton", "Premier League", "Continental", "England", "18", "Very Insecure", "Okay" };
        Assert.True(JobCentreRowRules.TryParseRow(security, out var parsedSecurity));
        Assert.Equal("John Doe", parsedSecurity.Manager);
        Assert.Equal("Everton", parsedSecurity.Club);
        Assert.Equal("Very Insecure", parsedSecurity.Status);
        Assert.Equal("Okay", parsedSecurity.Finances);
        Assert.False(parsedSecurity.IsVacant);
    }

    [Fact]
    public void TryParseRow_RejectsHeaderAndNonJobRows()
    {
        Assert.False(JobCentreRowRules.TryParseRow(new[] { "当前主帅", "球队", "俱乐部评分", "国家或地区", "排名", "工作稳定性", "财政" }, out _));
        Assert.False(JobCentreRowRules.TryParseRow(new[] { "Manager", "Club", "League", "Nation", "Job Status" }, out _));
        Assert.False(JobCentreRowRules.TryParseRow(new[] { "A", "B", "C", "D" }, out _));
        Assert.False(JobCentreRowRules.TryParseRow(new[] { "Player", "Hertha", "DC", "24", "€2900/wk" }, out _));
        // Mid-bind StreamedListView row where Club/League are still blank and Reputation shifted into index 1:
        Assert.False(JobCentreRowRules.TryParseRow(new[] { "-", "世界闻名", "3", "可用的", "富裕" }, out _));
        Assert.False(JobCentreRowRules.TryParseRow(new[] { "-", "享誉一方", "19", "可用的", "还好" }, out _));
        Assert.True(JobCentreRowRules.IsReputationCell("世界闻名"));
        Assert.False(JobCentreRowRules.IsReputationCell("AS罗马"));
    }
}
