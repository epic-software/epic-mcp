using Epic.Providers.Contracts.Git;
using Epic.Providers.Contracts.PullRequests;

using Epic.Ado.Connector.PullRequests;
using Epic.Infra.Git;
using Epic.Infra.Sql;
using Epic.Labs.Reviews;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Reviews.Package;

/// <summary>
/// Supplies provider access even when the Workspace module is not selected.
/// </summary>
public sealed class ReviewsPackage : IMcpModule, IMcpAppIntegration
{
    private readonly ReviewsModule reviews = new();

    /// <inheritdoc/>
    public string Id => reviews.Id;
    /// <inheritdoc/>
    public string AppHostModuleId => reviews.AppHostModuleId;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => reviews.Features;
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => reviews.Capabilities;
    /// <inheritdoc/>
    public void AttachToApp(string resourceUri) => reviews.AttachToApp(resourceUri);

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        reviews.ConfigureServices(services);
        var settings = new SettingsStore(EpicDatabase.ResolvePath());
        services.TryAddSingleton<IGitOriginQueryService, GitOriginQueryService>();
        services.AddSingleton<IPullRequestProviderQueryService>(_ => new AdoPullRequestQueryService(
            token => settings.Read(token).AzureDevOpsOrganizationUrl,
            () => Environment.GetEnvironmentVariable("EPIC_ADO_PAT")));
        services.TryAddSingleton<IPullRequestQueryService, RoutingPullRequestQueryService>();
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) => reviews.ConfigureMcp(server);
    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        reviews.InitializeAsync(services, cancellationToken);
}
