using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Epic.Mcp.Hosting;

/// <summary>
/// Takes composed modules through registration and initialization, in the order and with the failure codes every
/// Epic host shares.
/// </summary>
public static class ModuleLifecycle
{
    /// <summary>
    /// Lets each module register its services and its MCP primitives, in composition order.
    /// </summary>
    /// <param name="modules">Composed modules, dependencies before consumers.</param>
    /// <param name="services">Host-owned collection, before the provider is built.</param>
    /// <param name="server">Host-owned SDK builder.</param>
    /// <param name="registry">Receives the number of service descriptors each module added.</param>
    /// <exception cref="ModuleException">MOD020 when a module fails to register; the original failure is kept.</exception>
    public static void Register(IReadOnlyList<IMcpModule> modules, IServiceCollection services, IMcpServerBuilder server, CapabilityRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(registry);
        foreach (IMcpModule module in modules)
        {
            try
            {
                int before = services.Count;
                module.ConfigureServices(services);
                registry.ServiceRegistrationCounts.Add(module.Id, services.Count - before);
                module.ConfigureMcp(server);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                throw new ModuleException("MOD020", $"Registration failed for '{module.Id}'.", error);
            }
        }
    }

    /// <summary>
    /// Initializes each module in composition order and then publishes readiness.
    /// </summary>
    /// <param name="modules">Composed modules, dependencies before consumers.</param>
    /// <param name="services">The built provider of the host.</param>
    /// <param name="registry">Records each initialized module and is marked ready after the last one.</param>
    /// <param name="logger">Receives one line per initialized module.</param>
    /// <param name="cancellationToken">Stops initialization when the host is stopping.</param>
    /// <exception cref="ModuleException">
    /// MOD020 when a module cannot be loaded, MOD030 for any other initialization failure; the original failure is kept.
    /// </exception>
    public static async Task InitializeAsync(IReadOnlyList<IMcpModule> modules, IServiceProvider services, CapabilityRegistry registry,
        ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(logger);
        foreach (IMcpModule module in modules)
        {
            try
            {
                await module.InitializeAsync(services, cancellationToken).ConfigureAwait(false);
                registry.Initialized(module.Id);
                logger.LogInformation("Initialized module {ModuleId}", module.Id);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                string code = error is FileNotFoundException or FileLoadException or BadImageFormatException ? "MOD020" : "MOD030";
                throw new ModuleException(code, $"Initialization failed for '{module.Id}'.", error);
            }
        }

        registry.MarkReady();
    }
}
