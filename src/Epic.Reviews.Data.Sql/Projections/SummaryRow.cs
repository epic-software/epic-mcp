namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds the columns that the Finding summary and the Flag summary share: scope, current revision and pull request.
/// </summary>
/// <remarks>A query result, not a table. It is never tracked or saved.</remarks>
internal abstract class SummaryRow
{
    public required string Id { get; init; }

    public required long Number { get; init; }

    public required string RepositoryId { get; init; }

    public string? PullRequestId { get; init; }

    public required RevisionColumns Revision { get; init; }

    public long? PullNumber { get; init; }

    public string? PullUrl { get; init; }

    public string? Branch { get; init; }
}
