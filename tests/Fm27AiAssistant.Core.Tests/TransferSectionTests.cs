using System.Text.Json;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class TransferSectionTests
{
    private const string Transfer = "propose_transfer_action";

    private static (string Target, JsonElement Arguments) Validate(object arguments) =>
        GameToolCatalog.ValidateCall(Transfer, JsonSerializer.SerializeToElement(arguments));

    private static object Reply(string id, string player, string op = "reject") => new
    {
        tool = Transfer,
        arguments = new { section = "respond_offer", operation = op, offer_id = id, expected_player = player }
    };

    private static JsonElement Batch(params object[] items) =>
        JsonSerializer.SerializeToElement(new { title = "Window", rationale = "Review offers", items });

    [Theory]
    [InlineData("reject", "ta:p1:r1", "Player A")]
    [InlineData("accept", "ta:p1:r0", "Player A")]
    [InlineData("stall", "ta:p2:r0", "Player B")]
    [InlineData("withdraw", "ui-offer-2", "Player C")]
    [InlineData("negotiate", "TransferActivity.Offers.2", "Player D")]
    public void TwoRepliesCannotUsePositionsFromOneSnapshot(string operation, string id, string player)
    {
        var args = Batch(Reply("ta:p1:r0", "Player A"), Reply(id, player, operation));
        var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_batch", args));
        Assert.Contains("get_transfers_and_contracts", error.Message);
    }

    [Fact]
    public void LegacyAndConsolidatedRepliesShareOneLimitEvenWithInterveningItems()
    {
        var args = Batch(
            new { tool = "propose_transfer_offer_response", arguments = new { operation = "reject", offer_id = "ta:p2:r0", expected_player = "Player B" } },
            new { tool = "propose_tactic_change", arguments = new { operation = "set_mentality", mentality = "Positive" } },
            Reply("ta:p1:r0", "Player A"));
        var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_batch", args));
        Assert.Contains("Batch item 3", error.Message);
    }

    [Fact]
    public void BatchStillAcceptsAReplyWithIndependentChanges()
    {
        var args = Batch(Reply("ta:p1:r0", "Player A"),
            new { tool = Transfer, arguments = new { section = "player_status", operation = "transfer_list", player_id = 42 } },
            new { tool = Transfer, arguments = new { section = "bid", bid_type = "transfer", player_id = 51, player_name = "Player C" } });
        Assert.Equal("propose_batch", GameToolCatalog.ValidateCall("propose_batch", args).Target);
    }

    [Theory]
    [InlineData("transfer_list")]
    [InlineData("unlist")]
    [InlineData("loan_list")]
    [InlineData("offer_to_clubs")]
    [InlineData("recall_loan")]
    [InlineData("terminate_loan")]
    [InlineData("release_free")]
    [InlineData("mutual_termination")]
    public void SquadOperationsCannotBecomeBidsEvenWhenBidFieldsAreComplete(string operation)
    {
        var args = new { section = "bid", operation, player_id = 42, player_name = "A", bid_type = "transfer", title = "t", rationale = "r" };
        var error = Assert.Throws<ArgumentException>(() => Validate(args));
        Assert.Contains("section=player_status", error.Message);
        Assert.Contains(operation, error.Message);
        Assert.Throws<ArgumentException>(() => McpToolConsolidation.Resolve(Transfer, JsonSerializer.SerializeToElement(args)));
    }

    [Fact]
    public void FirstListingAttemptExplainsTheRouteInsteadOfRequestingABidType()
    {
        var error = Assert.Throws<ArgumentException>(() => Validate(new
        {
            section = "bid", operation = "transfer_list", player_id = 42, player_name = "A", title = "t", rationale = "r"
        }));
        Assert.Contains("section=player_status", error.Message);
        Assert.DoesNotContain("Missing bid_type", error.Message);
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("reject")]
    [InlineData("withdraw")]
    [InlineData("negotiate")]
    [InlineData("stall")]
    public void ResponsesAreNotBids(string operation)
    {
        var error = Assert.Throws<ArgumentException>(() => Validate(new
        {
            section = "bid", operation, player_id = 42, player_name = "A", bid_type = "loan", title = "t", rationale = "r"
        }));
        Assert.Contains("section=respond_offer", error.Message);
    }

    [Theory]
    [InlineData("transfer_list")]
    [InlineData("offer_to_clubs")]
    public void BatchCannotHideAnOperationInABid(string operation)
    {
        var batch = JsonSerializer.SerializeToElement(new
        {
            title = "t", rationale = "r",
            items = new[] { new { tool = Transfer, arguments = new { section = "bid", operation, bid_type = "transfer", player_id = 42, player_name = "A" } } }
        });
        var error = Assert.Throws<ArgumentException>(() => GameToolCatalog.ValidateCall("propose_batch", batch));
        Assert.Contains("section=player_status", error.Message);
    }

    [Theory]
    [InlineData("""{"section":"player_status","operation":"transfer_list","player_id":42,"bid_type":"transfer"}""")]
    [InlineData("""{"section":"player_status","operation":"offer_to_clubs","player_id":42,"fee":0}""")]
    [InlineData("""{"section":"player_status","operation":"transfer_list","player_id":42,"asking_price":0}""")]
    [InlineData("""{"section":"player_status","operation":"transfer_list","player_id":42,"offer_id":"x"}""")]
    [InlineData("""{"section":"player_status","operation":"accept","player_id":42}""")]
    [InlineData("""{"section":"player_status","player_id":42,"player_name":"A"}""")]
    [InlineData("""{"section":"player_status","operation":"release_free","player_id":42,"player_name":"A"}""")]
    [InlineData("""{"section":"player_status","operation":"unlist","player_id":42,"player_name":"A","expected_current":"B"}""")]
    [InlineData("""{"section":"respond_offer","operation":"accept","offer_id":"x","bid_type":"transfer"}""")]
    [InlineData("""{"section":"respond_offer","operation":"transfer_list","offer_id":"x"}""")]
    [InlineData("""{"section":"bid","player_id":42,"player_name":"A","bid_type":"transfer","asking_price":100}""")]
    [InlineData("""{"section":"bid","player_id":42,"player_name":"A","bid_type":"loan","offer_id":"x"}""")]
    public void RejectsConflictingOrIncompleteFieldsBeforeProjection(string body)
    {
        var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body)!;
        args["title"] = args["rationale"] = JsonSerializer.SerializeToElement("test");
        Assert.Throws<ArgumentException>(() => Validate(args));
    }

    [Theory]
    [InlineData("transfer_list")]
    [InlineData("offer_to_clubs")]
    [InlineData("unlist")]
    [InlineData("loan_list")]
    public void RetainsOptionalSquadIdentityAndOperation(string operation)
    {
        var (target, args) = Validate(new { section = "player_status", operation, player_id = 42, player_name = "A", title = "t", rationale = "r" });
        Assert.Equal("propose_player_transfer_status", target);
        Assert.Equal(42, args.GetProperty("player_id").GetInt32());
        Assert.Equal("A", args.GetProperty("expected_current").GetString());
        Assert.Equal(operation, args.GetProperty("operation").GetString());
    }

    [Theory]
    [InlineData("release_free")]
    [InlineData("mutual_termination")]
    public void ReleaseRequiresExplicitNameEvenWhenOptionalPlayerNameIsProvided(string operation)
    {
        var args = new { section = "player_status", operation, player_id = 42, player_name = "A", title = "t", rationale = "r" };
        Assert.Throws<ArgumentException>(() => Validate(args));
        var valid = new { args.section, operation, args.player_id, args.player_name, args.title, args.rationale, expected_current = "A" };
        Assert.Equal("A", Validate(valid).Arguments.GetProperty("expected_current").GetString());
        Assert.Throws<ArgumentException>(() => Validate(valid with { expected_current = "B" }));
        Assert.Equal("A", Validate(new { args.section, operation, args.player_id, args.title, args.rationale,
            expected_current = "A" }).Arguments.GetProperty("expected_current").GetString());
        var description = GameToolCatalog.McpDefinitions.Single(d => d.Name == Transfer).Description;
        Assert.Contains(operation, description);
        Assert.Contains("expected_current", description);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReleaseSeparatesTheObservedDialogsFromConfirmationAndContractStatus(bool? invoked)
    {
        var before = new ActiveDialogSnapshot { IsOpen = true, Title = "Release?", Body = "A" };
        var after = before with { Body = "B" };
        var result = ActionReceiptEvidence.PlayerRelease(42, "A", false,
            [new() { PlayerId = 42, Name = "B", IsFreeAgent = true },
                new() { PlayerId = 41, Name = "A", IsFreeAgent = true },
                new() { PlayerId = 42, Name = "A", IsFreeAgent = false }], after, before, invoked);
        Assert.Equal(VerificationStatus.PendingInGame, result.ObservedStatus);
        Assert.Equal("Release?: A", result.ReadbackBefore);
        Assert.Equal("Dialog open", result.ReadbackAfter);
        var evidence = result.Evidence!.Value;
        Assert.Equal(before.DialogKey, evidence.GetProperty("beforeDialogKey").GetString());
        Assert.Equal(after.DialogKey, evidence.GetProperty("activeDialogKey").GetString());
        Assert.Equal(invoked.HasValue, evidence.GetProperty("primaryAttempted").GetBoolean());
        Assert.Equal(invoked, evidence.GetProperty("primaryInvoked").Deserialize<bool?>());
        Assert.False(evidence.GetProperty("freeAgentVerified").GetBoolean());
        Assert.Equal(VerificationStatus.PendingInGame, ActionReceiptEvidence.PlayerRelease(42, "A", true,
            [new() { PlayerId = 42, Name = "A", IsFreeAgent = true }], null).ObservedStatus);
    }

    [Fact]
    public void KeepsAmountsOnTheirOriginalRouteAndAllowsIdOnlyListing()
    {
        var bid = Validate(new { section = "bid", bid_type = "loan", player_id = 42, player_name = "A", fee = 7000, title = "t", rationale = "r" });
        Assert.Equal("propose_transfer_or_loan_bid", bid.Target);
        Assert.Equal(7000, bid.Arguments.GetProperty("fee").GetInt32());
        var sale = Validate(new { section = "player_status", operation = "offer_to_clubs", player_id = 42, asking_price = 5000, title = "t", rationale = "r" });
        Assert.Equal("propose_player_transfer_status", sale.Target);
        Assert.Equal(5000, sale.Arguments.GetProperty("asking_price").GetInt32());
        var response = Validate(new { section = "respond_offer", operation = "reject", offer_id = "o1", expected_player = "A", title = "t", rationale = "r" });
        Assert.Equal("propose_transfer_offer_response", response.Target);
        Assert.Equal("A", response.Arguments.GetProperty("expected_player").GetString());
    }
}
