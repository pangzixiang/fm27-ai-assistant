using FM.UI;
using SI.Core;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>Public profile and history bindings only. No navigation, search or editor access.</summary>
internal static class NativeCareerReader
{
    internal static object ReadManager(ref bool newlyBound) => Read(null, ref newlyBound);
    internal static object ReadPlayer(int playerId, ref bool newlyBound) => Read(playerId, ref newlyBound);

    private static object Read(int? playerId, ref bool newlyBound)
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        var branch = header.Save.SaveBranchKey;
        var day = header.CurrentDate;
        var missing = new { found = false, branch, day };
        if (!header.Save.IsLoaded || playerId is <= 0 || string.IsNullOrEmpty(header.Save.ManagerName))
            return missing;

        var query = new Query();
        try
        {
            var manager = !playerId.HasValue;
            var root = $"fm27ai.g{GameStateReader.PullGen}.career";
            var scope = manager ? $"{root}.manager" : $"{root}.p{playerId}";
            var person = manager ? "Human" : query.Player(root, scope, playerId!.Value);
            if (person is null) return missing;

            string? Field(string key, int limit = 256) => query.Text($"{person}.{key}", limit);
            int? Number(string key) => int.TryParse(Field(key), out var n) && n >= 0 ? n : null;
            var id = Number("UniqueId");
            var age = Number("Age");
            var name = Field("Name");
            if (name is null || (manager
                    ? name != header.Save.ManagerName || Flag(Field("IsHuman")) == false
                    : id != playerId || Flag(Field("IsPlayer")) == false))
                return missing;

            var milestoneCount = Number("CareerMilestonesSummary.MilestoneTotalCount");
            var milestones = query.Milestones(person, scope, milestoneCount, manager ? 320 : 128,
                out var milestonesTruncated);
            bool jobsTruncated = false, seasonsTruncated = false, timelineTruncated = false;
            var jobs = manager ? query.Jobs(person, scope, out jobsTruncated) : new List<object>();
            var timeline = manager ? query.Timeline(person, scope, id, out timelineTruncated) : new List<object>();
            var seasons = manager ? new List<object>() : query.Seasons(person, scope, out seasonsTruncated);
            var description = manager ? Field("ManagerDescription", 4096)
                : Field("PlayerDescription") ?? Field("MediaDescription");
            var biographyStats = manager ? null : Field("BiographyCareerStatsString", 4096);
            // The biography body can be populated independently of its summary.
            string? Biography(string key) => Field(key, 8192) is { } value &&
                value is not ("没有可显示信息" or "No information to display") ? value : null;
            var biography = Biography("PlayerBiographyDescription") ?? Biography("PlayerBiographyDescriptionBody")
                ?? (manager ? description : Biography("PlayerBio"));
            var wonAwardsTruncated = false;
            var wonAwards = manager && id is > 0
                ? query.WonAwards(person, scope, id.Value, out wonAwardsTruncated) : new List<object>();
            var biographyMilestones = Field("BiographyMilestonesString", 4096);
            return new
            {
                found = true, branch, day, id, name,
                age = age is > 0 and <= 120 ? age : null,
                national = Field("NationalityText") ?? Field("Nation.Name"),
                knownFor = manager ? query.KnownFor(person, scope) : null,
                style = manager ? Field("CoachingStyleString") : null,
                description, biography, biographyStats, biographyMilestones, wonAwards, wonAwardsTruncated,
                awardCount = Number(manager ? "NumberOfAwards" : "AwardsCount"),
                honoursCount = Number(manager ? "TotalTrophiesWins" : "HonoursCount"),
                milestoneAwardCount = Number("CareerMilestonesSummary.MilestoneAwardCount"),
                milestoneHonoursCount = Number("CareerMilestonesSummary.MilestoneHonoursCount"),
                milestoneCount, milestones, milestonesTruncated, jobs, jobsTruncated, timeline, timelineTruncated,
                seasons, seasonsTruncated
            };
        }
        finally
        {
            newlyBound |= query.Bound;
        }
    }

    private static bool? Flag(string? text) => text switch
    {
        "1" => true,
        "0" => false,
        _ => bool.TryParse(text, out var value) ? value : null
    };

    // A fresh query runs on each warmup pass. Mounted rows are shared only across
    // reads of the same person in this load generation, never by name.
    private sealed class Query
    {
        internal bool Bound;

        internal string? Player(string root, string scope, int id)
        {
            var path = GameStateReader.VerifiedSquadPersonPath(id, ref Bound);
            if (path is null)
            {
                // The archive can request a profile before get_squad has warmed the cache.
                foreach (var list in new[] { "Team.Players", "Club.PlayersOutOnLoan", "Club.ReservesTeam.Players",
                    "Club.YouthTeam.Players", "Club.HighestLevelYouthTeam.Players", "Club.SecondHighestLevelYouthTeam.Players" })
                {
                    var rows = BindingAccess.TryPullList($"Human.{list}", $"{root}.lookup.{list}",
                        ["UniqueId"], ref Bound, maxItems: 192);
                    path = rows.FirstOrDefault(r => int.TryParse(r.GetValueOrDefault("UniqueId"), out var n) && n == id)?["_row"];
                    if (path is not null) break;
                }
            }
            if (path is null || BindingAccess.TryGetValue(path)?.Get()?.TryCast<PersonReference>() is not { } person)
                return null;
            // Verify UniqueId again on the independent reference in Read. Squad
            // indices move and an old row's child values may still be warming.
            var pinned = scope + ".person";
            if (BindingAccess.TryGetValue(pinned)?.Get()?.TryCast<PersonReference>() is not { } previous)
            {
                if (!BindingAccess.TrySetNode(pinned, TypedValue.Create(person))) return null;
                Bound = true;
            }
            else if (previous.CombinedIndexAndType != person.CombinedIndexAndType) return null;
            return pinned;
        }

        private static string? Shown(TypedValue? value)
        {
            if (value is null || value.IsNull) return null;
            var text = value.DataType?.Name == "TranslationID"
                ? BindingAccess.ReadTranslation(value.As<SI.Translation.TranslationID>())
                : BindingAccess.FormatTypedValue(value);
            if (string.IsNullOrWhiteSpace(text) || text is "null" or "None" or "-" ||
                text.Contains("System.Collections", StringComparison.Ordinal) ||
                text.StartsWith("Il2Cpp", StringComparison.Ordinal) ||
                text.StartsWith("FM.UI.", StringComparison.Ordinal) ||
                text.StartsWith("SI.", StringComparison.Ordinal) ||
                text.EndsWith("Reference", StringComparison.Ordinal) ||
                text.Contains("Data1 = ", StringComparison.Ordinal)) return null;
            return text.Trim();
        }

        internal string? Text(string path, int limit = 256)
        {
            var value = BindingAccess.TryGetOrBindValue(path, ref Bound);
            if (value is null) return null;
            var text = Shown(value);
            if (text is null && BindingAccess.TryGetValueList(value) is { Count: > 0 } list)
            {
                var parts = new List<string>();
                for (var i = 0; i < Math.Min(list.Count, 24); i++)
                    if (Shown(list[i]) is { } part) parts.Add(part);
                if (parts.Count > 0) text = string.Join(" · ", parts);
            }
            return text?.Length > limit ? text[..limit] + "…" : text;
        }

        private string? Date(string path)
        {
            var raw = BindingAccess.TryReadOrBindString(path, ref Bound);
            return BindingAccess.ParsePackedDate(raw)?.Day.ToString("yyyy-MM-dd") ?? Text(path);
        }

        private List<string> Rows(string path, string target, int limit, out bool truncated)
        {
            var total = 0;
            var rows = BindingAccess.TryPullList(path, target, [], ref Bound,
                maxItems: limit, reportCount: count => total = count);
            truncated = total > rows.Count;
            return rows.Select(row => row["_row"]).ToList();
        }

        private List<string> MilestoneRows(string source, string target, int? expected, int limit, out bool truncated)
        {
            var direct = Rows(source + ".MilestoneList", target + ".events", limit, out truncated);
            // Year groups and the flat list are alternate views of the same events.
            if (direct.Count >= limit || (direct.Count > 0 && direct.Count >= expected)) return direct;
            var years = Rows(source + ".MilestoneYearList", target + ".years", 80, out var partial);
            var grouped = new List<string>();
            foreach (var year in years)
            {
                if (grouped.Count == limit) { partial = true; break; }
                grouped.AddRange(Rows(year + ".MilestoneList", year + ".events",
                    limit - grouped.Count, out var cut));
                partial |= cut;
            }
            if (grouped.Count <= direct.Count) return direct;
            truncated = partial;
            return grouped;
        }

        internal List<object> Milestones(string person, string scope, int? expected, int limit, out bool truncated)
        {
            // In 27.2.1 CareerMilestones asks its Person reference for a MilestoneID.
            // Bind on private copies. Never set the real manager or the UI filter.
            var groups = new List<List<string>>();
            var direct = MilestoneRows(person + ".CareerMilestones", scope, expected, limit, out truncated);
            if (direct.Count > 0) groups.Add(direct);
            if (direct.Count < expected && direct.Count < limit)
            {
                // The category views are independent and can overlap the highlights view.
                // Awards include nominations. They must not increase the trophy count.
                var selectors = new List<int> { 1, 0, 3, 4, 2 };
                var categories = BindingAccess.TryReadOrBindStringList(
                    person + ".CareerMilestonesSummary.MilestoneCategories", ref Bound);
                foreach (var category in categories)
                    if (int.TryParse(category, out var code) && code >= 0) selectors.Add(code);
                foreach (var selector in selectors.Distinct().Take(8))
                {
                    var target = scope + ".m" + selector;
                    var owner = target + ".subject";
                    if (!BindingAccess.TryCopyNode(owner, person, ref Bound)) continue;
                    BindingAccess.TrySetIntNode(owner + ".MilestoneID", selector);
                    BindingAccess.TrySetIntNode(target + ".MilestoneID", selector);
                    var candidate = MilestoneRows(owner + ".CareerMilestones", target, expected, limit, out var cut);
                    if (candidate.Count > 0) groups.Add(candidate);
                    truncated |= cut;
                }
            }
            var results = new List<(string? Day, object Row)>();
            var seen = new HashSet<(string?, string?, string?, string?, string?, string?)>();
            foreach (var group in groups)
            foreach (var row in group)
            {
                var text = Text(row + ".MilestoneString", 768);
                var detail = Text(row + ".MilestoneSubstring", 768);
                if (text is null && detail is null) { truncated = true; continue; }
                var date = Date(row + ".MilestoneDate");
                var category = Text(row + ".MilestoneCategory");
                var club = Text(row + ".MilestoneClub.Name");
                var otherClub = Text(row + ".MilestoneSecondClub.Name");
                if (!seen.Add((date, category, text, detail, club, otherClub))) continue;
                results.Add((date, new
                {
                    date, category, text, detail, club, otherClub,
                    transfer = Flag(Text(row + ".MilestoneIsTransfer"))
                }));
            }
            truncated |= expected > results.Count || results.Count > limit;
            return results.OrderByDescending(r => r.Day, StringComparer.Ordinal)
                .Take(limit).Select(r => r.Row).ToList();
        }

        // FM lists past winners by competition. Only accept the primary winner by
        // UniqueId. Runners-up, award candidates and similar names are not wins.
        internal List<object> WonAwards(string person, string scope, int id, out bool truncated)
        {
            var result = new List<object>();
            var leagues = new HashSet<string>();
            var jobs = Rows(person + ".JobHistory", scope + ".jobs", 80, out truncated);
            var total = 0;
            foreach (var job in jobs)
            {
                if (!int.TryParse(Text(job + ".ManagerHistoryAwards"), out var n) || n <= 0) continue;
                total += n;
                var comp = job + ".ManagerHistoryLeague";
                var league = Text(comp + ".Name");
                if (league is null || !leagues.Add(league)) continue;
                var list = Rows(comp + ".AwardList", job + ".awards", 36, out _);
                list.Add(comp + ".LatestManagerOfTheMonthAwardData");
                var read = new HashSet<string>();
                foreach (var award in list)
                {
                    var title = Text(award + ".Name") ?? Text(award + ".ShortName");
                    if (title is null || !read.Add(title) ||
                        !(title.Contains("教练") || title.Contains("主帅") || title.Contains("经理") ||
                          title.Contains("Manager", StringComparison.OrdinalIgnoreCase) ||
                          title.Contains("Coach", StringComparison.OrdinalIgnoreCase))) continue;
                    var history = Rows(award + ".PastWinners", award + ".history", 144, out _);
                    if (history.Count == 0) history.Add(award + ".PastWinnerDefault");
                    foreach (var item in history)
                    {
                        if (!int.TryParse(Text(item + ".WinnerDefault.Person.UniqueId"), out var winner) || winner != id)
                            continue;
                        var period = Text(item + ".DisplayString");
                        var club = Text(item + ".WinnerDefault.Team.Name");
                        // The monthly view may show the same month in multiple
                        // seasons. Do not collapse these distinct history rows.
                        if (period is not null)
                            result.Add(new { title, period, club, league });
                    }
                }
            }
            truncated |= total > result.Count;
            return result;
        }

        internal string? KnownFor(string person, string scope)
        {
            var path = person + ".ManagerKnownFor";
            if (Text(path, 1024) is { } text) return text;
            var hints = Rows(path, scope + ".traits", 12, out _)
                .Select(row => Text(row + ".Hint")).OfType<string>().Distinct().ToList();
            return hints.Count == 0 ? null : string.Join(" · ", hints);
        }

        // Timeline cards can describe other events as well as winning a trophy.
        // Preserve FM's own wording and year separately from the award counts.
        internal List<object> Timeline(string person, string scope, int? id, out bool truncated)
        {
            var cards = new List<object>();
            foreach (var row in Rows(person + ".ManagerHistory", scope + ".timeline", 96, out truncated))
            {
                if (id is > 0 && int.TryParse(Text(row + ".Manager.UniqueId"), out var owner) && owner != id)
                {
                    truncated = true;
                    continue;
                }
                var title = Text(row + ".HistoryTimelineTitle");
                var subtitle = Text(row + ".HistoryTimelineSubtitle");
                var description = Text(row + ".HistoryTimelineDescription", 1024);
                if (title is null && subtitle is null && description is null) { truncated = true; continue; }
                cards.Add(new
                {
                    year = Text(row + ".SeasonYear"), club = Text(row + ".Team.Name"),
                    title, subtitle, description
                });
            }
            return cards;
        }

        internal List<object> Jobs(string person, string scope, out bool truncated)
        {
            var jobs = new List<object>();
            foreach (var row in Rows(person + ".JobHistory", scope + ".jobs", 80, out truncated))
            {
                var year = Text(row + ".ManagerHistoryYear");
                var club = Text(row + ".ManagerHistoryTeam.Name");
                if (year is null && club is null) { truncated = true; continue; }
                jobs.Add(new
                {
                    year, club, league = Text(row + ".ManagerHistoryLeague.Name"),
                    position = Text(row + ".ManagerHistoryPosition"),
                    awards = Text(row + ".ManagerHistoryAwards", 1024),
                    trophies = Text(row + ".ManagerHistoryTrophies", 1024)
                });
            }
            return jobs;
        }

        internal List<object> Seasons(string person, string scope, out bool truncated)
        {
            var seasons = new List<object>();
            foreach (var row in Rows(person + ".CareerStatsPerSeason", scope + ".seasons", 80, out truncated))
            {
                var year = Text(row + ".SeasonYearLong") ?? Text(row + ".SeasonYear");
                var club = Text(row + ".Team.Name");
                if (year is null && club is null) { truncated = true; continue; }
                seasons.Add(new
                {
                    year, club, division = Text(row + ".Division.Name"), nation = Text(row + ".Nation.Name"),
                    transfer = Text(row + ".SeasonTransferInfo"), apps = Text(row + ".Appearances"),
                    goals = Text(row + ".Goals")
                });
            }
            return seasons;
        }
    }
}
