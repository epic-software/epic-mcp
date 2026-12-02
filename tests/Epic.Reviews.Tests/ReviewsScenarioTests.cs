using Xunit;

namespace Epic.Reviews.Tests;

public sealed class ReviewsScenarioTests
{
    [Fact]
    public async Task DatabasePreparationDoesNotConsumeOperationDeadline()
    {
        await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync(
            timeout: TimeSpan.FromMilliseconds(10),
            arrangeDatabase: (_, token) => Task.Delay(TimeSpan.FromMilliseconds(150), token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Task.Delay(TimeSpan.FromSeconds(5), scenario.Token));
    }
}
