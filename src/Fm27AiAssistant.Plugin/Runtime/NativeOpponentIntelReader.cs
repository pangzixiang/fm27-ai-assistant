using System.Globalization;
using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Reads the next opponent's full intelligence package: the binding-level team data, their recent matches and
/// squad, the opposition report page's news / previous meetings / analysts' tiles, the inbox reports written
/// about them and the opposition instructions. Every step is best effort - a failed read leaves its part empty
/// and the snapshot still returns whatever was read.
/// </summary>
internal static class NativeOpponentIntelReader
{
    private const string OppositionReportPageGuid = "b96211c5068254e4287314ac009797f1";
    private const int MaxInboxReports = 3;
    private const int MaxInboxBodyLength = 3000;
    private const int MaxSquadPlayers = 35;
    private const int MaxKeyPlayers = 25;
    private const int ReportPolls = 13;
    private const int ReportPollDelayMs = 350;

    private static readonly Regex DateShape = new(
        @"^(\d{4}([./-])\d{1,2}\2\d{1,2}|\d{1,2}([./-])\d{1,2}\3\d{4})$", RegexOptions.Compiled);

    /// <summary>Collects everything FM27 knows about the next opponent, or null when no save is loaded.</summary>
    public static async Task<OpponentIntelSnapshot?> QueryOpponentIntelAsync(OpponentIntelQueryOptions options, CancellationToken ct)
    {
        options ??= new OpponentIntelQueryOptions();

        // The light header only: the full capture would read every screen's data for a single question.
        var header = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, ct);
        if (!header.Save.IsLoaded)
        {
            return null;
        }

        var fixRoot = NativeUiTableHelper.NextTempRoot("oppFixtures");
        var squadRoot = NativeUiTableHelper.NextTempRoot("oppSquad");

        OpponentIntelSnapshot? baseIntel = null;
        var recentMatches = new List<OpponentRecentMatchSnapshot>();
        var keyPlayers = new List<OpponentPlayerBriefSnapshot>();
        var unavailablePlayers = new List<OpponentPlayerBriefSnapshot>();

        // Warm up SI.Bindable paths in one shared loop using stable temp roots so first-call reads populate reliably.
        for (var pass = 0; pass < 4; pass++)
        {
            var (snap, rawFixtures, rawSquad, newlyBound) = await MainThreadDispatcher.RunAsync(() =>
            {
                var boundAny = false;
                var b = GameStateReader.ReadNextOpponentBaseOnMainThread(header.Save, header.CurrentDate, ref boundAny);
                if (b is null)
                {
                    return ((OpponentIntelSnapshot?)null, new List<Dictionary<string, string>>(), new List<Dictionary<string, string>>(), boundAny);
                }

                var fx = options.IncludeRecentMatches ? PullRecentMatchesOnMainThread(fixRoot, ref boundAny) : new List<Dictionary<string, string>>();
                var sq = options.IncludeSquad ? PullOpponentSquadOnMainThread(squadRoot, ref boundAny) : new List<Dictionary<string, string>>();
                return (b, fx, sq, boundAny);
            }, ct);

            baseIntel = snap;
            if (baseIntel is null && !newlyBound)
            {
                return null;
            }

            if (baseIntel is not null)
            {
                if (options.IncludeRecentMatches)
                {
                    recentMatches = ParseRecentMatches(rawFixtures, baseIntel.OpponentName);
                }

                if (options.IncludeSquad)
                {
                    var squad = ParseOpponentSquad(rawSquad);
                    keyPlayers = squad
                        .OrderByDescending(player => player.AverageRating ?? double.MinValue)
                        .Take(MaxKeyPlayers)
                        .ToList();
                    unavailablePlayers = squad.Where(player => player.IsInjured || player.IsSuspended).ToList();
                }
            }

            if (!newlyBound)
            {
                break;
            }

            await Task.Delay(180, ct);
        }

        if (baseIntel is null)
        {
            return null;
        }

        var duringMatch = header.Match.IsDuringMatch;
        var isFriendly = baseIntel.IsFriendly;
        var sources = new List<string> { "binding:TeamOpponent" };
        if (recentMatches.Count > 0)
        {
            sources.Add("binding:FixtureList");
        }
        if (keyPlayers.Count > 0 || unavailablePlayers.Count > 0)
        {
            sources.Add("binding:Players");
        }

