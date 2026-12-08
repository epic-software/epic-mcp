using System.Data;
using System.Reflection;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests;

/// <summary>
/// Exercises SQLite catalog queries and verifies the compiled Workspace boundary.
/// </summary>
[Property("Requirement", "workspace-catalog-contracts")]
public sealed class WorkspaceCatalogTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private SqliteWorkspaceCatalogQueryService Sut => new SqliteWorkspaceCatalogQueryService(Path.Combine(_directory.Path, "epic.db"));

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task HostedIdentities_KeepOpaqueProviderValuesAndUnresolvedLinksWithoutExposingDomainModels()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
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
        IWorkspaceCatalogQueryService catalog = Sut;

        // Act
        RepositoryRegistration? actual = catalog.FindRepository(Guid.NewGuid());

        // Assert
        await Assert.That(actual).IsNull();
        RepositoryRegistration registration = catalog.FindRepository(repositoryId)!;
        await Assert.That(registration.RepositoryId).IsEqualTo(repositoryId);
        await Assert.That(registration.HostedRepositories.Count).IsEqualTo(2);
        await Assert.That(registration.HostedRepositories[0].Identity).IsNull();
        HostedRepository hosted = registration.HostedRepositories[1];
        await Assert.That(hosted.ConnectionId).IsEqualTo(connectionId);
        await Assert.That(hosted.RepositoryLocator).IsEqualTo("opaque/locator");
        await Assert.That(hosted.Identity).IsEqualTo(new ProviderRepositoryDto(identity.Provider, identity.Organization, identity.NativeRepositoryId));
        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);
        await Assert.That(await reopened.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM RepositoryRemotes").SingleAsync()).IsEqualTo(3);
        await Assert.That(await reopened.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM PullRequests").SingleAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task Catalog_UsesItsOwnConnectionAndCannotSeeUncommittedWorkspaceChanges()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        (Guid workspaceId, Guid _) = await SeedAsync(path);
        using var db = new SqliteConnection(EpicDatabase.ConnectionString(path));

        // Act
        db.Open();

        // Assert
        using (SqliteTransaction transaction = db.BeginTransaction(deferred: false))
        {
            IWorkspaceCatalogQueryService catalog = Sut;
            using SqliteCommand remove = db.CreateCommand();
            remove.Transaction = transaction;
            remove.CommandText = "DELETE FROM WorkspaceRepositories WHERE WorkspaceId = $workspace";
            remove.Parameters.AddWithValue("$workspace", workspaceId.ToString("D"));
            remove.ExecuteNonQuery();
            await Assert.That(catalog.ListRepositories(workspaceId)).HasSingleItem();
            await Assert.That(Sut.ListRepositories(workspaceId)).HasSingleItem();
            await Assert.That(db.State).IsEqualTo(ConnectionState.Open);
            transaction.Rollback();
        }
        await Assert.That(Sut.ListRepositories(workspaceId)).HasSingleItem();
        await Assert.That(db.State).IsEqualTo(ConnectionState.Open);
    }

    [Test]
    public async Task Catalog_RefreshesCommittedFactsIndependentlyOfAnotherOwnersReadSnapshot()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        (Guid workspaceId, Guid _) = await SeedAsync(path);
        using var db = new SqliteConnection(EpicDatabase.ConnectionString(path));
        db.Open();
        using SqliteTransaction snapshot = db.BeginTransaction(deferred: true);
        IWorkspaceCatalogQueryService catalog = Sut;

        // Act
        IReadOnlyList<RepositoryCheckout> actual = catalog.ListRepositories(workspaceId);

        // Assert
        await Assert.That(actual).HasSingleItem();
        using (var writer = new SqliteConnection(EpicDatabase.ConnectionString(path)))
        {
            writer.Open();
            using SqliteCommand remove = writer.CreateCommand();
            remove.CommandText = "DELETE FROM WorkspaceRepositories WHERE WorkspaceId = $workspace";
            remove.Parameters.AddWithValue("$workspace", workspaceId.ToString("D"));
            remove.ExecuteNonQuery();
        }
        await Assert.That(catalog.ListRepositories(workspaceId)).IsEmpty();
        await Assert.That(Sut.ListRepositories(workspaceId)).IsEmpty();
        snapshot.Commit();
    }

    [Test]
    public async Task RepositoryQueries_WhenTheDatabaseIsUnavailable_ReportWorkspaceStorageFailure()
    {
        // Arrange
        SqliteWorkspaceCatalogQueryService catalog = Sut;

        // Act
        Func<IReadOnlyList<RepositoryCheckout>> list = () => catalog.ListRepositories(Guid.NewGuid());
        Func<RepositoryRegistration?> find = () => catalog.FindRepository(Guid.NewGuid());

        // Assert
        WorkspaceStorageException assignments = (await Assert.That(list).ThrowsExactly<WorkspaceStorageException>())!;
        WorkspaceStorageException repository = (await Assert.That(find).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(assignments.OutcomeUnknown).IsFalse();
        await Assert.That(repository.OutcomeUnknown).IsFalse();
    }

    /// <summary>
    /// Verifies the published Workspace types depend only on the framework and shared primitives.
    /// </summary>
    [Test]
    public async Task PublishedContract_HasNoDomainPersistenceOrTransportDependency()
    {
        // Arrange

        // Act
        AssemblyName[] references = typeof(IWorkspaceCatalogQueryService).Assembly.GetReferencedAssemblies();

        // Assert
        await Assert.That(references).DoesNotContain(reference =>
            reference.Name != "Epic.Primitives" && reference.Name?.StartsWith("System.", StringComparison.Ordinal) != true);
    }

    private static async Task<(Guid WorkspaceId, Guid RepositoryId)> SeedAsync(string path)
    {
        await Epic.Testing.TestDatabase.CreateAsync(path);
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
