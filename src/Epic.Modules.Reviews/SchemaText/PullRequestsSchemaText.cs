using Epic.Reviews.Contracts.PullRequests;
using Epic.Mcp;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in the <c>Epic.Reviews.Contracts/PullRequests</c> folder.
/// </summary>
internal static class PullRequestsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (PullRequestCommitDto value) => value.Id, "Git commit SHA." },
        { (PullRequestCommitDto value) => value.Author, "Name of the commit author." },
        { (PullRequestCommitDto value) => value.Comment, "The commit message." },

        { (PullRequestChangeDto value) => value.Path, "File path relative to the repository root." },
        { (PullRequestChangeDto value) => value.ChangeType, "How the file changed: Add, Edit, Delete, Rename or Copy, or several of them separated by commas." },
        { (PullRequestChangeDto value) => value.AddedLines, "Lines added, or null when the provider does not say." },
        { (PullRequestChangeDto value) => value.ModifiedLines, "Lines modified, or null when the provider does not say." },
        { (PullRequestChangeDto value) => value.RemovedLines, "Lines removed, or null when the provider does not say." },
        { (PullRequestChangeDto value) => value.WebUrl, "Address of the file change at the provider, or null." },
        { (PullRequestChangeDto value) => value.OriginalPath, "Previous path of a renamed or copied file, or null." },

        { (PullRequestReviewerDto value) => value.DisplayName, "Name of the reviewer." },
        { (PullRequestReviewerDto value) => value.IsRequired, "Whether the reviewer is required, or null when unknown." },
        { (PullRequestReviewerDto value) => value.Vote, "The vote: 10 approved, 5 approved with suggestions, 0 none, -5 waiting for the author, -10 rejected." },

        { (PullRequestPolicyDto value) => value.Name, "Name of the policy or check." },
        { (PullRequestPolicyDto value) => value.Status, "State: Approved, Rejected, Running, Queued, Pending, NotApplicable, Broken, or another provider word." },
        { (PullRequestPolicyDto value) => value.IsBlocking, "Whether the pull request cannot merge until the policy is satisfied." },
        { (PullRequestPolicyDto value) => value.Note, "A short reason that goes with the status, or null." },

        { (PullRequestPayload value) => value.TargetRepository, "The repository the pull request merges into." },
        { (PullRequestPayload value) => value.Number, "Number of the pull request at its provider; null when the provider identifies it by externalReference instead." },
        { (PullRequestPayload value) => value.ExternalReference, "Provider text that identifies a pull request without a number; null when it has a number." },
        { (PullRequestPayload value) => value.SourceRepository, "The repository the changes come from; null when it is the target repository or unknown." },
        { (PullRequestPayload value) => value.SourceRefName, "Full name of the source branch, such as refs/heads/topic; null when unknown." },
        { (PullRequestPayload value) => value.TargetRefName, "Full name of the target branch, such as refs/heads/main; null when unknown." },
        { (PullRequestPayload value) => value.Title, "Title as the provider reports it; null when unknown." },
        { (PullRequestPayload value) => value.Status, "State as the provider reports it, such as Active, Completed or Abandoned; null when unknown." },
        { (PullRequestPayload value) => value.IsDraft, "Whether the pull request is a draft; null when unknown." },
        { (PullRequestPayload value) => value.CreatedBy, "Display name of the author; null when unknown." },
        { (PullRequestPayload value) => value.CreatedAtUtc, "When the pull request was created, as an ISO 8601 time; null when unknown." },
        { (PullRequestPayload value) => value.ClosedAtUtc, "When the pull request was completed or abandoned, as an ISO 8601 time; null while open or when unknown." },
        { (PullRequestPayload value) => value.WebUrl, "Address of the pull request page at its provider; null when unknown." },
        { (PullRequestPayload value) => value.ObservedAtUtc, "When these values were read from the provider, as an ISO 8601 time." },
        { (PullRequestPayload value) => value.Reference, "The reference Epic assigned to the pull request, such as number:42. Ignored in a request; returned on a read." },

        { (PullRequestRepositoryPayload value) => value.Provider, "Provider of the repository: ado for Azure DevOps or github for GitHub." },
        { (PullRequestRepositoryPayload value) => value.Organization, "Organization or account that owns the repository at the provider, as in reviews_catalog." },
        { (PullRequestRepositoryPayload value) => value.NativeRepositoryId, "The provider's own ID of the repository, as in reviews_catalog." },

        { (PullRequestLocatorDto value) => value.Repository, "The provider repository the pull request belongs to." },
        { (PullRequestLocatorDto value) => value.Reference, "Epic's reference of the pull request in that repository: number: followed by its number, or external: followed by the provider's own reference." },

        { (RepositoryPullRequestCatalog value) => value.WorkspaceName, "Name of the workspace." },
        { (RepositoryPullRequestCatalog value) => value.RepositoryName, "Name of the repository in the workspace." },
        { (RepositoryPullRequestCatalog value) => value.ShortName, "Short key of the repository, or null when it has none." },
        { (RepositoryPullRequestCatalog value) => value.CheckoutPath, "Local folder of the repository checkout, or null when unknown." },
        { (RepositoryPullRequestCatalog value) => value.RepositoryId, "ID of the registered repository. Pass it as repositoryId." },
        { (RepositoryPullRequestCatalog value) => value.PullRequests, "The active pull requests; empty when there are none or the provider could not be read." },
        { (RepositoryPullRequestCatalog value) => value.LoadError, "Why the provider could not be read; null when it was read." },

        { (RetainedPullRequestReviewsResponse value) => value.Reviews, "The retained pull requests, each with its repository ID and provider identity." },

        { (PullRequestReviewDetails value) => value.Summary, "The pull request summary, marked retained." },
        { (PullRequestReviewDetails value) => value.CreatedBy, "Display name of the author." },
        { (PullRequestReviewDetails value) => value.SourceBranch, "Branch the changes come from." },
        { (PullRequestReviewDetails value) => value.TargetBranch, "Branch the changes merge into." },
        { (PullRequestReviewDetails value) => value.Description, "Description as the provider reports it, or null." },
        { (PullRequestReviewDetails value) => value.MergeStatus, "What the provider last computed about merging, such as Succeeded, Conflicts, RejectedByPolicy, Queued or NotSet." },
        { (PullRequestReviewDetails value) => value.Commits, "The commits of the pull request." },
        { (PullRequestReviewDetails value) => value.Changes, "The changed files." },
        { (PullRequestReviewDetails value) => value.Reviewers, "The reviewers and their votes." },
        { (PullRequestReviewDetails value) => value.Policies, "The policies and checks and their states." },
        { (PullRequestReviewDetails value) => value.ActiveThreads, "Number of open discussion threads." },
        { (PullRequestReviewDetails value) => value.ResolvedThreads, "Number of resolved discussion threads." },
        { (PullRequestReviewDetails value) => value.CommentCount, "Number of visible comments and replies, without system messages." },
        { (PullRequestReviewDetails value) => value.RequiredApprovals, "Approvals the target branch requires, or null when unknown." }
    };
}
