using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Assigns managed clones discovered on disk without contacting providers.
/// </summary>
public sealed class RepositorySync(IRepositoryLinkStorage storage, IWorkspaceCheckoutFiles files, IWorkspaceCheckoutOriginReader origins,
    CheckoutOperations operations)
{
    /// <summary>
    /// Tracks each newly discovered clone and reports errors independently.
    /// </summary>
    public async Task<RepositorySyncResult> SyncAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        RepositoryLinkSnapshot snapshot = RepositorySelection.Read(storage, workspaceId, cancellationToken);
        var layout = WorkspaceLayout.TryCreate(snapshot.Folder);
        if (layout is null)
        {
            return new([], []);
        }

        var linked = new List<string>();
        var skipped = new List<RepositorySyncSkip>();
        foreach (string name in files.GitFolders(layout))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ManagedRepositoryCheckout? existing = snapshot.Checkouts.FirstOrDefault(checkout => RepositorySelection.NameEquals(checkout.CheckoutName, name));
            if (existing?.StoredPath is not null || !WorkspaceLayout.IsDirectoryName(name))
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
    internal async Task<RepositoryLinkResult> TrackAsync(Guid workspaceId, WorkspaceLayout layout, string name, GitRepository? verified,
        CancellationToken cancellationToken)
    {
        string path = layout.MainCheckoutPath(name);
        if (!files.IsManagedCheckout(layout, path))
        {
            throw new WorkspaceWorktreeException("The managed clone is no longer available.");
        }

        GitRepository candidate;
        if (verified is not null)
        {
            candidate = verified;
        }
        else
        {
            candidate = new(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.Local);
            string? origin = await origins.ReadAsync(path, cancellationToken);
            if (Uri.TryCreate(origin, UriKind.Absolute, out Uri? address)
                && (address.Scheme == Uri.UriSchemeHttps && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0
                    || address.IsFile && !address.IsUnc))
            {
                candidate.LinkRemote(address);
            }
        }

        return storage.TryLink(workspaceId, layout, name, candidate, cancellationToken);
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
