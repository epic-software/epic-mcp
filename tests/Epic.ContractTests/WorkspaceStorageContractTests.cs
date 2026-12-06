using System.Diagnostics;
using Epic.Database.Migrations;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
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
        await Assert.That(act).ThrowsExactly<InvalidDataException>();
        await Assert.That(() => provider.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .List(WorkspaceCatalogScope.OrganizationId)).ThrowsExactly<InvalidDataException>();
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
            seed.InsertRepository(resolved.ToString("D"), s_organization, "Local");
            seed.InsertRemote(resolved.ToString("D"), 0, s_organization, "https://example.test/resolved", connection.ToString("D"), "owner/name",
                """{"Provider":"github","Organization":"owner","NativeRepositoryId":"42","Unknown":true}""");
            seed.InsertRepository(unresolved.ToString("D"), s_organization, "Local");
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
            seed.InsertRepository(repository.ToString("D"), s_organization, "Local");
            seed.InsertRemote(repository.ToString("D"), 0, s_organization, "https://example.test/damaged", connection.ToString("D"), "owner/name", stored);
        }

        IWorkspaceCatalogQueryService catalog = new SqliteWorkspaceCatalogQueryService(path);

        // Act
        Func<RepositoryRegistration?> act = () => catalog.FindRepository(repository);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidDataException>();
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
        await Assert.That(act).ThrowsExactly<InvalidDataException>();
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
            seed.InsertRepository(first, s_organization, "Local");
            seed.InsertCheckout(first, id, s_organization, "A First", "A FIRST", "C:/first");
            seed.InsertRepository("not-an-identity", s_organization, "Local");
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
            seed.InsertRepository(id, s_organization, "Local");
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

    private static ServiceProvider Compose(string path)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
        return services.BuildServiceProvider();
    }

    private static Task<string> TextAsync(EpicDbContext db, string sql) => db.Database.SqlQueryRaw<string>(sql).SingleAsync();
}
