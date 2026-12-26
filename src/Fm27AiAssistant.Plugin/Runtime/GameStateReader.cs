using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Memory;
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
    private static readonly MatchBench SubstituteHistory = new();
    private static int _pullGen;
    internal static int PullGen => _pullGen;
    internal static bool IsEnglishGame => SafeLanguage().StartsWith("en", StringComparison.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> RoleNameCache = new(StringComparer.OrdinalIgnoreCase);
    private static string? _roleLanguage;
    private static readonly Dictionary<string, string> MatchFieldPaths = new(StringComparer.OrdinalIgnoreCase);
    private static string? _lastSavePreferencePath;
    private static DateTime _lastSavePreferenceWritten;
    private static string? _lastSavePreferenceValue;
    private static string _unsavedSession = Guid.NewGuid().ToString("N");
    internal static bool IgeReadsEnabled { get; set; } = true;
    private static readonly OmniscientProfileCache OmniscientCache = new(TimeSpan.FromMinutes(10));

    internal static void ClearOmniscientCache() => OmniscientCache.Clear();
    private static readonly Dictionary<int, string> RecruitmentNames = new();
    private static readonly Dictionary<int, string> SquadRowPaths = new();
    private static readonly Dictionary<int, int> SquadPlayerIdsByNativeIndex = new();
    private static List<PlayerSnapshot> _cachedSquad = new();

    internal static int? TryGetSquadPlayerId(FM.UI.PersonReference person) =>
        SquadPlayerIdsByNativeIndex.TryGetValue(person.Index, out var id) ? id : null;

    internal static List<PlayerSnapshot> ReadSquadListOnMainThread()
    {
        var newlyBound = false;
        var (squad, _) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false);
        if (squad.Count > 0) _cachedSquad = squad;
        return squad;
    }

    internal static List<PlayerSnapshot> ReadDevelopmentSquadOnMainThread(string squad, out bool newlyBound)
    {
        newlyBound = false;
        var players = new List<PlayerSnapshot>();
        var ids = new HashSet<int>();
        string[] teams = squad switch
        {
            "reserves" => ["ReservesTeam"],
            "youth" => ["YouthTeam", "HighestLevelYouthTeam", "SecondHighestLevelYouthTeam"],
            _ => []
        };
        // Team references are populated lazily after a save loads. Bind the parent
        // before asking for its list so the first read does not cache an empty path.
        _ = BindingAccess.TryGetOrBindValue("Human.Club.Teams", ref newlyBound);
        var reserves = squad == "youth" ? BindingAccess.TryGetOrBindValue("Human.Club.ReservesTeam", ref newlyBound)
            ?.Get()?.TryCast<FM.UI.DatabaseRecordReference>() : null;
        foreach (var team in teams)
        {
            var teamPath = $"Human.Club.{team}";
            if (BindingAccess.TryGetOrBindValue(teamPath, ref newlyBound) is null)
            {
                if (BindingAccess.TryBindPath(teamPath)) newlyBound = true;
                continue;
            }
            if (reserves is not null && BindingAccess.TryGetValue(teamPath)?.Get()?.TryCast<FM.UI.DatabaseRecordReference>()
                ?.CombinedIndexAndType == reserves.CombinedIndexAndType) continue;
            var listPath = $"{teamPath}.Players";
            if (BindingAccess.TryGetValue(listPath) is null && BindingAccess.TryBindPath(listPath))
                newlyBound = true;
            var rows = BindingAccess.TryPullList(listPath, $"fm27ai.g{_pullGen}.development.{team}",
                ["Name", "UniqueId", "Age", "PositionCombinedString", "IsInjured", "FullContract.EndDate",
                 "LoanClub.Name", "PerceivedPotentialAbility", "Personality", "BestRole", "BestOOPRole",
                 "Condition", "Sharpness", "Fatigue", "OverallInjuryRisk", "AverageRating",
                 "FullContract.Wage.DisplayValue", "FullContract.AgreedPlayingTime.DisplayValue"],
                ref newlyBound, contextFromPaths: new Dictionary<string, string>
                {
                    ["team"] = teamPath, ["human"] = "Human", ["Judge"] = "Human"
                }, maxItems: int.MaxValue);
            foreach (var row in rows)
            {
                var id = ParseInt(row.GetValueOrDefault("UniqueId"));
                var name = row.GetValueOrDefault("Name");
                if (id <= 0 || string.IsNullOrWhiteSpace(name) || !ids.Add(id)) continue;
                SquadRowPaths[id] = row["_row"];
                var loan = row.GetValueOrDefault("LoanClub.Name");
                if (string.IsNullOrWhiteSpace(loan) || loan == "-" || loan.Equals("None", StringComparison.OrdinalIgnoreCase)) loan = null;
                var potential = TryParseInt(row.GetValueOrDefault("PerceivedPotentialAbility"));
                int? ReadMetric(string field) => TryParseInt(row.GetValueOrDefault(field)) is int n && n >= 0 ? n : null;
                var expiry = ReadPackedIsoDate(row.GetValueOrDefault("FullContract.EndDate"));
                players.Add(new PlayerSnapshot
                {
                    PlayerId = id, Name = name, Age = ParseInt(row.GetValueOrDefault("Age")),
                    Position = row.GetValueOrDefault("PositionCombinedString") ?? string.Empty,
                    SquadMembership = squad, IsYouthProspect = squad == "youth",
                    Condition = ReadMetric("Condition"), Sharpness = ReadMetric("Sharpness"),
                    Fatigue = ReadMetric("Fatigue"), OverallInjuryRisk = ReadMetric("OverallInjuryRisk"),
                    IsOnLoan = loan is not null, LoanClub = loan,
                    BestRole = row.GetValueOrDefault("BestRole"), BestOopRole = row.GetValueOrDefault("BestOOPRole"),
                    PerceivedPotential = potential is > 0 and <= 200 ? potential : null,
                    Personality = row.GetValueOrDefault("Personality"),
                    WageText = row.GetValueOrDefault("FullContract.Wage.DisplayValue"),
                    AgreedPlayingTime = row.GetValueOrDefault("FullContract.AgreedPlayingTime.DisplayValue"),
                    AverageRating = TryParseDouble(row.GetValueOrDefault("AverageRating")),
                    IsInjured = string.Equals(row.GetValueOrDefault("IsInjured"), "True", StringComparison.OrdinalIgnoreCase),
                    ContractExpiry = expiry is not null && expiry.StartsWith("1900-", StringComparison.Ordinal) ? null : expiry
                });
            }
        }
        return players;
    }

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
            ActiveScreen = DetectActiveScreen(duringMatch, flow),
            CanApplyWrites = save.IsLoaded && !IsTrue("game.GameProcessing") && !IsTrue("game.GameSaving"),
            Tactic = tactic with
            {
                NeedsSetPieceSetup = save.IsLoaded && !duringMatch &&
                    (GameFlowRules.IsSetPieceGroupingActive(flow, BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping")) ||
                     GameActionExecutor.IsSetPieceCreatorVisible())
            },
            NextOpponent = string.IsNullOrWhiteSpace(next) ? null : new OpponentIntelSnapshot { OpponentName = next },
            Match = duringMatch ? ReadLightMatch(date, ref bound) : new MatchSnapshot()
        };
    }

    // Called every quarter second. Outside a match only an armed kickoff needs save identity.
    internal static GameSnapshot? ReadMatchWatcherState(bool trackKickoff)
    {
        var matchFlag = BindingAccess.TryReadString("game.IsDuringMatch");
        var duringMatch = string.Equals(matchFlag, "True", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(matchFlag, "False", StringComparison.OrdinalIgnoreCase)) SubstituteHistory.Reset();
        if (!duringMatch && !trackKickoff) return null;

        var bound = false;
        var flow = BindingAccess.TryReadString("continue.State") ?? string.Empty;
        var save = ReadSaveIdentity(flow, ref bound);
        UpdateBranch(save);
        return new GameSnapshot
        {
            Save = save,
            Match = duringMatch && save.IsLoaded ? ReadLightMatch(ReadCurrentDate(flow), ref bound) : new MatchSnapshot()
        };
    }

    private static MatchSnapshot ReadLightMatch(string date, ref bool newlyBound)
    {
        if (ReadMatchField("MatchTime") is null || ReadMatchField("MatchHomeScore") is null)
            WarmMatchFieldPaths();

        var (fixtureHome, fixtureAway) = ReadFixtureTeams(ref newlyBound);
        var home = ReadMatchField("HomeTeamName") ?? fixtureHome;
        var away = ReadMatchField("AwayTeamName") ?? fixtureAway;
        var homeScore = TryParseInt(ReadMatchField("MatchHomeScore"));
        var awayScore = TryParseInt(ReadMatchField("MatchAwayScore"));
        var nativeUi = GameMatchPlayback.GetActiveUi();
        var period = ReadMatchPeriod(nativeUi);
        var isPlaying = GameMatchPlayback.TryReadIsPlaying(nativeUi)
            ?? string.Equals(ReadMatchField("IsPlaying"), "True", StringComparison.OrdinalIgnoreCase);
        if (isPlaying) SubstituteHistory.EndPause();
        var matchTimeRaw = ReadMatchField("MatchTime");
        var minute = !string.IsNullOrWhiteSpace(matchTimeRaw)
            ? ParseMinute(matchTimeRaw)
            : GameMatchPlayback.TryReadCurrentMinute(nativeUi) ?? 0;
        return new MatchSnapshot
        {
            IsDuringMatch = true,
            MatchId = homeScore.HasValue && awayScore.HasValue ? BuildMatchId(home, away, date) : string.Empty,
            Period = string.IsNullOrEmpty(period) ? ReadMatchField("MatchStatePeriod") ?? string.Empty : period,
            HomeTeam = home,
            AwayTeam = away,
            HomeScore = homeScore.GetValueOrDefault(),
            AwayScore = awayScore.GetValueOrDefault(),
            Minute = minute,
            HumanIsHome = !string.Equals(ReadMatchField("IsHomeTeamHuman"), "False", StringComparison.OrdinalIgnoreCase),
            IsPlaying = isPlaying,
            IsPaused = !isPlaying,
            ActiveMatchScreen = ReadMatchScreen(nativeUi),
            DugoutHint = FormatDugoutHint(
                ReadMatchField("MatchDugoutSelectedEventType"),
                ReadMatchField("MatchDugoutSelectedEventTweakId"),
                ReadMatchField("MatchDugoutSelectedEventTweakAction"),
                ReadMatchField("AnalysisFeedbackMinute"))
        };
    }

    private static void WarmMatchFieldPaths()
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal)
        {
            "HomeTeamName", "AwayTeamName", "MatchHomeScore", "MatchAwayScore",
            "MatchTime", "MatchStatePeriod", "IsHomeTeamHuman", "IsPlaying",
            "AnalysisFeedbackMinute", "MatchDugoutSelectedEventType",
            "MatchDugoutSelectedEventTweakId", "MatchDugoutSelectedEventTweakAction"
        };
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, node) in BindingAccess.WalkTree(50000))
        {
            var name = node.Name;
            if (string.IsNullOrEmpty(name) || !wanted.Contains(name) || found.Contains(name))
                continue;
            if (node.Value is not { IsNull: false } val)
                continue;
            var txt = BindingAccess.FormatTypedValue(val);
            if (!string.IsNullOrWhiteSpace(txt))
            {
                MatchFieldPaths[name] = path.TrimStart('.');
                found.Add(name);
                if (found.Count == wanted.Count)
                    break;
            }
        }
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
        var alerts = ReadGlobalAlerts(ref newlyBound);
        var screenContext = ReadScreenContext(ref newlyBound);
        if (header.Match.IsDuringMatch)
        {
            var tactic = ReadGlobalTeamTactic(ref newlyBound, readScreenRoleHints: false);
            var (players, _) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false);
            var match = ReadMatch(players, tactic, ref newlyBound);
            return header with
            {
                Match = match,
                Tactic = TacticSlotRules.WithActiveSlot(tactic, match.ActiveTacticSlot),
                Alerts = alerts,
                ScreenContext = screenContext
            };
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
        var (squad, _) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false);
        var submitting = string.Equals(header.ContinueFlowState, "SubmitTeam", StringComparison.Ordinal);
        return header with
        {
            NextOpponent = opponent,
            Training = training,
            LastMatchReport = ReadLastMatchReport(header.Save, ref newlyBound),
            Tactic = submitting ? ReadGlobalTeamTactic(ref newlyBound, readScreenRoleHints: false) : header.Tactic,
            Squad = squad,
            Alerts = alerts,
            ScreenContext = screenContext
        };
    }

    public static GameSnapshot CaptureLineupSnapshotOnMainThread(int playerId, int slotIndex, out bool newlyBound)
    {
        newlyBound = false;
        var header = CaptureLightHeaderOnMainThread();
        if (!header.Save.IsLoaded || header.Match.IsDuringMatch) return header;
        if (slotIndex is < 0 or >= PreMatchSelection.SlotCount) return CaptureOnMainThread(out newlyBound);

        var player = ReadBoundLineupPlayer(playerId, ref newlyBound);
        if (player is null)
        {
            var (squad, _) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false, lineupOnly: true);
            player = squad.FirstOrDefault(p => p.PlayerId == playerId);
        }
        if (player is null) return CaptureOnMainThread(out newlyBound);

        var slotPath = BindLineupSlot(slotIndex, ref newlyBound);
        var playerPath = slotPath + ".PlayerFromTeamSelectionIndex";
        var currentName = BindingAccess.TryReadOrBindString(playerPath + ".Name", ref newlyBound);
        var currentId = TryParseInt(BindingAccess.TryReadOrBindString(playerPath + ".UniqueId", ref newlyBound));
        if (currentId is > 0 && string.IsNullOrWhiteSpace(currentName))
            return CaptureOnMainThread(out newlyBound);
        var selectedSlot = new TacticSlotSnapshot { SlotIndex = slotIndex, PlayerName = currentName, PlayerId = currentId };
        return header with
        {
            Tactic = header.Tactic with { Starters = slotIndex < 11 ? [selectedSlot] : [], Bench = slotIndex >= 11 ? [selectedSlot] : [] },
            Squad = [player]
        };
    }

    private static PlayerSnapshot? ReadBoundLineupPlayer(int playerId, ref bool newlyBound)
    {
        var path = VerifiedSquadPersonPath(playerId, ref newlyBound);
        if (path is null) return null;
        var name = BindingAccess.TryReadOrBindString(path + ".Name", ref newlyBound);
        var injured = BindingAccess.TryReadOrBindString(path + ".IsInjured", ref newlyBound);
        var suspended = BindingAccess.TryReadOrBindString(path + ".IsSuspended", ref newlyBound);
        var ineligible = BindingAccess.TryReadOrBindString(path + ".IsIneligible", ref newlyBound);
        var injury = BindingAccess.TryReadOrBindString(path + ".InjuryDescription", ref newlyBound);
        if (string.IsNullOrWhiteSpace(name) || injured is null && suspended is null && ineligible is null)
            return null;
        return new PlayerSnapshot
        {
            PlayerId = playerId, Name = name,
            Position = BindingAccess.TryReadOrBindString(path + ".PositionCombinedString", ref newlyBound) ?? "",
            IsInjured = string.Equals(injured, "True", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(injury),
            IsSuspended = string.Equals(suspended, "True", StringComparison.OrdinalIgnoreCase),
            IsIneligible = string.Equals(ineligible, "True", StringComparison.OrdinalIgnoreCase),
            InjuryDescription = injury,
            EligibilityNote = injury
        };
    }

    public static PlayerSnapshot? QueryPlayerDetailOnMainThread(string query, out bool newlyBound)
    {
        newlyBound = false;
        if (!CaptureLightHeaderOnMainThread().Save.IsLoaded) return null;
        var (squad, training) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false);
        var card = TryReadOpenPlayerCard(ref newlyBound);
        var numeric = int.TryParse(query, out var id);
        bool Matches(PlayerSnapshot player) => numeric ? player.PlayerId == id :
            player.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(player.EnglishName, query, StringComparison.OrdinalIgnoreCase);
        var matches = squad.Where(Matches).Take(2).ToArray();
        if (matches.Length > 1) return null;
        var found = matches.FirstOrDefault();
        if (found is null)
        {
            if (card is { PlayerId: > 0 } && Matches(card))
                return EnrichWithOmniscientProfile(card, ref newlyBound);
            if (numeric && id > 0 && SquadRowPaths.TryGetValue(id, out var youthPath)
                && youthPath.StartsWith($"fm27ai.g{_pullGen}.development.", StringComparison.Ordinal)
                && ParseInt(BindingAccess.TryReadOrBindString($"{youthPath}.UniqueId", ref newlyBound)) == id
                && BindingAccess.TryReadOrBindString($"{youthPath}.Name", ref newlyBound) is { Length: > 0 } youthName)
            {
                return EnrichWithOmniscientProfile(new PlayerSnapshot
                {
                    PlayerId = id, Name = youthName, Source = "development", ProfileOpened = false,
                    Position = BindingAccess.TryReadOrBindString($"{youthPath}.PositionCombinedString", ref newlyBound) ?? "",
                    Age = ParseInt(BindingAccess.TryReadOrBindString($"{youthPath}.Age", ref newlyBound)),
                    ContractExpiry = ReadPackedIsoDate(BindingAccess.TryReadOrBindString($"{youthPath}.FullContract.EndDate", ref newlyBound))
                }, ref newlyBound);
            }
            var candidateId = numeric ? id : RecruitmentNames
                .Where(pair => SamePlayerName(pair.Value, query)).Select(pair => pair.Key).Take(2).ToArray() switch
                {
                    [var unique] => unique,
                    _ => 0
                };
            if (candidateId > 0 && RecruitmentNames.ContainsKey(candidateId))
            {
                var pinned = $"{SearchScope}.verified.{candidateId}";
                if (ParseInt(BindingAccess.TryReadOrBindString($"{pinned}.UniqueId", ref newlyBound)) == candidateId &&
                    NativeClubAndTransfers.ReadMarketPlayer(pinned, ref newlyBound) is { } row &&
                    (numeric || SamePlayerName(row.Name, query)))
                {
                    SquadRowPaths[candidateId] = pinned;
                    return EnrichWithOmniscientProfile(new PlayerSnapshot
                    {
                        PlayerId = candidateId, Name = row.Name, Age = row.Age, Position = row.Position,
                        ContractExpiry = row.ContractExpiry, WageText = row.WageText, ScoutGrade = row.ScoutGrade,
                        TransferValueRange = row.ValueText, Source = "recruitment_row", ProfileOpened = false
                    }, ref newlyBound);
                }
            }
            var visibleMatches = ReadVisibleRecruitmentPlayers(squad, ref newlyBound).Where(Matches).Take(2).ToArray();
            if (visibleMatches.Length > 1) return null;
            if (visibleMatches is [var visible])
                return EnrichWithOmniscientProfile(visible with { Source = "recruitment_row", ProfileOpened = false }, ref newlyBound);
            return numeric && id > 0 ? ReadBoundExternalPlayer(id, ref newlyBound) : null;
        }
        found = found with { Source = "squad", ProfileOpened = false };
        if (card is { PlayerId: > 0 } && card.PlayerId == found.PlayerId)
            found = found with { Source = "profile", ProfileOpened = true, Attributes = card.Attributes, UnknownScoutFields = card.UnknownScoutFields };
        return EnrichWithOmniscientProfile(
            found with { IndividualTraining = training.FirstOrDefault(p => p.PlayerId == found.PlayerId) },
            ref newlyBound);
    }

    private static string SearchScope => $"fm27ai.g{_pullGen}.playerSearch";
    private static string SearchReferencePath => $"{SearchScope}.game.Search";

    internal static bool PreparePlayerSearchOnMainThread(string branch)
    {
        var header = CaptureLightHeaderOnMainThread();
        if (header.Save.SaveBranchKey != branch || !header.CanApplyWrites) return false;
        var bound = false;
        return BindingAccess.TryCopyNode($"{SearchScope}.human", "Human", ref bound) &&
            BindingAccess.TryCopyNode($"{SearchScope}.team", "Human.Team", ref bound) &&
            BindingAccess.TryCopyNode($"{SearchScope}.game", "game", ref bound) &&
            BindingAccess.TryGetOrBindValue($"{SearchReferencePath}.Name", ref bound) is not null;
    }

    internal static bool StartPlayerSearchOnMainThread(string branch, string name) =>
        CaptureLightHeaderOnMainThread().Save.SaveBranchKey == branch &&
        BindingAccess.TrySetValue($"{SearchReferencePath}.Name", SI.Core.TypedValue.Create(name));

    internal static PlayerSnapshot? ReadPlayerSearchOnMainThread(string branch, int id, string name, out bool newlyBound)
    {
        newlyBound = false;
        var header = CaptureLightHeaderOnMainThread();
        if (header.Save.SaveBranchKey != branch || !header.CanApplyWrites) return null;
        if (!string.Equals(BindingAccess.TryReadOrBindString($"{SearchReferencePath}.Name", ref newlyBound),
                name, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(BindingAccess.TryReadOrBindString($"{SearchReferencePath}.SearchIsFinished", ref newlyBound),
                "True", StringComparison.OrdinalIgnoreCase)) return null;

        var rows = BindingAccess.TryPullList($"{SearchReferencePath}.Results", $"{SearchScope}.rows",
            new[] { "Name", "RowData.Name", "RowData.LongName", "RowData.UniqueId", "RowData.IsPlayer" },
            ref newlyBound, maxItems: 80);
        foreach (var row in rows)
        {
            if (ParseInt(row.GetValueOrDefault("RowData.UniqueId")) != id ||
                !string.Equals(row.GetValueOrDefault("RowData.IsPlayer"), "True", StringComparison.OrdinalIgnoreCase) ||
                !(SamePlayerName(row.GetValueOrDefault("RowData.Name"), name) ||
                  SamePlayerName(row.GetValueOrDefault("RowData.LongName"), name) ||
                  SamePlayerName(row.GetValueOrDefault("Name"), name))) continue;

            var rowPath = $"{row["_row"]}.RowData";
            if (BindingAccess.TryGetValue(rowPath)?.Get()?.TryCast<FM.UI.PersonReference>() is not { } reference) continue;
            // Copy the verified PersonReference away from the mutable list position.
            var pinned = $"{SearchScope}.verified.{id}";
            if (BindingAccess.TryGetValue(pinned)?.Get()?.TryCast<FM.UI.PersonReference>() is not { } previous ||
                previous.CombinedIndexAndType != reference.CombinedIndexAndType)
            {
                if (!BindingAccess.TrySetNode(pinned, SI.Core.TypedValue.Create(reference))) continue;
                newlyBound = true;
            }
            if (ParseInt(BindingAccess.TryReadOrBindString($"{pinned}.UniqueId", ref newlyBound)) != id) continue;
            var position = BindingAccess.TryReadOrBindString($"{pinned}.PositionCombinedString", ref newlyBound)
                ?? DecodePositionMask(BindingAccess.TryReadOrBindString($"{pinned}.ScoutedBestPosition", ref newlyBound) ?? "");

            SquadRowPaths[id] = pinned;
            return EnrichWithOmniscientProfile(new PlayerSnapshot
            {
                PlayerId = id, Source = "search", ProfileOpened = false,
                ScoutGrade = BindingAccess.TryReadOrBindString($"{pinned}.ShortScoutRecommendation", ref newlyBound),
                Name = row.GetValueOrDefault("RowData.Name") ?? row.GetValueOrDefault("Name") ?? name,
                Position = position,
                Age = ParseInt(BindingAccess.TryReadOrBindString($"{pinned}.Age", ref newlyBound))
            }, ref newlyBound);
        }
        return null;
    }

    internal static List<PlayerSearchResultEntry>? ReadRecruitmentNameOnMainThread(string branch, string name, out bool bound)
    {
        var rows = ReadFinishedPersonSearch(branch, name, out bound);
        if (rows is null) return null;
        var matches = new List<PlayerSearchResultEntry>();
        foreach (var row in rows.Where(row => string.Equals(row.GetValueOrDefault("RowData.IsPlayer"), "True", StringComparison.OrdinalIgnoreCase)))
        {
            var path = $"{row["_row"]}.RowData";
            if (NativeClubAndTransfers.ReadMarketPlayer(path, ref bound) is { } player)
            {
                PinRecruitmentPerson(path, player);
                matches.Add(player);
            }
        }
        return matches;
    }

    private static List<Dictionary<string, string>>? ReadFinishedPersonSearch(string branch, string name, out bool bound)
    {
        bound = false;
        var header = CaptureLightHeaderOnMainThread();
        if (header.Save.SaveBranchKey != branch || !header.CanApplyWrites ||
            !SamePlayerName(BindingAccess.TryReadOrBindString($"{SearchReferencePath}.Name", ref bound), name) ||
            !string.Equals(BindingAccess.TryReadOrBindString($"{SearchReferencePath}.SearchIsFinished", ref bound),
                "True", StringComparison.OrdinalIgnoreCase)) return null;

        return BindingAccess.TryPullList($"{SearchReferencePath}.Results", $"{SearchScope}.rows",
            ["RowData.IsPlayer"], ref bound, maxItems: 80);
    }

    internal static string StaffSearchPath(int id) => $"{SearchScope}.staff.{id}";

    internal static List<StaffSearchResultEntry>? ReadStaffNameOnMainThread(string branch, string name, out bool bound)
    {
        var rows = ReadFinishedPersonSearch(branch, name, out bound);
        if (rows is null) return null;
        var results = new List<StaffSearchResultEntry>();
        foreach (var row in rows)
        {
            if (!string.Equals(row.GetValueOrDefault("RowData.IsPlayer"), "False", StringComparison.OrdinalIgnoreCase)) continue;
            var path = $"{row["_row"]}.RowData";
            if (BindingAccess.TryGetValue(path)?.Get()?.TryCast<FM.UI.PersonReference>() is not { } person) continue;
            var id = ParseInt(BindingAccess.TryReadOrBindString($"{path}.UniqueId", ref bound));
            var fullName = BindingAccess.TryReadOrBindString($"{path}.Name", ref bound);
            if (id <= 0 || string.IsNullOrWhiteSpace(fullName) || !fullName.Contains(name, StringComparison.OrdinalIgnoreCase)) continue;
            var pinned = StaffSearchPath(id);
            if (BindingAccess.TryGetValue(pinned)?.Get()?.TryCast<FM.UI.PersonReference>()?.CombinedIndexAndType != person.CombinedIndexAndType &&
                !BindingAccess.TrySetNode(pinned, SI.Core.TypedValue.Create(person))) continue;
            results.Add(new StaffSearchResultEntry
            {
                StaffId = id, Name = fullName,
                Role = BindingAccess.TryReadOrBindString($"{path}.JobString", ref bound) ?? string.Empty,
                Club = BindingAccess.TryReadOrBindString($"{path}.ContractClub.Name", ref bound) ?? string.Empty,
                WageText = BindingAccess.TryReadOrBindString($"{path}.FullContract.Wage.DisplayValue", ref bound)
            });
        }
        return results;
    }

    private static bool SamePlayerName(string? actual, string expected) =>
        string.Equals(actual?.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    private static PlayerSnapshot? ReadBoundExternalPlayer(int id, ref bool newlyBound)
    {
        foreach (var (path, node) in BindingAccess.WalkTree(45000))
        {
            if (node.Value?.DataType?.Name != "PersonReference") continue;
            var fields = BindingAccess.ReadImmediateChildFields(node);
            if (ParseInt(fields.GetValueOrDefault("UniqueId")) != id) continue;
            var person = path.TrimStart('.');
            var name = BindingAccess.TryReadOrBindString($"{person}.Name", ref newlyBound);
            if (string.IsNullOrWhiteSpace(name)) continue;
            var position = BindingAccess.TryReadOrBindString($"{person}.PositionCombinedString", ref newlyBound);
            if (string.IsNullOrWhiteSpace(position)) continue;

            SquadRowPaths[id] = person;
            return EnrichWithOmniscientProfile(new PlayerSnapshot
            {
                PlayerId = id, Source = "binding", ProfileOpened = false,
                Name = name,
                Position = position,
                Age = ParseInt(BindingAccess.TryReadOrBindString($"{person}.Age", ref newlyBound))
            }, ref newlyBound);
        }
        return null;
    }

    internal static object DiagnosePersonRawOnMainThread(string query, out bool newlyBound)
    {
        newlyBound = false;
        if (!CaptureLightHeaderOnMainThread().Save.IsLoaded)
        {
            return new { found = false, reason = "no save" };
        }

        var (squad, _) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false);
        var numeric = int.TryParse(query, out var id);
        var player = squad.FirstOrDefault(p => numeric ? p.PlayerId == id :
            p.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.EnglishName, query, StringComparison.OrdinalIgnoreCase));
        if (player is null)
        {
            return new { found = false, reason = "player not found" };
        }

        var path = ResolvePersonPath(player);
        if (string.IsNullOrWhiteSpace(path))
        {
            return new { found = true, player.Name, path = (string?)null, reason = "person path not found" };
        }

        var rowValue = BindingAccess.TryGetValue(path);
        var personRef = rowValue?.Get()?.TryCast<FM.UI.PersonReference>();
        var rowDiagnostic = new Dictionary<string, object?>
        {
            ["rowDataType"] = rowValue?.DataType?.Name,
            ["rowObjType"] = rowValue?.Get()?.GetType().FullName,
            ["personType"] = personRef?.Type.ToString(),
            ["personIndex"] = personRef?.Index,
            ["personCombined"] = personRef?.CombinedIndexAndType
        };

        var freshRoot = $"fm27ai.g{_pullGen}.rawtest";
        var freshSet = personRef is not null && BindingAccess.TrySetNode(freshRoot, SI.Core.TypedValue.Create(personRef));
        rowDiagnostic["freshSet"] = freshSet;
        if (freshSet)
        {
            foreach (var probe in new[] { "AttributeFinishing", "Consistency", "Fatigue" })
            {
                var boundBefore = false;
                var bindOk = BindingAccess.TryBindPath($"{freshRoot}.{probe}");
                var freshValue = BindingAccess.TryGetOrBindValue($"{freshRoot}.{probe}", ref boundBefore);
                rowDiagnostic[$"fresh.{probe}.bindOk"] = bindOk;
                rowDiagnostic[$"fresh.{probe}.dataType"] = freshValue?.DataType?.Name;
                rowDiagnostic[$"fresh.{probe}.formatted"] = freshValue is null ? null : BindingAccess.FormatTypedValue(freshValue);
            }
        }

        var properties = new[]
        {
            "AttributeFinishing", "AttributePassing", "Consistency", "ImportantMatches", "InjuryProneness",
            "Fatigue", "OverallInjuryRisk", "PerceivedPotentialAbility", "CurrentAbilityStarRange",
            "PotentialAbilityStarRange", "TransferValueRange",
            "PlayerCurrentAbility", "PlayerPotentialAbility", "CurrentAbilityScore", "PotentialAbilityScore",
            "CurrentAbilityStars", "PotentialAbilityStars", "AbilityForward", "AbilityAttackingMidfielder",
            "AbilityGoalkeeper"
        };
        var rows = new List<object>();
        foreach (var property in properties)
        {
            var value = BindingAccess.TryGetOrBindValue($"{path}.{property}", ref newlyBound);
            var entry = new Dictionary<string, object?>
            {
                ["property"] = property,
                ["dataType"] = value?.DataType?.Name,
                ["formatted"] = value is null ? null : BindingAccess.FormatTypedValue(value),
                ["numeric"] = BindingAccess.ReadNumericValue(value)
            };
            try { entry["objType"] = value?.Get()?.GetType().FullName; } catch { }
            try
            {
                var dn = value?.Get<SI.Core.DynamicNumber>();
                if (dn.HasValue)
                {
                    var number = dn.Value;
                    entry["dynamicKind"] = number.Kind.ToString();
                    entry["dynamicInt"] = number.GetInt(SI.Core.DynamicNumber.FloatToWholeConversion.Round);
                    entry["dynamicFloat"] = number.GetFloat();
                    entry["dynamicDouble"] = number.GetDouble();
                    entry["dynamicString"] = number.ToString();
                }
            }
            catch (Exception ex)
            {
                entry["dynamicError"] = ex.GetType().Name;
            }

            try
            {
                if (value?.Get()?.TryCast<DynamicReference>() is { } record)
                {
                    entry["recordFields"] = BindingAccess.ReadDynamicRecordFields(record);
                }
            }
            catch (Exception ex)
            {
                entry["recordError"] = ex.GetType().Name;
            }

            rows.Add(entry);
        }

        return new { found = true, player = player.Name, playerId = player.PlayerId, path, newlyBound, rowDiagnostic, rows };
    }

    private static readonly (string Property, string Label)[] ExplicitAttributeMap =
    {
        ("AttributeCorners", "Corners"), ("AttributeCrossing", "Crossing"), ("AttributeDribbling", "Dribbling"),
        ("AttributeFinishing", "Finishing"), ("AttributeFirstTouch", "First Touch"), ("AttributeFreeKicks", "Free Kicks"),
        ("AttributeHeading", "Heading"), ("AttributeLongShots", "Long Shots"), ("AttributeLongThrows", "Long Throws"),
        ("AttributeMarking", "Marking"), ("AttributePassing", "Passing"), ("AttributePenaltyTaking", "Penalty Taking"),
        ("AttributeTackling", "Tackling"), ("AttributeTechnique", "Technique"),
        ("AttributeAggression", "Aggression"), ("AttributeAnticipation", "Anticipation"), ("AttributeBravery", "Bravery"),
        ("AttributeComposure", "Composure"), ("AttributeConcentration", "Concentration"), ("AttributeDecisions", "Decisions"),
        ("AttributeDetermination", "Determination"), ("AttributeFlair", "Flair"), ("AttributeLeadership", "Leadership"),
        ("AttributeMovement", "Off The Ball"), ("AttributePositioning", "Positioning"), ("AttributeTeamwork", "Teamwork"),
        ("AttributeVision", "Vision"), ("AttributeWorkRate", "Work Rate"),
        ("AttributeAcceleration", "Acceleration"), ("AttributeAgility", "Agility"), ("AttributeBalance", "Balance"),
        ("AttributeJumpingReach", "Jumping Reach"), ("AttributeNaturalFitness", "Natural Fitness"),
        ("AttributePace", "Pace"), ("AttributeStamina", "Stamina"), ("AttributeStrength", "Strength"),
        ("AttributeAerialReach", "Aerial Reach"), ("AttributeCommandOfArea", "Command Of Area"),
        ("AttributeCommunication", "Communication"), ("AttributeEccentricity", "Eccentricity"),
        ("AttributeHandling", "Handling"), ("AttributeKicking", "Kicking"), ("AttributeOneOnOnes", "One On Ones"),
        ("AttributeReflexes", "Reflexes"), ("AttributeRushingOut", "Rushing Out"),
        ("AttributeTendencyToPunch", "Tendency To Punch"), ("AttributeThrowing", "Throwing")
    };

    private static readonly (string Property, string Label)[] HiddenAttributeMap =
    {
        ("Consistency", "Consistency"), ("ImportantMatches", "Important Matches"), ("InjuryProneness", "Injury Proneness"),
        ("Dirtiness", "Dirtiness"), ("Versatility", "Versatility"),
        ("AttributeAdaptability", "Adaptability"), ("AttributeAmbition", "Ambition"),
        ("AttributeControversy", "Controversy"), ("AttributeLoyalty", "Loyalty"),
        ("AttributePressure", "Pressure"), ("AttributeProfessionalism", "Professionalism"),
        ("AttributeSportsmanship", "Sportsmanship"), ("AttributeTemperament", "Temperament")
    };

    private static readonly (string Property, string Label)[] PositionalAbilityMap =
    {
        ("AbilityGoalkeeper", "GK"), ("AbilityCentreBack", "DC"), ("AbilityLeftBack", "DL"),
        ("AbilityRightBack", "DR"), ("AbilityLeftWingBack", "WBL"), ("AbilityRightWingBack", "WBR"),
        ("AbilityDefensiveMidfielder", "DM"), ("AbilityCentreMidfielder", "MC"),
        ("AbilityLeftMidfielder", "ML"), ("AbilityRightMidfielder", "MR"),
        ("AbilityAttackingMidfielder", "AMC"), ("AbilityLeftWinger", "AML"),
        ("AbilityRightWinger", "AMR"), ("AbilityForward", "ST")
    };

    private static PlayerSnapshot EnrichWithOmniscientProfile(PlayerSnapshot player, ref bool newlyBound)
    {
        if (player.PlayerId <= 0 || string.IsNullOrWhiteSpace(_lastSaveBranchKey))
        {
            return player;
        }

        if (OmniscientCache.TryGet(_lastSaveBranchKey, player.PlayerId, _lastKnownDate, out var cached))
        {
            return player with
            {
                Attributes = cached.Attributes.Count > 0 ? cached.Attributes : player.Attributes,
                HiddenAttributes = cached.HiddenAttributes,
                PositionalAbilities = cached.PositionalAbilities,
                Personality = cached.Personality,
                Fatigue = cached.Fatigue,
                OverallInjuryRisk = cached.OverallInjuryRisk,
                PerceivedPotential = cached.PerceivedPotential,
                CurrentAbility = cached.CurrentAbility,
                PotentialAbility = cached.PotentialAbility,
                CurrentAbilityStarRange = cached.CurrentAbilityStarRange,
                PotentialAbilityStarRange = cached.PotentialAbilityStarRange,
                TransferValueRange = cached.TransferValueRange,
                BestRole = cached.BestRole ?? player.BestRole,
                BestOopRole = cached.BestOopRole ?? player.BestOopRole,
                RiskNotes = cached.RiskNotes,
                HasOmniscientProfile = cached.HasOmniscientProfile,
                IgeReadsEnabled = cached.IgeReadsEnabled,
                IgeDataAvailable = cached.IgeDataAvailable,
                OmniscientSource = cached.OmniscientSource
            };
        }

        var personPath = ResolvePersonPath(player);
        if (string.IsNullOrWhiteSpace(personPath))
        {
            return player;
        }

        // Bind attributes on a clean PersonReference node. Reusing a list-row node can stop exposing
        // additional dynamic child properties after the first few bindings.
        try
        {
            var rowValue = BindingAccess.TryGetValue(personPath);
            var personRef = rowValue?.Get()?.TryCast<FM.UI.PersonReference>();
            if (personRef is not null)
            {
                var freshRoot = $"fm27ai.g{_pullGen}.omni.{player.PlayerId}";
                // Keep the same node across warmup passes so its child bindings can settle.
                if (BindingAccess.TryGetValue(freshRoot) is null &&
                    BindingAccess.TrySetNode(freshRoot, SI.Core.TypedValue.Create(personRef)))
                {
                    newlyBound = true;
                }

                personPath = freshRoot;
            }
        }
        catch
        {
        }

        var explicitAttributes = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var (property, label) in ExplicitAttributeMap)
        {
            var value = BindingAccess.TryGetOrBindValue($"{personPath}.{property}", ref newlyBound);
            var attribute = BindingAccess.ReadAttributeValue(value, label);
            if (attribute is not null)
            {
                explicitAttributes[label] = attribute;
            }
        }

        var hiddenAttributes = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase);
        if (IgeReadsEnabled)
        {
            foreach (var (property, label) in HiddenAttributeMap)
            {
                var value = BindingAccess.TryGetOrBindValue($"{personPath}.{property}", ref newlyBound);
                var attribute = BindingAccess.ReadAttributeValue(value, label);
                // FM27's global binding layer exposes the hidden-attribute record, but returns 0 for
                // every field unless IGE/editor data is available. Treat 0 as "unknown" rather than
                // presenting a false 0/20 risk rating.
                if (attribute is not null && attribute.Exact is not 0)
                {
                    hiddenAttributes[label] = attribute;
                }
            }
        }

        var positionalAbilities = new Dictionary<string, AttributeValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var (property, label) in PositionalAbilityMap)
        {
            var value = BindingAccess.TryGetOrBindValue($"{personPath}.{property}", ref newlyBound);
            var numeric = BindingAccess.ReadNumericValue(value);
            if (numeric is not null)
            {
                positionalAbilities[label] = new AttributeValue { Name = label, Exact = numeric };
            }
        }

        var personality = BindingAccess.TryReadOrBindString($"{personPath}.Personality", ref newlyBound);
        var fatigue = BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue($"{personPath}.Fatigue", ref newlyBound));
        var injuryRisk = BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue($"{personPath}.OverallInjuryRisk", ref newlyBound));
        var perceivedPotential = BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue($"{personPath}.PerceivedPotentialAbility", ref newlyBound));
        var currentAbility = IgeReadsEnabled
            ? BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue($"{personPath}.PlayerCurrentAbility", ref newlyBound))
            : null;
        var potentialAbility = IgeReadsEnabled
            ? BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue($"{personPath}.PlayerPotentialAbility", ref newlyBound))
            : null;
        currentAbility = currentAbility is > 0 and <= 200 ? currentAbility : null;
        potentialAbility = potentialAbility is > 0 and <= 200 ? potentialAbility : null;
        var currentStar = BindingAccess.ReadAttributeValue(BindingAccess.TryGetOrBindValue($"{personPath}.CurrentAbilityStarRange", ref newlyBound), "Current Ability");
        var potentialStar = BindingAccess.ReadAttributeValue(BindingAccess.TryGetOrBindValue($"{personPath}.PotentialAbilityStarRange", ref newlyBound), "Potential Ability");
        var transferValue = BindingAccess.ReadAttributeValue(BindingAccess.TryGetOrBindValue($"{personPath}.TransferValueRange", ref newlyBound), "Transfer Value");
        var bestRole = BindingAccess.TryReadOrBindString($"{personPath}.BestRole", ref newlyBound);
        var bestOopRole = BindingAccess.TryReadOrBindString($"{personPath}.BestOOPRole", ref newlyBound);

        var enriched = player with
        {
            Attributes = explicitAttributes.Count > 0 ? explicitAttributes : player.Attributes,
            HiddenAttributes = hiddenAttributes,
            PositionalAbilities = positionalAbilities,
            Personality = personality,
            Fatigue = fatigue is { } fatigueValue ? Math.Max(0, fatigueValue) : null,
            OverallInjuryRisk = injuryRisk,
            PerceivedPotential = perceivedPotential,
            CurrentAbility = currentAbility,
            PotentialAbility = potentialAbility,
            CurrentAbilityStarRange = currentStar?.FormatDisplay(),
            PotentialAbilityStarRange = potentialStar?.FormatDisplay(),
            TransferValueRange = transferValue?.FormatDisplay(),
            BestRole = string.IsNullOrWhiteSpace(bestRole) ? player.BestRole : bestRole,
            BestOopRole = bestOopRole,
            HasOmniscientProfile = explicitAttributes.Count > 0 || hiddenAttributes.Count > 0 || positionalAbilities.Count > 0,
            IgeReadsEnabled = IgeReadsEnabled,
            IgeDataAvailable = hiddenAttributes.Count > 0 || currentAbility is not null || potentialAbility is not null,
            OmniscientSource = $"SI.Bindable PersonReference · {personPath}"
        };
        enriched = enriched with { RiskNotes = PlayerRiskAnalyzer.DescribeHiddenRisks(enriched) };
        // Do not cache a freshly-created binding pass with only a couple of attributes; the game
        // populates the remaining dynamic references on the next frame, and the gateway warmup
        // already retries after 220 ms.
        var completeEnough = explicitAttributes.Count >= 10 || positionalAbilities.Count >= 5 ||
                             hiddenAttributes.Count >= 3 || !newlyBound;
        if (completeEnough && explicitAttributes.Count > 0)
        {
            OmniscientCache.Set(_lastSaveBranchKey, player.PlayerId, _lastKnownDate, enriched);
        }

        return enriched;
    }

    internal static void PinRecruitmentPerson(string path, PlayerSearchResultEntry row)
    {
        var playerId = row.PlayerId;
        RecruitmentNames[playerId] = row.Name;
        if (BindingAccess.TryGetValue(path)?.Get()?.TryCast<FM.UI.PersonReference>() is not { } reference)
            return;
        var pinned = $"{SearchScope}.verified.{playerId}";
        if (BindingAccess.TryGetValue(pinned)?.Get()?.TryCast<FM.UI.PersonReference>() is not { } previous ||
            previous.CombinedIndexAndType != reference.CombinedIndexAndType)
        {
            if (!BindingAccess.TrySetNode(pinned, SI.Core.TypedValue.Create(reference))) return;
        }
        var warming = false;
        if (ParseInt(BindingAccess.TryReadOrBindString($"{pinned}.UniqueId", ref warming)) == playerId)
            SquadRowPaths[playerId] = pinned;
    }

    internal static string? VerifiedSquadPersonPath(int playerId, ref bool bound)
    {
        if (!SquadRowPaths.TryGetValue(playerId, out var path)) return null;
        return ParseInt(BindingAccess.TryReadOrBindString($"{path}.UniqueId", ref bound)) == playerId ? path : null;
    }

    internal static (int PlayerId, string Path)? FindVerifiedSquadPersonByName(string? playerName, ref bool bound)
    {
        if (string.IsNullOrWhiteSpace(playerName)) return null;
        var expected = playerName.Trim();
        (int PlayerId, string Path)? match = null;
        foreach (var (id, path) in SquadRowPaths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            var actualName = BindingAccess.TryReadOrBindString($"{path}.Name", ref bound);
            if (string.IsNullOrWhiteSpace(actualName))
                actualName = BindingAccess.TryReadOrBindString($"{path}.LongName", ref bound);
            if (string.IsNullOrWhiteSpace(actualName)) continue;
            if (id <= 0 || !SamePlayerName(BindingAccess.CleanRichText(actualName), expected) ||
                ParseInt(BindingAccess.TryReadOrBindString($"{path}.UniqueId", ref bound)) != id) continue;
            if (match != null) return null;
            match = (id, path);
        }
        return match;
    }

    internal static (int Id, string Name)? VerifiedContractPlayer(int? id, string? name, out bool bound)
    {
        bound = false;
        if (id == null)
        {
            var match = FindVerifiedSquadPersonByName(name, ref bound);
            return match.HasValue ? (match.Value.PlayerId, name!.Trim()) : null;
        }
        if (id <= 0 || VerifiedSquadPersonPath(id.Value, ref bound) is not { } path) return null;
        var actual = BindingAccess.CleanRichText(BindingAccess.TryReadOrBindString($"{path}.Name", ref bound) ?? "").Trim();
        if (actual.Length == 0 || !string.IsNullOrWhiteSpace(name) && !SamePlayerName(actual, name.Trim())) return null;
        return (id.Value, actual);
    }

    private static string? ResolvePersonPath(PlayerSnapshot player)
    {
        if (SquadRowPaths.TryGetValue(player.PlayerId, out var rowPath) && !string.IsNullOrWhiteSpace(rowPath))
        {
            return rowPath;
        }

        foreach (var (path, node) in BindingAccess.WalkTree(45000))
        {
            if (node.Value?.DataType?.Name != "PersonReference")
            {
                continue;
            }

            var fields = BindingAccess.ReadImmediateChildFields(node);
            var id = ParseInt(fields.GetValueOrDefault("UniqueId"));
            if (id == player.PlayerId)
            {
                SquadRowPaths[player.PlayerId] = path.TrimStart('.');
                return path.TrimStart('.');
            }
        }

        return null;
    }

    public static (List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)
        QueryScheduleAndStandingsOnMainThread(int futureCount, out bool newlyBound, bool includeLast = true)
    {
        newlyBound = false;
        var header = CaptureLightHeaderOnMainThread();
        if (!header.Save.IsLoaded) return (new(), null, null);
        var fixtures = ReadUpcomingFixtures(futureCount, ref newlyBound);
        var division = BindingAccess.TryReadOrBindString("Human.Team.Division.Name", ref newlyBound);
        var position = BindingAccess.TryReadOrBindString("Human.Team.LeaguePosition", ref newlyBound)
            ?? BindingAccess.TryReadOrBindString("Human.Team.DivisionPosition", ref newlyBound);
        var standing = string.Join(" · ", new[] { division, position }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return (fixtures, standing.Length == 0 ? null : standing, includeLast ? ReadLastMatchReport(header.Save, ref newlyBound) : null);
    }

    private static readonly string[] ConfidenceFields = {
        "BoardConfidenceOverallString", "BoardConfidenceOverallGrade", "SupporterConfidenceOverallString",
        "BoardMatchString", "BoardSquadConfidenceString", "BoardTacticsString",
        "BoardTransferConfidenceOverallSummaryText", "BoardVisionString", "BoardCultureProgressString"
    };

    internal static Dictionary<string, string> ReadClubConfidenceOnMainThread(out bool newlyBound)
    {
        newlyBound = false;
        var result = new Dictionary<string, string>();
        var header = CaptureLightHeaderOnMainThread();
        if (!header.Save.IsLoaded || IsDuringMatchOnMainThread()) return result;
        foreach (var field in ConfidenceFields.Append("JobSecurityStatus"))
        {
            var path = field == "JobSecurityStatus" ? "Human.Team." + field : "Human.Team.TeamConfidence." + field;
            var text = BindingAccess.TryReadOrBindString(path, ref newlyBound);
            var value = BindingAccess.TryGetValue(path);
            if (value?.DataType?.Name == "TranslationID")
                text = BindingAccess.ReadTranslation(value.As<SI.Translation.TranslationID>());
            if (!string.IsNullOrWhiteSpace(text)) result[field] = text;
        }
        return result;
    }

    internal static List<LeagueTableRow> ReadLeagueTableOnMainThread(out bool newlyBound)
    {
        newlyBound = false;
        var header = CaptureLightHeaderOnMainThread();
        if (!header.Save.IsLoaded || IsDuringMatchOnMainThread()) return new();
        return ReadStageTable("Human.Team.Division.CurrentStage", $"fm27ai.g{_pullGen}.leagueStandings", ref newlyBound);
    }

    internal static List<CompetitionTable> ReadCompetitionTablesOnMainThread(out bool newlyBound)
    {
        newlyBound = false;
        var result = new List<CompetitionTable>();
        var header = CaptureLightHeaderOnMainThread();
        if (!header.Save.IsLoaded || IsDuringMatchOnMainThread()) return result;
        var division = BindingAccess.TryReadOrBindString("Human.Team.Division.Name", ref newlyBound);
        var team = BindingAccess.TryReadOrBindString("Human.Team.Name", ref newlyBound);
        if (string.IsNullOrWhiteSpace(division) || string.IsNullOrWhiteSpace(team)) return result;

        // Use a separate fixture window so that a completed round remains discoverable
        // without moving the ordinary upcoming-fixtures cursor or navigating the UI.
        var root = $"fm27ai.g{_pullGen}.competitionFixtures";
        var fixtures = BindingAccess.TryPullList($"{root}.team.FixtureList", root, new[] { "Competition.Name" },
            ref newlyBound, contextFromPaths: new Dictionary<string, string> { ["team"] = "Human.Team" },
            contextInts: new Dictionary<string, int>
            {
                ["previousamount"] = 20, ["futureamount"] = 20, ["fixturepadding"] = 0, ["yearindex"] = 0
            }, maxItems: 48);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { division };
        foreach (var fixture in fixtures)
        {
            if (!fixture.TryGetValue("Competition.Name", out var competition) || !seen.Add(competition)) continue;
            // Fixture slots shift as the calendar advances. Never reuse one competition's
            // stage/rows for a different competition occupying the same slot.
            var key = Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(competition));
            var tableRoot = $"{root}.c{key}";
            var source = fixture["_row"] + ".Competition";
            if (!BindingAccess.TryCopyNode($"{tableRoot}.competition", source, ref newlyBound) ||
                BindingAccess.TryReadOrBindString($"{tableRoot}.competition.Name", ref newlyBound) != competition) continue;
            var rows = ReadStageTable($"{tableRoot}.competition.CurrentStage", tableRoot, ref newlyBound);
            if (rows.Any(row => row.Team.Equals(team, StringComparison.OrdinalIgnoreCase)))
                result.Add(new(competition, rows));
        }
        return result;
    }

    private static List<LeagueTableRow> ReadStageTable(string source, string root, ref bool newlyBound)
    {
        var stage = $"{root}.stage";
        if (!BindingAccess.TryCopyNode(stage, source, ref newlyBound)) return new();
        var count = 0;
        BindingAccess.TrySetIntNode($"{stage}.LeagueTableType", 0); // Overall, including home and away fixtures.
        var rows = BindingAccess.TryPullList($"{stage}.LeagueTable", $"{root}.rows", new[] {
            "TablePosition", "Team.Name", "LeagueGamesPlayed", "LeaguePoints", "LeagueGamesWon",
            "LeagueGamesDrawn", "LeagueGamesLost", "LeagueGoalsFor", "LeagueGoalsAgainst", "LeagueGoalDifference"
        }, ref newlyBound, maxItems: 129, reportCount: n => count = n);
        if (rows.Count != count || count is < 2 or > 128) return new();
        var table = new List<LeagueTableRow>(rows.Count);
        foreach (var row in rows)
        {
            int? Stat(string key) => int.TryParse(row.GetValueOrDefault(key), out var n) ? n : null;
            if (Stat("TablePosition") is not int rank || Stat("LeaguePoints") is not int points ||
                Stat("LeagueGamesPlayed") is not int played || played < 0 ||
                string.IsNullOrWhiteSpace(row.GetValueOrDefault("Team.Name"))) return new();
            table.Add(new(rank, row["Team.Name"], played, points, Stat("LeagueGamesWon"), Stat("LeagueGamesDrawn"),
                Stat("LeagueGamesLost"), Stat("LeagueGoalsFor"), Stat("LeagueGoalsAgainst"), Stat("LeagueGoalDifference")));
        }
        table.Sort((a, b) => a.Position.CompareTo(b.Position));
        if (!table.Select(r => r.Position).SequenceEqual(Enumerable.Range(1, table.Count)) ||
            table.Select(r => r.Team).Distinct(StringComparer.OrdinalIgnoreCase).Count() != table.Count) return new();
        return table;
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
        SubstituteHistory.Reset();
        MatchFieldPaths.Clear();
        SquadRowPaths.Clear();
        RecruitmentNames.Clear();
        SquadPlayerIdsByNativeIndex.Clear();
        OmniscientCache.Clear();
        BindingAccess.ResetBoundTracking();
    }

    /// <summary>True while FM27 reports a running match; used by the in-match action executors.</summary>
    internal static bool IsDuringMatchOnMainThread()
    {
        if (string.Equals(BindingAccess.TryReadString("game.IsDuringMatch"), "True", StringComparison.OrdinalIgnoreCase))
            return true;
        try { return GameMatchPlayback.GetActiveUi() is not null; }
        catch { return false; }
    }

    public static GameSnapshot CaptureOnMainThread() => CaptureOnMainThread(out _);

    public static GameSnapshot CaptureOnMainThread(out bool newlyBound) =>
        CaptureViewOnMainThread(SnapshotView.Full, out newlyBound);

    public static GameSnapshot CaptureViewOnMainThread(SnapshotView view, out bool newlyBound)
    {
        var full = view == SnapshotView.Full;
        var includeTraining = full || view == SnapshotView.Training;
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

        var activeScreen = DetectActiveScreen(duringMatch, flowState);
        var switchableSlots = saveIdentity.IsLoaded && activeScreen == "Tactics"
            ? GameActionExecutor.ReadSwitchableTacticSlots() : Array.Empty<int>();
        var tactic = saveIdentity.IsLoaded ? ReadTactic(ref newlyBound, switchableSlots) : new TacticSnapshot();
        if (duringMatch && GameMatchPlayback.IsInMatchTacticsOverlayOpen())
            tactic = MatchTacticsSelection.WithVisibleMatchRoles(tactic);
        if (saveIdentity.IsLoaded && !duringMatch)
        {
            var respondGroup = BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping");
            var needsSetPieces = GameFlowRules.IsSetPieceGroupingActive(flowState, respondGroup) ||
                                 GameActionExecutor.IsSetPieceCreatorVisible();
            if (needsSetPieces && !tactic.NeedsSetPieceSetup)
            {
                tactic = tactic with { NeedsSetPieceSetup = true };
            }
        }
        int? sourceCount = null;
        var (squad, individualTraining) = saveIdentity.IsLoaded && (view != SnapshotView.Match || duringMatch)
            ? ReadSquadAndIndividualTraining(ref newlyBound, reportCount: count => sourceCount = count)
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
                    (p.PlayerId <= 0 && slotByName.TryGetValue(p.Name, out slotIdx)))
                {
                    squad[i] = p with { SelectionSlotIndex = slotIdx };
                }
            }
        }
        var (nextOpponent, matchesThisWeek, upcomingMatchSlots) = includeTraining && saveIdentity.IsLoaded
            ? ReadNextOpponentAndFixtures(saveIdentity, currentDate, ref newlyBound)
            : (null, 0, new List<TrainingSessionSlot>());
        var lastMatchReport = full && saveIdentity.IsLoaded
            ? ReadLastMatchReport(saveIdentity, ref newlyBound)
            : null;
        var match = duringMatch ? ReadMatch(squad, tactic, ref newlyBound) : new MatchSnapshot { IsDuringMatch = false };
        if (duringMatch)
            tactic = TacticSlotRules.WithActiveSlot(tactic, match.ActiveTacticSlot);
        else if (activeScreen == "Tactics" && MatchKickoffRules.IsPreMatchLineupContinueState(flowState))
            tactic = TacticSlotRules.WithActiveSlot(tactic, GameActionExecutor.ReadSelectedTactic()?.Slot);
        var alerts = includeTraining && saveIdentity.IsLoaded ? ReadGlobalAlerts(ref newlyBound) : new GlobalAlertsSnapshot();
        var training = includeTraining ? ReadTraining(individualTraining, matchesThisWeek, upcomingMatchSlots, alerts.CalendarSessions, ref newlyBound) : new TrainingSnapshot();
        var scouting = full && saveIdentity.IsLoaded ? ReadScouting(squad, ref newlyBound) : new ScoutingOverviewSnapshot();
        var staff = full && saveIdentity.IsLoaded ? ReadStaff(ref newlyBound) : new StaffOverviewSnapshot();
        if (saveIdentity.IsLoaded && !string.IsNullOrWhiteSpace(tactic.TacticName) &&
            (tactic.ActiveSlot < 0 || tactic.TacticSlots.Any(slot => !slot.AvailabilityKnown)))
            newlyBound = true;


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
            Squad = view == SnapshotView.Match ? new() : squad,
            SquadSourceCount = sourceCount,
            SquadTruncated = sourceCount > squad.Count,
            Training = training,
            Scouting = scouting,
            Staff = staff,
            Alerts = alerts,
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
            ClubName = string.IsNullOrWhiteSpace(clubName) && inSave
                ? (!string.IsNullOrWhiteSpace(managerName) ? "Unemployed" : "已加载存档（读取俱乐部中）")
                : clubName,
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
        ref bool newlyBound, bool allowScreenFallback = true, bool lineupOnly = false, System.Action<int>? reportCount = null)
    {
        var players = new List<PlayerSnapshot>();
        var individualPlans = new List<IndividualTrainingRecord>();
        var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static string Identity(int id, string name) => id > 0 ? $"id:{id}" : $"name:{name}";

        var context = new Dictionary<string, string>
        {
            ["team"] = "Human.Team",
            ["human"] = "Human",
            ["Judge"] = "Human"
        };

        var props = lineupOnly
            ? ["UniqueId", "Name", "PositionCombinedString", "IsInjured", "IsSuspended", "IsIneligible", "InjuryDescription"]
            : new[]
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
            "BestOOPRole",
            "Personality",
            "Fatigue",
            "OverallInjuryRisk",
            "PerceivedPotentialAbility",
            "LoanClub.Name",
            "FullContract.EndDate",
            "FullContract.EndDateDescription",
            "FullContract.Wage.DisplayValue",
            "FullContract.AgreedPlayingTime.DisplayValue",
            "PlayerTraining.IsVisible",
            "PlayerTraining.TrainingPosition.NewPositionAndRoleRow.DisplayValue",
            "PlayerTraining.OOPTraining.IndividualOOPTrainingRoleRow.DisplayValue",
            "PlayerTraining.TrainingIntensityOrRest.IndividualTrainingIntensityRow.DisplayValue",
            "PlayerTraining.TrainingIntensityOrRest.IndividualTrainingIntensityRow.PropertyValue",
            "PlayerTraining.TrainingIntensityOrRest.IndividualTrainingIntensityAutoSelected",
            "PlayerTraining.TrainingIntensityOrRest.CanEdit",
            "PlayerTraining.AdditionalFocus.IndividualTrainingTypeRow.DisplayValue"
        };

        var rows = BindingAccess.TryPullList(
            "Human.Team.Players",
            lineupOnly ? $"fm27ai.g{_pullGen}.lineupSquad" : $"fm27ai.g{_pullGen}.squad",
            props,
            ref newlyBound,
            contextFromPaths: context,
            maxItems: 512, reportCount: reportCount);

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
            var fatigue = TryParseInt(fields.GetValueOrDefault("Fatigue"));
            var injuryRisk = TryParseInt(fields.GetValueOrDefault("OverallInjuryRisk"));
            var perceivedPotential = TryParseInt(fields.GetValueOrDefault("PerceivedPotentialAbility"));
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
                BestOopRole = fields.GetValueOrDefault("BestOOPRole"),
                Personality = fields.GetValueOrDefault("Personality"),
                Fatigue = fatigue is { } fatigueValue ? Math.Max(0, fatigueValue) : null,
                OverallInjuryRisk = injuryRisk is >= 0 ? injuryRisk : null,
                PerceivedPotential = perceivedPotential is >= 0 ? perceivedPotential : null,
                AverageRating = TryParseDouble(fields.GetValueOrDefault("AverageRating")),
                ContractExpiry = ReadContractExpiry(fields),
                WageText = fields.GetValueOrDefault("FullContract.Wage.DisplayValue"),
                AgreedPlayingTime = fields.GetValueOrDefault("FullContract.AgreedPlayingTime.DisplayValue"),
                SquadMembership = "first_team", IsYouthProspect = age is > 0 and <= 20,
                IsOnLoan = isOnLoan,
                LoanClub = isOnLoan ? loanClub : null,
                OmniscientSource = "SI.Bindable PersonReference (light summary)"
            };
            if (!lineupOnly)
                player = player with { RiskNotes = PlayerRiskAnalyzer.DescribeHiddenRisks(player) };

            if (pid > 0 && fields.TryGetValue("_row", out var rowPath) && !string.IsNullOrWhiteSpace(rowPath))
            {
                var normalizedPath = rowPath.TrimStart('.');
                SquadRowPaths[pid] = normalizedPath;
                if (BindingAccess.TryGetValue(normalizedPath)?.Get()?.TryCast<FM.UI.PersonReference>() is { } person)
                    SquadPlayerIdsByNativeIndex[person.Index] = pid;
            }

            if (!identities.Add(Identity(pid, name))) continue;
            players.Add(player);

            if (lineupOnly) continue;

            var trainPos = fields.GetValueOrDefault("PlayerTraining.TrainingPosition.NewPositionAndRoleRow.DisplayValue", string.Empty);
            var trainOop = fields.GetValueOrDefault("PlayerTraining.OOPTraining.IndividualOOPTrainingRoleRow.DisplayValue", string.Empty);
            var trainFocus = fields.GetValueOrDefault("PlayerTraining.AdditionalFocus.IndividualTrainingTypeRow.DisplayValue", string.Empty);
            var trainVisible = string.Equals(fields.GetValueOrDefault("PlayerTraining.IsVisible"), "True", StringComparison.OrdinalIgnoreCase);

            if (trainVisible || !string.IsNullOrWhiteSpace(trainOop) || !string.IsNullOrWhiteSpace(trainPos) || !string.IsNullOrWhiteSpace(trainFocus))
            {
                var roleFocus = string.IsNullOrWhiteSpace(trainOop)
                    ? trainPos
                    : string.IsNullOrWhiteSpace(trainPos) ? trainOop : $"{trainPos} / OOP: {trainOop}";
                individualPlans.Add(new IndividualTrainingRecord
                {
                    PlayerId = pid,
                    PlayerName = name,
                    PositionRoleFocus = roleFocus, InPossessionRole = trainPos, OutOfPossessionRole = trainOop,
                    AdditionalFocus = trainFocus,
                    Intensity = fields.GetValueOrDefault("PlayerTraining.TrainingIntensityOrRest.IndividualTrainingIntensityRow.DisplayValue", string.Empty),
                    IntensityCode = TryParseInt(fields.GetValueOrDefault("PlayerTraining.TrainingIntensityOrRest.IndividualTrainingIntensityRow.PropertyValue")),
                    IsIntensityAutomatic = bool.TryParse(fields.GetValueOrDefault("PlayerTraining.TrainingIntensityOrRest.IndividualTrainingIntensityAutoSelected"), out var autoIntensity)
                        ? autoIntensity : null,
                    CanEditIntensity = bool.TryParse(fields.GetValueOrDefault("PlayerTraining.TrainingIntensityOrRest.CanEdit"), out var canEditIntensity)
                        ? canEditIntensity : null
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

                if (!identities.Add(Identity(ParseInt(fields.GetValueOrDefault("UniqueId")), name)))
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
                players.Add(player);
            }
        }

        return (players, individualPlans);
    }

    private static (OpponentIntelSnapshot? NextOpponent, int MatchesThisWeek, List<TrainingSessionSlot> UpcomingMatchSlots)
        ReadNextOpponentAndFixtures(SaveIdentity save, string currentDate, ref bool newlyBound)
    {
        var upcomingSlots = new List<TrainingSessionSlot>();
        var matchesThisWeek = 0;

        var nextOpponent = ReadNextOpponentBaseOnMainThread(save, currentDate, ref newlyBound);
        var daysUntil = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.FixtureDateDistanceInDays", ref newlyBound);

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

    /// <summary>
    /// Reads the next opponent from the binding layer: who they are, their form, usual formation, standout
    /// players and manager. Shared by the proactive snapshot and the dedicated opponent-intelligence query.
    /// </summary>
    internal static OpponentIntelSnapshot? ReadNextOpponentBaseOnMainThread(SaveIdentity save, string currentDate, ref bool newlyBound)
    {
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

        if (string.IsNullOrWhiteSpace(opponentName))
        {
            return null;
        }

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
        var expectedStyle = BindingAccess.TryReadOrBindString($"{them}.ExpectedTacticalStyle.TacticalStyleName", ref newlyBound)
                            ?? BindingAccess.TryReadOrBindString($"{them}.ExpectedTacticalStyle.TacticalStyleString", ref newlyBound);
        var topScorerName = BindingAccess.TryReadOrBindString($"{them}.TopGoalscorerPlayer.Player.Name", ref newlyBound);
        var topScorerVal = BindingAccess.TryReadOrBindString($"{them}.TopGoalscorerPlayer.StatValue", ref newlyBound);
        var topRatedName = BindingAccess.TryReadOrBindString($"{them}.HighestAverageRatingPlayer.Player.Name", ref newlyBound);
        var topRatedVal = BindingAccess.TryReadOrBindString($"{them}.HighestAverageRatingPlayer.StatValue", ref newlyBound);
        var assistsName = BindingAccess.TryReadOrBindString($"{them}.MostAssistsPlayer.Player.Name", ref newlyBound);
        var assistsVal = BindingAccess.TryReadOrBindString($"{them}.MostAssistsPlayer.StatValue", ref newlyBound);

        // Recent form arrives as a list of codes; a raw string is only the fallback for saves that keep it as text.
        var recentForm = ReadRecentForm($"{them}.RecentFormValues", ref newlyBound);
        var recentFormAllComps = ReadRecentForm($"{them}.RecentFormValuesAllComps", ref newlyBound);

        var opponentId = ReadPlayableText(BindingAccess.TryReadOrBindString($"{them}.UniqueId", ref newlyBound));
        var kickoffTime = ReadPlayableText(BindingAccess.TryReadOrBindString("Human.Team.NextFixture.KickoffTime", ref newlyBound));
        var leaguePosition = ReadPlayableText(BindingAccess.TryReadOrBindString($"{them}.LeaguePositionString", ref newlyBound))
                             ?? ReadPlayableText(BindingAccess.TryReadOrBindString($"{them}.LeaguePosition", ref newlyBound));
        var mediaExpectedPosition = ReadPlayableText(BindingAccess.TryReadOrBindString($"{them}.MediaExpectedPosition", ref newlyBound));
        var friendlyFlag = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.Competition.IsFriendly", ref newlyBound)
                           ?? BindingAccess.TryReadOrBindString("Human.Team.NextFixture.IsFriendly", ref newlyBound);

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
                         || competition.Contains("Friendly", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(friendlyFlag, "True", StringComparison.OrdinalIgnoreCase);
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

        return new OpponentIntelSnapshot
        {
            OpponentName = opponentName,
            IsHomeMatch = isHome,
            Competition = competition,
            MatchDate = matchDate,
            InPossessionFormation = string.IsNullOrWhiteSpace(mostUsedFormation) ? null : mostUsedFormation,
            TacticalStyle = string.IsNullOrWhiteSpace(expectedStyle) ? null : expectedStyle,
            RecentFormEvidence = evidence,
            MissingDataNotes = missingNotes,
            OpponentId = opponentId,
            KickoffTime = kickoffTime,
            DaysUntilMatch = int.TryParse(daysUntil, out var daysUntilMatch) ? daysUntilMatch : null,
            IsFriendly = isFriendly,
            LeaguePosition = leaguePosition,
            MediaExpectedPosition = mediaExpectedPosition,
            ManagerName = ReadPlayableText(oppManager),
            ThreatAssessment = ReadPlayableText(threatAssessment),
            RecentForm = recentForm,
            RecentFormAllComps = recentFormAllComps,
            TopScorer = JoinPlayerStat(ReadPlayableText(topScorerName), topScorerVal),
            TopAssists = JoinPlayerStat(ReadPlayableText(assistsName), assistsVal),
            HighestAverageRating = JoinPlayerStat(ReadPlayableText(topRatedName), FormatRating(topRatedVal))
        };
    }

    /// <summary>Reads a recent-form sequence as W/D/L letters, never as the list's type name.</summary>
    private static string? ReadRecentForm(string path, ref bool newlyBound)
    {
        var decoded = OpponentIntelRules.DecodeRecentFormCodes(BindingAccess.TryReadOrBindStringList(path, ref newlyBound));
        if (!string.IsNullOrWhiteSpace(decoded))
        {
            return decoded;
        }

        return OpponentIntelRules.DecodeRecentFormString(BindingAccess.TryReadOrBindString(path, ref newlyBound));
    }

    /// <summary>Returns null for the text a type prints instead of a value (a list, a null or a dynamic reference).</summary>
    private static string? ReadPlayableText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (text.Contains("System.Collections", StringComparison.OrdinalIgnoreCase)) return null;
        if (text.Contains("DynamicReference", StringComparison.OrdinalIgnoreCase)) return null;
        if (text.Contains("NullReference", StringComparison.OrdinalIgnoreCase)) return null;
        return text.Trim();
    }

    private static string? JoinPlayerStat(string? name, string? value) =>
        string.IsNullOrWhiteSpace(name) ? null
        : string.IsNullOrWhiteSpace(value) ? name
        : $"{name} ({value})";

    private static string? FormatRating(string? value) =>
        double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var rating)
            ? rating.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
            : value;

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

    internal static void RecordSubstitutionOnMainThread(MatchSnapshot before, int slot, int leaving, int entering) =>
        SubstituteHistory.RecordSubmission(before, slot, leaving, entering);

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
        var matchTacticCandidates = new List<string>();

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
            if (IsMatchTacticNode(path, node))
            {
                matchTacticCandidates.Add(path.TrimStart('.'));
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
        var isPlaying = GameMatchPlayback.TryReadIsPlaying(nativeUi)
            ?? string.Equals(fields.GetValueOrDefault("IsPlaying"), "True", StringComparison.OrdinalIgnoreCase);

        var (availableTweaks, activeTweaks, pendingTweaks) =
            ReadMatchTweaks(matchTacticPath, ref newlyBound, out var activePlayerTweaks, out var pendingPlayerTweaks);
        if (squad.Count > 0) _cachedSquad = squad;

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
        var humanTactic = SelectHumanMatchTacticPath(matchTacticCandidates, ref newlyBound);
        int? nativeRemaining = null, allowed = null, stoppages = null;
        if (humanTactic is not null)
        {
            nativeRemaining = TryParseInt(BindingAccess.TryReadOrBindString($"{humanTactic}.SubsRemaining", ref newlyBound));
            allowed = TryParseInt(BindingAccess.TryReadOrBindString($"{humanTactic}.TotalSubsAllowed", ref newlyBound));
            stoppages = TryParseInt(BindingAccess.TryReadOrBindString($"{humanTactic}.StoppagesRemaining", ref newlyBound));
        }

        var matchId = BuildMatchId(homeTeam, awayTeam, _lastKnownDate);
        var originalBench = tactic.Bench.Where(slot => slot.PlayerId is > 0)
            .Select(slot => squad.FirstOrDefault(player => player.PlayerId == slot.PlayerId)
                ?? new PlayerSnapshot { PlayerId = slot.PlayerId!.Value, Name = slot.PlayerName ?? string.Empty })
            .ToList();
        List<PlayerSnapshot>? liveStarters = null;
        var pendingSubstitutions = new List<LiveMatchPendingSubstitutionSnapshot>();
        foreach (var rows in matchPlayers.Values.OrderByDescending(group => group.Count))
        {
            var players = new List<PlayerSnapshot>();
            var pending = new List<LiveMatchPendingSubstitutionSnapshot>();
            foreach (var (slot, path) in rows.Where(pair => pair.Key < 11).OrderBy(pair => pair.Key))
            {
                var item = GameMatchPlayback.ReadHumanMatchPlayer(path, slot, squad, ref newlyBound);
                if (item is not null)
                {
                    players.Add(item);
                }
                else if (GameMatchPlayback.TryReadPendingSubstitutionOnSlot(path, slot, squad, ref newlyBound) is { } staged)
                {
                    pending.Add(staged);
                }
            }
            // FM27 shows fewer than 11 rows after a red card, so 1..11 distinct players is a usable readback.
            if (LineupReadbackRules.IsUsableStarterSet(players.Select(player => player.PlayerId.ToString())))
            {
                liveStarters = players;
                pendingSubstitutions = pending;
                break;
            }
        }

        var lineupSource = liveStarters is not null ? "binding" : "none";
        var visibleStarters = new List<VisibleLineupRow>();
        var visibleBench = new List<VisibleLineupRow>();
        var unparsedLineupRows = new List<string>();
        // One UI walk serves both the squad-bar fallback and the injury hints.
        var visibleReadback = VisibleMatchReadback.ReadOnMainThread();
        if (liveStarters is not null)
        {
            kickoffLineup = liveStarters;
        }
        else
        {
            // Static squad fitness often remains at 100 throughout playback.
            kickoffLineup = kickoffLineup.Select(player => player with { Condition = null }).ToList();

            // Fallback: the visible in-match squad bar, used when the binding tree exposes no usable starter set
            // (tactics overlay, modal dialog, or a match screen without the binding bar).
            var visible = visibleReadback.Lineup;
            visibleStarters = visible.Starters;
            visibleBench = visible.Substitutes;
            unparsedLineupRows = visible.Unparsed;
            if (visible.HasUsableLineup &&
                LineupReadbackRules.IsUsableStarterSet(visibleStarters.Select(row => row.Key)))
            {
                lineupSource = "visible-bar";
                var fallbackStarters = new List<PlayerSnapshot>();
                foreach (var row in visibleStarters)
                {
                    if (row.StarterIndex is not { } index || index >= LineupReadbackRules.MaxStarters) continue;
                    if (VisibleMatchReadback.FindSquadPlayer(row, squad) is not { } known) continue;
                    fallbackStarters.Add(known with
                    {
                        SelectionSlotIndex = index,
                        Condition = VisibleMatchReadback.ParseCondition(row.ConditionText),
                        Position = string.IsNullOrWhiteSpace(row.SlotLabel) ? known.Position : row.SlotLabel
                    });
                }

                if (fallbackStarters.Count > 0)
                    kickoffLineup = fallbackStarters;
            }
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

        var sentOff = new List<string>();
        var confirmedSubstitutes = new HashSet<int>();
        foreach (var path in matchPlayers.Values.SelectMany(rows => rows.Values))
        {
            // Read the entire strip, including players who have already left the pitch.
            var subbedOn = BindingAccess.TryReadOrBindString($"{path}.MatchWasSubbedOn", ref newlyBound) == "True";
            if ((subbedOn || BindingAccess.TryReadOrBindString($"{path}.MatchWasSubbedOff", ref newlyBound) == "True") &&
                GameMatchPlayback.ReadHumanMatchPlayerId(path, ref newlyBound) is { } usedId &&
                (subbedOn ? squad.Any(p => p.PlayerId == usedId) : originalBench.Any(p => p.PlayerId == usedId)))
                confirmedSubstitutes.Add(usedId);

            if (BindingAccess.TryReadOrBindString($"{path}.RedCardedInMatch", ref newlyBound) != "True") continue;
            var name = GameMatchPlayback.ReadHumanMatchPlayerId(path, ref newlyBound) is { } sentOffId
                ? squad.FirstOrDefault(player => player.PlayerId == sentOffId)?.Name ?? $"Player#{sentOffId}"
                : null;
            if (!string.IsNullOrWhiteSpace(name) && !sentOff.Contains(name, StringComparer.Ordinal)) sentOff.Add(name);
        }
        foreach (var card in cards.Where(entry => entry.EventType == "RedCard" && entry.PlayerId is > 0))
        {
            var name = squad.FirstOrDefault(player => player.PlayerId == card.PlayerId)?.Name;
            if (!string.IsNullOrWhiteSpace(name) && !sentOff.Contains(name, StringComparer.Ordinal)) sentOff.Add(name);
        }

        var (frameInjurySeverities, frameInjuryEvents) = GameMatchPlayback.ReadMatchInjuries(
            nativeUi?.m_currentMatchFrame, minute, homeTeam, awayTeam, humanIsHome, squad);
        foreach (var ev in frameInjuryEvents)
        {
            if (!incidents.Any(previous => previous.EventType == "Injury" &&
                    previous.PlayerId == ev.PlayerId &&
                    Math.Abs(previous.Minute - ev.Minute) <= 2))
            {
                incidents.Add(ev);
            }
        }

        // Merge MatchFrame commentary injury events (especially EventPlayerInjuredForcedOff) into the live starters
        // so forced-off injuries remain visible even before or without a binding-tree refresh.
        var injuredPlayers = new List<LiveMatchInjuredPlayerSnapshot>();
        for (var i = 0; i < kickoffLineup.Count; i++)
        {
            var p = kickoffLineup[i];
            var bindingSeverity = p.IsInjured
                ? MatchInjuryRules.ParseMatchInjurySeverity(p.InjuryDescription, null, true)
                : MatchInjuryRules.SeverityNone;
            var hasFrame = frameInjurySeverities.TryGetValue(p.PlayerId, out var frameSeverity);
            var combined = hasFrame
                ? MatchInjuryRules.MaxSeverity(bindingSeverity, frameSeverity)
                : bindingSeverity;
            if (!MatchInjuryRules.IsInjuredSeverity(combined))
                continue;

            var updated = p with
            {
                IsInjured = true,
                InjuryDescription = combined
            };
            kickoffLineup[i] = updated;
            injuredPlayers.Add(new LiveMatchInjuredPlayerSnapshot
            {
                PlayerId = updated.PlayerId,
                Name = updated.Name,
                Position = updated.Position,
                SlotIndex = updated.SelectionSlotIndex,
                Condition = updated.Condition,
                Severity = combined,
                MustSubOff = MatchInjuryRules.IsForcedOffSeverity(combined),
                Source = hasFrame && !MatchInjuryRules.IsInjuredSeverity(bindingSeverity) ? "commentary" : "binding"
            });
        }
        if (liveStarters is not null && liveStarters.Count + pendingSubstitutions.Count < 11 &&
            (!isPlaying || GameMatchPlayback.IsInTacticalChanges(nativeUi)))
            MatchTacticsSelection.AddMissingInjuries(injuredPlayers, squad, tactic.Starters, liveStarters, sentOff, frameInjurySeverities);
        injuredPlayers = injuredPlayers
            .OrderByDescending(p => p.MustSubOff)
            .ThenBy(p => p.SlotIndex ?? int.MaxValue)
            .ToList();

        // Injury hints: visible incident-list / dugout-advice buttons plus structured on-pitch injured players.
        var injuryHints = visibleReadback.InjuryHints;
        var humanTeamName = humanIsHome ? homeTeam : awayTeam;
        foreach (var injured in injuredPlayers)
        {
            var hint = MatchInjuryRules.FormatSingleInjuredPlayer(injured);
            if (!injuryHints.Contains(hint, StringComparer.Ordinal))
                injuryHints.Add(hint);
        }
        foreach (var hint in injuryHints)
        {
            if (incidents.Any(entry => entry.EventType == "Injury" && entry.Summary == hint)) continue;
            incidents.Add(new MatchEventEntry
            {
                Minute = minute, EventType = "Injury", Team = humanTeamName, Summary = hint
            });
        }

        var (bench, usedSubstituteIds, resolvedPending) = SubstituteHistory.Read(matchId, originalBench, kickoffLineup,
            liveStarters is not null, pendingSubstitutions, confirmedSubstitutes,
            !isPlaying && sentOff.Count == 0 ? minute : null);
        var (subsRemaining, subsUsed) = MatchSubstitutionCounts.Read(nativeRemaining, allowed, stoppages,
            liveStarters is null ? null : usedSubstituteIds.Count);
        var extras = NativeLiveMatchStatsReader.ReadOnMainThread(minute, humanIsHome, tactic, humanTactic,
            matchTacticCandidates, ref newlyBound);
        return new MatchSnapshot
        {
            IsDuringMatch = true,
            MatchId = matchId,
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
            SubsRemaining = subsRemaining,
            SubsUsed = subsUsed,
            SubsAllowed = allowed,
            SubstitutionStoppagesRemaining = stoppages,
            NativeSubsRemaining = nativeRemaining,
            CanMakeSubstitution = lineupSource == "none" ? false : (nativeRemaining is null ? null : nativeRemaining > 0),
            HasLiveLineupReadback = lineupSource != "none",
            HasBindingLineupReadback = liveStarters is not null,
            LineupSource = lineupSource,
            VisibleStarters = visibleStarters,
            VisibleBench = visibleBench,
            UnparsedLineupRows = unparsedLineupRows,
            SentOff = sentOff,
            InjuryHints = injuryHints,
            InjuredPlayers = injuredPlayers,
            PendingSubstitutions = resolvedPending,
            UsedSubstituteIds = usedSubstituteIds,
            KickoffLineup = kickoffLineup,
            Bench = bench,
            AvailableTeamTweaks = availableTweaks,
            AvailablePlayerTweaks = ReadIndividualTweakOptions(),
            ActiveTeamTweaks = activeTweaks,
            PendingTeamTweaks = pendingTweaks,
            ActivePlayerTweaks = activePlayerTweaks,
            PendingPlayerTweaks = pendingPlayerTweaks,
            RecentEvents = incidents.OrderBy(entry => entry.Minute).TakeLast(12).ToList(),
            Stats = extras.Stats,
            LiveStats = extras.LiveStats,
            OpponentLineup = extras.OpponentLineup,
            OpponentShapeNote = extras.OpponentShapeNote,
            Mentality = extras.Mentality,
            AvailableMentalities = extras.AvailableMentalities,
            MentalityDropdownEnabled = extras.MentalityDropdownEnabled,
            ActiveTacticSlot = extras.ActiveTacticSlot,
            TacticSlots = extras.TacticSlots
        };
    }

    /// <summary>
    /// Lightweight main-thread scan for currently injured human-team starters, used by
    /// <see cref="NativeMatchDayFlow.ReadMatchDayFlowOnMainThread"/> to populate <c>InjuryStopPlayer</c>
    /// without running a full squad/tactics capture.
    /// </summary>
    internal static List<LiveMatchInjuredPlayerSnapshot> ReadLiveInjuredPlayersOnMainThread()
    {
        var results = new List<LiveMatchInjuredPlayerSnapshot>();
        try
        {
            var nativeUi = GameMatchPlayback.GetActiveUi();
            var matchPlayers = new Dictionary<string, Dictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
            var humanIsHome = true;
            var minute = 0;

            foreach (var (path, node) in BindingAccess.WalkTree())
            {
                // Keep the injury stop and menu recheck on the same player rows as ReadMatch.
                if (node.Name == "playerinfo" && GameMatchPlayback.TryFindHumanMatchRow(path, out var group, out var slot))
                {
                    if (!matchPlayers.TryGetValue(group, out var rows))
                    {
                        rows = new Dictionary<int, string>();
                        matchPlayers[group] = rows;
                    }
                    rows.TryAdd(slot, path.TrimStart('.'));
                }
                else if (node.Value is { IsNull: false } held)
                {
                    var leaf = path[(path.LastIndexOf('.') + 1)..];
                    if (leaf == "IsHomeTeamHuman")
                        humanIsHome = !string.Equals(BindingAccess.FormatTypedValue(held), "False", StringComparison.OrdinalIgnoreCase);
                    else if (leaf == "MatchTime" && minute == 0)
                        minute = ParseMinute(BindingAccess.FormatTypedValue(held));
                }
            }

            var squad = _cachedSquad.Count > 0 ? _cachedSquad : ReadSquadListOnMainThread();
            var (frameSeverities, _) = GameMatchPlayback.ReadMatchInjuries(
                nativeUi?.m_currentMatchFrame, minute, string.Empty, string.Empty, humanIsHome, squad);

            var newlyBound = false;
            var seenIds = new HashSet<int>();
            var starters = new List<PlayerSnapshot>();
            foreach (var rows in matchPlayers.Values.OrderByDescending(g => g.Count))
            {
                var foundAny = false;
                foreach (var (slot, path) in rows.Where(p => p.Key < 11).OrderBy(p => p.Key))
                {
                    var player = GameMatchPlayback.ReadHumanMatchPlayer(path, slot, squad, ref newlyBound);
                    if (player is null) continue;
                    foundAny = true;
                    starters.Add(player);

                    var bindingSeverity = player.IsInjured
                        ? MatchInjuryRules.ParseMatchInjurySeverity(player.InjuryDescription, null, true)
                        : MatchInjuryRules.SeverityNone;
                    var hasFrame = frameSeverities.TryGetValue(player.PlayerId, out var frameSeverity);
                    var combined = hasFrame
                        ? MatchInjuryRules.MaxSeverity(bindingSeverity, frameSeverity)
                        : bindingSeverity;
                    if (!MatchInjuryRules.IsInjuredSeverity(combined) || !seenIds.Add(player.PlayerId))
                        continue;

                    results.Add(new LiveMatchInjuredPlayerSnapshot
                    {
                        PlayerId = player.PlayerId,
                        Name = player.Name,
                        Position = player.Position,
                        SlotIndex = slot,
                        Condition = player.Condition,
                        Severity = combined,
                        MustSubOff = MatchInjuryRules.IsForcedOffSeverity(combined),
                        Source = hasFrame && !MatchInjuryRules.IsInjuredSeverity(bindingSeverity) ? "commentary" : "binding"
                    });
                }

                if (foundAny) break;
            }
            if (starters.Count is > 0 and < 11 && GameMatchPlayback.IsInMatchTacticsOverlayOpen())
            {
                var tactic = ReadGlobalTeamTactic(ref newlyBound, readScreenRoleHints: false);
                MatchTacticsSelection.AddMissingInjuries(results, squad, tactic.Starters, starters,
                    starters.Where(p => p.HasRedCard).Select(p => p.Name).ToList(), frameSeverities);
            }
        }
        catch { }

        return results
            .OrderByDescending(p => p.MustSubOff)
            .ThenBy(p => p.SlotIndex ?? int.MaxValue)
            .ToList();
    }

    internal static List<MatchTweakOption> ReadIndividualTweakOptions()
    {
        var options = new List<MatchTweakOption>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var entry in Resources.FindObjectsOfTypeAll<FM.UI.TacticalTweakEntry>())
            {
                if (entry is null || !IsIndividualTweak(entry.TweakID.ToString()))
                {
                    continue;
                }

                var id = entry.TweakID.ToString();
                if (!seen.Add(id))
                {
                    continue;
                }

                var name = string.Empty;
                try { name = BindingAccess.ReadTranslation(entry.NameTranslationID); } catch { }
                options.Add(new MatchTweakOption
                {
                    TweakId = id,
                    NumericId = (int)entry.TweakID,
                    DisplayName = string.IsNullOrWhiteSpace(name) ? id : name,
                    Description = string.Empty,
                    ConflictsWith = new List<string>()
                });
            }
        }
        catch
        {
        }

        if (options.Count == 0)
        {
            foreach (var id in new[] { "KeepItSimple", "MakeSomethingHappen", "ExpressYourself", "StickToThePlan",
                         "EngageYourOpponent", "EaseOff" })
            {
                options.Add(new MatchTweakOption { TweakId = id, DisplayName = id });
            }
        }

        return options;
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
        out List<PendingTweakOperation> activePlayers, out List<PendingTweakOperation> pendingPlayers,
        IReadOnlyDictionary<int, int>? tweakRoster = null)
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
                        try { name = BindingAccess.ReadTranslation(entry.NameTranslationID); } catch { }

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

        if (activePlayers.Count > 0 || pendingPlayers.Count > 0)
        {
            tweakRoster ??= ReadTweakRoster(ref newlyBound);
            activePlayers = activePlayers.ConvertAll(row => PlayerTweakState.Identify(row, tweakRoster));
            pendingPlayers = pendingPlayers.ConvertAll(row => PlayerTweakState.Identify(row, tweakRoster));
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

    internal static string? FindHumanMatchTacticPath()
    {
        var candidates = new List<string>();
        foreach (var (path, node) in BindingAccess.WalkTree(50000))
            if (IsMatchTacticNode(path, node)) candidates.Add(path.TrimStart('.'));
        var bound = false;
        return SelectHumanMatchTacticPath(candidates, ref bound);
    }

    private static bool IsMatchTacticNode(string path, IReadOnlyNode node)
    {
        if (!string.Equals(node.Name, "Tactic", StringComparison.OrdinalIgnoreCase) ||
            path.TrimStart('.').StartsWith("fm27ai.", StringComparison.Ordinal))
            return false;
        try { return node.Value?.Get()?.TryCast<FM.UI.MatchTacticReference>() is not null; }
        catch { return false; }
    }

    private static string? SelectHumanMatchTacticPath(List<string> candidates, ref bool bound)
    {
        var team = BindingAccess.TryReadOrBindString("Human.Team.UniqueId", ref bound);
        if (int.TryParse(team, out var id) && id > 0)
        {
            foreach (var path in candidates)
            {
                var candidateTeam = BindingAccess.TryReadOrBindString($"{path}.Team.UniqueId", ref bound);
                if (int.TryParse(candidateTeam, out var candidateId) && candidateId == id)
                    return path;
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

    private static TacticSnapshot ReadTactic(ref bool newlyBound, int[] switchableSlots)
    {
        // 1. Primary path: global Human.Team.Tactic scoped with Boolean=const.True (works on ANY screen in FM27 27.1.1).
        var globalTactic = ReadGlobalTeamTactic(ref newlyBound, switchableSlots: switchableSlots);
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

        string? overallEffectiveness = null;
        var style = header.GetValueOrDefault("TacticalStyle", string.Empty);
        if (!string.IsNullOrWhiteSpace(headerPath))
        {
            var dropdownStyle = BindingAccess.TryReadOrBindString($"{headerPath}.TacticalStyleDropdown.DisplayValue", ref newlyBound);
            if (!string.IsNullOrWhiteSpace(dropdownStyle))
            {
                style = dropdownStyle;
            }

            overallEffectiveness = BindingAccess.TryReadOrBindString($"{headerPath}.TacticalEffectiveness.OverallEffectiveness.MinValue", ref newlyBound);
        }

        var activeSlot = TryParseInt(header.GetValueOrDefault("CurrentTacticSlot")) ??
                         TryParseInt(header.GetValueOrDefault("CurrentSlot")) ?? -1;
        var screenTactic = new TacticSnapshot
        {
            ActiveSlot = activeSlot,
            TacticName = header.GetValueOrDefault("TacticName", header.GetValueOrDefault("Name", string.Empty)),
            TacticalStyle = style,
            Mentality = header.GetValueOrDefault("MentalityString", string.Empty),
            InPossessionFormation = header.GetValueOrDefault("FormationName", string.Empty),
            OutOfPossessionFormation = header.GetValueOrDefault("OOPFormationName", string.Empty),
            OverallEffectiveness = overallEffectiveness,
            Starters = slots.Values.ToList(),
            Bench = bench.Values.ToList(),
            InPossessionRoleOptions = ReadRoleOptions(withoutBall: false),
            OutOfPossessionRoleOptions = ReadRoleOptions(withoutBall: true)
        };
        return ReadPreparedSlots(screenTactic, headerPath!, ref newlyBound, switchableSlots);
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
            ActiveSlot = int.TryParse(currentSlotRaw, out var slotNum) ? slotNum : -1,
            TacticName = tacticName,
            TacticalStyle = style,
            Mentality = mentality,
            InPossessionFormation = ipFormation,
            OutOfPossessionFormation = oopFormation,
            OverallEffectiveness = overallEff
        };
    }

    private static TacticSnapshot ReadPreparedSlots(TacticSnapshot tactic, string path, ref bool bound,
        IReadOnlyCollection<int>? switchableSlots = null)
    {
        var count = TryParseInt(BindingAccess.TryReadOrBindString($"{path}.TacticCount", ref bound));
        var rows = new (string? Name, bool? Valid)[3];
        for (var i = 0; i < rows.Length; i++)
        {
            var prefix = $"{path}.TacticSlot{i + 1}";
            var name = BindingAccess.TryReadOrBindString(prefix + "Name", ref bound);
            var flag = BindingAccess.TryReadOrBindString(prefix + "Valid", ref bound);
            rows[i] = (name, bool.TryParse(flag, out var valid) ? valid : null);
        }
        return TacticSlotRules.Resolve(tactic, count is >= 0 and <= 3 ? count : null, rows,
            switchableSlots ?? Array.Empty<int>());
    }

    private static TacticSnapshot ReadGlobalTeamTactic(ref bool newlyBound, bool readScreenRoleHints = true,
        int[]? switchableSlots = null)
    {
        var screenRoleHints = readScreenRoleHints
            ? HarvestRoleNamesFromUiAndBindings()
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var header = ReadGlobalTacticHeader(ref newlyBound);
        var ipTac = $"fm27ai.g{_pullGen}.tactic.ip.team.Tactic";
        header = ReadPreparedSlots(header, ipTac, ref newlyBound, switchableSlots);
        var starters = new List<TacticSlotSnapshot>();
        var bench = new List<TacticSlotSnapshot>();

        for (var i = 0; i < PreMatchSelection.SlotCount; i++)
        {
            var st = BindLineupSlot(i, ref newlyBound);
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
            Starters = starters,
            Bench = bench,
            InPossessionRoleOptions = ReadRoleOptions(withoutBall: false),
            OutOfPossessionRoleOptions = ReadRoleOptions(withoutBall: true)
        };
    }

    internal static PreMatchSelection ReadPreMatchSelection(out bool newlyBound)
    {
        newlyBound = false;
        var (players, _) = ReadSquadAndIndividualTraining(ref newlyBound, allowScreenFallback: false, lineupOnly: true);
        return new PreMatchSelection(ReadSelectionIds(ref newlyBound), players);
    }

    internal static IReadOnlyDictionary<int, int> ReadTweakRoster(ref bool newlyBound)
    {
        var binding = false;
        var selection = ReadSelectionIds(ref binding);
        // A named substitute whose ID has not loaded is not a vacant seat.
        var incomplete = false;
        for (var i = 11; i < PreMatchSelection.SlotCount && !binding; i++)
        {
            if (selection.ContainsKey(i)) continue;
            var namePath = BindLineupSlot(i, ref binding) + ".PlayerFromTeamSelectionIndex.Name";
            if (string.IsNullOrWhiteSpace(BindingAccess.TryReadOrBindString(namePath, ref binding))) continue;
            incomplete = true;
            break;
        }
        newlyBound |= binding;
        return binding || incomplete ? new Dictionary<int, int>() : PlayerTweakState.MatchRoster(selection);
    }

    private static IReadOnlyDictionary<int, int> ReadSelectionIds(ref bool newlyBound)
    {
        var slots = new Dictionary<int, int>();
        for (var i = 0; i < PreMatchSelection.SlotCount; i++)
        {
            var path = BindLineupSlot(i, ref newlyBound) + ".PlayerFromTeamSelectionIndex.UniqueId";
            if (TryParseInt(BindingAccess.TryReadOrBindString(path, ref newlyBound)) is int id && id > 0)
                slots[i] = id;
        }
        return slots;
    }

    internal static string BindLineupSlot(int slot, ref bool newlyBound)
    {
        var scope = $"fm27ai.g{_pullGen}.tactic.slot{slot}";
        BindingAccess.TryCopyNode($"{scope}.Boolean", "const.True", ref newlyBound);
        BindingAccess.TryCopyNode($"{scope}.team", "Human.Team", ref newlyBound);
        BindingAccess.TrySetIntNode($"{scope}.TeamSelectionIndex", slot);
        return $"{scope}.team.Tactic";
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

        // The two columns have independent role IDs, including several identical numbers.
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.TryCast<StreamedTable>() is not { } table || table.m_columns is not { } columns ||
                !NativeUiTableHelper.IsShown(table)) continue;
            for (var i = 0; i < columns.Count; i++)
            {
                var column = columns[i];
                if (column?.ColumnID is not ("ip-role" or "oop-role") || column.Cells is not { } cells) continue;
                var phase = column.ColumnID == "oop-role" ? "oop:" : "ip:";
                for (var j = 0; j < cells.Count; j++)
                {
                    var menu = cells[j]?.Q<SIDropdown>();
                    if (menu?.panel is null || !NativeUiTableHelper.IsShown(menu)) continue;
                    if (menu.m_choices is not { Count: > 0 }) menu.LazyBindChoices();
                    if (menu.m_choices is not { } choices) continue;
                    for (var k = 0; k < choices.Count; k++)
                    {
                        var (bit, label) = ExtractRoleBitAndLabel(choices[k]);
                        if (!string.IsNullOrWhiteSpace(bit) && !string.IsNullOrWhiteSpace(label))
                            RoleNameCache[phase + bit] = label;
                    }
                }
            }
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
                    }

                    if (!string.IsNullOrWhiteSpace(idx)) hints[$"slot:{idx}:ip"] = pretty;
                }

                if (fields.TryGetValue("OOPRoleName", out var oopName) && !string.IsNullOrWhiteSpace(oopName))
                {
                    var pretty = FormatRoleCodeName(oopName);
                    if (fields.TryGetValue("OOPRole", out var oopBit) && !string.IsNullOrWhiteSpace(oopBit))
                    {
                        hints["oop:" + oopBit] = pretty;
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

    internal static (int Slot, bool InPossession)? ReadRoleContext(SIDropdown dropdown)
    {
        try
        {
            var events = dropdown.SelectionEvents?.Events;
            if (events is null) return null;
            for (var i = 0; i < events.Length; i++)
            {
                if (events[i]?.TryCast<FM.UI.RoleOptionEventContext>() is not { } context) continue;
                context.BindDataBeforeQueue();
                if (int.TryParse(BindingAccess.FormatTypedValue(context.m_selectionIndex), out var slot) &&
                    slot is >= 0 and < 11 &&
                    bool.TryParse(BindingAccess.FormatTypedValue(context.m_inPossession), out var ip))
                    return (slot, ip);
            }
        }
        catch { }
        return null;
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

        var phase = isOop ? "oop:" : "ip:";
        var bits = ReadRoleBits(rawRole);
        if (bits > 0 && RoleNameCache.TryGetValue(phase + bits, out var localized)) return localized;
        if (screenHints.TryGetValue(phase + rawRole, out var hint)) return hint;
        if (bits > 0)
        {
            var code = isOop ? Enum.GetName((FM.UI.OutOfPossessionRole)bits)
                : Enum.GetName((FM.UI.InPossessionRole)bits);
            if (code is not null) return FormatRoleCodeName(code);
        }
        return screenHints.GetValueOrDefault($"slot:{slotIndex}:{(isOop ? "oop" : "ip")}", FormatRoleCodeName(rawRole));
    }

    internal static ulong ReadRoleBits(string? value)
    {
        const ulong duties = (ulong)(FM.UI.InPossessionRole.DefendDuty | FM.UI.InPossessionRole.SupportDuty |
            FM.UI.InPossessionRole.AttackDuty | FM.UI.InPossessionRole.DefendStopperDuty |
            FM.UI.InPossessionRole.DefendCoveringDuty | FM.UI.InPossessionRole.FloatDuty);
        return ulong.TryParse(value, out var raw) ? raw & ~duties : 0;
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

    internal static Dictionary<ulong, string> ReadSlotRoleChoices(string path, bool withoutBall)
    {
        var options = new Dictionary<ulong, string>();
        var list = BindingAccess.TryGetValueList(BindingAccess.TryGetValue(path));
        if (list is null) return options;
        for (var i = 0; i < list.Count; i++)
        {
            var (bit, label) = ExtractRoleBitAndLabel(list[i]);
            if (!ulong.TryParse(bit, out var code) || code == 0) continue;
            options[code] = label ?? bit!;
            if (!string.IsNullOrWhiteSpace(label))
                RoleNameCache[(withoutBall ? "oop:" : "ip:") + code] = label;
        }
        return options;
    }

    internal static List<RoleOptionSnapshot> ReadRoleOptions(bool withoutBall)
    {
        var options = new List<RoleOptionSnapshot>();
        var values = withoutBall ? Enum.GetValues(typeof(FM.UI.OutOfPossessionRole)) : Enum.GetValues(typeof(FM.UI.InPossessionRole));
        foreach (var raw in values)
        {
            var number = Convert.ToUInt64(raw);
            var name = Enum.GetName(withoutBall ? typeof(FM.UI.OutOfPossessionRole) : typeof(FM.UI.InPossessionRole), raw);
            if (number == 0 || string.IsNullOrWhiteSpace(name) ||
                name.Contains("Duty", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("NoRole", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("None", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var phaseKey = (withoutBall ? "oop:" : "ip:") + number;
            var label = RoleNameCache.TryGetValue(phaseKey, out var cached) ? cached : FormatRoleCodeName(name);
            options.Add(new RoleOptionSnapshot { Code = number.ToString(), Label = label });
        }

        return options.OrderBy(o => o.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static bool TryResolveRoleMask(string wanted, bool withoutBall, out ulong mask)
    {
        mask = 0;
        var type = withoutBall ? typeof(FM.UI.OutOfPossessionRole) : typeof(FM.UI.InPossessionRole);
        var normalized = NormalizeRoleText(wanted);
        foreach (var option in ReadRoleOptions(withoutBall))
        {
            var code = ulong.Parse(option.Code);
            var name = Enum.GetName(type, Enum.ToObject(type, code))!;
            if (wanted.Trim() == option.Code || NormalizeRoleText(option.Label) == normalized ||
                NormalizeRoleText(name) == normalized || NormalizeRoleText(FormatRoleCodeName(name)) == normalized)
            {
                mask = code;
                return true;
            }
        }
        return false;
    }

    private static string NormalizeRoleText(string text) =>
        new string((text ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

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

    internal sealed record PortalUnread(int? Count, int? HumanCount, int? RowCount,
        List<Dictionary<string, string>> Rows)
    {
        public string Describe() =>
            $"portalUnread={Count?.ToString() ?? "unknown"}; humanUnread={HumanCount?.ToString() ?? "unknown"}; portalRows={RowCount?.ToString() ?? "unknown"}";
    }

    internal static PortalUnread ReadPortalUnreadOnMainThread(ref bool newlyBound)
    {
        var human = BindingAccess.ReadNumericValue(
            BindingAccess.TryGetOrBindValue("Human.NumberUnreadMessages", ref newlyBound));
        int? total = null;
        var rows = PullDynamicRows("Human.HumanPortalUnreadMessages",
            new[] { "UniqueId", "NewsItemHasBeenRead", "NewsTitleString", "CanRespond", "NewsItemIsPriority", "NewsHasResponded" },
            ref newlyBound, maxItems: 100, reportCount: count => total = count);
        var flags = rows.Select(row => (row.GetValueOrDefault("UniqueId"),
            bool.TryParse(row.GetValueOrDefault("NewsItemHasBeenRead"), out var read) ? read : (bool?)null)).ToArray();
        return new PortalUnread(InboxMessageReadRules.UnreadCount(human, total, flags), human, total, rows);
    }

    internal static List<(string MessageId, string Subject, bool CanRespond)> ReadPendingHumanUnreadMessagesOnMainThread()
    {
        var pending = new List<(string, string, bool)>();
        try
        {
            var newlyBound = false;
            foreach (var listPath in new[] { "Human.HumanPortalUnreadMessages", "Human.HumanPortalNewMessages" })
            {
                foreach (var row in PullDynamicRows(listPath,
                             new[] { "UniqueId", "NewsTitleString", "NewsItemHasBeenRead", "CanRespond" }, ref newlyBound, maxItems: 12))
                {
                    if (string.Equals(row.GetValueOrDefault("NewsItemHasBeenRead"), "True", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var id = row.GetValueOrDefault("UniqueId");
                    if (!InboxMessageReadRules.IsMessageId(id) ||
                        pending.Any(entry => string.Equals(entry.Item1, id, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    pending.Add((id, FirstNonEmpty(row, "NewsTitleString"),
                        string.Equals(row.GetValueOrDefault("CanRespond"), "True", StringComparison.OrdinalIgnoreCase)));
                }
            }
        }
        catch { }

        try
        {
            // The inbox scan also sees messages the portal lists do not expose; keep only real message ids.
            foreach (var item in NativeInboxAndTalk.ReadInboxListOnMainThread("unread", 25).Messages)
            {
                if (!item.IsUnread || !long.TryParse(item.MessageId, out _))
                    continue;
                if (pending.Any(entry => string.Equals(entry.Item1, item.MessageId, StringComparison.OrdinalIgnoreCase)))
                    continue;
                pending.Add((item.MessageId, item.Subject, item.HasActionButtons));
            }
        }
        catch { }

        return pending;
    }

    internal static GlobalAlertsSnapshot ReadGlobalAlerts(ref bool newlyBound)
    {
        var alerts = new GlobalAlertsSnapshot();
        if (!CaptureLightHeaderOnMainThread().Save.IsLoaded)
        {
            return alerts;
        }

        var portal = ReadPortalUnreadOnMainThread(ref newlyBound);
        var unread = portal.HumanCount ?? 0;
        var portalUnread = portal.Count ?? 0;
        var daysUntilYouthIntake = BindingAccess.ReadNumericValue(
            BindingAccess.TryGetOrBindValue("Human.Club.DaysUntilYouthIntake", ref newlyBound)) ?? 0;
        var availableForTraining = BindingAccess.ReadNumericValue(
            BindingAccess.TryGetOrBindValue("Human.Team.PlayersAvailableForTraining", ref newlyBound)) ?? 0;
        var customScheduleName = BindingAccess.TryReadOrBindString("Human.CustomTrainingSchedule.Name", ref newlyBound);
        var developmentLoanReport = BindingAccess.TryReadOrBindString(
            "Human.Club.DevelopmentPlayersOnLoanReportText", ref newlyBound);

        var unreadItems = new List<InboxMessageSnapshot>();
        foreach (var row in PullDynamicRows("Human.HumanPortalUnreadMessages",
                     new[] { "UniqueId", "NewsTitleString", "DynamicTitle", "HeadlineSubTitle", "NewsBodyString",
                         "NewsPersonSender.Name", "NewsPersonSenderTeam.Name", "MediaNewsCategory",
                         "NewsItemIsImportant", "NewsItemIsPriority", "NewsItemHasBeenRead", "Date" },
                     ref newlyBound, maxItems: 12))
        {
            var subject = FirstNonEmpty(row, "NewsTitleString", "DynamicTitle", "HeadlineSubTitle", "NewsBodyString");
            if (string.IsNullOrWhiteSpace(subject))
            {
                continue;
            }

            unreadItems.Add(new InboxMessageSnapshot
            {
                MessageId = row.GetValueOrDefault("UniqueId"),
                Subject = subject,
                Sender = FirstNonEmpty(row, "NewsPersonSender.Name", "NewsPersonSenderTeam.Name", "Sender", "From", "Author"),
                Preview = FirstNonEmpty(row, "NewsBodyString", "HeadlineSubTitle", "Preview", "Body"),
                Category = FirstNonEmpty(row, "MediaNewsCategory", "Category", "Type"),
                IsUnread = !string.Equals(row.GetValueOrDefault("NewsItemHasBeenRead"), "True", StringComparison.OrdinalIgnoreCase),
                IsImportant = ReadInboxImportance(row)
            });
        }

        var seenSubjects = unreadItems.Select(item => item.Subject).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in PullDynamicRows("Human.HumanPortalNewMessages",
                     new[] { "UniqueId", "NewsTitleString", "DynamicTitle", "HeadlineSubTitle", "NewsBodyString",
                         "NewsPersonSender.Name", "NewsPersonSenderTeam.Name", "MediaNewsCategory",
                         "NewsItemIsImportant", "NewsItemIsPriority", "NewsItemHasBeenRead", "Date" },
                     ref newlyBound, maxItems: 12))
        {
            var subject = FirstNonEmpty(row, "NewsTitleString", "DynamicTitle", "HeadlineSubTitle", "NewsBodyString");
            if (string.IsNullOrWhiteSpace(subject) || !seenSubjects.Add(subject))
            {
                continue;
            }

            unreadItems.Add(new InboxMessageSnapshot
            {
                MessageId = row.GetValueOrDefault("UniqueId"),
                Subject = subject,
                Sender = FirstNonEmpty(row, "NewsPersonSender.Name", "NewsPersonSenderTeam.Name"),
                Preview = FirstNonEmpty(row, "NewsBodyString", "HeadlineSubTitle"),
                Category = FirstNonEmpty(row, "MediaNewsCategory"),
                IsUnread = !string.Equals(row.GetValueOrDefault("NewsItemHasBeenRead"), "True", StringComparison.OrdinalIgnoreCase),
                IsImportant = ReadInboxImportance(row)
            });
        }

        var injuries = new List<InjuryAlertSnapshot>();
        foreach (var row in PullDynamicRows("Human.Team.CurrentInjuryList",
                     new[] { "Name", "UniqueId", "CurrentInjury.InjuryDescription", "CurrentInjury.InjuryDate",
                         "CurrentInjury.InjuryDurationLong", "CurrentInjury.InjuryReturnDays" },
                     ref newlyBound, maxItems: 30))
        {
            var name = FirstNonEmpty(row, "Name");
            if (string.IsNullOrWhiteSpace(name)) continue;

            var days = TryParseInt(FirstNonEmpty(row, "CurrentInjury.InjuryReturnDays"));
            injuries.Add(new InjuryAlertSnapshot
            {
                PlayerId = ParseInt(FirstNonEmpty(row, "UniqueId")),
                PlayerName = name,
                Description = FirstNonEmpty(row, "CurrentInjury.InjuryDescription"),
                InjuryDate = ReadPackedIsoDate(row.GetValueOrDefault("CurrentInjury.InjuryDate")),
                ExpectedReturn = row.GetValueOrDefault("CurrentInjury.InjuryDurationLong"),
                DaysOut = days is >= 0 ? days : null
            });
        }

        var bans = new List<BanAlertSnapshot>();
        foreach (var row in PullDynamicRows("Human.Team.AllCompsActiveBans",
                     new[] { "Player.Name", "Player.UniqueId", "BanScope.Competition.Name", "BanScope.BanScopeString",
                         "ActiveBanReason", "ActiveBanMatchesRemaining", "ActiveBanDaysRemaining" },
                     ref newlyBound, maxItems: 20))
        {
            var name = FirstNonEmpty(row, "Player.Name");
            if (string.IsNullOrWhiteSpace(name)) continue;

            var matches = TryParseInt(FirstNonEmpty(row, "ActiveBanMatchesRemaining"));
            var days = TryParseInt(FirstNonEmpty(row, "ActiveBanDaysRemaining"));
            bans.Add(new BanAlertSnapshot
            {
                PlayerId = ParseInt(FirstNonEmpty(row, "Player.UniqueId")),
                PlayerName = name,
                Competition = FirstNonEmpty(row, "BanScope.Competition.Name"),
                Scope = row.GetValueOrDefault("BanScope.BanScopeString"),
                Description = FirstNonEmpty(row, "ActiveBanReason"),
                MatchesRemaining = matches is >= 0 ? matches.Value.ToString() : null,
                DaysRemaining = days is > 0 ? days : null
            });
        }

        var loans = new List<LoanPlayerSnapshot>();
        foreach (var row in PullDynamicRows("Human.Club.PlayersOutOnLoan",
                     new[] { "Name", "UniqueId", "Age", "PositionCombinedString", "LoanClub.Name",
                         "LoanContract.StartDate", "LoanContract.EndDate", "LoanAppearances",
                         "LoanGoals", "LoanAssists", "LoanAverageRating" },
                     ref newlyBound, maxItems: 30))
        {
            var name = FirstNonEmpty(row, "Name");
            if (string.IsNullOrWhiteSpace(name)) continue;

            var path = row["_row"];
            var comments = BindingAccess.TryPullList($"{path}.LoanReportComments", $"{path}.assistantLoanComments",
                new[] { "DisplayValue" }, ref newlyBound, maxItems: 8)
                .Select(comment => FirstNonEmpty(comment, "DisplayValue"))
                .Where(comment => !string.IsNullOrWhiteSpace(comment)).Distinct(StringComparer.Ordinal).ToList();
            var appearances = TryParseInt(FirstNonEmpty(row, "LoanAppearances"));
            var goals = TryParseInt(FirstNonEmpty(row, "LoanGoals"));
            var assists = TryParseInt(FirstNonEmpty(row, "LoanAssists"));
            var ratingText = FirstNonEmpty(row, "LoanAverageRating");
            var rating = appearances is > 0 && double.TryParse(ratingText, out var average) && average > 0
                ? ratingText : null;
            var english = IsEnglishGame;
            var summary = new[]
            {
                appearances is >= 0 ? (english ? $"Appearances {appearances}" : $"出场 {appearances}") : null,
                goals is >= 0 ? (english ? $"Goals {goals}" : $"进球 {goals}") : null,
                assists is >= 0 ? (english ? $"Assists {assists}" : $"助攻 {assists}") : null,
                rating is not null ? (english ? $"Rating {rating}" : $"评分 {rating}") : null
            }.OfType<string>();

            loans.Add(new LoanPlayerSnapshot
            {
                PlayerId = ParseInt(FirstNonEmpty(row, "UniqueId")),
                Name = name,
                LoanClub = FirstNonEmpty(row, "LoanClub.Name"),
                Position = FirstNonEmpty(row, "PositionCombinedString"),
                Age = ParseInt(FirstNonEmpty(row, "Age")),
                StartDate = ReadPackedIsoDate(row.GetValueOrDefault("LoanContract.StartDate")),
                EndDate = ReadPackedIsoDate(row.GetValueOrDefault("LoanContract.EndDate")),
                Appearances = appearances is >= 0 ? appearances : null,
                Goals = goals is >= 0 ? goals : null,
                Assists = assists is >= 0 ? assists : null,
                AverageRating = rating,
                ReportComments = comments,
                ReportSummary = string.Join(" · ", comments.Concat(summary))
            });
        }

        var onesToWatch = new List<PlayerSnapshot>();
        foreach (var row in PullDynamicRows("Human.Club.DevelopmentPlayersOnesToWatch",
                     new[] { "Name", "UniqueId", "Age", "PositionCombinedString", "BestRole", "Personality",
                         "Fatigue", "OverallInjuryRisk" },
                     ref newlyBound, maxItems: 20))
        {
            var name = FirstNonEmpty(row, "Name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            onesToWatch.Add(new PlayerSnapshot
            {
                PlayerId = ParseInt(FirstNonEmpty(row, "UniqueId")),
                Name = name,
                Age = ParseInt(FirstNonEmpty(row, "Age")),
                Position = FirstNonEmpty(row, "PositionCombinedString"),
                BestRole = FirstNonEmpty(row, "BestRole"),
                Personality = FirstNonEmpty(row, "Personality"),
                Fatigue = TryParseInt(FirstNonEmpty(row, "Fatigue")),
                OverallInjuryRisk = TryParseInt(FirstNonEmpty(row, "OverallInjuryRisk")),
                IsYouthProspect = true
            });
        }

        var debts = new List<string>();
        foreach (var row in PullDynamicRows("Human.Club.DebtsAndLoansData",
                     new[] { "Title", "RemainingDebt", "OriginalDebt", "PayablePerMonth", "Interest",
                         "StartDate", "EndDate", "Name", "Description", "Amount", "Value", "DisplayValue",
                         "Type", "DebtType", "RemainingAmount" },
                     ref newlyBound, maxItems: 12))
        {
            var text = FirstNonEmpty(row, "Title", "Name", "Description", "DebtType", "Type");
            var remaining = FirstNonEmpty(row, "RemainingDebt", "DisplayValue", "Amount", "Value", "RemainingAmount");
            var monthly = FirstNonEmpty(row, "PayablePerMonth");
            var interest = FirstNonEmpty(row, "Interest");
            var endRaw = FirstNonEmpty(row, "EndDate");
            var end = BindingAccess.ParsePackedDate(endRaw)?.Day.ToString("yyyy-MM-dd") ?? endRaw;
            var details = string.Join(" · ", new[]
            {
                text,
                remaining is { Length: > 0 } ? $"剩余 {remaining}" : null,
                monthly is { Length: > 0 } ? $"月付 {monthly}" : null,
                interest is { Length: > 0 } ? $"利息 {interest}" : null,
                end is { Length: > 0 } ? $"到期 {end}" : null
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
            if (!string.IsNullOrWhiteSpace(details))
            {
                debts.Add(details);
            }
        }

        var targets = new List<TransferTargetSnapshot>();
        foreach (var row in PullDynamicRows("Human.Club.DofTransferTargets.DOfOffersList",
                     new[] { "Person.Name", "Person.UniqueId", "Person.PositionCombinedString", "Player.Name",
                         "Player.UniqueId", "Player.PositionCombinedString", "Name", "UniqueId",
                         "PositionCombinedString", "PriorityString", "Priority", "MaxTransferOfferString",
                         "TransferOfferStatusString", "TransferValueRangeString", "DofText" },
                     ref newlyBound, maxItems: 30))
        {
            var name = FirstNonEmpty(row, "Person.Name", "Player.Name", "Name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            targets.Add(new TransferTargetSnapshot
            {
                PlayerId = ParseInt(FirstNonEmpty(row, "Person.UniqueId", "Player.UniqueId", "UniqueId")),
                Name = name,
                Position = FirstNonEmpty(row, "Person.PositionCombinedString", "Player.PositionCombinedString", "PositionCombinedString"),
                ValueText = FirstNonEmpty(row, "MaxTransferOfferString", "TransferValueRangeString"),
                Priority = FirstNonEmpty(row, "PriorityString", "Priority", "TransferOfferStatusString")
            });
        }

        var calendar = NativeTrainingCalendar.Read(_lastKnownDate, ref newlyBound);
        var missing = new List<string>();
        if (unreadItems.Count == 0 && unread > 0)
        {
            missing.Add("收件箱未读计数可读，但消息正文需打开门户收件箱。");
        }

        if (targets.Count == 0)
        {
            missing.Add("招募目标列表为空；完整外部候选库需在招募页浏览。");
        }

        if (calendar.Count == 0)
        {
            missing.Add("训练日历未返回可解析课次；可在训练页核对周课表。");
        }

        return alerts with
        {
            UnreadMessages = unread,
            PortalUnreadMessages = portalUnread,
            UnreadMessageItems = unreadItems,
            Injuries = injuries,
            Bans = bans,
            PlayersOutOnLoan = loans,
            DevelopmentOnesToWatch = onesToWatch,
            PlayerTargets = targets,
            DebtsAndLoans = debts,
            DaysUntilYouthIntake = daysUntilYouthIntake,
            PlayersAvailableForTraining = availableForTraining,
            DevelopmentLoanReportText = developmentLoanReport,
            CustomTrainingScheduleName = customScheduleName,
            TrainingCalendarSummary = calendar.Count == 0
                ? null
                : $"{calendar.Count(s => s.IsMatchSlot)} 场比赛 · {calendar.Count(s => !s.IsMatchSlot)} 个训练课次",
            CalendarSessions = calendar,
            MissingDataNotes = missing
        };
    }

    private static List<Dictionary<string, string>> PullDynamicRows(string listPath, IReadOnlyList<string> props,
        ref bool newlyBound, int maxItems, System.Action<int>? reportCount = null)
    {
        var target = $"fm27ai.g{_pullGen}.alerts.{Math.Abs(listPath.GetHashCode())}";
        return BindingAccess.TryPullList(listPath, target, props, ref newlyBound, maxItems: maxItems, reportCount: reportCount);
    }

    private static bool? ReadInboxImportance(IReadOnlyDictionary<string, string> row)
    {
        var priority = bool.TryParse(row.GetValueOrDefault("NewsItemIsPriority"), out var isPriority);
        var important = bool.TryParse(row.GetValueOrDefault("NewsItemIsImportant"), out var isImportant);
        return isPriority || isImportant ? true : priority && important ? false : null;
    }

    private static string? ReadContractExpiry(IReadOnlyDictionary<string, string> fields)
    {
        var date = ReadPackedIsoDate(fields.GetValueOrDefault("FullContract.EndDate"));
        if (date is not null && !date.StartsWith("1900-", StringComparison.Ordinal)) return date;
        var description = fields.GetValueOrDefault("FullContract.EndDateDescription");
        return string.IsNullOrWhiteSpace(description) || description.Contains("1900", StringComparison.Ordinal)
            ? null : description;
    }

    private static string? ReadPackedIsoDate(string? text) =>
        BindingAccess.ParsePackedDate(text)?.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static string FirstNonEmpty(IReadOnlyDictionary<string, string> row, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (row.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return string.Empty;
    }

    internal static object DiagnoseCalendarOnMainThread(out bool newlyBound)
    {
        var header = CaptureLightHeaderOnMainThread();
        newlyBound = false;
        var global = header.Save.IsLoaded ? NativeTrainingCalendar.Read(header.CurrentDate, ref newlyBound) : new List<TrainingSessionSlot>();
        return new
        {
            header.ActiveScreen,
            header.CurrentDate,
            global,
            visible = GameActionExecutor.ReadNativeTrainingCalendar(header.CurrentDate)
        };
    }

    internal static ScreenContextSnapshot ReadScreenContext(ref bool newlyBound)
    {
        var header = CaptureLightHeaderOnMainThread();
        if (header.Match.IsDuringMatch)
        {
            return new ScreenContextSnapshot { Kind = "MatchDay", ScreenTitle = header.ActiveScreen };
        }

        if (header.Save.IsLoaded)
        {
            var card = TryReadOpenPlayerCard(ref newlyBound);
            if (card is not null)
            {
                var enriched = card.PlayerId > 0 ? EnrichWithOmniscientProfile(card, ref newlyBound) : null;
                return new ScreenContextSnapshot
                {
                    Kind = "PlayerCard",
                    ScreenTitle = "Player Report",
                    FocusPlayer = enriched,
                    VisiblePlayers = enriched is null ? new() : new List<PlayerSnapshot> { enriched },
                    NavigationHint = "Player card open: hidden attributes and positional abilities are read directly."
                };
            }
        }

        var training = GameActionExecutor.TrainingCalendarControls();
        if (training.Count > 0)
        {
            return new ScreenContextSnapshot
            {
                Kind = "TrainingCalendar",
                ScreenTitle = "Training Calendar",
                TrainingWeekLabel = training.Select(t => t.Slot.Date).Where(d => !string.IsNullOrWhiteSpace(d))
                    .OrderBy(d => d, StringComparer.Ordinal).FirstOrDefault(),
                NavigationHint = "Training calendar open: match, recovery and locked slots must be preserved."
            };
        }

        if (header.Save.IsLoaded)
        {
            var recruitment = ReadVisibleRecruitmentPlayers(header.Squad, ref newlyBound);
            if (recruitment.Count > 0)
            {
                var visible = new List<PlayerSnapshot>();
                foreach (var player in recruitment.Take(6))
                {
                    visible.Add(EnrichWithOmniscientProfile(player, ref newlyBound));
                }
                return new ScreenContextSnapshot
                {
                    Kind = "Recruitment",
                    ScreenTitle = "Recruitment",
                    VisiblePlayers = visible,
                    FocusPlayer = visible.FirstOrDefault(),
                    NavigationHint = "Recruitment list open: omniscient profiles are available for visible rows."
                };
            }

            var staff = ReadVisibleRecruitmentStaff(new List<StaffMemberSnapshot>(), ref newlyBound);
            if (staff.Count > 0)
            {
                return new ScreenContextSnapshot
                {
                    Kind = "StaffDatabase",
                    ScreenTitle = "Staff Database",
                    VisibleStaffNames = staff.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Take(8).ToList(),
                    NavigationHint = "Staff database open: current staff coverage is read globally."
                };
            }
        }

        return new ScreenContextSnapshot { Kind = "None", ScreenTitle = header.ActiveScreen };
    }

    private static TrainingSnapshot ReadTraining(
        List<IndividualTrainingRecord> individualPlans,
        int matchesThisWeek,
        List<TrainingSessionSlot> upcomingMatchSlots,
        List<TrainingSessionSlot> globalCalendar,
        ref bool newlyBound)
    {
        var nativeSchedule = GameActionExecutor.ReadNativeTrainingCalendar(_lastKnownDate);
        var schedule = new List<TrainingSessionSlot>(nativeSchedule.Count > 0 ? nativeSchedule : globalCalendar);

        foreach (var (_, node) in schedule.Count == 0 ? BindingAccess.WalkTree(45000) : Enumerable.Empty<(string, IReadOnlyNode)>())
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
            IndividualPlans = individualPlans,
            TeamIntensitySettings = NativeTrainingIntensity.ReadSettings(ref newlyBound)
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
        var openCard = TryReadOpenPlayerCard(ref newlyBound);
        if (openCard is { PlayerId: > 0 } && !squad.Any(p => p.PlayerId == openCard.PlayerId))
        {
            candidates.Add(openCard);
        }

        // Capture visible recruitment player database rows (scoped strictly to rows rendered in active game UI).
        foreach (var candidate in ReadVisibleRecruitmentPlayers(squad, ref newlyBound))
        {
            if (!candidates.Any(existing => existing.PlayerId == candidate.PlayerId))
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

    internal static List<PlayerSnapshot> ReadVisibleRecruitmentPlayers(List<PlayerSnapshot> squad, ref bool newlyBound)
    {
        var results = new List<PlayerSnapshot>();
        var visibleTexts = CollectVisibleGameTextElements();
        if (visibleTexts.Count == 0)
        {
            return results;
        }

        var seenKeys = new HashSet<int>();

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

            var id = ParseInt(BindingAccess.TryReadOrBindString($"{itemPath}.binding.UniqueId", ref newlyBound));
            // Only the row's own person binding identifies the player. Other descendants include clubs.
            if (id <= 0) continue;
            if (squad.Any(p => p.PlayerId == id) || !seenKeys.Add(id))
            {
                continue;
            }
            if (BindingAccess.TryGetValue($"{itemPath}.binding")?.Get()?.TryCast<FM.UI.PersonReference>() is not null)
            {
                SquadRowPaths[id] = $"{itemPath}.binding";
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
                ScoutGrade = BindingAccess.TryReadOrBindString($"{itemPath}.binding.ShortScoutRecommendation", ref newlyBound),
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
            return new AttributeValue { Name = label, TextDescription = $"{min / 4.0:0.##}★" };
        }

        return new AttributeValue
        {
            Name = label,
            TextDescription = hasMin && hasMax ? $"{min / 4.0:0.##}-{max / 4.0:0.##}★"
                : hasMin ? $">={min / 4.0:0.##}★" : $"<={max / 4.0:0.##}★"
        };
    }

    private static PlayerSnapshot? TryReadOpenPlayerCard(ref bool newlyBound)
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
                    if (id == 0 && BindingAccess.Bindings is { } bindings)
                    {
                        var key = cur.Key;
                        var path = bindings.GetPathDebug(ref key)?.TrimStart('.');
                        if (!string.IsNullOrWhiteSpace(path))
                            id = ParseInt(BindingAccess.TryReadOrBindString($"{path}.UniqueId", ref newlyBound));
                    }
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

    internal static StaffOverviewSnapshot ReadStaff(ref bool newlyBound)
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

        // Recruitment staff can appear after the first 40 rows, including newly hired analysts.
        int? staffSourceCount = null;
        var staffRows = BindingAccess.TryPullList(
            "Human.Team.StaffAllList",
            $"fm27ai.g{_pullGen}.staff",
            new[]
            {
                "UniqueId",
                "Name",
                "JobString",
                "FullContract.ContractType.DisplayValue",
                "FullContract.Wage.DisplayValue"
            },
            ref newlyBound,
            contextFromPaths: staffCtx,
            maxItems: int.MaxValue, reportCount: count => staffSourceCount = count);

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
            StaffSourceCount = staffSourceCount,
            CurrentStaff = currentStaff,
            CandidateStaff = candidateStaff,
            CategoryCoverage = coverage,
            StaffBudgetSummary = feedbackParts.Count > 0 ? string.Join(" | ", feedbackParts) : null
        };
    }

    internal static List<StaffMemberSnapshot> ReadVisibleRecruitmentStaff(
        List<StaffMemberSnapshot> currentStaff,
        ref bool newlyBound)
    {
        var results = new List<StaffMemberSnapshot>();
        var visibleTexts = CollectVisibleGameTextElements();
        if (visibleTexts.Count == 0)
        {
            return results;
        }

        var seen = new HashSet<(int, string)>();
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

            var id = ParseInt(BindingAccess.TryReadOrBindString($"{itemPath}.binding.UniqueId", ref newlyBound));
            if ((id > 0 && currentStaff.Any(s => s.StaffId == id)) || !seen.Add((id, name)))
                continue;

            var job = FindDescendantString(node, "JobString", 100);
            if (string.IsNullOrWhiteSpace(job) || job == "-")
                job = BindingAccess.TryReadOrBindString($"{itemPath}.binding.PreferredJob.JobString", ref newlyBound);
            job ??= string.Empty;
            var wage = BindingAccess.TryReadOrBindString($"{itemPath}.binding.FullContract.Wage.DisplayValue", ref newlyBound);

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
        if (lower.Contains("scout") || lower.Contains("recruit") || lower.Contains("球探") || lower.Contains("招募") || lower.Contains("引援") || lower.Contains("总监"))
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

        try
        {
            if (NativeScreenNavigation.IsMessagesPanelContentVisibleOnMainThread())
            {
                return "Inbox";
            }

            if (NativeClubAndTransfers.IsTransferActivityPageOpenOnMainThread())
            {
                return "Transfers";
            }

            if (NativeScreenNavigation.IsPortalControlsVisibleOnMainThread())
            {
                return "Portal";
            }

            if (NativeClubAndTransfers.IsRegistrationPageOpenOnMainThread())
            {
                return "Registration";
            }

            if (NativeV101Readers.ReadTrainingWeekStyles(out _).IsPageOpen)
            {
                return "Training";
            }

            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.TryCast<SIDropdown>() is { } dd &&
                    NativeGameFlow.DescribeDropdownEvents(dd).Contains("ModifyTactic", StringComparison.OrdinalIgnoreCase))
                {
                    return "Tactics";
                }
                if (el.name == "SIButton" && el.TryCast<SIButton>() is { } btn)
                {
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if (ev.Contains("OpenSubtab", StringComparison.OrdinalIgnoreCase))
                    {
                        var label = NativeGameFlow.ReadButtonText(btn).Trim();
                        if (label.Equals("战术反馈", StringComparison.OrdinalIgnoreCase) ||
                            label.Equals("Tactical Feedback", StringComparison.OrdinalIgnoreCase) ||
                            label.Equals("定位球", StringComparison.OrdinalIgnoreCase) ||
                            label.Equals("Set Pieces", StringComparison.OrdinalIgnoreCase))
                        {
                            return "Tactics";
                        }
                        if (label.Equals("一线队", StringComparison.OrdinalIgnoreCase) ||
                            label.Equals("First Team", StringComparison.OrdinalIgnoreCase))
                        {
                            return "Squad";
                        }
                        if (label.Equals("球探中心", StringComparison.OrdinalIgnoreCase) ||
                            label.Equals("Scouting Centre", StringComparison.OrdinalIgnoreCase))
                        {
                            return "Recruitment";
                        }
                    }
                }
            }
        }
        catch
        {
            // Fall through to flowState if UI tree probe isn't ready.
        }

        return flowState is "CanContinue" or "NewsAggregator" or "Portal"
            ? "Portal"
            : flowState;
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

    public static TacticDetailSnapshot ReadTacticDetailOnMainThread(out bool newlyBound)
    {
        newlyBound = false;
        var tactic = ReadGlobalTeamTactic(ref newlyBound);
        var detail = NativeTacticReader.Read(tactic, out var innerBound);
        newlyBound |= innerBound;
        return detail;
    }

    public static SetPieceOverviewSnapshot ReadSetPiecesOnMainThread(string? kind, out bool newlyBound)
    {
        var overview = NativeSetPieceReader.Read(kind, out newlyBound);
        return overview;
    }
}
