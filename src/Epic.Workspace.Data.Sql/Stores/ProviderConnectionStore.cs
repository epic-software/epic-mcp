using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.Stores;

/// <summary>
/// Stages one endpoint per organization and lets the owning operation commit it.
/// </summary>
internal static class ProviderConnectionStore
{
    /// <summary>
    /// Reuses the stored endpoint identity when a caller registers or pins a repository.
    /// </summary>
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
}
