using Epic.Connectors.Ado.PullRequests;
using Epic.Connectors.Ado.Settings;
using Epic.Connectors.GitHub;
using Epic.Infra.Git;
using Epic.Mcp;
using Epic.Modules.Reviews;
using Epic.Modules.Workspace;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class PullRequestQueryServiceTests
{
    [Fact, Trait("Requirement", "github-pull-requests")]
    public async Task ReviewsModule_RoutesGitHubWithoutReadingAzureDevOpsSettings()
    {
        var registrations = new ServiceCollection();
        using var http = new HttpClient();
        registrations.AddSingleton<IAdoSettingsService>(new ForbiddenAdoSettings());
        registrations.AddSingleton(GitHubConnector.Create(http, () => null));
        new ReviewsModule().ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();
        IPullRequestQueryService source = services.GetRequiredService<IPullRequestQueryService>();
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => source.ListActiveAsync("git@github.com:team/repo.git", CancellationToken.None));
        Assert.Equal(PullRequestFailureKind.MissingCredentials, error.Kind);
    }

    [Fact, Trait("Requirement", "github-pull-requests")]
    public void ReviewsModule_SharesOneGitHubConnectorBetweenItsServices()
    {
        var registrations = new ServiceCollection();
        new ReviewsModule().ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();

        GitHubConnector connector = services.GetRequiredService<GitHubConnector>();
        PullRequestProviderRegistration github = Assert.Single(services.GetServices<PullRequestProviderRegistration>(),
            registration => registration.HandlesOrigin("https://github.com/team/repo"));

        Assert.Same(connector.PullRequests, github.Queries);
        Assert.Same(connector.Comments, github.Comments);
        Assert.Same(connector.Repositories, services.GetRequiredKeyedService<IRepositoryService>("github"));
    }

    [Fact]
    public async Task Origin_RejectsOrdinaryFoldersBeforeGitCanInheritAParentRepository()
    {
        using var directory = new TemporaryDirectory();
        var origins = new GitOriginQueryService();
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => origins.GetOriginAsync(directory.Path, CancellationToken.None));
        Assert.Contains("not a Git repository root", error.Message);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => origins.GetOriginAsync(directory.Path, new CancellationToken(true)));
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
        var source = new AdoPullRequestQueryService(_ => throw new InvalidOperationException("Unsupported origins must not read Settings."),
            UnexpectedCredentials);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var origin = await new GitOriginQueryService().GetOriginAsync(directory.Path, timeout.Token);
        Assert.Equal("https://github.com/example/repository", origin);
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => source.ListActiveAsync(origin, timeout.Token));
        Assert.Contains("Azure DevOps origin remote", error.Message);
    }

    [Fact]
    public async Task Origin_RejectsAnotherOrganizationBeforeReadingCredentials()
    {
        var source = new AdoPullRequestQueryService(_ => ValueTask.FromResult<Uri?>(new Uri("https://dev.azure.com/configured")), UnexpectedCredentials);
        const string origin = "https://dev.azure.com/other/Project/_git/Repository";

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => source.ListActiveAsync(origin, CancellationToken.None));

        Assert.Contains("organization differs from Settings", error.Message);
    }

    [Theory]
    [InlineData("number:0")]
    [InlineData("number:2147483648")]
    [InlineData("external:reviews/42")]
    public async Task AzureDevOps_RejectsUnsupportedReferencesBeforeAccessingProviderSettings(string reference)
    {
        var source = new AdoPullRequestQueryService(_ => throw new InvalidOperationException("Invalid references must not read Settings."),
            UnexpectedCredentials);
        var identity = new PullRequestLocatorDto(new("ado", "https://dev.azure.com/example", "repo"), reference);
        const string origin = "https://dev.azure.com/example/Project/_git/Repository";

        await Assert.ThrowsAsync<PullRequestAccessException>(() => source.GetAsync(origin, identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => source.GetDetailsAsync(origin, identity, CancellationToken.None));
    }

    [Fact]
    public async Task ReviewsModule_RoutesTheCheckoutToAnAdditionalProvider()
    {
        var registrations = new ServiceCollection();
        var provider = new AlternateProvider();
        registrations.AddSingleton(new PullRequestProviderRegistration(origin => origin == AlternateProvider.Origin, provider, provider));
        new ReviewsModule().ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();
        IPullRequestQueryService source = services.GetRequiredService<IPullRequestQueryService>();
        var origin = AlternateProvider.Origin;

        PullRequestPreviewDto preview = Assert.Single(await source.ListActiveAsync(origin, CancellationToken.None));
        Assert.Same(provider.Pull, preview.Observation);
        Assert.Equal("Provider description", preview.Description);
        Assert.Equal(preview, await source.GetAsync(origin, provider.Pull.Identity, CancellationToken.None));
        (PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence) detail = await source.GetDetailsAsync(origin, provider.Pull.Identity, CancellationToken.None);
        Assert.Same(provider.Pull, detail.Observation);
        Assert.Equal(2, detail.Evidence.CommentCount);
        Assert.Equal("https://code.example.test/diff", Assert.Single(detail.Evidence.Changes).WebUrl);

        IPullRequestCommentService comments = services.GetRequiredService<IPullRequestCommentService>();
        CommentReferenceDto created = await comments.PostAsync(origin, provider.Pull.Identity, "Comment", null, CancellationToken.None);
        CommentReferenceDto reply = await comments.ReplyAsync(origin, created, "Reply", CancellationToken.None);
        await comments.EditAsync(origin, reply, "Edit", CancellationToken.None);
        await comments.DeleteAsync(origin, reply, CancellationToken.None);
        Assert.Equal(new[] { "Comment", "Reply", "Edit", "Delete" }, provider.Commands);
    }

    [Theory]
    [InlineData(0, "No pull request provider")]
    [InlineData(2, "More than one pull request provider")]
    public async Task ReviewsModule_RejectsOriginsWithoutOneProvider(int matches, string message)
    {
        var registrations = new ServiceCollection();
        var provider = new AlternateProvider();
        for (var i = 0; i < matches; i++)
        {
            registrations.AddSingleton(new PullRequestProviderRegistration(origin => origin == AlternateProvider.Origin, provider, provider));
        }

        new ReviewsModule().ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();
        IPullRequestQueryService source = services.GetRequiredService<IPullRequestQueryService>();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(async () =>
            await source.ListActiveAsync(AlternateProvider.Origin, CancellationToken.None));
        Assert.Contains(message, error.Message);
        IPullRequestCommentService comments = services.GetRequiredService<IPullRequestCommentService>();
        var reference = new CommentReferenceDto(provider.Pull.Identity, CommentKind.General, "comment", "thread");
        await Assert.ThrowsAsync<PullRequestAccessException>(() => source.GetAsync(AlternateProvider.Origin, provider.Pull.Identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => source.GetDetailsAsync(AlternateProvider.Origin, provider.Pull.Identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => comments.PostAsync(AlternateProvider.Origin, provider.Pull.Identity, "Comment", null, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => comments.ReplyAsync(AlternateProvider.Origin, reference, "Reply", CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => comments.EditAsync(AlternateProvider.Origin, reference, "Edit", CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => comments.DeleteAsync(AlternateProvider.Origin, reference, CancellationToken.None));
        Assert.Equal(0, provider.Reads);
        Assert.Empty(provider.Commands);
    }

    [Fact]
    public void WorkspaceModule_DoesNotRegisterPullRequestProvidersOrOriginReaders()
    {
        var registrations = new ServiceCollection();
        new WorkspaceModule().ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();
        Assert.Null(services.GetService<IPullRequestQueryService>());
        Assert.Null(services.GetService<IPullRequestCommentService>());
        Assert.Null(services.GetService<IGitOriginQueryService>());
    }

    private static string? UnexpectedCredentials() =>
        throw new InvalidOperationException("An untrusted origin must not read provider credentials.");

    private sealed class ForbiddenAdoSettings : IAdoSettingsService
    {
        public ValueTask<AdoSettings> GetSettingsAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("GitHub must not read Azure DevOps settings.");

        public ValueTask<AdoSettings> SaveSettingsAsync(Uri? organizationUrl, string commentWritingStyle, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("GitHub must not change Azure DevOps settings.");
    }

    private sealed class AlternateProvider : IPullRequestQueryService, IPullRequestCommentService
    {
        internal const string Origin = "https://code.example.test/team/repo";
        internal PullRequestSnapshotDto Pull { get; } = new(new("alternate", "team", "repo"), null, "reviews/42", null,
            "topic", "main", "Change", "Active", false, "Author", null, null, new Uri(Origin), DateTimeOffset.UnixEpoch);

        internal int Reads { get; private set; }
        internal List<string> Commands { get; } = [];

        public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<PullRequestPreviewDto>>([new(Pull, "Provider description")]);
        }

        public Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            Reads++;
            Assert.Equal(Pull.Identity, identity);
            return Task.FromResult(new PullRequestPreviewDto(Pull, "Provider description"));
        }

        public Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            Reads++;
            Assert.Equal(Pull.Identity, identity);
            return Task.FromResult((Pull, new PullRequestEvidenceDto("Author", "topic", "main", null, "Succeeded", [],
                [new("file.cs", "Edit", 1, 0, 0, "https://code.example.test/diff")], [], [], 0, 0, 2, null)));
        }

        public Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin, origin);
            Assert.Equal(Pull.Identity, identity);
            Commands.Add(content);
            return Task.FromResult(new CommentReferenceDto(identity, CommentKind.General, "comment", "thread"));
        }

        public Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin, origin);
            Assert.Equal(Pull.Identity, target.PullRequest);
            Commands.Add(content);
            return Task.FromResult(target with { CommentId = "reply" });
        }

        public Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin, origin);
            Assert.Equal("reply", target.CommentId);
            Commands.Add(content);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin, origin);
            Assert.Equal("reply", target.CommentId);
            Commands.Add("Delete");
            return Task.CompletedTask;
        }
    }
}
