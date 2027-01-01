using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Plugin.Runtime;

internal sealed class Fm27GameGateway(bool passive = false) : IGameGateway
{
    public IGameGateway ForPassiveReads() => new Fm27GameGateway(true);
    private static readonly SemaphoreSlim PlayerSearchGate = new(1);

    public async Task<PlayerSnapshot?> QueryPlayerDetailByIdAsync(int id, string playerName,
        CancellationToken cancellationToken = default)
    {
        var name = playerName.Trim();
        if (id <= 0 || name.Length is < 1 or > 65 || name.Any(char.IsControl)) return null;

        var before = await CaptureLightHeaderAsync(cancellationToken);
        if (!before.Save.IsLoaded) return null;
        var branch = before.Save.SaveBranchKey;
        var known = await QueryPlayerDetailAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);
        if ((await CaptureLightHeaderAsync(cancellationToken)).Save.SaveBranchKey != branch) return null;
        if (known is not null && (known.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(known.EnglishName, name, StringComparison.OrdinalIgnoreCase))) return known;

        if (passive) return null;
        await PlayerSearchGate.WaitAsync(cancellationToken);
        try
        {
            for (var i = 0; i < 3; i++)
            {
                if (await MainThreadDispatcher.RunAsync(() => GameStateReader.PreparePlayerSearchOnMainThread(branch), cancellationToken))
                    break;
                if (i == 2) return null;
                await Task.Delay(120, cancellationToken);
            }
            if (!await MainThreadDispatcher.RunAsync(() => GameStateReader.StartPlayerSearchOnMainThread(branch, name), cancellationToken))
                return null;

            var stopAt = Environment.TickCount64 + 8_000;
            PlayerSnapshot? found = null;
            do
            {
                await Task.Delay(180, cancellationToken);
                var (player, bound, stillCurrent) = await MainThreadDispatcher.RunAsync(() =>
                {
                    if (GameStateReader.CaptureLightHeaderOnMainThread().Save.SaveBranchKey != branch)
                        return (null, false, false);
                    var candidate = GameStateReader.ReadPlayerSearchOnMainThread(branch, id, name, out var warming);
                    return (candidate, warming, true);
                }, cancellationToken);
                if (!stillCurrent) return null;
                if (player is not null)
                {
                    found = player;
                    if (!bound && found.Attributes.Count > 0) return found;
                }
            }
            while (Environment.TickCount64 < stopAt);
            return found;
        }
        finally
        {
            PlayerSearchGate.Release();
        }
    }

    /// <summary>
    /// Rows pinned by search_players: open the candidate's native profile when FM27 allows it, otherwise return the
    /// readable recruitment row as a snapshot with source=recruitment_row and profileOpened=false.
    /// </summary>
    private async Task<PlayerSnapshot?> ReadPinnedCandidateAsync(int playerId, CancellationToken cancellationToken)
    {
        var mayOpen = !passive;
        var pinned = await MainThreadDispatcher.RunAsync(() =>
        {
            var bound = false;
            var row = PinnedCandidateLookup.ReadPinnedRowOnMainThread(playerId, ref bound);
            return (Row: row, Opened: mayOpen && row is not null && PinnedCandidateLookup.TryOpenPinnedProfileOnMainThread(playerId));
        }, cancellationToken);

        if (pinned.Opened)
        {
            await Task.Delay(700, cancellationToken);
            var id = playerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            PlayerSnapshot? best = null;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var opened = await ReadPlayerDetailWithWarmupAsync(id, cancellationToken);
                if (opened is not null && opened.PlayerId == playerId)
                {
                    best = opened;
                    // The card can report its id before its fields are populated; keep polling until it has loaded.
                    if (opened.Attributes.Count > 0) break;
                }
                await Task.Delay(250, cancellationToken);
            }

            if (best is not null) return MergeWithRow(best, pinned.Row);
        }

        return pinned.Row is { } candidate ? ToRecruitmentRowSnapshot(candidate) : null;
    }

    private static PlayerSnapshot MergeWithRow(PlayerSnapshot profile, PlayerSearchResultEntry? row)
    {
        if (row is null)
            return profile with
            {
                Source = string.IsNullOrWhiteSpace(profile.Source) ? "profile" : profile.Source,
                ProfileOpened = true
            };

        return profile with
        {
            Position = string.IsNullOrWhiteSpace(profile.Position) ? row.Position : profile.Position,
            Age = profile.Age > 0 ? profile.Age : row.Age,
            ContractExpiry = string.IsNullOrWhiteSpace(profile.ContractExpiry) ? row.ContractExpiry : profile.ContractExpiry,
            WageText = string.IsNullOrWhiteSpace(profile.WageText) ? row.WageText : profile.WageText,
            ScoutGrade = string.IsNullOrWhiteSpace(profile.ScoutGrade) ? row.ScoutGrade : profile.ScoutGrade,
            TransferValueRange = string.IsNullOrWhiteSpace(profile.TransferValueRange) ? row.ValueText : profile.TransferValueRange,
            EligibilityNote = string.IsNullOrWhiteSpace(profile.EligibilityNote) ? RowNote(row) : profile.EligibilityNote,
            Source = string.IsNullOrWhiteSpace(profile.Source) ? "profile" : profile.Source,
            ProfileOpened = true
        };
    }

    private static PlayerSnapshot ToRecruitmentRowSnapshot(PlayerSearchResultEntry row) => new()
    {
        PlayerId = row.PlayerId,
        Name = row.Name,
        Age = row.Age,
        Position = row.Position,
        ContractExpiry = row.ContractExpiry,
        WageText = row.WageText,
        ScoutGrade = row.ScoutGrade,
        TransferValueRange = row.ValueText,
        Source = "recruitment_row",
        ProfileOpened = false,
        // PlayerSnapshot has no club / free-agent / contract-offer fields, so the row facts travel here.
        EligibilityNote = RowNote(row)
    };

    private static string RowNote(PlayerSearchResultEntry row) =>
        $"recruitment row: club={row.Club}; freeAgent={Flag(row.IsFreeAgent)}; " +
        $"canBeOfferedContract={Flag(row.CanBeOfferedContract)}; transferListed={Flag(row.IsTransferListed)}; " +
        $"loanListed={Flag(row.IsLoanListed)}; retired={Flag(row.IsRetired)}";

    private static string Flag(bool? value) => value is null ? "unknown" : value.Value ? "true" : "false";

    internal Task<List<PlayerSearchResultEntry>> QueryRecruitmentNameAsync(string name, CancellationToken ct) =>
        QueryPersonNameAsync<PlayerSearchResultEntry>(name, GameStateReader.ReadRecruitmentNameOnMainThread, row => row.PlayerId, ct);

    internal Task<List<StaffSearchResultEntry>> QueryStaffNameAsync(string name, CancellationToken ct) =>
        QueryPersonNameAsync<StaffSearchResultEntry>(name, GameStateReader.ReadStaffNameOnMainThread, row => row.StaffId, ct);

    private delegate List<T>? NameReader<T>(string branch, string name, out bool bound);

    private async Task<List<T>> QueryPersonNameAsync<T>(string name, NameReader<T> read, Func<T, int> id, CancellationToken ct)
    {
        if (name.Length is < 1 or > 65 || name.Any(char.IsControl)) return [];
        var before = await CaptureLightHeaderAsync(ct);
        if (!before.Save.IsLoaded) return [];
        var branch = before.Save.SaveBranchKey;
        await PlayerSearchGate.WaitAsync(ct);
        try
        {
            for (var attempt = 0; attempt < 12; attempt++)
            {
                if (await MainThreadDispatcher.RunAsync(() => GameStateReader.PreparePlayerSearchOnMainThread(branch) &&
                    GameStateReader.StartPlayerSearchOnMainThread(branch, name), ct)) break;
                if (attempt == 11) return [];
                await Task.Delay(180, ct);
            }

            List<T>? found = null;
            for (var attempt = 0; attempt < 16; attempt++)
            {
                await Task.Delay(180, ct);
                var (rows, warming) = await MainThreadDispatcher.RunAsync(() =>
                {
                    var current = read(branch, name, out var bound);
                    return (current, bound);
                }, ct);
                if (rows is null) continue;
                if (rows.Count > 0 && !warming && found is not null &&
                    found.Select(id).SequenceEqual(rows.Select(id)))
                    return rows;
                if (rows.Count > 0 || found is null) found = rows;
            }
            return found ?? [];
        }
        finally
        {
            PlayerSearchGate.Release();
        }
    }

    public Task<GameSnapshot> CaptureLineupSnapshotAsync(int playerId, int slotIndex, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync((out bool bound) => GameStateReader.CaptureLineupSnapshotOnMainThread(playerId, slotIndex, out bound),
            cancellationToken);

    public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, cancellationToken);

    private static Task<PlayerSnapshot?> ReadPlayerDetailWithWarmupAsync(string query, CancellationToken ct) =>
        ReadWithBindingWarmupAsync((out bool bound) =>
        {
            var player = GameStateReader.QueryPlayerDetailOnMainThread(query, out bound);
            // Across save loads the person can resolve a few frames before their attribute values arrive,
            // even when all dynamic paths already exist and no new bindings were created on this pass.
            if (player is { Attributes.Count: 0 }) bound = true;
            return player;
        }, ct);

    public async Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default)
    {
        var player = await ReadPlayerDetailWithWarmupAsync(nameOrId, cancellationToken);
        if (player is not null)
            return player with { Source = string.IsNullOrWhiteSpace(player.Source) ? "profile" : player.Source };

        // Resolution order: squad list, open player card, visible recruitment rows and the binding-tree walk above,
        // then the rows pinned by search_players (fm27ai.g*.playerSearch.verified.*, fm27ai.market.rowN).
        if (int.TryParse(nameOrId, out var id))
            return id > 0 ? await ReadPinnedCandidateAsync(id, cancellationToken) : null;

        if (passive) return null;
        var branch = (await CaptureLightHeaderAsync(cancellationToken)).Save.SaveBranchKey;
        var rows = await QueryRecruitmentNameAsync(nameOrId, cancellationToken);
        var exact = rows.Where(row => string.Equals(row.Name.Trim(), nameOrId.Trim(), StringComparison.OrdinalIgnoreCase))
            .DistinctBy(row => row.PlayerId).Take(2).ToArray();
        if (exact.Length != 1 || (await CaptureLightHeaderAsync(cancellationToken)).Save.SaveBranchKey != branch)
            return null;
        return await QueryPlayerDetailByIdAsync(exact[0].PlayerId, exact[0].Name, cancellationToken);
    }

    public Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAndStandingsAsync(int futureCount, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync((out bool bound) => GameStateReader.QueryScheduleAndStandingsOnMainThread(futureCount, out bound), cancellationToken);

    public Task<(List<TrainingSessionSlot> UpcomingFixtures, string? LeagueStandingSummary, PostMatchReportSnapshot? LastMatch)>
        QueryScheduleAsync(int count, bool includeLast, CancellationToken cancellationToken) =>
        ReadWithBindingWarmupAsync((out bool bound) => GameStateReader.QueryScheduleAndStandingsOnMainThread(count, out bound, includeLast), cancellationToken);

    public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
        CaptureViewAsync(SnapshotView.Full, cancellationToken);

    public async Task<GameSnapshot> CaptureViewAsync(SnapshotView view, CancellationToken cancellationToken = default)
    {
        var snapshot = await ReadWithBindingWarmupAsync<GameSnapshot>(
            (out bool bound) => GameStateReader.CaptureViewOnMainThread(view, out bound), cancellationToken);

        // The live-statistics temp scopes populate a few frames after the first bind, so one light re-read
        // off the main thread lets a single get_live_match_state return them instead of an empty stats block.
        var statsPending = view is SnapshotView.Match or SnapshotView.Full &&
                           snapshot.Match.IsDuringMatch && snapshot.Match.LiveStats is null &&
                           NativeLiveMatchStatsReader.LastReadBoundStatsPaths;
        for (var attempt = 0; attempt < 2 && statsPending; attempt++)
        {
            await Task.Delay(250, cancellationToken);
            var refreshed = await MainThreadDispatcher.RunAsync(() => GameStateReader.CaptureViewOnMainThread(SnapshotView.Match, out _), cancellationToken);
            if (refreshed.Save.SaveBranchKey != snapshot.Save.SaveBranchKey || refreshed.Match.MatchId != snapshot.Match.MatchId)
                break;
            snapshot = snapshot with { Match = refreshed.Match };
            if (snapshot.Match.LiveStats is not null) break;
        }

        return snapshot;
    }

    public Task<List<LeagueTableRow>> QueryLeagueTableAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync(GameStateReader.ReadLeagueTableOnMainThread, cancellationToken);

    public Task<List<CompetitionTable>> QueryCompetitionTablesAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync(GameStateReader.ReadCompetitionTablesOnMainThread, cancellationToken, warmupPasses: 7);

    public Task<TacticDetailSnapshot?> QueryTacticDetailAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<TacticDetailSnapshot?>(GameStateReader.ReadTacticDetailOnMainThread, cancellationToken);

    public Task<SetPieceOverviewSnapshot?> QuerySetPiecesAsync(string? kind, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<SetPieceOverviewSnapshot?>((out bool newlyBound) =>
            GameStateReader.ReadSetPiecesOnMainThread(kind, out newlyBound), cancellationToken);

    public Task<SetPieceTakersSnapshot?> QuerySetPieceTakersAsync(string? kind, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<SetPieceTakersSnapshot?>((out bool newlyBound) =>
            NativeV101Readers.ReadSetPieceTakers(kind, out newlyBound), cancellationToken);

    public Task<PenaltiesSnapshot?> QueryPenaltiesAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<PenaltiesSnapshot?>((out bool newlyBound) =>
            NativeV101Readers.ReadPenalties(out newlyBound), cancellationToken);

    public Task<CaptainsSnapshot?> QueryCaptainsAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<CaptainsSnapshot?>((out bool newlyBound) =>
            NativeV101Readers.ReadCaptains(out newlyBound), cancellationToken);

    public Task<TrainingWeekStylesSnapshot?> QueryTrainingWeekStylesAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<TrainingWeekStylesSnapshot?>((out bool newlyBound) =>
            NativeV101Readers.ReadTrainingWeekStyles(out newlyBound), cancellationToken);

    public async Task<CoachAssignmentsSnapshot?> QueryCoachAssignmentsAsync(CancellationToken cancellationToken = default) =>
        await NativeCoachAssignments.ReadAsync(cancellationToken, passive);

    public Task<MentoringGroupsSnapshot?> QueryMentoringGroupsAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<MentoringGroupsSnapshot?>((out bool newlyBound) =>
            NativeV101Readers.ReadMentoringGroups(out newlyBound), cancellationToken);

    public async Task<PlayerTraitsSnapshot?> QueryPlayerTraitsAsync(string? playerQuery, CancellationToken cancellationToken = default) =>
        passive ? new PlayerTraitsSnapshot { Error = "Reading traits requires opening the player menu." }
            : await NativeV101Readers.ReadPlayerTraitsAsync(playerQuery, cancellationToken);

    public Task<OppositionInstructionsSnapshot?> QueryOppositionInstructionsAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync<OppositionInstructionsSnapshot?>((out bool newlyBound) =>
            NativeV101Readers.ReadOppositionInstructions(out newlyBound), cancellationToken);

    /// <summary>The next opponent's full intelligence package: team data, fixtures, squad, report page and inbox.</summary>
    public Task<OpponentIntelSnapshot?> QueryOpponentIntelAsync(OpponentIntelQueryOptions? options = null, CancellationToken cancellationToken = default) =>
        NativeOpponentIntelReader.QueryOpponentIntelAsync(passive
            ? (options ?? new OpponentIntelQueryOptions()) with { IncludeReportPage = false, IncludeInboxReports = false, IncludeOppositionInstructions = false }
            : options ?? new OpponentIntelQueryOptions(), cancellationToken);

    public Task<NavigationResultSnapshot> NavigateToScreenAsync(string screen, string? target = null, CancellationToken cancellationToken = default) =>
        NativeScreenNavigation.NavigateAsync(screen, target, cancellationToken);

    /// <summary>Navigation receipt with route, pageReady and the visible navigation entries on failure.</summary>
    internal Task<NavigationOutcome> NavigateWithOutcomeAsync(string screen, string? target = null,
        CancellationToken cancellationToken = default) =>
        NativeScreenNavigation.NavigateOutcomeAsync(screen, target, cancellationToken);

    public Task<GameFlowStateSnapshot> QueryGameFlowStateAsync(CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(NativeGameFlow.ReadGameFlowStateOnMainThread, cancellationToken);

    public Task<InboxListSnapshot> QueryInboxListAsync(string? filter, int limit, CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(() => NativeInboxAndTalk.ReadInboxListOnMainThread(filter, limit), cancellationToken);

    public Task<InboxMessageDetailSnapshot> QueryInboxMessageAsync(string messageId, CancellationToken cancellationToken = default) =>
        passive ? MainThreadDispatcher.RunAsync(() => NativeInboxAndTalk.ReadSelectedInboxMessageOnMainThread(messageId), cancellationToken)
            : NativeInboxAndTalk.ReadInboxMessageAsync(messageId, cancellationToken);

    public Task<ConversationSnapshot> QueryActiveConversationAsync(CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(NativeInboxAndTalk.ReadActiveConversationOnMainThread, cancellationToken);

    public Task<MatchDayFlowSnapshot> QueryMatchDayFlowAsync(CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(NativeMatchDayFlow.ReadMatchDayFlowOnMainThread, cancellationToken);

    public Task<List<PlayerSnapshot>> QueryDevelopmentSquadAsync(string squad, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync((out bool bound) =>
            GameStateReader.ReadDevelopmentSquadOnMainThread(squad, out bound), cancellationToken);

    public Task<SquadRegistrationSnapshot> QuerySquadRegistrationAsync(CancellationToken cancellationToken = default) =>
        passive ? MainThreadDispatcher.RunAsync(NativeClubAndTransfers.ReadVisibleRegistrationOnMainThread, cancellationToken)
            : NativeClubAndTransfers.QuerySquadRegistrationAutoNavAsync(cancellationToken);

    public Task<ShirtNumbersSnapshot> QueryShirtNumbersAsync(CancellationToken cancellationToken = default) =>
        passive ? MainThreadDispatcher.RunAsync(NativeClubAndTransfers.ReadShirtNumbersOnMainThread, cancellationToken)
            : NativeClubAndTransfers.QueryShirtNumbersAutoNavAsync(cancellationToken);

    public Task<SaveListSnapshot> QuerySaveListAsync(CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(NativeClubAndTransfers.ReadSaveListOnMainThread, cancellationToken);

    public Task<PlayerSearchSnapshot> QuerySearchPlayersAsync(string? filterJson, int limit, CancellationToken cancellationToken = default) =>
        passive ? MainThreadDispatcher.RunAsync(() => NativeClubAndTransfers.ReadVisibleMarket(filterJson, limit), cancellationToken)
            : NativeClubAndTransfers.QuerySearchPlayersAutoNavAsync(filterJson, limit, cancellationToken);

    public Task<StaffSearchSnapshot> QuerySearchStaffAsync(string? filterJson, int limit, CancellationToken cancellationToken = default) =>
        NativeClubAndTransfers.QuerySearchStaffAutoNavAsync(filterJson, limit, cancellationToken, passive);

    public Task<TransferOffersSnapshot> QueryTransferOffersAsync(CancellationToken cancellationToken = default) =>
        passive ? MainThreadDispatcher.RunAsync(NativeClubAndTransfers.ReadPassiveOffersOnMainThread, cancellationToken)
            : NativeClubAndTransfers.QueryTransferOffersAutoNavAsync(cancellationToken);

    public Task<ContractNegotiationSnapshot> QueryContractNegotiationAsync(string? playerQuery, CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync((out bool bound) => NativeClubAndTransfers.ReadContractNegotiationOnMainThread(playerQuery, out bound), cancellationToken);

    public Task<StaffResponsibilitiesSnapshot> QueryStaffResponsibilitiesAsync(CancellationToken cancellationToken = default) =>
        passive ? MainThreadDispatcher.RunAsync(NativeClubAndTransfers.ReadStaffResponsibilitiesOnMainThread, cancellationToken)
            : NativeClubAndTransfers.QueryStaffResponsibilitiesAutoNavAsync(cancellationToken);

    public async Task<System.Text.Json.JsonElement> QueryCareerProfileAsync(int playerId, CancellationToken cancellationToken = default)
    {
        var profile = await ReadWithBindingWarmupAsync((out bool newlyBound) =>
        {
            newlyBound = false;
            return playerId == 0
                ? NativeCareerReader.ReadManager(ref newlyBound)
                : NativeCareerReader.ReadPlayer(playerId, ref newlyBound);
        }, cancellationToken, warmupPasses: 8);
        return System.Text.Json.JsonSerializer.SerializeToElement(profile);
    }

    public Task<Dictionary<string, string>> QueryClubConfidenceAsync(CancellationToken cancellationToken = default) =>
        ReadWithBindingWarmupAsync(GameStateReader.ReadClubConfidenceOnMainThread, cancellationToken);

    public Task<BoardAndVisionSnapshot> QueryBoardAndVisionAsync(CancellationToken cancellationToken = default) =>
        passive ? MainThreadDispatcher.RunAsync(NativeClubAndTransfers.ReadBoardAndVisionOnMainThread, cancellationToken)
            : NativeClubAndTransfers.QueryBoardAndVisionAutoNavAsync(cancellationToken);

    public async Task<ScreenSnapshot> QueryScreenSnapshotAsync(ScreenSnapshotRequest request, CancellationToken cancellationToken = default)
    {
        var frame = await MainThreadDispatcher.RunAsync(() => NativeScreenSnapshot.Read(request), cancellationToken);
        if (request.Scroll == null || frame.AtBoundary == true) return frame;
        await Task.Delay(250, cancellationToken);
        var after = await MainThreadDispatcher.RunAsync(() => NativeScreenSnapshot.Read(request with { Scroll = null }), cancellationToken);
        return after with { AtBoundary = false };
    }

    public Task<UiDiagnosticsProbeSnapshot> QueryUiDiagnosticsProbeAsync(CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.RunAsync(NativeScreenshotAndDiagnostics.ReadUiDiagnosticsProbeOnMainThread, cancellationToken);

    public Task<IgePanelStateSnapshot> QueryIgePanelStateAsync(string? requestJson, CancellationToken cancellationToken = default) =>
        NativeIgeController.QueryIgePanelStateAsync(requestJson, cancellationToken, passive);

    public Task<JobCentreSnapshot> QueryJobCentreAsync(string? requestJson, CancellationToken cancellationToken = default) =>
        NativeJobCentreController.QueryJobCentreAsync(requestJson, cancellationToken, passive);

    public Task<WaitForMatchEventResult> WaitForMatchEventAsync(WaitForMatchEventRequest request, CancellationToken cancellationToken = default) =>
        LiveMatchEventWatcher.WaitForEventAsync(request, cancellationToken);

    public Task<MatchEventsQueryResult> QueryMatchEventsAsync(long sinceSeq, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult(LiveMatchEventWatcher.QueryEvents(sinceSeq, limit));

    internal delegate T ReadWithBindings<T>(out bool newlyBound);

    internal static async Task<T> ReadWithBindingWarmupAsync<T>(ReadWithBindings<T> read, CancellationToken cancellationToken, int warmupPasses = 4)
    {
        (T Value, bool NewlyBound) Read()
        {
            var value = read(out var bound);
            return (value, bound);
        }
        var (value, newlyBound) = await MainThreadDispatcher.RunAsync(Read, cancellationToken);

        // Lazy SI.Bindable paths populate over the next few Unity frames after first bind.
        for (var pass = 0; pass < warmupPasses && newlyBound; pass++)
        {
            await Task.Delay(220, cancellationToken);
            (value, newlyBound) = await MainThreadDispatcher.RunAsync(Read, cancellationToken);
        }

        return value;
    }

    public Task<GameActionApplyResult> ExecuteStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default) =>
        MainThreadDispatcher.MeasureActionAsync(() => GameActionExecutor.ExecuteAndVerifyAsync(step, currentSnapshot, cancellationToken));

    public Task<GameActionApplyResult> ReadbackStepAsync(
        ActionStep step,
        GameSnapshot currentSnapshot,
        CancellationToken cancellationToken = default) =>
        GameActionExecutor.ReadbackAsync(step, currentSnapshot, cancellationToken);
}
