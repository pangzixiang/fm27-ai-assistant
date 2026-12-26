using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed partial class McpBridgeAcceptanceTests
{
    private static JsonElement RecoveryRead(JsonElement result, string status, string code, string tool)
    {
        Assert.Equal(status, Status(result));
        var recovery = result.GetProperty("recovery");
        Assert.False(recovery.GetProperty("resubmit").GetBoolean());
        Assert.Equal(code, recovery.GetProperty("code").GetString());
        Assert.Equal(tool, recovery.GetProperty("tool").GetString());
        return recovery.GetProperty("arguments");
    }

    private static async Task RecoverySession(FakeGame game, string directory, Func<JsonRpcClient, Task> run)
    {
        using var owner = Process.GetCurrentProcess();
        var port = UnusedPort();
        using var fixture = new CompanionFixture(owner, game, directory, port);
        await fixture.WaitForStartupAsync();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
        var client = new JsonRpcClient(http, timeoutSeconds: 15);
        await client.InitializeAsync();
        await run(client);
    }

    [Fact]
    public async Task RecoveryWaitsForTheRightReceiptAndNeverTreatsABusyReadAsItsOwner()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-queue-");
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                var change = new { operation = "set_team_instruction", instruction_id = 9, option_id = 1,
                    title = "First", rationale = "Fixture" };
                var first = await client.ToolAsync("propose_tactic_change", change);
                var second = await client.ToolAsync("propose_tactic_change", change with { title = "Second" });
                var id = first.GetProperty("proposalId").GetString();
                var other = second.GetProperty("proposalId").GetString();
                var processing = await client.ToolAsync("confirm_proposal", new { proposal_id = id, preview_version = 1 });
                var poll = RecoveryRead(processing, "Processing", "wait_for_receipt", "check_proposal");
                Assert.Equal(id, poll.GetProperty("proposal_id").GetString());
                Assert.Equal(25, poll.GetProperty("timeout_seconds").GetInt32());
                Assert.False(poll.TryGetProperty("request_id", out _));

                var busy = await client.ToolAsync("get_tactics", new { });
                Assert.Equal(id, busy.GetProperty("proposalId").GetString());
                Assert.Empty(RecoveryRead(busy, "Busy", "wait_for_idle", "get_status").EnumerateObject());
                var queued = await client.ToolAsync("confirm_proposal",
                    new { proposal_id = other, preview_version = 1, queue_if_busy = true });
                var wait = RecoveryRead(queued, "Queued", "wait_for_receipt", "check_proposal");
                Assert.Equal(other, wait.GetProperty("proposal_id").GetString());
                Assert.Equal(1, game.Submissions);
                game.ReleaseTacticWrite.TrySetResult();
                var completed = await client.ToolAsync("check_proposal", wait);
                Assert.Equal("Applied", Status(completed));
                Assert.False(completed.TryGetProperty("recovery", out _));
                Assert.Equal(2, game.Submissions);
            });
        }
        finally
        {
            game.ReleaseTacticWrite.TrySetResult();
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RecoveryUsesTheReservedScopedIdAndDoesNotInventAReceiptAfterRestart()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-journal-");
        var game = new FakeGame();
        game.LeaveMatch();
        var scope = new string('a', 32);
        var full = scope + ".q01";
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "assisted", request_scope = scope });
                var args = new { operation = "set_team_instruction", instruction_id = 9, option_id = 1,
                    title = "Original", rationale = "Fixture", request_id = "q01" };
                var preview = await client.ToolAsync("propose_tactic_change", args);
                Assert.Equal("PendingConfirmation", Status(preview));
                Assert.False(preview.TryGetProperty("recovery", out _));
                var conflict = await client.ToolAsync("propose_tactic_change", args with { title = "Changed" });
                var read = RecoveryRead(conflict, "Rejected", "inspect_original", "check_proposal");
                Assert.Equal(full, read.GetProperty("request_id").GetString());
                Assert.False(read.TryGetProperty("proposal_id", out _));
                Assert.False(conflict.GetProperty("submitted").GetBoolean());
                Assert.Equal("PendingConfirmation", Status(await client.ToolAsync("check_proposal", read)));
            });

            // The intent survives without an execution receipt. Submission is unknown to the restarted bridge.
            await RecoverySession(game, directory.FullName, async client =>
            {
                var unknown = await client.ToolAsync("check_proposal", new { request_id = full });
                Assert.Empty(RecoveryRead(unknown, "UnknownOutcome", "verify_in_game", "get_game_flow_state").EnumerateObject());
                var missing = await client.ToolAsync("check_proposal", new { request_id = "never-reserved" });
                Assert.Empty(RecoveryRead(missing, "NotFound", "verify_scope", "get_status").EnumerateObject());
                Assert.Equal(0, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task RecoveryForAnUnverifiedWriteChecksTheOriginalWithoutResubmitting()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-write-");
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto", auto_checkpoint_before_match = false });
                var opened = await client.ToolAsync("propose_club_management", new
                {
                    section = "staff", operation = "hire", staff_name = "Ann", role = "Coach",
                    title = "Open", rationale = "Fixture"
                });
                var check = RecoveryRead(opened, "Unverified", "check_receipt", "check_proposal");
                Assert.Equal(0, check.GetProperty("timeout_seconds").GetInt32());
                Assert.Equal(opened.GetProperty("proposalId").GetString(), check.GetProperty("proposal_id").GetString());
                var done = await client.ToolAsync("check_proposal", check);
                Assert.Equal("Applied", Status(done));
                Assert.False(done.TryGetProperty("recovery", out _));
                Assert.Equal(1, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }
}
