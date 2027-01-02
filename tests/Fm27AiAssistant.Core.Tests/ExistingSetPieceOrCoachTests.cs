using System.Text.Json;
using System.Text.Json.Nodes;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;
using static Fm27AiAssistant.Core.Domain.ExistingSetPieceOrCoach;

namespace Fm27AiAssistant.Core.Tests;

public sealed class ExistingSetPieceOrCoachTests
{
    private static ActionStep Move(string side = "left", string player = "Mina Ray") => new()
    {
        Kind = AssistantActionKind.ManageSetPieceTakers, RequiresOutsideMatch = true,
        Parameters = { ["kind"] = "corner", ["side"] = side, ["operation"] = "move", ["player"] = player, ["toOrder"] = "1" }
    };

    private static SetPieceTakersSnapshot Takers(int? id = 17) => new()
    {
        IsOpen = true, ActiveKind = "corner",
        Sides = [new() { Side = "left", Takers = [new() { Order = 1, PlayerId = id, Name = "Mina Ray" }] }]
    };

    private static ActionStep Rule(string key = "change_if_missed", bool enabled = false) => new()
    {
        Kind = AssistantActionKind.ManagePenalties, RequiresOutsideMatch = true,
        Parameters = { ["operation"] = "set_rule", ["rule"] = key, ["enabled"] = enabled ? "true" : "false" }
    };

    private static PenaltiesSnapshot Penalties(bool enabled = false) => new()
    {
        IsOpen = true, Rules = [new() { Key = "change_if_missed", Enabled = enabled }],
        Takers = [new() { Order = 1, PlayerId = 17, Name = "Mina Ray" }]
    };

    private static ActionStep Coach(string name = "Mina Ray", string area = "fitness", bool assigned = true) => new()
    {
        Kind = AssistantActionKind.ManageCoachAssignments, RequiresOutsideMatch = true,
        Parameters = { ["operation"] = assigned ? "assign" : "unassign", ["coach"] = name, ["area"] = area }
    };

    private static CoachAssignmentsSnapshot Grid(bool assigned = true, bool enabled = true) => new()
    {
        IsPageOpen = true,
        Areas = CoachAssignmentRules.Areas.Select(a => new CoachAreaSummarySnapshot { Key = a.Key, WorkloadCode = 1 }).ToList(),
        Coaches = [new()
        {
            Name = "Mina Ray", Role = "Coach",
            Areas = CoachAssignmentRules.Areas.Select(a => new CoachAssignmentCellSnapshot
                { AreaKey = a.Key, Assigned = assigned, Enabled = enabled }).ToList()
        }]
    };

    private static GameActionApplyResult Alter(GameActionApplyResult result, string key, JsonNode? value)
    {
        var evidence = JsonNode.Parse(result.Evidence!.Value.GetRawText())!;
        evidence[key] = value;
        return result with { Evidence = JsonSerializer.SerializeToElement(evidence) };
    }

    private static void Uncertain(GameActionApplyResult result)
    {
        Assert.False(result.Submitted);
        Assert.NotEqual(VerificationStatus.Applied, result.ObservedStatus);
        Assert.NotEqual(true, result.AlreadyConfigured);
        Assert.Null(result.Evidence);
    }

    [Theory]
    [InlineData("Mina Ray", true)]
    [InlineData("17", false)]
    public void IndependentListsRequireExactTakerAndPosition(string player, bool bound)
    {
        var step = Move(player: player);
        var other = Move("right");
        if (bound)
        {
            step.Parameters["fromOrder"] = "1";
            step.Parameters["takerId"] = "17";
        }
        var existing = CheckSetPieceOrder(step, Takers(), Takers());
        Assert.True(CanContinue([step, other], step, existing));
        Assert.False(CanContinue([step, Move()], step, existing));
        Assert.False(CanContinue([step, Rule()], step, existing));
        Assert.False(CanContinue([step, other], step, existing with { ReadbackBefore = "1. Jo Dunn", ReadbackAfter = "1. Jo Dunn" }));
        Assert.False(CanContinue([step, other], step, Alter(existing, "observedOrder", 2)));
        Assert.False(CanContinue([step, other], step, Alter(existing, "observedPlayerId", 18)));
        Assert.False(CanContinue([step, other], step, Alter(existing, "fromOrder", 2)));
        Assert.False(CanContinue([step, other], step, Alter(existing, "side", "right")));
        if (bound)
        {
            Assert.False(CanContinue([step, other], step, Alter(existing, "observedPlayerName", "Mina Ray Jr")));
            step.Parameters.Remove("takerId");
            Assert.False(CanContinue([step, other], step, existing));
        }
    }

