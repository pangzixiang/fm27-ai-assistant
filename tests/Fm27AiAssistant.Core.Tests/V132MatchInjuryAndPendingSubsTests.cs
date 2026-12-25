using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

/// <summary>
/// Offline coverage for v2.1.32 (Hermes issue 9700f9d646): in-match injury severity parsing,
/// commentary injury event classification, InjuryStopPlayer formatting, honest close_panel dialog
/// reporting, and get_live_match_state serialization/trimming protection.
/// </summary>
public sealed class V132MatchInjuryAndPendingSubsTests
{
    [Fact]
    public void ForcedOffSubstituteUsesOneVerifiedVacancyAfterTheLiveStripCompacts()
    {
        var positions = new[] { "GK", "DR", "DCR", "DCL", "DL", "DMR", "DML", "AMR", "AMC", "AML", "ST" };
        var formation = positions.Select((pos, i) => new TacticSlotSnapshot
        {
            SlotIndex = i, PositionLabel = i == 9 ? "AML / 无球:ML" : pos, PlayerId = i + 1
        }).ToList();
        var table = positions.Select((_, i) => (Row: i, Name: $"Player {i}")).ToList();
        var wing = new PlayerSnapshot { Name = "Half-time substitute", PlayerId = 200, SelectionSlotIndex = 14 };
        table[9] = (9, wing.Name);
        var live = table.Where(row => row.Row != 9).Select((row, compacted) => new PlayerSnapshot
        {
            PlayerId = row.Row + 1, Name = row.Name, Position = positions[row.Row], SelectionSlotIndex = compacted
        }).ToList();
        var squad = live.Append(wing).ToList();
        var frame = new Dictionary<int, string> { [wing.PlayerId] = MatchInjuryRules.SeverityMajor };
        var slot = MatchInjuryRules.FindVacantTacticsSlot(table, formation, live);
        Assert.Equal(9, slot);
        var injury = Assert.IsType<LiveMatchInjuredPlayerSnapshot>(MatchInjuryRules.MissingTacticsStarter(
            wing.Name, false, squad, formation, live, Array.Empty<string>(), frame, slot));
        var match = new MatchSnapshot { KickoffLineup = live, InjuredPlayers = { injury } };
        Assert.Equal(wing.Name, MatchInjuryRules.SubstitutionTargetName(match, 9, wing.PlayerId));
        Assert.Null(MatchInjuryRules.SubstitutionTargetName(match, 10, wing.PlayerId));
        Assert.Equal("ST", live.Single(p => p.SelectionSlotIndex == 9).Position);
        Assert.Null(MatchInjuryRules.MissingTacticsStarter(wing.Name, false, squad, formation, live,
            Array.Empty<string>(), new Dictionary<int, string> { [wing.PlayerId] = MatchInjuryRules.SeverityMinor }, slot));

        var sorted = table.ToList();
        (sorted[1], sorted[2]) = ((1, table[2].Name), (2, table[1].Name));
        Assert.Null(MatchInjuryRules.FindVacantTacticsSlot(sorted, formation, live));
        Assert.Null(MatchInjuryRules.FindVacantTacticsSlot(table.Skip(1).ToList(), formation, live));
        Assert.Null(MatchInjuryRules.FindVacantTacticsSlot(table, formation, live.Take(9).ToList()));
    }

    [Theory]
    [InlineData("Major", false, false, true)]
    [InlineData("Minor", false, false, false)]
    [InlineData("None", false, false, false)]
    [InlineData("None", true, false, true)]
    [InlineData("Major", false, true, false)]
    public void MissingWingWithCompressedLiveSlotUsesHisOwnEventOrBadge(string severity, bool badge, bool sentOff, bool expected)
    {
        var wing = new PlayerSnapshot { PlayerId = 2000330773, Name = "民修" };
        var forward = new PlayerSnapshot { PlayerId = 2002091044, Name = "Balland", SelectionSlotIndex = 9 };
        var frame = new Dictionary<int, string> { [wing.PlayerId] = severity, [27139716] = "Minor" };
        var match = new MatchSnapshot { KickoffLineup = { forward } };
        if (sentOff) match.SentOff.Add(wing.Name);
        var injury = MatchInjuryRules.MissingTacticsStarter(wing.Name, badge, new[] { wing, forward },
            new[] { new TacticSlotSnapshot { PlayerId = wing.PlayerId, SlotIndex = 9, PositionLabel = "AML" } },
            match.KickoffLineup, match.SentOff, frame);
        if (injury is not null) match.InjuredPlayers.Add(injury);
        Assert.Equal(expected ? wing.Name : null, MatchInjuryRules.SubstitutionTargetName(match, 9, wing.PlayerId));
        Assert.Null(MatchInjuryRules.SubstitutionTargetName(match, 10, wing.PlayerId));
    }

