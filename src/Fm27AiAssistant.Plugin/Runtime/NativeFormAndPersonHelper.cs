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

    public static bool SetFirstVisibleComboboxLongOnMainThread(long value, string? rowKeyword = null)
    {
        try
        {
            FMCombobox? fallback = null;
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<FMCombobox>() is not { m_numericInput: not null } box) continue;
                fallback ??= box;
                if (!string.IsNullOrWhiteSpace(rowKeyword))
                {
                    var ancestorText = el.parent?.parent is not null ? NativeGameFlow.ReadButtonText(el.parent.parent) : string.Empty;
                    if (!ancestorText.Contains(rowKeyword, StringComparison.OrdinalIgnoreCase) &&
                        !(el.name?.Contains(rowKeyword, StringComparison.OrdinalIgnoreCase) ?? false))
                        continue;
                }
                return SetComboboxLongOnMainThread(box, value);
            }
            if (fallback is not null)
                return SetComboboxLongOnMainThread(fallback, value);
        }
        catch { }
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
            var idStr = personId?.ToString();
            if (idStr is not null && TrySendProfileFromTreeOnMainThread(idStr, null)) return true;
            // Name fallback: an ID that is not bound anywhere still opens when the name is on screen.
            return !string.IsNullOrWhiteSpace(personName) && TrySendProfileFromTreeOnMainThread(null, personName);
        }
        catch { }
        return false;
    }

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
        bool verifiedShortcut = false)
    {
        var opened = false;
        var attempts = personId.HasValue ? 12 : 1;
        for (var attempt = 0; attempt < attempts && !opened; attempt++)
        {
            opened = await MainThreadDispatcher.RunAsync(() =>
            {
                NativeContextMenuHelper.CloseMenu();
                var menu = personId is { } id
                    ? NativeContextMenuHelper.FindPersonMenuOnMainThread(id)
                    : NativeContextMenuHelper.FindActionsMenu("ActionsDropdown") ??
                      NativeContextMenuHelper.FindActionsMenu("FrameActions") ??
                      NativeContextMenuHelper.FindActionsMenu("ActionsBar") ??
                      FindAnyVisibleContextMenu();
                return menu is not null && NativeContextMenuHelper.TryOpenMenu(menu, verifiedRecord: personId.HasValue && !verifiedShortcut);
            }, ct);
            if (!opened) await Task.Delay(250, ct);
        }

        if (!opened) return (false, "No context menu was bound to the requested record.");
        await Task.Delay(350, ct);
        if (personId.HasValue)
        {
            for (var attempt = 0; attempt < 16; attempt++)
            {
                if (await MainThreadDispatcher.RunAsync(() => NativeContextMenuHelper.ReadOpenMenuEntries()
                        .Any(entry => !entry.IsFolder && entry.Enabled && (matchEntry?.Invoke(entry) ?? true)), ct))
                    break;
                await Task.Delay(200, ct);
            }
        }

        var (ok, matched) = await MainThreadDispatcher.RunAsync(() =>
        {
            var entries = NativeContextMenuHelper.ReadOpenMenuEntries();
            NativeMenuEntry? hit = null;

            if (matchEntry is not null)
                hit = entries.FirstOrDefault(e => !e.IsFolder && e.Enabled && matchEntry(e));

            // Exact/substring match on language-independent FM.GamePlugin.ActionID
            foreach (var actionId in candidateActionIds)
            {
                hit = entries.FirstOrDefault(e =>
                    !e.IsFolder && e.Enabled &&
                    (e.Action.Equals(actionId, StringComparison.OrdinalIgnoreCase) ||
                     e.Action.Contains(actionId, StringComparison.OrdinalIgnoreCase)));
                if (hit is not null) break;
            }

            // 2. Fallback match on localized menu label/path
            if (hit is null)
            {
                foreach (var kw in fallbackKeywords)
                {
                    hit = entries.FirstOrDefault(e =>
                        !e.IsFolder && e.Enabled &&
                        (e.Shown.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                         e.Path.Contains(kw, StringComparison.OrdinalIgnoreCase)));
                    if (hit is not null) break;
                }
            }

            if (hit is null)
            {
                NativeContextMenuHelper.CloseMenu();
                var sample = string.Join(", ", entries.Where(e => !e.IsFolder && e.Enabled).Take(12).Select(e => $"{e.Shown}({e.Action})"));
                return (false, string.IsNullOrEmpty(sample)
                    ? "FM27 returned no enabled entries in the menu."
                    : $"Action not found in menu. Available: {sample}");
            }

            var invoked = NativeContextMenuHelper.TryInvokeEntry(hit.RawEntry, closeAfter: true);
            return (invoked, $"{hit.Path} [{hit.Action}]");
        }, ct);

        if (ok && confirmDialogAfter)
        {
            await Task.Delay(450, ct);
            await MainThreadDispatcher.RunAsync(() =>
            {
                if (NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
                    FMDialogHandler.Instance?.PressPrimaryButton(null);
            }, ct);
        }

        return (ok, matched);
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
