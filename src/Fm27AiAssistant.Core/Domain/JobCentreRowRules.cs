using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure row-parsing and status-classification rules for FM27's Job Centre / Job Security table.
/// Supports both the compact 5-column layout and the widescreen 7/8-column layout
/// (Manager | Club | League | Reputation | Nation | Rank | Job Status | Finances) without hardcoding column index 4.
/// </summary>
public sealed record ParsedJobCentreRow(
    string Manager,
    string Club,
    string League,
    string Reputation,
    string Nation,
    string Rank,
    string Status,
    string Finances,
    string RawRow)
{
    public bool IsApplicationPending =>
        Status.Contains("申请", StringComparison.OrdinalIgnoreCase) ||
        Status.Contains("Applied", StringComparison.OrdinalIgnoreCase) ||
        Status.Contains("Pending", StringComparison.OrdinalIgnoreCase);

    public bool IsVacant =>
        !IsApplicationPending &&
        (string.Equals(Manager, "-", StringComparison.Ordinal) ||
         Status == "空缺" ||
         Status.Contains("可用", StringComparison.OrdinalIgnoreCase) ||
         Status.Contains("Available", StringComparison.OrdinalIgnoreCase) ||
         Status.Contains("Vacant", StringComparison.OrdinalIgnoreCase));

    public string FormatRole() =>
        IsApplicationPending
            ? (string.Equals(Manager, "-", StringComparison.Ordinal) ? "Vacant (Applied)" : $"Manager: {Manager} (Applied)")
            : (IsVacant ? "Vacant" : $"Manager: {Manager}");

    public string FormatLeagueOrStatus()
    {
        var parts = new List<string>(6);
        if (!string.IsNullOrWhiteSpace(League)) parts.Add(League);
        if (!string.IsNullOrWhiteSpace(Nation)) parts.Add(Nation);
        if (!string.IsNullOrWhiteSpace(Rank)) parts.Add($"#{Rank}");
        if (!string.IsNullOrWhiteSpace(Reputation)) parts.Add(Reputation);
        if (!string.IsNullOrWhiteSpace(Status)) parts.Add(Status);
        if (!string.IsNullOrWhiteSpace(Finances)) parts.Add($"财政:{Finances}");
        return string.Join(" · ", parts);
    }
}

public static class JobCentreRowRules
{
    private static readonly string[] HeaderTokens =
    [
        "当前主帅", "球队", "俱乐部评分", "工作稳定性", "Manager", "Club", "Job Status", "Security"
    ];

    private static readonly string[] ExactJobStatuses =
    [
        "空缺", "可用的", "可用", "工作申请中", "申请中", "已申请",
        "极不稳", "非常不稳", "很不稳", "岌岌可危", "不稳", "不稳定", "略微不稳", "不稳妥", "非常不稳妥", "极其不稳妥",
        "稳定", "稳固", "很稳定", "非常稳定", "非常稳固", "安全", "很安全", "非常安全", "不可动摇",
        "Available", "Vacant", "Applied", "Pending", "Under Review", "Application Submitted",
        "Very Insecure", "Precarious", "Insecure", "Stable", "Secure", "Very Secure", "Untouchable"
    ];

    private static readonly string[] SubstringJobStatuses =
    [
        "可用", "工作申请中", "申请中", "已申请", "不稳妥", "不稳", "岌岌可危", "稳定", "稳固", "安全",
        "Available", "Vacant", "Applied", "Pending", "Insecure", "Precarious", "Stable", "Secure", "Untouchable"
    ];

