using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class SubmittedMatchSubstitutionTests
{
    // Three substitutes already playing. The next batch changes 8, then 7.
    private static readonly int[] Used = [204, 205, 209];
    private static readonly List<PlayerSnapshot> XI = Enumerable.Range(0, 11).Select(i =>
        new PlayerSnapshot { PlayerId = (i is 4 or 5 or 9 ? 200 : 100) + i, Name = $"Player {i}", SelectionSlotIndex = i }).ToList();
    private static readonly List<PlayerSnapshot> Bench = [new() { PlayerId = 208 }, new() { PlayerId = 207 }];
    private static readonly LiveMatchPendingSubstitutionSnapshot First = new() { SlotIndex = 8, IncomingPlayerId = 208 };
    private static readonly LiveMatchPendingSubstitutionSnapshot Second = new() { SlotIndex = 7, IncomingPlayerId = 207 };
    private static List<PlayerSnapshot> Except(params int[] slots) =>
        XI.Where(p => !slots.Contains(p.SelectionSlotIndex!.Value)).ToList();

    private static MatchSnapshot Start(MatchBench history)
    {
        var initial = history.Read("cup", Bench, XI, true, [], Used, 56);
        return new MatchSnapshot
        {
            IsDuringMatch = true, HasBindingLineupReadback = true, MatchId = "cup", Minute = 56, IsPaused = true,
            KickoffLineup = XI, UsedSubstituteIds = initial.Used, Bench = initial.Bench
        };
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SubmittedPairsSurviveAnIncompletePollOrAStagedPlayerLeavingTheBench(bool gap, bool hidden)
    {
        var history = new MatchBench();
        var before = Start(history);
        history.RecordSubmission(before, 8, 108, 208);
        var ten = Except(8);
        if (gap) history.Read("cup", Bench, ten, true, [], Used, 56);
        var one = history.Read("cup", hidden ? [Bench[1]] : Bench, ten, true, [First], Used, 56);
        var staged = before with { KickoffLineup = ten, Bench = one.Bench, PendingSubstitutions = one.Pending };
        Assert.Equal(8, MatchBench.PendingRow(staged, 8, 108, 208));
        Assert.Equal("Player 8", one.Pending.Single().OutgoingPlayerName);
        Assert.Null(MatchBench.PendingRow(staged, 8, 107, 208));
        Assert.Equal(207, Assert.Single(one.Bench).PlayerId);
        history.RecordSubmission(staged, 7, 107, 207);
        var nine = Except(7, 8);
        if (gap) history.Read("cup", Bench, nine, true, [First], Used, 56);
        for (var poll = 0; poll < 2; poll++)
        {
            var both = history.Read("cup", hidden ? [] : Bench, nine, true, [Second, First], Used, 56);
            var current = before with { KickoffLineup = nine, Bench = both.Bench, PendingSubstitutions = both.Pending };
            Assert.Equal(7, MatchBench.PendingRow(current, 7, 107, 207));
            Assert.Equal(8, MatchBench.PendingRow(current, 8, 108, 208));
            Assert.Equal(Used, both.Used);
            Assert.Empty(both.Bench);
        }
        var final = XI.Select(p => p.PlayerId is 107 or 108 ? p with { PlayerId = p.PlayerId + 100 } : p).ToList();
        var result = history.Read("cup", Bench, final, true, [], [.. Used, 207, 208], 61);
        Assert.Equal(new[] { 204, 205, 207, 208, 209 }, result.Used);
        Assert.Empty(result.Pending);
    }

    [Theory]
    [InlineData("no event")]
    [InlineData("stale pair")]
    [InlineData("unknown bench")]
    [InlineData("red before")]
    [InlineData("wrong player")]
    [InlineData("wrong row")]
    [InlineData("wrong incoming")]
    [InlineData("red after")]
    [InlineData("missing")]
    [InlineData("duplicate slot")]
    [InlineData("duplicate bench")]
    [InlineData("already used")]
    [InlineData("unbound")]
    [InlineData("resumed")]
    [InlineData("light resume")]
    [InlineData("minute")]
    [InlineData("other match")]
    [InlineData("reset")]
    [InlineData("cancelled")]
    public void NoInferenceFromUnrelatedOrContradictoryEvidence(string condition)
    {
        var history = new MatchBench();
        var before = Start(history);
        if (condition == "unknown bench") before = before with { Bench = [] };
        if (condition == "red before") before = before with { SentOff = ["Player 1"] };
        if (condition != "no event") history.RecordSubmission(before, 8, condition == "stale pair" ? 107 : 108, 208);
        var ten = Except(8);
        var row = First;
        var match = "cup";
        int? minute = 56;
        var used = Used.ToList();
        var bench = new List<PlayerSnapshot>();
        switch (condition)
        {
            case "wrong player": ten[2] = ten[2] with { PlayerId = 999 }; break;
            case "wrong row": row = row with { SlotIndex = 9 }; break;
            case "wrong incoming": row = row with { IncomingPlayerId = 207 }; break;
            case "red after": ten[3] = ten[3] with { HasRedCard = true }; break;
            case "missing": ten.RemoveAt(2); break;
            case "duplicate slot": ten[0] = ten[1]; break;
            case "duplicate bench": bench.AddRange([Bench[0], Bench[0]]); break;
            case "already used": used.Add(208); break;
            case "light resume": history.EndPause(); break;
            case "resumed": minute = null; break;
            case "minute": minute = 57; break;
            case "other match": match = "league"; break;
            case "reset": history.Reset(); break;
            case "cancelled": history.Read("cup", Bench, XI, true, [], Used, 56); break;
        }
        var actual = history.Read(match, bench, ten, condition != "unbound", [row], used, minute);
        Assert.Null(Assert.Single(actual.Pending).OutgoingPlayerId);
    }
}
