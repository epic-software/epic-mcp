using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Analysis;

/// <summary>
/// Contributes only this selected business module's explicit services and MCP primitives.
/// </summary>
/// <remarks>
/// Metadata accessors have no side effects. Configure methods run before provider construction; initialization completes before readiness. See IMcpModule for lifecycle and cancellation ownership.
/// </remarks>
public sealed class AnalysisModule : IMcpModule
{
    /// <inheritdoc/>
    public string Id => "analysis";
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        new("tool", "analysis_analyze_code"), new("tool", "analysis_get_result"),
        new("resource", "analysis_recent_results")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("analysis.analyze", "analysis_analyze_code"), new("analysis.result.read", "analysis_get_result")];
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<ICodeAnalyzerFactory, RoslynCodeAnalyzerFactory>();
        services.AddSingleton<AnalysisService>();
        services.AddSingleton<IModuleActions, AnalysisActions>();
    }
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<AnalysisTools>().WithResources<AnalysisTools>();
    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        // Exercise the adapter before readiness so a missing private engine fails startup.
        await services.GetRequiredService<ICodeAnalyzerFactory>().Create().AnalyzeAsync(new("class StartupProbe {}"), cancellationToken);
    }
}
