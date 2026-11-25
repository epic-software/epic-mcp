using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Workspace.Data.Sql;

/// <summary>Retains a verified GitHub identity in the existing workspace catalog.</summary>
internal sealed class SqliteWorkspaceRepositoryIdentityStore(string databasePath, WorkspaceAccess access) : IWorkspaceRepositoryIdentityStore
{
    public bool TryPin(Guid workspaceId, Guid repositoryId, ProviderRepositoryDto identity, Uri repositoryUrl, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!access.Allows(workspaceId) || identity.Provider != "github")
        {
            return false;
        }

        using var db = WorkspaceDbContext.Create(databasePath);
        using IDbContextTransaction transaction = db.Database.BeginTransaction();
        string workspace = workspaceId.ToString("D");
        string repository = repositoryId.ToString("D");
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        if (!db.Set<WorkspaceRepositoryRow>().Any(row =>
            row.WorkspaceId == workspace && row.RepositoryId == repository && row.OrganizationId == organization))
        {
            return false;
        }

        var providerIdentity = new RepositoryIdentity(identity.Provider, identity.Organization, identity.NativeRepositoryId);
        RepositoryRemoteRow[] remotes = db.Set<RepositoryRemoteRow>().Where(row => row.RepositoryId == repository).ToArray();
        RepositoryRemoteRow[] hosted = remotes.Where(row => row.ConnectionId != null).ToArray();
        if (hosted.Length != 0)
        {
            return hosted.All(row => row.ProviderIdentity == providerIdentity);
        }

        const string serviceUrl = "https://github.com";
        ProviderConnectionRow? connection = db.Set<ProviderConnectionRow>().SingleOrDefault(row =>
            row.OrganizationId == organization && row.Provider == "GitHub" && row.ServiceUrl == serviceUrl);
        if (connection is null)
        {
            connection = new ProviderConnectionRow(Guid.NewGuid().ToString("D"), organization, "GitHub", serviceUrl);
            db.Add(connection);
        }

        int ordinal = remotes.Length == 0 ? 0 : remotes.Max(row => row.Ordinal) + 1;
        db.Add(new RepositoryRemoteRow(repository, ordinal, organization, repositoryUrl.AbsoluteUri,
            connection.ConnectionId, repositoryUrl.AbsolutePath.Trim('/'), providerIdentity));
        cancellationToken.ThrowIfCancellationRequested();
        db.SaveChanges();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return true;
    }
}
