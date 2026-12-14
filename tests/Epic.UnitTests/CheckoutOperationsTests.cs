using System.Threading.Channels;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Exercises the admission, lease and settling of checkout operations against the in-memory checkout store,
/// a scheduler double and a fake clock, without starting Git.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-checkout-operation-lifetime")]
public sealed class CheckoutOperationsTests : IDisposable
{
    private const string Subject = "https://github.com/acme/billing.git";
    private const string OtherSubject = "https://github.com/acme/other.git";
    private const string GenericFailure = "The checkout operation failed. Refresh the repository list and try again.";
    private const string TakenOver = "Another Epic host took over this checkout. Refresh the repository list and try again.";
    private static readonly string s_folder = OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";
    private static readonly DateTimeOffset s_start = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _workspaceId = Guid.NewGuid();
    private readonly InMemoryWorkspaceCheckoutStore _store = new();
    private readonly FakeCheckoutDisk _disk = new();
    private readonly FakeTimeProvider _clock = new(s_start);
    private readonly FakeCheckoutScheduler _scheduler = new();
    private readonly FakeCheckoutScheduler _otherScheduler = new();
    private readonly CheckoutOperations _sut;
    private readonly CheckoutOperations _otherHost;

    /// <summary>
    /// Stores one workspace with a folder, and builds this host and a second host on the same store and clock.
    /// </summary>
    public CheckoutOperationsTests()
    {
        _store.AddWorkspace(_workspaceId, _organizationId, "lab", "Lab", s_folder);
        _sut = new CheckoutOperations(_store, _disk, _scheduler, _clock);
        _otherHost = new CheckoutOperations(_store, _disk, _otherScheduler, _clock);
    }

    /// <summary>
    /// Stops whatever work a failed test left running.
    /// </summary>
    public void Dispose()
    {
        _scheduler.Dispose();
        _otherScheduler.Dispose();
    }

    [Test]
    [Arguments(CheckoutOperationKind.Link, CheckoutOperationStatus.Linking)]
    [Arguments(CheckoutOperationKind.Clone, CheckoutOperationStatus.Cloning)]
    public async Task Start_FreeName_PublishesTheRunningStateAndRemovesTheOperationOnSuccess(CheckoutOperationKind kind,
        CheckoutOperationStatus running, CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);

        // Act
        CheckoutOperationState state = _sut.Start(_workspaceId, "billing", kind, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        CheckoutOperationState[] whileRunning = _sut.Snapshot(_workspaceId, cancellationToken);
        CheckoutOperation retained = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        gate.Release();
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);

