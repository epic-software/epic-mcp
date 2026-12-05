using System.ComponentModel;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.WorkspaceCatalog;

/// <summary>
/// Publishes installation-scoped destinations without granting setup or provider access.
/// </summary>
internal sealed class WorkspaceCatalogTools(IWorkspaceCatalogQueryService catalog, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Keeps the tool name shared between discovery, capability binding and registration.
    /// </summary>
    internal const string ToolName = "workspace_catalog";

    /// <summary>
    /// Resolves persisted destinations without loading another module's aggregate types.
    /// </summary>
    /// <param name="cancellationToken">Cancels the catalog reads.</param>
    /// <returns>Workspaces with their registered repositories, or an error result when the caller lacks the capability.</returns>
    [McpServerTool(Name = ToolName, ReadOnly = true, Destructive = false, UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceCatalogResult))]
    [Description("Lists local workspaces and their registered repositories. Use these IDs and short keys to select a destination.")]
    public CallToolResult Read(CancellationToken cancellationToken) => WorkspaceCatalogToolEnvelope.Instance.Run(authorization, WorkspaceCatalogActions.Read, () =>
    {
        CatalogWorkspace[] workspaces = [.. catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId, cancellationToken).Select(workspace =>
            new CatalogWorkspace(workspace.Id, workspace.Code, workspace.Name,
                [.. catalog.ListRepositories(workspace.Id, WorkspaceCatalogScope.OrganizationId, cancellationToken).Select(repository =>
                    new CatalogRepository(repository.RepositoryId, repository.RepositoryName, repository.ShortName))]))];
        return ToolResults.Ok(new WorkspaceCatalogResult(workspaces));
    });
}
