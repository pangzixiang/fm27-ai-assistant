using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using UnityEngine;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Reads live FM27 27.1.1 state from SI.Bindable and FM.Match components into a structured GameSnapshot.
/// Always runs on the Unity main thread.
/// </summary>
internal static class GameStateReader
{
    private static string _lastKnownDate = string.Empty;

    public static GameSnapshot CaptureOnMainThread()
    {
        var warnings = new List<string>();
        var bindings = BindingAccess.Bindings;
        if (bindings is null)
        {
            warnings.Add("SI.Bindable 绑定子系统尚未初始化（游戏仍在启动中）。");
            return new GameSnapshot
            {
                Save = new SaveIdentity
                {
                    GameVersion = SafeGameVersion(),
                    Language = SafeLanguage()
                },
                ContinueFlowState = "Booting",
                CanApplyWrites = false,
                Warnings = warnings
            };
        }

        var flowState = BindingAccess.TryReadString("continue.State") ?? string.Empty;
        var isProcessing = string.Equals(BindingAccess.TryReadString("game.GameProcessing"), "True", StringComparison.OrdinalIgnoreCase);
        var isSaving = string.Equals(BindingAccess.TryReadString("game.GameSaving"), "True", StringComparison.OrdinalIgnoreCase);
        var duringMatch = string.Equals(BindingAccess.TryReadString("game.IsDuringMatch"), "True", StringComparison.OrdinalIgnoreCase);

        var currentDate = ReadCurrentDate(flowState);
        var saveIdentity = ReadSaveIdentity(flowState, currentDate);

        var tactic = ReadTactic();
        var squad = ReadSquad();
        var match = duringMatch ? ReadMatch(squad, tactic) : new MatchSnapshot { IsDuringMatch = false };
        var training = ReadTraining();
        var scouting = ReadScouting(squad);
        var staff = ReadStaff();
        var activeScreen = DetectActiveScreen(duringMatch, flowState);

        return new GameSnapshot
        {
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Save = saveIdentity,
            CurrentDate = currentDate,
            ContinueFlowState = string.IsNullOrWhiteSpace(flowState) ? "MainMenu" : flowState,
            ActiveScreen = activeScreen,
            CanApplyWrites = saveIdentity.IsLoaded && !isProcessing && !isSaving,
            Match = match,
            Tactic = tactic,
            Squad = squad,
            Training = training,
            Scouting = scouting,
            Staff = staff,
            Warnings = warnings
        };
    }

    private static SaveIdentity ReadSaveIdentity(string flowState, string currentDate)
    {
        var inSave = !string.IsNullOrWhiteSpace(flowState);
        var managerName = BindingAccess.TryReadString("Human.Name") ?? string.Empty;
        var clubName = BindingAccess.TryReadString("Human.Team.Name")
                       ?? BindingAccess.TryReadString("Human.Club.Name")
                       ?? string.Empty;
        var clubId = BindingAccess.TryReadString("Human.Team.UniqueId")
                     ?? BindingAccess.TryReadString("Human.Club.UniqueId")
                     ?? string.Empty;

        if (inSave && string.IsNullOrWhiteSpace(clubName))
        {
            // Trigger lazy binding of Human.Name / Human.Team.Name so subsequent reads populate immediately.
            BindingAccess.TryBindPath("Human.Name");
            BindingAccess.TryBindPath("Human.Team.Name");
            BindingAccess.TryBindPath("Human.Team.UniqueId");
        }

        // Identify the active save file/branch from the game's games folder (most recently modified .fm file)
        // combined with game-provided manager & club IDs so branch saves of the same club stay isolated.
        var saveFileName = string.Empty;
        var branchFingerprint = string.Empty;
        if (inSave)
        {
            try
            {
                var gamesDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Application.companyName,
                    Application.productName,
                    "games");

                if (Directory.Exists(gamesDir))
                {
                    var latest = new DirectoryInfo(gamesDir)
                        .GetFiles("*.fm")
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .FirstOrDefault();

                    if (latest is not null)
                    {
                        saveFileName = latest.Name;
                        branchFingerprint = $"{latest.Name}:{latest.CreationTimeUtc.Ticks}";
                    }
                }
            }
            catch
            {
                // Ignore filesystem errors gracefully.
            }

            if (string.IsNullOrWhiteSpace(branchFingerprint))
            {
                branchFingerprint = $"{clubId}:{managerName}:{currentDate}";
            }
        }

