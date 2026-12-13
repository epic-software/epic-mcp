using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Settings;
using Epic.Connectors.GitHub;
using Epic.Infra.Git;
using Epic.Mcp;
using Epic.Modules.Reviews;
using Epic.Modules.Workspace;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

[Property("Requirement", "labs-workspace-pull-requests")]
public sealed class PullRequestQueryServiceTests
{
    private ReviewsModule Sut { get; } = new ReviewsModule(NoDatabase.Path);

    [Test, Property("Requirement", "github-pull-requests")]
    public async Task ReviewsModule_RoutesGitHubWithoutReadingAzureDevOpsSettings()
    {
        // Arrange
        var registrations = new ServiceCollection();
        registrations.AddSingleton<IAdoSettingsService>(new ForbiddenAdoSettings());
        registrations.AddSingleton<IProviderCredentials>(new FixedProviderCredentials(() => null));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(registrations);
        Sut.ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();
        IPullRequestQueryService source = services.GetRequiredService<IPullRequestQueryService>();

        // Act
        Func<Task> act = () => source.ListActiveAsync("git@github.com:team/repo.git", CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
    }

    [Test, Property("Requirement", "github-pull-requests")]
    public async Task ReviewsModule_SharesOneGitHubConnectorBetweenItsServices()
    {
        // Arrange
        var registrations = new ServiceCollection();
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(registrations);
        Sut.ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();

        GitHubConnector connector = services.GetRequiredService<GitHubConnector>();

        // Act
        IEnumerable<PullRequestProviderRegistration> actual = services.GetServices<PullRequestProviderRegistration>().Where(registration => registration.HandlesOrigin("https://github.com/team/repo"));

        // Assert
        PullRequestProviderRegistration github = await Assert.That(actual).HasSingleItem();

        await Assert.That(github.Queries).IsSameReferenceAs(connector.PullRequests);
        await Assert.That(github.Comments).IsSameReferenceAs(connector.Comments);
        await Assert.That(services.GetRequiredKeyedService<IRepositoryService>("github")).IsSameReferenceAs(connector.Repositories);
    }

    [Test]
    public async Task Origin_RejectsOrdinaryFoldersBeforeGitCanInheritAParentRepository()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        var origins = new GitOriginQueryService();

        // Act
        Func<Task> act = () => origins.GetOriginAsync(directory.Path, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Message).Contains("not a Git repository root");
        await Assert.That(() => origins.GetOriginAsync(directory.Path, new CancellationToken(true))).Throws<OperationCanceledException>();
    }

    [Test]
    public async Task Origin_ReadsOnlyTheRegisteredGitRootWithoutConsumingHostInput(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        await GitOriginFixture.WriteAsync(directory.Path, "https://github.com/example/repository", cancellationToken);
        IPullRequestQueryService source = FixedProviderCredentials.CreateAdo(_ => throw new InvalidOperationException("Unsupported origins must not read Settings."),
            UnexpectedCredentials).PullRequests;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        // Act
        var origin = await new GitOriginQueryService().GetOriginAsync(directory.Path, timeout.Token);

        // Assert
        await Assert.That(origin).IsEqualTo("https://github.com/example/repository");
        PullRequestAccessException error = (await Assert.That(() => source.ListActiveAsync(origin, timeout.Token)).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Message).Contains("Azure DevOps origin remote");
    }

    [Test]
    public async Task Origin_RejectsAnotherOrganizationBeforeReadingCredentials()
    {
        // Arrange
        IPullRequestQueryService source = FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(new Uri("https://dev.azure.com/configured")), UnexpectedCredentials).PullRequests;
        const string origin = "https://dev.azure.com/other/Project/_git/Repository";