    [Theory]
    [InlineData(1, "tactics-table", true, false, "Savona")]
    [InlineData(2, "tactics-table", true, false, null)]
    [InlineData(1, "commentary", true, false, null)]
    [InlineData(1, "tactics-table", false, false, null)]
    [InlineData(1, "tactics-table", true, true, null)]
    public void MissingStarterRequiresCurrentInjuredTacticsRow(int slot, string source, bool forced,
        bool sentOff, string? expected)
    {
        var match = new MatchSnapshot
        {
            KickoffLineup = { new PlayerSnapshot { PlayerId = 2, Name = "Asencio", SelectionSlotIndex = 1 } },
            InjuredPlayers = { new LiveMatchInjuredPlayerSnapshot
                { PlayerId = 1, Name = "Savona", SlotIndex = 1, Source = source, MustSubOff = forced } }
        };
        if (sentOff) match.SentOff.Add("Savona");
        Assert.Equal(expected, MatchInjuryRules.SubstitutionTargetName(match, slot, 1));
        var occupiedByInjury = source == "tactics-table" && forced && !sentOff;
        Assert.Equal(occupiedByInjury ? null : "Asencio", MatchInjuryRules.SubstitutionTargetName(match, 1, 2));
        Assert.Null(MatchInjuryRules.SubstitutionTargetName(match, 1, 999));
    }

    [Theory]
    [InlineData(null, null, false, "None")]
    [InlineData("", null, false, "None")]
    [InlineData("0", null, false, "None")]
    [InlineData("None", null, false, "None")]
    [InlineData("NoInjury", null, false, "None")]
    [InlineData("1", null, false, "Minor")]
    [InlineData("MinorInjury", null, false, "Minor")]
    [InlineData("Light", null, false, "Minor")]
    [InlineData("2", null, false, "Major")]
    [InlineData("3", null, false, "Major")]
    [InlineData("MajorInjury", null, false, "Major")]
    [InlineData("ForcedOff", null, false, "Major")]
    [InlineData("0", "True", false, "Injured")]
    [InlineData("None", null, true, "Injured")]
    public void ParseMatchInjurySeverity_HandlesNumericSymbolicAndFallback(
        string? matchInjuryType, string? isInjuredRaw, bool fallback, string expected)
    {
        var actual = MatchInjuryRules.ParseMatchInjurySeverity(matchInjuryType, isInjuredRaw, fallback);
        Assert.Equal(expected, actual);
        Assert.Equal(expected != "None", MatchInjuryRules.IsInjuredSeverity(actual));
        Assert.Equal(expected == "Major", MatchInjuryRules.IsForcedOffSeverity(actual));
    }

    [Theory]
    [InlineData("EventPlayerInjuredForcedOff", "Major")]
    [InlineData("EventPlayerInjuredForcedOffNoCommentaryDiagnosis", "Major")]
    [InlineData("EventPlayerInjuredGoesOn", "Minor")]
    [InlineData("EventPlayerInjuredGoesOnNoCommentaryDiagnosis", "Minor")]
    [InlineData("EventPlayerInjuredByOpponent", "Minor")]
    [InlineData("EventPlayerInjuredFoulingOpponent", "Minor")]
    [InlineData("EventPlayerInjuredSentOff", "Minor")]
    [InlineData("EventYellowCard", null)]
    [InlineData("EventGoal", null)]
    [InlineData("", null)]
    public void ClassifyInjuryCommentaryEvent_MapsForcedOffAndMinorEvents(string eventName, string? expected)
    {
        Assert.Equal(expected, MatchInjuryRules.ClassifyInjuryCommentaryEvent(eventName));
    }

