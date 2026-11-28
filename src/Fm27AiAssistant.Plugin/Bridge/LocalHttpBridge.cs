using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Orchestration;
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
                ("GET", "/update/check") => await _session.CheckForUpdatesAsync(null, ct),
                ("POST", "/update/apply") => await _session.ApplyLatestUpdateAsync(null, ct),
                ("POST", "/chat") => await HandleChatAsync(ctx.Request, ct),
                ("GET", "/memory") => (await _session.RefreshContextAsync(ct)).Memory,
                ("POST", "/memory/preference") => await HandleSetPreferenceAsync(ctx.Request, ct),
                ("GET", "/proposals") => (await _session.RefreshContextAsync(ct)).Memory.PendingProposals,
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

    private async Task<object> HandleSetPreferenceAsync(HttpListenerRequest req, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct);
        using var doc = JsonDocument.Parse(body);
        var key = doc.RootElement.GetProperty("key").GetString() ?? string.Empty;
        var val = doc.RootElement.GetProperty("value").GetString() ?? string.Empty;
        return await _session.SetPreferenceAsync(key, val, ct);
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
