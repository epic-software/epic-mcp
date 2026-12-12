namespace Epic.Workspace;

/// <summary>
/// Reads default-branch history within the workspace that registered the checkout.
/// </summary>
public sealed class RepositoryMainActivity(IWorkspaceCheckoutLookup checkouts, IRepositoryHistoryReader history)
{
    /// <summary>
    /// Reads locally available commits without changing the registered checkout's refs.
    /// </summary>
    public Task<RepositoryBranchHistory> ReadAsync(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        history.MainActivityAsync(RegisteredRepositoryCheckout.Resolve(checkouts, workspaceId, repositoryId, cancellationToken), cancellationToken);
}

/// <summary>
/// Reads recent first-parent history from an authorized local checkout.
/// </summary>
public interface IRepositoryHistoryReader
{
    /// <summary>
    /// Reads the locally available default branch without fetching the remote.
    /// </summary>
    Task<RepositoryBranchHistory> MainActivityAsync(string checkout, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps the chosen default ref with the branch name and its recent commits.
/// </summary>
/// <param name="BaseRef">The locally available default ref, including its remote prefix when applicable.</param>
/// <param name="Branch">The underlying branch name, if the default ref resolves.</param>
/// <param name="Commits">Recent first-parent commits, in Git history order.</param>
public sealed record RepositoryBranchHistory(string? BaseRef, string? Branch, RepositoryCommit[] Commits);
