using Epic.Workspace.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "labs-workspace")]
public sealed class RepositoryRemoteTests
{
    private static readonly RepositoryIdentity s_gitHubRepository = new("github", "acme", "billing-id");

    [Fact]
    public void HostedTarget_CanBeSelectedIndependentlyOfThePrimaryCloneSource()
    {
        var repository = new GitRepository(Guid.NewGuid(), Guid.NewGuid(), RepositoryOrigin.Local);
        RepositoryRemote local = repository.LinkRemote(new Uri("file:///repos/billing.git"));
        var github = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.GitHub, new Uri("https://api.github.com"));
        var azure = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.AzureDevOps, new Uri("https://dev.azure.com"));
        RepositoryRemote hosted = repository.LinkHostedRemote(new Uri("https://github.com/acme/billing.git"), github, "acme/billing", s_gitHubRepository);
        RepositoryRemote mirror = repository.LinkHostedRemote(new Uri("https://dev.azure.com/acme/platform/_git/billing"), azure, "platform/billing",
            new("ado", "https://dev.azure.com/acme", "mirror-id"));

        Assert.Equal(RepositoryOrigin.Local, repository.Origin);
        Assert.Same(local, repository.PrimaryRemote);
        Assert.Null(local.HostedTarget);
        Assert.Equal(github.Id, hosted.HostedTarget!.ConnectionId);
        Assert.Equal("acme/billing", hosted.HostedTarget.RepositoryLocator);
        Assert.Equal(s_gitHubRepository, hosted.HostedTarget.Identity);
        Assert.Equal(azure.Id, mirror.HostedTarget!.ConnectionId);
        Assert.Throws<InvalidOperationException>(() => repository.LinkHostedRemote(hosted.CloneUrl, github, "alias/billing", s_gitHubRepository));
        Assert.Throws<InvalidOperationException>(() => repository.LinkHostedRemote(hosted.CloneUrl, github, "acme/billing",
            new("github", "acme", "different-id")));
        Assert.Equal(new[] { local, hosted, mirror }, repository.Remotes);
    }

    [Fact]
    public void Pin_IsSetOnceAndThenOnlyRefreshedForTheSameConnectionAndNativeRepository()
    {
        var repository = new GitRepository(Guid.NewGuid(), Guid.NewGuid(), RepositoryOrigin.Local);
        var github = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.GitHub, new Uri("https://github.com"));
        var other = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.GitHub, new Uri("https://github.example.com"));
        var azure = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.AzureDevOps, new Uri("https://dev.azure.com/acme"));
        RepositoryRemote local = repository.RestoreRemote(new Uri("file:///repos/billing.git"));

        Assert.True(github.Serves(s_gitHubRepository));
        Assert.False(azure.Serves(s_gitHubRepository));
        Assert.False(repository.TryPinHostedRemote(new Uri("https://github.com/acme/billing.git"), azure, "acme/billing", s_gitHubRepository));
        Assert.Equal(new[] { local }, repository.Remotes);

        Assert.True(repository.TryPinHostedRemote(new Uri("https://github.com/acme/billing.git"), github, "acme/billing", s_gitHubRepository));
        RepositoryRemote pinned = repository.Remotes[1];
        Assert.Equal(s_gitHubRepository, pinned.HostedTarget!.Identity);

        Assert.False(repository.TryPinHostedRemote(pinned.CloneUrl, other, "acme/billing", s_gitHubRepository));
        Assert.False(repository.TryPinHostedRemote(pinned.CloneUrl, github, "acme/billing", new("github", "acme", "another-id")));
        Assert.Same(pinned, repository.Remotes[1]);

        var transferred = new RepositoryIdentity("github", "new-owner", "billing-id");
        Assert.True(repository.TryPinHostedRemote(new Uri("https://github.com/new-owner/invoicing.git"), github, "new-owner/invoicing", transferred));
        RepositoryRemote refreshed = repository.Remotes[1];
        Assert.Equal(new[] { local, refreshed }, repository.Remotes);
        Assert.Equal(pinned.Id, refreshed.Id);
        Assert.Equal("https://github.com/new-owner/invoicing.git", refreshed.CloneUrl.AbsoluteUri);
        Assert.Equal(("new-owner/invoicing", transferred), (refreshed.HostedTarget!.RepositoryLocator, refreshed.HostedTarget.Identity));

        var foreign = new ProviderConnection(Guid.NewGuid(), Guid.NewGuid(), RemoteProvider.GitHub, new Uri("https://github.com"));
        Assert.Throws<InvalidOperationException>(() => repository.TryPinHostedRemote(pinned.CloneUrl, foreign, "acme/billing", s_gitHubRepository));
    }

    [Fact]
    public void RestoreRemote_KeepsRetainedRemotesInOrderWithoutJudgingThemAgain()
    {
        var repository = new GitRepository(Guid.NewGuid(), Guid.NewGuid(), RepositoryOrigin.Local);
        var connection = Guid.NewGuid();
        var address = new Uri("https://github.com/acme/billing.git");

        RepositoryRemote first = repository.RestoreRemote(address, connection, "acme/billing", s_gitHubRepository);
        RepositoryRemote second = repository.RestoreRemote(address, connection, "acme/billing", s_gitHubRepository);

        Assert.Equal(new[] { first, second }, repository.Remotes);
        Assert.Equal(connection, second.HostedTarget!.ConnectionId);
        Assert.Throws<ArgumentException>(() => repository.RestoreRemote(address, connection));
        Assert.Throws<ArgumentException>(() => repository.RestoreRemote(address, connection, "acme/billing"));
        Assert.Throws<ArgumentException>(() => repository.RestoreRemote(address, null, null, s_gitHubRepository));
    }

    [Fact]
    public void HostedTarget_RejectsForeignConnectionsAndFileUrls()
    {
        var repository = new GitRepository(Guid.NewGuid(), Guid.NewGuid(), RepositoryOrigin.Local);
        var endpoint = new Uri("https://api.github.com");
        var foreign = new ProviderConnection(Guid.NewGuid(), Guid.NewGuid(), RemoteProvider.GitHub, endpoint);
        var own = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.GitHub, endpoint);

        Assert.Throws<InvalidOperationException>(() => repository.LinkHostedRemote(
            new Uri("https://github.com/acme/billing.git"), foreign, "acme/billing", s_gitHubRepository));
        Assert.Throws<ArgumentException>(() => repository.LinkHostedRemote(new Uri("file:///repos/billing.git"), own, "acme/billing", s_gitHubRepository));
        Assert.Throws<ArgumentException>(() => repository.LinkRemote(new Uri("https://user:password@example.com/billing.git")));
        Assert.Empty(repository.Remotes);
    }
}
