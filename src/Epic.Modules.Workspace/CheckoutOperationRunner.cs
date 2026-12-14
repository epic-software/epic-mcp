using Epic.Workspace;

namespace Epic.Modules.Workspace;

/// <summary>
/// Owns the checkout work of this host process: runs the work that outlives a request, and stops and
/// awaits all of it when the host shuts down.
/// </summary>
/// <remarks>
/// The runner judges nothing. <see cref="CheckoutOperations"/> admits the work before it arrives here and
/// settles its outcome inside it, so a shutdown that waits for the work also waits for that outcome to be
/// stored. Each process gets a new <see cref="HostId"/>. Safe for concurrent calls.
/// </remarks>
internal sealed class CheckoutOperationRunner : ICheckoutOperationScheduler, IAsyncDisposable, IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<Task> _running = [];
    private bool _disposed;

    /// <inheritdoc/>
    public Guid HostId { get; } = Guid.NewGuid();

    /// <inheritdoc/>
    public void Start(Func<CancellationToken, Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Track(Task.Run(() => work(_stop.Token)));
        }
    }

    /// <inheritdoc/>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource linked;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken);
            Track(completion.Task);
        }

        using (linked)
        {
            try
            {
                return await work(linked.Token).ConfigureAwait(false);
            }
            finally
            {
                completion.SetResult();
            }
        }
    }

    /// <summary>
    /// Stops all checkout work and waits until it has released its resources.
    /// </summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// Cancels the running work and waits for every operation to end, so no Git process outlives the host.
    /// </summary>
    /// <returns>Completion when no work is running any more. A second call returns at once.</returns>
    public async ValueTask DisposeAsync()
    {
        Task[] pending;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            pending = [.. _running];
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        // Work settles its own outcome. A fault that escaped it must not keep the host from stopping.
        await Task.WhenAll(pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
    }

    // Called under the gate. Finished work is forgotten here, so the set holds only what a shutdown must await.
    private void Track(Task task)
    {
        _ = _running.RemoveWhere(finished => finished.IsCompleted);
        _ = _running.Add(task);
    }
}
