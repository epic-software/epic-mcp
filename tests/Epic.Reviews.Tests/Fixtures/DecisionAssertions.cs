using Epic.Reviews.Contracts;

namespace Epic.Reviews.Tests;

/// <summary>
/// Keeps durable-state checks consistent while each case owns its command and expected policy.
/// </summary>
internal static class DecisionAssertions
{
    internal static async Task RaisedAsync(ReviewsScenario scenario, string flagId, string revisionId)
    {
        ReviewSnapshot snapshot = await scenario.SnapshotAsync();
        FlagSummary flag = await Assert.That(snapshot.Flags.Items).HasSingleItem();
        await Assert.That(flag.Id).IsEqualTo(flagId);
        await Assert.That(flag.Status).IsEqualTo(FlagStatus.Raised);
        await Assert.That(flag.Revision.Id).IsEqualTo(revisionId);
        await Assert.That(flag.Decision).IsNull();
        await Assert.That(snapshot.Findings.Items).IsEmpty();
    }

    internal static async Task TerminalAsync(ReviewsScenario scenario, FlagDecisionReceipt receipt, FlagStatus status, int findingCount)
    {
        ReviewSnapshot snapshot = await scenario.SnapshotAsync();
        FlagSummary flag = await Assert.That(snapshot.Flags.Items).HasSingleItem();
        await Assert.That(flag.Id).IsEqualTo(receipt.FlagId);
        await Assert.That(flag.Status).IsEqualTo(status);
        await Assert.That(flag.Decision).IsEqualTo(receipt);
        await Assert.That(snapshot.Findings.Items.Length).IsEqualTo(findingCount);
        await Assert.That(snapshot.Findings.Items.SingleOrDefault()?.Id).IsEqualTo(receipt.FindingId);
    }
}
