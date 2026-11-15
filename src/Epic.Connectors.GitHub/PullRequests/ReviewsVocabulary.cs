namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Names the values this connector writes into the Reviews contract, which carries them as text and numbers.
/// </summary>
/// <remarks>
/// The words follow Azure DevOps, the first provider of the contract, and the web app compares against some of
/// them. They must stay spelled as they are until the contract has types of its own for them.
/// </remarks>
internal static class ReviewsVocabulary
{
    internal const string BranchPrefix = "refs/heads/";
    internal const string TeamPrefix = "team:";
    internal const string UnknownAuthor = "Unknown";

    internal static class PullRequestStatus
    {
        internal const string Active = "Active";
        internal const string Completed = "Completed";
        internal const string Abandoned = "Abandoned";
    }

    internal static class MergeStatus
    {
        internal const string Succeeded = "Succeeded";
        internal const string Conflicts = "Conflicts";
        internal const string RejectedByPolicy = "RejectedByPolicy";
        internal const string Queued = "Queued";
        internal const string NotSet = "NotSet";
    }

    internal static class ChangeType
    {
        internal const string Add = "Add";
        internal const string Delete = "Delete";
        internal const string Rename = "Rename";
        internal const string Copy = "Copy";
        internal const string Edit = "Edit";
    }

    internal static class PolicyStatus
    {
        internal const string Approved = "Approved";
        internal const string Rejected = "Rejected";
        internal const string Pending = "Pending";
        internal const string Running = "Running";
        internal const string Queued = "Queued";

        /// <summary>
        /// A reason in the place of a status: the contract has no field for why a policy could not be read, and
        /// the web app shows the status as text.
        /// </summary>
        internal const string UnavailableOnPlan = "Unavailable on this GitHub plan";
    }

    internal static class PolicyName
    {
        internal const string RequiredApprovals = "Required approvals";
        internal const string RequiredConversationResolution = "Required conversation resolution";
        internal const string RepositoryRules = "Repository rules";
    }

    /// <summary>
    /// Reviewer votes on the scale of Azure DevOps.
    /// </summary>
    internal static class Vote
    {
        internal const int Approved = 10;
        internal const int ChangesRequested = -5;
        internal const int None = 0;
    }
}
