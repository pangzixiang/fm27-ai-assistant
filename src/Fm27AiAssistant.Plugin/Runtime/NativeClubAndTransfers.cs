using System.Text.Json;
using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Pure-MCP native FM27 handlers for Squad Registration, Shirt Numbers, Save/Load,
/// Player/Staff Search, Transfer Offers/Bids/Status, Contract Negotiations,
/// Staff Responsibilities, Staff Actions, and Board Requests.
/// </summary>
internal static partial class NativeClubAndTransfers
{
    public const string SquadPageGuid = "7957386accba7b44d81ac248d04efbac";
    public const string RegistrationPageGuid = "2711315fec49f2e4cbcbcadd361774b2";
    public const string ShirtNumbersPageGuid = "4b39af3b111fcfd4f84f4d1fa74ceaf9";
    public const string TransferActivityPageGuid = "ab4d79ab8c8ef994d967c50b148bacb6";
    public const string ResponsibilitiesPageGuid = "5cb9ef71c6606fd488afd48f21597843";
    public const string ClubHomePageGuid = "92399575743a8cb4885207bb0c24e75e";
    public const string BoardPageGuid = "faf77e4c3bf09ef4c8312e637c0018a8";
    public const string ShortlistsPageGuid = "6eb3e66627a5fe7469f9d179885acaa9";

    // ==================== Squad Registration ====================

