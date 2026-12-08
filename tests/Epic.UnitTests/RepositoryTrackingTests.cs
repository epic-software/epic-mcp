using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.UnitTests;

/// <summary>
/// Proves that tracking a clone in the workspace folder assigns one identity per origin, follows a
/// provider's rename, and refuses what the workspace no longer grants, against the in-memory checkout store.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-checkout-store")]
public sealed class RepositoryTrackingTests
{
    private const string Organization = "https://github.com/energy";
    private const string Locator = "energy/pricing";
    private const string RenamedLocator = "energy/renamed-pricing";
    private const string NativeId = "42";
    private static readonly Uri s_address = new("https://github.com/" + Locator + ".git");
    private static readonly Uri s_renamedAddress = new("https://github.com/" + RenamedLocator + ".git");
    private static readonly Uri s_otherAddress = new("https://example.com/other.git");
    private static readonly string s_folder = OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";
    private static readonly string s_otherFolder = OperatingSystem.IsWindows() ? @"C:\work\other" : "/work/other";
    private static readonly string s_externalPath = OperatingSystem.IsWindows() ? @"D:\src\tools" : "/src/tools";

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _workspaceId = Guid.NewGuid();
    private readonly Guid _otherWorkspaceId = Guid.NewGuid();
    private readonly WorkspaceLayout _layout = WorkspaceLayout.Create(s_folder);
    private readonly WorkspaceLayout _otherLayout = WorkspaceLayout.Create(s_otherFolder);
    private readonly ProviderConnection _connection;
    private readonly InMemoryWorkspaceCheckoutStore _store = new();
    private readonly RepositoryTracking _tracking;

    /// <summary>
    /// Stores two workspaces of one organization, each with a folder, and links the provider connection to the first.
    /// </summary>
    public RepositoryTrackingTests()
    {
        _connection = new(Guid.NewGuid(), _organizationId, RemoteProvider.GitHub, new Uri("https://github.com"));
        _store.AddWorkspace(_workspaceId, _organizationId, "one", "One", s_folder);
        _store.AddWorkspace(_otherWorkspaceId, _organizationId, "two", "Two", s_otherFolder);
        _store.LinkConnection(_workspaceId, _connection);
        _tracking = new RepositoryTracking(_store);
    }

