using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class MentoringRulesTests
{
    private static MentoringGroupSnapshot Group(string name, params int[] ids) =>
        new() { Name = name, Members = ids.Select(id => new MentoringMemberSnapshot { PlayerId = id }).ToList() };

    private static MentoringGroupsSnapshot Groups(params MentoringGroupSnapshot[] groups) =>
        new() { Groups = groups.ToList() };

    private static readonly MentoringGroupSnapshot A = Group("A", 21, 23, 22);
    private static readonly MentoringGroupSnapshot B = Group("B", 31, 33, 32);

    private static async Task<ActionStep> Stage(MentoringGroupsSnapshot groups, string operation,
        string player = "Alex", string? group = null, string expected = "A")
    {
        var args = new Dictionary<string, string>
        {
            ["title"] = "Training", ["rationale"] = "Mentoring", ["operation"] = "mentoring",
            ["sub_operation"] = operation
        };
        if (operation == "create")
        {
            args["player_1"] = player;
            args["player_2"] = "2";
            args["player_3"] = "3";
        }
        if (operation == "disband") args["expected_current"] = expected;
        if (group is not null) args["group_name"] = group;
        var result = await GameToolCatalog.ExecuteAsync(new Gateway(groups), "propose_training_change",
            JsonSerializer.SerializeToElement(args), default);
        return Assert.Single(Assert.IsType<ActionProposal>(result.Proposal).Steps);
    }

    [Fact]
    public async Task CreateAndRecheckUseTheSameThreePermanentIds()
    {
        var step = await Stage(Groups(A), "create");
        Assert.Equal("1", step.Parameters["player1"]);
        Assert.False(MentoringRules.MatchesReadback(step, Groups(A)));
        Assert.False(MentoringRules.MatchesReadback(step, Groups(A, Group("New", 1, 2, 4))));
        Assert.False(MentoringRules.MatchesReadback(step, Groups(Group("New", 1, 2), Group("Extra", 3))));
        Assert.False(MentoringRules.MatchesReadback(step, Groups(Group("New", 3, 1, 2))));
        Assert.True(MentoringRules.MatchesReadback(step, Groups(A, Group("New", 3, 1, 2))));
        step.Parameters["player1"] = "Alex"; // an older receipt did not pin an ID
        Assert.False(MentoringRules.MatchesReadback(step, Groups(A, Group("New", 1, 2, 3))));
    }

    [Theory]
    [InlineData("Ale")]
    [InlineData("Max")]
    [InlineData("2")]
    [InlineData("5")]
    [InlineData("6")]
    [InlineData("9999999999999")]
    [InlineData("0")]
    [InlineData("88")]
    public async Task CreateRejectsPartialAmbiguousRepeatedAwayYouthAndInvalidPlayers(string query) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Stage(Groups(), "create", player: query));

    [Fact]
    public async Task NumericIdDoesNotMatchPlayerNameOrBypassCurrentMembership()
    {
        var step = await Stage(Groups(), "create", player: "4");
        Assert.Equal("4", step.Parameters["player1"]);
        await Assert.ThrowsAsync<ArgumentException>(() => Stage(Groups(Group("Existing", 4)), "create", player: "4"));
        await Assert.ThrowsAsync<ArgumentException>(() => Stage(Groups(A), "create", group: " a "));
    }

    [Fact]
    public async Task AutoAssignmentNeedsActualMembershipChange()
    {
        var step = await Stage(Groups(A, B), "auto_assign");
        Assert.False(MentoringRules.MatchesReadback(step, Groups(B, Group("Renamed", 22, 21, 23))));
        Assert.False(MentoringRules.MatchesReadback(step, Groups()));
        Assert.True(MentoringRules.MatchesReadback(step, Groups(Group("A", 21, 22, 31), Group("B", 23, 32, 33))));
    }

    [Fact]
    public async Task AmbiguousAndMismatchedDeletesCannotBeStaged()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Stage(Groups(A, Group(" a ", 42)), "disband"));
        await Assert.ThrowsAsync<ArgumentException>(() => Stage(Groups(A, B), "disband", group: "B"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Stage(Groups(A), "disband", expected: "Missing"));
    }

    [Fact]
    public async Task DeletionPinsMembersAndRequiresPreservedGroups()
    {
        var step = await Stage(Groups(A, B), "disband");
        Assert.Equal("21,22,23", step.Parameters["expectedMembers"]);
        Assert.False(MentoringRules.MatchesReadback(step, Groups(A)));
        Assert.False(MentoringRules.MatchesReadback(step, Groups()));
        Assert.False(MentoringRules.MatchesReadback(step, Groups(Group("B", 31, 32, 34))));
        Assert.True(MentoringRules.MatchesReadback(step, Groups(B)));
        var last = await Stage(Groups(A), "disband");
        Assert.True(MentoringRules.MatchesReadback(last, Groups()));
        Assert.False(MentoringRules.MatchesReadback(last, Groups() with { Error = "unbound" }));
    }

    [Fact]
    public async Task DeletionAllowsARecycledNameOnlyWithTheExactSurvivors()
    {
        var step = await Stage(Groups(A, B), "disband");
        var renumbered = Groups(Group("A", 33, 32, 31));
        Assert.True(MentoringRules.MatchesReadback(step, renumbered));
        Assert.False(MentoringRules.MatchesReadback(step, Groups(Group("A", 31, 32, 21))));
        step.Parameters["expectedMembers"] = "21,22,31";
        Assert.False(MentoringRules.MatchesReadback(step, renumbered));
        step.Parameters.Remove("expectedMembers");
        Assert.False(MentoringRules.MatchesReadback(step, renumbered));
    }

    [Fact]
    public void DraftRequiresOneNewEmptyGroupAndEveryOriginalMember()
    {
        var before = Groups(A, B);
        var empty = Group("New") with { EmptyConfirmed = true };
        Assert.Equal(1, MentoringRules.NewEmptyGroupIndex(before, Groups(B, empty, A)));
        Assert.Equal(0, MentoringRules.NewEmptyGroupIndex(Groups(), Groups(empty)));
        foreach (var current in new[] { Groups(B, A), Groups(A, B, Group("New", 7)), Groups(A, B, Group("New")),
            Groups(A, B, Group(" a ") with { EmptyConfirmed = true }),
            Groups(A, B, Group("")), Groups(A, B, empty, Group("Other")), Groups(A, empty, Group("B", 31)),
            Groups(A, B, empty) with { Error = "pending" } })
            Assert.Equal(-1, MentoringRules.NewEmptyGroupIndex(before, current));
    }

    [Fact]
    public async Task OnlyConfirmedEmptyGroupsCanBeRemovedByUniqueName()
    {
        var empty = Group("辅导小组2") with { EmptyConfirmed = true };
        var current = Groups(A, empty);
        var step = await Stage(current, "disband", expected: empty.Name);
        Assert.Equal("empty", step.Parameters["expectedMembers"]);
        Assert.False(MentoringRules.MatchesReadback(step, current));
        Assert.True(MentoringRules.MatchesReadback(step, Groups(A)));
        Assert.False(MentoringRules.MatchesReadback(step, Groups()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Stage(current, "disband", expected: A.Name));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Stage(current, "create"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Stage(current, "auto_assign"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Stage(Groups(A, Group(empty.Name)), "disband", expected: empty.Name));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Stage(Groups(empty, empty), "disband", expected: empty.Name));
        var last = await Stage(Groups(empty), "disband", expected: empty.Name);
        Assert.False(MentoringRules.MatchesReadback(last, Groups(empty)));
        Assert.True(MentoringRules.MatchesReadback(last, Groups()));
    }

    [Fact]
    public void RebindingCanPreserveRowsButCannotSwapNamesOrLoseEmptyProof()
    {
        var second = Group("辅导小组2") with { EmptyConfirmed = true };
        var first = Group("辅导小组1", 1, 2, 3);
        var now = Groups(first, second);
        Assert.True(MentoringRules.SameRows(now, Groups(Group(first.Name, 2, 3, 1), second)));
        Assert.Equal(1, MentoringRules.NewEmptyGroupIndex(Groups(first), now));
        Assert.False(MentoringRules.SameRows(now, Groups(first, Group(second.Name))));
        Assert.False(MentoringRules.SameRows(now, Groups(first, second) with { Error = "pending" }));
        Assert.False(MentoringRules.SameRows(now, Groups(first with { Name = second.Name }, second with { Name = first.Name })));
    }

    [Fact]
    public void CandidateRowsMustMatchAllOfferedIdsAndTrackSorting()
    {
        int[] offered = [7, 8, 9, 10];
        Assert.Equal(2, MentoringRules.CandidateIndex(offered, [9, 10, 7, 8], 7));
        Assert.Equal(0, MentoringRules.CandidateIndex(offered, [7, 10, 8, 9], 7));
        Assert.Equal(-1, MentoringRules.CandidateIndex(offered, [7, 8, 9, 0], 7));
        Assert.Equal(-1, MentoringRules.CandidateIndex(offered, [7, 8, 9, 9], 7));
        Assert.Equal(-1, MentoringRules.CandidateIndex(offered, [7, 8, 9, 11], 7));
        Assert.Equal(-1, MentoringRules.CandidateIndex(offered, [7, 8, 9], 7));
        Assert.Equal(-1, MentoringRules.CandidateIndex(offered, offered, 11));
        Assert.Equal(-1, MentoringRules.CandidateIndex([7, 8, 7], [7, 8, 7], 7));
    }

    [Fact]
    public async Task UnknownOrConflictingIdsCannotBeReadAsProof()
    {
        var step = await Stage(Groups(), "create");
        foreach (var groups in new[] { Groups(Group("A")), Groups(Group("A", 0)), Groups(A, Group("B", 21)),
                     Groups() with { Error = "unbound" } })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Stage(groups, "create"));
            Assert.False(MentoringRules.MatchesReadback(step, groups));
        }
    }

    private sealed class Gateway(MentoringGroupsSnapshot groups) : IGameGateway
    {
        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken ct = default) => Task.FromResult(new GameSnapshot
        {
            Save = new() { SaveFileName = "qa.fm" }, CanApplyWrites = true,
            Squad =
            [
                new() { Name = "Alex", PlayerId = 1 },
                new() { Name = "Max", PlayerId = 2 },
                new() { Name = "Lou", PlayerId = 3 },
                new() { Name = "Max", PlayerId = 4 },
                new() { Name = "Loan", PlayerId = 5, IsOnLoan = true },
                new() { Name = "Teen", PlayerId = 6, SquadMembership = "youth" },
                new() { Name = "88", PlayerId = 7 }
            ]
        });
        public Task<MentoringGroupsSnapshot?> QueryMentoringGroupsAsync(CancellationToken ct = default) =>
            Task.FromResult<MentoringGroupsSnapshot?>(groups);
        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
