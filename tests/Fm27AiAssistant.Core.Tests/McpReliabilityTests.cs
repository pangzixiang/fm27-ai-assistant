using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Domain;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class McpReliabilityTests
{
    [Theory]
    [InlineData("propose_club_management", """{"section":"staff","operation":"hire","staff_id":0,"staff_name":"Ann","title":"t","rationale":"r"}""")]
    [InlineData("propose_club_management", """{"section":"staff","operation":"renew","staff_id":-1,"staff_name":"Ann","title":"t","rationale":"r"}""")]
    [InlineData("propose_match_substitution", """{"slot_index":0,"off_player_id":0,"on_player_id":7,"rationale":"r"}""")]
    [InlineData("propose_match_substitution", """{"slot_index":0,"off_player_id":7,"on_player_id":-1,"rationale":"r"}""")]
    [InlineData("propose_transfer_action", """{"section":"player_status","operation":"transfer_list","player_id":0,"player_name":"A","title":"t","rationale":"r"}""")]
    [InlineData("propose_training_change", """{"operation":"individual_clear","part":"focus","target_player_ids":[7,0],"title":"t","rationale":"r"}""")]
    [InlineData("propose_training_change", """{"operation":"individual_set","target_player_id":-1,"intensity_level":0,"title":"t","rationale":"r"}""")]
    [InlineData("propose_batch", """{"title":"t","rationale":"r","items":[{"tool":"propose_club_management","arguments":{"section":"staff","operation":"hire","staff_id":0,"staff_name":"Ann"}}]}""")]
    [InlineData("propose_tactic_change", """{"operation":"batch","changes":[{"operation":"set_starter","player_id":0,"player_name":"A","slot_index":0}],"title":"t","rationale":"r"}""")]
    [InlineData("get_ige", """{"mode":"hidden_profile","query":"0"}""")]
    [InlineData("get_ige", """{"mode":"hidden_profile","query":"11","target_id":12}""")]
    [InlineData("get_ige", """{"mode":"hidden_profile","target_type":"staff","query":"11","target_id":12}""")]
    [InlineData("get_ige", """{"mode":"hidden_profile","target_type":"staff","query":"Ben","target_name":"Alex"}""")]
    [InlineData("get_ige", """{"mode":"hidden_profile","target_name":"Ben","player_name":"Alex","query":"11"}""")]
    [InlineData("get_player_detail", """{"query":"0"}""")]
    [InlineData("get_player_detail", """{"query":"43424738","player_id":18087914}""")]
    [InlineData("get_player_detail", """{"query":"Alex","player_name":"Lee"}""")]
    [InlineData("advance_game", """{"mode":"until_date"}""")]
    [InlineData("advance_game", """{"mode":"until_date","target_date":"2031-02-29"}""")]
    [InlineData("advance_game", """{"max_days":61}""")]
    [InlineData("respond_conversation", """{"action":"reply"}""")]
    [InlineData("respond_conversation", """{"action":"reply","option_index":0,"target_group":"all"}""")]
    [InlineData("respond_dialog", """{"action":"button_label"}""")]
    [InlineData("respond_inbox_message", """{"mark_all_read":true,"message_id":"1"}""")]
    [InlineData("manage_save_game", """{"operation":"load","save_name":" "}""")]
    [InlineData("propose_match_tweak", """{"slot_index":0,"player_id":2,"tweak_id":"x","rationale":"y"}""")]
    [InlineData("propose_transfer_action", """{"section":"bid","title":"a","rationale":"b","player_id":7,"player_name":"C","bid_type":"loan","wage_percent":10}""")]
    [InlineData("search_database", """{"entity":"staff","min_age":22}""")]
    [InlineData("propose_contract_offer", """{"operation":"submit_offer","staff_name":"Ann","role":"Coach","title":"t","rationale":"r"}""")]
    [InlineData("propose_contract_offer", """{"operation":"submit_offer","staff_id":7,"staff_name":"Ann","title":"t","rationale":"r"}""")]
    [InlineData("propose_contract_offer", """{"operation":"finalize","staff_id":7,"staff_name":"Ann","role":"Coach","player_id":7,"title":"t","rationale":"r"}""")]
    [InlineData("propose_contract_offer", """{"operation":"finalize","staff_id":7,"staff_name":"Ann","role":"Coach","playing_time":"Star","title":"t","rationale":"r"}""")]
    [InlineData("propose_contract_offer", """{"operation":"start_renewal","staff_id":7,"staff_name":"Ann","title":"t","rationale":"r"}""")]
    [InlineData("propose_training_change", """{"operation":"individual_set","target_player_id":1,"target_player_ids":[1],"title":"a","rationale":"b","intensity_level":0}""")]
    [InlineData("propose_training_change", """{"operation":"individual_clear","part":"role","target_player_ids":[1,"2"],"title":"a","rationale":"b"}""")]
    [InlineData("propose_tactic_change", """{"operation":"batch","changes":[{"operation":"set_role","slot_index":11,"role":"GK"}],"title":"a","rationale":"b"}""")]
    [InlineData("propose_tactic_change", """{"operation":"batch","changes":[{"operation":"batch"}],"title":"a","rationale":"b"}""")]
    [InlineData("propose_batch", """{"title":"a","rationale":"b","items":[{"tool":"propose_match_tweak","arguments":{"slot_index":0,"player_id":2,"tweak_id":"x"}}]}""")]
    [InlineData("propose_batch", """{"title":"a","rationale":"b","items":[{"tool":"propose_tactic_change","arguments":{"operation":"batch","changes":[{"operation":"set_starter","slot_index":2,"player_id":1}]}}]}""")]
    [InlineData("propose_batch", """{"title":"a","rationale":"b","items":[{"tool":"propose_match_tweak"}]}""")]
    [InlineData("propose_ige", """{"mode":"edit","operation":"toggle","title":"a","rationale":"b","field_name":"flag"}""")]
    [InlineData("propose_set_pieces_and_roles", """{"section":"penalties","operation":"set_captain","player":"Joe","title":"a","rationale":"b"}""")]
    public void RejectsBeforeAnyReadOrReservation(string tool, string json)
    {
        using var input = JsonDocument.Parse(json);
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall(tool, input.RootElement));
    }

    [Fact]
    public void AllPersonIdentifiersHaveAPositiveMinimumButSlotZeroIsValid()
    {
        foreach (var tool in GameToolCatalog.McpDefinitions.Concat(GameToolCatalog.Definitions))
        {
            using var schema = JsonDocument.Parse(tool.ParametersJsonSchema);
            foreach (var property in schema.RootElement.GetProperty("properties").EnumerateObject())
            {
                if (property.Name is "staff_id" or "player_id" or "on_player_id" or "off_player_id"
                    or "target_player_id" or "target_id")
                    Assert.Equal(1, property.Value.GetProperty("minimum").GetInt32());
                if (property.Name == "target_player_ids")
                    Assert.Equal(1, property.Value.GetProperty("items").GetProperty("minimum").GetInt32());
            }
        }
        GameToolCatalog.ValidateCall("propose_match_substitution", JsonSerializer.SerializeToElement(
            new { slot_index = 0, off_player_id = 7, on_player_id = 11, rationale = "sub" }));
    }

    [Fact]
    public void StaffSearchKeepsUnresolvedNamesSeparateAndDoesNotMergeNamesakes()
    {
        StaffSearchResultEntry[] rows =
        [
            new() { StaffId = 0, Name = "Ann", Role = "Scout" },
            new() { StaffId = -1, Name = "Ben", Role = "Analyst" },
            new() { StaffId = 7, Name = "Ann", Role = "Scout" },
            new() { StaffId = 8, Name = "Ann", Role = "Scout" },
            new() { StaffId = 7, Name = "Ann", Role = "Scout" }
        ];
        var list = StaffSearchRules.Results(rows, null, "Scout", 1);
        Assert.Equal(2, list.TotalMatches);
        Assert.Equal(7, Assert.Single(list.Results).StaffId);
        Assert.Equal("Ann", Assert.Single(list.UnresolvedNames));
        Assert.Contains("full name", list.Note);
        var full = StaffSearchRules.Results(rows, "ann", null, 5);
        Assert.Equal(new[] { 7, 8 }, full.Results.Select(x => x.StaffId));
        Assert.Empty(StaffSearchRules.Results(rows, "Ben", null, 5).Results);
    }

    [Fact]
    public async Task MissingRosterIdsAreVisibleWithoutProvidingAWritableZero()
    {
        var game = new LargeSquad(0);
        var squad = (await GameToolCatalog.ExecuteAsync(game, "get_squad", JsonSerializer.SerializeToElement(new { }), default)).Data!.Value.GetProperty("data");
        Assert.True(squad.GetProperty("squadTruncated").GetBoolean());
        Assert.Equal("Unknown", squad.GetProperty("unresolvedNames")[0].GetString());
        Assert.Equal(45, squad.GetProperty("total").GetInt32());
        Assert.All(squad.GetProperty("players").EnumerateArray(), row => Assert.True(row[0].GetInt32() > 0));
        var training = (await GameToolCatalog.ExecuteAsync(game, "get_training", JsonSerializer.SerializeToElement(new { }), default)).Data!.Value.GetProperty("data");
        Assert.Equal(JsonValueKind.Null, training.GetProperty("individualPlans")[0][0].ValueKind);
    }

    [Fact]
    public void LongCursorsAndDynamicColumnFiltersRespectTheirSchemas()
    {
        GameToolCatalog.ValidateArguments("""{"type":"object","properties":{"since_seq":{"type":"integer","minimum":0}}}""",
            JsonSerializer.SerializeToElement(new { since_seq = 3_000_000_000L }));
        const string schema = """{"type":"object","properties":{"filters":{"type":"object","additionalProperties":{"type":"array","items":{"type":"string"},"minItems":1}}}}""";
        GameToolCatalog.ValidateArguments(schema, JsonSerializer.SerializeToElement(new { filters = new { Column = new[] { "A" } } }));
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateArguments(schema,
            JsonSerializer.SerializeToElement(new { filters = new { Column = new[] { 7 } } })));
        Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateArguments(schema,
            JsonSerializer.SerializeToElement(new { filters = new { Column = Array.Empty<string>() } })));
    }

    [Fact]
    public void SameTitleNewBodyOrRepliesChangesIdentity()
    {
        var dialog = new ActiveDialogSnapshot { IsOpen = true, Title = "Same", Body = "A", Buttons = ["yes", "no"] };
        Assert.NotEqual(dialog.DialogKey, (dialog with { Body = "B" }).DialogKey);
        Assert.NotEqual(dialog.DialogKey, (dialog with { Buttons = ["no", "yes"] }).DialogKey);
        var conversation = new ConversationSnapshot { IsActive = true, PromptText = "A", Options = [new() { Text = "OK" }] };
        Assert.NotEqual(conversation.ConversationKey, (conversation with { PromptText = "B" }).ConversationKey);
        Assert.NotEqual(conversation.ConversationKey, (conversation with { Options = [new() { Text = "No" }] }).ConversationKey);
        GameToolCatalog.ValidateCall("advance_game", JsonSerializer.SerializeToElement(new { mode = "until_date", target_date = "2032-02-29" }));
    }

    [Fact]
    public void ScrollingIsBoundToPageAndHeadersAndViewportCoversEveryRow()
    {
        ScreenSnapshot Page(string name, string column, string value)
        {
            var cell = new ScreenItem("text", value, null, new(0, 0, 3, 3), null, null, 1, 4, column, column);
            return ScreenRowReader.Read(new(name, "screen", 20, 30, [cell], 1, null, false), new("rows", TableId: 1));
        }
        var before = Page("Squad", "name", "A");
        var after = Page("Squad", "name", "B");
        Assert.Equal(before.TableKey, after.TableKey);
        Assert.NotEqual(before.ViewportKey, after.ViewportKey);
        Assert.NotEqual(before.TableKey, Page("Staff", "name", "A").TableKey);
        Assert.NotEqual(before.TableKey, Page("Squad", "age", "A").TableKey);
    }

    [Fact]
    public async Task LargeRosterAndTrainingKeepDistinctPeopleWithTheSameName()
    {
        var game = new LargeSquad();
        var first = (await GameToolCatalog.ExecuteAsync(game, "get_squad", JsonSerializer.SerializeToElement(new { limit = 45 }), default)).Data!.Value.GetProperty("data");
        var second = (await GameToolCatalog.ExecuteAsync(game, "get_squad", JsonSerializer.SerializeToElement(new { offset = 45 }), default)).Data!.Value.GetProperty("data");
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        Assert.Equal(46, first.GetProperty("total").GetInt32());
        Assert.Equal(46, second.GetProperty("players")[0][0].GetInt32());
        Assert.Equal(first.GetProperty("rosterKey").GetString(), second.GetProperty("rosterKey").GetString());
        var training = (await GameToolCatalog.ExecuteAsync(game, "get_training", JsonSerializer.SerializeToElement(new { }), default)).Data!.Value.GetProperty("data");
        Assert.Equal(46, training.GetProperty("individualPlans").GetArrayLength());
        Assert.Equal("DM", training.GetProperty("individualPlans")[45][9].GetString());
    }

    [Fact]
    public async Task RosterFallbackDoesNotClaimToOpenAProfileOrGuessBetweenNamesakes()
    {
        var game = new LargeSquad();
        var result = await GameToolCatalog.ExecuteAsync(game, "get_player_detail",
            JsonSerializer.SerializeToElement(new { player_id = 46, allow_navigation = false }), default);
        var data = result.Data!.Value.GetProperty("data");
        Assert.Equal("squad", data.GetProperty("source").GetString());
        Assert.False(data.GetProperty("profileOpened").GetBoolean());
        await Assert.ThrowsAsync<ArgumentException>(() => GameToolCatalog.ExecuteAsync(game, "get_player_detail",
            JsonSerializer.SerializeToElement(new { query = "Alex", allow_navigation = false }), default));
    }

    [Fact]
    public void HiddenProfileKeepsBothPartsOfTheTargetIdentity()
    {
        var (_, player) = GameToolCatalog.ValidateCall("get_ige", JsonSerializer.SerializeToElement(
            new { mode = "hidden_profile", query = "Alex", target_id = 11 }));
        Assert.Equal("11", player.GetProperty("query").GetString());
        Assert.Equal("Alex", player.GetProperty("player_name").GetString());
        var (_, staff) = GameToolCatalog.ValidateCall("get_ige", JsonSerializer.SerializeToElement(
            new { mode = "hidden_profile", target_type = "staff", target_name = "Ben", query = "12" }));
        Assert.Equal(12, staff.GetProperty("target_id").GetInt32());
        Assert.Equal("Ben", staff.GetProperty("target_name").GetString());
    }

    [Fact]
    public async Task DetailQueryMustAgreeWithExplicitIdEvenDuringPassiveFallback()
    {
        var game = new LargeSquad();
        var matched = await GameToolCatalog.ExecuteAsync(game, "get_player_detail",
            JsonSerializer.SerializeToElement(new { player_id = 7, query = "Alex", allow_navigation = false }), default);
        Assert.Equal(7, matched.Data!.Value.GetProperty("data").GetProperty("id").GetInt32());
        var wrong = await GameToolCatalog.ExecuteAsync(game, "get_player_detail",
            JsonSerializer.SerializeToElement(new { player_id = 7, query = "Lee", allow_navigation = false }), default);
        Assert.False(wrong.Data!.Value.GetProperty("ok").GetBoolean());
        var missing = await GameToolCatalog.ExecuteAsync(new LargeSquad(0), "get_player_detail",
            JsonSerializer.SerializeToElement(new { query = "Unknown", allow_navigation = false }), default);
        Assert.False(missing.Data!.Value.GetProperty("ok").GetBoolean());
    }

    private sealed class LargeSquad(int firstId = 1) : IGameGateway
    {
        public IGameGateway ForPassiveReads() => this;
        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken ct = default) => Task.FromResult(new GameSnapshot
        {
            Save = new() { SaveFileName = "qa.fm", ClubId = "1", ClubName = "QA" },
            SquadSourceCount = 46,
            Squad = Enumerable.Range(firstId, 46).Select(i => new PlayerSnapshot { Name = i == 0 ? "Unknown" : "Alex", PlayerId = i }).ToList(),
            Training = new() { IndividualPlans = Enumerable.Range(firstId, 46).Select(i =>
                new IndividualTrainingRecord { PlayerId = i, PlayerName = "Alex", InPossessionRole = "CM", OutOfPossessionRole = "DM" }).ToList() }
        });
        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
