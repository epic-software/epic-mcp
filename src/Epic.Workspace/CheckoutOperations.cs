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
    private const string StagingUnavailable = "Epic could not clean the original clone staging folder. Restore its workspace folder or remove the staged files, then retry.";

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
    /// <param name="expectedLayout">The layout already used to plan a clone, when supplied.</param>
    /// <returns>The state of the admitted operation, or of the one that runs the same request already, on this host or another.</returns>
    /// <exception cref="WorkspaceWorktreeException">A host works on this checkout name with another request.</exception>
    /// <exception cref="WorkspaceStorageException">The operation could not be retained.</exception>
    /// <exception cref="ObjectDisposedException">The host is stopping.</exception>
    /// <remarks>
    /// A failure of the work is retained as the state <see cref="CheckoutOperationStatus.Failed"/> until the
    /// next operation takes the name. When the host stops, the operation ends without a failure.
    /// </remarks>
    public CheckoutOperationState Start(Guid workspaceId, string checkoutName, CheckoutOperationKind kind, string subject,
        Func<CheckoutOperation, CancellationToken, Task> work, CancellationToken cancellationToken, WorkspaceLayout? expectedLayout = null) =>
        Start(workspaceId, checkoutName, kind, _ => subject, work, cancellationToken, expectedLayout);

    internal CheckoutOperationState Start(Guid workspaceId, string checkoutName, CheckoutOperationKind kind,
        Func<IWorkspaceCheckoutWriter, string> admit, Func<CheckoutOperation, CancellationToken, Task> work,
        CancellationToken cancellationToken, WorkspaceLayout? expectedLayout)
    {
        ArgumentNullException.ThrowIfNull(work);
        Reservation reservation = Reserve(workspaceId, checkoutName, kind, cancellationToken, expectedLayout,
            uncertain => scheduler.Start(stop => ReconcileAdmissionAsync(uncertain, work, stop)), admit);
        if (!reservation.Joined)
        {
            try
            {
                scheduler.Start(stop => SettleAsync(reservation, work, stop));
            }
            catch (ObjectDisposedException)
            {
                End(reservation.Operation, null);
                throw;
            }
        }

        return State(reservation.Operation);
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
    public Task<T> RunAsync<T>(Guid workspaceId, string checkoutName, Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        return RunReservedAsync(workspaceId, checkoutName, (_, token) => work(token), cancellationToken);
    }

    /// <summary>
    /// Passes a caller the reservation needed to fence its checkout publication and assignment.
    /// </summary>
    internal async Task<T> RunReservedAsync<T>(Guid workspaceId, string checkoutName, Func<CheckoutOperation, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken, WorkspaceLayout? expectedLayout = null)
    {
        Reservation reservation = Reserve(workspaceId, checkoutName, CheckoutOperationKind.Change, cancellationToken, expectedLayout,
            onUncertain: uncertain => scheduler.Start(stop => ReconcileAdmissionAsync(uncertain, null, stop)));
        try
        {
            // The name is freed inside the work, so a host that waits for its work at shutdown also waits for that.
            return await scheduler.RunAsync(async stop =>
            {
                try
                {
                    return await HeldAsync(reservation, token => work(reservation.Operation, token), stop).ConfigureAwait(false);
                }
                finally
                {
                    End(reservation.Operation, null);
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            End(reservation.Operation, null);
            throw;
        }
    }

    /// <summary>
    /// Publishes a staged clone while the caller still owns the reservation and layout.
    /// </summary>
    internal void PublishClone(CheckoutOperation operation, WorkspaceLayout expected, Action publish, CancellationToken cancellationToken) =>
        WriteHeld(operation, expected, _ =>
        {
            publish();
            return true;
        }, cancellationToken);

    /// <summary>
    /// Commits a checkout decision under the same fence as the filesystem publication.
    /// </summary>
    internal T WriteHeld<T>(CheckoutOperation operation, WorkspaceLayout expected, Func<IWorkspaceCheckoutWriter, T> write,
        CancellationToken cancellationToken, string? refusal = null) =>
        store.Write(writer =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Retained(writer, operation)?.Holds(clock.GetUtcNow()) != true
                || !string.Equals(writer.Find(operation.WorkspaceId)?.Workspace.Folder, expected.Folder, StringComparison.Ordinal)
                || !string.Equals(operation.LayoutIdentity, files.LayoutIdentity(expected), StringComparison.Ordinal))
            {
                throw new WorkspaceWorktreeException(refusal ?? "The checkout reservation or workspace folder changed before publication.");
            }

            return write(writer);
        }, cancellationToken);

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
            .Select(State)
            .OrderBy(state => state.CheckoutName, StringComparer.Ordinal)];
    }

    // The deciding write uses the current claim, even when cleanup required releasing the writer.
    private Reservation Reserve(Guid workspaceId, string checkoutName, CheckoutOperationKind kind,
        CancellationToken cancellationToken, WorkspaceLayout? expectedLayout = null, Action<Reservation>? onUncertain = null,
        Func<IWorkspaceCheckoutWriter, string>? admit = null)
    {
        var operationId = Guid.NewGuid();
        Reservation? attempted = null;
        try
        {
            // The common case still needs just one transaction. A stale claim stays in place
            // while we wait for its filesystem lock and remove its stage outside SQLite.
            return store.Write(writer => ReserveCore(writer, null), cancellationToken) switch
            {
                Reservation ready => ready,
                Recovery pending => TakeOver(pending)
            };
        }
        catch (WorkspaceStorageException error) when (error.OutcomeUnknown && attempted is { Joined: false })
        {
            bool? retained = IsRetained(attempted.Operation, CancellationToken.None);
            if (retained is null)
            {
                try
                {
                    onUncertain?.Invoke(attempted);
                }
                catch (ObjectDisposedException)
                {
                    // The host is shutting down. An unconfirmed reservation expires at the retained deadline.
                }
            }

            if (retained != true)
            {
                throw;
            }

            return attempted;
        }

        Reservation TakeOver(Recovery pending)
        {
            CheckoutOperation previous = pending.Operation;
            WorkspaceLayout? original = OriginalLayout(previous, pending.Layout);
            using IDisposable? gate = original is null ? null : files.AcquireMutation(original, previous.CheckoutName);
            store.Read(reader =>
            {
                pending.Check(reader.Operations(workspaceId), reader.Find(workspaceId)?.Workspace.Layout, clock.GetUtcNow());
                return true;
            }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!CleanupStage(previous, original))
            {
                throw new WorkspaceWorktreeException(StagingUnavailable);
            }

            return store.Write(writer => ReserveCore(writer, pending), cancellationToken) switch
            {
                Reservation ready => ready,
                Recovery => throw new WorkspaceWorktreeException(StagingUnavailable)
            };
        }

        AdmissionResult ReserveCore(IWorkspaceCheckoutWriter writer, Recovery? cleaned)
        {
            DateTimeOffset now = clock.GetUtcNow();
            WorkspaceLayout? layout = writer.Find(workspaceId)?.Workspace.Layout;
            if (expectedLayout is not null && !string.Equals(layout?.Folder, expectedLayout.Folder, StringComparison.Ordinal))
            {
                throw new WorkspaceWorktreeException("The workspace folder changed. Refresh the repository list and try again.");
            }

            CheckoutOperation[] retained = writer.Operations(workspaceId);
            string key = CheckoutOperation.NameKey(checkoutName);
            CheckoutOperation? named = retained.FirstOrDefault(operation => operation.CheckoutNameKey == key);
            if (cleaned is not null)
            {
                cleaned.Check(retained, layout, now);
            }
            else if (named is not null && !named.Holds(now) && (!named.HasFailed || named.Folder is not null))
            {
                return new Recovery(named, layout);
            }

            // Admission may mutate provider bindings. Run it only in the deciding write.
            string? subject = admit?.Invoke(writer);
            if (kind == CheckoutOperationKind.Link && retained.Any(operation => operation.Kind == kind
                && operation.CheckoutNameKey != key && operation.Subject == subject && (operation.Holds(now) || operation.Folder is not null)))
            {
                throw new WorkspaceWorktreeException("This provider repository already has a Link under another checkout name. Retry it using the reserved name.");
            }

            if (named is not null)
            {
                CheckoutAdmission admission = named.Admit(kind, subject, now);
                if (admission == CheckoutAdmission.Refuse)
                {
                    throw new WorkspaceWorktreeException("A checkout operation is already running. Wait for it to finish and try again.");
                }

                if (admission == CheckoutAdmission.Join)
                {
                    return new Reservation(named, true, layout);
                }

                writer.Remove(named);
            }

            foreach (CheckoutOperation stale in retained.Where(operation => operation != named && operation.Folder is null
                && operation.HasFailed && operation.IsStale(now)))
            {
                writer.Remove(stale);
            }

            // Only work after admission counts against the new lease.
            string? identity = layout is null ? null : files.LayoutIdentity(layout);
            var begun = CheckoutOperation.Begin(workspaceId, checkoutName, kind, subject, scheduler.HostId, clock.GetUtcNow(),
                operationId, layout?.Folder, identity);
            writer.Save(begun);
            attempted = new Reservation(begun, false, layout);
            return attempted;
        }
    }

    private bool? IsRetained(CheckoutOperation operation, CancellationToken cancellationToken)
    {
        try
        {
            return store.Read(reader => Retained(reader, operation)?.Holds(clock.GetUtcNow()) == true, cancellationToken);
        }
        catch (WorkspaceStorageException)
        {
            return null;
        }
    }

    private async Task ReconcileAdmissionAsync(Reservation reservation, Func<CheckoutOperation, CancellationToken, Task>? work,
        CancellationToken stop)
    {
        CheckoutOperation operation = reservation.Operation;
        try
        {
            while (operation.Holds(clock.GetUtcNow()))
            {
                stop.ThrowIfCancellationRequested();
                switch (IsRetained(operation, stop))
                {
                    case true when work is not null:
                        await SettleAsync(reservation, work, stop).ConfigureAwait(false);
                        return;
                    case true:
                        End(operation, null);
                        return;
                    case false:
                        return;
                    case null:
                        await Task.Delay(TimeSpan.FromSeconds(1), clock, stop).ConfigureAwait(false);
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // A later host can claim the checkout once this reservation expires.
        }
    }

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
        TimeSpan remaining = reservation.Operation.Heartbeat + CheckoutOperation.Lease - clock.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            throw new WorkspaceWorktreeException("The checkout reservation expired before the operation could run.");
        }

        using var lease = new CancellationTokenSource(remaining, clock);
        using var held = CancellationTokenSource.CreateLinkedTokenSource(stop, lease.Token);
        Task renewal = RenewAsync(reservation.Operation, lease, held.Token);
        try
        {
            held.Token.ThrowIfCancellationRequested();
            using IDisposable? gate = reservation.Layout is { } layout
                ? files.AcquireMutation(layout, reservation.Operation.CheckoutName)
                : null;
            held.Token.ThrowIfCancellationRequested();
            if (reservation.Layout is { } retainedLayout)
            {
                if (!string.Equals(reservation.Operation.LayoutIdentity, files.LayoutIdentity(retainedLayout), StringComparison.Ordinal))
                {
                    throw new WorkspaceWorktreeException("The workspace folder changed before the operation could run.");
                }

                RecoverDeletions(reservation.Operation.WorkspaceId, retainedLayout, reservation.Operation.CheckoutNameKey, held.Token);
                files.RecoverWorktreeRemoval(retainedLayout, reservation.Operation.CheckoutName);
            }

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

    /// <summary>
    /// Restores or completes quarantines left by an interrupted host before the workspace is used again.
    /// </summary>
    public void RecoverWorkspace(Guid workspaceId, Action<Exception> report, CancellationToken cancellationToken)
    {
        (WorkspaceLayout? layout, CheckoutDeletionIntent[] pending) = store.Read(reader =>
        {
            CheckoutDeletionIntent[] deletions = reader.Deletions(workspaceId);
            return (deletions.Length == 0 ? null : reader.Find(workspaceId)?.Workspace.Layout, deletions);
        }, cancellationToken);
        if (layout is null)
        {
            return;
        }

        foreach (CheckoutDeletionIntent deletion in pending.DistinctBy(intent => CheckoutOperation.NameKey(intent.CheckoutName)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using IDisposable gate = files.AcquireMutation(layout, deletion.CheckoutName);
                RecoverDeletions(workspaceId, layout, CheckoutOperation.NameKey(deletion.CheckoutName), cancellationToken);
            }
            catch (Exception error) when (error is WorkspaceWorktreeException or WorkspaceStorageException or IOException or UnauthorizedAccessException)
            {
                report(error);
            }
        }
    }

    private void RecoverDeletions(Guid workspaceId, WorkspaceLayout layout, string checkoutNameKey, CancellationToken cancellationToken)
    {
        CheckoutDeletionIntent[] pending = store.Read(reader => reader.Deletions(workspaceId), cancellationToken);
        foreach (CheckoutDeletionIntent deletion in pending.Where(intent => CheckoutOperation.NameKey(intent.CheckoutName) == checkoutNameKey))
        {
            cancellationToken.ThrowIfCancellationRequested();
            files.RecoverQuarantine(layout, deletion);
            store.Write(writer =>
            {
                writer.RemoveDeletion(deletion);
                return true;
            }, cancellationToken);
        }
    }

    private WorkspaceLayout? OriginalLayout(CheckoutOperation operation, WorkspaceLayout? current)
    {
        WorkspaceLayout? original = WorkspaceLayout.TryCreate(operation.Folder) ?? current;
        if (operation.LayoutIdentity is not { } identity || MatchesLayout(original, identity))
        {
            return original;
        }

        // A moved workspace can still point at the same physical directory.
        return MatchesLayout(current, identity) ? current : throw new WorkspaceWorktreeException(StagingUnavailable);
    }

    private bool MatchesLayout(WorkspaceLayout? layout, string identity)
    {
        try
        {
            return layout is not null && string.Equals(files.LayoutIdentity(layout), identity, StringComparison.Ordinal);
        }
        catch (WorkspaceWorktreeException)
        {
            return false;
        }
    }

    private bool CleanupStage(CheckoutOperation operation, WorkspaceLayout? layout)
    {
        if (operation.Kind == CheckoutOperationKind.Change || layout is null)
        {
            return true;
        }

        return (operation.LayoutIdentity is null || MatchesLayout(layout, operation.LayoutIdentity))
            && files.RemoveStagedClone(layout, operation.Id);
    }

    private async Task RenewAsync(CheckoutOperation operation, CancellationTokenSource lease, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(RenewInterval, clock, cancellationToken).ConfigureAwait(false);
                if (Renew(operation, cancellationToken) is not { } confirmed)
                {
                    continue;
                }

                TimeSpan remaining = confirmed - clock.GetUtcNow();
                if (remaining <= TimeSpan.Zero)
                {
                    await lease.CancelAsync().ConfigureAwait(false);
                    return;
                }

                lease.CancelAfter(remaining);
            }
        }
        catch (OperationCanceledException)
        {
            // The work ended, or the request, lease or host stopped it.
        }
    }

    // A failed renewal gives no evidence that the lease was extended.
    private DateTimeOffset? Renew(CheckoutOperation operation, CancellationToken cancellationToken)
    {
        try
        {
            return store.Write<DateTimeOffset?>(writer =>
            {
                DateTimeOffset now = clock.GetUtcNow();
                if (Retained(writer, operation) is not { } mine || !mine.Holds(now))
                {
                    return now;
                }

                mine.Renew(now);
                writer.Save(mine);
                return now + CheckoutOperation.Lease;
            }, cancellationToken);
        }
        catch (WorkspaceStorageException)
        {
            return null;
        }
    }

    private IDisposable? TryLockStage(CheckoutOperation operation, WorkspaceLayout layout)
    {
        try
        {
            return files.AcquireMutation(layout, operation.CheckoutName);
        }
        catch (WorkspaceWorktreeException)
        {
            // The next admission can clean the retained stage. Polling still needs the worker's failure now.
            return null;
        }
    }

    // Ends the operation only while it is still this one: a name that another host took over is theirs.
    private void End(CheckoutOperation operation, string? failure)
    {
        try
        {
            var layout = WorkspaceLayout.TryCreate(operation.Folder);
            bool needsCleanup = operation.Kind != CheckoutOperationKind.Change && layout is not null;
            using IDisposable? gate = needsCleanup && layout is not null && (operation.LayoutIdentity is null || MatchesLayout(layout, operation.LayoutIdentity))
                ? TryLockStage(operation, layout) : null;
            if (needsCleanup && !store.Read(reader => Retained(reader, operation) is not null, CancellationToken.None))
            {
                return;
            }

            bool cleaned = !needsCleanup || (gate is not null && CleanupStage(operation, layout));
            _ = store.Write(writer =>
            {
                if (Retained(writer, operation) is not { } mine)
                {
                    return false;
                }

                if (cleaned)
                {
                    mine.ReleaseLayout();
                }

                if (failure is null && cleaned)
                {
                    writer.Remove(mine);
                }
                else
                {
                    mine.Fail(failure ?? StagingUnavailable, clock.GetUtcNow());
                    writer.Save(mine);
                }

                return true;
            }, CancellationToken.None);
        }
        catch (Exception error) when (error is WorkspaceStorageException or WorkspaceWorktreeException)
        {
            // The operation stays retained without renewal. Its lease runs out, and the name is free again.
        }
    }

    private static CheckoutOperation? Retained(IWorkspaceCheckoutReader reader, CheckoutOperation operation) =>
        reader.Operations(operation.WorkspaceId).FirstOrDefault(retained => retained.Id == operation.Id && !retained.HasFailed);

    private static CheckoutOperationState State(CheckoutOperation operation) => new(operation.CheckoutName,
        operation.HasFailed ? CheckoutOperationStatus.Failed : Running(operation.Kind), operation.Failure,
        operation.Kind == CheckoutOperationKind.Link ? operation.Subject : null);

    private static CheckoutOperationStatus Running(CheckoutOperationKind kind) =>
        kind == CheckoutOperationKind.Link ? CheckoutOperationStatus.Linking : CheckoutOperationStatus.Cloning;

    private closed record class AdmissionResult;

    private sealed record Recovery(CheckoutOperation Operation, WorkspaceLayout? Layout) : AdmissionResult
    {
        /// <summary>
        /// Prevents cleanup or replacement after a renewal, a workspace move or a competing takeover.
        /// </summary>
        internal void Check(CheckoutOperation[] rows, WorkspaceLayout? current, DateTimeOffset now)
        {
            CheckoutOperation? row = rows.FirstOrDefault(candidate => candidate.CheckoutNameKey == Operation.CheckoutNameKey);
            if (row is null || row.Id != Operation.Id || row.HostId != Operation.HostId || row.WorkspaceId != Operation.WorkspaceId
                || row.CheckoutName != Operation.CheckoutName || row.Subject != Operation.Subject
                || row.Heartbeat != Operation.Heartbeat || row.Failure != Operation.Failure || row.Kind != Operation.Kind
                || row.Folder != Operation.Folder || row.LayoutIdentity != Operation.LayoutIdentity || row.Holds(now)
                || current?.Folder != Layout?.Folder)
            {
                throw new WorkspaceWorktreeException("The checkout changed during recovery. Refresh the repository list and try again.");
            }
        }
    }

    private sealed record Reservation(CheckoutOperation Operation, bool Joined, WorkspaceLayout? Layout) : AdmissionResult;
}

/// <summary>
/// Reports an in-flight checkout or its most recent safe failure.
/// </summary>
/// <param name="CheckoutName">The catalog name used to correlate this operation with the eventual checkout.</param>
/// <param name="State">What the operation is doing, or that its most recent attempt failed.</param>
/// <param name="SourceKey">The scoped provider identity for a Link attempt.</param>
/// <param name="Error">The reason the most recent attempt failed, when available.</param>
public sealed record CheckoutOperationState(string CheckoutName, CheckoutOperationStatus State, string? Error = null, string? SourceKey = null);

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
