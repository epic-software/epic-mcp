using Epic.Labs.Findings.Persistence;
using Epic.Labs.Findings;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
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
public sealed class FindingsModule : IMcpModule, IMcpAppIntegration
{
    private string? appResourceUri;

    /// <inheritdoc/>
    public string Id => "findings";
    /// <inheritdoc/>
    public string AppHostModuleId => "workspace";
    /// <inheritdoc/>
    public void AttachToApp(string resourceUri) => appResourceUri = resourceUri;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        new("tool", "findings_register"), new("tool", FlagTools.RegisterName), new("tool", "findings_get"), new("tool", "findings_query"),
        new("resource", "findings_recent"), ..(appResourceUri is null ? [] : WorkspaceReviewTools.Features)];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("findings.register", "findings_register"), new("findings.read", "findings_get"), new("findings.query", "findings_query")];
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) =>
        ConfigureServices(services, EpicDatabase.ResolvePath());

    /// <summary>
    /// Binds one explicit database path to the module's short-lived contexts.
    /// </summary>
    internal static void ConfigureServices(IServiceCollection services, string databasePath)
    {
        services.AddFindingsPersistence(databasePath);
        services.AddSingleton(new FindingsDatabasePath(databasePath));
        services.AddSingleton<FindingService>();
        services.AddSingleton<IModuleActions, FindingActions>();
    }
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        server.WithTools<FindingTools>().WithTools<FlagTools>().WithResources<FindingTools>();
        if (appResourceUri is not null)
            WorkspaceReviewTools.Register(server, appResourceUri);
    }
    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            await EpicDatabaseMigrator.VerifyAsync(services.GetRequiredService<FindingsDatabasePath>().Value, EpicDatabaseFeature.Findings, cancellationToken);
        }
        catch (EpicDatabaseSchemaException error)
        {
            services.GetService<ILogger<FindingsModule>>()?.LogError("{Recovery}", error.Message);
            throw;
        }
    }

    private sealed record FindingsDatabasePath(string Value);
}
