using Epic.Database.Migrations;
using Epic.Infra.Git;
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
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

[Property("Requirement", "workspace-ef-persistence")]
public sealed class WorkspaceEfPersistenceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private ServiceProvider Sut => Services(Path.Combine(_directory.Path, "epic.db"));

    public void Dispose() => _directory.Dispose();

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Registration_ReplaysTheRetainedRequestAndRejectsChangedData(bool populated)
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        await using ServiceProvider provider = Sut;
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        var id = Guid.NewGuid();
        var organization = Guid.NewGuid();
        (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths) first = Candidate(id, organization, populated);

        // Act
        var actual = store.TryRegister(first.Workspace, first.Paths, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsTrue();
        RegisteredWorkspace retained = await Assert.That(store.List(organization)).HasSingleItem();
        (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths) retry = Candidate(id, organization, populated);
        await Assert.That(store.TryRegister(retry.Workspace, retry.Paths, CancellationToken.None)).IsTrue();
        await Assert.That((store.List(organization).Single()).Repositories).IsEquivalentTo(retained.Repositories, CollectionOrdering.Matching);
        await Assert.That(store.TryRegister(new(id, organization, "draft", "Changed"), first.Paths, CancellationToken.None)).IsFalse();
        await Assert.That(store.TryRegister(new(id, Guid.NewGuid(), "draft", "Workspace"), first.Paths, CancellationToken.None)).IsFalse();
        await Assert.That(store.List(Guid.NewGuid())).IsEmpty();
        if (!populated)
        {
            return;
        }

        RegisteredRepository repository = await Assert.That(retained.Repositories).HasSingleItem();
        await Assert.That(repository.Name).IsEqualTo("Repository");
        await Assert.That(repository.ShortKey).IsEqualTo("REPO");
        IWorkspaceCheckoutLookup checkouts = provider.GetRequiredService<IWorkspaceCheckoutLookup>();
        await Assert.That(checkouts.CheckoutPath(organization, id, repository.Id)).IsEqualTo("C:/repo");
        await Assert.That(checkouts.CheckoutPath(Guid.NewGuid(), id, repository.Id)).IsNull();
        await Assert.That(checkouts.CheckoutPath(organization, Guid.NewGuid(), repository.Id)).IsNull();
        await Assert.That(checkouts.CheckoutPath(organization, id, Guid.NewGuid())).IsNull();
        Guid retryId = (await Assert.That(retry.Workspace.Repositories).HasSingleItem()).RepositoryId;
        retry.Paths[retryId] = ("C:/changed", "REPO");
        await Assert.That(store.TryRegister(retry.Workspace, retry.Paths, CancellationToken.None)).IsFalse();
        retry.Paths[retryId] = ("C:/repo", "CHANGED");
        await Assert.That(store.TryRegister(retry.Workspace, retry.Paths, CancellationToken.None)).IsFalse();
    }

    [Test]
    public async Task Registration_ReplaysAfterTheCheckoutMoves_WithoutAdmittingANewRequest(CancellationToken cancellationToken)
    {
        string path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path, cancellationToken);
        await using ServiceProvider provider = Sut;
        var registration = new WorkspaceRegistration(provider.GetRequiredService<IWorkspaceRegistrationStorageService>(), new RepositoryFolderBrowser());
        string checkout = Directory.CreateDirectory(Path.Combine(_directory.Path, "checkout")).FullName;
        var input = new WorkspaceRepositoryInput(checkout, "Repository", "REPO");
        Guid draft = registration.Entry(create: true, cancellationToken).DraftId!.Value;
        RegisteredWorkspace first = registration.Launch(draft, "Retained workspace", [input], cancellationToken);
        Directory.Move(checkout, Path.Combine(_directory.Path, "moved-checkout"));

        RegisteredWorkspace replay = registration.Launch(draft, "Retained workspace", [input], cancellationToken);

        await Assert.That(replay.Id).IsEqualTo(first.Id);
        await Assert.That(replay.Repositories).IsEquivalentTo(first.Repositories, CollectionOrdering.Matching);
        await Assert.That(() => registration.Launch(draft, "Retained workspace", [input with { ShortKey = "OTHER" }], cancellationToken))
            .ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(() => registration.Launch(Guid.NewGuid(), "New workspace", [input], cancellationToken))
            .ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(registration.Catalog(cancellationToken)).HasSingleItem();
    }

    [Test]
    public async Task RegistrationList_PreservesOrderingVisibilityAndEmptyWorkspaces()
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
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
            db.InsertRepository(zebraRepo.ToString("D"), scope, firstId.ToString("D"), "Local", "ZK");
            db.InsertCheckout(zebraRepo.ToString("D"), firstId.ToString("D"), scope, "Zebra", "ZEBRA", "C:/zebra");
            db.InsertRepository(alphaRepo.ToString("D"), scope, firstId.ToString("D"), "Local");
            db.InsertCheckout(alphaRepo.ToString("D"), firstId.ToString("D"), scope, "alpha", "ALPHA", "C:/alpha");
        }

        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Only(emptyId, otherOrganizationId, secondId, firstId));
        await using ServiceProvider provider = services.BuildServiceProvider();
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();

        // Act
        RegisteredWorkspace[] workspaces = store.List(organization);

        // Assert
        await Assert.That(workspaces.Select(workspace => workspace.Id)).IsEquivalentTo(new[] { firstId, secondId, emptyId }, CollectionOrdering.Matching);
        await Assert.That(workspaces.Select(workspace => workspace.Code)).IsEquivalentTo(new[] { "first", "second", "empty" }, CollectionOrdering.Matching);
        await Assert.That(workspaces.Select(workspace => workspace.Name)).IsEquivalentTo(new[] { "Alpha", "Alpha", "Zulu" }, CollectionOrdering.Matching);
        await Assert.That(workspaces[0].Repositories).IsEquivalentTo(new[] { new RegisteredRepository(alphaRepo, "alpha", "alpha"), new RegisteredRepository(zebraRepo, "Zebra", "ZK") }, CollectionOrdering.Matching);
        await Assert.That(workspaces[1].Repositories).IsEmpty();
        await Assert.That(workspaces[2].Repositories).IsEmpty();
    }

    [Test]
    public async Task RegistrationList_SeeksCheckoutsByAllowedWorkspace()
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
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
            db.InsertRepository(allowedRepo.ToString("D"), scope, allowed.ToString("D"), "Local");
            db.InsertRepository(hiddenRepo.ToString("D"), scope, hidden.ToString("D"), "Local");
            db.InsertCheckout(allowedRepo.ToString("D"), allowed.ToString("D"), scope, "Allowed", "ALLOWED", "C:/allowed");
            db.InsertCheckout(hiddenRepo.ToString("D"), hidden.ToString("D"), scope, "Hidden", "HIDDEN", "C:/hidden");
        }

        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Only(allowed));
        await using ServiceProvider provider = services.BuildServiceProvider();
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        using var commands = new SqliteQueryPlan.Commands(path);

        // Act
        RegisteredWorkspace[] actual = store.List(organization);

        // Assert
        RegisteredWorkspace workspace = await Assert.That(actual).HasSingleItem();

        await Assert.That((workspace.Repositories.Single()).Id).IsEqualTo(allowedRepo);
        SqliteQueryPlan.CapturedCommand checkoutRead = await Assert.That(commands.Executed.Where(command => command.Sql.Contains("\"WorkspaceRepositories\"", StringComparison.Ordinal))).HasSingleItem();
        await Assert.That(SqliteQueryPlan.Plan(path, checkoutRead)).Contains(step =>
            step.Contains("SEARCH ", StringComparison.Ordinal) &&
            step.Contains("IX_WorkspaceRepositories_WorkspaceId_", StringComparison.Ordinal) &&
            step.Contains("WorkspaceId=?", StringComparison.Ordinal));
    }

    [Test]
    public async Task Registration_ConcurrentRetriesRetainOneWorkspaceAndRepository()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        await using ServiceProvider provider = Sut;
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

        // Act
        var actual = await Task.WhenAll(attempts);

        // Assert
        await Assert.That(actual).All(succeeded => succeeded);
        RegisteredWorkspace registered = await Assert.That(store.List(organization)).HasSingleItem();
        RegisteredRepository repository = await Assert.That(registered.Repositories).HasSingleItem();
        await Assert.That(candidates).Contains(candidate => candidate.Paths.ContainsKey(repository.Id));
    }

    [Test]
    public async Task Registration_RollsBackEveryRowWhenARepositoryConflicts()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var organization = Guid.NewGuid();
        var conflictId = Guid.NewGuid();
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertReleasedRepository(conflictId.ToString("D"), Guid.NewGuid().ToString("D"), "Local", "Retained");
        }

        await using ServiceProvider provider = Sut;
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths) candidate = Candidate(Guid.NewGuid(), organization, true);
        candidate.Workspace.AssignRepository(new(conflictId, organization), "Conflict");
        candidate.Paths.Add(conflictId, ("C:/conflict", "CONFLICT"));

        // Act
        Func<bool> act = () => store.TryRegister(candidate.Workspace, candidate.Paths, CancellationToken.None);

        // Assert
        WorkspaceStorageException error = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(error.OutcomeUnknown).IsFalse();
        await Assert.That(error.InnerException).IsTypeOf<DbUpdateException>();
        IWorkspaceCatalogQueryService catalog = new SqliteWorkspaceCatalogQueryService(path);
        await Assert.That(catalog.FindWorkspace(candidate.Workspace.Id)).IsNull();
        await Assert.That(catalog.FindRepository(candidate.Paths.Keys.Single(key => key != conflictId))).IsNull();
        await Assert.That(catalog.FindRepository(conflictId)).IsNotNull();
        await Assert.That(store.List(organization)).IsEmpty();
    }

    [Test]
    public async Task Registration_CancellationLeavesNoWorkspace()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        await using ServiceProvider provider = Sut;
        IWorkspaceRegistrationStorageService store = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        (WorkspaceAggregate Workspace, Dictionary<Guid, (string Path, string? ShortName)> Paths) candidate = Candidate(Guid.NewGuid(), Guid.NewGuid(), true);

        // Act
        Func<bool> act = () =>
            store.TryRegister(candidate.Workspace, candidate.Paths, new CancellationToken(true));

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(new SqliteWorkspaceCatalogQueryService(path).FindWorkspace(candidate.Workspace.Id)).IsNull();
    }

    [Test]
    public async Task ReviewRegistration_RejectsRepositoriesTheCatalogDoesNotKnow()
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path);
        services.AddReviewsPersistence(path);
        await using ServiceProvider provider = services.BuildServiceProvider();
        var service = new FindingService(provider.GetRequiredService<IFindingStorageService>(), provider.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        var repository = Guid.NewGuid();
        var request = new Epic.Reviews.Contracts.Findings.RegisterFindingRequest("independent-operation", "Title", "Description", "Owner",
            "repository", "revision", 1, "High", "", repository);

        // Act
        // Admission goes through the catalog port; the Findings table never gains a foreign key into the Workspace tables.
        Func<Task> act = () => service.RegisterAsync(request, CancellationToken.None).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewValidationException>();
        await Assert.That(provider.GetRequiredService<IWorkspaceCatalogQueryService>().FindRepository(repository)).IsNull();
        await using (EpicDbContext rejected = EpicDbContextFactory.Create(path))
        {
            await Assert.That(await rejected.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Findings").SingleAsync()).IsEqualTo(0);
            rejected.InsertReleasedRepository(repository.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "Local");
        }

        FindingResponse finding = await service.RegisterAsync(request, CancellationToken.None);
        await Assert.That(await service.RegisterAsync(request, CancellationToken.None)).IsEqualTo(finding);
        await Assert.That(provider.GetRequiredService<IWorkspaceCatalogQueryService>().ListWorkspaces()).HasSingleItem();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Findings").SingleAsync()).IsEqualTo(1);
    }

    [Test]
    [Arguments("Workspaces", "Name")]
    [Arguments("Workspaces", "Folder")]
    [Arguments("WorkspaceRepositories", "CheckoutPath")]
    [Arguments("Repositories", "ShortName")]
    [Arguments("RepositoryRemotes", "Ordinal")]
    [Arguments("ProviderConnections", "ServiceUrl")]
    [Arguments("WorkspaceContextBindings", "WorkspaceId")]
    [Arguments("WorkspaceCheckoutOperations", "HeartbeatUtc")]
    public async Task SchemaVerification_RejectsAMissingColumnInEveryWorkspaceTable(string table, string column)
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        await WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            await db.Database.ExecuteSqlRawAsync((table, column) switch
            {
                ("Workspaces", "Name") => "ALTER TABLE Workspaces RENAME COLUMN Name TO MissingColumn",
                ("Workspaces", "Folder") => "ALTER TABLE Workspaces RENAME COLUMN Folder TO MissingColumn",
                ("WorkspaceRepositories", "CheckoutPath") => "ALTER TABLE WorkspaceRepositories RENAME COLUMN CheckoutPath TO MissingColumn",
                ("Repositories", "ShortName") => "ALTER TABLE Repositories RENAME COLUMN ShortName TO MissingColumn",
                ("RepositoryRemotes", "Ordinal") => "ALTER TABLE RepositoryRemotes RENAME COLUMN Ordinal TO MissingColumn",
                ("ProviderConnections", "ServiceUrl") => "ALTER TABLE ProviderConnections RENAME COLUMN ServiceUrl TO MissingColumn",
                ("WorkspaceContextBindings", "WorkspaceId") => "ALTER TABLE WorkspaceContextBindings RENAME COLUMN WorkspaceId TO MissingColumn",
                ("WorkspaceCheckoutOperations", "HeartbeatUtc") => "ALTER TABLE WorkspaceCheckoutOperations RENAME COLUMN HeartbeatUtc TO MissingColumn",
                _ => throw new ArgumentOutOfRangeException(nameof(table))
            });
        }

        // Act
        Func<Task> act = () =>
            WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None).AsTask();

        // Assert
        SqliteSchemaException error = (await Assert.That(act).ThrowsExactly<SqliteSchemaException>())!;
        await Assert.That(error.Message).StartsWith($"Missing database column {table}.{column}.", StringComparison.Ordinal);
    }

    /// <summary>
    /// Deployment must prepare the previous schema before Workspace can use it. Preparation preserves
    /// workspaces, recent selections and checkout paths, and starts with unset folders and no checkout operations.
    /// </summary>
    [Test]
    public async Task Upgrade_DatabaseFromBeforeWorkspaceCheckoutStorage_IsRefusedUntilMigratedAndKeepsItsRows()
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await SchemaUpgradeFixture.PrepareAsync(path, SchemaUpgradeFixture.BeforeWorkspaceCheckoutStorage, CancellationToken.None);
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid();
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), organization, "first", "First");
            db.InsertLegacyRepository(repository.ToString("D"), organization, "Local");
            db.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), organization, "Repository", "REPOSITORY", "C:/repo");
            const string authority = "migration/account";
            await db.Database.ExecuteSqlAsync($"INSERT INTO WorkspaceRecentSelections (OrganizationId, Authority, WorkspaceId) VALUES ({organization}, {authority}, {workspace.ToString("D")})");
        }

        // Act
        Func<Task> act = () => WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<SqliteSchemaException>();

        await EpicDatabaseMigrator.ApplyAsync(path, CancellationToken.None);

        await WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None);
        await using ServiceProvider provider = Sut;
        await Assert.That(provider.GetRequiredService<IWorkspaceCatalogQueryService>().ListWorkspaces().Single().Id).IsEqualTo(workspace);
        await Assert.That(provider.GetRequiredService<IWorkspaceCheckoutLookup>()
            .CheckoutPath(WorkspaceCatalogScope.OrganizationId, workspace, repository)).IsEqualTo("C:/repo");
        await Assert.That(provider.GetRequiredService<IWorkspaceCheckoutStore>()
            .Read(reader => reader.Operations(workspace), CancellationToken.None)).IsEmpty();
        await Assert.That(provider.GetRequiredService<IWorkspaceRecentSelectionStorageService>()
            .Read(WorkspaceCatalogScope.OrganizationId, "migration/account", CancellationToken.None)).IsEqualTo(workspace);
        await using EpicDbContext migrated = EpicDbContextFactory.Create(path);
        await Assert.That(await migrated.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Workspaces WHERE Folder IS NULL").SingleAsync())
            .IsEqualTo(1);
        await Assert.That(await migrated.Database.SqlQuery<string>(
            $"SELECT OwnerWorkspaceId AS Value FROM Repositories WHERE RepositoryId = {repository.ToString("D")}").SingleAsync())
            .IsEqualTo(workspace.ToString("D"));
    }

    [Test]
    public async Task Upgrade_RetainedRepositoryWithoutAnAssignment_RefusesToInventOwnership()
    {
        string path = Path.Combine(_directory.Path, "unowned.db");
        await SchemaUpgradeFixture.PrepareAsync(path, SchemaUpgradeFixture.BeforeWorkspaceCheckoutStorage, CancellationToken.None);
        string repository = Guid.NewGuid().ToString("D");
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertLegacyRepository(repository, organization, "Local");

        Microsoft.Data.Sqlite.SqliteException failure = (await Assert.That(() =>
            EpicDatabaseMigrator.ApplyAsync(path, CancellationToken.None).AsTask()).ThrowsExactly<Microsoft.Data.Sqlite.SqliteException>())!;

        await Assert.That(failure.Message).Contains("CK_RepositoryOwnershipUpgrade_KnownOwner", StringComparison.Ordinal);
        await Assert.That(await db.Database.SqlQuery<int>($"SELECT count(*) AS Value FROM Repositories WHERE RepositoryId = {repository}")
            .SingleAsync()).IsEqualTo(1);
        await Assert.That(await db.Database.SqlQueryRaw<int>(
            "SELECT count(*) AS Value FROM pragma_table_info('Repositories') WHERE name = 'OwnerWorkspaceId'").SingleAsync()).IsEqualTo(0);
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
