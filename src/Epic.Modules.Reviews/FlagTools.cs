using System.ComponentModel;
using Epic.Mcp;
using Epic.Reviews;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Exposes Flag registration as an MCP tool.
/// </summary>
/// <remarks>An instance serves one call.</remarks>
/// <param name="flags">The Flag registration use cases.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
internal sealed class FlagTools(IFlagRegistrationService flags, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// The name of the tool that raises a Flag.
    /// </summary>
    internal const string RegisterName = "flags_register";

    /// <summary>
    /// Raises a Flag for review and answers an identical repeat with the original registration.
    /// </summary>
    /// <param name="request">The registration command.</param>
    /// <param name="cancellationToken">Cancels admission and persistence; it cannot undo a committed write.</param>
    /// <returns>The committed or reconciled Flag.</returns>
    /// <exception cref="ModelContextProtocol.McpException">The caller lacks the capability, the request is invalid or conflicts, or storage failed.</exception>
    [McpServerTool(Name = RegisterName, ReadOnly = false, Destructive = false, Idempotent = true, UseStructuredContent = true)]
    [Description("Raise a Flag for the selected workspace and repository. Resolve the IDs and short key with workspace_catalog. " +
        "Supply the full commit SHA you reviewed and the branch when known. Omit the branch or use null if unknown. " +
        "Epic records the raising time and any hosted repository it verifies for that commit. " +
        "Provide as much available information as possible. Include exact code excerpts, claim assessment, an ordered chain of events, " +
        "reproduction preconditions and steps, expected and observed behavior, recorded executions, verification, citations and supplied attribution. " +
        "Separate observations from inferences. Use null for unavailable evidence and never invent results or sources. " +
        "Use Medium when impact is uncertain. Reuse the same flag ID and payload after a lost response.")]
    public ValueTask<RegisteredFlag> RegisterAsync(RegisterFlag request, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.ExecuteAsync(authorization, ReviewsActions.Register, async () => await flags.RegisterAsync(request, cancellationToken));
}
