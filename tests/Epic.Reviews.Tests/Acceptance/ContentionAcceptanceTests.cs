using Epic.Reviews.Contracts;
using Epic.Testing;
using Xunit;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class ContentionAcceptanceTests
{
    /// <summary>
    /// After a real busy result, the same verdict must reconcile to the winner's original receipt.
    /// </summary>
    /// <param name="verdict">Each production terminal verdict.</param>
    /// <param name="status">The winning status.</param>
    /// <param name="findingCount">The winning Finding count.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-CONTENTION")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_SameVerdictAfterRealContention_ReplaysWinner(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        await using var held = await HeldDecision.CreateAsync(verdict);
        await held.ObserveBusyAsync(verdict);
        FlagDecisionReceipt winner = await held.CompleteAsync();
        await held.Scenario.RestartAsync();

        FlagDecisionReceipt replay = await held.Scenario.DecideAsync("contended", verdict, "Contender");

        Assert.Equal(winner, replay);
        Assert.Equal("Decision reviewer", replay.DecidedBy);
        await DecisionAssertions.TerminalAsync(held.Scenario, replay, status, findingCount);
    }

    /// <summary>
    /// After a real busy result, an opposing verdict must conflict and leave the winner's durable state unchanged.
    /// </summary>
    /// <param name="winnerVerdict">The held writer's verdict.</param>
    /// <param name="contenderVerdict">The opposing verdict used after the writer is released.</param>
    /// <param name="status">The winning status.</param>
    /// <param name="findingCount">The winning Finding count.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Conflicting), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-CONTENTION")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_OppositeVerdictAfterRealContention_PreservesWinner(FlagVerdict winnerVerdict, FlagVerdict contenderVerdict, FlagStatus status, int findingCount)
    {
        await using var held = await HeldDecision.CreateAsync(winnerVerdict);
        await held.ObserveBusyAsync(contenderVerdict);
        FlagDecisionReceipt winner = await held.CompleteAsync();
        await held.Scenario.RestartAsync();

        FlagDecisionConflictException error = await Assert.ThrowsAsync<FlagDecisionConflictException>(() =>
            held.Scenario.DecideAsync("contended", contenderVerdict, "Contender"));

        Assert.Contains("'contended'", error.Message, StringComparison.Ordinal);
        await DecisionAssertions.TerminalAsync(held.Scenario, winner, status, findingCount);
    }
}
