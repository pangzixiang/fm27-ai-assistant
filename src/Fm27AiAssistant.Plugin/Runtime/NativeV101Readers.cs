using Fm27AiAssistant.Core.Domain;
using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Models;
using FM.UI;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Read-only native FM27 readers for v1.0.1 features:
/// set-piece takers, penalties, captains/stand-ins, weekly training styles,
/// coach assignments, mentoring groups, player trait actions, and opposition instructions.
/// Never switches pages or mutates game state.
/// </summary>
internal static class NativeV101Readers
{
    public const string SetPiecesPageGuid = "f222c8c1e9d78bd4e88e70cc14affc4d";
    public const string PenaltiesPageGuid = "5a5e958112d5df14792774bdd0a43e1e";
    public const string DynamicsPageGuid = "7d9c93953e66d3d468a7acd301e08618";
    public const string CaptainsPageGuid = "f60867965de3a7f4fbe75b641bee20af";
    public const string TrainingPageGuid = "ceb0e5333c8c69c448f04279129fdb38";
    public const string CoachAssignmentsPageGuid = "b134c6823f6d1784c97dfd072102c8dc";
    public const string MentoringPageGuid = "d4f349f49047bdb47a53216fa71298f3";
    public const string IndividualTrainingPageGuid = "41012275212b88b46957d71fc17c5876";
    public const string OppositionInstructionsPageGuid = "f3a5a1da7cb15294e8f54828aad36c42";

    private static readonly (string Key, string RecordName, string Label)[] CoachAreaDefs =
    [
        ("att_tact", "AttackingTacticalCategory", "Attacking Tactical"),
        ("att_tech", "AttackingTechnicalCategory", "Attacking Technical"),
        ("def_tact", "DefendingTacticalCategory", "Defending Tactical"),
        ("def_tech", "DefendingTechnicalCategory", "Defending Technical"),
        ("poss_tact", "PossessionTacticalCategory", "Possession Tactical"),
        ("poss_tech", "PossessionTechnicalCategory", "Possession Technical"),
        ("gk", "GoalkeepingCategory", "Goalkeeping"),
        ("fitness", "FitnessCategory", "Fitness"),
        ("set_pieces", "SetPiecesCategory", "Set Pieces")
    ];

    private static readonly (string Key, string BindingPath, string Label)[] PenaltyRuleDefs =
    [
        ("allow_two_goals", "setpiece.PenaltyAllowTwoGoalsScorers", "Allow player who has scored 2 goals to take penalty"),
        ("change_already_taken", "setpiece.PenaltyChangeAlreadyTaken", "Change taker if player has already taken a penalty"),
        ("change_if_missed", "setpiece.PenaltyChangeIfMissed", "Change taker if player has already missed a penalty")
    ];

    private static readonly (string Key, string BindingPath)[] OppositionColumnDefs =
    [
        ("marking", "tactic.oppositionplayermarking"),
        ("pressing", "tactic.oppositionplayerpressingtrigger"),
        ("tackling", "tactic.oppositionplayertackling"),
        ("foot", "tactic.oppositionplayershowontofoot")
    ];

    private static readonly string[] MentoringPlaces =
        ["MentoringGroupPlayerOne", "MentoringGroupPlayerTwo", "MentoringGroupPlayerThree"];

    // ------------------------------------------------------------------ 1. Set Piece Takers

    public static SetPieceTakersSnapshot ReadSetPieceTakers(string? requestedKind, out bool newlyBound)
    {
        newlyBound = false;
        var elements = NativeUiTableHelper.AllElements();

        var activeKind = NativeScreenNavigation.ActiveSetPieceKind();
        if (!string.IsNullOrWhiteSpace(requestedKind) &&
            !string.Equals(activeKind, requestedKind, StringComparison.OrdinalIgnoreCase))
            return new SetPieceTakersSnapshot
            {
                ActiveKind = activeKind, IsOpen = false,
                Error = $"Use navigate_to_screen(screen=set_piece_takers, kind={requestedKind}) first."
            };

        var tables = NativeUiTableHelper.FindStreamedTablesByEvent("SetPieceTakerMove", elements);
        if (tables.Count == 0)
        {
            return new SetPieceTakersSnapshot
            {
                ActiveKind = activeKind,
                IsOpen = false,
                Error = "Set Piece Takers tables are not open on screen."
            };
        }

        var tablePointers = tables.Select(t => t.Pointer).ToHashSet();
        var tempRoot = NativeUiTableHelper.NextTempRoot("sptakers");
        var rightList = new List<(int Index, SetPieceTakerItemSnapshot Item)>();
        var leftList = new List<(int Index, SetPieceTakerItemSnapshot Item)>();

        var idx = 0;
        foreach (var (row, table, viewIndex) in NativeUiTableHelper.LaidRows(elements))
        {
            if (!tablePointers.Contains(table.Pointer)) continue;
            TypedValue? item;
            try { item = table.GetItemFromView(viewIndex)?.TryCast<TypedValue>(); }
            catch { continue; }
            if (item is null || item.IsNull) continue;

            var path = $"{tempRoot}.{idx++}";
            if (!NativeUiTableHelper.TryBindAndReadTempProps(item, path,
                    ["Index", "SetPieceSide", "Player.Name", "Player.UniqueId"], out var fields, ref newlyBound))
                continue;

            var name = fields.GetValueOrDefault("Player.Name", string.Empty);
            if (string.IsNullOrWhiteSpace(name))
                name = ReadPrimaryTextInRow(row);
            var side = fields.GetValueOrDefault("SetPieceSide", string.Empty);
            var order = int.TryParse(fields.GetValueOrDefault("Index"), out var n) ? n : viewIndex;
            int? playerId = int.TryParse(fields.GetValueOrDefault("Player.UniqueId"), out var pid) ? pid : null;

            var entry = new SetPieceTakerItemSnapshot { Order = order + 1, Name = name, PlayerId = playerId };
            if (side == "1") rightList.Add((order, entry));
            else if (side == "0") leftList.Add((order, entry));
            else
            {
                // Fallback by table index when SetPieceSide is still warming up.
                if (tables.Count >= 2 && table.Pointer == tables[0].Pointer) rightList.Add((order, entry));
                else leftList.Add((order, entry));
            }
        }

        var sides = new List<SetPieceTakerSideSnapshot>
        {
            new()
            {
                Side = "right",
                Takers = rightList.OrderBy(x => x.Index)
                    .Select((x, i) => x.Item with { Order = i + 1 }).ToList()
            },
            new()
            {
                Side = "left",
                Takers = leftList.OrderBy(x => x.Index)
                    .Select((x, i) => x.Item with { Order = i + 1 }).ToList()
            }
        };

        return new SetPieceTakersSnapshot
        {
            ActiveKind = activeKind,
            Sides = sides,
            IsOpen = true
        };
    }

