using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Proves that deleting a repository releases the assignment only while it is as the use case saw it, never
/// loses managed checkout data without confirmation or permission, and keeps quarantined folders recoverable
/// when storage fails, against the in-memory checkout store and the checkout doubles.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-repository-checkout-tools")]
public sealed class RepositoryDeletionTests : IAsyncDisposable
{
    private const string ChangedMessage = "The repository changed. Refresh the repository list and try again.";

    // The writes of the checkout operation alone: it is retained when admitted and removed when it ends.
    private const int OperationWrites = 2;
    private static readonly string s_folder = OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";
    private static readonly string s_otherFolder = OperatingSystem.IsWindows() ? @"C:\work\other" : "/work/other";
    private static readonly string s_externalPath = OperatingSystem.IsWindows() ? @"D:\src\tools" : "/src/tools";
    private static readonly string s_outsideWorktree = OperatingSystem.IsWindows() ? @"D:\src\pricing-hotfix" : "/src/pricing-hotfix";
    private static readonly string s_detachedWorktree = OperatingSystem.IsWindows() ? @"D:\src\pricing-bisect" : "/src/pricing-bisect";

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _workspaceId = Guid.NewGuid();
    private readonly WorkspaceLayout _layout = WorkspaceLayout.Create(s_folder);
    private readonly InMemoryWorkspaceCheckoutStore _store = new();
    private readonly InterposedStore _interposed;
    private readonly FakeCheckoutDisk _disk = new();
    private readonly FakeWorktreeReader _git = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeCheckoutScheduler _scheduler = new();
    private readonly CheckoutOperations _operations;
    private readonly RepositoryDeletion _deletion;

    /// <summary>
    /// Stores one workspace with a folder and builds the use case on the doubles.
    /// </summary>
    public RepositoryDeletionTests()
    {
        _store.AddWorkspace(_workspaceId, _organizationId, "one", "One", s_folder);
        _interposed = new InterposedStore(_store);
        // The operations bypass the interposed store, so its hooks and the injected failures meet the deletion's own reads and writes.
        _operations = new CheckoutOperations(_store, _disk, _scheduler, _clock);
        _deletion = new RepositoryDeletion(_interposed, _disk, _git, _operations);
    }

