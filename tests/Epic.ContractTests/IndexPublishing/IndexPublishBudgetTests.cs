using System.Text.Json.Nodes;
using System.Threading.RateLimiting;
using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index.Pairing;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Covers a publish while the budget of writes to the host is spent: the person is not asked for something that cannot
/// start, and the caller learns how long to wait.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexPublishBudgetTests
{
    private const string ModelTool = "index_publish";
    private const string ViewTool = "index_local_copy_publish";

    /// <summary>
    /// The tool of a model answers with a receipt that says to wait, and the tool of the view with the same kind of
    /// failure. Neither asks the person or sends anything.
    /// </summary>
    /// <param name="tool">The tool that publishes.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [Arguments(ModelTool)]
    [Arguments(ViewTool)]
    [EpicRequirement("REQ-C22")]
    public async Task Publish_BudgetOfHostWritesSpent_IsRefusedBeforeThePersonIsAsked(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        using RateLimitedAuthorization authorization = WithRoomForOneHostWrite();
        authorization.Demand(IndexActions.Share);
        var pairing = new ScriptedIndexPairing();
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(pairing, new InMemoryPublishReceipts(), cancellationToken,
            "accept", apps: true, authorization: authorization);

        // Act
        CallToolResult result = await session.CallAsync(tool, new { plan = TransferSamples.Plan().ToText() }, cancellationToken);

        // Assert
        await Assert.That((result.IsError, ConnectedIndexServer.FailureOf(result).Kind)).IsEqualTo((true, "Throttled"));
        await Assert.That(session.Questions).IsEmpty();
        await Assert.That(pairing.Calls).DoesNotContain(ScriptedIndexPairing.Planned);
        await Assert.That(pairing.Calls).DoesNotContain(ScriptedIndexPairing.Published);
        if (tool == ModelTool)
        {
            JsonObject receipt = IndexRequestDoor.ReceiptOf(result);
            await Assert.That((receipt["outcome"]?.GetValue<string>(), receipt["code"]?.GetValue<string>(), receipt["retry"]?.GetValue<string>()))
                .IsEqualTo(("rejected", "budget_spent", "wait"));
        }
    }

    /// <summary>
    /// The check before the question takes nothing from the budget, so the one write that is left still carries the
    /// first thing of the plan to the host.
    /// </summary>
    /// <param name="tool">The tool that publishes.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [Arguments(ModelTool)]
    [Arguments(ViewTool)]
    public async Task Publish_OneHostWriteLeft_AsksAndSpendsItOnTheFirstThing(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        using RateLimitedAuthorization authorization = WithRoomForOneHostWrite();
        var pairing = new ScriptedIndexPairing();
        var allowed = 0;
        pairing.Publish = (plan, beforeHostWrite) =>
        {
            beforeHostWrite();
            allowed++;
            return TransferSamples.Run([TransferSamples.OfDocument()]);
        };
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(pairing, new InMemoryPublishReceipts(), cancellationToken,
            "accept", apps: true, authorization: authorization);

        // Act
        CallToolResult result = await session.CallAsync(tool, new { plan = TransferSamples.Plan().ToText() }, cancellationToken);

        // Assert
        await Assert.That(result.IsError == true).IsFalse();
        await Assert.That((session.Questions.Count, allowed)).IsEqualTo((1, 1));
    }

    private static RateLimitedAuthorization WithRoomForOneHostWrite()
    {
        static TokenBucketRateLimiter Budget(int calls) => new(new TokenBucketRateLimiterOptions
        {
            TokenLimit = calls,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = TimeSpan.FromHours(1),
            QueueLimit = 0,
            AutoReplenishment = false
        });

        return new(new CapabilityAuthorization(null), Budget(100), Budget(100), sharing: Budget(1));
    }
}
