using System.Text.Json;
using System.Text.RegularExpressions;
using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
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

    private static readonly float[] RegistrationScrollStops = [0f, 0.25f, 0.5f, 0.75f, 1.0f];
    private static readonly Regex RegistrationRatioRegex = new(@"\b(\d+)\s*/\s*(\d+)\b", RegexOptions.Compiled);

    public static bool IsRegistrationPageOpenOnMainThread() =>
        NativeUiTableHelper.AllElements().Any(IsRegistrationCompetitionSelector);

    private static bool IsRegistrationCompetitionSelector(VisualElement element) =>
        element.name == "futureSelectionr-dropdown" && NativeUiTableHelper.IsShown(element);

    internal static SquadRegistrationSnapshot ReadVisibleRegistrationOnMainThread()
    {
        var header = ReadRegistrationHeaderOnMainThread();
        return RegistrationDraftRules.Reconcile(header with
        {
            Players = header.IsPageOpen ? ReadVisibleRegistrationRowsOnMainThread(BuildSquadIdLookupOnMainThread()) : [],
            NavigationHint = header.IsPageOpen ? "Visible rows only. Allow navigation for a full scroll." : header.NavigationHint
        }, header.IsPageOpen ? ReadRegistrationEditorOnMainThread(header.CompetitionName) : null);
    }

    public static async Task<SquadRegistrationSnapshot> ReadSquadRegistrationScrolledAsync(CancellationToken ct)
    {
        await EnsureRegistrationPageOpenAsync(ct);

        var squadByName = await MainThreadDispatcher.RunAsync(BuildSquadIdLookupOnMainThread, ct);
        var collected = new Dictionary<(int PlayerId, string FallbackName), RegistrationPlayerEntry>();
        var didScroll = false;

        foreach (var stop in RegistrationScrollStops)
        {
            var (_, high) = await MainThreadDispatcher.RunAsync(() => ScrollRegistrationTableOnMainThread(stop), ct);
            if (high > 0f)
            {
                didScroll = true;
                await Task.Delay(180, ct);
            }

            var visible = await MainThreadDispatcher.RunAsync(() => ReadVisibleRegistrationRowsOnMainThread(squadByName), ct);
            // The first visit after loading a save may render names one frame
            // before their person IDs. Retry the same viewport before scrolling.
            if (visible.Any(p => p.PlayerId <= 0))
            {
                await Task.Delay(160, ct);
                squadByName = await MainThreadDispatcher.RunAsync(BuildSquadIdLookupOnMainThread, ct);
                visible = await MainThreadDispatcher.RunAsync(() => ReadVisibleRegistrationRowsOnMainThread(squadByName), ct);
            }
            foreach (var entry in visible)
                collected[RegistrationPlayerKey(entry.PlayerId, entry.Name)] = entry;

            if (high <= 0f)
                break;
        }

        if (didScroll)
        {
            await MainThreadDispatcher.RunAsync(() => ScrollRegistrationTableOnMainThread(0f), ct);
            await Task.Delay(120, ct);
        }

        var header = await MainThreadDispatcher.RunAsync(ReadRegistrationHeaderOnMainThread, ct);
        return header with { Players = header.IsPageOpen ? collected.Values.ToList() : [] };
    }

    private static async Task EnsureRegistrationPageOpenAsync(CancellationToken ct)
    {
        var ready = await MainThreadDispatcher.RunAsync(IsRegistrationPageOpenOnMainThread, ct);
        if (ready) return;

        await NativeScreenNavigation.NavigateAsync("registration", null, ct);
        await Task.Delay(500, ct);

        var hasSwitches = await MainThreadDispatcher.RunAsync(() => FindRegistrationSwitchesOnMainThread().Count > 0, ct);
        if (hasSwitches) return;

        // If Squad hub opened with a Registration tile button instead of the table directly, click the tile.
        var clickedTile = await MainThreadDispatcher.RunAsync(() => ClickButtonWithEvent(RegistrationPageGuid), ct);
        if (clickedTile)
        {
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(250, ct);
                if (await MainThreadDispatcher.RunAsync(() => FindRegistrationSwitchesOnMainThread().Count > 0, ct))
                    break;
            }
        }
    }

    private static SquadRegistrationSnapshot ReadRegistrationHeaderOnMainThread()
    {
        var elements = NativeUiTableHelper.AllElements();
        var selector = elements.FirstOrDefault(IsRegistrationCompetitionSelector);
        if (selector is null)
            return new SquadRegistrationSnapshot { NavigationHint = "Open the competition registration page first." };

        var rules = new List<string>();
        var additionalRules = new List<string>();
        var seenRuleKeys = new HashSet<string>(StringComparer.Ordinal);
        var allMet = true;
        var canConfirm = false;
        bool? windowOpen = null;
        var hasUnconfirmedChanges = false;
        string? windowStatus = null;
        var competitionName = NativeGameFlow.ReadButtonText(selector).Trim();

        try
        {
            foreach (var path in BindingAccess.EnumeratePaths())
            {
                if (path.EndsWith(".SquadSelectionRuleTitle", StringComparison.Ordinal))
                {
                    var prefix = path[..^".SquadSelectionRuleTitle".Length];
                    var title = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                    var val = BindingAccess.CleanRichText(BindingAccess.TryReadString($"{prefix}.SquadSelectionRuleValue") ?? string.Empty);
                    var metRaw = BindingAccess.TryReadString($"{prefix}.CurrentlyMeetsRule") ?? string.Empty;
                    var met = metRaw is "1" or "True" or "true";
                    var dedupKey = $"{title}|{val}";
                    if (!string.IsNullOrWhiteSpace(title) && seenRuleKeys.Add(dedupKey))
                    {
                        if (!met) allMet = false;
                        rules.Add($"{title}: {val} ({(met ? "OK" : "NOT MET")})");
                    }
                    continue;
                }

                if (path.EndsWith(".IsWindowOpen", StringComparison.Ordinal) &&
                    path.Contains("SquadRegistration", StringComparison.OrdinalIgnoreCase))
                {
                    windowOpen = BindingAccess.TryReadString(path) switch
                    {
                        "True" or "true" or "1" => true,
                        "False" or "false" or "0" => false,
                        _ => windowOpen
                    };
                }

                if (string.IsNullOrEmpty(competitionName) &&
                    (path.Contains("Registration", StringComparison.OrdinalIgnoreCase) ||
                     path.Contains("SquadSelection", StringComparison.OrdinalIgnoreCase)) &&
                    (path.EndsWith(".Competition.Name", StringComparison.Ordinal) ||
                     path.EndsWith(".CompetitionName", StringComparison.Ordinal) ||
                     path.EndsWith(".SelectedCompetitionName", StringComparison.Ordinal)))
                {
                    var candidate = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(candidate))
                        competitionName = candidate;
                }
            }

            foreach (var el in elements)
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.enabledInHierarchy && el.TryCast<SIButton>() is { } btn)
                {
                    var ev = NativeGameFlow.DescribeButtonEvents(btn);
                    if (ev.Contains("EventFmxRevertChanges", StringComparison.Ordinal))
                        hasUnconfirmedChanges = true;
                    if (IsRegistrationConfirmButton(btn, ev))
                        canConfirm = true;
                }

                if (el.TryCast<TextElement>() is not { } text) continue;
                var label = NativeUiTableHelper.ReadPlainText(text).Trim();
                if (label == "注册关闭中" || label.Equals("Registration Closed", StringComparison.OrdinalIgnoreCase))
                {
                    windowOpen = false;
                    windowStatus = label;
                }

                if (label.Length == 0) continue;
                var path = NativeUiTableHelper.TextBindingPath(text);
                var boundToExtraRules = path?.Split('.').Contains("ExtraSquadRules", StringComparer.Ordinal) == true;
                // Some FM27 versions render rule strings through a generic list item binding.
                foreach (var line in label.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if ((boundToExtraRules || IsRegistrationExemptionText(line)) &&
                        !additionalRules.Contains(line, StringComparer.Ordinal))
                        additionalRules.Add(line);
                }
            }

            if (string.IsNullOrWhiteSpace(competitionName))
            {
                var dummy = false;
                var mainComp = BindingAccess.TryReadOrBindString("Human.Team.MainCompetition.Name", ref dummy);
                if (!string.IsNullOrWhiteSpace(mainComp))
                {
                    competitionName = BindingAccess.CleanRichText(mainComp);
                }
                else
                {
                    var nextComp = BindingAccess.TryReadOrBindString("Human.Team.NextFixture.Competition.Name", ref dummy);
                    if (!string.IsNullOrWhiteSpace(nextComp))
                        competitionName = BindingAccess.CleanRichText(nextComp);
                }
            }
        }
        catch { }

        return new SquadRegistrationSnapshot
        {
            IsPageOpen = true,
            CompetitionName = competitionName,
            AllRulesMet = allMet && rules.Count > 0,
            CanConfirm = canConfirm && windowOpen != false,
            IsWindowOpen = windowOpen ?? (canConfirm ? true : null),
            HasUnconfirmedChanges = hasUnconfirmedChanges,
            WindowStatus = windowStatus,
            Rules = rules,
            AdditionalRules = additionalRules
        };
    }

    private static bool IsRegistrationExemptionText(string text) =>
        text.Length > 16 &&
        (text.Contains("无需注册", StringComparison.Ordinal) ||
         text.Contains("无须注册", StringComparison.Ordinal) ||
         text.Contains("无需报名", StringComparison.Ordinal) ||
         text.Contains("无须报名", StringComparison.Ordinal) ||
         text.Contains("do not need to be registered", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("do not have to be registered", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("can play without being registered", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("exempt from registration", StringComparison.OrdinalIgnoreCase));

    private static bool IsRegistrationConfirmButton(SIButton button, string events) =>
        (button.name?.StartsWith("button-primary", StringComparison.OrdinalIgnoreCase) ?? false) &&
        events.Contains("TriggerDialog", StringComparison.OrdinalIgnoreCase);

    private static (int PlayerId, string FallbackName) RegistrationPlayerKey(int playerId, string name) =>
        (playerId, playerId > 0 ? string.Empty : name.ToUpperInvariant());

    private static Dictionary<string, int> BuildSquadIdLookupOnMainThread()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var players = GameStateReader.ReadSquadListOnMainThread()
                .Concat(GameStateReader.ReadDevelopmentSquadOnMainThread("reserves", out _))
                .Concat(GameStateReader.ReadDevelopmentSquadOnMainThread("youth", out _));
            foreach (var group in players.Where(p => p.PlayerId > 0 && !string.IsNullOrWhiteSpace(p.Name))
                         .GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                var ids = group.Select(p => p.PlayerId).Distinct().Take(2).ToArray();
                if (ids.Length == 1) map.Add(group.Key, ids[0]);
            }
        }
        catch { }
        return map;
    }

    private static List<(VisualElement Row, SICheckBox Box)> FindRegistrationSwitchesOnMainThread()
    {
        var result = new List<(VisualElement, SICheckBox)>();
        try
        {
            var elements = NativeUiTableHelper.AllElements();
            if (!elements.Any(IsRegistrationCompetitionSelector)) return result;
            foreach (var (row, table, _) in NativeUiTableHelper.LaidRows(elements))
            {
                if (!NativeUiTableHelper.IsShown(table) || !NativeUiTableHelper.IsShown(row) ||
                    FindDescendantTextNamed(row, "primary-text") is null) continue;
                if (FindInnerCheckBox(row) is { } box && NativeUiTableHelper.IsShown(box))
                    result.Add((row, box));
            }
        }
        catch { }
        return result;
    }

    private static List<RegistrationPlayerEntry> ReadVisibleRegistrationRowsOnMainThread(Dictionary<string, int> squadByName)
    {
        var entries = new List<RegistrationPlayerEntry>();
        var seen = new HashSet<(int PlayerId, string FallbackName)>();

        foreach (var (row, box) in FindRegistrationSwitchesOnMainThread())
        {
            try
            {
                var nameEl = FindDescendantTextNamed(row, "primary-text");
                var name = BindingAccess.CleanRichText(nameEl?.text ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;
                var playerId = ReadRegistrationPlayerId(nameEl, name, squadByName);
                if (!seen.Add(RegistrationPlayerKey(playerId, name))) continue;

                var isRegistered = ReadCheckBoxBoundState(box);
                var isEligible = false;
                try { isEligible = box.enabledInHierarchy; } catch { }

                var flags = new List<string>();
                if (NativeUiTableHelper.FindDescendantNamed(row, "StatusFlags", 16) is { } holder)
                {
                    foreach (var t in EnumerateRowTexts(holder))
                    {
                        var cleaned = BindingAccess.CleanRichText(t.text ?? string.Empty).Trim();
                        if (!string.IsNullOrWhiteSpace(cleaned)) flags.Add(cleaned);
                    }
                }
                var flagSet = flags.ToHashSet(StringComparer.Ordinal);
                var age = 0;
                var position = string.Empty;
                var status = string.Empty;

                foreach (var t in EnumerateRowTexts(row))
                {
                    string elName;
                    try { elName = t.name ?? string.Empty; } catch { elName = string.Empty; }
                    var val = BindingAccess.CleanRichText(t.text ?? string.Empty).Trim();
                    if (elName == "primary-text" || string.IsNullOrWhiteSpace(val) || flagSet.Contains(val)) continue;

                    if (age == 0 && int.TryParse(val, out var parsedAge) && parsedAge is >= 14 and <= 60)
                        age = parsedAge;
                    else if (string.IsNullOrEmpty(position) && elName == "text")
                        position = val;
                    else if (string.IsNullOrEmpty(status))
                        status = val;
                }

                var statusTag = flags.Count > 0 ? string.Join(" ", flags) : (string.IsNullOrWhiteSpace(status) ? null : status);

                entries.Add(new RegistrationPlayerEntry
                {
                    PlayerId = playerId,
                    Name = name,
                    Position = position,
                    Age = age,
                    IsRegistered = isRegistered,
                    IsEligible = isEligible,
                    StatusTag = statusTag
                });
            }
            catch { }
        }

        return entries;
    }

    private static int ReadRegistrationPlayerId(TextElement? nameElement, string name, Dictionary<string, int> roster)
    {
        var path = NativeUiTableHelper.TextBindingPath(nameElement);
        if (path?.EndsWith(".Name", StringComparison.Ordinal) == true)
        {
            var bound = false;
            if (int.TryParse(BindingAccess.TryReadOrBindString($"{path[..^5]}.UniqueId", ref bound), out var id) && id > 0)
                return id;
        }
        return roster.GetValueOrDefault(name);
    }

    private static bool ReadCheckBoxBoundState(SICheckBox box)
    {
        // SICheckBox.value lags until first flipped; read the authoritative bound state via m_valueKey.
        try
        {
            var key = box.m_valueKey;
            var value = BindingAccess.Bindings?.Get(ref key);
            if (value is not null && !value.IsNull)
                return value.AsString() is "True" or "1";
        }
        catch { }

        try { return box.value; }
        catch { return false; }
    }

    private static (float Offset, float HighValue) ScrollRegistrationTableOnMainThread(float? share)
    {
        try
        {
            var first = FindRegistrationSwitchesOnMainThread().FirstOrDefault();
            if (first.Box is null) return (0f, 0f);

            ScrollView? view = null;
            for (var e = first.Box.hierarchy.parent; e is not null && view is null; e = e.hierarchy.parent)
            {
                try { view = e.TryCast<StreamedListView>()?.ScrollViewToScroll; } catch { }
                if (view is null)
                    try { view = e.TryCast<ScrollView>(); } catch { }
                try
                {
                    if (view is not null && view.verticalScroller.highValue <= 0f)
                        view = null;
                }
                catch { view = null; }
            }

            if (view is null) return (0f, 0f);
            var scroller = view.verticalScroller;
            if (share is { } target)
                scroller.value = scroller.highValue * Math.Clamp(target, 0f, 1f);
            return (scroller.value, scroller.highValue);
        }
        catch
        {
            return (0f, 0f);
        }
    }

    private static SICheckBox? FindInnerCheckBox(VisualElement root)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        var seen = 0;
        while (stack.Count > 0 && seen++ < 200)
        {
            var el = stack.Pop();
            try
            {
                if (el != root && el.TryCast<SICheckBox>() is { } found)
                    return found;
                var h = el.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--)
                    stack.Push(h.ElementAt(i));
            }
            catch { }
        }
        return null;
    }

    private static IEnumerable<TextElement> EnumerateRowTexts(VisualElement root)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        var seen = 0;
        while (stack.Count > 0 && seen++ < 500)
        {
            var el = stack.Pop();
            TextElement? text = null;
            try { text = el.TryCast<TextElement>(); } catch { }
            if (text is not null && !string.IsNullOrEmpty(text.text))
                yield return text;

            try
            {
                var h = el.hierarchy;
                for (var i = h.childCount - 1; i >= 0; i--)
                    stack.Push(h.ElementAt(i));
            }
            catch { }
        }
    }

    private static TextElement? FindDescendantTextNamed(VisualElement root, string name)
    {
        foreach (var t in EnumerateRowTexts(root))
        {
            try
            {
                if (string.Equals(t.name, name, StringComparison.Ordinal))
                    return t;
            }
            catch { }
        }
        return null;
    }

    public static async Task<GameActionApplyResult> ExecuteManageSquadRegistrationAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        await EnsureRegistrationPageOpenAsync(ct);
        var header = await MainThreadDispatcher.RunAsync(ReadRegistrationHeaderOnMainThread, ct);
        var competition = step.Parameters.GetValueOrDefault("competition", header.CompetitionName);
        bool SameCompetition() => !string.IsNullOrWhiteSpace(competition) &&
            string.Equals(ReadRegistrationHeaderOnMainThread().CompetitionName, competition, StringComparison.OrdinalIgnoreCase);
        if (!await MainThreadDispatcher.RunAsync(SameCompetition, ct))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Stale, Message = "Registration competition changed or unreadable." };
        if (!header.IsPageOpen || header.IsWindowOpen == false)
        {
            return new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.Rejected,
                Message = header.IsPageOpen
                    ? $"FM27 has closed registration for {header.CompetitionName}. Check the competition's registration exemptions and verify the lineup in FM27."
                    : "FM27 did not open the competition registration page."
            };
        }

        var beforeDraft = await ReconcileRegistrationAsync(await ReadSquadRegistrationScrolledAsync(ct), ct);
        if (!await MainThreadDispatcher.RunAsync(SameCompetition, ct))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Stale, Message = "Competition changed during registration scan." };
        static string Selected(SquadRegistrationSnapshot value) =>
            $"{value.CompetitionName} [{string.Join(",", value.Players.Where(p => p.IsRegistered).Select(p => p.PlayerId).OrderBy(id => id))}]";
        var ok = false;
        var confirmClicked = false;
        var dialogAccepted = false;
        var alreadySelected = false;
        string? dialogKey = null;
        List<string> missingTargets = [];
        string detail;

        if (op == "auto_select")
        {
            ok = await MainThreadDispatcher.RunAsync(() => SameCompetition() && ClickButtonWithEvent("EventFmxAutoSelect"), ct);
            if (!ok)
            {
                detail = "Could not find or click FM27's Auto Select registration button.";
            }
            else
            {
                await Task.Delay(600, ct);
                var afterAuto = await ReadSquadRegistrationScrolledAsync(ct);
                var toppedUp = new List<string>();
                if (!afterAuto.AllRulesMet)
                {
                    var shortfall = EstimateMinimumRuleShortfall(afterAuto.Rules);
                    if (shortfall > 0)
                    {
                        var candidates = afterAuto.Players
                            .Where(p => p.IsEligible && !p.IsRegistered)
                            .Take(shortfall)
                            .Select(p => p.Name)
                            .ToList();
                        if (candidates.Count > 0)
                        {
                            var topUp = await ToggleRegistrationTargetsAsync(candidates, wantRegistered: true, ct);
                            toppedUp.AddRange(topUp.Toggled);
                            await Task.Delay(350, ct);
                        }
                    }
                }

                detail = toppedUp.Count > 0
                    ? $"Squad registration 'auto_select' executed and topped up {toppedUp.Count} eligible player(s) in the draft ({string.Join(", ", toppedUp)}). Use confirm to submit the list."
                    : "Squad registration draft auto-selected. Use confirm to submit the list.";
            }
        }
        else if (op == "confirm")
        {
            for (var attempt = 0; attempt < 6 && !confirmClicked; attempt++)
            {
                var clicked = await MainThreadDispatcher.RunAsync(() =>
                    SameCompetition() ? TryClickConfirmRegistrationButtonOnMainThread() : false, ct);
                if (clicked is null)
                    return UncertainConfirm("registration") with { ReadbackBefore = "draft " + Selected(beforeDraft) };
                confirmClicked = clicked.Value;
                if (!confirmClicked) await Task.Delay(250, ct);
            }

            if (!confirmClicked)
            {
                detail = "FM27 did not enable Confirm. Check the registration window and competition rules; any checkbox changes are still a draft.";
            }
            else
            {
                // Wait for FM27's confirmation dialog and answer primary button via NativeGameFlow.
                var sawDialog = false;
                for (var wait = 0; wait < 16; wait++)
                {
                    await Task.Delay(250, ct);
                    var dlg = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct);
                    if (dlg is { IsOpen: true })
                    {
                        sawDialog = true;
                        dialogKey = dlg.DialogKey;
                        var text = dlg.Title + " " + dlg.Body;
                        if (!text.Contains(competition, StringComparison.OrdinalIgnoreCase) ||
                            !new[] { "注册", "报名", "registration", "register" }.Any(x => text.Contains(x, StringComparison.OrdinalIgnoreCase)))
                            break;
                        var dlgStep = new ActionStep
                        {
                            Kind = AssistantActionKind.RespondDialog,
                            Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["action"] = "primary", ["expectedDialogKey"] = dlg.DialogKey }
                        };
                        var dlgResult = await NativeGameFlow.ExecuteRespondDialogAsync(dlgStep, ct);
                        dialogAccepted = dlgResult is { Submitted: true, ObservedStatus: VerificationStatus.Applied };
                        ok = dialogAccepted;
                        await Task.Delay(500, ct);
                        break;
                    }

                    var stillOpen = await MainThreadDispatcher.RunAsync(() => ReadRegistrationHeaderOnMainThread().IsPageOpen, ct);
                    if (!stillOpen)
                    {
                        ok = true;
                        break;
                    }
                }

                detail = ok
                    ? (sawDialog ? "Squad registration confirmed and confirmation dialog accepted." : "Squad registration confirm button submitted.")
                    : "Clicked Confirm, but could not verify that FM27 accepted the registration list.";
            }
        }
        else if (op is "register" or "unregister")
        {
            var rawTokens = step.Parameters.GetValueOrDefault("playerIds", string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            if (rawTokens.Count == 0)
            {
                detail = $"player_ids is required for '{op}'.";
            }
            else
            {
                var result = await ToggleRegistrationTargetsAsync(rawTokens, wantRegistered: op == "register", ct);
                alreadySelected = result.AlreadyDesired.Count == rawTokens.Count && result.Toggled.Count == 0;
                ok = result.Toggled.Count > 0 || alreadySelected;
                var parts = new List<string>();
                if (result.Toggled.Count > 0) parts.Add($"toggled=[{string.Join(", ", result.Toggled)}]");
                if (result.AlreadyDesired.Count > 0) parts.Add($"already_{op}=[{string.Join(", ", result.AlreadyDesired)}]");
                if (result.Ineligible.Count > 0) parts.Add($"ineligible=[{string.Join(", ", result.Ineligible)}]");
                missingTargets = result.NotFound;
                if (missingTargets.Count > 0) parts.Add($"not_found=[{string.Join(", ", missingTargets)}]");
                detail = ok
                    ? $"Squad registration draft updated ({string.Join("; ", parts)}). Use confirm to submit the list to FM27."
                    : $"Could not update the registration draft ({string.Join("; ", parts)}).";
            }
        }
        else
        {
            detail = $"Unsupported squad registration operation '{op}'.";
        }

        var after = op == "confirm" && ok
            ? await MainThreadDispatcher.RunAsync(ReadRegistrationHeaderOnMainThread, ct)
            : await ReconcileRegistrationAsync(await ReadSquadRegistrationScrolledAsync(ct), ct);
        if (missingTargets.Count > 0 && after.IsPageOpen)
        {
            var availableIds = after.Players.Where(p => p.PlayerId > 0 && p.IsEligible).Select(p => p.PlayerId);
            detail += $" Editable player IDs on {after.CompetitionName}: [{string.Join(", ", availableIds)}].";
        }
        var registeredCount = after.Players.Count(p => p.IsRegistered);
        var verified = ok && (op == "confirm" ? !after.IsPageOpen :
            after.IsPageOpen && after.CompetitionName == competition && after.Players.Count > 0 &&
            (op == "auto_select" ? registeredCount > 0 : step.Parameters["playerIds"].Split(',').All(token =>
                int.TryParse(token, out var id) && after.Players.Any(p => p.PlayerId == id && p.IsRegistered == (op == "register")))));
        return new GameActionApplyResult
        {
            Submitted = (ok && !alreadySelected) || confirmClicked,
            AlreadyConfigured = alreadySelected && verified ? true : null,
            Evidence = ActionReceiptEvidence.Registration(op, beforeDraft, after, confirmClicked, dialogKey, dialogAccepted),
            NextAction = dialogKey != null && !dialogAccepted ? "get_game_flow_state" : null,
            ObservedStatus = verified ? VerificationStatus.Applied :
                ok || confirmClicked ? VerificationStatus.Unverified : VerificationStatus.Failed,
            Message = verified ? detail : $"Unverified registration. {detail} Re-read the competition and selection.",
            ReadbackBefore = "draft " + Selected(beforeDraft),
            ReadbackAfter = op == "confirm" && ok && !after.IsPageOpen
                ? "confirmation accepted, pageClosed=true, submitted " + Selected(beforeDraft)
                : $"draft {Selected(after)}, allRulesMet={after.AllRulesMet}, canConfirm={after.CanConfirm}, selected={registeredCount}/{after.Players.Count}, rules=[{string.Join("; ", after.Rules)}]"
        };
    }

    private static GameActionApplyResult UncertainConfirm(string section) => new()
    {
        Submitted = true, ObservedStatus = VerificationStatus.Unverified, ReadbackUnsupported = true,
        NextAction = "get_game_flow_state",
        Message = $"FM27 raised an exception invoking {section} confirmation. Check the active dialog and list. Do not resubmit."
    };

    // A null result indicates that invocation started but its effect is unknown. Never click a second time.
    private static bool? TryClickConfirmRegistrationButtonOnMainThread()
    {
        var invoking = false;
        try
        {
            if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true }) return false;
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                if (IsRegistrationConfirmButton(btn, NativeGameFlow.DescribeButtonEvents(btn)))
                {
                    invoking = true;
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { if (invoking) return null; }
        return false;
    }

    private static async Task<(List<string> Toggled, List<string> AlreadyDesired, List<string> Ineligible, List<string> NotFound)>
        ToggleRegistrationTargetsAsync(List<string> targets, bool wantRegistered, CancellationToken ct)
    {
        var roster = await MainThreadDispatcher.RunAsync(BuildSquadIdLookupOnMainThread, ct);
        var pending = new List<string>(targets);
        var toggled = new List<string>();
        var alreadyDesired = new List<string>();
        var ineligible = new List<string>();
        var didScroll = false;

        foreach (var stop in RegistrationScrollStops)
        {
            if (pending.Count == 0) break;

            var (_, high) = await MainThreadDispatcher.RunAsync(() => ScrollRegistrationTableOnMainThread(stop), ct);
            if (high > 0f)
            {
                didScroll = true;
                await Task.Delay(200, ct);
            }

            var toggledAtStop = await MainThreadDispatcher.RunAsync(() =>
            {
                var clickedHere = 0;
                foreach (var (row, box) in FindRegistrationSwitchesOnMainThread())
                {
                    if (pending.Count == 0) break;
                    var nameElement = FindDescendantTextNamed(row, "primary-text");
                    var name = NativeUiTableHelper.ReadPlainText(nameElement).Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    var playerId = ReadRegistrationPlayerId(nameElement, name, roster);
                    var matchIndex = pending.FindIndex(t => int.TryParse(t, out var id)
                        ? id > 0 && id == playerId
                        : string.Equals(t, name, StringComparison.OrdinalIgnoreCase));
                    if (matchIndex < 0) continue;

                    pending.RemoveAt(matchIndex);

                    var enabled = false;
                    try { enabled = box.enabledInHierarchy; } catch { }
                    if (!enabled)
                    {
                        ineligible.Add(name);
                        continue;
                    }

                    var current = ReadCheckBoxBoundState(box);
                    if (current == wantRegistered)
                    {
                        alreadyDesired.Add(name);
                        continue;
                    }

                    box.SimulateCheckboxClick();
                    toggled.Add(name);
                    clickedHere++;
                }
                return clickedHere;
            }, ct);

            if (toggledAtStop > 0)
                await Task.Delay(260, ct);

            if (high <= 0f) break;
        }

        if (didScroll)
        {
            await MainThreadDispatcher.RunAsync(() => ScrollRegistrationTableOnMainThread(0f), ct);
            await Task.Delay(150, ct);
        }

        return (toggled, alreadyDesired, ineligible, pending);
    }

    private static int EstimateMinimumRuleShortfall(List<string> rules)
    {
        var shortfall = 0;
        foreach (var rule in rules)
        {
            if (!rule.Contains("NOT MET", StringComparison.OrdinalIgnoreCase)) continue;
            var isMin = rule.Contains("下限", StringComparison.OrdinalIgnoreCase) ||
                        rule.Contains("最少", StringComparison.OrdinalIgnoreCase) ||
                        rule.Contains("Min", StringComparison.OrdinalIgnoreCase);
            var isMax = rule.Contains("上限", StringComparison.OrdinalIgnoreCase) ||
                        rule.Contains("最多", StringComparison.OrdinalIgnoreCase) ||
                        rule.Contains("Max", StringComparison.OrdinalIgnoreCase);
            if (!isMin || isMax) continue;

            var match = RegistrationRatioRegex.Match(rule);
            if (!match.Success) continue;
            if (int.TryParse(match.Groups[1].Value, out var have) &&
                int.TryParse(match.Groups[2].Value, out var need) &&
                have < need)
            {
                shortfall = Math.Max(shortfall, need - have);
            }
        }
        return shortfall;
    }

    // ==================== Shirt Numbers ====================

    public static ShirtNumbersSnapshot ReadShirtNumbersOnMainThread()
    {
        var isPageOpen = false;
        var canConfirm = false;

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

        if (!isPageOpen)
            return new ShirtNumbersSnapshot
            {
                IsPageOpen = false,
                NavigationHint = "Navigate to 'shirt_numbers' via navigate_to_screen first."
            };

        var players = new List<ShirtNumberEntry>();
        var available = new List<int>();
        string? note = null;
        try
        {
            var availability = ReadShirtNumberAvailabilityOnMainThread();
            var roster = ReadShirtNumberRosterOnMainThread(out var unresolved);
            foreach (var (playerId, name, position) in roster)
            {
                var number = availability.NumberFor(name);
                players.Add(new ShirtNumberEntry
                {
                    PlayerId = playerId,
                    Name = name,
                    Position = position,
                    CurrentNumber = number,
                    NeedsNumber = number is null
                });
            }

            available = availability.FreeNumbers;
            var confirmHint = canConfirm && players.Any(p => p.NeedsNumber)
                ? " Confirm button is enabled (canConfirm=true); you may run auto_assign or confirm directly."
                : string.Empty;
            note = $"Numbers come from the page's own number dropdown ({availability.FormatAvailabilityHint()}). " +
                   $"Roster: {players.Count} players from the squad-number session" +
                   (unresolved > 0 ? $"; {unresolved} player reference(s) could not be resolved to a player id." : ".") +
                   confirmHint;
        }
        catch (Exception ex)
        {
            note = "The squad-number page could not be read: " + ex.Message;
        }

        return new ShirtNumbersSnapshot
        {
            IsPageOpen = true,
            CanConfirm = canConfirm,
            Players = players,
            AvailableNumbers = available,
            Note = note
        };
    }

    private static string? FindSquadNumbersSessionBaseOnMainThread()
    {
        var candidates = new List<string>();
        foreach (var path in BindingAccess.EnumeratePaths(60000))
        {
            if (!path.EndsWith(".SquadNumbers.Players", StringComparison.Ordinal)) continue;
            if (BindingAccess.TryGetValueList(BindingAccess.TryGetValue(path)) is null) continue;
            candidates.Add(path[..^".SquadNumbers.Players".Length]);
        }

        if (candidates.Count == 0) return null;
        if (candidates.Count == 1) return candidates[0];

        // Prefer the newest mounted session that actually has active visible row bindings (.Items.X.binding).
        for (var i = candidates.Count - 1; i >= 0; i--)
        {
            if (ReadVisibleShirtNumberRowsOnMainThread(candidates[i]).Count > 0)
                return candidates[i];
        }

        return candidates[^1];
    }

    private static List<SIDropdown> FindShirtNumberDropdownsOnMainThread()
    {
        var dropdowns = new List<SIDropdown>();
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(element)) continue;
            if (element.TryCast<SIDropdown>() is not { } dropdown) continue;
            var rect = element.worldBound;
            if (rect.x < 440 || rect.x > 470 || rect.width < 100) continue;
            dropdowns.Add(dropdown);
        }

        return dropdowns.OrderBy(d => d.worldBound.y).ToList();
    }

    private static ShirtNumberAvailability ReadShirtNumberAvailabilityOnMainThread()
    {
        var dropdowns = FindShirtNumberDropdownsOnMainThread();
        var choices = new List<ShirtNumberChoice>();
        // Inspect up to 6 visible dropdowns so position-specific numbers (e.g. #1 GK-only vs outfield) are aggregated accurately.
        foreach (var dropdown in dropdowns.Take(6))
        {
            if (dropdown?.m_choices is not { } list) continue;
            foreach (var choice in list)
            {
                var disabled = false;
                try
                {
                    if (choice.Get()?.TryCast<DynamicReference>() is { } record &&
                        BindingAccess.ReadDynamicRecordFields(record).TryGetValue("Disabled", out var flag))
                        disabled = string.Equals(flag, "True", StringComparison.OrdinalIgnoreCase);
                }
                catch { }

                choices.Add(ShirtNumberChoiceParser.Parse(GameActionExecutor.ExtractChoiceText(choice), disabled));
            }
        }

        return ShirtNumberAvailabilityBuilder.Build(choices);
    }

    private static List<(int PlayerId, string Name, string Position)> ReadShirtNumberRosterOnMainThread(out int unresolved)
    {
        unresolved = 0;
        var roster = new List<(int PlayerId, string Name, string Position)>();
        var basePath = FindSquadNumbersSessionBaseOnMainThread();
        if (basePath is null) return roster;

        var list = BindingAccess.TryGetValueList(BindingAccess.TryGetValue(basePath + ".SquadNumbers.Players"));
        if (list is null) return roster;

        // The page keeps its own roster: the first team plus every other player that may hold a number.
        // Read the player id from each person reference itself; the first-team index map only covers the squad.
        var squad = GameStateReader.ReadSquadListOnMainThread();
        var byId = squad.GroupBy(p => p.PlayerId).ToDictionary(g => g.Key, g => g.First());
        var seen = new HashSet<int>();
        var bound = false;
        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            if (item is null || item.IsNull)
            {
                unresolved++;
                continue;
            }

            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var read = false;
            try
            {
                read = NativeUiTableHelper.TryBindAndReadTempProps(
                    item, $"fm27ai.shirtRoster.{i}", ["UniqueId", "Name", "PositionCombinedString"], out fields, ref bound);
            }
            catch { }

            if (!read || !int.TryParse(fields.GetValueOrDefault("UniqueId"), out var playerId) || playerId <= 0 || !seen.Add(playerId))
            {
                unresolved++;
                continue;
            }

            var name = BindingAccess.CleanRichText(fields.GetValueOrDefault("Name") ?? string.Empty);
            var position = fields.GetValueOrDefault("PositionCombinedString") ?? string.Empty;
            if (byId.TryGetValue(playerId, out var snapshot))
            {
                if (string.IsNullOrWhiteSpace(name)) name = snapshot.Name;
                if (string.IsNullOrWhiteSpace(position)) position = snapshot.Position;
            }

            roster.Add((playerId, name, position));
        }

        return roster;
    }

    private sealed record ShirtNumberRow(string Key, int Index, int PlayerId, string Name);

    private static List<ShirtNumberRow> ReadVisibleShirtNumberRowsOnMainThread(string basePath)
    {
        var rows = new List<ShirtNumberRow>();
        for (var slot = 0; slot < 64; slot++)
        {
            var key = slot.ToString("X");
            var rowPrefix = basePath + ".Items." + key + ".";
            if (BindingAccess.TryGetValue(rowPrefix + "binding") is null) continue;
            var bound = false;
            var idText = BindingAccess.TryReadOrBindString(rowPrefix + "binding.UniqueId", ref bound);
            if (!int.TryParse(idText, out var playerId) || playerId <= 0) continue;
            var name = BindingAccess.CleanRichText(BindingAccess.TryReadString(rowPrefix + "binding.Name") ?? string.Empty);
            var index = int.TryParse(BindingAccess.TryReadString(rowPrefix + "Index"), out var parsed) ? parsed : int.MaxValue;
            rows.Add(new ShirtNumberRow(key, index, playerId, name));
        }

        return rows.OrderBy(row => row.Index).ToList();
    }

    private sealed record ShirtNumberDropdownRow(SIDropdown Dropdown, int Slot);

    private sealed record ShirtNumberSelection(SIDropdown Dropdown, int PreviousIndex, int AppliedIndex);

    /// <summary>
    /// Finds the squad-number table through one of its number dropdowns and pairs every visible dropdown with the
    /// table row slot it belongs to. The table owns its scroll view, so this is also the scroll entry point.
    /// </summary>
    private static (StreamedListView Table, List<ShirtNumberDropdownRow> Rows)? FindShirtNumberTableOnMainThread()
    {
        var dropdowns = FindShirtNumberDropdownsOnMainThread();
        foreach (var dropdown in dropdowns)
        {
            (StreamedListView Table, int Index)? first;
            try { first = NativeUiTableHelper.RowOf(dropdown); }
            catch { continue; }
            if (first is null) continue;

            var rows = new List<ShirtNumberDropdownRow>();
            foreach (var candidate in dropdowns)
            {
                (StreamedListView Table, int Index)? row;
                try { row = NativeUiTableHelper.RowOf(candidate); }
                catch { continue; }
                if (row is null || row.Value.Table.Pointer != first.Value.Table.Pointer) continue;
                rows.Add(new ShirtNumberDropdownRow(candidate, row.Value.Index));
            }

            return (first.Value.Table, rows.OrderBy(r => r.Slot).ToList());
        }

        return null;
    }

    private static ShirtNumberSelection? TrySelectShirtNumberOnMainThread(int playerId, string? playerName, int number, out string detail)
    {
        detail = string.Empty;
        var basePath = FindSquadNumbersSessionBaseOnMainThread();
        if (basePath is null)
        {
            detail = "The squad-number session is not bound yet; open the Squad Numbers page and retry.";
            return null;
        }

        var rows = ReadVisibleShirtNumberRowsOnMainThread(basePath);
        var row = rows.FirstOrDefault(r => r.PlayerId == playerId);
        if (row is null && !string.IsNullOrWhiteSpace(playerName))
            row = rows.FirstOrDefault(r => string.Equals(r.Name, playerName.Trim(), StringComparison.Ordinal));
        if (row is null)
        {
            detail = "not-visible";
            return null;
        }

        var table = FindShirtNumberTableOnMainThread();
        var dropdowns = table is { } found ? found.Rows.Select(r => r.Dropdown).ToList() : FindShirtNumberDropdownsOnMainThread();
        if (dropdowns.Count == 0)
        {
            detail = "No number dropdown is visible on the Squad Numbers page.";
            return null;
        }

        // The table's row slots start at 0 while the row binding's Index starts at 1; fall back to the
        // top-to-bottom order when the two spaces do not line up.
        SIDropdown? dropdown = null;
        if (table is { } slots)
        {
            dropdown = slots.Rows.FirstOrDefault(r => r.Slot + 1 == row.Index)?.Dropdown
                       ?? slots.Rows.FirstOrDefault(r => r.Slot == row.Index)?.Dropdown;
        }

        if (dropdown is null)
        {
            var position = rows.IndexOf(row);
            dropdown = position >= 0 && position < dropdowns.Count ? dropdowns[position] : dropdowns[0];
        }

        if (dropdown.m_choices is not { } choices)
        {
            detail = "The player's number dropdown has no options.";
            return null;
        }

        var previousIndex = -1;
        for (var i = 0; i < choices.Count; i++)
        {
            var current = ShirtNumberChoiceParser.Parse(GameActionExecutor.ExtractChoiceText(choices[i]));
            if (current.IsTaken && string.Equals(current.Owner, row.Name, StringComparison.Ordinal))
            {
                previousIndex = i;
                break;
            }

            if (previousIndex < 0 && current.IsNone) previousIndex = i;
        }

        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            var disabled = false;
            try
            {
                if (choice.Get()?.TryCast<DynamicReference>() is { } record &&
                    BindingAccess.ReadDynamicRecordFields(record).TryGetValue("Disabled", out var flag))
                    disabled = string.Equals(flag, "True", StringComparison.OrdinalIgnoreCase);
            }
            catch { }

            var parsed = ShirtNumberChoiceParser.Parse(GameActionExecutor.ExtractChoiceText(choice), disabled);
            if (parsed.Number != number) continue;
            if (parsed.IsTaken && !string.Equals(parsed.Owner, row.Name, StringComparison.Ordinal))
            {
                detail = $"Number {number} is already taken by {parsed.Owner}.";
                return null;
            }

            dropdown.OnSelectionChangedInternal(i);
            if (dropdown.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);
            detail = string.Equals(parsed.Owner, row.Name, StringComparison.Ordinal) ? "already" : "selected";
            return new ShirtNumberSelection(dropdown, previousIndex, i);
        }

        detail = $"Number {number} is not offered by the page's number dropdown.";
        return null;
    }

    private static bool RevertShirtNumberSelectionOnMainThread(ShirtNumberSelection selection)
    {
        try
        {
            if (selection.PreviousIndex < 0 || selection.PreviousIndex == selection.AppliedIndex) return false;
            selection.Dropdown.OnSelectionChangedInternal(selection.PreviousIndex);
            if (selection.Dropdown.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static (float Offset, float HighValue) ScrollShirtNumbersTableOnMainThread(float? share)
    {
        try
        {
            var table = FindShirtNumberTableOnMainThread()?.Table;
            if (table is null) return (0f, 0f);

            var view = FindScrollableViewOnMainThread(table);
            if (view is null) return (0f, 0f);

            var scroller = view.verticalScroller;
            if (share is { } target) scroller.value = scroller.highValue * Math.Clamp(target, 0f, 1f);
            return (scroller.value, scroller.highValue);
        }
        catch
        {
            return (0f, 0f);
        }
    }

    private static bool HasScrollRange(ScrollView? view)
    {
        try { return view is not null && view.verticalScroller.highValue > 0f; }
        catch { return false; }
    }

    internal static ScrollView? FindScrollableViewOnMainThread(StreamedListView table)
    {
        ScrollView? view = null;
        try { view = table.ScrollViewToScroll; } catch { }
        if (HasScrollRange(view)) return view;

        for (var e = (VisualElement)table; e is not null; e = e.hierarchy.parent)
        {
            ScrollView? ancestor = null;
            try { ancestor = e.TryCast<ScrollView>(); } catch { }
            if (HasScrollRange(ancestor)) return ancestor;
        }

        // The table scrolls through a view inside itself rather than through an ancestor.
        var queue = new Queue<VisualElement>();
        queue.Enqueue(table);
        var seen = 0;
        while (queue.Count > 0 && seen++ < 600)
        {
            var current = queue.Dequeue();
            ScrollView? descendant = null;
            try { descendant = current.TryCast<ScrollView>(); } catch { }
            if (HasScrollRange(descendant)) return descendant;
            try
            {
                var hierarchy = current.hierarchy;
                for (var i = 0; i < hierarchy.childCount; i++) queue.Enqueue(hierarchy.ElementAt(i));
            }
            catch { }
        }

        return null;
    }

    private static async Task<GameActionApplyResult> ExecuteAssignShirtNumberAsync(ActionStep step, CancellationToken ct)
    {
        var playerId = step.TargetPlayerId ??
                       (int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var parsedId) ? parsedId : 0);
        var number = int.TryParse(step.Parameters.GetValueOrDefault("number"), out var parsedNumber) ? parsedNumber : 0;
        var playerName = step.Parameters.GetValueOrDefault("playerName");
        if (playerId <= 0 || number <= 0)
            return Fail("Shirt numbers 'assign' requires player_id and number.");

        if (!await MainThreadDispatcher.RunAsync(() => ReadShirtNumbersOnMainThread().IsPageOpen, ct))
        {
            await NativeScreenNavigation.NavigateAsync("shirt_numbers", null, ct);
            await Task.Delay(600, ct);
        }

        var scrolled = false;
        var scrolledTo = 0f;
        foreach (var stop in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
        {
            if (stop > 0f)
            {
                var (_, high) = await MainThreadDispatcher.RunAsync(() => ScrollShirtNumbersTableOnMainThread(stop), ct);
                if (high <= 0f) break;
                scrolled = true;
                scrolledTo = stop;
                await Task.Delay(400, ct);
            }

            var attempt = await MainThreadDispatcher.RunAsync(() =>
            {
                var selection = TrySelectShirtNumberOnMainThread(playerId, playerName, number, out var detail);
                return (Selection: selection, Detail: detail);
            }, ct);

            if (attempt.Selection is { } applied)
            {
                await Task.Delay(450, ct);
                var snapshot = await MainThreadDispatcher.RunAsync(ReadShirtNumbersOnMainThread, ct);
                var entry = snapshot.Players.FirstOrDefault(p => p.PlayerId == playerId);
                if (entry?.CurrentNumber != number)
                {
                    // Never leave a half-applied selection behind: put the dropdown back before scrolling away.
                    var reverted = await MainThreadDispatcher.RunAsync(() => RevertShirtNumberSelectionOnMainThread(applied), ct);
                    if (scrolled)
                    {
                        await MainThreadDispatcher.RunAsync(() => ScrollShirtNumbersTableOnMainThread(0f), ct);
                        await Task.Delay(150, ct);
                    }

                    return new GameActionApplyResult
                    {
                        Submitted = true,
                        ObservedStatus = VerificationStatus.Unverified,
                        ReadbackUnsupported = reverted,
                        NextAction = reverted ? "get_registration_and_numbers" : null,
                        Evidence = JsonSerializer.SerializeToElement(new { playerId, number, rollbackRequested = reverted }),
                        Message = $"Selected number {number} in the player's dropdown, but the page did not show it. " +
                                  (reverted ? "Requested rollback. Check the actual number before proceeding." : "The page may still hold that selection."),
                        ReadbackAfter = entry is null ? "player not found" : $"number={entry.CurrentNumber?.ToString() ?? "none"}"
                    };
                }

                if (scrolled)
                {
                    await MainThreadDispatcher.RunAsync(() => ScrollShirtNumbersTableOnMainThread(0f), ct);
                    await Task.Delay(150, ct);
                }

                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Applied,
                    Message = $"Assigned number {number} to {entry.Name} and read it back from the page.",
                    ReadbackAfter = $"number={entry.CurrentNumber}"
                };
            }

            if (attempt.Detail != "not-visible")
            {
                var hint = await MainThreadDispatcher.RunAsync(
                    () => ReadShirtNumberAvailabilityOnMainThread().FormatAvailabilityHint(), ct);
                if (scrolled)
                {
                    await MainThreadDispatcher.RunAsync(() => ScrollShirtNumbersTableOnMainThread(0f), ct);
                    await Task.Delay(150, ct);
                }

                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Rejected,
                    Message = $"{attempt.Detail} Availability: {hint}"
                };
            }
        }

        if (scrolled)
        {
            await MainThreadDispatcher.RunAsync(() => ScrollShirtNumbersTableOnMainThread(0f), ct);
            await Task.Delay(150, ct);
        }

        return Fail(scrolled
            ? $"Player {playerId} was not among the visible squad-number rows even after scrolling to {scrolledTo:P0} of the table."
            : $"Player {playerId} is not among the visible squad-number rows and the table could not be scrolled.");
    }

    public static async Task<GameActionApplyResult> ExecuteManageShirtNumbersAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        if (!await MainThreadDispatcher.RunAsync(() => ReadShirtNumbersOnMainThread().IsPageOpen, ct))
        {
            await NativeScreenNavigation.NavigateAsync("shirt_numbers", null, ct);
            await Task.Delay(500, ct);
        }

        if (op == "assign")
            return await ExecuteAssignShirtNumberAsync(step, ct);

        var ok = false;
        ShirtNumbersSnapshot? beforeAuto = null;
        if (op == "confirm")
        {
            // Retry briefly in case FM27 is finishing mounting/enabling the Confirm button after SquadNumbers opens.
            for (var attempt = 0; attempt < 4 && !ok; attempt++)
            {
                var clicked = await MainThreadDispatcher.RunAsync(() =>
                    ReadShirtNumbersOnMainThread().IsPageOpen ? TryClickConfirmRegistrationButtonOnMainThread() : false, ct);
                if (clicked is null) return UncertainConfirm("shirt numbers");
                ok = clicked.Value;
                if (!ok) await Task.Delay(300, ct);
            }
        }
        else if (op == "auto_assign")
        {
            var clicked = await MainThreadDispatcher.RunAsync(() =>
            {
                beforeAuto = ReadShirtNumbersOnMainThread();
                if (!ShirtNumberConfirmationRules.CanAutoAssign(beforeAuto,
                        NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true }) ||
                    FindButtonWithEvent("EventFmxAutoSelect") is not { } button)
                    return (bool?)false;
                try { button.SimulateButtonClick(true); return true; }
                catch { return null; }
            }, ct);
            if (clicked is null) return UncertainConfirm("shirt number auto-assignment");
            if (!clicked.Value)
                return new GameActionApplyResult
                {
                    ObservedStatus = VerificationStatus.Rejected,
                    Message = "Cannot verify the squad numbers page, roster or enabled auto-assignment button. No change."
                };
            ok = true;
        }

        await Task.Delay(450, ct);
        var dialogConfirmed = false;
        string? dialogKey = null;
        if (ok && op == "confirm")
        {
            // FM27 opens its native confirmation dialog a moment after the click. Poll for it instead of
            // probing once and reporting Applied without ever confirming.
            for (var i = 0; i < 40; i++)
            {
                var dialog = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct);
                if (dialog is { IsOpen: true })
                {
                    dialogKey = dialog.DialogKey;
                    if (!ShirtNumberConfirmationRules.IsConfirmation(dialog)) break;
                    var answer = await NativeGameFlow.ExecuteRespondDialogAsync(new ActionStep
                    {
                        Kind = AssistantActionKind.RespondDialog,
                        Parameters = new() { ["action"] = "primary", ["expectedDialogKey"] = dialogKey }
                    }, ct);
                    dialogConfirmed = answer is { Submitted: true, ObservedStatus: VerificationStatus.Applied };
                    break;
                }

                await Task.Delay(150, ct);
            }
        }

        if (!ok)
        {
            var diag = string.Empty;
            if (op == "confirm")
            {
                var avail = await MainThreadDispatcher.RunAsync(
                    () => ReadShirtNumberAvailabilityOnMainThread().FormatAvailabilityHint(), ct);
                diag = $" Availability: {avail}";
            }

            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = op == "confirm"
                    ? $"Could not click shirt numbers 'confirm': the page's confirm button is disabled or missing, so there is nothing to confirm.{diag}"
                    : $"Could not execute shirt numbers '{op}'."
            };
        }

        if (op == "auto_assign")
        {
            var (afterAuto, dialogOpen) = await MainThreadDispatcher.RunAsync(() =>
                (ReadShirtNumbersOnMainThread(), NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true }), ct);
            var verified = ShirtNumberConfirmationRules.AutoAssignmentVerified(beforeAuto!, afterAuto, dialogOpen);
            return new GameActionApplyResult
            {
                Submitted = true, ReadbackUnsupported = !verified,
                ObservedStatus = verified ? VerificationStatus.Applied : VerificationStatus.Unverified,
                NextAction = dialogOpen ? "get_game_flow_state" : verified ? null : "get_registration_and_numbers",
                Message = verified
                    ? "All listed players have distinct squad numbers. Review the draft before confirming."
                    : "Could not verify the same roster with all squad numbers assigned. Check the page before confirming or retrying.",
                ReadbackAfter = $"pageOpen={afterAuto.IsPageOpen}, players={afterAuto.Players.Count}, canConfirm={afterAuto.CanConfirm}, needsNumber={afterAuto.Players.Count(p => p.NeedsNumber)}, free={afterAuto.AvailableNumbers.Count}"
            };
        }

        var observed = await MainThreadDispatcher.RunAsync(() => (
            State: BindingAccess.TryReadString("continue.State"),
            PageOpen: ReadShirtNumbersOnMainThread().IsPageOpen,
            DialogOpen: NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true }), ct);
        var status = ShirtNumberConfirmationRules.Observe(observed.State, observed.PageOpen, observed.DialogOpen, dialogConfirmed);
        return new GameActionApplyResult
        {
            Submitted = true, ObservedStatus = status,
            ReadbackUnsupported = status != VerificationStatus.Applied,
            NextAction = observed.DialogOpen ? "get_game_flow_state" :
                status != VerificationStatus.Applied ? "get_registration_and_numbers" : null,
            Evidence = JsonSerializer.SerializeToElement(new
            {
                dialogKey, dialogConfirmed, continueState = observed.State,
                pageOpen = observed.PageOpen, dialogOpen = observed.DialogOpen
            }),
            ReadbackAfter = $"dialogConfirmed={dialogConfirmed} continueState={observed.State} pageOpen={observed.PageOpen}",
            Message = status == VerificationStatus.Applied
                ? "FM27 accepted the squad number confirmation and left the page."
                : "Squad number confirmation was clicked. Check the active dialog and squad number list before proceeding. Do not resubmit."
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
            {
                if (await MainThreadDispatcher.RunAsync(NativeMatchDayFlow.IsMatchReplayOpenOnMainThread, ct))
                    return Fail("FM27 reports game.CanSave=false because a match highlights/replay viewer is currently open. Call control_match_flow(action=\"leave_match\") to exit the replay first, then retry saving.");
                return Fail("FM27 reports game.CanSave=false right now. FM27 does not allow saving during a match; clear the open dialog or panel and let the match continue first.");
            }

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

        if (op is "continue_last" or "load" && !await WaitForLoadControlsAsync(ct))
            return Fail("FM27 has not finished opening the Main Menu. Retry when its load controls appear.");

        if (op == "continue_last")
        {
            await WarmLastSaveBindingAsync(ct);
            var dir = ResolveSavesDirectory();
            var fallbackStem = ResolveMostRecentSaveStemOnDisk(dir);
            var sent = await MainThreadDispatcher.RunAsync<(bool Sent, string Target)>(() =>
            {
                if (BindingAccess.Events is null) return (false, string.Empty);

                var bound = false;
                var lastSaveVal = BindingAccess.TryGetOrBindValue("app.LastSave", ref bound);
                var lastSaveRec = lastSaveVal?.Get()?.TryCast<DynamicReference>() ?? lastSaveVal?.Get()?.TryCast<Record>();
                var lastSaveStem = ReadLastSaveFileName(lastSaveRec);

                if (!string.IsNullOrWhiteSpace(lastSaveStem) &&
                    ResolveSaveStemOnDisk(dir, lastSaveStem) is { } existingLast)
                {
                    if (ClickButtonWithEvent("LoadSelectedGame"))
                        return (true, existingLast);
                    if (lastSaveRec is not null)
                    {
                        BindingAccess.Events.SendEvent(new LoadSelectedGameEvent { LoadGameDataRecord = lastSaveRec });
                        return (true, existingLast);
                    }
                }

                if (!string.IsNullOrWhiteSpace(fallbackStem) &&
                    TryBuildLoadRecordOnMainThread(fallbackStem) is { } fallbackRecord)
                {
                    BindingAccess.Events.SendEvent(new LoadSelectedGameEvent { LoadGameDataRecord = fallbackRecord });
                    return (true, fallbackStem);
                }

                if (ClickButtonWithEvent("LoadSelectedGame"))
                    return (true, lastSaveStem ?? "last save");

                return (false, string.Empty);
            }, ct);
            if (!sent.Sent) return Fail("Could not send LoadSelectedGameEvent for LastSave (ensure FM27 is at Main Menu and at least one .fm save exists).");

            var loaded = await WaitForSaveLoadedAsync(ct);
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = loaded ? VerificationStatus.Applied : VerificationStatus.PendingInGame,
                Message = loaded ? $"Loaded save '{sent.Target}'." : $"Load requested for '{sent.Target}'; save is still loading.",
                ReadbackAfter = sent.Target
            };
        }

        if (op == "load" && !string.IsNullOrWhiteSpace(saveName))
        {
            var dir = ResolveSavesDirectory();
            var resolvedStem = ResolveSaveStemOnDisk(dir, saveName);
            if (string.IsNullOrWhiteSpace(resolvedStem))
                return Fail($"Save '{saveName}' was not found in '{dir}'.");

            await WarmLastSaveBindingAsync(ct);
            var selected = await MainThreadDispatcher.RunAsync(() =>
            {
                if (BindingAccess.Events is not null &&
                    TryBuildLoadRecordOnMainThread(resolvedStem) is { } record)
                {
                    BindingAccess.Events.SendEvent(new LoadSelectedGameEvent { LoadGameDataRecord = record });
                    return true;
                }
                return false;
            }, ct);
            if (!selected) return Fail($"Could not send LoadSelectedGameEvent for save '{resolvedStem}'.");
            var loaded = await WaitForSaveLoadedAsync(ct);
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = loaded ? VerificationStatus.Applied : VerificationStatus.PendingInGame,
                Message = loaded ? $"Loaded save '{resolvedStem}'." : $"Loading save '{resolvedStem}'...",
                ReadbackAfter = resolvedStem
            };
        }

        return Fail($"Unsupported save operation '{op}'.");
    }

    private static async Task<bool> WaitForLoadControlsAsync(CancellationToken ct)
    {
        var deadline = Environment.TickCount64 + 95_000;
        while (Environment.TickCount64 < deadline)
        {
            var ready = await MainThreadDispatcher.RunAsync(() =>
                BindingAccess.Events is not null &&
                (GameStateReader.CaptureLightHeaderOnMainThread().Save.IsLoaded ||
                 FindButtonWithEvent("LoadGameTileSelection") is not null ||
                 FindButtonWithEvent("LoadSelectedGame") is not null), ct);
            if (ready) return true;
            await Task.Delay(350, ct);
        }
        return false;
    }

    private static async Task WarmLastSaveBindingAsync(CancellationToken ct)
    {
        for (var i = 0; i < 6; i++)
        {
            var ready = await MainThreadDispatcher.RunAsync(() =>
            {
                var bound = false;
                return BindingAccess.TryGetOrBindValue("app.LastSave", ref bound) is not null;
            }, ct);
            if (ready) break;
            await Task.Delay(150, ct);
        }
    }

    private static string? ResolveSaveStemOnDisk(string dir, string requestedName)
    {
        var stem = requestedName.Trim();
        if (stem.EndsWith(".fm", StringComparison.OrdinalIgnoreCase))
            stem = stem[..^3];
        if (string.IsNullOrWhiteSpace(stem) || !Directory.Exists(dir))
            return null;

        var direct = Path.Combine(dir, stem + ".fm");
        if (File.Exists(direct))
            return Path.GetFileNameWithoutExtension(direct);

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.fm"))
            {
                var candidate = Path.GetFileNameWithoutExtension(file);
                if (candidate.Equals(stem, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
        }
        catch { }

        return null;
    }

    private static string? ResolveMostRecentSaveStemOnDisk(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return null;
            var latest = Directory.EnumerateFiles(dir, "*.fm")
                .Select(path => new FileInfo(path))
                .OrderByDescending(fi => fi.LastWriteTimeUtc)
                .FirstOrDefault();
            return latest is null ? null : Path.GetFileNameWithoutExtension(latest.Name);
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadLastSaveFileName(Record? lastSave)
    {
        if (lastSave is null) return null;
        try
        {
            if (lastSave.TryCast<DynamicReference>() is { } dyn)
            {
                var val = BindingAccess.TryGetDynamicProperty(dyn, "SelectedFileName");
                var text = BindingAccess.FormatTypedValue(val)?.Trim();
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
        }
        catch { }
        return null;
    }

    private static Record? TryBuildLoadRecordOnMainThread(string saveStem)
    {
        var bound = false;
        var lastSaveVal = BindingAccess.TryGetOrBindValue("app.LastSave", ref bound);
        var lastSave = lastSaveVal?.Get()?.TryCast<DynamicReference>() ?? lastSaveVal?.Get()?.TryCast<Record>();

        var overrideNames = new[]
        {
            "SelectedFileName",
            "SelectedFolderName",
            "SelectedFileType",
            "SelectedSaveMethod",
            "SelectedLoadScope"
        };
        var overrideIds = new HashSet<uint>();
        var idMap = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var name in overrideNames)
        {
            if (BindingAccess.TryGetIdentifierId(name) is { } id)
            {
                overrideIds.Add(id);
                idMap[name] = id;
            }
        }
        if (idMap.Count < overrideNames.Length)
            return null;

        var record = new DynamicReference();
        if (lastSave is not null)
        {
            try
            {
                foreach (var pair in lastSave)
                {
                    if (overrideIds.Contains(pair.Key)) continue;
                    var val = pair.Value;
                    if (val is null || val.IsNull) continue;
                    record.Add(pair.Key, TypedValue.CreateCopyFrom(val));
                }
            }
            catch { }
        }

        record.Add(idMap["SelectedFileName"], TypedValue.Create(saveStem));
        record.Add(idMap["SelectedFolderName"], TypedValue.Create(string.Empty));
        record.Add(idMap["SelectedFileType"], TypedValue.Create(".fm"));
        record.Add(idMap["SelectedSaveMethod"], TypedValue.Create(0));
        record.Add(idMap["SelectedLoadScope"], TypedValue.Create(0));
        return record;
    }

    // ==================== Search, Transfers, Contracts, Responsibilities & Board ====================

    internal static bool IsRecruitmentDatabaseOpenOnMainThread() =>
        FindButtonWithEvent("EventFmxFilterStoreFilter") is not null &&
        NativeUiTableHelper.AllElements().Any(element =>
            NativeUiTableHelper.IsShown(element) &&
            element.name == "playertable" &&
            !NativeUiTableHelper.HasAncestorNamed(element, "SquadScreen") &&
            element.TryCast<StreamedListView>() is not null);

    private static decimal? ReadSearchUpperValue(string? display)
    {
        if (string.IsNullOrWhiteSpace(display)) return null;
        var upper = display.Split(['-', '–', '—'], StringSplitOptions.TrimEntries)[^1];
        var match = Regex.Match(upper, @"^[\p{Sc}\s]*(?<amount>\d+(?:[.,]\d+)?)[\s]*(?<unit>[kKmMbB千万亿]?)[\p{Sc}\s]*$");
        if (!match.Success) return null;
        var amount = match.Groups["amount"].Value.Replace(',', '.');
        if (!decimal.TryParse(amount, System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
            return null;
        var unit = match.Groups["unit"].Value.ToLowerInvariant();
        if (unit.Length == 0 && display.Contains(',') && amount.Split('.')[^1].Length == 3)
            value *= 1000;
        return value * (unit switch
        {
            "k" or "千" => 1_000m,
            "万" => 10_000m,
            "m" => 1_000_000m,
            "亿" => 100_000_000m,
            "b" => 1_000_000_000m,
            _ => 1m
        });
    }

    private static StaffSearchSnapshot ReadSearchStaffOnMainThread(List<StaffSearchResultEntry> named, string? query,
        string? role, int limit, out bool newlyBound)
    {
        newlyBound = false;
        if (!NativeScreenNavigation.IsStaffSearchOpenOnMainThread())
            return new StaffSearchSnapshot { NavigationHint = "Navigate to 'staff' via navigate_to_screen first." };
        var club = GameStateReader.CaptureLightHeaderOnMainThread().Save.ClubName;
        var staff = GameStateReader.ReadStaff(ref newlyBound);
        var rows = staff.CandidateStaff.Concat(staff.CurrentStaff).Select(s => new StaffSearchResultEntry
        {
            StaffId = s.StaffId, Name = s.Name, WageText = s.WageText, Role = s.Role,
            Club = s.IsCurrentClubStaff ? club : string.Empty, Summary = s.Department
        });
        var result = StaffSearchRules.Results(rows.Concat(named), query, role, limit);
        newlyBound |= result.UnresolvedNames.Count > 0;
        return result;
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
        if (op is not ("accept" or "reject" or "stall" or "negotiate" or "withdraw"))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Failed,
                Message = $"Unsupported transfer offer operation '{op}'. Expected accept, reject, stall, negotiate, or withdraw."
            };
        }

        var requestedId = step.Parameters.GetValueOrDefault("offerId", string.Empty);
        var expectedPlayer = step.Parameters.GetValueOrDefault("expectedPlayer", string.Empty).Trim();
        // Transfer Activity offers use binding paths or ta:p<player>:r<row> / UI IDs. A bare numeric ID identifies inbox mail.
        if (long.TryParse(requestedId, out _) ||
            await MainThreadDispatcher.RunAsync(() => ReadTransferOfferInboxEntriesOnMainThread()
                .Any(offer => string.Equals(offer.InboxMessageId, requestedId, StringComparison.OrdinalIgnoreCase)), ct))
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Message = $"'{requestedId}' is a transfer inbox message. Call get_inbox(mode=message) with this ID and use respond_inbox_message for the exact confirmed action. The message may contain more than one bid."
            };

        int? targetPlayerIdx = null;
        int? targetRowIdx = null;
        if (TransferOfferRules.TryParseTransferActivityOfferId(requestedId, out var pIdx, out var rIdx))
        {
            targetPlayerIdx = pIdx;
            targetRowIdx = rIdx;
        }
        else if (requestedId.StartsWith("ui-offer-", StringComparison.OrdinalIgnoreCase) &&
                 int.TryParse(requestedId["ui-offer-".Length..], out var uiIdx) && uiIdx >= 0)
        {
            targetRowIdx = uiIdx;
        }

        // 1. Ensure Transfer Activity is open before selecting player / row.
        var onTransferPage = await MainThreadDispatcher.RunAsync(IsTransferActivityPageOpenOnMainThread, ct);
        if (!onTransferPage)
        {
            var openedBookmark = await MainThreadDispatcher.RunAsync(TryClickTransferActivityBookmarkOnMainThread, ct);
            if (!openedBookmark)
                await NativeScreenNavigation.NavigateAsync("transfers", null, ct);
            await Task.Delay(600, ct);
            onTransferPage = await MainThreadDispatcher.RunAsync(IsTransferActivityPageOpenOnMainThread, ct);
            if (!onTransferPage)
            {
                var isTransferBlocker = await MainThreadDispatcher.RunAsync(() =>
                    GameFlowRules.IsTransferOfferBlocker(
                        BindingAccess.TryReadString("continue.State"),
                        BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping")), ct);
                if (isTransferBlocker && await MainThreadDispatcher.RunAsync(NativeGameFlow.TryOpenTransferResponseOnMainThread, ct))
                {
                    await Task.Delay(750, ct);
                    onTransferPage = await MainThreadDispatcher.RunAsync(IsTransferActivityPageOpenOnMainThread, ct);
                }
            }
        }

        if (targetPlayerIdx.HasValue && !onTransferPage)
            return Fail("Could not open Transfer Activity to verify the indexed player's name.");

        // 2. If targeting a specific player on Transfer Activity, select their left-hand radio entry first.
        string? matchedPlayerName = null;
        if (onTransferPage && (!string.IsNullOrWhiteSpace(expectedPlayer) || targetPlayerIdx.HasValue))
        {
            var selection = await MainThreadDispatcher.RunAsync(() =>
                SelectTransferActivityPlayerOnMainThread(expectedPlayer, targetPlayerIdx), ct);
            if (!selection.Selected && targetPlayerIdx.HasValue)
                return new GameActionApplyResult
                {
                    ObservedStatus = VerificationStatus.Stale,
                    Message = $"Could not verify the player at {requestedId}. Refresh offers and supply the same row's full playerName as expected_player."
                };
            if (!selection.Selected && !string.IsNullOrWhiteSpace(expectedPlayer) && selection.AvailableCount > 0)
            {
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Failed,
                    Message = $"Could not find player '{expectedPlayer}' in Transfer Activity ({selection.AvailableCount} players visible). Call get_transfer_offers to refresh."
                };
            }
            if (selection.Selected)
                matchedPlayerName = selection.MatchedPlayerName;
        }

        // 3. Click the requested action on the targeted offer row, retrying briefly while FM27's
        //    virtualized right-hand table finishes binding and enabling the newly selected player's buttons.
        var ok = false;
        var maxAttempts = string.IsNullOrWhiteSpace(matchedPlayerName) ? 2 : 5;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            if (attempt > 0 || !string.IsNullOrWhiteSpace(matchedPlayerName))
                await Task.Delay(180, ct);
            var click = await MainThreadDispatcher.RunAsync(() => TryClickTransferOfferActionRowOnMainThread(op, targetRowIdx, targetPlayerIdx, expectedPlayer), ct);
            if (click == OfferClick.Stale)
                return new GameActionApplyResult
                {
                    ObservedStatus = VerificationStatus.Stale,
                    Message = $"The current offer row does not allow '{op}'. Refresh offers and check the player, club and actions."
                };
            ok = click == OfferClick.Clicked;
            if (!ok && !targetRowIdx.HasValue && op is not ("reject" or "withdraw"))
                ok = await MainThreadDispatcher.RunAsync(() => TryClickTransferOfferActionOnMainThread(op), ct);
            if (ok) break;
        }

        if (ok)
        {
            await Task.Delay(450, ct);
            var dialog = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct);
            if (dialog is { IsOpen: true })
            {
                var confirmStep = new ActionStep
                {
                    Kind = AssistantActionKind.RespondDialog,
                    Title = "Confirm transfer offer response dialog",
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["action"] = "primary" }
                };
                await NativeGameFlow.ExecuteRespondDialogAsync(confirmStep, ct);
                await Task.Delay(350, ct);
            }
        }

        var afterFlow = await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadGameFlowStateOnMainThread, ct);
        var playerSuffix = string.IsNullOrWhiteSpace(matchedPlayerName) ? string.Empty : $" for '{matchedPlayerName}'";
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok
                ? $"Transfer offer '{op}' submitted{playerSuffix}."
                : $"Could not invoke transfer offer response '{op}'{playerSuffix} on Transfer Activity (offerId='{requestedId}'). Call get_transfer_offers to inspect current rows and availableActions.",
            ReadbackAfter = $"{afterFlow.CurrentDate} ({afterFlow.ContinueState}, grouping={afterFlow.MustRespondGrouping ?? "none"})",
            FlowState = afterFlow
        };
    }

    private static bool TryClickTransferOfferActionOnMainThread(string op)
    {
        var eventName = op switch
        {
            "accept" => "EventFmxTransferCentreResponseAccept",
            "stall" => "EventFmxTransferCentreResponseStall",
            "reject" or "withdraw" => "EventFmxTransferCentreResponseCancelReject",
            "negotiate" => "EventFmxTransferCentreResponseNegotiate",
            _ => string.Empty
        };

        if (!string.IsNullOrEmpty(eventName) && ClickButtonWithEvent(eventName))
            return true;

        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                var label = NativeGameFlow.ReadButtonText(btn);
                if (string.Equals(ClassifyTransferOfferButton(ev, label), op, StringComparison.OrdinalIgnoreCase))
                {
                    btn.SimulateButtonClick(false);
                    return true;
                }
            }
        }
        catch { }

        return false;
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

    private sealed record LastContractProposal
    {
        public int Generation { get; init; } = GameStateReader.PullGen;
        public string Operation { get; init; } = string.Empty;
        public int? PlayerId { get; init; }
        public string? PlayerName { get; init; }
        public string? ProposalId { get; init; }
        public string? WageText { get; init; }
        public string? ContractLength { get; init; }
        public string? AgentComment { get; init; }
        public bool SubmittedToGame { get; init; }
        public bool Finalized { get; init; }
        public DateTimeOffset AtUtc { get; init; } = DateTimeOffset.UtcNow;
    }

    // Last contract action executed in this process. An offer that was submitted and is waiting for the
    // player's reply has no open panel, so element names alone cannot tell whether a negotiation is active.
    private static LastContractProposal? _lastContractProposal;

    private static void RecordContractProposal(
        ActionStep step,
        string op,
        bool submitted,
        bool? finalizedOverride = null,
        string? observedPlayerName = null,
        string? wageText = null,
        string? contractLength = null,
        string? agentComment = null)
    {
        var playerName = !string.IsNullOrWhiteSpace(observedPlayerName)
            ? observedPlayerName
            : step.Parameters.GetValueOrDefault("playerName");
        _lastContractProposal = new LastContractProposal
        {
            Operation = op,
            PlayerId = step.TargetPlayerId ?? (int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null),
            PlayerName = string.IsNullOrWhiteSpace(playerName) ? null : playerName,
            ProposalId = step.Parameters.GetValueOrDefault("proposalId"),
            WageText = string.IsNullOrWhiteSpace(wageText) ? null : wageText,
            ContractLength = string.IsNullOrWhiteSpace(contractLength) ? null : contractLength,
            AgentComment = string.IsNullOrWhiteSpace(agentComment) ? null : agentComment,
            SubmittedToGame = submitted,
            Finalized = finalizedOverride ?? (op == "walk_away"),
            AtUtc = DateTimeOffset.UtcNow
        };
    }

    private static string? FindPendingOfferMessageIdOnMainThread(string? player)
    {
        try
        {
            var inbox = NativeInboxAndTalk.ReadInboxListOnMainThread("must_respond", 50);
            var mustRespond = inbox.Messages.Where(m => m.MustRespond).ToList();
            if (!string.IsNullOrWhiteSpace(player))
            {
                var name = player.Trim();
                var byPlayer = mustRespond.FirstOrDefault(m => m.Subject.Contains(name, StringComparison.OrdinalIgnoreCase));
                return byPlayer?.MessageId;
            }

            var byTopic = mustRespond.FirstOrDefault(m =>
                m.Subject.Contains("报价", StringComparison.OrdinalIgnoreCase) ||
                m.Subject.Contains("合同", StringComparison.OrdinalIgnoreCase) ||
                m.Subject.Contains("offer", StringComparison.OrdinalIgnoreCase) ||
                m.Subject.Contains("contract", StringComparison.OrdinalIgnoreCase));
            return byTopic?.MessageId;
        }
        catch { }

        return null;
    }

    private static int? ReadContractPlayerId(HashSet<string> paths, string? reportName, ref bool bound)
    {
        if (paths.Count != 1 || string.IsNullOrWhiteSpace(reportName)) return null;
        if (BindingAccess.TryGetValue(paths.Single())?.Get()?.TryCast<PersonReference>() is not { } player)
            return null;

        // Only the current button supplies the client. Give each reference its own stable node
        // so a recycled panel cannot lose its bindings or return the previous player's fields.
        var reference = player.CombinedIndexAndType;
        var path = ContractNegotiationRules.ContractIdentityPath(GameStateReader.PullGen, reference);
        var pinned = BindingAccess.TryGetValue(path);
        if (pinned is null)
        {
            if (!BindingAccess.TrySetNode(path, TypedValue.Create(player))) return null;
            bound = true;
            pinned = BindingAccess.TryGetValue(path);
        }
        if (pinned?.Get()?.TryCast<PersonReference>()?.CombinedIndexAndType != reference) return null;

        var id = BindingAccess.TryReadOrBindString(path + ".UniqueId", ref bound);
        var name = BindingAccess.TryReadOrBindString(path + ".Name", ref bound);
        bound |= string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name);
        return ContractNegotiationRules.VerifiedPanelId(reportName, name, id);
    }

    private static bool IsPlayingTimeDropdown(SIDropdown dropdown) =>
        string.Equals(dropdown.SelectionValueBinding?.Path, "negotiation.AgreedPlayingTime", StringComparison.OrdinalIgnoreCase) &&
        NativeUiTableHelper.HasAncestorNamed(dropdown, "ContractNegotiationTool", 70);

    public static ContractNegotiationSnapshot ReadContractNegotiationOnMainThread(string? playerQuery) =>
        ReadContractNegotiationOnMainThread(playerQuery, out _);

    public static ContractNegotiationSnapshot ReadContractNegotiationOnMainThread(string? playerQuery, out bool bound)
    {
        bound = false;
        var playerPaths = new HashSet<string>(StringComparer.Ordinal);
        var actionButtons = new HashSet<IntPtr>();
        var termsVisible = false;
        var promisesVisible = false;
        var contractControlsVisible = false;
        var actions = new List<string>();
        var reports = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? rawAgentText = null;
        string? wageText = null;
        string? contractLength = null;
        string? playingTime = null;
        var clauses = new List<string>();
        var elements = NativeUiTableHelper.AllElements();
        // The immediate transfer fee also has cash steppers, but it is not a contract.
        if (NativeImmediateTransfer.Read(out _, out _) != null)
            return new ContractNegotiationSnapshot { Note = "Immediate transfer terms are open. Read get_game_flow_state." };
        if (ReadStaffPanel(elements, playerQuery) is { } staff) return staff;

        try
        {
            foreach (var el in elements)
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;

                if (el.name?.EndsWith("-promise", StringComparison.OrdinalIgnoreCase) ?? false) promisesVisible = true;
                else if (el.name?.EndsWith("-term", StringComparison.OrdinalIgnoreCase) ?? false) termsVisible = true;

                if (el.TryCast<SIButton>() is { } btn)
                {
                    var events = NativeGameFlow.DescribeButtonEvents(btn);
                    if (events.Contains("EventFmxResetTerms", StringComparison.OrdinalIgnoreCase) ||
                        events.Contains("EventFmxUseExistingContract", StringComparison.OrdinalIgnoreCase) ||
                        events.Contains("EventFmxDecrementCashValue", StringComparison.OrdinalIgnoreCase) ||
                        events.Contains("EventFmxIncrementCashValue", StringComparison.OrdinalIgnoreCase))
                    {
                        contractControlsVisible = true;
                        termsVisible = true;
                    }

                    if (el.name == "StandardButton" && el.enabledInHierarchy &&
                        events.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase) &&
                        NativeUiTableHelper.HasAncestorNamed(el, "ContractNegotiationTool", 70))
                    {
                        var label = NativeGameFlow.ReadButtonText(btn).Trim();
                        // Nested documents can expose the same button twice. Keep distinct buttons
                        // with identical labels so promise selection can reject ambiguous actions.
                        if (!string.IsNullOrWhiteSpace(label) && actionButtons.Add(btn.Pointer)) actions.Add(label);
                        if (ContractNegotiationRules.IsContractActionLabel(label) && btn.Events is { Count: > 0 } group)
                        {
                            foreach (var action in group.Events)
                            {
                                if (action == null) continue;
                                var key = action.SourceKey;
                                var path = ContractNegotiationRules.ContractPlayerPath(BindingAccess.Bindings?.GetPathDebug(ref key));
                                if (path != null) playerPaths.Add(path);
                            }
                        }
                    }
                    else if (el.name == "layout-tile-interaction-button")
                    {
                        var tileText = NativeGameFlow.ReadButtonText(btn).Trim();
                        if ((tileText.StartsWith("球员报告", StringComparison.OrdinalIgnoreCase) ||
                             tileText.StartsWith("Player Report", StringComparison.OrdinalIgnoreCase)) &&
                            ContractNegotiationRules.ExtractPlayerNameFromReportTile(tileText) is { Length: > 0 } reportName)
                        {
                            reports.Add(reportName);
                        }
                        else if (playingTime is null &&
                                 (tileText.StartsWith("出场时间", StringComparison.OrdinalIgnoreCase) ||
                                  tileText.StartsWith("Playing Time", StringComparison.OrdinalIgnoreCase)))
                        {
                            playingTime = tileText;
                        }
                    }
                    else if (el.name != "NewsItemButton" && el.name != "layout-tile-interaction-button")
                    {
                        var btnText = NativeGameFlow.ReadButtonText(btn).Trim();
                        if (rawAgentText is null && btnText.Length >= 8 &&
                            (btnText.Contains("经纪人", StringComparison.OrdinalIgnoreCase) ||
                             btnText.Contains("Agent", StringComparison.OrdinalIgnoreCase)) &&
                            !btnText.Contains("经纪人中介费", StringComparison.OrdinalIgnoreCase) &&
                            !btnText.Contains("Agent Fee", StringComparison.OrdinalIgnoreCase))
                        {
                            rawAgentText = btnText;
                        }
                        else if (wageText is null &&
                                 (btnText.Contains("/周", StringComparison.OrdinalIgnoreCase) ||
                                  btnText.Contains("p/w", StringComparison.OrdinalIgnoreCase) ||
                                  btnText.Contains("/w", StringComparison.OrdinalIgnoreCase)) &&
                                 btnText.Length <= 24 &&
                                 (btnText.Contains('€') || btnText.Contains('£') || btnText.Contains('$')))
                        {
                            wageText = btnText;
                        }
                    }
                }

                if (el.TryCast<SIDropdown>() is { } dd)
                {
                    var ddEvents = NativeGameFlow.DescribeDropdownEvents(dd);
                    if (ddEvents.Contains("EventFmxAddPreContractPromise", StringComparison.OrdinalIgnoreCase))
                    {
                        contractControlsVisible = true;
                        promisesVisible = true;
                    }
                    else if (ddEvents.Contains("EventFmxAddContractBonus", StringComparison.OrdinalIgnoreCase) ||
                             ddEvents.Contains("EventFmxAddContractClause", StringComparison.OrdinalIgnoreCase))
                    {
                        contractControlsVisible = true;
                        termsVisible = true;
                    }

                    if (el.name == "inputs-combobox-default-default")
                    {
                        var ddText = NativeGameFlow.ReadButtonText(dd).Trim();
                        if (contractLength is null &&
                            (ddText.Contains("年 (", StringComparison.OrdinalIgnoreCase) ||
                             ddText.Contains("year", StringComparison.OrdinalIgnoreCase)))
                        {
                            contractLength = ddText;
                        }
                        else if (IsPlayingTimeDropdown(dd))
                        {
                            playingTime = ddText;
                        }
                    }
                }
            }
        }
        catch { }

        var hasContractActionButton = actions.Any(ContractNegotiationRules.IsContractActionLabel);
        var panelVisible = termsVisible || promisesVisible || contractControlsVisible || hasContractActionButton;
        var agentComment = panelVisible ? ContractNegotiationRules.ExtractAgentComment(rawAgentText, actions) : null;

        var livePlayerName = reports.Count == 1 ? reports.Single() : null;
        var livePlayerId = panelVisible ? ReadContractPlayerId(playerPaths, livePlayerName, ref bound) : null;
        var effectiveLast = _lastContractProposal;
        if (effectiveLast is not null &&
            (!ContractNegotiationRules.CanReuseProposal(panelVisible, livePlayerName, effectiveLast.PlayerName,
                GameStateReader.PullGen, effectiveLast.Generation, livePlayerId, effectiveLast.PlayerId) ||
             !panelVisible && !ContractNegotiationRules.MatchesQuery(playerQuery, effectiveLast.PlayerId, effectiveLast.PlayerName)))
            effectiveLast = null;

        var effectivePlayerName = panelVisible ? livePlayerName ?? string.Empty : effectiveLast?.PlayerName ?? playerQuery ?? string.Empty;
        var playerMatches = !panelVisible || ContractNegotiationRules.MatchesQuery(playerQuery, livePlayerId, livePlayerName);
        var pendingMessageId = panelVisible && livePlayerName == null ? null : FindPendingOfferMessageIdOnMainThread(effectivePlayerName);

        var decision = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs
        {
            PanelVisible = panelVisible,
            TermsVisible = termsVisible,
            PromisesVisible = promisesVisible,
            PlayerMatches = playerMatches,
            HasRecentProposal = effectiveLast is not null,
            ProposalSubmittedToGame = effectiveLast?.SubmittedToGame ?? false,
            ProposalFinalized = effectiveLast?.Finalized ?? false,
            LastProposalId = effectiveLast?.ProposalId,
            PendingInboxMessageId = pendingMessageId,
            AvailableActions = panelVisible ? actions : null,
            AgentComment = agentComment
        });

        // An open modal dialog (e.g. 「开始合同协商？」 or 「停止谈判」) blocks the negotiation panel; say so.
        var dialogNote = ContractNegotiationDialogRules.FormatDialogBlockedNote(
            NativeGameFlow.ReadActiveDialogOnMainThread());

        var identityNote = panelVisible && livePlayerId == null
            ? "Cannot verify a unique player ID against the open report. Keep this panel open and re-read contract_negotiation without navigation."
            : null;
        string? note = dialogNote ?? identityNote;
        if (note is null)
        {
            if (decision.Stage == ContractNegotiationStage.Submitted && !panelVisible && effectiveLast is not null)
            {
                note = $"Offer for '{effectivePlayerName}' ({effectiveLast.WageText ?? "agreed wage"}, {effectiveLast.ContractLength ?? "agreed length"}) was finalized and submitted. " +
                       "FM27 renewals are asynchronous: advance 1-4 in-game days to receive the signing confirmation in inbox (profile contractExpiry/wage updates only after signing).";
            }
            else if (!decision.IsActive && !decision.PlayerMismatch)
            {
                note = "No open panel or matching last action. Only the most recent contract action in this process is tracked. Earlier offers may still be pending.";
            }
        }

        return new ContractNegotiationSnapshot
        {
            IsActive = decision.IsActive,
            Stage = decision.Stage.ToString(),
            PlayerId = panelVisible ? livePlayerId : effectiveLast?.PlayerId,
            PlayerName = effectivePlayerName,
            PlayingTime = panelVisible ? playingTime : null,
            WageText = (panelVisible ? wageText : null) ?? (!panelVisible ? effectiveLast?.WageText : null),
            ContractLength = (panelVisible ? contractLength : null) ?? (!panelVisible ? effectiveLast?.ContractLength : null),
            AvailableLengthYears = panelVisible && playerMatches && livePlayerId > 0 && dialogNote is null &&
                decision.Stage is ContractNegotiationStage.Terms or ContractNegotiationStage.ReadyToFinalize
                ? NativeFormAndPersonHelper.ReadAvailableLengthYears(elements) : [],
            AgentComment = agentComment ?? (!panelVisible ? effectiveLast?.AgentComment : null),
            Clauses = clauses,
            AvailableActions = panelVisible ? actions : new List<string>(),
            LastProposalId = decision.LastProposalId,
            LastProposalOperation = effectiveLast?.Operation,
            SubmittedToGame = decision.SubmittedToGame,
            PendingInboxMessageId = decision.PendingInboxMessageId,
            NextAction = dialogNote ?? identityNote ?? decision.NextAction,
            PlayerMismatch = decision.PlayerMismatch,
            Note = note
        };
    }

    private static PersonMenuResult SendPromiseActionOnMainThread(string expected)
    {
        var elements = NativeUiTableHelper.AllElements();
        if (elements.Where(el => el.name == "ContractNegotiationTool" && NativeUiTableHelper.IsShown(el))
            .Select(el => el.Pointer).Distinct().Count() != 1) return default;

        SIButton? target = null;
        foreach (var el in elements)
        {
            if (el.name != "StandardButton" || !el.enabledInHierarchy || !NativeUiTableHelper.IsShown(el) ||
                !NativeUiTableHelper.HasAncestorNamed(el, "ContractNegotiationTool", 70) ||
                el.TryCast<SIButton>() is not { } button ||
                !NativeGameFlow.DescribeButtonEvents(button).Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase) ||
                NativeGameFlow.ReadButtonText(button).Trim() != expected) continue;
            if (target != null && target.Pointer != button.Pointer) return default;
            target = button;
        }
        if (target == null) return default;

        // Never queue the same event after a native exception. The handler may have run.
        try { target.SimulateButtonClick(true); return new(true, expected); }
        catch { return new(false, expected) { InvocationFailed = true }; }
    }

    private static bool ClickContractActionButtonOnMainThread(ContractActionKind targetKind, out string? clickedLabel)
    {
        clickedLabel = null;
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn ||
                    !NativeUiTableHelper.HasAncestorNamed(el, "ContractNegotiationTool", 70)) continue;
                var label = NativeGameFlow.ReadButtonText(btn).Trim();
                if (string.IsNullOrEmpty(label)) continue;
                if (ContractNegotiationRules.ClassifyActionButton(label) != targetKind) continue;

                var events = NativeGameFlow.DescribeButtonEvents(btn);
                if (el.name == "StandardButton" || events.Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase) ||
                    events.Contains("EventFmx", StringComparison.OrdinalIgnoreCase))
                {
                    if (PressButton(btn))
                    {
                        clickedLabel = label;
                        return true;
                    }
                }
            }
        }
        catch { }
        return false;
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
            if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true }) return (false, "An unrelated dialog is open.");
            var matches = items.Where(x => x.FullLabel.Contains(category, StringComparison.OrdinalIgnoreCase) &&
                x.FullLabel.Contains(request, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length > 1) return (false, "Ambiguous board request. Provide a unique category and request.");
            var hit = matches.SingleOrDefault();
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
                return $"Review the dialog via get_game_flow_state and respond_dialog ({msg}).";
            }
            var conv = NativeInboxAndTalk.ReadActiveConversationOnMainThread();
            if (conv.IsActive)
                return $"Board conversation opened ({conv.Options.Count} reply options; call get_active_conversation/respond_conversation).";
            return "Board request submitted.";
        }, ct);

        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.Unverified,
            Message = $"Sent board request '{matchedLabel}'. {responseSummary}",
            ReadbackAfter = responseSummary
        };
    }

    internal static SIDropdown? FindMakeBoardRequestDropdownOnMainThread()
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

    private static bool ClickButtonWithEvent(string eventSubstring) =>
        FindButtonWithEvent(eventSubstring) is { } button && PressButton(button);

    private static SIButton? FindButtonWithEvent(string eventSubstring)
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                if (NativeGameFlow.DescribeButtonEvents(btn).Contains(eventSubstring, StringComparison.OrdinalIgnoreCase))
                    return btn;
            }
        }
        catch { }
        return null;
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

    private static bool ClickButtonWithLabel(params string[] labels)
    {
        try
        {
            SIButton? substringMatch = null;
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var text = NativeGameFlow.ReadButtonText(btn).Trim();
                if (string.IsNullOrEmpty(text)) continue;
                if (labels.Any(label => text.Equals(label, StringComparison.OrdinalIgnoreCase)))
                    return PressButton(btn);
                if (substringMatch is null && labels.Any(label => text.Contains(label, StringComparison.OrdinalIgnoreCase)))
                    substringMatch = btn;
            }
            if (substringMatch is not null) return PressButton(substringMatch);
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

                object? mapCtx = null;
                for (var i = 0; i < selEvents.Count; i++)
                {
                    var context = selEvents[i];
                    var typeName = context?.GetIl2CppType().FullName;
                    if (typeName is not ("FMMenuOptionQuantiseAndMapEventContext" or
                        "FM.UI.FMMenuOptionQuantiseAndMapEventContext")) continue;
                    mapCtx = NativeUiTableHelper.WrapIl2Cpp(context!.Pointer, typeName);
                    if (mapCtx is not null) break;
                }
                if (mapCtx is null) continue;
                // Steam moved this event into FM.UI. Resolve the wrapper from the mounted event
                // so the same plugin binary can dispatch menu actions on either build.
                var shape = mapCtx.GetType();
                var idColumn = shape.GetProperty("m_menuOptionIDColumn")?.GetValue(mapCtx) as string;
                if (string.IsNullOrEmpty(idColumn)) continue;
                var table = shape.GetProperty("m_loadedDataCollection")?.GetValue(mapCtx) as DataCollection;
                if (table is null && shape.GetProperty("m_dataCollection")?.GetValue(mapCtx)
                    is UnityEngine.AddressableAssets.AssetReferenceT<DataCollection> reference)
                    table = LoadMenuTable(reference.AssetGUID);
                if (table is null) continue;

                int? rowKey = null;
                var keyColumn = table.KeyColumn?.Name;
                for (var row = 0; row < table.Rows && rowKey is null; row++)
                {
                    try
                    {
                        var cellStr = BindingAccess.FormatTypedValue(table.Get(idColumn, row));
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
