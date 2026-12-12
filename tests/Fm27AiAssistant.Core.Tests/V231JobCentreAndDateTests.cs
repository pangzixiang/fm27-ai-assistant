using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V231JobCentreAndDateTests
{
    [Theory]
    [InlineData("阿森纳", "富裕")]
    [InlineData("铁路体育会", "还好")]
    [InlineData("瓦伦西亚", "安全")]
    [InlineData("苏格兰", "-")]
    public void Vacancy_is_independent_of_finances(string club, string finances)
    {
        var cells = new[] { "-", club, "联赛", "世界闻名", "英格兰", "20", "空缺", finances };
        Assert.True(JobCentreRowRules.TryParseRow(cells, out var result));
        Assert.True(result.IsVacant);
        Assert.Equal("空缺", result.Status);
        Assert.Equal(finances, result.Finances);
        cells[6] = "";
        Assert.False(JobCentreRowRules.TryParseRow(cells, out _));
    }

    [Fact]
    public void Use_column_ids_preserve_repeated_text_and_do_not_infer_occupancy_from_finances()
    {
        List<ScreenCell> cells = [
            new("finances", null, ["-"]), new("nation", null, ["英格兰"]),
            new("team", null, ["英格兰", "欧洲国家一级联赛"]), new("rating", null, ["世界闻名"]),
            new("position", null, ["3"]), new("manager", null, ["-"]), new("jobsecurity", null, ["空缺"])
        ];
        Assert.True(JobCentreRowRules.TryReadColumns(cells, out var row));
        Assert.Equal("- | 英格兰 | 欧洲国家一级联赛 | 世界闻名 | 英格兰 | 3 | 空缺 | -", row.RawRow);
        Assert.True(row.IsVacant);
        cells[6] = new("jobsecurity", null, ["工作申请中"]);
        Assert.True(JobCentreRowRules.TryReadColumns(cells, out row));
        Assert.False(row.IsVacant);
        Assert.True(row.IsApplicationPending);
        cells[5] = new("manager", null, ["Current Manager"]);
        cells[6] = new("jobsecurity", null, ["不稳妥"]);
        Assert.True(JobCentreRowRules.TryReadColumns(cells, out row));
        Assert.False(row.IsVacant);
        cells.RemoveAt(6);
        Assert.False(JobCentreRowRules.TryReadColumns(cells, out _));
    }

    [Fact]
    public void Detail_tile_is_not_a_job_and_substrings_cannot_select_another_club()
    {
        Assert.False(JobCentreRowRules.TryParseRow(["瓦伦西亚", "经理职位", "董事会", "声望", "安全"], out _));
        Assert.False(JobCentreRowRules.MatchesDetailHeader("阿森纳U21经理职位", "阿森纳"));
        Assert.False(JobCentreRowRules.MatchesDetailHeader("Real Madrid Manager Job", "Madrid"));
        Assert.True(JobCentreRowRules.MatchesDetailHeader("阿森纳经理职位", "阿森纳"));
    }

    [Theory]
    [InlineData(3, 7, 3)]
    [InlineData(7, 3, 3)]
    [InlineData(7, 7, 7)]
    [InlineData(0, 7, 0)]
    [InlineData(-1, 7, -1)]
    public void Limit_uses_earlier_calendar_boundary_and_requires_exact_settled_readback(int targetDays, int budget, int expected)
    {
        var start = new DateOnly(2032, 7, 12);
        var target = start.AddDays(targetDays);
        Assert.Equal(start.AddDays(expected), GameFlowRules.AdvanceDeadline(start, budget, target));
        Assert.True(GameFlowRules.ReachedExactDate(target, target, false));
        Assert.False(GameFlowRules.ReachedExactDate(target, target, true));
        Assert.False(GameFlowRules.ReachedExactDate(target.AddDays(1), target, false));
        Assert.False(GameFlowRules.ReachedExactDate(target.AddDays(-1), target, false));
    }

    [Fact]
    public void Calendar_limit_handles_leap_days_and_upper_boundary()
    {
        Assert.Equal(new DateOnly(2032, 2, 29), GameFlowRules.AdvanceDeadline(new DateOnly(2032, 2, 28), 1, null));
        Assert.Equal(DateOnly.MaxValue, GameFlowRules.AdvanceDeadline(DateOnly.MaxValue, 60, null));
    }
}
