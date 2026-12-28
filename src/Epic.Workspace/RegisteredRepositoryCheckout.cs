namespace Epic.Workspace;

/// <summary>
/// Requires a checkout registered in the selected workspace for local repository reads.
/// </summary>
internal static class RegisteredRepositoryCheckout
{
    /// <summary>
    /// Resolves the local path or returns the repository tools' displayable failure.
    /// </summary>
    internal static string Resolve(IWorkspaceCheckoutLookup checkouts, Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return checkouts.CheckoutPath(WorkspaceRegistration.LocalOrganizationId, workspaceId, repositoryId)
            ?? throw new RepositoryChangesException("This repository has no checkout registered in the selected workspace.");
    }
}
