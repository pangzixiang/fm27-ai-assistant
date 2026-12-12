using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Mcp;

internal sealed partial class GameToolSession
{
    private readonly object _flowRevisionGate = new();
    private readonly string _stateEpoch = Guid.NewGuid().ToString("N");
    private GameFlowStateSnapshot? _lastVerifiedFlow;
    private string? _flowStateKey;
    private long _flowRevision;
    private long? _flowTransitionStarted;
    private const int FlowTransitionGraceMs = 6_000;

    private static bool IsObservationTool(string name) =>
        name is "get_screen_snapshot" or "get_status" or "get_game_flow_state" or "get_match_day_flow" or "wait_for_state_change";

    private async Task<(JsonElement Data, bool Error, byte[]? Png)> ObserveToolAsync(
        string name, JsonElement arguments, Stopwatch timer, CancellationToken ct,
        Func<string, CancellationToken, Task>? reportProgress)
    {
        (JsonElement, bool) result;
        if (name == "get_status")
            result = await StatusAsync(arguments, ct);
        else if (name == "get_screen_snapshot")
        {
            CheckKeys(arguments, "section", "query", "offset", "limit", "table_id", "filters");
            var section = ReadString(arguments, "section") ?? "all";
            var query = ReadString(arguments, "query") ?? "";
            if (section is not ("all" or "controls" or "text" or "tables" or "rows") || query.Length > 120)
                throw new ArgumentException("Unsupported section or query longer than 120 characters.");
            var tableId = arguments.TryGetProperty("table_id", out _) ? ReadInt(arguments, "table_id", 1, 1, int.MaxValue) : (int?)null;
            Dictionary<string, string[]>? filters = null;
            if (arguments.TryGetProperty("filters", out var filterObject))
            {
                if (filterObject.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("filters must map column IDs or labels to arrays of exact values.");
                filters = new(StringComparer.OrdinalIgnoreCase);
                foreach (var field in filterObject.EnumerateObject())
                {
                    if (string.IsNullOrWhiteSpace(field.Name) || field.Name.Length > 120 || filters.Count >= 20 ||
                        field.Value.ValueKind != JsonValueKind.Array || field.Value.GetArrayLength() is < 1 or > 40 ||
                        field.Value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String ||
                            string.IsNullOrWhiteSpace(v.GetString()) || v.GetString()!.Length > 120))
                        throw new ArgumentException("Invalid row filter column or values.");
                    filters.Add(field.Name, field.Value.EnumerateArray().Select(v => v.GetString()!.Trim()).ToArray());
                }
            }
            if (section != "rows" && (filters != null || tableId != null))
                throw new ArgumentException("filters and table_id require section=rows.");
            var request = new ScreenSnapshotRequest(section, query,
                ReadInt(arguments, "offset", 0, 0, int.MaxValue), ReadInt(arguments, "limit", section == "rows" ? 25 : 100, 1, 300), tableId, filters);
            var frame = await game.QueryScreenSnapshotAsync(request, ct);
            if (tableId is { } id && frame.TableKey is { } key) _caller.Value!.Tables[id] = key;
            result = Reply(new { ok = true, data = frame });
        }
        else if (name == "get_match_day_flow")
        {
            CheckKeys(arguments);
            var match = await game.QueryMatchDayFlowAsync(ct);
            result = Reply(new { ok = true, data = match, matchStateKey = Hash(JsonSerializer.Serialize(match, Json))[..16] });
        }
        else if (name == "get_game_flow_state")
        {
            CheckKeys(arguments);
            result = Reply(FlowResponse(await ObserveFlowAsync(ct)));
        }
        else
            result = await WaitForStateChangeAsync(arguments, ct, reportProgress);
        return FinishCall(name, arguments, result, null, timer.ElapsedMilliseconds, 0);
    }

    private async Task<(JsonElement, bool)> ScrollScreenTableAsync(JsonElement arguments, CancellationToken ct)
    {
        CheckKeys(arguments, "table_id", "direction", "table_key");
        var direction = ReadString(arguments, "direction");
        if (!arguments.TryGetProperty("table_id", out var id) || !id.TryGetInt32(out var tableId) ||
            tableId < 1 || direction is not ("next" or "previous" or "first"))
            throw new ArgumentException("A positive table_id and next, previous or first direction are required.");
        var key = ReadString(arguments, "table_key") ?? _caller.Value!.Tables.GetValueOrDefault(tableId);
        if (string.IsNullOrEmpty(key)) throw new ArgumentException("Read get_screen_snapshot(section=rows, table_id) before scrolling.");
        var request = new ScreenSnapshotRequest("rows", Limit: 25, TableId: tableId, Scroll: direction, ExpectedTableKey: key);
        return Reply(new { ok = true, data = await game.QueryScreenSnapshotAsync(request, ct) });
    }

    private sealed record FlowObservation(GameFlowStateSnapshot Flow, long Revision, bool Transient);
    private object FlowResponse(FlowObservation observation) => new
    {
        ok = true, data = observation.Flow, stateRev = observation.Revision,
        stateEpoch = _stateEpoch, transient = observation.Transient
    };

