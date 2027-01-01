using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Domain;

namespace Fm27AiAssistant.Core.Agent;

internal sealed partial class AgentToolExecutor
{
    private async Task<ToolValue?> TryReadOrDirectV200Async(string name, JsonElement args, CancellationToken ct)
    {
        switch (name)
        {
            case "get_game_flow_state":
            {
                var flow = await _gateway.QueryGameFlowStateAsync(ct);
                return Data(flow, $"{flow.Stage} · {flow.CurrentDate} · {flow.Blockers.Count} blockers");
            }
            case "list_inbox_messages":
            {
                var filter = Read(args, "filter") ?? "all";
                var limit = Number(args, "limit", 30, 100);
                var inbox = await _gateway.QueryInboxListAsync(filter, limit, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(inbox, $"{inbox.Messages.Count} messages ({inbox.MustRespondCount} must-respond)");
            }
            case "get_inbox_message":
            {
                var messageId = Required(args, "message_id");
                var msg = await _gateway.QueryInboxMessageAsync(messageId, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (!msg.Found)
                    return new ToolValue(new { ok = false, error = msg.Note ?? $"Inbox message '{messageId}' was not found.", messageId },
                        "Message not found", Success: false);
                return Data(msg, $"{msg.Subject} · {msg.Actions.Count} actions");
            }
            case "get_active_conversation":
            {
                var conv = await _gateway.QueryActiveConversationAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(conv, conv.IsActive ? $"{conv.ConversationType} · {conv.Options.Count} options" : "No active conversation");
            }
            case "get_match_day_flow":
            {
                var flow = await _gateway.QueryMatchDayFlowAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(flow, $"{flow.Phase} · {flow.Score} ({flow.Minute}')");
            }
            case "get_squad" when Read(args, "filter") is "youth" or "reserves":
            {
                var filter = Read(args, "filter")!;
                var development = await _gateway.QueryDevelopmentSquadAsync(filter, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Squad(_header with { Squad = development }, args);
            }
            case "get_squad_registration":
            {
                var reg = await _gateway.QuerySquadRegistrationAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(reg, reg.IsPageOpen ? $"{reg.CompetitionName} · {reg.Players.Count} players" : "Registration page closed");
            }
            case "get_shirt_numbers":
            {
                var nums = await _gateway.QueryShirtNumbersAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(nums, nums.IsPageOpen ? $"{nums.Players.Count} players" : "Shirt numbers page closed");
            }
            case "search_players":
            {
                var limit = Number(args, "limit", 25, 50);
                var results = await _gateway.QuerySearchPlayersAsync(args.GetRawText(), limit, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(results, $"{results.Results.Count} players");
            }
            case "search_staff":
            {
                var limit = Number(args, "limit", 25, 50);
                var results = await _gateway.QuerySearchStaffAsync(args.GetRawText(), limit, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(results, $"{results.Results.Count} staff");
            }
            case "get_transfer_offers":
            {
                var offers = await _gateway.QueryTransferOffersAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(offers, $"{offers.Offers.Count} transfer offers");
            }
            case "get_contract_negotiation":
            {
                var neg = await _gateway.QueryContractNegotiationAsync(Read(args, "player"), ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(neg, neg.IsActive ? $"{neg.StaffName ?? neg.PlayerName} ({neg.Stage})" : "No active negotiation");
            }
            case "get_staff_responsibilities":
            {
                var resp = await _gateway.QueryStaffResponsibilitiesAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(resp, resp.IsPageOpen ? $"{resp.Duties.Count} duties" : "Responsibilities page closed");
            }
            case "get_career_profile":
            {
                var playerId = 0;
                if (args.TryGetProperty("player_id", out var id) &&
                    (id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out playerId) || playerId <= 0))
                    throw new ArgumentException("player_id must be a positive integer.");
                var profile = await _gateway.QueryCareerProfileAsync(playerId, ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(profile, playerId == 0 ? "Manager career" : $"Player {playerId} career");
            }
            case "get_club_confidence":
            {
                var feedback = await _gateway.QueryClubConfidenceAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(feedback, "Club confidence and job security");
            }
            case "get_board_and_vision":
            {
                var board = await _gateway.QueryBoardAndVisionAsync(ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(board, board.BoardConfidence ?? "Board overview");
            }
            case "get_ige_panel_state":
            {
                var ige = await _gateway.QueryIgePanelStateAsync(args.GetRawText(), ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                if (Read(args, "target_type") == "staff" && StaffIgeRead.IsHiddenTab(Read(args, "tab")))
                {
                    int? id = args.TryGetProperty("target_id", out var tid) ? tid.GetInt32() : null;
                    var fullName = Read(args, "target_name");
                    if (StaffIgeRead.Failure(ige, fullName, id) is { } code)
                    {
                        var message = ige.Note ?? (_english
                            ? "The requested staff identity, hidden tab or attribute values could not be verified."
                            : "未能核实职员身份、隐藏属性页或有效属性值。");
                        return new ToolValue(new
                        {
                            ok = false, code, error = message, ige.IsIgeAvailable, ige.IsIgePanelOpen,
                            targetType = "staff", requestedId = id, requestedName = fullName,
                            nextAction = !ige.IsIgeAvailable ? "use_visible_staff_data" :
                                Flag(args, "open_panel", true) ? "verify_staff_search" : "check_active_staff_panel"
                        }, message, Success: false);
                    }
                }
                return Data(ige, ige.IsIgeAvailable
                    ? $"IGE open={ige.IsIgePanelOpen} · {ige.Actions.Count} actions · {ige.Fields.Count} fields"
                    : "Official IGE not enabled in this save");
            }
            case "get_job_centre":
            {
                var jc = await _gateway.QueryJobCentreAsync(args.GetRawText(), ct);
                VerifyBranch(await _gateway.CaptureLightHeaderAsync(ct));
                return Data(jc, jc.IsPageOpen
                    ? $"{(jc.IsUnemployed ? "Unemployed · " : "")}{jc.Vacancies.Count} jobs ({jc.View})"
                    : "Job Centre page closed");
            }
            case "get_ige_player_hidden_profile":
            {
                var query = Required(args, "query").Trim();
                var playerName = Read(args, "player_name");
                var player = await ResolveProfileAsync(query, playerName, null, ct);
                if (player is null)
                    return new ToolValue(new { ok = false, error = $"Player '{query}' not found." }, "Player not found", Success: false);

                var hasIge = player.IgeDataAvailable || player.CurrentAbility.HasValue || player.PotentialAbility.HasValue || player.HiddenAttributes.Count > 0;
                if (!hasIge)
                {
                    return new ToolValue(new
                    {
                        ok = false,
                        isIgeAvailable = false,
                        id = player.PlayerId,
                        player.Name,
                        error = _english
                            ? "Official In-Game Editor (IGE) hidden data is not available in this save (IGE disabled or not owned)."
                            : "当前存档未开启官方核武（IGE）或未拥有 IGE，无法读取隐藏属性与精确 CA/PA。"
                    }, "IGE hidden data unavailable", Success: false);
                }

                var hiddenRisks = Domain.PlayerRiskAnalyzer.DescribeHiddenRisks(player, _english);
                return Data(new
                {
                    isIgeAvailable = true,
                    id = player.PlayerId,
                    player.Name,
                    player.Age,
                    player.Position,
                    player.CurrentAbility,
                    player.PotentialAbility,
                    hiddenAttributes = player.HiddenAttributes.ToDictionary(a => a.Key, a => a.Value.FormatDisplay()),
                    riskNotes = hiddenRisks,
                    player.IgeReadsEnabled,
                    player.IgeDataAvailable
                }, $"{player.Name} · CA={player.CurrentAbility} / PA={player.PotentialAbility} · {player.HiddenAttributes.Count} hidden");
            }
            // Direct single-step autonomous flow actions
            case "advance_game":
            {
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["mode"] = Read(args, "mode") ?? "step",
                    ["maxDays"] = Number(args, "max_days", 14, 60).ToString(),
                    ["markReadBeforeContinue"] = Flag(args, "mark_read_before_continue", false).ToString()
                };
                if (Read(args, "target_date") is { Length: > 0 } targetDate) parameters["targetDate"] = targetDate;
                return await ExecuteDirectStepAsync(AssistantActionKind.AdvanceGame, "Advance game", parameters, ct, returnFlowState: true);
            }
            case "respond_dialog":
            {
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["action"] = Required(args, "action")
                };
                if (Read(args, "button_label") is { Length: > 0 } label) parameters["buttonLabel"] = label;
                if (Read(args, "expected_dialog_key") is { } key) parameters["expectedDialogKey"] = key;
                if (Read(args, "expected_title") is { Length: > 0 } title) parameters["expectedTitle"] = title;
                return await ExecuteDirectStepAsync(AssistantActionKind.RespondDialog, "Respond to dialog", parameters, ct, returnFlowState: true);
            }
            case "respond_inbox_message":
            {
                var markAll = Flag(args, "mark_all_read", false);
                var messageId = Read(args, "message_id");
                var actionId = Read(args, "action_id");
                if (!markAll && (string.IsNullOrWhiteSpace(messageId) || string.IsNullOrWhiteSpace(actionId)))
                    throw new ArgumentException("Provide message_id and action_id, or set mark_all_read=true.");
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["markAllRead"] = markAll.ToString()
                };
                if (!string.IsNullOrWhiteSpace(messageId)) parameters["messageId"] = messageId;
                if (!string.IsNullOrWhiteSpace(actionId)) parameters["actionId"] = actionId;
                if (Read(args, "expected_subject") is { Length: > 0 } subj) parameters["expectedSubject"] = subj;
                return await ExecuteDirectStepAsync(AssistantActionKind.RespondInboxMessage, "Respond to inbox message", parameters, ct, returnFlowState: true);
            }
            case "respond_conversation":
            {
                var action = Required(args, "action");
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["action"] = action
                };
                if (args.TryGetProperty("option_index", out var opt) && opt.ValueKind == JsonValueKind.Number)
                    parameters["optionIndex"] = opt.GetInt32().ToString();
                if (Read(args, "gesture") is { Length: > 0 } gesture) parameters["gesture"] = gesture;
                if (Read(args, "expected_conversation_key") is { } key) parameters["expectedConversationKey"] = key;
                var result = await ExecuteDirectStepAsync(AssistantActionKind.RespondConversation, "Respond in conversation", parameters, ct, returnFlowState: false);
                var conv = await _gateway.QueryActiveConversationAsync(ct);
                var ok = result.Success;
                return new ToolValue(new { ok, result = result.Payload, conversation = conv }, result.Summary, Success: ok);
            }
            case "control_match_flow":
            {
                var action = Required(args, "action");
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["action"] = action
                };
                if (args.TryGetProperty("pause_on_start", out var pause) && pause.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    parameters["pauseOnStart"] = pause.GetBoolean().ToString();
                if (args.TryGetProperty("confirm_changes", out var confirmChanges) && confirmChanges.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    parameters["confirmChanges"] = confirmChanges.GetBoolean().ToString();
                if (Read(args, "highlight_mode") is { Length: > 0 } hl) parameters["highlightMode"] = hl;
                if (Read(args, "replays") is { Length: > 0 } rep) parameters["replays"] = rep;
                if (args.TryGetProperty("match_speed", out var ms) && ms.ValueKind == JsonValueKind.Number)
                    parameters["matchSpeed"] = ms.GetInt32().ToString();
                if (args.TryGetProperty("between_highlights_speed", out var bhs) && bhs.ValueKind == JsonValueKind.Number)
                    parameters["betweenHighlightsSpeed"] = bhs.GetInt32().ToString();
                var result = await ExecuteDirectStepAsync(AssistantActionKind.ControlMatchFlow, $"Match flow: {action}", parameters, ct, returnFlowState: false);
                var matchFlow = await _gateway.QueryMatchDayFlowAsync(ct);
                var ok = result.Success;
                return new ToolValue(new { ok, result = result.Payload, matchDayFlow = matchFlow }, result.Summary, Success: ok);
            }
            case "handle_dugout_advice":
            {
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["action"] = Required(args, "action")
                };
                if (args.TryGetProperty("card_index", out var idx) && idx.ValueKind == JsonValueKind.Number)
                    parameters["cardIndex"] = idx.GetInt32().ToString();
                return await ExecuteDirectStepAsync(AssistantActionKind.HandleDugoutAdvice, "Handle dugout advice", parameters, ct, returnFlowState: false);
            }
            case "reset_match_tweaks":
            {
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["scope"] = Read(args, "scope") ?? "all"
                };
                return await ExecuteDirectStepAsync(AssistantActionKind.ResetMatchTweaks, "Reset match tweaks", parameters, ct, returnFlowState: false);
            }
            case "manage_save_game":
            {
                var op = Required(args, "operation").Trim().ToLowerInvariant();
                if (op == "list")
                {
                    var saves = await _gateway.QuerySaveListAsync(ct);
                    return Data(saves, $"{saves.Saves.Count} saves");
                }
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["operation"] = op
                };
                if (Read(args, "save_name") is { Length: > 0 } saveName) parameters["saveName"] = saveName;
                if (op is "save_as" or "load" && !parameters.ContainsKey("saveName"))
                    throw new ArgumentException($"save_name is required for operation '{op}'.");
                return await ExecuteDirectStepAsync(AssistantActionKind.ManageSaveGame, $"Save game: {op}", parameters, ct, returnFlowState: true);
            }
            case "manage_shortlist_and_scouting":
            {
                var op = Required(args, "operation").Trim().ToLowerInvariant();
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = op };
                if (args.TryGetProperty("player_id", out var pid) && pid.ValueKind == JsonValueKind.Number)
                    parameters["playerId"] = pid.GetInt32().ToString();
                if (Read(args, "player_name") is { Length: > 0 } pname) parameters["playerName"] = pname;
                return await ExecuteDirectStepAsync(AssistantActionKind.ManageShortlistAndScouting, $"Shortlist/Scouting: {op}", parameters, ct, returnFlowState: false);
            }
            case "move_player_squad":
            {
                var op = Required(args, "operation").Trim().ToLowerInvariant();
                var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["operation"] = op };
                if (args.TryGetProperty("player_id", out var pid) && pid.ValueKind == JsonValueKind.Number)
                    parameters["playerId"] = pid.GetInt32().ToString();
                if (Read(args, "player_name") is { Length: > 0 } pname) parameters["playerName"] = pname;
                if (args.TryGetProperty("availability_path", out var path)) parameters["availabilityPath"] = path.GetString()!;
                return await ExecuteDirectStepAsync(AssistantActionKind.MovePlayerSquad, $"Move squad: {op}", parameters, ct, returnFlowState: false);
            }
            default:
                return null;
        }
    }

