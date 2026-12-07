using System.ComponentModel;
using Epic.Mcp;
using Epic.Reviews;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Exposes Flag registration as an MCP tool.
/// </summary>
/// <remarks>
/// An instance serves one call. The class and its tool method are <c>partial</c> so the MCP SDK generator copies
/// the <c>param</c> text into the input schema. The general workflow of reviewing and raising Flags is in the
/// server instructions and the <c>reviews_review_pull_request</c> prompt; the tool description keeps what this one
/// call needs.
/// </remarks>
/// <param name="flags">The Flag registration use cases.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
internal sealed partial class FlagTools(IFlagRegistrationService flags, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// The name of the tool that raises a Flag.
    /// </summary>
    internal const string RegisterName = "reviews_flag_register";

    /// <summary>
    /// Raises a Flag for review and answers an identical repeat with the original registration.
    /// </summary>
    /// <remarks>
    /// The hosted commit check may read the repository's provider, so the tool is open-world. The result JSON is the
    /// same as before the tool returned a <see cref="CallToolResult"/>: <see cref="RegisteredFlag"/> has no member
    /// that can be null, so no serializer setting for null members changes it.
    /// </remarks>
    /// <param name="request">The Flag to raise: the workspace and repository, the reviewed commit, the concern and its evidence.</param>
    /// <param name="cancellationToken">Cancels admission and persistence; it cannot undo a committed write.</param>
    /// <returns>
    /// The committed or reconciled Flag, or an error result that states the write outcome when the request is
    /// refused, conflicts or storage fails.
    /// </returns>
    [McpServerTool(Name = RegisterName, Title = "Raise a Flag", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true,
        UseStructuredContent = true, OutputSchemaType = typeof(RegisteredFlag))]
    [Description("Raises a Flag: one concern found while reviewing a commit of a repository registered in a workspace, for a person to accept or dismiss. " +
        "Supply the full commit SHA you reviewed and the branch when known, null when not. Epic records the raising time and any hosted repository it verifies for that commit. " +
        "Fill every evidence field the review supports and use null for the rest. Use Medium when impact is uncertain. " +
        "Reuse the same flag ID and payload after a lost response.")]
    public partial Task<CallToolResult> RegisterAsync(RegisterFlag request, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Register], () => flags.RegisterAsync(request, cancellationToken));
}
