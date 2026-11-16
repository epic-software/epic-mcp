using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Epic.CompositionHost;

/// <summary>
/// Exercises lifecycle failures without adding runtime configuration hooks to shipped modules.
/// </summary>
internal sealed class ProbeModule(string id) : IMcpModule
{
    private static string? Mode => Environment.GetEnvironmentVariable("EPIC_FIXTURE");

    /// <inheritdoc/>
    public string Id => Mode == "id" ? "wrong" : id;

    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features =>
        [new("tool", Mode == "collision" ? "duplicate" : id == "reviews" ? "findings_wait" : "index_wait")];

    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        if (Mode == "registration-cancel")
        {
            throw new OperationCanceledException();
        }
        if (Mode == "registration")
        {
            throw new InvalidOperationException("Fixture registration failure.");
        }
        services.AddKeyedSingleton<ProbeLifetime>(id, (_, _) => new ProbeLifetime(id));
        if (Mode == "scope")
        {
            services.AddScoped<ScopedProbe>();
            services.AddSingleton<InvalidSingleton>();
        }
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        if (Mode == "mcp-cancel")
        {
            throw new OperationCanceledException();
        }
        if (id == "reviews")
        {
            server.WithTools<ReviewProbeTools>();
        }
        else
        {
            server.WithTools<IndexProbeTools>();
        }
    }

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        _ = services.GetRequiredKeyedService<ProbeLifetime>(id);
        cancellationToken.ThrowIfCancellationRequested();
        if (Mode == "initialize")
        {
            throw new InvalidOperationException("Fixture initialization failure.");
        }
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Makes provider disposal visible after a process stops.
/// </summary>
internal sealed class ProbeLifetime(string id) : IDisposable
{
    /// <inheritdoc/>
    public void Dispose()
    {
        string? path = Environment.GetEnvironmentVariable("EPIC_FIXTURE_DISPOSAL_FILE");
        if (path is not null)
        {
            File.AppendAllText(path, id + "\r\n");
        }
    }
}

/// <summary>
/// Supplies the scoped dependency used by the invalid singleton fixture.
/// </summary>
internal sealed class ScopedProbe;

/// <summary>
/// Makes scope validation fail before readiness.
/// </summary>
/// <param name="probe">The deliberately invalid scoped dependency.</param>
internal sealed class InvalidSingleton(ScopedProbe probe)
{
    /// <summary>
    /// Retains the dependency so the constructor is not optimized away.
    /// </summary>
    public ScopedProbe Probe { get; } = probe;
}

/// <summary>
/// Offers a cancellable request through the Reviews fixture.
/// </summary>
[McpServerToolType]
public sealed class ReviewProbeTools
{
    /// <summary>
    /// Keeps a request active until cancellation arrives.
    /// </summary>
    [McpServerTool(Name = "findings_wait")]
    public static Task<string> WaitAsync(CancellationToken cancellationToken) => ProbeWait.RunAsync(cancellationToken);
}

/// <summary>
/// Offers a cancellable request through the Index fixture.
/// </summary>
[McpServerToolType]
public sealed class IndexProbeTools
{
    /// <summary>
    /// Keeps a request active until cancellation arrives.
    /// </summary>
    [McpServerTool(Name = "index_wait")]
    public static Task<string> WaitAsync(CancellationToken cancellationToken) => ProbeWait.RunAsync(cancellationToken);
}

/// <summary>
/// Shares cancellation evidence between fixture tools.
/// </summary>
internal static class ProbeWait
{
    /// <summary>
    /// Records when the SDK propagates cancellation to a running operation.
    /// </summary>
    internal static async Task<string> RunAsync(CancellationToken token)
    {
        string? path = Environment.GetEnvironmentVariable("EPIC_FIXTURE_CANCELLATION_FILE");
        if (path is not null)
        {
            await File.AppendAllTextAsync(path, "started\r\n", CancellationToken.None);
        }
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return "done";
        }
        catch (OperationCanceledException)
        {
            if (path is not null)
            {
                await File.AppendAllTextAsync(path, "cancelled\r\n", CancellationToken.None);
            }
            throw;
        }
    }
}
