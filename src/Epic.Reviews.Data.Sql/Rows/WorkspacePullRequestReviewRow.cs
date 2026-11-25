namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores the explicit choice to review a retained pull request.
/// </summary>
internal sealed class WorkspacePullRequestReviewRow
{
    /// <summary>
    /// The local identity of the pull request that is retained for review. The key.
    /// </summary>
    public required string PullRequestId { get; init; }
}
