using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Assigns managed clones discovered on disk without contacting providers.
/// </summary>
/// <param name="store">Loads the workspace with the checkouts it already tracks.</param>
/// <param name="files">Lists the clones in the workspace folder and tells whether one is complete.</param>
/// <param name="origins">Reads the address a clone was made from.</param>
/// <param name="operations">Admits one operation per checkout name at a time.</param>
public sealed class RepositorySync(IWorkspaceCheckoutStore store, IWorkspaceCheckoutFiles files,
    IWorkspaceCheckoutOriginReader origins, CheckoutOperations operations)
{
    private readonly CheckoutLinkRecovery _recovery = new(store, files, operations);

    /// <summary>
    /// Tracks each newly discovered clone and reports errors independently.
    /// </summary>
    /// <param name="workspaceId">The workspace whose folder is scanned.</param>
    /// <param name="cancellationToken">Stops before the next clone is tracked.</param>
    /// <param name="recoverWorktrees">Whether the caller may reconcile previously staged worktree removals.</param>
    /// <returns>
    /// The names that were assigned and the folders that were not, each with its reason. Both are empty
    /// when the workspace has no usable folder.
    /// </returns>
    /// <exception cref="WorkspaceSetupException">The workspace is unknown or outside the host's workspace limit.</exception>
    /// <exception cref="WorkspaceStorageException">The workspace cannot be read.</exception>
    public async Task<RepositorySyncResult> SyncAsync(Guid workspaceId, CancellationToken cancellationToken, bool recoverWorktrees = false)
    {
        (WorkspaceCheckouts current, CheckoutLinkIntent[] pending) = store.Read(
            reader => (RepositorySelection.Require(reader, workspaceId), reader.Links(workspaceId)), cancellationToken);
        if (current.Workspace.Layout is not { } layout)
        {
            return new([], []);
        }

        WorkspaceRepository[] assignments = [.. current.Repositories.Select(static repository => repository.Assignment!)];
        var linked = new List<string>();
        var skipped = new List<RepositorySyncSkip>();
        var recovered = new List<string>();
        var pendingNames = pending.Select(link => CheckoutOperation.NameKey(link.CheckoutName)).ToHashSet(StringComparer.Ordinal);
        IEnumerable<string> names = pending.OrderBy(link => link.CheckoutName, StringComparer.Ordinal).Select(link => link.CheckoutName)
            .Concat(files.GitFolders(layout).Where(name => !pendingNames.Contains(CheckoutOperation.NameKey(name))));
        foreach (string name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WorkspaceRepository? existing = assignments.FirstOrDefault(assignment => RepositorySelection.NameEquals(assignment.CheckoutName, name));
            if (!WorkspaceLayout.IsManagedCheckoutName(name) || existing is { Placement.IsManaged: false })
            {
                skipped.Add(new(name, "A registered checkout already uses this name, or the directory name is invalid."));
                continue;
            }

            try
            {
                if (existing is not null && !pendingNames.Contains(CheckoutOperation.NameKey(name)))
                {
                    if (recoverWorktrees && files.WorktreeRemovalJournalPath(layout, name) is not null)
                    {
                        // Admission reconciles the journal under the same lock as other checkout writes.
                        string? pendingJournal = await operations.RunReservedAsync(workspaceId, name,
                            (_, _) => Task.FromResult(files.WorktreeRemovalJournalPath(layout, name)), cancellationToken, layout);
                        if (pendingJournal is null)
                        {
                            recovered.Add(name);
                        }
                        else
                        {
                            skipped.Add(new(name, $"Git reused a worktree registration name. The earlier registration is still in {pendingJournal}."));
                        }
                    }

                    continue;
                }

                RepositoryLinkResult result = await operations.RunReservedAsync(workspaceId, name, (operation, token) =>
                {
                    CheckoutLinkIntent? publication = store.Read(reader => CheckoutLinkRecovery.Find(reader, workspaceId, name), token);
                    return publication is null
                        ? DiscoverAndTrackAsync(operation, layout, name, token)
                        : Task.FromResult(_recovery.Complete(operation, layout, publication, token));
                }, cancellationToken, layout);
                if (result.Status == RepositoryLinkStatus.Linked)
                {
                    linked.Add(name);
                }
                else if (result.Status != RepositoryLinkStatus.AlreadyLinked)
                {
                    skipped.Add(new(name, Failure(result.Status)));
                }
            }
            catch (Exception error) when (error is WorkspaceWorktreeException or WorkspaceStorageException)
            {
                skipped.Add(new(name, error.Message));
            }
        }

        return new(linked.ToArray(), skipped.ToArray()) { RecoveredWorktreeRemovals = recovered.ToArray() };
    }

    private async Task<RepositoryLinkResult> DiscoverAndTrackAsync(CheckoutOperation operation, WorkspaceLayout layout, string name,
        CancellationToken cancellationToken)
    {
        string path = layout.MainCheckoutPath(name);
        if (!files.IsManagedCheckout(layout, path))
        {
            throw new WorkspaceWorktreeException("The managed clone is no longer available.");
        }

        GitRepository candidate = await DiscoverAsync(path, cancellationToken).ConfigureAwait(false);
        return operations.WriteHeld(operation, layout, writer =>
        {
            if (!files.IsManagedCheckout(layout, path))
            {
                throw new WorkspaceWorktreeException("The managed clone is no longer available.");
            }

            return RepositoryTracking.Track(writer, operation.WorkspaceId, layout, name, candidate);
        }, cancellationToken);
    }

    /// <summary>
    /// Supplies a safe explanation of a refused catalog assignment.
    /// </summary>
    internal static string Failure(RepositoryLinkStatus status) => status switch
    {
        RepositoryLinkStatus.NameTaken => "A registered checkout already uses this name.",
        RepositoryLinkStatus.RepositoryAssigned or RepositoryLinkStatus.AlreadyLinked => "This repository is already assigned.",
        RepositoryLinkStatus.RecoveryPending => CheckoutLinkRecovery.PendingMessage,
        RepositoryLinkStatus.HostedIdentityRequired => "Epic needs to verify this repository with its provider. Move this clone out of the managed directory, then Link through the provider to restore its history.",
        _ => "The workspace changed. Refresh the repository list and try again."
    };

    private async Task<GitRepository> DiscoverAsync(string path, CancellationToken cancellationToken)
    {
        var candidate = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.Local);
        string? origin = await origins.ReadAsync(path, cancellationToken);
        if (CheckoutOriginAddress.Parse(origin) is { } address)
        {
            candidate.LinkRemote(address);
        }

        return candidate;
    }
}

/// <summary>
/// Reports new assignments and per-directory sync failures.
/// </summary>
/// <param name="Linked">Names of newly assigned clones.</param>
/// <param name="Skipped">Directories the sync could not assign.</param>
public sealed record RepositorySyncResult(string[] Linked, RepositorySyncSkip[] Skipped)
{
    /// <summary>
    /// Names the checkouts whose registrations may have changed during recovery.
    /// </summary>
    public string[] RecoveredWorktreeRemovals { get; init; } = [];
}

/// <summary>
/// Explains why a managed clone could not be tracked.
/// </summary>
/// <param name="CheckoutName">Directory name that was skipped.</param>
/// <param name="Message">User-safe reason the clone could not be tracked.</param>
public sealed record RepositorySyncSkip(string CheckoutName, string Message);