        return new SaveIdentity
        {
            ClubId = clubId,
            ClubName = string.IsNullOrWhiteSpace(clubName) && inSave ? "已加载存档（读取俱乐部中）" : clubName,
            ManagerName = managerName,
            SaveFileName = saveFileName,
            SaveBranchFingerprint = branchFingerprint,
            GameVersion = SafeGameVersion(),
            Language = SafeLanguage()
        };
    }

    private static string ReadCurrentDate(string flowState)
    {
        var packedDate = BindingAccess.TryGetValue("game.CurrentGameDate")?.AsString();
        var packedDay = BindingAccess.TryGetValue("game.CurrentGameDay")?.AsString();
        var d1 = BindingAccess.ParsePackedDate(packedDate);
        var d2 = BindingAccess.ParsePackedDate(packedDay);

        var chosen = d1;
        if (d2 is not null && (chosen is null || d2.Value.Day > chosen.Value.Day))
        {
            chosen = d2;
        }

        if (chosen is not null)
        {
            _lastKnownDate = chosen.Value.Day.ToString("yyyy-MM-dd");
            return _lastKnownDate;
        }

        if (string.IsNullOrWhiteSpace(flowState))
        {
            _lastKnownDate = string.Empty;
        }

        return _lastKnownDate;
    }

    private static MatchSnapshot ReadMatch(List<PlayerSnapshot> squad, TacticSnapshot tactic)
    {
        var period = ReadMatchPeriod();
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dugout = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var wantedScore = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MatchTime", "MatchHomeScore", "MatchAwayScore", "MatchStatePeriod",
            "IsHomeTeamHuman", "IsPlaying", "MatchHighlightCommentary",
            "HomeTeamName", "AwayTeamName"
        };

        var wantedDugout = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MatchDugoutSelectedEventType", "AnalysisFeedbackMinute",
            "MatchDugoutSelectedEventTweakId", "MatchDugoutSelectedEventTweakAction"
        };

        string? matchTacticPath = null;

        foreach (var (path, node) in BindingAccess.WalkTree(22000))
        {
            var name = node.Name;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (matchTacticPath is null && node.Value is { IsNull: false } held)
            {
                try
                {
                    if (held.Get()?.TryCast<FM.UI.MatchTacticReference>() is not null)
                    {
                        matchTacticPath = path.TrimStart('.');
                    }
                }
                catch
                {
                }
            }

            if (wantedScore.Contains(name) && !fields.ContainsKey(name) && node.Value is { IsNull: false } sv)
            {
                var txt = BindingAccess.FormatTypedValue(sv);
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    fields[name] = txt;
                }
            }
            else if (wantedDugout.Contains(name) && !dugout.ContainsKey(name) && node.Value is { IsNull: false } dv)
            {
                var txt = BindingAccess.FormatTypedValue(dv);
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    dugout[name] = txt;
                }
            }
        }

        var minute = ParseMinute(fields.GetValueOrDefault("MatchTime"));
        var homeScore = ParseInt(fields.GetValueOrDefault("MatchHomeScore"));
        var awayScore = ParseInt(fields.GetValueOrDefault("MatchAwayScore"));
        var homeTeam = fields.GetValueOrDefault("HomeTeamName", "主队");
        var awayTeam = fields.GetValueOrDefault("AwayTeamName", "客队");
        var humanIsHome = !string.Equals(fields.GetValueOrDefault("IsHomeTeamHuman"), "False", StringComparison.OrdinalIgnoreCase);
        var isPlaying = string.Equals(fields.GetValueOrDefault("IsPlaying"), "True", StringComparison.OrdinalIgnoreCase);

        var (availableTweaks, activeTweaks, pendingTweaks) = ReadMatchTweaks(matchTacticPath);

        var kickoffLineup = tactic.Starters
            .Where(s => s.PlayerId.HasValue)
            .Select(s =>
            {
                var known = squad.FirstOrDefault(p => p.PlayerId == s.PlayerId);
                return known is not null
                    ? known with { Position = string.IsNullOrWhiteSpace(s.PositionLabel) ? known.Position : s.PositionLabel }
                    : new PlayerSnapshot
                    {
                        PlayerId = s.PlayerId!.Value,
                        Name = s.PlayerName ?? $"Player#{s.PlayerId}",
                        Position = s.PositionLabel
                    };
            })
            .ToList();

        var dugoutHint = dugout.Count > 0
            ? string.Join(" | ", dugout.Select(kv => $"{kv.Key}={kv.Value}"))
            : null;

        return new MatchSnapshot
        {
            IsDuringMatch = true,
            MatchId = $"{homeTeam}_vs_{awayTeam}_{_lastKnownDate}",
            Period = string.IsNullOrWhiteSpace(period) ? fields.GetValueOrDefault("MatchStatePeriod", string.Empty) : period,
            Minute = minute,
            MatchTimeText = fields.GetValueOrDefault("MatchTime", $"{minute}'"),
            HomeTeam = homeTeam,
            AwayTeam = awayTeam,
            HumanIsHome = humanIsHome,
            HomeScore = homeScore,
            AwayScore = awayScore,
            IsPlaying = isPlaying,
            IsPaused = !isPlaying,
            ActiveMatchScreen = "MatchDay",
            Commentary = fields.GetValueOrDefault("MatchHighlightCommentary", string.Empty),
            DugoutHint = dugoutHint,
            KickoffLineup = kickoffLineup,
            AvailableTeamTweaks = availableTweaks,
            ActiveTeamTweaks = activeTweaks,
            PendingTeamTweaks = pendingTweaks
        };
    }

    internal static (List<MatchTweakOption> Available, List<string> Active, List<PendingTweakOperation> Pending) ReadMatchTweaks(string? matchTacticPath)
    {
        var available = new List<MatchTweakOption>();
        var active = new List<string>();
        var pending = new List<PendingTweakOperation>();

        const string optionsPath = "data.TacticalTweakTeamOptions";
        var optionsVal = BindingAccess.TryGetValue(optionsPath);
        if (optionsVal is null)
        {
            BindingAccess.TryBindPath(optionsPath);
        }
        else
        {
            try
            {
                var list = optionsVal.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<FM.UI.TacticalTweakEntry>>();
                if (list is not null)
                {
                    for (var i = 0; i < list.Count; i++)
                    {
                        var entry = list[i];
                        if (entry is null)
                        {
                            continue;
                        }

                        var name = string.Empty;
                        try { name = BindingAccess.CleanRichText(entry.NameTranslationID.TranslatedString ?? string.Empty); } catch { }

                        var conflicts = new List<string>();
                        try
                        {
                            var set = entry.ConflictSet;
                            for (var c = 0; c < (set?.Length ?? 0); c++)
                            {
                                if (set![c] is not null && set[c].TweakID != entry.TweakID)
                                {
                                    conflicts.Add(set[c].TweakID.ToString());
                                }
                            }
                        }
                        catch { }

                        available.Add(new MatchTweakOption
                        {
                            TweakId = entry.TweakID.ToString(),
                            NumericId = (int)entry.TweakID,
                            DisplayName = string.IsNullOrWhiteSpace(name) ? entry.TweakID.ToString() : name,
                            ConflictsWith = conflicts
                        });
                    }
                }
            }
            catch { }
        }

        if (!string.IsNullOrWhiteSpace(matchTacticPath))
        {
            // Pending tweak ops
            var pendingPath = $"{matchTacticPath}.TacticPendingTweakOps";
            var pendingVal = BindingAccess.TryGetValue(pendingPath);
            if (pendingVal is null)
            {
                BindingAccess.TryBindPath(pendingPath);
            }
            else
            {
                try
                {
                    var ops = pendingVal.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<SI.Core.TypedValue>>();
                    for (var i = 0; i < (ops?.Count ?? 0); i++)
                    {
                        var rec = ops![i]?.Get()?.TryCast<DynamicReference>();
                        if (rec is null)
                        {
                            continue;
                        }

                        var fields = BindingAccess.ReadDynamicRecordFields(rec);
                        var id = fields.GetValueOrDefault("TacticTweakID", string.Empty);
                        var opRaw = fields.GetValueOrDefault("TacticTweakOpType", fields.GetValueOrDefault("Operation", "Apply"));
                        var op = opRaw is "2" or "Remove" ? "Remove" : "Apply";
                        if (!string.IsNullOrWhiteSpace(id))
                        {
                            pending.Add(new PendingTweakOperation { TweakId = id, Operation = op });
                        }
                    }
                }
                catch { }
            }

            // Active tweaks
            var activePath = $"{matchTacticPath}.TacticActiveTweaks";
            var activeVal = BindingAccess.TryGetValue(activePath);
            if (activeVal is null)
            {
                BindingAccess.TryBindPath(activePath);
            }
            else
            {
                try
                {
                    var list = activeVal.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<SI.Core.TypedValue>>();
                    for (var i = 0; i < (list?.Count ?? 0); i++)
                    {
                        var rec = list![i]?.Get()?.TryCast<DynamicReference>();
                        if (rec is null)
                        {
                            continue;
                        }

                        var fields = BindingAccess.ReadDynamicRecordFields(rec);
                        if (fields.TryGetValue("TacticTweakID", out var id) && !string.IsNullOrWhiteSpace(id))
                        {
                            active.Add(id);
                        }
                    }
                }
                catch { }
            }
        }

        return (available, active, pending);
    }

    internal static string? FindMatchTacticPath()
    {
        foreach (var (path, node) in BindingAccess.WalkTree(22000))
        {
            if (node.Value is not { IsNull: false } held)
            {
                continue;
            }

            try
            {
                if (held.Get()?.TryCast<FM.UI.MatchTacticReference>() is not null)
                {
                    return path.TrimStart('.');
                }
            }
            catch
            {
            }
        }

        return null;
    }

    private static string ReadMatchPeriod()
    {
        try
        {
            foreach (var comp in Resources.FindObjectsOfTypeAll<FM.Match.FMMatchUIComponent>())
            {
                var state = comp?.m_matchUIState;
                if (state is not null)
                {
                    return state.m_matchStatePeriod.Value.ToString();
                }
            }
        }
        catch
        {
        }

        return string.Empty;
    }

    private static TacticSnapshot ReadTactic()
    {
        Dictionary<string, string>? header = null;
        string? headerPath = null;
        var slots = new SortedDictionary<int, TacticSlotSnapshot>();
        var bench = new SortedDictionary<int, TacticSlotSnapshot>();

        foreach (var (path, node) in BindingAccess.WalkTree(22000))
        {
            if (node.Name == "Tactic" && header is null)
            {
                var fields = BindingAccess.ReadImmediateChildFields(node);
                if (fields.ContainsKey("MentalityString") || fields.ContainsKey("TacticName"))
                {
                    header = fields;
                    headerPath = path.TrimStart('.');
                }
            }
            else if (node.Name == "Position")
            {
                var fields = BindingAccess.ReadImmediateChildFields(node);
                if (!fields.ContainsKey("IPRole") || !fields.TryGetValue("TeamSelectionIndex", out var rawIdx) || !int.TryParse(rawIdx, out var idx))
                {
                    continue;
                }

                if (slots.ContainsKey(idx))
                {
                    continue;
                }

                slots[idx] = new TacticSlotSnapshot
                {
                    SlotIndex = idx,
                    PositionLabel = fields.GetValueOrDefault("PositionName", $"Pos#{idx}"),
                    InPossessionRole = fields.GetValueOrDefault("IPRole", string.Empty),
                    OutOfPossessionRole = fields.GetValueOrDefault("OOPRole", string.Empty),
                    PlayerId = int.TryParse(fields.GetValueOrDefault("PlayerIndex"), out var pid) ? pid : null,
                    PlayerName = fields.GetValueOrDefault("ShirtName")
                };
            }
            else if (node.Name == "tacticsteamselection")
            {
                var fields = BindingAccess.ReadImmediateChildFields(node);
                if (!fields.TryGetValue("Index", out var rawOrder) || !int.TryParse(rawOrder, out var order) || order < 11)
                {
                    continue;
                }

                var shirtName = string.Empty;
                for (var c = node.FirstChild; c is not null; c = c.NextSibling)
                {
                    if (c.Name == "Player")
                    {
                        var pf = BindingAccess.ReadImmediateChildFields(c);
                        if (pf.TryGetValue("ShirtName", out var sn))
                        {
                            shirtName = sn;
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(shirtName))
                {
                    bench[order] = new TacticSlotSnapshot
                    {
                        SlotIndex = order,
                        PositionLabel = $"S{order - 10}",
                        PlayerId = int.TryParse(fields.GetValueOrDefault("PlayerIndex"), out var bpid) ? bpid : null,
                        PlayerName = shirtName
                    };
                }
            }
        }

        if (header is null)
        {
            return new TacticSnapshot();
        }

        var availableSlots = new Dictionary<int, string>();
        if (!string.IsNullOrWhiteSpace(headerPath))
        {
            for (var n = 1; n <= 3; n++)
            {
                var slotName = BindingAccess.TryReadString($"{headerPath}.TacticSlot{n}Name");
                if (!string.IsNullOrWhiteSpace(slotName))
                {
                    availableSlots[n] = slotName;
                }
            }
        }

        return new TacticSnapshot
        {
            ActiveSlot = int.TryParse(header.GetValueOrDefault("CurrentSlot"), out var activeSlot) ? activeSlot : 1,
            TacticName = header.GetValueOrDefault("TacticName", header.GetValueOrDefault("Name", "当前战术")),
            TacticalStyle = header.GetValueOrDefault("TacticalStyle", string.Empty),
            Mentality = header.GetValueOrDefault("MentalityString", string.Empty),
            InPossessionFormation = header.GetValueOrDefault("FormationName", string.Empty),
            OutOfPossessionFormation = header.GetValueOrDefault("OOPFormationName", string.Empty),
            OverallEffectiveness = !string.IsNullOrWhiteSpace(headerPath)
                ? BindingAccess.TryReadString($"{headerPath}.TacticalEffectiveness.OverallEffectiveness.MinValue")
                : null,
            AvailableSlots = availableSlots,
            Starters = slots.Values.ToList(),
            Bench = bench.Values.ToList()
        };
    }

    private static List<PlayerSnapshot> ReadSquad()
    {
        var byName = new Dictionary<string, PlayerSnapshot>(StringComparer.OrdinalIgnoreCase);

        foreach (var (_, node) in BindingAccess.WalkTree(22000))
        {
            if (node.Value?.DataType?.Name != "PersonReference")
            {
                continue;
            }

            var fields = BindingAccess.ReadImmediateChildFields(node);
            if (!fields.TryGetValue("Name", out var name) || string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (!fields.ContainsKey("PositionCombinedString") && !fields.ContainsKey("Age") && !fields.ContainsKey("UniqueId"))
            {
                continue;
            }

            var pid = ParseInt(fields.GetValueOrDefault("UniqueId"));
            var age = ParseInt(fields.GetValueOrDefault("Age"));
            var condition = TryParseInt(fields.GetValueOrDefault("Condition"));
            var sharpness = TryParseInt(fields.GetValueOrDefault("Sharpness"));
            var rating = TryParseDouble(fields.GetValueOrDefault("AverageRating"));

            var player = new PlayerSnapshot
            {
                PlayerId = pid,
                Name = name,
                Age = age,
                Position = fields.GetValueOrDefault("PositionCombinedString", string.Empty),
                Condition = condition,
                Sharpness = sharpness,
                Morale = fields.GetValueOrDefault("MoraleString"),
                IsInjured = string.Equals(fields.GetValueOrDefault("IsInjured"), "True", StringComparison.OrdinalIgnoreCase),
                BestRole = fields.GetValueOrDefault("BestRole"),
                AverageRating = rating,
                IsYouthProspect = age is > 0 and <= 20
            };

            if (!byName.ContainsKey(name))
            {
                byName[name] = player;
            }
        }

        return byName.Values.Take(40).ToList();
    }

    private static TrainingSnapshot ReadTraining()
    {
        var schedule = new List<TrainingSessionSlot>();
        var individual = new List<IndividualTrainingRecord>();

        foreach (var (_, node) in BindingAccess.WalkTree(15000))
        {
            if (node.Name == "TrainingSession")
            {
                var fields = BindingAccess.ReadImmediateChildFields(node);
                if (fields.TryGetValue("Name", out var sName) && !string.IsNullOrWhiteSpace(sName))
                {
                    schedule.Add(new TrainingSessionSlot
                    {
                        DayOfWeek = fields.GetValueOrDefault("Day", string.Empty),
                        SessionName = sName,
                        IsMatchSlot = sName.Contains("Match", StringComparison.OrdinalIgnoreCase) || sName.Contains("比赛"),
                        IsRecoverySlot = sName.Contains("Recovery", StringComparison.OrdinalIgnoreCase) || sName.Contains("恢复")
                    });
                }
            }
        }

        return new TrainingSnapshot
        {
            WeekLabel = string.IsNullOrWhiteSpace(_lastKnownDate) ? "本周训练" : $"{_lastKnownDate} 所在周",
            MatchesThisWeek = schedule.Count(s => s.IsMatchSlot),
            WeeklySchedule = schedule.Take(21).ToList(),
            IndividualPlans = individual
        };
    }

    private static ScoutingOverviewSnapshot ReadScouting(List<PlayerSnapshot> squad)
    {
        var transferBudget = BindingAccess.TryReadString("Human.Club.TransferBudget")
                             ?? BindingAccess.TryReadString("Human.Team.TransferBudget");
        var wageBudget = BindingAccess.TryReadString("Human.Club.WageBudgetRemaining");

        return new ScoutingOverviewSnapshot
        {
            TransferBudgetText = transferBudget,
            WageBudgetRemainingText = wageBudget,
            Candidates = new List<PlayerSnapshot>()
        };
    }

    private static StaffOverviewSnapshot ReadStaff()
    {
        var coverage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (_, node) in BindingAccess.WalkTree(15000))
        {
            if (node.Name != "CoachAssignments")
            {
                continue;
            }

            try
            {
                if (node.Value?.Get()?.TryCast<DynamicReference>() is { } rec)
                {
                    var fields = BindingAccess.ReadDynamicRecordFields(rec);
                    foreach (var kv in fields)
                    {
                        if (kv.Key.EndsWith("Category", StringComparison.OrdinalIgnoreCase))
                        {
                            coverage[kv.Key] = kv.Value;
                        }
                    }
                }
            }
            catch
            {
            }
        }

        return new StaffOverviewSnapshot
        {
            CategoryCoverage = coverage
        };
    }

    private static string DetectActiveScreen(bool duringMatch, string flowState)
    {
        if (duringMatch)
        {
            return "MatchDay";
        }

        if (string.IsNullOrWhiteSpace(flowState))
        {
            return "MainMenu";
        }

        return flowState;
    }

    private static string SafeGameVersion()
    {
        try { return Application.version ?? "unknown"; } catch { return "unknown"; }
    }

    private static string SafeLanguage()
    {
        try { return SI.Translation.TranslationManager.CurrentLanguage ?? "unknown"; } catch { return "unknown"; }
    }

    private static int ParseInt(string? s) => int.TryParse(s, out var v) ? v : 0;

    private static int? TryParseInt(string? s) => int.TryParse(s, out var v) ? v : null;

    private static double? TryParseDouble(string? s) => double.TryParse(s, out var v) ? v : null;

    private static int ParseMinute(string? matchTime)
    {
        if (string.IsNullOrWhiteSpace(matchTime))
        {
            return 0;
        }

        var m = Regex.Match(matchTime, @"\d+");
        return m.Success && int.TryParse(m.Value, out var min) ? min : 0;
    }
}
