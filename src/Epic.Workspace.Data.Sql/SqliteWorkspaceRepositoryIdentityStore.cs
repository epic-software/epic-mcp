using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;

namespace Epic.Workspace.Data.Sql;

/// <summary>Retains a verified GitHub identity in the existing workspace catalog.</summary>
internal sealed class SqliteWorkspaceRepositoryIdentityStore(WorkspaceUnitOfWork unitOfWork, WorkspaceAccess access) : IWorkspaceRepositoryIdentityStore
{
    /// <inheritdoc/>
    public bool TryPin(Guid workspaceId, Guid repositoryId, ProviderRepositoryDto identity, Uri repositoryUrl, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!access.Allows(workspaceId) || identity.Provider != "github")
        {
            return false;
        }

        using WorkspaceDbContext db = unitOfWork.BeginWrite(cancellationToken);
        Guid organization = WorkspaceCatalogScope.OrganizationId;
        if (!db.WorkspaceRepositories.Any(row =>
            row.WorkspaceId == workspaceId && row.RepositoryId == repositoryId && row.OrganizationId == organization))
        {
            return false;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(identity.Organization, nameof(identity.Organization));
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.NativeRepositoryId, nameof(identity.NativeRepositoryId));

        RepositoryRemoteRow[] remotes = db.RepositoryRemotes.Where(row => row.RepositoryId == repositoryId).ToArray();
        RepositoryRemoteRow[] hosted = remotes.Where(row => row.ConnectionId is not null).ToArray();
        if (hosted.Length != 0)
        {
            return hosted.All(row => StoredProviderIdentity.Read(row.ProviderIdentity) == identity);
        }

        const string serviceUrl = "https://github.com";
        ProviderConnectionRow? connection = db.ProviderConnections.SingleOrDefault(row =>
            row.OrganizationId == organization && row.Provider == "GitHub" && row.ServiceUrl == serviceUrl);
        if (connection is null)
        {
            connection = new ProviderConnectionRow
            {
                ConnectionId = Guid.NewGuid(),
                OrganizationId = organization,
                Provider = "GitHub",
                ServiceUrl = serviceUrl
            };
            db.ProviderConnections.Add(connection);
        }

        db.RepositoryRemotes.Add(new RepositoryRemoteRow
        {
            RepositoryId = repositoryId,
            Ordinal = remotes.Length == 0 ? 0 : remotes.Max(row => row.Ordinal) + 1,
            OrganizationId = organization,
            CloneUrl = repositoryUrl.AbsoluteUri,
            ConnectionId = connection.ConnectionId,
            RepositoryLocator = repositoryUrl.AbsolutePath.Trim('/'),
            ProviderIdentity = StoredProviderIdentity.Write(identity)
        });
        WorkspaceUnitOfWork.SaveAndCommit(db, cancellationToken);
        return true;
    }
}
