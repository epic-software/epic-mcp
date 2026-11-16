namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Names the states a pull request can have in <see cref="PullRequestSnapshotDto.Status"/>.
/// </summary>
/// <remarks>
/// The views carry these values as text, because a provider may report a state this list does not know; such a
/// state is shown as it is. The words follow Azure DevOps, the first provider. The Workspace app treats
/// <see cref="Completed"/> and <see cref="Abandoned"/> as closed.
/// </remarks>
public static class PullRequestStatuses
{
    /// <summary>
    /// The pull request is open.
    /// </summary>
    public const string Active = "Active";

    /// <summary>
    /// The pull request was merged.
    /// </summary>
    public const string Completed = "Completed";

    /// <summary>
    /// The pull request was closed without a merge.
    /// </summary>
    public const string Abandoned = "Abandoned";
}

/// <summary>
/// Names what a provider last computed about merging a pull request, in
/// <see cref="PullRequestEvidenceDto.MergeStatus"/>.
/// </summary>
/// <remarks>
/// The Workspace app treats <see cref="Conflicts"/> as a blocker and <see cref="Succeeded"/> as a confirmed
/// merge. Every other value, known or not, means the merge is not confirmed.
/// </remarks>
public static class MergeStatuses
{
    /// <summary>
    /// The pull request can be merged.
    /// </summary>
    public const string Succeeded = "Succeeded";

    /// <summary>
    /// The pull request conflicts with its target.
    /// </summary>
    public const string Conflicts = "Conflicts";

    /// <summary>
    /// A branch policy stops the merge.
    /// </summary>
    public const string RejectedByPolicy = "RejectedByPolicy";

    /// <summary>
    /// The provider has not finished computing the merge.
    /// </summary>
    public const string Queued = "Queued";

    /// <summary>
    /// The provider reports no merge state.
    /// </summary>
    public const string NotSet = "NotSet";
}

/// <summary>
/// Names how a file changed, in <see cref="PullRequestChangeDto.ChangeType"/>.
/// </summary>
/// <remarks>
/// The Workspace app shows the value as it is. Azure DevOps may report several kinds at once, as a
/// comma-separated list.
/// </remarks>
public static class ChangeTypes
{
    /// <summary>
    /// The file is new.
    /// </summary>
    public const string Add = "Add";

    /// <summary>
    /// The content of the file changed.
    /// </summary>
    public const string Edit = "Edit";

    /// <summary>
    /// The file was removed.
    /// </summary>
    public const string Delete = "Delete";

    /// <summary>
    /// The file has a new path.
    /// </summary>
    public const string Rename = "Rename";

    /// <summary>
    /// The file is a copy of another file.
    /// </summary>
    public const string Copy = "Copy";
}

/// <summary>
/// Names the state of a policy or check, in <see cref="PullRequestPolicyDto.Status"/>.
/// </summary>
/// <remarks>
/// The Workspace app counts a blocking policy as passed only when its status is <see cref="Approved"/>, and
/// shows every status as it is.
/// </remarks>
public static class PolicyStatuses
{
    /// <summary>
    /// The policy is satisfied.
    /// </summary>
    public const string Approved = "Approved";

    /// <summary>
    /// The policy failed.
    /// </summary>
    public const string Rejected = "Rejected";

    /// <summary>
    /// The policy is being evaluated.
    /// </summary>
    public const string Running = "Running";

    /// <summary>
    /// The evaluation of the policy has not started.
    /// </summary>
    public const string Queued = "Queued";

    /// <summary>
    /// The policy is required and nothing has reported on it yet.
    /// </summary>
    public const string Pending = "Pending";

    /// <summary>
    /// The policy does not apply to this pull request. <see cref="PullRequestPolicyDto.Note"/> may say why.
    /// </summary>
    public const string NotApplicable = "NotApplicable";

    /// <summary>
    /// The provider could not evaluate the policy.
    /// </summary>
    public const string Broken = "Broken";
}

/// <summary>
/// Names the votes of a reviewer, in <see cref="PullRequestReviewerDto.Vote"/>, on the scale of Azure DevOps.
/// </summary>
/// <remarks>
/// The Workspace app counts a vote of <see cref="ApprovedWithSuggestions"/> or higher as an approval and a
/// negative vote as a rejection.
/// </remarks>
public static class ReviewVotes
{
    /// <summary>
    /// The reviewer approved.
    /// </summary>
    public const int Approved = 10;

    /// <summary>
    /// The reviewer approved and left suggestions.
    /// </summary>
    public const int ApprovedWithSuggestions = 5;

    /// <summary>
    /// The reviewer has not voted, or the vote was withdrawn.
    /// </summary>
    public const int None = 0;

    /// <summary>
    /// The reviewer asked for changes and waits for the author.
    /// </summary>
    public const int WaitingForAuthor = -5;

    /// <summary>
    /// The reviewer rejected the pull request.
    /// </summary>
    public const int Rejected = -10;
}