    private async Task<FlowObservation> ObserveFlowAsync(CancellationToken ct)
    {
        var flow = await game.QueryGameFlowStateAsync(ct);
        _auditBranch = flow.SaveBranchKey;
        lock (_flowRevisionGate)
        {
            var inconsistent = !flow.IsLoaded && (flow.IsProcessing || flow.IsDuringMatch ||
                flow.ContinueState is "Loading" or "Booting" || _lastVerifiedFlow?.IsDuringMatch == true);
            if (inconsistent)
            {
                _flowTransitionStarted ??= Environment.TickCount64;
                if (Environment.TickCount64 - _flowTransitionStarted < FlowTransitionGraceMs)
                    return new FlowObservation(_lastVerifiedFlow ?? flow, _flowRevision, true);
            }
            else _flowTransitionStarted = null;
            _lastVerifiedFlow = flow.IsLoaded ? flow : null;

            var key = JsonSerializer.Serialize(new
            {
                flow.SaveBranchKey, flow.CurrentDate, flow.Stage, flow.ContinueState, flow.IsProcessing, flow.IsSaving,
                flow.IsDuringMatch, flow.MatchId, flow.MatchPeriod, flow.MatchIsPaused, flow.MustRespondGrouping, flow.MustRespondCount, flow.ActiveConversationType,
                flow.IsLoaded, flow.ActiveScreen, flow.UnreadInboxCount, dialog = flow.ActiveDialog,
                blockers = flow.Blockers.Select(b => new { b.Kind, b.TargetId, b.GroupingCode })
            }, Json);
            if (key != _flowStateKey)
            {
                _flowStateKey = key;
                _flowRevision++;
            }
            return new FlowObservation(flow, _flowRevision, false);
        }
    }

    private JsonElement AnnotateDirectFlow(JsonElement data)
    {
        if (!data.TryGetProperty("flowState", out var value) || value.ValueKind != JsonValueKind.Object)
            return data;
        if (value.Deserialize<GameFlowStateSnapshot>(Json) is not { IsLoaded: false } flow ||
            (!flow.IsDuringMatch && !flow.IsProcessing && flow.ContinueState is not ("Loading" or "Booting")))
            return data;

        var response = JsonNode.Parse(data.GetRawText())!.AsObject();
        lock (_flowRevisionGate)
            response["flowState"] = JsonSerializer.SerializeToNode(_lastVerifiedFlow, Json);
        response["flowStateNeedsRefresh"] = true;
        return JsonSerializer.SerializeToElement(response, Json);
    }

    private async Task<(JsonElement, bool)> WaitForStateChangeAsync(JsonElement arguments, CancellationToken ct,
        Func<string, CancellationToken, Task>? reportProgress)
    {
        CheckKeys(arguments, "until", "timeout_seconds", "after_rev", "state_epoch", "expected_save_branch");
        var until = ReadString(arguments, "until") ?? "changed";
        if (until is not ("changed" or "settled" or "match_ready"))
            throw new ArgumentException("until must be changed, settled or match_ready.");
        var suppliedRevision = arguments.TryGetProperty("after_rev", out var rev) && rev.TryGetInt64(out var number)
            ? (long?)number : null;
        var suppliedEpoch = ReadString(arguments, "state_epoch");
        if ((suppliedRevision is null) != (suppliedEpoch is null) || suppliedRevision < 0)
            throw new ArgumentException("Provide after_rev with its state_epoch.");
        var expectedBranch = ReadString(arguments, "expected_save_branch");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(ReadInt(arguments, "timeout_seconds", 25, 1, 40)));

        FlowObservation? latest = null;
        MatchDayFlowSnapshot? match = null;
        string reason = "timeout";
        string? previousMessage = null;
        try
        {
            while (!budget.IsCancellationRequested)
            {
                latest = await ObserveFlowAsync(budget.Token);
                if (!latest.Transient)
                {
                    if (expectedBranch is not null && latest.Flow.SaveBranchKey != expectedBranch)
                    {
                        reason = "save_changed";
                        break;
                    }
                    if (latest.Flow.IsLoaded) expectedBranch ??= latest.Flow.SaveBranchKey;
                    if (suppliedEpoch is not null && suppliedEpoch != _stateEpoch)
                    {
                        reason = "process_changed";
                        break;
                    }
                    if (until == "changed")
                    {
                        suppliedRevision ??= latest.Revision;
                        if (latest.Revision > suppliedRevision)
                        {
                            reason = "changed";
                            break;
                        }
                    }
                    else if (until == "settled" && latest.Flow.IsLoaded && !latest.Flow.IsProcessing && !latest.Flow.IsSaving)
                    {
                        reason = "settled";
                        break;
                    }
                    else if (until == "match_ready")
                    {
                        if (latest.Flow.ActiveDialog?.IsOpen == true || latest.Flow.ActiveConversationType is not null)
                        {
                            reason = "blocked";
                            break;
                        }
                        match = await game.QueryMatchDayFlowAsync(budget.Token);
                        if (match.Readiness is "Playing" or "ReadyPaused" or "ActionRequired")
                        {
                            reason = match.Readiness == "ActionRequired" ? "blocked" : "match_ready";
                            break;
                        }
                    }
                }
                var message = latest.Transient ? "FM27 is transitioning between screens." :
                    $"FM27 {latest.Flow.CurrentDate} · {match?.Readiness ?? latest.Flow.Stage} · {latest.Flow.ContinueState}";
                if (reportProgress is not null && previousMessage != message)
                {
                    previousMessage = message;
                    await reportProgress(message, budget.Token);
                }
                await Task.Delay(TimeSpan.FromMilliseconds(750), budget.Token);
            }
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !ct.IsCancellationRequested) { }

        return Reply(new
        {
            ok = true, reason, stateEpoch = _stateEpoch, stateRev = latest?.Revision,
            transient = latest?.Transient, flowState = latest?.Flow, matchDayFlow = match
        });
    }
}
