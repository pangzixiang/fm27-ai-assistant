using System.Globalization;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using Kind = Fm27AiAssistant.Core.Models.AssistantActionKind;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Independent settings that can be proved directly by a native read before the first click.</summary>
public static class ExistingSettings
{
    public static GameActionApplyResult Confirmed(string display, string message, object evidence) => new()
    {
        Submitted = false, ObservedStatus = VerificationStatus.Applied, AlreadyConfigured = true,
        Message = message, ReadbackBefore = display, ReadbackAfter = display,
        Evidence = JsonSerializer.SerializeToElement(evidence)
    };

    public static GameActionApplyResult Session(string date, int slotIndex, string sessionName) =>
        Confirmed(sessionName, "课表已是该课程。", new { date, slotIndex, sessionName });

    // Independent native controls have distinct keys. A dependent operation (including an offer,
    // release, tactic switch or editor confirmation) has no key, even if it reports Applied.
    private static string? Target(ActionStep step)
    {
        var p = step.Parameters;
        int Number(string name) => int.TryParse(p.GetValueOrDefault(name), out var n) ? n : -1;
        var slot = Number("slotIndex");
        return step.Kind switch
        {
            Kind.ApplyPreMatchRole when slot is >= 0 and <= 10 && step.TargetPlayerId > 0 &&
                (p.GetValueOrDefault("phase") ?? "ip") is "ip" or "oop" &&
                !string.IsNullOrWhiteSpace(p.GetValueOrDefault("role") ?? p.GetValueOrDefault("value")) =>
                $"{slot}/{p.GetValueOrDefault("phase") ?? "ip"}",
            Kind.ApplyTeamTrainingSession when slot is >= 0 and <= 2 &&
                DateTime.TryParseExact(p.GetValueOrDefault("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
                !string.IsNullOrWhiteSpace(p.GetValueOrDefault("sessionName")) => $"{p["date"]}/{slot}",
            Kind.ApplyTeamTrainingIntensity when Number("conditionBand") is >= 0 and <= 4 &&
                Number("level") is >= 0 and <= 3 => Number("conditionBand").ToString(CultureInfo.InvariantCulture),
            Kind.ManageStaffResponsibility when StaffResponsibilityRules.RequestedControl(p.GetValueOrDefault("assignee")) != null =>
                p.GetValueOrDefault("duty")?.Trim(),
            Kind.ManagePlayerTransferStatus when step.TargetPlayerId > 0 && step.TargetPlayerId == Number("playerId") &&
                p.GetValueOrDefault("operation") is "transfer_list" or "loan_list" &&
                !p.ContainsKey("askingPrice") => step.TargetPlayerId.Value.ToString(CultureInfo.InvariantCulture),
            _ => null
        };
    }

    internal static bool CanContinue(IReadOnlyList<ActionStep> steps, ActionStep step, GameActionApplyResult result,
        JsonElement evidence)
    {
        if (step.Kind != Kind.ApplyPreMatchRole && result.ReadbackBefore != result.ReadbackAfter) return false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in steps)
        {
            if (item.Kind != step.Kind || !item.RequiresOutsideMatch || item.RequiresDuringMatch ||
                item.Parameters.ContainsKey("bindingPath") || Target(item) is not { Length: > 0 } key || !seen.Add(key))
                return false;
        }

        var p = step.Parameters;
        bool Number(string key, int? expected) => evidence.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var id) && id == expected;
        string? Text(string key) => evidence.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        bool Flag(string key, bool? expected) => evidence.TryGetProperty(key, out var value) &&
            value.ValueKind is JsonValueKind.True or JsonValueKind.False && value.GetBoolean() == expected;
        bool Same(string key, string? expected) => !string.IsNullOrWhiteSpace(expected) &&
            string.Equals(Text(key)?.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);

        return step.Kind switch
        {
            Kind.ApplyPreMatchRole => Number("slotIndex", int.Parse(p["slotIndex"])) &&
                Number("observedPlayerId", step.TargetPlayerId) && Text("phase") == (p.GetValueOrDefault("phase") ?? "ip") &&
                Same("role", p.GetValueOrDefault("role") ?? p.GetValueOrDefault("value")) &&
                ulong.TryParse(Text("requestedMask"), out var mask) && mask > 0 && Text("observedMask") == Text("requestedMask") &&
                Text("roleName") == result.ReadbackAfter && !string.IsNullOrWhiteSpace(result.ReadbackBefore) &&
                Text("beforeRoleName") == result.ReadbackBefore && Text("beforeMask") == Text("requestedMask"),
            Kind.ApplyTeamTrainingSession => Number("slotIndex", int.Parse(p["slotIndex"])) && Text("date") == p["date"] &&
                Same("sessionName", p["sessionName"]) && Text("sessionName") == result.ReadbackAfter,
            Kind.ApplyTeamTrainingIntensity => Number("conditionBand", int.Parse(p["conditionBand"])) &&
                Number("level", int.Parse(p["level"])) && Text("displayName") == result.ReadbackAfter,
            Kind.ManageStaffResponsibility => Same("duty", p["duty"]) &&
                Flag("clean", true) && StaffResponsibilityRules.RequestedControl(p["assignee"]) is bool human &&
                Flag("human", human) && (human
                    ? result.ReadbackAfter == $"{Text("duty")}: human"
                    : result.ReadbackAfter?.StartsWith($"{Text("duty")}: delegate ", StringComparison.Ordinal) == true),
            Kind.ManagePlayerTransferStatus => Number("observedPlayerId", step.TargetPlayerId) &&
                Text("operation") == p["operation"] && result.ReadbackAfter == p["operation"] && Flag("listed", true) &&
                !string.IsNullOrWhiteSpace(Text("observedPlayerName")) &&
                (!p.TryGetValue("expectedCurrent", out var name) || Same("observedPlayerName", name)),
            _ => false
        };
    }
}
