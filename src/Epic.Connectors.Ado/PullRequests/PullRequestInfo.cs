namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Describes one Azure DevOps pull request.
/// </summary>
/// <param name="Number">Pull request number, unique within the organization.</param>
/// <param name="Title">Title as entered by the author.</param>
/// <param name="Status">Lifecycle status: Active, Completed or Abandoned.</param>
/// <param name="MergeStatus">Result of the merge preview: Succeeded, Conflicts, Queued, RejectedByPolicy, Failure or NotSet.</param>
/// <param name="CreatedBy">Display name of the author.</param>
/// <param name="SourceBranch">Source branch without the refs/heads/ prefix.</param>
/// <param name="TargetBranch">Target branch without the refs/heads/ prefix.</param>
/// <param name="Description">Description as entered by the author, null when absent.</param>
/// <param name="Reviewers">Reviewers with their current vote, empty when none are assigned.</param>
internal sealed record PullRequestInfo(int Number, string Title, string Status, string MergeStatus, string CreatedBy,
    string SourceBranch, string TargetBranch, string? Description, IReadOnlyList<PullRequestReviewer> Reviewers)
{
    /// <summary>Retains the provider repository identity independently of its display name.</summary>
    public Guid RepositoryId { get; init; }
    /// <summary>Distinguishes fork sources from the target repository.</summary>
    public Guid? SourceRepositoryId { get; init; }
    /// <summary>Preserves draft state independently of lifecycle status.</summary>
    public bool? IsDraft { get; init; }
    /// <summary>Records provider creation time rather than a local import time.</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }
    /// <summary>Preserves the provider closure time when supplied.</summary>
    public DateTimeOffset? ClosedAtUtc { get; init; }
}

/// <summary>
/// Describes one pull request with what the review screen shows beyond the summary.
/// </summary>
/// <param name="Summary">The pull request as the list shows it.</param>
/// <param name="Commits">Commits in the pull request.</param>
/// <param name="Changes">Files changed between the target branch and the latest iteration.</param>
/// <param name="Threads">Conversation and comment counts from the provider.</param>
/// <param name="Policies">Branch policies evaluated for the pull request.</param>
/// <param name="RequiredApprovals">Approvals the blocking minimum reviewers policy demands, null when there is none.</param>
internal sealed record PullRequestDetail(PullRequestInfo Summary, IReadOnlyList<PullRequestCommit> Commits, IReadOnlyList<PullRequestChange> Changes,
    PullRequestThreads Threads, IReadOnlyList<PullRequestPolicy> Policies, int? RequiredApprovals);

/// <summary>
/// Describes one commit in a pull request.
/// </summary>
/// <param name="Id">Commit SHA.</param>
/// <param name="Author">Author name from the commit.</param>
/// <param name="Comment">Commit message.</param>
internal sealed record PullRequestCommit(string Id, string Author, string Comment);

/// <summary>
/// Describes one changed file in a pull request.
/// </summary>
/// <param name="Path">Repository path of the file, using the original path when Azure DevOps omits the current path.</param>
/// <param name="ChangeType">Add, Edit, Delete, Rename or a combination such as "Edit, Rename".</param>
internal sealed record PullRequestChange(string Path, string ChangeType)
{
    /// <summary>Counts inserted lines when the provider supplies a text diff.</summary>
    public int? AddedLines { get; init; }
    /// <summary>Counts replaced lines independently of inserted and removed lines.</summary>
    public int? ModifiedLines { get; init; }
    /// <summary>Counts removed lines when the provider supplies a text diff.</summary>
    public int? RemovedLines { get; init; }
    /// <summary>Preserves the old path for renamed files.</summary>
    public string? OriginalPath { get; init; }
}

/// <summary>
/// Separates the number of conversations from the number of comments they contain.
/// </summary>
/// <param name="Active">Threads that are active or pending.</param>
/// <param name="Resolved">Threads that are fixed, closed, won't fix or by design.</param>
/// <param name="CommentCount">Visible non-system comments, including replies across all thread statuses.</param>
internal sealed record PullRequestThreads(int Active, int Resolved, int CommentCount);

/// <summary>
/// Describes one branch policy evaluation on a pull request.
/// </summary>
/// <param name="Name">Policy type, such as Build or Minimum number of reviewers.</param>
/// <param name="Status">Queued, Running, Approved, Rejected or Broken.</param>
/// <param name="IsBlocking">True when the policy blocks completion.</param>
internal sealed record PullRequestPolicy(string Name, string Status, bool IsBlocking);

/// <summary>
/// Describes one reviewer on a pull request and the vote that reviewer cast.
/// </summary>
/// <param name="DisplayName">Display name of the reviewer.</param>
/// <param name="IsRequired">True when the reviewer must approve before completion.</param>
/// <param name="Vote">Current vote of the reviewer.</param>
internal sealed record PullRequestReviewer(string DisplayName, bool IsRequired, ReviewerVote Vote);

/// <summary>
/// Vote a reviewer cast on a pull request. Values match the Azure DevOps vote scale.
/// </summary>
internal enum ReviewerVote
{
    /// <summary>
    /// Rejected the change.
    /// </summary>
    Rejected = -10,
    /// <summary>
    /// Asked the author for changes.
    /// </summary>
    WaitingForAuthor = -5,
    /// <summary>
    /// Has not voted.
    /// </summary>
    NoVote = 0,
    /// <summary>
    /// Approved with suggestions.
    /// </summary>
    ApprovedWithSuggestions = 5,
    /// <summary>
    /// Approved the change.
    /// </summary>
    Approved = 10
}
