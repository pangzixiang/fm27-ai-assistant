using System;

namespace Fm27AiAssistant.Core.Domain;

/// <summary>Menu evidence is copied on the UI thread before the native menu closes.</summary>
public readonly record struct PersonMenuResult(bool Ok, string MatchedEntry)
{
    public (int PersonId, string Action, string Path)? Disabled { get; init; }
    public bool HasFutureTransfer { get; init; }
    public bool InvocationFailed { get; init; }
    // Only a genuine miss before invocation permits another route. A disabled entry is a decision by FM.
    public bool CanTryRenewalFallback => !Ok && !InvocationFailed && !HasFutureTransfer && Disabled is null;
}

/// <summary>
/// Pure, offline-testable rules for binding a recruitment context menu to a player record (v2.1.36).
/// FM27 exposes several <c>PluginContextMenuBindings</c> containers that can all be bound to the same person:
/// the player profile's own action menus and the table rows of a search / shortlist / market table. The profile
/// menus are the ones that carry the transfer and loan bid actions, so container selection has to be deterministic
/// instead of "first element that happens to match".
/// </summary>
public static class RecruitmentMenuRules
{
    /// <summary>Score of a plain table-row menu; every profile action container scores higher.</summary>
    public const int FallbackRowScore = 0;

    /// <summary>Score of the profile's dropdown action menu.</summary>
    public const int ActionsDropdownScore = 1;

    /// <summary>Score of the profile's action bar.</summary>
    public const int ActionsBarScore = 2;

    /// <summary>Score of the profile's frame action menu (highest priority).</summary>
    public const int FrameActionsScore = 3;

    /// <summary>
    /// Priority of a context-menu container: FrameActions &gt; ActionsBar &gt; ActionsDropdown &gt; any other row.
    /// A caller keeps the menu with the highest score, so a profile action menu always beats a table row that is
    /// bound to the same person.
    /// </summary>
    public static int RankMenuContainer(bool isFrameActions, bool isActionsBar, bool isActionsDropdown)
    {
        if (isFrameActions) return FrameActionsScore;
        if (isActionsBar) return ActionsBarScore;
        if (isActionsDropdown) return ActionsDropdownScore;
        return FallbackRowScore;
    }

    /// <summary>Language-independent FM27 action IDs that start a transfer or loan bid for a player.</summary>
    public static readonly string[] TransferBidActionIds = ["PersonMakeOfferForPlayer"];

    /// <summary>Localized menu labels used when FM27 does not expose the action ID.</summary>
    public static readonly string[] TransferBidFallbackKeywords =
        ["提出报价", "转会报价", "租借报价", "Make Offer", "Make an Offer"];

    /// <summary>
    /// A menu is bound to exactly the requested record when it carries the target person and no other person.
    /// A menu that also carries a second person (for example a multi-row table menu) is never a safe target.
    /// </summary>
    public static bool MatchesPersonContext(bool hasTargetPerson, bool hasOtherPerson) =>
        hasTargetPerson && !hasOtherPerson;
}
