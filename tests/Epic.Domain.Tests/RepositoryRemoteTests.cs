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