        var squadNews = new List<string>();
        var previousMeetings = new List<string>();
        var analystTiles = new List<OpponentAnalystTileSnapshot>();
        var inboxReports = new List<OpponentInboxReportSnapshot>();
        OppositionInstructionsSnapshot? oppositionInstructions = null;
        var reportPageRead = false;
        var inboxReportsRead = false;
        var oppositionInstructionsRead = false;

        if (options.IncludeReportPage && !duringMatch && !isFriendly)
        {
            try
            {
                var reading = await ReadOppositionReportAsync(ct);
                squadNews = reading.News;
                previousMeetings = reading.Meetings;
                analystTiles = reading.Tiles;
                reportPageRead = squadNews.Count > 0 || previousMeetings.Count > 0 || analystTiles.Count > 0;
                if (reportPageRead)
                {
                    sources.Add("screen:opponent_report");
                }
            }
            catch (Exception ex)
            {
                AssistantDiagnostics.Failure("opponent-intel.report-page-failed", ex);
            }
        }

        if (options.IncludeInboxReports && !duringMatch)
        {
            try
            {
                var (reports, read) = await ReadInboxReportsAsync(baseIntel.OpponentName, ct);
                inboxReports = reports;
                inboxReportsRead = read;
                if (inboxReports.Count > 0)
                {
                    sources.Add("inbox");
                }
            }
            catch (Exception ex)
            {
                AssistantDiagnostics.Failure("opponent-intel.inbox-failed", ex);
            }
        }

        if (!duringMatch && !isFriendly)
        {
            try
            {
                var (instructions, read) = await ReadOppositionInstructionsAsync(options.IncludeOppositionInstructions, ct);
                oppositionInstructions = instructions;
                oppositionInstructionsRead = read;
                if (read)
                {
                    sources.Add("screen:opposition_instructions");
                }
            }
            catch (Exception ex)
            {
                AssistantDiagnostics.Failure("opponent-intel.opposition-instructions-failed", ex);
            }
        }

        var draft = baseIntel with
        {
            RecentMatches = recentMatches,
            KeyPlayers = keyPlayers,
            InjuredOrSuspendedPlayers = unavailablePlayers,
            SquadNews = squadNews,
            PreviousMeetings = previousMeetings,
            AnalystTiles = analystTiles,
            InboxReports = inboxReports,
            OppositionInstructions = oppositionInstructions,
            ReportPageRead = reportPageRead,
            InboxReportsRead = inboxReportsRead,
            OppositionInstructionsRead = oppositionInstructionsRead,
            ExploitableAreas = analystTiles
                .Where(tile => !string.IsNullOrWhiteSpace(tile.Verdict))
                .Select(tile => tile.Verdict!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            MissingDataNotes = new List<string>(),
            SourcesUsed = sources
        };

        return draft with
        {
            MissingDataNotes = OpponentIntelRules.BuildMissingDataNotes(
                draft, duringMatch, options.IncludeReportPage, options.IncludeInboxReports)
        };
    }

    // ------------------------------------------------------------------ Recent matches

    private static List<Dictionary<string, string>> PullRecentMatchesOnMainThread(string root, ref bool newlyBound)
    {
        try
        {
            var contextFromPaths = new Dictionary<string, string> { ["team"] = "Human.Team.NextFixture.TeamOpponent" };
            var contextInts = new Dictionary<string, int>
            {
                ["previousamount"] = 5,
                ["futureamount"] = 0,
                ["fixturepadding"] = 0,
                ["yearindex"] = 0
            };
            return BindingAccess.TryPullList(
                $"{root}.team.FixtureList",
                root,
                new[] { "FixtureDate", "HasResult", "HomeTeam.Name", "AwayTeam.Name", "HomeScore", "AwayScore", "Competition.Name" },
                ref newlyBound,
                contextFromPaths: contextFromPaths,
                contextInts: contextInts,
                maxItems: 12);
        }
        catch (Exception ex)
        {
            AssistantDiagnostics.Failure("opponent-intel.recent-matches-failed", ex);
            return new List<Dictionary<string, string>>();
        }
    }

