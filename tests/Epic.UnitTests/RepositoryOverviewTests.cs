using Epic.Workspace;
using Epic.Workspace.Domain;

namespace Epic.UnitTests;

/// <summary>
/// Proves that the repository overview reads checkout placement, disk state and worktree placement from the
/// workspace aggregates, against the in-memory checkout store and the checkout doubles.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-checkout-store")]
public sealed class RepositoryOverviewTests : IAsyncDisposable
{
    private static readonly Uri s_address = new("https://github.com/energy/pricing.git");
    private static readonly string s_folder = OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";
    private static readonly string s_externalPath = OperatingSystem.IsWindows() ? @"D:\src\tools" : "/src/tools";
    private static readonly string s_outsidePath = OperatingSystem.IsWindows() ? @"D:\elsewhere\pricing-fix" : "/elsewhere/pricing-fix";

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _workspaceId = Guid.NewGuid();
    private readonly WorkspaceLayout _layout = WorkspaceLayout.Create(s_folder);
    private readonly ProviderConnection _connection;
    private readonly InMemoryWorkspaceCheckoutStore _store = new();
    private readonly FakeCheckoutDisk _disk = new();
    private readonly FakeWorktreeReader _reader = new();
    private readonly CheckoutOperations _operations = new();
    private readonly RepositoryOverview _overview;

    /// <summary>
    /// Stores one workspace with a folder and links a provider connection to it.
    /// </summary>
    public RepositoryOverviewTests()
    {
        _connection = new(Guid.NewGuid(), _organizationId, RemoteProvider.GitHub, new Uri("https://github.com"));
        _store.AddWorkspace(_workspaceId, _organizationId, "lab", "Lab", s_folder);
        _store.LinkConnection(_workspaceId, _connection);
        _overview = new RepositoryOverview(_store, _disk, _reader, _operations);
    }

    /// <summary>
    /// Stops the checkout operations the tests started.
    /// </summary>
    public ValueTask DisposeAsync() => _operations.DisposeAsync();

