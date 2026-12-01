using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Reads the team's tactic instructions straight from FM27's binding layer, without opening a page.
/// Ported from fm-cli's binding paths: an instruction is addressed by a virtual scope beside
/// <c>Human.Team</c> with its <c>TeamInstructionID</c>; a player instruction by the slot's
/// <c>TeamSelectionIndex</c>, its <c>PlayerInstructionGroupID</c> and the phase.
/// </summary>
internal static class NativeTacticReader
{
    private static readonly (int Id, bool WithBall)[] TeamInstructionIds =
    [
        (1, true), (21, true), (4, true), (3, true), (5, true), (7, true), (6, true),
        (19, true), (18, true), (27, true), (26, true),
        (28, true), (30, true), (20, true),
        (24, true), (29, true), (17, true), (16, true),
        (8, false), (9, false), (15, false), (10, false), (25, false),
        (11, false), (12, false), (22, false), (23, false)
    ];

    private const int PlayerInstructionGroups = 15;
    private const int FirstWithoutBall = 11;

    private static readonly object Gate = new();
    private static List<InstructionCatalogue>? _teamCatalogue;
    private static List<InstructionCatalogue>? _playerCatalogue;
    private static long _generation;

    private sealed record InstructionCatalogue(int Id, string Name, List<InstructionOptionSnapshot> Options);

    public static TacticDetailSnapshot Read(TacticSnapshot tactic, out bool newlyBound)
    {
        newlyBound = false;
        var catalogue = TeamCatalogue();
        if (catalogue.Count == 0)
            return new TacticDetailSnapshot
            {
                Error = "FM27 did not expose its team-instruction catalogue.",
                NavigationHint = "Open Tactics once so FM27 binds its instruction catalogue, then retry."
            };

        var generation = Interlocked.Increment(ref _generation);
        var team = new List<InstructionSettingSnapshot>();
        foreach (var entry in catalogue)
        {
            var scope = $"fm27ai.ti{generation}.{entry.Id}";
            if (!PrepareTeamScope(scope, entry.Id, ref newlyBound))
            {
                team.Add(new InstructionSettingSnapshot { Id = entry.Id, Name = entry.Name, Phase = "team" });
                continue;
            }

            var value = BindingAccess.ReadNumericValue(
                BindingAccess.TryGetOrBindValue($"{scope}.team.Tactic.SelectedTeamInstructionOption", ref newlyBound));
            team.Add(new InstructionSettingSnapshot
            {
                Id = entry.Id,
                Name = entry.Name,
                Phase = "team",
                ValueId = value,
                Value = OptionName(entry.Options, value),
                Options = entry.Options
            });
        }

        var players = new List<PlayerInstructionsSnapshot>();
        var playerCatalogue = PlayerCatalogue();
        if (playerCatalogue.Count > 0)
        {
            foreach (var starter in tactic.Starters.Where(s => s.SlotIndex is >= 0 and <= 10).OrderBy(s => s.SlotIndex))
            {
                var settings = new List<InstructionSettingSnapshot>();
                foreach (var group in playerCatalogue)
                {
                    var scope = $"fm27ai.pi{generation}.{starter.SlotIndex}.{group.Id}";
                    if (!PreparePlayerScope(scope, starter.SlotIndex, group.Id, ref newlyBound))
                    {
                        settings.Add(new InstructionSettingSnapshot
                        {
                            Id = group.Id, Name = group.Name,
                            Phase = group.Id < FirstWithoutBall ? "ip" : "oop", Locked = false
                        });
                        continue;
                    }

                    var value = BindingAccess.ReadNumericValue(
                        BindingAccess.TryGetOrBindValue($"{scope}.team.Tactic.SelectedPlayerInstruction", ref newlyBound));
                    var locked = string.Equals(
                        BindingAccess.TryReadOrBindString($"{scope}.team.Tactic.PlayerInstructionGroupIsLocked", ref newlyBound),
                        "True", StringComparison.OrdinalIgnoreCase);
                    settings.Add(new InstructionSettingSnapshot
                    {
                        Id = group.Id,
                        Name = group.Name,
                        Phase = group.Id < FirstWithoutBall ? "ip" : "oop",
                        ValueId = value,
                        Value = OptionName(group.Options, value),
                        Locked = locked,
                        Options = group.Options
                    });
                }

                players.Add(new PlayerInstructionsSnapshot
                {
                    SlotIndex = starter.SlotIndex,
                    PlayerName = starter.PlayerName ?? string.Empty,
                    Position = starter.PositionLabel,
                    Instructions = settings
                });
            }
        }

        return new TacticDetailSnapshot { TeamInstructions = team, Players = players };
    }

