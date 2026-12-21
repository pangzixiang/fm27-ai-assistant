using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class PlayerMarketMenuRules
{
    public static bool IsListingConfirmation(ActiveDialogSnapshot dialog, bool loan, string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName) || !dialog.Body.Contains(playerName, StringComparison.OrdinalIgnoreCase) ||
            dialog.PrimaryLabel?.Trim().ToLowerInvariant() is not ("是" or "yes")) return false;
        return loan
            ? dialog.Title.Trim().ToLowerInvariant() is "设置租借状态" or "设定租借状态" or "set loan status"
            : dialog.Title.Trim().ToLowerInvariant() is "设定转会状态" or "设置转会状态" or "set transfer status";
    }

    public static bool IsReleaseConfirmation(ActiveDialogSnapshot dialog, string operation, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !dialog.Body.Contains(name, StringComparison.OrdinalIgnoreCase) ||
            dialog.PrimaryLabel?.Trim().ToLowerInvariant() is not ("是" or "yes")) return false;
        var text = dialog.Title + " " + dialog.Body;
        var mutual = text.Contains("协商解约") || text.Contains("mutual", StringComparison.OrdinalIgnoreCase);
        if (operation == "mutual_termination") return mutual;
        return operation == "release_free" && !mutual && (dialog.Title.Contains("解约") ||
            dialog.Title.Contains("release", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsDisabledFor(PersonMenuResult result, int playerId, string operation) =>
        !result.Ok && !result.InvocationFailed && playerId > 0 &&
        result.Disabled is { } entry && entry.PersonId == playerId &&
        !string.IsNullOrWhiteSpace(entry.Path) && Matches(operation, entry.Action, entry.Path);

    public static bool Matches(string operation, string action, string path)
    {
        if (operation == "release_free") return action == "PersonReleaseClubFreeTransfer";
        if (operation == "mutual_termination") return action == "PersonMutualTerminationContract";
        if (operation == "offer_to_clubs")
            return action == "PersonOfferToClubs";
        if (action != "PersonSetPlayersTransferStatus") return false;

        var parts = path.Split('>');
        if (parts.Length < 2) return false;
        var parent = parts[^2].Trim().ToLowerInvariant();
        var choice = parts[^1].Trim().ToLowerInvariant();
        return operation switch
        {
            "transfer_list" => parent is "转会状态" or "transfer status" &&
                choice is "列入转会名单" or "transfer listed" or "listed" or "list for transfer",
            "unlist" => parent is "转会状态" or "transfer status" &&
                choice is "没有定位" or "not set" or "unspecified",
            "loan_list" => parent is "租借状态" or "loan status" &&
                choice is "可以租借" or "available for loan" or "listed for loan",
            _ => false
        };
    }
}
