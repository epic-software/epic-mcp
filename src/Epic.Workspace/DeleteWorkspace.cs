using System.Collections.Concurrent;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Coordinates approval, checkout quarantine, and the workspace purge without depending on the UI transport.
/// </summary>
public sealed class DeleteWorkspace(IWorkspaceDeletionStore store, IWorkspaceCheckoutFiles files, IWorkspaceDeletionFiles deletionFiles,
    IRepositoryWorktreeReader reader, TimeProvider clock) : IWorkspaceDeletionManagement
{
    private const int MaximumApprovals = 1024;
    private static readonly TimeSpan s_approvalLifetime = TimeSpan.FromMinutes(5);
    private static readonly StringComparer s_pathComparer = StringComparer.FromComparison(WorkspaceLayout.NameComparison);
    private readonly ConcurrentDictionary<Guid, Approval> _approvals = new();

    /// <summary>
    /// Reports the scoped deletion operations without exposing their manifests.
    /// </summary>
    public WorkspaceDeletionStatus[] Pending(bool canCheckout) => store.Pending()
        .Where(item => !item.RequiresCheckout || canCheckout).Select(Describe).ToArray();

    /// <summary>
    /// Reads the durable outcome of the exact admitted operation.
    /// </summary>
    public WorkspaceDeletionStatus Status(Guid workspaceId, Guid operationId, bool canCheckout)
    {
        WorkspaceDeletionJournal journal = RequireOperation(workspaceId, operationId);
        RequireCheckout(journal.RequiresCheckout, canCheckout);
        return Describe(journal);
    }

    /// <summary>
    /// Reads which data the dialog will ask the user to confirm.
    /// </summary>
    public async Task<WorkspaceDeletionPreview> PreviewAsync(Guid workspaceId, bool canCheckout, CancellationToken cancellationToken)
    {
        WorkspaceDeletionSnapshot snapshot = RequireSnapshot(workspaceId, includeImpact: true, cancellationToken);
        Plan plan = await InspectAsync(snapshot, canCheckout, cancellationToken).ConfigureAwait(false);
        DateTimeOffset now = clock.GetUtcNow();
        foreach (KeyValuePair<Guid, Approval> expired in _approvals.Where(item => item.Value.Expires <= now))
        {
            _approvals.TryRemove(expired);
        }

        string? blocker = plan.Blocker;
        Guid? receipt = null;
        if (blocker is null)
        {
            if (_approvals.Count < MaximumApprovals)
            {
                receipt = Guid.NewGuid();
                _approvals[receipt.Value] = new Approval(workspaceId, now + s_approvalLifetime, snapshot.Revision, plan);
            }
            else
            {
                blocker = "Too many deletion previews are open. Wait for them to expire and try again.";
            }
        }

        return new(snapshot.Name, snapshot.Counts, plan.Checkouts.SelectMany(checkout => checkout.Paths).ToArray(),
            plan.Checkouts.SelectMany(checkout => checkout.Report.LocalWork.Select(work => $"{checkout.Name}: {work}")).ToArray(),
            blocker, receipt, snapshot.HasUncertainPublications);
    }

    /// <summary>
    /// Executes the exact plan approved in the dialog or reconciles a durably admitted request.
    /// </summary>
    public async Task<WorkspaceDeletionStatus> DeleteAsync(Guid workspaceId, Guid operationId, bool retry, bool canCheckout,
        CancellationToken cancellationToken)
    {
        WorkspaceDeletionJournal? retained = store.Find(workspaceId, operationId);
        if (retained is not null)
        {
            RequireCheckout(retained.RequiresCheckout, canCheckout);
            if (retained.Settled)
            {
                return Settled(retained);
            }

            using IDisposable recovery = store.Acquire(workspaceId);
            return Resume(RequireOperation(workspaceId, operationId));
        }

        if (retry)
        {
            throw OperationUnavailable();
        }
        if (!_approvals.TryGetValue(operationId, out Approval? approved) || approved.WorkspaceId != workspaceId
            || approved.Expires <= clock.GetUtcNow())
        {
            throw Stale("Preview this workspace again before deleting it.");
        }

        using IDisposable exclusion = store.Acquire(workspaceId);
        // The same receipt can be confirmed again after a lost response.
        if (store.Find(workspaceId, operationId) is { } admitted)
        {
            RequireCheckout(admitted.RequiresCheckout, canCheckout);
            return Resume(admitted);
        }

        WorkspaceDeletionSnapshot snapshot = RequireSnapshot(workspaceId, includeImpact: false, cancellationToken);
        if (snapshot.Blocker is not null)
        {
            throw Conflict(snapshot.Blocker);
        }
        if (snapshot.Revision != approved.Revision)
        {
            throw Stale("The workspace data changed after the preview.");
        }

        bool requiresCheckout = approved.Plan.Checkouts.Length != 0;
        RequireCheckout(requiresCheckout, canCheckout);
        Plan current = await InspectAsync(snapshot, canCheckout, cancellationToken).ConfigureAwait(false);
        if (current.Blocker is not null || !current.Matches(approved.Plan))
        {
            throw Stale(current.Blocker ?? "The workspace checkouts changed after the preview. Preview the workspace again.");
        }

        var journal = new WorkspaceDeletionJournal(workspaceId, operationId, snapshot.Folder, current.LayoutIdentity,
            requiresCheckout, false, []);
        try
        {
            store.Begin(snapshot, journal, approved.Expires, cancellationToken);
            _approvals.TryRemove(operationId, out _);
            await StageAsync(journal, current, cancellationToken).ConfigureAwait(false);
            store.Purge(journal, cancellationToken);
        }
        catch (Exception error) when (IsRecoveryFailure(error) || error is OperationCanceledException)
        {
            WorkspaceDeletionJournal? outcome = store.Find(workspaceId, operationId);
            if (outcome is not null)
            {
                if (outcome.Committed)
                {
                    return Resume(outcome);
                }

                Restore(outcome);
                if (error is not OperationCanceledException)
                {
                    throw Restored("Epic restored the workspace after the deletion failed.", error);
                }
            }
            throw;
        }

        return Resume(RequireOperation(workspaceId, operationId));
    }

    /// <summary>
    /// Reconciles pending operations when a host starts, keeping failures available for a later retry.
    /// </summary>
    public void Recover(Action<Exception> report)
    {
        try
        {
            store.PruneSettled();
            foreach (WorkspaceDeletionJournal journal in store.Pending())
            {
                try
                {
                    using IDisposable exclusion = store.Acquire(journal.WorkspaceId);
                    if (store.Find(journal.WorkspaceId, journal.OperationId) is { Settled: false } current)
                    {
                        Restore(current);
                    }
                }
                catch (Exception error) when (IsRecoveryFailure(error))
                {
                    report(error);
                }
            }
        }
        catch (Exception error) when (IsRecoveryFailure(error))
        {
            report(error);
        }
    }


    private async Task StageAsync(WorkspaceDeletionJournal journal, Plan plan, CancellationToken cancellationToken)
    {
        if (plan.Checkouts.Length == 0)
        {
            return;
        }

        WorkspaceLayout layout = RequireLayout(journal);
        var moves = new List<CheckoutDeletionIntent>();
        foreach (Checkout checkout in plan.Checkouts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using IDisposable gate = files.AcquireMutation(layout, checkout.Name);
            ICheckoutQuarantine? quarantine = await deletionFiles.StageAsync(layout, checkout.Name,
                checkout.Paths[1..], async planned =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Checkout? latest = await InspectCheckoutAsync(layout, checkout.Name, allowCheckout: true, cancellationToken).ConfigureAwait(false);
                    if (latest is null || latest.Report.OutsideWorktrees.Length != 0
                        || !string.Equals(latest.Report.Fingerprint, checkout.Report.Fingerprint, StringComparison.Ordinal)
                        || !latest.Paths.SequenceEqual(checkout.Paths, s_pathComparer) || planned.Length != checkout.Paths.Length)
                    {
                        return false;
                    }

                    moves.Add(new(journal.OperationId, journal.WorkspaceId, checkout.Name, layout.Folder, planned));
                    store.RetainMoves(journal with { Moves = moves.ToArray() });
                    return true;
                }, checkout.Report.Directories, move => VerifyMoveAsync(checkout, move, cancellationToken)).ConfigureAwait(false);
            if (quarantine is null)
            {
                throw Conflict("A checkout changed after the preview. Preview the workspace again.");
            }
        }
    }

    private async Task VerifyMoveAsync(Checkout checkout, CheckoutDirectoryMove move, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireUnprotected(move.Original);
        string main = checkout.Paths[0];
        RepositoryWorktreeLocation[] current = await reader.LocationsAsync(main, cancellationToken).ConfigureAwait(false);
        var approvedPaths = checkout.Targets.Select(item => item.Path).ToHashSet(s_pathComparer);
        if (current.Length != approvedPaths.Count || !approvedPaths.SetEquals(current.Select(item => item.Path))
            || current.FirstOrDefault(item => s_pathComparer.Equals(item.Path, move.Original)) is not { Missing: false } target
            || checkout.Targets.Where(item => item.Missing).Any(item => !deletionFiles.IsAbsent(item.Path)))
        {
            throw Conflict("Git worktree registrations changed after the preview.");
        }

        CheckoutDeletionInspection verified = await reader.InspectDeletionAsync(main, [target], removingRepository: false,
            cancellationToken).ConfigureAwait(false);
        if (!verified.PathFingerprints.TryGetValue(move.Original, out string? fingerprint)
            || !checkout.Report.PathFingerprints.TryGetValue(move.Original, out string? expected)
            || !string.Equals(fingerprint, expected, StringComparison.Ordinal))
        {
            throw Conflict("A checkout changed after the preview. Preview the workspace again.");
        }
    }

    private void RequireUnprotected(string path)
    {
        if (store.ProtectsPath(path))
        {
            throw Conflict("The managed checkout contains Epic installation storage. Move the installation database before deleting this workspace.");
        }
    }

    private async Task<Plan> InspectAsync(WorkspaceDeletionSnapshot snapshot, bool canCheckout, CancellationToken cancellationToken)
    {
        if (snapshot.Blocker is not null)
        {
            return new(null, [], snapshot.Blocker);
        }

        if (snapshot.CheckoutNames.Length == 0 || snapshot.Folder is null)
        {
            return new(null, [], null);
        }

        WorkspaceLayout layout = WorkspaceLayout.TryCreate(snapshot.Folder)
            ?? throw Conflict("Epic could not verify the layout of the managed checkouts.");
        var checkouts = new List<Checkout>();
        string? identity = null;
        foreach (string name in snapshot.CheckoutNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Checkout? checkout = await InspectCheckoutAsync(layout, name, canCheckout, cancellationToken).ConfigureAwait(false);
            if (checkout is null)
            {
                continue;
            }

            identity ??= files.LayoutIdentity(layout);
            checkouts.Add(checkout);
            if (checkout.Report.OutsideWorktrees.Length != 0)
            {
                return new(identity, checkouts.ToArray(), $"Resolve outside worktrees for {name} before deleting the workspace.");
            }
        }

        return new(identity, checkouts.ToArray(), null);
    }

    private async Task<Checkout?> InspectCheckoutAsync(WorkspaceLayout layout, string name, bool allowCheckout, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadCheckoutAsync(layout, name, allowCheckout, cancellationToken).ConfigureAwait(false);
        }
        catch (RepositoryChangesException error)
        {
            throw new WorkspaceDeletionException(WorkspaceDeletionFailure.Conflict, error.Message, error);
        }
    }

    private async Task<Checkout?> ReadCheckoutAsync(WorkspaceLayout layout, string name, bool allowCheckout, CancellationToken cancellationToken)
    {
        if (!deletionFiles.HasCheckoutEntry(layout, name))
        {
            return null;
        }

        string path = layout.MainCheckoutPath(name);
        RequireCheckout(required: true, allowCheckout);
        if (!files.IsManagedCheckout(layout, path))
        {
            throw Conflict($"Epic could not verify the managed checkout {name}.");
        }
        if (files.WorktreeRemovalJournalPath(layout, name) is not null)
        {
            throw Conflict($"Resolve the pending worktree removal for {name} before deleting the workspace.");
        }

        RepositoryWorktreeLocation[] locations = await reader.LocationsAsync(path, cancellationToken).ConfigureAwait(false);
        RepositoryWorktreeLocation[] targets = [.. locations.Where(item =>
            RepositorySelection.NameEquals(path, item.Path) || files.IsManagedWorktree(layout, name, item.Path))];
        if (targets.Length == 0 || targets[0].Missing || !RepositorySelection.NameEquals(path, targets[0].Path))
        {
            throw Conflict($"Epic could not verify Git's main checkout for {name}.");
        }

        foreach (RepositoryWorktreeLocation target in targets)
        {
            RequireUnprotected(target.Path);
            if (target.Missing && !deletionFiles.IsAbsent(target.Path))
            {
                throw Conflict($"Epic could not verify an occupied worktree for {name}. Restore or resolve its Git registration before deleting the workspace.");
            }
        }

        CheckoutDeletionInspection report = await reader.InspectDeletionAsync(path, targets, removingRepository: true,
            cancellationToken).ConfigureAwait(false);
        return new(name, targets.Where(item => !item.Missing).Select(item => item.Path).ToArray(), targets, report);
    }

    private WorkspaceDeletionStatus Resume(WorkspaceDeletionJournal journal)
    {
        if (journal.Settled)
        {
            return Settled(journal);
        }
        try
        {
            Restore(journal);
        }
        catch (Exception error) when (journal.Committed && IsRecoveryFailure(error))
        {
            return new(journal.WorkspaceId, journal.OperationId, Committed: true, CleanupPending: true, CleanupError: error.Message);
        }
        return Settled(journal with { Settled = true });
    }

    private void Restore(WorkspaceDeletionJournal journal)
    {
        if (journal.Moves.Length != 0)
        {
            WorkspaceLayout layout = RequireLayout(journal);
            IEnumerable<CheckoutDeletionIntent> moves = journal.Committed ? journal.Moves : journal.Moves.Reverse();
            foreach (CheckoutDeletionIntent move in moves)
            {
                try
                {
                    using IDisposable gate = files.AcquireMutation(layout, move.CheckoutName);
                    files.RecoverQuarantine(layout, move with { Released = journal.Committed });
                }
                catch (Exception error) when (error is WorkspaceWorktreeException or IOException or UnauthorizedAccessException)
                {
                    throw new WorkspaceWorktreeException($"Epic could not recover the managed checkout {move.CheckoutName}. Check its folder and try again.", error);
                }
            }
        }
        store.Settle(journal);
    }

    private WorkspaceLayout RequireLayout(WorkspaceDeletionJournal journal)
    {
        var layout = WorkspaceLayout.TryCreate(journal.Folder);
        return layout is not null && string.Equals(files.LayoutIdentity(layout), journal.LayoutIdentity, StringComparison.Ordinal)
            ? layout
            : throw Conflict("Restore the original workspace folder before retrying cleanup.");
    }

    private static WorkspaceDeletionStatus Describe(WorkspaceDeletionJournal journal) =>
        new(journal.WorkspaceId, journal.OperationId, journal.Committed, CleanupPending: journal.Committed && !journal.Settled,
            RecoveryPending: !journal.Committed && !journal.Settled);

    private static WorkspaceDeletionStatus Settled(WorkspaceDeletionJournal journal) => journal.Committed
        ? Describe(journal)
        : throw Restored("Epic restored the checkouts from the interrupted deletion. Preview the workspace again.");

    private WorkspaceDeletionJournal RequireOperation(Guid workspaceId, Guid operationId) =>
        store.Find(workspaceId, operationId) ?? throw OperationUnavailable();

    private WorkspaceDeletionSnapshot RequireSnapshot(Guid workspaceId, bool includeImpact, CancellationToken cancellationToken) =>
        store.Snapshot(workspaceId, includeImpact, cancellationToken)
        ?? throw new WorkspaceDeletionException(WorkspaceDeletionFailure.Unavailable, "This workspace is not available on this Epic host.");

    private static void RequireCheckout(bool required, bool allowed)
    {
        if (required && !allowed)
        {
            throw new WorkspaceDeletionException(WorkspaceDeletionFailure.CheckoutForbidden, "Removing managed checkouts requires workspace checkout permission.");
        }
    }

    private static WorkspaceDeletionException Conflict(string message) => new(WorkspaceDeletionFailure.Conflict, message);

    private static WorkspaceDeletionException Stale(string message) => new(WorkspaceDeletionFailure.StaleApproval, message);

    private static WorkspaceDeletionException Restored(string message, Exception? cause = null) =>
        new(WorkspaceDeletionFailure.Restored, message, cause);

    private static WorkspaceDeletionException OperationUnavailable() =>
        new(WorkspaceDeletionFailure.Unavailable, "This deletion operation is unavailable on this Epic host.");

    private static bool IsRecoveryFailure(Exception error) => error is WorkspaceDeletionException or WorkspaceWorktreeException
        or RepositoryChangesException or WorkspaceStorageException or IOException or UnauthorizedAccessException;

    private sealed record Checkout(string Name, string[] Paths, RepositoryWorktreeLocation[] Targets, CheckoutDeletionInspection Report);

    private sealed record Plan(string? LayoutIdentity, Checkout[] Checkouts, string? Blocker)
    {
        internal bool Matches(Plan other) => string.Equals(LayoutIdentity, other.LayoutIdentity, StringComparison.Ordinal)
            && Checkouts.Length == other.Checkouts.Length
            && Checkouts.Zip(other.Checkouts).All(pair => string.Equals(pair.First.Name, pair.Second.Name, StringComparison.Ordinal)
                && string.Equals(pair.First.Report.Fingerprint, pair.Second.Report.Fingerprint, StringComparison.Ordinal)
                && pair.First.Paths.SequenceEqual(pair.Second.Paths, s_pathComparer));
    }

    private sealed record Approval(Guid WorkspaceId, DateTimeOffset Expires, long Revision, Plan Plan);
}
