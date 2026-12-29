using Epic.Modules.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Pins how the host runs checkout work: work outlives its request until the host stops, and a stopping host waits for all of it.
/// </summary>
[Property("Requirement", "workspace-repository-checkout-tools")]
public sealed class CheckoutOperationRunnerTests
{
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Started work gets the token of the host, which a shutdown cancels.
    /// </summary>
    [Test]
    public async Task Start_Work_RunsWithATokenThatDisposeCancels(CancellationToken cancellationToken)
    {
        var runner = new CheckoutOperationRunner();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool cancelled = false;

        runner.Start(async token =>
        {
            started.SetResult(token);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
        });
        CancellationToken given = await started.Task.WaitAsync(s_patience, cancellationToken);
        await Assert.That(given.IsCancellationRequested).IsFalse();
        await Task.Run(runner.Dispose, CancellationToken.None).WaitAsync(s_patience, cancellationToken);

        await Assert.That(cancelled).IsTrue();
    }

    /// <summary>
    /// A shutdown returns only after the work has ended, also when the work ends slowly or faults.
    /// </summary>
    [Test]
    public async Task Dispose_RunningAndFaultingWork_WaitsForBothWithoutThrowing(CancellationToken cancellationToken)
    {
        var runner = new CheckoutOperationRunner();
        var slowCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var faultCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSlow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFault = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var faultReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Start(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            slowCanceled.SetResult();
            await releaseSlow.Task;
            slowEnded.SetResult();
        });
        runner.Start(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            faultCanceled.SetResult();
            await releaseFault.Task;
            faultReached.SetResult();
            throw new InvalidOperationException("The work escaped its own settlement.");
        });
        runner.Start(_ => throw new InvalidOperationException("The work faulted before the shutdown."));
        Task<(bool SlowEnded, bool FaultReached)> shutdown = Task.Run(() =>
        {
            runner.Dispose();
            return (SlowEnded: slowEnded.Task.IsCompletedSuccessfully, FaultReached: faultReached.Task.IsCompletedSuccessfully);
        }, CancellationToken.None);

        try
        {
            await Task.WhenAll(slowCanceled.Task, faultCanceled.Task).WaitAsync(s_patience, cancellationToken);
            releaseSlow.SetResult();
            await slowEnded.Task.WaitAsync(s_patience, cancellationToken);
            await Assert.That(shutdown.IsCompleted).IsFalse();
        }
        finally
        {
            releaseSlow.TrySetResult();
            releaseFault.SetResult();
            await shutdown.WaitAsync(s_patience, CancellationToken.None);
        }

        (bool SlowEnded, bool FaultReached) completed = await shutdown;
        await Assert.That(completed.SlowEnded).IsTrue();
        await Assert.That(completed.FaultReached).IsTrue();
    }

    /// <summary>
    /// A host that is stopping takes no new work.
    /// </summary>
    [Test]
    public async Task StartAndRunAsync_AfterDispose_ThrowObjectDisposedException()
    {
        var runner = new CheckoutOperationRunner();
        bool ran = false;
        await runner.DisposeAsync();

        await Assert.That(() => runner.Start(_ =>
        {
            ran = true;
            return Task.CompletedTask;
        })).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(() => runner.RunAsync(_ =>
        {
            ran = true;
            return Task.FromResult(1);
        }, CancellationToken.None)).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(ran).IsFalse();
    }

    /// <summary>
    /// Work within a request returns its result to the request.
    /// </summary>
    [Test]
    public async Task RunAsync_Work_ReturnsTheResult(CancellationToken cancellationToken)
    {
        await using var runner = new CheckoutOperationRunner();

        string actual = await runner.RunAsync(_ => Task.FromResult("done"), cancellationToken);

        await Assert.That(actual).IsEqualTo("done");
    }

    /// <summary>
    /// Cancelling the request cancels the token of its work.
    /// </summary>
    [Test]
    public async Task RunAsync_RequestCancelled_CancelsTheWorkToken(CancellationToken cancellationToken)
    {
        await using var runner = new CheckoutOperationRunner();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<int> run = runner.RunAsync(async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return 1;
        }, request.Token);
        await started.Task.WaitAsync(s_patience, cancellationToken);
        await request.CancelAsync();

        await Assert.That(() => run.WaitAsync(s_patience, cancellationToken)).Throws<OperationCanceledException>();
    }

    /// <summary>
    /// A shutdown cancels the token of work within a request and waits until that work has ended.
    /// </summary>
    [Test]
    public async Task RunAsync_Dispose_CancelsTheWorkTokenAndWaitsForTheWork(CancellationToken cancellationToken)
    {
        var runner = new CheckoutOperationRunner();
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<bool> run = runner.RunAsync(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            canceled.SetResult();
            await release.Task;
            return token.IsCancellationRequested;
        }, cancellationToken);
        Task shutdown = runner.DisposeAsync().AsTask();

        try
        {
            await canceled.Task.WaitAsync(s_patience, cancellationToken);
            await Assert.That(shutdown.IsCompleted).IsFalse();
        }
        finally
        {
            release.SetResult();
            await shutdown.WaitAsync(s_patience, CancellationToken.None);
        }

        bool workTokenWasCanceled = await run.WaitAsync(s_patience, cancellationToken);
        await Assert.That(workTokenWasCanceled).IsTrue();
    }

    /// <summary>
    /// A second shutdown does not wait again for work that the first one waits for.
    /// </summary>
    [Test]
    public async Task Dispose_SecondCall_ReturnsAtOnce(CancellationToken cancellationToken)
    {
        var runner = new CheckoutOperationRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Start(async _ =>
        {
            started.SetResult();
            // The work ignores its token, so the first shutdown waits until the test releases it.
            await release.Task;
        });
        await started.Task.WaitAsync(s_patience, cancellationToken);
        Task first = runner.DisposeAsync().AsTask();

        ValueTask second = runner.DisposeAsync();
        bool secondCompleted = second.IsCompleted;
        bool firstCompleted = first.IsCompleted;
        release.SetResult();
        await first.WaitAsync(s_patience, cancellationToken);
        await second;

        await Assert.That(secondCompleted).IsTrue();
        await Assert.That(firstCompleted).IsFalse();
        await Assert.That(runner.Dispose).ThrowsNothing();
    }

    /// <summary>
    /// Each host process identifies itself with a new identity.
    /// </summary>
    [Test]
    public async Task HostId_TwoRunners_AreDifferentAndNotEmpty()
    {
        await using var first = new CheckoutOperationRunner();
        await using var second = new CheckoutOperationRunner();

        Guid actual = first.HostId;

        await Assert.That(actual).IsNotEqualTo(Guid.Empty);
        await Assert.That(second.HostId).IsNotEqualTo(Guid.Empty);
        await Assert.That(actual).IsNotEqualTo(second.HostId);
        await Assert.That(first.HostId).IsEqualTo(actual);
    }
}
