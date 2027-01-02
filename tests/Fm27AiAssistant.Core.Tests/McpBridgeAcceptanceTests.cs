using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fm27AiAssistant.Bootstrap;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Bridge;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Agent;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed partial class McpBridgeAcceptanceTests
{
    [Fact]
    public async Task StaffApproachRecheckReadsPanelOnceAndTermsUseTheStaffIdentity()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-staff-");
        var port = UnusedPort();
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http);
            await client.InitializeAsync();
            await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto", auto_checkpoint_before_match = false });
            var approach = await client.ToolAsync("propose_club_management", new
            {
                section = "staff", operation = "hire", staff_name = "Ann", role = "Coach", title = "Open", rationale = "Test"
            });
            Assert.Equal("Unverified", approach.GetProperty("status").GetString());
            var id = approach.GetProperty("proposalId").GetString();
            var receipt = await client.ToolAsync("check_proposal", new { proposal_id = id });
            Assert.Equal("Applied", receipt.GetProperty("status").GetString());
            Assert.Equal("Talks opened only", receipt.GetProperty("summary").GetString());
            Assert.Equal(1, game.Submissions);
            var panel = (await client.ToolAsync("get_transfers_and_contracts",
                new { section = "contract_negotiation", allow_navigation = false })).GetProperty("data");
            Assert.Equal("Ann", panel.GetProperty("staffName").GetString());
            Assert.Equal(7, panel.GetProperty("staffId").GetInt32());
            Assert.Equal("Coach", panel.GetProperty("staffRole").GetString());
            Assert.False(panel.GetProperty("submittedToGame").GetBoolean());
            var terms = await client.ToolAsync("propose_contract_offer", new
            {
                operation = "submit_offer", staff_name = "Ann", staff_id = 7, role = "Coach",
                title = "Terms", rationale = "Test", wage = 900, length_years = 2
            });
            Assert.Equal("Applied", terms.GetProperty("status").GetString());
            var step = Assert.IsType<ActionStep>(game.StaffOffer);
            Assert.Null(step.TargetPlayerId);
            Assert.Equal("7", step.Parameters["staffId"]);
            Assert.Equal("Ann", step.Parameters["staffName"]);
            Assert.Equal("Coach", step.Parameters["role"]);
            Assert.Equal("900", step.Parameters["wage"]);
            Assert.Equal("2", step.Parameters["lengthYears"]);
            Assert.Equal(2, game.Submissions);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task CompetitionTablesAreIndependentOfDomesticTableAndOptInAcrossThePipe()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-table-");
        var port = UnusedPort();
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http);
            await client.InitializeAsync();
            const string tool = "get_schedule_and_standings";
            await client.ToolAsync(tool, new { include_league_table = true });
            Assert.Equal(0, game.CompetitionTableReads);
            var reply = await client.ToolAsync(tool, new { include_competition_tables = true, include_last_match = false });
            var table = Assert.Single(reply.GetProperty("data").GetProperty("competitionTables").EnumerateArray());
            Assert.Equal(1, game.CompetitionTableReads);
            Assert.Equal("欧冠联赛", table.GetProperty("competition").GetString());
            var rows = table.GetProperty("rows");
            Assert.Equal(36, rows.GetArrayLength());
            Assert.Equal("Fixture FC", rows[4].GetProperty("team").GetString());
            Assert.Equal(5, rows[4].GetProperty("position").GetInt32());
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task FullAutoKickoffRequestsPauseAndPausedHandoffIsReady()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-kickoff-");
        var port = UnusedPort();
        var game = new FakeGame();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http);
            await client.InitializeAsync();
            await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto", auto_checkpoint_before_match = false });
            await client.ToolAsync("control_match_flow", new { action = "kick_off" });
            Assert.Equal("True", game.LastKickoffPause);
            var ready = await client.ToolAsync("wait_for_state_change", new { until = "match_ready", timeout_seconds = 3 });
            Assert.Equal("match_ready", ready.GetProperty("reason").GetString());
            Assert.True(ready.GetProperty("matchDayFlow").GetProperty("isPaused").GetBoolean());
            await client.ToolAsync("control_match_flow", new { action = "kick_off", pause_on_start = false });
            Assert.Equal("False", game.LastKickoffPause);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task StoryAndIssueAreTextOnlyEvenWhenAnOldCallerRequestsScreenshots()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-media-");
        var port = UnusedPort();
        var game = new FakeGame();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http);
            await client.InitializeAsync();

            const string quote = "罗马 \"球员\" \\u8F6C\n<标记> & 😄";
            var moment = await client.CallAsync("tools/call", new { name = "story_moment",
                arguments = new { operation = "record", title = "罗马德比制胜球", summary = "补时进球 · João ⚽", quote = quote, category = "goal", take_screenshot = true } });
            Assert.False(moment.GetProperty("isError").GetBoolean());
            var momentData = moment.GetProperty("structuredContent");
            Assert.True(momentData.GetProperty("ok").GetBoolean());
            var text = moment.GetProperty("content")[0].GetProperty("text").GetString()!;
            Assert.Contains("罗马德比制胜球", text);
            Assert.Contains("补时进球 · João", text);
            Assert.DoesNotContain("<标记>", text);
            using var parsed = JsonDocument.Parse(text);
            Assert.True(JsonElement.DeepEquals(momentData, parsed.RootElement));
            Assert.Equal(quote, parsed.RootElement.GetProperty("moment").GetProperty("quote").GetString());
            Assert.Equal(JsonValueKind.Null, momentData.GetProperty("screenshot").ValueKind);
            Assert.Equal(JsonValueKind.Null, momentData.GetProperty("moment").GetProperty("screenshotPath").ValueKind);
            Assert.All(moment.GetProperty("content").EnumerateArray(), b => Assert.Equal("text", b.GetProperty("type").GetString()));

            var issue = await client.CallAsync("tools/call", new { name = "report_issue",
                arguments = new { category = "bug", title = "Stuck on popup", description = "Continue did nothing.", include_diagnostics = false, include_screenshot = true } });
            Assert.False(issue.GetProperty("isError").GetBoolean());
            var issueData = issue.GetProperty("structuredContent");
            Assert.True(issueData.GetProperty("ok").GetBoolean());
            Assert.Equal(JsonValueKind.Null, issueData.GetProperty("screenshot").ValueKind);
            Assert.False(issueData.TryGetProperty("screenshotPath", out _));
            Assert.All(issue.GetProperty("content").EnumerateArray(), b => Assert.Equal("text", b.GetProperty("type").GetString()));
            Assert.False(File.Exists(Path.Combine(issueData.GetProperty("bundleDir").GetString()!, "issue-screenshot.png")));

            var textOnly = await client.CallAsync("tools/call", new { name = "story_moment",
                arguments = new { operation = "record", title = "No shot", summary = "Text only.", take_screenshot = false } });
            Assert.All(textOnly.GetProperty("content").EnumerateArray(), block => Assert.Equal("text", block.GetProperty("type").GetString()));
            Assert.Equal(JsonValueKind.Null, textOnly.GetProperty("structuredContent").GetProperty("screenshot").ValueKind);

            var queried = await client.ToolAsync("story_moment", new { operation = "query", limit = 10 });
            Assert.True(queried.GetProperty("ok").GetBoolean());
            Assert.Equal(2, queried.GetProperty("total").GetInt32());

            Assert.Equal(0, game.ScreenshotCaptures);
            Assert.False(File.Exists(game.LastScreenshotPath!));
            Assert.Empty(Directory.GetFiles(directory.FullName, "*.png", SearchOption.AllDirectories));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task SlowTacticProposalReturnsAReceiptThatSurvivesReconnect()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-tactic-");
        var port = UnusedPort();
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http, timeoutSeconds: 20);
            await client.InitializeAsync();
            await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
            var change = new
            {
                operation = "set_team_instruction", instruction_id = 9, option_id = 1,
                title = "Lower the line of engagement", rationale = "Regression fixture",
                request_id = "fixture-slow-tactic-001"
            };

            var receipt = await client.ToolAsync("propose_tactic_change", change);
            Assert.True(receipt.GetProperty("ok").GetBoolean(), receipt.GetRawText());
            Assert.Equal("Processing", Status(receipt));
            var id = receipt.GetProperty("proposalId").GetString();
            Assert.False(string.IsNullOrWhiteSpace(id));

            using var secondHttp = new HttpClient { BaseAddress = http.BaseAddress };
            var reconnected = new JsonRpcClient(secondHttp);
            await reconnected.InitializeAsync();
            var query = new { proposal_id = id, timeout_seconds = 0 };
            Assert.Equal("Processing", Status(await reconnected.ToolAsync("check_proposal", query)));
            var duplicate = await reconnected.ToolAsync("propose_tactic_change", change);
            Assert.Equal(id, duplicate.GetProperty("proposalId").GetString());
            var blocked = await reconnected.CallAsync("tools/call", new { name = "propose_tactic_change",
                arguments = new { change.operation, change.instruction_id, change.option_id, change.title, change.rationale } });
            Assert.False(blocked.GetProperty("isError").GetBoolean());
            Assert.Equal("Busy", Status(blocked.GetProperty("structuredContent")));
            Assert.Equal(1, game.Submissions);

            var waiter = reconnected.ToolAsync("check_proposal", new { change.request_id, timeout_seconds = 10 });
            var status = await client.ToolAsync("get_status", new { }).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Fixture FC", status.GetProperty("clubName").GetString());
            var flow = await client.ToolAsync("get_game_flow_state", new { }).WaitAsync(TimeSpan.FromSeconds(5));
            var rev = flow.GetProperty("stateRev").GetInt64();
            var epoch = flow.GetProperty("stateEpoch").GetString();
            var stateWaiter = client.ToolAsync("wait_for_state_change", new { after_rev = rev, state_epoch = epoch, timeout_seconds = 5 });
            game.ChangeDate("2026-12-02");
            var changed = await stateWaiter;
            Assert.Equal("changed", changed.GetProperty("reason").GetString());
            Assert.True(changed.GetProperty("stateRev").GetInt64() > rev);

            game.ReleaseTacticWrite.TrySetResult();
            receipt = await waiter;
            Assert.Equal("Applied", Status(receipt));
            Assert.True(receipt.GetProperty("steps")[0].GetProperty("submittedToGame").GetBoolean());
            Assert.Equal(1, game.Submissions);
        }
        finally
        {
            game.ReleaseTacticWrite.TrySetResult();
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task QueuedConfirmationRevalidatesAndRequestJournalPreventsReplayAfterRestart()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-queue-");
        var game = new FakeGame();
        game.LeaveMatch();
        var firstArgs = new
        {
            operation = "set_team_instruction", instruction_id = 9, option_id = 1,
            title = "First instruction", rationale = "Regression fixture", request_id = "queue-first-001"
        };
        try
        {
            var port = UnusedPort();
            using (var fixture = new CompanionFixture(owner, game, directory.FullName, port))
            {
                await fixture.WaitForStartupAsync();
                using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
                var client = new JsonRpcClient(http);
                await client.InitializeAsync();
                var first = await client.ToolAsync("propose_tactic_change", firstArgs);
                var second = await client.ToolAsync("propose_tactic_change", new
                {
                    firstArgs.operation, firstArgs.instruction_id, firstArgs.option_id, title = "Queued instruction",
                    firstArgs.rationale
                });
                Assert.Equal("PendingConfirmation", Status(first));
                Assert.Equal("PendingConfirmation", Status(second));
                var firstId = first.GetProperty("proposalId").GetString();
                var secondId = second.GetProperty("proposalId").GetString();

                Assert.Equal("Processing", Status(await client.ToolAsync("confirm_proposal",
                    new { proposal_id = firstId, preview_version = 1 })));
                Assert.Equal("Queued", Status(await client.ToolAsync("confirm_proposal",
                    new { proposal_id = secondId, preview_version = 1, queue_if_busy = true })));
                var waiting = await client.CallAsync("tools/call", new
                {
                    name = "check_proposal", arguments = new { proposal_id = secondId, timeout_seconds = 1 },
                    _meta = new { progressToken = "qa-queue-token" }
                });
                Assert.Equal("Queued", Status(waiting.GetProperty("structuredContent")));
                Assert.Equal("qa-queue-token", client.LastProgressToken);
                Assert.Equal(1, game.Submissions);

                game.ReleaseTacticWrite.TrySetResult();
                var end = await client.ToolAsync("check_proposal", new { proposal_id = secondId, timeout_seconds = 5 });
                Assert.Equal("Applied", Status(end));
                Assert.Equal(2, game.Submissions);
            }

            port = UnusedPort();
            using var restarted = new CompanionFixture(owner, game, directory.FullName, port);
            await restarted.WaitForStartupAsync();
            using var afterHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var after = new JsonRpcClient(afterHttp);
            await after.InitializeAsync();
            // The request journal survives the restart: the same request_id resolves to its last receipt
            // instead of an unknown outcome, and replaying it does not submit to the game again.
            Assert.Equal("Applied", Status(await after.ToolAsync("propose_tactic_change", firstArgs)));
            Assert.Equal("Applied", Status(await after.ToolAsync("check_proposal", new { firstArgs.request_id })));
            Assert.Equal(2, game.Submissions);
        }
        finally
        {
            game.ReleaseTacticWrite.TrySetResult();
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void BootstrapRetriesASharingViolationWithoutIgnoringOtherFailures()
    {
        var reads = 0;
        Assert.Equal("released", SteamBuildGate.ReadManifest("manifest", _ =>
            ++reads == 1 ? throw new IOException("Steam writing", unchecked((int)0x80070020)) : "released"));
        Assert.Equal(2, reads);
        Assert.Throws<FileNotFoundException>(() => SteamBuildGate.ReadManifest("manifest", _ =>
        {
            reads++;
            throw new FileNotFoundException();
        }));
        Assert.Equal(3, reads);
    }

    [Fact]
    public void BootstrapStopsUnknownBuildsAndChangedFilesBeforeLoadingTheBridge()
    {
        var temporary = Directory.CreateTempSubdirectory("fm27-bootstrap-");
        try
        {
            var steamApps = Directory.CreateDirectory(Path.Combine(temporary.FullName, "steamapps"));
            var game = Directory.CreateDirectory(Path.Combine(steamApps.FullName, "common", "Football Manager 27"));
            var executable = Path.Combine(game.FullName, "fm.exe");
            var metadata = Path.Combine(game.FullName, "GameAssembly.dll");
            File.WriteAllText(executable, "fixture only");
            File.WriteAllText(metadata, "verified fixture");
            var files = new Dictionary<string, string> { ["GameAssembly.dll"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(metadata))) };
            var builds = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["26797085"] = files };
            var manifest = Path.Combine(steamApps.FullName, "appmanifest_4530370.acf");
            const string body = "\"AppState\"\n{\n\t\"appid\"\t\"4530370\"\n\t\"installdir\"\t\"Football Manager 27\"\n\t\"buildid\"\t\"{0}\"\n}";
            File.WriteAllText(manifest, body.Replace("{0}", "26797085"));
            Assert.True(SteamBuildGate.Check(executable, builds).Supported);

            File.WriteAllText(manifest, body.Replace("{0}", "26797086"));
            var unknown = SteamBuildGate.Check(executable, builds);
            Assert.False(unknown.Supported);
            Assert.Contains("26797086", unknown.Message);

            File.WriteAllText(manifest, body.Replace("{0}", "26797085"));
            File.AppendAllText(metadata, "changed");
            Assert.False(SteamBuildGate.Check(executable, builds).Supported);
        }
        finally { temporary.Delete(recursive: true); }
    }

    [Fact]
    public async Task McpUsesOnePreviewOneSubmissionAndExitsOnPluginShutdown()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-test-");
        var port = UnusedPort();
        var game = new FakeGame();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http);
            await client.InitializeAsync();
            Assert.False(File.Exists(Path.Combine(directory.FullName, "mcp-token.txt")));
            var list = await client.CallAsync("tools/list", new { });
            var listJsonBytes = Encoding.UTF8.GetByteCount(list.GetRawText());
            Assert.True(listJsonBytes <= 33_000, $"tools/list JSON size was {listJsonBytes} bytes");
            var names = list.GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ToArray();
            Assert.Equal(50, names.Length);
            Assert.True(list.GetProperty("tools").EnumerateArray().Single(t => t.GetProperty("name").GetString() == "get_screen_snapshot").GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
            var snapshot = await client.ToolAsync("get_screen_snapshot", new { section = "tables", query = "球员", limit = 1 });
            var cell = snapshot.GetProperty("data").GetProperty("items")[0];
            Assert.Equal("球员", cell.GetProperty("columnLabel").GetString());
            Assert.Equal(7, cell.GetProperty("rowIndex").GetInt32());
            Assert.Equal("name", cell.GetProperty("columnId").GetString());
            Assert.Equal(new ScreenSnapshotRequest("tables", "球员", 0, 1), game.LastScreenRequest);
            Assert.Contains("wait_for_match_event", names);
            Assert.DoesNotContain("get_match_events", names);
            Assert.Contains("get_club_management", names);

            var defaultWatchSet = MatchEventWatchKinds.ResolveWatchSet(null);
            Assert.Contains(MatchEventWatchKinds.YellowCard, defaultWatchSet);
            Assert.DoesNotContain(MatchEventWatchKinds.DugoutAdvice, defaultWatchSet);

            // End-to-end live event watch: emit dugout_advice (ignored by default) then goal (triggers + auto-pauses)
            await client.ToolAsync("set_autonomy_policy", new { policy = "supervised" });
            var watchTask = client.ToolAsync("wait_for_match_event", new
            {
                since_seq = 0,
                resume_first = true,
                auto_pause_on_event = true,
                timeout_seconds = 10
            });
            await Task.Delay(150);
            game.EmitMatchEvent(MatchEventWatchKinds.DugoutAdvice, 32, "Dugout suggests pressing higher");
            await Task.Delay(100);
            Assert.False(watchTask.IsCompleted);
            game.ChangeScore(1);
            game.EmitMatchEvent(MatchEventWatchKinds.Goal, 33, "GOAL FOR Fixture FC! 1-0");
            var watchResult = await watchTask;
            Assert.True(watchResult.GetProperty("ok").GetBoolean());
            Assert.True(watchResult.GetProperty("triggered").GetBoolean());
            Assert.Equal("event", watchResult.GetProperty("reason").GetString());
            Assert.True(watchResult.GetProperty("pausedByTrigger").GetBoolean());
            Assert.Equal(2L, watchResult.GetProperty("cursorSeq").GetInt64());
            Assert.Equal("goal", watchResult.GetProperty("events")[0].GetProperty("kind").GetString());

            // Non-blocking journal read via timeout_seconds=0 returns both events in order
            var journal = await client.ToolAsync("wait_for_match_event", new { timeout_seconds = 0, since_seq = 0, limit = 10 });
            Assert.True(journal.GetProperty("ok").GetBoolean());
            Assert.Equal(2, journal.GetProperty("total").GetInt32());
            Assert.Equal(2L, journal.GetProperty("cursorSeq").GetInt64());
            game.ChangeScore(0);
            Assert.Contains("propose_club_management", names);
            Assert.Contains("manage_shortlist_and_scouting", names);
            Assert.Contains("move_player_squad", names);
            Assert.Contains("get_ige", names);
            Assert.Contains("propose_ige", names);
            Assert.Contains("get_game_flow_state", names);
            Assert.Contains("wait_for_state_change", names);
            Assert.Contains("check_proposal", names);
            Assert.Contains("advance_game", names);
            Assert.Contains("respond_dialog", names);
            Assert.Contains("control_match_flow", names);
            Assert.Contains("set_autonomy_policy", names);
            Assert.DoesNotContain("capture_game_screenshot", names);
            Assert.Contains("story_moment", names);
            Assert.Contains("report_issue", names);
            Assert.Contains("get_diagnostics_bundle", names);
            Assert.DoesNotContain("go_on_holiday", names);
            Assert.DoesNotContain("instant_result", names);
            Assert.Contains("get_player_detail", names);
            Assert.Contains("get_tactics", names);
            Assert.Contains("get_set_pieces_and_roles", names);
            Assert.Contains("get_training", names);
            Assert.Contains("navigate_to_screen", names);
            Assert.Contains("propose_set_pieces_and_roles", names);
            Assert.Contains("propose_training_change", names);
            Assert.Contains("propose_tactic_change", names);
            Assert.Contains("propose_match_tweak", names);
            Assert.Contains("confirm_proposal", names);
            Assert.DoesNotContain("get_save_memory", names);

            var status = await client.ToolAsync("get_status", new { });
            Assert.Equal("Fixture FC", status.GetProperty("clubName").GetString());
            Assert.True(status.GetProperty("canConfirmProposals").GetBoolean());
            var facts = await client.ToolAsync("get_player_detail", new { query = "7" });
            Assert.False(facts.GetProperty("data").TryGetProperty("currentAbility", out _));
            Assert.False(facts.GetProperty("data").TryGetProperty("hiddenAttributes", out _));
            var igeHidden = await client.ToolAsync("get_ige", new { mode = "hidden_profile", query = "7" });
            Assert.Equal(120, igeHidden.GetProperty("data").GetProperty("currentAbility").GetInt32());

            var staffQuery = new { mode = "hidden_profile", target_type = "staff", target_id = 27, query = "Fixture Coach" };
            var missingStaff = await client.ToolAsync("get_ige", staffQuery);
            Assert.False(missingStaff.GetProperty("ok").GetBoolean());
            Assert.True(missingStaff.GetProperty("isIgeAvailable").GetBoolean());
            Assert.Equal("ige_target_not_open", missingStaff.GetProperty("code").GetString());
            Assert.Equal(27, missingStaff.GetProperty("requestedId").GetInt32());
            Assert.False(missingStaff.TryGetProperty("data", out _));
            game.StaffPage = new IgePanelStateSnapshot
            {
                IsIgeAvailable = true, IsIgePanelOpen = true, TargetType = "staff", TargetId = 27,
                TargetTitle = "Fixture Coach", ActiveTabs = ["Staff Attributes", "Hidden Attributes"],
                Fields = [new IgeFieldEntry { Label = "Professionalism", CurrentValue = "15", Kind = "number" }]
            };
            var staffData = (await client.ToolAsync("get_ige", staffQuery)).GetProperty("data");
            Assert.Equal(27, staffData.GetProperty("targetId").GetInt32());
            Assert.Equal("15", staffData.GetProperty("fields")[0].GetProperty("currentValue").GetString());
            var mismatch = await client.ToolAsync("get_ige", new { mode = "hidden_profile", target_type = "staff",
                target_id = 28, target_name = "Fixture Coach", open_panel = false });
            Assert.False(mismatch.GetProperty("ok").GetBoolean());
            Assert.Equal("ige_target_unverified", mismatch.GetProperty("code").GetString());
            Assert.False(mismatch.TryGetProperty("data", out _));
            game.StaffPage = new IgePanelStateSnapshot { Note = "IGE disabled" };
            var passiveIge = await client.ToolAsync("get_ige", new { mode = "panel", open_panel = false });
            Assert.False(passiveIge.GetProperty("data").GetProperty("isIgeAvailable").GetBoolean());
            var instructions = await client.ToolAsync("get_tactics", new { section = "instructions", scope = "all" });
            Assert.Equal(1, instructions.GetProperty("data").GetProperty("team").GetArrayLength());
            var setPieces = await client.ToolAsync("get_set_pieces_and_roles", new { section = "routines", kind = "corner" });
            Assert.Equal("corner", setPieces.GetProperty("data").GetProperty("routines")[0].GetProperty("kind").GetString());
            var spTakers = await client.ToolAsync("get_set_pieces_and_roles", new { section = "takers", kind = "corner" });
            Assert.Equal("corner", spTakers.GetProperty("data").GetProperty("activeKind").GetString());
            var penalties = await client.ToolAsync("get_set_pieces_and_roles", new { section = "penalties" });
            Assert.Equal("Striker", penalties.GetProperty("data").GetProperty("takers")[0].GetProperty("name").GetString());
            var captains = await client.ToolAsync("get_set_pieces_and_roles", new { section = "captains" });
            Assert.Equal("Skipper", captains.GetProperty("data").GetProperty("captain").GetProperty("name").GetString());
            var weekStyles = await client.ToolAsync("get_training", new { section = "week_styles" });
            Assert.Equal("General", weekStyles.GetProperty("data").GetProperty("weeks")[0].GetProperty("currentStyle").GetString());
            var coaches = await client.ToolAsync("get_training", new { section = "coaches" });
            Assert.Equal("Coach A", coaches.GetProperty("data").GetProperty("coaches")[0].GetProperty("name").GetString());
            var scouting = await client.ToolAsync("get_registration_and_numbers", new { section = "scouting", allow_navigation = false });
            Assert.False(scouting.GetProperty("data").GetProperty("complete").GetBoolean());
            var mentoring = await client.ToolAsync("get_training", new { section = "mentoring" });
            Assert.Equal("Group 1", mentoring.GetProperty("data").GetProperty("groups")[0].GetProperty("name").GetString());
            var traits = await client.ToolAsync("get_training", new { section = "traits" });
            Assert.Equal("Test Player", traits.GetProperty("data").GetProperty("playerName").GetString());
            var opp = await client.ToolAsync("get_tactics", new { section = "opposition" });
            Assert.Equal("Opp Wing", opp.GetProperty("data").GetProperty("players")[0].GetProperty("name").GetString());
            var nav = await client.ToolAsync("navigate_to_screen", new { screen = "penalties" });
            Assert.True(nav.GetProperty("data").GetProperty("navigated").GetBoolean());

            var invalid = await client.ToolAsync("propose_match_tweak", new { scope = "team", tweak_id = "EaseOffPressing", turn_off = "false", rationale = "Test" });
            Assert.False(invalid.GetProperty("ok").GetBoolean());
            var preview = await client.ToolAsync("propose_match_tweak", new { scope = "team", tweak_id = "EaseOffPressing", rationale = "Test" });
            Assert.Equal("PendingConfirmation", Status(preview));
            Assert.Equal(0, game.Submissions);
            var proposalId = preview.GetProperty("proposalId").GetString();

            game.ChangeScore(1);
            var stale = await client.ToolAsync("confirm_proposal", new { proposal_id = proposalId, preview_version = 1 });
            Assert.Equal("Stale", Status(stale));
            Assert.Equal(0, game.Submissions);

            preview = await client.ToolAsync("propose_match_tweak", new { scope = "team", tweak_id = "EaseOffPressing", rationale = "Test" });
            proposalId = preview.GetProperty("proposalId").GetString();
            var args = new { proposal_id = proposalId, preview_version = 1 };
            Assert.Equal("PendingInGame", Status(await client.ToolAsync("confirm_proposal", args)));
            Assert.Equal(1, game.Submissions);

            var reconnected = new JsonRpcClient(http);
            await reconnected.InitializeAsync();
            Assert.Equal("PendingInGame", Status(await reconnected.ToolAsync("confirm_proposal", args)));
            Assert.Equal(1, game.Submissions);

            game.ActivateTweak();
            var confirmed = await reconnected.ToolAsync("check_proposal", new { proposal_id = proposalId });
            Assert.Equal("Applied", Status(confirmed));
            Assert.True(confirmed.GetProperty("steps")[0].GetProperty("submittedToGame").GetBoolean());
            Assert.Equal(1, game.Submissions);

            await fixture.StopBridgeAsync();
            Assert.Equal(0, fixture.Companion.ExitCode);
            AssertPortReleased(port);

            using var reopened = new CompanionFixture(owner, game, directory.FullName, port);
            await reopened.WaitForStartupAsync();
            var newSession = new JsonRpcClient(http);
            await newSession.InitializeAsync();
            Assert.Equal("Fixture FC", (await newSession.ToolAsync("get_status", new { })).GetProperty("clubName").GetString());
            await reopened.StopBridgeAsync();
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task McpExitsOnOwnerProcessDeathWhileTheBridgePipeIsStillOpen()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-crash-");
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("ping.exe", "-t 127.0.0.1")
            : new ProcessStartInfo("sleep", "30");
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        using var owner = Process.Start(start)!;
        try
        {
            var port = UnusedPort();
            using var fixture = new CompanionFixture(owner, new FakeGame(), directory.FullName, port);
            await fixture.WaitForStartupAsync();

            // Only the fixture process dies. The pipe remains open, so this exercises the process watcher.
            owner.Kill();
            await owner.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.Companion.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal(0, fixture.Companion.ExitCode);
            AssertPortReleased(port);
        }
        finally
        {
            if (!owner.HasExited) owner.Kill();
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task McpListensOnAllInterfacesWithoutLanConfiguration()
    {
        var address = NetworkInterface.GetAllNetworkInterfaces().Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
            .Select(unicast => unicast.Address)
            .FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork &&
                                  ip.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _]);
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-any-");
        using var owner = Process.GetCurrentProcess();
        try
        {
            var port = UnusedPort();
            var game = new FakeGame();
            using var localHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();

            var local = new JsonRpcClient(localHttp);
            await local.InitializeAsync();
            Assert.Equal("Fixture FC", (await local.ToolAsync("get_status", new { })).GetProperty("clubName").GetString());

            if (address is not null)
            {
                using var remoteHttp = new HttpClient(new SocketsHttpHandler { UseProxy = false })
                    { BaseAddress = new Uri($"http://{address}:{port}/") };
                var remote = new JsonRpcClient(remoteHttp);
                await remote.InitializeAsync();
                Assert.Equal("Fixture FC", (await remote.ToolAsync("get_status", new { })).GetProperty("clubName").GetString());

                using var bypass = new HttpRequestMessage(HttpMethod.Post, "mcp")
                {
                    Content = new StringContent("""{"jsonrpc":"2.0","id":99,"method":"tools/list"}""", Encoding.UTF8, "application/json")
                };
                bypass.Headers.Add("Accept", "application/json, text/event-stream");
                bypass.Headers.Add("MCP-Protocol-Version", "2025-11-25");
                bypass.Headers.Add("Mcp-Session-Id", remote.SessionId);
                bypass.Headers.Host = "invalid.example";
                bypass.Headers.Add("Origin", "http://invalid.example");
                using var accepted = await remoteHttp.SendAsync(bypass);
                Assert.True(accepted.IsSuccessStatusCode, accepted.StatusCode.ToString());
            }

            await fixture.StopBridgeAsync();
            Assert.Equal(0, fixture.Companion.ExitCode);
            Assert.Contains($"http://0.0.0.0:{port}/mcp", File.ReadAllText(Path.Combine(directory.FullName, "mcp.log")));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task BatchProposalFlowsThroughMcpSessionWithProcessingAndRequestId()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-batch-");
        using var owner = Process.GetCurrentProcess();
        try
        {
            var port = UnusedPort();
            var game = new FakeGame();
            game.LeaveMatch();
            game.ReleaseTacticWrite.TrySetResult();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();

            var client = new JsonRpcClient(http);
            await client.InitializeAsync();

            // A response reorders the whole activity list, even for other players.
            var staleBatch = new
            {
                request_id = "batch-req-001",
                title = "Incoming offers",
                rationale = "Keep these players",
                items = new[] { ("ta:p1:r0", "A"), ("ta:p1:r1", "A"), ("ta:p2:r0", "B"),
                    ("ta:p3:r0", "C"), ("ta:p3:r1", "C"), ("ta:p3:r2", "C") }
                    .Select(row => new { tool = "propose_transfer_action", arguments = new
                    {
                        section = "respond_offer", operation = "reject", offer_id = row.Item1, expected_player = row.Item2
                    } })
            };
            async Task RejectStaleBatch(string requestId)
            {
                var submissions = game.Submissions;
                var rejected = await client.ToolAsync("propose_batch", staleBatch with { request_id = requestId });
                Assert.Equal("Rejected", Status(rejected));
                Assert.Contains("get_transfers_and_contracts", rejected.GetProperty("error").GetString());
                Assert.False(rejected.TryGetProperty("proposalId", out _));
                Assert.Equal(submissions, game.Submissions);
            }
            await RejectStaleBatch("batch-req-001");

            // 1. propose_batch with request_id stages a 2-step heterogeneous proposal
            var staged = await client.ToolAsync("propose_batch", new
            {
                request_id = "batch-req-001",
                title = "Pre-match tactic + set piece batch",
                rationale = "Adjust engagement and corner delivery together",
                items = new object[]
                {
                    new { tool = "propose_tactic_change", arguments = new { operation = "set_team_instruction", instruction_id = 9, option_id = 1 } },
                    new { tool = "propose_set_pieces_and_roles", arguments = new { section = "routine", kind = "corner", operation = "set_delivery", delivery = "out" } }
                }
            });
            Assert.True(staged.GetProperty("ok").GetBoolean());
            Assert.Equal("PendingConfirmation", Status(staged));
            Assert.Equal(2, staged.GetProperty("totalSteps").GetInt32());
            var proposalId = staged.GetProperty("proposalId").GetString()!;

            // Confirming returns Applied (or Processing -> check_proposal -> Applied)
            var confirmed = await client.ToolAsync("confirm_proposal", new { proposal_id = proposalId, preview_version = 1 });
            var final = Status(confirmed) == "Processing"
                ? await client.ToolAsync("check_proposal", new { proposal_id = proposalId, timeout_seconds = 10 })
                : confirmed;
            Assert.Equal("Applied", Status(final));
            Assert.Equal(2, final.GetProperty("totalSteps").GetInt32());
            Assert.Equal(2, final.GetProperty("completedSteps").GetInt32());
            Assert.Equal(2, final.GetProperty("steps").GetArrayLength());

            // Recovering by request_id returns the same receipt
            var recovered = await client.ToolAsync("check_proposal", new { request_id = "batch-req-001" });
            Assert.Equal(proposalId, recovered.GetProperty("proposalId").GetString());
            Assert.Equal("Applied", Status(recovered));

            // 2. propose_tactic_change(operation="batch") in full_auto auto-confirms and applies
            await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto", auto_checkpoint_before_match = false });
            await RejectStaleBatch("batch-auto");
            var tacticBatch = await client.ToolAsync("propose_tactic_change", new
            {
                operation = "batch",
                title = "Two tactic edits",
                rationale = "Test batch shortcut",
                changes = new object[]
                {
                    new { operation = "set_mentality", mentality = "Positive" },
                    new { operation = "set_team_instruction", instruction_id = 9, option_id = 1 }
                }
            });
            var tacticFinal = Status(tacticBatch) == "Processing"
                ? await client.ToolAsync("check_proposal", new { proposal_id = tacticBatch.GetProperty("proposalId").GetString(), timeout_seconds = 10 })
                : tacticBatch;
            Assert.Equal("Applied", Status(tacticFinal));
            Assert.Equal(2, tacticFinal.GetProperty("totalSteps").GetInt32());
            Assert.Equal(2, tacticFinal.GetProperty("completedSteps").GetInt32());

            await fixture.StopBridgeAsync();
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task SessionsKeepConsentSeparateAndObserversCanPageWhileWatching()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-watch-");
        var port = UnusedPort();
        var game = new FakeGame();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            using (var fixture = new CompanionFixture(owner, game, directory.FullName, port))
            {
                await fixture.WaitForStartupAsync();
                var writer = new JsonRpcClient(http);
                var observer = new JsonRpcClient(http);
                await writer.InitializeAsync();
                await observer.InitializeAsync();
                await writer.ToolAsync("set_autonomy_policy", new { policy = "full_auto", auto_checkpoint_before_match = false });
                var policy = await writer.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                Assert.False(policy.GetProperty("autoCheckpointBeforeMatch").GetBoolean());
                Assert.Equal("assisted", (await observer.ToolAsync("get_status", new { })).GetProperty("autonomyPolicy").GetString());
                Assert.Equal("Rejected", Status(await observer.ToolAsync("control_match_flow", new { action = "pause" })));
                Assert.Equal("Rejected", Status(await writer.ToolAsync("manage_save_game", new { operation = "load", request_id = "load" })));
                Assert.Equal("NotFound", Status(await writer.ToolAsync("check_proposal", new { request_id = "load" })));
                Assert.Equal("Rejected", Status(await writer.ToolAsync("report_issue", new { category = "bug", title = "qa", description = "qa", operation = "record", summary = "qa" })));
                Assert.Equal(0, (await writer.ToolAsync("story_moment", new { operation = "query" })).GetProperty("total").GetInt32());
                Assert.Equal(0, game.Submissions);

                var watch = writer.ToolAsync("wait_for_match_event", new { timeout_seconds = 45, auto_pause_on_event = false });
                await Task.Delay(250);
                var live = await observer.ToolAsync("get_live_match_state", new { });
                Assert.True(live.GetProperty("data").GetProperty("isDuringMatch").GetBoolean());
                Assert.Equal(0, (await observer.ToolAsync("wait_for_match_event", new { timeout_seconds = 0 })).GetProperty("total").GetInt32());
                Assert.False(watch.IsCompleted);
                for (var i = 1; i <= 4; i++) game.EmitMatchEvent("goal", i, "Goal");
                var trigger = await watch;
                Assert.True(trigger.GetProperty("triggered").GetBoolean());
                var lineupKey = trigger.GetProperty("liveState").GetProperty("lineupKey").GetString();
                var repeat = await writer.ToolAsync("wait_for_match_event", new { timeout_seconds = 1, lineup_key = lineupKey, since_seq = 4 });
                Assert.True(repeat.GetProperty("liveState").GetProperty("lineupUnchanged").GetBoolean());
                foreach (var state in new[] { live.GetProperty("data"), trigger.GetProperty("liveState"), repeat.GetProperty("liveState") })
                    Assert.Equal(2000015300, state.GetProperty("usedSubstituteIds")[0].GetInt32());
                var page = await observer.ToolAsync("wait_for_match_event", new { timeout_seconds = 0, history_mode = "incremental", limit = 2 });
                Assert.Equal(2, page.GetProperty("cursorSeq").GetInt32());
                Assert.True(page.GetProperty("hasMore").GetBoolean());
                var more = await observer.ToolAsync("wait_for_match_event", new { timeout_seconds = 0, history_mode = "incremental", since_seq = 2, limit = 2 });
                Assert.Equal(3, more.GetProperty("events")[0].GetProperty("seq").GetInt32());
                Assert.False(more.GetProperty("hasMore").GetBoolean());
                var latest = await observer.ToolAsync("wait_for_match_event", new { timeout_seconds = 0, limit = 2 });
                Assert.True(latest.GetProperty("omittedEarlier").GetBoolean());

                object Tweak(string id) => new { scope = "team", tweak_id = "EaseOffPressing", rationale = "Test", request_id = id };
                var staged = await observer.ToolAsync("propose_match_tweak", Tweak("cancel"));
                await observer.ToolAsync("cancel_proposal", new { proposal_id = staged.GetProperty("proposalId").GetString() });
                var pending = await observer.ToolAsync("propose_match_tweak", Tweak("goal"));
                await observer.ToolAsync("confirm_proposal", new { proposal_id = pending.GetProperty("proposalId").GetString(), preview_version = 1 });
                game.ActivateTweak();
                Assert.Equal("Applied", Status(await observer.ToolAsync("check_proposal", new { request_id = "goal", timeout_seconds = 2 })));
                await fixture.StopBridgeAsync();
            }
            using var restarted = new CompanionFixture(owner, game, directory.FullName, port);
            await restarted.WaitForStartupAsync();
            var after = new JsonRpcClient(http);
            await after.InitializeAsync();
            Assert.Equal("Applied", Status(await after.ToolAsync("check_proposal", new { request_id = "goal" })));
            Assert.Equal("Cancelled", Status(await after.ToolAsync("check_proposal", new { request_id = "cancel" })));
            Assert.Equal(1, game.Submissions);
            await restarted.StopBridgeAsync();
        }
        finally { directory.Delete(recursive: true); }
    }

    private static string? Status(JsonElement response) => response.GetProperty("status").GetString();

    private static int UnusedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void AssertPortReleased(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
    }

    [Theory]
    [InlineData("full_auto")]
    [InlineData("supervised")]
    public async Task TransferListingReturnsProcessingAndRechecksTheSameScopedWrite(string policy)
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-listing-");
        var port = UnusedPort();
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http, timeoutSeconds: 8);
            await client.InitializeAsync();
            var scope = Guid.NewGuid().ToString("N");
            await client.ToolAsync("set_autonomy_policy", new { policy, request_scope = scope });
            var listing = new
            {
                section = "player_status", operation = "transfer_list", player_id = 7, player_name = "Test Player",
                title = "Test listing", rationale = "Slow listing", request_id = "r6"
            };
            foreach (var operation in new[] { "transfer_list", "offer_to_clubs" })
            {
                var invalid = await client.ToolAsync("propose_transfer_action",
                    listing with { section = "bid", operation = operation });
                Assert.Equal("Rejected", Status(invalid));
                Assert.Contains("section=player_status", invalid.GetProperty("error").GetString());
                var complete = await client.ToolAsync("propose_transfer_action", new
                {
                    section = "bid", operation, listing.player_id, listing.player_name, bid_type = "transfer",
                    listing.title, listing.rationale, listing.request_id
                });
                Assert.Equal("Rejected", Status(complete));
                Assert.Contains("section=player_status", complete.GetProperty("error").GetString());
                Assert.False(complete.TryGetProperty("proposalId", out _));
                Assert.Equal(0, game.Submissions);
            }
            // Invalid calls did not reserve this request. The corrected listing can run exactly once.
            var receipt = await client.ToolAsync("propose_transfer_action", listing);
            if (policy == "supervised")
                receipt = await client.ToolAsync("confirm_proposal",
                    new { proposal_id = receipt.GetProperty("proposalId").GetString(), preview_version = 1 });
            Assert.Equal("Processing", Status(receipt));
            Assert.Equal("check_proposal", receipt.GetProperty("nextAction").GetString());
            Assert.Equal(scope + ".r6", receipt.GetProperty("requestId").GetString());
            game.ReleaseTacticWrite.TrySetResult();
            var final = await client.ToolAsync("check_proposal", new { request_id = "r6", timeout_seconds = 5 });
            Assert.Equal("Applied", Status(final));
            Assert.Equal(receipt.GetProperty("proposalId").GetString(), final.GetProperty("proposalId").GetString());
            Assert.Equal("Applied", Status(await client.ToolAsync("propose_transfer_action", listing)));
            Assert.Equal(1, game.Submissions);
        }
        finally
        {
            game.ReleaseTacticWrite.TrySetResult();
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TrainingWeekStyleProposalReturnsProcessingReceiptAndSettlesToApplied()
    {
        // v2.1.35 / Hermes e317dffe88: propose_training_week_style must answer with a recoverable Processing receipt
        // (proposalId + nextAction=wait_for_proposal) instead of holding the call open past the client's 60s timeout.
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-weekstyle-");
        var port = UnusedPort();
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            // The client keeps the real 60s budget; the receipt itself must come back immediately.
            var client = new JsonRpcClient(http, timeoutSeconds: 60);
            await client.InitializeAsync();
            await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto", auto_checkpoint_before_match = false });

            var change = new
            {
                operation = "week_style", week_date = "2026-12-07", style = "General",
                title = "Week style fixture", rationale = "v2.1.35 regression fixture",
                request_id = "fixture-week-style-001"
            };
            var receipt = await client.ToolAsync("propose_training_change", change);
            Assert.True(receipt.GetProperty("ok").GetBoolean(), receipt.GetRawText());
            Assert.Equal("Processing", Status(receipt));
            Assert.Equal("check_proposal", receipt.GetProperty("nextAction").GetString());
            var id = receipt.GetProperty("proposalId").GetString();
            Assert.False(string.IsNullOrWhiteSpace(id));

            // Release the fake game write gate and verify check_proposal settles cleanly to Applied.
            game.ReleaseTacticWrite.TrySetResult();
            var settled = await client.ToolAsync("check_proposal", new { proposal_id = id, timeout_seconds = 10 });
            Assert.True(settled.GetProperty("ok").GetBoolean(), settled.GetRawText());
            Assert.Equal("Applied", Status(settled));
            Assert.Equal(id, settled.GetProperty("proposalId").GetString());
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task SlowSetPieceReturnsAnEarlyReceiptAndDoesNotBlockIdempotentReporting()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-corner-");
        var port = UnusedPort();
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http, timeoutSeconds: 10);
            await client.InitializeAsync();
            await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto", auto_checkpoint_before_match = false });
            var branch = (await client.ToolAsync("get_status", new { })).GetProperty("saveBranchKey").GetString();
            var receipt = await client.ToolAsync("propose_set_pieces_and_roles", new
            {
                section = "takers", operation = "move", side = "right", kind = "corner",
                from_order = 1, to_order = 1, title = "Corner", rationale = "Slow native call",
                request_id = "fixture-corner-001"
            });
            Assert.Equal("Processing", Status(receipt));
            var ticket = new { category = "bug", title = "Slow takers", description = "One receipt",
                expected_save_branch = branch, issue_key = "fixture-corner-001" };
            Assert.Equal("Rejected", Status(await client.ToolAsync("report_issue", ticket with { expected_save_branch = "other" })));
            var report = await client.ToolAsync("report_issue", ticket);
            Assert.True(report.GetProperty("ok").GetBoolean(), report.GetRawText());
            var repeated = await client.ToolAsync("report_issue", ticket);
            Assert.True(repeated.GetProperty("reused").GetBoolean());
            Assert.Equal(report.GetProperty("issueId").GetString(), repeated.GetProperty("issueId").GetString());
            Assert.Single(File.ReadLines(Path.Combine(directory.FullName, "issues", "INDEX.jsonl")));
            game.ReleaseTacticWrite.TrySetResult();
            var settled = await client.ToolAsync("check_proposal", new { request_id = "fixture-corner-001", timeout_seconds = 5 });
            Assert.Equal("Applied", Status(settled));
            Assert.Equal(1, game.Submissions);
        }
        finally { game.ReleaseTacticWrite.TrySetResult(); directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task KickoffHandoverObservesWithoutWritingWhenSaveBindingIsMissing()
    {
        var game = new FakeGame();
        game.DropSaveBinding();
        var handover = await GameToolCatalog.ExecuteAsync(game, "control_match_flow",
            JsonSerializer.SerializeToElement(new { action = "kick_off" }), CancellationToken.None);
        var data = handover.Data!.Value;
        Assert.Equal("MatchHandover", data.GetProperty("reason").GetString());
        Assert.False(data.GetProperty("submitted").GetBoolean());
        Assert.Null(game.LastKickoffPause);
        Assert.False(MatchKickoffRules.PlayStarted(new() { IsDuringMatch = true, Phase = "KickOffReady" }));
        Assert.True(MatchKickoffRules.PlayStarted(new() { IsDuringMatch = true, Phase = "FirstHalf" }));
        Assert.True(InboxMessageReadRules.ShouldClickInboxRow(false, false, 8, false));
        Assert.False(InboxMessageReadRules.ShouldClickInboxRow(false, false, 8, true));
    }

    [Theory]
    [InlineData("Match", false, "KickoffTransition")]
    [InlineData("Match", true, "KickoffTransition")]
    [InlineData("TunnelInterview", true, "TunnelInterview")]
    [InlineData("TeamTalk", true, "PreMatchTeamTalk")]
    [InlineData("StepOntoThePitch", true, "StepOntoThePitch")]
    [InlineData("WarmUp", true, "KickOffReady")]
    public void OpeningPeriodNeverImpliesFirstHalf(string state, bool kickoff, string expected)
    {
        var phase = MatchKickoffRules.OpeningPhase(state, kickoff, true);
        Assert.Equal(expected, phase);
        Assert.False(MatchKickoffRules.PlayStarted(new() { IsDuringMatch = true, Phase = phase }));
    }

    [Fact]
    public void PlayerChatBindsTheConfirmationToTheAmountAndDoesNotClaimACompletedReply()
    {
        var before = new ConversationSnapshot { IsActive = true, Options = [new() { Text = "这是我的提案" }] };
        var cash = before with { Note = ConversationOptionRules.CashPanelNote,
            Options = [ConversationOptionRules.CashConfirmation("€6700万", "这是我的提案", true)] };
        var changed = cash with { Options = [ConversationOptionRules.CashConfirmation("€6800万", "这是我的提案", true)] };
        Assert.True(cash.Options.Single().IsEnabled);
        Assert.NotEqual(before.ConversationKey, cash.ConversationKey);
        Assert.NotEqual(changed.ConversationKey, cash.ConversationKey);
        Assert.False(ConversationOptionRules.CashConfirmation(null, "未读到金额", true).IsEnabled);
        Assert.False(ConversationOptionRules.CashConfirmation("工资 €35万/周", "其他面板", true).IsEnabled);
        Assert.Equal(VerificationStatus.PendingInGame, ConversationOptionRules.EvaluateResponse("reply", before, cash, null).Status);
        Assert.Equal(VerificationStatus.Applied, ConversationOptionRules.EvaluateResponse("reply", cash, before, null).Status);
    }

    [Theory]
    [InlineData("available_youth")]
    [InlineData("available_reserves")]
    public async Task SquadAvailabilityInspectionsStayFreshWhileWritesRequireConsentAndRespectFaults(string operation)
    {
        const string tool = "move_player_squad";
        const string path = "阵容>可入选19岁以下...>下场U19比赛可用>45分钟";
        var directory = Directory.CreateTempSubdirectory("fm27-availability-");
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                var inspect = new { operation, player_id = 7, request_id = "q01" };
                var write = new { operation, player_id = 7, availability_path = path, request_id = "q01" };
                async Task Inspect(int expected)
                {
                    var result = await client.ToolAsync(tool, inspect);
                    Assert.Equal("Applied", Status(result));
                    Assert.False(result.GetProperty("submitted").GetBoolean());
                    Assert.False(result.TryGetProperty("requestId", out _));
                    Assert.Equal(expected, game.AvailabilityReads);
                }

                await Inspect(1);
                await Inspect(2);
                Assert.Equal("NotFound", Status(await client.ToolAsync("check_proposal", new { request_id = "q01" })));
                var denied = await client.ToolAsync(tool, write);
                Assert.Equal("Rejected", Status(denied));
                Assert.Contains("Assisted mode", denied.GetProperty("error").GetString());
                Assert.Equal("Rejected", Status(await client.ToolAsync(tool, inspect with { operation = "move_youth" })));
                Assert.Equal(0, game.Submissions);

                var scope = new string('a', 32);
                await client.ToolAsync("set_autonomy_policy", new { policy = "supervised", request_scope = scope });
                var receipt = await client.ToolAsync(tool, write);
                Assert.True(receipt.GetProperty("submitted").GetBoolean());
                Assert.Equal(scope + ".q01", receipt.GetProperty("requestId").GetString());
                await Inspect(3);
                Assert.Equal(scope + ".q01", (await client.ToolAsync(tool, write)).GetProperty("requestId").GetString());
                Assert.Equal(1, game.Submissions);

                var branch = (await client.ToolAsync("get_status", new { })).GetProperty("saveBranchKey").GetString()!;
                var issues = Directory.CreateDirectory(Path.Combine(directory.FullName, "issues")).FullName;
                File.WriteAllText(Path.Combine(issues, "STATUS.json"), JsonSerializer.Serialize(new { pauseOnFault = new[] { branch } }));
                var ticket = await client.ToolAsync("report_issue", new { category = "bug", title = "Fixture", description = "Stop" });
                Assert.True(ticket.GetProperty("gameplayPaused").GetBoolean());
                await Inspect(4);
                var blocked = await client.ToolAsync(tool, write with { request_id = "q02" });
                Assert.Equal("IssuePause", blocked.GetProperty("reason").GetString());
                Assert.False(blocked.GetProperty("submitted").GetBoolean());
                Assert.Equal(1, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task MalformedAvailabilityArgumentsNeverReachTheGameAsInspections()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-availability-invalid-");
        var game = new FakeGame();
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                foreach (var json in new[]
                {
                    """{"operation":"AVAILABLE_YOUTH","player_id":7}""",
                    """{"operation":"available_reserves","player_id":7,"Availability_Path":"Team>45"}""",
                    """{"operation":"available_youth","player_id":7,"availability_path":null}""",
                    """{"operation":"available_youth","player_id":7,"availability_path":"  "}""",
                    """{"operation":"available_youth","player_id":7,"availability_path":"","availability_path":"Team>45"}""",
                    """{"operation":"available_reserves","operation":"move_reserves","player_id":7}"""
                })
                {
                    var args = JsonSerializer.Deserialize<JsonElement>(json);
                    Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("move_player_squad", args));
                    var result = await client.ToolAsync("move_player_squad", args);
                    Assert.Equal("Rejected", Status(result));
                }
                Assert.Equal(0, game.AvailabilityReads);
                Assert.Equal(0, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task RequestScopesPreserveRetriesAndFaultStopsNewActionsAcrossConnections()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-scoped-");
        var port = UnusedPort();
        var game = new FakeGame();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http);
            await client.InitializeAsync();
            var branch = (await client.ToolAsync("get_status", new { })).GetProperty("saveBranchKey").GetString()!;
            var issues = Directory.CreateDirectory(Path.Combine(directory.FullName, "issues")).FullName;
            var path = Path.Combine(issues, "STATUS.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new { pauseOnFault = new[] { branch } }));
            var policy = new { policy = "full_auto", auto_checkpoint_before_match = false, request_scope = new string('a', 32) };
            await client.ToolAsync("set_autonomy_policy", policy);
            var one = new { action = "kick_off", pause_on_start = true, request_id = "conv-1" };
            var old = await client.ToolAsync("control_match_flow", one);
            Assert.Equal(policy.request_scope + ".conv-1", old.GetProperty("requestId").GetString());
            var two = one with { pause_on_start = false };
            var conflict = await client.ToolAsync("control_match_flow", two);
            Assert.Equal("RequestIdConflict", conflict.GetProperty("reason").GetString());
            Assert.False(conflict.GetProperty("submitted").GetBoolean());
            await client.ToolAsync("set_autonomy_policy", policy with { request_scope = new string('b', 32) });
            var next = await client.ToolAsync("control_match_flow", two);
            Assert.Equal("False", game.LastKickoffPause);
            var lookup = await client.ToolAsync("check_proposal", new { request_id = "conv-1" });
            Assert.Equal(next.GetProperty("requestId").GetString(), lookup.GetProperty("requestId").GetString());
            var replay = await client.ToolAsync("control_match_flow", one with { request_id = policy.request_scope + ".conv-1" });
            Assert.Equal(old.GetProperty("requestId").GetString(), replay.GetProperty("requestId").GetString());
            var submissions = game.Submissions;
            var foreign = one with { request_id = policy.request_scope + ".not-reserved" };
            var refused = await client.ToolAsync("control_match_flow", foreign);
            RecoveryRead(refused, "Rejected", "verify_scope", "get_status");
            Assert.Equal("RequestScopeMismatch", refused.GetProperty("reason").GetString());
            Assert.False(refused.GetProperty("submitted").GetBoolean());
            Assert.Equal("NotFound", Status(await client.ToolAsync("check_proposal", new { foreign.request_id })));
            Assert.Equal(submissions, game.Submissions);
            Assert.Equal("False", game.LastKickoffPause);
            var report = new { category = "bug", title = "Fixture", description = "Stop", issue_key = "fixture" };
            var feature = await client.ToolAsync("report_issue", report with { category = "feature_request", issue_key = "feature" });
            Assert.False(feature.GetProperty("gameplayPaused").GetBoolean());
            var ticket = await client.ToolAsync("report_issue", report);
            Assert.True(ticket.GetProperty("gameplayPaused").GetBoolean());
            var id = ticket.GetProperty("issueId").GetString();
            var writer = new JsonRpcClient(http);
            await writer.InitializeAsync();
            await writer.ToolAsync("set_autonomy_policy", policy with { request_scope = new string('c', 32) });
            var blocked = await writer.ToolAsync("control_match_flow", one);
            Assert.Equal("IssuePause", blocked.GetProperty("reason").GetString());
            Assert.Equal(id, blocked.GetProperty("issueId").GetString());
            Assert.Equal("False", game.LastKickoffPause);
            Assert.Equal("Applied", Status(await writer.ToolAsync("check_proposal", new { request_id = policy.request_scope + ".conv-1" })));
            File.WriteAllText(path, JsonSerializer.Serialize(new { pauseOnFault = new[] { branch }, resolved = new[] { id },
                archived = new[] { feature.GetProperty("issueId").GetString() } }));
            Assert.False((await client.ToolAsync("report_issue", report)).GetProperty("active").GetBoolean());
            var active = await writer.ToolAsync("get_diagnostics_bundle", new { include_issues = true });
            Assert.Empty(active.GetProperty("recentIssues").EnumerateArray());
            Assert.Equal(2, File.ReadLines(Path.Combine(issues, "INDEX.jsonl")).Count());
            await writer.ToolAsync("control_match_flow", one);
            Assert.Equal("True", game.LastKickoffPause);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static (FakeGame Game, ActiveDialogSnapshot Dialog) RegistrationFixture()
    {
        var dialog = new ActiveDialogSnapshot
        {
            IsOpen = true, Title = "请确定", Body = "提交这个阵容名单吗?",
            PrimaryLabel = "确定", CancelLabel = "取消", Buttons = ["确定", "取消"]
        };
        var first = new RegistrationPlayerEntry { PlayerId = 42, Name = "Tom", IsRegistered = true };
        var second = new RegistrationPlayerEntry { PlayerId = 37, Name = "Leo", IsRegistered = true };
        var other = new RegistrationPlayerEntry { PlayerId = 28, Name = "Sam" };
        var draft = new SquadRegistrationSnapshot
        {
            IsPageOpen = true, CompetitionName = "League", CanConfirm = true, IsWindowOpen = true,
            HasMadeChanges = true, HasUnconfirmedChanges = true, RegisteredPlayersCount = 2,
            Players = [first, second, other]
        };
        var game = new FakeGame
        {
            Registration = draft,
            WriteResult = new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.Unverified,
                Evidence = ActionReceiptEvidence.Registration("confirm", draft, draft, true, dialog.DialogKey, false)
            },
            ReadbackResult = new GameActionApplyResult
            {
                ReadbackUnsupported = true, ObservedStatus = VerificationStatus.Unverified
            }
        };
        game.LeaveMatch();
        return (game, dialog);
    }

    [Fact]
    public async Task PendingRegistrationBlocksNewWritesAcrossSessionsUntilTheExactListIsClean()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-registration-");
        var port = UnusedPort();
        var (game, dialog) = RegistrationFixture();
        var draft = game.Registration;
        var first = draft.Players[0];
        var second = draft.Players[1];
        var other = draft.Players[2];
        var clean = draft with { HasMadeChanges = false, HasUnconfirmedChanges = false, Players = [other, second, first] };
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var client = new JsonRpcClient(http);
            await client.InitializeAsync();
            var branch = (await client.ToolAsync("get_status", new { })).GetProperty("saveBranchKey").GetString()!;
            var policy = new { policy = "full_auto", request_scope = new string('a', 32) };
            await client.ToolAsync("set_autonomy_policy", policy);
            const string registration = "propose_registration_and_numbers";
            var confirm = new { section = "registration", operation = "confirm", expected_competition = "League",
                title = "Submit", rationale = "Deadline", request_id = "reg" };
            var pending = await client.ToolAsync(registration, confirm);
            if (Status(pending) == "Processing")
                pending = await client.ToolAsync("check_proposal", new { request_id = "reg", timeout_seconds = 10 });
            Assert.Equal("Unverified", Status(pending));
            Assert.True(Assert.Single(pending.GetProperty("steps").EnumerateArray()).GetProperty("submittedToGame").GetBoolean());
            Assert.Equal(1, game.Submissions);

            var writer = new JsonRpcClient(http);
            await writer.InitializeAsync();
            var scope = new string('b', 32);
            await writer.ToolAsync("set_autonomy_policy", policy with { request_scope = scope });
            game.WriteResult = new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.Applied, ReadbackAfter = "Closed",
                FlowState = await game.QueryGameFlowStateAsync()
            };

            async Task Blocked(string tool, object args, string source = "execution")
            {
                var sent = game.Submissions;
                var result = await writer.ToolAsync(tool, args);
                Assert.Equal(sent, game.Submissions);
                Assert.Equal("Rejected", Status(result));
                Assert.Equal("RegistrationReview", result.GetProperty("reason").GetString());
                Assert.Equal(pending.GetProperty("proposalId").GetString(), result.GetProperty("blockingProposalId").GetString());
                Assert.False(result.GetProperty("submitted").GetBoolean());
                Assert.Equal(scope + "." + JsonSerializer.SerializeToElement(args).GetProperty("request_id").GetString(),
                    result.GetProperty("requestId").GetString());
                Assert.Equal(branch, result.GetProperty("requestSaveBranchKey").GetString());
                Assert.Equal(tool, result.GetProperty("requestTool").GetString());
                Assert.Equal(source, result.GetProperty("receiptSource").GetString());
            }

            async Task Read(SquadRegistrationSnapshot page, bool navigate = true)
            {
                game.Registration = page;
                var result = await writer.ToolAsync("get_registration_and_numbers",
                    new { section = "registration", allow_navigation = navigate });
                Assert.True(result.GetProperty("ok").GetBoolean());
                Assert.Equal(page.Players.Count, result.GetProperty("data").GetProperty("players").GetArrayLength());
            }

            var advance = new { mode = "step", request_id = "day" };
            await Blocked("advance_game", advance);
            await Blocked(registration, confirm with { request_id = "resubmit" });
            await Blocked(registration, new { section = "registration", operation = "register", player_ids = "28",
                expected_competition = "League", title = "Add", rationale = "New player", request_id = "edit" });
            await Read(clean); // A snapshot before closing the original dialog must not unlock anything.
            var answer = new { action = "primary", expected_dialog_key = dialog.DialogKey, expected_title = dialog.Title, request_id = "answer" };
            await Blocked("respond_dialog", answer with { request_id = "absent" });
            game.Dialog = dialog;
            await Blocked("respond_dialog", answer with { expected_dialog_key = "different", request_id = "wrong" });
            await Blocked("respond_dialog", answer with { expected_title = "Other", request_id = "title" });
            await Blocked("respond_dialog", answer with { action = "cancel", request_id = "cancel" });
            var answered = await writer.ToolAsync("respond_dialog", answer);
            Assert.Equal("Applied", Status(answered));
            Assert.Equal(2, game.Submissions);
            await Blocked("respond_dialog", answer with { request_id = "again" });
            game.Dialog = null;
            await Blocked("respond_inbox_message", new { message_id = "51", action_id = "确定选择",
                expected_subject = "转会截止日已过", request_id = "mail" });

            var saved = await writer.ToolAsync("manage_save_game", new { operation = "save", request_id = "save" });
            Assert.Equal("Applied", Status(saved));
            Assert.Equal(3, game.Submissions);
            var issue = await writer.ToolAsync("report_issue", new { category = "bug", title = "Registration", description = "Review" });
            Assert.True(issue.GetProperty("ok").GetBoolean());
            await Blocked("manage_save_game", new { operation = "save_as", save_name = "other.fm", request_id = "fork" });
            game.ChangeSaveName("other.fm");
            await Read(clean);
            game.ChangeSaveName("fixture.fm");
            await Blocked("advance_game", advance with { request_id = "wrong-branch" });
            game.ChangeDate("2026-12-02");
            await Read(clean);
            game.ChangeDate("2026-12-01");
            await Blocked("advance_game", advance with { request_id = "wrong-day" });
            await Read(clean, navigate: false);
            await Blocked("advance_game", advance with { request_id = "passive" });
            var invalid = new[]
            {
                draft, clean with { HasMadeChanges = true }, clean with { HasMadeChanges = null },
                clean with { HasUnconfirmedChanges = true }, clean with { CompetitionName = "Cup" },
                clean with { IsPageOpen = false }, clean with { RegisteredPlayersCount = 1 },
                clean with { RegisteredPlayersCount = null },
                clean with { Players = [first, second] }, clean with { Players = [first, second, second] },
                clean with { Players = [first, second, other with { PlayerId = 999 }] },
                clean with { Players = [first, second with { IsRegistered = false }, other with { IsRegistered = true }] }
            };
            for (var i = 0; i < invalid.Length; i++)
            {
                await Read(invalid[i]);
                await Blocked("advance_game", advance with { request_id = $"invalid-{i}" });
            }

            await Read(clean);
            await Blocked("advance_game", advance, "cached");
            var old = await client.ToolAsync("check_proposal", new { request_id = "reg" });
            Assert.Equal("Unverified", Status(old));
            var resumed = await client.ToolAsync("advance_game", advance with { request_id = "fresh" });
            Assert.Equal("Applied", Status(resumed));
            Assert.Equal(4, game.Submissions);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task PendingRegistrationStopsQueuedApprovalAndOnlyABlockingFaultTakesOver()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-registration-queue-");
        var (game, _) = RegistrationFixture();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        game.RegistrationBarrier = release.Task;
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                var branch = (await client.ToolAsync("get_status", new { })).GetProperty("saveBranchKey").GetString()!;
                var issues = Directory.CreateDirectory(Path.Combine(directory.FullName, "issues"));
                var path = Path.Combine(issues.FullName, "STATUS.json");
                File.WriteAllText(path, JsonSerializer.Serialize(new { pauseOnFault = new[] { branch } }));
                await client.ToolAsync("set_autonomy_policy", new { policy = "supervised" });
                var registration = await client.ToolAsync("propose_registration_and_numbers", new
                {
                    section = "registration", operation = "confirm", expected_competition = "League",
                    title = "Submit", rationale = "Deadline", request_id = "reg"
                });
                var other = await client.ToolAsync("propose_tactic_change", new
                {
                    operation = "set_team_instruction", instruction_id = 9, option_id = 1,
                    title = "Tactic", rationale = "Fixture", request_id = "tactic"
                });
                var id = registration.GetProperty("proposalId").GetString();
                var next = other.GetProperty("proposalId").GetString();
                var started = await client.ToolAsync("confirm_proposal", new { proposal_id = id, preview_version = 1 });
                Assert.Equal("Processing", Status(started));
                var queued = await client.ToolAsync("confirm_proposal",
                    new { proposal_id = next, preview_version = 1, queue_if_busy = true });
                Assert.Equal("Queued", Status(queued));
                release.SetResult();
                var result = await client.ToolAsync("check_proposal", new { proposal_id = next, timeout_seconds = 10 });
                Assert.Equal("Rejected", Status(result));
                Assert.Equal("RegistrationReview", result.GetProperty("reason").GetString());
                Assert.Equal(id, result.GetProperty("blockingProposalId").GetString());
                Assert.Equal("tactic", result.GetProperty("requestId").GetString());
                Assert.Equal(branch, result.GetProperty("requestSaveBranchKey").GetString());
                Assert.False(result.GetProperty("submitted").GetBoolean());

                var report = new { category = "feature_request", title = "Review", description = "Inspect list", issue_key = "feature" };
                var feature = await client.ToolAsync("report_issue", report);
                Assert.False(feature.GetProperty("gameplayPaused").GetBoolean());
                var review = await client.ToolAsync("advance_game", new { request_id = "day" });
                Assert.Equal("RegistrationReview", review.GetProperty("reason").GetString());
                var bug = await client.ToolAsync("report_issue", report with { category = "bug", issue_key = "registration" });
                Assert.True(bug.GetProperty("gameplayPaused").GetBoolean());
                var paused = await client.ToolAsync("advance_game", new { request_id = "paused" });
                Assert.Equal("IssuePause", paused.GetProperty("reason").GetString());
                Assert.Equal(bug.GetProperty("issueId").GetString(), paused.GetProperty("issueId").GetString());
                Assert.Equal(1, game.Submissions);
            });
        }
        finally
        {
            release.TrySetResult();
            directory.Delete(recursive: true);
        }
    }

    private sealed class CompanionFixture : IDisposable
    {
        private readonly GamePipeServer _server;
        private readonly string _directory;
        private readonly int _port;
        public Process Companion { get; }

        public CompanionFixture(Process owner, FakeGame game, string directory, int port)
        {
            _directory = directory;
            _port = port;
            var pipeName = $"fm27-ai-{owner.Id}-{Guid.NewGuid():N}";
            _server = new GamePipeServer(pipeName, game);
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Fm27AiAssistant.slnx"))) folder = folder.Parent;
            Assert.NotNull(folder);
            var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
            var assembly = Path.Combine(folder.FullName, "src", "Fm27AiAssistant.Mcp", "bin", configuration, "net10.0", "Fm27AiAssistant.Mcp.dll");
            Assert.True(File.Exists(assembly), assembly);

            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { assembly, pipeName, owner.Id.ToString(CultureInfo.InvariantCulture),
                         owner.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture) })
                start.ArgumentList.Add(argument);
            start.Environment["FM27_MCP_DATA_DIRECTORY"] = directory;
            start.Environment["FM27_MCP_PORT"] = port.ToString(CultureInfo.InvariantCulture);
            Companion = Process.Start(start)!;
        }

        public async Task WaitForStartupAsync()
        {
            var until = Stopwatch.StartNew();
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
            while (!Companion.HasExited && until.Elapsed < TimeSpan.FromSeconds(12))
            {
                try
                {
                    using var response = await client.GetAsync($"http://127.0.0.1:{_port}/mcp");
                    return;
                }
                catch (HttpRequestException) { }
                await Task.Delay(75);
            }
            var log = Path.Combine(_directory, "mcp.log");
            throw new InvalidOperationException(File.Exists(log) ? File.ReadAllText(log) : "MCP did not bind its loopback endpoint.");
        }

        public async Task StopBridgeAsync()
        {
            _server.Dispose();
            await Companion.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            await _server.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        }

        public void Dispose()
        {
            _server.Dispose();
            if (!Companion.WaitForExit(3_000))
            {
                Companion.Kill();
                Companion.WaitForExit(3_000);
            }
            Companion.Dispose();
        }
    }

    private sealed class JsonRpcClient(HttpClient http, int timeoutSeconds = 7)
    {
        private int _sequence;
        private string? _sessionId;
        public string? LastProgressToken { get; private set; }
        public string SessionId => _sessionId ?? throw new InvalidOperationException("No fixture MCP session.");

        public async Task InitializeAsync()
        {
            var info = await CallAsync("initialize", new { protocolVersion = "2025-11-25", capabilities = new { },
                clientInfo = new { name = "FM27 offline fixture", version = "1" } });
            Assert.Equal("2025-11-25", info.GetProperty("protocolVersion").GetString());
            using var initialization = Request(new { jsonrpc = "2.0", method = "notifications/initialized" });
            using var accepted = await http.SendAsync(initialization);
            accepted.EnsureSuccessStatusCode();
        }

        public async Task<JsonElement> ToolAsync(string name, object args) =>
            (await CallAsync("tools/call", new { name, arguments = args })).GetProperty("structuredContent");

        public async Task<JsonElement> CallAsync(string method, object args)
        {
            var requestId = Interlocked.Increment(ref _sequence);
            using var request = Request(new { jsonrpc = "2.0", id = requestId, method, @params = args });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.Headers.TryGetValues("Mcp-Session-Id", out var sessions)) _sessionId = sessions.Single();
            if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
            {
                using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
                while (await reader.ReadLineAsync(timeout.Token) is { } line)
                {
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    using var message = JsonDocument.Parse(line[5..]);
                    if (message.RootElement.TryGetProperty("method", out var kind) && kind.GetString() == "notifications/progress")
                        LastProgressToken = message.RootElement.GetProperty("params").GetProperty("progressToken").GetString();
                    if (message.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.GetInt32() == requestId)
                        return message.RootElement.GetProperty("result").Clone();
                }
                throw new InvalidOperationException($"MCP did not respond to {method}.");
            }
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            return json.RootElement.GetProperty("result").Clone();
        }

        private HttpRequestMessage Request(object body)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "mcp")
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Accept", "application/json, text/event-stream");
            request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
            if (_sessionId is not null) request.Headers.Add("Mcp-Session-Id", _sessionId);
            return request;
        }
    }

    private sealed class FakeGame : IGameGateway
    {
        public IgePanelStateSnapshot StaffPage { get; set; } = new()
        {
            IsIgeAvailable = true, TargetType = "staff", Note = "FM27 did not open the requested IGE target."
        };

        public Task<IgePanelStateSnapshot> QueryIgePanelStateAsync(string? requestJson, CancellationToken cancellationToken = default)
            => Task.FromResult(StaffPage);

        public static readonly byte[] ScreenshotPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR9sAAAAASUVORK5CYII=");
        public bool IncompleteScreenshot { get; set; }
        public string? LastScreenshotPath { get; private set; }
        public int CompetitionTableReads { get; private set; }
        public int AvailabilityReads { get; private set; }
        public IGameGateway ForPassiveReads() => this;
        public ActionStep? StaffOffer { get; private set; }
        public Task<ContractNegotiationSnapshot> QueryContractNegotiationAsync(string? query, CancellationToken ct = default) =>
            Task.FromResult(new ContractNegotiationSnapshot { IsActive = true, Stage = "Terms",
                StaffName = "Ann", StaffId = 7, StaffRole = "Coach", AvailableActions = ["Suggest Terms"] });
        public Task<List<CompetitionTable>> QueryCompetitionTablesAsync(CancellationToken cancellationToken = default)
        {
            CompetitionTableReads++;
            var rows = Enumerable.Range(1, 36).Select(i => new LeagueTableRow(
                i, i == 5 ? "Fixture FC" : $"Club {i}", 1, 1, 0, 1, 0, 1, 1, 0)).ToList();
            return Task.FromResult(new List<CompetitionTable> { new("欧冠联赛", rows) });
        }

        public int ScreenshotCaptures { get; private set; }
        public TaskCompletionSource ReleaseTacticWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void DropSaveBinding() => _snapshot = _snapshot with { Save = new() };
        public void SetTrainingPlayer(int id) => _snapshot = _snapshot with
        {
            Squad = [new PlayerSnapshot { PlayerId = id, Name = "Test Player" }],
            Training = new() { IndividualPlans = [new IndividualTrainingRecord { PlayerId = id, PlayerName = "Test Player", AdditionalFocus = "Speed" }] }
        };
        public void LeaveMatch() => _snapshot = _snapshot with { Match = new(), Tactic = new() { InPossessionFormation = "4-3-3" } };

        public async Task<ScreenshotResultSnapshot> CaptureScreenshotAsync(string filePath, CancellationToken cancellationToken = default)
        {
            LastScreenshotPath = filePath;
            ScreenshotCaptures++;
            var bytes = IncompleteScreenshot ? ScreenshotPng[..^12] : ScreenshotPng;
            await File.WriteAllBytesAsync(filePath, bytes, cancellationToken);
            return new ScreenshotResultSnapshot { Captured = true, FilePath = filePath, SizeBytes = bytes.Length, Width = 1, Height = 1 };
        }

        private GameSnapshot _snapshot = new()
        {
            Save = new() { ClubId = "1", ClubName = "Fixture FC", SaveFileName = "fixture.fm", GameVersion = "27.1.1" },
            CurrentDate = "2026-12-01",
            Match = new()
            {
                MatchId = "fixture-match", IsDuringMatch = true, Period = "FirstHalf", Minute = 31,
                UsedSubstituteIds = [2000015300],
                AvailableTeamTweaks = [new MatchTweakOption { TweakId = "EaseOffPressing", DisplayName = "Ease Off Pressing" }]
            }
        };
        private bool _simulatePlayback;
        public int ResumeAttempts { get; private set; }
        public bool ShowTacticsPanel { get; set; }
        public void StartLiveSubstitution(bool paused = false)
        {
            _simulatePlayback = true;
            _snapshot = _snapshot with
            {
                Match = _snapshot.Match with
                {
                    IsPaused = paused, IsPlaying = !paused, HasLiveLineupReadback = true, SubsRemaining = 3,
                    KickoffLineup = [new PlayerSnapshot { PlayerId = 1, Name = "Off", SelectionSlotIndex = 3 }],
                    Bench = [new PlayerSnapshot { PlayerId = 2, Name = "On" }]
                }
            };
        }
        public GameActionApplyResult? WriteResult { get; set; }
        public GameActionApplyResult? ReadbackResult { get; set; }
        public int Readbacks { get; private set; }
        private int _submissions;
        private long _eventSeq;
        private readonly List<LiveMatchEventRecord> _events = new();
        private readonly object _eventGate = new();
        private TaskCompletionSource<bool>? _eventSignal;
        public int Submissions => Volatile.Read(ref _submissions);

        public string? LastKickoffPause { get; private set; }

        public ScreenSnapshotRequest? LastScreenRequest { get; private set; }
        public Task<ScreenSnapshot> QueryScreenSnapshotAsync(ScreenSnapshotRequest request, CancellationToken ct = default)
        {
            LastScreenRequest = request;
            var cell = new ScreenItem("text", "Fixture player", null, new(0, 0, 100, 20), null, null, 1, 7, "name", "球员");
            return Task.FromResult(new ScreenSnapshot("Squad", "screen", 1920, 1080, [cell], 1, null, false));
        }

        public Task<MatchDayFlowSnapshot> QueryMatchDayFlowAsync(CancellationToken ct = default) =>
            Task.FromResult(new MatchDayFlowSnapshot
            {
                IsDuringMatch = true, IsMatchDay = true, Phase = "FirstHalf",
                Readiness = LastKickoffPause == "True" ? "ReadyPaused" : "Playing",
                IsPaused = _simulatePlayback ? _snapshot.Match.IsPaused : LastKickoffPause == "True", Minute = 1,
                IsPanelOpen = ShowTacticsPanel, AvailableFlowActions = _snapshot.Match.IsPaused ? ["resume"] : ["pause"]
            });

        public void ChangeDate(string date) => _snapshot = _snapshot with { CurrentDate = date };

        public void ChangeSaveName(string name) => _snapshot = _snapshot with { Save = _snapshot.Save with { SaveFileName = name } };

        public Task? RegistrationBarrier { get; set; }
        public SquadRegistrationSnapshot Registration { get; set; } = new();
        public Task<SquadRegistrationSnapshot> QuerySquadRegistrationAsync(CancellationToken ct = default) =>
            Task.FromResult(Registration);

        public ActiveDialogSnapshot? Dialog { get; set; }
        public Task<GameFlowStateSnapshot> QueryGameFlowStateAsync(CancellationToken ct = default) =>
            Task.FromResult(new GameFlowStateSnapshot
            {
                IsLoaded = true, CurrentDate = _snapshot.CurrentDate, SaveBranchKey = _snapshot.Save.SaveBranchKey, ActiveDialog = Dialog
            });

        public void ChangeScore(int score) => _snapshot = _snapshot with { Match = _snapshot.Match with { HomeScore = score } };

        public LiveMatchEventRecord EmitMatchEvent(string kind, int minute, string summary)
        {
            LiveMatchEventRecord ev;
            TaskCompletionSource<bool>? signal;
            lock (_eventGate)
            {
                ev = new LiveMatchEventRecord
                {
                    Seq = ++_eventSeq,
                    MatchId = _snapshot.Match.MatchId,
                    Minute = minute,
                    Period = _snapshot.Match.Period,
                    Kind = kind,
                    Severity = kind is MatchEventWatchKinds.Goal or MatchEventWatchKinds.RedCard ? "critical" : "warning",
                    Score = $"{_snapshot.Match.HomeScore}-{_snapshot.Match.AwayScore}",
                    Summary = summary
                };
                _events.Add(ev);
                signal = _eventSignal;
                _eventSignal = null;
            }
            signal?.TrySetResult(true);
            return ev;
        }

        public async Task<WaitForMatchEventResult> WaitForMatchEventAsync(WaitForMatchEventRequest request, CancellationToken cancellationToken = default)
        {
            var watchSet = MatchEventWatchKinds.ResolveWatchSet(request.WatchEvents);
            var sw = Stopwatch.StartNew();
            var timeout = TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 1, 45));
            while (true)
            {
                List<LiveMatchEventRecord> matched;
                long cursor;
                TaskCompletionSource<bool> waiter;
                lock (_eventGate)
                {
                    matched = _events.Where(e => e.Seq > request.SinceSeq && watchSet.Contains(e.Kind)).ToList();
                    cursor = _eventSeq;
                    if (matched.Count > 0)
                    {
                        var paused = request.AutoPauseOnEvent;
                        if (paused) _snapshot = _snapshot with { Match = _snapshot.Match with { IsPaused = true, IsPlaying = false } };
                        return new WaitForMatchEventResult
                        {
                            Ok = true,
                            Triggered = true,
                            Reason = "event",
                            CursorSeq = cursor,
                            PausedByTrigger = paused,
                            ResumedBeforeWait = request.ResumeFirst,
                            IsDuringMatch = _snapshot.Match.IsDuringMatch,
                            IsPaused = _snapshot.Match.IsPaused,
                            MatchId = _snapshot.Match.MatchId,
                            Period = _snapshot.Match.Period,
                            Minute = matched[^1].Minute,
                            Score = matched[^1].Score,
                            Events = matched,
                            LiveMatch = request.IncludeLiveState ? _snapshot.Match : null
                        };
                    }
                    waiter = _eventSignal ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                var remaining = timeout - sw.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    return new WaitForMatchEventResult
                    {
                        Ok = true,
                        Triggered = false,
                        Reason = "timeout",
                        LiveMatch = request.IncludeLiveState ? _snapshot.Match : null,
                        CursorSeq = cursor,
                        IsDuringMatch = _snapshot.Match.IsDuringMatch,
                        IsPaused = _snapshot.Match.IsPaused,
                        MatchId = _snapshot.Match.MatchId,
                        Period = _snapshot.Match.Period,
                        Minute = _snapshot.Match.Minute
                    };
                }

                try { await waiter.Task.WaitAsync(remaining, cancellationToken); }
                catch (TimeoutException) { }
            }
        }

        public Task<MatchEventsQueryResult> QueryMatchEventsAsync(long sinceSeq, int limit, CancellationToken cancellationToken = default)
        {
            lock (_eventGate)
            {
                return Task.FromResult(new MatchEventsQueryResult
                {
                    Ok = true,
                    IsDuringMatch = _snapshot.Match.IsDuringMatch,
                    MatchId = _snapshot.Match.MatchId,
                    CursorSeq = _eventSeq,
                    Events = _events.Where(e => e.Seq > sinceSeq).TakeLast(Math.Clamp(limit, 1, 200)).ToList()
                });
            }
        }

        public void ActivateTweak() => _snapshot = _snapshot with
        {
            Match = _snapshot.Match with { ActiveTeamTweaks = ["EaseOffPressing"], PendingTeamTweaks = [] }
        };

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(_snapshot);

        public Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PlayerSnapshot?>(new() { PlayerId = 7, Name = "Test Player", CurrentAbility = 120, PotentialAbility = 140 });

        public Task<TacticDetailSnapshot?> QueryTacticDetailAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<TacticDetailSnapshot?>(new TacticDetailSnapshot
            {
                TeamInstructions =
                [
                    new InstructionSettingSnapshot
                    {
                        Id = 9, Name = "Line of Engagement", Value = "Standard", ValueId = 0,
                        Options = [new InstructionOptionSnapshot { Id = 0, Name = "Standard" }, new InstructionOptionSnapshot { Id = 1, Name = "Lower" }]
                    }
                ]
            });

        public Task<SetPieceOverviewSnapshot?> QuerySetPiecesAsync(string? kind, CancellationToken cancellationToken = default) =>
            Task.FromResult<SetPieceOverviewSnapshot?>(new SetPieceOverviewSnapshot
            {
                Routines =
                [
                    new SetPieceRoutineSnapshot
                    {
                        Kind = "corner", Delivery = "Inswinging", Aim = "Far post",
                        AimChoices = ["Far post"]
                    }
                ]
            });

        public Task<SetPieceTakersSnapshot?> QuerySetPieceTakersAsync(string? kind, CancellationToken cancellationToken = default) =>
            Task.FromResult<SetPieceTakersSnapshot?>(new SetPieceTakersSnapshot
            {
                ActiveKind = "corner",
                IsOpen = true,
                Sides = [new SetPieceTakerSideSnapshot { Side = "right", Takers = [new SetPieceTakerItemSnapshot { Order = 1, Name = "Midfielder", PlayerId = 10 }] }]
            });

        public Task<PenaltiesSnapshot?> QueryPenaltiesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<PenaltiesSnapshot?>(new PenaltiesSnapshot
            {
                IsOpen = true,
                Takers = [new PenaltyTakerSnapshot { Order = 1, Name = "Striker", PlayerId = 9 }],
                Rules = [new PenaltyRuleSnapshot { Key = "allow_two_goals", Label = "Allow two goals", Enabled = true }]
            });

        public Task<CaptainsSnapshot?> QueryCaptainsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<CaptainsSnapshot?>(new CaptainsSnapshot
            {
                CaptainName = "Skipper", CaptainId = 4, ViceCaptainName = "Deputy", ViceCaptainId = 5,
                IsPageOpen = true, CanChangeCaptain = true, CanChangeViceCaptain = true
            });

        public Task<TrainingWeekStylesSnapshot?> QueryTrainingWeekStylesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<TrainingWeekStylesSnapshot?>(new TrainingWeekStylesSnapshot
            {
                IsPageOpen = true,
                Weeks = [new TrainingWeekStyleItemSnapshot { WeekStartDate = "2026-12-07", CurrentStyle = "General", Editable = true }]
            });

        public Task<CoachAssignmentsSnapshot?> QueryCoachAssignmentsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<CoachAssignmentsSnapshot?>(new CoachAssignmentsSnapshot
            {
                IsPageOpen = true, CanAutoAssign = true, CanClearAll = true,
                Areas = [new CoachAreaSummarySnapshot { Key = "att_tact", RecordName = "AttackingTacticalCategory", Label = "Attacking Tactical", Workload = "Light", WorkloadCode = 1, LeadStars = 4.0 }],
                Coaches = [new CoachAssignmentRowSnapshot { Name = "Coach A", Role = "Coach", Areas = [new CoachAssignmentCellSnapshot { AreaKey = "att_tact", Assigned = true, Enabled = true, Stars = 4.0 }] }]
            });

        public Task<MentoringGroupsSnapshot?> QueryMentoringGroupsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<MentoringGroupsSnapshot?>(new MentoringGroupsSnapshot
            {
                IsPageOpen = true, CanAddGroup = true, CanAutoAssign = true,
                Groups = [new MentoringGroupSnapshot { Index = 0, Name = "Group 1", Members = [new MentoringMemberSnapshot { PlayerId = 4, Name = "Skipper", Personality = "Model Citizen" }] }]
            });

        public Task<PlayerTraitsSnapshot?> QueryPlayerTraitsAsync(string? playerQuery, CancellationToken cancellationToken = default) =>
            Task.FromResult<PlayerTraitsSnapshot?>(new PlayerTraitsSnapshot
            {
                PlayerName = "Test Player", PlayerId = 7, IsPageOpen = true,
                TeachableTraits = [new PlayerTraitOptionSnapshot { Name = "Places Shots", Shown = "Places Shots", Category = "Finishing", Path = "Train>Finishing>Places Shots" }]
            });

        public Task<OppositionInstructionsSnapshot?> QueryOppositionInstructionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<OppositionInstructionsSnapshot?>(new OppositionInstructionsSnapshot
            {
                HasNextMatch = true, IsFriendly = false, NextCompetition = "League", NextOpponent = "Rivals",
                IsPageOpen = true, CanApplyAdvice = true, CanClear = true,
                Players =
                [
                    new OppositionPlayerInstructionsSnapshot
                    {
                        Name = "Opp Wing",
                        Marking = new OppositionInstructionFieldSnapshot { Value = "Always", Choices = ["-", "Always"] },
                        Pressing = new OppositionInstructionFieldSnapshot { Value = "-", Choices = ["-", "Always"] },
                        Tackling = new OppositionInstructionFieldSnapshot { Value = "-", Choices = ["-", "Hard"] },
                        Foot = new OppositionInstructionFieldSnapshot { Value = "Weaker Foot", Choices = ["-", "Weaker Foot"] }
                    }
                ]
            });

        public Task<NavigationResultSnapshot> NavigateToScreenAsync(string screen, string? target = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new NavigationResultSnapshot { Navigated = true, Screen = screen, Target = target, Message = $"Navigated to {screen}." });

        public async Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default)
        {
            if (step.Kind == AssistantActionKind.MovePlayerSquad &&
                step.Parameters["operation"] is ("available_youth" or "available_reserves") &&
                !step.Parameters.ContainsKey("availabilityPath"))
            {
                AvailabilityReads++;
                return new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied };
            }
            Interlocked.Increment(ref _submissions);
            if (step.Kind == AssistantActionKind.ManageSquadRegistration && RegistrationBarrier is { } barrier)
                await barrier.WaitAsync(cancellationToken);
            if (_simulatePlayback && step.Kind == AssistantActionKind.ControlMatchFlow)
            {
                var pause = step.Parameters["action"] == "pause";
                if (!pause) ResumeAttempts++;
                _snapshot = _snapshot with { Match = _snapshot.Match with { IsPaused = pause, IsPlaying = !pause } };
                return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied };
            }
            if (WriteResult is { } result) return result;
            if (step.Kind == AssistantActionKind.MovePlayerSquad)
                return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied };
            if (step.Kind == AssistantActionKind.ManageStaffAction)
                return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Unverified };
            if (step.Kind == AssistantActionKind.ManageContractOffer)
            {
                StaffOffer = step;
                return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied, Message = "Terms suggested" };
            }
            if (step.Kind == AssistantActionKind.ControlMatchFlow)
            {
                LastKickoffPause = step.Parameters.GetValueOrDefault("pauseOnStart");
                return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied };
            }
            if (step.Kind is AssistantActionKind.ApplyPreMatchTeamInstruction or AssistantActionKind.SetTacticMentality
                or AssistantActionKind.ApplySetPieceRoutine or AssistantActionKind.SetTrainingWeekStyle or AssistantActionKind.ManageSetPieceTakers
                or AssistantActionKind.ManagePlayerTransferStatus)
            {
                await ReleaseTacticWrite.Task.WaitAsync(cancellationToken);
                return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.Applied };
            }
            _snapshot = _snapshot with { Match = _snapshot.Match with
            {
                PendingTeamTweaks = [new PendingTweakOperation { TweakId = "EaseOffPressing", Operation = "Apply" }]
            } };
            return new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.PendingInGame };
        }

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default)
        {
            Readbacks++;
            return Task.FromResult(ReadbackResult ?? new GameActionApplyResult
            {
                Message = step.Kind == AssistantActionKind.ManageStaffAction ? "Talks opened only" : "",
                ObservedStatus = step.Kind == AssistantActionKind.ManageStaffAction || _snapshot.Match.ActiveTeamTweaks.Contains("EaseOffPressing")
                    ? VerificationStatus.Applied : VerificationStatus.PendingInGame
            });
        }
    }
}