    // ------------------------------------------------------------------ 2. Penalties

    public static PenaltiesSnapshot ReadPenalties(out bool newlyBound)
    {
        newlyBound = false;
        var elements = NativeUiTableHelper.AllElements();

        var rules = new List<PenaltyRuleSnapshot>();
        var checkboxesByPath = new Dictionary<string, SICheckBox>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in elements)
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var box = e.TryCast<SICheckBox>();
            if (box is null) continue;
            string binds;
            try { binds = box.SelectionBinding?.Path ?? string.Empty; }
            catch { continue; }
            if (binds.Length > 0 && !checkboxesByPath.ContainsKey(binds))
                checkboxesByPath[binds] = box;
        }

        foreach (var def in PenaltyRuleDefs)
        {
            if (checkboxesByPath.TryGetValue(def.BindingPath, out var box))
            {
                bool on;
                try { on = box.value; } catch { on = false; }
                rules.Add(new PenaltyRuleSnapshot { Key = def.Key, Label = def.Label, Enabled = on });
            }
        }

        // Find penalty takers from SetPieceReference (via EventFmxAddPenaltyTakersToArea button's Target)
        // or fallback to the StreamedTable sending PenaltyCandidatesMove.
        var takers = new List<PenaltyTakerSnapshot>();
        TypedValue? setPieceTarget = null;
        foreach (var e in elements)
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            if (e.TryCast<SIButton>() is not { } btn) continue;
            foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(btn))
            {
                if (!NativeUiTableHelper.EventMatches(ctx, "EventFmxAddPenaltyTakersToArea")) continue;
                setPieceTarget = NativeUiTableHelper.ReadEventTargetHandlerValue(ctx);
                if (setPieceTarget is not null) break;
            }
            if (setPieceTarget is not null) break;
        }

        var penaltyTable = NativeUiTableHelper.FindStreamedTablesByEvent("PenaltyCandidatesMove", elements).FirstOrDefault();
        var isOpen = rules.Count > 0 || setPieceTarget is not null || penaltyTable is not null;
        if (!isOpen)
        {
            return new PenaltiesSnapshot
            {
                IsOpen = false,
                Error = "FM27's Penalties page is not open."
            };
        }

        if (setPieceTarget is not null)
        {
            var root = NativeUiTableHelper.NextTempRoot("penalties");
            if (BindingAccess.TrySetNode(root, setPieceTarget))
            {
                var rows = BindingAccess.TryPullList($"{root}.SetPiecePenaltyTakersList", $"{root}.list",
                    ["Player.Name", "Player.UniqueId"], ref newlyBound, maxItems: 30);
                for (var i = 0; i < rows.Count; i++)
                {
                    var name = rows[i].GetValueOrDefault("Player.Name", string.Empty);
                    int? pid = int.TryParse(rows[i].GetValueOrDefault("Player.UniqueId"), out var id) ? id : null;
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        takers.Add(new PenaltyTakerSnapshot
                        {
                            Order = i + 1,
                            Name = name,
                            PlayerId = pid
                        });
                    }
                }
            }
        }

        if (takers.Count == 0 && penaltyTable is not null)
        {
            var root = NativeUiTableHelper.NextTempRoot("penrows");
            var laid = new List<(int ViewIndex, PenaltyTakerSnapshot Item)>();
            foreach (var (row, table, viewIndex) in NativeUiTableHelper.LaidRows(elements))
            {
                if (table.Pointer != penaltyTable.Pointer) continue;
                TypedValue? item;
                try { item = table.GetItemFromView(viewIndex)?.TryCast<TypedValue>(); }
                catch { continue; }
                string name = string.Empty;
                int? pid = null;
                if (item is { IsNull: false } &&
                    NativeUiTableHelper.TryBindAndReadTempProps(item, $"{root}.{viewIndex}",
                        ["Player.Name", "Player.UniqueId", "Name", "UniqueId"], out var fields, ref newlyBound))
                {
                    name = fields.GetValueOrDefault("Player.Name", fields.GetValueOrDefault("Name", string.Empty));
                    if (int.TryParse(fields.GetValueOrDefault("Player.UniqueId") ?? fields.GetValueOrDefault("UniqueId"), out var id))
                        pid = id;
                }
                if (string.IsNullOrWhiteSpace(name)) name = ReadPrimaryTextInRow(row);
                if (!string.IsNullOrWhiteSpace(name))
                    laid.Add((viewIndex, new PenaltyTakerSnapshot { Order = viewIndex + 1, Name = name, PlayerId = pid }));
            }
            takers = laid.OrderBy(x => x.ViewIndex).Select((x, i) => x.Item with { Order = i + 1 }).ToList();
        }

        return new PenaltiesSnapshot
        {
            Takers = takers,
            Rules = rules,
            IsOpen = true
        };
    }

    // ------------------------------------------------------------------ 3. Captains & Stand-Ins

    internal static SIDropdown? FindCaptainDropdown(string sourceSuffix)
    {
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.TryCast<SIDropdown>() is not { } dropdown || !NativeUiTableHelper.IsShown(dropdown)) continue;
            if (NativeUiTableHelper.EnumerateEventContexts(dropdown).Any(ctx =>
                NativeUiTableHelper.ReadEventSourcePath(ctx)?.Contains(sourceSuffix, StringComparison.OrdinalIgnoreCase) == true))
                return dropdown;
        }
        return null;
    }

    internal static bool IsCaptainSelectorMounted() => FindCaptainDropdown(".ChangeCaptain") is not null;

    internal static List<CaptainChoice> ReadCaptainChoices(SIDropdown dropdown)
    {
        var result = new List<CaptainChoice>();
        if (dropdown.m_choices is not { } choices) return result;
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            var label = BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(choice)).Trim();
            if (label.Length == 0) continue;
            result.Add(new CaptainChoice(i, CaptainChoiceRules.Name(label), label,
                !GameActionExecutor.IsDropdownChoiceDisabled(choice) &&
                !label.Contains("不可用") && !label.Contains("Unavailable", StringComparison.OrdinalIgnoreCase)));
        }
        return result;
    }

    public static CaptainsSnapshot ReadCaptains(out bool newlyBound)
    {
        newlyBound = false;
        var captainName = BindingAccess.TryReadOrBindString("Human.Team.Captain.Name", ref newlyBound);
        var captainIdText = BindingAccess.TryReadOrBindString("Human.Team.Captain.UniqueId", ref newlyBound);
        var viceName = BindingAccess.TryReadOrBindString("Human.Team.ViceCaptain.Name", ref newlyBound);
        var viceIdText = BindingAccess.TryReadOrBindString("Human.Team.ViceCaptain.UniqueId", ref newlyBound);

        int? captainId = int.TryParse(captainIdText, out var cid) ? cid : null;
        int? viceId = int.TryParse(viceIdText, out var vid) ? vid : null;

        var elements = NativeUiTableHelper.AllElements();
        var isPageOpen = false;
        var canChangeCaptain = false;
        var canChangeVice = false;
        var canQuickPick = false;
        var captainCandidates = new List<CaptainChoice>();
        var viceCandidates = new List<CaptainChoice>();
        string? standInTablePath = null;

        foreach (var e in elements)
        {
            try
            {
                if (!NativeUiTableHelper.IsShown(e)) continue;
                foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(e))
                {
                    var page = NativeUiTableHelper.ReadEventPageGuid(ctx);
                    var source = NativeUiTableHelper.ReadEventSourcePath(ctx) ?? string.Empty;

                    if (string.Equals(page, CaptainsPageGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        if (NativeUiTableHelper.EventMatches(ctx, "EventFmxAddCandidatesToCaptainStandin"))
                            isPageOpen = true;
                        if (NativeUiTableHelper.EventMatches(ctx, "EventFmxCaptainQuickPick") && e.enabledInHierarchy)
                            canQuickPick = true;
                        if (NativeUiTableHelper.EventMatches(ctx, "EventFmxSetPieceCaptainCandidatesRemove") && source.Length > 0)
                        {
                            isPageOpen = true;
                            standInTablePath ??= source;
                        }
                    }

                    if (source.Contains(".ChangeCaptain", StringComparison.OrdinalIgnoreCase) &&
                        e.TryCast<SIDropdown>() is { enabledInHierarchy: true } capDd)
                    {
                        isPageOpen = true;
                        canChangeCaptain = true;
                        if (captainCandidates.Count == 0)
                            captainCandidates = ReadCaptainChoices(capDd);
                    }
                    else if (source.Contains(".ChangeViceCaptain", StringComparison.OrdinalIgnoreCase) &&
                             e.TryCast<SIDropdown>() is { enabledInHierarchy: true } viceDd)
                    {
                        isPageOpen = true;
                        canChangeVice = true;
                        if (viceCandidates.Count == 0)
                            viceCandidates = ReadCaptainChoices(viceDd);
                    }
                }
            }
            catch { }
        }

        var standIns = new List<CaptainStandInSnapshot>();
        if (!string.IsNullOrWhiteSpace(standInTablePath))
        {
            for (var n = 0; n < 8; n++)
            {
                var itemPath = $"{standInTablePath}.Items.{n}";
                var uidText = BindingAccess.TryReadOrBindString($"{itemPath}.binding.Player.UniqueId", ref newlyBound);
                var name = BindingAccess.TryReadOrBindString($"{itemPath}.binding.Player.Name", ref newlyBound);
                var rankText = BindingAccess.TryReadOrBindString($"{itemPath}.Index", ref newlyBound);
                if (string.IsNullOrWhiteSpace(uidText) && string.IsNullOrWhiteSpace(name)) continue;
                standIns.Add(new CaptainStandInSnapshot
                {
                    Rank = int.TryParse(rankText, out var r) ? r : n + 1,
                    Name = name ?? string.Empty,
                    PlayerId = int.TryParse(uidText, out var pid) ? pid : null
                });
            }
            standIns = standIns.OrderBy(s => s.Rank).ToList();
        }

        return new CaptainsSnapshot
        {
            CaptainName = string.IsNullOrWhiteSpace(captainName) ? null : captainName,
            CaptainId = captainId,
            ViceCaptainName = string.IsNullOrWhiteSpace(viceName) ? null : viceName,
            ViceCaptainId = viceId,
            StandIns = standIns,
            IsPageOpen = isPageOpen,
            CanChangeCaptain = canChangeCaptain,
            CanChangeViceCaptain = canChangeVice,
            CanQuickPickStandIns = canQuickPick,
            CaptainCandidates = captainCandidates.Select(c => StripParenthetical(c.Label)).ToList(),
            CaptainChoices = captainCandidates,
            ViceCaptainCandidates = viceCandidates.Select(c => StripParenthetical(c.Label)).ToList(),
            ViceCaptainChoices = viceCandidates
        };
    }

    // ------------------------------------------------------------------ 4. Training Week Styles

    public static TrainingWeekStylesSnapshot ReadTrainingWeekStyles(out bool newlyBound)
    {
        newlyBound = false;
        var elements = NativeUiTableHelper.AllElements();

        // Each week row on Training Overview has session buttons sending EventFmxBeginTrainingWeekEditFromCard
        // and a nearby SIFloatingPopupWidget named TrainingScheduleSelectorPopup.
        var byPopupPtr = new Dictionary<IntPtr, (string WeekStart, string Title, bool Editable)>();
        var tempRoot = NativeUiTableHelper.NextTempRoot("weekstyle");
        var idx = 0;

        foreach (var e in elements)
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var btn = e.TryCast<SIButton>();
            if (btn is null) continue;

            TypedValue? sentVal = null;
            foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(btn))
            {
                if (!NativeUiTableHelper.EventMatches(ctx, "EventFmxBeginTrainingWeekEditFromCard")) continue;
                sentVal = NativeUiTableHelper.ReadEventSentValue(ctx)?.Value;
                if (sentVal is not null) break;
            }
            if (sentVal is null) continue;

            var popup = FindNearbyPopup(btn, "TrainingScheduleSelectorPopup");
            if (popup is null) continue;

            var titleEl = NativeUiTableHelper.FindDescendantNamed(popup, "Title", 12)?.TryCast<TextElement>();
            var title = NativeUiTableHelper.ReadPlainText(titleEl);
            bool editable;
            try { editable = popup.enabledInHierarchy; } catch { editable = false; }

            var dateText = string.Empty;
            if (NativeUiTableHelper.TryBindAndReadTempProps(sentVal, $"{tempRoot}.{idx++}", ["Date"], out var fields, ref newlyBound))
            {
                var rawDate = fields.GetValueOrDefault("Date", string.Empty);
                dateText = NormalizeToMonday(rawDate);
            }

            if (!byPopupPtr.TryGetValue(popup.Pointer, out var existing) ||
                (string.IsNullOrEmpty(existing.WeekStart) && !string.IsNullOrEmpty(dateText)))
            {
                byPopupPtr[popup.Pointer] = (dateText, title, editable);
            }
        }

        // Also check if any TrainingScheduleSelectorPopup is visible even if session buttons didn't expose Date yet.
        if (byPopupPtr.Count == 0)
        {
            foreach (var e in elements)
            {
                if (!NativeUiTableHelper.IsShown(e) || e.name != "TrainingScheduleSelectorPopup") continue;
                if (e.TryCast<SIFloatingPopupWidget>() is not { } popup) continue;
                var titleEl = NativeUiTableHelper.FindDescendantNamed(popup, "Title", 12)?.TryCast<TextElement>();
                var title = NativeUiTableHelper.ReadPlainText(titleEl);
                bool editable;
                try { editable = popup.enabledInHierarchy; } catch { editable = false; }
                byPopupPtr[popup.Pointer] = (string.Empty, title, editable);
            }
        }

        // If the schedule selector popup is already open, also read its currently visible schedule options.
        var catalog = new List<TrainingScheduleOptionSnapshot>();
        var optIdx = 0;
        foreach (var e in elements)
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var btn = e.TryCast<SIButton>();
            if (btn is null || !NativeUiTableHelper.ElementHasEvent(btn, "EventFmxConfirmTrainingSchedule")) continue;
            var rowInfo = NativeUiTableHelper.RowOf(btn);
            if (rowInfo is null) continue;
            TypedValue? item;
            try { item = rowInfo.Value.Table.GetItemFromView(rowInfo.Value.Index)?.TryCast<TypedValue>(); }
            catch { continue; }
            if (item is null || item.IsNull) continue;

            var path = $"{tempRoot}.opt.{optIdx++}";
            if (!NativeUiTableHelper.TryBindAndReadTempProps(item, path,
                    ["ScheduleIndex", "DescriptionShort", "Description", "Recommended", "ScheduleCategory.PropertyValue", "ScheduleCategory.DisplayValue"],
                    out var fields, ref newlyBound))
                continue;
            var catId = fields.GetValueOrDefault("ScheduleCategory.PropertyValue", string.Empty);
            var catName = fields.GetValueOrDefault("ScheduleCategory.DisplayValue", catId);
            var schedIdx = fields.GetValueOrDefault("ScheduleIndex", string.Empty);
            var name = fields.GetValueOrDefault("DescriptionShort", string.Empty);
            if (string.IsNullOrWhiteSpace(name)) continue;
            catalog.Add(new TrainingScheduleOptionSnapshot
            {
                Id = catId.Length > 0 && schedIdx.Length > 0 ? $"{catId}.{schedIdx}" : schedIdx,
                Category = catName,
                Name = name,
                Description = fields.GetValueOrDefault("Description"),
                Recommended = string.Equals(fields.GetValueOrDefault("Recommended"), "True", StringComparison.OrdinalIgnoreCase)
            });
        }

        if (byPopupPtr.Count == 0 && catalog.Count == 0)
        {
            return new TrainingWeekStylesSnapshot
            {
                IsPageOpen = false,
                Error = "FM27's Training Overview page is not open."
            };
        }

        var weeks = byPopupPtr.Values
            .OrderBy(w => w.WeekStart, StringComparer.Ordinal)
            .Select(w => new TrainingWeekStyleItemSnapshot
            {
                WeekStartDate = w.WeekStart,
                CurrentStyle = w.Title,
                Editable = w.Editable
            })
            .ToList();

        return new TrainingWeekStylesSnapshot
        {
            Weeks = weeks,
            VisibleCatalogOptions = catalog,
            IsPageOpen = true
        };
    }

    // ------------------------------------------------------------------ 5. Coach Assignments

    public static CoachAssignmentsSnapshot ReadCoachAssignments(out bool newlyBound)
    {
        newlyBound = false;
        var elements = NativeUiTableHelper.AllElements();

        // Check buttons first for Auto-Assign / Clear All and to confirm page presence.
        var canAutoAssign = false;
        var canClearAll = false;
        var hasCoachButtons = false;
        foreach (var e in elements)
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var btn = e.TryCast<SIButton>();
            if (btn is null) continue;
            if (NativeUiTableHelper.ElementHasEvent(btn, "EventFmxAssistantAssignCoaches"))
            {
                hasCoachButtons = true;
                if (btn.enabledInHierarchy) canAutoAssign = true;
            }
            if (NativeUiTableHelper.ElementHasEvent(btn, "EventFmxClearCoaches"))
            {
                hasCoachButtons = true;
                if (btn.enabledInHierarchy) canClearAll = true;
            }
        }

        // Read area workload and lead coach ratings from CoachAssignments binding node.
        var workloadByRecord = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var leadByRecord = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, node) in BindingAccess.WalkTree(30000))
        {
            if (!string.Equals(node.Name, "CoachAssignments", StringComparison.Ordinal)) continue;
            if (node.Value?.Get()?.TryCast<DynamicReference>() is not { } record) continue;
            ReadCategoryNumbers(BindingAccess.TryGetDynamicProperty(record, "CoachWorkload")?.Get()?.TryCast<DynamicReference>(), workloadByRecord);
            ReadCategoryNumbers(BindingAccess.TryGetDynamicProperty(record, "LeadCoachRating")?.Get()?.TryCast<DynamicReference>(), leadByRecord);
            if (workloadByRecord.Count > 0) break;
        }

        // Walk form anchored at Person.Name (up 14 levels), selecting the container with the most controls.
        List<FormEntry>? bestItems = null;
        foreach (var e in elements)
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var t = e.TryCast<TextElement>();
            if (t is null || !string.Equals(NativeUiTableHelper.TextBindingPath(t), "Person.Name", StringComparison.Ordinal))
                continue;

            var root = e;
            for (var up = 0; up < 14 && root.hierarchy.parent is not null; up++)
                root = root.hierarchy.parent;

            var items = CollectFormEntries(root);
            if (bestItems is null || items.Count > bestItems.Count) bestItems = items;
        }

        var coaches = new List<CoachAssignmentRowSnapshot>();
        var starsByUnmapped = new Dictionary<string, int>(StringComparer.Ordinal);
        if (bestItems is not null)
        {
            foreach (var item in bestItems)
            {
                if (item.Kind == "stars" && !string.IsNullOrEmpty(item.RawValue) && !starsByUnmapped.ContainsKey(item.RawValue))
                    starsByUnmapped[item.RawValue] = item.HalfStars;
            }

            var i = bestItems.FindIndex(x => x.Kind == "text" && string.Equals(x.Path, "Person.Name", StringComparison.Ordinal));
            while (i >= 0 && i < bestItems.Count &&
                   bestItems[i].Kind == "text" &&
                   string.Equals(bestItems[i].Path, "Person.Name", StringComparison.Ordinal))
            {
                if (i + 1 >= bestItems.Count || bestItems[i + 1].Kind != "text") break;
                var coachName = bestItems[i].Text;
                var coachRole = bestItems[i + 1].Text;
                i += 2;

                var cellsByRecord = new Dictionary<string, CoachAssignmentCellSnapshot>(StringComparer.OrdinalIgnoreCase);
                while (i + 1 < bestItems.Count && bestItems[i].Kind == "checkbox")
                {
                    var box = bestItems[i];
                    var stars = bestItems[i + 1];
                    if (stars.Kind != "stars") break;
                    if (!string.IsNullOrWhiteSpace(box.HeldAs))
                    {
                        var areaKey = CoachAreaDefs.FirstOrDefault(a =>
                            a.RecordName.Equals(box.HeldAs, StringComparison.OrdinalIgnoreCase)).Key ?? box.HeldAs;
                        cellsByRecord[box.HeldAs] = new CoachAssignmentCellSnapshot
                        {
                            AreaKey = areaKey,
                            Assigned = box.Checked,
                            Enabled = box.Enabled,
                            Stars = stars.HalfStars / 2.0
                        };
                    }
                    i += 2;
                }

                if (cellsByRecord.Count > 0)
                {
                    var orderedCells = CoachAreaDefs
                        .Where(a => cellsByRecord.ContainsKey(a.RecordName))
                        .Select(a => cellsByRecord[a.RecordName])
                        .ToList();
                    coaches.Add(new CoachAssignmentRowSnapshot
                    {
                        Name = coachName,
                        Role = coachRole,
                        Areas = orderedCells
                    });
                }
            }
        }

        var isOpen = coaches.Count > 0 || (hasCoachButtons && workloadByRecord.Count > 0);
        if (!isOpen)
        {
            return new CoachAssignmentsSnapshot
            {
                IsPageOpen = false,
                Error = "FM27's Coach Assignments page is not open."
            };
        }

        var areas = CoachAreaDefs.Select(def =>
        {
            int? wCode = workloadByRecord.TryGetValue(def.RecordName, out var wRaw) && int.TryParse(wRaw, out var wn) ? wn : null;
            var wWord = wCode switch
            {
                0 => "No load",
                1 => "Light",
                2 => "Average",
                3 => "Heavy",
                >= 4 => "Very heavy",
                _ => string.Empty
            };
            var halfStars = leadByRecord.TryGetValue(def.RecordName, out var leadRaw) &&
                            starsByUnmapped.TryGetValue(leadRaw, out var hs) ? hs : 0;
            return new CoachAreaSummarySnapshot
            {
                Key = def.Key,
                RecordName = def.RecordName,
                Label = def.Label,
                Workload = wWord,
                WorkloadCode = wCode,
                LeadStars = halfStars / 2.0
            };
        }).ToList();

        return new CoachAssignmentsSnapshot
        {
            Areas = areas,
            Coaches = coaches,
            CanAutoAssign = canAutoAssign,
            CanClearAll = canClearAll,
            IsPageOpen = true
        };
    }

    // ------------------------------------------------------------------ 6. Mentoring Groups

    internal const string MentoringGroupRoot = "fm27ai.mentoring.groups";

    public static MentoringGroupsSnapshot ReadMentoringGroups(out bool newlyBound, bool includeControls = true)
    {
        newlyBound = false;
        const string tempRoot = MentoringGroupRoot;
        int? count = null;
        var incomplete = false;
        var ids = new HashSet<int>();
        var rawGroups = BindingAccess.TryPullList("Human.Team.MentoringGroups", tempRoot, ["Name", "Count"],
            ref newlyBound, maxItems: 20, reportCount: n => count = n);

        var groups = new List<MentoringGroupSnapshot>();
        for (var i = 0; i < rawGroups.Count; i++)
        {
            var rowPath = rawGroups[i].GetValueOrDefault("_row", $"{tempRoot}.{i}");
            var groupName = rawGroups[i].GetValueOrDefault("Name", string.Empty);
            var members = new List<MentoringMemberSnapshot>();
            foreach (var place in MentoringPlaces)
            {
                var uidText = BindingAccess.TryReadOrBindString($"{rowPath}.{place}.UniqueId", ref newlyBound);
                var pName = BindingAccess.TryReadOrBindString($"{rowPath}.{place}.Name", ref newlyBound);
                var personality = BindingAccess.TryReadOrBindString($"{rowPath}.{place}.Personality", ref newlyBound);
                if (string.IsNullOrWhiteSpace(uidText) && string.IsNullOrWhiteSpace(pName)) continue;
                members.Add(new MentoringMemberSnapshot
                {
                    PlayerId = int.TryParse(uidText, out var pid) ? pid : null,
                    Name = pName ?? string.Empty,
                    Personality = personality ?? string.Empty
                });
            }
            // Cancel can leave an actual empty group behind. Expose it only if
            // a zero count was observed independently of the three lazy slots.
            var knownCount = int.TryParse(rawGroups[i].GetValueOrDefault("Count"), out var memberCount);
            var emptyConfirmed = false;
            if (members.Count == 0)
            {
                emptyConfirmed = knownCount ? memberCount == 0 :
                    BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue($"{rowPath}.Players", ref newlyBound))?.Count == 0;
                if (!emptyConfirmed) incomplete = true;
            }
            else if ((knownCount && memberCount != members.Count) ||
                members.Any(m => m.PlayerId is not > 0 || !ids.Add(m.PlayerId.Value)))
                incomplete = true;
            groups.Add(new MentoringGroupSnapshot
            {
                Index = i,
                Name = groupName,
                EmptyConfirmed = emptyConfirmed,
                Members = members
            });
        }

        // Check whether FM27's Mentoring page controls are currently open.
        var isPageOpen = false;
        var canAddGroup = false;
        var canAutoAssign = false;
        foreach (var e in includeControls ? NativeUiTableHelper.AllElements() : [])
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            if (e.TryCast<SIRadioGroup>() is { } radio)
            {
                try
                {
                    if (string.Equals(radio.SelectionBinding?.Path, "selectedmentoringgroup", StringComparison.OrdinalIgnoreCase))
                        isPageOpen = true;
                }
                catch { }
            }
            if (!e.enabledInHierarchy) continue;
            foreach (var ctx in NativeUiTableHelper.EnumerateEventContexts(e))
            {
                var page = NativeUiTableHelper.ReadEventPageGuid(ctx);
                if (!string.Equals(page, MentoringPageGuid, StringComparison.OrdinalIgnoreCase)) continue;
                if (NativeUiTableHelper.EventMatches(ctx, "EventFmxAddMentoringGroup"))
                {
                    isPageOpen = true;
                    canAddGroup = true;
                }
                if (NativeUiTableHelper.EventMatches(ctx, "SpeakToAction") || NativeUiTableHelper.ReadEventSpeakToActionValue(ctx) is not null)
                {
                    isPageOpen = true;
                    canAutoAssign = true;
                }
            }
        }

        return new MentoringGroupsSnapshot
        {
            Groups = groups,
            Error = count != groups.Count || groups.Any(g => string.IsNullOrWhiteSpace(g.Name))
                ? "师徒小组列表未完整读取，请在师徒指导页重新核实。"
                : incomplete ? "师徒小组成员编号或人数尚未完整读取，请在师徒指导页核实。" : null,
            IsPageOpen = isPageOpen,
            CanAddGroup = canAddGroup,
            CanAutoAssign = canAutoAssign
        };
    }

    // ------------------------------------------------------------------ 7. Player Traits (ActionsBar)

    public static async Task<PlayerTraitsSnapshot> ReadPlayerTraitsAsync(string? playerQuery, CancellationToken ct)
    {
        var openCheck = await MainThreadDispatcher.RunAsync(() =>
        {
            NativeContextMenuHelper.CloseMenu();
            var menu = NativeContextMenuHelper.FindActionsMenu("ActionsBar");
            if (menu is null) return (Found: false, PlayerName: (string?)null, PlayerId: (int?)null);
            var (pName, pId) = TryReadFocusedPlayerIdentity();
            var opened = NativeContextMenuHelper.TryOpenMenu(menu);
            return (Found: opened, PlayerName: pName, PlayerId: pId);
        }, ct);

        if (!openCheck.Found)
        {
            return new PlayerTraitsSnapshot
            {
                PlayerName = openCheck.PlayerName ?? playerQuery,
                PlayerId = openCheck.PlayerId,
                IsPageOpen = false,
                Error = "No #ActionsBar menu is open on screen. Open the player's Development > Training page first."
            };
        }

        try
        {
            var entries = new List<NativeMenuEntry>();
            var previousKey = string.Empty;
            var stopAt = Environment.TickCount64 + 3500;
            while (Environment.TickCount64 < stopAt)
            {
                await Task.Delay(220, ct);
                entries = await MainThreadDispatcher.RunAsync(NativeContextMenuHelper.ReadOpenMenuEntries, ct);
                var key = string.Join("|", entries.Select(e => e.Path));
                if (entries.Count > 0 && key == previousKey) break;
                previousKey = key;
            }

            var (teachable, removable, stop) = ClassifyTraitEntries(entries);
            var hasTraitActions = teachable.Count > 0 || removable.Count > 0 || stop is not null;
            if (!hasTraitActions)
            {
                return new PlayerTraitsSnapshot
                {
                    PlayerName = openCheck.PlayerName ?? playerQuery,
                    PlayerId = openCheck.PlayerId,
                    IsPageOpen = false,
                    Error = "The open #ActionsBar menu has no PersonTrainingNewPreferredMove entries. Make sure you are on the player's Development > Training page."
                };
            }

            return new PlayerTraitsSnapshot
            {
                PlayerName = openCheck.PlayerName ?? playerQuery,
                PlayerId = openCheck.PlayerId,
                CurrentTraining = stop?.Shown,
                RemovableTraits = removable.Select(e => new PlayerTraitOptionSnapshot
                {
                    Name = e.Name,
                    Shown = e.Shown,
                    Category = FolderCategoryOf(e.Path),
                    Path = e.Path
                }).ToList(),
                TeachableTraits = teachable.Select(e => new PlayerTraitOptionSnapshot
                {
                    Name = e.Name,
                    Shown = e.Shown,
                    Category = FolderCategoryOf(e.Path),
                    Path = e.Path
                }).ToList(),
                IsPageOpen = true
            };
        }
        finally
        {
            try { await MainThreadDispatcher.RunAsync(NativeContextMenuHelper.CloseMenu, CancellationToken.None); }
            catch { }
        }
    }

    internal static (List<NativeMenuEntry> Teachable, List<NativeMenuEntry> Removable, NativeMenuEntry? Stop)
        ClassifyTraitEntries(List<NativeMenuEntry> entries)
    {
        var moves = entries
            .Where(e => string.Equals(e.Action, "PersonTrainingNewPreferredMove", StringComparison.OrdinalIgnoreCase) && !e.IsFolder)
            .ToList();
        static int Depth(string path) => path.Count(c => c == '>');
        static string Top(string path) => path.Split('>')[0];

        var topsWithSubfolders = entries
            .Where(e => e.IsFolder && Depth(e.Path) >= 1)
            .Select(e => Top(e.Path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var teachable = moves.Where(e => e.Enabled && Depth(e.Path) >= 2).ToList();
        var removable = moves.Where(e => e.Enabled && Depth(e.Path) == 1 && !topsWithSubfolders.Contains(Top(e.Path))).ToList();
        var stop = moves.FirstOrDefault(e => Depth(e.Path) == 0);
        return (teachable, removable, stop);
    }

    // ------------------------------------------------------------------ 8. Opposition Instructions

    public static OppositionInstructionsSnapshot ReadOppositionInstructions(out bool newlyBound)
    {
        newlyBound = false;
        var nextComp = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.Competition.Name", ref newlyBound);
        var nextHome = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.HomeTeam.Name", ref newlyBound);
        var nextAway = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.AwayTeam.Name", ref newlyBound);
        var myClub = BindingAccess.TryReadOrBindString("Human.Team.Name", ref newlyBound)
                     ?? BindingAccess.TryReadOrBindString("Human.Club.Name", ref newlyBound);
        var isFriendlyText = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.IsFriendly", ref newlyBound);

        var hasNextMatch = !string.IsNullOrWhiteSpace(nextComp) || !string.IsNullOrWhiteSpace(nextHome) || !string.IsNullOrWhiteSpace(nextAway);
        var isFriendly = string.Equals(isFriendlyText, "True", StringComparison.OrdinalIgnoreCase) ||
                         (nextComp is not null && (nextComp.Contains("Friendly", StringComparison.OrdinalIgnoreCase) ||
                                                   nextComp.Contains("友谊赛", StringComparison.Ordinal)));
        var nextOpponent = !string.IsNullOrWhiteSpace(myClub) && string.Equals(nextHome, myClub, StringComparison.OrdinalIgnoreCase)
            ? nextAway
            : nextHome;

        var elements = NativeUiTableHelper.AllElements();

        var canApplyAdvice = false;
        var canClear = false;
        foreach (var e in elements)
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var btn = e.TryCast<SIButton>();
            if (btn is null) continue;
            if (string.Equals(btn.name, "ApplyAllAdviceButton", StringComparison.Ordinal) && btn.enabledInHierarchy)
                canApplyAdvice = true;
            if (NativeUiTableHelper.ElementHasEvent(btn, "EventFmxOppositionInstructionsClear") && btn.enabledInHierarchy)
                canClear = true;
        }

        // Group opposition dropdowns by enclosing row element holding exactly one NameText / primarytext.
        var rowOrder = new List<VisualElement>();
        var rowNames = new Dictionary<IntPtr, string>();
        var rowCells = new Dictionary<IntPtr, Dictionary<string, OppositionInstructionFieldSnapshot>>();

        foreach (var e in elements)
        {
            if (!NativeUiTableHelper.IsShown(e)) continue;
            var dd = e.TryCast<SIDropdown>();
            if (dd is null) continue;
            string writes;
            try { writes = dd.SelectionValueBinding?.Path ?? string.Empty; }
            catch { continue; }

            var colIdx = Array.FindIndex(OppositionColumnDefs, c =>
                string.Equals(c.BindingPath, writes, StringComparison.OrdinalIgnoreCase));
            if (colIdx < 0) continue;

            VisualElement? row = null;
            List<TextElement>? names = null;
            for (var p = dd.parent; p is not null; p = p.parent)
            {
                names = FindNameTexts(p);
                if (names.Count == 0) continue;
                row = p;
                break;
            }
            if (row is null || names is null || names.Count != 1) continue;

            var key = row.Pointer;
            if (!rowCells.TryGetValue(key, out var cells))
            {
                var pName = NativeUiTableHelper.ReadPlainText(names[0]);
                if (string.IsNullOrWhiteSpace(pName)) continue;
                rowOrder.Add(row);
                rowNames[key] = pName;
                rowCells[key] = cells = new Dictionary<string, OppositionInstructionFieldSnapshot>(StringComparer.OrdinalIgnoreCase);
            }

            var colKey = OppositionColumnDefs[colIdx].Key;
            if (cells.ContainsKey(colKey)) continue;
            cells[colKey] = new OppositionInstructionFieldSnapshot
            {
                Value = NativeSetPieceReader.CurrentChoice(dd) is { Length: > 0 } cur ? cur : NativeUiTableHelper.ReadLabel(dd),
                Choices = NativeSetPieceReader.Choices(dd)
            };
        }

        var players = new List<OppositionPlayerInstructionsSnapshot>();
        foreach (var row in rowOrder)
        {
            var cells = rowCells[row.Pointer];
            if (cells.Count < OppositionColumnDefs.Length) continue;
            players.Add(new OppositionPlayerInstructionsSnapshot
            {
                Name = rowNames[row.Pointer],
                Marking = cells["marking"],
                Pressing = cells["pressing"],
                Tackling = cells["tackling"],
                Foot = cells["foot"]
            });
        }

        var isOpen = players.Count > 0;
        return new OppositionInstructionsSnapshot
        {
            NextCompetition = string.IsNullOrWhiteSpace(nextComp) ? null : nextComp,
            NextOpponent = string.IsNullOrWhiteSpace(nextOpponent) ? null : nextOpponent,
            IsFriendly = isFriendly && !isOpen, // If the game actually exposes rows, allow reading them!
            HasNextMatch = hasNextMatch,
            Players = players,
            CanApplyAdvice = canApplyAdvice,
            CanClear = canClear,
            IsPageOpen = isOpen,
            Error = !isOpen && hasNextMatch && !isFriendly ? "FM27's Opposition Instructions page is not open." : null
        };
    }

    // ------------------------------------------------------------------ Helpers

    private static string ReadPrimaryTextInRow(VisualElement row)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(row);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            try
            {
                if (!NativeUiTableHelper.IsShown(e)) continue;
                if (e.TryCast<TextElement>() is { } t &&
                    string.Equals(NativeUiTableHelper.TextBindingPath(t), "primarytext", StringComparison.OrdinalIgnoreCase))
                {
                    var text = NativeUiTableHelper.ReadPlainText(t);
                    if (text.Length > 0) return text;
                }
                var h = e.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--) stack.Push(h.ElementAt(i));
            }
            catch { }
        }
        return NativeUiTableHelper.ReadLabel(row);
    }

    private static string StripParenthetical(string text) =>
        Regex.Replace(text ?? string.Empty, @"\s*\([^()]*\)$", string.Empty).Trim();

    private static SIFloatingPopupWidget? FindNearbyPopup(VisualElement start, string popupName)
    {
        try
        {
            for (var at = start.hierarchy.parent; at is not null; at = at.hierarchy.parent)
            {
                var hit = NativeUiTableHelper.FindDescendantNamed(at, popupName, 12);
                if (hit?.TryCast<SIFloatingPopupWidget>() is { } popup) return popup;
            }
        }
        catch { }
        return null;
    }

    private static string NormalizeToMonday(string rawDate)
    {
        if (string.IsNullOrWhiteSpace(rawDate)) return string.Empty;
        if (System.DateTime.TryParse(rawDate, out var parsed))
        {
            var monday = parsed.AddDays(-(((int)parsed.DayOfWeek + 6) % 7));
            return monday.ToString("yyyy-MM-dd");
        }
        if (BindingAccess.ParsePackedDate(rawDate) is { } packed)
        {
            var monday = packed.Day.AddDays(-(((int)packed.Day.DayOfWeek + 6) % 7));
            return monday.ToString("yyyy-MM-dd");
        }
        return rawDate;
    }

    private static void ReadCategoryNumbers(DynamicReference? record, Dictionary<string, string> target)
    {
        if (record is null) return;
        try
        {
            var keys = new Il2CppSystem.Collections.Generic.List<PropertyID>();
            record.GetProperties(keys);
            foreach (var key in keys)
            {
                var name = BindingAccess.PropertyNameOf(key);
                if (string.IsNullOrEmpty(name) || !name.EndsWith("Category", StringComparison.Ordinal)) continue;
                try
                {
                    var val = record[key.ID];
                    if (val is null || val.IsNull) continue;
                    if (val.Get()?.TryCast<DynamicReference>() is { } range)
                    {
                        var min = BindingAccess.TryGetDynamicProperty(range, "MinValue");
                        if (min is { IsNull: false }) target[name] = BindingAccess.FormatTypedValue(min);
                    }
                    else
                    {
                        target[name] = BindingAccess.FormatTypedValue(val);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private sealed record FormEntry(string Kind, string Text, string? Path, bool Checked, bool Enabled, string? HeldAs, string? RawValue, int HalfStars);

    private static List<FormEntry> CollectFormEntries(VisualElement root)
    {
        var items = new List<FormEntry>();
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0 && items.Count < 600)
        {
            var e = stack.Pop();
            try
            {
                if (e.resolvedStyle.display == DisplayStyle.None || e.panel is null) continue;

                if (e.TryCast<SICheckBox>() is { } box)
                {
                    items.Add(new FormEntry("checkbox", string.Empty, null, box.value, e.enabledInHierarchy,
                        NativeUiTableHelper.HeldAsPropertyName(box.m_valueKey), null, 0));
                    continue;
                }

                if (e.TryCast<FMStarRatingTemp>() is { } stars)
                {
                    items.Add(new FormEntry("stars", string.Empty, null, false, true, null,
                        stars.m_unmappedMinValue.ToString(), (int)Math.Round((double)stars.m_minValue)));
                    continue;
                }

                if (e.TryCast<TextElement>() is { } t && e.worldBound.width > 0)
                {
                    var plain = NativeUiTableHelper.ReadPlainText(t);
                    if (plain.Length > 0)
                        items.Add(new FormEntry("text", plain, NativeUiTableHelper.TextBindingPath(t), false, true, null, null, 0));
                }

                var h = e.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--) stack.Push(h.ElementAt(i));
            }
            catch { }
        }
        return items;
    }

    private static (string? Name, int? Id) TryReadFocusedPlayerIdentity()
    {
        try
        {
            var snap = GameStateReader.CaptureOnMainThread();
            if (snap.ScreenContext.FocusPlayer is { } fp)
                return (fp.Name, fp.PlayerId > 0 ? fp.PlayerId : null);
        }
        catch { }
        return (null, null);
    }

    private static string FolderCategoryOf(string path)
    {
        var parts = path.Split('>');
        return parts.Length > 2 ? parts[^2] : string.Empty;
    }

    private static List<TextElement> FindNameTexts(VisualElement root)
    {
        var found = new List<TextElement>();
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0 && found.Count < 2)
        {
            var e = stack.Pop();
            try
            {
                var t = e.TryCast<TextElement>();
                if (t is not null && (string.Equals(e.name, "NameText", StringComparison.Ordinal) ||
                                      string.Equals(NativeUiTableHelper.TextBindingPath(t), "primarytext", StringComparison.OrdinalIgnoreCase)))
                {
                    found.Add(t);
                }
                var h = e.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--) stack.Push(h.ElementAt(i));
            }
            catch { }
        }
        return found;
    }
}
