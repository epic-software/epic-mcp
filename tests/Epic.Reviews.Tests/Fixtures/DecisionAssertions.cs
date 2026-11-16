using Epic.Reviews.Contracts;
using Xunit;

namespace Epic.Reviews.Tests;

/// <summary>
/// Keeps durable-state checks consistent while each case owns its command and expected policy.
/// </summary>
internal static class DecisionAssertions
{
    internal static async Task RaisedAsync(ReviewsScenario scenario, string flagId, string revisionId)
    {
        ReviewSnapshot snapshot = await scenario.SnapshotAsync();
        FlagSummary flag = Assert.Single(snapshot.Flags.Items);
        Assert.Equal(flagId, flag.Id);
        Assert.Equal(FlagStatus.Raised, flag.Status);
        Assert.Equal(revisionId, flag.Revision.Id);
        Assert.Null(flag.Decision);
        Assert.Empty(snapshot.Findings.Items);
    }

    internal static async Task TerminalAsync(ReviewsScenario scenario, FlagDecisionReceipt receipt, FlagStatus status, int findingCount)
    {
        ReviewSnapshot snapshot = await scenario.SnapshotAsync();
        FlagSummary flag = Assert.Single(snapshot.Flags.Items);
        Assert.Equal(receipt.FlagId, flag.Id);
        Assert.Equal(status, flag.Status);
        Assert.Equal(receipt, flag.Decision);
        Assert.Equal(findingCount, snapshot.Findings.Items.Length);
        Assert.Equal(receipt.FindingId, snapshot.Findings.Items.SingleOrDefault()?.Id);
    }
}
