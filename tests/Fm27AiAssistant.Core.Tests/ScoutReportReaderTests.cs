using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class ScoutReportReaderTests
{
    private static readonly PlayerSnapshot Candidate = new()
    {
        PlayerId = 42, Name = "赵亨宇", EnglishName = "Alex Lee", ScoutGrade = "极佳",
        ScoutKnowledgePercent = "80%", UnknownScoutFields = ["salary"], Source = "recruitment_row",
        RiskNotes = ["injury"]
    };

    [Fact]
    public async Task BothHintsReachTheExactLookupEvenWhenIdAloneIsUnbound()
    {
        var game = new Gateway(null) { Exact = Candidate };
        var result = await ScoutReportReader.ReadAsync(game, 42, " 赵亨宇 ", default);
        Assert.Equal((42, "赵亨宇"), game.Pair);
        Assert.Null(game.Single);
        Assert.Equal(VerificationStatus.Applied, result.ObservedStatus);
        Assert.False(result.Submitted);
        var details = result.Details!.Value;
        Assert.True(details.GetProperty("reportAvailable").GetBoolean());
        Assert.Equal(42, details.GetProperty("id").GetInt32());
        Assert.Equal("赵亨宇", details.GetProperty("name").GetString());
        Assert.Equal("极佳", details.GetProperty("grade").GetString());
        Assert.Equal("80%", details.GetProperty("knowledge").GetString());
        Assert.Equal("salary", details.GetProperty("unknown")[0].GetString());
        Assert.Equal("recruitment_row", details.GetProperty("source").GetString());
        Assert.Equal("injury", details.GetProperty("RiskNotes")[0].GetString());
    }

    [Theory]
    [InlineData(42, null, "42")]
    [InlineData(null, "赵亨宇", "赵亨宇")]
    [InlineData(null, "alex lee", "alex lee")]
    public async Task SingleHintsStillResolve(int? id, string? name, string query)
    {
        var game = new Gateway(Candidate);
        var result = await ScoutReportReader.ReadAsync(game, id, name, default);
        Assert.Equal(query, game.Single);
        Assert.Null(game.Pair);
        Assert.Equal(VerificationStatus.Applied, result.ObservedStatus);
        Assert.False(result.Submitted);
    }

    [Theory]
    [InlineData(null, "赵亨宇")]
    [InlineData(42, null)]
    [InlineData(42, "赵亨宇")]
    public async Task AnUnboundCandidateIsNotEvidenceOfAnAbsentReport(int? id, string? name)
    {
        var result = await ScoutReportReader.ReadAsync(new Gateway(null), id, name, default);
        AssertRejected(result);
        Assert.Contains("search_database", result.Message);
        Assert.Contains("original recruitment filters and offset", result.Message);
        Assert.Contains("club", result.Message);
        Assert.Contains("Do not repeat scouting requests", result.Message);
    }

    [Theory]
    [InlineData(9, "赵亨宇")]
    [InlineData(42, "赵")]
    [InlineData(42, "Lee")]
    [InlineData(9, null)]
    [InlineData(null, "赵")]
    [InlineData(0, "赵亨宇")]
    [InlineData(null, " ")]
    [InlineData(null, null)]
    public async Task NeverExposeAnotherProfileOrRelaxAnExplicitHint(int? id, string? name)
    {
        var game = new Gateway(Candidate) { Exact = Candidate };
        AssertRejected(await ScoutReportReader.ReadAsync(game, id, name, default));
    }

    [Theory]
    [InlineData(null, "qa.fm")]
    [InlineData("qa.fm", null)]
    [InlineData("qa.fm", "other.fm")]
    public async Task RejectsUnloadedOrChangedSave(string? before, string? after)
    {
        var game = new Gateway(Candidate) { Before = before, After = after };
        AssertRejected(await ScoutReportReader.ReadAsync(game, 42, null, default));
        if (before is null) Assert.Null(game.Single);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("需要球探考察")]
    [InlineData(" 需要考察 ")]
    [InlineData("Scouting Required")]
    [InlineData("NEEDS SCOUTING")]
    [InlineData("Not scouted")]
    [InlineData("-")]
    public async Task MissingGradeKeepsVerifiedIdentityWithoutInventingAReport(string? grade)
    {
        var game = new Gateway(Candidate with { ScoutGrade = grade });
        var result = await ScoutReportReader.ReadAsync(game, 42, null, default);
        Assert.Equal(VerificationStatus.Unverified, result.ObservedStatus);
        Assert.False(result.Submitted);
        var details = result.Details!.Value;
        Assert.Equal(42, details.GetProperty("id").GetInt32());
        Assert.False(details.GetProperty("reportAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, details.GetProperty("grade").ValueKind);
        Assert.Contains("Do not repeat scouting requests", result.Message);
    }

    private static void AssertRejected(GameActionApplyResult result)
    {
        Assert.Equal(VerificationStatus.Rejected, result.ObservedStatus);
        Assert.False(result.Submitted);
        Assert.Null(result.Details);
    }

    [Fact]
    public async Task ScoutingOnlySummarizesVisibleEvidenceAndKeepsMaskedRanges()
    {
        var candidate = new PlayerSnapshot
        {
            PlayerId = 99, Name = "Player", ScoutGrade = "需要球探考察",
            HiddenAttributes = new() { ["Secret"] = new() { Exact = 18 } },
            CurrentAbility = 140, PotentialAbility = 160,
            Attributes = new() { ["Finishing"] = new() { Name = "Finishing", Min = 9, Max = 12 } }
        };
        var game = new Gateway(null) { Scouting = new() { Candidates = [candidate] } };
        var result = await GameToolCatalog.ExecuteAsync(game, "get_registration_and_numbers",
            JsonSerializer.SerializeToElement(new { section = "scouting", allow_navigation = false }), default);
        var data = result.Data!.Value.GetProperty("data");
        Assert.Equal("visibleRecruitmentRowsOrProfile", data.GetProperty("scope").GetString());
        Assert.False(data.GetProperty("complete").GetBoolean());
        var row = Assert.Single(data.GetProperty("candidates").EnumerateArray());
        Assert.Equal(99, row.GetProperty("rank").GetProperty("id").GetInt32());
        Assert.Equal("9-12", row.GetProperty("attributes").GetProperty("Finishing").GetString());
        Assert.DoesNotContain("需要球探考察", row.GetProperty("rank").GetProperty("roleSummary").GetString());
        foreach (var key in new[] { "Secret", "currentAbility", "potentialAbility", "hiddenAttributes" })
            Assert.DoesNotContain(key, row.GetRawText());
    }

    private sealed class Gateway(PlayerSnapshot? single) : IGameGateway
    {
        public string? Before { get; init; } = "qa.fm";
        public string? After { get; init; } = "qa.fm";
        public PlayerSnapshot? Exact { get; init; }
        public (int Id, string Name)? Pair { get; private set; }
        public string? Single { get; private set; }
        private int _headers;

        public Task<GameSnapshot> CaptureLightHeaderAsync(CancellationToken ct = default) =>
            Task.FromResult(new GameSnapshot { Save = new() { SaveFileName = (_headers++ == 0 ? Before : After) ?? "" } });

        public Task<PlayerSnapshot?> QueryPlayerDetailAsync(string query, CancellationToken ct = default)
        {
            Single = query;
            return Task.FromResult(single);
        }

        public Task<PlayerSnapshot?> QueryPlayerDetailByIdAsync(int id, string name, CancellationToken ct = default)
        {
            Pair = (id, name);
            return Task.FromResult(Exact);
        }

        public ScoutingOverviewSnapshot? Scouting { get; init; }
        public IGameGateway ForPassiveReads() => this;
        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken ct = default) =>
            Task.FromResult(new GameSnapshot { Save = new() { SaveFileName = Before! }, Scouting = Scouting ?? throw new NotSupportedException() });
        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
