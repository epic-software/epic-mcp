using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Proves that linking clones a verified provider repository before it is assigned, that a missing managed
/// clone is replaced under the same identity, and that an external checkout moves to a managed clone only
/// while the assignment is still what was read, against the in-memory checkout store and the checkout doubles.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-checkout-store")]
public sealed class RepositoryLinkingTests : IAsyncDisposable
{
    private const string Locator = "energy/pricing";
    private const string Changed = "The workspace changed. Refresh the repository list and try again.";
    private const string PublicationChanged = "The checkout reservation or workspace folder changed before publication.";
    private const string NoSource = "This repository has no hosted source for a managed replacement clone.";
    private const string NoClone = "No matching clone is available in the workspace repositories folder.";

    // The writes of one checkout operation alone: it is retained when admitted and removed when it ends.
    private const int OperationWrites = 2;
    private static readonly Uri s_service = new("https://github.com");
    private static readonly Uri s_address = new("https://github.com/" + Locator + ".git");
    private static readonly Uri s_otherAddress = new("https://example.com/other.git");
    private static readonly string s_folder = OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";
    private static readonly string s_otherFolder = OperatingSystem.IsWindows() ? @"C:\work\other" : "/work/other";
    private static readonly string s_externalPath = OperatingSystem.IsWindows() ? @"D:\src\tools" : "/src/tools";
    private static readonly RepositoryIdentity s_identity = new("github", "https://github.com/energy", "42");

    private readonly Guid _workspaceId = Guid.NewGuid();
    private readonly WorkspaceLayout _layout = WorkspaceLayout.Create(s_folder);
    private readonly InMemoryWorkspaceCheckoutStore _store = new();
    private readonly FakeCheckoutDisk _disk = new();
    private readonly FakeWorktreeReader _worktrees = new();
    private readonly FakeProviderConnections _connections = new();
    private readonly FakeHostedRepositories _hosted = new();
    private readonly FakeOriginReader _origins = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeCheckoutScheduler _scheduler = new();
    private readonly CheckoutOperations _operations;
    private readonly ProbedFiles _files;
    private readonly FakeCheckoutWriter _writer;
    private readonly WorkspaceProviderConnection _endpoint;
    private readonly ProviderConnection _connection;
    private readonly RepositoryLinking _linking;

    /// <summary>
    /// Stores one workspace with a folder and one GitHub connection that lists the pricing repository.
    /// </summary>
    public RepositoryLinkingTests()
    {
        _files = new ProbedFiles(_disk);
        _writer = new FakeCheckoutWriter(_disk, _worktrees);
        _operations = new CheckoutOperations(_store, _files, _scheduler, _clock);
        _store.AddWorkspace(_workspaceId, WorkspaceCatalogScope.OrganizationId, "one", "One", s_folder);
        _endpoint = _connections.Add(_workspaceId, "GitHub", s_service);
        _connection = new(_endpoint.Id, WorkspaceCatalogScope.OrganizationId, RemoteProvider.GitHub, s_service);
        _store.LinkConnection(_workspaceId, _connection);
        _hosted.AddRepository(_endpoint.Id,
            new ResolvedHostedRepository(new ProviderRepositoryDto(s_identity.Provider, s_identity.Organization, s_identity.NativeRepositoryId),
                Locator, "pricing", s_address));
        _origins.Set(_layout.MainCheckoutPath("tools"), s_address.AbsoluteUri);
        _linking = new RepositoryLinking(_store, _files, _connections, _hosted, _hosted, _operations, _writer, _origins);
    }

