using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>
/// Pure rules for FM27 opponent intelligence: recent-form decoding, inbox report matching and classification,
/// and missing-data notes. No game runtime dependency, so it is fully unit testable.
/// </summary>
public static class OpponentIntelRules
{
    private static readonly string[] OppositionReportMarkers =
    [
        "对手报告", "对手分析", "Opposition Report", "Next Opposition", "Next Opponent"
    ];

    private static readonly string[] ScoutReportMarkers =
    [
        "球探报告", "Scout Report", "Scouting Report"
    ];

    private static readonly string[] MatchPreviewMarkers =
    [
        "迎战", "赛前分析", "Match Preview", " vs ", " v "
    ];

    private static readonly string[] OwnAdviceMarkers =
    [
        "队伍选择建议", "Team Selection Advice", "Selection Advice"
    ];

    /// <summary>Maps a single FM27 recent-form code (or already decoded letter) to W/D/L.</summary>
    public static string? DecodeRecentFormCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var raw = code.Trim();
        if (raw.Contains("System.Collections", StringComparison.OrdinalIgnoreCase)) return null;
        return raw switch
        {
            "3" => "W",
            "1" or "2" => "D",
            "0" => "L",
            "W" or "w" => "W",
            "D" or "d" => "D",
            "L" or "l" => "L",
            "胜" => "W",
            "平" => "D",
            "负" => "L",
            _ => null
        };
    }

    /// <summary>Decodes a sequence of FM27 recent-form codes into a space-separated W D L string.</summary>
    public static string? DecodeRecentFormCodes(IEnumerable<string>? codes)
    {
        if (codes is null) return null;
        var decoded = new List<string>();
        foreach (var code in codes)
        {
            var letter = DecodeRecentFormCode(code);
            if (letter is not null) decoded.Add(letter);
        }

        return decoded.Count == 0 ? null : string.Join(" ", decoded);
    }

    /// <summary>
    /// Decodes a raw recent-form string: space/comma separated codes, a bracketed list body, or FM27's broken
    /// generic-list ToString output (which is filtered out instead of leaking a type name).
    /// </summary>
    public static string? DecodeRecentFormString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = raw.Trim();
        if (text.Contains("System.Collections", StringComparison.OrdinalIgnoreCase)) return null;

        var tokens = text
            .Replace("[", " ", StringComparison.Ordinal)
            .Replace("]", " ", StringComparison.Ordinal)
            .Replace(",", " ", StringComparison.Ordinal)
            .Replace(";", " ", StringComparison.Ordinal)
            .Replace("\"", " ", StringComparison.Ordinal)
            .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        return DecodeRecentFormCodes(tokens);
    }

    /// <summary>True when an inbox subject is an opposition/scout report or match preview for this opponent.</summary>
    public static bool IsOpponentInboxMessage(string? subject, string? opponentName)
    {
        if (string.IsNullOrWhiteSpace(subject)) return false;
        var text = subject.Trim();
        if (OwnAdviceMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase))) return false;

        var mentionsOpponent = !string.IsNullOrWhiteSpace(opponentName) &&
                               text.Contains(opponentName.Trim(), StringComparison.OrdinalIgnoreCase);

        if (OppositionReportMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase))) return true;
        if (ScoutReportMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            return mentionsOpponent || string.IsNullOrWhiteSpace(opponentName);
        if (MatchPreviewMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            return mentionsOpponent;

        return false;
    }

    /// <summary>Classifies an inbox subject as opposition_report, scout_report, match_preview or other.</summary>
    public static string ClassifyInboxReportType(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject)) return "other";
        var text = subject.Trim();
        if (OppositionReportMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase))) return "opposition_report";
        if (ScoutReportMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase))) return "scout_report";
        if (MatchPreviewMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase))) return "match_preview";
        return "other";
    }

    /// <summary>Sort priority for report types (lower is more valuable).</summary>
    public static int InboxReportTypePriority(string? reportType) => reportType switch
    {
        "opposition_report" => 0,
        "scout_report" => 1,
        "match_preview" => 2,
        _ => 3
    };

    /// <summary>Rebuilds the genuinely missing items for a draft opponent snapshot.</summary>
    public static List<string> BuildMissingDataNotes(
        OpponentIntelSnapshot draft,
        bool duringMatch,
        bool includeReportPage,
        bool includeInboxReports)
    {
        var notes = new List<string>();
        if (draft is null) return notes;

        if (draft.IsFriendly)
        {
            notes.Add("本场为友谊赛，FM27 无正式赛前球探对手报告（无球阵型与具体逼抢指令未提供）。");
        }
        else if (duringMatch)
        {
            notes.Add("比赛进行中，未读取对手报告页面与收件箱报告。");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(draft.InPossessionFormation))
            {
                notes.Add("对手常用阵型暂未读回，可打开对手报告页面补充。");
            }

            var pageRead = draft.ReportPageRead || draft.AnalystTiles.Count > 0 || draft.SquadNews.Count > 0;
            var inboxRead = draft.InboxReportsRead || draft.InboxReports.Count > 0;

            if (string.IsNullOrWhiteSpace(draft.OutOfPossessionFormation) && !pageRead && !inboxRead)
            {
                var skipped = new List<string>();
                if (!includeReportPage) skipped.Add("include_report_page=false");
                if (!includeInboxReports) skipped.Add("include_inbox_reports=false");
                notes.Add(skipped.Count > 0
                    ? "对手细分无球阵型与具体逼抢倾向未读取（" + string.Join(", ", skipped) + "）。"
                    : "对手细分无球阵型与具体逼抢倾向需打开对手报告/赛前简报补充。");
            }
        }

        return notes;
    }
}
