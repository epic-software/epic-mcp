using System.ComponentModel;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.WorkspaceCatalog;

/// <summary>
/// Publishes installation-scoped destinations without granting setup or provider access.
/// </summary>
/// <remarks>
/// The class and its tool method are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text of the
/// method into the input schema, where a model reads it. The description attribute on the method stays the
/// text a model reads for the tool itself.
/// </remarks>
internal sealed partial class WorkspaceCatalogTools(IWorkspaceCatalogQueryService catalog, ICapabilityAuthorization authorization)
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
    [McpServerTool(Name = ToolName, Title = "List workspaces and repositories", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceCatalogResult))]
    [Description("Lists local workspaces and their registered repositories. Use these IDs and short keys to select a destination.")]
    public partial CallToolResult Read(CancellationToken cancellationToken) => WorkspaceCatalogToolEnvelope.Instance.Run(authorization, [WorkspaceCatalogActions.Read], writes: false, () =>
    {
        CatalogWorkspace[] workspaces = [.. catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId, cancellationToken).Select(workspace =>
            new CatalogWorkspace(workspace.Id, workspace.Code, workspace.Name,
                [.. catalog.ListRepositories(workspace.Id, WorkspaceCatalogScope.OrganizationId, cancellationToken).Select(repository =>
                    new CatalogRepository(repository.RepositoryId, repository.RepositoryName, repository.ShortName))]))];
        return ToolResults.Ok(new WorkspaceCatalogResult(workspaces));
    });
}
