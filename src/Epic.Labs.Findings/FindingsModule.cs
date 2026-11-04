using Epic.Labs.Findings.Persistence;
using Microsoft.EntityFrameworkCore;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Labs.Findings;

/// <summary>
/// Contributes only this selected business module's explicit services and MCP primitives.
/// </summary>
/// <remarks>
/// Metadata accessors have no side effects. Configure methods run before provider construction; initialization completes before readiness. See IMcpModule for lifecycle and cancellation ownership.
/// </remarks>
public sealed class FindingsModule : IMcpModule
{
    /// <inheritdoc/>
    public string Id => "findings";
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        new("tool", "findings_register"), new("tool", "findings_get"), new("tool", "findings_query"),
        new("resource", "findings_recent")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("findings.register", "findings_register"), new("findings.read", "findings_get"), new("findings.query", "findings_query")];
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) =>
        ConfigureServices(services, FindingsDatabase.ResolvePath(Environment.GetEnvironmentVariable("EPIC_DATABASE")));

    /// <summary>
    /// Binds one explicit database path to the module's short-lived contexts.
    /// </summary>
    internal static void ConfigureServices(IServiceCollection services, string databasePath)
    {
        services.AddDbContextFactory<FindingsDbContext>(options => options.UseSqlite(FindingsDatabase.ConnectionString(databasePath)));
        services.AddSingleton<IFindingRepository, FindingSqlRepository>();
        services.AddSingleton<FindingService>();
        services.AddSingleton<IWorkspaceReviewCatalog, WorkspaceReviewCatalog>();
        services.AddSingleton<IWorkspaceFlagReview, WorkspaceFlagReview>();
        services.AddSingleton<IModuleActions, FindingActions>();
    }
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<FindingTools>().WithResources<FindingTools>();
    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            await services.GetRequiredService<IFindingRepository>().InitializeAsync(cancellationToken);
        }
        catch (LegacyFindingsDatabaseException error)
        {
            services.GetService<ILogger<FindingsModule>>()?.LogError("{Recovery}", error.Message);
            throw;
        }
    }
}
