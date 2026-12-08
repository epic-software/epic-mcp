using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Assigns managed clones discovered on disk without contacting providers.
/// </summary>
/// <param name="store">Loads the workspace with the checkouts it already tracks.</param>
/// <param name="tracking">Records one clone as a checkout of the workspace.</param>
/// <param name="files">Lists the clones in the workspace folder and tells whether one is complete.</param>
/// <param name="origins">Reads the address a clone was made from.</param>
/// <param name="operations">Admits one operation per checkout name at a time.</param>
public sealed class RepositorySync(IWorkspaceCheckoutStore store, RepositoryTracking tracking, IWorkspaceCheckoutFiles files,
    IWorkspaceCheckoutOriginReader origins, CheckoutOperations operations)
{
    /// <summary>
    /// Tracks each newly discovered clone and reports errors independently.
    /// </summary>
    /// <param name="workspaceId">The workspace whose folder is scanned.</param>
    /// <param name="cancellationToken">Stops before the next clone is tracked.</param>
    /// <returns>
    /// The names that were assigned and the folders that were not, each with its reason. Both are empty
    /// when the workspace has no usable folder.
    /// </returns>
    /// <exception cref="WorkspaceSetupException">The workspace is unknown or outside the host's workspace limit.</exception>
    /// <exception cref="WorkspaceStorageException">The workspace cannot be read.</exception>
    public async Task<RepositorySyncResult> SyncAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        WorkspaceCheckouts current = store.Read(reader => RepositorySelection.Require(reader, workspaceId), cancellationToken);
        if (current.Workspace.Layout is not { } layout)
        {
            return new([], []);
        }

        WorkspaceRepository[] assignments = [.. current.Repositories.Select(static repository => repository.Assignment!)];
        var linked = new List<string>();
        var skipped = new List<RepositorySyncSkip>();
        foreach (string name in files.GitFolders(layout))
        {
            cancellationToken.ThrowIfCancellationRequested();
            WorkspaceRepository? existing = assignments.FirstOrDefault(assignment => RepositorySelection.NameEquals(assignment.CheckoutName, name));
            if (existing is { Placement.IsManaged: false } || !WorkspaceLayout.IsDirectoryName(name))
            {
                skipped.Add(new(name, "A registered checkout already uses this name, or the directory name is invalid."));
                continue;
            }

            if (existing is not null)
            {
                continue;
            }

            try
            {
                RepositoryLinkResult result = await operations.RunAsync(workspaceId, name,
                    token => TrackAsync(workspaceId, layout, name, null, token), cancellationToken);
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

        return new(linked.ToArray(), skipped.ToArray());
    }

    /// <summary>
    /// Tracks one complete clone using a verified remote when supplied, or its local origin otherwise.
    /// </summary>
    /// <param name="workspaceId">The workspace whose folder contains the clone.</param>
    /// <param name="layout">The layout in which the caller found or made the clone.</param>
    /// <param name="name">The folder name of the clone below <c>repos</c>.</param>
    /// <param name="verified">The repository a provider resolved for this clone, or null to read the origin from the clone itself.</param>
    /// <param name="cancellationToken">Stops the origin read and the storage write before commit.</param>
    /// <returns>What <see cref="RepositoryTracking.Track"/> decided and stored.</returns>
    /// <exception cref="WorkspaceWorktreeException">No complete clone is at that place any more.</exception>
    internal async Task<RepositoryLinkResult> TrackAsync(Guid workspaceId, WorkspaceLayout layout, string name, GitRepository? verified,
        CancellationToken cancellationToken)
    {
        string path = layout.MainCheckoutPath(name);
        if (!files.IsManagedCheckout(layout, path))
        {
            throw new WorkspaceWorktreeException("The managed clone is no longer available.");
        }

        GitRepository candidate = verified ?? await DiscoverAsync(path, cancellationToken);
        return tracking.Track(workspaceId, layout, name, candidate, cancellationToken);
    }

    /// <summary>
    /// Supplies a safe explanation of a refused catalog assignment.
    /// </summary>
    internal static string Failure(RepositoryLinkStatus status) => status switch
    {
        RepositoryLinkStatus.NameTaken => "A registered checkout already uses this name.",
        RepositoryLinkStatus.RepositoryAssigned => "This repository is already assigned.",
        _ => "The workspace changed. Refresh the repository list and try again."
    };

    private async Task<GitRepository> DiscoverAsync(string path, CancellationToken cancellationToken)
    {
        var candidate = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.Local);
        string? origin = await origins.ReadAsync(path, cancellationToken);
        // An origin with credentials, a query or a fragment, or on a network share, is not retained: the clone is tracked without a remote.
        if (Uri.TryCreate(origin, UriKind.Absolute, out Uri? address)
            && (address.Scheme == Uri.UriSchemeHttps && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0
                || address.IsFile && !address.IsUnc))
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
public sealed record RepositorySyncResult(string[] Linked, RepositorySyncSkip[] Skipped);

/// <summary>
/// Explains why a managed clone could not be tracked.
/// </summary>
/// <param name="CheckoutName">Directory name that was skipped.</param>
/// <param name="Message">User-safe reason the clone could not be tracked.</param>
public sealed record RepositorySyncSkip(string CheckoutName, string Message);
