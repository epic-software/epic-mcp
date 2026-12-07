using Epic.Infra.Git;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Reviews.Composition;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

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

    private const string AppHost = "workspace";
    private const string Tool = "tool";
    private const string Resource = "resource";

    private string? _appResourceUri;

    /// <inheritdoc />
    public string Id => ModuleId;

    /// <inheritdoc />
    public string AppHostModuleId => AppHost;

    /// <inheritdoc />
    public IReadOnlyCollection<McpFeature> Features =>
    [
        new(Tool, FindingTools.RegisterName),
        new(Tool, FlagTools.RegisterName),
        new(Tool, FindingTools.GetName),
        new(Tool, FindingTools.QueryName),
        new(Resource, FindingTools.RecentName),
        .. PullRequestReviewTools.Features,
        .. _appResourceUri is null ? [] : ReviewTools.Features
    ];

    /// <inheritdoc />
    public IReadOnlyCollection<ModuleCapability> Capabilities =>
    [
        new(ReviewsActions.Register, FindingTools.RegisterName),
        new(ReviewsActions.Read, FindingTools.GetName),
        new(ReviewsActions.Query, FindingTools.QueryName)
    ];

    /// <inheritdoc />
    public void AttachToApp(string resourceUri) => _appResourceUri = resourceUri;

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        var storage = new ReviewsStorageOptions(EpicDatabase.ResolvePath());
        services.AddSingleton(storage);
        services.AddReviewsCore(storage.DatabasePath);
        services.AddSingleton<IModuleActions, FindingActions>();
        services.TryAddSingleton<IDecisionActor, HostAccountDecisionActor>();
        services.TryAddSingleton<IGitOriginQueryService, GitOriginQueryService>();
        services.TryAddSingleton<ReviewProviderDependency>();
        services.TryAddSingleton<RoutingPullRequestServices>();
        services.TryAddSingleton<IPullRequestQueryService>(provider => provider.GetRequiredService<RoutingPullRequestServices>());
        services.TryAddSingleton<IPullRequestCommentService>(provider => provider.GetRequiredService<RoutingPullRequestServices>());
        services.TryAddSingleton<IRepositoryIssueService, RoutingRepositoryIssueService>();
    }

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
        _ = services.GetRequiredService<ReviewProviderDependency>();
        string databasePath = services.GetRequiredService<ReviewsStorageOptions>().DatabasePath;
        ILogger<ReviewsModule>? logger = services.GetService<ILogger<ReviewsModule>>();
        await SqliteSettingsSchemaService.VerifyReadyAsync(databasePath, cancellationToken, logger);
        await ReviewsPersistence.VerifySchemaAsync(databasePath, cancellationToken, logger);
    }
}

/// <summary>
/// Carries the database file the module was composed against from registration to initialization.
/// </summary>
/// <param name="DatabasePath">The absolute SQLite database file path, resolved once.</param>
internal sealed record ReviewsStorageOptions(string DatabasePath);

/// <summary>
/// Validates that Reviews was composed with provider access without activating provider factories.
/// </summary>
internal sealed class ReviewProviderDependency
{
    /// <summary>
    /// Requires the readiness marker supplied by the owning module.
    /// </summary>
    public ReviewProviderDependency(ReviewProviderAccess access) => ArgumentNullException.ThrowIfNull(access);
}