    private async Task<ToolValue> ExecuteDirectStepAsync(
        AssistantActionKind kind,
        string title,
        Dictionary<string, string> parameters,
        CancellationToken ct,
        bool returnFlowState)
    {
        var step = new ActionStep
        {
            Kind = kind,
            Title = title,
            Parameters = parameters,
            Diff = new ActionDiffItem { Target = title, Field = kind.ToString(), After = title }
        };
        var outcome = kind == AssistantActionKind.RespondInboxMessage &&
                      InboxMessageReadRules.IsImmediateSale(parameters.GetValueOrDefault("actionId"))
            ? InboxMessageReadRules.SaleUnavailable()
            : ActionReceiptRules.NormalizeSubmission(await _gateway.ExecuteStepAsync(step, _header, ct));
        var ok = outcome.ObservedStatus is VerificationStatus.Applied or VerificationStatus.PendingInGame;
        var flow = returnFlowState
            ? outcome.FlowState ?? (outcome.FlowStateNeedsRefresh ? null : await _gateway.QueryGameFlowStateAsync(ct))
            : null;
        return new ToolValue(new
        {
            ok,
            status = outcome.ObservedStatus.ToString(),
            outcome.Submitted, outcome.TargetReached, outcome.DaysElapsed, outcome.StopReason,
            outcome.Verification, outcome.AlreadyConfigured, outcome.ReadbackUnsupported,
            outcome.ChangedSlot, outcome.TeamSubmitted, outcome.NextAction, outcome.Details,
            messageId = parameters.GetValueOrDefault("messageId"),
            outcome.Message,
            outcome.ReadbackBefore,
            outcome.ReadbackAfter,
            flowState = flow,
            flowStateNeedsRefresh = outcome.FlowStateNeedsRefresh ? true : (bool?)null
        }, $"{outcome.ObservedStatus}: {outcome.Message}", Success: ok);
    }
}
