using Epic.Configuration;
using Epic.Providers.Contracts.Repositories;
using System.Data;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Labs.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "workspace-catalog-contracts")]
public sealed class WorkspaceCatalogTests
{
    [Fact]
    public async Task HostedIdentities_KeepOpaqueProviderValuesAndUnresolvedLinksWithoutExposingDomainModels()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var repositoryId = Guid.NewGuid();
        var connectionId = Guid.NewGuid();
        var organization = Guid.NewGuid().ToString("D");
        var identity = new Epic.Labs.Workspace.Domain.RepositoryIdentity("ado", "https://dev.azure.com/team", "opaque/native:id");
        await using (var db = EpicDbContextFactory.Create(path))
        {
            db.AddRange(new RepositoryRow { RepositoryId = repositoryId.ToString("D"), OrganizationId = organization, Origin = "Local" },
                new ProviderConnectionRow(connectionId.ToString("D"), organization, "AzureDevOps", "https://dev.azure.com/team"),
                new RepositoryRemoteRow(repositoryId.ToString("D"), 0, organization, "https://example.test/clone", null, null, null),
                new RepositoryRemoteRow(repositoryId.ToString("D"), 1, organization, "https://example.test/legacy", connectionId.ToString("D"), "legacy/locator", null),
                new RepositoryRemoteRow(repositoryId.ToString("D"), 2, organization, "https://example.test/hosted", connectionId.ToString("D"), "opaque/locator", identity));
            await db.SaveChangesAsync();
        }
        IWorkspaceCatalog catalog = new SqlWorkspaceCatalog(path);
        Assert.Null(catalog.FindRepository(Guid.NewGuid()));
        var registration = catalog.FindRepository(repositoryId)!;
        Assert.Equal(repositoryId, registration.RepositoryId);
        Assert.Equal(2, registration.HostedRepositories.Count);
        Assert.Null(registration.HostedRepositories[0].Identity);
        var hosted = registration.HostedRepositories[1];
        Assert.Equal(connectionId, hosted.ConnectionId);
        Assert.Equal("opaque/locator", hosted.RepositoryLocator);
        Assert.Equal(new ProviderRepositoryDto(identity.Provider, identity.Organization, identity.NativeRepositoryId), hosted.Identity);
        await using var reopened = EpicDbContextFactory.Create(path);
        Assert.Equal(3, await reopened.Set<RepositoryRemoteRow>().CountAsync());
        Assert.Empty(await reopened.Set<Epic.Labs.Reviews.Domain.PullRequests.PullRequest>().ToArrayAsync());
    }

    [Fact]
    public async Task BorrowedCatalog_SeesUncommittedChangesAndLeavesTransactionOwnershipWithItsCaller()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        var (workspaceId, _) = await SeedAsync(path);
        using var db = new SqliteConnection(EpicDatabase.ConnectionString(path));
        db.Open();
        using (var transaction = db.BeginTransaction(deferred: false))
        {
            IWorkspaceCatalog catalog = new SqlWorkspaceCatalog(db, transaction);
            using var remove = db.CreateCommand();
            remove.Transaction = transaction;
            remove.CommandText = "DELETE FROM WorkspaceRepositories WHERE WorkspaceId = $workspace";
            remove.Parameters.AddWithValue("$workspace", workspaceId.ToString("D"));
            remove.ExecuteNonQuery();
            Assert.Empty(catalog.ListRepositories(workspaceId));
            Assert.Single(new SqlWorkspaceCatalog(path).ListRepositories(workspaceId));
            Assert.Equal(ConnectionState.Open, db.State);
            transaction.Rollback();
        }
        Assert.Single(new SqlWorkspaceCatalog(db).ListRepositories(workspaceId));
        Assert.Equal(ConnectionState.Open, db.State);
    }

    [Fact]
    public async Task BorrowedCatalog_PreservesAReadSnapshotAcrossConcurrentMembershipChanges()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        var (workspaceId, _) = await SeedAsync(path);
        using var db = new SqliteConnection(EpicDatabase.ConnectionString(path));
        db.Open();
        using var snapshot = db.BeginTransaction(deferred: true);
        IWorkspaceCatalog catalog = new SqlWorkspaceCatalog(db, snapshot);
        Assert.Single(catalog.ListRepositories(workspaceId));
        using (var writer = new SqliteConnection(EpicDatabase.ConnectionString(path)))
        {
            writer.Open();
            using var remove = writer.CreateCommand();
            remove.CommandText = "DELETE FROM WorkspaceRepositories WHERE WorkspaceId = $workspace";
            remove.Parameters.AddWithValue("$workspace", workspaceId.ToString("D"));
            remove.ExecuteNonQuery();
        }
        Assert.Single(catalog.ListRepositories(workspaceId));
        Assert.Empty(new SqlWorkspaceCatalog(path).ListRepositories(workspaceId));
        snapshot.Commit();
    }

    [Fact]
    public void PublishedContract_HasNoDomainPersistenceOrTransportDependency()
    {
        var references = typeof(IWorkspaceCatalog).Assembly.GetReferencedAssemblies();
        Assert.Equal(new[] { "Epic.Providers.Contracts" }, references.Where(reference => !reference.Name!.StartsWith("System.", StringComparison.Ordinal))
            .Select(reference => reference.Name).Order(StringComparer.Ordinal));
    }

    private static async Task<(Guid WorkspaceId, Guid RepositoryId)> SeedAsync(string path)
    {
        await EpicDatabaseMigrator.ApplyAsync(path);
        var workspaceId = Guid.NewGuid();
        var repositoryId = Guid.NewGuid();
        var organization = InstallationDefaults.OrganizationId.ToString("D");
        await using var db = EpicDbContextFactory.Create(path);
        db.AddRange(new WorkspaceRow(workspaceId.ToString("D"), organization, "catalog", "Catalog"),
            new RepositoryRow { RepositoryId = repositoryId.ToString("D"), OrganizationId = organization, Origin = "Local" },
            new WorkspaceRepositoryRow(repositoryId.ToString("D"), workspaceId.ToString("D"), organization, "Repository", "REPOSITORY", "C:/repo"));
        await db.SaveChangesAsync();
        return (workspaceId, repositoryId);
    }
}
