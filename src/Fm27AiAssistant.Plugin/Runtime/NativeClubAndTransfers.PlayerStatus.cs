using SI.Bindable;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static partial class NativeClubAndTransfers
{
    private static async Task<GameActionApplyResult> ChangePlayerMarketStatusAsync(
        int playerId, string operation, long? price, CancellationToken ct)
    {
        if (price is not null && operation != "offer_to_clubs")
            return Fail("To send an asking price to clubs, use offer_to_clubs with asking_price. Listing status was unchanged.");
        if (await MainThreadDispatcher.RunAsync(() => NativeGameFlow.ReadActiveDialogOnMainThread()?.IsOpen == true ||
            FindOfferPlayerButton() is not null, ct))
            return Fail("Resolve the current FM27 dialog or TransferRoom offer before starting another player action.");

        var offer = operation == "offer_to_clubs";
        var loan = operation == "loan_list";
        var wanted = operation != "unlist";
        PlayerSearchResultEntry? status = null;
        for (var attempt = 0; attempt < 12 && status is null; attempt++)
        {
            status = await MainThreadDispatcher.RunAsync(() => ReadMarketStatusForSquadPlayer(playerId), ct);
            if (status is null) await Task.Delay(200, ct);
        }
        if (status is null) return Fail($"Could not verify squad player {playerId} in FM27.");
        bool? Listed(PlayerSearchResultEntry? row) => loan ? row?.IsLoanListed : row?.IsTransferListed;
        if (!offer && wanted && Listed(status) == true)
            return new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied, Submitted = false,
                Message = $"{status.Name} already has the requested status ({operation}).", ReadbackAfter = operation };

        if (!await NativeFormAndPersonHelper.OpenPersonProfileAsync(playerId, status.Name, ct))
            return Fail($"Could not open the profile for {status.Name} ({playerId}).");
        bool Match(NativeMenuEntry entry) => PlayerMarketMenuRules.Matches(operation, entry.Action, entry.Path);
        var (ok, detail) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync([], [], ct,
            matchEntry: Match, personId: playerId);
        if (!ok && detail == "FM27 returned no enabled entries in the menu.")
            (ok, detail) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync([], [], ct,
                matchEntry: Match, personId: playerId, verifiedShortcut: true);
        if (!ok) return Fail($"FM27 did not enable {operation} for {status.Name} ({playerId}). {detail}");
        if (offer) return await SendPlayerOfferAsync(playerId, price, ct);

        var confirmed = false;
        var landed = false;
        ActiveDialogSnapshot? lastDialog = null;
        var deadline = Environment.TickCount64 + 12000;
        do
        {
            landed = await MainThreadDispatcher.RunAsync(() =>
            {
                lastDialog = NativeGameFlow.ReadActiveDialogOnMainThread();
                if (lastDialog is { IsOpen: true })
                {
                    // The manager publishes the title before the UI has mounted the body and buttons.
                    if (!confirmed && PlayerMarketMenuRules.IsListingConfirmation(lastDialog, loan, status.Name))
                        confirmed = NativeGameFlow.TryAnswerDialogOnMainThread("primary", null);
                    return false;
                }
                return confirmed && Listed(ReadMarketStatusForSquadPlayer(playerId)) == wanted;
            }, ct);
            if (landed) break;
            await Task.Delay(250, ct);
        }
        while (Environment.TickCount64 < deadline);
        if (!landed && lastDialog is not { IsOpen: true })
        {
            // Some squad rows omit status flags. Reopen the same person's menu and read FM27's check mark.
            (landed, _) = await NativeFormAndPersonHelper.InvokePersonContextActionAsync([], [], ct,
                matchEntry: Match, personId: playerId, readSelectedOnly: true);
        }
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = landed ? VerificationStatus.Applied : VerificationStatus.PendingInGame,
            Message = landed ? $"Verified {operation} for {status.Name} ({playerId}) in FM27."
                : $"Selected {detail} for {status.Name}. Confirmation sent={confirmed}, dialog={lastDialog?.Title} {lastDialog?.Body}. Check the listing before retrying.",
            ReadbackAfter = landed ? operation : null
        };
    }

    private static PlayerSearchResultEntry? ReadMarketStatusForSquadPlayer(int playerId)
    {
        var bound = false;
        var path = GameStateReader.VerifiedSquadPersonPath(playerId, ref bound);
        if (path is null) return null;
        var scope = $"fm27ai.g{GameStateReader.PullGen}.marketStatus";
        var row = $"{scope}.player{playerId}";
        if (!BindingAccess.TryCopyNode(scope + ".team", "Human.Team", ref bound) ||
            !BindingAccess.TrySetIntNode(scope + ".PlayerStatusSortType", 0) ||
            BindingAccess.TryGetValue(path) is not { } person || !PlaceRecruitmentRow(row, person))
            return null;
        return ReadMarketPlayer(row, ref bound) is { } player && player.PlayerId == playerId ? player : null;
    }

    private static SIButton? FindOfferPlayerButton()
    {
        var bound = false;
        var index = 0;
        foreach (var element in NativeUiTableHelper.AllElements())
        {
            if (!NativeUiTableHelper.IsShown(element) || !element.enabledInHierarchy ||
                element.TryCast<SIButton>() is not { Events: { Count: > 0 } events } button) continue;
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i] is not { } context ||
                    NativeUiTableHelper.ReadEventSpeakToActionValue(context) is not { } action) continue;
                if (NativeUiTableHelper.TryBindAndReadTempProps(action, $"fm27ai.offerPlayer.action{index++}",
                    ["Event"], out var fields, ref bound) && fields.GetValueOrDefault("Event") == "32")
                    return button;
            }
        }
        return null;
    }

    private static async Task<GameActionApplyResult> SendPlayerOfferAsync(int playerId, long? price, CancellationToken ct)
    {
        if (!await PollBidAsync(() => FindOfferPlayerButton() is not null, ct))
            return Fail($"FM27 did not enable the TransferRoom send action for player {playerId}.");
        if (price.HasValue)
        {
            if (!await MainThreadDispatcher.RunAsync(() => FindOfferPlayerButton() is not null &&
                FindBidFeeOnMainThread() is { } box && NativeFormAndPersonHelper.SetComboboxLongOnMainThread(box, price.Value), ct) ||
                !await PollBidAsync(() => ReadBidFeeOnMainThread() == price, ct))
                return Fail($"The TransferRoom fee did not read back as {price}. The offer is unsent.");
        }

        var sent = await MainThreadDispatcher.RunAsync(() => (price is null || ReadBidFeeOnMainThread() == price) &&
            FindOfferPlayerButton() is { } send && PressButton(send), ct);
        if (!sent) return Fail("The TransferRoom send action is no longer available.");
        var closed = await PollBidAsync(() => FindOfferPlayerButton() is null, ct);
        return new GameActionApplyResult
        {
            Submitted = true,
            ObservedStatus = closed ? VerificationStatus.Applied : VerificationStatus.PendingInGame,
            Message = closed ? $"Sent the TransferRoom offer for player {playerId}; the offer editor closed."
                : $"Sent the TransferRoom offer for player {playerId}. Check the current editor before retrying.",
            ReadbackAfter = $"TransferRoom send action available={(!closed)}, requested fee={price}"
        };
    }
}
