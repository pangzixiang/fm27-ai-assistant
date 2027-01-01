using Fm27AiAssistant.Core.Models;

namespace Fm27AiAssistant.Core.Domain;

public static class ShirtNumberConfirmationRules
{
    public static bool IsConfirmation(ActiveDialogSnapshot dialog)
    {
        if (!dialog.IsOpen) return false;
        var text = $"{dialog.Title} {dialog.Body} {dialog.PrimaryLabel}";
        bool Contains(string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
        if (new[] { "清除", "取消", "撤销", "重置", "放弃", "删除", "清空", "clear", "cancel",
                "undo", "reset", "discard", "delete", "remove" }.Any(Contains)) return false;
        return (Contains("球衣号码") || Contains("squad numbers") || Contains("shirt numbers")) &&
            new[] { "确认", "确定", "提交", "confirm", "submit" }.Any(Contains);
    }

    public static bool CanAutoAssign(ShirtNumbersSnapshot page, bool dialogOpen) =>
        page.IsPageOpen && !dialogOpen && page.Players.Count > 0 &&
        page.Players.All(p => p.PlayerId > 0) &&
        page.Players.Select(p => p.PlayerId).Distinct().Count() == page.Players.Count;

    public static bool AutoAssignmentVerified(ShirtNumbersSnapshot before, ShirtNumbersSnapshot after, bool dialogOpen) =>
        CanAutoAssign(before, false) && CanAutoAssign(after, dialogOpen) &&
        before.Players.Select(p => p.PlayerId).ToHashSet().SetEquals(after.Players.Select(p => p.PlayerId)) &&
        after.Players.All(p => !p.NeedsNumber && p.CurrentNumber > 0) &&
        after.Players.Select(p => p.CurrentNumber).Distinct().Count() == after.Players.Count;

    // A read-only poll lacking the original button and dialog evidence cannot prove an earlier submission.
    public static VerificationStatus Observe(string? continueState, bool pageOpen, bool dialogOpen,
        bool confirmedDialog = false)
    {
        if (dialogOpen || string.Equals(continueState, "SquadNumbers", StringComparison.OrdinalIgnoreCase))
            return VerificationStatus.PendingInGame;
        return confirmedDialog && !pageOpen && !string.IsNullOrWhiteSpace(continueState)
            ? VerificationStatus.Applied : VerificationStatus.Unverified;
    }
}
