using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Skills;

namespace Fm27AiAssistant.Core.Agent;

internal sealed partial class AgentToolExecutor
{
    internal const int ResultLimit = 2500;

    /// <summary>
    /// Keys the size trimmer must not drop. They carry the live in-match facts <c>get_live_match_state</c> exists to
    /// report (statistics, mentality, tactic slots and the opposing lineup), so trimming removes the bulky
    /// positional rows and low-value trailing keys first instead of silently hiding the new fields.
    /// </summary>
    private static readonly HashSet<string> TrimProtectedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "stats", "liveStats", "mentality", "availableMentalities", "mentalityDropdownEnabled",
        "activeTacticSlot", "tacticSlots", "opponentLineup",
        "injuredPlayers", "pendingSubstitutions", "usedSubstituteIds", "injuryHints", "sentOff",
        // liveStats internals, so a trim never drops one side or one statistic of the live readback.
        "home", "away", "source", "capturedMinute", "possession", "shots", "shotsOnTarget", "expectedGoals",
        "corners", "fouls", "offsides", "yellowCards", "redCards", "passesCompleted", "passesAttempted",
        "passCompletionPercent", "tacklesWon", "clearCutChances", "halfChances", "saves", "raw"
    };
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    private readonly IGameGateway _gateway;
    private readonly GameSnapshot _header;
    private readonly SaveMemoryStore? _memory;
    private readonly GlobalPreferencesStore? _globalPreferences;
    private readonly SkillCatalog? _skills;
    private readonly bool _english;
    private readonly string _userMessage;
    private readonly Lazy<Task<GameSnapshot>> _snapshot;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<ToolValue>>> _reads = new();

    /// <summary>
    /// Staging reads (the FM27 page queries a proposal builder needs) are memoised per executor instance, so a
    /// batch that stages several changes pays one game round trip per query type instead of one per item.
    /// A new tool call builds a new executor, so every call still starts from a fresh read.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _stagingReads = new();

    internal AgentToolExecutor(IGameGateway gateway, GameSnapshot header, SaveMemoryStore memory,
        SkillCatalog skills, bool english, CancellationToken cancellationToken,
        string userMessage = "", GlobalPreferencesStore? globalPreferences = null)
        : this(gateway, header, english, cancellationToken)
    {
        _memory = memory;
        _globalPreferences = globalPreferences ?? new GlobalPreferencesStore();
        _skills = skills;
        _userMessage = userMessage ?? string.Empty;
    }

    internal AgentToolExecutor(IGameGateway gateway, GameSnapshot header, bool english, CancellationToken cancellationToken)
    {
        _gateway = gateway;
        _header = header;
        _english = english;
        _userMessage = string.Empty;
        _snapshot = new Lazy<Task<GameSnapshot>>(() => CaptureTurnSnapshotAsync(cancellationToken));
    }

    internal async Task<GameToolResult> ExecuteGameToolAsync(string name, JsonElement args, CancellationToken cancellationToken)
    {
        if (args.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Tool arguments must be a JSON object.");

        if (AgentToolRegistry.IsProposal(name))
        {
            var snapshot = name == "propose_squad_or_training_action" && Read(args, "action_kind") == "ApplyPreMatchLineupSlot"
                && args.TryGetProperty("target_player_id", out var playerId) && playerId.TryGetInt32(out var player)
                && args.TryGetProperty("parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Object
                && parameters.EnumerateObject().FirstOrDefault(p => p.Name.Equals("slotIndex", StringComparison.OrdinalIgnoreCase))
                    .Value is { ValueKind: JsonValueKind.Number or JsonValueKind.String } slotValue
                && int.TryParse(slotValue.ToString(), out var lineupSlot)
                ? await _gateway.CaptureLineupSnapshotAsync(player, lineupSlot, cancellationToken)
                : name is "propose_match_substitution" or "propose_player_tweak" or "propose_live_tweak"
                    ? await _gateway.CaptureViewAsync(SnapshotView.Tactics, cancellationToken)
                    : await SnapshotAsync();
            VerifyBranch(snapshot);
            var (live, navigation) = await PrepareSetupPageAsync(name, args, snapshot, cancellationToken);
            BeginStagingScope();
            var proposal = await BuildProposal(name, args, live, cancellationToken);
            ValidateProposal(proposal, live);
            return new GameToolResult(null, proposal, live, navigation);
        }

        var value = await ReadAsync(name, args, cancellationToken);
        return new GameToolResult(JsonSerializer.SerializeToElement(value.Payload, Json), null, null);
    }

    internal Task<GameSnapshot> SnapshotAsync() => _snapshot.Value;

    internal GameSnapshot? CapturedSnapshot => _snapshot.IsValueCreated && _snapshot.Value.IsCompletedSuccessfully
        ? _snapshot.Value.Result : null;

    private async Task<GameSnapshot> CaptureTurnSnapshotAsync(CancellationToken ct)
    {
        var snapshot = await _gateway.CaptureSnapshotAsync(ct);
        VerifyBranch(snapshot);
        return snapshot;
    }

    /// <summary>
    /// Starts a new staging scope. Reads are memoised for one proposal build (so a batch hits the game pipe once
    /// per query type), but a later tool call must still observe fresh FM27 state.
    /// </summary>
    internal void BeginStagingScope() => _stagingReads.Clear();

    /// <summary>Runs a staging read once per staging scope and reuses the result afterwards.</summary>
    private Task<T> CachedStagingRead<T>(string key, Func<Task<T>> read)
    {
        var entry = (StagingRead<T>)_stagingReads.GetOrAdd(key, _ => new StagingRead<T>(read));
        return entry.Value.Value;
    }

    /// <summary>One memoised staging read; the lazy keeps a racing second caller from reading FM27 twice.</summary>
    private sealed class StagingRead<T>
    {
        public StagingRead(Func<Task<T>> read) => Value = new Lazy<Task<T>>(read);
        public Lazy<Task<T>> Value { get; }
    }

    private Task<TacticDetailSnapshot?> CachedTacticDetailAsync(CancellationToken ct) =>
        CachedStagingRead("tactic_detail", () => _gateway.QueryTacticDetailAsync(ct));

    private Task<SetPieceOverviewSnapshot?> CachedSetPiecesAsync(string? kind, CancellationToken ct) =>
        CachedStagingRead("set_pieces:" + StagingReadKey(kind), () => _gateway.QuerySetPiecesAsync(kind, ct));

    private Task<SetPieceTakersSnapshot?> CachedSetPieceTakersAsync(string? kind, CancellationToken ct) =>
        CachedStagingRead("set_piece_takers:" + StagingReadKey(kind), () => _gateway.QuerySetPieceTakersAsync(kind, ct));

    private Task<PenaltiesSnapshot?> CachedPenaltiesAsync(CancellationToken ct) =>
        CachedStagingRead("penalties", () => _gateway.QueryPenaltiesAsync(ct));

    private Task<CaptainsSnapshot?> CachedCaptainsAsync(CancellationToken ct) =>
        CachedStagingRead("captains", () => _gateway.QueryCaptainsAsync(ct));

    private Task<TrainingWeekStylesSnapshot?> CachedTrainingWeekStylesAsync(CancellationToken ct) =>
        CachedStagingRead("training_week_styles", () => _gateway.QueryTrainingWeekStylesAsync(ct));

    private Task<CoachAssignmentsSnapshot?> CachedCoachAssignmentsAsync(CancellationToken ct) =>
        CachedStagingRead("coach_assignments", () => _gateway.QueryCoachAssignmentsAsync(ct));

    private Task<MentoringGroupsSnapshot?> CachedMentoringGroupsAsync(CancellationToken ct) =>
        CachedStagingRead("mentoring_groups", () => _gateway.QueryMentoringGroupsAsync(ct));

    private Task<OppositionInstructionsSnapshot?> CachedOppositionInstructionsAsync(CancellationToken ct) =>
        CachedStagingRead("opposition_instructions", () => _gateway.QueryOppositionInstructionsAsync(ct));

    private static string StagingReadKey(string? kind) =>
        string.IsNullOrWhiteSpace(kind) ? string.Empty : kind.Trim().ToLowerInvariant();

    private async Task<(GameSnapshot, NavigationResultSnapshot?)> PrepareSetupPageAsync(string name, JsonElement args, GameSnapshot live, CancellationToken ct)
    {
        if (name != "propose_setup_wizard" || Read(args, "target") != "set_pieces" ||
            !live.Save.IsLoaded || !live.CanApplyWrites || live.Match.IsDuringMatch || live.Tactic.NeedsSetPieceSetup)
            return (live, null);

        var navigation = await _gateway.NavigateToScreenAsync("set_pieces", null, ct);
        if (!navigation.Navigated) throw new InvalidOperationException(navigation.Message);
        var refreshed = await CaptureTurnSnapshotAsync(ct);
        if (!refreshed.Tactic.NeedsSetPieceSetup)
            throw new InvalidOperationException($"Opened set_pieces via {navigation.Route}, but setup is not required or not yet ready. Check get_set_pieces_and_roles.");
        return (refreshed, navigation);
    }

    private void VerifyBranch(GameSnapshot snapshot)
    {
        if (snapshot.Save.SaveBranchKey != _header.Save.SaveBranchKey)
        {
            throw new InvalidOperationException(_english ? "The active save changed during this turn." : "本轮对话期间已切换存档。");
        }
    }

    internal async Task<AgentToolResult> ExecuteAsync(LlmToolCall call, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        var isProposal = AgentToolRegistry.IsProposal(call.Name);
        var cached = false;
        string argumentsSummary = Compact(call.ArgumentsJson, 130);
        ToolValue value;
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(call.ArgumentsJson) ? "{}" : call.ArgumentsJson);
            var args = document.RootElement;
            if (args.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("Tool arguments must be a JSON object.");
            }
            if (isProposal)
            {
                var live = await _gateway.CaptureSnapshotAsync(ct);
                VerifyBranch(live);
                var (prepared, previewNavigation) = await PrepareSetupPageAsync(call.Name, args, live, ct);
                live = prepared;
                BeginStagingScope();
                var proposal = await BuildProposal(call.Name, args, live, ct);
                ValidateProposal(proposal, live);
                var intensityPreview = proposal.Steps.Any(step => step.Kind == AssistantActionKind.ApplyIndividualTraining &&
                    step.Parameters.GetValueOrDefault("part") == "intensity");
                value = new ToolValue(new
                {
                    ok = true, staged = true, proposal.ProposalId, previewNavigation, warnings = proposal.PreApplyWarnings,
                    navigationHint = intensityPreview ? ToolNavigationHints.ForMissingScreen(ToolNavigationHints.TrainingScreen, _english
                        ? "If the Training Intensity page is closed, click Open Training, then select Training Intensity before confirming."
                        : "若尚未打开训练强度页，先点击打开训练，再进入「训练强度」后确认。") : null
                },
                    _english ? "Awaiting player confirmation" : "已暂存，等待玩家确认", proposal);
            }
            else if (call.Name == "update_save_memory")
            {
                var current = await _gateway.CaptureLightHeaderAsync(ct);
                VerifyBranch(current);
                value = UpdateMemory(args, current);
            }
            else
            {
                var canonical = JsonSerializer.Serialize(Canonicalize(args));
                var read = new Lazy<Task<ToolValue>>(() => ReadAsync(call.Name, args, ct));
                var entry = _reads.GetOrAdd(call.Name + ":" + canonical, read);
                cached = !ReferenceEquals(entry, read);
                value = await entry.Value;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            value = new ToolValue(new { ok = false, error = Compact(ex.Message, 400) }, Compact(ex.Message, 150), Success: false);
        }

        var payload = JsonSerializer.SerializeToNode(value.Payload, Json)!.AsObject();
        if (cached) payload["cached"] = true;
        var navigation = (payload["data"] as JsonObject)?["navigationHint"] as JsonObject ??
            payload["navigationHint"] as JsonObject;
        return new AgentToolResult(Limit(payload), new AgentToolCallRecord
        {
            CallId = call.Id,
            ToolName = call.Name,
            ArgumentsSummary = argumentsSummary,
            IsWriteProposalTool = isProposal,
            Success = value.Success,
            ResultSummary = Compact(value.Summary, 150),
            DurationMs = timer.ElapsedMilliseconds,
            NavigationScreen = navigation?["screen"]?.GetValue<string>()
        }, value.Proposal);
    }

    private async Task<ToolValue> ReadAsync(string name, JsonElement args, CancellationToken ct)
    {
        switch (name)
        {
            case "load_skill":
                var skill = Required(args, "skill_name");
                var body = _skills!.Load(skill, _english);
                return body is null
                    ? new ToolValue(new { ok = false, error = "Skill not found", available = _skills.List(_english) }, "Skill not found", Success: false)
                    : Data(new { name = skill, body }, skill);
            case "get_save_memory":
                var currentHeader = await _gateway.CaptureLightHeaderAsync(ct);
                VerifyBranch(currentHeader);
                return ReadMemory(currentHeader);
            case "get_player_detail":
            {
                var query = Read(args, "query");
                var playerIdArg = args.TryGetProperty("player_id", out var pid) && pid.ValueKind == JsonValueKind.Number
                    ? pid.GetInt32()
                    : 0;
                if (string.IsNullOrWhiteSpace(query) && playerIdArg <= 0) query = Read(args, "player_name");
                if (string.IsNullOrWhiteSpace(query) && playerIdArg <= 0)
                    throw new ArgumentException("Provide query (name or ID) or player_id.");
                return await PlayerAsync(query ?? string.Empty, Read(args, "player_name"), playerIdArg > 0 ? playerIdArg : null, ct);
            }
            case "get_inbox_and_alerts":
                var alertsSnapshot = await SnapshotAsync();
                return Alerts(alertsSnapshot, Flag(args, "include_messages", true));
            case "get_schedule_and_standings":
                var includeLast = Flag(args, "include_last_match", true);
                var schedule = await _gateway.QueryScheduleAsync(Number(args, "future_count", 8, 20), includeLast, ct);
                var leagueTable = Flag(args, "include_league_table", false)
                    ? await _gateway.QueryLeagueTableAsync(ct) : null;
                var competitionTables = Flag(args, "include_competition_tables", false)
                    ? await _gateway.QueryCompetitionTablesAsync(ct) : null;
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                var last = includeLast ? schedule.LastMatch : null;
                var timeline = last is null ? null : PostMatchDevelopmentAnalyzer.BuildUnifiedTimeline(last,
                    _memory?.Load(_header.Save).AppliedActions ?? new List<AppliedActionRecord>());
                return Data(new { upcomingFixtures = schedule.UpcomingFixtures, leagueStandingSummary = schedule.LeagueStandingSummary, leagueTable, competitionTables,
                    lastMatchRequested = includeLast, lastMatchAvailable = last != null,
                    lastMatch = last is null ? null : new { last.MatchId, last.MatchDate, last.OpponentName, last.FinalScore,
                        last.DataHubSummary, last.OfficialAnalysisNotes, timeline = timeline?.Timeline } },
                    $"{schedule.UpcomingFixtures.Count} fixtures · {last?.FinalScore}");
            case "get_tactic_instructions":
            {
                var detail = await _gateway.QueryTacticDetailAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (detail is null || !string.IsNullOrWhiteSpace(detail.Error))
                    return new ToolValue(new { ok = false, error = detail?.Error ?? (_english
                        ? "FM27 did not return the tactic's instructions."
                        : "FM27 没有返回战术指令。"), navigationHint = ToolNavigationHints.Tactics(_english) },
                        "Instructions unavailable", Success: false);
                var scope = Read(args, "scope") ?? "all";
                if (scope is not ("team" or "players" or "all")) throw new ArgumentException("Invalid instruction scope.");
                var phase = Read(args, "phase") ?? "both";
                if (phase is not ("ip" or "oop" or "both")) throw new ArgumentException("Invalid instruction phase.");
                int? slotFilter = args.TryGetProperty("slot_index", out var slotValue) && slotValue.ValueKind == JsonValueKind.Number
                    ? slotValue.GetInt32() : null;
                var team = scope is "team" or "all"
                    ? detail.TeamInstructions.Where(i => phase == "both" || i.Phase == phase).Select(i => new { i.Id, i.Name, i.Phase, i.Value, i.ValueId, i.Locked,
                        options = i.Options.Select(o => new { o.Id, o.Name }).ToList() }).ToList() : null;
                var players = scope is "players" or "all"
                    ? detail.Players.Where(p => slotFilter is null || p.SlotIndex == slotFilter.Value).Select(p => new
                    {
                        slot = p.SlotIndex, player = p.PlayerName, p.Position,
                        instructions = p.Instructions.Where(i => phase == "both" || i.Phase == phase)
                            .Select(i => new { i.Id, i.Name, i.Phase, i.Value, i.ValueId, i.Locked,
                                options = i.Options.Select(o => new { o.Id, o.Name }).ToList() }).ToList()
                    }).ToList() : null;
                return Data(new { team, players, navigationHint = detail.NavigationHint }, _english
                    ? $"{detail.TeamInstructions.Count} team instructions · {detail.Players.Count} players"
                    : $"{detail.TeamInstructions.Count} 条球队指令 · {detail.Players.Count} 名球员");
            }
            case "get_set_pieces":
            {
                var requestedKind = Read(args, "kind");
                var overview = await _gateway.QuerySetPiecesAsync(requestedKind, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (overview is null)
                    return new ToolValue(new { ok = false, pageReady = false, nextAction = "navigate_to_screen", error = _english
                        ? "FM27 did not return set-piece routines."
                        : "FM27 没有返回定位球 routine。", navigationHint = ToolNavigationHints.SetPieces(_english) },
                        "Set pieces unavailable", Success: false);
                if (!string.IsNullOrWhiteSpace(overview.Error))
                    return new ToolValue(new { ok = false, pageReady = false, nextAction = "navigate_to_screen", error = overview.Error,
                        navigationHint = ToolNavigationHints.SetPieces(_english) }, "Set pieces unavailable", Success: false);
                if (overview.NeedsSetup)
                    return Data(new { needsSetup = true, pageReady = false, nextAction = "propose_setup_wizard", overview.Routines, overview.NavigationHint }, "Set-piece setup required");
                var kind = requestedKind;
                var routines = overview.Routines
                    .Where(r => string.IsNullOrWhiteSpace(kind) || kind.Equals("all", StringComparison.OrdinalIgnoreCase) ||
                                r.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase))
                    .Select(r => new
                    {
                        r.Kind, r.Delivery, r.Aim, r.AimChoices, r.Taker,
                        duties = r.Duties.Select(d => new { d.Place, d.Group, d.Task, d.Otherwise, d.Choices }).ToList()
                    }).ToList();
                return Data(new { routines, pageReady = routines.Count > 0, nextAction = routines.Count > 0 ? null : "navigate_to_screen", navigationHint = overview.NavigationHint },
                    $"{routines.Count} set-piece routines");
            }
            case "get_set_piece_takers":
            {
                var requestedKind = Read(args, "kind");
                var takers = await _gateway.QuerySetPieceTakersAsync(requestedKind, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (takers is null || !takers.IsOpen || !string.IsNullOrWhiteSpace(takers.Error))
                    return new ToolValue(new
                    {
                        ok = false, pageReady = false, nextAction = "navigate_to_screen",
                        error = takers?.Error ?? (_english
                            ? "FM27's Set Piece Takers lists are not open."
                            : "FM27 当前未打开定位球主罚者列表。"),
                        activeKind = takers?.ActiveKind,
                        navigationHint = ToolNavigationHints.SetPieceTakers(_english)
                    }, "Set piece takers unavailable", Success: false);
                return Data(new
                {
                    pageReady = true, takers.ActiveKind,
                    takers.IsOpen,
                    sides = takers.Sides.Select(side => new
                    {
                        side.Side,
                        takers = side.Takers.Select(t => new { t.Order, t.Name, t.PlayerId }).ToList()
                    }).ToList()
                }, $"{takers.ActiveKind ?? "set-piece"} takers · {takers.Sides.Sum(x => x.Takers.Count)} entries");
            }
            case "get_penalties":
            {
                var penalties = await _gateway.QueryPenaltiesAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (penalties is null || !penalties.IsOpen || !string.IsNullOrWhiteSpace(penalties.Error))
                    return new ToolValue(new
                    {
                        ok = false, pageReady = false, nextAction = "navigate_to_screen",
                        error = penalties?.Error ?? (_english
                            ? "FM27's Penalties page is not open."
                            : "FM27 当前未打开点球页面。"),
                        navigationHint = ToolNavigationHints.Penalties(_english)
                    }, "Penalties unavailable", Success: false);
                return Data(new
                {
                    pageReady = true, penalties.IsOpen,
                    takers = penalties.Takers.Select(t => new { t.Order, t.Name, t.PlayerId, t.LineupStatus }).ToList(),
                    rules = penalties.Rules.Select(r => new { r.Key, r.Label, r.Enabled }).ToList()
                }, $"{penalties.Takers.Count} penalty takers · {penalties.Rules.Count} rules");
            }
            case "get_captains":
            {
                var captains = await _gateway.QueryCaptainsAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (captains is null || !string.IsNullOrWhiteSpace(captains.Error))
                    return new ToolValue(new
                    {
                        ok = false, pageReady = false, nextAction = "navigate_to_screen",
                        error = captains?.Error ?? (_english
                            ? "FM27 did not return captain information."
                            : "FM27 未返回队长信息。"),
                        navigationHint = ToolNavigationHints.Captains(_english)
                    }, "Captains unavailable", Success: false);
                return Data(new
                {
                    captain = new { name = captains.CaptainName, id = captains.CaptainId },
                    viceCaptain = new { name = captains.ViceCaptainName, id = captains.ViceCaptainId },
                    standIns = captains.StandIns.Select(st => new { st.Rank, st.Name, st.PlayerId }).ToList(),
                    pageReady = captains.IsPageOpen, nextAction = captains.IsPageOpen ? null : "navigate_to_screen",
                    captains.IsPageOpen,
                    captains.CanChangeCaptain,
                    captains.CanChangeViceCaptain,
                    captains.CanQuickPickStandIns,
                    captains.CaptainCandidates,
                    captains.ViceCaptainCandidates,
                    captains.CaptainChoices,
                    captains.ViceCaptainChoices,
                    navigationHint = captains.IsPageOpen ? null : ToolNavigationHints.Captains(_english)
                }, $"Captain: {captains.CaptainName ?? "-"} · Vice: {captains.ViceCaptainName ?? "-"}");
            }
            case "get_training_week_styles":
            {
                var styles = await _gateway.QueryTrainingWeekStylesAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (styles is null || !styles.IsPageOpen || !string.IsNullOrWhiteSpace(styles.Error))
                    return new ToolValue(new
                    {
                        ok = false,
                        error = styles?.Error ?? (_english
                            ? "FM27's Training Overview page is not open."
                            : "FM27 当前未打开训练总览页面。"),
                        navigationHint = ToolNavigationHints.Training(_english)
                    }, "Training week styles unavailable", Success: false);
                return Data(new
                {
                    styles.IsPageOpen,
                    weeks = styles.Weeks.Select(w => new { w.WeekStartDate, w.CurrentStyle, w.Editable }).ToList(),
                    visibleCatalogOptions = styles.VisibleCatalogOptions.Select(o => new
                    {
                        o.Id, o.Category, o.Name, o.Description, o.Recommended
                    }).ToList()
                }, $"{styles.Weeks.Count} training weeks");
            }
            case "get_coach_assignments":
            {
                var coaches = await _gateway.QueryCoachAssignmentsAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (coaches is null || !coaches.IsPageOpen || !string.IsNullOrWhiteSpace(coaches.Error))
                    return new ToolValue(new
                    {
                        ok = false,
                        error = coaches?.Error ?? (_english
                            ? "FM27's Coach Assignments page is not open."
                            : "FM27 当前未打开教练分工页面。"),
                        navigationHint = ToolNavigationHints.CoachAssignments(_english)
                    }, "Coach assignments unavailable", Success: false);
                return Data(new
                {
                    coaches.IsPageOpen,
                    coaches.CanAutoAssign,
                    coaches.CanClearAll,
                    areas = coaches.Areas.Select(a => new { a.Key, a.Label, a.Workload, a.WorkloadCode, a.LeadStars }).ToList(),
                    coaches = coaches.Coaches.Select(c => new
                    {
                        c.Name, c.Role,
                        areas = c.Areas.Select(cell => new { cell.AreaKey, cell.Assigned, cell.Enabled, cell.Stars }).ToList()
                    }).ToList()
                }, $"{coaches.Coaches.Count} coaches · {coaches.Areas.Count} areas");
            }
            case "get_mentoring_groups":
            {
                var mentoring = await _gateway.QueryMentoringGroupsAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (mentoring is null || !string.IsNullOrWhiteSpace(mentoring.Error))
                    return new ToolValue(new
                    {
                        ok = false,
                        error = mentoring?.Error ?? (_english
                            ? "FM27 did not return mentoring groups."
                            : "FM27 未返回师徒小组。"),
                        navigationHint = ToolNavigationHints.Mentoring(_english)
                    }, "Mentoring groups unavailable", Success: false);
                return Data(new
                {
                    groups = mentoring.Groups.Select(g => new
                    {
                        g.Index, g.Name,
                        members = g.Members.Select(m => new { m.PlayerId, m.Name, m.Personality }).ToList()
                    }).ToList(),
                    mentoring.IsPageOpen,
                    mentoring.CanAddGroup,
                    mentoring.CanAutoAssign,
                    navigationHint = mentoring.IsPageOpen ? null : ToolNavigationHints.Mentoring(_english)
                }, $"{mentoring.Groups.Count} mentoring groups");
            }
            case "get_player_traits":
            {
                var playerQuery = Read(args, "player");
                var traits = await _gateway.QueryPlayerTraitsAsync(playerQuery, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (traits is null || !traits.IsPageOpen || !string.IsNullOrWhiteSpace(traits.Error))
                    return new ToolValue(new
                    {
                        ok = false,
                        error = traits?.Error ?? (_english
                            ? "FM27's Player Development > Training page is not open."
                            : "FM27 当前未打开球员的「发展 > 训练」页面。"),
                        navigationHint = ToolNavigationHints.PlayerTraining(_english)
                    }, "Player traits unavailable", Success: false);
                return Data(new
                {
                    traits.PlayerName,
                    traits.PlayerId,
                    traits.CurrentTraining,
                    removableTraits = traits.RemovableTraits.Select(t => new { t.Name, t.Shown, t.Path }).ToList(),
                    teachableTraits = traits.TeachableTraits.Select(t => new { t.Name, t.Shown, t.Category, t.Path }).ToList(),
                    traits.IsPageOpen
                }, $"{traits.PlayerName ?? "player"} · {traits.RemovableTraits.Count} removable / {traits.TeachableTraits.Count} teachable");
            }
            case "get_opponent_intel":
            {
                // Fast path: read the opponent intelligence directly instead of capturing the full snapshot.
                var options = new OpponentIntelQueryOptions
                {
                    IncludeSquad = Flag(args, "include_squad", true),
                    IncludeRecentMatches = Flag(args, "include_recent_matches", true),
                    IncludeReportPage = Flag(args, "include_report_page", true),
                    IncludeInboxReports = Flag(args, "include_inbox_reports", true),
                    IncludeOppositionInstructions = Flag(args, "include_opposition_instructions", false)
                };
                var intel = await _gateway.QueryOpponentIntelAsync(options, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (intel is null)
                    return new ToolValue(new
                    {
                        ok = false, status = "NotReady",
                        error = _english ? "FM27 did not return opponent intel." : "FM27 未返回对手情报。"
                    }, "Opponent intel unavailable", Success: false);
                return Data(intel, _english
                    ? $"{intel.OpponentName} · {intel.RecentForm ?? "no form"} · {intel.MissingDataNotes.Count} gaps"
                    : $"{intel.OpponentName} · {intel.RecentForm ?? "无近期战绩"} · {intel.MissingDataNotes.Count} 项缺口");
            }
            case "get_opposition_instructions":
            {
                var opp = await _gateway.QueryOppositionInstructionsAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (opp is null)
                    return new ToolValue(new
                    {
                        ok = false,
                        error = _english ? "FM27 did not return opposition instructions." : "FM27 未返回对手指令。",
                        navigationHint = ToolNavigationHints.OppositionInstructions(_english)
                    }, "Opposition instructions unavailable", Success: false);
                if (!opp.HasNextMatch || opp.IsFriendly)
                    return Data(new
                    {
                        opp.HasNextMatch, opp.IsFriendly, opp.NextCompetition, opp.NextOpponent,
                        players = new List<object>(), opp.IsPageOpen,
                        note = !opp.HasNextMatch
                            ? (_english ? "No upcoming match." : "当前没有下一场比赛。")
                            : (_english ? "Next match is a friendly; FM27 has no opposition instructions for friendlies." : "下一场是友谊赛，FM27 对友谊赛不提供对手指令。")
                    }, opp.IsFriendly ? "Friendly match (no opposition instructions)" : "No upcoming match");
                if (!opp.IsPageOpen || !string.IsNullOrWhiteSpace(opp.Error))
                    return new ToolValue(new
                    {
                        ok = false,
                        error = opp.Error ?? (_english
                            ? "FM27's Opposition Instructions page is not open."
                            : "FM27 当前未打开对手指令页面。"),
                        opp.NextCompetition, opp.NextOpponent,
                        navigationHint = ToolNavigationHints.OppositionInstructions(_english)
                    }, "Opposition instructions unavailable", Success: false);
                return Data(new
                {
                    opp.NextCompetition, opp.NextOpponent, opp.IsFriendly, opp.HasNextMatch,
                    opp.IsPageOpen, opp.CanApplyAdvice, opp.CanClear,
                    players = opp.Players.Select(p => new
                    {
                        p.Name,
                        marking = new { p.Marking.Value, p.Marking.Choices },
                        pressing = new { p.Pressing.Value, p.Pressing.Choices },
                        tackling = new { p.Tackling.Value, p.Tackling.Choices },
                        foot = new { p.Foot.Value, p.Foot.Choices }
                    }).ToList()
                }, $"{opp.Players.Count} opposition players");
            }
            case "navigate_to_screen":
            {
                var screen = Required(args, "screen").Trim().ToLowerInvariant();
                var target = screen == "player_training" ? Read(args, "player") : Read(args, "kind");
                if (screen == "player_training" && string.IsNullOrWhiteSpace(target))
                    throw new ArgumentException("player is required when screen is player_training.");
                var nav = await _gateway.NavigateToScreenAsync(screen, target, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (!nav.Navigated)
                    return new ToolValue(new { ok = false, nav.Navigated, nav.Screen, nav.Target, nav.PageReady, nav.Route, nav.AvailableEntries, error = nav.Message },
                        nav.Message, Success: false);
                return Data(new { nav.Navigated, nav.Screen, nav.Target, nav.PageReady, nav.Route, nav.AvailableEntries, nav.Message, nextAction = nav.PageReady ? null : "get_screen_snapshot" }, nav.Message);
            }
        }

        if (await TryReadOrDirectV200Async(name, args, ct) is { } v200Result)
            return v200Result;

        var view = name switch
        {
            "get_live_match_state" => SnapshotView.Match,
            "get_squad" => SnapshotView.Squad,
            "get_tactics" => SnapshotView.Tactics,
            "get_training_overview" => SnapshotView.Training,
            _ => SnapshotView.Full
        };
        var s = _memory != null || view == SnapshotView.Full ? await SnapshotAsync() : await _gateway.CaptureViewAsync(view, ct);
        VerifyBranch(s);
        return name switch
        {
            "get_tactics" => Tactics(s, Flag(args, "include_bench", true)),
            "get_squad" => Squad(s, args),
            "get_live_match_state" => Data(new { s.Match.IsDuringMatch, s.Match.MatchId, s.Match.Period, s.Match.Minute,
                s.Match.HomeTeam, s.Match.AwayTeam, s.Match.HomeScore, s.Match.AwayScore, s.Match.IsPaused,
                s.Match.SubsRemaining, s.Match.SubsUsed, s.Match.SubsAllowed, s.Match.SubstitutionStoppagesRemaining,
                s.Match.NativeSubsRemaining, s.Match.CanMakeSubstitution, s.Match.HasLiveLineupReadback,
                s.Match.HasBindingLineupReadback, s.Match.LineupSource,
                visibleStarters = s.Match.VisibleStarters.Select(r => new { r.SlotLabel, r.ShirtNumber, r.Name, r.Rating, r.ConditionText }).ToList(),
                visibleBench = s.Match.VisibleBench.Select(r => new { r.SlotLabel, r.ShirtNumber, r.Name, r.Rating, r.ConditionText }).ToList(),
                s.Match.UnparsedLineupRows, s.Match.SentOff, s.Match.InjuryHints,
                injuredPlayers = s.Match.InjuredPlayers,
                pendingSubstitutions = s.Match.PendingSubstitutions, s.Match.UsedSubstituteIds,
                playerFields = "id,name,position,condition,yellow,red,injured,rating,slot",
                lineup = s.Match.KickoffLineup.Select(MatchPlayer).ToList(), bench = s.Match.Bench.Select(MatchPlayer).ToList(),
                tweakFields = "id,name,conflicting ids",
                available = s.Match.AvailableTeamTweaks.Select(t => new object[] { t.TweakId, t.DisplayName, t.ConflictsWith }).ToList(),
                availablePlayerTweaks = s.Match.AvailablePlayerTweaks.Select(t => new object[] { t.TweakId, t.DisplayName }).ToList(),
                active = s.Match.ActiveTeamTweaks, pending = s.Match.PendingTeamTweaks,
                activePlayerTweaks = s.Match.ActivePlayerTweaks, pendingPlayerTweaks = s.Match.PendingPlayerTweaks,
                s.Match.DugoutHint, s.Match.OpponentShapeNote,
                stats = s.Match.Stats,
                liveStats = s.Match.LiveStats,
                s.Match.Mentality, s.Match.AvailableMentalities, s.Match.MentalityDropdownEnabled,
                s.Match.ActiveTacticSlot, s.Match.TacticSlots,
                opponentLineup = s.Match.OpponentLineup.Select(p => new { p.PlayerId, p.Name, p.Position, p.Condition, p.Rating,
                    p.HasYellowCard, p.HasRedCard, p.IsInjured, p.IsSubbedOff, p.IsSubbedOn }).ToList(),
                events = s.Match.RecentEvents.TakeLast(8).ToList() },
                s.Match.IsDuringMatch ? $"{s.Match.HomeScore}-{s.Match.AwayScore} · {s.Match.Minute}'" : "No live match"),
            "get_training_overview" => Data(new { s.Training.WeekLabel, s.Training.MatchesThisWeek, s.Training.IsDelegatedToStaff,
                weeklySchedule = s.Training.WeeklySchedule.Select(t => new { t.Date, t.DayOfWeek, slot = t.SlotIndex, name = t.SessionName,
                    locked = t.IsLocked, match = t.IsMatchSlot, recovery = t.IsRecoverySlot }).ToList(),
                teamIntensity = s.Training.TeamIntensitySettings,
                individualPlans = Flag(args, "include_individual", true) ? s.Training.IndividualPlans.Select(p =>
                    new object?[] { p.PlayerId > 0 ? p.PlayerId : null, p.PlayerName, p.PositionRoleFocus, p.AdditionalFocus, p.Intensity,
                        p.IntensityCode, p.IsIntensityAutomatic, p.CanEditIntensity, p.InPossessionRole, p.OutOfPossessionRole }).ToList() : null,
                individualFields = "id,name,role,focus,intensity,intensity code,is automatic,can edit intensity,ipRole,oopRole",
                s.SquadSourceCount, s.SquadTruncated, individualCount = s.Training.IndividualPlans.Count,
                playersAvailableForTraining = s.Alerts.PlayersAvailableForTraining,
                customTrainingScheduleName = s.Alerts.CustomTrainingScheduleName,
                calendarSource = s.Alerts.CalendarSessions.Count > 0 ? "global TrainingCalendar" : "active screen",
                navigationHint = s.Training.WeeklySchedule.Count == 0 ? ToolNavigationHints.Training(_english) : null },
                $"{s.Training.MatchesThisWeek} matches · {s.Training.WeeklySchedule.Count} slots"),
            "get_staff_and_finances" => Data(new { s.Scouting.TransferBudgetText, s.Scouting.WageBudgetRemainingText, s.Scouting.ScoutingBudgetText,
                s.Staff.StaffBudgetSummary, s.Staff.CategoryCoverage, departments = s.Staff.CurrentStaff.GroupBy(p => p.Department)
                    .ToDictionary(g => g.Key, g => g.Count()), staff = s.Staff.CurrentStaff.Select(p => new[] { p.Name, p.Role, p.Department }).ToList(),
                s.Staff.StaffSourceCount, s.Staff.StaffComplete,
                staffIds = s.Staff.CurrentStaff.Select(p => p.StaffId > 0 ? (int?)p.StaffId : null).ToList(),
                candidateStaff = s.Staff.CandidateStaff.Select(c => new { staffId = c.StaffId > 0 ? (int?)c.StaffId : null, c.Name, c.Role, c.Department, c.WageText,
                    attributes = c.Attributes.ToDictionary(a => a.Key, a => a.Value.FormatDisplay()) }).ToList(),
                debtsAndLoans = s.Alerts.DebtsAndLoans,
                navigationHint = s.Staff.CandidateStaff.Count == 0 ? ToolNavigationHints.Staff(_english) : null },
                $"{s.Staff.CurrentStaff.Count} staff · {s.Staff.CandidateStaff.Count} candidates"),
            "get_scouting_and_registration" => VisibleScouting(s),
            _ => new ToolValue(new { ok = false, error = "Unknown tool" }, "Unknown tool", Success: false)
        };
    }

    private ToolValue VisibleScouting(GameSnapshot s)
    {
        var candidates = s.Scouting.Candidates.Where(p => p.PlayerId > 0 && !string.IsNullOrWhiteSpace(p.Name))
            .GroupBy(p => p.PlayerId).Where(g => g.Count() == 1)
            .Select(g => g.Single()).ToDictionary(p => p.PlayerId,
                p => p with { ScoutGrade = ScoutReportReader.AvailableGrade(p.ScoutGrade) });
        var scouting = s.Scouting with { Candidates = candidates.Values.ToList() };
        return Data(new
        {
            scope = "visibleRecruitmentRowsOrProfile",
            complete = false,
            s.CurrentDate,
            scouting.RegistrationRules,
            candidates = PersonnelAnalyzer.RankScoutingCandidates(scouting).Select(rank => new
            {
                rank,
                attributes = candidates[rank.Id].Attributes.ToDictionary(a => a.Key, a => a.Value.FormatDisplay())
            }).ToList(),
            transferTargets = s.Alerts.PlayerTargets,
            missingData = s.Alerts.MissingDataNotes,
            navigationHint = candidates.Count == 0 ? ToolNavigationHints.Recruitment(_english) : null
        }, $"{candidates.Count} visible candidates · {s.Alerts.PlayerTargets.Count} targets");
    }

    private ToolValue ReadMemory(GameSnapshot header)
    {
        var memory = _memory!.Load(header.Save);
        var globalRules = _globalPreferences!.ParseStructuredRules();
        return Data(new
        {
            saveLoaded = header.Save.IsLoaded,
            memory.SaveBranchKey,
            globalAgentsPath = _globalPreferences.FilePath,
            globalAgentsMarkdown = _globalPreferences.LoadRawMarkdown(),
            globalRules,
            memory.Preferences,
            saveNotesMarkdown = memory.SaveNotesMarkdown,
            confirmedPlans = memory.ConfirmedPlans.TakeLast(3).ToList(),
            appliedActions = memory.AppliedActions.AsEnumerable().Reverse().Take(8).Select(a => new { a.MatchId, a.MatchMinute, a.Title, a.Status, a.ReadbackSummary }).ToList(),
            watchlist = memory.DevelopmentWatchlist.AsEnumerable().Reverse().Take(12).ToList(),
            pending = memory.PendingProposals.Select(p => new { p.ProposalId, p.Title, p.Status }).ToList()
        }, memory.SaveBranchKey);
    }

    // A query and an explicit ID describe the same record. Resolve them together even
    // for a passive roster lookup, then check the returned row before exposing details.
    private async Task<PlayerSnapshot?> ResolveProfileAsync(string query, string? playerName, int? playerId, CancellationToken ct)
    {
        query = query.Trim();
        if (int.TryParse(query, out var queryId))
        {
            if (queryId <= 0 || playerId.HasValue && playerId != queryId) return null;
            playerId = queryId;
        }
        else if (query.Length > 0)
        {
            if (!string.IsNullOrWhiteSpace(playerName) && !query.Equals(playerName.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
            playerName = query;
        }
        var name = playerName?.Trim();
        bool Matches(PlayerSnapshot p) =>
            p.PlayerId > 0 && (playerId == null || playerId == p.PlayerId) &&
            (string.IsNullOrWhiteSpace(name) || string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(p.EnglishName, name, StringComparison.OrdinalIgnoreCase));

        var player = playerId is { } id && !string.IsNullOrWhiteSpace(name)
            ? await _gateway.QueryPlayerDetailByIdAsync(id, name, ct)
            : await _gateway.QueryPlayerDetailAsync(playerId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? query, ct);
        VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
        if (player != null) return Matches(player) ? player : null;

        var snapshot = await SnapshotAsync();
        var matches = snapshot.Squad.Concat(snapshot.Scouting.Candidates).Where(Matches)
            .DistinctBy(p => p.PlayerId).Take(2).ToList();
        if (matches.Count > 1) throw new ArgumentException("Multiple players share this name. Pass player_id.");
        if (matches.Count == 0) return null;
        player = matches[0];
        return player with
        {
            Source = snapshot.Squad.Contains(player) ? "squad" : "recruitment_row",
            ProfileOpened = false,
            IndividualTraining = snapshot.Training.IndividualPlans.FirstOrDefault(t => t.PlayerId == player.PlayerId)
        };
    }

    private async Task<ToolValue> PlayerAsync(string query, string? playerName, int? playerId, CancellationToken ct)
    {
        var player = await ResolveProfileAsync(query, playerName, playerId, ct);
        var numericQuery = int.TryParse(query, out _);
        var numericId = playerId.HasValue || numericQuery;
        var verifyName = numericId && (!string.IsNullOrWhiteSpace(playerName) || !numericQuery && !string.IsNullOrWhiteSpace(query));
        if (player is null)
        {
            return new ToolValue(new
            {
                ok = false,
                error = verifyName
                    ? (_english ? "FM27 returned no player matching both that name and ID." : "FM27 没有返回同时匹配该姓名与 ID 的球员。")
                    : (_english ? "Player not found in the available records." : "当前可读的球员资料中没有找到该球员。"),
                lookupHint = numericId && !verifyName
                    ? (_english ? "Retry with player_name set to the exact FM27 name, or open the native player profile." : "可同时传入 player_name（FM27 内的准确姓名），或先打开该球员的原生档案。")
                    : null,
                navigationHint = ToolNavigationHints.Recruitment(_english)
            }, _english ? "Player not found" : "未找到球员", Success: false);
        }
        return Data(new
            {
                id = player.PlayerId, player.Name, player.Age, player.Position, player.Condition,
                source = player.Source ?? "profile", profileOpened = player.ProfileOpened, player.ScoutGrade,
                player.Sharpness, player.ContractExpiry, player.WageText, player.AgreedPlayingTime, player.InjuryDescription,
                player.IsInjured, player.IsSuspended, player.IsIneligible, player.EligibilityNote, player.IndividualTraining,
                player.BestRole, player.BestOopRole, player.Personality, player.Fatigue, player.OverallInjuryRisk,
                player.PerceivedPotential,
                player.CurrentAbilityStarRange, player.PotentialAbilityStarRange, player.TransferValueRange,
                player.MinutesPlayed, player.AverageRating,
                attributes = player.Attributes.ToDictionary(a => a.Key, a => a.Value.FormatDisplay()),
                positionalAbilities = player.PositionalAbilities.ToDictionary(a => a.Key, a => a.Value.FormatDisplay()),
                roleFit = PlayerRiskAnalyzer.SummarizeRoleFit(player, _english),
                player.UnknownScoutFields
            },
            $"{player.Name} · {player.Attributes.Count} explicit / {player.PositionalAbilities.Count} positional");
    }

    private ToolValue Tactics(GameSnapshot s, bool includeBench)
    {
        var tactic = s.Tactic;
        var players = s.Squad.Where(p => p.PlayerId > 0).GroupBy(p => p.PlayerId).ToDictionary(group => group.Key, group => group.First());
        return Data(new { tactic.ActiveSlot, tactic.TacticCount,
            slots = tactic.TacticSlots.Select(s => new { s.Slot, s.Name, s.Valid, s.Active, s.AvailabilityKnown }).ToList(),
            tactic.TacticName, style = tactic.TacticalStyle, tactic.Mentality, tactic.TeamInstructions,
            ip = tactic.InPossessionFormation, oop = tactic.OutOfPossessionFormation, effectiveness = tactic.OverallEffectiveness,
            tactic.NeedsSetPieceSetup, starterFields = "slot,position,id,name,IP role,OOP role",
            ipRoleOptions = tactic.InPossessionRoleOptions.Select(o => new object[] { o.Code, o.Label }).ToList(),
            oopRoleOptions = tactic.OutOfPossessionRoleOptions.Select(o => new object[] { o.Code, o.Label }).ToList(),
            starters = tactic.Starters.Select(p => new object?[] { p.SlotIndex, p.PositionLabel, p.PlayerId > 0 ? p.PlayerId : null, p.PlayerName,
                p.InPossessionRole, p.OutOfPossessionRole }).ToList(),
            benchFields = "slot,id,name,condition,sharpness", bench = includeBench ? tactic.Bench.Select(p =>
            {
                var player = p.PlayerId is { } id ? players.GetValueOrDefault(id) : null;
                return new object?[] { p.SlotIndex, p.PlayerId > 0 ? p.PlayerId : null, p.PlayerName, player?.Condition, player?.Sharpness };
            }).ToList() : null },
            _english ? $"{tactic.InPossessionFormation} · {tactic.Starters.Count} starters/{tactic.Bench.Count} bench"
                : $"{tactic.InPossessionFormation} · {tactic.Starters.Count}首发/{tactic.Bench.Count}替补");
    }

    private ToolValue Squad(GameSnapshot s, JsonElement args)
    {
        var filter = Read(args, "filter") ?? "all";
        var position = Read(args, "position");
        var unresolved = s.Squad.Where(p => p.PlayerId <= 0).Select(p => p.Name).ToList();
        var squad = s.Squad.Where(p => p.PlayerId > 0).Where(p => filter switch
        {
            "all" => true,
            "starters" => p.SelectionSlotIndex is >= 0 and < 11 || s.Tactic.Starters.Any(x => x.PlayerId == p.PlayerId),
            "bench" => p.SelectionSlotIndex is >= 11 || s.Tactic.Bench.Any(x => x.PlayerId == p.PlayerId),
            "injured" => p.IsInjured,
            "expiring" => DateTime.TryParse(s.CurrentDate, out var date) && DateTime.TryParse(p.ContractExpiry, out var expiry)
                && expiry >= date && expiry <= date.AddMonths(12),
            "youth" => p.SquadMembership == "youth",
            "reserves" => true,
            "loan" => p.IsOnLoan,
            _ => throw new ArgumentException("Invalid squad filter.")
        }).Where(p => string.IsNullOrEmpty(position) || p.Position.Contains(position, StringComparison.OrdinalIgnoreCase)).ToList();
        var offset = args.TryGetProperty("offset", out var o) ? o.GetInt32() : 0;
        if (offset < 0) throw new ArgumentException("Invalid squad offset.");
        var limit = Number(args, "limit", filter is "youth" or "reserves" ? 128 : 28, 128);
        var page = squad.Skip(offset).Take(limit).ToList();
        var next = offset + page.Count;
        var identity = string.Join(",", squad.Select(p => p.PlayerId));
        var rosterKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{s.Save.SaveBranchKey}|{s.CurrentDate}|{filter}|{identity}")));
        return Data(new
            {
                total = squad.Count, s.SquadSourceCount, squadTruncated = s.SquadTruncated || unresolved.Count > 0,
                unresolvedNames = unresolved, offset, rosterKey, hasMore = next < squad.Count,
                nextOffset = next < squad.Count ? (int?)next : null,
                development = Flag(args, "include_development", false) ? page.Select(p => new {
                    id = p.PlayerId, p.LoanClub, p.AgreedPlayingTime, p.AverageRating
                }).ToList() : null,
                fields = "id,name,age,position,condition,sharpness,fatigue,injuryRisk,personality,bestIP,bestOOP,perceivedPotential,contract,wage,status,slot",
                players = page.Select(p => new object?[] { p.PlayerId, p.Name, p.Age, p.Position,
                    p.Condition, p.Sharpness, p.Fatigue, p.OverallInjuryRisk, p.Personality, p.BestRole, p.BestOopRole,
                    p.PerceivedPotential, p.ContractExpiry, p.WageText,
                    string.Join(",", new[] { p.IsInjured ? "injured" : null, p.IsSuspended ? "suspended" : null,
                        p.IsIneligible ? "ineligible" : null, p.IsOnLoan ? "loan" : null,
                        p.SquadMembership }.OfType<string>()), p.SelectionSlotIndex }).ToList(),
                riskNotes = page.Where(p => p.RiskNotes.Count > 0).Take(12)
                    .Select(p => new { id = p.PlayerId, name = p.Name, risks = p.RiskNotes }).ToList(),
                navigationHint = squad.Count == 0 ? ToolNavigationHints.Recruitment(_english) : null
            }, $"{squad.Count} players");
    }

    private ToolValue Alerts(GameSnapshot s, bool includeMessages)
    {
        var alerts = s.Alerts;
        var hint = alerts.UnreadMessages > 0 && alerts.UnreadMessageItems.Count == 0
            ? ToolNavigationHints.Portal(_english)
            : alerts.MissingDataNotes.Count > 0
                ? ToolNavigationHints.Recruitment(_english)
                : null;
        return Data(new
            {
                unreadMessages = alerts.UnreadMessages,
                portalUnreadMessages = alerts.PortalUnreadMessages,
                unreadMessageItems = includeMessages ? alerts.UnreadMessageItems : null,
                injuries = alerts.Injuries,
                bans = alerts.Bans,
                playersOutOnLoan = alerts.PlayersOutOnLoan,
                developmentLoanReportText = alerts.DevelopmentLoanReportText,
                developmentOnesToWatch = alerts.DevelopmentOnesToWatch.Select(p => new
                {
                    p.PlayerId, p.Name, p.Age, p.Position, p.BestRole, p.Personality, p.Fatigue, p.OverallInjuryRisk
                }).ToList(),
                transferTargets = alerts.PlayerTargets,
                debtsAndLoans = alerts.DebtsAndLoans,
                daysUntilYouthIntake = alerts.DaysUntilYouthIntake,
                playersAvailableForTraining = alerts.PlayersAvailableForTraining,
                customTrainingScheduleName = alerts.CustomTrainingScheduleName,
                trainingCalendarSummary = alerts.TrainingCalendarSummary,
                calendarSessions = alerts.CalendarSessions.Select(t => new
                {
                    t.Date, t.DayOfWeek, slot = t.SlotIndex, t.SessionName, t.IsMatchSlot, t.IsRecoverySlot, t.IsLocked
                }).ToList(),
                missingDataNotes = alerts.MissingDataNotes,
                navigationHint = hint
            },
            $"{alerts.Injuries.Count} injuries · {alerts.Bans.Count} bans · {alerts.PlayersOutOnLoan.Count} loans · {alerts.UnreadMessages} unread");
    }

    private static object?[] MatchPlayer(PlayerSnapshot p) =>
        new object?[] { p.PlayerId > 0 ? p.PlayerId : null, p.Name, p.Position, p.Condition, p.HasYellowCard, p.HasRedCard, p.IsInjured, p.AverageRating, p.SelectionSlotIndex };

    private static ToolValue Data(object? data, string summary) => new(new { ok = true, data }, summary);

    private static string Limit(JsonObject payload)
    {
        var result = payload.ToJsonString(Json);
        if (result.Length <= ResultLimit) return result;
        // The compact chat path may trim a page. Never advertise a cursor past rows it actually delivered.
        if (payload["data"] is JsonObject data && data["rosterKey"] is not null && data["players"] is JsonArray rows)
        {
            var offset = data["offset"]!.GetValue<int>();
            data.Remove("riskNotes");
            while (rows.Count > 0 && payload.ToJsonString(Json).Length > ResultLimit)
            {
                rows.RemoveAt(rows.Count - 1);
                if (data["development"] is JsonArray extras) extras.RemoveAt(extras.Count - 1);
                data["nextOffset"] = offset + rows.Count;
                data["hasMore"] = true;
            }
            if (rows.Count == 0 && data["hasMore"]!.GetValue<bool>())
                return """{"ok":false,"error":"Squad row exceeds compact result limit."}""";
            return payload.ToJsonString(Json);
        }
        payload["truncated"] = true;
        while ((result = payload.ToJsonString(Json)).Length > ResultLimit)
        {
            var candidates = new List<(int Size, Action Trim)>();
            CollectTrims(payload, candidates);
            var largest = candidates.OrderByDescending(candidate => candidate.Size).FirstOrDefault();
            if (largest.Trim is null)
            {
                return """{"ok":false,"error":"Tool result exceeds the size limit.","truncated":true}""";
            }
            largest.Trim();
        }
        return result;
    }

    private static void CollectTrims(JsonNode node, List<(int Size, Action Trim)> candidates)
    {
        if (node is JsonArray array)
        {
            // Treat positional rows as indivisible. Drop trailing rows, not their columns.
            if (array.Count > 0)
            {
                candidates.Add((array.ToJsonString(Json).Length, () => array.RemoveAt(array.Count - 1)));
            }
            return;
        }
        if (node is not JsonObject obj) return;
        foreach (var (key, child) in obj)
        {
            if (child is JsonValue value && value.TryGetValue<string>(out var str) && str.Length > 30)
            {
                candidates.Add((str.Length, () => obj[key] = Compact(str, Math.Max(30, str.Length / 2))));
            }
            else if (child is JsonArray or JsonObject)
            {
                CollectTrims(child, candidates);
            }
        }
        if (obj.Count > 12 && !obj.ContainsKey("ok"))
        {
            // Drop the last key that is not a protected live-match fact; skip the candidate when every
            // remaining key is protected so the trimmer falls back to rows and long strings.
            var droppable = obj.LastOrDefault(pair => !TrimProtectedKeys.Contains(pair.Key));
            if (droppable.Key is not null)
                candidates.Add((obj.ToJsonString(Json).Length, () => obj.Remove(droppable.Key)));
        }
    }

    private static object? Canonicalize(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToDictionary(p => p.Name, p => Canonicalize(p.Value)),
        JsonValueKind.Array => value.EnumerateArray().Select(Canonicalize).ToArray(),
        _ => value
    };

    private static string Compact(string value, int limit) =>
        value.Length <= limit ? value : value[..(char.IsHighSurrogate(value[limit - 2]) ? limit - 2 : limit - 1)] + "…";

    private static string? Read(JsonElement args, string key) =>
        args.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;

    private static string Required(JsonElement args, string key) =>
        Read(args, key) is { Length: > 0 } value ? value : throw new ArgumentException($"Missing {key}.");

    private static bool Flag(JsonElement args, string key, bool fallback) =>
        args.TryGetProperty(key, out var value) ? value.GetBoolean() : fallback;

    private static int Number(JsonElement args, string key, int fallback, int maximum) =>
        args.TryGetProperty(key, out var value) ? Math.Clamp(value.GetInt32(), 1, maximum) : fallback;

    private sealed record ToolValue(object Payload, string Summary, ActionProposal? Proposal = null, bool Success = true);
}
