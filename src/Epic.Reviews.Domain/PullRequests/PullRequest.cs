using System.Globalization;

namespace Epic.Reviews.Domain.PullRequests;

/// <summary>
/// Identifies a review across checkout changes and provider-specific reference formats.
/// </summary>
/// <param name="Repository">The non-null provider repository identity.</param>
/// <param name="Reference">A nonblank opaque reference, retained verbatim and compared ordinally.</param>
public sealed record PullRequestIdentity(PullRequestRepository Repository, string Reference)
{
    /// <summary>
    /// Keeps otherwise identical references distinct across repositories.
    /// </summary>
    public PullRequestRepository Repository { get; } = Repository ?? throw new ArgumentNullException(nameof(Repository));

    /// <summary>
    /// Preserves the canonical reference assigned by the provider observation.
    /// </summary>
    public string Reference { get; } = DomainGuard.Text(Reference, nameof(Reference));
}

/// <summary>
/// Records an observation of a provider-owned pull request without assuming its lifecycle.
/// </summary>
/// <remarks>
/// Observations mutate this object. Synchronize reads and updates externally. Nullable provider fields
/// represent missing data. The constructor normalizes timestamps to UTC but does not fetch provider state.
/// </remarks>
public sealed class PullRequest
{
    /// <summary>
    /// Provider identity of the repository receiving the change.
    /// </summary>
    public PullRequestRepository TargetRepository { get; private set; } = null!;
    /// <summary>
    /// Provider number when one exists.
    /// </summary>
    public long? Number { get; }
    /// <summary>
    /// Provider identifier for a pull request without a number.
    /// </summary>
    public string? ExternalReference { get; private set; }
    /// <summary>
    /// Provider identity of the source repository, which may be a fork.
    /// </summary>
    public PullRequestRepository? SourceRepository { get; private set; }
    /// <summary>
    /// Observed source ref.
    /// </summary>
    public string? SourceRefName { get; private set; }
    /// <summary>
    /// Observed target ref.
    /// </summary>
    public string? TargetRefName { get; private set; }
    /// <summary>
    /// Display title from the provider.
    /// </summary>
    public string? Title { get; private set; }
    /// <summary>
    /// Lifecycle status from the provider.
    /// </summary>
    public string? Status { get; private set; }
    /// <summary>
    /// Draft state independent of the lifecycle status.
    /// </summary>
    public bool? IsDraft { get; private set; }
    /// <summary>
    /// Remote author when supplied.
    /// </summary>
    public string? CreatedBy { get; private set; }
    /// <summary>
    /// Provider creation time in UTC.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; private set; }
    /// <summary>
    /// Provider closure time in UTC.
    /// </summary>
    public DateTimeOffset? ClosedAtUtc { get; private set; }
    /// <summary>
    /// Browser link to the pull request.
    /// </summary>
    public Uri? WebUrl { get; private set; }
    /// <summary>
    /// Time Epic successfully observed the metadata.
    /// </summary>
    public DateTimeOffset ObservedAtUtc { get; private set; }

    /// <summary>
    /// Distinguishes numeric and external identities in the target repository.
    /// </summary>
    public string Reference => Number is { } number ? "number:" + number.ToString(CultureInfo.InvariantCulture) : "external:" + ExternalReference;

    /// <summary>
    /// Identifies the request independently of the local checkout.
    /// </summary>
    public PullRequestIdentity Identity => new(TargetRepository, Reference);

