namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores the latest observation of one provider pull request for one catalog repository.
/// </summary>
internal sealed class PullRequestRow
{
    /// <summary>
    /// The local identity of the row, generated when the pull request is first retained. The key.
    /// </summary>
    public required string PullRequestId { get; init; }

    /// <summary>
    /// The stored identity of the catalog repository the observation is retained for.
    /// </summary>
    public required string RepositoryId { get; init; }

    /// <summary>
    /// The canonical reference of the pull request within its provider repository: its number or its external reference.
    /// </summary>
    public required string ProviderPrKey { get; init; }

    /// <summary>
    /// The provider that hosts the target repository.
    /// </summary>
    public required string Provider { get; init; }

    /// <summary>
    /// The organization of the target repository at the provider.
    /// </summary>
    public required string ProviderOrganization { get; init; }

    /// <summary>
    /// The identity the provider gives the target repository.
    /// </summary>
    public required string NativeRepositoryId { get; init; }

    /// <summary>
    /// The number the provider gave the pull request,
    /// or null when an external reference identifies it.
    /// </summary>
    public long? Number { get; init; }

    /// <summary>
    /// The external reference of the pull request, or null when none was supplied.
    /// </summary>
    public string? ExternalReference { get; set; }

    /// <summary>
    /// The stored document of the source or fork repository, or null when unknown.
    /// </summary>
    public string? SourceRepository { get; set; }

    /// <summary>
    /// The source ref as observed, or null when unavailable.
    /// </summary>
    public string? SourceRefName { get; set; }

    /// <summary>
    /// The target ref as observed, or null when unavailable.
    /// </summary>
    public string? TargetRefName { get; set; }

    /// <summary>
    /// The title as observed, or null when unavailable.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>
    /// The status as the provider defines it, or null when unavailable.
    /// </summary>
    public string? Status { get; set; }

    /// <summary>
    /// The draft flag as observed, or null when unavailable.
    /// </summary>
    public bool? IsDraft { get; set; }

    /// <summary>
    /// The author attribution as supplied, or null when unavailable.
    /// </summary>
    public string? CreatedBy { get; set; }

    /// <summary>
    /// The creation time at the provider, or null when unavailable.
    /// </summary>
    public DateTimeOffset? CreatedAtUtc { get; set; }

    /// <summary>
    /// The closure time at the provider, or null when unavailable.
    /// </summary>
    public DateTimeOffset? ClosedAtUtc { get; set; }

    /// <summary>
    /// The absolute URL of the pull request at the provider, or null when unavailable.
    /// </summary>
    public string? WebUrl { get; set; }

    /// <summary>
    /// The time of the latest observation.
    /// </summary>
    public required DateTimeOffset ObservedAtUtc { get; set; }
}
