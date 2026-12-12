using System.Globalization;
using System.Text.Json;
using FM.GamePlugin;
using FM.UI;
using Fm27AiAssistant.Core.Models;
using SI.Core;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeClubAndTransfers
{
    private static readonly SemaphoreSlim RecruitmentSearchGate = new(1);
    private const string Market = "fm27ai.market";
    private const string MarketSearch = Market + ".human.HumanPersonSearch";
    private static readonly (string Filter, int Flag)[] MarketFilters =
    [
        ("transfer_listed", 1), ("loan_listed", 2), ("free_agent", 4), ("expiring_contract", 8)
    ];

    private sealed record SearchCriteria(string? Query, string? Position, int? MinAge, int? MaxAge, int? MaxValue,
        Dictionary<string, bool> Statuses)
    {
        public static SearchCriteria Read(string? json)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            var root = doc.RootElement;
            string? String(string key) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()?.Trim() : null;
            int? Number(string key) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var number) ? number : null;
            var statuses = new Dictionary<string, bool>();
            foreach (var (filter, _) in MarketFilters)
                if (root.TryGetProperty(filter, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    statuses[filter] = value.GetBoolean();
            return new(String("query"), String("position"), Number("min_age"), Number("max_age"), Number("max_value"), statuses);
        }
    }

    internal static PlayerSearchSnapshot ReadVisibleMarket(string? json, int limit)
    {
        var criteria = SearchCriteria.Read(json);
        if (!string.IsNullOrWhiteSpace(criteria.Query))
            return new PlayerSearchSnapshot { NavigationHint = "Name search requires allow_navigation=true." };
        return ReadMarketOnMainThread(criteria, limit, []) with
            { NavigationHint = "Current market rows only. Native filters were not changed." };
    }

    public static async Task<PlayerSearchSnapshot> QuerySearchPlayersAutoNavAsync(string? filterJson, int limit, CancellationToken ct)
    {
        var criteria = SearchCriteria.Read(filterJson);
        limit = Math.Clamp(limit, 1, 50);
        await RecruitmentSearchGate.WaitAsync(ct);
        try
        {
            if (!string.IsNullOrWhiteSpace(criteria.Query))
            {
                var rows = await new Fm27GameGateway().QueryRecruitmentNameAsync(criteria.Query, ct);
                return FinishSearch(criteria, limit, rows, null, [], nameSearch: true);
            }

            var navigation = await NativeScreenNavigation.NavigateOutcomeAsync("recruitment", null, ct);
            if (!navigation.Navigated)
                return new PlayerSearchSnapshot
                {
                    NavigationHint = navigation.AvailableEntries.Count > 0
                        ? $"{navigation.Message} Visible navigation entries: {string.Join(", ", navigation.AvailableEntries)}"
                        : navigation.Message
                };

            var ready = false;
            for (var attempt = 0; attempt < 12 && !ready; attempt++)
            {
                ready = await MainThreadDispatcher.RunAsync(PrepareMarketOnMainThread, ct);
                if (!ready) await Task.Delay(200, ct);
            }

            var applied = new List<string>();
            if (ready)
            {
                if (await MainThreadDispatcher.RunAsync(() => SendMarketEvent(MarketSearch, InteropEventIDs.EventFmxResetFilter), ct))
                    await Task.Delay(450, ct);

                if (criteria.Statuses.Values.All(value => !value))
                    applied.AddRange(await ApplyMarketRulesAsync(criteria, ct));
                foreach (var (filter, flag) in MarketFilters)
                {
                    if (criteria.Statuses.GetValueOrDefault(filter)) await ApplyQuickFilterAsync(flag, ct);
                }
                foreach (var (filter, flag) in MarketFilters)
                {
                    if (criteria.Statuses.GetValueOrDefault(filter) &&
                        await MainThreadDispatcher.RunAsync(() => ReadQuickFilterOnMainThread(flag), ct) == true)
                        applied.Add(filter);
                }
            }

            PlayerSearchSnapshot? last = null;
            for (var attempt = 0; attempt < 7; attempt++)
            {
                if (attempt > 0) await Task.Delay(240, ct);
                var current = await MainThreadDispatcher.RunAsync(() => ReadMarketOnMainThread(criteria, limit, applied), ct);
                if (last is not null && last.NativeMatches == current.NativeMatches &&
                    last.Results.Select(row => row.PlayerId).SequenceEqual(current.Results.Select(row => row.PlayerId)) &&
                    (current.Results.Count > 0 || current.NativeMatches == 0 || attempt >= 3))
                    return current;
                last = current;
            }
            return last!;
        }
        finally
        {
            RecruitmentSearchGate.Release();
        }
    }

    private static bool PrepareMarketOnMainThread()
    {
        var bound = false;
        return IsRecruitmentDatabaseOpenOnMainThread() &&
            BindingAccess.TrySetIntNode(Market + ".Type", 1) &&
            BindingAccess.TryCopyNode(Market + ".team", "Human.Team", ref bound) &&
            BindingAccess.TryCopyNode(Market + ".human", "Human", ref bound) &&
            BindingAccess.TryGetOrBindValue(MarketSearch, ref bound)?.Get()?.TryCast<PersonSearchReference>() is not null;
    }

    private static bool SendMarketEvent(string path, InteropEventIDs action, TypedValue? data = null)
    {
        var bound = false;
        if (BindingAccess.Interop is not { } interop ||
            BindingAccess.TryGetOrBindValue(path, ref bound)?.Get()?.TryCast<SI.Interop.InteropReference>() is not { } target)
            return false;
        interop.SendEvent((uint)action, target, data!);
        return true;
    }

    private static bool? ReadQuickFilterOnMainThread(int flag)
    {
        var bound = false;
        var root = $"{Market}.quick{flag}";
        if (!BindingAccess.TrySetIntNode($"{root}.ID", flag) ||
            !BindingAccess.TryCopyNode($"{root}.search", MarketSearch, ref bound))
            return null;
        return bool.TryParse(BindingAccess.TryReadOrBindString($"{root}.search.IsContextQuickFilterEnabled", ref bound), out var active)
            ? active : null;
    }

    private static async Task<bool> ApplyQuickFilterAsync(int flag, CancellationToken ct)
    {
        if (await MainThreadDispatcher.RunAsync(() => ReadQuickFilterOnMainThread(flag), ct) == true) return true;
        if (!await MainThreadDispatcher.RunAsync(() =>
            SendMarketEvent(MarketSearch, InteropEventIDs.EventFmxFilterToggleQuickFilter, TypedValue.Create(flag)), ct))
            return false;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            await Task.Delay(200, ct);
            if (await MainThreadDispatcher.RunAsync(() => ReadQuickFilterOnMainThread(flag), ct) == true)
                return true;
        }
        return false;
    }

    private static PlayerSearchSnapshot ReadMarketOnMainThread(SearchCriteria criteria, int limit, List<string> applied)
    {
        var bound = false;
        var unreadable = new List<string>();
        var countText = BindingAccess.TryReadOrBindString(MarketSearch + ".PersonListCount", ref bound);
        var count = int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var total) && total >= 0
            ? total : (int?)null;

        var listValue = BindingAccess.TryGetOrBindValue(MarketSearch + ".PersonList", ref bound);
        var list = BindingAccess.TryGetValueList(listValue);
        var rows = new List<PlayerSearchResultEntry>();
        if (list is not null)
        {
            var needsRowFiltering = criteria.MaxValue.HasValue ||
                (criteria.MinAge.HasValue && !applied.Contains("min_age")) ||
                (criteria.MaxAge.HasValue && !applied.Contains("max_age")) ||
                (!string.IsNullOrWhiteSpace(criteria.Position) && !applied.Contains("position")) ||
                criteria.Statuses.GetValueOrDefault("free_agent") || criteria.Statuses.Keys.Any(key => !applied.Contains(key));
            var max = Math.Min(list.Count, needsRowFiltering ? 180 : limit);
            for (var i = 0; i < max; i++)
            {
                var path = $"{Market}.row{i}";
                if (list[i] is not { IsNull: false } player || !PlaceRecruitmentRow(path, player))
                {
                    unreadable.Add($"{path}: the row could not be placed in the binding tree");
                    continue;
                }
                var id = BindingAccess.TryReadOrBindString($"{path}.UniqueId", ref bound);
                if (!int.TryParse(id, out var playerId) || playerId <= 0)
                {
                    unreadable.Add($"{path}: UniqueId '{id ?? "unreadable"}' is not a positive player id");
                    continue;
                }
                if ((criteria.MinAge.HasValue || criteria.MaxAge.HasValue) &&
                    !MatchesMarketAge(BindingAccess.TryReadOrBindString($"{path}.Age", ref bound), criteria))
                    continue;
                if (criteria.Position is not null && !applied.Contains("position") &&
                    !MatchesMarketPosition(BindingAccess.TryReadOrBindString($"{path}.PositionCombinedString", ref bound) ?? "", criteria.Position))
                    continue;
                if (ReadMarketPlayer(path, ref bound) is not { } row)
                {
                    unreadable.Add($"{path}: player {playerId} has no readable row fields");
                    continue;
                }
                if (criteria.Statuses.GetValueOrDefault("free_agent") && row.IsRetired == true) continue;
                GameStateReader.PinRecruitmentPerson(path, row);
                rows.Add(row);
                if (rows.Count >= limit && !criteria.MaxValue.HasValue &&
                    criteria.Statuses.Keys.All(key => applied.Contains(key))) break;
            }
        }
        if (rows.Count == 0 && count != 0)
        {
            foreach (var (path, node) in BindingAccess.WalkTree(50000))
            {
                if (!path.EndsWith(".binding", StringComparison.OrdinalIgnoreCase) ||
                    !path.Contains(".playertable.items.", StringComparison.OrdinalIgnoreCase) ||
                    node.Value?.Get()?.TryCast<PersonReference>() is null) continue;
                if (ReadMarketPlayer(path.TrimStart('.'), ref bound) is { } row)
                {
                    GameStateReader.PinRecruitmentPerson(path.TrimStart('.'), row);
                    rows.Add(row);
                }
                if (rows.Count >= limit) break;
            }
        }
        return FinishSearch(criteria, limit, rows, count, applied, nameSearch: false, unreadable);
    }

    private static readonly string[] ReadRowFields =
    [
        "UniqueId", "Name", "Age", "PositionCombinedString", "Club.Name", "ContractClub.Name",
        "FullContract.EndDateShortText", "TransferValueRange.TransferValueRangeString",
        "ContextContractWeeklyWage.DisplayValue", "ShortScoutRecommendation", "IsRetired", "CanBeOfferedContract"
    ];

    internal static PlayerSearchResultEntry? ReadMarketPlayer(string path, ref bool bound)
    {
        var fields = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var field in ReadRowFields)
            fields[field] = BindingAccess.TryReadOrBindString($"{path}.{field}", ref bound);
        if (!int.TryParse(fields["UniqueId"], out var id) || id <= 0 || string.IsNullOrWhiteSpace(fields["Name"])) return null;
        var age = int.TryParse(fields["Age"], out var readAge) ? readAge : 0;
        var statusList = ReadMarketStatus(path, "PlayerStatus", ref bound);
        var teamStatusList = ReadMarketStatus(path, "PlayerStatusFlagsForTeam", ref bound);
        bool? Status(int flag) => statusList?.Contains(flag) == true || teamStatusList?.Contains(flag) == true
            ? true : statusList is not null || teamStatusList is not null ? false : null;

        var club = string.IsNullOrWhiteSpace(fields["ContractClub.Name"]) ? fields["Club.Name"] : fields["ContractClub.Name"];
        var expiry = fields["FullContract.EndDateShortText"];
        var hasClub = !string.IsNullOrWhiteSpace(club);
        var noContract = expiry?.Trim().ToLowerInvariant() is "无" or "none" or "n/a" or "无合同";
        var retired = Status(21) == true ? true : bool.TryParse(fields["IsRetired"], out var isRetired) ? isRetired : (bool?)null;
        bool? free = hasClub || retired == true ? false : Status(18) == true || noContract ? true : null;
        return new PlayerSearchResultEntry
        {
            PlayerId = id, Name = fields["Name"]!, Club = club ?? string.Empty, Age = age,
            Position = fields["PositionCombinedString"] ?? string.Empty,
            ContractExpiry = noContract ? null : expiry,
            ValueText = fields["TransferValueRange.TransferValueRangeString"],
            WageText = fields["ContextContractWeeklyWage.DisplayValue"], ScoutGrade = fields["ShortScoutRecommendation"],
            HasFutureTransfer = Status(14), IsTransferListed = Status(5), IsLoanListed = Status(7), IsFreeAgent = free, IsRetired = retired,
            CanBeOfferedContract = bool.TryParse(fields["CanBeOfferedContract"], out var canOffer) ? canOffer : null
        };
    }

    private static bool PlaceRecruitmentRow(string path, TypedValue value) =>
        BindingAccess.TryGetValue(path)?.Pointer == value.Pointer || BindingAccess.TrySetNode(path, value);

    private static HashSet<int>? ReadMarketStatus(string path, string field, ref bool bound)
    {
        var source = BindingAccess.TryGetOrBindValue($"{path}.{field}", ref bound);
        var list = BindingAccess.TryGetValueList(source);
        if (list is null) return null;
        var flags = new HashSet<int>();
        for (var i = 0; i < list.Count; i++)
        {
            var row = $"{path}.{field}Rows.{i}";
            if (list[i] is { IsNull: false } item && PlaceRecruitmentRow(row, item) &&
                int.TryParse(BindingAccess.TryReadOrBindString($"{row}.StatusFlag", ref bound), out var flag))
                flags.Add(flag);
        }
        return flags.Count > 0 || list.Count == 0 ? flags : null;
    }

    private static bool MatchesMarketAge(string? text, SearchCriteria criteria) =>
        int.TryParse(text, out var age) && age > 0 &&
        (!criteria.MinAge.HasValue || age >= criteria.MinAge.Value) &&
        (!criteria.MaxAge.HasValue || age <= criteria.MaxAge.Value);

    private static ulong? ReadMarketNumber(string path, ref bool bound)
    {
        var value = BindingAccess.TryGetOrBindValue(path, ref bound);
        if (ulong.TryParse(BindingAccess.FormatTypedValue(value), out var number)) return number;
        if (value is null) return null;
        try
        {
            return value.Get<ulong>();
        }
        catch
        {
            var signed = BindingAccess.ReadLongValue(value);
            return signed is >= 0 ? (ulong)signed.Value : null;
        }
    }

    private static bool MatchesMarketPosition(string display, string? requested)
    {
        if (MarketPositionMask(requested) == 8192 && requested?.Equals("前腰", StringComparison.Ordinal) == true)
            return display.Contains("前腰", StringComparison.Ordinal) && display.Contains('中');
        if (requested?.Trim().ToUpperInvariant() is "边锋" or "WINGER")
            return display.Contains("wing", StringComparison.OrdinalIgnoreCase) ||
                display.Split(',').Any(part => part.Contains("前腰", StringComparison.Ordinal) &&
                    (part.Contains('左') || part.Contains('右')));
        return MatchesPlayerSearchPosition(display, requested);
    }

    private static ulong MarketPositionMask(string? position) => position?.Trim().ToUpperInvariant() switch
    {
        "GK" or "GOALKEEPER" or "门将" => 1,
        "DR" or "右后卫" => 4,
        "DL" or "左后卫" => 8,
        "DC" or "中卫" or "中后卫" => 16,
        "WBR" => 32,
        "WBL" => 64,
        "DM" or "后腰" => 128,
        "MR" => 256,
        "ML" => 512,
        "MC" or "CM" or "中前卫" => 1024,
        "AMR" or "右边锋" => 2048,
        "AML" or "左边锋" => 4096,
        "AMC" or "前腰" => 8192,
        "边锋" or "WINGER" => 2048 | 4096,
        "ST" or "STRIKER" or "前锋" => 16384,
        _ => 0
    };

    private static async Task<List<string>> ApplyMarketRulesAsync(SearchCriteria criteria, CancellationToken ct)
    {
        var position = MarketPositionMask(criteria.Position);
        if (position == 0 && criteria.MinAge is null && criteria.MaxAge is null) return [];
        var opened = await MainThreadDispatcher.RunAsync(() =>
            SendMarketEvent(MarketSearch, InteropEventIDs.EventFmxFilterStoreFilter), ct);
        if (!opened) return [];

        var applied = new List<string>();
        var committed = false;
        try
        {
            await Task.Delay(280, ct);
            if (position > 0)
            {
                const string rule = MarketSearch + ".PersonFilter.FilterRulePlayerPosition";
                if (await ApplyMarketRuleAsync(rule, 1, position, ct))
                    applied.Add("position");
                else if (!await DisableMarketRuleAsync(rule, ct))
                    return [];
            }
            if (criteria.MinAge.HasValue || criteria.MaxAge.HasValue)
            {
                const string rule = MarketSearch + ".PersonFilter.FilterRuleAge";
                ulong comparison = (criteria.MinAge, criteria.MaxAge) switch
                {
                    (not null, not null) => 16,
                    (not null, null) => 4,
                    _ => 8
                };
                if (await ApplyMarketRuleAsync(rule, comparison, null, ct) &&
                    await ApplyAgeBoundAsync(rule, "Min", criteria.MinAge, InteropEventIDs.EventFmxSelectFilterMinValue, ct) &&
                    await ApplyAgeBoundAsync(rule, "Max", criteria.MaxAge, InteropEventIDs.EventFmxSelectFilterMaxValue, ct))
                {
                    if (criteria.MinAge.HasValue) applied.Add("min_age");
                    if (criteria.MaxAge.HasValue) applied.Add("max_age");
                }
                else if (!await DisableMarketRuleAsync(rule, ct))
                    return [];
            }
            committed = applied.Count > 0;
            return applied;
        }
        finally
        {
            var restored = await MainThreadDispatcher.RunAsync(() =>
                SendMarketEvent(MarketSearch, InteropEventIDs.EventFmxFilterRestoreFilter, TypedValue.Create(committed)),
                CancellationToken.None);
            if (!restored) applied.Clear();
        }
    }

    private static async Task<bool> DisableMarketRuleAsync(string rule, CancellationToken ct) =>
        await SendMarketRuleAsync(rule, InteropEventIDs.EventFmxSelectFilterEnabled, () => TypedValue.Create(false), ct) &&
        await MainThreadDispatcher.RunAsync(() =>
        {
            var bound = false;
            return bool.TryParse(BindingAccess.TryReadOrBindString(rule + ".Enabled", ref bound), out var enabled) && !enabled;
        }, ct);

    private static async Task<bool> ApplyMarketRuleAsync(string rule, ulong comparison, ulong? value, CancellationToken ct)
    {
        (bool? Enabled, ulong? Comparison, ulong? Position) ReadRule()
        {
            var bound = false;
            return (
                bool.TryParse(BindingAccess.TryReadOrBindString(rule + ".Enabled", ref bound), out var enabled) ? enabled : null,
                ReadMarketNumber(rule + ".SelectedCompareFlag.ID", ref bound) ??
                    ReadMarketNumber(rule + ".SelectedCompareFlag", ref bound),
                value.HasValue ? ReadMarketNumber(rule + ".FilterValuePitchPosition", ref bound) : null);
        }
        await MainThreadDispatcher.RunAsync(ReadRule, ct);
        if (!await SendMarketRuleAsync(rule, InteropEventIDs.EventFmxSelectFilterEnabled, () => TypedValue.Create(true), ct) ||
            !await SendMarketRuleAsync(rule, InteropEventIDs.EventFmxSelectFilterCompareFlag, () => TypedValue.Create(comparison), ct))
            return false;

        if (value.HasValue &&
            !await SendMarketRuleAsync(rule, InteropEventIDs.EventFmxSelectFilterValue, () => TypedValue.Create(value.Value), ct))
            return false;

        var actual = await MainThreadDispatcher.RunAsync(ReadRule, ct);
        var verified = actual.Enabled == true &&
            (value.HasValue ? actual.Position == value && actual.Comparison is null or 1 : actual.Comparison == comparison);
        AssistantDiagnostics.Record("recruitment.rule", $"enabled={actual.Enabled} compare={actual.Comparison} position={actual.Position} verified={verified}");
        return verified;
    }

    private static async Task<bool> ApplyAgeBoundAsync(string rule, string edge, int? age, InteropEventIDs action, CancellationToken ct)
    {
        if (age is null) return true;
        var target = (ulong)age.Value;
        bool HasAge(string item, ref bool bound) =>
            ReadMarketNumber(item + ".ID", ref bound) == target ||
            ReadMarketNumber(item + ".PropertyValue", ref bound) == target ||
            ulong.TryParse(BindingAccess.TryReadOrBindString(item + ".Name", ref bound), out var namedAge) && namedAge == target;

        bool ReadSelectedAge()
        {
            var bound = false;
            return HasAge($"{rule}.{edge}Value", ref bound);
        }

        TypedValue? FindAge()
        {
            var bound = false;
            var listPath = $"{rule}.{edge}Items";
            var values = BindingAccess.TryGetValueList(BindingAccess.TryGetOrBindValue(listPath, ref bound));
            if (values is null) return null;
            for (var i = 0; i < values.Count; i++)
            {
                var row = $"{Market}.age{edge}.{i}";
                if (values[i] is { IsNull: false } item && PlaceRecruitmentRow(row, item) && HasAge(row, ref bound))
                    return item;
            }
            return null;
        }

        if (await MainThreadDispatcher.RunAsync(ReadSelectedAge, ct)) return true;
        if (await SendMarketRuleAsync(rule, action, FindAge, ct))
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                if (await MainThreadDispatcher.RunAsync(ReadSelectedAge, ct)) return true;
                await Task.Delay(180, ct);
            }
        }

        // The assigned value is checked in FM27 before the search can commit this criterion.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var sent = await SendMarketRuleAsync(rule, action,
                () => attempt == 0 ? TypedValue.Create(target) : TypedValue.Create(age.Value), ct);
            if (sent && await MainThreadDispatcher.RunAsync(ReadSelectedAge, ct)) return true;
        }
        AssistantDiagnostics.Record("recruitment.age", $"edge={edge} verified=false");
        return false;
    }

    private static async Task<bool> SendMarketRuleAsync(string rule, InteropEventIDs action, Func<TypedValue?> getData,
        CancellationToken ct)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var sent = await MainThreadDispatcher.RunAsync(() =>
                getData() is { IsNull: false } data && SendMarketEvent(rule, action, data), ct);
            await Task.Delay(180, ct);
            if (sent) return true;
        }
        return false;
    }

    private static PlayerSearchSnapshot FinishSearch(SearchCriteria criteria, int limit, List<PlayerSearchResultEntry> rows,
        int? nativeCount, List<string> applied, bool nameSearch, List<string>? unreadableRows = null)
    {
        var unverified = criteria.Statuses.Keys.Where(key => !applied.Contains(key)).ToList();
        if (criteria.MinAge.HasValue && !applied.Contains("min_age")) unverified.Add("min_age");
        if (criteria.MaxAge.HasValue && !applied.Contains("max_age")) unverified.Add("max_age");
        if (criteria.MaxValue.HasValue) unverified.Add("max_value");
        if (!string.IsNullOrWhiteSpace(criteria.Position) && !applied.Contains("position")) unverified.Add("position");

        bool MatchesStatus(PlayerSearchResultEntry row, KeyValuePair<string, bool> filter) =>
            applied.Contains(filter.Key) || (filter.Key switch
            {
                "transfer_listed" => row.IsTransferListed,
                "loan_listed" => row.IsLoanListed,
                "free_agent" => row.IsFreeAgent,
                "expiring_contract" => row.IsContractExpiring,
                _ => null
            }) == filter.Value;

        var matches = rows.DistinctBy(row => row.PlayerId)
            .Where(row => (!criteria.Statuses.GetValueOrDefault("free_agent") || row.IsRetired != true) &&
                (applied.Contains("position") || MatchesMarketPosition(row.Position, criteria.Position)) &&
                (!criteria.MinAge.HasValue || row.Age >= criteria.MinAge.Value) &&
                (!criteria.MaxAge.HasValue || row.Age > 0 && row.Age <= criteria.MaxAge.Value) &&
                (!criteria.MaxValue.HasValue || (row.IsFreeAgent == true ? 0m : ReadSearchUpperValue(row.ValueText)) is { } upper
                    && upper <= criteria.MaxValue.Value) &&
                criteria.Statuses.All(filter => MatchesStatus(row, filter)))
            .Take(limit)
            .Select(row => row with
            {
                IsTransferListed = applied.Contains("transfer_listed") ? true : row.IsTransferListed,
                IsLoanListed = applied.Contains("loan_listed") ? true : row.IsLoanListed,
                IsFreeAgent = applied.Contains("free_agent") ? true : row.IsFreeAgent,
                IsContractExpiring = applied.Contains("expiring_contract") ? true : row.IsContractExpiring
            }).ToList();

        var unreadable = unreadableRows ?? [];
        var note = nameSearch
            ? "FM27 global name search. Only readable player results are shown."
            : unverified.Count == 0
                ? criteria.Statuses.GetValueOrDefault("free_agent")
                    ? "The native count includes all out-of-contract records. Readable results exclude known retired players."
                    : "FM27 recruitment count and the readable result rows."
                : "Some criteria were checked on a bounded sample of game results. The native count is before those criteria.";
        if (unreadable.Count > 0)
            note += $" unreadableRows={unreadable.Count}: {string.Join("; ", unreadable.Take(6))}" +
                (unreadable.Count > 6 ? "; ..." : string.Empty);

        return new PlayerSearchSnapshot
        {
            IsPageOpen = !nameSearch,
            TotalMatches = unverified.Count == 0 && !criteria.Statuses.GetValueOrDefault("free_agent") ? nativeCount : null,
            NativeMatches = nativeCount, ReadableRows = rows.Count, Results = matches,
            NativeFilters = nameSearch ? ["query"] : [..applied], UnverifiedFilters = unverified,
            Note = note,
            UnreadableRows = unreadable
        };
    }

    private static async Task<(PlayerSearchResultEntry? Player, bool? IsFreeAgent)> VerifyRecruitmentTargetAsync(
        int? playerId, string? playerName, CancellationToken ct)
    {
        if (playerId is not > 0 || string.IsNullOrWhiteSpace(playerName)) return (null, null);

        PlayerSearchResultEntry? ReadVerified()
        {
            var bound = false;
            // Rows pinned by search_players and by the recruitment table reader stay verifiable here.
            var row = PinnedCandidateLookup.ReadPinnedRowOnMainThread(playerId.Value, ref bound);
            return row is not null && string.Equals(row.Name.Trim(), playerName.Trim(), StringComparison.OrdinalIgnoreCase)
                ? row : null;
        }

        var found = await MainThreadDispatcher.RunAsync(ReadVerified, ct);
        if (found is null)
        {
            var player = await new Fm27GameGateway().QueryPlayerDetailByIdAsync(playerId.Value, playerName, ct);
            if (player is null) return (null, null);
        }
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (found?.IsFreeAgent is not null) break;
            await Task.Delay(250, ct);
            found = await MainThreadDispatcher.RunAsync(ReadVerified, ct);
        }
        return (found, found?.IsFreeAgent);
    }
}
