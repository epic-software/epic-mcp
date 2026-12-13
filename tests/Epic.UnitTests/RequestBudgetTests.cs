using Epic.Mcp;
using Epic.Requests;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that the budget of the effect of one request is drawn once, and that no caller is told it was drawn
/// before a draw was accepted, also when two callers draw at the same moment.
/// </summary>
[Property("Requirement", "request-pipeline")]
public sealed class RequestBudgetTests
{
    // How long the tests wait for something that must happen. It only passes when the budget is broken.
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(30);

    // How long a caller gets to return too early. A budget that keeps its promise always uses this time up.
    private static readonly TimeSpan s_grace = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// A draw that is refused drew nothing, so the next call draws again. A draw that is accepted is the one draw of
    /// the request: a call after it does nothing.
    /// </summary>
    [Test]
    public async Task Draw_AfterARefusedDraw_DrawsAgainAndThenNoMore()
    {
        // Arrange
        var calls = 0;
        var sut = new RequestBudget(() =>
        {
            if (++calls == 1)
            {
                throw new Spent();
            }
        });

        // Act
        Spent? first = RefusalOf(sut);
        Spent? second = RefusalOf(sut);
        Spent? third = RefusalOf(sut);

        // Assert
        await Assert.That((first is not null, second is null, third is null)).IsEqualTo((true, true, true));
        await Assert.That(calls).IsEqualTo(2);
    }

    /// <summary>
    /// A second caller that draws while the draw of the first is not decided yet waits for that decision. When the
    /// first draw is accepted, the second caller returns without a draw of its own. When the first draw is refused,
    /// the second caller draws itself and gets that answer: it is never told that the budget was drawn while no draw
    /// was accepted.
    /// </summary>
    /// <remarks>
    /// Events say how far each caller is, and every wait has an end, so a budget that never asks the draw, or that
    /// never lets a caller go, fails the test in place of hanging it. The first draw is let go whatever happens. That
    /// the second caller waits cannot be seen from outside, so it gets a short time to return too early: a budget that
    /// makes it wait never does, however slow the machine is.
    /// </remarks>
    /// <param name="accepted">Whether the budget accepts a draw.</param>
    /// <param name="draws">How often the budget must have been asked.</param>
    [Test]
    [Arguments(false, 2)]
    [Arguments(true, 1)]
    public async Task Draw_WhileAnotherDrawIsNotDecided_WaitsForThatDecision(bool accepted, int draws)
    {
        // Arrange
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Not disposed: after a failed test a caller may still wait on it, and it holds nothing that must be released.
        var release = new ManualResetEventSlim();
        var calls = 0;
        var sut = new RequestBudget(() =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                // The first draw stays undecided until the test lets it go.
                entered.SetResult();
                if (!release.Wait(s_limit))
                {
                    throw new TimeoutException("The test did not let the first draw go.");
                }
            }

            if (!accepted)
            {
                throw new Spent();
            }
        });
        bool returnedBeforeTheDecision;
        Task<Spent?> first;
        Task<Spent?> second;

        // Act
        try
        {
            first = OnItsOwnThread(() => RefusalOf(sut));
            // The first caller ends without having entered the draw when the budget does not ask it.
            await Task.WhenAny(entered.Task, first).WaitAsync(s_limit);
            await Assert.That(entered.Task.IsCompleted).IsTrue().Because("the first caller must ask the budget");
            second = OnItsOwnThread(() =>
            {
                called.SetResult();
                return RefusalOf(sut);
            });
            await called.Task.WaitAsync(s_limit);
            returnedBeforeTheDecision = await Task.WhenAny(second, Task.Delay(s_grace)) == second;
        }
        finally
        {
            release.Set();
        }

        Spent? firstRefusal = await first.WaitAsync(s_limit);
        Spent? secondRefusal = await second.WaitAsync(s_limit);

        // Assert
        await Assert.That(returnedBeforeTheDecision).IsFalse().Because("the second caller must not return while the draw of the first is not decided");
        await Assert.That((firstRefusal is not null, secondRefusal is not null)).IsEqualTo((!accepted, !accepted));
        await Assert.That(calls).IsEqualTo(draws);
    }

    // A draw blocks its thread, so each caller gets a thread that no other test needs.
    private static Task<Spent?> OnItsOwnThread(Func<Spent?> call) =>
        Task.Factory.StartNew(call, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    // The refusal that a draw ends with, or null for a draw that returns.
    private static Spent? RefusalOf(RequestBudget budget)
    {
        try
        {
            budget.Draw();
            return null;
        }
        catch (Spent refusal)
        {
            return refusal;
        }
    }

    private sealed class Spent() : Exception("The budget is spent."), IBudgetRefusal;
}
