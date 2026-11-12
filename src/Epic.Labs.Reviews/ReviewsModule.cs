using Epic.Labs.Reviews.Persistence;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Labs.Reviews;

/// <summary>
/// Contributes only this selected business module's explicit services and MCP primitives.
/// </summary>
/// <remarks>
/// Metadata accessors have no side effects. Configure methods run before provider construction; initialization completes before readiness. See IMcpModule for lifecycle and cancellation ownership.
/// </remarks>
public sealed class ReviewsModule : IMcpModule, IMcpAppIntegration
{
    private string? appResourceUri;

    /// <inheritdoc/>
    public string Id => "reviews";
    /// <inheritdoc/>
    public string AppHostModuleId => "workspace";
    /// <inheritdoc/>
    public void AttachToApp(string resourceUri) => appResourceUri = resourceUri;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        new("tool", "findings_register"), new("tool", FlagTools.RegisterName), new("tool", "findings_get"), new("tool", "findings_query"),
        new("resource", "findings_recent"), ..PullRequestReviewTools.Features, ..(appResourceUri is null ? [] : WorkspaceReviewTools.Features)];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("reviews.register", "findings_register"), new("reviews.read", "findings_get"), new("reviews.query", "findings_query")];
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) =>
        ConfigureServices(services, EpicDatabase.ResolvePath());

    /// <summary>
    /// Binds one explicit database path to the module's short-lived contexts.
    /// </summary>
    internal static void ConfigureServices(IServiceCollection services, string databasePath)
    {
        services.AddReviewsPersistence(databasePath);
        services.AddSingleton(new ReviewsDatabasePath(databasePath));
        services.AddSingleton<FindingService>();
        services.AddSingleton<RepositoryPullRequests>();
        services.AddSingleton<PullRequestReviews>();
        services.AddSingleton<IModuleActions, FindingActions>();
    }
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        server.WithTools<FindingTools>().WithTools<FlagTools>().WithResources<FindingTools>();
        PullRequestReviewTools.Register(server, appResourceUri);
        if (appResourceUri is not null)
            WorkspaceReviewTools.Register(server, appResourceUri);
    }
    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            await EpicDatabaseMigrator.VerifyAsync(services.GetRequiredService<ReviewsDatabasePath>().Value, EpicDatabaseFeature.Reviews, cancellationToken);
        }
        catch (EpicDatabaseSchemaException error)
        {
            services.GetService<ILogger<ReviewsModule>>()?.LogError("{Recovery}", error.Message);
            throw;
        }
    }

    private sealed record ReviewsDatabasePath(string Value);
}
