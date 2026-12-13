using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class McpReliabilityTests
{
    [Theory]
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

    private sealed class LargeSquad : IGameGateway
    {
        public IGameGateway ForPassiveReads() => this;
        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken ct = default) => Task.FromResult(new GameSnapshot
        {
            Save = new() { SaveFileName = "qa.fm", ClubId = "1", ClubName = "QA" },
            SquadSourceCount = 46,
            Squad = Enumerable.Range(1, 46).Select(i => new PlayerSnapshot { Name = "Alex", PlayerId = i }).ToList(),
            Training = new() { IndividualPlans = Enumerable.Range(1, 46).Select(i =>
                new IndividualTrainingRecord { PlayerId = i, PlayerName = "Alex", InPossessionRole = "CM", OutOfPossessionRole = "DM" }).ToList() }
        });
        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
