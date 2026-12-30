using System.Net;
using System.Text;
using Epic.Connectors.Ado.Rest.Transport;
using Epic.Connectors.GitHub.Transport;
using Epic.Providers.Http;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Providers;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a host composes the hosted repository readers alone, as a custom host without the Azure DevOps
/// SDK does: one registration call, a pipeline and a plain transport for each provider, a credential source and a
/// clock. The Workspace module and the connector that holds the SDK take no part.
/// </summary>
[Property("Requirement", "provider-access-ownership")]
public sealed class HostedReaderCompositionTests
{
    private const string GitHubPipeline = "GitHub";
    private const string AdoPipeline = "AzureDevOps";

    private static readonly Guid s_workspace = Guid.Parse("20000000-0000-0000-0000-00000000000e");

    private static readonly WorkspaceProviderConnection s_gitHub = new(Guid.Parse("40000000-0000-0000-0000-0000000000e1"),
        s_workspace, "GitHub", new("https://github.com"));

    private static readonly WorkspaceProviderConnection s_ado = new(Guid.Parse("40000000-0000-0000-0000-0000000000e2"),
        s_workspace, "AzureDevOps", new("https://dev.azure.com/approved"));

    /// <summary>
    /// Reads a GitHub repository through the readers composed alone: the request leaves through the GitHub
    /// pipeline, for the API address of GitHub, with the token of GitHub.
    /// </summary>
    [Test]
    public async Task AddHostedRepositoryReaders_ComposedAlone_ReadsAGitHubRepository(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Pipeline, string Address, string? Authorization)>();
        await using ServiceProvider host = Compose(requests, withAzureDevOps: true, services => services.AddHostedRepositoryReaders());
        IWorkspaceHostedRepositoryDiscovery sut = host.GetRequiredService<IWorkspaceHostedRepositoryDiscovery>();

        // Act
        ResolvedHostedRepository[] repositories = await sut.ListAsync(s_gitHub, cancellationToken);

