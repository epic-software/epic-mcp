namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Names the values GitHub uses on the wire, so that a misspelled state does not compile.
/// </summary>
internal static class GitHubVocabulary
{
    /// <summary>
    /// The state of a pull request in the REST API.
    /// </summary>
    internal static class PullRequestState
    {
        internal const string Open = "open";
    }

    /// <summary>
    /// What GitHub last computed about merging a pull request.
    /// </summary>
    internal static class MergeableState
    {
        internal const string Clean = "clean";
        internal const string Unstable = "unstable";
        internal const string Dirty = "dirty";
        internal const string Blocked = "blocked";
        internal const string Behind = "behind";
        internal const string HasHooks = "has_hooks";
    }

    /// <summary>
    /// How one file changed in a pull request.
    /// </summary>
    internal static class FileStatus
    {
        internal const string Added = "added";
        internal const string Removed = "removed";
        internal const string Renamed = "renamed";
        internal const string Copied = "copied";
    }

    /// <summary>
    /// The state of one submitted or pending review.
    /// </summary>
    internal static class ReviewState
    {
        internal const string Approved = "APPROVED";
        internal const string ChangesRequested = "CHANGES_REQUESTED";
        internal const string Dismissed = "DISMISSED";
        internal const string Commented = "COMMENTED";
        internal const string Pending = "PENDING";
    }

    /// <summary>
    /// The overall review decision of a pull request in the GraphQL API.
    /// </summary>
    internal static class ReviewDecision
    {
        internal const string Approved = "APPROVED";
        internal const string ChangesRequested = "CHANGES_REQUESTED";
    }

    /// <summary>
    /// The kinds of branch rule this connector reads.
    /// </summary>
    internal static class RuleType
    {
        internal const string PullRequest = "pull_request";
        internal const string RequiredStatusChecks = "required_status_checks";
    }

    /// <summary>
    /// The conclusion, state or status of a check run or a status context.
    /// </summary>
    internal static class CheckState
    {
        internal const string Success = "SUCCESS";
        internal const string Neutral = "NEUTRAL";
        internal const string Skipped = "SKIPPED";
        internal const string Failure = "FAILURE";
        internal const string Error = "ERROR";
        internal const string TimedOut = "TIMED_OUT";
        internal const string Cancelled = "CANCELLED";
        internal const string ActionRequired = "ACTION_REQUIRED";
        internal const string Stale = "STALE";
        internal const string StartupFailure = "STARTUP_FAILURE";
        internal const string InProgress = "IN_PROGRESS";
    }

    /// <summary>
    /// The side of a diff that a file comment is attached to.
    /// </summary>
    internal static class DiffSide
    {
        internal const string Right = "RIGHT";
    }
}
