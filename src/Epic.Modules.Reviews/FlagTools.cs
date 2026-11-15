using System.ComponentModel;
using Epic.Mcp;
using Epic.Reviews;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Admits a review observation with its available source evidence.
/// </summary>
internal sealed class FlagTools
{
    /// <summary>
    /// Shares the tool identity between discovery and registration.
    /// </summary>
    internal const string RegisterName = "flags_register";

    /// <summary>
    /// Raises a Flag for review and reconciles identical retries.
    /// </summary>
    /// <param name="request">Non-null caller-owned request matching this primitive's input schema.</param>
    /// <param name="store">Module-owned registration port supplied by DI.</param>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="cancellationToken">Caller cancellation forwarded to awaited application work.</param>
    /// <returns>The committed or reconciled Flag.</returns>
    /// <exception cref="ModelContextProtocol.McpException">The caller lacks the capability, the request is invalid or storage failed.</exception>
    [McpServerTool(Name = RegisterName, ReadOnly = false, Destructive = false, Idempotent = true, UseStructuredContent = true)]
    [Description("Raise a Flag for the selected workspace and repository. Resolve the IDs and short key with workspace_catalog. " +
        "Provide as much available information as possible. Include exact code excerpts, claim assessment, an ordered chain of events, " +
        "reproduction preconditions and steps, expected and observed behavior, recorded executions, verification, citations and supplied attribution. " +
        "Separate observations from inferences. Use null for unavailable evidence and never invent results or sources. " +
        "Use Medium when impact is uncertain. Reuse the same flag ID and payload after a lost response.")]
    public static ValueTask<RegisteredFlag> RegisterAsync(RegisterFlag request, IFlagRegistrationStorageService store,
        ICapabilityAuthorization authorization, CancellationToken cancellationToken) =>
        FindingProtocol.Execute(authorization, ReviewsActions.Register, () => store.RegisterAsync(request, cancellationToken));
}
