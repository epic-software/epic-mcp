using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Domain.Tests;

[Property("Requirement", "workspace-domain")]
public sealed class RepositoryRestoreTests
{
    private static readonly Uri s_address = new("https://github.com/acme/billing.git");
    private static readonly Uri s_renamedAddress = new("https://github.com/new-owner/invoicing.git");
    private static readonly Uri s_localAddress = new("file:///repos/billing.git");
    private static readonly RepositoryIdentity s_identity = new("github", "acme", "billing-id");

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly ProviderConnection _connection;
    private readonly ProviderConnection _mirrorConnection;

    public RepositoryRestoreTests()
    {
        _connection = new(Guid.NewGuid(), _organizationId, RemoteProvider.GitHub, new Uri("https://api.github.com"));
        _mirrorConnection = new(Guid.NewGuid(), _organizationId, RemoteProvider.AzureDevOps, new Uri("https://dev.azure.com/acme"));
    }

    [Test]
    public async Task RestoreAssignment_WithoutAWorkspaceInstance_SetsTheAssignment()
    {
        // Arrange
        GitRepository repository = NewRepository();
        var workspaceId = Guid.NewGuid();
        var placement = CheckoutPlacement.Restore(@"\\server\share\billing");

        // Act
        WorkspaceRepository actual = repository.RestoreAssignment(workspaceId, "nested/repo", placement);

        // Assert
        await Assert.That(repository.Assignment).IsSameReferenceAs(actual);
        await Assert.That(actual.WorkspaceId).IsEqualTo(workspaceId);
        await Assert.That(actual.RepositoryId).IsEqualTo(repository.Id);
        await Assert.That(actual.CheckoutName).IsEqualTo("nested/repo");
        await Assert.That(actual.Placement).IsEqualTo(placement);
    }

    [Test]
    public async Task RestoreAssignment_EmptyWorkspaceId_IsRefused()
    {
        // Arrange
        GitRepository repository = NewRepository();

        // Act
        Func<WorkspaceRepository> act = () => repository.RestoreAssignment(Guid.Empty, "billing", CheckoutPlacement.Managed);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(repository.Assignment).IsNull();
    }

