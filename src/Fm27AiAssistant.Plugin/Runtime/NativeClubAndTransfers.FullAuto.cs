using System.Text.Json;
using FM.UI;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using SI.Bindable;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Full auto-navigating readers and real native FM27 writers for Transfers, Contracts,
/// External Player/Staff Search, Staff Actions, Player Interactions, Shortlists/Scouting, and Squad Movement.
/// </summary>
internal static partial class NativeClubAndTransfers
{
    // ==================== Auto-Navigating Readers ====================

    public static async Task<SquadRegistrationSnapshot> QuerySquadRegistrationAutoNavAsync(CancellationToken ct) =>
        await ReconcileRegistrationAsync(await ReadSquadRegistrationScrolledAsync(ct), ct);

    public static async Task<ShirtNumbersSnapshot> QueryShirtNumbersAutoNavAsync(CancellationToken ct)
    {
        var snap = await MainThreadDispatcher.RunAsync(ReadShirtNumbersOnMainThread, ct);
        if (snap.IsPageOpen) return snap;
        await NativeScreenNavigation.NavigateAsync("shirt_numbers", null, ct);
        await Task.Delay(500, ct);
        return await MainThreadDispatcher.RunAsync(ReadShirtNumbersOnMainThread, ct);
    }

    public static async Task<StaffResponsibilitiesSnapshot> QueryStaffResponsibilitiesAutoNavAsync(CancellationToken ct)
    {
        var snap = await MainThreadDispatcher.RunAsync(ReadStaffResponsibilitiesOnMainThread, ct);
        if (!snap.IsPageOpen)
        {
            var nav = await NativeScreenNavigation.NavigateAsync("responsibilities", null, ct);
            if (!nav.Navigated) return snap with { Note = nav.Message };
        }
        return await Fm27GameGateway.ReadWithBindingWarmupAsync<StaffResponsibilitiesSnapshot>(
            ReadDutySnapshot, ct, warmupPasses: 8);
    }

    public static async Task<BoardAndVisionSnapshot> QueryBoardAndVisionAutoNavAsync(CancellationToken ct)
    {
        var snap = await MainThreadDispatcher.RunAsync(ReadBoardAndVisionOnMainThread, ct);
        if (snap.IsPageOpen) return snap;
        await NativeScreenNavigation.NavigateAsync("board", null, ct);
        await Task.Delay(500, ct);
        return await MainThreadDispatcher.RunAsync(ReadBoardAndVisionOnMainThread, ct);
    }

    internal static TransferOffersSnapshot ReadPassiveOffersOnMainThread()
    {
        var offers = ReadTransferOffersEnhancedOnMainThread();
        return offers with { PageReady = IsTransferActivityPageReadyOnMainThread() };
    }

