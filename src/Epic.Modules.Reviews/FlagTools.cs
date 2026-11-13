using Epic.Reviews;
using System.ComponentModel;
using System.Text;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Mcp;
using ModelContextProtocol;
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
    [McpServerTool(Name = RegisterName, ReadOnly = false, Destructive = false, Idempotent = true, UseStructuredContent = true)]
    [Description("Raise a Flag for the selected workspace and repository. Resolve the IDs and short key with workspace_catalog. " +
        "Provide as much available information as possible. Include exact code excerpts, claim assessment, an ordered chain of events, " +
        "reproduction preconditions and steps, expected and observed behavior, recorded executions, verification, citations and supplied attribution. " +
        "Separate observations from inferences. Use null for unavailable evidence and never invent results or sources. " +
        "Use Medium when impact is uncertain. Reuse the same flag ID and payload after a lost response.")]
    public static async ValueTask<RegisteredFlag> RegisterAsync(RegisterFlag request, IFlagRegistrationStorageService store,
        ICapabilityAuthorization authorization, CancellationToken cancellationToken)
    {
        authorization.Demand("reviews.register");
        try { return await FindingProtocol.Execute(() => store.RegisterAsync(request, cancellationToken)); }
        catch (ArgumentException error) { throw new McpException(error.Message, error); }
    }
}