    [Fact]
    public void MaxSeverity_OrdersMajorAboveInjuredAboveMinorAboveNone()
    {
        Assert.Equal("Major", MatchInjuryRules.MaxSeverity("Minor", "Major"));
        Assert.Equal("Major", MatchInjuryRules.MaxSeverity("Major", "Injured"));
        Assert.Equal("Injured", MatchInjuryRules.MaxSeverity("Minor", "Injured"));
        Assert.Equal("Minor", MatchInjuryRules.MaxSeverity("None", "Minor"));
        Assert.Equal("None", MatchInjuryRules.MaxSeverity(null, "None"));
    }

    [Fact]
    public void FormatInjuryStopPlayer_PrioritizesMustSubOffPlayers()
    {
        var list = new List<LiveMatchInjuredPlayerSnapshot>
        {
            new() { PlayerId = 1, Name = "Minor Guy", Position = "DR", SlotIndex = 1, Severity = "Minor", MustSubOff = false },
            new() { PlayerId = 2000280742, Name = "塞利姆·塔利布", Position = "MCL", SlotIndex = 6, Severity = "Major", MustSubOff = true }
        };

        var formatted = MatchInjuryRules.FormatInjuryStopPlayer(list);
        Assert.NotNull(formatted);
        Assert.Contains("塞利姆·塔利布", formatted);
        Assert.Contains("#2000280742", formatted);
        Assert.Contains("slot 6", formatted);
        Assert.Contains("must sub off", formatted);
        Assert.DoesNotContain("Minor Guy", formatted);
    }

    [Fact]
    public void FormatInjuryStopPlayer_ReturnsNullWhenEmpty()
    {
        Assert.Null(MatchInjuryRules.FormatInjuryStopPlayer(Array.Empty<LiveMatchInjuredPlayerSnapshot>()));
        Assert.Null(MatchInjuryRules.FormatInjuryStopPlayer(null));
    }

    [Fact]
    public void BuildClosePanelDialogMessage_ReportsHonestlyWhenPanelRemainsOpenWithInjuredPlayer()
    {
        var msg = MatchInjuryRules.BuildClosePanelDialogMessage(
            confirmChanges: true,
            panelStillOpen: true,
            dialogTitle: "有受伤的球员",
            dialogBody: "西鲁斯·莫特卡勒米告诉你，场上还有一名伤员呢。",
            injuryStopPlayer: "塞利姆·塔利布 (#2000280742, slot 6, MCL, Major, must sub off)");

        Assert.DoesNotContain("Closed the in-match tactics overlay", msg);
        Assert.Contains("remained open", msg);
        Assert.Contains("塞利姆·塔利布", msg);
        Assert.Contains("confirm_changes=false", msg);
    }

    [Fact]
    public void BuildClosePanelDialogMessage_ReportsClosedWhenPanelActuallyClosed()
    {
        var msg = MatchInjuryRules.BuildClosePanelDialogMessage(
            confirmChanges: true,
            panelStillOpen: false,
            dialogTitle: "Confirm",
            dialogBody: "Are you sure?",
            injuryStopPlayer: null);

        Assert.Contains("Closed the in-match tactics overlay", msg);
        Assert.Contains("respond_dialog", msg);
    }

    [Theory]
    [InlineData("有受伤的球员", "injuredplayer", true)]
    [InlineData("提示", "场上还有一名伤员呢", true)]
    [InlineData("Injured Player", "Player cannot continue", true)]
    [InlineData("Confirm", "Are you sure?", false)]
    public void IsInjuryDialog_DetectsChineseAndEnglishInjuryDialogs(string title, string body, bool expected)
    {
        Assert.Equal(expected, MatchInjuryRules.IsInjuryDialog(title, body));
    }

