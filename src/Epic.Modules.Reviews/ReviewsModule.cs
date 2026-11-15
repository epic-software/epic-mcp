using Epic.Configuration;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Settings;
using Epic.Connectors.GitHub;
using Epic.Infra.Git;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Composition;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Reviews.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Owns Reviews module composition and lifecycle while application code consumes its own ports.
/// </summary>
public sealed class ReviewsModule : IMcpModule, IMcpAppIntegration
{
    /// <summary>
    /// Keeps selection and runtime identity tied to this module.
    /// </summary>
    public const string ModuleId = "reviews";

    private string? _appResourceUri;

    /// <inheritdoc />
    public string Id => ModuleId;
    /// <inheritdoc />
    public string AppHostModuleId => "workspace";
    /// <inheritdoc />
    public void AttachToApp(string resourceUri) => _appResourceUri = resourceUri;
    /// <inheritdoc />
    public IReadOnlyCollection<McpFeature> Features => [
        new("tool", "findings_register"), new("tool", FlagTools.RegisterName), new("tool", "findings_get"), new("tool", "findings_query"),
        new("resource", "findings_recent"), ..PullRequestReviewTools.Features, ..(_appResourceUri is null ? [] : ReviewTools.Features)];
    /// <inheritdoc />
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new(ReviewsActions.Register, "findings_register"), new(ReviewsActions.Read, "findings_get"), new(ReviewsActions.Query, "findings_query")];

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddReviewsCore(EpicDatabase.ResolvePath());
        services.AddSingleton<IModuleActions, FindingActions>();
        services.TryAddSingleton<IConfigurationStorage>(new SqliteSettingsStorageService(EpicDatabase.ResolvePath()));
        services.TryAddSingleton<IAdoSettingsService, AdoSettingsService>();
        services.AddSingleton<IConfigurationOwner>(provider => new AdoSettingsPageService(provider.GetRequiredService<IAdoSettingsService>(), ReadAdoToken));
        services.TryAddSingleton<IGitOriginQueryService, GitOriginQueryService>();
        services.TryAddSingleton(provider => AdoConnector.Create(
            cancellationToken => ReadAdoOrganizationAsync(provider, cancellationToken), ReadAdoToken,
            "Set EPIC_ADO_PAT on the Epic host with Azure DevOps code and work item read access.", provider.GetService<TimeProvider>()));
        services.TryAddKeyedSingleton<HttpClient>("github", (_, _) => new(GitHubConnector.CreateHttpHandler())
        {
            // The GitHub connector applies this to a whole operation, response body included.
            Timeout = TimeSpan.FromSeconds(100)
        });
        services.TryAddSingleton(provider => GitHubConnector.Create(
            provider.GetRequiredKeyedService<HttpClient>("github"), ReadGitHubToken,
            "Set EPIC_GITHUB_TOKEN on the Epic host with repository access.", provider.GetService<TimeProvider>()));
        services.AddSingleton(provider =>
        {
            AdoConnector ado = provider.GetRequiredService<AdoConnector>();
            return new PullRequestProviderRegistration(AdoConnector.Supports, ado.PullRequests, ado.Comments);
        });
        services.AddSingleton(provider =>
        {
            GitHubConnector github = provider.GetRequiredService<GitHubConnector>();
            return new PullRequestProviderRegistration(GitHubConnector.Supports, github.PullRequests, github.Comments);
        });
        services.TryAddSingleton<RoutingPullRequestServices>();
        services.TryAddSingleton<IPullRequestQueryService>(provider => provider.GetRequiredService<RoutingPullRequestServices>());
        services.TryAddSingleton<IPullRequestCommentService>(provider => provider.GetRequiredService<RoutingPullRequestServices>());
        services.TryAddKeyedSingleton<IRepositoryService>("github", (provider, _) => provider.GetRequiredService<GitHubConnector>().Repositories);
        services.TryAddKeyedSingleton<IRepositoryService>("ado", (provider, _) => provider.GetRequiredService<AdoConnector>().Repositories);
    }

    private static async ValueTask<Uri?> ReadAdoOrganizationAsync(IServiceProvider provider, CancellationToken cancellationToken) =>
        (await provider.GetRequiredService<IAdoSettingsService>().GetSettingsAsync(cancellationToken)).OrganizationUrl;

    private static string? ReadAdoToken() => Environment.GetEnvironmentVariable("EPIC_ADO_PAT");

    private static string? ReadGitHubToken() => Environment.GetEnvironmentVariable("EPIC_GITHUB_TOKEN");

    /// <inheritdoc />
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        server.WithTools<FindingTools>().WithTools<FlagTools>().WithResources<FindingTools>();
        PullRequestReviewTools.Register(server, _appResourceUri);
        if (_appResourceUri is not null)
        {
            ReviewTools.Register(server, _appResourceUri);
        }
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await SqliteSettingsSchemaService.VerifyReadyAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<ReviewsModule>>());
        await ReviewsPersistence.VerifySchemaAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<ReviewsModule>>());
    }
}
