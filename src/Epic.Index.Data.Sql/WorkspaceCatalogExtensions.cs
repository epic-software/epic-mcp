using Epic.Primitives;
using Epic.Workspace.Contracts;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Resolves caller-supplied workspace identities through the catalog, which hides workspaces outside the operator's limit.
/// </summary>
internal static class WorkspaceCatalogExtensions
{
    /// <summary>
    /// Returns the identity of a workspace this host may serve.
    /// </summary>
    /// <param name="catalog">The workspace catalog of this host.</param>
    /// <param name="workspaceId">The workspace named by the caller.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The identity of the registered workspace.</returns>
    /// <exception cref="InputRuleException">The workspace is unknown or outside the operator's limit.</exception>
    internal static Guid RequireWorkspace(this IWorkspaceCatalogQueryService catalog, Guid workspaceId,
        CancellationToken cancellationToken = default) =>
        catalog.FindWorkspace(workspaceId, cancellationToken)?.Id
        ?? throw new InputRuleException("Choose a registered Epic workspace.");
}
