using Epic.Reviews.Contracts;
using Epic.Testing;
using Xunit;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class ContentionAcceptanceTests
{
    [Theory]
    [InlineData(FlagVerdict.Accepted, FlagVerdict.Accepted)]
    [InlineData(FlagVerdict.Dismissed, FlagVerdict.Dismissed)]
    [InlineData(FlagVerdict.Accepted, FlagVerdict.Dismissed)]
    [InlineData(FlagVerdict.Dismissed, FlagVerdict.Accepted)]
    [EpicRequirement("BR-REVIEW-CONTENTION")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_ConcurrentVerdicts_ReconcileTheWinner(FlagVerdict first, FlagVerdict second)
    {
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new DecisionProbe { BeforeCommit = async token => { loaded.TrySetResult(); await release.Task.WaitAsync(token); } };
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(probe.Install);
        await scenario.RaiseAsync("contended");
        Task<FlagDecisionReceipt> delayed = scenario.DecideAsync("contended", first);
        try
        {
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            probe.BeforeCommit = null;
            FlagDecisionReceipt winner = await scenario.DecideAsync("contended", second, "Contender");
            release.TrySetResult();
            if (first == second)
            {
                Assert.Equal(winner, await delayed);
            }
            else
            {
                await Assert.ThrowsAsync<FlagDecisionConflictException>(() => delayed);
            }

            await scenario.RestartAsync();
            Assert.Equal(winner, await scenario.DecideAsync("contended", second));
            await DecisionAssertions.TerminalAsync(scenario, winner,
                second == FlagVerdict.Accepted ? FlagStatus.Accepted : FlagStatus.Dismissed,
                second == FlagVerdict.Accepted ? 1 : 0);
        }
        finally
        {
            release.TrySetResult();
            try { await delayed; } catch (FlagDecisionConflictException) when (first != second) { }
        }
    }
}
