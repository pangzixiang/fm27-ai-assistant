using System.Diagnostics;
using System.Text.Json;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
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
        Assert.Equal(tool, result.GetProperty("nextAction").GetString());
        var args = recovery.GetProperty("arguments");
        if (tool is not ("check_proposal" or "get_status"))
            GameToolCatalog.ValidateCall(tool, args);
        return args;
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
                Assert.Equal(id, busy.GetProperty("blockingProposalId").GetString());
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
                Assert.Equal("execution", opened.GetProperty("receiptSource").GetString());
                Assert.Equal("recheck", done.GetProperty("receiptSource").GetString());
                Assert.False(done.GetProperty("canRecheck").GetBoolean());
                Assert.False(done.TryGetProperty("recovery", out _));
                Assert.Equal(1, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task UnsupportedReadbackPreservesTheOriginalAndStopsPollingAcrossRestarts()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-unsupported-");
        var game = new FakeGame
        {
            WriteResult = new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.Unverified, Message = "Awaiting confirmation",
                ReadbackBefore = "draft League [2]", ReadbackAfter = "native draft",
                Evidence = JsonSerializer.SerializeToElement(new { competition = "League" })
            },
            ReadbackResult = new GameActionApplyResult
            {
                ReadbackUnsupported = true, ObservedStatus = VerificationStatus.Unverified,
                Message = "Generic message must not replace the native evidence."
            }
        };
        game.LeaveMatch();
        var scope = new string('a', 32);
        var full = scope + ".reg";
        void Check(JsonElement receipt, string source)
        {
            Assert.Empty(RecoveryRead(receipt, "Unverified", "verify_in_game", "get_game_flow_state").EnumerateObject());
            Assert.Equal(full, receipt.GetProperty("requestId").GetString());
            Assert.Equal(source, receipt.GetProperty("receiptSource").GetString());
            Assert.False(receipt.GetProperty("canRecheck").GetBoolean());
            var step = Assert.Single(receipt.GetProperty("steps").EnumerateArray());
            Assert.True(step.GetProperty("submittedToGame").GetBoolean());
            Assert.True(step.GetProperty("readbackUnsupported").GetBoolean());
            Assert.Equal("Awaiting confirmation", step.GetProperty("message").GetString());
            Assert.Equal("native draft", step.GetProperty("readbackAfter").GetString());
            Assert.Equal("League", step.GetProperty("evidence").GetProperty("competition").GetString());
            Assert.Equal(1, game.Readbacks);
            Assert.Equal(1, game.Submissions);
        }
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto", request_scope = scope });
                var original = await client.ToolAsync("propose_registration_and_numbers", new
                {
                    section = "registration", operation = "confirm", expected_competition = "League",
                    title = "League", rationale = "Test", request_id = "reg"
                });
                Assert.Equal("Unverified", Status(original));
                Check(await client.ToolAsync("check_proposal", new { request_id = "reg", timeout_seconds = 25 }), "cached");
                Check(await client.ToolAsync("check_proposal", new { request_id = full }), "cached");
            });
            await RecoverySession(game, directory.FullName, async client =>
            {
                var cached = await client.ToolAsync("check_proposal", new { request_id = full, timeout_seconds = 25 });
                Assert.True(cached.GetProperty("journalReplay").GetBoolean());
                Check(cached, "journal");
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("release_free")]
    [InlineData("mutual_termination")]
    public async Task ReleaseConfirmationIsHistoricalAndRechecksNeverOfferAnotherClick(string operation)
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-release-");
        var dialog = new ActiveDialogSnapshot
        {
            IsOpen = true, Title = operation == "release_free" ? "Release?" : "Mutual termination?",
            Body = "Confirm for Test Player?", PrimaryLabel = "Yes", Buttons = ["Yes", "No"]
        };
        var game = new FakeGame
        {
            WriteResult = ActionReceiptEvidence.PlayerRelease(7, "Test Player", true, [], null, dialog, true)
                with { Submitted = true },
            ReadbackResult = ActionReceiptEvidence.PlayerRelease(7, "Test Player", false, [], null)
        };
        game.LeaveMatch();
        game.SetTrainingPlayer(7);
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                var original = await client.ToolAsync("propose_transfer_action", new
                {
                    section = "player_status", operation, player_id = 7, expected_current = "Test Player",
                    title = "Release", rationale = "Fixture", request_id = "release"
                });
                var byRequest = new { request_id = "release", timeout_seconds = 25 };
                var byProposal = new { proposal_id = original.GetProperty("proposalId").GetString(), timeout_seconds = 25 };
                foreach (var reply in new[] { original, await client.ToolAsync("check_proposal", byRequest),
                    await client.ToolAsync("check_proposal", byProposal) })
                {
                    Assert.Empty(RecoveryRead(reply, "PendingInGame", "verify_in_game", "get_game_flow_state").EnumerateObject());
                    var step = reply.GetProperty("steps")[0];
                    Assert.True(step.GetProperty("submittedToGame").GetBoolean());
                    Assert.Equal($"{dialog.Title}: {dialog.Body}", step.GetProperty("readbackBefore").GetString());
                    Assert.Equal("No active dialog", step.GetProperty("readbackAfter").GetString());
                    Assert.Contains("check_proposal", step.GetProperty("message").GetString());
                    var initial = step.GetProperty(reply.GetProperty("receiptSource").GetString() == "execution"
                        ? "evidence" : "initialEvidence");
                    Assert.True(initial.GetProperty("primaryInvoked").GetBoolean());
                    Assert.Equal(dialog.DialogKey, initial.GetProperty("beforeDialogKey").GetString());
                    Assert.Equal(JsonValueKind.Null, step.GetProperty("evidence").GetProperty("activeDialogKey").ValueKind);
                }
                game.ReadbackResult = ActionReceiptEvidence.PlayerRelease(7, "Test Player", false,
                    [new() { PlayerId = 7, Name = "Test Player", IsFreeAgent = true }], null);
                var settled = await client.ToolAsync("check_proposal", byRequest);
                Assert.Equal("Applied", Status(settled));
                Assert.False(settled.GetProperty("canRecheck").GetBoolean());
                Assert.False(settled.TryGetProperty("recovery", out _));
                Assert.Equal(3, game.Readbacks);
                Assert.Equal(1, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task PendingObservationKeepsBothGenerationsAndPointsToTheContractPanel()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-contract-");
        var game = new FakeGame
        {
            WriteResult = new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.PendingInGame, Message = "Opening",
                ReadbackAfter = "initial", Evidence = JsonSerializer.SerializeToElement(new { stage = "opening" })
            },
            ReadbackResult = new GameActionApplyResult
            {
                ObservedStatus = VerificationStatus.PendingInGame, Message = "Pending",
                ReadbackAfter = "current", Evidence = JsonSerializer.SerializeToElement(new { stage = "pending" })
            }
        };
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                var original = await client.ToolAsync("propose_contract_offer", new
                {
                    operation = "start_renewal", player_id = 7, player_name = "Test Player",
                    title = "Renewal", rationale = "Test", request_id = "renewal"
                });
                Assert.Equal("PendingInGame", Status(original));
                var read = await client.ToolAsync("check_proposal", new { request_id = "renewal", timeout_seconds = 25 });
                var args = RecoveryRead(read, "PendingInGame", "verify_in_game", "get_transfers_and_contracts");
                Assert.Equal("contract_negotiation", args.GetProperty("section").GetString());
                Assert.False(args.GetProperty("allow_navigation").GetBoolean());
                Assert.Equal("recheck", read.GetProperty("receiptSource").GetString());
                var step = Assert.Single(read.GetProperty("steps").EnumerateArray());
                Assert.Equal("Opening", step.GetProperty("initialMessage").GetString());
                Assert.Equal("Pending", step.GetProperty("message").GetString());
                Assert.Equal("initial", step.GetProperty("initialReadbackAfter").GetString());
                Assert.Equal("current", step.GetProperty("readbackAfter").GetString());
                Assert.Equal("opening", step.GetProperty("initialEvidence").GetProperty("stage").GetString());
                Assert.Equal("pending", step.GetProperty("evidence").GetProperty("stage").GetString());
                Assert.True(step.GetProperty("submittedToGame").GetBoolean());
                Assert.Equal(1, game.Readbacks);
                Assert.Equal(1, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false, "trainingTargetNotBound")]
    [InlineData(true, "trainingChoiceUnavailable")]
    public async Task RejectedIndividualTrainingOffersOnlyARosterRead(bool batch, string reason)
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-training-");
        var game = new FakeGame
        {
            WriteResult = new GameActionApplyResult
            {
                Submitted = false, ObservedStatus = VerificationStatus.Rejected,
                Verification = reason, NextAction = "get_training"
            }
        };
        game.LeaveMatch();
        game.SetTrainingPlayer(7);
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                var clear = new { operation = "individual_clear", part = "focus", target_player_id = 7 };
                var receipt = batch
                    ? await client.ToolAsync("propose_batch", new
                    {
                        request_id = "training", title = "Training", rationale = "Check binding",
                        items = new[] { new { tool = "propose_training_change", arguments = clear } }
                    })
                    : await client.ToolAsync("propose_training_change", new
                    {
                        clear.operation, clear.part, clear.target_player_id, request_id = "training",
                        title = "Clear", rationale = "Check binding"
                    });
                var settled = await client.ToolAsync("check_proposal", new { request_id = "training", timeout_seconds = 25 });
                Assert.True(receipt.TryGetProperty("proposalId", out _), receipt.GetRawText() + settled.GetRawText());
                if (Status(receipt) != "Processing")
                    RecoveryRead(receipt, "Rejected", "verify_in_game", "get_training");
                var args = RecoveryRead(settled, "Rejected", "verify_in_game", "get_training");
                Assert.Equal("overview", args.GetProperty("section").GetString());
                Assert.True(args.GetProperty("include_individual").GetBoolean());
                Assert.Equal(0, settled.GetProperty("completedSteps").GetInt32());
                Assert.Equal(1, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task BlockedOrPartiallyAppliedWritesDoNotPromptAutomaticContinuation()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-no-op-");
        var game = new FakeGame
        {
            WriteResult = new GameActionApplyResult
            {
                Submitted = false, ObservedStatus = VerificationStatus.PendingInGame, NextAction = "respond_dialog"
            }
        };
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                var blocked = await client.ToolAsync("propose_contract_offer", new
                {
                    operation = "start_renewal", player_id = 7, player_name = "Test Player",
                    title = "Renewal", rationale = "Test", request_id = "blocked"
                });
                Assert.Empty(RecoveryRead(blocked, "Rejected", "verify_in_game", "get_game_flow_state").EnumerateObject());
                Assert.False(blocked.GetProperty("canRecheck").GetBoolean());
                Assert.Equal(0, blocked.GetProperty("completedSteps").GetInt32());
                Assert.Equal("notApplied", blocked.GetProperty("steps")[0].GetProperty("verification").GetString());
                Assert.False(blocked.GetProperty("steps")[0].GetProperty("submittedToGame").GetBoolean());
                game.WriteResult = new GameActionApplyResult
                {
                    Submitted = false, ObservedStatus = VerificationStatus.Applied, AlreadyConfigured = true
                };
                var partial = await client.ToolAsync("propose_batch", new
                {
                    request_id = "batch", title = "Batch", rationale = "Check remaining steps",
                    items = new object[]
                    {
                        new { tool = "propose_tactic_change", arguments = new { operation = "set_team_instruction", instruction_id = 9, option_id = 1 } },
                        new { tool = "propose_set_pieces_and_roles", arguments = new { section = "routine", kind = "corner", operation = "set_delivery", delivery = "out" } }
                    }
                });
                RecoveryRead(partial, "PartialStopped", "verify_in_game", "get_game_flow_state");
                Assert.Equal(2, partial.GetProperty("totalSteps").GetInt32());
                var step = Assert.Single(partial.GetProperty("steps").EnumerateArray());
                Assert.True(step.GetProperty("alreadyConfigured").GetBoolean());
                Assert.False(step.GetProperty("submittedToGame").GetBoolean());
                var final = await client.ToolAsync("check_proposal", new { request_id = "batch", timeout_seconds = 25 });
                Assert.Equal("cached", final.GetProperty("receiptSource").GetString());
                RecoveryRead(final, "PartialStopped", "verify_in_game", "get_game_flow_state");
                Assert.Equal(2, game.Submissions);
                Assert.Equal(0, game.Readbacks);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task SellNowOpensOneFormAndRequestLookupNeverConfirmsIt()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-sale-");
        var dialog = ImmediateTransferRules.Create("立即转会", "你是否立刻将球员出售给蓝队?", "€2900万", "确定", "取消");
        var game = new FakeGame
        {
            WriteResult = new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.Applied,
                Message = "Opened the immediate transfer form.",
                FlowState = new() { IsLoaded = true, Stage = "Dialog", ActiveDialog = dialog }
            }
        };
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                var args = new { request_id = "q37", message_id = "42", action_id = "立即出售", expected_subject = "蓝队准备签入球员" };
                var first = await client.ToolAsync("respond_inbox_message", args);
                var cached = await client.ToolAsync("check_proposal", new { request_id = "q37" });
                var repeat = await client.ToolAsync("respond_inbox_message", args);
                Assert.Equal("execution", first.GetProperty("receiptSource").GetString());
                Assert.Equal("cached", cached.GetProperty("receiptSource").GetString());
                foreach (var reply in new[] { first, cached, repeat })
                {
                    Assert.Equal("Applied", Status(reply));
                    Assert.True(reply.GetProperty("ok").GetBoolean());
                    Assert.True(reply.GetProperty("submitted").GetBoolean());
                    Assert.Equal("42", reply.GetProperty("messageId").GetString());
                    var form = reply.GetProperty("flowState").GetProperty("activeDialog");
                    Assert.Equal(dialog.DialogKey, form.GetProperty("dialogKey").GetString());
                    Assert.Equal("€2900万", form.GetProperty("immediateTransferFee").GetString());
                }
                Assert.Equal(1, game.Submissions);
                Assert.Equal(0, game.Readbacks);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task ADirectActionLookupIsHistoryAndNeverReplaysAnUnverifiedCommand()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-direct-");
        var game = new FakeGame
        {
            WriteResult = new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = VerificationStatus.Unverified,
                NextAction = "respond_dialog", Verification = "pending", ReadbackUnsupported = true
            }
        };
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                var cases = new (string Name, object Args, string Read)[]
                {
                    ("advance_game", new { request_id = "day" }, "get_game_flow_state"),
                    ("respond_inbox_message", new { request_id = "mail", message_id = "3", action_id = "Monthly" }, "get_game_flow_state"),
                    ("respond_conversation", new { request_id = "talk", action = "reply", option_index = 1 }, "get_active_conversation"),
                    ("manage_shortlist_and_scouting", new { request_id = "scout", operation = "scout_player", player_id = 7 }, "get_inbox"),
                    ("manage_save_game", new { request_id = "save", operation = "save" }, "manage_save_game")
                };
                foreach (var (name, args, read) in cases)
                {
                    var live = await client.ToolAsync(name, args);
                    Assert.Equal("execution", live.GetProperty("receiptSource").GetString());
                    var query = RecoveryRead(live, "Unverified", "verify_in_game", read);
                    if (read == "manage_save_game") Assert.Equal("list", query.GetProperty("operation").GetString());
                    if (read == "get_inbox") Assert.False(query.GetProperty("allow_navigation").GetBoolean());
                    var cached = await client.ToolAsync("check_proposal", new { request_id = live.GetProperty("requestId").GetString() });
                    Assert.Equal("cached", cached.GetProperty("receiptSource").GetString());
                    Assert.Equal(name, cached.GetProperty("requestTool").GetString());
                    Assert.True(cached.GetProperty("submitted").GetBoolean());
                    Assert.Equal("pending", cached.GetProperty("verification").GetString());
                    Assert.False(cached.GetProperty("canRecheck").GetBoolean());
                    RecoveryRead(cached, "Unverified", "verify_in_game", read);
                    if (name == "respond_conversation")
                        await client.ToolAsync("report_issue", new { category = "bug", title = "Conversation", description = "Unverified reply" });
                }
                game.WriteResult = game.WriteResult! with
                {
                    Details = JsonSerializer.SerializeToElement(new { id = 7, requested = "scout_player", reason = "dialogOpen" }),
                    NextAction = "get_game_flow_state"
                };
                var pending = await client.ToolAsync("manage_shortlist_and_scouting",
                    new { request_id = "cost", operation = "scout_player", player_id = 7 });
                RecoveryRead(pending, "Unverified", "verify_in_game", "get_game_flow_state");
                var history = await client.ToolAsync("check_proposal", new { request_id = "cost" });
                RecoveryRead(history, "Unverified", "verify_in_game", "get_game_flow_state");
                Assert.Equal(cases.Length + 1, game.Submissions);
                Assert.Equal(0, game.Readbacks);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task RecheckPartialBatchObservesOnlySubmittedStepWithoutStartingRemainder()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-partial-");
        var game = new FakeGame
        {
            WriteResult = new GameActionApplyResult
                { Submitted = true, ObservedStatus = VerificationStatus.PendingInGame, Message = "Pending" },
            ReadbackResult = new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied, Message = "Observed" }
        };
        game.LeaveMatch();
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                var partial = await client.ToolAsync("propose_batch", new
                {
                    request_id = "pending", title = "Batch", rationale = "Check remaining steps",
                    items = new object[]
                    {
                        new { tool = "propose_tactic_change", arguments = new { operation = "set_team_instruction", instruction_id = 9, option_id = 1 } },
                        new { tool = "propose_set_pieces_and_roles", arguments = new { section = "routine", kind = "corner", operation = "set_delivery", delivery = "out" } }
                    }
                });
                var args = RecoveryRead(partial, "PartialStopped", "check_receipt", "check_proposal");
                Assert.True(partial.GetProperty("canRecheck").GetBoolean());
                var read = await client.ToolAsync("check_proposal", args);
                Assert.Equal("PartialStopped", Status(read));
                Assert.Equal("recheck", read.GetProperty("receiptSource").GetString());
                Assert.False(read.GetProperty("canRecheck").GetBoolean());
                Assert.Equal(2, read.GetProperty("totalSteps").GetInt32());
                var step = Assert.Single(read.GetProperty("steps").EnumerateArray());
                Assert.True(step.GetProperty("submittedToGame").GetBoolean());
                Assert.Equal("Applied", Status(step));
                Assert.Equal("Pending", step.GetProperty("initialMessage").GetString());
                var again = await client.ToolAsync("check_proposal", new { request_id = "pending", timeout_seconds = 25 });
                Assert.Equal("cached", again.GetProperty("receiptSource").GetString());
                Assert.Equal(1, game.Submissions);
                Assert.Equal(1, game.Readbacks);
            });
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(VerificationStatus.Unverified, "unknown", false, false, "heldForReview")]
    [InlineData(VerificationStatus.PendingInGame, "stagedInTactics", false, false, "heldForReview")]
    [InlineData(VerificationStatus.PendingInGame, "unknown", false, false, "heldForReview")]
    [InlineData(VerificationStatus.PendingInGame, "pendingInMatch", true, false, "resumeUnconfirmed")]
    [InlineData(VerificationStatus.PendingInGame, "pendingInMatch", false, false, "resumed")]
    [InlineData(VerificationStatus.Applied, "onPitch", false, false, "resumed")]
    [InlineData(VerificationStatus.Applied, "onPitch", false, true, null)]
    public async Task LivePauseWaitsForVerifiedSubstitutionWithoutClosingDraft(VerificationStatus status,
        string stage, bool panel, bool alreadyPaused, string? disposition)
    {
        var directory = Directory.CreateTempSubdirectory("fm27-recovery-match-");
        var game = new FakeGame
        {
            WriteResult = new GameActionApplyResult
            {
                Submitted = true, ObservedStatus = status, Evidence = JsonSerializer.SerializeToElement(new { stage })
            },
            ReadbackResult = new GameActionApplyResult { ObservedStatus = VerificationStatus.Applied },
            ShowTacticsPanel = panel
        };
        game.StartLiveSubstitution(alreadyPaused);
        try
        {
            await RecoverySession(game, directory.FullName, async client =>
            {
                await client.ToolAsync("set_autonomy_policy", new { policy = "full_auto" });
                var result = await client.ToolAsync("propose_match_substitution", new
                {
                    slot_index = 3, off_player_id = 1, on_player_id = 2, rationale = "Fixture", request_id = "sub"
                });
                Assert.Equal(status.ToString(), Status(result));
                Assert.Equal(disposition, result.GetProperty("matchPauseOutcome").GetString());
                if (status != VerificationStatus.Applied)
                {
                    RecoveryRead(result, status.ToString(), "verify_in_game", "get_match_day_flow");
                    Assert.Contains(disposition == "resumed" ? "stoppage" : "manually",
                        result.GetProperty("matchFlowAdvice").GetString());
                    var read = await client.ToolAsync("check_proposal", new { request_id = "sub", timeout_seconds = 25 });
                    Assert.Equal("Applied", Status(read));
                    Assert.Equal(1, game.Readbacks);
                }
                Assert.Equal(disposition == "resumed" ? 1 : 0, game.ResumeAttempts);
                Assert.Equal((alreadyPaused ? 1 : 2) + game.ResumeAttempts, game.Submissions);
            });
        }
        finally { directory.Delete(recursive: true); }
    }
}