        // Assert
        await Assert.That(repositories.Select(repository => (repository.Identity.NativeRepositoryId, repository.Locator, repository.CloneUrl.AbsoluteUri)))
            .IsEquivalentTo(new[] { ("7", "Team/Ledger", "https://github.com/Team/Ledger.git") }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new (string, string, string?)[]
        {
            (GitHubPipeline, "https://api.github.com/user/repos?per_page=100&page=1", "Bearer github-fixture")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reads an Azure DevOps repository through the readers composed alone: the request leaves through the Azure
    /// DevOps pipeline, for the organization of the connection, with the token of Azure DevOps.
    /// </summary>
    [Test]
    public async Task AddHostedRepositoryReaders_ComposedAlone_ReadsAnAzureDevOpsRepository(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Pipeline, string Address, string? Authorization)>();
        await using ServiceProvider host = Compose(requests, withAzureDevOps: true, services => services.AddHostedRepositoryReaders());
        IWorkspaceHostedRepositoryDiscovery sut = host.GetRequiredService<IWorkspaceHostedRepositoryDiscovery>();

        // Act
        ResolvedHostedRepository[] repositories = await sut.ListAsync(s_ado, cancellationToken);

        // Assert
        await Assert.That(repositories.Select(repository => (repository.Identity.NativeRepositoryId, repository.Locator, repository.CloneUrl.AbsoluteUri)))
            .IsEquivalentTo(new[]
            {
                ("3b04d08b-106c-4709-8c53-027b3d855b11", "Finance/Books", "https://dev.azure.com/approved/Finance/_git/Books")
            }, CollectionOrdering.Matching);
        await Assert.That(requests).IsEquivalentTo(new (string, string, string?)[]
        {
            // The parameter is the Base64 text of ":ado-fixture".
            (AdoPipeline, "https://dev.azure.com/approved/_apis/git/repositories?api-version=7.1&includeHidden=false", "Basic OmFkby1maXh0dXJl")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Lets a host that reads GitHub only leave the Azure DevOps transport out: GitHub is read, and the first
    /// Azure DevOps read fails with the exception of the container, which names the missing transport, before
    /// anything is sent.
    /// </summary>
    [Test]
    public async Task AddHostedRepositoryReaders_WithoutTheAzureDevOpsTransport_ReadsGitHubAndFailsTheFirstAzureDevOpsRead(
        CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<(string Pipeline, string Address, string? Authorization)>();
        await using ServiceProvider host = Compose(requests, withAzureDevOps: false, services => services.AddHostedRepositoryReaders());
        IWorkspaceHostedRepositoryDiscovery sut = host.GetRequiredService<IWorkspaceHostedRepositoryDiscovery>();

        // Act
        ResolvedHostedRepository[] repositories = await sut.ListAsync(s_gitHub, cancellationToken);
        InvalidOperationException? failure = await Assert.That(() => sut.ListAsync(s_ado, cancellationToken))
            .ThrowsExactly<InvalidOperationException>();

        // Assert
        await Assert.That(repositories.Select(repository => repository.Locator)).IsEquivalentTo(["Team/Ledger"], CollectionOrdering.Matching);
        await Assert.That(failure!.Message).Contains(typeof(AdoRestTransport).FullName!);
        await Assert.That(requests.Select(request => request.Pipeline)).IsEquivalentTo([GitHubPipeline], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Registers the one reader behind each of its five interfaces, and no work item provider: a host that wants
    /// no work items gets none.
    /// </summary>
    [Test]
    public async Task AddHostedRepositoryReaders_RegistersTheReaderBehindItsInterfaces_AndNoWorkItemProvider()
    {
        // Arrange
        await using ServiceProvider host = Compose([], withAzureDevOps: true, services => services.AddHostedRepositoryReaders());

        // Act
        object[] readers =
        [
            host.GetRequiredService<IWorkspaceHostedRepositories>(),
            host.GetRequiredService<IWorkspaceHostedRepositoryLookup>(),
            host.GetRequiredService<IWorkspaceHostedRepositoryDiscovery>(),
            host.GetRequiredService<IWorkspaceHostedCommitReader>(),
            host.GetRequiredService<IWorkspaceHostedRepositoryResolver>()
        ];
        IWorkspaceWorkItemProvider? workItems = host.GetService<IWorkspaceWorkItemProvider>();

        // Assert
        await Assert.That(readers.Distinct(ReferenceEqualityComparer.Instance).Count()).IsEqualTo(1);
        await Assert.That(workItems).IsNull();
    }

    /// <summary>
    /// Keeps a registration that a host made first, for each of the four interfaces it may supply itself.
    /// </summary>
    [Test]
    public async Task AddHostedRepositoryReaders_AfterARegistrationOfTheHost_KeepsIt()
    {
        // Arrange
        HostedRepositoryReader repositories = Unused();
        HostedRepositoryReader lookup = Unused();
        HostedRepositoryReader discovery = Unused();
        HostedRepositoryReader commits = Unused();
        await using ServiceProvider host = Compose([], withAzureDevOps: true, services =>
        {
            services.AddSingleton<IWorkspaceHostedRepositories>(repositories);
            services.AddSingleton<IWorkspaceHostedRepositoryLookup>(lookup);
            services.AddSingleton<IWorkspaceHostedRepositoryDiscovery>(discovery);
            services.AddSingleton<IWorkspaceHostedCommitReader>(commits);
            services.AddHostedRepositoryReaders();
        });

        // Act
        IWorkspaceHostedRepositories keptRepositories = host.GetRequiredService<IWorkspaceHostedRepositories>();
        IWorkspaceHostedRepositoryLookup keptLookup = host.GetRequiredService<IWorkspaceHostedRepositoryLookup>();
        IWorkspaceHostedRepositoryDiscovery keptDiscovery = host.GetRequiredService<IWorkspaceHostedRepositoryDiscovery>();
        IWorkspaceHostedCommitReader keptCommits = host.GetRequiredService<IWorkspaceHostedCommitReader>();

        // Assert
        await Assert.That(keptRepositories).IsSameReferenceAs(repositories);
        await Assert.That(keptLookup).IsSameReferenceAs(lookup);
        await Assert.That(keptDiscovery).IsSameReferenceAs(discovery);
        await Assert.That(keptCommits).IsSameReferenceAs(commits);
    }

    /// <summary>
    /// Keeps the wider registration whole: it adds the work item provider to the same readers.
    /// </summary>
    [Test]
    public async Task AddWorkspaceProviders_RegistersTheReadersAndTheWorkItemProvider()
    {
        // Arrange
        await using ServiceProvider host = Compose([], withAzureDevOps: true, services => services.AddWorkspaceProviders());

        // Act
        object[] readers =
        [
            host.GetRequiredService<IWorkspaceHostedRepositories>(),
            host.GetRequiredService<IWorkspaceHostedRepositoryLookup>(),
            host.GetRequiredService<IWorkspaceHostedRepositoryDiscovery>(),
            host.GetRequiredService<IWorkspaceHostedCommitReader>(),
            host.GetRequiredService<IWorkspaceHostedRepositoryResolver>()
        ];
        IWorkspaceWorkItemProvider? workItems = host.GetService<IWorkspaceWorkItemProvider>();

        // Assert
        await Assert.That(readers.Distinct(ReferenceEqualityComparer.Instance).Count()).IsEqualTo(1);
        await Assert.That(workItems).IsNotNull();
    }

    /// <summary>
    /// Builds a reader of the host's own that is told apart by its reference and never reads.
    /// </summary>
    private static HostedRepositoryReader Unused() => new(
        () => throw new InvalidOperationException("The reader of the host is not read."),
        () => throw new InvalidOperationException("The reader of the host is not read."));

    /// <summary>
    /// Composes a host the way the provider documentation shows it for a custom host: a clock, a credential
    /// source, one pipeline and one plain transport for each provider, and the registration under test.
    /// </summary>
    /// <param name="requests">Receives every request with the pipeline it left through.</param>
    /// <param name="withAzureDevOps">False to leave the Azure DevOps pipeline and transport out.</param>
    /// <param name="register">The registration under test.</param>
    private static ServiceProvider Compose(List<(string Pipeline, string Address, string? Authorization)> requests, bool withAzureDevOps,
        Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IProviderCredentials>(new ProviderCredentials(
            $"{s_workspace:D}=https://github.com,{s_workspace:D}=https://dev.azure.com/approved",
            variable => variable switch
            {
                "EPIC_GITHUB_TOKEN" => "github-fixture",
                "EPIC_ADO_PAT" => "ado-fixture",
                _ => null
            }));

        // The container owns each pipeline, and the pipeline owns its in-memory endpoint.
        services.AddKeyedSingleton(ProviderEndpoint.GitHub, (provider, _) => new ProviderPipeline(ProviderEndpoint.GitHub,
            Endpoint(GitHubPipeline, requests, """[{"id":7,"name":"Ledger","owner":{"login":"Team"}}]"""),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new GitHubTransport(
            provider.GetRequiredKeyedService<ProviderPipeline>(ProviderEndpoint.GitHub), provider.GetRequiredService<TimeProvider>()));
        if (withAzureDevOps)
        {
            services.AddKeyedSingleton(ProviderEndpoint.AzureDevOps, (provider, _) => new ProviderPipeline(ProviderEndpoint.AzureDevOps,
                Endpoint(AdoPipeline, requests,
                    """{"value":[{"id":"3b04d08b-106c-4709-8c53-027b3d855b11","name":"Books","project":{"name":"Finance"}}]}"""),
                provider.GetRequiredService<TimeProvider>()));
            services.AddSingleton(provider => new AdoRestTransport(
                provider.GetRequiredKeyedService<ProviderPipeline>(ProviderEndpoint.AzureDevOps), provider.GetRequiredService<TimeProvider>()));
        }

        register(services);
        return services.BuildServiceProvider();
    }

    private static DesignerProviderTests.CallbackHandler Endpoint(string pipeline,
        List<(string Pipeline, string Address, string? Authorization)> requests, string json) => new(request =>
        {
            requests.Add((pipeline, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        });
}
