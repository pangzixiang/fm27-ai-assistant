using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class MatchSubstitutionRowsTests
{
    private static readonly PlayerSnapshot[] XI = Enumerable.Range(0, 11).Select(i =>
        new PlayerSnapshot { PlayerId = 100 + i, Name = $"Starter {i}", SelectionSlotIndex = i }).ToArray();
    private static readonly PlayerSnapshot[] Bench = Enumerable.Range(0, 4).Select(i =>
        new PlayerSnapshot { PlayerId = 201 + i, SelectionSlotIndex = 11 + i }).ToArray();
    private static LiveMatchPendingSubstitutionSnapshot Row(int slot, int incoming) =>
        new() { SlotIndex = slot, IncomingPlayerId = incoming };

    private static PlayerSnapshot[] Compact() =>
        [.. new[] { 0, 1, 2, 5, 6, 7, 8, 9, 10, 3, 4 }
            .Select((slot, row) => XI[slot] with { SelectionSlotIndex = row }).Where(p => p.PlayerId != 108)];

    private static MatchBench StagePair()
    {
        var history = new MatchBench();
        history.Read("cup", Bench, XI, true, [], []);
        var pair = history.Read("cup", Bench, XI.Where(p => p.PlayerId is not (103 or 104)).ToList(),
            true, [Row(3, 201), Row(4, 202)], []);
        Assert.Equal(new int?[] { 103, 104 }, pair.Pending.Select(p => p.OutgoingPlayerId));
        Assert.Empty(pair.Used);
        return history;
    }

    [Fact]
    public void SecondWaveUsesTheSubmittedSlotAndBothIdsAcrossStripReordering()
    {
        var history = StagePair();
        for (var poll = 0; poll < 3; poll++)
        {
            var rows = history.Read("cup", Bench, Compact(), true, [Row(6, 203)], []);
            var change = Assert.Single(rows.Pending);
            Assert.Equal(6, change.SlotIndex);
            Assert.Equal(8, change.OutgoingSlotIndex);
            Assert.Equal(108, change.OutgoingPlayerId);
            Assert.Equal("Starter 8", change.OutgoingPlayerName);
            Assert.Empty(rows.Used);
            Assert.Equal(204, Assert.Single(rows.Bench).PlayerId);
            var match = new MatchSnapshot { IsDuringMatch = true, HasBindingLineupReadback = true,
                KickoffLineup = [.. Compact()], PendingSubstitutions = rows.Pending };
            Assert.Equal(6, MatchBench.PendingRow(match, 8, 108, 203));
            Assert.Null(MatchBench.PendingRow(match, 6, 106, 203));
            Assert.Null(MatchBench.PendingRow(match, 6, 108, 203));
            Assert.Null(MatchBench.PendingRow(match, 8, 108, 204));
            Assert.Null(MatchBench.PendingRow(match with { UsedSubstituteIds = [203] }, 8, 108, 203));
        }

        var restored = XI.Where(p => p.PlayerId != 108).Select(p =>
            p.PlayerId is 103 or 104 ? p with { PlayerId = p.PlayerId + 98 } : p).ToList();
        var final = history.Read("cup", Bench, restored, true, [Row(8, 203)], [201, 202]);
        Assert.Equal(108, Assert.Single(final.Pending).OutgoingPlayerId);
        Assert.Equal(new[] { 201, 202 }, final.Used);
        restored.Insert(8, Bench[2] with { SelectionSlotIndex = 8 });
        var played = history.Read("cup", Bench, restored, true, [], [201, 202, 203]);
        Assert.Empty(played.Pending);
        Assert.Equal(new[] { 201, 202, 203 }, played.Used);
        var again = history.Read("cup", Bench, restored.Where(p => p.PlayerId != 203).ToList(),
            true, [Row(8, 204)], [201, 202, 203]);
        Assert.Equal(203, Assert.Single(again.Pending).OutgoingPlayerId);
    }

    [Fact]
    public void OrdinaryChangeAfterDismissalKeepsItsNativeSlot()
    {
        var history = new MatchBench();
        var ten = XI.Where(p => p.PlayerId != 102).ToList();
        history.Read("cup", Bench, ten, true, [], []);
        var rows = history.Read("cup", Bench, ten.Where(p => p.PlayerId != 108).ToList(),
            true, [Row(8, 203)], []);
        Assert.Equal(108, Assert.Single(rows.Pending).OutgoingPlayerId);
        Assert.Equal(8, rows.Pending[0].OutgoingSlotIndex);
    }

    [Theory]
    [InlineData("other fixture")]
    [InlineData("reset")]
    [InlineData("no pair")]
    [InlineData("cancelled")]
    [InlineData("red")]
    [InlineData("wrong player")]
    [InlineData("duplicate slot")]
    [InlineData("duplicate id")]
    [InlineData("missing")]
    [InlineData("incoming already used")]
    [InlineData("prior already used")]
    [InlineData("wrong row")]
    [InlineData("not a substitute")]
    public void AmbiguousMovementDoesNotNameAnOutgoingPlayer(string fault)
    {
        var history = StagePair();
        var players = Compact().ToList();
        var row = Row(6, 203);
        var used = new List<int>();
        var fixture = "cup";
        switch (fault)
        {
            case "other fixture": fixture = "league"; break;
            case "reset": history.Reset(); break;
            case "no pair":
                history = new MatchBench();
                history.Read("cup", Bench, XI, true, [], []);
                break;
            case "cancelled": history.Read("cup", Bench, XI, true, [], []); break;
            case "red": players[0] = players[0] with { HasRedCard = true }; break;
            case "wrong player": players[0] = players[0] with { PlayerId = 900 }; break;
            case "duplicate slot": players[1] = players[1] with { SelectionSlotIndex = 0 }; break;
            case "duplicate id": players[1] = players[1] with { PlayerId = 100 }; break;
            case "missing": players.RemoveAt(4); break;
            case "incoming already used": used.Add(203); break;
            case "prior already used": used.Add(201); break;
            case "wrong row": row = Row(7, 203); break;
            case "not a substitute": row = Row(6, 999); break;
        }
        var result = history.Read(fixture, Bench, players, true, [row], used);
        Assert.Null(Assert.Single(result.Pending).OutgoingPlayerId);
    }
}
