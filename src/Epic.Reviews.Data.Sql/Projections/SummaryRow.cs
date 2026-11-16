namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds the columns that the Finding summary and the Flag summary share: scope, current revision and pull request.
/// </summary>
/// <remarks>A query result, not a table. It is never tracked or saved.</remarks>
internal abstract class SummaryRow
{
    /// <summary>
    /// The identity of the Finding or the Flag.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The number the database assigned for the display identity.
    /// </summary>
    public required long Number { get; init; }

    /// <summary>
    /// The stored identity of the catalog repository.
    /// </summary>
    public required string RepositoryId { get; init; }

    /// <summary>
    /// The local identity of the retained pull request, or null when there is none.
    /// </summary>
    public string? PullRequestId { get; init; }

    /// <summary>
    /// The summary columns of the current evidence revision.
    /// </summary>
    public required RevisionColumns Revision { get; init; }

    /// <summary>
    /// The number of the pull request at the provider, or null.
    /// </summary>
    public long? PullNumber { get; init; }

    /// <summary>
    /// The URL of the pull request at the provider, or null.
    /// </summary>
    public string? PullUrl { get; init; }

    /// <summary>
    /// The source ref of the pull request, or null.
    /// </summary>
    public string? Branch { get; init; }
}