    [Fact]
    public void NoProofForUnboundPlayerChangedPageOrAmbiguousName()
    {
        Uncertain(CheckSetPieceOrder(Move(player: "Ray"), Takers(), Takers()));
        Uncertain(CheckSetPieceOrder(Move(), Takers(null), Takers(null)));
        Uncertain(CheckSetPieceOrder(Move(), Takers(), Takers(19)));
        Uncertain(CheckSetPieceOrder(Move(), Takers(), Takers() with { ActiveKind = "throw" }));
        var duplicate = Takers();
        duplicate.Sides[0].Takers.Add(new() { Order = 2, PlayerId = 19, Name = "Mina Ray" });
        Uncertain(CheckSetPieceOrder(Move(), duplicate, duplicate));
    }

    [Fact]
    public void PenaltyOrderNeedsIdentityAndCannotShareItsListOrMixWithRules()
    {
        var step = Move() with { Kind = AssistantActionKind.ManagePenalties };
        step.Parameters.Remove("kind");
        step.Parameters.Remove("side");
        var existing = CheckPenaltyOrder(step, Penalties(), Penalties());
        Assert.True(existing.AlreadyConfigured);
        Assert.False(existing.Submitted);
        Assert.False(CanContinue([step, Rule()], step, existing));
        Assert.False(CanContinue([step, step with { StepId = "two" }], step, existing));
        step.Parameters["fromOrder"] = "1";
        step.Parameters.Remove("player");
        Uncertain(CheckPenaltyOrder(step, Penalties(), Penalties()));
        step.Parameters["player"] = "Ray";
        Uncertain(CheckPenaltyOrder(step, Penalties(), Penalties()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RuleMustMatchOnBothReadsAndHaveAnIndependentSwitch(bool enabled)
    {
        var step = Rule(enabled: enabled);
        var other = Rule("allow_two_goals");
        var existing = CheckRule(step, Penalties(enabled), Penalties(enabled));
        Assert.False(existing.Submitted);
        Assert.True(existing.AlreadyConfigured);
        Assert.True(CanContinue([step, other], step, existing));
        Assert.False(CanContinue([step, Rule()], step, existing));
        Assert.False(CanContinue([step, Rule("unknown")], step, existing));
        var opposite = $"change_if_missed={(enabled ? "off" : "on")}";
        Assert.False(CanContinue([step, other], step, existing with { ReadbackBefore = opposite, ReadbackAfter = opposite }));
        Assert.False(CanContinue([step, other], step, Alter(existing, "observedEnabled", !enabled)));
        Assert.False(CanContinue([step, other], step, Alter(existing, "enabled", enabled.ToString())));
        Uncertain(CheckRule(step, Penalties(!enabled), Penalties(enabled)));
        Uncertain(CheckRule(step, Penalties(enabled), Penalties(!enabled)));
        Uncertain(CheckRule(step, Penalties(enabled), Penalties(enabled) with { Rules = [] }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAnExactUniqueCoachAndAnEditableIndependentCellCanAdvance(bool assigned)
    {
        var step = Coach(assigned: assigned);
        var other = Coach(area: "gk", assigned: !assigned);
        var existing = CheckCoach(step, Grid(assigned), Grid(assigned));
        var opposite = $"Mina Ray / fitness: {(assigned ? "unassigned" : "assigned")}";
        Assert.False(CanContinue([step, other], step, existing with { ReadbackBefore = opposite, ReadbackAfter = opposite }));
        Assert.False(existing.Submitted);
        Assert.True(existing.AlreadyConfigured);
        Assert.True(CanContinue([step, other, Coach("Jo Dunn")], step, existing));
        Assert.False(CanContinue([step, Coach("mina ray")], step, existing));
        Assert.False(CanContinue([step, Coach("Ray")], step, existing));
        Assert.False(CanContinue([step, Coach("Mina Ray Jr")], step, existing));
        Assert.False(CanContinue([step, Coach(area: "unknown")], step, existing));
        Assert.False(CanContinue([step, other], step, Alter(existing, "observedAssigned", !assigned)));
        Assert.False(CanContinue([step, other], step, Alter(existing, "observedCoach", "Mina Ray Jr")));
        Assert.False(CanContinue([step, other], step, Alter(existing, "observedArea", "gk")));
        Uncertain(CheckCoach(Coach("Ray", assigned: assigned), Grid(assigned), Grid(assigned)));
        Uncertain(CheckCoach(step, Grid(!assigned), Grid(assigned)));
        Uncertain(CheckCoach(step, Grid(assigned), Grid(assigned, false)));
        var duplicate = Grid(assigned);
        duplicate.Coaches.Add(duplicate.Coaches[0]);
        Uncertain(CheckCoach(step, Grid(assigned), duplicate));
    }

    [Theory]
    [InlineData("set_captain", "17")]
    [InlineData("set_vice_captain", "Jo Dunn")]
    public void CaptaincyCanBeProvedIndividuallyButCannotAdvance(string operation, string player)
    {
        var step = new ActionStep
        {
            Kind = AssistantActionKind.ManageCaptains, RequiresOutsideMatch = true,
            Parameters = { ["operation"] = operation, ["player"] = player }
        };
        var page = new CaptainsSnapshot
        {
            IsPageOpen = true, CaptainId = 17, CaptainName = "Mina Ray", ViceCaptainId = 18, ViceCaptainName = "Jo Dunn"
        };
        var existing = CheckCaptain(step, page, page);
        Assert.True(existing.AlreadyConfigured);
        Assert.False(existing.Submitted);
        Assert.False(CanContinue([step, step with { StepId = "two" }], step, existing));
        Uncertain(CheckCaptain(step, page, page with { CaptainId = 19, ViceCaptainId = 19 }));
        Uncertain(CheckCaptain(step, page, page with { IsPageOpen = false }));
    }

    [Fact]
    public void FlagsMalformedTargetsOrUnrelatedReceiptsDoNotAdvance()
    {
        var step = Rule();
        var other = Rule("change_already_taken");
        var existing = CheckRule(step, Penalties(), Penalties());
        foreach (var result in new[]
        {
            existing with { AlreadyConfigured = null }, existing with { Submitted = true },
            existing with { ReadbackUnsupported = true }, existing with { FlowStateNeedsRefresh = true },
            existing with { ObservedStatus = VerificationStatus.Unverified }, existing with { StopReason = "stop" },
            existing with { NextAction = "refresh" }, existing with { ReadbackAfter = "other" },
            existing with { Evidence = null }, existing with { Evidence = JsonSerializer.SerializeToElement(1) }
        })
            Assert.False(CanContinue([step, other], step, result));
        Assert.False(CanContinue([step, other with { StepId = step.StepId }], step, existing));
        Assert.False(CanContinue([step, other with { RequiresDuringMatch = true }], step, existing));
        Assert.False(CanContinue([step, other], Rule(), existing));
        other.Parameters["bindingPath"] = "unexpected";
        Assert.False(CanContinue([step, other], step, existing));
    }

    private sealed class Gateway(GameActionApplyResult existing) : IGameGateway
    {
        public int Calls { get; private set; }
        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameSnapshot { Save = new() { ClubId = "7", SaveFileName = "fixture.fm" }, CanApplyWrites = true });
        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken token = default) =>
            Task.FromResult(++Calls == 1 ? existing : new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied });
        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken token = default) =>
            throw new InvalidOperationException("No polling after a confirmed result.");
    }

    [Theory]
    [InlineData("rule", true)]
    [InlineData("coach", true)]
    [InlineData("order", true)]
    [InlineData("order", false)]
    public async Task EngineSubmitsOnlyTheNextIndependentAction(string target, bool independent)
    {
        var (first, next, existing) = target switch
        {
            "rule" => (Rule(), Rule("allow_two_goals"), CheckRule(Rule(), Penalties(), Penalties())),
            "coach" => (Coach(), Coach(area: "gk"), CheckCoach(Coach(), Grid(), Grid())),
            _ => (Move(), Move(independent ? "right" : "left"), CheckSetPieceOrder(Move(), Takers(), Takers()))
        };
        var gateway = new Gateway(existing);
        var proposal = new ActionProposal { Steps = [first, next] };
        var result = await new ActionExecutionEngine(gateway).ConfirmAndApplyAsync(proposal, includeReadbackSnapshot: false);
        Assert.Equal(independent ? VerificationStatus.Applied : VerificationStatus.PartialStopped, result.OverallStatus);
        Assert.Equal(independent ? 2 : 1, gateway.Calls);
        Assert.False(result.StepOutcomes[0].SubmittedToGame);
        Assert.True(result.StepOutcomes[0].AlreadyConfigured);
        Assert.Equal(existing.Evidence!.Value.GetRawText(), result.StepOutcomes[0].Evidence!.Value.GetRawText());
        if (independent) Assert.True(result.StepOutcomes[1].SubmittedToGame);
    }
}
