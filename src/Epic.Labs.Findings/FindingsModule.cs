using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;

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
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IFindingRepository>(_ => new SqliteFindingRepository(
            Environment.GetEnvironmentVariable("MCP_FINDINGS_DATABASE") ?? Path.Combine(AppContext.BaseDirectory, "data", "findings.db")));
        services.AddSingleton<FindingService>();
        services.AddSingleton<IModuleActions, FindingActions>();
    }
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<FindingTools>().WithResources<FindingTools>();
    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<IFindingRepository>().InitializeAsync(cancellationToken);
}