        // Assert
        await Assert.That(state).IsEqualTo(new CheckoutOperationState("billing", running, SourceKey: kind == CheckoutOperationKind.Link ? Subject : null));
        await Assert.That(whileRunning).IsEquivalentTo([new CheckoutOperationState("billing", running, SourceKey: kind == CheckoutOperationKind.Link ? Subject : null)]);
        await Assert.That(gate.Operation!.Id).IsEqualTo(retained.Id);
        await Assert.That(retained.Kind).IsEqualTo(kind);
        await Assert.That(retained.Subject).IsEqualTo(Subject);
        await Assert.That(retained.HostId).IsEqualTo(_scheduler.HostId);
        await Assert.That(retained.Heartbeat).IsEqualTo(s_start);
        await Assert.That(_sut.Snapshot(_workspaceId, cancellationToken)).IsEmpty();
        await Assert.That(_sut.Snapshot(Guid.NewGuid(), cancellationToken)).IsEmpty();
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        await Assert.That(_disk.StagedCloneRemovals).IsEquivalentTo([new FakeCheckoutDisk.StagedCloneRemoval(s_folder, retained.Id)]);
    }

    [Test]
    public async Task Start_LostCommitAcknowledgmentAndFirstReadUnavailable_ReconcilesAndRunsOnce(CancellationToken cancellationToken)
    {
        _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.OutcomeUnknown(), InMemoryWorkspaceCheckoutStore.WriteFailure.AfterCommit);
        _store.FailNextRead(InMemoryWorkspaceCheckoutStore.ReadUnavailable());
        var gate = new Gate(_disk);

        WorkspaceStorageException? error = await Assert.That(() => _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Clone,
            Subject, gate.Work, cancellationToken)).ThrowsExactly<WorkspaceStorageException>();
        await Assert.That(error!.OutcomeUnknown).IsTrue();
        await gate.Entered.WaitAsync(cancellationToken);
        _otherHost.Start(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject,
            Fail(new InvalidOperationException("The same operation must run once.")), cancellationToken);
        gate.Release();
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task Start_NoConfirmedRenewalBeforeDeadline_CancelsWithoutAnotherHost(CancellationToken cancellationToken)
    {
        var gate = new Gate(_disk);
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.Unavailable(), InMemoryWorkspaceCheckoutStore.WriteFailure.BeforeWrite);

        _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromSeconds(1));
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);

        await Assert.That(gate.Token.IsCancellationRequested).IsTrue();
    }

    [Test]
    public async Task Start_WorkFailsWithAWorkspaceFailure_RetainsItsMessageForEveryHost(CancellationToken cancellationToken)
    {
        // Arrange
        WorkspaceStorageException storage = InMemoryWorkspaceCheckoutStore.Unavailable();

        // Act
        _sut.Start(_workspaceId, "api", CheckoutOperationKind.Link, Subject, Fail(new WorkspaceWorktreeException("The name is taken.")),
            cancellationToken);
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject, Fail(new WorkspaceSetupException("The folder is gone.")),
            cancellationToken);
        _sut.Start(_workspaceId, "docs", CheckoutOperationKind.Link, OtherSubject, Fail(storage), cancellationToken);
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
        _clock.Advance(TimeSpan.FromMinutes(5));

        // Assert
        await Assert.That(_otherHost.Snapshot(_workspaceId, cancellationToken)).IsEquivalentTo(
        [
            new CheckoutOperationState("api", CheckoutOperationStatus.Failed, "The name is taken.", Subject),
            new CheckoutOperationState("billing", CheckoutOperationStatus.Failed, "The folder is gone."),
            new CheckoutOperationState("docs", CheckoutOperationStatus.Failed, storage.Message, OtherSubject),
        ], CollectionOrdering.Matching);
        await Assert.That(_store.StoredOperations(_workspaceId).All(static operation => operation.Heartbeat == s_start)).IsTrue();
    }

    [Test]
    public async Task Start_WhenTheMutationLockStaysBusy_RetainsFailureAndAllowsAnImmediateRetry(CancellationToken cancellationToken)
    {
        var gate = new Gate(_disk);
        gate.Release();
        _disk.MutationBusy = true;

        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject, gate.Work, cancellationToken);
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);

        await Assert.That(_sut.Snapshot(_workspaceId, cancellationToken)).IsEquivalentTo(
            [new CheckoutOperationState("billing", CheckoutOperationStatus.Failed, "The checkout is busy.")]);
        CheckoutOperation failed = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(failed.Folder).IsEqualTo(s_folder);
        await Assert.That(_disk.StagedCloneRemovals).IsEmpty();
        await Assert.That(gate.Runs).IsEqualTo(0);

        _disk.MutationBusy = false;
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject, gate.Work, cancellationToken);
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);

        await Assert.That(gate.Runs).IsEqualTo(1);
        await Assert.That(gate.RemovalsAtEntry).IsEquivalentTo([new FakeCheckoutDisk.StagedCloneRemoval(s_folder, failed.Id)]);
        await Assert.That(_sut.Snapshot(_workspaceId, cancellationToken)).IsEmpty();
    }

    [Test]
    public async Task Start_WorkFailsWithAnyOtherException_RetainsTheGenericMessage(CancellationToken cancellationToken)
    {
        // Act
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject,
            Fail(new InvalidOperationException("C:\\secret\\path is locked")), cancellationToken);
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);

        // Assert
        await Assert.That(_otherHost.Snapshot(_workspaceId, cancellationToken))
            .IsEquivalentTo([new CheckoutOperationState("billing", CheckoutOperationStatus.Failed, GenericFailure, Subject)]);
    }

    [Test]
    public async Task Start_SameRequestWhileItRuns_JoinsWithoutStartingTheWorkAgain(CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);
        CheckoutOperationState first = _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        Func<CheckoutOperation, CancellationToken, Task> duplicate = (_, _) => throw new InvalidOperationException("A duplicate must not run.");

        // Act
        CheckoutOperationState again = _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, duplicate, cancellationToken);
        CheckoutOperationState fromOtherHost = _otherHost.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, duplicate,
            cancellationToken);
        int stored = _store.StoredOperations(_workspaceId).Count;
        gate.Release();
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);

        // Assert
        await Assert.That(again).IsEqualTo(first);
        await Assert.That(fromOtherHost).IsEqualTo(first);
        await Assert.That(_scheduler.Started).IsEqualTo(1);
        await Assert.That(_otherScheduler.Started).IsEqualTo(0);
        await Assert.That(gate.Runs).IsEqualTo(1);
        await Assert.That(stored).IsEqualTo(1);
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task Start_OtherSubjectOrKindOnARunningLink_IsRefusedAsIsAChange(CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        var other = new Gate(_disk);

        // Act and Assert
        await Assert.That(() => _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, OtherSubject, other.Work, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(() => _otherHost.Start(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject, other.Work, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(async () => await _sut.RunAsync(_workspaceId, "billing", other.Change, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(async () => await _otherHost.RunAsync(_workspaceId, "billing", other.Change, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        CheckoutOperation held = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(held.Id).IsEqualTo(gate.Operation!.Id);
        await Assert.That(other.Runs).IsEqualTo(0);
        gate.Release();
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
    }

    [Test]
    public async Task RunAsync_NameARunningChangeHolds_RefusesAStartAndASecondChange(CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);
        Task<bool> change = _sut.RunAsync(_workspaceId, "billing", gate.Change, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        var other = new Gate(_disk);

        // Act and Assert
        await Assert.That(() => _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, other.Work, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(async () => await _sut.RunAsync(_workspaceId, "billing", other.Change, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(async () => await _otherHost.RunAsync(_workspaceId, "billing", other.Change, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(_sut.Snapshot(_workspaceId, cancellationToken)).IsEmpty();
        await Assert.That(other.Runs).IsEqualTo(0);
        gate.Release();
        await Assert.That(await change.WaitAsync(cancellationToken)).IsTrue();
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task Start_NameInAnotherLetterCase_IsTheSameName(CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);
        CheckoutOperationState first = _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        var other = new Gate(_disk);

        // Act
        CheckoutOperationState joined = _otherHost.Start(_workspaceId, "BILLING", CheckoutOperationKind.Link, Subject, other.Work,
            cancellationToken);

        // Assert
        await Assert.That(joined).IsEqualTo(first);
        await Assert.That(() => _sut.Start(_workspaceId, "Billing", CheckoutOperationKind.Link, OtherSubject, other.Work, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(async () => await _sut.RunAsync(_workspaceId, "BILLING", other.Change, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(other.Runs).IsEqualTo(0);
        gate.Release();
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
    }

    [Test]
    public async Task RunAsync_FailedName_TakesTheNameAndClearsTheFailure(CancellationToken cancellationToken)
    {
        // Arrange
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, Fail(new WorkspaceWorktreeException("failed")),
            cancellationToken);
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
        CheckoutOperationState[] before = _sut.Snapshot(_workspaceId, cancellationToken);
        FakeCheckoutDisk.StagedCloneRemoval[] cleaned = _disk.StagedCloneRemovals.ToArray();

        // Act
        int result = await _otherHost.RunAsync(_workspaceId, "BILLING", _ => Task.FromResult(3), cancellationToken);

        // Assert
        await Assert.That(before.Single().State).IsEqualTo(CheckoutOperationStatus.Failed);
        await Assert.That(result).IsEqualTo(3);
        await Assert.That(_sut.Snapshot(_workspaceId, cancellationToken)).IsEmpty();
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        await Assert.That(_disk.StagedCloneRemovals).IsEquivalentTo(cleaned);
    }

    [Test]
    public async Task Start_FailedName_TakesTheNameWithoutRepeatingCompletedCleanup(CancellationToken cancellationToken)
    {
        // Arrange
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, Fail(new WorkspaceWorktreeException("failed")),
            cancellationToken);
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
        var gate = new Gate(_disk);
        FakeCheckoutDisk.StagedCloneRemoval[] cleaned = _disk.StagedCloneRemovals.ToArray();

        // Act
        CheckoutOperationState state = _otherHost.Start(_workspaceId, "billing", CheckoutOperationKind.Link, OtherSubject, gate.Work,
            cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);

        // Assert
        await Assert.That(state).IsEqualTo(new CheckoutOperationState("billing", CheckoutOperationStatus.Linking, SourceKey: OtherSubject));
        await Assert.That(_sut.Snapshot(_workspaceId, cancellationToken))
            .IsEquivalentTo([new CheckoutOperationState("billing", CheckoutOperationStatus.Linking, SourceKey: OtherSubject)]);
        CheckoutOperation held = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(held.HostId).IsEqualTo(_otherScheduler.HostId);
        await Assert.That(held.Subject).IsEqualTo(OtherSubject);
        await Assert.That(gate.RemovalsAtEntry).IsEquivalentTo(cleaned);
        gate.Release();
        await _otherScheduler.SettleAsync().WaitAsync(cancellationToken);
    }

    [Test]
    public async Task Snapshot_FailurePastItsRetention_IsLeftOutAndRemovedByTheNextAdmission(CancellationToken cancellationToken)
    {
        // Arrange
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, Fail(new WorkspaceWorktreeException("failed")),
            cancellationToken);
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
        _clock.Advance(CheckoutOperation.FailureRetention);
        CheckoutOperationState[] atRetention = _sut.Snapshot(_workspaceId, cancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(1));

        // Act
        CheckoutOperationState[] past = _sut.Snapshot(_workspaceId, cancellationToken);
        int storedBefore = _store.StoredOperations(_workspaceId).Count;
        await _sut.RunAsync(_workspaceId, "docs", _ => Task.FromResult(true), cancellationToken);

        // Assert
        await Assert.That(atRetention.Length).IsEqualTo(1);
        await Assert.That(past).IsEmpty();
        await Assert.That(storedBefore).IsEqualTo(1);
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task Snapshot_OperationOfAnotherHost_IsPublishedUntilItsLeasePasses(CancellationToken cancellationToken)
    {
        // Arrange
        _store.AddOperation(CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, Guid.NewGuid(), s_start));

        // Act
        CheckoutOperationState[] running = _sut.Snapshot(_workspaceId, cancellationToken);
        _clock.Advance(CheckoutOperation.Lease);
        CheckoutOperationState[] atLease = _sut.Snapshot(_workspaceId, cancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(1));
        CheckoutOperationState[] abandoned = _sut.Snapshot(_workspaceId, cancellationToken);

        // Assert
        await Assert.That(running).IsEquivalentTo([new CheckoutOperationState("billing", CheckoutOperationStatus.Linking, SourceKey: Subject)]);
        await Assert.That(atLease.Length).IsEqualTo(1);
        await Assert.That(abandoned).IsEmpty();
        await Assert.That(_store.StoredOperations(_workspaceId).Count).IsEqualTo(1);
    }

    [Test]
    [Arguments(CheckoutOperationKind.Link)]
    [Arguments(CheckoutOperationKind.Clone)]
    public async Task Start_AbandonedLinkOrCloneOnTheName_TakesItOverAfterRemovingItsStagedClone(CheckoutOperationKind abandonedKind,
        CancellationToken cancellationToken)
    {
        // Arrange
        var abandoned = CheckoutOperation.Begin(_workspaceId, "billing", abandonedKind, OtherSubject, Guid.NewGuid(), s_start);
        _store.AddOperation(abandoned);
        _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromSeconds(1));
        var gate = new Gate(_disk);

        // Act
        CheckoutOperationState state = _sut.Start(_workspaceId, "Billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);

        // Assert
        await Assert.That(state).IsEqualTo(new CheckoutOperationState("Billing", CheckoutOperationStatus.Linking, SourceKey: Subject));
        await Assert.That(gate.RemovalsAtEntry).IsEquivalentTo([new FakeCheckoutDisk.StagedCloneRemoval(s_folder, abandoned.Id)]);
        CheckoutOperation held = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(held.Id).IsEqualTo(gate.Operation!.Id);
        await Assert.That(held.HostId).IsEqualTo(_scheduler.HostId);
        gate.Release();
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
        await Assert.That(_disk.StagedCloneRemovals).IsEquivalentTo([new FakeCheckoutDisk.StagedCloneRemoval(s_folder, abandoned.Id),
            new FakeCheckoutDisk.StagedCloneRemoval(s_folder, held.Id)]);
    }

    [Test]
    [Arguments(0)]
    [Arguments(59)]
    [Arguments(60)]
    [Arguments(61)]
    public async Task Takeover_CleanupDoesNotConsumeTheNewLease(int seconds, CancellationToken cancellationToken)
    {
        foreach (bool background in new[] { false, true })
        {
            var abandoned = CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject, Guid.NewGuid(), _clock.GetUtcNow());
            _store.AddOperation(abandoned);
            _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromTicks(1));
            _disk.RemovingStage = id =>
            {
                if (id == abandoned.Id)
                {
                    _clock.Advance(TimeSpan.FromSeconds(seconds));
                }
            };

            var starts = new List<DateTimeOffset>();
            if (background)
            {
                _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject, (operation, _) =>
                {
                    starts.Add(operation.Heartbeat);
                    return Task.CompletedTask;
                }, cancellationToken);
                await _scheduler.SettleAsync().WaitAsync(cancellationToken);
            }
            else
            {
                await _sut.RunAsync(_workspaceId, "billing", _ =>
                {
                    starts.Add(_store.StoredOperations(_workspaceId).Single().Heartbeat);
                    return Task.FromResult(true);
                }, cancellationToken);
            }

            await Assert.That(starts).IsEquivalentTo([_clock.GetUtcNow()]);
            await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        }
    }

    [Test]
    public async Task Takeover_CompetitorAppearsDuringRemoval_KeepsTheirReservation(CancellationToken cancellationToken)
    {
        var old = CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject, Guid.NewGuid(), s_start);
        _store.AddOperation(old);
        _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromTicks(1));
        var winner = CheckoutOperation.Begin(_workspaceId, "Billing", CheckoutOperationKind.Link, OtherSubject, Guid.NewGuid(), _clock.GetUtcNow());
        _disk.RemovingStage = _ => _store.AddOperation(winner);

        await Assert.That(() => _sut.RunAsync(_workspaceId, "billing", _ => Task.FromResult(true), cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(_store.StoredOperations(_workspaceId).Single().Id).IsEqualTo(winner.Id);
        await Assert.That(_disk.StagedCloneRemovals).IsEquivalentTo([new FakeCheckoutDisk.StagedCloneRemoval(s_folder, old.Id)]);
    }

    [Test]
    public async Task Takeover_CancelledAfterRemoval_LeavesRecoveryEvidenceForRestart(CancellationToken cancellationToken)
    {
        var old = CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject, Guid.NewGuid(), s_start);
        _store.AddOperation(old);
        _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromTicks(1));
        using var request = new CancellationTokenSource();
        _disk.RemovingStage = _ => request.Cancel();

        await Assert.That(() => _sut.RunAsync(_workspaceId, "billing", _ => Task.FromResult(true), request.Token))
            .Throws<OperationCanceledException>();
        await Assert.That(_store.StoredOperations(_workspaceId).Single().Id).IsEqualTo(old.Id);
        _disk.RemovingStage = null;
        await Assert.That(await _otherHost.RunAsync(_workspaceId, "billing", _ => Task.FromResult(true), cancellationToken)).IsTrue();
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task RunAsync_AbandonedCloneOnTheName_TakesItOverAfterRemovingItsStagedClone(CancellationToken cancellationToken)
    {
        // Arrange
        var abandoned = CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Clone, Subject, Guid.NewGuid(), s_start);
        _store.AddOperation(abandoned);
        _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromSeconds(1));
        var gate = new Gate(_disk);

        // Act
        Task<bool> change = _sut.RunAsync(_workspaceId, "billing", gate.Change, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        CheckoutOperation held = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        gate.Release();
        bool result = await change.WaitAsync(cancellationToken);

        // Assert
        await Assert.That(result).IsTrue();
        await Assert.That(gate.RemovalsAtEntry).IsEquivalentTo([new FakeCheckoutDisk.StagedCloneRemoval(s_folder, abandoned.Id)]);
        await Assert.That(held.Kind).IsEqualTo(CheckoutOperationKind.Change);
        await Assert.That(held.HostId).IsEqualTo(_scheduler.HostId);
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task RunAsync_OtherName_PreservesAbandonedOperationsForRecoveryUnderTheirOwnGate(
        CancellationToken cancellationToken)
    {
        // Arrange
        var otherWorkspaceId = Guid.NewGuid();
        _store.AddWorkspace(otherWorkspaceId, _organizationId, "other", "Other", s_folder + "-other");
        var link = CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, Guid.NewGuid(), s_start);
        var change = CheckoutOperation.Begin(_workspaceId, "api", CheckoutOperationKind.Change, null, Guid.NewGuid(), s_start);
        var elsewhere = CheckoutOperation.Begin(otherWorkspaceId, "billing", CheckoutOperationKind.Link, Subject, Guid.NewGuid(), s_start);
        _store.AddOperation(link);
        _store.AddOperation(change);
        _store.AddOperation(elsewhere);
        _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromSeconds(1));
        var failed = CheckoutOperation.Begin(_workspaceId, "docs", CheckoutOperationKind.Clone, Subject, Guid.NewGuid(), _clock.GetUtcNow());
        failed.Fail("failed", _clock.GetUtcNow());
        _store.AddOperation(failed);
        var gate = new Gate(_disk);

        // Act
        Task<bool> run = _sut.RunAsync(_workspaceId, "web", gate.Change, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        Guid[] whileRunning = [.. _store.StoredOperations(_workspaceId).Select(static operation => operation.Id)];
        gate.Release();
        await run.WaitAsync(cancellationToken);

        // Assert
        await Assert.That(gate.RemovalsAtEntry).IsEmpty();
        await Assert.That(_disk.StagedCloneRemovals).IsEmpty();
        await Assert.That(whileRunning.Length).IsEqualTo(4);
        await Assert.That(_store.StoredOperations(_workspaceId).Select(operation => operation.Id)).IsEquivalentTo([link.Id, change.Id, failed.Id]);
        await Assert.That(_store.StoredOperations(otherWorkspaceId).Single().Id).IsEqualTo(elsewhere.Id);
    }

    [Test]
    public async Task Start_ExpiredCloneAfterFolderMove_CleansTheRecordedOriginalFolder(CancellationToken cancellationToken)
    {
        var original = CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Link, OtherSubject,
            Guid.NewGuid(), s_start, folder: s_folder, layoutIdentity: s_folder);
        _store.AddOperation(original);
        string nextFolder = s_folder + "-moved";
        _store.SetStoredFolder(_workspaceId, nextFolder);
        _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromSeconds(1));
        var gate = new Gate(_disk);

        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        gate.Release();
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);

        await Assert.That(gate.RemovalsAtEntry).IsEquivalentTo([new FakeCheckoutDisk.StagedCloneRemoval(s_folder, original.Id)]);
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task RunAsync_AbandonedLinkInAWorkspaceWithoutAFolder_TakesItOverWithoutRemovingAStagedClone(CancellationToken cancellationToken)
    {
        // Arrange
        _store.SetStoredFolder(_workspaceId, null);
        _store.AddOperation(CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, Guid.NewGuid(), s_start));
        _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromSeconds(1));

        // Act
        await _sut.RunAsync(_workspaceId, "billing", _ => Task.FromResult(true), cancellationToken);

        // Assert
        await Assert.That(_disk.StagedCloneRemovals).IsEmpty();
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task Start_WorkRunsForARenewInterval_RenewsTheHeartbeat(CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);

        // Act
        _clock.Advance(CheckoutOperations.RenewInterval);
        await Until(() => _store.StoredOperations(_workspaceId).Single().Heartbeat == s_start + CheckoutOperations.RenewInterval,
            cancellationToken);

        // Assert
        CheckoutOperation held = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(held.Id).IsEqualTo(gate.Operation!.Id);
        await Assert.That(held.HasFailed).IsFalse();
        await Assert.That(gate.Token.IsCancellationRequested).IsFalse();
        gate.Release();
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task Start_RenewalSucceedsThenStorageFails_CancelsAtTheRenewedDeadline(CancellationToken cancellationToken)
    {
        var clock = new RenewalClock(s_start);
        var operations = new CheckoutOperations(_store, _disk, _scheduler, clock);
        var gate = new Gate(_disk);
        _ = operations.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        await clock.WaitForRenewalTimerAsync(cancellationToken);

        clock.Advance(CheckoutOperations.RenewInterval);
        await clock.WaitForRenewalTimerAsync(cancellationToken);
        DateTimeOffset renewed = s_start + CheckoutOperations.RenewInterval;
        await Assert.That(_store.StoredOperations(_workspaceId).Single().Heartbeat).IsEqualTo(renewed);

        while (clock.GetUtcNow() < s_start + CheckoutOperation.Lease)
        {
            _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.Unavailable(), InMemoryWorkspaceCheckoutStore.WriteFailure.BeforeWrite);
            clock.Advance(CheckoutOperations.RenewInterval);
            await clock.WaitForRenewalTimerAsync(cancellationToken);
            await Assert.That(_store.StoredOperations(_workspaceId).Single().Heartbeat).IsEqualTo(renewed);
        }

        await Assert.That(gate.Token.IsCancellationRequested).IsFalse();
        _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.Unavailable(), InMemoryWorkspaceCheckoutStore.WriteFailure.BeforeWrite);
        clock.Advance(renewed + CheckoutOperation.Lease - clock.GetUtcNow() - TimeSpan.FromTicks(1));
        await Assert.That(gate.Token.IsCancellationRequested).IsFalse();

        clock.Advance(TimeSpan.FromTicks(1));
        await _scheduler.SettleAsync().WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        await Assert.That(gate.Token.IsCancellationRequested).IsTrue();
    }

    [Test]
    public async Task RunAsync_AnotherHostTookTheNameOver_CancelsTheWorkAndLeavesTheirOperation(CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);
        Task<bool> run = _sut.RunAsync(_workspaceId, "billing", gate.Change, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        var theirs = CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, Guid.NewGuid(), s_start);
        _store.AddOperation(theirs);

        // Act
        _clock.Advance(CheckoutOperations.RenewInterval);

        // Assert
        WorkspaceWorktreeException thrown = (await Assert.That(async () => await run.WaitAsync(cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(thrown.Message).IsEqualTo(TakenOver);
        await Assert.That(gate.Token.IsCancellationRequested).IsTrue();
        CheckoutOperation kept = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(kept.Id).IsEqualTo(theirs.Id);
        await Assert.That(kept.HasFailed).IsFalse();
        await Assert.That(kept.Heartbeat).IsEqualTo(s_start);
    }

    [Test]
    public async Task Start_AnotherHostTookTheNameOver_CancelsTheWorkAndLeavesTheirOperation(CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);
        var theirs = CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Link, OtherSubject, Guid.NewGuid(), s_start);
        _store.AddOperation(theirs);

        // Act
        _clock.Advance(CheckoutOperations.RenewInterval);
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);

        // Assert
        await Assert.That(gate.Token.IsCancellationRequested).IsTrue();
        CheckoutOperation kept = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(kept.Id).IsEqualTo(theirs.Id);
        await Assert.That(kept.HasFailed).IsFalse();
        await Assert.That(kept.Heartbeat).IsEqualTo(s_start);
        await Assert.That(_sut.Snapshot(_workspaceId, cancellationToken))
            .IsEquivalentTo([new CheckoutOperationState("billing", CheckoutOperationStatus.Linking, SourceKey: OtherSubject)]);
    }

    [Test]
    public async Task Start_HostStops_EndsWithoutAFailureAndRemovesTheOperation(CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);
        _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);

        // Act
        await _scheduler.StopAsync().WaitAsync(cancellationToken);

        // Assert
        await Assert.That(gate.Token.IsCancellationRequested).IsTrue();
        await Assert.That(_otherHost.Snapshot(_workspaceId, cancellationToken)).IsEmpty();
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task RunAsync_HostStops_CancelsTheChangeAndReleasesTheName(CancellationToken cancellationToken)
    {
        // Arrange
        var gate = new Gate(_disk);
        Task<bool> run = _sut.RunAsync(_workspaceId, "billing", gate.Change, cancellationToken);
        await gate.Entered.WaitAsync(cancellationToken);

        // Act
        await _scheduler.StopAsync().WaitAsync(cancellationToken);

        // Assert
        await Assert.That(async () => await run.WaitAsync(cancellationToken)).Throws<OperationCanceledException>();
        await Assert.That(gate.Token.IsCancellationRequested).IsTrue();
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        await Assert.That(await _otherHost.RunAsync(_workspaceId, "billing", _ => Task.FromResult(true), cancellationToken)).IsTrue();
    }

    [Test]
    public async Task Start_SchedulerRefusesAsADisposedHost_RetainsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        _scheduler.Refuse();
        var gate = new Gate(_disk);

        // Act and Assert
        await Assert.That(() => _sut.Start(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken))
            .ThrowsExactly<ObjectDisposedException>();
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        await Assert.That(async () => await _sut.RunAsync(_workspaceId, "billing", gate.Change, cancellationToken))
            .ThrowsExactly<ObjectDisposedException>();
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        await Assert.That(gate.Runs).IsEqualTo(0);
    }

    [Test]
    [Arguments("billing")]
    [Arguments("docs")]
    public async Task Start_SchedulerRefusesDuringTakeover_KeepsTheStagedCloneRecoverable(string checkoutName, CancellationToken cancellationToken)
    {
        // Arrange
        var abandoned = CheckoutOperation.Begin(_workspaceId, "billing", CheckoutOperationKind.Link, Subject, Guid.NewGuid(), s_start);
        _store.AddOperation(abandoned);
        _clock.Advance(CheckoutOperation.Lease + TimeSpan.FromSeconds(1));
        _scheduler.Refuse();
        var gate = new Gate(_disk);

        // Act
        await Assert.That(() => _sut.Start(_workspaceId, checkoutName, CheckoutOperationKind.Link, Subject, gate.Work, cancellationToken))
            .ThrowsExactly<ObjectDisposedException>();

        // Assert: either the staging folder is removed now, or the abandoned link stays retained for the next admission to remove it.
        bool removed = _disk.StagedCloneRemovals.Contains(new FakeCheckoutDisk.StagedCloneRemoval(s_folder, abandoned.Id));
        bool retained = _store.StoredOperations(_workspaceId).Any(operation => operation.Id == abandoned.Id);
        await Assert.That(removed || retained).IsTrue();
    }

    [Test]
    public async Task Published_MixedOperations_OrdersByCheckoutNameAndLeavesOutChangesAbandonedAndExpired()
    {
        // Arrange
        var workspaceId = Guid.NewGuid();
        var hostId = Guid.NewGuid();
        DateTimeOffset now = s_start + CheckoutOperation.FailureRetention;
        var docs = CheckoutOperation.Begin(workspaceId, "docs", CheckoutOperationKind.Link, Subject, hostId, now);
        docs.Fail("The clone failed.", now);
        var expired = CheckoutOperation.Begin(workspaceId, "expired", CheckoutOperationKind.Link, Subject, hostId, s_start);
        expired.Fail("Too old.", s_start - TimeSpan.FromSeconds(1));
        CheckoutOperation[] operations =
        [
            CheckoutOperation.Begin(workspaceId, "web", CheckoutOperationKind.Link, Subject, hostId, now),
            CheckoutOperation.Begin(workspaceId, "billing", CheckoutOperationKind.Change, null, hostId, now),
            docs,
            CheckoutOperation.Begin(workspaceId, "Api", CheckoutOperationKind.Clone, Subject, hostId, now),
            CheckoutOperation.Begin(workspaceId, "old", CheckoutOperationKind.Link, Subject, hostId, now - CheckoutOperation.Lease - TimeSpan.FromSeconds(1)),
            expired,
        ];

        // Act
        CheckoutOperationState[] actual = CheckoutOperations.Published(operations, now);

        // Assert
        await Assert.That(actual).IsEquivalentTo(
        [
            new CheckoutOperationState("Api", CheckoutOperationStatus.Cloning),
            new CheckoutOperationState("docs", CheckoutOperationStatus.Failed, "The clone failed.", Subject),
            new CheckoutOperationState("web", CheckoutOperationStatus.Linking, SourceKey: Subject),
        ], CollectionOrdering.Matching);
    }

    private static Func<CheckoutOperation, CancellationToken, Task> Fail(Exception error) => (_, _) => Task.FromException(error);

    private static async Task Until(Func<bool> condition, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), timeout.Token);
        }
    }

    /// <summary>
    /// Lets a test advance time after the preceding renewal has settled and the next tick is scheduled.
    /// </summary>
    private sealed class RenewalClock(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private readonly Channel<bool> _timers = Channel.CreateUnbounded<bool>();

        /// <inheritdoc />
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime == CheckoutOperations.RenewInterval)
            {
                _timers.Writer.TryWrite(true);
            }

            return timer;
        }

        /// <summary>
        /// Waits for the renewal delay rather than racing the timer reset after a database write.
        /// </summary>
        internal Task WaitForRenewalTimerAsync(CancellationToken token) =>
            _timers.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(5), token);
    }

    /// <summary>
    /// Holds work at its start until the test releases it, and records what the work was given.
    /// </summary>
    /// <param name="disk">The disk whose staged clone removals are captured when the work starts.</param>
    private sealed class Gate(FakeCheckoutDisk disk)
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _runs;

        /// <summary>
        /// Completes when the work has started.
        /// </summary>
        internal Task Entered => _entered.Task;

        /// <summary>
        /// How often the work started.
        /// </summary>
        internal int Runs => Volatile.Read(ref _runs);

        /// <summary>
        /// The operation a background work was given.
        /// </summary>
        internal CheckoutOperation? Operation { get; private set; }

        /// <summary>
        /// The token the work was given.
        /// </summary>
        internal CancellationToken Token { get; private set; }

        /// <summary>
        /// The staged clone removals that had happened when the work started.
        /// </summary>
        internal IReadOnlyList<FakeCheckoutDisk.StagedCloneRemoval> RemovalsAtEntry { get; private set; } = [];

        /// <summary>
        /// The work of a link or a clone.
        /// </summary>
        internal Func<CheckoutOperation, CancellationToken, Task> Work => (operation, token) =>
        {
            Operation = operation;
            return EnterAsync(token);
        };

        /// <summary>
        /// The work of a change.
        /// </summary>
        internal Func<CancellationToken, Task<bool>> Change => async token =>
        {
            await EnterAsync(token);
            return true;
        };

        /// <summary>
        /// Lets the work finish.
        /// </summary>
        internal void Release() => _release.TrySetResult();

        private async Task EnterAsync(CancellationToken token)
        {
            Interlocked.Increment(ref _runs);
            Token = token;
            RemovalsAtEntry = disk.StagedCloneRemovals;
            _entered.TrySetResult();
            await _release.Task.WaitAsync(token);
        }
    }
}
