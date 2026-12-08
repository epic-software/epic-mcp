using Epic.Workspace.Contracts;

namespace Epic.Workspace;

/// <summary>
/// Serializes checkout mutations within the host and retains failed background operations for polling.
/// </summary>
public sealed class CheckoutOperations : IAsyncDisposable, IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<(Guid WorkspaceId, string Name), Entry> _entries = [];
    private bool _disposed;

    /// <summary>
    /// Starts a host-owned operation once per workspace and checkout name.
    /// </summary>
    /// <param name="workspaceId">The workspace the checkout belongs to.</param>
    /// <param name="checkoutName">The checkout name the operation holds until it ends.</param>
    /// <param name="state">What the operation does: <see cref="CheckoutOperationStatus.Linking"/> or <see cref="CheckoutOperationStatus.Cloning"/>.</param>
    /// <param name="work">The work, cancelled when the host stops.</param>
    /// <returns>The state of the started operation, or of the one that already runs for this name.</returns>
    /// <exception cref="WorkspaceWorktreeException">A foreground mutation holds the checkout name.</exception>
    public CheckoutOperationState Start(Guid workspaceId, string checkoutName, CheckoutOperationStatus state, Func<CancellationToken, Task> work)
    {
        (Guid, string) key = Key(workspaceId, checkoutName);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_entries.TryGetValue(key, out Entry? entry) && !entry.Failed)
            {
                // A foreground mutation holds the name without a state to poll.
                return entry.Published ?? throw Busy();
            }

            var pending = new CheckoutOperationState(checkoutName, state);
            var task = Task.Run(() => CompleteAsync(key, pending, work));
            _entries[key] = new(pending, task);
            return pending;
        }
    }

    /// <summary>
    /// Runs one foreground mutation while refusing competing operations against the same checkout.
    /// </summary>
    public async Task<T> RunAsync<T>(Guid workspaceId, string checkoutName, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        (Guid, string) key = Key(workspaceId, checkoutName);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource linked;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_entries.TryGetValue(key, out Entry? entry) && !entry.Failed)
            {
                throw Busy();
            }

            linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken);
            _entries[key] = new(null, completion.Task);
        }

        using (linked)
        {
            try
            {
                return await work(linked.Token);
            }
            finally
            {
                lock (_gate)
                {
                    _entries.Remove(key);
                    completion.SetResult();
                }
            }
        }
    }

    /// <summary>
    /// Gives a polling caller the pending clones and their last failures for one workspace.
    /// </summary>
    public CheckoutOperationState[] Snapshot(Guid workspaceId)
    {
        lock (_gate)
        {
            return [.. _entries.Where(entry => entry.Key.WorkspaceId == workspaceId)
                .Select(entry => entry.Value.Published).OfType<CheckoutOperationState>()
                .OrderBy(entry => entry.CheckoutName, StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// Stops all Git operations and waits for their cleanup before returning.
    /// </summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// Cancels host-owned work and waits for outstanding checkout operations to release their resources.
    /// </summary>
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
            pending = [.. _entries.Values.Select(entry => entry.Task)];
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(pending).ConfigureAwait(false);
        _stop.Dispose();
    }

    private async Task CompleteAsync((Guid, string) key, CheckoutOperationState pending, Func<CancellationToken, Task> work)
    {
        string? failure = null;
        try
        {
            await work(_stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is WorkspaceWorktreeException or WorkspaceSetupException or WorkspaceStorageException)
        {
            failure = error.Message;
        }
        catch (Exception)
        {
            // A background failure must settle polling without exposing exceptions or unobserved tasks to the host.
            failure = "The checkout operation failed. Refresh the repository list and try again.";
        }

        lock (_gate)
        {
            if (failure is null)
            {
                _entries.Remove(key);
            }
            else
            {
                _entries[key] = new(pending with { State = CheckoutOperationStatus.Failed, Error = failure }, Task.CompletedTask);
            }
        }
    }

    private static WorkspaceWorktreeException Busy() => new("A checkout operation is already running. Wait for it to finish and try again.");

    private static (Guid, string) Key(Guid workspaceId, string name) =>
        (workspaceId, OperatingSystem.IsWindows() ? name.ToUpperInvariant() : name);

    // A foreground mutation holds its checkout name without a published state: nothing polls for it.
    private sealed record Entry(CheckoutOperationState? Published, Task Task)
    {
        internal bool Failed => Published is { State: CheckoutOperationStatus.Failed };
    }
}

/// <summary>
/// Reports an in-flight checkout or its most recent safe failure.
/// </summary>
/// <param name="CheckoutName">The catalog name used to correlate this operation with the eventual checkout.</param>
/// <param name="State">What the operation is doing, or that its most recent attempt failed.</param>
/// <param name="Error">The reason the most recent attempt failed, when available.</param>
public sealed record CheckoutOperationState(string CheckoutName, CheckoutOperationStatus State, string? Error = null);

/// <summary>
/// Tells what a host-owned checkout operation is doing, or that its most recent attempt failed.
/// </summary>
public enum CheckoutOperationStatus
{
    /// <summary>
    /// A repository is being cloned and will be assigned to the workspace when the clone is complete.
    /// </summary>
    Linking,

    /// <summary>
    /// The missing managed clone of an assigned repository is being replaced.
    /// </summary>
    Cloning,

    /// <summary>
    /// The most recent attempt failed. The state stays until the next attempt for the same checkout name.
    /// </summary>
    Failed
}
