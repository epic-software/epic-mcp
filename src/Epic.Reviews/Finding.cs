using System.ComponentModel;
using System.Text.Json.Serialization;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;

namespace Epic.Reviews;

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
    /// <summary>
    /// Admits the transport fields as validated registration facts.
    /// </summary>
    /// <returns>Immutable domain facts ready for scoped storage admission. Nothing is persisted.</returns>
    /// <exception cref="ArgumentException">An identity, required string, base64 report or evidence relationship is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The evidence schema version is not positive.</exception>
    /// <remarks>
    /// The decoded report must be valid UTF-8 with CRLF line endings; this method does not normalize it.
    /// Repository reference admission and provider identity checks belong to storage.
    /// </remarks>
    public FindingRegistration Validate()
    {
        if (RepositoryId == Guid.Empty)
        {
            throw new ArgumentException("A repository ID is required.", nameof(RepositoryId));
        }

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

        ConcernContent content = (OptionalEvidence ?? new()).ToContent(Title, ShortDescription, Severity);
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
public interface IFindingStorageService
{
    /// <summary>
    /// Commits one registration or reconciles its original operation key.
    /// </summary>
    /// <param name="request">Validated immutable evidence, replay identity and registered repository identity.</param>
    /// <param name="cancellationToken">Cancels admission and persistence; it cannot undo a completed commit.</param>
    /// <returns>The committed Finding, including the original identity on an identical operation replay.</returns>
    /// <exception cref="FindingStorageException">Storage is unavailable, registration conflicts, or the commit outcome is uncertain.</exception>
    /// <exception cref="ArgumentException">An operation key or revision identity is reused for different content, or supplied provider identity fails admission.</exception>
    /// <remarks>Reuse the same operation key and evidence after response loss. Never issue a new key to resolve an uncertain commit.</remarks>
    ValueTask<Finding> RegisterAsync(FindingRegistration request, CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves and validates both pinned revisions and the Finding state.
    /// </summary>
    /// <param name="id">A retained identity or short display ID.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The Finding with exact evidence detail, or null when no identity matches.</returns>
    /// <exception cref="FindingStorageException">The store is unavailable or retained evidence fails validation.</exception>
    ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a bounded recent view against current authored content.
    /// </summary>
    /// <param name="text">An optional title or description filter; null or blank means no filter.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>At most 100 summaries ordered by creation time descending, then retained identity.</returns>
    /// <exception cref="FindingStorageException">The store is unavailable.</exception>
    ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken);
}

/// <summary>
/// Admits registration through the domain before persistence starts.
/// </summary>
public sealed class FindingService(IFindingStorageService repository)
{
    /// <inheritdoc cref="IFindingStorageService.RegisterAsync"/>
    /// <remarks>Validates the wire command before forwarding immutable facts.</remarks>
    public ValueTask<Finding> RegisterAsync(RegisterFinding request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return repository.RegisterAsync(request.Validate(), cancellationToken);
    }

    /// <inheritdoc cref="IFindingStorageService.GetAsync"/>
    public ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken) => repository.GetAsync(id, cancellationToken);

    /// <inheritdoc cref="IFindingStorageService.QueryAsync"/>
    public ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken) => repository.QueryAsync(text, cancellationToken);
}
