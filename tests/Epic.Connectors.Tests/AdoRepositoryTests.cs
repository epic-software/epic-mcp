using Epic.Connectors.Ado.Repositories;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins repository discovery: what it returns, and what it leaves unread until the organization is trusted.
/// </summary>
[Trait("Requirement", "repository-discovery")]
public sealed class AdoRepositoryTests
{
    /// <summary>
    /// Returns the provider's repository id and default branch, and null for a repository without branches.
    /// </summary>
    [Fact]
    public async Task Discovery_PreservesProviderIdentityAndEmptyRepositoryBranches()
    {
        using var git = new DiscoveryGit();
        using var cancellation = new CancellationTokenSource();
        IRepositoryService service = new RepositoryService(git);
        IReadOnlyList<RepositoryInfoDto> repositories = await service.ListAsync("Project", cancellation.Token);
        Assert.Equal("Project", git.Project);
        Assert.Equal(cancellation.Token, git.Signal);
        Assert.Equal(git.RepositoryId.ToString("D"), repositories[0].Id);
        Assert.Equal("main", repositories[0].DefaultBranch);
        Assert.Null(repositories[1].DefaultBranch);
    }

    /// <summary>
    /// Fails with a validation kind on an untrusted configured organization, before the token is read.
    /// </summary>
    [Fact]
    public async Task Discovery_RejectsUntrustedConfigurationBeforeCredentials()
    {
        var service = new RepositoryService(_ => ValueTask.FromResult<Uri?>(new("https://untrusted.example")),
            () => throw new InvalidOperationException("Credentials must remain unread."));
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListAsync("Project", CancellationToken.None));
        Assert.Equal(PullRequestFailureKind.Validation, error.Kind);
    }

    /// <summary>
    /// Honors a cancelled call before settings are read.
    /// </summary>
    [Fact]
    public async Task Discovery_PropagatesCancellationBeforeConfigurationAccess()
    {
        var service = new RepositoryService(_ => throw new InvalidOperationException("Configuration must remain unread."), () => null);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ListAsync("Project", new CancellationToken(true)));
    }

    /// <summary>
    /// Lets an <see cref="InvalidOperationException"/> from the client surface unchanged.
    /// </summary>
    [Fact]
    public async Task Discovery_DoesNotHideProgrammingErrorsAsProviderFailures()
    {
        using var git = new DiscoveryGit { Fail = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => new RepositoryService(git).ListAsync("Project", CancellationToken.None));
    }

    private sealed class DiscoveryGit() : GitHttpClient(new Uri("https://dev.azure.com/example"), new VssBasicCredential("", "test"))
    {
        internal Guid RepositoryId { get; } = Guid.NewGuid();
        internal string? Project { get; private set; }
        internal CancellationToken Signal { get; private set; }
        internal bool Fail { get; init; }

        public override Task<List<GitRepository>> GetRepositoriesAsync(string project, bool? includeLinks = null,
            bool? includeAllUrls = null, bool? includeHidden = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new InvalidOperationException("Programming error.");
            }

            Project = project;
            Signal = cancellationToken;
            return Task.FromResult(new List<GitRepository>
            {
                new() { Id = RepositoryId, Name = "main repository", DefaultBranch = "refs/heads/main", WebUrl = "https://dev.azure.com/example/Project/_git/main" },
                new() { Id = Guid.NewGuid(), Name = "empty repository", WebUrl = "https://dev.azure.com/example/Project/_git/empty" }
            });
        }
    }
}