    private static List<OpponentRecentMatchSnapshot> ParseRecentMatches(List<Dictionary<string, string>> rows, string opponentName)
    {
        var results = new List<OpponentRecentMatchSnapshot>();
        foreach (var row in rows)
        {
            if (!string.Equals(row.GetValueOrDefault("HasResult"), "True", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var home = row.GetValueOrDefault("HomeTeam.Name", string.Empty).Trim();
            var away = row.GetValueOrDefault("AwayTeam.Name", string.Empty).Trim();
            var hasHomeScore = int.TryParse(row.GetValueOrDefault("HomeScore"), out var homeScore);
            var hasAwayScore = int.TryParse(row.GetValueOrDefault("AwayScore"), out var awayScore);
            var played = hasHomeScore && hasAwayScore;
            var isHome = !string.IsNullOrWhiteSpace(home) &&
                         string.Equals(home, opponentName, StringComparison.OrdinalIgnoreCase);
            var parsed = BindingAccess.ParsePackedDate(row.GetValueOrDefault("FixtureDate"));

            results.Add(new OpponentRecentMatchSnapshot
            {
                Date = parsed?.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                Competition = row.GetValueOrDefault("Competition.Name", string.Empty).Trim(),
                HomeTeam = home,
                AwayTeam = away,
                Score = played ? $"{homeScore}-{awayScore}" : string.Empty,
                Result = played
                    ? homeScore == awayScore ? "D" : isHome == (homeScore > awayScore) ? "W" : "L"
                    : string.Empty,
                IsHome = isHome
            });
        }

        return results;
    }

    // ------------------------------------------------------------------ Squad

    private static List<Dictionary<string, string>> PullOpponentSquadOnMainThread(string root, ref bool newlyBound)
    {
        try
        {
            var contextFromPaths = new Dictionary<string, string> { ["team"] = "Human.Team.NextFixture.TeamOpponent" };
            var pulled = BindingAccess.TryPullList(
                "Human.Team.NextFixture.TeamOpponent.Players",
                root,
                new[]
                {
                    "UniqueId", "Name", "Age", "PositionCombinedString", "PositionCombined", "AverageRating",
                    "IsInjured", "InjuryDescription", "IsSuspended", "BestRole", "BestOOPRole"
                },
                ref newlyBound,
                contextFromPaths: contextFromPaths,
                maxItems: MaxSquadPlayers);
            return pulled;
        }
        catch (Exception ex)
        {
            AssistantDiagnostics.Failure("opponent-intel.squad-failed", ex);
            return new List<Dictionary<string, string>>();
        }
    }

    private static List<OpponentPlayerBriefSnapshot> ParseOpponentSquad(List<Dictionary<string, string>> rows)
    {
        var players = new List<OpponentPlayerBriefSnapshot>();
        var seen = new HashSet<int>();
        foreach (var row in rows)
        {
            var id = ParseInt(row.GetValueOrDefault("UniqueId"));
            var name = row.GetValueOrDefault("Name", string.Empty).Trim();
            if (id <= 0 || string.IsNullOrWhiteSpace(name) || !seen.Add(id))
            {
                continue;
            }

            var position = row.GetValueOrDefault("PositionCombinedString", string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(position))
            {
                position = row.GetValueOrDefault("PositionCombined", string.Empty).Trim();
            }

            players.Add(new OpponentPlayerBriefSnapshot
            {
                PlayerId = id,
                Name = name,
                Position = position,
                Age = ParseInt(row.GetValueOrDefault("Age")),
                AverageRating = ParseDouble(row.GetValueOrDefault("AverageRating")),
                IsInjured = IsTrue(row.GetValueOrDefault("IsInjured")),
                InjuryDescription = ReadPlayableText(row.GetValueOrDefault("InjuryDescription")),
                IsSuspended = IsTrue(row.GetValueOrDefault("IsSuspended")),
                BestRole = ReadPlayableText(row.GetValueOrDefault("BestRole")),
                BestOopRole = ReadPlayableText(row.GetValueOrDefault("BestOOPRole"))
            });
        }

        return players;
    }

    // ------------------------------------------------------------------ Opposition report page

    private sealed record ReportPageReading(List<string> News, List<string> Meetings, List<OpponentAnalystTileSnapshot> Tiles, bool HasPolygonBindings = false)
    {
        public bool HasData => News.Count > 0 || Meetings.Count > 0 || Tiles.Count > 0 || HasPolygonBindings;

        public string Signature => string.Join("|", News) + "#" + string.Join("|", Meetings) + "#" + HasPolygonBindings + "#" +
                                    string.Join("|", Tiles.Select(tile => tile.Name + ":" + tile.Verdict + ":" + tile.Stats.Count));
    }

    private static async Task<ReportPageReading> ReadOppositionReportAsync(CancellationToken ct)
    {
        await NativeScreenNavigation.NavigateOutcomeAsync("opponent_report", null, ct);

        // The analysts' tiles say "No Data Available" for a moment before their numbers arrive, so the page is
        // read once two readings of the same text agree.
        var previous = string.Empty;
        var settled = new ReportPageReading([], [], []);
        for (var attempt = 0; attempt < ReportPolls; attempt++)
        {
            await Task.Delay(ReportPollDelayMs, ct);
            var reading = await MainThreadDispatcher.RunAsync(ReadReportTextsOnMainThread, ct);

            var signature = reading.Signature;
            if (signature == previous && reading.HasData)
            {
                settled = reading;
                break;
            }

            previous = signature;
            settled = reading;
        }

        var tiles = await ReadAnalystTilesAsync(ct);
        return settled with { Tiles = tiles };
    }

    /// <summary>Reads the page's squad news and previous meetings from the texts the page draws.</summary>
    private static ReportPageReading ReadReportTextsOnMainThread()
    {
        var news = new List<string>();
        var meetings = new List<string>();
        string? lastPlain = null;

        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.TryCast<TextElement>() is not { } text)
            {
                continue;
            }

            if (!NativeUiTableHelper.IsShown(text))
            {
                continue;
            }

            var label = NativeUiTableHelper.ReadPlainText(text);
            if (string.IsNullOrWhiteSpace(label))
            {
                continue;
            }

            var path = NativeUiTableHelper.TextBindingPath(text);
            if (path is not null && path.EndsWith("row.Text", StringComparison.Ordinal))
            {
                if (!news.Contains(label))
                {
                    news.Add(label);
                }

                lastPlain = null;
                continue;
            }

            if (path is not null && path.EndsWith("prevmeetingfixture.ResultLinkableNoSpaces", StringComparison.Ordinal))
            {
                // A meeting's date is drawn with no path of its own; it is only used when it reads as a date.
                var meeting = LooksLikeDate(lastPlain) ? $"{lastPlain} {label}" : label;
                if (!meetings.Contains(meeting))
                {
                    meetings.Add(meeting);
                }

                lastPlain = null;
                continue;
            }

            lastPlain = path is null ? label : null;
        }

        var hasPolygons = BindingAccess.EnumeratePaths().Any(p =>
            p.Contains(OppositionReportPageGuid, StringComparison.OrdinalIgnoreCase) &&
            p.EndsWith(".polygonobservation.DataPointList", StringComparison.Ordinal));
        return new ReportPageReading(news, meetings, [], hasPolygons);
    }

