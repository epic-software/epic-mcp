using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Workspace;
using Epic.Workspace.Catalog.Data.Sql;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

[Trait("Requirement", "workspace-ef-persistence")]
public sealed class WorkspaceEfPersistenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Registration_ReplaysTheRetainedRequestAndRejectsChangedData(bool populated)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using var provider = Services(path);
        var store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        var id = Guid.NewGuid();
        var organization = Guid.NewGuid();
        var first = Candidate(id, organization, populated);
        Assert.True(store.TryRegister(first.Workspace, first.Paths, CancellationToken.None));
        var retained = Assert.Single(store.List(organization));
        var retry = Candidate(id, organization, populated);
        Assert.True(store.TryRegister(retry.Workspace, retry.Paths, CancellationToken.None));
        Assert.Equal(retained.Repositories, Assert.Single(store.List(organization)).Repositories);
        Assert.False(store.TryRegister(new(id, organization, "draft", "Changed"), first.Paths, CancellationToken.None));
        Assert.False(store.TryRegister(new(id, Guid.NewGuid(), "draft", "Workspace"), first.Paths, CancellationToken.None));
        Assert.Empty(store.List(Guid.NewGuid()));
        if (!populated) return;
        var repository = Assert.Single(retained.Repositories);
        Assert.Equal("Repository", repository.Name);
        Assert.Equal("REPO", repository.ShortKey);
        Assert.Equal("C:/repo", store.CheckoutPath(organization, id, repository.Id));
        Assert.Null(store.CheckoutPath(Guid.NewGuid(), id, repository.Id));
        Assert.Null(store.CheckoutPath(organization, Guid.NewGuid(), repository.Id));
        Assert.Null(store.CheckoutPath(organization, id, Guid.NewGuid()));
        var retryId = Assert.Single(retry.Workspace.Repositories).RepositoryId;
        retry.Paths[retryId] = ("C:/changed", "REPO");
        Assert.False(store.TryRegister(retry.Workspace, retry.Paths, CancellationToken.None));
        retry.Paths[retryId] = ("C:/repo", "CHANGED");
        Assert.False(store.TryRegister(retry.Workspace, retry.Paths, CancellationToken.None));
    }

    [Fact]
    public async Task Registration_ConcurrentRetriesRetainOneWorkspaceAndRepository()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using var provider = Services(path);
        var store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        var id = Guid.NewGuid();
        var organization = Guid.NewGuid();
        var candidates = new[] { Candidate(id, organization, true), Candidate(id, organization, true) };
        using var start = new ManualResetEventSlim();
        var attempts = candidates.Select(candidate => Task.Run(() =>
        {
            start.Wait();
            return store.TryRegister(candidate.Workspace, candidate.Paths, CancellationToken.None);
        })).ToArray();
        start.Set();
        Assert.All(await Task.WhenAll(attempts), Assert.True);
        var registered = Assert.Single(store.List(organization));
        var repository = Assert.Single(registered.Repositories);
        Assert.Contains(candidates, candidate => candidate.Paths.ContainsKey(repository.Id));
    }

    [Fact]
    public async Task Registration_RollsBackEveryRowWhenARepositoryConflicts()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var organization = Guid.NewGuid();
        var conflictId = Guid.NewGuid();
        await using (var db = EpicDbContextFactory.Create(path))
            db.InsertRepository(conflictId.ToString("D"), organization.ToString("D"), "Local", "Retained");
        await using var provider = Services(path);
        var store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        var candidate = Candidate(Guid.NewGuid(), organization, true);
        candidate.Workspace.AssignRepository(new(conflictId, organization), "Conflict");
        candidate.Paths.Add(conflictId, ("C:/conflict", "CONFLICT"));
        Assert.Throws<DbUpdateException>(() => store.TryRegister(candidate.Workspace, candidate.Paths, CancellationToken.None));
        IWorkspaceCatalogQueryService catalog = new SqliteWorkspaceCatalogQueryService(path);
        Assert.Null(catalog.FindWorkspace(candidate.Workspace.Id));
        Assert.Null(catalog.FindRepository(candidate.Paths.Keys.Single(key => key != conflictId)));
        Assert.NotNull(catalog.FindRepository(conflictId));
        Assert.Empty(store.List(organization));
    }

    [Fact]
    public async Task Registration_CancellationLeavesNoWorkspace()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using var provider = Services(path);
        var store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        var candidate = Candidate(Guid.NewGuid(), Guid.NewGuid(), true);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            store.TryRegister(candidate.Workspace, candidate.Paths, new CancellationToken(true)));
        Assert.Null(new SqliteWorkspaceCatalogQueryService(path).FindWorkspace(candidate.Workspace.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReferenceAdmission_EnlistsWithoutCommittingOrDisposingTheCallerTransaction(bool commit)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var id = Guid.NewGuid();
        await using var db = EpicDbContextFactory.Create(path);
        await using var transaction = await db.Database.BeginTransactionAsync();
        SqliteRepositoryReferenceRegistrationService.EnsureReference(db, id.ToString("D"));
        SqliteRepositoryReferenceRegistrationService.EnsureReference(db, id.ToString("D"));
        Assert.NotNull(SqliteWorkspaceCatalogQueryService.InContext(db).FindRepository(id));
        Assert.Null(new SqliteWorkspaceCatalogQueryService(path).FindRepository(id));
        Assert.Same(transaction, db.Database.CurrentTransaction);
        Assert.Equal(System.Data.ConnectionState.Open, db.Database.GetDbConnection().State);
        if (commit) await transaction.CommitAsync();
        else await transaction.RollbackAsync();
        Assert.Equal(commit, new SqliteWorkspaceCatalogQueryService(path).FindRepository(id) is not null);
        Assert.Empty(new SqliteWorkspaceCatalogQueryService(path).ListWorkspaces());
    }

    [Fact]
    public async Task ReferenceAdmission_ConcurrentStandaloneCallsRetainOneUnassignedReference()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var id = Guid.NewGuid();
        using var start = new ManualResetEventSlim();
        var attempts = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            using var db = EpicDbContextFactory.Create(path);
            start.Wait();
            SqliteRepositoryReferenceRegistrationService.EnsureReference(db, id.ToString("D"));
        })).ToArray();
        start.Set();
        await Task.WhenAll(attempts);
        var registration = new SqliteWorkspaceCatalogQueryService(path).FindRepository(id);
        Assert.NotNull(registration);
        Assert.Empty(registration.HostedRepositories);
        await using var reopened = EpicDbContextFactory.Create(path);
        Assert.Equal(Guid.Empty.ToString("D"), await reopened.Database.SqlQuery<string>(
            $"SELECT OrganizationId AS Value FROM Repositories WHERE RepositoryId = {id.ToString("D")}").SingleAsync());
        Assert.Equal("Unknown", await reopened.Database.SqlQuery<string>(
            $"SELECT Origin AS Value FROM Repositories WHERE RepositoryId = {id.ToString("D")}").SingleAsync());
        Assert.Empty(new SqliteWorkspaceCatalogQueryService(path).ListWorkspaces());
    }

    [Fact]
    public async Task ReferenceAdmission_PreservesExistingRegistrationAndDoesNotFlushCallerChanges()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var id = Guid.NewGuid();
        var organization = Guid.NewGuid().ToString("D");
        await using var db = EpicDbContextFactory.Create(path);
        db.InsertRepository(id.ToString("D"), organization, "Local", "Retained");
        var pending = new Epic.Reviews.Data.Sql.RegistrationReceiptRow
        {
            OperationKey = "pending",
            RequestFingerprint = new byte[32],
            FindingId = new Epic.Reviews.Domain.FindingId("pending")
        };
        db.Add(pending);
        SqliteRepositoryReferenceRegistrationService.EnsureReference(db, id.ToString("D"));
        SqliteRepositoryReferenceRegistrationService.EnsureReference(db, Guid.NewGuid().ToString("D"));
        Assert.Equal(EntityState.Added, db.Entry(pending).State);
        Assert.Equal("Local", await db.Database.SqlQuery<string>(
            $"SELECT Origin AS Value FROM Repositories WHERE RepositoryId = {id.ToString("D")}").SingleAsync());
        Assert.Equal("Retained", await db.Database.SqlQuery<string>(
            $"SELECT ShortName AS Value FROM Repositories WHERE RepositoryId = {id.ToString("D")}").SingleAsync());
        Assert.Equal(organization, await db.Database.SqlQuery<string>(
            $"SELECT OrganizationId AS Value FROM Repositories WHERE RepositoryId = {id.ToString("D")}").SingleAsync());
    }

    [Theory]
    [InlineData("Workspaces", "Name")]
    [InlineData("WorkspaceRepositories", "CheckoutPath")]
    [InlineData("Repositories", "ShortName")]
    [InlineData("RepositoryRemotes", "Ordinal")]
    [InlineData("ProviderConnections", "ServiceUrl")]
    public async Task CatalogReadiness_RejectsMissingProjectionColumns(string table, string column)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await SqliteWorkspaceCatalogSchemaService.VerifyReadyAsync(path, CancellationToken.None);
        await using (var db = EpicDbContextFactory.Create(path))
            await db.Database.ExecuteSqlRawAsync((table, column) switch
            {
                ("Workspaces", "Name") => "ALTER TABLE Workspaces RENAME COLUMN Name TO MissingColumn",
                ("WorkspaceRepositories", "CheckoutPath") => "ALTER TABLE WorkspaceRepositories RENAME COLUMN CheckoutPath TO MissingColumn",
                ("Repositories", "ShortName") => "ALTER TABLE Repositories RENAME COLUMN ShortName TO MissingColumn",
                ("RepositoryRemotes", "Ordinal") => "ALTER TABLE RepositoryRemotes RENAME COLUMN Ordinal TO MissingColumn",
                ("ProviderConnections", "ServiceUrl") => "ALTER TABLE ProviderConnections RENAME COLUMN ServiceUrl TO MissingColumn",
                _ => throw new ArgumentOutOfRangeException(nameof(table))
            });
        await Assert.ThrowsAsync<SqliteSchemaException>(() =>
            SqliteWorkspaceCatalogSchemaService.VerifyReadyAsync(path, CancellationToken.None).AsTask());
    }

    private static ServiceProvider Services(string path)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path);
        return services.BuildServiceProvider();
    }

    private static (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths)
        Candidate(Guid id, Guid organization, bool populated)
    {
        var workspace = new WorkspaceAggregate(id, organization, "draft", "Workspace");
        var paths = new Dictionary<Guid, (string Path, string? ShortName)>();
        if (populated)
        {
            var repository = workspace.CreateRepository("Repository", shortName: "REPO");
            paths.Add(repository.Id, ("C:/repo", repository.ShortName));
        }
        return (workspace, paths);
    }
}
