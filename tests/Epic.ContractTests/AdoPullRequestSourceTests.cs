using Epic.Ado.Connector.PullRequests;
using Epic.Contracts;
using Epic.Domain.Reviews.PullRequest;
using Epic.Labs.Workspace.Persistence;
using Epic.Ports;
using Epic.Workspace.Package;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class AdoPullRequestSourceTests
{
    [Fact]
    public async Task Origin_RejectsOrdinaryFoldersBeforeGitCanInheritAParentRepository()
    {
        using var directory = new TemporaryDirectory();
        var origins = new GitCheckoutOriginReader();
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => origins.ReadAsync(directory.Path, CancellationToken.None));
        Assert.Contains("not a Git repository root", error.Message);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => origins.ReadAsync(directory.Path, new CancellationToken(true)));
    }

    [Fact]
    public async Task Origin_ReadsOnlyTheRegisteredGitRootWithoutConsumingHostInput()
    {
        using var directory = new TemporaryDirectory();
        var git = Path.Combine(directory.Path, ".git");
        Directory.CreateDirectory(Path.Combine(git, "objects"));
        Directory.CreateDirectory(Path.Combine(git, "refs"));
        await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), "ref: refs/heads/main\r\n");
        await File.WriteAllTextAsync(Path.Combine(git, "config"),
            "[core]\r\nrepositoryformatversion = 0\r\nbare = false\r\n[remote \"origin\"]\r\nurl = https://github.com/example/repository\r\n");
        var source = new AdoPullRequestSource(_ => throw new InvalidOperationException("Unsupported origins must not read Settings."),
            UnexpectedCredentials);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var origin = await new GitCheckoutOriginReader().ReadAsync(directory.Path, timeout.Token);
        Assert.Equal("https://github.com/example/repository", origin);
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => source.ListAsync(origin, timeout.Token));
        Assert.Contains("Azure DevOps origin remote", error.Message);
    }

    [Fact]
    public async Task Origin_RejectsAnotherOrganizationBeforeReadingCredentials()
    {
        var source = new AdoPullRequestSource(_ => new Uri("https://dev.azure.com/configured"), UnexpectedCredentials);
        const string origin = "https://dev.azure.com/other/Project/_git/Repository";

        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => source.ListAsync(origin, CancellationToken.None));

        Assert.Contains("organization differs from Settings", error.Message);
    }

    [Theory]
    [InlineData("number:0")]
    [InlineData("number:2147483648")]
    [InlineData("external:reviews/42")]
    public async Task AzureDevOps_RejectsUnsupportedReferencesBeforeAccessingProviderSettings(string reference)
    {
        var source = new AdoPullRequestSource(_ => throw new InvalidOperationException("Invalid references must not read Settings."),
            UnexpectedCredentials);
        var identity = new PullRequestIdentity(new("ado", "https://dev.azure.com/example", "repo"), reference);
        const string origin = "https://dev.azure.com/example/Project/_git/Repository";

        await Assert.ThrowsAsync<PullRequestAccessException>(() => source.ReadAsync(origin, identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => source.ReadDetailAsync(origin, identity, CancellationToken.None));
    }

    [Fact]
    public async Task WorkspacePackage_RoutesTheCheckoutToAnAdditionalProvider()
    {
        var registrations = new ServiceCollection();
        var provider = new AlternateProvider();
        registrations.AddSingleton<IRepositoryPullRequestProvider>(provider);
        new WorkspacePackage().ConfigureServices(registrations);
        using var services = registrations.BuildServiceProvider();
        var source = services.GetRequiredService<IRepositoryPullRequestSource>();
        var origin = AlternateProvider.Origin;

        var preview = Assert.Single(await source.ListAsync(origin, CancellationToken.None));
        Assert.Same(provider.Pull, preview.Observation);
        Assert.Equal("Provider description", preview.Description);
        Assert.Equal(preview, await source.ReadAsync(origin, provider.Pull.Identity, CancellationToken.None));
        var detail = await source.ReadDetailAsync(origin, provider.Pull.Identity, CancellationToken.None);
        Assert.Same(provider.Pull, detail.Observation);
        Assert.Equal(2, detail.Evidence.CommentCount);
        Assert.Equal("https://code.example.test/diff", Assert.Single(detail.Evidence.Changes).WebUrl);
    }

    [Theory]
    [InlineData(0, "No pull request provider")]
    [InlineData(2, "More than one pull request provider")]
    public async Task WorkspacePackage_RejectsOriginsWithoutOneProvider(int matches, string message)
    {
        var registrations = new ServiceCollection();
        for (var i = 0; i < matches; i++) registrations.AddSingleton<IRepositoryPullRequestProvider>(new AlternateProvider());
        new WorkspacePackage().ConfigureServices(registrations);
        using var services = registrations.BuildServiceProvider();
        var source = services.GetRequiredService<IRepositoryPullRequestSource>();

        var error = await Assert.ThrowsAsync<PullRequestAccessException>(async () =>
            await source.ListAsync(AlternateProvider.Origin, CancellationToken.None));
        Assert.Contains(message, error.Message);
    }

    private static string? UnexpectedCredentials() =>
        throw new InvalidOperationException("An untrusted origin must not read provider credentials.");

    private sealed class AlternateProvider : IRepositoryPullRequestProvider
    {
        internal const string Origin = "https://code.example.test/team/repo";
        internal PullRequest Pull { get; } = new(new("alternate", "team", "repo"), null, "reviews/42", null,
            "topic", "main", "Change", "Active", false, "Author", null, null, new Uri(Origin), DateTimeOffset.UnixEpoch);

        public bool Supports(string origin) => origin == Origin;

        public Task<IReadOnlyList<PullRequestPreview>> ListAsync(string origin, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PullRequestPreview>>([new(Pull, "Provider description")]);

        public Task<PullRequestPreview> ReadAsync(string origin, PullRequestIdentity identity, CancellationToken cancellationToken)
        {
            Assert.Equal(Pull.Identity, identity);
            return Task.FromResult(new PullRequestPreview(Pull, "Provider description"));
        }

        public Task<(PullRequest Observation, PullRequestEvidence Evidence)> ReadDetailAsync(string origin, PullRequestIdentity identity, CancellationToken cancellationToken)
        {
            Assert.Equal(Pull.Identity, identity);
            return Task.FromResult((Pull, new PullRequestEvidence("Author", "topic", "main", null, "Succeeded", [],
                [new("file.cs", "Edit", 1, 0, 0, "https://code.example.test/diff")], [], [], 0, 0, 2, null)));
        }
    }
}
