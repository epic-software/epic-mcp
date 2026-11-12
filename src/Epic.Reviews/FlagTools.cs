using System.ComponentModel;
using System.Text;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Epic.Reviews;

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

/// <summary>
/// Keeps the source and available evidence together for Flag admission.
/// </summary>
internal sealed record RegisterFlag(
    [property: Description("Stable caller-generated Flag ID. The initial evidence revision ID is flag- followed by this ID.")] string FlagId,
    Guid WorkspaceId,
    Guid RepositoryId,
    string Title,
    [property: Description("State the concern and its concrete consequence.")] string ShortDescription,
    [property: Description("Identify who raised the Flag.")] string RaisedBy,
    [property: Description("Supply all available fields. Include the chain of events and reproduction plan whenever the evidence supports them.")] EvidencePayload Evidence,
    [property: Description("Choose Critical, High, Medium or Low. Use Medium when impact is uncertain.")] SeverityLevel Severity = SeverityLevel.Medium,
    [property: Description("Include the full review report if available.")] string? ReportMarkdown = null)
{
    /// <summary>
    /// Constructs the aggregate before its evidence can be persisted.
    /// </summary>
    internal Flag Raise(string repositoryKey, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(Evidence);
        var id = new FlagId(FlagId);
        var reference = new RevisionReference(new(new(repositoryKey)), new("flag-" + id.Value));
        var content = Evidence.ToContent(Title, ShortDescription, Severity.ToString());
        var report = Encoding.UTF8.GetBytes((ReportMarkdown ?? "").ReplaceLineEndings("\r\n"));
        return Flag.Raise(id, new OwnerReference(WorkspaceId.ToString("D")), new(reference, 1, content, report), now, RaisedBy);
    }
}

/// <summary>
/// Confirms which raised observation was retained.
/// </summary>
internal sealed record RegisteredFlag(string Id, string DisplayId, string Status, string Title, string Severity, string RevisionId);

/// <summary>
/// Commits the Flag, its evidence and its display identity together.
/// </summary>
internal interface IFlagRegistrationStorageService
{
    /// <summary>
    /// Persists an observation under its registered workspace and repository.
    /// </summary>
    ValueTask<RegisteredFlag> RegisterAsync(RegisterFlag request, CancellationToken cancellationToken);
}
