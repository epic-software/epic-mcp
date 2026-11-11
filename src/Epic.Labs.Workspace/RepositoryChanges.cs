namespace Epic.Labs.Workspace;

/// <summary>
/// Keeps repository reads within the workspace that registered the checkout.
/// </summary>
internal sealed class RepositoryChanges(IWorkspaceRegistrationStore registrations, IRepositoryDiffReader reader)
{
    /// <summary>
    /// Resolves the checkout before listing local or committed changes.
    /// </summary>
    internal Task<RepositoryChangeList> ListAsync(Guid workspaceId, Guid repositoryId, string comparison, CancellationToken cancellationToken)
    {
        if (comparison is not ("workingTree" or "againstMain"))
            throw new RepositoryChangesException("Choose Working tree or Against main.");
        return reader.ListAsync(Checkout(workspaceId, repositoryId, cancellationToken), comparison == "againstMain", cancellationToken);
    }

    /// <summary>
    /// Resolves a file and its layer again so stale selections cannot read unrelated files.
    /// </summary>
    internal async Task<RepositoryPatch> PatchAsync(Guid workspaceId, Guid repositoryId, string layer, string path,
        string? headCommit, string? baseCommit, CancellationToken cancellationToken)
    {
        if (layer is not ("committed" or "staged" or "unstaged" or "conflict"))
            throw new RepositoryChangesException("Choose a valid change layer.");
        var checkout = Checkout(workspaceId, repositoryId, cancellationToken);
        var changes = await reader.ListAsync(checkout, layer == "committed", cancellationToken);
        var file = changes.Files.FirstOrDefault(file => file.Layer == layer && file.Path == path);
        if (file is null || changes.HeadCommit != headCommit || changes.BaseCommit != baseCommit)
            throw new RepositoryChangesException("This change is no longer in the comparison. Refresh the file list.");
        return await reader.PatchAsync(checkout, changes, file, cancellationToken);
    }

    private string Checkout(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return registrations.CheckoutPath(WorkspaceRegistration.LocalOrganizationId, workspaceId, repositoryId)
            ?? throw new RepositoryChangesException("This repository has no checkout registered in the selected workspace.");
    }
}

/// <summary>
/// Hides Git and file access from the repository query.
/// </summary>
internal interface IRepositoryDiffReader
{
    /// <summary>
    /// Captures file metadata without generating patches.
    /// </summary>
    Task<RepositoryChangeList> ListAsync(string checkout, bool againstMain, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the patch for an entry resolved from Git.
    /// </summary>
    Task<RepositoryPatch> PatchAsync(string checkout, RepositoryChangeList changes, RepositoryChangedFile file, CancellationToken cancellationToken);
}

/// <summary>
/// Identifies the comparison endpoints and the separate layers in a checkout.
/// </summary>
internal sealed record RepositoryChangeList(string? Branch, string? HeadCommit, string? BaseRef, string? BaseCommit, RepositoryChangedFile[] Files);

/// <summary>
/// Identifies a file within one comparison layer, retaining the original path of a rename.
/// </summary>
internal sealed record RepositoryChangedFile(string Layer, string Status, string Path, string? OldPath = null);

/// <summary>
/// Gives the viewer a patch or a reason why it cannot show one.
/// </summary>
internal sealed record RepositoryPatch(string State, string? Text = null);

/// <summary>
/// Carries a message the viewer can display without exposing host paths or Git diagnostics.
/// </summary>
internal sealed class RepositoryChangesException(string message) : Exception(message);