    /// <summary>Reads the analysts' tiles from the data each of them is drawn from.</summary>
    private static async Task<List<OpponentAnalystTileSnapshot>> ReadAnalystTilesAsync(CancellationToken ct)
    {
        var tileRootBase = NativeUiTableHelper.NextTempRoot("oppTiles");
        List<OpponentAnalystTileSnapshot> latest = [];
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var (tiles, newlyBound) = await MainThreadDispatcher.RunAsync(
                () =>
                {
                    var boundAny = false;
                    var read = ReadAnalystTilesOnMainThread(tileRootBase, ref boundAny);
                    return (read, boundAny);
                }, ct);

            latest = tiles;
            if (!newlyBound && (tiles.Any(tile => tile.Stats.Count > 0) || attempt >= 1))
            {
                return tiles;
            }

            await Task.Delay(250, ct);
        }

        return latest;
    }

    private static List<OpponentAnalystTileSnapshot> ReadAnalystTilesOnMainThread(string tileRootBase, ref bool newlyBound)
    {
        var tiles = new List<OpponentAnalystTileSnapshot>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tileIndex = 0;

        foreach (var path in BindingAccess.EnumeratePaths())
        {
            if (!path.Contains(OppositionReportPageGuid, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!path.EndsWith(".polygonobservation.DataPointList", StringComparison.Ordinal))
            {
                continue;
            }

            var tilePath = path[..^".DataPointList".Length];
            var name = ReadPlayableText(BindingAccess.TryReadOrBindString($"{tilePath}.GraphType", ref newlyBound));
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var verdict = ReadPlayableText(BindingAccess.TryReadOrBindString($"{tilePath}.PerformanceSummary", ref newlyBound));
            var stats = new List<OpponentAnalystStatSnapshot>();
            var root = $"{tileRootBase}.t{tileIndex++}";
            var points = BindingAccess.TryPullList(
                path,
                root,
                new[] { "StatNameLabel", "StatNameLabelShort", "SubjectStatValue" },
                ref newlyBound,
                maxItems: 20);

            foreach (var point in points)
            {
                var label = ReadPlayableText(point.GetValueOrDefault("StatNameLabel")) ?? string.Empty;
                var shortLabel = ReadPlayableText(point.GetValueOrDefault("StatNameLabelShort")) ?? string.Empty;
                var value = ReadPlayableText(point.GetValueOrDefault("SubjectStatValue")) ?? string.Empty;
                if (label.Length == 0 && value.Length == 0)
                {
                    continue;
                }

                stats.Add(new OpponentAnalystStatSnapshot { Label = label, ShortLabel = shortLabel, Value = value });
            }

            // The page binds some tiles twice; one drawing is one tile.
            var key = name + "|" + string.Join("|", stats.Select(stat => stat.Label + "=" + stat.Value));
            if (!seen.Add(key))
            {
                continue;
            }

            tiles.Add(new OpponentAnalystTileSnapshot { Name = name, Verdict = verdict, Stats = stats });
        }

        return tiles;
    }

    // ------------------------------------------------------------------ Inbox reports

    private static async Task<(List<OpponentInboxReportSnapshot> Reports, bool Read)> ReadInboxReportsAsync(
        string opponentName, CancellationToken ct)
    {
        var list = await MainThreadDispatcher.RunAsync(() => NativeInboxAndTalk.ReadInboxListOnMainThread("all", 60), ct);
        if (list is null)
        {
            return (new List<OpponentInboxReportSnapshot>(), false);
        }

        var candidates = list.Messages
            .Where(message => OpponentIntelRules.IsOpponentInboxMessage(message.Subject, opponentName))
            .OrderBy(message => OpponentIntelRules.InboxReportTypePriority(OpponentIntelRules.ClassifyInboxReportType(message.Subject)))
            .ThenBy(message => message.Index)
            .Take(MaxInboxReports)
            .ToList();

        var reports = new List<OpponentInboxReportSnapshot>();
        foreach (var candidate in candidates)
        {
            var body = string.Empty;
            try
            {
                var detail = await NativeInboxAndTalk.ReadInboxMessageAsync(candidate.MessageId, ct);
                body = detail.Body ?? string.Empty;
                if (body.Length > MaxInboxBodyLength)
                {
                    body = body[..MaxInboxBodyLength];
                }
            }
            catch (Exception ex)
            {
                AssistantDiagnostics.Failure("opponent-intel.inbox-message-failed", ex);
            }

            reports.Add(new OpponentInboxReportSnapshot
            {
                MessageId = candidate.MessageId,
                Date = candidate.Date,
                Subject = candidate.Subject,
                Sender = candidate.Sender,
                ReportType = OpponentIntelRules.ClassifyInboxReportType(candidate.Subject),
                Body = body
            });
        }

        return (reports, true);
    }

    // ------------------------------------------------------------------ Opposition instructions

    private static async Task<(OppositionInstructionsSnapshot? Instructions, bool Read)> ReadOppositionInstructionsAsync(
        bool navigateIfClosed,
        CancellationToken ct)
    {
        var instructions = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadOppositionInstructions(out _), ct);
        if (!instructions.IsPageOpen && navigateIfClosed)
        {
            await MainThreadDispatcher.RunAsync(
                () => NativeScreenNavigation.TryOpenPageGuidOnMainThread(NativeV101Readers.OppositionInstructionsPageGuid), ct);
            for (var attempt = 0; attempt < 6; attempt++)
            {
                await Task.Delay(350, ct);
                instructions = await MainThreadDispatcher.RunAsync(() => NativeV101Readers.ReadOppositionInstructions(out _), ct);
                if (instructions.IsPageOpen)
                {
                    break;
                }
            }
        }

        return instructions.IsPageOpen ? (instructions, true) : (null, false);
    }

    // ------------------------------------------------------------------ Helpers

    private static bool LooksLikeDate(string? text) => !string.IsNullOrWhiteSpace(text) && DateShape.IsMatch(text.Trim());

    private static int ParseInt(string? text) => int.TryParse(text, out var value) ? value : 0;

    private static double? ParseDouble(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static bool IsTrue(string? text) => string.Equals(text?.Trim(), "True", StringComparison.OrdinalIgnoreCase);

    /// <summary>True for the text a type prints instead of a value (a list, a null or a dynamic reference).</summary>
    private static string? ReadPlayableText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (text.Contains("System.Collections", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("DynamicReference", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("NullReference", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return text.Trim();
    }
}
