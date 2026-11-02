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
/// <param name="authorization">Permission policy used to filter UI actions.</param>
public sealed class CapabilityRegistry(IReadOnlyList<IMcpModule> modules, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Snapshots declared primitives so diagnostics can compare them with actual SDK discovery.
    /// </summary>
    public IReadOnlyDictionary<string, McpFeature[]> DeclaredFeatures { get; } = modules.ToDictionary(item => item.Id, item => item.Features.ToArray(), StringComparer.Ordinal);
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
    /// <summary>
    /// Projects readiness, selected module IDs and sorted authorized action IDs.
    /// </summary>
    /// <returns>The camel-case JSON projection consumed by the host shell.</returns>
    public object Document() => new
    {
        Ready,
        Modules = Ready ? modules.Select(item => item.Id).ToArray() : [],
        Actions = Ready ? modules.SelectMany(item => item.Capabilities).Where(capability => authorization.Allows(capability.Action))
            .Select(capability => capability.Action).Order(StringComparer.Ordinal).ToArray() : []
    };
}

/// <summary>
/// Invokes the optional evaluation port only when the initialized composition exposes it.
/// </summary>
/// <param name="registry">Initialized capability metadata.</param>
/// <param name="authorization">Caller permission and optional operation-budget policy.</param>
/// <param name="evaluator">Selected evaluation implementation, or null when the module is absent.</param>
public sealed class PromptSubmissionPipeline(CapabilityRegistry registry, ICapabilityAuthorization authorization, IPromptEvaluator? evaluator = null)
{
    /// <summary>
    /// Skips absent prompt assistance and awaits the selected evaluator otherwise.
    /// </summary>
    /// <remarks>
    /// Does not catch evaluation failures; their exception identity is preserved. A missing module causes no evaluator call.
    /// </remarks>
    /// <param name="prompt">Caller text forwarded without rewriting.</param>
    /// <param name="cancellationToken">Caller token forwarded unchanged to evaluation.</param>
    /// <returns>The original evaluation result, or null when no ready prompt capability exists.</returns>
    /// <exception cref="UnauthorizedAccessException">The selected action is not permitted.</exception>
    /// <exception cref="InvalidOperationException">Metadata exposes prompt evaluation but no evaluator was registered.</exception>
    public ValueTask<PromptEvaluationResult?> EvaluateAsync(string prompt, CancellationToken cancellationToken)
    {
        if (!registry.Exists("prompt.evaluate")) return ValueTask.FromResult<PromptEvaluationResult?>(null);
        authorization.Demand("prompt.evaluate");
        return EvaluateCoreAsync(prompt, cancellationToken);
    }
    private async ValueTask<PromptEvaluationResult?> EvaluateCoreAsync(string prompt, CancellationToken cancellationToken) =>
        await (evaluator ?? throw new InvalidOperationException("Selected prompt evaluator is missing.")).EvaluateAsync(new(prompt), cancellationToken);
}
