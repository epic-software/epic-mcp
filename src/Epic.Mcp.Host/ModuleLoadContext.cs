using System.Reflection;
using System.Runtime.Loader;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Epic.Mcp.Host;

/// <summary>
/// Shares boundary identities and resolves private managed and native dependencies per selected module.
/// </summary>
/// <remarks>
/// Non-collectible and not a security boundary. Exactly the contract, SDK, SDK core and DI-abstraction boundary assemblies are unified with Default. Other framework dependencies use normal runtime fallback.
/// </remarks>
public sealed class ModuleLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver resolver;
    private static readonly IReadOnlyDictionary<string, Assembly> Shared = new[]
    {
        typeof(IMcpModule).Assembly,
        typeof(IMcpServerBuilder).Assembly,
        typeof(McpServer).Assembly,
        typeof(IServiceCollection).Assembly
    }.Distinct().ToDictionary(assembly => assembly.GetName().Name!, StringComparer.Ordinal);

    /// <summary>
    /// Creates a non-collectible context for one validated package.
    /// </summary>
    /// <param name="id">Stable selected module identifier.</param>
    /// <param name="entryAssemblyPath">Absolute entry DLL path passed to AssemblyDependencyResolver.</param>
    public ModuleLoadContext(string id, string entryAssemblyPath) : base($"module:{id}", isCollectible: false)
    {
        resolver = new(entryAssemblyPath);
    }

    /// <summary>
    /// Preserves boundary identity before trying the module resolver.
    /// </summary>
    /// <param name="name">Requested managed assembly identity.</param>
    /// <returns>The shared or module-private assembly; null permits normal runtime fallback.</returns>
    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is not null && Shared.TryGetValue(name.Name, out var shared)) return shared;
        var path = resolver.ResolveAssemblyToPath(name);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    /// <summary>
    /// Resolves native assets from this package's dependency graph.
    /// </summary>
    /// <param name="name">Native library name requested by module code.</param>
    /// <returns>Loaded native handle, or zero when normal runtime fallback should continue.</returns>
    protected override nint LoadUnmanagedDll(string name)
    {
        var path = resolver.ResolveUnmanagedDllToPath(name);
        return path is null ? 0 : LoadUnmanagedDllFromPath(path);
    }
}
