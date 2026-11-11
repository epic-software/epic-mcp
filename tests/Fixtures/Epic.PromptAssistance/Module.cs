using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.PromptAssistance;

public sealed class PromptAssistanceModule : IMcpModule
{
    public string Id => Environment.GetEnvironmentVariable("EPIC_FIXTURE") == "id" ? "wrong" : "prompt-assistance";
    public IReadOnlyCollection<McpFeature> Features => [new("tool",
        Environment.GetEnvironmentVariable("EPIC_FIXTURE") == "collision" ? "duplicate" : "prompt_wait")];
    public IReadOnlyCollection<ModuleCapability> Capabilities => [];
    public void ConfigureServices(IServiceCollection services)
    {
        if (Environment.GetEnvironmentVariable("EPIC_FIXTURE") == "registration") throw new InvalidOperationException("fixture");
        services.AddSingleton<ProbeLifetime>();
        if (Environment.GetEnvironmentVariable("EPIC_FIXTURE") == "scope")
        {
            services.AddScoped<ScopedProbe>();
            services.AddSingleton<InvalidSingleton>();
        }
    }
    public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<FixtureTools>();
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        _ = services.GetRequiredService<ProbeLifetime>();
        _ = PrivateLib.Probe.Version;
        if (Environment.GetEnvironmentVariable("EPIC_FIXTURE") == "initialize") throw new InvalidOperationException("fixture");
        cancellationToken.ThrowIfCancellationRequested();
        await ValueTask.CompletedTask;
    }
}
public sealed class ScopedProbe { }
public sealed class InvalidSingleton(ScopedProbe probe) { public ScopedProbe Probe { get; } = probe; }
public sealed class ProbeLifetime : IDisposable
{
    public void Dispose()
    {
        var path = Environment.GetEnvironmentVariable("EPIC_FIXTURE_DISPOSAL_FILE");
        if (path is not null) File.AppendAllText(path, "prompt-assistance\r\n");
    }
}