    [Test]
    public async Task RestoreUnresolvedRemote_RetainedLocator_HasAHostedTargetWithoutIdentity()
    {
        // Arrange
        GitRepository repository = NewRepository();
        RepositoryRemote local = repository.RestoreRemote(s_localAddress);

        // Act
        RepositoryRemote actual = repository.RestoreUnresolvedRemote(s_address, _connection.Id, "acme/billing");

        // Assert
        await Assert.That(actual.CloneUrl).IsEqualTo(s_address);
        await Assert.That(actual.HostedTarget).IsNotNull();
        await Assert.That(actual.HostedTarget!.ConnectionId).IsEqualTo(_connection.Id);
        await Assert.That(actual.HostedTarget.RepositoryLocator).IsEqualTo("acme/billing");
        await Assert.That(actual.HostedTarget.Identity).IsNull();
        await Assert.That(repository.Remotes).IsEquivalentTo(new[] { local, actual }, CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task RestoreUnresolvedRemote_BlankLocator_IsRefused(string locator)
    {
        // Arrange
        GitRepository repository = NewRepository();

        // Act
        Func<RepositoryRemote> act = () => repository.RestoreUnresolvedRemote(s_address, _connection.Id, locator);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(repository.Remotes).IsEmpty();
    }

    [Test]
    public async Task RestoreUnresolvedRemote_EmptyConnection_IsRefused()
    {
        // Arrange
        GitRepository repository = NewRepository();

        // Act
        Func<RepositoryRemote> act = () => repository.RestoreUnresolvedRemote(s_address, Guid.Empty, "acme/billing");

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(repository.Remotes).IsEmpty();
    }

    [Test]
    public async Task TryPinHostedRemote_UnresolvedRemote_ReturnsFalseAndChangesNothing()
    {
        // Arrange
        GitRepository repository = NewRepository();
        RepositoryRemote unresolved = repository.RestoreUnresolvedRemote(s_address, _connection.Id, "acme/billing");

        // Act
        bool actual = repository.TryPinHostedRemote(s_address, _connection, "acme/billing", s_identity);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(repository.Remotes).IsEquivalentTo(new[] { unresolved }, CollectionOrdering.Matching);
        await Assert.That(unresolved.HostedTarget!.Identity).IsNull();
    }

    [Test]
    public async Task Decide_RetainedRepositoryWithAnUnresolvedRemote_IsMatchedNeitherByPinNorByAddress()
    {
        // Arrange
        GitRepository retained = NewRepository();
        retained.RestoreUnresolvedRemote(s_address, _connection.Id, "acme/billing");
        GitRepository candidate = NewRepository();
        candidate.LinkHostedRemote(s_address, _connection, "acme/billing", s_identity);
        WorkspaceAggregate workspace = NewWorkspace();

        // Act
        var actual = RepositoryRelink.Decide(workspace, "billing", candidate, [retained]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.New);
        await Assert.That(actual.Repository).IsSameReferenceAs(candidate);
    }

    [Test]
    public async Task TryRefreshHostedRemote_NoHostedRemote_AddsOneAfterTheOtherRemotes()
    {
        // Arrange
        GitRepository repository = NewRepository();
        RepositoryRemote local = repository.RestoreRemote(s_localAddress);

        // Act
        bool actual = repository.TryRefreshHostedRemote(s_address, _connection, "acme/billing", s_identity);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(repository.Remotes.Count).IsEqualTo(2);
        await Assert.That(repository.Remotes[0]).IsSameReferenceAs(local);
        RepositoryRemote hosted = repository.Remotes[1];
        await Assert.That(hosted.CloneUrl).IsEqualTo(s_address);
        await Assert.That(hosted.HostedTarget!.ConnectionId).IsEqualTo(_connection.Id);
        await Assert.That(hosted.HostedTarget.RepositoryLocator).IsEqualTo("acme/billing");
        await Assert.That(hosted.HostedTarget.Identity).IsEqualTo(s_identity);
    }

    [Test]
    public async Task TryRefreshHostedRemote_SameConnectionAndNativeRepository_ReplacesTheRemoteInPlaceAndKeepsTheMirror()
    {
        // Arrange
        GitRepository repository = NewRepository();
        RepositoryRemote local = repository.RestoreRemote(s_localAddress);
        RepositoryRemote pinned = repository.LinkHostedRemote(s_address, _connection, "acme/billing", s_identity);
        RepositoryRemote mirror = repository.LinkHostedRemote(new Uri("https://dev.azure.com/acme/platform/_git/billing"), _mirrorConnection,
            "platform/billing", new("ado", "https://dev.azure.com/acme", "mirror-id"));
        HostedRepositoryTarget mirrorTarget = mirror.HostedTarget!;
        var renamed = new RepositoryIdentity("github", "new-owner", "billing-id");

        // Act
        bool actual = repository.TryRefreshHostedRemote(s_renamedAddress, _connection, "new-owner/invoicing", renamed);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(repository.Remotes.Count).IsEqualTo(3);
        await Assert.That(repository.Remotes[0]).IsSameReferenceAs(local);
        RepositoryRemote refreshed = repository.Remotes[1];
        await Assert.That(refreshed.Id).IsEqualTo(pinned.Id);
        await Assert.That(refreshed.CloneUrl).IsEqualTo(s_renamedAddress);
        await Assert.That(refreshed.HostedTarget!.ConnectionId).IsEqualTo(_connection.Id);
        await Assert.That(refreshed.HostedTarget.RepositoryLocator).IsEqualTo("new-owner/invoicing");
        await Assert.That(refreshed.HostedTarget.Identity).IsEqualTo(renamed);
        await Assert.That(repository.Remotes[2]).IsSameReferenceAs(mirror);
        await Assert.That(mirror.HostedTarget).IsSameReferenceAs(mirrorTarget);
        await Assert.That(mirror.CloneUrl.AbsoluteUri).IsEqualTo("https://dev.azure.com/acme/platform/_git/billing");
    }

    [Test]
    public async Task TryRefreshHostedRemote_HostedRemotesAreAllOtherRepositories_ReturnsFalseAndChangesNothing()
    {
        // Arrange
        GitRepository repository = NewRepository();
        RepositoryRemote other = repository.LinkHostedRemote(s_address, _connection, "acme/other", new("github", "acme", "other-id"));
        RepositoryRemote mirror = repository.LinkHostedRemote(new Uri("https://dev.azure.com/acme/platform/_git/billing"), _mirrorConnection,
            "platform/billing", new("ado", "https://dev.azure.com/acme", "billing-id"));

        // Act
        bool actual = repository.TryRefreshHostedRemote(s_renamedAddress, _connection, "new-owner/invoicing", s_identity);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(repository.Remotes).IsEquivalentTo(new[] { other, mirror }, CollectionOrdering.Matching);
        await Assert.That(other.HostedTarget!.RepositoryLocator).IsEqualTo("acme/other");
        await Assert.That(other.CloneUrl).IsEqualTo(s_address);
    }

    [Test]
    public async Task TryRefreshHostedRemote_ConnectionOfAnotherOrganization_IsRefused()
    {
        // Arrange
        GitRepository repository = NewRepository();
        var foreign = new ProviderConnection(Guid.NewGuid(), Guid.NewGuid(), RemoteProvider.GitHub, new Uri("https://api.github.com"));

        // Act
        Func<bool> act = () => repository.TryRefreshHostedRemote(s_address, foreign, "acme/billing", s_identity);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(repository.Remotes).IsEmpty();
    }

    [Test]
    public async Task HttpsCloneUrl_PlainHttpsAddress_IsTheAddress()
    {
        // Arrange
        RepositoryRemote remote = NewRepository().RestoreRemote(s_address);

        // Act
        Uri? actual = remote.HttpsCloneUrl;

        // Assert
        await Assert.That(actual).IsEqualTo(s_address);
    }

    [Test]
    [Arguments("file:///repos/billing.git")]
    [Arguments("https://github.com/acme/billing.git?ref=main")]
    [Arguments("https://github.com/acme/billing.git#main")]
    public async Task HttpsCloneUrl_FileAddressOrAddressWithQueryOrFragment_IsNull(string address)
    {
        // Arrange
        RepositoryRemote remote = NewRepository().RestoreRemote(new Uri(address));

        // Act
        Uri? actual = remote.HttpsCloneUrl;

        // Assert
        await Assert.That(actual).IsNull();
    }

    private GitRepository NewRepository() => new(Guid.NewGuid(), _organizationId);

    private WorkspaceAggregate NewWorkspace()
    {
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), _organizationId, "lab", "Lab");
        workspace.ChooseFolder(OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab");
        return workspace;
    }
}
