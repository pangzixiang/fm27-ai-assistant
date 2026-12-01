using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Memory;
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
        if (name == "propose_player_tweak")
        {
            return LiveMatchAnalyzer.BuildPlayerTweakProposal(live,
                Required(args, "tweak_id"), args.GetProperty("slot_index").GetInt32(),
                args.GetProperty("player_id").GetInt32(), Flag(args, "turn_off", false),
                Required(args, "rationale"));
        }
        if (name == "propose_match_substitution")
        {
            var slot = args.GetProperty("slot_index").GetInt32();
            var offId = args.GetProperty("off_player_id").GetInt32();
            var onId = args.GetProperty("on_player_id").GetInt32();
            var leaving = live.Match.KickoffLineup.FirstOrDefault(p => p.SelectionSlotIndex == slot && p.PlayerId == offId)
                ?? throw new InvalidOperationException("The outgoing player no longer occupies the selected live slot.");
            var entering = live.Match.Bench.FirstOrDefault(p => p.PlayerId == onId)
                ?? throw new InvalidOperationException("The incoming player is no longer on the bench.");
            var reason = Required(args, "rationale");
            var title = _english ? $"Substitute {entering.Name} for {leaving.Name}" : $"用{entering.Name}换下{leaving.Name}";
            return new ActionProposal
            {
                SaveBranchKey = live.Save.SaveBranchKey,
                Category = "LiveMatch",
                Title = title,
                Rationale = reason,
                ExpectedMatchFingerprint = live.Match.StateFingerprint,
                ProposedAtMatchMinute = live.Match.Minute,
                ProposedAtScore = $"{live.Match.HomeScore}-{live.Match.AwayScore}",
                Steps =
                {
                    new ActionStep
                    {
                        Kind = AssistantActionKind.MakeMatchSubstitution,
                        Title = title,
                        RequiresDuringMatch = true,
                        TargetPlayerId = onId,
                        Parameters = new Dictionary<string, string>
                        {
                            ["slotIndex"] = slot.ToString(),
                            ["offPlayerId"] = offId.ToString()
                        },
                        Diff = new ActionDiffItem
                        {
                            Target = _english ? "Match lineup" : "场上阵容",
                            Field = _english ? $"Slot {slot + 1}" : $"场上第 {slot + 1} 位",
                            Before = leaving.Name, After = entering.Name, Reason = reason
                        }
                    }
                }
            };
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
                or AssistantActionKind.ApplyTeamTrainingSession or AssistantActionKind.ApplyIndividualTraining or AssistantActionKind.ApplyTeamTrainingIntensity))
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
            if (int.TryParse(parameters.GetValueOrDefault("intensityLevel"), out var intensity))
            {
                parameters["part"] = "intensity";
                parameters["value"] = intensity.ToString();
                before = plan?.IsIntensityAutomatic == true ? (_english ? "Automatic" : "自动") : plan?.Intensity ?? before;
                afterValue = IndividualIntensityName(intensity);
            }
            else if (!string.IsNullOrWhiteSpace(role))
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
        if (action == AssistantActionKind.ApplyTeamTrainingIntensity &&
            int.TryParse(parameters.GetValueOrDefault("conditionBand"), out var band) &&
            int.TryParse(parameters.GetValueOrDefault("level"), out var level))
        {
            var setting = live.Training.TeamIntensitySettings.FirstOrDefault(s => s.ConditionBand == band);
            before = setting?.DisplayName ?? before;
            afterValue = TeamIntensityName(level);
        }
        if (action == AssistantActionKind.ApplyPreMatchLineupSlot && int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var slotIndex))
        {
            var slot = live.Tactic.Starters.Concat(live.Tactic.Bench).FirstOrDefault(s => s.SlotIndex == slotIndex);
            before = slot?.PlayerName ?? (_english ? "Empty" : "空");
            afterValue = live.Squad.FirstOrDefault(p => p.PlayerId == playerId)?.Name ?? afterValue;
        }
        if (action == AssistantActionKind.ApplyPreMatchRole && int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var roleSlotIndex))
        {
            var slot = live.Tactic.Starters.FirstOrDefault(s => s.SlotIndex == roleSlotIndex);
            before = parameters.GetValueOrDefault("phase") == "oop" ? slot?.OutOfPossessionRole : slot?.InPossessionRole;
            afterValue = parameters.GetValueOrDefault("role") ?? parameters.GetValueOrDefault("value");
        }
        return Single(live, action, Required(args, "title"), Required(args, "rationale"), parameters, playerId,
            before ?? (_english ? "Current setting" : "当前设置"), afterValue ?? (_english ? "Proposed setting" : "拟改设置"));
    }

    private static ActionProposal Single(GameSnapshot live, AssistantActionKind action, string title, string rationale,
        Dictionary<string, string> parameters, int? player, string before, string after) =>
        new()
        {
            SaveBranchKey = live.Save.SaveBranchKey,
            Category = action is AssistantActionKind.ApplyTeamTrainingSession or AssistantActionKind.ApplyIndividualTraining
                or AssistantActionKind.ApplyTeamTrainingIntensity ? "Training" : "PreMatch",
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

            if (!Enum.IsDefined(typeof(AssistantActionKind), step.Kind))
                throw new InvalidOperationException("Unknown action kind.");

            if (step.Kind is AssistantActionKind.TogglePlayerTacticalTweak or AssistantActionKind.MakeMatchSubstitution)
                continue;

            if (live.Match.IsDuringMatch)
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
                case AssistantActionKind.ApplyPreMatchRole:
                    if (!int.TryParse(parameters.GetValueOrDefault("slotIndex"), out var roleSlot) || roleSlot is < 0 or > 10)
                        throw new ArgumentException("A valid starter slotIndex (0-10) is required for a role change.");
                    if (step.TargetPlayerId is not > 0 ||
                        live.Tactic.Starters.All(slot => slot.SlotIndex != roleSlot || slot.PlayerId != step.TargetPlayerId))
                        throw new InvalidOperationException("The role proposal requires the current player's ID in that slot.");
                    if (string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("role") ?? parameters.GetValueOrDefault("value")))
                        throw new ArgumentException("Specify the target role.");
                    var rolePhase = parameters.GetValueOrDefault("phase") ?? "ip";
                    if (rolePhase is not ("ip" or "oop"))
                        throw new ArgumentException("Role phase must be ip or oop.");
                    break;
                case AssistantActionKind.ApplyIndividualTraining:
                    if (parameters.GetValueOrDefault("part") == "intensity")
                    {
                        if (parameters.ContainsKey("additionalFocus") ||
                            !int.TryParse(parameters.GetValueOrDefault("value"), out var playerLevel) || playerLevel is < -1 or > 2 ||
                            live.Training.IndividualPlans.All(p => p.PlayerId != step.TargetPlayerId ||
                                p.CanEditIntensity != true || p.IntensityCode is null))
                            throw new InvalidOperationException("FM27 must expose an editable player intensity and a valid level.");
                    }
                    else if (string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("additionalFocus") ?? parameters.GetValueOrDefault("value")))
                        throw new ArgumentException("Specify an individual training focus, role or intensity.");
                    break;
                case AssistantActionKind.ApplyTeamTrainingIntensity:
                    if (!int.TryParse(parameters.GetValueOrDefault("conditionBand"), out var band) || band is < 0 or > 4 ||
                        !int.TryParse(parameters.GetValueOrDefault("level"), out var teamLevel) || teamLevel is < 0 or > 3 ||
                        live.Training.TeamIntensitySettings.All(setting => setting.ConditionBand != band))
                        throw new InvalidOperationException("FM27 must expose the team condition band and the requested level must be between 0 and 3.");
                    break;
                case AssistantActionKind.ApplyTeamTrainingSession:
                    var training = FindTrainingSlot(live, parameters);
                    if (training is null || training.IsLocked || training.IsMatchSlot || training.IsRecoverySlot ||
                        string.IsNullOrWhiteSpace(parameters.GetValueOrDefault("sessionName")))
                        throw new InvalidOperationException("Select a native editable training slot and preserve match, recovery and locked slots.");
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

    private string IndividualIntensityName(int intensity) => intensity == -1
        ? _english ? "Automatic" : "自动"
        : TeamIntensityName(intensity + 1);

    private string TeamIntensityName(int intensity) => intensity switch
    {
        0 => _english ? "No pitch or gym work" : "不做安排",
        1 => _english ? "Half intensity" : "一半强度",
        2 => _english ? "Normal intensity" : "普通强度",
        3 => _english ? "Double intensity" : "双倍强度",
        _ => intensity.ToString()
    };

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

    private ToolValue UpdateMemory(JsonElement args, GameSnapshot header)
    {
        var memory = _memory!;
        var preferences = _globalPreferences!;
        var operation = Required(args, "operation");
        var scope = (Read(args, "scope") ?? "save").Trim().ToLowerInvariant();
        if (scope is not ("save" or "global"))
        {
            throw new ArgumentException("Memory scope must be 'save' or 'global'.");
        }

        if (!PromptBuilder.HasExplicitMemoryWriteIntent(_userMessage, scope, operation))
        {
            throw new InvalidOperationException(_english
                ? "The player did not explicitly ask to write this memory. Do not change preferences, notes or watch items without an explicit request."
                : "玩家未明确要求写入该记忆。未获明确指令时不得修改偏好、备注或跟踪事项。");
        }

        if (operation == "upsert_watch" && scope == "global")
        {
            throw new ArgumentException("Watch items are save-scoped; global scope supports preferences and notes only.");
        }

        if (scope == "save" && !header.Save.IsLoaded)
        {
            throw new InvalidOperationException(_english
                ? "No save is loaded; use scope=global only for AGENTS.md, or load a save first."
                : "当前未加载存档；仅全局 AGENTS.md 可在主菜单写入，本档记忆需先载入存档。");
        }

        var saved = true;
        switch (operation)
        {
            case "set_preference":
                var key = Required(args, "key");
                var value = Required(args, "value");
                if (scope == "global")
                {
                    preferences.UpsertRule(key, value);
                }
                else
                {
                    memory.Update(header.Save, doc =>
                    {
                        doc.Preferences.RemoveAll(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                        doc.Preferences.Add(new CoachingPreference { Key = key, Value = value });
                    });
                }
                break;

            case "remove_preference":
                var removeKey = Required(args, "key");
                if (scope == "global")
                {
                    saved = preferences.RemoveRule(removeKey);
                }
                else
                {
                    var removed = false;
                    memory.Update(header.Save, doc =>
                    {
                        removed = doc.Preferences.RemoveAll(p => p.Key.Equals(removeKey, StringComparison.OrdinalIgnoreCase)) > 0;
                    });
                    saved = removed;
                }
                break;

            case "append_note":
                var note = Required(args, "note");
                if (scope == "global")
                {
                    preferences.AppendNote(note);
                }
                else
                {
                    memory.Update(header.Save, doc =>
                    {
                        doc.SaveNotesMarkdown = SaveMemoryStore.AppendNoteLine(doc.SaveNotesMarkdown, note);
                    });
                }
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
                    ReviewDate = Read(args, "review_date") ?? header.CurrentDate,
                    IsUserManaged = true
                };
                memory.Update(header.Save, doc =>
                {
                    doc.DevelopmentWatchlist.RemoveAll(w => w.PlayerId == id && w.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
                    doc.DevelopmentWatchlist.Add(item);
                });
                break;

            default:
                throw new ArgumentException("Unknown memory operation.");
        }

        return new ToolValue(new { ok = true, saved, operation, scope }, _english
            ? $"Memory updated ({scope})"
            : $"已更新记忆（{scope}）");
    }
}
