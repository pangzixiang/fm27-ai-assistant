using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;
using Editor = Fm27AiAssistant.Core.Domain.RegistrationDraftRules.Editor;

namespace Fm27AiAssistant.Core.Tests;

public sealed class RegistrationDraftRulesTests
{
    private static readonly Editor Clean = new("意大利足球甲级联赛", "意甲", false, true, 2, [83, 51]);
    private static readonly SquadRegistrationSnapshot Page = new()
    {
        CompetitionName = "意大利足球甲级联赛",
        IsPageOpen = true, HasUnconfirmedChanges = true, CanConfirm = true, AllRulesMet = false,
        Players =
        [
            new() { PlayerId = 51, IsRegistered = true },
            new() { PlayerId = 80, IsRegistered = false },
            new() { PlayerId = 83, IsRegistered = true }
        ]
    };

    [Fact]
    public void CompleteExplicitCleanEditorOutweighsAnEnabledUndoButton()
    {
        foreach (var name in new[] { Clean.Competition, Clean.ShortName })
        {
            var result = RegistrationDraftRules.Reconcile(Page with { CompetitionName = name }, Clean);
            Assert.False(result.HasUnconfirmedChanges);
            Assert.False(result.HasMadeChanges);
            Assert.True(result.CanUndoChanges);
            Assert.Equal(2, result.RegisteredPlayersCount);
            Assert.False(result.AllRulesMet);
            Assert.True(result.CanConfirm);
            Assert.Equal(Page.Players, result.Players);
        }
    }

    [Fact]
    public void ActiveDraftRemainsPendingEvenWithoutUndoOrACompleteList()
    {
        var dirty = Clean with { HasMadeChanges = true, CanUndoChanges = false, RegisteredIds = null };
        var result = RegistrationDraftRules.Reconcile(Page with { HasUnconfirmedChanges = false }, dirty);
        Assert.True(result.HasUnconfirmedChanges);
        Assert.True(result.HasMadeChanges);
        Assert.False(result.CanUndoChanges);
    }

    [Fact]
    public void MissingFalseOrConflictingEvidenceNeverClearsTheDraftGuard()
    {
        foreach (var editor in new Editor?[]
        {
            null, Clean with { Competition = "杯赛" }, Clean with { HasMadeChanges = null },
            Clean with { RegisteredCount = null }, Clean with { RegisteredCount = 3 },
            Clean with { RegisteredIds = null }, Clean with { RegisteredIds = [83, 80] },
            Clean with { RegisteredIds = [83, 83] }, Clean with { RegisteredIds = [83, 0] }
        })
        {
            var result = RegistrationDraftRules.Reconcile(Page with { HasUnconfirmedChanges = false }, editor);
            Assert.True(result.HasUnconfirmedChanges);
            Assert.Null(result.HasMadeChanges);
            Assert.Contains("Do not resubmit", result.Note);
        }
    }

    [Fact]
    public void PartialVisibleRowsCannotCertifyTheFullSelection()
    {
        foreach (var page in new[]
        {
            Page with { CompetitionName = "" }, Page with { Players = [] },
            Page with { Players = Page.Players.Take(2).ToList() },
            Page with { Players = [.. Page.Players, new() { PlayerId = 51 }] },
            Page with { Players = [.. Page.Players, new() { PlayerId = 0 }] }
        })
        {
            var result = RegistrationDraftRules.Reconcile(page, Clean);
            Assert.True(result.HasUnconfirmedChanges);
            Assert.Null(result.HasMadeChanges);
        }
    }

    [Fact]
    public void AClosedPageDoesNotInheritAnOldEditorsChanges()
    {
        var closed = new SquadRegistrationSnapshot { NavigationHint = "Open registration" };
        Assert.Same(closed, RegistrationDraftRules.Reconcile(closed, Clean with { HasMadeChanges = true }));
    }
}
