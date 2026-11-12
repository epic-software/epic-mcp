using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Comments;
using Epic.Connectors.Ado.PullRequests;
using Epic.Connectors.Ado.Settings;
using Epic.Connectors.GitHub;
using Epic.Connectors.GitHub.Comments;
using Epic.Connectors.GitHub.PullRequests;
using Epic.Infra.Git;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Reviews.Data.Sql;
using Epic.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using AdoRepositoryService = Epic.Connectors.Ado.Repositories.RepositoryService;

namespace Epic.Modules.Reviews;

/// <summary>
/// Owns Reviews module composition and lifecycle while application code consumes its own ports.
/// </summary>
public sealed class ReviewsModule : IMcpModule, IMcpAppIntegration
{
    private string? appResourceUri;

    /// <inheritdoc />
    public string Id => "reviews";
    /// <inheritdoc />
    public string AppHostModuleId => "workspace";
    /// <inheritdoc />
    public void AttachToApp(string resourceUri) => appResourceUri = resourceUri;
    /// <inheritdoc />
    public IReadOnlyCollection<McpFeature> Features => [
        new("tool", "findings_register"), new("tool", FlagTools.RegisterName), new("tool", "findings_get"), new("tool", "findings_query"),
        new("resource", "findings_recent"), ..PullRequestReviewTools.Features, ..(appResourceUri is null ? [] : ReviewTools.Features)];
    /// <inheritdoc />
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("reviews.register", "findings_register"), new("reviews.read", "findings_get"), new("reviews.query", "findings_query")];

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddReviewsPersistence(EpicDatabase.ResolvePath());
        services.AddSingleton<FindingService>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IFlagDecisionService, FlagDecisionService>();
        services.AddSingleton<RepositoryPullRequests>();
        services.AddSingleton<PullRequestReviews>();
        services.AddSingleton<IModuleActions, FindingActions>();
        services.TryAddSingleton<IConfigurationStorage>(new SqliteSettingsStorageService(EpicDatabase.ResolvePath()));
        services.TryAddSingleton<IAdoSettingsService, AdoSettingsService>();
        services.AddSingleton<IConfigurationOwner>(provider => new AdoSettingsPageService(provider.GetRequiredService<IAdoSettingsService>(), () => Environment.GetEnvironmentVariable("EPIC_ADO_PAT")));
        services.TryAddSingleton<IGitOriginQueryService, GitOriginQueryService>();
        services.TryAddSingleton<AdoPullRequestQueryService>(provider => new(
            token => OrganizationAsync(provider, token), () => Environment.GetEnvironmentVariable("EPIC_ADO_PAT")));
        services.TryAddSingleton<AdoPullRequestCommentService>(provider => new(
            token => OrganizationAsync(provider, token), () => Environment.GetEnvironmentVariable("EPIC_ADO_PAT")));
        services.TryAddKeyedSingleton<HttpClient>("github", (_, _) => new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        }));
        services.TryAddSingleton<GitHubPullRequestQueryService>(provider => new(provider.GetRequiredKeyedService<HttpClient>("github"), ReadGitHubToken));
        services.TryAddSingleton<GitHubPullRequestCommentService>(provider => new(provider.GetRequiredKeyedService<HttpClient>("github"), ReadGitHubToken));
        services.AddSingleton(provider => new PullRequestProviderRegistration(origin => AdoRepositoryAddress.Parse(origin) is not null,
            provider.GetRequiredService<AdoPullRequestQueryService>(), provider.GetRequiredService<AdoPullRequestCommentService>()));
        services.AddSingleton(provider => new PullRequestProviderRegistration(origin => GitHubRepositoryAddress.Parse(origin) is not null,
            provider.GetRequiredService<GitHubPullRequestQueryService>(), provider.GetRequiredService<GitHubPullRequestCommentService>()));
        services.TryAddSingleton<RoutingPullRequestServices>();
        services.TryAddSingleton<IPullRequestQueryService>(provider => provider.GetRequiredService<RoutingPullRequestServices>());
        services.TryAddSingleton<IPullRequestCommentService>(provider => provider.GetRequiredService<RoutingPullRequestServices>());
        services.TryAddKeyedSingleton<IRepositoryService>("github", (provider, _) => new Epic.Connectors.GitHub.Repositories.RepositoryService(provider.GetRequiredKeyedService<HttpClient>("github"), ReadGitHubToken));
        services.TryAddKeyedSingleton<IRepositoryService>("ado", (provider, _) => new AdoRepositoryService(token => OrganizationAsync(provider, token), () => Environment.GetEnvironmentVariable("EPIC_ADO_PAT")));
    }

    private static async ValueTask<Uri?> OrganizationAsync(IServiceProvider provider, CancellationToken token) =>
        (await provider.GetRequiredService<IAdoSettingsService>().GetSettingsAsync(token)).AzureDevOpsOrganizationUrl;
    private static string? ReadGitHubToken() => Environment.GetEnvironmentVariable("EPIC_GITHUB_TOKEN");

    /// <inheritdoc />
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        server.WithTools<FindingTools>().WithTools<FlagTools>().WithResources<FindingTools>();
        PullRequestReviewTools.Register(server, appResourceUri);
        if (appResourceUri is not null) ReviewTools.Register(server, appResourceUri);
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await SqliteSettingsSchemaService.VerifyReadyAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<ReviewsModule>>());
        await ReviewsPersistence.VerifySchemaAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<ReviewsModule>>());
    }
}