    public static SquadRegistrationSnapshot ReadSquadRegistrationOnMainThread()
    {
        var rules = new List<string>();
        var allMet = true;
        var players = new List<RegistrationPlayerEntry>();
        var isPageOpen = false;
        var canConfirm = false;

        try
        {
            foreach (var path in BindingAccess.EnumeratePaths())
            {
                if (!path.EndsWith(".SquadSelectionRuleTitle", StringComparison.Ordinal)) continue;
                isPageOpen = true;
                var prefix = path[..^".SquadSelectionRuleTitle".Length];
                var title = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                var val = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{prefix}.SquadSelectionRuleValue") ?? string.Empty);
                var metRaw = BindingAccess.TryReadString($"{prefix}.CurrentlyMeetsRule") ?? string.Empty;
                var met = metRaw is "1" or "True" or "true";
                if (!met) allMet = false;
                if (!string.IsNullOrWhiteSpace(title))
                    rules.Add($"{title}: {val} ({(met ? "OK" : "NOT MET")})");
            }

            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is { } btn)
                {
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if (ev.Contains("EventFmxAutoSelect", StringComparison.OrdinalIgnoreCase)) isPageOpen = true;
                    if ((btn.name?.StartsWith("button-primary", StringComparison.OrdinalIgnoreCase) ?? false) &&
                        ev.Contains("TriggerDialog", StringComparison.OrdinalIgnoreCase))
                        canConfirm = true;
                }
            }
        }
        catch { }

        return new SquadRegistrationSnapshot
        {
            IsPageOpen = isPageOpen,
            AllRulesMet = allMet && rules.Count > 0,
            CanConfirm = canConfirm,
            Rules = rules,
            Players = players,
            NavigationHint = isPageOpen ? null : "Navigate to 'registration' via navigate_to_screen first."
        };
    }

    public static async Task<GameActionApplyResult> ExecuteManageSquadRegistrationAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        if (!await MainThreadDispatcher.RunAsync(() => ReadSquadRegistrationOnMainThread().IsPageOpen, ct))
        {
            await NativeScreenNavigation.NavigateAsync("registration", null, ct);
            await Task.Delay(500, ct);
        }

        var ok = await MainThreadDispatcher.RunAsync(() => TryRegistrationOpOnMainThread(op, step.Parameters.GetValueOrDefault("playerIds")), ct);
        await Task.Delay(450, ct);
        if (ok && op == "confirm")
        {
            await MainThreadDispatcher.RunAsync(() =>
            {
                if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
                    FMDialogHandler.Instance?.PressPrimaryButton(null);
            }, ct);
            await Task.Delay(450, ct);
        }

        var after = await MainThreadDispatcher.RunAsync(ReadSquadRegistrationOnMainThread, ct);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Squad registration '{op}' executed." : $"Could not execute squad registration '{op}'.",
            ReadbackAfter = $"allRulesMet={after.AllRulesMet}, rules={after.Rules.Count}"
        };
    }

    private static bool TryRegistrationOpOnMainThread(string op, string? playerIds)
    {
        try
        {
            if (op == "auto_select")
                return ClickButtonWithEvent("EventFmxAutoSelect");
            if (op == "confirm")
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                    if (el.TryCast<SIButton>() is not { } btn) continue;
                    if ((btn.name?.StartsWith("button-primary", StringComparison.OrdinalIgnoreCase) ?? false) &&
                        NativeGameFlow.DescribeButtonEvents(btn).Contains("TriggerDialog", StringComparison.OrdinalIgnoreCase))
                    {
                        btn.SimulateButtonClick(false);
                        return true;
                    }
                }
            }
            if (op is "register" or "unregister" && !string.IsNullOrWhiteSpace(playerIds))
            {
                var want = op == "register";
                var targets = playerIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var toggled = 0;
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (!NativeUiTableHelper.IsShown(el)) continue;
                    if (el.TryCast<SICheckBox>() is not { } cb) continue;
                    var rowText = el.parent?.parent is not null ? NativeGameFlow.ReadButtonText(el.parent.parent) : string.Empty;
                    if (targets.Any(t => rowText.Contains(t, StringComparison.OrdinalIgnoreCase)) && cb.value != want)
                    {
                        cb.SimulateCheckboxClick();
                        toggled++;
                    }
                }
                return toggled > 0;
            }
        }
        catch { }
        return false;
    }

    // ==================== Shirt Numbers ====================

    public static ShirtNumbersSnapshot ReadShirtNumbersOnMainThread()
    {
        var isPageOpen = false;
        var canConfirm = false;
        var players = new List<ShirtNumberEntry>();
        var usedNumbers = new HashSet<int>();

        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.name == "NumbersDisplay") isPageOpen = true;
                if (el.TryCast<SIButton>() is { } btn && el.enabledInHierarchy)
                {
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if ((btn.name?.StartsWith("button-primary", StringComparison.OrdinalIgnoreCase) ?? false) &&
                        ev.Contains("TriggerDialog", StringComparison.OrdinalIgnoreCase))
                        canConfirm = true;
                }
            }
        }
        catch { }

        var available = Enumerable.Range(1, 99).Where(n => !usedNumbers.Contains(n)).Take(30).ToList();
        return new ShirtNumbersSnapshot
        {
            IsPageOpen = isPageOpen,
            CanConfirm = canConfirm,
            Players = players,
            AvailableNumbers = available,
            NavigationHint = isPageOpen ? null : "Navigate to 'shirt_numbers' via navigate_to_screen first."
        };
    }

    public static async Task<GameActionApplyResult> ExecuteManageShirtNumbersAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        if (!await MainThreadDispatcher.RunAsync(() => ReadShirtNumbersOnMainThread().IsPageOpen, ct))
        {
            await NativeScreenNavigation.NavigateAsync("shirt_numbers", null, ct);
            await Task.Delay(500, ct);
        }

        var ok = await MainThreadDispatcher.RunAsync(() =>
        {
            if (op == "auto_assign") return ClickButtonWithEvent("EventFmxAutoSelect");
            if (op == "confirm") return TryRegistrationOpOnMainThread("confirm", null);
            return false;
        }, ct);

        await Task.Delay(450, ct);
        if (ok && op == "confirm")
        {
            await MainThreadDispatcher.RunAsync(() =>
            {
                if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
                    FMDialogHandler.Instance?.PressPrimaryButton(null);
            }, ct);
            await Task.Delay(450, ct);
        }

        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Shirt numbers '{op}' executed." : $"Could not execute shirt numbers '{op}'."
        };
    }

    // ==================== Save / Load Management ====================

    public static SaveListSnapshot ReadSaveListOnMainThread()
    {
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        var dir = ResolveSavesDirectory();
        var saves = new List<SaveFileInfo>();
        try
        {
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.GetFiles(dir, "*.fm").OrderByDescending(File.GetLastWriteTimeUtc))
                {
                    var fi = new FileInfo(file);
                    var name = Path.GetFileNameWithoutExtension(fi.Name);
                    saves.Add(new SaveFileInfo
                    {
                        Name = name,
                        FileName = fi.Name,
                        LastModifiedUtc = fi.LastWriteTimeUtc,
                        SizeBytes = fi.Length,
                        IsCurrent = !string.IsNullOrWhiteSpace(header.Save.SaveFileName) &&
                                    header.Save.SaveFileName.Contains(name, StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
        }
        catch { }

        return new SaveListSnapshot
        {
            IsSaveLoaded = header.Save.IsLoaded,
            CurrentSaveName = header.Save.SaveFileName,
            SavesDirectory = dir,
            Saves = saves
        };
    }

    public static async Task<GameActionApplyResult> ExecuteManageSaveGameAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var saveName = step.Parameters.GetValueOrDefault("saveName");

        if (op == "save")
        {
            var canSave = await MainThreadDispatcher.RunAsync(
                () => string.Equals(BindingAccess.TryReadString("game.CanSave"), "True", StringComparison.OrdinalIgnoreCase), ct);
            if (!canSave)
                return Fail("FM27 reports game.CanSave=false right now.");

            var sent = await MainThreadDispatcher.RunAsync(() =>
            {
                if (BindingAccess.Events is null) return false;
                BindingAccess.Events.SendEvent(new SaveGameEvent());
                return true;
            }, ct);
            if (!sent) return Fail("Could not send SaveGameEvent.");

            await WaitForSaveCompleteAsync(ct);
            return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Saved current game." };
        }

        if (op == "save_as" && !string.IsNullOrWhiteSpace(saveName))
        {
            var opened = await MainThreadDispatcher.RunAsync(() => TriggerFmMenuOptionOnMainThread("SaveGameAs"), ct);
            if (!opened) return Fail("Could not open Save Game As dialog from FM menu.");
            await Task.Delay(500, ct);

            var submitted = await MainThreadDispatcher.RunAsync(() =>
            {
                NativeFormAndPersonHelper.SetBindableTextBoxOnMainThread("EditBox", saveName, submit: false);
                return ClickButtonWithEvent("SaveGame");
            }, ct);
            if (!submitted) return Fail("Could not submit SaveGameAs filename.");

            await Task.Delay(400, ct);
            await MainThreadDispatcher.RunAsync(() =>
            {
                if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
                    FMDialogHandler.Instance?.PressPrimaryButton(null);
            }, ct);
            await WaitForSaveCompleteAsync(ct);

            var dir = ResolveSavesDirectory();
            var exists = File.Exists(Path.Combine(dir, saveName.EndsWith(".fm", StringComparison.OrdinalIgnoreCase) ? saveName : saveName + ".fm"));
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = exists ? VerificationStatus.Applied : VerificationStatus.Unverified,
                Message = exists ? $"Saved checkpoint as '{saveName}'." : $"Submitted Save As '{saveName}', awaiting disk confirmation.",
                ReadbackAfter = saveName
            };
        }

        if (op == "continue_last")
        {
            var sent = await MainThreadDispatcher.RunAsync(() =>
            {
                if (ClickButtonWithEvent("LoadSelectedGame")) return true;
                if (BindingAccess.Events is null) return false;
                Record? record = BindingAccess.TryGetValue("LastSave")?.Get()?.TryCast<Record>();
                if (record is null) return false;
                BindingAccess.Events.SendEvent(new LoadSelectedGameEvent { LoadGameDataRecord = record });
                return true;
            }, ct);
            if (!sent) return Fail("Could not send LoadSelectedGameEvent for LastSave (ensure FM27 is at Main Menu).");

            var loaded = await WaitForSaveLoadedAsync(ct);
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = loaded ? VerificationStatus.Applied : VerificationStatus.PendingInGame,
                Message = loaded ? "Loaded last save." : "Load requested; save is still loading."
            };
        }

        if (op == "load" && !string.IsNullOrWhiteSpace(saveName))
        {
            await MainThreadDispatcher.RunAsync(() => ClickButtonWithEvent("LoadGameTileSelection"), ct);
            await Task.Delay(600, ct);
            var selected = await MainThreadDispatcher.RunAsync(() =>
            {
                foreach (var el in NativeUiTableHelper.AllElements())
                {
                    if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                    if (el.TryCast<SIButton>() is { } btn &&
                        NativeGameFlow.ReadButtonText(btn).Contains(saveName, StringComparison.OrdinalIgnoreCase))
                    {
                        btn.SimulateButtonClick(false);
                        break;
                    }
                }
                return ClickButtonWithEvent("LoadSelectedGame");
            }, ct);
            if (!selected) return Fail($"Could not select and load save '{saveName}'.");
            var loaded = await WaitForSaveLoadedAsync(ct);
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = loaded ? VerificationStatus.Applied : VerificationStatus.PendingInGame,
                Message = loaded ? $"Loaded save '{saveName}'." : $"Loading save '{saveName}'..."
            };
        }

        return Fail($"Unsupported save operation '{op}'.");
    }

    // ==================== Search, Transfers, Contracts, Responsibilities & Board ====================

    public static PlayerSearchSnapshot ReadSearchPlayersOnMainThread(string? filterJson, int limit)
    {
        var snap = GameStateReader.CaptureOnMainThread(out _);
        string? query = null;
        string? position = null;
        int? minAge = null;
        int? maxAge = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(filterJson))
            {
                using var doc = JsonDocument.Parse(filterJson);
                var root = doc.RootElement;
                if (root.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String) query = q.GetString();
                if (root.TryGetProperty("position", out var p) && p.ValueKind == JsonValueKind.String) position = p.GetString();
                if (root.TryGetProperty("min_age", out var ma) && ma.ValueKind == JsonValueKind.Number) minAge = ma.GetInt32();
                if (root.TryGetProperty("max_age", out var xa) && xa.ValueKind == JsonValueKind.Number) maxAge = xa.GetInt32();
            }
        }
        catch { }

        var candidates = snap.Scouting.Candidates
            .Select(t => new PlayerSearchResultEntry
            {
                PlayerId = t.PlayerId,
                Name = t.Name,
                Age = t.Age,
                Position = t.Position,
                Club = t.LoanClub ?? string.Empty,
                ValueText = t.EstimatedCostText ?? t.TransferValueRange,
                WageText = t.WageText,
                ContractExpiry = t.ContractExpiry,
                ScoutGrade = t.ScoutGrade
            })
            .Where(r => (string.IsNullOrWhiteSpace(query) || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                        (string.IsNullOrWhiteSpace(position) || r.Position.Contains(position, StringComparison.OrdinalIgnoreCase)) &&
                        (!minAge.HasValue || r.Age >= minAge.Value) &&
                        (!maxAge.HasValue || r.Age <= maxAge.Value))
            .Take(Math.Clamp(limit, 1, 50))
            .ToList();

        return new PlayerSearchSnapshot
        {
            IsPageOpen = snap.Scouting.Candidates.Count > 0,
            TotalMatches = candidates.Count,
            Results = candidates,
            NavigationHint = snap.Scouting.Candidates.Count > 0 ? null : "Navigate to 'recruitment' via navigate_to_screen first."
        };
    }

    public static StaffSearchSnapshot ReadSearchStaffOnMainThread(string? filterJson, int limit)
    {
        var snap = GameStateReader.CaptureOnMainThread(out _);
        string? query = null;
        string? role = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(filterJson))
            {
                using var doc = JsonDocument.Parse(filterJson);
                var root = doc.RootElement;
                if (root.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String) query = q.GetString();
                if (root.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String) role = r.GetString();
            }
        }
        catch { }

        var results = snap.Staff.CurrentStaff
            .Select(s => new StaffSearchResultEntry
            {
                Name = s.Name,
                Role = s.Role,
                Club = snap.Save.ClubName,
                Summary = s.Department
            })
            .Where(s => (string.IsNullOrWhiteSpace(query) || s.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                        (string.IsNullOrWhiteSpace(role) || s.Role.Contains(role, StringComparison.OrdinalIgnoreCase)))
            .Take(Math.Clamp(limit, 1, 50))
            .ToList();

        return new StaffSearchSnapshot
        {
            IsPageOpen = results.Count > 0,
            TotalMatches = results.Count,
            Results = results,
            NavigationHint = results.Count > 0 ? null : "Navigate to 'staff' via navigate_to_screen first."
        };
    }

    public static TransferOffersSnapshot ReadTransferOffersOnMainThread()
    {
        var snap = GameStateReader.CaptureOnMainThread(out _);
        var offers = new List<TransferOfferEntry>();
        try
        {
            foreach (var path in BindingAccess.EnumeratePaths())
            {
                if (!path.Contains("TransferActivity", StringComparison.OrdinalIgnoreCase) ||
                    !path.EndsWith(".Name", StringComparison.Ordinal))
                    continue;
                var prefix = path[..^".Name".Length];
                var playerName = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                if (string.IsNullOrWhiteSpace(playerName)) continue;
                offers.Add(new TransferOfferEntry
                {
                    OfferId = prefix,
                    PlayerName = playerName,
                    Status = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{prefix}.TransferOfferStatusString") ?? "Pending"),
                    FeeText = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{prefix}.TransferFeeString") ?? string.Empty),
                    AvailableActions = new List<string> { "accept", "reject", "stall", "negotiate" }
                });
            }
        }
        catch { }

        return new TransferOffersSnapshot
        {
            Offers = offers,
            TransferBudgetText = snap.Scouting.TransferBudgetText,
            WageBudgetText = snap.Scouting.WageBudgetRemainingText
        };
    }

    public static async Task<GameActionApplyResult> ExecuteRespondTransferOfferAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        await NativeScreenNavigation.NavigateAsync("transfers", null, ct);
        await Task.Delay(500, ct);

        var eventName = op switch
        {
            "accept" => "EventFmxTransferCentreResponseAccept",
            "stall" => "EventFmxTransferCentreResponseStall",
            "reject" => "EventFmxTransferCentreResponseCancelReject",
            _ => string.Empty
        };

        var ok = !string.IsNullOrEmpty(eventName) && await MainThreadDispatcher.RunAsync(() => ClickButtonWithEvent(eventName), ct);
        await Task.Delay(450, ct);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Transfer offer '{op}' submitted." : $"Could not invoke transfer offer response '{op}' on Transfer Activity."
        };
    }

    public static async Task<GameActionApplyResult> ExecuteSubmitTransferOrLoanBidAsync(ActionStep step, CancellationToken ct)
    {
        var bidType = step.Parameters.GetValueOrDefault("bidType", "transfer").Trim().ToLowerInvariant();
        var ok = await MainThreadDispatcher.RunAsync(() =>
        {
            if (bidType == "loan") ClickButtonWithName("loan-offer-button");
            else ClickButtonWithName("transfer-offer-button");
            return ClickButtonWithEvent("SpeakToAction");
        }, ct);
        await Task.Delay(450, ct);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Submitted {bidType} bid." : "Open the player's Transfer Offer screen first to submit the bid."
        };
    }

    public static async Task<GameActionApplyResult> ExecuteManagePlayerTransferStatusAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        await Task.Delay(100, ct);
        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = VerificationStatus.Unverified,
            Message = $"Player transfer status operation '{op}' staged; verify on player's Transfer Status screen."
        };
    }

    public static ContractNegotiationSnapshot ReadContractNegotiationOnMainThread(string? playerQuery)
    {
        var stage = "None";
        var actions = new List<string>();
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.name?.EndsWith("-promise", StringComparison.OrdinalIgnoreCase) ?? false) stage = "Promises";
                else if (el.name?.EndsWith("-term", StringComparison.OrdinalIgnoreCase) ?? false) stage = "Terms";
                if (el.name == "StandardButton" && el.enabledInHierarchy && el.TryCast<SIButton>() is { } btn &&
                    NativeGameFlow.DescribeButtonEvents(btn).Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase))
                {
                    var label = NativeGameFlow.ReadButtonText(btn);
                    if (!string.IsNullOrWhiteSpace(label)) actions.Add(label);
                }
            }
        }
        catch { }

        return new ContractNegotiationSnapshot
        {
            IsActive = stage != "None",
            Stage = stage,
            PlayerName = playerQuery ?? string.Empty,
            AvailableActions = actions
        };
    }

    public static async Task<GameActionApplyResult> ExecuteManageContractOfferAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var ok = await MainThreadDispatcher.RunAsync(() =>
        {
            if (op is "submit_offer" or "finalize" or "set_promises")
                return ClickButtonWithEvent("SpeakToAction");
            if (op == "walk_away")
                return ClickButtonWithEvent("EventFmxExitNegotiations") || ClickButtonWithEvent("EventFmxWithdrawContractNegotiationProcess");
            return false;
        }, ct);
        await Task.Delay(450, ct);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Contract negotiation '{op}' executed." : $"Could not execute contract operation '{op}' in current state."
        };
    }

    public static StaffResponsibilitiesSnapshot ReadStaffResponsibilitiesOnMainThread()
    {
        var duties = new List<StaffResponsibilityEntry>();
        var isPageOpen = false;
        try
        {
            foreach (var path in BindingAccess.EnumeratePaths())
            {
                if (!path.EndsWith(".ResponsibilityName", StringComparison.Ordinal)) continue;
                isPageOpen = true;
                var prefix = path[..^".ResponsibilityName".Length];
                var name = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                var isHuman = string.Equals(BindingAccess.TryReadString($"{prefix}.IsUserInControl"), "True", StringComparison.OrdinalIgnoreCase);
                var staff = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{prefix}.StaffMemberInCharge.Name") ?? (isHuman ? "Human" : "Staff"));
                if (!string.IsNullOrWhiteSpace(name))
                {
                    duties.Add(new StaffResponsibilityEntry
                    {
                        Duty = name,
                        AssignedTo = staff,
                        IsDelegated = !isHuman
                    });
                }
            }
        }
        catch { }

        return new StaffResponsibilitiesSnapshot
        {
            IsPageOpen = isPageOpen,
            Duties = duties,
            NavigationHint = isPageOpen ? null : "Navigate to 'responsibilities' via navigate_to_screen first."
        };
    }

    public static async Task<GameActionApplyResult> ExecuteManageStaffResponsibilityAsync(ActionStep step, CancellationToken ct)
    {
        var assignee = step.Parameters.GetValueOrDefault("assignee", string.Empty).Trim().ToLowerInvariant();
        if (!await MainThreadDispatcher.RunAsync(() => ReadStaffResponsibilitiesOnMainThread().IsPageOpen, ct))
        {
            await NativeScreenNavigation.NavigateAsync("responsibilities", null, ct);
            await Task.Delay(500, ct);
        }

        var ok = await MainThreadDispatcher.RunAsync(() =>
        {
            var changed = assignee == "human"
                ? ClickButtonWithEvent("EventFmxResponsibilityGroupTakeControl") || ClickButtonWithEvent("EventFmxResponsibilityTakeOrDelegateControl")
                : ClickButtonWithEvent("EventFmxResponsibilityGroupDelegateRecommended") || ClickButtonWithEvent("EventFmxResponsibilityTakeOrDelegateControl");
            if (changed) ClickButtonWithEvent("EventFmxResponsibilitySettingsChangeConfirm");
            return changed;
        }, ct);

        await Task.Delay(450, ct);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Updated staff responsibility ({assignee}) and confirmed." : "Could not update staff responsibility."
        };
    }

    public static async Task<GameActionApplyResult> ExecuteManageStaffActionAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        await Task.Delay(100, ct);
        return new GameActionApplyResult
        {
            Submitted = false,
            ObservedStatus = VerificationStatus.Unverified,
            Message = $"Staff action '{op}' requires the target staff profile or Staff screen to be active."
        };
    }

    public static BoardAndVisionSnapshot ReadBoardAndVisionOnMainThread()
    {
        var snap = GameStateReader.CaptureOnMainThread(out _);
        var isPageOpen = false;
        var requests = new List<string>();
        try
        {
            var dd = FindMakeBoardRequestDropdownOnMainThread();
            if (dd is not null)
            {
                isPageOpen = true;
                foreach (var (fullLabel, _, _) in WalkCascadingDropdownChoices(dd))
                    requests.Add(fullLabel);
            }
        }
        catch { }

        return new BoardAndVisionSnapshot
        {
            IsPageOpen = isPageOpen,
            TransferBudgetText = snap.Scouting.TransferBudgetText,
            WageBudgetText = snap.Scouting.WageBudgetRemainingText,
            AvailableRequestCategories = requests,
            NavigationHint = isPageOpen ? null : "Navigate to 'board' via navigate_to_screen first."
        };
    }

    public static async Task<GameActionApplyResult> ExecuteSubmitBoardRequestAsync(ActionStep step, CancellationToken ct)
    {
        var category = step.Parameters.GetValueOrDefault("category", string.Empty).Trim();
        var request = step.Parameters.GetValueOrDefault("request", string.Empty).Trim();
        if (!await MainThreadDispatcher.RunAsync(() => FindMakeBoardRequestDropdownOnMainThread() is not null, ct))
        {
            await NativeScreenNavigation.NavigateAsync("board", null, ct);
            await Task.Delay(700, ct);
        }

        var (submitted, matchedLabel) = await MainThreadDispatcher.RunAsync(() =>
        {
            var dd = FindMakeBoardRequestDropdownOnMainThread();
            if (dd is null) return (false, "MakeBoardRequestButton dropdown not found on Board screen.");
            var items = WalkCascadingDropdownChoices(dd);
            var hit = items.FirstOrDefault(x =>
                (!string.IsNullOrEmpty(category) && !string.IsNullOrEmpty(request) &&
                 x.FullLabel.Contains(category, StringComparison.OrdinalIgnoreCase) &&
                 x.FullLabel.Contains(request, StringComparison.OrdinalIgnoreCase)));
            if (hit.LeafValue is null)
            {
                hit = items.FirstOrDefault(x =>
                    x.FullLabel.Equals(request, StringComparison.OrdinalIgnoreCase) ||
                    x.FullLabel.Contains(request, StringComparison.OrdinalIgnoreCase));
            }
            if (hit.LeafValue is null)
            {
                var sample = string.Join(" | ", items.Take(12).Select(x => x.FullLabel));
                return (false, $"Request '{category} / {request}' not found. Available: {sample}");
            }

            try
            {
                var toWrite = hit.LeafValue;
                if (toWrite.Get()?.TryCast<DynamicReference>() is { } dyn &&
                    BindingAccess.TryGetDynamicProperty(dyn, "RowData") is { } rowData && !rowData.IsNull)
                {
                    toWrite = rowData;
                }
                dd.UpdateDropdownSelectionBinding(toWrite);
                if (dd.SelectionEvents is { Count: > 0 } sel && BindingAccess.UiEvents is { } q)
                    q.QueueEvents(sel);
                return (true, hit.FullLabel);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }, ct);

        if (!submitted)
            return Fail($"Could not submit board request: {matchedLabel}");

        // Wait for board response (either board_request_ok dialog or conversation)
        await Task.Delay(900, ct);
        var responseSummary = await MainThreadDispatcher.RunAsync(() =>
        {
            var dlg = NativeGameFlow.ReadActiveDialogOnMainThread();
            if (dlg is { IsOpen: true })
            {
                var msg = string.IsNullOrWhiteSpace(dlg.Body) ? dlg.Title : $"{dlg.Title}: {dlg.Body}";
                FMDialogHandler.Instance?.PressPrimaryButton(null);
                return $"Dialog acknowledged ({msg})";
            }
            var conv = NativeInboxAndTalk.ReadActiveConversationOnMainThread();
            if (conv.IsActive)
                return $"Board conversation opened ({conv.Options.Count} reply options; call get_active_conversation/respond_conversation).";
            return "Board request submitted.";
        }, ct);

        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Applied,
            Message = $"Submitted board request '{matchedLabel}'. {responseSummary}",
            ReadbackAfter = responseSummary
        };
    }

    private static SIDropdown? FindMakeBoardRequestDropdownOnMainThread()
    {
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
            if (el.TryCast<SIDropdown>() is not { } dd) continue;
            for (var p = (VisualElement?)el; p is not null; p = p.parent)
            {
                if (string.Equals(p.name, "MakeBoardRequestButton", StringComparison.OrdinalIgnoreCase))
                    return dd;
            }
        }
        return null;
    }

    private static List<(string FullLabel, string Path, TypedValue? LeafValue)> WalkCascadingDropdownChoices(SIDropdown dd)
    {
        var results = new List<(string, string, TypedValue?)>();
        if (dd.m_choices is null) return results;

        void Walk(Il2CppSystem.Collections.Generic.List<TypedValue> level, string prefixLabel, string prefixPath, int depth)
        {
            if (depth > 5) return;
            for (var i = 0; i < level.Count && results.Count < 150; i++)
            {
                var item = level[i];
                if (item is null || item.IsNull) continue;
                var label = ExtractMenuChoiceLabel(item);
                var fullLabel = string.IsNullOrEmpty(prefixLabel) ? label : $"{prefixLabel} > {label}";
                var path = string.IsNullOrEmpty(prefixPath) ? i.ToString() : $"{prefixPath},{i}";

                Il2CppSystem.Collections.Generic.List<TypedValue>? children = null;
                try
                {
                    if (item.Get()?.TryCast<DynamicReference>() is { } dyn &&
                        BindingAccess.TryGetDynamicProperty(dyn, "ChildList") is { } cl && !cl.IsNull)
                    {
                        var list = cl.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
                        if (list is { Count: > 0 }) children = list;
                    }
                }
                catch { }

                if (children is not null)
                    Walk(children, fullLabel, path, depth + 1);
                else if (!string.IsNullOrWhiteSpace(fullLabel))
                    results.Add((fullLabel, path, item));
            }
        }

        Walk(dd.m_choices, string.Empty, string.Empty, 0);
        return results;
    }

    private static string ExtractMenuChoiceLabel(TypedValue? choice)
    {
        if (choice is null || choice.IsNull) return string.Empty;
        try
        {
            if (choice.Get()?.TryCast<DynamicReference>() is { } dyn)
            {
                if (BindingAccess.TryGetDynamicProperty(dyn, "RowData") is { } rowData && !rowData.IsNull)
                    return ExtractMenuChoiceLabel(rowData);

                foreach (var propName in new[] { "DisplayValue", "ActionTitle", "Text", "Name", "PanelTitle", "Title" })
                {
                    if (BindingAccess.TryGetDynamicProperty(dyn, propName) is { } val && !val.IsNull)
                    {
                        var text = BindingAccess.CleanRichText(BindingAccess.FormatTypedValue(val)).Replace(" ›", "").Trim();
                        if (!string.IsNullOrWhiteSpace(text)) return text;
                    }
                }
            }
            return BindingAccess.CleanRichText(GameActionExecutor.ExtractChoiceText(choice)).Replace(" ›", "").Trim();
        }
        catch { return string.Empty; }
    }

    // ==================== Helpers ====================

    private static bool PressButton(SIButton btn)
    {
        try { btn.SimulateButtonClick(true); return true; } catch { }
        try
        {
            if (btn.Events is { Count: > 0 } evs && BindingAccess.UiEvents is { } q)
            {
                q.QueueEvents(evs);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool ClickButtonWithEvent(string eventSubstring)
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                if (NativeGameFlow.DescribeButtonEvents(btn).Contains(eventSubstring, StringComparison.OrdinalIgnoreCase))
                    return PressButton(btn);
            }
        }
        catch { }
        return false;
    }

    private static bool ClickButtonWithName(string name)
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (el.name == name && NativeUiTableHelper.IsShown(el) && el.enabledInHierarchy &&
                    el.TryCast<SIButton>() is { } btn)
                    return PressButton(btn);
            }
        }
        catch { }
        return false;
    }

    private static readonly Dictionary<string, SI.Core.DataCollection> FmMenuTables = new(StringComparer.Ordinal);

    internal static bool TriggerFmMenuOptionOnMainThread(string optionName)
    {
        if (!Enum.TryParse<FMMenuOptionEvent.FMMenuOption>(optionName, ignoreCase: true, out var targetOption))
            return false;

        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIDropdown>() is not { } dd || dd.SelectionEvents is not { Count: > 0 } selEvents) continue;

                FMMenuOptionQuantiseAndMapEventContext? mapCtx = null;
                for (var i = 0; i < selEvents.Count; i++)
                {
                    mapCtx = selEvents[i]?.TryCast<FMMenuOptionQuantiseAndMapEventContext>();
                    if (mapCtx is not null) break;
                }
                if (mapCtx is null) continue;

                var table = mapCtx.m_loadedDataCollection ?? LoadMenuTable(mapCtx.m_dataCollection?.AssetGUID);
                if (table is null || string.IsNullOrEmpty(mapCtx.m_menuOptionIDColumn)) continue;

                int? rowKey = null;
                var keyColumn = table.KeyColumn?.Name;
                for (var row = 0; row < table.Rows && rowKey is null; row++)
                {
                    try
                    {
                        var cellStr = BindingAccess.FormatTypedValue(table.Get(mapCtx.m_menuOptionIDColumn, row));
                        var optName = int.TryParse(cellStr, out var num) &&
                                      Enum.GetName(typeof(FMMenuOptionEvent.FMMenuOption), Enum.ToObject(typeof(FMMenuOptionEvent.FMMenuOption), num)) is { } n
                            ? n : cellStr;
                        if (string.Equals(optName, targetOption.ToString(), StringComparison.OrdinalIgnoreCase))
                        {
                            var rawKey = keyColumn is null ? row.ToString() : BindingAccess.FormatTypedValue(table.Get(keyColumn, row));
                            if (int.TryParse(rawKey, out var k)) rowKey = k;
                        }
                    }
                    catch { }
                }
                if (rowKey is null || dd.m_choices is null) continue;

                var choiceIdx = -1;
                for (var c = 0; c < dd.m_choices.Count; c++)
                {
                    var text = BindingAccess.FormatTypedValue(dd.m_choices[c]);
                    if (string.Equals(text, rowKey.Value.ToString(), StringComparison.Ordinal))
                    {
                        choiceIdx = c;
                        break;
                    }
                }
                if (choiceIdx < 0 || BindingAccess.UiEvents is null) continue;

                dd.OnSelectionChangedInternal(choiceIdx);
                BindingAccess.UiEvents.QueueEvents(selEvents);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static SI.Core.DataCollection? LoadMenuTable(string? guid)
    {
        if (string.IsNullOrWhiteSpace(guid)) return null;
        if (FmMenuTables.TryGetValue(guid, out var cached) && cached is not null && !cached.WasCollected && cached.Rows > 0)
            return cached;
        try
        {
            var key = new Il2CppSystem.Object(Il2CppInterop.Runtime.IL2CPP.ManagedStringToIl2Cpp(guid));
            var table = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<SI.Core.DataCollection>(key).WaitForCompletion();
            if (table is not null) FmMenuTables[guid] = table;
            return table;
        }
        catch { return null; }
    }

    private static string ResolveSavesDirectory()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var candidate = Path.Combine(docs, "Sports Interactive", "Football Manager 27", "games");
        if (Directory.Exists(candidate)) return candidate;
        return Path.Combine(Application.persistentDataPath, "games");
    }

    private static async Task WaitForSaveCompleteAsync(CancellationToken ct)
    {
        await Task.Delay(400, ct);
        var deadline = Environment.TickCount64 + 60_000;
        while (Environment.TickCount64 < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var saving = await MainThreadDispatcher.RunAsync(
                () => string.Equals(BindingAccess.TryReadString("game.GameSaving"), "True", StringComparison.OrdinalIgnoreCase), ct);
            if (!saving) break;
            await Task.Delay(300, ct);
        }
    }

    private static async Task<bool> WaitForSaveLoadedAsync(CancellationToken ct)
    {
        var deadline = Environment.TickCount64 + 60_000;
        while (Environment.TickCount64 < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var loaded = await MainThreadDispatcher.RunAsync(
                () => GameStateReader.CaptureLightHeaderOnMainThread().Save.IsLoaded && !NativeGameFlow.IsProcessingOnMainThread(), ct);
            if (loaded) return true;
            await Task.Delay(400, ct);
        }
        return false;
    }

    private static GameActionApplyResult Fail(string message) => new()
    {
        Submitted = false,
        ObservedStatus = VerificationStatus.Failed,
        Message = message
    };
}
