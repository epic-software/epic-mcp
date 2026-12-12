using Epic.Mcp;
using Epic.Mcp.Hosting;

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
