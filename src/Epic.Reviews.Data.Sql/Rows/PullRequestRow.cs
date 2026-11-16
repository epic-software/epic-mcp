namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores the latest observation of one provider pull request for one catalog repository.
/// </summary>
internal sealed class PullRequestRow
{
    public required string PullRequestId { get; init; }

    public required string RepositoryId { get; init; }

    /// <summary>
    /// The canonical reference of the pull request within its provider repository: its number or its external reference.
    /// </summary>
    public required string ProviderPrKey { get; init; }

    public required string Provider { get; init; }

    public required string ProviderOrganization { get; init; }

    public required string NativeRepositoryId { get; init; }

    public long? Number { get; init; }

    public string? ExternalReference { get; set; }

    public string? SourceRepository { get; set; }

    public string? SourceRefName { get; set; }

    public string? TargetRefName { get; set; }

    public string? Title { get; set; }

    public string? Status { get; set; }

    public bool? IsDraft { get; set; }

    public string? CreatedBy { get; set; }

    public DateTimeOffset? CreatedAtUtc { get; set; }

    public DateTimeOffset? ClosedAtUtc { get; set; }

    public string? WebUrl { get; set; }

    public required DateTimeOffset ObservedAtUtc { get; set; }
}
