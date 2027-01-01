using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class SquadAvailabilityToolTests
{
    private const string Tool = "move_player_squad";
    private const string Path = "阵容>可入选19岁以下...>下场U19比赛可用>45分钟";

    [Theory]
    [InlineData("available_youth")]
    [InlineData("available_reserves")]
    public async Task BothAvailabilityOperationsListUntilAnExactPathIsSupplied(string operation)
    {
        var gateway = new Gateway();
        var options = await GameToolCatalog.ExecuteAsync(gateway, Tool,
            JsonSerializer.SerializeToElement(new { operation, player_name = "Alex" }), default);
        var request = Assert.Single(gateway.Steps);
        Assert.Equal(AssistantActionKind.MovePlayerSquad, request.Kind);
        Assert.Equal(operation, request.Parameters["operation"]);
        Assert.Equal("Alex", request.Parameters["playerName"]);
        Assert.False(request.Parameters.ContainsKey("availabilityPath"));
        Assert.False(options.Data!.Value.GetProperty("submitted").GetBoolean());
        var details = options.Data.Value.GetProperty("details");
        Assert.True(details.GetProperty("inspectionOnly").GetBoolean());
        var listed = Assert.Single(details.GetProperty("options").EnumerateArray()).GetProperty("path").GetString();
        Assert.Equal(Path, listed);

        gateway.Steps.Clear();
        await GameToolCatalog.ExecuteAsync(gateway, Tool,
            JsonSerializer.SerializeToElement(new { operation, player_id = details.GetProperty("playerId").GetInt32(), availability_path = listed }), default);
        var selection = Assert.Single(gateway.Steps);
        Assert.Equal(AssistantActionKind.MovePlayerSquad, selection.Kind);
        Assert.Equal(operation, selection.Parameters["operation"]);
        Assert.Equal("42", selection.Parameters["playerId"]);
        Assert.Equal(Path, selection.Parameters["availabilityPath"]);
    }

    [Theory]
    [InlineData("available_youth", "")]
    [InlineData("available_reserves", "  ")]
    [InlineData("available_reserves", "45分钟")]
    [InlineData("available_youth", " " + Path)]
    [InlineData("available_youth", Path + " ")]
    [InlineData("available_youth", "阵容>>45分钟")]
    [InlineData("available_reserves", "阵容>  >45分钟")]
    [InlineData("promote_first_team", Path)]
    [InlineData("move_youth", Path)]
    [InlineData("move_reserves", Path)]
    [InlineData("move_reserves", "")]
    public void InvalidOrInapplicablePathsAreRejectedBeforeExecution(string operation, string path)
    {
        var args = JsonSerializer.SerializeToElement(new { operation, player_id = 42, availability_path = path });
        var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall(Tool, args));
        Assert.Contains("availability_path", error.Message);
    }

    [Theory]
    [InlineData("available_youth")]
    [InlineData("available_reserves")]
    public void SelectionNeedsAPermanentPlayerId(string operation)
    {
        var args = JsonSerializer.SerializeToElement(new { operation, player_name = "Alex", availability_path = Path });
        var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall(Tool, args));
        Assert.Contains("player_id", error.Message);
    }

    private sealed class Gateway : IGameGateway
    {
        public List<ActionStep> Steps { get; } = new();

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken ct = default) =>
            Task.FromResult(new GameSnapshot { Save = new() { SaveFileName = "qa.fm" }, CanApplyWrites = true });

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default)
        {
            Steps.Add(step);
            return Task.FromResult(new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.Applied,
                Details = JsonSerializer.SerializeToElement(new
                {
                    playerId = 42, playerName = "Alex", inspectionOnly = !step.Parameters.ContainsKey("availabilityPath"),
                    options = new[] { new { path = Path, enabled = true, selected = false } }
                })
            });
        }

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot snapshot, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