    [Test]
    public async Task List_ManagedCheckoutOnDisk_ReportsItReady()
    {
        // Arrange
        GitRepository repository = Hosted("pr");
        _store.AddRepository(repository, _workspaceId, "pricing");
        _disk.AddManagedCheckout(_layout, "pricing");

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Folder).IsEqualTo(_layout.Folder);
        await Assert.That(actual.Repositories).IsEquivalentTo(new[]
        {
            new RepositoryOverviewEntry(repository.Id, "pricing", "pricing", "pr", RepositoryPlacement.Managed, RepositoryCheckoutState.Ready, false, true),
        });
        await Assert.That(actual.Untracked).IsEmpty();
        await Assert.That(actual.Operations).IsEmpty();
    }

    [Test]
    public async Task List_ManagedCheckoutNotOnDisk_ReportsItMissing()
    {
        // Arrange
        GitRepository repository = Hosted();
        _store.AddRepository(repository, _workspaceId, "pricing");

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories).IsEquivalentTo(new[]
        {
            new RepositoryOverviewEntry(repository.Id, "pricing", "pricing", null, RepositoryPlacement.Managed, RepositoryCheckoutState.Missing, false, true),
        });
    }

    [Test]
    public async Task List_ExternalCheckoutOnDisk_ReportsItReady()
    {
        // Arrange
        GitRepository repository = CloneOnly();
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddCheckout(s_externalPath);

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories).IsEquivalentTo(new[]
        {
            new RepositoryOverviewEntry(repository.Id, "tools", "tools", null, RepositoryPlacement.External, RepositoryCheckoutState.Ready, false, false),
        });
    }

    [Test]
    public async Task List_ExternalCheckoutNotOnDisk_ReportsItMissing()
    {
        // Arrange
        GitRepository repository = CloneOnly();
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories).IsEquivalentTo(new[]
        {
            new RepositoryOverviewEntry(repository.Id, "tools", "tools", null, RepositoryPlacement.External, RepositoryCheckoutState.Missing, false, false),
        });
    }

    [Test]
    public async Task List_ExternalCheckoutWithManagedCloneOfItsName_OffersAdoption()
    {
        // Arrange
        GitRepository repository = CloneOnly();
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddCheckout(s_externalPath);
        _disk.AddManagedCheckout(_layout, "tools");

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories.Single().CanAdopt).IsTrue();
    }

    [Test]
    public async Task List_ManagedCheckoutOnDisk_DoesNotOfferAdoption()
    {
        // Arrange
        _store.AddRepository(Hosted(), _workspaceId, "pricing");
        _disk.AddManagedCheckout(_layout, "pricing");

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories.Single().CanAdopt).IsFalse();
    }

    [Test]
    [Arguments(true, false, true)]
    [Arguments(false, false, false)]
    [Arguments(true, true, false)]
    public async Task List_CloneAddressAndPlacement_DecideWhetherTheCheckoutCanBeCloned(bool hosted, bool external, bool expected)
    {
        // Arrange
        GitRepository repository = hosted ? Hosted() : CloneOnly();
        _store.AddRepository(repository, _workspaceId, "pricing", external ? s_externalPath : null);

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories.Single().CanClone).IsEqualTo(expected);
    }

    [Test]
    public async Task List_CloneFoldersInTheWorkspace_ReportsThoseNoManagedCheckoutHolds()
    {
        // Arrange
        _store.AddRepository(Hosted(), _workspaceId, "pricing");
        _store.AddRepository(CloneOnly(), _workspaceId, "tools", s_externalPath);
        _disk.AddManagedCheckout(_layout, "pricing");
        _disk.AddManagedCheckout(_layout, "tools");
        _disk.AddManagedCheckout(_layout, "orphan");

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(string.Join(",", actual.Untracked)).IsEqualTo("orphan,tools");
    }

    [Test]
    public async Task List_NoFolderChosen_ReportsNoFolderAndNothingUntracked()
    {
        // Arrange
        var workspaceId = Guid.NewGuid();
        _store.AddWorkspace(workspaceId, _organizationId, "bare", "Bare");
        GitRepository repository = Hosted();
        _store.AddRepository(repository, workspaceId, "pricing");
        _disk.GitFoldersFailure = new InvalidOperationException("The folder must not be scanned.");

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Folder).IsNull();
        await Assert.That(actual.Untracked).IsEmpty();
        await Assert.That(actual.Repositories).IsEquivalentTo(new[]
        {
            new RepositoryOverviewEntry(repository.Id, "pricing", "pricing", null, RepositoryPlacement.Managed, RepositoryCheckoutState.Missing, false, true),
        });
    }

    [Test]
    public async Task List_StoredFolderFailsTheFolderRule_ReportsNoFolderAndNothingUntracked()
    {
        // Arrange
        _store.SetStoredFolder(_workspaceId, "relative-folder");
        _store.AddRepository(Hosted(), _workspaceId, "pricing");
        _disk.GitFoldersFailure = new InvalidOperationException("The folder must not be scanned.");

        // Act
        WorkspaceRepositoryOverview actual = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Folder).IsNull();
        await Assert.That(actual.Untracked).IsEmpty();
        await Assert.That(actual.Repositories.Single().State).IsEqualTo(RepositoryCheckoutState.Missing);
    }

    [Test]
    public async Task List_UnknownWorkspace_ThrowsWorkspaceSetupException()
    {
        // Arrange
        var unknown = Guid.NewGuid();

        // Act
        Action act = () => _overview.List(unknown, CancellationToken.None);

        // Assert
        WorkspaceSetupException error = (await Assert.That(act).ThrowsExactly<WorkspaceSetupException>())!;
        await Assert.That(error.Message).IsEqualTo("This workspace is not available on this Epic host.");
    }

    [Test]
    public async Task List_CheckoutsOnDisk_DoesNotReadGit()
    {
        // Arrange
        _store.AddRepository(Hosted(), _workspaceId, "pricing");
        _store.AddRepository(CloneOnly(), _workspaceId, "tools", s_externalPath);
        _disk.AddManagedCheckout(_layout, "pricing");
        _disk.AddCheckout(s_externalPath);

        // Act
        _ = _overview.List(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(_reader.TotalCalls).IsEqualTo(0);
    }

    [Test]
    public async Task WorktreesAsync_NoLocalPath_ThrowsRepositoryChangesException()
    {
        // Arrange
        var workspaceId = Guid.NewGuid();
        _store.AddWorkspace(workspaceId, _organizationId, "bare", "Bare");
        GitRepository repository = Hosted();
        _store.AddRepository(repository, workspaceId, "pricing");

        // Act
        Func<Task> act = () => _overview.WorktreesAsync(workspaceId, repository.Id, CancellationToken.None);

        // Assert
        RepositoryChangesException error = (await Assert.That(act).ThrowsExactly<RepositoryChangesException>())!;
        await Assert.That(error.Message).IsEqualTo("There is no local checkout for this repository.");
    }

    [Test]
    public async Task WorktreesAsync_ManagedCheckoutMissingOnDisk_ReturnsEmptyWithoutReadingGit()
    {
        // Arrange
        GitRepository repository = Hosted();
        _store.AddRepository(repository, _workspaceId, "pricing");

        // Act
        RepositoryOverviewWorktrees actual = await _overview.WorktreesAsync(_workspaceId, repository.Id, CancellationToken.None);

        // Assert
        await Assert.That(actual.BaseRef).IsNull();
        await Assert.That(actual.Truncated).IsFalse();
        await Assert.That(actual.Worktrees).IsEmpty();
        await Assert.That(_reader.TotalCalls).IsEqualTo(0);
    }

    [Test]
    public async Task WorktreesAsync_ManagedCheckoutWithWorktrees_ClassifiesMainManagedAndOutside()
    {
        // Arrange
        GitRepository repository = Hosted();
        _store.AddRepository(repository, _workspaceId, "pricing");
        string main = _disk.AddManagedCheckout(_layout, "pricing");
        string managed = _layout.WorktreePath("pricing", "feature-login");
        _reader.SetLocations(main,
            new RepositoryWorktreeLocation("main-id", main, "main", false),
            new RepositoryWorktreeLocation("managed-id", managed, "feature/login", false),
            new RepositoryWorktreeLocation("outside-id", s_outsidePath, "fix", true));
        _reader.SetComparison(main, "main", truncated: true);
        _reader.SetStatistics(main, new RepositoryWorktreeStatistics(new RepositoryWorktreeLocation("managed-id", managed, "feature/login", false),
            ChangedFiles: 3, Uncommitted: 1));

        // Act
        RepositoryOverviewWorktrees actual = await _overview.WorktreesAsync(_workspaceId, repository.Id, CancellationToken.None);

        // Assert
        await Assert.That(actual.BaseRef).IsEqualTo("main");
        await Assert.That(actual.Truncated).IsTrue();
        await Assert.That(string.Join(",", actual.Worktrees.Select(row => row.Id + ":" + row.Placement)))
            .IsEqualTo("main-id:Main,managed-id:Managed,outside-id:Outside");
        await Assert.That(actual.Worktrees[1]).IsEqualTo(new OverviewWorktree("managed-id", "feature/login", WorktreePlacement.Managed, false,
            ChangedFiles: 3, Uncommitted: 1));
        await Assert.That(actual.Worktrees[2].Missing).IsTrue();
    }

    [Test]
    public async Task WorktreesAsync_ExternalCheckout_ReadsGitAtItsPath()
    {
        // Arrange
        GitRepository repository = CloneOnly();
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _reader.SetLocations(s_externalPath, new RepositoryWorktreeLocation("main-id", s_externalPath, "main", false));

        // Act
        RepositoryOverviewWorktrees actual = await _overview.WorktreesAsync(_workspaceId, repository.Id, CancellationToken.None);

        // Assert
        await Assert.That(actual.Worktrees).IsEquivalentTo(new[] { new OverviewWorktree("main-id", "main", WorktreePlacement.Main, false) });
    }

    [Test]
    public async Task WorktreesAsync_UnknownRepository_ThrowsWorkspaceSetupException()
    {
        // Arrange
        var unknown = Guid.NewGuid();

        // Act
        Func<Task> act = () => _overview.WorktreesAsync(_workspaceId, unknown, CancellationToken.None);

        // Assert
        WorkspaceSetupException error = (await Assert.That(act).ThrowsExactly<WorkspaceSetupException>())!;
        await Assert.That(error.Message).IsEqualTo("This repository is not registered in the selected workspace.");
    }

    private GitRepository CloneOnly()
    {
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.Local);
        repository.LinkRemote(s_address);
        return repository;
    }

    private GitRepository Hosted(string? shortName = null)
    {
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.GitHub, shortName);
        repository.LinkHostedRemote(s_address, _connection, "energy/pricing", new RepositoryIdentity("github", "https://github.com/energy", "42"));
        return repository;
    }
}
