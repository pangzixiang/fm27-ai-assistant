using FM.UI;
using FM.UI.Widgets;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeIgeController
{
    // The second window has no dialog-title and is invisible to DialogManager.
    // Track only the picker we opened and the actual editor and player it belongs to.
    private sealed record Move(int PlayerId, string Club, IntPtr Panel, IntPtr Picker, bool Terms = false, bool Answered = false);
    private static Move? _move;
    internal const string MoveTerms = "IGE · Transfer terms";

    // FM separates finding a destination from confirming the move. Never send
    // confirmation automatically, or assume that a sole partial match is correct.
    private static async Task<GameActionApplyResult> StageMoveAsync(int playerId, string club, CancellationToken ct)
    {
        var opened = await MainThreadDispatcher.RunAsync(() =>
        {
            if (club.Length == 0 || ReadIgePlayerIdOnMainThread() != playerId ||
                NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true } ||
                FindIgePanelRootOnMainThread() is not { } panel ||
                NativeUiTableHelper.FindDescendantNamed(panel, "MoveToOtherTeamButton", 55) is not { } action)
                return false;
            _move = null;
            return NativeUiTableHelper.ClickButton(FindEnabledIgeActionButton(action));
        }, ct);
        if (!opened) return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = "Transfer action unavailable. No move sent." };

        var picker = IntPtr.Zero;
        for (var i = 0; i < 10 && picker == IntPtr.Zero; i++)
        {
            await Task.Delay(200, ct);
            picker = await MainThreadDispatcher.RunAsync(() =>
            {
                if (Picker() is not { } p || !string.IsNullOrWhiteSpace(p.Search.value)) return IntPtr.Zero;
                if (FindIgePanelRootOnMainThread() is not { } panel || ReadIgePlayerIdOnMainThread() != playerId) return IntPtr.Zero;
                p.Search.value = club;
                _move = new Move(playerId, club, panel.Pointer, p.Root.Pointer);
                return p.Root.Pointer;
            }, ct);
        }

        var ready = false;
        for (var i = 0; i < 10 && picker != IntPtr.Zero; i++)
        {
            await Task.Delay(300, ct);
            if (!await MainThreadDispatcher.RunAsync(() => Select(picker, club, false), ct)) continue;
            await Task.Delay(350, ct);
            ready = await MainThreadDispatcher.RunAsync(() => Select(picker, club, true), ct);
            break;
        }
        return MoveResult(playerId, club, ready);
    }

    internal static GameActionApplyResult ReadMoveOnMainThread(int playerId, string club)
    {
        if (_move is { Terms: true } move && move.PlayerId == playerId && move.Club == club &&
            ReadMoveTerms(out _, out _) is { } terms)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.PendingInGame,
                ReadbackAfter = terms.Body, Message = terms.ActionGuidance! };
        if (Picker() is not { } p || p.Search.value != club || ReadIgePlayerIdOnMainThread() != playerId)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Unverified,
                Message = "The matching transfer picker is no longer visible. Check the player's club before any new request." };
        return MoveResult(playerId, club, Select(p.Root.Pointer, club, true)) with { Submitted = false };
    }

    internal static ActiveDialogSnapshot DescribePicker(ActiveDialogSnapshot dialog)
    {
        if (dialog.Title is not ("俱乐部" or "Club") || _move is not { } m ||
            NativeGameFlow.FindActiveUiDialogRootOnMainThread()?.Pointer != m.Picker) return dialog;
        return dialog with { Body = $"IGE #{m.PlayerId} → {m.Club}",
            ActionGuidance = "Check the selected club. Confirming opens a separate fee and date form. Use the current dialog key." };
    }

    internal static bool? AnswerMove(ActiveDialogSnapshot dialog, string action, string? label, string? key)
    {
        if (_move is not { } m) return null;
        var isTerms = dialog.Title == MoveTerms;
        if (!isTerms && (dialog.Title is not ("俱乐部" or "Club") ||
            NativeGameFlow.FindActiveUiDialogRootOnMainThread()?.Pointer != m.Picker)) return null;
        var confirm = action == "primary" || action == "button_label" && label == dialog.PrimaryLabel;
        var cancel = action is "cancel" or "secondary" || action == "button_label" && label == dialog.CancelLabel;
        if (!confirm && !cancel || confirm && (key != dialog.DialogKey || m.Answered || m.Terms != isTerms)) return false;
        if (isTerms)
        {
            if (ReadMoveTerms(out var ok, out var back)?.DialogKey != key && !cancel) return false;
            if (!NativeUiTableHelper.ClickButton(confirm ? ok : back)) return false;
            _move = m with { Answered = true };
            GameStateReader.ClearOmniscientCache();
            return true;
        }
        if (confirm && (FindIgePanelRootOnMainThread()?.Pointer != m.Panel || ReadIgePlayerIdOnMainThread() != m.PlayerId ||
            !Select(m.Picker, m.Club, true))) return false;
        if (!NativeGameFlow.TryAnswerDialogOnMainThread(action, label)) return false;
        _move = confirm ? m with { Terms = true } : null;
        return true;
    }

    internal static ActiveDialogSnapshot? ReadMoveTerms(out SIButton? ok, out SIButton? back)
    {
        ok = back = null;
        if (_move is not { Terms: true } m) return null;
        if (FindIgePanelRootOnMainThread()?.Pointer != m.Panel || ReadIgePlayerIdOnMainThread() != m.PlayerId)
        {
            _move = null;
            return null;
        }
        foreach (var date in NativeUiTableHelper.AllElements())
        {
            if (date.name != "dateSelectedText" || !NativeUiTableHelper.IsShown(date)) continue;
            var root = date.parent;
            for (var depth = 0; root?.parent is not null && depth < 14; depth++, root = root.parent)
            {
                if (root.Q<VisualElement>("button-primary-label") is null ||
                    root.Q<VisualElement>("button-secondary-label") is null) continue;
                var buttons = new List<SIButton>();
                var text = new List<string>();
                var checks = 0;
                WalkSubtree(root, e =>
                {
                    if (!NativeUiTableHelper.IsShown(e)) return;
                    if (e.TryCast<TextElement>() is { } t && NativeUiTableHelper.ReadPlainText(t) is { Length: > 0 } s)
                        text.Add(s);
                    if (e.TryCast<SICheckBox>() is { } cb)
                    {
                        text.Add(cb.value ? "[x]" : "[ ]");
                        checks++;
                    }
                    if (e.name is "button-primary-label" or "button-secondary-label" && e.enabledInHierarchy &&
                        e.TryCast<SIButton>() is { } b) buttons.Add(b);
                });
                if (buttons.Count != 2 || !text.Any(t => t is "费用" or "Fee") ||
                    !text.Any(t => t is "日期" or "Date") || checks == 0) break;
                ok = buttons.FirstOrDefault(b => b.name == "button-primary-label");
                back = buttons.FirstOrDefault(b => b.name == "button-secondary-label");
                if (ok is null || back is null) break;
                var primary = NativeGameFlow.ReadButtonText(ok);
                var secondary = NativeGameFlow.ReadButtonText(back);
                return new ActiveDialogSnapshot
                {
                    IsOpen = true, Title = MoveTerms,
                    Body = $"#{m.PlayerId} → {m.Club} | {string.Join(" ", text)}",
                    PrimaryLabel = primary, SecondaryLabel = secondary, CancelLabel = secondary, Buttons = [secondary, primary],
                    ActionGuidance = "Review the fee, date and wage share. Use this dialog key only if the terms are authorized. Otherwise cancel."
                };
            }
        }
        if (m.Answered) _move = null;
        return null;
    }

    private static GameActionApplyResult MoveResult(int playerId, string club, bool ready) =>
        new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = VerificationStatus.PendingInGame,
            ReadbackAfter = ready ? $"player={playerId} destination={club} pending confirmation" : "Destination not verified",
            Message = ready
                ? $"Selected {club} for #{playerId}. No transfer completed. Check the picker and use respond_dialog to confirm or cancel."
                : "Could not verify a unique destination. No transfer confirmed. Cancel the picker and review the exact club name."
        };

    private static (VisualElement Root, TextField Search)? Picker()
    {
        if (NativeGameFlow.ReadActiveDialogOnMainThread()?.Title is not ("俱乐部" or "Club") ||
            NativeGameFlow.FindActiveUiDialogRootOnMainThread() is not { } root) return null;
        var inputs = new List<TextField>();
        WalkSubtree(root, e =>
        {
            if (e.TryCast<TextField>() is { isPasswordField: false } field && e.enabledInHierarchy &&
                NativeUiTableHelper.IsShown(e)) inputs.Add(field);
        });
        return inputs.Count == 1 ? (root, inputs[0]) : null;
    }

    private static bool Select(IntPtr picker, string club, bool verify)
    {
        if (Picker() is not { } p || p.Root.Pointer != picker || p.Search.value != club) return false;
        var tables = new List<StreamedTable>();
        WalkSubtree(p.Root, e =>
        {
            if (e.TryCast<StreamedTable>() is { } table && NativeUiTableHelper.IsShown(e)) tables.Add(table);
        });
        if (tables.Count != 1 || tables[0].m_boundElements is not { } bound ||
            tables[0].ListElement?.SelectionInternal is not { } selection) return false;
        var names = new HashSet<IntPtr>();
        if (tables[0].m_columns is not { } columns) return false;
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i] is not { ColumnID: "name", Cells: { } cells }) continue;
            for (var j = 0; j < cells.Count; j++)
                if (cells[j] is { } cell) names.Add(cell.Pointer);
        }
        var seen = new HashSet<int>();
        var matches = new List<int>();
        var it = bound.GetEnumerator();
        while (it.MoveNext())
        {
            var row = it.Current.Key;
            var index = it.Current.Value;
            if (index < 0 || !NativeUiTableHelper.IsShown(row)) continue;
            seen.Add(index);
            var exact = false;
            WalkSubtree(row, cell =>
            {
                if (!names.Contains(cell.Pointer)) return;
                WalkSubtree(cell, e =>
                {
                    if (e.TryCast<TextElement>() is { } label && NativeUiTableHelper.IsShown(e) &&
                        string.Equals(NativeUiTableHelper.ReadPlainText(label), club, StringComparison.OrdinalIgnoreCase))
                        exact = true;
                });
            });
            if (exact) matches.Add(index);
        }
        if (seen.Count != tables[0].ItemCount || matches.Count != 1 || seen.Any(i => i != matches[0] && selection.Contains(i)))
            return false;
        if (!verify && !selection.Contains(matches[0])) selection.SetSelected(matches[0], true);
        return selection.Contains(matches[0]) && (!verify ||
            NativeGameFlow.ReadActiveDialogOnMainThread()?.Buttons.Any(x => x is "确定" or "OK" or "Confirm") == true);
    }
}
