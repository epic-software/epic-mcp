using Epic.Workspace.Domain;

namespace Epic.Domain.Tests;

[Property("Requirement", "labs-workspace")]
public sealed class RepositoryRemoteTests
{
    private GitRepository Sut { get; } = new GitRepository(Guid.NewGuid(), Guid.NewGuid(), RepositoryOrigin.Local);

    private static readonly RepositoryIdentity s_gitHubRepository = new("github", "acme", "billing-id");

    [Test]
    public async Task HostedTarget_CanBeSelectedIndependentlyOfThePrimaryCloneSource()
    {
        // Arrange
        GitRepository repository = Sut;
        RepositoryRemote local = repository.LinkRemote(new Uri("file:///repos/billing.git"));
        var github = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.GitHub, new Uri("https://api.github.com"));
        var azure = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.AzureDevOps, new Uri("https://dev.azure.com"));
        RepositoryRemote hosted = repository.LinkHostedRemote(new Uri("https://github.com/acme/billing.git"), github, "acme/billing", s_gitHubRepository);

        // Act
        RepositoryRemote mirror = repository.LinkHostedRemote(new Uri("https://dev.azure.com/acme/platform/_git/billing"), azure, "platform/billing",
            new("ado", "https://dev.azure.com/acme", "mirror-id"));

        // Assert
        await Assert.That(repository.Origin).IsEqualTo(RepositoryOrigin.Local);
        await Assert.That(repository.PrimaryRemote).IsSameReferenceAs(local);
        await Assert.That(local.HostedTarget).IsNull();
        await Assert.That(hosted.HostedTarget!.ConnectionId).IsEqualTo(github.Id);
        await Assert.That(hosted.HostedTarget.RepositoryLocator).IsEqualTo("acme/billing");
        await Assert.That(hosted.HostedTarget.Identity).IsEqualTo(s_gitHubRepository);
        await Assert.That(mirror.HostedTarget!.ConnectionId).IsEqualTo(azure.Id);
        await Assert.That(() => repository.LinkHostedRemote(hosted.CloneUrl, github, "alias/billing", s_gitHubRepository)).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => repository.LinkHostedRemote(hosted.CloneUrl, github, "acme/billing",
            new("github", "acme", "different-id"))).ThrowsExactly<InvalidOperationException>();
        await Assert.That(repository.Remotes).IsEquivalentTo(new[] { local, hosted, mirror }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Pin_IsSetOnceAndThenOnlyRefreshedForTheSameConnectionAndNativeRepository()
    {
        // Arrange
        GitRepository repository = Sut;
        var github = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.GitHub, new Uri("https://github.com"));
        var other = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.GitHub, new Uri("https://github.example.com"));
        var azure = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.AzureDevOps, new Uri("https://dev.azure.com/acme"));
        RepositoryRemote local = repository.RestoreRemote(new Uri("file:///repos/billing.git"));

        // Act
        var actual = github.Serves(s_gitHubRepository);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(azure.Serves(s_gitHubRepository)).IsFalse();
        await Assert.That(repository.TryPinHostedRemote(new Uri("https://github.com/acme/billing.git"), azure, "acme/billing", s_gitHubRepository)).IsFalse();
        await Assert.That(repository.Remotes).IsEquivalentTo(new[] { local }, CollectionOrdering.Matching);

        await Assert.That(repository.TryPinHostedRemote(new Uri("https://github.com/acme/billing.git"), github, "acme/billing", s_gitHubRepository)).IsTrue();
        RepositoryRemote pinned = repository.Remotes[1];
        await Assert.That(pinned.HostedTarget!.Identity).IsEqualTo(s_gitHubRepository);

        await Assert.That(repository.TryPinHostedRemote(pinned.CloneUrl, other, "acme/billing", s_gitHubRepository)).IsFalse();
        await Assert.That(repository.TryPinHostedRemote(pinned.CloneUrl, github, "acme/billing", new("github", "acme", "another-id"))).IsFalse();
        await Assert.That(repository.Remotes[1]).IsSameReferenceAs(pinned);

        var transferred = new RepositoryIdentity("github", "new-owner", "billing-id");
        await Assert.That(repository.TryPinHostedRemote(new Uri("https://github.com/new-owner/invoicing.git"), github, "new-owner/invoicing", transferred)).IsTrue();
        RepositoryRemote refreshed = repository.Remotes[1];
        await Assert.That(repository.Remotes).IsEquivalentTo(new[] { local, refreshed }, CollectionOrdering.Matching);
        await Assert.That(refreshed.Id).IsEqualTo(pinned.Id);
        await Assert.That(refreshed.CloneUrl.AbsoluteUri).IsEqualTo("https://github.com/new-owner/invoicing.git");
        await Assert.That((refreshed.HostedTarget!.RepositoryLocator, refreshed.HostedTarget.Identity)).IsEqualTo(("new-owner/invoicing", transferred));

        var foreign = new ProviderConnection(Guid.NewGuid(), Guid.NewGuid(), RemoteProvider.GitHub, new Uri("https://github.com"));
        await Assert.That(() => repository.TryPinHostedRemote(pinned.CloneUrl, foreign, "acme/billing", s_gitHubRepository)).ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task RestoreRemote_KeepsRetainedRemotesInOrderWithoutJudgingThemAgain()
    {
        // Arrange
        GitRepository repository = Sut;
        var connection = Guid.NewGuid();
        var address = new Uri("https://github.com/acme/billing.git");

        RepositoryRemote first = repository.RestoreRemote(address, connection, "acme/billing", s_gitHubRepository);

        // Act
        RepositoryRemote second = repository.RestoreRemote(address, connection, "acme/billing", s_gitHubRepository);

        // Assert
        await Assert.That(repository.Remotes).IsEquivalentTo(new[] { first, second }, CollectionOrdering.Matching);
        await Assert.That(second.HostedTarget!.ConnectionId).IsEqualTo(connection);
        await Assert.That(() => repository.RestoreRemote(address, connection)).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(() => repository.RestoreRemote(address, connection, "acme/billing")).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(() => repository.RestoreRemote(address, null, null, s_gitHubRepository)).ThrowsExactly<WorkspaceRuleException>();
    }

    [Test]
    public async Task HostedTarget_RejectsForeignConnectionsAndFileUrls()
    {
        // Arrange
        GitRepository repository = Sut;
        var endpoint = new Uri("https://api.github.com");
        var foreign = new ProviderConnection(Guid.NewGuid(), Guid.NewGuid(), RemoteProvider.GitHub, endpoint);
        var own = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.GitHub, endpoint);

        // Act
        Func<RepositoryRemote> act = () => repository.LinkHostedRemote(
            new Uri("https://github.com/acme/billing.git"), foreign, "acme/billing", s_gitHubRepository);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => repository.LinkHostedRemote(new Uri("file:///repos/billing.git"), own, "acme/billing", s_gitHubRepository)).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(() => repository.LinkRemote(new Uri("https://user:password@example.com/billing.git"))).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(repository.Remotes).IsEmpty();
    }
}
