using Epic.Domain.Labs;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "labs-workspace")]
public sealed class RepositoryRemoteTests
{
    [Fact]
    public void HostedTarget_CanBeSelectedIndependentlyOfThePrimaryCloneSource()
    {
        var repository = new GitRepository(Guid.NewGuid(), Guid.NewGuid(), RepositoryOrigin.Local);
        var local = repository.LinkRemote(new Uri("file:///repos/billing.git"));
        var github = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.GitHub, new Uri("https://api.github.com"));
        var azure = new ProviderConnection(Guid.NewGuid(), repository.OrganizationId, RemoteProvider.AzureDevOps, new Uri("https://dev.azure.com"));
        var hosted = repository.LinkHostedRemote(new Uri("https://github.com/acme/billing.git"), github, "acme/billing");
        var mirror = repository.LinkHostedRemote(new Uri("https://dev.azure.com/acme/platform/_git/billing"), azure, "platform/billing");

        Assert.Equal(RepositoryOrigin.Local, repository.Origin);
        Assert.Same(local, repository.PrimaryRemote);
        Assert.Null(local.HostedTarget);
        Assert.Equal(github.Id, hosted.HostedTarget!.ConnectionId);
        Assert.Equal("acme/billing", hosted.HostedTarget.RepositoryLocator);
        Assert.Equal(azure.Id, mirror.HostedTarget!.ConnectionId);
        Assert.Throws<InvalidOperationException>(() => repository.LinkHostedRemote(hosted.CloneUrl, github, "acme/billing"));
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
            new Uri("https://github.com/acme/billing.git"), foreign, "acme/billing"));
        Assert.Throws<ArgumentException>(() => repository.LinkHostedRemote(new Uri("file:///repos/billing.git"), own, "acme/billing"));
        Assert.Throws<ArgumentException>(() => repository.LinkRemote(new Uri("https://user:password@example.com/billing.git")));
        Assert.Empty(repository.Remotes);
    }
}
