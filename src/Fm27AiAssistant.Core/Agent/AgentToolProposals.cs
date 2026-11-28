using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Agent;

internal sealed partial class AgentToolExecutor
{
    private ActionProposal BuildProposal(string name, JsonElement args, GameSnapshot live)
    {
        if (name == "propose_live_tweak")
        {
            var id = Required(args, "tweak_id");
            var turnOff = Flag(args, "turn_off", false);
            return LiveMatchAnalyzer.BuildTweakProposal(live, id, turnOff, Required(args, "rationale"));
        }
        if (name == "propose_setup_wizard")
        {
            var tactics = Required(args, "target") switch
            {
                "tactics" => true,
                "set_pieces" => false,
                _ => throw new ArgumentException("target must be tactics or set_pieces.")
            };
            var kind = tactics ? AssistantActionKind.InitializeTacticAndLineup : AssistantActionKind.InitializeSetPieces;
            var title = tactics ? (_english ? "Initialize tactic and lineup" : "初始化战术与阵容")
                : (_english ? "Initialize set pieces" : "初始化定位球");
            var setup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (tactics)
            {
                setup["style"] = Read(args, "style") ?? string.Empty;
                setup["ipFormation"] = Read(args, "ip_formation") ?? string.Empty;
                setup["oopFormation"] = Read(args, "oop_formation") ?? string.Empty;
                setup["quickPick"] = Flag(args, "quick_pick", true) ? "true" : "false";
            }
            var rationale = _english ? "Complete the setup through FM27's wizard." : "使用 FM27 原生向导完成当前设置。";
            var after = string.Join(" / ", setup.Where(pair => pair.Key != "quickPick" && pair.Value.Length > 0).Select(pair => pair.Value));
            if (after.Length == 0) after = _english ? "Use wizard defaults" : "使用向导默认选项";
            if (tactics && setup["quickPick"] == "true") after += _english ? " · Quick Pick" : " · 快速选人";
            return Single(live, kind, title, rationale, setup, null,
                _english ? "Setup required" : "待初始化", after);
        }

        var proposedKind = Required(args, "action_kind");
        if (!Enum.TryParse<AssistantActionKind>(proposedKind, true, out var action) ||
            action.ToString().Equals(proposedKind, StringComparison.OrdinalIgnoreCase) == false ||
            action is not (AssistantActionKind.ApplyPreMatchLineupSlot or AssistantActionKind.ApplyPreMatchRole
                or AssistantActionKind.ApplyPreMatchTacticSlot or AssistantActionKind.ApplyPreMatchTeamInstruction
                or AssistantActionKind.ApplyTeamTrainingSession or AssistantActionKind.ApplyIndividualTraining))
        {
            throw new ArgumentException("Unsupported action_kind.");
        }

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (args.TryGetProperty("parameters", out var raw))
        {
            foreach (var property in raw.EnumerateObject())
            {
                parameters[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => property.Value.GetRawText(),
                    _ => throw new ArgumentException("Action parameters must be scalar.")
                };
            }
        }
        var playerId = args.TryGetProperty("target_player_id", out var target) ? target.GetInt32() : (int?)null;
        var before = Read(args, "before");
        var afterValue = Read(args, "after");
        if (action == AssistantActionKind.ApplyIndividualTraining)
        {
            var plan = live.Training.IndividualPlans.FirstOrDefault(p => p.PlayerId == playerId);
            var role = parameters.GetValueOrDefault("positionRoleFocus");
            if (!string.IsNullOrWhiteSpace(role))
            {
                parameters["part"] = parameters.GetValueOrDefault("phase") == "oop" ? "oop" : "role";
                parameters["value"] = role;
                before = plan?.PositionRoleFocus ?? before;
                afterValue = role;
            }
            else if (parameters.GetValueOrDefault("additionalFocus") is { Length: > 0 } focus)
            {
                before = plan?.AdditionalFocus ?? before;
                afterValue = focus;
            }
        }
        if (action == AssistantActionKind.ApplyTeamTrainingSession)
        {
            var slot = FindTrainingSlot(live, parameters);
            if (slot is not null)
            {
                parameters["dayOfWeek"] = slot.DayOfWeek;
                parameters["date"] = slot.Date;
                before = slot.SessionName;
            }
            afterValue = parameters.GetValueOrDefault("sessionName", afterValue ?? string.Empty);
        }
        if (action == AssistantActionKind.ApplyPreMatchLineupSlot && int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var slotIndex))
        {
            var slot = live.Tactic.Starters.Concat(live.Tactic.Bench).FirstOrDefault(s => s.SlotIndex == slotIndex);
            before = slot?.PlayerName ?? before;
            afterValue = live.Squad.FirstOrDefault(p => p.PlayerId == playerId)?.Name ?? afterValue;
        }
        return Single(live, action, Required(args, "title"), Required(args, "rationale"), parameters, playerId,
            before ?? (_english ? "Current setting" : "当前设置"), afterValue ?? (_english ? "Proposed setting" : "拟改设置"));
    }

    private static ActionProposal Single(GameSnapshot live, AssistantActionKind action, string title, string rationale,
        Dictionary<string, string> parameters, int? player, string before, string after) =>
        new()
        {
            SaveBranchKey = live.Save.SaveBranchKey,
            Category = action is AssistantActionKind.ApplyTeamTrainingSession or AssistantActionKind.ApplyIndividualTraining ? "Training" : "PreMatch",
            Title = title,
            Rationale = rationale,
            Steps = new List<ActionStep>
            {
                new()
                {
                    Kind = action, Title = title, RequiresOutsideMatch = true, Parameters = parameters, TargetPlayerId = player,
                    Diff = new ActionDiffItem { Target = "FM27", Field = title, Before = before, After = after, Reason = rationale }
                }
            }
        };

    internal static void ValidateProposal(ActionProposal proposal, GameSnapshot live)
    {
        if (!live.Save.IsLoaded || !live.CanApplyWrites || proposal.Steps.Count == 0)
            throw new InvalidOperationException("Load an active save before staging a game change.");

        foreach (var step in proposal.Steps)
        {
            var parameters = step.Parameters;
            if (parameters.ContainsKey("bindingPath"))
                throw new InvalidOperationException("Use the action's game parameters.");
            if (step.Kind == AssistantActionKind.ToggleTeamTacticalTweak)
            {
                if (!live.Match.IsDuringMatch || string.IsNullOrEmpty(live.Match.MatchId))
                    throw new InvalidOperationException("A live match with a known match ID is required.");
                var id = parameters.GetValueOrDefault("tweakId", string.Empty);
                var option = live.Match.AvailableTeamTweaks.FirstOrDefault(t => t.TweakId.Equals(id, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Tweak {id} is not available in this match.");
                var turningOff = parameters.GetValueOrDefault("turnOff")?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;
                var pending = live.Match.PendingTeamTweaks.Where(t => t.Operation.Equals("Apply", StringComparison.OrdinalIgnoreCase))
                    .Select(t => t.TweakId);
                var enabled = live.Match.ActiveTeamTweaks.Concat(pending).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!turningOff && (enabled.Contains(id) || option.ConflictsWith.Any(enabled.Contains)
                    || live.Match.AvailableTeamTweaks.Any(t => enabled.Contains(t.TweakId) &&
                        t.ConflictsWith.Contains(id, StringComparer.OrdinalIgnoreCase))))
                    throw new InvalidOperationException("This tweak is already enabled, pending, or conflicts with another active/pending tweak.");
                continue;
            }

            if (live.Match.IsDuringMatch || step.Kind is AssistantActionKind.TogglePlayerTacticalTweak or AssistantActionKind.MakeMatchSubstitution ||
                !Enum.IsDefined(typeof(AssistantActionKind), step.Kind))
                throw new InvalidOperationException("The action is unavailable in the current match state.");

            if (step.Kind is AssistantActionKind.ApplyPreMatchLineupSlot or AssistantActionKind.ApplyIndividualTraining &&
                (step.TargetPlayerId is not > 0 || !live.Squad.Any(p => p.PlayerId == step.TargetPlayerId)))
                throw new InvalidOperationException("A current squad player ID is required.");
            switch (step.Kind)
            {
                case AssistantActionKind.ApplyPreMatchLineupSlot:
                    if (!int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var slot) || slot is < 0 or > 29)
                        throw new ArgumentException("A valid lineup slotIndex is required.");
                    break;
                case AssistantActionKind.ApplyIndividualTraining:
                    if (string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("additionalFocus") ?? parameters.GetValueOrDefault("value")))
                        throw new ArgumentException("Specify an individual training focus or role.");
                    break;
                case AssistantActionKind.ApplyTeamTrainingSession:
                    var training = FindTrainingSlot(live, parameters);
                    if (training is null || training.IsLocked || training.IsMatchSlot || training.IsRecoverySlot ||
                        string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("sessionName")))
                        throw new InvalidOperationException("Select a visible, editable training slot and preserve match, recovery and locked slots.");
                    break;
                case AssistantActionKind.InitializeTacticAndLineup when live.Tactic.Starters.Count > 0 &&
                    !string.IsNullOrWhiteSpace(live.Tactic.InPossessionFormation):
                    throw new InvalidOperationException("This save already has a tactic.");
                case AssistantActionKind.InitializeSetPieces when !live.Tactic.NeedsSetPieceSetup:
                    throw new InvalidOperationException("FM27 does not indicate that set-piece setup is needed.");
            }
        }

        if (ActionExecutionEngine.ValidateStepsAgainstLiveState(proposal.Steps, live) is { } error)
            throw new InvalidOperationException(error);
    }

    private static TrainingSessionSlot? FindTrainingSlot(GameSnapshot live, Dictionary<string, string> parameters)
    {
        var date = parameters.GetValueOrDefault("date");
        var day = parameters.GetValueOrDefault("dayOfWeek");
        if (!int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var index) ||
            (string.IsNullOrWhiteSpace(date) && string.IsNullOrWhiteSpace(day)))
            return null;

        return live.Training.WeeklySchedule.FirstOrDefault(s => s.SlotIndex == index && (!string.IsNullOrWhiteSpace(date)
            ? s.Date == date : s.DayOfWeek.Equals(day, StringComparison.OrdinalIgnoreCase)));
    }

    private ToolValue UpdateMemory(JsonElement args)
    {
        if (!_header.Save.IsLoaded)
            throw new InvalidOperationException("No save is loaded.");

        var operation = Required(args, "operation");
        switch (operation)
        {
            case "set_preference":
                var key = Required(args, "key");
                var value = Required(args, "value");
                _memory.Update(_header.Save, doc =>
                {
                    doc.Preferences.RemoveAll(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                    doc.Preferences.Add(new CoachingPreference { Key = key, Value = value });
                });
                break;
            case "upsert_watch":
                var id = args.GetProperty("player_id").GetInt32();
                var category = Required(args, "category");
                if (id <= 0 || category is not ("Youth" or "Loan" or "Contract"))
                    throw new ArgumentException("A valid player ID and watch category are required.");
                var item = new DevelopmentWatchItem
                {
                    PlayerId = id, Category = category, PlayerName = Required(args, "player_name"),
                    StatusSummary = Required(args, "summary"), RecommendedAction = Read(args, "action") ?? string.Empty,
                    ReviewDate = Read(args, "review_date") ?? _header.CurrentDate,
                    IsUserManaged = true
                };
                _memory.Update(_header.Save, doc =>
                {
                    doc.DevelopmentWatchlist.RemoveAll(w => w.PlayerId == id && w.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
                    doc.DevelopmentWatchlist.Add(item);
                });
                break;
            default:
                throw new ArgumentException("Unknown memory operation.");
        }
        return new ToolValue(new { ok = true, saved = true, operation }, _english ? "Save memory updated" : "已更新本档记忆");
    }
}
