using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts;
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
        await using ServiceProvider provider = Services(path);
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        var id = Guid.NewGuid();
        var organization = Guid.NewGuid();
        (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths) first = Candidate(id, organization, populated);
        Assert.True(store.TryRegister(first.Workspace, first.Paths, CancellationToken.None));
        RegisteredWorkspace retained = Assert.Single(store.List(organization));
        (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths) retry = Candidate(id, organization, populated);
        Assert.True(store.TryRegister(retry.Workspace, retry.Paths, CancellationToken.None));
        Assert.Equal(retained.Repositories, Assert.Single(store.List(organization)).Repositories);
        Assert.False(store.TryRegister(new(id, organization, "draft", "Changed"), first.Paths, CancellationToken.None));
        Assert.False(store.TryRegister(new(id, Guid.NewGuid(), "draft", "Workspace"), first.Paths, CancellationToken.None));
        Assert.Empty(store.List(Guid.NewGuid()));
        if (!populated)
        {
            return;
        }

        RegisteredRepository repository = Assert.Single(retained.Repositories);
        Assert.Equal("Repository", repository.Name);
        Assert.Equal("REPO", repository.ShortKey);
        Assert.Equal("C:/repo", store.CheckoutPath(organization, id, repository.Id));
        Assert.Null(store.CheckoutPath(Guid.NewGuid(), id, repository.Id));
        Assert.Null(store.CheckoutPath(organization, Guid.NewGuid(), repository.Id));
        Assert.Null(store.CheckoutPath(organization, id, Guid.NewGuid()));
        Guid retryId = Assert.Single(retry.Workspace.Repositories).RepositoryId;
        retry.Paths[retryId] = ("C:/changed", "REPO");
        Assert.False(store.TryRegister(retry.Workspace, retry.Paths, CancellationToken.None));
        retry.Paths[retryId] = ("C:/repo", "CHANGED");
        Assert.False(store.TryRegister(retry.Workspace, retry.Paths, CancellationToken.None));
    }

    [Fact]
    public async Task RegistrationList_PreservesOrderingVisibilityAndEmptyWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var organization = Guid.NewGuid();
        var firstId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var secondId = Guid.Parse("10000000-0000-0000-0000-000000000002");
        var emptyId = Guid.NewGuid();
        var hiddenId = Guid.NewGuid();
        var otherOrganizationId = Guid.NewGuid();
        var alphaRepo = Guid.NewGuid();
        var zebraRepo = Guid.NewGuid();
        string scope = organization.ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(secondId.ToString("D"), scope, "second", "Alpha");
            db.InsertWorkspace(firstId.ToString("D"), scope, "first", "Alpha");
            db.InsertWorkspace(emptyId.ToString("D"), scope, "empty", "Zulu");
            db.InsertWorkspace(hiddenId.ToString("D"), scope, "hidden", "Hidden");
            db.InsertWorkspace(otherOrganizationId.ToString("D"), Guid.NewGuid().ToString("D"), "foreign", "Foreign");
            db.InsertRepository(zebraRepo.ToString("D"), scope, "Local", "ZK");
            db.InsertCheckout(zebraRepo.ToString("D"), firstId.ToString("D"), scope, "Zebra", "ZEBRA", "C:/zebra");
            db.InsertRepository(alphaRepo.ToString("D"), scope, "Local");
            db.InsertCheckout(alphaRepo.ToString("D"), firstId.ToString("D"), scope, "alpha", "ALPHA", "C:/alpha");
        }

        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Only(emptyId, otherOrganizationId, secondId, firstId));
        await using ServiceProvider provider = services.BuildServiceProvider();
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();

        RegisteredWorkspace[] workspaces = store.List(organization);

        Assert.Equal(new[] { firstId, secondId, emptyId }, workspaces.Select(workspace => workspace.Id));
        Assert.Equal(new[] { "first", "second", "empty" }, workspaces.Select(workspace => workspace.Code));
        Assert.Equal(new[] { "Alpha", "Alpha", "Zulu" }, workspaces.Select(workspace => workspace.Name));
        Assert.Equal(
            new[] { new RegisteredRepository(alphaRepo, "alpha", "alpha"), new RegisteredRepository(zebraRepo, "Zebra", "ZK") },
            workspaces[0].Repositories);
        Assert.Empty(workspaces[1].Repositories);
        Assert.Empty(workspaces[2].Repositories);
    }

    [Fact]
    public async Task RegistrationList_SeeksCheckoutsByAllowedWorkspace()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var organization = Guid.NewGuid();
        var allowed = Guid.NewGuid();
        var hidden = Guid.NewGuid();
        var allowedRepo = Guid.NewGuid();
        var hiddenRepo = Guid.NewGuid();
        string scope = organization.ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(allowed.ToString("D"), scope, "allowed", "Allowed");
            db.InsertWorkspace(hidden.ToString("D"), scope, "hidden", "Hidden");
            db.InsertRepository(allowedRepo.ToString("D"), scope, "Local");
            db.InsertRepository(hiddenRepo.ToString("D"), scope, "Local");
            db.InsertCheckout(allowedRepo.ToString("D"), allowed.ToString("D"), scope, "Allowed", "ALLOWED", "C:/allowed");
            db.InsertCheckout(hiddenRepo.ToString("D"), hidden.ToString("D"), scope, "Hidden", "HIDDEN", "C:/hidden");
        }

        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Only(allowed));
        await using ServiceProvider provider = services.BuildServiceProvider();
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        using var commands = new SqliteQueryPlan.Commands(path);

        RegisteredWorkspace workspace = Assert.Single(store.List(organization));

        Assert.Equal(allowedRepo, Assert.Single(workspace.Repositories).Id);
        SqliteQueryPlan.CapturedCommand checkoutRead = Assert.Single(commands.Executed,
            command => command.Sql.Contains("\"WorkspaceRepositories\"", StringComparison.Ordinal));
        Assert.Contains(SqliteQueryPlan.Plan(path, checkoutRead), step =>
            step.Contains("SEARCH ", StringComparison.Ordinal) &&
            step.Contains("IX_WorkspaceRepositories_WorkspaceId_", StringComparison.Ordinal) &&
            step.Contains("WorkspaceId=?", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Registration_ConcurrentRetriesRetainOneWorkspaceAndRepository()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await using ServiceProvider provider = Services(path);
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        var id = Guid.NewGuid();
        var organization = Guid.NewGuid();
        (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths)[] candidates = new[] { Candidate(id, organization, true), Candidate(id, organization, true) };
        using var start = new ManualResetEventSlim();
        Task<bool>[] attempts = candidates.Select(candidate => Task.Run(() =>
        {
            start.Wait();
            return store.TryRegister(candidate.Workspace, candidate.Paths, CancellationToken.None);
        })).ToArray();
        start.Set();
        Assert.All(await Task.WhenAll(attempts), Assert.True);
        RegisteredWorkspace registered = Assert.Single(store.List(organization));
        RegisteredRepository repository = Assert.Single(registered.Repositories);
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
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertRepository(conflictId.ToString("D"), organization.ToString("D"), "Local", "Retained");
        }

        await using ServiceProvider provider = Services(path);
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths) candidate = Candidate(Guid.NewGuid(), organization, true);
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
        await using ServiceProvider provider = Services(path);
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths) candidate = Candidate(Guid.NewGuid(), Guid.NewGuid(), true);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            store.TryRegister(candidate.Workspace, candidate.Paths, new CancellationToken(true)));
        Assert.Null(new SqliteWorkspaceCatalogQueryService(path).FindWorkspace(candidate.Workspace.Id));
    }

    [Fact]
    public async Task ReviewRegistration_RejectsRepositoriesTheCatalogDoesNotKnow()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path);
        services.AddReviewsPersistence(path);
        await using ServiceProvider provider = services.BuildServiceProvider();
        var service = new FindingService(provider.GetRequiredService<IFindingStorageService>(), provider.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        var repository = Guid.NewGuid();
        var request = new Epic.Reviews.Contracts.Findings.RegisterFindingRequest("independent-operation", "Title", "Description", "Owner",
            "repository", "revision", 1, "High", "", repository);

        // Admission goes through the catalog port; the Findings table never gains a foreign key into the Workspace tables.
        await Assert.ThrowsAsync<ReviewValidationException>(() => service.RegisterAsync(request, CancellationToken.None).AsTask());
        Assert.Null(provider.GetRequiredService<IWorkspaceCatalogQueryService>().FindRepository(repository));
        await using (EpicDbContext rejected = EpicDbContextFactory.Create(path))
        {
            Assert.Equal(0, await rejected.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Findings").SingleAsync());
            rejected.InsertRepository(repository.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "Local");
        }

        FindingResponse finding = await service.RegisterAsync(request, CancellationToken.None);
        Assert.Equal(finding, await service.RegisterAsync(request, CancellationToken.None));
        Assert.Empty(provider.GetRequiredService<IWorkspaceCatalogQueryService>().ListWorkspaces());
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Findings").SingleAsync());
    }

    [Theory]
    [InlineData("Workspaces", "Name")]
    [InlineData("WorkspaceRepositories", "CheckoutPath")]
    [InlineData("Repositories", "ShortName")]
    [InlineData("RepositoryRemotes", "Ordinal")]
    [InlineData("ProviderConnections", "ServiceUrl")]
    [InlineData("WorkspaceContextBindings", "WorkspaceId")]
    public async Task SchemaVerification_RejectsAMissingColumnInEveryWorkspaceTable(string table, string column)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        await WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            await db.Database.ExecuteSqlRawAsync((table, column) switch
            {
                ("Workspaces", "Name") => "ALTER TABLE Workspaces RENAME COLUMN Name TO MissingColumn",
                ("WorkspaceRepositories", "CheckoutPath") => "ALTER TABLE WorkspaceRepositories RENAME COLUMN CheckoutPath TO MissingColumn",
                ("Repositories", "ShortName") => "ALTER TABLE Repositories RENAME COLUMN ShortName TO MissingColumn",
                ("RepositoryRemotes", "Ordinal") => "ALTER TABLE RepositoryRemotes RENAME COLUMN Ordinal TO MissingColumn",
                ("ProviderConnections", "ServiceUrl") => "ALTER TABLE ProviderConnections RENAME COLUMN ServiceUrl TO MissingColumn",
                ("WorkspaceContextBindings", "WorkspaceId") => "ALTER TABLE WorkspaceContextBindings RENAME COLUMN WorkspaceId TO MissingColumn",
                _ => throw new ArgumentOutOfRangeException(nameof(table))
            });
        }

        SqliteSchemaException error = await Assert.ThrowsAsync<SqliteSchemaException>(() =>
            WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None).AsTask());
        Assert.StartsWith($"Missing database column {table}.{column}.", error.Message, StringComparison.Ordinal);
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
            GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");
            paths.Add(repository.Id, ("C:/repo", repository.ShortName));
        }
        return (workspace, paths);
    }
}
