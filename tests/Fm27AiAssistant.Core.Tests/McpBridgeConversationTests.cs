using System.Diagnostics;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed partial class McpBridgeAcceptanceTests
{
    [Fact]
    public async Task UnverifiedConversationBlocksWritesAcrossClientsUntilTheBranchFaultTakesOver()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-talk-review-");
        var port = UnusedPort();
        var game = new FakeGame
        {
            WriteResult = new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Unverified }
        };
        game.LeaveMatch();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http);
            await client.InitializeAsync();
            var branch = (await client.ToolAsync("get_status", new { })).GetProperty("saveBranchKey").GetString()!;
            var issues = Directory.CreateDirectory(Path.Combine(directory.FullName, "issues"));
            var path = Path.Combine(issues.FullName, "STATUS.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new { pauseOnFault = new[] { branch } }));
            var policy = new { policy = "full_auto", request_scope = new string('a', 32) };
            await client.ToolAsync("set_autonomy_policy", policy);
            const string talk = "respond_conversation";
            var answer = new { action = "reply", option_index = 2, expected_conversation_key = "old", request_id = "q47" };
            var result = await client.ToolAsync(talk, answer);
            RecoveryRead(result, "Unverified", "verify_in_game", "get_active_conversation");
            Assert.True(result.GetProperty("result").GetProperty("submitted").GetBoolean());
            Assert.Equal(1, game.Submissions);
            var original = policy.request_scope + ".q47";
            var writer = new JsonRpcClient(http);
            await writer.InitializeAsync();
            var scope = new string('b', 32);
            await writer.ToolAsync("set_autonomy_policy", policy with { request_scope = scope });
            game.WriteResult = new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied };

            async Task Blocked(string name, object args, string source = "execution")
            {
                var before = game.Submissions;
                var blocked = await writer.ToolAsync(name, args);
                Assert.Equal(before, game.Submissions);
                RecoveryRead(blocked, "Rejected", "verify_in_game", "get_active_conversation");
                Assert.Equal("ConversationReview", blocked.GetProperty("reason").GetString());
                Assert.False(blocked.GetProperty("submitted").GetBoolean());
                Assert.Equal(original, blocked.GetProperty("blockingRequestId").GetString());
                Assert.Equal(scope + "." + JsonSerializer.SerializeToElement(args).GetProperty("request_id").GetString(),
                    blocked.GetProperty("requestId").GetString());
                Assert.Equal(branch, blocked.GetProperty("requestSaveBranchKey").GetString());
                Assert.Equal(name, blocked.GetProperty("requestTool").GetString());
                Assert.Equal(source, blocked.GetProperty("receiptSource").GetString());
            }

            var changed = answer with { option_index = 0, expected_conversation_key = "new", request_id = "q48" };
            await Blocked(talk, changed);
            await Blocked(talk, new { action = "end_talk", request_id = "end" });
            await Blocked(talk, new { action = "delegate_assistant", request_id = "delegate" });
            var advance = new { mode = "step", request_id = "day" };
            await Blocked("advance_game", advance);
            await Blocked("manage_save_game", new { operation = "save_as", save_name = "other.fm", request_id = "fork" });
            Assert.True((await writer.ToolAsync("get_status", new { })).GetProperty("gameplayPaused").GetBoolean());
            Assert.True((await writer.ToolAsync("get_active_conversation", new { })).GetProperty("ok").GetBoolean());
            Assert.True((await writer.ToolAsync("get_screen_snapshot", new { section = "text", limit = 60 })).GetProperty("ok").GetBoolean());
            Assert.Equal("cached", (await client.ToolAsync(talk, answer)).GetProperty("receiptSource").GetString());
            var conflict = await client.ToolAsync(talk, answer with { option_index = 0 });
            Assert.Equal("RequestIdConflict", conflict.GetProperty("reason").GetString());
            Assert.Equal("Unverified", Status(await writer.ToolAsync("check_proposal", new { request_id = original })));
            Assert.Equal(1, game.Submissions);
            Assert.Equal("Applied", Status(await writer.ToolAsync("manage_save_game", new { operation = "save", request_id = "save" })));
            Assert.Equal("Applied", Status(await writer.ToolAsync("control_match_flow", new { action = "pause", request_id = "pause" })));
            Assert.Equal(3, game.Submissions);

            var fault = new { category = "bug", title = "Reply", description = "Check q47", issue_key = "talk-q47", tool_name = talk };
            game.ChangeSaveName("other.fm");
            Assert.Equal("Unverified", Status(await writer.ToolAsync("check_proposal", new { request_id = original })));
            Assert.Equal("Applied", Status(await writer.ToolAsync("advance_game", advance with { request_id = "other" })));
            Assert.True((await writer.ToolAsync("report_issue", fault)).GetProperty("ok").GetBoolean());
            game.ChangeSaveName("fixture.fm");
            await writer.ToolAsync("report_issue", fault with { category = "feature_request", issue_key = "idea" });
            await Blocked(talk, answer);
            var ticket = await writer.ToolAsync("report_issue", fault);
            Assert.True(ticket.GetProperty("gameplayPaused").GetBoolean());
            var paused = await writer.ToolAsync("advance_game", advance with { request_id = "paused" });
            Assert.Equal("IssuePause", paused.GetProperty("reason").GetString());
            var id = ticket.GetProperty("issueId").GetString();
            Assert.Equal(id, paused.GetProperty("issueId").GetString());
            File.WriteAllText(path, JsonSerializer.Serialize(new { pauseOnFault = new[] { branch }, resolved = new[] { id } }));
            Assert.Equal("Unverified", Status(await writer.ToolAsync("check_proposal", new { request_id = original })));
            Assert.Equal("cached", (await client.ToolAsync(talk, answer)).GetProperty("receiptSource").GetString());
            await Blocked(talk, changed, "cached");
            Assert.Equal(4, game.Submissions);
            Assert.Equal("Applied", Status(await writer.ToolAsync("advance_game", advance with { request_id = "continue" })));
            Assert.Equal(5, game.Submissions);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task UnverifiedConversationWithoutRequestIdRequiresANewReportEvenWithoutPausePolicy()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-talk-no-policy-");
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                var report = new { category = "bug", title = "Conversation", description = "Check answer", issue_key = "previous" };
                await client.ToolAsync("report_issue", report);
                var answer = new { action = "reply", option_index = 0 };
                game.WriteResult = new GameActionApplyResult { Submitted = false, ObservedStatus = VerificationStatus.Unverified };
                var untouched = await client.ToolAsync("respond_conversation", answer);
                Assert.Equal("Unverified", Status(untouched));
                Assert.False(untouched.GetProperty("submitted").GetBoolean());
                Assert.False((await client.ToolAsync("get_status", new { })).GetProperty("gameplayPaused").GetBoolean());
                game.WriteResult = game.WriteResult with { Submitted = true };
                Assert.Equal("Unverified", Status(await client.ToolAsync("respond_conversation", answer)));
                var reused = await client.ToolAsync("report_issue", report);
                Assert.True(reused.GetProperty("reused").GetBoolean());
                Assert.True(reused.GetProperty("gameplayPaused").GetBoolean());
                var blocked = await client.ToolAsync("advance_game", new { mode = "step" });
                Assert.Equal("ConversationReview", blocked.GetProperty("reason").GetString());
                Assert.Equal(2, game.Submissions);
                var ticket = await client.ToolAsync("report_issue", report with { issue_key = "current" });
                Assert.False(ticket.GetProperty("gameplayPaused").GetBoolean());
                game.WriteResult = new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied };
                Assert.Equal("Applied", Status(await client.ToolAsync("advance_game", new { mode = "step" })));
                Assert.Equal(3, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }
}
