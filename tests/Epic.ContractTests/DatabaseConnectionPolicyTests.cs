using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Findings;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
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
[Trait("Requirement", "database-connection-policy")]
public sealed class DatabaseConnectionPolicyTests
{
    [Fact]
    public void ConnectionString_PoolsConnectionsAndEnforcesForeignKeys()
    {
        string path = Path.Combine(Path.GetTempPath(), "epic-contracts", "policy.db");

        var policy = new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadWrite));

        Assert.Equal(path, policy.DataSource);
        Assert.True(policy.Pooling);
        Assert.True(policy.ForeignKeys);
        Assert.Equal(SqliteOpenMode.ReadWrite, policy.Mode);
        Assert.Equal(30, policy.DefaultTimeout);
        Assert.False(new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadOnly)).Pooling);
    }

    /// <summary>
    /// The installers move the database file after a maintenance command. That needs one file and no open handle.
    /// </summary>
    [Fact]
    public async Task ReleasePooledConnections_AfterWrites_LeavesOneFileThatCanBeMoved()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "pooled", "Pooled");
        await using (ServiceProvider provider = Compose(path))
        {
            Assert.True(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(
                workspace, new Dictionary<Guid, (string, string?)>(), CancellationToken.None));
            Assert.Equal(workspace.Id, provider.GetRequiredService<IWorkspaceCatalogQueryService>().FindWorkspace(workspace.Id)!.Id);
        }

        string[] history;
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            history = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        }

        EpicDatabase.ReleasePooledConnections();

        Assert.False(File.Exists(path + "-wal"));
        Assert.False(File.Exists(path + "-shm"));
        string moved = Path.Combine(directory.Path, "moved.db");
        File.Move(path, moved);

        await EpicDatabaseMigrator.ApplyAsync(moved);
        await using EpicDbContext reopened = EpicDbContextFactory.Create(moved);
        Assert.Equal(history, await reopened.Database.GetAppliedMigrationsAsync());
        await using ServiceProvider movedProvider = Compose(moved);
        Assert.Equal(workspace.Id, movedProvider.GetRequiredService<IWorkspaceCatalogQueryService>().FindWorkspace(workspace.Id)!.Id);
    }

    [Fact]
    public async Task ReleasePooledConnections_NextOperation_OpensTheDatabaseAgain()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using ServiceProvider provider = Compose(path);
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "reopened", "Reopened");
        Assert.True(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(
            workspace, new Dictionary<Guid, (string, string?)>(), CancellationToken.None));

        EpicDatabase.ReleasePooledConnections();

        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        Assert.Equal(workspace.Id, catalog.FindWorkspace(workspace.Id)!.Id);
        Assert.Equal(workspace.Id, Assert.Single(catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId)).Id);
    }

    /// <summary>
    /// The provider removes a registered SQL function when a connection goes back to the pool, so the
    /// search function must be registered again on every open.
    /// </summary>
    [Fact]
    public async Task TextSearch_OnAConnectionAnEarlierOperationUsed_StillFindsItsFunction()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using ServiceProvider provider = Compose(path);
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "search", "Search");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");
        Assert.True(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None));
        var findings = new FindingService(provider.GetRequiredService<IFindingStorageService>(),
            provider.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        await findings.RegisterAsync(new RegisterFindingRequest("pooled-search", "Finding needle", "Description needle", "owner", "repo",
            "revision", 1, "High", "", repository.Id), CancellationToken.None);

        for (int attempt = 0; attempt < 3; attempt++)
        {
            Assert.Single(await findings.QueryAsync("needle", CancellationToken.None));
            Assert.Empty(await findings.QueryAsync("haystack", CancellationToken.None));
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
