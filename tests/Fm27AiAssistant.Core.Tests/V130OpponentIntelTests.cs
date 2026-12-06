using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Bridge;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V130OpponentIntelTests
{
    private const string Garbage = "System.Collections.Generic.List`1[SI.Core.TypedValue]";

    [Theory]
    [InlineData("3", "W")]
    [InlineData("1", "D")]
    [InlineData("2", "D")]
    [InlineData("0", "L")]
    [InlineData("W", "W")]
    [InlineData("w", "W")]
    [InlineData("D", "D")]
    [InlineData("d", "D")]
    [InlineData("L", "L")]
    [InlineData("l", "L")]
    [InlineData("胜", "W")]
    [InlineData("平", "D")]
    [InlineData("负", "L")]
    public void DecodeRecentFormCodeMapsFm27CodesLettersAndChineseResults(string code, string expected) =>
        Assert.Equal(expected, OpponentIntelRules.DecodeRecentFormCode(code));

    [Fact]
    public void DecodeRecentFormCodeRejectsGarbageAndBlankInput()
    {
        Assert.Null(OpponentIntelRules.DecodeRecentFormCode(Garbage));
        Assert.Null(OpponentIntelRules.DecodeRecentFormCode(null));
        Assert.Null(OpponentIntelRules.DecodeRecentFormCode("   "));
        Assert.Null(OpponentIntelRules.DecodeRecentFormCode("unknown"));
    }

    [Fact]
    public void DecodeRecentFormCodesJoinsDecodedLettersAndDropsGarbage()
    {
        Assert.Equal("W D L", OpponentIntelRules.DecodeRecentFormCodes(new[] { "3", "1", "0" }));
        Assert.Equal("W D", OpponentIntelRules.DecodeRecentFormCodes(new[] { "3", Garbage, "2" }));
        Assert.Equal("W D L", OpponentIntelRules.DecodeRecentFormCodes(new[] { "胜", "平", "负" }));
        Assert.Null(OpponentIntelRules.DecodeRecentFormCodes(null));
        Assert.Null(OpponentIntelRules.DecodeRecentFormCodes(Array.Empty<string>()));
        Assert.Null(OpponentIntelRules.DecodeRecentFormCodes(new[] { Garbage }));
    }

    [Theory]
    [InlineData("[3, 1, 0]", "W D L")]
    [InlineData("3,1,0", "W D L")]
    [InlineData("W D L", "W D L")]
    [InlineData("[W, D]", "W D")]
    [InlineData("[3; 1; 0]", "W D L")]
    public void DecodeRecentFormStringHandlesBracketedAndCommaInput(string raw, string expected) =>
        Assert.Equal(expected, OpponentIntelRules.DecodeRecentFormString(raw));

    [Fact]
    public void DecodeRecentFormStringIgnoresNullEmptyAndGenericListGarbage()
    {
        Assert.Null(OpponentIntelRules.DecodeRecentFormString(null));
        Assert.Null(OpponentIntelRules.DecodeRecentFormString(""));
        Assert.Null(OpponentIntelRules.DecodeRecentFormString("   "));
        Assert.Null(OpponentIntelRules.DecodeRecentFormString(Garbage));
    }

    [Theory]
    [InlineData("对手报告：加拉塔萨雷", "加拉塔萨雷", true)]
    [InlineData("球探报告：加拉塔萨雷", "加拉塔萨雷", true)]
    [InlineData("迎战加拉塔萨雷的赛前分析", "加拉塔萨雷", true)]
    [InlineData("赛前分析：加拉塔萨雷", "加拉塔萨雷", true)]
    [InlineData("Opposition Report: Galatasaray", "Galatasaray", true)]
    [InlineData("Scout Report: Galatasaray", "Galatasaray", true)]
    [InlineData("Match Preview: Galatasaray", "Galatasaray", true)]
    [InlineData("Next Opposition: Galatasaray", "Galatasaray", true)]
    [InlineData("Your Club vs Galatasaray", "Galatasaray", true)]
    public void IsOpponentInboxMessageAcceptsOpponentReportsAndPreviews(
        string subject, string opponentName, bool expected) =>
        Assert.Equal(expected, OpponentIntelRules.IsOpponentInboxMessage(subject, opponentName));

    [Theory]
    [InlineData("队伍选择建议", "加拉塔萨雷", false)]
    [InlineData("Team Selection Advice", "Galatasaray", false)]
    [InlineData("Transfer Offer Accepted", "Galatasaray", false)]
    [InlineData("Staff Meeting Notes", "Galatasaray", false)]
    [InlineData("Your Club vs Galatasaray", null, false)]
    public void IsOpponentInboxMessageRejectsUnrelatedSubjects(
        string subject, string? opponentName, bool expected) =>
        Assert.Equal(expected, OpponentIntelRules.IsOpponentInboxMessage(subject, opponentName));

    [Theory]
    [InlineData("对手报告：加拉塔萨雷", "opposition_report")]
    [InlineData("Opposition Report: Galatasaray", "opposition_report")]
    [InlineData("球探报告：加拉塔萨雷", "scout_report")]
    [InlineData("Scout Report: Galatasaray", "scout_report")]
    [InlineData("赛前分析：加拉塔萨雷", "match_preview")]
    [InlineData("Match Preview: Galatasaray", "match_preview")]
    [InlineData("午餐菜单", "other")]
    [InlineData("", "other")]
    public void ClassifyInboxReportTypeCoversEveryReportType(string subject, string expected) =>
        Assert.Equal(expected, OpponentIntelRules.ClassifyInboxReportType(subject));

    [Fact]
    public void InboxReportTypePriorityRanksTheMostValuableReportFirst()
    {
        Assert.True(OpponentIntelRules.InboxReportTypePriority("opposition_report") <
                    OpponentIntelRules.InboxReportTypePriority("scout_report"));
        Assert.True(OpponentIntelRules.InboxReportTypePriority("scout_report") <
                    OpponentIntelRules.InboxReportTypePriority("match_preview"));
        Assert.True(OpponentIntelRules.InboxReportTypePriority("match_preview") <
                    OpponentIntelRules.InboxReportTypePriority("other"));
    }

    [Fact]
    public void BuildMissingDataNotesExplainsFriendlyMatches()
    {
        var notes = OpponentIntelRules.BuildMissingDataNotes(
            new OpponentIntelSnapshot { IsFriendly = true },
            duringMatch: false, includeReportPage: true, includeInboxReports: true);
        Assert.Contains("友谊赛", Assert.Single(notes));
    }

    [Fact]
    public void BuildMissingDataNotesExplainsReadsSkippedDuringAMatch()
    {
        var notes = OpponentIntelRules.BuildMissingDataNotes(
            new OpponentIntelSnapshot(),
            duringMatch: true, includeReportPage: true, includeInboxReports: true);
        Assert.Contains("比赛进行中", Assert.Single(notes));
    }

    [Fact]
    public void BuildMissingDataNotesSkipsTheOutOfPossessionNoteWhenTheReportPageWasRead()
    {
        var notes = OpponentIntelRules.BuildMissingDataNotes(
            new OpponentIntelSnapshot { InPossessionFormation = "4-2-3-1", ReportPageRead = true },
            duringMatch: false, includeReportPage: true, includeInboxReports: true);
        Assert.Empty(notes);
    }

    [Fact]
    public void BuildMissingDataNotesNamesTheOptionsThatWereSkipped()
    {
        var notes = OpponentIntelRules.BuildMissingDataNotes(
            new OpponentIntelSnapshot(),
            duringMatch: false, includeReportPage: false, includeInboxReports: false);
        Assert.Equal(2, notes.Count);
        Assert.Contains(notes, note => note.Contains("对手常用阵型暂未读回"));
        Assert.Contains(notes, note => note.Contains("include_report_page=false"));
        Assert.Contains(notes, note => note.Contains("include_inbox_reports=false"));

        var partial = OpponentIntelRules.BuildMissingDataNotes(
            new OpponentIntelSnapshot(),
            duringMatch: false, includeReportPage: false, includeInboxReports: true);
        Assert.Contains(partial, note => note.Contains("include_report_page=false") &&
                                        !note.Contains("include_inbox_reports=false"));
    }

    [Fact]
    public void IsCompleteNeedsBothFormationsUnlessTheReportPageWasRead()
    {
        Assert.True(new OpponentIntelSnapshot
        {
            InPossessionFormation = "4-2-3-1", OutOfPossessionFormation = "4-4-2"
        }.IsComplete);
        Assert.False(new OpponentIntelSnapshot
        {
            InPossessionFormation = "4-2-3-1", OutOfPossessionFormation = "4-4-2",
            MissingDataNotes = ["缺少对手阵型"]
        }.IsComplete);
        Assert.True(new OpponentIntelSnapshot
        {
            InPossessionFormation = "4-2-3-1", ReportPageRead = true
        }.IsComplete);
    }

    [Fact]
    public async Task GetOpponentIntelReadsTheGatewayWithoutCapturingTheFullSnapshot()
    {
        var gateway = new OpponentIntelGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        var result = await executor.ExecuteAsync(
            new LlmToolCall("1", "get_opponent_intel", "{}"), CancellationToken.None);

        Assert.Equal(0, gateway.SnapshotCaptures);
        using var json = JsonDocument.Parse(result.Json);
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("Galatasaray", data.GetProperty("opponentName").GetString());
        Assert.Equal("W D L", data.GetProperty("recentForm").GetString());
        Assert.Equal("4-2-3-1", data.GetProperty("inPossessionFormation").GetString());
        Assert.NotNull(gateway.LastOptions);
        Assert.True(gateway.LastOptions!.IncludeSquad);
        Assert.True(gateway.LastOptions.IncludeRecentMatches);
        Assert.True(gateway.LastOptions.IncludeReportPage);
        Assert.True(gateway.LastOptions.IncludeInboxReports);
        Assert.False(gateway.LastOptions.IncludeOppositionInstructions);
    }

    [Fact]
    public async Task GetOpponentIntelPassesTheIncludeFlagsToTheGateway()
    {
        var gateway = new OpponentIntelGateway();
        var executor = new AgentToolExecutor(gateway, gateway.Snapshot, english: true, CancellationToken.None);

        await executor.ExecuteAsync(new LlmToolCall("1", "get_opponent_intel", """
            {"include_squad":false,"include_recent_matches":false,"include_report_page":false,
             "include_inbox_reports":false,"include_opposition_instructions":false}
            """), CancellationToken.None);

        Assert.NotNull(gateway.LastOptions);
        Assert.False(gateway.LastOptions!.IncludeSquad);
        Assert.False(gateway.LastOptions.IncludeRecentMatches);
        Assert.False(gateway.LastOptions.IncludeReportPage);
        Assert.False(gateway.LastOptions.IncludeInboxReports);
        Assert.False(gateway.LastOptions.IncludeOppositionInstructions);
        Assert.Equal(0, gateway.SnapshotCaptures);
    }

    [Fact]
    public async Task OpponentIntelRoundTripsOverTheGamePipe()
    {
        var pipeName = $"fm27-v130-opponent-{Guid.NewGuid():N}";
        var fake = new OpponentIntelGateway();
        using var server = new GamePipeServer(pipeName, fake);
        var gateway = new GamePipeGateway(pipeName);

        var intel = await gateway.QueryOpponentIntelAsync(new OpponentIntelQueryOptions
        {
            IncludeSquad = false,
            IncludeRecentMatches = false,
            IncludeReportPage = true,
            IncludeInboxReports = false,
            IncludeOppositionInstructions = true
        }, CancellationToken.None);

        Assert.NotNull(intel);
        Assert.Equal("Galatasaray", intel!.OpponentName);
        Assert.Equal("W D L", intel.RecentForm);
        Assert.NotNull(fake.LastOptions);
        Assert.False(fake.LastOptions!.IncludeSquad);
        Assert.False(fake.LastOptions.IncludeRecentMatches);
        Assert.True(fake.LastOptions.IncludeReportPage);
        Assert.False(fake.LastOptions.IncludeInboxReports);
        Assert.True(fake.LastOptions.IncludeOppositionInstructions);
    }

    [Fact]
    public void NavigateToolSchemaAllowsTheOpponentReportScreen()
    {
        var tool = AgentToolRegistry.Tools.First(candidate => candidate.Name == "navigate_to_screen");
        using var schema = JsonDocument.Parse(tool.ParametersJsonSchema);
        var screens = schema.RootElement.GetProperty("properties").GetProperty("screen").GetProperty("enum")
            .EnumerateArray().Select(value => value.GetString()).ToList();
        Assert.Contains("opponent_report", screens);
        Assert.Contains("opponent_report", tool.Description);
    }

    [Fact]
    public void OpponentIntelToolSchemaExposesTheIncludeFlags()
    {
        var tool = AgentToolRegistry.Tools.First(candidate => candidate.Name == "get_opponent_intel");
        using var schema = JsonDocument.Parse(tool.ParametersJsonSchema);
        var properties = schema.RootElement.GetProperty("properties");
        foreach (var (flag, expectedDefault) in new[]
                 {
                     ("include_squad", true),
                     ("include_recent_matches", true),
                     ("include_report_page", true),
                     ("include_inbox_reports", true),
                     ("include_opposition_instructions", false)
                 })
        {
            var property = properties.GetProperty(flag);
            Assert.Equal("boolean", property.GetProperty("type").GetString());
            Assert.Equal(expectedDefault, property.GetProperty("default").GetBoolean());
        }
    }

    private sealed class OpponentIntelGateway : IGameGateway
    {
        public int SnapshotCaptures { get; private set; }
        public OpponentIntelQueryOptions? LastOptions { get; private set; }

        public GameSnapshot Snapshot { get; } = new()
        {
            Save = new SaveIdentity { ClubId = "1", ClubName = "Fixture FC", SaveFileName = "fixture.fm" },
            CurrentDate = "2026-02-07",
            CanApplyWrites = true
        };

        public OpponentIntelSnapshot Intel { get; } = new()
        {
            OpponentName = "Galatasaray",
            IsHomeMatch = true,
            Competition = "Premier League",
            MatchDate = "2026-02-14",
            InPossessionFormation = "4-2-3-1",
            OutOfPossessionFormation = "4-4-2",
            RecentForm = "W D L",
            ThreatAssessment = "Strong at home",
            LeaguePosition = "2nd",
            ManagerName = "Coach O",
            KeyPlayers = [new OpponentPlayerBriefSnapshot { PlayerId = 7, Name = "Star Forward" }],
            RecentMatches = [new OpponentRecentMatchSnapshot { Date = "2026-02-01", Result = "W" }]
        };

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default)
        {
            SnapshotCaptures++;
            return Task.FromResult(Snapshot);
        }

        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<OpponentIntelSnapshot?> QueryOpponentIntelAsync(
            OpponentIntelQueryOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            return Task.FromResult<OpponentIntelSnapshot?>(Intel);
        }

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied });

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied });
    }
}
