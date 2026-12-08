using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Proves that a sync tracks the clones it finds in the workspace folder under the origin each was made
/// from, leaves tracked checkouts alone and reports each folder it cannot track on its own, against the
/// in-memory checkout store and the checkout doubles.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-checkout-store")]
public sealed class RepositorySyncTests : IAsyncDisposable
{
    private const string Origin = "https://github.com/energy/pricing.git";
    private static readonly string s_folder = OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";
    private static readonly string s_externalPath = OperatingSystem.IsWindows() ? @"D:\src\tools" : "/src/tools";
    private static readonly string s_localOrigin = OperatingSystem.IsWindows() ? "file:///C:/src/pricing.git" : "file:///src/pricing.git";

    private readonly Guid _workspaceId = Guid.NewGuid();
    private readonly WorkspaceLayout _layout = WorkspaceLayout.Create(s_folder);
    private readonly InMemoryWorkspaceCheckoutStore _store = new();
    private readonly FakeCheckoutDisk _disk = new();
    private readonly FakeOriginReader _origins = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeCheckoutScheduler _scheduler = new();
    private readonly CheckoutOperations _operations;
    private readonly RepositorySync _sync;

    /// <summary>
    /// Stores one workspace of the host's organization with a folder.
    /// </summary>
    public RepositorySyncTests()
    {
        _store.AddWorkspace(_workspaceId, WorkspaceCatalogScope.OrganizationId, "one", "One", s_folder);
        _operations = new CheckoutOperations(_store, _disk, _scheduler, _clock);
        _sync = new RepositorySync(_store, new RepositoryTracking(_store), _disk, _origins, _operations);
    }

