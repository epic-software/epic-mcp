using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Releases a workspace assignment while preserving the repository's identity and history.
/// </summary>
public sealed class RepositoryDeletion(IWorkspaceCheckoutStore store, IWorkspaceCheckoutFiles files, IRepositoryWorktreeReader reader,
    CheckoutOperations operations)
{
    /// <summary>
    /// Checks local-only work before quarantining managed directories and releasing the assignment.
    /// </summary>
    /// <param name="command">The assignment to release, what the user confirmed and what the caller may remove.</param>
    /// <param name="cancellationToken">Cancels reads and the catalog operation before commit.</param>
    /// <returns>
    /// What the deletion did or needs confirmed, or <see cref="RepositoryDeletionOutcome.CheckoutPermissionRequired"/>
    /// when managed checkout data is on disk and the command does not allow removing it. In that case nothing was
    /// read from Git, moved or released.
    /// </returns>
    /// <exception cref="WorkspaceSetupException">The workspace is not available, or the repository is not registered in it.</exception>
    /// <exception cref="WorkspaceWorktreeException">The assignment changed while the deletion ran, or another checkout operation holds it.</exception>
    public Task<RepositoryDeletionOutcome> DeleteAsync(DeleteRepository command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        string firstName = Assignment(Load(command.WorkspaceId, cancellationToken), command.RepositoryId).CheckoutName;
        return operations.RunAsync(command.WorkspaceId, firstName, async token =>
        {
            WorkspaceCheckouts current = Load(command.WorkspaceId, token);
            WorkspaceRepository assignment = Assignment(current, command.RepositoryId);
            if (!RepositorySelection.NameEquals(firstName, assignment.CheckoutName))
            {
                throw Changed();
            }

            WorkspaceLayout? layout = current.Workspace.Layout;
            if (!assignment.Placement.IsManaged || layout is null || current.Workspace.CheckoutPath(assignment.RepositoryId) is not { } path
                || !files.IsManagedCheckout(layout, path))
            {
                return TryRelease(current, assignment, token) ? RepositoryDeletionOutcome.From(new(true, [], [])) : throw Changed();
            }

            if (!command.CanRemoveCheckout)
            {
                return RepositoryDeletionOutcome.CheckoutPermissionRequired;
            }

            if (files.WorktreeRemovalJournalPath(layout, assignment.CheckoutName) is { } pendingJournal)
            {
                throw new WorkspaceWorktreeException($"Resolve the pending worktree registration in {pendingJournal} before deleting this checkout.");
            }

            RepositoryWorktreeLocation[] worktrees = await reader.LocationsAsync(path, token).ConfigureAwait(false);
            RepositoryWorktreeLocation[] targets = [.. worktrees.Where(tree => !tree.Missing
                && (RepositorySelection.NameEquals(tree.Path, path) || files.IsManagedWorktree(layout, assignment.CheckoutName, tree.Path)))];
            CheckoutDeletionInspection report = await reader.InspectDeletionAsync(path, targets, true, token).ConfigureAwait(false);
            string[] outside = report.OutsideWorktrees;
            if (report.ConfirmationRequired(command.WorkspaceId, command.RepositoryId, null, command.Confirmation) is { } receipt)
            {
                return RepositoryDeletionOutcome.From(new(false, report.LocalWork, outside, Confirmation: receipt));
            }

            token.ThrowIfCancellationRequested();
            var deletionId = Guid.NewGuid();
            CheckoutDeletionIntent? deletion = null;
            CheckoutDeletionInspection? currentReport = null;
            ICheckoutQuarantine? quarantine = await files.QuarantineAsync(layout, assignment.CheckoutName,
                [.. targets.Where(tree => !RepositorySelection.NameEquals(tree.Path, path)).Select(tree => tree.Path)], async moves =>
                {
                    deletion = new(deletionId, command.WorkspaceId, assignment.CheckoutName, layout.Folder, moves);
                    store.Write(writer =>
                    {
                        writer.SaveDeletion(deletion);
                        return true;
                    }, token);
                    currentReport = await reader.InspectDeletionAsync(path, targets, true, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    return string.Equals(report.Fingerprint, currentReport.Fingerprint, StringComparison.Ordinal);
                }, report.Directories).ConfigureAwait(false);
            if (quarantine is null)
            {
                Forget(deletion!);
                return RepositoryDeletionOutcome.From(new(false, currentReport!.LocalWork, currentReport.OutsideWorktrees,
                    Confirmation: currentReport.Receipt(command.WorkspaceId, command.RepositoryId, null)));
            }

            Release(current, assignment, quarantine, deletion!, token);
            try
            {
                quarantine.Remove();
                Forget(deletion!);
                return RepositoryDeletionOutcome.From(new(true, [], outside));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or WorkspaceStorageException or WorkspaceWorktreeException)
            {
                return RepositoryDeletionOutcome.From(new(true, [], outside,
                    "The repository was released. A moved checkout folder could not be removed."));
            }
        }, cancellationToken);
    }

    private WorkspaceCheckouts Load(Guid workspaceId, CancellationToken cancellationToken) =>
        store.Read(checkouts => RepositorySelection.Require(checkouts, workspaceId), cancellationToken);

    private static WorkspaceRepository Assignment(WorkspaceCheckouts checkouts, Guid repositoryId) =>
        RepositorySelection.Repository(checkouts, repositoryId).Assignment!;

    private void Release(WorkspaceCheckouts seen, WorkspaceRepository assignment, ICheckoutQuarantine quarantine,
        CheckoutDeletionIntent deletion, CancellationToken cancellationToken)
    {
        try
        {
            if (TryRelease(seen, assignment, cancellationToken, deletion))
            {
                return;
            }
        }
        catch (WorkspaceStorageException error) when (error.OutcomeUnknown)
        {
            CheckoutDeletionIntent? retained = ReadRetainedIntent(deletion);
            if (retained is { Released: true })
            {
                return;
            }

            if (retained is { Released: false })
            {
                quarantine.Restore();
            }

            throw;
        }
        catch
        {
            quarantine.Restore();
            throw;
        }

        quarantine.Restore();
        throw Changed();
    }

    /// <summary>
    /// Releases the assignment only while the folder and the assignment are still as the caller saw them.
    /// </summary>
    /// <param name="seen">The workspace as the caller read it before it looked at the disk.</param>
    /// <param name="assignment">The assignment of that read that the caller acted on.</param>
    /// <param name="cancellationToken">Cancels the storage operation before commit.</param>
    /// <param name="deletion">The quarantine whose release must commit with this assignment change, when there is one.</param>
    /// <returns>True when the release was stored; false when the workspace, its folder or the assignment changed.</returns>
    private bool TryRelease(WorkspaceCheckouts seen, WorkspaceRepository assignment, CancellationToken cancellationToken,
        CheckoutDeletionIntent? deletion = null) =>
        store.Write(checkouts =>
        {
            if (RepositorySelection.Unchanged(checkouts, seen, assignment) is not { } held
                || !held.Workspace.UnassignRepository(held.Repository))
            {
                return false;
            }

            // The repository and its remotes stay, because reviews and designs refer to them after the release.
            checkouts.RemoveAssignment(held.Assignment);
            if (deletion is not null)
            {
                checkouts.SaveDeletion(deletion with { Released = true });
            }

            return true;
        }, cancellationToken);

    private CheckoutDeletionIntent? ReadRetainedIntent(CheckoutDeletionIntent deletion)
    {
        try
        {
            return store.Read(reader => reader.Deletions(deletion.WorkspaceId)
                .FirstOrDefault(intent => intent.Id == deletion.Id), CancellationToken.None);
        }
        catch (WorkspaceStorageException)
        {
            // The journal remains the authority when the host can read it again.
            return null;
        }
    }

    private void Forget(CheckoutDeletionIntent deletion) =>
        store.Write(writer =>
        {
            writer.RemoveDeletion(deletion);
            return true;
        }, CancellationToken.None);

    private static WorkspaceWorktreeException Changed() => new("The repository changed. Refresh the repository list and try again.");
}

/// <summary>
/// Asks to release one repository from a workspace and to remove the checkout data Epic manages for it.
/// </summary>
/// <param name="WorkspaceId">The workspace whose assignment should be released.</param>
/// <param name="RepositoryId">The assigned repository.</param>
/// <param name="Confirmation">The receipt from the deletion preview, if the caller confirmed it.</param>
/// <param name="CanRemoveCheckout">
/// Whether the caller was granted the checkout operation that reading and removing managed checkout data is. A release that
/// finds no managed checkout on disk does not need it, so a caller asks without it first and grants it only when the
/// deletion answers <see cref="RepositoryDeletionOutcome.CheckoutPermissionRequired"/>.
/// </param>
public sealed record DeleteRepository(Guid WorkspaceId, Guid RepositoryId, string? Confirmation, bool CanRemoveCheckout);

/// <summary>
/// Tells whether a deletion ran, or stopped because removing managed checkout data needs a permission the command did not carry.
/// </summary>
public sealed class RepositoryDeletionOutcome
{
    private RepositoryDeletionOutcome(RepositoryDeletionResult? result) => Result = result;

    /// <summary>
    /// The deletion found managed checkout data on disk and stopped before it read Git, moved a folder or released the assignment.
    /// </summary>
    public static RepositoryDeletionOutcome CheckoutPermissionRequired { get; } = new(null);

    /// <summary>
    /// What the deletion did or needs confirmed, or null when it stopped for <see cref="CheckoutPermissionRequired"/>.
    /// </summary>
    public RepositoryDeletionResult? Result { get; }

    /// <summary>
    /// Wraps the result of a deletion that was allowed to run.
    /// </summary>
    /// <param name="result">The released repository, or the local work that still needs confirmation.</param>
    /// <returns>An outcome that carries the result.</returns>
    public static RepositoryDeletionOutcome From(RepositoryDeletionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new(result);
    }
}

/// <summary>
/// Reports a released repository or the local work that still needs confirmation.
/// </summary>
/// <param name="Deleted">Whether the repository assignment was released.</param>
/// <param name="LocalWork">Local-only changes, commits or stashes that need approval.</param>
/// <param name="OutsideWorktrees">Names of outside worktrees left in place.</param>
/// <param name="CleanupError">Reason a moved directory could not be removed after the catalog committed.</param>
/// <param name="Confirmation">The receipt to resubmit after explicitly confirming this preview.</param>
public sealed record RepositoryDeletionResult(bool Deleted, string[] LocalWork, string[] OutsideWorktrees, string? CleanupError = null, string? Confirmation = null);
