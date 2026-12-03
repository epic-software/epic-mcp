using Epic.Reviews.Contracts;
using Epic.Testing;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class ContentionAcceptanceTests
{
    private readonly DecisionProbe _probe = new();
    private Task<ReviewsScenario> Sut => ReviewsScenario.CreateAsync(_probe.Install);

    [Test]
    [Arguments(FlagVerdict.Accepted, FlagVerdict.Accepted)]
    [Arguments(FlagVerdict.Dismissed, FlagVerdict.Dismissed)]
    [Arguments(FlagVerdict.Accepted, FlagVerdict.Dismissed)]
    [Arguments(FlagVerdict.Dismissed, FlagVerdict.Accepted)]
    [EpicRequirement("BR-REVIEW-CONTENTION")]
    [EpicRequirement("BR-REVIEW-RECOVERY")]
    public async Task DecideAsync_ConcurrentVerdicts_ReconcileTheWinner(FlagVerdict first, FlagVerdict second)
    {
        // Arrange
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _probe.BeforeCommit = async token => { loaded.TrySetResult(); await release.Task.WaitAsync(token); };
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("contended");

        // Act
        Task<FlagDecisionReceipt> delayed = scenario.DecideAsync("contended", first);

        // Assert
        try
        {
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10), scenario.Token);
            _probe.BeforeCommit = null;
            FlagDecisionReceipt winner = await scenario.DecideAsync("contended", second, "Contender");
            release.TrySetResult();
            if (first == second)
            {
                await Assert.That(await delayed).IsEqualTo(winner);
            }
            else
            {
                await Assert.That(() => delayed).ThrowsExactly<FlagDecisionConflictException>();
            }

            await scenario.RestartAsync();
            await Assert.That(await scenario.DecideAsync("contended", second)).IsEqualTo(winner);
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