    public static bool MatchesDetailHeader(string? detailHeaderText, string? targetClub)
    {
        if (string.IsNullOrWhiteSpace(detailHeaderText) || string.IsNullOrWhiteSpace(targetClub))
            return false;
        var text = detailHeaderText.Trim();
        return new[] { "经理职位", "主教练职位", "Manager Job", "Head Coach Job" }
            .Any(suffix => text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                && string.Equals(text[..^suffix.Length].Trim(), targetClub.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    // FM27 puts club + competition in the same column. National teams may repeat their
    // name in the nation column, and use "-" for both manager and finances.
    public static bool TryReadColumns(IReadOnlyList<ScreenCell> cells, out ParsedJobCentreRow parsed)
    {
        parsed = null!;
        string Value(string key, int index = 0) => cells.FirstOrDefault(c => c.ColumnId == key)
            ?.Values.ElementAtOrDefault(index)?.Trim() ?? "";
        var team = Value("team");
        var manager = Value("manager");
        var status = Value("jobsecurity");
        if (team.Length == 0 || team == "-" || IsReputationCell(team) || manager.Length == 0 ||
            status.Length == 0 || team is "经理职位" or "主教练职位" or "Manager Job") return false;
        var league = Value("team", 1);
        var reputation = Value("rating");
        var nation = Value("nation");
        var rank = Value("position");
        var finances = Value("finances");
        var raw = string.Join(" | ", new[] { manager, team, league, reputation, nation, rank, status, finances });
        parsed = new(manager, team, league, reputation, nation, rank, status, finances, raw);
        return true;
    }

    public static bool IsJobStatusCell(string? cell)
    {
        if (string.IsNullOrWhiteSpace(cell)) return false;
        var trimmed = cell.Trim();
        if (trimmed.Length > 24) return false;
        foreach (var token in ExactJobStatuses)
            if (trimmed.Equals(token, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var token in SubstringJobStatuses)
            if (trimmed.Contains(token, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static readonly string[] ReputationTokens =
    [
        "享誉一方", "誉满大洲", "世界闻名", "小有名气", "鲜为人知", "全国知名", "洲际知名", "世界知名", "无名小卒", "声名鹊起",
        "Obscure", "Local", "Regional", "National", "Continental", "Worldwide"
    ];

    public static bool IsReputationCell(string? cell)
    {
        if (string.IsNullOrWhiteSpace(cell)) return false;
        var trimmed = cell.Trim();
        return ReputationTokens.Any(r => trimmed.Equals(r, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsHeaderRow(IReadOnlyList<string> cells)
    {
        if (cells.Count < 2) return true;
        return HeaderTokens.Any(h =>
            cells[0].Equals(h, StringComparison.OrdinalIgnoreCase) ||
            cells[1].Equals(h, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Parses one Job Centre / Job Security table row into structured fields.
    /// Scans left-to-right from index 3 so a job-status cell (e.g. "可用的") is always matched
    /// BEFORE a trailing finances cell that may also read "安全" or "不安全".
    /// </summary>
    public static bool TryParseRow(IReadOnlyList<string> cells, out ParsedJobCentreRow parsed)
    {
        parsed = null!;
        if (cells.Count < 5 || IsHeaderRow(cells)) return false;

        var statusIndex = -1;
        for (var i = 3; i < Math.Min(7, cells.Count); i++)
        {
            if (IsJobStatusCell(cells[i]))
            {
                statusIndex = i;
                break;
            }
        }
        if (statusIndex < 0) return false;

        var manager = cells[0].Trim();
        var club = cells[1].Trim();
        // When StreamedListView is mid-bind, Club/League text elements are still blank so Reputation shifts into index 1.
        if (string.IsNullOrWhiteSpace(club) || IsReputationCell(club) ||
            club is "经理职位" or "主教练职位" or "Manager Job") return false;

        var status = cells[statusIndex].Trim();
        var finances = statusIndex + 1 < cells.Count ? cells[statusIndex + 1].Trim() : string.Empty;
        string league = string.Empty, reputation = string.Empty, nation = string.Empty, rank = string.Empty;

        if (statusIndex >= 6)
        {
            // Widescreen 8-col layout: [Manager, Club, League, Reputation, Nation, Rank, Status, Finances?]
            league = cells[2].Trim();
            reputation = cells[3].Trim();
            nation = cells[4].Trim();
            rank = cells[5].Trim();
        }
        else if (statusIndex == 5)
        {
            // 7-col layout: either [Manager, Club+League, Reputation, Nation, Rank, Status, Finances?]
            // or [Manager, Club, League, Reputation, Nation, Status, Finances?]
            if (LooksLikeRank(cells[4]))
            {
                reputation = cells[2].Trim();
                nation = cells[3].Trim();
                rank = cells[4].Trim();
            }
            else
            {
                league = cells[2].Trim();
                reputation = cells[3].Trim();
                nation = cells[4].Trim();
            }
        }
        else
        {
            // Compact 5-col layout: [Manager, Club, League, Nation, Status, Finances?]
            league = cells[2].Trim();
            if (statusIndex >= 4) nation = cells[3].Trim();
        }

        var rawParts = cells.Take(Math.Min(cells.Count, statusIndex + 2)).Select(c => c.Trim()).Where(c => c.Length > 0);
        parsed = new ParsedJobCentreRow(manager, club, league, reputation, nation, rank, status, finances, string.Join(" | ", rawParts));
        return true;
    }

    private static bool LooksLikeRank(string? cell) =>
        !string.IsNullOrWhiteSpace(cell) &&
        int.TryParse(cell.Trim().TrimStart('#'), out var n) && n is >= 1 and <= 200;
}
