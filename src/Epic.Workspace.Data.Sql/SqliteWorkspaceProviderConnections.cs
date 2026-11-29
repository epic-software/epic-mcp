using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Resolves provider endpoints in the organization of an authorized workspace.
/// </summary>
internal sealed class SqliteWorkspaceProviderConnections(WorkspaceUnitOfWork work, WorkspaceAccess access) : IWorkspaceProviderConnections
{
    /// <inheritdoc />
    public WorkspaceProviderConnection[] List(Guid workspaceId, CancellationToken cancellationToken) =>
        work.ReadWithStorageOutcome(db => Organization(db, workspaceId) is { } organization
            ? db.ProviderConnections.Where(row => row.OrganizationId == organization).OrderBy(row => row.ServiceUrl).AsEnumerable()
                .Select(row => Map(row, workspaceId)).ToArray()
            : [], cancellationToken);

    /// <inheritdoc />
    public WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken) =>
        work.ReadWithStorageOutcome(db => Organization(db, workspaceId) is { } organization
            && db.ProviderConnections.SingleOrDefault(row => row.OrganizationId == organization && row.ConnectionId == connectionId) is { } row
            ? Map(row, workspaceId) : null, cancellationToken);

    /// <inheritdoc />
    public WorkspaceProviderConnection? Register(Guid workspaceId, string provider, Uri serviceUrl, CancellationToken cancellationToken)
        => work.WriteWithStorageOutcome<WorkspaceProviderConnection?>(db =>
    {
        if (Organization(db, workspaceId) is not { } organization)
        {
            return null;
        }

        string address = serviceUrl.AbsoluteUri.TrimEnd('/');
        ProviderConnectionRow? connection = db.ProviderConnections.SingleOrDefault(row => row.OrganizationId == organization
            && row.Provider == provider && row.ServiceUrl == address);
        if (connection is null)
        {
            connection = new ProviderConnectionRow
            {
                ConnectionId = Guid.NewGuid(),
                OrganizationId = organization,
                Provider = provider,
                ServiceUrl = address
            };
            db.ProviderConnections.Add(connection);
        }

        return Map(connection, workspaceId);
    }, cancellationToken);

    private Guid? Organization(WorkspaceDbContext db, Guid workspaceId) => access.Allows(workspaceId)
        ? db.Workspaces.Where(row => row.WorkspaceId == workspaceId).Select(row => (Guid?)row.OrganizationId).SingleOrDefault() : null;

    private static WorkspaceProviderConnection Map(ProviderConnectionRow row, Guid workspaceId) =>
        new(row.ConnectionId, workspaceId, row.Provider, new Uri(row.ServiceUrl));
}
