using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.UnitTests;

/// <summary>
/// Proves that the in-memory checkout store behaves as a database adapter of the port does, so use case
/// tests that run against it can be trusted.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-checkout-store")]
public sealed class InMemoryWorkspaceCheckoutStoreTests
{
    private static readonly Uri s_address = new("https://github.com/acme/billing.git");
    private static readonly RepositoryIdentity s_identity = new("github", "acme", "billing-id");
    private static readonly string s_folder = OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";
    private static readonly string s_otherFolder = OperatingSystem.IsWindows() ? @"C:\work\other" : "/work/other";
    private static readonly string s_externalPath = OperatingSystem.IsWindows() ? @"D:\src\app" : "/src/app";
    private static readonly Guid s_hostId = Guid.NewGuid();
    private static readonly DateTimeOffset s_now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _workspaceId = Guid.NewGuid();
    private readonly Guid _otherWorkspaceId = Guid.NewGuid();
    private readonly ProviderConnection _connection;
    private readonly InMemoryWorkspaceCheckoutStore _store = new();

    /// <summary>
    /// Stores two workspaces of one organization, the first with a folder.
    /// </summary>
    public InMemoryWorkspaceCheckoutStoreTests()
    {
        _connection = new(Guid.NewGuid(), _organizationId, RemoteProvider.GitHub, new Uri("https://api.github.com"));
        _store.AddWorkspace(_workspaceId, _organizationId, "lab", "Lab", s_folder);
        _store.AddWorkspace(_otherWorkspaceId, _organizationId, "other", "Other", s_otherFolder);
    }

    [Test]
    public async Task Find_ManagedAndExternalCheckouts_RebuildsWorkspaceAssignmentsAndRemotes()
    {
        // Arrange
        GitRepository managed = Hosted(s_address);
        GitRepository external = CloneOnly(new Uri("https://example.com/app.git"));
        _store.AddRepository(managed, _workspaceId, "billing");
        _store.AddRepository(external, _workspaceId, "app", s_externalPath);

        // Act
        WorkspaceCheckouts? actual = _store.Read(reader => reader.Find(_workspaceId), CancellationToken.None);

        // Assert
        await Assert.That(actual).IsNotNull();
        WorkspaceAggregate workspace = actual!.Workspace;
        await Assert.That(workspace.Code).IsEqualTo("lab");
        await Assert.That(workspace.Folder).IsEqualTo(s_folder);
        await Assert.That(workspace.Repositories.Count).IsEqualTo(2);
        await Assert.That(workspace.CheckoutPath(managed.Id)).IsEqualTo(Path.Join(s_folder, "repos", "billing"));
        await Assert.That(workspace.CheckoutPath(external.Id)).IsEqualTo(s_externalPath);
        GitRepository billing = actual.Find(managed.Id)!;
        await Assert.That(billing).IsNotSameReferenceAs(managed);
        await Assert.That(billing.Assignment).IsSameReferenceAs(workspace.FindAssignment(managed.Id));
        await Assert.That(billing.Remotes.Count).IsEqualTo(1);
        await Assert.That(billing.PrimaryRemote!.CloneUrl).IsEqualTo(s_address);
        await Assert.That(billing.PrimaryRemote.HostedTarget!.ConnectionId).IsEqualTo(_connection.Id);
        await Assert.That(billing.PrimaryRemote.HostedTarget.Identity).IsEqualTo(s_identity);
        await Assert.That(actual.Find(external.Id)!.Assignment!.Placement.ExternalPath).IsEqualTo(s_externalPath);
    }

