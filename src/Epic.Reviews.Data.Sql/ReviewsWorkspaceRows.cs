using Epic.Infra.Sqlite;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Defines the workspace ownership path and deletion order for the Reviews SQL model.
/// </summary>
public static class ReviewsWorkspaceRows
{
    private const string RepositoryWorkspace = "(SELECT OwnerWorkspaceId FROM Repositories WHERE RepositoryId = @.RepositoryId)";
    private const string FindingWorkspace = "(SELECT r.OwnerWorkspaceId FROM Findings f JOIN Repositories r USING (RepositoryId) WHERE f.FindingId = @.FindingId)";
    private const string FlagWorkspace = "(SELECT r.OwnerWorkspaceId FROM Flags f JOIN Repositories r USING (RepositoryId) WHERE f.FlagId = @.FlagId)";

    /// <summary>
    /// Lists dependents before their principals.
    /// </summary>
    public static IReadOnlyList<WorkspaceOwnedTable> Tables { get; } =
    [
        new("FindingCommentPublications", FindingWorkspace),
        new("FindingIssuePublications", FindingWorkspace),
        new("FindingRegistrationReceipts", FindingWorkspace),
        new("FindingDisplayNumbers", FindingWorkspace),
        new("FindingNotes", FindingWorkspace),
        new("FlagDecisions", RepositoryWorkspace),
        new("FlagDisplayNumbers", FlagWorkspace),
        new("Flags", RepositoryWorkspace),
        new("Findings", RepositoryWorkspace),
        new("ContentRevisions", RepositoryWorkspace),
        new("WorkspacePullRequestReviews", "(SELECT r.OwnerWorkspaceId FROM PullRequests p JOIN Repositories r USING (RepositoryId) WHERE p.PullRequestId = @.PullRequestId)"),
        new("PullRequests", RepositoryWorkspace),
    ];
}
