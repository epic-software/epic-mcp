namespace Epic.Reviews.Tests;

public sealed class ReviewsScenarioTests
{
    [Test]
    public async Task DatabasePreparationDoesNotConsumeOperationDeadline()
    {
        var operationBudget = TimeSpan.FromMilliseconds(10);
        bool setupComplete = false;
        bool startedAfterSetup = false;
        CancellationTokenSource? scheduled = null;
        TimeSpan duration = default;

        async Task Prepare(string path, CancellationToken token)
        {
            await Epic.Testing.TestDatabase.CreateAsync(path, cancellationToken: token);
            setupComplete = true;
        }

        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(timeout: operationBudget, arrangeDatabase: Prepare,
            startBudget: (source, budget) =>
            {
                startedAfterSetup = setupComplete;
                scheduled = source;
                duration = budget;
            });

        await Assert.That(startedAfterSetup).IsTrue();
        await Assert.That(duration).IsEqualTo(operationBudget);
        await Assert.That(scenario.Token.IsCancellationRequested).IsFalse();
        scheduled!.Cancel();
        await Assert.That(scenario.Token.IsCancellationRequested).IsTrue();
    }
}
