using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.UnitTests;

/// <summary>
/// Proves that the checkout test doubles behave as their ports describe, so use case tests that run against them
/// can be trusted.
/// </summary>
[Property("Boundary", "Unit")]
public sealed class CheckoutTestDoublesTests
{
    private static readonly string s_folder = OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";
    private static readonly string s_externalPath = OperatingSystem.IsWindows() ? @"D:\src\app" : "/src/app";
    private static readonly Uri s_cloneUrl = new("https://github.com/acme/billing.git");
    private static readonly Guid s_operationId = Guid.NewGuid();

    private readonly WorkspaceLayout _layout = WorkspaceLayout.Create(s_folder);
    private readonly FakeCheckoutDisk _disk = new();
    private readonly FakeWorktreeReader _reader = new();

    [Test]
    public async Task DiskQueries_SeededCheckouts_FollowTheAdapterRules()
    {
        // Arrange
        string billing = _disk.AddManagedCheckout(_layout, "billing");
        _disk.AddManagedCheckout(_layout, "api");
        _disk.AddManagedCheckout(_layout, ".epic-deleted-1");
        _disk.AddCheckout(s_externalPath);
        string worktree = _layout.WorktreePath("billing", "feature");
        _disk.AddManagedWorktree(_layout, "billing", worktree);

        // Act
        string[] folders = _disk.GitFolders(_layout);

        // Assert
        await Assert.That(folders).IsEquivalentTo(["api", "billing"], CollectionOrdering.Matching);
        await Assert.That(_disk.IsCheckout(s_externalPath)).IsTrue();
        await Assert.That(_disk.IsCheckout(worktree)).IsTrue();
        await Assert.That(_disk.IsCheckout(Path.Join(s_folder, "missing"))).IsFalse();
        await Assert.That(_disk.IsManagedCheckout(_layout, billing)).IsTrue();
        await Assert.That(_disk.IsManagedCheckout(_layout, s_externalPath)).IsFalse();
        await Assert.That(_disk.IsManagedCheckout(_layout, _layout.MainCheckoutPath("missing"))).IsFalse();
        await Assert.That(_disk.IsManagedWorktree(_layout, "billing", worktree)).IsTrue();
        await Assert.That(_disk.IsManagedWorktree(_layout, "api", worktree)).IsFalse();
        await Assert.That(_disk.IsManagedWorktree(_layout, "billing", s_externalPath)).IsFalse();
    }

    [Test]
    public async Task GitFolders_FailureSet_ThrowsIt()
    {
        // Arrange
        _disk.GitFoldersFailure = new WorkspaceWorktreeException("unreadable");

        // Act and Assert
        await Assert.That(() => _disk.GitFolders(_layout)).Throws<WorkspaceWorktreeException>();
    }

    [Test]
    public async Task Quarantine_ThenRestore_PutsCheckoutAndWorktreesBack()
    {
        // Arrange
        string billing = _disk.AddManagedCheckout(_layout, "billing");
        string worktree = _layout.WorktreePath("billing", "feature");
        _disk.AddManagedWorktree(_layout, "billing", worktree);
        string other = _disk.AddManagedCheckout(_layout, "api");

        // Act
        ICheckoutQuarantine quarantine = _disk.Quarantine(_layout, "billing");
        bool goneDuring = !_disk.IsCheckout(billing) && !_disk.IsCheckout(worktree);
        quarantine.Restore();

        // Assert
        await Assert.That(goneDuring).IsTrue();
        await Assert.That(_disk.IsManagedCheckout(_layout, billing)).IsTrue();
        await Assert.That(_disk.IsCheckout(worktree)).IsTrue();
        await Assert.That(_disk.IsCheckout(other)).IsTrue();
        FakeCheckoutDisk.FakeQuarantine recorded = _disk.Quarantines.Single();
        await Assert.That(recorded.CheckoutName).IsEqualTo("billing");
        await Assert.That(recorded.Paths).IsEquivalentTo([billing, worktree]);
        await Assert.That(recorded.State).IsEqualTo(QuarantineState.Restored);
    }

