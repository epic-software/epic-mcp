namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Stores the explicit choice to review a retained pull request.
/// </summary>
internal sealed class WorkspacePullRequestReviewRow
{
    public required string PullRequestId { get; init; }
}
