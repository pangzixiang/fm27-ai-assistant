using System.Text.Json;
using Fm27AiAssistant.Core.Agent;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class ToolSchemaValidationTests
{
    [Fact]
    public void RegistrySchemasRemainIndependentAcrossConcurrentRequests()
    {
        var calls = new[]
        {
            ("get_training", """{"section":"mentoring"}""", "get_mentoring_groups"),
            ("get_registration_and_numbers", """{"section":"scouting"}""", "get_scouting_and_registration"),
            ("get_game_flow_state", "{}", "get_game_flow_state")
        };
        Parallel.For(0, 300, i =>
        {
            var (tool, input, expected) = calls[i % calls.Length];
            var args = JsonSerializer.Deserialize<JsonElement>(input);
            Assert.Equal(expected, GameToolCatalog.ValidateCall(tool, args).Target);
            var other = JsonSerializer.Deserialize<JsonElement>("""{"section":"not_a_section"}""");
            Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall(tool, other));
        });
    }

    [Fact]
    public void EveryGameplaySchemaRejectsUnknownTopLevelKeys()
    {
        var request = JsonSerializer.Deserialize<JsonElement>("""{"not_a_field":true}""");
        foreach (var tool in GameToolCatalog.McpDefinitions.Concat(GameToolCatalog.Definitions))
            Assert.Throws<ArgumentException>(() =>
                GameToolCatalog.ValidateArguments(tool.ParametersJsonSchema, request));
    }

    [Fact]
    public void NoAmbiguousKeysAndIndexIsReportedForMalformedBatchRow()
    {
        var dup = JsonSerializer.Deserialize<JsonElement>("""{"section":"traits","section":"mentoring"}""");
        Assert.Contains("Duplicate", Assert.Throws<ArgumentException>(() =>
            GameToolCatalog.ValidateCall("get_training", dup)).Message);
        var batch = JsonSerializer.Deserialize<JsonElement>("""
            {"title":"t","rationale":"r","items":[{"tool":"propose_training_change","arguments":{}},
              {"tool":"propose_training_change","arguments":{},"wrong":1}]}
            """);
        var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_batch", batch));
        Assert.Contains("items[2]", error.Message);
        Assert.Contains("arguments", error.Message);
    }
}