    [Fact]
    public async Task GetLiveMatchState_IncludesInjuredFlagInjuredPlayersAndPendingSubs_EvenUnderTrimming()
    {
        var snapshot = new GameSnapshot
        {
            Save = new SaveIdentity { ClubName = "柏林赫塔", ManagerName = "庞 帅" },
            Match = new MatchSnapshot
            {
                IsDuringMatch = true,
                MatchId = "KSC_vs_Hertha",
                Period = "SecondHalf",
                Minute = 77,
                HomeTeam = "卡尔斯鲁厄SC",
                AwayTeam = "柏林赫塔",
                HomeScore = 0,
                AwayScore = 1,
                IsPaused = true,
                HasLiveLineupReadback = true,
                HasBindingLineupReadback = true,
                LineupSource = "binding",
                KickoffLineup =
                [
                    new PlayerSnapshot { PlayerId = 1, Name = "戈勒尔", Position = "GK", Condition = 90, SelectionSlotIndex = 0 },
                    new PlayerSnapshot { PlayerId = 2000280742, Name = "塞利姆·塔利布", Position = "MCL", Condition = 74, IsInjured = true, InjuryDescription = "Major", SelectionSlotIndex = 6 }
                ],
                Bench =
                [
                    new PlayerSnapshot { PlayerId = 37055854, Name = "泽夫克", Position = "DL", Condition = 95, SelectionSlotIndex = 16 }
                ],
                InjuredPlayers =
                [
                    new LiveMatchInjuredPlayerSnapshot
                    {
                        PlayerId = 2000280742, Name = "塞利姆·塔利布", Position = "MCL",
                        SlotIndex = 6, Condition = 74, Severity = "Major", MustSubOff = true, Source = "commentary"
                    }
                ],
                UsedSubstituteIds = [2000015300],
                PendingSubstitutions =
                [
                    new LiveMatchPendingSubstitutionSnapshot
                    {
                        SlotIndex = 1, IncomingPlayerId = 2000197399, IncomingPlayerName = "詹恩·贝内尔",
                        OutgoingPlayerId = 2000154590, OutgoingPlayerName = "尤利安·艾茨贝格", Position = "DR"
                    }
                ],
                InjuryHints = ["塞利姆·塔利布 (#2000280742, slot 6, MCL, Major, must sub off)"],
                // Inflate bulky fields so the 2500-char trimmer is forced to run.
                AvailableTeamTweaks = Enumerable.Range(0, 25).Select(i => new MatchTweakOption
                {
                    TweakId = $"Tweak_{i}",
                    DisplayName = $"Long Display Name Number {i} For Trimming Test",
                    ConflictsWith = ["ConflictA", "ConflictB", "ConflictC", "ConflictD"]
                }).ToList()
            }
        };

        var gateway = new SimpleGateway(snapshot);
        var executor = new AgentToolExecutor(gateway, snapshot, english: false, CancellationToken.None);
        var res = await executor.ExecuteAsync(new LlmToolCall("1", "get_live_match_state", "{}"), CancellationToken.None);

        using var doc = JsonDocument.Parse(res.Json);
        var data = doc.RootElement.GetProperty("data");
        Assert.Equal("id,name,position,condition,yellow,red,injured,rating,slot", data.GetProperty("playerFields").GetString());

        var injuredPlayers = data.GetProperty("injuredPlayers");
        Assert.Equal(1, injuredPlayers.GetArrayLength());
        Assert.Equal(2000280742, injuredPlayers[0].GetProperty("playerId").GetInt32());
        Assert.True(injuredPlayers[0].GetProperty("mustSubOff").GetBoolean());
        Assert.Equal("Major", injuredPlayers[0].GetProperty("severity").GetString());

        Assert.Equal(2000015300, data.GetProperty("usedSubstituteIds")[0].GetInt32());
        var pendingSubs = data.GetProperty("pendingSubstitutions");
        Assert.Equal(1, pendingSubs.GetArrayLength());
        Assert.Equal(1, pendingSubs[0].GetProperty("slotIndex").GetInt32());
        Assert.Equal(2000197399, pendingSubs[0].GetProperty("incomingPlayerId").GetInt32());
    }

    private sealed class SimpleGateway(GameSnapshot snapshot) : IGameGateway
    {
        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(snapshot);
        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) => Task.FromResult(snapshot);
        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied });
        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }
}
