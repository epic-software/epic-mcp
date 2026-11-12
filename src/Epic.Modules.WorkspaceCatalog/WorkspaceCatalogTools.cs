using System.ComponentModel;
using System.Text.Json;
using Epic.Workspace.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.WorkspaceCatalog;

/// <summary>
/// Publishes installation-scoped destinations without granting setup or provider access.
/// </summary>
internal sealed class WorkspaceCatalogTools(IWorkspaceCatalogQueryService catalog, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Resolves persisted destinations without loading another module's aggregate types.
    /// </summary>
    [McpServerTool(Name = "workspace_catalog", ReadOnly = true, Destructive = false)]
    [Description("Lists local workspaces and their registered repositories. Use these IDs and short keys to select a destination.")]
    public CallToolResult Read(CancellationToken cancellationToken)
    {
        try
        {
            authorization.Demand("workspace-catalog.read");
            var workspaces = catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId, cancellationToken).Select(workspace => new
            {
                workspace.Id, workspace.Code, workspace.Name,
                repositories = catalog.ListRepositories(workspace.Id, WorkspaceCatalogScope.OrganizationId, cancellationToken).Select(repository => new
                { id = repository.RepositoryId, name = repository.RepositoryName, shortKey = repository.ShortName })
            }).ToArray();
            return new() { StructuredContent = JsonSerializer.SerializeToElement(new { workspaces }, ModuleContract.Json), Content = [] };
        }
        catch (UnauthorizedAccessException)
        {
            return new() { IsError = true, Content = [new TextContentBlock { Text = "Workspace catalog access is not authorized." }] };
        }
    }
}
