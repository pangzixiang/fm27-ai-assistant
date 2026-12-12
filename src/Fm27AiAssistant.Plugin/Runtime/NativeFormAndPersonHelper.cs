using FM.UI;
using FM.UI.Widgets;
using SI.Bindable;
using SI.Core;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Real FM27 27.1.1 native form input (BindableTextEditBox, FMCombobox LongField),
/// person profile opening (EmbeddedDataClickedEvent), and language-independent ActionID context menu invocation.
/// </summary>
internal static class NativeFormAndPersonHelper
{
    public static bool SetBindableTextBoxOnMainThread(string? elementName, string text, bool submit = false)
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (!string.IsNullOrWhiteSpace(elementName) &&
                    !string.Equals(el.name, elementName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (el.TryCast<BindableTextEditBox>() is { m_textField: not null } box)
                {
                    box.m_textField.value = text;
                    if (submit && box.OnSubmitEvents is { Count: > 0 } evs && BindingAccess.UiEvents is { } q)
                        q.QueueEvents(evs);
                    return true;
                }
            }

            // Fallback: any visible BindableTextEditBox if exact name not found
            if (!string.IsNullOrWhiteSpace(elementName))
                return SetBindableTextBoxOnMainThread(null, text, submit);
        }
        catch { }
        return false;
    }

    public static bool SetComboboxLongOnMainThread(FMCombobox box, long value)
    {
        try
        {
            var field = box.m_numericInput;
            if (field is null) return false;

            var into = FocusEventBase<FocusInEvent>.GetPooled(
                field.Cast<IEventHandler>(), null, FocusChangeDirection.unspecified, box.focusController, false);
            box.OnGainFocusInput(into.Cast<FocusInEvent>());

            field.value = value;

            var away = FocusEventBase<FocusOutEvent>.GetPooled(
                field.Cast<IEventHandler>(), null, FocusChangeDirection.unspecified, box.focusController, false);
            box.OnLostFocusInput(away.Cast<FocusOutEvent>());
            return true;
        }
        catch { return false; }
    }

    public static bool SetFirstVisibleComboboxLongOnMainThread(long value, string? rowKeyword = null) =>
        string.IsNullOrWhiteSpace(rowKeyword)
            ? SetVisibleComboboxLongByKeywordsOnMainThread(value)
            : SetVisibleComboboxLongByKeywordsOnMainThread(value, rowKeyword);

    public static bool SetVisibleComboboxLongByKeywordsOnMainThread(long value, params string[] rowKeywords)
    {
        try
        {
            FMCombobox? fallback = null;
            var hasKeywords = rowKeywords is { Length: > 0 } && rowKeywords.Any(k => !string.IsNullOrWhiteSpace(k));
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<FMCombobox>() is not { m_numericInput: not null } box) continue;
                fallback ??= box;
                if (hasKeywords && !MatchesAncestorOrName(el, rowKeywords))
                    continue;
                return SetComboboxLongOnMainThread(box, value);
            }
            if (fallback is not null)
                return SetComboboxLongOnMainThread(fallback, value);
        }
        catch { }
        return false;
    }

    public static bool TrySelectVisibleDropdownChoiceOnMainThread(
        string[] rowKeywords,
        Func<IReadOnlyList<string>, int> matchChoice,
        out string? selectedLabel,
        out List<string> availableChoices)
    {
        selectedLabel = null;
        availableChoices = new List<string>();
        try
        {
            var hasKeywords = rowKeywords is { Length: > 0 } && rowKeywords.Any(k => !string.IsNullOrWhiteSpace(k));
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIDropdown>() is not { m_choices: { Count: > 0 } choices } dd) continue;

                var labels = new List<string>(choices.Count);
                for (var i = 0; i < choices.Count; i++)
                    labels.Add(GameActionExecutor.ExtractChoiceText(choices[i]).Trim());

                if (hasKeywords && !MatchesAncestorOrName(el, rowKeywords))
                {
                    // Also allow matching when the choice labels themselves match the selector
                    // (e.g. "1 年 (2029年6月 - 2030年6月)" on contract length dropdowns).
                    if (matchChoice(labels) < 0)
                        continue;
                }

                availableChoices = labels;
                var idx = matchChoice(labels);
                if (idx < 0 || idx >= choices.Count) continue;

                dd.OnSelectionChangedInternal(idx);
                if (dd.SelectionEvents is { Count: > 0 } events)
                    BindingAccess.UiEvents?.QueueEvents(events);
                selectedLabel = labels[idx];
                return true;
            }
        }
        catch { }
        return false;
    }

    internal static FMCombobox? WageControl()
    {
        var matches = NativeUiTableHelper.AllElements().Where(el => NativeUiTableHelper.IsShown(el) && el.enabledInHierarchy &&
            el.TryCast<FMCombobox>() is { m_numericInput: not null } &&
            MatchesAncestorOrName(el, ["工资", "薪资", "Basic Wage", "Wage"])).Take(2).ToList();
        return matches.Count == 1 ? matches[0].TryCast<FMCombobox>() : null;
    }

    internal static bool ContractLengthSelected(int years)
    {
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(element) || !element.enabledInHierarchy ||
                element.TryCast<SIDropdown>() is not { m_choices: { Count: > 0 } choices } dd ||
                dd.SelectedIndex < 0 || dd.SelectedIndex >= choices.Count ||
                !MatchesAncestorOrName(element, ["合同长度", "Contract Length", "长度"])) continue;
            var choice = GameActionExecutor.ExtractChoiceText(choices[dd.SelectedIndex]).Trim();
            if (Fm27AiAssistant.Core.Domain.ContractNegotiationRules.MatchContractLengthChoiceIndex([choice], years) == 0)
                return true;
        }
        return false;
    }

    private static bool MatchesAncestorOrName(VisualElement el, string[] keywords)
    {
        var name = el.name ?? string.Empty;
        if (keywords.Any(k => !string.IsNullOrWhiteSpace(k) && name.Contains(k, StringComparison.OrdinalIgnoreCase)))
            return true;

        VisualElement? cur = el.parent;
        for (var depth = 0; depth < 4 && cur is not null; depth++, cur = cur.parent)
        {
            var text = NativeGameFlow.ReadButtonText(cur);
            if (!string.IsNullOrWhiteSpace(text) &&
                keywords.Any(k => !string.IsNullOrWhiteSpace(k) && text.Contains(k, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    public static async Task<bool> OpenPersonProfileAsync(int? personId, string? personName, CancellationToken ct)
    {
        if (!personId.HasValue && string.IsNullOrWhiteSpace(personName))
            return false;

        var sent = await MainThreadDispatcher.RunAsync(() => TryOpenPersonProfileOnMainThread(personId, personName), ct);
        if (!sent) return false;
        await Task.Delay(700, ct);
        return true;
    }

    internal static async Task<bool> WaitForPlayerProfileAsync(string name, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 16; attempt++)
        {
            if (await MainThreadDispatcher.RunAsync(() => NativeUiTableHelper.AllElements().Any(element =>
                element.name == "PlayerName" && NativeUiTableHelper.IsShown(element) &&
                string.Equals(NativeUiTableHelper.ReadPlainText(element.TryCast<TextElement>()), name, StringComparison.OrdinalIgnoreCase)), ct))
                return true;
            await Task.Delay(250, ct);
        }
        return false;
    }

    private static bool TryOpenPersonProfileOnMainThread(int? personId, string? personName)
    {
        try
        {
            if (BindingAccess.Events is null) return false;
            if (personId is { } id)
            {
                var bound = false;
                if (GameStateReader.VerifiedSquadPersonPath(id, ref bound) is { } verified &&
                    BindingAccess.TryGetValue(verified) is { } personValue &&
                    personValue.Get()?.TryCast<PersonReference>() is not null)
                {
                    BindingAccess.Events.SendEvent(new EmbeddedDataClickedEvent { Record = EmbeddedDataClickedEvent.PackValueInRecordForEvent(personValue) });
                    return true;
                }
                // Rows pinned by search_players (verified search rows and recruitment table rows) open the same way,
                // so free agents and other external players can be opened without a squad row.
                if (PinnedCandidateLookup.TryOpenPinnedProfileOnMainThread(id)) return true;
            }
            if (!string.IsNullOrWhiteSpace(personName))
            {
                // Already on this player's profile page.
                if (IsPlayerProfileOpenOnMainThread(personName)) return true;
                var squadBound = false;
                if (GameStateReader.FindVerifiedSquadPersonByName(personName, ref squadBound) is { } squadMatch &&
                    BindingAccess.TryGetValue(squadMatch.Path) is { } squadVal &&
                    squadVal.Get()?.TryCast<PersonReference>() is not null)
                {
                    BindingAccess.Events.SendEvent(new EmbeddedDataClickedEvent { Record = EmbeddedDataClickedEvent.PackValueInRecordForEvent(squadVal) });
                    return true;
                }
            }
            var idStr = personId?.ToString();
            if (idStr is not null && TrySendProfileFromTreeOnMainThread(idStr, null)) return true;
            // Name fallback: an ID that is not bound anywhere still opens when the name is on screen.
            return !string.IsNullOrWhiteSpace(personName) && TrySendProfileFromTreeOnMainThread(null, personName);
        }
        catch { }
        return false;
    }

    private static bool IsPlayerProfileOpenOnMainThread(string name) =>
        NativeUiTableHelper.AllElements().Any(element =>
            element.name == "PlayerName" && NativeUiTableHelper.IsShown(element) &&
            NativeUiTableHelper.ReadPlainText(element.TryCast<TextElement>()) is { } shown &&
            (shown.Equals(name, StringComparison.OrdinalIgnoreCase) ||
             shown.Contains(name, StringComparison.OrdinalIgnoreCase)));

    private static bool TrySendProfileFromTreeOnMainThread(string? idStr, string? personName)
    {
        try
        {
            if (BindingAccess.Events is null) return false;
            foreach (var (path, node) in BindingAccess.WalkTree(60000))
            {
                if (!path.EndsWith(".UniqueId", StringComparison.Ordinal) &&
                    !path.EndsWith(".Name", StringComparison.Ordinal))
                    continue;

                var isMatch = false;
                string? personPath = null;
                if (idStr is not null && path.EndsWith(".UniqueId", StringComparison.Ordinal))
                {
                    var val = BindingAccess.TryReadString(path);
                    if (string.Equals(val, idStr, StringComparison.Ordinal))
                    {
                        isMatch = true;
                        personPath = path[..^".UniqueId".Length];
                    }
                }
                else if (idStr is null && !string.IsNullOrWhiteSpace(personName) && path.EndsWith(".Name", StringComparison.Ordinal))
                {
                    var val = BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty);
                    if (val.Equals(personName, StringComparison.OrdinalIgnoreCase) ||
                        val.Contains(personName, StringComparison.OrdinalIgnoreCase))
                    {
                        isMatch = true;
                        personPath = path[..^".Name".Length];
                    }
                }

                if (!isMatch || string.IsNullOrWhiteSpace(personPath)) continue;
                var personVal = BindingAccess.TryGetValue(personPath);
                if (personVal is null || personVal.Get()?.TryCast<PersonReference>() is null) continue;

                var packed = EmbeddedDataClickedEvent.PackValueInRecordForEvent(personVal);
                BindingAccess.Events.SendEvent(new EmbeddedDataClickedEvent { Record = packed });
                return true;
            }
        }
        catch { }
        return false;
    }

    public static async Task<(bool Ok, string MatchedEntry)> InvokePersonContextActionAsync(
        string[] candidateActionIds,
        string[] fallbackKeywords,
        CancellationToken ct,
        bool confirmDialogAfter = false,
        Func<NativeMenuEntry, bool>? matchEntry = null,
        int? personId = null,
        bool verifiedShortcut = false,
        bool readSelectedOnly = false, bool readEnabledOnly = false)
    {
        var menuCount = 1;
        if (personId is { } targetPersonId)
        {
            for (var attempt = 0; attempt < 12; attempt++)
            {
                menuCount = await MainThreadDispatcher.RunAsync(() =>
                    NativeContextMenuHelper.FindPersonMenusOnMainThread(targetPersonId).Count, ct);
                if (menuCount > 0) break;
                await Task.Delay(250, ct);
            }
            if (menuCount == 0)
                return (false, "No context menu was bound to the requested record.");
        }

        string? lastDiagnostic = null;
        string? disabledDiagnostic = null;
        var maxMenus = Math.Min(menuCount, 6);
        for (var menuIndex = 0; menuIndex < maxMenus; menuIndex++)
        {
            var idx = menuIndex;
            var opened = await MainThreadDispatcher.RunAsync(() =>
            {
                NativeContextMenuHelper.CloseMenu();
                PluginContextMenuBindings? menu;
                if (personId is { } id)
                {
                    var menus = NativeContextMenuHelper.FindPersonMenusOnMainThread(id);
                    menu = idx < menus.Count ? menus[idx] : null;
                }
                else
                {
                    menu = NativeContextMenuHelper.FindActionsMenu("ActionsDropdown") ??
                           NativeContextMenuHelper.FindActionsMenu("FrameActions") ??
                           NativeContextMenuHelper.FindActionsMenu("ActionsBar") ??
                           FindAnyVisibleContextMenu();
                }
                return menu is not null && NativeContextMenuHelper.TryOpenMenu(menu, verifiedRecord: personId.HasValue && !verifiedShortcut);
            }, ct);
            if (!opened)
            {
                if (!personId.HasValue) return (false, "No context menu was bound to the requested record.");
                continue;
            }

            await Task.Delay(350, ct);
            if (personId.HasValue)
            {
                for (var attempt = 0; attempt < 12; attempt++)
                {
                    if (await MainThreadDispatcher.RunAsync(() => NativeContextMenuHelper.ReadOpenMenuEntries()
                            .Any(entry => !entry.IsFolder && entry.Enabled && (matchEntry?.Invoke(entry) ?? true)), ct))
                        break;
                    await Task.Delay(200, ct);
                }
            }

            var (ok, matched, disabledMsg) = await MainThreadDispatcher.RunAsync(() =>
            {
                var entries = NativeContextMenuHelper.ReadOpenMenuEntries();
                var hit = FindMatchingMenuEntry(entries, candidateActionIds, fallbackKeywords, matchEntry, enabledOnly: true);
                if (readEnabledOnly)
                {
                    NativeContextMenuHelper.CloseMenu();
                    return (hit != null, hit?.Path ?? "not found", (string?)null);
                }
                if (readSelectedOnly)
                {
                    var entry = hit ?? FindMatchingMenuEntry(entries, candidateActionIds, fallbackKeywords, matchEntry, enabledOnly: false);
                    var selected = entry is not null && (entry.RawEntry.Flags & SI.UI.MenuDescription.EntryFlags.Selected) != 0;
                    NativeContextMenuHelper.CloseMenu();
                    return (selected, $"Menu selection: {entry?.Path}, selected={selected}", (string?)null);
                }
                if (hit is not null)
                {
                    var invoked = NativeContextMenuHelper.TryInvokeEntry(hit.RawEntry, closeAfter: true);
                    return (invoked, $"{hit.Path} [{hit.Action}]", (string?)null);
                }

                var disabledHit = FindMatchingMenuEntry(entries, candidateActionIds, fallbackKeywords, matchEntry, enabledOnly: false);
                NativeContextMenuHelper.CloseMenu();

                string? dMsg = null;
                if (disabledHit is not null)
                {
                    dMsg = $"Matching action '{disabledHit.Path} [{disabledHit.Action}]' is DISABLED in FM27's menu (the player may already have an active/delegated contract offer, a recent refusal cooldown, or a club restriction).";
                }

                if (personId.HasValue && entries.Any(e => !e.IsFolder && e.Enabled && e.Action == "PlayerCancelFutureTransfer"))
                    dMsg = (dMsg is null ? "" : dMsg + " ") +
                        "FM27 shows an agreed future transfer for this player. Check the transfer page for the destination and move date.";

                var enabledItems = entries.Where(e => !e.IsFolder && e.Enabled).ToList();
                var unique = new List<string>();
                var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var actionCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                // Surface contract actions first and cap repetitive status/reserves actions so contract items are never drowned out.
                foreach (var e in enabledItems.OrderByDescending(DiagnosticPriority))
                {
                    var key = $"{e.Action}|{e.Shown}";
                    if (!seenKeys.Add(key)) continue;
                    var isBulkAction = e.Action.Equals("PersonSetPlayersTransferStatus", StringComparison.OrdinalIgnoreCase) ||
                                       e.Action.Equals("PersonMakePlayersAvailableForReserves", StringComparison.OrdinalIgnoreCase);
                    if (isBulkAction)
                    {
                        actionCounts.TryGetValue(e.Action, out var c);
                        if (c >= 2) continue;
                        actionCounts[e.Action] = c + 1;
                    }
                    unique.Add($"{e.Path}({e.Action})");
                    if (unique.Count >= 18) break;
                }
                var disabledSummary = entries
                    .Where(e => !e.IsFolder && !e.Enabled && DiagnosticPriority(e) >= 2)
                    .Select(e => $"[DISABLED]{e.Path}({e.Action})")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(6)
                    .ToList();
                var sample = string.Join(", ", unique);
                if (disabledSummary.Count > 0)
                    sample = string.IsNullOrEmpty(sample)
                        ? string.Join(", ", disabledSummary)
                        : $"{sample}; Disabled: {string.Join(", ", disabledSummary)}";

                return (false, string.IsNullOrEmpty(sample)
                    ? "FM27 returned no enabled entries in the menu."
                    : $"Action not found in menu. Available: {sample}", dMsg);
            }, ct);

            if (ok)
            {
                if (confirmDialogAfter)
                {
                    await Task.Delay(450, ct);
                    await MainThreadDispatcher.RunAsync(() =>
                    {
                        if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
                            FMDialogHandler.Instance?.PressPrimaryButton(null);
                    }, ct);
                }
                return (true, matched);
            }

            if (disabledMsg is not null) disabledDiagnostic ??= disabledMsg;
            if (!string.IsNullOrWhiteSpace(matched) &&
                (lastDiagnostic is null || lastDiagnostic == "FM27 returned no enabled entries in the menu."))
                lastDiagnostic = matched;
        }

        return (false, disabledDiagnostic ?? lastDiagnostic ?? "FM27 returned no enabled entries in the menu.");
    }

    private static NativeMenuEntry? FindMatchingMenuEntry(
        List<NativeMenuEntry> entries,
        string[] candidateActionIds,
        string[] fallbackKeywords,
        Func<NativeMenuEntry, bool>? matchEntry,
        bool enabledOnly)
    {
        bool Eligible(NativeMenuEntry e) => !e.IsFolder && (enabledOnly ? e.Enabled : !e.Enabled);

        if (matchEntry is not null)
        {
            var custom = entries.FirstOrDefault(e => Eligible(e) && matchEntry(e));
            if (custom is not null) return custom;
        }

        foreach (var actionId in candidateActionIds)
        {
            var byId = entries.FirstOrDefault(e =>
                Eligible(e) &&
                (e.Action.Equals(actionId, StringComparison.OrdinalIgnoreCase) ||
                 e.Action.Contains(actionId, StringComparison.OrdinalIgnoreCase)));
            if (byId is not null) return byId;
        }

        foreach (var kw in fallbackKeywords)
        {
            var byKw = entries.FirstOrDefault(e =>
                Eligible(e) &&
                (e.Shown.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                 e.Path.Contains(kw, StringComparison.OrdinalIgnoreCase)));
            if (byKw is not null) return byKw;
        }

        return null;
    }

    private static int DiagnosticPriority(NativeMenuEntry e)
    {
        if (e.Action.Contains("Contract", StringComparison.OrdinalIgnoreCase) ||
            e.Action.Contains("Offer", StringComparison.OrdinalIgnoreCase) ||
            e.Action.Contains("Approach", StringComparison.OrdinalIgnoreCase) ||
            e.Path.Contains("合同", StringComparison.OrdinalIgnoreCase) ||
            e.Path.Contains("续约", StringComparison.OrdinalIgnoreCase))
            return 3;
        if (e.Action.Equals("PersonSetPlayersTransferStatus", StringComparison.OrdinalIgnoreCase) ||
            e.Action.Equals("PersonMakePlayersAvailableForReserves", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (e.Action.Contains("Transfer", StringComparison.OrdinalIgnoreCase) ||
            e.Path.Contains("转会", StringComparison.OrdinalIgnoreCase))
            return 2;
        return 1;
    }

    private static PluginContextMenuBindings? FindAnyVisibleContextMenu()
    {
        foreach (var el in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(el)) continue;
            if (el.TryCast<PluginContextMenuBindings>() is { m_manipulator: not null } menu)
                return menu;
        }
        return null;
    }
}