    /// <summary>
    /// Stops the checkout operations the test started.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        _writer.ReleaseClones();
        await _scheduler.StopAsync();
        _scheduler.Dispose();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LinkAsync_AssignmentCommitFails_AnotherHostReusesThePublishedClone(bool retryLink, CancellationToken cancellationToken)
    {
        var retained = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.GitHub);
        retained.LinkHostedRemote(new Uri("https://github.com/energy/previous-name.git"), _connection, "energy/previous-name", s_identity);
        _store.AddRepository(retained, _workspaceId, "previous-name");
        _store.Write(writer =>
        {
            WorkspaceCheckouts current = writer.Find(_workspaceId)!;
            GitRepository repository = current.Find(retained.Id)!;
            WorkspaceRepository assignment = repository.Assignment!;
            current.Workspace.UnassignRepository(repository);
            writer.RemoveAssignment(assignment);
            return true;
        }, cancellationToken);
        _writer.AfterClonePublished = () => _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.Unavailable(),
            InMemoryWorkspaceCheckoutStore.WriteFailure.BeforeWrite);

        _ = await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        CheckoutOperationState failed = await Assert.That(await SettleAsync(cancellationToken)).HasSingleItem();
        await Assert.That(failed.State).IsEqualTo(CheckoutOperationStatus.Failed);
        CheckoutLinkIntent pending = await Assert.That(_store.Read(reader => reader.Links(_workspaceId), cancellationToken)).HasSingleItem();
        await Assert.That(pending.RepositoryId).IsEqualTo(retained.Id);
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        WorkspaceWorktreeException? duplicate = await Assert.That(() => _linking.LinkAsync(Listed("second-name"), cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(duplicate!.Message).Contains("pending link");
        await Assert.That(_writer.Clones).HasSingleItem();

        using var scheduler = new FakeCheckoutScheduler();
        var operations = new CheckoutOperations(_store, _files, scheduler, _clock);
        if (retryLink)
        {
            var otherLinking = new RepositoryLinking(_store, _files, _connections, _hosted, _hosted, operations, _writer, _origins);
            _ = await otherLinking.LinkAsync(Listed("pricing"), cancellationToken);
            await scheduler.SettleAsync().WaitAsync(cancellationToken);
        }
        else
        {
            var sync = new RepositorySync(_store, _files, _origins, operations);
            RepositorySyncResult result = await sync.SyncAsync(_workspaceId, cancellationToken);
            await Assert.That(result.Skipped).IsEmpty();
            await Assert.That(result.Linked.Single()).IsEqualTo("pricing");
        }

        await Assert.That(_writer.Clones).HasSingleItem();
        await Assert.That(_store.StoredAssignments(_workspaceId).Single().RepositoryId).IsEqualTo(retained.Id);
        await Assert.That(_store.Read(reader => reader.Links(_workspaceId), cancellationToken)).IsEmpty();
    }

    [Test]
    public async Task LinkAsync_AssignmentCommitReplyIsLost_ReadsBackTheOriginalAssignment(CancellationToken cancellationToken)
    {
        _writer.AfterClonePublished = () => _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.OutcomeUnknown(),
            InMemoryWorkspaceCheckoutStore.WriteFailure.AfterCommit);

        _ = await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        await Assert.That(await SettleAsync(cancellationToken)).IsEmpty();

        await Assert.That(_store.StoredAssignments(_workspaceId).Single().CheckoutName).IsEqualTo("pricing");
        await Assert.That(_store.Read(reader => reader.Links(_workspaceId), cancellationToken)).IsEmpty();
        await Assert.That(_writer.Clones).HasSingleItem();
    }

    [Test]
    public async Task LinkAsync_ListedRepository_ClonesItAndAssignsItUnderItsProviderIdentity(CancellationToken cancellationToken)
    {
        // Arrange
        LinkRepository command = Listed("pricing", shortKey: "PRC");

        // Act
        CheckoutOperationState accepted = await _linking.LinkAsync(command, cancellationToken);
        CheckoutOperationState[] settled = await SettleAsync(cancellationToken);

        // Assert
        await Assert.That(accepted).IsEqualTo(new CheckoutOperationState("pricing", CheckoutOperationStatus.Linking, SourceKey: $"{_endpoint.Id:N}:42"));
        await Assert.That(settled).IsEmpty();
        FakeCheckoutWriter.CloneCall clone = await Assert.That(_writer.Clones).HasSingleItem();
        await Assert.That(clone).IsEqualTo(new FakeCheckoutWriter.CloneCall(_layout.Folder, "pricing", s_address, clone.OperationId));
        await Assert.That(clone.OperationId).IsNotEqualTo(Guid.Empty);
        InMemoryWorkspaceCheckoutStore.StoredAssignment assignment = await Assert.That(_store.StoredAssignments(_workspaceId)).HasSingleItem();
        await Assert.That(assignment.CheckoutName).IsEqualTo("pricing");
        await Assert.That(assignment.StoredPath).IsNull();
        await Assert.That(_store.StoredRemotes(assignment.RepositoryId)).IsEquivalentTo(new[]
        {
            new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, _endpoint.Id, Locator, s_identity),
        });
        GitRepository stored = _store.Read(reader => reader.Find(_workspaceId)!.Find(assignment.RepositoryId)!, cancellationToken);
        await Assert.That(stored.Origin).IsEqualTo(RepositoryOrigin.GitHub);
        await Assert.That(stored.ShortName).IsEqualTo("PRC");
    }

    [Test]
    public async Task LinkAsync_TypedAddress_ResolvesItThroughTheRegisteredConnection(CancellationToken cancellationToken)
    {
        // Arrange
        var typed = new Uri("https://github.com/" + Locator);
        _hosted.AddAddress(typed, new HostedRepositoryAddress("GitHub", s_service, Locator));
        var command = new LinkRepository(_workspaceId, RepositorySource.Parse(null, null, typed.AbsoluteUri), "pricing", null);

        // Act
        await _linking.LinkAsync(command, cancellationToken);
        CheckoutOperationState[] settled = await SettleAsync(cancellationToken);

        // Assert
        await Assert.That(settled).IsEmpty();
        InMemoryWorkspaceCheckoutStore.StoredAssignment assignment = await Assert.That(_store.StoredAssignments(_workspaceId)).HasSingleItem();
        await Assert.That(_store.StoredRemotes(assignment.RepositoryId)).IsEquivalentTo(new[]
        {
            new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, _endpoint.Id, Locator, s_identity),
        });
    }

    [Test]
    [Arguments("")]
    [Arguments(".hidden")]
    [Arguments("energy/pricing")]
    [Arguments("pricing.")]
    public async Task LinkAsync_NameIsNotAPortableNameWithoutALeadingPeriod_RefusesBeforeAnyRead(string name)
    {
        // Arrange
        _store.FailNextRead(InMemoryWorkspaceCheckoutStore.ReadUnavailable());

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.LinkAsync(Listed(name), CancellationToken.None))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("Choose a portable checkout name that does not start with a period.");
        await Assert.That(_hosted.ResolveCalls).IsEqualTo(0);
    }

    [Test]
    public async Task LinkAsync_WorkspaceOutsideTheHostLimit_IsUnavailable()
    {
        // Arrange
        _store.Access = WorkspaceAccess.Only([Guid.NewGuid()]);

        // Act
        WorkspaceSetupException? actual = await Assert.That(() => _linking.LinkAsync(Listed("pricing"), CancellationToken.None))
            .ThrowsExactly<WorkspaceSetupException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("This workspace is not available on this Epic host.");
        await Assert.That(_hosted.ResolveCalls).IsEqualTo(0);
    }

    [Test]
    public async Task LinkAsync_WorkspaceWithoutAFolder_AsksForAFolderFirst()
    {
        // Arrange
        _store.SetStoredFolder(_workspaceId, null);

        // Act
        WorkspaceSetupException? actual = await Assert.That(() => _linking.LinkAsync(Listed("pricing"), CancellationToken.None))
            .ThrowsExactly<WorkspaceSetupException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("Choose a workspace folder in Settings first.");
        await Assert.That(_hosted.ResolveCalls).IsEqualTo(0);
    }

    [Test]
    public async Task LinkAsync_ConnectionTheWorkspaceDoesNotUse_IsRefusedBeforeTheProviderIsAsked()
    {
        // Arrange
        var command = new LinkRepository(_workspaceId, RepositorySource.Parse(Guid.NewGuid(), Locator, null), "pricing", null);

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.LinkAsync(command, CancellationToken.None))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("This provider connection is unavailable in the selected workspace.");
        await Assert.That(_hosted.ResolveCalls).IsEqualTo(0);
    }

    [Test]
    public async Task LinkAsync_TypedAddressWhenAdmissionCannotCommit_DoesNotStartAClone()
    {
        // Arrange
        var typed = new Uri("https://github.com/" + Locator);
        _hosted.AddAddress(typed, new HostedRepositoryAddress("GitHub", s_service, Locator));
        _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.Unavailable(), InMemoryWorkspaceCheckoutStore.WriteFailure.BeforeWrite);
        var command = new LinkRepository(_workspaceId, RepositorySource.Parse(null, null, typed.AbsoluteUri), "pricing", null);

        // Act
        await Assert.That(() => _linking.LinkAsync(command, CancellationToken.None)).ThrowsExactly<WorkspaceStorageException>();

        // Assert
        await Assert.That(_writer.Clones).IsEmpty();
    }

    [Test]
    public async Task LinkAsync_RepositoryTheProviderDoesNotResolve_FailsWithoutCloning()
    {
        // Arrange
        var command = new LinkRepository(_workspaceId, RepositorySource.Parse(_endpoint.Id, "energy/unknown", null), "pricing", null);

        // Act
        WorkspaceProviderException? actual = await Assert.That(() => _linking.LinkAsync(command, CancellationToken.None))
            .ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(actual!.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
        await Assert.That(_writer.Clones).IsEmpty();
    }

    [Test]
    public async Task LinkAsync_ConnectionNoLongerRetainedForTheWorkspace_ReportsTheWorkspaceAsChanged()
    {
        // Arrange
        WorkspaceProviderConnection unretained = _connections.Add(_workspaceId, "AzureDevOps", new Uri("https://dev.azure.com/energy"));
        _hosted.AddRepository(unretained.Id,
            new ResolvedHostedRepository(new ProviderRepositoryDto("azuredevops", "https://dev.azure.com/energy", "7"), "billing", "billing",
                new Uri("https://dev.azure.com/energy/_git/billing")));
        var command = new LinkRepository(_workspaceId, RepositorySource.Parse(unretained.Id, "billing", null), "billing", null);

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.LinkAsync(command, CancellationToken.None))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo(Changed);
        await Assert.That(_writer.Clones).IsEmpty();
    }

    [Test]
    public async Task LinkAsync_NameHeldByAnotherCheckout_RefusesWithoutCloning()
    {
        // Arrange
        _store.AddRepository(CloneOnly(s_otherAddress), _workspaceId, "pricing");

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.LinkAsync(Listed("pricing"), CancellationToken.None))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("A registered checkout already uses this name.");
        await Assert.That(_writer.Clones).IsEmpty();
    }

    [Test]
    public async Task LinkAsync_RepositoryAssignedUnderAnotherName_RefusesWithoutCloning()
    {
        // Arrange
        _store.AddRepository(Hosted(), _workspaceId, "billing");

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.LinkAsync(Listed("pricing"), CancellationToken.None))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("This repository is already assigned.");
        await Assert.That(_writer.Clones).IsEmpty();
    }

    [Test]
    public async Task LinkAsync_RepositoryEpicRetainsWithoutACheckout_ReturnsUnderItsRetainedIdentity(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository retained = Hosted();
        _store.AddRepository(retained, ownerWorkspaceId: _workspaceId);

        // Act
        await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        CheckoutOperationState[] settled = await SettleAsync(cancellationToken);

        // Assert
        await Assert.That(settled).IsEmpty();
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(retained.Id, "pricing", null) });
    }

    [Test]
    public async Task LinkAsync_CloneFails_KeepsTheFailureForPollingAndAssignsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        _writer.CloneFailure = new WorkspaceWorktreeException("Git could not clone the repository.");

        // Act
        await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        CheckoutOperationState[] settled = await SettleAsync(cancellationToken);

        // Assert
        await Assert.That(settled)
            .IsEquivalentTo(new[] { new CheckoutOperationState("pricing", CheckoutOperationStatus.Failed, "Git could not clone the repository.", $"{_endpoint.Id:N}:42") });
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task LinkAsync_RepeatedWhileTheCloneRuns_ReturnsTheRunningOperationWithoutASecondClone(CancellationToken cancellationToken)
    {
        // Arrange
        _writer.HoldClones();
        CheckoutOperationState first = await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        await _writer.CloneEntered.WaitAsync(cancellationToken);

        // Act
        CheckoutOperationState repeated = await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        _writer.ReleaseClones();
        CheckoutOperationState[] settled = await SettleAsync(cancellationToken);

        // Assert
        await Assert.That(repeated).IsEqualTo(first);
        await Assert.That(settled).IsEmpty();
        await Assert.That(_writer.Clones.Count).IsEqualTo(1);
        await Assert.That(_store.StoredAssignments(_workspaceId).Count).IsEqualTo(1);
    }

    [Test]
    public async Task LinkAsync_CloneRuns_PassesTheRetainedOperationIdToTheClone(CancellationToken cancellationToken)
    {
        // Arrange
        _writer.HoldClones();

        // Act
        await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        await _writer.CloneEntered.WaitAsync(cancellationToken);
        CheckoutOperation retained = await Assert.That(_store.StoredOperations(_workspaceId)).HasSingleItem();
        _writer.ReleaseClones();
        await SettleAsync(cancellationToken);

        // Assert
        FakeCheckoutWriter.CloneCall clone = await Assert.That(_writer.Clones).HasSingleItem();
        await Assert.That(clone.OperationId).IsEqualTo(retained.Id);
        await Assert.That(retained.Kind).IsEqualTo(CheckoutOperationKind.Link);
        await Assert.That(retained.Subject).IsEqualTo($"{_connection.Id:N}:{s_identity.NativeRepositoryId}");
    }

    [Test]
    public async Task LinkAsync_SameLinkFromAnotherHost_JoinsTheRunningClone(CancellationToken cancellationToken)
    {
        // Arrange
        using var otherScheduler = new FakeCheckoutScheduler();
        var otherOperations = new CheckoutOperations(_store, _files, otherScheduler, _clock);
        var otherLinking = new RepositoryLinking(_store, _files, _connections, _hosted, _hosted, otherOperations, _writer, _origins);
        _writer.HoldClones();
        CheckoutOperationState first = await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        await _writer.CloneEntered.WaitAsync(cancellationToken);

        // Act
        CheckoutOperationState joined = await otherLinking.LinkAsync(Listed("pricing"), cancellationToken);
        _writer.ReleaseClones();
        CheckoutOperationState[] settled = await SettleAsync(cancellationToken);

        // Assert
        await Assert.That(joined).IsEqualTo(first);
        await Assert.That(otherScheduler.Started).IsEqualTo(0);
        await Assert.That(settled).IsEmpty();
        await Assert.That(_writer.Clones.Count).IsEqualTo(1);
        await Assert.That(_store.StoredAssignments(_workspaceId).Count).IsEqualTo(1);
    }

    [Test]
    public async Task LinkAsync_AnotherRepositoryUnderANameBeingLinked_IsRefusedWithoutASecondClone(CancellationToken cancellationToken)
    {
        // Arrange
        var billing = new Uri("https://github.com/energy/billing.git");
        _hosted.AddRepository(_endpoint.Id, new ResolvedHostedRepository(new ProviderRepositoryDto(s_identity.Provider, s_identity.Organization, "43"),
            "energy/billing", "billing", billing));
        _writer.HoldClones();
        await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        await _writer.CloneEntered.WaitAsync(cancellationToken);
        var other = new LinkRepository(_workspaceId, RepositorySource.Parse(_endpoint.Id, "energy/billing", null), "Pricing", null);

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.LinkAsync(other, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();
        _writer.ReleaseClones();
        CheckoutOperationState[] settled = await SettleAsync(cancellationToken);

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("A checkout operation is already running. Wait for it to finish and try again.");
        await Assert.That(settled).IsEmpty();
        FakeCheckoutWriter.CloneCall clone = await Assert.That(_writer.Clones).HasSingleItem();
        await Assert.That(clone.CloneUrl).IsEqualTo(s_address);
        InMemoryWorkspaceCheckoutStore.StoredAssignment assignment = await Assert.That(_store.StoredAssignments(_workspaceId)).HasSingleItem();
        await Assert.That(assignment.CheckoutName).IsEqualTo("pricing");
    }

    [Test]
    public async Task LinkAsync_FolderChangesWhileTheCloneRuns_FailsTheOperationAndAssignsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        _writer.HoldClones();
        await _linking.LinkAsync(Listed("pricing"), cancellationToken);
        await _writer.CloneEntered.WaitAsync(cancellationToken);

        // Act
        _store.SetStoredFolder(_workspaceId, s_otherFolder);
        _writer.ReleaseClones();
        CheckoutOperationState[] settled = await SettleAsync(cancellationToken);

        // Assert
        await Assert.That(settled).IsEquivalentTo(new[] { new CheckoutOperationState("pricing", CheckoutOperationStatus.Failed, PublicationChanged, $"{_endpoint.Id:N}:42") });
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task Parse_ConnectionWithLocator_NamesTheListedRepository()
    {
        // Arrange
        var connectionId = Guid.NewGuid();

        // Act
        var actual = RepositorySource.Parse(connectionId, Locator, " ");

        // Assert
        await Assert.That(actual.ConnectionId).IsEqualTo(connectionId);
        await Assert.That(actual.Locator).IsEqualTo(Locator);
        await Assert.That(actual.Address).IsNull();
    }

    [Test]
    public async Task Parse_AddressAlone_NamesTheAddress()
    {
        // Act
        var actual = RepositorySource.Parse(null, null, "https://github.com/energy/pricing");

        // Assert
        await Assert.That(actual.Address).IsEqualTo(new Uri("https://github.com/energy/pricing"));
        await Assert.That(actual.ConnectionId).IsNull();
        await Assert.That(actual.Locator).IsNull();
    }

    /// <summary>
    /// Reads an address that was pasted with white space around it as the address itself. The text is asserted,
    /// because two addresses are equal whatever white space surrounds them.
    /// </summary>
    [Test]
    [Arguments(" https://github.com/energy/pricing")]
    [Arguments("https://github.com/energy/pricing\r\n")]
    public async Task Parse_AddressWithWhiteSpaceAroundIt_NamesTheAddressAlone(string url)
    {
        // Act
        var actual = RepositorySource.Parse(null, null, url);

        // Assert
        await Assert.That(actual.Address?.OriginalString).IsEqualTo("https://github.com/energy/pricing");
    }

    [Test]
    [Arguments(true, Locator, "https://github.com/energy/pricing")]
    [Arguments(true, null, null)]
    [Arguments(true, " ", null)]
    [Arguments(false, Locator, null)]
    [Arguments(false, Locator, "https://github.com/energy/pricing")]
    [Arguments(false, null, null)]
    [Arguments(false, null, "energy/pricing")]
    public async Task Parse_BothWaysNeitherOrHalfOfOne_IsRefused(bool withConnection, string? locator, string? url)
    {
        // Arrange
        Guid? connectionId = withConnection ? Guid.NewGuid() : null;

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => RepositorySource.Parse(connectionId, locator, url))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("Choose one provider repository or enter its HTTPS repository URL.");
    }

    [Test]
    public async Task Clone_MissingManagedCheckoutOfAHostedRepository_StartsAReplacementUnderTheSameIdentity(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository repository = Hosted();
        _store.AddRepository(repository, _workspaceId, "pricing");

        // Act
        CheckoutOperationState accepted = _linking.Clone(_workspaceId, repository.Id, cancellationToken);
        CheckoutOperationState[] settled = await SettleAsync(cancellationToken);

        // Assert
        await Assert.That(accepted).IsEqualTo(new CheckoutOperationState("pricing", CheckoutOperationStatus.Cloning));
        await Assert.That(settled).IsEmpty();
        FakeCheckoutWriter.CloneCall clone = await Assert.That(_writer.Clones).HasSingleItem();
        await Assert.That(clone).IsEqualTo(new FakeCheckoutWriter.CloneCall(_layout.Folder, "pricing", s_address, clone.OperationId));
        await Assert.That(clone.OperationId).IsNotEqualTo(Guid.Empty);
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repository.Id, "pricing", null) });
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        await Assert.That(_store.CommittedWrites).IsEqualTo(OperationWrites + 1);
    }

    [Test]
    public async Task Clone_ExternalCheckout_HasNoManagedCloneToReplace()
    {
        // Arrange
        GitRepository repository = Hosted();
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.Clone(_workspaceId, repository.Id, CancellationToken.None))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo(NoSource);
        await Assert.That(_writer.Clones).IsEmpty();
    }

    [Test]
    public async Task Clone_RepositoryWithoutAHostedRemote_HasNoSource()
    {
        // Arrange
        GitRepository repository = CloneOnly(s_address);
        _store.AddRepository(repository, _workspaceId, "pricing");

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.Clone(_workspaceId, repository.Id, CancellationToken.None))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo(NoSource);
        await Assert.That(_writer.Clones).IsEmpty();
    }

    [Test]
    public async Task Clone_CheckoutIsOnDisk_IsRefused()
    {
        // Arrange
        GitRepository repository = Hosted();
        _store.AddRepository(repository, _workspaceId, "pricing");
        _disk.AddManagedCheckout(_layout, "pricing");

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.Clone(_workspaceId, repository.Id, CancellationToken.None))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("The repository already has a local checkout.");
        await Assert.That(_writer.Clones).IsEmpty();
    }

    [Test]
    public async Task Clone_RepositoryOfAnotherWorkspace_IsNotRegisteredHere()
    {
        // Arrange
        GitRepository repository = Hosted();
        _store.AddRepository(repository);

        // Act
        WorkspaceSetupException? actual = await Assert.That(() => _linking.Clone(_workspaceId, repository.Id, CancellationToken.None))
            .ThrowsExactly<WorkspaceSetupException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("This repository is not registered in the selected workspace.");
    }

    [Test]
    public async Task AdoptAsync_ExternalCheckoutWithACloneOfItsNameInTheFolder_BecomesManaged(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository repository = CloneOnly(s_address);
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddManagedCheckout(_layout, "tools");

        // Act
        bool actual = await _linking.AdoptAsync(_workspaceId, repository.Id, cancellationToken);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repository.Id, "tools", null) });
        await Assert.That(_operations.Snapshot(_workspaceId, cancellationToken)).IsEmpty();
    }

    [Test]
    public async Task Clone_FolderChangedDuringStaging_DoesNotPublishToThePreviousFolder(CancellationToken cancellationToken)
    {
        GitRepository repository = Hosted();
        _store.AddRepository(repository, _workspaceId, "pricing");
        _writer.HoldClones();
        _ = _linking.Clone(_workspaceId, repository.Id, cancellationToken);
        await _writer.CloneEntered.WaitAsync(cancellationToken);
        _store.SetStoredFolder(_workspaceId, s_otherFolder);
        _writer.ReleaseClones();

        CheckoutOperationState failed = await Assert.That(await SettleAsync(cancellationToken)).HasSingleItem();
        await Assert.That(failed.State).IsEqualTo(CheckoutOperationStatus.Failed);
        await Assert.That(_disk.Exists(_layout.MainCheckoutPath("pricing"))).IsFalse();
    }

    [Test]
    public async Task AdoptAsync_SameNamedCloneWithDifferentOrigin_LeavesAssignmentExternal(CancellationToken cancellationToken)
    {
        GitRepository repository = CloneOnly(s_address);
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddManagedCheckout(_layout, "tools");
        _origins.Set(_layout.MainCheckoutPath("tools"), s_otherAddress.AbsoluteUri);

        await Assert.That(() => _linking.AdoptAsync(_workspaceId, repository.Id, cancellationToken)).ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(_store.StoredAssignments(_workspaceId).Single().StoredPath).IsEqualTo(s_externalPath);
    }

    [Test]
    public async Task AdoptAsync_NoCloneOfThatNameInTheFolder_KeepsTheExternalCheckout(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository repository = CloneOnly(s_address);
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddCheckout(s_externalPath);

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.AdoptAsync(_workspaceId, repository.Id, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo(NoClone);
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repository.Id, "tools", s_externalPath) });
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        await Assert.That(_store.CommittedWrites).IsEqualTo(OperationWrites);
    }

    [Test]
    public async Task AdoptAsync_CheckoutIsManagedAlready_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository repository = CloneOnly(s_address);
        _store.AddRepository(repository, _workspaceId, "tools");
        _disk.AddManagedCheckout(_layout, "tools");

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.AdoptAsync(_workspaceId, repository.Id, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo(NoClone);
        await Assert.That(_store.StoredOperations(_workspaceId)).IsEmpty();
        await Assert.That(_store.CommittedWrites).IsEqualTo(OperationWrites);
    }

    [Test]
    public async Task AdoptAsync_FolderChangedAfterTheCloneWasFound_ReportsTheRepositoryAsChanged(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository repository = CloneOnly(s_address);
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddManagedCheckout(_layout, "tools");
        _files.AfterManagedCheckoutProbe = () => _store.SetStoredFolder(_workspaceId, s_otherFolder);

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.AdoptAsync(_workspaceId, repository.Id, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("The repository changed. Refresh the repository list and try again.");
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repository.Id, "tools", s_externalPath) });
    }

    [Test]
    public async Task AdoptAsync_AssignmentReleasedAfterTheCloneWasFound_ReportsTheRepositoryAsChanged(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository repository = CloneOnly(s_address);
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddManagedCheckout(_layout, "tools");
        _files.AfterManagedCheckoutProbe = () => _store.Write(writer =>
        {
            WorkspaceCheckouts current = writer.Find(_workspaceId)!;
            GitRepository held = current.Find(repository.Id)!;
            WorkspaceRepository assignment = held.Assignment!;
            current.Workspace.UnassignRepository(held);
            writer.RemoveAssignment(assignment);
            return true;
        }, CancellationToken.None);

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => _linking.AdoptAsync(_workspaceId, repository.Id, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("The repository changed. Refresh the repository list and try again.");
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
    }

    [Test]
    public async Task AdoptAsync_StorageRefusesTheWrite_KeepsTheExternalCheckoutAndFreesTheName(CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository repository = CloneOnly(s_address);
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddManagedCheckout(_layout, "tools");

        // The checkout name is held by then, so the failure hits the write of the placement, not the admission.
        _files.AfterManagedCheckoutProbe = () =>
            _store.FailNextWrite(InMemoryWorkspaceCheckoutStore.Unavailable(), InMemoryWorkspaceCheckoutStore.WriteFailure.BeforeWrite);

        // Act
        await Assert.That(() => _linking.AdoptAsync(_workspaceId, repository.Id, cancellationToken)).ThrowsExactly<WorkspaceStorageException>();
        IReadOnlyList<CheckoutOperation> afterFailure = _store.StoredOperations(_workspaceId);
        bool retried = await _linking.AdoptAsync(_workspaceId, repository.Id, cancellationToken);

        // Assert
        await Assert.That(afterFailure).IsEmpty();
        await Assert.That(retried).IsTrue();
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repository.Id, "tools", null) });
    }

    /// <summary>
    /// Adopts the managed clone of a pinned repository whose origin resolves to the same provider repository, also when
    /// the provider states that it is disabled: adoption compares the identity and reads no code.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AdoptAsync_PinnedRepositoryWithTheSameIdentity_BecomesManaged_AlsoWhenDisabled(bool isDisabled, CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository repository = PinnedOutsideTheFolder();
        var resolver = new SeededOriginResolver(new(new("github", "https://github.com/energy", "42"), Locator, s_address) { IsDisabled = isDisabled });

        // Act
        bool actual = await Linking(resolver).AdoptAsync(_workspaceId, repository.Id, cancellationToken);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(resolver.Origins).IsEquivalentTo(new[] { "https://github.com/energy/pricing.git" });
        await Assert.That(_hosted.ResolveCalls).IsEqualTo(0);
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repository.Id, "tools", null) });
    }

    /// <summary>
    /// Refuses the managed clone of a pinned repository whose origin resolves to another provider repository, and stores
    /// nothing beside the checkout operation itself.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AdoptAsync_PinnedRepositoryWithAnotherIdentity_IsRefused(bool isDisabled, CancellationToken cancellationToken)
    {
        // Arrange
        GitRepository repository = PinnedOutsideTheFolder();
        var resolver = new SeededOriginResolver(new(new("github", "https://github.com/energy", "43"), Locator, s_address) { IsDisabled = isDisabled });

        // Act
        WorkspaceWorktreeException? actual = await Assert.That(() => Linking(resolver).AdoptAsync(_workspaceId, repository.Id, cancellationToken))
            .ThrowsExactly<WorkspaceWorktreeException>();

        // Assert
        await Assert.That(actual!.Message).IsEqualTo("The managed clone could not be verified against the retained provider repository.");
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(repository.Id, "tools", s_externalPath) });
        await Assert.That(_store.CommittedWrites).IsEqualTo(OperationWrites);
    }

    private RepositoryLinking Linking(IWorkspaceHostedRepositoryResolver resolver) =>
        new(_store, _files, _connections, _hosted, _hosted, _operations, _writer, _origins, [resolver]);

    /// <summary>
    /// Stores a repository that is pinned to its provider identity and checked out elsewhere, with a clone of its name in
    /// the workspace folder.
    /// </summary>
    private GitRepository PinnedOutsideTheFolder()
    {
        GitRepository repository = Hosted();
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddManagedCheckout(_layout, "tools");
        return repository;
    }

    private LinkRepository Listed(string name, string? shortKey = null) =>
        new(_workspaceId, RepositorySource.Parse(_endpoint.Id, Locator, null), name, shortKey);

    private GitRepository Hosted()
    {
        var repository = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.GitHub);
        repository.LinkHostedRemote(s_address, _connection, Locator, s_identity);
        return repository;
    }

    private static GitRepository CloneOnly(Uri address)
    {
        var repository = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.Local);
        repository.LinkRemote(address);
        return repository;
    }

    // A host-owned operation leaves the snapshot when it succeeds and stays in it as failed otherwise.
    private async Task<CheckoutOperationState[]> SettleAsync(CancellationToken cancellationToken)
    {
        await _scheduler.SettleAsync().WaitAsync(cancellationToken);
        return _operations.Snapshot(_workspaceId, cancellationToken);
    }

    /// <summary>
    /// Resolves every origin to one observation and keeps the origins it was asked for.
    /// </summary>
    private sealed class SeededOriginResolver(HostedRemoteIdentity observed) : IWorkspaceHostedRepositoryResolver
    {
        internal List<string> Origins { get; } = [];

        public Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin, CancellationToken cancellationToken)
        {
            Origins.Add(origin);
            return Task.FromResult<HostedRemoteIdentity?>(observed);
        }
    }

    /// <summary>
    /// Passes every call to the disk double and runs a callback after a managed clone was probed, so a test
    /// can change what is stored between the disk check and the write that follows it.
    /// </summary>
    private sealed class ProbedFiles(FakeCheckoutDisk disk) : IWorkspaceCheckoutFiles
    {
        public IDisposable AcquireMutation(WorkspaceLayout layout, string checkoutName) => disk.AcquireMutation(layout, checkoutName);

        public string? WorktreeRemovalJournalPath(WorkspaceLayout layout, string checkoutName) => disk.WorktreeRemovalJournalPath(layout, checkoutName);

        public void RecoverWorktreeRemoval(WorkspaceLayout layout, string checkoutName) => disk.RecoverWorktreeRemoval(layout, checkoutName);

        /// <summary>
        /// Runs once after the next <see cref="IsManagedCheckout"/> call.
        /// </summary>
        internal Action? AfterManagedCheckoutProbe { get; set; }

        public string[] GitFolders(WorkspaceLayout layout) => disk.GitFolders(layout);

        public bool IsCheckout(string path) => disk.IsCheckout(path);

        public bool IsManagedCheckout(WorkspaceLayout layout, string path)
        {
            bool found = disk.IsManagedCheckout(layout, path);
            Action? probe = AfterManagedCheckoutProbe;
            AfterManagedCheckoutProbe = null;
            probe?.Invoke();
            return found;
        }

        public bool IsManagedWorktree(WorkspaceLayout layout, string checkoutName, string path) =>
            disk.IsManagedWorktree(layout, checkoutName, path);

        public Task<ICheckoutQuarantine?> QuarantineAsync(WorkspaceLayout layout, string checkoutName, IReadOnlyList<string> worktrees,
            Func<CheckoutDirectoryMove[], Task<bool>> retainAndRecheck, IReadOnlyDictionary<string, string>? inspected = null) =>
            disk.QuarantineAsync(layout, checkoutName, worktrees, retainAndRecheck, inspected);

        public CheckoutCloneProof SealClone(WorkspaceLayout layout, Guid operationId) => disk.SealClone(layout, operationId);

        public CheckoutLinkDestination InspectLink(WorkspaceLayout layout, CheckoutLinkIntent link) => disk.InspectLink(layout, link);

        public void RecoverQuarantine(WorkspaceLayout layout, CheckoutDeletionIntent deletion) => disk.RecoverQuarantine(layout, deletion);

        public string LayoutIdentity(WorkspaceLayout layout) => disk.LayoutIdentity(layout);
        public bool RemoveStagedClone(WorkspaceLayout layout, Guid operationId) => disk.RemoveStagedClone(layout, operationId);
    }
}