        // Act
        Func<Task> act = () => source.ListActiveAsync(origin, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Message).Contains("organization differs from Settings");
    }

    [Test]
    [Arguments("number:0")]
    [Arguments("number:2147483648")]
    [Arguments("external:reviews/42")]
    public async Task AzureDevOps_RejectsUnsupportedReferencesBeforeAccessingProviderSettings(string reference)
    {
        // Arrange
        IPullRequestQueryService source = FixedProviderCredentials.CreateAdo(_ => throw new InvalidOperationException("Invalid references must not read Settings."),
            UnexpectedCredentials).PullRequests;
        var identity = new PullRequestLocatorDto(new("ado", "https://dev.azure.com/example", "repo"), reference);
        const string origin = "https://dev.azure.com/example/Project/_git/Repository";

        // Act
        Func<Task> act = () => source.GetAsync(origin, identity, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() => source.GetDetailsAsync(origin, identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
    }

    [Test]
    public async Task ReviewsModule_RoutesTheCheckoutToAnAdditionalProvider()
    {
        // Arrange
        var registrations = new ServiceCollection();
        var provider = new AlternateProvider();
        registrations.AddSingleton(new PullRequestProviderRegistration(origin => origin == AlternateProvider.Origin, provider, provider));
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(registrations);
        Sut.ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();
        IPullRequestQueryService source = services.GetRequiredService<IPullRequestQueryService>();
        var origin = AlternateProvider.Origin;

        // Act
        IReadOnlyList<PullRequestPreviewDto> actual = await source.ListActiveAsync(origin, CancellationToken.None);

        // Assert
        PullRequestPreviewDto preview = await Assert.That(actual).HasSingleItem();
        await Assert.That(preview.Observation).IsSameReferenceAs(provider.Pull);
        await Assert.That(preview.Description).IsEqualTo("Provider description");
        await Assert.That(await source.GetAsync(origin, provider.Pull.Identity, CancellationToken.None)).IsEqualTo(preview);
        PullRequestDetailsDto detail = await source.GetDetailsAsync(origin, provider.Pull.Identity, CancellationToken.None);
        await Assert.That(detail.Observation).IsSameReferenceAs(provider.Pull);
        await Assert.That(detail.Evidence.CommentCount).IsEqualTo(2);
        await Assert.That((detail.Evidence.Changes.Single()).WebUrl).IsEqualTo("https://code.example.test/diff");

        IPullRequestCommentService comments = services.GetRequiredService<IPullRequestCommentService>();
        CommentReferenceDto created = await comments.PostAsync(origin, provider.Pull.Identity, "Comment", null, CancellationToken.None);
        CommentReferenceDto reply = await comments.ReplyAsync(origin, created, "Reply", CancellationToken.None);
        await comments.EditAsync(origin, reply, "Edit", CancellationToken.None);
        await comments.DeleteAsync(origin, reply, CancellationToken.None);
        await Assert.That(provider.Commands).IsEquivalentTo(new[] { "Comment", "Reply", "Edit", "Delete" }, CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(0, "No pull request provider")]
    [Arguments(2, "More than one pull request provider")]
    public async Task ReviewsModule_RejectsOriginsWithoutOneProvider(int matches, string message)
    {
        // Arrange
        var registrations = new ServiceCollection();
        var provider = new AlternateProvider();
        for (var i = 0; i < matches; i++)
        {
            registrations.AddSingleton(new PullRequestProviderRegistration(origin => origin == AlternateProvider.Origin, provider, provider));
        }

        new WorkspaceModule(NoDatabase.Path).ConfigureServices(registrations);
        Sut.ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();
        IPullRequestQueryService source = services.GetRequiredService<IPullRequestQueryService>();

        // Act
        Func<Task> act = () =>
            source.ListActiveAsync(AlternateProvider.Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Message).Contains(message);
        IPullRequestCommentService comments = services.GetRequiredService<IPullRequestCommentService>();
        var reference = new CommentReferenceDto(provider.Pull.Identity, CommentKind.General, "comment", "thread");
        await Assert.That(() => source.GetAsync(AlternateProvider.Origin, provider.Pull.Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() => source.GetDetailsAsync(AlternateProvider.Origin, provider.Pull.Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() => comments.PostAsync(AlternateProvider.Origin, provider.Pull.Identity, "Comment", null, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() => comments.ReplyAsync(AlternateProvider.Origin, reference, "Reply", CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() => comments.EditAsync(AlternateProvider.Origin, reference, "Edit", CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() => comments.DeleteAsync(AlternateProvider.Origin, reference, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(provider.Reads).IsEqualTo(0);
        await Assert.That(provider.Commands).IsEmpty();
    }

    [Test]
    public async Task WorkspaceModule_SuppliesProviderRegistrationsWithoutRegisteringReviewsRouters()
    {
        // Arrange
        var registrations = new ServiceCollection();
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(registrations);
        using ServiceProvider services = registrations.BuildServiceProvider();

        // Act
        IPullRequestQueryService? actual = services.GetService<IPullRequestQueryService>();

        // Assert
        await Assert.That(services.GetServices<PullRequestProviderRegistration>().Count()).IsEqualTo(2);
        await Assert.That(services.GetServices<IssueProviderRegistration>()).HasSingleItem();
        await Assert.That(actual).IsNull();
        await Assert.That(services.GetService<IPullRequestCommentService>()).IsNull();
        await Assert.That(services.GetService<IGitOriginQueryService>()).IsNull();
    }

    [Test]
    public async Task ReviewsModule_ResolvesBothRoutersWhenAnIssueFactoryRequiresPrQueries()
    {
        var registrations = new ServiceCollection();
        new WorkspaceModule(NoDatabase.Path).ConfigureServices(registrations);
        Sut.ConfigureServices(registrations);
        registrations.AddSingleton(provider =>
        {
            _ = provider.GetRequiredService<IPullRequestQueryService>();
            return new IssueProviderRegistration(_ => false, provider.GetRequiredService<GitHubConnector>().Issues);
        });
        using ServiceProvider services = registrations.BuildServiceProvider();

        await Assert.That(services.GetRequiredService<IPullRequestQueryService>()).IsNotNull();
        await Assert.That(services.GetRequiredService<Epic.Reviews.Contracts.Issues.IRepositoryIssueService>()).IsNotNull();
    }

    [Test]
    public async Task ReviewsModule_RequiresProviderRegistrationsDuringHostValidation()
    {
        var registrations = new ServiceCollection();
        Sut.ConfigureServices(registrations);

        AggregateException failure = (await Assert.That(() =>
            registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }))
            .ThrowsExactly<AggregateException>())!;
        await Assert.That(failure.ToString()).Contains(nameof(ReviewProviderAccess));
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

        public async Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            Reads++;
            await Assert.That(identity).IsEqualTo(Pull.Identity);
            return new PullRequestPreviewDto(Pull, "Provider description");
        }

        public async Task<PullRequestDetailsDto> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            Reads++;
            await Assert.That(identity).IsEqualTo(Pull.Identity);
            return new PullRequestDetailsDto(Pull, new PullRequestEvidenceDto("Author", "topic", "main", null, "Succeeded", [],
                [new("file.cs", "Edit", 1, 0, 0, "https://code.example.test/diff")], [], [], 0, 0, 2, null));
        }

        public async Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken)
        {
            await Assert.That(origin).IsEqualTo(Origin);
            await Assert.That(identity).IsEqualTo(Pull.Identity);
            Commands.Add(content);
            return new CommentReferenceDto(identity, CommentKind.General, "comment", "thread");
        }

        public async Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
        {
            await Assert.That(origin).IsEqualTo(Origin);
            await Assert.That(target.PullRequest).IsEqualTo(Pull.Identity);
            Commands.Add(content);
            return target with { CommentId = "reply" };
        }

        public async Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
        {
            await Assert.That(origin).IsEqualTo(Origin);
            await Assert.That(target.CommentId).IsEqualTo("reply");
            Commands.Add(content);
            return;
        }

        public async Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken)
        {
            await Assert.That(origin).IsEqualTo(Origin);
            await Assert.That(target.CommentId).IsEqualTo("reply");
            Commands.Add("Delete");
            return;
        }
    }
}
