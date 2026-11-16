using Epic.Workspace.Contracts;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Resolves caller-supplied workspace identities through the catalog, which hides workspaces outside the operator's limit.
/// </summary>
internal static class WorkspaceCatalogExtensions
{
    /// <summary>
    /// Returns the stored key of a workspace this host may serve.
    /// </summary>
    /// <param name="catalog">The workspace catalog of this host.</param>
    /// <param name="workspaceId">The workspace named by the caller.</param>
    /// <returns>The workspace identity in the form the Index tables store.</returns>
    /// <exception cref="ArgumentException">The workspace is unknown or outside the operator's limit.</exception>
    internal static string RequireWorkspace(this IWorkspaceCatalogQueryService catalog, Guid workspaceId) =>
        catalog.FindWorkspace(workspaceId)?.Id.ToString("D")
        ?? throw new ArgumentException("Choose a registered Epic workspace.");
}
