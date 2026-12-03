namespace Epic.Reviews.Tests;

public sealed class ReviewsScenarioTests
{
    private static Func<TimeSpan, Func<string, CancellationToken, Task>, Task<ReviewsScenario>> Sut =>
        (timeout, arrange) => ReviewsScenario.CreateAsync(timeout: timeout, arrangeDatabase: arrange);

    [Test]
    public async Task DatabasePreparationDoesNotConsumeOperationDeadline()
    {
        // Arrange
        var operationBudget = TimeSpan.FromMilliseconds(10);
        Task Prepare(string path, CancellationToken token) => Task.Delay(TimeSpan.FromMilliseconds(150), token);

        // Act
        await using ReviewsScenario scenario = await Sut(operationBudget, Prepare);
        Func<Task> wait = () => Task.Delay(TimeSpan.FromSeconds(5), scenario.Token);

        // Assert
        await Assert.That(wait).Throws<OperationCanceledException>();
    }
}
