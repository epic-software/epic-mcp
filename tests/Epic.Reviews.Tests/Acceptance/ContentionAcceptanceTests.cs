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
    /// <remarks>
    /// <para>Given the first real SQLite writer holds its transaction, a second connection must return Unavailable
    /// with SQLite busy code 5 while the first task remains pending. Release and finish that first writer, then
    /// recreate the provider.</para>
    /// <para>When Contender retries the same verdict, it must receive the winner's complete receipt and original
    /// reviewer, with the expected terminal Finding inventory. The theory covers acceptance/acceptance and
    /// dismissal/dismissal.</para>
    /// <para>The fixture shortens only its connection wait to one second. This proves actual contention and
    /// reconciliation, not the duration or throughput of the production 30-second wait.</para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-CONTENTION")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_SameVerdictAfterRealContention_ReplaysWinner(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        await using HeldDecision held = await HeldDecision.CreateAsync(verdict);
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
    /// <remarks>
    /// <para>Given an opposing contender already observed a real busy result while the first writer was held,
    /// release the winner and recreate the provider. Retrying the opposing verdict must throw
    /// FlagDecisionConflictException naming contended.</para>
    /// <para>The winner's receipt, terminal status and Finding count must remain. Rows cover acceptance winning
    /// over dismissal and dismissal winning over acceptance; an earlier busy result does not authorize replacing
    /// that winning decision.</para>
    /// <para>Both writer tasks are owned and drained by the fixture. No arbitrary sleep is used to infer which
    /// request reached the lock first.</para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(VerdictCases.Conflicting), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-CONTENTION")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_OppositeVerdictAfterRealContention_PreservesWinner(FlagVerdict winnerVerdict, FlagVerdict contenderVerdict, FlagStatus status, int findingCount)
    {
        await using HeldDecision held = await HeldDecision.CreateAsync(winnerVerdict);
        await held.ObserveBusyAsync(contenderVerdict);
        FlagDecisionReceipt winner = await held.CompleteAsync();
        await held.Scenario.RestartAsync();

        FlagDecisionConflictException error = await Assert.ThrowsAsync<FlagDecisionConflictException>(() =>
            held.Scenario.DecideAsync("contended", contenderVerdict, "Contender"));

        Assert.Contains("'contended'", error.Message, StringComparison.Ordinal);
        await DecisionAssertions.TerminalAsync(held.Scenario, winner, status, findingCount);
    }
}
