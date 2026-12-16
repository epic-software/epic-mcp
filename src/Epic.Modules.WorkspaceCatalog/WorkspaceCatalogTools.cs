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
internal sealed partial class WorkspaceCatalogTools(IWorkspaceCatalogReader catalog, ICapabilityAuthorization authorization)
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
    public partial Task<CallToolResult> Read(CancellationToken cancellationToken) =>
        WorkspaceCatalogToolEnvelope.Instance.RunAsync(authorization, [WorkspaceCatalogActions.Read], writes: false, async () =>
        {
            WorkspaceCatalogEntry[] entries = await catalog.ReadAsync(WorkspaceCatalogScope.OrganizationId, cancellationToken).ConfigureAwait(false);
            CatalogWorkspace[] workspaces = [.. entries.Select(entry =>
                new CatalogWorkspace(entry.Workspace.Id, entry.Workspace.Code, entry.Workspace.Name,
                    [.. entry.Repositories.Select(repository => new CatalogRepository(repository.Id, repository.Name, repository.ShortName))]))];
            return ToolResults.Ok(new WorkspaceCatalogResult(workspaces));
        }).AsTask();
}