    public static async Task<TransferOffersSnapshot> QueryTransferOffersAutoNavAsync(CancellationToken ct)
    {
        var (continueState, grouping) = await MainThreadDispatcher.RunAsync(() =>
            (BindingAccess.TryReadString("continue.State"),
             BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping")), ct);
        var isTransferBlocker = GameFlowRules.IsNeedActionState(continueState) && grouping is "3" or "8";

        // 0. If the inbox already exposes a must-respond transfer message, prefer it immediately
        //    (e.g. multi-bid inbox summary mail where respond_inbox_message is required).
        var initialSnap = await MainThreadDispatcher.RunAsync(ReadTransferOffersEnhancedOnMainThread, ct);
        if (TransferOfferRules.HasMustRespondInboxOffer(initialSnap.Offers))
            return initialSnap;

        // 1. If not already on Transfer Activity and FM27 is blocked on grouping 3/8,
        //    try the native continue-button jump first ("评估转会报价" / "确认转会").
        var onTransferPage = await MainThreadDispatcher.RunAsync(IsTransferActivityPageOpenOnMainThread, ct);
        if (!onTransferPage && isTransferBlocker)
        {
            var jumped = await MainThreadDispatcher.RunAsync(() => grouping == "8"
                ? NativeGameFlow.TryOpenTransferConfirmationOnMainThread()
                : NativeGameFlow.TryOpenTransferResponseOnMainThread(), ct);
            if (jumped)
            {
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    await Task.Delay(200, ct);
                    var afterJump = await MainThreadDispatcher.RunAsync(ReadTransferOffersEnhancedOnMainThread, ct);
                    if (TransferOfferRules.HasMustRespondInboxOffer(afterJump.Offers))
                        return afterJump;
                    if (await MainThreadDispatcher.RunAsync(IsTransferActivityPageOpenOnMainThread, ct))
                    {
                        onTransferPage = true;
                        break;
                    }
                }
            }
        }

        // 2. Otherwise open Transfer Activity via the top-bar bookmark or explicit screen navigation.
        if (!onTransferPage)
        {
            var openedBookmark = await MainThreadDispatcher.RunAsync(TryClickTransferActivityBookmarkOnMainThread, ct);
            if (!openedBookmark)
                await NativeScreenNavigation.NavigateAsync("transfers", null, ct);

            for (var wait = 0; wait < 6 && !onTransferPage; wait++)
            {
                await Task.Delay(250, ct);
                onTransferPage = await MainThreadDispatcher.RunAsync(IsTransferActivityPageOpenOnMainThread, ct);
            }
            if (openedBookmark && !onTransferPage)
            {
                await NativeScreenNavigation.NavigateAsync("transfers", null, ct);
                for (var wait = 0; wait < 6 && !onTransferPage; wait++)
                {
                    await Task.Delay(250, ct);
                    onTransferPage = await MainThreadDispatcher.RunAsync(IsTransferActivityPageOpenOnMainThread, ct);
                }
            }
        }

        // 3. On Transfer Activity, sweep the left-hand player list so every player's bids are read
        //    (not just the default first player, which may be a historical rejected/completed item).
        if (onTransferPage)
        {
            var activitySnap = await ReadTransferActivityAcrossPlayersAsync(ct);
            if (activitySnap.Offers.Count > 0)
                return activitySnap;
        }

        // 4. Fallback: try the Inbox Tasks tab when blocked, or return enhanced readback.
        if (isTransferBlocker)
        {
            await MainThreadDispatcher.RunAsync(TryClickInboxTasksTabOnMainThread, ct);
            await Task.Delay(350, ct);
            var fallbackSnap = await MainThreadDispatcher.RunAsync(ReadTransferOffersEnhancedOnMainThread, ct);
            if (TransferOfferRules.HasActionableOffer(fallbackSnap))
                return fallbackSnap;

            // Never mask an active transfer blocker with non-actionable historical inbox notices.
            return fallbackSnap with
            {
                Offers = fallbackSnap.Offers.Where(TransferOfferRules.IsActionable).ToList(),
                Note = "FM27 reports a pending transfer offer blocker, but no actionable offer rows or must-respond inbox items were found on Transfer Activity."
            };
        }

        return await MainThreadDispatcher.RunAsync(ReadTransferOffersEnhancedOnMainThread, ct);
    }

    internal static TransferOffersSnapshot ReadTransferConfirmationOffersOnMainThread() =>
        ReadTransferOffersEnhancedOnMainThread();

    private static bool HasIdentifiedOffer(TransferOffersSnapshot snapshot) =>
        TransferOfferRules.HasActionableOffer(snapshot) &&
        snapshot.Offers.Any(offer => TransferOfferRules.IsActionable(offer) && !offer.OfferId.StartsWith("ui-offer-", StringComparison.Ordinal));

    internal static bool TryClickTransferActivityBookmarkOnMainThread()
    {
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (element.name != "BookmarkButton" || !NativeUiTableHelper.IsShown(element) || !element.enabledInHierarchy)
                continue;
            var label = NativeGameFlow.ReadButtonText(element);
            if (label.Contains("转会活动", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Transfer Activity", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("Transfer Centre", StringComparison.OrdinalIgnoreCase))
                return NativeUiTableHelper.ClickButton(element.TryCast<SIButton>());
        }
        return false;
    }

    /// <summary>Transfer Activity page is open: its own controls are visible. The bookmark bar is also on the Portal, so a visible bookmark alone does not count.</summary>
    internal static bool IsTransferActivityPageOpenOnMainThread() => HasVisibleTransferActivityControlsOnMainThread();

    /// <summary>Transfer Activity controls are readable: visible transfer controls, or bound offer rows that carry a name.</summary>
    internal static bool IsTransferActivityPageReadyOnMainThread() =>
        HasVisibleTransferActivityControlsOnMainThread() || HasTransferActivityBindingsOnMainThread();

    private static bool HasVisibleTransferActivityControlsOnMainThread()
    {
        try
        {
            foreach (var element in NativeUiTableHelper.AllElements())
            {
                var name = element.name ?? string.Empty;
                if (name.Contains("TransferActivity", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("TransferCentre", StringComparison.OrdinalIgnoreCase))
                {
                    if (NativeUiTableHelper.IsShown(element)) return true;
                    continue;
                }
                if (element.TryCast<SIButton>() is not { } button || !NativeUiTableHelper.IsShown(button)) continue;
                var events = NativeGameFlow.DescribeButtonEvents(button);
                if (events.Contains("TransferActivity", StringComparison.OrdinalIgnoreCase) ||
                    events.Contains("TransferCentre", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (ClassifyTransferOfferButton(events, NativeGameFlow.ReadButtonText(button)) is not null)
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static bool HasTransferActivityBindingsOnMainThread()
    {
        // TransferActivity nodes exist on every screen; only a bound offer row with a name means the page is readable.
        try
        {
            foreach (var path in BindingAccess.EnumeratePaths(8000))
            {
                if (!path.Contains("TransferActivity", StringComparison.OrdinalIgnoreCase) ||
                    !path.EndsWith(".Name", StringComparison.Ordinal)) continue;
                if (!string.IsNullOrWhiteSpace(BindingAccess.CleanRichText(BindingAccess.TryReadString(path) ?? string.Empty)))
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static bool HasTransferActivityBookmarkOnMainThread()
    {
        try
        {
            foreach (var element in NativeUiTableHelper.AllElements())
            {
                if (element.name != "BookmarkButton" || !NativeUiTableHelper.IsShown(element) || !element.enabledInHierarchy)
                    continue;
                var label = NativeGameFlow.ReadButtonText(element);
                if (label.Contains("转会活动", StringComparison.OrdinalIgnoreCase) ||
                    label.Contains("Transfer Activity", StringComparison.OrdinalIgnoreCase) ||
                    label.Contains("Transfer Centre", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static bool TryClickInboxTasksTabOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var label = NativeGameFlow.ReadButtonText(btn);
                if (label.StartsWith("任务", StringComparison.OrdinalIgnoreCase) ||
                    label.StartsWith("Tasks", StringComparison.OrdinalIgnoreCase) ||
                    label.StartsWith("Must Respond", StringComparison.OrdinalIgnoreCase))
                {
                    return NativeUiTableHelper.ClickButton(btn);
                }
            }
        }
        catch { }
        return false;
    }

    public static async Task<StaffSearchSnapshot> QuerySearchStaffAutoNavAsync(string? filterJson, int limit, CancellationToken ct, bool passive = false)
    {
        if (!passive)
        {
            var navigation = await NativeScreenNavigation.NavigateOutcomeAsync("staff", null, ct);
            if (!navigation.Navigated) return new StaffSearchSnapshot { NavigationHint = navigation.Message };
        }
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(filterJson) ? "{}" : filterJson);
        var query = doc.RootElement.TryGetProperty("query", out var q) ? q.GetString()?.Trim() : null;
        var role = doc.RootElement.TryGetProperty("role", out var r) ? r.GetString()?.Trim() : null;
        var named = passive || string.IsNullOrWhiteSpace(query) ? new List<StaffSearchResultEntry>() :
            await new Fm27GameGateway().QueryStaffNameAsync(query, ct);
        return await Fm27GameGateway.ReadWithBindingWarmupAsync((out bool bound) =>
            ReadSearchStaffOnMainThread(named, query, role, limit, out bound), ct);
    }

    private static TransferOffersSnapshot ReadTransferOffersEnhancedOnMainThread()
    {
        var baseSnap = ReadTransferOffersOnMainThread();
        if (baseSnap.Offers.Count > 0) return baseSnap;

        var fromInbox = ReadTransferOfferInboxEntriesOnMainThread();
        // 1. Prefer must-respond inbox correspondence (e.g. multi-bid summary mails handled via respond_inbox_message).
        if (TransferOfferRules.HasMustRespondInboxOffer(fromInbox))
        {
            return baseSnap with
            {
                Offers = TransferOfferRules.OrderOffersForDisplay(fromInbox),
                Note = "Entries with inboxMessageId are inbox messages. Use get_inbox(mode=message) for the actual choices and respond_inbox_message for the exact confirmed action. One message may cover several bids."
            };
        }

        // 2. Otherwise inspect visible Transfer Activity UI controls (actionable rows take precedence over historical inbox notices).
        var fromUi = ReadVisibleTransferOfferUiOnMainThread();
        if (fromUi.Count > 0)
            return baseSnap with { Offers = TransferOfferRules.OrderOffersForDisplay(fromUi) };

        // 3. Fall back to non-required inbox notices only when no actionable UI rows exist.
        return baseSnap with
        {
            Offers = fromInbox,
            Note = fromInbox.Count == 0 ? baseSnap.Note
                : "Entries with inboxMessageId are inbox messages. Use get_inbox(mode=message) for the actual choices and respond_inbox_message for the exact confirmed action. One message may cover several bids."
        };
    }

    private sealed record TransferActivityPlayerItem(int Index, string PlayerName, string Summary, SIRadioButton RadioButton);

    private sealed record TransferOfferUiRow(
        VisualElement Container,
        float TopY,
        Dictionary<string, SIButton> EnabledButtons,
        bool HasAnyOfferButton,
        string FeeText,
        List<string> Texts);

    private static async Task<TransferOffersSnapshot> ReadTransferActivityAcrossPlayersAsync(CancellationToken ct)
    {
        var budgetSnap = await MainThreadDispatcher.RunAsync(ReadTransferOffersOnMainThread, ct);
        var playerCount = await MainThreadDispatcher.RunAsync(() => FindTransferActivityPlayerRadiosOnMainThread().Count, ct);
        var allOffers = new List<TransferOfferEntry>();

        if (playerCount > 0)
        {
            var limit = Math.Min(playerCount, 20);
            for (var pIdx = 0; pIdx < limit; pIdx++)
            {
                ct.ThrowIfCancellationRequested();
                var selected = await MainThreadDispatcher.RunAsync(() =>
                {
                    var items = FindTransferActivityPlayerRadiosOnMainThread();
                    if (pIdx >= items.Count) return (string?)null;
                    var item = items[pIdx];
                    if (string.IsNullOrEmpty(item.PlayerName)) return null;
                    try { item.RadioButton.OnClickedOrSubmitted(); } catch { return null; }
                    return item.PlayerName;
                }, ct);
                if (selected is null) continue;

                // Wait briefly for FM27's virtualized right-hand table and button bindings to finish updating.
                List<TransferOfferEntry> playerRows = new();
                for (var wait = 0; wait < 4; wait++)
                {
                    await Task.Delay(150, ct);
                    playerRows = await MainThreadDispatcher.RunAsync(() =>
                        ReadTransferActivityRightPaneRowsOnMainThread(pIdx, selected), ct);
                    if (playerRows.Any(r => r.AvailableActions.Count > 0) ||
                        (wait >= 1 && playerRows.Count > 0 && !string.IsNullOrWhiteSpace(playerRows[0].FeeText)))
                        break;
                }
                allOffers.AddRange(playerRows);
            }
        }
        else
        {
            allOffers.AddRange(await MainThreadDispatcher.RunAsync(() =>
                ReadTransferActivityRightPaneRowsOnMainThread(-1, null), ct));
        }

        var ordered = TransferOfferRules.OrderOffersForDisplay(allOffers);
        return budgetSnap with
        {
            Offers = ordered,
            Note = ordered.Count == 0
                ? budgetSnap.Note
                : TransferOfferRules.BuildTransferActivityNote(ordered)
        };
    }

    private static List<TransferActivityPlayerItem> FindTransferActivityPlayerRadiosOnMainThread()
    {
        var items = new List<(float Y, string Name, string Summary, SIRadioButton Button)>();
        try
        {
            var screenWidth = UnityEngine.Screen.width > 0 ? (float)UnityEngine.Screen.width : 1920f;
            var maxLeftX = screenWidth * 0.45f;
            var seen = new HashSet<IntPtr>();

            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIRadioButton>() is not { } rb) continue;
                if (!seen.Add(rb.Pointer)) continue;

                var bound = rb.worldBound;
                if (bound.x > maxLeftX || bound.y < 120f) continue;

                var card = ReadTransferPlayerCard(rb);
                if (card is null) continue;
                items.Add((bound.y, card.Value.Name, card.Value.Subtitle, rb));
            }
        }
        catch { }

        return items
            .OrderBy(i => i.Y)
            .Select((item, idx) => new TransferActivityPlayerItem(idx, item.Name, item.Summary, item.Button))
            .ToList();
    }

    private static (string Name, string Subtitle)? ReadTransferPlayerCard(VisualElement radio)
    {
        // FM27 may place the name outside the radio, alongside its subtitle.
        // Never cross into a card belonging to a different player.
        var root = radio;
        var hasLabels = false;
        for (var depth = 0; depth <= 4 && root is not null; depth++, root = root.parent)
        {
            if (depth > 0 && (root.worldBound.height > 160f || CountRadioButtonsUnder(root, 2) != 1)) break;
            var labels = new List<(string Text, float Top)>();
            var pending = new Stack<VisualElement>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (node.TryCast<TextElement>() is { } label && NativeUiTableHelper.IsShown(label))
                {
                    var text = CleanLeadingSymbols(NativeUiTableHelper.ReadPlainText(label));
                    if (IsTransferActivityTabLabel(text)) return null;
                    if (text.Any(char.IsLetter)) labels.Add((text, label.worldBound.y));
                }
                for (var i = 0; i < node.childCount; i++) pending.Push(node[i]);
            }
            hasLabels |= labels.Count > 0;
            if (TransferOfferRules.ReadPlayerCard(labels) is { } card) return card;
        }
        // Keep an incomplete card's slot, so later ta:p indices cannot shift.
        return hasLabels ? (string.Empty, string.Empty) : null;
    }

    private static int CountRadioButtonsUnder(VisualElement root, int stopAt)
    {
        var count = 0;
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0 && count < stopAt)
        {
            var cur = stack.Pop();
            if (cur.TryCast<SIRadioButton>() is not null) count++;
            for (var i = 0; i < cur.childCount; i++)
                stack.Push(cur[i]);
        }
        return count;
    }

    private static string CleanLeadingSymbols(string text)
    {
        var trimmed = text.Trim();
        var i = 0;
        while (i < trimmed.Length && (char.IsSymbol(trimmed[i]) || char.IsPunctuation(trimmed[i]) || char.IsWhiteSpace(trimmed[i])))
            i++;
        return i < trimmed.Length ? trimmed[i..].Trim() : trimmed;
    }

    private static bool IsTransferActivityTabLabel(string label) =>
        label is "所有" or "转入" or "转出" or "All" or "In" or "Out" or "Incoming" or "Outgoing" or "仅限活跃" or "Active Only";

    internal static (bool Selected, string? MatchedPlayerName, int AvailableCount) SelectTransferActivityPlayerOnMainThread(
        string? expectedPlayer, int? playerIndex)
    {
        var items = FindTransferActivityPlayerRadiosOnMainThread();
        if (items.Count == 0)
            return (false, null, 0);

        TransferActivityPlayerItem? target = null;
        if (playerIndex is { } index)
        {
            if (index < 0 || index >= items.Count ||
                !TransferOfferRules.MatchesIndexedPlayer(items[index].PlayerName, expectedPlayer))
                return (false, null, items.Count);
            target = items[index];
        }
        else if (!string.IsNullOrWhiteSpace(expectedPlayer))
        {
            target = items.FirstOrDefault(i => TransferOfferRules.MatchesPlayerName(i.PlayerName, expectedPlayer));
        }

        if (target is null)
            return (false, null, items.Count);

        try
        {
            target.RadioButton.OnClickedOrSubmitted();
            return (true, target.PlayerName, items.Count);
        }
        catch
        {
            return (false, null, items.Count);
        }
    }

    private static List<TransferOfferEntry> ReadTransferOfferInboxEntriesOnMainThread()
    {
        // Inbox message IDs identify correspondence and can cover several individual bids.
        var requiresTransferResponse = GameFlowRules.IsTransferOfferBlocker(
            BindingAccess.TryReadString("continue.State"),
            BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping"));
        return NativeInboxAndTalk.ReadInboxListOnMainThread("tasks", 100).Messages
            .Where(m => (requiresTransferResponse && m.MustRespond) ||
                        m.Subject.Contains("报价", StringComparison.OrdinalIgnoreCase) ||
                        m.Subject.Contains("求租", StringComparison.OrdinalIgnoreCase) ||
                        m.Subject.Contains("租借", StringComparison.OrdinalIgnoreCase) ||
                        m.Subject.Contains("续租", StringComparison.OrdinalIgnoreCase) ||
                        m.Subject.Contains("转会", StringComparison.OrdinalIgnoreCase) ||
                        m.Subject.Contains("Offer", StringComparison.OrdinalIgnoreCase) ||
                        m.Subject.Contains("Bid", StringComparison.OrdinalIgnoreCase) ||
                        m.Subject.Contains("Loan", StringComparison.OrdinalIgnoreCase))
            .Select(m => new TransferOfferEntry
            {
                OfferId = m.MessageId,
                InboxMessageId = m.MessageId,
                Direction = "Incoming",
                OfferType = m.Subject.Contains("租", StringComparison.OrdinalIgnoreCase) || m.Subject.Contains("Loan", StringComparison.OrdinalIgnoreCase) ? "Loan" : "Transfer",
                PlayerName = m.Subject,
                Status = m.MustRespond ? "MustRespond" : "Pending",
                MustRespond = m.MustRespond
            })
            .ToList();
    }

    private static List<TransferOfferEntry> ReadVisibleTransferOfferUiOnMainThread() =>
        ReadTransferActivityRightPaneRowsOnMainThread(-1, null)
            .Where(TransferOfferRules.IsActionable)
            .ToList();

    private static bool HasOutgoingTransferHeaderBadgeOnMainThread()
    {
        try
        {
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                var bound = el.worldBound;
                if (bound.y < 180f || bound.y > 360f || bound.x < 450f) continue;
                if (el.TryCast<TextElement>() is not { } te) continue;
                var text = BindingAccess.CleanRichText(te.text ?? string.Empty).Trim();
                if (text is "出价" or "已出价" or "Offer Made" or "Bid Made" or "Contract Offered")
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static TransferActivityPlayerItem? SelectedTransferPlayer(int? index = null, string? expected = null)
    {
        var selected = FindTransferActivityPlayerRadiosOnMainThread().Where(p => p.RadioButton.value).Take(2).ToList();
        if (selected.Count != 1 || string.IsNullOrWhiteSpace(selected[0].PlayerName)) return null;
        var player = selected[0];
        if (index.HasValue && (index != player.Index ||
            !TransferOfferRules.MatchesIndexedPlayer(player.PlayerName, expected))) return null;
        return player;
    }

    private static List<TransferOfferEntry> ReadTransferActivityRightPaneRowsOnMainThread(
        int playerIndex, string? playerNameOverride)
    {
        var results = new List<TransferOfferEntry>();
        try
        {
            var hasOutgoingBadge = HasOutgoingTransferHeaderBadgeOnMainThread();
            var rows = CollectTransferOfferUiRowsOnMainThread();
            if (rows.Count == 0) return results;
            var selected = SelectedTransferPlayer(playerIndex >= 0 ? playerIndex : null, playerNameOverride);
            if (selected is null) return results;
            for (var rowIdx = 0; rowIdx < rows.Count; rowIdx++)
            {
                var row = rows[rowIdx];
                var summary = string.Join(" · ", row.Texts);
                var isLoan = summary.Contains("租", StringComparison.OrdinalIgnoreCase) ||
                             summary.Contains("Loan", StringComparison.OrdinalIgnoreCase);
                var enabledActions = row.EnabledButtons.Keys.ToList();
                var playerName = selected.PlayerName;

                var classified = TransferOfferRules.ClassifyTransferActivityRow(
                    selected.Summary,
                    row.Texts,
                    row.FeeText,
                    enabledActions,
                    hasOutgoingBadge,
                    playerName,
                    ReadTransferClubCell(row.Container));

                results.Add(new TransferOfferEntry
                {
                    OfferId = playerIndex >= 0
                        ? TransferOfferRules.BuildTransferActivityOfferId(playerIndex, rowIdx)
                        : $"ui-offer-{rowIdx}",
                    Direction = classified.Direction,
                    OfferType = isLoan ? "Loan" : "Transfer",
                    PlayerName = playerName,
                    CounterpartyClub = classified.CounterpartyClub,
                    FeeText = classified.FeeSummary,
                    Status = classified.Status,
                    MustRespond = classified.MustRespond,
                    AvailableActions = classified.AvailableActions
                });
            }
        }
        catch { }
        return results;
    }

    // UI traversal order is not column order. A clause or dash can precede
    // the club, and recycled cells must be matched by their bound row.
    private static List<string>? ReadTransferClubCell(VisualElement row)
    {
        if (NativeUiTableHelper.RowOf(row) is not { } bound ||
            bound.Table.TryCast<StreamedTable>()?.m_columns is not { } columns) return null;
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i] is not { ColumnID: "offer-club-and-transfer-type" } column) continue;
            if (column.Cells is not { } cells) return [];
            for (var j = 0; j < cells.Count; j++)
            {
                if (cells[j] is not { } cell || !NativeUiTableHelper.IsShown(cell)) continue;
                if (NativeUiTableHelper.RowOf(cell) is { } owner &&
                    owner.Table.Pointer == bound.Table.Pointer && owner.Index == bound.Index)
                    return CollectReadableTexts(cell, maxCount: 6);
            }
            return [];
        }
        return null;
    }

    private static List<TransferOfferUiRow> CollectTransferOfferUiRowsOnMainThread()
    {
        var groups = new Dictionary<string, (VisualElement Container, float TopY, Dictionary<string, SIButton> EnabledButtons, bool HasAny)>(StringComparer.Ordinal);
        try
        {
            var elements = NativeUiTableHelper.AllElements();
            var laidRowMap = new Dictionary<(IntPtr Table, int Index), VisualElement>();
            foreach (var (rowEl, table, rowIndex) in NativeUiTableHelper.LaidRows(elements))
                laidRowMap.TryAdd((table.Pointer, rowIndex), rowEl);

            foreach (var el in elements)
            {
                if (!NativeUiTableHelper.IsShown(el)) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                // Exclude bottom bulk-action bar buttons (accept-button/stall-button/reject-button/cancel-button)
                // which operate on checked rows rather than representing an individual offer row.
                if (btn.name is "accept-button" or "stall-button" or "reject-button" or "cancel-button")
                    continue;

                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                var label = NativeGameFlow.ReadButtonText(btn);
                var action = ClassifyTransferOfferButton(ev, label);
                if (action is null) continue;

                var (rowKey, container) = ResolveTransferOfferRowContainer(btn, laidRowMap);
                if (!groups.TryGetValue(rowKey, out var entry))
                {
                    entry = (container, container.worldBound.y, new Dictionary<string, SIButton>(StringComparer.OrdinalIgnoreCase), true);
                    groups[rowKey] = entry;
                }
                if (btn.enabledInHierarchy && !entry.EnabledButtons.ContainsKey(action))
                    entry.EnabledButtons[action] = btn;
            }
        }
        catch { }

        var rows = new List<TransferOfferUiRow>();
        foreach (var (_, (container, topY, enabledButtons, hasAny)) in groups.OrderBy(kv => kv.Value.TopY))
        {
            var feeText = FindTransferLinkText(container);
            var texts = CollectReadableTexts(container, maxCount: 16);
            rows.Add(new TransferOfferUiRow(container, topY, enabledButtons, hasAny, feeText, texts));
        }
        return rows;
    }

    private static (string Key, VisualElement Container) ResolveTransferOfferRowContainer(
        VisualElement btn, Dictionary<(IntPtr Table, int Index), VisualElement> laidRowMap)
    {
        var tableRow = NativeUiTableHelper.RowOf(btn);
        if (tableRow.HasValue)
        {
            var key = (tableRow.Value.Table.Pointer, tableRow.Value.Index);
            if (laidRowMap.TryGetValue(key, out var rowEl))
                return ($"tbl:{key.Pointer}:{key.Index}", rowEl);
        }

        // Walk up to the row card containing transfer-link-button (height <= 180) without climbing into the whole list.
        var candidate = btn.parent;
        VisualElement? best = null;
        for (var depth = 0; depth < 6 && candidate is not null; depth++, candidate = candidate.parent)
        {
            var b = candidate.worldBound;
            if (b.height > 200f) break;
            if (ContainsNamedElement(candidate, "transfer-link-button"))
            {
                best = candidate;
                break;
            }
            if (b.width >= 450f && b.height <= 180f)
                best = candidate;
        }
        var container = best ?? btn.parent?.parent ?? btn.parent ?? btn;
        return ($"el:{container.Pointer}", container);
    }

    private static bool ContainsNamedElement(VisualElement root, string name)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(root);
        var seen = 0;
        while (stack.Count > 0 && seen++ < 80)
        {
            var cur = stack.Pop();
            if (string.Equals(cur.name, name, StringComparison.Ordinal)) return true;
            for (var i = 0; i < cur.childCount; i++)
                stack.Push(cur[i]);
        }
        return false;
    }

    private static string FindTransferLinkText(VisualElement container)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(container);
        var seen = 0;
        while (stack.Count > 0 && seen++ < 120)
        {
            var cur = stack.Pop();
            if (string.Equals(cur.name, "transfer-link-button", StringComparison.Ordinal))
                return NativeGameFlow.ReadButtonText(cur);
            for (var i = 0; i < cur.childCount; i++)
                stack.Push(cur[i]);
        }
        return string.Empty;
    }

    private enum OfferClick { NotReady, Stale, Clicked }

    private static OfferClick TryClickTransferOfferActionRowOnMainThread(
        string op, int? targetRowIndex, int? playerIndex, string? expectedPlayer)
    {
        if (playerIndex.HasValue && SelectedTransferPlayer(playerIndex, expectedPlayer) is null)
            return OfferClick.Stale;
        var rows = CollectTransferOfferUiRowsOnMainThread();
        var key = op == "withdraw" ? "reject" : op;
        for (var index = 0; index < rows.Count; index++)
        {
            if (targetRowIndex.HasValue && index != targetRowIndex.Value) continue;
            var buttons = rows[index].EnabledButtons;
            if (!buttons.TryGetValue(key, out var btn) || !btn.enabledInHierarchy) continue;
            if (key == "reject" && TransferOfferRules.SharedButtonOperation(buttons.Keys) != op)
                return OfferClick.Stale;
            btn.SimulateButtonClick(false);
            return OfferClick.Clicked;
        }
        return OfferClick.NotReady;
    }

    internal static string? ClassifyTransferOfferButton(string eventDesc, string label)
    {
        if (eventDesc.Contains("EventFmxTransferCentreResponseAccept", StringComparison.OrdinalIgnoreCase)) return "accept";
        if (eventDesc.Contains("EventFmxTransferCentreResponseCancelReject", StringComparison.OrdinalIgnoreCase)) return "reject";
        if (eventDesc.Contains("EventFmxTransferCentreResponseStall", StringComparison.OrdinalIgnoreCase)) return "stall";
        if (eventDesc.Contains("EventFmxTransferCentreResponseNegotiate", StringComparison.OrdinalIgnoreCase)) return "negotiate";

        if (label.Contains("接受报价", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Accept Offer", StringComparison.OrdinalIgnoreCase)) return "accept";
        if (label.Contains("拒绝报价", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Reject Offer", StringComparison.OrdinalIgnoreCase)) return "reject";
        if (label.Contains("谈判报价", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Negotiate Offer", StringComparison.OrdinalIgnoreCase)) return "negotiate";
        if (label.Contains("拖延", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Stall", StringComparison.OrdinalIgnoreCase)) return "stall";
        return null;
    }

    private static List<string> CollectReadableTexts(VisualElement root, int maxCount)
    {
        var texts = new List<string>();
        var queue = new Queue<VisualElement>();
        queue.Enqueue(root);
        while (queue.Count > 0 && texts.Count < maxCount)
        {
            var cur = queue.Dequeue();
            if (cur.TryCast<TextElement>() is { } te)
            {
                var t = BindingAccess.CleanRichText(te.text ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(t) && t.Length <= 80 && !texts.Contains(t, StringComparer.OrdinalIgnoreCase))
                    texts.Add(t);
            }
            for (var i = 0; i < cur.childCount; i++)
                queue.Enqueue(cur[i]);
        }
        return texts;
    }

    // ==================== Real Writers: Transfers, Contracts, Staff ====================

    public static async Task<GameActionApplyResult> ExecuteRealTransferOrLoanBidAsync(ActionStep step, CancellationToken ct)
    {
        var bidType = step.Parameters.GetValueOrDefault("bidType", "transfer").Trim().ToLowerInvariant();
        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var playerName = step.Parameters.GetValueOrDefault("playerName");
        long? fee = long.TryParse(step.Parameters.GetValueOrDefault("fee"), out var f) ? f : null;
        if (step.Parameters.ContainsKey("clauses") || step.Parameters.ContainsKey("wagePercent"))
            return RejectRecruitment("Specifying loan wage contributions or custom clauses requires the native offer editor.");

        const string FreeAgentUnknown = "freeAgentUnknown: FM27 could not confirm from the recruitment database whether this player is unattached. Run search_database(free_agent=true) first, or use propose_contract_offer(operation=start_free_agent).";
        var target = await VerifyRecruitmentTargetAsync(playerId, playerName, ct);
        if (target.Player is null)
            return RejectRecruitment($"Could not verify the supplied player ID and name in FM27. {FreeAgentUnknown}");
        if (target.Player.IsRetired == true)
            return RejectRecruitment($"'{target.Player.Name}' is retired in FM27.");
        if (target.IsFreeAgent == true)
            return RejectRecruitment($"'{target.Player.Name}' has no club. Use propose_contract_offer with operation=start_free_agent, player_id={playerId}, and the verified player name.");
        // Unconfirmed free-agent status is not a reason to stop, but every later failure has to say so.
        var freeAgentNote = target.IsFreeAgent is null ? $" {FreeAgentUnknown}" : string.Empty;

        if (await MainThreadDispatcher.RunAsync(() => NativeGameFlow.ReadActiveDialogOnMainThread()?.IsOpen == true ||
            IsOfferScreenOpenOnMainThread(), ct))
            return RejectRecruitment("Resolve the existing dialog or offer editor before opening a new offer.");

        if (!await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, target.Player.Name, ct))
            return RejectRecruitment($"Could not open the verified profile for '{target.Player.Name}'.{freeAgentNote}");

        // Best effort: give the opened profile a moment to bind its own action menus. A profile whose name element
        // differs (external players, localized names) must not fail the bid, so the result is deliberately ignored.
        await NativeFormAndPersonHelper.WaitForPlayerProfileAsync(target.Player.Name, ct);

        var (invoked, detail) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
            RecruitmentMenuRules.TransferBidActionIds, RecruitmentMenuRules.TransferBidFallbackKeywords, ct, personId: playerId);
        if (!invoked && detail == "FM27 returned no enabled entries in the menu.")
            (invoked, detail) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                RecruitmentMenuRules.TransferBidActionIds, RecruitmentMenuRules.TransferBidFallbackKeywords, ct,
                personId: playerId, verifiedShortcut: true);
        if (!invoked)
            return RejectRecruitment($"FM27 did not expose an offer for '{target.Player.Name}'. {detail}{freeAgentNote}");

        var tab = bidType == "loan" ? "loan-offer-button" : "transfer-offer-button";
        var opened = await WaitForBidFormAsync(ct);
        if (!opened)
            return await BidUnavailableAsync($"FM27 did not open an offer form for '{target.Player.Name}'.", ct, freeAgentNote);

        await MainThreadDispatcher.RunAsync(() => ClickButtonWithName(tab), ct);
        if (!await WaitForBidFormAsync(ct))
            return await BidUnavailableAsync($"FM27 did not open the requested {bidType} offer.", ct, freeAgentNote);

        if (fee.HasValue)
        {
            var entered = await MainThreadDispatcher.RunAsync(() =>
                FindBidFeeOnMainThread() is { } box && NativeFormAndPersonHelper.SetComboboxLongOnMainThread(box, fee.Value), ct);
            if (!entered)
                return await BidUnavailableAsync("FM27 did not expose an editable offer fee.", ct, freeAgentNote);
        }

        var prepared = await PollBidAsync(() =>
        {
            var displayed = ReadBidFeeOnMainThread();
            return (fee is null || displayed == fee) && FindBidSendOptionOnMainThread() is not null;
        }, ct);
        if (!prepared)
            return await BidUnavailableAsync("The offer editor did not show the requested fee and an enabled Send Offer action.", ct, freeAgentNote);

        var submitted = await MainThreadDispatcher.RunAsync(() =>
            (fee is null || ReadBidFeeOnMainThread() == fee) &&
            NativeGameFlow.ReadActiveDialogOnMainThread()?.IsOpen != true &&
            FindBidSendOptionOnMainThread() is { } send &&
            NativeUiTableHelper.ClickButton(send), ct);
        if (!submitted)
            return await BidUnavailableAsync("FM27 did not accept the verified offer submission.", ct, freeAgentNote);

        var acknowledged = await PollBidAsync(() => FindBidExitOptionOnMainThread() is not null &&
            FindBidSendOptionOnMainThread() is null, ct);
        if (acknowledged)
        {
            await MainThreadDispatcher.RunAsync(() => NativeGameFlow.ReadActiveDialogOnMainThread()?.IsOpen != true &&
                FindBidSendOptionOnMainThread() is null && FindBidExitOptionOnMainThread() is { } close &&
                NativeUiTableHelper.ClickButton(close), ct);
        }
        var dialog = acknowledged ? null : await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct);
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = acknowledged ? VerificationStatus.Applied : VerificationStatus.PendingInGame,
            ReadbackAfter = acknowledged ? $"FM27 offer acknowledgment; fee={fee}" : dialog?.Title,
            Message = acknowledged ? $"FM27 acknowledged the {bidType} bid for '{target.Player.Name}'."
                : $"The {bidType} bid for '{target.Player.Name}' was submitted. Check the transfer activity or the active dialog before retrying."
        };
    }

    private static Task<bool> WaitForBidFormAsync(CancellationToken ct) =>
        PollBidAsync(() => IsOfferScreenOpenOnMainThread() &&
            (FindBidFeeOnMainThread() is not null || FindBidSendOptionOnMainThread() is not null), ct);

    private static async Task<bool> PollBidAsync(Func<bool> check, CancellationToken ct)
    {
        var deadline = Environment.TickCount64 + 9_000;
        do
        {
            if (await MainThreadDispatcher.RunAsync(check, ct)) return true;
            if (await MainThreadDispatcher.RunAsync(() => NativeGameFlow.ReadActiveDialogOnMainThread()?.IsOpen == true, ct))
                return false;
            await Task.Delay(200, ct);
        }
        while (Environment.TickCount64 < deadline);
        return false;
    }

    private static async Task<GameActionApplyResult> BidUnavailableAsync(string message, CancellationToken ct, string extraNote = "")
    {
        var (dialog, fee, ready, detail) = await MainThreadDispatcher.RunAsync(() =>
            (NativeGameFlow.ReadActiveDialogOnMainThread(), ReadBidFeeOnMainThread(), FindBidSendOptionOnMainThread() is not null, DescribeBidOnMainThread()), ct);
        return RejectRecruitment((dialog is { IsOpen: true }
            ? $"{message} FM27 dialog: {dialog.Title} {dialog.Body}"
            : $"{message} Native fee: {fee?.ToString() ?? "unavailable"}, send available: {ready}. {detail}") + extraNote);
    }

    private static FM.UI.Widgets.FMCombobox? FindBidFeeOnMainThread()
    {
        if (BindingAccess.Bindings is not { } bindings) return null;
        return NativeUiTableHelper.AllElements().Where(element => element.name == "combobox" &&
            NativeUiTableHelper.IsShown(element) && element.enabledInHierarchy)
            .Select(element => element.TryCast<FM.UI.Widgets.FMCombobox>())
            .Where(box => box?.m_numericInput is not null)
            .FirstOrDefault(box =>
            {
                var validation = box!.m_validationKey;
                return bindings.Exists(ref validation);
            });
    }

    private static decimal? ReadBidFeeOnMainThread()
    {
        if (FindBidFeeOnMainThread() is not { m_numericInput: not null } box) return null;
        var enteredNumber = box.m_numericInput.value;
        var visible = new Queue<VisualElement>();
        visible.Enqueue(box);
        while (visible.Count > 0)
        {
            var element = visible.Dequeue();
            if (!NativeUiTableHelper.IsShown(element)) continue;
            if (element.TryCast<TextElement>() is { text: { } text } &&
                ReadSearchUpperValue(BindingAccess.CleanRichText(text)) is { } amount)
                return amount;
            for (var i = 0; i < element.hierarchy.childCount; i++)
                visible.Enqueue(element.hierarchy.ElementAt(i));
        }

        // With the full fee recorded by the native editor, the quote's total also confirms the focus-out commit.
        foreach (var element in NativeUiTableHelper.AllElements())
            if (element.name == "Text_TotalCostValue" && NativeUiTableHelper.IsShown(element) &&
                ReadSearchUpperValue(NativeGameFlow.ReadButtonText(element)) == enteredNumber)
                return enteredNumber;
        return null;
    }

    private static SIButton? FindBidSendOptionOnMainThread() => FindBidButtonOnMainThread(exit: false);

    private static SIButton? FindBidExitOptionOnMainThread() => FindBidButtonOnMainThread(exit: true);

    private static SIButton? FindBidButtonOnMainThread(bool exit)
    {
        var elements = NativeUiTableHelper.AllElements();
        return TransferBidRules.SelectButton(ReadBidButtons(elements), IsOfferScreenOpenOnMainThread(elements), exit);
    }

    private static IEnumerable<(SIButton Button, string Text, bool Enabled)> ReadBidButtons(List<VisualElement> elements)
    {
        foreach (var el in elements)
        {
            if (el.name != "StandardButton" || el.TryCast<SIButton>() is not { } button ||
                !NativeUiTableHelper.IsShown(button) ||
                !NativeGameFlow.DescribeButtonEvents(button).Contains("SpeakToAction", StringComparison.OrdinalIgnoreCase))
                continue;
            yield return (button, NativeGameFlow.ReadButtonText(button), button.enabledInHierarchy);
        }
    }

    private static string DescribeBidOnMainThread()
    {
        var elements = NativeUiTableHelper.AllElements();
        var actions = ReadBidButtons(elements).Take(8).Select(x => $"{x.Text} (enabled={x.Enabled})");
        var hints = elements.Select(e => e.TryCast<TextElement>()).Where(e => e is not null && NativeUiTableHelper.IsShown(e))
            .Select(NativeUiTableHelper.ReadPlainText).Where(t => t.Length is > 0 and <= 400 &&
                BidHintKeywords.Any(key => t.Contains(key, StringComparison.OrdinalIgnoreCase))).Distinct().Take(5);
        return $"Offer editor: {IsOfferScreenOpenOnMainThread(elements)}. Native actions: [{string.Join(", ", actions)}]. " +
            $"Visible text: [{string.Join(" | ", hints)}]. Check the form before leaving. A missing button alone does not establish a closed transfer window.";
    }

    private static readonly string[] BidHintKeywords =
        ["财政公平", "财务公平", "上限", "无法", "不足", "转会窗", "预算", "financial fair play", "limit", "cannot", "budget", "transfer window"];

    public static async Task<GameActionApplyResult> ExecuteRealPlayerTransferStatusAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var expectedName = step.Parameters.GetValueOrDefault("expectedCurrent");

        if (op is "transfer_list" or "unlist" or "loan_list" or "offer_to_clubs")
        {
            if (playerId is not > 0) return Fail("A positive player ID is required.");
            long? price = long.TryParse(step.Parameters.GetValueOrDefault("askingPrice"), out var amount) ? amount : null;
            return await ChangePlayerMarketStatusAsync(playerId.Value, expectedName, op, price, ct);
        }

        if (op is "release_free" or "mutual_termination")
        {
            if (playerId is not > 0 || string.IsNullOrWhiteSpace(expectedName))
                return Fail("Contract release requires a player ID and the exact current name.");
            return await RequestPlayerReleaseAsync(playerId.Value, expectedName.Trim(), op, ct);
        }

        var opened = await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, expectedName, ct);
        if (!opened)
            return Fail($"Could not open player profile for playerId={playerId}.");

        var (actionIds, keywords, confirm) = op switch
        {
            "recall_loan" => (new[] { "PersonRecallFromLoan", "RecallFromLoan" }, new[] { "召回", "Recall from Loan" }, true),
            "terminate_loan" => (new[] { "PersonTerminateLoan", "TerminateLoan" }, new[] { "终止租借", "Terminate Loan" }, true),
            _ => (Array.Empty<string>(), Array.Empty<string>(), false)
        };

        var (ok, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(actionIds, keywords, ct, confirmDialogAfter: confirm);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Executed '{op}' via {matched}." : $"Could not execute '{op}': {matched}"
        };
    }

    // Profile actions are single-shot. PressButton's fallback queue is unsafe after an invocation exception.
    private static PersonMenuResult InvokeContractProfileButton(int? playerId, string[] actions, string[] labels)
    {
        if (playerId is not { } id || NativeContextMenuHelper.FindPersonMenuOnMainThread(id) is null ||
            NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true })
            return new(false, "No verified, unblocked profile.");
        var button = actions.Select(FindButtonWithEvent).FirstOrDefault(candidate => candidate != null);
        if (button is null)
        {
            var matches = NativeUiTableHelper.AllElements()
                .Where(element => NativeUiTableHelper.IsShown(element) && element.enabledInHierarchy)
                .Select(element => element.TryCast<SIButton>())
                .Where(candidate => candidate is not null && labels.Contains(NativeGameFlow.ReadButtonText(candidate).Trim()))
                .Take(2).ToList();
            if (matches.Count != 1) return new(false, "No unique contract button.");
            button = matches[0];
        }
        const string detail = "player profile contract action";
        try { button!.SimulateButtonClick(true); return new(true, detail); }
        catch { return new(false, detail) { InvocationFailed = true }; }
    }

    private static GameActionApplyResult UncertainContractInvocation(ActionStep step, string detail) => new()
    {
        Submitted = true, ObservedStatus = VerificationStatus.Unverified, ReadbackUnsupported = true,
        Evidence = ActionReceiptEvidence.Contract(step, reason: "invocationFailed"),
        NextAction = "get_game_flow_state",
        Message = $"The native handler for '{detail}' may have run before an exception. Check the dialog and contract panel. Do not retry."
    };

    public static async Task<GameActionApplyResult> ExecuteRealContractOfferAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var playerName = step.Parameters.GetValueOrDefault("playerName");
        long? wage = long.TryParse(step.Parameters.GetValueOrDefault("wage"), out var w) ? w : null;
        int? lengthYears = int.TryParse(step.Parameters.GetValueOrDefault("lengthYears"), out var ly) ? ly : null;
        var playingTime = step.Parameters.GetValueOrDefault("playingTime");

        if (step.Parameters.ContainsKey("staffId"))
            return await ExecuteStaffContractAsync(step, ct);

        if (await MainThreadDispatcher.RunAsync(() => ReadStaffPanel(NativeUiTableHelper.AllElements(), null) != null, ct))
            return RejectRecruitment("A staff negotiation is open. Read contract_negotiation and use the staff identity.");

        if (op == "start_free_agent")
        {
            if (await MainThreadDispatcher.RunAsync(() => NativeGameFlow.ReadActiveDialogOnMainThread()?.IsOpen == true ||
                IsNegotiationPanelOpen(ReadContractNegotiationOnMainThread(null)), ct))
                return RejectRecruitment("Resolve the active FM27 dialog or open contract negotiation panel before opening another.");

            var target = await VerifyRecruitmentTargetAsync(playerId, playerName, ct);
            if (target.Player is null)
                return RejectRecruitment("FM27 could not verify the supplied player ID and name.");
            if (target.Player.IsRetired == true)
                return RejectRecruitment($"'{target.Player.Name}' is retired in FM27 and cannot start a playing contract.");
            if (target.IsFreeAgent != true)
                return RejectRecruitment("FM27 could not verify that this player is unattached.");
            if (target.Player.CanBeOfferedContract == false)
                return RejectRecruitment($"FM27 currently marks '{target.Player.Name}' as ineligible for a contract offer.");
            if (!await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, target.Player.Name, ct))
                return RejectRecruitment($"Could not open the verified profile for '{target.Player.Name}'.");

            string[] actions = ["PersonApproachToSign", "PersonOfferContract"];
            string[] labels = ["接洽签约", "接触签约", "提供合同", "Approach to Sign", "Offer Contract"];
            var menu = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                actions, labels, ct, personId: playerId);
            if (menu.CanTryRenewalFallback && menu.MatchedEntry == "FM27 returned no enabled entries in the menu.")
                menu = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                    actions, labels, ct, personId: playerId, verifiedShortcut: true);
            if (menu.CanTryRenewalFallback && await NativeFormAndPersonHelper.WaitForPlayerProfileAsync(target.Player.Name, ct))
                menu = await MainThreadDispatcher.RunAsync(() => InvokeContractProfileButton(playerId, actions, labels), ct);
            if (menu.InvocationFailed) return UncertainContractInvocation(step, menu.MatchedEntry);
            var (invoked, detail) = menu;
            if (!invoked)
                return RejectRecruitment($"FM27 did not expose an enabled contract approach for '{target.Player.Name}'. {detail}");

            var approachConfirmed = false;
            string? pendingDialog = null;
            var deadline = Environment.TickCount64 + 12_000;
            do
            {
                var state = await MainThreadDispatcher.RunAsync(() =>
                {
                    var dialog = NativeGameFlow.ReadActiveDialogOnMainThread();
                    if (dialog is { IsOpen: true } && !approachConfirmed &&
                        ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog(dialog) &&
                        NativeGameFlow.TryAnswerDialogOnMainThread("primary", null))
                    {
                        approachConfirmed = true;
                        return (Negotiation: (ContractNegotiationSnapshot?)null, Dialog: (string?)null);
                    }

                    return (Negotiation: ReadContractNegotiationOnMainThread(null),
                        Dialog: dialog is { IsOpen: true } ? dialog.Title : null);
                }, ct);
                if (state.Negotiation is { } negotiation && IsNegotiationPanelOpen(negotiation) &&
                    ContractNegotiationRules.MatchesTarget(negotiation, target.Player.PlayerId, target.Player.Name))
                {
                    RecordContractProposal(step, op, submitted: false, observedPlayerName: negotiation.PlayerName);
                    return new GameActionApplyResult
                    {
                        Submitted = true, ObservedStatus = VerificationStatus.Applied,
                        Evidence = ActionReceiptEvidence.Contract(step, negotiation),
                        ReadbackAfter = negotiation.Stage,
                        Message = $"Opened contract negotiations for '{target.Player.Name}' ({negotiation.Stage}). Contract terms require a separate action."
                    };
                }
                pendingDialog = state.Dialog;
                await Task.Delay(250, ct);
            }
            while (Environment.TickCount64 < deadline);

            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = pendingDialog is null ? VerificationStatus.Unverified : VerificationStatus.PendingInGame,
                ReadbackAfter = pendingDialog,
                Message = pendingDialog is null
                    ? $"Started '{detail}' for '{target.Player.Name}'. Check get_transfers_and_contracts(section=contract_negotiation) for the resulting stage."
                    : $"Started the approach for '{target.Player.Name}'. FM27 is waiting on its dialog '{pendingDialog}'."
            };
        }

        if (op is "start_renewal" or "ask_agent")
        {
            if (op == "start_renewal")
            {
                var verified = await Fm27GameGateway.ReadWithBindingWarmupAsync(
                    (out bool bound) => GameStateReader.VerifiedContractPlayer(playerId, playerName, out bound), ct);
                if (verified == null)
                    return RejectRecruitment("Cannot verify a unique player for this renewal. Check the exact name and positive ID in get_squad.");
                (playerId, playerName) = verified.Value;
                step = step with { TargetPlayerId = playerId };
            }
            var playerLabel = playerName ?? playerId?.ToString() ?? "the player";
            var confirmPressed = false;
            var detail = op == "ask_agent" ? "ask agent" : "start renewal";

            if (op == "start_renewal")
            {
                // Idempotency / resume: an already open negotiation panel for THIS player needs no new trigger,
                // whereas a panel open for ANOTHER player must be rejected instead of misreported.
                var pre = await Fm27GameGateway.ReadWithBindingWarmupAsync((out bool bound) =>
                {
                    var existing = ReadContractNegotiationOnMainThread(null, out bound);
                    if (IsNegotiationPanelOpen(existing))
                    {
                        if (!ContractNegotiationRules.MatchesTarget(existing, playerId, playerName))
                            return (AlreadyActive: false, OtherPlayer: string.IsNullOrWhiteSpace(existing.PlayerName) ? "unknown" : existing.PlayerName,
                                Existing: (ContractNegotiationSnapshot?)existing, ConfirmPressed: false);
                        return (AlreadyActive: true, OtherPlayer: (string?)null, Existing: (ContractNegotiationSnapshot?)existing, ConfirmPressed: false);
                    }

                    var dialog = NativeGameFlow.ReadActiveDialogOnMainThread();
                    var pressed = ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog(dialog) &&
                                  playerId is { } id && NativeContextMenuHelper.FindPersonMenuOnMainThread(id) != null &&
                                  NativeGameFlow.TryAnswerDialogOnMainThread("primary", null);
                    return (AlreadyActive: false, OtherPlayer: (string?)null, Existing: (ContractNegotiationSnapshot?)null, ConfirmPressed: pressed);
                }, ct);

                if (!string.IsNullOrWhiteSpace(pre.OtherPlayer))
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Rejected,
                        Evidence = ActionReceiptEvidence.Contract(step, pre.Existing),
                        ReadbackAfter = pre.Existing?.Stage,
                        Message = $"Cannot start renewal for '{playerLabel}': another contract negotiation panel is currently open for '{pre.OtherPlayer}' ({pre.Existing?.Stage}, actions: [{string.Join(", ", pre.Existing?.AvailableActions ?? new List<string>())}]). Finish or walk_away from that negotiation first."
                    };
                }

                if (pre.AlreadyActive && pre.Existing is not null)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false, AlreadyConfigured = true,
                        ObservedStatus = VerificationStatus.Applied,
                        Evidence = ActionReceiptEvidence.Contract(step, pre.Existing),
                        ReadbackAfter = pre.Existing.Stage,
                        Message = $"Contract negotiations are already open for '{playerLabel}' ({pre.Existing.Stage}{FormatContractDetailsSuffix(pre.Existing)}). {pre.Existing.NextAction}"
                    };
                }
                confirmPressed = pre.ConfirmPressed;
                if (!confirmPressed && await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct) is { IsOpen: true } existingDialog)
                    return RejectRecruitment("Resolve the existing dialog before starting a renewal.") with
                    {
                        Evidence = ActionReceiptEvidence.Contract(step, dialogKey: existingDialog.DialogKey, reason: "dialogOpen"),
                        NextAction = "get_game_flow_state"
                    };
            }

            var skipTrigger = op == "start_renewal" && confirmPressed;
            if (!skipTrigger)
            {
                var opened = await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, playerName, ct);
                if (!opened)
                    return Fail($"Could not open profile for '{playerName ?? playerId?.ToString()}'.");
                if (!string.IsNullOrWhiteSpace(playerName))
                    await NativeFormAndPersonHelper.WaitForPlayerProfileAsync(playerName, ct);

                var (ids, kws) = op == "ask_agent"
                    ? (new[] { "AskAgentAboutAvailability", "PersonAskAgent" }, new[] { "询问经纪人", "Ask Agent" })
                    : (new[] { "PersonOfferContract", "PersonApproachToSign" }, new[] { "开始合同协商", "提供新合同", "提供合同", "Offer New Contract", "Enter Contract Negotiations", "Approach to Sign" });

                var verifiedSquadId = op == "start_renewal" ? playerId : null;
                var menu = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(ids, kws, ct, personId: verifiedSquadId);
                if (menu.CanTryRenewalFallback && verifiedSquadId is not null)
                    menu = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                        ids, kws, ct, personId: verifiedSquadId, verifiedShortcut: true);
                if (menu.CanTryRenewalFallback && verifiedSquadId is not null)
                {
                    var profile = await MainThreadDispatcher.RunAsync(() => InvokeContractProfileButton(verifiedSquadId, ids, kws), ct);
                    if (profile.Ok || profile.InvocationFailed) menu = profile;
                }
                if (menu.InvocationFailed) return UncertainContractInvocation(step, menu.MatchedEntry);
                if (!menu.Ok && verifiedSquadId is { } id)
                {
                    if (menu.HasFutureTransfer || menu.Disabled is { } disabled && disabled.PersonId == id)
                    {
                        var reason = menu.HasFutureTransfer ? "futureTransfer" : "menuDisabled";
                        return RejectRecruitment($"FM27 did not enable renewal for '{playerLabel}'. {menu.MatchedEntry}") with
                        {
                            Evidence = ActionReceiptEvidence.Contract(step, reason: reason),
                            ReadbackBefore = menu.Disabled is { } entry ? $"{entry.Path} [{entry.Action}] enabled=false" : null
                        };
                    }
                    var header = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, ct);
                    return Fail($"FM27 did not expose a renewal action in the verified menu for '{playerLabel}' on {header.CurrentDate} ({header.ContinueFlowState}). {menu.MatchedEntry}");
                }
                if (!menu.Ok) return Fail($"Could not start '{op}': {menu.MatchedEntry}");
                detail = menu.MatchedEntry;
            }

            // Poll until FM27 really shows the negotiation panel or an active conversation, auto-confirming
            // the native 「开始合同协商？」 modal on the way. Never report Applied blindly.
            ContractNegotiationSnapshot? openedNegotiation = null;
            var negotiationActive = false;
            string? negotiationStage = null;
            var conversationActive = false;
            string? conversationType = null;
            ActiveDialogSnapshot? blockingDialog = null;

            var deadline = Environment.TickCount64 + 10_000;
            do
            {
                var state = await MainThreadDispatcher.RunAsync(() =>
                {
                    var dialog = NativeGameFlow.ReadActiveDialogOnMainThread();
                    if (op == "start_renewal" && !confirmPressed &&
                        ContractNegotiationDialogRules.IsStartContractNegotiationConfirmDialog(dialog) &&
                        NativeGameFlow.TryAnswerDialogOnMainThread("primary", null))
                    {
                        confirmPressed = true;
                        return (Negotiation: (ContractNegotiationSnapshot?)null, NegotiationActive: false, Stage: (string?)null,
                            ConversationActive: false, ConversationType: (string?)null, Dialog: (ActiveDialogSnapshot?)null);
                    }

                    var negotiation = ReadContractNegotiationOnMainThread(null);
                    var isNegOpen = IsNegotiationPanelOpen(negotiation);
                    var convActive = false;
                    string? convType = null;
                    if (!isNegOpen)
                    {
                        var conv = NativeInboxAndTalk.ReadActiveConversationOnMainThread();
                        // Never misclassify contract negotiation SpeakToAction buttons as a generic PlayerChat.
                        var convIsContractPanel = conv.IsActive && conv.Options.Count > 0 &&
                            conv.Options.Any(o => ContractNegotiationRules.IsContractActionLabel(o.Text));
                        if (convIsContractPanel)
                        {
                            isNegOpen = true;
                        }
                        else if (conv.IsActive)
                        {
                            convActive = true;
                            convType = conv.ConversationType;
                        }
                    }
                    return (Negotiation: negotiation, NegotiationActive: isNegOpen, Stage: negotiation.Stage,
                        ConversationActive: convActive, ConversationType: convType, Dialog: dialog);
                }, ct);

                openedNegotiation = state.Negotiation;
                negotiationActive = state.NegotiationActive;
                negotiationStage = state.Stage;
                conversationActive = state.ConversationActive;
                conversationType = state.ConversationType;
                blockingDialog = state.Dialog is { IsOpen: true } ? state.Dialog : null;

                if (conversationActive || negotiationActive && openedNegotiation?.PlayerId > 0) break;
                await Task.Delay(250, ct);
            }
            while (Environment.TickCount64 < deadline);

            if (negotiationActive && (openedNegotiation == null ||
                !ContractNegotiationRules.MatchesTarget(openedNegotiation, playerId, playerName)))
                return new GameActionApplyResult
                {
                    Submitted = true, ObservedStatus = VerificationStatus.Unverified,
                    ReadbackAfter = openedNegotiation?.PlayerName,
                    Message = $"Cannot verify the open player report for '{playerLabel}'. Check contract_negotiation before proceeding."
                };
            if (negotiationActive && openedNegotiation is not null)
            {
                RecordContractProposal(step, op, submitted: false, finalizedOverride: false,
                    observedPlayerName: string.IsNullOrWhiteSpace(openedNegotiation.PlayerName) ? playerName : openedNegotiation.PlayerName,
                    wageText: openedNegotiation.WageText,
                    contractLength: openedNegotiation.ContractLength,
                    agentComment: openedNegotiation.AgentComment);
            }

            var outcome = ContractNegotiationDialogRules.EvaluateStartRenewalOutcome(
                negotiationActive, negotiationStage, blockingDialog,
                conversationActive, conversationType, playerLabel, detail);

            var enrichedMessage = negotiationActive && openedNegotiation is not null
                ? $"Opened contract negotiations for '{(string.IsNullOrWhiteSpace(openedNegotiation.PlayerName) ? playerLabel : openedNegotiation.PlayerName)}' ({openedNegotiation.Stage}{FormatContractDetailsSuffix(openedNegotiation)}). {openedNegotiation.NextAction}"
                : outcome.Message;

            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = outcome.Status,
                ReadbackAfter = outcome.ReadbackAfter,
                Evidence = ActionReceiptEvidence.Contract(step, openedNegotiation, blockingDialog?.DialogKey),
                NextAction = blockingDialog is null ? null : "get_game_flow_state",
                Message = enrichedMessage
            };
        }

        // Operations on an already-open contract negotiation panel: set_promises, submit_offer, finalize, walk_away.
        // Never fall back to bare ClickButtonWithEvent("SpeakToAction"), because FM27 assigns SpeakToActionEventContext
        // to every right-hand negotiation button (推荐条款, 确认协议, 取消协商, 退出会谈, 调整预算).
        var preState = await Fm27GameGateway.ReadWithBindingWarmupAsync((out bool bound) =>
            (Dialog: NativeGameFlow.ReadActiveDialogOnMainThread(), Any: ReadContractNegotiationOnMainThread(null, out bound)), ct);

        if (preState.Dialog is { IsOpen: true })
        {
            var note = ContractNegotiationDialogRules.FormatDialogBlockedNote(preState.Dialog);
            return new GameActionApplyResult
            {
                Submitted = false, ObservedStatus = VerificationStatus.Rejected,
                NextAction = "get_game_flow_state",
                Evidence = ActionReceiptEvidence.Contract(step, preState.Any, preState.Dialog.DialogKey, "dialogOpen"),
                ReadbackAfter = preState.Dialog.Title,
                Message = $"Cannot execute contract '{op}' while modal dialog '{preState.Dialog.Title}' is open. {note}"
            };
        }

        if (!IsNegotiationPanelOpen(preState.Any))
        {
            if (op == "finalize" && preState.Any.Stage == "Submitted" &&
                ContractNegotiationRules.MatchesTarget(preState.Any, playerId, playerName))
            {
                return new GameActionApplyResult
                {
                    Submitted = false, AlreadyConfigured = true,
                    ObservedStatus = VerificationStatus.Applied,
                    Evidence = ActionReceiptEvidence.Contract(step, preState.Any),
                    ReadbackAfter = "Submitted",
                    Message = preState.Any.Note ?? "Contract offer was already finalized and submitted. Advance 1-4 in-game days to receive the player's signing confirmation in inbox."
                };
            }

            return RejectRecruitment($"No contract negotiation panel is open for '{op}'. Check get_game_flow_state. For an accepted transfer, verify the original inbox message and its negotiation action before reopening. Do not repeat the bid.");
        }

        if (!ContractNegotiationRules.MatchesTarget(preState.Any, playerId, playerName))
        {
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Rejected,
                Evidence = ActionReceiptEvidence.Contract(step, preState.Any),
                ReadbackAfter = preState.Any.Stage,
                Message = preState.Any.PlayerId == null
                    ? "Cannot verify the player ID on the open contract panel. Keep it open and read contract_negotiation without navigation."
                    : $"Cannot execute '{op}' for '{playerName}' (ID {playerId}). The panel shows '{preState.Any.PlayerName}' (ID {preState.Any.PlayerId}, {preState.Any.Stage})."
            };
        }

        var activePlayer = preState.Any.PlayerName;
        playerId ??= preState.Any.PlayerId;
        step = step with { TargetPlayerId = playerId };

        ContractNegotiationSnapshot? CurrentPlayerPanel() =>
            NativeGameFlow.ReadActiveDialogOnMainThread() is not { IsOpen: true } &&
            ReadContractNegotiationOnMainThread(null) is { } latest && IsNegotiationPanelOpen(latest) &&
            ContractNegotiationRules.MatchesTarget(latest, playerId, activePlayer) ? latest : null;

        bool StillSamePlayer() => CurrentPlayerPanel() != null;

        if (op == "walk_away")
        {
            var clickedExit = await MainThreadDispatcher.RunAsync(() =>
            {
                if (!StillSamePlayer()) return (Ok: false, Label: (string?)null);
                if (ClickContractActionButtonOnMainThread(ContractActionKind.ExitTalks, out var label) ||
                    ClickContractActionButtonOnMainThread(ContractActionKind.CancelNegotiation, out label))
                    return (Ok: true, Label: label);
                if (ClickButtonWithEvent("EventFmxExitNegotiations")) return (Ok: true, Label: "EventFmxExitNegotiations");
                if (ClickButtonWithEvent("EventFmxWithdrawContractNegotiationProcess")) return (Ok: true, Label: "EventFmxWithdrawContractNegotiationProcess");
                return (Ok: false, Label: (string?)null);
            }, ct);

            if (!clickedExit.Ok)
                return Fail($"Could not find an exit/cancel button on the contract negotiation panel (available actions: [{string.Join(", ", preState.Any.AvailableActions)}]).");

            ActiveDialogSnapshot? modalAfterExit = null;
            var stillOpen = true;
            var exitDeadline = Environment.TickCount64 + 2_500;
            do
            {
                await Task.Delay(250, ct);
                var check = await MainThreadDispatcher.RunAsync(() =>
                {
                    var d = NativeGameFlow.ReadActiveDialogOnMainThread();
                    var still = IsNegotiationPanelOpen(ReadContractNegotiationOnMainThread(null));
                    return (Dialog: d, StillOpen: still);
                }, ct);

                modalAfterExit = check.Dialog is { IsOpen: true } ? check.Dialog : null;
                stillOpen = check.StillOpen;

                if (modalAfterExit is not null)
                {
                    // Do NOT silently destroy an existing pending offer when FM27 asks "你是否也想撤回之前的报价?".
                    if (ContractNegotiationRules.IsStopNegotiationWithdrawDialog(modalAfterExit))
                    {
                        var buttons = modalAfterExit.Buttons is { Count: > 0 } ? string.Join("/", modalAfterExit.Buttons) : "是/否";
                        return new GameActionApplyResult
                        {
                            Submitted = true,
                            ObservedStatus = VerificationStatus.PendingInGame,
                            Evidence = ActionReceiptEvidence.Contract(step, preState.Any, modalAfterExit.DialogKey, "withdrawDecision"),
                            NextAction = "get_game_flow_state",
                            ReadbackAfter = modalAfterExit.Title,
                            Message = $"Clicked '{clickedExit.Label}', and FM27 opened '{modalAfterExit.Title}' ({modalAfterExit.Body}; buttons: {buttons}). Call respond_dialog(action=\"primary\") to withdraw the previous offer or respond_dialog(action=\"secondary\") to exit while keeping the previous offer."
                        };
                    }

                    return new GameActionApplyResult
                    {
                        Submitted = true, ObservedStatus = VerificationStatus.PendingInGame,
                        Evidence = ActionReceiptEvidence.Contract(step, preState.Any, modalAfterExit.DialogKey, "exitDecision"),
                        NextAction = "get_game_flow_state", ReadbackAfter = modalAfterExit.Title,
                        Message = "FM27 opened a dialog while leaving talks. Inspect its identity and choices before responding."
                    };
                }

                if (!stillOpen) break;
            }
            while (Environment.TickCount64 < exitDeadline);

            // Preserve pending-submission tracking if we merely exited a green finalized screen ("退出会谈").
            var wasAlreadySubmitted = preState.Any.Stage == "Submitted";
            if (!wasAlreadySubmitted)
                RecordContractProposal(step, "walk_away", submitted: false, finalizedOverride: true,
                    observedPlayerName: activePlayer,
                    wageText: preState.Any.WageText,
                    contractLength: preState.Any.ContractLength,
                    agentComment: preState.Any.AgentComment);

            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = stillOpen ? VerificationStatus.Unverified : VerificationStatus.Applied,
                ReadbackAfter = stillOpen ? "PanelStillOpen" : (wasAlreadySubmitted ? "Submitted" : "Closed"),
                Message = stillOpen
                    ? $"Clicked '{clickedExit.Label}', but the negotiation panel is still visible. Inspect get_transfers_and_contracts(section=\"contract_negotiation\")."
                    : wasAlreadySubmitted
                        ? $"Exited finalized talks for '{activePlayer}' via '{clickedExit.Label}'. The agreed offer remains submitted; advance 1-4 in-game days for signing confirmation."
                        : $"Exited contract negotiation for '{activePlayer}' via '{clickedExit.Label}'."
            };
        }

        if (op == "set_promises")
        {
            var originalAction = ContractNegotiationRules.UniquePromiseAction(preState.Any.AvailableActions);
            if (preState.Any.Stage != "Promises" || originalAction == null)
            {
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Rejected,
                    Evidence = ActionReceiptEvidence.Contract(step, preState.Any),
                    ReadbackAfter = preState.Any.Stage,
                    Message = $"Cannot verify a single promise action for '{activePlayer}' in '{preState.Any.Stage}' (actions: [{string.Join(", ", preState.Any.AvailableActions)}]). {preState.Any.NextAction}"
                };
            }

            var edited = false;
            if (!string.IsNullOrWhiteSpace(playingTime))
            {
                var selection = await MainThreadDispatcher.RunAsync(() =>
                    CurrentPlayerPanel() is { Stage: "Promises" } current &&
                    ContractNegotiationRules.UniquePromiseAction(current.AvailableActions) == originalAction
                        ? SelectPlayingTime(playingTime) : (Ok: false, Changed: false), ct);
                if (!selection.Ok)
                    return RejectRecruitment($"Cannot match a unique playing time '{playingTime}' on this player's form. No promises were confirmed.");
                edited = selection.Changed;
                if (edited) await Task.Delay(300, ct);
            }

            // The edit can replace Confirm Promises with Suggest Promises. Observe the actual
            // button and selected value together on the same player's current draft.
            var sent = await MainThreadDispatcher.RunAsync(() =>
            {
                var current = CurrentPlayerPanel();
                var action = current == null ? null :
                    ContractNegotiationRules.PromiseActionForDraft(preState.Any, current, playingTime, edited);
                if (action == null || !string.IsNullOrWhiteSpace(playingTime) &&
                    !ContractNegotiationRules.SamePlayingTime(ReadPlayingTime(), playingTime)) return default;
                return SendPromiseActionOnMainThread(action);
            }, ct);
            if (sent.InvocationFailed) return UncertainContractInvocation(step, sent.MatchedEntry);
            if (!sent.Ok)
                return RejectRecruitment("No promise action sent. Verify the player, current draft and unique action in contract_negotiation. Suggesting a change requires the exact playing_time.");

            var clicked = sent.MatchedEntry;
            var afterPromises = await PollPromiseActionAsync(clicked, 3_000, ct);

            // Only an explicit navigation button after confirmation is part of the same operation.
            // The agent's proposed alternative always requires a new review.
            string? secondStepLabel = null;
            if (afterPromises.Stage == "Promises" &&
                ContractNegotiationRules.MatchesTarget(afterPromises, playerId, activePlayer) &&
                ContractNegotiationRules.CanAdvanceAfterPromises(clicked, afterPromises.AvailableActions))
            {
                var next = ContractNegotiationRules.UniquePromiseAction(afterPromises.AvailableActions)!;
                var navigation = await MainThreadDispatcher.RunAsync(() =>
                    CurrentPlayerPanel() is { Stage: "Promises" } current &&
                    ContractNegotiationRules.UniquePromiseAction(current.AvailableActions) == next
                        ? SendPromiseActionOnMainThread(next) : default, ct);
                if (navigation.InvocationFailed) return UncertainContractInvocation(step, next);
                if (navigation.Ok)
                {
                    secondStepLabel = next;
                    afterPromises = await PollPromiseActionAsync(next, 5_000, ct);
                }
            }

            var review = afterPromises.Stage == "Promises" &&
                ContractNegotiationRules.ReachedPromiseReview(clicked, afterPromises.AvailableActions);
            if (!ContractNegotiationRules.MatchesTarget(afterPromises, playerId, activePlayer) ||
                !review && !ReachedTermsOrBreakdown(afterPromises))
                return new GameActionApplyResult
                {
                    Submitted = true, ObservedStatus = VerificationStatus.Unverified,
                    Evidence = ActionReceiptEvidence.Contract(step, afterPromises),
                    ReadbackAfter = afterPromises.Stage,
                    Message = "Promise action sent. Cannot verify the next stage for the same player. Inspect contract_negotiation before any other action."
                };

            RecordContractProposal(step, "set_promises", submitted: false, finalizedOverride: false,
                observedPlayerName: activePlayer,
                wageText: afterPromises.WageText,
                contractLength: afterPromises.ContractLength,
                agentComment: afterPromises.AgentComment);

            var ptNote = !string.IsNullOrWhiteSpace(playingTime) ? $" (playing_time='{playingTime}')" : string.Empty;
            var viaPath = secondStepLabel is not null ? $"{clicked} -> {secondStepLabel}" : clicked;
            var suggested = ContractNegotiationRules.ClassifyActionButton(clicked) == ContractActionKind.SuggestPromises;
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = afterPromises.Stage == "BrokenDown" ? VerificationStatus.Rejected : VerificationStatus.Applied,
                Evidence = ActionReceiptEvidence.Contract(step, afterPromises),
                ReadbackAfter = afterPromises.Stage,
                NextAction = review ? "get_transfers_and_contracts" : null,
                Message = $"{(suggested ? "Suggested" : "Confirmed")} promises for '{activePlayer}' via '{viaPath}'{ptNote}. Stage is now '{afterPromises.Stage}'{FormatContractDetailsSuffix(afterPromises)}. " +
                    (review ? "The agent returned promises for review. No promises confirmed. Re-read contract_negotiation before deciding." : afterPromises.NextAction)
            };
        }

        if (op == "submit_offer")
        {
            if (preState.Any.Stage == "Submitted")
            {
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Rejected,
                    ReadbackAfter = "Submitted",
                    Message = $"Cannot submit_offer: contract offer for '{activePlayer}' is ALREADY finalized and submitted{FormatContractDetailsSuffix(preState.Any)}. Do NOT resubmit; exit talks (if still open) and advance 1-4 in-game days to receive the signing confirmation in inbox."
                };
            }

            if (preState.Any.Stage == "BrokenDown")
            {
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Rejected,
                    ReadbackAfter = "BrokenDown",
                    Message = $"Cannot submit_offer: negotiations with '{activePlayer}' have broken down{FormatContractDetailsSuffix(preState.Any)}. Call propose_contract_offer(operation=\"walk_away\") to close the panel."
                };
            }

            if (preState.Any.Stage == "Promises")
            {
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Rejected,
                    ReadbackAfter = "Promises",
                    Message = $"Cannot submit_offer while still on the Promises stage for '{activePlayer}'. Call propose_contract_offer(operation=\"set_promises\") first."
                };
            }

            if (wage.HasValue || lengthYears.HasValue)
            {
                var prepared = await MainThreadDispatcher.RunAsync(() =>
                {
                    var current = CurrentPlayerPanel();
                    if (current is null || current.Stage == "Promises") return VerificationStatus.Unverified;
                    if (lengthYears is { } years && preState.Any.AvailableLengthYears.Length > 0 &&
                        !preState.Any.AvailableLengthYears.Contains(years))
                        return ContractNegotiationRules.ConfirmsUnavailableLength(preState.Any, current, years)
                            ? VerificationStatus.Rejected : VerificationStatus.Unverified;
                    return NativeFormAndPersonHelper.CheckContractTerms(wage, lengthYears, edit: true)
                        ? VerificationStatus.Applied : VerificationStatus.Unverified;
                }, ct);
                if (prepared == VerificationStatus.Rejected)
                    return new GameActionApplyResult
                    {
                        Submitted = false, ObservedStatus = VerificationStatus.Rejected,
                        Evidence = ActionReceiptEvidence.Contract(step, preState.Any),
                        ReadbackAfter = preState.Any.Stage,
                        Message = $"Contract length {lengthYears} is unavailable for '{activePlayer}'. " +
                            $"Available length_years: [{string.Join(", ", preState.Any.AvailableLengthYears)}]. " +
                            "Draft unchanged. Offer not submitted. Review contract_negotiation before choosing another term."
                    };
                if (prepared != VerificationStatus.Applied)
                    return new GameActionApplyResult
                    {
                        Submitted = false, ObservedStatus = VerificationStatus.Unverified,
                        Evidence = ActionReceiptEvidence.Contract(step, preState.Any),
                        ReadbackAfter = preState.Any.Stage,
                        Message = "Could not verify the player, wage or available contract length. Offer not submitted. Read the current draft before taking action."
                    };
                // A changed term can switch Confirm Deal back to Suggest Terms.
                await Task.Delay(300, ct);
            }

            var submitClick = await MainThreadDispatcher.RunAsync(() =>
            {
                var latest = ReadContractNegotiationOnMainThread(playerName);
                if (latest.Stage == "Promises" || !IsNegotiationPanelOpen(latest) || !ContractNegotiationRules.MatchesTarget(latest, playerId, activePlayer) ||
                    NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true } ||
                    !NativeFormAndPersonHelper.CheckContractTerms(wage, lengthYears, edit: false))
                    return (Ok: false, Label: (string?)"unverified", ReadyToFinalizeAlready: false, Snap: (ContractNegotiationSnapshot?)latest);
                if (ClickContractActionButtonOnMainThread(ContractActionKind.SuggestTerms, out var label))
                    return (Ok: true, Label: label, ReadyToFinalizeAlready: false, Snap: (ContractNegotiationSnapshot?)null);
                if (ClickButtonWithEvent("EventFmxSuggestTerms"))
                    return (Ok: true, Label: "EventFmxSuggestTerms", ReadyToFinalizeAlready: false, Snap: (ContractNegotiationSnapshot?)null);

                var current = ReadContractNegotiationOnMainThread(null);
                var hasConfirm = current.AvailableActions.Any(a => ContractNegotiationRules.ClassifyActionButton(a) == ContractActionKind.ConfirmDeal);
                return (Ok: false, Label: (string?)null, ReadyToFinalizeAlready: hasConfirm, Snap: current);
            }, ct);

            if (!submitClick.Ok)
            {
                if (submitClick.Label == "unverified")
                    return new GameActionApplyResult { ObservedStatus = VerificationStatus.Unverified,
                        Message = "The draft may have changed. Player, wage or contract length could not be verified. Offer not submitted.",
                        ReadbackAfter = submitClick.Snap?.Stage };
                var snap = submitClick.Snap ?? preState.Any;
                if (submitClick.ReadyToFinalizeAlready)
                {
                    return new GameActionApplyResult
                    {
                        Submitted = false,
                        ObservedStatus = VerificationStatus.Rejected,
                        Evidence = ActionReceiptEvidence.Contract(step, snap),
                        ReadbackAfter = "ReadyToFinalize",
                        Message = $"Agent already accepted the current terms for '{activePlayer}'{FormatContractDetailsSuffix(snap)} (button '确认协议' is active). Call propose_contract_offer(operation=\"finalize\") to confirm and submit the offer."
                    };
                }

                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Rejected,
                    ReadbackAfter = snap.Stage,
                    Message = $"No Suggest Terms ('推荐条款') button is available for '{activePlayer}' in stage '{snap.Stage}' (available actions: [{string.Join(", ", snap.AvailableActions)}]){FormatContractDetailsSuffix(snap)}. {snap.NextAction}"
                };
            }

            var afterSubmit = await PollContractPanelTransitionAsync(3_500, ct, latest =>
                !IsNegotiationPanelOpen(latest) || latest.Stage != preState.Any.Stage ||
                !latest.AvailableActions.SequenceEqual(preState.Any.AvailableActions) ||
                (latest.AgentComment ?? string.Empty) != (preState.Any.AgentComment ?? string.Empty));

            if (!ContractNegotiationRules.MatchesTarget(afterSubmit, playerId, activePlayer))
                return new GameActionApplyResult
                {
                    Evidence = ActionReceiptEvidence.Contract(step, afterSubmit),
                    Submitted = true, ObservedStatus = VerificationStatus.Unverified, ReadbackAfter = afterSubmit.Stage,
                    Message = "Terms sent. Cannot verify the same player's response. Check contract_negotiation before another action."
                };

            RecordContractProposal(step, "submit_offer", submitted: false, finalizedOverride: false,
                observedPlayerName: activePlayer,
                wageText: afterSubmit.WageText,
                contractLength: afterSubmit.ContractLength,
                agentComment: afterSubmit.AgentComment);

            if (afterSubmit.Stage == "BrokenDown")
            {
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Rejected,
                    Evidence = ActionReceiptEvidence.Contract(step, afterSubmit),
                    ReadbackAfter = "BrokenDown",
                    Message = $"Agent rejected the offer and ended talks for '{activePlayer}'{FormatContractDetailsSuffix(afterSubmit)}. Call walk_away to close the panel."
                };
            }

            if (afterSubmit.Stage == "ReadyToFinalize")
            {
                // The confirm button can also follow a counteroffer that restores earlier terms.
                // Applied confirms Suggest Terms only. Check the agent's draft before advising a deal.
                var matches = await MainThreadDispatcher.RunAsync(() => StillSamePlayer() &&
                    NativeFormAndPersonHelper.CheckContractTerms(wage, lengthYears, edit: false), ct);
                var review = matches
                    ? "Review every returned term. Only finalize separately if the complete deal is authorized."
                    : "The returned draft differs from the request or could not be verified. Do not finalize. Re-read contract_negotiation and review the agent's reply.";
                return new GameActionApplyResult
                {
                    Submitted = true,
                    ObservedStatus = VerificationStatus.Applied,
                    Evidence = ActionReceiptEvidence.Contract(step, afterSubmit, termsMatch: matches),
                    ReadbackAfter = "ReadyToFinalize",
                    Message = $"Terms sent for '{activePlayer}'. FM27 returned a draft for review{FormatContractDetailsSuffix(afterSubmit)}. {review}"
                };
            }

            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Evidence = ActionReceiptEvidence.Contract(step, afterSubmit),
                ReadbackAfter = afterSubmit.Stage,
                Message = $"Submitted terms for '{activePlayer}' via '{submitClick.Label}'{FormatContractDetailsSuffix(afterSubmit)}. {afterSubmit.NextAction}"
            };
        }

        if (op == "finalize")
        {
            if (preState.Any.Stage == "Submitted")
                return ActionReceiptEvidence.ContractFinalization(step, activePlayer, preState.Any, panelOpen: true, attempted: false);

            var finalizeClick = await MainThreadDispatcher.RunAsync(() =>
            {
                if (CurrentPlayerPanel() is null or { Stage: "Promises" }) return (Ok: false, Label: (string?)null);
                if (ClickContractActionButtonOnMainThread(ContractActionKind.ConfirmDeal, out var label))
                    return (Ok: true, Label: label);
                if (ClickButtonWithEvent("EventFmxConfirmTerms"))
                    return (Ok: true, Label: "EventFmxConfirmTerms");
                return (Ok: false, Label: (string?)null);
            }, ct);

            if (!finalizeClick.Ok)
            {
                return new GameActionApplyResult
                {
                    Submitted = false,
                    ObservedStatus = VerificationStatus.Rejected,
                    Evidence = ActionReceiptEvidence.Contract(step, preState.Any),
                    ReadbackAfter = preState.Any.Stage,
                    Message = $"Cannot finalize: FM27 is not showing Confirm Terms ('确认协议') for '{activePlayer}' (stage='{preState.Any.Stage}', actions=[{string.Join(", ", preState.Any.AvailableActions)}]){FormatContractDetailsSuffix(preState.Any)}. {preState.Any.NextAction}"
                };
            }

            // A panel closing ends the poll but cannot establish submission by itself.
            ContractNegotiationSnapshot afterFinalize = preState.Any;
            var panelClosed = false;
            var finDeadline = Environment.TickCount64 + 3_500;
            do
            {
                await Task.Delay(300, ct);
                var poll = await MainThreadDispatcher.RunAsync(() =>
                {
                    var snap = ReadContractNegotiationOnMainThread(null);
                    return (Snap: snap, Open: IsNegotiationPanelOpen(snap));
                }, ct);
                afterFinalize = poll.Snap;
                panelClosed = !poll.Open;
                if (panelClosed || afterFinalize.Stage is "Submitted" or "BrokenDown")
                    break;
            }
            while (Environment.TickCount64 < finDeadline);

            var receipt = ActionReceiptEvidence.ContractFinalization(step, activePlayer, afterFinalize, !panelClosed, attempted: true);
            if (receipt.ObservedStatus != VerificationStatus.Applied)
                return receipt;

            var finalWage = afterFinalize.WageText ?? preState.Any.WageText;
            var finalLength = afterFinalize.ContractLength ?? preState.Any.ContractLength;
            var finalComment = afterFinalize.AgentComment ?? preState.Any.AgentComment;

            // Cleanly close the green finalized overlay ("退出会谈") so the next tool doesn't mistake it for an active negotiation.
            if (afterFinalize.AvailableActions.Any(a => ContractNegotiationRules.ClassifyActionButton(a) == ContractActionKind.ExitTalks))
            {
                await MainThreadDispatcher.RunAsync(() =>
                    StillSamePlayer() && ClickContractActionButtonOnMainThread(ContractActionKind.ExitTalks, out _), ct);
                await Task.Delay(400, ct);
            }

            RecordContractProposal(step, "finalize", submitted: true, finalizedOverride: false,
                observedPlayerName: activePlayer,
                wageText: finalWage,
                contractLength: finalLength,
                agentComment: finalComment);

            var details = new List<string>();
            if (!string.IsNullOrWhiteSpace(finalWage)) details.Add($"wage={finalWage}");
            if (!string.IsNullOrWhiteSpace(finalLength)) details.Add($"length={finalLength}");
            if (!string.IsNullOrWhiteSpace(finalComment)) details.Add($"agent='{finalComment}'");
            var detailStr = details.Count > 0 ? $" ({string.Join("; ", details)})" : string.Empty;

            return receipt with
            {
                Message = $"Contract offer finalized and submitted to '{activePlayer}' via '{finalizeClick.Label}'{detailStr}. FM27 renewals are asynchronous: advance 1-4 in-game days to receive the player's signing confirmation in inbox; player profile contractExpiry/wage will update only after the player accepts."
            };
        }

        return Fail($"Unsupported contract negotiation operation '{op}'.");
    }

    private static bool ReachedTermsOrBreakdown(ContractNegotiationSnapshot panel) =>
        panel.Stage is "ReadyToFinalize" or "BrokenDown" ||
        panel.Stage == "Terms" && panel.AvailableActions.Any(label =>
            ContractNegotiationRules.IsTargetButtonForOperation("submit_offer", label));

    // A cash control or an agent bubble can appear before the next action is mounted.
    private static Task<ContractNegotiationSnapshot> PollPromiseActionAsync(
        string clicked, int timeoutMs, CancellationToken ct) =>
        PollContractPanelTransitionAsync(timeoutMs, ct, latest =>
            latest.PlayerId > 0 && (ReachedTermsOrBreakdown(latest) ||
            latest.Stage == "Promises" && (
                ContractNegotiationRules.ReachedPromiseReview(clicked, latest.AvailableActions) ||
                ContractNegotiationRules.CanAdvanceAfterPromises(clicked, latest.AvailableActions))));

    private static async Task<ContractNegotiationSnapshot> PollContractPanelTransitionAsync(
        int timeoutMs, CancellationToken ct, Func<ContractNegotiationSnapshot, bool> transitioned)
    {
        ContractNegotiationSnapshot latest;
        var deadline = Environment.TickCount64 + timeoutMs;
        do
        {
            await Task.Delay(300, ct);
            latest = await Fm27GameGateway.ReadWithBindingWarmupAsync((out bool bound) => ReadContractNegotiationOnMainThread(null, out bound), ct);
            if (transitioned(latest)) break;
        }
        while (Environment.TickCount64 < deadline);
        return latest;
    }

    private static SIDropdown? PlayingTimeDropdown()
    {
        var matches = NativeUiTableHelper.AllElements().Where(el => NativeUiTableHelper.IsShown(el) &&
            el.TryCast<SIDropdown>() is { } dropdown && IsPlayingTimeDropdown(dropdown)).Take(2).ToList();
        return matches.Count == 1 ? matches[0].TryCast<SIDropdown>() : null;
    }

    private static string? ReadPlayingTime() =>
        PlayingTimeDropdown() is { } dropdown ? NativeGameFlow.ReadButtonText(dropdown).Trim() : null;

    private static (bool Ok, bool Changed) SelectPlayingTime(string requested)
    {
        var dropdown = PlayingTimeDropdown();
        if (dropdown == null) return (false, false);
        if (ContractNegotiationRules.SamePlayingTime(NativeGameFlow.ReadButtonText(dropdown), requested))
            return (true, false);
        if (!dropdown.enabledInHierarchy || dropdown.m_choices is not { Count: > 0 } choices) return (false, false);
        var labels = new List<string>(choices.Count);
        for (var i = 0; i < choices.Count; i++)
            labels.Add(GameActionExecutor.ExtractChoiceText(choices[i]).Trim());
        var index = ContractNegotiationRules.MatchPlayingTimeChoiceIndex(labels, requested);
        if (index < 0) return (false, false);
        dropdown.OnSelectionChangedInternal(index);
        if (dropdown.SelectionEvents is { Count: > 0 } events) BindingAccess.UiEvents?.QueueEvents(events);
        return (true, true);
    }

    private static string FormatContractDetailsSuffix(ContractNegotiationSnapshot snap)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(snap.WageText)) parts.Add($"wage={snap.WageText}");
        if (!string.IsNullOrWhiteSpace(snap.ContractLength)) parts.Add($"length={snap.ContractLength}");
        if (snap.AvailableLengthYears.Length > 0)
            parts.Add($"availableLengthYears=[{string.Join(", ", snap.AvailableLengthYears)}]");
        if (!string.IsNullOrWhiteSpace(snap.PlayingTime)) parts.Add($"playingTime={snap.PlayingTime}");
        if (!string.IsNullOrWhiteSpace(snap.AgentComment)) parts.Add($"agent='{snap.AgentComment}'");
        return parts.Count > 0 ? $"; {string.Join(", ", parts)}" : string.Empty;
    }

    private static bool IsNegotiationPanelOpen(ContractNegotiationSnapshot snapshot) =>
        snapshot.IsActive &&
        snapshot.Stage is "Promises" or "Terms" or "ReadyToFinalize" or "Started" or "BrokenDown" ||
        (snapshot.IsActive && snapshot.Stage == "Submitted" && snapshot.AvailableActions.Count > 0);

    private static bool IsStaffAdvertTitle(string label) =>
        label.Trim() is "投放招聘信息" or "Place Advert" or "Place Job Advert";

    internal static SIDropdown? FindStaffAdvertDropdown() =>
        NativeUiTableHelper.AllElements().Select(e => e.TryCast<SIDropdown>()).FirstOrDefault(dd =>
            dd is not null && dd.SelectionValueBinding?.Path == "selecteditem" && NativeUiTableHelper.IsShown(dd) &&
            IsStaffAdvertTitle(GameActionExecutor.ReadVisualElementLabel(dd)));

    private static async Task<GameActionApplyResult> PlaceStaffAdvertAsync(string? role, CancellationToken ct)
    {
        var page = await NativeScreenNavigation.OpenStaffPageAsync(NativeScreenNavigation.StaffAdvertsGuid, ct);
        if (!page.PageReady) return Fail(page.Message);
        var selected = await MainThreadDispatcher.RunAsync(() =>
        {
            var dd = FindStaffAdvertDropdown();
            if (dd is null || dd.SelectionEvents is not { Count: > 0 } events || BindingAccess.UiEvents is not { } queue)
                return (false, false, "FM27 has no active staff advert menu.");
            var options = new List<string>();
            foreach (var item in WalkCascadingDropdownChoices(dd))
            {
                if (item.LeafValue?.Get()?.TryCast<DynamicReference>() is not { } record) continue;
                var label = GameActionExecutor.ExtractChoiceText(item.LeafValue).Trim();
                var disabled = GameActionExecutor.IsDropdownChoiceDisabled(item.LeafValue);
                if (!disabled) options.Add(label);
                if (!label.Equals(role?.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                if (disabled)
                {
                    var hint = BindingAccess.FormatTypedValue(BindingAccess.TryGetDynamicProperty(record, "Hint"));
                    return (false, hint.Contains("已投放过广告") ||
                        hint.Contains("already", StringComparison.OrdinalIgnoreCase) && hint.Contains("advert", StringComparison.OrdinalIgnoreCase),
                        $"{label}: {hint}");
                }
                var row = BindingAccess.TryGetDynamicProperty(record, "RowData");
                dd.UpdateDropdownSelectionBinding(row is { IsNull: false } ? row : item.LeafValue);
                queue.QueueEvents(events);
                return (true, false, label);
            }
            return (false, false, $"Choose an enabled staff role: {string.Join(", ", options)}.");
        }, ct);
        var (sent, existing, detail) = selected;
        if (existing)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied, Message = detail, ReadbackAfter = detail };
        if (!sent) return Fail(detail);

        for (var i = 0; i < 24; i++)
        {
            await Task.Delay(250, ct);
            var receipt = await MainThreadDispatcher.RunAsync(() =>
            {
                var dialog = NativeGameFlow.ReadActiveDialogOnMainThread();
                if (dialog is not { IsOpen: true } || !IsStaffAdvertTitle(dialog.Title) ||
                    !dialog.Body.Contains(detail, StringComparison.OrdinalIgnoreCase) ||
                    !(dialog.Body.Contains("成功发布") || dialog.Body.Contains("successfully", StringComparison.OrdinalIgnoreCase)))
                    return null;
                if (!NativeGameFlow.TryAnswerDialogOnMainThread("primary", null)) return null;
                return dialog.Body;
            }, ct);
            if (receipt is not null)
                return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied,
                    Message = receipt, ReadbackAfter = receipt };
        }
        return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Unverified,
            Message = $"Selected the staff advert for {detail}. Check the FM27 advert list for confirmation." };
    }

    public static async Task<GameActionApplyResult> ExecuteRealStaffActionAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var staffName = step.Parameters.GetValueOrDefault("staffName") ?? step.Parameters.GetValueOrDefault("expectedCurrent");

        if (op == "place_advert")
            return await PlaceStaffAdvertAsync(step.Parameters.GetValueOrDefault("role"), ct);

        if (await MainThreadDispatcher.RunAsync(() =>
                NativeGameFlow.ReadActiveDialogOnMainThread() is { IsOpen: true } ||
                IsNegotiationPanelOpen(ReadContractNegotiationOnMainThread(null)), ct))
            return RejectRecruitment("Resolve the current dialog or read get_transfers_and_contracts(section=contract_negotiation) before another staff action.");

        int? staffId = null;
        if (op is "hire" or "renew" or "terminate")
        {
            if (op == "terminate" && !string.Equals(staffName, step.Parameters.GetValueOrDefault("expectedCurrent"), StringComparison.OrdinalIgnoreCase))
                return Fail("expected_current must match the staff name.");
            if (string.IsNullOrWhiteSpace(staffName)) return Fail("A staff name is required.");
            var rows = await new Fm27GameGateway().QueryStaffNameAsync(staffName, ct);
            var exact = rows.Where(row => row.Name.Equals(staffName, StringComparison.OrdinalIgnoreCase) && row.StaffId > 0 &&
                (!step.Parameters.TryGetValue("staffId", out var requestedId) || row.StaffId.ToString() == requestedId))
                .DistinctBy(row => row.StaffId).ToList();
            if (exact.Count != 1) return Fail($"Expected one exact staff match for '{staffName}', found {exact.Count}.");
            staffId = exact[0].StaffId;
            var opened = await MainThreadDispatcher.RunAsync(() =>
            {
                var bound = false;
                var path = GameStateReader.StaffSearchPath(exact[0].StaffId);
                var value = BindingAccess.TryGetValue(path);
                if (BindingAccess.Events is not { } events || value?.Get()?.TryCast<PersonReference>() is null ||
                    BindingAccess.TryReadOrBindString($"{path}.UniqueId", ref bound) != exact[0].StaffId.ToString() ||
                    !string.Equals(BindingAccess.TryReadOrBindString($"{path}.Name", ref bound), staffName, StringComparison.OrdinalIgnoreCase))
                    return false;
                events.SendEvent(new EmbeddedDataClickedEvent { Record = EmbeddedDataClickedEvent.PackValueInRecordForEvent(value) });
                return true;
            }, ct);
            if (!opened) return Fail($"Could not verify staff profile for '{staffName}'.");
        }
        else return Fail("Unsupported staff action.");

        var (ids, kws, _) = op switch
        {
            "hire" => (new[] { "PersonApproachToSign", "PersonOfferContract" }, new[] { "接洽签约", "提供合同", "Approach to Sign", "Offer Contract" }, false),
            "renew" => (new[] { "PersonOfferContract" }, new[] { "提供新合同", "续约", "Offer New Contract" }, false),
            "terminate" => (new[] { "PersonMutualTerminationContract", "PersonReleaseClubFreeTransfer" }, new[] { "协商解约", "解雇", "Mutual Termination", "Terminate Contract" }, true),
            _ => (Array.Empty<string>(), Array.Empty<string>(), false)
        };

        var (ok, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(ids, kws, ct, confirmDialogAfter: false, personId: staffId);
        if (ok && StaffNegotiationRules.IsApproach(step))
            return await WaitForStaffApproachAsync(step, staffId.Value, ct);

        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Unverified : VerificationStatus.Failed,
            ReadbackAfter = $"staffId={staffId}. Inspect the negotiation, dialog and current staff before retrying.",
            Message = ok ? $"Staff action '{op}' invoked via {matched}." : $"Could not invoke staff action '{op}': {matched}"
        };
    }

    // ==================== New Human-Player Tools: Interaction, Shortlist/Scouting, Squad Move ====================

    private static async Task<GameActionApplyResult> OpenTeamMeetingAsync(ActionStep step, CancellationToken ct)
    {
        static InboxMessageListItem[] Invitations() => NativeInboxAndTalk.ReadInboxListOnMainThread("all", 100)
            .Messages.Where(m => m.HasActionButtons && InboxMessageReadRules.IsTeamMeeting(m.Subject)
                && long.TryParse(m.MessageId, out var id) && id > 0).ToArray();

        if (await MainThreadDispatcher.RunAsync(() => NativeInboxAndTalk.ReadActiveConversationOnMainThread().IsActive, ct))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected,
                Message = "A conversation is already active. Check get_active_conversation first." };
        var invitations = await MainThreadDispatcher.RunAsync(Invitations, ct);
        if (invitations.Length == 0)
        {
            await NativeScreenNavigation.NavigateAsync("inbox", null, ct);
            invitations = await MainThreadDispatcher.RunAsync(Invitations, ct);
        }

        const string hint = "Check get_inbox(mode=list, filter=tasks) for 召开球队会议, then read the message and use respond_inbox_message with its exact message_id, expected_subject and enabled action_id.";
        if (invitations.Length > 1)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = hint };
        string? source = null;
        if (invitations.Length == 1)
        {
            var invite = invitations[0];
            var detail = await NativeInboxAndTalk.ReadInboxMessageAsync(invite.MessageId, ct);
            var action = InboxMessageReadRules.MeetingAction(detail);
            if (action is null || detail.Subject != invite.Subject || detail.MessageId != invite.MessageId)
                return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected,
                    Message = $"Cannot select a unique meeting action for {invite.MessageId}. {hint}" };
            var response = await NativeInboxAndTalk.ExecuteRespondInboxMessageAsync(step with
            {
                Parameters = new Dictionary<string, string>
                {
                    ["teamMeeting"] = "true", ["messageId"] = invite.MessageId,
                    ["expectedSubject"] = invite.Subject, ["actionId"] = action
                }
            }, ct);
            if (!response.Submitted) return response;
            source = $"{invite.Subject} #{invite.MessageId} / {action}";
        }
        else
        {
            await NativeScreenNavigation.NavigateAsync("squad", null, ct);
            await Task.Delay(500, ct);
            var started = await MainThreadDispatcher.RunAsync(() =>
                ClickButtonWithEvent("TeamHoldTeamMeeting") || ClickButtonWithEvent("HoldTeamMeeting"), ct);
            if (!started)
                return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected,
                    Message = $"No available team meeting on Squad or in the inbox. {hint}" };
        }

        for (var poll = 0; poll < 8; poll++)
        {
            await Task.Delay(250, ct);
            var chat = await MainThreadDispatcher.RunAsync(NativeInboxAndTalk.ReadActiveConversationOnMainThread, ct);
            if (chat.IsActive && chat.Options.Any(o => o.IsEnabled))
                return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied,
                    Message = "Opened Team Meeting. Read get_active_conversation before choosing a reply.",
                    ReadbackBefore = source ?? "Squad", ReadbackAfter = chat.ConversationType };
        }
        return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Unverified,
            Message = "Meeting requested. Check get_active_conversation and game flow before any further action." };
    }

    public static async Task<GameActionApplyResult> ExecuteManagePlayerInteractionAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        if (op == "hold_team_meeting") return await OpenTeamMeetingAsync(step, ct);

        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var playerName = step.Parameters.GetValueOrDefault("playerName");
        var opened = await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, playerName, ct);
        if (!opened)
            return Fail($"Could not open player profile for '{playerName ?? playerId?.ToString()}'.");

        var (ids, kws) = op switch
        {
            "praise_training" => (new[] { "PersonPraiseTraining" }, new[] { "表扬训练", "Praise Training" }),
            "criticise_training" => (new[] { "PersonCriticiseTraining" }, new[] { "批评训练", "Criticise Training" }),
            "praise_form" => (new[] { "PersonPraiseRecentForm", "PersonPraiseLastGame" }, new[] { "表扬近期状态", "表扬上场", "Praise Recent Form", "Praise Last Game" }),
            "criticise_form" => (new[] { "PersonCriticiseRecentForm", "PersonCriticiseLastGame" }, new[] { "批评近期状态", "批评上场", "Criticise Recent Form", "Criticise Last Game" }),
            "praise_conduct" => (new[] { "PersonPraiseConduct" }, new[] { "表扬职业素养", "Praise Conduct" }),
            "warn_player" => (new[] { "PersonWarnPlayer", "PersonDisciplinePlayer" }, new[] { "警告", "Warn" }),
            "discipline_player" => (new[] { "PersonDisciplinePlayer" }, new[] { "处罚", "罚款", "Discipline", "Fine" }),
            _ => (Array.Empty<string>(), Array.Empty<string>())
        };

        var (ok, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(ids, kws, ct);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Triggered '{op}' via {matched} (check get_active_conversation)." : $"Could not trigger '{op}': {matched}"
        };
    }

    public static async Task<GameActionApplyResult> ExecuteManageShortlistAndScoutingAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        if (op == "list_shortlist")
        {
            var nav = await NativeScreenNavigation.NavigateOutcomeAsync("shortlists", null, ct);
            if (!nav.Navigated || !nav.PageReady)
                return new GameActionApplyResult { ObservedStatus = VerificationStatus.Rejected, Message = nav.Message };
            await Task.Delay(500, ct);
            var players = await MainThreadDispatcher.RunAsync(() =>
            {
                var bound = false;
                return GameStateReader.ReadVisibleRecruitmentPlayers([], ref bound);
            }, ct);
            return new GameActionApplyResult
            {
                Submitted = false,
                ObservedStatus = VerificationStatus.Applied,
                Message = $"Opened Shortlists ({players.Count} visible players).",
                Details = JsonSerializer.SerializeToElement(new { visibleOnly = true,
                    players = players.Select(p => new { id = p.PlayerId, name = p.Name }) })
            };
        }

        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var playerName = step.Parameters.GetValueOrDefault("playerName");
        var gateway = new Fm27GameGateway();
        if (op == "get_scout_report")
            return await ScoutReportReader.ReadAsync(gateway, playerId, playerName, ct);

        var player = await gateway.QueryPlayerDetailAsync(playerId?.ToString() ?? playerName ?? "", ct);
        if (player is not { PlayerId: > 0 } || playerId.HasValue && player.PlayerId != playerId ||
            !string.IsNullOrWhiteSpace(playerName) && !string.Equals(player.Name, playerName, StringComparison.OrdinalIgnoreCase))
            return Fail("Could not verify this profile. Provide the permanent player_id and exact name.");
        playerId = player.PlayerId;
        if (!await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, player.Name, ct))
            return Fail($"Could not open the verified player profile for '{player.Name}'.");

        if (op == "scout_player")
            return await StartPlayerScoutingAsync(player.PlayerId, player.Name, ct);

        var (ids, kws) = op switch
        {
            "add_shortlist" => (new[] { "PersonAddToShortlist", "AddToShortlist" }, new[] { "加入候选名单", "Add to Shortlist" }),
            "remove_shortlist" => (new[] { "PersonRemoveFromShortlist", "RemoveFromShortlist" }, new[] { "移出候选名单", "Remove from Shortlist" }),
            _ => (Array.Empty<string>(), Array.Empty<string>())
        };

        var (ok, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(ids, kws, ct, personId: playerId);
        if (!ok) return Fail($"Could not execute '{op}': {matched}");
        var verified = false;
        if (op is "add_shortlist" or "remove_shortlist")
        {
            await Task.Delay(500, ct);
            var inverse = op == "add_shortlist" ? "RemoveFromShortlist" : "AddToShortlist";
            var read = await NativeFormAndPersonHelper.InvokePersonContextActionAsync([], [], ct, personId: playerId,
                matchEntry: entry => entry.Action.EndsWith(inverse, StringComparison.Ordinal), readEnabledOnly: true);
            verified = read.Ok;
        }
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = verified ? VerificationStatus.Applied : VerificationStatus.Unverified,
            Details = JsonSerializer.SerializeToElement(new { id = playerId, requested = op, verified }),
            Message = verified ? $"Verified {op} for {player.Name}." : $"Sent {op} via {matched}. Check FM27 before retrying."
        };
    }

    private sealed record ScoutMenu(ScoutingDecision Decision, string? Path);

    private static async Task<GameActionApplyResult> StartPlayerScoutingAsync(int playerId, string name, CancellationToken ct)
    {
        var attempted = false;
        var invoked = false;
        string? path = null;
        var reason = "noVerifiedMenu";
        string? selectionReason = null;
        (string Action, string Path, bool Enabled)[] before = [], after = [];
        Task<ScoutMenu?> Visit(bool allowStart) =>
            NativeContextMenuHelper.VisitVerifiedPersonMenuAsync<ScoutMenu>(playerId, entries =>
            {
                var items = entries.Where(e => e.RawEntry.Kind == SI.UI.MenuDescription.EntryKind.Item &&
                    e.Action.Contains("Scout", StringComparison.OrdinalIgnoreCase)).ToList();
                var candidates = items.Select(e => (e.Action, e.Path, e.Enabled)).ToArray();
                if (allowStart) before = candidates;
                else after = candidates;
                var choice = ScoutingMenuRules.Select(candidates);
                reason = choice.Reason;
                if (choice.Decision == ScoutingDecision.Missing) return null;
                if (choice.Decision != ScoutingDecision.Start || !allowStart)
                    return new ScoutMenu(choice.Decision, null);
                var start = items.Single(e => e.Enabled && e.Action == ScoutingMenuRules.Start && e.Path == choice.Path);
                path = start.Path;
                selectionReason = choice.Reason;
                attempted = true;
                invoked = NativeContextMenuHelper.TryInvokeEntry(start.RawEntry);
                return new ScoutMenu(choice.Decision, path);
            }, _ => true, ct);

        static object Candidates((string Action, string Path, bool Enabled)[] entries) => entries
            .OrderByDescending(e => e.Enabled && e.Action == ScoutingMenuRules.Stop)
            .ThenByDescending(e => e.Action == ScoutingMenuRules.Start && !e.Path.Contains('>'))
            .ThenByDescending(e => e.Action == ScoutingMenuRules.Start)
            .Take(12).Select(e => new { id = e.Action, path = e.Path, enabled = e.Enabled });
        JsonElement Details(bool verified) => JsonSerializer.SerializeToElement(new
        {
            id = playerId, requested = "scout_player", verified,
            scoutingActive = verified ? true : (bool?)null, reason,
            selected = attempted ? new { id = ScoutingMenuRules.Start, path, enabled = true, selectionReason, invoked } : null,
            candidates = Candidates(before), candidateCount = before.Length,
            afterCandidates = Candidates(after), afterCandidateCount = after.Length
        });
        GameActionApplyResult Active() => new()
        {
            Submitted = attempted, AlreadyConfigured = !attempted, ObservedStatus = VerificationStatus.Applied,
            Details = Details(true),
            ReadbackAfter = ScoutingMenuRules.Stop,
            Message = $"FM27 shows active club scouting for {name} (#{playerId}). This does not confirm a completed report."
        };

        try
        {
            var menu = await Visit(allowStart: true);
            if (menu?.Decision == ScoutingDecision.AlreadyActive) return Active();
            if (menu?.Decision == ScoutingDecision.Reject)
                return RejectRecruitment($"No unique enabled club scouting request for {name} (#{playerId}). No action taken.") with
                { Details = Details(false) };
            if (menu is null)
                return Fail($"Could not verify a club scouting action for {name} (#{playerId}). No action taken.") with
                { Details = Details(false) };
            await Task.Delay(500, ct);
            // Do not open another menu over an FM confirmation dialog.
            if (await MainThreadDispatcher.RunAsync(NativeGameFlow.ReadActiveDialogOnMainThread, ct) is { IsOpen: true })
                reason = "dialogOpen";
            else
            {
                reason = "noVerifiedReadbackMenu";
                if ((await Visit(allowStart: false))?.Decision == ScoutingDecision.AlreadyActive) return Active();
                if (reason is "uniqueStart" or "topLevelAnyScoutOneWeek") reason = "startStillVisible";
            }
        }
        catch (Exception) when (attempted)
        {
            reason = "invocationOrReadbackFailed";
        }
        return new GameActionApplyResult
        {
            Submitted = attempted, ObservedStatus = VerificationStatus.Unverified, ReadbackUnsupported = true,
            NextAction = reason == "dialogOpen" ? "get_game_flow_state" : null,
            Details = Details(false),
            Message = $"Attempted club scouting for {name} (#{playerId}) via {path} [{ScoutingMenuRules.Start}]. Check the assignment before retrying."
        };
    }

    public static async Task<GameActionApplyResult> ExecuteMovePlayerSquadAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var playerName = step.Parameters.GetValueOrDefault("playerName");

        var gateway = new Fm27GameGateway();
        var firstTeam = await MainThreadDispatcher.RunAsync(GameStateReader.ReadSquadListOnMainThread, ct);
        var squads = new List<PlayerSnapshot>(firstTeam);
        if (!playerId.HasValue || !firstTeam.Any(p => p.PlayerId == playerId))
        {
            foreach (var team in new[] { "reserves", "youth" })
                squads.AddRange(await gateway.QueryDevelopmentSquadAsync(team, ct));
        }
        var matches = squads.DistinctBy(p => p.PlayerId).Where(p => playerId is { } id ? p.PlayerId == id :
            p.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.EnglishName, playerName, StringComparison.OrdinalIgnoreCase)).ToArray();
        var player = matches.Length == 1 ? matches[0] : null;
        if (player is null && playerId is { } exactId && !string.IsNullOrWhiteSpace(playerName))
            player = await gateway.QueryPlayerDetailByIdAsync(exactId, playerName, ct);
        if (player is null)
            return Fail($"Could not verify player '{playerName ?? playerId?.ToString()}'. Provide the player ID and exact profile name.");

        if (op is "available_youth" or "available_reserves" && !string.IsNullOrWhiteSpace(playerName) &&
            !string.Equals(player.Name, playerName, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(player.EnglishName, playerName, StringComparison.OrdinalIgnoreCase))
            return RejectRecruitment("The player name does not match this ID. Check the current squad.");

        if (op == "promote_first_team" && firstTeam.Any(p => p.PlayerId == player.PlayerId))
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied, Submitted = false,
                Message = $"FM27 already lists {player.Name} in the first team.", ReadbackAfter = "first_team" };

        // The player-name heading may be localized or abbreviated. The action menu
        // below verifies the native PersonReference against this exact player ID.
        if (!await NativeFormAndPersonHelper.OpenPersonProfileAsync(player.PlayerId, player.Name, ct))
            return Fail($"Could not open the verified profile for '{player.Name}'.");

        if (op is "available_youth" or "available_reserves")
            return await NativeSquadAvailability.ExecuteAsync(player.PlayerId, player.Name,
                step.Parameters.GetValueOrDefault("availabilityPath"), ct);

        var destination = op switch
        {
            "promote_first_team" => new[] { "移至一线队", "一线队", "Move to Senior Squad", "Senior Squad", "First Team" },
            "move_youth" => new[] { "移至青年队", "青年队", "U19", "U18", "U-19", "U-18", "Youth" },
            "move_reserves" => new[] { "移至预备队", "预备队", "B队", "Move to Reserves", "Reserves", "U21", "U-21" },
            _ => []
        };
        bool Matches(NativeMenuEntry entry) =>
            entry.Action.Equals("PersonChangePlayersClubSquad", StringComparison.Ordinal) &&
            destination.Any(label => entry.Name.Equals(label, StringComparison.OrdinalIgnoreCase) ||
                entry.Name.EndsWith(" " + label, StringComparison.OrdinalIgnoreCase) ||
                entry.Name.Equals("转到" + label, StringComparison.OrdinalIgnoreCase) ||
                entry.Name.Equals("移至" + label, StringComparison.OrdinalIgnoreCase));
        var (ok, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync([], [], ct, personId: player.PlayerId, matchEntry: Matches);
        if (!ok) return Fail($"Could not execute '{op}': {matched}");
        for (var attempt = 0; attempt < 8; attempt++)
        {
            await Task.Delay(250, ct);
            var roster = op == "promote_first_team"
                ? await MainThreadDispatcher.RunAsync(GameStateReader.ReadSquadListOnMainThread, ct)
                : await gateway.QueryDevelopmentSquadAsync(op == "move_youth" ? "youth" : "reserves", ct);
            if (roster.Any(member => member.PlayerId == player.PlayerId))
                return new GameActionApplyResult
                {
                    Submitted = true, ObservedStatus = VerificationStatus.Applied,
                    Message = $"FM27 confirmed {player.Name} in the destination squad.", ReadbackAfter = matched
                };
        }
        return new GameActionApplyResult
        {
            Submitted = true, ObservedStatus = VerificationStatus.Unverified,
            Message = $"FM27 received '{op}' via {matched}. Check the destination squad before retrying."
        };
    }

    private static GameActionApplyResult RejectRecruitment(string message) => new()
    {
        ObservedStatus = VerificationStatus.Rejected,
        Message = message
    };

    internal static bool IsOfferScreenOpenOnMainThread(List<VisualElement>? elements = null) =>
        (elements ?? NativeUiTableHelper.AllElements()).Any(el =>
            TransferBidRules.IsEditorMarker(el.name) && NativeUiTableHelper.IsShown(el));
}
