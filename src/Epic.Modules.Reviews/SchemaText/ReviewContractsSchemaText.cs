using Epic.Mcp;
using Epic.Reviews.Contracts;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the smaller records at the root of <c>Epic.Reviews.Contracts</c>.
/// </summary>
internal static class ReviewContractsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (FindingCommentReceipt value) => value.OperationKey, "The operation key of the attempt." },
        { (FindingCommentReceipt value) => value.FindingId, "Retained ID of the Finding." },
        { (FindingCommentReceipt value) => value.RevisionId, "ID of the evidence revision the comment cites." },
        { (FindingCommentReceipt value) => value.Body, "The comment text as it was sent." },
        { (FindingCommentReceipt value) => value.Placement, "The file and lines the comment is attached to, or null for a general comment." },
        { (FindingCommentReceipt value) => value.Status, "Posted once the provider acknowledged the comment, Rejected when it refused it, Uncertain when the outcome is unknown and must be checked at the provider." },
        { (FindingCommentReceipt value) => value.Comment, "The posted comment at its provider; null unless the status is Posted." },
        { (FindingCommentReceipt value) => value.Message, "What to know about a rejected or uncertain attempt; otherwise null." },
        { (FindingCommentReceipt value) => value.PostedAt, "When the provider acknowledged the comment, as an ISO 8601 time; otherwise null." },

        { (FindingIssueReceipt value) => value.OperationKey, "The operation key of the attempt." },
        { (FindingIssueReceipt value) => value.FindingId, "Retained ID of the Finding." },
        { (FindingIssueReceipt value) => value.RevisionId, "ID of the evidence revision the issue describes." },
        { (FindingIssueReceipt value) => value.Title, "The title as it was sent." },
        { (FindingIssueReceipt value) => value.Body, "The text as it was sent." },
        { (FindingIssueReceipt value) => value.ConfirmedVisibility, "The repository visibility the person accepted." },
        { (FindingIssueReceipt value) => value.Status, "Opened once the provider acknowledged the issue, Rejected when it refused it, Uncertain when the outcome is unknown and must be checked at the provider." },
        { (FindingIssueReceipt value) => value.Issue, "The created issue; null unless the status is Opened." },
        { (FindingIssueReceipt value) => value.Message, "What to know about a rejected or uncertain attempt; otherwise null." },
        { (FindingIssueReceipt value) => value.OpenedAt, "When the provider acknowledged the issue, as an ISO 8601 time; otherwise null." },
        { (FindingIssueReceipt value) => value.RepositoryUrl, "Address of the provider-verified repository, or null on older attempts." },

        { (FindingIssueTarget value) => value.RepositoryName, "Name of the repository in the workspace." },
        { (FindingIssueTarget value) => value.WebUrl, "Address of the repository at its provider." },
        { (FindingIssueTarget value) => value.Visibility, "Who can read an issue in this repository: Private, Internal or Public. Pass it as confirmedVisibility once the person accepts it." },
        { (FindingIssueTarget value) => value.AcceptsIssues, "False when issues are switched off or the repository is read-only." },
        { (FindingIssueTarget value) => value.NativeRepositoryId, "Stable GitHub repository ID. Pass it as confirmedRepositoryId when opening the issue." },

        { (FlagDecisionReceipt value) => value.FlagId, "Retained ID of the decided Flag." },
        { (FlagDecisionReceipt value) => value.Verdict, "Accepted or Dismissed." },
        { (FlagDecisionReceipt value) => value.FindingId, "Retained ID of the Finding an acceptance established; null for a dismissal." },
        { (FlagDecisionReceipt value) => value.DecidedBy, "Who decided." },
        { (FlagDecisionReceipt value) => value.DecidedAt, "When the decision was made, as an ISO 8601 time." },

        { (PullRequestSummary value) => value.Identity, "Provider repository and pull request reference. Pass it unchanged as identity." },
        { (PullRequestSummary value) => value.Number, "Number of the pull request at its provider, or null when it has none." },
        { (PullRequestSummary value) => value.ExternalReference, "Provider text that identifies a pull request without a number, or null." },
        { (PullRequestSummary value) => value.Title, "Title as the provider reports it, or null." },
        { (PullRequestSummary value) => value.CreatedBy, "Display name of the author, or null." },
        { (PullRequestSummary value) => value.Description, "Description as the provider reports it, or null." },
        { (PullRequestSummary value) => value.Status, "State of the pull request, such as Active, Completed or Abandoned, or null." },
        { (PullRequestSummary value) => value.IsDraft, "Whether the pull request is a draft, or null when unknown." },
        { (PullRequestSummary value) => value.WebUrl, "Address of the pull request page, or null." },
        { (PullRequestSummary value) => value.ObservedAtUtc, "When Epic read these values from the provider, as an ISO 8601 time." },
        { (PullRequestSummary value) => value.IsLocal, "True when the pull request is retained for review in Epic." },

        { (PullRequestReviewReference value) => value.RepositoryId, "ID of the registered repository. Pass it as repositoryId." },
        { (PullRequestReviewReference value) => value.Identity, "Provider repository and pull request reference. Pass it unchanged as identity." }
    };
}
