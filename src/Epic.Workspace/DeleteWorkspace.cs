using System.Collections.Concurrent;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Coordinates approval, checkout quarantine, and the workspace purge without depending on the UI transport.
/// </summary>
public sealed class DeleteWorkspace(IWorkspaceDeletionStore store, IWorkspaceCheckoutFiles files, IRepositoryWorktreeReader reader,
    TimeProvider clock)
{
    private static readonly TimeSpan s_approvalLifetime = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<Guid, Approval> _approvals = new();

    /// <summary>
    /// Reports the scoped deletion operations without exposing their manifests.
    /// </summary>
    public WorkspaceDeletionStatus[] Pending(bool canCheckout) => store.Pending()
        .Where(item => !item.RequiresCheckout || canCheckout)
        .Select(item => new WorkspaceDeletionStatus(item.WorkspaceId, item.OperationId, item.Committed)).ToArray();

    /// <summary>
    /// Reads which data the dialog will ask the user to confirm.
    /// </summary>
    public async Task<WorkspaceDeletionPreview> PreviewAsync(Guid workspaceId, bool canCheckout, CancellationToken cancellationToken)
    {
        WorkspaceDeletionSnapshot snapshot = RequireSnapshot(workspaceId, cancellationToken);
        Plan plan = await InspectAsync(snapshot, canCheckout, cancellationToken).ConfigureAwait(false);
        DateTimeOffset now = clock.GetUtcNow();
        foreach (KeyValuePair<Guid, Approval> expired in _approvals.Where(item => item.Value.Expires <= now))
        {
            _approvals.TryRemove(expired);
        }

        Guid? receipt = null;
        if (plan.Blocker is null)
        {
            var approval = new Approval(Guid.NewGuid(), now + s_approvalLifetime, snapshot.Fingerprint, plan);
            _approvals[workspaceId] = approval;
            receipt = approval.Id;
        }

        return new(snapshot.Name, snapshot.Counts, plan.Checkouts.SelectMany(checkout => checkout.Paths).ToArray(),
            plan.Checkouts.SelectMany(checkout => checkout.Report.LocalWork.Select(work => $"{checkout.Name}: {work}")).ToArray(),
            plan.Blocker, receipt);
    }

    /// <summary>
    /// Executes the exact plan approved in the dialog or reconciles a durably admitted request.
    /// </summary>
    public async Task<WorkspaceDeletionStatus> DeleteAsync(Guid workspaceId, Guid operationId, bool retry, bool canCheckout,
        CancellationToken cancellationToken)
    {
        WorkspaceDeletionJournal? retained = Find(workspaceId);
        if (retained is not null)
        {
            RequireCheckout(retained.RequiresCheckout, canCheckout);
            if (retained.OperationId != operationId)
            {
                throw Conflict("A deletion already holds this workspace.");
            }

            using IDisposable recovery = store.Acquire();
            return Resume(Find(workspaceId) is { } currentJournal && currentJournal.OperationId == operationId
                ? currentJournal
                : throw Conflict("The deletion was already reconciled. Refresh Workspaces."));
        }

        WorkspaceDeletionSnapshot snapshot = RequireSnapshot(workspaceId, cancellationToken);
        if (retry || !_approvals.TryGetValue(workspaceId, out Approval? approved) || approved.Id != operationId || approved.Expires <= clock.GetUtcNow())
        {
            throw Conflict("Preview this workspace again before deleting it.");
        }

        if (snapshot.Blocker is not null || !string.Equals(snapshot.Fingerprint, approved.DatabaseFingerprint, StringComparison.Ordinal))
        {
            throw Conflict(snapshot.Blocker ?? "The workspace changed after the preview. Preview it again before deleting it.");
        }

        bool requiresCheckout = approved.Plan.Checkouts.Length != 0;
        RequireCheckout(requiresCheckout, canCheckout);
        using IDisposable exclusion = store.Acquire();
        var journal = new WorkspaceDeletionJournal(workspaceId, operationId, snapshot.Folder, approved.Plan.LayoutIdentity,
            requiresCheckout, false, []);
        try
        {
            store.Begin(snapshot, journal, cancellationToken);
            _approvals.TryRemove(new KeyValuePair<Guid, Approval>(workspaceId, approved));
            Plan current = await InspectAsync(snapshot, canCheckout, cancellationToken).ConfigureAwait(false);
            if (current.Blocker is not null || !current.Matches(approved.Plan))
            {
                throw Conflict(current.Blocker ?? "The workspace checkouts changed after the preview. Preview the workspace again.");
            }
            await StageAsync(journal, current, cancellationToken).ConfigureAwait(false);
            store.Purge(journal, cancellationToken);
        }
        catch (Exception error) when (error is WorkspaceDeletionException or WorkspaceWorktreeException or WorkspaceStorageException
            or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            WorkspaceDeletionJournal? outcome = Find(workspaceId);
            if (outcome?.OperationId == operationId)
            {
                if (outcome.Committed)
                {
                    return Resume(outcome);
                }

                Restore(outcome);
            }
            throw;
        }

        return Resume(Find(workspaceId) ?? throw new WorkspaceStorageException(outcomeUnknown: true));
    }

    /// <summary>
    /// Reconciles pending operations when a host starts, keeping failures available for a later retry.
    /// </summary>
    public void Recover(Action<Exception> report)
    {
        try
        {
            if (store.Pending().Length == 0)
            {
                return;
            }

            using IDisposable exclusion = store.Acquire();
            foreach (WorkspaceDeletionJournal journal in store.Pending())
            {
                try
                {
                    Restore(journal);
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
            ICheckoutQuarantine? quarantine = await files.QuarantineAsync(layout, checkout.Name,
                checkout.Paths[1..], async planned =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Checkout? latest = await InspectCheckoutAsync(layout, checkout.Name, allowCheckout: true, cancellationToken).ConfigureAwait(false);
                    if (latest is null || latest.Report.OutsideWorktrees.Length != 0
                        || !string.Equals(latest.Report.Fingerprint, checkout.Report.Fingerprint, StringComparison.Ordinal)
                        || !latest.Paths.SequenceEqual(checkout.Paths) || planned.Length != checkout.Paths.Length)
                    {
                        return false;
                    }

                    moves.Add(new(journal.OperationId, journal.WorkspaceId, checkout.Name, layout.Folder, planned));
                    store.RetainMoves(journal with { Moves = moves.ToArray() });
                    return true;
                }, checkout.Report.Directories).ConfigureAwait(false);
            if (quarantine is null)
            {
                throw Conflict("A checkout changed after the preview. Preview the workspace again.");
            }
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
        if (!files.HasCheckoutEntry(layout, name))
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
        RepositoryWorktreeLocation[] targets = [.. locations.Where(item => !item.Missing &&
            (RepositorySelection.NameEquals(path, item.Path) || files.IsManagedWorktree(layout, name, item.Path)))];
        if (targets.Length == 0 || !RepositorySelection.NameEquals(path, targets[0].Path))
        {
            throw Conflict($"Epic could not verify Git's main checkout for {name}.");
        }

        CheckoutDeletionInspection report = await reader.InspectDeletionAsync(path, targets, removingRepository: true,
            cancellationToken).ConfigureAwait(false);
        return new(name, targets.Select(item => item.Path).ToArray(), report);
    }

    private WorkspaceDeletionStatus Resume(WorkspaceDeletionJournal journal)
    {
        try
        {
            Restore(journal);
        }
        catch (Exception error) when (journal.Committed && IsRecoveryFailure(error))
        {
            return new(journal.WorkspaceId, journal.OperationId, Committed: true, CleanupPending: true, CleanupError: error.Message);
        }
        if (!journal.Committed)
        {
            throw Conflict("Epic restored the checkouts from the interrupted deletion. Preview the workspace again.");
        }
        return new(journal.WorkspaceId, journal.OperationId, Committed: true);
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
        store.Forget(journal);
    }

    private WorkspaceLayout RequireLayout(WorkspaceDeletionJournal journal)
    {
        var layout = WorkspaceLayout.TryCreate(journal.Folder);
        return layout is not null && string.Equals(files.LayoutIdentity(layout), journal.LayoutIdentity, StringComparison.Ordinal)
            ? layout
            : throw Conflict("Restore the original workspace folder before retrying cleanup.");
    }

    private WorkspaceDeletionJournal? Find(Guid workspaceId) => store.Pending().SingleOrDefault(item => item.WorkspaceId == workspaceId);

    private WorkspaceDeletionSnapshot RequireSnapshot(Guid workspaceId, CancellationToken cancellationToken) =>
        store.Snapshot(workspaceId, cancellationToken)
        ?? throw new WorkspaceDeletionException(WorkspaceDeletionFailure.Unavailable, "This workspace is not available on this Epic host.");

    private static void RequireCheckout(bool required, bool allowed)
    {
        if (required && !allowed)
        {
            throw new WorkspaceDeletionException(WorkspaceDeletionFailure.CheckoutForbidden, "Removing managed checkouts requires workspace checkout permission.");
        }
    }

    private static WorkspaceDeletionException Conflict(string message) => new(WorkspaceDeletionFailure.Conflict, message);

    private static bool IsRecoveryFailure(Exception error) => error is WorkspaceDeletionException or WorkspaceWorktreeException
        or WorkspaceStorageException or IOException or UnauthorizedAccessException;

    private sealed record Checkout(string Name, string[] Paths, CheckoutDeletionInspection Report);

    private sealed record Plan(string? LayoutIdentity, Checkout[] Checkouts, string? Blocker)
    {
        internal bool Matches(Plan other) => string.Equals(LayoutIdentity, other.LayoutIdentity, StringComparison.Ordinal)
            && Checkouts.Select(item => (item.Name, item.Report.Fingerprint))
                .SequenceEqual(other.Checkouts.Select(item => (item.Name, item.Report.Fingerprint)));
    }

    private sealed record Approval(Guid Id, DateTimeOffset Expires, string DatabaseFingerprint, Plan Plan);
}

/// <summary>
/// Provides the user-visible scope of an approval without exposing filesystem recovery identities.
/// </summary>
public sealed record WorkspaceDeletionPreview(string Name, IReadOnlyDictionary<string, long> Counts, string[] ManagedPaths,
    string[] LocalWork, string? Blocker, Guid? Receipt);

/// <summary>
/// Tells the UI whether to remove a workspace from the list or offer recovery.
/// </summary>
public sealed record WorkspaceDeletionStatus(Guid WorkspaceId, Guid OperationId, bool Committed, bool CleanupPending = false,
    string? CleanupError = null);

/// <summary>
/// Describes a refused deletion so the UI can respond without parsing its message.
/// </summary>
public enum WorkspaceDeletionFailure
{
    /// <summary>
    /// The workspace is missing or outside the host scope.
    /// </summary>
    Unavailable,
    /// <summary>
    /// The caller cannot approve filesystem deletion.
    /// </summary>
    CheckoutForbidden,
    /// <summary>
    /// The approved plan cannot be applied to the retained state.
    /// </summary>
    Conflict
}

/// <summary>
/// Reports a stable refusal with a user-facing explanation.
/// </summary>
public sealed class WorkspaceDeletionException(WorkspaceDeletionFailure failure, string message) : Exception(message)
{
    /// <summary>
    /// The boundary that refused the operation.
    /// </summary>
    public WorkspaceDeletionFailure Failure { get; } = failure;
}