    [Test]
    public async Task Quarantine_ThenRemove_DropsTheFolders()
    {
        // Arrange
        string billing = _disk.AddManagedCheckout(_layout, "billing");

        // Act
        _disk.Quarantine(_layout, "billing").Remove();

        // Assert
        await Assert.That(_disk.IsCheckout(billing)).IsFalse();
        await Assert.That(_disk.GitFolders(_layout)).IsEmpty();
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Removed);
    }

    [Test]
    public async Task QuarantineRemove_FailureSet_ThrowsIOExceptionAndStaysQuarantined()
    {
        // Arrange
        _disk.AddManagedCheckout(_layout, "billing");
        _disk.FailNextQuarantineRemove();
        ICheckoutQuarantine quarantine = _disk.Quarantine(_layout, "billing");

        // Act and Assert
        await Assert.That(quarantine.Remove).Throws<IOException>();
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Quarantined);
    }

    [Test]
    public async Task Quarantine_FailureSet_ThrowsAndMovesNothing()
    {
        // Arrange
        string billing = _disk.AddManagedCheckout(_layout, "billing");
        _disk.QuarantineFailure = new WorkspaceWorktreeException("locked");

        // Act and Assert
        await Assert.That(() => _disk.Quarantine(_layout, "billing")).Throws<WorkspaceWorktreeException>();
        await Assert.That(_disk.IsCheckout(billing)).IsTrue();
        await Assert.That(_disk.Quarantines).IsEmpty();
    }

    [Test]
    public async Task CloneAsync_NewCheckout_AppearsOnDiskAndInReader()
    {
        // Arrange
        var writer = new FakeCheckoutWriter(_disk, _reader);

        // Act
        await writer.CloneAsync(_layout, "billing", s_cloneUrl, s_operationId, CancellationToken.None);

        // Assert
        string path = _layout.MainCheckoutPath("billing");
        await Assert.That(_disk.IsManagedCheckout(_layout, path)).IsTrue();
        RepositoryWorktreeLocation[] locations = await _reader.LocationsAsync(path, CancellationToken.None);
        await Assert.That(locations.Single().Path).IsEqualTo(path);
        await Assert.That(writer.Clones.Single()).IsEqualTo(new FakeCheckoutWriter.CloneCall(s_folder, "billing", s_cloneUrl, s_operationId));
    }

    [Test]
    public async Task CloneAsync_Held_FinishesOnlyAfterRelease()
    {
        // Arrange
        var writer = new FakeCheckoutWriter(_disk, _reader);
        writer.HoldClones();

        // Act
        Task clone = writer.CloneAsync(_layout, "billing", s_cloneUrl, s_operationId, CancellationToken.None);
        await writer.CloneEntered;
        bool presentWhileHeld = _disk.IsCheckout(_layout.MainCheckoutPath("billing"));
        writer.ReleaseClones();
        await clone;

        // Assert
        await Assert.That(presentWhileHeld).IsFalse();
        await Assert.That(_disk.IsCheckout(_layout.MainCheckoutPath("billing"))).IsTrue();
    }

    [Test]
    public async Task CloneAsync_FailureSet_RecordsCallAndLeavesDiskEmpty()
    {
        // Arrange
        var writer = new FakeCheckoutWriter(_disk, _reader) { CloneFailure = new WorkspaceWorktreeException("clone failed") };

        // Act and Assert
        await Assert.That(() => writer.CloneAsync(_layout, "billing", s_cloneUrl, s_operationId, CancellationToken.None)).Throws<WorkspaceWorktreeException>();
        await Assert.That(writer.Clones.Count).IsEqualTo(1);
        await Assert.That(_disk.GitFolders(_layout)).IsEmpty();
    }

    [Test]
    public async Task AddWorktrees_BranchAndReview_AreManagedOnDiskAndListedByReader()
    {
        // Arrange
        var writer = new FakeCheckoutWriter(_disk, _reader);
        await writer.CloneAsync(_layout, "billing", s_cloneUrl, s_operationId, CancellationToken.None);
        string checkout = _layout.MainCheckoutPath("billing");
        GitObjectId commit = GitObjectId.TryParse(new string('a', 40), out GitObjectId? parsed)
            ? parsed
            : throw new InvalidOperationException("The commit ID is not valid.");
        var head = new WorkspaceReviewHead(7, "origin", s_cloneUrl, "refs/pull/7/head", commit);

        // Act
        string branch = await writer.AddBranchAsync(_layout, "billing", "feature/login", null, CancellationToken.None);
        string second = await writer.AddBranchAsync(_layout, "billing", "feature/login", "main", CancellationToken.None);
        string review = await writer.AddReviewAsync(_layout, "billing", head, CancellationToken.None);

        // Assert
        await Assert.That(branch).IsEqualTo(_layout.WorktreePath("billing", "feature-login"));
        await Assert.That(second).IsEqualTo(_layout.WorktreePath("billing", "feature-login-2"));
        await Assert.That(review).IsEqualTo(_layout.WorktreePath("billing", "pr-7"));
        await Assert.That(_disk.IsManagedWorktree(_layout, "billing", review)).IsTrue();
        await Assert.That(_disk.IsCheckout(review)).IsTrue();
        RepositoryWorktreeList list = await _reader.ListAsync(checkout, CancellationToken.None);
        await Assert.That(list.Worktrees.Select(row => row.Location.Path)).IsEquivalentTo([checkout, branch, second, review], CollectionOrdering.Matching);
        await Assert.That(list.Worktrees[3].Location.Branch).IsNull();
        await Assert.That(writer.Worktrees.Count).IsEqualTo(3);
    }

    [Test]
    public async Task RemoveAsync_DefaultResult_TakesWorktreeOffDiskAndReader()
    {
        // Arrange
        var writer = new FakeCheckoutWriter(_disk, _reader);
        await writer.CloneAsync(_layout, "billing", s_cloneUrl, s_operationId, CancellationToken.None);
        string worktree = await writer.AddBranchAsync(_layout, "billing", "feature", null, CancellationToken.None);

        // Act
        bool removed = await writer.RemoveAsync(_layout, "billing", worktree, false, CancellationToken.None);

        // Assert
        await Assert.That(removed).IsTrue();
        await Assert.That(_disk.IsCheckout(worktree)).IsFalse();
        RepositoryWorktreeLocation[] locations = await _reader.LocationsAsync(_layout.MainCheckoutPath("billing"), CancellationToken.None);
        await Assert.That(locations.Length).IsEqualTo(1);
        await Assert.That(writer.Removals.Single().DiscardChanges).IsFalse();
    }

    [Test]
    public async Task RemoveAsync_ResultFalse_KeepsWorktree()
    {
        // Arrange
        var writer = new FakeCheckoutWriter(_disk, _reader) { RemoveResult = false };
        await writer.CloneAsync(_layout, "billing", s_cloneUrl, s_operationId, CancellationToken.None);
        string worktree = await writer.AddBranchAsync(_layout, "billing", "feature", null, CancellationToken.None);

        // Act
        bool removed = await writer.RemoveAsync(_layout, "billing", worktree, true, CancellationToken.None);

        // Assert
        await Assert.That(removed).IsFalse();
        await Assert.That(_disk.IsCheckout(worktree)).IsTrue();
    }

    [Test]
    public async Task Reader_UnknownCheckout_ReturnsEmptyResultsAndCountsCalls()
    {
        // Arrange
        string unknown = Path.Join(s_folder, "repos", "unknown");

        // Act
        RepositoryWorktreeLocation[] locations = await _reader.LocationsAsync(unknown, CancellationToken.None);
        RepositoryWorktreeList list = await _reader.ListAsync(unknown, CancellationToken.None);
        string[] local = await _reader.LocalOnlyWorkAsync(unknown, CancellationToken.None);

        // Assert
        await Assert.That(locations).IsEmpty();
        await Assert.That(list.BaseRef).IsNull();
        await Assert.That(list.Worktrees).IsEmpty();
        await Assert.That(local).IsEmpty();
        await Assert.That(_reader.LocationsCalls).IsEqualTo(1);
        await Assert.That(_reader.ListCalls).IsEqualTo(1);
        await Assert.That(_reader.LocalOnlyWorkCalls).IsEqualTo(1);
    }

    [Test]
    public async Task ListAsync_SeededStatistics_AreReportedPerLocation()
    {
        // Arrange
        string checkout = _layout.MainCheckoutPath("billing");
        var main = new RepositoryWorktreeLocation("main-id", checkout, "main", false);
        _reader.SetLocations(checkout, main);
        _reader.SetComparison(checkout, "origin/main", truncated: true);
        _reader.SetStatistics(checkout, new RepositoryWorktreeStatistics(main, CommitsAhead: 2));
        _reader.SetLocalOnlyWork(checkout, "stash@{0}");

        // Act
        RepositoryWorktreeList list = await _reader.ListAsync(checkout, CancellationToken.None);
        string[] local = await _reader.LocalOnlyWorkAsync(checkout, CancellationToken.None);

        // Assert
        await Assert.That(list.BaseRef).IsEqualTo("origin/main");
        await Assert.That(list.Truncated).IsTrue();
        await Assert.That(list.Worktrees.Single().CommitsAhead).IsEqualTo(2);
        await Assert.That(local).IsEquivalentTo(["stash@{0}"]);
    }

    [Test]
    public async Task OriginReader_SeededAndUnknownPath_ReturnsOriginOrNull()
    {
        // Arrange
        var origins = new FakeOriginReader();
        origins.Set(s_externalPath, "https://github.com/acme/app.git");

        // Act
        string? known = await origins.ReadAsync(s_externalPath, CancellationToken.None);
        string? unknown = await origins.ReadAsync(Path.Join(s_folder, "none"), CancellationToken.None);

        // Assert
        await Assert.That(known).IsEqualTo("https://github.com/acme/app.git");
        await Assert.That(unknown).IsNull();
    }

    [Test]
    public async Task HostedRepositories_SeededAndUnknownInput_ResolveListOrFailAsDocumented()
    {
        // Arrange
        var hosted = new FakeHostedRepositories();
        var connection = new WorkspaceProviderConnection(Guid.NewGuid(), Guid.NewGuid(), "GitHub", new Uri("https://github.com/"));
        var failing = new WorkspaceProviderConnection(Guid.NewGuid(), connection.WorkspaceId, "GitHub", new Uri("https://example.com/"));
        var repository = new ResolvedHostedRepository(new ProviderRepositoryDto("GitHub", "acme", "42"), "acme/billing", "billing", s_cloneUrl);
        var parsed = new HostedRepositoryAddress("GitHub", connection.ServiceUrl, "acme/billing");
        hosted.AddRepository(connection.Id, repository);
        hosted.AddAddress(s_cloneUrl, parsed);
        hosted.FailList(failing.Id, WorkspaceProviderException.Unavailable("down"));

        // Act
        ResolvedHostedRepository resolved = await hosted.ResolveAsync(connection, "acme/billing", CancellationToken.None);
        ResolvedHostedRepository byId = await hosted.ResolveByIdAsync(connection, "42", CancellationToken.None);
        ResolvedHostedRepository[] listed = await hosted.ListAsync(connection, CancellationToken.None);

        // Assert
        await Assert.That(resolved).IsEqualTo(repository);
        await Assert.That(byId).IsEqualTo(repository);
        await Assert.That(listed).IsEquivalentTo([repository]);
        await Assert.That(hosted.ParseAddress(s_cloneUrl)).IsEqualTo(parsed);
        WorkspaceProviderException? notFound = await Assert.That(() => hosted.ResolveAsync(connection, "acme/other", CancellationToken.None))
            .Throws<WorkspaceProviderException>();
        await Assert.That(notFound!.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
        WorkspaceProviderException? invalid = await Assert.That(() => hosted.ParseAddress(new Uri("https://example.com/x")))
            .Throws<WorkspaceProviderException>();
        await Assert.That(invalid!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        WorkspaceProviderException? unavailable = await Assert.That(() => hosted.ListAsync(failing, CancellationToken.None))
            .Throws<WorkspaceProviderException>();
        await Assert.That(unavailable!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(hosted.ResolveCalls).IsEqualTo(3);
    }

    [Test]
    public async Task ProviderConnections_Register_ReusesMatchAddsNewOrReturnsNull()
    {
        // Arrange
        var connections = new FakeProviderConnections();
        var workspaceId = Guid.NewGuid();
        WorkspaceProviderConnection seeded = connections.Add(workspaceId, "GitHub", new Uri("https://github.com/"));

        // Act
        WorkspaceProviderConnection? again = connections.Register(workspaceId, "GitHub", new Uri("https://github.com"), CancellationToken.None);
        WorkspaceProviderConnection? added = connections.Register(workspaceId, "AzureDevOps", new Uri("https://dev.azure.com/acme/"), CancellationToken.None);
        connections.RegisterReturnsNull = true;
        WorkspaceProviderConnection? refused = connections.Register(workspaceId, "GitHub", new Uri("https://github.com/"), CancellationToken.None);

        // Assert
        await Assert.That(again).IsEqualTo(seeded);
        await Assert.That(added).IsNotNull();
        await Assert.That(refused).IsNull();
        await Assert.That(connections.Find(workspaceId, added!.Id, CancellationToken.None)).IsEqualTo(added);
        await Assert.That(connections.Find(Guid.NewGuid(), seeded.Id, CancellationToken.None)).IsNull();
        await Assert.That(connections.List(workspaceId, CancellationToken.None)).IsEquivalentTo([added, seeded], CollectionOrdering.Matching);
        await Assert.That(connections.List(Guid.NewGuid(), CancellationToken.None)).IsEmpty();
    }

    [Test]
    public async Task RemoveStagedClone_AnyOperation_RecordsTheCallAndLeavesTheDisk()
    {
        // Arrange
        string billing = _disk.AddManagedCheckout(_layout, "billing");

        // Act
        _disk.RemoveStagedClone(_layout, s_operationId);

        // Assert
        await Assert.That(_disk.StagedCloneRemovals).IsEquivalentTo([new FakeCheckoutDisk.StagedCloneRemoval(s_folder, s_operationId)]);
        await Assert.That(_disk.IsManagedCheckout(_layout, billing)).IsTrue();
    }

    [Test]
    public async Task Scheduler_StartedAndRunWork_RunsWithTheHostTokenAndSettles(CancellationToken cancellationToken)
    {
        // Arrange
        var hostId = Guid.NewGuid();
        using var scheduler = new FakeCheckoutScheduler(hostId);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool finished = false;

        // Act
        scheduler.Start(async stop =>
        {
            await release.Task.WaitAsync(stop);
            finished = true;
        });
        int result = await scheduler.RunAsync(_ => Task.FromResult(7), cancellationToken);
        Task settled = scheduler.SettleAsync();
        bool settledBeforeRelease = settled.IsCompleted;
        release.SetResult();
        await settled.WaitAsync(cancellationToken);

        // Assert
        await Assert.That(scheduler.HostId).IsEqualTo(hostId);
        using var other = new FakeCheckoutScheduler();
        await Assert.That(other.HostId).IsNotEqualTo(hostId);
        await Assert.That(result).IsEqualTo(7);
        await Assert.That(settledBeforeRelease).IsFalse();
        await Assert.That(finished).IsTrue();
        await Assert.That(scheduler.Started).IsEqualTo(1);
    }

    [Test]
    public async Task Scheduler_Stopped_CancelsRunningWorkAndRefusesNewWork(CancellationToken cancellationToken)
    {
        // Arrange
        using var scheduler = new FakeCheckoutScheduler();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool cancelled = false;
        scheduler.Start(async stop =>
        {
            entered.SetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, stop);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
        });
        await entered.Task.WaitAsync(cancellationToken);

        // Act
        await scheduler.StopAsync().WaitAsync(cancellationToken);

        // Assert
        await Assert.That(cancelled).IsTrue();
        await Assert.That(scheduler.Stopping.IsCancellationRequested).IsTrue();
        await Assert.That(() => scheduler.Start(_ => Task.CompletedTask)).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(async () => await scheduler.RunAsync(_ => Task.FromResult(1), cancellationToken))
            .ThrowsExactly<ObjectDisposedException>();
        await Assert.That(scheduler.Started).IsEqualTo(1);
    }

    [Test]
    public async Task Scheduler_Refusing_ThrowsObjectDisposedWithoutStoppingTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        using var scheduler = new FakeCheckoutScheduler();

        // Act
        scheduler.Refuse();

        // Assert
        await Assert.That(() => scheduler.Start(_ => Task.CompletedTask)).ThrowsExactly<ObjectDisposedException>();
        await Assert.That(async () => await scheduler.RunAsync(_ => Task.FromResult(1), cancellationToken))
            .ThrowsExactly<ObjectDisposedException>();
        await Assert.That(scheduler.Stopping.IsCancellationRequested).IsFalse();
        await Assert.That(scheduler.Started).IsEqualTo(0);
    }
}