    [Test]
    public async Task Find_SeveralAssignments_OrdersByCheckoutNameOrdinallyThenByRepository()
    {
        // Arrange
        GitRepository lower = Repository(new Guid("00000000-0000-0000-0000-000000000001"));
        GitRepository upper = Repository(new Guid("00000000-0000-0000-0000-000000000002"));
        GitRepository secondB = Repository(new Guid("00000000-0000-0000-0000-000000000004"));
        GitRepository firstB = Repository(new Guid("00000000-0000-0000-0000-000000000003"));
        _store.AddRepository(lower, _workspaceId, "a");
        _store.AddRepository(secondB, _workspaceId, "b");
        _store.AddRepository(upper, _workspaceId, "B");
        _store.AddRepository(firstB, _workspaceId, "b");

        // Act
        Guid[] actual = _store.Read(reader => reader.Find(_workspaceId)!.Repositories.Select(static repository => repository.Id).ToArray(),
            CancellationToken.None);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { upper.Id, lower.Id, firstB.Id, secondB.Id }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Find_UnknownOrOutsideTheLimit_ReturnsNull()
    {
        // Arrange
        _store.Access = WorkspaceAccess.Only(_otherWorkspaceId);

        // Act
        WorkspaceCheckouts? outside = _store.Read(reader => reader.Find(_workspaceId), CancellationToken.None);
        WorkspaceCheckouts? unknown = _store.Read(reader => reader.Find(Guid.NewGuid()), CancellationToken.None);
        WorkspaceCheckouts? allowed = _store.Read(reader => reader.Find(_otherWorkspaceId), CancellationToken.None);

        // Assert
        await Assert.That(outside).IsNull();
        await Assert.That(unknown).IsNull();
        await Assert.That(allowed).IsNotNull();
    }

    [Test]
    public async Task Find_StoredFolderFailsTheRule_RestoresAnUnusableFolder()
    {
        // Arrange
        _store.SetStoredFolder(_workspaceId, "relative");

        // Act
        WorkspaceAggregate workspace = _store.Read(reader => reader.Find(_workspaceId)!.Workspace, CancellationToken.None);

        // Assert
        await Assert.That(workspace.Layout).IsNull();
        await Assert.That(workspace.HasUnusableFolder).IsTrue();
        await Assert.That(_store.StoredFolder(_workspaceId)).IsEqualTo("relative");
    }

    [Test]
    public async Task FindConnection_LinkedUnlinkedOrOutsideTheLimit_ReturnsTheConnectionOnlyWhenLinkedAndAllowed()
    {
        // Arrange
        _store.LinkConnection(_workspaceId, _connection);
        _store.LinkConnection(_otherWorkspaceId, _connection);
        _store.Access = WorkspaceAccess.Only(_workspaceId);

        // Act
        ProviderConnection? linked = _store.Read(reader => reader.FindConnection(_workspaceId, _connection.Id), CancellationToken.None);
        ProviderConnection? unlinked = _store.Read(reader => reader.FindConnection(_workspaceId, Guid.NewGuid()), CancellationToken.None);
        ProviderConnection? outside = _store.Read(reader => reader.FindConnection(_otherWorkspaceId, _connection.Id), CancellationToken.None);

        // Assert
        await Assert.That(linked).IsNotNull();
        await Assert.That(linked!.Id).IsEqualTo(_connection.Id);
        await Assert.That(linked.OrganizationId).IsEqualTo(_organizationId);
        await Assert.That(linked.Provider).IsEqualTo(RemoteProvider.GitHub);
        await Assert.That(linked.ServiceUrl).IsEqualTo(_connection.ServiceUrl);
        await Assert.That(unlinked).IsNull();
        await Assert.That(outside).IsNull();
    }

    [Test]
    public async Task SharingRemote_RetainedRepositories_MatchesByConnectionOrByAddressWithinTheOrganization()
    {
        // Arrange
        GitRepository sameConnection = Hosted(new Uri("https://github.com/acme/other.git"), new("github", "acme", "other-id"), "acme/other");
        GitRepository sameAddress = CloneOnly(s_address);
        GitRepository unrelated = CloneOnly(new Uri("https://example.com/unrelated.git"));
        GitRepository otherOrganization = new(Guid.NewGuid(), Guid.NewGuid());
        otherOrganization.LinkRemote(s_address);
        _store.AddRepository(sameConnection);
        _store.AddRepository(sameAddress);
        _store.AddRepository(unrelated);
        _store.AddRepository(otherOrganization);
        GitRepository hostedCandidate = Hosted(s_address);
        GitRepository cloneOnlyCandidate = CloneOnly(s_address);
        GitRepository withoutRemote = Repository(Guid.NewGuid());

        // Act
        Guid[] byConnection = _store.Read(reader => Ids(reader.SharingRemote(hostedCandidate)), CancellationToken.None);
        Guid[] byAddress = _store.Read(reader => Ids(reader.SharingRemote(cloneOnlyCandidate)), CancellationToken.None);
        Guid[] none = _store.Read(reader => Ids(reader.SharingRemote(withoutRemote)), CancellationToken.None);

        // Assert
        await Assert.That(byConnection).IsEquivalentTo(new[] { sameConnection.Id, sameAddress.Id });
        await Assert.That(byAddress).IsEquivalentTo(new[] { sameAddress.Id });
        await Assert.That(none).IsEmpty();
    }

    [Test]
    public async Task SharingRemote_RepositoryHeldByAWorkspaceOutsideTheLimit_CarriesItsAssignment()
    {
        // Arrange
        GitRepository held = CloneOnly(s_address);
        _store.AddRepository(held, _otherWorkspaceId, "billing", s_externalPath);
        _store.Access = WorkspaceAccess.Only(_workspaceId);

        // Act
        GitRepository[] actual = _store.Read(reader => reader.SharingRemote(CloneOnly(s_address)), CancellationToken.None);

        // Assert
        await Assert.That(actual.Length).IsEqualTo(1);
        WorkspaceRepository? assignment = actual[0].Assignment;
        await Assert.That(assignment).IsNotNull();
        await Assert.That(assignment!.WorkspaceId).IsEqualTo(_otherWorkspaceId);
        await Assert.That(assignment.CheckoutName).IsEqualTo("billing");
        await Assert.That(assignment.Placement.ExternalPath).IsEqualTo(s_externalPath);
    }

    [Test]
    public async Task SharingRemote_AfterFind_HandsOutTheSameInstanceWithTheWorkspaceAssignment()
    {
        // Arrange
        GitRepository held = CloneOnly(s_address);
        _store.AddRepository(held, _workspaceId, "billing");

        // Act
        (WorkspaceCheckouts checkouts, GitRepository[] sharing) = _store.Write(
            writer => (writer.Find(_workspaceId)!, writer.SharingRemote(CloneOnly(s_address))), CancellationToken.None);

        // Assert
        GitRepository loaded = checkouts.Find(held.Id)!;
        await Assert.That(sharing.Length).IsEqualTo(1);
        await Assert.That(sharing[0]).IsSameReferenceAs(loaded);
        await Assert.That(sharing[0].Assignment).IsSameReferenceAs(checkouts.Workspace.FindAssignment(held.Id));
    }

    [Test]
    public async Task Write_LambdaThrowsAfterMutatingAndSaving_StoresNothing()
    {
        // Arrange
        GitRepository assigned = CloneOnly(s_address);
        _store.AddRepository(assigned, _workspaceId, "billing");

        // Act
        Func<int> act = () => _store.Write<int>(writer =>
        {
            WorkspaceCheckouts checkouts = writer.Find(_workspaceId)!;
            GitRepository repository = checkouts.Find(assigned.Id)!;
            WorkspaceRepository assignment = repository.Assignment!;
            checkouts.Workspace.UnassignRepository(repository);
            writer.RemoveAssignment(assignment);
            repository.LinkRemote(new Uri("https://example.com/mirror.git"));
            writer.SaveRemotes(repository);
            GitRepository fresh = checkouts.Workspace.CreateRepository("fresh");
            writer.AddAssignment(fresh);
            throw new InvalidOperationException("The use case failed.");
        }, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(_store.StoredRemotes(assigned.Id))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, null, null, null) });
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(assigned.Id, "billing", null) });
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
        WorkspaceCheckouts reloaded = _store.Read(reader => reader.Find(_workspaceId)!, CancellationToken.None);
        await Assert.That(reloaded.Find(assigned.Id)!.Remotes.Count).IsEqualTo(1);
        await Assert.That(reloaded.Workspace.FindAssignment(assigned.Id)).IsNotNull();
    }

    [Test]
    public async Task AddAssignment_NewRepository_StoresTheRepositoryItsRemotesAndTheAssignment()
    {
        // Arrange
        GitRepository candidate = Hosted(s_address);

        // Act
        _store.Write(writer =>
        {
            WorkspaceAggregate workspace = writer.Find(_workspaceId)!.Workspace;
            workspace.Link(candidate, "billing");
            writer.AddAssignment(candidate);
            return 0;
        }, CancellationToken.None);

        // Assert
        await Assert.That(_store.HasRepository(candidate.Id)).IsTrue();
        await Assert.That(_store.StoredRemotes(candidate.Id))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, _connection.Id, "acme/billing", s_identity) });
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(candidate.Id, "billing", null) });
    }

    [Test]
    public async Task AddAssignment_RetainedRepository_KeepsItsStoredRemotesAndStoresTheAssignment()
    {
        // Arrange
        GitRepository retained = CloneOnly(s_address);
        _store.AddRepository(retained);

        // Act
        _store.Write(writer =>
        {
            WorkspaceAggregate workspace = writer.Find(_workspaceId)!.Workspace;
            GitRepository repository = writer.SharingRemote(CloneOnly(s_address)).Single();
            repository.LinkRemote(new Uri("https://example.com/mirror.git"));
            workspace.AssignRepository(repository, "billing", CheckoutPlacement.External(s_externalPath));
            writer.AddAssignment(repository);
            return 0;
        }, CancellationToken.None);

        // Assert
        await Assert.That(_store.StoredRemotes(retained.Id).Count).IsEqualTo(1);
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(retained.Id, "billing", s_externalPath) });
    }

    [Test]
    public async Task AddAssignment_RepositoryWithoutAssignment_ThrowsAsACallerBug()
    {
        // Arrange
        GitRepository unassigned = CloneOnly(s_address);

        // Act
        Func<int> act = () => _store.Write(writer =>
        {
            writer.AddAssignment(unassigned);
            return 0;
        }, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(_store.HasRepository(unassigned.Id)).IsFalse();
    }

    [Test]
    public async Task SavePlacement_AdoptedCheckout_StoresTheManagedPlacement()
    {
        // Arrange
        GitRepository external = CloneOnly(s_address);
        _store.AddRepository(external, _workspaceId, "billing", s_externalPath);

        // Act
        _store.Write(writer =>
        {
            WorkspaceAggregate workspace = writer.Find(_workspaceId)!.Workspace;
            writer.SavePlacement(workspace.Adopt(external.Id));
            return 0;
        }, CancellationToken.None);

        // Assert
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(external.Id, "billing", null) });
    }

    [Test]
    public async Task RemoveAssignment_ReleasedRepository_KeepsTheRepositoryAndItsRemotes()
    {
        // Arrange
        GitRepository held = Hosted(s_address);
        _store.AddRepository(held, _workspaceId, "billing");

        // Act
        _store.Write(writer =>
        {
            WorkspaceCheckouts checkouts = writer.Find(_workspaceId)!;
            GitRepository repository = checkouts.Find(held.Id)!;
            WorkspaceRepository assignment = repository.Assignment!;
            checkouts.Workspace.UnassignRepository(repository);
            writer.RemoveAssignment(assignment);
            return 0;
        }, CancellationToken.None);

        // Assert
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(held.Id)).IsTrue();
        await Assert.That(_store.StoredRemotes(held.Id).Count).IsEqualTo(1);
    }

    [Test]
    public async Task SaveRemotes_PinnedRepository_ReplacesTheStoredRemotesInOrder()
    {
        // Arrange
        GitRepository cloneOnly = CloneOnly(s_address);
        _store.AddRepository(cloneOnly, _workspaceId, "billing");

        // Act
        _store.Write(writer =>
        {
            GitRepository repository = writer.Find(_workspaceId)!.Find(cloneOnly.Id)!;
            repository.TryPinHostedRemote(s_address, _connection, "acme/billing", s_identity);
            writer.SaveRemotes(repository);
            return 0;
        }, CancellationToken.None);

        // Assert
        await Assert.That(_store.StoredRemotes(cloneOnly.Id)).IsEquivalentTo(
            new[]
            {
                new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, null, null, null),
                new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, _connection.Id, "acme/billing", s_identity),
            },
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task Find_RemoteWithoutIdentity_SurvivesARoundTrip()
    {
        // Arrange
        var unresolved = new GitRepository(Guid.NewGuid(), _organizationId);
        unresolved.RestoreUnresolvedRemote(s_address, _connection.Id, "acme/billing");
        _store.AddRepository(unresolved, _workspaceId, "billing");

        // Act
        _store.Write(writer =>
        {
            writer.SaveRemotes(writer.Find(_workspaceId)!.Find(unresolved.Id)!);
            return 0;
        }, CancellationToken.None);
        RepositoryRemote remote = _store.Read(reader => reader.Find(_workspaceId)!.Find(unresolved.Id)!.PrimaryRemote!, CancellationToken.None);

        // Assert
        await Assert.That(remote.HostedTarget).IsNotNull();
        await Assert.That(remote.HostedTarget!.ConnectionId).IsEqualTo(_connection.Id);
        await Assert.That(remote.HostedTarget.RepositoryLocator).IsEqualTo("acme/billing");
        await Assert.That(remote.HostedTarget.Identity).IsNull();
    }

    [Test]
    public async Task Write_FailureBeforeWrite_ThrowsWithoutRunningTheUseCase()
    {
        // Arrange
        WorkspaceStorageException failure = InMemoryWorkspaceCheckoutStore.Unavailable();
        _store.FailNextWrite(failure, InMemoryWorkspaceCheckoutStore.WriteFailure.BeforeWrite);
        bool ran = false;

        // Act
        Func<int> act = () => _store.Write(writer =>
        {
            ran = true;
            return 0;
        }, CancellationToken.None);

        // Assert
        WorkspaceStorageException thrown = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(thrown).IsSameReferenceAs(failure);
        await Assert.That(ran).IsFalse();
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
        await Assert.That(_store.Write(static _ => 1, CancellationToken.None)).IsEqualTo(1);
    }

    [Test]
    public async Task Write_FailureDiscardingChanges_RunsTheUseCaseAndStoresNothing()
    {
        // Arrange
        WorkspaceStorageException failure = InMemoryWorkspaceCheckoutStore.Unavailable();
        _store.FailNextWrite(failure, InMemoryWorkspaceCheckoutStore.WriteFailure.DiscardChanges);
        bool ran = false;

        // Act
        Func<int> act = () => _store.Write(writer =>
        {
            ran = true;
            return LinkBilling(writer);
        }, CancellationToken.None);

        // Assert
        WorkspaceStorageException thrown = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(thrown).IsSameReferenceAs(failure);
        await Assert.That(ran).IsTrue();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
    }

    [Test]
    public async Task Write_FailureAfterCommit_StoresTheChangesAndThrows()
    {
        // Arrange
        WorkspaceStorageException failure = InMemoryWorkspaceCheckoutStore.OutcomeUnknown();
        _store.FailNextWrite(failure, InMemoryWorkspaceCheckoutStore.WriteFailure.AfterCommit);
        bool ran = false;

        // Act
        Func<int> act = () => _store.Write(writer =>
        {
            ran = true;
            return LinkBilling(writer);
        }, CancellationToken.None);

        // Assert
        WorkspaceStorageException thrown = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(thrown.OutcomeUnknown).IsTrue();
        await Assert.That(ran).IsTrue();
        InMemoryWorkspaceCheckoutStore.StoredAssignment stored = await Assert.That(_store.StoredAssignments(_workspaceId)).HasSingleItem();
        await Assert.That(stored.CheckoutName).IsEqualTo("billing");
        await Assert.That(_store.CommittedWrites).IsEqualTo(1);
    }

    [Test]
    public async Task Read_InjectedFailure_ThrowsOnceWithoutRunningTheUseCase()
    {
        // Arrange
        WorkspaceStorageException failure = InMemoryWorkspaceCheckoutStore.ReadUnavailable();
        _store.FailNextRead(failure);

        // Act
        Func<WorkspaceCheckouts?> act = () => _store.Read(reader => reader.Find(_workspaceId), CancellationToken.None);

        // Assert
        WorkspaceStorageException thrown = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(thrown.ReadFailure).IsTrue();
        await Assert.That(act()).IsNotNull();
    }

    [Test]
    public async Task Read_ReaderCastToWriter_RefusesToStore()
    {
        // Arrange
        GitRepository held = CloneOnly(s_address);
        _store.AddRepository(held, _workspaceId, "billing");

        // Act
        Func<int> act = () => _store.Read(reader =>
        {
            var writer = (IWorkspaceCheckoutWriter)reader;
            GitRepository repository = writer.Find(_workspaceId)!.Find(held.Id)!;
            repository.LinkRemote(new Uri("https://example.com/mirror.git"));
            writer.SaveRemotes(repository);
            return 0;
        }, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(_store.StoredRemotes(held.Id).Count).IsEqualTo(1);
    }

    [Test]
    public async Task Operations_SecondCallInOneWrite_ReturnsTheSameInstancesWithoutRemovedAndWithSaved()
    {
        // Arrange
        CheckoutOperation billing = Operation("billing");
        CheckoutOperation docs = Operation("docs");
        _store.AddOperation(billing);
        _store.AddOperation(docs);
        var added = CheckoutOperation.Begin(_workspaceId, "api", CheckoutOperationKind.Change, null, s_hostId, s_now);

        // Act
        (CheckoutOperation[] First, CheckoutOperation[] Second) actual = _store.Write(writer =>
        {
            CheckoutOperation[] first = writer.Operations(_workspaceId);
            writer.Remove(first.Single(operation => operation.Id == docs.Id));
            writer.Save(added);
            return (first, writer.Operations(_workspaceId));
        }, CancellationToken.None);

        // Assert
        await Assert.That(actual.First.Select(static operation => operation.Id))
            .IsEquivalentTo(new[] { billing.Id, docs.Id }, CollectionOrdering.Matching);
        await Assert.That(actual.Second.Length).IsEqualTo(2);
        await Assert.That(actual.Second[0]).IsSameReferenceAs(added);
        await Assert.That(actual.Second[1]).IsSameReferenceAs(actual.First[0]);
        await Assert.That(_store.StoredOperations(_workspaceId).Select(static operation => operation.Id))
            .IsEquivalentTo(new[] { added.Id, billing.Id }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Operations_Saved_RoundTripsEveryField()
    {
        // Arrange
        CheckoutOperation running = Operation("Billing");
        _store.AddOperation(running);

        // Act
        _store.Write(writer =>
        {
            CheckoutOperation held = writer.Operations(_workspaceId).Single();
            held.Fail("The clone failed.", s_now.AddMinutes(5));
            writer.Save(held);
            return 0;
        }, CancellationToken.None);
        CheckoutOperation actual = _store.Read(reader => reader.Operations(_workspaceId).Single(), CancellationToken.None);

        // Assert
        await Assert.That(actual).IsNotSameReferenceAs(running);
        await Assert.That(actual.Id).IsEqualTo(running.Id);
        await Assert.That(actual.WorkspaceId).IsEqualTo(_workspaceId);
        await Assert.That(actual.CheckoutName).IsEqualTo("Billing");
        await Assert.That(actual.Kind).IsEqualTo(CheckoutOperationKind.Link);
        await Assert.That(actual.Subject).IsEqualTo(s_address.AbsoluteUri);
        await Assert.That(actual.HostId).IsEqualTo(s_hostId);
        await Assert.That(actual.Heartbeat).IsEqualTo(s_now.AddMinutes(5));
        await Assert.That(actual.Failure).IsEqualTo("The clone failed.");
    }

    [Test]
    public async Task Operations_HandedOutInstanceChangedLater_LeavesWhatLaterOperationsReadAsItWas()
    {
        // Arrange
        _store.AddOperation(Operation("billing"));
        CheckoutOperation fromRead = _store.Read(reader => reader.Operations(_workspaceId).Single(), CancellationToken.None);
        CheckoutOperation fromWrite = _store.Write(writer =>
        {
            CheckoutOperation held = writer.Operations(_workspaceId).Single();
            held.Renew(s_now.AddSeconds(10));
            writer.Save(held);
            return held;
        }, CancellationToken.None);

        // Act
        fromRead.Fail("Changed after the read.", s_now.AddHours(1));
        fromWrite.Renew(s_now.AddHours(2));
        CheckoutOperation actual = _store.Read(reader => reader.Operations(_workspaceId).Single(), CancellationToken.None);

        // Assert
        await Assert.That(actual.HasFailed).IsFalse();
        await Assert.That(actual.Heartbeat).IsEqualTo(s_now.AddSeconds(10));
    }

    [Test]
    public async Task Write_UseCaseThrowsAfterSavingOperations_StoresNothing()
    {
        // Arrange
        CheckoutOperation retained = Operation("billing");
        _store.AddOperation(retained);

        // Act
        Func<int> act = () => _store.Write<int>(writer =>
        {
            writer.Remove(writer.Operations(_workspaceId).Single());
            writer.Save(CheckoutOperation.Begin(_workspaceId, "docs", CheckoutOperationKind.Change, null, s_hostId, s_now));
            throw new WorkspaceWorktreeException("The use case refused.");
        }, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceWorktreeException>();
        CheckoutOperation stored = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(stored.Id).IsEqualTo(retained.Id);
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
    }

    [Test]
    public async Task Write_SecondOperationForANameKey_FailsAtCommitAndStoresNothing()
    {
        // Arrange
        CheckoutOperation retained = Operation("billing");
        _store.AddOperation(retained);

        // Act
        Func<int> act = () => _store.Write(writer =>
        {
            _ = writer.Operations(_workspaceId);
            writer.Save(CheckoutOperation.Begin(_workspaceId, "BILLING", CheckoutOperationKind.Change, null, s_hostId, s_now));
            return 0;
        }, CancellationToken.None);

        // Assert
        WorkspaceStorageException thrown = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(thrown.OutcomeUnknown).IsFalse();
        CheckoutOperation stored = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(stored.Id).IsEqualTo(retained.Id);
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
    }

    [Test]
    public async Task Write_RemoveAndSaveForOneNameKey_ReplacesTheOperation()
    {
        // Arrange
        _store.AddOperation(Operation("billing"));
        _store.AddOperation(Operation("billing", _otherWorkspaceId));
        var replacement = CheckoutOperation.Begin(_workspaceId, "Billing", CheckoutOperationKind.Change, null, s_hostId, s_now);

        // Act
        _store.Write(writer =>
        {
            writer.Remove(writer.Operations(_workspaceId).Single());
            writer.Save(replacement);
            return 0;
        }, CancellationToken.None);

        // Assert
        CheckoutOperation stored = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        await Assert.That(stored.Id).IsEqualTo(replacement.Id);
        await Assert.That(_store.StoredOperations(_otherWorkspaceId).Count).IsEqualTo(1);
    }

    [Test]
    public async Task Operations_UnknownOrOutsideTheLimit_ReturnsNoneAndRefusesToSave()
    {
        // Arrange
        _store.AddOperation(Operation("billing"));
        _store.AddOperation(Operation("billing", _otherWorkspaceId));
        _store.Access = WorkspaceAccess.Only(_otherWorkspaceId);

        // Act
        CheckoutOperation[] outside = _store.Read(reader => reader.Operations(_workspaceId), CancellationToken.None);
        CheckoutOperation[] unknown = _store.Read(reader => reader.Operations(Guid.NewGuid()), CancellationToken.None);
        CheckoutOperation[] allowed = _store.Read(reader => reader.Operations(_otherWorkspaceId), CancellationToken.None);
        Func<int> save = () => _store.Write(writer =>
        {
            writer.Save(CheckoutOperation.Begin(_workspaceId, "docs", CheckoutOperationKind.Change, null, s_hostId, s_now));
            return 0;
        }, CancellationToken.None);

        // Assert
        await Assert.That(outside).IsEmpty();
        await Assert.That(unknown).IsEmpty();
        await Assert.That(allowed.Length).IsEqualTo(1);
        await Assert.That(save).ThrowsExactly<InvalidOperationException>();
        await Assert.That(_store.StoredOperations(_workspaceId).Count).IsEqualTo(1);
    }

    [Test]
    public async Task Save_OperationNotHandedOutOrInARead_Refuses()
    {
        // Arrange
        CheckoutOperation retained = Operation("billing");
        _store.AddOperation(retained);

        // Act
        Func<int> foreign = () => _store.Write(writer =>
        {
            _ = writer.Operations(_workspaceId);
            writer.Save(retained);
            return 0;
        }, CancellationToken.None);
        Func<int> unlisted = () => _store.Write(writer =>
        {
            writer.Remove(retained);
            return 0;
        }, CancellationToken.None);
        Func<int> read = () => _store.Read(reader =>
        {
            var writer = (IWorkspaceCheckoutWriter)reader;
            writer.Remove(writer.Operations(_workspaceId).Single());
            return 0;
        }, CancellationToken.None);

        // Assert
        await Assert.That(foreign).ThrowsExactly<InvalidOperationException>();
        await Assert.That(unlisted).ThrowsExactly<InvalidOperationException>();
        await Assert.That(read).ThrowsExactly<InvalidOperationException>();
        await Assert.That(_store.StoredOperations(_workspaceId).Count).IsEqualTo(1);
    }

    private CheckoutOperation Operation(string checkoutName, Guid? workspaceId = null) =>
        CheckoutOperation.Begin(workspaceId ?? _workspaceId, checkoutName, CheckoutOperationKind.Link, s_address.AbsoluteUri, s_hostId, s_now);

    private int LinkBilling(IWorkspaceCheckoutWriter writer)
    {
        GitRepository candidate = CloneOnly(s_address);
        writer.Find(_workspaceId)!.Workspace.Link(candidate, "billing");
        writer.AddAssignment(candidate);
        return 0;
    }

    private static Guid[] Ids(GitRepository[] repositories) => [.. repositories.Select(static repository => repository.Id)];

    private GitRepository Repository(Guid id) => new(id, _organizationId);

    private GitRepository CloneOnly(Uri address)
    {
        var repository = new GitRepository(Guid.NewGuid(), _organizationId);
        repository.LinkRemote(address);
        return repository;
    }

    private GitRepository Hosted(Uri address, RepositoryIdentity? identity = null, string locator = "acme/billing")
    {
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.GitHub);
        repository.LinkHostedRemote(address, _connection, locator, identity ?? s_identity);
        return repository;
    }
}