    /// <summary>
    /// Stops the checkout operations the test started.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _scheduler.StopAsync();
        _scheduler.Dispose();
    }

    [Test]
    public async Task SyncAsync_UntrackedCloneWithAnHttpsOrigin_IsAssignedWithThatOrigin(CancellationToken cancellationToken)
    {
        // Arrange
        Clone("pricing", Origin);

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, cancellationToken);

        // Assert
        await Assert.That(actual.Linked).IsEquivalentTo(new[] { "pricing" });
        await Assert.That(actual.Skipped).IsEmpty();
        InMemoryWorkspaceCheckoutStore.StoredAssignment assignment = await Assert.That(_store.StoredAssignments(_workspaceId)).HasSingleItem();
        await Assert.That(assignment.CheckoutName).IsEqualTo("pricing");
        await Assert.That(assignment.StoredPath).IsNull();
        await Assert.That(_store.StoredRemotes(assignment.RepositoryId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredRemote(new Uri(Origin), null, null, null) });
        await Assert.That(_operations.Snapshot(_workspaceId, cancellationToken)).IsEmpty();
    }

    [Test]
    public async Task SyncAsync_CloneOfALocalRepository_KeepsItsFileOrigin(CancellationToken cancellationToken)
    {
        // Arrange
        Clone("pricing", s_localOrigin);

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, cancellationToken);

        // Assert
        await Assert.That(actual.Linked).IsEquivalentTo(new[] { "pricing" });
        InMemoryWorkspaceCheckoutStore.StoredAssignment assignment = await Assert.That(_store.StoredAssignments(_workspaceId)).HasSingleItem();
        await Assert.That(_store.StoredRemotes(assignment.RepositoryId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredRemote(new Uri(s_localOrigin), null, null, null) });
    }

    [Test]
    [Arguments("")]
    [Arguments("https://user:secret@github.com/energy/pricing.git")]
    [Arguments("https://github.com/energy/pricing.git?token=secret")]
    [Arguments("https://github.com/energy/pricing.git#main")]
    [Arguments("http://github.com/energy/pricing.git")]
    [Arguments("ssh://git@github.com/energy/pricing.git")]
    [Arguments("git@github.com:energy/pricing.git")]
    [Arguments("file://server/share/pricing.git")]
    public async Task SyncAsync_OriginThatIsNotRetained_AssignsTheCloneWithoutARemote(string origin)
    {
        // Arrange
        Clone("pricing", origin);

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Linked).IsEquivalentTo(new[] { "pricing" });
        InMemoryWorkspaceCheckoutStore.StoredAssignment assignment = await Assert.That(_store.StoredAssignments(_workspaceId)).HasSingleItem();
        await Assert.That(_store.StoredRemotes(assignment.RepositoryId)).IsEmpty();
    }

    [Test]
    public async Task SyncAsync_ManagedCheckoutThatIsTrackedAlready_IsLeftAloneWithoutAWrite(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository tracked = CloneOnly(Origin);
        _store.AddRepository(tracked, _workspaceId, "pricing");
        Clone("pricing", Origin);

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, cancellationToken);

        // Assert
        await Assert.That(actual.Linked).IsEmpty();
        await Assert.That(actual.Skipped).IsEmpty();
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
    }

    [Test]
    public async Task SyncAsync_FolderNamedLikeAnExternalCheckout_IsSkippedWithItsReason(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository external = CloneOnly(Origin);
        _store.AddRepository(external, _workspaceId, "tools", s_externalPath);
        Clone("tools", Origin);

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, cancellationToken);

        // Assert
        await Assert.That(actual.Linked).IsEmpty();
        await Assert.That(actual.Skipped).IsEquivalentTo(new[]
        {
            new RepositorySyncSkip("tools", "A registered checkout already uses this name, or the directory name is invalid."),
        });
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(external.Id, "tools", s_externalPath) });
    }

    [Test]
    public async Task SyncAsync_CloneOfARepositoryEpicRetainsWithoutACheckout_ReturnsUnderItsRetainedIdentity(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository retained = CloneOnly(Origin);
        _store.AddRepository(retained, ownerWorkspaceId: _workspaceId);
        Clone("pricing", Origin);

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, cancellationToken);

        // Assert
        await Assert.That(actual.Linked).IsEquivalentTo(new[] { "pricing" });
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(retained.Id, "pricing", null) });
    }

    [Test]
    public async Task SyncAsync_TwoClonesOfOneOrigin_AssignsTheFirstAndSkipsTheSecond(CancellationToken cancellationToken)
    {
        // Arrange
        Clone("alpha", Origin);
        Clone("beta", Origin);

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, cancellationToken);

        // Assert
        await Assert.That(actual.Linked).IsEquivalentTo(new[] { "alpha" });
        await Assert.That(actual.Skipped).IsEquivalentTo(new[] { new RepositorySyncSkip("beta", "This repository is already assigned.") });
        await Assert.That(_store.StoredAssignments(_workspaceId).Count).IsEqualTo(1);
    }

    [Test]
    public async Task SyncAsync_StorageRefusesOneClone_SkipsItWithTheStorageMessageAndTracksTheNext(CancellationToken cancellationToken)
    {
        // Arrange
        Clone("alpha", null);
        Clone("beta", null);
        WorkspaceStorageException failure = InMemoryWorkspaceCheckoutStore.Unavailable();
        _store.FailNextWrite(failure, InMemoryWorkspaceCheckoutStore.WriteFailure.BeforeWrite);

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, cancellationToken);

        // Assert
        await Assert.That(actual.Linked).IsEquivalentTo(new[] { "beta" });
        await Assert.That(actual.Skipped).IsEquivalentTo(new[] { new RepositorySyncSkip("alpha", failure.Message) });
    }

    [Test]
    public async Task SyncAsync_CloneWithAnOperationRunning_IsSkippedAsBusy(CancellationToken cancellationToken)
    {
        // Arrange
        Clone("pricing", Origin);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _operations.Start(_workspaceId, "pricing", CheckoutOperationKind.Clone, Guid.NewGuid().ToString("N"), (_, token) =>
        {
            entered.SetResult();
            return release.Task.WaitAsync(token);
        }, cancellationToken);
        await entered.Task.WaitAsync(cancellationToken);

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, cancellationToken);
        release.SetResult();
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);

        // Assert
        await Assert.That(actual.Linked).IsEmpty();
        await Assert.That(actual.Skipped).IsEquivalentTo(new[]
        {
            new RepositorySyncSkip("pricing", "A checkout operation is already running. Wait for it to finish and try again."),
        });
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task SyncAsync_WorkspaceWithoutAFolder_ReturnsNothingWithoutScanning(CancellationToken cancellationToken)
    {
        // Arrange
        _store.SetStoredFolder(_workspaceId, null);
        _disk.GitFoldersFailure = new InvalidOperationException("The folder must not be scanned.");

        // Act
        RepositorySyncResult actual = await _sync.SyncAsync(_workspaceId, cancellationToken);

        // Assert
        await Assert.That(actual.Linked).IsEmpty();
        await Assert.That(actual.Skipped).IsEmpty();
    }

    [Test]
    public async Task SyncAsync_WorkspaceOutsideTheHostLimit_IsUnavailable()
    {
        // Arrange
        _store.Access = WorkspaceAccess.Only([Guid.NewGuid()]);
        Clone("pricing", Origin);

        // Act
        WorkspaceSetupException? actual = await Assert.That(() => _sync.SyncAsync(_workspaceId, CancellationToken.None))
            .ThrowsExactly<WorkspaceSetupException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("This workspace is not available on this Epic host.");
    }

    [Test]
    public async Task SyncAsync_CancelledBeforeItStarts_TracksNothing()
    {
        // Arrange
        Clone("pricing", Origin);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        // Act
        await Assert.That(() => _sync.SyncAsync(_workspaceId, cancelled.Token)).Throws<OperationCanceledException>();

        // Assert
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
    }

    private void Clone(string name, string? origin)
    {
        string path = _disk.AddManagedCheckout(_layout, name);
        if (origin is not null)
        {
            _origins.Set(path, origin);
        }
    }

    private static GitRepository CloneOnly(string address)
    {
        var repository = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.Local);
        repository.LinkRemote(new Uri(address));
        return repository;
    }
}
