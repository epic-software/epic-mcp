using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;
using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Resolves provider endpoints in the organization of an authorized workspace.
/// </summary>
internal sealed class SqliteWorkspaceProviderConnections(WorkspaceUnitOfWork work, WorkspaceAccess access) : IWorkspaceProviderConnections
{
    /// <inheritdoc />
    public WorkspaceProviderConnection[] List(Guid workspaceId, CancellationToken cancellationToken) =>
        work.Read(db => Organization(db, workspaceId) is { } organization
            ? db.ProviderConnections.Where(row => row.OrganizationId == organization).OrderBy(row => row.ServiceUrl).AsEnumerable()
                .Select(row => Map(row, workspaceId)).ToArray()
            : [], cancellationToken);

    /// <inheritdoc />
    public WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken) =>
        work.Read(db => Organization(db, workspaceId) is { } organization
            && db.ProviderConnections.SingleOrDefault(row => row.OrganizationId == organization && row.ConnectionId == connectionId) is { } row
            ? Map(row, workspaceId) : null, cancellationToken);

    /// <inheritdoc />
    public WorkspaceProviderConnection? Register(Guid workspaceId, string provider, Uri serviceUrl, CancellationToken cancellationToken)
        => work.Write<WorkspaceProviderConnection?>(db =>
    {
        if (Organization(db, workspaceId) is not { } organization)
        {
            return null;
        }

        return Map(ProviderConnectionStore.FindOrAdd(db, organization, provider switch
        {
            "GitHub" => RemoteProvider.GitHub,
            "AzureDevOps" => RemoteProvider.AzureDevOps,
            _ => throw new ArgumentException("Choose a supported provider.", nameof(provider))
        }, serviceUrl.AbsoluteUri.TrimEnd('/')), workspaceId);
    }, cancellationToken);

    private Guid? Organization(WorkspaceDbContext db, Guid workspaceId) => access.Allows(workspaceId)
        ? db.Workspaces.Where(row => row.WorkspaceId == workspaceId).Select(row => (Guid?)row.OrganizationId).SingleOrDefault() : null;

    private static WorkspaceProviderConnection Map(ProviderConnectionRow row, Guid workspaceId) =>
        Uri.TryCreate(row.ServiceUrl, UriKind.Absolute, out Uri? serviceUrl)
            ? new(row.ConnectionId, workspaceId, StoredRemoteProvider.Write(row.Provider), serviceUrl)
            : throw new InvalidDataException("A retained Workspace provider has an invalid service URL.");
}
