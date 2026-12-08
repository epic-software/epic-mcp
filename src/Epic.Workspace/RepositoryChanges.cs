namespace Epic.Workspace;

/// <summary>
/// Keeps repository reads within the workspace that registered the checkout.
/// </summary>
public sealed class RepositoryChanges(IWorkspaceCheckoutLookup checkouts, IRepositoryDiffReader reader, IRepositoryWorktreeReader worktrees)
{
    /// <summary>
    /// Resolves the checkout before listing local or committed changes.
    /// </summary>
    public async Task<RepositoryChangeList> ListAsync(Guid workspaceId, Guid repositoryId, string comparison, string? commit, CancellationToken cancellationToken, string? worktreeId = null)
    {
        ValidateComparison(comparison, commit);
        string checkout = await CheckoutAsync(workspaceId, repositoryId, worktreeId, cancellationToken);
        return await reader.ListAsync(checkout, comparison, commit, cancellationToken);
    }

    /// <summary>
    /// Resolves a file and its layer again so stale selections cannot read unrelated files.
    /// </summary>
    /// <remarks>
    /// Supply the layer, path and endpoints returned by the list operation. Missing entries or changed
    /// commit endpoints require a refreshed list. Working tree bytes can change after this check;
    /// this method does not hold a filesystem snapshot while Git reads the patch.
    /// </remarks>
    public async Task<RepositoryPatch> PatchAsync(Guid workspaceId, Guid repositoryId, string layer, string path,
        string? headCommit, string? baseCommit, string comparison, string? commit, CancellationToken cancellationToken, string? worktreeId = null)
    {
        if (layer is not ("committed" or "staged" or "unstaged" or "conflict"))
        {
            throw new RepositoryChangesException("Choose a valid change layer.");
        }

        ValidateComparison(comparison, commit);
        if ((layer == "committed") == (comparison == "workingTree"))
        {
            throw new RepositoryChangesException("The file layer does not belong to this comparison.");
        }

        string checkout = await CheckoutAsync(workspaceId, repositoryId, worktreeId, cancellationToken);
        RepositoryChangeList changes = await reader.ListAsync(checkout, comparison, commit, cancellationToken);
        RepositoryChangedFile? file = changes.Files.FirstOrDefault(file => file.Layer == layer && file.Path == path);
        if (file is null || changes.HeadCommit != headCommit || changes.BaseCommit != baseCommit)
        {
            throw new RepositoryChangesException("This change is no longer in the comparison. Refresh the file list.");
        }

        return await reader.PatchAsync(checkout, changes, file, cancellationToken);
    }

    /// <summary>
    /// Searches only the registered checkout's locally available history.
    /// </summary>
    /// <remarks>Query text is trimmed and limited to 200 UTF-16 characters without controls. No remote fetch occurs.</remarks>
    public async Task<RepositoryCommit[]> CommitsAsync(Guid workspaceId, Guid repositoryId, string? query, CancellationToken cancellationToken, string? worktreeId = null)
    {
        if (query?.Length > 200 || query?.Any(char.IsControl) == true)
        {
            throw new RepositoryChangesException("Use a commit SHA or message of at most 200 characters.");
        }

        string checkout = await CheckoutAsync(workspaceId, repositoryId, worktreeId, cancellationToken);
        return await reader.CommitsAsync(checkout, query?.Trim(), cancellationToken);
    }

    private static void ValidateComparison(string comparison, string? commit)
    {
        if (comparison is not ("workingTree" or "againstMain" or "previousCommit" or "againstCommit"))
        {
            throw new RepositoryChangesException("Choose Working tree, Default branch, Previous commit, or Select commit.");
        }

        if (comparison == "againstCommit" && (string.IsNullOrWhiteSpace(commit) || commit.Length > 256 || commit.Any(char.IsControl)))
        {
            throw new RepositoryChangesException("Choose a commit or enter its SHA.");
        }
    }

    private async Task<string> CheckoutAsync(Guid workspaceId, Guid repositoryId, string? worktreeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string checkout = checkouts.CheckoutPath(WorkspaceRegistration.LocalOrganizationId, workspaceId, repositoryId)
            ?? throw new RepositoryChangesException("This repository has no checkout registered in the selected workspace.");
        if (worktreeId is null)
        {
            return checkout;
        }

        RepositoryWorktreeLocation[] locations = await worktrees.LocationsAsync(checkout, cancellationToken);
        return locations.FirstOrDefault(location => !location.Missing && location.Id == worktreeId)?.Path
            ?? throw new RepositoryChangesException("This worktree no longer exists. Refresh the list.");
    }
}

/// <summary>
/// Hides Git and file access from the repository query.
/// </summary>
public interface IRepositoryDiffReader
{
    /// <summary>
    /// Captures file metadata without generating patches.
    /// </summary>
    /// <remarks>
    /// Comparison is workingTree, againstMain, previousCommit or againstCommit. The last requires a
    /// locally resolvable commit. againstMain uses the merge base with the remote's default branch or the first available main or master ref.
    /// </remarks>
    Task<RepositoryChangeList> ListAsync(string checkout, string comparison, string? commit, CancellationToken cancellationToken);

    /// <summary>
    /// Provides bounded commit suggestions without fetching remote history.
    /// </summary>
    /// <returns>At most 40 distinct locally available commits, with an exact SHA match placed before message matches.</returns>
    Task<RepositoryCommit[]> CommitsAsync(string checkout, string? query, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the patch for an entry resolved from Git.
    /// </summary>
    /// <returns>A text patch, or an explicit conflict, directory, empty, binary or tooLarge state.</returns>
    Task<RepositoryPatch> PatchAsync(string checkout, RepositoryChangeList changes, RepositoryChangedFile file, CancellationToken cancellationToken);
}

/// <summary>
/// Identifies the comparison endpoints and the separate layers in a checkout.
/// </summary>
public sealed record RepositoryChangeList(string? Branch, string? HeadCommit, string? BaseRef, string? BaseCommit, RepositoryChangedFile[] Files,
    string Comparison = "workingTree", string? Commit = null);

/// <summary>
/// Makes a suggested commit identifiable without loading its diff.
/// </summary>
public sealed record RepositoryCommit(string Sha, string ShortSha, string Subject, string Author, string CommittedAt);

/// <summary>
/// Identifies a file within one comparison layer, retaining the original path of a rename.
/// </summary>
public sealed record RepositoryChangedFile(string Layer, string Status, string Path, string? OldPath = null);

/// <summary>
/// Gives the viewer a patch or a reason why it cannot show one.
/// </summary>
public sealed record RepositoryPatch(string State, string? Text = null);

/// <summary>
/// Carries a message the viewer can display without exposing host paths or Git diagnostics.
/// </summary>
public sealed class RepositoryChangesException(string message) : Exception(message);
