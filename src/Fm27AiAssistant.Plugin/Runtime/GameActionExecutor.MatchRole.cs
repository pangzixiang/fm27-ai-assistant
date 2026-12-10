using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class GameActionExecutor
{
    private static async Task<GameActionApplyResult> ExecuteMatchRoleAsync(ActionStep step, GameSnapshot snapshot,
        bool write, CancellationToken ct)
    {
        if (!snapshot.Match.IsDuringMatch || string.IsNullOrEmpty(snapshot.Match.MatchId) ||
            !int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out var slot) || step.TargetPlayerId is not > 0)
            return Failed("请从当前比赛阵容重新选择场上球员。");
        var player = snapshot.Match.KickoffLineup.FirstOrDefault(p => p.SelectionSlotIndex == slot && p.PlayerId == step.TargetPlayerId);
        if (player is null || snapshot.Squad.Count(p => p.Name == player.Name) != 1)
            return Failed("未能从本场阵容唯一确认目标球员。");
        var oop = step.Parameters.GetValueOrDefault("phase") == "oop";
        var wanted = step.Parameters.GetValueOrDefault("role") ?? step.Parameters.GetValueOrDefault("value") ?? "";
        bool DialogOpen() => NativeGameFlow.FindActiveUiDialogRootOnMainThread() is not null;
        GameActionApplyResult AwaitDialog(bool sent) => new()
        {
            Submitted = sent,
            ObservedStatus = sent || !write ? VerificationStatus.PendingInGame : VerificationStatus.Failed,
            Message = "比赛正在等待弹窗回应。请用 get_match_day_flow 查看选项，回应后再核对职责。"
        };
        if (await MainThreadDispatcher.RunAsync(DialogOpen, ct)) return AwaitDialog(false);
        var wasOpen = await MainThreadDispatcher.RunAsync(GameMatchPlayback.IsInMatchTacticsOverlayOpen, ct);
        if (!await NativeScreenNavigation.OpenMatchTacticsAsync(ct)) return Failed("未能打开比赛内战术面板。");

        var unavailable = "等待比赛战术表绑定。";
        var visible = "";
        SIDropdown? Menu()
        {
            if (DialogOpen()) return null;
            var header = GameStateReader.CaptureLightHeaderOnMainThread();
            if (header.Save.SaveBranchKey != snapshot.Save.SaveBranchKey || header.Match.MatchId != snapshot.Match.MatchId ||
                !header.Match.IsDuringMatch || !header.CanApplyWrites)
            {
                unavailable = "比赛或存档状态已经变化。";
                return null;
            }
            var rows = MatchTacticsSelection.ReadStarters().Where(r => r.Name == player.Name).Take(2).ToList();
            if (rows.Count != 1) { unavailable = "战术表中未找到唯一的场上球员行。"; return null; }
            visible = oop ? rows[0].OopText : rows[0].IpText;
            var menu = oop ? rows[0].OopRole : rows[0].IpRole;
            if (menu is null || !NativeUiTableHelper.IsShown(menu)) { unavailable = "该阶段的职责菜单尚未挂载。"; return null; }
            var context = GameStateReader.ReadRoleContext(menu);
            if (context.HasValue && context.Value != (slot, !oop)) { unavailable = "菜单绑定的位置与阶段已变化。"; return null; }
            menu.LazyBindChoices();
            return menu;
        }

        var submitted = false;
        var matched = false;
        var before = "";
        var after = "";
        ulong target = 0;
        try
        {
            for (var i = 0; i < 20; i++)
            {
                var ready = await MainThreadDispatcher.RunAsync(() =>
                {
                    var menu = Menu();
                    if (menu is null) return false;
                    if (menu.m_choices is not { Count: > 0 } choices) { unavailable = "职责菜单尚未提供选项。"; return false; }
                    var selected = menu.SelectedIndex;
                    var current = selected >= 0 && selected < choices.Count
                        ? GameStateReader.ExtractRoleBitAndLabel(choices[selected]) : (RoleBit: (string?)null, Label: (string?)null);
                    unavailable = $"当前职责：{visible}；该阶段菜单有 {choices.Count} 个选项。";
                    before = current.Label ?? current.RoleBit ?? visible;
                    GameStateReader.TryResolveRoleMask(wanted, oop, out target);
                    for (var n = 0; n < choices.Count; n++)
                    {
                        var (code, label) = GameStateReader.ExtractRoleBitAndLabel(choices[n]);
                        var bits = GameStateReader.ReadRoleBits(code);
                        if (bits == 0 || (bits != target && !wanted.Equals(label, StringComparison.OrdinalIgnoreCase))) continue;
                        target = bits;
                        after = label ?? code!;
                        matched = RoleCodeMatches(current.RoleBit, target) || (!string.IsNullOrEmpty(label) && label == visible);
                        if (!matched && write && menu.enabledInHierarchy && menu.SelectionEvents is { Count: > 0 } events &&
                            BindingAccess.UiEvents is { } queue)
                        {
                            menu.OnSelectionChangedInternal(n);
                            queue.QueueEvents(events);
                            submitted = true;
                        }
                        return true;
                    }
                    return true;
                }, ct);
                if (ready) break;
                await Task.Delay(150, ct);
            }
            if (submitted)
            {
                await Task.Delay(350, ct);
                if (await MainThreadDispatcher.RunAsync(DialogOpen, ct)) return AwaitDialog(true);
                await CloseInMatchOverlayAsync(true, ct);
                await Task.Delay(SettleDelayMs, ct);
            }
            var pending = await MainThreadDispatcher.RunAsync(NativeLiveMatchStatsReader.HasPendingTacticChanges, ct);
            if (submitted && !pending && !await MainThreadDispatcher.RunAsync(GameMatchPlayback.IsInMatchTacticsOverlayOpen, ct)
                && await NativeScreenNavigation.OpenMatchTacticsAsync(ct))
            {
                matched = await MainThreadDispatcher.RunAsync(() =>
                {
                    var menu = Menu();
                    if (menu?.m_choices is not { } opts) return false;
                    var selected = menu.SelectedIndex;
                    return selected >= 0 && selected < opts.Count &&
                        RoleCodeMatches(GameStateReader.ExtractRoleBitAndLabel(opts[selected]).RoleBit, target)
                        || after.Length > 0 && visible == after;
                }, ct);
            }
            if (await MainThreadDispatcher.RunAsync(DialogOpen, ct)) return AwaitDialog(submitted);
            var status = matched && !pending ? VerificationStatus.Applied :
                (submitted || matched) && pending ? VerificationStatus.PendingInGame :
                submitted || !write ? VerificationStatus.Unverified : VerificationStatus.Failed;
            return new GameActionApplyResult
            {
                Submitted = submitted, ObservedStatus = status, ReadbackBefore = before,
                ReadbackAfter = matched ? after : null,
                Message = status switch
                {
                    VerificationStatus.Applied => $"比赛战术面板已回读 {player.Name} 的{(oop ? "无球" : "有球")}职责：{after}。",
                    VerificationStatus.PendingInGame => "FM27 显示战术变化待生效，请在下一次死球后回读。",
                    VerificationStatus.Failed => $"比赛战术表未提供 {player.Name} 的可用职责「{wanted}」。{unavailable}",
                    _ => "尚未从比赛战术面板确认目标职责。"
                }
            };
        }
        finally
        {
            if (!wasOpen && await MainThreadDispatcher.RunAsync(() => !DialogOpen() && GameMatchPlayback.IsInMatchTacticsOverlayOpen(), CancellationToken.None))
                await CloseInMatchOverlayAsync(submitted, CancellationToken.None);
        }
    }
}
