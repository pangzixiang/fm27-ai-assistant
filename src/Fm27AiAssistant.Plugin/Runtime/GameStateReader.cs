using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Reads live FM27 27.1.1 state from SI.Bindable and FM.Match components into a structured GameSnapshot.
/// Combines global Human.* bindings (squad, individual training, fixtures, last match report, staff, budgets)
/// with active screen bindings (tactics planner, matchday tweaks, training calendar, player cards, registration).
/// Always runs on the Unity main thread.
/// </summary>
internal static class GameStateReader
{
    private static string _lastKnownDate = string.Empty;
    private static string _lastSaveBranchKey = string.Empty;
    private static int _pullGen;
    private static readonly Dictionary<string, string> RoleNameCache = new(StringComparer.OrdinalIgnoreCase);
    private static string? _roleLanguage;
    private static readonly Dictionary<string, string> MatchFieldPaths = new(StringComparer.OrdinalIgnoreCase);
    private static string? _lastSavePreferencePath;
    private static DateTime _lastSavePreferenceWritten;
    private static string? _lastSavePreferenceValue;
    private static string _unsavedSession = Guid.NewGuid().ToString("N");

    public static GameSnapshot CaptureLightHeaderOnMainThread()
    {
        if (BindingAccess.Bindings is null)
            return new GameSnapshot { ContinueFlowState = "Booting", CanApplyWrites = false };

        var bound = false;
        var flow = BindingAccess.TryReadString("continue.State") ?? string.Empty;
        var date = ReadCurrentDate(flow);
        var save = ReadSaveIdentity(flow, ref bound);
        UpdateBranch(save);
        var duringMatch = IsTrue("game.IsDuringMatch");
        var tactic = save.IsLoaded ? ReadGlobalTacticHeader(ref bound) : new TacticSnapshot();
        var next = save.IsLoaded
            ? BindingAccess.TryReadOrBindString("Human.Team.NextFixture.TeamOpponent.Name", ref bound) : null;
        return new GameSnapshot
        {
            Save = save, CurrentDate = date, ContinueFlowState = string.IsNullOrEmpty(flow) ? "MainMenu" : flow,
            ActiveScreen = DetectActiveScreen(duringMatch, flow, tactic),
            CanApplyWrites = save.IsLoaded && !IsTrue("game.GameProcessing") && !IsTrue("game.GameSaving"),
            Tactic = tactic with
            {
                NeedsSetPieceSetup = save.IsLoaded && !duringMatch &&
                    string.Equals(BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping"), "14", StringComparison.Ordinal)
            },
            NextOpponent = string.IsNullOrWhiteSpace(next) ? null : new OpponentIntelSnapshot { OpponentName = next },
            Match = duringMatch ? ReadLightMatch(date, ref bound) : new MatchSnapshot()
        };
    }

    private static MatchSnapshot ReadLightMatch(string date, ref bool newlyBound)
    {
        var (fixtureHome, fixtureAway) = ReadFixtureTeams(ref newlyBound);
        var home = ReadMatchField("HomeTeamName") ?? fixtureHome;
        var away = ReadMatchField("AwayTeamName") ?? fixtureAway;
        var homeScore = TryParseInt(ReadMatchField("MatchHomeScore"));
        var awayScore = TryParseInt(ReadMatchField("MatchAwayScore"));
        var nativeUi = GameMatchPlayback.GetActiveUi();
        var period = ReadMatchPeriod(nativeUi);
        return new MatchSnapshot
        {
            IsDuringMatch = true,
            MatchId = homeScore.HasValue && awayScore.HasValue ? BuildMatchId(home, away, date) : string.Empty,
            Period = string.IsNullOrEmpty(period) ? ReadMatchField("MatchStatePeriod") ?? string.Empty : period,
            HomeTeam = home,
            AwayTeam = away,
            HomeScore = homeScore.GetValueOrDefault(),
            AwayScore = awayScore.GetValueOrDefault(),
            Minute = ParseMinute(ReadMatchField("MatchTime")),
            HumanIsHome = !string.Equals(ReadMatchField("IsHomeTeamHuman"), "False", StringComparison.OrdinalIgnoreCase),
            ActiveMatchScreen = ReadMatchScreen(nativeUi),
            DugoutHint = FormatDugoutHint(
                ReadMatchField("MatchDugoutSelectedEventType"),
                ReadMatchField("MatchDugoutSelectedEventTweakId"),
                ReadMatchField("MatchDugoutSelectedEventTweakAction"),
                ReadMatchField("AnalysisFeedbackMinute"))
        };
    }

    private static string BuildMatchId(string home, string away, string date) =>
        string.IsNullOrWhiteSpace(home) || string.IsNullOrWhiteSpace(away) || string.IsNullOrWhiteSpace(date)
            ? string.Empty
            : $"{home}_vs_{away}_{date}";

    private static string? FormatDugoutHint(string? type, string? tweak, string? action, string? minute)
    {
        // FM27 uses type 3 for the assistant's advice card and type 0 for score updates.
        if (!string.Equals(type, "3", StringComparison.Ordinal))
            return null;

        var hint = !string.IsNullOrWhiteSpace(tweak) && tweak != "0"
            ? $"Tactical tweak {NormalizeTweakId(tweak)} {action}".TrimEnd()
            : null;
        return int.TryParse(minute, out var atMinute) && atMinute > 0
            ? $"{atMinute}' {hint ?? "Dugout feedback"}"
            : hint;
    }

    // Samples only the data used by proactive triggers. Full scouting, staff and
    // training-detail reads are deferred until the assistant needs that context.
    internal static GameSnapshot CaptureProactiveSampleOnMainThread()
    {
        var header = CaptureLightHeaderOnMainThread();
        if (!header.Save.IsLoaded || !header.CanApplyWrites) return header;

        var newlyBound = false;
        if (header.Match.IsDuringMatch)
        {
            var tactic = ReadGlobalTeamTactic(ref newlyBound, readScreenRoleHints: false);
            var (players, _) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false);
            return header with { Match = ReadMatch(players, tactic, ref newlyBound), Tactic = tactic };
        }

        var (opponent, matchesThisWeek, upcoming) =
            ReadNextOpponentAndFixtures(header.Save, header.CurrentDate, ref newlyBound);
        var training = new TrainingSnapshot
        {
            WeekLabel = DateTime.TryParse(header.CurrentDate, out var day)
                ? day.AddDays(-(((int)day.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd")
                : string.Empty,
            MatchesThisWeek = matchesThisWeek,
            WeeklySchedule = upcoming
        };
        var lastMatch = ReadLastMatchReport(header.Save, ref newlyBound);
        if (!string.Equals(header.ContinueFlowState, "SubmitTeam", StringComparison.Ordinal))
            return header with { NextOpponent = opponent, Training = training, LastMatchReport = lastMatch };

        var startingTactic = ReadGlobalTeamTactic(ref newlyBound, readScreenRoleHints: false);
        var (squad, _) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false);
        return header with
        {
            NextOpponent = opponent,
            Training = training,
            LastMatchReport = lastMatch,
            Tactic = startingTactic,
            Squad = squad
        };
    }

    public static PlayerSnapshot? QueryPlayerDetailOnMainThread(string query, out bool newlyBound)
    {
        newlyBound = false;
        if (!CaptureLightHeaderOnMainThread().Save.IsLoaded) return null;
        var (squad, training) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false);
        var card = TryReadOpenPlayerCard();
        var numeric = int.TryParse(query, out var id);
        bool Matches(PlayerSnapshot player) => numeric ? player.PlayerId == id :
            player.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(player.EnglishName, query, StringComparison.OrdinalIgnoreCase);
        var found = squad.FirstOrDefault(Matches);
        if (found is null)
            return card is not null && Matches(card) ? card : null;
        if (card is not null && (card.PlayerId > 0 ? card.PlayerId == found.PlayerId :
                found.Name.Equals(card.Name, StringComparison.OrdinalIgnoreCase)))
            found = found with { Attributes = card.Attributes, UnknownScoutFields = card.UnknownScoutFields };
        return found with { IndividualTraining = training.FirstOrDefault(p => p.PlayerId == found.PlayerId) };
    }

    public static (List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)
        QueryScheduleAndStandingsOnMainThread(int futureCount, out bool newlyBound)
    {
        newlyBound = false;
        var header = CaptureLightHeaderOnMainThread();
        if (!header.Save.IsLoaded) return (new(), null, null);
        var fixtures = ReadUpcomingFixtures(futureCount, ref newlyBound);
        var division = BindingAccess.TryReadOrBindString("Human.Team.Division.Name", ref newlyBound);
        var position = BindingAccess.TryReadOrBindString("Human.Team.LeaguePosition", ref newlyBound)
            ?? BindingAccess.TryReadOrBindString("Human.Team.DivisionPosition", ref newlyBound);
        var standing = string.Join(" · ", new[] { division, position }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return (fixtures, standing.Length == 0 ? null : standing, ReadLastMatchReport(header.Save, ref newlyBound));
    }

    private static bool IsTrue(string path) =>
        string.Equals(BindingAccess.TryReadString(path), "True", StringComparison.OrdinalIgnoreCase);

    private static string? ReadMatchField(string name) =>
        (MatchFieldPaths.TryGetValue(name, out var path) ? BindingAccess.TryReadString(path) : null)
        ?? BindingAccess.TryReadString($"match.{name}")
        ?? BindingAccess.TryReadString($"Match.{name}")
        ?? BindingAccess.TryReadString($"data.{name}");

    private static (string Home, string Away) ReadFixtureTeams(ref bool newlyBound)
    {
        var home = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.HomeTeam.Name", ref newlyBound) ?? string.Empty;
        var away = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.AwayTeam.Name", ref newlyBound) ?? string.Empty;
        return (home, away);
    }

    private static void UpdateBranch(SaveIdentity save)
    {
        if (string.Equals(_lastSaveBranchKey, save.SaveBranchKey, StringComparison.Ordinal)) return;
        _lastSaveBranchKey = save.SaveBranchKey;
        _pullGen++;
        MatchFieldPaths.Clear();
        BindingAccess.ResetBoundTracking();
    }

    public static GameSnapshot CaptureOnMainThread() => CaptureOnMainThread(out _);

    public static GameSnapshot CaptureOnMainThread(out bool newlyBound)
    {
        newlyBound = false;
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
        var saveIdentity = ReadSaveIdentity(flowState, ref newlyBound);

        UpdateBranch(saveIdentity);

        var tactic = saveIdentity.IsLoaded ? ReadTactic(ref newlyBound) : new TacticSnapshot();
        if (saveIdentity.IsLoaded && !duringMatch)
        {
            var respondGroup = BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping");
            var needsSetPieces = string.Equals(respondGroup, "14", StringComparison.Ordinal) ||
                                 GameActionExecutor.IsSetPieceCreatorVisible();
            if (needsSetPieces && !tactic.NeedsSetPieceSetup)
            {
                tactic = tactic with { NeedsSetPieceSetup = true };
            }
        }
        var (squad, individualTraining) = saveIdentity.IsLoaded
            ? ReadSquadAndIndividualTraining(ref newlyBound)
            : (new List<PlayerSnapshot>(), new List<IndividualTrainingRecord>());

        // Cross-reference tactic starter/bench slot indices onto Squad players so selection order is visible everywhere.
        if (squad.Count > 0 && (tactic.Starters.Count > 0 || tactic.Bench.Count > 0))
        {
            var slotByPlayerId = new Dictionary<int, int>();
            var slotByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in tactic.Starters.Concat(tactic.Bench))
            {
                if (s.PlayerId is > 0) slotByPlayerId.TryAdd(s.PlayerId.Value, s.SlotIndex);
                if (!string.IsNullOrWhiteSpace(s.PlayerName)) slotByName.TryAdd(s.PlayerName, s.SlotIndex);
            }

            for (var i = 0; i < squad.Count; i++)
            {
                var p = squad[i];
                if (slotByPlayerId.TryGetValue(p.PlayerId, out var slotIdx) ||
                    slotByName.TryGetValue(p.Name, out slotIdx))
                {
                    squad[i] = p with { SelectionSlotIndex = slotIdx };
                }
            }
        }
        var (nextOpponent, matchesThisWeek, upcomingMatchSlots) = saveIdentity.IsLoaded
            ? ReadNextOpponentAndFixtures(saveIdentity, currentDate, ref newlyBound)
            : (null, 0, new List<TrainingSessionSlot>());
        var lastMatchReport = saveIdentity.IsLoaded
            ? ReadLastMatchReport(saveIdentity, ref newlyBound)
            : null;
        var match = duringMatch ? ReadMatch(squad, tactic, ref newlyBound) : new MatchSnapshot { IsDuringMatch = false };
        var training = ReadTraining(individualTraining, matchesThisWeek, upcomingMatchSlots);
        var scouting = saveIdentity.IsLoaded ? ReadScouting(squad, ref newlyBound) : new ScoutingOverviewSnapshot();
        var staff = saveIdentity.IsLoaded ? ReadStaff(ref newlyBound) : new StaffOverviewSnapshot();
        var activeScreen = DetectActiveScreen(duringMatch, flowState, tactic);

        return new GameSnapshot
        {
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Save = saveIdentity,
            CurrentDate = currentDate,
            ContinueFlowState = string.IsNullOrWhiteSpace(flowState) ? "MainMenu" : flowState,
            ActiveScreen = activeScreen,
            CanApplyWrites = saveIdentity.IsLoaded && !isProcessing && !isSaving,
            Match = match,
            NextOpponent = nextOpponent,
            Tactic = tactic,
            Squad = squad,
            Training = training,
            Scouting = scouting,
            Staff = staff,
            LastMatchReport = lastMatchReport,
            Warnings = warnings
        };
    }

    private static SaveIdentity ReadSaveIdentity(string flowState, ref bool newlyBound)
    {
        var inSave = !string.IsNullOrWhiteSpace(flowState);
        var managerName = inSave
            ? (BindingAccess.TryReadOrBindString("Human.Name", ref newlyBound) ?? string.Empty)
            : string.Empty;
        var clubName = inSave
            ? (BindingAccess.TryReadOrBindString("Human.Team.Name", ref newlyBound)
               ?? BindingAccess.TryReadOrBindString("Human.Club.Name", ref newlyBound)
               ?? string.Empty)
            : string.Empty;
        var clubId = inSave
            ? (BindingAccess.TryReadOrBindString("Human.Team.UniqueId", ref newlyBound)
               ?? BindingAccess.TryReadOrBindString("Human.Club.UniqueId", ref newlyBound)
               ?? string.Empty)
            : string.Empty;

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

                var filePath = ReadLastSavePreference();
                if (string.IsNullOrWhiteSpace(filePath))
                {
                    var selected = BindingAccess.TryReadOrBindString("app.LastSave.SelectedFileName", ref newlyBound);
                    if (!string.IsNullOrWhiteSpace(selected))
                    {
                        var folder = BindingAccess.TryReadOrBindString("app.LastSave.SelectedFolderName", ref newlyBound);
                        filePath = Path.Combine(string.IsNullOrWhiteSpace(folder) ? gamesDir : folder, selected);
                        if (!filePath.EndsWith(".fm", StringComparison.OrdinalIgnoreCase)) filePath += ".fm";
                    }
                }
                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    var file = new FileInfo(filePath);
                    saveFileName = file.Name;
                    // Keep the original key format for saves in FM27's default folder.
                    branchFingerprint = file.DirectoryName?.Equals(gamesDir, StringComparison.OrdinalIgnoreCase) == true
                        ? $"{file.Name}:{file.CreationTimeUtc.Ticks}" : file.FullName;
                }
            }
            catch
            {
            }

