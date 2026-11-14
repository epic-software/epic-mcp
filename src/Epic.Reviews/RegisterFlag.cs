using System.ComponentModel;
using System.Text;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;


namespace Epic.Reviews;

/// <summary>
/// Keeps the source and available evidence together for Flag admission.
/// </summary>
public sealed record RegisterFlag(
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
    /// <param name="repositoryKey">Registered repository scope for the initial immutable revision.</param>
    /// <param name="now">Raising instant supplied by the operation clock, including its UTC offset.</param>
    /// <returns>A Raised aggregate. Storage still owns membership checks and atomic persistence.</returns>
    public Flag Raise(string repositoryKey, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(Evidence);
        var id = new FlagId(FlagId);
        var reference = new RevisionReference(new(new(repositoryKey)), new("flag-" + id.Value));
        ConcernContent content = Evidence.ToContent(Title, ShortDescription, Severity.ToString());
        var report = Encoding.UTF8.GetBytes((ReportMarkdown ?? "").ReplaceLineEndings("\r\n"));
        return Flag.Raise(id, new OwnerReference(WorkspaceId.ToString("D")), new(reference, 1, content, report), now, RaisedBy);
    }
}

/// <summary>
/// Confirms which raised observation was retained.
/// </summary>
public sealed record RegisteredFlag(string Id, string DisplayId, string Status, string Title, string Severity, string RevisionId);

/// <summary>
/// Commits the Flag, its evidence and its display identity together.
/// </summary>
public interface IFlagRegistrationStorageService
{
    /// <summary>
    /// Persists an observation under its registered workspace and repository.
    /// </summary>
    /// <param name="request">Caller-owned identity, attribution and complete initial evidence package.</param>
    /// <param name="cancellationToken">Cancels admission and writes before commit.</param>
    /// <returns>The committed Flag and display identity. An uncertain result requires reconciliation.</returns>
    ValueTask<RegisteredFlag> RegisterAsync(RegisterFlag request, CancellationToken cancellationToken);

    /// <summary>
    /// Commits coherent replacement evidence only while the scoped Flag remains Raised.
    /// </summary>
    /// <param name="request">The retained Flag, selected workspace and complete replacement revision.</param>
    /// <param name="cancellationToken">Cancels before commit; cancellation cannot undo an acknowledged commit.</param>
    /// <returns>The retained Flag and its committed revision identity.</returns>
    /// <remarks>
    /// Each call owns its context and transaction. Concurrent writers serialize before reading.
    /// Keep supplied evidence arrays unchanged until completion. Reconcile an uncertain commit with the identical revision payload.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The Flag already has a terminal verdict.</exception>
    /// <exception cref="ArgumentException">The evidence is incoherent or rewrites a revision identity.</exception>
    /// <exception cref="Epic.Reviews.Contracts.FlagNotFoundException">The Flag is absent from the selected workspace.</exception>
    /// <exception cref="FindingStorageException">Storage fails; an uncertain commit requires an identical retry.</exception>
    ValueTask<RegisteredFlag> ReviseAsync(ReviseFlag request, CancellationToken cancellationToken);
}
