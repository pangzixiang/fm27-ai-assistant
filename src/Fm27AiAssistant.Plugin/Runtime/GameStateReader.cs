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
        var saveIdentity = ReadSaveIdentity(flowState, currentDate, ref newlyBound);

        if (!string.Equals(_lastSaveBranchKey, saveIdentity.SaveBranchKey, StringComparison.Ordinal))
        {
            _lastSaveBranchKey = saveIdentity.SaveBranchKey;
            _pullGen++;
            BindingAccess.ResetBoundTracking();
        }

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

    private static SaveIdentity ReadSaveIdentity(string flowState, string currentDate, ref bool newlyBound)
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

    private static (List<PlayerSnapshot> Squad, List<IndividualTrainingRecord> IndividualPlans) ReadSquadAndIndividualTraining(ref bool newlyBound)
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
            "Age",
            "PositionCombinedString",
            "PositionCombined",
            "IsInjured",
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
                Age = age,
                Position = pos,
                Condition = rawCondition is >= 0 ? rawCondition : null,
                Sharpness = rawSharpness is >= 0 ? rawSharpness : null,
                Morale = fields.GetValueOrDefault("MoraleString"),
                IsInjured = isInjured,
                EligibilityNote = isInjured && !string.IsNullOrWhiteSpace(injuryDesc) ? injuryDesc : null,
                BestRole = fields.GetValueOrDefault("BestRole"),
                AverageRating = TryParseDouble(fields.GetValueOrDefault("AverageRating")),
                ContractExpiry = fields.GetValueOrDefault("FullContract.EndDateDescription"),
                WageText = fields.GetValueOrDefault("FullContract.Wage.DisplayValue"),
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
                    AdditionalFocus = trainFocus
                });
            }
        }

        // Also enrich from on-screen PersonReference nodes when Squad/PlayerCard screens are open.
        if (players.Count == 0)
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

        // Pull upcoming fixtures via Team.FixtureList to detect double-gameweeks from any screen.
        var fixRoot = $"fm27ai.g{_pullGen}.fix";
        var fixCtxPaths = new Dictionary<string, string> { ["team"] = "Human.Team" };
        var fixCtxInts = new Dictionary<string, int>
        {
            ["previousamount"] = 2,
            ["futureamount"] = 7,
            ["fixturepadding"] = 0,
            ["yearindex"] = 0
        };

        var fixtures = BindingAccess.TryPullList(
            $"{fixRoot}.team.FixtureList",
            $"{fixRoot}.items",
            new[] { "FixtureDate", "HasResult", "HomeTeam.Name", "AwayTeam.Name", "Competition.Name" },
            ref newlyBound,
            contextFromPaths: fixCtxPaths,
            contextInts: fixCtxInts,
            maxItems: 12);

        System.DateTime.TryParse(currentDate, out var curDt);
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

            if (parsed is not null && curDt != default)
            {
                var diffDays = (parsed.Value.Day - curDt).TotalDays;
                if (diffDays is >= 0 and <= 7)
                {
                    matchesThisWeek++;
                    upcomingSlots.Add(new TrainingSessionSlot
                    {
                        DayOfWeek = parsed.Value.Day.DayOfWeek.ToString(),
                        Date = fxDateStr,
                        SlotIndex = 0,
                        SessionName = $"比赛：{h} vs {a}" + (string.IsNullOrWhiteSpace(comp) ? string.Empty : $" ({comp})"),
                        IsMatchSlot = true,
                        IsLocked = true
                    });
                }
            }
        }

        if (matchesThisWeek == 0 && int.TryParse(daysUntil, out var nextDays) && nextDays is >= 0 and <= 7)
        {
            matchesThisWeek = 1;
        }

        return (nextOpponent, matchesThisWeek, upcomingSlots);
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

        var events = new List<MatchEventEntry>();
        foreach (var (sidePath, teamName) in new[] { ($"{at}.HomeEventInfos", home), ($"{at}.AwayEventInfos", away) })
        {
            var tag = sidePath.Contains("Home") ? "home" : "away";
            var rows = BindingAccess.TryPullList(
                sidePath,
                $"fm27ai.g{_pullGen}.lastmatch.{tag}",
                new[] { "EventType", "TimeString", "Player.Name" },
                ref newlyBound,
                maxItems: 20);

            foreach (var r in rows)
            {
                var evtType = r.GetValueOrDefault("EventType", string.Empty);
                var timeText = r.GetValueOrDefault("TimeString", string.Empty);
                var scorer = r.GetValueOrDefault("Player.Name", string.Empty);
                var kind = evtType switch
                {
                    "0" or "1" or "2" => "Goal",
                    _ => "Event"
                };
                if (!string.IsNullOrWhiteSpace(scorer) || !string.IsNullOrWhiteSpace(timeText))
                {
                    events.Add(new MatchEventEntry
                    {
                        Minute = ParseMinute(timeText),
                        EventType = kind,
                        Team = teamName,
                        Summary = $"{scorer} {timeText}".Trim()
                    });
                }
            }
        }

        var opponent = string.Equals(home, save.ClubName, StringComparison.OrdinalIgnoreCase) ? away : home;
        return new PostMatchReportSnapshot
        {
            MatchId = $"{home}_vs_{away}_{_lastKnownDate}",
            MatchDate = _lastKnownDate,
            OpponentName = opponent,
            FinalScore = $"{home} {homeScore}-{awayScore} {away}".Trim(),
            DataHubSummary = stats,
            Events = events.OrderBy(e => e.Minute).ToList()
        };
    }

    private static MatchSnapshot ReadMatch(List<PlayerSnapshot> squad, TacticSnapshot tactic, ref bool newlyBound)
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

        foreach (var (path, node) in BindingAccess.WalkTree(50000))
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

        var (availableTweaks, activeTweaks, pendingTweaks) = ReadMatchTweaks(matchTacticPath, ref newlyBound);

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
        var dummy = false;
        return ReadMatchTweaks(matchTacticPath, ref dummy);
    }

    internal static (List<MatchTweakOption> Available, List<string> Active, List<PendingTweakOperation> Pending) ReadMatchTweaks(string? matchTacticPath, ref bool newlyBound)
    {
        var available = new List<MatchTweakOption>();
        var active = new List<string>();
        var pending = new List<PendingTweakOperation>();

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

            // Active tweaks (pulled as reference list per FM27 27.1 + DynamicReference fallback)
            var activePath = $"{matchTacticPath}.TacticActiveTweaks";
            var pulledActive = BindingAccess.TryPullList(
                activePath,
                $"fm27ai.g{_pullGen}.activetweaks",
                new[] { "TacticTweakID" },
                ref newlyBound,
                maxItems: 24);

            foreach (var row in pulledActive)
            {
                if (row.TryGetValue("TacticTweakID", out var id) && !string.IsNullOrWhiteSpace(id))
                {
                    active.Add(id);
                }
            }

            if (active.Count == 0)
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
                                active.Add(id);
                            }
                        }
                    }
                    catch { }
                }
            }
        }

        return (available, active.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), pending);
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

    private static TacticSnapshot ReadGlobalTeamTactic(ref bool newlyBound)
    {
        var screenRoleHints = HarvestRoleNamesFromUiAndBindings();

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

        return new TacticSnapshot
        {
            ActiveSlot = int.TryParse(currentSlotRaw, out var slotNum) ? slotNum : 1,
            TacticName = string.IsNullOrWhiteSpace(tacticName) ? "当前战术" : tacticName,
            TacticalStyle = style,
            Mentality = mentality,
            InPossessionFormation = ipFormation,
            OutOfPossessionFormation = oopFormation,
            OverallEffectiveness = overallEff,
            AvailableSlots = availableSlots,
            Starters = starters,
            Bench = bench
        };
    }

    private static string DecodePositionMask(string rawMask)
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

    private static (string? RoleBit, string? Label) ExtractRoleBitAndLabel(SI.Core.TypedValue? choice)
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
        if (RoleNameCache.TryGetValue(rawRole, out var cachedAny)) return cachedAny;
        if (screenHints.TryGetValue(phaseKey, out var hintPhase)) return hintPhase;
        if (screenHints.TryGetValue($"slot:{slotIndex}:{(isOop ? "oop" : "ip")}", out var hintSlot)) return hintSlot;
        if (screenHints.TryGetValue(rawRole, out var hintAny)) return hintAny;
        return rawRole;
    }

    private static string FormatRoleCodeName(string entry)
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
        var schedule = new List<TrainingSessionSlot>();

        foreach (var (_, node) in BindingAccess.WalkTree(45000))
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

        if (schedule.Count == 0 && upcomingMatchSlots.Count > 0)
        {
            schedule.AddRange(upcomingMatchSlots);
        }

        var matchCount = Math.Max(matchesThisWeek, schedule.Count(s => s.IsMatchSlot));
        return new TrainingSnapshot
        {
            WeekLabel = string.IsNullOrWhiteSpace(_lastKnownDate) ? "本周训练" : $"{_lastKnownDate} 所在周",
            MatchesThisWeek = matchCount,
            WeeklySchedule = schedule.Take(21).ToList(),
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

        return new ScoutingOverviewSnapshot
        {
            TransferBudgetText = FormatMoneyIfNumeric(transferBudget),
            WageBudgetRemainingText = FormatMoneyIfNumeric(wageRemaining),
            ScoutingBudgetText = FormatMoneyIfNumeric(scoutingBudget),
            RegistrationRules = rules.Take(12).ToList(),
            Candidates = candidates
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

        return new StaffOverviewSnapshot
        {
            CurrentStaff = currentStaff,
            CategoryCoverage = coverage,
            StaffBudgetSummary = feedbackParts.Count > 0 ? string.Join(" | ", feedbackParts) : null
        };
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