            if (string.IsNullOrWhiteSpace(branchFingerprint))
            {
                branchFingerprint = $"{clubId}:{managerName}:{_unsavedSession}";
            }
        }
        else if (_lastSaveBranchKey != "no-save")
        {
            _unsavedSession = Guid.NewGuid().ToString("N");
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

    private static string? ReadLastSavePreference()
    {
        if (_lastSavePreferencePath is null)
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Application.companyName, Application.productName, "Preferences");
            if (!Directory.Exists(root)) return null;
            _lastSavePreferencePath = Directory.EnumerateFiles(root, "last_saved_game.xml", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        if (_lastSavePreferencePath is null) return null;
        var written = File.GetLastWriteTimeUtc(_lastSavePreferencePath);
        if (written != _lastSavePreferenceWritten)
        {
            using var file = File.Open(_lastSavePreferencePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var document = System.Xml.Linq.XDocument.Load(file);
            _lastSavePreferenceValue = document.Root?.Elements("string")
                .FirstOrDefault(entry => (string?)entry.Attribute("id") == "value")?.Attribute("value")?.Value;
            _lastSavePreferenceWritten = written;
        }
        return _lastSavePreferenceValue;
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

    private static (List<PlayerSnapshot> Squad, List<IndividualTrainingRecord> IndividualPlans) ReadSquadAndIndividualTraining(
        ref bool newlyBound, bool allowScreenFallback = true)
    {
        var players = new List<PlayerSnapshot>();
        var individualPlans = new List<IndividualTrainingRecord>();
        var byName = new Dictionary<string, PlayerSnapshot>(StringComparer.OrdinalIgnoreCase);

        var context = new Dictionary<string, string>
        {
            ["team"] = "Human.Team",
            ["human"] = "Human",
            ["Judge"] = "Human"
        };

        var props = new[]
        {
            "UniqueId",
            "Name",
            "EnglishName",
            "FullName",
            "Age",
            "PositionCombinedString",
            "PositionCombined",
            "IsInjured",
            "IsSuspended",
            "IsIneligible",
            "InjuryDescription",
            "Condition",
            "Sharpness",
            "MoraleString",
            "AverageRating",
            "BestRole",
            "LoanClub.Name",
            "FullContract.EndDateDescription",
            "FullContract.Wage.DisplayValue",
            "FullContract.AgreedPlayingTime.DisplayValue",
            "PlayerTraining.IsVisible",
            "PlayerTraining.TrainingPosition.NewPositionAndRoleRow.DisplayValue",
            "PlayerTraining.OOPTraining.IndividualOOPTrainingRoleRow.DisplayValue",
            "PlayerTraining.Intensity.DisplayValue",
            "PlayerTraining.AdditionalFocus.IndividualTrainingTypeRow.DisplayValue"
        };

        var rows = BindingAccess.TryPullList(
            "Human.Team.Players",
            $"fm27ai.g{_pullGen}.squad",
            props,
            ref newlyBound,
            contextFromPaths: context,
            maxItems: 45);

        foreach (var fields in rows)
        {
            if (!fields.TryGetValue("Name", out var name) || string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var pid = ParseInt(fields.GetValueOrDefault("UniqueId"));
            var age = ParseInt(fields.GetValueOrDefault("Age"));
            var pos = fields.GetValueOrDefault("PositionCombinedString")
                      ?? fields.GetValueOrDefault("PositionCombined")
                      ?? string.Empty;
            var loanClub = fields.GetValueOrDefault("LoanClub.Name");
            var isOnLoan = !string.IsNullOrWhiteSpace(loanClub) &&
                           !string.Equals(loanClub, "None", StringComparison.OrdinalIgnoreCase) &&
                           loanClub != "-";
            var injuryDesc = fields.GetValueOrDefault("InjuryDescription");
            var isInjured = string.Equals(fields.GetValueOrDefault("IsInjured"), "True", StringComparison.OrdinalIgnoreCase)
                            || !string.IsNullOrWhiteSpace(injuryDesc);

            var rawCondition = TryParseInt(fields.GetValueOrDefault("Condition"));
            var rawSharpness = TryParseInt(fields.GetValueOrDefault("Sharpness"));
            var player = new PlayerSnapshot
            {
                PlayerId = pid,
                Name = name,
                EnglishName = fields.GetValueOrDefault("EnglishName") ?? fields.GetValueOrDefault("FullName"),
                Age = age,
                Position = pos,
                Condition = rawCondition is >= 0 ? rawCondition : null,
                Sharpness = rawSharpness is >= 0 ? rawSharpness : null,
                Morale = fields.GetValueOrDefault("MoraleString"),
                IsInjured = isInjured,
                IsSuspended = string.Equals(fields.GetValueOrDefault("IsSuspended"), "True", StringComparison.OrdinalIgnoreCase),
                IsIneligible = string.Equals(fields.GetValueOrDefault("IsIneligible"), "True", StringComparison.OrdinalIgnoreCase),
                InjuryDescription = injuryDesc,
                EligibilityNote = isInjured && !string.IsNullOrWhiteSpace(injuryDesc) ? injuryDesc : null,
                BestRole = fields.GetValueOrDefault("BestRole"),
                AverageRating = TryParseDouble(fields.GetValueOrDefault("AverageRating")),
                ContractExpiry = fields.GetValueOrDefault("FullContract.EndDateDescription"),
                WageText = fields.GetValueOrDefault("FullContract.Wage.DisplayValue"),
                AgreedPlayingTime = fields.GetValueOrDefault("FullContract.AgreedPlayingTime.DisplayValue"),
                IsYouthProspect = age is > 0 and <= 20,
                IsOnLoan = isOnLoan,
                LoanClub = isOnLoan ? loanClub : null
            };

            if (!byName.ContainsKey(name))
            {
                byName[name] = player;
                players.Add(player);
            }

            var trainPos = fields.GetValueOrDefault("PlayerTraining.TrainingPosition.NewPositionAndRoleRow.DisplayValue", string.Empty);
            var trainOop = fields.GetValueOrDefault("PlayerTraining.OOPTraining.IndividualOOPTrainingRoleRow.DisplayValue", string.Empty);
            var trainFocus = fields.GetValueOrDefault("PlayerTraining.AdditionalFocus.IndividualTrainingTypeRow.DisplayValue", string.Empty);
            var trainVisible = string.Equals(fields.GetValueOrDefault("PlayerTraining.IsVisible"), "True", StringComparison.OrdinalIgnoreCase);

            if (trainVisible || !string.IsNullOrWhiteSpace(trainPos) || !string.IsNullOrWhiteSpace(trainFocus))
            {
                var roleFocus = string.IsNullOrWhiteSpace(trainOop)
                    ? trainPos
                    : string.IsNullOrWhiteSpace(trainPos) ? trainOop : $"{trainPos} / OOP: {trainOop}";
                individualPlans.Add(new IndividualTrainingRecord
                {
                    PlayerId = pid,
                    PlayerName = name,
                    PositionRoleFocus = roleFocus,
                    AdditionalFocus = trainFocus,
                    Intensity = fields.GetValueOrDefault("PlayerTraining.Intensity.DisplayValue", string.Empty)
                });
            }
        }

        // Also enrich from on-screen PersonReference nodes when Squad/PlayerCard screens are open.
        if (allowScreenFallback && players.Count == 0)
        {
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

                if (byName.ContainsKey(name))
                {
                    continue;
                }

                var age = ParseInt(fields.GetValueOrDefault("Age"));
                var player = new PlayerSnapshot
                {
                    PlayerId = ParseInt(fields.GetValueOrDefault("UniqueId")),
                    Name = name,
                    Age = age,
                    Position = fields.GetValueOrDefault("PositionCombinedString", string.Empty),
                    Condition = TryParseInt(fields.GetValueOrDefault("Condition")),
                    Sharpness = TryParseInt(fields.GetValueOrDefault("Sharpness")),
                    Morale = fields.GetValueOrDefault("MoraleString"),
                    IsInjured = string.Equals(fields.GetValueOrDefault("IsInjured"), "True", StringComparison.OrdinalIgnoreCase),
                    BestRole = fields.GetValueOrDefault("BestRole"),
                    AverageRating = TryParseDouble(fields.GetValueOrDefault("AverageRating")),
                    IsYouthProspect = age is > 0 and <= 20
                };
                byName[name] = player;
                players.Add(player);
            }
        }

        return (players.Take(45).ToList(), individualPlans.Take(40).ToList());
    }

    private static (OpponentIntelSnapshot? NextOpponent, int MatchesThisWeek, List<TrainingSessionSlot> UpcomingMatchSlots)
        ReadNextOpponentAndFixtures(SaveIdentity save, string currentDate, ref bool newlyBound)
    {
        OpponentIntelSnapshot? nextOpponent = null;
        var upcomingSlots = new List<TrainingSessionSlot>();
        var matchesThisWeek = 0;

        var opponentName = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.TeamOpponent.Name", ref newlyBound);
        var homeName = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.HomeTeam.Name", ref newlyBound);
        var awayName = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.AwayTeam.Name", ref newlyBound);
        var homeId = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.HomeTeam.UniqueId", ref newlyBound);
        var competition = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.Competition.Name", ref newlyBound) ?? string.Empty;
        var daysUntil = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.FixtureDateDistanceInDays", ref newlyBound);

        if (string.IsNullOrWhiteSpace(opponentName) && !string.IsNullOrWhiteSpace(homeName) && !string.IsNullOrWhiteSpace(awayName))
        {
            var isHomeByName = string.Equals(homeName, save.ClubName, StringComparison.OrdinalIgnoreCase);
            opponentName = isHomeByName ? awayName : homeName;
        }

        if (!string.IsNullOrWhiteSpace(opponentName))
        {
            var isHome = (!string.IsNullOrWhiteSpace(homeId) && string.Equals(homeId, save.ClubId, StringComparison.OrdinalIgnoreCase))
                         || string.Equals(homeName, save.ClubName, StringComparison.OrdinalIgnoreCase);

            var matchDate = currentDate;
            if (int.TryParse(daysUntil, out var delta) && System.DateTime.TryParse(currentDate, out var todayDt))
            {
                matchDate = todayDt.AddDays(delta).ToString("yyyy-MM-dd");
            }

            const string them = "Human.Team.NextFixture.TeamOpponent";
            var mostUsedFormation = BindingAccess.TryReadOrBindString($"{them}.MostUsedFormation", ref newlyBound);
            var oppDesc = BindingAccess.TryReadOrBindString($"{them}.Description", ref newlyBound);
            var threatAssessment = BindingAccess.TryReadOrBindString($"{them}.NextOppositionThreatLevelAssessment", ref newlyBound);
            var oppManager = BindingAccess.TryReadOrBindString($"{them}.Manager.Name", ref newlyBound);
            var recentForm = BindingAccess.TryReadOrBindString($"{them}.RecentFormValues", ref newlyBound);
            var expectedStyle = BindingAccess.TryReadOrBindString($"{them}.ExpectedTacticalStyle.TacticalStyleName", ref newlyBound)
                                ?? BindingAccess.TryReadOrBindString($"{them}.ExpectedTacticalStyle.TacticalStyleString", ref newlyBound);
            var topScorerName = BindingAccess.TryReadOrBindString($"{them}.TopGoalscorerPlayer.Player.Name", ref newlyBound);
            var topScorerVal = BindingAccess.TryReadOrBindString($"{them}.TopGoalscorerPlayer.StatValue", ref newlyBound);
            var topRatedName = BindingAccess.TryReadOrBindString($"{them}.HighestAverageRatingPlayer.Player.Name", ref newlyBound);
            var topRatedVal = BindingAccess.TryReadOrBindString($"{them}.HighestAverageRatingPlayer.StatValue", ref newlyBound);

            var evidence = new List<string>();
            if (!string.IsNullOrWhiteSpace(oppDesc)) evidence.Add($"球队概况：{oppDesc}");
            if (!string.IsNullOrWhiteSpace(oppManager)) evidence.Add($"主教练：{oppManager}");
            if (!string.IsNullOrWhiteSpace(threatAssessment)) evidence.Add($"威胁评估：{threatAssessment}");
            if (!string.IsNullOrWhiteSpace(recentForm)) evidence.Add($"近期状态：{recentForm}");
            if (!string.IsNullOrWhiteSpace(topScorerName))
            {
                evidence.Add(string.IsNullOrWhiteSpace(topScorerVal) ? $"头号射手：{topScorerName}" : $"头号射手：{topScorerName} ({topScorerVal}球)");
            }

            if (!string.IsNullOrWhiteSpace(topRatedName))
            {
                var ratedStr = double.TryParse(topRatedVal, out var r) ? r.ToString("0.00") : topRatedVal;
                evidence.Add(string.IsNullOrWhiteSpace(ratedStr) ? $"队内最高评分：{topRatedName}" : $"队内最高评分：{topRatedName} ({ratedStr})");
            }

            var isFriendly = competition.Contains("友谊", StringComparison.OrdinalIgnoreCase)
                             || competition.Contains("Friendly", StringComparison.OrdinalIgnoreCase);
            var missingNotes = new List<string>();
            if (isFriendly)
            {
                missingNotes.Add("本场为友谊赛，FM27 无正式赛前球探对手报告（无球阵型与具体逼抢指令未提供）。");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(mostUsedFormation)) missingNotes.Add("对手常用阵型暂未读回，可打开对手报告页面补充。");
                missingNotes.Add("对手细分无球阵型与具体逼抢倾向需打开对手报告/赛前简报补充。");
            }

            nextOpponent = new OpponentIntelSnapshot
            {
                OpponentName = opponentName,
                IsHomeMatch = isHome,
                Competition = competition,
                MatchDate = matchDate,
                InPossessionFormation = string.IsNullOrWhiteSpace(mostUsedFormation) ? null : mostUsedFormation,
                TacticalStyle = string.IsNullOrWhiteSpace(expectedStyle) ? null : expectedStyle,
                RecentFormEvidence = evidence,
                MissingDataNotes = missingNotes
            };
        }

        if (DateTime.TryParse(currentDate, out var today))
        {
            upcomingSlots = ReadUpcomingFixtures(8, ref newlyBound).Where(slot =>
                DateTime.TryParse(slot.Date, out var date) && (date - today).TotalDays is >= 0 and <= 7).ToList();
        }
        matchesThisWeek = upcomingSlots.Count;
        if (matchesThisWeek == 0 && int.TryParse(daysUntil, out var nextDays) && nextDays is >= 0 and <= 7)
        {
            matchesThisWeek = 1;
        }
        return (nextOpponent, matchesThisWeek, upcomingSlots);
    }

    private static List<TrainingSessionSlot> ReadUpcomingFixtures(int futureCount, ref bool newlyBound)
    {
        futureCount = Math.Clamp(futureCount, 1, 20);
        var fixRoot = $"fm27ai.g{_pullGen}.fix";
        var fixCtxPaths = new Dictionary<string, string> { ["team"] = "Human.Team" };
        var fixCtxInts = new Dictionary<string, int>
        {
            ["previousamount"] = 0,
            ["futureamount"] = 20,
            ["fixturepadding"] = 0,
            ["yearindex"] = 0
        };

        var fixtures = BindingAccess.TryPullList(
            $"{fixRoot}.team.FixtureList",
            fixRoot,
            new[] { "FixtureDate", "HasResult", "HomeTeam.Name", "AwayTeam.Name", "Competition.Name" },
            ref newlyBound,
            contextFromPaths: fixCtxPaths,
            contextInts: fixCtxInts,
            maxItems: 24);

        var upcomingSlots = new List<TrainingSessionSlot>();
        DateTime.TryParse(_lastKnownDate, out var curDt);
        foreach (var fx in fixtures)
        {
            if (string.Equals(fx.GetValueOrDefault("HasResult"), "True", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rawDate = fx.GetValueOrDefault("FixtureDate");
            var parsed = BindingAccess.ParsePackedDate(rawDate);
            var fxDateStr = parsed?.Day.ToString("yyyy-MM-dd") ?? rawDate ?? string.Empty;
            var h = fx.GetValueOrDefault("HomeTeam.Name", string.Empty);
            var a = fx.GetValueOrDefault("AwayTeam.Name", string.Empty);
            var comp = fx.GetValueOrDefault("Competition.Name", string.Empty);

            if (parsed is not null && (curDt == default || parsed.Value.Day >= curDt))
            {
                upcomingSlots.Add(new TrainingSessionSlot
                {
                    DayOfWeek = parsed.Value.Day.DayOfWeek.ToString(),
                    Date = fxDateStr,
                    SlotIndex = 0,
                    SessionName = $"{h} vs {a}" + (string.IsNullOrWhiteSpace(comp) ? string.Empty : $" ({comp})"),
                    IsMatchSlot = true,
                    IsLocked = true
                });
            }
        }
        return upcomingSlots.OrderBy(slot => slot.Date, StringComparer.Ordinal).Take(futureCount).ToList();
    }

    private static PostMatchReportSnapshot? ReadLastMatchReport(SaveIdentity save, ref bool newlyBound)
    {
        const string at = "Human.Team.LastFixture";
        var hasResult = BindingAccess.TryReadOrBindString($"{at}.HasResult", ref newlyBound);
        if (!string.Equals(hasResult, "True", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var home = BindingAccess.TryReadOrBindString($"{at}.HomeTeam.Name", ref newlyBound) ?? string.Empty;
        var away = BindingAccess.TryReadOrBindString($"{at}.AwayTeam.Name", ref newlyBound) ?? string.Empty;
        var competition = BindingAccess.TryReadOrBindString($"{at}.Competition.Name", ref newlyBound) ?? string.Empty;
        var homeScore = BindingAccess.TryReadOrBindString($"{at}.HomeScore", ref newlyBound) ?? "0";
        var awayScore = BindingAccess.TryReadOrBindString($"{at}.AwayScore", ref newlyBound) ?? "0";
        var potm = BindingAccess.TryReadOrBindString($"{at}.PlayerOfTheMatch.Name", ref newlyBound);
        var potmRating = BindingAccess.TryReadOrBindString($"{at}.PlayerOfTheMatchRating", ref newlyBound);
        var hPoss = BindingAccess.TryReadOrBindString($"{at}.HomePossession", ref newlyBound);
        var aPoss = BindingAccess.TryReadOrBindString($"{at}.AwayPossession", ref newlyBound);
        var hShots = BindingAccess.TryReadOrBindString($"{at}.HomeShots", ref newlyBound);
        var aShots = BindingAccess.TryReadOrBindString($"{at}.AwayShots", ref newlyBound);
        var hSot = BindingAccess.TryReadOrBindString($"{at}.HomeShotsOnTarget", ref newlyBound);
        var aSot = BindingAccess.TryReadOrBindString($"{at}.AwayShotsOnTarget", ref newlyBound);
        var hXg = BindingAccess.TryReadOrBindString($"{at}.HomeExpectedGoals", ref newlyBound);
        var aXg = BindingAccess.TryReadOrBindString($"{at}.AwayExpectedGoals", ref newlyBound);

        var stats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(competition)) stats["Competition"] = competition;
        if (!string.IsNullOrWhiteSpace(hPoss) || !string.IsNullOrWhiteSpace(aPoss)) stats["Possession"] = $"{hPoss} - {aPoss}";
        if (!string.IsNullOrWhiteSpace(hShots) || !string.IsNullOrWhiteSpace(aShots)) stats["Shots"] = $"{hShots} - {aShots}";
        if (!string.IsNullOrWhiteSpace(hSot) || !string.IsNullOrWhiteSpace(aSot)) stats["ShotsOnTarget"] = $"{hSot} - {aSot}";
        if (!string.IsNullOrWhiteSpace(hXg) || !string.IsNullOrWhiteSpace(aXg)) stats["xG"] = $"{hXg} - {aXg}";
        if (!string.IsNullOrWhiteSpace(potm)) stats["PlayerOfTheMatch"] = string.IsNullOrWhiteSpace(potmRating) ? potm : $"{potm} ({potmRating})";

        var reportRoot = $"fm27ai.g{_pullGen}.last";
        var events = ReadFixtureIncidents(at, reportRoot, home, away, ref newlyBound);
        if (events.Count == 0)
        {
            foreach (var (sidePath, teamName, side) in new[] { ($"{at}.HomeEventInfos", home, "home"), ($"{at}.AwayEventInfos", away, "away") })
            {
                var rows = BindingAccess.TryPullList(sidePath, $"{reportRoot}.{side}",
                    new[] { "EventType", "TimeString", "Player.Name" }, ref newlyBound, maxItems: 24);
                foreach (var row in rows)
                {
                    var time = row.GetValueOrDefault("TimeString", string.Empty);
                    var kind = FixtureEventKind(row.GetValueOrDefault("EventType"));
                    if (kind is null || time.Length == 0) continue;
                    foreach (var entry in time.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        events.Add(new MatchEventEntry
                        {
                            Minute = ParseMinute(entry), EventType = kind, Team = teamName,
                            Summary = $"{row.GetValueOrDefault("Player.Name")} {entry}".Trim()
                        });
                    }
                }
            }
        }
        foreach (var (side, team) in new[] { ("Home", home), ("Away", away) })
        {
            var root = $"{reportRoot}.{side}.stats";
            BindingAccess.TryCopyNode($"{root}.fixture", at, ref newlyBound);
            BindingAccess.TryCopyNode($"{root}.IsHomeTeam", side == "Home" ? "const.True" : "const.False", ref newlyBound);
            var players = BindingAccess.TryPullList($"{root}.fixture.PlayerMatchStats", root,
                new[] { "IncidentType", "TimeString", "MatchTime", "Player.Name" }, ref newlyBound, maxItems: 35);
            foreach (var player in players.Where(row => row.GetValueOrDefault("IncidentType") == "1"))
            {
                var when = player.GetValueOrDefault("TimeString") ?? player.GetValueOrDefault("MatchTime");
                if (string.IsNullOrWhiteSpace(when)) continue;
                events.Add(new MatchEventEntry
                {
                    Minute = ParseMinute(when), EventType = "Sub", Team = team,
                    Summary = $"{player.GetValueOrDefault("Player.Name")} {when}".Trim()
                });
            }
        }

        var opponent = string.Equals(home, save.ClubName, StringComparison.OrdinalIgnoreCase) ? away : home;
        var matchDate = BindingAccess.ParsePackedDate(BindingAccess.TryReadOrBindString($"{at}.FixtureDate", ref newlyBound))
            ?.Day.ToString("yyyy-MM-dd") ?? _lastKnownDate;
        return new PostMatchReportSnapshot
        {
            MatchId = $"{home}_vs_{away}_{matchDate}",
            MatchDate = matchDate,
            OpponentName = opponent,
            FinalScore = $"{home} {homeScore}-{awayScore} {away}".Trim(),
            DataHubSummary = stats,
            Events = events.Distinct().OrderBy(e => e.Minute).ToList()
        };
    }

    private static List<MatchEventEntry> ReadFixtureIncidents(string fixture, string root, string home, string away,
        ref bool newlyBound)
    {
        BindingAccess.TryCopyNode($"{root}.fixture", fixture, ref newlyBound);
        BindingAccess.TryCopyNode($"{root}.ShowAllEventTypes", "const.True", ref newlyBound);
        var rows = BindingAccess.TryPullList($"{root}.fixture.Incidents", root,
            new[] { "IncidentType", "TeamSelectionIndex", "TimeString", "Player.Name", "Player2.Name" },
            ref newlyBound, maxItems: 40);
        return rows.Where(r => FixtureEventKind(r.GetValueOrDefault("IncidentType")) is not null &&
                !string.IsNullOrWhiteSpace(r.GetValueOrDefault("TimeString")))
            .Select(r =>
            {
                var time = r["TimeString"];
                var summary = string.Join(" · ", new[] { r.GetValueOrDefault("Player.Name"), r.GetValueOrDefault("Player2.Name"), time }
                    .Where(value => !string.IsNullOrWhiteSpace(value)));
                return new MatchEventEntry
                {
                    Minute = ParseMinute(time), EventType = FixtureEventKind(r.GetValueOrDefault("IncidentType"))!,
                    Team = r.GetValueOrDefault("TeamSelectionIndex") switch { "0" => home, "1" => away, _ => string.Empty },
                    Summary = summary
                };
            }).OrderBy(e => e.Minute).ToList();
    }

    private static string? FixtureEventKind(string? code) => code switch
    {
        "0" or "1" or "2" => "Goal",
        "3" => "RedCard",
        _ => null
    };

    private static MatchSnapshot ReadMatch(List<PlayerSnapshot> squad, TacticSnapshot tactic, ref bool newlyBound)
    {
        var nativeUi = GameMatchPlayback.GetActiveUi();
        var period = ReadMatchPeriod(nativeUi);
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
        var matchPlayers = new Dictionary<string, SortedDictionary<int, string>>(StringComparer.Ordinal);
        int? substitutionsRemaining = null;

        foreach (var (path, node) in BindingAccess.WalkTree(50000))
        {
            var name = node.Name;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (name == "playerinfo" && GameMatchPlayback.TryFindHumanMatchRow(path, out var group, out var slot))
            {
                if (!matchPlayers.TryGetValue(group, out var rows))
                    matchPlayers[group] = rows = new SortedDictionary<int, string>();
                rows.TryAdd(slot, path.TrimStart('.'));
            }
            else if (name == "SubsRemaining" && path.EndsWith(".Match.Tactic.SubsRemaining", StringComparison.OrdinalIgnoreCase))
            {
                substitutionsRemaining ??= TryParseInt(BindingAccess.FormatTypedValue(node.Value));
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
                    MatchFieldPaths[name] = path.TrimStart('.');
                }
            }
            else if (wantedDugout.Contains(name) && !dugout.ContainsKey(name) && node.Value is { IsNull: false } dv)
            {
                var txt = BindingAccess.FormatTypedValue(dv);
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    dugout[name] = txt;
                    MatchFieldPaths[name] = path.TrimStart('.');
                }
            }
        }

        var minute = ParseMinute(fields.GetValueOrDefault("MatchTime"));
        var homeScore = ParseInt(fields.GetValueOrDefault("MatchHomeScore"));
        var awayScore = ParseInt(fields.GetValueOrDefault("MatchAwayScore"));
        var (fixtureHome, fixtureAway) = ReadFixtureTeams(ref newlyBound);
        var homeTeam = fields.GetValueOrDefault("HomeTeamName", fixtureHome);
        var awayTeam = fields.GetValueOrDefault("AwayTeamName", fixtureAway);
        var humanIsHome = !string.Equals(fields.GetValueOrDefault("IsHomeTeamHuman"), "False", StringComparison.OrdinalIgnoreCase);
        var isPlaying = string.Equals(fields.GetValueOrDefault("IsPlaying"), "True", StringComparison.OrdinalIgnoreCase);

        var (availableTweaks, activeTweaks, pendingTweaks) =
            ReadMatchTweaks(matchTacticPath, ref newlyBound, out var activePlayerTweaks, out var pendingPlayerTweaks);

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
        var bench = tactic.Bench.Where(slot => slot.PlayerId is > 0)
            .Select(slot => squad.FirstOrDefault(player => player.PlayerId == slot.PlayerId)
                ?? new PlayerSnapshot { PlayerId = slot.PlayerId!.Value, Name = slot.PlayerName ?? string.Empty })
            .ToList();
        List<PlayerSnapshot>? liveStarters = null;
        foreach (var rows in matchPlayers.Values.OrderByDescending(group => group.Count))
        {
            var players = new List<PlayerSnapshot>();
            foreach (var (slot, path) in rows.Where(pair => pair.Key < 11))
            {
                var item = GameMatchPlayback.ReadHumanMatchPlayer(path, slot, squad, ref newlyBound);
                if (item is not null) players.Add(item);
            }
            if (players.Count == 11 && players.Select(player => player.PlayerId).Distinct().Count() == players.Count)
            {
                liveStarters = players;
                break;
            }
        }
        if (liveStarters is not null)
        {
            kickoffLineup = liveStarters;
            bench.RemoveAll(substitute => liveStarters.Any(active => active.PlayerId == substitute.PlayerId));
        }
        else
        {
            // Static squad fitness often remains at 100 throughout playback.
            kickoffLineup = kickoffLineup.Select(player => player with { Condition = null }).ToList();
        }

        var dugoutHint = FormatDugoutHint(
            dugout.GetValueOrDefault("MatchDugoutSelectedEventType"),
            dugout.GetValueOrDefault("MatchDugoutSelectedEventTweakId"),
            dugout.GetValueOrDefault("MatchDugoutSelectedEventTweakAction"),
            dugout.GetValueOrDefault("AnalysisFeedbackMinute"));
        var incidents = ReadFixtureIncidents("Human.Team.NextFixture", $"fm27ai.g{_pullGen}.live",
            homeTeam, awayTeam, ref newlyBound).Where(e => e.Minute <= minute + 1).ToList();
        var cards = GameMatchPlayback.ReadCards(nativeUi?.m_currentMatchFrame, minute, homeTeam, awayTeam, squad);
        foreach (var card in cards)
        {
            if (!incidents.Any(previous => previous.EventType == card.EventType && previous.Team == card.Team &&
                    Math.Abs(previous.Minute - card.Minute) <= 1 &&
                    previous.Summary.Contains(card.Summary, StringComparison.Ordinal)))
                incidents.Add(card);
        }

        return new MatchSnapshot
        {
            IsDuringMatch = true,
            MatchId = BuildMatchId(homeTeam, awayTeam, _lastKnownDate),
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
            ActiveMatchScreen = ReadMatchScreen(nativeUi),
            Commentary = fields.GetValueOrDefault("MatchHighlightCommentary", string.Empty),
            DugoutHint = dugoutHint,
            SubsRemaining = substitutionsRemaining,
            HasLiveLineupReadback = liveStarters is not null,
            KickoffLineup = kickoffLineup,
            Bench = bench,
            AvailableTeamTweaks = availableTweaks,
            ActiveTeamTweaks = activeTweaks,
            PendingTeamTweaks = pendingTweaks,
            ActivePlayerTweaks = activePlayerTweaks,
            PendingPlayerTweaks = pendingPlayerTweaks,
            RecentEvents = incidents.OrderBy(entry => entry.Minute).TakeLast(12).ToList()
        };
    }

    internal static (List<MatchTweakOption> Available, List<string> Active, List<PendingTweakOperation> Pending) ReadMatchTweaks(string? matchTacticPath)
    {
        var dummy = false;
        return ReadMatchTweaks(matchTacticPath, ref dummy);
    }

    internal static (List<MatchTweakOption> Available, List<string> Active, List<PendingTweakOperation> Pending) ReadMatchTweaks(string? matchTacticPath, ref bool newlyBound)
        => ReadMatchTweaks(matchTacticPath, ref newlyBound, out _, out _);

    internal static (List<MatchTweakOption> Available, List<string> Active, List<PendingTweakOperation> Pending) ReadMatchTweaks(
        string? matchTacticPath, ref bool newlyBound,
        out List<PendingTweakOperation> activePlayers, out List<PendingTweakOperation> pendingPlayers)
    {
        var available = new List<MatchTweakOption>();
        var active = new List<string>();
        var pending = new List<PendingTweakOperation>();
        activePlayers = new List<PendingTweakOperation>();
        pendingPlayers = new List<PendingTweakOperation>();

        const string optionsPath = "data.TacticalTweakTeamOptions";
        var optionsVal = BindingAccess.TryGetValue(optionsPath);
        if (optionsVal is null)
        {
            if (BindingAccess.TryBindPath(optionsPath))
            {
                newlyBound = true;
            }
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
                if (BindingAccess.TryBindPath(pendingPath))
                {
                    newlyBound = true;
                }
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
                        var id = NormalizeTweakId(fields.GetValueOrDefault("TacticTweakID", string.Empty));
                        var opRaw = fields.GetValueOrDefault("TacticTweakPendingOpKind",
                            fields.GetValueOrDefault("TacticTweakOpType",
                                fields.GetValueOrDefault("Operation", "Apply")));
                        if (string.Equals(opRaw, "0", StringComparison.Ordinal) ||
                            string.Equals(opRaw, "None", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var op = string.Equals(opRaw, "2", StringComparison.Ordinal) ||
                            string.Equals(opRaw, "Remove", StringComparison.OrdinalIgnoreCase)
                            ? "Remove" : "Apply";
                        if (!string.IsNullOrWhiteSpace(id))
                        {
                            var row = new PendingTweakOperation
                            {
                                TweakId = id,
                                Operation = op,
                                TargetPlayerIndex = TryParseInt(fields.GetValueOrDefault("TacticTweakTargetPlayerIndex"))
                            };
                            if (IsIndividualTweak(id)) pendingPlayers.Add(row);
                            else pending.Add(row with { TargetPlayerIndex = null });
                        }
                    }
                }
                catch { }
            }

            // Active tweaks (pulled as reference list per FM27 27.1 + DynamicReference fallback)
            var activePath = $"{matchTacticPath}.TacticActiveTweaks";
            var pulledActive = BindingAccess.TryPullList(
                activePath,
                $"fm27ai.g{_pullGen}.activetweaks",
                new[] { "TacticTweakID", "TacticTweakTargetPlayerIndex" },
                ref newlyBound,
                maxItems: 24);

            foreach (var row in pulledActive)
            {
                if (row.TryGetValue("TacticTweakID", out var id) && !string.IsNullOrWhiteSpace(id))
                {
                    AddActiveTweak(id, row.GetValueOrDefault("TacticTweakTargetPlayerIndex"), active, activePlayers);
                }
            }

            if (active.Count == 0 && activePlayers.Count == 0)
            {
                var activeVal = BindingAccess.TryGetValue(activePath);
                if (activeVal is not null)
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
                                AddActiveTweak(id, fields.GetValueOrDefault("TacticTweakTargetPlayerIndex"), active, activePlayers);
                            }
                        }
                    }
                    catch { }
                }
            }
        }

        return (available, active.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), pending);
    }

    internal static bool IsIndividualTweak(string id) =>
        NormalizeTweakId(id).ToUpperInvariant() is "KEEPITSIMPLE" or "MAKESOMETHINGHAPPEN" or "EXPRESSYOURSELF" or
            "STICKTOTHEPLAN" or "ENGAGEYOUROPPONENT" or "EASEOFF";

    private static void AddActiveTweak(string raw, string? index,
        List<string> team, List<PendingTweakOperation> players)
    {
        var id = NormalizeTweakId(raw);
        if (IsIndividualTweak(id))
            players.Add(new PendingTweakOperation
            {
                TweakId = id, Operation = "Active", TargetPlayerIndex = TryParseInt(index)
            });
        else
            team.Add(id);
    }

    private static string NormalizeTweakId(string id)
    {
        if (byte.TryParse(id, out var numeric))
        {
            var value = (FM.UI.TacticalTweak)numeric;
            if (Enum.IsDefined(value))
            {
                return value.ToString();
            }
        }

        return id;
    }

    internal static string? FindMatchTacticPath()
    {
        foreach (var (path, node) in BindingAccess.WalkTree(50000))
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

    private static string ReadMatchPeriod(FM.Match.FMMatchUIComponent? component)
    {
        try
        {
            return component?.m_matchUIState?.m_matchStatePeriod?.Value.ToString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ReadMatchScreen(FM.Match.FMMatchUIComponent? component) =>
        component?.m_matchUIState?.m_tacticsPanelForcedOpen?.Value == true ? "MatchTactics" : "MatchDay";

    private static TacticSnapshot ReadTactic(ref bool newlyBound)
    {
        // 1. Primary path: global Human.Team.Tactic scoped with Boolean=const.True (works on ANY screen in FM27 27.1.1).
        var globalTactic = ReadGlobalTeamTactic(ref newlyBound);
        if (!string.IsNullOrWhiteSpace(globalTactic.InPossessionFormation) ||
            !string.IsNullOrWhiteSpace(globalTactic.Mentality) ||
            globalTactic.Starters.Count > 0)
        {
            return globalTactic;
        }

        // 2. Fallback: walk active screen's Tactics Planner nodes.
        Dictionary<string, string>? header = null;
        string? headerPath = null;
        var slots = new SortedDictionary<int, TacticSlotSnapshot>();
        var bench = new SortedDictionary<int, TacticSlotSnapshot>();

        foreach (var (path, node) in BindingAccess.WalkTree(50000))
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

                if (node.Parent is not null)
                {
                    EnrichTacticSlotFromSiblings(node.Parent, fields);
                }

                var ipRole = fields.GetValueOrDefault("IPRoleName") ?? fields.GetValueOrDefault("IPRole", string.Empty);
                var oopRole = fields.GetValueOrDefault("OOPRoleName") ?? fields.GetValueOrDefault("OOPRole", string.Empty);
                var playerName = fields.GetValueOrDefault("Player") ?? fields.GetValueOrDefault("ShirtName");

                slots[idx] = new TacticSlotSnapshot
                {
                    SlotIndex = idx,
                    PositionLabel = fields.GetValueOrDefault("PositionName", $"Pos#{idx}"),
                    InPossessionRole = ipRole,
                    OutOfPossessionRole = oopRole,
                    PlayerId = int.TryParse(fields.GetValueOrDefault("PlayerIndex"), out var pid) ? pid : null,
                    PlayerName = playerName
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
        string? overallEffectiveness = null;
        var style = header.GetValueOrDefault("TacticalStyle", string.Empty);
        if (!string.IsNullOrWhiteSpace(headerPath))
        {
            for (var n = 1; n <= 3; n++)
            {
                var slotName = BindingAccess.TryReadOrBindString($"{headerPath}.TacticSlot{n}Name", ref newlyBound);
                if (!string.IsNullOrWhiteSpace(slotName))
                {
                    availableSlots[n] = slotName;
                }
            }

            var dropdownStyle = BindingAccess.TryReadOrBindString($"{headerPath}.TacticalStyleDropdown.DisplayValue", ref newlyBound);
            if (!string.IsNullOrWhiteSpace(dropdownStyle))
            {
                style = dropdownStyle;
            }

            overallEffectiveness = BindingAccess.TryReadOrBindString($"{headerPath}.TacticalEffectiveness.OverallEffectiveness.MinValue", ref newlyBound);
        }

        return new TacticSnapshot
        {
            ActiveSlot = int.TryParse(header.GetValueOrDefault("CurrentSlot"), out var activeSlot) ? activeSlot : 1,
            TacticName = header.GetValueOrDefault("TacticName", header.GetValueOrDefault("Name", "当前战术")),
            TacticalStyle = style,
            Mentality = header.GetValueOrDefault("MentalityString", string.Empty),
            InPossessionFormation = header.GetValueOrDefault("FormationName", string.Empty),
            OutOfPossessionFormation = header.GetValueOrDefault("OOPFormationName", string.Empty),
            OverallEffectiveness = overallEffectiveness,
            AvailableSlots = availableSlots,
            Starters = slots.Values.ToList(),
            Bench = bench.Values.ToList()
        };
    }

    private static TacticSnapshot ReadGlobalTacticHeader(ref bool newlyBound)
    {
        var ipScope = $"fm27ai.g{_pullGen}.tactic.ip";
        var oopScope = $"fm27ai.g{_pullGen}.tactic.oop";

        BindingAccess.TryCopyNode($"{ipScope}.Boolean", "const.True", ref newlyBound);
        BindingAccess.TryCopyNode($"{ipScope}.InPossession", "const.True", ref newlyBound);
        BindingAccess.TryCopyNode($"{ipScope}.team", "Human.Team", ref newlyBound);

        BindingAccess.TryCopyNode($"{oopScope}.Boolean", "const.True", ref newlyBound);
        BindingAccess.TryCopyNode($"{oopScope}.InPossession", "const.False", ref newlyBound);
        BindingAccess.TryCopyNode($"{oopScope}.team", "Human.Team", ref newlyBound);

        var ipTac = $"{ipScope}.team.Tactic";
        var oopTac = $"{oopScope}.team.Tactic";

        var tacticName = BindingAccess.TryReadOrBindString($"{ipTac}.CurrentTacticSlotName", ref newlyBound)
                         ?? BindingAccess.TryReadOrBindString($"{ipTac}.Name", ref newlyBound)
                         ?? string.Empty;
        var mentality = BindingAccess.TryReadOrBindString($"{ipTac}.MentalityString", ref newlyBound) ?? string.Empty;
        var style = BindingAccess.TryReadOrBindString($"{ipTac}.TacticalStyleDropdown.DisplayValue", ref newlyBound)
                    ?? BindingAccess.TryReadOrBindString($"{ipTac}.TacticalStyle", ref newlyBound)
                    ?? string.Empty;
        var ipFormation = BindingAccess.TryReadOrBindString($"{ipTac}.FormationName", ref newlyBound) ?? string.Empty;
        var oopFormation = BindingAccess.TryReadOrBindString($"{oopTac}.FormationName", ref newlyBound) ?? string.Empty;
        var currentSlotRaw = BindingAccess.TryReadOrBindString($"{ipTac}.CurrentTacticSlot", ref newlyBound);
        var overallEff = BindingAccess.TryReadOrBindString($"{ipTac}.TacticalEffectiveness.OverallEffectiveness.MinValue", ref newlyBound);
        return new TacticSnapshot
        {
            ActiveSlot = int.TryParse(currentSlotRaw, out var slotNum) ? slotNum : 1,
            TacticName = tacticName,
            TacticalStyle = style,
            Mentality = mentality,
            InPossessionFormation = ipFormation,
            OutOfPossessionFormation = oopFormation,
            OverallEffectiveness = overallEff
        };
    }

    private static TacticSnapshot ReadGlobalTeamTactic(ref bool newlyBound, bool readScreenRoleHints = true)
    {
        var screenRoleHints = readScreenRoleHints
            ? HarvestRoleNamesFromUiAndBindings()
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var header = ReadGlobalTacticHeader(ref newlyBound);
        var ipTac = $"fm27ai.g{_pullGen}.tactic.ip.team.Tactic";
        var availableSlots = new Dictionary<int, string>();
        for (var n = 1; n <= 3; n++)
        {
            var slotName = BindingAccess.TryReadOrBindString($"{ipTac}.TacticSlot{n}Name", ref newlyBound);
            if (!string.IsNullOrWhiteSpace(slotName))
            {
                availableSlots[n] = slotName;
            }
        }

        var starters = new List<TacticSlotSnapshot>();
        var bench = new List<TacticSlotSnapshot>();

        for (var i = 0; i < 20; i++)
        {
            var slotScope = $"fm27ai.g{_pullGen}.tactic.slot{i}";
            BindingAccess.TryCopyNode($"{slotScope}.Boolean", "const.True", ref newlyBound);
            BindingAccess.TryCopyNode($"{slotScope}.team", "Human.Team", ref newlyBound);
            BindingAccess.TrySetIntNode($"{slotScope}.TeamSelectionIndex", i);

            var st = $"{slotScope}.team.Tactic";
            var playerName = BindingAccess.TryReadOrBindString($"{st}.PlayerFromTeamSelectionIndex.Name", ref newlyBound);
            var playerUidRaw = BindingAccess.TryReadOrBindString($"{st}.PlayerFromTeamSelectionIndex.UniqueId", ref newlyBound);
            var selPlayerIdxRaw = BindingAccess.TryReadOrBindString($"{st}.TacticsTeamSelectionForIndex.PlayerIndex", ref newlyBound);

            if (i < 11)
            {
                var ipPosRaw = BindingAccess.TryReadOrBindString($"{st}.IPPosition", ref newlyBound) ?? string.Empty;
                var oopPosRaw = BindingAccess.TryReadOrBindString($"{st}.OOPPosition", ref newlyBound) ?? string.Empty;
                var ipRoleRaw = BindingAccess.TryReadOrBindString($"{st}.IPRole", ref newlyBound) ?? string.Empty;
                var oopRoleRaw = BindingAccess.TryReadOrBindString($"{st}.OOPRole", ref newlyBound) ?? string.Empty;

                var ipPos = DecodePositionMask(ipPosRaw);
                var oopPos = DecodePositionMask(oopPosRaw);
                var ipRole = ResolveRoleDisplayName(ipRoleRaw, isOop: false, slotIndex: i, screenRoleHints);
                var oopRole = ResolveRoleDisplayName(oopRoleRaw, isOop: true, slotIndex: i, screenRoleHints);

                if (!string.IsNullOrWhiteSpace(playerName) || !string.IsNullOrWhiteSpace(ipRole) || !string.IsNullOrWhiteSpace(ipPos))
                {
                    var posLabel = string.IsNullOrWhiteSpace(oopPos) || string.Equals(ipPos, oopPos, StringComparison.OrdinalIgnoreCase)
                        ? (string.IsNullOrWhiteSpace(ipPos) ? $"Pos#{i}" : ipPos)
                        : $"{ipPos} / 无球:{oopPos}";

                    starters.Add(new TacticSlotSnapshot
                    {
                        SlotIndex = i,
                        PositionLabel = posLabel,
                        InPossessionRole = ipRole,
                        OutOfPossessionRole = oopRole,
                        PlayerId = TryParseInt(playerUidRaw) ?? TryParseInt(selPlayerIdxRaw),
                        PlayerName = playerName
                    });
                }
            }
            else if (!string.IsNullOrWhiteSpace(playerName))
            {
                bench.Add(new TacticSlotSnapshot
                {
                    SlotIndex = i,
                    PositionLabel = $"S{i - 10}",
                    PlayerId = TryParseInt(playerUidRaw) ?? TryParseInt(selPlayerIdxRaw),
                    PlayerName = playerName
                });
            }
        }

        return header with
        {
            AvailableSlots = availableSlots,
            Starters = starters,
            Bench = bench
        };
    }

    internal static string DecodePositionMask(string rawMask)
    {
        if (string.IsNullOrWhiteSpace(rawMask) || !long.TryParse(rawMask.Trim(), out var bits) || bits <= 0)
        {
            return rawMask;
        }

        (long Bit, string Code)[] spots =
        {
            (1L, "GK"), (4L, "DR"), (8L, "DL"), (16L, "DC"),
            (32L, "WBR"), (64L, "WBL"), (128L, "DM"),
            (256L, "MR"), (512L, "ML"), (1024L, "MC"),
            (2048L, "AMR"), (4096L, "AML"), (8192L, "AMC"),
            (16384L, "ST"), (32768L, "STR"), (65536L, "STL")
        };

        string? code = null;
        foreach (var (bit, name) in spots)
        {
            if ((bits & bit) != 0)
            {
                code = name;
                break;
            }
        }

        if (code is null)
        {
            return rawMask;
        }

        if ((bits & 1048576L) != 0) code += "L";
        else if ((bits & 2097152L) != 0) code += "R";
        return code;
    }

    private static Dictionary<string, string> HarvestRoleNamesFromUiAndBindings()
    {
        var language = SafeLanguage();
        if (!string.Equals(language, _roleLanguage, StringComparison.OrdinalIgnoreCase))
        {
            RoleNameCache.Clear();
            _roleLanguage = language;
        }
        var hints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 1. Harvest localized role names directly from Tactics SIDropdown m_choices (RowData -> DisplayValue -> Role + TacticsRoleName/DisplayValue).
        try
        {
            var roleDropdownIndex = 0;
            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (doc?.rootVisualElement is null || !doc.gameObject.activeInHierarchy) continue;
                var stack = new Stack<VisualElement>();
                stack.Push(doc.rootVisualElement);
                while (stack.Count > 0)
                {
                    var cur = stack.Pop();
                    try
                    {
                        var dd = cur.TryCast<SIDropdown>();
                        if (dd?.m_choices is { Count: > 0 } choices)
                        {
                            var foundRoleInDropdown = false;
                            var phasePrefix = (roleDropdownIndex % 2 == 1) ? "oop:" : "ip:";
                            for (var c = 0; c < choices.Count && c < 60; c++)
                            {
                                var (roleBit, label) = ExtractRoleBitAndLabel(choices[c]);
                                if (!string.IsNullOrWhiteSpace(roleBit) && !string.IsNullOrWhiteSpace(label))
                                {
                                    foundRoleInDropdown = true;
                                    RoleNameCache[phasePrefix + roleBit] = label;
                                    RoleNameCache[roleBit] = label;
                                }
                            }

                            if (foundRoleInDropdown)
                            {
                                roleDropdownIndex++;
                            }
                        }
                    }
                    catch
                    {
                    }

                    var h = cur.hierarchy;
                    for (var i = 0; i < h.childCount; i++) stack.Push(h.ElementAt(i));
                }
            }
        }
        catch
        {
        }

        // 2. Also harvest English/code role names from on-screen Tactics Position nodes (IPRoleName / OOPRoleName) as fallback.
        try
        {
            foreach (var (_, node) in BindingAccess.WalkTree(35000))
            {
                if (node.Name != "Position") continue;
                var fields = BindingAccess.ReadImmediateChildFields(node);
                if (!fields.ContainsKey("IPRole") && !fields.ContainsKey("OOPRole")) continue;

                if (node.Parent is not null)
                {
                    EnrichTacticSlotFromSiblings(node.Parent, fields);
                }

                var idx = fields.GetValueOrDefault("TeamSelectionIndex", string.Empty);
                if (fields.TryGetValue("IPRoleName", out var ipName) && !string.IsNullOrWhiteSpace(ipName))
                {
                    var pretty = FormatRoleCodeName(ipName);
                    if (fields.TryGetValue("IPRole", out var ipBit) && !string.IsNullOrWhiteSpace(ipBit))
                    {
                        hints["ip:" + ipBit] = pretty;
                        hints[ipBit] = pretty;
                    }

                    if (!string.IsNullOrWhiteSpace(idx)) hints[$"slot:{idx}:ip"] = pretty;
                }

                if (fields.TryGetValue("OOPRoleName", out var oopName) && !string.IsNullOrWhiteSpace(oopName))
                {
                    var pretty = FormatRoleCodeName(oopName);
                    if (fields.TryGetValue("OOPRole", out var oopBit) && !string.IsNullOrWhiteSpace(oopBit))
                    {
                        hints["oop:" + oopBit] = pretty;
                        hints[oopBit] = pretty;
                    }

                    if (!string.IsNullOrWhiteSpace(idx)) hints[$"slot:{idx}:oop"] = pretty;
                }
            }
        }
        catch
        {
        }

        return hints;
    }

    internal static (string? RoleBit, string? Label) ExtractRoleBitAndLabel(SI.Core.TypedValue? choice)
    {
        if (choice is null || choice.IsNull) return (null, null);
        try
        {
            var rec = choice.Get()?.TryCast<DynamicReference>();
            if (rec is null) return (null, null);

            var rowData = BindingAccess.TryGetDynamicProperty(rec, "RowData");
            if (rowData is not null && !rowData.IsNull)
            {
                var nested = ExtractRoleBitAndLabel(rowData);
                if (!string.IsNullOrWhiteSpace(nested.RoleBit))
                {
                    if (!string.IsNullOrWhiteSpace(nested.Label))
                    {
                        return nested;
                    }

                    var outerLabel = ReadBestLabelFromRecord(rec);
                    return (nested.RoleBit, outerLabel);
                }
            }

            var displayVal = BindingAccess.TryGetDynamicProperty(rec, "DisplayValue");
            if (displayVal is not null && !displayVal.IsNull &&
                displayVal.Get()?.TryCast<DynamicReference>() is { } inner)
            {
                var roleProp = BindingAccess.TryGetDynamicProperty(inner, "Role");
                if (roleProp is not null && !roleProp.IsNull)
                {
                    var roleBit = BindingAccess.FormatTypedValue(roleProp);
                    var label = ReadBestLabelFromRecord(inner) ?? ReadBestLabelFromRecord(rec);
                    return (roleBit, label);
                }
            }

            var directRole = BindingAccess.TryGetDynamicProperty(rec, "Role");
            if (directRole is not null && !directRole.IsNull)
            {
                return (BindingAccess.FormatTypedValue(directRole), ReadBestLabelFromRecord(rec));
            }
        }
        catch
        {
        }

        return (null, null);
    }

    private static string? ReadBestLabelFromRecord(DynamicReference rec)
    {
        var fields = BindingAccess.ReadDynamicRecordFields(rec);
        foreach (var key in new[] { "TacticsRoleName", "DisplayValue", "Name", "Text", "Title" })
        {
            if (fields.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) && !val.Contains("DynamicReference", StringComparison.OrdinalIgnoreCase))
            {
                return val;
            }
        }

        return null;
    }

    private static string ResolveRoleDisplayName(string rawRole, bool isOop, int slotIndex, Dictionary<string, string> screenHints)
    {
        if (string.IsNullOrWhiteSpace(rawRole))
        {
            return string.Empty;
        }

        var phaseKey = (isOop ? "oop:" : "ip:") + rawRole;
        if (RoleNameCache.TryGetValue(phaseKey, out var cachedPhase)) return cachedPhase;
        if (ulong.TryParse(rawRole, out var bits) && bits > 0)
        {
            const ulong duties = (ulong)(FM.UI.InPossessionRole.DefendDuty | FM.UI.InPossessionRole.SupportDuty |
                FM.UI.InPossessionRole.AttackDuty | FM.UI.InPossessionRole.DefendStopperDuty |
                FM.UI.InPossessionRole.DefendCoveringDuty | FM.UI.InPossessionRole.FloatDuty);
            bits &= ~duties;
        }
        if (screenHints.TryGetValue(phaseKey, out var hintPhase)) return hintPhase;
        if (bits > 0)
        {
            var code = isOop ? Enum.GetName((FM.UI.OutOfPossessionRole)bits)
                : Enum.GetName((FM.UI.InPossessionRole)bits);
            if (code is not null) return FormatRoleCodeName(code);
        }
        return screenHints.GetValueOrDefault($"slot:{slotIndex}:{(isOop ? "oop" : "ip")}", FormatRoleCodeName(rawRole));
    }

    internal static string FormatRoleCodeName(string entry)
    {
        if (string.IsNullOrWhiteSpace(entry)) return string.Empty;
        if (entry.StartsWith("OP", StringComparison.Ordinal) && entry.Length > 2 && char.IsUpper(entry[2]))
        {
            entry = entry[2..];
        }

        entry = entry.Replace("Atacking", "Attacking", StringComparison.Ordinal);
        var sb = new System.Text.StringBuilder();
        foreach (var c in entry)
        {
            if (char.IsUpper(c) && sb.Length > 0) sb.Append(' ');
            sb.Append(c);
        }

        return sb.ToString();
    }

    internal static string? ReadNativeRoleCode(int slot, bool withoutBall) =>
        BindingAccess.TryReadString($"fm27ai.g{_pullGen}.tactic.slot{slot}.team.Tactic.{(withoutBall ? "OOPRole" : "IPRole")}");

    private static void EnrichTacticSlotFromSiblings(IReadOnlyNode holder, Dictionary<string, string> slot)
    {
        var queue = new Queue<IReadOnlyNode>();
        queue.Enqueue(holder);
        var seen = 0;

        while (queue.Count > 0 && seen++ < 350)
        {
            var node = queue.Dequeue();
            for (var c = node.FirstChild; c is not null; c = c.NextSibling)
            {
                queue.Enqueue(c);
            }

            if (node.Value is not { IsNull: false } val)
            {
                continue;
            }

            var text = BindingAccess.FormatTypedValue(val);
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (node.Name == "PlayerRole")
            {
                var role = text.Split(' ')[0];
                var key = role.StartsWith("OP", StringComparison.Ordinal) ? "OOPRoleName" : "IPRoleName";
                if (!slot.ContainsKey(key))
                {
                    slot[key] = role;
                }
            }
            else if (node.Name == "player-name" && !slot.ContainsKey("Player"))
            {
                slot["Player"] = text;
            }
        }
    }

    private static TrainingSnapshot ReadTraining(
        List<IndividualTrainingRecord> individualPlans,
        int matchesThisWeek,
        List<TrainingSessionSlot> upcomingMatchSlots)
    {
        var nativeSchedule = GameActionExecutor.ReadNativeTrainingCalendar(_lastKnownDate);
        var schedule = new List<TrainingSessionSlot>(nativeSchedule);

        foreach (var (_, node) in nativeSchedule.Count == 0 ? BindingAccess.WalkTree(45000) : Enumerable.Empty<(string, IReadOnlyNode)>())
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

        foreach (var fixture in upcomingMatchSlots)
        {
            if (schedule.Any(s => s.Date == fixture.Date && s.IsMatchSlot)) continue;
            var sameDay = schedule.Where(s => s.Date == fixture.Date).Select(s => s.SlotIndex).ToHashSet();
            var available = Enumerable.Range(0, 3).Where(index => !sameDay.Contains(index)).ToList();
            schedule.Add(available.Count == 1 ? fixture with { SlotIndex = available[0] } : fixture);
        }

        var matchCount = Math.Max(matchesThisWeek, schedule.Count(s => s.IsMatchSlot));
        return new TrainingSnapshot
        {
            WeekLabel = string.IsNullOrWhiteSpace(_lastKnownDate) ? "本周训练" : $"{_lastKnownDate} 所在周",
            MatchesThisWeek = matchCount,
            WeeklySchedule = schedule.OrderByDescending(s => s.IsMatchSlot || s.IsRecoverySlot || s.IsLocked).Take(21)
                .OrderBy(s => s.Date, StringComparer.Ordinal).ThenBy(s => s.SlotIndex).ToList(),
            IndividualPlans = individualPlans
        };
    }

    private static ScoutingOverviewSnapshot ReadScouting(List<PlayerSnapshot> squad, ref bool newlyBound)
    {
        var transferBudget = BindingAccess.TryReadOrBindString("Human.Club.TransferBudget", ref newlyBound);
        var wageRemaining = BindingAccess.TryReadOrBindString("Human.Club.RemainingWageBudget", ref newlyBound)
                            ?? BindingAccess.TryReadOrBindString("Human.Club.WageBudget", ref newlyBound);
        var scoutingBudget = BindingAccess.TryReadOrBindString("Human.ScoutingInfo.ScoutingBudget", ref newlyBound);

        var rules = new List<string>();
        var seenRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<PlayerSnapshot>();

        foreach (var (_, node) in BindingAccess.WalkTree(45000))
        {
            var fields = BindingAccess.ReadImmediateChildFields(node);
            if (fields.TryGetValue("SquadSelectionRuleString", out var ruleText) &&
                fields.TryGetValue("SquadSelectionRuleValue", out var ruleVal) &&
                seenRules.Add(ruleText))
            {
                var title = fields.GetValueOrDefault("SquadSelectionRuleTitle", string.Empty);
                var meets = fields.GetValueOrDefault("CurrentlyMeetsRule", string.Empty);
                var prefix = string.IsNullOrWhiteSpace(title) ? string.Empty : $"{title}: ";
                rules.Add($"{prefix}{ruleText} ({ruleVal}, Meets={meets})");
            }
        }

        // Capture visible PlayerCard (if user opened a scouted player profile) preserving exact/masked attribute ranges.
        var openCard = TryReadOpenPlayerCard();
        if (openCard is not null && !squad.Any(p => string.Equals(p.Name, openCard.Name, StringComparison.OrdinalIgnoreCase)))
        {
            candidates.Add(openCard);
        }

        // Capture visible recruitment player database rows (scoped strictly to rows rendered in active game UI).
        foreach (var candidate in ReadVisibleRecruitmentPlayers(squad, ref newlyBound))
        {
            if (!candidates.Any(existing =>
                    (candidate.PlayerId > 0 && existing.PlayerId == candidate.PlayerId) ||
                    string.Equals(existing.Name, candidate.Name, StringComparison.OrdinalIgnoreCase)))
            {
                candidates.Add(candidate);
            }
        }

        return new ScoutingOverviewSnapshot
        {
            TransferBudgetText = FormatMoneyIfNumeric(transferBudget),
            WageBudgetRemainingText = FormatMoneyIfNumeric(wageRemaining),
            ScoutingBudgetText = FormatMoneyIfNumeric(scoutingBudget),
            RegistrationRules = rules.Take(12).ToList(),
            Candidates = candidates
        };
    }

    private static List<PlayerSnapshot> ReadVisibleRecruitmentPlayers(List<PlayerSnapshot> squad, ref bool newlyBound)
    {
        var results = new List<PlayerSnapshot>();
        var visibleTexts = CollectVisibleGameTextElements();
        if (visibleTexts.Count == 0)
        {
            return results;
        }

        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (path, node) in BindingAccess.WalkTree(50000))
        {
            if (results.Count >= 25)
            {
                break;
            }

            if (!IsRecruitmentTableRowPath(path, "playertable"))
            {
                continue;
            }

            var itemPath = path.TrimStart('.');
            var name = BindingAccess.TryReadString($"{itemPath}.binding.Name");
            if (string.IsNullOrWhiteSpace(name) || FindMatchingVisibleTextElement(visibleTexts, name) is null)
            {
                continue;
            }

            if (squad.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) || !seenKeys.Add(name))
            {
                continue;
            }

            var id = ParseInt(BindingAccess.TryReadOrBindString($"{itemPath}.binding.UniqueId", ref newlyBound));
            if (id <= 0)
            {
                id = FindDescendantPositiveInt(node, "UniqueId", 80);
            }

            var age = ParseInt(BindingAccess.TryReadString($"{itemPath}.binding.Age"));
            var rawPosition = BindingAccess.TryReadString($"{itemPath}.6._remap0.ScoutedBestPosition")
                              ?? FindDescendantString(node, "ScoutedBestPosition", 80)
                              ?? FindDescendantString(node, "PositionCombinedString", 80)
                              ?? string.Empty;
            var position = long.TryParse(rawPosition.Trim(), out var posMask)
                ? (posMask > 0 ? DecodePositionMask(rawPosition) : string.Empty)
                : rawPosition;
            var transferValue = BindingAccess.TryReadString($"{itemPath}.A.3.binding.TransferValueRangeString")
                                ?? FindDescendantString(node, "TransferValueRangeString", 100);
            var wage = BindingAccess.TryReadString($"{itemPath}.B.binding.DisplayValue")
                       ?? BindingAccess.TryReadString($"{itemPath}.binding.ContextContractWeeklyWage.DisplayValue");

            var attrs = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase);
            var unknown = new List<string>();

            var caStar = TryReadStarRange(itemPath, "8", "当前能力星级");
            if (caStar is not null) attrs["当前能力星级"] = caStar;
            else unknown.Add("当前能力星级未侦察");

            var paStar = TryReadStarRange(itemPath, "9", "潜力星级");
            if (paStar is not null) attrs["潜力星级"] = paStar;
            else unknown.Add("潜力星级未侦察");

            unknown.Add("详细属性需打开球员档案进一步侦察");

            results.Add(new PlayerSnapshot
            {
                PlayerId = id,
                Name = name,
                Age = age,
                Position = position,
                EstimatedCostText = string.IsNullOrWhiteSpace(transferValue) ? null : transferValue,
                WageText = string.IsNullOrWhiteSpace(wage) ? null : wage,
                ScoutGrade = caStar?.FormatDisplay(),
                Attributes = attrs,
                UnknownScoutFields = unknown
            });
        }

        return results;
    }

    private static AttributeValue? TryReadStarRange(string itemPath, string colSegment, string label)
    {
        var minRaw = BindingAccess.TryReadString($"{itemPath}.{colSegment}.starrating.MinValue");
        var maxRaw = BindingAccess.TryReadString($"{itemPath}.{colSegment}.starrating.MaxValue");
        var hasMin = int.TryParse(minRaw, out var min) && min >= 0;
        var hasMax = int.TryParse(maxRaw, out var max) && max >= 0;
        if (!hasMin && !hasMax)
        {
            return null;
        }

        if (hasMin && hasMax && min == max)
        {
            return new AttributeValue { Name = label, Exact = min, TextDescription = $"{min / 4.0:0.##}★" };
        }

        return new AttributeValue
        {
            Name = label,
            Min = hasMin ? min : null,
            Max = hasMax ? max : null,
            TextDescription = hasMin && hasMax ? $"{min / 4.0:0.##}-{max / 4.0:0.##}★" : null
        };
    }

    private static PlayerSnapshot? TryReadOpenPlayerCard()
    {
        IReadOnlyNode? cardRoot = null;
        foreach (var (_, node) in BindingAccess.WalkTree(45000))
        {
            if (node.Name == "AttributeTypeInfo")
            {
                var root = node;
                while (root.Parent?.Parent is not null)
                {
                    root = root.Parent;
                }

                cardRoot = root;
                break;
            }
        }

        if (cardRoot is null)
        {
            return null;
        }

        var name = string.Empty;
        var id = 0;
        var age = 0;
        var pos = string.Empty;
        var attrs = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase);

        var queue = new Queue<IReadOnlyNode>();
        queue.Enqueue(cardRoot);
        var seen = 0;
        while (queue.Count > 0 && seen++ < 12000)
        {
            var cur = queue.Dequeue();
            for (var c = cur.FirstChild; c is not null; c = c.NextSibling)
            {
                queue.Enqueue(c);
            }

            if (cur.Name == "Person" && string.IsNullOrEmpty(name))
            {
                var pf = BindingAccess.ReadImmediateChildFields(cur);
                if (pf.TryGetValue("Name", out var n) && pf.ContainsKey("Age"))
                {
                    name = n;
                    id = ParseInt(pf.GetValueOrDefault("UniqueId"));
                    age = ParseInt(pf.GetValueOrDefault("Age"));
                    pos = pf.GetValueOrDefault("PositionCombinedString", string.Empty);
                }
            }
            else if (cur.Name == "attribute")
            {
                string? attrName = null;
                string? rating = null;
                for (var c = cur.FirstChild; c is not null; c = c.NextSibling)
                {
                    if (c.Name == "AttributeTypeInfo")
                    {
                        attrName = BindingAccess.ReadImmediateChildFields(c).GetValueOrDefault("Name");
                    }
                    else if (c.Name == "AttributeValues")
                    {
                        rating = BindingAccess.ReadImmediateChildFields(c).GetValueOrDefault("PropertyValue");
                    }
                }

                if (!string.IsNullOrWhiteSpace(attrName) && !string.IsNullOrWhiteSpace(rating) && !attrs.ContainsKey(attrName))
                {
                    attrs[attrName] = ParseAttributeValue(attrName, rating);
                }
            }
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return new PlayerSnapshot
        {
            PlayerId = id,
            Name = name,
            Age = age,
            Position = pos,
            Attributes = attrs
        };
    }

    private static AttributeValue ParseAttributeValue(string name, string raw)
    {
        var trimmed = raw.Trim();
        if (int.TryParse(trimmed, out var exact))
        {
            return new AttributeValue { Name = name, Exact = exact };
        }

        var range = Regex.Match(trimmed, @"^(\d+)\s*[-–]\s*(\d+)$");
        if (range.Success &&
            int.TryParse(range.Groups[1].Value, out var min) &&
            int.TryParse(range.Groups[2].Value, out var max))
        {
            return new AttributeValue { Name = name, Min = min, Max = max };
        }

        return new AttributeValue { Name = name, TextDescription = trimmed };
    }

    private static StaffOverviewSnapshot ReadStaff(ref bool newlyBound)
    {
        var currentStaff = new List<StaffMemberSnapshot>();
        var coverage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var feedbackParts = new List<string>();

        // 1. Read club staff roster from Human.Team.StaffAllList
        var staffCtx = new Dictionary<string, string>
        {
            ["team"] = "Human.Team",
            ["human"] = "Human"
        };

        var staffRows = BindingAccess.TryPullList(
            "Human.Team.StaffAllList",
            $"fm27ai.g{_pullGen}.staff",
            new[]
            {
                "UniqueId",
                "Name",
                "Age",
                "JobString",
                "FullContract.ContractType.DisplayValue",
                "FullContract.Wage.DisplayValue",
                "FullContract.EndDateDescription"
            },
            ref newlyBound,
            contextFromPaths: staffCtx,
            maxItems: 40);

        foreach (var r in staffRows)
        {
            if (!r.TryGetValue("Name", out var name) || string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var job = r.GetValueOrDefault("JobString", string.Empty);
            currentStaff.Add(new StaffMemberSnapshot
            {
                StaffId = ParseInt(r.GetValueOrDefault("UniqueId")),
                Name = name,
                Role = job,
                Department = ClassifyDepartment(job),
                IsCurrentClubStaff = true,
                WageText = r.GetValueOrDefault("FullContract.Wage.DisplayValue")
                           ?? r.GetValueOrDefault("FullContract.ContractType.DisplayValue")
            });
        }

        // 2. Read Staff subgroup counts & gaps (Coaching / Recruitment / Medical)
        var groups = new[]
        {
            ("Coaching", "StaffCoachingSubGroup"),
            ("Recruitment", "StaffRecruitmentSubGroup"),
            ("Medical", "StaffMedicalSubGroup")
        };

        foreach (var (label, groupPath) in groups)
        {
            var feedback = BindingAccess.TryReadOrBindString($"Human.Team.{groupPath}.StaffSubGroupCountFeedbackString", ref newlyBound);
            if (!string.IsNullOrWhiteSpace(feedback))
            {
                feedbackParts.Add($"{label}: {feedback}");
            }

            var jobs = BindingAccess.TryPullList(
                $"Human.Team.{groupPath}.StaffSubGroupJobsData",
                $"fm27ai.g{_pullGen}.staffgrp.{label.ToLowerInvariant()}",
                new[] { "JobString", "Count", "MaxValue" },
                ref newlyBound,
                maxItems: 12);

            foreach (var j in jobs)
            {
                var roleName = j.GetValueOrDefault("JobString");
                if (string.IsNullOrWhiteSpace(roleName))
                {
                    continue;
                }

                var count = j.GetValueOrDefault("Count", "0");
                var max = j.GetValueOrDefault("MaxValue", "?");
                coverage[$"{label}/{roleName}"] = $"{count}/{max}";
            }
        }

        // 3. Also read CoachAssignments if user is viewing the Coaching page
        foreach (var (_, node) in BindingAccess.WalkTree(45000))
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

        var candidateStaff = ReadVisibleRecruitmentStaff(currentStaff, ref newlyBound);

        return new StaffOverviewSnapshot
        {
            CurrentStaff = currentStaff,
            CandidateStaff = candidateStaff,
            CategoryCoverage = coverage,
            StaffBudgetSummary = feedbackParts.Count > 0 ? string.Join(" | ", feedbackParts) : null
        };
    }

    private static List<StaffMemberSnapshot> ReadVisibleRecruitmentStaff(
        List<StaffMemberSnapshot> currentStaff,
        ref bool newlyBound)
    {
        var results = new List<StaffMemberSnapshot>();
        var visibleTexts = CollectVisibleGameTextElements();
        if (visibleTexts.Count == 0)
        {
            return results;
        }

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, node) in BindingAccess.WalkTree(50000))
        {
            if (results.Count >= 25)
            {
                break;
            }

            if (!IsRecruitmentTableRowPath(path, "nonplayertable"))
            {
                continue;
            }

            var itemPath = path.TrimStart('.');
            var name = BindingAccess.TryReadString($"{itemPath}.binding.Name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var matchedEl = FindMatchingVisibleTextElement(visibleTexts, name);
            if (matchedEl is null)
            {
                continue;
            }

            if (currentStaff.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) || !seenNames.Add(name))
            {
                continue;
            }

            var id = ParseInt(BindingAccess.TryReadOrBindString($"{itemPath}.binding.UniqueId", ref newlyBound));
            if (id <= 0)
            {
                id = FindDescendantPositiveInt(node, "UniqueId", 80);
            }

            var job = FindDescendantString(node, "JobString", 100) ?? string.Empty;
            var wage = FindDescendantString(node, "WeeklyWage", 80)
                       ?? FindDescendantString(node, "Wage", 80);

            // Collect rendered cells aligned on the same visual row (works across FM27 MultiColumnListView columns)
            // preserving word descriptions like 极差/合格/良好 in word-granularity mode.
            var renderedRow = ExtractRowTextsFromSameLine(visibleTexts, matchedEl);
            var attrs = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase);
            var cellIdx = 1;
            foreach (var cell in renderedRow)
            {
                if (string.IsNullOrWhiteSpace(cell) ||
                    MatchesPossiblyEllipsizedName(cell, name) ||
                    (!string.IsNullOrWhiteSpace(job) && MatchesPossiblyEllipsizedName(cell, job)))
                {
                    continue;
                }

                if (cellIdx > 10)
                {
                    break;
                }

                var colKey = $"可见项{cellIdx++}";
                attrs[colKey] = ParseAttributeValue(colKey, cell);
            }

            results.Add(new StaffMemberSnapshot
            {
                StaffId = id,
                Name = name,
                Role = job,
                Department = ClassifyDepartment(job),
                IsCurrentClubStaff = false,
                WageText = string.IsNullOrWhiteSpace(wage) ? null : wage,
                Attributes = attrs
            });
        }

        return results;
    }

    private static bool IsRecruitmentTableRowPath(string path, string tableToken)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            path.IndexOf($".{tableToken}", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        var marker = ".Items.";
        var idx = path.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return false;
        }

        var tail = path[(idx + marker.Length)..];
        return tail.Length > 0 && tail.IndexOf('.') < 0;
    }

    private static List<(string Text, VisualElement Element)> CollectVisibleGameTextElements()
    {
        var items = new List<(string Text, VisualElement Element)>();
        try
        {
            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (doc?.rootVisualElement is null || !doc.gameObject.activeInHierarchy)
                {
                    continue;
                }

                var stack = new Stack<VisualElement>();
                stack.Push(doc.rootVisualElement);
                var visited = 0;
                while (stack.Count > 0 && visited++ < 35000)
                {
                    var el = stack.Pop();
                    if (el is null || el.name == "fm27ai-overlay-root" || !el.visible ||
                        el.resolvedStyle.display == DisplayStyle.None)
                    {
                        continue;
                    }

                    var te = el.TryCast<TextElement>();
                    if (te is not null && !string.IsNullOrWhiteSpace(te.text) &&
                        te.worldBound.width > 0f && te.worldBound.height > 0f)
                    {
                        var cleaned = BindingAccess.CleanRichText(te.text).Trim();
                        if (cleaned.Length >= 2)
                        {
                            items.Add((cleaned, te));
                        }
                    }

                    for (var i = el.childCount - 1; i >= 0; i--)
                    {
                        stack.Push(el[i]);
                    }
                }
            }
        }
        catch
        {
        }

        return items;
    }

    private static VisualElement? FindMatchingVisibleTextElement(
        List<(string Text, VisualElement Element)> visibleTexts,
        string fullName)
    {
        foreach (var (text, el) in visibleTexts)
        {
            if (MatchesPossiblyEllipsizedName(text, fullName))
            {
                return el;
            }
        }

        return null;
    }

    private static bool MatchesPossiblyEllipsizedName(string rendered, string full)
    {
        if (string.Equals(rendered, full, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (rendered.EndsWith("...", StringComparison.Ordinal) || rendered.EndsWith("…", StringComparison.Ordinal))
        {
            var prefix = rendered.TrimEnd('.', '…').Trim();
            if (prefix.Length >= 2 && full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> ExtractRowTextsFromSameLine(
        List<(string Text, VisualElement Element)> visibleTexts,
        VisualElement anchor)
    {
        try
        {
            var anchorY = anchor.worldBound.center.y;
            return visibleTexts
                .Where(item => Math.Abs(item.Element.worldBound.center.y - anchorY) <= 8f)
                .OrderBy(item => item.Element.worldBound.x)
                .Select(item => item.Text)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static int FindDescendantPositiveInt(IReadOnlyNode root, string targetName, int maxNodes)
    {
        var raw = FindDescendantString(root, targetName, maxNodes);
        return int.TryParse(raw, out var value) && value > 0 ? value : 0;
    }

    private static string? FindDescendantString(IReadOnlyNode root, string targetName, int maxNodes)
    {
        var queue = new Queue<IReadOnlyNode>();
        queue.Enqueue(root);
        var seen = 0;
        while (queue.Count > 0 && seen++ < maxNodes)
        {
            var cur = queue.Dequeue();
            if (string.Equals(cur.Name, targetName, StringComparison.OrdinalIgnoreCase) &&
                cur.Value is { IsNull: false } val)
            {
                var text = BindingAccess.FormatTypedValue(val);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }

            for (var c = cur.FirstChild; c is not null; c = c.NextSibling)
            {
                queue.Enqueue(c);
            }
        }

        return null;
    }

    private static string ClassifyDepartment(string job)
    {
        if (string.IsNullOrWhiteSpace(job)) return "Coaching";
        var lower = job.ToLowerInvariant();
        if (lower.Contains("scout") || lower.Contains("recruit") || lower.Contains("球探") || lower.Contains("引援") || lower.Contains("总监"))
            return "Scouting";
        if (lower.Contains("physio") || lower.Contains("doctor") || lower.Contains("sport") || lower.Contains("医疗") || lower.Contains("队医") || lower.Contains("理疗"))
            return "Medical";
        if (lower.Contains("analyst") || lower.Contains("分析"))
            return "Analysis";
        return "Coaching";
    }

    private static string? FormatMoneyIfNumeric(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return long.TryParse(raw, out var n) ? n.ToString("N0") : raw;
    }

    private static string DetectActiveScreen(bool duringMatch, string flowState, TacticSnapshot tactic)
    {
        if (duringMatch)
        {
            return "MatchDay";
        }

        if (string.IsNullOrWhiteSpace(flowState))
        {
            return "MainMenu";
        }

        if (!string.IsNullOrWhiteSpace(tactic.InPossessionFormation) || tactic.Starters.Count > 0)
        {
            return "Tactics";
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
