using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;
using Kind = Fm27AiAssistant.Core.Models.AssistantActionKind;

namespace Fm27AiAssistant.Core.Tests;

public class ExistingSettingsTests
{
    private sealed class Gateway(GameActionApplyResult first) : IGameGateway
    {
        public int Calls { get; private set; }
        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken token = default) =>
            Task.FromResult(new GameSnapshot { Save = new() { ClubId = "7", SaveFileName = "fixture.fm" }, CanApplyWrites = true });
        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken token = default) =>
            Task.FromResult(++Calls == 1 ? first : new() { ObservedStatus = VerificationStatus.Applied, Submitted = true });
        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken token = default) =>
            throw new InvalidOperationException("The native observation must be sufficient.");
    }

    private static ActionStep Step(Kind kind, int n) => new()
    {
        StepId = n.ToString(), Kind = kind, RequiresOutsideMatch = true,
        TargetPlayerId = kind is Kind.ApplyPreMatchRole or Kind.ManagePlayerTransferStatus ? 40 + n : null,
        Parameters = kind switch
        {
            Kind.ApplyPreMatchRole => new() { ["slotIndex"] = n.ToString(), ["role"] = "MC", ["phase"] = "ip" },
            Kind.ApplyTeamTrainingSession => new() { ["date"] = "2036-02-29", ["slotIndex"] = n.ToString(), ["sessionName"] = "Tactics" },
            Kind.ApplyTeamTrainingIntensity => new() { ["conditionBand"] = n.ToString(), ["level"] = "2" },
            Kind.ManageStaffResponsibility => new() { ["duty"] = $"Task {n}", ["assignee"] = "delegate" },
            Kind.ManagePlayerTransferStatus => new() { ["operation"] = "loan_list", ["playerId"] = (40+n).ToString(), ["expectedCurrent"] = $"Player {n}" },
            _ => throw new ArgumentOutOfRangeException()
        }
    };

    private static GameActionApplyResult Observation(Kind kind) => kind switch
    {
        Kind.ApplyPreMatchRole => ExistingSettings.Confirmed("Midfielder", "", new
        {
            slotIndex = 1, role = "MC", phase = "ip", observedPlayerId = 41,
            roleName = "Midfielder", beforeRoleName = "Midfielder", beforeMask = "128", requestedMask = "128", observedMask = "128"
        }),
        Kind.ApplyTeamTrainingSession => ExistingSettings.Session("2036-02-29", 1, "Tactics"),
        Kind.ApplyTeamTrainingIntensity => ExistingSettings.Confirmed("Normal", "", new { conditionBand = 1, level = 2, displayName = "Normal" }),
        Kind.ManageStaffResponsibility => ExistingSettings.Confirmed("Task 1: delegate John", "", new { duty = "Task 1", human = false, clean = true }),
        Kind.ManagePlayerTransferStatus => ExistingSettings.Confirmed("loan_list", "", new
            { operation = "loan_list", observedPlayerId = 41, observedPlayerName = "Player 1", listed = true }),
        _ => throw new ArgumentOutOfRangeException()
    };

    private static async Task Run(ActionStep first, ActionStep next, GameActionApplyResult proof, bool proceed)
    {
        var game = new Gateway(proof);
        var result = await new ActionExecutionEngine(game).ConfirmAndApplyAsync(new() { Steps = [first, next] });
        Assert.Equal(proceed ? VerificationStatus.Applied : VerificationStatus.PartialStopped, result.OverallStatus);
        Assert.Equal(proceed ? 2 : 1, game.Calls);
        Assert.False(result.StepOutcomes[0].SubmittedToGame);
        if (proceed) Assert.True(result.StepOutcomes[1].SubmittedToGame);
    }

    [Theory]
    [InlineData(Kind.ApplyPreMatchRole)]
    [InlineData(Kind.ApplyTeamTrainingSession)]
    [InlineData(Kind.ApplyTeamTrainingIntensity)]
    [InlineData(Kind.ManageStaffResponsibility)]
    [InlineData(Kind.ManagePlayerTransferStatus)]
    public async Task ExistingControlMustBeProvedAndIndependent(Kind kind)
    {
        var first = Step(kind, 1);
        var next = Step(kind, 2);
        var proof = Observation(kind);
        await Run(first, next, proof, true);
        await Run(next, first, proof, false);
        await Run(first, first with { StepId = "2" }, proof, false);
        await Run(first, next with { Kind = Kind.ManageContractOffer }, proof, false);
        await Run(first, next, proof with { AlreadyConfigured = null }, false);
        await Run(first, next, proof with { ReadbackUnsupported = true }, false);
        await Run(first, next, proof with { ReadbackAfter = "different" }, false);
        await Run(first, next, proof with { StopReason = "dialog" }, false);
        foreach (var field in proof.Evidence!.Value.EnumerateObject())
        {
            var data = proof.Evidence.Value.EnumerateObject().Where(x => x.Name != field.Name)
                .ToDictionary(x => x.Name, x => x.Value);
            await Run(first, next, proof with { Evidence = JsonSerializer.SerializeToElement(data) }, false);
        }
    }

    [Fact]
    public async Task NativeRoleSurvivesTranslationWhileBindingTheDropdown()
    {
        const Kind kind = Kind.ApplyPreMatchRole;
        var first = Step(kind, 1);
        first.Parameters["role"] = "Centre Back";
        GameActionApplyResult Localized(string before) =>
            ExistingSettings.Confirmed("中后卫", "", new
            {
                slotIndex = 1, role = "Centre Back", phase = "ip", observedPlayerId = 41,
                beforeRoleName = "Centre Back", roleName = "中后卫", beforeMask = before,
                requestedMask = "2", observedMask = "2"
            }) with { ReadbackBefore = "Centre Back" };
        await Run(first, Step(kind, 2), Localized("2"), true);
        await Run(first, Step(kind, 2), Localized("4"), false);
        await Run(first, Step(kind, 2), Localized("2") with { ReadbackBefore = "Anchor" }, false);
    }

    [Fact]
    public async Task StaffDutyMustMatchItsDisplayedOwner()
    {
        const Kind kind = Kind.ManageStaffResponsibility;
        var first = Step(kind, 1);
        var next = Step(kind, 2);
        var delegated = Observation(kind);
        var human = ExistingSettings.Confirmed("Task 1: human", "", new { duty = "Task 1", human = true, clean = true });
        await Run(first, next, delegated with { ReadbackBefore = human.ReadbackBefore, ReadbackAfter = human.ReadbackAfter }, false);
        first.Parameters["assignee"] = "human";
        await Run(first, next, human, true);
        await Run(first, next, human with { ReadbackBefore = delegated.ReadbackBefore, ReadbackAfter = delegated.ReadbackAfter }, false);
    }

    [Fact]
    public async Task ExistingListingDoesNotAuthorizeOfferOrRelease()
    {
        const Kind kind = Kind.ManagePlayerTransferStatus;
        foreach (var op in new[] { "offer_to_clubs", "release_free", "mutual_termination", "unlist" })
        {
            var next = Step(kind, 2);
            next.Parameters["operation"] = op;
            await Run(Step(kind, 1), next, Observation(kind), false);
        }
    }
}
