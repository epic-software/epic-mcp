using System.ComponentModel;
using System.Text.Json.Serialization;
using Epic.Labs.Reviews.Domain;
using Epic.Labs.Reviews.Domain.Base;
using Epic.Labs.Reviews.Domain.PullRequests;

namespace Epic.Labs.Reviews;

/// <summary>
/// Keeps list responses small while allowing exact evidence on a detail read.
/// </summary>
public sealed record Finding(string Id, string? OperationKey, string Title, string Description, DateTimeOffset RegisteredAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FindingDetail? Detail = null);

/// <summary>
/// Exposes the validated state and both pinned artifacts.
/// </summary>
public sealed record FindingDetail(string OwnerReference, string Origin, string? SourceFlagId,
    DateTimeOffset UpdatedAt, RevisionDetail InitialRevision, RevisionDetail CurrentRevision, NoteDetail[] Notes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PullRequestPayload? PullRequest = null);

/// <summary>
/// Returns an annotation owned by the containing Finding.
/// </summary>
public sealed record NoteDetail(string Id, string Body, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    CodeLocationPayload? Placement);

/// <summary>
/// Returns the scoped artifact identity with the authored evidence and exact report bytes.
/// </summary>
public sealed record RevisionDetail(string RepositoryKey, string RevisionId, int EvidenceSchemaVersion, string Digest,
    string Title, string ShortDescription, string Severity, EvidencePayload OptionalEvidence, byte[] ReportBytes, string? BlockMetadata);

/// <summary>
/// Requires explicit attribution, scope and artifact identity at the registration boundary.
/// </summary>
public sealed record RegisterFinding(string OperationKey, string Title, string ShortDescription, string OwnerReference,
    string RepositoryKey, string RevisionId, int EvidenceSchemaVersion,
    [property: Description("Choose Critical, High, Medium or Low.")] string Severity, string ReportBase64,
    Guid RepositoryId, EvidencePayload? OptionalEvidence = null, string? BlockMetadata = null, PullRequestPayload? PullRequest = null)
{
    /// <summary>Admits the transport fields as validated registration facts.</summary>
    public FindingRegistration Validate()
    {
        if (RepositoryId == Guid.Empty)
            throw new ArgumentException("A repository ID is required.", nameof(RepositoryId));
        var operationKey = new OperationKey(OperationKey);
        var owner = new OwnerReference(OwnerReference);
        var reference = new RevisionReference(new(new(RepositoryKey)), new(RevisionId));
        ArgumentNullException.ThrowIfNull(ReportBase64);
        byte[] report;
        try
        {
            report = Convert.FromBase64String(ReportBase64);
        }
        catch (FormatException error)
        {
            throw new ArgumentException("Report must be valid base64.", nameof(ReportBase64), error);
        }

        var content = (OptionalEvidence ?? new()).ToContent(Title, ShortDescription, Severity);
        return new(operationKey, owner, new(reference, EvidenceSchemaVersion, content, report, BlockMetadata), RepositoryId, PullRequest?.ToDomain());
    }
}

/// <summary>
/// Carries admitted registration facts across the persistence boundary.
/// </summary>
public sealed record FindingRegistration(OperationKey OperationKey, OwnerReference Owner, ConcernContentRevision Revision, Guid RepositoryId, PullRequest? PullRequest = null);

/// <summary>
/// Owns durable registration and retrieval independently of the storage provider.
/// </summary>
public interface IFindingRepository
{
    /// <summary>
    /// Commits one registration or reconciles its original operation key.
    /// </summary>
    ValueTask<Finding> RegisterAsync(FindingRegistration request, CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves and validates both pinned revisions and the Finding state.
    /// </summary>
    ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a bounded recent view against current authored content.
    /// </summary>
    ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken);
}

/// <summary>
/// Admits registration through the domain before persistence starts.
/// </summary>
public sealed class FindingService(IFindingRepository repository)
{
    /// <summary>
    /// Validates the wire command before forwarding immutable facts.
    /// </summary>
    public ValueTask<Finding> RegisterAsync(RegisterFinding request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return repository.RegisterAsync(request.Validate(), cancellationToken);
    }

    /// <summary>
    /// Retrieves the exact Finding identity and its pinned artifacts.
    /// </summary>
    public ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken) => repository.GetAsync(id, cancellationToken);

    /// <summary>
    /// Queries the recent Finding summaries.
    /// </summary>
    public ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken) => repository.QueryAsync(text, cancellationToken);
}
