using Epic.Workspace;
using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Exercises checkout coordination through controlled tasks without starting Git or using persistent storage.
/// </summary>
[Property("Requirement", "workspace-checkout-operation-lifetime")]
public sealed class CheckoutOperationsTests
{
    /// <summary>
    /// Reuses a pending checkout operation and refuses a foreground write while it runs.
    /// </summary>
    [Test]
    public async Task Start_SameCheckout_ReturnsThePendingOperation(CancellationToken cancellationToken)
    {
        await using var operations = new CheckoutOperations();
        var workspace = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CheckoutOperationState first = operations.Start(workspace, "library", CheckoutOperationStatus.Linking, token =>
        {
            entered.SetResult();
            return release.Task.WaitAsync(token);
        });
        await entered.Task.WaitAsync(cancellationToken);

        CheckoutOperationState repeated = operations.Start(workspace, "library", CheckoutOperationStatus.Cloning,
            _ => throw new InvalidOperationException("A duplicate must not run."));
        await Assert.That(repeated).IsEqualTo(first);
        await Assert.That(async () => await operations.RunAsync(workspace, "library", _ => Task.FromResult(true), cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(operations.Snapshot(Guid.NewGuid())).IsEmpty();
        release.SetResult();
    }

    /// <summary>
    /// Cancels host-owned work during shutdown and waits for the checkout operation to clean up.
    /// </summary>
    [Test]
    public async Task Dispose_BackgroundOperation_CancelsAndWaitsForCleanup(CancellationToken cancellationToken)
    {
        var operations = new CheckoutOperations();
        var workspace = Guid.NewGuid();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleaned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operations.Start(workspace, "library", CheckoutOperationStatus.Linking, async token =>
        {
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            finally
            {
                cleaned.SetResult();
            }
        });

        await started.Task.WaitAsync(cancellationToken);
        await operations.DisposeAsync();

        await Assert.That(cleaned.Task.IsCompletedSuccessfully).IsTrue();
        await Assert.That(operations.Snapshot(workspace)).IsEmpty();
    }
}
