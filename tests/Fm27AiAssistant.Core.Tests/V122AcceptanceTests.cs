using System.Text.Json;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V122AcceptanceTests
{
    private static ActiveDialogSnapshot Dialog(string title, string body, params string[] buttons) => new()
    {
        IsOpen = true,
        Title = title,
        Body = body,
        PrimaryLabel = buttons.FirstOrDefault(),
        Buttons = buttons.ToList()
    };

    [Fact]
    public void DialogIdentityComparesTitleBodyAndButtons()
    {
        var first = DialogIdentity.From(Dialog("有受伤的球员", "injuredplayer", "确定"));
        var same = DialogIdentity.From(Dialog("有受伤的球员", "injuredplayer", "确定"));
        var otherBody = DialogIdentity.From(Dialog("有受伤的球员", "other", "确定"));
        var otherButtons = DialogIdentity.From(Dialog("有受伤的球员", "injuredplayer", "确定", "取消"));

        Assert.True(first.Matches(same));
        Assert.Equal(first.Key, same.Key);
        Assert.False(first.Matches(otherBody));
        Assert.False(first.Matches(otherButtons));
        Assert.False(first.Matches(DialogIdentity.From(null)));
    }

    [Fact]
    public void DialogTransitionIsClosedWhenTheDialogDisappears()
    {
        var before = DialogIdentity.From(Dialog("有受伤的球员", "injuredplayer", "确定"));
        Assert.Equal(DialogTransition.Closed, DialogTransitionClassifier.Classify(before, new DialogIdentity?[] { before, null }));
        Assert.Equal(DialogTransition.Closed, DialogTransitionClassifier.Classify(before, new DialogIdentity?[] { null, null }));
    }

    [Fact]
    public void DialogTransitionIsReopenedWhenTheSameDialogComesBack()
    {
        var before = DialogIdentity.From(Dialog("有受伤的球员", "injuredplayer", "确定"));
        Assert.Equal(DialogTransition.ReopenedSame, DialogTransitionClassifier.Classify(before, new DialogIdentity?[] { null, before }));
        Assert.Equal(DialogTransition.ReopenedSame, DialogTransitionClassifier.Classify(before, new DialogIdentity?[] { before, null, before }));
    }

    [Fact]
    public void DialogTransitionIsReplacedWhenAnotherDialogOpens()
    {
        var before = DialogIdentity.From(Dialog("请确定", "confirm", "是", "否"));
        var next = DialogIdentity.From(Dialog("提交现在的号码分配吗?", "shirtnumbers", "是", "否"));
        Assert.Equal(DialogTransition.ReplacedByOther, DialogTransitionClassifier.Classify(before, new DialogIdentity?[] { before, next }));
        Assert.Equal(DialogTransition.ReplacedByOther, DialogTransitionClassifier.Classify(before, new DialogIdentity?[] { null, next }));
    }

    [Fact]
    public void DialogTransitionIsStillOpenWhenNothingChanges()
    {
        var before = DialogIdentity.From(Dialog("有受伤的球员", "injuredplayer", "确定"));
        Assert.Equal(DialogTransition.StillOpen, DialogTransitionClassifier.Classify(before, new DialogIdentity?[] { before, before }));
        Assert.Equal(DialogTransition.StillOpen, DialogTransitionClassifier.Classify(before, Array.Empty<DialogIdentity?>()));
    }

    [Fact]
    public void SameTitleWithAnotherBodyIsADifferentDialog()
    {
        var before = DialogIdentity.From(Dialog("请确定", "confirm", "是"));
        var after = DialogIdentity.From(Dialog("请确定", "shirtnumbers", "是"));
        Assert.NotEqual(before.Key, after.Key);
        Assert.Equal(DialogTransition.ReplacedByOther, DialogTransitionClassifier.Classify(before, new DialogIdentity?[] { after }));
    }

    [Fact]
    public void ReopenTrackerStopsAfterTheThreshold()
    {
        var tracker = new DialogReopenTracker();
        var identity = DialogIdentity.From(Dialog("有受伤的球员", "injuredplayer", "确定"));

        Assert.Equal(1, tracker.Record(identity, DialogTransition.ReopenedSame));
        Assert.False(tracker.RequiresInGameAction(1));
        Assert.Equal(2, tracker.Record(identity, DialogTransition.ReopenedSame));
        Assert.True(tracker.RequiresInGameAction(2));

        Assert.Equal(0, tracker.Record(identity, DialogTransition.Closed));
        Assert.Equal(1, tracker.Record(identity, DialogTransition.StillOpen));
    }

    [Theory]
    [InlineData("门将 43 戈勒尔 6.7 正常", "门将", 43, "戈勒尔", 6.7, "正常", false)]
    [InlineData("后卫中 31 达尔道伊 6.6 热情高涨", "后卫中", 31, "达尔道伊", 6.6, "热情高涨", false)]
    [InlineData("替补2 42 泽夫克 - 正常", "替补2", 42, "泽夫克", null, "正常", true)]
    [InlineData("GK 43 John Smith 6.7 Fit", "GK", 43, "John Smith", 6.7, "Fit", false)]
    [InlineData("翼卫左 22 1 迪亚洛 6.8 正常", "翼卫左", 22, "迪亚洛", 6.8, "正常", false)]
    [InlineData("前腰中 1 20 安布罗瑟 7.1 垂头丧气", "前腰中", 20, "安布罗瑟", 7.1, "垂头丧气", false)]
    [InlineData("前锋中 1 11 罗德里格兹 7.0 正常", "前锋中", 11, "罗德里格兹", 7.0, "正常", false)]
    [InlineData("GK 1 1 John Smith 6,7 Fit", "GK", 1, "John Smith", 6.7, "Fit", false)]
    [InlineData("Sub1 12 Peter Pan", "Sub1", 12, "Peter Pan", null, null, true)]
    public void VisibleLineupParserReadsSlotNumberNameRatingAndCondition(
        string raw, string slot, int number, string name, double? rating, string? condition, bool substitute)
    {
        var row = VisibleLineupParser.Parse(raw);
        Assert.NotNull(row);
        Assert.Equal(slot, row!.SlotLabel);
        Assert.Equal(number, row.ShirtNumber);
        Assert.Equal(name, row.Name);
        Assert.Equal(rating, row.Rating);
        Assert.Equal(condition, row.ConditionText);
        Assert.Equal(substitute, row.IsSubstitute);
        Assert.Equal(!substitute, row.IsStarter);
    }

    [Theory]
    [InlineData("")]
    [InlineData("阵容")]
    [InlineData("43 戈勒尔 6.7 正常")]
    [InlineData("门将 43")]
    [InlineData("门将 1 6.7 正常")]
    [InlineData("门将 1 22 6.7 正常")]
    [InlineData("门将 43 6.7 正常")]
    public void VisibleLineupParserRejectsRowsWithoutASlotAndName(string raw) =>
        Assert.Null(VisibleLineupParser.Parse(raw));

    [Fact]
    public void BadgedAndUnreadableStartersKeepFollowingSlotsStable()
    {
        var rows = VisibleLineupParser.ParseAll(new[]
        {
            "门将 1 弗洛雷斯 6.5 正常", "后卫中 8 6.7 正常", "翼卫左 22 1 迪亚洛 6.8 正常",
            "前腰中 20 1 安布罗瑟 7.4 焦躁", "前锋中 11 罗德里格兹 7.0 正常"
        });
        Assert.Equal(new int?[] { 0, 2, 3, 4 }, rows.Starters.Select(row => row.StarterIndex));
        Assert.Equal("后卫中 8 6.7 正常", Assert.Single(rows.Unparsed));
    }

    [Fact]
    public void ParseAllSplitsStartersSubstitutesAndUnparsedRows()
    {
        var result = VisibleLineupParser.ParseAll(new[] { "门将 43 戈勒尔 6.7 正常", "替补2 42 泽夫克 - 正常", "阵容", null });
        Assert.Single(result.Starters);
        Assert.Single(result.Substitutes);
        Assert.Single(result.Unparsed);
        Assert.True(result.HasUsableLineup);
    }

    [Fact]
    public void StarterSetAcceptsTenPlayersAfterARedCard()
    {
        var ten = Enumerable.Range(1, 10).Select(i => "p" + i).ToArray();
        var eleven = Enumerable.Range(1, 11).Select(i => "p" + i).ToArray();
        var twelve = Enumerable.Range(1, 12).Select(i => "p" + i).ToArray();

        Assert.True(LineupReadbackRules.IsUsableStarterSet(ten));
        Assert.True(LineupReadbackRules.IsUsableStarterSet(eleven));
        Assert.False(LineupReadbackRules.IsUsableStarterSet(twelve));
        Assert.False(LineupReadbackRules.IsUsableStarterSet(Array.Empty<string>()));
        Assert.False(LineupReadbackRules.IsUsableStarterSet(new[] { "p1", "p1" }));
    }

    [Fact]
    public void NegotiationIsActiveWhileThePanelIsVisible()
    {
        var promises = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs { PanelVisible = true, PromisesVisible = true });
        Assert.True(promises.IsActive);
        Assert.Equal(ContractNegotiationStage.Promises, promises.Stage);

        var terms = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs { PanelVisible = true, TermsVisible = true });
        Assert.True(terms.IsActive);
        Assert.Equal(ContractNegotiationStage.Terms, terms.Stage);

        var started = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs { PanelVisible = true });
        Assert.True(started.IsActive);
        Assert.Equal(ContractNegotiationStage.Started, started.Stage);
    }

    [Fact]
    public void NegotiationStaysActiveAfterASubmittedOfferWithoutThePanel()
    {
        var submitted = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs
        {
            HasRecentProposal = true,
            ProposalSubmittedToGame = true,
            LastProposalId = "60ff0146c2"
        });
        Assert.True(submitted.IsActive);
        Assert.Equal(ContractNegotiationStage.Submitted, submitted.Stage);
        Assert.Equal("60ff0146c2", submitted.LastProposalId);
        Assert.True(submitted.SubmittedToGame);

        var awaiting = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs
        {
            HasRecentProposal = true,
            ProposalSubmittedToGame = true,
            PendingInboxMessageId = "458786"
        });
        Assert.True(awaiting.IsActive);
        Assert.Equal(ContractNegotiationStage.AwaitingResponse, awaiting.Stage);
        Assert.Equal("458786", awaiting.PendingInboxMessageId);
        Assert.Contains("458786", awaiting.NextAction);
    }

    [Fact]
    public void NegotiationIsInactiveForAnotherPlayerOrWithoutAProposal()
    {
        var mismatch = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs { PanelVisible = true, PlayerMatches = false });
        Assert.False(mismatch.IsActive);
        Assert.True(mismatch.PlayerMismatch);
        Assert.Equal(ContractNegotiationStage.None, mismatch.Stage);

        var finalized = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs
        {
            HasRecentProposal = true,
            ProposalSubmittedToGame = true,
            ProposalFinalized = true
        });
        Assert.False(finalized.IsActive);

        var none = NegotiationStageMapper.Evaluate(new ContractNegotiationInputs());
        Assert.False(none.IsActive);
        Assert.Equal(ContractNegotiationStage.None, none.Stage);
    }

    [Fact]
    public void NavigationReachedButNotReadyIsNotAFailure()
    {
        var outcome = NavigationOutcome.Reached("bookmark", pageReady: false, "Transfer Activity page is open; its controls are not readable yet.");
        Assert.True(outcome.Navigated);
        Assert.False(outcome.PageReady);
        Assert.False(outcome.IsFailure);
        Assert.Equal("bookmark", outcome.Route);
    }

    [Fact]
    public void NavigationFailureListsVisibleEntries()
    {
        var outcome = NavigationOutcome.Failed("Could not find navigation entry for transfers.", new[] { "招募", "转会活动 3", "  " });
        Assert.True(outcome.IsFailure);
        Assert.False(outcome.Navigated);
        Assert.Equal(new[] { "招募", "转会活动 3" }, outcome.AvailableEntries);
    }

    [Fact]
    public void PlayerDetailAcceptsPlayerIdWithoutQuery()
    {
        var tool = GameToolCatalog.Definitions.Single(t => t.Name == "get_player_detail");
        using var schema = JsonDocument.Parse(tool.ParametersJsonSchema);
        Assert.True(schema.RootElement.GetProperty("properties").TryGetProperty("player_id", out _));
        Assert.Empty(schema.RootElement.GetProperty("required").EnumerateArray());
        Assert.Contains("player_id", tool.Description);
    }

    [Fact]
    public void ControlMatchFlowOffersClosePanel()
    {
        var tool = GameToolCatalog.Definitions.Single(t => t.Name == "control_match_flow");
        using var schema = JsonDocument.Parse(tool.ParametersJsonSchema);
        var properties = schema.RootElement.GetProperty("properties");
        var actions = properties.GetProperty("action").GetProperty("enum").EnumerateArray().Select(v => v.GetString()).ToList();
        Assert.Contains("close_panel", actions);
        Assert.True(properties.TryGetProperty("confirm_changes", out _));
        Assert.Contains("close_panel", tool.Description);
    }

    [Fact]
    public void ContractNegotiationSnapshotCarriesProposalFields()
    {
        var snapshot = new ContractNegotiationSnapshot
        {
            IsActive = true,
            Stage = "AwaitingResponse",
            LastProposalId = "60ff0146c2",
            SubmittedToGame = true,
            PendingInboxMessageId = "458786",
            NextAction = "respond_inbox_message",
            PlayerMismatch = false
        };

        Assert.True(snapshot.IsActive);
        Assert.Equal("AwaitingResponse", snapshot.Stage);
        Assert.Equal("60ff0146c2", snapshot.LastProposalId);
        Assert.True(snapshot.SubmittedToGame);
        Assert.Equal("458786", snapshot.PendingInboxMessageId);
    }

    [Theory]
    [InlineData(false, false, false, false, DirectActionVerdict.NotApplied)]
    [InlineData(true, true, false, false, DirectActionVerdict.Applied)]
    [InlineData(true, false, true, false, DirectActionVerdict.Applied)]
    [InlineData(true, false, false, true, DirectActionVerdict.Applied)]
    [InlineData(true, false, false, false, DirectActionVerdict.AppliedButUnconfirmed)]
    public void DirectActionVerificationSeparatesAppliedFromUnconfirmed(
        bool submitted, bool dialogChanged, bool flowChanged, bool expectedSignal, DirectActionVerdict expected)
    {
        var verdict = DirectActionVerification.Classify(new DirectActionObservation
        {
            Submitted = submitted,
            DialogChanged = dialogChanged,
            FlowStateChanged = flowChanged,
            ExpectedSignalObserved = expectedSignal
        });

        Assert.Equal(expected, verdict);
        Assert.Equal(expected switch
        {
            DirectActionVerdict.Applied => "applied",
            DirectActionVerdict.AppliedButUnconfirmed => "appliedButUnconfirmed",
            _ => "notApplied"
        }, DirectActionVerification.Describe(verdict));
    }
}
