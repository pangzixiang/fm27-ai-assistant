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

    private static bool TryOpenPersonProfileOnMainThread(int? personId, string? personName)
    {
        try
        {
            if (BindingAccess.Events is null) return false;
            var idStr = personId?.ToString();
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
                else if (!string.IsNullOrWhiteSpace(personName) && path.EndsWith(".Name", StringComparison.Ordinal))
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
        bool confirmDialogAfter = false)
    {
        var opened = await MainThreadDispatcher.RunAsync(() =>
        {
            NativeContextMenuHelper.CloseMenu();
            PluginContextMenuBindings? menu =
                NativeContextMenuHelper.FindActionsMenu("ActionsDropdown") ??
                NativeContextMenuHelper.FindActionsMenu("FrameActions") ??
                NativeContextMenuHelper.FindActionsMenu("ActionsBar") ??
                FindAnyVisibleContextMenu();
            return menu is not null && NativeContextMenuHelper.TryOpenMenu(menu);
        }, ct);

        if (!opened) return (false, "No context menu control found on current screen.");
        await Task.Delay(350, ct);

        var (ok, matched) = await MainThreadDispatcher.RunAsync(() =>
        {
            var entries = NativeContextMenuHelper.ReadOpenMenuEntries();
            NativeMenuEntry? hit = null;

            // 1. Exact/substring match on language-independent FM.GamePlugin.ActionID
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
                return (false, $"Action not found in menu. Available: {sample}");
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