    /// <summary>
    /// Captures the provider metadata and validates its stable identity.
    /// </summary>
    /// <param name="targetRepository">The non-null provider repository receiving the change.</param>
    /// <param name="number">A positive provider number, or null when an external reference identifies the request.</param>
    /// <param name="externalReference">A nonblank reference when supplied; required if the number is null.</param>
    /// <param name="sourceRepository">The source or fork identity, or null when unknown.</param>
    /// <param name="sourceRefName">The observed source ref, or null when unavailable.</param>
    /// <param name="targetRefName">The observed target ref, or null when unavailable.</param>
    /// <param name="title">The observed title, or null when unavailable.</param>
    /// <param name="status">The provider-defined status, or null when unavailable.</param>
    /// <param name="isDraft">The observed draft flag, or null when unavailable.</param>
    /// <param name="createdBy">Supplied author attribution, or null when unavailable.</param>
    /// <param name="createdAtUtc">The provider creation instant, normalized to UTC when present.</param>
    /// <param name="closedAtUtc">The provider closure instant, no earlier than creation when both are known; normalized to UTC.</param>
    /// <param name="webUrl">An absolute HTTP or HTTPS URL, or null when unavailable.</param>
    /// <param name="observedAtUtc">The capture instant, normalized to UTC.</param>
    /// <exception cref="ArgumentNullException">The target repository is null.</exception>
    /// <exception cref="ArgumentException">Identity, URL or known timestamp ordering is invalid.</exception>
    public PullRequest(PullRequestRepository targetRepository, long? number, string? externalReference,
        PullRequestRepository? sourceRepository, string? sourceRefName, string? targetRefName,
        string? title, string? status, bool? isDraft, string? createdBy, DateTimeOffset? createdAtUtc,
        DateTimeOffset? closedAtUtc, Uri? webUrl, DateTimeOffset observedAtUtc)
        : this(number, externalReference, sourceRepository, sourceRefName, targetRefName, title, status, isDraft,
            createdBy, createdAtUtc, closedAtUtc, webUrl, observedAtUtc)
    {
        TargetRepository = targetRepository ?? throw new ArgumentNullException(nameof(targetRepository));
    }

    // The repository identity is restored separately from these observed facts.
    private PullRequest(long? number, string? externalReference, PullRequestRepository? sourceRepository,
        string? sourceRefName, string? targetRefName, string? title, string? status, bool? isDraft,
        string? createdBy, DateTimeOffset? createdAtUtc, DateTimeOffset? closedAtUtc, Uri? webUrl, DateTimeOffset observedAtUtc)
    {
        if (number is <= 0 || number is null && string.IsNullOrWhiteSpace(externalReference))
        {
            throw new ArgumentException("A pull request needs a positive number or an external reference.", nameof(number));
        }

        if (webUrl is not null && (!webUrl.IsAbsoluteUri || webUrl.Scheme is not ("http" or "https")))
        {
            throw new ArgumentException("The pull request URL must use HTTP or HTTPS.", nameof(webUrl));
        }

        if (closedAtUtc < createdAtUtc)
        {
            throw new ArgumentException("Closure cannot precede creation.", nameof(closedAtUtc));
        }

        Number = number;
        ExternalReference = externalReference is null ? null : DomainGuard.Text(externalReference, nameof(externalReference));
        SourceRepository = sourceRepository;
        SourceRefName = sourceRefName;
        TargetRefName = targetRefName;
        Title = title;
        Status = status;
        IsDraft = isDraft;
        CreatedBy = createdBy;
        CreatedAtUtc = createdAtUtc?.ToUniversalTime();
        ClosedAtUtc = closedAtUtc?.ToUniversalTime();
        WebUrl = webUrl;
        ObservedAtUtc = observedAtUtc.ToUniversalTime();
    }

    /// <summary>
    /// Advances provider metadata for the same pull request and fills a missing fork identity on an equal observation.
    /// </summary>
    /// <param name="observation">A non-null observation with the same target repository and canonical reference.</param>
    /// <exception cref="ArgumentNullException">The observation is null.</exception>
    /// <exception cref="ArgumentException">The identity differs from the retained pull request.</exception>
    /// <remarks>
    /// A newer observation replaces all mutable metadata, including fields that become null. An older
    /// observation is ignored. At equal time, only a missing source repository is filled, and only when
    /// source refs match. This method performs no I/O and provides no concurrency control.
    /// </remarks>
    public void ApplyObservation(PullRequest observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (Identity != observation.Identity)
        {
            throw new ArgumentException("The pull request does not match the retained repository identity.", nameof(observation));
        }

        if (observation.ObservedAtUtc > ObservedAtUtc)
        {
            ExternalReference = observation.ExternalReference;
            SourceRepository = observation.SourceRepository;
            SourceRefName = observation.SourceRefName;
            TargetRefName = observation.TargetRefName;
            Title = observation.Title;
            Status = observation.Status;
            IsDraft = observation.IsDraft;
            CreatedBy = observation.CreatedBy;
            CreatedAtUtc = observation.CreatedAtUtc;
            ClosedAtUtc = observation.ClosedAtUtc;
            WebUrl = observation.WebUrl;
            ObservedAtUtc = observation.ObservedAtUtc;
        }
        else if (observation.ObservedAtUtc == ObservedAtUtc && SourceRepository is null &&
            observation.SourceRepository is not null && SourceRefName == observation.SourceRefName)
        {
            SourceRepository = observation.SourceRepository;
        }
    }
}
