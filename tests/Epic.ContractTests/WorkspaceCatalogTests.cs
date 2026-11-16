using System.Data;
using System.Reflection;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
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
        var identity = new Epic.Workspace.Domain.RepositoryIdentity("ado", "https://dev.azure.com/team", "opaque/native:id");
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertRepository(repositoryId.ToString("D"), organization, "Local");
            db.InsertProvider(connectionId.ToString("D"), organization, "AzureDevOps", "https://dev.azure.com/team");
            db.InsertRemote(repositoryId.ToString("D"), 0, organization, "https://example.test/clone", null, null, null);
            db.InsertRemote(repositoryId.ToString("D"), 1, organization, "https://example.test/legacy", connectionId.ToString("D"), "legacy/locator", null);
            db.InsertRemote(repositoryId.ToString("D"), 2, organization, "https://example.test/hosted", connectionId.ToString("D"), "opaque/locator", System.Text.Json.JsonSerializer.Serialize(identity));
        }
        IWorkspaceCatalogQueryService catalog = new SqliteWorkspaceCatalogQueryService(path);
        Assert.Null(catalog.FindRepository(Guid.NewGuid()));
        RepositoryRegistration registration = catalog.FindRepository(repositoryId)!;
        Assert.Equal(repositoryId, registration.RepositoryId);
        Assert.Equal(2, registration.HostedRepositories.Count);
        Assert.Null(registration.HostedRepositories[0].Identity);
        HostedRepository hosted = registration.HostedRepositories[1];
        Assert.Equal(connectionId, hosted.ConnectionId);
        Assert.Equal("opaque/locator", hosted.RepositoryLocator);
        Assert.Equal(new ProviderRepositoryDto(identity.Provider, identity.Organization, identity.NativeRepositoryId), hosted.Identity);
        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);
        Assert.Equal(3, await reopened.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM RepositoryRemotes").SingleAsync());
        Assert.Equal(0, await reopened.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM PullRequests").SingleAsync());
    }

    [Fact]
    public async Task Catalog_UsesItsOwnConnectionAndCannotSeeUncommittedWorkspaceChanges()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        (Guid workspaceId, Guid _) = await SeedAsync(path);
        using var db = new SqliteConnection(EpicDatabase.ConnectionString(path));
        db.Open();
        using (SqliteTransaction transaction = db.BeginTransaction(deferred: false))
        {
            IWorkspaceCatalogQueryService catalog = new SqliteWorkspaceCatalogQueryService(path);
            using SqliteCommand remove = db.CreateCommand();
            remove.Transaction = transaction;
            remove.CommandText = "DELETE FROM WorkspaceRepositories WHERE WorkspaceId = $workspace";
            remove.Parameters.AddWithValue("$workspace", workspaceId.ToString("D"));
            remove.ExecuteNonQuery();
            Assert.Single(catalog.ListRepositories(workspaceId));
            Assert.Single(new SqliteWorkspaceCatalogQueryService(path).ListRepositories(workspaceId));
            Assert.Equal(ConnectionState.Open, db.State);
            transaction.Rollback();
        }
        Assert.Single(new SqliteWorkspaceCatalogQueryService(path).ListRepositories(workspaceId));
        Assert.Equal(ConnectionState.Open, db.State);
    }

    [Fact]
    public async Task Catalog_RefreshesCommittedFactsIndependentlyOfAnotherOwnersReadSnapshot()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        (Guid workspaceId, Guid _) = await SeedAsync(path);
        using var db = new SqliteConnection(EpicDatabase.ConnectionString(path));
        db.Open();
        using SqliteTransaction snapshot = db.BeginTransaction(deferred: true);
        IWorkspaceCatalogQueryService catalog = new SqliteWorkspaceCatalogQueryService(path);
        Assert.Single(catalog.ListRepositories(workspaceId));
        using (var writer = new SqliteConnection(EpicDatabase.ConnectionString(path)))
        {
            writer.Open();
            using SqliteCommand remove = writer.CreateCommand();
            remove.CommandText = "DELETE FROM WorkspaceRepositories WHERE WorkspaceId = $workspace";
            remove.Parameters.AddWithValue("$workspace", workspaceId.ToString("D"));
            remove.ExecuteNonQuery();
        }
        Assert.Empty(catalog.ListRepositories(workspaceId));
        Assert.Empty(new SqliteWorkspaceCatalogQueryService(path).ListRepositories(workspaceId));
        snapshot.Commit();
    }

    [Fact]
    public void PublishedContract_HasNoDomainPersistenceOrTransportDependency()
    {
        AssemblyName[] references = typeof(IWorkspaceCatalogQueryService).Assembly.GetReferencedAssemblies();
        Assert.All(references, reference => Assert.StartsWith("System.", reference.Name!, StringComparison.Ordinal));
    }

    private static async Task<(Guid WorkspaceId, Guid RepositoryId)> SeedAsync(string path)
    {
        await EpicDatabaseMigrator.ApplyAsync(path);
        var workspaceId = Guid.NewGuid();
        var repositoryId = Guid.NewGuid();
        var organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(workspaceId.ToString("D"), organization, "catalog", "Catalog");
        db.InsertRepository(repositoryId.ToString("D"), organization, "Local");
        db.InsertCheckout(repositoryId.ToString("D"), workspaceId.ToString("D"), organization, "Repository", "REPOSITORY", "C:/repo");
        return (workspaceId, repositoryId);
    }
}
