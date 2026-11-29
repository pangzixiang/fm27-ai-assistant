using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Orchestration;
using Fm27AiAssistant.Core.Proactive;
using Fm27AiAssistant.Plugin.Runtime;
using Fm27AiAssistant.Plugin.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Bridge;

/// <summary>
/// Localhost-only HTTP diagnostic & verification bridge (127.0.0.1:5727) enabling automated acceptance checks
/// while keeping all player interactions native inside FM27's UI Toolkit panel.
/// </summary>
internal sealed class LocalHttpBridge : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly int _port;
    private readonly AssistantSession _session;
    private readonly InGameAssistantUi _ui;
    private readonly HttpListener _listener = new();
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public LocalHttpBridge(int port, AssistantSession session, InGameAssistantUi ui)
    {
        _port = port;
        _session = session;
        _ui = ui;
        _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _listener.Start();
        _loopTask = Task.Run(() => ListenLoopAsync(_cts.Token));
        Plugin.Log?.LogInfo($"[Fm27AiAssistant] Local HTTP verification bridge listening on http://127.0.0.1:{_port}/");
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync();
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch
            {
                continue;
            }

            _ = Task.Run(() => HandleContextAsync(ctx, ct), ct);
        }
    }

    private async Task HandleContextAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        var path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/');
        if (string.IsNullOrEmpty(path)) path = "/";
        var method = ctx.Request.HttpMethod.ToUpperInvariant();

        try
        {
            object payload = (method, path) switch
            {
                ("GET", "/") or ("GET", "/health") => await BuildHealthAsync(ct),
                ("GET", "/snapshot") => (await _session.RefreshContextAsync(ct)).Snapshot,
                ("GET", "/recommendations") => await _session.GetRecommendationsAsync(ct),
                ("GET", "/config") => _session.GetConfig(redacted: true),
                ("POST", "/config") => await UpdateConfigAsync(ctx.Request, ct),
                ("GET", "/llm/test") => await _session.TestConnectionAsync(ct),
                ("GET", "/agent/tools") => AgentToolRegistry.Tools,
                ("GET", "/agent/skills") => await MainThreadDispatcher.RunAsync(() =>
                    _session.Skills.List(_session.ResolveIsEnglish(GameStateReader.CaptureLightHeaderOnMainThread())), ct),
                ("GET", "/agent/header") => await ReadAgentHeaderAsync(ct),
                ("GET", "/update/check") => await _session.CheckForUpdatesAsync(null, ct),
                ("POST", "/update/apply") => await _session.ApplyLatestUpdateAsync(null, ct),
                ("POST", "/chat") => await HandleChatAsync(ctx.Request, ct),
                ("POST", "/chat/reset") => await HandleResetChatAsync(ct),
                ("GET", "/context/stats") => await HandleContextStatsAsync(ct),
                ("GET", "/memory") => (await _session.RefreshContextAsync(ct)).Memory,
                ("POST", "/memory/preference") => await HandleSetPreferenceAsync(ctx.Request, ct),
                ("GET", "/preferences/global") => BuildGlobalPreferencesPayload(),
                ("POST", "/preferences/global") => await HandleGlobalPreferencesAsync(ctx.Request, ct),
                ("POST", "/preferences/delete") => await HandleDeletePreferenceAsync(ctx.Request, ct),
                ("GET", "/diagnostics/omniscient") => await HandleOmniscientAsync(ctx.Request, ct),
                ("GET", "/diagnostics/person-raw") => await HandlePersonRawAsync(ctx.Request, ct),
                ("GET", "/diagnostics/calendar") => await HandleCalendarAsync(ct),
                ("GET", "/diagnostics/role-write") => await HandleRoleWriteAsync(ctx.Request, ct),
                ("GET", "/diagnostics/role-event") => await HandleRoleEventAsync(ctx.Request, ct),
                ("GET", "/diagnostics/alerts") => await HandleAlertsAsync(ct),
                ("GET", "/diagnostics/screen-context") => await HandleScreenContextAsync(ct),
                ("GET", "/diagnostics/role-options") => await HandleRoleOptionsAsync(ctx.Request, ct),
                ("GET", "/diagnostics/ui-documents") => await MainThreadDispatcher.RunAsync<object>(() => _ui.GetUiDocumentDiagnostics(), ct),
                ("GET", "/proactive/status") => await HandleProactiveStatusAsync(ct),
                ("POST", "/proactive/trigger") => await HandleProactiveTriggerAsync(ctx.Request, ct),
                ("POST", "/proactive/dismiss") => await HandleProactiveDismissAsync(ctx.Request, ct),
                ("GET", "/proposals") => (await _session.RefreshContextAsync(ct)).Memory.PendingProposals,
                ("POST", "/proposals/stage") => await HandleStageProposalAsync(ctx.Request, ct),
                ("POST", "/proposals/stage-init-tactic") => await HandleStageInitTacticAsync(ctx.Request, ct),
                ("POST", "/proposals/stage-init-setpieces") => await HandleStageInitSetPiecesAsync(ct),
                ("POST", "/proposals/stage-tweak") => await HandleStageTweakAsync(ctx.Request, ct),
                ("POST", "/proposals/confirm") => await HandleProposalActionAsync(ctx.Request, "confirm", ct),
                ("POST", "/proposals/recheck") => await HandleProposalActionAsync(ctx.Request, "recheck", ct),
                ("POST", "/proposals/cancel") => await HandleProposalActionAsync(ctx.Request, "cancel", ct),
                ("POST", "/ui/open") => await HandleUiToggleAsync(open: true, ct),
                ("POST", "/ui/close") => await HandleUiToggleAsync(open: false, ct),
                ("POST", "/ui/tab") => await HandleUiTabAsync(ctx.Request, ct),
                _ => new { error = $"Unknown route {method} {path}" }
            };

            var statusCode = path != "/" && payload.GetType().GetProperty("error") is not null ? 404 : 200;
            await WriteJsonAsync(ctx.Response, statusCode, payload);
        }
        catch (Exception ex)
        {
            await WriteJsonAsync(ctx.Response, 500, new { error = ex.Message, type = ex.GetType().Name });
        }
    }

    private static Task<object> ReadAgentHeaderAsync(CancellationToken ct) =>
        MainThreadDispatcher.RunAsync<object>(() =>
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var snapshot = GameStateReader.CaptureLightHeaderOnMainThread();
            return new { snapshot, elapsedMs = timer.Elapsed.TotalMilliseconds };
        }, ct);

    private async Task<object> BuildHealthAsync(CancellationToken ct)
    {
        var (snap, mem) = await _session.RefreshContextAsync(ct);
        var uiInfo = await MainThreadDispatcher.RunAsync(() =>
        {
            var docs = Resources.FindObjectsOfTypeAll<UIDocument>().Length;
            return new
            {
                gameVersion = Application.version,
                unityVersion = Application.unityVersion,
                uiAttached = _ui.IsAttached,
                attachedDocument = _ui.AttachedDocumentName,
                overlayRect = _ui.OverlayRectSummary,
                drawerOpen = _ui.IsDrawerOpen,
                activeTab = _ui.ActiveTab,
                uiDocuments = docs
            };
        }, ct);

        var cfg = _session.GetConfig(redacted: true);
        var contextMetrics = _session.EstimateCurrentContextMetrics(snap, mem);
        return new
        {
            plugin = Plugin.Name,
            version = Plugin.Version,
            port = _port,
            ui = uiInfo,
            saveLoaded = snap.Save.IsLoaded,
            saveBranchKey = snap.Save.SaveBranchKey,
            club = snap.Save.ClubName,
            date = snap.CurrentDate,
            flowState = snap.ContinueFlowState,
            duringMatch = snap.Match.IsDuringMatch,
            pendingProposals = mem.PendingProposals.Count,
            context = contextMetrics,
            llm = new { cfg.BaseUrl, cfg.Model, hasApiKey = cfg.HasApiKey }
        };
    }

    private async Task<object> UpdateConfigAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        var incoming = JsonSerializer.Deserialize<AssistantConfig>(body, JsonOptions);
        if (incoming is null)
        {
            return new { ok = false, errors = new[] { "Invalid JSON body." } };
        }

        var existing = _session.GetConfig(redacted: false);
        if (string.IsNullOrWhiteSpace(incoming.ApiKey))
        {
            incoming.ApiKey = existing.ApiKey;
        }

        var errors = _session.UpdateConfig(incoming);
        if (errors.Count == 0)
        {
            GameStateReader.IgeReadsEnabled = _session.GetConfig(redacted: false).EnableIgeReads;
            GameStateReader.ClearOmniscientCache();
        }

        return new { ok = errors.Count == 0, errors, config = _session.GetConfig(redacted: true) };
    }

    private async Task<object> HandleChatAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        var dto = JsonSerializer.Deserialize<AssistantTurnRequest>(body, JsonOptions) ?? new AssistantTurnRequest();
        var response = await _session.AskAsync(dto, ct);
        _ui.NotifyExternalTurnCompleted(dto.UserMessage, response);
        return response;
    }

    private async Task<object> HandleResetChatAsync(CancellationToken ct)
    {
        var mem = await _session.StartNewConversationAsync(ct);
        _ui.ResetChatDisplayFromExternal();
        return new
        {
            reset = true,
            saveBranchKey = mem.SaveBranchKey,
            activeConversationStartIndex = mem.ActiveConversationStartIndex,
            preservedPreferences = mem.Preferences.Count,
            preservedConfirmedPlans = mem.ConfirmedPlans.Count,
            preservedWatchlist = mem.DevelopmentWatchlist.Count
        };
    }

    private async Task<object> HandleContextStatsAsync(CancellationToken ct)
    {
        var (snap, mem) = await _session.RefreshContextAsync(ct);
        var metrics = _session.EstimateCurrentContextMetrics(snap, mem);
        return new
        {
            saveBranchKey = snap.Save.SaveBranchKey,
            metrics,
            rollingSummary = mem.RollingSummary,
            rollingSummaryTurnCount = mem.RollingSummaryTurnCount,
            rollingSummaryLastGameDate = mem.RollingSummaryLastGameDate,
            activeConversationStartIndex = mem.ActiveConversationStartIndex,
            totalStoredMessages = mem.RecentConversation.Count
        };
    }

    private async Task<object> HandleSetPreferenceAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        using var doc = JsonDocument.Parse(body);
        var key = doc.RootElement.GetProperty("key").GetString() ?? string.Empty;
        var val = doc.RootElement.GetProperty("value").GetString() ?? string.Empty;
        var scope = doc.RootElement.TryGetProperty("scope", out var scopeEl) ? (scopeEl.GetString() ?? "save") : "save";
        return await _session.SetPreferenceAsync(key, val, scope, ct);
    }

    private object BuildGlobalPreferencesPayload()
    {
        var store = _session.GlobalPreferences;
        return new
        {
            path = store.FilePath,
            markdown = store.LoadRawMarkdown(),
            rules = store.ParseStructuredRules(),
            excerpt = store.BuildPromptExcerpt()
        };
    }

    private async Task<object> HandleGlobalPreferencesAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("markdown", out var markdownEl))
        {
            _session.SaveGlobalPreferencesMarkdown(markdownEl.GetString() ?? string.Empty);
        }
        else
        {
            var key = doc.RootElement.TryGetProperty("key", out var keyEl) ? (keyEl.GetString() ?? string.Empty) : string.Empty;
            var value = doc.RootElement.TryGetProperty("value", out var valueEl) ? (valueEl.GetString() ?? string.Empty) : string.Empty;
            await _session.SetPreferenceAsync(key, value, "global", ct);
        }

        return new { ok = true, global = BuildGlobalPreferencesPayload() };
    }

    private async Task<object> HandleDeletePreferenceAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        using var doc = JsonDocument.Parse(body);
        var key = doc.RootElement.TryGetProperty("key", out var keyEl) ? (keyEl.GetString() ?? string.Empty) : string.Empty;
        var scope = doc.RootElement.TryGetProperty("scope", out var scopeEl) ? (scopeEl.GetString() ?? "save") : "save";
        var removed = await _session.RemovePreferenceAsync(key, scope, ct);
        return new { ok = true, removed, key, scope };
    }

    private static async Task<object> HandleOmniscientAsync(HttpListenerRequest request, CancellationToken ct)
    {
        var query = request.QueryString["player"] ?? request.QueryString["query"] ?? string.Empty;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var newlyBound = false;
        var player = await MainThreadDispatcher.RunAsync(() =>
        {
            var result = GameStateReader.QueryPlayerDetailOnMainThread(query, out var bound);
            return (Player: result, NewlyBound: bound);
        }, ct);
        player = (player.Player, player.NewlyBound);
        for (var pass = 0; pass < 2 && player.NewlyBound; pass++)
        {
            await Task.Delay(250, ct);
            player = await MainThreadDispatcher.RunAsync(() =>
            {
                var result = GameStateReader.QueryPlayerDetailOnMainThread(query, out var bound);
                return (Player: result, NewlyBound: bound);
            }, ct);
        }

        return new
        {
            query,
            newlyBound = player.NewlyBound,
            elapsedMs = timer.Elapsed.TotalMilliseconds,
            found = player.Player is not null,
            player = player.Player
        };
    }

    private static Task<object> HandlePersonRawAsync(HttpListenerRequest request, CancellationToken ct)
    {
        var query = request.QueryString["player"] ?? request.QueryString["query"] ?? string.Empty;
        return MainThreadDispatcher.RunAsync<object>(() =>
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var result = GameStateReader.DiagnosePersonRawOnMainThread(query, out var newlyBound);
            return new { query, newlyBound, elapsedMs = timer.Elapsed.TotalMilliseconds, result };
        }, ct);
    }

    private static Task<object> HandleCalendarAsync(CancellationToken ct) =>
        MainThreadDispatcher.RunAsync<object>(() =>
        {
            var bound = false;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var result = GameStateReader.DiagnoseCalendarOnMainThread(out bound);
            return new { newlyBound = bound, elapsedMs = timer.Elapsed.TotalMilliseconds, result };
        }, ct);

    private static Task<object> HandleRoleWriteAsync(HttpListenerRequest request, CancellationToken ct)
    {
        var slot = int.TryParse(request.QueryString["slot"], out var parsedSlot) ? parsedSlot : 9;
        var role = request.QueryString["role"] ?? "Inside Forward";
        var phase = (request.QueryString["phase"] ?? "ip").Trim().ToLowerInvariant();
        return MainThreadDispatcher.RunAsync<object>(() =>
        {
            var bound = false;
            var result = GameStateReader.DiagnoseRoleWriteOnMainThread(slot, role, phase == "oop", out bound);
            return new { newlyBound = bound, result };
        }, ct);
    }

    private static Task<object> HandleRoleEventAsync(HttpListenerRequest request, CancellationToken ct)
    {
        var slot = int.TryParse(request.QueryString["slot"], out var parsedSlot) ? parsedSlot : 9;
        var role = request.QueryString["role"] ?? "Inside Forward";
        var phase = (request.QueryString["phase"] ?? "ip").Trim().ToLowerInvariant();
        return MainThreadDispatcher.RunAsync<object>(() =>
        {
            var bound = false;
            var result = GameStateReader.DiagnoseRoleEventOnMainThread(slot, role, phase == "oop", out bound);
            return new { newlyBound = bound, result };
        }, ct);
    }

    private static Task<object> HandleAlertsAsync(CancellationToken ct) =>
        MainThreadDispatcher.RunAsync<object>(() =>
        {
            var bound = false;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var alerts = GameStateReader.ReadGlobalAlerts(ref bound);
            return new { newlyBound = bound, elapsedMs = timer.Elapsed.TotalMilliseconds, alerts };
        }, ct);

    private static Task<object> HandleScreenContextAsync(CancellationToken ct) =>
        MainThreadDispatcher.RunAsync<object>(() =>
        {
            var bound = false;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var context = GameStateReader.ReadScreenContext(ref bound);
            return new { newlyBound = bound, elapsedMs = timer.Elapsed.TotalMilliseconds, context };
        }, ct);

    private static Task<object> HandleRoleOptionsAsync(HttpListenerRequest request, CancellationToken ct)
    {
        var phase = (request.QueryString["phase"] ?? "ip").Trim().ToLowerInvariant();
        return MainThreadDispatcher.RunAsync<object>(() => new
        {
            phase,
            options = GameStateReader.ReadRoleOptions(phase == "oop")
        }, ct);
    }

    private async Task<object> HandleProactiveStatusAsync(CancellationToken ct)
    {
        var ui = await MainThreadDispatcher.RunAsync(() => _ui.GetProactiveStatus(), ct);
        var cfg = _session.GetConfig(redacted: true);
        return new
        {
            adviceMode = cfg.ProactiveAdviceMode,
            thinkingMode = cfg.ProactiveThinkingMode,
            toastEnabled = cfg.ProactiveToastEnabled,
            cooldownSeconds = cfg.ProactiveCooldownSeconds,
            fatigueThreshold = cfg.ProactiveFatigueThreshold,
            ui
        };
    }

    private async Task<object> HandleProactiveTriggerAsync(HttpListenerRequest request, CancellationToken ct)
    {
        var body = await ReadBodyAsync(request, ct);
        if (string.IsNullOrWhiteSpace(body) || body.Trim() == "{}")
        {
            var evaluated = await _session.EvaluateProactiveAsync(ct);
            _ui.NotifyProactiveCards(evaluated);
            return new { ok = true, count = evaluated.Count, cards = evaluated };
        }

        using var json = JsonDocument.Parse(body);
        var rawKind = json.RootElement.GetProperty("kind").GetString();
        if (!Enum.TryParse<ProactiveTriggerKind>(rawKind, ignoreCase: true, out var kind) ||
            !string.Equals(rawKind, kind.ToString(), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Provide a supported proactive trigger kind.");

        var (snapshot, _) = await _session.RefreshContextAsync(ct);
        var matchOnly = kind <= ProactiveTriggerKind.MatchDugoutHint;
        if (!snapshot.Save.IsLoaded || snapshot.Match.IsDuringMatch != matchOnly)
            return new { ok = false, reason = "This trigger requires the corresponding live FM27 stage." };

        var english = _session.ResolveIsEnglish(snapshot);
        var signal = new ProactiveEventSignal
        {
            EventFingerprint = $"Diagnostic|{Guid.NewGuid():N}",
            Kind = kind,
            SaveBranchKey = snapshot.Save.SaveBranchKey,
            MatchId = matchOnly ? snapshot.Match.MatchId : null,
            MatchMinute = matchOnly ? snapshot.Match.Minute : null,
            Headline = english ? $"Diagnostic suggestion · {kind}" : $"验收测试建议 · {kind}",
            EvidenceSummary = matchOnly
                ? $"{snapshot.Match.Minute}' · {snapshot.Match.HomeTeam} {snapshot.Match.HomeScore}-{snapshot.Match.AwayScore} {snapshot.Match.AwayTeam}"
                : snapshot.CurrentDate
        };
        var card = await _session.PrepareProactiveCardAsync(signal, snapshot, ct);
        var cards = card is null ? Array.Empty<ProactiveSuggestionCard>() : new[] { card };
        _ui.NotifyProactiveCards(cards);
        return new { ok = true, count = cards.Length, cards };
    }

    private async Task<object> HandleProactiveDismissAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        using var doc = JsonDocument.Parse(body);
        var id = doc.RootElement.TryGetProperty("suggestionId", out var idEl) ? (idEl.GetString() ?? string.Empty) : string.Empty;
        await MainThreadDispatcher.RunAsync(() => _ui.DismissProactiveCard(id), ct);
        return new { ok = true, dismissed = id };
    }

    private async Task<object> HandleStageProposalAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        var proposal = JsonSerializer.Deserialize<ActionProposal>(body, JsonOptions);
        if (proposal is null)
        {
            return new { error = "Invalid ActionProposal JSON." };
        }

        return await _session.StageProposalAsync(proposal, ct);
    }

    private async Task<object> HandleStageInitTacticAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        var style = string.Empty;
        var ipFormation = string.Empty;
        var oopFormation = string.Empty;
        var quickPick = "true";
        if (!string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("style", out var s)) style = s.GetString() ?? string.Empty;
            if (doc.RootElement.TryGetProperty("ipFormation", out var ip)) ipFormation = ip.GetString() ?? string.Empty;
            if (doc.RootElement.TryGetProperty("oopFormation", out var oop)) oopFormation = oop.GetString() ?? string.Empty;
            if (doc.RootElement.TryGetProperty("quickPick", out var qp)) quickPick = qp.GetString() ?? "true";
        }

        var (snap, _) = await _session.RefreshContextAsync(ct);
        var proposal = new ActionProposal
        {
            SaveBranchKey = snap.Save.SaveBranchKey,
            Category = "PreMatch",
            Title = "初始化预设战术并自动排阵",
            Rationale = "由助教通过 FM27 原生战术向导完成建战术与快捷选人，随后回读有球/无球阵型和首发阵容。",
            Steps = new List<ActionStep>
            {
                new()
                {
                    Kind = AssistantActionKind.InitializeTacticAndLineup,
                    Title = "创建预设战术并执行快捷选人",
                    RequiresOutsideMatch = true,
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["style"] = style,
                        ["ipFormation"] = ipFormation,
                        ["oopFormation"] = oopFormation,
                        ["quickPick"] = quickPick
                    },
                    Diff = new ActionDiffItem
                    {
                        Target = "战术槽 1",
                        Field = "预设战术与首发",
                        Before = snap.Tactic.ActiveSlot < 0 ? "未初始化" : snap.Tactic.TacticName,
                        After = string.IsNullOrWhiteSpace(style) ? "FM27 推荐预设 + 快捷选人" : $"{style} ({ipFormation}/{oopFormation}) + 快捷选人",
                        Reason = "自动初始化新存档首套战术与 11 人首发"
                    }
                }
            }
        };
        return await _session.StageProposalAsync(proposal, ct);
    }

    private async Task<object> HandleStageInitSetPiecesAsync(CancellationToken ct)
    {
        var (snap, _) = await _session.RefreshContextAsync(ct);
        var proposal = new ActionProposal
        {
            SaveBranchKey = snap.Save.SaveBranchKey,
            Category = "PreMatch",
            Title = "自动初始化定位球战术",
            Rationale = "由助教通过 FM27 原生定位球向导采用助教推荐方案自动完成定位球初始化并回读确认。",
            Steps = new List<ActionStep>
            {
                new()
                {
                    Kind = AssistantActionKind.InitializeSetPieces,
                    Title = "完成定位球向导默认配置",
                    RequiresOutsideMatch = true,
                    Diff = new ActionDiffItem
                    {
                        Target = "定位球战术",
                        Field = "定位球向导",
                        Before = "待初始化",
                        After = "FM27 推荐默认定位球方案",
                        Reason = "自动完成新档定位球初始化"
                    }
                }
            }
        };
        return await _session.StageProposalAsync(proposal, ct);
    }

    private async Task<object> HandleStageTweakAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        using var doc = JsonDocument.Parse(body);
        var tweakId = doc.RootElement.GetProperty("tweakId").GetString() ?? "EaseOffPressing";
        var turnOff = doc.RootElement.TryGetProperty("turnOff", out var offEl) && offEl.GetBoolean();
        var rationale = doc.RootElement.TryGetProperty("rationale", out var rEl) ? (rEl.GetString() ?? "临场微调测试") : "临场微调测试";

        var (snap, _) = await _session.RefreshContextAsync(ct);
        var proposal = LiveMatchAnalyzer.BuildTweakProposal(snap, tweakId, turnOff, rationale);
        return await _session.StageProposalAsync(proposal, ct);
    }

    private async Task<object> HandleProposalActionAsync(HttpListenerRequest req, string action, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        using var doc = JsonDocument.Parse(body);
        var proposalId = doc.RootElement.GetProperty("proposalId").GetString() ?? string.Empty;
        return action switch
        {
            "confirm" => await _session.ConfirmProposalAsync(proposalId, ct),
            "recheck" => await _session.RecheckProposalAsync(proposalId, ct),
            "cancel" => new { proposalId, cancelled = await _session.CancelProposalAsync(proposalId, ct) },
            _ => new { error = "unknown action" }
        };
    }

    private async Task<object> HandleUiToggleAsync(bool open, CancellationToken ct)
    {
        await MainThreadDispatcher.RunAsync(() => _ui.SetDrawerOpen(open), ct);
        return new { open = _ui.IsDrawerOpen, attached = _ui.IsAttached };
    }

    private async Task<object> HandleUiTabAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        using var doc = JsonDocument.Parse(body);
        var tab = doc.RootElement.GetProperty("tab").GetString() ?? "chat";
        await MainThreadDispatcher.RunAsync(() =>
        {
            _ui.SetDrawerOpen(true);
            _ui.SwitchTab(tab);
        }, ct);
        return new { open = _ui.IsDrawerOpen, tab = _ui.ActiveTab };
    }

    private static async Task<string> ReadBodyAsync(HttpListenerRequest req, CancellationToken ct)
    {
        using var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    private static async Task WriteJsonAsync(HttpListenerResponse resp, int statusCode, object payload)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOptions));
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length);
        resp.Close();
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        try { _listener.Close(); } catch { }
        _cts?.Dispose();
    }
}
