using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Mcp;

/// <summary>
/// Defines the exact lifecycle version and immutable JSON settings shared across load contexts.
/// </summary>
public static class ModuleContract
{
    /// <summary>
    /// Requires host and module manifests to declare version 2 without version-range compatibility.
    /// </summary>
    public const int ApiVersion = 2;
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
public sealed record ModuleCapability(string Action, string FeatureName);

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
    /// Supplies the stable lowercase identifier that must match the package manifest.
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
/// Lets host submissions evaluate prompts without referencing an optional module implementation.
/// </summary>
public interface IPromptEvaluator
{
    /// <summary>
    /// Evaluates one prompt and completes after any associated measurement update.
    /// </summary>
    /// <param name="request">Caller-owned, non-null prompt request; the implementation defines its validation policy.</param>
    /// <param name="cancellationToken">Caller cancellation, forwarded unchanged to dependent work.</param>
    /// <returns>A score and ordered diagnostics; the baseline score is between 0 and 1.</returns>
    /// <exception cref="ArgumentException">The prompt violates the implementation's input contract.</exception>
    /// <exception cref="OperationCanceledException">Evaluation observes cancellation.</exception>
    ValueTask<PromptEvaluationResult> EvaluateAsync(PromptEvaluationRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Carries prompt text across the optional evaluation boundary without performing validation.
/// </summary>
/// <param name="Prompt">Non-null text; the baseline rejects blank input and more than 100,000 UTF-16 units.</param>
public sealed record PromptEvaluationRequest(string Prompt);

/// <summary>
/// Carries evaluation evidence without claiming model-based or business approval.
/// </summary>
/// <param name="Score">Baseline rule score in the inclusive range 0 to 1, rounded to three decimals.</param>
/// <param name="Diagnostics">Ordered caller-readable diagnostics; empty when all baseline checks pass.</param>
public sealed record PromptEvaluationResult(double Score, IReadOnlyList<string> Diagnostics);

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
    /// <exception cref="UnauthorizedAccessException">Caller permission is absent.</exception>
    /// <exception cref="ModelContextProtocol.McpException">A configured operation budget is exhausted.</exception>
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
    /// <exception cref="UnauthorizedAccessException">The action is not permitted.</exception>
    /// <exception cref="ArgumentException">The action or its input is invalid.</exception>
    ValueTask<object?> InvokeAsync(string action, JsonElement input, CancellationToken cancellationToken);
}
