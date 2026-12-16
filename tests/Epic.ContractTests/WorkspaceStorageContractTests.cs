using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Epic.Configuration;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Workspace;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Verifies what the Workspace SQL adapter stores and how it reports rows it cannot read.
/// </summary>
/// <remarks>
/// Damaged rows are written with SQL, the way a database from another source would arrive, and read
/// through the production registrations.
/// </remarks>
[Property("Requirement", "workspace-storage-contract")]
public sealed class WorkspaceStorageContractTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private ServiceProvider Sut => Compose(Path.Combine(_directory.Path, "epic.db"));

    private static readonly string s_organization = WorkspaceCatalogScope.OrganizationId.ToString("D");

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task ContextRead_WhenBindingsAreUnreadable_ReportsADefiniteStorageFailure()
    {
        string path = await PrepareAsync(_directory);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE WorkspaceContextBindings RENAME TO UnavailableBindings");
        }
        await using ServiceProvider provider = Sut;
        IWorkspaceContextStorageService storage = provider.GetRequiredService<IWorkspaceContextStorageService>();

        WorkspaceContextReference[] references = [new("test-host", "thread", "thread-17")];
        Func<WorkspaceContextBinding[]> read = () => storage.Read(WorkspaceCatalogScope.OrganizationId, references, CancellationToken.None);

        WorkspaceStorageException error = (await Assert.That(read).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(error.OutcomeUnknown).IsFalse();
    }

    /// <summary>
    /// Other modules compare these identities as text, so the stored form must not follow the provider default.
    /// </summary>
    [Test]
    public async Task Registration_StoresIdentitiesInLowercaseHyphenatedFormAndTheOriginUnderItsFrozenName()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        await using ServiceProvider provider = Sut;
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), Guid.NewGuid(), "stored", "Stored");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");

        // Act
        var actual = provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsTrue();

        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.That(await TextAsync(db, "SELECT WorkspaceId AS Value FROM Workspaces")).IsEqualTo(workspace.Id.ToString("D"));
        await Assert.That(await TextAsync(db, "SELECT OrganizationId AS Value FROM Workspaces")).IsEqualTo(workspace.OrganizationId.ToString("D"));
        await Assert.That(await TextAsync(db, "SELECT RepositoryId AS Value FROM Repositories")).IsEqualTo(repository.Id.ToString("D"));
        await Assert.That(await TextAsync(db, "SELECT RepositoryId AS Value FROM WorkspaceRepositories")).IsEqualTo(repository.Id.ToString("D"));
        await Assert.That(await TextAsync(db, "SELECT WorkspaceId AS Value FROM WorkspaceRepositories")).IsEqualTo(workspace.Id.ToString("D"));
        await Assert.That(await TextAsync(db, "SELECT Origin AS Value FROM Repositories")).IsEqualTo("Local");
    }

    [Test]
    public async Task ContextLink_StoresTheWorkspaceIdentityInLowercaseHyphenatedForm()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace(workspace.ToString("D"), s_organization, "linked", "Linked");
        }

        await using ServiceProvider provider = Sut;
        provider.GetRequiredService<IWorkspaceContextStorageService>().Link(
            new(WorkspaceCatalogScope.OrganizationId, workspace, new("host/account", "thread", "stored")), null, CancellationToken.None);

        await using EpicDbContext db = EpicDbContextFactory.Create(path);

        // Act
        var actual = await TextAsync(db, "SELECT WorkspaceId AS Value FROM WorkspaceContextBindings");

        // Assert
        await Assert.That(actual).IsEqualTo(workspace.ToString("D"));
        await Assert.That(await TextAsync(db, "SELECT OrganizationId AS Value FROM WorkspaceContextBindings")).IsEqualTo(s_organization);
    }

    /// <summary>
    /// A stored identity that is no identity is a storage failure, not a malformed argument of the caller.
    /// </summary>
    [Test]
    public async Task StoredIdentityThatIsNotAnIdentity_IsReportedAsDamagedData()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace("not-an-identity", s_organization, "damaged", "Damaged");
        }

        await using ServiceProvider provider = Sut;

        // Act
        Func<IReadOnlyList<WorkspaceSummary>> act = () => provider.GetRequiredService<IWorkspaceCatalogQueryService>().ListWorkspaces();

        // Assert
        WorkspaceStorageException catalog = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        WorkspaceStorageException registration = (await Assert.That(() => provider.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .List(WorkspaceCatalogScope.OrganizationId)).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(catalog.OutcomeUnknown).IsFalse();
        await Assert.That(catalog.InnerException).IsTypeOf<InvalidDataException>();
        await Assert.That(registration.InnerException).IsTypeOf<InvalidDataException>();
    }

    [Test]
    public async Task StoredProviderIdentity_IsReadByItsFrozenMemberNames()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        var resolved = Guid.NewGuid();
        var unresolved = Guid.NewGuid();
        var connection = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertProvider(connection.ToString("D"), s_organization, "GitHub", "https://github.com");
            seed.InsertReleasedRepository(resolved.ToString("D"), s_organization, "Local");
            seed.InsertRemote(resolved.ToString("D"), 0, s_organization, "https://example.test/resolved", connection.ToString("D"), "owner/name",
                """{"Provider":"github","Organization":"owner","NativeRepositoryId":"42","Unknown":true}""");
            seed.InsertReleasedRepository(unresolved.ToString("D"), s_organization, "Local");
            seed.InsertRemote(unresolved.ToString("D"), 0, s_organization, "https://example.test/unresolved", connection.ToString("D"), "owner/other", "null");
        }

        IWorkspaceCatalogQueryService catalog = new SqliteWorkspaceCatalogQueryService(path);

        // Act
        IReadOnlyList<HostedRepository> actual = catalog.FindRepository(resolved)!.HostedRepositories;

        // Assert
        HostedRepository hosted = await Assert.That(actual).HasSingleItem();
        await Assert.That(hosted.ConnectionId).IsEqualTo(connection);
        await Assert.That(hosted.RepositoryLocator).IsEqualTo("owner/name");
        await Assert.That(hosted.Identity).IsEqualTo(new ProviderRepositoryDto("github", "owner", "42"));
        await Assert.That((catalog.FindRepository(unresolved)!.HostedRepositories.Single()).Identity).IsNull();
    }

    /// <summary>
    /// A provider identity document the adapter cannot read is a storage failure, whatever is wrong with it.
    /// </summary>
    [Test]
    [Arguments("""{"Provider":"","Organization":"owner","NativeRepositoryId":"42"}""")]
    [Arguments("""{"provider":"github","organization":"owner","nativeRepositoryId":"42"}""")]
    [Arguments("""{"Provider":"github","Organization":"owner"}""")]
    [Arguments("""{"Provider":"github","Organization":"owner","NativeRepositoryId":42}""")]
    [Arguments("[]")]
    [Arguments("not json")]
    public async Task StoredProviderIdentityThatCannotBeRead_IsReportedAsDamagedData(string stored)
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        var repository = Guid.NewGuid();
        var connection = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertProvider(connection.ToString("D"), s_organization, "GitHub", "https://github.com");
            seed.InsertReleasedRepository(repository.ToString("D"), s_organization, "Local");
            seed.InsertRemote(repository.ToString("D"), 0, s_organization, "https://example.test/damaged", connection.ToString("D"), "owner/name", stored);
        }

        IWorkspaceCatalogQueryService catalog = new SqliteWorkspaceCatalogQueryService(path);

        // Act
        Func<RepositoryRegistration?> act = () => catalog.FindRepository(repository);

        // Assert
        WorkspaceStorageException error = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(error.OutcomeUnknown).IsFalse();
        await Assert.That(error.ReadFailure).IsTrue();
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
    }

    /// <summary>
    /// The domain rejects an empty workspace identity with an argument error. From a stored row that is damaged data.
    /// </summary>
    [Test]
    public async Task StoredContextBindingTheDomainRejects_IsReportedAsDamagedData()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        string empty = Guid.Empty.ToString("D");
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace(empty, s_organization, "empty", "Empty");
            seed.InsertContextBinding(s_organization, "host/account", "thread", "damaged", empty);
        }

        await using ServiceProvider provider = Sut;
        IWorkspaceContextStorageService store = provider.GetRequiredService<IWorkspaceContextStorageService>();

        // Act
        Func<WorkspaceContextBinding[]> act = () =>
            store.Read(WorkspaceCatalogScope.OrganizationId, [new("host/account", "thread", "damaged")], CancellationToken.None);

        // Assert
        WorkspaceStorageException error = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(error.OutcomeUnknown).IsFalse();
        await Assert.That(error.ReadFailure).IsTrue();
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
    }

    [Test]
    public async Task ContextRead_ReturnsEachBoundContextOnceInTheRequestedOrder()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace(workspace.ToString("D"), s_organization, "bound", "Bound");
            seed.InsertContextBinding(s_organization, "host/account", "project", "shared", workspace.ToString("D"));
            seed.InsertContextBinding(s_organization, "host/account", "thread", "shared", workspace.ToString("D"));
            // Same authority and external identity as the request below, but neither requested scope nor requested pair.
            seed.InsertContextBinding(s_organization, "other/account", "thread", "shared", workspace.ToString("D"));
        }

        await using ServiceProvider provider = Sut;
        var thread = new WorkspaceContextReference("host/account", "thread", "shared");
        var project = new WorkspaceContextReference("host/account", "project", "shared");
        var unbound = new WorkspaceContextReference("host/account", "thread", "unbound");

        // Act
        WorkspaceContextBinding[] bindings = provider.GetRequiredService<IWorkspaceContextStorageService>()
            .Read(WorkspaceCatalogScope.OrganizationId, [thread, unbound, project, thread], CancellationToken.None);

        // Assert
        await Assert.That(bindings.Select(binding => binding.Reference)).IsEquivalentTo(new[] { thread, project }, CollectionOrdering.Matching);
        foreach (WorkspaceContextBinding binding in bindings)
        {
            await Assert.That(binding.WorkspaceId).IsEqualTo(workspace);
        }
    }

    [Test]
    public async Task AddWorkspacePersistence_KeepsTheOriginalSignatureAndRejectsABlankPath()
    {
        // Arrange
        var services = new ServiceCollection();

        Action<IServiceCollection, string, WorkspaceAccess?> register = WorkspacePersistence.AddWorkspacePersistence;
        services.AddWorkspacePersistence(path: "C:/epic/epic.db", access: WorkspaceAccess.Unrestricted);

        // Act
        Action act = () => register(new ServiceCollection(), " ", WorkspaceAccess.Unrestricted);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(() => WorkspacePersistence.AddWorkspacePersistence(null!, "C:/epic/epic.db", WorkspaceAccess.Unrestricted)).ThrowsExactly<ArgumentNullException>();
    }

    /// <summary>
    /// The composed adapters share one unit of work, so a registration is visible to the catalog at once.
    /// </summary>
    [Test]
    public async Task Composition_CatalogSeesWhatRegistrationCommitted()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        await using ServiceProvider provider = Sut;
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "composed", "Composed");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");

        // Act
        var actual = provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsTrue();

        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        await Assert.That(catalog.FindWorkspace(workspace.Id)).IsEqualTo(new WorkspaceSummary(workspace.Id, workspace.OrganizationId, "composed", "Composed"));
        RepositoryCheckout checkout = await Assert.That(catalog.ListRepositories(workspace.Id)).HasSingleItem();
        await Assert.That(checkout).IsEqualTo(new RepositoryCheckout(workspace.Id, "Composed", repository.Id, "Repository", "REPO", "C:/repo"));
        await Assert.That(catalog.FindRepository(repository.Id)!.HostedRepositories).IsEmpty();
    }

    [Test]
    [Arguments("Unknown")]
    [Arguments("Local")]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    [Arguments("github")]
    [Arguments("missing")]
    public async Task HostedPin_RehydratesFrozenRepositoryOriginsAndReportsCorruption(string origin)
    {
        string path = await PrepareAsync(_directory);
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid();
        var connection = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            await seed.Database.OpenConnectionAsync();
            seed.InsertWorkspace(workspace.ToString("D"), s_organization, "hosted", "Hosted");
            seed.InsertProvider(connection.ToString("D"), s_organization, "GitHub", "https://github.com");
            await LinkProviderAsync(seed, workspace, connection);
            if (origin == "missing")
            {
                await seed.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF;");
            }
            else
            {
                await seed.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON;");
                seed.InsertRepository(repository.ToString("D"), s_organization, workspace.ToString("D"), origin);
                await seed.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = OFF;");
            }

            seed.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), s_organization, "Hosted", "HOSTED", "C:/hosted");
        }

        await using ServiceProvider provider = Sut;
        IWorkspaceHostedRemoteStore pins = provider.GetRequiredService<IWorkspaceHostedRemoteStore>();
        HostedCheckoutSnapshot checkout = pins.ReadCheckout(workspace, repository, default)!;
        var observation = new HostedRemoteIdentity(new("github", "https://github.com/owner", "42"), "owner/repo",
            new Uri("https://github.com/owner/repo.git"));

        if (origin is "missing" or "github")
        {
            WorkspaceStorageException error = (await Assert.That(() =>
                pins.TryBind(workspace, repository, checkout, connection, observation, default)).ThrowsExactly<WorkspaceStorageException>())!;
            await Assert.That(error.OutcomeUnknown).IsFalse();
            await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
            await Assert.That(pins.ReadCheckout(workspace, repository, default)!.HostedRepositories).IsEmpty();
            return;
        }

        await Assert.That(pins.TryBind(workspace, repository, checkout, connection, observation, default)).IsEqualTo(HostedBindOutcome.Bound);
        await Assert.That(pins.ReadCheckout(workspace, repository, default)!.HostedRepositories.Single().Identity)
            .IsEqualTo(observation.Identity);
        await using EpicDbContext stored = EpicDbContextFactory.Create(path);
        await Assert.That(await TextAsync(stored, "SELECT Origin AS Value FROM Repositories")).IsEqualTo(origin);
    }

    [Test]
    [Arguments("GitHub", true)]
    [Arguments("AzureDevOps", true)]
    [Arguments("github", false)]
    public async Task ProviderConnection_ReadsFrozenNamesOrReportsDamagedRetainedData(string name, bool readable)
    {
        string path = await PrepareAsync(_directory);
        var workspace = Guid.NewGuid();
        var connection = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            await seed.Database.OpenConnectionAsync();
            seed.InsertWorkspace(workspace.ToString("D"), s_organization, "provider", "Provider");
            await seed.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON;");
            seed.InsertProvider(connection.ToString("D"), s_organization, name, "https://example.test");
            await seed.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = OFF;");
            await LinkProviderAsync(seed, workspace, connection);
        }

        await using ServiceProvider provider = Sut;
        IWorkspaceProviderConnections connections = provider.GetRequiredService<IWorkspaceProviderConnections>();
        if (readable)
        {
            await Assert.That(connections.Find(workspace, connection, default)!.Provider).IsEqualTo(name);
            return;
        }

        WorkspaceStorageException error = (await Assert.That(() =>
            connections.Find(workspace, connection, default)).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(error.ReadFailure).IsTrue();
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
    }

    [Test]
    [Arguments("workspace_launch", "save")]
    [Arguments("workspace_launch", "commit")]
    [Arguments("workspace_launch", "readback")]
    [Arguments("workspace_context_link", "save")]
    [Arguments("workspace_context_link", "before-write")]
    [Arguments("workspace_context_link", "commit")]
    [Arguments("workspace_context_link", "readback")]
    [Arguments("workspace_context_unlink", "save")]
    [Arguments("workspace_context_unlink", "commit")]
    [Arguments("workspace_context_unlink", "readback")]
    [Arguments("workspace_remember", "save")]
    [Arguments("workspace_remember", "before-write")]
    [Arguments("workspace_remember", "commit")]
    public async Task RegisteredWriteTool_ReturnsTheReferenceForEachFailurePhase(string tool, string phase)
    {
        string path = await PrepareAsync(_directory);
        var workspace = Guid.NewGuid();
        var context = new WorkspaceContextInput("test-host", "thread-42");
        var reference = new WorkspaceContextReference(context.Authority, "thread", context.ThreadId!);
        bool launch = tool == "workspace_launch";
        bool unlink = tool == "workspace_context_unlink";
        bool remember = tool == "workspace_remember";
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace(workspace.ToString("D"), s_organization, "registered", "Registered");
            if (unlink)
            {
                seed.InsertContextBinding(s_organization, reference.Authority, reference.Scope, reference.ExternalId, workspace.ToString("D"));
            }

            if (phase == "save")
            {
                string trigger = tool switch
                {
                    "workspace_launch" => "CREATE TRIGGER RejectWrite BEFORE INSERT ON Workspaces BEGIN SELECT RAISE(ABORT, 'Test save blocked'); END;",
                    "workspace_context_unlink" => "CREATE TRIGGER RejectWrite BEFORE DELETE ON WorkspaceContextBindings BEGIN SELECT RAISE(ABORT, 'Test save blocked'); END;",
                    "workspace_remember" => "CREATE TRIGGER RejectWrite BEFORE INSERT ON WorkspaceRecentSelections BEGIN SELECT RAISE(ABORT, 'Test save blocked'); END;",
                    _ => "CREATE TRIGGER RejectWrite BEFORE INSERT ON WorkspaceContextBindings BEGIN SELECT RAISE(ABORT, 'Test save blocked'); END;"
                };
                await seed.Database.ExecuteSqlRawAsync(trigger);
            }
        }

        Guid draft = Guid.Empty;
        if (launch)
        {
            var preparation = new ServiceCollection();
            preparation.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
            await using ServiceProvider issuer = preparation.BuildServiceProvider();
            var setup = new WorkspaceRegistration(issuer.GetRequiredService<IWorkspaceRegistrationStorageService>(),
                new Epic.Infra.Git.RepositoryFolderBrowser());
            draft = setup.Entry(create: true).DraftId!.Value;
        }

        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
        if (phase == "commit")
        {
            var acknowledgement = new LostSqliteCommitAcknowledgement();
            acknowledgement.AttachTo(services);
            acknowledgement.Arm();
        }
        else if (phase is "readback" or "before-write")
        {
            var readback = new RejectReadback { Armed = phase == "before-write" };
            LostSqliteCommitAcknowledgement.AttachTo(services, readback);
            if (phase == "readback")
            {
                LostSqliteCommitAcknowledgement.AttachTo(services, new ObserveCommit(() => readback.Armed = true));
            }
        }

        await using ServiceProvider faulted = services.BuildServiceProvider();
        var module = new WorkspaceModule();
        var registration = new WorkspaceRegistration(faulted.GetRequiredService<IWorkspaceRegistrationStorageService>(),
            new Epic.Infra.Git.RepositoryFolderBrowser());
        object arguments = launch
            ? new { draftId = draft, name = "Draft", repositories = Array.Empty<WorkspaceRepositoryInput>() }
            : unlink ? new { context, scope = "thread" }
            : remember ? new { context, workspaceId = workspace }
            : new { context, scope = "thread", workspaceId = workspace, confirmed = true };

        CallToolResult result = await RegisteredTools.InvokeAsync(module, registrations =>
        {
            module.ConfigureServices(registrations);
            registrations.AddSingleton<IConfigurationStorage>(new SqliteSettingsStorageService(path));
            registrations.AddSingleton(faulted.GetRequiredService<IWorkspaceRegistrationStorageService>());
            registrations.AddSingleton(registration);
            registrations.AddSingleton(faulted.GetRequiredService<IWorkspaceContextStorageService>());
            registrations.AddSingleton(faulted.GetRequiredService<IWorkspaceRecentSelectionStorageService>());
            registrations.AddSingleton(faulted.GetRequiredService<IWorkspaceCatalogQueryService>());
            registrations.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
        }, tool, arguments, CancellationToken.None);

        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.StructuredContent).IsNull();
        JsonElement savedReference = JsonSerializer.SerializeToElement(result.Meta!["epic/reference"]);
        if (phase == "readback" && !launch)
        {
            await Assert.That(ToolResults.WriteOutcomeOf(result)).IsNull();
        }
        else
        {
            await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(phase is "commit" or "readback" ? WriteOutcome.Unknown : WriteOutcome.Rejected);
        }

        await using ServiceProvider reopened = Sut;
        bool committed = phase is "commit" or "readback";
        if (launch)
        {
            await Assert.That(savedReference.GetProperty("draftId").GetGuid()).IsEqualTo(draft);
            await Assert.That(reopened.GetRequiredService<IWorkspaceCatalogQueryService>().FindWorkspace(draft) is not null).IsEqualTo(committed);
            return;
        }

        if (remember)
        {
            await Assert.That(savedReference.GetProperty("workspaceId").GetGuid()).IsEqualTo(workspace);
            await Assert.That(reopened.GetRequiredService<IWorkspaceRecentSelectionStorageService>()
                .Read(WorkspaceCatalogScope.OrganizationId, context.Authority, default)).IsEqualTo(committed ? workspace : null);
            return;
        }

        await Assert.That(savedReference.GetProperty("context").GetProperty("threadId").GetString()).IsEqualTo(context.ThreadId);
        await Assert.That(savedReference.GetProperty("context").GetProperty("authority").GetString()).IsEqualTo(context.Authority);
        await Assert.That(savedReference.GetProperty("scope").GetString()).IsEqualTo("thread");
        if (!unlink)
        {
            await Assert.That(savedReference.GetProperty("workspaceId").GetGuid()).IsEqualTo(workspace);
        }

        WorkspaceContextBinding[] bindings = reopened.GetRequiredService<IWorkspaceContextStorageService>()
            .Read(WorkspaceCatalogScope.OrganizationId, [reference], default);
        await Assert.That(bindings.Select(binding => binding.WorkspaceId))
            .IsEquivalentTo(committed != unlink ? new[] { workspace } : Array.Empty<Guid>());
    }

    private sealed class RejectReadback : DbCommandInterceptor
    {
        internal bool Armed { get; set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result) =>
            Armed ? throw new IOException("The test caller could not read Workspace storage.") : result;
    }

    private sealed class ObserveCommit(Action committed) : DbTransactionInterceptor
    {
        public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => committed();
    }

    [Test]
    public async Task IdentityPin_ReplaysOnlyTheVerifiedIdentityForAnAdmittedCheckout()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        await using ServiceProvider provider = Sut;
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "pinned", "Pinned");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");

        // Act
        var actual = provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsTrue();

        var verified = new ProviderRepositoryDto("github", "https://github.com/owner", "42");
        var repositoryUrl = new Uri("https://github.com/owner/repo");
        IWorkspaceRepositoryIdentityStore pin = provider.GetRequiredService<IWorkspaceRepositoryIdentityStore>();
        await Assert.That(pin.TryPin(Guid.NewGuid(), repository.Id, verified, repositoryUrl, CancellationToken.None)).IsFalse();
        await Assert.That(pin.TryPin(workspace.Id, repository.Id, verified, repositoryUrl, CancellationToken.None)).IsTrue();
        await Assert.That(pin.TryPin(workspace.Id, repository.Id, verified, repositoryUrl, CancellationToken.None)).IsTrue();
        await Assert.That(pin.TryPin(workspace.Id, repository.Id, verified with { NativeRepositoryId = "43" }, repositoryUrl, CancellationToken.None)).IsFalse();

        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        HostedRepository hosted = await Assert.That(catalog.FindRepository(repository.Id)!.HostedRepositories).HasSingleItem();
        await Assert.That(hosted.Identity).IsEqualTo(verified);
        await Assert.That(hosted.RepositoryLocator).IsEqualTo("owner/repo");
    }

    /// <summary>
    /// A pinned repository makes its workspace a user of the endpoint that hosts it, and no other workspace.
    /// </summary>
    [Test]
    public async Task IdentityPin_GivesOnlyTheWorkspaceOfTheRepositoryItsEndpoint()
    {
        // Arrange
        await PrepareAsync(_directory);
        await using ServiceProvider provider = Sut;
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "pinned", "Pinned");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");
        await Assert.That(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None)).IsTrue();
        Guid other = await RegisterWorkspaceAsync(provider, "other");
        IWorkspaceProviderConnections connections = provider.GetRequiredService<IWorkspaceProviderConnections>();

        // Act
        bool pinned = provider.GetRequiredService<IWorkspaceRepositoryIdentityStore>().TryPin(workspace.Id, repository.Id,
            new ProviderRepositoryDto("github", "https://github.com/owner", "42"), new Uri("https://github.com/owner/repo"), CancellationToken.None);

        // Assert
        await Assert.That(pinned).IsTrue();
        HostedRepository hosted = await Assert.That(
            provider.GetRequiredService<IWorkspaceCatalogQueryService>().FindRepository(repository.Id)!.HostedRepositories).HasSingleItem();
        WorkspaceProviderConnection endpoint = connections.List(workspace.Id, CancellationToken.None).Single();
        await Assert.That(endpoint.Id).IsEqualTo(hosted.ConnectionId);
        await Assert.That(connections.Find(workspace.Id, hosted.ConnectionId, CancellationToken.None)).IsEqualTo(endpoint);
        await Assert.That(connections.List(other, CancellationToken.None)).IsEmpty();
        await Assert.That(connections.Find(other, hosted.ConnectionId, CancellationToken.None)).IsNull();
    }

    /// <summary>
    /// Two workspaces of one organization do not get each other's endpoints. An endpoint that both registered
    /// has one identity.
    /// </summary>
    [Test]
    public async Task ProviderConnections_BelongOnlyToTheWorkspacesThatRegisteredThem()
    {
        // Arrange
        await PrepareAsync(_directory);
        await using ServiceProvider provider = Sut;
        Guid first = await RegisterWorkspaceAsync(provider, "first");
        Guid second = await RegisterWorkspaceAsync(provider, "second");
        IWorkspaceProviderConnections connections = provider.GetRequiredService<IWorkspaceProviderConnections>();
        var boards = new Uri("https://dev.azure.com/acme");

        // Act
        WorkspaceProviderConnection registered = connections.Register(first, "AzureDevOps", boards, CancellationToken.None)!;

        // Assert
        await Assert.That(connections.List(first, CancellationToken.None).Single()).IsEqualTo(registered);
        await Assert.That(connections.Find(first, registered.Id, CancellationToken.None)).IsEqualTo(registered);
        await Assert.That(connections.List(second, CancellationToken.None)).IsEmpty();
        await Assert.That(connections.Find(second, registered.Id, CancellationToken.None)).IsNull();

        // The second workspace gets the endpoint by registering it, under the identity the first one has for it.
        WorkspaceProviderConnection shared = connections.Register(second, "AzureDevOps", boards, CancellationToken.None)!;
        await Assert.That(shared).IsEqualTo(registered with { WorkspaceId = second });
        WorkspaceProviderConnection own = connections.Register(second, "GitHub", new Uri("https://github.com"), CancellationToken.None)!;
        await Assert.That(connections.List(second, CancellationToken.None).Select(connection => connection.Id))
            .IsEquivalentTo([shared.Id, own.Id], CollectionOrdering.Matching);

        // Registering an endpoint again changes nothing, and the first workspace still has only its own.
        await Assert.That(connections.Register(first, "AzureDevOps", boards, CancellationToken.None)).IsEqualTo(registered);
        await Assert.That(connections.List(first, CancellationToken.None).Single()).IsEqualTo(registered);
        await Assert.That(connections.Find(first, own.Id, CancellationToken.None)).IsNull();
    }

    /// <summary>
    /// A database from before workspaces had their own endpoints gives each workspace the endpoints it used:
    /// the ones that host its repositories and the ones of its Designer sources and work item references.
    /// </summary>
    [Test]
    [Arguments(SchemaUpgradeFixture.BeforeWorkspaceIdentities)]
    [Arguments(SchemaUpgradeFixture.BeforeWorkspaceProviderConnections)]
    public async Task Upgrade_GivesEachWorkspaceOnlyTheEndpointsItUsed(string originalSchema)
    {
        // Arrange
        string path = Path.Combine(_directory.Path, "epic.db");
        await SchemaUpgradeFixture.PrepareAsync(path, originalSchema, CancellationToken.None);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var hosting = Guid.NewGuid();
        var sources = Guid.NewGuid();
        var boards = Guid.NewGuid();
        var unused = Guid.NewGuid();
        string repository = Guid.NewGuid().ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(first.ToString("D"), s_organization, "first", "First");
            db.InsertWorkspace(second.ToString("D"), s_organization, "second", "Second");
            db.InsertLegacyRepository(repository, s_organization, "Local");
            db.InsertCheckout(repository, first.ToString("D"), s_organization, "Repository", "REPOSITORY", "C:/repo");
            db.InsertProvider(hosting.ToString("D"), s_organization, "GitHub", "https://github.com");
            db.InsertProvider(sources.ToString("D"), s_organization, "GitHub", "https://github.example");
            db.InsertProvider(boards.ToString("D"), s_organization, "AzureDevOps", "https://dev.azure.com/acme");
            db.InsertProvider(unused.ToString("D"), s_organization, "AzureDevOps", "https://dev.azure.com/unused");
            db.InsertRemote(repository, 0, s_organization, "https://github.com/owner/repo", hosting.ToString("D"), "owner/repo", null);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO DesignerGitRepositorySources
                    (Id, WorkspaceId, ProviderConnectionId, Provider, ProviderOrganization, NativeRepositoryId, RepositoryLocator, RepositoryName)
                    VALUES ({Guid.NewGuid().ToString("D")}, {second.ToString("D")}, {sources.ToString("D")}, 'github',
                            'https://github.example/owner', '42', 'owner/repo', 'repo');
                INSERT INTO DesignerWorkItemReferences (WorkspaceId, Id, ProviderConnectionId, ExternalId, Title)
                    VALUES ({first.ToString("D")}, {Guid.NewGuid().ToString("D")}, {boards.ToString("D")}, '17', 'First item'),
                           ({second.ToString("D")}, {Guid.NewGuid().ToString("D")}, {boards.ToString("D")}, '18', 'Second item');
                """);
        }

        // Act
        await EpicDatabaseMigrator.ApplyAsync(path, CancellationToken.None);

        // Assert
        await using ServiceProvider provider = Sut;
        IWorkspaceProviderConnections connections = provider.GetRequiredService<IWorkspaceProviderConnections>();
        await Assert.That(connections.List(first, CancellationToken.None).Select(connection => connection.Id)).IsEquivalentTo([hosting, boards]);
        await Assert.That(connections.List(second, CancellationToken.None).Select(connection => connection.Id)).IsEquivalentTo([sources, boards]);

        // An endpoint that nothing used belongs to no workspace. It keeps its identity for the workspace that registers it again.
        await Assert.That(connections.Find(first, unused, CancellationToken.None)).IsNull();
        await Assert.That(connections.Find(second, unused, CancellationToken.None)).IsNull();
        await Assert.That(connections.Register(second, "AzureDevOps", new Uri("https://dev.azure.com/unused"), CancellationToken.None)!.Id).IsEqualTo(unused);
        await Assert.That(connections.Find(first, unused, CancellationToken.None)).IsNull();
    }

    [Test]
    [Arguments("owner", "", nameof(ProviderRepositoryDto.NativeRepositoryId))]
    [Arguments("   ", "42", nameof(ProviderRepositoryDto.Organization))]
    public async Task IdentityPin_InvalidIdentity_LeavesCheckoutAvailableForAValidRetry(
        string organization, string nativeRepositoryId, string invalidParameter)
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        await using ServiceProvider provider = Sut;
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "retry", "Retry");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");

        // Assert
        await Assert.That(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None)).IsTrue();
        IWorkspaceRepositoryIdentityStore pin = provider.GetRequiredService<IWorkspaceRepositoryIdentityStore>();
        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        var invalid = new ProviderRepositoryDto("github", organization, nativeRepositoryId);
        var valid = new ProviderRepositoryDto("github", "https://github.com/owner", "42");
        var repositoryUrl = new Uri("https://github.com/owner/repo");

        // Act and assert
        await Assert.That(() =>
        {
            pin.TryPin(workspace.Id, repository.Id, invalid, repositoryUrl, CancellationToken.None);
        }).ThrowsExactly<ArgumentException>().WithParameterName(invalidParameter);
        await Assert.That(catalog.FindRepository(repository.Id)!.HostedRepositories).IsEmpty();
        await Assert.That(pin.TryPin(workspace.Id, repository.Id, valid, repositoryUrl, CancellationToken.None)).IsTrue();
        await Assert.That((catalog.FindRepository(repository.Id)!.HostedRepositories.Single()).Identity).IsEqualTo(valid);
    }

    /// <summary>
    /// Exposes a known save failure and an unconfirmed commit for each catalog mutation.
    /// </summary>
    [Test]
    [Arguments("register", false)]
    [Arguments("register", true)]
    [Arguments("link", false)]
    [Arguments("link", true)]
    [Arguments("unlink", false)]
    [Arguments("unlink", true)]
    [Arguments("pin", false)]
    [Arguments("pin", true)]
    [Arguments("remember", false)]
    [Arguments("remember", true)]
    public async Task Write_ReportsSaveFailureOrUnconfirmedCommitWithItsCause(string operation, bool unknown)
    {
        string path = await PrepareAsync(_directory);
        var acknowledgement = new LostSqliteCommitAcknowledgement();
        await using ServiceProvider provider = Compose(path, acknowledgement);
        IWorkspaceRegistrationStorageService registrations = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "write", "Write");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");
        var checkouts = new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") };
        IWorkspaceContextStorageService contexts = provider.GetRequiredService<IWorkspaceContextStorageService>();
        var binding = new WorkspaceContextBinding(workspace.OrganizationId, workspace.Id, new("host/account", "thread", "write"));
        IWorkspaceRepositoryIdentityStore identity = provider.GetRequiredService<IWorkspaceRepositoryIdentityStore>();
        IWorkspaceRecentSelectionStorageService recent = provider.GetRequiredService<IWorkspaceRecentSelectionStorageService>();
        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        if (operation != "register")
        {
            registrations.TryRegister(workspace, checkouts, default);
        }

        if (operation == "unlink")
        {
            contexts.Link(binding, null, default);
        }

        (string Table, string Verb, Action Write, Func<bool> IsRetained) scenario = operation switch
        {
            "register" => ("Workspaces", "INSERT", () => registrations.TryRegister(workspace, checkouts, default),
                () => catalog.FindWorkspace(workspace.Id) is not null),
            "link" => ("WorkspaceContextBindings", "INSERT", () => contexts.Link(binding, null, default),
                () => contexts.Read(workspace.OrganizationId, [binding.Reference], default).Length == 1),
            "unlink" => ("WorkspaceContextBindings", "DELETE", () => contexts.Unlink(workspace.OrganizationId, binding.Reference, default),
                () => contexts.Read(workspace.OrganizationId, [binding.Reference], default).Length == 0),
            "pin" => ("RepositoryRemotes", "INSERT", () => identity.TryPin(workspace.Id, repository.Id,
                new("github", "https://github.com/owner", "42"), new Uri("https://github.com/owner/repo"), default),
                () => catalog.FindRepository(repository.Id)!.HostedRepositories.Count == 1),
            "remember" => ("WorkspaceRecentSelections", "INSERT", () => recent.Save(workspace.OrganizationId, "host/account", workspace.Id, default),
                () => recent.Read(workspace.OrganizationId, "host/account", default) == workspace.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        if (!unknown)
        {
            string trigger = $"CREATE TRIGGER RejectWrite BEFORE {scenario.Verb} ON {scenario.Table} BEGIN SELECT RAISE(ABORT, 'save failed'); END;";
            await db.Database.ExecuteSqlRawAsync(trigger);
        }

        if (unknown)
        {
            acknowledgement.Arm();
        }

        WorkspaceStorageException error = (await Assert.That(scenario.Write).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(error.OutcomeUnknown).IsEqualTo(unknown);
        await Assert.That(error.ReadFailure).IsFalse();
        if (unknown)
        {
            await Assert.That(error.InnerException).IsTypeOf<IOException>();
        }
        else
        {
            await Assert.That(error.InnerException).IsTypeOf<DbUpdateException>();
        }

        await Assert.That(scenario.IsRetained()).IsEqualTo(unknown);
    }

    [Test]
    public async Task ListWorkspaces_CancelledWhenReaderOpens_DoesNotReadTheRestOfTheCatalog()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace(Guid.NewGuid().ToString("D"), s_organization, "first", "A First");
            // Materializing this row throws if the query keeps going past the first row.
            seed.InsertWorkspace("not-an-identity", s_organization, "last", "Z Last");
        }

        await using ServiceProvider provider = Sut;
        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        using var cancellation = new CancellationTokenSource();
        using var observer = new CancelWhenReaderOpens(path, "Workspaces", cancellation);
        using IDisposable subscription = DiagnosticListener.AllListeners.Subscribe(observer);

        // Assert
        // Act and assert
        OperationCanceledException error = (await Assert.That(() =>
        {
            catalog.ListWorkspaces(cancellationToken: cancellation.Token);
        }).ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(error.CancellationToken).IsEqualTo(cancellation.Token);
    }

    [Test]
    public async Task ListRepositories_CancelledWhenReaderOpens_DoesNotReadTheRemainingCheckouts()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            string id = workspace.ToString("D");
            seed.InsertWorkspace(id, s_organization, "checkouts", "Checkouts");
            string first = Guid.NewGuid().ToString("D");
            seed.InsertRepository(first, s_organization, id, "Local");
            seed.InsertCheckout(first, id, s_organization, "A First", "A FIRST", "C:/first");
            seed.InsertRepository("not-an-identity", s_organization, id, "Local");
            seed.InsertCheckout("not-an-identity", id, s_organization, "Z Last", "Z LAST", "C:/last");
        }

        var catalog = new SqliteWorkspaceCatalogQueryService(path);
        using var cancellation = new CancellationTokenSource();
        using var observer = new CancelWhenReaderOpens(path, "WorkspaceRepositories", cancellation);
        using IDisposable subscription = DiagnosticListener.AllListeners.Subscribe(observer);

        // Act
        Func<IReadOnlyList<RepositoryCheckout>> act = () => catalog.ListRepositories(workspace, cancellationToken: cancellation.Token);

        // Assert
        OperationCanceledException error = (await Assert.That(act).ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(error.CancellationToken).IsEqualTo(cancellation.Token);
    }

    [Test]
    public async Task FindRepository_CancelledWhenReaderOpens_DoesNotReadTheRemainingRemotes()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        var repository = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            string id = repository.ToString("D");
            string endpoint = Guid.NewGuid().ToString("D");
            seed.InsertReleasedRepository(id, s_organization, "Local");
            seed.InsertProvider(endpoint, s_organization, "GitHub", "https://github.com");
            seed.InsertProvider("not-an-identity", s_organization, "GitHub", "https://example.test");
            seed.InsertRemote(id, 0, s_organization, "https://github.com/owner/repo", endpoint, "owner/repo", null);
            seed.InsertRemote(id, 1, s_organization, "https://example.test/owner/repo", "not-an-identity", "owner/repo", null);
        }

        var catalog = new SqliteWorkspaceCatalogQueryService(path);
        using var cancellation = new CancellationTokenSource();
        using var observer = new CancelWhenReaderOpens(path, "RepositoryRemotes", cancellation);
        using IDisposable subscription = DiagnosticListener.AllListeners.Subscribe(observer);

        // Act
        Func<RepositoryRegistration?> act = () => catalog.FindRepository(repository, cancellation.Token);

        // Assert
        OperationCanceledException error = (await Assert.That(act).ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(error.CancellationToken).IsEqualTo(cancellation.Token);
    }

    [Test]
    public async Task Registration_CancelledWhileBuildingCheckouts_StopsAndAllowsRetry()
    {
        // Arrange
        string path = await PrepareAsync(_directory);
        await using ServiceProvider provider = Sut;
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "cancel", "Cancel");
        GitRepository first = workspace.CreateRepository("First");
        GitRepository second = workspace.CreateRepository("Second");
        using var cancellation = new CancellationTokenSource();
        var checkouts = new CancelOnFirstCheckout(cancellation)
        {
            [first.Id] = ("C:/first", null),
            [second.Id] = ("C:/second", null)
        };
        IWorkspaceRegistrationStorageService storage = provider.GetRequiredService<IWorkspaceRegistrationStorageService>();
        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();

        // Act
        Func<bool> act = () => storage.TryRegister(workspace, checkouts, cancellation.Token);

        // Assert
        OperationCanceledException error = (await Assert.That(act).ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(error.CancellationToken).IsEqualTo(cancellation.Token);
        await Assert.That(checkouts.ReadCount).IsEqualTo(1);
        await Assert.That(catalog.FindWorkspace(workspace.Id)).IsNull();
        await Assert.That(storage.TryRegister(workspace, new Dictionary<Guid, (string, string?)>(checkouts), CancellationToken.None)).IsTrue();
        await Assert.That(catalog.ListRepositories(workspace.Id).Count).IsEqualTo(2);
    }

    private sealed class CancelOnFirstCheckout(CancellationTokenSource cancellation)
        : Dictionary<Guid, (string Path, string? ShortName)>, IReadOnlyDictionary<Guid, (string Path, string? ShortName)>
    {
        public int ReadCount { get; private set; }

        (string Path, string? ShortName) IReadOnlyDictionary<Guid, (string Path, string? ShortName)>.this[Guid key]
        {
            get
            {
                if (++ReadCount == 1)
                {
                    cancellation.Cancel();
                }

                return this[key];
            }
        }
    }

    private sealed class CancelWhenReaderOpens(string path, string table, CancellationTokenSource cancellation)
        : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly List<IDisposable> _subscriptions = [];

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.EntityFrameworkCore")
            {
                _subscriptions.Add(listener.Subscribe(this, name => name == RelationalEventId.CommandExecuted.Name));
            }
        }

        public void OnNext(KeyValuePair<string, object?> notification)
        {
            if (notification.Value is CommandExecutedEventData { ExecuteMethod: DbCommandMethod.ExecuteReader } data
                && data.Command.Connection?.DataSource == path
                && data.Command.CommandText.Contains($"\"{table}\"", StringComparison.Ordinal))
            {
                cancellation.Cancel();
            }
        }

        public void OnCompleted() { }

        public void OnError(Exception error) { }

        public void Dispose()
        {
            foreach (IDisposable subscription in _subscriptions)
            {
                subscription.Dispose();
            }
        }
    }

    private static async Task<string> PrepareAsync(TemporaryDirectory directory)
    {
        string path = Path.Combine(directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        return path;
    }

    private static async Task<Guid> RegisterWorkspaceAsync(ServiceProvider provider, string code)
    {
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, code, code);
        await Assert.That(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)>(), CancellationToken.None)).IsTrue();
        return workspace.Id;
    }

    private static ServiceProvider Compose(string path, LostSqliteCommitAcknowledgement? acknowledgement = null)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
        acknowledgement?.AttachTo(services);
        return services.BuildServiceProvider();
    }

    private static Task<int> LinkProviderAsync(EpicDbContext db, Guid workspace, Guid connection) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO WorkspaceProviderConnections (WorkspaceId, ConnectionId, OrganizationId)
            VALUES ({workspace.ToString("D")}, {connection.ToString("D")}, {s_organization});
            """);

    private static Task<string> TextAsync(EpicDbContext db, string sql) => db.Database.SqlQueryRaw<string>(sql).SingleAsync();
}
