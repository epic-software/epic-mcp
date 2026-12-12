using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Verifies the shared connection policy: connections are pooled, and a process can still hand its database file over.
/// </summary>
/// <remarks>
/// Other tests of this assembly run at the same time and release the pooled connections of the whole
/// process when they clean up. So these tests assert only what holds after a release, never that a
/// pooled connection is still open.
/// </remarks>
[Property("Requirement", "database-connection-policy")]
public sealed class DatabaseConnectionPolicyTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private ServiceProvider Sut => Compose(Path.Combine(_directory.Path, "epic.db"));

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task ConnectionString_PoolsConnectionsAndEnforcesForeignKeys()
    {
        // Arrange
        string path = Path.Combine(Path.GetTempPath(), "epic-contracts", "policy.db");

        // Act
        var policy = new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadWrite));

        // Assert
        await Assert.That(policy.DataSource).IsEqualTo(path);
        await Assert.That(policy.Pooling).IsTrue();
        await Assert.That(policy.ForeignKeys).IsTrue();
        await Assert.That(policy.Mode).IsEqualTo(SqliteOpenMode.ReadWrite);
        await Assert.That(policy.DefaultTimeout).IsEqualTo(30);
        await Assert.That(new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadOnly)).Pooling).IsFalse();
    }

    /// <summary>
    /// The installers move the database file after a maintenance command. That needs one file and no open handle.
    /// </summary>
    [Test, NotInParallel]
    public async Task ReleasePooledConnections_AfterWrites_LeavesOneFileThatCanBeMoved()
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await TestDatabase.CreateAsync(path);

        // Act
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "pooled", "Pooled");

        // Assert
        await using (ServiceProvider provider = Sut)
        {
            await Assert.That(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(
                workspace, new Dictionary<Guid, (string, string?)>(), CancellationToken.None)).IsTrue();
            await Assert.That(provider.GetRequiredService<IWorkspaceCatalogQueryService>().FindWorkspace(workspace.Id)!.Id).IsEqualTo(workspace.Id);
        }

        string[] history;
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            history = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        }

        EpicDatabase.ReleasePooledConnections();

        await Assert.That(File.Exists(path + "-wal")).IsFalse();
        await Assert.That(File.Exists(path + "-shm")).IsFalse();
        string moved = Path.Combine(_directory.Path, "moved.db");
        File.Move(path, moved);

        await EpicDatabaseMigrator.ApplyAsync(moved);
        await using EpicDbContext reopened = EpicDbContextFactory.Create(moved);
        await Assert.That(await reopened.Database.GetAppliedMigrationsAsync()).IsEquivalentTo(history, CollectionOrdering.Matching);
        await using ServiceProvider movedProvider = Compose(moved);
        await Assert.That(movedProvider.GetRequiredService<IWorkspaceCatalogQueryService>().FindWorkspace(workspace.Id)!.Id).IsEqualTo(workspace.Id);
    }

    [Test, NotInParallel]
    public async Task ReleasePooledConnections_NextOperation_OpensTheDatabaseAgain()
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await TestDatabase.CreateAsync(path);
        await using ServiceProvider provider = Sut;
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "reopened", "Reopened");

        // Act
        var actual = provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(
            workspace, new Dictionary<Guid, (string, string?)>(), CancellationToken.None);

        // Assert
        await Assert.That(actual).IsTrue();

        EpicDatabase.ReleasePooledConnections();

        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        await Assert.That(catalog.FindWorkspace(workspace.Id)!.Id).IsEqualTo(workspace.Id);
        await Assert.That((catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId).Single()).Id).IsEqualTo(workspace.Id);
    }

    /// <summary>
    /// The provider removes a registered SQL function when a connection goes back to the pool, so the
    /// search function must be registered again on every open.
    /// </summary>
    [Test]
    public async Task TextSearch_OnAConnectionAnEarlierOperationUsed_StillFindsItsFunction()
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await TestDatabase.CreateAsync(path);
        await using ServiceProvider provider = Sut;
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "search", "Search");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");

        // Act
        var actual = provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsTrue();
        var findings = new FindingService(provider.GetRequiredService<IFindingStorageService>(),
            provider.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        await findings.RegisterAsync(new RegisterFindingRequest("pooled-search", "Finding needle", "Description needle", "owner", "repo",
            "revision", 1, "High", "", repository.Id), CancellationToken.None);

        for (int attempt = 0; attempt < 3; attempt++)
        {
            await Assert.That(await findings.QueryAsync("needle", CancellationToken.None)).HasSingleItem();
            await Assert.That(await findings.QueryAsync("haystack", CancellationToken.None)).IsEmpty();
        }
    }

    /// <summary>
    /// The database holds pull request text, so no other local account may read a database Epic creates.
    /// </summary>
    [Test, Timeout(120_000)]
    public async Task Prepare_CreatesADatabaseAndFolderOnlyTheirOwnerCanRead(CancellationToken cancellationToken)
    {
        // Arrange
        string folder = Path.Combine(_directory.Path, "new-folder");
        string path = Path.Combine(folder, "epic.db");

        // Act
        await using (EpicDbContext database = EpicDbContextFactory.Create(path))
        {
            await EpicDatabaseMigrator.ApplyAsync(database, cancellationToken, preparationTimeout: CancellationToken.None);
        }

        // Assert
        await Assert.That(File.Exists(path)).IsTrue();
        if (OperatingSystem.IsWindows())
        {
            // A file under the user profile inherits an access list for that user, so there is no mode to check.
            return;
        }

        await Assert.That(File.GetUnixFileMode(path)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await Assert.That(File.GetUnixFileMode(folder)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        foreach (string sidecar in Directory.EnumerateFiles(folder))
        {
            await Assert.That(File.GetUnixFileMode(sidecar)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static ServiceProvider Compose(string path)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
        services.AddReviewsPersistence(path);
        return services.BuildServiceProvider();
    }
}
