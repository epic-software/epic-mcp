using Epic.Mcp;

namespace Epic.Mcp.Host;

/// <summary>
/// Checks local caller permissions independently of module selection.
/// </summary>
/// <remarks>
/// Immutable after construction and safe for concurrent checks. Allows does not consume an operation permit.
/// The policy text comes from <c>MCP_ALLOWED_ACTIONS</c>: null or <see cref="AllowAll"/> permits every selected
/// action, empty or <see cref="DenyAll"/> permits none, and any other value is a comma-separated ordinal allow-list.
/// Shells drop a variable set to the empty string, so <see cref="DenyAll"/> is the portable way to deny everything.
/// </remarks>
public sealed class CapabilityAuthorization : ICapabilityAuthorization
{
    /// <summary>
    /// Explicit policy value that permits every selected action, equivalent to an absent variable.
    /// </summary>
    public const string AllowAll = "*";

    /// <summary>
    /// Explicit policy value that permits no action, equivalent to an empty variable.
    /// </summary>
    public const string DenyAll = "none";

    private readonly HashSet<string>? _allowed;

    /// <summary>
    /// Parses the configured policy once; the result never changes.
    /// </summary>
    /// <param name="allowedActions">Raw policy text as read from the environment, or null when absent.</param>
    public CapabilityAuthorization(string? allowedActions)
    {
        var text = allowedActions?.Trim();
        _allowed = text is null || text == AllowAll ? null
            : text.Length == 0 || text == DenyAll ? []
            : text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        Policy = _allowed is null ? "every selected action is permitted"
            : _allowed.Count == 0 ? "no action is permitted"
            : "permitted actions: " + string.Join(", ", _allowed.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Describes the effective policy for the startup log without naming the variable value verbatim.
    /// </summary>
    public string Policy { get; }

    /// <summary>
    /// Rejects an allow-list action that the selected modules or settings owners do not declare.
    /// </summary>
    internal void ValidateKnownActions(IEnumerable<string> actions)
    {
        if (_allowed is not null && !_allowed.IsSubsetOf(actions))
        {
            throw new ModuleException("MOD023", "MCP_ALLOWED_ACTIONS contains an action that no selected module or settings page declares.");
        }
    }

    /// <summary>
    /// Checks underlying permission without acquiring or queuing a permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <returns>The underlying permission decision.</returns>
    public bool Allows(string action) => _allowed is null || _allowed.Contains(action);
    /// <summary>
    /// Rejects a forbidden ordinal action without accessing module services.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <exception cref="CapabilityDeniedException">The configured caller is not permitted to use the action.</exception>
    public void Demand(string action)
    {
        if (!Allows(action))
        {
            throw new CapabilityDeniedException(action);
        }
    }
}

/// <summary>
/// Exposes initialized module metadata independently of caller authorization.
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
    private readonly Dictionary<string, int> _initialized = new(StringComparer.Ordinal);
    /// <summary>
    /// Indicates that every selected module initialized before transports were started.
    /// </summary>
    public bool Ready { get; private set; }
    /// <summary>
    /// Records each successfully initialized module once; absent modules have no entry.
    /// </summary>
    public IReadOnlyDictionary<string, int> InitializationCounts => _initialized;
    /// <summary>
    /// Records one successful initialization and rejects a duplicate record.
    /// </summary>
    /// <param name="id">Selected module identifier.</param>
    /// <exception cref="ArgumentException">The identifier was already recorded.</exception>
    public void Initialized(string id) => _initialized.Add(id, 1);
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
    public bool Exists(string action) => Ready && modules.Any(item => item.Capabilities.Any(capability => capability.Action == action)
        || item.LoopbackOnlyActions.Contains(action, StringComparer.Ordinal));
}
