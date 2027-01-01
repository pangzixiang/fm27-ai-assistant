using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using SI.Core;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class NativeMatchSubstitution
{
    internal static async Task<GameActionApplyResult> ApplyAsync(ActionStep step, GameSnapshot snapshot, CancellationToken token)
    {
        if (!TryIdentify(step, out var slot, out var leaving, out var entering) ||
            !snapshot.Match.IsDuringMatch || (snapshot.Match.CanMakeSubstitution ?? (snapshot.Match.SubsRemaining is > 0)) == false ||
            !snapshot.Match.HasLiveLineupReadback ||
            MatchInjuryRules.SubstitutionTargetName(snapshot.Match, slot, leaving) is not { } leavingName ||
            MatchBench.EligibleIncoming(snapshot.Match, entering) is not { } incoming)
        {
            return Failure("FM27 当前未确认换人次数、场上球员或可登场的替补。");
        }

        var missing = !snapshot.Match.KickoffLineup.Any(p => p.PlayerId == leaving);
        var tableResult = await TryTacticsTableAsync(step, snapshot, leaving, leavingName, incoming, missing ? slot : null, token);
        if (tableResult is not null) return tableResult;
        if (missing) return Failure("请在场内战术表的伤员行选择游戏提供的可用替补。");

        var bound = await MainThreadDispatcher.RunAsync(() => PrepareOptions(slot, leaving, snapshot), token);
        if (!bound)
        {
            // The collapsed match bar may expose no player menu. Use the native tactics
            // table only before submission and leave any staged change for confirmation.
            var canOpen = await MainThreadDispatcher.RunAsync(() =>
                SameMatch(GameStateReader.CaptureLightHeaderOnMainThread(), snapshot) &&
                NativeGameFlow.FindActiveUiDialogRootOnMainThread() is null &&
                !GameMatchPlayback.IsInMatchTacticsOverlayOpen(), token);
            if (canOpen && await NativeScreenNavigation.OpenMatchTacticsAsync(token))
            {
                tableResult = await TryTacticsTableAsync(step, snapshot, leaving, leavingName, incoming, null, token);
                if (tableResult is not null) return tableResult;
            }
            return Failure($"未能在场内战术表或比赛底栏确认 {leavingName} 换为 {incoming.Name} 的可用选项，未提交。");
        }

        await Task.Delay(300, token);
        await MainThreadDispatcher.RunAsync(() =>
        {
            var live = GameStateReader.CaptureLightHeaderOnMainThread();
            if (SameMatch(live, snapshot))
                FindSubstitutionChoice(leaving, entering);
        }, token);
        await Task.Delay(200, token);

        var submitted = await MainThreadDispatcher.RunAsync(() =>
        {
            var live = GameStateReader.CaptureLightHeaderOnMainThread();
            var boundAgain = false;
            if (!SameMatch(live, snapshot) || FindLivePerson(slot, leaving, ref boundAgain) is not { } person ||
                BindingAccess.TryGetOrBindValue($"{MenuPath}.Person", ref boundAgain)?.Get()?.TryCast<PersonReference>()?.Index != person.Index ||
                BindingAccess.TryGetOrBindValue($"{MenuPath}.Tactic", ref boundAgain)?.Get()?.TryCast<MatchTacticReference>() is not { } tactic ||
                BindingAccess.ReadNumericValue(BindingAccess.TryGetOrBindValue($"{MenuPath}.Tactic.SubsRemaining", ref boundAgain)) is not > 0 ||
                FindSubstitutionChoice(leaving, entering) is not { } choice || BindingAccess.Events is not { } events)
            {
                return false;
            }
            events.SendEvent(new MatchPlayerMenuEvent { Target = tactic, Data = choice }.TryCast<EventBase>());
            GameStateReader.RecordSubstitutionOnMainThread(snapshot.Match, slot, leaving, entering);
            return true;
        }, token);
        if (!submitted) return Failure("FM27 未为这对球员提供已核对的换人选项。");

        for (var attempt = 0; ; attempt++)
        {
            await Task.Delay(400, token);
            var result = await MainThreadDispatcher.RunAsync(() =>
            {
                var current = GameStateReader.CaptureOnMainThread();
                var observed = SameMatch(current, snapshot, allowScoreChange: true)
                    ? Readback(step, current, submitted: true)
                    : Unverified(submitted: true);
                if (attempt == 7 && observed.ObservedStatus == VerificationStatus.Unverified)
                {
                    var match = current.Match;
                    var rows = string.Join(",", match.PendingSubstitutions.Select(p =>
                        $"{p.SlotIndex}:{p.OutgoingPlayerId}->{p.IncomingPlayerId}"));
                    Plugin.Log?.LogWarning($"[Fm27AiAssistant] Unverified substitution {slot}:{leaving}->{entering} " +
                        $"minute={match.Minute} paused={match.IsPaused} source={match.LineupSource} " +
                        $"active={match.KickoffLineup.Count} pending=[{rows}] used={match.UsedSubstituteIds.Count}");
                }
                return observed;
            }, token);
            if (result.ObservedStatus != VerificationStatus.Unverified || attempt == 7) return result;
        }
    }

    internal static GameActionApplyResult Readback(ActionStep step, GameSnapshot snapshot, bool submitted = false)
    {
        var result = ObserveLineup(step, snapshot, submitted);
        var source = snapshot.Match.LineupSource;
        var stage = result.ObservedStatus switch
        {
            VerificationStatus.Applied => "onPitch",
            VerificationStatus.PendingInGame when source != "visible-bar" => "pendingInMatch",
            _ => "unknown"
        };
        return result with { Evidence = ActionReceiptEvidence.Substitution(step, snapshot.Match, source, stage) };
    }

    private static GameActionApplyResult ObserveLineup(ActionStep step, GameSnapshot snapshot, bool submitted)
    {
        if (!TryIdentify(step, out var slot, out var leaving, out var entering)) return Unverified(submitted);
        var match = snapshot.Match;
        if (!match.IsDuringMatch) return Unverified(submitted);
        var after = match.KickoffLineup.FirstOrDefault(p => p.SelectionSlotIndex == slot && p.PlayerId == entering);
        if (match.HasBindingLineupReadback && match.HasLiveLineupReadback && match.LineupSource != "visible-bar" &&
            after is not null && match.KickoffLineup.All(p => p.PlayerId != leaving))
        {
            return new GameActionApplyResult
            {
                Submitted = submitted, ObservedStatus = VerificationStatus.Applied,
                Message = $"从比赛底栏回读确认 {after.Name}（#{entering}）已经替换 #{leaving}。",
                ReadbackBefore = $"#{leaving}", ReadbackAfter = $"{after.Name} (#{entering})"
            };
        }
        if (match.LineupSource == "visible-bar")
        {
            if (VisibleSubstitutionRules.ConfirmedIncoming(snapshot, slot, leaving, entering) is { } visible)
            {
                return new GameActionApplyResult
                {
                    Submitted = submitted, ObservedStatus = VerificationStatus.Applied,
                    Message = $"可见阵容条核对槽位 {slot}、{visible.SlotLabel}、{visible.ShirtNumber} 号及唯一姓名，确认 {visible.Name}（#{entering}）已经替换 #{leaving}。",
                    ReadbackBefore = $"#{leaving}", ReadbackAfter = $"{visible.Name} (#{entering})"
                };
            }
            return PendingVisibleBar(submitted);
        }

        if (MatchBench.PendingRow(match, slot, leaving, entering) is not { } row) return Unverified(submitted);
        var bound = false;
        foreach (var (path, _) in BindingAccess.WalkTree())
        {
            if (!GameMatchPlayback.TryFindHumanMatchRow(path, out _, out var playerSlot) || playerSlot != row ||
                GameMatchPlayback.ReadHumanMatchPlayerId(path.TrimStart('.'), ref bound) != entering ||
                BindingAccess.TryReadOrBindString($"{path}.IsSub", ref bound) != "True" ||
                BindingAccess.TryReadOrBindString($"{path}.MatchWasSubbedOn", ref bound) != "False")
            {
                continue;
            }
            return new GameActionApplyResult
            {
                Submitted = submitted, ObservedStatus = VerificationStatus.PendingInGame,
                Message = "比赛底栏显示替补已进入该位置的待生效状态。", ReadbackBefore = $"#{leaving}", ReadbackAfter = $"#{entering}（待生效）"
            };
        }
        return Unverified(submitted);
    }

    private static async Task<GameActionApplyResult?> TryTacticsTableAsync(ActionStep step, GameSnapshot snapshot,
        int leavingId, string leaving, PlayerSnapshot incoming, int? missingSlot, CancellationToken token)
    {
        var entering = incoming.Name;
        if (snapshot.Squad.Count(p => p.Name == leaving) != 1 || snapshot.Squad.Count(p => p.Name == entering) != 1 ||
            !snapshot.Squad.Any(p => p.PlayerId == leavingId && p.Name == leaving) ||
            !snapshot.Squad.Any(p => p.PlayerId == incoming.PlayerId && p.Name == entering)) return null;
        bool IsLeaving(string label) => missingSlot.HasValue
            ? MatchInjuryRules.TacticsRowPlayer(label, snapshot.Squad)?.PlayerId == leavingId
            : label == leaving;
        var target = await MainThreadDispatcher.RunAsync(() =>
        {
            if (!SameMatch(GameStateReader.CaptureLightHeaderOnMainThread(), snapshot) ||
                NativeGameFlow.FindActiveUiDialogRootOnMainThread() is not null) return null;
            // The native table can omit the injury badge. Revalidate the same player and slot
            // against the mounted starter row and the current frame before opening its menu.
            if (missingSlot.HasValue && !GameStateReader.ReadLiveInjuredPlayersOnMainThread().Any(injury =>
                    injury.Source == MatchInjuryRules.TacticsTableSource && injury.MustSubOff &&
                    injury.PlayerId == leavingId && injury.Name == leaving && injury.SlotIndex == missingSlot))
                return null;
            var rows = MatchTacticsSelection.ReadStarters().Where(row => IsLeaving(row.Name)).Take(2).ToList();
            if (rows.Count != 1) return null;
            rows[0].Menu.LazyBindChoices();
            rows[0].Menu.ShowDropdown();
            return rows[0];
        }, token);
        if (target is null) return null;

        var selected = false;
        try
        {
            for (var i = 0; i < 8 && !selected; i++)
            {
                await Task.Delay(100, token);
                selected = await MainThreadDispatcher.RunAsync(() =>
                    SameMatch(GameStateReader.CaptureLightHeaderOnMainThread(), snapshot) &&
                    MatchTacticsSelection.SelectBenchPlayer(target.Menu, entering), token);
            }
        }
        finally
        {
            if (!selected) await MainThreadDispatcher.RunAsync(() =>
            {
                if (target.Menu.panel is not null) target.Menu.CloseSelfAndAllChildren();
            }, CancellationToken.None);
        }
        if (!selected) return null;

        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(150, token);
            var staged = await MainThreadDispatcher.RunAsync(() =>
            {
                if (!SameMatch(GameStateReader.CaptureLightHeaderOnMainThread(), snapshot, allowScoreChange: true))
                    return false;
                var rows = MatchTacticsSelection.ReadStarters();
                if (rows.Count(row => row.Name == entering) != 1 ||
                    !rows.Any(row => row.Row == target.Row && row.Name == entering) ||
                    rows.Any(row => row.Name == target.Name || IsLeaving(row.Name))) return false;
                if (missingSlot is int slot)
                    GameStateReader.RecordSubstitutionOnMainThread(snapshot.Match, slot, leavingId, incoming.PlayerId);
                return true;
            }, token);
            if (staged) return new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.PendingInGame,
                Evidence = ActionReceiptEvidence.Substitution(step, snapshot.Match, "tacticsTableBeforeChange", "stagedInTactics"),
                Message = "场内战术表已回读换人，确认战术改变后在比赛中生效。",
                ReadbackBefore = leaving, ReadbackAfter = entering
            };
        }
        return Unverified(submitted: true);
    }

    private static GameActionApplyResult PendingVisibleBar(bool submitted) => new()
    {
        Submitted = submitted, ObservedStatus = VerificationStatus.PendingInGame,
        Message = "可见阵容条（visible-bar）尚无法确认换人已生效；请在比赛画面核对后再回读同一提案。",
        ReadbackBefore = "visible-bar", ReadbackAfter = "pending"
    };

    private static string MenuPath => $"fm27ai.g{GameStateReader.PullGen}.matchSubstitution";

    private static PersonReference? FindLivePerson(int slot, int playerId, ref bool bound)
    {
        foreach (var (path, node) in BindingAccess.WalkTree())
        {
            if (node.Value?.DataType?.Name != "MatchPlayerReference" ||
                !GameMatchPlayback.TryFindHumanMatchRow(path, out _, out var index) || index != slot ||
                GameMatchPlayback.ReadHumanMatchPlayerId(path.TrimStart('.'), ref bound) != playerId)
            {
                continue;
            }
            return BindingAccess.TryGetOrBindValue($"{path}.Person", ref bound)?.Get()?.TryCast<PersonReference>();
        }
        return null;
    }

    private static bool PrepareOptions(int slot, int leaving, GameSnapshot expected)
    {
        var live = GameStateReader.CaptureLightHeaderOnMainThread();
        var bound = false;
        var tacticPath = GameStateReader.FindHumanMatchTacticPath();
        if (!SameMatch(live, expected) || string.IsNullOrWhiteSpace(tacticPath) ||
            FindLivePerson(slot, leaving, ref bound) is not { } person ||
            !BindingAccess.TrySetNode($"{MenuPath}.Person", TypedValue.Create(person)) ||
            !BindingAccess.TrySetNode($"{MenuPath}.ShowingSubs", TypedValue.Create(false)) ||
            !BindingAccess.TryCopyNode($"{MenuPath}.Tactic", tacticPath, ref bound))
        {
            return false;
        }
        BindingAccess.TryGetOrBindValue($"{MenuPath}.Tactic.MatchPlayerMenuOptions", ref bound);
        BindingAccess.TryGetOrBindValue($"{MenuPath}.Tactic.SubsRemaining", ref bound);
        return true;
    }

    private static TypedValue? FindSubstitutionChoice(int leaving, int entering)
    {
        var newlyBound = false;
        var choices = BindingAccess.TryGetValueList(
            BindingAccess.TryGetOrBindValue($"{MenuPath}.Tactic.MatchPlayerMenuOptions", ref newlyBound));
        if (choices is not { Count: > 0 }) return null;
        var bound = false;
        var foundOutgoing = false;
        TypedValue? possible = null;
        for (var index = 0; index < choices.Count; index++)
        {
            var item = choices[index]?.Get()?.TryCast<DynamicReference>();
            var data = Field(item, "RowData")?.Get()?.TryCast<DynamicReference>();
            var type = BindingAccess.ReadNumericValue(Field(data, "Type"));
            if (type == (int)PlayerMenuOption.NAME && PlayerId(Field(data, "PropertyValue"), 0, ref bound) == leaving)
                foundOutgoing = true;
            if (type != 0 || BindingAccess.ReadNumericValue(Field(data, "PropertyValue")) != (int)PlayerMenuOption.SUBSTITUTE_OFF ||
                BindingAccess.TryGetValueList(Field(item, "ChildList")) is not { } submenu) continue;

            for (var child = 0; child < submenu.Count; child++)
            {
                var itemRow = submenu[child]?.Get()?.TryCast<DynamicReference>();
                var payload = Field(itemRow, "RowData");
                var option = payload?.Get()?.TryCast<DynamicReference>();
                if (BindingAccess.ReadNumericValue(Field(option, "Type")) == (int)PlayerMenuOption.SUBSTITUTE_OFF &&
                    BindingAccess.FormatTypedValue(Field(itemRow, "Disabled")) != "True" &&
                    BindingAccess.FormatTypedValue(Field(option, "Disabled")) != "True" &&
                    PlayerId(Field(option, "PropertyValue"), child + 1, ref bound) == entering)
                {
                    possible = payload;
                    break;
                }
            }
        }
        return foundOutgoing ? possible : null;
    }

    private static int? PlayerId(TypedValue? value, int index, ref bool bound)
    {
        if (value?.Get()?.TryCast<PersonReference>() is null) return null;
        var scope = $"fm27ai.g{GameStateReader.PullGen}.matchMenu.{index}";
        if (!BindingAccess.TrySetNode(scope, value)) return null;
        return int.TryParse(BindingAccess.TryReadOrBindString($"{scope}.UniqueId", ref bound), out var id) ? id : null;
    }

    private static TypedValue? Field(DynamicReference? record, string key) =>
        record is null ? null : BindingAccess.TryGetDynamicProperty(record, key);

    internal static bool TryIdentify(ActionStep step, out int slot, out int leaving, out int entering)
    {
        var validSlot = int.TryParse(step.Parameters.GetValueOrDefault("slotIndex"), out slot);
        var validLeaving = int.TryParse(step.Parameters.GetValueOrDefault("offPlayerId"), out leaving);
        entering = step.TargetPlayerId.GetValueOrDefault();
        return validSlot && slot is >= 0 and <= 10 && validLeaving && leaving > 0 && entering > 0 && leaving != entering;
    }

    private static bool SameMatch(GameSnapshot live, GameSnapshot original, bool allowScoreChange = false) =>
        live.Save.SaveBranchKey == original.Save.SaveBranchKey && live.Match.IsDuringMatch &&
        !string.IsNullOrEmpty(original.Match.MatchId) && live.Match.MatchId == original.Match.MatchId &&
        (allowScoreChange || live.CanApplyWrites && live.Match.HomeScore == original.Match.HomeScore && live.Match.AwayScore == original.Match.AwayScore &&
            live.Match.ActiveMatchScreen == original.Match.ActiveMatchScreen);

    private static GameActionApplyResult Unverified(bool submitted) => new()
    {
        Submitted = submitted, ObservedStatus = VerificationStatus.Unverified,
        Message = "原生数据尚未确认换人。若 FM27 要求确认，请先在比赛画面核对，再回读同一提案。"
    };

    private static GameActionApplyResult Failure(string message) => new()
    {
        ObservedStatus = VerificationStatus.Failed, Message = message
    };
}
