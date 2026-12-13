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
    /// <param name="accepted">Whether the budget accepts a draw.</param>
    /// <param name="draws">How often the budget must have been asked.</param>
    [Test]
    [Arguments(false, 2)]
    [Arguments(true, 1)]
    public async Task Draw_WhileAnotherDrawIsNotDecided_WaitsForThatDecision(bool accepted, int draws)
    {
        // Arrange
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var calls = 0;
        var sut = new RequestBudget(() =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                // The first draw stays undecided until the test lets it go.
                entered.Set();
                release.Wait();
            }

            if (!accepted)
            {
                throw new Spent();
            }
        });
        Spent? firstRefusal = null;
        Spent? secondRefusal = null;
        var first = new Thread(() => firstRefusal = RefusalOf(sut));
        var second = new Thread(() => secondRefusal = RefusalOf(sut));
        first.Start();
        entered.Wait();

        // Act
        second.Start();
        // The second caller either returns before the first draw is decided, which is the fault, or it waits for
        // that decision. Both are states that the test observes: it does not let time pass in place of them.
        bool settled = SpinWait.SpinUntil(() => !second.IsAlive || second.ThreadState.HasFlag(ThreadState.WaitSleepJoin),
            TimeSpan.FromMinutes(1));
        bool returnedBeforeTheDecision = !second.IsAlive;
        release.Set();
        first.Join();
        second.Join();

        // Assert
        await Assert.That(settled).IsTrue();
        await Assert.That(returnedBeforeTheDecision).IsFalse().Because("the second caller must not return while the draw of the first is not decided");
        await Assert.That((firstRefusal is not null, secondRefusal is not null)).IsEqualTo((!accepted, !accepted));
        await Assert.That(calls).IsEqualTo(draws);
    }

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
