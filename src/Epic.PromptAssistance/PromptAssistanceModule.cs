using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.PromptAssistance;

/// <summary>
/// Contributes only this selected business module's explicit services and MCP primitives.
/// </summary>
/// <remarks>
/// Metadata accessors have no side effects. Configure methods run before provider construction; initialization completes before readiness. See IMcpModule for lifecycle and cancellation ownership.
/// </remarks>
public sealed class PromptAssistanceModule : IMcpModule
{
    /// <inheritdoc/>
    public string Id => "prompt-assistance";
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        new("tool", "prompt_select_instruction"), new("tool", "prompt_evaluate"), new("tool", "prompt_efficiency_metrics"),
        new("resource", "prompt_metrics"), new("prompt", "prompt_improve")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("prompt.select-instruction", "prompt_select_instruction"), new("prompt.evaluate", "prompt_evaluate"),
        new("prompt.metrics.read", "prompt_efficiency_metrics"), new("prompt.improve", "prompt_improve")];
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<PromptService>();
        services.AddSingleton<IPromptEvaluator>(provider => provider.GetRequiredService<PromptService>());
        services.AddSingleton<IModuleActions, PromptActions>();
    }
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<PromptTools>().WithResources<PromptTools>().WithPrompts<PromptTools>();
    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = services.GetRequiredService<IPromptEvaluator>();
        return ValueTask.CompletedTask;
    }
}