    /// <summary>
    /// Ends the operation coordinator of the test.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _scheduler.StopAsync();
        _scheduler.Dispose();
    }

    [Test]
    public async Task Delete_ExternalCheckout_ReleasesWithoutTouchingDiskOrGit()
    {
        // Arrange
        GitRepository repository = NewRepository();
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddCheckout(s_externalPath);

        // Act
        RepositoryDeletionOutcome actual = await Delete(repository.Id, canRemoveCheckout: false);

        // Assert
        RepositoryDeletionResult result = actual.Result!;
        await Assert.That(result.Deleted).IsTrue();
        await Assert.That(result.LocalWork).IsEmpty();
        await Assert.That(result.OutsideWorktrees).IsEmpty();
        await Assert.That(result.CleanupError).IsNull();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(repository.Id)).IsTrue();
        await Assert.That(_disk.Exists(s_externalPath)).IsTrue();
        await Assert.That(_disk.Quarantines).IsEmpty();
        await Assert.That(_git.TotalCalls).IsEqualTo(0);
    }

    [Test]
    public async Task Delete_ManagedCheckoutMissingOnDisk_ReleasesWithoutGit()
    {
        // Arrange
        GitRepository repository = NewRepository();
        _store.AddRepository(repository, _workspaceId, "pricing");

        // Act
        RepositoryDeletionOutcome actual = await Delete(repository.Id, canRemoveCheckout: false);

        // Assert
        await Assert.That(actual.Result!.Deleted).IsTrue();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(repository.Id)).IsTrue();
        await Assert.That(_disk.Quarantines).IsEmpty();
        await Assert.That(_git.TotalCalls).IsEqualTo(0);
    }

    [Test]
    public async Task Delete_WorkspaceWithoutFolder_ReleasesWithoutGit()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        _store.SetStoredFolder(_workspaceId, null);

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId, canRemoveCheckout: false);

        // Assert
        await Assert.That(actual.Result!.Deleted).IsTrue();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_disk.Exists(_layout.MainCheckoutPath("pricing"))).IsTrue();
        await Assert.That(_disk.Quarantines).IsEmpty();
        await Assert.That(_git.TotalCalls).IsEqualTo(0);
    }

    [Test]
    public async Task Delete_LocalOnlyWorkWithoutConfirmation_ReturnsTheWorkAndChangesNothing()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        string path = _layout.MainCheckoutPath("pricing");
        _git.SetLocalOnlyWork(path, "2 uncommitted files", "1 stash");

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId);

        // Assert
        RepositoryDeletionResult result = actual.Result!;
        await Assert.That(result.Deleted).IsFalse();
        await Assert.That(result.LocalWork).IsEquivalentTo(["2 uncommitted files", "1 stash"], CollectionOrdering.Matching);
        await Assert.That(result.OutsideWorktrees).IsEmpty();
        await Assert.That(result.CleanupError).IsNull();
        await AssertNothingChanged(repositoryId, "pricing");
    }

    [Test]
    public async Task Delete_OutsideWorktreesWithoutConfirmation_ReturnsTheirNamesAndChangesNothing()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        string path = _layout.MainCheckoutPath("pricing");
        string managedWorktree = _layout.WorktreePath("pricing", "feature");
        _disk.AddManagedWorktree(_layout, "pricing", managedWorktree);
        _git.AddLocation(path, new RepositoryWorktreeLocation("w1", managedWorktree, "feature", false));
        _git.AddLocation(path, new RepositoryWorktreeLocation("w2", s_outsideWorktree, "hotfix/rounding", false));
        _git.AddLocation(path, new RepositoryWorktreeLocation("w3", s_detachedWorktree, null, false));

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId);

        // Assert
        RepositoryDeletionResult result = actual.Result!;
        await Assert.That(result.Deleted).IsFalse();
        await Assert.That(result.LocalWork).IsEmpty();
        await Assert.That(result.OutsideWorktrees)
            .IsEquivalentTo(["hotfix/rounding", Path.GetFileName(s_detachedWorktree)], CollectionOrdering.Matching);
        await AssertNothingChanged(repositoryId, "pricing");
        await Assert.That(_disk.Exists(managedWorktree)).IsTrue();
    }

    [Test]
    public async Task Delete_NothingToLose_DeletesWithoutConfirmation()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId);

        // Assert
        await Assert.That(actual.Result!.Deleted).IsTrue();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Removed);
        await Assert.That(_git.LocalOnlyWorkCalls).IsEqualTo(2);
    }

    [Test]
    public async Task Delete_Confirmed_QuarantinesReleasesAndRemoves()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        string path = _layout.MainCheckoutPath("pricing");
        string managedWorktree = _layout.WorktreePath("pricing", "feature");
        _disk.AddManagedWorktree(_layout, "pricing", managedWorktree);
        _git.AddLocation(path, new RepositoryWorktreeLocation("w1", managedWorktree, "feature", false));
        _git.SetLocalOnlyWork(path, "2 uncommitted files");

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId, discardWork: true);

        // Assert
        RepositoryDeletionResult result = actual.Result!;
        await Assert.That(result.Deleted).IsTrue();
        await Assert.That(result.LocalWork).IsEmpty();
        await Assert.That(result.OutsideWorktrees).IsEmpty();
        await Assert.That(result.CleanupError).IsNull();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(repositoryId)).IsTrue();
        FakeCheckoutDisk.FakeQuarantine quarantine = _disk.Quarantines.Single();
        await Assert.That(quarantine.State).IsEqualTo(QuarantineState.Removed);
        await Assert.That(quarantine.Paths).IsEquivalentTo([path, managedWorktree], CollectionOrdering.Matching);
        await Assert.That(_disk.Exists(path)).IsFalse();
        await Assert.That(_disk.Exists(managedWorktree)).IsFalse();
        await Assert.That(_git.LocalOnlyWorkCalls).IsEqualTo(3);
    }

    [Test]
    public async Task Delete_ConfirmedWithAnOutsideWorktree_NamesItAndLeavesItInPlace()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        string path = _layout.MainCheckoutPath("pricing");
        _disk.AddCheckout(s_outsideWorktree);
        _git.AddLocation(path, new RepositoryWorktreeLocation("w2", s_outsideWorktree, "hotfix/rounding", false));

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId, discardWork: true);

        // Assert
        RepositoryDeletionResult result = actual.Result!;
        await Assert.That(result.Deleted).IsTrue();
        await Assert.That(result.OutsideWorktrees).IsEquivalentTo(["hotfix/rounding"], CollectionOrdering.Matching);
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_disk.Quarantines.Single().Paths).IsEquivalentTo([path], CollectionOrdering.Matching);
        await Assert.That(_disk.Exists(s_outsideWorktree)).IsTrue();
    }

    [Test]
    public async Task Delete_CleanupFailsAfterTheRelease_ReportsTheReleaseWithTheCleanupMessage()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        _disk.FailNextQuarantineRemove();

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId, discardWork: true);

        // Assert
        RepositoryDeletionResult result = actual.Result!;
        await Assert.That(result.Deleted).IsTrue();
        await Assert.That(result.CleanupError).IsEqualTo("The repository was released. A moved checkout folder could not be removed.");
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Quarantined);
    }

    [Test]
    public async Task Delete_CheckoutRemovalNotPermitted_StopsBeforeGitAndKeepsEverything()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        _git.SetLocalOnlyWork(_layout.MainCheckoutPath("pricing"), "2 uncommitted files");

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId, discardWork: true, canRemoveCheckout: false);

        // Assert
        await Assert.That(actual).IsSameReferenceAs(RepositoryDeletionOutcome.CheckoutPermissionRequired);
        await Assert.That(actual.Result).IsNull();
        await AssertNothingChanged(repositoryId, "pricing");
        await Assert.That(_git.TotalCalls).IsEqualTo(0);
    }

    [Test]
    public async Task Delete_CheckoutRemovalRefusedThenPermitted_RunsTheSecondTime()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        RepositoryDeletionOutcome refused = await Delete(repositoryId, discardWork: true, canRemoveCheckout: false);

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId, discardWork: true);

        // Assert
        await Assert.That(refused.Result).IsNull();
        await Assert.That(actual.Result!.Deleted).IsTrue();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task Delete_WorkspaceOutsideTheHostLimit_ThrowsNotAvailable()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        _store.Access = WorkspaceAccess.Only(Guid.NewGuid());

        // Act and Assert
        WorkspaceSetupException? thrown = await Assert.That(() => Delete(repositoryId, discardWork: true))
            .ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(thrown!.Message).IsEqualTo("This workspace is not available on this Epic host.");
        await Assert.That(_disk.Quarantines).IsEmpty();
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
    }

    [Test]
    public async Task Delete_RepositoryNotAssignedToTheWorkspace_ThrowsNotRegistered()
    {
        // Arrange
        GitRepository retained = NewRepository();
        _store.AddRepository(retained);

        // Act and Assert
        WorkspaceSetupException? thrown = await Assert.That(() => Delete(retained.Id, discardWork: true))
            .ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(thrown!.Message).IsEqualTo("This repository is not registered in the selected workspace.");
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
    }

    [Test]
    public async Task Delete_CheckoutNameChangedBeforeTheLock_ThrowsChangedAndTouchesNothing()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        _disk.AddManagedCheckout(_layout, "billing");
        _interposed.AfterFirstRead = () => Reassign(repositoryId, "billing", CheckoutPlacement.Managed);

        // Act and Assert
        WorkspaceWorktreeException? thrown = await Assert.That(() => Delete(repositoryId, discardWork: true))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(thrown!.Message).IsEqualTo(ChangedMessage);
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repositoryId, "billing", null) });
        await Assert.That(_disk.Quarantines).IsEmpty();
        await Assert.That(_git.TotalCalls).IsEqualTo(0);
    }

    [Test]
    [Arguments("folder")]
    [Arguments("placement")]
    [Arguments("released")]
    [Arguments("limit")]
    public async Task Delete_ObservationNoLongerHoldsAtTheWrite_RestoresTheQuarantineAndThrowsChanged(string change)
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        string path = _layout.MainCheckoutPath("pricing");
        _interposed.BeforeWrite = change switch
        {
            "folder" => () => _store.SetStoredFolder(_workspaceId, s_otherFolder),
            "placement" => () => Reassign(repositoryId, "pricing", CheckoutPlacement.External(s_externalPath)),
            "released" => () => Unassign(repositoryId),
            _ => () => _store.Access = WorkspaceAccess.Only(Guid.NewGuid()),
        };

        // Act and Assert
        WorkspaceWorktreeException? thrown = await Assert.That(() => Delete(repositoryId, discardWork: true))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(thrown!.Message).IsEqualTo(ChangedMessage);
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Restored);
        await Assert.That(_disk.Exists(path)).IsTrue();
        await Assert.That(_store.HasRepository(repositoryId)).IsTrue();
    }

    [Test]
    public async Task Delete_ExternalPlacementChangedBeforeTheWrite_ThrowsChangedAndKeepsTheAssignment()
    {
        // Arrange
        GitRepository repository = NewRepository();
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _interposed.BeforeWrite = () => Reassign(repository.Id, "tools", CheckoutPlacement.External(s_outsideWorktree));
        _interposed.WritesBeforeRelease = 0;

        // Act and Assert
        WorkspaceWorktreeException? thrown = await Assert.That(() => Delete(repository.Id))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(thrown!.Message).IsEqualTo(ChangedMessage);
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repository.Id, "tools", s_outsideWorktree) });
        await Assert.That(_disk.Quarantines).IsEmpty();
    }

    [Test]
    public async Task Delete_CommitOutcomeUnknownAndTheReleaseCommitted_RemovesTheQuarantineAndReportsDeleted()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        _interposed.BeforeWrite = () =>
            _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.OutcomeUnknown(), InMemoryWorkspaceCheckoutStore.WriteFailure.AfterCommit);

        // Act
        RepositoryDeletionOutcome actual = await Delete(repositoryId, discardWork: true);

        // Assert
        await Assert.That(actual.Result!.Deleted).IsTrue();
        await Assert.That(actual.Result.CleanupError).IsNull();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Removed);
    }

    [Test]
    public async Task Delete_CommitOutcomeUnknownAndTheAssignmentRemains_RestoresTheQuarantineAndRethrows()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        WorkspaceStorageException failure = InMemoryWorkspaceCheckoutStore.OutcomeUnknown();
        _interposed.BeforeWrite = () => _store.FailNextWrite(failure, InMemoryWorkspaceCheckoutStore.WriteFailure.DiscardChanges);

        // Act and Assert
        WorkspaceStorageException? thrown = await Assert.That(() => Delete(repositoryId, discardWork: true))
            .ThrowsExactly<WorkspaceStorageException>();
        await Assert.That(thrown).IsSameReferenceAs(failure);
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Restored);
        await Assert.That(_disk.Exists(_layout.MainCheckoutPath("pricing"))).IsTrue();
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repositoryId, "pricing", null) });
    }

    [Test]
    public async Task Delete_CommitOutcomeUnknownAndTheStateCannotBeReadAgain_LeavesTheQuarantineAndPreservesUncertainty()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        WorkspaceStorageException unreadable = InMemoryWorkspaceCheckoutStore.ReadUnavailable();
        _interposed.BeforeWrite = () =>
        {
            _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.OutcomeUnknown(), InMemoryWorkspaceCheckoutStore.WriteFailure.DiscardChanges);
            _store.FailNextRead(unreadable);
        };

        // Act and Assert
        WorkspaceStorageException? thrown = await Assert.That(() => Delete(repositoryId, discardWork: true))
            .ThrowsExactly<WorkspaceStorageException>();
        await Assert.That(thrown!.OutcomeUnknown).IsTrue();
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Quarantined);
        await Assert.That(_disk.Exists(_layout.MainCheckoutPath("pricing"))).IsFalse();
    }

    [Test]
    public async Task Delete_CommitOutcomeUnknownAndTheWorkspaceIsNoLongerVisible_LeavesTheQuarantineAndRethrows()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        WorkspaceStorageException failure = InMemoryWorkspaceCheckoutStore.OutcomeUnknown();
        _interposed.BeforeWrite = () =>
        {
            _store.FailNextWrite(failure, InMemoryWorkspaceCheckoutStore.WriteFailure.AfterCommit);
            _store.Access = WorkspaceAccess.Only(Guid.NewGuid());
        };

        // Act and Assert
        WorkspaceStorageException? thrown = await Assert.That(() => Delete(repositoryId, discardWork: true))
            .ThrowsExactly<WorkspaceStorageException>();
        await Assert.That(thrown).IsSameReferenceAs(failure);
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Quarantined);
    }

    [Test]
    public async Task Delete_StorageFailsWithAKnownOutcome_RestoresTheQuarantineAndRethrows()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        WorkspaceStorageException failure = InMemoryWorkspaceCheckoutStore.Unavailable();
        _interposed.BeforeWrite = () => _store.FailNextWrite(failure, InMemoryWorkspaceCheckoutStore.WriteFailure.BeforeWrite);

        // Act and Assert
        WorkspaceStorageException? thrown = await Assert.That(() => Delete(repositoryId, discardWork: true))
            .ThrowsExactly<WorkspaceStorageException>();
        await Assert.That(thrown).IsSameReferenceAs(failure);
        await Assert.That(_disk.Quarantines.Single().State).IsEqualTo(QuarantineState.Restored);
        await Assert.That(_disk.Exists(_layout.MainCheckoutPath("pricing"))).IsTrue();
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repositoryId, "pricing", null) });
    }

    [Test]
    public async Task Delete_CancelledAfterTheGitReads_LeavesEverythingInPlace()
    {
        // Arrange
        Guid repositoryId = Managed("pricing");
        using var cancellation = new CancellationTokenSource();
        var deletion = new RepositoryDeletion(_interposed, _disk, new CancellingReader(_git, cancellation), _operations);
        var command = new DeleteRepository(_workspaceId, repositoryId, Confirmation: null, CanRemoveCheckout: true);

        // Act and Assert
        await Assert.That(() => deletion.DeleteAsync(command, cancellation.Token)).Throws<OperationCanceledException>();
        await Assert.That(_git.LocationsCalls).IsEqualTo(1);
        await AssertNothingChanged(repositoryId, "pricing");
    }

    private async Task<RepositoryDeletionOutcome> Delete(Guid repositoryId, bool discardWork = false, bool canRemoveCheckout = true)
    {
        RepositoryDeletionOutcome first = await _deletion.DeleteAsync(new(_workspaceId, repositoryId, null, canRemoveCheckout), CancellationToken.None);
        return discardWork && first.Result?.Confirmation is { } receipt
            ? await _deletion.DeleteAsync(new(_workspaceId, repositoryId, receipt, canRemoveCheckout), CancellationToken.None)
            : first;
    }

    private async Task AssertNothingChanged(Guid repositoryId, string checkoutName)
    {
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repositoryId, checkoutName, null) });
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        await Assert.That(_store.CommittedWrites).IsEqualTo(OperationWrites);
        await Assert.That(_disk.Exists(_layout.MainCheckoutPath(checkoutName))).IsTrue();
        await Assert.That(_disk.Quarantines).IsEmpty();
    }

    private GitRepository NewRepository() => new(Guid.NewGuid(), _organizationId, RepositoryOrigin.Local);

    /// <summary>
    /// Stores a managed assignment, places its clone on the disk and registers it with Git as the main checkout.
    /// </summary>
    private Guid Managed(string checkoutName)
    {
        GitRepository repository = NewRepository();
        _store.AddRepository(repository, _workspaceId, checkoutName);
        string path = _disk.AddManagedCheckout(_layout, checkoutName);
        _git.AddLocation(path, new RepositoryWorktreeLocation("main", path, "main", false));
        return repository.Id;
    }

    /// <summary>
    /// Replaces the stored assignment of a repository, as another host does between two steps of the use case.
    /// </summary>
    private void Reassign(Guid repositoryId, string checkoutName, CheckoutPlacement placement) => _ = _store.Write(writer =>
    {
        WorkspaceCheckouts now = writer.Find(_workspaceId)!;
        GitRepository repository = now.Find(repositoryId)!;
        WorkspaceRepository held = repository.Assignment!;
        now.Workspace.UnassignRepository(repository);
        writer.RemoveAssignment(held);
        now.Workspace.AssignRepository(repository, checkoutName, placement);
        writer.AddAssignment(repository);
        return true;
    }, CancellationToken.None);

    /// <summary>
    /// Releases the stored assignment of a repository, as another host does between two steps of the use case.
    /// </summary>
    private void Unassign(Guid repositoryId) => _ = _store.Write(writer =>
    {
        WorkspaceCheckouts now = writer.Find(_workspaceId)!;
        GitRepository repository = now.Find(repositoryId)!;
        WorkspaceRepository held = repository.Assignment!;
        now.Workspace.UnassignRepository(repository);
        writer.RemoveAssignment(held);
        return true;
    }, CancellationToken.None);

    /// <summary>
    /// Passes every operation to the in-memory store and lets a test change stored state between two steps of the use case.
    /// </summary>
    private sealed class InterposedStore(InMemoryWorkspaceCheckoutStore inner) : IWorkspaceCheckoutStore
    {
        private int _reads;
        private int _writes;
        internal int WritesBeforeRelease { get; set; } = 1;

        /// <summary>
        /// Runs once after the first read returned: after the read that names the lock, before the read under the lock.
        /// </summary>
        internal Action? AfterFirstRead { get; set; }

        /// <summary>
        /// Runs once before the first write: after the use case observed the assignment and looked at the disk.
        /// </summary>
        internal Action? BeforeWrite { get; set; }

        /// <inheritdoc />
        public T Read<T>(Func<IWorkspaceCheckoutReader, T> read, CancellationToken cancellationToken)
        {
            T result = inner.Read(read, cancellationToken);
            if (++_reads == 1)
            {
                AfterFirstRead?.Invoke();
            }

            return result;
        }

        /// <inheritdoc />
        public T Write<T>(Func<IWorkspaceCheckoutWriter, T> write, CancellationToken cancellationToken)
        {
            if (BeforeWrite is { } change && _writes++ >= WritesBeforeRelease)
            {
                BeforeWrite = null;
                change();
            }

            return inner.Write(write, cancellationToken);
        }
    }

    /// <summary>
    /// Reads worktree locations from the inner reader and cancels the caller once they are read.
    /// </summary>
    private sealed class CancellingReader(IRepositoryWorktreeReader inner, CancellationTokenSource cancellation) : IRepositoryWorktreeReader
    {
        /// <inheritdoc />
        public async Task<RepositoryWorktreeLocation[]> LocationsAsync(string checkout, CancellationToken cancellationToken)
        {
            RepositoryWorktreeLocation[] locations = await inner.LocationsAsync(checkout, cancellationToken);
            await cancellation.CancelAsync();
            return locations;
        }

        /// <inheritdoc />
        public Task<RepositoryWorktreeList> ListAsync(string checkout, CancellationToken cancellationToken,
            Func<RepositoryWorktreeLocation, bool>? inspect = null) =>
            inner.ListAsync(checkout, cancellationToken);

        public Task<CheckoutDeletionInspection> InspectDeletionAsync(string checkout, IReadOnlyList<RepositoryWorktreeLocation> targets,
            bool removingRepository, CancellationToken cancellationToken) => inner.InspectDeletionAsync(checkout, targets, removingRepository, cancellationToken);
    }
}
