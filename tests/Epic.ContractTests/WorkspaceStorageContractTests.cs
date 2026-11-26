using System.Diagnostics;
using Epic.Database.Migrations;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Verifies what the Workspace SQL adapter stores and how it reports rows it cannot read.
/// </summary>
/// <remarks>
/// Damaged rows are written with SQL, the way a database from another source would arrive, and read
/// through the production registrations.
/// </remarks>
[Trait("Requirement", "workspace-storage-contract")]
public sealed class WorkspaceStorageContractTests
{
    private static readonly string s_organization = WorkspaceCatalogScope.OrganizationId.ToString("D");

    /// <summary>
    /// Other modules compare these identities as text, so the stored form must not follow the provider default.
    /// </summary>
    [Fact]
    public async Task Registration_StoresIdentitiesInLowercaseHyphenatedFormAndTheOriginUnderItsFrozenName()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        await using ServiceProvider provider = Compose(path);
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), Guid.NewGuid(), "stored", "Stored");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");

        Assert.True(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None));

        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        Assert.Equal(workspace.Id.ToString("D"), await TextAsync(db, "SELECT WorkspaceId AS Value FROM Workspaces"));
        Assert.Equal(workspace.OrganizationId.ToString("D"), await TextAsync(db, "SELECT OrganizationId AS Value FROM Workspaces"));
        Assert.Equal(repository.Id.ToString("D"), await TextAsync(db, "SELECT RepositoryId AS Value FROM Repositories"));
        Assert.Equal(repository.Id.ToString("D"), await TextAsync(db, "SELECT RepositoryId AS Value FROM WorkspaceRepositories"));
        Assert.Equal(workspace.Id.ToString("D"), await TextAsync(db, "SELECT WorkspaceId AS Value FROM WorkspaceRepositories"));
        Assert.Equal("Local", await TextAsync(db, "SELECT Origin AS Value FROM Repositories"));
    }

    [Fact]
    public async Task ContextLink_StoresTheWorkspaceIdentityInLowercaseHyphenatedForm()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace(workspace.ToString("D"), s_organization, "linked", "Linked");
        }

        await using ServiceProvider provider = Compose(path);
        provider.GetRequiredService<IWorkspaceContextStorageService>().Link(
            new(WorkspaceCatalogScope.OrganizationId, workspace, new("host/account", "thread", "stored")), null, CancellationToken.None);

        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        Assert.Equal(workspace.ToString("D"), await TextAsync(db, "SELECT WorkspaceId AS Value FROM WorkspaceContextBindings"));
        Assert.Equal(s_organization, await TextAsync(db, "SELECT OrganizationId AS Value FROM WorkspaceContextBindings"));
    }

    /// <summary>
    /// A stored identity that is no identity is a storage failure, not a malformed argument of the caller.
    /// </summary>
    [Fact]
    public async Task StoredIdentityThatIsNotAnIdentity_IsReportedAsDamagedData()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace("not-an-identity", s_organization, "damaged", "Damaged");
        }

        await using ServiceProvider provider = Compose(path);

        Assert.Throws<InvalidDataException>(() => provider.GetRequiredService<IWorkspaceCatalogQueryService>().ListWorkspaces());
        Assert.Throws<InvalidDataException>(() => provider.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .List(WorkspaceCatalogScope.OrganizationId));
    }

    [Fact]
    public async Task StoredProviderIdentity_IsReadByItsFrozenMemberNames()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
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

        HostedRepository hosted = Assert.Single(catalog.FindRepository(resolved)!.HostedRepositories);
        Assert.Equal(connection, hosted.ConnectionId);
        Assert.Equal("owner/name", hosted.RepositoryLocator);
        Assert.Equal(new ProviderRepositoryDto("github", "owner", "42"), hosted.Identity);
        Assert.Null(Assert.Single(catalog.FindRepository(unresolved)!.HostedRepositories).Identity);
    }

    /// <summary>
    /// A provider identity document the adapter cannot read is a storage failure, whatever is wrong with it.
    /// </summary>
    [Theory]
    [InlineData("""{"Provider":"","Organization":"owner","NativeRepositoryId":"42"}""")]
    [InlineData("""{"provider":"github","organization":"owner","nativeRepositoryId":"42"}""")]
    [InlineData("""{"Provider":"github","Organization":"owner"}""")]
    [InlineData("""{"Provider":"github","Organization":"owner","NativeRepositoryId":42}""")]
    [InlineData("[]")]
    [InlineData("not json")]
    public async Task StoredProviderIdentityThatCannotBeRead_IsReportedAsDamagedData(string stored)
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        var repository = Guid.NewGuid();
        var connection = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertProvider(connection.ToString("D"), s_organization, "GitHub", "https://github.com");
            seed.InsertRepository(repository.ToString("D"), s_organization, "Local");
            seed.InsertRemote(repository.ToString("D"), 0, s_organization, "https://example.test/damaged", connection.ToString("D"), "owner/name", stored);
        }

        IWorkspaceCatalogQueryService catalog = new SqliteWorkspaceCatalogQueryService(path);

        Assert.Throws<InvalidDataException>(() => catalog.FindRepository(repository));
    }

    /// <summary>
    /// The domain rejects an empty workspace identity with an argument error. From a stored row that is damaged data.
    /// </summary>
    [Fact]
    public async Task StoredContextBindingTheDomainRejects_IsReportedAsDamagedData()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        string empty = Guid.Empty.ToString("D");
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace(empty, s_organization, "empty", "Empty");
            seed.InsertContextBinding(s_organization, "host/account", "thread", "damaged", empty);
        }

        await using ServiceProvider provider = Compose(path);
        IWorkspaceContextStorageService store = provider.GetRequiredService<IWorkspaceContextStorageService>();

        Assert.Throws<InvalidDataException>(() =>
            store.Read(WorkspaceCatalogScope.OrganizationId, [new("host/account", "thread", "damaged")], CancellationToken.None));
    }

    [Fact]
    public async Task ContextRead_ReturnsEachBoundContextOnceInTheRequestedOrder()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace(workspace.ToString("D"), s_organization, "bound", "Bound");
            seed.InsertContextBinding(s_organization, "host/account", "project", "shared", workspace.ToString("D"));
            seed.InsertContextBinding(s_organization, "host/account", "thread", "shared", workspace.ToString("D"));
            // Same authority and external identity as the request below, but neither requested scope nor requested pair.
            seed.InsertContextBinding(s_organization, "other/account", "thread", "shared", workspace.ToString("D"));
        }

        await using ServiceProvider provider = Compose(path);
        var thread = new WorkspaceContextReference("host/account", "thread", "shared");
        var project = new WorkspaceContextReference("host/account", "project", "shared");
        var unbound = new WorkspaceContextReference("host/account", "thread", "unbound");

        WorkspaceContextBinding[] bindings = provider.GetRequiredService<IWorkspaceContextStorageService>()
            .Read(WorkspaceCatalogScope.OrganizationId, [thread, unbound, project, thread], CancellationToken.None);

        Assert.Equal(new[] { thread, project }, bindings.Select(binding => binding.Reference));
        Assert.All(bindings, binding => Assert.Equal(workspace, binding.WorkspaceId));
    }

    [Fact]
    public void AddWorkspacePersistence_KeepsTheOriginalSignatureAndRejectsABlankPath()
    {
        var services = new ServiceCollection();

        Action<IServiceCollection, string, WorkspaceAccess?> register = WorkspacePersistence.AddWorkspacePersistence;
        services.AddWorkspacePersistence(path: "C:/epic/epic.db", access: WorkspaceAccess.Unrestricted);
        Assert.Throws<ArgumentException>(() => register(new ServiceCollection(), " ", WorkspaceAccess.Unrestricted));
        Assert.Throws<ArgumentNullException>(() => WorkspacePersistence.AddWorkspacePersistence(null!, "C:/epic/epic.db", WorkspaceAccess.Unrestricted));
    }

    /// <summary>
    /// The composed adapters share one unit of work, so a registration is visible to the catalog at once.
    /// </summary>
    [Fact]
    public async Task Composition_CatalogSeesWhatRegistrationCommitted()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        await using ServiceProvider provider = Compose(path);
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "composed", "Composed");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");

        Assert.True(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None));

        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        Assert.Equal(new WorkspaceSummary(workspace.Id, workspace.OrganizationId, "composed", "Composed"), catalog.FindWorkspace(workspace.Id));
        RepositoryCheckout checkout = Assert.Single(catalog.ListRepositories(workspace.Id));
        Assert.Equal(new RepositoryCheckout(workspace.Id, "Composed", repository.Id, "Repository", "REPO", "C:/repo"), checkout);
        Assert.Empty(catalog.FindRepository(repository.Id)!.HostedRepositories);
    }

    [Fact]
    public async Task IdentityPin_ReplaysOnlyTheVerifiedIdentityForAnAdmittedCheckout()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        await using ServiceProvider provider = Compose(path);
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "pinned", "Pinned");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");
        Assert.True(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None));

        var verified = new ProviderRepositoryDto("github", "https://github.com/owner", "42");
        var repositoryUrl = new Uri("https://github.com/owner/repo");
        IWorkspaceRepositoryIdentityStore pin = provider.GetRequiredService<IWorkspaceRepositoryIdentityStore>();
        Assert.False(pin.TryPin(Guid.NewGuid(), repository.Id, verified, repositoryUrl, CancellationToken.None));
        Assert.True(pin.TryPin(workspace.Id, repository.Id, verified, repositoryUrl, CancellationToken.None));
        Assert.True(pin.TryPin(workspace.Id, repository.Id, verified, repositoryUrl, CancellationToken.None));
        Assert.False(pin.TryPin(workspace.Id, repository.Id, verified with { NativeRepositoryId = "43" }, repositoryUrl, CancellationToken.None));

        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        HostedRepository hosted = Assert.Single(catalog.FindRepository(repository.Id)!.HostedRepositories);
        Assert.Equal(verified, hosted.Identity);
        Assert.Equal("owner/repo", hosted.RepositoryLocator);
    }

    [Theory]
    [InlineData("owner", "", nameof(ProviderRepositoryDto.NativeRepositoryId))]
    [InlineData("   ", "42", nameof(ProviderRepositoryDto.Organization))]
    public async Task IdentityPin_InvalidIdentity_LeavesCheckoutAvailableForAValidRetry(
        string organization, string nativeRepositoryId, string invalidParameter)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        await using ServiceProvider provider = Compose(path);
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "retry", "Retry");
        GitRepository repository = workspace.CreateRepository("Repository", shortName: "REPO");
        Assert.True(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace,
            new Dictionary<Guid, (string, string?)> { [repository.Id] = ("C:/repo", "REPO") }, CancellationToken.None));
        IWorkspaceRepositoryIdentityStore pin = provider.GetRequiredService<IWorkspaceRepositoryIdentityStore>();
        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        var invalid = new ProviderRepositoryDto("github", organization, nativeRepositoryId);
        var valid = new ProviderRepositoryDto("github", "https://github.com/owner", "42");
        var repositoryUrl = new Uri("https://github.com/owner/repo");

        // Act and assert
        Assert.Throws<ArgumentException>(invalidParameter, () =>
        {
            pin.TryPin(workspace.Id, repository.Id, invalid, repositoryUrl, CancellationToken.None);
        });
        Assert.Empty(catalog.FindRepository(repository.Id)!.HostedRepositories);
        Assert.True(pin.TryPin(workspace.Id, repository.Id, valid, repositoryUrl, CancellationToken.None));
        Assert.Equal(valid, Assert.Single(catalog.FindRepository(repository.Id)!.HostedRepositories).Identity);
    }

    [Fact]
    public async Task ListWorkspaces_CancelledWhenReaderOpens_DoesNotReadTheRestOfTheCatalog()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        await using (EpicDbContext seed = EpicDbContextFactory.Create(path))
        {
            seed.InsertWorkspace(Guid.NewGuid().ToString("D"), s_organization, "first", "A First");
            // Materializing this row throws if the query keeps going past the first row.
            seed.InsertWorkspace("not-an-identity", s_organization, "last", "Z Last");
        }

        await using ServiceProvider provider = Compose(path);
        IWorkspaceCatalogQueryService catalog = provider.GetRequiredService<IWorkspaceCatalogQueryService>();
        using var cancellation = new CancellationTokenSource();
        using var observer = new CancelWhenReaderOpens(path, "Workspaces", cancellation);
        using IDisposable subscription = DiagnosticListener.AllListeners.Subscribe(observer);

        // Act and assert
        OperationCanceledException error = Assert.Throws<OperationCanceledException>(() =>
        {
            catalog.ListWorkspaces(cancellationToken: cancellation.Token);
        });
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    [Fact]
    public async Task ListRepositories_CancelledWhenReaderOpens_DoesNotReadTheRemainingCheckouts()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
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

        OperationCanceledException error = Assert.Throws<OperationCanceledException>(
            () => catalog.ListRepositories(workspace, cancellationToken: cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    [Fact]
    public async Task FindRepository_CancelledWhenReaderOpens_DoesNotReadTheRemainingRemotes()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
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

        OperationCanceledException error = Assert.Throws<OperationCanceledException>(
            () => catalog.FindRepository(repository, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    [Fact]
    public async Task Registration_CancelledWhileBuildingCheckouts_StopsAndAllowsRetry()
    {
        using var directory = new TemporaryDirectory();
        string path = await PrepareAsync(directory);
        await using ServiceProvider provider = Compose(path);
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

        OperationCanceledException error = Assert.Throws<OperationCanceledException>(
            () => storage.TryRegister(workspace, checkouts, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(1, checkouts.ReadCount);
        Assert.Null(catalog.FindWorkspace(workspace.Id));
        Assert.True(storage.TryRegister(workspace, new Dictionary<Guid, (string, string?)>(checkouts), CancellationToken.None));
        Assert.Equal(2, catalog.ListRepositories(workspace.Id).Count);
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
        await EpicDatabaseMigrator.ApplyAsync(path);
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
