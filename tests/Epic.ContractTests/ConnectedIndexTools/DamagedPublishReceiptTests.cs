using System.Text.Json.Nodes;
using Epic.ContractTests.ConnectedMode;
using Epic.ContractTests.IndexPublishing;
using Epic.Index;
using Epic.Modules.Index.Pairing;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedIndexTools;

/// <summary>
/// Verifies what a repeat of a publish answers when the receipt that is kept under its plan is valid JSON and holds
/// text that nothing can decode.
/// </summary>
[Property("Boundary", "Contract")]
[Property("Requirement", "request-pipeline")]
public sealed class DamagedPublishReceiptTests
{
    private const string Tool = "index_publish";

    /// <summary>
    /// The repeat is refused as a failure of the storage on this PC, with a receipt and with a stated outcome, and
    /// nobody is asked.
    /// </summary>
    /// <param name="before">The member of the kept receipt whose text is damaged, with the start of its value.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments("\"difference\":\"")]
    [Arguments("\"address\":\"")]
    [Arguments("\"kind\":\"")]
    [EpicRequirement("REQ-C28")]
    public async Task Publish_KeptReceiptHoldsHalfOfASurrogatePair_IsRefusedAsAStorageFailure(string before, CancellationToken cancellationToken)
    {
        // Arrange
        string plan = TransferSamples.Plan().ToText();
        var kept = new InMemoryPublishReceipts();
        await using (IndexPublishingSession first = await IndexPublishingSession.StartAsync(new ScriptedIndexPairing(), kept, cancellationToken, "accept"))
        {
            await first.CallAsync(Tool, new { plan }, cancellationToken);
        }

        (string under, IndexPublishReceipt receipt) = kept.Kept.Single();
        var damaged = new InMemoryPublishReceipts();
        await damaged.KeepAsync(under, receipt.Text.Replace(before, before + "\\ud800", StringComparison.Ordinal), cancellationToken);
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(ScriptedIndexPairing.AfterThePublish(), damaged,
            cancellationToken, "accept");

        // Act
        CallToolResult result = await session.CallAsync(Tool, new { plan }, cancellationToken);

        // Assert
        await Assert.That(damaged.Kept[under].Text).Contains("\\ud800");
        JsonObject refusal = IndexRequestDoor.ReceiptOf(result);
        await Assert.That(result.IsError is true).IsTrue().Because(refusal.ToJsonString());
        await Assert.That((refusal["code"]!.GetValue<string>(), refusal["retry"]!.GetValue<string>())).IsEqualTo(("storage_unavailable", "refresh"));
        await Assert.That(refusal["next"]!.GetValue<string>()).StartsWith("Run index_publish_preview");
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(result);
        await Assert.That((kind, writeOutcome)).IsEqualTo(("Unavailable", "Rejected"));
        await Assert.That(session.Questions).IsEmpty();
    }
}
