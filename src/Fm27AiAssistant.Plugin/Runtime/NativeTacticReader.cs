using FM.UI;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine;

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

    private sealed record InstructionCatalogue(int Id, string Name, List<InstructionOptionSnapshot> Options);

    public static TacticDetailSnapshot Read(TacticSnapshot tactic, out bool newlyBound)
    {
        newlyBound = false;
        var catalogue = TeamCatalogue(ref newlyBound);
        if (catalogue.Count == 0)
            return new TacticDetailSnapshot
            {
                Error = "FM27 did not expose its team-instruction catalogue.",
                NavigationHint = "Open Tactics once so FM27 binds its instruction catalogue, then retry."
            };

        var generation = GameStateReader.PullGen;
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
        var playerCatalogue = PlayerCatalogue(ref newlyBound);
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
        var scope = $"fm27ai.tiw{GameStateReader.PullGen}.{instructionId}";
        var bound = false;
        if (!PrepareTeamScope(scope, instructionId, ref bound)) return false;
        var path = $"{scope}.team.Tactic.SelectedTeamInstructionOption";
        return BindingAccess.TryGetOrBindValue(path, ref bound) is not null &&
               BindingAccess.TrySetIntNode(path, optionId);
    }

    public static bool TrySetPlayerInstruction(int slotIndex, int instructionId, int optionId)
    {
        var scope = $"fm27ai.piw{GameStateReader.PullGen}.{slotIndex}.{instructionId}";
        var bound = false;
        if (!PreparePlayerScope(scope, slotIndex, instructionId, ref bound)) return false;
        var path = $"{scope}.team.Tactic.SelectedPlayerInstruction";
        return BindingAccess.TryGetOrBindValue(path, ref bound) is not null &&
               BindingAccess.TrySetIntNode(path, optionId);
    }

    public static int? ReadTeamInstruction(int instructionId)
    {
        var scope = $"fm27ai.tir{GameStateReader.PullGen}.{instructionId}";
        var bound = false;
        return PrepareTeamScope(scope, instructionId, ref bound)
            ? BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue(
                $"{scope}.team.Tactic.SelectedTeamInstructionOption", ref bound))
            : null;
    }

    public static int? ReadPlayerInstruction(int slotIndex, int instructionId)
    {
        var scope = $"fm27ai.pir{GameStateReader.PullGen}.{slotIndex}.{instructionId}";
        var bound = false;
        return PreparePlayerScope(scope, slotIndex, instructionId, ref bound)
            ? BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue(
                $"{scope}.team.Tactic.SelectedPlayerInstruction", ref bound))
            : null;
    }

    public static string? TeamInstructionOptionName(int instructionId, int optionId)
    {
        var ignored = false;
        return OptionName(TeamCatalogue(ref ignored).FirstOrDefault(i => i.Id == instructionId)?.Options, optionId);
    }

    public static string? PlayerInstructionOptionName(int instructionId, int optionId)
    {
        var ignored = false;
        return OptionName(PlayerCatalogue(ref ignored).FirstOrDefault(i => i.Id == instructionId)?.Options, optionId);
    }

    private static bool PrepareTeamScope(string scope, int instructionId, ref bool newlyBound) =>
        BindingAccess.TrySetNode($"{scope}.Boolean", TypedValue.Create(true)) &&
        BindingAccess.TryCopyNode($"{scope}.team", "Human.Team", ref newlyBound) &&
        BindingAccess.TrySetIntNode($"{scope}.TeamInstructionID", instructionId);

    private static bool PreparePlayerScope(string scope, int slotIndex, int groupId, ref bool newlyBound) =>
        BindingAccess.TrySetNode($"{scope}.Boolean", TypedValue.Create(true)) &&
        BindingAccess.TryCopyNode($"{scope}.team", "Human.Team", ref newlyBound) &&
        BindingAccess.TrySetNode($"{scope}.InPossession", TypedValue.Create(groupId < FirstWithoutBall)) &&
        BindingAccess.TrySetIntNode($"{scope}.TeamSelectionIndex", slotIndex) &&
        BindingAccess.TrySetIntNode($"{scope}.PlayerInstructionGroupID", groupId);

    private static string OptionName(List<InstructionOptionSnapshot>? options, int? id) =>
        id is null ? string.Empty : options?.FirstOrDefault(o => o.Id == id.Value)?.Name ?? id.Value.ToString();

    private static List<InstructionCatalogue> TeamCatalogue(ref bool newlyBound)
    {
        lock (Gate)
        {
            if (_teamCatalogue is { Count: > 0 }) return _teamCatalogue;

            // Primary path: read directly from loaded Unity ScriptableObject asset (works from any screen).
            try
            {
                var assets = Resources.FindObjectsOfTypeAll<TacticTeamInstructionData>();
                if (assets is not null)
                {
                    var fromAsset = new List<InstructionCatalogue>();
                    var seen = new HashSet<int>();
                    foreach (var asset in assets)
                    {
                        var entries = asset?.m_storedDataEntryList;
                        if (entries is null) continue;
                        for (var i = 0; i < entries.Length; i++)
                        {
                            var entry = entries[i];
                            if (entry is null) continue;
                            var id = (int)entry.m_instructionID;
                            if (id <= 0 || !seen.Add(id)) continue;
                            var name = string.Empty;
                            try { name = BindingAccess.CleanRichText(entry.m_nameTranslationID.TranslatedString ?? string.Empty); } catch { }
                            if (string.IsNullOrWhiteSpace(name)) name = entry.m_instructionID.ToString();

                            var parsed = new List<InstructionOptionSnapshot>();
                            var optEntries = entry.m_instructionOptionEntries;
                            if (optEntries is not null)
                            {
                                for (var j = 0; j < optEntries.Length; j++)
                                {
                                    var opt = optEntries[j];
                                    if (opt is null) continue;
                                    var optId = (int)opt.m_optionID;
                                    var optName = string.Empty;
                                    try { optName = BindingAccess.CleanRichText(opt.m_nameTranslationID.TranslatedString ?? string.Empty); } catch { }
                                    if (string.IsNullOrWhiteSpace(optName)) optName = opt.m_optionID.ToString();
                                    parsed.Add(new InstructionOptionSnapshot { Id = optId, Name = optName });
                                }
                            }
                            if (parsed.Count > 0)
                                fromAsset.Add(new InstructionCatalogue(id, name, parsed));
                        }
                    }

                    if (fromAsset.Count > 0)
                    {
                        _teamCatalogue = fromAsset;
                        return fromAsset;
                    }
                }
            }
            catch { }

            var ids = TeamInstructionIds.Select(i => (i.Id, i.WithBall)).ToList();
            var built = new List<InstructionCatalogue>();
            foreach (var (id, _) in ids)
            {
                var scope = $"fm27ai.cat.ti{id}";
                if (!BindingAccess.TrySetIntNode($"{scope}.ID", id) ||
                    !BindingAccess.TryCopyNode($"{scope}.data", "data", ref newlyBound)) continue;
                var name = BindingAccess.TryReadOrBindString($"{scope}.data.TacticTeamInstruction.Name", ref newlyBound);
                var options = BindingAccess.TryReadOrBindString(
                    $"{scope}.data.TacticTeamInstruction.TeamInstructionOptionsList", ref newlyBound);
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(options)) continue;
                var parsed = new List<InstructionOptionSnapshot>();
                foreach (var option in options.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(option.Trim(), out var optionId)) continue;
                    var optionScope = $"fm27ai.cat.tio{optionId}";
                    if (!BindingAccess.TrySetIntNode($"{optionScope}.ID", optionId) ||
                        !BindingAccess.TryCopyNode($"{optionScope}.data", "data", ref newlyBound)) continue;
                    var optionName = BindingAccess.TryReadOrBindString(
                        $"{optionScope}.data.TacticTeamInstructionOption.Name", ref newlyBound);
                    if (string.IsNullOrWhiteSpace(optionName)) continue;
                    parsed.Add(new InstructionOptionSnapshot { Id = optionId, Name = optionName });
                }
                if (parsed.Count == 0) continue;
                built.Add(new InstructionCatalogue(id, name, parsed));
            }

            if (built.Count == ids.Count) _teamCatalogue = built;
            return built;
        }
    }

    private static List<InstructionCatalogue> PlayerCatalogue(ref bool newlyBound)
    {
        lock (Gate)
        {
            if (_playerCatalogue is { Count: > 0 }) return _playerCatalogue;

            // Primary path: read directly from loaded PlayerInstructionEntries ScriptableObject asset.
            try
            {
                var assets = Resources.FindObjectsOfTypeAll<global::PlayerInstructionEntries>();
                if (assets is not null)
                {
                    var fromAsset = new List<InstructionCatalogue>();
                    var seen = new HashSet<int>();
                    foreach (var asset in assets)
                    {
                        var groups = asset?.m_playerInstructionGroups;
                        if (groups is null) continue;
                        for (var i = 0; i < groups.Length; i++)
                        {
                            var grp = groups[i];
                            if (grp is null) continue;
                            var id = (int)grp.m_groupID;
                            if (id < 0 || !seen.Add(id)) continue;
                            var name = string.Empty;
                            try { name = BindingAccess.CleanRichText(grp.m_groupName.TranslatedString ?? string.Empty); } catch { }
                            if (string.IsNullOrWhiteSpace(name)) name = grp.m_groupID.ToString();

                            var parsed = new List<InstructionOptionSnapshot>();
                            var optEntries = grp.m_playerInstructionOptionEntries;
                            if (optEntries is not null)
                            {
                                for (var j = 0; j < optEntries.Length; j++)
                                {
                                    var opt = optEntries[j];
                                    if (opt is null) continue;
                                    var optId = (int)opt.m_instructionID;
                                    var optName = string.Empty;
                                    try { optName = BindingAccess.CleanRichText(opt.m_instructionTranslation.TranslatedString ?? string.Empty); } catch { }
                                    if (string.IsNullOrWhiteSpace(optName)) optName = opt.m_instructionID.ToString();
                                    parsed.Add(new InstructionOptionSnapshot { Id = optId, Name = optName });
                                }
                            }
                            if (parsed.Count > 0)
                            {
                                var ordered = parsed.Where(o => o.Id == 0).Concat(parsed.Where(o => o.Id != 0)).ToList();
                                fromAsset.Add(new InstructionCatalogue(id, name, ordered));
                            }
                        }
                    }

                    if (fromAsset.Count > 0)
                    {
                        _playerCatalogue = fromAsset;
                        return fromAsset;
                    }
                }
            }
            catch { }

            var built = new List<InstructionCatalogue>();
            for (var group = 0; group < PlayerInstructionGroups; group++)
            {
                var scope = $"fm27ai.cat.pic{group}";
                if (!BindingAccess.TrySetIntNode($"{scope}.PlayerInstructionGroupID", group) ||
                    !BindingAccess.TryCopyNode($"{scope}.data", "data", ref newlyBound)) continue;
                var name = BindingAccess.TryReadOrBindString(
                    $"{scope}.data.TacticPlayerInstructionGroup.Name", ref newlyBound);
                var options = BindingAccess.TryReadOrBindString(
                    $"{scope}.data.TacticPlayerInstructionGroup.PlayerInstructionGroupOptionsInt", ref newlyBound);
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(options)) continue;
                var parsed = new List<InstructionOptionSnapshot>();
                foreach (var option in options.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(option.Trim(), out var optionId)) continue;
                    var optionScope = $"fm27ai.cat.pio{group}_{optionId}";
                    if (!BindingAccess.TrySetIntNode($"{optionScope}.PlayerInstructionGroupID", group) ||
                        !BindingAccess.TrySetIntNode($"{optionScope}.playerinstructionoptionid", optionId) ||
                        !BindingAccess.TryCopyNode($"{optionScope}.data", "data", ref newlyBound)) continue;
                    var optionName = BindingAccess.TryReadOrBindString(
                        $"{optionScope}.data.TacticPlayerInstructionOption.Name", ref newlyBound);
                    if (string.IsNullOrWhiteSpace(optionName)) continue;
                    parsed.Add(new InstructionOptionSnapshot { Id = optionId, Name = optionName });
                }
                if (parsed.Count == 0) continue;
                // The game lists "Standard" last; it reads better first.
                var ordered = parsed.Where(o => o.Id == 0).Concat(parsed.Where(o => o.Id != 0)).ToList();
                built.Add(new InstructionCatalogue(group, name, ordered));
            }

            if (built.Count == PlayerInstructionGroups) _playerCatalogue = built;
            return built;
        }
    }
}