    public static bool TrySetTeamInstruction(int instructionId, int optionId)
    {
        var scope = $"fm27ai.tiw{Interlocked.Increment(ref _generation)}.{instructionId}";
        var bound = false;
        if (!PrepareTeamScope(scope, instructionId, ref bound)) return false;
        return BindingAccess.TrySetNumericNode($"{scope}.team.Tactic.SelectedTeamInstructionOption", optionId);
    }

    public static bool TrySetPlayerInstruction(int slotIndex, int instructionId, int optionId)
    {
        var scope = $"fm27ai.piw{Interlocked.Increment(ref _generation)}.{slotIndex}.{instructionId}";
        var bound = false;
        if (!PreparePlayerScope(scope, slotIndex, instructionId, ref bound)) return false;
        return BindingAccess.TrySetNumericNode($"{scope}.team.Tactic.SelectedPlayerInstruction", optionId);
    }

    public static int? ReadTeamInstruction(int instructionId)
    {
        var scope = $"fm27ai.tir{Interlocked.Increment(ref _generation)}.{instructionId}";
        var bound = false;
        return PrepareTeamScope(scope, instructionId, ref bound)
            ? BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue(
                $"{scope}.team.Tactic.SelectedTeamInstructionOption", ref bound))
            : null;
    }

    public static int? ReadPlayerInstruction(int slotIndex, int instructionId)
    {
        var scope = $"fm27ai.pir{Interlocked.Increment(ref _generation)}.{slotIndex}.{instructionId}";
        var bound = false;
        return PreparePlayerScope(scope, slotIndex, instructionId, ref bound)
            ? BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue(
                $"{scope}.team.Tactic.SelectedPlayerInstruction", ref bound))
            : null;
    }

    public static string? TeamInstructionOptionName(int instructionId, int optionId) =>
        OptionName(TeamCatalogue().FirstOrDefault(i => i.Id == instructionId)?.Options, optionId);

    public static string? PlayerInstructionOptionName(int instructionId, int optionId) =>
        OptionName(PlayerCatalogue().FirstOrDefault(i => i.Id == instructionId)?.Options, optionId);

    private static bool PrepareTeamScope(string scope, int instructionId, ref bool newlyBound) =>
        BindingAccess.TryCopyNode($"{scope}.Boolean", "const.True", ref newlyBound) &&
        BindingAccess.TryCopyNode($"{scope}.team", "Human.Team", ref newlyBound) &&
        BindingAccess.TrySetIntNode($"{scope}.TeamInstructionID", instructionId);

    private static bool PreparePlayerScope(string scope, int slotIndex, int groupId, ref bool newlyBound) =>
        BindingAccess.TryCopyNode($"{scope}.Boolean", "const.True", ref newlyBound) &&
        BindingAccess.TryCopyNode($"{scope}.team", "Human.Team", ref newlyBound) &&
        BindingAccess.TryCopyNode($"{scope}.InPossession",
            groupId < FirstWithoutBall ? "const.True" : "const.False", ref newlyBound) &&
        BindingAccess.TrySetIntNode($"{scope}.TeamSelectionIndex", slotIndex) &&
        BindingAccess.TrySetIntNode($"{scope}.PlayerInstructionGroupID", groupId);

    private static string OptionName(List<InstructionOptionSnapshot>? options, int? id) =>
        id is null ? string.Empty : options?.FirstOrDefault(o => o.Id == id.Value)?.Name ?? id.Value.ToString();

    private static List<InstructionCatalogue> TeamCatalogue()
    {
        lock (Gate)
        {
            if (_teamCatalogue is { Count: > 0 }) return _teamCatalogue;
            var ids = TeamInstructionIds.Select(i => (i.Id, i.WithBall)).ToList();
            var built = new List<InstructionCatalogue>();
            foreach (var (id, _) in ids)
            {
                var scope = $"fm27ai.cat.ti{id}";
                var bound = false;
                if (!BindingAccess.TrySetIntNode($"{scope}.ID", id) ||
                    !BindingAccess.TryCopyNode($"{scope}.data", "data", ref bound)) break;
                var name = BindingAccess.TryReadOrBindString($"{scope}.data.TacticTeamInstruction.Name", ref bound);
                var options = BindingAccess.TryReadOrBindString(
                    $"{scope}.data.TacticTeamInstruction.TeamInstructionOptionsList", ref bound);
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(options)) break;
                var parsed = new List<InstructionOptionSnapshot>();
                foreach (var option in options.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(option.Trim(), out var optionId)) continue;
                    var optionScope = $"fm27ai.cat.tio{optionId}";
                    if (!BindingAccess.TrySetIntNode($"{optionScope}.ID", optionId) ||
                        !BindingAccess.TryCopyNode($"{optionScope}.data", "data", ref bound)) continue;
                    var optionName = BindingAccess.TryReadOrBindString(
                        $"{optionScope}.data.TacticTeamInstructionOption.Name", ref bound);
                    if (string.IsNullOrWhiteSpace(optionName)) continue;
                    parsed.Add(new InstructionOptionSnapshot { Id = optionId, Name = optionName });
                }
                if (parsed.Count == 0) break;
                built.Add(new InstructionCatalogue(id, name, parsed));
            }

            if (built.Count == ids.Count) _teamCatalogue = built;
            return built;
        }
    }

    private static List<InstructionCatalogue> PlayerCatalogue()
    {
        lock (Gate)
        {
            if (_playerCatalogue is { Count: > 0 }) return _playerCatalogue;
            var built = new List<InstructionCatalogue>();
            for (var group = 0; group < PlayerInstructionGroups; group++)
            {
                var scope = $"fm27ai.cat.pic{group}";
                var bound = false;
                if (!BindingAccess.TrySetIntNode($"{scope}.PlayerInstructionGroupID", group) ||
                    !BindingAccess.TryCopyNode($"{scope}.data", "data", ref bound)) break;
                var name = BindingAccess.TryReadOrBindString(
                    $"{scope}.data.TacticPlayerInstructionGroup.Name", ref bound);
                var options = BindingAccess.TryReadOrBindString(
                    $"{scope}.data.TacticPlayerInstructionGroup.PlayerInstructionGroupOptionsInt", ref bound);
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(options)) break;
                var parsed = new List<InstructionOptionSnapshot>();
                foreach (var option in options.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(option.Trim(), out var optionId)) continue;
                    var optionScope = $"fm27ai.cat.pio{group}_{optionId}";
                    if (!BindingAccess.TrySetIntNode($"{optionScope}.PlayerInstructionGroupID", group) ||
                        !BindingAccess.TrySetIntNode($"{optionScope}.playerinstructionoptionid", optionId) ||
                        !BindingAccess.TryCopyNode($"{optionScope}.data", "data", ref bound)) continue;
                    var optionName = BindingAccess.TryReadOrBindString(
                        $"{optionScope}.data.TacticPlayerInstructionOption.Name", ref bound);
                    if (string.IsNullOrWhiteSpace(optionName)) continue;
                    parsed.Add(new InstructionOptionSnapshot { Id = optionId, Name = optionName });
                }
                if (parsed.Count == 0) break;
                // The game lists "Standard" last; it reads better first.
                var ordered = parsed.Where(o => o.Id == 0).Concat(parsed.Where(o => o.Id != 0)).ToList();
                built.Add(new InstructionCatalogue(group, name, ordered));
            }

            if (built.Count == PlayerInstructionGroups) _playerCatalogue = built;
            return built;
        }
    }
}
