using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.Stores;

/// <summary>
/// Stages one endpoint per organization, links it to the workspaces that use it and lets the owning
/// operation commit both.
/// </summary>
/// <remarks>
/// An endpoint belongs to a workspace exactly when a link row says so. Every operation that lets a workspace
/// use an endpoint writes that row, so one rule answers which endpoints a workspace may see and use.
/// </remarks>
internal static class ProviderConnectionStore
{
    /// <summary>
    /// Reuses the stored endpoint identity when a caller registers or pins a repository.
    /// </summary>
    /// <returns>The stored endpoint, or a new one that the owning operation still has to save.</returns>
    /// <remarks>The endpoint is linked to no workspace yet. Call <see cref="Link"/> for the workspace that uses it.</remarks>
    internal static ProviderConnectionRow FindOrAdd(WorkspaceDbContext db, Guid organization, RemoteProvider provider, string serviceUrl) =>
        db.ProviderConnections.SingleOrDefault(row =>
            row.OrganizationId == organization && row.Provider == provider && row.ServiceUrl == serviceUrl)
        ?? db.ProviderConnections.Add(new ProviderConnectionRow
        {
            ConnectionId = Guid.NewGuid(),
            OrganizationId = organization,
            Provider = provider,
            ServiceUrl = serviceUrl
        }).Entity;

    /// <summary>
    /// Selects the endpoints one workspace uses.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    /// <param name="workspaceId">The workspace whose endpoints are requested.</param>
    /// <returns>A query over the linked endpoints, in no particular order. It is empty for an unknown workspace.</returns>
    internal static IQueryable<ProviderConnectionRow> LinkedTo(WorkspaceDbContext db, Guid workspaceId) =>
        db.ProviderConnections.Where(connection => db.WorkspaceProviderConnections.Any(link =>
            link.WorkspaceId == workspaceId && link.ConnectionId == connection.ConnectionId));

    /// <summary>
    /// Lets a workspace use an endpoint. A workspace that already uses it keeps its link.
    /// </summary>
    /// <param name="db">The operation-owned context. The owning operation saves the link.</param>
    /// <param name="workspaceId">The workspace that uses the endpoint. It must be of the endpoint's organization.</param>
    /// <param name="connection">The endpoint, stored or staged in the same context.</param>
    internal static void Link(WorkspaceDbContext db, Guid workspaceId, ProviderConnectionRow connection)
    {
        // Find also sees a link that this operation staged, so a second call adds no second row.
        if (db.WorkspaceProviderConnections.Find(workspaceId, connection.ConnectionId) is null)
        {
            db.WorkspaceProviderConnections.Add(new WorkspaceProviderConnectionRow
            {
                WorkspaceId = workspaceId,
                ConnectionId = connection.ConnectionId,
                OrganizationId = connection.OrganizationId
            });
        }
    }
}
