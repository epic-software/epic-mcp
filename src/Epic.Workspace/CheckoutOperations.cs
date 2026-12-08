using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Admits one operation per checkout name of a workspace across every host that shares the database, and
/// reports the links and clones that run or failed.
/// </summary>
/// <remarks>
/// An admitted operation is retained as a <see cref="CheckoutOperation"/>, so another host sees it and
/// refuses a competing one. While the work runs, its lease is renewed every <see cref="RenewInterval"/>.
/// A host that stops without ending its operations leaves them abandoned: the next operation in that
/// workspace removes them, together with what their clones left on disk. The class holds no state of its
/// own and is safe for concurrent calls.
/// </remarks>
/// <param name="store">Retains the operations of a workspace and decides between competing writes.</param>
/// <param name="files">Removes the staging folder of an abandoned clone.</param>
/// <param name="scheduler">The host process, which owns the running work and stops it at shutdown.</param>
/// <param name="clock">The time that leases and retained failures are measured with.</param>
public sealed class CheckoutOperations(IWorkspaceCheckoutStore store, IWorkspaceCheckoutFiles files,
    ICheckoutOperationScheduler scheduler, TimeProvider clock)
{
    /// <summary>
    /// How often a running operation renews its lease: a quarter of <see cref="CheckoutOperation.Lease"/>,
    /// so three renewals in a row can fail before the checkout name is free.
    /// </summary>
    public static TimeSpan RenewInterval { get; } = CheckoutOperation.Lease / 4;

    /// <summary>
    /// Admits a link or a clone and lets the host run it after the request has returned.
    /// </summary>
    /// <param name="workspaceId">The workspace the checkout belongs to.</param>
    /// <param name="checkoutName">The checkout name the operation holds until it ends.</param>
    /// <param name="kind"><see cref="CheckoutOperationKind.Link"/> or <see cref="CheckoutOperationKind.Clone"/>.</param>
    /// <param name="subject">What is cloned. A second request of the same kind, name and subject follows the running operation.</param>
    /// <param name="work">The work, given its operation. Its token is cancelled when the host stops or the lease is lost.</param>
    /// <param name="cancellationToken">Stops admission. The host owns the work once it is admitted.</param>
    /// <returns>The state of the admitted operation, or of the one that runs the same request already, on this host or another.</returns>
    /// <exception cref="WorkspaceWorktreeException">A host works on this checkout name with another request.</exception>
    /// <exception cref="WorkspaceStorageException">The operation could not be retained.</exception>
    /// <exception cref="ObjectDisposedException">The host is stopping.</exception>
    /// <remarks>
    /// A failure of the work is retained as the state <see cref="CheckoutOperationStatus.Failed"/> until the
    /// next operation takes the name. When the host stops, the operation ends without a failure.
    /// </remarks>
    public CheckoutOperationState Start(Guid workspaceId, string checkoutName, CheckoutOperationKind kind, string subject,
        Func<CheckoutOperation, CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        Reservation reservation = Reserve(workspaceId, checkoutName, kind, subject, cancellationToken);
        if (!reservation.Joined)
        {
            try
            {
                scheduler.Start(stop => SettleAsync(reservation, work, stop));
            }
            catch (ObjectDisposedException)
            {
                // The admission removed the abandoned operations already, so their staging folders go here or never.
                RemoveAbandonedClones(reservation);
                End(reservation.Operation, null);
                throw;
            }
        }

        return new(reservation.Operation.CheckoutName, Running(reservation.Operation.Kind));
    }

    /// <summary>
    /// Runs one change within its request while every host refuses a competing operation on the same checkout name.
    /// </summary>
    /// <typeparam name="T">What the change returns.</typeparam>
    /// <param name="workspaceId">The workspace the checkout belongs to.</param>
    /// <param name="checkoutName">The checkout name the change holds until it returns.</param>
    /// <param name="work">The change. Its token is cancelled with the request, when the host stops, or when the lease is lost.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>What the change returned.</returns>
    /// <exception cref="WorkspaceWorktreeException">A host works on this checkout name, or another host took the name over while the change ran.</exception>
    /// <exception cref="WorkspaceStorageException">The change could not be retained.</exception>
    /// <exception cref="ObjectDisposedException">The host is stopping.</exception>
    /// <remarks>A change retains no failure: its caller gets the exception. It also takes over the name of a failed link or clone.</remarks>
    public async Task<T> RunAsync<T>(Guid workspaceId, string checkoutName, Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        Reservation reservation = Reserve(workspaceId, checkoutName, CheckoutOperationKind.Change, null, cancellationToken);
        try
        {
            // The name is freed inside the work, so a host that waits for its work at shutdown also waits for that.
            return await scheduler.RunAsync(async stop =>
            {
                try
                {
                    return await HeldAsync(reservation, work, stop).ConfigureAwait(false);
                }
                finally
                {
                    End(reservation.Operation, null);
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            RemoveAbandonedClones(reservation);
            End(reservation.Operation, null);
            throw;
        }
    }

    /// <summary>
    /// Gives a polling caller the running links and clones of one workspace and their last failures, from every host.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The states by <see cref="Published"/>. Empty for a workspace that is unknown or outside the host's workspace limit.</returns>
    /// <exception cref="WorkspaceStorageException">The operations cannot be read.</exception>
    public CheckoutOperationState[] Snapshot(Guid workspaceId, CancellationToken cancellationToken) =>
        Published(store.Read(reader => reader.Operations(workspaceId), cancellationToken), clock.GetUtcNow());

    /// <summary>
    /// Projects retained operations to what a caller follows.
    /// </summary>
    /// <param name="operations">The retained operations of one workspace.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// One state per link or clone that runs or failed, ordered by checkout name. A change, an abandoned
    /// operation and a failure past its retention are left out.
    /// </returns>
    public static CheckoutOperationState[] Published(IEnumerable<CheckoutOperation> operations, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(operations);
        return [.. operations
            .Where(operation => operation.Kind != CheckoutOperationKind.Change && !operation.IsStale(now))
            .Select(operation => new CheckoutOperationState(operation.CheckoutName,
                operation.HasFailed ? CheckoutOperationStatus.Failed : Running(operation.Kind), operation.Failure))
            .OrderBy(state => state.CheckoutName, StringComparer.Ordinal)];
    }

    // One write decides between this request and whatever is retained for the name, on this host or another.
    private Reservation Reserve(Guid workspaceId, string checkoutName, CheckoutOperationKind kind, string? subject,
        CancellationToken cancellationToken) => store.Write(writer =>
        {
            DateTimeOffset now = clock.GetUtcNow();
            CheckoutOperation[] retained = writer.Operations(workspaceId);
            string key = CheckoutOperation.NameKey(checkoutName);
            CheckoutOperation? named = retained.FirstOrDefault(operation => operation.CheckoutNameKey == key);
            if (named is not null)
            {
                CheckoutAdmission admission = named.Admit(kind, subject, now);
                if (admission == CheckoutAdmission.Refuse)
                {
                    throw new WorkspaceWorktreeException("A checkout operation is already running. Wait for it to finish and try again.");
                }

                if (admission == CheckoutAdmission.Join)
                {
                    return new Reservation(named, true, null, []);
                }
            }

            // The name is free. Operations that nothing depends on any more leave together with the one that held it.
            CheckoutOperation[] ended = [.. retained.Where(operation => ReferenceEquals(operation, named) || operation.IsStale(now))];
            foreach (CheckoutOperation operation in ended)
            {
                writer.Remove(operation);
            }

            var begun = CheckoutOperation.Begin(workspaceId, checkoutName, kind, subject, scheduler.HostId, now);
            writer.Save(begun);

            // Only a link or a clone whose host stopped can have left a staging folder: a failed one removed its own.
            Guid[] abandoned = [.. ended.Where(operation => !operation.HasFailed && operation.Kind != CheckoutOperationKind.Change)
                .Select(operation => operation.Id)];
            WorkspaceLayout? layout = abandoned.Length == 0 ? null : writer.Find(workspaceId)?.Workspace.Layout;
            return new Reservation(begun, false, layout, abandoned);
        }, cancellationToken);

    private async Task SettleAsync(Reservation reservation, Func<CheckoutOperation, CancellationToken, Task> work, CancellationToken stop)
    {
        CheckoutOperation operation = reservation.Operation;
        string? failure = null;
        try
        {
            _ = await HeldAsync(reservation, async token =>
            {
                await work(operation, token).ConfigureAwait(false);
                return true;
            }, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host stops. The operation ends without a failure, so the checkout is what it was before.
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

        End(operation, failure);
    }

    // Runs the work while its lease is renewed, and stops it when another host took the name over.
    private async Task<T> HeldAsync<T>(Reservation reservation, Func<CancellationToken, Task<T>> work, CancellationToken stop)
    {
        RemoveAbandonedClones(reservation);
        using var held = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Task renewal = RenewAsync(reservation.Operation, held);
        try
        {
            return await work(held.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (held.IsCancellationRequested && !stop.IsCancellationRequested)
        {
            // Only a lost lease cancels the work before the request or the host does.
            throw new WorkspaceWorktreeException("Another Epic host took over this checkout. Refresh the repository list and try again.");
        }
        finally
        {
            await held.CancelAsync().ConfigureAwait(false);
            await renewal.ConfigureAwait(false);
        }
    }

    // Removing a folder twice is harmless: the second time it is gone.
    private void RemoveAbandonedClones(Reservation reservation)
    {
        if (reservation.Layout is { } layout)
        {
            foreach (Guid abandoned in reservation.Abandoned)
            {
                files.RemoveStagedClone(layout, abandoned);
            }
        }
    }

    private async Task RenewAsync(CheckoutOperation operation, CancellationTokenSource held)
    {
        try
        {
            while (true)
            {
                await Task.Delay(RenewInterval, clock, held.Token).ConfigureAwait(false);
                if (!Renew(operation, held.Token))
                {
                    await held.CancelAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The work ended, or the request or the host stopped it.
        }
    }

    // False when the operation is no longer retained as running: another host took the name after the lease ran out.
    private bool Renew(CheckoutOperation operation, CancellationToken cancellationToken)
    {
        try
        {
            return store.Write(writer =>
            {
                if (Retained(writer, operation) is not { } mine)
                {
                    return false;
                }

                mine.Renew(clock.GetUtcNow());
                writer.Save(mine);
                return true;
            }, cancellationToken);
        }
        catch (WorkspaceStorageException)
        {
            // The database was busy or away. The lease allows for missed renewals, so the next one tries again.
            return true;
        }
    }

    // Ends the operation only while it is still this one: a name that another host took over is theirs.
    private void End(CheckoutOperation operation, string? failure)
    {
        try
        {
            _ = store.Write(writer =>
            {
                if (Retained(writer, operation) is not { } mine)
                {
                    return false;
                }

                if (failure is null)
                {
                    writer.Remove(mine);
                }
                else
                {
                    mine.Fail(failure, clock.GetUtcNow());
                    writer.Save(mine);
                }

                return true;
            }, CancellationToken.None);
        }
        catch (WorkspaceStorageException)
        {
            // The operation stays retained without renewal. Its lease runs out, and the name is free again.
        }
    }

    private static CheckoutOperation? Retained(IWorkspaceCheckoutReader reader, CheckoutOperation operation) =>
        reader.Operations(operation.WorkspaceId).FirstOrDefault(retained => retained.Id == operation.Id && !retained.HasFailed);

    private static CheckoutOperationStatus Running(CheckoutOperationKind kind) =>
        kind == CheckoutOperationKind.Link ? CheckoutOperationStatus.Linking : CheckoutOperationStatus.Cloning;

    // What one admission decided: the operation to run or to follow, and the staging folders of abandoned clones to remove first.
    private sealed record Reservation(CheckoutOperation Operation, bool Joined, WorkspaceLayout? Layout, Guid[] Abandoned);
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
    /// The most recent attempt failed. The state stays until the next operation takes the same checkout
    /// name, or until <see cref="CheckoutOperation.FailureRetention"/> has passed.
    /// </summary>
    Failed
}
