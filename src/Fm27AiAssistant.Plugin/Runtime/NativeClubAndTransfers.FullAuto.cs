using System.Text.Json;
using FM.UI;
using Fm27AiAssistant.Core.Actions;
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
        await ReadSquadRegistrationScrolledAsync(ct);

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
        if (snap.IsPageOpen) return snap;
        await NativeScreenNavigation.NavigateAsync("responsibilities", null, ct);
        await Task.Delay(500, ct);
        return await MainThreadDispatcher.RunAsync(ReadStaffResponsibilitiesOnMainThread, ct);
    }

    public static async Task<BoardAndVisionSnapshot> QueryBoardAndVisionAutoNavAsync(CancellationToken ct)
    {
        var snap = await MainThreadDispatcher.RunAsync(ReadBoardAndVisionOnMainThread, ct);
        if (snap.IsPageOpen) return snap;
        await NativeScreenNavigation.NavigateAsync("board", null, ct);
        await Task.Delay(500, ct);
        return await MainThreadDispatcher.RunAsync(ReadBoardAndVisionOnMainThread, ct);
    }

    public static async Task<TransferOffersSnapshot> QueryTransferOffersAutoNavAsync(CancellationToken ct)
    {
        var snap = await MainThreadDispatcher.RunAsync(ReadTransferOffersEnhancedOnMainThread, ct);
        var grouping = await MainThreadDispatcher.RunAsync(() =>
            BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping"), ct);
        var isTransferBlocker = grouping is "3" or "8";
        if (isTransferBlocker && !HasIdentifiedOffer(snap))
        {
            if (await MainThreadDispatcher.RunAsync(() => grouping == "8"
                    ? NativeGameFlow.TryOpenTransferConfirmationOnMainThread()
                    : NativeGameFlow.TryOpenTransferResponseOnMainThread(), ct))
            {
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    await Task.Delay(200, ct);
                    var inboxOffers = await MainThreadDispatcher.RunAsync(ReadTransferOffersEnhancedOnMainThread, ct);
                    if (HasIdentifiedOffer(inboxOffers))
                        return inboxOffers;
                }
            }
        }
        if (snap.Offers.Count > 0) return snap;

        // 1. Prefer the top-bar Transfer Activity bookmark ("转会活动 1" / "Transfer Activity")
        var openedBookmark = await MainThreadDispatcher.RunAsync(TryClickTransferActivityBookmarkOnMainThread, ct);
        if (!openedBookmark)
            await NativeScreenNavigation.NavigateAsync("transfers", null, ct);

        await Task.Delay(650, ct);
        // The bookmark click is only a trigger: verify the page before reading it.
        if (openedBookmark && !await MainThreadDispatcher.RunAsync(IsTransferActivityPageOpenOnMainThread, ct))
        {
            await NativeScreenNavigation.NavigateAsync("transfers", null, ct);
            await Task.Delay(650, ct);
        }
        snap = await MainThreadDispatcher.RunAsync(ReadTransferOffersEnhancedOnMainThread, ct);
        if (snap.Offers.Count > 0) return snap;

        // 2. If FM27 is blocked on mustRespondGrouping=3 ("评估转会报价"), trigger continue-button to jump directly
        //    to the pending transfer/loan offer screen, or switch Portal inbox to the Tasks tab.
        if (isTransferBlocker)
        {
            await MainThreadDispatcher.RunAsync(TryClickInboxTasksTabOnMainThread, ct);
            await Task.Delay(350, ct);
            snap = await MainThreadDispatcher.RunAsync(ReadTransferOffersEnhancedOnMainThread, ct);
            if (snap.Offers.Count > 0) return snap;

            var jumped = await MainThreadDispatcher.RunAsync(() => grouping == "8"
                ? NativeGameFlow.TryOpenTransferConfirmationOnMainThread()
                : NativeGameFlow.TryOpenTransferResponseOnMainThread(), ct);
            if (jumped)
            {
                await Task.Delay(750, ct);
                snap = await MainThreadDispatcher.RunAsync(ReadTransferOffersEnhancedOnMainThread, ct);
            }
        }

        return snap;
    }

    internal static TransferOffersSnapshot ReadTransferConfirmationOffersOnMainThread() =>
        ReadTransferOffersEnhancedOnMainThread();

    private static bool HasIdentifiedOffer(TransferOffersSnapshot snapshot) =>
        snapshot.Offers.Any(offer => !offer.OfferId.StartsWith("ui-offer-", StringComparison.Ordinal));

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
                if (!NativeUiTableHelper.IsShown(element)) continue;
                var name = element.name ?? string.Empty;
                if (name.Contains("TransferActivity", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("TransferCentre", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (element.TryCast<SIButton>() is not { } button) continue;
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

    public static async Task<StaffSearchSnapshot> QuerySearchStaffAutoNavAsync(string? filterJson, int limit, CancellationToken ct)
    {
        await NativeScreenNavigation.NavigateAsync("staff", null, ct);
        await Task.Delay(500, ct);

        string? query = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(filterJson))
            {
                using var doc = JsonDocument.Parse(filterJson);
                if (doc.RootElement.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String)
                    query = q.GetString();
            }
        }
        catch { }

        if (!string.IsNullOrWhiteSpace(query))
        {
            await MainThreadDispatcher.RunAsync(() =>
                NativeFormAndPersonHelper.SetBindableTextBoxOnMainThread(null, query, submit: true), ct);
            await Task.Delay(600, ct);
        }

        return await MainThreadDispatcher.RunAsync(() => ReadSearchStaffOnMainThread(filterJson, limit), ct);
    }

    private static TransferOffersSnapshot ReadTransferOffersEnhancedOnMainThread()
    {
        var baseSnap = ReadTransferOffersOnMainThread();
        if (baseSnap.Offers.Count > 0) return baseSnap;

        var fromInbox = ReadTransferOfferInboxEntriesOnMainThread();
        // Prefer a stable required message over anonymous action buttons from the same offer screen.
        if (fromInbox.Count == 0 ||
            (!fromInbox.Any(offer => offer.MustRespond) && BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping") != "3"))
        {
            var fromUi = ReadVisibleTransferOfferUiOnMainThread();
            if (fromUi.Count > 0)
                return baseSnap with { Offers = fromUi };
        }

        return baseSnap with
        {
            Offers = fromInbox,
            Note = fromInbox.Count == 0 ? baseSnap.Note
                : "Entries with inboxMessageId are inbox messages. Use get_inbox_message for the actual choices and respond_inbox_message for the exact confirmed action. One message may cover several bids."
        };
    }

    private static List<TransferOfferEntry> ReadTransferOfferInboxEntriesOnMainThread()
    {
        // Inbox message IDs identify correspondence and can cover several individual bids.
        var requiresTransferResponse = BindingAccess.TryReadString("continue.ContinueButtonMustRespondGrouping") == "3";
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

    private static List<TransferOfferEntry> ReadVisibleTransferOfferUiOnMainThread()
    {
        var results = new List<TransferOfferEntry>();
        try
        {
            var groups = new Dictionary<IntPtr, (VisualElement Container, HashSet<string> Actions)>();
            foreach (var el in NativeUiTableHelper.AllElements())
            {
                if (!NativeUiTableHelper.IsShown(el) || !el.enabledInHierarchy) continue;
                if (el.TryCast<SIButton>() is not { } btn) continue;
                var ev = NativeGameFlow.DescribeButtonEvents(btn);
                var label = NativeGameFlow.ReadButtonText(btn);
                var action = ClassifyTransferOfferButton(ev, label);
                if (action is null) continue;

                // Group sibling action buttons under their nearest card/row ancestor
                var container = el.parent?.parent ?? el.parent ?? el;
                if (!groups.TryGetValue(container.Pointer, out var entry))
                {
                    entry = (container, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    groups[container.Pointer] = entry;
                }
                entry.Actions.Add(action);
            }

            var idx = 0;
            foreach (var (_, (container, actions)) in groups)
            {
                var texts = CollectReadableTexts(container, maxCount: 8);
                var summary = string.Join(" · ", texts);
                var isLoan = summary.Contains("租", StringComparison.OrdinalIgnoreCase) ||
                             summary.Contains("Loan", StringComparison.OrdinalIgnoreCase);
                results.Add(new TransferOfferEntry
                {
                    OfferId = $"ui-offer-{idx++}",
                    Direction = "Incoming",
                    OfferType = isLoan ? "Loan" : "Transfer",
                    PlayerName = texts.FirstOrDefault() ?? "Pending Transfer/Loan Offer",
                    Status = string.IsNullOrWhiteSpace(summary) ? "MustRespond" : summary,
                    MustRespond = true,
                    AvailableActions = actions.OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList()
                });
            }
        }
        catch { }
        return results;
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

        const string FreeAgentUnknown = "freeAgentUnknown: FM27 could not confirm from the recruitment database whether this player is unattached. Run search_players(free_agent=true) first, or use propose_contract_offer(operation=start_free_agent).";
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

        var (invoked, detail) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
            ["PersonMakeOfferForPlayer"], [], ct, personId: playerId);
        if (!invoked && detail == "FM27 returned no enabled entries in the menu.")
            (invoked, detail) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                ["PersonMakeOfferForPlayer"], [], ct, personId: playerId, verifiedShortcut: true);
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
            FindBidSendOptionOnMainThread() is { } send &&
            NativeInboxAndTalk.TryRespondConversationOnMainThread("reply", send, null), ct);
        if (!submitted)
            return await BidUnavailableAsync("FM27 did not accept the verified offer submission.", ct, freeAgentNote);

        var acknowledged = await PollBidAsync(() => FindBidExitOptionOnMainThread() is not null &&
            FindBidSendOptionOnMainThread() is null, ct);
        if (acknowledged)
        {
            await MainThreadDispatcher.RunAsync(() => FindBidExitOptionOnMainThread() is { } close &&
                NativeInboxAndTalk.TryRespondConversationOnMainThread("reply", close, null), ct);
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
        var (dialog, fee, ready) = await MainThreadDispatcher.RunAsync(() =>
            (NativeGameFlow.ReadActiveDialogOnMainThread(), ReadBidFeeOnMainThread(), FindBidSendOptionOnMainThread() is not null), ct);
        return RejectRecruitment((dialog is { IsOpen: true }
            ? $"{message} FM27 dialog: {dialog.Title} {dialog.Body}"
            : $"{message} Native fee: {fee?.ToString() ?? "unavailable"}, send available: {ready}.") + extraNote);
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

    private static int? FindBidSendOptionOnMainThread() =>
        IsOfferScreenOpenOnMainThread() ? FindBidConversationOptionOnMainThread("开价", "提出报价", "Make Offer", "Make an Offer") : null;

    private static int? FindBidExitOptionOnMainThread() =>
        FindBidConversationOptionOnMainThread("退出会谈", "Exit Talks", "Leave Talks");

    private static int? FindBidConversationOptionOnMainThread(params string[] labels)
    {
        var conversation = NativeInboxAndTalk.ReadActiveConversationOnMainThread();
        var matches = conversation.Options.Where(option => option.IsEnabled &&
            labels.Contains(option.Text.Trim(), StringComparer.OrdinalIgnoreCase)).Take(2).ToArray();
        return conversation.IsActive && matches.Length == 1 ? matches[0].Index : null;
    }

    public static async Task<GameActionApplyResult> ExecuteRealPlayerTransferStatusAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var expectedName = step.Parameters.GetValueOrDefault("expectedCurrent");

        var opened = await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, expectedName, ct);
        if (!opened)
            return Fail($"Could not open player profile for playerId={playerId}.");

        var (actionIds, keywords, confirm) = op switch
        {
            "release_free" => (new[] { "PersonReleaseClubFreeTransfer" }, new[] { "解约", "免费解约", "Release on a Free" }, true),
            "mutual_termination" => (new[] { "PersonMutualTerminationContract" }, new[] { "协商解约", "Mutual Termination" }, true),
            "offer_to_clubs" => (new[] { "PersonOfferToClubs", "OfferToClubs" }, new[] { "推荐给俱乐部", "TransferRoom", "Offer via TransferRoom", "Offer to Clubs" }, false),
            "transfer_list" => (new[] { "PersonSetTransferList", "TransferList" }, new[] { "挂牌出售", "列入转会名单", "Add to Transfer List", "Transfer Status" }, false),
            "unlist" => (new[] { "PersonRemoveTransferList", "TransferStatus" }, new[] { "移出转会名单", "Remove from Transfer List", "Transfer Status" }, false),
            "loan_list" => (new[] { "PersonSetLoanList", "LoanList" }, new[] { "挂牌外租", "列入租借名单", "Add to Loan List", "Available for Loan" }, false),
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

    public static async Task<GameActionApplyResult> ExecuteRealContractOfferAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var playerName = step.Parameters.GetValueOrDefault("playerName");
        long? wage = long.TryParse(step.Parameters.GetValueOrDefault("wage"), out var w) ? w : null;

        if (op == "start_free_agent")
        {
            if (await MainThreadDispatcher.RunAsync(() => NativeGameFlow.ReadActiveDialogOnMainThread()?.IsOpen == true ||
                ReadContractNegotiationOnMainThread(null).IsActive, ct))
                return RejectRecruitment("Resolve the active FM27 dialog or contract negotiation before opening another.");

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
            var (invoked, detail) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                actions, labels, ct, personId: playerId);
            if (!invoked && detail == "FM27 returned no enabled entries in the menu.")
                (invoked, detail) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(
                    actions, labels, ct, personId: playerId, verifiedShortcut: true);
            if (!invoked && await NativeFormAndPersonHelper.WaitForPlayerProfileAsync(target.Player.Name, ct))
            {
                invoked = await MainThreadDispatcher.RunAsync(() =>
                {
                    if (NativeContextMenuHelper.FindPersonMenuOnMainThread(target.Player.PlayerId) is null) return false;
                    var button = FindButtonWithEvent("PersonApproachToSign") ?? FindButtonWithEvent("PersonOfferContract");
                    if (button is null)
                    {
                        button = NativeUiTableHelper.AllElements()
                            .Where(element => NativeUiTableHelper.IsShown(element) && element.enabledInHierarchy)
                            .Select(element => element.TryCast<SIButton>())
                            .FirstOrDefault(candidate => candidate is not null &&
                                NativeGameFlow.ReadButtonText(candidate).Trim() is "接洽签约" or "接触签约" or "提供合同" or
                                    "Approach to Sign" or "Offer Contract");
                    }
                    return button is not null && PressButton(button);
                }, ct);
                if (invoked) detail = "player profile contract action";
            }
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
                    const string approachConfirmation = "Confirm1749837424";
                    if (dialog is { IsOpen: true } &&
                        string.Equals(dialog.Body?.Trim(), approachConfirmation, StringComparison.Ordinal) &&
                        !approachConfirmed && FMDialogHandler.Instance is { } dialogs)
                    {
                        dialogs.PressPrimaryButton(null);
                        approachConfirmed = true;
                        return (Negotiation: (ContractNegotiationSnapshot?)null, Dialog: (string?)null);
                    }

                    return (Negotiation: ReadContractNegotiationOnMainThread(null),
                        Dialog: dialog is { IsOpen: true } ? dialog.Title : null);
                }, ct);
                if (state.Negotiation is { IsActive: true } negotiation)
                    return new GameActionApplyResult
                    {
                        Submitted = true, ObservedStatus = VerificationStatus.Applied,
                        ReadbackAfter = negotiation.Stage,
                        Message = $"Opened contract negotiations for '{target.Player.Name}' ({negotiation.Stage}). Contract terms require a separate action."
                    };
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
                    ? $"Started '{detail}' for '{target.Player.Name}'. Check get_contract_negotiation for the resulting stage."
                    : $"Started the approach for '{target.Player.Name}'. FM27 is waiting on its dialog '{pendingDialog}'."
            };
        }

        if (op is "start_renewal" or "ask_agent")
        {
            var opened = await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, playerName, ct);
            if (!opened)
                return Fail($"Could not open profile for '{playerName ?? playerId?.ToString()}'.");

            var (ids, kws) = op == "ask_agent"
                ? (new[] { "AskAgentAboutAvailability", "PersonAskAgent" }, new[] { "询问经纪人", "Ask Agent" })
                : (new[] { "PersonOfferContract", "PersonApproachToSign" }, new[] { "开始合同协商", "提供新合同", "提供合同", "Offer New Contract", "Enter Contract Negotiations", "Approach to Sign" });

            var verifiedSquadId = op == "start_renewal" && playerId is { } targetId &&
                await MainThreadDispatcher.RunAsync(() =>
                {
                    var newlyBound = false;
                    return GameStateReader.VerifiedSquadPersonPath(targetId, ref newlyBound) is not null;
                }, ct)
                ? playerId
                : null;
            var (ok, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(ids, kws, ct, personId: verifiedSquadId);
            if (!ok && op == "start_renewal")
            {
                var header = await MainThreadDispatcher.RunAsync(GameStateReader.CaptureLightHeaderOnMainThread, ct);
                var scope = verifiedSquadId is not null ? "the requested player's verified menu" : "the visible profile menu";
                return Fail($"FM27 did not expose an enabled renewal action in {scope} for '{playerName ?? playerId?.ToString()}' on {header.CurrentDate} ({header.ContinueFlowState}). {matched}");
            }
            await Task.Delay(500, ct);
            return new GameActionApplyResult
            {
                Submitted = ok,
                ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
                Message = ok ? $"Started '{op}' via {matched}." : $"Could not start '{op}': {matched}"
            };
        }

        var done = await MainThreadDispatcher.RunAsync(() =>
        {
            if (wage.HasValue)
                NativeFormAndPersonHelper.SetFirstVisibleComboboxLongOnMainThread(wage.Value, "wage");
            if (op == "walk_away")
                return ClickButtonWithEvent("EventFmxExitNegotiations") || ClickButtonWithEvent("EventFmxWithdrawContractNegotiationProcess");
            if (op == "finalize")
                return ClickButtonWithEvent("EventFmxConfirmTerms") || ClickButtonWithEvent("SpeakToAction");
            if (op == "set_promises")
                return ClickButtonWithEvent("EventFmxProceedToContractNegotiations") || ClickButtonWithEvent("EventFmxConfirmTerms") || ClickButtonWithEvent("SpeakToAction");
            return ClickButtonWithEvent("EventFmxSuggestTerms") || ClickButtonWithEvent("SpeakToAction");
        }, ct);

        await Task.Delay(500, ct);
        return new GameActionApplyResult
        {
            Submitted = done,
            ObservedStatus = done ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = done ? $"Contract negotiation '{op}' executed." : $"Could not execute contract '{op}' on current screen."
        };
    }

    public static async Task<GameActionApplyResult> ExecuteRealStaffActionAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        var staffName = step.Parameters.GetValueOrDefault("staffName") ?? step.Parameters.GetValueOrDefault("expectedCurrent");

        if (op == "place_advert")
        {
            await NativeScreenNavigation.NavigateAsync("staff", null, ct);
            await Task.Delay(500, ct);
            var placed = await MainThreadDispatcher.RunAsync(() =>
                ClickButtonWithEvent("Advert") || ClickButtonWithEvent("JobCentre") || ClickButtonWithEvent("SpeakToAction"), ct);
            return new GameActionApplyResult
            {
                Submitted = placed,
                ObservedStatus = placed ? VerificationStatus.Applied : VerificationStatus.Failed,
                Message = placed ? "Triggered staff job advert action." : "Could not locate job advert control on Staff screen."
            };
        }

        var opened = await NativeFormAndPersonHelper.OpenPersonProfileAsync(null, staffName, ct);
        if (!opened)
            return Fail($"Could not open staff profile for '{staffName}'. Run search_staff first.");

        var (ids, kws, confirm) = op switch
        {
            "hire" => (new[] { "PersonApproachToSign", "PersonOfferContract" }, new[] { "接洽签约", "提供合同", "Approach to Sign", "Offer Contract" }, false),
            "renew" => (new[] { "PersonOfferContract" }, new[] { "提供新合同", "续约", "Offer New Contract" }, false),
            "terminate" => (new[] { "PersonMutualTerminationContract", "PersonReleaseClubFreeTransfer" }, new[] { "协商解约", "解雇", "Mutual Termination", "Terminate Contract" }, true),
            _ => (Array.Empty<string>(), Array.Empty<string>(), false)
        };

        var (ok, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(ids, kws, ct, confirmDialogAfter: confirm);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Staff action '{op}' invoked via {matched}." : $"Could not invoke staff action '{op}': {matched}"
        };
    }

    // ==================== New Human-Player Tools: Interaction, Shortlist/Scouting, Squad Move ====================

    public static async Task<GameActionApplyResult> ExecuteManagePlayerInteractionAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        if (op == "hold_team_meeting")
        {
            await NativeScreenNavigation.NavigateAsync("squad", null, ct);
            await Task.Delay(500, ct);
            var started = await MainThreadDispatcher.RunAsync(() =>
                ClickButtonWithEvent("TeamHoldTeamMeeting") || ClickButtonWithEvent("HoldTeamMeeting"), ct);
            await Task.Delay(450, ct);
            return new GameActionApplyResult
            {
                Submitted = started,
                ObservedStatus = started ? VerificationStatus.Applied : VerificationStatus.Failed,
                Message = started ? "Opened Team Meeting (use get_active_conversation / respond_conversation)." : "Hold Team Meeting button is not currently available on Squad screen."
            };
        }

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
            await NativeScreenNavigation.NavigateAsync("shortlists", null, ct);
            await Task.Delay(500, ct);
            var players = await MainThreadDispatcher.RunAsync(() =>
            {
                var bound = false;
                return GameStateReader.ReadVisibleRecruitmentPlayers([], ref bound);
            }, ct);
            return new GameActionApplyResult
            {
                Submitted = true,
                ObservedStatus = VerificationStatus.Applied,
                Message = $"Opened Shortlists ({players.Count} visible players).",
                ReadbackAfter = string.Join(", ", players.Take(10).Select(p => $"{p.Name}({p.PlayerId})"))
            };
        }

        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var playerName = step.Parameters.GetValueOrDefault("playerName");
        var opened = await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, playerName, ct);
        if (!opened)
            return Fail($"Could not open player profile for '{playerName ?? playerId?.ToString()}'.");

        var (ids, kws) = op switch
        {
            "add_shortlist" => (new[] { "PersonAddToShortlist", "AddToShortlist" }, new[] { "加入候选名单", "Add to Shortlist" }),
            "remove_shortlist" => (new[] { "PersonRemoveFromShortlist", "RemoveFromShortlist" }, new[] { "移出候选名单", "Remove from Shortlist" }),
            "scout_player" => (new[] { "PersonScoutPlayer", "ScoutPlayer" }, new[] { "考察球员", "派球探", "Scout Player" }),
            "get_scout_report" => (new[] { "PersonGetScoutReport", "GetScoutReport" }, new[] { "获取球探报告", "Get Scout Report" }),
            _ => (Array.Empty<string>(), Array.Empty<string>())
        };

        var (ok, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync(ids, kws, ct);
        return new GameActionApplyResult
        {
            Submitted = ok,
            ObservedStatus = ok ? VerificationStatus.Applied : VerificationStatus.Failed,
            Message = ok ? $"Executed '{op}' via {matched}." : $"Could not execute '{op}': {matched}"
        };
    }

    public static async Task<GameActionApplyResult> ExecuteMovePlayerSquadAsync(ActionStep step, CancellationToken ct)
    {
        var op = step.Parameters.GetValueOrDefault("operation", string.Empty).Trim().ToLowerInvariant();
        int? playerId = int.TryParse(step.Parameters.GetValueOrDefault("playerId"), out var pid) ? pid : null;
        var playerName = step.Parameters.GetValueOrDefault("playerName");

        var gateway = new Fm27GameGateway();
        var squads = new List<PlayerSnapshot>();
        foreach (var team in new[] { "reserves", "youth" })
            squads.AddRange(await gateway.QueryDevelopmentSquadAsync(team, ct));
        squads.AddRange(await MainThreadDispatcher.RunAsync(GameStateReader.ReadSquadListOnMainThread, ct));
        var matches = squads.DistinctBy(p => p.PlayerId).Where(p => playerId is { } id ? p.PlayerId == id :
            p.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.EnglishName, playerName, StringComparison.OrdinalIgnoreCase)).ToArray();
        var player = matches.Length == 1 ? matches[0] : null;
        if (player is null && playerId is { } exactId && !string.IsNullOrWhiteSpace(playerName))
            player = await gateway.QueryPlayerDetailByIdAsync(exactId, playerName, ct);
        if (player is null)
            return Fail($"Could not verify player '{playerName ?? playerId?.ToString()}'. Provide the player ID and exact profile name.");

        await NativeScreenNavigation.NavigateAsync("portal", null, ct);
        if (!await NativeFormAndPersonHelper.OpenPersonProfileAsync(player.PlayerId, null, ct) ||
            !await NativeFormAndPersonHelper.WaitForPlayerProfileAsync(player.Name, ct))
            return Fail($"Could not open the verified profile for '{player.Name}'.");

        var destination = op switch
        {
            "promote_first_team" => new[] { "移至一线队", "一线队", "Move to Senior Squad", "Senior Squad", "First Team" },
            "move_youth" or "available_youth" => new[] { "移至青年队", "青年队", "U19", "U18", "U-19", "U-18", "Youth" },
            "move_reserves" or "available_reserves" => new[] { "移至预备队", "预备队", "B队", "Move to Reserves", "Reserves", "U21", "U-21" },
            _ => []
        };
        var availability = op is "available_youth" or "available_reserves";
        var (ok, matched) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync([], [], ct, personId: player.PlayerId, matchEntry: entry =>
            (availability
                ? entry.Action.Equals("PersonMakePlayersAvailableForReserves", StringComparison.Ordinal)
                : entry.Action.Equals("PersonChangePlayersClubSquad", StringComparison.Ordinal)) &&
            destination.Any(label => entry.Name.Equals(label, StringComparison.OrdinalIgnoreCase) ||
                entry.Name.EndsWith(" " + label, StringComparison.OrdinalIgnoreCase) ||
                entry.Name.Equals("转到" + label, StringComparison.OrdinalIgnoreCase) ||
                entry.Name.Equals("移至" + label, StringComparison.OrdinalIgnoreCase)));

        if (!ok) return Fail($"Could not execute '{op}': {matched}");
        if (!availability)
        {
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

    private static bool IsOfferScreenOpenOnMainThread()
    {
        foreach (var el in NativeUiTableHelper.AllElements())
            if (NativeUiTableHelper.IsShown(el) && el.name is "Text_TotalCostValue" or "transfer-offer-button" or "loan-offer-button")
                return true;
        return false;
    }
}