    [Test]
    public async Task Track_CloneOnlyCandidateUnderAFreeName_LinksTheCandidateAsAManagedCheckout()
    {
        // Arrange
        GitRepository candidate = CloneOnly(s_address);

        // Act
        RepositoryLinkResult actual = Track("pricing", candidate);

        // Assert
        await Assert.That(actual).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, candidate.Id));
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(candidate.Id, "pricing", null) });
        await Assert.That(_store.HasRepository(candidate.Id)).IsTrue();
        await Assert.That(_store.StoredRemotes(candidate.Id))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, null, null, null) });
    }

    [Test]
    public async Task Track_TwoHostsTrackOneClone_RegistersOneIdentity()
    {
        // Arrange
        GitRepository first = CloneOnly(s_address);
        GitRepository second = CloneOnly(s_address);
        RepositoryLinkResult linked = Track("pricing", first);

        // Act
        RepositoryLinkResult actual = Track("pricing", second);

        // Assert
        await Assert.That(linked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, first.Id));
        await Assert.That(actual).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.AlreadyLinked, first.Id));
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(first.Id, "pricing", null) });
        await Assert.That(_store.HasRepository(second.Id)).IsFalse();
    }

    [Test]
    public async Task Track_CandidateWithoutRemoteForAManagedName_ReportsTheHeldCheckoutAsLinked()
    {
        // Arrange
        GitRepository held = CloneOnly(s_address);
        _store.AddRepository(held, _workspaceId, "pricing");

        // Act
        RepositoryLinkResult actual = Track("pricing", NewRepository());

        // Assert
        await Assert.That(actual).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.AlreadyLinked, held.Id));
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(held.Id, "pricing", null) });
    }

    [Test]
    public async Task Track_CloneUrlMatchesRetainedRemote_ReusesOnlyTheAdmittedOrigin()
    {
        // Arrange
        GitRepository retained = CloneOnly(s_address);
        _store.AddRepository(retained, ownerWorkspaceId: _workspaceId);
        GitRepository withoutOrigin = NewRepository();

        // Act
        RepositoryLinkResult relinked = Track("pricing", CloneOnly(s_address));
        RepositoryLinkResult unrecognized = Track("local", withoutOrigin);

        // Assert
        await Assert.That(relinked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, retained.Id));
        await Assert.That(unrecognized).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, withoutOrigin.Id));
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEquivalentTo(new[]
        {
            new InMemoryWorkspaceCheckoutStore.StoredAssignment(withoutOrigin.Id, "local", null),
            new InMemoryWorkspaceCheckoutStore.StoredAssignment(retained.Id, "pricing", null),
        });
        await Assert.That(_store.StoredRemotes(retained.Id))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, null, null, null) });
    }

    [Test]
    public async Task Track_RelinkAfterReleaseUnderARenamedOrigin_RestoresTheRetainedIdentityWithTheCurrentRemote()
    {
        // Arrange
        GitRepository retained = Hosted(s_address, Locator, Identity(NativeId));
        _store.AddRepository(retained, ownerWorkspaceId: _workspaceId);
        RepositoryIdentity renamedIdentity = Identity(NativeId, "https://github.com/energy-renamed");
        GitRepository candidate = Hosted(s_renamedAddress, RenamedLocator, renamedIdentity);

        // Act
        RepositoryLinkResult actual = Track("renamed-pricing", candidate);

        // Assert
        await Assert.That(actual).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, retained.Id));
        await Assert.That(_store.StoredRemotes(retained.Id)).IsEquivalentTo(new[]
        {
            new InMemoryWorkspaceCheckoutStore.StoredRemote(s_renamedAddress, _connection.Id, RenamedLocator, renamedIdentity),
        });
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(retained.Id, "renamed-pricing", null) });
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_CloneWasSyncedBeforeVerifiedAssignment_AttachesTheProviderToThatIdentity()
    {
        // Arrange
        GitRepository verifiedCandidate = Hosted(s_address, Locator, Identity(NativeId));
        RepositoryLinkStatus ready = _tracking.Check(_workspaceId, _layout, "pricing", verifiedCandidate, CancellationToken.None);
        GitRepository synced = CloneOnly(s_address);
        RepositoryLinkResult tracked = Track("pricing", synced);

        // Act
        RepositoryLinkResult verified = Track("pricing", verifiedCandidate);

        // Assert
        await Assert.That(ready).IsEqualTo(RepositoryLinkStatus.Ready);
        await Assert.That(tracked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, synced.Id));
        await Assert.That(verified).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.AlreadyLinked, synced.Id));
        await Assert.That(_store.StoredRemotes(synced.Id)).IsEquivalentTo(
            new[]
            {
                new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, null, null, null),
                new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, _connection.Id, Locator, Identity(NativeId)),
            },
            CollectionOrdering.Matching);
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(synced.Id, "pricing", null) });
        await Assert.That(_store.HasRepository(verifiedCandidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_ProviderReusesCloneUrl_KeepsDifferentIdentitiesSeparate()
    {
        // Arrange
        GitRepository prior = Hosted(s_address, Locator, Identity(NativeId));
        _store.AddRepository(prior);
        GitRepository replacement = Hosted(s_address, Locator, Identity("43"));

        // Act
        RepositoryLinkResult actual = Track("pricing", replacement);

        // Assert
        await Assert.That(actual).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, replacement.Id));
        await Assert.That(actual.RepositoryId).IsNotEqualTo(prior.Id);
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(replacement.Id, "pricing", null) });
        await Assert.That(_store.StoredRemotes(prior.Id)).IsEquivalentTo(new[]
        {
            new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, _connection.Id, Locator, Identity(NativeId)),
        });
    }

    [Test]
    public async Task Track_PinnedRepositoryWithAMirrorOnAnotherConnection_RefreshesOnlyThePinnedRemote()
    {
        // Arrange
        var mirrorConnection = new ProviderConnection(Guid.NewGuid(), _organizationId, RemoteProvider.GitHub, new Uri("https://mirror.example.com"));
        var mirrorAddress = new Uri("https://mirror.example.com/energy/pricing.git");
        RepositoryIdentity mirrorIdentity = Identity("mirror-7", "https://mirror.example.com/energy");
        GitRepository retained = Hosted(s_address, Locator, Identity(NativeId));
        retained.LinkHostedRemote(mirrorAddress, mirrorConnection, Locator, mirrorIdentity);
        _store.AddRepository(retained, ownerWorkspaceId: _workspaceId);
        GitRepository candidate = Hosted(s_renamedAddress, RenamedLocator, Identity(NativeId));

        // Act
        RepositoryLinkResult actual = Track("renamed-pricing", candidate);

        // Assert
        await Assert.That(actual).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, retained.Id));
        await Assert.That(_store.StoredRemotes(retained.Id)).IsEquivalentTo(
            new[]
            {
                new InMemoryWorkspaceCheckoutStore.StoredRemote(s_renamedAddress, _connection.Id, RenamedLocator, Identity(NativeId)),
                new InMemoryWorkspaceCheckoutStore.StoredRemote(mirrorAddress, mirrorConnection.Id, Locator, mirrorIdentity),
            },
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task CheckLink_ActiveRemoteInAnotherWorkspace_RefusesBeforeReservingCheckout()
    {
        // Arrange
        GitRepository held = CloneOnly(s_address);
        _store.AddRepository(held, _otherWorkspaceId, "pricing");
        _store.Access = WorkspaceAccess.Only(_workspaceId);
        GitRepository candidate = CloneOnly(s_address);

        // Act
        RepositoryLinkStatus hidden = _tracking.Check(_otherWorkspaceId, _otherLayout, "pricing", candidate, CancellationToken.None);
        RepositoryLinkStatus checkedStatus = _tracking.Check(_workspaceId, _layout, "pricing", candidate, CancellationToken.None);
        RepositoryLinkResult tracked = Track("pricing", candidate);

        // Assert
        await Assert.That(hidden).IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(checkedStatus).IsEqualTo(RepositoryLinkStatus.RepositoryAssigned);
        await Assert.That(tracked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.RepositoryAssigned));
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
        await Assert.That(_store.StoredAssignments(_otherWorkspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(held.Id, "pricing", null) });
    }

    [Test]
    public async Task Track_SeveralRetainedRepositoriesShareTheOrigin_AssignsNone()
    {
        // Arrange
        _store.AddRepository(CloneOnly(s_address));
        _store.AddRepository(CloneOnly(s_address));
        GitRepository candidate = CloneOnly(s_address);

        // Act
        RepositoryLinkResult actual = Track("pricing", candidate);

        // Assert
        await Assert.That(actual).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.RepositoryAssigned));
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_NameHeldByAnExternalCheckout_ReportsTheNameAsTaken()
    {
        // Arrange
        GitRepository external = CloneOnly(s_address);
        _store.AddRepository(external, _workspaceId, "pricing", s_externalPath);
        GitRepository candidate = CloneOnly(s_address);

        // Act
        RepositoryLinkResult sameCase = Track("pricing", candidate);
        RepositoryLinkResult otherCase = Track("PRICING", candidate);

        // Assert
        await Assert.That(sameCase).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.NameTaken));
        await Assert.That(otherCase).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.NameTaken));
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(external.Id, "pricing", s_externalPath) });
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_NameHeldByAManagedCheckoutOfAnotherOrigin_ReportsTheNameAsTaken()
    {
        // Arrange
        GitRepository held = CloneOnly(s_address);
        _store.AddRepository(held, _workspaceId, "pricing");
        GitRepository candidate = CloneOnly(s_otherAddress);

        // Act
        RepositoryLinkResult actual = Track("pricing", candidate);
        RepositoryLinkStatus checkedStatus = _tracking.Check(_workspaceId, _layout, "pricing", candidate, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.NameTaken));
        await Assert.That(checkedStatus).IsEqualTo(RepositoryLinkStatus.NameTaken);
        await Assert.That(_store.StoredAssignments(_workspaceId))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredAssignment(held.Id, "pricing", null) });
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_UnknownWorkspace_ReportsChanged()
    {
        // Arrange
        GitRepository candidate = CloneOnly(s_address);
        var unknown = Guid.NewGuid();

        // Act
        RepositoryLinkResult tracked = _tracking.Track(unknown, _layout, "pricing", candidate, CancellationToken.None);
        RepositoryLinkStatus checkedStatus = _tracking.Check(unknown, _layout, "pricing", candidate, CancellationToken.None);

        // Assert
        await Assert.That(tracked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Changed));
        await Assert.That(checkedStatus).IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_WorkspaceOutsideTheAccessLimit_ReportsChanged()
    {
        // Arrange
        _store.Access = WorkspaceAccess.Only(_otherWorkspaceId);
        GitRepository candidate = CloneOnly(s_address);

        // Act
        RepositoryLinkResult tracked = Track("pricing", candidate);
        RepositoryLinkStatus checkedStatus = _tracking.Check(_workspaceId, _layout, "pricing", candidate, CancellationToken.None);

        // Assert
        await Assert.That(tracked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Changed));
        await Assert.That(checkedStatus).IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_StoredFolderDiffersFromTheLayout_ReportsChanged()
    {
        // Arrange
        GitRepository candidate = CloneOnly(s_address);

        // Act
        RepositoryLinkResult tracked = _tracking.Track(_workspaceId, _otherLayout, "pricing", candidate, CancellationToken.None);
        RepositoryLinkStatus checkedStatus = _tracking.Check(_workspaceId, _otherLayout, "pricing", candidate, CancellationToken.None);

        // Assert
        await Assert.That(tracked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Changed));
        await Assert.That(checkedStatus).IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_StoredFolderFailsTheFolderRule_ReportsChanged()
    {
        // Arrange
        _store.SetStoredFolder(_workspaceId, "relative");
        GitRepository candidate = CloneOnly(s_address);

        // Act
        RepositoryLinkResult tracked = Track("pricing", candidate);
        RepositoryLinkStatus checkedStatus = _tracking.Check(_workspaceId, _layout, "pricing", candidate, CancellationToken.None);

        // Assert
        await Assert.That(tracked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Changed));
        await Assert.That(checkedStatus).IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.StoredFolder(_workspaceId)).IsEqualTo("relative");
    }

    [Test]
    public async Task Track_HostedCandidateThroughAnUnlinkedConnection_ReportsChanged()
    {
        // Arrange
        var unlinked = new ProviderConnection(Guid.NewGuid(), _organizationId, RemoteProvider.GitHub, new Uri("https://github.com"));
        GitRepository candidate = Hosted(s_address, Locator, Identity(NativeId), unlinked);

        // Act
        RepositoryLinkResult tracked = Track("pricing", candidate);
        RepositoryLinkStatus checkedStatus = _tracking.Check(_workspaceId, _layout, "pricing", candidate, CancellationToken.None);

        // Assert
        await Assert.That(tracked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Changed));
        await Assert.That(checkedStatus).IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_CandidateOfAnotherOrganization_ReportsChanged()
    {
        // Arrange
        var candidate = new GitRepository(Guid.NewGuid(), Guid.NewGuid());
        candidate.LinkRemote(s_address);

        // Act
        RepositoryLinkResult tracked = Track("pricing", candidate);
        RepositoryLinkStatus checkedStatus = _tracking.Check(_workspaceId, _layout, "pricing", candidate, CancellationToken.None);

        // Assert
        await Assert.That(tracked).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Changed));
        await Assert.That(checkedStatus).IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    [Arguments("nested/repo")]
    [Arguments("")]
    [Arguments("..")]
    public async Task Track_CheckoutNameIsNotOneDirectoryName_Throws(string checkoutName)
    {
        // Arrange
        GitRepository candidate = CloneOnly(s_address);

        // Act
        Func<RepositoryLinkResult> track = () => Track(checkoutName, candidate);
        Func<RepositoryLinkStatus> check = () => _tracking.Check(_workspaceId, _layout, checkoutName, candidate, CancellationToken.None);

        // Assert
        await Assert.That(track).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(check).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    [Test]
    public async Task Track_NewCloneUnderANameStartingWithAPeriod_ThrowsAndStoresNothing()
    {
        // Arrange
        GitRepository candidate = CloneOnly(s_address);

        // Act
        Func<RepositoryLinkResult> act = () => Track(".pricing", candidate);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
    }

    [Test]
    public async Task Check_NewOrRelinkableClone_IsReadyAndStoresNothing()
    {
        // Arrange
        GitRepository retained = CloneOnly(s_address);
        _store.AddRepository(retained, ownerWorkspaceId: _workspaceId);
        GitRepository relinkable = CloneOnly(s_address);
        GitRepository fresh = CloneOnly(s_otherAddress);

        // Act
        RepositoryLinkStatus relink = _tracking.Check(_workspaceId, _layout, "pricing", relinkable, CancellationToken.None);
        RepositoryLinkStatus created = _tracking.Check(_workspaceId, _layout, "other", fresh, CancellationToken.None);

        // Assert
        await Assert.That(relink).IsEqualTo(RepositoryLinkStatus.Ready);
        await Assert.That(created).IsEqualTo(RepositoryLinkStatus.Ready);
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(fresh.Id)).IsFalse();
        await Assert.That(_store.StoredRemotes(retained.Id))
            .IsEquivalentTo(new[] { new InMemoryWorkspaceCheckoutStore.StoredRemote(s_address, null, null, null) });
    }

    [Test]
    public async Task Track_WriteFailsBeforeCommit_LetsTheFailureThroughAndStoresNothing()
    {
        // Arrange
        WorkspaceStorageException failure = InMemoryWorkspaceCheckoutStore.Unavailable();
        _store.FailNextWrite(failure, InMemoryWorkspaceCheckoutStore.WriteFailure.DiscardChanges);
        GitRepository candidate = CloneOnly(s_address);

        // Act
        Func<RepositoryLinkResult> act = () => Track("pricing", candidate);

        // Assert
        WorkspaceStorageException thrown = (await Assert.That(act).ThrowsExactly<WorkspaceStorageException>())!;
        await Assert.That(thrown).IsSameReferenceAs(failure);
        await Assert.That(_store.CommittedWrites).IsEqualTo(0);
        await Assert.That(_store.StoredAssignments(_workspaceId)).IsEmpty();
        await Assert.That(_store.HasRepository(candidate.Id)).IsFalse();
    }

    private RepositoryLinkResult Track(string checkoutName, GitRepository candidate) =>
        _tracking.Track(_workspaceId, _layout, checkoutName, candidate, CancellationToken.None);

    private static RepositoryIdentity Identity(string nativeId, string organization = Organization) => new("github", organization, nativeId);

    private GitRepository NewRepository() => new(Guid.NewGuid(), _organizationId, RepositoryOrigin.Local);

    private GitRepository CloneOnly(Uri address)
    {
        GitRepository repository = NewRepository();
        repository.LinkRemote(address);
        return repository;
    }

    private GitRepository Hosted(Uri address, string locator, RepositoryIdentity identity, ProviderConnection? connection = null)
    {
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.GitHub);
        repository.LinkHostedRemote(address, connection ?? _connection, locator, identity);
        return repository;
    }
}
