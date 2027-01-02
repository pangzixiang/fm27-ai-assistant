using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class ExistingSetPieceOrCoach
{
    // Only call these checks from the no-click branch. A later passive recheck
    // cannot establish whether an earlier invocation changed the game.
    public static GameActionApplyResult CheckSetPieceOrder(ActionStep step, SetPieceTakersSnapshot before, SetPieceTakersSnapshot after)
    {
        var kind = step.Parameters.GetValueOrDefault("kind");
        var side = step.Parameters.GetValueOrDefault("side");
        bool Ready(SetPieceTakersSnapshot page) =>
            page.IsOpen && string.IsNullOrEmpty(page.Error) && page.ActiveKind == kind && page.Sides.Count(s => s.Side == side) == 1;
        if (!Ready(before) || !Ready(after) || !ValidList(kind, side)) return Uncertain();
        var first = before.Sides.Single(s => s.Side == side).Takers;
        var second = after.Sides.Single(s => s.Side == side).Takers;
        return CheckOrder(step, first.Select(t => (t.Order, t.PlayerId, t.Name)), second.Select(t => (t.Order, t.PlayerId, t.Name)));
    }

    public static GameActionApplyResult CheckPenaltyOrder(ActionStep step, PenaltiesSnapshot before, PenaltiesSnapshot after)
    {
        if (!before.IsOpen || !after.IsOpen || !string.IsNullOrEmpty(before.Error) || !string.IsNullOrEmpty(after.Error))
            return Uncertain();
        return CheckOrder(step, before.Takers.Select(t => (t.Order, t.PlayerId, t.Name)),
            after.Takers.Select(t => (t.Order, t.PlayerId, t.Name)));
    }

    private static GameActionApplyResult CheckOrder(ActionStep step,
        IEnumerable<(int Order, int? PlayerId, string Name)> before, IEnumerable<(int Order, int? PlayerId, string Name)> after)
    {
        var p = step.Parameters;
        var operation = p.GetValueOrDefault("operation");
        var player = p.GetValueOrDefault("player");
        var rows = after.ToList();
        if (operation != "move" || !ValidOrderParameters(p, out var toOrder, out var fromOrder) ||
            (fromOrder.HasValue && fromOrder != toOrder) || !before.SequenceEqual(rows) || toOrder > rows.Count)
            return Uncertain();
        var (observedOrder, observedPlayerId, observedPlayerName) = rows[toOrder - 1];
        if (observedOrder != toOrder || rows.Count(t => t.Order == observedOrder) != 1 ||
            rows.Count(t => t.PlayerId == observedPlayerId) != 1 ||
            !MatchesTaker(p, observedPlayerId, observedPlayerName) ||
            (!int.TryParse(player, out _) && rows.Count(t => string.Equals(t.Name, player, StringComparison.OrdinalIgnoreCase)) != 1))
            return Uncertain();
        var kind = p.GetValueOrDefault("kind");
        var side = p.GetValueOrDefault("side");
        object evidence = step.Kind == AssistantActionKind.ManageSetPieceTakers
            ? new { operation, kind, side, player, fromOrder, toOrder, observedOrder, observedPlayerId, observedPlayerName }
            : new { operation, player, fromOrder, toOrder, observedOrder, observedPlayerId, observedPlayerName };
        return ExistingSettings.Confirmed(string.Join(", ", rows.Select(t => $"{t.Order}. {t.Name}")),
            $"{observedPlayerName} 已在第 {observedOrder} 位。", evidence);
    }

    private static string RuleDisplay(string rule, bool enabled) => $"{rule}={(enabled ? "on" : "off")}";

    private static string CoachDisplay(string coach, string area, bool assigned) =>
        $"{coach} / {area}: {(assigned ? "assigned" : "unassigned")}";

    public static GameActionApplyResult CheckRule(ActionStep step, PenaltiesSnapshot before, PenaltiesSnapshot after)
    {
        var rule = step.Parameters.GetValueOrDefault("rule");
        if (!ValidRule(step.Parameters)) return Uncertain();
        var enabled = step.Parameters["enabled"] == "true";
        bool Ready(PenaltiesSnapshot page) => page.IsOpen && string.IsNullOrEmpty(page.Error) &&
            page.Rules.Count(r => r.Key == rule) == 1 && page.Rules.Single(r => r.Key == rule).Enabled == enabled;
        if (!Ready(before) || !Ready(after)) return Uncertain();
        var observedEnabled = after.Rules.Single(r => r.Key == rule).Enabled;
        return ExistingSettings.Confirmed(RuleDisplay(rule!, observedEnabled), "点球规则已符合要求。",
            new { operation = "set_rule", rule, enabled, observedEnabled });
    }

    public static GameActionApplyResult CheckCaptain(ActionStep step, CaptainsSnapshot before, CaptainsSnapshot after)
    {
        var operation = step.Parameters.GetValueOrDefault("operation");
        var player = step.Parameters.GetValueOrDefault("player");
        var captain = operation == "set_captain";
        var observedPlayerId = captain ? after.CaptainId : after.ViceCaptainId;
        var observedPlayerName = captain ? after.CaptainName : after.ViceCaptainName;
        if (operation is not ("set_captain" or "set_vice_captain") || string.IsNullOrWhiteSpace(player) ||
            !before.IsPageOpen || !after.IsPageOpen || !string.IsNullOrEmpty(before.Error) || !string.IsNullOrEmpty(after.Error) ||
            observedPlayerId is not > 0 || string.IsNullOrWhiteSpace(observedPlayerName) ||
            observedPlayerId != (captain ? before.CaptainId : before.ViceCaptainId) ||
            observedPlayerName != (captain ? before.CaptainName : before.ViceCaptainName) ||
            !(int.TryParse(player, out var id) ? id == observedPlayerId : PlayerNameMatching.MatchesExact(observedPlayerName, CaptainChoiceRules.Name(player))))
            return Uncertain();
        return ExistingSettings.Confirmed(observedPlayerName, $"{observedPlayerName} 已是当前{(captain ? "队长" : "副队长")}。",
            new { operation, player, observedPlayerId, observedPlayerName });
    }

    public static GameActionApplyResult CheckCoach(ActionStep step, CoachAssignmentsSnapshot before, CoachAssignmentsSnapshot after)
    {
        var operation = step.Parameters.GetValueOrDefault("operation");
        var coach = step.Parameters.GetValueOrDefault("coach");
        var area = step.Parameters.GetValueOrDefault("area");
        if (!ValidCoach(step.Parameters) || !CoachAssignmentRules.IsReady(before) || !CoachAssignmentRules.IsReady(after))
            return Uncertain();
        var first = before.Coaches.Where(c => c.Name.Equals(coach, StringComparison.OrdinalIgnoreCase)).ToArray();
        var second = after.Coaches.Where(c => c.Name.Equals(coach, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (first.Length != 1 || second.Length != 1 || first[0].Name != second[0].Name || first[0].Role != second[0].Role)
            return Uncertain();
        var previous = first[0].Areas.Single(a => a.AreaKey == area);
        var current = second[0].Areas.Single(a => a.AreaKey == area);
        if (!previous.Enabled || !current.Enabled || previous.Assigned != current.Assigned || current.Assigned != (operation == "assign"))
            return Uncertain();
        var observedCoach = second[0].Name;
        var observedArea = current.AreaKey;
        var observedAssigned = current.Assigned;
        return ExistingSettings.Confirmed(CoachDisplay(observedCoach, observedArea, observedAssigned),
            "教练分工已符合要求。", new { operation, coach, area, observedCoach, observedArea, observedAssigned });
    }

    private static GameActionApplyResult Uncertain() => new()
    {
        Submitted = false, ObservedStatus = VerificationStatus.Unverified,
        Message = "未点击。无法确认两次读回的对象和目标设置完全一致，请重新读取。"
    };

    // A move reorders its entire list. All penalties share one such list and
    // captain changes can also change the vice captain or the stand-ins.
    public static bool CanContinue(IReadOnlyList<ActionStep> steps, ActionStep step, GameActionApplyResult result)
    {
        if (steps.Count < 2 || !steps.Contains(step) || steps.Any(s => s.Kind != step.Kind || !s.RequiresOutsideMatch ||
                s.RequiresDuringMatch || s.TargetPlayerId.HasValue || s.Parameters.ContainsKey("bindingPath") || string.IsNullOrWhiteSpace(s.StepId)) ||
            steps.Select(s => s.StepId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != steps.Count ||
            result.Submitted || result.AlreadyConfigured != true || result.ObservedStatus != VerificationStatus.Applied ||
            result.ReadbackUnsupported || result.FlowStateNeedsRefresh || !string.IsNullOrEmpty(result.NextAction) ||
            !string.IsNullOrEmpty(result.StopReason) || result.Verification is not (null or "applied") ||
            string.IsNullOrWhiteSpace(result.ReadbackBefore) || result.ReadbackBefore != result.ReadbackAfter ||
            result.Evidence is not { ValueKind: JsonValueKind.Object } evidence ||
            evidence.EnumerateObject().GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() != 1))
            return false;

        var p = step.Parameters;
        string? Text(string key) => evidence.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        int? Number(string key) => evidence.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var n) ? n : null;
        bool Flag(string key, bool expected) => evidence.TryGetProperty(key, out var value) &&
            value.ValueKind == (expected ? JsonValueKind.True : JsonValueKind.False);
        if (Text("operation") != p.GetValueOrDefault("operation")) return false;
        switch (step.Kind)
        {
            case AssistantActionKind.ManageSetPieceTakers:
                var lists = new HashSet<(string, string)>();
                foreach (var item in steps)
                {
                    var target = item.Parameters;
                    var kind = target.GetValueOrDefault("kind", "");
                    var side = target.GetValueOrDefault("side", "");
                    if (!ValidList(kind, side) || !lists.Add((kind, side)) || target.GetValueOrDefault("operation") != "move" ||
                        !ValidOrderParameters(target, out _, out _) || (target.ContainsKey("fromOrder") && !target.ContainsKey("takerId")))
                        return false;
                }
                return ValidOrderParameters(p, out var order, out var from) &&
                    Text("kind") == p["kind"] && Text("side") == p["side"] && Text("player") == p["player"] &&
                    Number("toOrder") == order && Number("observedOrder") == order &&
                    (from.HasValue ? from == order && Number("fromOrder") == from :
                        evidence.TryGetProperty("fromOrder", out var value) && value.ValueKind == JsonValueKind.Null) &&
                    MatchesTaker(p, Number("observedPlayerId"), Text("observedPlayerName")) &&
                    $", {result.ReadbackAfter}, ".Contains($", {order}. {Text("observedPlayerName")}, ", StringComparison.Ordinal);

            case AssistantActionKind.ManagePenalties:
                if (!steps.All(s => ValidRule(s.Parameters)) || steps.Select(s => s.Parameters["rule"]).Distinct().Count() != steps.Count)
                    return false;
                var enabled = p["enabled"] == "true";
                return Text("rule") == p["rule"] && Flag("enabled", enabled) && Flag("observedEnabled", enabled) &&
                    result.ReadbackAfter == RuleDisplay(p["rule"], enabled);

            case AssistantActionKind.ManageCoachAssignments:
                if (!steps.All(s => ValidCoach(s.Parameters))) return false;
                foreach (var group in steps.GroupBy(s => s.Parameters["area"]))
                    foreach (var item in group)
                        if (group.Any(other => other != item &&
                            other.Parameters["coach"].Contains(item.Parameters["coach"], StringComparison.OrdinalIgnoreCase)))
                            return false;
                var assigned = p["operation"] == "assign";
                return Text("coach") == p["coach"] && Text("observedCoach") is { } coach &&
                    string.Equals(coach, p["coach"], StringComparison.OrdinalIgnoreCase) &&
                    Text("area") == p["area"] && Text("observedArea") == p["area"] && Flag("observedAssigned", assigned) &&
                    result.ReadbackAfter == CoachDisplay(coach, p["area"], assigned);
            default:
                return false;
        }
    }

    private static bool ValidList(string? kind, string? side) =>
        kind is "corner" or "freekick" or "wide" or "deep" or "throw" && side is "left" or "right";

    private static bool ValidOrderParameters(Dictionary<string, string> p, out int toOrder, out int? fromOrder)
    {
        fromOrder = null;
        var player = p.GetValueOrDefault("player");
        if (!int.TryParse(p.GetValueOrDefault("toOrder"), out toOrder) || toOrder is < 1 or > 20 ||
            string.IsNullOrWhiteSpace(player) || player.Trim() != player || (int.TryParse(player, out var id) && id <= 0))
            return false;
        if (p.TryGetValue("fromOrder", out var raw))
        {
            if (!int.TryParse(raw, out var from) || from is < 1 or > 20) return false;
            fromOrder = from;
        }
        return !p.TryGetValue("takerId", out var bound) ||
            (int.TryParse(bound, out var target) && target > 0 && (id == 0 || target == id));
    }

    private static bool MatchesTaker(Dictionary<string, string> p, int? id, string? name) =>
        id > 0 && !string.IsNullOrWhiteSpace(name) && (!p.TryGetValue("takerId", out var bound) || bound == id.ToString()) &&
        (int.TryParse(p["player"], out var playerId) ? id == playerId : name.Equals(p["player"], StringComparison.OrdinalIgnoreCase));

    private static bool ValidRule(Dictionary<string, string> p) => p.GetValueOrDefault("operation") == "set_rule" &&
        p.GetValueOrDefault("rule") is "allow_two_goals" or "change_already_taken" or "change_if_missed" &&
        p.GetValueOrDefault("enabled") is "true" or "false";

    private static bool ValidCoach(Dictionary<string, string> p) => p.GetValueOrDefault("operation") is "assign" or "unassign" &&
        !string.IsNullOrWhiteSpace(p.GetValueOrDefault("coach")) && p["coach"].Trim() == p["coach"] &&
        CoachAssignmentRules.Areas.Any(a => a.Key == p.GetValueOrDefault("area"));
}
