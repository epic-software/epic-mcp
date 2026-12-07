using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;
using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Resolves the provider endpoints of an authorized workspace.
/// </summary>
/// <remarks>
/// A workspace gets only the endpoints that are linked to it. An endpoint of another workspace is not listed
/// and is not found, also when both workspaces are of one organization. A workspace outside the operator's
/// limit has no endpoints and registers none. Instances hold no mutable state and are safe for concurrent calls.
/// </remarks>
/// <param name="work">Runs each operation with its own context.</param>
/// <param name="access">The operator's workspace limit applied to every read and registration.</param>
internal sealed class SqliteWorkspaceProviderConnections(WorkspaceUnitOfWork work, WorkspaceAccess access) : IWorkspaceProviderConnections
{
    /// <inheritdoc />
    public WorkspaceProviderConnection[] List(Guid workspaceId, CancellationToken cancellationToken) =>
        access.Allows(workspaceId)
            ? work.Read(db => ProviderConnectionStore.LinkedTo(db, workspaceId)
                .OrderBy(row => row.ServiceUrl).ThenBy(row => row.Provider).AsEnumerable()
                .Select(row => Map(row, workspaceId)).ToArray(), cancellationToken)
            : [];

    /// <inheritdoc />
    public WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken) =>
        access.Allows(workspaceId)
            ? work.Read(db => ProviderConnectionStore.LinkedTo(db, workspaceId)
                .SingleOrDefault(row => row.ConnectionId == connectionId) is { } row ? Map(row, workspaceId) : null, cancellationToken)
            : null;

    /// <inheritdoc />
    public WorkspaceProviderConnection? Register(Guid workspaceId, string provider, Uri serviceUrl, CancellationToken cancellationToken)
        => work.Write<WorkspaceProviderConnection?>(db =>
    {
        if (Organization(db, workspaceId) is not { } organization)
        {
            return null;
        }

        RemoteProvider remoteProvider = provider switch
        {
            "GitHub" => RemoteProvider.GitHub,
            "AzureDevOps" => RemoteProvider.AzureDevOps,
            _ => throw new ArgumentException("Choose a supported provider.", nameof(provider))
        };
        ProviderConnectionRow connection = ProviderConnectionStore.FindOrAdd(db, organization, remoteProvider, serviceUrl.AbsoluteUri.TrimEnd('/'));
        ProviderConnectionStore.Link(db, workspaceId, connection);
        return Map(connection, workspaceId);
    }, cancellationToken);

    private Guid? Organization(WorkspaceDbContext db, Guid workspaceId) => access.Allows(workspaceId)
        ? db.Workspaces.Where(row => row.WorkspaceId == workspaceId).Select(row => (Guid?)row.OrganizationId).SingleOrDefault() : null;

    private static WorkspaceProviderConnection Map(ProviderConnectionRow row, Guid workspaceId) =>
        Uri.TryCreate(row.ServiceUrl, UriKind.Absolute, out Uri? serviceUrl)
            ? new(row.ConnectionId, workspaceId, StoredRemoteProvider.Write(row.Provider), serviceUrl)
            : throw new InvalidDataException("A retained Workspace provider has an invalid service URL.");
}
