using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Mcp;

/// <summary>
/// Keeps the current MCP JSON boundary consistent across feature adapters.
/// </summary>
public static class ModuleContract
{
    /// <summary>
    /// Provides immutable camel-case web JSON settings for concurrent boundary serialization.
    /// </summary>
    public static JsonSerializerOptions Json { get; } = JsonSerializerOptions.Web;
}

/// <summary>
/// Declares a primitive before registration so the host can reject collisions.
/// </summary>
/// <param name="Kind">One of tool, resource or prompt; compared with ordinal case sensitivity.</param>
/// <param name="Name">Nonblank SDK primitive name, unique within its kind across selected modules.</param>
public sealed record McpFeature(string Kind, string Name);

/// <summary>
/// Associates a permission-bearing UI action with a declared MCP primitive.
/// </summary>
/// <param name="Action">Ordinal action identifier, unique across selected modules.</param>
/// <param name="FeatureName">Name of a primitive declared by the same module.</param>
/// <param name="Writes">Whether a failed operation should state its write outcome.</param>
public sealed record ModuleCapability(string Action, string FeatureName, bool Writes = false);

/// <summary>
/// Separates metadata, registration and initialization so composition failures precede serving.
/// </summary>
/// <remarks>
/// Constructors and metadata accessors must be side-effect-free. The host calls lifecycle methods
/// once in dependency order on its startup path. Implementations must not start a transport here.
/// </remarks>
public interface IMcpModule
{
    /// <summary>
    /// Supplies the module-owned selection identifier.
    /// </summary>
    string Id { get; }
    /// <summary>
    /// Declares the exact tools, resources and prompts later registered with the SDK.
    /// </summary>
    IReadOnlyCollection<McpFeature> Features { get; }
    /// <summary>
    /// Declares available UI actions; caller authorization is applied separately.
    /// </summary>
    IReadOnlyCollection<ModuleCapability> Capabilities { get; }
    /// <summary>
    /// Declares permissions checked by tools that have no dispatch entry in the HTTP shell.
    /// </summary>
    IReadOnlyCollection<string> ToolOnlyActions => [];
    /// <summary>
    /// Registers only this selected module's services before the provider is built.
    /// </summary>
    /// <param name="services">Host-owned collection; registration must not build a nested provider.</param>
    void ConfigureServices(IServiceCollection services);
    /// <summary>
    /// Registers declared primitives explicitly before any transport starts.
    /// </summary>
    /// <param name="server">Host-owned SDK builder with the transport already selected.</param>
    void ConfigureMcp(IMcpServerBuilder server);
    /// <summary>
    /// Checks required dependencies after provider construction and before readiness.
    /// </summary>
    /// <param name="services">Built root provider; scoped dependencies require an explicit scope.</param>
    /// <param name="cancellationToken">Startup cancellation; implementations must forward it to awaited work.</param>
    /// <returns>Completion only after initialization succeeds.</returns>
    /// <exception cref="OperationCanceledException">Startup cancellation is observed.</exception>
    ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken);
}

/// <summary>
/// Separates selected capability existence from caller permission and operation-budget enforcement.
/// </summary>
public interface ICapabilityAuthorization
{
    /// <summary>
    /// Checks permission without consuming an operation permit.
    /// </summary>
    /// <param name="action">Ordinal, case-sensitive action identifier.</param>
    /// <returns>True when the configured caller may invoke this action.</returns>
    bool Allows(string action);
    /// <summary>
    /// Enforces permission and, for a budget decorator, consumes one operation permit.
    /// </summary>
    /// <param name="action">Ordinal, case-sensitive action identifier.</param>
    /// <exception cref="CapabilityDeniedException">Caller permission is absent.</exception>
    /// <exception cref="OperationBudgetExceededException">A configured operation budget is exhausted.</exception>
    void Demand(string action);
}

/// <summary>
/// Lets optional workflows check the capabilities of initialized modules.
/// </summary>
public interface ICapabilityAvailability
{
    /// <summary>
    /// Reports whether a selected module is ready to serve the action.
    /// </summary>
    bool Exists(string action);
}

/// <summary>
/// Routes selected HTTP actions without moving module-owned DTOs into the host contract assembly.
/// </summary>
/// <remarks>
/// Register one handler per module to expose all of that module's declared capabilities over HTTP.
/// </remarks>
public interface IModuleActions
{
    /// <summary>
    /// Identifies the owning selected module for host dispatch.
    /// </summary>
    string ModuleId { get; }
    /// <summary>
    /// Authorizes and invokes one module-owned action.
    /// </summary>
    /// <param name="action">A capability declared by this module.</param>
    /// <param name="input">Caller-owned JSON object matching the selected action's schema.</param>
    /// <param name="cancellationToken">Request-abort signal; effectful work may commit before cancellation.</param>
    /// <returns>A module-owned response, or null for a missing result.</returns>
    /// <exception cref="CapabilityDeniedException">The action is not permitted.</exception>
    /// <exception cref="ModuleOperationException">The input is invalid or the operation failed; the failure selects the HTTP status.</exception>
    /// <exception cref="ArgumentException">The action or its input is invalid.</exception>
    ValueTask<object?> InvokeAsync(string action, JsonElement input, CancellationToken cancellationToken);
}
