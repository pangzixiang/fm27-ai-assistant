using System.Globalization;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Agent;

public static class ScoutReportReader
{
    // FM27 can put a prompt in ShortScoutRecommendation before a grade is available.
    private static readonly HashSet<string> MissingGrades = new(StringComparer.OrdinalIgnoreCase)
    {
        "-", "—", "?", "N/A", "Unknown", "未知", "暂无", "未考察", "需要考察", "需要球探考察",
        "需要球探报告", "尚未考察", "考察中", "Not scouted", "Needs scouting", "Scouting required",
        "Scout required", "Scout report required", "Requires scouting", "Needs to be scouted", "No scout report"
    };

    internal static string? AvailableGrade(string? recommendation)
    {
        var grade = recommendation?.Trim();
        return string.IsNullOrEmpty(grade) || MissingGrades.Contains(grade) ? null : grade;
    }

    public static async Task<GameActionApplyResult> ReadAsync(
        IGameGateway gateway, int? playerId, string? playerName, CancellationToken ct)
    {
        var name = playerName?.Trim();
        if (playerId is <= 0 || name is "" || (playerId is null && name is null))
            return Reject("A positive player_id or exact player_name is required.");

        var before = (await gateway.CaptureLightHeaderAsync(ct)).Save;
        if (!before.IsLoaded) return Reject("No save is loaded.");

        // An ID alone can only resolve a previously bound external player. Preserve
        // both hints so the gateway can also verify an exact native search result.
        var player = playerId is int id && name is not null
            ? await gateway.QueryPlayerDetailByIdAsync(id, name, ct)
            : await gateway.QueryPlayerDetailAsync(playerId?.ToString(CultureInfo.InvariantCulture) ?? name!, ct);
        var after = (await gateway.CaptureLightHeaderAsync(ct)).Save;
        if (!after.IsLoaded || before.SaveBranchKey != after.SaveBranchKey)
            return Reject("The save changed during the report lookup. Verify the active save first.");
        if (player is not { PlayerId: > 0 } || string.IsNullOrWhiteSpace(player.Name))
            return Reject("The player could not be verified in the currently readable records.");
        if (playerId.HasValue && player.PlayerId != playerId ||
            name is not null && !name.Equals(player.Name.Trim(), StringComparison.OrdinalIgnoreCase) &&
            !name.Equals(player.EnglishName?.Trim(), StringComparison.OrdinalIgnoreCase))
            return Reject("The returned profile does not match the requested player identity.");

        var grade = AvailableGrade(player.ScoutGrade);
        var available = grade is not null;
        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = available ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Message = available ? "Read the available scouting summary."
                : "No scout grade is available yet. Check existing assignments and inbox updates. Do not repeat scouting requests.",
            Details = JsonSerializer.SerializeToElement(new
            {
                id = player.PlayerId, name = player.Name, reportAvailable = available,
                grade = available ? grade : null, knowledge = player.ScoutKnowledgePercent,
                unknown = player.UnknownScoutFields, source = player.Source, player.RiskNotes
            })
        };
    }

    private static GameActionApplyResult Reject(string reason) => new()
    {
        Submitted = false,
        ObservedStatus = VerificationStatus.Rejected,
        Message = reason + " Repeat search_database with the original recruitment filters and offset. " +
            "Verify the permanent player_id, full player_name and club on the same row, then read get_scout_report with both fields. " +
            "Do not repeat scouting requests."
    };
}
