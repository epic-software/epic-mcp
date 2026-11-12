using Epic.Mcp;

namespace Epic.Mcp.Host;

/// <summary>
/// Checks local caller permissions independently of module selection.
/// </summary>
/// <remarks>
/// Immutable after construction and safe for concurrent checks. Allows does not consume an operation permit.
/// </remarks>
/// <param name="allowedActions">Comma-separated ordinal action IDs. Null permits all selected actions; empty permits none.</param>
public sealed class CapabilityAuthorization(string? allowedActions) : ICapabilityAuthorization
{
    private readonly HashSet<string>? allowed = allowedActions is null ? null :
        allowedActions.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    /// <summary>
    /// Checks underlying permission without acquiring or queuing a permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <returns>The underlying permission decision.</returns>
    public bool Allows(string action) => allowed is null || allowed.Contains(action);
    /// <summary>
    /// Rejects a forbidden ordinal action without accessing module services.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <exception cref="UnauthorizedAccessException">The configured caller is not permitted to use the action.</exception>
    public void Demand(string action)
    {
        if (!Allows(action)) throw new UnauthorizedAccessException("Capability is not authorized.");
    }
}

/// <summary>
/// Exposes initialized module metadata without owning loader handles or authorizing operations.
/// </summary>
/// <remarks>
/// Startup mutation is single-threaded. Read methods are safe after MarkReady when metadata remains unchanged.
/// </remarks>
/// <param name="modules">Selected module metadata in initialization order; callers must not mutate it.</param>
public sealed class CapabilityRegistry(IReadOnlyList<IMcpModule> modules) : ICapabilityAvailability
{
    /// <summary>
    /// Snapshots declared primitives so diagnostics can compare them with actual SDK discovery.
    /// </summary>
    public Dictionary<string, McpFeature[]> DeclaredFeatures { get; } = modules.ToDictionary(item => item.Id, item => item.Features.ToArray(), StringComparer.Ordinal);
    /// <summary>
    /// Records service descriptor additions per selected module during single-threaded startup.
    /// </summary>
    public Dictionary<string, int> ServiceRegistrationCounts { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> initialized = new(StringComparer.Ordinal);
    /// <summary>
    /// Indicates that every selected module initialized before transports were started.
    /// </summary>
    public bool Ready { get; private set; }
    /// <summary>
    /// Records each successfully initialized module once; absent modules have no entry.
    /// </summary>
    public IReadOnlyDictionary<string, int> InitializationCounts => initialized;
    /// <summary>
    /// Records one successful initialization and rejects a duplicate record.
    /// </summary>
    /// <param name="id">Selected module identifier.</param>
    /// <exception cref="ArgumentException">The identifier was already recorded.</exception>
    public void Initialized(string id) => initialized.Add(id, 1);
    /// <summary>
    /// Publishes readiness after the composition root finishes all initialization.
    /// </summary>
    /// <remarks>
    /// The caller owns lifecycle ordering; this method does not perform initialization or validation.
    /// </remarks>
    public void MarkReady() => Ready = true;
    /// <summary>
    /// Checks selected capability existence only after readiness.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <returns>True when a ready selected module declares the action; this is not a permission check.</returns>
    public bool Exists(string action) => Ready && modules.Any(item => item.Capabilities.Any(capability => capability.Action == action));
}
